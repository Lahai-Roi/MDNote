using System;using System.IO;using System.Security.Cryptography;using System.Threading;using System.Text;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
// Compact clean baseline for large documents (>= 512K UTF-16 chars = 1 MB of string text):
// replaces the duplicate in-memory `saved` string with an immutable versionless RopeTextSource
// snapshot (shares unchanged rope nodes copy-on-write with the live TextDocument) plus a
// WeakReference fast path to Document.Version so the change chain is never pinned.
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
        // CreateSnapshot(0, TextLength) uses Rope.GetRange + 1-arg RopeTextSource (no Version retained).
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
internal class SaveConflictException:IOException {internal readonly string ObservedVersion;internal SaveConflictException():base(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"파일을 연 뒤 다른 창이나 프로그램에서 내용이 변경되었습니다. 다른 이름으로 저장하여 두 버전을 보존해 주세요.")) {}internal SaveConflictException(string message):base(message) {}internal SaveConflictException(string message,string observedVersion):base(message){ObservedVersion=observedVersion;}}
/* A Save As onto a file another tab or window already holds would leave two editors on one path
   (UI bug hunt 4 item 2). It derives from SaveConflictException so a caller that already treats a
   refused same-file write as a save conflict keeps working; SaveAsync answers it with its own
   "already open" message instead of the "save as another name?" prompt. */
internal sealed class SaveTargetInUseException:SaveConflictException {internal SaveTargetInUseException():base(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"이 파일은 다른 탭이나 창에서 이미 열려 있습니다. 그 탭이나 창에서 저장해 주세요.")) {}}
internal static class FileVersion {
internal static string Of(byte[] bytes){using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(bytes));}
internal static string Read(string path){if(!File.Exists(path))return "missing";using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(stream));}
}
internal sealed class SaveLease:IDisposable {readonly Mutex gate;bool owned;internal SaveLease(string path){string id=FileVersion.Of(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())).Replace('/','_').Replace('+','-');gate=new Mutex(false,"Local\\MDNote-save-"+id);try{owned=gate.WaitOne(5000);}catch(AbandonedMutexException){owned=true;}if(!owned){gate.Dispose();throw new IOException(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"다른 창에서 이 파일을 저장하고 있습니다. 잠시 후 다시 저장해 주세요."));}}public void Dispose(){if(owned){owned=false;gate.ReleaseMutex();}gate.Dispose();}}
public partial class MainWindow {
string documentFingerprint,documentFingerprintPath;
/* one prompt per save (UI bug hunt 4 item 3): the conflict retry the user approved carries that
   path and exact observed disk version as its own parameters, and a write to it replaces only
   that version. Nothing is stored on the window, so a save started meanwhile or a newer external
   write still checks the file it is about to replace. */
bool CheckSaveConflict(string target,string approvedPath,string approvedVersion,string expectedPath=null,string expectedVersion=null){
    string full=System.IO.Path.GetFullPath(target);
    string baseline=null;
    if(documentFingerprint!=null&&documentFingerprintPath!=null&&String.Equals(full,documentFingerprintPath,StringComparison.OrdinalIgnoreCase))baseline=documentFingerprint;
    else if(expectedPath!=null&&expectedVersion!=null&&String.Equals(full,expectedPath,StringComparison.OrdinalIgnoreCase))baseline=expectedVersion;
    else if(approvedPath!=null&&approvedVersion!=null&&String.Equals(full,approvedPath,StringComparison.OrdinalIgnoreCase))baseline=approvedVersion;
    if(baseline==null)return false;
    string actual=FileVersion.Read(target);
    if(String.Equals(actual,baseline,StringComparison.Ordinal))return String.Equals(actual,"missing",StringComparison.Ordinal);
    if(approvedPath!=null&&approvedVersion!=null&&String.Equals(full,approvedPath,StringComparison.OrdinalIgnoreCase)&&String.Equals(actual,approvedVersion,StringComparison.Ordinal))return String.Equals(actual,"missing",StringComparison.Ordinal);
    throw new SaveConflictException(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"파일을 연 뒤 다른 창이나 프로그램에서 내용이 변경되었습니다. 다른 이름으로 저장하여 두 버전을 보존해 주세요."),actual);
}
}
}
