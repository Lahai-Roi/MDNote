using System;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal static class TextCount {
    internal static bool IsContinuation(char previous,char current){return previous=='\r'&&current=='\n'||Char.IsSurrogatePair(previous,current);}
    internal static int Characters(string text){int count=0;char previous='\0';foreach(char c in text){if(!IsContinuation(previous,c))count++;previous=c;}return count;}
    internal static int Characters(ITextSource source,int start,int end){return Characters(source,start,end,'\0','\0');}
    static int Characters(ITextSource source,int start,int end,char previous,char next){
        int count=0;
        if(end-start>4096)using(var reader=source.CreateReader(start,end-start)){
            var piece=new char[4096];
            for(int read;(read=reader.Read(piece,0,piece.Length))>0;)for(int i=0;i<read;i++){if(!IsContinuation(previous,piece[i]))count++;previous=piece[i];}
        }else if(start<end)foreach(char c in source.GetText(start,end-start)){if(!IsContinuation(previous,c))count++;previous=c;}
        return count-(IsContinuation(previous,next)?1:0);
    }
    internal static int ChangeDelta(TextDocument doc,DocumentChangeEventArgs change){
        int end=change.Offset+change.InsertionLength;
        char previous=change.Offset>0?doc.GetCharAt(change.Offset-1):'\0',next=end<doc.TextLength?doc.GetCharAt(end):'\0';
        return Characters(change.InsertedText,0,change.InsertionLength,previous,next)-Characters(change.RemovedText,0,change.RemovalLength,previous,next);
    }
    internal static int DocumentCharacters(TextDocument doc,int start,int total){return DocumentCharacters(doc,start,total,Characters(doc,0,start));}
    internal static int DocumentCharacters(TextDocument doc,int start,int total,int prefix){
        return total-prefix+(SplitsPair(doc,start)?1:0);
    }
    internal static bool SplitsPair(TextDocument doc,int offset){return offset>0&&offset<doc.TextLength&&IsContinuation(doc.GetCharAt(offset-1),doc.GetCharAt(offset));}
    internal static int SelectionCharacters(TextDocument doc,int start,int end,int total){
        return DocumentCharacters(doc,start,total)-Characters(doc,end,doc.TextLength)+(SplitsPair(doc,end)?1:0);
    }
}
internal sealed class MarkdownChunks {
    readonly ITextSource source;
    readonly ICSharpCode.AvalonEdit.Utils.Rope<char> rope;
    readonly string text;
    internal readonly char[] Buffer;
    internal MarkdownChunks(ITextSource source,int length){
        this.source=source;
        var snapshot=source is TextDocument?source.CreateSnapshot():source;
        var tree=snapshot as RopeTextSource;
        if(tree!=null)rope=tree.GetRope();
        else if(snapshot is StringTextSource)text=snapshot.Text;
        Buffer=new char[Math.Min(length,2*MarkdownLivePreview.ParseLimit)];
    }
    internal void Copy(int offset,int index,int count){
        if(rope!=null)rope.CopyTo(offset,Buffer,index,count);
        else if(text!=null)text.CopyTo(offset,Buffer,index,count);
        else using(var reader=source.CreateReader(offset,count)){
            if(reader.ReadBlock(Buffer,index,count)!=count)throw new System.IO.EndOfStreamException();
        }
    }
}
internal struct BracketRows {
    internal delegate void Visit(int start,int length,bool candidate,bool blank,char[] buffer,int index);
    int start,fenceLength;
    char first,fence;
    bool bracket,pipe;
    char[] fenceText;

