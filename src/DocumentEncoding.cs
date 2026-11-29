using System;using System.IO;using System.Text;using System.Windows;using System.Windows.Controls;
namespace MDNote {public partial class MainWindow {
static bool FormatMismatch(string filename,bool textMode){string extension=Path.GetExtension(filename).ToLowerInvariant();return (extension==".txt"&&!textMode)||((extension==".md"||extension==".markdown")&&textMode);}
// 2.2.0: "ANSI" is the legacy code page of this Windows, as Notepad reads it: CP949 on Korean, GBK
// on Simplified Chinese, Big5 on Traditional Chinese, Shift-JIS on Japanese, Windows-1252 on English
// and Western European, 1251 on Russian, and so on (before 2.2.0 it was CP949 everywhere). With the
// "Beta: UTF-8 worldwide" option the system page is 65001, which the UTF-8 attempt already covered,
// so the UI language's legacy page is used instead.
internal static int AnsiCodePage(){int page;try{page=Encoding.Default.CodePage;if(page==65001||page<=0)page=System.Globalization.CultureInfo.CurrentUICulture.TextInfo.ANSICodePage;}catch(Exception){page=1252;}return page==65001||page<=0?1252:page;}
static Encoding StrictEncoding(int index){switch(index){case 1:return new UTF8Encoding(true,true);case 2:return new UnicodeEncoding(false,true,true);case 4:return new UnicodeEncoding(true,true,true);case 3:return Encoding.GetEncoding(AnsiCodePage(),EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);default:return new UTF8Encoding(false,true);}}
// The Save As combo's "keep" entry names the document's own encoding. It is spelled with the same
// words the Open-with-encoding menu uses, so a Shift-JIS/GBK/Big5/CP1252/UTF-32 document shows a
// name the user already saw there instead of an index the fixed entries cannot express.
static string EncodingCaption(Encoding encoding){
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
    switch(codePage){
        case 65001:return "UTF-8";
        case 1200:return "UTF-16 LE";
        case 1201:return "UTF-16 BE";
        case 12000:return "UTF-32 LE";
        case 12001:return "UTF-32 BE";
        case 949:return "ANSI (CP949)";
        case 932:return "Shift JIS";
        case 936:return "GBK";
        case 950:return "Big5";
        case 1252:return "Windows-1252";
        default:try{return EncodingCaption(Encoding.GetEncoding(codePage));}catch(Exception){return "CP"+codePage;}
    }
}
// The path the Save As dialog starts with: the document's own full path so the dialog opens in its
// folder, the same folder with the converted extension for a format-changing save, and a recovered
// draft's original file while the tab's own path field stays "" (RC9Tests).
static string SaveAsDefaultPath(string documentPath,string recoveredOriginal,bool mismatch,bool plain){
    string original=documentPath;
    if(original==null||original.Length==0)original=recoveredOriginal;
    if(original==null||original.Length==0)return null;
    if(!mismatch)return original;
    /* A recovery record can hold a bare file name (no directory) and a root path has none either.
       The bare name converts in place; a root has no file name to convert, so let SaveAsync pick
       its own default instead of letting Path.Combine throw on a null directory. */
    string directory=Path.GetDirectoryName(original);
    if(directory==null)return null;
    string stem=Path.GetFileNameWithoutExtension(original);
    if(directory.Length==0)return stem.Length==0?null:stem+(plain?".txt":".md");
    return Path.Combine(directory,stem+(plain?".txt":".md"));
}

// StreamReader BOM autodetection replaces a strict decoder with a permissive one.
// Choose the encoding ourselves so malformed BOM documents cannot be silently saved lossy.
static string ReadTextFile(string name,out Encoding encoding){string version;return ReadTextFileVersion(name,out encoding,out version);}
static string ReadTextFileVersion(string name,out Encoding encoding,out string version){byte[] bytes;string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,null,false,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
static string ReadTextFileVersion(string name,out Encoding encoding,out string version,out byte[] bytes){string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,null,true,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
static string ReadTextFileForOpen(string name,int? codePage,out Encoding encoding,out string version,out byte[] bytes,out string newline,out bool alreadyNormalized){return ReadTextStreamVersion(name,codePage,true,out encoding,out version,out bytes,out newline,out alreadyNormalized);}
static string ReadTextStreamVersion(string name,int? codePage,bool needMixedBytes,out Encoding encoding,out string version,out byte[] bytes,out string newline,out bool alreadyNormalized){
    const int ChunkBytes=16384;
    // FileShare.Read as File.ReadAllBytes did: no writer can change the file between the decode/hash pass and the raw-byte pass below.
    using(var stream=new FileStream(name,FileMode.Open,FileAccess.Read,FileShare.Read,ChunkBytes,FileOptions.SequentialScan)){
        byte[] byteBuf=new byte[ChunkBytes];
        int firstCount=ReadStreamChunk(stream,byteBuf);
        int offset=0;
        bool bom=true;
        if(codePage.HasValue){
            int detected=0;
            if(firstCount>=4&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE&&byteBuf[2]==0&&byteBuf[3]==0){offset=4;detected=12000;}
            else if(firstCount>=4&&byteBuf[0]==0&&byteBuf[1]==0&&byteBuf[2]==0xFE&&byteBuf[3]==0xFF){offset=4;detected=12001;}
            else if(firstCount>=3&&byteBuf[0]==0xEF&&byteBuf[1]==0xBB&&byteBuf[2]==0xBF){offset=3;detected=65001;}
            else if(firstCount>=2&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE){offset=2;detected=1200;}
            else if(firstCount>=2&&byteBuf[0]==0xFE&&byteBuf[1]==0xFF){offset=2;detected=1201;}
            else bom=false;
            if(offset>0&&detected!=codePage.Value)throw new InvalidDataException(TranslatedText(SavedLanguage(),"선택한 인코딩과 파일의 BOM이 다릅니다. 자동 감지 또는 BOM에 맞는 인코딩을 선택해 주세요."));
            switch(codePage.Value){
                case 65001:encoding=new UTF8Encoding(offset>0,true);break;
                case 1200:encoding=new UnicodeEncoding(false,offset>0,true);break;
                case 1201:encoding=new UnicodeEncoding(true,offset>0,true);break;
                case 12000:encoding=new UTF32Encoding(false,offset>0,true);break;
                case 12001:encoding=new UTF32Encoding(true,offset>0,true);break;
                default:encoding=Encoding.GetEncoding(codePage.Value,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);break;
            }
        }else{
            if(firstCount>=4&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE&&byteBuf[2]==0&&byteBuf[3]==0){encoding=new UTF32Encoding(false,true,true);offset=4;}
            else if(firstCount>=4&&byteBuf[0]==0&&byteBuf[1]==0&&byteBuf[2]==0xFE&&byteBuf[3]==0xFF){encoding=new UTF32Encoding(true,true,true);offset=4;}
            else if(firstCount>=3&&byteBuf[0]==0xEF&&byteBuf[1]==0xBB&&byteBuf[2]==0xBF){encoding=StrictEncoding(1);offset=3;}
            else if(firstCount>=2&&byteBuf[0]==0xFF&&byteBuf[1]==0xFE){encoding=StrictEncoding(2);offset=2;}
            else if(firstCount>=2&&byteBuf[0]==0xFE&&byteBuf[1]==0xFF){encoding=StrictEncoding(4);offset=2;}
            else{encoding=StrictEncoding(0);bom=false;}
        }
        string text;
        int crlf,lf,cr;
        try{
            text=DecodeStreamText(stream,byteBuf,firstCount,offset,encoding,out version,out crlf,out lf,out cr);
        }catch(DecoderFallbackException){
            if(bom||codePage.HasValue)throw;
            encoding=StrictEncoding(3);
            stream.Position=0;
            firstCount=ReadStreamChunk(stream,byteBuf);
            text=DecodeStreamText(stream,byteBuf,firstCount,0,encoding,out version,out crlf,out lf,out cr);
        }
        if(crlf==0&&lf==0){newline=cr>0?"\r":"\n";alreadyNormalized=true;}
        else{
            newline=crlf>=lf?"\r\n":"\n";
            alreadyNormalized=newline=="\r\n"?(lf==0&&cr==0):(crlf==0&&cr==0);
        }
        bytes=null;
        if(!alreadyNormalized&&needMixedBytes){
            stream.Position=0;
            long len=stream.Length;
            if(len>0&&len<=Int32.MaxValue){
                bytes=new byte[(int)len];
                int got=0;
                while(got<bytes.Length){int n=stream.Read(bytes,got,bytes.Length-got);if(n<=0)break;got+=n;}
                if(got<bytes.Length)Array.Resize(ref bytes,got);
            }else if(len==0)bytes=new byte[0];
        }
        return text;
    }
}
static int ReadStreamChunk(FileStream stream,byte[] buffer){
    int total=0;
    while(total<buffer.Length){
        int n=stream.Read(buffer,total,buffer.Length-total);
        if(n<=0)break;
        total+=n;
    }
    return total;
}
static string DecodeStreamText(FileStream stream,byte[] byteBuf,int firstCount,int firstOffset,Encoding encoding,out string version,out int crlf,out int lf,out int cr){
    Decoder decoder=encoding.GetDecoder();
    char[] charBuf=new char[encoding.GetMaxCharCount(byteBuf.Length)];
    byte[] emptyBytes=new byte[0];
    var builder=new StringBuilder();
    crlf=0;lf=0;cr=0;
    bool pendingCr=false;
    using(var hash=System.Security.Cryptography.SHA256.Create()){
        int chunkCount=firstCount;
        int byteStart=firstOffset;
        bool first=true;
        for(;;){
            if(!first){
                byteStart=0;
                chunkCount=stream.Read(byteBuf,0,byteBuf.Length);
            }
            first=false;
            if(chunkCount<=0)break;
            hash.TransformBlock(byteBuf,0,chunkCount,null,0);
            int payloadCount=chunkCount-byteStart;
            if(payloadCount>0){
                int decoded=decoder.GetChars(byteBuf,byteStart,payloadCount,charBuf,0,false);
                if(decoded>0){
                    CountStreamNewlines(charBuf,decoded,ref crlf,ref lf,ref cr,ref pendingCr);
                    builder.Append(charBuf,0,decoded);
                }
            }
        }
        int tail=decoder.GetChars(emptyBytes,0,0,charBuf,0,true);
        if(tail>0){
            CountStreamNewlines(charBuf,tail,ref crlf,ref lf,ref cr,ref pendingCr);
            builder.Append(charBuf,0,tail);
        }
        if(pendingCr)cr++;
        hash.TransformFinalBlock(emptyBytes,0,0);
        version=Convert.ToBase64String(hash.Hash);
    }
    return builder.ToString();
}
static void CountStreamNewlines(char[] chars,int count,ref int crlf,ref int lf,ref int cr,ref bool pendingCr){
    int i=0;
    if(pendingCr){
        pendingCr=false;
        if(chars[0]=='\n'){crlf++;i=1;}
        else cr++;
    }
    for(;i<count;i++){
        char c=chars[i];
        if(c=='\r'){
            if(i+1<count){if(chars[i+1]=='\n'){crlf++;i++;}else cr++;}
            else pendingCr=true;
        }else if(c=='\n')lf++;
    }
}
// Saving changes bytes, not the editing buffer or its history. `saved` is the exact buffer
// snapshot at the save point, not the normalized/converted file text: the O(1) dirty checks,
// tab state and recovery checks all compare in that same representation. Disk conflicts use
// documentFingerprint instead. Keeping this snapshot also leaves history offsets byte-exact.
// The rich source mirror is untouched as well, so the next rich edit can still take the delta
// path; AcceptSerializedEdit verifies that delta against the mirror before it applies one.
// Save As to the other format is the exception: the tab ends in the file's mode (RC7), so the
// mode switch runs first through the explicit toggle's one-step conversion and the file is then
// written from the converted buffer. Ordinary saves never switch mode or convert the buffer.
// Every save normalizes the file to documentNewline (output only); the buffer and its history
// keep their newlines.
bool saveInProgress;
// Above ToggleTextMode's deferral threshold a format-changing Save As must not duplicate the
// conversion synchronously: it goes through the queued async conversion (and its overlay) and the
// file is written only after that conversion finished.
bool FormatChangeNeedsAsync(string target,bool changeFormat){
    if(!changeFormat)return false;
    string extension=Path.GetExtension(target).ToLowerInvariant();
    if(extension!=".txt"&&extension!=".md"&&extension!=".markdown")return false;
    bool targetPlain=extension==".txt";
    if(targetPlain==PlainText)return false;
    int length=documentText.Length;if(source.Document.TextLength>length)length=source.Document.TextLength;
    return length>=256*1024;
}
/* Probes and RC9Tests call SaveToPath / SaveToPathAsync by name through reflection with their three
   arguments, so their arity stays; the path a conflict prompt approved travels through the Core
   variants below as a parameter of that one retry save (never as window state). */
bool SaveToPath(string target,Encoding encoding,bool changeFormat){return SaveToPathCore(target,encoding,changeFormat,null,null,null,null);}
bool SaveToPathCore(string target,Encoding encoding,bool changeFormat,string approvedPath,string approvedVersion=null,string expectedPath=null,string expectedVersion=null){
    FlushDocumentChanges();
    if(!FormatChangeNeedsAsync(target,changeFormat))return SaveToPathNow(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion);
    var previous=System.Threading.SynchronizationContext.Current;bool set=Dispatcher.CheckAccess()&&previous==null;
    if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{return WaitForSaveTask(SaveToPathAsyncCore(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion));}
    finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
}
System.Threading.Tasks.Task<bool> SaveToPathAsync(string target,Encoding encoding,bool changeFormat){return SaveToPathAsyncCore(target,encoding,changeFormat,null,null,null,null);}
async System.Threading.Tasks.Task<bool> SaveToPathAsyncCore(string target,Encoding encoding,bool changeFormat,string approvedPath,string approvedVersion=null,string expectedPath=null,string expectedVersion=null,Action<bool> afterWrite=null){
    FlushDocumentChanges();
    if(!FormatChangeNeedsAsync(target,changeFormat)){
        bool directSaved=SaveToPathNow(target,encoding,changeFormat,approvedPath,approvedVersion,expectedPath,expectedVersion);
        if(afterWrite!=null)afterWrite(directSaved);
        return directSaved;
    }
    if(saveInProgress)return false;
    saveInProgress=true;
    try{
        bool targetPlain=String.Equals(Path.GetExtension(target),".txt",StringComparison.OrdinalIgnoreCase);
        FileOperation operation=QueueModeConversionForSaveAsync(targetPlain,target,encoding,approvedPath,approvedVersion,expectedPath,expectedVersion,afterWrite);
        return await operation.Completion.Task;
    }finally{saveInProgress=false;}
}
bool SaveToPathNow(string target,Encoding encoding,bool changeFormat,string approvedPath=null,string approvedVersion=null,string expectedPath=null,string expectedVersion=null){
    string extension=Path.GetExtension(target).ToLowerInvariant();bool switched=false;
    if(changeFormat&&(extension==".txt"||extension==".md"||extension==".markdown")){
        bool targetPlain=extension==".txt";
        if(targetPlain!=PlainText){
            /* The conversion is committed before the write can fail, so its mode entry is held
               back and the tab is put back as it was when the write does not happen. The explicit
               toggle's one-step conversion runs synchronously here: ToggleTextMode defers to
               RunAfterComposition while an IME store still owns the text, and the save then saw
               the old mode and returned false without saving or converting anything. */
            saveConversionDeferred=true;
            bool beforeEditing=editing,beforePreview=preview.IsChecked==true;
            try{FinishComposition();ToggleTextModeNow();}
            catch{RollbackSaveConversionView(beforeEditing,beforePreview);throw;}
            finally{saveConversionDeferred=false;}
            switched=targetPlain==PlainText;
            if(!switched){RollbackSaveConversionView(beforeEditing,beforePreview);return false;}
            bool saved;
            try{saved=WriteConvertedToPath(target,encoding,switched,approvedPath,approvedVersion,expectedPath,expectedVersion);}
            catch{RollbackSaveConversionView(beforeEditing,beforePreview);throw;}
            if(!saved){RollbackSaveConversionView(beforeEditing,beforePreview);return false;}
            FinishSaveConversion(activeDocument);
            return saved;
        }
    }
    return WriteConvertedToPath(target,encoding,switched,approvedPath,approvedVersion,expectedPath,expectedVersion);
}
/* True when a path is held by a tab other than the active document, or by another window. The
   active document's own file is the ordinary save target and is excluded by the caller (UI bug
   hunt 4 item 2). */
bool SaveTargetHeldElsewhere(string full){
    foreach(var document in documents){
        if(Object.ReferenceEquals(document,activeDocument))continue;
        string held=document.Path;
        if(held==null||held.Length==0)continue;
        string other;
        try{other=Path.GetFullPath(held);}catch(Exception){continue;}
        if(String.Equals(other,full,StringComparison.OrdinalIgnoreCase))return true;
    }
    MainWindow owner=WindowWithFile(Application.Current,full);
    return owner!=null&&!Object.ReferenceEquals(owner,this);
}
bool WriteConvertedToPath(string target,Encoding encoding,bool switched,string approvedPath=null,string approvedVersion=null,string expectedPath=null,string expectedVersion=null){
    bool plain=PlainText;string original=text;
    /* Newlines are normalized for the file only, exactly like an ordinary save; the buffer (and the
       history offsets recorded for it) keeps the newlines the conversion produced. */
    string output=NormalizeLineEndings(original,documentNewline);
    byte[] originalBytes=!switched&&BufferMatchesSavedString(original)&&documentOriginalBytes!=null&&encoding.CodePage==documentEncoding.CodePage&&encoding.GetPreamble().Length==documentEncoding.GetPreamble().Length?documentOriginalBytes:null;
    encoding.GetByteCount(output);
    string fullTarget=Path.GetFullPath(target);
    /* A Save As onto a file another tab or window already holds would leave two editors on one
       path, each later refusing the other's save as a conflict (UI bug hunt 4 item 2). Saving the
       document's own file is not a duplicate. */
    bool ownPath=false;
    if(path!=null&&path.Length>0){try{ownPath=String.Equals(Path.GetFullPath(path),fullTarget,StringComparison.OrdinalIgnoreCase);}catch(Exception){}}
    if(!ownPath&&SaveTargetHeldElsewhere(fullTarget))throw new SaveTargetInUseException();
    using(var lease=new SaveLease(target)){
        /* The conflict retry's own write: answering "yes" and then keeping the same file name
           approves replacing only the disk version the prompt named. Revalidate both before writing
           the temp file and right before the atomic replace after the temp file is flushed. */
        CheckSaveConflict(fullTarget,approvedPath,approvedVersion,expectedPath,expectedVersion);
        /* The exact bytes this save writes: the unchanged-file shortcut's original bytes, or the
           encoding's preamble plus the encoded output (the same bytes the writer produces). */
        byte[] content=originalBytes;
        if(content==null){byte[] preamble=encoding.GetPreamble();byte[] body=encoding.GetBytes(output);if(preamble.Length==0)content=body;else{content=new byte[preamble.Length+body.Length];Array.Copy(preamble,0,content,0,preamble.Length);Array.Copy(body,0,content,preamble.Length,body.Length);}}
        WriteDocumentAtomic(target,output,encoding,content,(Func<bool>)delegate{return CheckSaveConflict(fullTarget,approvedPath,approvedVersion,expectedPath,expectedVersion);});
        /* The fingerprint is the hash of what this save wrote, not a re-read of the file: a write
           landing between our commit and that read would otherwise be adopted as this window's own
           version and the next save would overwrite it without a prompt (review item 2). */
        documentFingerprint=FileVersion.Of(content);documentFingerprintPath=fullTarget;
    }
    // The save point is the buffer as it stands after the mode switch. Undoing the conversion
    // entry (Ctrl+Z) returns the previous mode and text, which is then dirty against this file.
    if(explicitCodePage.HasValue&&(encoding.CodePage!=explicitCodePage.Value||encoding.GetPreamble().Length!=documentEncoding.GetPreamble().Length))explicitCodePage=null;
    documentOriginalBytes=originalBytes;path=target;textMode=plain;
    recoveredDocument=false;ForgetRecovery(activeDocument);documentEncoding=encoding;
    StoreSavedBaseline(original,true);
    if(source!=null)source.BreakTypingRun();
    History.SealTypingRun();
    RememberRecent(target);CaptureTab();UpdateTitle();return true;
}
// Callers that cannot await (the close prompt's synchronous Confirm, tab close, tests) still get
// the asynchronous conversion: start it on the dispatcher and pump until it finishes. Only the UI
// thread can pump; another thread just waits for the dispatcher work.
bool WaitForSaveTask(System.Threading.Tasks.Task<bool> task){
    if(task.IsCompleted)return task.GetAwaiter().GetResult();
    if(!Dispatcher.CheckAccess())return task.GetAwaiter().GetResult();
    var frame=new System.Windows.Threading.DispatcherFrame();
    var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);timer.Interval=TimeSpan.FromMilliseconds(10);
    long started=System.Diagnostics.Stopwatch.GetTimestamp();
    timer.Tick+=delegate{if(task.IsCompleted||(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency>=300000.0){timer.Stop();frame.Continue=false;}};
    timer.Start();
    try{System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
    if(!task.IsCompleted){CancelFileOpen();return false;}
    return task.GetAwaiter().GetResult();
}
// The probe/test entry points run before Application.Run installs the dispatcher's
// SynchronizationContext; without one the conversion's awaits would resume on the thread pool.
System.Threading.Tasks.Task<bool> SaveTaskOnDispatcher(bool saveAs){return SaveOnDispatcher(saveAs,null,null);}
/* The conflict retry, carrying the path and disk version its prompt approved (one prompt per save). Only this call
   passes it; a probe can call it by name to start an approved save without the prompt. */
System.Threading.Tasks.Task<bool> RetrySaveOnDispatcher(string approvedPath,string approvedVersion){return SaveOnDispatcher(true,approvedPath,approvedVersion);}
System.Threading.Tasks.Task<bool> SaveOnDispatcher(bool saveAs,string approvedPath,string approvedVersion=null){
    var previous=System.Threading.SynchronizationContext.Current;bool set=Dispatcher.CheckAccess()&&previous==null;
    if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{return SaveAsync(saveAs,approvedPath,approvedVersion);}
    finally{if(set)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
}
}}
