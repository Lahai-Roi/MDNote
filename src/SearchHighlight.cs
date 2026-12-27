using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
internal sealed class SearchHighlight : Adorner {
    internal int SourceStart=-1,SourceLength;
#if PROBES
    internal int RectCount;
#endif
    const int MaxRectangles=2000,MaxMeasuredCharacters=LongLineWindow.Threshold;
    List<Rect> geometry=new List<Rect>(),nextGeometry=new List<Rect>();
    readonly List<int> visibleSpans=new List<int>(),realSpans=new List<int>();
    readonly List<VisualLine> spanLines=new List<VisualLine>();
    readonly List<VisualLine> drawnLines=new List<VisualLine>();
    readonly List<double> drawnTops=new List<double>();
    Point origin;
    Vector scroll;
    Size viewport;
    bool drawn,wrapped;
    int drawnSourceStart=-1,drawnSourceLength;
#if PROBES
    internal int MeasuredCharacters;
#endif
    static readonly List<int> EmptyExtras=new List<int>();
    List<int> extraStarts=EmptyExtras,extraLengths=EmptyExtras;
    const int IndexedThreshold=4000;
    MatchRanges indexedExtras;
    List<int> extraMatchList;
    ICSharpCode.AvalonEdit.Document.TextDocument extrasDocument;
    object extrasVersion;
    ICSharpCode.AvalonEdit.Document.TextDocument activeDocument;
    object activeVersion;
#if PROBES
    internal int ExtraCount{get{return indexedExtras!=null?indexedExtras.Count:extraStarts.Count;}}
#endif
    internal SearchHighlight(UIElement element):base(element){IsHitTestVisible=false;}
    internal void Clear(){ClearActive();ClearExtras();Reposition();}
    internal void ClearActive(){drawn=false;SourceStart=-1;SourceLength=0;activeDocument=null;activeVersion=null;}
    internal void SetActive(int start,int length){drawn=false;var editor=AdornedElement as SourceEditor;SourceStart=start;SourceLength=length;activeDocument=editor==null?null:editor.Document;activeVersion=activeDocument==null?null:activeDocument.Version;}
    internal void ClearExtras(){drawn=false;extraStarts=extraLengths=EmptyExtras;indexedExtras=null;extraMatchList=null;extrasDocument=null;extrasVersion=null;}
    internal void SetMatches(MainWindow.SearchMap map,List<int> matches,int plainLength){
        if(Object.ReferenceEquals(extraMatchList,matches)){Reposition();return;}
        ClearActive();ClearExtras();
        var source=(SourceEditor)AdornedElement;
        extrasDocument=source.Document;extrasVersion=extrasDocument.Version;extraMatchList=matches;
        PrepareMatches(map,matches,plainLength,extrasDocument.TextLength);
        if(matches.Count>IndexedThreshold){
            indexedExtras=map.HighlightRanges;
        }else{
            extraStarts=map.HighlightRanges.ExtraStarts;extraLengths=map.HighlightRanges.ExtraLengths;
        }
        Reposition();
    }
    internal static void PrepareMatches(MainWindow.SearchMap map,List<int> matches,int plainLength,int documentLength){
        if(map.HighlightRanges==null)map.HighlightRanges=new MatchRanges(map,matches,plainLength,documentLength);
    }
    internal sealed class MatchRanges {
        [ThreadStatic]static int indexedLine;
        readonly MainWindow.SearchMap map;
        readonly List<int> matches;
        readonly int plainLength,documentLength;
        readonly int[] starts,ends,maxEnds,order;
        readonly uint[] protectedMatches;
        internal readonly List<int> ExtraStarts,ExtraLengths;
        internal MatchRanges(MainWindow.SearchMap map,List<int> matches,int plainLength,int documentLength){
            this.map=map;this.matches=matches;this.plainLength=plainLength;this.documentLength=documentLength;
            if(matches.Count<=IndexedThreshold){
                if(map.SourceOffsets==null&&map.LineViewStarts==null&&map.Lengths!=null&&map.Lengths.Count==matches.Count&&!map.Lengths.Contains(0)){
                    ExtraStarts=matches;ExtraLengths=map.Lengths;
                    return;
                }
                ExtraLengths=new List<int>(matches.Count);
                if(map.SourceOffsets==null&&map.Lengths==null&&plainLength>0){
                    ExtraStarts=matches;
                    for(int i=0;i<matches.Count;i++)ExtraLengths.Add(plainLength);
                    return;
                }
                ExtraStarts=new List<int>(matches.Count);
            }else if(map.SourceOffsets==null)return;
            if(map.SourceOffsets==null){
                int line=-1;
                for(int i=0;i<matches.Count;i++){
                    int at=matches[i],length=Length(i);
                    if(length==0)continue;
                    if(map.LineViewStarts!=null&&at>=0)map.DocumentRange(at,length,documentLength,ref line,out at,out length);
                    if(length>0){ExtraStarts.Add(at);ExtraLengths.Add(length);}
                }
                return;
            }
            bool sorted=true,endsSorted=true;
            int lastStart=0,lastEnd=0;
            for(int i=0;i<matches.Count;i++){
                int at,length;bool isProtected;
                MainWindow.MapMatchSourceRange(map,matches[i],Length(i),documentLength,out at,out length,out isProtected);
                if(ExtraStarts!=null&&length>0){ExtraStarts.Add(at);ExtraLengths.Add(length);}
                int end=at+length;
                if(starts==null&&(at!=DirectStart(i)||end!=DirectEnd(i))){
                    starts=new int[matches.Count];ends=new int[matches.Count];
                    for(int j=0;j<i;j++){starts[j]=DirectStart(j);ends[j]=DirectEnd(j);}
                }
                if(starts!=null){starts[i]=at;ends[i]=end;}
                if(isProtected){
                    if(protectedMatches==null)protectedMatches=new uint[(matches.Count-1)/32+1];
                    protectedMatches[i>>5]|=1u<<(i&31);
                }
                if(at<lastStart)sorted=false;
                if(end<lastEnd)endsSorted=false;
                lastStart=at;lastEnd=end;
            }
            if(!sorted){
                order=new int[matches.Count];
                for(int i=0;i<order.Length;i++)order[i]=i;
                Array.Sort(order,delegate(int a,int b){
                    int cmp=SourceStart(a).CompareTo(SourceStart(b));
                    if(cmp!=0)return cmp;
                    cmp=SourceEnd(a).CompareTo(SourceEnd(b));
                    return cmp!=0?cmp:a.CompareTo(b);
                });
            }
            if(ExtraStarts!=null||sorted&&endsSorted)return;
            int maximum=0;
            for(int i=0;i<matches.Count;i++){
                int current=End(i);
                if(current<maximum&&maxEnds==null){
                    maxEnds=new int[matches.Count];
                    for(int j=0;j<i;j++)maxEnds[j]=End(j);
                }
                maximum=Math.Max(maximum,current);
                if(maxEnds!=null)maxEnds[i]=maximum;
            }
        }
        int DirectStart(int index){
            int pos=matches[index];
            if(map.SourceOffsets==null)return map.AdvanceDocumentOffset(pos,ref indexedLine);
            return pos<map.SourceOffsets.Length?map.SourceOffsets[pos]:(map.SourceEndOffset>=0?map.SourceEndOffset:documentLength);
        }
        int DirectEnd(int index){
            int length=Length(index);
            if(length==0)return DirectStart(index);
            int end=matches[index]+length;
            if(map.SourceOffsets==null)return map.AdvanceDocumentOffset(end,ref indexedLine);
            return map.SourceEnds!=null?map.SourceEnds[end-1]:map.SourceOffsets[end-1]+1;
        }
        internal int SourceStart(int index){return starts==null?DirectStart(index):starts[index];}
        internal int SourceEnd(int index){return ends==null?DirectEnd(index):ends[index];}
        internal bool IsProtected(int index){return protectedMatches!=null&&(protectedMatches[index>>5]&(1u<<(index&31)))!=0;}
        internal void GetSourceRange(int index,out int start,out int length,out bool isProtected){
            start=SourceStart(index);length=SourceEnd(index)-start;isProtected=IsProtected(index);
        }
        internal int Count{get{return matches.Count;}}
        int Length(int index){return map.Lengths==null?plainLength:map.Lengths[index];}
        int Index(int index){return order==null?index:order[index];}
        internal int DescendingIndex(int index){return Index(Count-1-index);}
        internal int Start(int index){return SourceStart(Index(index));}
        internal int End(int index){return SourceEnd(Index(index));}
        internal int FirstOverlapping(int offset){
            int lo=0,hi=Count;
            while(lo<hi){int mid=lo+(hi-lo)/2;if((maxEnds!=null?maxEnds[mid]:End(mid))<=offset)lo=mid+1;else hi=mid;}
            return lo;
        }
    }
    internal void Reposition(){
        var source=AdornedElement as SourceEditor;
        if(activeDocument!=null&&(source==null||source.Document!=activeDocument||!Object.ReferenceEquals(source.Document.Version,activeVersion)))ClearActive();
        if(extrasDocument!=null&&(source==null||source.Document!=extrasDocument||!Object.ReferenceEquals(source.Document.Version,extrasVersion)))ClearExtras();
        bool hasMatches=SourceStart>=0&&SourceLength>0||extraStarts.Count>0||indexedExtras!=null;
        if(!hasMatches||source==null||!source.TextArea.TextView.VisualLinesValid){
            drawn=false;drawnLines.Clear();drawnTops.Clear();spanLines.Clear();
#if PROBES
            MeasuredCharacters=0;
#endif
            if(geometry.Count!=0){geometry.Clear();InvalidateVisual();}
            return;
        }
        var view=source.TextArea.TextView;
        var offset=view.TranslatePoint(new Point(),source);
        var lines=view.VisualLines;
        if(drawn&&drawnSourceStart==SourceStart&&drawnSourceLength==SourceLength&&origin==offset&&scroll==view.ScrollOffset&&viewport==view.RenderSize&&wrapped==source.WordWrap&&drawnLines.Count==lines.Count){
            int i=0;
            for(;i<lines.Count;i++)if(drawnLines[i]!=lines[i]||lines[i].IsDisposed||drawnTops[i]!=lines[i].VisualTop)break;
            if(i==lines.Count)return;
        }
        drawn=false;drawnSourceStart=SourceStart;drawnSourceLength=SourceLength;origin=offset;scroll=view.ScrollOffset;viewport=view.RenderSize;wrapped=source.WordWrap;
        drawnLines.Clear();drawnTops.Clear();
        foreach(var line in lines){drawnLines.Add(line);drawnTops.Add(line.VisualTop);}
        var rectangles=nextGeometry;rectangles.Clear();
        BuildVisibleSpans(source);
        int budget=MaxMeasuredCharacters;
        if(visibleSpans.Count>0){
            AddRange(rectangles,source,SourceStart,SourceLength,ref budget);
            if(indexedExtras!=null)AddIndexedExtras(rectangles,source,ref budget);
            else for(int i=0;i<extraStarts.Count&&budget>0&&rectangles.Count<MaxRectangles;i++)AddRange(rectangles,source,extraStarts[i],extraLengths[i],ref budget);
        }
        drawn=true;
#if PROBES
        MeasuredCharacters=MaxMeasuredCharacters-budget;
#endif
        bool changed=rectangles.Count!=geometry.Count;if(!changed)for(int i=0;i<rectangles.Count;i++)if(rectangles[i]!=geometry[i]){changed=true;break;}
        if(changed){nextGeometry=geometry;geometry=rectangles;InvalidateVisual();}
    }
    void BuildVisibleSpans(SourceEditor source){
        visibleSpans.Clear();spanLines.Clear();
        var view=source.TextArea.TextView;
        if(source.Document==null||!view.VisualLinesValid)return;
        double top=view.VerticalOffset,bottom=top+view.ActualHeight;
        foreach(var visual in drawnLines){
            var line=visual.FirstDocumentLine;
            if(visual.IsDisposed||line.IsDeleted||visual.VisualTop>=bottom||visual.VisualTop+visual.Height<=top)continue;
            int first=line.Offset,end=line.EndOffset+line.DelimiterLength;
            bool clipTop=top>visual.VisualTop,clipBottom=bottom<visual.VisualTop+visual.Height;
            bool table=HasTableProjection(visual);
            if(visual.TextLines.Count>1&&(clipTop||clipBottom)&&!table){
                if(top>visual.VisualTop){
                    var row=visual.GetTextLineByVisualYPosition(top);
                    first+=Math.Min(line.Length,visual.GetRelativeOffset(visual.GetTextLineVisualStartColumn(row)));
                }
                if(bottom<visual.VisualTop+visual.Height){
                    var row=visual.GetTextLineByVisualYPosition(bottom);
                    int column=Math.Min(visual.VisualLength,visual.GetTextLineVisualStartColumn(row)+row.Length);
                    end=line.Offset+Math.Min(line.Length,visual.GetRelativeOffset(column));
                }
            }
            if(!source.WordWrap&&visual.TextLines.Count==1&&!table){
                var row=visual.TextLines[0];
                int left=visual.GetVisualColumn(row,view.HorizontalOffset,false);
                int right=visual.GetVisualColumn(row,view.HorizontalOffset+view.ActualWidth,false);
                int firstColumn=Math.Max(0,Math.Min(left,right)-1),lastColumn=Math.Min(visual.VisualLength,Math.Max(left,right)+1);
                if(firstColumn>0)first=Math.Max(first,line.Offset+Math.Min(line.Length,visual.GetRelativeOffset(firstColumn)));
                if(lastColumn<visual.VisualLength)end=Math.Min(end,line.Offset+Math.Min(line.TotalLength,visual.GetRelativeOffset(lastColumn)));
            }
            LongLineWindow.RealSpans(source,first,end,realSpans);
            visibleSpans.AddRange(realSpans);
            if(realSpans.Count!=0){
                var owner=table?null:visual;
                for(int i=0;i<realSpans.Count;i+=2)spanLines.Add(owner);
            }
        }
    }
    static bool HasTableProjection(ICSharpCode.AvalonEdit.Rendering.VisualLine visual){
        foreach(var element in visual.Elements)if(element is MarkdownLivePreview.TableRowElement)return true;
        return false;
    }
    void AddIndexedExtras(List<Rect> rectangles,SourceEditor source,ref int budget){
        for(int s=0;s<visibleSpans.Count&&budget>0&&rectangles.Count<MaxRectangles;s+=2){
            int first=visibleSpans[s],last=visibleSpans[s+1];
            for(int i=indexedExtras.FirstOverlapping(first);i<indexedExtras.Count&&budget>0&&rectangles.Count<MaxRectangles;i++){
                int start=indexedExtras.Start(i);if(start>=last)break;
                AddSpan(rectangles,source,spanLines[s/2],Math.Max(start,first),Math.Min(indexedExtras.End(i),last),ref budget);
            }
        }
    }
    void AddRange(List<Rect> rectangles,SourceEditor source,int start,int length,ref int budget){
        if(start<0||length<=0||start>=source.Document.TextLength)return;
        int end=start+Math.Min(length,source.Document.TextLength-start);
        int lo=0,hi=visibleSpans.Count/2;
        while(lo<hi){int mid=lo+(hi-lo)/2;if(visibleSpans[mid*2+1]<=start)lo=mid+1;else hi=mid;}
        for(int s=lo*2;s<visibleSpans.Count&&visibleSpans[s]<end&&budget>0&&rectangles.Count<MaxRectangles;s+=2){
            AddSpan(rectangles,source,spanLines[s/2],Math.Max(start,visibleSpans[s]),Math.Min(end,visibleSpans[s+1]),ref budget);
        }
    }
    static bool SimpleWord(SourceEditor source,int first,int last){
        for(int i=first;i<last;i++)if((uint)((source.Document.GetCharAt(i)|32)-'a')>=26)return false;
        return true;
    }
    void AddSpan(List<Rect> rectangles,SourceEditor source,VisualLine visual,int first,int last,ref int budget){
        if(first>=last||budget==0)return;
        last=first+Math.Min(last-first,budget);
        if(visual!=null&&first<visual.FirstDocumentLine.EndOffset){
            var line=visual.FirstDocumentLine;
            int stop=Math.Min(line.EndOffset,last);
            int offset=line.Offset;
            if(stop==last&&visual.TextLines.Count==1&&visual.Elements.Count==1&&visual.Elements[0] is VisualLineText&&
               visual.VisualLength==line.Length&&SimpleWord(source,first,stop)){
                var text=visual.TextLines[0];
                double x=origin.X-scroll.X,y=origin.Y-scroll.Y+visual.VisualTop,h=Math.Max(1,text.Height);
                double left=text.GetDistanceFromCharacterHit(new CharacterHit(first-offset,0));
                double right=text.GetDistanceFromCharacterHit(new CharacterHit(stop-offset-1,1));
                Add(rectangles,new Rect(x+left,y,0,h),new Rect(x+right,y,0,h));
                budget-=stop-first;
                return;
            }
            int a=visual.GetVisualColumn(first-offset),b=visual.GetVisualColumn(stop-offset);
            if(b>a){
                budget-=stop-first;
                int start=0;
                for(int r=0;r<visual.TextLines.Count;r++){
                    var row=visual.TextLines[r];
                    int end=start+row.Length;
                    if(a<end){
                        int from=Math.Max(start,a),to=Math.Min(end,b);
                        double top=origin.Y-scroll.Y+visual.GetTextLineVisualYPosition(row,VisualYPosition.LineTop);
                        double height=Math.Max(1,row.Height);
                        double x=origin.X-scroll.X;
                        foreach(var bounds in row.GetTextBounds(from,to-from)){
                            Rect box=bounds.Rectangle;
                            if(!box.IsEmpty)Add(rectangles,new Rect(x+box.Left,top,0,height),new Rect(x+box.Right,top,0,height));
                            if(rectangles.Count>=MaxRectangles)return;
                        }
                    }
                    if(end>=b)break;
                    start=end;
                }
                first=stop;
            }
        }
        for(int i=first;i<last&&rectangles.Count<MaxRectangles;i++,budget--)
            Add(rectangles,source.GetRectFromCharacterIndex(i,false),source.GetRectFromCharacterIndex(i,true));
    }
    protected override void OnRender(DrawingContext drawing){
#if PROBES
        RectCount=0;
#endif
        drawing.PushClip(new RectangleGeometry(new Rect(0,0,Math.Max(0,AdornedElement.RenderSize.Width-SystemParameters.VerticalScrollBarWidth),Math.Max(0,AdornedElement.RenderSize.Height))));
        foreach(var rectangle in geometry){
            drawing.DrawRoundedRectangle(MatchFill,MatchOutline,rectangle,2,2);
#if PROBES
            RectCount++;
#endif
        }
        drawing.Pop();
    }
    static readonly Brush MatchFill=FrozenBrush(Color.FromArgb(115,250,204,21));
    static readonly Pen MatchOutline=FrozenPen(Color.FromArgb(220,217,119,6));
    static Brush FrozenBrush(Color color){var brush=new SolidColorBrush(color);brush.Freeze();return brush;}
    static Pen FrozenPen(Color color){var pen=new Pen(FrozenBrush(color),1);pen.Freeze();return pen;}
#if PROBES
    internal int GeometryCount{get{return geometry.Count;}}
    internal Rect GeometryAt(int index){return index>=0&&index<geometry.Count?geometry[index]:Rect.Empty;}
#endif
    static void Add(List<Rect> rectangles,Rect left,Rect right){
        if(left.IsEmpty||right.IsEmpty||Double.IsInfinity(left.X)||Double.IsInfinity(right.X))return;
        double width=Math.Abs(right.Right-left.Left);if(Math.Abs(left.Top-right.Top)>Math.Max(left.Height,right.Height)*.6)width=Math.Max(4,left.Width);
        var rectangle=new Rect(Math.Min(left.Left,right.Left),Math.Min(left.Top,right.Top),Math.Max(3,width),Math.Max(left.Height,right.Height));
        if(rectangles.Count>0){var previous=rectangles[rectangles.Count-1];if(Math.Abs(previous.Top-rectangle.Top)<1&&Math.Abs(previous.Height-rectangle.Height)<1&&rectangle.Left<=previous.Right+2&&previous.Left<=rectangle.Right+2){previous.Union(rectangle);rectangles[rectangles.Count-1]=previous;return;}}
        rectangles.Add(rectangle);
    }
}
public partial class MainWindow {
    SearchHighlight sourceHighlight;
    SearchHighlight EnsureSourceHighlight(){
        if(sourceHighlight!=null&&VisualTreeHelper.GetParent(sourceHighlight)!=null)return sourceHighlight;
        var layer=AdornerLayer.GetAdornerLayer(source);
        if(layer==null)return sourceHighlight;
        if(sourceHighlight==null){sourceHighlight=new SearchHighlight(source);var highlight=sourceHighlight;source.LayoutUpdated+=delegate{highlight.Reposition();};source.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(delegate{highlight.Reposition();}));source.SizeChanged+=delegate{highlight.Reposition();};}
        layer.Add(sourceHighlight);
        return sourceHighlight;
    }
    void UpdateSearchHighlight(SearchMap map,int index){
        var created=EnsureSourceHighlight();
        if(created!=null)created.Clear();
        if(index<0||searchHost.Visibility!=Visibility.Visible)return;
        if(created!=null){created.SetActive(index,QueryText().Length);created.Reposition();}
    }
    void UpdateSearchHighlightAll(SearchMap map,List<int> matches){
        var highlight=EnsureSourceHighlight();if(highlight==null)return;
        if(matches==null||matches.Count==0||searchHost.Visibility!=Visibility.Visible){highlight.Clear();return;}
        highlight.SetMatches(map,matches,QueryText().Length);
    }
}
}
