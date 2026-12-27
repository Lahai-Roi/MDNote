using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
namespace MDNote {
public partial class MainWindow {
    bool htmlExporting;
    internal static bool IsHtmlFileName(string file){
        string extension;
        try{extension=Path.GetExtension(file);}catch(ArgumentException){return false;}
        return String.Equals(extension,".html",StringComparison.OrdinalIgnoreCase)||String.Equals(extension,".htm",StringComparison.OrdinalIgnoreCase);
    }
    DiskFile.Target HtmlExportTarget(string target,DiskFile.Target approved){
        string full=Path.GetFullPath(target);
        if(!IsHtmlFileName(full))full+=".html";
        var resolved=DiskFile.Resolve(full,approved);
        EnsureSaveTargetAvailable(resolved,true);
        return resolved;
    }
    async System.Threading.Tasks.Task ExportHtmlToAsync(DiskFile.Target target,string expectedVersion,bool embedImages=false){
        if(htmlExporting)return;
        string markdown=text;bool plain=PlainText;string documentPath=DocumentAssetBasePath();
        string lang=language,label=T("[이미지: ");
        var pictures=new ExportPictures(target,T("문서 이미지 폴더를 만들거나 이미지를 복사할 수 없습니다."));
        htmlExporting=true;
        try{
            HtmlExporter.ExportResult exported=null;
            var waitCursor=WaitCursorScope.Enter();
            try{
                await System.Threading.Tasks.Task.Run(delegate{
                    try{
                        exported=HtmlExporter.ExportDocument(target,expectedVersion,markdown,documentPath,lang,label,plain,embedImages,pictures);
                    }catch(Exception error){
                        var conflict=error as SaveConflictException;
                        if(conflict==null||!conflict.Published)pictures.Discard();
                        throw;
                    }
                });
            }finally{
                waitCursor.Dispose();
            }
#if PROBES
            LastHtmlExportSkipped=exported==null?0:exported.SkippedCount;
#endif
            if(embedImages&&exported!=null&&exported.SkippedCount>0&&!Program.IsSelfTest)
                ShowStatusNotice(String.Format(T("HTML 저장 완료 (이미지 {0:N0}개는 경로 연결 유지)"),exported.SkippedCount));
        }catch(SaveConflictException){
            throw;
        }catch(Exception ex){
            LastSaveReported=true;LastSaveFailure=T("HTML 파일을 저장하지 못했습니다.\n")+ex.Message;
            if(!fileOpenClosed&&!Program.IsSelfTest){EnsureVisibleForeground();ShowDocumentNotice(LastSaveFailure,"MDNote");}
        }finally{
            htmlExporting=false;
        }
    }
    internal sealed class ExportPictures {
        readonly DiskFile.Target target;
        readonly string errorMessage;
        readonly PastedImageMoveState move;
        readonly Dictionary<string,string> copies=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal ExportPictures(DiskFile.Target target,string errorMessage){
            this.target=target;this.errorMessage=errorMessage;
            move=new PastedImageMoveState {Folder=PastedImageFolder(target.AssetBase)};
        }
        internal string CopyStaged(string full){
            if(!IsTempPicture(full))return null;
            string copy;
            if(copies.TryGetValue(full,out copy))return copy;
            if(File.Exists(full)){
                if(move.Folder==null)throw new IOException(errorMessage+" ("+target.Name+")");
                target.VerifyCurrent();
                try{
                    EnsurePastedImageDestination(move.Folder,move);
                    copy=StagePastedImageCopy(full,move);
                }catch(IOException error){throw new IOException(errorMessage+" ("+move.Folder+"): "+error.Message,error);}
                catch(UnauthorizedAccessException error){throw new IOException(errorMessage+" ("+move.Folder+"): "+error.Message,error);}
            }
            copies.Add(full,copy);
            return copy;
        }
        internal void Discard(){DiscardPastedImageCopies(move);}
    }
    internal sealed class HtmlOutput {
        readonly DecodedBuffer target;
        readonly char[] block;
        readonly Action<char[],int> write;
        int used;
        internal HtmlOutput(int length){
            target=new DecodedBuffer(length);
            block=new char[Math.Min(length,65536/sizeof(char))];
        }
        internal HtmlOutput(Action<char[],int> write){
            this.write=write;
            block=new char[FileVersion.BlockBytes/sizeof(char)];
        }
        void Flush(){
            if(write==null)target.Append(block,used);else write(block,used);
            used=0;
        }
        internal void AppendPlain(string text,string[] escapes){
            int count=used;
            char[] chars=block;
            for(int i=0;i<text.Length;i++){
                char c=text[i];
                string replacement=c<escapes.Length?escapes[c]:null;
                if(replacement==null){
                    if(count==chars.Length){target.Append(chars,count);count=0;}
                    chars[count++]=c;
                }else{
                    if(c=='\r'&&i+1<text.Length&&text[i+1]=='\n')i++;
                    if(replacement.Length>chars.Length-count){target.Append(chars,count);count=0;}
                    for(int k=0;k<replacement.Length;k++)chars[count++]=replacement[k];
                }
            }
            used=count;
        }
        internal void Append(string value){Append(value,0,value.Length);}
        internal void Append(string value,int start,int length){
            if(length<=block.Length-used){
                value.CopyTo(start,block,used,length);used+=length;return;
            }
            for(int at=start,end=start+length;at<end;){
                if(used==block.Length)Flush();
                int count=Math.Min(end-at,block.Length-used);
                value.CopyTo(at,block,used,count);
                used+=count;at+=count;
            }
        }
        internal void AppendBase64(byte[] data,int offset,int length){
            for(int at=offset,end=offset+length;at<end;){
                if(block.Length-used<4)Flush();
                int count=Math.Min(end-at,((block.Length-used)/4)*3);
                used+=System.Convert.ToBase64CharArray(data,at,count,block,used);
                at+=count;
            }
        }
        internal string Finish(){if(used>0)Flush();return write==null?target.Finish():null;}
    }
}
internal static class HtmlExporter {
    const string DefaultImageLabel="[이미지: ";
    const int MaxQuoteDepth=MarkdownLivePreview.MaxQuoteMarkers;
    const int MaxInlineDepth=12;
    const string Css=
        "*{box-sizing:border-box}\n"+
        "body{margin:0;background:#fff;color:#222;font:16px/1.75 -apple-system,BlinkMacSystemFont,\"Segoe UI\",\"Malgun Gothic\",\"Apple SD Gothic Neo\",\"Noto Sans KR\",\"Noto Sans CJK KR\",\"Hiragino Sans\",\"Microsoft YaHei\",sans-serif;-webkit-text-size-adjust:100%}\n"+
        "article{max-width:820px;margin:0 auto;padding:32px 20px 64px;overflow-wrap:anywhere}\n"+
        "h1,h2,h3,h4,h5,h6{line-height:1.35;margin:1.5em 0 .6em}\n"+
        "h1{font-size:2em}h2{font-size:1.6em}h3{font-size:1.3em}h4{font-size:1.15em}h5{font-size:1.1em}h6{font-size:1.06em}\n"+
        "p{margin:0 0 .9em}\n"+
        "a{color:#2563d2}\n"+
        "pre{margin:.6em 0 1em;padding:14px;background:#f3f4f6;border:1px solid #d9dde3;border-radius:6px;overflow-x:auto;line-height:1.5}\n"+
        "pre.plain{white-space:pre-wrap;overflow-wrap:anywhere}\n"+
        "figure.mermaid{margin:1em 0;text-align:center;--pele-surface-alt:"+MermaidRender.LightSurfaceAlt+"}figure.mermaid svg{max-width:100%;height:auto}\n"+
        "code{font-family:Consolas,\"Cascadia Mono\",\"Malgun Gothic\",monospace;font-size:.92em}\n"+
        "p code,li code,td code,th code{background:#eef0f3;padding:.1em .35em;border-radius:4px}\n"+
        "mark{background:#fff1a8;color:inherit}\n"+
        "blockquote{margin:.8em 0 1em;padding:.2em 1em;border-left:4px solid #b8c0cc;color:#5f6774}\n"+
        ".markdown-alert{margin:.8em 0 1em;padding:.2em 1em;border-left:4px solid #0969da;color:#5f6774}\n"+
        ".markdown-alert>:last-child{margin-bottom:0}\n"+
        ".markdown-alert-title{display:flex;align-items:center;gap:.5em;margin:0 0 .5em;font-weight:600;line-height:1.5;color:#0969da}\n"+
        ".markdown-alert-title svg{flex:none;width:1em;height:1em;overflow:visible}\n"+
        ".markdown-alert-note{border-left-color:#0969da}.markdown-alert-note .markdown-alert-title{color:#0969da}\n"+
        ".markdown-alert-tip{border-left-color:#1a7f37}.markdown-alert-tip .markdown-alert-title{color:#1a7f37}\n"+
        ".markdown-alert-important{border-left-color:#8250df}.markdown-alert-important .markdown-alert-title{color:#8250df}\n"+
        ".markdown-alert-warning{border-left-color:#9a6700}.markdown-alert-warning .markdown-alert-title{color:#9a6700}\n"+
        ".markdown-alert-caution{border-left-color:#d1242f}.markdown-alert-caution .markdown-alert-title{color:#d1242f}\n"+
        "ul,ol{margin:.3em 0 .9em;padding-left:1.6em}\n"+
        "ul.task{list-style:none;padding-left:.2em}ul.task ul,ul.task ol{padding-left:1.6em}\n"+
        "li.task input{margin:0 .5em 0 0}\n"+
        ".table-wrap{overflow-x:auto;margin:.6em 0 1em}\n"+
        "table{border-collapse:collapse}\n"+
        "th,td{border:1px solid #c5ccd6;padding:6px 10px;text-align:left;vertical-align:top}\n"+
        "th,thead td{background:#eef1f5}\n"+
        "img{max-width:min(100%,700px);max-height:700px}img:not([height]){height:auto}img[height]:not([width]){width:auto}\n"+
        "kbd{font-family:Consolas,monospace;background:#eef0f3;border:1px solid #bac1ca;border-radius:3px}small{font-size:.85em}sup,sub{font-size:.75em}abbr,dfn{text-decoration:underline dotted}tt,samp,var{font-family:Consolas,monospace;background:#eef0f3}\n"+
        "hr{border:0;border-top:1px solid #d9dde3;margin:1.6em 0}\n"+
        ".footnote{font-size:.9em;color:#5f6774}\n"+
        ".toc{margin:.6em 0 1em;padding:.2em 0}\n"+
        ".toc ul{list-style:none;margin:0;padding:0}\n"+
        ".toc li{margin:.15em 0;color:#5f6774}\n"+
        "sup a{text-decoration:none}\n";
    static readonly Regex ColorPattern=new Regex(@"(?:color\s*:\s*|\bcolor\s*=\s*[""']?)(#[a-fA-F0-9]{3,8}\b|[a-zA-Z]+)");

