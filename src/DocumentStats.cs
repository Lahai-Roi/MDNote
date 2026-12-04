using System;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal static class TextCount {
    internal static bool IsContinuation(char previous,char current){return previous=='\r'&&current=='\n'||Char.IsSurrogatePair(previous,current);}
    internal static int Characters(string text){int count=0;char previous='\0';foreach(char c in text){if(!IsContinuation(previous,c))count++;previous=c;}return count;}
    internal static int Characters(ITextSource source,int start,int end){return Characters(source,start,end,'\0','\0');}
    static int Characters(ITextSource source,int start,int end,char previous,char next){
        int count=0;
        while(start<end){
            string piece=source.GetText(start,Math.Min(4096,end-start));
            foreach(char c in piece){if(!IsContinuation(previous,c))count++;previous=c;}
            start+=piece.Length;
        }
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
    static bool SplitsPair(TextDocument doc,int offset){return offset>0&&offset<doc.TextLength&&IsContinuation(doc.GetCharAt(offset-1),doc.GetCharAt(offset));}
    internal static int SelectionCharacters(TextDocument doc,int start,int end,int total){
        return DocumentCharacters(doc,start,total)-Characters(doc,end,doc.TextLength)+(SplitsPair(doc,end)?1:0);
    }
}
internal static class DocumentStats {
    internal const int MaxChars=2000000;
    internal struct StatsResult {
        internal int NonWhitespaceChars,Words,Lines;
        internal bool Truncated;
    }
    sealed class CachedStats {
        internal WeakReference Version;
        internal int Offset,FrontLines,Limit,TotalLines;
        internal StatsResult Result;
    }
    static CachedStats last;
    internal static StatsResult Compute(ITextSource source,int frontMatterOffset,int frontMatterLines,int maxChars){
        if(source==null)throw new ArgumentNullException("source");
        int length=source.TextLength;
        int offset=Math.Max(0,Math.Min(frontMatterOffset,length));
        int frontLines=Math.Max(0,frontMatterLines);
        int limit=Math.Max(0,Math.Min(maxChars,MaxChars));
        var document=source as TextDocument;
        return ComputeCore(source,offset,frontLines,limit,document==null?-1:document.LineCount);
    }
    internal static StatsResult Compute(ITextSource source,int frontMatterOffset,int frontMatterLines,int maxChars,int totalLines){
        if(source==null)throw new ArgumentNullException("source");
        if(totalLines<0)throw new ArgumentOutOfRangeException("totalLines");
        return ComputeCore(source,Math.Max(0,Math.Min(frontMatterOffset,source.TextLength)),Math.Max(0,frontMatterLines),Math.Max(0,Math.Min(maxChars,MaxChars)),totalLines);
    }
    static StatsResult ComputeCore(ITextSource source,int offset,int frontLines,int limit,int totalLines){
        var version=source.Version;var cached=last;
        if(version!=null&&cached!=null&&cached.Offset==offset&&cached.FrontLines==frontLines&&cached.Limit==limit&&cached.TotalLines==totalLines&&Object.ReferenceEquals(cached.Version.Target,version))return cached.Result;
        int available=source.TextLength-offset,remaining=Math.Min(available,limit);
        var result=new StatsResult {Truncated=remaining<available};
        bool countLines=totalLines<0&&!result.Truncated;
        result.Lines=totalLines>=0?Math.Max(0,totalLines-frontLines):countLines?(available>0||frontLines==0?1:0):-1;
        if(remaining>0){
            var buffer=new char[Math.Min(4096,remaining)];bool inWord=false;char previous='\0';
            using(var reader=source.CreateReader(offset,remaining)){
                while(remaining>0){
                    int count=reader.Read(buffer,0,Math.Min(buffer.Length,remaining));if(count<=0)break;
                    remaining-=count;
                    for(int i=0;i<count;i++){
                        char c=buffer[i];
                        char before=previous;previous=c;
                        bool continuation=TextCount.IsContinuation(before,c);
                        if(countLines&&(c=='\r'||c=='\n'&&!continuation))result.Lines++;
                        if(!continuation&&Char.IsHighSurrogate(before)&&!inWord){result.Words++;inWord=true;}
                        if(Char.IsWhiteSpace(c)){inWord=false;continue;}
                        if(!continuation)result.NonWhitespaceChars++;
                        if(Char.IsHighSurrogate(c))continue;
                        int scalar=continuation?Char.ConvertToUtf32(before,c):c;
                        if(IsWordPunctuation(scalar))continue;
                        if(IsSingleCharWord(scalar)){result.Words++;inWord=false;}
                        else if(!inWord){result.Words++;inWord=true;}
                    }
                }
            }
            if(Char.IsHighSurrogate(previous)&&!inWord)result.Words++;
        }
        if(version!=null)last=new CachedStats {Version=new WeakReference(version),Offset=offset,FrontLines=frontLines,Limit=limit,TotalLines=totalLines,Result=result};
        return result;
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
