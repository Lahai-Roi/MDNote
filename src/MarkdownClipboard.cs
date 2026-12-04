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
    internal static void Set(IDataObject data,string markdown){
        Set(data,markdown,PayloadKind.BlockMarkdown);
    }
    internal static void Set(IDataObject data,string markdown,PayloadKind kind){
        if(data==null||String.IsNullOrEmpty(markdown))return;
        try{
            data.SetData(Format,markdown);
            data.SetData(KindFormat,kind.Token);
            if(kind.HasPlainText)data.SetData(PlainTextFormat,kind.PlainText);
        }catch(System.Runtime.InteropServices.ExternalException){}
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
        if(!extendPrefix&&(!canIncludeList||start>line.Offset+list.Start))return document.GetText(start,length);
        var block=MarkdownLivePreview.BlockAt(document,line,false,MarkdownLivePreview.CommandBlockScanLimit);
        if(!block.StateKnown)block=MarkdownLivePreview.BlockAt(document,line,false,line.LineNumber);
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
        return ok;
    }
    internal static bool TryGetText(out string text){
        string result=null;
        bool ok=Try(delegate{result=System.Windows.Clipboard.GetText();});
        text=result;
        return ok;
    }
    /* Windows Clipboard History can wait for OLE rendering while WPF's clipboard flush waits for Clipboard History to release the clipboard. */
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
        IntPtr memory=Native.GlobalAlloc(0x0002,(UIntPtr)(((uint)text.Length+1)*2));
        if(memory==IntPtr.Zero)return false;
        try{
            IntPtr target=Native.GlobalLock(memory);
            if(target==IntPtr.Zero)return false;
            try{System.Runtime.InteropServices.Marshal.Copy(text.ToCharArray(),0,target,text.Length);System.Runtime.InteropServices.Marshal.WriteInt16(target,text.Length*2,0);}
            finally{Native.GlobalUnlock(memory);}
            for(int attempt=1;attempt<=Attempts;attempt++){
                if(Native.OpenClipboard(owner)){
                    try{
                        if(!Native.EmptyClipboard()||Native.SetClipboardData(13,memory)==IntPtr.Zero)return false;
                        memory=IntPtr.Zero;
                        return true;
                    }finally{Native.CloseClipboard();}
                }
                if(attempt<Attempts)System.Threading.Thread.Sleep(DelayMilliseconds);
            }
            return false;
        }finally{if(memory!=IntPtr.Zero)Native.GlobalFree(memory);}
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
    }
}
}
