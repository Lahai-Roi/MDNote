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
    internal static bool TaskItem(ListItem item){var tag=item==null?null:item.Tag as string;return tag!=null&&tag.StartsWith("task:")&&TaskMarker(TaskParagraph(item.Blocks))!=null;}
    internal static Paragraph TaskParagraph(BlockCollection blocks){
        foreach(Block block in blocks){
            var paragraph=block as Paragraph;
            if(paragraph!=null)return paragraph;
            var section=block as Section;
            if(section!=null){var found=TaskParagraph(section.Blocks);if(found!=null)return found;}
        }
        return null;
    }
    internal static InlineUIContainer TaskMarker(Paragraph paragraph){
        if(paragraph==null)return null;
        foreach(Inline inline in paragraph.Inlines){var marker=inline as InlineUIContainer;if(marker!=null&&Object.Equals(marker.Tag,"marker")&&marker.Child is System.Windows.Controls.CheckBox)return marker;}
        return null;
    }
    internal static bool IsAutoTableGap(Block block){var p=block as Paragraph;return p!=null&&Object.Equals(p.Tag,"mdnote:auto-table-gap")&&new TextRange(p.ContentStart,p.ContentEnd).Text.Length==0;}
    internal static string Write(FlowDocument doc){return JoinBlocks(doc.Blocks,true);}
    internal static TextAlignment ColumnAlignment(Table table,int column){if(table==null||column<0||table.RowGroups.Count==0||table.RowGroups[0].Rows.Count==0)return TextAlignment.Left;var row=table.RowGroups[0].Rows[0];if(column>=row.Cells.Count)return TextAlignment.Left;var paragraph=row.Cells[column].Blocks.FirstBlock as Paragraph;return paragraph!=null?paragraph.TextAlignment:row.Cells[column].TextAlignment;}
    internal static bool ExplicitLeftAlignment(TableCell cell){var paragraph=cell==null?null:cell.Blocks.FirstBlock as Paragraph;return paragraph!=null&&paragraph.TextAlignment==TextAlignment.Left&&paragraph.ReadLocalValue(System.Windows.Documents.Block.TextAlignmentProperty)!=DependencyProperty.UnsetValue;}
    internal static bool TableSeparator(Block previous,string raw){if(!(previous is Table)||raw.Length==0)return false;int end=raw.IndexOf('\n');if(end<0)end=raw.Length;int pipe=raw.IndexOf('|');return pipe>=0&&pipe<end;}
    internal static char NextOrderedDelimiter(char previous){return previous=='.'?')':'.';}
    internal static char OrderedRunDelimiter(char delimiter,int expected,int actual,bool hasPrevious){return hasPrevious&&actual!=expected?NextOrderedDelimiter(delimiter):delimiter;}
    internal static string OrderedMarker(int number,char delimiter){return number.ToString(CultureInfo.InvariantCulture)+delimiter+" ";}
    static string AdjacentBlock(Block block,bool preserve,ref char previousDelimiter){
        var list=block as System.Windows.Documents.List;
        bool ordered=list!=null&&list.MarkerStyle==TextMarkerStyle.Decimal;
        char delimiter=ordered?NextOrderedDelimiter(previousDelimiter):'\0';
        string result=Block(block,preserve,ordered?delimiter:'.');
        previousDelimiter=ordered?delimiter:'\0';return result;
    }
    static string JoinBlocks(BlockCollection blocks,bool preserve){var parts=new List<string>();Block previous=null;char delimiter='\0';foreach(Block block in blocks){if(IsAutoTableGap(block))continue;string raw=AdjacentBlock(block,preserve,ref delimiter);if(raw==null)return null;if(TableSeparator(previous,raw))parts.Add("");parts.Add(raw);previous=block;}return String.Join("\n",parts);}
    internal static string Block(Block block,bool preserve){return Block(block,preserve,'.');}
    static string Block(Block block,bool preserve,char delimiter){
        var meta=block.Tag as BlockMeta;string kind=meta==null?"":meta.Kind;string result="";
        var p=block as Paragraph;
        if(p!=null&&kind.StartsWith("alert:"))return kind.Substring(6);
        if(p!=null){
            if(!kind.StartsWith("code:")&&!kind.StartsWith("list:")){
                FrameworkContentElement ancestor=p;while(ancestor!=null&&!(ancestor is FlowDocument))ancestor=ancestor.Parent as FrameworkContentElement;
                double normal=ancestor==null?16:((FlowDocument)ancestor).FontSize;
                if(kind.StartsWith("h:")||kind==""){int level=Markdown.HeadingLevel(p,normal);kind=level>0?"h:"+level:"";}
                if(p.BorderThickness.Left>0&&kind=="")kind="quote";else if(kind=="quote"&&p.BorderThickness.Left==0)kind="";
            }
            if(kind.StartsWith("code:")){string code=ParagraphText(p);int longest=2;foreach(System.Text.RegularExpressions.Match marker in System.Text.RegularExpressions.Regex.Matches(code,"`+"))longest=Math.Max(longest,marker.Length);string fence=new string('`',longest+1);result=fence+kind.Substring(5)+"\n"+code+"\n"+fence;}
            else {bool inCell=InTableCell(p);result=Inlines(p.Inlines,p,null,!inCell);if(!inCell&&(kind==""||kind=="blank"||kind.StartsWith("unlisted-indent:")))result=System.Text.RegularExpressions.Regex.Replace(result,@"(?m)^(\s*\d+)([.)])(?=\s|$)",m=>m.Groups[1].Value+(m.Groups[2].Value=="."?"&#46;":"&#41;"));if(kind.StartsWith("unlisted-indent:")){int indent;if(Int32.TryParse(kind.Substring(16),out indent))result=new string(' ',Math.Max(0,Math.Min(256,indent)))+result;}if(kind.StartsWith("h:")){int level=Int32.Parse(kind.Substring(2));result=new string('#',level)+" "+result;}else if(kind.StartsWith("footnote:"))result="[^"+kind.Substring(9)+"]: "+result.Replace("\n","\n    ");else if(kind=="quote")result="> "+result.Replace("\n", "\n> ");else if(kind.StartsWith("list:"))result=kind.Substring(5)+result;}
        } else if(block is Table){result=TableBlock((Table)block);if(result==null)return null;}
        else if(block is System.Windows.Documents.List){var list=(System.Windows.Documents.List)block;var lines=new List<string>();int index=list.StartIndex;bool number=list.MarkerStyle==TextMarkerStyle.Decimal;foreach(ListItem item in list.ListItems){bool first=true;bool task=TaskItem(item);string marker=number?OrderedMarker(index,delimiter):"- ";string continuation=new string(' ',marker.Length);char childDelimiter='\0';foreach(Block b in item.Blocks){string s=AdjacentBlock(b,preserve,ref childDelimiter);if(s==null)return null;string prefix=first?marker:continuation;if(task&&first)prefix+="["+((string)item.Tag).Substring(5)+"] ";lines.Add(prefix+s.Replace("\n","\n"+continuation));first=false;}index++;}result=String.Join("\n",lines);}
        else if(block is Section){result=JoinBlocks(((Section)block).Blocks,preserve);if(result==null)return null;if(kind=="quote")result="> "+result.Replace("\n","\n> ");}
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
    static string TableBlock(Table table){
        long rowCount=0;int gridColumns=0;
        foreach(TableRowGroup group in table.RowGroups){
            rowCount+=group.Rows.Count;
            foreach(TableRow row in group.Rows)gridColumns=Math.Max(gridColumns,RowColumns(row));
        }
        if(!PasteTableFits(rowCount,1))return null;
        var grids=new List<Dictionary<int,string>>();var carry=new Dictionary<int,int>();var headerCells=new List<TableCell>();int columns=0;
        foreach(TableRowGroup g in table.RowGroups)for(int rowIndex=0;rowIndex<g.Rows.Count;rowIndex++){
            TableRow row=g.Rows[rowIndex];
            var placed=new Dictionary<int,string>();int column=0,widthAfter=RowColumns(row);
            foreach(TableCell cell in row.Cells){
                widthAfter-=PasteColumns(cell.ColumnSpan);
                int held;while(carry.TryGetValue(column,out held)&&held>0){placed[column]="";if(held>1)carry[column]=held-1;else carry.Remove(column);column++;}
                int colspan=PasteColumnSpan(cell.ColumnSpan,column,widthAfter,gridColumns);
                for(int k=1;k<colspan;k++)if(carry.TryGetValue(column+k,out held)&&held>0){colspan=k;break;}
                if(!PasteTableFits(rowCount,column+colspan))return null;
                var content=new List<string>();AppendTableCellBlocks(cell.Blocks,content);
                string text=MarkdownTableCommands.SerializeTableCell(String.Join("\n",content),false);
                int rowspan=HtmlTableModel.ClampRowSpan(Math.Max(1,cell.RowSpan),rowIndex,g.Rows.Count,g.Rows.Count);
                for(int k=0;k<colspan;k++){placed[column+k]=k==0?text:"";if(rowspan>1)carry[column+k]=rowspan-1;}
                if(grids.Count==0)for(int k=0;k<colspan;k++)headerCells.Add(cell);
                column+=colspan;
            }
            while(carry.Count>0){int next=-1;foreach(int key in carry.Keys)if(key>=column&&(next<0||key<next))next=key;if(next<0)break;placed[next]="";int held=carry[next];if(held>1)carry[next]=held-1;else carry.Remove(next);column=next+1;}
            grids.Add(placed);if(column>columns)columns=column;
        }
        var rows=new List<string>();
        foreach(var placed in grids){var cells=new List<string>();for(int c=0;c<columns;c++){string text;cells.Add(placed.TryGetValue(c,out text)?text:"");}rows.Add("| "+String.Join(" | ",cells)+" |");}
        if(rows.Count>0){var d=new List<string>();for(int i=0;i<columns;i++){TableCell header=i<headerCells.Count?headerCells[i]:null;TextAlignment alignment=header==null?TextAlignment.Left:ColumnAlignment(header);bool explicitLeft=header!=null&&ExplicitLeftAlignment(header);d.Add(alignment==TextAlignment.Center?":---:":alignment==TextAlignment.Right?"---:":explicitLeft?":---":"---");}rows.Insert(1,"| "+String.Join(" | ",d)+" |");}
        return String.Join("\n",rows);
    }
    static void AppendTableCellBlocks(BlockCollection blocks,List<string> content){
        foreach(Block block in blocks){
            var paragraph=block as Paragraph;
            if(paragraph!=null){
                var meta=paragraph.Tag as BlockMeta;
                content.Add(meta!=null&&meta.Kind.StartsWith("code:")?TableCellCodeLines(ParagraphText(paragraph)):Inlines(paragraph.Inlines,paragraph,null,false));
                continue;
            }
            var section=block as Section;
            if(section!=null){AppendTableCellBlocks(section.Blocks,content);continue;}
            var list=block as System.Windows.Documents.List;
            if(list!=null){
                bool ordered=list.MarkerStyle==TextMarkerStyle.Decimal;int number=list.StartIndex;
                foreach(ListItem item in list.ListItems){
                    int start=content.Count;AppendTableCellBlocks(item.Blocks,content);
                    if(content.Count>start)content[start]=TableCellListMarker(ordered?(int?)number:null,TaskItem(item)?(bool?)Object.Equals(item.Tag,"task:x"):null)+content[start];
                    number++;
                }
                continue;
            }
            var table=block as Table;
            if(table!=null)foreach(TableRowGroup group in table.RowGroups)foreach(TableRow row in group.Rows)
                foreach(TableCell cell in row.Cells)AppendTableCellBlocks(cell.Blocks,content);
        }
    }
    internal static string TableCellListMarker(int? number,bool? check){return number.HasValue?OrderedMarker(number.Value,'.'):!check.HasValue?"• ":check.Value?"☑ ":"☐ ";}
    static TextAlignment ColumnAlignment(TableCell cell){if(cell==null)return TextAlignment.Left;var paragraph=cell.Blocks.FirstBlock as Paragraph;return paragraph!=null?paragraph.TextAlignment:cell.TextAlignment;}
    sealed class Fragment {internal string Text,Style,Link;}
    sealed class Wrap {internal string Kind,Value;internal int At,End;internal Wrap(string kind,string value){Kind=kind;Value=value;} internal int EmphasisWidth {get{return Kind=="bold"?2:Kind=="italic"?1:0;}}}
    internal sealed class InlineEmphasis {
        readonly StringBuilder output=new StringBuilder(),trail=new StringBuilder(),lead=new StringBuilder();
        readonly List<Wrap> open=new List<Wrap>(),wanted=new List<Wrap>(),closed=new List<Wrap>();
        internal bool HasContent {get{return output.Length>0;}}
        internal void Append(string text,string leading,string trailing,bool bold,bool italic){
            lead.Append(leading);
            if(text.Length==0){lead.Append(trailing);return;}
            wanted.Clear();AddEmphasis(wanted,bold,italic);
            Transition(output,open,wanted,trail,lead,closed);
            output.Append(text);trail.Append(trailing);
        }
        internal string Finish(string outerOpen,string outerClose,string innerOpen,string innerClose){
            if(!HasContent)return lead.ToString();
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
                    }
                    output.Insert(last,innerClose).Insert(first,innerOpen);shift+=innerOpen.Length;
                }
            }
            output.Insert(0,outerOpen).Append(outerClose);
            CheckEmphasis(output,0,closed,shift);
            return output.ToString();
        }
    }
    static string Inlines(InlineCollection items,Paragraph p,string link){return Inlines(items,p,link,true);}
    static string Inlines(InlineCollection items,Paragraph p,string link,bool lineMarkers){var fragments=new List<Fragment>();Collect(items,p,link,fragments);return Render(fragments,lineMarkers);}
    internal static string InlineRange(Paragraph paragraph,TextPointer from,TextPointer to){var fragments=new List<Fragment>();Collect(paragraph.Inlines,paragraph,null,fragments,from,to);return Render(fragments).TrimEnd('\r','\n');}
    static string Render(List<Fragment> fragments){return Render(fragments,true);}
    static string Render(List<Fragment> fragments,bool lineMarkers){
        var merged=MergeFragments(fragments);var output=new StringBuilder();var open=new List<Wrap>();var closed=new List<Wrap>();var trail=new StringBuilder();var lead=new StringBuilder();int lineStart=0;bool dollar=LineHasDollarPair(merged,0,0);
        for(int i=0;i<merged.Count;i++){
            var f=merged[i];
            if(f.Style=="break"||f.Style=="raw"){
                FlushPending(output,open,trail,lead,closed);
                if(f.Style=="break"){CheckEmphasis(output,lineStart,closed);output.Append('\n');lineStart=output.Length;dollar=LineHasDollarPair(merged,i+1,0);}
                else output.Append(f.Text);
                continue;
            }
            string[] style=f.Style.Split('|');string normalized=f.Text.Replace("\r\n","\n").Replace('\r','\n');int start=0;
            while(true){int newline=normalized.IndexOf('\n',start);string piece=newline<0?normalized.Substring(start):normalized.Substring(start,newline-start);EmitPiece(piece,style,f.Link,output,open,trail,lead,closed,lineMarkers,dollar);if(newline<0)break;FlushPending(output,open,trail,lead,closed);CheckEmphasis(output,lineStart,closed);output.Append('\n');lineStart=output.Length;start=newline+1;dollar=LineHasDollarPair(merged,i,start);}
        }
        FlushPending(output,open,trail,lead,closed);CheckEmphasis(output,lineStart,closed);return output.ToString();
    }
    static List<Fragment> MergeFragments(List<Fragment> fragments){
        var result=new List<Fragment>();
        for(int i=0;i<fragments.Count;i++){
            var f=fragments[i];bool joined=false;var text=new StringBuilder(f.Text);
            if(f.Style!="break"&&f.Style!="raw")while(i+1<fragments.Count&&f.Style==fragments[i+1].Style&&String.Equals(f.Link,fragments[i+1].Link,StringComparison.Ordinal)){text.Append(fragments[++i].Text);joined=true;}
            result.Add(joined?new Fragment{Text=text.ToString(),Style=f.Style,Link=f.Link}:f);
        }
        for(int i=0;i+1<result.Count;i++){var first=result[i];var next=result[i+1];if(first.Style=="break"||first.Style=="raw"||next.Style=="break"||next.Style=="raw")continue;if(first.Text.EndsWith("\r",StringComparison.Ordinal)&&next.Text.StartsWith("\n",StringComparison.Ordinal))first.Text=first.Text.Substring(0,first.Text.Length-1);}
        return result;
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
        return "<code>"+text.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;").Replace("\\","&#92;").Replace("|","&#124;")+"</code>";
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
            if(f.Style=="break")return count>=2;
            if(f.Style=="raw")continue;
            if(start<f.Text.Length&&f.Link!=null&&!String.Equals(f.Link,prevLink,StringComparison.Ordinal)){
                string dest=MarkdownCommands.SerializeLinkDestination(f.Link,false);
                for(int k=0;k<dest.Length;k++)if(dest[k]=='$')count++;
            }
            prevLink=f.Link;
            for(int k=start;k<f.Text.Length;k++){
                char c=f.Text[k];
                if(c=='\n'||c=='\r')return count>=2;
                if(c=='$')count++;
            }
        }
        return count>=2;
    }
    static void EmitPiece(string piece,string[] style,string link,StringBuilder output,List<Wrap> open,StringBuilder trail,StringBuilder lead,List<Wrap> closed,bool lineMarkers,bool escapeDollar){
        if(piece.Length==0)return;
        var wrappers=Wrappers(style,link);
        if(style[3]=="1"){Transition(output,open,wrappers,trail,lead,closed);output.Append(InlineCode(piece,!lineMarkers));return;}
        if(String.IsNullOrWhiteSpace(piece)){EmitWhitespace(piece,wrappers,output,open,trail,closed);return;}
        int at=0;bool staged=false;
        while(at<piece.Length){char c=piece[at];if(Char.IsWhiteSpace(c)){(staged?trail:lead).Append(c);at++;continue;}int end=at+1;while(end<piece.Length&&!Char.IsWhiteSpace(piece[end]))end++;Transition(output,open,wrappers,trail,lead,closed);string text=Escape(piece.Substring(at,end-at),lineMarkers&&OnlySpacesSinceNewline(output),escapeDollar);if(text.Length>0&&text[0]=='='&&open.Count>0&&open[open.Count-1].Kind=="highlight"&&output.Length>=2&&output[output.Length-2]=='='&&output[output.Length-1]=='=')text="&#61;"+text.Substring(1);output.Append(text);staged=true;at=end;}
    }
    static void EmitWhitespace(string piece,List<Wrap> wrappers,StringBuilder output,List<Wrap> open,StringBuilder trail,List<Wrap> closed){
        int keep=CommonPrefix(open,wrappers),outer=OuterCount(open);
        while(keep>0&&open[keep-1].EmphasisWidth>0)keep--;
        CloseFrom(output,open,Math.Max(keep,outer),closed);
        if(keep<outer){Release(output,trail);CloseFrom(output,open,keep,closed);}
        trail.Append(piece);
    }
    static List<Wrap> Wrappers(string[] style,string link){
        var list=new List<Wrap>();
        if(link!=null)list.Add(new Wrap("link",link));
        string css="";if(style[4]!="")css+="color:"+style[4]+";";if(style[5]!="")css+="font-size:"+style[5]+"px;";
        if(css!="")list.Add(new Wrap("span",css.TrimEnd(';')));
        if(style.Length>8&&style[8]=="1")list.Add(new Wrap("html","ins"));
        if(style.Length>7)foreach(string tag in style[7].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))list.Add(new Wrap("html",tag));
        if(style.Length>6&&style[6]=="1"&&!MainWindow.PasteHighlightSuppressed)list.Add(new Wrap("highlight",""));
        bool bold=style[0]=="1"&&!MainWindow.PasteBoldSuppressed;
        bool italic=style[1]=="1"&&!MainWindow.PasteItalicSuppressed;
        bool strike=style[2]=="1"&&!MainWindow.PasteStrikeSuppressed;
        if(strike)list.Add(new Wrap("strike",""));
        AddEmphasis(list,bold,italic);
        return list;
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
    static void CloseFrom(StringBuilder output,List<Wrap> open,int keep,List<Wrap> closed){for(int i=open.Count-1;i>=keep;i--){var wrap=open[i];if(wrap.Kind=="highlight"&&output.Length>0&&output[output.Length-1]=='=')output.Remove(output.Length-1,1).Append("&#61;");output.Append(CloseMarker(wrap));if(wrap.EmphasisWidth>0){wrap.End=output.Length;closed.Add(wrap);}open.RemoveAt(i);}}
    static void OpenFrom(StringBuilder output,List<Wrap> open,List<Wrap> wrappers,int from,int to){for(int i=from;i<to;i++){if(wrappers[i].Kind=="link")EscapeImageBang(output);var wrap=new Wrap(wrappers[i].Kind,wrappers[i].Value){At=output.Length};output.Append(OpenMarker(wrap));open.Add(wrap);}}
    static void Release(StringBuilder output,StringBuilder buffer){if(buffer.Length>0){output.Append(buffer);buffer.Length=0;}}
    static void FlushPending(StringBuilder output,List<Wrap> open,StringBuilder trail,StringBuilder lead,List<Wrap> closed){CloseFrom(output,open,OuterCount(open),closed);Release(output,trail);CloseFrom(output,open,0,closed);Release(output,lead);}
    static bool LongStarRun(string line,int at){
        int left=at,right=at+1;
        while(left>0&&at-left<3&&line[left-1]=='*')left--;
        while(right<line.Length&&right-left<4&&line[right]=='*')right++;
        return right-left>=4;
    }
    static void CheckEmphasis(StringBuilder output,int start,List<Wrap> closed,int shift=0){
        if(closed.Count==0)return;
        string line=output.ToString(start,output.Length-start);
        var parsed=new Dictionary<int,MarkdownLivePreview.InlineToken>();
        foreach(var token in MarkdownLivePreview.InlineTokens(line))
            if(token.Kind==MarkdownLivePreview.InlineTokenKind.Emphasis||token.Kind==MarkdownLivePreview.InlineTokenKind.Strong)parsed[token.Start]=token;
        bool valid=true;
        foreach(var wrap in closed){
            int at=wrap.At-start+shift,end=wrap.End-start+shift,width=wrap.EmphasisWidth;
            MarkdownLivePreview.InlineToken token;
            if(!parsed.TryGetValue(at,out token)||token.End!=end||token.BodyStart!=at+width||token.BodyEnd!=end-width||LongStarRun(line,at)||LongStarRun(line,end-1)){valid=false;break;}
        }
        if(!valid){
            var tags=new SortedDictionary<int,KeyValuePair<int,string>>();
            foreach(var wrap in closed){
                int width=wrap.EmphasisWidth;string name=width==2?"strong":"em";
                tags.Add(wrap.At-start+shift,new KeyValuePair<int,string>(width,"<"+name+">"));
                tags.Add(wrap.End-start+shift-width,new KeyValuePair<int,string>(width,"</"+name+">"));
            }
            output.Length=start;int at=0;
            foreach(var tag in tags){output.Append(line,at,tag.Key-at).Append(tag.Value.Value);at=tag.Key+tag.Value.Key;}
            output.Append(line,at,line.Length-at);
        }
        closed.Clear();
    }
    static string OpenMarker(Wrap wrap){switch(wrap.Kind){case "link":return "[";case "span":return "<span style=\""+wrap.Value+"\">";case "strike":return "~~";case "highlight":return "==";case "html":return "<"+wrap.Value+">";case "bold":return "**";default:return wrap.Value;}}
    static string CloseMarker(Wrap wrap){switch(wrap.Kind){case "link":return "]("+MarkdownCommands.SerializeLinkDestination(wrap.Value,false)+")";case "span":return "</span>";case "strike":return "~~";case "highlight":return "==";case "html":return "</"+wrap.Value+">";case "bold":return "**";default:return wrap.Value;}}
    static double NormalSize(Paragraph paragraph){FrameworkContentElement parent=paragraph;while(parent!=null&&!(parent is FlowDocument))parent=parent.Parent as FrameworkContentElement;return parent is FlowDocument?((FlowDocument)parent).FontSize:16;}
    static void Collect(InlineCollection items,Paragraph paragraph,string link,List<Fragment> result){Collect(items,paragraph,link,result,null,null);}
    static void Collect(InlineCollection items,Paragraph paragraph,string link,List<Fragment> result,TextPointer from,TextPointer to){
        foreach(Inline item in items){
            if(from!=null&&(item.ContentEnd.CompareTo(from)<=0||item.ContentStart.CompareTo(to)>=0))continue;
            if(Object.Equals(item.Tag,"marker"))continue;
            if(item.Tag is string&&((string)item.Tag).StartsWith("image:")){result.Add(new Fragment{Text=((string)item.Tag).Substring(6),Style="raw"});continue;}
            var run=item as Run;
            if(run!=null){string text=run.Text;if(from!=null){int startIndex=0,endIndex=text.Length;if(from.CompareTo(run.ContentStart)>0)startIndex=Math.Max(0,Math.Min(text.Length,run.ContentStart.GetOffsetToPosition(from)));if(to.CompareTo(run.ContentEnd)<0)endIndex=Math.Max(0,Math.Min(text.Length,run.ContentStart.GetOffsetToPosition(to)));if(endIndex<=startIndex)continue;if(startIndex>0||endIndex<text.Length)text=text.Substring(startIndex,endIndex-startIndex);}if(text.Length==0)continue;
                string tags=HtmlWrappers(run);
                bool bold=run.FontWeight.ToOpenTypeWeight()>=600&&Markdown.HeadingLevel(paragraph,NormalSize(paragraph))==0&&!TableHeaderBold(run,paragraph);
                bool italic=run.FontStyle==FontStyles.Italic;
                bool strike=Decorated(run,TextDecorationLocation.Strikethrough);
                bool underline=link==null&&Decorated(run,TextDecorationLocation.Underline);
                bool code=Markdown.IsInlineCodeFont(run.FontFamily)&&!Markdown.IsInlineCodeFont(paragraph.FontFamily)&&tags.IndexOf("kbd",StringComparison.Ordinal)<0;
                string color="";var brush=run.Foreground as SolidColorBrush;var normal=paragraph.Foreground as SolidColorBrush;
                var ancestor=run.Parent as TextElement;while(ancestor!=null&&!(ancestor is Paragraph)){if(ancestor is Hyperlink){normal=ancestor.Foreground as SolidColorBrush;break;}ancestor=ancestor.Parent as TextElement;}
                if(brush!=null&&normal!=null&&brush.Color!=normal.Color)color="#"+brush.Color.R.ToString("X2")+brush.Color.G.ToString("X2")+brush.Color.B.ToString("X2");
                bool highlight=Highlighted(run);double actual=run.FontSize;
                foreach(string tag in tags.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries))if(tag=="sup"||tag=="sub")actual/=.75;
                string size=Math.Abs(actual-paragraph.FontSize)>.01?actual.ToString("0.##",CultureInfo.InvariantCulture):"";
                result.Add(new Fragment{Text=text,Link=link,Style=(bold?"1":"0")+"|"+(italic?"1":"0")+"|"+(strike?"1":"0")+"|"+(code?"1":"0")+"|"+color+"|"+size+"|"+(highlight?"1":"0")+"|"+tags+"|"+(underline?"1":"0")});
            } else if(item is InlineUIContainer&&Object.Equals(item.Tag,"html:kbd")){
                var border=((InlineUIContainer)item).Child as System.Windows.Controls.Border;
                var text=border==null?null:border.Child as System.Windows.Controls.TextBlock;
                if(text!=null)Collect(text.Inlines,paragraph,link,result,null,null);
            } else if(item is LineBreak)result.Add(new Fragment{Text="",Style="break",Link=null});
            else if(item is Span){var h=item as Hyperlink;if(h!=null&&h.Resources.Contains("FootnoteId")){result.Add(new Fragment {Text="[^"+(string)h.Resources["FootnoteId"]+"]",Style="raw"});continue;}Collect(((Span)item).Inlines,paragraph,h==null?link:(h.Tag as string??(h.NavigateUri==null?"":h.NavigateUri.ToString())),result,from,to);}
        }
    }
    static bool TableHeaderBold(Run run,Paragraph paragraph){
        var cell=paragraph.Parent as TableCell;
        if(cell==null)return false;
        var row=cell.Parent as TableRow;
        if(row==null)return false;
        var group=row.Parent as TableRowGroup;var table=group==null?null:group.Parent as Table;
        if(table==null||table.RowGroups.Count==0||table.RowGroups[0].Rows.Count==0||!Object.ReferenceEquals(table.RowGroups[0].Rows[0],row))return false;
        for(TextElement element=run;element!=null&&!Object.ReferenceEquals(element,cell);element=element.Parent as TextElement)if(element.ReadLocalValue(TextElement.FontWeightProperty)!=DependencyProperty.UnsetValue)return false;
        return true;
    }
    internal static bool Decorated(Inline inline,TextDecorationLocation location){for(TextElement e=inline;e!=null&&!(e is Paragraph);e=e.Parent as TextElement){if(location==TextDecorationLocation.Underline&&e is Hyperlink)continue;var i=e as Inline;if(i!=null&&i.TextDecorations!=null)foreach(TextDecoration d in i.TextDecorations)if(d.Location==location)return true;}return false;}
    static bool Highlighted(Run run){
        for(TextElement element=run;element!=null&&!(element is Paragraph);element=element.Parent as TextElement){
            var brush=element.Background as SolidColorBrush;
            if(brush==null||brush.Color.A==0)continue;
            Color color=brush.Color;
            if((color.R==225&&color.G==230&&color.B==238)||(color.R==73&&color.G==83&&color.B==99))continue;
            int max=Math.Max(color.R,Math.Max(color.G,color.B)),min=Math.Min(color.R,Math.Min(color.G,color.B));
            if(max-min<=16&&(max>=240||max<=50))continue;
            return true;
        }
        return false;
    }
    static string HtmlWrappers(Run run){
        var tags=new List<string>();
        for(TextElement element=run;element!=null&&!(element is Paragraph);element=element.Parent as TextElement){
            var span=element as Span;
            string tagged=span==null?null:span.Tag as string;
            if(tagged!=null&&tagged.StartsWith("html:",StringComparison.Ordinal)){
                string name=tagged.Substring(5);
                if((name=="sup"||name=="sub"||name=="kbd")&&!tags.Contains(name))tags.Insert(0,name);
                continue;
            }
            var inline=element as Inline;
            if(inline==null||inline.BaselineAlignment==BaselineAlignment.Baseline)continue;
            string baseline=inline.BaselineAlignment==BaselineAlignment.Superscript?"sup":inline.BaselineAlignment==BaselineAlignment.Subscript?"sub":null;
            if(baseline!=null&&!tags.Contains(baseline))tags.Insert(0,baseline);
        }
        return String.Join(",",tags);
    }
    internal static string Code(string value){int longest=0;foreach(System.Text.RegularExpressions.Match run in System.Text.RegularExpressions.Regex.Matches(value,"`+"))longest=Math.Max(longest,run.Length);string fence=new string('`',longest+1);bool pad=value.StartsWith("`")||value.EndsWith("`")||(value.StartsWith(" ")&&value.EndsWith(" ")&&value.Trim(' ').Length>0);return fence+(pad?" ":"")+value+(pad?" ":"")+fence;}
    internal static string ParagraphText(Paragraph paragraph){return new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text;}
    internal static bool OnlySpacesSinceNewline(StringBuilder output){for(int i=output.Length-1;i>=0;i--){char c=output[i];if(c=='\n')return true;if(c!=' '&&c!='\t')return false;}return true;}
    internal static bool InTableCell(Paragraph paragraph){for(FrameworkContentElement element=paragraph;element!=null;element=element.Parent as FrameworkContentElement)if(element is TableCell)return true;return false;}
    static string Escape(string s,bool lineStart,bool escapeDollar){
        bool tildes=s.Contains("~~"),equals=s.Contains("==");
        var escaped=new StringBuilder(s.Length+8);
        for(int i=0;i<s.Length;i++){
            char c=s[i];
            switch(c){
                case '\\':escaped.Append("\\\\");break;
                case '&':escaped.Append("&amp;");break;
                case '<':escaped.Append("&lt;");break;
                case '>':escaped.Append("&gt;");break;
                case '*':escaped.Append("&#42;");break;
                case '_':escaped.Append("&#95;");break;
                case '[':escaped.Append("&#91;");break;
                case ']':escaped.Append("&#93;");break;
                case '`':escaped.Append("&#96;");break;
                case '~':escaped.Append(tildes?"&#126;":"~");break;
                case '=':escaped.Append(equals?"&#61;":"=");break;
                case '$':escaped.Append(escapeDollar?"&#36;":"$");break;
                case ':':escaped.Append(MarkdownPlainText.NeedsEmojiColonEscape(s,i)?"&#58;":":");break;
                default:escaped.Append(c);break;
            }
        }
        s=escaped.ToString();
        if(lineStart&&s.Length>0){
            string marker=s[0]=='#'?"&#35;":s[0]=='-'?"&#45;":s[0]=='+'?"&#43;":s[0]=='='?"&#61;":s[0]=='|'?"&#124;":s[0]==':'?"&#58;":null;
            if(marker!=null)s=marker+s.Substring(1);
        }
        return s.Replace("\r\n","<br>").Replace("\n","<br>");}
}
}
