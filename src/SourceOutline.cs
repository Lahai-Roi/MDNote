using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class OutlineHighlight {
    internal static readonly DependencyProperty IsCurrentProperty=DependencyProperty.RegisterAttached("IsCurrent",typeof(bool),typeof(OutlineHighlight),new PropertyMetadata(false));

    internal static int FindCurrentHeadingIndex(TextAnchor[] anchors,int caretOffset){
        int lo=0,hi=anchors.Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(anchors[mid].Offset<=caretOffset)lo=mid+1;else hi=mid;
        }
        return lo-1;
    }
}
internal static class SidebarHighlight {
    internal static readonly DependencyProperty TextProperty=DependencyProperty.RegisterAttached("Text",typeof(string),typeof(SidebarHighlight),new PropertyMetadata(null,Changed));
    internal static readonly DependencyProperty QueryProperty=DependencyProperty.RegisterAttached("Query",typeof(string),typeof(SidebarHighlight),new PropertyMetadata(null,Changed));
    static void Changed(DependencyObject target,DependencyPropertyChangedEventArgs args){
        var block=target as TextBlock;
        if(block!=null)Fill(block,(string)target.GetValue(TextProperty),(string)target.GetValue(QueryProperty));
    }
    internal static void Fill(TextBlock block,string text,string query){
        block.Inlines.Clear();
        if(String.IsNullOrEmpty(text))return;
        int at=String.IsNullOrEmpty(query)?-1:text.IndexOf(query,StringComparison.OrdinalIgnoreCase);
        int position=0;
        while(at>=0){
            if(at>position)block.Inlines.Add(new System.Windows.Documents.Run(text.Substring(position,at-position)));
            var hit=new System.Windows.Documents.Run(text.Substring(at,query.Length)) {TextDecorations=System.Windows.TextDecorations.Underline};
            hit.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"Accent");
            block.Inlines.Add(hit);
            position=at+query.Length;
            at=text.IndexOf(query,position,StringComparison.OrdinalIgnoreCase);
        }
        if(position<text.Length)block.Inlines.Add(new System.Windows.Documents.Run(text.Substring(position)));
    }
}
public partial class MainWindow {
    sealed class SourceOutlineNode : INotifyPropertyChanged {
        public string Title {get;set;}
        public int Level {get;set;}
        public List<SourceOutlineNode> Children {get;set;}
        public bool Expanded {get;set;}
        public string Label {get{return "H"+Level+" "+Title;}}
        public FontWeight Weight {get{return Level==1||isCurrent?FontWeights.SemiBold:FontWeights.Normal;}}
        internal int Offset;
        internal string TocTitle;
        internal string AnchorTitle;
        internal string Key;
        internal OutlineStateAnchor StateAnchor;
        bool isCurrent;
        public event PropertyChangedEventHandler PropertyChanged;
        public bool IsCurrent {
            get{return isCurrent;}
            set{
                if(isCurrent==value)return;
                isCurrent=value;
                var changed=PropertyChanged;if(changed!=null){changed(this,new PropertyChangedEventArgs("IsCurrent"));changed(this,new PropertyChangedEventArgs("Weight"));}
            }
        }
    }
    CancellationTokenSource sourceOutlineCancellation;
    TextDocument sourceOutlineDocument;
    ITextSourceVersion sourceOutlineVersion;
    TextDocument displayedOutlineDocument;ITextSourceVersion displayedOutlineVersion;
    string sourceOutlineStyle;
    Task sourceOutlineTask;
    List<SourceOutlineNode> pendingSourceOutlineNodes;
#if PROBES
    internal Exception LastSourceOutlineError;
#endif
    bool outlineRestoring;
    TreeViewItem outlinePressedItem;
    MarkdownLivePreview.TocData tocData;
    CancellationTokenSource tocHeadingsCancellation;
    DispatcherTimer tocHeadingsIdle;
    DispatcherOperation tocHeadingsQueued;
    System.Threading.Tasks.Task tocHeadingsTask;
    DispatcherTimer smallOutlineRefreshTimer;
    TextDocument smallOutlineRefreshDocument;
    static bool IsSmallOutlineDocument(TextDocument document){return document.TextLength<256*1024&&document.LineCount<2000;}
    void RefreshOutlineAfterEdit(bool restart){
        if(fileOpenClosed||source==null||source.Document==null)return;
        var document=source.Document;
        if(PlainText||outline.Visibility!=Visibility.Visible||outlineFilesTab||!IsSmallOutlineDocument(document)){
            RefreshOutline();return;
        }
        if(!restart&&smallOutlineRefreshDocument==document)return;
        if(sourceOutlineDocument!=null)CancelSourceOutlineBuild();
        if(tocHeadingsIdle!=null)tocHeadingsIdle.Stop();
        if(tocHeadingsCancellation!=null){tocHeadingsCancellation.Cancel();tocHeadingsCancellation=null;}
        if(smallOutlineRefreshTimer==null){
            smallOutlineRefreshTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=TimeSpan.FromMilliseconds(200)};
            smallOutlineRefreshTimer.Tick+=SmallOutlineRefreshTick;
        }
        smallOutlineRefreshDocument=document;
        smallOutlineRefreshTimer.Stop();smallOutlineRefreshTimer.Start();
    }
    void SmallOutlineRefreshTick(object sender,EventArgs args){
        var document=smallOutlineRefreshDocument;
        CancelSmallOutlineRefresh();
        if(fileOpenClosed||source==null||source.Document!=document||!sourceOutlineDirty)return;
        if(outline.Visibility!=Visibility.Visible||outlineFilesTab){ResumeDeferredToc();return;}
        RefreshOutlineCore(true);
    }
    bool CancelSmallOutlineRefresh(){
        if(smallOutlineRefreshDocument==null)return false;
        smallOutlineRefreshTimer.Stop();smallOutlineRefreshDocument=null;
        return true;
    }
    void ResumeDeferredToc(){
        if(livePreview!=null&&LivePreviewAttached&&livePreview.TocSeen&&!TocHeadingsCurrent())EnsureTocHeadingsSoon();
    }
    void HandOffSmallOutlineRefresh(){if(CancelSmallOutlineRefresh())ResumeDeferredToc();}
    void CancelSourceOutline(){
        CancelSmallOutlineRefresh();
        CancelSourceOutlineBuild();
        if(tocHeadingsCancellation!=null){tocHeadingsCancellation.Cancel();tocHeadingsCancellation=null;}
        if(tocHeadingsIdle!=null)tocHeadingsIdle.Stop();
    }
    void CancelSourceOutlineBuild(){
        if(sourceOutlineCancellation!=null){sourceOutlineCancellation.Cancel();sourceOutlineCancellation=null;}
        sourceOutlineDocument=null;sourceOutlineVersion=null;sourceOutlineStyle=null;pendingSourceOutlineNodes=null;
    }
    bool TocHeadingsCurrent(){
        return source!=null&&source.Document!=null&&tocData!=null&&
            Object.ReferenceEquals(tocData.Document,source.Document)&&
            Object.ReferenceEquals(tocData.Version,source.Document.Version);
    }
    void EnsureTocHeadingsSoon(){
        if(source==null||source.Document==null||PlainText)return;
        if(tocHeadingsQueued!=null){
            if(tocHeadingsQueued.Status==DispatcherOperationStatus.Pending)return;
            tocHeadingsQueued=null;
        }
        tocHeadingsQueued=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            tocHeadingsQueued=null;
            EnsureTocHeadingsNow();
        }));
    }
    void EnsureTocHeadingsNow(){
        if(source==null||source.Document==null||PlainText||smallOutlineRefreshDocument==source.Document)return;
        if(TocHeadingsCurrent()){
            if(livePreview!=null&&LivePreviewAttached&&livePreview.TocSeen)livePreview.Update(LiveSettings());
            return;
        }
        if(tocHeadingsIdle==null){
            tocHeadingsIdle=new DispatcherTimer(DispatcherPriority.Background,Dispatcher);
            tocHeadingsIdle.Interval=TimeSpan.FromMilliseconds(160);
            tocHeadingsIdle.Tick+=TocHeadingsIdle;
        }
        tocHeadingsIdle.Stop();
        tocHeadingsIdle.Start();
    }
    void TocHeadingsIdle(object sender,EventArgs e){
        tocHeadingsIdle.Stop();
        if(source==null||source.Document==null||PlainText||TocHeadingsCurrent())return;
        if(tocHeadingsCancellation!=null){tocHeadingsCancellation.Cancel();tocHeadingsCancellation=null;}
        var pending=new CancellationTokenSource();
        tocHeadingsCancellation=pending;
        var document=source.Document;
        var version=document.Version;
        tocHeadingsTask=BuildTocHeadingsAsync(pending,document.CreateSnapshot(),document,version);
    }
    async Task BuildTocHeadingsAsync(CancellationTokenSource pending,ITextSource snapshot,TextDocument document,ITextSourceVersion version){
        try{
            await Task.Delay(40,pending.Token);
            var nodes=await Task.Run(delegate{return ScanSourceOutline(snapshot,pending.Token);},pending.Token);
            if(pending.IsCancellationRequested||tocHeadingsCancellation!=pending||source==null||PlainText||source.Document!=document)return;
            PublishOutlineHeadings(nodes,document,version);
        }catch(OperationCanceledException){
        }catch(Exception error){
#if PROBES
            if(!pending.IsCancellationRequested&&tocHeadingsCancellation==pending)LastSourceOutlineError=error;
#endif
        }finally{
            if(tocHeadingsCancellation==pending)tocHeadingsCancellation=null;
            pending.Dispose();
        }
    }
    static string TocLabel(string raw,ReferenceTable references){
        var parsed=MarkdownLivePreview.ParseInlineText(raw,false);
        System.Text.StringBuilder text=null;
        for(int i=parsed.Replacements.Count-1;i>=0;i--){
            var replacement=parsed.Replacements[i];
            if(!replacement.Emoji)continue;
            if(text==null)text=new System.Text.StringBuilder(raw);
            text.Remove(replacement.Start,replacement.Length).Insert(replacement.Start,replacement.Label);
        }
        return MarkdownPlainText.ConvertInline(text==null?raw:text.ToString(),null,references);
    }
    static void CollectTocEntries(List<SourceOutlineNode> nodes,List<MarkdownLivePreview.TocEntry> entries){
        if(nodes==null)return;
        foreach(var node in nodes){
            if(entries.Count>=200)return;
            if(node.Title!=null&&node.Title.Length>0)
                entries.Add(new MarkdownLivePreview.TocEntry {Title=node.TocTitle,Level=node.Level,Offset=node.Offset});
            CollectTocEntries(node.Children,entries);
        }
    }
    void PublishOutlineHeadings(List<SourceOutlineNode> nodes,TextDocument document,ITextSourceVersion version){
        var entries=new List<MarkdownLivePreview.TocEntry>();
        CollectTocEntries(nodes,entries);
        tocData=new MarkdownLivePreview.TocData(entries.ToArray(),version,document);
        if(livePreview!=null&&LivePreviewAttached&&livePreview.TocSeen)livePreview.Update(LiveSettings());
    }
    internal static List<MarkdownLivePreview.TocEntry> ScanTocEntries(string text){
        var entries=new List<MarkdownLivePreview.TocEntry>();
        if(text==null)return entries;
        CollectTocEntries(ScanSourceOutline(new ICSharpCode.AvalonEdit.Document.StringTextSource(text),CancellationToken.None),entries);
        return entries;
    }
    TextAnchor[] outlineHeadingAnchors;
    object[] outlineHeadingItems;
    int outlineCurrentIndex=-1;
    SourceEditor outlineCaretSource;
    DispatcherTimer outlineCurrentTimer;

    void ClearOutlineItems(){
        UnhookOutlineCaret();outlineHeadingAnchors=null;outlineHeadingItems=null;
        outline.ItemsSource=null;outline.Items.Clear();outline.ItemTemplate=null;outline.ItemContainerStyle=null;displayedOutlineDocument=null;displayedOutlineVersion=null;
        publishedOutlineNodes=null;publishedOutlineDocument=null;publishedOutlineVersion=null;RefreshOutlineSearchView();
    }
    List<SourceOutlineNode> publishedOutlineNodes;TextDocument publishedOutlineDocument;ITextSourceVersion publishedOutlineVersion;
    ListBox outlineFilterTree;Grid outlineFilterHost;TextBlock outlineFilterEmpty;List<OutlineFilterRow> outlineFilterRows;
    internal sealed class OutlineFilterRow {
        internal static readonly List<OutlineFilterRow> EmptyChildren=new List<OutlineFilterRow>();
        public string Title {get;set;}
        public string Query {get;set;}
        public int Level {get;set;}
        internal int Depth;
        public bool Matched {get;set;}
        public List<OutlineFilterRow> Children {get;set;}
        public FontWeight Weight {get{return Level==1?FontWeights.SemiBold:FontWeights.Normal;}}
        internal int Offset;
    }
    void PublishOutlineModel(List<SourceOutlineNode> nodes,TextDocument document,ITextSourceVersion version){
        publishedOutlineNodes=nodes;publishedOutlineDocument=document;publishedOutlineVersion=version;RefreshOutlineSearchView();
    }
    void SetOutlineSearchQuery(string query){outlineSearchQuery=query??String.Empty;RefreshOutlineSearchView();}
    static OutlineFilterRow FilterOutlineNode(SourceOutlineNode node,string query,ref int matches){
        List<OutlineFilterRow> kids=null;
        foreach(var child in node.Children){
            var row=FilterOutlineNode(child,query,ref matches);
            if(row!=null){if(kids==null)kids=new List<OutlineFilterRow>();kids.Add(row);}
        }
        bool matched=node.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
        if(!matched&&kids==null)return null;
        if(matched)matches++;
        return new OutlineFilterRow {Title=node.Title,Query=query,Level=node.Level,Offset=node.Offset,Matched=matched,Children=kids??OutlineFilterRow.EmptyChildren};
    }
    static void AppendOutlineFilterRows(List<OutlineFilterRow> rows,List<OutlineFilterRow> flat,int depth){
        foreach(var row in rows){
            row.Depth=depth;flat.Add(row);
            if(row.Children.Count!=0)AppendOutlineFilterRows(row.Children,flat,depth+1);
        }
    }
    static OutlineFilterRow FirstMatchedOutlineRow(List<OutlineFilterRow> rows){
        foreach(var row in rows){
            if(row.Matched)return row;
            var found=FirstMatchedOutlineRow(row.Children);
            if(found!=null)return found;
        }
        return null;
    }
    sealed class OutlineFilterContent : StackPanel {
        public OutlineFilterContent(){
            Orientation=Orientation.Horizontal;
            var mark=new OutlineLevelMark {Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
            mark.SetResourceReference(OutlineLevelMark.InkProperty,"Muted");
            var label=new FileSystemLabel {VerticalAlignment=VerticalAlignment.Center};
            Children.Add(mark);Children.Add(label);
            DataContextChanged+=delegate(object sender,DependencyPropertyChangedEventArgs args){
                var row=args.NewValue as OutlineFilterRow;if(row==null)return;
                Margin=new Thickness(row.Depth*14,0,0,0);
                mark.Level=row.Level;label.FontWeight=row.Weight;
                SidebarHighlight.Fill(label,row.Title,row.Matched?row.Query:null);
            };
        }
    }
    void EnsureOutlineFilterHost(){
        if(outlineFilterHost!=null)return;
        var list=new ListBox {BorderThickness=new Thickness(0),Padding=new Thickness(5,7,5,7),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        list.SetResourceReference(Control.BackgroundProperty,"Ribbon");list.SetResourceReference(Control.ForegroundProperty,"Ink");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Auto);ScrollViewer.SetCanContentScroll(list,true);
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        VirtualizingPanel.SetCacheLength(list,new VirtualizationCacheLength(0));
        list.ItemTemplate=new DataTemplate(typeof(OutlineFilterRow)) {VisualTree=new FrameworkElementFactory(typeof(OutlineFilterContent))};
        list.ItemContainerStyle=FolderSearchItemStyle();
        list.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){
            if(args.ChangedButton!=MouseButton.Left)return;
            var item=FolderSearchRowUnder(args.OriginalSource as DependencyObject);
            var target=item==null?null:item.DataContext as OutlineFilterRow;if(target==null)return;
            args.Handled=true;item.IsSelected=true;JumpOutlineFilterRow(target);
        };
        list.PreviewKeyDown+=delegate(object sender,KeyEventArgs args){
            if(args.Key==Key.Escape){args.Handled=true;CloseSidebarSearch();}
            else if(args.Key==Key.Up&&list.SelectedIndex<=0){args.Handled=true;FocusSidebarSearchBox();}
            else if(args.Key==Key.Enter){var selected=list.SelectedItem as OutlineFilterRow;if(selected!=null){args.Handled=true;JumpOutlineFilterRow(selected);}}
        };
        outlineFilterEmpty=new TextBlock {Text=T("일치하는 항목이 없습니다"),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Margin=new Thickness(12,16,12,0),VerticalAlignment=VerticalAlignment.Top,Visibility=Visibility.Collapsed,IsHitTestVisible=false};
        outlineFilterEmpty.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        outlineFilterTree=list;outlineFilterHost=new Grid {Visibility=Visibility.Collapsed};outlineFilterHost.SetResourceReference(Panel.BackgroundProperty,"Ribbon");
        outlineFilterHost.Children.Add(list);outlineFilterHost.Children.Add(outlineFilterEmpty);outlineBody.Children.Add(outlineFilterHost);
    }
    void RefreshOutlineSearchView(){
        string query=outlineSearchOpen?outlineSearchQuery:String.Empty;
        if(outlineSearchOpen)EnsureOutlineFilterHost();
        if(query.Length==0){
            if(outlineFilterHost!=null){outlineFilterHost.Visibility=Visibility.Collapsed;outlineFilterTree.ItemsSource=null;outlineFilterRows=null;outline.IsEnabled=true;}
            SetSidebarSearchStatus(false,String.Empty);return;
        }
        var rows=new List<OutlineFilterRow>();int matches=0;var nodes=publishedOutlineNodes;
        if(nodes!=null)foreach(var node in nodes){var row=FilterOutlineNode(node,query,ref matches);if(row!=null)rows.Add(row);}
        var flat=new List<OutlineFilterRow>(matches);AppendOutlineFilterRows(rows,flat,0);
        outlineFilterRows=rows;
        if(outlineFilterTree.FontFamily.Source!=family)outlineFilterTree.FontFamily=new FontFamily(family);
        outlineFilterTree.FontSize=FolderTree.RowFontSize(fontSize);
        outlineFilterTree.ItemsSource=flat;
        bool view=!outlineFilesTab&&outline.Visibility==Visibility.Visible;
        outlineFilterHost.Visibility=view?Visibility.Visible:Visibility.Collapsed;outline.IsEnabled=!view;
        outlineFilterEmpty.Visibility=nodes!=null&&rows.Count==0?Visibility.Visible:Visibility.Collapsed;
        SetSidebarSearchStatus(false,nodes==null?String.Empty:String.Format(T("{0}건"),matches));
    }
    void JumpOutlineFilterRow(OutlineFilterRow row){
        if(row==null||source==null||source.Document==null||publishedOutlineDocument!=source.Document||publishedOutlineVersion==null)return;
        SelectOutlineOffset(publishedOutlineVersion.MoveOffsetTo(source.Document.Version,row.Offset));
    }
    bool JumpFirstOutlineMatch(){
        var row=outlineFilterRows==null?null:FirstMatchedOutlineRow(outlineFilterRows);
        if(row==null)return false;
        JumpOutlineFilterRow(row);return true;
    }
    void FocusOutlineFilterList(){
        FocusSidebarSearchList(outlineFilterTree,outlineFilterHost);
    }
    static void CollectOutlineHeadingRows(IEnumerable rows,TextDocument document,List<TextAnchor> anchors,List<object> items){
        foreach(object row in rows){
            var node=row as SourceOutlineNode;
            var item=row as TreeViewItem;
            int offset=node!=null?node.Offset:((OutlineJump)item.Tag).Offset;
            var anchor=document.CreateAnchor(offset);anchor.SurviveDeletion=true;
            anchor.MovementType=AnchorMovementType.AfterInsertion;
            var stateAnchor=CreateOutlineStateAnchor(document,offset);
            if(node!=null)node.StateAnchor=stateAnchor;else ((OutlineJump)item.Tag).StateAnchor=stateAnchor;
            anchors.Add(anchor);items.Add(row);
            if(node!=null){
                if(node.Children.Count>0)CollectOutlineHeadingRows(node.Children,document,anchors,items);
            }else if(item.HasItems)CollectOutlineHeadingRows(item.Items,document,anchors,items);
        }
    }
    static OutlineStateAnchor CreateOutlineStateAnchor(TextDocument document,int offset){
        var line=document.GetLineByOffset(offset);
        var start=document.CreateAnchor(line.Offset);start.MovementType=AnchorMovementType.AfterInsertion;
        var end=document.CreateAnchor(line.EndOffset);end.MovementType=AnchorMovementType.BeforeInsertion;
        return new OutlineStateAnchor(start,end);
    }
    void PublishOutlineCurrentIndex(){
        var anchors=new List<TextAnchor>();var items=new List<object>();
        CollectOutlineHeadingRows(outline.Items,displayedOutlineDocument,anchors,items);
        outlineHeadingAnchors=anchors.ToArray();outlineHeadingItems=items.ToArray();
        HookOutlineCaret();
    }
    bool CanSyncOutlineCurrent(){
        return !fileOpenClosed&&outline.IsVisible&&!outlineFilesTab&&!PlainText&&source!=null&&
            outlineHeadingAnchors!=null&&outlineHeadingAnchors.Length>0&&displayedOutlineDocument==source.Document;
    }
    void HookOutlineCaret(){
        var next=CanSyncOutlineCurrent()?source:null;
        if(outlineCaretSource==next)return;
        UnhookOutlineCaret();
        if(next==null)return;
        outlineCaretSource=next;
        next.TextArea.Caret.PositionChanged+=OutlineCaretChanged;
        next.TextChanged+=OutlineCaretChanged;
        next.DocumentChanged+=OutlineCaretDocumentChanged;
        ScheduleOutlineCurrentSync();
    }
    void UnhookOutlineCaret(){
        if(outlineCaretSource!=null){
            outlineCaretSource.TextArea.Caret.PositionChanged-=OutlineCaretChanged;
            outlineCaretSource.TextChanged-=OutlineCaretChanged;
            outlineCaretSource.DocumentChanged-=OutlineCaretDocumentChanged;
            outlineCaretSource=null;
        }
        if(outlineCurrentTimer!=null)outlineCurrentTimer.Stop();
        SetOutlineCurrentIndex(-1);
    }
    void OutlineCaretDocumentChanged(object sender,EventArgs args){
        if(outlineCaretSource!=null&&displayedOutlineDocument!=outlineCaretSource.Document)UnhookOutlineCaret();
    }
    void OutlineCaretChanged(object sender,EventArgs args){ScheduleOutlineCurrentSync();}
    void ScheduleOutlineCurrentSync(){
        if(outlineCaretSource!=source||!CanSyncOutlineCurrent())return;
        if(outlineCurrentTimer==null){
            outlineCurrentTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher);
            outlineCurrentTimer.Interval=TimeSpan.FromMilliseconds(60);
            outlineCurrentTimer.Tick+=OutlineCurrentTick;
        }
        outlineCurrentTimer.Stop();outlineCurrentTimer.Start();
    }
    void OutlineCurrentTick(object sender,EventArgs args){outlineCurrentTimer.Stop();UpdateOutlineCurrentNow();}
    void UpdateOutlineCurrentNow(){
        if(outlineCaretSource!=source||!CanSyncOutlineCurrent())return;
        SetOutlineCurrentIndex(OutlineHighlight.FindCurrentHeadingIndex(outlineHeadingAnchors,source.TextArea.Caret.Offset));
    }
    void SetOutlineCurrentIndex(int index){
        if(outlineCurrentIndex==index)return;
        if(outlineCurrentIndex>=0)SetOutlineHeadingCurrent(outlineHeadingItems[outlineCurrentIndex],false);
        outlineCurrentIndex=index;
        if(index>=0)SetOutlineHeadingCurrent(outlineHeadingItems[index],true);
    }
    static void SetOutlineHeadingCurrent(object heading,bool value){
        var node=heading as SourceOutlineNode;
        if(node!=null)node.IsCurrent=value;
        else if(value)((TreeViewItem)heading).SetValue(OutlineHighlight.IsCurrentProperty,true);
        else ((TreeViewItem)heading).ClearValue(OutlineHighlight.IsCurrentProperty);
    }
    internal static string OutlineLabel(string raw){return OutlineLabel(raw,null);}
    static string OutlineLabel(string raw,ReferenceTable references){
        if(raw==null)return null;
        string plain=MarkdownPlainText.ConvertInlineWithoutEmoji("("+raw,references);
        return plain.Length>0&&plain[0]=='('?plain.Substring(1):plain;
    }
    internal static string AnchorLabel(string raw){return OutlineLabel(raw,null);}
    static void AddOutlineNode(List<SourceOutlineNode> roots,SourceOutlineNode[] parents,SourceOutlineNode node){
        int level=node.Level;node.Children=new List<SourceOutlineNode>();node.Expanded=true;SourceOutlineNode parent=null;
        for(int i=level-2;i>=0;i--)if(parents[i]!=null){parent=parents[i];break;}if(parent==null)roots.Add(node);else parent.Children.Add(node);parents[level-1]=node;for(int i=level;i<parents.Length;i++)parents[i]=null;
    }
    static List<SourceOutlineNode> ScanSourceOutline(ITextSource snapshot,CancellationToken cancellation){
        var roots=new List<SourceOutlineNode>();var parents=new SourceOutlineNode[6];
        var headings=new List<SourceOutlineNode>();var references=new ReferenceTable();
        MarkdownLivePreview.WalkHeadings(snapshot,cancellation,delegate(int offset,int level,string raw){
            headings.Add(new SourceOutlineNode {Offset=offset,Level=level,Title=raw});
        },delegate(MarkdownLivePreview.StreamBlockLine line){
            references.CollectDefinition(line.Text,line.Block,line.LineNumber-1);
        });
        int tocCount=0;
        foreach(var heading in headings){
            cancellation.ThrowIfCancellationRequested();
            string raw=heading.Title;
            string title=OutlineLabel(raw,references);
            if(!String.IsNullOrWhiteSpace(title)){
                heading.Title=title;
                heading.TocTitle=tocCount++<200?TocLabel(raw,references):null;
                heading.AnchorTitle=AnchorLabel(raw);
                AddOutlineNode(roots,parents,heading);
            }
        }
        AssignOutlineKeys(roots,String.Empty,cancellation);
        return roots;
    }
    static void AssignOutlineKeys(List<SourceOutlineNode> nodes,string parentKey,CancellationToken cancellation){
        var counts=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var node in nodes){
            cancellation.ThrowIfCancellationRequested();
            string stem=String.Concat(node.Level.ToString(),":",node.Title.Length.ToString(),":",node.Title,":");
            int ordinal;counts.TryGetValue(stem,out ordinal);counts[stem]=ordinal+1;
            node.Key=String.Concat(parentKey,stem,ordinal.ToString(),";");
            if(node.Children.Count>0)AssignOutlineKeys(node.Children,node.Key,cancellation);
        }
    }
    void ClearClosedOutline(){
        if(activeDocument!=null&&displayedOutlineDocument!=null&&source!=null&&displayedOutlineDocument==source.Document)activeDocument.OutlineState=CaptureOutlineState();
        HandOffSmallOutlineRefresh();CancelSourceOutlineBuild();ClearOutlineItems();outlineSignature=null;
    }
    SourceEditor outlineDocChangedSource;
    EventHandler outlineDocChangedHandler;
    void UnhookOutlineSourceDocumentChanged(SourceEditor target){
        if(outlineDocChangedSource==null||outlineDocChangedHandler==null)return;
        if(target!=null&&!Object.ReferenceEquals(outlineDocChangedSource,target))return;
        outlineDocChangedSource.DocumentChanged-=outlineDocChangedHandler;
        outlineDocChangedSource=null;outlineDocChangedHandler=null;
    }
    void SyncOutlineDocumentHook(){
        var next=fileOpenClosed||releasingSurface||activeDocument==null?null:source;
        if(!Object.ReferenceEquals(outlineDocChangedSource,next)){
            UnhookOutlineSourceDocumentChanged(null);
            outlineDocChangedSource=next;
            if(next!=null){outlineDocChangedHandler=OutlineSourceDocumentChanged;next.DocumentChanged+=outlineDocChangedHandler;}
        }
        HookOutlineDocument();
    }
    void OutlineSourceDocumentChanged(object sender,EventArgs args){
        if(Object.ReferenceEquals(outlineDocChangedSource,source))HookOutlineDocument();
    }
    void SetupSourceOutline(){
        outline.Loaded+=delegate{HookOutlineSideways();};
        VirtualizingStackPanel.SetIsVirtualizing(outline,true);VirtualizingStackPanel.SetVirtualizationMode(outline,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(outline,true);
        outline.SelectedItemChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<object> args){if(outlineRestoring||outlinePressedItem!=null)return;var node=args.NewValue as SourceOutlineNode;if(node==null||!CodeMode||displayedOutlineDocument!=source.Document||displayedOutlineVersion==null)return;
            SelectOutlineOffset(displayedOutlineVersion.MoveOffsetTo(source.Document.Version,node.Offset));
        };
        outline.PreviewMouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs args){
            if(source==null||args.ChangedButton!=System.Windows.Input.MouseButton.Left)return;
            var element=args.OriginalSource as System.Windows.DependencyObject;
            var item=OutlineRowUnder(element);
            if(item==null||OutlineOnExpander(element,item))return;
            outlinePressedItem=item;
            /* WPF's TreeViewItem takes keyboard focus after the preview press handler returns. */
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
                TreeViewItem pressed=outlinePressedItem;outlinePressedItem=null;JumpOutlineItem(pressed);
            }));
        };
        outline.IsVisibleChanged+=delegate{
            if(outline.Visibility!=Visibility.Visible)ClearClosedOutline();
            else HookOutlineCaret();
        };
        SyncOutlineDocumentHook();
        Closed+=delegate{UnhookOutlineSourceDocumentChanged(null);UnhookOutlineDocument();CancelSourceOutline();ClearOutlineItems();};
    }
    bool RefreshLargeSourceOutline(){
        var document=source.Document;
        if(IsSmallOutlineDocument(document)){CancelSourceOutlineBuild();return false;}
        var version=document.Version;
        string style=ViewSignature+"|"+outline.Width;
        if(sourceOutlineDocument==document&&Object.ReferenceEquals(sourceOutlineVersion,version)&&sourceOutlineStyle==style){
            if(pendingSourceOutlineNodes!=null){PublishSourceOutline(pendingSourceOutlineNodes);pendingSourceOutlineNodes=null;return true;}
            if(sourceOutlineCancellation!=null||displayedOutlineDocument==document&&Object.ReferenceEquals(displayedOutlineVersion,version))return true;
        }
        CancelSourceOutlineBuild();sourceOutlineDocument=document;sourceOutlineVersion=version;sourceOutlineStyle=style;
        if(displayedOutlineDocument!=document)ClearOutlineItems();
        var snapshot=document.CreateSnapshot();
        sourceOutlineCancellation=new CancellationTokenSource();
        var previous=SynchronizationContext.Current;
        bool installContext=!(previous is DispatcherSynchronizationContext);
        if(installContext)SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        try{sourceOutlineTask=BuildSourceOutlineAsync(sourceOutlineCancellation,snapshot);}
        finally{if(installContext)SynchronizationContext.SetSynchronizationContext(previous);}
        return true;
    }
    async Task BuildSourceOutlineAsync(CancellationTokenSource pending,ITextSource snapshot){
        bool retained=false,retry=false;
        try{
#if PROBES
            LastSourceOutlineError=null;
#endif
            await Task.Delay(120,pending.Token);
            var document=sourceOutlineDocument;
            if(!CanFinishSourceOutline(pending,document))return;
            retry=!Object.ReferenceEquals(sourceOutlineVersion,document.Version);
            if(retry)return;
            var nodes=await Task.Run(delegate{return ScanSourceOutline(snapshot,pending.Token);},pending.Token);
            if(!CanFinishSourceOutline(pending,document))return;
            retry=!Object.ReferenceEquals(sourceOutlineVersion,document.Version);
            if(retry)return;
            if(outlineFilesTab)pendingSourceOutlineNodes=nodes;
            else if(outline.Visibility==Visibility.Visible)PublishSourceOutline(nodes);
            else return;
            retained=true;
        }catch(OperationCanceledException){}catch(Exception error){
#if PROBES
            if(!pending.IsCancellationRequested&&sourceOutlineCancellation==pending)LastSourceOutlineError=error;
#endif
        }finally{
            bool latest=sourceOutlineCancellation==pending;
            if(latest){sourceOutlineCancellation=null;if(!retained)CancelSourceOutlineBuild();}
            pending.Dispose();
            if(latest&&retry&&!outlineFilesTab&&outline.Visibility==Visibility.Visible)RefreshOutline();
        }
    }
    bool CanFinishSourceOutline(CancellationTokenSource pending,TextDocument document){
        return !pending.IsCancellationRequested&&sourceOutlineCancellation==pending&&!fileOpenClosed&&CodeMode&&!PlainText&&
            source!=null&&document!=null&&sourceOutlineDocument==document&&source.Document==document;
    }
    void PublishSourceOutline(List<SourceOutlineNode> nodes){
            var template=new HierarchicalDataTemplate(typeof(SourceOutlineNode)) {ItemsSource=new Binding("Children")};
            var row=new FrameworkElementFactory(typeof(StackPanel));row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
            var mark=new FrameworkElementFactory(typeof(OutlineLevelMark));mark.SetBinding(OutlineLevelMark.LevelProperty,new Binding("Level"));mark.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,7,0));mark.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);mark.SetResourceReference(OutlineLevelMark.InkProperty,"Muted");
            var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding("Title"));label.SetBinding(ToolTipService.ToolTipProperty,new Binding("Title"));label.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding("Label"));label.SetBinding(TextBlock.FontWeightProperty,new Binding("Weight"));label.SetValue(TextBlock.FontSizeProperty,FolderTree.RowFontSize(fontSize));label.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);row.AppendChild(mark);row.AppendChild(label);template.VisualTree=row;
            var style=new Style(typeof(TreeViewItem),OutlineHeadingRowStyle());style.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty,new Binding("Expanded"){Mode=BindingMode.TwoWay}));style.Setters.Add(new Setter(VirtualizingStackPanel.IsVirtualizingProperty,true));style.Setters.Add(new Setter(VirtualizingStackPanel.VirtualizationModeProperty,VirtualizationMode.Recycling));style.Setters.Add(new EventSetter(FrameworkElement.RequestBringIntoViewEvent,new RequestBringIntoViewEventHandler(OutlineRowBringIntoView)));
            style.Setters.Add(new Setter(OutlineHighlight.IsCurrentProperty,new Binding("IsCurrent"){Mode=BindingMode.OneWay}));
            var state=displayedOutlineDocument==sourceOutlineDocument?CaptureOutlineState():(activeDocument!=null&&activeDocument.OutlineState!=null&&activeDocument.OutlineState.Document==sourceOutlineDocument?activeDocument.OutlineState:null);
            if(activeDocument!=null&&Object.ReferenceEquals(activeDocument.OutlineState,state))activeDocument.OutlineState=null;
            RemapOutlineState(state,nodes);
            ClearOutlineItems();outline.ItemTemplate=template;outline.ItemContainerStyle=style;displayedOutlineDocument=sourceOutlineDocument;displayedOutlineVersion=sourceOutlineVersion;outline.ItemsSource=nodes;ApplyOutlineState(state);
            PublishOutlineCurrentIndex();
            PublishOutlineHeadings(nodes,sourceOutlineDocument,sourceOutlineVersion);
            PublishOutlineModel(nodes,sourceOutlineDocument,sourceOutlineVersion);
    }
    internal sealed class OutlineStateAnchor {
        readonly TextAnchor start,end;
        internal OutlineStateAnchor(TextAnchor start,TextAnchor end){this.start=start;this.end=end;}
        internal bool TryLineOffset(TextDocument document,out int offset){
            offset=-1;
            if(start.IsDeleted||end.IsDeleted)return false;
            var line=document.GetLineByOffset(start.Offset);
            if(end.Offset<line.Offset||end.Offset>line.EndOffset)return false;
            offset=line.Offset;return true;
        }
    }
    sealed class OutlineJump {internal TextDocument Document;internal ITextSourceVersion Version;internal int Offset;internal string Key;internal OutlineStateAnchor StateAnchor;}
    static TreeViewItem OutlineRowUnder(System.Windows.DependencyObject element){
        while(element!=null){
            var item=element as TreeViewItem;
            if(item!=null)return item;
            if(element is System.Windows.Media.Visual){element=System.Windows.Media.VisualTreeHelper.GetParent(element);continue;}
            element=LogicalTreeHelper.GetParent(element);
        }
        return null;
    }
    static bool OutlineOnExpander(System.Windows.DependencyObject element,TreeViewItem item){
        while(element!=null&&element!=item){
            if(element is System.Windows.Controls.Primitives.ToggleButton)return true;
            var visual=element as System.Windows.Media.Visual;
            element=visual==null?null:System.Windows.Media.VisualTreeHelper.GetParent(visual);
        }
        return false;
    }
    void SelectOutlineOffset(int offset){
        if(source==null||source.Document==null)return;
        offset=Math.Max(0,Math.Min(offset,source.Document.TextLength));source.Focus();source.Select(offset,0);source.ScrollToLine(source.GetLineIndexFromCharacterIndex(offset));
        var focusSurface=FocusSurfaceOf(source);if(focusSurface!=null)focusSurface.CentreAfterJump();
    }
    void JumpOutlineItem(TreeViewItem item){
        if(outlineRestoring||item==null||source==null||source.Document==null)return;
        var node=item.DataContext as SourceOutlineNode;
        if(node!=null){
            if(!CodeMode||displayedOutlineDocument!=source.Document||displayedOutlineVersion==null)return;
            SelectOutlineOffset(displayedOutlineVersion.MoveOffsetTo(source.Document.Version,node.Offset));return;
        }
        var jump=item.Tag as OutlineJump;
        if(jump==null||jump.Version==null||jump.Document!=source.Document)return;
        SelectOutlineOffset(jump.Version.MoveOffsetTo(source.Document.Version,jump.Offset));
    }
    void SetOutlineRowTextSize(TreeViewItem item){
        if(item==null)return;
        var row=item.Header as Panel;
        if(row==null)return;
        double size=FolderTree.RowFontSize(fontSize);
        foreach(UIElement child in row.Children){var label=child as TextBlock;if(label!=null){label.FontSize=size;return;}}
    }
    bool outlineSidewaysHooked,outlineSidewaysByReader;
    double outlineSidewaysWanted;
    void OutlineRowBringIntoView(object sender,RequestBringIntoViewEventArgs args){HookOutlineSideways();}
    void HookOutlineSideways(){
        if(outlineSidewaysHooked)return;
        var scroller=ScrollViewerIn(outline);
        if(scroller==null)return;
        outlineSidewaysHooked=true;
        scroller.ApplyTemplate();
        var bar=scroller.Template==null?null:scroller.Template.FindName("PART_HorizontalScrollBar",scroller) as UIElement;
        scroller.PreviewMouseWheel+=delegate{
            if((Keyboard.Modifiers&ModifierKeys.Shift)==0)return;
            outlineSidewaysByReader=true;
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{outlineSidewaysByReader=false;}));
        };
        scroller.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs args){
            if(bar!=null&&bar.IsMouseOver)return;
            var hit=args.OriginalSource as DependencyObject;
            while(hit!=null&&!(hit is TreeViewItem))hit=hit is Visual||hit is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(hit):LogicalTreeHelper.GetParent(hit);
            if(hit==null)return;
            outlineSidewaysWanted=0;
            if(scroller.HorizontalOffset!=0)scroller.ScrollToHorizontalOffset(0);
        };
        scroller.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs args){
            if(args.HorizontalChange==0)return;
            if(outlineSidewaysByReader||bar!=null&&(bar.IsMouseOver||bar.IsMouseCaptureWithin)){outlineSidewaysWanted=args.HorizontalOffset;return;}
            if(Math.Abs(args.HorizontalOffset-outlineSidewaysWanted)>.01)scroller.ScrollToHorizontalOffset(outlineSidewaysWanted);
        };
    }
    TreeViewItem CreateSourceOutlineItem(SourceOutlineNode node,TextDocument document,ITextSourceVersion version){
        var item=OutlineItem(node.Title,node.Level);
        SetOutlineRowTextSize(item);
        item.RequestBringIntoView+=OutlineRowBringIntoView;
        item.Tag=new OutlineJump {Document=document,Version=version,Offset=node.Offset,Key=node.Key};
        item.Selected+=delegate(object sender,RoutedEventArgs args){if(args.OriginalSource!=sender||outlineRestoring||outlinePressedItem!=null)return;JumpOutlineItem(item);args.Handled=true;};
        foreach(var child in node.Children)item.Items.Add(CreateSourceOutlineItem(child,document,version));return item;
    }
    void RefreshSmallSourceOutline(bool reuseRows,bool sameDocument){
        var document=source.Document;var snapshot=document.CreateSnapshot();var version=snapshot.Version;
        var nodes=ScanSourceOutline(snapshot,CancellationToken.None);
        OutlineState state=null;int index=0;
        if(reuseRows&&displayedOutlineDocument==document&&outline.ItemsSource==null&&outlineHeadingAnchors!=null&&
           SmallOutlineRowsMatch(outline.Items,nodes,ref index)&&index==outlineHeadingAnchors.Length){
            index=0;RebaseSmallOutlineJumps(nodes,version,ref index);
            displayedOutlineVersion=version;
            UpdateOutlineCurrentNow();
        }else{
            state=sameDocument&&displayedOutlineDocument==document?CaptureOutlineState():(activeDocument!=null&&activeDocument.OutlineState!=null&&activeDocument.OutlineState.Document==document?activeDocument.OutlineState:null);
            if(activeDocument!=null&&Object.ReferenceEquals(activeDocument.OutlineState,state))activeDocument.OutlineState=null;
            RemapOutlineState(state,nodes);
            ClearOutlineItems();outlineSignature=null;
            foreach(var node in nodes)outline.Items.Add(CreateSourceOutlineItem(node,document,version));
            displayedOutlineDocument=document;displayedOutlineVersion=version;
            PublishOutlineCurrentIndex();
        }
        PublishOutlineHeadings(nodes,document,version);
        PublishOutlineModel(nodes,document,version);
        ApplyOutlineState(state);
    }
    bool SmallOutlineRowsMatch(ItemCollection rows,List<SourceOutlineNode> nodes,ref int index){
        if(rows.Count!=nodes.Count)return false;
        for(int i=0;i<nodes.Count;i++){
            var node=nodes[i];var item=rows[i] as TreeViewItem;var jump=item==null?null:item.Tag as OutlineJump;
            if(jump==null||jump.Key!=node.Key||index>=outlineHeadingAnchors.Length||outlineHeadingAnchors[index].Offset!=node.Offset)return false;
            index++;
            if(!SmallOutlineRowsMatch(item.Items,node.Children,ref index))return false;
        }
        return true;
    }
    void RebaseSmallOutlineJumps(List<SourceOutlineNode> nodes,ITextSourceVersion version,ref int index){
        foreach(var node in nodes){
            var jump=(OutlineJump)((TreeViewItem)outlineHeadingItems[index++]).Tag;
            jump.Offset=node.Offset;jump.Version=version;
            int anchorOffset;
            if(jump.Document!=null&&(jump.StateAnchor==null||!jump.StateAnchor.TryLineOffset(jump.Document,out anchorOffset)))jump.StateAnchor=CreateOutlineStateAnchor(jump.Document,node.Offset);
            RebaseSmallOutlineJumps(node.Children,version,ref index);
        }
    }
    internal sealed class OutlineState {
        internal readonly HashSet<string> Folded=new HashSet<string>();
        internal readonly Dictionary<int,string> Positions=new Dictionary<int,string>();
        internal readonly HashSet<int> AmbiguousPositions=new HashSet<int>();
        internal readonly List<KeyValuePair<string,OutlineStateAnchor>> Anchors=new List<KeyValuePair<string,OutlineStateAnchor>>();
        internal TextDocument Document;
        internal string Selected;
        internal double Scroll;
    }
    OutlineState CaptureOutlineState(){
        var state=new OutlineState {Document=displayedOutlineDocument};
        var scroller=ScrollViewerIn(outline);
        state.Scroll=scroller==null?0:scroller.VerticalOffset;
        object selected=outline.SelectedItem;
        var node=selected as SourceOutlineNode;
        if(node!=null)state.Selected=node.Key;
        else{var item=selected as TreeViewItem;var jump=item==null?null:item.Tag as OutlineJump;if(jump!=null)state.Selected=jump.Key;}
        if(outline.ItemsSource!=null){
            foreach(object entry in outline.Items){var root=entry as SourceOutlineNode;if(root!=null)CaptureOutlineNode(root,state);}
        }else{
            foreach(object entry in outline.Items){var item=entry as TreeViewItem;if(item!=null)CaptureOutlineItem(item,state);}
        }
        return state;
    }
    static void CaptureOutlineNode(SourceOutlineNode node,OutlineState state){
        CaptureOutlinePosition(node.Key,node.StateAnchor,state);
        if(!node.Expanded&&node.Children.Count>0)state.Folded.Add(node.Key);
        foreach(var child in node.Children)CaptureOutlineNode(child,state);
    }
    static void CaptureOutlineItem(TreeViewItem item,OutlineState state){
        var jump=item.Tag as OutlineJump;
        if(jump!=null){
            CaptureOutlinePosition(jump.Key,jump.StateAnchor,state);
            if(!item.IsExpanded&&item.Items.Count>0)state.Folded.Add(jump.Key);
        }
        foreach(object entry in item.Items){var child=entry as TreeViewItem;if(child!=null)CaptureOutlineItem(child,state);}
    }
    static void CaptureOutlinePosition(string key,OutlineStateAnchor anchor,OutlineState state){
        if(state.Document==null||anchor==null)return;
        state.Anchors.Add(new KeyValuePair<string,OutlineStateAnchor>(key,anchor));
    }
    static void RebuildOutlinePositions(OutlineState state){
        state.Positions.Clear();state.AmbiguousPositions.Clear();
        foreach(var entry in state.Anchors){
            int offset;if(!entry.Value.TryLineOffset(state.Document,out offset))continue;
            if(state.AmbiguousPositions.Contains(offset))continue;
            if(state.Positions.ContainsKey(offset)){state.Positions.Remove(offset);state.AmbiguousPositions.Add(offset);}
            else state.Positions.Add(offset,entry.Key);
        }
    }
    static void RemapOutlineState(OutlineState state,List<SourceOutlineNode> nodes){
        if(state==null)return;
        RebuildOutlinePositions(state);
        var folded=new HashSet<string>();string selected=null;
        RemapOutlineNodes(nodes,state,folded,ref selected);
        state.Folded.Clear();state.Folded.UnionWith(folded);state.Selected=selected;
    }
    static void RemapOutlineNodes(List<SourceOutlineNode> nodes,OutlineState state,HashSet<string> folded,ref string selected){
        foreach(var node in nodes){
            string oldKey;
            if(state.Positions.TryGetValue(node.Offset,out oldKey)){
                if(state.Folded.Contains(oldKey))folded.Add(node.Key);
                if(state.Selected==oldKey)selected=node.Key;
            }
            RemapOutlineNodes(node.Children,state,folded,ref selected);
        }
    }
