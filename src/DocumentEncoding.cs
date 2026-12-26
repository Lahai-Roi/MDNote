using System;using System.IO;using System.Text;using System.Threading;using System.Windows;using System.Windows.Controls;
using System.Runtime.InteropServices;
using ICSharpCode.AvalonEdit;using ICSharpCode.AvalonEdit.Document;using ICSharpCode.AvalonEdit.Editing;
namespace MDNote {
internal static class DocumentEncoding {
    internal static bool IsLegacyCodePage(int codePage){
        return codePage>0&&codePage!=65001&&codePage!=1200&&codePage!=1201&&codePage!=12000&&codePage!=12001;
    }
    internal static int? InferredLegacyCodePage(int? explicitCodePage,Encoding knownEncoding){
        if(explicitCodePage.HasValue||knownEncoding==null)return null;
        return IsLegacyCodePage(knownEncoding.CodePage)?(int?)knownEncoding.CodePage:null;
    }
}
internal static class NewlineConverter {
    internal static string Caption(string newline){return newline=="\r\n"?"CRLF":newline=="\r"?"CR":"LF";}
    internal const string DefaultNewline="\n";
    internal static string RestoreChoice(string value,string detected,string stored,string loadedFingerprint,string storedFingerprint){
        if(detected==DefaultNewline&&(stored=="\r\n"||stored=="\r")&&!String.IsNullOrEmpty(storedFingerprint)
            &&String.Equals(loadedFingerprint,storedFingerprint,StringComparison.Ordinal)&&value.IndexOf('\n')<0&&value.IndexOf('\r')<0)return stored;
        return detected;
    }
    internal static string ForLine(TextDocument document,DocumentLine line,string selectedNewline=DefaultNewline){
        string found=DelimiterAt(document,line.EndOffset,line.DelimiterLength);
        if(found!=null)return found;
        var previous=line.PreviousLine;
        return (previous==null?null:DelimiterAt(document,previous.EndOffset,previous.DelimiterLength))??selectedNewline;
    }
    internal static string DelimiterAt(char current,char next){return current=='\n'?"\n":current=='\r'?(next=='\n'?"\r\n":"\r"):null;}
    internal static string DelimiterAt(TextDocument document,int start,int length){
        return length==0?null:length==2?"\r\n":DelimiterAt(document.GetCharAt(start),'\0');
    }
    static byte DelimiterCode(string newline){return (byte)(newline=="\r\n"?3:newline=="\r"?2:1);}
    static string DelimiterFromCode(byte code){return code==3?"\r\n":code==2?"\r":"\n";}
    internal static void Normalize(TextDocument document,string targetNewline,out string previousNewline,out byte[] previousMixed,SourceEditor editor=null){
        Apply(document,targetNewline,null,null,null,true,out previousNewline,out previousMixed,editor);
    }
    internal static bool Replay(TextDocument document,string targetNewline,string expectedNewline,byte[] targetMixed,byte[] expectedMixed,SourceEditor editor=null){
        string previous;byte[] mixed;
        return Apply(document,targetNewline,expectedNewline,targetMixed,expectedMixed,false,out previous,out mixed,editor);
    }
    static readonly StringTextSource InsertCr=new StringTextSource("\r"),InsertLf=new StringTextSource("\n");
    struct DelimiterEdits {
        internal int First,Count;
        internal int[] Offsets;
        internal byte Before,After;
        internal byte[] BeforeMixed,AfterMixed;
        internal byte From(int i){return BeforeMixed==null?Before:BeforeMixed[First+i];}
        internal byte To(int i){return AfterMixed==null?After:DelimiterCode(DelimiterFromCode(AfterMixed[First+i]));}
        internal static char Insertion(byte from,byte to){return from==3?'\0':to==3?(from==1?'\r':'\n'):to==1?'\n':'\r';}
    }
    static char[] spareRopeBlock;
    static void ReplaceUntracked(TextDocument document,DelimiterEdits edits){
        var map=new OffsetChangeMap();
        int count=edits.Count;
        for(int i=count-1;i>=0;i--){
            byte from=edits.From(i),to=edits.To(i);
            if(from!=to&&(from==3||to==3))map.Add(new OffsetChangeMapEntry(edits.Offsets[i],from==3?1:0,to==3?1:0));
        }
        map.Freeze();
        const int blockChars=16384;
        char[] buffer=Interlocked.Exchange(ref spareRopeBlock,null)??new char[Math.Min(document.TextLength,blockChars)];
        RopeTextSource replacement;
        try{replacement=ConvertBreaks(document,edits,buffer);}
        finally{
            if(buffer.Length==blockChars){
                Array.Clear(buffer,0,buffer.Length);
                Interlocked.CompareExchange(ref spareRopeBlock,buffer,null);
            }
        }
        document.Replace(0,document.TextLength,replacement,map);
    }
    static RopeTextSource ConvertBreaks(TextDocument document,DelimiterEdits edits,char[] buffer){
        var rope=new ICSharpCode.AvalonEdit.Utils.Rope<char>();
        int count=edits.Count;
        int position=0,used=0;
        using(var reader=document.CreateReader()){
            for(int i=0;i<=count;i++){
                byte from=i==count?(byte)0:edits.From(i),to=i==count?(byte)0:edits.To(i);
                if(i<count&&from==to)continue;
                bool remove=i<count&&to!=3;
                int end=i==count?document.TextLength:edits.Offsets[i]+(remove?1:0);
                while(position<end){
                    int n=Math.Min(end-position,buffer.Length-used);
                    if(reader.ReadBlock(buffer,used,n)!=n)throw new EndOfStreamException();
                    position+=n;used+=n;
                    if(remove&&position==end)used--;
                    if(used==buffer.Length){rope.InsertRange(rope.Length,buffer,0,used);used=0;}
                }
                if(i==count)break;
                if(from!=3){
                    buffer[used++]=DelimiterEdits.Insertion(from,to);
                    if(used==buffer.Length){rope.InsertRange(rope.Length,buffer,0,used);used=0;}
                }
            }
        }
        if(used>0)rope.InsertRange(rope.Length,buffer,0,used);
        return new RopeTextSource(rope);
    }
    static bool Apply(TextDocument document,string targetNewline,string expectedNewline,byte[] targetMixed,byte[] expectedMixed,bool captureMixed,out string previousNewline,out byte[] previousMixed,SourceEditor editor){
        previousNewline=null;previousMixed=null;
        int count=document.LineCount-1;
        if(count==0)return expectedMixed==null&&targetMixed==null;
        var edits=new DelimiterEdits();
        int changed=0,offset=0,delimiter=0;
        var line=document.GetLineByNumber(1);
        for(int lineIndex=0;lineIndex<count;lineIndex++,line=line.NextLine){
            offset+=line.TotalLength;
            int start=offset-line.DelimiterLength;
            string found=DelimiterAt(document,start,line.DelimiterLength);
            if(found==null)continue;
            if(expectedMixed!=null){
                if(delimiter>=expectedMixed.Length||expectedMixed[delimiter]!=DelimiterCode(found))return false;
            }else if(expectedNewline!=null&&expectedNewline!=found)return false;
            if(targetMixed!=null&&delimiter>=targetMixed.Length)return false;
            if(previousMixed==null&&expectedMixed==null&&previousNewline!=null&&previousNewline!=found){
                if(!captureMixed)return false;
                previousMixed=new byte[count];
                byte first=DelimiterCode(previousNewline);
                for(int n=0;n<delimiter;n++)previousMixed[n]=first;
                previousNewline=null;
            }
            if(previousMixed!=null)previousMixed[delimiter]=DelimiterCode(found);
            else if(delimiter==0)previousNewline=found;
            string target=targetMixed==null?targetNewline:DelimiterFromCode(targetMixed[delimiter]);
            if(found!=target){
                if(edits.Offsets==null){edits.First=delimiter;edits.Offsets=new int[count-delimiter];}
                if(found[0]=='\r'&&target[0]=='\r')start++;
                changed++;
            }
            if(edits.Offsets!=null)edits.Offsets[delimiter-edits.First]=start;
            delimiter++;
        }
        if(delimiter==0)return expectedMixed==null&&targetMixed==null;
        if(expectedMixed!=null&&delimiter!=expectedMixed.Length||targetMixed!=null&&delimiter!=targetMixed.Length)return false;
        if(previousMixed!=null&&delimiter!=previousMixed.Length)Array.Resize(ref previousMixed,delimiter);
        if(changed!=0){
            edits.Count=delimiter-edits.First;
            edits.Before=DelimiterCode(previousNewline);
            edits.BeforeMixed=expectedMixed??previousMixed;
            edits.After=DelimiterCode(targetNewline);
            edits.AfterMixed=targetMixed;
            object marks=LineMarks.Capture(document);
            Action apply=delegate{
                if(changed>1&&editor==null&&marks==null&&document.LineTrackers.Count==0){
                    ReplaceUntracked(document,edits);
                    return;
                }
                for(int i=edits.Count-1;i>=0;i--){
                    byte from=edits.From(i),to=edits.To(i);
                    if(from==to)continue;
                    char insert=DelimiterEdits.Insertion(from,to);
                    document.Replace(edits.Offsets[i],to==3?0:1,insert=='\r'?InsertCr:insert=='\n'?InsertLf:StringTextSource.Empty);
                }
            };
            try{
                if(editor!=null)editor.RunBulkUpdate(apply);
                else using(document.RunUpdate()){apply();}
            }finally{
                LineMarks.Restore(document,marks);
            }
        }
        return true;
    }
    internal struct SelectionState {
        TextViewPosition start,end,caret;bool empty,rectangle;
        internal static SelectionState Capture(SourceEditor editor){
            var area=editor.TextArea;var selection=area.Selection;var box=selection as RectangleSelection;
            bool rows=RectangleSelectionHelper.HasMultipleRows(box);
            return new SelectionState {start=selection.StartPosition,end=selection.EndPosition,caret=area.Caret.Position,empty=rows||selection.IsEmpty,rectangle=box!=null&&!rows};
        }
        static int Offset(TextDocument document,TextViewPosition position){
            var line=document.GetLineByNumber(Math.Max(1,Math.Min(position.Line,document.LineCount)));
            return line.Offset+Math.Max(0,Math.Min(position.Column-1,line.Length));
        }
        internal void Restore(SourceEditor editor){
            var area=editor.TextArea;var document=editor.Document;
            area.Caret.Position=caret;
            if(rectangle)area.Selection=new RectangleSelection(area,start,end);
            else if(empty)area.ClearSelection();
            else area.Selection=Selection.Create(area,Offset(document,start),Offset(document,end));
        }
    }
}
public partial class MainWindow {
string savedNewline {get{return History.SavedNewline;}set{History.SavedNewline=value;}}
internal string DocumentNewlineCaption {get{return NewlineConverter.Caption(documentNewline);}}
internal bool CanToggleDocumentNewline {get{return NewlineToggleAvailable&&!documentOperationBusy&&source.Document!=null&&!source.Document.IsInUpdate;}}
internal bool NewlineToggleAvailable {get{return editing&&!loading&&!SaveAlreadyPending&&source!=null;}}
internal void ToggleDocumentNewline(){
    if(!CanToggleDocumentNewline)return;
    RunAfterCompositionOrNow(delegate{
        if(!CanToggleDocumentNewline||CompositionOwnsStore())return;
        source.EndTypingRun();
        string before=documentNewline,after=before=="\r\n"?"\n":"\r\n",beforeBuffer;
        byte[] beforeMixed;
        var selection=NewlineConverter.SelectionState.Capture(source);
        double top=source.VerticalOffset,left=source.HorizontalOffset;
        bool applying=DocumentHistory.Applying;
        loading=true;DocumentHistory.Applying=true;
        try{
            NewlineConverter.Normalize(source.Document,after,out beforeBuffer,out beforeMixed,source);
            documentNewline=after;selection.Restore(source);
        }finally{DocumentHistory.Applying=applying;loading=false;}
        History.RecordNewlineToggle(before,after,beforeBuffer,beforeMixed,selection);
        SyncSourceHistorySnapshot();RefreshAfterNewlineChange(top,left);UpdateTools();
    });
}
void RefreshAfterNewlineChange(double top,double left){
    sourceOutlineDirty=true;UpdateTitle();if(searchTextPending)RefreshSearchNow();RefreshOutline();
    if(tocData!=null&&livePreview!=null&&LivePreviewAttached&&livePreview.TocSeen)EnsureTocHeadingsSoon();
    source.Focus();
    if(caretRowCheck!=null&&caretRowCheck.Status==System.Windows.Threading.DispatcherOperationStatus.Pending){caretRowCheck.Abort();caretRowCheck=null;}
    source.UpdateLayout();source.ScrollToVerticalOffset(top);source.ScrollToHorizontalOffset(left);
}
static bool FormatMismatch(string filename,bool textMode){string extension=Path.GetExtension(filename).ToLowerInvariant();return (extension==".txt"&&!textMode)||((extension==".md"||extension==".markdown")&&textMode);}
internal static int AnsiCodePage(){int page;try{page=Encoding.Default.CodePage;if(page==65001||page<=0)page=System.Globalization.CultureInfo.CurrentUICulture.TextInfo.ANSICodePage;}catch(Exception){page=1252;}return page==65001||page<=0?1252:page;}
static Encoding StrictEncoding(int index){switch(index){case 1:return new UTF8Encoding(true,true);case 2:return new UnicodeEncoding(false,true,true);case 4:return new UnicodeEncoding(true,true,true);case 3:return Encoding.GetEncoding(AnsiCodePage(),EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);default:return new UTF8Encoding(false,true);}}
internal static string EncodingCaption(Encoding encoding){
    switch(encoding.CodePage){
        case 65001:return encoding.GetPreamble().Length>0?"UTF-8 (BOM)":"UTF-8";
        case 1200:return "UTF-16 LE";
        case 1201:return "UTF-16 BE";
        case 12000:return "UTF-32 LE";
        case 12001:return "UTF-32 BE";
        case 949:return "ANSI (CP949)";
        case 932:return "Shift JIS";
        case 936:return "GBK";
        case 950:return "Big5";
        case 1252:return "Windows-1252";
        default:return encoding.WebName.ToUpperInvariant()+" (CP"+encoding.CodePage+")";
    }
}
static string EncodingCaptionForCodePage(int codePage){
    try{return EncodingCaption(codePage==65001?new UTF8Encoding(false):Encoding.GetEncoding(codePage));}catch(Exception){return "CP"+codePage;}
}
internal static string SaveEncodingCaption(int index){return index==3?"ANSI (CP"+AnsiCodePage()+")":EncodingCaption(StrictEncoding(index));}
static string ChooseNewline(int crlf,int lf,int cr){return crlf==0&&lf==0?(cr>0?"\r":NewlineConverter.DefaultNewline):crlf>=lf?"\r\n":"\n";}
static string DetectNewline(string value){
    if(value.IndexOf('\r')<0)return NewlineConverter.DefaultNewline;
    int crlf=0,lf=0,cr=0;
    for(int i=0;i<value.Length;i++){
        string found=NewlineConverter.DelimiterAt(value[i],i+1<value.Length?value[i+1]:'\0');
        if(found=="\r\n"){crlf++;i++;}else if(found=="\n")lf++;else if(found=="\r")cr++;
    }
    return ChooseNewline(crlf,lf,cr);
}
static string NormalizeLineEndings(string value,string newline){
    if(newline=="\n"&&value.IndexOf('\r')<0||newline=="\r"&&value.IndexOf('\n')<0)return value;
    StringBuilder converted=null;int run=0;
    for(int i=0;i<value.Length;i++){
        string found=NewlineConverter.DelimiterAt(value[i],i+1<value.Length?value[i+1]:'\0');
        if(found==null)continue;
        if(found!=newline){
            if(converted==null)converted=new StringBuilder(value.Length);
            converted.Append(value,run,i-run).Append(newline);run=i+found.Length;
        }
        i+=found.Length-1;
    }
    return converted==null?value:converted.Append(value,run,value.Length-run).ToString();
}
static string SaveAsDefaultPath(string documentPath,string recoveredOriginal,bool mismatch,bool plain){
    string original=documentPath;
    if(original==null||original.Length==0)original=recoveredOriginal;
    if(original==null||original.Length==0)return null;
    if(!mismatch)return original;
    string directory=Path.GetDirectoryName(original);
    if(directory==null)return null;
    string stem=Path.GetFileNameWithoutExtension(original);
    if(directory.Length==0)return stem.Length==0?null:stem+(plain?".txt":".md");
    return Path.Combine(directory,stem+(plain?".txt":".md"));
}

// StreamReader's BOM autodetection can replace the strict decoder with a permissive one.
static string ReadTextFile(string name,out Encoding encoding){string version;return ReadTextFileVersion(name,out encoding,out version);}
static string ReadTextFileVersion(string name,out Encoding encoding,out string version){byte[] bytes;string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,null,false,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
static string ReadTextFileVersion(string name,out Encoding encoding,out string version,out byte[] bytes){string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,null,true,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
static string ReadTextFileForOpen(string name,int? codePage,out Encoding encoding,out string version,out byte[] bytes,out string newline,out bool alreadyNormalized){return ReadTextStreamVersion(name,codePage,true,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
const int ReadChunkBytes=16384;
const int MaxBufferedChars=8*1024*1024;
static string ReadTextStreamVersion(string name,int? codePage,bool needMixedBytes,out Encoding encoding,out string version,out byte[] bytes,out string newline,out bool alreadyNormalized,Action<DiskStamp> takeStamp=null,CancellationToken cancellation=default(CancellationToken),int? inferredCodePage=null,string expectedFingerprint=null){
    cancellation.ThrowIfCancellationRequested();
    using(var stream=new FileStream(name,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1,FileOptions.SequentialScan)){
        cancellation.ThrowIfCancellationRequested();
        if(takeStamp!=null)takeStamp(DiskFile.StampFromHandle(name,stream.SafeFileHandle,null));
        long limit=stream.Length;
        byte[] byteBuf=new byte[(int)Math.Min(limit,ReadChunkBytes)];
        int firstCount=ReadStreamChunk(stream,byteBuf,byteBuf.Length,cancellation);
        int offset=0,detected=0;
        if(codePage!=1200&&firstCount>=4&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE&&byteBuf[2]==0&&byteBuf[3]==0){offset=4;detected=12000;}
        else if(firstCount>=4&&byteBuf[0]==0&&byteBuf[1]==0&&byteBuf[2]==0xFE&&byteBuf[3]==0xFF){offset=4;detected=12001;}
        else if(firstCount>=3&&byteBuf[0]==0xEF&&byteBuf[1]==0xBB&&byteBuf[2]==0xBF){offset=3;detected=65001;}
        else if(firstCount>=2&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE){offset=2;detected=1200;}
        else if(firstCount>=2&&byteBuf[0]==0xFE&&byteBuf[1]==0xFF){offset=2;detected=1201;}
        bool bom=offset>0;
        if(bom&&codePage.HasValue&&detected!=codePage.Value)throw new InvalidDataException(TranslatedText(SavedLanguage(),"선택한 인코딩과 파일의 BOM이 다릅니다. 자동 감지 또는 BOM에 맞는 인코딩을 선택해 주세요."));
        int? inferredLegacy=!codePage.HasValue&&!bom&&inferredCodePage.HasValue&&!String.IsNullOrEmpty(expectedFingerprint)&&DocumentEncoding.IsLegacyCodePage(inferredCodePage.Value)?inferredCodePage:null;
        int selectedPage=codePage??(bom?detected:(inferredLegacy??65001));
        switch(selectedPage){
            case 65001:encoding=new UTF8Encoding(bom,true);break;
            case 1200:encoding=new UnicodeEncoding(false,bom,true);break;
            case 1201:encoding=new UnicodeEncoding(true,bom,true);break;
            case 12000:encoding=new UTF32Encoding(false,bom,true);break;
            case 12001:encoding=new UTF32Encoding(true,bom,true);break;
            default:encoding=Encoding.GetEncoding(selectedPage,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);break;
        }
        string text;
        int crlf,lf,cr;
        bool automatic=!bom&&!codePage.HasValue;
        for(;;){
            try{
                text=DecodeStreamText(stream,byteBuf,firstCount,offset,limit,encoding,inferredLegacy.HasValue?expectedFingerprint:null,out version,out crlf,out lf,out cr,cancellation);
                if(text!=null)break;
            }catch(DecoderFallbackException){
                if(!automatic)throw;
            }
            cancellation.ThrowIfCancellationRequested();
            automatic=inferredLegacy.HasValue;
            encoding=automatic?(Encoding)new UTF8Encoding(false,true):StrictEncoding(3);
            inferredLegacy=null;
            stream.Position=0;
            firstCount=ReadStreamChunk(stream,byteBuf,byteBuf.Length,cancellation);
        }
        cancellation.ThrowIfCancellationRequested();
        newline=ChooseNewline(crlf,lf,cr);
        alreadyNormalized=newline=="\r"||(newline=="\r\n"?(lf==0&&cr==0):(crlf==0&&cr==0));
        bytes=null;
        if(!alreadyNormalized&&needMixedBytes){
            long len=stream.Position;
            if(len<=Int32.MaxValue){
                stream.Position=0;
                bytes=new byte[(int)len];
                if(ReadStreamChunk(stream,bytes,bytes.Length,cancellation)!=bytes.Length||!String.Equals(FileVersion.Of(bytes),version,StringComparison.Ordinal))
                    throw new IOException(new System.ComponentModel.Win32Exception(1237).Message);
                cancellation.ThrowIfCancellationRequested();
            }
        }
        return text;
    }
}
static int ReadStreamChunk(FileStream stream,byte[] buffer,int count,CancellationToken cancellation){
    int total=0;
    while(total<count){
        cancellation.ThrowIfCancellationRequested();
        int n=stream.Read(buffer,total,Math.Min(ReadChunkBytes,count-total));
        if(n<=0)break;
        total+=n;
    }
    cancellation.ThrowIfCancellationRequested();
    return total;
}
sealed class DecodedBuffer {
    string value;
    int written;
    internal DecodedBuffer(int length){value=new string('\0',length);}
    internal void Append(char[] chars,int count){
        if(count>value.Length-written)throw new IOException(new System.ComponentModel.Win32Exception(1237).Message);
        var pin=GCHandle.Alloc(value,GCHandleType.Pinned);
        try{Marshal.Copy(chars,0,IntPtr.Add(pin.AddrOfPinnedObject(),checked(written*sizeof(char))),count);}
        finally{pin.Free();}
        written+=count;
    }
    internal string Finish(){
        string result=value;value=null;
        return written==result.Length?result:result.Substring(0,written);
    }
}
sealed class DecodePages {
    const int PageChars=2*ReadChunkBytes;
    static DecodePages spare;
    readonly char[][] blocks=new char[MaxBufferedChars/PageChars][];
    readonly int[] used=new int[MaxBufferedChars/PageChars];
    int page,length;
    internal static DecodePages Rent(){return Interlocked.Exchange(ref spare,null)??new DecodePages();}
    internal void Decode(Decoder decoder,byte[] bytes,int start,int end,bool last,ref int crlf,ref int lf,ref int cr,ref bool pendingCr){
        bool complete;
        do{
            if(used[page]>=PageChars)page++;
            int at=used[page],read,decoded;
            char[] block=blocks[page]??(blocks[page]=new char[PageChars+1]);
            decoder.Convert(bytes,start,end-start,block,at,block.Length-at,last,out read,out decoded,out complete);
            start+=read;
            if(decoded==0)continue;
            CountStreamNewlines(block,at,at+decoded,ref crlf,ref lf,ref cr,ref pendingCr);
            used[page]+=decoded;
            length+=decoded;
        }while(!complete);
    }
    internal string Finish(CancellationToken cancellation){
        if(length==0)return "";
        if(page==0)return new string(blocks[0],0,length);
        var result=new DecodedBuffer(length);
        for(int i=0;i<=page;i++){
            cancellation.ThrowIfCancellationRequested();
            result.Append(blocks[i],used[i]);
        }
        return result.Finish();
    }
    internal void Release(){
        for(int i=0;i<=page;i++){
            if(blocks[i]!=null)Array.Clear(blocks[i],0,blocks[i].Length);
            used[i]=0;
        }
        page=length=0;
        Interlocked.CompareExchange(ref spare,this,null);
    }
}
static string DecodeStreamText(FileStream stream,byte[] byteBuf,int firstCount,int firstOffset,long limit,Encoding encoding,string requiredVersion,out string version,out int crlf,out int lf,out int cr,CancellationToken cancellation){
    Decoder decoder=encoding.GetDecoder();
    bool single=firstCount==limit;
    bool wide=!single&&(encoding.CodePage==1200||encoding.CodePage==1201)&&limit<=Int32.MaxValue;
    bool paged=!single&&!wide&&limit<=MaxBufferedChars&&encoding.GetMaxCharCount((int)limit)<=MaxBufferedChars;
    var result=wide?new DecodedBuffer((int)((limit-firstOffset)/sizeof(char))):null;
    var builder=single||wide||paged?null:new StringBuilder();
    char[] charBuf=paged?null:new char[encoding.GetMaxCharCount(byteBuf.Length)];
    var pages=paged?DecodePages.Rent():null;
    int used=0;
    crlf=0;lf=0;cr=0;
    bool pendingCr=false;
    try{
        using(var hash=FileVersion.CreateHash()){
            int chunkCount=firstCount,byteStart=firstOffset;
            long remaining=limit;
            for(;;){
                cancellation.ThrowIfCancellationRequested();
                if(chunkCount>0)hash.TransformBlock(byteBuf,0,chunkCount,null,0);
                remaining-=chunkCount;
                bool last=chunkCount==0||remaining==0;
                if(paged)pages.Decode(decoder,byteBuf,byteStart,chunkCount,last,ref crlf,ref lf,ref cr,ref pendingCr);
                else{
                    used=decoder.GetChars(byteBuf,byteStart,chunkCount-byteStart,charBuf,0,last);
                    if(used>0){
                        CountStreamNewlines(charBuf,0,used,ref crlf,ref lf,ref cr,ref pendingCr);
                        if(wide)result.Append(charBuf,used);
                        else if(!single)builder.Append(charBuf,0,used);
                    }
                }
                if(last)break;
                cancellation.ThrowIfCancellationRequested();
                byteStart=0;
                chunkCount=stream.Read(byteBuf,0,(int)Math.Min(byteBuf.Length,remaining));
            }
            if(pendingCr)cr++;
            hash.TransformFinalBlock(byteBuf,0,0);
            version=Convert.ToBase64String(hash.Hash);
        }
        cancellation.ThrowIfCancellationRequested();
        if(requiredVersion!=null&&!String.Equals(version,requiredVersion,StringComparison.Ordinal))return null;
        if(single)return new string(charBuf,0,used);
        if(wide)return result.Finish();
        return paged?pages.Finish(cancellation):builder.ToString();
    }finally{
        if(pages!=null)pages.Release();
    }
}
static void CountStreamNewlines(char[] chars,int i,int end,ref int crlf,ref int lf,ref int cr,ref bool pendingCr){
    if(pendingCr){
        pendingCr=false;
        if(chars[i]=='\n'){crlf++;i++;}
        else cr++;
    }
    for(;i<end;i++){
        char c=chars[i];
        if(c>'\r')continue;
        if(c=='\n')lf++;
        else if(c=='\r'){
            if(i+1==end)pendingCr=true;
            else if(chars[i+1]=='\n'){crlf++;i++;}
            else cr++;
        }
    }
}
bool saveInProgress;
bool FormatChangeNeedsAsync(string target,bool changeFormat){
    if(!changeFormat)return false;
    string extension=Path.GetExtension(target).ToLowerInvariant();
    if(extension!=".txt"&&extension!=".md"&&extension!=".markdown")return false;
    bool targetPlain=extension==".txt";
    if(targetPlain==PlainText)return false;
    int length=documentText.Length;if(source.Document.TextLength>length)length=source.Document.TextLength;
    return length>=256*1024;
}
bool SaveToPath(string target,Encoding encoding,bool changeFormat){return SaveToPathCore(target,encoding,changeFormat,null,null,null,null);}
bool SaveToPathCore(string target,Encoding encoding,bool changeFormat,string approvedPath,string approvedVersion=null,string expectedPath=null,string expectedVersion=null){
    FlushDocumentChanges();
    if(!FormatChangeNeedsAsync(target,changeFormat)){
        using(var reservation=ReserveSaveTarget(DiskFile.Resolve(target)))
            return SaveToPathNow(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion,reservation.Target);
    }
    var previous=System.Threading.SynchronizationContext.Current;bool set=Dispatcher.CheckAccess()&&previous==null;
    if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{return WaitForSaveTask(SaveToPathAsyncCore(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion));}
    finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
}
System.Threading.Tasks.Task<bool> SaveToPathAsync(string target,Encoding encoding,bool changeFormat){
    var previous=System.Threading.SynchronizationContext.Current;
    bool set=Dispatcher.CheckAccess()&&previous==null;
    if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{return SaveToPathAsyncCore(target,encoding,changeFormat,null,null,null,null);}
    finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
}
async System.Threading.Tasks.Task<bool> SaveToPathAsyncCore(string target,Encoding encoding,bool changeFormat,string approvedPath,string approvedVersion=null,string expectedPath=null,string expectedVersion=null,Action<bool> afterWrite=null,SaveTargetReservation reservation=null,bool imageRewrite=false,SaveCapture capture=null){
    FlushDocumentChanges();
    if(saveInProgress)return false;
    bool ownReservation=reservation==null;
    if(ownReservation&&(documentOperationBusy||fileOpenRunning))return false;
    if(ownReservation)reservation=ReserveSaveTarget(DiskFile.Resolve(target));
    saveInProgress=true;
    try{
        if(FormatChangeNeedsAsync(target,changeFormat)){
            SetSaveRewriteLock(true);
            bool targetPlain=String.Equals(Path.GetExtension(target),".txt",StringComparison.OrdinalIgnoreCase);
            return await RunModeConversionForSaveAsync(targetPlain,target,reservation.Target,encoding,approvedPath,approvedVersion,expectedPath,expectedVersion,afterWrite);
        }
        bool directSaved=await SaveToPathPreparedAsync(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion,reservation.Target,true,imageRewrite,capture);
        if(afterWrite!=null)afterWrite(directSaved);
        return directSaved;
    }finally{
        saveInProgress=false;
        if(ownReservation){try{SetSaveRewriteLock(false);}finally{reservation.Dispose();StartFileOpenDrain();}}
    }
}
bool SaveToPathNow(string target,Encoding encoding,bool changeFormat,string approvedPath=null,string approvedVersion=null,string expectedPath=null,string expectedVersion=null,DiskFile.Target resolvedTarget=null){
    return SaveToPathPreparedAsync(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion,resolvedTarget,false,false,null).GetAwaiter().GetResult();
}
async System.Threading.Tasks.Task<bool> SaveToPathPreparedAsync(string target,Encoding encoding,bool changeFormat,string approvedPath,string approvedVersion,string expectedPath,string expectedVersion,DiskFile.Target resolvedTarget,bool background,bool imageRewrite,SaveCapture capture){
    bool switched=false;
    string extension=Path.GetExtension(target).ToLowerInvariant();
    if(changeFormat&&(extension==".txt"||extension==".md"||extension==".markdown")){
        bool targetPlain=extension==".txt";
        if(targetPlain!=PlainText){
            // The save needs the converted mode synchronously; the UI toggle can defer it while the IME owns the text store.
            saveConversionDeferred=true;
            bool beforeEditing=editing,beforePreview=preview.IsChecked==true;
            try{FinishComposition();ToggleTextModeNow();}
            catch{RollbackSaveConversionView(beforeEditing,beforePreview);throw;}
            finally{saveConversionDeferred=false;}
            switched=targetPlain==PlainText;
            if(!switched){RollbackSaveConversionView(beforeEditing,beforePreview);return false;}
            try{
                if(background)SetSaveRewriteLock(true);
                await WriteConvertedToPathAsync(CaptureForSave(),target,encoding,true,approvedPath,approvedVersion,expectedPath,expectedVersion,resolvedTarget,background);
            }catch{RollbackSaveConversionView(beforeEditing,beforePreview);throw;}
            return true;
        }
    }
    if(background&&imageRewrite)SetSaveRewriteLock(true);
    await WriteConvertedToPathAsync(capture??CaptureForSave(),target,encoding,false,approvedPath,approvedVersion,expectedPath,expectedVersion,resolvedTarget,background);
    return true;
}
sealed class SaveCapture {
    internal DocumentTab Tab;
    internal SourceEditor Editor;
    internal TextDocument Document;
    internal ITextSourceVersion Version;
    internal string Text,Newline;
    internal bool Plain;
    internal SavedBaseline Baseline;
    internal byte[] OriginalBytes;
}
SaveCapture CaptureForSave(){
    var document=source==null?null:source.Document;
    var capture=new SaveCapture {Tab=activeDocument,Editor=source,Document=document,Version=document==null?null:document.Version,Text=text,Newline=documentNewline,Plain=PlainText};
    if(capture.Text.Length>=SavedBaseline.LargeThresholdChars){
        if(document!=null&&!sourceMirrorOutdated&&document.TextLength==capture.Text.Length)capture.Baseline=SavedBaseline.Capture(document);
        else capture.Baseline=new SavedBaseline(new StringTextSource(capture.Text),null);
    }
    if(!HasUnsavedEdits)capture.OriginalBytes=documentOriginalBytes;
    if(source!=null)source.BreakTypingRun();
    History.SealTypingRun();
    return capture;
}
bool SaveCaptureCurrent(SaveCapture capture){
    return !CompositionOwnsStore()&&Object.ReferenceEquals(capture.Tab,activeDocument)&&Object.ReferenceEquals(capture.Editor,source)
        &&Object.ReferenceEquals(capture.Document,source==null?null:source.Document)
        &&(capture.Document==null||Object.ReferenceEquals(capture.Version,capture.Document.Version));
}
bool CanPreserveSaveBytes(SaveCapture capture,Encoding encoding,bool switched){
    return !switched&&capture.OriginalBytes!=null&&!diskFileMissing&&documentFingerprint!=null&&documentFingerprint!="missing"
        &&encoding.CodePage==documentEncoding.CodePage&&encoding.GetPreamble().Length==documentEncoding.GetPreamble().Length;
}
bool saveRewriteLocked,saveUnlockMeasurementPending;
void SetSaveRewriteLock(bool value){
    if(saveRewriteLocked==value)return;
    saveRewriteLocked=value;documentOperationBusy=value;LayoutMode();UpdateTools();
    if(!value)SchedulePendingTabActivation();
    if(!value&&saveUnlockMeasurementPending){saveUnlockMeasurementPending=false;MeasureFileOpen("editing-unlocked");}
}
async System.Threading.Tasks.Task WriteConvertedToPathAsync(SaveCapture capture,string target,Encoding encoding,bool switched,string approvedPath,string approvedVersion,string expectedPath,string expectedVersion,DiskFile.Target resolvedTarget,bool background=true,Action beforeCommit=null){
    bool plain=capture.Plain;string newline=capture.Newline;
    var tab=capture.Tab;
    var editor=capture.Editor;
    var document=capture.Document;
    var version=capture.Version;
    string original=capture.Text;
    string previousAssetBase=DocumentAssetBasePath(resolvedTarget);
    string baseline=SaveConflictBaseline(resolvedTarget,approvedPath,approvedVersion,expectedPath,expectedVersion);
    byte[] content=CanPreserveSaveBytes(capture,encoding,switched)?capture.OriginalBytes:null;
    bool keepCachedBytes=content!=null;
    if(content==null){
        string output=NormalizeLineEndings(original,newline);
        byte[] preamble=encoding.GetPreamble();byte[] body=encoding.GetBytes(output);
        if(preamble.Length==0)content=body;else{content=new byte[preamble.Length+body.Length];Array.Copy(preamble,0,content,0,preamble.Length);Array.Copy(body,0,content,preamble.Length,body.Length);}
    }
    Action<string> observe=null;
#if PROBES
    if(Program.IsSelfTest&&AtomicWriteObserver!=null){var observer=AtomicWriteObserver;observe=delegate(string phase){if(phase!="writing-temp")observer(phase);};}
#endif
    Func<DiskStamp> commit=delegate{
        string commitVersion=CheckSaveConflict(resolvedTarget,baseline,approvedPath,approvedVersion);
        var stamp=DiskFile.Write(resolvedTarget,content,commitVersion,observe,beforeCommit,captureStamp:true);
        if(stamp.Fingerprint==null)stamp.Fingerprint=FileVersion.Of(content);
        return stamp;
    };
    var committedStamp=background?await System.Threading.Tasks.Task.Run(commit):commit();
    DiscardRestoredSession(tab);
    if(!Object.ReferenceEquals(tab,activeDocument)||!Object.ReferenceEquals(editor,source)||(editor!=null&&!Object.ReferenceEquals(document,editor.Document)))return;
    bool currentPlain=PlainText;
    bool saveCompletedCurrentState=(document==null||Object.ReferenceEquals(version,document.Version))&&currentPlain==plain&&documentNewline==newline;
    documentFingerprint=committedStamp.Fingerprint;documentFingerprintPath=resolvedTarget.Name;
    TakeLoadedFileStamp(documentFingerprintPath,committedStamp);
    if(!keepCachedBytes)documentOriginalBytes=null;
    if(explicitCodePage.HasValue&&(encoding.CodePage!=explicitCodePage.Value||encoding.GetPreamble().Length!=documentEncoding.GetPreamble().Length))explicitCodePage=null;
    bool pathChanged=!SameFullPath(path,target);
    path=target;if(PlainText!=currentPlain)textMode=currentPlain;
    recoveredDocument=false;documentEncoding=encoding;
    bool assetBaseChanged=FolderChangedTo(NormalizedFolder(previousAssetBase),DocumentAssetBasePath());
    if(switched)FinishSaveConversion(tab);
    StoreCommittedBaseline(original,capture.Baseline,newline,plain,saveCompletedCurrentState,assetBaseChanged);
    if(saveCompletedCurrentState){if(source!=null)source.BreakTypingRun();History.SealTypingRun();ForgetRecovery(activeDocument);}
    if(assetBaseChanged)UpdateUndoRedoTools();
    RememberRecent(target);CaptureTab();SaveFilePositionAfterPublish(pathChanged);if(pathChanged||!resolvedTarget.Exists)RefreshFolderSearchAfterNewFile(target);FolderDocumentSaved();UpdateTitle();
}
bool WaitForSaveTask(System.Threading.Tasks.Task<bool> task,int timeoutMilliseconds=300000){
    if(task.IsCompleted)return task.GetAwaiter().GetResult();
    if(!Dispatcher.CheckAccess())return task.GetAwaiter().GetResult();
    var frame=new System.Windows.Threading.DispatcherFrame();
    var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);timer.Interval=TimeSpan.FromMilliseconds(10);
    long started=System.Diagnostics.Stopwatch.GetTimestamp(),modalAtStart=ModalDialogTicks;
    timer.Tick+=delegate{
        if(!task.IsCompleted){
            if(modalDialogDepth>0||fileOpenSaveCommitting)return;
            long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-started-(ModalDialogTicks-modalAtStart);
            if(elapsed*1000.0/System.Diagnostics.Stopwatch.Frequency<timeoutMilliseconds)return;
        }
        timer.Stop();frame.Continue=false;
    };
    timer.Start();
    try{System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
    if(!task.IsCompleted){CancelFileOpen();return false;}
    return task.GetAwaiter().GetResult();
}
System.Threading.Tasks.Task<bool> SaveTaskOnDispatcher(bool saveAs){return SaveOnDispatcher(saveAs,null,null);}
System.Threading.Tasks.Task<bool> RetrySaveOnDispatcher(string approvedPath,string approvedVersion){return SaveOnDispatcher(true,approvedPath,approvedVersion);}
System.Threading.Tasks.Task<bool> SaveOnDispatcher(bool saveAs,string approvedPath,string approvedVersion=null,DiskFile.Target approvedTarget=null){
    var previous=System.Threading.SynchronizationContext.Current;bool set=Dispatcher.CheckAccess()&&previous==null;
    if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{return SaveAsync(saveAs,approvedPath,approvedVersion,approvedTarget);}
    finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
}
}}
