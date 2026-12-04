using System;using System.IO;using System.Security.Cryptography;using System.Threading;using System.Text;using System.Runtime.InteropServices;using Microsoft.Win32.SafeHandles;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal sealed class SavedBaseline {
    internal const int LargeThresholdChars=512*1024;
    const int CompareChunkChars=16384;
    internal readonly ITextSource Snapshot;
    internal WeakReference CleanVersion,DirtyVersion;
    internal SavedBaseline(ITextSource snapshot,ITextSourceVersion cleanVersion){
        Snapshot=snapshot;
        CleanVersion=cleanVersion==null?null:new WeakReference(cleanVersion);
    }
    internal int Length {get{return Snapshot==null?0:Snapshot.TextLength;}}
    internal static SavedBaseline Capture(TextDocument document){
        if(document==null)return null;
        return new SavedBaseline(document.CreateSnapshot(0,document.TextLength),document.Version);
    }
    internal static bool SourcesEqual(ITextSource a,ITextSource b){
        if(Object.ReferenceEquals(a,b))return true;
        if(a==null||b==null||a.TextLength!=b.TextLength)return false;
        char[] bufA=new char[CompareChunkChars];
        char[] bufB=new char[CompareChunkChars];
        using(var readerA=a.CreateReader())using(var readerB=b.CreateReader()){
            int offA=0,lenA=0,offB=0,lenB=0;
            for(;;){
                if(offA>=lenA){lenA=readerA.Read(bufA,0,bufA.Length);offA=0;}
                if(offB>=lenB){lenB=readerB.Read(bufB,0,bufB.Length);offB=0;}
                if(lenA==0||lenB==0)return lenA==0&&lenB==0;
                int count=Math.Min(lenA-offA,lenB-offB);
                for(int i=0;i<count;i++)if(bufA[offA+i]!=bufB[offB+i])return false;
                offA+=count;offB+=count;
            }
        }
    }
    internal static bool SourceMatchesString(ITextSource document,string value){
        if(document==null||value==null||document.TextLength!=value.Length)return false;
        ITextSource snapshot=document is TextDocument?document.CreateSnapshot(0,document.TextLength):document;
        for(int at=0;at<value.Length;at+=8192){
            int count=Math.Min(8192,value.Length-at);
            string chunk=snapshot.GetText(at,count);
            if(String.CompareOrdinal(chunk,0,value,at,count)!=0)return false;
        }
        return true;
    }
    internal bool MatchesString(string candidate){
        return SourceMatchesString(Snapshot,candidate);
    }
    internal bool MatchesDocument(ITextSource document){
        if(document==null||Snapshot==null)return false;
        WeakReference clean=CleanVersion;
        if(clean!=null){
            object target=clean.Target;
            if(target!=null&&Object.ReferenceEquals(document.Version,target))return true;
        }
        WeakReference dirty=DirtyVersion;
        if(dirty!=null){
            object target=dirty.Target;
            if(target!=null&&Object.ReferenceEquals(document.Version,target))return false;
        }
        if(!SourcesEqual(Snapshot,document)){DirtyVersion=new WeakReference(document.Version);return false;}
        DirtyVersion=null;
        CleanVersion=new WeakReference(document.Version);
        return true;
    }
}
internal class SaveConflictException:IOException {internal readonly string ObservedVersion;internal readonly DiskFile.Target ObservedTarget;internal SaveConflictException():base(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"파일을 연 뒤 다른 창이나 프로그램에서 내용이 변경되었습니다. 다른 이름으로 저장하여 두 버전을 보존해 주세요.")) {}internal SaveConflictException(string message):base(message) {}internal SaveConflictException(string message,string observedVersion,DiskFile.Target observedTarget=null):base(message){ObservedVersion=observedVersion;ObservedTarget=observedTarget;}}
internal sealed class SaveTargetInUseException:SaveConflictException {internal SaveTargetInUseException():base(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"이 파일은 다른 탭이나 창에서 이미 열려 있습니다. 그 탭이나 창에서 저장해 주세요.")) {}}
internal static class FileVersion {
internal static string Of(byte[] bytes){using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(bytes));}
internal static string Read(Stream stream){using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(stream));}
internal static string Read(string path){if(!File.Exists(path))return "missing";try{using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))return Read(stream);}catch(FileNotFoundException){return "missing";}catch(DirectoryNotFoundException){return "missing";}}
}
internal static class DiskFile {
    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo {
        internal uint Attributes,CreatedLow,CreatedHigh,AccessedLow,AccessedHigh,WrittenLow,WrittenHigh;
        internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out HandleInfo info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,StringBuilder path,uint capacity,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern bool GetVolumePathNamesForVolumeNameW(string volume,[Out] char[] paths,uint capacity,out uint needed);

    static SafeFileHandle OpenMetadata(string full,uint flags=0){return CreateFileW(full,0,7,IntPtr.Zero,3,flags,IntPtr.Zero);}
    static ulong FileIndex(HandleInfo info){return ((ulong)info.IndexHigh<<32)|info.IndexLow;}
    static HandleInfo GetInfo(SafeFileHandle handle){HandleInfo info;if(!GetFileInformationByHandle(handle,out info))throw MetadataError(Marshal.GetLastWin32Error());return info;}
    internal static bool SamePath(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static IOException MetadataError(int error){var cause=new System.ComponentModel.Win32Exception(error);return new IOException(cause.Message,cause);}
    internal static DiskStamp ReadStamp(string full,string fingerprint){
        using(var handle=OpenMetadata(full)){
            if(!handle.IsInvalid)return StampFromHandle(full,handle,fingerprint);
            int error=Marshal.GetLastWin32Error();
            return new DiskStamp {FullPath=full,Fingerprint=fingerprint,Unavailable=error!=2&&error!=3};
        }
    }
    internal static DiskStamp StampFromHandle(string full,SafeFileHandle handle,string fingerprint,string resolvedPath=null){
        var stamp=new DiskStamp {FullPath=full,Fingerprint=fingerprint};
        HandleInfo info;
        if(!GetFileInformationByHandle(handle,out info)){stamp.Unavailable=true;return stamp;}
        if((info.Attributes&(uint)FileAttributes.Directory)!=0)return stamp;
        stamp.Exists=true;
        stamp.Utc=DateTime.FromFileTimeUtc(((long)info.WrittenHigh<<32)|info.WrittenLow);
        stamp.Length=((long)info.SizeHigh<<32)|info.SizeLow;
        string resolved=resolvedPath??full;
        if(resolvedPath==null){try{resolved=FinalPath(handle);}catch(IOException){}}
        stamp.Target=new Target(full,resolved,true,info.Volume,FileIndex(info));
        return stamp;
    }
    internal static string FullNameOrNull(string name){
        if(String.IsNullOrEmpty(name))return null;
        try{return Path.GetFullPath(name);}catch(IOException){return null;}catch(ArgumentException){return null;}
        catch(NotSupportedException){return null;}catch(System.Security.SecurityException){return null;}
    }
    internal sealed class Target {
        internal readonly string Name,Path;
        internal readonly bool Exists;
        internal string AssetBase {get{return Path;}}
        readonly uint volume;
        readonly ulong index;
        internal Target(string name,string path,bool exists,uint volume,ulong index){Name=name;Path=path;Exists=exists;this.volume=volume;this.index=index;}
        internal bool SameIdentity(Target other){return other!=null&&Exists&&other.Exists&&index!=0&&volume==other.volume&&index==other.index;}
        internal bool Matches(string otherName,Target other){
            return other!=null&&(SameIdentity(other)||SamePath(Path,other.Path))
                ||!String.IsNullOrEmpty(otherName)&&(SamePath(Name,otherName)||SamePath(Path,otherName));
        }
        internal static bool Matches(string name,Target target,string otherName,Target other){
            return !String.IsNullOrEmpty(name)&&!String.IsNullOrEmpty(otherName)
                &&(SamePath(name,otherName)||target!=null&&target.Matches(otherName,other)||other!=null&&other.Matches(name,target));
        }
        internal bool MatchesVersion(string name,Target observed,string expected,string actual){
            return expected!=null&&String.Equals(expected,actual,StringComparison.Ordinal)&&Matches(Name,this,name,observed)
                &&(observed==null||observed.Exists==Exists&&SamePathOrIdentity(observed));
        }
        bool SamePathOrIdentity(Target other){return Exists&&index!=0&&other.index!=0?SameIdentity(other):SamePath(Path,other.Path);}
        internal void VerifyCurrent(){
            Target now=Resolve(Name);
            if(!SamePath(Path,now.Path)||Exists!=now.Exists||Exists&&(volume!=now.volume||index!=now.index))
                throw Changed(now.ReadResolvedVersion(),now);
        }
        internal string ReadVersion(){VerifyCurrent();return ReadResolvedVersion();}
        string ReadResolvedVersion(){
            if(!Exists)return "missing";
            using(var stream=new FileStream(Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                VerifyHandle(stream.SafeFileHandle);
                return FileVersion.Read(stream);
            }
        }
        internal uint VerifyHandle(SafeFileHandle handle){
            HandleInfo info=GetInfo(handle);
            if(!Exists||volume!=info.Volume||index!=FileIndex(info))throw new SaveConflictException();
            return info.Links;
        }
        internal string LeaseKey {get{return Exists?"file-id:"+volume+":"+index:Path;}}
    }
    static string FinalPath(SafeFileHandle handle){
        var path=new StringBuilder(512);
        uint length=ReadFinalPath(handle,path,0);
        if(length==0&&Marshal.GetLastWin32Error()==3)length=ReadFinalPath(handle,path,1);
        if(length==0)throw MetadataError(Marshal.GetLastWin32Error());
        if(length>=(uint)path.Capacity)throw new IOException();
        return MountedVolumePath(NormalizeFinalPath(path.ToString()));
    }
    static string MountedVolumePath(string resolved){
        if(!resolved.StartsWith(@"\\?\Volume{",StringComparison.OrdinalIgnoreCase))return resolved;
        int rootEnd=resolved.IndexOf('\\',4)+1;if(rootEnd==0)return resolved;
        string volume=resolved.Substring(0,rootEnd);
        char[] paths=new char[512];uint needed;
        bool read=GetVolumePathNamesForVolumeNameW(volume,paths,(uint)paths.Length,out needed);
        if(!read&&Marshal.GetLastWin32Error()==234&&needed>(uint)paths.Length){
            paths=new char[checked((int)needed)];read=GetVolumePathNamesForVolumeNameW(volume,paths,(uint)paths.Length,out needed);
        }
        if(!read||paths[0]=='\0')return resolved;
        int end=Array.IndexOf(paths,'\0');
        return end>0?new string(paths,0,end)+resolved.Substring(rootEnd):resolved;
    }
    static uint ReadFinalPath(SafeFileHandle handle,StringBuilder path,uint format){
        uint length=GetFinalPathNameByHandleW(handle,path,(uint)path.Capacity,format);
        if(length>=(uint)path.Capacity){path.Capacity=checked((int)length+1);length=GetFinalPathNameByHandleW(handle,path,(uint)path.Capacity,format);}
        return length;
    }
    internal static string NormalizeFinalPath(string resolved){
        if(resolved.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+resolved.Substring(8);
        if(resolved.Length>=7&&resolved.StartsWith(@"\\?\",StringComparison.Ordinal)&&resolved[5]==':'&&resolved[6]=='\\'
            &&((resolved[4]>='A'&&resolved[4]<='Z')||(resolved[4]>='a'&&resolved[4]<='z')))return resolved.Substring(4);
        return resolved;
    }
    internal static Target Resolve(string name,Target approved=null){
        string full=Path.GetFullPath(name);
        if(approved!=null&&SamePath(full,approved.Name)){approved.VerifyCurrent();return approved;}
        using(var handle=OpenMetadata(full)){
            if(!handle.IsInvalid){
                HandleInfo info=GetInfo(handle);
                return new Target(full,FinalPath(handle),true,info.Volume,FileIndex(info));
            }
            int error=Marshal.GetLastWin32Error();
            if(error!=2&&error!=3)throw MetadataError(error);
            const uint DirectoryHandle=0x02000000,OpenReparsePoint=0x00200000;
            using(var entry=OpenMetadata(full,DirectoryHandle|OpenReparsePoint)){
                if(!entry.IsInvalid)throw MetadataError(error);
                int entryError=Marshal.GetLastWin32Error();
                if(entryError!=2&&entryError!=3)throw MetadataError(entryError);
            }
            string parent=Path.GetDirectoryName(full);
            if(parent==null)throw MetadataError(error);
            using(var directory=OpenMetadata(parent,DirectoryHandle)){
                if(directory.IsInvalid)throw MetadataError(Marshal.GetLastWin32Error());
                return new Target(full,Path.Combine(FinalPath(directory),Path.GetFileName(full)),false,0,0);
            }
        }
    }
    internal static SaveConflictException Changed(string actual,Target observed=null){return new SaveConflictException(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"파일을 연 뒤 다른 창이나 프로그램에서 내용이 변경되었습니다. 다른 이름으로 저장하여 두 버전을 보존해 주세요."),actual,observed);}
    internal static DiskStamp Write(Target target,byte[] bytes,string expectedVersion,Action<string> observe=null,Action beforeCommit=null,bool captureStamp=false){
        string temp=TempPath(target,".tmp");DiskStamp stamp=null;
        try{
            FileStream staged;
            try{staged=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan);}
            catch(UnauthorizedAccessException){
                if(!target.Exists)throw;
                if(beforeCommit!=null)beforeCommit();
                using(var lease=new SaveLease(target.LeaseKey))
                using(var content=new MemoryStream(bytes,false)){
                    target.VerifyCurrent();
                    stamp=WriteLinked(target,content,expectedVersion,captureStamp,Path.Combine(Path.GetTempPath(),".mdnote-"+Guid.NewGuid().ToString("N")+".bak"));
                }
                if(observe!=null)observe("committed");
                return stamp;
            }
            using(var stream=staged){
                int split=observe==null?bytes.Length:bytes.Length/2;
                stream.Write(bytes,0,split);
                if(observe!=null)observe("writing-temp");
                if(split<bytes.Length)stream.Write(bytes,split,bytes.Length-split);
                stream.Flush(true);
            }
            if(observe!=null)observe("durable-temp");
            if(beforeCommit!=null)beforeCommit();
            using(var lease=new SaveLease(target.LeaseKey)){
                target.VerifyCurrent();
                bool overwrite=false;
                if(!target.Exists){
                    RequireVersion(target,"missing",expectedVersion);
                    if(observe!=null)observe("before-move");
                    target.VerifyCurrent();
                    try{File.Move(temp,target.Path);}catch(IOException){target.VerifyCurrent();throw;}
                }else{
                    using(var current=new FileStream(target.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                        overwrite=target.VerifyHandle(current.SafeFileHandle)>1;
                        RequireVersion(target,FileVersion.Read(current),expectedVersion);
                        target.VerifyCurrent();
                        if(!overwrite){
                            try{File.Replace(temp,target.Path,null);}
                            catch(UnauthorizedAccessException){overwrite=true;}
                            catch(IOException error){if(!IsReplaceUnsupported(error))throw;overwrite=true;}
                        }
                    }
                    if(overwrite)using(var content=new FileStream(temp,FileMode.Open,FileAccess.Read,FileShare.Read))
                        stamp=WriteLinked(target,content,expectedVersion,captureStamp,TempPath(target,".bak"));
                }
                if(captureStamp&&!overwrite)stamp=ReadStamp(target.Name,null);
            }
            if(observe!=null)observe("committed");
            return stamp;
        }finally{DiscardTemp(temp);}
    }
    static void RequireVersion(Target target,string actual,string expected){if(expected!=null&&!String.Equals(actual,expected,StringComparison.Ordinal))throw Changed(actual,target);}
    static string TempPath(Target target,string suffix){return Path.Combine(Path.GetDirectoryName(target.Path),".mdnote-"+Guid.NewGuid().ToString("N")+suffix);}
    static void DiscardTemp(string path){
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static bool IsReplaceUnsupported(IOException error){
        int code=error.HResult;
        return code==unchecked((int)0x80070001)||code==unchecked((int)0x80070032)||code==unchecked((int)0x80070078);
    }
    static DiskStamp WriteLinked(Target target,Stream staged,string expectedVersion,bool captureStamp,string backup){
        bool keepBackup=false;
        try{
            using(var current=new FileStream(target.Path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                target.VerifyHandle(current.SafeFileHandle);
                if(expectedVersion!=null)RequireVersion(target,FileVersion.Read(current),expectedVersion);
                target.VerifyCurrent();
                current.Position=0;
                using(var old=new FileStream(backup,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                    current.CopyTo(old);old.Flush(true);
                    try{
                        current.Position=0;staged.CopyTo(current);current.SetLength(staged.Length);current.Flush(true);
                    }catch(Exception writeError){
                        keepBackup=true;
                        try{old.Position=0;current.Position=0;old.CopyTo(current);current.SetLength(old.Length);current.Flush(true);keepBackup=false;}
                        catch(IOException){throw new IOException(writeError.Message+Environment.NewLine+backup,writeError);}
                        throw;
                    }
                }
                return captureStamp?StampFromHandle(target.Name,current.SafeFileHandle,null,target.Path):null;
            }
        }finally{if(!keepBackup)DiscardTemp(backup);}
    }
}
internal sealed class SaveLease:IDisposable {readonly Mutex gate;bool owned;internal static string BusyMessage(){return MainWindow.TranslatedText(MainWindow.SavedLanguage(),"다른 창에서 이 파일을 저장하고 있습니다. 잠시 후 다시 저장해 주세요.");}internal SaveLease(string path){string id=FileVersion.Of(Encoding.UTF8.GetBytes(path.ToUpperInvariant())).Replace('/','_').Replace('+','-');try{gate=new Mutex(false,"Local\\MDNote-save-"+id);}catch(UnauthorizedAccessException){throw new IOException(BusyMessage());}try{owned=gate.WaitOne(5000);}catch(AbandonedMutexException){owned=true;}if(!owned){gate.Dispose();throw new IOException(BusyMessage());}}public void Dispose(){if(owned){owned=false;gate.ReleaseMutex();}gate.Dispose();}}
public partial class MainWindow {
string documentFingerprint,documentFingerprintPath;
bool MatchesDocumentFile(DiskFile.Target target){return target!=null&&DiskFile.Target.Matches(target.Name,target,documentFingerprintPath,documentStamp==null?null:documentStamp.Target);}
string SaveConflictBaseline(DiskFile.Target target,string approvedPath,string approvedVersion,string expectedPath,string expectedVersion){
    if(expectedVersion!=null&&target.Matches(expectedPath,null))return expectedVersion;
    if(documentFingerprint!=null&&MatchesDocumentFile(target))return documentFingerprint;
    return approvedVersion!=null&&target.Matches(approvedPath,null)?approvedVersion:null;
}
static string CheckSaveConflict(DiskFile.Target target,string baseline,string approvedPath,string approvedVersion){
    string actual=target.ReadVersion();
    if(baseline==null||String.Equals(actual,baseline,StringComparison.Ordinal)||target.MatchesVersion(approvedPath,null,approvedVersion,actual))return actual;
    throw DiskFile.Changed(actual,target);
}
}
}
