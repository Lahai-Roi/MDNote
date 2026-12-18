using System;using System.IO;using System.Text;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal sealed class RecoveryRecord {internal string File,Name,OriginalPath;internal string RecoveryOriginalPath="";internal bool PlainText;internal int CodePage,Characters;internal bool Bom;internal string Newline;internal DateTime Updated;internal string Text;internal int Caret;internal string Fingerprint;internal bool Clean,Active;internal int ExplicitCodePage;internal bool EncodingConflict;internal string SessionGroup;internal int SessionOrder,SessionIndex;internal string LoadedText;internal Encoding LoadEncoding;internal string LoadFingerprint;internal byte[] LoadBytes;internal string LoadNewline;internal DiskStamp LoadStamp;internal bool LoadAlreadyNormalized,LoadFailed,Superseded;}
internal static class RecoveryStore {
const int Magic=0x39444D52;internal const int MaxDraftCharacters=256*1024*1024;
#if PROBES
internal static int? TestMaxDraftCharacters=null;
internal static string TestRoot=null;
internal static bool Enabled {get{return !Program.IsSelfTest||TestRoot!=null;}}
internal static SemaphoreSlim TestWriter {get{if(!Program.IsSelfTest)throw new InvalidOperationException();return writer;}}
internal static Action<string> TestWriteStarted;
#endif
static int EffectiveMaxCharacters{get{
#if PROBES
    if(Program.IsSelfTest&&TestMaxDraftCharacters.HasValue)return TestMaxDraftCharacters.Value;
#endif
    return MaxDraftCharacters;
}}
static void ValidateDraftLength(int count){if(count<0||count>EffectiveMaxCharacters)throw new InvalidDataException("Recovery document is too large");}
static readonly object gate=new object();static readonly Dictionary<string,int> hardVersions=new Dictionary<string,int>();static readonly SemaphoreSlim writer=new SemaphoreSlim(1,1);static readonly Dictionary<string,CancellationTokenSource> pendingWriters=new Dictionary<string,CancellationTokenSource>();static readonly string owner=Guid.NewGuid().ToString("N");static FileStream ownerLock;static string lockRoot;internal static Exception LastError;
#if !PROBES
internal const bool Enabled=true;
#endif
internal static string Root {get{
#if PROBES
    if(TestRoot!=null)return TestRoot;
#endif
    return Path.Combine(AppDataPaths.Root,"Recovery");
}}
static string Target(string root,string ownerId,string id){return Path.Combine(root,ownerId+"-"+id+".draft");}
static string Target(string id){return Target(Root,owner,id);}
static FileStream AcquireOwnerLock(string root,string id){return new FileStream(Path.Combine(root,id+".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
static void OwnerLock(string root){lock(gate){if(ownerLock!=null&&lockRoot==root)return;if(ownerLock!=null){ownerLock.Dispose();ownerLock=null;}Directory.CreateDirectory(root);ownerLock=AcquireOwnerLock(root,owner);lockRoot=root;}}
static FileStream OpenDraft(string path){return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);}
static readonly Dictionary<string,bool> localRestores=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
internal static bool TryClaimForRestore(string sourceFile,out string claimedFile,out string recordId){
    claimedFile=null;recordId=null;
    if(!Enabled)return false;
    try{
        ValidatePath(sourceFile);
        string id=RecordId(sourceFile),root=Root;
        if(IsSessionId(id))return false;
        string target=Target(root,owner,id);
        lock(gate){
            bool claimed;
            if(localRestores.TryGetValue(target,out claimed)&&claimed)return false;
            using(var source=OpenDraft(sourceFile)){
                OwnerLock(root);
                if(IsOwnFile(sourceFile))target=sourceFile;
                else{
                    string sourceOwner=Path.GetFileName(sourceFile).Substring(0,32);
                    using(var abandoned=AcquireOwnerLock(root,sourceOwner))File.Move(sourceFile,target);
                }
            }
            localRestores[target]=true;
            claimedFile=target;recordId=id;
            return true;
        }
    }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}catch(System.Security.SecurityException){}
    return false;
}
internal static void RelinquishRestore(string sourceFile,string claimedFile){
    lock(gate){
        bool claimed;
        if(!localRestores.TryGetValue(claimedFile,out claimed)||!claimed)return;
        localRestores[claimedFile]=false;
        if(String.Equals(sourceFile,claimedFile,StringComparison.OrdinalIgnoreCase))return;
        try{
            using(var abandoned=AcquireOwnerLock(Root,Path.GetFileName(sourceFile).Substring(0,32)))File.Move(claimedFile,sourceFile);
            localRestores.Remove(claimedFile);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
    }
}
static bool ListedDraft(string file){
    lock(gate){if(localRestores.ContainsKey(file))return true;}
    return !OwnerIsLive(file);
}
static void Put(BinaryWriter output,string value){byte[] bytes=Encoding.UTF8.GetBytes(value??"");if(bytes.Length>128*1024)throw new InvalidDataException("Recovery metadata is too long");output.Write(bytes.Length);output.Write(bytes);}
static string Get(BinaryReader input){int count=input.ReadInt32();if(count<0||count>128*1024)throw new InvalidDataException("Invalid recovery metadata");byte[] bytes=input.ReadBytes(count);if(bytes.Length!=count)throw new EndOfStreamException();return new UTF8Encoding(false,true).GetString(bytes);}
const int FormatVersion=5;
static void WriteHeader(BinaryWriter output,RecoveryRecord record,int count){
    output.Write(Magic);output.Write(FormatVersion);Put(output,record.Name);Put(output,record.OriginalPath);output.Write(record.PlainText);output.Write(record.CodePage);output.Write(record.Bom);Put(output,record.Newline);output.Write(record.Caret);Put(output,record.Fingerprint);output.Write((record.Clean?1:0)|(record.Active?2:0));output.Write(record.ExplicitCodePage);Put(output,record.RecoveryOriginalPath);output.Write(DateTime.UtcNow.Ticks);output.Write(count);
}
static void CancelPending(CancellationTokenSource pending){if(pending!=null)try{pending.Cancel();}catch(ObjectDisposedException){}}
static int HardVersion(string id){int value;hardVersions.TryGetValue(id,out value);return value;}
static int InvalidateWrites(string id,out CancellationTokenSource pending){int value=HardVersion(id)+1;hardVersions[id]=value;pendingWriters.TryGetValue(id,out pending);return value;}
internal static Task<bool> WriteAsync(string id,RecoveryRecord record,ITextSource snapshot,string text){
    if(!Enabled)return Task.FromResult(false);int revision;CancellationTokenSource previous;var pending=new CancellationTokenSource();
    lock(gate){revision=HardVersion(id);pendingWriters.TryGetValue(id,out previous);pendingWriters[id]=pending;}
    CancelPending(previous);string root=Root,target=Target(root,owner,id);return SaveAsync(id,revision,root,target,record,snapshot,text,pending);
}
internal static bool WriteSync(string id,RecoveryRecord record,ITextSource snapshot,string text){
    return WriteSyncCore(id,record,snapshot,text,true);
}
internal static string NewDraftId(){
    string id;
    do{id=Guid.NewGuid().ToString("N");}while(IsSessionId(id));
    return id;
}
internal static bool WriteOfferedDraft(RecoveryRecord record){
    return WriteSyncCore(NewDraftId(),record,null,record.Text,false);
}
static bool WriteSyncCore(string id,RecoveryRecord record,ITextSource snapshot,string text,bool owned){
    if(!Enabled)return false;
    int revision=0;
    if(owned){CancellationTokenSource pending;lock(gate){revision=InvalidateWrites(id,out pending);}CancelPending(pending);}
    string root=Root,target=Target(root,owned?owner:Guid.NewGuid().ToString("N"),id),temp=null;
    try{
        int count=snapshot!=null?snapshot.TextLength:(text==null?0:text.Length);
        ValidateDraftLength(count);
        if(owned)OwnerLock(root);else Directory.CreateDirectory(root);
        temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var output=new BinaryWriter(stream,Encoding.UTF8)){
            WriteHeader(output,record,count);
            using(var reader=snapshot!=null?snapshot.CreateReader():new StringReader(text)){
                char[] chars=new char[16384];byte[] bytes=new byte[chars.Length*2];int read;
                while((read=reader.Read(chars,0,chars.Length))>0){Buffer.BlockCopy(chars,0,bytes,0,read*2);output.Write(bytes,0,read*2);}
            }
            output.Flush();stream.Flush(true);
        }
        if(owned){lock(gate){if(HardVersion(id)!=revision)return false;if(File.Exists(target))File.Replace(temp,target,null);else File.Move(temp,target);}}
        else File.Move(temp,target);
        temp=null;LastError=null;return true;
    }catch(Exception error){LastError=error;}finally{if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    return false;
}
static async Task<bool> SaveAsync(string id,int revision,string root,string target,RecoveryRecord record,ITextSource snapshot,string text,CancellationTokenSource pending){
    bool acquired=false,committed=false;
    try{
        await writer.WaitAsync(pending.Token).ConfigureAwait(false);acquired=true;
        bool latest;
        lock(gate){CancellationTokenSource queued;latest=pendingWriters.TryGetValue(id,out queued)&&Object.ReferenceEquals(queued,pending);if(latest)pendingWriters.Remove(id);}
        if(latest)await Task.Run(delegate{
            string temp=null;
            try{
#if PROBES
                var started=TestWriteStarted;if(started!=null)started(id);
#endif
                lock(gate){if(HardVersion(id)!=revision)return;}
                int count=snapshot!=null?snapshot.TextLength:(text==null?0:text.Length);ValidateDraftLength(count);OwnerLock(root);
                temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))using(var output=new BinaryWriter(stream,Encoding.UTF8)){
                    WriteHeader(output,record,count);
                    using(var reader=snapshot!=null?snapshot.CreateReader():new StringReader(text)){char[] chars=new char[16384];byte[] bytes=new byte[chars.Length*2];int read;while((read=reader.Read(chars,0,chars.Length))>0){lock(gate){if(HardVersion(id)!=revision)return;}Buffer.BlockCopy(chars,0,bytes,0,read*2);output.Write(bytes,0,read*2);}}
                    output.Flush();stream.Flush(true);
                }
                lock(gate){if(HardVersion(id)!=revision)return;if(File.Exists(target))File.Replace(temp,target,null);else File.Move(temp,target);temp=null;committed=true;}
                LastError=null;
            }catch(Exception error){LastError=error;}
            finally{if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }).ConfigureAwait(false);
    }catch(OperationCanceledException){}
    finally{if(acquired)writer.Release();lock(gate){CancellationTokenSource queued;if(pendingWriters.TryGetValue(id,out queued)&&Object.ReferenceEquals(queued,pending))pendingWriters.Remove(id);}pending.Dispose();}
    return committed;
}
internal static void Remove(string id){if(!Enabled)return;string target=Target(id);CancellationTokenSource pending;lock(gate){localRestores.Remove(target);InvalidateWrites(id,out pending);try{File.Delete(target);}catch(IOException){}catch(UnauthorizedAccessException){}}CancelPending(pending);}
static bool OwnerIsLive(string file){string name=Path.GetFileName(file);if(name.Length<33)return true;return OwnerLockIsLive(Path.Combine(Path.GetDirectoryName(file),name.Substring(0,32)+".lock"));}
static FileStream OpenOwnerLock(string file,FileOptions options){return new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None,4096,options);}
static bool OwnerLockIsLive(string file){try{using(var stream=OpenOwnerLock(file,FileOptions.None))return false;}catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}catch(IOException){return true;}catch(UnauthorizedAccessException){return true;}}
static RecoveryRecord Header(BinaryReader input,string path){if(input.ReadInt32()!=Magic)throw new InvalidDataException("Unknown recovery format");int version=input.ReadInt32();if(version<1||version>FormatVersion)throw new InvalidDataException("Unknown recovery format");var record=new RecoveryRecord {File=path,Name=Get(input),OriginalPath=Get(input),PlainText=input.ReadBoolean(),CodePage=input.ReadInt32(),Bom=input.ReadBoolean(),Newline=Get(input)};if(version>=2){record.Caret=input.ReadInt32();record.Fingerprint=Get(input);}if(version>=3){int flags=input.ReadInt32();record.Clean=(flags&1)!=0;record.Active=(flags&2)!=0;}if(version>=4){record.ExplicitCodePage=input.ReadInt32();}if(version>=5)record.RecoveryOriginalPath=Get(input);long ticks=input.ReadInt64();record.Updated=new DateTime(ticks,DateTimeKind.Utc);record.Characters=input.ReadInt32();if(record.Characters<0||record.Characters>EffectiveMaxCharacters||input.BaseStream.Length-input.BaseStream.Position!=record.Characters*2L)throw new InvalidDataException("Incomplete recovery document");return record;}
static string[] DraftFiles(string pattern){try{return Directory.GetFiles(Root,pattern);}catch(IOException error){LastError=error;}catch(UnauthorizedAccessException error){LastError=error;}return new string[0];}
internal static List<RecoveryRecord> List(){var result=new List<RecoveryRecord>();if(!Enabled||!Directory.Exists(Root))return result;foreach(string path in DraftFiles("*.draft")){try{ValidatePath(path);if(IsSessionId(RecordId(path)))continue;if(!ListedDraft(path))continue;using(var stream=OpenDraft(path))using(var input=new BinaryReader(stream,Encoding.UTF8))result.Add(Header(input,path));}catch(InvalidDataException){}catch(IOException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}}result.Sort(delegate(RecoveryRecord a,RecoveryRecord b){return b.Updated.CompareTo(a.Updated);});var seen=new HashSet<string>();result.RemoveAll(delegate(RecoveryRecord record){return !seen.Add(RecordId(record.File));});return result;}
internal static int PurgeOlderThan(TimeSpan age){if(age<=TimeSpan.Zero||!Enabled||!Directory.Exists(Root))return 0;DateTime cutoff=DateTime.UtcNow-age;int removed=0;foreach(string path in DraftFiles("*.draft")){try{ValidatePath(path);if(IsSessionId(RecordId(path)))continue;if(OwnerIsLive(path))continue;if(File.GetLastWriteTimeUtc(path)>=cutoff)continue;bool empty;using(var stream=OpenDraft(path))using(var input=new BinaryReader(stream,Encoding.UTF8)){var header=Header(input,path);empty=header.Characters==0&&String.IsNullOrEmpty(header.OriginalPath)&&String.IsNullOrEmpty(header.RecoveryOriginalPath);}if(!empty)continue;File.Delete(path);if(!File.Exists(path))removed++;}catch(InvalidDataException){}catch(IOException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}}PurgeOrphanOwnerLocks();return removed;}
static void PurgeOrphanOwnerLocks(){
    var orphaned=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    try{
        foreach(string file in Directory.EnumerateFiles(Root,"*.lock")){
            string id=Path.GetFileNameWithoutExtension(file);Guid parsed;
            if(id.Length!=32||!Guid.TryParseExact(id,"N",out parsed)||String.Equals(id,owner,StringComparison.OrdinalIgnoreCase))continue;
            try{if((File.GetAttributes(file)&FileAttributes.ReparsePoint)==0&&!OwnerLockIsLive(file))orphaned[id]=file;}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        if(orphaned.Count==0)return;
        foreach(string file in Directory.EnumerateFiles(Root,"*.draft")){
            string name=Path.GetFileName(file);
            if(name.Length>33&&name[32]=='-')orphaned.Remove(name.Substring(0,32));
        }
    }catch(IOException){return;}catch(UnauthorizedAccessException){return;}
    foreach(string file in orphaned.Values){
        try{using(var stream=OpenOwnerLock(file,FileOptions.DeleteOnClose)){} }
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
static void ValidatePath(string file){string root=Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;string full=Path.GetFullPath(file);if(!full.StartsWith(root,StringComparison.OrdinalIgnoreCase)||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(full),@"^[a-f0-9]{32}-[a-f0-9]{32}\.draft$"))throw new InvalidDataException("Invalid recovery path");}
internal static RecoveryRecord Read(string file){ValidatePath(file);using(var stream=OpenDraft(file))using(var input=new BinaryReader(stream,Encoding.UTF8)){var record=Header(input,file);char[] chars=new char[record.Characters];byte[] buffer=new byte[32768];int offset=0;while(offset<chars.Length){int wanted=Math.Min(buffer.Length,(chars.Length-offset)*2),read=0;while(read<wanted){int got=input.Read(buffer,read,wanted-read);if(got==0)throw new EndOfStreamException();read+=got;}Buffer.BlockCopy(buffer,0,chars,offset*2,read);offset+=read/2;}record.Text=new string(chars);return record;}}
internal static string RecordId(string file){string name=Path.GetFileNameWithoutExtension(file);if(name.Length!=65)throw new InvalidDataException("Invalid recovery ID");return name.Substring(33);}
const string sessionPrefix="5e5510";
const int sessionGroupChars=12,sessionOrderChars=6,sessionIndexChars=8;
internal static string SessionId(string group,int order,int index){return sessionPrefix+(group??new string('0',sessionGroupChars))+order.ToString("x6",System.Globalization.CultureInfo.InvariantCulture).PadLeft(sessionOrderChars,'0')+index.ToString("x8",System.Globalization.CultureInfo.InvariantCulture).PadLeft(sessionIndexChars,'0');}
internal static bool IsSessionId(string id){if(id==null||id.Length!=32||!id.StartsWith(sessionPrefix,StringComparison.Ordinal))return false;for(int i=sessionPrefix.Length;i<id.Length;i++){char c=id[i];if(!(c>='0'&&c<='9')&&!(c>='a'&&c<='f'))return false;}return true;}
static bool SessionParts(string id,out string group,out int order,out int index){group=null;order=0;index=0;if(!IsSessionId(id))return false;group=id.Substring(sessionPrefix.Length,sessionGroupChars);if(!Int32.TryParse(id.Substring(sessionPrefix.Length+sessionGroupChars,sessionOrderChars),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out order))return false;if(!Int32.TryParse(id.Substring(sessionPrefix.Length+sessionGroupChars+sessionOrderChars,sessionIndexChars),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out index))return false;return true;}
internal static List<RecoveryRecord> ReadSessions(HashSet<string> capturedGroups=null,HashSet<string> activeGroups=null){
    var result=new List<RecoveryRecord>();if(!Enabled||!Directory.Exists(Root))return result;
    foreach(string path in DraftFiles("*.draft")){
        try{
            ValidatePath(path);string group;int order,index;
            if(!SessionParts(RecordId(path),out group,out order,out index))continue;
            if(activeGroups!=null&&activeGroups.Contains(group))continue;
            if(!(capturedGroups!=null&&capturedGroups.Contains(group)&&IsOwnFile(path))&&OwnerIsLive(path))continue;
            using(var stream=OpenDraft(path))using(var input=new BinaryReader(stream,Encoding.UTF8)){
                var record=Header(input,path);record.SessionGroup=group;record.SessionOrder=order;record.SessionIndex=index;result.Add(record);
            }
        }catch(InvalidDataException){}catch(IOException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}
    }
    result.Sort(delegate(RecoveryRecord a,RecoveryRecord b){return String.CompareOrdinal(RecordId(a.File),RecordId(b.File));});
    return result;
}
internal static void ClearSessions(){
    if(!Enabled||!Directory.Exists(Root))return;
    foreach(string path in DraftFiles("*.draft")){
        try{ValidatePath(path);if(!IsSessionId(RecordId(path)))continue;if(OwnerIsOtherLive(path))continue;File.Delete(path);}catch(InvalidDataException){}catch(IOException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}
    }
}
static bool IsOwnFile(string file){return Path.GetFileName(file).StartsWith(owner+"-",StringComparison.Ordinal);}
static bool OwnerIsOtherLive(string file){return !IsOwnFile(file)&&OwnerIsLive(file);}
internal static bool WriteSession(string group,int order,int index,RecoveryRecord record,ITextSource snapshot,string text){return WriteSync(SessionId(group,order,index),record,snapshot,text);}
internal static void DiscardSession(string file){try{ValidatePath(file);File.Delete(file);}catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}}
internal static void DropOwnGroup(string group){
    if(!Enabled||String.IsNullOrEmpty(group))return;
    try{
        if(!Directory.Exists(Root))return;
        foreach(string path in DraftFiles(owner+"-*.draft")){
            try{
                ValidatePath(path);string draftGroup;int order,index;
                if(SessionParts(RecordId(path),out draftGroup,out order,out index)&&String.Equals(draftGroup,group,StringComparison.Ordinal))File.Delete(path);
            }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
        }
    }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
}
internal static void DropOwnSessions(){
    if(!Enabled||!Directory.Exists(Root))return;
    foreach(string path in DraftFiles(owner+"-*.draft")){
        try{ValidatePath(path);if(!IsSessionId(RecordId(path)))continue;File.Delete(path);}catch(InvalidDataException){}catch(IOException){}catch(ArgumentException){}catch(UnauthorizedAccessException){}
    }
}
internal static void DiscardGroup(string id){if(!Enabled||!Directory.Exists(Root)||!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[a-f0-9]{32}$"))return;foreach(string file in DraftFiles("*-"+id+".draft")){try{ValidatePath(file);lock(gate){bool claimed;if(localRestores.TryGetValue(file,out claimed)?claimed:OwnerIsLive(file))continue;File.Delete(file);localRestores.Remove(file);}}catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}}}
internal static void Discard(string file){ValidatePath(file);if(OwnerIsLive(file))throw new IOException("This document belongs to a running editor");File.Delete(file);}
#if PROBES
internal static void ReleaseTestOwner(){if(!Program.IsSelfTest)throw new InvalidOperationException();lock(gate){if(ownerLock!=null)ownerLock.Dispose();ownerLock=null;lockRoot=null;}}
#endif
}
}