    internal const int MaxEmbeddedImageBytes=10*1024*1024;
    internal const long MaxEmbeddedTotalBytes=50L*1024*1024;
#if PROBES
    internal static int ProbeMaxImageBytes;
    internal static long ProbeMaxTotalBytes;
    internal static int ProbeEncodeCount;
#endif
    internal sealed class ExportResult {
        internal string Html;
        internal int EmbeddedCount;
        internal int SkippedCount;
    }
    sealed class EmbeddedAsset {
        internal string Prefix;
        internal int Offset,RawBytes;
    }
    internal static string Convert(string markdown,string documentPath,string htmlPath,string language="ko",string imageLabel=null,bool plainText=false){
        return ConvertWithReport(markdown,documentPath,htmlPath,language,imageLabel,plainText,false).Html;
    }
    internal static ExportResult ConvertWithReport(string markdown,string documentPath,string htmlPath,string language="ko",string imageLabel=null,bool plainText=false,bool embedImages=false,MainWindow.ExportPictures pictures=null){
        return BuildReport(markdown,documentPath,htmlPath,language,imageLabel,plainText,embedImages,pictures,null);
    }
    static ExportResult BuildReport(string markdown,string documentPath,string htmlPath,string language,string imageLabel,bool plainText,bool embedImages,MainWindow.ExportPictures pictures,MainWindow.HtmlOutput stream){
        if(markdown==null)markdown="";
        string lang=String.IsNullOrEmpty(language)?"ko":language;
        if(plainText)return new ExportResult {Html=PlainPage(markdown,documentPath,lang)};
        bool prose=MarkdownPlainText.IsProse(markdown);
        if(!prose){
            string flat=BlockWriter.RenderFlat(markdown,documentPath,lang);
            if(flat!=null)return new ExportResult {Html=flat};
        }
        var context=new Context(documentPath,htmlPath,imageLabel??DefaultImageLabel,embedImages) {Pictures=pictures};
        try{return RenderDocument(markdown,documentPath,lang,context,prose,stream);}
        finally{if(context.Images!=null)context.Images.Release();}
    }
    static ExportResult RenderDocument(string markdown,string documentPath,string lang,Context context,bool prose,MainWindow.HtmlOutput stream){
        var body=new StringBuilder(markdown.Length+PageStyle.Length+512);
        AppendHead(body,lang);
        int titleAt=body.Length;
        body.Append(PageStyle);
        var writer=new BlockWriter(context,body,reuse:markdown.IndexOf('\n')>=0||markdown.IndexOf('\r')>=0);
        MermaidOutput.BeginDocument();try{
            if(prose)writer.RenderProse(markdown);
            else{
                string[] lines=MarkdownPlainText.ExportLines(markdown,markdown.Length);
                int frontMatter=MarkdownLivePreview.FrontMatterEnd(lines);
                for(int i=0;i<frontMatter;i++)lines[i]="";
                if(markdown.IndexOf('[')>=0)ScanDocument(context,lines,frontMatter);
                writer.Render(lines,0);
            }
        }finally{MermaidOutput.EndDocument();}
        body.Append(PageEnd);
        string title=String.IsNullOrEmpty(context.Title)?DefaultTitle(documentPath):context.Title;
        if(!MarkdownPlainText.LiteralSpan(title,0,title.Length)){
            var escaped=new StringBuilder(title.Length);
            AppendEscaped(escaped,title,0,title.Length,false);
            title=escaped.ToString();
        }
        return new ExportResult {Html=writer.Finish(titleAt,title,stream),EmbeddedCount=context.EmbeddedCount,SkippedCount=context.SkippedCount};
    }
    const string PageEnd="</article>\r\n</body>\r\n</html>\r\n";
    static readonly string PageStyle="</title>\r\n<style>\r\n"+Css.Replace("\n","\r\n")+"</style>\r\n</head>\r\n<body>\r\n<article>\r\n";
    static string DefaultTitle(string documentPath){
        string title=null;
        try{if(!String.IsNullOrEmpty(documentPath))title=Path.GetFileNameWithoutExtension(documentPath);}catch(ArgumentException){}
        return String.IsNullOrEmpty(title)?"MDNote":title;
    }
    static void AppendHead(StringBuilder page,string lang){
        page.Append("<!DOCTYPE html>\r\n<html lang=\"");AppendEscaped(page,lang,0,lang.Length,true);
        page.Append("\">\r\n<head>\r\n<meta charset=\"utf-8\">\r\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\r\n<title>");
    }
    static string PlainPage(string text,string documentPath,string lang){
        const string end="</pre>\r\n"+PageEnd;
        string title=DefaultTitle(documentPath);
        var page=new StringBuilder(PageStyle.Length+512);
        AppendHead(page,lang);
        AppendEscaped(page,title,0,title.Length,false);
        page.Append(PageStyle).Append("<pre class=\"plain\">");
        if(text.Length>0&&(text[0]=='\n'||text[0]=='\r'))page.Append("\r\n");
        string[] escapes=PlainEscapes;
        long length=(long)page.Length+text.Length+end.Length;
        bool changed=false;
        for(int i=0;i<text.Length;i++){
            char c=text[i];
            if(c>=escapes.Length)continue;
            string replacement=escapes[c];
            if(replacement==null)continue;
            if(c=='\r'&&i+1<text.Length&&text[i+1]=='\n'){i++;continue;}
            changed=true;length+=replacement.Length-1;
        }
        if(!changed)return String.Concat(page.ToString(),text,end);
        var output=new MainWindow.HtmlOutput(checked((int)length));
        output.Append(page.ToString());
        output.AppendPlain(text,escapes);
        output.Append(end);
        return output.Finish();
    }
    static readonly Encoding Utf8=new UTF8Encoding(false);
    internal static byte[] Encode(string html){return Utf8.GetBytes(html);}
#if PROBES
    internal static Action<string> WriteObserver=null;
#endif
    internal static void WriteFile(string path,string html){WriteFile(path,html,null);}
    internal static void WriteFile(string path,string html,string expectedVersion){
        var target=DiskFile.Resolve(path);
        WriteResolvedFile(target,html,expectedVersion??target.ReadVersion());
    }
    internal static void WriteResolvedFile(DiskFile.Target target,string html,string expectedVersion,Action beforeCommit=null){
        WriteOutput(target,expectedVersion,output=>output.Append(html),beforeCommit);
    }
    internal static ExportResult ExportDocument(DiskFile.Target target,string expectedVersion,string markdown,string documentPath,string lang,string label,bool plain,bool embedImages,MainWindow.ExportPictures pictures){
        ExportResult result=null;
        WriteOutput(target,expectedVersion,delegate(MainWindow.HtmlOutput output){
            result=BuildReport(markdown,documentPath,target.Path,lang,label,plain,embedImages,pictures,output);
            if(result.Html!=null)output.Append(result.Html);
            result.Html=null;
        },null);
        return result;
    }
    static void WriteOutput(DiskFile.Target target,string expectedVersion,Action<MainWindow.HtmlOutput> render,Action beforeCommit){
        Action<string> observer=null;
#if PROBES
        if(Program.IsSelfTest)observer=WriteObserver;
#endif
        DiskFile.Write(target,delegate(Stream stream){
            using(var hash=FileVersion.CreateHash()){
                byte[] bytes=FileVersion.RentBlock();
                try{
                    var encoder=Utf8.GetEncoder();
                    Action<char[],int> write=delegate(char[] block,int count){
                        int start=0;
                        bool complete;
                        do{
                            int read,written;
                            encoder.Convert(block,start,count-start,bytes,0,bytes.Length,count==0,out read,out written,out complete);
                            start+=read;
                            if(written!=0){
                                stream.Write(bytes,0,written);
                                hash.TransformBlock(bytes,0,written,null,0);
                            }
                        }while(!complete);
                    };
                    var output=new MainWindow.HtmlOutput(write);
                    render(output);
                    output.Finish();
                    write(new char[0],0);
                    return FileVersion.FinishHash(hash,bytes);
                }finally{FileVersion.ReleaseBlock(bytes);}
            }
        },expectedVersion,observer,beforeCommit);
    }

    sealed class TocHeading {
        internal int Level;
        internal string Id;
        internal string Title;
    }
    sealed class Context {
        internal readonly string DocDir,HtmlDir,ImageLabel;
        internal readonly bool EmbedImages;
        internal readonly Dictionary<string,EmbeddedAsset> EmbeddedCache=new Dictionary<string,EmbeddedAsset>(StringComparer.OrdinalIgnoreCase);
        internal ImageBuffers Images;
        internal MainWindow.ExportPictures Pictures;
        internal long EmbeddedTotalBytes;
        internal int EmbeddedCount,SkippedCount;
        internal ReferenceTable References=new ReferenceTable();
        internal readonly HashSet<string> NoteUsed=new HashSet<string>();
        internal readonly HashSet<string> HeadingIds=new HashSet<string>(StringComparer.Ordinal);
        internal List<TocHeading> TocHeadings;
        internal string Title;
        internal Context(string documentPath,string htmlPath,string imageLabel,bool embedImages=false){
            ImageLabel=imageLabel;
            EmbedImages=embedImages;
            DocDir=MarkdownLivePreview.DocumentBaseFolder(documentPath);HtmlDir=MarkdownLivePreview.DocumentBaseFolder(htmlPath);
        }
        internal string HeadingId(string title){
            return AnchorRule.NextId(HeadingIds,title);
        }
    }

    static readonly string[] PlainEscapes=CreateEscapes();
    static string[] CreateEscapes(){
        var escapes=new string['>'+1];
        escapes['&']="&amp;";escapes['<']="&lt;";escapes['>']="&gt;";
        escapes['\0']="�";escapes['\n']=escapes['\r']="\r\n";
        return escapes;
    }
    static void AppendEscaped(StringBuilder sb,string value,int start,int length,bool attribute,bool breaks=false){
        int run=start,end=start+length;
        for(int i=start;i<end;i++){
            char c=value[i];
            if(c>=PlainEscapes.Length||c=='\r')continue;
            string replacement=PlainEscapes[c];
            if(c=='\n'&&breaks)replacement="<br>\r\n";
            else if(attribute&&c=='"')replacement="&quot;";
            else if(attribute&&c=='\'')replacement="&#39;";
            if(replacement==null)continue;
            if(i>run)sb.Append(value,run,i-run);
            sb.Append(replacement);run=i+1;
        }
        if(end>run)sb.Append(value,run,end-run);
    }
    static void AppendAttribute(StringBuilder sb,string name,string value){
        sb.Append(' ').Append(name).Append("=\"");AppendEscaped(sb,value,0,value.Length,true);sb.Append('"');
    }
    static void AppendText(StringBuilder sb,string raw,bool code){
        string value=code?RestoreCodeEscapes(raw):MarkdownPlainText.NormalizeInlineText(raw);
        AppendTextValue(sb,value);
    }
    static void AppendText(StringBuilder sb,string raw,int start,int end,bool code){
        int length=end-start;
        if(MarkdownPlainText.LiteralSpan(raw,start,end))sb.Append(raw,start,length);
        else if(raw.IndexOf(MarkdownPlainText.EscapeLead,start,length)<0&&
                (code||raw.IndexOf('&',start,length)<0&&raw.IndexOf(':',start,length)<0))
            AppendEscaped(sb,raw,start,length,false,true);
        else AppendText(sb,raw.Substring(start,length),code);
    }
    static void AppendTextValue(StringBuilder sb,string value){
        AppendEscaped(sb,value,0,value.Length,false,true);
    }

    internal static string ProtectEscapes(string value){return MarkdownPlainText.ProtectEscapes(value);}
    static string RestoreEscapes(string value){return MarkdownPlainText.RestoreEscapes(value);}
    static string RestoreCodeEscapes(string value){return MarkdownPlainText.RestoreCodeEscapes(value);}
    static void ScanDocument(Context context,string[] lines,int frontMatter){
        bool definitions=MarkdownPlainText.HasDefinitions(lines,frontMatter);
        bool toc=false;
        for(int i=frontMatter;i<lines.Length;i++)if(MarkdownPlainText.TocLine(lines[i])){toc=true;break;}
        if(!toc){
            if(definitions)context.References.Scan(lines,frontMatter,includeLinkTitles:true);
            return;
        }
        MarkdownLivePreview.WalkBlocks(lines,0,delegate(MarkdownLivePreview.ArrayBlockLine entry){
            if(definitions)context.References.CollectDefinition(lines[entry.Index],entry.Block,entry.Index,true);
            if(context.TocHeadings==null&&MarkdownLivePreview.IsTocAt(entry.Block)){
                context.TocHeadings=new List<TocHeading>();
                if(!definitions)return false;
            }
            return true;
        });
    }

    static bool Space(char c){return c==' '||c=='\t';}
    static bool WhiteOnly(string value,int start){for(int i=start;i<value.Length;i++)if(!Space(value[i]))return false;return true;}
    static bool QuoteLine(string line,int depth,out string body){
        var quote=MarkdownLivePreview.QuoteMarkers(line,depth);
        body=quote.Depth>0?line.Substring(quote.FirstBodyStart):null;
        return quote.Depth>0;
    }


