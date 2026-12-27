using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using Live=MDNote.MarkdownLivePreview;
using Plain=MDNote.MarkdownPlainText;
namespace MDNote {
internal static class MarkdownClipboard {
    internal const string Format="MDNote.Markdown";
    internal const string KindFormat="MDNote.MarkdownKind";
    internal const string PlainTextFormat="MDNote.PlainText";
    internal const string ExternalTableFormat="MDNote.ExternalTable";
    internal const int MaxCopyChars=256*1024;
    internal struct PayloadKind : IEquatable<PayloadKind> {
        const int KindBlock=0;
        const int KindInline=1;
        const int KindLiteral=2;
        readonly int kind;
        const string ListToken="block;starts-with-list";
        readonly string plainText;
        readonly bool startsWithList;
        PayloadKind(int kind,string plainText,bool startsWithList=false){this.kind=kind;this.plainText=plainText;this.startsWithList=kind==KindBlock&&startsWithList;}
        internal static readonly PayloadKind BlockMarkdown=new PayloadKind(KindBlock,null);
        internal static readonly PayloadKind InlineMarkdown=new PayloadKind(KindInline,null);
        internal static readonly PayloadKind Literal=new PayloadKind(KindLiteral,null);
        internal string PlainText{get{return plainText;}}
        internal bool HasPlainText{get{return plainText!=null;}}
        internal bool StartsWithList{get{return startsWithList;}}
        internal PayloadKind WithPlainText(string text){return new PayloadKind(kind,text,startsWithList);}
        internal PayloadKind WithStartsWithList(bool value){return new PayloadKind(kind,plainText,value);}
        internal string Token{get{return kind==KindLiteral?"literal":kind==KindInline?"inline":startsWithList?ListToken:"block";}}
        internal static PayloadKind FromToken(string token,string plainText){
            int code=String.Equals(token,"literal",StringComparison.Ordinal)?KindLiteral
                :String.Equals(token,"inline",StringComparison.Ordinal)?KindInline:KindBlock;
            return new PayloadKind(code,plainText,String.Equals(token,ListToken,StringComparison.Ordinal));
        }
        public bool Equals(PayloadKind other){return kind==other.kind;}
        public override bool Equals(object obj){return obj is PayloadKind&&Equals((PayloadKind)obj);}
        public override int GetHashCode(){return kind;}
        public override string ToString(){return kind==KindLiteral?"Literal":kind==KindInline?"InlineMarkdown":"BlockMarkdown";}
        public static bool operator ==(PayloadKind a,PayloadKind b){return a.kind==b.kind;}
        public static bool operator !=(PayloadKind a,PayloadKind b){return a.kind!=b.kind;}
    }
    internal static bool Set(IDataObject data,string markdown){
        return Set(data,markdown,PayloadKind.BlockMarkdown);
    }
    internal static bool Set(IDataObject data,string markdown,PayloadKind kind){
        if(data==null||String.IsNullOrEmpty(markdown))return false;
        try{
            data.SetData(Format,markdown);
            data.SetData(KindFormat,kind.Token);
            if(kind.HasPlainText)data.SetData(PlainTextFormat,kind.PlainText);
            return true;
        }catch(System.Runtime.InteropServices.ExternalException){return false;}
    }
    internal static void SetTextFormats(IDataObject data,string text){
        if(data==null)return;
        data.SetData(DataFormats.UnicodeText,text);
        data.SetData(DataFormats.Text,text);
        data.SetData(DataFormats.StringFormat,text);
    }
    internal static string Get(IDataObject data){
        try{return Read(data);}
        catch(System.Runtime.InteropServices.ExternalException){return null;}
    }
    internal static string Read(IDataObject data){
        if(data==null)return null;
        return data.GetDataPresent(Format)?data.GetData(Format) as string:null;
    }
    internal static PayloadKind GetKind(IDataObject data){
        try{return ReadKind(data);}
        catch(System.Runtime.InteropServices.ExternalException){return PayloadKind.BlockMarkdown;}
    }
    internal static string GetPlainText(IDataObject data){
        return GetKind(data).PlainText;
    }
    internal static PayloadKind ReadKind(IDataObject data){
        if(data==null)return PayloadKind.BlockMarkdown;
        string token=data.GetDataPresent(KindFormat)?data.GetData(KindFormat) as string:null;
        string plainText=data.GetDataPresent(PlainTextFormat)?data.GetData(PlainTextFormat) as string:null;
        return PayloadKind.FromToken(token,plainText);
    }
    internal static string CanonicalNewlines(string value){
        if(value==null)return null;
        return value.Length<SavedBaseline.LargeThresholdChars?ModeLines.Canonical(value):MainWindow.CanonicalClipboardBuffer(value);
    }
    internal static string UnicodeText(string original,string canonical){
        if(original.Length>canonical.Length){
            bool crlf=true;
            for(int i=0;i<original.Length;i++){
                if(original[i]=='\n'){crlf=false;break;}
                if(original[i]!='\r')continue;
                if(++i==original.Length||original[i]!='\n'){crlf=false;break;}
            }
            if(crlf)return original;
        }
        return canonical.Replace("\n","\r\n");
    }
    static readonly char[] ExternalSpaces={'\u00A0','\u200B','\uFEFF'};
    internal static int FirstExternalSpace(string value){return String.IsNullOrEmpty(value)?-1:value.IndexOfAny(ExternalSpaces);}
    static bool ExternalMarker(char c){return c=='*'||c=='_'||c=='~'||c=='`';}
    internal static bool RemoveExternalSpace(string value,int at){
        return (value[at]=='\u200B'||value[at]=='\uFEFF')&&
            (at>0&&ExternalMarker(value[at-1])||at+1<value.Length&&ExternalMarker(value[at+1]));
    }
    internal static string NormalizeExternal(string value){
        int first=FirstExternalSpace(value);
        if(first<0)return value;
        int removed=0;
        for(int i=first;i<value.Length;i++)if(RemoveExternalSpace(value,i))removed++;
        if(removed==0)return value.Replace('\u00A0',' ');
        var result=new MainWindow.ExactTextBuffer(value.Length-removed);
        int from=0;
        for(int i=first;i<value.Length;i++){
            if(value[i]!='\u00A0'&&!RemoveExternalSpace(value,i))continue;
            result.Append(value,from,i-from);
            if(value[i]=='\u00A0')result.Append(" ",0,1);
            from=i+1;
        }
        result.Append(value,from,value.Length-from);
        return result.Finish();
    }
    internal static string LiveSelection(TextDocument document,int start,int length,bool extendPrefix){
        bool unused;
        return LiveSelection(document,start,length,extendPrefix,out unused);
    }
    internal static List<Plain.SelectionSegment> WholeLineSegments(string markdown,int firstLine,Live.LineBlockInfo first,bool wholeDocument){
        if(!first.StateKnown||first.IsVerbatim&&!first.IsFenceOpener||first.InTable||first.Before.Quote>0||
            markdown.IndexOf('\u2028')>=0||markdown.IndexOf('\u2029')>=0)return null;
        if(markdown.IndexOf("```",StringComparison.Ordinal)>=0||markdown.IndexOf("~~~",StringComparison.Ordinal)>=0)
            return wholeDocument?FencedSegments(markdown):null;
        if(markdown.IndexOf('<')>=0||markdown.IndexOf('$')>=0)return null;
        return new List<Plain.SelectionSegment>(1){
            new Plain.SelectionSegment {Kind=Plain.SelectionSegmentKind.Markdown,Text=markdown,SourceLine=firstLine}
        };
    }
    static List<Plain.SelectionSegment> FencedSegments(string markdown){
        string[] lines=Plain.ExportLines(markdown,markdown.Length);
        bool trailing=markdown[markdown.Length-1]=='\n';
        int count=lines.Length-(trailing?1:0),from=0,offset=0,start=0;
        var segments=new List<Plain.SelectionSegment>();
        var state=new Live.BlockState();
        string language=null;
        for(int i=0;i<count;i++){
            Live.LineBlockInfo block;
            state=Live.StepBlock(lines,i,0,state,out block);
            if(!block.InFence&&(block.IsVerbatim||block.Kind!=Live.LineBlockKind.None))return null;
            if(block.IsFenceLine){
                if(i>from)segments.Add(new Plain.SelectionSegment {
                    Kind=block.IsFenceCloser?Plain.SelectionSegmentKind.CodeBlock:Plain.SelectionSegmentKind.Markdown,
                    SourceLine=from+1,Language=language,Text=markdown.Substring(start,offset-start-1)
                });
                language=block.IsFenceOpener?Live.FenceInfo(lines[i]):null;
                start=offset+lines[i].Length+1;from=i+1;
            }
            offset+=lines[i].Length+1;
        }
        if(from<count)segments.Add(new Plain.SelectionSegment {
            Kind=state.Fence=='\0'?Plain.SelectionSegmentKind.Markdown:Plain.SelectionSegmentKind.CodeBlock,
            SourceLine=from+1,Language=language,Text=markdown.Substring(start)
        });
        else if(trailing&&segments.Count!=0)segments[segments.Count-1].Text+="\n";
        return segments;
    }
    internal static string LiveSelection(TextDocument document,int start,int length,bool extendPrefix,out bool startsWithList){
        startsWithList=false;
        if(document==null||length<=0)return null;
        start=Math.Max(0,Math.Min(start,document.TextLength));
        length=Math.Max(0,Math.Min(length,document.TextLength-start));
        if(length==0)return null;
        if(extendPrefix){
            string table=LiveTableSelection(document,start,length);
            if(table!=null)return table;
        }
        DocumentLine line=document.GetLineByOffset(start);
        string lineText=document.GetText(line.Offset,line.Length);
        var quote=MarkdownLivePreview.QuoteMarkers(lineText);
        MarkdownLivePreview.ListPrefix list;
        bool canIncludeList=MarkdownLivePreview.ReadList(lineText,quote.BodyStart,out list)&&
            start<=line.Offset+list.Body&&start+length>line.Offset+list.MarkerEnd;
        bool rawWithoutPrefix=!extendPrefix&&(!canIncludeList||start>line.Offset+list.Start);
        bool attached=MarkdownLivePreview.HasAttachedSession(document);
        if(rawWithoutPrefix&&!attached)return document.GetText(start,length);
        var block=MarkdownPlainText.BlockAtKnown(document,line);
        if(!block.StateKnown)return rawWithoutPrefix?document.GetText(start,length):null;
        int copyStart=start;
        if(!block.BlocksStructuralEditing&&block.Kind!=MarkdownLivePreview.LineBlockKind.Code){
            if(extendPrefix){
                int prefix=LivePrefixEnd(lineText,document,line);
                if(prefix>0&&start<=line.Offset+prefix)copyStart=line.Offset;
            }
            startsWithList=canIncludeList&&!block.InTable&&copyStart<=line.Offset+list.Start;
        }
        if(attached){
            int resume;
            string mixed=MixedCodeSelection(document,line,block,copyStart,start+length,out resume);
            if(resume>=0)return LiveSelection(document,resume,start+length-resume,extendPrefix,out startsWithList);
            if(mixed!=null)return mixed;
        }
        return document.GetText(copyStart,length+(start-copyStart));
    }
    static bool ClosesFence(TextDocument document,int from,int to,MarkdownLivePreview.LineBlockInfo block){
        if(to<=from)return false;
        string slice=document.GetText(from,to-from);
        return MarkdownLivePreview.IsVerbatimCloserLine(new string[]{slice},0,slice,block.Before,'\0',0);
    }
    static string BreakAfter(TextDocument document,DocumentLine line,int at){
        int from=Math.Max(at,line.EndOffset);
        return document.GetText(from,line.Offset+line.TotalLength-from);
    }
    static string MixedCodeSelection(TextDocument document,DocumentLine first,MarkdownLivePreview.LineBlockInfo firstBlock,int start,int end,out int resume){
        resume=-1;
        if(start==0&&end==document.TextLength)return null;
        DocumentLine last=document.GetLineByOffset(end);
        if(end==last.Offset&&last.LineNumber>first.LineNumber)last=last.PreviousLine;
        int rowStart=start;
        if(last!=first&&firstBlock.FenceOpener!=null&&!firstBlock.IsFenceOpener&&!firstBlock.IsFenceCloser&&start>first.Offset&&start==first.EndOffset){
            first=first.NextLine;
            firstBlock=MarkdownPlainText.BlockAtKnown(document,first);
            if(!firstBlock.StateKnown)return null;
            rowStart=first.Offset;
        }
        if(last==first&&!firstBlock.IsFenceOpener)return null;
        var lastBlock=last==first?firstBlock:MarkdownPlainText.BlockAtKnown(document,last);
        if(!lastBlock.StateKnown)return null;
        DocumentLine firstOpener=firstBlock.FenceOpener,lastOpener=lastBlock.FenceOpener;
        string prefix=null,suffix=null;
        int copyStart=start,copyEnd=end;
        if(last!=first&&firstOpener!=null){
            if(firstBlock.IsFenceCloser){
                int markerStart,markerLength;
                if(MarkdownLivePreview.TryReadFence(document,first,out markerStart,out markerLength)&&rowStart<first.Offset+markerStart+markerLength){
                    resume=first.Offset+first.TotalLength;
                    return null;
                }
            }else if(firstBlock.IsFenceOpener){
                DocumentLine opener,closer;char fence;int fenceLength;
                if(MarkdownLivePreview.TryFencePair(document,first,MarkdownLivePreview.CommandBlockScanLimit,out opener,out fence,out fenceLength,out closer)==MarkdownLivePreview.FenceStatus.Closed)
                    copyStart=first.Offset;
            }else if(lastOpener!=firstOpener||lastBlock.IsFenceCloser){
                prefix=document.GetText(firstOpener.Offset,firstOpener.TotalLength);
                if(rowStart>first.Offset&&ClosesFence(document,rowStart,first.EndOffset,firstBlock))rowStart=first.Offset;
                copyStart=rowStart;
            }
        }
        if(lastOpener!=null){
            if(lastBlock.IsFenceCloser){
                int markerStart,markerLength;
                if((lastOpener.Offset>=copyStart||lastOpener==firstOpener&&prefix!=null)&&MarkdownLivePreview.TryReadFence(document,last,out markerStart,out markerLength)&&end<last.Offset+markerStart+markerLength)
                    copyEnd=last.EndOffset;
            }else if(lastBlock.IsFenceOpener){
                DocumentLine opener,closer;char fence;int fenceLength;
                if(MarkdownLivePreview.TryFencePair(document,last,MarkdownLivePreview.CommandBlockScanLimit,out opener,out fence,out fenceLength,out closer)==MarkdownLivePreview.FenceStatus.Closed){
                    int sliceStart=Math.Max(copyStart,last.Offset),sliceEnd=Math.Min(end,last.EndOffset);
                    string lastSlice=sliceEnd>sliceStart?document.GetText(sliceStart,sliceEnd-sliceStart):"";
                    char sliceFence;int sliceLen;bool sliceBlank;
                    if(MarkdownLivePreview.TryReadFence(lastSlice,out sliceFence,out sliceLen,out sliceBlank)&&sliceFence==fence&&sliceLen<=fenceLength)
                        suffix=BreakAfter(document,last,end)+document.GetText(closer);
                }
            }else if(lastOpener.Offset>=copyStart||lastOpener==firstOpener&&prefix!=null){
                DocumentLine opener,closer;char fence;int fenceLength;
                if(MarkdownLivePreview.TryFencePair(document,last,MarkdownLivePreview.CommandBlockScanLimit,out opener,out fence,out fenceLength,out closer)==MarkdownLivePreview.FenceStatus.Closed){
                    if(end<last.EndOffset&&ClosesFence(document,last.Offset,end,lastBlock))copyEnd=last.EndOffset;
                    suffix=BreakAfter(document,last,copyEnd)+document.GetText(closer);
                }
            }
        }
        if(copyStart==start&&copyEnd==end&&prefix==null&&suffix==null)return null;
        return prefix+document.GetText(copyStart,copyEnd-copyStart)+suffix;
    }
    internal static int LivePrefixEnd(string line,TextDocument document=null,DocumentLine row=null){
        MarkdownLivePreview.HeadingRange heading;
        if(MarkdownLivePreview.TryHeadingLine(line,out heading)&&!heading.Html)return heading.BodyStart;
        var quote=MarkdownLivePreview.QuoteMarkers(line);
        int start=quote.Depth>0?quote.BodyStart:0;
        MarkdownLivePreview.ListPrefix list;
        if(MarkdownLivePreview.ReadList(line,start,out list))return list.Body;
        if(quote.Depth>0)return start;
        int indent=MarkdownLivePreview.SetextHeadingBodyStart(line);
        return indent>0&&row!=null&&MarkdownLivePreview.IsSetextUnderline(document,row.NextLine,MarkdownLivePreview.CommandBlockScanLimit)?indent:0;
    }
    internal static string LiveTableSelection(TextDocument document,int start,int length){
        if(document==null||length<=0)return null;
        start=Math.Max(0,Math.Min(start,document.TextLength));
        length=Math.Max(0,Math.Min(length,document.TextLength-start));
        if(length==0)return null;
        var selection=MarkdownPlainText.TryProjectTableSelection(document,start,start+length);
        return selection==null?null:selection.Text;
    }
}
internal static partial class MarkdownLivePreview {
    internal sealed class CopyParser {
        readonly List<int> pipes=new List<int>();
        readonly List<Cell> cells=new List<Cell>();
        readonly List<List<InlineToken>> levels=new List<List<InlineToken>>();
        internal List<Cell> Cells(string line){
            SplitCells(line,pipes,null,cells);
            return cells;
        }
        internal List<InlineToken> Tokens(string line,int limit,int depth){
            while(levels.Count<=depth)levels.Add(new List<InlineToken>());
            var tokens=levels[depth];
            tokens.Clear();
            if(line.Length!=0&&line.Length<=limit){
                ParseInlineCore(null,line,0,false,null,null,0,false,false,-1,null,tokens);
                OrderInlineTokens(tokens);
            }
            return tokens;
        }
    }
}
public static partial class Markdown {
    internal static string ClipboardRtf(List<Plain.SelectionSegment> segments,double size,string family,string imageLabel,IReadOnlyDictionary<string,string> links,string[] lines){
        if(segments==null||segments.Count==0||String.IsNullOrEmpty(family)||family.IndexOf(';')>=0)return null;
        var references=new ReferenceTable();
        int length=0;
        bool definitions=false;
        foreach(var part in segments){
            length+=part.Text.Length;
            if(lines==null&&part.Kind==Plain.SelectionSegmentKind.Markdown&&part.Text.IndexOf("]:",StringComparison.Ordinal)>=0)definitions=true;
        }
        if(definitions)Plain.ScanSegmentReferences(segments,references);
        if(references.Notes.Count!=0)return null;
        if(links==null)links=RichCopySourceReferences(segments);
        var writer=new ClipboardRtfWriter(size,family,imageLabel,references,links,length);
        var destinations=references.WithDocumentLinks(links);
        bool previous=RichCopy;
        RichCopy=true;
        try{
            foreach(var segment in segments){
                if(segment.Kind==Plain.SelectionSegmentKind.CodeBlock||segment.Kind==Plain.SelectionSegmentKind.LiteralBlock){
                    writer.Code(segment.Text,segment.Language);
                    continue;
                }
                string text=RichCopySourceLinks(segment,destinations);
                if(segment.Kind==Plain.SelectionSegmentKind.Markdown){
                    string[] rows=lines!=null&&Object.ReferenceEquals(segment.Text,text)?lines:Plain.ExportLines(text,text.Length);
                    if(references.Links.Count!=0||!writer.Blocks(rows,0)){
                        if(segments.Count!=1||references.Links.Count==0&&!writer.InlineHtmlSeen)return null;
                        return writer.NativeParagraphs(rows,family,segment.SourceLine);
                    }
                }else if(!writer.InlineParagraph(text,!segment.PreserveLineEnd))return null;
            }
            return writer.Finish();
        }finally{RichCopy=previous;}
    }
    sealed class ClipboardRtfWriter {
        const int TwipsPerDip=1440/96,Indent=18*TwipsPerDip;
        const int DefaultTextWidth=12240-2*1800;
        readonly StringBuilder output;
        readonly string paragraph;
        struct InlineResult {
            internal Plain.InlineKey Key;
            internal int Start,Length;
            internal string Text;
            internal bool StripEnd;
            internal bool Matches(Plain.InlineKey key,bool strip){return StripEnd==strip&&key.Matches(Key);}
        }
        InlineResult[] inlineResults;
        int recent;
        readonly Live.CopyParser parser=new Live.CopyParser();
        readonly char[] digits=new char[6];
        readonly double size;
        readonly string imageLabel;
        readonly ReferenceTable references;
        readonly IReadOnlyDictionary<string,string> links;
        readonly Dictionary<LiveCodeHighlight.TokenKind,string> codeColors=new Dictionary<LiveCodeHighlight.TokenKind,string>();
        readonly Dictionary<Live.ListState,int> listIds=new Dictionary<Live.ListState,int>();
        readonly StringBuilder listTable=new StringBuilder(),overrides=new StringBuilder();
        readonly int headerEnd;
        int listCount;
        internal bool InlineHtmlSeen;
        System.Windows.Documents.Hyperlink link;
        string lastAddress;
        internal ClipboardRtfWriter(double size,string family,string imageLabel,ReferenceTable references,IReadOnlyDictionary<string,string> links,int length){
            output=new StringBuilder(length);
            this.size=size;this.imageLabel=imageLabel;this.references=references;this.links=links;
            output.Append(@"\pard\plain\f0");FontSize(size);
            paragraph=output.ToString();
            output.Length=0;
            output.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl{\f0\fnil ");
            int comma=family.IndexOf(',');
            Text(comma>0?family.Substring(0,comma).Trim():family);
            output.Append(@";}{\f1\fmodern Consolas;}}{\colortbl;");
            Color(AccentInk(false));Color(MutedInk(false));Color(HighlightBrush(false));
            foreach(var kind in new[]{LiveCodeHighlight.TokenKind.Comment,LiveCodeHighlight.TokenKind.Keyword,LiveCodeHighlight.TokenKind.Number,LiveCodeHighlight.TokenKind.String}){
                codeColors.Add(kind,@"{\cf"+(codeColors.Count+4)+" ");
                Color(LiveCodeHighlight.TokenBrush(kind,false));
            }
            Color(Brush(235,238,242));
            Color(Brush(225,231,238));
            output.Append('}');
            headerEnd=output.Length;
        }
        void Color(System.Windows.Media.Brush brush){
            var color=((System.Windows.Media.SolidColorBrush)brush).Color;
            output.Append(@"\red").Append(color.R).Append(@"\green").Append(color.G).Append(@"\blue").Append(color.B).Append(';');
        }
        internal string Finish(){
            if(listCount!=0){
                listTable.Append(@"}{\*\listoverridetable").Append(overrides).Append('}');
                output.Insert(headerEnd,listTable.ToString());
            }
            return output.Append('}').ToString();
        }
        static int NextParagraph(string rtf,int start){
            for(int at=start;(at=rtf.IndexOf('\\',at))>=0;){
                at++;
                if(at>=rtf.Length)break;
                if(rtf[at]=='\\'){at++;continue;}
                if(String.CompareOrdinal(rtf,at,"par",0,3)==0&&(at+3==rtf.Length||!Char.IsLetter(rtf[at+3])))return at+3;
            }
            return -1;
        }
        sealed class NativeRun {
            internal int First,Count;
            internal string Template;
        }
        const string NativeWord="MDNoteRtfWord";
        static string NativeShape(string text,StringBuilder shape,List<string> values){
            if(text.Length==0||text.Length>Live.ParseLimit||text[0]!='<'&&!Char.IsLetter(text[0]))return null;
            shape.Length=0;
            for(int p=0;p<text.Length;){
                if(text[p]=='<'){
                    var tag=InlineHtml.Read(text,p);
                    if(tag==null||tag.Name=="img"||tag.Name=="a")return null;
                    shape.Append(text,p,tag.End-p);p=tag.End;
                }else if(text[p]==' '||text[p]=='*')shape.Append(text[p++]);
                else{
                    int start=p;
                    while(p<text.Length&&text[p]<128&&Char.IsLetterOrDigit(text[p]))p++;
                    if(start==p)return null;
                    if(values!=null)values.Add(text.Substring(start,p-start));
                    shape.Append(NativeWord);
                }
            }
            return shape.Length>Live.ParseLimit?null:shape.ToString();
        }
        bool AppendNativeRun(string rtf,int at,int length,NativeRun run,string[] lines,StringBuilder shape){
            if(run.Template==null){
                for(int i=0;i<run.Count;i++)output.Append(rtf,at,length);
                return true;
            }
            var words=new List<string>();
            for(int i=0;i<run.Count;i++){
                words.Clear();
                if(NativeShape(lines[run.First+i],shape,words)!=run.Template)return false;
                int p=at;
                foreach(string word in words){
                    int found=rtf.IndexOf(NativeWord,p,at+length-p,StringComparison.Ordinal);
                    if(found<0)return false;
                    output.Append(rtf,p,found-p).Append(word);p=found+NativeWord.Length;
                }
                if(rtf.IndexOf(NativeWord,p,at+length-p,StringComparison.Ordinal)>=0)return false;
                output.Append(rtf,p,at+length-p);
            }
            return true;
        }
        internal string NativeParagraphs(string[] lines,string family,int firstLine){
            var sample=new List<string>();
            var repeats=new Dictionary<int,NativeRun>();
            var shape=new StringBuilder();
            var state=new Live.BlockState();
            for(int i=0;i<lines.Length;){
                string line=lines[i];
                Live.LineBlockInfo block;
                state=Live.StepOutputBlock(lines,i,0,state,out block);
                if(block.Kind!=Live.LineBlockKind.None||block.IsVerbatim||block.IsToc||block.OneLineMath!=null||
                    !state.Equals(new Live.BlockState {Setext=state.Setext})||line.IndexOf("![",StringComparison.Ordinal)>=0||
                    line.IndexOf("<img",StringComparison.OrdinalIgnoreCase)>=0||line.IndexOf('$')>=0)return null;
                int end=i+1;
                if(line.Length>0&&(Char.IsLetter(line[0])||line[0]=='<'&&InlineHtml.Read(line,0)!=null)&&line.IndexOf("]:",StringComparison.Ordinal)<0)
                    while(end<lines.Length&&lines[end]==line)end++;
                string template=null;
                if(end-i<=4&&i+4<lines.Length){
                    template=NativeShape(line,shape,null);
                    if(template!=null)while(end<lines.Length&&NativeShape(lines[end],shape,null)==template)end++;
                }
                // Keep both boundaries and two interior paragraphs to verify the native RTF repeat unit.
                if(end-i>4){
                    repeats.Add(sample.Count+1,new NativeRun {First=i+1,Count=end-i-2,Template=template});
                    sample.Add(line);sample.Add(template??line);sample.Add(template??line);sample.Add(lines[end-1]);
                }else for(int k=i;k<end;k++)sample.Add(lines[k]);
                i=end;
            }
            if(repeats.Count==0)return null;
            var reduced=new Plain.SelectionSegment {Kind=Plain.SelectionSegmentKind.Markdown,Text=String.Join("\n",sample),SourceLine=firstLine};
            var doc=ParseSegmentsForRichCopy(new List<Plain.SelectionSegment>{reduced},size,family,System.Windows.Media.Brushes.Black,false,null,imageLabel,links);
            if(doc.Blocks.Count!=sample.Count)return null;
            string rtf;
            using(var stream=new System.IO.MemoryStream()){
                new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd).Save(stream,DataFormats.Rtf);
                rtf=Encoding.ASCII.GetString(stream.GetBuffer(),0,checked((int)stream.Length));
            }
            output.Length=0;
            int at=0,copied=0;
            for(int i=0;i<sample.Count;i++){
                int next=NextParagraph(rtf,at);
                NativeRun run;
                if(next<0){if(i!=sample.Count-1)return null;break;}
                if(repeats.TryGetValue(i,out run)){
                    int length=next-at;
                    if(NextParagraph(rtf,next)!=next+length||String.CompareOrdinal(rtf,at,rtf,next,length)!=0)return null;
                    output.Append(rtf,copied,at-copied);
                    if(!AppendNativeRun(rtf,at,length,run,lines,shape))return null;
                    copied=next+length;
                }
                at=next;
            }
            return output.Append(rtf,copied,rtf.Length-copied).ToString();
        }
        void Text(string value){Text(value,0,value.Length);}
        void Text(string value,int start,int end){
            int run=start;
            for(int i=start;i<end;i++){
                char c=value[i];
                if(c>=' '&&c<='\u007e'&&c!='\\'&&c!='{'&&c!='}')continue;
                if(i>run)output.Append(value,run,i-run);
                if(c=='\\'||c=='{'||c=='}')output.Append('\\').Append(c);
                else if(c=='\t')output.Append(@"\tab ");
                else if(c=='\r'||c=='\n'){
                    if(c=='\r'&&i+1<end&&value[i+1]=='\n')i++;
                    output.Append(@"\line ");
                }else{
                    int number=unchecked((short)c),at=digits.Length;
                    output.Append(@"\u");
                    if(number<0){output.Append('-');number=-number;}
                    do{digits[--at]=(char)('0'+number%10);number/=10;}while(number>0);
                    output.Append(digits,at,digits.Length-at).Append('?');
                }
                run=i+1;
            }
            if(run<end)output.Append(value,run,end-run);
        }
        void Normalized(string value,int start,int end){
            if(start==end)return;
            if(Plain.LiteralSpan(value,start,end))Text(value,start,end);
            else Text(Plain.NormalizeInlineText(value.Substring(start,end-start)));
        }
        bool Content(string value,bool stripEnd){
            bool literal;
            var key=Plain.InlineSource(value,out literal);
            if(literal){Text(value);return true;}
            if(value.IndexOf('\n')>=0)return false;
            int slot=-1;
            if(value.Length<=Live.ParseLimit){
                if(key.Prefix>0&&value[key.Prefix-1]!=' ')key=new Plain.InlineKey(value,0,value.Length,0);
                if(inlineResults==null)inlineResults=new InlineResult[Math.Max(1,(int)Math.Sqrt(output.Capacity))];
                slot=inlineResults[recent].Matches(key,stripEnd)?recent:key.Slot(inlineResults.Length);
                recent=slot;
                if(key.Prefix!=0)Text(value,0,key.Prefix);
                if(inlineResults[slot].Matches(key,stripEnd)){
                    var match=inlineResults[slot];
                    if(match.Text==null)match.Text=inlineResults[slot].Text=output.ToString(match.Start,match.Length);
                    output.Append(match.Text);
                    return true;
                }
            }
            var part=Plain.PrepareInlinePart(value,references,links,stripEnd);
            int start=output.Length;
            if(!Inlines(part.Value,part.Limit,0,false,slot<0?0:key.Prefix))return false;
            if(slot>=0)inlineResults[slot]=new InlineResult{Key=key,StripEnd=stripEnd,Start=start,Length=output.Length-start};
            return true;
        }
        bool Inlines(string value,int limit,int depth,bool inLink,int at=0){
            if(depth>12){Text(Plain.NormalizeInlineText(value));return true;}
            foreach(var token in parser.Tokens(value,limit,depth)){
                if(token.Start<at||token.Kind==Live.InlineTokenKind.Reference||token.Kind==Live.InlineTokenKind.HtmlLiteral)continue;
                Normalized(value,at,token.Start);
                at=token.End;
                int from=token.BodyStart,to=token.BodyEnd;
                switch(token.Kind){
                    case Live.InlineTokenKind.Html:
                    case Live.InlineTokenKind.HtmlComment:
                        InlineHtmlSeen=true;return false;
                    case Live.InlineTokenKind.Strong:
                    case Live.InlineTokenKind.Emphasis:
                    case Live.InlineTokenKind.Strike:
                    case Live.InlineTokenKind.Highlight:
                        output.Append(token.Kind==Live.InlineTokenKind.Strong?@"{\b ":token.Kind==Live.InlineTokenKind.Emphasis?@"{\i ":
                            token.Kind==Live.InlineTokenKind.Strike?@"{\strike ":@"{\highlight3 ");
                        if(Plain.LiteralSpan(value,from,to))Text(value,from,to);
                        else if(!Inlines(value.Substring(from,to-from),limit,depth+1,inLink))return false;
                        output.Append('}');break;
                    case Live.InlineTokenKind.Code:
                        output.Append(@"{\f1 ");
                        if(value.IndexOf(Plain.EscapeLead,from,to-from)<0)Text(value,from,to);
                        else Text(RestoreCodeEscapes(value.Substring(from,to-from)));
                        output.Append('}');break;
                    case Live.InlineTokenKind.Math:
                        Text(RestoreCodeEscapes(value.Substring(token.Start,token.End-token.Start)));break;
                    case Live.InlineTokenKind.Link:
                    case Live.InlineTokenKind.Image:
                    case Live.InlineTokenKind.Autolink:
                        string body=value.Substring(from,to-from);
                        bool auto=token.Kind==Live.InlineTokenKind.Autolink;
                        string address,title;
                        if(auto)address=body.IndexOf(':')<0?"mailto:"+body:body;
                        else Plain.TargetParts(value,token.TargetStart,token.TargetEnd,out address,out title);
                        if(token.Kind==Live.InlineTokenKind.Image){
                            output.Append(@"{\cf2 ");Text(Plain.EmojiText(imageLabel)+RestoreEscapes(Plain.DecodeEntities(body))+"]");output.Append('}');
                        }else if(!Link(body,RestoreCodeEscapes(address),auto,limit,depth,inLink))return false;
                        break;
                    default:return false;
                }
            }
            Normalized(value,at,value.Length);
            return true;
        }
        bool Link(string body,string address,bool auto,int limit,int depth,bool inLink){
            if(!inLink&&address.Length>0){
                if(link==null)link=new System.Windows.Documents.Hyperlink();
                if(address!=lastAddress){
                    link.NavigateUri=null;
                    SetRichCopyNavigateUri(link,address);
                    if(link.NavigateUri==null)return false;
                    lastAddress=address;
                }
                output.Append("{\\field{\\*\\fldinst HYPERLINK \"");
                Text(link.NavigateUri.AbsoluteUri);
                output.Append("\"}{\\fldrslt{\\ul\\cf1 ");
            }
            if(auto)Text(RestoreCodeEscapes(body));
            else if(Plain.LiteralSpan(body,0,body.Length))Text(body);
            else if(!Inlines(body,limit,depth+1,inLink||address.Length>0))return false;
            if(!inLink&&address.Length>0)output.Append("}}}");
            return true;
        }
        void FontSize(double pixels){output.Append(@"\fs").Append((int)Math.Round(pixels*TwipsPerDip/10));}
        void Paragraph(int quote,int indent){
            output.Append(paragraph);
            if(quote!=0)output.Append(@"\brdrl\brdrs\brdrcf2\cf2");
            if(quote+indent!=0)output.Append(@"\li").Append((quote+indent)*Indent);
        }
        internal bool InlineParagraph(string text,bool stripEnd){
            Paragraph(0,0);output.Append(' ');
            if(!Content(text,stripEnd))return false;
            output.Append(@"\par ");
            return true;
        }
        void ListMarker(Live.ListPrefix prefix,Live.LineBlockInfo block){
            var item=block.After.List;
            output.Append(@"\fi-").Append(Indent);
            if(prefix.Task){output.Append(' ');Text(prefix.Checked?"☑ ":"☐ ");return;}
            var previous=block.Before.List;
            while(previous!=null&&previous.Depth>item.Depth)previous=previous.Parent;
            int id;
            if(!Live.OutputListSiblings(previous,item)||!listIds.TryGetValue(previous,out id)){
                id=++listCount;
                if(id==1)listTable.Append(@"{\*\listtable");
                listTable.Append(@"{\list\listsimple{\listlevel");
                if(prefix.Ordered)listTable.Append(@"\levelnfc0\levelstartat").Append(item.Number).Append(@"{\leveltext\'02\'00.;}{\levelnumbers\'01;}");
                else listTable.Append(@"\levelnfc23\levelstartat1{\leveltext\'01\u8226?;}{\levelnumbers;}\f0");
                listTable.Append(@"}\listid").Append(id).Append('}');
                overrides.Append(@"{\listoverride\listid").Append(id).Append(@"\listoverridecount0\ls").Append(id).Append('}');
            }
            listIds[item]=id;
            output.Append(@"\ls").Append(id).Append(@"\ilvl0{\listtext ");
            if(prefix.Ordered)output.Append(item.Number).Append('.');
            else output.Append(@"\u8226?");
            output.Append(@"\tab}\f0");
        }
        bool Row(string line,Live.TableShape shape,bool header){
            var cells=parser.Cells(line);
            string[] values=line.IndexOf("\\|",StringComparison.Ordinal)<0?null:Plain.Cells(line);
            int columns=shape.HeaderCells.Count;
            int open=cells.Count!=0&&cells[cells.Count-1].End==line.Length?cells.Count-1:-1;
            output.Append(@"\trowd\trgaph150\trautofit1");
            if(header)output.Append(@"\trhdr");
            for(int i=0;i<columns;i++){
                if(header)output.Append(@"\clcbpat9");
                output.Append(@"\clbrdrt\brdrs\clbrdrl\brdrs\clbrdrb\brdrs\clbrdrr\brdrs\cellx");
                output.Append(DefaultTextWidth*(i+1)/columns);
            }
            for(int i=0;i<columns;i++){
                Paragraph(0,0);output.Append(@"\intbl");
                if(header)output.Append(@"\b");
                var align=i<shape.Alignments.Count?shape.Alignments[i]:Live.TableAlignment.Default;
                if(align==Live.TableAlignment.Right)output.Append(@"\qr");
                if(align==Live.TableAlignment.Center)output.Append(@"\qc");
                output.Append(' ');
                if(i<cells.Count){
                    if(values!=null){
                        if(!Content(values[i].Trim(),open==i))return false;
                    }else{
                        var cell=cells[i];
                        int from=cell.Start,to=cell.End;
                        while(from<to&&Char.IsWhiteSpace(line[from]))from++;
                        while(to>from&&Char.IsWhiteSpace(line[to-1]))to--;
                        if(Plain.LiteralSpan(line,from,to))Text(line,from,to);
                        else if(!Content(line.Substring(from,to-from),open==i))return false;
                    }
                }
                output.Append(@"\cell ");
            }
            output.Append(@"\row ");
            return true;
        }
        internal bool Blocks(string[] lines,int depth){
            var state=new Live.BlockState();
            for(int i=0;i<lines.Length;i++){
                string line=lines[i];
                if(depth==0&&line.Length>0&&line.Length<=Live.ParseLimit&&Char.IsLetter(line[0])&&
                    state.Equals(new Live.BlockState {Setext=state.Setext})&&Plain.IsProse(line)&&
                    (i+1==lines.Length||Live.ReadSetextUnderlineLevel(lines[i+1])==0)){
                    state.Setext=true;
                    if(!InlineParagraph(line,true))return false;
                    continue;
                }
                Live.LineBlockInfo block;
                state=Live.StepOutputBlock(lines,i,0,state,out block);
                if(block.IsVerbatim||block.OneLineMath!=null||block.IsToc)return false;
                if(block.Kind!=Live.LineBlockKind.None&&(line.Length<=Live.ParseLimit||!Plain.LiteralSpan(line,0,line.Length)))return false;
                if(Plain.BlankLine(line)){
                    Paragraph(depth,0);
                    if(line.Length!=0)output.Append(@"\li").Append((int)Math.Round(line.Replace("\t","    ").Length*size*TwipsPerDip/2)+depth*Indent);
                    output.Append(@"\par ");continue;
                }
                Live.TableShape shape;
                if(i+1<lines.Length&&state.TableHeader&&Live.TryTableShape(line,lines[i+1],out shape)){
                    if(depth!=0||Live.OutputTableOwner(block)!=null||!Row(line,shape,true))return false;
                    state=Live.StepOutputBlock(lines,++i,0,state,out block);
                    while(i+1<lines.Length&&!Plain.BlankLine(lines[i+1])){
                        var next=Live.StepOutputBlock(lines,i+1,0,state,out block);
                        if(!Live.IsTableRowStateAt(block))break;
                        if(!Row(lines[++i],shape,false))return false;
                        state=next;
                    }
                    continue;
                }
                Live.HeadingRange heading;
                Live.LineBlockInfo underline;
                bool title=Live.TryOutputHeading(lines,i,0,block,out heading,out underline);
                Live.ListPrefix prefix;
                bool item=Live.TryOutputListItem(line,block,out prefix);
                if(!title&&Live.IsOutputThematicBreak(line,block)){
                    Paragraph(depth,0);output.Append(@"\brdrb\brdrs\brdrcf2\fs3\par ");continue;
                }
                var quote=Live.QuoteMarkers(line,depth);
                if(quote.Depth>0){
                    if(depth>=Live.MaxQuoteMarkers||Live.ItemQuoteOwnerAt(block)!=null)return false;
                    string body=Live.CollectQuoteRun(lines,0,depth,null,line.Substring(quote.FirstBodyStart),false,ref i,ref state);
                    int marker,titleStart,firstBreak=body.IndexOf('\n');string word;
                    if(Plain.AlertMarker(firstBreak<0?body:body.Substring(0,firstBreak),0,out marker,out titleStart,out word)!=AlertKind.None||!Blocks(Plain.ExportLines(body,body.Length),depth+1))return false;
                    continue;
                }
                if(title&&!item&&Live.OutputHeadingOwner(block,underline)!=null)return false;
                Paragraph(depth,state.List==null?0:state.List.Depth+1);
                bool stripLineEnd=!title||heading.BodyEnd==line.Length;
                if(item){
                    line=title?heading.Body(line):line.Substring(prefix.Body);
                    if(Live.QuoteMarkers(line,depth).Depth!=0)return false;
                    ListMarker(prefix,block);
                }else if(title)line=heading.Body(line);
                if(title){
                    if(!item)output.Append(heading.Level==1?@"\sb120\sa150":@"\sb270\sa150");
                    FontSize(size*HeadingScale(heading.Level));output.Append(@"\b");
                    if(underline.StateKnown){state=underline.After;i++;}
                }
                if(title||!item||!prefix.Task)output.Append(' ');
                if(!Content(line,stripLineEnd))return false;
                output.Append(@"\par ");
            }
            return true;
        }
        internal void Code(string code,string language){
            output.Append(@"\pard\plain\f1\cbpat8\box\brdrs\brdrcf2\sb90\sa180");
            FontSize(size*.9);output.Append(' ');
            var scanner=new LiveTokenScanner(language);
            if(!scanner.Known)Text(code);
            else{
                int at=0,comment=0;
                var tokens=new List<LiveCodeHighlight.Token>();
                foreach(string line in Plain.ExportLines(code,code.Length)){
                    if(at++!=0)output.Append(@"\line ");
                    if(!CanColorizeCode(line.Length)){
                        if(comment>0)comment=BlockCommentExit(line,language,comment);
                        Text(line);continue;
                    }
                    int entering=comment;
                    tokens.Clear();scanner.Scan(line,tokens,true,ref comment);
                    bool complete=true;
                    if(tokens.Count==MaxColoredTokens){
                        comment=entering;
                        tokens=ScanCodeTokens(line,language,null,true,ref comment,out complete);
                    }
                    int run=0;
                    if(complete)foreach(var token in tokens){
                        Text(line,run,token.Start);
                        output.Append(codeColors[token.Kind]);
                        run=token.Start+token.Length;
                        Text(line,token.Start,run);output.Append('}');
                    }
                    Text(line,run,line.Length);
                }
            }
            output.Append(@"\par ");
        }
    }
}
internal static class ClipboardRetry {
    internal const int Attempts=10;
    internal const int DelayMilliseconds=15;
    internal static bool Busy(Exception error){
        if(error==null)return false;
        uint code=(uint)error.HResult;
        return code>=0x800401D0u&&code<=0x800401D4u;
    }
    internal static bool Try(Action action){
        for(int attempt=1;attempt<=Attempts;attempt++){
            try{action();return true;}
            catch(System.Runtime.InteropServices.ExternalException error){
                if(!Busy(error))return false;
                if(attempt==Attempts)return false;
                System.Threading.Thread.Sleep(DelayMilliseconds);
            }
        }
        return false;
    }
    internal static bool Try<T>(Func<T> read,out T value){
        T result=default(T);
        bool ok=Try(delegate{result=read();});
        value=result;
        return ok;
    }
    internal static bool TryGetDataObject(out IDataObject data){
        IDataObject result=null;
        bool ok=Try(delegate{result=System.Windows.Clipboard.GetDataObject();});
        data=result;
        return ok&&data!=null;
    }
    internal static bool TryGetText(out string text){
        string result=null;
        bool ok=Try(delegate{result=System.Windows.Clipboard.GetText();});
        text=result;
        return ok;
    }
    const uint CfUnicodeText=13;
#if PROBES
    internal static Func<uint,IntPtr,IntPtr> SetClipboardDataOverride;
#endif
    /* Windows Clipboard History can wait for OLE rendering while WPF's clipboard flush waits for Clipboard History to release the clipboard. */
    internal static bool TrySetDataObject(DataObject data){
        IntPtr owner=TextClipboardOwner();
        if(data==null||owner==IntPtr.Zero)return false;
        string unicode=null;
        try{
            if(data.GetDataPresent(DataFormats.UnicodeText,false))unicode=data.GetData(DataFormats.UnicodeText,false) as string;
        }catch(System.Runtime.InteropServices.ExternalException){return false;}
        catch(InvalidOperationException){return false;}
        if(unicode==null||unicode.IndexOf('\0')>=0)return false;
        var rendered=new List<KeyValuePair<uint,IntPtr>>();
        try{
            if(!TryCollectFormats(data,unicode,rendered))return false;
            return PublishRendered(owner,rendered);
        }finally{FreeRendered(rendered);}
    }
    static bool IsSynthesizedTextFormat(string name){
        return String.Equals(name,DataFormats.UnicodeText,StringComparison.Ordinal)
            ||String.Equals(name,DataFormats.Text,StringComparison.Ordinal)
            ||String.Equals(name,DataFormats.OemText,StringComparison.Ordinal);
    }
    static bool IsMarkerFormat(string name){
        return String.Equals(name,ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType,StringComparison.Ordinal)
            ||String.Equals(name,"MSDEVLineSelect",StringComparison.Ordinal);
    }
    static bool TryCollectFormats(DataObject data,string unicode,List<KeyValuePair<uint,IntPtr>> rendered){
        if(!AddUnicodeFormat(unicode,rendered))return false;
        string[] names;
        try{names=data.GetFormats(false);}
        catch(System.Runtime.InteropServices.ExternalException){return false;}
        catch(InvalidOperationException){return false;}
        if(names==null)return true;
        var com=(System.Runtime.InteropServices.ComTypes.IDataObject)data;
        var seen=new HashSet<uint>();
        seen.Add(CfUnicodeText);
        for(int pass=0;pass<2;pass++){
            for(int i=0;i<names.Length;i++){
                string name=names[i];
                if(String.IsNullOrEmpty(name)||IsSynthesizedTextFormat(name))continue;
                if((pass==0)!=IsMarkerFormat(name))continue;
                int id;
                try{id=DataFormats.GetDataFormat(name).Id;}
                catch(System.Runtime.InteropServices.ExternalException){return false;}
                catch(ArgumentException){return false;}
                if(id<=0||id>0xFFFF)return false;
                uint formatId=(uint)id;
                if(!seen.Add(formatId))continue;
                if(!TryRenderFormat(com,formatId,rendered))return false;
            }
        }
        return true;
    }
    static bool TryRenderFormat(System.Runtime.InteropServices.ComTypes.IDataObject com,uint formatId,List<KeyValuePair<uint,IntPtr>> rendered){
        var format=new System.Runtime.InteropServices.ComTypes.FORMATETC{
            cfFormat=unchecked((short)formatId),
            dwAspect=System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex=-1,
            tymed=System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL
        };
        System.Runtime.InteropServices.ComTypes.STGMEDIUM medium;
        try{com.GetData(ref format,out medium);}
        catch(System.Runtime.InteropServices.ExternalException){return false;}
        catch(OutOfMemoryException){return false;}
        catch(System.IO.IOException){return false;}
        catch(System.Runtime.Serialization.SerializationException){return false;}
        catch(InvalidOperationException){return false;}
        catch(ArgumentException){return false;}
        catch(NotSupportedException){return false;}
        bool transferred=false;
        try{
            if(medium.tymed!=System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL||medium.unionmember==IntPtr.Zero||medium.pUnkForRelease!=null)return false;
            rendered.Add(new KeyValuePair<uint,IntPtr>(formatId,medium.unionmember));
            transferred=true;
            return true;
        }finally{if(!transferred)Native.ReleaseStgMedium(ref medium);}
    }
    static bool AddUnicodeFormat(string text,List<KeyValuePair<uint,IntPtr>> rendered){
        IntPtr memory=AllocateUnicode(text);
        if(memory==IntPtr.Zero)return false;
        bool transferred=false;
        try{
            rendered.Add(new KeyValuePair<uint,IntPtr>(CfUnicodeText,memory));
            transferred=true;
            return true;
        }finally{if(!transferred)Native.GlobalFree(memory);}
    }
    static IntPtr AllocateUnicode(string text){
        if(text==null)text=String.Empty;
        if(text.IndexOf('\0')>=0)return IntPtr.Zero;
        ulong bytes=((ulong)text.Length+1UL)*2UL;
        if(IntPtr.Size==4&&bytes>UInt32.MaxValue)return IntPtr.Zero;
        IntPtr memory=Native.GlobalAlloc(0x0002,(UIntPtr)bytes);
        if(memory==IntPtr.Zero)return IntPtr.Zero;
        bool ok=false;
        try{
            IntPtr target=Native.GlobalLock(memory);
            if(target==IntPtr.Zero)return IntPtr.Zero;
            try{
                if(text.Length>0)System.Runtime.InteropServices.Marshal.Copy(text.ToCharArray(),0,target,text.Length);
                System.Runtime.InteropServices.Marshal.WriteInt16(target,text.Length*2,0);
                ok=true;
            }finally{Native.GlobalUnlock(memory);}
            return memory;
        }finally{if(!ok)Native.GlobalFree(memory);}
    }
    static IntPtr PlaceClipboardData(uint format,IntPtr memory){
#if PROBES
        Func<uint,IntPtr,IntPtr> hook=SetClipboardDataOverride;
        if(hook!=null)return hook(format,memory);
#endif
        return Native.SetClipboardData(format,memory);
    }
    static bool PublishRendered(IntPtr owner,List<KeyValuePair<uint,IntPtr>> rendered){
        for(int attempt=1;attempt<=Attempts;attempt++){
            if(Native.OpenClipboard(owner)){
                bool published=false,closed=false;
                try{
                    if(Native.EmptyClipboard()){
                        published=true;
                        for(int i=0;i<rendered.Count;i++){
                            if(PlaceClipboardData(rendered[i].Key,rendered[i].Value)==IntPtr.Zero){published=false;break;}
                            rendered[i]=new KeyValuePair<uint,IntPtr>(rendered[i].Key,IntPtr.Zero);
                        }
                    }
                }finally{closed=Native.CloseClipboard();}
                return published&&closed;
            }
            if(attempt<Attempts)System.Threading.Thread.Sleep(DelayMilliseconds);
        }
        return false;
    }
    static void FreeRendered(List<KeyValuePair<uint,IntPtr>> rendered){
        for(int i=0;i<rendered.Count;i++)if(rendered[i].Value!=IntPtr.Zero)Native.GlobalFree(rendered[i].Value);
    }
    // EmptyClipboard after OpenClipboard(NULL) leaves no owner, causing SetClipboardData to fail.
    static IntPtr TextClipboardOwner(){
        var app=Application.Current;
        if(app==null||!app.CheckAccess())return IntPtr.Zero;
        foreach(Window window in app.Windows){
            IntPtr handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if(handle!=IntPtr.Zero)return handle;
        }
        return IntPtr.Zero;
    }
    internal static bool TrySetText(string text){
        IntPtr owner=TextClipboardOwner();
        if(owner==IntPtr.Zero)return false;
        if(text==null)text=String.Empty;
        if(text.IndexOf('\0')>=0)return false;
        var rendered=new List<KeyValuePair<uint,IntPtr>>(1);
        try{
            if(!AddUnicodeFormat(text,rendered))return false;
            return PublishRendered(owner,rendered);
        }finally{FreeRendered(rendered);}
    }
    static class Native {
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)] internal static extern bool OpenClipboard(IntPtr owner);
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)] internal static extern bool EmptyClipboard();
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)] internal static extern IntPtr SetClipboardData(uint format,IntPtr memory);
        [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)] internal static extern bool CloseClipboard();
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] internal static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] internal static extern IntPtr GlobalLock(IntPtr memory);
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] internal static extern bool GlobalUnlock(IntPtr memory);
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)] internal static extern IntPtr GlobalFree(IntPtr memory);
        [System.Runtime.InteropServices.DllImport("ole32.dll")] internal static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
    }
}
}
