using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Text.RegularExpressions;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;using System.Windows.Media.Imaging;using System.Globalization;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using VisualLine=ICSharpCode.AvalonEdit.Rendering.VisualLine;
using TextLine=System.Windows.Media.TextFormatting.TextLine;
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
    if(AppDataPaths.Portable)return Path.Combine(AppDataPaths.Root,"images");
    string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    if(String.IsNullOrEmpty(documents))documents=Path.GetTempPath();
    return Path.Combine(Path.Combine(documents,"MDNote"),"images");
}
static string PastedImageFolder(string documentPath){
    try{
        string folder=Path.GetDirectoryName(Path.GetFullPath(documentPath));
        string name=Path.GetFileNameWithoutExtension(documentPath);
        if(String.IsNullOrEmpty(folder)||String.IsNullOrEmpty(name))return null;
        return Path.Combine(folder,name);
    }catch(Exception){return null;}
}
static string WritePng(BitmapSource image,string folder){
    const uint fileExists=0x80070050u,alreadyExists=0x800700B7u;
    string stem="image-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
    var encoder=new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(image));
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
        try{using(stream){encoder.Save(stream);saved=true;}}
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
string ImageLinkReference(string file){
    if(ImageDirectlyInFolder(file,PastedImageTempFolder()))return MarkdownCommands.ImageReference("",file);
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
    if(String.IsNullOrEmpty(file))return file;
    string full;
    try{full=Path.GetFullPath(file);}catch(Exception){return file;}
    if(!File.Exists(full))return full;
    string folder;
    try{
        folder=PastedImageTempFolder();
        if(String.IsNullOrEmpty(folder))return full;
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
        return full;
    }catch(Exception error){
        System.Diagnostics.Trace.TraceError("MDNote image copy: {0}: {1}",error.GetType().Name,error.Message);
        return full;
    }
}
string[] ImageFilesForInsert(string[] files){
    if(files==null||files.Length==0)return files;
    if(PlainText)return files;
    var result=new string[files.Length];
    for(int i=0;i<files.Length;i++)result[i]=ImageFileForInsert(files[i]);
    return result;
}
static BitmapSource ClipboardImage(IDataObject data){
    if(data==null)return null;
    object value=null;
    bool ok=ClipboardRetry.Try(delegate{
        value=null;
        if(data.GetDataPresent("PNG"))value=data.GetData("PNG");
        if(value==null&&data.GetDataPresent(DataFormats.Bitmap))value=data.GetData(DataFormats.Bitmap);
        if(value==null&&data.GetDataPresent("DeviceIndependentBitmap"))value=data.GetData("DeviceIndependentBitmap");
    });
    if(!ok)return null;
    return BitmapSourceOf(value);
}
static BitmapSource BitmapSourceOf(object value){
    if(value==null)return null;
    var source=value as BitmapSource;
    if(source!=null)return source;
    var stream=value as Stream;
    if(stream!=null){
        try{var decoder=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);if(decoder.Frames.Count>0)return decoder.Frames[0];}catch(Exception){}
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
    BitmapSource image=ClipboardImage(data);
    if(image==null)return false;
    if(documentOperationBusy){ShowImageBusyNotice();return true;}
    string folder=PastedImageTempFolder();
    if(String.IsNullOrEmpty(folder))return false;
    string file;
    try{
        Directory.CreateDirectory(folder);
        file=WritePng(image,folder);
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
    internal bool Angle;
    internal string File;
    internal bool Copy;
    internal PastedImageLink(int offset,int length,bool angle,string file,bool copy){Offset=offset;Length=length;Angle=angle;File=file;Copy=copy;}
}
static string OldFolderImage(string reference,string oldDir,string oldFolder){
    try{
        bool rooted;
        string value=LocalPastedImagePath(reference,out rooted);
        if(String.IsNullOrEmpty(value)||!rooted&&(value.IndexOf(':')>=0||Path.IsPathRooted(value)))return null;
        string full=Path.GetFullPath(rooted?value:Path.Combine(oldDir,value));
        if(!ImageInsideFolder(full,oldFolder))return null;
        return full;
    }catch(Exception){return null;}
}
static void PastedImageLinks(ICSharpCode.AvalonEdit.Document.TextDocument document,string body,List<PastedImageLink> links,string oldDir,string oldFolder){
    if(String.IsNullOrEmpty(body)||document==null)return;
    if(body.IndexOf("![",StringComparison.Ordinal)<0)return;
    List<MarkdownLivePreview.InlineImageSpan> spans=MarkdownLivePreview.ImageSpans(document,body);
    for(int i=0;i<spans.Count;i++){
        MarkdownLivePreview.InlineImageSpan span=spans[i];
        string raw=span.Source;
        string file=PastedImageTempFile(raw);
        bool copy=false;
        if(file==null&&oldFolder!=null){file=OldFolderImage(raw,oldDir,oldFolder);copy=file!=null;}
        if(file!=null)links.Add(new PastedImageLink(span.Offset,span.Length,span.Angle,file,copy));
    }
}
static string PastedImageTempFile(string reference){
    string full,folder,parent;
    try{
        bool qualified;
        string value=LocalPastedImagePath(reference,out qualified);
        if(!qualified||String.IsNullOrEmpty(value))return null;
        full=Path.GetFullPath(value);
        folder=Path.GetFullPath(PastedImageTempFolder());
        parent=Path.GetDirectoryName(full);
    }catch(Exception){return null;}
    if(String.IsNullOrEmpty(parent)||!String.Equals(parent,folder,StringComparison.OrdinalIgnoreCase))return null;
    return full;
}
static string LocalPastedImagePath(string reference,out bool qualified){
    qualified=false;
    string value=reference??String.Empty;
    if(value.Length>=2&&value[0]=='<'&&value[value.Length-1]=='>')value=value.Substring(1,value.Length-2);
    if(value.IndexOf('<')>=0||value.IndexOf('>')>=0)return null;
    string suffix;
    return MarkdownCommands.LocalDestinationPath(value,false,out qualified,out suffix);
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
PastedImageMoveState PlanPastedImagesForSave(DiskFile.Target destinationTarget,string sourcePath){
    if(source==null||source.Document==null)return null;
    string target=destinationTarget.AssetBase;
    if(PlainText||String.Equals(Path.GetExtension(destinationTarget.Name),".txt",StringComparison.OrdinalIgnoreCase))return null;
    string folder=PastedImageFolder(target);
    if(String.IsNullOrEmpty(folder))return null;
    FlushDocumentChanges();
    string effectiveSource=sourcePath??"";
    string oldDir=null,oldFolder=null;
    if(effectiveSource.Length>0&&!SamePicturePath(effectiveSource,target)){
        oldFolder=PastedImageFolder(effectiveSource);
        try{oldDir=Path.GetDirectoryName(Path.GetFullPath(effectiveSource));}catch(Exception){oldDir=null;}
        if(String.IsNullOrEmpty(oldFolder)||String.IsNullOrEmpty(oldDir)||String.Equals(oldFolder.TrimEnd('\\'),folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)){oldFolder=null;oldDir=null;}
    }
    var move=new PastedImageMoveState {Tab=activeDocument,Editor=source,Document=source.Document,Folder=folder,Body=source.Document.Text};
    PastedImageLinks(move.Document,move.Body,move.Links,oldDir,oldFolder);
    return move.Links.Count==0?null:move;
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
static string NormalizedFolder(string filePath){
    if(String.IsNullOrEmpty(filePath))return null;
    try{
        string dir=MarkdownLivePreview.DocumentBaseFolder(filePath);
        return String.IsNullOrEmpty(dir)?null:dir.TrimEnd('\\');
    }catch(Exception){return null;}
}
string DocumentBaseFolder(){return NormalizedFolder(DocumentAssetBasePath());}
static bool FolderChangedTo(string baseFolder,string target){
    if(String.IsNullOrEmpty(baseFolder))return false;
    string targetFolder=NormalizedFolder(target);
    return String.IsNullOrEmpty(targetFolder)||!String.Equals(baseFolder,targetFolder,StringComparison.OrdinalIgnoreCase);
}
void CommitPastedImageHistory(PastedImageMoveState move){
    if(move==null||move.Parts==null||move.Parts.Count==0)return;
    if(!Object.ReferenceEquals(move.Tab,activeDocument)||!Object.ReferenceEquals(move.Editor,source))return;
    History.RecordChanges(move.Parts,move.BeforeCaret,move.AfterCaret,move.BeforeStart,move.BeforeLength,move.AfterStart,move.AfterLength);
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
sealed class PasteSnapshot {internal string Value,Markdown,Html,Rtf;internal MarkdownClipboard.PayloadKind MarkdownKind;internal bool HasHtml,HasRtf,Spreadsheet;internal bool Rectangle,WholeLine;}
PasteSnapshot CapturePaste(IDataObject data,bool plain){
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
    }
    if(!plain){
        snapshot.Spreadsheet=PasteSpreadsheetRange(data);
        bool hasHtml=false;string html=null;
        if(ClipboardRetry.Try(delegate{hasHtml=data.GetDataPresent(DataFormats.Html);if(hasHtml)html=data.GetData(DataFormats.Html) as string;})&&hasHtml){
            if(!String.IsNullOrEmpty(html)&&html.Length<8*1024*1024){
                snapshot.Html=html;snapshot.HasHtml=true;
            }
        }
        bool hasRtf=false;string rtf=null;
        if(ClipboardRetry.Try(delegate{hasRtf=data.GetDataPresent(DataFormats.Rtf);if(hasRtf)rtf=data.GetData(DataFormats.Rtf) as string;})&&hasRtf){
            if(!String.IsNullOrEmpty(rtf)&&rtf.Length<8*1024*1024){snapshot.Rtf=rtf;snapshot.HasRtf=true;}
        }
    }
    return snapshot;
}
static IDataObject CapturedPasteData(PasteSnapshot snapshot,bool plain){
    var data=new DataObject();
    if(snapshot.Value!=null)data.SetData(DataFormats.UnicodeText,snapshot.Value);
    if(snapshot.Markdown!=null)MarkdownClipboard.Set(data,snapshot.Markdown,snapshot.MarkdownKind);
    if(snapshot.WholeLine){var marker=new MemoryStream(1);marker.WriteByte(1);data.SetData("MSDEVLineSelect",marker,false);}
    if(!plain&&snapshot.Spreadsheet)data.SetData(PasteSpreadsheetFormat,true);
    if(!plain&&snapshot.HasHtml)data.SetData(DataFormats.Html,snapshot.Html);
    if(!plain&&snapshot.HasRtf)data.SetData(DataFormats.Rtf,snapshot.Rtf);
    return data;
}
static bool PasteSpreadsheetRange(IDataObject data){
    bool spreadsheet=false;
    bool read=ClipboardRetry.Try(delegate{spreadsheet=data.GetDataPresent("Csv")||data.GetDataPresent("Biff8")||data.GetDataPresent("Biff12")||data.GetDataPresent("Biff5")
        ||data.GetDataPresent("XML Spreadsheet")||data.GetDataPresent("DataInterchangeFormat");});
    return read&&spreadsheet;
}
static string PasteTextTable(string value){
    if(String.IsNullOrEmpty(value))return null;
    var rows=new List<List<string>>();
    var row=new List<string>();var field=new StringBuilder();bool quoted=false,fieldStart=true;
    for(int i=0;i<value.Length;i++){
        char c=value[i];
        if(quoted){
            if(c!='"'){field.Append(c);continue;}
            if(i+1<value.Length&&value[i+1]=='"'){field.Append('"');i++;continue;}
            quoted=false;
            if(i+1<value.Length&&value[i+1]!='\t'&&value[i+1]!='\r'&&value[i+1]!='\n')return null;
            continue;
        }
        if(c=='"'&&fieldStart){quoted=true;fieldStart=false;continue;}
        if(c=='\t'){row.Add(field.ToString());field.Length=0;fieldStart=true;continue;}
        if(c=='\r'||c=='\n'){
            if(c=='\r'&&i+1<value.Length&&value[i+1]=='\n')i++;
            row.Add(field.ToString());field.Length=0;rows.Add(row);row=new List<string>();fieldStart=true;continue;
        }
        fieldStart=false;
        field.Append(c);
    }
    if(quoted)return null;
    row.Add(field.ToString());rows.Add(row);
    while(rows.Count>0&&rows[rows.Count-1].Count==1&&rows[rows.Count-1][0].Length==0)rows.RemoveAt(rows.Count-1);
    if(rows.Count<2||rows.Count>1000)return null;
    int columns=rows[0].Count;
    if(columns<2||columns>64)return null;
    foreach(var line in rows)if(line.Count!=columns)return null;
    return MarkdownTableCommands.SerializeTableRows(rows.ConvertAll<string[]>(line=>line.ConvertAll<string>(PasteTableCellLiteral).ToArray()),columns);
}
static readonly char[] PasteTableLiteralChars={'\\','*','_','[',']','<','~','&',':','`','=','$'};
static string PasteTableCellLiteral(string value){
    if(value.Length==0||value.IndexOfAny(PasteTableLiteralChars)<0)return value;
    return MinimalLiteral(value,text=>FullSoftLiteral(text,false,true,true,true),true);
}
bool PasteData(IDataObject data,bool plain){
    if(data==null||!editing||documentOperationBusy)return true;
    PasteSnapshot snapshot=CapturePaste(data,plain);
    if(snapshot==null)return ShowClipboardBusy();
    PasteCaptured(snapshot,plain);
    return true;
}
void PasteCaptured(PasteSnapshot snapshot,bool plain){
    if(snapshot==null||!editing||documentOperationBusy)return;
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
    if(PasteIntoRectangle(snapshot,plain,value))return;
    if(LivePaste(CapturedPasteData(snapshot,plain),plain,value))return;
    if(value!=null){
        string text=NormalizeLineEndings(value,documentNewline);int at=source.SelectionStart;
        if(RectangleSelectionHelper.JoinsNewline(source.Document,at,source.SelectionLength,text)){ShowPasteStructureRefusal();return;}
        source.SelectedText=text;source.Select(at+text.Length,0);
    }
}
internal static string PlainPasteLiteralAt(TextDocument document,int offset,string value,bool rectangle=false){
    if(String.IsNullOrEmpty(value))return value;
    var line=document.GetLineByOffset(offset);
    var body=AnalyzePasteBody(document,line,document.GetText(line.Offset,line.Length),Math.Min(offset-line.Offset,line.Length));
    return PlainPasteLiteralAt(body,value,rectangle);
}
static string PlainPasteLiteralAt(PasteBody body,string value,bool rectangle=false){
    if(body.Block.InTable)return MinimalLiteral(value,text=>FullSoftLiteral(text,false,true,true,true),true);
    if(body.AtStart)return SoftLiteral(value);
    int newline=rectangle?-1:value.IndexOfAny(new char[]{'\r','\n'});
    return newline<0?SoftLiteral(value,false):SoftLiteral(value.Substring(0,newline),false)+SoftLiteral(value.Substring(newline));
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
        if(!box)refused=!TryPasteRowsAtOffset(rows,source.SelectionStart,true,literalRows);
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
    var slices=new List<SelectionSegment>(rectangle.Segments);
    var edits=new List<SourceEdit>();
    int caret=slices[0].StartOffset;
    double leftX=RectangleSelectionHelper.RectangleLeftX(area,rectangle);
    var guard=RectangleInsertGuard();
    for(int i=0;i<slices.Count;i++){
        var slice=slices[i];
        int at=slice.StartOffset;
        string text=rows.Length==1?rows[0]:i<rows.Length?rows[i]:"";
        int pad=0;
        if(slice.Length==0&&text.Length>0){
            var line=document.GetLineByOffset(at);
            if(at==line.EndOffset){
                int column=Double.IsNaN(leftX)||RectangleSelectionHelper.IsExactRow(area,line.LineNumber)?slice.StartVisualColumn:RectangleSelectionHelper.CornerPositionAtX(area.TextView,line,leftX).VisualColumn;
                pad=RectangleSelectionHelper.VirtualSpacePadding(area,at,column);
                if(pad>0&&!RectangleSelectionHelper.GuardInsert(guard,line,ref at,ref pad))return false;
            }
        }
        if(literalRows&&text.Length>0){
            text=PlainPasteRectangleRow(document,document.GetLineByOffset(at),at,text,slice.Length,pad);
            if(text==null)return false;
        }else if(pad>0)text=new string(' ',pad)+text;
        if(slice.Length==0){
            if(text.Length==0||!area.ReadOnlySectionProvider.CanInsert(at))continue;
            edits.Add(new SourceEdit(at,0,text));
        }else{
            var deletable=new List<ISegment>(area.ReadOnlySectionProvider.GetDeletableSegments(slice));
            if(deletable.Count==0)continue;
            for(int k=0;k<deletable.Count;k++)edits.Add(new SourceEdit(deletable[k].Offset,deletable[k].Length,k==deletable.Count-1?text:""));
        }
        if(i==0)caret=at+text.Length;
    }
    return RectangleSelectionHelper.ApplyEdits(source,edits,delegate{source.Select(caret,0);});
}
bool TryPasteRowsAtCaret(string[] rows){return TryPasteRowsAtOffset(rows,source.SelectionStart,true);}
static string PlainPasteRectangleRow(TextDocument document,DocumentLine line,int at,string value,int length=0,int pad=0){
    string padding=pad>0?new string(' ',pad):"";
    if(line==null)return padding+SoftLiteral(value);
    int end=Math.Min(line.EndOffset,at+Math.Max(0,length));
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
    bool table=MarkdownLivePreview.BlockAt(document,line).InTable;
    if(table){
        string cellText;
        return MarkdownTableCommands.TryCellInsertText(document,at,end-at,PlainPasteWithContext(document,at,end-at,value),MarkdownLivePreview.SplitCells(document.GetText(line.Offset,line.Length)),out cellText)?padding+cellText:null;
    }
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
bool TryPasteRowsAtOffset(string[] rows,int at,bool fromCaret,bool literalRows=false){
    if(source.IsReadOnly)return false;
    DocumentLine first=source.Document.GetLineByOffset(at);
    int caret;
    Func<DocumentLine,int,string,int,string> serialize=null;
    if(literalRows)serialize=delegate(DocumentLine line,int offset,string text,int pad){return PlainPasteRectangleRow(source.Document,line,offset,text,0,pad);};
    var edits=RectangleSelectionHelper.PlanCaretRows(source.TextArea,first,at-first.Offset,rows,documentNewline,RectangleInsertGuard(),out caret,fromCaret,serialize);
    if(edits==null)return false;
    return edits.Count==0||RectangleSelectionHelper.ApplyEdits(source,edits,delegate{source.Select(caret,0);});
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
    internal static int VirtualSpacePadding(TextArea area,int offset,int visualColumn){
        if(visualColumn<0)return 0;
        var line=area.Document.GetLineByOffset(offset);
        if(offset!=line.EndOffset)return 0;
        var visual=area.TextView.GetOrConstructVisualLine(line);
        if(visual.LastDocumentLine!=line)return 0;
        return Math.Max(0,visualColumn-ContentVisualLength(visual));
    }
    sealed class RowReferences:Dictionary<int,TextViewPosition> {
        internal readonly List<TextViewPosition> Slots;
        internal readonly bool Reverse;
        internal RowReferences(List<TextViewPosition> slots,bool reverse){
            Slots=slots;Reverse=reverse;
            foreach(var slot in slots)if(!ContainsKey(slot.Line))this[slot.Line]=slot;
        }
    }
    sealed class BoxAnchor {
        internal readonly double StartX,EndX;
        internal readonly RowReferences Rows;
        internal readonly HashSet<int> ExactLines;
        internal BoxAnchor(double startX,double endX,RowReferences rows,HashSet<int> exactLines){StartX=startX;EndX=endX;Rows=rows;ExactLines=exactLines;}
    }
    static List<TextViewPosition> SlotsOf(Dictionary<int,TextViewPosition> rows){
        var references=rows as RowReferences;
        if(references!=null)return new List<TextViewPosition>(references.Slots);
        var slots=new List<TextViewPosition>();
        if(rows==null)return slots;
        var lines=new List<int>(rows.Keys);lines.Sort();
        foreach(int line in lines)slots.Add(rows[line]);
        return slots;
    }
    static bool ReverseOf(Dictionary<int,TextViewPosition> rows){
        var references=rows as RowReferences;
        return references!=null&&references.Reverse;
    }
    static bool AlignedSlots(Dictionary<int,TextViewPosition> rows,int count){
        var references=rows as RowReferences;
        return references!=null&&references.Slots.Count==count;
    }
    internal static bool IsExactRow(TextArea area,int line){
        var box=area.Selection as RectangleSelection;
        BoxAnchor anchor;
        return box!=null&&boxAnchors.TryGetValue(box,out anchor)&&anchor.ExactLines!=null&&anchor.ExactLines.Contains(line);
    }
    internal static Dictionary<int,TextViewPosition> CaptureRowReferences(TextArea area,RectangleSelection box){
        var slots=new List<TextViewPosition>();
        if(box==null)return new RowReferences(slots,false);
        BoxAnchor anchor;
        if(boxAnchors.TryGetValue(box,out anchor)&&anchor.Rows!=null)return new RowReferences(new List<TextViewPosition>(anchor.Rows.Slots),anchor.Rows.Reverse);
        foreach(var slice in box.Segments){
            var location=area.Document.GetLocation(slice.StartOffset);
            bool atEnd=location.Line==box.StartPosition.Line?box.StartPosition.IsAtEndOfLine:
                location.Line==box.EndPosition.Line&&box.EndPosition.IsAtEndOfLine;
            slots.Add(new TextViewPosition(location,slice.StartVisualColumn){IsAtEndOfLine=atEnd});
        }
        return new RowReferences(slots,box.StartPosition.Line>box.EndPosition.Line);
    }
    static int SlotRow(VisualLine visual,TextViewPosition slot){
        int column,padding;
        return Math.Max(0,visual.TextLines.IndexOf(CornerRow(visual,slot,out column,out padding)));
    }
    static int CompareSlots(TextArea area,TextViewPosition a,TextViewPosition b){
        if(a.Line!=b.Line)return a.Line.CompareTo(b.Line);
        if(a.Line<1||a.Line>area.Document.LineCount)return 0;
        var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(a.Line));
        return visual.TextLines.Count<2?0:SlotRow(visual,a).CompareTo(SlotRow(visual,b));
    }
    static bool HasWrappedRowReference(TextArea area,Dictionary<int,TextViewPosition> rows){
        if(rows==null)return false;
        var document=area.Document;int previous=0;
        foreach(var slot in SlotsOf(rows)){
            if(slot.Line<1||slot.Line>document.LineCount)continue;
            if(slot.Line==previous)return true;
            previous=slot.Line;
            var visual=area.TextView.GetOrConstructVisualLine(document.GetLineByNumber(slot.Line));
            if(visual.TextLines.Count>=2&&SlotRow(visual,slot)!=0)return true;
        }
        return false;
    }
    internal static Dictionary<int,TextViewPosition> MapRowReferences(TextArea area,List<SourceEdit> edits,List<SelectionSegment> slices,Dictionary<int,TextViewPosition> before){
        var document=area.Document;
        bool aligned=AlignedSlots(before,slices.Count);
        var prior=aligned?((RowReferences)before).Slots:null;
        var slots=new List<TextViewPosition>();
        int k=0,delta=0;
        for(int i=0;i<slices.Count;i++){
            int offset=slices[i].StartOffset;
            while(k<edits.Count&&edits[k].Offset<=offset&&edits[k].Offset+edits[k].Length<=offset){delta+=edits[k].Text.Length-edits[k].Length;k++;}
            int mapped=k<edits.Count&&edits[k].Offset<=offset?edits[k].Offset+delta:offset+delta;
            mapped=Math.Max(0,Math.Min(document.TextLength,mapped));
            var line=document.GetLineByOffset(mapped);
            var visual=area.TextView.GetOrConstructVisualLine(line);
            int column=visual.GetVisualColumn(mapped-visual.FirstDocumentLine.Offset);
            TextViewPosition old;
            bool atEnd=aligned?prior[i].IsAtEndOfLine:before!=null&&before.TryGetValue(line.LineNumber,out old)&&old.IsAtEndOfLine;
            slots.Add(new TextViewPosition(document.GetLocation(mapped),column){IsAtEndOfLine=atEnd});
        }
        return new RowReferences(slots,ReverseOf(before));
    }
    internal static void AssignBox(TextArea area,RectangleSelection rebuilt){
        var current=area.Selection as RectangleSelection;
        if(current!=null&&current.Equals(rebuilt)){
            var a=new List<SelectionSegment>(current.Segments);var b=new List<SelectionSegment>(rebuilt.Segments);
            bool same=a.Count==b.Count;
            for(int i=0;same&&i<a.Count;i++)
                same=a[i].StartOffset==b[i].StartOffset&&a[i].EndOffset==b[i].EndOffset&&a[i].StartVisualColumn==b[i].StartVisualColumn&&a[i].EndVisualColumn==b[i].EndVisualColumn;
            if(!same)area.ClearSelection();
        }
        area.Selection=rebuilt;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RectangleSelection,BoxAnchor> boxAnchors=
        new System.Runtime.CompilerServices.ConditionalWeakTable<RectangleSelection,BoxAnchor>();
    static int PhysicalEndVisualColumn(VisualLine visual){
        int content=ContentVisualLength(visual);
        int stop=visual.GetNextCaretPosition(content+1,System.Windows.Documents.LogicalDirection.Backward,CaretPositioningMode.Normal,false);
        return stop>=0&&stop<=content?stop:content;
    }
    static bool IsFillerSnapped(ICSharpCode.AvalonEdit.Rendering.TextView view,TextViewPosition position){
        if(position.Line<1||position.Line>view.Document.LineCount)return false;
        var visual=view.GetOrConstructVisualLine(view.Document.GetLineByNumber(position.Line));
        int content=ContentVisualLength(visual);
        return visual.LastDocumentLine.LineNumber==position.Line&&content<visual.VisualLength&&position.VisualColumn>content;
    }
    static TextLine CornerRow(VisualLine visual,TextViewPosition position,out int column,out int padding){
        int content=ContentVisualLength(visual);
        var last=visual.LastDocumentLine;
        padding=position.Line==last.LineNumber&&position.Column>last.Length?Math.Max(0,position.VisualColumn-content):0;
        column=padding>0?content:Math.Min(content,visual.ValidateVisualColumn(position,true));
        return visual.GetTextLine(column,position.IsAtEndOfLine);
    }
    internal static double CornerX(ICSharpCode.AvalonEdit.Rendering.TextView view, TextViewPosition position){
        var visual=view.GetOrConstructVisualLine(view.Document.GetLineByNumber(position.Line));
        int column,padding;var row=CornerRow(visual,position,out column,out padding);
        return visual.GetTextLineVisualXPosition(row,column)+padding*view.WideSpaceWidth;
    }
    static TextViewPosition PositionOnRow(ICSharpCode.AvalonEdit.Rendering.TextView view,DocumentLine line,VisualLine visual,TextLine row,double x,bool allowVirtualSpace=true){
        int content=ContentVisualLength(visual);
        int start=visual.GetTextLineVisualStartColumn(row),end=Math.Min(content,start+row.Length);
        bool lastRow=end==content&&visual.LastDocumentLine==line;
        int maxColumn=allowVirtualSpace||!lastRow?end:PhysicalEndVisualColumn(visual);
        int column=Math.Max(start,Math.Min(maxColumn,visual.GetVisualColumn(row,x,false)));
        if(allowVirtualSpace&&lastRow&&view.WideSpaceWidth>0){
            double right=visual.GetTextLineVisualXPosition(row,content);
            if(x>right)column=content+(int)Math.Round((x-right)/view.WideSpaceWidth,MidpointRounding.AwayFromZero);
        }
        int physical=Math.Min(column,content);
        int at=visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(physical);
        int documentColumn=1+Math.Max(0,Math.Min(line.Length,at-line.Offset));
        return new TextViewPosition(line.LineNumber,documentColumn){VisualColumn=column,IsAtEndOfLine=physical==end&&physical>start};
    }
    internal static TextViewPosition CornerPositionAtX(ICSharpCode.AvalonEdit.Rendering.TextView view, DocumentLine line, double x){
        return CornerOnVisual(view,line,x,view.GetOrConstructVisualLine(line));
    }
    static TextViewPosition CornerOnVisual(ICSharpCode.AvalonEdit.Rendering.TextView view,DocumentLine line,double x,VisualLine visual){
        var reference=new TextViewPosition(line.LineNumber,line.Length+1);
        var area=((IServiceProvider)view).GetService(typeof(TextArea)) as TextArea;
        if(area!=null){
            var rectangle=area.Selection as RectangleSelection;
            if(rectangle!=null&&rectangle.EndPosition.Line==line.LineNumber)reference=rectangle.EndPosition;
            else if(rectangle!=null&&rectangle.StartPosition.Line==line.LineNumber)reference=rectangle.StartPosition;
            else if(!view.Document.IsInUpdate&&area.Caret.Line==line.LineNumber)reference=area.Caret.Position;
        }
        int column,padding;var row=CornerRow(visual,reference,out column,out padding);
        return PositionOnRow(view,line,visual,row,x);
    }
    internal static bool TryGetBoxAnchors(TextArea area,RectangleSelection rectangle,out double startX,out double endX,out bool explicitAnchor){
        startX=Double.NaN;endX=Double.NaN;explicitAnchor=false;
        if(rectangle==null)return false;
        BoxAnchor anchor;
        if(boxAnchors.TryGetValue(rectangle,out anchor)){
            startX=anchor.StartX;endX=anchor.EndX;explicitAnchor=true;return true;
        }
        try{
            var view=area.TextView;
            bool startSnapped=IsFillerSnapped(view,rectangle.StartPosition);
            bool endSnapped=IsFillerSnapped(view,rectangle.EndPosition);
            if(!startSnapped&&endSnapped){
                startX=endX=CornerX(view,rectangle.StartPosition);return true;
            }
            if(startSnapped&&!endSnapped){
                startX=endX=CornerX(view,rectangle.EndPosition);return true;
            }
            startX=CornerX(view,rectangle.StartPosition);
            endX=CornerX(view,rectangle.EndPosition);
            return true;
        }catch(InvalidOperationException){return false;}
    }
    internal static int RectangleVirtualPad(TextArea area,SelectionSegment slice,double leftX){
        var line=area.Document.GetLineByOffset(slice.StartOffset);
        if(slice.StartOffset!=line.EndOffset)return 0;
        return VisibleRectanglePad(area,slice,leftX,area.TextView.GetOrConstructVisualLine(line));
    }
    internal static int VisibleRectanglePad(TextArea area,SelectionSegment slice,double leftX,VisualLine visual){
        var line=visual.LastDocumentLine;
        if(slice.StartOffset!=line.EndOffset)return 0;
        int content=ContentVisualLength(visual);
        int column=content>=visual.VisualLength||Double.IsNaN(leftX)||IsExactRow(area,line.LineNumber)?slice.StartVisualColumn:CornerOnVisual(area.TextView,line,leftX,visual).VisualColumn;
        return Math.Max(0,column-content);
    }
    internal static double RectangleLeftX(TextArea area,RectangleSelection rectangle){
        double startX,endX;bool explicitAnchor;
        if(!TryGetBoxAnchors(area,rectangle,out startX,out endX,out explicitAnchor))return Double.NaN;
        return Math.Min(startX,endX);
    }
    internal static string PadToSlice(TextArea area,SelectionSegment slice,string text,double leftX=Double.NaN){
        int pad=RectangleVirtualPad(area,slice,leftX);
        return pad>0?new string(' ',pad)+text:text;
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
        int startColumn=firstVisual.GetVisualColumn(column);
        bool atEnd=false;
        if(fromCaret&&area.Caret.Offset==start){
            var position=area.Caret.Position;
            if(position.VisualColumn>=0&&firstVisual.GetRelativeOffset(position.VisualColumn)==column){
                startColumn=position.VisualColumn;atEnd=position.IsAtEndOfLine;
            }
        }
        var origin=new TextViewPosition(document.GetLocation(start),startColumn){IsAtEndOfLine=atEnd};
        int physical,paddingColumns;var startRow=CornerRow(firstVisual,origin,out physical,out paddingColumns);
        startColumn=physical+paddingColumns;
        int wrapRow=firstVisual.TextLines.IndexOf(startRow);
        double x=CornerX(view,origin);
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
            int at=start,visualColumn=startColumn;
            if(i!=0){
                var visual=CaretPasteVisualLine(area,line);
                if(visual==null)return null;
                var row=visual.TextLines[Math.Min(wrapRow,visual.TextLines.Count-1)];
                var position=PositionOnRow(view,line,visual,row,x);
                visualColumn=position.VisualColumn;at=line.Offset+position.Column-1;
                if(visual.LastDocumentLine!=line&&visual.GetRelativeOffset(visualColumn)>line.Length)return null;
            }
            int pad=text.Length>0?VirtualSpacePadding(area,at,visualColumn):0;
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
        var document=area.Document;var options=area.Options;
        var edits=new List<SourceEdit>();
        bool empty=!wholeRows;
        if(empty)foreach(var slice in slices)if(slice.Length!=0||slice.StartVisualColumn!=slice.EndVisualColumn){empty=false;break;}
        zeroWidth=empty;
        double leftX=empty?RectangleLeftX(area,area.Selection as RectangleSelection):Double.NaN;
        DocumentLine lastIndentedLine=null;
        for(int i=0;i<slices.Count;i++){
            var slice=slices[i];var line=document.GetLineByOffset(slice.StartOffset);
            if(!empty){
                if(i==slices.Count-1&&slice.EndOffset==line.Offset)break;
                if(line==lastIndentedLine)continue;
                lastIndentedLine=line;
            }
            int at=empty?slice.StartOffset:line.Offset;
            int pad=empty?RectangleVirtualPad(area,slice,leftX):0;
            if(!shift){
                if(!area.ReadOnlySectionProvider.CanInsert(at))continue;
                string indent=empty?new string(' ',pad)+options.GetIndentationString(IndentColumn(area,slice,line,pad)+1):options.IndentationString;
                edits.Add(new SourceEdit(at,0,indent));
            }else{
                ISegment indent;
                if(empty){
                    if(pad>0)continue;
                    int floor=i>0?Math.Max(line.Offset,slices[i-1].StartOffset):line.Offset;
                    int start=at;
                    while(start>floor&&at-start<options.IndentationSize&&document.GetCharAt(start-1)==' ')start--;
                    if(start==at&&start>floor&&document.GetCharAt(start-1)=='\t')start--;
                    if(start==at)continue;
                    indent=new SelectionSegment(start,at);
                }else indent=TextUtilities.GetSingleIndentationSegment(document,at,options.IndentationSize);
                if(indent.Length==0)continue;
                foreach(var writable in area.ReadOnlySectionProvider.GetDeletableSegments(indent)){
                    if(writable.Length>0)edits.Add(new SourceEdit(writable.Offset,writable.Length,""));
                    break;
                }
            }
        }
        return edits;
    }
    static int IndentColumn(TextArea area,SelectionSegment slice,DocumentLine line,int pad){
        var visual=area.TextView.GetOrConstructVisualLine(line);
        int content=ContentVisualLength(visual);
        if(pad>0)return content+pad;
        int column=slice.StartVisualColumn;
        return column>=0&&column<=content?column:visual.GetVisualColumn(slice.StartOffset-visual.FirstDocumentLine.Offset);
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
    struct PostEditRow {
        internal int Offset;
        internal bool Edited,AtEnd;
    }
    internal static RectangleSelection BuildAnchoredRectangle(TextArea area,int startLine,int endLine,double startX,double endX,Dictionary<int,TextViewPosition> rowReferences){
        bool reverse=startLine>endLine||startLine==endLine&&ReverseOf(rowReferences);
        return BuildSlotRectangle(area,startLine,endLine,startX,endX,SlotsOf(rowReferences),reverse,null);
    }
    static int[] SlotRows(VisualLine visual,List<TextViewPosition> slots,List<int> indices){
        var rows=new int[indices.Count];
        for(int j=0;j<rows.Length;j++)rows[j]=SlotRow(visual,slots[indices[j]]);
        return rows;
    }
    static RectangleSelection BuildSlotRectangle(TextArea area,int startLine,int endLine,double startX,double endX,List<TextViewPosition> slots,bool reverse,List<bool> exact){
        var view=area.TextView;var document=area.Document;
        int firstLine=Math.Min(startLine,endLine),lastLine=Math.Max(startLine,endLine);
        double leftX=Math.Min(startX,endX),rightX=Math.Max(startX,endX);
        bool zeroX=Math.Abs(rightX-leftX)<1e-6;
        var byLine=new Dictionary<int,List<int>>();
        for(int i=0;i<slots.Count;i++){
            int number=slots[i].Line;
            if(number<firstLine||number>lastLine)continue;
            List<int> indices;
            if(!byLine.TryGetValue(number,out indices))byLine[number]=indices=new List<int>();
            indices.Add(i);
        }
        int anchorRow=0;
        List<int> anchorSlots;
        if(byLine.TryGetValue(startLine,out anchorSlots)){
            var anchorRows=SlotRows(view.GetOrConstructVisualLine(document.GetLineByNumber(startLine)),slots,anchorSlots);
            anchorRow=anchorRows[0];
            foreach(int candidate in anchorRows)anchorRow=reverse?Math.Max(anchorRow,candidate):Math.Min(anchorRow,candidate);
        }
        var lefts=new List<TextViewPosition>();var rights=new List<TextViewPosition>();
        var exactLines=exact==null?null:new HashSet<int>();
        for(int number=firstLine;number<=lastLine;number++){
            var line=document.GetLineByNumber(number);
            var visual=view.GetOrConstructVisualLine(line);
            bool allowVirtual=ContentVisualLength(visual)>=visual.VisualLength;
            int added=lefts.Count;
            List<int> indices;
            if(byLine.TryGetValue(number,out indices)){
                var rows=SlotRows(visual,slots,indices);
                var order=new List<int>(indices.Count);
                for(int j=0;j<indices.Count;j++)order.Add(j);
                order.Sort(delegate(int a,int b){int c=rows[a].CompareTo(rows[b]);return c!=0?c:a.CompareTo(b);});
                foreach(int j in order){
                    int index=indices[j];
                    TextViewPosition left,right;
                    if(exact!=null&&exact[index]){left=right=slots[index];exactLines.Add(number);}
                    else{
                        var row=visual.TextLines[Math.Min(rows[j],visual.TextLines.Count-1)];
                        left=PositionOnRow(view,line,visual,row,leftX,allowVirtual);
                        right=zeroX?left:PositionOnRow(view,line,visual,row,rightX,allowVirtual);
                    }
                    if(lefts.Count>added){
                        var previous=lefts[lefts.Count-1];
                        if(previous.VisualColumn==left.VisualColumn&&document.GetOffset(previous.Location)==document.GetOffset(left.Location))continue;
                    }
                    lefts.Add(left);rights.Add(right);
                }
            }
            if(lefts.Count==added){
                var row=visual.TextLines[Math.Min(anchorRow,visual.TextLines.Count-1)];
                var left=PositionOnRow(view,line,visual,row,leftX,allowVirtual);
                lefts.Add(left);rights.Add(zeroX?left:PositionOnRow(view,line,visual,row,rightX,allowVirtual));
            }
        }
        return FinishRectangle(area,lefts,rights,startX,endX,reverse,exactLines);
    }
    static RectangleSelection FinishRectangle(TextArea area,List<TextViewPosition> leftPositions,List<TextViewPosition> rightPositions,double startX,double endX,bool reverse,HashSet<int> exactLines){
        var document=area.Document;int count=leftPositions.Count;
        int startIndex=reverse?count-1:0,endIndex=reverse?0:count-1;
        var startCorner=startX<=endX?leftPositions[startIndex]:rightPositions[startIndex];
        var endCorner=startX<=endX?rightPositions[endIndex]:leftPositions[endIndex];
        var built=new RectangleSelection(area,startCorner,endCorner);
        var slices=(IList<SelectionSegment>)built.Segments;
        if(slices.Count!=count)slices.Clear();
        for(int i=0;i<count;i++){
            int startOffset=document.GetOffset(leftPositions[i].Location),startCol=leftPositions[i].VisualColumn;
            int endOffset=document.GetOffset(rightPositions[i].Location),endCol=rightPositions[i].VisualColumn;
            if(i==slices.Count)slices.Add(new SelectionSegment(startOffset,startCol,endOffset,endCol));
            else{
                var slice=slices[i];
                if(slice.StartOffset!=startOffset||slice.EndOffset!=endOffset||slice.StartVisualColumn!=startCol||slice.EndVisualColumn!=endCol)
                    slices[i]=new SelectionSegment(startOffset,startCol,endOffset,endCol);
            }
        }
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var type=typeof(RectangleSelection);
        if(slices.Count>0){
            type.GetField("topLeftOffset",flags).SetValue(built,slices[0].StartOffset);
            type.GetField("bottomRightOffset",flags).SetValue(built,slices[slices.Count-1].EndOffset);
        }
        type.GetField("startXPos",flags).SetValue(built,startX);
        type.GetField("endXPos",flags).SetValue(built,endX);
        boxAnchors.Add(built,new BoxAnchor(startX,endX,new RowReferences(new List<TextViewPosition>(leftPositions),reverse),exactLines));
        return built;
    }
    static TextViewPosition ExactPosition(TextArea area,int offset,bool atEnd){
        var location=area.Document.GetLocation(offset);
        var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(location.Line));
        return new TextViewPosition(location,visual.GetVisualColumn(offset-visual.FirstDocumentLine.Offset)){IsAtEndOfLine=atEnd};
    }
    static RectangleSelection BuildZeroWidthRectangle(TextArea area,List<PostEditRow> rows,bool reverse,double fallbackX){
        var view=area.TextView;var document=area.Document;
        var slots=new List<TextViewPosition>();var exact=new List<bool>();
        double targetX=Double.PositiveInfinity;
        int firstLine=0,lastLine=0;
        for(int i=0;i<rows.Count;i++){
            var post=rows[i];
            var position=post.Edited?ExactPosition(area,post.Offset,post.AtEnd):new TextViewPosition(document.GetLocation(post.Offset)){IsAtEndOfLine=post.AtEnd};
            slots.Add(position);exact.Add(post.Edited);
            if(i==0)firstLine=position.Line;
            lastLine=position.Line;
            if(post.Edited)targetX=Math.Min(targetX,CornerX(view,position));
        }
        if(Double.IsInfinity(targetX))targetX=Double.IsNaN(fallbackX)?0:fallbackX;
        return BuildSlotRectangle(area,reverse?lastLine:firstLine,reverse?firstLine:lastLine,targetX,targetX,slots,reverse,exact);
    }
    internal static RectangleSelection BuildZeroWidthAfterTab(TextArea area,List<SourceEdit> edits,List<SelectionSegment> slices,Dictionary<int,TextViewPosition> before,int startLine,int endLine,double fallbackX){
        var document=area.Document;
        bool aligned=AlignedSlots(before,slices.Count);
        var prior=aligned?((RowReferences)before).Slots:null;
        var rows=new List<PostEditRow>();
        int e=0,previous=-1;
        for(int i=0;i<slices.Count;i++){
            int offset=slices[i].StartOffset;bool edited=false;
            for(;e<edits.Count&&edits[e].Offset+edits[e].Length<=offset;e++)if(edits[e].Offset+edits[e].Length>previous)edited=true;
            int mapped=Math.Max(0,Math.Min(document.TextLength,MapTabCorner(edits,offset)));
            TextViewPosition old;
            bool atEnd=aligned?prior[i].IsAtEndOfLine:before!=null&&before.TryGetValue(document.GetLineByOffset(mapped).LineNumber,out old)&&old.IsAtEndOfLine;
            rows.Add(new PostEditRow{Offset=mapped,Edited=edited,AtEnd=atEnd});
            previous=offset;
        }
        return BuildZeroWidthRectangle(area,rows,startLine>endLine||startLine==endLine&&ReverseOf(before),fallbackX);
    }
    static List<TextViewPosition> WalkSlots(TextArea area,RectangleSelection box,Dictionary<int,TextViewPosition> rowReferences,TextViewPosition caret,out bool reverse){
        var prior=SlotsOf(rowReferences);
        bool priorReverse=ReverseOf(rowReferences);
        int startLine=box.StartPosition.Line,index=-1;
        for(int i=0;i<prior.Count;i++)if(prior[i].Line==startLine&&(index<0||priorReverse))index=i;
        var start=index<0?box.StartPosition:prior[index];
        int direction=CompareSlots(area,caret,start);
        reverse=direction<0;
        var slots=new List<TextViewPosition>();
        if(direction==0){slots.Add(start);return slots;}
        slots.Add(direction>0?start:caret);
        foreach(var slot in prior)
            if(CompareSlots(area,slot,start)*direction>0&&CompareSlots(area,slot,caret)*direction<0)slots.Add(slot);
        slots.Add(direction>0?caret:start);
        return slots;
    }
    internal static void NormalizeBoxAfterCommand(TextArea area,double preservedStartX,double preservedEndX,bool vertical,bool hadExplicitAnchor,Dictionary<int,TextViewPosition> rowReferences){
        var box=area.Selection as RectangleSelection;
        if(box==null||Double.IsNaN(preservedStartX))return;
        var view=area.TextView;
        bool walkReverse;
        var slots=WalkSlots(area,box,rowReferences,area.Caret.Position,out walkReverse);
        bool reverse=box.StartPosition.Line!=box.EndPosition.Line?box.StartPosition.Line>box.EndPosition.Line:walkReverse;
        bool snapped=IsFillerSnapped(view,box.StartPosition)||IsFillerSnapped(view,box.EndPosition);
        if(!snapped&&!(vertical&&hadExplicitAnchor)&&!HasWrappedRowReference(area,new RowReferences(slots,reverse)))return;
        double endX=vertical?preservedEndX:(IsFillerSnapped(view,box.EndPosition)?preservedStartX:CornerX(view,box.EndPosition));
        if(Double.IsNaN(endX))endX=preservedStartX;
        var rebuilt=BuildSlotRectangle(area,box.StartPosition.Line,box.EndPosition.Line,preservedStartX,endX,slots,reverse,null);
        AssignBox(area,rebuilt);
        area.Caret.Position=rebuilt.EndPosition;
        area.Caret.DesiredXPos=endX;
    }
    internal static bool TryHitPointerPosition(TextArea area,double x,double y,out TextViewPosition position){
        position=new TextViewPosition();
        if(Double.IsNaN(x)||Double.IsNaN(y))return false;
        var view=area.TextView;
        var visual=view.GetVisualLineFromVisualTop(y);
        if(visual==null)return false;
        var row=visual.GetTextLineByVisualYPosition(y);
        var line=visual.FirstDocumentLine;
        position=PositionOnRow(view,line,visual,row,x);
        int physical=Math.Min(position.VisualColumn,ContentVisualLength(visual));
        var owner=area.Document.GetLineByOffset(line.Offset+visual.GetRelativeOffset(physical));
        if(owner!=line)position=PositionOnRow(view,owner,visual,row,x);
        return true;
    }
    internal static bool TryGetStartAnchor(TextArea area,RectangleSelection box,out double startX,out Dictionary<int,TextViewPosition> rows){
        startX=Double.NaN;rows=null;
        if(box==null)return false;
        double endX;bool explicitAnchor;
        if(!TryGetBoxAnchors(area,box,out startX,out endX,out explicitAnchor)){
            try{startX=CornerX(area.TextView,box.StartPosition);}catch(InvalidOperationException){return false;}
        }
        rows=CaptureRowReferences(area,box);
        return !Double.IsNaN(startX);
    }
    static TextViewPosition RowStart(TextArea area,VisualLine visual,int index){
        int column=visual.GetTextLineVisualStartColumn(visual.TextLines[index]);
        return new TextViewPosition(area.Document.GetLocation(visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(column)),column);
    }
    static bool AddRowsBetween(TextArea area,TextViewPosition from,TextViewPosition to,List<TextViewPosition> slots){
        var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(from.Line));
        int a=SlotRow(visual,from),b=SlotRow(visual,to);
        for(int r=Math.Min(a,b);r<=Math.Max(a,b);r++)slots.Add(r==a?from:r==b?to:RowStart(area,visual,r));
        return b<a;
    }
    internal static void NormalizeBoxAfterMouse(TextArea area,double mouseStartX,double mouseEndX,double mouseEndY,Dictionary<int,TextViewPosition> rowReferences,int anchorStartLine=0){
        var box=area.Selection as RectangleSelection;
        if(box==null||Double.IsNaN(mouseStartX)||Double.IsNaN(mouseEndX))return;
        var view=area.TextView;
        var prior=SlotsOf(rowReferences);
        bool reverse=ReverseOf(rowReferences);
        int startLine=anchorStartLine>0&&anchorStartLine<=area.Document.LineCount?anchorStartLine:box.StartPosition.Line;
        int endLine=box.EndPosition.Line,index=-1;
        for(int i=0;i<prior.Count;i++)if(prior[i].Line==startLine&&(index<0||reverse))index=i;
        var slots=prior;
        TextViewPosition hit;
        if(TryHitPointerPosition(area,mouseEndX,mouseEndY,out hit)){
            endLine=hit.Line;
            slots=new List<TextViewPosition>();
            if(hit.Line==startLine&&index>=0)reverse=AddRowsBetween(area,prior[index],hit,slots);
            else{
                reverse=startLine>hit.Line;
                int low=Math.Min(startLine,hit.Line),high=Math.Max(startLine,hit.Line);
                if(reverse)slots.Add(hit);else if(index>=0)slots.Add(prior[index]);
                foreach(var slot in prior)if(slot.Line>low&&slot.Line<high)slots.Add(slot);
                if(!reverse)slots.Add(hit);else if(index>=0)slots.Add(prior[index]);
            }
        }else if(startLine!=endLine)reverse=startLine>endLine;
        if(startLine==box.StartPosition.Line&&!IsFillerSnapped(view,box.StartPosition)&&!IsFillerSnapped(view,box.EndPosition)&&!HasWrappedRowReference(area,new RowReferences(slots,reverse)))return;
        var rebuilt=BuildSlotRectangle(area,startLine,endLine,mouseStartX,mouseEndX,slots,reverse,null);
        AssignBox(area,rebuilt);
        area.Caret.Position=rebuilt.EndPosition;
        area.Caret.DesiredXPos=mouseEndX;
    }
    internal static bool ApplyTextEdit(SourceEditor editor,RectangleSelection box,string text,bool backward,bool word,bool selectionOnly=false,bool dryRun=false){
        var area=editor.TextArea;var document=area.Document;
        var edits=new List<SourceEdit>();
        bool newline=text=="\r"||text=="\n"||text=="\r\n";
        string[] rows=newline?null:SplitRows(text);
        int index=0,delta=0;
        var postRows=new List<PostEditRow>();
        bool zeroWidth=box.Length==0;
        double leftX=RectangleLeftX(area,box);
        var references=CaptureRowReferences(area,box);
        var sliceList=new List<SelectionSegment>(box.Segments);
        bool aligned=AlignedSlots(references,sliceList.Count);
        var slots=aligned?((RowReferences)references).Slots:null;
        foreach(var slice in sliceList){
            int at=slice.StartOffset,end=slice.EndOffset;
            var row=document.GetLineByOffset(at);
            string value=newline?(index==0?NewlineConverter.ForLine(document,row,NewlineConverter.DefaultNewline):string.Empty):
                rows.Length==1?rows[0]:index<rows.Length?rows[index]:string.Empty;
            if(at==end&&zeroWidth&&text.Length==0&&!selectionOnly){
                if(RectangleVirtualPad(area,slice,leftX)==0){
                    var visual=area.TextView.GetOrConstructVisualLine(row);
                    int column=slice.StartVisualColumn>=0?slice.StartVisualColumn:visual.GetVisualColumn(at-visual.FirstDocumentLine.Offset);
                    int next=visual.GetNextCaretPosition(column,backward?LogicalDirection.Backward:LogicalDirection.Forward,
                        word?CaretPositioningMode.WordStart:CaretPositioningMode.Normal,false);
                    if(next>=0){
                        int step=visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(next);
                        if(step>=row.Offset&&step<=row.EndOffset){
                            at=Math.Min(at,step);end=Math.Max(end,step);
                        }
                    }
                }
            }else if(at==end&&value.Length>0)value=PadToSlice(area,slice,value,leftX);
            if(at!=end){
                bool writable=false;
                foreach(var part in area.ReadOnlySectionProvider.GetDeletableSegments(new SelectionSegment(at,end)))
                    if(part.Offset==at&&part.Length==end-at){writable=true;break;}
                if(!writable)return false;
            }else if(value.Length>0&&!area.ReadOnlySectionProvider.CanInsert(at))return false;
            bool edited=at!=end||value.Length>0;
            if(edited)edits.Add(new SourceEdit(at,end-at,value));
            TextViewPosition reference;
            bool atEnd=aligned?slots[index].IsAtEndOfLine:references.TryGetValue(row.LineNumber,out reference)?reference.IsAtEndOfLine:
                row.LineNumber==box.StartPosition.Line?box.StartPosition.IsAtEndOfLine:
                row.LineNumber==box.EndPosition.Line&&box.EndPosition.IsAtEndOfLine;
            postRows.Add(new PostEditRow{Offset=at+delta+value.Length,Edited=edited,AtEnd=atEnd});
            index++;
            delta+=value.Length-(end-at);
        }
        if(edits.Count==0)return true;
        if(dryRun)return EditsOrdered(edits)&&!JoinsNewline(document,edits)&&!(editor.RectangleEditSession!=null&&editor.RectangleEditSession.StructureGate(edits));
        bool reverse=box.StartPosition.Line>box.EndPosition.Line||box.StartPosition.Line==box.EndPosition.Line&&ReverseOf(references);
        Action resume=text.Length>0?editor.ContinueRectangleIme(box):null;
        bool applied=ApplyEdits(editor,edits,delegate{
            int first=postRows[0].Offset;
            if(newline||rows.Length>1||first==postRows[postRows.Count-1].Offset){editor.Select(first,0);return;}
            var nextBox=BuildZeroWidthRectangle(area,postRows,reverse,leftX);
            AssignBox(area,nextBox);
            area.Caret.Position=nextBox.EndPosition;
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
