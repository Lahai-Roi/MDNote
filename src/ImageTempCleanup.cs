using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Diagnostics;using System.Runtime.InteropServices;using System.Threading;using System.Threading.Tasks;using System.Windows;using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using CleanupSource=System.Collections.Generic.KeyValuePair<string,ICSharpCode.AvalonEdit.Document.ITextSource>;
namespace MDNote {
static class ImageTempCleanup {
#if PROBES
    internal static Action<List<string>> RecycleOverride;
#endif
    const int StaleDays=7,DelaySeconds=20;
    const long ReadCap=50L*1024*1024,ItemCap=64L*1024*1024;
    static readonly string[] pictureExtensions=new string[]{".png",".jpg",".jpeg",".gif",".bmp",".webp",".tif",".tiff",".ico",".svg",".jfif"};
    static bool scheduled;
    internal static void ScheduleOnce(){
        try{
            if(scheduled)return;
            if(!RecoveryStore.Enabled||Program.IsSelfTest)return;
#if PROBES
            if(MainWindow.ImageTempFolderOverride!=null)return;
#endif
            scheduled=true;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(DelaySeconds)};
            timer.Tick+=delegate{timer.Stop();RunOnUiThread();};
            timer.Start();
        }catch(Exception){}
    }
    static void RunOnUiThread(){
        try{
            if(OtherInstanceRunning())return;
            string folder=MainWindow.TempFolderForCleanup();
            if(String.IsNullOrEmpty(folder))return;
            var openSnapshots=new List<CleanupSource>();
            var openTexts=new List<string>();
            if(!CollectOpen(openSnapshots,openTexts))return;
            Dispatcher ui=Dispatcher.CurrentDispatcher;
            Task.Run(delegate{try{Sweep(folder,openSnapshots,openTexts,ui);}catch(Exception){}});
        }catch(Exception){}
    }
    static bool CollectOpen(List<CleanupSource> openSnapshots,List<string> openTexts){
        var application=Application.Current;
        if(application==null)return false;
        foreach(Window window in application.Windows){
            var editor=window as MainWindow;
            if(editor!=null)editor.AddOpenDocumentTexts(openSnapshots,openTexts);
        }
        return true;
    }
    static List<string> SpareReopened(List<string> doomed,Dispatcher ui){
        var freshSnapshots=new List<CleanupSource>();
        var freshTexts=new List<string>();
        bool collected=false;
        try{ui.Invoke(DispatcherPriority.Background,TimeSpan.FromSeconds(10),new Action(delegate{collected=CollectOpen(freshSnapshots,freshTexts);}));}catch(Exception){return new List<string>();}
        if(!collected)return new List<string>();
        var doomedVariants=new List<string[]>();
        foreach(string file in doomed)doomedVariants.Add(NameVariants(Path.GetFileName(file)));
        var spared=new bool[doomed.Count];
        if(MarkOpen(freshSnapshots,freshTexts,doomed,doomedVariants,spared))return new List<string>();
        var still=new List<string>();
        for(int i=0;i<doomed.Count;i++)if(!spared[i])still.Add(doomed[i]);
        return still;
    }
#if PROBES
    internal static void RunProbeCleanup(MainWindow window,string folder){
        if(window==null||String.IsNullOrEmpty(folder))return;
        var openSnapshots=new List<CleanupSource>();
        var openTexts=new List<string>();
        window.AddOpenDocumentTexts(openSnapshots,openTexts);
        Sweep(folder,openSnapshots,openTexts,null);
    }
#endif
    static bool OtherInstanceRunning(){
        try{
            using(Process me=Process.GetCurrentProcess()){
                Process[] all=Process.GetProcessesByName(me.ProcessName);
                bool others=all.Length>1;
                foreach(Process one in all)one.Dispose();
                return others;
            }
        }catch(Exception){return true;}
    }
    static bool IsPicture(string name){
        string extension=Path.GetExtension(name);
        if(String.IsNullOrEmpty(extension))return false;
        foreach(string known in pictureExtensions)if(String.Equals(extension,known,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    static string[] NameVariants(string name){
        var result=new List<string>();
        result.Add(name);
        string[] others=new string[]{
            name.Replace("%","%25").Replace("#","%23").Replace("?","%3F").Replace("(","%28").Replace(")","%29").Replace(" ","%20"),
            name.Replace(" ","%20"),
            Uri.EscapeDataString(name)};
        foreach(string other in others)if(!result.Contains(other))result.Add(other);
        for(int i=result.Count-1;i>=0;i--){
            string html=MainWindow.EscapeImageHtml(result[i]);
            if(!result.Contains(html))result.Add(html);
        }
        return result.ToArray();
    }
    static int MarkReferenced(string haystack,List<string[]> variants,bool[] keep){
        int open=0;
        if(String.IsNullOrEmpty(haystack)){
            for(int i=0;i<keep.Length;i++)if(!keep[i])open++;
            return open;
        }
        for(int i=0;i<keep.Length;i++){
            if(keep[i])continue;
            foreach(string variant in variants[i]){
                if(haystack.IndexOf(variant,StringComparison.OrdinalIgnoreCase)>=0){keep[i]=true;break;}
            }
            if(!keep[i])open++;
        }
        return open;
    }
    const int SnapshotChunkChars=32768;
    static int MaxVariantLength(List<string[]> variants){
        int max=0;
        foreach(var group in variants)foreach(string variant in group)if(variant!=null&&variant.Length>max)max=variant.Length;
        return max;
    }
    static int MarkReferenced(ITextSource snapshot,List<string[]> variants,bool[] keep,int maxVariantLength){
        int length=snapshot==null?0:snapshot.TextLength;
        if(length<=0)return MarkReferenced((string)null,variants,keep);
        int overlap=maxVariantLength>1?maxVariantLength-1:0;
        int window=Math.Max(SnapshotChunkChars,overlap+1024);
        int step=window-overlap;
        int remaining=keep.Length;
        for(int offset=0;offset<length;offset+=step){
            int count=Math.Min(window,length-offset);
            string chunk=snapshot.GetText(offset,count);
            remaining=MarkReferenced(chunk,variants,keep);
            if(remaining==0||offset+count>=length)break;
        }
        return remaining;
    }
    static int MarkUsed(string text,List<string> files,bool[] keep,string baseFolder){
        var used=MainWindow.TempPicturesUsed(text,baseFolder);
        int open=0;
        for(int i=0;i<keep.Length;i++){
            if(used.Contains(files[i]))keep[i]=true;
            if(!keep[i])open++;
        }
        return open;
    }
    static bool MarkOpen(List<CleanupSource> snapshots,List<string> texts,List<string> files,List<string[]> variants,bool[] keep){
        int maxVariantLength=MaxVariantLength(variants);
        foreach(var snapshot in snapshots)if(MarkReferenced(snapshot.Value,variants,keep,maxVariantLength)==0)return true;
        foreach(string text in texts)if(MarkReferenced(text,variants,keep)==0)return true;
        foreach(var snapshot in snapshots)if(MarkUsed(snapshot.Value.Text,files,keep,snapshot.Key)==0)return true;
        return false;
    }
    enum RecoveryDirectoryState {Present,Missing,Unknown}
    static RecoveryDirectoryState RecoveryRootState(string root){
        try{
            string current=root,child=null;
            while(!String.IsNullOrEmpty(current)){
                FileAttributes attributes;
                try{attributes=File.GetAttributes(current);}
                catch(FileNotFoundException){
                    if(child==null)return RecoveryDirectoryState.Missing;
                    child=current;current=Path.GetDirectoryName(current);continue;
                }
                catch(DirectoryNotFoundException){child=current;current=Path.GetDirectoryName(current);continue;}
                if((attributes&FileAttributes.Directory)==0)return RecoveryDirectoryState.Unknown;
                if(child==null)return RecoveryDirectoryState.Present;
                string name=Path.GetFileName(child);
                if(String.IsNullOrEmpty(name))return RecoveryDirectoryState.Unknown;
                foreach(string entry in Directory.EnumerateFileSystemEntries(current))
                    if(String.Equals(Path.GetFileName(entry),name,StringComparison.OrdinalIgnoreCase))return RecoveryDirectoryState.Unknown;
                return RecoveryDirectoryState.Missing;
            }
        }catch(Exception){return RecoveryDirectoryState.Unknown;}
        return RecoveryDirectoryState.Unknown;
    }
    static void Sweep(string folder,List<CleanupSource> openSnapshots,List<string> openTexts,Dispatcher ui){
        if(!Directory.Exists(folder))return;
        string full=Path.GetFullPath(folder);
        if(full.TrimEnd('\\').Length<4)return;
        string stagingBase=MainWindow.ImageStagingBase(),tail=MainWindow.ImageStagingTail();
#if PROBES
        if(ui==null&&!DiskFile.SamePath(full,Path.Combine(stagingBase,tail))){
            stagingBase=Path.GetDirectoryName(full);tail=Path.GetFileName(full);
        }
#endif
        string resolvedBase=DiskFile.FinalDirectoryPath(stagingBase);
        if(resolvedBase==null||!DiskFile.SamePath(DiskFile.FinalDirectoryPath(full),Path.Combine(resolvedBase,tail)))return;
        DateTime cutoff=DateTime.UtcNow-TimeSpan.FromDays(StaleDays);
        var candidates=new List<string>();
        var variants=new List<string[]>();
        foreach(string file in Directory.GetFiles(full)){
            try{
                var info=new FileInfo(file);
                if(!IsPicture(info.Name))continue;
                if((info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)continue;
                if(info.Length>ItemCap)continue;
                DateTime newest=info.CreationTimeUtc>info.LastWriteTimeUtc?info.CreationTimeUtc:info.LastWriteTimeUtc;
                if(newest>=cutoff)continue;
                candidates.Add(info.FullName);
                variants.Add(NameVariants(info.Name));
            }catch(Exception){}
        }
        if(candidates.Count==0)return;
        var keep=new bool[candidates.Count];
        if(MarkOpen(openSnapshots,openTexts,candidates,variants,keep))return;
        string root=RecoveryStore.Root;
        var rootState=RecoveryRootState(root);
        if(rootState==RecoveryDirectoryState.Unknown)return;
        if(rootState==RecoveryDirectoryState.Present){
            string[] drafts;
            try{drafts=Directory.GetFiles(root,"*.draft",SearchOption.AllDirectories);}catch(Exception){return;}
            foreach(string draft in drafts){
                byte[] bytes;
                try{
                    using(var stream=new FileStream(draft,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        long length=stream.Length;
                        if(length>ReadCap)return;
                        bytes=new byte[(int)length];
                        int got=0;
                        while(got<bytes.Length){int count=stream.Read(bytes,got,bytes.Length-got);if(count<=0)break;got+=count;}
                        if(got<bytes.Length||stream.Length!=bytes.Length)return;
                    }
                }catch(Exception){return;}
                if(MarkReferenced(Encoding.Unicode.GetString(bytes),variants,keep)==0)return;
                if(bytes.Length>1&&MarkReferenced(Encoding.Unicode.GetString(bytes,1,bytes.Length-1),variants,keep)==0)return;
                RecoveryRecord record;
                try{record=RecoveryStore.Read(draft);}catch(Exception){return;}
                if(record.Clean&&!String.IsNullOrEmpty(record.OriginalPath))return;
                string original=String.IsNullOrEmpty(record.OriginalPath)?record.RecoveryOriginalPath:record.OriginalPath;
                if(MarkUsed(record.Text,candidates,keep,MainWindow.NormalizedFolder(original))==0)return;
            }
        }
        var doomed=new List<string>();
        for(int i=0;i<candidates.Count;i++)if(!keep[i])doomed.Add(candidates[i]);
        if(doomed.Count>0&&ui!=null)doomed=SpareReopened(doomed,ui);
        if(doomed.Count>0){
#if PROBES
            if(RecycleOverride!=null){RecycleOverride(doomed);return;}
#endif
            if(OtherInstanceRunning())return;
            ToRecycleBin(doomed);
        }
    }
    internal static bool SupportsRecycleBin(string path){
        try{
            if(String.IsNullOrEmpty(path))return false;
            string root=Path.GetPathRoot(path);
            if(String.IsNullOrEmpty(root)||root.StartsWith(@"\\",StringComparison.Ordinal))return false;
            return new DriveInfo(root).DriveType==DriveType.Fixed;
        }catch(Exception){return false;}
    }
    // SHFileOperation requires paths shorter than MAX_PATH and a double-NUL list; the marshaller supplies the final NUL.
    static void ToRecycleBin(List<string> files){
        var thread=new Thread(new ThreadStart(delegate{
            foreach(string file in files){
                try{
                    if(file==null||file.Length>=260||!SupportsRecycleBin(file))continue;
                    RecycleBatch(file+"\0");
                }catch(Exception){}
            }
        }));
        thread.SetApartmentState(ApartmentState.STA);thread.IsBackground=true;thread.Start();thread.Join();
    }
    const uint FO_DELETE=3;
    // FOF_WANTNUKEWARNING prompts before permanent deletion even with FOF_NOCONFIRMATION set.
    const ushort DeleteFlags=0x4454;
    static void RecycleBatch(string list){
        if(IntPtr.Size==4){var op=new ShFileOp32 {wFunc=FO_DELETE,pFrom=list,fFlags=DeleteFlags};SHFileOperation32(ref op);}
        else{var op=new ShFileOp64 {wFunc=FO_DELETE,pFrom=list,fFlags=DeleteFlags};SHFileOperation64(ref op);}
    }
    // The 32-bit struct is byte-packed, the 64-bit one uses the default layout.
    [StructLayout(LayoutKind.Sequential,Pack=1,CharSet=CharSet.Unicode)]
    struct ShFileOp32 {public IntPtr hwnd;public uint wFunc;public string pFrom;public string pTo;public ushort fFlags;public int fAnyOperationsAborted;public IntPtr hNameMappings;public string lpszProgressTitle;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct ShFileOp64 {public IntPtr hwnd;public uint wFunc;public string pFrom;public string pTo;public ushort fFlags;public int fAnyOperationsAborted;public IntPtr hNameMappings;public string lpszProgressTitle;}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="SHFileOperationW")]
    static extern int SHFileOperation32(ref ShFileOp32 operation);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,EntryPoint="SHFileOperationW")]
    static extern int SHFileOperation64(ref ShFileOp64 operation);
}
public partial class MainWindow {
    internal static string TempFolderForCleanup(){return PastedImageTempFolder();}
    internal void AddOpenDocumentTexts(List<CleanupSource> snapshots,List<string> into){
        string folder=DocumentBaseFolder();
        if(source!=null&&source.Document!=null)AddCleanupSnapshot(snapshots,source.Document.CreateSnapshot(),folder);
        if((source==null||source.Document==null||sourceMirrorOutdated)&&!String.IsNullOrEmpty(documentText))
            AddCleanupSnapshot(snapshots,new StringTextSource(documentText),folder);
        foreach(var document in documents){
            if(Object.ReferenceEquals(document,activeDocument))continue;
            string original=String.IsNullOrEmpty(document.Path)?document.RecoveryOriginalPath:document.Path;
            var stamp=document.Stamp;
            folder=NormalizedFolder(stamp!=null&&stamp.Target!=null&&SameFullPath(original,stamp.FullPath)?stamp.Target.AssetBase:original);
            if(document.Source!=null&&document.Source.Document!=null)AddCleanupSnapshot(snapshots,document.Source.Document.CreateSnapshot(),folder);
            else if(!String.IsNullOrEmpty(document.Text))AddCleanupSnapshot(snapshots,new StringTextSource(document.Text),folder);
        }
        AddUndoStagedImageTexts(into);
    }
    static void AddCleanupSnapshot(List<CleanupSource> into,ITextSource snapshot,string folder){
        if(snapshot==null||snapshot.TextLength==0)return;
        into.Add(new CleanupSource(folder,snapshot));
    }
}
}
