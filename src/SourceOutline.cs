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
using System.Windows.Documents;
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
    int outlineStructuralGeneration,outlinePublishedGeneration;
    TextDocument outlinePublishedDocument;
    string sourceOutlineStyle;
    Task sourceOutlineTask;
    List<SourceOutlineNode> pendingSourceOutlineNodes;
#if PROBES
    internal Exception LastSourceOutlineError;
#endif
    bool outlineRestoring;
    TreeViewItem outlinePressedItem;
    Point outlineDragStartPoint;
    int outlineDragSourceIndex,outlineDropIndex=-1;
    bool outlinePressCanDrag,outlinePressCanCopy,outlineDragging,outlineDropAfter;
    HeadingStructure dragHeadings;
    OutlineDropLine outlineDropLine;
    AdornerLayer outlineDropLayer;
    ScrollViewer outlineDragScroller;
    DispatcherTimer outlineDragScrollTimer;
    sealed class OutlineDropLine : Adorner {
        internal Rect Edge;
        internal OutlineDropLine(UIElement owner):base(owner){
            IsHitTestVisible=false;SnapsToDevicePixels=true;SetResourceReference(TextElement.ForegroundProperty,"Accent");
        }
        protected override void OnRender(DrawingContext dc){dc.DrawRectangle((Brush)GetValue(TextElement.ForegroundProperty),null,Edge);}
    }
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
        if(!restart&&smallOutlineRefreshDocument==document)return;
        outlineStructuralGeneration++;
        if(PlainText||outline.Visibility!=Visibility.Visible||outlineFilesTab||!IsSmallOutlineDocument(document)){
            RefreshOutline();return;
        }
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
        CancelOutlineDrag();
        UnhookOutlineCaret();outlineHeadingAnchors=null;outlineHeadingItems=null;
        outline.ItemsSource=null;outline.Items.Clear();outline.ItemTemplate=null;outline.ItemContainerStyle=null;displayedOutlineDocument=null;displayedOutlineVersion=null;
        outlinePublishedDocument=null;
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
        list.ContextMenuOpening+=OutlineFilterMenuOpening;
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
            outlineStructuralGeneration++;
            UnhookOutlineSourceDocumentChanged(null);
            outlineDocChangedSource=next;
            if(next!=null){outlineDocChangedHandler=OutlineSourceDocumentChanged;next.DocumentChanged+=outlineDocChangedHandler;}
        }
        HookOutlineDocument();
    }
    void OutlineSourceDocumentChanged(object sender,EventArgs args){
        outlineStructuralGeneration++;
        CancelOutlineDrag();
        if(Object.ReferenceEquals(outlineDocChangedSource,source))HookOutlineDocument();
    }
    void SetupSourceOutline(){
        outline.Loaded+=delegate{HookOutlineSideways();};
        VirtualizingStackPanel.SetIsVirtualizing(outline,true);VirtualizingStackPanel.SetVirtualizationMode(outline,VirtualizationMode.Recycling);ScrollViewer.SetCanContentScroll(outline,true);
        outline.SelectedItemChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<object> args){if(outlineRestoring||outlinePressedItem!=null)return;var node=args.NewValue as SourceOutlineNode;if(node==null||!CodeMode||displayedOutlineDocument!=source.Document||displayedOutlineVersion==null)return;
            SelectOutlineOffset(displayedOutlineVersion.MoveOffsetTo(source.Document.Version,node.Offset));
        };
        outline.PreviewMouseLeftButtonDown+=OutlineChapterPress;
        outline.PreviewMouseMove+=OutlineChapterMotion;
        outline.PreviewMouseLeftButtonUp+=OutlineChapterRelease;
        outline.LostMouseCapture+=delegate{if(outlineDragging&&!outline.IsMouseCaptured)CancelOutlineDrag();};
        /* A quick pull can leave the outline before its first MouseMove. */
        outline.MouseLeave+=delegate(object sender,MouseEventArgs args){if(!outlineDragging)OutlineChapterMotion(sender,args);if(!outlineDragging)CancelOutlineDrag();};
        outline.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape&&outlinePressedItem!=null){CancelOutlineDrag();e.Handled=true;}};
        outline.ContextMenuOpening+=OutlineMenuOpening;
        outline.IsVisibleChanged+=delegate{
            if(outline.Visibility!=Visibility.Visible)ClearClosedOutline();
            else HookOutlineCaret();
        };
        SyncOutlineDocumentHook();
        Closed+=delegate{UnhookOutlineSourceDocumentChanged(null);UnhookOutlineDocument();CancelSourceOutline();ClearOutlineItems();};
    }
    protected override void OnPreviewKeyDown(KeyEventArgs e){
        if(outlineDragging&&SearchKey(e.Key,e.ImeProcessedKey)==Key.Escape){CancelOutlineDrag();e.Handled=true;return;}
        base.OnPreviewKeyDown(e);
    }
    bool OutlineMoveEditable(){
        return editing&&!PlainText&&!documentOperationBusy&&!IsDocumentDialogOpen&&!outlineFilesTab&&String.IsNullOrEmpty(outlineSearchQuery)&&
            source!=null&&source.Document!=null&&!source.IsReadOnly;
    }
    bool OutlineMoveReady(){
        return OutlineMoveEditable()&&OutlineStructureCurrent();
    }
    bool OutlineStructureCurrent(){
        return !sourceOutlineDirty&&ReferenceEquals(displayedOutlineDocument,source.Document)&&
            ReferenceEquals(outlinePublishedDocument,source.Document)&&displayedOutlineVersion!=null&&
            outlinePublishedGeneration==outlineStructuralGeneration&&!HasPendingLargeOutlineBuild();
    }
    bool HasPendingLargeOutlineBuild(){
        return sourceOutlineCancellation!=null||pendingSourceOutlineNodes!=null;
    }
    int OutlineRowCurrentOffset(object row){
        var document=source.Document;
        var item=row as TreeViewItem;
        var jump=item==null?null:item.Tag as OutlineJump;
        var node=(item==null?row:item.DataContext) as SourceOutlineNode;
        var rowDocument=jump!=null?jump.Document:displayedOutlineDocument;
        if((jump==null&&node==null)||!ReferenceEquals(rowDocument,document))return -1;
        var anchor=jump!=null?jump.StateAnchor:node.StateAnchor;
        int offset;
        if(anchor!=null)return anchor.TryLineOffset(document,out offset)?offset:-1;
        var version=jump!=null?jump.Version:displayedOutlineVersion;
        return version!=null&&version.BelongsToSameDocumentAs(document.Version)
            ?version.MoveOffsetTo(document.Version,jump!=null?jump.Offset:node.Offset):-1;
    }
    void OutlineChapterPress(object sender,MouseButtonEventArgs e){
        CancelOutlineDrag();
        Point position=e.GetPosition(outline);
        var hit=e.OriginalSource as DependencyObject;
        if((OutlineMoveEditable()||!editing&&OutlineCopyAllowed())&&!OutlineStructureCurrent()&&IsSmallOutlineDocument(source.Document)){
            RefreshOutline();
            outline.UpdateLayout();
            hit=outline.InputHitTest(position) as DependencyObject;
        }
        var row=OutlineRowUnder(hit);
        if(row==null||OutlineOnExpander(hit,row))return;
        PressOutlineRow(row,position);
    }
    void PressOutlineRow(TreeViewItem row,Point position){
        outlinePressedItem=row;outlineDragStartPoint=position;
        outlinePressCanDrag=OutlineMoveReady()&&OutlineRowCurrentOffset(row)>=0;
        outlinePressCanCopy=OutlineCopyReady()&&OutlineRowCurrentOffset(row)>=0;
    }
    void OutlineChapterMotion(object sender,MouseEventArgs e){
        if(outlinePressedItem==null)return;
        if(e.LeftButton!=MouseButtonState.Pressed){CancelOutlineDrag();return;}
        if(MoveOutlinePress(e.GetPosition(outline)))e.Handled=true;
    }
    bool MoveOutlinePress(Point p){
        if(!outlineDragging){
            if(!outlinePressCanDrag&&!outlinePressCanCopy||Math.Abs(p.X-outlineDragStartPoint.X)<SystemParameters.MinimumHorizontalDragDistance&&
                Math.Abs(p.Y-outlineDragStartPoint.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            if(!(outlinePressCanDrag?OutlineMoveReady():OutlineCopyReady())){CancelOutlineDrag();RefreshOutline();return false;}
            dragHeadings=OutlineReorder.Capture(source.Document);
            outlineDragSourceIndex=OutlineReorder.FindHeadingIndexByOffset(dragHeadings.Entries,OutlineRowCurrentOffset(outlinePressedItem));
            if(!OutlineReorder.CanCopy(source.Document,dragHeadings.Entries,outlineDragSourceIndex)){
                outlinePressCanDrag=outlinePressCanCopy=false;dragHeadings=null;
                return false;
            }
            if(!outline.CaptureMouse()){CancelOutlineDrag();return false;}
            outlineDragging=true;outlineDragScroller=ScrollViewerIn(outline);
        }
        TrackOutlineDrag(p);
        return true;
    }
    int OutlineScrollDirection(Point p){
        if(outlineDragScroller==null||p.X<0||p.X>=outline.ActualWidth||p.Y<0||p.Y>=outline.ActualHeight)return 0;
        if(p.Y<20&&outlineDragScroller.VerticalOffset>0)return -1;
        if(p.Y>=outline.ActualHeight-20&&outlineDragScroller.VerticalOffset<outlineDragScroller.ScrollableHeight)return 1;
        return 0;
    }
    void OutlineScrollTick(object sender,EventArgs e){
        Point p=Mouse.GetPosition(outline);int direction=OutlineScrollDirection(p);
        if(direction<0)outlineDragScroller.LineUp();else if(direction>0)outlineDragScroller.LineDown();
        TrackOutlineDrag(p);
    }
    void UpdateOutlineDrop(Point p){
        outlineDropIndex=-1;
        if(OutlineScrollDirection(p)!=0){
            if(outlineDragScrollTimer==null){
                outlineDragScrollTimer=new DispatcherTimer(DispatcherPriority.Input,Dispatcher){Interval=TimeSpan.FromMilliseconds(90)};
                outlineDragScrollTimer.Tick+=OutlineScrollTick;
            }
            outlineDragScrollTimer.Start();
        }else if(outlineDragScrollTimer!=null)outlineDragScrollTimer.Stop();
        TreeViewItem row;bool bottom,firstChild;double edge;
        if(OutlineMoveReady()&&ReferenceEquals(dragHeadings.Version,source.Document.Version)&&OutlineSlotAt(p,out row,out bottom,out firstChild,out edge)){
            int offset=OutlineRowCurrentOffset(firstChild?row.Items[0]:row);
            int index=OutlineReorder.FindHeadingIndexByOffset(dragHeadings.Entries,offset);
            outlineDropAfter=bottom&&!firstChild;
            if(OutlineReorder.CanMove(source.Document,dragHeadings.Entries,outlineDragSourceIndex,index,outlineDropAfter,null)){
                outlineDropIndex=index;
                ShowOutlineDropLine(edge,outlineDragScroller);
            }
        }
        if(outlineDropIndex<0&&outlineDropLine!=null)outlineDropLine.Visibility=Visibility.Hidden;
        outline.Cursor=outlineDropIndex<0?Cursors.No:Cursors.SizeNS;
    }
    bool OutlineSlotAt(Point p,out TreeViewItem row,out bool bottom,out bool firstChild,out double edge){
        bottom=firstChild=false;edge=0;
        row=OutlineRowUnder(outline.InputHitTest(p) as DependencyObject);
        if(row==null)row=OutlineRowUnder(outline.InputHitTest(new Point(p.X,p.Y-2)) as DependencyObject)??OutlineRowUnder(outline.InputHitTest(new Point(p.X,p.Y+2)) as DependencyObject);
        var header=row==null||row.Template==null?null:row.Template.FindName("Row",row) as FrameworkElement;
        if(header==null)return false;
        Point origin=header.TranslatePoint(new Point(),outline);
        double slotTop=origin.Y-header.Margin.Top,slotBottom=origin.Y+header.ActualHeight+header.Margin.Bottom;
        if(!(p.Y>=slotTop&&p.Y<=slotBottom))return false;
        bottom=p.Y>=(slotTop+slotBottom)/2;
        firstChild=bottom&&row.IsExpanded&&row.HasItems;
        edge=bottom?slotBottom:slotTop;
        return true;
    }
    void ShowOutlineDropLine(double edge,ScrollViewer scroller){
        if(outlineDropLine==null){
            outlineDropLayer=AdornerLayer.GetAdornerLayer(outline);
            if(outlineDropLayer!=null){outlineDropLine=new OutlineDropLine(outline);outlineDropLayer.Add(outlineDropLine);}
        }
        if(outlineDropLine==null)return;
        Point clipOrigin=scroller!=null?scroller.TranslatePoint(new Point(),outline):new Point();
        double viewWidth=scroller!=null&&scroller.ViewportWidth>0?scroller.ViewportWidth:outline.ActualWidth;
        double viewHeight=scroller!=null&&scroller.ViewportHeight>0?scroller.ViewportHeight:outline.ActualHeight;
        double left=clipOrigin.X+Math.Min(8,Math.Max(0,viewWidth/2));
        double width=Math.Max(0,clipOrigin.X+viewWidth-left-Math.Min(8,Math.Max(0,viewWidth/2)));
        double y=Math.Round(edge)-1;
        if(y<clipOrigin.Y)y=clipOrigin.Y;
        else if(y>clipOrigin.Y+viewHeight-2)y=Math.Max(clipOrigin.Y,clipOrigin.Y+viewHeight-2);
        outlineDropLine.Edge=new Rect(left,y,width,2);
        outlineDropLine.Visibility=Visibility.Visible;outlineDropLine.InvalidateVisual();
    }
    void RemoveOutlineDropLine(){
        if(outlineDropLine!=null){outlineDropLayer.Remove(outlineDropLine);outlineDropLine=null;outlineDropLayer=null;}
    }
    internal void CancelOutlineDrag(){
        bool wasDragging=outlineDragging;
        outlineDragging=false;outlinePressedItem=null;outlinePressCanDrag=false;outlinePressCanCopy=false;dragHeadings=null;outlineDropIndex=-1;
        if(outlineDragScrollTimer!=null)outlineDragScrollTimer.Stop();
        outlineDragScroller=null;
        RemoveOutlineDropLine();ClearChapterDrop();
        if(wasDragging){outline.ClearValue(FrameworkElement.CursorProperty);if(outline.IsMouseCaptured)outline.ReleaseMouseCapture();}
    }
    void OutlineChapterRelease(object sender,MouseButtonEventArgs e){
        if(ReleaseOutlinePress(e.GetPosition(outline)))e.Handled=true;
    }
    bool ReleaseOutlinePress(Point p){
        var pressed=outlinePressedItem;
        if(pressed==null)return false;
        if(!outlineDragging){
            CancelOutlineDrag();
            if(OutlineRowUnder(outline.InputHitTest(p) as DependencyObject)==pressed)OpenOutlineRow(pressed);
        }else ReleaseOutlineDrag(p,pressed);
        return true;
    }
    void ReleaseOutlineDrag(Point p,TreeViewItem pressed){
        TrackOutlineDrag(p);
        var model=dragHeadings;int from=outlineDragSourceIndex,to=outlineDropIndex;bool after=outlineDropAfter,movable=outlinePressCanDrag;
        var drop=chapterDrop;
        CancelOutlineDrag();
        if(drop!=null)CommitChapterDrop(model,from,drop);
        else if(!movable){if(OutlineRowUnder(outline.InputHitTest(p) as DependencyObject)==pressed)OpenOutlineRow(pressed);}
        else if(!OutlineMoveReady()||!ReferenceEquals(model.Version,source.Document.Version))RefreshOutline();
        else if(to>=0)MoveOutlineChapter(model,from,to,after);
    }
    void OpenOutlineRow(TreeViewItem row){
        outlineRestoring=true;
        try{row.IsSelected=true;}finally{outlineRestoring=false;}
        JumpOutlineItem(row);
    }
    bool MoveOutlineChapter(HeadingStructure model,int from,int to,bool after){
        bool moved=false;
        var owner=source;var doc=owner.Document;
        if(from<0||to<0||from>=model.Entries.Count||to>=model.Entries.Count)return false;
        int srcOffset=model.Entries[from].Offset,tgtOffset=model.Entries[to].Offset;
        owner.RunAfterComposition(delegate{
            if(source!=owner||!OutlineMoveEditable()||!ReferenceEquals(doc,source.Document)){RefreshOutline();return;}
            FlushDocumentChanges();
            if(!OutlineMoveEditable())return;
            if(!ReferenceEquals(model.Version,doc.Version)){
                int movedSrc=model.Version.MoveOffsetTo(doc.Version,srcOffset),movedTgt=model.Version.MoveOffsetTo(doc.Version,tgtOffset);
                model=OutlineReorder.Capture(doc);
                from=OutlineReorder.FindHeadingIndexByOffset(model.Entries,movedSrc);
                to=OutlineReorder.FindHeadingIndexByOffset(model.Entries,movedTgt);
                if(from<0||to<0){RefreshOutline();return;}
            }
            var plan=OutlineReorder.PlanMove(doc,model.Entries,from,to,after,documentNewline,null);
            if(plan==null){RefreshOutline();return;}
            int first=doc.GetLineByOffset(plan.SourceStartOffset).LineNumber;
            bool tail=plan.SourceEndOffset==doc.TextLength&&doc.GetLineByNumber(doc.LineCount).Length!=0;
            var descriptor=DocumentHistory.ChapterMoveDescriptor.Move(first,doc.GetLineByOffset(plan.SourceEndOffset).LineNumber+(tail?1:0)-first,plan.MapLine(first));
            int origin=CaptureNavOriginOffset();bool previous=navigatingHistory;
            navigatingHistory=true;
            try{
                int selectionStart=owner.SelectionStart,selectionLength=owner.SelectionLength;
                moved=ApplyLineRemap(doc,descriptor,delegate{return ApplyCommandResultCore(plan.Command,selectionStart,selectionLength,chapterMove:descriptor);},plan.MapOffset,plan.NewHeadingOffset);
                if(!moved)return;
            }finally{navigatingHistory=previous;SyncNavigationCaret();}
            RecordNavigationJump(plan.MapOffset(origin),plan.NewHeadingOffset);RefreshOutline();
        });
        return moved;
    }
    bool ApplyLineRemap(TextDocument doc,DocumentHistory.ChapterMoveDescriptor move,Func<bool> apply,Func<int,int> mapOffset=null,int landing=-1){
        if(mapOffset==null)mapOffset=ChapterMoveOffsetMap(doc,move);
        var folds=HeadingFold.CaptureRemap(doc);
        var marks=LineMarks.CaptureRemap(doc);var redoTop=History.PendingChapterMove(true);
        var detailsFolds=DetailsFold.CaptureRemap(doc);
        var session=LivePreviewAttached?livePreview:null;
        var visibleDetails=session==null?null:session.CaptureDetailsRemap();
        var keepView=session==null?null:session.CaptureFoldedView(move.First);
        var remapOutline=mapOffset==null?null:CaptureOutlineMoveState(doc);
        if(mapOffset!=null&&activeDocument!=null)activeDocument.NavHistory.CaptureBeforeMove(doc);
        if(!apply())return false;
        // An undo hands over a reversed copy; the original, which owns the sort order, is on the redo stack by now.
        var nextRedo=History.PendingChapterMove(true);
        marks(LineMarks.MapOf(move,!Object.ReferenceEquals(redoTop,move)&&!Object.ReferenceEquals(redoTop,nextRedo)?nextRedo:null));
        if(remapOutline!=null)remapOutline(mapOffset);
        detailsFolds(move.MapLine);
        if(session!=null&&!session.IsDisposed)visibleDetails(move.MapLine);
        folds(move.MapLine);
        if(mapOffset!=null&&activeDocument!=null)activeDocument.NavHistory.RemapAfterMove(doc,mapOffset);
        if(landing>=0){
            JumpLiveAnchor(source,landing);
            if(keepView!=null)QueueCaretRowVisible();
        }else if(keepView!=null)keepView();
        if(textGutter!=null)textGutter.InvalidateIfChanged();
        return true;
    }
    static Func<int,int> ChapterMoveOffsetMap(TextDocument doc,DocumentHistory.ChapterMoveDescriptor move){
        if(!move.WholeBlocks)return null;
        int lo=move.First,hi=Math.Min(doc.LineCount,move.LastTouched);
        var starts=new int[Math.Max(0,hi-lo+1)];var ends=new int[starts.Length];
        var line=starts.Length==0?null:doc.GetLineByNumber(lo);
        for(int i=0;i<starts.Length;i++){starts[i]=line.Offset;ends[i]=line.EndOffset;line=line.NextLine;}
        int regionEnd=line==null?Int32.MaxValue:line.Offset;
        return delegate(int p){
            if(starts.Length==0||p<starts[0])return Math.Min(p,doc.TextLength);
            if(p>=regionEnd)return -1;
            int i=Array.BinarySearch(starts,p);if(i<0)i=~i-1;
            int n=move.MapLine(lo+i);
            if(n<1||n>doc.LineCount)return -1;
            var target=doc.GetLineByNumber(n);
            return p==starts[i]?target.Offset:Math.Max(target.Offset,target.EndOffset-Math.Max(0,ends[i]-p));
        };
    }
#if PROBES
    internal bool ProbeMoveOutlineChapter(int sourceHeadingIndex,int targetHeadingIndex,bool insertAfter,Action meanwhile=null){
        if(!OutlineMoveReady())return false;
        var model=HeadingStructure.Capture(source.Document,CancellationToken.None);
        if(meanwhile!=null)meanwhile();
        return MoveOutlineChapter(model,sourceHeadingIndex,targetHeadingIndex,insertAfter);
    }
#endif
    bool RefreshLargeSourceOutline(){
        CancelOutlineDrag();
        var document=source.Document;
        if(IsSmallOutlineDocument(document)){CancelSourceOutlineBuild();return false;}
        var version=document.Version;
        string style=ViewSignature+"|"+outline.Width;
        if(sourceOutlineDocument==document&&Object.ReferenceEquals(sourceOutlineVersion,version)&&sourceOutlineStyle==style){
            if(pendingSourceOutlineNodes!=null){PublishSourceOutline(pendingSourceOutlineNodes);pendingSourceOutlineNodes=null;return true;}
            if(sourceOutlineCancellation!=null||OutlineStructureCurrent()&&Object.ReferenceEquals(displayedOutlineVersion,version))return true;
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
            ClearOutlineItems();outline.ItemTemplate=template;outline.ItemContainerStyle=style;displayedOutlineDocument=sourceOutlineDocument;displayedOutlineVersion=sourceOutlineVersion;outline.ItemsSource=nodes;
            PublishOutlineCurrentIndex();
            PublishOutlineHeadings(nodes,sourceOutlineDocument,sourceOutlineVersion);
            PublishOutlineModel(nodes,sourceOutlineDocument,sourceOutlineVersion);
            ApplyOutlineState(state);
            outlinePublishedDocument=displayedOutlineDocument;outlinePublishedGeneration=outlineStructuralGeneration;
    }
    internal sealed class OutlineStateAnchor {
        readonly TextAnchor start,end;
        internal OutlineStateAnchor(TextAnchor start,TextAnchor end){this.start=start;this.end=end;}
        internal bool TryLineOffset(TextDocument document,out int offset){
            offset=-1;
            if(start.IsDeleted||end.IsDeleted||end.Offset<=start.Offset)return false;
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
        if(EditorOwnsComposition()){
            var doc=source.Document;var version=doc.Version;
            RunAfterEditorComposition("outline jump",delegate{
                if(source!=null&&ReferenceEquals(source.Document,doc))JumpLiveAnchor(version.MoveOffsetTo(doc.Version,offset));
            });
            return;
        }
        JumpLiveAnchor(offset);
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
        outlinePublishedDocument=document;outlinePublishedGeneration=outlineStructuralGeneration;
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
    Action<Func<int,int>> CaptureOutlineMoveState(TextDocument document){
        var displayed=displayedOutlineDocument==document?CaptureOutlineState():null;
        var saved=activeDocument==null?null:activeDocument.OutlineState;
        var offsets=new Dictionary<OutlineStateAnchor,int>();
        CaptureOutlineMoveOffsets(displayed,document,offsets);
        CaptureOutlineMoveOffsets(saved,document,offsets);
        return delegate(Func<int,int> mapOffset){
            var anchors=new Dictionary<OutlineStateAnchor,OutlineStateAnchor>();
            foreach(var entry in offsets){int at=mapOffset(entry.Value);if(at>=0)anchors.Add(entry.Key,CreateOutlineStateAnchor(document,at));}
            if(displayedOutlineDocument==document&&outlineHeadingItems!=null){
                foreach(var row in outlineHeadingItems){
                    var node=row as SourceOutlineNode;
                    var jump=node==null?((TreeViewItem)row).Tag as OutlineJump:null;
                    OutlineStateAnchor replacement;
                    if(node!=null&&node.StateAnchor!=null&&anchors.TryGetValue(node.StateAnchor,out replacement))node.StateAnchor=replacement;
                    else if(jump!=null&&jump.StateAnchor!=null&&anchors.TryGetValue(jump.StateAnchor,out replacement))jump.StateAnchor=replacement;
                }
            }
            if(saved!=null&&saved.Document==document){
                for(int i=0;i<saved.Anchors.Count;i++){
                    var entry=saved.Anchors[i];OutlineStateAnchor replacement;
                    if(anchors.TryGetValue(entry.Value,out replacement))saved.Anchors[i]=new KeyValuePair<string,OutlineStateAnchor>(entry.Key,replacement);
                }
            }
        };
    }
    static void CaptureOutlineMoveOffsets(OutlineState state,TextDocument document,Dictionary<OutlineStateAnchor,int> offsets){
        if(state==null||state.Document!=document)return;
        RebuildOutlinePositions(state);
        foreach(var entry in state.Anchors){
            if(state.Selected!=entry.Key&&!state.Folded.Contains(entry.Key))continue;
            int offset;
            if(entry.Value.TryLineOffset(document,out offset)&&!state.AmbiguousPositions.Contains(offset))offsets[entry.Value]=offset;
        }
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
        var document=displayedOutlineDocument;var publication=publishedOutlineNodes;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            if(outline.Visibility!=Visibility.Visible||outlineFilesTab||source==null||!ReferenceEquals(source.Document,document)||
               !ReferenceEquals(displayedOutlineDocument,document)||!ReferenceEquals(publishedOutlineNodes,publication))return;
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