    internal static bool PossibleFrontMatter(ITextSource source,int end){
        return end>=3&&source.GetCharAt(0)=='-'&&source.GetCharAt(1)=='-'&&source.GetCharAt(2)=='-';
    }
    internal static bool TryWalk(ITextSource source,int end,MarkdownChunks chunks,Visit visit){
        int offset=PossibleFrontMatter(source,end)?MarkdownLivePreview.FrontMatterOffset(source):0;
        if(offset>=end)return true;
        var row=new BracketRows {start=offset,first=' '};
        var buffer=chunks.Buffer;
        int carry=0;
        bool cr=false;
        while(offset<end){
            int count=Math.Min(MarkdownLivePreview.ParseLimit,end-offset);
            chunks.Copy(offset,carry,count);
            int from=0;
            for(int i=carry;i<carry+count;i++){
                char c=buffer[i];
                if(cr){
                    cr=false;
                    if(c=='\n'){row.start++;from=i+1;continue;}
                }
                if(c=='\r'||c=='\n'||c=='\u2028'||c=='\u2029'){
                    int at=offset+(i-carry);
                    if(!row.Finish(at,buffer,from,visit))return false;
                    cr=c=='\r';
                    row.start=at+1;row.first=' ';row.bracket=row.pipe=false;
                    from=i+1;
                }else{
                    if(c=='|')row.pipe=true;
                    if(c=='[')row.bracket=true;
                    if(row.first==' '&&c!=' '&&c!='\t')row.first=c;
                }
            }
            offset+=count;
            carry=Math.Min(MarkdownLivePreview.ParseLimit,carry+count-from);
            if(from!=0&&carry!=0)Array.Copy(buffer,from,buffer,0,carry);
        }
        return row.Finish(end,buffer,0,visit);
    }
    bool Finish(int end,char[] buffer,int index,Visit visit){
        int length=end-start;
        bool code=fence!='\0';
        if(!code&&(first=='$'||first=='<'||bracket&&pipe))return false;
        if(first=='`'||first=='~'){
            if(length>MarkdownLivePreview.ParseLimit)return false;
            var head=buffer;
            if(index!=0){
                if(fenceText==null)fenceText=new char[Math.Min(buffer.Length,MarkdownLivePreview.ParseLimit)];
                Array.Copy(buffer,index,fenceText,0,length);
                head=fenceText;
            }
            char marker;int width;bool blank;
            if(MarkdownLivePreview.TryReadFence(head,length,out marker,out width,out blank)){
                if(!code){
                    fence=marker;fenceLength=width;
                    if(!blank&&MathRender.IsMathFence(new string(head,0,length),out marker,out width))return false;
                }else if(marker==fence&&width>=fenceLength&&blank)fence='\0';
                code=true;
            }
        }
        visit(start,length,bracket&&!code,first==' ',buffer,index);
        return true;
    }
}
internal static class DocumentStats {
    internal const int MaxChars=2000000;
    internal struct StatsResult {
        internal int NonWhitespaceChars,Words,Lines,ChecklistDone,ChecklistTotal;
        internal bool Truncated;
        internal int ChecklistPercent {
            get {
                if(ChecklistTotal<=0||ChecklistDone<=0)return 0;
                if(ChecklistDone>=ChecklistTotal)return 100;
                return Math.Max(1,Math.Min(99,(int)Math.Round(ChecklistDone*100.0/ChecklistTotal)));
            }
        }
    }
    sealed class CachedStats {
        internal WeakReference Version;
        internal int Offset,FrontLines,Limit,TotalLines;
        internal bool IncludeChecklist;
        internal StatsResult Result;
    }
    static CachedStats last;
    enum AsciiKind : byte { Word, Space, Punctuation }
    static readonly AsciiKind[] ascii=AsciiKinds();
    static AsciiKind[] AsciiKinds(){
        var kinds=new AsciiKind[128];
        for(int i=0;i<kinds.Length;i++)
            kinds[i]=Char.IsWhiteSpace((char)i)?AsciiKind.Space:Char.IsPunctuation((char)i)?AsciiKind.Punctuation:AsciiKind.Word;
        return kinds;
    }
    internal static StatsResult Compute(ITextSource source,int frontMatterOffset,int frontMatterLines,int maxChars,bool includeChecklist=false){
        if(source==null)throw new ArgumentNullException("source");
        int length=source.TextLength;
        int offset=Math.Max(0,Math.Min(frontMatterOffset,length));
        int frontLines=Math.Max(0,frontMatterLines);
        int limit=Math.Max(0,Math.Min(maxChars,MaxChars));
        var document=source as TextDocument;
        return ComputeCore(source,offset,frontLines,limit,document==null?-1:document.LineCount,includeChecklist);
    }
    internal static StatsResult Compute(ITextSource source,int frontMatterOffset,int frontMatterLines,int maxChars,int totalLines,bool includeChecklist=false){
        if(source==null)throw new ArgumentNullException("source");
        if(totalLines<0)throw new ArgumentOutOfRangeException("totalLines");
        return ComputeCore(source,Math.Max(0,Math.Min(frontMatterOffset,source.TextLength)),Math.Max(0,frontMatterLines),Math.Max(0,Math.Min(maxChars,MaxChars)),totalLines,includeChecklist);
    }
    static StatsResult ComputeCore(ITextSource source,int offset,int frontLines,int limit,int totalLines,bool includeChecklist){
        var version=source.Version;var cached=last;
        if(version!=null&&cached!=null&&cached.Offset==offset&&cached.FrontLines==frontLines&&cached.Limit==limit&&cached.TotalLines==totalLines&&cached.IncludeChecklist==includeChecklist&&Object.ReferenceEquals(cached.Version.Target,version))return cached.Result;
        int available=source.TextLength-offset,remaining=Math.Min(available,limit);
        int scanEnd=offset+remaining;
        var result=new StatsResult {Truncated=remaining<available};
        bool countLines=totalLines<0&&!result.Truncated;
        result.Lines=totalLines>=0?Math.Max(0,totalLines-frontLines):countLines?(available>0||frontLines==0?1:0):-1;
        if(remaining>0){
            var chunks=new MarkdownChunks(source,includeChecklist?scanEnd:remaining);
            var buffer=chunks.Buffer;bool inWord=false;char previous='\0';
            int words=0,characters=0;
            while(remaining>0){
                int count=Math.Min(buffer.Length,remaining);
                chunks.Copy(scanEnd-remaining,0,count);
                remaining-=count;
                for(int i=0;i<count;i++){
                    char c=buffer[i];
                    char before=previous;previous=c;
                    bool high=Char.IsHighSurrogate(before),continuation=high&&Char.IsLowSurrogate(c);
                    if(high&&!continuation&&!inWord){words++;inWord=true;}
                    if(c<128){
                        AsciiKind kind=ascii[c];
                        if(kind==AsciiKind.Space){
                            if(countLines&&(c=='\r'||c=='\n'&&before!='\r'))result.Lines++;
                            inWord=false;
                        }else{
                            characters++;
                            if(!inWord&&kind==AsciiKind.Word){words++;inWord=true;}
                        }
                        continue;
                    }
                    if(c>='가'&&c<='힣'){
                        characters++;
                        if(!inWord){words++;inWord=true;}
                        continue;
                    }
                    if(Char.IsWhiteSpace(c)){inWord=false;continue;}
                    if(!continuation)characters++;
                    if(Char.IsHighSurrogate(c))continue;
                    int scalar=continuation?Char.ConvertToUtf32(before,c):c;
                    if(IsWordPunctuation(scalar))continue;
                    if(IsSingleCharWord(scalar)){words++;inWord=false;}
                    else if(!inWord){words++;inWord=true;}
                }
            }
            result.Words=words+(Char.IsHighSurrogate(previous)&&!inWord?1:0);
            result.NonWhitespaceChars=characters;
            if(includeChecklist)CountChecklists(source,offset,scanEnd,chunks,ref result);
        }
        if(version!=null)last=new CachedStats {Version=new WeakReference(version),Offset=offset,FrontLines=frontLines,Limit=limit,TotalLines=totalLines,IncludeChecklist=includeChecklist,Result=result};
        return result;
    }
    static void CountChecklists(ITextSource source,int offset,int scanEnd,MarkdownChunks chunks,ref StatsResult result){
        if(scanEnd<=offset)return;
        int done=0,total=0;
        bool cutAtEnd=scanEnd<source.TextLength;
        char next=cutAtEnd?source.GetCharAt(scanEnd):'\n';
        bool partial=next!='\r'&&next!='\n';
        if(cutAtEnd&&BracketRows.PossibleFrontMatter(source,scanEnd))source=source.CreateSnapshot(0,scanEnd);
        bool simple=BracketRows.TryWalk(source,scanEnd,chunks,delegate(int start,int length,bool candidate,bool blank,char[] buffer,int index){
            if(!candidate||start<offset||length>MarkdownLivePreview.ParseLimit||partial&&start+length>=scanEnd)return;
            CountTask(buffer,index,index+Math.Min(length,MarkdownLivePreview.ParseLimit),ref total,ref done);
        });
        if(!simple){
            total=done=0;
            ITextSource bounded=scanEnd<source.TextLength?source.CreateSnapshot(0,scanEnd):source;
            MarkdownLivePreview.WalkBlocks(bounded,System.Threading.CancellationToken.None,delegate(MarkdownLivePreview.StreamBlockLine entry){
                if(entry.Offset<offset||partial&&entry.Offset+entry.Length>=scanEnd)return;
                string line=entry.Text;
                if(String.IsNullOrEmpty(line)||line.IndexOf('[')<0)return;
                var block=entry.Block;
                if(!block.StateKnown||block.IsVerbatim||block.InTable||!MarkdownLivePreview.HtmlOnlyDetails(block.Before)||!MarkdownLivePreview.HtmlOnlyDetails(block.After)||block.Kind==MarkdownLivePreview.LineBlockKind.Code)return;
                var quote=MarkdownLivePreview.QuoteMarkers(line);
                MarkdownLivePreview.ListPrefix list;
                if(MarkdownLivePreview.ReadList(line,quote.BodyStart,out list)&&list.Task){
                    total++;
                    if(list.Checked)done++;
                }
            });
        }
        result.ChecklistDone=done;
        result.ChecklistTotal=total;
    }
    static void CountTask(char[] line,int p,int end,ref int total,ref int done){
        while(p<end&&(line[p]==' '||line[p]=='\t'))p++;
        for(int depth=0;depth<MarkdownLivePreview.MaxQuoteMarkers&&p<end&&line[p]=='>';depth++){
            p++;
            if(p<end&&(line[p]==' '||line[p]=='\t'))p++;
        }
        while(p<end&&(line[p]==' '||line[p]=='\t'))p++;
        if(end-p<5||line[p]!='-'&&line[p]!='+'&&line[p]!='*')return;
        p++;
        if(line[p]!=' '&&line[p]!='\t')return;
        do{p++;}while(p<end&&(line[p]==' '||line[p]=='\t'));
        if(end-p<3||line[p]!='['||line[p+2]!=']'||p+3<end&&(line[p+3]=='('||line[p+3]=='['))return;
        char mark=line[p+1];
        if(mark!=' '&&mark!='x'&&mark!='X')return;
        total++;
        if(mark!=' ')done++;
    }
    static bool IsWordPunctuation(int c){return c<0x10000&&Char.IsPunctuation((char)c);}
    static bool IsSingleCharWord(int c){
        return (c>=0x20000&&c<=0x2A6DF)||(c>=0x2A700&&c<=0x2EE5F)||
            (c>=0x2F800&&c<=0x2FA1F)||(c>=0x30000&&c<=0x3347F)|| (c>='぀'&&c<='ヿ')||(c>='ㇰ'&&c<='ㇿ')||
            (c>='㐀'&&c<='䶿')||(c>='一'&&c<='鿿')||
            (c>='豈'&&c<='﫿')||(c>='･'&&c<='ﾟ');
    }
}
}
