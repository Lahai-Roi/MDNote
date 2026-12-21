using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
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
        return value.Replace("\r\n","\n").Replace('\r','\n');
    }
    internal static string NormalizeExternal(string value){
        if(String.IsNullOrEmpty(value))return value;
        value=value.Replace((char)0x00A0,' ');
        string zeroWidth="["+(char)0x200B+(char)0xFEFF+"]";
        return Regex.Replace(value,zeroWidth+"(?=[*_~`])|(?<=[*_~`])"+zeroWidth,"");
    }
    internal static string LiveSelection(TextDocument document,int start,int length,bool extendPrefix){
        bool unused;
        return LiveSelection(document,start,length,extendPrefix,out unused);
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
        if(!extendPrefix){
            string mixed=MixedCodeSelection(document,start,length);
            if(mixed!=null)return mixed;
        }
        if(!extendPrefix&&(!canIncludeList||start>line.Offset+list.Start))return document.GetText(start,length);
        var block=MarkdownPlainText.BlockAtKnown(document,line);
        if(!block.StateKnown)return null;
        if(block.BlocksStructuralEditing||block.Kind==MarkdownLivePreview.LineBlockKind.Code)return document.GetText(start,length);
        int copyStart=start;
        if(extendPrefix){
            int prefix=LivePrefixEnd(lineText);
            if(prefix>0&&start<=line.Offset+prefix)copyStart=line.Offset;
        }
        startsWithList=canIncludeList&&!block.InTable&&copyStart<=line.Offset+list.Start;
        return document.GetText(copyStart,length+(start-copyStart));
    }
    static string MixedCodeSelection(TextDocument document,int start,int length){
        if(!MarkdownLivePreview.HasAttachedSession(document))return null;
        var block=MarkdownPlainText.BlockAtKnown(document,document.GetLineByOffset(start));
        if(!block.StateKnown||block.Kind!=MarkdownLivePreview.LineBlockKind.Code)return null;
        var segments=MarkdownPlainText.ClassifySelection(document,start,length,false);
        bool mixed=false;
        for(int i=0;i<segments.Count&&!mixed;i++)
            mixed=segments[i].Kind==MarkdownPlainText.SelectionSegmentKind.Markdown||segments[i].Kind==MarkdownPlainText.SelectionSegmentKind.InlineMarkdown;
        if(!mixed)return null;
        var result=new System.Text.StringBuilder(length+16);
        for(int i=0;i<segments.Count;i++){
            if(i>0)result.Append('\n');
            string text=segments[i].Text??"";
            if(segments[i].Kind!=MarkdownPlainText.SelectionSegmentKind.CodeBlock){result.Append(text);continue;}
            bool trailing=text.EndsWith("\n",StringComparison.Ordinal);
            string body=trailing?text.Substring(0,text.Length-1):text;
            int run=0,longest=0;
            for(int c=0;c<body.Length;c++){
                run=body[c]=='`'?run+1:0;
                if(run>longest)longest=run;
            }
            string fence=new string('`',Math.Max(3,longest+1));
            result.Append(fence).Append(segments[i].Language??"").Append('\n').Append(body).Append('\n').Append(fence);
            if(trailing)result.Append('\n');
        }
        return result.ToString();
    }
    internal static int LivePrefixEnd(string line){
        MarkdownLivePreview.HeadingRange heading;
        if(MarkdownLivePreview.TryHeadingLine(line,out heading)&&!heading.Html)return heading.BodyStart;
        var quote=MarkdownLivePreview.QuoteMarkers(line);
        int start=quote.Depth>0?quote.BodyStart:0;
        MarkdownLivePreview.ListPrefix list;
        return MarkdownLivePreview.ReadList(line,start,out list)?list.Body:
            quote.Depth>0?start:MarkdownLivePreview.SetextHeadingBodyStart(line);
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
