using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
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

    sealed class Offsets {
        internal readonly int[] Values;
        internal TextDocument Document;
        internal ITextSourceVersion Version;
        internal Offsets(int length){Values=new int[length];}
    }
    static readonly ConditionalWeakTable<TextAnchor[],Offsets> offsets=new ConditionalWeakTable<TextAnchor[],Offsets>();
    internal static int[] Register(TextAnchor[] anchors,TextDocument document){
        var index=offsets.GetValue(anchors,delegate(TextAnchor[] a){return new Offsets(a.Length);});
        index.Document=document;index.Version=document.Version;
        return index.Values;
    }
    internal static int FindCurrentHeadingIndex(TextAnchor[] anchors,int caretOffset){
        if(anchors.Length==0)return -1;
        Offsets index;
        if(!offsets.TryGetValue(anchors,out index))index=offsets.GetValue(anchors,delegate(TextAnchor[] a){return new Offsets(a.Length);});
        var values=index.Values;
        bool current=index.Document!=null&&Object.ReferenceEquals(index.Version,index.Document.Version);
        if(!current&&index.Document!=null){index.Document=null;index.Version=null;}
        int lo=0,hi=anchors.Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            int value=values[mid];
            if(!current&&value==0)value=values[mid]=anchors[mid].Offset;
            if(value<=caretOffset)lo=mid+1;else hi=mid;
        }
        if(current||(lo==0||anchors[lo-1].Offset<=caretOffset)&&(lo==anchors.Length||anchors[lo].Offset>caretOffset))return lo-1;
        lo=0;hi=anchors.Length;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if((values[mid]=anchors[mid].Offset)<=caretOffset)lo=mid+1;else hi=mid;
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
        static readonly PropertyChangedEventArgs currentChanged=new PropertyChangedEventArgs("IsCurrent"),weightChanged=new PropertyChangedEventArgs("Weight");
        public string Title {get;set;}
        public int Level {get;set;}
        public List<SourceOutlineNode> Children {get;set;}
        bool expanded;
        public bool Expanded {
            get{return expanded;}
            set{
                if(expanded==value)return;
                expanded=value;
                var changed=PropertyChanged;if(changed!=null)changed(this,new PropertyChangedEventArgs("Expanded"));
            }
        }
        internal void Rebase(OutlineModel model){
            Model=model;
            var entry=model.Entries[Slot];Offset=entry.Offset;
            if(Title==entry.Title)return;
            Title=entry.Title;
            var changed=PropertyChanged;
            if(changed!=null){changed(this,new PropertyChangedEventArgs("Title"));changed(this,new PropertyChangedEventArgs("Label"));}
        }
        public string Label {get{return "H"+Level+" "+Title;}}
        public FontWeight Weight {get{return Level==1||isCurrent?FontWeights.SemiBold:FontWeights.Normal;}}
        internal int Offset;
        internal OutlineModel Model;
        internal int Slot;
        internal string AnchorTitle {get{return Model.Entries[Slot].AnchorTitle;}}
        internal string Key {get{return Model.Keys.Value[Slot];}}
        internal OutlineStateAnchor StateAnchor;
        bool isCurrent;
        public event PropertyChangedEventHandler PropertyChanged;
        public bool IsCurrent {
            get{return isCurrent;}
            set{
                if(isCurrent==value)return;
                isCurrent=value;
                var changed=PropertyChanged;if(changed!=null){changed(this,currentChanged);changed(this,weightChanged);}
            }
        }
    }
    CancellationTokenSource sourceOutlineCancellation;
    TextDocument sourceOutlineDocument;
    ITextSourceVersion sourceOutlineVersion;
    TextDocument displayedOutlineDocument;ITextSourceVersion displayedOutlineVersion;
    int outlineStructuralGeneration,outlinePublishedGeneration;
    TextDocument outlinePublishedDocument;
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
            smallOutlineRefreshTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher){Interval=EditorIdleDelay};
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
        RefreshOutlineCore();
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
        sourceOutlineDocument=null;sourceOutlineVersion=null;pendingSourceOutlineNodes=null;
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
            var model=await Task.Run(delegate{return ScanOutlineModel(snapshot,pending.Token);},pending.Token);
            if(pending.IsCancellationRequested||tocHeadingsCancellation!=pending||source==null||PlainText||source.Document!=document)return;
            PublishOutlineHeadings(model,document,version);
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
        if(raw.IndexOf(':')<0)return MarkdownPlainText.ConvertInline(raw,null,references);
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
    void PublishOutlineHeadings(OutlineModel model,TextDocument document,ITextSourceVersion version){
        tocData=new MarkdownLivePreview.TocData(model==null?new MarkdownLivePreview.TocEntry[0]:model.Toc,version,document);
        if(livePreview!=null&&LivePreviewAttached&&livePreview.TocSeen)livePreview.Update(LiveSettings());
    }
    internal static List<MarkdownLivePreview.TocEntry> ScanTocEntries(string text){
        if(text==null)return new List<MarkdownLivePreview.TocEntry>();
        return new List<MarkdownLivePreview.TocEntry>(ScanOutlineModel(new StringTextSource(text),CancellationToken.None).Toc);
    }
    TextAnchor[] outlineHeadingAnchors;
    object[] outlineHeadingItems;
    int outlineCurrentIndex=-1;
    SourceEditor outlineCaretSource;
    DispatcherTimer outlineCurrentTimer;
    sealed class TabOutline {
        internal ITextSourceVersion Version;
        internal List<SourceOutlineNode> Nodes;
        internal object[] Items;
        internal TextAnchor[] Anchors;
        internal bool Virtual;
    }
    ConditionalWeakTable<TextDocument,TabOutline> tabOutlines;
    List<SourceOutlineNode> displayedOutlineNodes;
    int outlinePublication;
    void ClearOutlineItems(){
        CancelOutlineDrag();
        UnhookOutlineCaret();
        if(!fileOpenClosed&&!releasingSurface&&outlinePanelOpen&&source!=null&&displayedOutlineDocument!=null&&
            displayedOutlineDocument!=source.Document&&displayedOutlineDocument==outlinePublishedDocument&&
            ReferenceEquals(displayedOutlineVersion,displayedOutlineDocument.Version)){
            if(tabOutlines==null)tabOutlines=new ConditionalWeakTable<TextDocument,TabOutline>();
            tabOutlines.Remove(displayedOutlineDocument);
            tabOutlines.Add(displayedOutlineDocument,new TabOutline {Version=displayedOutlineVersion,Nodes=displayedOutlineNodes,
                Items=outlineHeadingItems,Anchors=outlineHeadingAnchors,Virtual=outline.ItemsSource!=null});
        }
        outlinePublication++;displayedOutlineNodes=null;outlineHeadingAnchors=null;outlineHeadingItems=null;
        outline.ItemsSource=null;outline.Items.Clear();outline.ItemTemplate=null;outline.ItemContainerStyle=null;displayedOutlineDocument=null;displayedOutlineVersion=null;
        outlinePublishedDocument=null;
        PublishOutlineModel(null,null,null);
    }
    bool RestoreTabOutline(TextDocument document){
        TabOutline cached;
        if(tabOutlines==null||!tabOutlines.TryGetValue(document,out cached))return false;
        tabOutlines.Remove(document);
        if(!ReferenceEquals(document.Version,cached.Version))return false;
        CancelSourceOutlineBuild();
        var state=TakeOutlineState(document);
        ClearOutlineItems();
        displayedOutlineDocument=document;displayedOutlineVersion=cached.Version;
        outlineHeadingItems=cached.Items;outlineHeadingAnchors=cached.Anchors;
        outlineRestoring=true;
        try{
            if(cached.Virtual)BindVirtualOutline(cached.Nodes);
            else foreach(var root in cached.Nodes)outline.Items.Add(cached.Items[root.Slot]);
        }finally{outlineRestoring=false;}
        HookOutlineCaret();
        FinishSourceOutline(cached.Nodes,state);
        return true;
    }
    List<SourceOutlineNode> publishedOutlineNodes;TextDocument publishedOutlineDocument;ITextSourceVersion publishedOutlineVersion;
    OutlineModel publishedOutlineModel;
    ListBox outlineFilterTree;Grid outlineFilterHost;TextBlock outlineFilterEmpty;List<OutlineFilterRow> outlineFilterRows;
    OutlineFilterIndex outlineFilterIndex;
    internal sealed class OutlineFilterRow {
        internal static readonly List<OutlineFilterRow> EmptyChildren=new List<OutlineFilterRow>();
        internal readonly OutlineFilterList View;
        internal readonly int Slot;
        int position;
        List<OutlineFilterRow> children;
        internal OutlineFilterRow(OutlineFilterList view,int slot){View=view;Slot=slot;}
        public string Title {get{return View.Entries[Slot].Title;}}
        public string Query {get{return View.Query;}}
        public int Level {get{return View.Entries[Slot].Level;}}
        internal int Depth {get{return View.Entries[Slot].Depth;}}
        internal int Offset {get{return View.Entries[Slot].Offset;}}
        public bool Matched {get;private set;}
        internal void Show(int at,bool matched){
            position=at;Matched=matched;
            if(children!=null)children.Clear();
        }
        public List<OutlineFilterRow> Children {
            get{
                int first=position+1;
                var entries=View.Entries;
                if(first>=View.Count||entries[View[first].Slot].Parent!=Slot)return EmptyChildren;
                if(children==null)children=new List<OutlineFilterRow>(entries[Slot].ChildCount);
                if(children.Count==0){
                    int end=entries[Slot].End;
                    for(int i=first;i<View.Count&&View[i].Slot<end;i++)
                        if(entries[View[i].Slot].Parent==Slot)children.Add(View[i]);
                }
                return children;
            }
        }
        public FontWeight Weight {get{return Level==1?FontWeights.SemiBold:FontWeights.Normal;}}
    }
    internal sealed class OutlineFilterList : List<OutlineFilterRow>,INotifyCollectionChanged {
        static readonly NotifyCollectionChangedEventArgs reset=new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset);
        internal readonly OutlineEntry[] Entries;
        internal string Query;
        internal OutlineFilterList(OutlineEntry[] entries,int capacity):base(capacity){Entries=entries;}
        public event NotifyCollectionChangedEventHandler CollectionChanged;
        internal event Action QueryChanged;
        internal void Notify(bool rebuilt){
            var changed=CollectionChanged;
            if(rebuilt&&changed!=null)changed(this,reset);
            var repaint=QueryChanged;
            if(repaint!=null)repaint();
        }
    }
    static OutlineModel ModelOfOutline(List<SourceOutlineNode> nodes){
        return nodes==null||nodes.Count==0?null:nodes[0].Model;
    }
    void PublishOutlineModel(List<SourceOutlineNode> nodes,TextDocument document,ITextSourceVersion version){
        var model=ModelOfOutline(nodes);
        if(model!=publishedOutlineModel||document!=publishedOutlineDocument||!ReferenceEquals(version,publishedOutlineVersion))outlineFilterIndex=null;
        publishedOutlineModel=model;
        publishedOutlineNodes=nodes;publishedOutlineDocument=document;publishedOutlineVersion=version;RefreshOutlineSearchView();
    }
    void SetOutlineSearchQuery(string query){outlineSearchQuery=query??String.Empty;RefreshOutlineSearchView();}
    sealed class OutlineFilterIndex {
        const int WordBits=sizeof(ulong)*8;
        internal readonly OutlineModel Model;
        internal readonly OutlineFilterList Flat;
        internal readonly List<OutlineFilterRow> Roots;
        internal OutlineFilterRow First;
        internal int Matches;
        readonly OutlineFilterRow[] rows;
        readonly bool[] ascii;
        readonly int words,maxTitle;
        readonly string[] queries=new string[WordBits];
        readonly ulong[] hits;
        int nextSlot,active=-1,shown;
        bool listChanged;
        internal OutlineFilterIndex(OutlineModel model){
            Model=model;Flat=new OutlineFilterList(model.Entries,model.Count);Roots=new List<OutlineFilterRow>(model.RootCount);
            rows=new OutlineFilterRow[model.Count];ascii=new bool[model.Count];
            words=(model.Count+WordBits-1)/WordBits;
            hits=new ulong[(WordBits+1)*words];
            for(int i=0;i<model.Count;i++){
                string title=model.Entries[i].Title;
                if(title.Length>maxTitle)maxTitle=title.Length;
                int p=0;while(p<title.Length&&title[p]<128)p++;
                ascii[i]=p==title.Length;
            }
        }
        int FindHits(string query){
            if(query.Length>maxTitle)return WordBits*words;
            int slot=Array.IndexOf(queries,query);
            if(slot>=0)return slot*words;
            if(nextSlot*words==active)nextSlot=(nextSlot+1)%WordBits;
            slot=nextSlot;nextSlot=(nextSlot+1)%WordBits;
            int start=slot*words;
            var matcher=FolderSearchQueryMatcher.Create(query);
            bool refine=active>=0&&matcher.UseFastAsciiForAsciiName&&query.StartsWith(Flat.Query,StringComparison.Ordinal);
            for(int w=0;w<words;w++){
                ulong candidates=refine?hits[active+w]:UInt64.MaxValue;
                ulong found=0;
                int first=w*WordBits,stop=Math.Min(first+WordBits,rows.Length);
                for(int i=first;i<stop&&candidates!=0;i++,candidates>>=1){
                    if((candidates&1)==0)continue;
                    string title=Model.Entries[i].Title;
                    if(query.Length>title.Length)continue;
                    if(ascii[i]?matcher.Matches(title,true):title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
                        found|=1UL<<(i-first);
                }
                hits[start+w]=found;
            }
            queries[slot]=query;
            return start;
        }
        void Append(int index,bool matched){
            var row=rows[index];
            if(row==null)row=rows[index]=new OutlineFilterRow(Flat,index);
            row.Show(shown,matched);
            if(Model.Entries[index].Parent<0)Roots.Add(row);
            if(shown==Flat.Count){Flat.Add(row);listChanged=true;}
            else if(Flat[shown]!=row){Flat[shown]=row;listChanged=true;}
            shown++;
        }
        internal void Filter(string query){
            if(Flat.Query==query)return;
            int next=FindHits(query);
            bool same=active>=0;
            for(int i=0;same&&i<words;i++)same=hits[active+i]==hits[next+i];
            Flat.Query=query;active=next;
            if(same){Flat.Notify(false);return;}
            First=null;Matches=0;Roots.Clear();shown=0;listChanged=false;
            int cursor=0;
            for(int w=0;w<words;w++){
                ulong bits=hits[active+w];
                for(int i=w*WordBits;bits!=0;i++,bits>>=1){
                    if((bits&1)==0)continue;
                    while(cursor<i){
                        int end=Model.Entries[cursor].End;
                        if(end<=i)cursor=end;else Append(cursor++,false);
                    }
                    Append(i,true);cursor=i+1;
                    if(First==null)First=rows[i];
                    Matches++;
                }
            }
            if(shown<Flat.Count){Flat.RemoveRange(shown,Flat.Count-shown);listChanged=true;}
            Flat.Notify(listChanged);
        }
    }
    sealed class OutlineFilterContent : StackPanel {
        readonly OutlineLevelMark mark;
        readonly FileSystemLabel label;
        OutlineFilterList view;
        OutlineFilterRow drawn;
        string drawnQuery;
        public OutlineFilterContent(){
            Orientation=Orientation.Horizontal;
            mark=new OutlineLevelMark {Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center};
            mark.SetResourceReference(OutlineLevelMark.InkProperty,"Muted");
            label=new FileSystemLabel {VerticalAlignment=VerticalAlignment.Center};
            Children.Add(mark);Children.Add(label);
            DataContextChanged+=delegate{Paint();};
            Loaded+=delegate{Paint();};
            Unloaded+=delegate{Listen(null);drawn=null;drawnQuery=null;};
        }
        void Listen(OutlineFilterList next){
            if(view==next)return;
            if(view!=null)view.QueryChanged-=Paint;
            view=next;
            if(view!=null)view.QueryChanged+=Paint;
        }
        void Paint(){
            var row=DataContext as OutlineFilterRow;
            Listen(row==null||!IsLoaded?null:row.View);
            if(row==null)return;
            string query=row.Matched?row.Query:null;
            if(drawn==row&&drawnQuery==query)return;
            if(drawn!=row){
                Margin=new Thickness(row.Depth*14,0,0,0);
                mark.Level=row.Level;label.FontWeight=row.Weight;
            }
            drawn=row;drawnQuery=query;
            SidebarHighlight.Fill(label,row.Title,query);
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
        else outlineFilterIndex=null;
        if(query.Length==0){
            if(outlineFilterHost!=null){outlineFilterHost.Visibility=Visibility.Collapsed;outlineFilterTree.ItemsSource=null;outlineFilterRows=null;outline.IsEnabled=true;}
            SetSidebarSearchStatus(false,String.Empty);return;
        }
        var nodes=publishedOutlineNodes;
        if(publishedOutlineModel!=null&&outlineFilterIndex==null)outlineFilterIndex=new OutlineFilterIndex(publishedOutlineModel);
        var index=outlineFilterIndex;
        if(index!=null&&index.Flat.Query!=query){
            if(outlineFilterTree.SelectedIndex>=0)outlineFilterTree.SelectedIndex=-1;
            index.Filter(query);
        }
        outlineFilterRows=index==null?OutlineFilterRow.EmptyChildren:index.Roots;
        if(outlineFilterTree.FontFamily.Source!=family)outlineFilterTree.FontFamily=new FontFamily(family);
        double size=FolderTree.RowFontSize(fontSize);
        if(outlineFilterTree.FontSize!=size)outlineFilterTree.FontSize=size;
        var flat=index==null?null:index.Flat;
        if(!ReferenceEquals(outlineFilterTree.ItemsSource,flat))outlineFilterTree.ItemsSource=flat;
        bool view=!outlineFilesTab&&outline.Visibility==Visibility.Visible;
        outlineFilterHost.Visibility=view?Visibility.Visible:Visibility.Collapsed;outline.IsEnabled=!view;
        outlineFilterEmpty.Visibility=nodes!=null&&outlineFilterRows.Count==0?Visibility.Visible:Visibility.Collapsed;
        SetSidebarSearchStatus(false,nodes==null?String.Empty:String.Format(T("{0}건"),index==null?0:index.Matches));
    }
    void JumpOutlineFilterRow(OutlineFilterRow row){
        if(row==null||source==null||source.Document==null||publishedOutlineDocument!=source.Document||publishedOutlineVersion==null)return;
        SelectOutlineOffset(publishedOutlineVersion.MoveOffsetTo(source.Document.Version,row.Offset));
    }
    bool JumpFirstOutlineMatch(){
        var row=outlineFilterRows==null||outlineFilterIndex==null?null:outlineFilterIndex.First;
        if(row==null)return false;
        JumpOutlineFilterRow(row);return true;
    }
    void FocusOutlineFilterList(){
        FocusSidebarSearchList(outlineFilterTree,outlineFilterHost);
    }
    static void CollectOutlineHeadingRows(ItemCollection rows,object[] items,ref int index){
        foreach(TreeViewItem item in rows){
            items[index++]=item;
            if(item.HasItems)CollectOutlineHeadingRows(item.Items,items,ref index);
        }
    }
    static void CollectOutlineHeadingNodes(List<SourceOutlineNode> nodes,object[] items){
        foreach(var node in nodes){
            items[node.Slot]=node;
            if(node.Children.Count!=0)CollectOutlineHeadingNodes(node.Children,items);
        }
    }
    static OutlineStateAnchor CreateOutlineStateAnchor(TextDocument document,int offset){
        var line=document.GetLineByOffset(offset);
        int at=line.Offset;
        var start=document.CreateAnchor(at);start.MovementType=AnchorMovementType.AfterInsertion;
        var end=document.CreateAnchor(at+line.Length);end.MovementType=AnchorMovementType.BeforeInsertion;
        return new OutlineStateAnchor(start,end);
    }
    static TextAnchor CreateOutlineHeadingAnchor(TextDocument document,int offset){
        var anchor=document.CreateAnchor(offset);anchor.SurviveDeletion=true;
        anchor.MovementType=AnchorMovementType.AfterInsertion;
        return anchor;
    }
    void PublishOutlineCurrentIndex(List<SourceOutlineNode> roots){
        var model=ModelOfOutline(roots);
        var items=new object[model==null?0:model.Count];
        if(outline.ItemsSource==null){
            int index=0;
            CollectOutlineHeadingRows(outline.Items,items,ref index);
        }else CollectOutlineHeadingNodes(roots,items);
        var document=displayedOutlineDocument;
        var anchors=new TextAnchor[items.Length];
        var values=OutlineHighlight.Register(anchors,document);
        for(int i=0;i<items.Length;i++){
            int offset=values[i]=model.Entries[i].Offset;
            anchors[i]=CreateOutlineHeadingAnchor(document,offset);
            var stateAnchor=CreateOutlineStateAnchor(document,offset);
            var node=items[i] as SourceOutlineNode;
            if(node!=null)node.StateAnchor=stateAnchor;else ((OutlineJump)((TreeViewItem)items[i]).Tag).StateAnchor=stateAnchor;
        }
        outlineHeadingAnchors=anchors;outlineHeadingItems=items;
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
        if(raw==null||PlainOutlineLabel(raw))return raw;
        return ParseOutlineLabel(raw,references);
    }
    static bool PlainOutlineLabel(string raw){
        return MarkdownPlainText.LiteralSpan(raw,0,raw.Length)&&raw.IndexOf('\r')<0;
    }
    static string ParseOutlineLabel(string raw,ReferenceTable references){
        string plain=MarkdownPlainText.ConvertInlineWithoutEmoji("("+raw,references);
        return plain.Length>0&&plain[0]=='('?plain.Substring(1):plain;
    }
    internal static string AnchorLabel(string raw){return OutlineLabel(raw,null);}
    struct OutlineHeading {
        internal int Offset,Level;
        internal string Raw;
    }
    internal struct OutlineEntry {
        internal string Title,AnchorTitle;
        internal int Offset,Level,Parent,Depth,End,ChildCount;
    }
    sealed class OutlineModel {
        internal static readonly ConditionalWeakTable<object,WeakReference> Cache=new ConditionalWeakTable<object,WeakReference>();
        internal readonly OutlineEntry[] Entries;
        internal readonly MarkdownLivePreview.TocEntry[] Toc;
        internal readonly int Count,RootCount;
        internal readonly Lazy<string[]> Keys;
        internal OutlineModel(OutlineModel original,int slot,string title){
            Count=original.Count;RootCount=original.RootCount;
            Entries=(OutlineEntry[])original.Entries.Clone();
            Entries[slot].Title=Entries[slot].AnchorTitle=title;
            Toc=original.Toc;
            if(slot<Toc.Length){
                Toc=(MarkdownLivePreview.TocEntry[])Toc.Clone();
                Toc[slot]=new MarkdownLivePreview.TocEntry {Level=Entries[slot].Level,Offset=Entries[slot].Offset,Title=title};
            }
            Keys=new Lazy<string[]>(delegate{return AssignOutlineKeys(this);});
        }
        internal OutlineModel(List<OutlineHeading> headings,ReferenceTable references,CancellationToken cancellation){
            Entries=new OutlineEntry[headings.Count];
            var toc=new MarkdownLivePreview.TocEntry[Math.Min(200,headings.Count)];
            int[] parents=new int[6];int depth=0,count=0,roots=0;
            foreach(var heading in headings){
                cancellation.ThrowIfCancellationRequested();
                string raw=heading.Raw;
                bool plain=PlainOutlineLabel(raw);
                string title=plain?raw:ParseOutlineLabel(raw,references);
                if(String.IsNullOrWhiteSpace(title))continue;
                while(depth>0&&Entries[parents[depth-1]].Level>=heading.Level)Entries[parents[--depth]].End=count;
                int parent=depth>0?parents[depth-1]:-1;
                if(parent<0)roots++;else Entries[parent].ChildCount++;
                Entries[count]=new OutlineEntry {Offset=heading.Offset,Level=heading.Level,Title=title,Parent=parent,Depth=depth,
                    AnchorTitle=plain||raw.IndexOf('[')<0?title:AnchorLabel(raw)};
                if(count<toc.Length)toc[count]=new MarkdownLivePreview.TocEntry {Title=plain?title:TocLabel(raw,references),Level=heading.Level,Offset=heading.Offset};
                parents[depth++]=count++;
            }
            while(depth>0)Entries[parents[--depth]].End=count;
            if(count<toc.Length)Array.Resize(ref toc,count);
            Toc=toc;Count=count;RootCount=roots;
            Keys=new Lazy<string[]>(delegate{return AssignOutlineKeys(this);});
        }
    }
    static List<SourceOutlineNode> ScanSourceOutline(ITextSource snapshot,CancellationToken cancellation){
        return CreateOutlineNodes(ScanOutlineModel(snapshot,cancellation),cancellation);
    }
    static List<SourceOutlineNode> CreateOutlineNodes(OutlineModel model,CancellationToken cancellation){
        var roots=new List<SourceOutlineNode>(model.RootCount);
        var parents=new SourceOutlineNode[6];
        var empty=new List<SourceOutlineNode>();
        for(int i=0;i<model.Count;i++){
            cancellation.ThrowIfCancellationRequested();
            var entry=model.Entries[i];
            var node=new SourceOutlineNode {Model=model,Slot=i,Offset=entry.Offset,Level=entry.Level,Title=entry.Title,Expanded=true,
                Children=entry.ChildCount==0?empty:new List<SourceOutlineNode>(entry.ChildCount)};
            if(entry.Parent<0)roots.Add(node);else parents[entry.Depth-1].Children.Add(node);
            parents[entry.Depth]=node;
        }
        return roots;
    }
    static OutlineModel ScanOutlineModel(ITextSource snapshot,CancellationToken cancellation){
        cancellation.ThrowIfCancellationRequested();
        object key=null;
        if(snapshot!=null&&ImmutableSearchSnapshot(snapshot)){
            if(snapshot is StringTextSource)key=snapshot.Text;
            else key=(object)snapshot.Version??snapshot;
        }
        var cache=key==null?null:OutlineModel.Cache.GetValue(key,delegate(object unused){return new WeakReference(null);});
        var model=cache==null?null:cache.Target as OutlineModel;
        if(model!=null)return model;
        var headings=new List<OutlineHeading>();var references=new ReferenceTable();
        MarkdownLivePreview.WalkHeadings(snapshot,cancellation,delegate(int offset,int level,string raw){
            headings.Add(new OutlineHeading {Offset=offset,Level=level,Raw=raw});
        },delegate(MarkdownLivePreview.StreamBlockLine line){
            if(line.AtxLevel!=0||line.Length==0||!ReferenceTable.CanDefine(line.Block))return;
            if(line.Source!=null){
                char first=line.Source.GetCharAt(line.Offset);
                if(first!='['&&first!=' ')return;
            }
            references.CollectDefinition(line.Text,line.Block,line.LineNumber-1);
        });
        model=new OutlineModel(headings,references,cancellation);
        cancellation.ThrowIfCancellationRequested();
        if(cache!=null)cache.Target=model;
        return model;
    }
    struct OutlineSibling : IEquatable<OutlineSibling> {
        internal int Parent,Level;
        internal string Title;
        public bool Equals(OutlineSibling other){return Level==other.Level&&Parent==other.Parent&&Title==other.Title;}
        public override bool Equals(object other){return other is OutlineSibling&&Equals((OutlineSibling)other);}
        public override int GetHashCode(){return Title.GetHashCode()^(Parent<<3)^Level;}
    }
    static string[] AssignOutlineKeys(OutlineModel model){
        var keys=new string[model.Count];
        var counts=new Dictionary<OutlineSibling,int>();
        var path=new System.Text.StringBuilder();
        for(int i=0;i<model.Count;i++){
            var entry=model.Entries[i];int ordinal=0;
            if((entry.Parent<0?model.RootCount:model.Entries[entry.Parent].ChildCount)>1){
                var sibling=new OutlineSibling {Parent=entry.Parent,Level=entry.Level,Title=entry.Title};
                counts.TryGetValue(sibling,out ordinal);counts[sibling]=ordinal+1;
            }
            path.Clear();
            if(entry.Parent>=0)path.Append(keys[entry.Parent]);
            path.Append((char)('0'+entry.Level)).Append(':').Append(entry.Title.Length).Append(':').Append(entry.Title);
            if(ordinal==0)path.Append(":0;");else path.Append(':').Append(ordinal).Append(';');
            keys[i]=path.ToString();
        }
        return keys;
    }
    void ClearClosedOutline(){
        if(activeDocument!=null&&displayedOutlineDocument!=null&&source!=null&&displayedOutlineDocument==source.Document)activeDocument.OutlineState=CaptureOutlineState();
        HandOffSmallOutlineRefresh();CancelSourceOutlineBuild();ClearOutlineItems();tabOutlines=null;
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
        Closed+=delegate{UnhookOutlineSourceDocumentChanged(null);UnhookOutlineDocument();CancelSourceOutline();ClearOutlineItems();tabOutlines=null;};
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
            object next=!bottom?row:firstChild?row.Items[0]:OutlineNextSibling(row);
            outlineDropAfter=next==outline;
            int index=outlineDropAfter?dragHeadings.Entries.Count-1:
                OutlineReorder.FindHeadingIndexByOffset(dragHeadings.Entries,OutlineRowCurrentOffset(next));
            if(OutlineReorder.CanMove(source.Document,dragHeadings.Entries,outlineDragSourceIndex,index,outlineDropAfter,null)){
                outlineDropIndex=index;
                ShowOutlineDropLine(edge,outlineDragScroller);
            }
        }
        if(outlineDropIndex<0&&outlineDropLine!=null)outlineDropLine.Visibility=Visibility.Hidden;
        outline.Cursor=outlineDropIndex<0?Cursors.No:Cursors.SizeNS;
    }
    object OutlineNextSibling(TreeViewItem row){
        while(row!=null){
            var parent=ItemsControl.ItemsControlFromItemContainer(row);
            if(parent==null)return null;
            int index=parent.ItemContainerGenerator.IndexFromContainer(row);
            if(index<0)return null;
            if(index+1<parent.Items.Count)return parent.Items[index+1];
            if(parent==outline)return outline;
            row=parent as TreeViewItem;
        }
        return null;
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
        var viewport=scroller!=null&&scroller.Template!=null?scroller.Template.FindName("PART_ScrollContentPresenter",scroller) as FrameworkElement:null;
        if(viewport==null)viewport=(FrameworkElement)scroller??outline;
        Point clipOrigin=viewport.TranslatePoint(new Point(),outline);
        double viewWidth=viewport.ActualWidth,viewHeight=viewport.ActualHeight;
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
        var document=source.Document;
        if(IsSmallOutlineDocument(document)){CancelSourceOutlineBuild();return false;}
        var version=document.Version;
        if(sourceOutlineDocument==document&&Object.ReferenceEquals(sourceOutlineVersion,version)){
            if(pendingSourceOutlineNodes!=null){PublishSourceOutline(pendingSourceOutlineNodes);pendingSourceOutlineNodes=null;return true;}
            if(sourceOutlineCancellation!=null)return true;
        }
        CancelSourceOutlineBuild();sourceOutlineDocument=document;sourceOutlineVersion=version;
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
            if(!outlineFilesTab&&outline.Visibility==Visibility.Visible&&outline.ItemsSource!=null){
                var title=EditedOutlineTitle(document,sourceOutlineVersion);
                if(title!=null&&TryRebaseOutline(title,document,sourceOutlineVersion,true,true)){retained=true;return;}
            }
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
        var model=ModelOfOutline(nodes);
        if(TryRebaseOutline(model,sourceOutlineDocument,sourceOutlineVersion,true))return;
        ReplaceOutlineRows(nodes,sourceOutlineDocument,sourceOutlineVersion,true);
    }
    OutlineState TakeOutlineState(TextDocument document){
        var state=displayedOutlineDocument==document?CaptureOutlineState():(activeDocument!=null&&activeDocument.OutlineState!=null&&activeDocument.OutlineState.Document==document?activeDocument.OutlineState:null);
        if(activeDocument!=null&&Object.ReferenceEquals(activeDocument.OutlineState,state))activeDocument.OutlineState=null;
        return state;
    }
    void ReplaceOutlineRows(List<SourceOutlineNode> nodes,TextDocument document,ITextSourceVersion version,bool virtualized){
        var state=TakeOutlineState(document);
        RemapOutlineState(state,nodes);
        ClearOutlineItems();
        displayedOutlineDocument=document;displayedOutlineVersion=version;
        if(virtualized)BindVirtualOutline(nodes);
        else foreach(var node in nodes)outline.Items.Add(CreateSourceOutlineItem(node,document,version));
        PublishOutlineCurrentIndex(nodes);
        FinishSourceOutline(nodes,state);
    }
    void FinishSourceOutline(List<SourceOutlineNode> nodes,OutlineState state){
        displayedOutlineNodes=nodes;
        outlinePublication++;
        PublishOutlineHeadings(ModelOfOutline(nodes),displayedOutlineDocument,displayedOutlineVersion);
        PublishOutlineModel(nodes,displayedOutlineDocument,displayedOutlineVersion);
        ApplyOutlineState(state);
        outlinePublishedDocument=displayedOutlineDocument;outlinePublishedGeneration=outlineStructuralGeneration;
    }
    HierarchicalDataTemplate virtualOutlineTemplate;
    Style virtualOutlineStyle;
    void BindVirtualOutline(List<SourceOutlineNode> nodes){
        if(virtualOutlineTemplate==null){
            var template=new HierarchicalDataTemplate(typeof(SourceOutlineNode)) {ItemsSource=new Binding("Children")};
            var row=new FrameworkElementFactory(typeof(StackPanel));row.SetValue(StackPanel.OrientationProperty,Orientation.Horizontal);
            var mark=new FrameworkElementFactory(typeof(OutlineLevelMark));mark.SetBinding(OutlineLevelMark.LevelProperty,new Binding("Level"));mark.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,7,0));mark.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);mark.SetResourceReference(OutlineLevelMark.InkProperty,"Muted");
            var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding("Title"));label.SetBinding(ToolTipService.ToolTipProperty,new Binding("Title"));label.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding("Label"));label.SetBinding(TextBlock.FontWeightProperty,new Binding("Weight"));label.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);row.AppendChild(mark);row.AppendChild(label);template.VisualTree=row;
            var style=new Style(typeof(TreeViewItem),OutlineHeadingRowStyle());style.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty,new Binding("Expanded"){Mode=BindingMode.TwoWay}));style.Setters.Add(new Setter(VirtualizingStackPanel.IsVirtualizingProperty,true));style.Setters.Add(new Setter(VirtualizingStackPanel.VirtualizationModeProperty,VirtualizationMode.Recycling));style.Setters.Add(new EventSetter(FrameworkElement.RequestBringIntoViewEvent,new RequestBringIntoViewEventHandler(OutlineRowBringIntoView)));
            style.Setters.Add(new Setter(OutlineHighlight.IsCurrentProperty,new Binding("IsCurrent"){Mode=BindingMode.OneWay}));
            virtualOutlineTemplate=template;virtualOutlineStyle=style;
        }
        outline.ItemTemplate=virtualOutlineTemplate;outline.ItemContainerStyle=virtualOutlineStyle;outline.ItemsSource=nodes;
    }
    internal sealed class OutlineStateAnchor {
        readonly TextAnchor start,end;
        internal OutlineStateAnchor(TextAnchor start,TextAnchor end){this.start=start;this.end=end;}
        internal bool SpansLine(TextDocument document,int offset){
            return !start.IsDeleted&&!end.IsDeleted&&start.Offset==offset&&end.Offset==document.GetLineByOffset(offset).EndOffset;
        }
        internal bool TryLineOffset(TextDocument document,out int offset){
            offset=-1;
            if(start.IsDeleted||end.IsDeleted)return false;
            int first=start.Offset,last=end.Offset;
            if(last<=first)return false;
            var line=document.GetLineByOffset(first);
            int lineStart=line.Offset;
            if(last<lineStart||last>lineStart+line.Length)return false;
            offset=lineStart;return true;
        }
    }
    sealed class OutlineJump {
        internal TextDocument Document;
        internal ITextSourceVersion Version;
        internal SourceOutlineNode Node;
        internal int Offset {get{return Node.Offset;}}
        internal string Key {get{return Node.Key;}}
        internal OutlineStateAnchor StateAnchor {get{return Node.StateAnchor;}set{Node.StateAnchor=value;}}
    }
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
        item.RequestBringIntoView+=OutlineRowBringIntoView;
        item.Tag=new OutlineJump {Document=document,Version=version,Node=node};
        item.Selected+=delegate(object sender,RoutedEventArgs args){if(args.OriginalSource!=sender||outlineRestoring||outlinePressedItem!=null)return;JumpOutlineItem(item);args.Handled=true;};
        foreach(var child in node.Children)item.Items.Add(CreateSourceOutlineItem(child,document,version));return item;
    }
    void RefreshSmallSourceOutline(){
        var document=source.Document;var version=document.Version;
        var model=EditedOutlineTitle(document,version);
        bool titleOnly=model!=null;
        if(!titleOnly)model=ScanOutlineModel(document.CreateSnapshot(),CancellationToken.None);
        if(TryRebaseOutline(model,document,version,false,titleOnly))return;
        ReplaceOutlineRows(CreateOutlineNodes(model,CancellationToken.None),document,version,false);
    }
    OutlineModel EditedOutlineTitle(TextDocument document,ITextSourceVersion version){
        var model=ModelOfOutline(displayedOutlineNodes);
        if(model==null||displayedOutlineDocument!=document||displayedOutlineVersion==null)return null;
        TextChangeEventArgs change=null;
        foreach(var part in displayedOutlineVersion.GetChangesTo(version)){
            if(change!=null)return null;
            change=part;
        }
        if(change==null||change.RemovedText==null||change.InsertedText==null)return null;
        int length=change.RemovedText.TextLength;
        if(length!=change.InsertedText.TextLength)return null;
        var line=document.GetLineByOffset(change.Offset);
        if(line.Length>MarkdownLivePreview.CodeLineLimit||change.Offset+length>line.EndOffset)return null;
        int lo=0,hi=model.Count;
        while(lo<hi){
            int mid=lo+(hi-lo)/2;
            if(model.Entries[mid].Offset<line.Offset)lo=mid+1;else hi=mid;
        }
        if(lo==model.Count||model.Entries[lo].Offset!=line.Offset)return null;
        var entry=model.Entries[lo];
        int at=change.Offset-line.Offset;
        if(at<=entry.Level)return null;
        string text=document.GetText(line),before,title;int level;
        if(!MarkdownLivePreview.TryAtxHeading(text,out level,out title)||level!=entry.Level||
            String.IsNullOrWhiteSpace(title)||!PlainOutlineLabel(title))return null;
        string removed=change.RemovedText.Text;
        if(removed.IndexOf('\r')>=0||removed.IndexOf('\n')>=0)return null;
        if(!MarkdownLivePreview.TryAtxHeading(text.Remove(at,length).Insert(at,removed),out level,out before)||
            level!=entry.Level||before!=entry.Title||!PlainOutlineLabel(before))return null;
        return new OutlineModel(model,lo,title);
    }
    SourceOutlineNode OutlineNodeAt(int slot){
        var row=outlineHeadingItems[slot];
        return (row as SourceOutlineNode)??((OutlineJump)((TreeViewItem)row).Tag).Node;
    }
    bool TryRebaseOutline(OutlineModel model,TextDocument document,ITextSourceVersion version,bool virtualized,bool titleOnly=false){
        if(displayedOutlineDocument!=document||displayedOutlineNodes==null||outlineHeadingItems==null||
            (outline.ItemsSource!=null)!=virtualized||outlineHeadingItems.Length!=(model==null?0:model.Count))return false;
        var previous=ModelOfOutline(displayedOutlineNodes);
        bool remap=false;
        if(!titleOnly)for(int i=0;i<outlineHeadingItems.Length;i++){
            var next=model.Entries[i];var old=previous.Entries[i];
            if(old.Level!=next.Level||old.Parent!=next.Parent)return false;
            var anchor=OutlineNodeAt(i).StateAnchor;int offset;
            if(anchor==null||!anchor.TryLineOffset(document,out offset)||offset!=next.Offset)remap=true;
        }
        var state=remap?CaptureOutlineState():null;
        if(state!=null&&state.Selected!=null){
            var selected=OutlineItemForKey(state.Selected);
            if(virtualized&&selected==null)return false;
            if(selected!=null)selected.IsSelected=false;
        }
        var values=OutlineHighlight.Register(outlineHeadingAnchors,document);
        for(int i=0;i<outlineHeadingItems.Length;i++){
            var node=OutlineNodeAt(i);
            var entry=model.Entries[i];
            values[i]=entry.Offset;
            if(!titleOnly){
                var anchor=outlineHeadingAnchors[i];
                if(anchor.IsDeleted||anchor.Offset!=entry.Offset)outlineHeadingAnchors[i]=CreateOutlineHeadingAnchor(document,entry.Offset);
                if(node.StateAnchor==null||!node.StateAnchor.SpansLine(document,entry.Offset))
                    node.StateAnchor=CreateOutlineStateAnchor(document,entry.Offset);
            }
            if(!virtualized){
                var item=(TreeViewItem)outlineHeadingItems[i];
                ((OutlineJump)item.Tag).Version=version;
                if(node.Title!=entry.Title){
                    ((TextBlock)((Panel)item.Header).Children[1]).Text=entry.Title;
                    item.ToolTip=entry.Title;
                    System.Windows.Automation.AutomationProperties.SetName(item,"H"+entry.Level+" "+entry.Title);
                }
            }
            node.Rebase(model);
        }
        displayedOutlineVersion=version;
        RemapOutlineState(state,displayedOutlineNodes);
        UpdateOutlineCurrentNow();
        FinishSourceOutline(displayedOutlineNodes,state);
        return true;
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
        if(outlineHeadingItems!=null){
            state.Anchors.Capacity=outlineHeadingItems.Length;
            for(int i=0;i<outlineHeadingItems.Length;i++){
                var heading=OutlineNodeAt(i);var row=outlineHeadingItems[i] as TreeViewItem;
                CaptureOutlinePosition(heading.Key,heading.StateAnchor,state);
                if(heading.Children.Count!=0&&!(row==null?heading.Expanded:row.IsExpanded))state.Folded.Add(heading.Key);
            }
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
    static void CaptureOutlineNode(SourceOutlineNode node,OutlineState state){
        CaptureOutlinePosition(node.Key,node.StateAnchor,state);
        if(!node.Expanded&&node.Children.Count>0)state.Folded.Add(node.Key);
        foreach(var child in node.Children)CaptureOutlineNode(child,state);
    }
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
        var document=displayedOutlineDocument;int publication=outlinePublication;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{
            if(outline.Visibility!=Visibility.Visible||outlineFilesTab||source==null||!ReferenceEquals(source.Document,document)||
               !ReferenceEquals(displayedOutlineDocument,document)||outlinePublication!=publication)return;
            if(selected!=null)SelectOutlineKey(selected);
            if(scroll>0){var scroller=ScrollViewerIn(outline);if(scroller!=null)scroller.ScrollToVerticalOffset(scroll);}
        }));
    }
    static void ApplyOutlineNode(SourceOutlineNode node,OutlineState state){
        node.Expanded=state.Folded.Count==0||!state.Folded.Contains(node.Key);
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