#if PROBES
    static void AnchorOutlineProbeNodes(List<SourceOutlineNode> nodes,TextDocument document){
        foreach(var node in nodes){
            node.StateAnchor=CreateOutlineStateAnchor(document,node.Offset);
            AnchorOutlineProbeNodes(node.Children,document);
        }
    }
    internal static string OutlineProbeStage;
    internal static bool OutlineHeadingLevelEditProbe(){
        const string sample="## 계획\n#### 세부 항목\n\n# 다음\n#### 다른 항목";
        foreach(int level in new[]{1,3}){
            int heading=level;
            if(!OutlineEditKeepsFold(sample,0,true,delegate(TextDocument document){
                var result=MarkdownCommands.SetHeading(document,0,0,heading);
                if(result!=null)foreach(SourceEdit edit in result.Edits)document.Replace(edit.Offset,edit.Length,edit.Text);
            })){OutlineProbeStage="level "+level;return false;}
        }
        if(!OutlineEditKeepsFold(sample,0,true,delegate(TextDocument document){document.Replace(3,2,"다음 주 계획");})){OutlineProbeStage="body replaced";return false;}
        if(!OutlineEditKeepsFold(sample,0,true,delegate(TextDocument document){document.Insert(5,"\n");})){OutlineProbeStage="enter at end";return false;}
        if(!OutlineEditKeepsFold(sample,0,false,delegate(TextDocument document){var line=document.GetLineByNumber(1);document.Remove(line.Offset,line.TotalLength);})){OutlineProbeStage="line deleted";return false;}
        if(!OutlineEditKeepsFold(sample,1,false,delegate(TextDocument document){var blank=document.GetLineByNumber(3);var line=document.GetLineByNumber(4);document.Remove(blank.EndOffset,line.EndOffset-blank.EndOffset);})){OutlineProbeStage="joined into previous line";return false;}
        return true;
    }
    static bool OutlineEditKeepsFold(string sample,int folded,bool keep,Action<TextDocument> edit){
        var document=new TextDocument(sample);
        var nodes=ScanSourceOutline(document.CreateSnapshot(),CancellationToken.None);
        if(nodes.Count!=2||nodes[folded].Children.Count!=1)return false;
        AnchorOutlineProbeNodes(nodes,document);
        nodes[folded].Expanded=false;
        edit(document);
        var state=new OutlineState {Document=document,Selected=nodes[folded].Key};
        foreach(var node in nodes)CaptureOutlineNode(node,state);
        var next=ScanSourceOutline(document.CreateSnapshot(),CancellationToken.None);
        RemapOutlineState(state,next);
        if(!keep)return state.Folded.Count==0&&state.Selected==null;
        return next.Count>folded&&state.Folded.Count==1&&state.Folded.Contains(next[folded].Key)&&state.Selected==next[folded].Key;
    }
    internal static bool OutlineDuplicateEditProbe(){
        const string original="## 회의록\n### 기획\n\n## 회의록\n### 개발";
        const string inserted="## 회의록\n### 운영\n\n";
        var document=new TextDocument(original);
        var nodes=ScanSourceOutline(document.CreateSnapshot(),CancellationToken.None);
        if(nodes.Count!=2)return false;
        AnchorOutlineProbeNodes(nodes,document);
        nodes[1].Expanded=false;
        document.Insert(0,inserted);
        var state=new OutlineState {Document=document,Selected=nodes[1].Key};
        foreach(var node in nodes)CaptureOutlineNode(node,state);
        var next=ScanSourceOutline(document.CreateSnapshot(),CancellationToken.None);
        RemapOutlineState(state,next);
        if(next.Count!=3||state.Folded.Count!=1||!state.Folded.Contains(next[2].Key)||state.Selected!=next[2].Key)return false;
        foreach(var node in next)ApplyOutlineNode(node,state);
        if(!next[0].Expanded||!next[1].Expanded||next[2].Expanded)return false;
        AnchorOutlineProbeNodes(next,document);
        document.Remove(0,inserted.Length);
        state=new OutlineState {Document=document,Selected=next[2].Key};
        foreach(var node in next)CaptureOutlineNode(node,state);
        next=ScanSourceOutline(document.CreateSnapshot(),CancellationToken.None);
        RemapOutlineState(state,next);
        return next.Count==2&&state.Folded.Count==1&&state.Folded.Contains(next[1].Key)&&state.Selected==next[1].Key;
    }
