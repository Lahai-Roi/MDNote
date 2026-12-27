using System;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace MDNote {
internal sealed class BlockMeta {
    internal string Kind, Original, Signature;
    internal BlockMeta(string kind,string original){Kind=kind;Original=original;}
}
internal static class MarkdownWriter {
    internal static void Track(Block block,string kind,string raw){var meta=new BlockMeta(kind,raw);block.Tag=meta;meta.Signature=Block(block,false);}
    internal static bool TaskItem(ListItem item){return item!=null&&TaskItem(item.Tag as string,item.Blocks);}
    static bool TaskItem(string tag,BlockCollection blocks){return tag!=null&&tag.StartsWith("task:")&&TaskMarker(TaskParagraph(blocks))!=null;}
    internal static Paragraph TaskParagraph(BlockCollection blocks){
        for(Block block=blocks.FirstBlock;block!=null;block=block.NextBlock){
            var paragraph=block as Paragraph;
            if(paragraph!=null)return paragraph;
            var section=block as Section;
            if(section!=null){var found=TaskParagraph(section.Blocks);if(found!=null)return found;}
        }
        return null;
    }
    internal static InlineUIContainer TaskMarker(Paragraph paragraph){
        if(paragraph==null)return null;
        for(Inline inline=paragraph.Inlines.FirstInline;inline!=null;inline=inline.NextInline){var marker=inline as InlineUIContainer;if(marker!=null&&Object.Equals(marker.Tag,"marker")&&marker.Child is System.Windows.Controls.CheckBox)return marker;}
        return null;
    }
    internal static bool IsAutoTableGap(Block block){var p=block as Paragraph;return p!=null&&Object.Equals(p.Tag,"mdnote:auto-table-gap")&&(p.Inlines.FirstInline==null||new TextRange(p.ContentStart,p.ContentEnd).Text.Length==0);}
    internal static string Write(FlowDocument doc){return JoinBlocks(doc.Blocks,true,new WriteBuffer());}
    internal static TextAlignment ColumnAlignment(Table table,int column){if(table==null||column<0||table.RowGroups.Count==0||table.RowGroups[0].Rows.Count==0)return TextAlignment.Left;var row=table.RowGroups[0].Rows[0];if(column>=row.Cells.Count)return TextAlignment.Left;var paragraph=row.Cells[column].Blocks.FirstBlock as Paragraph;return paragraph!=null?paragraph.TextAlignment:row.Cells[column].TextAlignment;}
    internal static bool ExplicitLeftAlignment(TableCell cell){var paragraph=cell==null?null:cell.Blocks.FirstBlock as Paragraph;return paragraph!=null&&paragraph.TextAlignment==TextAlignment.Left&&paragraph.ReadLocalValue(System.Windows.Documents.Block.TextAlignmentProperty)!=DependencyProperty.UnsetValue;}
    internal static bool TableSeparator(Block previous,string raw){if(!(previous is Table)||raw.Length==0)return false;int end=raw.IndexOf('\n');if(end<0)end=raw.Length;int pipe=raw.IndexOf('|');return pipe>=0&&pipe<end;}
    internal static char NextOrderedDelimiter(char previous){return previous=='.'?')':'.';}
    internal static char OrderedRunDelimiter(char delimiter,int expected,int actual,bool hasPrevious){return hasPrevious&&actual!=expected?NextOrderedDelimiter(delimiter):delimiter;}
    internal static string OrderedMarker(int number,char delimiter){return number.ToString(CultureInfo.InvariantCulture)+delimiter+" ";}
    static string AdjacentBlock(Block block,bool preserve,ref char previousDelimiter,WriteBuffer buffer){
        var list=block as System.Windows.Documents.List;
        bool ordered=list!=null&&list.MarkerStyle==TextMarkerStyle.Decimal;
        char delimiter=ordered?NextOrderedDelimiter(previousDelimiter):'\0';
        string result=Block(block,preserve,ordered?delimiter:'.',buffer);
        previousDelimiter=ordered?delimiter:'\0';return result;
    }
    static string JoinBlocks(BlockCollection blocks,bool preserve,WriteBuffer buffer){
        StringBuilder result=null;string first=null;Block previous=null;char delimiter='\0';
        for(Block block=blocks.FirstBlock;block!=null;block=block.NextBlock){
            if(IsAutoTableGap(block))continue;
            string raw=AdjacentBlock(block,preserve,ref delimiter,buffer);
            if(raw==null)return null;
            if(first==null)first=raw;
            else{
                if(result==null)result=new StringBuilder(first);
                if(TableSeparator(previous,raw))result.Append('\n');
                result.Append('\n').Append(raw);
            }
            previous=block;
        }
        return result==null?first??"":result.ToString();
    }
    internal static string Block(Block block,bool preserve){return Block(block,preserve,'.',new WriteBuffer());}
    static string Block(Block block,bool preserve,char delimiter,WriteBuffer buffer){
        var meta=block.Tag as BlockMeta;string kind=meta==null?"":meta.Kind;string result="";
        var p=block as Paragraph;
        if(p!=null){
            if(kind.Length>0&&kind.StartsWith("alert:"))return kind.Substring(6);
            if(kind.Length>0&&kind.StartsWith("code:")){
                string code=ParagraphText(p),fence=BacktickFence(code,2);
                result=fence+kind.Substring(5)+"\n"+code+"\n"+fence;
            }else{
                int level=-1;
                if(kind==""||kind.StartsWith("h:")){
                    level=Markdown.HeadingLevel(p,NormalSize(p));
                    kind=level>0?"h:":"";
                }
                if(kind==""&&p.BorderThickness.Left>0)kind="quote";else if(kind=="quote"&&p.BorderThickness.Left==0)kind="";
                bool inCell=InTableCell(p);
                result=Inlines(buffer,p,!inCell,level);
                bool unlisted=kind.Length>0&&kind.StartsWith("unlisted-indent:");
                if(!inCell&&(kind==""||kind=="blank"||unlisted)&&result.Length>0&&
                   (Char.IsDigit(result[0])||Char.IsWhiteSpace(result[0])||result.IndexOf('\n')>=0))
                    result=System.Text.RegularExpressions.Regex.Replace(result,@"(?m)^(\s*\d+)([.)])(?=\s|$)",m=>m.Groups[1].Value+(m.Groups[2].Value=="."?"&#46;":"&#41;"));
                if(unlisted){int indent;if(Int32.TryParse(kind.Substring(16),out indent))result=new string(' ',Math.Max(0,Math.Min(256,indent)))+result;}
                if(level>0)result=new string('#',level)+" "+result;
                else if(kind.Length>0&&kind.StartsWith("footnote:"))result="[^"+kind.Substring(9)+"]: "+result.Replace("\n","\n    ");
                else if(kind=="quote")result="> "+result.Replace("\n", "\n> ");
                else if(kind.Length>0&&kind.StartsWith("list:"))result=kind.Substring(5)+result;
            }
        } else if(block is Table){result=TableBlock((Table)block,buffer);if(result==null)return null;}
        else if(block is System.Windows.Documents.List){
            var list=(System.Windows.Documents.List)block;var lines=buffer.TakeBlock();
            int index=list.StartIndex;bool number=list.MarkerStyle==TextMarkerStyle.Decimal;
            foreach(ListItem item in list.ListItems){
                var blocks=item.Blocks;string tag=item.Tag as string;
                bool first=true,task=TaskItem(tag,blocks);
                string marker=number?OrderedMarker(index,delimiter):"- ";char childDelimiter='\0';
                for(Block b=blocks.FirstBlock;b!=null;b=b.NextBlock){
                    string s=AdjacentBlock(b,preserve,ref childDelimiter,buffer);
                    if(s==null)return null;
                    if(lines.Length>0)lines.Append('\n');
                    if(first){
                        lines.Append(marker);
                        if(task)lines.Append('[').Append(tag,5,tag.Length-5).Append("] ");
                    }else lines.Append(' ',marker.Length);
                    int at=0,nl;
                    while((nl=s.IndexOf('\n',at))>=0){
                        lines.Append(s,at,nl-at+1).Append(' ',marker.Length);at=nl+1;
                    }
                    lines.Append(s,at,s.Length-at);first=false;
                }
                index++;
            }
            result=buffer.FinishBlock(lines);
        }
        else if(block is Section){result=JoinBlocks(((Section)block).Blocks,preserve,buffer);if(result==null)return null;if(kind=="quote")result="> "+result.Replace("\n","\n> ");}
        else if(block is BlockUIContainer)result="---";
        if(preserve&&meta!=null&&meta.Signature==result)return meta.Original;
        return result;
    }
    const int MaxPasteTableCells=200000,MaxPasteTableColumns=256;
    internal static bool PasteTableFits(long rows,int columns){
        return columns<=MaxPasteTableColumns&&rows*columns<=MaxPasteTableCells;
    }
    internal static int PasteColumns(int span){return span<=MaxPasteTableColumns?Math.Max(1,span):1;}
    internal static int PasteColumnSpan(int span,int column,int widthAfter,int gridColumns){
        return span<=MaxPasteTableColumns&&column+span<=MaxPasteTableColumns?Math.Max(1,span):Math.Max(1,Math.Min(MaxPasteTableColumns,gridColumns)-column-widthAfter);
    }
    static int RowColumns(TableRow row){int width=0;foreach(TableCell cell in row.Cells)width+=PasteColumns(cell.ColumnSpan);return width;}
    static string TableBlock(Table table,WriteBuffer buffer){
        long rowCount=0;int gridColumns=0;var widths=new List<int>();
        foreach(TableRowGroup group in table.RowGroups){
            rowCount+=group.Rows.Count;
            foreach(TableRow row in group.Rows){int width=RowColumns(row);widths.Add(width);gridColumns=Math.Max(gridColumns,width);}
        }
        if(!PasteTableFits(rowCount,1))return null;
        var grids=new List<string[]>((int)rowCount);var carry=new List<int>();var headerCells=new List<TableCell>();int columns=0;
        var placed=new List<string>();var content=new List<string>();
        foreach(TableRowGroup g in table.RowGroups)for(int rowIndex=0;rowIndex<g.Rows.Count;rowIndex++){
            TableRow row=g.Rows[rowIndex];
            placed.Clear();int column=0,widthAfter=widths[grids.Count];
            foreach(TableCell cell in row.Cells){
                int span=cell.ColumnSpan;widthAfter-=PasteColumns(span);
                while(column<carry.Count&&carry[column]>0){carry[column]--;placed.Add("");column++;}
                int colspan=PasteColumnSpan(span,column,widthAfter,gridColumns);
                for(int k=1;k<colspan&&column+k<carry.Count;k++)if(carry[column+k]>0){colspan=k;break;}
                if(!PasteTableFits(rowCount,column+colspan))return null;
                content.Clear();AppendTableCellBlocks(cell.Blocks,content,buffer);
                string text=content.Count==1?content[0]:String.Join("\n",content);
                if(text.IndexOfAny(CellSyntax)>=0)text=MarkdownTableCommands.SerializeTableCell(text,false);
                int rowspan=HtmlTableModel.ClampRowSpan(Math.Max(1,cell.RowSpan),rowIndex,g.Rows.Count,g.Rows.Count);
                if(rowspan>1)while(carry.Count<column+colspan)carry.Add(0);
                for(int k=0;k<colspan;k++){placed.Add(k==0?text:"");if(rowspan>1)carry[column+k]=rowspan-1;}
                if(grids.Count==0)for(int k=0;k<colspan;k++)headerCells.Add(cell);
                column+=colspan;
            }
            for(int next=column;next<carry.Count;next++)if(carry[next]>0){
                carry[next]--;while(placed.Count<=next)placed.Add("");column=next+1;
            }
            grids.Add(placed.ToArray());if(column>columns)columns=column;
        }
        var result=buffer.TakeBlock();
        foreach(var cells in grids){
            bool first=result.Length==0;
            if(!first)result.Append('\n');
            result.Append("| ");
            for(int i=0;i<columns;i++){if(i>0)result.Append(" | ");if(i<cells.Length)result.Append(cells[i]);}
            result.Append(" |");
            if(!first)continue;
            result.Append("\n| ");
            for(int i=0;i<columns;i++){
                if(i>0)result.Append(" | ");
                TableCell header=i<headerCells.Count?headerCells[i]:null;
                TextAlignment alignment=ColumnAlignment(header);
                result.Append(alignment==TextAlignment.Center?":---:":alignment==TextAlignment.Right?"---:":ExplicitLeftAlignment(header)?":---":"---");
            }
            result.Append(" |");
        }
        return buffer.FinishBlock(result);
    }
    static readonly char[] CellSyntax={'|','\r','\n'};
    static void AppendTableCellBlocks(BlockCollection blocks,List<string> content,WriteBuffer buffer){
        for(Block block=blocks.FirstBlock;block!=null;block=block.NextBlock){
            var paragraph=block as Paragraph;
            if(paragraph!=null){
                var meta=paragraph.Tag as BlockMeta;
                content.Add(meta!=null&&meta.Kind.StartsWith("code:")?TableCellCodeLines(ParagraphText(paragraph)):Inlines(buffer,paragraph,false));
                continue;
            }
            var section=block as Section;
            if(section!=null){AppendTableCellBlocks(section.Blocks,content,buffer);continue;}
            var list=block as System.Windows.Documents.List;
            if(list!=null){
                bool ordered=list.MarkerStyle==TextMarkerStyle.Decimal;int number=list.StartIndex;
                foreach(ListItem item in list.ListItems){
                    int start=content.Count;AppendTableCellBlocks(item.Blocks,content,buffer);
                    if(content.Count>start)content[start]=TableCellListMarker(ordered?(int?)number:null,TaskItem(item)?(bool?)Object.Equals(item.Tag,"task:x"):null)+content[start];
                    number++;
                }
                continue;
            }
            var table=block as Table;
            if(table!=null)foreach(TableRowGroup group in table.RowGroups)foreach(TableRow row in group.Rows)
                foreach(TableCell cell in row.Cells)AppendTableCellBlocks(cell.Blocks,content,buffer);
        }
    }
    internal static string TableCellListMarker(int? number,bool? check){return number.HasValue?OrderedMarker(number.Value,'.'):!check.HasValue?"• ":check.Value?"☑ ":"☐ ";}
    static TextAlignment ColumnAlignment(TableCell cell){if(cell==null)return TextAlignment.Left;var paragraph=cell.Blocks.FirstBlock as Paragraph;return paragraph!=null?paragraph.TextAlignment:cell.TextAlignment;}
    enum FragmentKind {Run,Break,Raw}
    struct Fragment {
        internal FragmentKind Kind;
        internal string Text,Link,Color,Size,Outer,Middle,Inner;
        internal bool Bold,Italic,Strike,Underline,Code,Highlight;
        internal bool SameStyle(Fragment other){
            return other.Kind==FragmentKind.Run&&Bold==other.Bold&&Italic==other.Italic&&Strike==other.Strike&&
                Underline==other.Underline&&Code==other.Code&&Highlight==other.Highlight&&Link==other.Link&&
                Color==other.Color&&Size==other.Size&&Outer==other.Outer&&Middle==other.Middle&&Inner==other.Inner;
        }
        internal void AddTag(string tag){
            if(tag==Outer){Outer=Middle;Middle=Inner;Inner=null;}
            else if(tag==Middle){Middle=Inner;Inner=null;}
            if(Outer==null)Outer=tag;else if(Middle==null)Middle=tag;else Inner=tag;
        }
        internal bool HasTag(string tag){return Outer==tag||Middle==tag||Inner==tag;}
    }
    struct Wrap {internal string Kind,Value;internal int At,End;internal Wrap(string kind,string value){Kind=kind;Value=value;At=End=0;} internal int EmphasisWidth {get{return Kind=="bold"?2:Kind=="italic"?1:0;}}}
    sealed class WriteBuffer {
        internal readonly List<Fragment> Fragments=new List<Fragment>();
        internal readonly List<Wrap> Open=new List<Wrap>(),Wanted=new List<Wrap>(),Closed=new List<Wrap>();
        internal readonly StringBuilder Output=new StringBuilder(),Trail=new StringBuilder(),Lead=new StringBuilder();
        internal StringBuilder Merge;
        StringBuilder spareBlock;
        string colorText,sizeText,cssColor,cssSize,css;
        internal double LastSize;
        internal int LastColor;
        internal StringBuilder TakeBlock(){
            var block=spareBlock;
            if(block==null)return new StringBuilder();
            spareBlock=null;block.Length=0;return block;
        }
        internal string FinishBlock(StringBuilder block){spareBlock=block;return block.ToString();}
        internal string BrushColor(Color color){
            int value=(color.R<<16)|(color.G<<8)|color.B;
            if(colorText==null||LastColor!=value){LastColor=value;colorText="#"+value.ToString("X6",CultureInfo.InvariantCulture);}
            return colorText;
        }
        internal string FontSize(double size){
            if(sizeText==null||LastSize!=size){LastSize=size;sizeText=size.ToString("0.##",CultureInfo.InvariantCulture);}
            return sizeText;
        }
        internal string Css(string color,string size){
            if(cssColor!=color||cssSize!=size){
                cssColor=color;cssSize=size;
                css=color==null?"font-size:"+size+"px":size==null?"color:"+color:"color:"+color+";font-size:"+size+"px";
            }
            return css;
        }
    }
    internal sealed class InlineEmphasis {
        StringBuilder output,trail,lead;
        List<Wrap> open,wanted,closed;
        string direct;
        bool started;
        internal bool HasContent {get{return direct!=null||started&&output.Length>0;}}
        internal void Reset(){started=false;direct=null;}
        void Start(){
            if(output==null){
                output=new StringBuilder();trail=new StringBuilder();lead=new StringBuilder();
                open=new List<Wrap>();wanted=new List<Wrap>();closed=new List<Wrap>();
            }else{
                output.Length=trail.Length=lead.Length=0;
                open.Clear();closed.Clear();
            }
            if(direct!=null){output.Append(direct);direct=null;}
            started=true;
        }
        internal void Append(string text,string leading,string trailing,bool bold,bool italic){
            if(!started){
                if(direct==null&&!bold&&!italic&&text.Length!=0){
                    direct=leading.Length==0&&trailing.Length==0?text:leading+text+trailing;return;
                }
                Start();
            }
            lead.Append(leading);
            if(text.Length==0){lead.Append(trailing);return;}
            wanted.Clear();AddEmphasis(wanted,bold,italic);
            Transition(output,open,wanted,trail,lead,closed);
            output.Append(text);trail.Append(trailing);
        }
        internal void Finish(StringBuilder target,string outerOpen,string outerClose,string innerOpen,string innerClose){
            if(!HasContent){if(started)Release(target,lead);return;}
            if(!started){
                if(innerOpen.Length==0){target.Append(outerOpen).Append(direct).Append(outerClose);return;}
                Start();
            }
            FlushPending(output,open,trail,lead,closed);
            int shift=outerOpen.Length;
            if(innerOpen.Length>0){
                int first=0,last=output.Length;
                while(first<last&&Char.IsWhiteSpace(output[first]))first++;
                while(last>first&&Char.IsWhiteSpace(output[last-1]))last--;
                if(first<last){
                    if(innerOpen.EndsWith("==",StringComparison.Ordinal)){
                        if(output[last-1]=='='&&!HasOddBackslashes(output,last-1)){output.Insert(last-1,'\\');last++;}
                        if(output[first]=='='){output.Insert(first,'\\');last++;shift++;}
                    }else if(innerOpen.EndsWith("~~",StringComparison.Ordinal)){
                        if(output[last-1]=='~'&&!HasOddBackslashes(output,last-1)){output.Remove(last-1,1).Insert(last-1,"&#126;");last+=5;}
                        if(output[first]=='~'){output.Remove(first,1).Insert(first,"&#126;");last+=5;shift+=5;}
                    }
                    output.Insert(last,innerClose).Insert(first,innerOpen);shift+=innerOpen.Length;
                }
            }
            if(closed.Count==0){target.Append(outerOpen);Release(target,output);target.Append(outerClose);return;}
            output.Insert(0,outerOpen).Append(outerClose);
            target.Append(CheckEmphasis(output,0,closed,shift,outerOpen.Length)??output.ToString());
        }
    }
    static string Inlines(WriteBuffer buffer,Paragraph p,bool lineMarkers,int level=-1,TextPointer from=null,TextPointer to=null){
        var context=new ParagraphContext(p,level);
        buffer.Fragments.Clear();
        Collect(p.Inlines,ref context,new Fragment(),context.Foreground,buffer,from,to);
        return Render(buffer,lineMarkers);
    }
    internal static string InlineRange(Paragraph paragraph,TextPointer from,TextPointer to){
        return Inlines(new WriteBuffer(),paragraph,true,-1,from,to).TrimEnd('\r','\n');
    }
    static string Render(WriteBuffer buffer,bool lineMarkers){
        var merged=buffer.Fragments;
        if(merged.Count==0)return "";
        if(merged.Count>1)MergeFragments(merged,buffer);
        if(merged.Count==1){
            var only=merged[0];
            if(only.Kind==FragmentKind.Raw)return only.Text;
            if(only.Kind==FragmentKind.Break)return "\n";
            if(!only.Bold&&!only.Italic&&!only.Strike&&!only.Underline&&!only.Highlight&&!only.Code&&
                only.Link==null&&only.Color==null&&only.Size==null&&only.Outer==null&&only.Text.IndexOf('\r')<0&&
                MarkdownPlainText.BareLine(only.Text,0,only.Text.Length))return only.Text;
        }
        var output=buffer.Output;var open=buffer.Open;var closed=buffer.Closed;var wrappers=buffer.Wanted;
        output.Length=0;
        var trail=buffer.Trail;var lead=buffer.Lead;int lineStart=0;bool dollar=LineHasDollarPair(merged,0,0);
        for(int i=0;i<merged.Count;i++){
            var f=merged[i];
            if(f.Kind!=FragmentKind.Run){
                FlushPending(output,open,trail,lead,closed);
                if(f.Kind==FragmentKind.Break){CheckEmphasis(output,lineStart,closed);output.Append('\n');lineStart=output.Length;dollar=LineHasDollarPair(merged,i+1,0);}
                else output.Append(f.Text);
                continue;
            }
            string normalized=ModeLines.Canonical(f.Text);int start=0;
            while(true){
                int newline=normalized.IndexOf('\n',start);
                string piece=newline<0?normalized.Substring(start):normalized.Substring(start,newline-start);
                if(piece.Length!=0){
                    Wrappers(f,buffer);
                    EmitPiece(piece,f.Code,wrappers,output,open,trail,lead,closed,lineMarkers,dollar);
                }
                if(newline<0)break;
                FlushPending(output,open,trail,lead,closed);CheckEmphasis(output,lineStart,closed);
                output.Append('\n');lineStart=output.Length;start=newline+1;dollar=LineHasDollarPair(merged,i,start);
            }
        }
        FlushPending(output,open,trail,lead,closed);
        return CheckEmphasis(output,lineStart,closed)??output.ToString();
    }
    static void MergeFragments(List<Fragment> fragments,WriteBuffer buffer){
        int count=0;
        for(int i=0;i<fragments.Count;i++){
            var f=fragments[i];
            if(f.Kind==FragmentKind.Run&&i+1<fragments.Count&&f.SameStyle(fragments[i+1])){
                var text=buffer.Merge??(buffer.Merge=new StringBuilder());
                text.Length=0;text.Append(f.Text);
                do{text.Append(fragments[++i].Text);}while(i+1<fragments.Count&&f.SameStyle(fragments[i+1]));
                f.Text=text.ToString();
            }
            if(f.Kind==FragmentKind.Run&&i+1<fragments.Count&&fragments[i+1].Kind==FragmentKind.Run&&
               f.Text.EndsWith("\r",StringComparison.Ordinal)&&fragments[i+1].Text.StartsWith("\n",StringComparison.Ordinal))
                f.Text=f.Text.Substring(0,f.Text.Length-1);
            fragments[count++]=f;
        }
        if(count<fragments.Count)fragments.RemoveRange(count,fragments.Count-count);
    }
    internal static bool HasOddBackslashPipe(string text){
        if(String.IsNullOrEmpty(text))return false;
        for(int i=0;i<text.Length;i++){
            if(text[i]!='|')continue;
            int bs=0;
            for(int q=i-1;q>=0&&text[q]=='\\';q--)bs++;
            if((bs&1)!=0)return true;
        }
        return false;
    }
    internal static string HtmlTableCode(string text){
        return "<code>"+text.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;").Replace("\\|","\\</code><code>|")+"</code>";
    }
    internal static string InlineCode(string text,bool inTableCell){return inTableCell&&HasOddBackslashPipe(text)?HtmlTableCode(text):Code(text);}
    internal static string TableCellCodeLines(string text){
        string[] lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        for(int i=0;i<lines.Length;i++)if(lines[i].Length>0)lines[i]=InlineCode(lines[i],true);
        return String.Join("\n",lines);
    }
    static bool HasOddBackslashes(StringBuilder text,int at){int bs=0;for(int q=at-1;q>=0&&text[q]=='\\';q--)bs++;return (bs&1)!=0;}
    internal static void EscapeImageBang(StringBuilder output){if(output.Length==0||output[output.Length-1]!='!'||HasOddBackslashes(output,output.Length-1))return;output.Insert(output.Length-1,'\\');}
    static bool LineHasDollarPair(List<Fragment> merged,int index,int start){
        int count=0;
        string prevLink=null;
        for(int i=index;i<merged.Count;i++,start=0){
            var f=merged[i];
            if(f.Kind==FragmentKind.Break)return count>=2;
            if(f.Kind==FragmentKind.Raw)continue;
            if(start<f.Text.Length&&f.Link!=null&&!String.Equals(f.Link,prevLink,StringComparison.Ordinal)){
                for(int k=0;k<f.Link.Length;k++)if(f.Link[k]=='$'&&++count>=2)return true;
            }
            prevLink=f.Link;
            for(int k=start;k<f.Text.Length;k++){
                char c=f.Text[k];
                if(c=='\n'||c=='\r')return count>=2;
                if(c=='$'&&++count>=2)return true;
            }
        }
        return count>=2;
    }
    static void EmitPiece(string piece,bool code,List<Wrap> wrappers,StringBuilder output,List<Wrap> open,StringBuilder trail,StringBuilder lead,List<Wrap> closed,bool lineMarkers,bool escapeDollar){
        if(code){
            Transition(output,open,wrappers,trail,lead,closed);
            if(!lineMarkers&&HasOddBackslashPipe(piece))output.Append(HtmlTableCode(piece));
            else{
                string fence=BacktickFence(piece,0);bool pad=PadCode(piece);
                output.Append(fence);if(pad)output.Append(' ');
                output.Append(piece);if(pad)output.Append(' ');
                output.Append(fence);
            }
            return;
        }
        int at=0;
        while(at<piece.Length&&Char.IsWhiteSpace(piece[at]))at++;
        if(at==piece.Length){EmitWhitespace(piece,wrappers,output,open,trail,closed);return;}
        if(at>0)lead.Append(piece,0,at);
        Transition(output,open,wrappers,trail,lead,closed);
        bool lineStart=lineMarkers&&OnlySpacesSinceNewline(output);
        while(at<piece.Length){
            int end=at;bool tildes=false,equals=false;
            while(end<piece.Length&&!Char.IsWhiteSpace(piece[end])){
                if(end>at){
                    if(piece[end]=='~'&&piece[end-1]=='~')tildes=true;
                    if(piece[end]=='='&&piece[end-1]=='=')equals=true;
                }
                end++;
            }
            if(open.Count>0&&open[open.Count-1].Kind=="strike"&&(piece[at]=='~'||piece[end-1]=='~'))tildes=true;
            AppendEscaped(output,piece,at,end,lineStart,tildes,equals,escapeDollar);
            at=end;lineStart=false;
            while(at<piece.Length&&Char.IsWhiteSpace(piece[at]))at++;
            if(at>end)(at==piece.Length?trail:output).Append(piece,end,at-end);
        }
    }
    static void EmitWhitespace(string piece,List<Wrap> wrappers,StringBuilder output,List<Wrap> open,StringBuilder trail,List<Wrap> closed){
        int keep=CommonPrefix(open,wrappers),outer=OuterCount(open);
        while(keep>0&&open[keep-1].EmphasisWidth>0)keep--;
        CloseFrom(output,open,Math.Max(keep,outer),closed);
        if(keep<outer){Release(output,trail);CloseFrom(output,open,keep,closed);}
        trail.Append(piece);
    }
    static void Wrappers(Fragment style,WriteBuffer buffer){
        var list=buffer.Wanted;
        list.Clear();
        if(style.Link!=null)list.Add(new Wrap("link",style.Link));
        if(style.Color!=null||style.Size!=null)list.Add(new Wrap("span",buffer.Css(style.Color,style.Size)));
        if(style.Underline)list.Add(new Wrap("html","ins"));
        if(style.Outer!=null)list.Add(new Wrap("html",style.Outer));
        if(style.Middle!=null)list.Add(new Wrap("html",style.Middle));
        if(style.Inner!=null)list.Add(new Wrap("html",style.Inner));
        if(style.Highlight&&!MainWindow.PasteHighlightSuppressed)list.Add(new Wrap("highlight",""));
        bool bold=style.Bold&&!MainWindow.PasteBoldSuppressed;
        bool italic=style.Italic&&!MainWindow.PasteItalicSuppressed;
        bool strike=style.Strike&&!MainWindow.PasteStrikeSuppressed;
        if(strike)list.Add(new Wrap("strike",""));
        AddEmphasis(list,bold,italic);
    }
    static void AddEmphasis(List<Wrap> wrappers,bool bold,bool italic){
        if(italic)wrappers.Add(new Wrap("italic","*"));
        if(bold)wrappers.Add(new Wrap("bold",""));
    }
    static int CommonPrefix(List<Wrap> open,List<Wrap> wrappers){int count=Math.Min(open.Count,wrappers.Count),i=0;while(i<count&&open[i].Kind==wrappers[i].Kind&&String.Equals(open[i].Value,wrappers[i].Value,StringComparison.Ordinal))i++;return i;}
    static void Transition(StringBuilder output,List<Wrap> open,List<Wrap> wrappers,StringBuilder trail,StringBuilder lead,List<Wrap> closed){
        int common=CommonPrefix(open,wrappers);
        if(common<open.Count&&common<wrappers.Count&&open[common].EmphasisWidth>0&&wrappers[common].EmphasisWidth>0){
            if(common+1<wrappers.Count&&open[common].Kind==wrappers[common+1].Kind){
                var outer=wrappers[common+1];wrappers[common+1]=wrappers[common];wrappers[common]=outer;
                common=CommonPrefix(open,wrappers);
            }else if(common+1<open.Count&&open[common+1].Kind==wrappers[common].Kind&&open[common].At+open[common].EmphasisWidth==open[common+1].At){
                var outer=open[common+1];var inner=open[common];outer.At=inner.At;inner.At+=outer.EmphasisWidth;
                open[common]=outer;open[common+1]=inner;common=CommonPrefix(open,wrappers);
            }
        }
        if(common<wrappers.Count||common>0){
            CloseFrom(output,open,Math.Max(common,OuterCount(open)),closed);Release(output,trail);CloseFrom(output,open,common,closed);
            int inner=Math.Max(common,OuterCount(wrappers));OpenFrom(output,open,wrappers,common,inner);Release(output,lead);OpenFrom(output,open,wrappers,inner,wrappers.Count);
        }
        else{CloseFrom(output,open,OuterCount(open),closed);Release(output,trail);CloseFrom(output,open,0,closed);Release(output,lead);}
    }
    static int OuterCount(List<Wrap> list){int i=0;while(i<list.Count&&(list[i].Kind=="link"||list[i].Kind=="span"||list[i].Kind=="html"))i++;return i;}
    static void EscapeWrapperEdge(StringBuilder output,Wrap wrap){
        int last=output.Length-1;
        if(last<0||wrap.Kind!="strike"&&wrap.Kind!="highlight")return;
        char marker=wrap.Kind=="strike"?'~':'=';
        if(output[last]==marker&&!HasOddBackslashes(output,last))output.Remove(last,1).Append(marker=='~'?"&#126;":"&#61;");
    }
    static void CloseFrom(StringBuilder output,List<Wrap> open,int keep,List<Wrap> closed){
        for(int i=open.Count-1;i>=keep;i--){
            var wrap=open[i];
            EscapeWrapperEdge(output,wrap);
            if(wrap.Kind=="link")output.Append("](").Append(MarkdownCommands.SerializeLinkDestination(wrap.Value,false)).Append(')');
            else if(wrap.Kind=="html")output.Append("</").Append(wrap.Value).Append('>');
            else if(wrap.Kind=="span")output.Append("</span>");
            else output.Append(Marker(wrap));
            if(wrap.EmphasisWidth>0){wrap.End=output.Length;closed.Add(wrap);}
            open.RemoveAt(i);
        }
    }
    static void OpenFrom(StringBuilder output,List<Wrap> open,List<Wrap> wrappers,int from,int to){
        for(int i=from;i<to;i++){
            var wrap=wrappers[i];
            if(wrap.Kind=="link")EscapeImageBang(output);
            else EscapeWrapperEdge(output,wrap);
            wrap.At=output.Length;
            if(wrap.Kind=="link")output.Append('[');
            else if(wrap.Kind=="html")output.Append('<').Append(wrap.Value).Append('>');
            else if(wrap.Kind=="span")output.Append("<span style=\"").Append(wrap.Value).Append("\">");
            else output.Append(Marker(wrap));
            open.Add(wrap);
        }
    }
    static string Marker(Wrap wrap){return wrap.Kind=="strike"?"~~":wrap.Kind=="highlight"?"==":wrap.Kind=="bold"?"**":wrap.Value;}
    static void Release(StringBuilder output,StringBuilder buffer){
        if(buffer.Length==0)return;
        if(buffer.Length==1)output.Append(buffer[0]);else output.Append(buffer);
        buffer.Length=0;
    }
    static void FlushPending(StringBuilder output,List<Wrap> open,StringBuilder trail,StringBuilder lead,List<Wrap> closed){CloseFrom(output,open,OuterCount(open),closed);Release(output,trail);CloseFrom(output,open,0,closed);Release(output,lead);}
    static bool LongStarRun(string line,int at){
        int left=at,right=at+1;
        while(left>0&&at-left<3&&line[left-1]=='*')left--;
        while(right<line.Length&&right-left<4&&line[right]=='*')right++;
        return right-left>=4;
    }
    static readonly char[] EmphasisSyntax={'\\','&','`','$','[','<',':','*','_','~','='};
    static bool FirstStarPair(string line,int start,out int at,out int end,out int width){
        at=line.IndexOfAny(EmphasisSyntax,start);end=width=0;
        if(at<0||line[at]!='*')return false;
        width=at+1<line.Length&&line[at+1]=='*'?2:1;
        int close=line.IndexOfAny(EmphasisSyntax,at+width);
        if(close<=at+width||line[close]!='*')return false;
        end=close+width;
        if(end>line.Length||width==2&&line[close+1]!='*'||end<line.Length&&line[end]=='*')return false;
        return MarkdownLivePreview.StarCanFlank(line,at,width,close,width);
    }
    internal static bool HasLeadingEmphasis(string line){
        int at,end,width;
        return line.Length<=MarkdownLivePreview.ParseLimit&&FirstStarPair(line,0,out at,out end,out width);
    }
    static bool SimpleEmphasis(string line,List<Wrap> closed,int delta,int prefix){
        int previous=prefix;
        foreach(var wrap in closed){
            int at,end,width;
            if(!FirstStarPair(line,previous,out at,out end,out width)||
                at!=wrap.At+delta||end!=wrap.End+delta||width!=wrap.EmphasisWidth)return false;
            previous=end;
        }
        return true;
    }
    static bool ValidEmphasis(string line,List<Wrap> closed,int delta,int prefix){
        if(line.Length>MarkdownLivePreview.ParseLimit)return false;
        if(SimpleEmphasis(line,closed,delta,prefix))return true;
        var tokens=MarkdownLivePreview.InlineTokens(line);
        foreach(var wrap in closed){
            int at=wrap.At+delta,end=wrap.End+delta,width=wrap.EmphasisWidth;
            int lo=0,hi=tokens.Count;
            while(lo<hi){int mid=(lo+hi)/2;if(tokens[mid].Start<at)lo=mid+1;else hi=mid;}
            if(lo==tokens.Count)return false;
            var token=tokens[lo];
            if(token.Start!=at||token.Kind!=MarkdownLivePreview.InlineTokenKind.Emphasis&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Strong||
                token.End!=end||token.BodyStart!=at+width||token.BodyEnd!=end-width||LongStarRun(line,at)||LongStarRun(line,end-1))return false;
        }
        return true;
    }
    static string CheckEmphasis(StringBuilder output,int start,List<Wrap> closed,int shift=0,int prefix=0){
        if(closed.Count==0)return null;
        string line=output.ToString(start,output.Length-start);
        bool valid=ValidEmphasis(line,closed,shift-start,prefix);
        if(!valid){
            var tags=new SortedDictionary<int,KeyValuePair<int,string>>();
            foreach(var wrap in closed){
                int width=wrap.EmphasisWidth;
                tags.Add(wrap.At-start+shift,new KeyValuePair<int,string>(width,width==2?"<strong>":"<em>"));
                tags.Add(wrap.End-start+shift-width,new KeyValuePair<int,string>(width,width==2?"</strong>":"</em>"));
            }
            output.Length=start;int at=0;
            foreach(var tag in tags){output.Append(line,at,tag.Key-at).Append(tag.Value.Value);at=tag.Key+tag.Value.Key;}
            output.Append(line,at,line.Length-at);
        }
        closed.Clear();
        return valid&&start==0?line:null;
    }
    static double NormalSize(Paragraph paragraph){FrameworkContentElement parent=paragraph;while(parent!=null&&!(parent is FlowDocument))parent=parent.Parent as FrameworkContentElement;return parent is FlowDocument?((FlowDocument)parent).FontSize:16;}
    struct ParagraphContext {
        internal readonly Paragraph Paragraph;
        internal readonly double Size;
        internal readonly SolidColorBrush Foreground;
        internal readonly FontFamily Family;
        internal readonly TableCell Header;
        int level;
        internal ParagraphContext(Paragraph p,int heading){
            Paragraph=p;Size=p.FontSize;Foreground=p.Foreground as SolidColorBrush;Family=p.FontFamily;
            Header=HeaderCell(p);level=heading;
        }
        internal bool IsHeading {
            get{
                if(level<0)level=Markdown.HeadingLevel(Paragraph,NormalSize(Paragraph));
                return level>0;
            }
        }
    }
    static void Collect(InlineCollection items,ref ParagraphContext context,Fragment parent,SolidColorBrush normal,WriteBuffer buffer,TextPointer from,TextPointer to){
        var result=buffer.Fragments;
        for(Inline item=items.FirstInline;item!=null;item=item.NextInline){
            if(from!=null&&(item.ContentEnd.CompareTo(from)<=0||item.ContentStart.CompareTo(to)>=0))continue;
            object tag=item.Tag;string tagged=tag as string;
            if(Object.Equals(tag,"marker"))continue;
            if(tagged!=null&&tagged.StartsWith("image:")){result.Add(new Fragment{Text=tagged.Substring(6),Kind=FragmentKind.Raw});continue;}
            var run=item as Run;
            if(run!=null){string text=run.Text;if(from!=null){int startIndex=0,endIndex=text.Length;if(from.CompareTo(run.ContentStart)>0)startIndex=Math.Max(0,Math.Min(text.Length,run.ContentStart.GetOffsetToPosition(from)));if(to.CompareTo(run.ContentEnd)<0)endIndex=Math.Max(0,Math.Min(text.Length,run.ContentStart.GetOffsetToPosition(to)));if(endIndex<=startIndex)continue;if(startIndex>0||endIndex<text.Length)text=text.Substring(startIndex,endIndex-startIndex);}if(text.Length==0)continue;
                result.Add(RunFragment(run,text,parent,normal,ref context,buffer));
            } else if(item is InlineUIContainer&&Object.Equals(tag,"html:kbd")){
                var border=((InlineUIContainer)item).Child as System.Windows.Controls.Border;
                var text=border==null?null:border.Child as System.Windows.Controls.TextBlock;
                if(text!=null)Collect(text.Inlines,ref context,new Fragment {Link=parent.Link},context.Foreground,buffer,null,null);
            } else if(item is LineBreak)result.Add(new Fragment{Text="",Kind=FragmentKind.Break});
            else if(item is Span){
                var h=item as Hyperlink;
                if(h!=null&&h.Resources.Contains("FootnoteId")){result.Add(new Fragment {Text="[^"+(string)h.Resources["FootnoteId"]+"]",Kind=FragmentKind.Raw});continue;}
                var child=parent;var brush=normal;
                if(h!=null){
                    child.Link=tagged;
                    if(tagged==null){var uri=h.NavigateUri;child.Link=uri==null?"":uri.ToString();}
                    brush=h.Foreground as SolidColorBrush;
                }
                ApplyInlineStyle(ref child,item,tagged);
                Collect(((Span)item).Inlines,ref context,child,brush,buffer,from,to);
            }
        }
    }
    static TableCell HeaderCell(Paragraph paragraph){
        var cell=paragraph.Parent as TableCell;
        if(cell==null)return null;
        var row=cell.Parent as TableRow;
        if(row==null)return null;
        var group=row.Parent as TableRowGroup;var table=group==null?null:group.Parent as Table;
        return table!=null&&table.RowGroups.Count>0&&table.RowGroups[0].Rows.Count>0&&Object.ReferenceEquals(table.RowGroups[0].Rows[0],row)?cell:null;
    }
    static bool TableHeaderBold(Run run,TableCell cell){
        if(cell==null)return false;
        for(TextElement element=run;element!=null&&!Object.ReferenceEquals(element,cell);element=element.Parent as TextElement)if(element.ReadLocalValue(TextElement.FontWeightProperty)!=DependencyProperty.UnsetValue)return false;
        return true;
    }
    static int DecorationFlags(Inline inline){
        var decorations=inline.TextDecorations;
        if(decorations==null||decorations.Count==0)return 0;
        int flags=0;
        foreach(TextDecoration d in decorations){
            var location=d.Location;
            if(location!=TextDecorationLocation.Underline||!(inline is Hyperlink))flags|=1<<(int)location;
        }
        return flags;
    }
    internal static bool Decorated(Inline inline,TextDecorationLocation location){
        for(TextElement e=inline;e!=null&&!(e is Paragraph);e=e.Parent as TextElement)
            if(e is Inline&&(DecorationFlags((Inline)e)&(1<<(int)location))!=0)return true;
        return false;
    }
    static bool Highlighted(SolidColorBrush brush){
        if(brush==null)return false;
        Color color=brush.Color;
        if(color.A==0||(color.R==225&&color.G==230&&color.B==238)||(color.R==73&&color.G==83&&color.B==99))return false;
        int max=Math.Max(color.R,Math.Max(color.G,color.B)),min=Math.Min(color.R,Math.Min(color.G,color.B));
        return max-min>16||max<240&&max>50;
    }
    static void ApplyInlineStyle(ref Fragment f,Inline inline,string tagged){
        if(!f.Highlight)f.Highlight=Highlighted(inline.Background as SolidColorBrush);
        int decorations=DecorationFlags(inline);
        f.Strike|=(decorations&(1<<(int)TextDecorationLocation.Strikethrough))!=0;
        f.Underline=f.Link==null&&(f.Underline||(decorations&(1<<(int)TextDecorationLocation.Underline))!=0);
        if(tagged!=null&&tagged.StartsWith("html:",StringComparison.Ordinal)){
            if(tagged=="html:sup")f.AddTag("sup");
            else if(tagged=="html:sub")f.AddTag("sub");
            else if(tagged=="html:kbd")f.AddTag("kbd");
            return;
        }
        var baseline=inline.BaselineAlignment;
        if(baseline==BaselineAlignment.Superscript)f.AddTag("sup");
        else if(baseline==BaselineAlignment.Subscript)f.AddTag("sub");
    }
    static Fragment RunFragment(Run run,string text,Fragment f,SolidColorBrush normal,ref ParagraphContext context,WriteBuffer buffer){
        f.Text=text;
        f.Bold=run.FontWeight.ToOpenTypeWeight()>=600&&!context.IsHeading&&!TableHeaderBold(run,context.Header);
        f.Italic=run.FontStyle==FontStyles.Italic;
        ApplyInlineStyle(ref f,run,null);
        var family=run.FontFamily;
        f.Code=!Object.ReferenceEquals(family,context.Family)&&Markdown.IsInlineCodeFont(family)&&!Markdown.IsInlineCodeFont(context.Family)&&!f.HasTag("kbd");
        var brush=run.Foreground as SolidColorBrush;
        if(brush!=null&&normal!=null&&!Object.ReferenceEquals(brush,normal)){
            var color=brush.Color;
            if(color!=normal.Color)f.Color=buffer.BrushColor(color);
        }
        double actual=run.FontSize;
        if(f.HasTag("sup"))actual/=.75;
        if(f.HasTag("sub"))actual/=.75;
        if(Math.Abs(actual-context.Size)>.01)f.Size=buffer.FontSize(actual);
        return f;
    }
    internal static string BacktickFence(string value,int longest){
        return MarkdownInlineSpans.BacktickFence(value,longest);
    }
    static bool PadCode(string value){return value.StartsWith("`")||value.EndsWith("`")||(value.StartsWith(" ")&&value.EndsWith(" ")&&value.Trim(' ').Length>0);}
    internal static string Code(string value){
        string fence=BacktickFence(value,0);
        return PadCode(value)?fence+" "+value+" "+fence:fence+value+fence;
    }
    internal static string ParagraphText(Paragraph paragraph){
        var run=paragraph.Inlines.FirstInline as Run;
        if(run!=null&&run.NextInline==null){
            string text=run.Text;
            if(text.IndexOf('\r')<0&&text.IndexOf('\n')<0)return text;
        }
        return new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text;
    }
    internal static bool OnlySpacesSinceNewline(StringBuilder output){for(int i=output.Length-1;i>=0;i--){char c=output[i];if(c=='\n')return true;if(c!=' '&&c!='\t')return false;}return true;}
    internal static bool InTableCell(Paragraph paragraph){for(FrameworkContentElement element=paragraph;element!=null;element=element.Parent as FrameworkContentElement)if(element is TableCell)return true;return false;}
    static void AppendEscaped(StringBuilder output,string s,int start,int end,bool lineStart,bool tildes,bool equals,bool escapeDollar){
        int copied=start;
        bool adjacent=output.Length>=2&&output[output.Length-1]==s[start]&&output[output.Length-2]==s[start];
        for(int i=start;i<end;i++){
            char c=s[i];
            string entity;
            switch(c){
                case '\\':entity="\\\\";break;
                case '&':entity="&amp;";break;
                case '<':entity="&lt;";break;
                case '>':entity="&gt;";break;
                case '*':entity="&#42;";break;
                case '_':entity="&#95;";break;
                case '[':entity="&#91;";break;
                case ']':entity="&#93;";break;
                case '`':entity="&#96;";break;
                case '~':if(!tildes&&(i!=start||!adjacent))continue;entity="&#126;";break;
                case '=':if(!equals&&(i!=start||!lineStart&&!adjacent))continue;entity="&#61;";break;
                case '$':if(!escapeDollar)continue;entity="&#36;";break;
                case ':':if((i!=start||!lineStart)&&!MarkdownPlainText.NeedsEmojiColonEscape(s,i))continue;entity="&#58;";break;
                case '#':if(!lineStart||i!=start)continue;entity="&#35;";break;
                case '-':if(!lineStart||i!=start)continue;entity="&#45;";break;
                case '+':if(!lineStart||i!=start)continue;entity="&#43;";break;
                case '|':if(!lineStart||i!=start)continue;entity="&#124;";break;
                default:continue;
            }
            if(i>copied)output.Append(s,copied,i-copied);
            output.Append(entity);copied=i+1;
        }
        if(end>copied)output.Append(s,copied,end-copied);
    }
}
}
