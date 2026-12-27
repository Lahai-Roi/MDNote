using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Text.RegularExpressions;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;using System.Windows.Media.Imaging;using System.Globalization;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using VisualLine=ICSharpCode.AvalonEdit.Rendering.VisualLine;
using TextLine=System.Windows.Media.TextFormatting.TextLine;
using TextView=ICSharpCode.AvalonEdit.Rendering.TextView;
namespace MDNote {public partial class MainWindow {
static string NormalizeRtfUnicode(string value){var result=new StringBuilder();foreach(char character in value){if(character>127)result.Append("\\u").Append(unchecked((short)character)).Append('?');else result.Append(character);}return result.ToString();}
List<string> PastedImagesOf(DocumentTab state){
    if(state==null)return null;
    List<string> images;
    if(!pastedImages.TryGetValue(state,out images)){images=new List<string>();pastedImages.Add(state,images);}
    return images;
}
void ForgetPastedImages(DocumentTab state){
    if(state==null)return;
    try{pastedImages.Remove(state);}catch(Exception){}
}
#if PROBES
internal static string ImageTempFolderOverride=null;
#endif
static string PastedImageTempFolder(){
#if PROBES
    string forced=ImageTempFolderOverride;
    if(!String.IsNullOrEmpty(forced))return forced;
#endif
    /* Portable copies need separate image staging folders because cleanup cannot see another copy's recovery drafts. */
    return Path.Combine(ImageStagingBase(),ImageStagingTail());
}
internal static string ImageStagingTail(){return AppDataPaths.Portable?"images":@"MDNote\images";}
internal static string ImageStagingBase(){
    if(AppDataPaths.Portable)return AppDataPaths.Root;
    string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    if(String.IsNullOrEmpty(documents))documents=Path.GetTempPath();
    return documents;
}
static string PastedImageFolder(string documentPath){
    try{
        string folder=Path.GetDirectoryName(Path.GetFullPath(documentPath));
        string name=Path.GetFileNameWithoutExtension(documentPath);
        if(String.IsNullOrEmpty(folder)||String.IsNullOrEmpty(name))return null;
        string own=Path.Combine(folder,name);
        if(SamePicturePath(own,documentPath))own+="_images";
        return SamePicturePath(own,PastedImageTempFolder())?own+"-2":own;
    }catch(Exception){return null;}
}
static string WritePng(BitmapSource image,string folder,byte[] png){
    const uint fileExists=0x80070050u,alreadyExists=0x800700B7u;
    string stem="image-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
    PngBitmapEncoder encoder=null;
    if(png==null){encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));}
    for(int number=1;number<=999;number++){
        string name=number==1?stem:stem+"-"+number.ToString(CultureInfo.InvariantCulture);
        string file=Path.Combine(folder,name+".png");
        FileStream stream;
        try{stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
        catch(IOException error){
            uint code=unchecked((uint)error.HResult);
            if(code!=fileExists&&code!=alreadyExists)throw;
            continue;
        }
        bool saved=false;
        try{using(stream){if(png==null)encoder.Save(stream);else stream.Write(png,0,png.Length);saved=true;}}
        finally{if(!saved)try{File.Delete(file);}catch(Exception){}}
        return file;
    }
    return null;
}
static bool ImageInsideFolder(string file,string folder){
    try{
        string full=Path.GetFullPath(file);
        string parent=Path.GetFullPath(folder);
        if(parent.Length==0||parent[parent.Length-1]!='\\')parent=parent+"\\";
        return full.Length>parent.Length&&full.StartsWith(parent,StringComparison.OrdinalIgnoreCase);
    }catch(Exception){return false;}
}
static bool ImageDirectlyInFolder(string file,string folder){
    try{
        string parent=Path.GetDirectoryName(Path.GetFullPath(file));
        string wanted=Path.GetFullPath(folder).TrimEnd('\\');
        return !String.IsNullOrEmpty(parent)&&String.Equals(parent.TrimEnd('\\'),wanted,StringComparison.OrdinalIgnoreCase);
    }catch(Exception){return false;}
}
static bool IsTempPicture(string file){return ImageDirectlyInFolder(file,PastedImageTempFolder());}
string ImageLinkReference(string file){
    if(IsTempPicture(file))return MarkdownCommands.ImageReference("",file);
    return MarkdownCommands.ImageReference(DocumentAssetBasePath(),file);
}
static bool SameImageContent(string left,string right){
    if(SamePicturePath(left,right))return true;
    try{
        var one=new FileInfo(left);var two=new FileInfo(right);
        if(one.Length!=two.Length)return false;
        using(var first=File.OpenRead(left))
        using(var second=File.OpenRead(right)){
            var bufferA=new byte[81920];var bufferB=new byte[81920];
            while(true){
                int readA=first.Read(bufferA,0,bufferA.Length);
                int readB=second.Read(bufferB,0,bufferB.Length);
                if(readA!=readB)return false;
                if(readA==0)return true;
                for(int i=0;i<readA;i++)if(bufferA[i]!=bufferB[i])return false;
            }
        }
    }catch(Exception){return false;}
}
static string CopiedImageFile(string source,string folder){
    bool created;
    return CopiedImageFile(source,folder,out created);
}
static string CopiedImageFile(string source,string folder,out bool created){
    created=false;
    string name=Path.GetFileName(source);
    string stem=Path.GetFileNameWithoutExtension(name);
    string extension=Path.GetExtension(name);
    for(int number=1;number<=999;number++){
        string candidate=Path.Combine(folder,number==1?name:stem+"-"+number.ToString(CultureInfo.InvariantCulture)+extension);
        try{
            if(File.Exists(candidate)){
                if(SameImageContent(source,candidate))return candidate;
                continue;
            }
            File.Copy(source,candidate,false);
            created=true;
            return candidate;
        }catch(IOException){
            if(!File.Exists(candidate))return null;
        }catch(UnauthorizedAccessException){return null;}
        catch(ArgumentException){return null;}
        catch(NotSupportedException){return null;}
    }
    return null;
}
string ImageFileForInsert(string file){
    try{
        string full=Path.GetFullPath(file);
        string folder=PastedImageTempFolder();
        if(String.IsNullOrEmpty(folder)||!File.Exists(full))return ImageInsertFailed();
        string docPath=DocumentAssetBasePath();
        if(String.IsNullOrEmpty(docPath)){
            if(ImageInsideFolder(full,folder)){if(ImageDirectlyInFolder(full,folder))RecordStagedImageForUndo(activeDocument,full);return full;}
        }else{
            if(ImageDirectlyInFolder(full,folder)){RecordStagedImageForUndo(activeDocument,full);return full;}
            string own=PastedImageFolder(docPath);
            if(!String.IsNullOrEmpty(own)&&ImageInsideFolder(full,own))return full;
        }
        Directory.CreateDirectory(folder);
        string copied=CopiedImageFile(full,folder);
        if(copied!=null){RecordStagedImageForUndo(activeDocument,copied);return copied;}
    }catch(Exception error){
        System.Diagnostics.Trace.TraceError("MDNote image copy: {0}: {1}",error.GetType().Name,error.Message);
    }
    return ImageInsertFailed();
}
string ImageInsertFailed(){
    if(!Program.IsSelfTest)ShowDocumentNotice(T("문서 이미지 폴더를 만들거나 이미지를 복사할 수 없습니다."),"MDNote");
    return null;
}
string[] ImageFilesForInsert(string[] files){
    if(files==null||files.Length==0)return files;
    if(PlainText)return files;
    var result=new string[files.Length];
    for(int i=0;i<files.Length;i++){
        result[i]=ImageFileForInsert(files[i]);
        if(result[i]==null)return null;
    }
    return result;
}
static BitmapSource ClipboardImage(IDataObject data,out byte[] png){
    png=null;
    if(data==null)return null;
    object value=null;
    bool ok=ClipboardRetry.Try(delegate{
        value=null;
        if(data.GetDataPresent("PNG"))value=data.GetData("PNG");
        if(value==null&&data.GetDataPresent(DataFormats.Bitmap))value=data.GetData(DataFormats.Bitmap);
        if(value==null&&data.GetDataPresent("DeviceIndependentBitmap"))value=data.GetData("DeviceIndependentBitmap");
    });
    if(!ok)return null;
    return BitmapSourceOf(value,out png);
}
static bool PlainPng(byte[] data){
    if(data.Length<45||data[0]!=137||data[1]!=80||data[2]!=78||data[3]!=71||data[4]!=13||data[5]!=10||data[6]!=26||data[7]!=10)return false;
    bool pixels=false;
    for(int at=8;at<=data.Length-12;){
        int length=(data[at]<<24)|(data[at+1]<<16)|(data[at+2]<<8)|data[at+3];
        if(length<0||length>data.Length-at-12)return false;
        string type=Encoding.ASCII.GetString(data,at+4,4);
        if(at==8){if(type!="IHDR"||length!=13)return false;}
        else if(type=="IEND")return pixels&&length==0&&at==data.Length-12;
        else if(type=="IDAT")pixels=true;
        else if(type!="PLTE"&&type!="tRNS"&&type!="pHYs"&&type!="gAMA"&&type!="sRGB"&&type!="cHRM")return false;
        at+=length+12;
    }
    return false;
}
static BitmapSource BitmapSourceOf(object value,out byte[] png){
    png=null;
    if(value==null)return null;
    var source=value as BitmapSource;
    if(source!=null)return source;
    var stream=value as Stream;
    if(value is byte[])stream=new MemoryStream((byte[])value,false);
    if(stream!=null){
        try{
            var memory=stream as MemoryStream;
            bool entire=memory!=null&&memory.Position==0;
            var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            if(decoder.Frames.Count>0){
                if(entire&&decoder.Frames.Count==1){
                    byte[] bytes=memory.ToArray();
                    if(PlainPng(bytes))png=bytes;
                }
                return decoder.Frames[0];
            }
        }catch(Exception){}
        try{stream.Position=0;}catch(Exception){}
        try{var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();return bitmap;}catch(Exception){return null;}
    }
    var drawing=value as System.Drawing.Image;
    if(drawing!=null){
        using(var memory=new MemoryStream()){
            drawing.Save(memory,System.Drawing.Imaging.ImageFormat.Png);
            memory.Position=0;
            try{var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=memory;bitmap.EndInit();bitmap.Freeze();return bitmap;}catch(Exception){return null;}
        }
    }
    return null;
}
bool PasteClipboardImage(IDataObject data){
    if(data==null)return false;
    bool hasText=false;string text=null;
    bool ok=ClipboardRetry.Try(delegate{hasText=data.GetDataPresent(DataFormats.UnicodeText);if(hasText)text=data.GetData(DataFormats.UnicodeText) as string;});
    if(!ok)return false;
    if(PlainText)return false;
    string[] imageFiles=ClipboardImageFileList(data);
    if(imageFiles!=null){
        if(documentOperationBusy){ShowImageBusyNotice();return true;}
        InsertImageFilesAtCaret(imageFiles);
        return true;
    }
    if(hasText&&!String.IsNullOrEmpty(text))return false;
    byte[] png;
    BitmapSource image=ClipboardImage(data,out png);
    if(image==null)return false;
    if(documentOperationBusy){ShowImageBusyNotice();return true;}
    string folder=PastedImageTempFolder();
    if(String.IsNullOrEmpty(folder))return false;
    string file;
    try{
        Directory.CreateDirectory(folder);
        file=WritePng(image,folder,png);
    }catch(Exception error){
        System.Diagnostics.Trace.TraceError("MDNote image paste: {0}: {1}",error.GetType().Name,error.Message);
        return false;
    }
    if(file==null)return false;
    if(path==""){
        var images=PastedImagesOf(activeDocument);
        if(images!=null)images.Add(file);
    }
    RecordStagedImageForUndo(activeDocument,file);
    InsertImageFilesAtCaret(new string[]{file});
    return true;
}
string[] ClipboardImageFileList(IDataObject data){
    if(data==null)return null;
    string[] files=null;
    bool read=ClipboardRetry.Try(delegate{
        files=null;
        if(!data.GetDataPresent(DataFormats.FileDrop))return;
        files=data.GetData(DataFormats.FileDrop) as string[];
    });
    if(!read||files==null||files.Length==0)return null;
    if(!MarkdownCommands.AllImageFiles(files))return null;
    string[] present=MarkdownCommands.ExistingImageFiles(files);
    return present.Length==0?null:present;
}
sealed class PastedImageLink {
    internal int Offset,Length;
    internal bool Angle,Html;
    internal string File;
    internal bool Copy;
    internal PastedImageLink(int offset,int length,bool angle,bool html,string file,bool copy){Offset=offset;Length=length;Angle=angle;Html=html;File=file;Copy=copy;}
}
static bool HasPictureTag(string body){return body.IndexOf("<img",StringComparison.OrdinalIgnoreCase)>=0;}
static bool MayHavePictures(string body){return body.IndexOf("![",StringComparison.Ordinal)>=0||HasPictureTag(body);}
static readonly bool[] imagePathSyntax=ImagePathSyntax();
static bool[] ImagePathSyntax(){
    var syntax=new bool[Char.MaxValue+1];
    foreach(char c in "/\\%&:")syntax[c]=true;
    return syntax;
}
static bool HasImagePathSyntax(char[] text,int count){
    var syntax=imagePathSyntax;
    int i=0;
    for(;i<=count-4;i+=4)
        if(syntax[text[i]]|syntax[text[i+1]]|syntax[text[i+2]]|syntax[text[i+3]])return true;
    for(;i<count;i++)if(syntax[text[i]])return true;
    return false;
}
static bool MayHavePictures(ITextSource source,bool requirePath){
    if(source==null||source.TextLength<2)return false;
    char[] chunk=new char[Math.Max(16,Math.Min(16384,source.TextLength))];
    int carry=0;bool picture=false;
    using(var reader=source.CreateReader()){
        for(;;){
            int read=reader.ReadBlock(chunk,carry,chunk.Length-carry);
            if(read<=0)return false;
            int total=carry+read;
            if(requirePath&&HasImagePathSyntax(chunk,total))requirePath=false;
            for(int i=0;!picture&&i<total;i++){
                char c=chunk[i];
                if(c=='!'&&i+1<total&&chunk[i+1]=='[')picture=true;
                if(c=='<'&&i+3<total&&(chunk[i+1]=='i'||chunk[i+1]=='I')&&(chunk[i+2]=='m'||chunk[i+2]=='M')&&(chunk[i+3]=='g'||chunk[i+3]=='G'))picture=true;
            }
            if(picture&&!requirePath)return true;
            carry=Math.Min(3,total);
            if(carry>0)Array.Copy(chunk,total-carry,chunk,0,carry);
        }
    }
}
static void PastedImageLinks(TextDocument document,string body,List<PastedImageLink> links,string baseFolder,string oldFolder){
    if(body.IndexOf("![",StringComparison.Ordinal)>=0)foreach(var span in MarkdownLivePreview.ImageSpans(document,body))
        AddPastedImageLink(links,span.Offset,span.Length,span.Angle,false,span.Source,baseFolder,oldFolder);
    if(!HasPictureTag(body))return;
    var lines=new string[document.LineCount];var starts=new int[lines.Length];int count=0;
    foreach(DocumentLine line in document.Lines){starts[count]=line.Offset;lines[count++]=body.Substring(line.Offset,line.Length);}
    for(int i=MarkdownLivePreview.FrontMatterEnd(lines)-1;i>=0;i--)lines[i]="";
    foreach(var tag in MarkdownLivePreview.ScanChapter(lines,new ReferenceTable()).Tags)
        if(!IsLinkAddress(lines[tag.Line],tag.Start))
            AddPastedImageLink(links,starts[tag.Line]+tag.Start,tag.Length,false,true,tag.Address,baseFolder,oldFolder);
}
static bool IsLinkAddress(string line,int start){
    int p=start;
    if(p>0&&(line[p-1]=='"'||line[p-1]=='\''))p--;
    while(p>0&&Char.IsWhiteSpace(line[p-1]))p--;
    if(p==0||line[p-1]!='=')return false;
    p--;while(p>0&&Char.IsWhiteSpace(line[p-1]))p--;
    return p>=4&&String.Compare(line,p-4,"href",0,4,StringComparison.OrdinalIgnoreCase)==0;
}
static void AddPastedImageLink(List<PastedImageLink> links,int offset,int length,bool angle,bool html,string address,string baseFolder,string oldFolder){
    string file=PictureFile(address,baseFolder);
    if(file==null)return;
    bool staged=IsTempPicture(file);
    if(staged||oldFolder!=null&&ImageInsideFolder(file,oldFolder))links.Add(new PastedImageLink(offset,length,angle,html,file,!staged));
}
static string PictureFile(string address,string baseFolder){
    try{
        bool absolute;Uri remote;
        string file=MarkdownCommands.ImageDestinationPath(address.Trim(),out absolute,out remote);
        if(String.IsNullOrEmpty(file)||!absolute&&String.IsNullOrEmpty(baseFolder))return null;
        return Path.GetFullPath(absolute?file:Path.Combine(baseFolder,file));
    }catch(Exception){return null;}
}
internal static HashSet<string> TempPicturesUsed(string body,string baseFolder=null){
    var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    if(String.IsNullOrEmpty(body)||!MayHavePictures(body))return files;
    var links=new List<PastedImageLink>();
    PastedImageLinks(new TextDocument(body),body,links,baseFolder,null);
    foreach(var link in links)files.Add(link.File);
    return files;
}
static List<SourceEdit> ImageEditsInOrder(List<SourceEdit> edits){
    edits.Sort(ImageCompareEdits);
    var kept=new List<SourceEdit>();
    int end=-1;
    for(int i=0;i<edits.Count;i++){
        SourceEdit edit=edits[i];
        if(edit.Offset<end)continue;
        kept.Add(edit);
        end=edit.Offset+edit.Length;
    }
    return kept;
}
static int ImageCompareEdits(SourceEdit a,SourceEdit b){
    int order=a.Offset.CompareTo(b.Offset);
    if(order!=0)return order;
    return b.Length.CompareTo(a.Length);
}
sealed class PastedImageMoveState {
    internal DocumentTab Tab;
    internal SourceEditor Editor;
    internal string CreatedFolder;
    internal readonly List<string> StagedSources=new List<string>();
    internal readonly List<SourceEdit> Edits=new List<SourceEdit>();
    internal readonly List<PastedImageLink> Links=new List<PastedImageLink>();
    internal string Body,Folder;
    internal TextDocument Document;
    internal readonly List<string> Copied=new List<string>();
    internal readonly List<PastedImageUndo> Undo=new List<PastedImageUndo>();
    internal List<DocumentHistory.Edit> Parts;
    internal int BeforeCaret,AfterCaret,BeforeStart,BeforeLength,AfterStart,AfterLength;
}
sealed class PastedImageUndo {
    internal int Offset;
    internal string Expected,Original;
    internal PastedImageUndo(int offset,string expected,string original){Offset=offset;Expected=expected;Original=original;}
}
[System.Runtime.InteropServices.DllImport("kernel32.dll",EntryPoint="CreateDirectoryW",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
static extern bool CreatePastedImageDirectory(string path,IntPtr securityAttributes);
static void EnsurePastedImageDestination(string folder,PastedImageMoveState move){
    if(CreatePastedImageDirectory(folder,IntPtr.Zero)){move.CreatedFolder=folder;return;}
    int error=System.Runtime.InteropServices.Marshal.GetLastWin32Error();
    if(error==183&&Directory.Exists(folder))return;
    var failure=new System.ComponentModel.Win32Exception(error);
    throw new IOException(failure.Message,failure);
}
WeakReference noImageMoveSource;
string noImageMoveBase,noImageMoveOld,noImageMoveStage;
PastedImageMoveState PlanPastedImagesForSave(DiskFile.Target destinationTarget,string sourcePath,SaveCapture capture){
    heldImageRewrite=null;
    if(capture.Document==null)return null;
    if(capture.Plain||String.Equals(Path.GetExtension(destinationTarget.Name),".txt",StringComparison.OrdinalIgnoreCase))return null;
    if(capture.Flat==null&&capture.Baseline==null)return null;
    string target=destinationTarget.AssetBase;
    string folder=PastedImageFolder(target);
    if(String.IsNullOrEmpty(folder))return null;
    string effectiveSource=sourcePath??"";
    string baseFolder=MarkdownLivePreview.DocumentBaseFolder(effectiveSource),oldFolder=null;
    if(baseFolder!=null&&!SamePicturePath(effectiveSource,target)){
        oldFolder=PastedImageFolder(effectiveSource);
        if(String.IsNullOrEmpty(oldFolder)||String.Equals(oldFolder.TrimEnd('\\'),folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))oldFolder=null;
    }
    string stage=PastedImageTempFolder();
    object key=capture.Baseline!=null&&capture.Baseline.CleanVersion!=null?(object)capture.Version:capture.Flat;
    if(key!=null&&noImageMoveSource!=null&&Object.ReferenceEquals(noImageMoveSource.Target,key)&&
        baseFolder==noImageMoveBase&&oldFolder==noImageMoveOld&&stage==noImageMoveStage)return null;
    bool requirePath=baseFolder==null||!ImageDirectlyInFolder(effectiveSource,stage)&&!ImageInsideFolder(baseFolder,stage);
    ITextSource snapshot=capture.Flat==null?capture.Baseline.Snapshot:new StringTextSource(capture.Flat);
    if(!MayHavePictures(snapshot,requirePath)){
        RememberNoImageMove(key,baseFolder,oldFolder,stage);
        return null;
    }
    FlushDocumentChanges();
    bool current=SaveCaptureCurrent(capture);
    var move=new PastedImageMoveState {Tab=capture.Tab,Editor=capture.Editor,Document=capture.Document,Folder=folder,Body=current?capture.Document.Text:capture.Text};
    PastedImageLinks(current?capture.Document:new TextDocument(capture.Text),move.Body,move.Links,baseFolder,oldFolder);
    if(move.Links.Count!=0)return move;
    if(!current||!sourceMirrorOutdated)RememberNoImageMove(key,baseFolder,oldFolder,stage);
    return null;
}
void RememberNoImageMove(object key,string folder,string old,string stage){
    noImageMoveSource=new WeakReference(key);
    noImageMoveBase=folder;noImageMoveOld=old;noImageMoveStage=stage;
}
static string StagePastedImageCopy(string original,PastedImageMoveState move){
    string name=Path.GetFileName(original),stem=Path.GetFileNameWithoutExtension(name),extension=Path.GetExtension(name);
    using(var input=File.OpenRead(original)){
        for(int number=1;number<=999;number++){
            string candidate=Path.Combine(move.Folder,number==1?name:stem+"-"+number.ToString(CultureInfo.InvariantCulture)+extension);
            if(File.Exists(candidate)){if(SameImageContent(original,candidate))return candidate;continue;}
            FileStream output;
            try{output=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
            catch(IOException){if(File.Exists(candidate))continue;throw;}
            using(output){move.Copied.Add(candidate);input.CopyTo(output);}
            return candidate;
        }
    }
    throw new IOException(move.Folder);
}
static void StagePastedImagesForSave(SaveTargetReservation reservation,PastedImageMoveState move,string errorMessage){
    var target=reservation.Target;
    var references=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    target.VerifyCurrent();
    try{
        for(int pass=0;pass<2;pass++)foreach(var link in move.Links){
            if(link.Copy!=(pass==0)||references.ContainsKey(link.File))continue;
            string reference=null;
            if(File.Exists(link.File)){
                EnsurePastedImageDestination(move.Folder,move);
                reference=MarkdownCommands.ImageReference(target.AssetBase,StagePastedImageCopy(link.File,move));
                if(!link.Copy)move.StagedSources.Add(link.File);
            }
            references.Add(link.File,reference);
        }
    }catch(IOException error){throw new IOException(errorMessage+" ("+move.Folder+"): "+error.Message,error);}
    catch(UnauthorizedAccessException error){throw new IOException(errorMessage+" ("+move.Folder+"): "+error.Message,error);}
    foreach(var link in move.Links){
        string reference=references[link.File];
        if(reference==null)continue;
        if(link.Angle)reference="<"+reference+">";
        else if(link.Html)reference=EscapeImageHtml(reference);
        if(!String.Equals(move.Body.Substring(link.Offset,link.Length),reference,StringComparison.Ordinal))
            move.Edits.Add(new SourceEdit(link.Offset,link.Length,reference));
    }
    target.VerifyCurrent();
}
static int MapImageEditPosition(IList<SourceEdit> edits,int position){
    int inside=-1;
    for(int i=0;i<edits.Count;i++)if(edits[i].Offset<position&&position<edits[i].Offset+edits[i].Length){inside=i;break;}
    int limit=inside<0?position:edits[inside].Offset;
    int delta=0;
    for(int i=0;i<edits.Count;i++)if(i!=inside&&edits[i].Offset+edits[i].Length<=limit&&edits[i].Offset<limit)delta+=(edits[i].Text==null?0:edits[i].Text.Length)-edits[i].Length;
    return limit+delta;
}
void ApplyPastedImagesForSave(PastedImageMoveState move){
    foreach(string file in move.StagedSources)RecordStagedImageForUndo(move.Tab,file);
    if(move.Edits.Count>0){
        string body=move.Body;
        var result=new CommandResult();
        var kept=ImageEditsInOrder(move.Edits);
        int moved=0;
        for(int i=0;i<kept.Count;i++){
            SourceEdit edit=kept[i];
            move.Undo.Add(new PastedImageUndo(edit.Offset+moved,edit.Text,body.Substring(edit.Offset,edit.Length)));
            moved+=edit.Text.Length-edit.Length;
            result.Add(edit.Offset,edit.Length,edit.Text);
        }
        result.SortEdits();
        int caret=Math.Max(0,Math.Min(source.CaretIndex,body.Length));
        var document=source.Document;
        move.BeforeCaret=source.CaretIndex;
        move.BeforeStart=source.SelectionStart;
        move.BeforeLength=source.SelectionLength;
        heldImageRewrite=new SaveConversionSnapshot {Document=move.Tab,Before=body,Newline=documentNewline,Path=path,
            BeforeMode=PlainText,Dirty=TabHasUnsavedChanges(move.Tab),Caret=move.BeforeCaret};
        var parts=new List<DocumentHistory.Edit>();
        foreach(var edit in result.Edits){
            string inserted=edit.Text??"";
            string removed=document.GetText(edit.Offset,edit.Length);
            if(removed!=inserted)parts.Add(new DocumentHistory.Edit {At=edit.Offset,Removed=removed,Inserted=inserted});
        }
        var snapshot=document.CreateSnapshot();
        bool wasLoading=loading,changed=false;
        try{
            loading=true;
            if(parts.Count>0){
                changed=true;
                source.RunBulkUpdate(delegate{
                    foreach(var part in parts)document.Replace(part.At,part.Removed.Length,part.Inserted);
                });
            }
            int afterStart=Math.Max(0,Math.Min(MapImageEditPosition(result.Edits,caret),document.TextLength));
            source.Select(afterStart,0);
            move.AfterStart=source.SelectionStart;
            move.AfterLength=source.SelectionLength;
            move.AfterCaret=source.CaretIndex;
            move.Parts=parts;
            if(parts.Count>0){sourceSnapshotDirty=true;sourceOutlineDirty=true;}
        }catch(Exception){
            loading=true;
            try{if(changed)document.Text=snapshot.Text;source.Select(move.BeforeStart,move.BeforeLength);source.CaretIndex=move.BeforeCaret;}catch(Exception){}
            throw;
        }finally{loading=wasLoading;}
        UpdateTitle();RefreshOutline();UpdateTools();
    }
}
internal static string NormalizedFolder(string filePath){
    if(String.IsNullOrEmpty(filePath))return null;
    try{
        string dir=MarkdownLivePreview.DocumentBaseFolder(filePath);
        return String.IsNullOrEmpty(dir)?null:dir.TrimEnd('\\');
    }catch(Exception){return null;}
}
internal static string EscapeImageHtml(string value){return value.Replace("&","&amp;").Replace("'","&#39;");}
string DocumentBaseFolder(){return NormalizedFolder(DocumentAssetBasePath());}
static bool FolderChangedTo(string baseFolder,string target){
    if(String.IsNullOrEmpty(baseFolder))return false;
    string targetFolder=NormalizedFolder(target);
    return String.IsNullOrEmpty(targetFolder)||!String.Equals(baseFolder,targetFolder,StringComparison.OrdinalIgnoreCase);
}
void CommitPastedImageHistory(PastedImageMoveState move){
    if(move==null||move.Parts==null||move.Parts.Count==0)return;
    if(!Object.ReferenceEquals(move.Tab,activeDocument)||!Object.ReferenceEquals(move.Editor,source))return;
    History.RecordChanges(move.Parts,move.BeforeCaret,move.AfterCaret,move.BeforeStart,move.BeforeLength,move.AfterStart,move.AfterLength,document:move.Editor.Document);
    History.SealTypingRun();
    History.MarkSaved();
    UpdateTitle();
    UpdateTools();
}
readonly Dictionary<DocumentTab,HashSet<string>> stagedUndoImages=new Dictionary<DocumentTab,HashSet<string>>();
void RecordStagedImageForUndo(DocumentTab tab,string file){
    if(tab==null||String.IsNullOrEmpty(file))return;
    string full;
    try{full=Path.GetFullPath(file);}catch(Exception){return;}
    HashSet<string> files;
    if(!stagedUndoImages.TryGetValue(tab,out files)){files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);stagedUndoImages.Add(tab,files);}
    files.Add(full);
}
void AddUndoStagedImageTexts(List<string> into){
    if(stagedUndoImages.Count==0)return;
    var alive=new HashSet<DocumentTab>(documents);
    List<DocumentTab> dead=null;
    foreach(var pair in stagedUndoImages){
        DocumentTab tab=pair.Key;
        if(!alive.Contains(tab)){if(dead==null)dead=new List<DocumentTab>();dead.Add(tab);continue;}
        DocumentHistory history=Object.ReferenceEquals(tab,activeDocument)?History:tab.History;
        if(history==null||(!history.CanUndo&&!history.CanRedo))continue;
        foreach(string file in pair.Value){
            if(String.IsNullOrEmpty(file))continue;
            into.Add(file);
            string escaped=MarkdownCommands.ImageReference("",file);
            if(!String.Equals(escaped,file,StringComparison.Ordinal))into.Add(escaped);
        }
    }
    if(dead!=null)foreach(var tab in dead)stagedUndoImages.Remove(tab);
}
static bool SamePicturePath(string left,string right){
    try{return String.Equals(Path.GetFullPath(left),Path.GetFullPath(right),StringComparison.OrdinalIgnoreCase);}
    catch(Exception){return String.Equals(left,right,StringComparison.OrdinalIgnoreCase);}
}
static void DiscardPastedImageCopies(PastedImageMoveState move){
    for(int i=move.Copied.Count-1;i>=0;i--){
        try{if(File.Exists(move.Copied[i]))File.Delete(move.Copied[i]);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    if(move.CreatedFolder!=null){
        string folder=move.CreatedFolder;move.CreatedFolder=null;
        try{if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)==0)Directory.Delete(folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
void RestorePastedImageLinksAfterFailedSave(PastedImageMoveState move){
    if(move.Parts==null||move.Undo.Count==0)return;
    if(!Object.ReferenceEquals(move.Tab,activeDocument)||!Object.ReferenceEquals(move.Editor,source)||!Object.ReferenceEquals(move.Document,source.Document))return;
    var document=move.Document;
    string body=document.Text;
    var result=new CommandResult();
    var undo=new List<PastedImageUndo>();
    for(int i=0;i<move.Undo.Count;i++){
        PastedImageUndo edit=move.Undo[i];
        if(edit.Offset<0||edit.Offset+edit.Expected.Length>body.Length)continue;
        if(!String.Equals(body.Substring(edit.Offset,edit.Expected.Length),edit.Expected,StringComparison.Ordinal))continue;
        result.Add(edit.Offset,edit.Expected.Length,edit.Original);
        undo.Add(edit);
    }
    if(undo.Count==0)return;
    result.SortEdits();
    int caret=Math.Max(0,Math.Min(source.CaretIndex,body.Length));
    int targetStart=undo.Count==move.Undo.Count?move.BeforeStart:Math.Max(0,MapImageEditPosition(result.Edits,caret));
    int targetLength=undo.Count==move.Undo.Count?move.BeforeLength:0;
    var snapshot=document.CreateSnapshot();
    bool wasLoading=loading,changed=false;
    try{
        loading=true;
        changed=true;
        source.RunBulkUpdate(delegate{
            foreach(var edit in result.Edits)document.Replace(edit.Offset,edit.Length,edit.Text??"");
        });
        int clampedStart=Math.Max(0,Math.Min(targetStart,document.TextLength));
        int clampedLength=Math.Max(0,Math.Min(targetLength,document.TextLength-clampedStart));
        source.Select(clampedStart,clampedLength);
        if(undo.Count==move.Undo.Count)source.CaretIndex=Math.Max(0,Math.Min(move.BeforeCaret,document.TextLength));
        sourceSnapshotDirty=true;
        SyncCleanFromSource();
        sourceOutlineDirty=true;
    }catch(Exception){
        loading=true;
        try{if(changed)document.Text=snapshot.Text;}catch(Exception){}
        throw;
    }finally{loading=wasLoading;}
    UpdateTitle();RefreshOutline();UpdateTools();
}
bool PasteClipboard(bool plain){
    if(!editing)return true;
    IDataObject data;
    if(!ClipboardRetry.TryGetDataObject(out data))return ShowClipboardBusy();
    try{
        if(!plain&&PasteClipboardImage(data))return true;
        return PasteData(data,plain);
    }
    catch(System.Runtime.InteropServices.ExternalException){return false;}
    catch(IOException){return false;}
    catch(UnauthorizedAccessException){return false;}
    catch(ArgumentException){return false;}
}
bool ShowClipboardBusy(){
    ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 붙여넣으세요."));
    return false;
}
// Capture OLE clipboard data before deferring insertion for IME composition, since another copy can replace it while we wait.
const string PasteSpreadsheetFormat="MDNote.SpreadsheetRange";
sealed class PasteSnapshot {
    internal string Value,Markdown,ChapterSource,Html,Rtf;
    internal MarkdownClipboard.PayloadKind MarkdownKind;
    internal bool HasHtml,HasRtf,Spreadsheet,Rectangle,WholeLine,DroppedBelow;
    internal IDataObject PendingRtf;
    internal void CaptureRtf(){
        var data=PendingRtf;PendingRtf=null;
        if(data==null)return;
        string rtf=null;
        if(ClipboardRetry.Try(delegate{if(data.GetDataPresent(DataFormats.Rtf))rtf=data.GetData(DataFormats.Rtf) as string;})&&
            !String.IsNullOrEmpty(rtf)&&rtf.Length<8*1024*1024){Rtf=rtf;HasRtf=true;}
    }
}
sealed class PasteFormats:IDataObject {
    readonly IDataObject data;
    readonly PasteSnapshot snapshot;
    internal PasteFormats(IDataObject data,PasteSnapshot snapshot){this.data=data;this.snapshot=snapshot;}
    IDataObject Read(string format){
        if(snapshot.PendingRtf!=null&&(format==null||format==DataFormats.Rtf)){
            snapshot.CaptureRtf();
            if(snapshot.HasRtf)data.SetData(DataFormats.Rtf,snapshot.Rtf);
        }
        return data;
    }
    public object GetData(string format){return Read(format).GetData(format);}
    public object GetData(string format,bool convert){return Read(format).GetData(format,convert);}
    public object GetData(Type format){return Read(null).GetData(format);}
    public bool GetDataPresent(string format){return Read(format).GetDataPresent(format);}
    public bool GetDataPresent(string format,bool convert){return Read(format).GetDataPresent(format,convert);}
    public bool GetDataPresent(Type format){return Read(null).GetDataPresent(format);}
    public string[] GetFormats(){return Read(null).GetFormats();}
    public string[] GetFormats(bool convert){return Read(null).GetFormats(convert);}
    public void SetData(object value){Read(null).SetData(value);}
    public void SetData(Type format,object value){Read(null).SetData(format,value);}
    public void SetData(string format,object value){Read(format).SetData(format,value);}
    public void SetData(string format,object value,bool convert){Read(format).SetData(format,value,convert);}
}
PasteSnapshot CapturePaste(IDataObject data,bool plain,bool immediatePaste=false){
    var snapshot=new PasteSnapshot();
    string value=null;
    if(!ClipboardRetry.Try(delegate{value=data.GetDataPresent(DataFormats.UnicodeText)?data.GetData(DataFormats.UnicodeText) as string:null;}))return null;
    snapshot.Value=value;
    bool rectangle=false;
    if(ClipboardRetry.Try(delegate{rectangle=data.GetDataPresent(ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType);}))snapshot.Rectangle=rectangle;
    bool wholeLine=false;
    if(ClipboardRetry.Try(delegate{wholeLine=data.GetDataPresent("MSDEVLineSelect");}))snapshot.WholeLine=wholeLine;
    string markdown=null;
    if(ClipboardRetry.Try(delegate{markdown=MarkdownClipboard.Read(data);}))snapshot.Markdown=MarkdownClipboard.CanonicalNewlines(markdown);
    if(snapshot.Markdown!=null){
        MarkdownClipboard.PayloadKind kind=MarkdownClipboard.PayloadKind.BlockMarkdown;
        if(ClipboardRetry.Try(delegate{kind=MarkdownClipboard.ReadKind(data);}))snapshot.MarkdownKind=kind;
        string chapterSource=null;
        if(ClipboardRetry.Try(delegate{chapterSource=data.GetDataPresent(ChapterPayload.Format,false)?data.GetData(ChapterPayload.Format,false) as string:null;}))snapshot.ChapterSource=chapterSource;
    }
    if(!plain&&String.IsNullOrEmpty(snapshot.Markdown)&&!(immediatePaste&&PlainText)){
        snapshot.Spreadsheet=PasteSpreadsheetRange(data);
        bool hasHtml=false;string html=null;
        if(ClipboardRetry.Try(delegate{hasHtml=data.GetDataPresent(DataFormats.Html);if(hasHtml)html=data.GetData(DataFormats.Html) as string;})&&hasHtml){
            if(!String.IsNullOrEmpty(html)&&html.Length<8*1024*1024){
                snapshot.Html=html;snapshot.HasHtml=true;
            }
        }
        snapshot.PendingRtf=data;
        if(!immediatePaste)snapshot.CaptureRtf();
    }
    return snapshot;
}
static IDataObject CapturedPasteData(PasteSnapshot snapshot,bool plain){
    var data=new DataObject();
    if(snapshot.Value!=null)data.SetData(DataFormats.UnicodeText,snapshot.Value);
    if(snapshot.Markdown!=null)MarkdownClipboard.Set(data,snapshot.Markdown,snapshot.MarkdownKind);
    if(snapshot.ChapterSource!=null)data.SetData(ChapterPayload.Format,snapshot.ChapterSource,false);
    if(snapshot.WholeLine){var marker=new MemoryStream(1);marker.WriteByte(1);data.SetData("MSDEVLineSelect",marker,false);}
    if(!plain&&snapshot.Spreadsheet)data.SetData(PasteSpreadsheetFormat,true);
    if(!plain&&snapshot.HasHtml)data.SetData(DataFormats.Html,snapshot.Html);
    if(!plain&&snapshot.HasRtf)data.SetData(DataFormats.Rtf,snapshot.Rtf);
    if(!plain&&snapshot.PendingRtf!=null)return new PasteFormats(data,snapshot);
    return data;
}
static bool PasteSpreadsheetRange(IDataObject data){
    bool spreadsheet=false;
    bool read=ClipboardRetry.Try(delegate{spreadsheet=data.GetDataPresent("Csv")||data.GetDataPresent("Biff8")||data.GetDataPresent("Biff12")||data.GetDataPresent("Biff5")
        ||data.GetDataPresent("XML Spreadsheet")||data.GetDataPresent("DataInterchangeFormat");});
    return read&&spreadsheet;
}
struct PasteSlice:IEquatable<PasteSlice> {
    internal readonly string Source;
    internal readonly int Start,Length;
    internal PasteSlice(string source,int start,int length){Source=source;Start=start;Length=length;}
    public bool Equals(PasteSlice other){return Length==other.Length&&String.CompareOrdinal(Source,Start,other.Source,other.Start,Length)==0;}
    public override bool Equals(object obj){return obj is PasteSlice&&Equals((PasteSlice)obj);}
    public override int GetHashCode(){
        unchecked{
            int hash=Length;
            for(int i=Start,end=Start+Length;i<end;i++)hash=(hash*16777619)^Source[i];
            return hash;
        }
    }
    public override string ToString(){return Source.Substring(Start,Length);}
}
static bool ReadSheetField(string value,ref int pos,out PasteSlice field,out bool doubled,out char separator){
    int start=pos,end;
    doubled=false;field=new PasteSlice();separator='\0';
    if(pos<value.Length&&value[pos]=='"'){
        start=++pos;
        while(true){
            end=value.IndexOf('"',pos);
            if(end<0)return false;
            pos=end+1;
            if(pos==value.Length||value[pos]!='"')break;
            doubled=true;pos++;
        }
        if(pos<value.Length&&value[pos]!='\t'&&value[pos]!='\r'&&value[pos]!='\n')return false;
    }else{
        while(pos<value.Length&&value[pos]!='\t'&&value[pos]!='\r'&&value[pos]!='\n')pos++;
        end=pos;
    }
    field=new PasteSlice(value,start,end-start);
    if(pos<value.Length){
        separator=value[pos++];
        if(separator=='\r'&&pos<value.Length&&value[pos]=='\n')pos++;
    }
    return true;
}
const string PasteTableLiteralSet="\\*_[]<~&:`=$";
static readonly char[] PasteTableLiteralChars=PasteTableLiteralSet.ToCharArray();
static readonly char[] PasteSheetChars=(PasteTableLiteralSet+"|\r\n").ToCharArray();
static readonly char[] PasteCellSyntax={'|','\r','\n'};
static string SerializePasteCell(string text){
    if(String.IsNullOrEmpty(text))return "";
    return text[text.Length-1]=='\\'||text.IndexOfAny(PasteCellSyntax)>=0?MarkdownTableCommands.SerializeTableCell(text):text;
}
static void EndPasteRow(StringBuilder result,int columns,bool header){
    result.Append(" |");
    if(!header)return;
    result.Append("\n| ");
    for(int i=0;i<columns;i++)result.Append(i==0?"---":" | ---");
    result.Append(" |");
}
static string PasteTextTable(string value){
    if(String.IsNullOrEmpty(value))return null;
    int columns=0,pos=0,rows=0,count=0,characters=0;
    bool blank=false,doubled;char separator;PasteSlice field;
    do{
        if(!ReadSheetField(value,ref pos,out field,out doubled,out separator))return null;
        characters+=field.Length;count++;
        if(separator=='\t'){if(count>=64)return null;continue;}
        if(count==1&&field.Length==0)blank=true;
        else{
            if(columns==0)columns=count;
            if(blank||columns<2||count!=columns||rows>=1000)return null;
            rows++;
        }
        count=0;
    }while(separator!='\0');
    if(rows<2)return null;
    var result=new StringBuilder(characters+rows*(columns*3+2)+columns*6+1);
    Dictionary<PasteSlice,string> literals=null,quotedLiterals=null;
    pos=0;
    for(int row=0;row<rows;row++){
        if(row>0)result.Append('\n');
        for(int col=0;col<columns;col++){
            if(!ReadSheetField(value,ref pos,out field,out doubled,out separator))return null;
            result.Append(col==0?"| ":" | ");
            if(field.Length==0)continue;
            if(!doubled&&value.IndexOfAny(PasteSheetChars,field.Start,field.Length)<0){
                result.Append(value,field.Start,field.Length);continue;
            }
            var cache=doubled?quotedLiterals:literals;
            if(cache==null){
                cache=new Dictionary<PasteSlice,string>();
                if(doubled)quotedLiterals=cache;else literals=cache;
            }
            string text;
            if(!cache.TryGetValue(field,out text)){
                text=field.ToString();
                if(doubled)text=text.Replace("\"\"","\"");
                if(text.IndexOfAny(PasteTableLiteralChars)>=0)text=PasteTableCellLiteral(text);
                text=SerializePasteCell(text);cache.Add(field,text);
            }
            result.Append(text);
        }
        EndPasteRow(result,columns,row==0);
    }
    return result.ToString();
}
static string PasteTableCellLiteral(string value){
    string prose=InlinePasteProse(value,true);
    if(prose!=null)return prose;
    if(value.IndexOfAny(PasteNewlines)<0){
        string escaped=FullSoftLiteral(value,false,true,true,true);
        if(Object.ReferenceEquals(value,escaped))return value;
        return MinimalLiteral(value,text=>escaped,true);
    }
    return MinimalLiteral(value,text=>FullSoftLiteral(text,false,true,true,true),true);
}
bool PasteData(IDataObject data,bool plain){
    if(data==null||!editing||documentOperationBusy)return true;
    PasteSnapshot snapshot=CapturePaste(data,plain,!EditorOwnsComposition()&&(source==null||!source.HasQueuedCompositionActions));
    if(snapshot==null)return ShowClipboardBusy();
    PasteCaptured(snapshot,plain);
    return true;
}
void PasteCaptured(PasteSnapshot snapshot,bool plain){
    if(snapshot==null||!editing||documentOperationBusy)return;
    if(snapshot.PendingRtf!=null&&(EditorOwnsComposition()||source!=null&&source.HasQueuedCompositionActions))snapshot.CaptureRtf();
    RunAfterEditorComposition("paste",delegate{
        if(fileOpenClosed||DocumentActionBlocked||!editing||EditorOwnsComposition())return;
        PasteCapturedNow(snapshot,plain);
    });
}
internal const bool PasteBoldSuppressed=false, PasteStrikeSuppressed=false, PasteHighlightSuppressed=false;
#if PROBES
[ThreadStatic] static bool probePasteItalic;
internal static bool PasteItalicSuppressed {get{bool value=probePasteItalic;probePasteItalic=false;return value;}}
void ArmPasteEmphasis(SourceEditor editor){
    probePasteItalic=editor!=null&&editor.Document!=null&&editor.SelectionLength==0&&
        PlanInlinePastePayload(editor.Document,editor.SelectionStart,0,"*x*",false)=="x";
}
#else
internal const bool PasteItalicSuppressed=false;
#endif
void PasteCapturedNow(PasteSnapshot snapshot,bool plain){
    if(!editing||documentOperationBusy)return;
    string value=plain?PlainPasteVisible(snapshot.Markdown,snapshot.MarkdownKind,snapshot.Value):snapshot.Value;
    if(plain&&String.IsNullOrEmpty(value))return;
    if(PasteIntoRectangle(snapshot,plain,value))return;
    if(LivePasteCore(CapturedPasteData(snapshot,plain),plain,value,false,snapshot.DroppedBelow))return;
    if(value!=null){
        string text=NormalizeLineEndings(value,documentNewline);int at=source.SelectionStart;
        if(RectangleSelectionHelper.JoinsNewline(source.Document,at,source.SelectionLength,text)){ShowPasteStructureRefusal();return;}
        source.SelectedText=text;source.Select(at+text.Length,0);
    }
}
static bool BarePasteText(string value){
    for(int at=0;at<value.Length;){
        int next,end=ModeLines.End(value,at,out next);
        if(!MarkdownPlainText.BareLine(value,at,end))return false;
        at=next;
    }
    return true;
}
internal static string PlainPasteLiteralAt(TextDocument document,int offset,string value,bool rectangle=false){
    if(String.IsNullOrEmpty(value))return value;
    var line=document.GetLineByOffset(offset);
    if(BarePasteText(value))return value;
    var body=AnalyzePasteBody(document,line,document.GetText(line.Offset,line.Length),Math.Min(offset-line.Offset,line.Length));
    return PlainPasteLiteralAt(body,value,rectangle);
}
static readonly char[] PasteNewlines={'\r','\n'};
static readonly char[] PasteContextChars={'\r','\n','\\','<','|','&',':','^','!','$',MarkdownPlainText.EscapeLead};
static string InlinePasteProse(string value,bool table){
    if(value.Length==0||value.Length>MarkdownLivePreview.ParseLimit||!Char.IsLetter(value[0])||
        value.IndexOfAny(PasteContextChars)>=0||value.Contains("``")||value.Contains("==="))return null;
    if(MarkdownWriter.HasLeadingEmphasis(value))return FullSoftLiteral(value,false,true,true,table);
    if(!Object.ReferenceEquals(value,MarkdownPlainText.ProtectEscapes(value)))return null;
    var tokens=MarkdownLivePreview.InlineTokens(value);
    if(tokens.Count==0)return value;
    foreach(var token in tokens){
        switch(token.Kind){
            case MarkdownLivePreview.InlineTokenKind.Emphasis:
            case MarkdownLivePreview.InlineTokenKind.Strong:
            case MarkdownLivePreview.InlineTokenKind.Strike:
            case MarkdownLivePreview.InlineTokenKind.Highlight:
            case MarkdownLivePreview.InlineTokenKind.Code:
            case MarkdownLivePreview.InlineTokenKind.Link:break;
            default:return null;
        }
    }
    return FullSoftLiteral(value,false,true,true,table);
}
static string PlainPasteLiteralAt(PasteBody body,string value,bool rectangle=false){
    if(body.Block.InTable)return value.IndexOfAny(PasteTableLiteralChars)<0?value:PasteTableCellLiteral(value);
    if(body.AtStart)return SoftLiteral(value);
    int newline=rectangle?-1:value.IndexOfAny(PasteNewlines);
    if(newline<0)return SoftLiteral(value,false);
    string head=value.Substring(0,newline),tail=value.Substring(newline);
    string first=SoftLiteral(head,false),rest=SoftLiteral(tail);
    return first==head&&rest==tail?value:first+rest;
}
bool PasteIntoRectangle(PasteSnapshot snapshot,bool plain,string resolvedValue){
    if(snapshot==null||source==null||source.Document==null)return false;
    bool box=MultiRowRectangle();
    if(!box&&(!snapshot.Rectangle||!source.TextArea.Selection.IsEmpty))return false;
    if(source.IsReadOnly)return true;
    bool live=LiveFormat;
    bool refused=box&&source.RefusesRectangleEdit();
    if(!refused){
        string value=resolvedValue;
        bool literalRows=plain&&live&&value!=null;
        if(String.IsNullOrEmpty(value))return true;
        value=NormalizeLineEndings(value,documentNewline);
        if(!snapshot.Rectangle&&value.Length>documentNewline.Length&&value.EndsWith(documentNewline,StringComparison.Ordinal))value=value.Substring(0,value.Length-documentNewline.Length);
        string[] rows=RectangleSelectionHelper.SplitRows(value);
        if(!box)refused=!TryPasteRowsAtOffset(rows,source.SelectionStart,true,literalRows,snapshot.DroppedBelow);
        else refused=!PasteRowsIntoRectangle(rows,literalRows);
    }
    if(live)source.Focus();
    if(refused)ShowRectangleRefusalNotice();
    return true;
}
internal void ShowRectangleRefusalNotice(){ShowStatusNotice(T("이 항목은 구조에 걸려 바꿀 수 없습니다"));}
/* AvalonEdit's bounded rectangular split can leave extra newlines in the last destination row. */
bool PasteRowsIntoRectangle(string[] rows,bool literalRows=false){
    var area=source.TextArea;var document=area.Document;
    var rectangle=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
    if(rectangle==null)return false;
    var places=RectangleSelectionHelper.StateOf(area,rectangle).Rows;
    var edits=new List<SourceEdit>();
    int caret=places[0].Left.Offset;
    var guard=RectangleInsertGuard();
    for(int i=0;i<places.Count;i++){
        int at=places[i].Left.Offset,length=places[i].Length;
        string text=rows.Length==1?rows[0]:i<rows.Length?rows[i]:"";
        int pad=length==0&&text.Length>0?places[i].Left.Pad:0;
        if(pad>0&&!RectangleSelectionHelper.GuardInsert(guard,document.GetLineByOffset(at),ref at,ref pad))return false;
        if(literalRows&&text.Length>0){
            text=PlainPasteRectangleRow(document,document.GetLineByOffset(at),at,text,length,pad);
            if(text==null)return false;
        }else if(pad>0)text=new string(' ',pad)+text;
        if(length==0){
            if(text.Length==0||!area.ReadOnlySectionProvider.CanInsert(at))continue;
            edits.Add(new SourceEdit(at,0,text));
        }else{
            var deletable=new List<ISegment>(area.ReadOnlySectionProvider.GetDeletableSegments(new SelectionSegment(at,at+length)));
            if(deletable.Count==0)continue;
            for(int k=0;k<deletable.Count;k++)edits.Add(new SourceEdit(deletable[k].Offset,deletable[k].Length,k==deletable.Count-1?text:""));
        }
        if(i==0)caret=at+text.Length;
    }
    return RectangleSelectionHelper.ApplyEdits(source,edits,delegate{source.Select(caret,0);});
}
bool TryPasteRowsAtCaret(string[] rows){return TryPasteRowsAtOffset(rows,source.SelectionStart,true);}
bool BelowDrawnBlock(int at,bool droppedBelow=false){
    return LivePreviewAttached&&livePreview!=null&&(droppedBelow&&at==source.Document.TextLength||livePreview.BelowDrawnBlock(at));
}
static bool InsideInlineMath(TextDocument document,DocumentLine line,int from,int to,bool table){
    return line.Length<=MarkdownLivePreview.ParseLimit&&MarkdownLivePreview.IsInsideInlineMath(document.GetText(line),from-line.Offset,to-line.Offset,table);
}
static string PlainPasteRectangleRow(TextDocument document,DocumentLine line,int at,string value,int length=0,int pad=0){
    string padding=pad>0?new string(' ',pad):"";
    if(line==null)return padding+SoftLiteral(value);
    int end=Math.Min(line.EndOffset,at+Math.Max(0,length));
    var block=ClassifyPasteTarget(document,line);
    if(at==line.Offset&&end==at&&block.OpensVerbatim)return null;
    bool code,endCode;
    MarkdownLivePreview.ClassifyCodeEndpoints(document,at,end>at?end-1:at,out code,out endCode);
    if(code||endCode){
        if(!code||!endCode)return null;
        if(end>at&&document.GetText(at,end-at).IndexOf('`')>=0){
            bool lineCode,ignored;
            MarkdownLivePreview.ClassifyCodeEndpoints(document,line.Offset,line.Offset,out lineCode,out ignored);
            if(!lineCode)return null;
        }
        return padding+value;
    }
    bool table=block.InTable,literal=ClassifyPasteTarget(document,at,end-at,out code,out endCode);
    if(literal?code&&!InsideInlineMath(document,line,at,end,table):end>at&&!block.IsVerbatim&&InsideInlineMath(document,line,end,end,table))return null;
    if(table){
        string cellText;
        return MarkdownTableCommands.TryCellInsertText(document,at,end-at,literal?value:PlainPasteWithContext(document,at,end-at,value),MarkdownLivePreview.SplitCells(document.GetText(line.Offset,line.Length)),out cellText)?padding+cellText:null;
    }
    if(literal)return padding+value;
    string prefix=document.GetText(line.Offset,at-line.Offset),suffix=document.GetText(end,line.EndOffset-end);
    if(pad>0){
        int marker=LiteralBlockMarker(prefix+padding+value+suffix);
        if(marker>=0&&marker<prefix.Length){
            if(prefix[marker]=='#'&&LiteralBlockMarker(prefix+value+suffix)!=marker)return null;
            padding="&#32;"+padding.Substring(1);
        }
    }
    return padding+CheckedPlainPasteLiteral(value,PlainPasteLiteralAt(document,at,value,true),prefix+padding,suffix,table,false,document.GetText(at,end-at));
}
bool TryPasteRowsAtOffset(string[] rows,int at,bool fromCaret,bool literalRows=false,bool droppedBelow=false){
    if(source.IsReadOnly)return false;
    int caret;
    Func<DocumentLine,int,string,int,string> serialize=null;
    if(literalRows)serialize=delegate(DocumentLine line,int offset,string text,int pad){return PlainPasteRectangleRow(source.Document,line,offset,text,0,pad);};
    var edits=PlanRowsAt(rows,at,fromCaret,BelowDrawnBlock(at,droppedBelow),serialize,out caret);
    if(edits==null)return false;
    return edits.Count==0||RectangleSelectionHelper.ApplyEdits(source,edits,delegate{source.Select(caret,0);});
}
List<SourceEdit> PlanRowsAt(string[] rows,int at,bool fromCaret,bool below,Func<DocumentLine,int,string,int,string> serialize,out int caret){
    var document=source.Document;var line=document.GetLineByOffset(at);
    if(!below)
        return RectangleSelectionHelper.PlanCaretRows(source.TextArea,line,at-line.Offset,rows,documentNewline,RectangleInsertGuard(),out caret,fromCaret,serialize);
    caret=at;
    if(!source.TextArea.ReadOnlySectionProvider.CanInsert(at))return null;
    string newline=NewlineConverter.ForLine(document,line,documentNewline);
    var added=new StringBuilder();
    for(int i=0;i<rows.Length;i++){
        string text=serialize==null||rows[i].Length==0?rows[i]:serialize(null,-1,rows[i],0);
        if(text==null)return null;
        added.Append(newline).Append(text);
        if(i==0)caret=at+added.Length;
    }
    return new List<SourceEdit>{new SourceEdit(at,0,added.ToString())};
}
Func<DocumentLine,int,int> RectangleInsertGuard(){
    var session=source.RectangleEditSession;
    if(session!=null)return session.RectangleInsertOffset;
    if(PlainText)return null;
    var document=source.Document;
    return delegate(DocumentLine line,int at){return MarkdownLivePreview.Session.RectangleInsertOffsetInSource(document,line,at);};
}
#if PROBES
internal static bool RectangleOverTable(TextArea area){
    return MarkdownLivePreview.Session.RectangleRowsProtected(area,null);
}
#endif
static bool NeutralPasteColor(System.Windows.Media.Color color){return Math.Max(color.R,Math.Max(color.G,color.B))-Math.Min(color.R,Math.Min(color.G,color.B))<=39;}
static void PasteRuns(InlineCollection inlines,System.Collections.Generic.List<Run> result){foreach(Inline inline in inlines){if(inline is Run)result.Add((Run)inline);else if(inline is Span&&!(inline is Hyperlink))PasteRuns(((Span)inline).Inlines,result);}}
void NormalizePasteDocument(FlowDocument imported){var runs=new System.Collections.Generic.List<Run>();foreach(var paragraph in EnumerateParagraphs(imported.Blocks))PasteRuns(paragraph.Inlines,runs);var originalSizes=new System.Collections.Generic.Dictionary<Run,double>();var originalColors=new System.Collections.Generic.Dictionary<Run,System.Windows.Media.Brush>();foreach(var run in runs){originalSizes[run]=run.FontSize;originalColors[run]=run.Foreground;}var counts=new System.Collections.Generic.Dictionary<System.Windows.Media.Color,int>();var sizes=new System.Collections.Generic.Dictionary<double,int>();foreach(var run in runs){var brush=run.Foreground as System.Windows.Media.SolidColorBrush;if(brush!=null&&NeutralPasteColor(brush.Color)){if(!counts.ContainsKey(brush.Color))counts[brush.Color]=0;counts[brush.Color]+=run.Text.Length;}if(!sizes.ContainsKey(run.FontSize))sizes[run.FontSize]=0;sizes[run.FontSize]+=run.Text.Length;}System.Windows.Media.Color? baseColor=null;int most=0;foreach(var item in counts)if(item.Value>most){baseColor=item.Key;most=item.Value;}double baseline=fontSize;most=0;foreach(var item in sizes)if(item.Value>most){baseline=item.Key;most=item.Value;}foreach(var paragraph in EnumerateParagraphs(imported.Blocks)){paragraph.FontSize=paragraph.FontSize/baseline*fontSize;paragraph.Foreground=Foreground;paragraph.FontFamily=new System.Windows.Media.FontFamily(family);}foreach(var run in runs){var brush=originalColors[run] as System.Windows.Media.SolidColorBrush;if(brush!=null&&baseColor.HasValue&&brush.Color==baseColor.Value)run.Foreground=Foreground;else run.Foreground=originalColors[run];run.FontSize=originalSizes[run]/baseline*fontSize;run.FontFamily=new System.Windows.Media.FontFamily(family);}imported.FontSize=fontSize;imported.Foreground=Foreground;}

}

internal static class RectangleSelectionHelper {
    internal static bool HasMultipleRows(RectangleSelection rectangle){
        if(rectangle==null)return false;
        if(rectangle.StartPosition.Line!=rectangle.EndPosition.Line)return true;
        int rows=0;
        foreach(var segment in rectangle.Segments)if(++rows>1)return true;
        return false;
    }
    internal static void LinearizeSingleRow(TextArea area){
        var rectangle=area.Selection as RectangleSelection;
        if(rectangle==null||HasMultipleRows(rectangle))return;
        ISegment span=rectangle.SurroundingSegment;
        int start=span==null?area.Caret.Offset:span.Offset;
        int end=span==null?start:span.EndOffset;
        bool backward=area.Caret.Offset<=start;
        area.Selection=Selection.Create(area,backward?end:start,backward?start:end);
    }
    internal static bool CollapseEmptySpace(TextArea area){
        var box=area.Selection as RectangleSelection;
        if(box==null||box.Length>0||HasMultipleRows(box))return false;
        var state=StateOf(area,box);
        if(state.ZeroWidth)return false;
        var left=state.Rows[0].Left;
        PlaceBox(area,new BoxState(new List<BoxRow>{new BoxRow(left,left)},false));
        MarkdownLivePreview.Session.SafeBringCaretToView(area);
        return true;
    }
    internal static string BuildRectangleText(RectangleSelection rect,TextDocument document){
        var text=new StringBuilder();bool first=true;
        foreach(var slice in rect.Segments){
            if(!first)text.Append('\n');
            first=false;
            text.Append(document.GetText(slice.StartOffset,slice.Length));
        }
        return text.ToString();
    }
    internal static void WriteRectangleMarker(IDataObject data){
        if(data.GetDataPresent(RectangleSelection.RectangularSelectionDataType,false))return;
        var marker=new MemoryStream(1);marker.WriteByte(1);
        data.SetData(RectangleSelection.RectangularSelectionDataType,marker,false);
    }
    internal static void WriteRectangleDataObject(IDataObject data,string text,bool setMarker){
        string unicode=text.Replace("\n","\r\n");
        MarkdownClipboard.SetTextFormats(data,unicode);
        if(setMarker)WriteRectangleMarker(data);
    }
    internal static string[] SplitRows(string value){
        return value.Split(new string[]{"\r\n","\r","\n","\u2028","\u2029"},StringSplitOptions.None);
    }
    internal static int ContentVisualLength(VisualLine visual){
        int length=visual.VisualLength;
        var elements=visual.Elements;
        if(elements.Count>0){
            var fill=elements[elements.Count-1] as MarkdownLivePreview.FillElement;
            if(fill!=null)length=Math.Min(length,fill.VisualColumn);
        }
        return length;
    }
    internal struct BoxPlace {
        internal readonly int Offset,Pad;
        internal readonly bool AtEnd;
        internal BoxPlace(int offset,int pad,bool atEnd){Offset=offset;Pad=pad;AtEnd=atEnd;}
        internal bool Same(BoxPlace other){return Offset==other.Offset&&Pad==other.Pad&&AtEnd==other.AtEnd;}
    }
    internal struct BoxRow {
        internal readonly BoxPlace Start,End;
        internal BoxRow(BoxPlace start,BoxPlace end){Start=start;End=end;}
        internal BoxPlace Left{get{return ComparePlaces(End,Start)<0?End:Start;}}
        internal BoxPlace Right{get{return ComparePlaces(End,Start)<0?Start:End;}}
        internal int Length{get{return Math.Abs(End.Offset-Start.Offset);}}
        internal bool Empty{get{return ComparePlaces(Start,End)==0;}}
        internal bool Same(BoxRow other){return Start.Same(other.Start)&&End.Same(other.End);}
    }
    internal sealed class BoxState {
        internal readonly List<BoxRow> Rows;
        internal readonly bool Reverse;
        internal readonly double StartX,EndX,CellWidth,Height;
        internal BoxState(List<BoxRow> rows,bool reverse,double startX=Double.NaN,double endX=Double.NaN,double cellWidth=Double.NaN,double height=Double.NaN){
            Rows=rows;Reverse=reverse;StartX=startX;EndX=endX;CellWidth=cellWidth;Height=height;
        }
        internal BoxPlace StartCorner{get{return Rows[Reverse?Rows.Count-1:0].Start;}}
        internal BoxPlace EndCorner{get{return Rows[Reverse?0:Rows.Count-1].End;}}
        internal bool ZeroWidth{get{return Rows.TrueForAll(delegate(BoxRow row){return row.Empty;});}}
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RectangleSelection,BoxState> boxAnchors=
        new System.Runtime.CompilerServices.ConditionalWeakTable<RectangleSelection,BoxState>();
    internal static BoxState StateOf(TextArea area,RectangleSelection box){
        BoxState state;
        if(boxAnchors.TryGetValue(box,out state))return state;
        var document=area.Document;var start=box.StartPosition;var end=box.EndPosition;
        var slices=new List<SelectionSegment>(box.Segments);var rows=new List<BoxRow>(slices.Count);
        foreach(var slice in slices){
            int line=document.GetLineByOffset(slice.StartOffset).LineNumber;
            rows.Add(RowOf(area.TextView,slice,line==start.Line?start.IsAtEndOfLine:line==end.Line&&end.IsAtEndOfLine));
        }
        bool reverse=start.Line>end.Line;
        var first=slices[reverse?slices.Count-1:0];var last=slices[reverse?0:slices.Count-1];
        bool fromRight=OnlyAt(document,start,first.EndOffset,first.EndVisualColumn,first.StartOffset,first.StartVisualColumn)||
            OnlyAt(document,end,last.StartOffset,last.StartVisualColumn,last.EndOffset,last.EndVisualColumn);
        if(fromRight)rows=rows.ConvertAll(delegate(BoxRow row){return new BoxRow(row.End,row.Start);});
        return new BoxState(rows,reverse);
    }
    static bool OnlyAt(TextDocument document,TextViewPosition corner,int offset,int column,int otherOffset,int otherColumn){
        int at=document.GetOffset(corner.Location);
        return at==offset&&(at!=otherOffset||corner.VisualColumn==column&&column!=otherColumn);
    }
    static BoxRow RowOf(TextView view,SelectionSegment slice,bool atEnd){
        var left=PlaceAt(view,slice.StartOffset,slice.StartVisualColumn,atEnd);
        if(slice.Length==0&&slice.StartVisualColumn==slice.EndVisualColumn)return new BoxRow(left,left);
        var right=PlaceAt(view,slice.EndOffset,slice.EndVisualColumn,atEnd);
        if(slice.Length>0)return new BoxRow(left,right);
        var visual=VisualOf(view,slice.StartOffset);
        return ContentVisualLength(visual)<visual.VisualLength?new BoxRow(right,right):new BoxRow(left,right);
    }
    static BoxPlace PlaceAt(TextView view,int offset,int column,bool atEnd){
        var line=view.Document.GetLineByOffset(offset);
        if(offset<line.EndOffset)return new BoxPlace(offset,0,atEnd);
        var visual=view.GetOrConstructVisualLine(line);
        return new BoxPlace(visual.FirstDocumentLine.EndOffset,column>visual.VisualLength?column-ContentVisualLength(visual):0,atEnd);
    }
    static BoxPlace PlaceOf(TextView view,TextViewPosition position){
        return PlaceAt(view,view.Document.GetOffset(position.Location),position.VisualColumn,position.IsAtEndOfLine);
    }
    static VisualLine VisualOf(TextView view,int offset){return view.GetOrConstructVisualLine(view.Document.GetLineByOffset(offset));}
    static int ColumnOf(VisualLine visual,int offset){return visual.GetVisualColumn(offset-visual.FirstDocumentLine.Offset);}
    static int RowEnd(VisualLine visual){
        int content=ContentVisualLength(visual);
        return visual.FirstDocumentLine==visual.LastDocumentLine?content:Math.Min(content,visual.GetVisualColumn(visual.FirstDocumentLine.Length));
    }
    static bool TakesPad(VisualLine visual){return RowEnd(visual)==visual.VisualLength;}
    static int DrawnColumn(VisualLine visual,BoxPlace place){
        return place.Pad>0&&TakesPad(visual)?visual.VisualLength+place.Pad:ColumnOf(visual,place.Offset);
    }
    static int RowIndex(VisualLine visual,BoxPlace place){
        return Math.Max(0,visual.TextLines.IndexOf(visual.GetTextLine(ColumnOf(visual,place.Offset),place.AtEnd)));
    }
    static TextViewPosition PositionOf(TextView view,BoxPlace place){
        return new TextViewPosition(view.Document.GetLocation(place.Offset),DrawnColumn(VisualOf(view,place.Offset),place)){IsAtEndOfLine=place.AtEnd};
    }
    static double PlaceX(TextView view,BoxPlace place){
        var visual=VisualOf(view,place.Offset);
        return visual.GetTextLineVisualXPosition(visual.TextLines[RowIndex(visual,place)],ColumnOf(visual,place.Offset))+place.Pad*view.WideSpaceWidth;
    }
    internal static double CornerX(TextView view,TextViewPosition position){return PlaceX(view,PlaceOf(view,position));}
    static int ComparePlaces(BoxPlace a,BoxPlace b){return a.Offset!=b.Offset?a.Offset.CompareTo(b.Offset):a.Pad.CompareTo(b.Pad);}
    static void RowSpan(VisualLine visual,TextLine row,out int start,out int end){
        int first=visual.GetTextLineVisualStartColumn(row),limit=RowEnd(visual);
        start=Math.Min(first,limit);end=Math.Min(first+row.Length,limit);
    }
    static BoxPlace PlaceOnRow(TextView view,VisualLine visual,TextLine row,double x){
        int start,end,column=-1,pad=0;var line=visual.FirstDocumentLine;
        RowSpan(visual,row,out start,out end);
        if(end==RowEnd(visual)&&view.WideSpaceWidth>0){
            double right=visual.GetTextLineVisualXPosition(row,end);
            if(x>right){column=end;pad=(int)Math.Round((x-right)/view.WideSpaceWidth,MidpointRounding.AwayFromZero);}
        }
        if(column<0)column=Math.Max(start,Math.Min(end,visual.GetVisualColumn(row,x,false)));
        return new BoxPlace(line.Offset+Math.Min(line.Length,visual.GetRelativeOffset(column)),pad,column==end&&column>start);
    }
    static ICSharpCode.AvalonEdit.Rendering.VisualLine CaretPasteVisualLine(TextArea area,DocumentLine line){
        try{
            var visual=area.TextView.GetOrConstructVisualLine(line);
            return visual.FirstDocumentLine==line?visual:null;
        }catch(InvalidOperationException){return null;}
    }
    internal static bool GuardInsert(Func<DocumentLine,int,int> guard,DocumentLine line,ref int at,ref int pad){
        if(guard==null)return true;
        int target=guard(line,at);
        if(target<0)return false;
        if(target!=at)pad=0;
        at=target;return true;
    }
    internal static List<SourceEdit> PlanCaretRows(TextArea area,DocumentLine first,int column,string[] rows,string newline,Func<DocumentLine,int,int> guard,out int caret,bool fromCaret=false,Func<DocumentLine,int,string,int,string> serialize=null){
        var edits=new List<SourceEdit>();var line=first;var document=area.Document;var view=area.TextView;
        int start=first.Offset+column;caret=start;
        if(guard!=null){
            start=guard(first,start);if(start<0)return null;
            column=start-first.Offset;caret=start;
        }
        var firstVisual=CaretPasteVisualLine(area,first);
        if(firstVisual==null)return null;
        var origin=new BoxPlace(start,0,false);
        if(fromCaret&&area.Caret.Offset==start){
            var position=area.Caret.Position;
            if(position.VisualColumn>=0&&firstVisual.GetRelativeOffset(position.VisualColumn)==column)origin=PlaceOf(view,position);
        }
        int wrapRow=RowIndex(firstVisual,origin);
        double x=PlaceX(view,origin);
        for(int i=0;i<rows.Length;i++){
            string text=rows[i];
            if(line==null){
                var tail=new StringBuilder();string padding=null;
                for(;i<rows.Length;i++){
                    tail.Append(newline);
                    if(rows[i].Length==0)continue;
                    if(padding==null)padding=new string(' ',Math.Max(0,(int)Math.Round(x/view.WideSpaceWidth,MidpointRounding.AwayFromZero)));
                    string appended=serialize==null?padding+rows[i]:serialize(null,-1,rows[i],padding.Length);
                    if(appended==null)return null;
                    tail.Append(appended);
                }
                int end=document.TextLength;
                if(!area.ReadOnlySectionProvider.CanInsert(end))return null;
                if(edits.Count>0&&edits[edits.Count-1].Offset==end){
                    var last=edits[edits.Count-1];edits[edits.Count-1]=new SourceEdit(end,0,last.Text+tail.ToString());
                }else edits.Add(new SourceEdit(end,0,tail.ToString()));
                break;
            }
            var place=origin;
            if(i!=0){
                var visual=CaretPasteVisualLine(area,line);
                if(visual==null)return null;
                place=PlaceOnRow(view,visual,visual.TextLines[Math.Min(wrapRow,visual.TextLines.Count-1)],x);
                if(visual.LastDocumentLine!=line&&place.Pad>0)return null;
            }
            int at=place.Offset,pad=text.Length>0?place.Pad:0;
            if(i!=0&&!GuardInsert(guard,line,ref at,ref pad))return null;
            if(text.Length>0){
                if(!area.ReadOnlySectionProvider.CanInsert(at))return null;
                if(serialize!=null){text=serialize(line,at,text,pad);if(text==null)return null;}
                else if(pad>0)text=new string(' ',pad)+text;
                edits.Add(new SourceEdit(at,0,text));
            }
            if(i==0)caret=at+text.Length;
            line=line.NextLine;
        }
        return edits;
    }
    internal static List<SourceEdit> PlanTabEdits(TextArea area,List<SelectionSegment> slices,bool shift,out bool zeroWidth,bool wholeRows=false){
        var rows=new List<BoxRow>(slices.Count);
        foreach(var slice in slices)
            rows.Add(wholeRows?new BoxRow(new BoxPlace(slice.StartOffset,0,false),new BoxPlace(slice.EndOffset,0,false)):RowOf(area.TextView,slice,false));
        return PlanTabEdits(area,rows,shift,out zeroWidth,wholeRows,new HashSet<int>());
    }
    static List<SourceEdit> PlanTabEdits(TextArea area,List<BoxRow> rows,bool shift,out bool zeroWidth,bool wholeRows,HashSet<int> touched){
        var document=area.Document;var options=area.Options;
        var edits=new List<SourceEdit>();
        bool empty=!wholeRows&&new BoxState(rows,false).ZeroWidth;
        zeroWidth=empty;
        DocumentLine lastIndentedLine=null;
        for(int i=0;i<rows.Count;i++){
            var row=rows[i];var line=document.GetLineByOffset(row.Left.Offset);
            if(!empty){
                if(wholeRows&&i==rows.Count-1&&row.Right.Offset==line.Offset)break;
                if(line==lastIndentedLine){if(touched.Contains(i-1))touched.Add(i);continue;}
                lastIndentedLine=line;
            }
            int at=empty?row.Left.Offset:line.Offset;
            int pad=empty?row.Left.Pad:0;
            if(!shift){
                if(!area.ReadOnlySectionProvider.CanInsert(at))continue;
                string indent=empty?new string(' ',pad)+options.GetIndentationString(IndentColumn(area,row.Left)+1):options.IndentationString;
                edits.Add(new SourceEdit(at,0,indent));touched.Add(i);
            }else{
                ISegment indent;
                if(empty){
                    if(pad>0)continue;
                    int floor=i>0?Math.Max(line.Offset,rows[i-1].Left.Offset):line.Offset;
                    int start=at;
                    while(start>floor&&at-start<options.IndentationSize&&document.GetCharAt(start-1)==' ')start--;
                    if(start==at&&start>floor&&document.GetCharAt(start-1)=='\t')start--;
                    if(start==at)continue;
                    indent=new SelectionSegment(start,at);
                }else indent=TextUtilities.GetSingleIndentationSegment(document,at,options.IndentationSize);
                if(indent.Length==0)continue;
                foreach(var writable in area.ReadOnlySectionProvider.GetDeletableSegments(indent)){
                    if(writable.Length>0){edits.Add(new SourceEdit(writable.Offset,writable.Length,""));touched.Add(i);}
                    break;
                }
            }
        }
        return edits;
    }
    static int IndentColumn(TextArea area,BoxPlace place){
        var visual=VisualOf(area.TextView,place.Offset);
        return place.Pad>0?RowEnd(visual)+place.Pad:ColumnOf(visual,place.Offset);
    }
    internal static int MapTabCorner(List<SourceEdit> edits,int offset){
        int delta=0;
        foreach(var edit in edits){
            if(edit.Offset>offset)break;
            if(edit.Offset+edit.Length>offset)return edit.Offset+delta;
            delta+=edit.Text.Length-edit.Length;
        }
        return offset+delta;
    }
    internal static bool ApplyTabEdit(SourceEditor editor,RectangleSelection box,bool shift,bool gate){
        var area=editor.TextArea;var state=StateOf(area,box);bool zeroWidth;var touched=new HashSet<int>();
        var edits=PlanTabEdits(area,state.Rows,shift,out zeroWidth,false,touched);
        if(edits.Count==0){
            if(shift&&zeroWidth)TakePads(area,state,Math.Min(area.Options.IndentationSize,SmallestPad(state.Rows)));
            return true;
        }
        int next=0,delta=0;
        Func<BoxPlace,bool,BoxPlace> shifted=delegate(BoxPlace place,bool filled){
            for(;next<edits.Count&&edits[next].Offset+edits[next].Length<=place.Offset;next++)delta+=edits[next].Text.Length-edits[next].Length;
            int at=next<edits.Count?Math.Min(edits[next].Offset,place.Offset):place.Offset;
            return new BoxPlace(at+delta,filled?0:place.Pad,place.AtEnd);
        };
        var after=new List<BoxRow>(state.Rows.Count);int reference=-1;
        for(int i=0;i<state.Rows.Count;i++){
            var row=state.Rows[i];bool typed=zeroWidth&&touched.Contains(i),turned=row.Left.Same(row.End);
            var left=shifted(row.Left,typed);var right=shifted(row.Right,typed);
            after.Add(turned?new BoxRow(right,left):new BoxRow(left,right));
            if(touched.Contains(i)&&(reference<0||!state.Reverse))reference=i;
        }
        var view=area.TextView;double start=PlaceX(view,state.Rows[reference].Start),end=PlaceX(view,state.Rows[reference].End);
        return ApplyEdits(editor,edits,delegate{
            PlaceBox(area,new BoxState(shift?FollowPads(view,after,touched,start,PlaceX(view,after[reference].Start),end,PlaceX(view,after[reference].End)):after,state.Reverse));
        },gate);
    }
    static int SmallestPad(List<BoxRow> rows){
        int pad=Int32.MaxValue;
        foreach(var row in rows)pad=Math.Min(pad,row.Start.Pad);
        return pad;
    }
    static void TakePads(TextArea area,BoxState state,int cells){
        if(cells<=0||state.Rows.TrueForAll(delegate(BoxRow row){return row.Start.Pad==0;}))return;
        PlaceBox(area,new BoxState(state.Rows.ConvertAll(delegate(BoxRow row){
            var place=new BoxPlace(row.Start.Offset,Math.Max(0,row.Start.Pad-cells),row.Start.AtEnd);
            return new BoxRow(place,place);
        }),state.Reverse));
        MarkdownLivePreview.Session.SafeBringCaretToView(area);
    }
    static int Cells(TextView view,double width){return (int)Math.Round(width/view.WideSpaceWidth,MidpointRounding.AwayFromZero);}
    static BoxPlace FollowPad(TextView view,BoxPlace place,double from,double to){
        if(place.Pad==0||!(view.WideSpaceWidth>0))return place;
        double end=PlaceX(view,new BoxPlace(place.Offset,0,place.AtEnd));
        return new BoxPlace(place.Offset,Math.Max(0,place.Pad+Cells(view,to-end)-Cells(view,from-end)),place.AtEnd);
    }
    static List<BoxRow> FollowPads(TextView view,List<BoxRow> rows,HashSet<int> touched,double startFrom,double startTo,double endFrom,double endTo){
        var followed=new List<BoxRow>(rows.Count);
        for(int i=0;i<rows.Count;i++)
            followed.Add(touched.Contains(i)?rows[i]:new BoxRow(FollowPad(view,rows[i].Start,startFrom,startTo),FollowPad(view,rows[i].End,endFrom,endTo)));
        return followed;
    }
    static System.Reflection.FieldInfo BoxField(string name){
        return typeof(RectangleSelection).GetField(name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
    }
    static readonly System.Reflection.FieldInfo boxEndLine=BoxField("endLine"),boxEnd=BoxField("end"),boxStartX=BoxField("startXPos"),boxEndX=BoxField("endXPos"),
        boxTopLeft=BoxField("topLeftOffset"),boxBottomRight=BoxField("bottomRightOffset");
    static RectangleSelection FinishRectangle(TextArea area,BoxState state){
        var view=area.TextView;var start=PositionOf(view,state.StartCorner);var end=PositionOf(view,state.EndCorner);
        var built=new RectangleSelection(area,start,start);
        var slices=(IList<SelectionSegment>)built.Segments;
        slices.Clear();
        foreach(var row in state.Rows){
            var visual=VisualOf(view,row.Left.Offset);
            slices.Add(new SelectionSegment(row.Left.Offset,DrawnColumn(visual,row.Left),row.Right.Offset,DrawnColumn(visual,row.Right)));
        }
        boxEndLine.SetValue(built,end.Line);
        boxEnd.SetValue(built,end);
        boxTopLeft.SetValue(built,slices[0].StartOffset);
        boxBottomRight.SetValue(built,slices[slices.Count-1].EndOffset);
        if(!Double.IsNaN(state.StartX))boxStartX.SetValue(built,state.StartX);
        boxEndX.SetValue(built,Double.IsNaN(state.StartX)?boxEndX.GetValue(new RectangleSelection(area,end,end)):state.EndX);
        boxAnchors.Add(built,state);
        return built;
    }
    static bool Shows(TextArea area,RectangleSelection placed,BoxState state){
        var current=area.Selection as RectangleSelection;BoxState shown;
        if(current==null||!placed.Equals(current)||!boxAnchors.TryGetValue(current,out shown)||shown.Rows.Count!=state.Rows.Count)return false;
        var drawn=(IList<SelectionSegment>)current.Segments;var wanted=(IList<SelectionSegment>)placed.Segments;
        for(int i=0;i<state.Rows.Count;i++)
            if(!shown.Rows[i].Same(state.Rows[i])||drawn[i].StartVisualColumn!=wanted[i].StartVisualColumn||drawn[i].EndVisualColumn!=wanted[i].EndVisualColumn)return false;
        return true;
    }
    static void PlaceBox(TextArea area,BoxState state){
        var placed=FinishRectangle(area,state);
        if(!Shows(area,placed,state)){
            if(placed.Equals(area.Selection))area.ClearSelection();
            area.Selection=placed;
        }
        area.Caret.Position=PositionOf(area.TextView,state.EndCorner);
        if(!Double.IsNaN(state.EndX))area.Caret.DesiredXPos=state.EndX;
    }
    static BoxRow MeasureRow(TextView view,VisualLine visual,int index,double startX,double endX){
        var row=visual.TextLines[Math.Min(index,visual.TextLines.Count-1)];
        var start=PlaceOnRow(view,visual,row,startX);
        return new BoxRow(start,startX==endX?start:PlaceOnRow(view,visual,row,endX));
    }
    static BoxPlace OnRowOf(TextView view,BoxPlace row,double x){
        var visual=VisualOf(view,row.Offset);
        return PlaceOnRow(view,visual,visual.TextLines[RowIndex(visual,row)],x);
    }
    static BoxPlace StartOn(TextView view,BoxState anchor,BoxPlace place){
        var visual=VisualOf(view,place.Offset);var line=visual.FirstDocumentLine;int index=RowIndex(visual,place);
        foreach(var row in anchor.Rows)
            if(row.Start.Offset>=line.Offset&&row.Start.Offset<=line.EndOffset&&RowIndex(visual,row.Start)==index)return row.Start;
        return PlaceOnRow(view,visual,visual.TextLines[index],anchor.StartX);
    }
    static BoxState Extended(TextView view,BoxState anchor,BoxPlace end,double endX,bool collapsed,List<VisualLine> drawn=null){
        var start=anchor.StartCorner;bool reverse=CompareRows(view,end,start)<0;
        var top=reverse?end:start;var bottom=reverse?start:end;
        var topVisual=VisualOf(view,top.Offset);var bottomVisual=VisualOf(view,bottom.Offset);
        var firstLine=topVisual.FirstDocumentLine;var lastLine=bottomVisual.FirstDocumentLine;
        int topRow=RowIndex(topVisual,top),bottomRow=RowIndex(bottomVisual,bottom),startRow=reverse?bottomRow:topRow;
        var rows=new List<BoxRow>();int next=0;
        for(var line=firstLine;line!=null&&line.LineNumber<=lastLine.LineNumber;){
            var visual=view.GetOrConstructVisualLine(line);
            if(drawn!=null)drawn.Add(visual);
            bool first=line==firstLine,last=line==lastLine;
            int from=first?topRow:0,to=last?bottomRow:visual.TextLines.Count-1;
            var starts=new SortedDictionary<int,BoxPlace>();
            for(;next<anchor.Rows.Count&&anchor.Rows[next].Start.Offset<=visual.LastDocumentLine.EndOffset;next++){
                var place=anchor.Rows[next].Start;
                int index=place.Offset<line.Offset||place.Offset>line.EndOffset?-1:RowIndex(visual,place);
                if(index>=from&&index<=to)starts[index]=place;
            }
            if(first!=last)from=to=first?from:to;
            else if(!first){from=Math.Min(startRow,visual.TextLines.Count-1);to=starts.Count==0?from:from-1;}
            for(int i=from;i<=to;i++)if(!starts.ContainsKey(i))starts[i]=PlaceOnRow(view,visual,visual.TextLines[i],anchor.StartX);
            foreach(var row in starts){
                bool corner=(reverse?first:last)&&row.Key==(reverse?topRow:bottomRow);
                rows.Add(new BoxRow(row.Value,collapsed?row.Value:corner?end:PlaceOnRow(view,visual,visual.TextLines[row.Key],endX)));
            }
            line=visual.LastDocumentLine.NextLine;
        }
        return new BoxState(rows,reverse,anchor.StartX,collapsed?anchor.StartX:endX,view.WideSpaceWidth);
    }
    static void ExtendBox(TextArea area,BoxState anchor,BoxPlace end,double endX,bool collapsed){
        var view=area.TextView;var drawn=new List<VisualLine>();
        PlaceBox(area,Extended(view,anchor,end,endX,collapsed,drawn));
        if(MarksChanged(view,drawn))PlaceBox(area,Extended(view,anchor,end,endX,collapsed));
    }
    static bool Plain(VisualLine visual){
        foreach(var element in visual.Elements)
            if(element.GetType().Assembly==typeof(SourceEditor).Assembly&&!(element is MarkdownLivePreview.StrutElement||element is MarkdownLivePreview.FillElement))return false;
        return true;
    }
    static bool MarksChanged(TextView view,List<VisualLine> drawn){
        var editor=view.GetService(typeof(TextEditor)) as SourceEditor;
        var session=editor==null?null:editor.RectangleEditSession;
        if(session==null)return false;
        foreach(var old in drawn){
            var line=old.FirstDocumentLine;var next=old.LastDocumentLine.NextLine;
            if(next!=null&&Folded(view,next)||line!=old.LastDocumentLine&&!Folded(view,line.NextLine))return true;
            var strut=old.Elements[0] as MarkdownLivePreview.StrutElement;
            bool raw=session.Raw(line),corner=old==drawn[0]||old==drawn[drawn.Count-1];
            if(strut!=null&&strut.Raw==raw&&(raw||!corner))continue;
            if(!Plain(old)||!raw&&!Plain(view.GetOrConstructVisualLine(line)))return true;
        }
        return false;
    }
    static bool Folded(TextView view,DocumentLine line){
        double middle=view.GetVisualTopByDocumentLine(line.LineNumber)+view.DefaultLineHeight/2;
        return view.GetDocumentLineByVisualTop(middle)!=line&&view.GetOrConstructVisualLine(line).FirstDocumentLine!=line;
    }
    static int CompareRows(TextView view,BoxPlace a,BoxPlace b){
        var line=view.Document.GetLineByOffset(a.Offset);
        if(line!=view.Document.GetLineByOffset(b.Offset))return a.Offset.CompareTo(b.Offset);
        var visual=view.GetOrConstructVisualLine(line);
        return visual.TextLines.Count<2?0:RowIndex(visual,a).CompareTo(RowIndex(visual,b));
    }
    static BoxState WithNavigation(TextArea area,BoxState state){
        var view=area.TextView;
        if(!Double.IsNaN(state.StartX)&&state.CellWidth==view.WideSpaceWidth)return state;
        double endX=PlaceX(view,state.EndCorner);
        double startX=state.ZeroWidth?endX:PlaceX(view,state.StartCorner);
        return new BoxState(state.Rows,state.Reverse,startX,endX,view.WideSpaceWidth);
    }
    static BoxState PointState(TextView view,BoxPlace place,double x){
        return new BoxState(new List<BoxRow>{new BoxRow(place,place)},false,x,x,view.WideSpaceWidth);
    }
    static BoxState PointState(TextView view,TextViewPosition position){
        var place=PlaceOf(view,position);
        return PointState(view,place,PlaceX(view,place));
    }
    internal static BoxState BeforeCommand(TextArea area){
        if(area.Document==null)return null;
        var view=area.TextView;var selection=area.Selection;var box=selection as RectangleSelection;
        try{
            if(box!=null)return WithNavigation(area,StateOf(area,box));
            var caret=PointState(view,area.Caret.Position);
            if(selection.IsEmpty)return caret;
            var anchor=PointState(view,selection.StartPosition);
            return Extended(view,anchor,caret.EndCorner,caret.EndX,anchor.StartX==caret.EndX);
        }catch(InvalidOperationException){return null;}
    }
    internal static bool StepBox(TextArea area,bool up){
        var before=BeforeCommand(area);
        if(before==null)return false;
        var view=area.TextView;var rows=new List<BoxRow>(before.Rows);bool reverse=before.Reverse;double height=before.Height;
        if(rows.Count>1&&up!=reverse){
            rows.RemoveAt(reverse?0:rows.Count-1);
            var shrunk=new BoxState(rows,reverse);
            area.Caret.Position=PositionOf(view,shrunk.EndCorner);
        }else{
            var edge=rows[up?0:rows.Count-1].Left;
            var visual=VisualOf(view,edge.Offset);
            int index=RowIndex(visual,edge)+(up?-1:1);
            bool crossed=index<0||index>=visual.TextLines.Count;
            var line=!crossed?visual.FirstDocumentLine:up?visual.FirstDocumentLine.PreviousLine:visual.LastDocumentLine.NextLine;
            if(line!=null){
                if(crossed){visual=view.GetOrConstructVisualLine(line);line=visual.FirstDocumentLine;index=up?visual.TextLines.Count-1:0;}
                area.Caret.Position=PositionOf(view,PlaceOnRow(view,visual,visual.TextLines[index],before.EndX));
                visual=view.GetOrConstructVisualLine(line);
                if(crossed&&up)index=visual.TextLines.Count-1;
                if(view.DocumentHeight!=height){
                    height=view.DocumentHeight;
                    rows.RemoveAll(delegate(BoxRow row){return Folded(view,view.Document.GetLineByOffset(row.Left.Offset));});
                }
                rows.Insert(up?0:rows.Count,MeasureRow(view,visual,index,before.StartX,before.EndX));
                reverse=up;
            }
        }
        PlaceBox(area,new BoxState(rows,reverse,before.StartX,before.EndX,view.WideSpaceWidth,height));
        MarkdownLivePreview.Session.SafeBringCaretToView(area);
        return true;
    }
    static readonly Type caretMovement=typeof(TextArea).Assembly.GetType("ICSharpCode.AvalonEdit.Editing.CaretMovementType");
    static readonly System.Reflection.MethodInfo nativeCaretStep=typeof(TextArea).Assembly.GetType("ICSharpCode.AvalonEdit.Editing.CaretNavigationCommandHandler")
        .GetMethod("GetNewCaretPosition",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
    static BoxPlace NextPlace(TextArea area,BoxPlace place,System.Windows.Input.ICommand command){
        var view=area.TextView;var visual=VisualOf(view,place.Offset);var line=visual.FirstDocumentLine;
        int start,end,column=ColumnOf(visual,place.Offset);
        RowSpan(visual,visual.TextLines[RowIndex(visual,place)],out start,out end);
        bool home=command==RectangleSelection.BoxSelectToLineStart,lineEnd=command==RectangleSelection.BoxSelectToLineEnd;
        bool word=command==RectangleSelection.BoxSelectLeftByWord||command==RectangleSelection.BoxSelectRightByWord,step=!home&&!lineEnd;
        bool left=(command==RectangleSelection.BoxSelectLeftByCharacter||command==RectangleSelection.BoxSelectLeftByWord)!=(area.FlowDirection==FlowDirection.RightToLeft);
        bool ended=place.Offset>=line.EndOffset;
        if(step&&(word?left&&place.Pad>0:place.Pad>0||ended&&!left))return new BoxPlace(place.Offset,word?0:place.Pad+(left?-1:1),place.AtEnd);
        if(home&&place.Pad==0&&start>0&&column==start)return place;
        object movement=Enum.Parse(caretMovement,home?"LineStart":lineEnd?"LineEnd":(word?"Word":"Char")+(left?"Left":"Right"));
        bool past=place.Pad>0||ended&&word&&!left;
        var to=new TextViewPosition(view.Document.GetLocation(place.Offset),past?visual.VisualLength+place.Pad:column){IsAtEndOfLine=place.AtEnd};
        TextViewPosition from;int offset;
        do{
            from=to;
            to=(TextViewPosition)nativeCaretStep.Invoke(null,new object[]{view,from,movement,true,Double.NaN});
            offset=to.Line<1?0:view.Document.GetOffset(to.Location);
        }while(step&&offset==place.Offset&&to.VisualColumn>=0&&to.VisualColumn!=from.VisualColumn);
        var landed=VisualOf(view,offset);
        offset=Math.Min(offset,landed.FirstDocumentLine.EndOffset);
        if(step&&(offset==place.Offset||!word&&landed.FirstDocumentLine!=line))return place;
        if(home&&(offset>place.Offset||place.Pad>0)&&offset==line.EndOffset)offset=line.Offset;
        bool kept=step&&place.AtEnd&&landed.FirstDocumentLine==line&&
            (left?column!=end:RowIndex(landed,new BoxPlace(offset,0,true))==RowIndex(landed,new BoxPlace(offset,0,false)));
        return new BoxPlace(offset,0,lineEnd||kept);
    }
    internal static bool StepAcross(TextArea area,System.Windows.Input.ICommand command){
        var before=BeforeCommand(area);
        if(before==null)return false;
        var view=area.TextView;
        area.Caret.Position=PositionOf(view,before.EndCorner);
        var end=NextPlace(area,before.EndCorner,command);
        area.Caret.Position=PositionOf(view,end);
        ExtendBox(area,before,end,PlaceX(view,end),ComparePlaces(StartOn(view,before,end),end)==0);
        MarkdownLivePreview.Session.SafeBringCaretToView(area);
        return true;
    }
    static bool TryHit(TextArea area,double x,double y,out BoxPlace place){
        place=new BoxPlace();
        if(Double.IsNaN(x)||Double.IsNaN(y))return false;
        var view=area.TextView;
        var visual=view.GetVisualLineFromVisualTop(y);
        if(visual==null&&view.VisualLines.Count>0){
            var last=view.VisualLines[view.VisualLines.Count-1];
            if(last.LastDocumentLine.NextLine==null&&y>=last.VisualTop)visual=last;
        }
        if(visual==null)return false;
        place=PlaceOnRow(view,visual,visual.GetTextLineByVisualYPosition(y),x);
        return true;
    }
    internal static BoxState DragAnchor(TextArea area){
        if(area.Selection.IsEmpty||area.Selection is RectangleSelection)return BeforeCommand(area);
        try{return PointState(area.TextView,area.Selection.StartPosition);}
        catch(InvalidOperationException){return null;}
    }
    internal static BoxState DragAnchor(TextArea area,double x,double y){
        BoxPlace place;
        return TryHit(area,x,y,out place)?PointState(area.TextView,place,x):null;
    }
    internal static void DragBox(TextArea area,BoxState anchor,double x,double y){
        var box=area.Selection as RectangleSelection;
        if(box==null||Double.IsNaN(x))return;
        var view=area.TextView;anchor=Settled(view,anchor);var start=anchor.StartCorner;BoxPlace end;
        if(!TryHit(area,x,y,out end))end=OnRowOf(view,PlaceOf(view,box.EndPosition),x);
        bool straight=ComparePlaces(OnRowOf(view,start,anchor.StartX),OnRowOf(view,start,x))==0&&
            ComparePlaces(OnRowOf(view,end,anchor.StartX),OnRowOf(view,end,x))==0;
        ExtendBox(area,anchor,end,x,straight);
    }
    internal static BoxState AnchorAfter(TextDocument document,BoxState anchor,DocumentChangeEventArgs change){
        var line=document.GetLineByOffset(change.Offset);var corner=anchor.StartCorner;
        bool follows=Double.IsNaN(anchor.StartX)||corner.Pad==0&&corner.Offset==change.Offset;
        return new BoxState(anchor.Rows.ConvertAll(delegate(BoxRow row){
            var place=row.Start;bool remeasure=place.Offset>=line.Offset&&place.Offset<=line.EndOffset&&!(follows&&place.Same(corner));
            place=new BoxPlace(change.GetNewOffset(place.Offset,AnchorMovementType.AfterInsertion),remeasure?-1:place.Pad,place.AtEnd);
            return new BoxRow(place,place);
        }),anchor.Reverse,follows?Double.NaN:anchor.StartX);
    }
    static BoxState Settled(TextView view,BoxState anchor){
        double x=Double.IsNaN(anchor.StartX)?PlaceX(view,anchor.StartCorner):anchor.StartX;
        if(x==anchor.StartX&&anchor.Rows.TrueForAll(delegate(BoxRow row){return row.Start.Pad>=0;}))return anchor;
        return new BoxState(anchor.Rows.ConvertAll(delegate(BoxRow row){
            var place=row.Start.Pad<0?OnRowOf(view,row.Start,x):row.Start;
            return new BoxRow(place,place);
        }),anchor.Reverse,x);
    }
#if PROBES
    internal static string PadToSlice(TextArea area,SelectionSegment slice,string text){
        return new string(' ',RowOf(area.TextView,slice,false).Left.Pad)+text;
    }
    internal static RectangleSelection BuildAnchoredRectangle(TextArea area,int startLine,int endLine,double startX,double endX,Dictionary<int,TextViewPosition> rowReferences){
        var view=area.TextView;var places=new SortedDictionary<int,BoxPlace>();
        if(rowReferences!=null)foreach(var row in rowReferences.Values)places[row.Line]=PlaceOf(view,row);
        foreach(int line in new[]{startLine,endLine})if(!places.ContainsKey(line))places[line]=new BoxPlace(area.Document.GetLineByNumber(line).Offset,0,false);
        var rows=new List<BoxRow>();
        foreach(var pair in places)if(pair.Key>=Math.Min(startLine,endLine)&&pair.Key<=Math.Max(startLine,endLine)){
            var start=OnRowOf(view,pair.Value,startX);rows.Add(new BoxRow(start,start));
        }
        var anchor=new BoxState(rows,startLine>endLine,startX,startX,view.WideSpaceWidth);
        return FinishRectangle(area,Extended(view,anchor,OnRowOf(view,places[endLine],endX),endX,startX==endX));
    }
    sealed class AnchorRows:Dictionary<int,TextViewPosition>{
        internal readonly BoxState State;
        internal AnchorRows(BoxState state){State=state;}
    }
    internal static bool TryHitPointerPosition(TextArea area,double x,double y,out TextViewPosition position){
        BoxPlace place;position=new TextViewPosition();
        if(!TryHit(area,x,y,out place))return false;
        position=PositionOf(area.TextView,place);
        return true;
    }
    internal static bool TryGetStartAnchor(TextArea area,RectangleSelection box,out double startX,out Dictionary<int,TextViewPosition> rows){
        var state=WithNavigation(area,StateOf(area,box));
        startX=state.StartX;rows=new AnchorRows(state);
        return true;
    }
    internal static void NormalizeBoxAfterMouse(TextArea area,double mouseStartX,double mouseEndX,double mouseEndY,Dictionary<int,TextViewPosition> rowReferences,int anchorStartLine){
        var carried=rowReferences as AnchorRows;var view=area.TextView;
        DragBox(area,carried!=null?carried.State:PointState(view,OnRowOf(view,PlaceOf(view,rowReferences[anchorStartLine]),mouseStartX),mouseStartX),mouseEndX,mouseEndY);
    }
#endif
    internal static bool ApplyTextEdit(SourceEditor editor,RectangleSelection box,string text,bool backward,bool word,bool selectionOnly=false,bool dryRun=false){
        var area=editor.TextArea;var document=area.Document;
        var state=StateOf(area,box);
        var edits=new List<SourceEdit>();
        bool newline=text=="\r"||text=="\n"||text=="\r\n";
        string[] rows=newline?null:SplitRows(text);
        int index=0,delta=0;
        var after=new List<BoxRow>();
        bool zeroWidth=state.ZeroWidth,follow=zeroWidth&&backward&&text.Length==0&&!selectionOnly;
        var touched=new HashSet<int>();int reference=-1,landing=0;
        foreach(var place in state.Rows){
            int at=place.Left.Offset,end=place.Right.Offset;
            int pad=at==end?place.Left.Pad:0;
            var line=document.GetLineByOffset(at);
            string value=newline?(index==0?NewlineConverter.ForLine(document,line,NewlineConverter.DefaultNewline):string.Empty):
                rows.Length==1?rows[0]:index<rows.Length?rows[index]:string.Empty;
            if(at==end&&zeroWidth&&text.Length==0&&!selectionOnly){
                if(pad==0){
                    var visual=area.TextView.GetOrConstructVisualLine(line);
                    int next=visual.GetNextCaretPosition(ColumnOf(visual,at),backward?LogicalDirection.Backward:LogicalDirection.Forward,
                        word?CaretPositioningMode.WordStart:CaretPositioningMode.Normal,false);
                    if(next>=0){
                        int step=visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(next);
                        if(step>=line.Offset&&step<=line.EndOffset){
                            at=Math.Min(at,step);end=Math.Max(end,step);
                        }
                    }
                }
            }else if(pad>0&&value.Length>0)value=new string(' ',pad)+value;
            if(at!=end){
                bool writable=false;
                foreach(var part in area.ReadOnlySectionProvider.GetDeletableSegments(new SelectionSegment(at,end)))
                    if(part.Offset==at&&part.Length==end-at){writable=true;break;}
                if(!writable)return false;
            }else if(value.Length>0&&!area.ReadOnlySectionProvider.CanInsert(at))return false;
            bool edited=at!=end||value.Length>0;
            if(edited){
                edits.Add(new SourceEdit(at,end-at,value));touched.Add(index);
                if(reference<0||!state.Reverse){reference=index;landing=at;}
            }
            var landed=new BoxPlace(at+delta+value.Length,edited?0:pad,place.Left.AtEnd);
            after.Add(new BoxRow(landed,landed));
            index++;
            delta+=value.Length-(end-at);
        }
        if(edits.Count==0){
            if(dryRun)return true;
            if(follow)TakePads(area,state,word?SmallestPad(state.Rows):1);
            else if(!zeroWidth){PlaceBox(area,new BoxState(after,state.Reverse));MarkdownLivePreview.Session.SafeBringCaretToView(area);}
            return true;
        }
        if(dryRun)return EditsOrdered(edits)&&!JoinsNewline(document,edits)&&!(editor.RectangleEditSession!=null&&editor.RectangleEditSession.StructureGate(edits));
        Action resume=text.Length>0?editor.ContinueRectangleIme(box):null;
        var view=area.TextView;bool rowLeft=false;double from=0,to=0;
        if(follow){
            var origin=state.Rows[reference].Start;var target=new BoxPlace(landing,0,false);var visual=VisualOf(view,origin.Offset);
            from=PlaceX(view,origin);to=PlaceX(view,target);rowLeft=RowIndex(visual,origin)!=RowIndex(visual,target);
        }
        bool applied=ApplyEdits(editor,edits,delegate{
            int first=after[0].Left.Offset;
            if(newline||rows.Length>1||first==after[after.Count-1].Left.Offset){editor.Select(first,0);return;}
            if(rowLeft)to=PlaceX(view,after[reference].Start);
            PlaceBox(area,new BoxState(follow?FollowPads(view,after,touched,from,to,from,to):after,state.Reverse));
        },gate:editor.RectangleEditSession!=null);
        if(applied&&resume!=null)resume();
        return applied;
    }
    internal static bool JoinsNewline(char left,char right){return left=='\r'&&right=='\n';}
    internal static bool JoinsNewline(TextDocument document,int offset,int length,string text){
        if(length==0&&String.IsNullOrEmpty(text))return false;
        bool hasText=!String.IsNullOrEmpty(text);
        return JoinsNewline(document,offset,offset+length,hasText,hasText?text[0]:'\0',hasText?text[text.Length-1]:'\0');
    }
    static bool JoinsNewline(TextDocument document,int offset,int end,bool hasText,char first,char last){
        char left=offset>0?document.GetCharAt(offset-1):'\0';
        char right=end<document.TextLength?document.GetCharAt(end):'\0';
        return hasText?JoinsNewline(left,first)||JoinsNewline(last,right):JoinsNewline(left,right);
    }
    internal struct NewlineEditRun {
        internal readonly int Start;
        internal int End;
        bool hasText,joins;
        char first,last;
        internal NewlineEditRun(int start){
            Start=End=start;hasText=joins=false;first=last='\0';
        }
        internal void Append(int end,string text){
            End=end;
            if(String.IsNullOrEmpty(text))return;
            if(hasText)joins|=JoinsNewline(last,text[0]);else first=text[0];
            last=text[text.Length-1];hasText=true;
        }
        internal bool Joins(TextDocument document){
            return joins||((End!=Start||hasText)&&JoinsNewline(document,Start,End,hasText,first,last));
        }
    }
    internal static bool JoinsNewline(TextDocument document,List<SourceEdit> edits){
        var ordered=new List<SourceEdit>(edits);
        ordered.Sort(delegate(SourceEdit a,SourceEdit b){return a.Offset.CompareTo(b.Offset);});
        int i=0;
        while(i<ordered.Count){
            var run=new NewlineEditRun(ordered[i].Offset);
            do{
                run.Append(ordered[i].Offset+ordered[i].Length,ordered[i].Text);
                i++;
            }while(i<ordered.Count&&ordered[i].Offset==run.End);
            if(run.Joins(document))return true;
        }
        return false;
    }
    static bool EditsOrdered(List<SourceEdit> edits){
        for(int i=1;i<edits.Count;i++){
            var previous=edits[i-1];var edit=edits[i];
            if(edit.Offset<previous.Offset+previous.Length||edit.Offset<previous.Offset)return false;
            if(edit.Offset==previous.Offset&&edit.Length==0&&previous.Length==0)return false;
        }
        return true;
    }
    internal static bool ApplyEdits(SourceEditor editor,List<SourceEdit> edits,Action placeSelection,bool gate=true){
        var area=editor.TextArea;var document=area.Document;
        if(!EditsOrdered(edits)||JoinsNewline(document,edits))return false;
        if(gate&&editor.RectangleEditSession!=null&&editor.RectangleEditSession.StructureGate(edits))return false;
        editor.EndTypingRun();
        editor.RunBulkUpdate(delegate{
            for(int i=edits.Count-1;i>=0;i--){var edit=edits[i];document.Replace(edit.Offset,edit.Length,edit.Text);}
            placeSelection();
        });
        MarkdownLivePreview.Session.SafeBringCaretToView(area);
        return true;
    }
}
}