#endif
    void ApplyOutlineState(OutlineState state){
        if(state==null)return;
        if(outline.ItemsSource!=null){
            foreach(object entry in outline.Items){var node=entry as SourceOutlineNode;if(node!=null)ApplyOutlineNode(node,state);}
        }else{
            foreach(object entry in outline.Items){var item=entry as TreeViewItem;if(item!=null)ApplyOutlineItem(item,state);}
        }
        string selected=state.Selected;double scroll=state.Scroll;
        if(selected==null&&scroll<=0)return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            if(outline.Visibility!=Visibility.Visible)return;
            if(selected!=null)SelectOutlineKey(selected);
            if(scroll>0){var scroller=ScrollViewerIn(outline);if(scroller!=null)scroller.ScrollToVerticalOffset(scroll);}
        }));
    }
    static void ApplyOutlineNode(SourceOutlineNode node,OutlineState state){
        node.Expanded=!state.Folded.Contains(node.Key);
        foreach(var child in node.Children)ApplyOutlineNode(child,state);
    }
    static void ApplyOutlineItem(TreeViewItem item,OutlineState state){
        var jump=item.Tag as OutlineJump;
        if(jump!=null)item.IsExpanded=!state.Folded.Contains(jump.Key);
        foreach(object entry in item.Items){var child=entry as TreeViewItem;if(child!=null)ApplyOutlineItem(child,state);}
    }
    void SelectOutlineKey(string key){
        TreeViewItem item=OutlineItemForKey(key);
        if(item==null)return;
        outlineRestoring=true;
        try{item.IsSelected=true;}finally{outlineRestoring=false;}
    }
    TreeViewItem OutlineItemForKey(string key){
        foreach(object entry in outline.Items){
            var item=entry as TreeViewItem;
            if(item!=null){var found=OutlineItemWithKey(item,key);if(found!=null)return found;continue;}
            var node=entry as SourceOutlineNode;
            if(node==null)continue;
            var container=outline.ItemContainerGenerator.ContainerFromItem(node) as TreeViewItem;
            var match=OutlineNodeContainer(container,node,key);
            if(match!=null)return match;
        }
        return null;
    }
    static TreeViewItem OutlineItemWithKey(TreeViewItem item,string key){
        var jump=item.Tag as OutlineJump;
        if(jump!=null&&jump.Key==key)return item;
        foreach(object entry in item.Items){var child=entry as TreeViewItem;if(child==null)continue;var found=OutlineItemWithKey(child,key);if(found!=null)return found;}
        return null;
    }
    static TreeViewItem OutlineNodeContainer(TreeViewItem container,SourceOutlineNode node,string key){
        if(container==null)return null;
        if(node.Key==key)return container;
        if(!container.IsExpanded)return null;
        foreach(var child in node.Children){
            var next=container.ItemContainerGenerator.ContainerFromItem(child) as TreeViewItem;
            var found=OutlineNodeContainer(next,child,key);
            if(found!=null)return found;
        }
        return null;
    }
}}
