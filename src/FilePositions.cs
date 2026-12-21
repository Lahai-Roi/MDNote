using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using System.Xml;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal sealed class FilePositionEntry {
    internal string Path="";
    internal int Line=1,Column,TopLine=1;
    internal double TopOffset,HorizontalOffset;
    internal long UpdatedTicks,TouchTicks;
    internal bool TouchOnly;
    internal FilePositionEntry Copy(){return new FilePositionEntry {Path=Path,Line=Line,Column=Column,TopLine=TopLine,TopOffset=TopOffset,HorizontalOffset=HorizontalOffset,UpdatedTicks=UpdatedTicks,TouchTicks=TouchTicks,TouchOnly=TouchOnly};}
}
internal static class FilePositionStore {
    internal const int Capacity=200;
#if PROBES
    internal static string TestFilePositionsPath=null;
#endif
    internal static string FilePath {get{
#if PROBES
        if(TestFilePositionsPath!=null)return TestFilePositionsPath;
        if(Program.IsSelfTest)return null;
#else
        if(Program.IsSelfTest)return null;
#endif
        return System.IO.Path.Combine(AppDataPaths.Root,"file-positions.xml");
    }}
    internal static string Normalize(string path){
        if(String.IsNullOrEmpty(path)||path.Length>520)return null;
        try{if(!System.IO.Path.IsPathRooted(path))return null;string full=System.IO.Path.GetFullPath(path);return full.Length>520?null:full;}
        catch(ArgumentException){return null;}catch(NotSupportedException){return null;}catch(System.Security.SecurityException){return null;}catch(PathTooLongException){return null;}
    }
    static System.Threading.Mutex fileMutex;
    internal static FilePositionLock Lock(){
        if(fileMutex==null){try{fileMutex=new System.Threading.Mutex(false,"Local\\MDNote-file-positions");}catch(Exception){return FilePositionLock.Unavailable;}}
        try{return fileMutex.WaitOne(500)?FilePositionLock.Acquired:FilePositionLock.TimedOut;}
        catch(System.Threading.AbandonedMutexException){return FilePositionLock.Acquired;}
        catch(UnauthorizedAccessException){return FilePositionLock.Unavailable;}
    }
    internal static void Unlock(FilePositionLock state){
        var mutex=fileMutex;if(state!=FilePositionLock.Acquired||mutex==null)return;
        try{mutex.ReleaseMutex();}catch(ApplicationException){}
    }
    static bool FiniteOffset(double value){return !Double.IsNaN(value)&&!Double.IsInfinity(value)&&value>=0&&value<=1e9;}
    static FilePositionEntry Parse(XmlElement element){
        string path=Normalize(element.GetAttribute("path"));if(path==null)return null;
        var entry=new FilePositionEntry {Path=path};
        long ticks;double topOffset,left;
        if(!Int32.TryParse(element.GetAttribute("line"),NumberStyles.Integer,CultureInfo.InvariantCulture,out entry.Line)||entry.Line<1)return null;
        if(!Int32.TryParse(element.GetAttribute("col"),NumberStyles.Integer,CultureInfo.InvariantCulture,out entry.Column)||entry.Column<0)return null;
        if(!Int32.TryParse(element.GetAttribute("top"),NumberStyles.Integer,CultureInfo.InvariantCulture,out entry.TopLine)||entry.TopLine<1)return null;
        if(!Double.TryParse(element.GetAttribute("topOffset"),NumberStyles.Float,CultureInfo.InvariantCulture,out topOffset)||!FiniteOffset(topOffset))return null;
        if(!Double.TryParse(element.GetAttribute("left"),NumberStyles.Float,CultureInfo.InvariantCulture,out left)||!FiniteOffset(left))return null;
        if(!Int64.TryParse(element.GetAttribute("ticks"),NumberStyles.Integer,CultureInfo.InvariantCulture,out ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks)return null;
        entry.TopOffset=topOffset;entry.HorizontalOffset=left;entry.UpdatedTicks=ticks;
        return entry;
    }
    internal static Dictionary<string,FilePositionEntry> Read(string file,out bool ioFailure){
        ioFailure=false;
        var map=new Dictionary<string,FilePositionEntry>(StringComparer.OrdinalIgnoreCase);
        try{
            if(!File.Exists(file))return map;
            var doc=new XmlDocument {XmlResolver=null};
            using(var reader=XmlReader.Create(file,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=512*1024}))doc.Load(reader);
            var root=doc.DocumentElement;if(root==null||root.Name!="MDNotePositions")return map;
            foreach(XmlNode node in root.ChildNodes){
                var element=node as XmlElement;if(element==null||element.Name!="File")continue;
                var entry=Parse(element);if(entry==null)continue;
                FilePositionEntry old;
                if(!map.TryGetValue(entry.Path,out old)||old.UpdatedTicks<entry.UpdatedTicks)map[entry.Path]=entry;
            }
        }catch(IOException){ioFailure=true;map.Clear();}
        catch(UnauthorizedAccessException){ioFailure=true;map.Clear();}
        catch(XmlException){map.Clear();}
        return map;
    }
    internal static string Serialize(Dictionary<string,FilePositionEntry> map){
        var list=new List<FilePositionEntry>(map.Values);
        list.Sort(delegate(FilePositionEntry a,FilePositionEntry b){return b.UpdatedTicks.CompareTo(a.UpdatedTicks);});
        if(list.Count>Capacity)list.RemoveRange(Capacity,list.Count-Capacity);
        var doc=new XmlDocument();var root=doc.CreateElement("MDNotePositions");doc.AppendChild(root);
        foreach(var entry in list){
            var element=doc.CreateElement("File");
            element.SetAttribute("path",entry.Path);
            element.SetAttribute("line",entry.Line.ToString(CultureInfo.InvariantCulture));
            element.SetAttribute("col",entry.Column.ToString(CultureInfo.InvariantCulture));
            element.SetAttribute("top",entry.TopLine.ToString(CultureInfo.InvariantCulture));
            element.SetAttribute("topOffset",entry.TopOffset.ToString("R",CultureInfo.InvariantCulture));
            element.SetAttribute("left",entry.HorizontalOffset.ToString("R",CultureInfo.InvariantCulture));
            element.SetAttribute("ticks",entry.UpdatedTicks.ToString(CultureInfo.InvariantCulture));
            root.AppendChild(element);
        }
        return doc.OuterXml;
    }
}
internal enum FilePositionLock {Acquired,TimedOut,Unavailable}
internal sealed class FilePositionBook {
    readonly Dictionary<string,FilePositionEntry> dirty=new Dictionary<string,FilePositionEntry>(StringComparer.OrdinalIgnoreCase);
    long lastObservedTick;
    internal int DirtyCount {get{return dirty.Count;}}
    void Observe(Dictionary<string,FilePositionEntry> disk){foreach(var entry in disk.Values)if(entry.UpdatedTicks>lastObservedTick)lastObservedTick=entry.UpdatedTicks;}
    internal void Note(FilePositionEntry entry){
        entry.UpdatedTicks=Math.Max(entry.UpdatedTicks,Math.Min(DateTime.MaxValue.Ticks,lastObservedTick+1));
        if(entry.UpdatedTicks>lastObservedTick)lastObservedTick=entry.UpdatedTicks;
        entry.TouchOnly=false;entry.TouchTicks=0;
        dirty[entry.Path]=entry;
    }
    internal void Touch(string fullPath,long ticks){
        string key=FilePositionStore.Normalize(fullPath);if(key==null)return;
        long next=Math.Max(ticks,Math.Min(DateTime.MaxValue.Ticks,lastObservedTick+1));
        if(next>lastObservedTick)lastObservedTick=next;
        FilePositionEntry existing;
        if(dirty.TryGetValue(key,out existing)){
            if(existing.TouchOnly&&next>existing.UpdatedTicks)existing.UpdatedTicks=next;
            if(next>existing.TouchTicks)existing.TouchTicks=next;
        }else dirty[key]=new FilePositionEntry {Path=key,UpdatedTicks=next,TouchTicks=next,TouchOnly=true};
    }
    internal void Discard(){dirty.Clear();}
    internal FilePositionEntry Find(string fullPath){
        string key=FilePositionStore.Normalize(fullPath);if(key==null)return null;
        FilePositionEntry best;dirty.TryGetValue(key,out best);
        if(best!=null&&best.TouchOnly)best=null;
        string file=FilePositionStore.FilePath;
        if(file!=null){
            var held=FilePositionStore.Lock();
            try{
                bool ioFailure;var disk=FilePositionStore.Read(file,out ioFailure);FilePositionEntry other;Observe(disk);
                if(disk.TryGetValue(key,out other)&&(best==null||other.UpdatedTicks>best.UpdatedTicks)){
                    if(best!=null)dirty.Remove(key);
                    best=other;
                }
            }finally{FilePositionStore.Unlock(held);}
        }
        return best==null?null:best.Copy();
    }
    internal bool Flush(){
        if(dirty.Count==0)return true;
        string file=FilePositionStore.FilePath;if(file==null)return false;
        var held=FilePositionStore.Lock();if(held==FilePositionLock.TimedOut)return false;
        try{
            bool ioFailure;var disk=FilePositionStore.Read(file,out ioFailure);if(ioFailure)return false;
            Observe(disk);
            bool changed=false;
            foreach(var pair in dirty){
                FilePositionEntry old;
                if(pair.Value.TouchOnly){
                    if(disk.TryGetValue(pair.Key,out old)&&old.UpdatedTicks<pair.Value.UpdatedTicks){old.UpdatedTicks=pair.Value.UpdatedTicks;changed=true;}
                    continue;
                }
                if(disk.TryGetValue(pair.Key,out old)&&old.UpdatedTicks>=pair.Value.UpdatedTicks){
                    if(pair.Value.TouchTicks>old.UpdatedTicks){old.UpdatedTicks=pair.Value.TouchTicks;changed=true;}
                    continue;
                }
                var copy=pair.Value.Copy();
                if(copy.TouchTicks>copy.UpdatedTicks)copy.UpdatedTicks=copy.TouchTicks;
                disk[pair.Key]=copy;changed=true;
            }
            if(changed){
                try{ViewPreferences.Save(file,FilePositionStore.Serialize(disk));}
                catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
            }
            dirty.Clear();return true;
        }finally{FilePositionStore.Unlock(held);}
    }
}
public partial class MainWindow {
    readonly FilePositionBook filePositions=new FilePositionBook();
    bool filePositionFlushQueued;
    void SetRememberFilePosition(bool value){
        rememberFilePosition=value;if(rememberFilePositionToggle!=null)rememberFilePositionToggle.IsChecked=value;
        if(!value)filePositions.Discard();
        SyncOtherWindowPreferences(delegate(MainWindow other){
            other.rememberFilePosition=value;
            if(other.rememberFilePositionToggle!=null)other.rememberFilePositionToggle.IsChecked=value;
            if(!value)other.filePositions.Discard();
            if(other.savedPreferences!=null){other.savedPreferences.RememberFilePosition=value;other.lastPreferences=null;}
        });
        SavePreferences();
    }
    static FilePositionEntry ReadFilePosition(SourceEditor editor,TextDocument doc){
        int offset=Math.Max(0,Math.Min(editor.CaretOffset,doc.TextLength));
        DocumentLine line=doc.GetLineByOffset(offset);
        var entry=new FilePositionEntry {Line=line.LineNumber,Column=offset-line.Offset};
        try{
            var view=editor.TextArea.TextView;double vertical=Math.Max(0,editor.VerticalOffset);
            DocumentLine top=view.GetDocumentLineByVisualTop(vertical);
            if(top!=null){entry.TopLine=top.LineNumber;entry.TopOffset=Math.Max(0,vertical-view.GetVisualTopByDocumentLine(top.LineNumber));}
        }catch(InvalidOperationException){}
        double horizontal=editor.HorizontalOffset;
        entry.HorizontalOffset=horizontal>0&&horizontal<=1e9?horizontal:0;
        return entry;
    }
    internal void CaptureCurrentFilePosition(string targetPath=null){CaptureFilePosition(targetPath,false);}
    void CaptureFilePosition(string targetPath,bool force){
        if(!rememberFilePosition||loading||!surfacesReady||source==null||Object.ReferenceEquals(source,releasedSource)||activeDocument==null||!documents.Contains(activeDocument)||activeDocument.PositionPending||HasUnsavedChanges)return;
        string full=FilePositionStore.Normalize(targetPath??path);if(full==null)return;
        var doc=source.Document;if(doc==null)return;
        var tab=activeDocument;
        if(!force&&ViewAtFilePositionBaseline(tab,source,doc))return;
        tab.ViewBaselineVersion=null;
        var entry=ReadFilePosition(source,doc);entry.Path=full;entry.UpdatedTicks=DateTime.UtcNow.Ticks;
        filePositions.Note(entry);QueueFilePositionFlush();
    }
    static bool ViewAtFilePositionBaseline(DocumentTab tab,SourceEditor editor,TextDocument doc){
        if(tab.ViewBaselineVersion==null||!Object.ReferenceEquals(doc.Version,tab.ViewBaselineVersion.Target)||editor.CaretOffset!=tab.ViewBaselineCaret||editor.SelectionLength!=0)return false;
        var scroll=editor.TextArea.TextView.ScrollOffset;
        return Math.Abs(scroll.Y-tab.ViewBaselineTop)<=.5&&Math.Abs(scroll.X-tab.ViewBaselineLeft)<=.5;
    }
    void MarkFilePositionBaseline(DocumentTab tab){
        if(tab==null||source==null||source.Document==null||!Object.ReferenceEquals(tab,activeDocument))return;
        var scroll=source.TextArea.TextView.ScrollOffset;
        tab.ViewBaselineVersion=new WeakReference(source.Document.Version);tab.ViewBaselineCaret=source.CaretOffset;tab.ViewBaselineTop=scroll.Y;tab.ViewBaselineLeft=scroll.X;
    }
    internal bool FlushFilePositions(){return rememberFilePosition&&filePositions.Flush();}
    void QueueFilePositionFlush(){
        if(filePositionFlushQueued||filePositions.DirtyCount==0)return;
        filePositionFlushQueued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{filePositionFlushQueued=false;FlushFilePositions();}));
    }
    void SaveFilePositionAfterPublish(bool force=false){CaptureFilePosition(null,force);}
    void CaptureAndFlushFilePositions(){
        if(!rememberFilePosition)return;
        CaptureFilePosition(null,false);
        FlushFilePositions();
    }
    void OnFilePositionClosing(object sender,System.ComponentModel.CancelEventArgs args){
        if(!args.Cancel)CaptureAndFlushFilePositions();
    }
    internal static int ClampFilePositionOffset(TextDocument doc,int lineNumber,int column){
        DocumentLine line=doc.GetLineByNumber(Math.Max(1,Math.Min(lineNumber,doc.LineCount)));
        int col=Math.Max(0,Math.Min(column,line.Length));
        return ClampCaretOffset(doc,line.Offset+col);
    }
    internal static int ClampCaretOffset(TextDocument document,int offset){
        offset=Math.Max(0,Math.Min(offset,document.TextLength));
        if(offset>0&&offset<document.TextLength&&Char.IsLowSurrogate(document.GetCharAt(offset))&&Char.IsHighSurrogate(document.GetCharAt(offset-1)))offset--;
        return offset;
    }
    internal static void SelectClamped(SourceEditor editor,int start,int length){
        var document=editor.Document;
        int from=ClampCaretOffset(document,start);
        int to=length>0?Math.Max(from,ClampCaretOffset(document,start+length)):from;
        editor.Select(from,to-from);
    }
    static void ApplyFilePositionScroll(SourceEditor editor,TextDocument doc,FilePositionEntry entry){
        var view=editor.TextArea.TextView;
        try{
            view.EnsureVisualLines();
            int topLine=Math.Max(1,Math.Min(entry.TopLine,doc.LineCount));
            double max=Math.Max(0,Math.Max(editor.ExtentHeight,view.DocumentHeight)-Math.Max(editor.ViewportHeight,view.ActualHeight));
            double top=Math.Max(0,Math.Min(view.GetVisualTopByDocumentLine(topLine)+Math.Max(0,entry.TopOffset),max));
            editor.ScrollToVerticalOffset(top);
        }catch(InvalidOperationException){}
        editor.ScrollToHorizontalOffset(Math.Max(0,Math.Min(entry.HorizontalOffset,Math.Max(0,editor.ExtentWidth-editor.ViewportWidth))));
    }
    static bool IsInitialHomeCaret(SourceEditor editor,TextDocument doc){
        int caret=editor.CaretIndex;
        if(caret==0)return true;
        var view=editor.TextArea.TextView;
        if(view==null||view.Document!=doc||doc.LineCount==0)return false;
        try{
            var first=view.GetVisualLine(1)??view.GetOrConstructVisualLine(doc.GetLineByNumber(1));
            if(first==null||first.IsDisposed||first.FirstDocumentLine==null)return false;
            int col=first.GetNextCaretPosition(-1,System.Windows.Documents.LogicalDirection.Forward,ICSharpCode.AvalonEdit.Document.CaretPositioningMode.Normal,false);
            return col>=0&&caret==first.FirstDocumentLine.Offset+first.GetRelativeOffset(col);
        }catch(InvalidOperationException){return false;}
    }
    internal bool TryRestoreFilePosition(DocumentTab tab,string fullPath,TextDocument expectedDoc,object expectedVersion,int expectedHome=-1){
        if(tab==null)return false;
        tab.PositionPending=false;
        if(!rememberFilePosition||expectedDoc==null||fileOpenClosed||placementClosed||closeApproved||!surfacesReady||source==null)return false;
        var editor=source;
        if(!Object.ReferenceEquals(tab,activeDocument)||!Object.ReferenceEquals(editor.Document,expectedDoc)||!Object.ReferenceEquals(expectedDoc.Version,expectedVersion)||!SameFullPath(path,fullPath))return false;
        bool atHome=expectedHome>=0?editor.CaretIndex==expectedHome:IsInitialHomeCaret(editor,expectedDoc);
        if(!atHome||editor.SelectionLength!=0||editor.VerticalOffset>.5||editor.HorizontalOffset>.5)return false;
        var entry=filePositions.Find(fullPath);if(entry==null)return false;
        int offset=ClampFilePositionOffset(expectedDoc,entry.Line,entry.Column);
        int generation=tabSwitchGeneration;
        RunWithoutNavigationHistory(delegate{editor.Select(offset,0);});
        ApplyFilePositionScroll(editor,expectedDoc,entry);
        try{var validated=editor.TextArea.Caret.Position;if(validated.Line<0)return false;}catch(InvalidOperationException){}
        int appliedCaret=editor.CaretIndex;
        MarkFilePositionBaseline(tab);
        filePositions.Touch(fullPath,DateTime.UtcNow.Ticks);QueueFilePositionFlush();
        bool userInteracted=false;
        System.Windows.Input.MouseWheelEventHandler wheel=delegate{userInteracted=true;};
        System.Windows.Input.MouseButtonEventHandler press=delegate{userInteracted=true;};
        System.Windows.Input.KeyEventHandler key=delegate{userInteracted=true;};
        editor.AddHandler(System.Windows.UIElement.PreviewMouseWheelEvent,wheel,true);editor.AddHandler(System.Windows.UIElement.PreviewMouseDownEvent,press,true);editor.AddHandler(System.Windows.UIElement.PreviewKeyDownEvent,key,true);
        Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
            editor.RemoveHandler(System.Windows.UIElement.PreviewMouseWheelEvent,wheel);editor.RemoveHandler(System.Windows.UIElement.PreviewMouseDownEvent,press);editor.RemoveHandler(System.Windows.UIElement.PreviewKeyDownEvent,key);
            if(userInteracted||!rememberFilePosition||closeApproved||fileOpenClosed||placementClosed||generation!=tabSwitchGeneration||!Object.ReferenceEquals(tab,activeDocument)||!Object.ReferenceEquals(source,editor)||!Object.ReferenceEquals(editor.Document,expectedDoc)||!Object.ReferenceEquals(expectedDoc.Version,expectedVersion)||editor.CaretIndex!=appliedCaret||editor.SelectionLength!=0)return;
            editor.UpdateLayout();ApplyFilePositionScroll(editor,expectedDoc,entry);editor.UpdateLayout();MarkFilePositionBaseline(tab);
        }));
        return true;
    }
}
}
