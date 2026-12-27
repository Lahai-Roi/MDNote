using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class MarkdownPlainText {
    const int MaxInlineDepth=12;
    const string ImageLabel="[이미지: ";
    static readonly Func<string,string> InlineNormalizer=NormalizeInlineText;

    internal enum SelectionSegmentKind { Markdown, InlineMarkdown, CodeBlock, LiteralBlock }
    internal sealed class SelectionSourceSlice {
        internal TextDocument Document;
        internal string Line;
        internal int Start, Length, SegmentStart;
        internal int[] OffsetMap;
        internal bool Table;
    }
    internal sealed class SelectionSegment {
        internal SelectionSegmentKind Kind;
        internal string Text;
        internal string Language;
        internal int SourceLine;
        internal bool PureInlineCode;
        internal bool PreserveLineEnd;
        internal bool OmittedHiddenCells;
        internal List<SelectionSourceSlice> SourceSlices;
    }

    internal static string Convert(string markdown,string imageLabel=null){
        string text=markdown??"";
        SourceForm form=DocumentForm(text,text.Length,true);
        StringBuilder scratch=null;
        if(form==SourceForm.Blocks){
            string streamed=StreamBlocks(text,imageLabel,out scratch);
            if(streamed!=null)return streamed;
        }
        return PlainSource(text,form,imageLabel,true,null,0,null,scratch);
    }
    internal static string ConvertInline(string markdown,string imageLabel=null){
        return ConvertInline(markdown,imageLabel,null);
    }
    internal static string ConvertInline(string markdown,string imageLabel,ReferenceTable references,bool stripLineEnd=true){
        return ConvertInlineWithNormalizer(markdown,imageLabel,references,InlineNormalizer,stripLineEnd);
    }
    internal static string ConvertInlineWithoutEmoji(string markdown,ReferenceTable references){
        return ConvertInlineWithNormalizer(markdown,null,references,delegate(string value){return RestoreEscapes(DecodeEntities(value));},true);
    }
    static string ConvertInlineWithNormalizer(string markdown,string imageLabel,ReferenceTable references,Func<string,string> normalize,bool stripLineEnd=true){
        if(String.IsNullOrEmpty(markdown))return "";
        string normalized=Canonical(markdown);
        if(!HasInlineSyntax(normalized,references))return Canonical(normalize(normalized));
        var result=new StringBuilder(normalized.Length+16);
        AppendPreparedInline(result,normalized,references,imageLabel??ImageLabel,normalize,stripLineEnd);
        return Canonical(result.ToString());
    }
    internal static MarkdownClipboard.PayloadKind SelectionPayloadKind(List<SelectionSegment> segments,bool plainText,string markdown){
        if(plainText)return MarkdownClipboard.PayloadKind.Literal;
        if(segments==null||segments.Count==0)return MarkdownClipboard.PayloadKind.BlockMarkdown;
        if(segments.Count==1&&segments[0].PureInlineCode)return MarkdownClipboard.PayloadKind.Literal;
        if(segments.Count==1&&segments[0].Kind==SelectionSegmentKind.InlineMarkdown)return MarkdownClipboard.PayloadKind.InlineMarkdown;
        bool allLiteral=true;
        var literalText=new StringBuilder();
        for(int i=0;i<segments.Count;i++){
            SelectionSegment seg=segments[i];
            if(seg.Kind!=SelectionSegmentKind.CodeBlock&&seg.Kind!=SelectionSegmentKind.LiteralBlock){allLiteral=false;break;}
            if(i>0)literalText.Append('\n');
            literalText.Append(seg.Text);
        }
        if(allLiteral&&markdown!=null&&String.Equals(literalText.ToString(),markdown,StringComparison.Ordinal))
            return MarkdownClipboard.PayloadKind.Literal;
        return MarkdownClipboard.PayloadKind.BlockMarkdown;
    }
    enum SourceForm { Bare, Paragraphs, Headings, Blocks }
    static SourceForm LineForm(string value,int start,int end,bool allowHeadings=false){
        if(start==end)return SourceForm.Bare;
        int p=start;
        while(p<end&&value[p]==' ')p++;
        if(p==end||p-start>=4)return SourceForm.Blocks;
        bool heading=allowHeadings&&p==start&&value[p]=='#';
        switch(value[p]){
            case '#':if(!heading)return SourceForm.Blocks;break;
            case '\t':case '>':case '-':case '+':case '*':case '_':case '=':case '`':
            case '~':case '[':case ':':return SourceForm.Blocks;
        }
        int digits=p;
        while(digits<end&&value[digits]>='0'&&value[digits]<='9')digits++;
        if(digits>p&&digits<end&&(value[digits]=='.'||value[digits]==')'))return SourceForm.Blocks;
        SourceForm form=SourceForm.Bare;
        for(int i=digits;i<end;i++){
            switch(value[i]){
                case '<':case '|':case '$':return SourceForm.Blocks;
                case '&':case '#':case '>':case '*':case '_':case '~':case '[':case ']':case '`':
                case '-':case '+':case '=':case '\\':case ':':case '^':case EscapeLead:form=SourceForm.Paragraphs;break;
            }
        }
        return heading?SourceForm.Headings:form;
    }
    internal static bool BareLine(string value,int start,int end){return LineForm(value,start,end)==SourceForm.Bare;}
    internal static bool IsProse(string value){return DocumentForm(value,value.Length,true)!=SourceForm.Blocks;}
    static SourceForm DocumentForm(string value,int length,bool allowHeadings=false){
        SourceForm form=SourceForm.Bare;
        for(int start=0;start<length;){
            if(form!=SourceForm.Bare){
                while(start<length){
                    char first=value[start];
                    if(first=='\r'||first=='\n'){start++;continue;}
                    if(first=='#'&&allowHeadings)form=SourceForm.Headings;
                    else if(!Char.IsLetter(first))break;
                    for(start++;start<length;start++){
                        char c=value[start];
                        if(c=='\r'||c=='\n')break;
                        if(c=='<'||c=='|'||c=='$')return SourceForm.Blocks;
                    }
                }
                if(start==length)break;
            }
            int next,end=ModeLines.End(value,start,out next,length);
            SourceForm line=LineForm(value,start,end,allowHeadings);
            if(line==SourceForm.Blocks)return line;
            if(line==SourceForm.Headings||line==SourceForm.Paragraphs&&form==SourceForm.Bare)form=line;
            start=next;
        }
        return form;
    }
    internal static string[] ExportLines(string text,int length){
        int unused,count=ModeLines.Locate(text,length,out unused);
        if(count==1)return new[]{text.Substring(0,length)};
        var lines=new string[count];
        var previous=new int[Math.Min(count,MarkdownLivePreview.ParseLimit)];
        int start=0;
        for(int i=0;i<count;i++){
            int next,end=ModeLines.End(text,start,out next,length),size=end-start;
            if(size==0)lines[i]="";
            else{
                int slot=(size^(text[start]<<8)^text[end-1])%previous.Length;
                string last=lines[previous[slot]];
                lines[i]=last!=null&&last.Length==size&&String.CompareOrdinal(text,start,last,0,size)==0
                    ?last:text.Substring(start,size);
                previous[slot]=i;
            }
            start=next;
        }
        return lines;
    }
    internal struct ModeSource {
        internal readonly string Text;
        readonly SourceForm form;
        string[] lines;
        internal bool Bare {get{return form==SourceForm.Bare;}}
        internal ModeSource(string value,string[] prepared=null){
            Text=value??"";
            form=DocumentForm(Text,Text.Length);
            lines=prepared;
        }
        internal string Plain(string imageLabel,bool detectFrontMatter=true,ReferenceTable references=null,int lineOffset=0){
            StringBuilder scratch=null;
            if(form==SourceForm.Blocks&&lines==null){
                if(detectFrontMatter&&references==null&&lineOffset==0){
                    string streamed=StreamBlocks(Text,imageLabel,out scratch);
                    if(streamed!=null)return streamed;
                }
                lines=ModeLines.Split(Text,Text.Length);
            }
            return PlainSource(Text,form,imageLabel,detectFrontMatter,references,lineOffset,lines,scratch);
        }
        internal string Marked(int mark,char sentinel,string imageLabel){
            if(form!=SourceForm.Blocks)
                return Canonical(RenderSource(Text,Text.Length,form,imageLabel,true,null,0,null,mark,sentinel).ToString());
            StringBuilder scratch=null;
            if(lines==null){
                string streamed=StreamBlocks(Text,imageLabel,out scratch,mark,sentinel);
                if(streamed!=null)return streamed;
                lines=ModeLines.Split(Text,Text.Length);
            }
            int start,index=ModeLines.Locate(Text,mark,out start)-1;
            string original=lines[index];
            lines[index]=original.Insert(mark-start,sentinel.ToString());
            try{return PlainSource(Text,form,imageLabel,true,null,0,lines,scratch);}
            finally{lines[index]=original;}
        }
    }
    static string PlainSource(string text,SourceForm form,string imageLabel,bool detectFrontMatter,ReferenceTable references,int lineOffset,string[] lines,StringBuilder scratch){
        if(form==SourceForm.Bare)return Canonical(text);
        if(form==SourceForm.Paragraphs&&text.IndexOf('\r')<0&&text.IndexOf('\n')<0)
            return ConvertInline(text,imageLabel,references);
        return Canonical(RenderSource(text,text.Length,form,imageLabel,detectFrontMatter,references,lineOffset,lines,scratch:scratch).ToString());
    }
    internal static int ConvertedPrefixLength(string markdown,int length,string imageLabel){
        SourceForm form=DocumentForm(markdown,length);
        if(form==SourceForm.Bare)return ModeLines.CanonicalLength(markdown,length);
        var result=RenderSource(markdown,length,form,imageLabel,true,null,0,null);
        int count=result.Length;
        for(int i=1;i<result.Length;i++)if(result[i]=='\n'&&result[i-1]=='\r')count--;
        return count;
    }
    static StringBuilder RenderSource(string markdown,int length,SourceForm form,string imageLabel,bool detectFrontMatter,ReferenceTable references,int lineOffset,string[] prepared,int mark=-1,char sentinel='\0',StringBuilder scratch=null){
        var result=scratch??new StringBuilder(length+16);
        if(scratch!=null)result.Length=0;
        if(form!=SourceForm.Blocks){
            RenderParagraphs(markdown,length,result,imageLabel??ImageLabel,references,mark,sentinel,form==SourceForm.Headings);
            return result;
        }
        List<string> headings=null;
        string[] lines=prepared;
        if(lines==null&&references==null&&detectFrontMatter&&length==markdown.Length&&
           markdown.IndexOf("[TOC]",StringComparison.OrdinalIgnoreCase)>=0&&markdown.IndexOf('\u2028')<0&&markdown.IndexOf('\u2029')<0){
            int unused;
            lines=new string[ModeLines.Locate(markdown,length,out unused)];
            references=new ReferenceTable();
            headings=ScanOutputLines(markdown,lines,references);
            if(headings==null){lines=null;references=null;}
        }
        if(lines==null)lines=ExportLines(markdown,length);
        int frontMatter=detectFrontMatter?MarkdownLivePreview.FrontMatterEnd(lines):0;
        if(references==null&&markdown.IndexOf('[',0,length)>=0){
            references=new ReferenceTable();
            if(HasDefinitions(lines,frontMatter))references.Scan(lines,frontMatter);
        }
        var runs=PlainRuns(result,references,imageLabel??ImageLabel,lines.Length>1);
        Render(lines,references,result,runs,frontMatter,0,lineOffset,headings);
        if(result.Length>0)result.Length--;
        return result;
    }
    static List<string> ScanOutputLines(string text,string[] lines,ReferenceTable references){
        var headings=new List<string>();
        bool complete=true;
        MarkdownLivePreview.WalkHeadings(new StringTextSource(text),System.Threading.CancellationToken.None,
            delegate(int offset,int level,string raw){headings.Add(raw);},
            delegate(MarkdownLivePreview.StreamBlockLine entry){
                if(entry.Text.Length!=entry.Length){complete=false;return;}
                lines[entry.LineNumber-1]=entry.Text;
                references.CollectDefinition(entry.Text,entry.Block,entry.LineNumber-1);
            });
        return complete?headings:null;
    }
    internal static bool HasDefinitions(string[] lines,int frontMatter){
        for(int i=frontMatter;i<lines.Length;i++){
            string line=lines[i];
            if(line.Length<4)continue;
            int at=DefinitionStart(line);
            if(at<line.Length&&line[at]=='['&&line.IndexOf("]:",at,StringComparison.Ordinal)>=0)return true;
        }
        return false;
    }
    static InlineRuns PlainRuns(StringBuilder result,ReferenceTable references,string imageLabel,bool reuse){
        var runs=new InlineRuns(result,delegate(string s,bool strip){AppendInline(result,s,references,imageLabel,InlineNormalizer,strip);},
            reuse&&(references==null||references.GetType()==typeof(ReferenceTable)));
        if(references==null||references.GetType()==typeof(ReferenceTable)&&references.Links.Count==0&&references.Notes.Count==0)
            runs.PlainImageLabel=imageLabel;
        return runs;
    }
    static void HeadingSlice(string text,ref int start,ref int end){
        if(end-start>MarkdownLivePreview.ParseLimit)return;
        int p=start;
        while(p<end&&p-start<7&&text[p]=='#')p++;
        if(p-start>6||p<end&&!Space(text[p]))return;
        while(p<end&&Space(text[p]))p++;
        start=p;
        while(end>start&&Space(text[end-1]))end--;
        int hashes=end;
        while(hashes>start&&text[hashes-1]=='#')hashes--;
        if(hashes!=end&&(hashes==start||Space(text[hashes-1]))){
            end=hashes;
            while(end>start&&Space(text[end-1]))end--;
        }
    }
    struct RangeItem {
        internal int Indent,Content,Number;
        internal char Delimiter;
        internal bool Task;
    }
    struct FlatState {
        internal char Fence;
        internal int FenceLength,Columns,Depth;
        internal bool CodeLine,Quoted,Gap,SkipDelimiter;
        List<RangeItem> items;
        internal void RetainOwner(int indent,bool aligned){
            while(Depth>0){
                int parent=items[Depth-1].Indent;
                if(parent<indent||aligned&&parent==indent)break;
                Depth--;
            }
        }
        internal void WriteMarker(StringBuilder result,RangeItem item,bool check){
            if(items==null)items=new List<RangeItem>();
            bool ordered=item.Delimiter=='.'||item.Delimiter==')';
            while(Depth>0){
                var previous=items[Depth-1];
                if(previous.Content<=item.Indent)break;
                Depth--;
                if(previous.Indent==item.Indent&&previous.Delimiter==item.Delimiter&&previous.Task==item.Task){
                    if(ordered)item.Number=previous.Number+1;
                    break;
                }
            }
            if(Depth<items.Count)items[Depth]=item;else items.Add(item);
            if(Depth!=0)result.Append(' ',Depth*2);
            Depth++;
            if(item.Task)result.Append(check?"☑ ":"☐ ");
            else if(ordered)result.Append(item.Number).Append(". ");
            else result.Append("- ");
        }
    }
    static int DelimiterWidth(string text,int start,int mark){
        int p=start,count=0;
        while(p<text.Length&&Space(text[p]))p++;
        bool pipe=p<text.Length&&text[p]=='|';
        if(pipe)p++;
        for(;;){
            while(p<text.Length&&Space(text[p]))p++;
            if(p==text.Length||text[p]=='\n'||text[p]=='\r')break;
            if(text[p]==':')p++;
            if(p==text.Length||text[p]!='-')return 0;
            do{p++;}while(p<text.Length&&text[p]=='-');
            if(p<text.Length&&text[p]==':')p++;
            count++;
            while(p<text.Length&&Space(text[p]))p++;
            if(p==text.Length||text[p]=='\n'||text[p]=='\r')break;
            if(text[p++]!='|')return 0;
            pipe=true;
        }
        return pipe&&p-start<=MarkdownLivePreview.ParseLimit&&(mark<start||mark>p)?count:0;
    }
    static int StreamRow(string text,int start,int end,int columns,StringBuilder result,InlineRuns runs){
        int first=start,count=0;
        for(int p=start;;p++){
            if(p<end){
                if(text[p]=='\\'){if(p+1<end)p++;continue;}
                if(text[p]!='|')continue;
            }else if(first==start)return -1;
            int a=first;
            while(a<p&&Space(text[a]))a++;
            if(a<p||first>start&&p<end){
                if(count<columns){
                    if(count!=0)result.Append('\t');
                    var cell=new MarkdownLivePreview.Cell {InnerStart=first,InnerEnd=p};
                    AppendCell(runs,text,cell,p==end&&!Space(text[p-1]),true);
                }
                count++;
            }
            if(p==end)break;
            first=p+1;
        }
        if(count<columns)result.Append('\t',columns-Math.Max(1,count));
        return count;
    }
    static bool StreamLine(string text,int start,int end,int table,bool html,ref FlatState state,StringBuilder result,InlineRuns runs){
        if(state.Fence!='\0'){
            int p=start;
            while(p<end&&p-start<4&&text[p]==' ')p++;
            if(p-start<=3&&p<end&&text[p]==state.Fence){
                int n=p;
                while(n<end&&text[n]==state.Fence)n++;
                if(n-p>=state.FenceLength){
                    while(n<end&&Space(text[n]))n++;
                    if(n==end){state.Fence='\0';result.Append('\n');return true;}
                }
            }
            if(state.CodeLine)result.Append('\n');
            result.Append(text,start,end-start);state.CodeLine=true;return true;
        }
        int lead=start,indent=0;
        while(lead<end&&Space(text[lead]))indent+=text[lead++]=='\t'?4:1;
        if(lead==end){
            state.Quoted=false;state.Gap=true;state.Columns=0;
            result.Append('\n');return true;
        }
        bool gap=state.Gap;
        state.Gap=false;
        char c=text[lead];
        if((c=='`'||c=='~')&&indent<=3&&lead+2<end&&text[lead+1]==c&&text[lead+2]==c){
            int p=lead+3;
            while(p<end&&text[p]==c)p++;
            if(c=='`'&&text.IndexOf(c,p,end-p)>=0)return false;
            int tail=p;
            while(tail<end&&Char.IsWhiteSpace(text[tail]))tail++;
            if(tail<end&&(text[tail]=='m'||text[tail]=='M')){
                char marker;int length;
                if(MathRender.IsMathFence(text.Substring(start,end-start),out marker,out length))return false;
            }
            state.RetainOwner(indent,false);
            state.Gap=state.Depth!=0&&gap;
            state.Fence=c;state.FenceLength=p-lead;state.CodeLine=state.Quoted=false;state.Columns=0;
            return true;
        }
        if(html&&c!='|')return false;
        if(c=='>'){
            if(lead!=start)return false;
            int p=lead+1;
            if(p<end&&Space(text[p]))p++;
            if(p==end||!Char.IsLetter(text[p]))return false;
            state.Quoted=true;state.Depth=state.Columns=0;
            runs.Append(text,p,end);result.Append('\n');return true;
        }
        if(c=='='||c=='$'&&lead+1<end&&text[lead+1]=='$')return false;
        if(c=='['&&(text.IndexOf("]:",lead,end-lead,StringComparison.Ordinal)>=0||
            end-lead>=5&&String.Compare(text,lead,"[TOC]",0,5,StringComparison.OrdinalIgnoreCase)==0))return false;
        int body=lead,tailEnd=end,number=0;
        char delimiter='\0';
        if(c=='#'){
            if(lead!=start)return false;
            HeadingSlice(text,ref body,ref tailEnd);
        }
        else if(c=='-'||c=='*'||c=='+'||c=='_'){
            if(c!='+'){
                int p=lead+1,count=1;
                while(p<end&&(text[p]==c||Space(text[p])))if(text[p++]==c)count++;
                if(p==end){
                    if(count<3||indent>3||end-start>MarkdownLivePreview.ParseLimit||c=='-'&&!gap)return false;
                    state.Depth=state.Columns=0;state.Quoted=false;return true;
                }
            }
            if(c!='_'&&lead+1<end&&Space(text[lead+1])){delimiter=c;body++;}
        }else if(c>='0'&&c<='9'){
            int p=lead;
            while(p<end&&p-lead<9&&text[p]>='0'&&text[p]<='9')number=number*10+text[p++]-'0';
            if(p+1<end&&(text[p]=='.'||text[p]==')')&&Space(text[p+1])){
                delimiter=text[p];body=p+1;
                number=MarkdownLivePreview.ListDisplayNumber(number);
            }
        }
        bool heading=c=='#'&&body!=lead;
        if(table>0&&!heading&&(state.Columns==0||delimiter=='\0')){
            if(end-start>MarkdownLivePreview.ParseLimit||state.Quoted&&indent>3)return false;
            int cells=StreamRow(text,start,end,table,result,runs);
            if(cells>=0){
                if(state.Columns==0){
                    if(cells!=table)return false;
                    state.RetainOwner(indent,!gap);
                    state.Columns=table;state.SkipDelimiter=true;
                }
                state.Quoted=false;
                result.Append('\n');return true;
            }
        }
        state.Columns=0;
        if(state.Quoted&&!heading&&delimiter=='\0'){
            if(lead!=start||!Char.IsLetter(c))return false;
            runs.Append(text,start,end);result.Append('\n');return true;
        }
        state.Quoted=false;
        if(delimiter!='\0'){
            if(end-start>MarkdownLivePreview.ParseLimit)return false;
            int content=indent+body-lead;
            while(body<end&&Space(text[body]))content+=text[body++]=='\t'?4:1;
            bool ordered=delimiter=='.'||delimiter==')';
            bool task=!ordered&&body+2<end&&text[body]=='['&&text[body+2]==']'&&
                (text[body+1]==' '||text[body+1]=='x'||text[body+1]=='X')&&
                (body+3==end||text[body+3]!='('&&text[body+3]!='[');
            state.WriteMarker(result,new RangeItem {Indent=indent,Content=content,Delimiter=delimiter,Number=number,Task=task},task&&text[body+1]!=' ');
            if(task){
                body+=3;while(body<end&&Space(text[body]))body++;
            }
            if(body<end&&(text[body]=='>'||text[body]=='#'))return false;
        }else{
            if(lead!=start)return false;
            state.Depth=0;
        }
        runs.Append(text,body,tailEnd,tailEnd==end);result.Append('\n');
        return true;
    }
    static string StreamBlocks(string value,string imageLabel,out StringBuilder scratch,int mark=-1,char sentinel='\0'){
        scratch=null;
        int pipe=value.IndexOf('|'),tag=value.IndexOf('<');
        var references=value.IndexOf('[')<0?null:new ReferenceTable();
        var result=scratch=new StringBuilder(value.Length+16);
        var runs=PlainRuns(result,references,imageLabel??ImageLabel,value.IndexOf('\n')>=0||value.IndexOf('\r')>=0);
        var state=new FlatState();
        for(int start=0;;){
            int next,end=ModeLines.End(value,start,out next);
            if(state.SkipDelimiter)state.SkipDelimiter=false;
            else{
                int table=0;
                if(state.Fence=='\0'){
                    if(pipe>=0&&pipe<start)pipe=value.IndexOf('|',start);
                    if(tag>=0&&tag<start)tag=value.IndexOf('<',start);
                    if(pipe>=0&&pipe<end)table=state.Columns>0?state.Columns:DelimiterWidth(value,next,mark);
                }
                bool html=tag>=0&&tag<end;
                if(mark>=start&&mark<=end){
                    string marked=value.Substring(start,end-start).Insert(mark-start,sentinel.ToString());
                    if(!StreamLine(marked,0,marked.Length,table,html,ref state,result,runs))return null;
                }else if(!StreamLine(value,start,end,table,html,ref state,result,runs))return null;
            }
            if(end==value.Length)break;
            start=next;
        }
        if(state.Fence=='\0'&&result.Length!=0)result.Length--;
        return Canonical(result.ToString());
    }
    static void RenderParagraphs(string value,int length,StringBuilder result,string imageLabel,ReferenceTable references,int mark,char sentinel,bool headings){
        var runs=PlainRuns(result,references,imageLabel,value.IndexOf('\n',0,length)>=0||value.IndexOf('\r',0,length)>=0);
        for(int start=0;;){
            int next,end=ModeLines.End(value,start,out next,length);
            bool marked=mark>=start&&mark<=end;
            if(start!=0)result.Append('\n');
            if(marked)runs.Append(value.Substring(start,end-start).Insert(mark-start,sentinel.ToString()));
            else if(headings&&start<end&&value[start]=='#'){
                int body=start,tail=end;
                HeadingSlice(value,ref body,ref tail);
                runs.Append(value,body,tail,tail==end);
            }else runs.Append(value,start,end);
            if(end==length)break;
            start=next;
        }
    }

    internal static MarkdownLivePreview.LineBlockInfo BlockAtKnown(TextDocument document,DocumentLine line){
        var block=MarkdownLivePreview.BlockAt(document,line,false,MarkdownLivePreview.CommandBlockScanLimit);
        if(!block.StateKnown)block=MarkdownLivePreview.BlockAt(document,line,false,line.LineNumber);
        return block;
    }

    internal static bool IsBlockCodeAt(TextDocument document,int offset){
        if(document==null||document.TextLength==0)return false;
        offset=Math.Max(0,Math.Min(offset,document.TextLength));
        DocumentLine line=document.GetLineByOffset(offset);
        MarkdownLivePreview.LineBlockInfo info=BlockAtKnown(document,line);
        return info.StateKnown&&info.Kind==MarkdownLivePreview.LineBlockKind.Code;
    }

    internal static List<SelectionSegment> ClassifySelection(TextDocument document,int start,int length,bool extendPrefix,bool readable=false){
        var segments=new List<SelectionSegment>();
        if(document==null||length<=0||document.TextLength==0)return segments;
        start=Math.Max(0,Math.Min(start,document.TextLength));
        length=Math.Max(0,Math.Min(length,document.TextLength-start));
        if(length<=0)return segments;
        int end=start+length;
        DocumentLine startLine=document.GetLineByOffset(start);
        DocumentLine endLine=document.GetLineByOffset(end);
        bool trailingNewline=end>start&&end==endLine.Offset&&endLine.LineNumber>startLine.LineNumber;
        DocumentLine lastContentLine=trailingNewline?endLine.PreviousLine:endLine;

        MarkdownLivePreview.LineBlockInfo firstInfo=BlockAtKnown(document,startLine);
        int frontMatter=firstInfo.InFrontMatter?MarkdownLivePreview.FrontMatterEnd(document):0;
        if(frontMatter>0&&lastContentLine.LineNumber<=frontMatter){
            segments.Add(new SelectionSegment {Kind=SelectionSegmentKind.LiteralBlock,Text=MarkdownClipboard.CanonicalNewlines(document.GetText(start,length))});
            return segments;
        }

        int firstNum=startLine.LineNumber,lastNum=lastContentLine.LineNumber;
        int count=lastNum-firstNum+1;
        var beforeStates=new MarkdownLivePreview.BlockState[count];
        var afterStates=new MarkdownLivePreview.BlockState[count];
        if(firstInfo.StateKnown&&!firstInfo.InFrontMatter){
            var before=firstInfo.Before;
            MarkdownLivePreview.BlockState walk=MarkdownLivePreview.ExpireOutputPre(firstNum,ref before)?MarkdownLivePreview.Step(document,startLine,before):firstInfo.After;
            beforeStates[0]=before;
            afterStates[0]=walk;
            DocumentLine cur=startLine.NextLine;
            for(int idx=1;idx<count&&cur!=null;idx++){
                MarkdownLivePreview.ExpireOutputPre(cur.LineNumber,ref walk);
                beforeStates[idx]=walk;
                walk=MarkdownLivePreview.Step(document,cur,walk);
                afterStates[idx]=walk;
                cur=cur.NextLine;
            }
        }else{
            MarkdownLivePreview.BlockState walk=new MarkdownLivePreview.BlockState();
            int startIdx=frontMatter>0?Math.Max(0,frontMatter+1-firstNum):0;
            DocumentLine cur=startIdx==0?startLine:document.GetLineByNumber(firstNum+startIdx);
            for(int idx=startIdx;idx<count&&cur!=null;idx++){
                MarkdownLivePreview.ExpireOutputPre(cur.LineNumber,ref walk);
                beforeStates[idx]=walk;
                walk=MarkdownLivePreview.Step(document,cur,walk);
                afterStates[idx]=walk;
                cur=cur.NextLine;
            }
        }

        int projectedRows=0;
        bool omittedHiddenCells=false;
        if(extendPrefix&&firstNum>frontMatter&&afterStates[0].Table&&afterStates[0].TableStart!=null){
            int rows=1;
            while(rows<count&&afterStates[rows].Table&&Object.ReferenceEquals(afterStates[0].TableStart,afterStates[rows].TableStart))rows++;
            int tableEnd=rows==count?end:document.GetLineByNumber(firstNum+rows-1).EndOffset;
            SelectionSegment tableFragment=TryProjectTableSelection(document,start,tableEnd,readable);
            if(tableFragment!=null){
                tableFragment.SourceLine=firstNum;
                if(rows<count&&tableFragment.Kind==SelectionSegmentKind.InlineMarkdown&&tableFragment.Text.Length==0)
                    omittedHiddenCells=tableFragment.OmittedHiddenCells;
                else segments.Add(tableFragment);
                if(rows==count)return segments;
                projectedRows=rows;
            }
        }

        bool insideHtmlTable=InsideHtmlTable(document,beforeStates,afterStates,startLine,lastContentLine,start,end);
        SelectionSegment current=null;
        StringBuilder currentBuffer=null;
        object currentGroup=null;
        DocumentLine languageOpener=null;
        string language=null;
        for(int idx=projectedRows;idx<count;idx++){
            int n=firstNum+idx;
            DocumentLine line=document.GetLineByNumber(n);
            int colStart=n==firstNum?start-line.Offset:0;
            int colEnd=(n==lastNum&&!trailingNewline)?Math.Min(line.Length,end-line.Offset):line.Length;
            colStart=Math.Max(0,Math.Min(colStart,line.Length));
            colEnd=Math.Max(colStart,Math.Min(colEnd,line.Length));
            string lineText=document.GetText(line.Offset,line.Length);

            if(frontMatter>0&&n<=frontMatter){
                AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.LiteralBlock,"frontmatter",null,lineText.Substring(colStart,colEnd-colStart),n);
                continue;
            }

            MarkdownLivePreview.BlockState before=beforeStates[idx];
            MarkdownLivePreview.BlockState after=afterStates[idx];
            if(readable&&idx>0&&after.TableHeader&&idx==count-1){
                var fragment=TryProjectTableSelection(document,line.Offset,end,true);
                if(fragment!=null){
                    FlushSegment(ref current,ref currentBuffer,ref currentGroup);
                    fragment.SourceLine=n;
                    segments.Add(fragment);
                    continue;
                }
            }

            string shortText=line.Length<=MarkdownLivePreview.CodeLineLimit?lineText:lineText.Substring(0,MarkdownLivePreview.CodeLineLimit);
            var lineBlock=MarkdownLivePreview.SelectionBlockInfo(document,line,ref shortText,frontMatter,before,after);
            before=lineBlock.Before;after=lineBlock.After;
            var code=MarkdownLivePreview.DescribeOutputCode(lineText,lineBlock);
            if(code.Exists){
                if(code.Single){
                    int a=Math.Max(colStart,code.Pre.End),b=Math.Min(colEnd,code.Pre.CloseStart);
                    AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.CodeBlock,line,null,b>a?lineText.Substring(a,b-a):"",n);
                }else if(code.Opens||code.Closes){
                    FlushSegment(ref current,ref currentBuffer,ref currentGroup);
                }else{
                    object group=code.Fence?(object)before.FenceStart:(before.HtmlStart!=null?(object)before.HtmlStart:before.HtmlOriginLine());
                    if(code.Fence&&languageOpener!=before.FenceStart){
                        languageOpener=before.FenceStart;
                        language=languageOpener==null?null:MarkdownLivePreview.FenceInfo(document.GetText(languageOpener));
                    }
                    AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.CodeBlock,group,code.Fence?language:null,lineText.Substring(colStart,colEnd-colStart),n);
                }
                continue;
            }

            if(before.Math>0||after.Math>0){
                DocumentLine mathOpener=before.Math>0?before.MathStart:after.MathStart;
                if(mathOpener!=null&&firstNum>mathOpener.LineNumber){
                    if(before.Math==1&&after.Math==0){
                        FlushSegment(ref current,ref currentBuffer,ref currentGroup);
                        continue;
                    }
                    if(before.Math>0&&after.Math>0){
                        AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.LiteralBlock,mathOpener,null,lineText.Substring(colStart,colEnd-colStart),n);
                        continue;
                    }
                }else if(mathOpener!=null&&after.Math>0&&afterStates[count-1].Math>0&&Object.ReferenceEquals(afterStates[count-1].MathStart,after.MathStart)){
                    AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.LiteralBlock,mathOpener,null,lineText.Substring(colStart,colEnd-colStart),n);
                    continue;
                }
            }

            var blockKind=lineBlock.Kind;
            bool insideMath=count==1&&!trailingNewline&&!after.Table&&line.Length<=MarkdownLivePreview.ParseLimit&&(lineBlock.OneLineMath!=null
                ?!AllWhitespaceRange(lineText,0,Math.Max(0,colStart-1))&&!AllWhitespaceRange(lineText,Math.Min(lineText.Length,colEnd+1),lineText.Length)
                :blockKind==MarkdownLivePreview.LineBlockKind.None&&MarkdownLivePreview.IsInsideInlineMath(lineText,colStart,colEnd,false));
            if(insideHtmlTable||insideMath){
                AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,SelectionSegmentKind.LiteralBlock,"literal",null,lineText.Substring(colStart,colEnd-colStart),n);
                continue;
            }

            string lazyQuotePrefix="";
            if(n==firstNum&&extendPrefix){
                int prefix=MarkdownClipboard.LivePrefixEnd(lineText,document,line);
                if(prefix>0&&colStart<=prefix)colStart=0;
                if(colStart==0&&before.Quote>0&&after.Quote>0&&MarkdownLivePreview.QuoteMarkers(lineText).Depth==0){
                    var qp=new StringBuilder(after.Quote*2);
                    for(int q=0;q<after.Quote;q++)qp.Append("> ");
                    lazyQuotePrefix=qp.ToString();
                }
            }

            string piece;
            int[] sliceMap=null;
            bool pureInlineCode=false;
            bool clipped=colStart>0||colEnd<lineText.Length;
            bool repaired=false;
            if(blockKind==MarkdownLivePreview.LineBlockKind.None&&line.Length<=MarkdownLivePreview.CodeLineLimit&&
               clipped&&(readable||lineText.IndexOf('`')>=0||lineText.IndexOf('<')>=0)){
                piece=SliceLineWithInlineContext(lineText,colStart,colEnd,after.Table,out pureInlineCode,out sliceMap,readable?document:null);
                repaired=piece.Length!=colEnd-colStart;
            }else{
                piece=lineText.Substring(colStart,colEnd-colStart);
            }

            bool singleTableCell=count==1&&after.Table&&!HasUnescapedPipe(lineText,colStart,colEnd);
            if(singleTableCell)piece=UnescapeSlicePipes(piece,ref sliceMap);

            bool partialTrailingSlash=!trailingNewline&&!after.Table&&colEnd<lineText.Length&&piece.EndsWith("\\",StringComparison.Ordinal);
            bool inlineFragment=count==1&&!trailingNewline&&!after.Table&&(!AllWhitespaceRange(lineText,0,colStart)||
                (readable&&repaired&&lazyQuotePrefix.Length==0&&MarkdownClipboard.LivePrefixEnd(lineText)==0));
            if(count>1&&n==firstNum&&!after.Table&&lazyQuotePrefix.Length==0&&!AllWhitespaceRange(lineText,0,colStart))inlineFragment=true;
            if(count>1&&n==lastNum&&!trailingNewline&&!after.Table&&lazyQuotePrefix.Length==0&&readable&&repaired&&MarkdownClipboard.LivePrefixEnd(lineText)==0)inlineFragment=true;
            if(readable&&clipped&&!after.Table&&lazyQuotePrefix.Length==0&&piece.IndexOf("]:",StringComparison.Ordinal)>=0){
                string id,body;bool note;
                if(TryDefinition(piece,out id,out body,out note))inlineFragment=true;
            }
            if(partialTrailingSlash&&lazyQuotePrefix.Length==0&&MarkdownClipboard.LivePrefixEnd(lineText)==0&&(count==1||n==lastNum))inlineFragment=true;
            bool preserveLineEnd=(singleTableCell||inlineFragment)&&(colEnd<lineText.Length||(singleTableCell&&!HasOpenTrailingCell(lineText)));
            AppendSegmentLine(segments,ref current,ref currentBuffer,ref currentGroup,singleTableCell||inlineFragment?SelectionSegmentKind.InlineMarkdown:SelectionSegmentKind.Markdown,"md",null,lazyQuotePrefix+piece,n);
            if(preserveLineEnd&&current!=null)current.PreserveLineEnd=true;
            if(lazyQuotePrefix.Length==0)
                AddSourceSlice(current,document,lineText,colStart,colEnd,currentBuffer.Length-piece.Length,singleTableCell,sliceMap);
            if(partialTrailingSlash&&!inlineFragment){
                int slash=piece.Length;
                while(slash>0&&piece[slash-1]=='\\')slash--;
                if(((piece.Length-slash)&1)!=0)currentBuffer.Append('\\');
            }
            if(count==1&&pureInlineCode&&lazyQuotePrefix.Length==0&&current!=null)current.PureInlineCode=true;
        }

        if(trailingNewline){
            if(currentBuffer!=null)currentBuffer.Append('\n');
            else if(segments.Count>0){
                SelectionSegment last=segments[segments.Count-1];
                last.Text=last.Text+"\n";
            }
        }
        FlushSegment(ref current,ref currentBuffer,ref currentGroup);
        if(omittedHiddenCells){
            if(segments.Count==0)segments.Add(new SelectionSegment {Kind=SelectionSegmentKind.Markdown,Text="",SourceLine=firstNum+projectedRows});
            segments[0].OmittedHiddenCells=true;
        }
        return segments;
    }

    static bool InsideHtmlTable(TextDocument document,MarkdownLivePreview.BlockState[] before,MarkdownLivePreview.BlockState[] after,
        DocumentLine first,DocumentLine last,int start,int end){
        int tail=before.Length-1;
        DocumentLine opener=HtmlTableOpener(before[0],after[0],first);
        if(opener==null||!Object.ReferenceEquals(opener,HtmlTableOpener(before[tail],after[tail],last)))return false;
        if(Object.ReferenceEquals(opener,first)&&AllWhitespaceRange(document.GetText(first),0,start-first.Offset))return false;
        return after[tail].HtmlTable>0||end<last.Offset+document.GetText(last).TrimEnd().Length;
    }
    static DocumentLine HtmlTableOpener(MarkdownLivePreview.BlockState before,MarkdownLivePreview.BlockState after,DocumentLine line){
        return before.HtmlTable>0?before.HtmlTableStart:after.HtmlTable>0||after.HtmlTableOne?line:null;
    }
    internal static string ConvertSelection(TextDocument document,int start,int length,bool extendPrefix,string imageLabel=null){
        var segments=ClassifySelection(document,start,length,extendPrefix,true);
        return ConvertSegments(segments,imageLabel,MarkdownLivePreview.CopyReferenceDestinations(document,segments));
    }
    sealed class CopyReferenceTable : ReferenceTable {
        internal readonly IReadOnlyDictionary<string,string> DocumentLinks;
        readonly IReadOnlyDictionary<string,int> documentNotes;
        internal CopyReferenceTable(IReadOnlyDictionary<string,string> documentLinks){
            DocumentLinks=documentLinks;
            var copy=documentLinks as MarkdownLivePreview.CopyReferences;
            documentNotes=copy==null?null:copy.Notes;
        }
        internal void ApplyDocumentNotes(){
            if(documentNotes==null)return;
            foreach(string id in new List<string>(Notes.Keys)){
                int number;
                if(documentNotes.TryGetValue(id,out number))Notes[id]=number;
            }
            foreach(var pair in documentNotes)if(!Notes.ContainsKey(pair.Key))Notes.Add(pair.Key,pair.Value);
        }
    }
    internal static int SegmentLineCount(SelectionSegment segment){
        int start;
        string text=segment.Text??"";
        return ModeLines.Locate(text,text.Length,out start);
    }
    internal static int SegmentLineOffset(SelectionSegment segment,int fallback){return segment.SourceLine>0?segment.SourceLine-1:fallback;}
    internal static void ScanSegmentReferences(List<SelectionSegment> segments,ReferenceTable references){
        ScanSegmentSources(segments,references,false);
    }
    static string[][] ScanSegmentSources(List<SelectionSegment> segments,ReferenceTable references,bool reuse){
        string[][] sources=null;
        int lineOffset=0;
        for(int i=0;i<segments.Count;i++){
            SelectionSegment seg=segments[i];
            int segmentOffset=SegmentLineOffset(seg,lineOffset);
            string text=seg.Text??"";
            if(seg.Kind==SelectionSegmentKind.Markdown&&text.IndexOf('[')>=0){
                var lines=ModeLines.Split(text,text.Length);
                references.Scan(lines,0,lineOffset:segmentOffset);
                if(reuse){
                    if(sources==null)sources=new string[segments.Count][];
                    sources[i]=lines;
                }
                lineOffset=segmentOffset+lines.Length;
            }else lineOffset=segmentOffset+SegmentLineCount(seg);
        }
        return sources;
    }
    internal static string ConvertSegments(List<SelectionSegment> segments,string imageLabel=null,IReadOnlyDictionary<string,string> documentLinks=null){
        if(segments==null||segments.Count==0)return "";
        ReferenceTable references=documentLinks==null?new ReferenceTable():new CopyReferenceTable(documentLinks);
        var sources=ScanSegmentSources(segments,references,true);
        var copyReferences=references as CopyReferenceTable;
        if(copyReferences!=null)copyReferences.ApplyDocumentNotes();
        var result=new StringBuilder();
        bool hasEmitted=false;
        int lineOffset=0;
        for(int i=0;i<segments.Count;i++){
            SelectionSegment seg=segments[i];
            int segmentOffset=SegmentLineOffset(seg,lineOffset);
            string[] lines=sources==null?null:sources[i];
            string rendered=seg.Kind==SelectionSegmentKind.Markdown?new ModeSource(seg.Text,lines).Plain(imageLabel,false,references,segmentOffset)
                :seg.Kind==SelectionSegmentKind.InlineMarkdown?ConvertInline(seg.Text,imageLabel,references,!seg.PreserveLineEnd)
                :seg.Text;
            lineOffset=segmentOffset+(lines==null?SegmentLineCount(seg):lines.Length);
            if(seg.Kind==SelectionSegmentKind.Markdown&&rendered.Length==0&&!BlankLine(seg.Text))continue;
            if(hasEmitted)result.Append('\n');
            result.Append(rendered);
            hasEmitted=true;
        }
        return Canonical(result.ToString());
    }

    static void FlushSegment(ref SelectionSegment current,ref StringBuilder currentBuffer,ref object currentGroup){
        if(current!=null&&currentBuffer!=null)current.Text=currentBuffer.ToString();
        current=null;
        currentBuffer=null;
        currentGroup=null;
    }

    static void AppendSegmentLine(List<SelectionSegment> segments,ref SelectionSegment current,ref StringBuilder currentBuffer,ref object currentGroup,SelectionSegmentKind kind,object group,string language,string line,int sourceLine){
        if(current!=null&&current.Kind==kind&&Object.Equals(currentGroup,group)){
            currentBuffer.Append('\n').Append(line);
            return;
        }
        FlushSegment(ref current,ref currentBuffer,ref currentGroup);
        current=new SelectionSegment {Kind=kind,Language=language,SourceLine=sourceLine};
        currentBuffer=new StringBuilder(line.Length+16);
        currentBuffer.Append(line);
        currentGroup=group;
        segments.Add(current);
    }

    static bool HasUnescapedPipe(string text,int from,int to){
        var pipes=new List<int>();
        MarkdownLivePreview.SplitCells(text,pipes,null);
        foreach(int pipe in pipes)if(pipe>=from&&pipe<to)return true;
        return false;
    }

    static string UnescapeSlicePipes(string value,ref int[] map){
        if(value.IndexOf("\\|",StringComparison.Ordinal)<0)return value;
        int[] offsets=new int[value.Length+1];
        string result=UnescapeSingleCellPipes(value,offsets);
        if(map==null)map=offsets;
        else for(int i=0;i<map.Length;i++)map[i]=offsets[map[i]];
        return result;
    }
    static string UnescapeSingleCellPipes(string value,int[] offsets=null){
        if(String.IsNullOrEmpty(value)||value.IndexOf("\\|",StringComparison.Ordinal)<0)return value;
        var result=new StringBuilder(value.Length);
        bool escaped=false;
        for(int i=0;i<value.Length;i++){
            char c=value[i];
            if(escaped){
                if(c!='|')result.Append('\\');
                if(offsets!=null)offsets[i]=result.Length;
                result.Append(c);
                if(offsets!=null)offsets[i+1]=result.Length;
                escaped=false;
                continue;
            }
            if(c=='\\'){escaped=true;continue;}
            result.Append(c);
            if(offsets!=null)offsets[i+1]=result.Length;
        }
        if(escaped)result.Append('\\');
        if(offsets!=null)offsets[value.Length]=result.Length;
        return result.ToString();
    }

    static bool AllWhitespaceRange(string text,int start,int end){
        for(int i=start;i<end;i++)if(!Char.IsWhiteSpace(text[i]))return false;
        return true;
    }

    static void AddSourceSlice(SelectionSegment segment,TextDocument document,string line,int start,int end,int segmentStart,bool table,int[] map){
        if(segment.SourceSlices==null)segment.SourceSlices=new List<SelectionSourceSlice>();
        segment.SourceSlices.Add(new SelectionSourceSlice {Document=document,Line=line,Start=start,Length=end-start,SegmentStart=segmentStart,OffsetMap=map,Table=table});
    }

    static bool AllSpacesRange(string text,int start,int end){
        for(int i=start;i<end;i++)if(text[i]!=' ')return false;
        return true;
    }

    static List<int> LineInlineCodeRanges(string lineText,bool isTableRow){
        if(String.IsNullOrEmpty(lineText))return null;
        if(lineText.IndexOf('`')<0&&lineText.IndexOf('<')<0)return null;
        string probeText=lineText;
        if(isTableRow){
            int cells=MarkdownLivePreview.SplitCells(lineText).Count;
            if(cells>0){
                var delim=new StringBuilder(lineText.Length+cells*6+4);
                delim.Append(lineText).Append('\n').Append('|');
                for(int c=0;c<cells;c++)delim.Append(" --- |");
                probeText=delim.ToString();
            }
        }
        var mini=new TextDocument(probeText);
        return MarkdownLivePreview.CodeRanges(mini);
    }

    static string SliceLineWithInlineContext(string lineText,int colStart,int colEnd,bool isTableRow,out bool pureInlineCode,out int[] map,TextDocument readableDocument=null){
        pureInlineCode=false;
        map=null;
        if(colEnd<=colStart)return "";
        List<SourceEdit> repairs=null;
        List<int> ranges=LineInlineCodeRanges(lineText,isTableRow);
        for(int i=0;ranges!=null&&i+1<ranges.Count;i+=2){
            int rStart=ranges[i],rEnd=ranges[i+1];
            if(rStart<0||rEnd<=rStart||rStart>=lineText.Length||rEnd>lineText.Length)continue;
            if(rEnd<=colStart)continue;
            if(rStart>=colEnd)break;
            char opener=lineText[rStart],closer=lineText[rEnd-1];
            bool isBacktick=opener=='`'&&closer=='`';
            InlineHtml.Tag htmlCodeTag=null;
            if(!isBacktick&&opener=='<'&&closer=='>'){
                InlineHtml.Tag parsed=InlineHtml.Read(lineText,rStart);
                if(parsed!=null&&!parsed.Closing&&(InlineHtml.Code(parsed.Name)||parsed.Name=="pre"))htmlCodeTag=parsed;
            }
            if(!isBacktick&&htmlCodeTag==null)continue;
            if(rStart>=colStart&&rEnd<=colEnd)continue;
            string replacement="";
            if(isBacktick){
                int run=0;
                while(rStart+run<rEnd&&lineText[rStart+run]=='`')run++;
                int contentStart=rStart+run,contentEnd=rEnd-run;
                if(contentEnd>contentStart){
                    if(colStart>=contentStart&&colEnd<=contentEnd)pureInlineCode=true;
                    bool padded=contentEnd-contentStart>=2&&lineText[contentStart]==' '&&lineText[contentEnd-1]==' '&&!AllSpacesRange(lineText,contentStart,contentEnd);
                    int visibleStart=padded?contentStart+1:contentStart;
                    int visibleEnd=padded?contentEnd-1:contentEnd;
                    int a=colStart<=contentStart?visibleStart:Math.Max(colStart,contentStart);
                    int b=colEnd>=contentEnd?visibleEnd:Math.Min(colEnd,contentEnd);
                    if(b>a)replacement=MarkdownWriter.Code(lineText.Substring(a,b-a));
                }
            }else if(htmlCodeTag.End<rEnd){
                int closeStart=lineText.LastIndexOf("</",rEnd-1,rEnd-htmlCodeTag.End,StringComparison.Ordinal);
                if(closeStart>=htmlCodeTag.End){
                    if(colStart>=htmlCodeTag.End&&colEnd<=closeStart)pureInlineCode=true;
                    int a=Math.Max(colStart,htmlCodeTag.End);
                    int b=Math.Min(colEnd,closeStart);
                    if(b>a)replacement="<"+htmlCodeTag.Name+">"+lineText.Substring(a,b-a)+"</"+htmlCodeTag.Name+">";
                }
            }
            AddInlineSliceEdit(ref repairs,colStart,colEnd,rStart,rEnd,replacement);
        }
        if(readableDocument!=null&&(colStart>0||colEnd<lineText.Length)){
            var tokens=lineText.IndexOf('[')>=0?MarkdownLivePreview.CommandInlineTokens(readableDocument,lineText,isTableRow):
                MarkdownLivePreview.InlineTokens(lineText,0,isTableRow);
            foreach(var token in tokens){
                if(token.Start>=colEnd)break;
                if(token.End<=colStart||(token.Start>=colStart&&token.End<=colEnd))continue;
                switch(token.Kind){
                    case MarkdownLivePreview.InlineTokenKind.Code:
                    case MarkdownLivePreview.InlineTokenKind.Math:
                    case MarkdownLivePreview.InlineTokenKind.HtmlLiteral:
                        continue;
                    case MarkdownLivePreview.InlineTokenKind.Html:
                        if(token.Tag!=null&&(InlineHtml.Code(token.Tag.Name)||token.Tag.Name=="pre"))continue;
                        break;
                }
                AddInlineSliceEdit(ref repairs,colStart,colEnd,token.Start,token.BodyStart,"");
                AddInlineSliceEdit(ref repairs,colStart,colEnd,token.BodyEnd,token.End,"");
            }
        }
        if(repairs==null)return lineText.Substring(colStart,colEnd-colStart);
        repairs.Sort(delegate(SourceEdit a,SourceEdit b){return a.Offset.CompareTo(b.Offset);});
        var result=new StringBuilder(colEnd-colStart+16);
        map=new int[colEnd-colStart+1];
        int cursor=colStart;
        foreach(SourceEdit edit in repairs){
            int editEnd=edit.Offset+edit.Length;
            if(editEnd<=cursor)continue;
            if(edit.Offset<cursor&&edit.Text.Length!=0)continue;
            while(cursor<edit.Offset){
                result.Append(lineText[cursor++]);
                map[cursor-colStart]=result.Length;
            }
            result.Append(edit.Text);
            while(cursor<editEnd)map[++cursor-colStart]=result.Length;
        }
        while(cursor<colEnd){
            result.Append(lineText[cursor++]);
            map[cursor-colStart]=result.Length;
        }
        return result.ToString();
    }

    static void AddInlineSliceEdit(ref List<SourceEdit> edits,int colStart,int colEnd,int from,int to,string replacement){
        int a=Math.Max(colStart,from),b=Math.Min(colEnd,to);
        if(a>=b)return;
        if(edits==null)edits=new List<SourceEdit>();
        edits.Add(new SourceEdit(a,b-a,replacement));
    }

    internal static SelectionSegment TryProjectTableSelection(TextDocument document,int start,int end,bool readable=false){
        if(document==null||start<0||end<=start||end>document.TextLength)return null;
        int firstLine,lastLine;
        if(!MarkdownTableCommands.FindTable(document,start,out firstLine,out lastLine))return null;
        DocumentLine lastRow=document.GetLineByNumber(lastLine);
        if(end>lastRow.Offset+lastRow.TotalLength)return null;
        DocumentLine header=document.GetLineByNumber(firstLine),delimiter=document.GetLineByNumber(firstLine+1);
        MarkdownLivePreview.TableShape shape;
        if(!MarkdownLivePreview.TryTableShape(document.GetText(header.Offset,header.Length),document.GetText(delimiter.Offset,delimiter.Length),out shape))return null;
        int tableColumns=shape.HeaderCells.Count;
        var rows=new List<int>();
        var rowCells=new List<List<MarkdownLivePreview.Cell>>();
        int firstSelectedLine=Math.Max(firstLine,document.GetLineByOffset(start).LineNumber);
        int lastSelectedLine=Math.Min(lastLine,document.GetLineByOffset(end-1).LineNumber);
        for(int number=firstSelectedLine;number<=lastSelectedLine;number++){
            if(number==firstLine+1)continue;
            DocumentLine line=document.GetLineByNumber(number);
            List<MarkdownLivePreview.Cell> cells=MarkdownLivePreview.SplitCells(document.GetText(line.Offset,line.Length));
            if(line.EndOffset<=start||line.Offset>=end)continue;
            rows.Add(number);
            rowCells.Add(cells);
        }
        if(rows.Count==0)return new SelectionSegment {Kind=SelectionSegmentKind.InlineMarkdown,Text=""};
        int columnFirst=Int32.MaxValue,columnLast=-1,touched=0,touchedRow=-1,touchedColumn=-1;
        bool wholeRow=false;
        bool hiddenSelected=false;
        var keep=new List<bool>();
        for(int r=0;r<rows.Count;r++){
            DocumentLine line=document.GetLineByNumber(rows[r]);
            keep.Add(false);
            if(start<=line.Offset&&end>=line.EndOffset){
                wholeRow=true;keep[r]=true;
                columnFirst=0;columnLast=Math.Max(columnLast,tableColumns-1);
            }
            List<MarkdownLivePreview.Cell> cells=rowCells[r];
            int visibleColumns=Math.Min(cells.Count,tableColumns);
            if(visibleColumns<cells.Count&&end>line.Offset+cells[visibleColumns].InnerStart)hiddenSelected=true;
            for(int c=0;c<visibleColumns;c++){
                MarkdownLivePreview.Cell cell=cells[c];
                bool selected;
                if(cell.Start==cell.End){
                    int stop=line.Offset+MarkdownLivePreview.CellCaretStart(cell);
                    selected=start<=stop&&end>=stop;
                }else selected=start<line.Offset+cell.End&&end>line.Offset+cell.Start;
                if(!selected)continue;
                touched++;keep[r]=true;
                touchedRow=r;touchedColumn=c;
                if(c<columnFirst)columnFirst=c;
                if(c>columnLast)columnLast=c;
            }
        }
        if(columnLast<0)return new SelectionSegment {Kind=SelectionSegmentKind.InlineMarkdown,Text="",OmittedHiddenCells=hiddenSelected};
        for(int r=rows.Count-1;r>=0;r--){
            if(keep[r])continue;
            rows.RemoveAt(r);rowCells.RemoveAt(r);
            if(touchedRow>r)touchedRow--;
        }
        if(touched==1&&!wholeRow&&columnFirst==columnLast){
            DocumentLine line=document.GetLineByNumber(rows[touchedRow]);
            string rowText=document.GetText(line.Offset,line.Length);
            MarkdownLivePreview.Cell cell=rowCells[touchedRow][touchedColumn];
            int a=Math.Max(start,line.Offset+cell.Start)-line.Offset;
            int b=Math.Min(end,line.Offset+cell.End)-line.Offset;
            if(b<=a)return new SelectionSegment {Kind=SelectionSegmentKind.InlineMarkdown,Text="",OmittedHiddenCells=hiddenSelected};
            bool pureInlineCode;
            int[] sliceMap;
            string sliced=SliceLineWithInlineContext(rowText,a,b,true,out pureInlineCode,out sliceMap,
                readable&&(a>cell.Start||b<cell.End)?document:null);
            sliced=UnescapeSlicePipes(sliced,ref sliceMap);
            if(line.Length<=MarkdownLivePreview.ParseLimit&&MarkdownLivePreview.IsInsideInlineMath(rowText,a,b,true))
                return new SelectionSegment {Kind=SelectionSegmentKind.LiteralBlock,Text=sliced,OmittedHiddenCells=hiddenSelected};
            var segment=new SelectionSegment {Kind=SelectionSegmentKind.InlineMarkdown,Text=sliced,PureInlineCode=pureInlineCode,PreserveLineEnd=b<rowText.Length||!HasOpenTrailingCell(rowText),OmittedHiddenCells=hiddenSelected};
            AddSourceSlice(segment,document,rowText,a,b,0,true,sliceMap);
            return segment;
        }
        var delimiters=new List<string>();
        for(int c=columnFirst;c<=columnLast;c++){
            var align=c<shape.Alignments.Count?shape.Alignments[c]:MarkdownLivePreview.TableAlignment.Default;
            delimiters.Add(align==MarkdownLivePreview.TableAlignment.Center?":---:":align==MarkdownLivePreview.TableAlignment.Right?"---:":align==MarkdownLivePreview.TableAlignment.Left?":---":"---");
        }
        var result=new SelectionSegment {Kind=SelectionSegmentKind.Markdown,OmittedHiddenCells=hiddenSelected};
        var text=new StringBuilder();
        string delimiterRow="| "+String.Join(" | ",delimiters.ToArray())+" |";
        for(int r=0;r<rows.Count;r++){
            if(r>0)text.Append('\n');
            if(r==1)text.Append(delimiterRow).Append('\n');
            DocumentLine line=document.GetLineByNumber(rows[r]);
            string rowText=document.GetText(line.Offset,line.Length);
            text.Append("| ");
            for(int c=columnFirst;c<=columnLast;c++){
                if(c>columnFirst)text.Append(" | ");
                if(c<rowCells[r].Count){
                    MarkdownLivePreview.Cell cell=rowCells[r][c];
                    int a=Math.Max(start,line.Offset+cell.Start)-line.Offset;
                    int b=Math.Min(end,line.Offset+cell.End)-line.Offset;
                    bool unusedInlineCode;
                    if(b>a){
                        int[] sliceMap;
                        string value=SliceLineWithInlineContext(rowText,a,b,true,out unusedInlineCode,out sliceMap,
                            readable&&(a>cell.Start||b<cell.End)?document:null);
                        AddSourceSlice(result,document,rowText,a,b,text.Length,true,sliceMap);
                        text.Append(value);
                    }
                }
            }
            text.Append(" |");
        }
        if(rows.Count==1)text.Append('\n').Append(delimiterRow);
        result.Text=text.ToString();
        return result;
    }
    static string Canonical(string value){return ModeLines.Canonical(value);}

    static bool Space(char c){return c==' '||c=='\t';}
    static bool WhiteOnly(string value,int start){for(int i=start;i<value.Length;i++)if(!Space(value[i]))return false;return true;}
    internal static bool BlankLine(string line){return WhiteOnly(line,0);}
    internal static bool TocLine(string line,int quoteDepth=0){
        if(line==null||quoteDepth!=0)return false;
        int p=0,columns=0;
        while(p<line.Length&&(line[p]==' '||line[p]=='\t')){columns+=line[p]=='\t'?4:1;if(columns>3)return false;p++;}
        return TocAt(line,p);
    }
    internal static bool TocAt(string text,int start){
        if(text==null||start<0||start+5>text.Length)return false;
        if(text[start]!='['||text[start+4]!=']')return false;
        char t=text[start+1],o=text[start+2],c=text[start+3];
        if((t!='t'&&t!='T')||(o!='o'&&o!='O')||(c!='c'&&c!='C'))return false;
        for(int i=start+5;i<text.Length;i++)if(text[i]!=' '&&text[i]!='\t')return false;
        return true;
    }
    static bool Word(char c){
        switch(Char.GetUnicodeCategory(c)){
            case UnicodeCategory.UppercaseLetter:case UnicodeCategory.LowercaseLetter:case UnicodeCategory.TitlecaseLetter:
            case UnicodeCategory.ModifierLetter:case UnicodeCategory.OtherLetter:case UnicodeCategory.NonSpacingMark:
            case UnicodeCategory.DecimalDigitNumber:case UnicodeCategory.ConnectorPunctuation:return true;
        }
        return c==(char)0x200C||c==(char)0x200D;
    }
    static bool Same(string value,int start,string text){
        if(start<0||start+text.Length>value.Length)return false;
        for(int i=0;i<text.Length;i++){
            char a=value[start+i],b=text[i];
            if(a==b)continue;
            if(Char.ToLowerInvariant(a)!=Char.ToLowerInvariant(b))return false;
        }
        return true;
    }


    const int DefinitionIndent=3;
    internal static int DefinitionStart(string line,bool unicodeWhitespace=false){
        int at=0;while(at<DefinitionIndent&&at<line.Length&&line[at]!='\t'&&DefinitionSpace(line[at],unicodeWhitespace))at++;
        return at;
    }
    internal static bool TryDefinition(string line,out string id,out string body,out bool note,bool unicodeWhitespace=false,bool includeLinkTitle=false){
        id=null;body=null;note=false;
        int at=DefinitionStart(line,unicodeWhitespace);
        int idStart,idEnd,colon,bodyStart,end;
        TargetRange target;
        if(!DefinitionAt(line,at,out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target,unicodeWhitespace))return false;
        if(includeLinkTitle&&!note&&target.HasTitle)end=target.TitleEnd+1;
        while(bodyStart<end&&DefinitionSpace(line[bodyStart],unicodeWhitespace))bodyStart++;
        id=line.Substring(idStart,idEnd-idStart);
        body=line.Substring(bodyStart,end-bodyStart);
        return true;
    }
    internal struct TargetRange {
        internal int DestinationStart, DestinationEnd, TitleStart, TitleEnd;
        internal bool Angle;
        internal bool HasTitle { get { return TitleStart>=0; } }
    }
    internal static bool DefinitionAt(string line,int at,out bool note,out int idStart,out int idEnd,out int colon,out int bodyStart,out int end,bool unicodeWhitespace=false){
        TargetRange target;
        return DefinitionAt(line,at,out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target,unicodeWhitespace);
    }
    internal static bool DefinitionAt(string line,int at,out bool note,out int idStart,out int idEnd,out int colon,out int bodyStart,out int end,out TargetRange target,bool unicodeWhitespace=false){
        note=false;idStart=idEnd=colon=bodyStart=end=0;
        target=new TargetRange {TitleStart=-1,TitleEnd=-1};
        if(line==null||at<0||at>=line.Length||line[at]!='['||at+1>=line.Length)return false;
        note=line[at+1]=='^';
        idStart=at+(note?2:1);
        int idBudget=129;
        int close=MarkdownLivePreview.ReferenceIdEnd(line,idStart,ref idBudget);
        if(close<=idStart||close+1>=line.Length||line[close+1]!=':')return false;
        idEnd=close;colon=close+1;bodyStart=close+2;
        if(note){end=line.Length;return MarkdownLivePreview.ValidFootnoteId(line,idStart,idEnd);}
        int first=idStart;
        while(first<idEnd&&Char.IsWhiteSpace(line[first]))first++;
        if(first==idEnd)return false;
        bool valid=ReadTargetRange(line,bodyStart,line.Length,unicodeWhitespace,true,out target);
        end=target.DestinationEnd+(target.Angle?1:0);
        return valid;
    }
    static bool DefinitionSpace(char c,bool unicodeWhitespace){return unicodeWhitespace?Char.IsWhiteSpace(c):Space(c);}

    internal static string DefinitionDestination(string line,string expectedId){
        int at=DefinitionStart(line);
        bool note;int idStart,idEnd,colon,bodyStart,end;
        TargetRange target;
        if(!DefinitionAt(line,at,out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target)||note||
            !String.Equals(ReferenceTable.LinkId(line.Substring(idStart,idEnd-idStart)),ReferenceTable.LinkId(expectedId),StringComparison.OrdinalIgnoreCase))return null;
        return target.DestinationEnd==target.DestinationStart?null:line.Substring(target.DestinationStart,target.DestinationEnd-target.DestinationStart);
    }

    static void DestinationRange(string value,int start,int stop,bool unicodeWhitespace,out int end,out bool angle){
        angle=false;
        if(start<stop&&value[start]=='<'){
            int gt=value.IndexOf('>',start+1,stop-start-1);
            if(gt>start&&(gt+1==stop||DefinitionSpace(value[gt+1],unicodeWhitespace))){end=gt+1;angle=true;return;}
        }
        end=start;
        while(end<stop&&!DefinitionSpace(value[end],unicodeWhitespace))end++;
    }

    static bool ReadTitleRange(string value,int at,int stop,bool strict,out int close){
        close=-1;
        char open=value[at],closing=open=='('?')':open;
        if(open!='('&&open!='\''&&open!='"')return false;
        for(int p=at+1;p<stop;p++){
            char c=value[p];
            if(c=='\\'&&p+1<stop&&(!strict||EscapablePunctuation.IndexOf(value[p+1])>=0)){p++;continue;}
            if(open=='('&&c=='(')return false;
            if(c==closing){close=p;return true;}
        }
        return false;
    }
    static bool TargetTailEnds(string value,int end,int stop,bool unicodeWhitespace){
        int tail=end,close;
        while(tail<stop&&DefinitionSpace(value[tail],unicodeWhitespace))tail++;
        if(tail==stop)return true;
        if(!ReadTitleRange(value,tail,stop,false,out close))return false;
        for(tail=close+1;tail<stop;tail++)if(!DefinitionSpace(value[tail],unicodeWhitespace))return false;
        return true;
    }
    static bool ReadTargetRange(string value,int start,int stop,bool unicodeWhitespace,bool strict,out TargetRange target){
        int at=start;
        while(at<stop&&DefinitionSpace(value[at],unicodeWhitespace))at++;
        int end;bool angle;
        DestinationRange(value,at,stop,unicodeWhitespace,out end,out angle);
        if(!strict&&at<stop&&(value[at]=='<'&&!angle||!TargetTailEnds(value,end,stop,unicodeWhitespace))){
            int length;
            MarkdownLivePreview.ImageDestinationRange(value,start,stop,out at,out length,out angle);
            end=at+length;
        }
        target=new TargetRange {DestinationStart=at+(angle?1:0),DestinationEnd=end-(angle?1:0),Angle=angle,TitleStart=-1,TitleEnd=-1};
        if(strict&&(at==stop||value[at]=='<'&&!angle))return false;
        int tail=end,close;
        while(tail<stop&&DefinitionSpace(value[tail],unicodeWhitespace))tail++;
        if(!strict&&at>start&&at<stop&&(value[at]=='"'||value[at]=='\'')&&ReadTitleRange(value,at,stop,false,out close)){
            int rest=close+1;
            while(rest<stop&&DefinitionSpace(value[rest],unicodeWhitespace))rest++;
            if(rest==stop){target.DestinationEnd=at;tail=at;}
        }
        if(tail==stop)return true;
        if(!ReadTitleRange(value,tail,stop,strict,out close))return !strict;
        if(strict)for(int p=close+1;p<stop;p++)if(!DefinitionSpace(value[p],unicodeWhitespace))return false;
        target.TitleStart=tail+1;target.TitleEnd=close;
        return true;
    }
    internal static TargetRange TargetRangeAt(string value,int start,int stop){
        TargetRange target;
        ReadTargetRange(value,start,stop,true,false,out target);
        return target;
    }
    internal static void TargetParts(string value,int start,int stop,out string address,out string title){
        TargetParts(value,TargetRangeAt(value,start,stop),out address,out title);
    }
    internal static void TargetParts(string value,TargetRange target,out string address,out string title){
        address=value.Substring(target.DestinationStart,target.DestinationEnd-target.DestinationStart);
        title=target.HasTitle?value.Substring(target.TitleStart,target.TitleEnd-target.TitleStart):"";
    }

    internal static bool InlineLinkAt(string value,int p,ref int budget,out bool image,out int labelStart,out int labelEnd,out int end){
        labelStart=0;labelEnd=0;end=0;
        image=value[p]=='!';
        int open=image?p+1:p;
        if(open>=value.Length||value[open]!='['||(image&&!MarkdownLivePreview.IsImageBang(value,open)))return false;
        int close,stop;
        if(!InlineTargetSuffix(value,open,image,ref budget,out close,out stop))return false;
        labelStart=open+1;labelEnd=close;end=stop;
        return true;
    }
    static bool InlineTargetSuffix(string value,int open,bool image,ref int budget,out int close,out int end){
        close=MarkdownLivePreview.InlineLinkLabelEnd(value,open,ref budget);
        end=0;
        if(close<0||close+1>=value.Length||value[close+1]!='('||(!image&&close<=open+1))return false;
        int stop=MarkdownLivePreview.InlineLinkTargetEnd(value,close+2,ref budget);
        if(stop<close+2||image&&stop==close+2)return false;
        end=stop+1;
        return true;
    }

    internal static bool TableDelimiter(string line){
        return MarkdownLivePreview.IsTableDelimiter(line);
    }
    internal static bool TableStart(string line,string delimiter){
        MarkdownLivePreview.TableShape shape;
        return MarkdownLivePreview.TryTableShape(line,delimiter,out shape);
    }

    internal static bool AtxHeading(string line,out int level,out string body){
        return MarkdownLivePreview.TryAtxHeading(line,out level,out body);
    }
    static bool QuoteLine(string line,int quoteDepth,out string body){
        body="";
        var quote=MarkdownLivePreview.QuoteMarkers(line,quoteDepth);
        if(quote.Depth==0)return false;
        body=line.Substring(quote.FirstBodyStart);
        return true;
    }
    internal static bool ListContentColumn(string line,out int content){
        MarkdownLivePreview.ListPrefix prefix;
        bool valid=MarkdownLivePreview.ReadList(line,out prefix);
        content=valid?prefix.Content:0;
        return valid;
    }

    static int LeadingColumns(string line){
        int column=0;
        for(int at=0;at<line.Length&&(line[at]==' '||line[at]=='\t');at++)column+=line[at]=='\t'?4:1;
        return column;
    }
    internal static bool ItemQuoteLine(string line,int content){
        var quote=MarkdownLivePreview.QuoteMarkers(line);
        MarkdownLivePreview.ListPrefix list;
        return quote.Depth>0&&LeadingColumns(line)>=content&&!MarkdownLivePreview.ReadList(line,quote.BodyStart,out list);
    }

    static string TrimAsciiSpace(string value){
        int start=0;
        int end=value.Length;
        while(start<end&&(Space(value[start])||value[start]=='\r'||value[start]=='\n'))start++;
        while(end>start&&(Space(value[end-1])||value[end-1]=='\r'||value[end-1]=='\n'))end--;
        return start==0&&end==value.Length?value:value.Substring(start,end-start);
    }

    internal static bool HasOpenTrailingCell(string line){
        var cells=MarkdownLivePreview.SplitCells(line);
        return cells.Count>0&&cells[cells.Count-1].End==line.Length;
    }
    internal static string[] Cells(string line){
        var cells=MarkdownLivePreview.SplitCells(line);
        var result=new string[cells.Count];
        for(int i=0;i<cells.Count;i++){
            var cell=cells[i];
            result[i]=UnescapeSingleCellPipes(line.Substring(cell.InnerStart,cell.InnerEnd-cell.InnerStart));
        }
        return result;
    }
    internal static void AppendCell(InlineRuns runs,string line,MarkdownLivePreview.Cell cell,bool strip,bool plain){
        int start=cell.InnerStart,end=cell.InnerEnd;
        while(start<end&&Char.IsWhiteSpace(line[start]))start++;
        while(end>start&&Char.IsWhiteSpace(line[end-1]))end--;
        runs.Append(line,start,end,strip,plain,line.IndexOf('\\',start,end-start)>=0);
    }
    internal const string EscapablePunctuation="!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
    internal const char EscapeLead='\uFDD0';
    internal static string ProtectEscapes(string value){
        if(String.IsNullOrEmpty(value))return value;
        bool hasBackslash=value.IndexOf('\\')>=0;
        bool hasTicks=value.IndexOf('`')>=0;
        bool scanCode=hasTicks||value.IndexOf('<')>=0;
        if(!hasBackslash&&!(scanCode&&value.IndexOf('[')>=0)&&value.IndexOf(EscapeLead)<0)return value;
        StringBuilder result=null;
        int copied=0;
        int lineStart=0,lineEnd=-1,budget=0,linkBudget=0,opaqueEnd=0,labelEnd=-1,suffixEnd=0,htmlOpaqueEnd=0;
        string linkLine=null;
        Stack<KeyValuePair<int,int>> enclosingLinks=null;
        InlineHtml.Tag rawClose=null;
        for(int i=0;i<value.Length;i++){
            if(scanCode&&i>lineEnd){
                lineEnd=value.IndexOf('\n',i);
                if(lineEnd<0)lineEnd=value.Length;
                budget=linkBudget=(lineEnd-i)*4;
                lineStart=i;linkLine=null;
                labelEnd=-1;
                if(enclosingLinks!=null)enclosingLinks.Clear();
            }
            if(rawClose!=null&&i==opaqueEnd){
                AppendCodeLiteral(ref result,value,i,rawClose.Start,ref copied);
                i=rawClose.End-1;rawClose=null;
                continue;
            }
            if(i==labelEnd){
                opaqueEnd=Math.Max(opaqueEnd,suffixEnd);labelEnd=-1;
                if(enclosingLinks!=null&&enclosingLinks.Count>0){
                    var enclosing=enclosingLinks.Pop();labelEnd=enclosing.Key;suffixEnd=enclosing.Value;
                }
            }
            char c=value[i];
            if(c==EscapeLead){
                if(result==null)result=new StringBuilder(value.Length+4);
                result.Append(value,copied,i-copied).Append(EscapeLead).Append(EscapeLead);copied=i+1;continue;
            }
            if(i>=htmlOpaqueEnd&&c=='\\'&&i+1<value.Length){
                int index=EscapablePunctuation.IndexOf(value[i+1]);
                if(index>=0){
                    if(result==null)result=new StringBuilder(value.Length+4);
                    result.Append(value,copied,i-copied).Append(EscapeLead).Append((char)(0xE000+index));
                    i++;copied=i+1;continue;
                }
            }
            if(scanCode&&i>=opaqueEnd){
                if(c=='<'){
                    opaqueEnd=CommentEnd(value,i);
                    if(opaqueEnd<0)opaqueEnd=AutolinkEnd(value,i);
                    if(opaqueEnd>=0)htmlOpaqueEnd=opaqueEnd;
                    if(opaqueEnd<0){
                        InlineHtml.Tag tag=InlineHtml.Read(value,i);
                        if(tag!=null){
                            opaqueEnd=tag.End;
                            htmlOpaqueEnd=tag.End;
                            if(!tag.Closing&&(InlineHtml.Code(tag.Name)||tag.Name=="pre"))
                                rawClose=InlineHtml.RawClose(value,tag,labelEnd>=0?labelEnd:lineEnd,ref budget);
                        }
                    }
                    while(opaqueEnd>i&&labelEnd>=0&&labelEnd<opaqueEnd){
                        labelEnd=-1;
                        if(enclosingLinks!=null&&enclosingLinks.Count>0){
                            var enclosing=enclosingLinks.Pop();labelEnd=enclosing.Key;suffixEnd=enclosing.Value;
                        }
                    }
                }else if(c=='['&&linkBudget>0){
                    if(linkLine==null)linkLine=lineStart==0&&lineEnd==value.Length?value:value.Substring(lineStart,lineEnd-lineStart);
                    int open=i-lineStart,close,end;
                    bool image=MarkdownLivePreview.IsImageBang(value,i);
                    if(InlineTargetSuffix(linkLine,open,image,ref linkBudget,out close,out end)&&(labelEnd<0||end+lineStart<=labelEnd)){
                        if(labelEnd>=0){
                            if(enclosingLinks==null)enclosingLinks=new Stack<KeyValuePair<int,int>>();
                            enclosingLinks.Push(new KeyValuePair<int,int>(labelEnd,suffixEnd));
                        }
                        labelEnd=lineStart+close;suffixEnd=lineStart+end;
                    }
                }else if(c=='`'&&budget>0){
                    int limit=labelEnd>=0?labelEnd:lineEnd;
                    int openEnd=i+1;
                    while(openEnd<limit&&value[openEnd]=='`')openEnd++;
                    int ticks=openEnd-i;
                    int close=CodeClose(value,openEnd,ticks,ref budget,limit);
                    if(close>=0){
                        AppendCodeLiteral(ref result,value,openEnd,close,ref copied);
                        i=close+ticks-1;
                    }else{
                        if(budget!=0)AppendCodeLiteral(ref result,value,i,openEnd,ref copied);
                        i=openEnd-1;
                    }
                    continue;
                }
            }
        }
        return result==null?value:result.Append(value,copied,value.Length-copied).ToString();
    }
    internal static bool SingleLineHtmlBlock(string value,out InlineHtml.Tag open){
        return InlineHtml.SingleLineBlock(value,out open);
    }
    internal static bool SingleLineHtmlBlockForOutput(string line,out InlineHtml.Tag open){
        if(!SingleLineHtmlBlock(line,out open))return false;
        return !(open!=null&&open.Name=="picture"&&InlineHtml.PictureImage(InlineHtml.Parse(line),open)!=null);
    }
    internal static string HtmlCodeText(string value,string name){
        string literal=RestoreCodeEscapes(value);
        return name=="pre"?literal:DecodeEntities(literal);
    }
    static void AppendCodeLiteral(ref StringBuilder result,string value,int start,int end,ref int copied){
        for(int i=start;i<end;i++){
            char c=value[i];
            if(c>'~'&&c!=EscapeLead)continue;
            int index=EscapablePunctuation.IndexOf(c);
            if(index<0&&c!=EscapeLead)continue;
            if(result==null)result=new StringBuilder(value.Length+4);
            result.Append(value,copied,i-copied).Append(EscapeLead).Append(index<0?EscapeLead:(char)(0xE020+index));
            copied=i+1;
        }
    }
    internal static string RestoreEscapes(string value){return RestoreEscapeMarks(value,false);}
    internal static string DecodeLiteral(string markdown){return RestoreEscapes(DecodeEntities(ProtectEscapes(markdown)));}
    internal static string NormalizeInlineText(string value){return RestoreEscapes(EmojiText(DecodeEntities(value)));}
    internal static string RestoreCodeEscapes(string value){return RestoreEscapeMarks(value,true);}
    static string RestoreEscapeMarks(string value,bool code){
        if(String.IsNullOrEmpty(value)||value.IndexOf(EscapeLead)<0)return value;
        var result=new StringBuilder(value.Length+8);
        for(int i=0;i<value.Length;i++){
            char c=value[i];
            if(c==EscapeLead&&i+1<value.Length){
                char next=value[i+1];
                if(next==EscapeLead){result.Append(EscapeLead);i++;continue;}
                if(next>=0xE000&&next<=0xE01F){
                    if(code)result.Append('\\');
                    result.Append(EscapablePunctuation[next-0xE000]);
                    i++;
                    continue;
                }
                if(next>=0xE020&&next<=0xE03F){
                    result.Append(EscapablePunctuation[next-0xE020]);
                    i++;
                    continue;
                }
            }
            result.Append(c);
        }
        return result.ToString();
    }
    internal static bool PipeEscaped(string value,int at){
        int count=0;for(int i=at-1;i>=0&&value[i]=='\\';i--)count++;
        return (count&1)==1;
    }
    internal static int CodeClose(string value,int start,int count,ref int budget,int limit=Int32.MaxValue){
        int at=start,end=Math.Min(value.Length,limit);
        while(at<end&&budget>0){
            if(value[at]!='`'){at++;budget--;continue;}
            int first=at;
            while(at<end&&value[at]=='`'&&budget>0){at++;budget--;}
            if(at-first==count&&(at==end||value[at]!='`'))return first;
        }
        return -1;
    }
    internal sealed class HtmlLiItem{internal InlineHtml.Tag Tag;internal string Body;internal bool Closed;}
    internal static int TrailingLiClose(string line){
        if(line==null)return -1;
        int end=line.Length;while(end>0&&(line[end-1]==' '||line[end-1]=='\t'))end--;
        int at=end-5;
        if(at<0||String.Compare(line,at,"</li>",0,5,StringComparison.OrdinalIgnoreCase)!=0)return -1;
        int budget=line.Length*4;
        var mathScan=new MathRender.InlineMathScan();
        int p=0;
        while(p<at){
            char c=line[p];
            if(c=='\\'){p+=2;continue;}
            if(c=='`'){
                int run=1;while(p+run<line.Length&&line[p+run]=='`')run++;
                int close=CodeClose(line,p+run,run,ref budget);
                if(close>=at)return -1;
                p=close>=0?close+run:p+run;continue;
            }
            if(c=='$'&&p+1<line.Length&&line[p+1]!='$'){
                int math=MathRender.InlineEnd(line,p,ref budget,ref mathScan);
                if(math>p+1){if(math>=at)return -1;p=math+1;continue;}
            }
            if(c=='<'){int comment=CommentEnd(line,p);if(comment>p){if(comment>at)return -1;p=comment;continue;}}
            p++;
        }
        return p==at?at:-1;
    }
    internal static List<HtmlLiItem> HtmlLiItems(string line){
        int p;InlineHtml.Tag first=InlineHtml.LeadingBlockTag(line,out p);
        if(first==null||first.Closing||first.Name!="li")return null;
        var matched=InlineHtml.Parse(line);var items=new List<HtmlLiItem>();
        while(p<line.Length){
            InlineHtml.Tag tag;
            if(matched.TryGetValue(p,out tag)&&!tag.Closing&&tag.Name=="li"&&tag.CloseStart>=tag.End){
                items.Add(new HtmlLiItem{Tag=tag,Body=line.Substring(tag.End,tag.CloseStart-tag.End),Closed=true});
                p=tag.CloseEnd;
            }else{
                tag=InlineHtml.Read(line,p);
                if(tag==null||tag.Closing||tag.Name!="li")return null;
                string rest=line.Substring(tag.End).TrimStart(' ','\t');
                int close=TrailingLiClose(rest);
                if(close>=0)rest=rest.Substring(0,close);
                items.Add(new HtmlLiItem{Tag=tag,Body=WhiteOnly(rest,0)?null:rest,Closed=close>=0});
                return items;
            }
            while(p<line.Length){
                if(line[p]==' '||line[p]=='\t'){p++;continue;}
                int comment=CommentEnd(line,p);
                if(comment>p){p=comment;continue;}
                break;
            }
        }
        return items;
    }
    static int TrimEndNewlines(StringBuilder value){
        int length=value.Length;
        while(length>0&&(value[length-1]=='\r'||value[length-1]=='\n'))length--;
        return length;
    }
    static void Render(string[] lines,ReferenceTable references,StringBuilder result,InlineRuns runs,int frontMatter=0,int quoteDepth=0,int lineOffset=0,List<string> headings=null){
        string toc=null;
        var blockState=new MarkdownLivePreview.BlockState();
        int stepped=-1,htmlListDepth=0;
        for(int i=0;i<lines.Length;i++){
            string line=lines[i];
            if(stepped+1<i)blockState=MarkdownLivePreview.AdvanceBlocks(lines,stepped+1,i-1,frontMatter,blockState);
            MarkdownLivePreview.LineBlockInfo block;
            blockState=MarkdownLivePreview.StepOutputBlock(lines,i,frontMatter,blockState,out block);
            stepped=i;
            if(i<frontMatter){result.Append(line).Append('\n');continue;}
            if(line.Length==0&&!block.IsVerbatim){result.Append('\n');continue;}
            if(block.InMath){
                string formula;
                if(block.Before.Math>0&&block.After.Math>0)result.Append(line).Append('\n');
                else if(MarkdownLivePreview.TryOneLineMath(block,out formula))result.Append(formula).Append('\n');
                continue;
            }
            if(quoteDepth==0&&block.InHtmlTable&&block.Before.HtmlTable==0){
                int close=block.After.HtmlTableOne?i:i+block.After.HtmlTable;
                string source=HtmlTableModel.JoinSource(lines,i,close);
                HtmlTableModel table=source==null?null:HtmlTableModel.Parse(source);
                if(table!=null){
                    if(table.Caption!=null&&table.Caption.Length>0)result.Append(HtmlTableModel.RunsPlainText(table.Caption)).Append('\n');
                    foreach(var row in table.Rows){
                        int tabs=0;
                        for(int c=0;c<row.Cells.Length;c++){
                            for(;tabs<row.Cells[c].Col;tabs++)result.Append('\t');
                            result.Append(HtmlTableModel.RunsPlainText(row.Cells[c].Runs).Replace('\n',' '));
                        }
                        result.Append('\n');
                    }
                    i=close;continue;
                }
            }
            MarkdownLivePreview.OutputCodeRange code;
            MarkdownLivePreview.BlockState afterCode;
            if(MarkdownLivePreview.TryOutputCodeRange(lines,i,frontMatter,block,out code,out afterCode)){
                if(code.Start.Fence||code.Start.Single||code.BodyEnd>code.BodyFirst)result.Append(code.Body(lines)).Append('\n');
                blockState=afterCode;stepped=i=code.Last;
                continue;
            }
            int htmlTagStart;
            InlineHtml.Tag htmlBlockTag=InlineHtml.BlockTagLine(line,out htmlTagStart);
            if(htmlBlockTag!=null){
                if(htmlBlockTag.Name=="ul"||htmlBlockTag.Name=="ol"){
                    if(htmlBlockTag.Closing){if(htmlListDepth>0)htmlListDepth--;}
                    else htmlListDepth++;
                }
                continue;
            }
            InlineHtml.Tag detTag,sumTag;
            if(InlineHtml.DetailsSummaryLine(line,out detTag,out sumTag)){
                runs.Append(line,sumTag.End,sumTag.CloseStart);
                result.Append('\n');
                continue;
            }
            InlineHtml.Tag htmlOpen;
            if(SingleLineHtmlBlockForOutput(line,out htmlOpen)){
                runs.Append(line,htmlOpen.End,htmlOpen.CloseStart);
                result.Append('\n');
                continue;
            }
            var liItems=HtmlLiItems(line);
            if(liItems!=null){
                foreach(var item in liItems){if(item.Body!=null)runs.Append(item.Body);result.Append('\n');}
                continue;
            }
            bool liClosed=false;
            if(htmlListDepth>0&&block.Before.Fence=='\0'&&block.Before.Math==0&&block.Before.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(block.Before)){
                int liClose=TrailingLiClose(line);
                if(liClose>=0){
                    line=line.Substring(0,liClose);
                    if(WhiteOnly(line,0))continue;
                    liClosed=true;
                }
            }
            if(WhiteOnly(line,0)){result.Append('\n');continue;}
            bool bracket=references!=null&&line.IndexOf('[')>=0;
            if(bracket&&quoteDepth==0&&MarkdownLivePreview.IsTocAt(block)){
                if(toc==null&&headings!=null)toc=MainWindow.PlainToc(headings,references);
                if(toc==null){
                    var titles=new StringBuilder();
                    foreach(var entry in MainWindow.ScanTocEntries(String.Join("\n",lines)))titles.Append(entry.Title??"").Append('\n');
                    toc=titles.ToString();
                }
                result.Append(toc);
                continue;
            }
            string definitionId,definitionBody;bool note;
            if(bracket&&ReferenceTable.CanDefine(block,quoteDepth)&&TryDefinition(line,out definitionId,out definitionBody,out note)&&
               (note?references.OwnedNoteNumber(definitionId,lineOffset+i,quoteDepth)>0:references.OwnsLink(definitionId,lineOffset+i,quoteDepth))){
                int definitionLine=lineOffset+i;
                ReferenceTable.FootnoteBodyRange noteRange;
                if(note&&ReferenceTable.TryFootnoteBodyRange(lines,i,block,out noteRange)){
                    var body=new StringBuilder(definitionBody);
                    while(i+1<noteRange.EndLineExclusive){
                        string continuation=lines[++i];
                        int start=ReferenceTable.FootnoteContinuationStart(continuation);
                        body.Append('\n').Append(continuation,start,continuation.Length-start);
                    }
                    int number=references.OwnedNoteNumber(definitionId,definitionLine,quoteDepth);
                    if(number>0)result.Append(number).Append(". ");
                    else result.Append("[^").Append(definitionId).Append("]: ");
                    runs.Append(body.ToString());
                }
                if(note)result.Append('\n');
                continue;
            }
            if(block.InTable&&block.After.TableHeader){
                int columns=AppendRow(result,line,runs);
                blockState=MarkdownLivePreview.StepOutputBlock(lines,++i,frontMatter,blockState,out block);
                stepped=i;
                while(i+1<lines.Length){
                    MarkdownLivePreview.LineBlockInfo row;
                    var next=MarkdownLivePreview.StepOutputBlock(lines,i+1,frontMatter,blockState,out row);
                    if(!MarkdownLivePreview.IsTableRowStateAt(row))break;
                    blockState=next;stepped=++i;
                    AppendRow(result,lines[i],runs,columns);
                }
                continue;
            }
            MarkdownLivePreview.HeadingRange heading;
            MarkdownLivePreview.LineBlockInfo underline;
            bool hasHeading=MarkdownLivePreview.TryOutputHeading(liClosed?new[]{line}:lines,liClosed?0:i,frontMatter,block,out heading,out underline);
            MarkdownLivePreview.ListPrefix list;
            bool isItem=MarkdownLivePreview.TryOutputListItem(line,block,out list);
            if(hasHeading&&!isItem){
                string body=heading.Body(line);
                if(MarkdownLivePreview.OutputHeadingOwner(block,underline)!=null){
                    int lead=underline.StateKnown?heading.BodyStart:heading.OpenStart;
                    if(lead>0)body=line.Substring(0,lead)+body;
                }
                runs.Append(body,heading.BodyEnd==line.Length);
                result.Append('\n');
                if(underline.StateKnown){blockState=underline.After;stepped=++i;}
                continue;
            }
            if(MarkdownLivePreview.IsOutputThematicBreak(line,block))continue;
            string quoteBody;
            if(QuoteLine(line,quoteDepth,out quoteBody)){
                var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(block);
                bool quoteClosedLi;
                string body=liClosed?quoteBody:MarkdownLivePreview.CollectQuoteRun(lines,frontMatter,quoteDepth,itemOwner,quoteBody,false,ref i,ref blockState,htmlListDepth>0,out quoteClosedLi);
                stepped=i;
                RenderQuote(body,references,result,runs,quoteDepth+1);
                continue;
            }
            if(isItem){
                var item=block.After.List;
                string marker=list.Task?(list.Checked?"☑ ":"☐ "):list.Ordered?item.Number+". ":"- ";
                result.Append(' ',item.Depth*2).Append(marker);
                string firstQuote;
                if(line.IndexOf('>',list.Body)>=0&&QuoteLine(line.Substring(list.Body),quoteDepth,out firstQuote)){
                    var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(block);
                    bool quoteClosedLi;
                    string itemQuote=liClosed?firstQuote:MarkdownLivePreview.CollectQuoteRun(lines,frontMatter,quoteDepth,itemOwner,firstQuote,true,ref i,ref blockState,htmlListDepth>0,out quoteClosedLi);
                    stepped=i;
                    RenderQuote(itemQuote,references,result,runs,quoteDepth+1);
                }else{
                    if(hasHeading)runs.Append(line,heading.BodyStart,heading.BodyEnd,heading.BodyEnd==line.Length);
                    else runs.Append(line,list.Body,line.Length);
                    result.Append('\n');
                }
                continue;
            }
            runs.Append(line);
            result.Append('\n');
        }
    }
    internal static string[] InlineLines(string value,int start){
        int count=1;
        for(int p=value.IndexOf('\n',start);p>=0;p=value.IndexOf('\n',p+1))count++;
        var lines=new string[count];
        for(int i=0;i<count-1;i++){
            int end=value.IndexOf('\n',start);
            lines[i]=value.Substring(start,end-start);start=end+1;
        }
        lines[count-1]=value.Substring(start);
        return lines;
    }
    static void RenderQuote(string text,ReferenceTable references,StringBuilder result,InlineRuns runs,int quoteDepth){
        int newline=text.IndexOf('\n');
        string first=newline<0?text:text.Substring(0,newline);
        int alertEnd,alertTitle;string alertWord;
        AlertKind alert=AlertMarker(first,0,out alertEnd,out alertTitle,out alertWord);
        if(alert!=AlertKind.None){
            if(alertTitle<first.Length)runs.Append(first.Substring(alertTitle).TrimEnd(' ','\t'));
            else result.Append(AlertDefaultTitle(alert,alertWord));
            result.Append('\n');
            if(newline>=0)Render(InlineLines(text,newline+1),references,result,runs,0,quoteDepth);
        }else Render(InlineLines(text,0),references,result,runs,0,quoteDepth);
    }

    static int AppendRow(StringBuilder result,string line,InlineRuns runs,int columns=-1){
        var cells=runs.RowCells(line);
        if(columns<0)columns=cells.Count;
        for(int c=0;c<columns;c++){
            if(c>0)result.Append('\t');
            if(c>=cells.Count)continue;
            var cell=cells[c];
            AppendCell(runs,line,cell,c==cells.Count-1&&cell.End==line.Length,true);
        }
        result.Append('\n');
        return columns;
    }

    internal struct PreparedInline {
        internal string Value;
        internal int Limit;
    }
    const int Markup=1,Normalize=2,Encode=4,LinkBoundary=8;
    static readonly byte[] InlineClasses=CreateInlineClasses();
    static byte[] CreateInlineClasses(){
        var classes=new byte[128];
        foreach(char c in "\\`<*_~$=^[\n")classes[c]|=Markup;
        foreach(char c in "&:")classes[c]|=Normalize;
        foreach(char c in "\0<>&\n")classes[c]|=Encode;
        classes['!']=classes[']']=classes['\r']=LinkBoundary;
        return classes;
    }
    static int Special(string text,int start,int end,int mask){
        byte[] classes=InlineClasses;
        for(int i=start;i<end;i++){
            char c=text[i];
            if(c<classes.Length?(classes[c]&mask)!=0:c==EscapeLead)return i;
        }
        return end;
    }
    internal static bool LiteralSpan(string text,int start,int end){
        return Special(text,start,end,Markup|Normalize|Encode)==end;
    }
    internal struct InlineKey {
        internal readonly string Source;
        internal readonly int Start,Length,Prefix;
        internal InlineKey(string value,int start,int end,int first){
            Source=value;Start=start;Length=end-start;
            Prefix=first-start>DefinitionIndent&&value[first-1]<InlineClasses.Length?first-start:0;
        }
        internal bool Matches(InlineKey old){
            if(Length!=old.Length||Prefix!=old.Prefix||old.Source==null)return false;
            if(Prefix!=0){
                char a=Source[Start+Prefix-1],b=old.Source[old.Start+Prefix-1];
                if(a!=b&&!(a>='0'&&a<='9'&&b>='0'&&b<='9'))return false;
            }
            return String.CompareOrdinal(Source,Start+Prefix,old.Source,old.Start+Prefix,Length-Prefix)==0;
        }
        internal int Slot(int count){
            uint hash=(uint)Length;
            for(int i=Start+Prefix,end=Start+Length;i<end;i++)hash=unchecked(hash*31u+Source[i]);
            return (int)(hash%(uint)count);
        }
    }
    internal static InlineKey InlineSource(string value,out bool literal){
        int first=Special(value,0,value.Length,Markup|Normalize|Encode|LinkBoundary);
        literal=first==value.Length;
        return new InlineKey(value,0,value.Length,first);
    }
    static bool SimpleInline(StringBuilder result,string text,int start,int end,int first,string imageLabel){
        int copied=start;
        for(int i=first;i<end;i=Special(text,i,end,Markup|Normalize|Encode|LinkBoundary)){
            char c=text[i];
            if(c==']'||c=='>'||c=='!'&&(i+1==end||text[i+1]!='[')||
                c==':'&&(i+1==end||!EmojiShortcodes.IsNameChar(text[i+1]))||
                c=='_'&&i>start&&i+1<end&&Char.IsLetterOrDigit(text[i-1])&&Char.IsLetterOrDigit(text[i+1])||
                (c=='='||c=='~')&&(i+1==end||text[i+1]!=c)){i++;continue;}
            if(c=='['||c=='!'){
                int budget=end-i,body,close,stop;bool image;
                if(!InlineLinkAt(text,i,ref budget,out image,out body,out close,out stop)||stop>end||
                    !LiteralSpan(text,body,close)||text.IndexOf('\\',close,stop-close)>=0||
                    text.IndexOf(EscapeLead,close,stop-close)>=0||text.IndexOf('`',close,stop-close)>=0)return false;
                result.Append(text,copied,i-copied);
                if(image)result.Append(imageLabel);
                result.Append(text,body,close-body);
                if(image)result.Append(']');
                copied=i=stop;continue;
            }
            if(c!='*'&&c!='_'&&c!='`'&&c!='~'&&c!='=')return false;
            int width=i+1<end&&text[i+1]==c?2:1;
            if(c=='`'&&width!=1)return false;
            int from=i+width,to=text.IndexOf(c,from,end-from);
            if(to<=from||to+width>end||width==2&&text[to+1]!=c||to+width<end&&text[to+width]==c)return false;
            if(c=='`'){
                if(text[from]==' '||text[to-1]==' '||text.IndexOf(EscapeLead,from,to-from)>=0||
                    text.IndexOf('\\',from,to-from)>=0||text.IndexOf('\n',from,to-from)>=0)return false;
            }else if(!LiteralSpan(text,from,to)||!Char.IsLetterOrDigit(text[from])||!Char.IsLetterOrDigit(text[to-1])||
                i>start&&!Space(text[i-1])||to+width<end&&!Space(text[to+width])&&".,;!?".IndexOf(text[to+width])<0)return false;
            result.Append(text,copied,i-copied).Append(text,from,to-from);
            copied=i=to+width;
        }
        result.Append(text,copied,end-copied);
        return true;
    }
    internal sealed class InlineRuns {
        internal string PlainImageLabel;
        sealed class Field {
            internal int Start,End;
            internal string Before;
            internal Action Emit;
            internal Field Next;
        }
        struct Run {
            internal InlineKey Key;
            internal string Tail;
            internal int Output,End;
            internal bool Strip,Cell,Unescape;
            internal Field Fields;
            internal bool Matches(InlineKey key,bool strip,bool cell,bool unescape){
                return Strip==strip&&Cell==cell&&Unescape==unescape&&key.Matches(Key);
            }
        }
        readonly StringBuilder result;
        readonly Action<string,bool> render;
        readonly bool reuse,html;
        List<int> pipes;
        Run[] runs;
        int recent,capacity;
        Field firstField,lastField;
        bool changed;
        internal InlineRuns(StringBuilder result,Action<string,bool> render,bool reuse):this(result,render,reuse,false){}
        internal InlineRuns(StringBuilder result,Action<string,bool> render,bool reuse,bool html){
            this.result=result;this.render=render;this.reuse=reuse;this.html=html;
        }
        internal List<MarkdownLivePreview.Cell> RowCells(string line){
            if(pipes==null)pipes=new List<int>();
            return MarkdownLivePreview.SplitCells(line,pipes,null);
        }
        internal void SideEffect(){changed=true;}
        internal void Dynamic(Action emit){
            if(changed){emit();return;}
            var field=new Field {Start=result.Length,Emit=emit};
            if(lastField==null)firstField=field;else lastField.Next=field;
            lastField=field;
            emit();
            field.End=result.Length;
        }
        void Replay(InlineKey key,ref Run run){
            if(key.Prefix!=0)result.Append(key.Source,key.Start,key.Prefix);
            int from=run.Output;
            for(Field field=run.Fields;field!=null;field=field.Next){
                if(field.Before==null)field.Before=result.ToString(from,field.Start-from);
                result.Append(field.Before);
                field.Emit();
                from=field.End;
            }
            if(run.Tail==null)run.Tail=result.ToString(from,run.End-from);
            result.Append(run.Tail);
        }
        internal void Append(string value,bool strip=true,bool cell=false){Append(value,0,value.Length,strip,cell);}
        internal void Append(string value,int start,int end,bool strip=true,bool cell=false){
            Append(value,start,end,strip,cell,false);
        }
        internal void Append(string value,int start,int end,bool strip,bool cell,bool unescape){
            int first=Special(value,start,end,Markup|Normalize|Encode|LinkBoundary),length=end-start;
            if(first==end){result.Append(value,start,length);return;}
            if(first==start&&value[start]=='`'&&length>2&&length<=MarkdownLivePreview.ParseLimit&&
               value[end-1]=='`'&&value[start+1]!=' '&&value[end-2]!=' '&&LiteralSpan(value,start+1,end-1)){
                if(html)result.Append("<code>");
                result.Append(value,start+1,length-2);
                if(html)result.Append("</code>");
                return;
            }
            int slot=-1;
            InlineKey key=new InlineKey();
            if(reuse&&length<=MarkdownLivePreview.ParseLimit){
                key=new InlineKey(value,start,end,first);
                if(runs==null){
                    capacity=Math.Max(1,(int)Math.Sqrt(result.Capacity));
                    runs=new Run[Math.Min(InlineClasses.Length,capacity)];
                }else if(runs[recent].Matches(key,strip,cell,unescape)){
                    Replay(key,ref runs[recent]);return;
                }
                slot=key.Slot(runs.Length);
                if(runs[slot].Matches(key,strip,cell,unescape)){
                    recent=slot;Replay(key,ref runs[slot]);return;
                }
                if(runs[slot].Key.Source!=null&&runs.Length<capacity){
                    var larger=new Run[capacity];
                    foreach(var stored in runs)if(stored.Key.Source!=null)larger[stored.Key.Slot(capacity)]=stored;
                    runs=larger;recent=0;slot=key.Slot(capacity);
                }
            }
            int output=result.Length;
            changed=slot<0;
            firstField=lastField=null;
            if(PlainImageLabel==null||unescape||length>MarkdownLivePreview.ParseLimit||
                !SimpleInline(result,value,start,end,first,PlainImageLabel)){
                result.Length=output;
                string source=start==0&&end==value.Length?value:value.Substring(start,length);
                render(unescape?UnescapeSingleCellPipes(source):source,strip);
            }
            if(cell){
                while(result.Length>output&&result[result.Length-1]=='\n')result.Length--;
                if(result.Length>output)result.Replace('\n',' ',output,result.Length-output);
            }
            if(!changed){
                recent=slot;
                runs[slot]=new Run {Key=key,Strip=strip,Cell=cell,Unescape=unescape,Output=output+key.Prefix,End=result.Length,Fields=firstField};
            }
        }
    }
    internal static string[] SplitLongInlineLines(string value,int limit){
        return value.Length>limit&&value.IndexOf('\n')>=0?InlineLines(value,0):null;
    }
    static bool HasInlineSyntax(string value,ReferenceTable references){
        bool bracket=false;
        for(int i=0;i<value.Length;i++){
            switch(value[i]){
                case '[':
                    if(references!=null)return true;
                    bracket=true;break;
                case '\\':case '`':case '<':case '*':case '_':case '~':case '$':
                case '=':case '^':case EscapeLead:case '\n':return true;
            }
        }
        return bracket&&value.IndexOf('(')>=0;
    }
    internal static PreparedInline PrepareInlinePart(string value,ReferenceTable references,IReadOnlyDictionary<string,string> documentLinks,bool stripLineEnd){
        var copyReferences=references as CopyReferenceTable;
        if(copyReferences!=null)documentLinks=copyReferences.DocumentLinks;
        string expanded=ExpandReferences(value,references,documentLinks:documentLinks);
        string encoded=ProtectEscapes(expanded);
        if(stripLineEnd&&encoded.Length>0&&encoded[encoded.Length-1]=='\\')encoded=encoded.Substring(0,encoded.Length-1);
        long limit=(long)MarkdownLivePreview.ParseLimit+encoded.Length-value.Length;
        return new PreparedInline {Value=encoded,Limit=(int)Math.Max(0,Math.Min(Int32.MaxValue,limit))};
    }
    internal static PreparedInline[] PrepareInline(string value,ReferenceTable references,IReadOnlyDictionary<string,string> documentLinks=null,bool stripLineEnd=true){
        string[] originals=SplitLongInlineLines(value,MarkdownLivePreview.ParseLimit);
        if(originals==null)return new[]{PrepareInlinePart(value,references,documentLinks,stripLineEnd)};
        var prepared=new PreparedInline[originals.Length];
        for(int i=0;i<originals.Length;i++)
            prepared[i]=PrepareInlinePart(originals[i],references,documentLinks,stripLineEnd||i<originals.Length-1);
        return prepared;
    }
    static void AppendInline(StringBuilder result,string value,ReferenceTable references,string imageLabel,Func<string,string> normalize,bool stripLineEnd=true){
        if(!HasInlineSyntax(value,references)){result.Append(normalize(value));return;}
        AppendPreparedInline(result,value,references,imageLabel,normalize,stripLineEnd);
    }
    static void AppendPreparedInline(StringBuilder result,string value,ReferenceTable references,string imageLabel,Func<string,string> normalize,bool stripLineEnd){
        int newline=value.Length>MarkdownLivePreview.ParseLimit?value.IndexOf('\n'):-1;
        int depth=newline<0?0:1;
        for(int at=0;;){
            if(at>0)result.Append('\n');
            string original=depth==0?value:value.Substring(at,(newline<0?value.Length:newline)-at);
            var part=PrepareInlinePart(original,references,null,stripLineEnd||newline>=0);
            Inline(result,part.Value,references,imageLabel,depth,part.Limit,normalize);
            if(newline<0)break;
            at=newline+1;
            newline=value.IndexOf('\n',at);
        }
    }
    static void AppendNormalized(StringBuilder result,string value,int start,int end,Func<string,string> normalize){
        if(Special(value,start,end,Normalize)==end)result.Append(value,start,end-start);
        else result.Append(normalize(value.Substring(start,end-start)));
    }
    static void AppendNested(StringBuilder result,string value,int start,int end,ReferenceTable references,string imageLabel,int depth,int limit,Func<string,string> normalize){
        if(LiteralSpan(value,start,end))result.Append(value,start,end-start);
        else Inline(result,value.Substring(start,end-start),references,imageLabel,depth+1,limit,normalize);
    }
    static void Inline(StringBuilder result,string value,ReferenceTable references,string imageLabel,int depth,int limit,Func<string,string> normalize){
        if(depth>MaxInlineDepth){result.Append(normalize(value));return;}
        if(depth==0&&value.IndexOf('\n')>=0)value=value.Replace("\\\n","\n");
        int newline=value.Length>limit?value.IndexOf('\n'):-1;
        if(newline>=0){
            for(int start=0;;){
                if(start>0)result.Append('\n');
                Inline(result,value.Substring(start,(newline<0?value.Length:newline)-start),references,imageLabel,depth+1,limit,normalize);
                if(newline<0)break;
                start=newline+1;
                newline=value.IndexOf('\n',start);
            }
            return;
        }
        int at=0;
        foreach(var token in MarkdownLivePreview.InlineTokens(value,limit:limit)){
            if(token.Start<at||token.End<=token.Start)continue;
            if(token.Kind==MarkdownLivePreview.InlineTokenKind.HtmlLiteral||
                token.Kind==MarkdownLivePreview.InlineTokenKind.Reference)continue;
            if(token.Start>at)AppendNormalized(result,value,at,token.Start,normalize);
            int start=token.BodyStart,end=token.BodyEnd;
            switch(token.Kind){
                case MarkdownLivePreview.InlineTokenKind.Footnote:{
                    string id=RestoreEscapes(value.Substring(start,end-start));
                    if(references!=null&&references.Notes.ContainsKey(id))result.Append(references.Number(id));
                    else AppendNormalized(result,value,token.Start,token.End,normalize);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Math:
                    result.Append(RestoreCodeEscapes(value.Substring(token.Start,token.End-token.Start)));break;
                case MarkdownLivePreview.InlineTokenKind.Code:
                case MarkdownLivePreview.InlineTokenKind.Autolink:
                    if(value.IndexOf(EscapeLead,start,end-start)<0)result.Append(value,start,end-start);
                    else result.Append(RestoreCodeEscapes(value.Substring(start,end-start)));
                    break;
                case MarkdownLivePreview.InlineTokenKind.Image:
                    result.Append(imageLabel);
                    if(Special(value,start,end,Normalize)==end)result.Append(value,start,end-start);
                    else result.Append(RestoreEscapes(DecodeEntities(value.Substring(start,end-start))));
                    result.Append(']');break;
                case MarkdownLivePreview.InlineTokenKind.HtmlComment:break;
                case MarkdownLivePreview.InlineTokenKind.Html:
                    var tag=token.Tag;
                    if(tag==null||tag.Name=="br")result.Append('\n');
                    else if(tag.Name=="picture"||tag.Name=="img"){
                        var image=tag.Name=="picture"?InlineHtml.PictureImage(InlineHtml.Parse(value),tag):tag;
                        if(image!=null)result.Append(RestoreEscapes(InlineHtml.Attribute(value,image,"alt")));
                        else AppendNested(result,value,start,end,references,imageLabel,depth,limit,normalize);
                    }else if(InlineHtml.Code(tag.Name)||tag.Name=="pre")result.Append(HtmlCodeText(value.Substring(start,end-start),tag.Name));
                    else if(tag.Name!="wbr")AppendNested(result,value,start,end,references,imageLabel,depth,limit,normalize);
                    break;
                default:AppendNested(result,value,start,end,references,imageLabel,depth,limit,normalize);break;
            }
            at=token.End;
        }
        if(at<value.Length)AppendNormalized(result,value,at,value.Length,normalize);
    }

    internal static int TargetEnd(string value,int start){
        int budget=value.Length;
        return MarkdownLivePreview.InlineLinkTargetEnd(value,start,ref budget);
    }
    internal static int CommentEnd(string value,int start){
        if(start+4>value.Length||String.CompareOrdinal(value,start,"<!--",0,4)!=0)return -1;
        for(int i=start+4;i+2<value.Length&&value[i]!='\n';i++)
            if(value[i]=='-'&&value[i+1]=='-'&&value[i+2]=='>')return i+3;
        return -1;
    }
    internal static int AutolinkEnd(string value,int start){
        int p=start+1,limit=Math.Min(value.Length,start+2048);
        while(p<limit&&value[p]!='>'){
            char c=value[p];
            if(c==' '||c=='\t'||c=='<'||c=='\r'||c=='\n')return -1;
            p++;
        }
        if(p>=limit||value[p]!='>')return -1;
        string target=value.Substring(start+1,p-start-1);
        return IsAutolinkTarget(target)?p+1:-1;
    }
    static bool IsAutolinkTarget(string value){
        int colon=value.IndexOf(':');
        if(colon>0){
            if(colon<2||colon>32||colon+1>=value.Length)return false;
            for(int k=0;k<colon;k++){
                char c=value[k];
                bool alpha=c>='a'&&c<='z'||c>='A'&&c<='Z';
                if(k==0 ? !alpha : !(alpha||c>='0'&&c<='9'||c=='+'||c=='.'||c=='-'))return false;
            }
            return true;
        }
        int at=value.IndexOf('@');
        if(at<=0||at!=value.LastIndexOf('@')||at+1>=value.Length)return false;
        return value.IndexOf('.',at+1)>at+1;
    }
    internal static bool HighlightClose(string value,int p,out int end,out int contentEnd){
        end=0;contentEnd=0;
        if(p+2>=value.Length||Char.IsWhiteSpace(value[p+2]))return false;
        for(int scan=p+3;scan+1<value.Length;scan++){
            if(value[scan]=='\n')return false;
            if(value[scan]=='='&&value[scan+1]=='='&&!Char.IsWhiteSpace(value[scan-1])){contentEnd=scan;end=scan+2;return true;}
        }
        return false;
    }

    internal static int FindEntityEnd(string text,int ampPos,int limitEnd){
        int p=ampPos+1;
        if(p>=limitEnd)return -1;
        if(text[p]=='#'){
            p++;
            if(p<limitEnd&&(text[p]=='x'||text[p]=='X'))p++;
        }
        int limit=Math.Min(limitEnd,ampPos+64);
        while(p<limit){
            char c=text[p];
            if(c==';')return p;
            if(!HtmlTableModel.IsAsciiLetterOrDigit(c))return -1;
            p++;
        }
        return -1;
    }

    internal static string DecodeEntities(string value){
        StringBuilder result=null;
        int at=0;
        for(int p=value.IndexOf('&');p>=0;p=value.IndexOf('&',p+1)){
            int semicolon=FindEntityEnd(value,p,value.Length);
            if(semicolon<=p+1)continue;
            int count=semicolon+1-p;
            string decoded;
            if(count==5&&String.CompareOrdinal(value,p,"&amp;",0,count)==0)decoded="&";
            else if(count==4&&String.CompareOrdinal(value,p,"&lt;",0,count)==0)decoded="<";
            else if(count==4&&String.CompareOrdinal(value,p,"&gt;",0,count)==0)decoded=">";
            else if(count==6&&String.CompareOrdinal(value,p,"&quot;",0,count)==0)decoded="\"";
            else decoded=DecodeEntity(value.Substring(p,count));
            if(decoded==null)continue;
            if(result==null)result=new StringBuilder(value.Length);
            result.Append(value,at,p-at).Append(decoded);
            at=semicolon+1;p=semicolon;
        }
        if(result==null)return value;
        if(at<value.Length)result.Append(value,at,value.Length-at);
        return result.ToString();
    }
    internal static string DecodeEntity(string entity){
        if(entity.Length<4||entity[0]!='&'||entity[entity.Length-1]!=';')return null;
        if(entity[1]=='#'){
            bool hex=entity[2]=='x'||entity[2]=='X';
            int value;
            if(!Int32.TryParse(entity.Substring(hex?3:2,entity.Length-(hex?4:3)),hex?NumberStyles.HexNumber:NumberStyles.None,CultureInfo.InvariantCulture,out value))return null;
            if(value<=0||value>0x10FFFF||(value>=0xD800&&value<=0xDFFF))return null;
            return Char.ConvertFromUtf32(value);
        }
        if(String.Equals(entity,"&apos;",StringComparison.Ordinal))return "'";
        string decoded=WebUtility.HtmlDecode(entity);
        return decoded==entity?null:decoded;
    }

    internal static bool EmojiAt(string text,int start,out int end){
        string glyph;
        return ReadEmoji(text,start,out end,out glyph);
    }
    static bool ReadEmoji(string text,int start,out int end,out string glyph){
        glyph=null;
        end=start;
        if(text==null||start<0||start>=text.Length||text[start]!=':')return false;
        if(start>0&&!EmojiFlank(text[start-1]))return false;
        int p=start+1,nameStart=p;
        while(p<text.Length&&p-nameStart<64&&EmojiShortcodes.IsNameChar(text[p]))p++;
        if(p==nameStart||p>=text.Length||text[p]!=':')return false;
        if(p+1<text.Length&&!EmojiFlank(text[p+1]))return false;
        glyph=EmojiShortcodes.Lookup(text.Substring(nameStart,p-nameStart));
        if(glyph==null)return false;
        int run=start-1;
        while(run>=0&&start-run<256&&!Char.IsWhiteSpace(text[run]))run--;
        if(run<start-1&&text.IndexOf("://",run+1,start-run-1,StringComparison.Ordinal)>=0)return false;
        end=p+1;
        return true;
    }
    internal static bool NeedsEmojiColonEscape(string text,int start){
        if(text==null||start<0||start+2>=text.Length||text[start]!=':')return false;
        if(start>0&&!EmojiFlank(text[start-1])&&EscapablePunctuation.IndexOf(text[start-1])<0)return false;
        int p=start+1,nameStart=p;
        while(p<text.Length&&p-nameStart<64&&EmojiShortcodes.IsNameChar(text[p]))p++;
        if(p==nameStart||p>=text.Length||text[p]!=':')return false;
        if(p+1<text.Length&&!EmojiFlank(text[p+1])&&EscapablePunctuation.IndexOf(text[p+1])<0)return false;
        if(EmojiShortcodes.Lookup(text.Substring(nameStart,p-nameStart))==null)return false;
        int run=start-1;
        while(run>=0&&start-run<256&&!Char.IsWhiteSpace(text[run]))run--;
        if(run<start-1&&text.IndexOf("://",run+1,start-run-1,StringComparison.Ordinal)>=0)return false;
        return true;
    }
    static bool EmojiFlank(char c){
        return !(EmojiShortcodes.IsNameChar(c)||c==':'||c=='/');
    }
    internal static string EmojiText(string value){
        if(value==null)return null;
        StringBuilder result=null;int at=0;
        for(int p=value.IndexOf(':');p>=0;p=value.IndexOf(':',p+1)){
            int end;string glyph;
            if(!ReadEmoji(value,p,out end,out glyph))continue;
            if(result==null)result=new StringBuilder(value.Length+8);
            if(p>at)result.Append(value,at,p-at);
            result.Append(glyph);
            at=end;p=end-1;
        }
        if(result==null)return value;
        if(at<value.Length)result.Append(value,at,value.Length-at);
        return result.ToString();
    }

    internal static string SerializeReferenceAddress(string address,bool angle){
        if(PipeEscaped(address,address.Length))address=address.Substring(0,address.Length-1)+"%5C";
        if(!angle){
            for(int i=0;i<address.Length&&!angle;i++)
                angle=Char.IsWhiteSpace(address[i])||"()<>".IndexOf(address[i])>=0;
        }
        return angle?"<"+address.Replace("<","%3C").Replace(">","%3E")+">":address;
    }
    internal static string SerializeReferenceTarget(string target){
        TargetRange range=TargetRangeAt(target,0,target.Length);
        string address=SerializeReferenceAddress(target.Substring(range.DestinationStart,range.DestinationEnd-range.DestinationStart),range.Angle);
        return range.HasTitle?address+target.Substring(range.DestinationEnd+(range.Angle?1:0)):address;
    }
    struct ReferenceExpansion {
        internal int Start,End;
        internal string Target;
    }
    internal static string ExpandReferences(string value,ReferenceTable references,bool insideLink=false,int limit=MarkdownLivePreview.ParseLimit,IReadOnlyDictionary<string,string> documentLinks=null){
        if(value.Length>limit||references==null||
            (references.Links.Count==0&&(documentLinks==null||documentLinks.Count==0))||value.IndexOf('[')<0)return value;
        int close=value.IndexOf(']');
        while(close>=0&&close+1<value.Length&&value[close+1]=='(')close=value.IndexOf(']',close+2);
        if(close<0)return value;
        var lookup=references.WithDocumentLinks(documentLinks);
        List<ReferenceExpansion> expansions=null;
        ReferenceExpansion first=new ReferenceExpansion();
        int lineStart=0;
        while(lineStart<value.Length){
            int newline=value.IndexOf('\n',lineStart);
            int stop=newline<0?value.Length:newline;
            string line=lineStart==0&&stop==value.Length?value:value.Substring(lineStart,stop-lineStart);
            if(line.IndexOf('[')>=0)foreach(var token in MarkdownLivePreview.InlineTokens(line,references:lookup,limit:limit)){
                if(token.Destination==null||
                    (token.Kind!=MarkdownLivePreview.InlineTokenKind.Image&&(insideLink||token.Kind!=MarkdownLivePreview.InlineTokenKind.Reference)))continue;
                var item=new ReferenceExpansion {Start=lineStart+token.BodyEnd+1,End=lineStart+token.End,Target=token.Destination};
                if(first.Target==null)first=item;
                else{
                    if(expansions==null)expansions=new List<ReferenceExpansion>{first};
                    expansions.Add(item);
                }
            }
            lineStart=stop+1;
        }
        if(first.Target==null)return value;
        if(expansions==null){
            var single=new StringBuilder(value.Length-(first.End-first.Start)+first.Target.Length+2);
            return single.Append(value,0,first.Start).Append('(').Append(first.Target).Append(')').Append(value,first.End,value.Length-first.End).ToString();
        }
        expansions.Sort(delegate(ReferenceExpansion a,ReferenceExpansion b){return a.Start.CompareTo(b.Start);});
        var result=new StringBuilder(value.Length+16);
        int at=0;
        foreach(var expansion in expansions){
            result.Append(value,at,expansion.Start-at).Append('(').Append(expansion.Target).Append(')');
            at=expansion.End;
        }
        return result.Append(value,at,value.Length-at).ToString();
    }

    internal static AlertKind AlertMarker(string text,int start,out int markerEnd,out int titleStart,out string typeWord){
        markerEnd=start;titleStart=start;typeWord="";
        if(text==null||start<0||start>=text.Length)return AlertKind.None;
        int p=start,columns=0;
        while(p<text.Length&&Space(text[p])){columns+=text[p]=='\t'?4:1;if(columns>3)return AlertKind.None;p++;}
        if(p+3>=text.Length||text[p]!='['||text[p+1]!='!')return AlertKind.None;
        int word=p+2,q=word;
        while(q<text.Length&&q-word<32&&AlertWordChar(text[q]))q++;
        if(q==word||q>=text.Length||text[q]!=']')return AlertKind.None;
        int end=q+1;
        if(end<text.Length&&(text[end]=='+'||text[end]=='-'))end++;
        if(end<text.Length&&!Space(text[end]))return AlertKind.None;
        int title=end;
        while(title<text.Length&&Space(text[title]))title++;
        markerEnd=end;titleStart=title;typeWord=text.Substring(word,q-word);
        return AlertKindOf(typeWord);
    }
    static bool AlertWordChar(char c){return c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='_';}
    internal static AlertKind AlertKindOf(string word){
        switch((word??"").ToLowerInvariant()){
            case "tip":case "success":case "check":case "done":case "hint":return AlertKind.Tip;
            case "important":case "question":case "help":case "faq":case "example":case "quote":case "cite":return AlertKind.Important;
            case "warning":case "attention":case "failure":case "fail":case "missing":case "bug":return AlertKind.Warning;
            case "caution":case "danger":case "error":return AlertKind.Caution;
            default:return AlertKind.Note;
        }
    }
    internal static string AlertDefaultTitle(AlertKind kind,string typeWord){
        string word=(typeWord??"").ToLowerInvariant();
        switch(word){
            case "note":return "Note";
            case "tip":return "Tip";
            case "important":return "Important";
            case "warning":return "Warning";
            case "caution":return "Caution";
        }
        if(word.Length>0)return Char.ToUpperInvariant(word[0])+word.Substring(1);
        switch(kind){
            case AlertKind.Tip:return "Tip";
            case AlertKind.Important:return "Important";
            case AlertKind.Warning:return "Warning";
            case AlertKind.Caution:return "Caution";
            default:return "Note";
        }
    }

}

