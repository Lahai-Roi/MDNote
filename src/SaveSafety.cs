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
        if(a is StringTextSource)return SourceMatchesString(b,a.Text);
        if(b is StringTextSource)return SourceMatchesString(a,b.Text);
        return EqualChunks(a,b,null);
    }
    internal static bool SourceMatchesString(ITextSource document,string value){
        if(document==null||value==null||document.TextLength!=value.Length)return false;
        var literal=document as StringTextSource;
        if(literal!=null)return String.Equals(literal.Text,value,StringComparison.Ordinal);
        return EqualChunks(document,null,value);
    }
    [ThreadStatic] static char[] compareA,compareB;
    [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern int memcmp(IntPtr a,IntPtr b,UIntPtr count);
    static ICSharpCode.AvalonEdit.Utils.Rope<char> ComparisonRope(ITextSource source){
        if(source is TextDocument)source=source.CreateSnapshot();
        var snapshot=source as RopeTextSource;
        return snapshot==null?null:snapshot.GetRope();
    }
    static bool EqualChunks(ITextSource a,ITextSource b,string value){
        int length=a.TextLength;if(length==0)return true;
        var ropeA=ComparisonRope(a);var ropeB=ComparisonRope(b);
        using(var readerA=ropeA==null?a.CreateReader():null)using(var readerB=b==null||ropeB!=null?null:b.CreateReader()){
            char[] left=compareA??new char[CompareChunkChars];compareA=null;
            char[] right=null;
            if(b!=null){right=compareB??new char[CompareChunkChars];compareB=null;}
            GCHandle pinA=default(GCHandle),pinB=default(GCHandle);
            try{
                pinA=GCHandle.Alloc(left,GCHandleType.Pinned);
                pinB=GCHandle.Alloc((object)right??value,GCHandleType.Pinned);
                IntPtr first=pinA.AddrOfPinnedObject(),second=pinB.AddrOfPinnedObject();
                for(int offset=0;offset<length;){
                    int count=Math.Min(length-offset,CompareChunkChars);
                    if(ropeA!=null)ropeA.CopyTo(offset,left,0,count);
                    else if(readerA.ReadBlock(left,0,count)!=count)return false;
                    if(ropeB!=null)ropeB.CopyTo(offset,right,0,count);
                    else if(readerB!=null&&readerB.ReadBlock(right,0,count)!=count)return false;
                    IntPtr other=b==null?IntPtr.Add(second,offset*sizeof(char)):second;
                    if(memcmp(first,other,(UIntPtr)(uint)(count*sizeof(char)))!=0)return false;
                    offset+=count;
                }
                return true;
            }finally{
                if(pinA.IsAllocated)pinA.Free();
                if(pinB.IsAllocated)pinB.Free();
                int used=Math.Min(length,CompareChunkChars);
                Array.Clear(left,0,used);compareA=left;
                if(right!=null){Array.Clear(right,0,used);compareB=right;}
            }
        }
    }
    internal bool MatchesString(string candidate){
        return SourceMatchesString(Snapshot,candidate);
    }
    internal bool MatchesDocument(ITextSource document){
        if(document==null||Snapshot==null||document.TextLength!=Snapshot.TextLength)return false;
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
internal class SaveConflictException:IOException {
    internal readonly string ObservedVersion;
    internal readonly DiskFile.Target ObservedTarget;
    internal readonly bool Published;
    internal static string ConflictMessage(){return MainWindow.TranslatedText(MainWindow.SavedLanguage(),"파일을 연 뒤 다른 창이나 프로그램에서 내용이 변경되었습니다. 다른 이름으로 저장하여 두 버전을 보존해 주세요.");}
    internal SaveConflictException():this(ConflictMessage()){}
    internal SaveConflictException(string message,string observedVersion=null,DiskFile.Target observedTarget=null,bool published=false,Exception cause=null):base(message,cause){
        ObservedVersion=observedVersion;ObservedTarget=observedTarget;Published=published;
    }
}
internal sealed class SaveTargetInUseException:SaveConflictException {internal SaveTargetInUseException():base(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"이 파일은 다른 탭이나 창에서 이미 열려 있습니다. 그 탭이나 창에서 저장해 주세요.")) {}}
internal static class FileVersion {
internal const int BlockBytes=65536;
static byte[] spare;
internal static byte[] RentBlock(){return Interlocked.Exchange(ref spare,null)??new byte[BlockBytes];}
internal static void ReleaseBlock(byte[] block){
    Array.Clear(block,0,block.Length);
    Interlocked.CompareExchange(ref spare,block,null);
}
internal static SHA256 CreateHash(){return new SHA256Cng();}
internal static string FinishHash(SHA256 hash,byte[] block){
    hash.TransformFinalBlock(block,0,0);
    return Convert.ToBase64String(hash.Hash);
}
internal static string Of(byte[] bytes){using(var hash=CreateHash())return Convert.ToBase64String(hash.ComputeHash(bytes));}
internal static string Read(Stream stream){
    using(var hash=CreateHash()){
        var block=RentBlock();
        try{
            for(int n;(n=stream.Read(block,0,block.Length))>0;)hash.TransformBlock(block,0,n,null,0);
            return FinishHash(hash,block);
        }finally{ReleaseBlock(block);}
    }
}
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
    static extern bool GetVolumeInformationByHandleW(SafeFileHandle handle,StringBuilder volumeName,uint volumeNameSize,out uint serial,out uint maxComponent,out uint flags,StringBuilder fileSystemName,uint fileSystemNameSize);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GetDriveTypeW(string root);
#if PROBES
    internal static Func<string,bool> StableIdsOverride;
#endif
    static bool StableFileIds(string path,SafeFileHandle handle){
#if PROBES
        if(StableIdsOverride!=null)return StableIdsOverride(path);
#endif
        var fileSystem=new StringBuilder(64);uint serial,maxComponent,flags;
        if(!GetVolumeInformationByHandleW(handle,null,0,out serial,out maxComponent,out flags,fileSystem,(uint)fileSystem.Capacity))return false;
        if(!String.Equals(fileSystem.ToString(),"NTFS",StringComparison.OrdinalIgnoreCase))return false;
        string root;
        try{root=Path.GetPathRoot(path);}catch(ArgumentException){return false;}catch(PathTooLongException){return false;}
        if(String.IsNullOrEmpty(root))return false;
        if(!root.EndsWith("\\",StringComparison.Ordinal))root+="\\";
        return GetDriveTypeW(root)!=4;
    }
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
        internal bool HasFileIdentity {get{return Exists&&index!=0;}}
        internal bool SameIdentity(Target other){return other!=null&&HasFileIdentity&&other.HasFileIdentity&&volume==other.volume&&index==other.index;}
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
        internal bool SamePathOrIdentity(Target other){
            if(other==null||Exists!=other.Exists)return false;
            if(HasFileIdentity&&other.HasFileIdentity)return SameIdentity(other);
            if(Exists)return volume==other.volume&&index==other.index&&SamePath(Path,other.Path);
            return SamePath(Path,other.Path);
        }
        internal void VerifyCurrent(){
            Target now=Resolve(Name);
            if(!SamePath(Path,now.Path)||Exists!=now.Exists||Exists&&(volume!=now.volume||index!=now.index))
                throw Changed(now.ReadResolvedVersion(),now);
        }
        internal string ReadVersion(){VerifyCurrent();return ReadResolvedVersion();}
        string ReadResolvedVersion(){
            if(!Exists)return "missing";
            using(var stream=OpenSibling(Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                VerifyHandle(stream.SafeFileHandle);
                return FileVersion.Read(stream);
            }
        }
        internal uint VerifyHandle(SafeFileHandle handle){
            HandleInfo info=GetInfo(handle);
            if(!Exists||volume!=info.Volume||index!=FileIndex(info))throw new SaveConflictException();
            return info.Links;
        }
        internal string LeaseKey {get{return HasFileIdentity?"file-id:"+volume+":"+index:Path;}}
    }
    internal static string FinalDirectoryPath(string folder){
        using(var handle=OpenMetadata(Extended(Path.GetFullPath(folder)),0x02000000)){
            if(handle.IsInvalid)return null;
            try{return FinalPath(handle);}catch(IOException){return null;}
        }
    }
    static string FinalPath(SafeFileHandle handle,string networkFallback=null){
        var path=new StringBuilder(512);
        uint length=ReadFinalPath(handle,path,0);
        if(length==0&&Marshal.GetLastWin32Error()==3)length=ReadFinalPath(handle,path,1);
        if(length==0){
            int error=Marshal.GetLastWin32Error();
            if(error==5&&networkFallback!=null&&GetDriveTypeW(Path.GetPathRoot(networkFallback).TrimEnd('\\')+"\\")==4)return networkFallback;
            throw MetadataError(error);
        }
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
                return new Target(full,FinalPath(handle,full),true,info.Volume,FileIndex(info));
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
                return new Target(full,Path.Combine(FinalPath(directory,parent),Path.GetFileName(full)),false,0,0);
            }
        }
    }
    internal static SaveConflictException Changed(string actual,Target observed=null){return new SaveConflictException(SaveConflictException.ConflictMessage(),actual,observed);}
    static DiskStamp ReadVersionStamp(FileStream stream,string name,string resolvedPath){
        return StampFromHandle(name,stream.SafeFileHandle,FileVersion.Read(stream),resolvedPath);
    }
    static DiskStamp VerifyVersion(string path,string name,DiskStamp expected,bool compareIdentity){
        using(var stream=OpenSibling(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            var stamp=ReadVersionStamp(stream,name,path);
            if(compareIdentity&&(expected.Target==null||!expected.Target.SameIdentity(stamp.Target))||stamp.Fingerprint!=expected.Fingerprint)throw new SaveConflictException();
            return stamp;
        }
    }
    static DiskStamp VerifyPublication(Target target,DiskStamp stagedVersion,string displaced,DiskStamp expectedDisplacedVersion,bool compareIdentity){
        bool verified=false;
        try{
            VerifyVersion(displaced,displaced,expectedDisplacedVersion,compareIdentity);
            var stamp=VerifyVersion(target.Path,target.Name,stagedVersion,compareIdentity);
            verified=true;
            return stamp;
        }catch(Exception error){
            string backup=displaced;
            try{
                string conflict=Path.ChangeExtension(displaced,"conflict.bak");
                MoveSibling(displaced,conflict);backup=conflict;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
            throw new SaveConflictException(SaveConflictException.ConflictMessage()+Environment.NewLine+target.Path+Environment.NewLine+backup,published:true,cause:error);
        }finally{if(verified)DiscardSibling(displaced);}
    }
    internal static DiskStamp Write(Target target,byte[] bytes,string expectedVersion,Action<string> observe=null,Action beforeCommit=null,bool captureStamp=false){
        return WriteCore(target,bytes,null,expectedVersion,observe,beforeCommit,captureStamp);
    }
    internal static DiskStamp Write(Target target,Func<Stream,string> encode,string expectedVersion,Action<string> observe=null,Action beforeCommit=null,bool captureStamp=false){
        return WriteCore(target,null,encode,expectedVersion,observe,beforeCommit,captureStamp);
    }
    static DiskStamp WriteCore(Target target,byte[] bytes,Func<Stream,string> encode,string expectedVersion,Action<string> observe,Action beforeCommit,bool captureStamp){
        string temp=TempPath(target,".tmp");DiskStamp stamp=null,stagedVersion;
        bool tempCreated=false;
        try{
            FileStream staged;
            try{staged=OpenSibling(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,encode==null?FileVersion.BlockBytes:1,FileOptions.SequentialScan);tempCreated=true;}
            catch(UnauthorizedAccessException){
                if(!target.Exists)throw;
                string backup=Path.Combine(Path.GetTempPath(),".mdnote-"+Guid.NewGuid().ToString("N")+".bak");
                using(var content=encode==null?(Stream)new MemoryStream(bytes,false):
                    OpenSibling(backup+".tmp",FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.SequentialScan|FileOptions.DeleteOnClose)){
                    string fingerprint=null;
                    if(encode!=null){fingerprint=encode(content);content.Position=0;}
                    if(beforeCommit!=null)beforeCommit();
                    using(var lease=new SaveLease(target.LeaseKey)){
                        target.VerifyCurrent();
                        stamp=WriteLinked(target,content,expectedVersion,captureStamp,backup);
                        if(stamp!=null)stamp.Fingerprint=fingerprint;
                    }
                }
                if(observe!=null)observe("committed");
                return stamp;
            }
            using(var stream=staged){
                if(encode==null){
                    int split=observe==null?bytes.Length:bytes.Length/2;
                    stream.Write(bytes,0,split);
                    if(observe!=null)observe("writing-temp");
                    if(split<bytes.Length)stream.Write(bytes,split,bytes.Length-split);
                    stream.Flush(true);
                    stream.Position=0;
                    stagedVersion=ReadVersionStamp(stream,temp,temp);
                }else{
                    string fingerprint=encode(stream);
                    if(observe!=null)observe("writing-temp");
                    stream.Flush(true);
                    stagedVersion=StampFromHandle(temp,stream.SafeFileHandle,fingerprint,temp);
                }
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
                    try{MoveSibling(temp,target.Path);tempCreated=false;}catch(IOException){target.VerifyCurrent();throw;}
                    if(captureStamp)stamp=ReadStamp(target.Name,stagedVersion.Fingerprint);
                }else{
                    using(var current=OpenSibling(target.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                        overwrite=target.VerifyHandle(current.SafeFileHandle)>1;
                        var expectedDisplacedVersion=ReadVersionStamp(current,target.Name,target.Path);
                        RequireVersion(target,expectedDisplacedVersion.Fingerprint,expectedVersion);
                        target.VerifyCurrent();
                        if(!overwrite){
                            bool stableIds=StableFileIds(target.Path,current.SafeFileHandle);
                            if(stableIds&&(stagedVersion.Target==null||!stagedVersion.Target.HasFileIdentity||!target.SameIdentity(expectedDisplacedVersion.Target)))
                                throw new SaveConflictException();
                            string displaced=TempPath(target,".old");
                            try{ReplaceTarget(temp,target.Path,displaced);tempCreated=false;}
                            catch(Exception error){
                                current.Dispose();
                                if(SiblingExists(displaced))throw RestoreDisplaced(target,displaced,error);
                                if(!SiblingExists(target.Path))throw new IOException(error.Message+Environment.NewLine+displaced,error);
                                var io=error as IOException;
                                if(error is UnauthorizedAccessException||(io!=null&&IsReplaceUnsupported(io)))overwrite=true;
                                else throw;
                            }
                            current.Dispose();
                            if(!overwrite){
                                var published=VerifyPublication(target,stagedVersion,displaced,expectedDisplacedVersion,stableIds);
                                if(captureStamp)stamp=published;
                            }
                        }
                    }
                    if(overwrite)using(var content=OpenSibling(temp,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        stamp=WriteLinked(target,content,expectedVersion,captureStamp,TempPath(target,".bak"));
                        if(stamp!=null)stamp.Fingerprint=stagedVersion.Fingerprint;
                    }
                }
            }
            if(observe!=null)observe("committed");
            return stamp;
        }finally{if(tempCreated)DiscardSibling(temp);}
    }
    static void RequireVersion(Target target,string actual,string expected){if(expected!=null&&!String.Equals(actual,expected,StringComparison.Ordinal))throw Changed(actual,target);}
#if PROBES
    internal static Action<string,string,string> ReplaceOverride;
#endif
    static void ReplaceTarget(string temp,string target,string displaced){
#if PROBES
        if(ReplaceOverride!=null){ReplaceOverride(temp,target,displaced);return;}
#endif
        if(!ReplaceFileW(Extended(target),Extended(temp),Extended(displaced),1,IntPtr.Zero,IntPtr.Zero))throw SiblingError(Marshal.GetLastWin32Error());
    }
    static Exception RestoreDisplaced(Target target,string displaced,Exception error){
        if(!File.Exists(target.Path)){
            try{MoveSibling(displaced,target.Path);return error;}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return new IOException(error.Message+Environment.NewLine+displaced,error);
    }
    static string TempPath(Target target,string suffix){return target.Path.Substring(0,target.Path.LastIndexOf('\\')+1)+".mdnote-"+Guid.NewGuid().ToString("N")+suffix;}
    // A TempPath name can pass MAX_PATH beside a document that does not; the managed file calls reject it whatever its prefix.
    static string Extended(string full){
        if(full.StartsWith(@"\\?\",StringComparison.Ordinal))return full;
        return full.StartsWith(@"\\",StringComparison.Ordinal)?@"\\?\UNC\"+full.Substring(2):@"\\?\"+full;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern bool ReplaceFileW(string replaced,string replacement,string backup,uint flags,IntPtr exclude,IntPtr reserved);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern bool DeleteFileW(string path);
    static Exception SiblingError(int error){
        string message=new System.ComponentModel.Win32Exception(error).Message;
        if(error==5)return new UnauthorizedAccessException(message);
        return new IOException(message,unchecked((int)0x80070000)|error);
    }
    static FileStream OpenSibling(string path,FileMode mode,FileAccess access,FileShare share,int bufferSize=4096,FileOptions options=FileOptions.None){
        uint rights=((access&FileAccess.Read)!=0?0x80000000u:0u)|((access&FileAccess.Write)!=0?0x40000000u:0u);
        var handle=CreateFileW(Extended(path),rights,(uint)share,IntPtr.Zero,(uint)mode,(uint)options,IntPtr.Zero);
        if(!handle.IsInvalid)return new FileStream(handle,access,bufferSize);
        int error=Marshal.GetLastWin32Error();
        handle.Dispose();
        throw SiblingError(error);
    }
    static void MoveSibling(string path,string moved){
        if(!MoveFileExW(Extended(path),Extended(moved),0))throw SiblingError(Marshal.GetLastWin32Error());
    }
    static bool SiblingExists(string path){using(var handle=OpenMetadata(Extended(path)))return !handle.IsInvalid;}
    static void DiscardSibling(string path){DeleteFileW(Extended(path));}
    static void DiscardTemp(string path){
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static bool IsReplaceUnsupported(IOException error){
        int code=error.HResult;
        return code==unchecked((int)0x80070001)||code==unchecked((int)0x80070032)||code==unchecked((int)0x80070078);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern bool MoveFileExW(string existing,string replacement,uint flags);
#if PROBES
    internal static Action<string,string,string> PublishReplaceOverride;
    internal static Func<string,string,int> PublishMoveOverride;
#endif
    internal static void WriteTextAtomic(string path,string content,Encoding encoding){
        string dir=Path.GetDirectoryName(path);if(!String.IsNullOrEmpty(dir))Directory.CreateDirectory(dir);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,content,encoding);PublishStagedFile(temp,path,null);}finally{DiscardTemp(temp);}
    }
    internal static void PublishStagedFile(string temp,string target,string backup){
        if(!File.Exists(target)){File.Move(temp,target);return;}
        try{
#if PROBES
            if(PublishReplaceOverride!=null){PublishReplaceOverride(temp,target,backup);return;}
#endif
            File.Replace(temp,target,backup);return;
        }catch(IOException error){if(!IsReplaceUnsupported(error))throw;}
        if(backup==null){
            int code=MoveReplaceExisting(temp,target);
            if(code==0)return;
            if(code!=1&&code!=17&&code!=50&&code!=120)throw new IOException(new System.ComponentModel.Win32Exception(code).Message,unchecked((int)0x80070000)|code);
        }
        string displaced=backup??Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target)),".mdnote-"+Guid.NewGuid().ToString("N")+".old");
        File.Move(target,displaced);
        try{File.Move(temp,target);}
        catch(Exception error){
            if(!File.Exists(target)){
                try{File.Move(displaced,target);}
                catch(IOException){throw new IOException(error.Message+Environment.NewLine+displaced,error);}
                catch(UnauthorizedAccessException){throw new IOException(error.Message+Environment.NewLine+displaced,error);}
            }
            throw;
        }
        if(backup==null)DiscardTemp(displaced);
    }
    static int MoveReplaceExisting(string temp,string target){
#if PROBES
        if(PublishMoveOverride!=null)return PublishMoveOverride(temp,target);
#endif
        return MoveFileExW(temp,target,1)?0:Marshal.GetLastWin32Error();
    }
    static DiskStamp WriteLinked(Target target,Stream staged,string expectedVersion,bool captureStamp,string backup){
        string metadata=backup+".meta";
        bool backupCreated=false,metadataCreated=false,keepBackup=false;
        try{
            using(var current=OpenSibling(target.Path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                target.VerifyHandle(current.SafeFileHandle);
                string original=FileVersion.Read(current);
                RequireVersion(target,original,expectedVersion);
                target.VerifyCurrent();
                current.Position=0;
                using(var old=OpenSibling(backup,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                    backupCreated=true;
                    current.CopyTo(old);old.Flush(true);
                    using(var sidecar=OpenSibling(metadata,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        metadataCreated=true;
                        byte[] record=new UTF8Encoding(false,true).GetBytes("target="+target.Path+"\nidentity="+target.LeaseKey+"\nsha256="+original+"\nbackup="+backup+"\n");
                        sidecar.Write(record,0,record.Length);sidecar.Flush(true);
                    }
                    keepBackup=true;
                    try{
                        current.Position=0;staged.CopyTo(current);current.SetLength(staged.Length);current.Flush(true);keepBackup=false;
                    }catch(Exception writeError){
                        try{old.Position=0;current.Position=0;old.CopyTo(current);current.SetLength(old.Length);current.Flush(true);keepBackup=false;}
                        catch(Exception){throw new IOException(writeError.Message+Environment.NewLine+backup,writeError);}
                        throw;
                    }
                }
                return captureStamp?StampFromHandle(target.Name,current.SafeFileHandle,null,target.Path):null;
            }
        }finally{
            if(!keepBackup){
                if(backupCreated)DiscardSibling(backup);
                if(metadataCreated)DiscardSibling(metadata);
            }
        }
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
