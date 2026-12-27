using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
    readonly Border tableToolsHost=new Border {Visibility=Visibility.Collapsed};
    readonly List<Button> tableActions=new List<Button>();
    Border tableAlignDivider;
    bool tableToolsBuilt;
    void BuildTableTools(){SetupTableLevelKeys();AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(TableToolsPointerPressed),true);AddHandler(Mouse.MouseUpEvent,new MouseButtonEventHandler(TableToolsPointerReleased),true);AddHandler(Mouse.LostMouseCaptureEvent,new MouseEventHandler(TableToolsCaptureLost),true);Closed+=delegate{if(tableToolsWork!=null){tableToolsWork.Abort();tableToolsWork=null;}tableToolsPressed=false;UnhookTableLevelEdits();};}
    void EnsureTableToolsBuilt(){
        if(tableToolsBuilt)return;
        tableToolsBuilt=true;
        var row=new WrapPanel {Orientation=Orientation.Horizontal};tableToolsHost.Child=row;tableToolsHost.Padding=new Thickness(8,2,8,2);tableToolsHost.BorderThickness=new Thickness(0,0,0,1);tableToolsHost.SetResourceReference(Border.BackgroundProperty,"Ribbon");tableToolsHost.SetResourceReference(Border.BorderBrushProperty,"Line");DockPanel.SetDock(tableToolsHost,Dock.Top);
        int insertAt=root.Children.IndexOf(searchHost);if(insertAt<0)insertAt=root.Children.IndexOf(ribbonHost);insertAt=insertAt>=0?insertAt+1:root.Children.Count;root.Children.Insert(insertAt,tableToolsHost);
        tableToolsHost.SizeChanged+=delegate{QueueTableDividerFit();};
        string[] labels={"행 추가","행 제거","열 추가","열 제거","표 삭제","아래 문단 추가","왼쪽 정렬","가운데 정렬","오른쪽 정렬","표 내어쓰기","표 들여쓰기"};var buttons=new Button[labels.Length];for(int i=0;i<labels.Length;i++){int action=i;var button=new Button();SetupButton(button,labels[i],delegate{EditTable(action);});string[] keys={"rowAdd","rowRemove","colAdd","colRemove","tableDelete","paragraph","alignL","alignC","alignR","outdent","indent"};button.Content=i==5?IconLabelRow(keys[i],"아래 문단"):i>=9?TableLevelIcon(i==10):Ui.GridIcon(keys[i]);button.ToolTip=labels[i];System.Windows.Automation.AutomationProperties.SetName(button,labels[i]);button.Height=Ui.SquareSize;button.MinHeight=Ui.SquareSize;button.Padding=new Thickness(6,1,6,1);button.Margin=new Thickness(2,0,2,0);buttons[i]=button;tableActions.Add(button);}tableAlignDivider=TableToolDivider();row.Children.Add(buttons[6]);row.Children.Add(buttons[7]);row.Children.Add(buttons[8]);row.Children.Add(tableAlignDivider);row.Children.Add(buttons[0]);row.Children.Add(buttons[1]);row.Children.Add(buttons[2]);row.Children.Add(buttons[3]);row.Children.Add(TableToolDivider());row.Children.Add(buttons[4]);row.Children.Add(buttons[5]);row.Children.Add(TableToolDivider());row.Children.Add(buttons[9]);row.Children.Add(buttons[10]);
        // WPF hides tooltips on disabled controls unless ShowOnDisabled is set.
        ToolTipService.SetShowOnDisabled(buttons[9],true);ToolTipService.SetShowOnDisabled(buttons[10],true);
        CompactTableToolbar();
        string[] tipIds={"rowAdd","rowRemove","columnAdd","columnRemove","tableDelete","tableParagraph"};
        string[] tipCaptions={"행 추가","행 제거","열 추가","열 제거","표 삭제","아래 문단 추가"};
        for(int i=0;i<6&&i<tableActions.Count;i++)BindShortcutTip(tableActions[i],tipIds[i],tipCaptions[i],null);
        Ui.ToolbarText(tableToolsHost,FontFamily);TranslateTree(tableToolsHost);Ui.SetIconTheme(dark,this);
    }
    static Border TableToolDivider(){var divider=new Border {Width=1,Height=16,Margin=new Thickness(8,0,8,0)};divider.SetResourceReference(Border.BackgroundProperty,"Line");return divider;}
    bool tableDividerFitQueued;
    void QueueTableDividerFit(){
        if(tableDividerFitQueued)return;tableDividerFitQueued=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{tableDividerFitQueued=false;UpdateTableDividerFit();}));
    }
    void UpdateTableDividerFit(){
        var row=tableToolsHost.Child as Panel;
        if(row==null||row.Children.Count==0)return;
        double hostWidth=tableToolsHost.ActualWidth;
        if(hostWidth<=0&&root!=null)hostWidth=root.ActualWidth;
        if(hostWidth<=0)return;
        double available=hostWidth-tableToolsHost.Padding.Left-tableToolsHost.Padding.Right-tableToolsHost.BorderThickness.Left-tableToolsHost.BorderThickness.Right;
        if(available<=0)return;
        double sum=0;bool any=false;
        foreach(UIElement child in row.Children){
            var divider=child as Border;
            if(divider!=null&&divider.Width<=1.5){sum+=divider.Width+divider.Margin.Left+divider.Margin.Right;any=true;continue;}
            var element=child as FrameworkElement;if(element==null)continue;
            element.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            sum+=element.DesiredSize.Width;
        }
        if(!any)return;
        bool fit=sum<=available+0.5;
        foreach(UIElement child in row.Children){
            var divider=child as Border;
            if(divider==null||divider.Width>1.5)continue;
            if(fit){
                if(divider.Visibility!=Visibility.Visible){divider.Margin=new Thickness(Ui.DividerGap,0,Ui.DividerGap,0);divider.Visibility=Visibility.Visible;}
            }else if(divider.Visibility!=Visibility.Collapsed)divider.Visibility=Visibility.Collapsed;
        }
    }
    static FrameworkElement TableLevelIcon(bool indent){
        var icon=new Canvas {Width=20,Height=20};
        string box=indent?"M 8,4 H 18 M 8,10 H 18 M 8,16 H 18 M 8,3 V 17":"M 6,4 H 18 M 6,10 H 18 M 6,16 H 18 M 6,3 V 17";
        string arrow=indent?"M 1,10 H 5 M 3,8 L 5,10 L 3,12":"M 5,10 H 1 M 3,8 L 1,10 L 3,12";
        var lines=new System.Windows.Shapes.Path {Data=Geometry.Parse(box+" "+arrow),StrokeThickness=1.3,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
        lines.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");
        icon.Children.Add(lines);
        return icon;
    }
MarkdownLivePreview.LineInfo LiveTableRow(int offset,out ICSharpCode.AvalonEdit.Document.DocumentLine line){
    line=null;
    if(!LiveFormat||!LivePreviewAttached)return null;
    var document=source.Document;
    if(offset<0||offset>document.TextLength)return null;
    line=document.GetLineByOffset(offset);
    var info=livePreview.Info(line);
    return info.Table?info:null;
}
bool LiveTableAt(int offset){ICSharpCode.AvalonEdit.Document.DocumentLine line;return LiveTableRow(offset,out line)!=null;}
bool LiveTableCaret {get{return LiveTableAt(source.CaretIndex);}}
bool LiveTableCommandReady(int offset){return livePreview==null||livePreview.ResolveEditThrough(offset,MarkdownLivePreview.CommandBlockScanLimit);}
System.Windows.Threading.DispatcherOperation tableToolsWork;bool tableToolsChanging;
// AvalonEdit hit-tests again on mouse-up, so changing toolbar visibility mid-press can move the clicked text under the pointer.
bool tableToolsPressed;int tableToolsPressTick;
void UpdateTableTools(){
    if(tableToolsChanging)return;
    ICSharpCode.AvalonEdit.Document.DocumentLine caretLine;
    int offset=source.CaretIndex;
    var row=LiveTableRow(offset,out caretLine);
    bool shown=row!=null;
    if(!shown&&!tableToolsBuilt)return;
    EnsureTableToolsBuilt();
    HookTableLevelEdits();
    int first=0;bool table=false;
    if(shown){
        var head=row.TableStart;
        if(head!=null&&!head.IsDeleted&&(first=head.LineNumber)>0&&first<=caretLine.LineNumber)table=true;
        else{
            var info=MarkdownLivePreview.BlockAt(source.Document,caretLine,false,MarkdownLivePreview.KeystrokeBlockScanLimit);
            table=info.InTable&&info.TableFirstLine>0;
            first=info.TableFirstLine;
        }
    }
    int alignment=shown?LiveColumnAlignment(table,first,row,offset,caretLine.Offset):-1;
    for(int i=6;i<9&&i<tableActions.Count;i++)Active(tableActions[i],i-6==alignment);
    UpdateTableLevelTools(shown,table,first);
    if(tableToolsWork!=null||tableToolsHost.Visibility==(shown&&!readingImmersion?Visibility.Visible:Visibility.Collapsed))return;
    if(TableToolsPointerHeld())return;
    tableToolsWork=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
        tableToolsWork=null;if(fileOpenClosed||TableToolsPointerHeld())return;
        ApplyTableToolsVisibility();
    }));
}
void TableToolsPointerPressed(object sender,MouseButtonEventArgs e){
    if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right)return;
    tableToolsPressed=true;tableToolsPressTick=Environment.TickCount;
}
void TableToolsPointerReleased(object sender,MouseButtonEventArgs e){
    if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right)return;
    tableToolsPressed=false;
    UpdateTableTools();
}
void TableToolsCaptureLost(object sender,MouseEventArgs e){
    tableToolsPressed=false;
    UpdateTableTools();
}
bool TableToolsPointerHeld(){
    if(tableToolsPressed&&Mouse.LeftButton==MouseButtonState.Released&&Mouse.RightButton==MouseButtonState.Released&&unchecked(Environment.TickCount-tableToolsPressTick)>1000)tableToolsPressed=false;
    return tableToolsPressed||Mouse.LeftButton==MouseButtonState.Pressed||Mouse.RightButton==MouseButtonState.Pressed||EditorMouseCaptured();
}
bool EditorMouseCaptured(){return source!=null&&source.TextArea.IsMouseCaptured;}
void ApplyTableToolsVisibility(){
    if(tableToolsChanging)return;
    bool shown=!readingImmersion&&LiveTableCaret;
    if(!shown&&!tableToolsBuilt)return;
    EnsureTableToolsBuilt();
    Visibility wanted=shown?Visibility.Visible:Visibility.Collapsed;
    if(tableToolsHost.Visibility==wanted)return;
    tableToolsChanging=true;
    try{
        FrameworkElement surface=source;
        double top=surface.TranslatePoint(new Point(),root).Y,scroll=source.VerticalOffset;
        bool caretShown=RowShown(source.GetRectFromCharacterIndex(source.CaretIndex));
        tableToolsHost.Visibility=wanted;
        if(tableAlignDivider!=null)tableAlignDivider.Visibility=wanted;
        for(int i=6;i<tableActions.Count;i++)tableActions[i].Visibility=wanted;
        if(shown)UpdateTableDividerFit();
        UpdateLayout();
        double delta=surface.TranslatePoint(new Point(),root).Y-top;
        if(Math.Abs(delta)>.5){
            double target=Math.Max(0,scroll+delta);
            Rect row=delta>0&&caretShown?source.GetRectFromCharacterIndex(source.CaretIndex):Rect.Empty;
            if(!row.IsEmpty)target=Math.Min(target,Math.Max(0,source.VerticalOffset+row.Top-source.TextArea.TextView.TranslatePoint(new Point(),source).Y));
            ViewHold.ScrollVertical(source,target);ViewHold.Rebase(source);
        }
        // Scrolling alone does not reposition the native caret or IME composition window after the editor moves.
        if(source!=null)source.TextArea.Caret.Show();
    }finally{tableToolsChanging=false;}
}
int liveTableFirst;int[] liveAlignColumns;
ICSharpCode.AvalonEdit.Document.TextDocument liveAlignDocument;
bool liveAlignDirty;
bool LiveTableExtent(out int first,out int last){
    var document=source.Document;
    var line=document.GetLineByOffset(source.CaretIndex);
    return MarkdownLivePreview.TryTableExtent(document,line,MarkdownTableCommands.MaxExpandLines,out first,out last)==MarkdownLivePreview.TableExtentStatus.Found;
}
int LiveColumnAlignment(bool table,int first,MarkdownLivePreview.LineInfo row,int offset,int lineOffset){
    if(!table){liveAlignDocument=null;liveAlignDirty=false;liveAlignColumns=null;liveTableFirst=0;return 0;}
    var document=source.Document;
    if(liveAlignDirty||!Object.ReferenceEquals(document,liveAlignDocument)||first!=liveTableFirst||liveAlignColumns==null){
        liveAlignColumns=DelimiterAlignments(document.GetText(document.GetLineByNumber(first+1)));
        liveAlignDocument=document;liveAlignDirty=false;liveTableFirst=first;
    }
    int column=MarkdownLivePreview.OwningCellAt(row.Cells,offset-lineOffset);
    if(column<0)column=MarkdownTableCommands.CellIndexAt(document,offset);
    return column<liveAlignColumns.Length?liveAlignColumns[column]:0;
}
internal static int DelimiterAlignment(string line,int column){int[] values=DelimiterAlignments(line);return column>=0&&column<values.Length?values[column]:0;}
static int[] DelimiterAlignments(string line){if(line==null)return new int[0];string value=line.Trim();if(value.StartsWith("|",StringComparison.Ordinal))value=value.Substring(1);if(value.EndsWith("|",StringComparison.Ordinal))value=value.Substring(0,value.Length-1);string[] cells=value.Split('|');var result=new int[cells.Length];for(int i=0;i<cells.Length;i++){string cell=cells[i].Trim();result[i]=cell.StartsWith(":",StringComparison.Ordinal)&&cell.EndsWith(":",StringComparison.Ordinal)?1:cell.EndsWith(":",StringComparison.Ordinal)?2:0;}return result;}
int LiveTableTargetOffset(ICSharpCode.AvalonEdit.Document.TextDocument d){return Math.Max(0,Math.Min(source.CaretIndex,d.TextLength));}
static CommandResult TableMoveCommand(ICSharpCode.AvalonEdit.Document.TextDocument d,int targetOffset,int axisAction){
    switch(axisAction){
        case 0:return MarkdownTableCommands.MoveColumnLeft(d,targetOffset);
        case 1:return MarkdownTableCommands.MoveColumnRight(d,targetOffset);
        case 2:return MarkdownTableCommands.MoveRowUp(d,targetOffset);
        case 3:return MarkdownTableCommands.MoveRowDown(d,targetOffset);
        default:return null;
    }
}
void MoveTableAxis(int axisAction){
    if(!LiveTableCaret||!LiveTableCommandReady(source.CaretIndex))return;
    RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){
        return TableMoveCommand(d,LiveTableTargetOffset(d),axisAction);
    });
    UpdateTableTools();
}
void LiveEditTable(int action){if(!LiveTableCaret||!LiveTableCommandReady(source.CaretIndex))return;RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){int t=LiveTableTargetOffset(d);switch(action){case 0:return MarkdownTableCommands.AddRowBelow(d,t);case 1:return MarkdownTableCommands.RemoveRow(d,t);case 2:return MarkdownTableCommands.AddColumnRight(d,t);case 3:return MarkdownTableCommands.RemoveColumn(d,t);case 4:return MarkdownTableCommands.DeleteTable(d,t);case 5:return MarkdownTableCommands.ParagraphAfterGap(d,t);default:return MarkdownTableCommands.AlignColumn(d,t,action-6);}});UpdateTableTools();}
internal bool TableLevel(bool indent){
    if(!LiveTableCaret||!LiveTableCommandReady(source.CaretIndex))return false;
    bool moved=RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){
        int t=LiveTableTargetOffset(d);
        return indent?MarkdownTableCommands.IndentTable(d,t,s,l):MarkdownTableCommands.OutdentTable(d,t,s,l);
    });
    UpdateTableTools();
    return moved;
}
const int TableLevelScanLines=600;
ICSharpCode.AvalonEdit.Document.TextDocument tableLevelDocument;int tableLevelFirst,tableLevelLast;string tableLevelFirstText;bool tableLevelValid;bool tableLevelEdits;int tableLevelEditLow,tableLevelEditHigh;bool tableLevelEditBreak;bool liveLevelIndent,liveLevelOutdent;string liveLevelIndentReason,liveLevelOutdentReason;
SourceEditor tableLevelSource;
void HookTableLevelEdits(){
    if(Object.ReferenceEquals(tableLevelSource,source))return;
    if(tableLevelSource!=null)tableLevelSource.ContentDelta-=TableLevelDocumentChanged;
    tableLevelValid=false;liveAlignDirty=true;tableLevelEdits=false;tableLevelEditBreak=false;
    tableLevelSource=source;
    if(tableLevelSource!=null)tableLevelSource.ContentDelta+=TableLevelDocumentChanged;
}
void UnhookTableLevelEdits(){if(tableLevelSource!=null)tableLevelSource.ContentDelta-=TableLevelDocumentChanged;tableLevelSource=null;}
void TableLevelDocumentChanged(object sender,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
    var document=source==null?null:source.Document;
    if(document==null||change==null)return;
    int length=document.TextLength;int offset=change.Offset<0?0:change.Offset>length?length:change.Offset;
    int low=document.GetLineByOffset(offset).LineNumber,high=low;
    if(change.InsertionLength>0){int end=offset+change.InsertionLength;if(end<offset||end>length)end=length;high=document.GetLineByOffset(end).LineNumber;}
    if(!tableLevelEdits){tableLevelEdits=true;tableLevelEditLow=low;tableLevelEditHigh=high;}else{if(low<tableLevelEditLow)tableLevelEditLow=low;if(high>tableLevelEditHigh)tableLevelEditHigh=high;}
    bool lineBreak=HasLineBreak(change.InsertedText)||HasLineBreak(change.RemovedText);
    if(lineBreak){
        if(!tableLevelEditBreak)tableLevelEditBreak=true;
        liveAlignDirty=true;
    }else if(liveTableFirst>0&&low<=liveTableFirst+1&&high>=liveTableFirst){
        liveAlignDirty=true;
    }
}
bool TableLevelCacheHit(int first,int last,string firstIndent){
    if(!tableLevelValid||!Object.ReferenceEquals(tableLevelDocument,source.Document))return false;
    if(first!=tableLevelFirst||last!=tableLevelLast||firstIndent!=tableLevelFirstText)return false;
    if(!tableLevelEdits)return true;
    int from=first-TableLevelScanLines;if(from<1)from=1;
    if(tableLevelEditLow<first&&tableLevelEditHigh>=from)return false;
    if(tableLevelEditLow<=last+1&&tableLevelEditHigh>=last+1)return false;
    return !(tableLevelEditBreak&&tableLevelEditLow<=last&&tableLevelEditHigh>=last);
}
bool TableLevelExtentHit(ICSharpCode.AvalonEdit.Document.TextDocument document,int first,string firstIndent){
    if(tableLevelLast>document.LineCount)return false;
    if(!TableLevelCacheHit(first,tableLevelLast,firstIndent))return false;
    if(!tableLevelEdits)return true;
    if(tableLevelEditBreak||tableLevelEditLow<first||tableLevelEditHigh>tableLevelLast||tableLevelEditHigh-tableLevelEditLow>16)return false;
    for(int n=tableLevelEditLow;n<=tableLevelEditHigh;n++){
        var edited=MarkdownLivePreview.BlockAt(document,document.GetLineByNumber(n),false,MarkdownLivePreview.KeystrokeBlockScanLimit);
        if(!edited.InTable||edited.TableFirstLine!=first)return false;
    }
    if(tableLevelEditHigh==tableLevelLast&&tableLevelLast<document.LineCount){
        var below=MarkdownLivePreview.BlockAt(document,document.GetLineByNumber(tableLevelLast+1),false,MarkdownLivePreview.KeystrokeBlockScanLimit);
        if(below.InTable)return false;
    }
    return true;
}
void ComputeTableLevelState(ICSharpCode.AvalonEdit.Document.TextDocument document,int first,int last,string firstIndent){
    string indentReason,outdentReason;
    MarkdownTableCommands.TableLevelState(document,first,last,out liveLevelIndent,out liveLevelOutdent,out indentReason,out outdentReason);
    liveLevelIndentReason=indentReason;liveLevelOutdentReason=outdentReason;
    tableLevelDocument=document;tableLevelFirst=first;tableLevelLast=last;tableLevelFirstText=firstIndent;tableLevelValid=true;tableLevelEdits=false;tableLevelEditBreak=false;
}
void UpdateTableLevelTools(bool shown,bool table,int first){
    if(tableActions.Count<11)return;
    bool indentAvailable=false,outdentAvailable=false;string indentTip=null,outdentTip=null;
    if(shown&&table){
        var document=source.Document;
        bool sameHead=tableLevelValid&&Object.ReferenceEquals(tableLevelDocument,document)&&first==tableLevelFirst&&
            (!tableLevelEdits||(!tableLevelEditBreak&&tableLevelEditLow>first));
        string firstIndent=sameHead?tableLevelFirstText:MarkdownTableCommands.TableIndent(document.GetText(document.GetLineByNumber(first)));
        if(TableLevelExtentHit(document,first,firstIndent)){
            tableLevelEdits=false;tableLevelEditBreak=false;
            indentAvailable=liveLevelIndent;outdentAvailable=liveLevelOutdent;
            indentTip=liveLevelIndentReason;outdentTip=liveLevelOutdentReason;
        }else{
            int fullFirst,fullLast;
            if(LiveTableExtent(out fullFirst,out fullLast)){
                if(fullFirst!=first)firstIndent=MarkdownTableCommands.TableIndent(document.GetText(document.GetLineByNumber(fullFirst)));
                if(TableLevelCacheHit(fullFirst,fullLast,firstIndent)){
                    tableLevelEdits=false;tableLevelEditBreak=false;
                }else{
                    ComputeTableLevelState(document,fullFirst,fullLast,firstIndent);
                }
                indentAvailable=liveLevelIndent;outdentAvailable=liveLevelOutdent;
                indentTip=liveLevelIndentReason;outdentTip=liveLevelOutdentReason;
            }
        }
    }
    Button outdent=tableActions[9],indent=tableActions[10];
    indent.IsEnabled=indentAvailable;outdent.IsEnabled=outdentAvailable;
    string inText=T(indentTip??"표 들여쓰기"),outText=T(outdentTip??"표 내어쓰기");
    if(!Object.Equals(indent.ToolTip,inText))indent.ToolTip=inText;
    if(!Object.Equals(outdent.ToolTip,outText))outdent.ToolTip=outText;
}
void EditTable(int action){if(action==9||action==10){TableLevel(action==10);return;}LiveEditTable(action);}
}}