public partial class MainWindow {
    internal static string PlainToc(List<string> headings,ReferenceTable references){
        var titles=new StringBuilder();
        int count=0;
        foreach(string raw in headings){
            if(String.IsNullOrWhiteSpace(OutlineLabel(raw,references)))continue;
            titles.Append(TocLabel(raw,references)).Append('\n');
            if(++count==200)break;
        }
        return titles.ToString();
    }
}

internal enum AlertKind { None, Note, Tip, Important, Warning, Caution }

internal static class AlertArt {
    internal static string Css(AlertKind kind){
        switch(kind){
            case AlertKind.Tip:return "tip";
            case AlertKind.Important:return "important";
            case AlertKind.Warning:return "warning";
            case AlertKind.Caution:return "caution";
            default:return "note";
        }
    }
    internal static string Hex(AlertKind kind,bool dark){
        switch(kind){
            case AlertKind.Tip:return dark?"#3fb950":"#1a7f37";
            case AlertKind.Important:return dark?"#ab7df8":"#8250df";
            case AlertKind.Warning:return dark?"#d29922":"#9a6700";
            case AlertKind.Caution:return dark?"#f85149":"#d1242f";
            default:return dark?"#4493f8":"#0969da";
        }
    }
    internal static string Stroke(AlertKind kind){
        switch(kind){
            case AlertKind.Tip:
                return "M5.6,10.8 L5.6,10 A4.7,4.7 0 1 1 10.4,10 L10.4,10.8 Z M6.4,12.8 L9.6,12.8 M7.1,14.7 L8.9,14.7";
            case AlertKind.Important:
                return "M2.5,1.75 L13.5,1.75 A1.25,1.25 0 0 1 14.75,3 L14.75,9.75 A1.25,1.25 0 0 1 13.5,11 L9,11 L5.5,14.25 L5.5,11 L2.5,11 A1.25,1.25 0 0 1 1.25,9.75 L1.25,3 A1.25,1.25 0 0 1 2.5,1.75 Z M8,4.2 L8,7";
            case AlertKind.Warning:
                return "M8,1.9 L14.9,13.9 L1.1,13.9 Z M8,6.2 L8,9.6";
            case AlertKind.Caution:
                return "M5.2,1.4 L10.8,1.4 L14.6,5.2 L14.6,10.8 L10.8,14.6 L5.2,14.6 L1.4,10.8 L1.4,5.2 Z M8,4.6 L8,8.6";
            default:
                return "M1.25,8 A6.75,6.75 0 1 0 14.75,8 A6.75,6.75 0 1 0 1.25,8 Z M8,7.2 L8,11.4";
        }
    }
    static class DotPaths {
        internal static readonly string Important=Dot(8,8.8),Warning=Dot(8,11.7),Caution=Dot(8,11),Note=Dot(8,4.7);
    }
    internal static string Dots(AlertKind kind){
        switch(kind){
            case AlertKind.Tip:return "";
            case AlertKind.Important:return DotPaths.Important;
            case AlertKind.Warning:return DotPaths.Warning;
            case AlertKind.Caution:return DotPaths.Caution;
            default:return DotPaths.Note;
        }
    }
    static string Dot(double x,double y){
        const double r=0.95;
        var c=CultureInfo.InvariantCulture;
        return "M"+(x-r).ToString(c)+","+y.ToString(c)+" A"+r.ToString(c)+","+r.ToString(c)+" 0 1 0 "+(x+r).ToString(c)+","+y.ToString(c)+" A"+r.ToString(c)+","+r.ToString(c)+" 0 1 0 "+(x-r).ToString(c)+","+y.ToString(c)+" Z";
    }
}
}
