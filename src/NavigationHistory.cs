using System;
using System.Collections.Generic;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal sealed class NavigationHistory {
    sealed class NavEntry {internal TextAnchor Anchor;internal int FallbackOffset;}
    TextDocument document;
    readonly List<NavEntry> back=new List<NavEntry>(),forward=new List<NavEntry>();
    const int MaxEntries=64,CoalesceLineGap=3;
    internal const int SignificantLineGap=10;
    internal bool CanGoBack {get{return back.Count!=0;}}
    internal bool CanGoForward {get{return forward.Count!=0;}}
    internal void BindDocument(TextDocument doc){
        if(Object.ReferenceEquals(doc,document))return;
        Clear();document=doc;
    }
    internal void Clear(){back.Clear();forward.Clear();}
    int Clamp(int offset){return Math.Max(0,Math.Min(offset,document.TextLength));}
    NavEntry Entry(int offset){
        int at=Clamp(offset);var anchor=document.CreateAnchor(at);
        anchor.SurviveDeletion=true;anchor.MovementType=AnchorMovementType.AfterInsertion;
        return new NavEntry {Anchor=anchor,FallbackOffset=at};
    }
    int Resolve(NavEntry entry){return entry.Anchor.IsDeleted?Clamp(entry.FallbackOffset):entry.Anchor.Offset;}
    void Push(List<NavEntry> stack,int offset){
        stack.Add(Entry(offset));if(stack.Count>MaxEntries)stack.RemoveAt(0);
    }
    internal void RecordJump(TextDocument doc,int fromOffset,int toOffset,bool explicitJump){
        if(doc==null)return;
        if(!Object.ReferenceEquals(doc,document)){BindDocument(doc);return;}
        int from=Clamp(fromOffset),to=Clamp(toOffset);
        int line=doc.GetLineByOffset(from).LineNumber,target=doc.GetLineByOffset(to).LineNumber;
        if(from==to||(!explicitJump&&Math.Abs(target-line)<SignificantLineGap))return;
        int i=back.Count-1;
        if(i>=0&&Math.Abs(doc.GetLineByOffset(Resolve(back[i])).LineNumber-line)<=(explicitJump?0:CoalesceLineGap))
            back[i]=Entry(from);
        else Push(back,from);
        forward.Clear();
    }
    bool TryNavigate(TextDocument doc,int current,List<NavEntry> pop,List<NavEntry> push,out int target){
        target=0;if(doc==null||!Object.ReferenceEquals(doc,document))return false;
        current=Clamp(current);
        while(pop.Count!=0){
            int i=pop.Count-1,at=Resolve(pop[i]);pop.RemoveAt(i);
            if(at==current)continue;
            Push(push,current);target=at;return true;
        }
        return false;
    }
    internal bool TryGoBack(TextDocument doc,int currentOffset,out int targetOffset){return TryNavigate(doc,currentOffset,back,forward,out targetOffset);}
    internal bool TryGoForward(TextDocument doc,int currentOffset,out int targetOffset){return TryNavigate(doc,currentOffset,forward,back,out targetOffset);}
    internal void CaptureBeforeMove(TextDocument doc){
        if(doc==null||doc!=document)return;
        foreach(var entry in back)entry.FallbackOffset=Resolve(entry);
        foreach(var entry in forward)entry.FallbackOffset=Resolve(entry);
    }
    internal void RemapAfterMove(TextDocument doc,Func<int,int> mapOffset){
        if(doc==null||doc!=document||mapOffset==null)return;
        Remap(back,mapOffset);Remap(forward,mapOffset);
    }
    void Remap(List<NavEntry> entries,Func<int,int> map){
        for(int i=0;i<entries.Count;i++){int at=map(entries[i].FallbackOffset);if(at>=0)entries[i]=Entry(at);}
    }
}
public partial class MainWindow {
    bool navigatingHistory;
    int navLastCaretLine=-1,navLastCaretOffset=-1;
    TextDocument navLastDocument;
    bool NavigationSurfaceReady {get{return !loading&&!applyingLoadedFile&&!switchingTabs&&!documentOperationBusy&&source!=null&&source.Document!=null&&activeDocument!=null;}}
    internal bool CanRunNavigationHistory(){return !fileOpenClosed&&!IsDocumentDialogOpen&&NavigationSurfaceReady;}
    internal int CaptureNavOriginOffset(){
        if(source==null||source.Document==null)return 0;
        return !editing?CaptureReadingAnchor().Offset:source.CaretIndex;
    }
    void SyncNavigationCaret(){
        navLastDocument=source==null?null:source.Document;
        navLastCaretOffset=navLastDocument==null?-1:source.CaretIndex;
        navLastCaretLine=navLastDocument==null?-1:navLastDocument.GetLineByOffset(navLastCaretOffset).LineNumber;
    }
    void RunWithoutNavigationHistory(Action action){
        bool previous=navigatingHistory;navigatingHistory=true;
        try{action();}
        finally{try{SyncNavigationCaret();}finally{navigatingHistory=previous;}}
    }
    internal void RecordNavigationJump(int fromOffset,int toOffset){
        if(navigatingHistory||!NavigationSurfaceReady)return;
        activeDocument.NavHistory.RecordJump(source.Document,fromOffset,toOffset,true);SyncNavigationCaret();
    }
    internal bool RunNavigationJump(Func<bool> jump){
        int origin=CaptureNavOriginOffset();bool previous=navigatingHistory,landed;
        navigatingHistory=true;
        try{landed=jump();}finally{navigatingHistory=previous;SyncNavigationCaret();}
        if(landed)RecordNavigationJump(origin,source.CaretIndex);
        return landed;
    }
    internal void NoteManualCaretMoved(){
        if(navigatingHistory||releasingSurface||source==null||source.Document==null)return;
        var doc=source.Document;int previous=navLastCaretOffset,line=navLastCaretLine;
        bool same=doc==navLastDocument;SyncNavigationCaret();
        if(!NavigationSurfaceReady||DocumentHistory.Applying)return;
        activeDocument.NavHistory.BindDocument(doc);
        if(same&&previous>=0&&Math.Abs(line-navLastCaretLine)>=NavigationHistory.SignificantLineGap&&!searchBusy&&!doc.IsInUpdate)
            activeDocument.NavHistory.RecordJump(doc,previous,navLastCaretOffset,false);
    }
    internal void ResetTabNavigationHistory(DocumentTab tab,TextDocument doc){
        if(tab==null)return;
        tab.NavHistory.Clear();tab.NavHistory.BindDocument(doc);
        if(tab==activeDocument)SyncNavigationCaret();
    }
    internal bool NavigateBack(){return NavigateHistory(false);}
    internal bool NavigateForward(){return NavigateHistory(true);}
    bool NavigateHistory(bool forward){
        if(!CanRunNavigationHistory())return false;
        if(EditorOwnsComposition()){
            RunAfterEditorComposition("navigate history",delegate{if(!EditorOwnsComposition())NavigateHistory(forward);});
            return true;
        }
        var history=activeDocument.NavHistory;var doc=source.Document;int current=CaptureNavOriginOffset(),target;
        if(!(forward?history.TryGoForward(doc,current,out target):history.TryGoBack(doc,current,out target)))return false;
        navigatingHistory=true;
        try{JumpLiveAnchor(source,target);SyncNavigationCaret();}finally{navigatingHistory=false;}
        return true;
    }
}}