    internal static string EncodePath(string path){
        StringBuilder sb=null;
        byte[] buffer=null;
        int start=0;
        for(int i=0;i<path.Length;i++){
            char c=path[i];
            if(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='.'||c=='_'||c=='~'||c=='/')continue;
            if(sb==null)sb=new StringBuilder(path.Length+8);
            sb.Append(path,start,i-start);
            if(c=='\\'){sb.Append('/');start=i+1;continue;}
            int units=Char.IsHighSurrogate(c)&&i+1<path.Length&&Char.IsLowSurrogate(path[i+1])?2:1;
            if(buffer==null)buffer=new byte[4];
            int count=Encoding.UTF8.GetBytes(path,i,units,buffer,0);
            for(int b=0;b<count;b++)sb.Append('%').Append(buffer[b].ToString("X2",CultureInfo.InvariantCulture));
            i+=units-1;start=i+1;
        }
        return sb==null?path:sb.Append(path,start,path.Length-start).ToString();
    }
    static string FileUri(string fullPath){
        try{
            Uri uri=MarkdownCommands.FilePathUri(fullPath);
            return uri==null?null:uri.AbsoluteUri;
        }catch(UriFormatException){return null;}
    }
    static bool SameFolder(string a,string b){
        if(a==null||b==null)return false;
        return String.Equals(a.TrimEnd(PathSeparators),b.TrimEnd(PathSeparators),StringComparison.OrdinalIgnoreCase);
    }
    static string RelativeFrom(string htmlDir,string full){
        string rootA=Path.GetPathRoot(htmlDir)??"",rootB=Path.GetPathRoot(full)??"";
        if(!String.Equals(rootA.TrimEnd('\\','/'),rootB.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase))return FileUri(full);
        char[] separators=new[]{'\\','/'};
        string[] from=htmlDir.Substring(rootA.Length).Split(separators,StringSplitOptions.RemoveEmptyEntries);
        string[] to=full.Substring(rootB.Length).Split(separators,StringSplitOptions.RemoveEmptyEntries);
        int common=0;
        while(common<from.Length&&common<to.Length-1&&String.Equals(from[common],to[common],StringComparison.OrdinalIgnoreCase))common++;
        var result=new StringBuilder();
        for(int i=common;i<from.Length;i++)result.Append("../");
        for(int i=common;i<to.Length;i++){if(i>common)result.Append('/');result.Append(EncodePath(to[i]));}
        return result.ToString();
    }
    static string ImageMimeType(string fullPath){
        string ext;
        try{ext=Path.GetExtension(fullPath);}catch(ArgumentException){return null;}
        if(String.IsNullOrEmpty(ext))return null;
        switch(ext.ToLowerInvariant()){
            case ".png":return "image/png";
            case ".jpg":case ".jpeg":case ".jfif":return "image/jpeg";
            case ".gif":return "image/gif";
            case ".webp":return "image/webp";
            case ".bmp":return "image/bmp";
            case ".ico":return "image/x-icon";
            case ".svg":return "image/svg+xml";
            case ".avif":return "image/avif";
            default:return null;
        }
    }
    static readonly char[] WildcardChars={'*','?','<','>','"'};
    static readonly char[] PathSeparators={'\\','/'};
    static readonly IntPtr InvalidFindHandle=new IntPtr(-1);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FindData {
        internal uint Attributes;
        internal uint CreationLow,CreationHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,SizeHigh,SizeLow,Reserved0,Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]internal string FileName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=14)]internal string AlternateFileName;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileW(string fileName,out FindData data);
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool FindClose(IntPtr handle);
    internal static bool IsNameSurrogateReparse(uint attributes,uint reparseTag){
        return (attributes&0x400u)!=0&&(reparseTag&0x20000000u)!=0;
    }
    internal static bool HasReparsePoint(string fullPath,string stopDir){
        try{
            if(String.IsNullOrEmpty(fullPath)||fullPath.IndexOfAny(WildcardChars)>=0)return true;
            string root=Path.GetPathRoot(fullPath);
            if(String.IsNullOrEmpty(root))return true;
            string start=root;
            if(!String.IsNullOrEmpty(stopDir)){
                string stop=Path.GetFullPath(stopDir);
                if(stop.Length>root.Length)stop=stop.TrimEnd(PathSeparators);
                if(fullPath.Length>stop.Length&&fullPath.StartsWith(stop,StringComparison.OrdinalIgnoreCase)
                    &&(Array.IndexOf(PathSeparators,stop[stop.Length-1])>=0||Array.IndexOf(PathSeparators,fullPath[stop.Length])>=0))start=stop;
            }
            string current=start;
            foreach(string segment in fullPath.Substring(start.Length).Split(PathSeparators,StringSplitOptions.RemoveEmptyEntries)){
                current=Path.Combine(current,segment);
                if(current.Length>=260)return true;
                FindData data;
                IntPtr handle=FindFirstFileW(current,out data);
                if(handle==InvalidFindHandle)return true;
                try{
                    if(IsNameSurrogateReparse(data.Attributes,data.Reserved0))return true;
                }finally{FindClose(handle);}
            }
            return false;
        }catch(Exception){return true;}
    }
    static string ImageFullPath(Context context,string location,bool absolute){
        if(!absolute&&(String.IsNullOrEmpty(context.DocDir)||IsRootRelative(location)))return null;
        try{return Path.GetFullPath(absolute?location:Path.Combine(context.DocDir,location));}
        catch(ArgumentException){return null;}catch(NotSupportedException){return null;}catch(PathTooLongException){return null;}
    }
    static string LocalImageFullPath(Context context,string location,bool absolute){
        string full=ImageFullPath(context,location,absolute);
        return String.IsNullOrEmpty(full)||FolderTree.MayUseNetwork(full)?null:full;
    }
    sealed class ImageBuffers {
        const int PageBytes=FileVersion.BlockBytes/4*3;
        static byte[] spare;
        readonly List<byte[]> pages=new List<byte[]>();
        int used;
        internal int Read(Stream stream,int limit,out int offset){
            offset=used;
            int total=0;
            while(total<limit){
                int index=(offset+total)/PageBytes,at=(offset+total)%PageBytes;
                if(index==pages.Count)pages.Add(System.Threading.Interlocked.Exchange(ref spare,null)??new byte[PageBytes]);
                int read=stream.Read(pages[index],at,Math.Min(PageBytes-at,limit-total));
                if(read==0)break;
                total+=read;
            }
            if(total==limit&&stream.ReadByte()>=0)return 0;
            used+=((total+2)/3)*3;
            return total;
        }
        internal void Append(MainWindow.HtmlOutput output,EmbeddedAsset asset){
            for(int i=0;i<asset.RawBytes;){
                int start=asset.Offset+i,at=start%PageBytes;
                int length=Math.Min(asset.RawBytes-i,PageBytes-at);
                output.AppendBase64(pages[start/PageBytes],at,length);
                i+=length;
            }
        }
        internal void Release(){
            if(pages.Count==0)return;
            Array.Clear(pages[0],0,PageBytes);
            System.Threading.Interlocked.CompareExchange(ref spare,pages[0],null);
        }
    }
    static EmbeddedAsset TryEmbedImage(Context context,string location,bool absolute){
        string full=LocalImageFullPath(context,location,absolute);
        if(full==null)return null;
        string mime=ImageMimeType(full);
        if(mime==null)return null;
        int maxFile=MaxEmbeddedImageBytes;
        long maxTotal=MaxEmbeddedTotalBytes;
#if PROBES
        if(ProbeMaxImageBytes>0)maxFile=ProbeMaxImageBytes;
        if(ProbeMaxTotalBytes>0)maxTotal=ProbeMaxTotalBytes;
#endif
        if(context.EmbeddedTotalBytes>=maxTotal)return null;
        long remaining=maxTotal-context.EmbeddedTotalBytes;
        EmbeddedAsset asset;
        if(!context.EmbeddedCache.TryGetValue(full,out asset)){
            asset=new EmbeddedAsset();
            try{
                if(!HasReparsePoint(full,context.DocDir)&&File.Exists(full)){
                    long diskLength=new FileInfo(full).Length;
                    if(diskLength>0&&diskLength<=maxFile&&diskLength<=remaining){
                        using(var stream=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                            if(context.Images==null)context.Images=new ImageBuffers();
                            int total=context.Images.Read(stream,(int)Math.Min(maxFile,remaining),out asset.Offset);
                            if(total>0){
#if PROBES
                                ProbeEncodeCount++;
#endif
                                asset.Prefix="data:"+mime+";base64,";
                                asset.RawBytes=total;
                            }
                        }
                    }
                }
            }catch(Exception){}
            context.EmbeddedCache[full]=asset;
        }
        if(asset.RawBytes==0||asset.RawBytes>remaining)return null;
        context.EmbeddedTotalBytes+=asset.RawBytes;
        context.EmbeddedCount++;
        return asset;
    }
    static string ResolveImage(Context context,string address,bool quiet,out EmbeddedAsset embedded,out string fragment){
        fragment="";
        embedded=null;
        string source=address.Trim();
        if(source.Length==0)return null;
        if(source.StartsWith("data:image/",StringComparison.OrdinalIgnoreCase))return address;
        bool absolute;Uri remote;string suffix;
        string location=MarkdownCommands.ImageDestinationPath(source,out absolute,out remote,out suffix);
        if(remote!=null)return address;
        if(suffix.Length>0){
            bool unsplitAbsolute;Uri unsplitRemote;
            string unsplit=MarkdownCommands.ImageDestinationPath(source,out unsplitAbsolute,out unsplitRemote);
            string full=LocalImageFullPath(context,unsplit,unsplitAbsolute);
            if(full!=null&&!HasReparsePoint(full,context.DocDir)&&File.Exists(full)){
                location=unsplit;absolute=unsplitAbsolute;suffix="";
            }
        }
        if(String.IsNullOrEmpty(location))return null;
        if(context.EmbedImages&&!quiet){
            embedded=TryEmbedImage(context,location,absolute);
            if(embedded!=null){
                int hash=suffix.IndexOf('#');
                if(hash>=0)fragment=suffix.Substring(hash);
                return embedded.Prefix;
            }
            context.SkippedCount++;
        }
        if(context.Pictures!=null&&!quiet){
            string full=ImageFullPath(context,location,absolute);
            string copy=full==null?null:context.Pictures.CopyStaged(full);
            if(copy!=null){location=copy;absolute=true;}
        }
        string rebased=RebasePath(context,location,absolute,EncodePath(location));
        return rebased==null?null:rebased+suffix;
    }
    static bool IsRootRelative(string location){
        return location.Length>0&&(location[0]=='/'||location[0]=='\\');
    }
    static string RebasePath(Context context,string location,bool absolute,string fallback){
        if(!absolute&&IsRootRelative(location))return fallback;
        if(!absolute&&(String.IsNullOrEmpty(context.DocDir)||String.IsNullOrEmpty(context.HtmlDir)||SameFolder(context.DocDir,context.HtmlDir)))return fallback;
        string full;
        try{full=Path.GetFullPath(absolute?location:Path.Combine(context.DocDir,location));}
        catch(ArgumentException){return absolute?null:fallback;}catch(NotSupportedException){return absolute?null:fallback;}catch(PathTooLongException){return absolute?null:fallback;}
        if(String.IsNullOrEmpty(context.HtmlDir))return FileUri(full);
        return RelativeFrom(context.HtmlDir,full);
    }
    static string LinkTarget(Context context,string address){
        string url=address.Trim();
        if(url.Length==0)return null;
        if(url.StartsWith("https://",StringComparison.Ordinal)||url.StartsWith("http://",StringComparison.Ordinal))return url;
        string local=null,suffix="";
        if(!url.StartsWith("//",StringComparison.Ordinal)){
            bool windowsPath;
            local=MarkdownCommands.LocalDestinationPath(url,true,out windowsPath,out suffix);
            if(windowsPath){
                string href=FileUri(local);
                return href==null?null:href+suffix;
            }
        }
        string sniff=url;
        int colon=-1;
        for(int i=0;i<sniff.Length&&i<40;i++){
            char c=sniff[i];
            if(c<=' '){
                var probe=new StringBuilder(40);
                for(int p=0;p<url.Length&&probe.Length<40;p++)if(url[p]>' ')probe.Append(url[p]);
                sniff=probe.ToString();
                if(i>=sniff.Length)break;
                c=sniff[i];
            }
            if(c==':'){colon=i;break;}
            if(c=='/'||c=='?'||c=='#')break;
        }
        if(colon<=0){
            if(!String.IsNullOrEmpty(local)&&local[0]!='/'&&local[0]!='\\'){
                string href=RebasePath(context,local,false,null);
                if(href!=null)return href+suffix;
            }
            return url;
        }
        for(int i=0;i<colon;i++){
            char c=sniff[i];
            bool letter=c>='a'&&c<='z'||c>='A'&&c<='Z';
            if(i==0?!letter:!(letter||c>='0'&&c<='9'||c=='+'||c=='.'||c=='-'))return url;
        }
        string scheme=sniff.Substring(0,colon).ToLowerInvariant();
        if(scheme.Length==1)return null;
        if(scheme=="http"||scheme=="https"||scheme=="mailto"||scheme=="tel"||scheme=="ftp"||scheme=="file")return url;
        return null;
    }
    static string AnchorHref(string href){
        if(href.Length<2||href[0]!='#')return href;
        string target;
        try{target=AnchorRule.Target(href);}catch(Exception){return href;}
        if(target.Length==0)return href;
        if(!String.Equals(AnchorRule.Slug(target),target,StringComparison.Ordinal))return href;
        return "#"+target;
    }
    static string CssColor(string value){
        if(value[0]!='#')return value.ToLowerInvariant();
        string hex=value.Substring(1);
        if(hex.Length==3||hex.Length==6)return value;
        if(hex.Length==4||hex.Length==8){
            int step=hex.Length/4;
            int[] part=new int[4];
            for(int k=0;k<4;k++){part[k]=Int32.Parse(hex.Substring(k*step,step),NumberStyles.HexNumber,CultureInfo.InvariantCulture);if(step==1)part[k]*=17;}
            return "rgba("+part[1]+","+part[2]+","+part[3]+","+(part[0]/255.0).ToString("0.###",CultureInfo.InvariantCulture)+")";
        }
        return null;
    }
    static string SpanStyle(string openTag){
        var style=new StringBuilder();
        Match color=ColorPattern.Match(openTag);
        if(color.Success){string css=CssColor(color.Groups[1].Value);if(css!=null)style.Append("color:").Append(css).Append(';');}
        double px,em;
        if(InlineHtml.TryFontSize(openTag,out px,out em)){
            if(em>0)px=InlineHtml.SpanFontPixels(em*16);
            style.Append("font-size:").Append(px.ToString("0.##",CultureInfo.InvariantCulture)).Append("px;");
        }
        return style.Length==0?null:style.ToString();
    }

    sealed class BlockWriter {
        sealed class HtmlFrame {internal string Name;internal bool OpenLi,Division;}
        sealed class State {internal readonly List<MarkdownLivePreview.ListState> Levels=new List<MarkdownLivePreview.ListState>();internal readonly List<HtmlFrame> Html=new List<HtmlFrame>();internal bool Paragraph,Soft,CloseLiAfter;}
        static readonly Regex ParagraphCloseText=new Regex(@"</p\s*>",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        readonly Context context;readonly StringBuilder sb;readonly bool quiet;
        readonly MarkdownPlainText.InlineRuns runs;
        struct Insertion {internal int At;internal EmbeddedAsset Image;}
        List<Insertion> insertions;
        MarkdownPlainText.InlineKey lastHeading;
        string lastLabel;
        StringBuilder labelBuffer;
        string lastHeader,lastDelimiter;
        MarkdownLivePreview.TableShape lastShape;
        string lastSpanTag,lastSpanStyle;
        internal BlockWriter(Context context,StringBuilder sb,bool quiet=false,bool reuse=false){
            this.context=context;this.sb=sb;this.quiet=quiet;
            runs=new MarkdownPlainText.InlineRuns(sb,RenderInline,reuse,true);
        }

        void Flush(State s){s.Soft=false;if(s.Paragraph){sb.Append("</p>\r\n");s.Paragraph=false;}}
        void KeepList(State s,MarkdownLivePreview.ListState owner){
            while(s.Levels.Count>0&&s.Levels[s.Levels.Count-1]!=owner)Pop(s);
        }
        void Pop(State s){
            var top=s.Levels[s.Levels.Count-1];
            sb.Append(top.Ordered?"</li>\r\n</ol>":"</li>\r\n</ul>");
            s.Levels.RemoveAt(s.Levels.Count-1);
            if(s.Levels.Count==0)sb.Append("\r\n");
        }
        void CloseLists(State s){while(s.Levels.Count>0)Pop(s);}
        static bool IsHtmlList(string name){return name=="ul"||name=="ol";}
        static HtmlFrame HtmlListTop(State s){var top=s.Html.Count>0?s.Html[s.Html.Count-1]:null;return top!=null&&IsHtmlList(top.Name)?top:null;}
        void CloseHtmlLi(HtmlFrame frame){
            if(frame!=null&&frame.OpenLi){sb.Append("</li>\r\n");frame.OpenLi=false;}
        }
        void PopHtml(State s,bool closeList){
            var top=s.Html[s.Html.Count-1];CloseHtmlLi(top);
            if(closeList){
                if(IsHtmlList(top.Name))sb.Append("</").Append(top.Name).Append(">\r\n");
                else if(top.Division)sb.Append("</div>\r\n");
            }
            s.Html.RemoveAt(s.Html.Count-1);
        }
        static bool ParagraphEnds(string[] lines,int opener,State s,MarkdownLivePreview.BlockState state){
            var inner=new List<string>();
            int max=Math.Min(lines.Length,opener+1+MarkdownLivePreview.HtmlLineLimit);
            for(int next=opener+1;next<max;next++){
                MarkdownLivePreview.LineBlockInfo block;
                state=MarkdownLivePreview.StepOutputBlock(lines,next,0,state,out block);
                if(block.IsVerbatim)continue;
                string line=lines[next];
                int at;InlineHtml.Tag tag=InlineHtml.BlockTagLine(line,out at),lead=tag??InlineHtml.LeadingBlockTag(line,out at);
                if(lead!=null&&lead.Name=="li"&&(inner.Count==0||!IsHtmlList(inner[inner.Count-1])))return false;
                if(tag==null){
                    if(ParagraphCloseText.IsMatch(line))return false;
                    InlineHtml.Tag details,summary;
                    if(InlineHtml.DetailsSummaryLine(line,out details,out summary))inner.Add(details.Name);
                    continue;
                }
                if(!tag.Closing){
                    if(!tag.Void&&tag.Name!="li"&&tag.Name!="hr")inner.Add(tag.Name);
                    continue;
                }
                int frame=inner.LastIndexOf(tag.Name);
                if(frame<0&&tag.Name!="p"&&!s.Html.Exists(open=>open.Name==tag.Name))continue;
                if(inner.FindIndex(frame+1,name=>name!="p"&&!IsHtmlList(name))>=0)return false;
                if(frame<0)return true;
                inner.RemoveRange(frame,inner.Count-frame);
            }
            return false;
        }
        int HtmlHeadingClose(string[] lines,int opener,string name,MarkdownLivePreview.BlockState state){
            int max=Math.Min(lines.Length,opener+1+MarkdownLivePreview.HtmlLineLimit);
            for(int next=opener+1;next<max;next++){
                MarkdownLivePreview.LineBlockInfo block;
                state=MarkdownLivePreview.StepOutputBlock(lines,next,0,state,out block);
                if(block.After.Fence!='\0'||block.After.Math!=0||block.After.HtmlTable!=0||MarkdownLivePreview.IsHtmlPre(block.After))return -1;
                int at;InlineHtml.Tag tag=InlineHtml.BlockTagLine(lines[next],out at);
                if(tag!=null)return tag.Closing&&tag.Name==name?next:-1;
            }
            return -1;
        }

        sealed class FlatWriter {
            readonly string text;
            readonly HashSet<string> used=new HashSet<string>(StringComparer.Ordinal);
            readonly List<string> ids=new List<string>();
            MainWindow.HtmlOutput output;
            long length;
            string title,header,delimiter,opener,language;
            int headingIndex,columns;
            static readonly string[] Open={"","<h1","<h2","<h3","<h4","<h5","<h6"};
            static readonly string[] Close={"","</h1>\r\n","</h2>\r\n","</h3>\r\n","</h4>\r\n","</h5>\r\n","</h6>\r\n"};
            static readonly bool[] InlineMarks=CreateMarks();
            static bool[] CreateMarks(){
                var marks=new bool[128];
                foreach(char c in "\0&<>\\$:^_=|[*~`")marks[c]=true;
                return marks;
            }
            internal FlatWriter(string source){text=source;}
            internal string TryPage(string documentPath,string lang){
                if(!Pass())return null;
                var head=new StringBuilder(PageStyle.Length+512);
                AppendHead(head,lang);
                string name=title??DefaultTitle(documentPath);
                AppendEscaped(head,name,0,name.Length,false);
                head.Append(PageStyle);
                output=new MainWindow.HtmlOutput(checked((int)(head.Length+length+PageEnd.Length)));
                output.Append(head.ToString());
                if(!Pass())return null;
                output.Append(PageEnd);
                return output.Finish();
            }
            void Put(string value){
                if(output==null)length+=value.Length;
                else output.Append(value);
            }
            void Slice(int start,int end){
                if(output==null)length+=end-start;
                else output.Append(text,start,end-start);
            }
            bool Match(int start,int end,string value){
                return value!=null&&value.Length==end-start&&String.CompareOrdinal(text,start,value,0,end-start)==0;
            }
            bool Heading(int start,int end){
                int p=start+1;
                while(p<end&&text[p]=='#')p++;
                int level=p-start;
                if(level>6||p+1>=end||text[p]!=' '||!Char.IsLetterOrDigit(text[p+1])||
                   !Char.IsLetterOrDigit(text[end-1]))return false;
                p++;
                string id;
                if(output==null){
                    if(!MarkdownPlainText.LiteralSpan(text,p,end))return false;
                    string body=text.Substring(p,end-p);
                    if(title==null){
                        for(int i=p;i<end;i++)if(Char.IsSurrogate(text[i])||Char.IsWhiteSpace(text[i])&&(text[i]!=' '||text[i-1]==' '))return false;
                        title=body;
                    }
                    id=AnchorRule.NextId(used,body);
                    ids.Add(id);
                }else id=ids[headingIndex++];
                Put(Open[level]);
                if(id!=null){Put(" id=\"");Put(id);Put("\"");}
                Put(">");Slice(p,end);Put(Close[level]);
                return true;
            }
            bool Pass(){
                bool paragraph=false,tasks=false,gap=true;
                for(int start=0;start<text.Length;){
                    int next,end=ModeLines.End(text,start,out next);
                    if(end-start>MarkdownLivePreview.ParseLimit)return false;
                    if(end==start){
                        if(paragraph){Put("</p>\r\n");paragraph=false;}
                        gap=true;start=next;continue;
                    }
                    char lead=text[start];
                    if(Char.IsLetter(lead)){
                        if(tasks){Put("</li>\r\n</ul>\r\n");tasks=false;}
                        Put(paragraph?"<br>\r\n":"<p>");
                        paragraph=true;
                        if(!InlineRange(start,end))return false;
                    }else{
                        if(paragraph){Put("</p>\r\n");paragraph=false;}
                        if(lead=='-'){
                            if(end-start<7||text[start+1]!=' '||text[start+2]!='['||text[start+4]!=']'||
                               text[start+5]!=' '||!Char.IsLetterOrDigit(text[start+6]))return false;
                            char check=text[start+3];
                            if(check!='x'&&check!='X'&&check!=' ')return false;
                            Put(tasks?"</li>\r\n":"<ul class=\"task\">\r\n");
                            tasks=true;
                            Put("<li class=\"task\">");
                            Put(check==' '?"<input type=\"checkbox\" disabled> ":"<input type=\"checkbox\" disabled checked> ");
                            if(!InlineRange(start+6,end))return false;
                        }else{
                            if(tasks){Put("</li>\r\n</ul>\r\n");tasks=false;}
                            if(lead=='#'){
                                if(!Heading(start,end))return false;
                            }else if(lead=='|'){
                                if(!gap||!Table(start,end,ref next))return false;
                            }else if(lead=='`'){
                                if(!Fence(start,end,ref next))return false;
                            }else return false;
                        }
                    }
                    gap=false;start=next;
                }
                if(paragraph)Put("</p>\r\n");
                if(tasks)Put("</li>\r\n</ul>\r\n");
                return true;
            }
            bool InlineRange(int start,int end){
                int run=start;
                bool[] marks=InlineMarks;
                for(int i=start;i<end;){
                    char c=text[i];
                    if(c<marks.Length?!marks[c]:c!=MarkdownPlainText.EscapeLead){i++;continue;}
                    if(c=='['){
                        int budget=end-i,label,close,stop;bool image;
                        if(i>start&&text[i-1]=='!'||
                           !MarkdownPlainText.InlineLinkAt(text,i,ref budget,out image,out label,out close,out stop)||
                           stop>end||!MarkdownPlainText.LiteralSpan(text,label,close))return false;
                        int target=close+2,tail=stop-1;
                        if(!(tail-target>=8&&String.CompareOrdinal(text,target,"https://",0,8)==0||
                             tail-target>=7&&String.CompareOrdinal(text,target,"http://",0,7)==0))return false;
                        if(output==null)for(int k=target;k<tail;k++){
                            char u=text[k];
                            if(Char.IsWhiteSpace(u)||u=='&'||u=='"'||u=='\''||u=='<'||u=='>'||u=='\0'||
                               u=='\\'||u=='`'||u=='('||u==')'||u==MarkdownPlainText.EscapeLead)return false;
                        }
                        Slice(run,i);Put("<a href=\"");Slice(target,tail);Put("\">");Slice(label,close);Put("</a>");
                        i=run=stop;continue;
                    }
                    if(c=='*'||c=='~'||c=='`'){
                        if(i>start&&!Space(text[i-1]))return false;
                        int width=i+1<end&&text[i+1]==c?2:1;
                        if(c=='~'&&width!=2||c=='`'&&width!=1)return false;
                        int a=i+width,b=text.IndexOf(c,a,end-a);
                        if(b<=a||b+width>end||width==2&&text[b+1]!=c||
                           !Char.IsLetterOrDigit(text[a])||!Char.IsLetterOrDigit(text[b-1])||
                           !MarkdownPlainText.LiteralSpan(text,a,b))return false;
                        int after=b+width;
                        if(after<end&&!Space(text[after])&&".,;!?".IndexOf(text[after])<0)return false;
                        Slice(run,i);
                        Put(c=='`'?"<code>":c=='~'?"<del>":width==2?"<strong>":"<em>");
                        Slice(a,b);
                        Put(c=='`'?"</code>":c=='~'?"</del>":width==2?"</strong>":"</em>");
                        run=i=after;continue;
                    }
                    return false;
                }
                if(end>run)Slice(run,end);
                return true;
            }
            bool Table(int start,int end,ref int next){
                int after,bottom=ModeLines.End(text,next,out after);
                if(bottom-next>MarkdownLivePreview.ParseLimit||end-start<2||bottom-next<2||
                   text[end-1]!='|'||text[next]!='|'||text[bottom-1]!='|')return false;
                if(!Match(start,end,header)||!Match(next,bottom,delimiter)){
                    header=text.Substring(start,end-start);delimiter=text.Substring(next,bottom-next);
                    MarkdownLivePreview.TableShape shape;
                    if(!MarkdownLivePreview.TryTableShape(header,delimiter,out shape))return false;
                    foreach(var align in shape.Alignments)if(align!=MarkdownLivePreview.TableAlignment.Default)return false;
                    columns=shape.HeaderCells.Count;
                }
                Put("<div class=\"table-wrap\"><table>\r\n<thead>\r\n");
                if(!RowRange(start,end,true))return false;
                Put("</thead>\r\n");
                next=after;
                bool body=false;
                while(next<text.Length&&text[next]=='|'){
                    int row=ModeLines.End(text,next,out after);
                    if(row-next>MarkdownLivePreview.ParseLimit||text[row-1]!='|')return false;
                    if(!body){Put("<tbody>\r\n");body=true;}
                    if(!RowRange(next,row,false))return false;
                    next=after;
                }
                if(next<text.Length&&text[next]!='\r'&&text[next]!='\n')return false;
                if(body)Put("</tbody>\r\n");
                Put("</table></div>\r\n");
                return true;
            }
            bool RowRange(int start,int end,bool head){
                Put("<tr>");
                int count=0;
                for(int p=start+1;p<end;){
                    int stop=text.IndexOf('|',p,end-p);
                    if(stop<0)return false;
                    int a=p,b=stop;
                    while(a<b&&Char.IsWhiteSpace(text[a]))a++;
                    while(b>a&&Char.IsWhiteSpace(text[b-1]))b--;
                    if(a==b)return false;
                    Put(head?"<th>":"<td>");
                    if(!InlineRange(a,b))return false;
                    Put(head?"</th>":"</td>");
                    count++;p=stop+1;
                }
                Put("</tr>\r\n");
                return count==columns;
            }
            bool Fence(int start,int end,ref int next){
                if(end-start<3||text[start+1]!='`'||text[start+2]!='`'||end-start>3&&text[start+3]=='`')return false;
                if(!Match(start,end,opener)){
                    opener=text.Substring(start,end-start);
                    char marker;int width;bool blank;
                    if(!MarkdownLivePreview.TryReadFence(opener,out marker,out width,out blank)||
                        MathRender.IsMathFence(opener,out marker,out width))return false;
                    string info=MarkdownLivePreview.FenceInfo(opener)??"";
                    if(MermaidOutput.IsMermaidInfo(info))return false;
                    language=CodeLanguage(info);
                }
                Put("<pre><code");
                if(language.Length!=0){Put(" class=\"language-");Put(language);Put("\"");}
                Put(">");
                bool first=true;
                while(next<text.Length){
                    int at=next,stop=ModeLines.End(text,at,out next);
                    if(Match(at,stop,"```")){Put("</code></pre>\r\n");return true;}
                    if(!first)Put("\r\n");
                    first=false;
                    int from=at;
                    for(int i=at;i<stop;i++){
                        char c=text[i];
                        if(c=='`')return false;
                        if(c>=PlainEscapes.Length||PlainEscapes[c]==null)continue;
                        Slice(from,i);Put(PlainEscapes[c]);from=i+1;
                    }
                    Slice(from,stop);
                }
                return false;
            }
        }
        internal static string RenderFlat(string text,string documentPath,string language){
            return new FlatWriter(text).TryPage(documentPath,language);
        }
        internal void RenderProse(string text){
            bool paragraph=false;
            for(int start=0;start<text.Length;){
                int next,end=ModeLines.End(text,start,out next);
                int level;string body;
                if(start==end){
                    if(paragraph){sb.Append("</p>\r\n");paragraph=false;}
                }else if(text[start]=='#'&&MarkdownPlainText.AtxHeading(text.Substring(start,end-start),out level,out body)){
                    if(paragraph){sb.Append("</p>\r\n");paragraph=false;}
                    WriteHeading(level,body,strip:end>start&&text[end-1]=='\\');
                }else{
                    sb.Append(paragraph?"<br>\r\n":"<p>");paragraph=true;
                    runs.Append(text,start,end);
                }
                start=next;
            }
            if(paragraph)sb.Append("</p>\r\n");
        }
        bool TableShape(string header,string delimiter,out MarkdownLivePreview.TableShape shape){
            if(lastShape!=null&&header==lastHeader&&delimiter==lastDelimiter){shape=lastShape;return true;}
            if(!MarkdownLivePreview.TryTableShape(header,delimiter,out shape))return false;
            lastHeader=header;lastDelimiter=delimiter;lastShape=shape;
            return true;
        }
        internal void Render(string[] lines,int depth){
            var s=new State();
            var blockState=new MarkdownLivePreview.BlockState();
            for(int i=0;i<lines.Length;i++){
                if(s.CloseLiAfter){s.CloseLiAfter=false;Flush(s);CloseLists(s);CloseHtmlLi(HtmlListTop(s));}
                string line=lines[i];
                int lineStart=i;
                MarkdownLivePreview.LineBlockInfo blockInfo;
                blockState=MarkdownLivePreview.StepOutputBlock(lines,i,0,blockState,out blockInfo);
                if(line.Length==0&&!blockInfo.IsVerbatim){Flush(s);continue;}
                MarkdownLivePreview.OutputCodeRange code;
                MarkdownLivePreview.BlockState afterCode;
                if(MarkdownLivePreview.TryOutputCodeRange(lines,i,0,blockInfo,out code,out afterCode)){
                    Flush(s);KeepList(s,code.Start.Fence?blockInfo.After.List:null);
                    if(code.Start.Fence)WriteCode(lines,code.BodyFirst,code.BodyEnd,code.Info);
                    else{
                        WriteHtmlOpen(line,code.Start.Pre);
                        if(code.Start.Single)AppendEscaped(sb,line,code.Start.Pre.End,code.Start.Pre.CloseStart-code.Start.Pre.End,false);
                        else{
                            sb.Append("\r\n");
                            CodeLines(lines,code.BodyFirst,code.BodyEnd);
                            if(code.BodyEnd>code.BodyFirst)sb.Append("\r\n");
                        }
                        sb.Append("</pre>\r\n");
                    }
                    blockState=afterCode;i=code.Last;
                    continue;
                }
                string formula;
                if(MarkdownLivePreview.TryOneLineMath(blockInfo,out formula)){
                    Flush(s);KeepList(s,blockInfo.After.List);
                    sb.Append("<pre><code class=\"language-math\">");
                    AppendEscaped(sb,formula,0,formula.Length,false);
                    sb.Append("</code></pre>\r\n");
                    continue;
                }
                if(blockInfo.Before.Math==0&&blockInfo.After.Math>0){
                    Flush(s);KeepList(s,blockInfo.After.List);
                    int end=i+blockInfo.After.Math;
                    WriteCode(lines,i+1,end,MarkdownLivePreview.FenceInfo(line)??"math");
                    blockState=MarkdownLivePreview.AdvanceBlocks(lines,i+1,end,0,blockState);
                    i=end;
                    continue;
                }
                HtmlFrame htmlListTop=HtmlListTop(s);
                var liItems=htmlListTop!=null?MarkdownPlainText.HtmlLiItems(line):null;
                InlineHtml.Tag liTag;string liBody;bool liClosed;
                if(liItems==null&&htmlListTop!=null&&Markdown.TryHtmlLiStart(line,out liTag,out liBody,out liClosed))
                    liItems=new List<MarkdownPlainText.HtmlLiItem>{new MarkdownPlainText.HtmlLiItem {Tag=liTag,Body=liBody,Closed=liClosed}};
                if(liItems!=null){
                    Flush(s);CloseLists(s);
                    foreach(var item in liItems){
                        CloseHtmlLi(htmlListTop);
                        WriteHtmlOpen(line,item.Tag);
                        if(item.Body!=null)runs.Append(item.Body);
                        sb.Append(item.Closed?"</li>\r\n":"\r\n");
                        htmlListTop.OpenLi=!item.Closed;
                    }
                    continue;
                }
                int htmlTagStart;
                InlineHtml.Tag htmlTag=InlineHtml.BlockTagLine(line,out htmlTagStart);
                if(htmlTag==null&&htmlListTop!=null&&htmlListTop.OpenLi&&blockInfo.Before.Fence=='\0'&&blockInfo.Before.Math==0&&blockInfo.Before.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(blockInfo.Before)){
                    int liClose=MarkdownPlainText.TrailingLiClose(line);
                    if(liClose>=0){
                        line=line.Substring(0,liClose);
                        if(WhiteOnly(line,0)){Flush(s);CloseLists(s);CloseHtmlLi(htmlListTop);continue;}
                        s.CloseLiAfter=true;
                    }
                }
                if(htmlTag!=null){
                    Flush(s);CloseLists(s);
                    if(htmlTag.Name=="pre"&&htmlTag.Closing)continue;
                    MarkdownLivePreview.HeadingRange blockHeading;
                    if(!htmlTag.Closing&&MarkdownLivePreview.TryHtmlHeading(htmlTag,out blockHeading)){
                        int headingClose=HtmlHeadingClose(lines,i,htmlTag.Name,blockState);
                        if(headingClose>i){
                            var headingBody=new StringBuilder();
                            for(int k=i+1;k<headingClose;k++){string part=lines[k].Trim(' ','\t');if(part.Length==0)continue;if(headingBody.Length>0)headingBody.Append(' ');headingBody.Append(part);}
                            WriteHeading(blockHeading.Level,headingBody.ToString(),line,htmlTag);
                            blockState=MarkdownLivePreview.AdvanceBlocks(lines,i+1,headingClose,0,blockState);
                            i=headingClose;
                            continue;
                        }
                    }
                    string element=htmlTag.Name;
                    if(htmlTag.Name=="p"&&!htmlTag.Closing&&ParagraphEnds(lines,i,s,blockState))element="div";
                    if(htmlTag.Closing){
                        if(htmlTag.Name=="li"&&htmlListTop!=null&&htmlListTop.OpenLi){CloseHtmlLi(htmlListTop);continue;}
                        int frame=s.Html.Count-1;
                        while(frame>=0&&s.Html[frame].Name!=htmlTag.Name)frame--;
                        if(frame>=0){
                            while(s.Html.Count-1>frame)PopHtml(s,true);
                            if(s.Html[frame].Division)element="div";
                            PopHtml(s,false);
                        }
                    }
                    WriteHtmlOpen(line,htmlTag,element:element);sb.Append("\r\n");
                    if(!htmlTag.Closing&&!htmlTag.Void&&htmlTag.Name!="li"&&htmlTag.Name!="hr")s.Html.Add(new HtmlFrame {Name=htmlTag.Name,Division=element!=htmlTag.Name});
                    continue;
                }
                InlineHtml.Tag htmlDet,htmlSum;
                if(InlineHtml.DetailsSummaryLine(line,out htmlDet,out htmlSum)){
                    Flush(s);CloseLists(s);
                    WriteHtmlOpen(line,htmlDet);
                    WriteHtmlOpen(line,htmlSum);
                    runs.Append(line,htmlSum.End,htmlSum.CloseStart);
                    sb.Append("</summary>\r\n");
                    s.Html.Add(new HtmlFrame {Name="details"});
                    continue;
                }
                InlineHtml.Tag htmlOpen;
                if(MarkdownPlainText.SingleLineHtmlBlockForOutput(line,out htmlOpen)){
                    Flush(s);CloseLists(s);
                    MarkdownLivePreview.HeadingRange htmlHeading;
                    if(MarkdownLivePreview.TryHtmlHeading(htmlOpen,out htmlHeading)){
                        WriteHeading(htmlHeading.Level,htmlHeading.Body(line),line,htmlOpen);
                        continue;
                    }
                    WriteHtmlOpen(line,htmlOpen);
                    runs.Append(line,htmlOpen.End,htmlOpen.CloseStart);
                    sb.Append("</").Append(htmlOpen.Name).Append(">\r\n");
                    continue;
                }
                if(depth==0&&blockInfo.InHtmlTable&&blockInfo.Before.HtmlTable==0){
                    int htmlTableClose=blockInfo.After.HtmlTableOne?i:i+blockInfo.After.HtmlTable;
                    if(htmlTableClose>=i&&htmlTableClose<lines.Length){
                        string htmlTableSource=HtmlTableModel.JoinSource(lines,i,htmlTableClose);
                        HtmlTableModel htmlTable=htmlTableSource!=null?HtmlTableModel.Parse(htmlTableSource,true):null;
                        if(htmlTable!=null){
                            Flush(s);KeepList(s,MarkdownLivePreview.OutputTableOwner(blockInfo));
                            WriteHtmlTable(htmlTable);
                            i=htmlTableClose;
                            if(i>lineStart)blockState=MarkdownLivePreview.AdvanceBlocks(lines,lineStart+1,i,0,blockState);
                            continue;
                        }
                    }
                }
                if(WhiteOnly(line,0)){Flush(s);continue;}
                if(depth==0&&MarkdownLivePreview.IsTocAt(blockInfo)){
                    Flush(s);CloseLists(s);
                    Defer(null);
                    continue;
                }
                string definitionId,definitionBody;bool note;
                if(ReferenceTable.CanDefine(blockInfo,depth)&&MarkdownPlainText.TryDefinition(line,out definitionId,out definitionBody,out note)&&
                   (note?context.References.OwnedNoteNumber(definitionId,lineStart,depth)>0:context.References.OwnsLink(definitionId,lineStart,depth))){
                    Flush(s);CloseLists(s);
                    if(note){
                        ReferenceTable.FootnoteBodyRange range;
                        if(ReferenceTable.TryFootnoteBodyRange(lines,i,blockInfo,out range)){
                            var body=new StringBuilder(definitionBody);
                            while(i+1<range.EndLineExclusive){
                                string continuation=lines[++i];
                                int start=ReferenceTable.FootnoteContinuationStart(continuation);
                                body.Append('\n').Append(continuation,start,continuation.Length-start);
                            }
                            definitionBody=body.ToString();
                        }
                        int number=context.References.OwnedNoteNumber(definitionId,lineStart,depth);
                        sb.Append("<p class=\"footnote\"");
                        if(number>0){
                            string key=number.ToString(CultureInfo.InvariantCulture);
                            sb.Append(" id=\"fn-").Append(key).Append("\"><a href=\"#fnref-").Append(key).Append("\">").Append(key).Append(".</a> ");
                        }else{
                            sb.Append(">[^");
                            AppendEscaped(sb,definitionId,0,definitionId.Length,false);
                            sb.Append("]: ");
                        }
                        runs.Append(definitionBody);
                        sb.Append("</p>\r\n");
                        if(i>lineStart)blockState=MarkdownLivePreview.AdvanceBlocks(lines,lineStart+1,i,0,blockState);
                    }
                    continue;
                }
                MarkdownLivePreview.TableShape shape;
                if(i+1<lines.Length&&blockInfo.After.TableHeader&&TableShape(line,lines[i+1],out shape)){
                    Flush(s);KeepList(s,MarkdownLivePreview.OutputTableOwner(blockInfo));
                    int columns=shape.HeaderCells.Count;
                    sb.Append("<div class=\"table-wrap\"><table>\r\n<thead>\r\n");
                    Row(line,shape.HeaderCells,columns,shape.Alignments,true);
                    sb.Append("</thead>\r\n");
                    MarkdownLivePreview.LineBlockInfo row;
                    blockState=MarkdownLivePreview.StepOutputBlock(lines,++i,0,blockState,out row);
                    bool body=false;
                    while(i+1<lines.Length){
                        var next=MarkdownLivePreview.StepOutputBlock(lines,i+1,0,blockState,out row);
                        if(!MarkdownLivePreview.IsTableRowStateAt(row))break;
                        i++;blockState=next;
                        if(!body){sb.Append("<tbody>\r\n");body=true;}
                        Row(lines[i],runs.RowCells(lines[i]),columns,shape.Alignments,false);
                    }
                    if(body)sb.Append("</tbody>\r\n");
                    sb.Append("</table></div>\r\n");
                    continue;
                }
                MarkdownLivePreview.HeadingRange heading;
                MarkdownLivePreview.LineBlockInfo underline;
                bool hasHeading=MarkdownLivePreview.TryOutputHeading(s.CloseLiAfter?new[]{line}:lines,s.CloseLiAfter?0:i,0,blockInfo,out heading,out underline);
                MarkdownLivePreview.ListPrefix list;
                bool isItem=MarkdownLivePreview.TryOutputListItem(line,blockInfo,out list);
                if(hasHeading&&!isItem){
                    Flush(s);KeepList(s,MarkdownLivePreview.OutputHeadingOwner(blockInfo,underline));
                    if(s.Levels.Count>0&&sb[sb.Length-1]!='\n')sb.Append("\r\n");
                    WriteHeading(heading.Level,heading.Body(line),strip:heading.BodyEnd==line.Length);
                    if(underline.StateKnown){KeepList(s,underline.After.List);blockState=underline.After;i++;}
                    continue;
                }
                string quoteBody;
                bool explicitQuoteStart=QuoteLine(line,depth,out quoteBody);
                if(MarkdownLivePreview.IsOutputThematicBreak(line,blockInfo)){Flush(s);CloseLists(s);sb.Append("<hr>\r\n");continue;}
                if(explicitQuoteStart){
                    var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(blockInfo);
                    Flush(s);KeepList(s,itemOwner);
                    bool quoteClosedLi=false;
                    string quote=s.CloseLiAfter?quoteBody:MarkdownLivePreview.CollectQuoteRun(lines,0,depth,itemOwner,quoteBody,false,ref i,ref blockState,htmlListTop!=null&&htmlListTop.OpenLi,out quoteClosedLi);
                    if(quoteClosedLi)s.CloseLiAfter=true;
                    WriteQuote(quote,depth,false);
                    continue;
                }
                if(isItem){
                    Flush(s);
                    var item=blockInfo.After.List;
                    bool ordered=list.Ordered,task=list.Task,checkedBox=list.Checked;
                    while(s.Levels.Count>0&&s.Levels[s.Levels.Count-1]!=item.Parent&&
                        !MarkdownLivePreview.OutputListSiblings(s.Levels[s.Levels.Count-1],item))Pop(s);
                    if(s.Levels.Count>0&&MarkdownLivePreview.OutputListSiblings(s.Levels[s.Levels.Count-1],item)){
                        sb.Append("</li>\r\n");
                        s.Levels[s.Levels.Count-1]=item;
                    }else{
                        if(s.Levels.Count>0)sb.Append("\r\n");
                        sb.Append(ordered?"<ol":"<ul");
                        if(ordered&&item.Number!=1)sb.Append(" start=\"").Append(item.Number.ToString(CultureInfo.InvariantCulture)).Append('"');
                        if(task)sb.Append(" class=\"task\"");
                        sb.Append(">\r\n");
                        s.Levels.Add(item);
                    }
                    sb.Append(task?"<li class=\"task\">":"<li>");
                    if(task)sb.Append(checkedBox?"<input type=\"checkbox\" disabled checked> ":"<input type=\"checkbox\" disabled> ");
                    string firstQuote;
                    if(line.IndexOf('>',list.Body)>=0&&QuoteLine(line.Substring(list.Body),depth,out firstQuote)){
                        var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(blockInfo);
                        bool quoteClosedLi=false;
                        string itemQuote=s.CloseLiAfter?firstQuote:MarkdownLivePreview.CollectQuoteRun(lines,0,depth,itemOwner,firstQuote,true,ref i,ref blockState,htmlListTop!=null&&htmlListTop.OpenLi,out quoteClosedLi);
                        if(quoteClosedLi)s.CloseLiAfter=true;
                        WriteQuote(itemQuote,depth,true);
                    }else if(hasHeading)WriteHeading(heading.Level,heading.Body(line),strip:heading.BodyEnd==line.Length);
                    else{s.Soft=true;runs.Append(line,list.Body,line.Length);}
                    continue;
                }
                var owner=blockInfo.After.List;
                if(s.Levels.Count>0&&s.Levels[s.Levels.Count-1]!=owner){Flush(s);KeepList(s,owner);}
                if(s.Levels.Count>0){
                    if(s.Paragraph||s.Soft)sb.Append("<br>\r\n");
                    else{sb.Append("<p>");s.Paragraph=true;}
                    int start=0;while(start<line.Length&&Space(line[start]))start++;
                    runs.Append(line,start,line.Length);
                    continue;
                }
                if(!s.Paragraph){CloseLists(s);sb.Append("<p>");s.Paragraph=true;}
                else sb.Append("<br>\r\n");
                runs.Append(line);
            }
            Flush(s);CloseLists(s);while(s.Html.Count>0)PopHtml(s,s.Html[s.Html.Count-1].Division);
        }
        void CodeLines(string[] lines,int first,int end){
            for(int i=first;i<end;i++){
                if(i>first)sb.Append("\r\n");
                AppendEscaped(sb,lines[i],0,lines[i].Length,false);
            }
        }
        void WriteCode(string[] lines,int first,int end,string info){
            info=info??"";
            if(MermaidOutput.IsMermaidInfo(info)){
                double width,height;
                string body=String.Join("\n",lines,first,end-first);
                string svg=MermaidOutput.RenderSvg(body,"Segoe UI",16,out width,out height);
                if(svg!=null)svg=MermaidOutput.SanitizeSvg(svg);
                if(svg!=null){sb.Append("<figure class=\"mermaid\">").Append(svg.Replace("\n","\r\n")).Append("</figure>\r\n");return;}
            }
            string language=CodeLanguage(info);
            sb.Append("<pre><code");
            if(language.Length>0)sb.Append(" class=\"language-").Append(language).Append('"');
            sb.Append('>');CodeLines(lines,first,end);sb.Append("</code></pre>\r\n");
        }
        void WriteQuote(string text,int depth,bool inItem){
            int newline=text.IndexOf('\n');
            string first=newline<0?text:text.Substring(0,newline);
            int markerEnd=0,titleStart=0;string word="";
            AlertKind kind=depth<MaxQuoteDepth?MarkdownPlainText.AlertMarker(first,0,out markerEnd,out titleStart,out word):AlertKind.None;
            if(kind==AlertKind.None){
                sb.Append("<blockquote>\r\n");
                if(depth<MaxQuoteDepth)Render(MarkdownPlainText.InlineLines(text,0),depth+1);
                else if(!inItem){sb.Append("<p>");AppendText(sb,text,false);sb.Append("</p>\r\n");}
                sb.Append(inItem?"</blockquote>":"</blockquote>\r\n");
                return;
            }
            sb.Append("<div class=\"markdown-alert markdown-alert-").Append(AlertArt.Css(kind)).Append("\">\r\n<p class=\"markdown-alert-title\">");
            sb.Append("<svg viewBox=\"0 0 16 16\" width=\"16\" height=\"16\" aria-hidden=\"true\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"").Append(AlertArt.Stroke(kind)).Append("\"/>");
            string dots=AlertArt.Dots(kind);
            if(dots.Length>0)sb.Append("<path d=\"").Append(dots).Append("\" fill=\"currentColor\" stroke=\"none\"/>");
            sb.Append("</svg>");
            if(titleStart<first.Length)runs.Append(first.Substring(titleStart).TrimEnd(' ','\t'),first.EndsWith("\\",StringComparison.Ordinal));
            else{
                string title=MarkdownPlainText.AlertDefaultTitle(kind,word);
                AppendEscaped(sb,title,0,title.Length,false);
            }
            sb.Append("</p>\r\n");
            if(newline>=0)Render(MarkdownPlainText.InlineLines(text,newline+1),depth+1);
            sb.Append(inItem?"</div>":"</div>\r\n");
        }
        string AnchorText(string body){
            bool literal;
            var key=MarkdownPlainText.InlineSource(body,out literal);
            if(literal)return body;
            if(!key.Matches(lastHeading)){
                lastHeading=key;
                return lastLabel=MainWindow.AnchorLabel(body);
            }
            if(key.Prefix==0)return lastLabel;
            if(labelBuffer==null)labelBuffer=new StringBuilder(lastLabel.Length);
            return labelBuffer.Clear().Append(body,0,key.Prefix).Append(lastLabel,key.Prefix,lastLabel.Length-key.Prefix).ToString();
        }
        void WriteHeading(int level,string body,string htmlLine=null,InlineHtml.Tag htmlTag=null,bool strip=false){
            bool collect=context.TocHeadings!=null&&context.TocHeadings.Count<200;
            string title=context.Title==null||collect?TitleText(body,strip):null;
            if(context.Title==null)context.Title=title;
            string id=context.HeadingId(AnchorText(body));
            if(collect&&title!=null)context.TocHeadings.Add(new TocHeading {Level=level,Id=id,Title=title});
            if(htmlTag!=null)WriteHtmlOpen(htmlLine,htmlTag,false,id);
            else{
                sb.Append("<h").Append((char)('0'+level));
                if(id!=null)AppendAttribute(sb,"id",id);
                sb.Append('>');
            }
            runs.Append(body,strip);
            sb.Append("</h").Append((char)('0'+level)).Append(">\r\n");
        }
        void Defer(EmbeddedAsset image){
            if(insertions==null)insertions=new List<Insertion>();
            insertions.Add(new Insertion {At=sb.Length,Image=image});
        }
        internal string Finish(int titleAt,string title,MainWindow.HtmlOutput stream){
            if(insertions==null)return sb.Insert(titleAt,title).ToString();
            string toc=null;
            if(insertions.Exists(item=>item.Image==null)){
                var nav=new StringBuilder();
                new BlockWriter(context,nav,true).WriteToc();
                toc=nav.ToString();
                if(insertions.Count==1)return sb.Insert(insertions[0].At,toc).Insert(titleAt,title).ToString();
            }
            long length=(long)sb.Length+title.Length;
            foreach(var item in insertions)length+=item.Image==null?toc.Length:4*((item.Image.RawBytes+2L)/3);
            var output=stream??new MainWindow.HtmlOutput(checked((int)length));
            string content=sb.ToString();
            output.Append(content,0,titleAt);
            output.Append(title);
            int at=titleAt;
            foreach(var item in insertions){
                output.Append(content,at,item.At-at);
                if(item.Image==null)output.Append(toc);
                else context.Images.Append(output,item.Image);
                at=item.At;
            }
            output.Append(content,at,content.Length-at);
            return stream==null?output.Finish():null;
        }
        void WriteToc(){
            sb.Append("<nav class=\"toc\"><ul>\r\n");
            var headings=context.TocHeadings;
            if(headings!=null){
                for(int i=0;i<headings.Count;i++){
                    TocHeading heading=headings[i];
                    sb.Append("<li");
                    if(heading.Level>1)sb.Append(" style=\"margin-left:").Append(((heading.Level-1)*1.2).ToString("0.#",CultureInfo.InvariantCulture)).Append("em\"");
                    sb.Append('>');
                    if(heading.Id!=null){sb.Append("<a");AppendAttribute(sb,"href","#"+heading.Id);sb.Append('>');}
                    string title=heading.Title??"";
                    AppendEscaped(sb,title,0,title.Length,false);
                    if(heading.Id!=null)sb.Append("</a>");
                    sb.Append("</li>\r\n");
                }
            }
            sb.Append("</ul></nav>\r\n");
        }
        string TitleText(string body,bool strip){
            if(MarkdownPlainText.LiteralSpan(body,0,body.Length)){
                bool normalized=true;
                for(int i=0;i<body.Length;i++){
                    if(Char.IsSurrogate(body[i])){normalized=false;break;}
                    if(!Char.IsWhiteSpace(body[i]))continue;
                    if(body[i]!=' '||i==0||i==body.Length-1||body[i-1]==' '){normalized=false;break;}
                }
                if(normalized)return body.Length==0?null:body;
            }
            var trial=new StringBuilder();
            new BlockWriter(context,trial,true).runs.Append(body,strip);
            string text=trial.ToString();
            int open=text.IndexOf('<');
            if(open>=0){
                trial.Clear();
                int start=0;
                while(open>=0){
                    int close=text.IndexOf('>',open+1);
                    if(close<0)break;
                    trial.Append(text,start,open-start);
                    start=close+1;open=text.IndexOf('<',start);
                }
                text=trial.Append(text,start,text.Length-start).ToString();
            }
            text=System.Net.WebUtility.HtmlDecode(text);
            trial.Clear();
            int at=0;
            while(at<text.Length){
                if(Char.IsWhiteSpace(text[at])){at++;continue;}
                int start=at++;
                while(at<text.Length&&!Char.IsWhiteSpace(text[at]))at++;
                if(trial.Length>0)trial.Append(' ');
                trial.Append(text,start,at-start);
            }
            return trial.Length==0?null:trial.ToString();
        }
        void WriteHtmlOpen(string value,InlineHtml.Tag tag,bool restoreEscapes=false,string id=null,string element=null){
            if(element==null)element=tag.Name;
            sb.Append('<');
            if(tag.Closing){sb.Append('/').Append(element).Append('>');return;}
            sb.Append(element);
            if(id!=null)AppendAttribute(sb,"id",id);
            if(tag.Name!="hr"){
                foreach(KeyValuePair<string,string> attribute in InlineHtml.Attributes(value,tag)){
                    if(!HtmlAttributeAllowed(tag.Name,attribute.Key))continue;
                    string name=attribute.Key.ToLowerInvariant();
                    if(attribute.Value==null)sb.Append(' ').Append(name);
                    else{
                        string rawValue=restoreEscapes?RestoreCodeEscapes(attribute.Value):attribute.Value;
                        AppendAttribute(sb,name,MarkdownPlainText.DecodeEntities(rawValue));
                    }
                }
            }
            sb.Append('>');
        }
        static bool HtmlAttributeAllowed(string tagName,string attrName){
            switch(attrName.ToLowerInvariant()){
                case "align":case "open":case "width":case "height":
                case "src":case "alt":case "href":case "title":return true;
                case "start":case "reversed":return tagName=="ol";
                case "value":return tagName=="li";
                default:return false;
            }
        }
        void Row(string line,List<MarkdownLivePreview.Cell> cells,int columns,List<MarkdownLivePreview.TableAlignment> alignments,bool header){
            sb.Append("<tr>");
            string tag=header?"th":"td";
            for(int c=0;c<columns;c++){
                sb.Append('<').Append(tag);
                if(c<alignments.Count){
                    var alignment=alignments[c];
                    if(alignment!=MarkdownLivePreview.TableAlignment.Default)sb.Append(" style=\"text-align:").Append(alignment==MarkdownLivePreview.TableAlignment.Center?"center":alignment==MarkdownLivePreview.TableAlignment.Right?"right":"left").Append('"');
                }
                sb.Append('>');
                if(c<cells.Count)MarkdownPlainText.AppendCell(runs,line,cells[c],c==cells.Count-1&&cells[c].End==line.Length,false);
                sb.Append("</").Append(tag).Append('>');
            }
            sb.Append("</tr>\r\n");
        }
        void WriteHtmlTable(HtmlTableModel model){
            sb.Append("<div class=\"table-wrap\"><table>\r\n");
            if(model.Caption!=null&&model.Caption.Length>0){
                sb.Append("<caption>");
                WriteHtmlTableRuns(model.Caption);
                sb.Append("</caption>\r\n");
            }
            bool inHead=false,inBody=false;
            for(int r=0;r<model.Rows.Length;r++){
                HtmlTableRow row=model.Rows[r];
                if(row.InHead){
                    if(inBody){sb.Append("</tbody>\r\n");inBody=false;}
                    if(!inHead){sb.Append("<thead>\r\n");inHead=true;}
                }else{
                    if(inHead){sb.Append("</thead>\r\n");inHead=false;}
                    if(!inBody){sb.Append("<tbody>\r\n");inBody=true;}
                }
                sb.Append("<tr>");
                for(int c=0;c<row.Cells.Length;c++){
                    HtmlTableCell cell=row.Cells[c];
                    string tag=cell.IsTh?"th":"td";
                    sb.Append('<').Append(tag);
                    if(cell.ColSpan>1)sb.Append(" colspan=\"").Append(cell.ColSpan.ToString(CultureInfo.InvariantCulture)).Append('"');
                    if(cell.RowSpan>1)sb.Append(" rowspan=\"").Append(cell.RowSpan.ToString(CultureInfo.InvariantCulture)).Append('"');
                    if(cell.Align!=HtmlTableAlign.None){
                        string alignName=cell.Align==HtmlTableAlign.Center?"center":cell.Align==HtmlTableAlign.Right?"right":"left";
                        sb.Append(" style=\"text-align:").Append(alignName).Append('"');
                    }else if(cell.IsTh){
                        sb.Append(" style=\"text-align:center\"");
                    }
                    sb.Append('>');
                    WriteHtmlTableRuns(cell.Runs);
                    sb.Append("</").Append(tag).Append('>');
                }
                sb.Append("</tr>\r\n");
            }
            if(inHead)sb.Append("</thead>\r\n");
            if(inBody)sb.Append("</tbody>\r\n");
            sb.Append("</table></div>\r\n");
        }
        static bool LinkContinues(HtmlTableRun[] runs,int at,string link){
            for(;at<runs.Length;at++)if(!runs[at].Break)return runs[at].Href==link;
            return false;
        }
        void WriteHtmlTableRuns(HtmlTableRun[] runs){
            if(runs==null)return;
            string link=null;bool anchor=false;
            for(int i=0;i<runs.Length;i++){
                HtmlTableRun run=runs[i];
                if(run.Break){
                    if(anchor&&!LinkContinues(runs,i+1,link)){sb.Append("</a>");anchor=false;link=null;}
                    sb.Append("<br>");continue;
                }
                bool isImage=!string.IsNullOrEmpty(run.ImageSrc);
                if(!isImage&&string.IsNullOrEmpty(run.Text))continue;
                if(run.Href!=link){
                    if(anchor)sb.Append("</a>");
                    link=run.Href;
                    string href=link==null?null:LinkTarget(context,link);
                    anchor=href!=null;
                    if(anchor){sb.Append("<a");AppendAttribute(sb,"href",AnchorHref(href));sb.Append('>');}
                }
                if(run.Bold)sb.Append("<strong>");
                if(run.Italic)sb.Append("<em>");
                if(run.Strike)sb.Append("<s>");
                if(run.Underline)sb.Append("<u>");
                if(run.Code)sb.Append("<code>");
                if(run.Pre)sb.Append("<span style=\"white-space:pre-wrap\">");
                if(isImage){
                    string alt=run.ImageAlt??"";
                    if(!AppendHtmlImage(run.ImageSrc,alt,run.ImageWidth,run.ImageHeight))
                        AppendMissingImageFallback(alt);
                }else AppendEscaped(sb,run.Text,0,run.Text.Length,false);
                if(run.Pre)sb.Append("</span>");
                if(run.Code)sb.Append("</code>");
                if(run.Underline)sb.Append("</u>");
                if(run.Strike)sb.Append("</s>");
                if(run.Italic)sb.Append("</em>");
                if(run.Bold)sb.Append("</strong>");
            }
            if(anchor)sb.Append("</a>");
        }
        void AppendMissingImageFallback(string alt){
            string fallback=context.ImageLabel+alt+"]";
            AppendEscaped(sb,fallback,0,fallback.Length,false);
        }
        bool BeginImage(string src){
            EmbeddedAsset embedded;
            string fragment;
            string source=ResolveImage(context,src,quiet,out embedded,out fragment);
            if(source==null)return false;
            sb.Append("<img");
            if(embedded==null)AppendAttribute(sb,"src",source);
            else{
                sb.Append(" src=\"").Append(source);
                Defer(embedded);
                AppendEscaped(sb,fragment,0,fragment.Length,true);
                sb.Append('"');
            }
            return true;
        }
        bool AppendHtmlImage(string src,string alt,double w,double h){
            if(!BeginImage(src))return false;
            AppendAttribute(sb,"alt",alt);
            if(w>0&&h>0)InlineHtml.ImageSize(w,h,w,h,700,out w,out h);
            if(w>0)AppendAttribute(sb,"width",Math.Min(700,w).ToString("0.###",CultureInfo.InvariantCulture));
            if(h>0)AppendAttribute(sb,"height",Math.Min(700,h).ToString("0.###",CultureInfo.InvariantCulture));
            sb.Append('>');
            return true;
        }
        static string CodeLanguage(string info){
            info=info.Trim();
            StringBuilder word=null;
            int i=0;
            for(;i<info.Length&&!Char.IsWhiteSpace(info[i]);i++){
                char c=info[i];
                if(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='_'||c=='+'||c=='#'||c=='-'||c=='.'){
                    if(word!=null)word.Append(c);
                }else if(word==null)word=new StringBuilder().Append(info,0,i);
            }
            return word!=null?word.ToString():i==info.Length?info:info.Substring(0,i);
        }

        void RenderInline(string value,bool stripLineEnd){
            if(value.Length<=MarkdownLivePreview.ParseLimit||value.IndexOf('\n')<0){
                var part=MarkdownPlainText.PrepareInlinePart(value,context.References,null,stripLineEnd);
                Inline(part.Value,0,false,part.Limit);
                return;
            }
            var parts=MarkdownPlainText.PrepareInline(value,context.References,stripLineEnd:stripLineEnd);
            for(int i=0;i<parts.Length;i++){
                if(i>0)sb.Append("<br>\r\n");
                Inline(parts[i].Value,parts.Length>1?1:0,false,parts[i].Limit);
            }
        }
        void Nested(string value,int start,int end,int depth,bool insideLink,int limit){
            if(MarkdownPlainText.LiteralSpan(value,start,end))sb.Append(value,start,end-start);
            else Inline(value.Substring(start,end-start),depth+1,insideLink,limit);
        }
        void Inline(string value,int depth,bool insideLink=false,int limit=MarkdownLivePreview.ParseLimit){
            if(depth>MaxInlineDepth){AppendText(sb,value,false);return;}
            if(depth==0&&value.IndexOf('\n')>=0)value=value.Replace("\\\n","\n");
            string[] lines=MarkdownPlainText.SplitLongInlineLines(value,limit);
            if(lines!=null){
                for(int i=0;i<lines.Length;i++){
                    if(i>0)sb.Append("<br>\r\n");
                    Inline(lines[i],depth+1,insideLink,limit);
                }
                return;
            }
            int at=0;
            foreach(var token in MarkdownLivePreview.InlineTokens(value,limit:limit)){
                if(token.Start<at)continue;
                int start=token.BodyStart,end=token.BodyEnd;
                if(token.Kind==MarkdownLivePreview.InlineTokenKind.Reference)continue;
                string note=null;
                if(token.Kind==MarkdownLivePreview.InlineTokenKind.Footnote){
                    if(insideLink)continue;
                    note=RestoreEscapes(value.Substring(start,end-start));
                    if(!context.References.Notes.ContainsKey(note))continue;
                }
                if(token.Start>at)AppendText(sb,value,at,token.Start,false);
                switch(token.Kind){
                    case MarkdownLivePreview.InlineTokenKind.Html:
                        if(token.Tag==null)sb.Append("<br>\r\n");
                        else AppendHtml(value,token.Tag,token.Tag.Name=="picture"?InlineHtml.Parse(value):null,depth,insideLink,limit);
                        break;
                    case MarkdownLivePreview.InlineTokenKind.HtmlComment:break;
                    case MarkdownLivePreview.InlineTokenKind.Math:
                        AppendText(sb,value,token.Start,token.End,true);break;
                    case MarkdownLivePreview.InlineTokenKind.Code:
                        sb.Append("<code>");AppendText(sb,value,start,end,true);sb.Append("</code>");break;
                    case MarkdownLivePreview.InlineTokenKind.Image:AppendImage(value,start,end,token.TargetStart,token.TargetEnd);break;
                    case MarkdownLivePreview.InlineTokenKind.Link:AppendLink(value,start,end,token.TargetStart,token.TargetEnd,depth,insideLink,limit);break;
                    case MarkdownLivePreview.InlineTokenKind.Footnote:AppendFootnote(note);break;
                    case MarkdownLivePreview.InlineTokenKind.Strong:Wrap("strong",value,start,end,depth,insideLink,limit);break;
                    case MarkdownLivePreview.InlineTokenKind.Strike:Wrap("del",value,start,end,depth,insideLink,limit);break;
                    case MarkdownLivePreview.InlineTokenKind.Emphasis:Wrap("em",value,start,end,depth,insideLink,limit);break;
                    case MarkdownLivePreview.InlineTokenKind.Highlight:Wrap("mark",value,start,end,depth,insideLink,limit);break;
                    case MarkdownLivePreview.InlineTokenKind.Autolink:{
                        string target=value.Substring(start,end-start);
                        string href=insideLink?null:LinkTarget(context,RestoreCodeEscapes(target.IndexOf(':')<0?"mailto:"+target:target));
                        if(href!=null){sb.Append("<a");AppendAttribute(sb,"href",href);sb.Append('>');}
                        AppendText(sb,target,true);
                        if(href!=null)sb.Append("</a>");
                        break;
                    }
                    default:AppendText(sb,value,token.Start,token.End,false);break;
                }
                at=token.End;
            }
            if(at<value.Length)AppendText(sb,value,at,value.Length,false);
        }
        void AppendHtml(string value,InlineHtml.Tag tag,Dictionary<int,InlineHtml.Tag> html,int depth,bool insideLink,int limit){
            string name=tag.Name;
            if(name=="picture"){
                InlineHtml.Tag image=InlineHtml.PictureImage(html,tag);
                if(image!=null){sb.Append("<picture>");AppendHtml(value,image,html,depth,insideLink,limit);sb.Append("</picture>");}
                else AppendText(sb,value.Substring(tag.Start,tag.CloseEnd-tag.Start),false);
                return;
            }
            if(name=="img"){
                string alt=RestoreCodeEscapes(InlineHtml.Attribute(value,tag,"alt"));
                double w=InlineHtml.Dimension(value,tag,"width"),h=InlineHtml.Dimension(value,tag,"height");
                string src=RestoreCodeEscapes(InlineHtml.Attribute(value,tag,"src"));
                runs.Dynamic(delegate{if(!AppendHtmlImage(src,alt,w,h))AppendMissingImageFallback(alt);});
                return;
            }
            if(name=="br"||name=="wbr"){sb.Append('<').Append(name).Append('>');return;}
            if(name=="hr"){sb.Append("<hr>");return;}
            if(InlineHtml.BlockName(name)){
                WriteHtmlOpen(value,tag,true);
                if(name=="pre"){
                    string preBody=MarkdownPlainText.HtmlCodeText(value.Substring(tag.End,tag.CloseStart-tag.End),name);
                    AppendEscaped(sb,preBody,0,preBody.Length,false);
                }
                else Nested(value,tag.End,tag.CloseStart,depth,insideLink,limit);
                sb.Append("</").Append(name).Append('>');
                return;
            }
            if(name=="span"||name=="font"){
                int length=tag.End-tag.Start;
                if(lastSpanTag==null||lastSpanTag.Length!=length||String.CompareOrdinal(value,tag.Start,lastSpanTag,0,length)!=0){
                    lastSpanTag=value.Substring(tag.Start,length);
                    lastSpanStyle=SpanStyle(InlineHtml.StyleSource(value,tag));
                }
                string style=lastSpanStyle;
                if(style!=null)sb.Append("<span style=\"").Append(style).Append("\">");
                Nested(value,tag.End,tag.CloseStart,depth,insideLink,limit);if(style!=null)sb.Append("</span>");return;
            }
            string href=name=="a"&&!insideLink?LinkTarget(context,RestoreCodeEscapes(InlineHtml.Attribute(value,tag,"href"))):null;
            bool emit=name!="a"||href!=null;
            if(emit){
                sb.Append('<').Append(name);
                if(href!=null)AppendAttribute(sb,"href",AnchorHref(href));
                string attribute=name=="time"?"datetime":name=="abbr"||name=="dfn"?"title":null;
                if(attribute!=null){string title=RestoreCodeEscapes(InlineHtml.Attribute(value,tag,attribute));if(title.Length>0)AppendAttribute(sb,attribute,title);}
                sb.Append('>');
            }
            if(InlineHtml.Code(name))AppendTextValue(sb,MarkdownPlainText.HtmlCodeText(value.Substring(tag.End,tag.CloseStart-tag.End),name));
            else Nested(value,tag.End,tag.CloseStart,depth,insideLink||href!=null,limit);
            if(emit)sb.Append("</").Append(name).Append('>');
        }
        void Wrap(string tag,string value,int start,int stop,int depth,bool insideLink,int limit){
            sb.Append('<').Append(tag).Append('>');
            Nested(value,start,stop,depth,insideLink,limit);
            sb.Append("</").Append(tag).Append('>');
        }
        static string RestoreDestination(string address){
            string raw=RestoreCodeEscapes(address);
            if(raw.IndexOf('\\')<0)return raw;
            int colon=raw.IndexOf(':');
            if(raw.StartsWith("//",StringComparison.Ordinal)||colon>1&&Uri.CheckSchemeName(raw.Substring(0,colon))&&!raw.StartsWith("file:",StringComparison.OrdinalIgnoreCase))
                return RestoreEscapes(address);
            return raw.Replace(@"\(","(").Replace(@"\)",")");
        }
        void AppendImage(string value,int altStart,int altEnd,int targetStart,int targetEnd){
            string alt=value.Substring(altStart,altEnd-altStart),address,title;
            MarkdownPlainText.TargetParts(value,targetStart,targetEnd,out address,out title);
            address=RestoreDestination(address);
            runs.Dynamic(delegate{WriteImage(alt,address,title);});
        }
        void WriteImage(string alt,string address,string title){
            if(!BeginImage(address)){
                sb.Append("<span class=\"missing-image\">");
                AppendEscaped(sb,context.ImageLabel,0,context.ImageLabel.Length,false);
                AppendText(sb,alt,false);
                sb.Append("]</span>");
                return;
            }
            AppendAttribute(sb,"alt",RestoreEscapes(alt));
            if(title.Length>0)AppendAttribute(sb,"title",RestoreEscapes(title));
            sb.Append('>');
        }
        void AppendFootnote(string id){
            int number=context.References.Number(id);
            if(number==0){sb.Append("[^");AppendEscaped(sb,id,0,id.Length,false);sb.Append(']');return;}
            string key=number.ToString(CultureInfo.InvariantCulture);
            sb.Append("<sup><a href=\"#fn-").Append(key).Append('"');
            if(!quiet&&context.NoteUsed.Add(key)){
                runs.SideEffect();
                sb.Append(" id=\"fnref-").Append(key).Append('"');
            }
            sb.Append('>').Append(key).Append("</a></sup>");
        }
        void AppendLink(string value,int labelStart,int labelEnd,int targetStart,int targetEnd,int depth,bool insideLink,int limit){
            if(insideLink){Nested(value,labelStart,labelEnd,depth,true,limit);return;}
            string address,title;
            MarkdownPlainText.TargetParts(value,targetStart,targetEnd,out address,out title);
            address=RestoreDestination(address);
            string href=LinkTarget(context,address);
            if(href!=null)href=AnchorHref(href);
            if(href!=null){
                sb.Append("<a");AppendAttribute(sb,"href",href);
                if(title.Length>0)AppendAttribute(sb,"title",RestoreEscapes(title));
                sb.Append('>');
            }
            Nested(value,labelStart,labelEnd,depth,href!=null,limit);
            if(href!=null)sb.Append("</a>");
        }
    }
}
}
