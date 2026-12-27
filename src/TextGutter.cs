using System;using System.Globalization;using System.Collections.Generic;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;using System.Windows.Media;using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using VisualYPosition=ICSharpCode.AvalonEdit.Rendering.VisualYPosition;
namespace MDNote {
#if PROBES
internal sealed class GutterNumber {internal int Line;internal double Left,Top,Width,Height,RowHeight,BandTop,BandBottom,Baseline;
internal double RowTop,RowBottom,Plain;internal bool Virtual,Marked,Hovered;internal Rect Fill;internal Brush FillBrush,Ink;}
internal sealed class GutterPainted {
    readonly System.Collections.Generic.List<GutterNumber> items=new System.Collections.Generic.List<GutterNumber>();
    int used;
    internal void Clear(){used=0;}
    internal GutterNumber Add(int line,double left,double top,double width,double height,double rowHeight){
        return Add(line,left,top,width,height,rowHeight,Double.NaN,Double.NaN);
    }
    internal GutterNumber Add(int line,double left,double top,double width,double height,double rowHeight,double bandTop,double bandBottom){
        if(used==items.Count)items.Add(new GutterNumber());
        var item=items[used++];
        item.Line=line;item.Left=left;item.Top=top;item.Width=width;item.Height=height;item.RowHeight=rowHeight;
        item.BandTop=bandTop;item.BandBottom=bandBottom;
        item.RowTop=Double.NaN;item.RowBottom=Double.NaN;item.Plain=Double.NaN;item.Virtual=false;
        item.Marked=false;item.Hovered=false;item.Fill=Rect.Empty;item.FillBrush=null;item.Ink=null;
        return item;
    }
    internal int Count{get{return used;}}
    internal GutterNumber this[int index]{get{return items[index];}}
}
#endif
internal sealed class TextGutter:FrameworkElement {
SourceEditor editorSurface;
bool rowsChanged;
internal SourceEditor Editor{
    get{return editorSurface;}
    set{
        if(editorSurface==value)return;
        if(editorSurface!=null)editorSurface.TextArea.TextView.VisualLinesChanged-=RowsChanged;
        editorSurface=value;
        if(value!=null)value.TextArea.TextView.VisualLinesChanged+=RowsChanged;
        rowsChanged=true;pointer=null;pointerRow=null;invalidatedEditor=null;invalidatedDocVersion=null;invalidatedHover=0;
        if(HoverChanged!=null)HoverChanged(false);
        if(value==null)ReleaseColumns();
    }
}
ICSharpCode.AvalonEdit.Rendering.VisualLine pointerRow;
void RowsChanged(object sender,EventArgs e){rowsChanged=true;pointerRow=null;}
internal Action<bool> HoverChanged;
internal Brush Ink=Brushes.Black,MarkFill,MarkHover,MarkInk,RowHover,RowHoverInk;
Point? pointer;long invalidatedMarks;int invalidatedHover;
#if PROBES
internal int IndexPasses=0,RowPasses,PaintPasses;internal double PaintMilliseconds;
internal readonly GutterPainted Painted=new GutterPainted();
#endif
SourceEditor invalidatedEditor;
bool invalidatedHashed;long invalidatedHash;object invalidatedDocVersion;string invalidatedFamily;TextWrapping invalidatedWrap;double invalidatedSize,invalidatedLineHeight,invalidatedDpi,invalidatedTopInset,invalidatedBottomInset,invalidatedPadding;
static readonly Typeface NumberFace=new Typeface("Consolas");Pen dividerPen;Brush dividerPenInk;RectangleGeometry clipGeometry;Rect clipGeometryRect;
static readonly string[] DigitText={"0","1","2","3","4","5","6","7","8","9"};
sealed class DigitSet {
    internal readonly Brush Ink;
    internal readonly double Size,Height,Baseline;
    internal readonly double[] Advance=new double[10],Widths=new double[11];
    internal readonly Drawing[] Drawings=new Drawing[100];
    internal readonly bool Tabular;
    internal bool Used;
    internal DigitSet(Brush ink,double size,double dpi,CultureInfo culture){
        Ink=ink;Size=size;Tabular=true;
        for(int i=0;i<10;i++){
            var text=new FormattedText(DigitText[i],culture,FlowDirection.LeftToRight,NumberFace,size,ink,dpi);
            var drawing=new DrawingGroup();
            using(var context=drawing.Open())context.DrawText(text,new Point());
            if(ink!=null&&ink.IsFrozen)drawing.Freeze();
            Drawings[i]=drawing;
            Advance[i]=text.Width;
            if(Advance[i]!=Advance[0])Tabular=false;
            Height=Math.Max(Height,text.Height);
            Baseline=Math.Max(Baseline,text.Baseline);
        }
        if(!Tabular)return;
        Widths[1]=Advance[0];
        for(int place=1;place<10;place++){
            var shift=new TranslateTransform(Widths[place],0);
            shift.Freeze();
            for(int i=0;i<10;i++){
                var drawing=new DrawingGroup {Transform=shift};
                drawing.Children.Add(Drawings[i]);
                if(Drawings[i].IsFrozen)drawing.Freeze();
                Drawings[place*10+i]=drawing;
            }
            Widths[place+1]=new FormattedText(new string('0',place+1),culture,FlowDirection.LeftToRight,NumberFace,size,ink,dpi).Width;
        }
    }
}
readonly List<DigitSet> digitSets=new List<DigitSet>();
double digitDpi;
CultureInfo digitCulture;
readonly List<TranslateTransform> labelPositions=new List<TranslateTransform>();
Typeface bodyFace;
double invalidatedTop,invalidatedLeft,invalidatedWidth,invalidatedHeight;Brush invalidatedInk;
WeakReference columnDocument;int columnLineStart,columnOffset,columnValue,columnLine;bool columnValid;ITextSourceVersion columnVersion;
internal TextGutter(){Width=38;HorizontalAlignment=HorizontalAlignment.Left;IsHitTestVisible=false;ClipToBounds=true;}
static double measuredDpi=-1,digitWidth;
internal static double GutterWidth(int lines,double dpi){if(measuredDpi!=dpi){digitWidth=0;for(int i=0;i<10;i++){var glyph=new FormattedText(DigitText[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,NumberFace,11,Brushes.Black,dpi);digitWidth=Math.Max(digitWidth,glyph.WidthIncludingTrailingWhitespace);}measuredDpi=dpi;}int digits=1;for(int remaining=Math.Max(1,lines);remaining>=10;remaining/=10)digits++;return Math.Max(24,Math.Ceiling(digitWidth*(digits<=5?5:10)+12));}
internal double WidthForLines(int lines,double dpi){return GutterWidth(lines,dpi);}
internal void UpdateWidth(){SyncWidth(VisualTreeHelper.GetDpi(this).PixelsPerDip);}
void SyncWidth(double dpi){
    if(Editor==null||Visibility!=Visibility.Visible)return;
    double desired=WidthForLines(Editor.Document.LineCount,dpi);
    if(Width!=desired)Width=desired;
    var margin=Editor.Margin;if(margin.Left!=desired)Editor.Margin=new Thickness(desired,margin.Top,margin.Right,margin.Bottom);
}
internal void InvalidateIfChanged(){
    var editor=Editor;if(editor==null)return;
    double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
    SyncWidth(dpi);
    var view=editor.TextArea.TextView;
    var version=editor.Document.Version;
    var margin=view.Margin;
    string family=editor.FontFamily.Source;
    double fontSize=editor.FontSize,lineHeight=TextBlock.GetLineHeight(editor),padding=editor.Padding.Top;
    TextWrapping wrap=editor.TextWrapping;
    long marks=LineMarks.Version(editor.Document);
    bool hashed=view.VisualLinesValid;
    bool same=invalidatedEditor==editor&&invalidatedHashed==hashed&&invalidatedFamily==family&&invalidatedWrap==wrap&&
        invalidatedSize.Equals(fontSize)&&invalidatedLineHeight.Equals(lineHeight)&&invalidatedDpi.Equals(dpi)&&
        invalidatedTopInset.Equals(margin.Top)&&invalidatedBottomInset.Equals(margin.Bottom)&&invalidatedPadding.Equals(padding)&&
        invalidatedTop==editor.VerticalOffset&&invalidatedLeft==editor.HorizontalOffset&&
        invalidatedWidth==editor.ViewportWidth&&invalidatedHeight==editor.ViewportHeight;
    long hash=invalidatedHash;
    if(!same||rowsChanged||!Object.ReferenceEquals(invalidatedDocVersion,version)){
        rowsChanged=false;
        if(hashed)hash=RowSignature(editor);
        same=same&&(hashed?invalidatedHash==hash:Object.Equals(invalidatedDocVersion,version));
        invalidatedDocVersion=version;
    }
    bool hoverChanged=SyncHover();
    if(same&&invalidatedInk==Ink&&invalidatedMarks==marks&&!hoverChanged)return;
    invalidatedMarks=marks;invalidatedEditor=editor;invalidatedHashed=hashed;invalidatedHash=hash;
    invalidatedFamily=family;invalidatedWrap=wrap;invalidatedSize=fontSize;invalidatedLineHeight=lineHeight;invalidatedDpi=dpi;
    invalidatedTopInset=margin.Top;invalidatedBottomInset=margin.Bottom;invalidatedPadding=padding;
    invalidatedTop=editor.VerticalOffset;invalidatedLeft=editor.HorizontalOffset;invalidatedWidth=editor.ViewportWidth;
    invalidatedHeight=editor.ViewportHeight;invalidatedInk=Ink;InvalidateVisual();
}
static long RowSignature(SourceEditor editor){
    var view=editor.TextArea.TextView;long hash=editor.Document.LineCount;
    var visualLines=view.VisualLines;
    for(int i=0;i<visualLines.Count;i++){
        var visualLine=visualLines[i];
        hash=hash*31+visualLine.FirstDocumentLine.LineNumber*1000003L+(long)Math.Round(visualLine.VisualTop*8);
        if(visualLine.TextLines.Count>0)hash=hash*31+(long)Math.Round(visualLine.TextLines[0].Baseline*8);
    }
    return hash;
}
internal int VisualRow(int logical){if(Editor==null||logical>=Editor.Document.LineCount)return -1;var rect=Editor.GetRectFromCharacterIndex(Editor.Document.GetLineByNumber(logical+1).Offset);var first=Editor.GetRectFromCharacterIndex(0);double height=TextBlock.GetLineHeight(Editor);return rect.IsEmpty||first.IsEmpty?-1:(int)Math.Round((rect.Top-first.Top)/height);}
internal static double VirtualTop(double rowTop,double rowBottom,double lineSpacingExtra,double bodyAscent,double labelBaseline,double labelHeight){
    double top=rowTop+(lineSpacingExtra>0?lineSpacingExtra/2:0)+bodyAscent-labelBaseline;
    if(top<rowTop||top+labelHeight>rowBottom)top=rowTop;
    return top;
}
static bool LargerThanRow(ICSharpCode.AvalonEdit.Rendering.VisualLine visualLine,double bodySize){
    if(visualLine.TextLines.Count==0)return false;
    int firstRowLength=visualLine.TextLines[0].Length;
    var elements=visualLine.Elements;
    for(int i=0;i<elements.Count;i++){
        var element=elements[i];
        if(element==null||element.VisualColumn>=firstRowLength)continue;
        var properties=element.TextRunProperties;
        if(properties!=null&&properties.FontRenderingEmSize>bodySize+.5)return true;
    }
    return false;
}
void BodyMetrics(SourceEditor editor,out double ascent,out double spacingExtra){
    if(bodyFace==null||bodyFace.FontFamily!=editor.FontFamily||bodyFace.Style!=editor.FontStyle||
        bodyFace.Weight!=editor.FontWeight||bodyFace.Stretch!=editor.FontStretch)
        bodyFace=new Typeface(editor.FontFamily,editor.FontStyle,editor.FontWeight,editor.FontStretch);
    var metric=LiveCompositionGeometry.Metric(bodyFace,editor.FontSize);
    ascent=metric.Baseline;
    double lineHeight=TextBlock.GetLineHeight(editor);
    spacingExtra=Double.IsNaN(lineHeight)?0:lineHeight-metric.Height;
}
internal void LineColumn(int offset,out int line,out int column){
    var doc=Editor.Document;offset=Math.Max(0,Math.Min(offset,doc.TextLength));
    TrackColumns(doc);
    if(columnValid&&(!Object.Equals(columnVersion,doc.Version)||columnOffset>doc.TextLength||columnLineStart>doc.TextLength))columnValid=false;
    if(columnValid&&offset==columnOffset){line=columnLine;column=columnValue;return;}
    var at=doc.GetLineByOffset(offset);line=at.LineNumber;
    if(columnValid&&columnLine==line&&columnLineStart==at.Offset)column=offset>=columnOffset?columnValue+ColumnCount(doc,columnOffset,offset):columnValue-ColumnCount(doc,offset,columnOffset);
    else column=1+ColumnCount(doc,at.Offset,offset);
    columnLine=line;columnLineStart=at.Offset;columnOffset=offset;columnValue=column;columnValid=true;columnVersion=doc.Version;
}
int? documentCharacterTotal;
int CharacterTotal(TextDocument document){
    TrackColumns(document);
    if(!documentCharacterTotal.HasValue)documentCharacterTotal=TextCount.Characters(document,0,document.TextLength);
    return documentCharacterTotal.Value;
}
int prefixStart;int? prefixCount;
ITextSourceVersion selVersion;int selStart,selEnd,selCount;bool selValid;
internal int DocumentCharacters(TextDocument document,int start){
    int total=CharacterTotal(document);
    if(start<=0)return total;
    if(!prefixCount.HasValue||prefixStart!=start){prefixCount=TextCount.Characters(document,0,start);prefixStart=start;}
    return TextCount.DocumentCharacters(document,start,total,prefixCount.Value);
}
internal int SelectionCharacters(TextDocument document,int start,int end){
    if(end<=start)return 0;
    TrackColumns(document);
    var version=document.Version;
    if(selValid&&Object.Equals(selVersion,version)){
        if(start==selStart&&end==selEnd)return selCount;
        if(start==selStart){
            int delta=Math.Abs(end-selEnd);
            if(delta<end-start){
                int count=end>selEnd?selCount+TextCount.Characters(document,selEnd,end)-(TextCount.SplitsPair(document,selEnd)?1:0)
                    :selCount-TextCount.Characters(document,end,selEnd)+(TextCount.SplitsPair(document,end)?1:0);
                selEnd=end;selCount=count;return count;
            }
        }else if(end==selEnd){
            int delta=Math.Abs(start-selStart);
            if(delta<end-start){
                int count=start<selStart?selCount+TextCount.Characters(document,start,selStart)-(TextCount.SplitsPair(document,selStart)?1:0)
                    :selCount-TextCount.Characters(document,selStart,start)+(TextCount.SplitsPair(document,start)?1:0);
                selStart=start;selCount=count;return count;
            }
        }
    }
    int result=end-start<=start+(document.TextLength-end)?TextCount.Characters(document,start,end):TextCount.SelectionCharacters(document,start,end,CharacterTotal(document));
    selVersion=version;selStart=start;selEnd=end;selCount=result;selValid=true;
    return result;
}
void TrackColumns(TextDocument document){
    TextDocument previous=columnDocument==null?null:columnDocument.Target as TextDocument;
    if(Object.ReferenceEquals(previous,document))return;
    ReleaseColumns();
    columnDocument=new WeakReference(document);document.Changed+=ColumnChanged;
}
void ReleaseColumns(){
    TextDocument previous=columnDocument==null?null:columnDocument.Target as TextDocument;
    if(previous!=null)previous.Changed-=ColumnChanged;
    columnDocument=null;columnValid=false;columnVersion=null;documentCharacterTotal=null;prefixCount=null;selValid=false;selVersion=null;
}
internal void ReleaseColumns(TextDocument document){
    TextDocument previous=columnDocument==null?null:columnDocument.Target as TextDocument;
    if(previous==null||(document!=null&&!Object.ReferenceEquals(previous,document)))return;
    ReleaseColumns();
}
void ColumnChanged(object sender,DocumentChangeEventArgs change){
    TextDocument document=columnDocument==null?null:columnDocument.Target as TextDocument;
    if(!Object.ReferenceEquals(sender,document))return;
    selValid=false;selVersion=null;
    if(prefixCount.HasValue&&change.Offset<prefixStart)prefixCount=null;
    if(documentCharacterTotal.HasValue)documentCharacterTotal=documentCharacterTotal.Value+TextCount.ChangeDelta(document,change);
    if(!columnValid||Object.Equals(columnVersion,document.Version))return;
    if(LineBreakIn(change.RemovedText)||LineBreakIn(change.InsertedText)){columnValid=false;return;}
    if(change.Offset<columnLineStart)return;
    if(change.Offset>=columnOffset){columnVersion=document.Version;return;}
    if(change.Offset+change.RemovalLength<=columnOffset){
        int delta=TextCount.ChangeDelta(document,change);
        if(change.Offset+change.RemovalLength==columnOffset){
            int end=change.Offset+change.InsertionLength;
            char next=end<document.TextLength?document.GetCharAt(end):'\0';
            char previous=change.Offset>0?document.GetCharAt(change.Offset-1):'\0';
            char oldLast=change.RemovalLength>0?change.RemovedText.GetCharAt(change.RemovalLength-1):previous;
            char newLast=change.InsertionLength>0?change.InsertedText.GetCharAt(change.InsertionLength-1):previous;
            if(TextCount.IsContinuation(newLast,next))delta++;
            if(TextCount.IsContinuation(oldLast,next))delta--;
        }
        columnOffset+=change.InsertionLength-change.RemovalLength;columnValue+=delta;columnVersion=document.Version;return;
    }
    columnValid=false;
}
static bool LineBreakIn(ITextSource text){return text!=null&&text.TextLength>0&&(text.IndexOf('\n',0,text.TextLength)>=0||text.IndexOf('\r',0,text.TextLength)>=0);}
static int ColumnCount(ITextSource text,int start,int end){
    int columns=TextCount.Characters(text,start,end);
    return start>0&&start<end&&TextCount.IsContinuation(text.GetCharAt(start-1),text.GetCharAt(start))?columns-1:columns;
}
DigitSet Digits(Brush ink,double size){
    for(int i=0;i<digitSets.Count;i++){
        var found=digitSets[i];
        if(found.Size==size&&found.Ink==ink){found.Used=true;return found;}
    }
    var digits=new DigitSet(ink,size,digitDpi,digitCulture){Used=true};
    digitSets.Add(digits);
    return digits;
}
DigitSet BeginNumbers(double dpi){
    var culture=CultureInfo.CurrentCulture;
    if(digitDpi!=dpi||digitCulture!=culture){digitSets.Clear();digitDpi=dpi;digitCulture=culture;}
    for(int i=digitSets.Count-1;i>=0;i--){
        var set=digitSets[i];
        if(!set.Used&&(set.Size!=11||set.Ink!=Ink&&set.Ink!=MarkInk&&set.Ink!=RowHoverInk))digitSets.RemoveAt(i);
        set.Used=false;
    }
    return Digits(Ink,11);
}
void DrawNumber(DrawingContext dc,DigitSet digits,int number,int count,double left,double top,double width,ref int slot){
    if(digits.Tabular){
        dc.PushTransform(LabelPosition(slot++,left,top));
        do{
            dc.DrawDrawing(digits.Drawings[--count*10+number%10]);
            number/=10;
        }while(number!=0);
        dc.Pop();
    }else{
        double x=left+width;
        do{
            int digit=number%10;
            x-=digits.Advance[digit];
            dc.PushTransform(LabelPosition(slot++,x,top));
            dc.DrawDrawing(digits.Drawings[digit]);
            dc.Pop();
            number/=10;
        }while(number!=0);
    }
}
TranslateTransform LabelPosition(int slot,double x,double y){
    if(slot==labelPositions.Count)labelPositions.Add(null);
    var position=labelPositions[slot];
    if(position==null||position.X!=x||position.Y!=y){
        position=new TranslateTransform(x,y);
        position.Freeze();
        labelPositions[slot]=position;
    }
    return position;
}
protected override void OnRender(DrawingContext dc){
#if PROBES
PaintPasses++;
#endif
var editor=Editor;if(editor==null||!editor.IsVisible||editor.ActualHeight<=0||editor.ViewportWidth<=0)return;
#if PROBES
long paintStart=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
double bodyAscent,spacingExtra;BodyMetrics(editor,out bodyAscent,out spacingExtra);double lineHeight=TextBlock.GetLineHeight(editor);if(Double.IsNaN(lineHeight)||lineHeight<=0)lineHeight=editor.FontSize*1.5;double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;var view=editor.TextArea.TextView;view.EnsureVisualLines();
#if PROBES
RowPasses++;Painted.Clear();
#endif
var toGutter=view.TransformToVisual(this);
var toEditor=view.TransformToVisual(editor);
var editorMatrix=toEditor as MatrixTransform;
bool verticalOnly=editorMatrix!=null&&editorMatrix.Matrix.M12==0;
var scroll=view.ScrollOffset;
double clipTop=Math.Max(0,toGutter.Transform(new Point()).Y),clipBottom=Math.Min(ActualHeight,toGutter.Transform(new Point(0,view.ActualHeight)).Y);
var clipRect=new Rect(0,clipTop,Math.Max(0,Width),Math.Max(0,clipBottom-clipTop));
if(clipGeometry==null||clipGeometryRect!=clipRect){clipGeometry=new RectangleGeometry(clipRect);clipGeometry.Freeze();clipGeometryRect=clipRect;}
dc.PushClip(clipGeometry);
bool anyMarks=LineMarks.HasAny(editor.Document);
var hovered=HoveredRow();
var lines=view.VisualLines;
int slot=0;
var normal=BeginNumbers(dpi);
for(int i=0;i<lines.Count;i++){
    var visualLine=lines[i];
    var line=visualLine.FirstDocumentLine;
    int number=line.LineNumber;
    var first=visualLine.TextLines[0];
    double firstTop=visualLine.GetTextLineVisualYPosition(first,VisualYPosition.LineTop)-scroll.Y;
    double editorTop,editorBottom;
    if(verticalOnly&&visualLine.TextLines.Count==1){
        editorTop=toEditor.Transform(new Point(0,firstTop)).Y;
        editorBottom=toEditor.Transform(new Point(0,visualLine.GetTextLineVisualYPosition(first,VisualYPosition.LineBottom)-scroll.Y)).Y;
    }else{
        int column=visualLine.GetVisualColumn(0);
        editorTop=toEditor.Transform(visualLine.GetVisualPosition(column,VisualYPosition.LineTop)-scroll).Y;
        editorBottom=toEditor.Transform(visualLine.GetVisualPosition(column,VisualYPosition.LineBottom)-scroll).Y;
    }
    double rowHeight=Math.Max(1,editorBottom-editorTop);
    if(editorTop+rowHeight<0||editorTop>=ActualHeight)continue;
    bool marked=anyMarks&&LineMarks.IsMarked(editor.Document,line),hover=Object.ReferenceEquals(visualLine,hovered);
    Brush fill=marked?(hover?MarkHover:MarkFill):hover?RowHover:null,ink=marked?MarkInk:hover?RowHoverInk:Ink;
    if(!(rowHeight>0))rowHeight=lineHeight;
    var label=normal.Height>rowHeight?Digits(ink,Math.Max(1,11*Math.Max(1,rowHeight-2)/normal.Height)):ink==Ink?normal:Digits(ink,11);
    int count=0;
    double width=0;
    for(int n=number;n!=0;n/=10){count++;width+=label.Advance[n%10];}
    if(label.Tabular)width=label.Widths[count];
    double left=Math.Max(2,Width-width-7);
    double rowTop=toGutter.Transform(new Point(0,firstTop)).Y;
    double oldTop=toGutter.Transform(new Point(0,visualLine.GetTextLineVisualYPosition(first,VisualYPosition.Baseline)-scroll.Y)).Y-label.Baseline;
    double top=LargerThanRow(visualLine,editor.FontSize)?VirtualTop(rowTop,rowTop+first.Height,spacingExtra,bodyAscent,label.Baseline,label.Height):oldTop;
    Rect fillRect=fill==null?Rect.Empty:FillRect(rowTop,first.Height,top,label.Height,dpi);
#if PROBES
    var painted=Painted.Add(number,left,top,width,label.Height,rowHeight);
    painted.Baseline=top+label.Baseline;painted.RowTop=rowTop;painted.RowBottom=rowTop+first.Height;painted.Plain=oldTop;painted.Virtual=top!=oldTop;
    painted.Marked=marked;painted.Hovered=hover;painted.Fill=fillRect;painted.FillBrush=fill;painted.Ink=ink;
#endif
    if(fill!=null)dc.DrawRoundedRectangle(fill,null,fillRect,3,3);
    DrawNumber(dc,label,number,count,left,top,width,ref slot);
}
dc.Pop();if(dividerPen==null||!Object.ReferenceEquals(dividerPenInk,Ink)){dividerPen=new Pen(Ink,.4);dividerPenInk=Ink;}dc.DrawLine(dividerPen,new Point(Width-1,0),new Point(Width-1,ActualHeight));
#if PROBES
PaintMilliseconds+=(System.Diagnostics.Stopwatch.GetTimestamp()-paintStart)*1000.0/System.Diagnostics.Stopwatch.Frequency;
#endif
}
Rect FillRect(double rowTop,double rowHeight,double top,double height,double dpi){
    double left=Snap(2,dpi),right=Snap(Width-3,dpi),upper=Snap(Math.Max(rowTop,top-1),dpi),lower=Snap(Math.Min(rowTop+rowHeight,top+height+1),dpi);
    return new Rect(left,upper,Math.Max(0,right-left),Math.Max(0,lower-upper));
}
static double Snap(double value,double dpi){return Math.Round(value*dpi)/dpi;}
internal bool Covers(Point point){return IsVisible&&point.X>=0&&point.X<ActualWidth&&point.Y>=0&&point.Y<ActualHeight;}
internal ICSharpCode.AvalonEdit.Rendering.VisualLine RowAt(Point point){
    if(!Covers(point)||Editor==null||!Editor.IsVisible)return null;
    var view=Editor.TextArea.TextView;
    if(!view.VisualLinesValid)return null;
    double y=TranslatePoint(point,view).Y;
    if(y<0||y>=view.ActualHeight)return null;
    y+=view.VerticalOffset;
    var row=pointerRow;
    if(row==null||row.IsDisposed||y<row.VisualTop||y>=row.VisualTop+row.Height)
        pointerRow=row=view.GetVisualLineFromVisualTop(y);
    if(row==null||row.IsDisposed||row.TextLines.Count==0)return null;
    double top=row.GetTextLineVisualYPosition(row.TextLines[0],VisualYPosition.LineTop);
    return y>=top&&y<top+row.TextLines[0].Height?row:null;
}
ICSharpCode.AvalonEdit.Rendering.VisualLine HoveredRow(){return pointer.HasValue?RowAt(pointer.Value):null;}
bool SyncHover(){
    if(!pointer.HasValue&&invalidatedHover==0)return false;
    var hovered=HoveredRow();
    int hover=hovered==null?0:hovered.FirstDocumentLine.LineNumber;
    if(hover==invalidatedHover)return false;
    bool cursorChanged=(hover==0)!=(invalidatedHover==0);
    invalidatedHover=hover;
    if(cursorChanged&&HoverChanged!=null)HoverChanged(hover!=0);
    return true;
}
internal bool SetPointer(Point? point){
    if(!point.HasValue&&!pointer.HasValue)return false;
    pointer=point;
    if(SyncHover())InvalidateVisual();
    return invalidatedHover!=0;
}
}
public partial class MainWindow {
readonly TextGutter textGutter=new TextGutter();
void UpdateGutter(){if(area==null)return;if(fileOpenClosed||activeDocument==null||source==null){textGutter.Editor=null;textGutter.Visibility=Visibility.Collapsed;return;}bool show=editing;textGutter.Editor=source;textGutter.Ink=(Brush)Resources["Muted"];textGutter.MarkFill=(Brush)Resources["Accent"];textGutter.MarkHover=(Brush)Resources["PrimaryHover"];textGutter.MarkInk=(Brush)Resources["PrimaryInk"];textGutter.RowHover=(Brush)Resources["Ribbon"];textGutter.RowHoverInk=(Brush)Resources["Ink"];if(!show)SetGutterHover(null);textGutter.Visibility=show?Visibility.Visible:Visibility.Collapsed;if(!area.Children.Contains(textGutter))area.Children.Add(textGutter);Panel.SetZIndex(textGutter,10);if(show)textGutter.UpdateWidth();else source.Margin=new Thickness(0);textGutter.InvalidateVisual();}
int caretTextLine,caretTextColumn,caretTextSelected;
string caretTextLanguage,caretBeforeLine,caretBeforeColumn,caretTextPrefix,caretTextSuffix,caretSelection,caretTextValue,caretTextFramed;
CultureInfo caretTextCulture;
string CaretStatus(){
    if(fileOpenClosed||activeDocument==null||source==null||source.Document==null)return "";
    long probe=BenchProbeStart();
    try{
        textGutter.Editor=source;
        int line,column;textGutter.LineColumn(source.CaretIndex,out line,out column);
        int selected=SelectedCharacterCount();
        var culture=CultureInfo.CurrentCulture;
        if(caretTextLanguage!=language||caretBeforeLine==null){
            string format=T("{0}줄, {1}열");
            int first=format.IndexOf("{0}",StringComparison.Ordinal),second=format.IndexOf("{1}",StringComparison.Ordinal);
            caretBeforeLine=format.Substring(0,first);caretBeforeColumn=format.Substring(first+3,second-first-3);
            caretTextSuffix=format.Substring(second+3);
            caretTextLanguage=language;caretTextLine=0;caretSelection=null;
        }
        if(caretTextLine!=line){
            caretTextPrefix=caretBeforeLine+line.ToString(CultureInfo.InvariantCulture)+caretBeforeColumn;
            caretTextLine=line;caretTextValue=null;
        }
        if(caretSelection==null||selected!=caretTextSelected||culture!=caretTextCulture){
            caretSelection=selected>0?"   "+String.Format(CultureInfo.InvariantCulture,T("선택 {0}자"),selected.ToString("N0",culture)):"";
            caretTextSelected=selected;caretTextCulture=culture;caretTextValue=null;
        }
        if(caretTextValue==null||column!=caretTextColumn){
            caretTextValue=String.Concat(caretTextPrefix,column.ToString(CultureInfo.InvariantCulture),caretTextSuffix,caretSelection);
            caretTextColumn=column;caretTextFramed=null;
        }
        return caretTextValue;
    }finally{BenchProbeEnd("caret-status",probe);}
}
void WriteCaretStatus(){
    caretStatusQueued=caretStatusPending=false;
    string value=CaretStatus();
    if(value.Length==0){if(statusCaret.Text!="[]   ")statusCaret.Text="[]   ";return;}
    if(caretTextFramed==null)caretTextFramed="["+value+"]   ";
    if(statusCaret.Text!=caretTextFramed)statusCaret.Text=caretTextFramed;
}
int statusFrontMatterLength;
internal int SelectedCharacterCount(){var area=source==null?null:source.TextArea;if(area==null||area.Document==null)return 0;var selection=area.Selection;if(selection==null||selection.IsEmpty)return 0;if(selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection){int rows=0;foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment row in selection.Segments){int rowStart=Math.Max(row.StartOffset,statusFrontMatterLength);if(row.EndOffset>rowStart)rows+=TextCount.Characters(area.Document,rowStart,row.EndOffset);}return rows;}var range=selection.SurroundingSegment;return VisibleSelectionCount(Math.Max(range.Offset,statusFrontMatterLength),range.EndOffset);}
const int VisibleCountLineLimit=400,VisibleCountCharLimit=65536;
const int CaretStatusDeferLines=60;
bool caretStatusQueued,caretStatusPending;
System.Windows.Threading.DispatcherOperation caretStatusWork;
void RefreshCaretStatusSoon(){
    var area=source==null?null:source.TextArea;
    var selection=area==null?null:area.Selection;
    bool big=false;
    if(selection!=null&&!selection.IsEmpty&&area.Document!=null){
        var range=selection.SurroundingSegment;
        int end=Math.Min(range.EndOffset,area.Document.TextLength),start=Math.Max(0,Math.Min(range.Offset,end));
        big=area.Document.GetLineByOffset(end).LineNumber-area.Document.GetLineByOffset(start).LineNumber>=CaretStatusDeferLines;
    }
    if(!big&&statusNotice!=null){RefreshCaretStatus();return;}
    var priority=big?System.Windows.Threading.DispatcherPriority.Background:System.Windows.Threading.DispatcherPriority.DataBind;
    caretStatusQueued=big;
    caretStatusPending=true;
    if(caretStatusWork==null)caretStatusWork=Dispatcher.BeginInvoke(priority,new Action(PublishCaretStatus));
    else if(caretStatusWork.Priority!=priority)caretStatusWork.Priority=priority;
}
void PublishCaretStatus(){
    caretStatusWork=null;
    if(!caretStatusPending)return;
    bool publish=caretStatusQueued||statusNotice==null;
    caretStatusQueued=caretStatusPending=false;
    if(publish)RefreshCaretStatus();
}
static int CountOnLine(string text,int from,int to){
    int count=to-from;
    for(int i=from+1;i<to;i++)if(TextCount.IsContinuation(text[i-1],text[i]))count--;
    return count;
}
int VisibleSelectionCount(int start,int end){
    var preview=livePreview;
    var document=source.Document;
    if(document==null||end<=start)return 0;
    if(preview==null||!LivePreviewAttached||PlainText||preview.Options==null||!preview.Options.HideMarkers)return textGutter.SelectionCharacters(document,start,end);
    end=Math.Min(end,document.TextLength);
    if(end-start>VisibleCountCharLimit)return textGutter.SelectionCharacters(document,start,end);
    DocumentLine first=document.GetLineByOffset(start),last=document.GetLineByOffset(end);
    if(last.LineNumber-first.LineNumber>=VisibleCountLineLimit)return textGutter.SelectionCharacters(document,start,end);
    int count=0;
    for(DocumentLine line=first;line!=null;line=line.NextLine){
        MarkdownLivePreview.LineInfo info=preview.Info(line);
        bool folded=info!=null&&(info.Delimiter||info.SetextUnderline>0||info.RefDefinition||info.FenceLine||info.HtmlTagLine);
        int offset=line.Offset,limit=offset+line.Length;
        int from=Math.Max(start,offset),to=Math.Min(end,limit);
        if(!folded&&to>from){
            int visible;
            if(info!=null&&info.Text!=null&&info.Text.Length==line.Length){
                visible=CountOnLine(info.Text,from-offset,to-offset);
                int covered=offset;
                foreach(MarkdownLivePreview.Replacement run in info.Replacements){
                    int runStart=Math.Max(covered,offset+run.Start),runEnd=Math.Min(limit,offset+run.Start+run.Length);
                    if(runEnd<=runStart)continue;
                    covered=runEnd;
                    int inside=Math.Min(to,runEnd)-Math.Max(from,runStart);
                    if(inside>0)visible-=CountOnLine(info.Text,Math.Max(from,runStart)-offset,Math.Min(to,runEnd)-offset);
                    if(run.Kind==MarkdownLivePreview.ReplacementKind.Glyph&&run.Label!=null&&runStart>=from&&runStart<to)visible+=TextCount.Characters(run.Label);
                }
            }else visible=TextCount.Characters(document,from,to);
            count+=Math.Max(0,visible);
        }
        if(line==last)break;
        if(!folded&&end>limit)count++;
    }
    return count;
}
string CaretPositionText(int line,int column){return string.Format(System.Globalization.CultureInfo.InvariantCulture,T("{0}줄, {1}열"),line,column);}
void RefreshCaretStatus(){if(loading||fileOpenClosed||activeDocument==null||source==null||source.Document==null)return;if(statusNotice!=null){ClearStatusNotice();return;}if(statusCaret.Text.Length>0)WriteCaretStatus();}
}}
