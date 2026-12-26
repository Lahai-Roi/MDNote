using System;using System.Globalization;using System.Collections.Generic;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;using System.Windows.Media;using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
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
SourceEditor editorSurface;internal SourceEditor Editor{get{return editorSurface;}set{if(editorSurface==value)return;editorSurface=value;pointer=null;invalidatedEditor=null;invalidatedDocVersion=null;invalidatedHover=0;if(HoverChanged!=null)HoverChanged(false);if(value==null)ReleaseColumns();}}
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
double invalidatedTop,invalidatedLeft,invalidatedWidth,invalidatedHeight;Brush invalidatedInk;
WeakReference columnDocument;int columnLineStart,columnOffset,columnValue,columnLine;bool columnValid;ITextSourceVersion columnVersion;
internal TextGutter(){Width=38;HorizontalAlignment=HorizontalAlignment.Left;IsHitTestVisible=false;ClipToBounds=true;}
static double measuredDpi=-1,digitWidth;
internal static double GutterWidth(int lines,double dpi){if(measuredDpi!=dpi){digitWidth=0;for(int i=0;i<10;i++){var glyph=new FormattedText(i.ToString(CultureInfo.InvariantCulture),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,NumberFace,11,Brushes.Black,dpi);digitWidth=Math.Max(digitWidth,glyph.WidthIncludingTrailingWhitespace);}measuredDpi=dpi;}int digits=1;for(int remaining=Math.Max(1,lines);remaining>=10;remaining/=10)digits++;return Math.Max(24,Math.Ceiling(digitWidth*(digits<=5?5:10)+12));}
internal double WidthForLines(int lines,double dpi){return GutterWidth(lines,dpi);}
internal void UpdateWidth(){if(Editor==null||Visibility!=Visibility.Visible)return;double desired=WidthForLines(Editor.Document.LineCount,VisualTreeHelper.GetDpi(this).PixelsPerDip);if(Width!=desired)Width=desired;var margin=Editor.Margin;if(margin.Left!=desired)Editor.Margin=new Thickness(desired,margin.Top,margin.Right,margin.Bottom);}
internal void InvalidateIfChanged(){var editor=Editor;if(editor==null)return;UpdateWidth();var view=editor.TextArea.TextView;double topInset=view==null?0:view.Margin.Top;string family=editor.FontFamily.Source;double fontSize=editor.FontSize,lineHeightKey=TextBlock.GetLineHeight(editor),dpiKey=VisualTreeHelper.GetDpi(this).PixelsPerDip,bottomInset=view==null?0:view.Margin.Bottom,paddingTop=editor.Padding.Top;TextWrapping wrap=editor.TextWrapping;long hash;object version;bool hashed=RowSignature(editor,out hash,out version);long marks=LineMarks.Version(editor.Document);var hovered=HoveredRow();int hover=hovered==null?0:hovered.FirstDocumentLine.LineNumber;if(HoverChanged!=null)HoverChanged(hover!=0);bool same=invalidatedEditor==editor&&invalidatedHashed==hashed&&(hashed?invalidatedHash==hash:Object.Equals(invalidatedDocVersion,version))&&String.Equals(invalidatedFamily,family)&&invalidatedWrap==wrap&&invalidatedSize.Equals(fontSize)&&invalidatedLineHeight.Equals(lineHeightKey)&&invalidatedDpi.Equals(dpiKey)&&invalidatedTopInset.Equals(topInset)&&invalidatedBottomInset.Equals(bottomInset)&&invalidatedPadding.Equals(paddingTop);if(same&&invalidatedTop==editor.VerticalOffset&&invalidatedLeft==editor.HorizontalOffset&&invalidatedWidth==editor.ViewportWidth&&invalidatedHeight==editor.ViewportHeight&&invalidatedInk==Ink&&invalidatedMarks==marks&&invalidatedHover==hover)return;invalidatedMarks=marks;invalidatedHover=hover;invalidatedEditor=editor;invalidatedHashed=hashed;invalidatedHash=hash;invalidatedDocVersion=version;invalidatedFamily=family;invalidatedWrap=wrap;invalidatedSize=fontSize;invalidatedLineHeight=lineHeightKey;invalidatedDpi=dpiKey;invalidatedTopInset=topInset;invalidatedBottomInset=bottomInset;invalidatedPadding=paddingTop;invalidatedTop=editor.VerticalOffset;invalidatedLeft=editor.HorizontalOffset;invalidatedWidth=editor.ViewportWidth;invalidatedHeight=editor.ViewportHeight;invalidatedInk=Ink;InvalidateVisual();}
static bool RowSignature(SourceEditor editor,out long rowHash,out object documentVersion){var view=editor.TextArea.TextView;rowHash=0;documentVersion=null;if(view==null||!view.VisualLinesValid){documentVersion=editor.Document.Version;return false;}long hash=editor.Document.LineCount;hash=hash*31+(long)Math.Round(view.Margin.Top*8);hash=hash*31+(long)Math.Round(editor.Padding.Top*8);var visualLines=view.VisualLines;for(int i=0;i<visualLines.Count;i++){var visualLine=visualLines[i];hash=hash*31+visualLine.FirstDocumentLine.LineNumber*1000003L+(long)Math.Round(visualLine.VisualTop*8);if(visualLine.TextLines.Count>0)hash=hash*31+(long)Math.Round(visualLine.TextLines[0].Baseline*8);}rowHash=hash;return true;}
internal int VisualRow(int logical){if(Editor==null||logical>=Editor.Document.LineCount)return -1;var rect=Editor.GetRectFromCharacterIndex(Editor.Document.GetLineByNumber(logical+1).Offset);var first=Editor.GetRectFromCharacterIndex(0);double height=TextBlock.GetLineHeight(Editor);return rect.IsEmpty||first.IsEmpty?-1:(int)Math.Round((rect.Top-first.Top)/height);}
internal static double VirtualTop(double rowTop,double rowBottom,double lineSpacingExtra,double bodyAscent,double labelBaseline,double labelHeight){
    double top=rowTop+(lineSpacingExtra>0?lineSpacingExtra/2:0)+bodyAscent-labelBaseline;
    if(top<rowTop||top+labelHeight>rowBottom)top=rowTop;
    return top;
}
static bool LargerThanRow(ICSharpCode.AvalonEdit.Rendering.VisualLine visualLine,double bodySize){
    if(visualLine.TextLines.Count==0)return false;
    int firstRowLength=visualLine.TextLines[0].Length;
    foreach(var element in visualLine.Elements){
        if(element==null||element.VisualColumn>=firstRowLength)continue;
        var properties=element.TextRunProperties;
        if(properties!=null&&properties.FontRenderingEmSize>bodySize+.5)return true;
    }
    return false;
}
static void BodyMetrics(SourceEditor editor,out double ascent,out double spacingExtra){
    var face=new Typeface(editor.FontFamily,editor.FontStyle,editor.FontWeight,editor.FontStretch);
    var metric=LiveCompositionGeometry.Metric(face,editor.FontSize);
    ascent=metric.Baseline;
    double lineHeight=TextBlock.GetLineHeight(editor);
    spacingExtra=Double.IsNaN(lineHeight)?0:lineHeight-metric.Height;
}
internal void LineColumn(int offset,out int line,out int column){
    var doc=Editor.Document;offset=Math.Max(0,Math.Min(offset,doc.TextLength));var at=doc.GetLineByOffset(offset);line=at.LineNumber;
    TrackColumns(doc);
    if(columnValid&&(!Object.Equals(columnVersion,doc.Version)||columnOffset>doc.TextLength||columnLineStart>doc.TextLength))columnValid=false;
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
protected override void OnRender(DrawingContext dc){
#if PROBES
PaintPasses++;
#endif
var editor=Editor;if(editor==null||!editor.IsVisible||editor.ActualHeight<=0||editor.ViewportWidth<=0)return;
#if PROBES
var paintWatch=System.Diagnostics.Stopwatch.StartNew();
#endif
double bodyAscent,spacingExtra;BodyMetrics(editor,out bodyAscent,out spacingExtra);double lineHeight=TextBlock.GetLineHeight(editor);if(Double.IsNaN(lineHeight)||lineHeight<=0)lineHeight=editor.FontSize*1.5;double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;var view=editor.TextArea.TextView;view.EnsureVisualLines();
#if PROBES
RowPasses++;Painted.Clear();
#endif
double clipTop=view.TranslatePoint(new Point(0,0),this).Y,clipBottom=view.TranslatePoint(new Point(0,view.ActualHeight),this).Y;clipTop=Math.Max(0,clipTop);clipBottom=Math.Min(ActualHeight,clipBottom);var clipRect=new Rect(0,clipTop,Math.Max(0,Width),Math.Max(0,clipBottom-clipTop));if(clipGeometry==null||clipGeometryRect!=clipRect){clipGeometry=new RectangleGeometry(clipRect);clipGeometry.Freeze();clipGeometryRect=clipRect;}dc.PushClip(clipGeometry);bool anyMarks=LineMarks.HasAny(editor.Document);var hovered=HoveredRow();foreach(var visualLine in view.VisualLines){int logical=visualLine.FirstDocumentLine.LineNumber-1;Rect rect=editor.GetRectFromCharacterIndex(editor.Document.GetLineByNumber(logical+1).Offset);if(rect.IsEmpty||rect.Bottom<0||rect.Top>=ActualHeight)continue;bool marked=anyMarks&&LineMarks.IsMarked(editor.Document,visualLine.FirstDocumentLine),hover=Object.ReferenceEquals(visualLine,hovered);Brush fill=marked?(hover?MarkHover:MarkFill):hover?RowHover:null,ink=marked?MarkInk:hover?RowHoverInk:Ink;string value=(logical+1).ToString(CultureInfo.InvariantCulture);var label=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,NumberFace,11,ink,dpi);double rowHeight=rect.Height>0?rect.Height:lineHeight;if(label.Height>rowHeight)label=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,NumberFace,Math.Max(1,11*Math.Max(1,rowHeight-2)/label.Height),ink,dpi);double left=Math.Max(2,Width-label.Width-7);double rowTop=RowTop(view,visualLine);double top=RowLabelTop(view,visualLine,label,spacingExtra,bodyAscent,rowTop);Rect fillRect=fill==null?Rect.Empty:FillRect(rowTop,visualLine.TextLines[0].Height,top,label.Height,dpi);
#if PROBES
double oldTop=RowLabelTop(view,visualLine,label);var painted=Painted.Add(logical+1,left,top,label.Width,label.Height,rowHeight);painted.Baseline=top+label.Baseline;painted.RowTop=rowTop;painted.RowBottom=rowTop+visualLine.TextLines[0].Height;painted.Plain=oldTop;painted.Virtual=top!=oldTop;
painted.Marked=marked;painted.Hovered=hover;painted.Fill=fillRect;painted.FillBrush=fill;painted.Ink=ink;
#endif
if(fill!=null)dc.DrawRoundedRectangle(fill,null,fillRect,3,3);
dc.DrawText(label,new Point(left,top));}dc.Pop();if(dividerPen==null||!Object.ReferenceEquals(dividerPenInk,Ink)){dividerPen=new Pen(Ink,.4);dividerPenInk=Ink;}dc.DrawLine(dividerPen,new Point(Width-1,0),new Point(Width-1,ActualHeight));
#if PROBES
PaintMilliseconds+=paintWatch.Elapsed.TotalMilliseconds;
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
    foreach(var row in view.VisualLines){
        if(row.TextLines.Count==0)continue;
        double top=row.GetTextLineVisualYPosition(row.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop);
        if(y>=top&&y<top+row.TextLines[0].Height)return row;
    }
    return null;
}
ICSharpCode.AvalonEdit.Rendering.VisualLine HoveredRow(){return pointer.HasValue?RowAt(pointer.Value):null;}
internal bool SetPointer(Point? point){pointer=point;InvalidateIfChanged();return HoveredRow()!=null;}
double RowLabelTop(ICSharpCode.AvalonEdit.Rendering.TextView view,ICSharpCode.AvalonEdit.Rendering.VisualLine visualLine,FormattedText label,double spacingExtra,double bodyAscent,double rowTop){
    if(!LargerThanRow(visualLine,Editor.FontSize))return RowLabelTop(view,visualLine,label);
    return VirtualTop(rowTop,rowTop+visualLine.TextLines[0].Height,spacingExtra,bodyAscent,label.Baseline,label.Height);
}
double RowLabelTop(ICSharpCode.AvalonEdit.Rendering.TextView view,ICSharpCode.AvalonEdit.Rendering.VisualLine visualLine,FormattedText label){
    double baseline=view.TranslatePoint(new Point(0,visualLine.GetTextLineVisualYPosition(visualLine.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.Baseline)-view.VerticalOffset),this).Y;
    return baseline-label.Baseline;
}
double RowTop(ICSharpCode.AvalonEdit.Rendering.TextView view,ICSharpCode.AvalonEdit.Rendering.VisualLine visualLine){
    return view.TranslatePoint(new Point(0,visualLine.GetTextLineVisualYPosition(visualLine.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop)-view.VerticalOffset),this).Y;
}
}
public partial class MainWindow {
readonly TextGutter textGutter=new TextGutter();
void UpdateGutter(){if(area==null)return;if(fileOpenClosed||activeDocument==null||source==null){textGutter.Editor=null;textGutter.Visibility=Visibility.Collapsed;return;}bool show=editing;textGutter.Editor=source;textGutter.Ink=(Brush)Resources["Muted"];textGutter.MarkFill=(Brush)Resources["Accent"];textGutter.MarkHover=(Brush)Resources["PrimaryHover"];textGutter.MarkInk=(Brush)Resources["PrimaryInk"];textGutter.RowHover=(Brush)Resources["Ribbon"];textGutter.RowHoverInk=(Brush)Resources["Ink"];if(!show)SetGutterHover(null);textGutter.Visibility=show?Visibility.Visible:Visibility.Collapsed;if(!area.Children.Contains(textGutter))area.Children.Add(textGutter);Panel.SetZIndex(textGutter,10);if(show)textGutter.UpdateWidth();else source.Margin=new Thickness(0);textGutter.InvalidateVisual();}
string CaretStatus(){if(fileOpenClosed||activeDocument==null||source==null||source.Document==null)return "";long probe=BenchProbeStart();try{textGutter.Editor=source;int line,column;textGutter.LineColumn(source.CaretIndex,out line,out column);string text=CaretPositionText(line,column);int selected=SelectedCharacterCount();return selected>0?text+"   "+string.Format(System.Globalization.CultureInfo.InvariantCulture,T("선택 {0}자"),selected.ToString("N0")):text;}finally{BenchProbeEnd("caret-status",probe);}}
int statusFrontMatterLength;
internal int SelectedCharacterCount(){var area=source==null?null:source.TextArea;if(area==null||area.Document==null)return 0;var selection=area.Selection;if(selection==null||selection.IsEmpty)return 0;if(selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection){int rows=0;foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment row in selection.Segments){int rowStart=Math.Max(row.StartOffset,statusFrontMatterLength);if(row.EndOffset>rowStart)rows+=TextCount.Characters(area.Document,rowStart,row.EndOffset);}return rows;}var range=selection.SurroundingSegment;return VisibleSelectionCount(Math.Max(range.Offset,statusFrontMatterLength),range.EndOffset);}
const int VisibleCountLineLimit=400,VisibleCountCharLimit=65536;
const int CaretStatusDeferLines=60;
bool caretStatusQueued;
void RefreshCaretStatusSoon(){
    var area=source==null?null:source.TextArea;
    var selection=area==null?null:area.Selection;
    bool big=false;
    if(selection!=null&&!selection.IsEmpty&&area.Document!=null){
        var range=selection.SurroundingSegment;
        int end=Math.Min(range.EndOffset,area.Document.TextLength),start=Math.Max(0,Math.Min(range.Offset,end));
        big=area.Document.GetLineByOffset(end).LineNumber-area.Document.GetLineByOffset(start).LineNumber>=CaretStatusDeferLines;
    }
    if(!big){RefreshCaretStatus();return;}
    if(caretStatusQueued)return;
    caretStatusQueued=true;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{caretStatusQueued=false;RefreshCaretStatus();}));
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
        int from=Math.Max(start,line.Offset),to=Math.Min(end,line.EndOffset);
        if(!folded&&to>from){
            int visible=TextCount.Characters(document,from,to);
            if(info!=null&&info.Text!=null&&info.Text.Length==line.Length){
                int covered=line.Offset;
                foreach(MarkdownLivePreview.Replacement run in info.Replacements){
                    int runStart=Math.Max(covered,line.Offset+run.Start),runEnd=Math.Min(line.EndOffset,line.Offset+run.Start+run.Length);
                    if(runEnd<=runStart)continue;
                    covered=runEnd;
                    int inside=Math.Min(to,runEnd)-Math.Max(from,runStart);
                    if(inside>0)visible-=TextCount.Characters(document,Math.Max(from,runStart),Math.Min(to,runEnd));
                    if(run.Kind==MarkdownLivePreview.ReplacementKind.Glyph&&run.Label!=null&&runStart>=from&&runStart<to)visible+=TextCount.Characters(run.Label);
                }
            }
            count+=Math.Max(0,visible);
        }
        if(line==last)break;
        if(!folded&&end>line.EndOffset)count++;
    }
    return count;
}
string CaretPositionText(int line,int column){return string.Format(System.Globalization.CultureInfo.InvariantCulture,T("{0}줄, {1}열"),line,column);}
void RefreshCaretStatus(){if(loading||fileOpenClosed||activeDocument==null||source==null||source.Document==null)return;if(statusNotice!=null){ClearStatusNotice();return;}if(statusCaret.Text.Length>0)statusCaret.Text="["+CaretStatus()+"]   ";}
}}
