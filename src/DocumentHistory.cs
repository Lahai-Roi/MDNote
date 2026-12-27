using System;
using System.Collections.Generic;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal sealed class DocumentHistory {
    internal sealed class MismatchException:InvalidOperationException {internal MismatchException(string message):base(message){
#if PROBES
        MismatchCount++;LastMismatch=message;
#endif
    }}
#if PROBES
    internal static int MismatchCount,ResetCount;
    internal static string LastMismatch;
    internal string DiagTop(bool redoStack){
        var stack=redoStack?redo:undo;if(stack.Count==0)return "empty";var edit=stack[stack.Count-1];
        string kind=edit.NewlineToggle?"newline":edit.Parts!=null?"parts"+edit.Parts.Count:(edit.BeforeMode.HasValue||edit.AfterMode.HasValue?"mode":"delta");
        return "n="+stack.Count+" "+kind+" at="+edit.At+" rem="+(edit.Removed==null?-1:edit.Removed.Length)+" ins="+(edit.Inserted==null?-1:edit.Inserted.Length)
            +" bm="+(edit.BeforeMode.HasValue?(edit.BeforeMode.Value?"1":"0"):"-")+" am="+(edit.AfterMode.HasValue?(edit.AfterMode.Value?"1":"0"):"-")
            +(edit.Source?" src":"")+(edit.Typed?" typed":"")+(edit.Atomic?" atomic":"")+(edit.Deletion==DeletionKind.Backspace?" bksp":"");
    }
#endif
    internal enum DeletionKind {None,Backspace,Untyped}
    internal sealed class ChapterMoveDescriptor {
        internal readonly int First;
        internal readonly bool WholeBlocks;
        readonly int upper, gap, lower, added;
        ChapterMoveDescriptor(int first, int upper, int gap, int lower, int added, bool wholeBlocks) {
            First = first; this.upper = upper; this.gap = gap; this.lower = lower; this.added = added; WholeBlocks = wholeBlocks;
        }
        internal static ChapterMoveDescriptor Move(int source, int count, int landing) {
            return landing < source ? Swap(landing, source - landing, 0, count) : Swap(source, count, 0, landing - source);
        }
        internal static ChapterMoveDescriptor Swap(int first, int upper, int gap, int lower) {
            return new ChapterMoveDescriptor(first, upper, gap, lower, 0, true);
        }
        internal static ChapterMoveDescriptor Insert(int slot, int count) {
            return new ChapterMoveDescriptor(slot, 0, 0, 0, count, count > 0);
        }
        internal int End { get { return First + upper + gap + lower + Math.Max(0, -added); } }
        internal int LastTouched { get { return End + Math.Abs(added) - 1; } }
        internal ChapterMoveDescriptor Reversed() { return new ChapterMoveDescriptor(First, lower, gap, upper, -added, WholeBlocks); }
        internal int MapLine(int line) {
            if (line < First) return line;
            if (line >= End) return line + added;
            if (added < 0) return 0;
            if (line < First + upper) return line + gap + lower;
            return line < First + upper + gap ? line + lower - upper : line - upper - gap;
        }
    }
    internal struct EditStep {internal int Offset;internal string Removed,Inserted;internal bool LogicalRewrite;internal EditStep(int offset,string removed,string inserted,bool logicalRewrite=false){Offset=offset;Removed=removed;Inserted=inserted;LogicalRewrite=logicalRewrite;}}
    internal class Edit {internal bool? BeforeMode,AfterMode;internal int At;internal string Removed,Inserted;internal List<Edit> Parts;internal List<EditStep> Steps;internal ChapterMoveDescriptor ChapterMove;internal int BeforeCaret=-1,AfterCaret=-1;internal int BeforeSelStart=-1,BeforeSelLength,AfterSelStart=-1,AfterSelLength,TypedEnd=-1;internal bool Source,Typed,Atomic,ReadingCheckboxTick,LogicalRewrite;internal DeletionKind Deletion;internal bool NewlineToggle {get{return this is NewlineEdit;}}internal virtual long Bytes {get{if(Parts!=null){long result=0;foreach(var part in Parts)result+=part.Bytes;return result;}long total=((long)Removed.Length+Inserted.Length)*2L;if(Steps!=null)foreach(var step in Steps)total+=((long)step.Removed.Length+step.Inserted.Length)*2L;return total;}}}
    sealed class RecordedEdit:Edit {
        readonly WeakReference before,after;
        readonly int offset;
        readonly string removed,inserted;
        internal RecordedEdit(string original,string result,int at,string oldPart,string newPart){
            before=new WeakReference(original);after=new WeakReference(result);
            At=offset=at;Removed=removed=oldPart;Inserted=inserted=newPart;
        }
        internal string Reuse(string value,ITextSource source,bool forward){
            if(At!=offset||!Object.ReferenceEquals(Removed,removed)||!Object.ReferenceEquals(Inserted,inserted))return null;
            var target=(forward?after:before).Target as string;
            if(target==null)return null;
            var original=(forward?before:after).Target as string;
            if(original==null)return null;
            bool matches=source!=null?SavedBaseline.SourceMatchesString(source,original):String.Equals(value,original,StringComparison.Ordinal);
            return matches?target:null;
        }
    }
    sealed class NewlineEdit:Edit {
        internal string BeforeNewline,AfterNewline,BeforeBufferNewline;
        internal byte[] BeforeMixed;
        internal NewlineConverter.SelectionState Selection;
        internal override long Bytes {get{return BeforeMixed==null?0:BeforeMixed.Length;}}
    }
    readonly List<Edit> undo=new List<Edit>(),redo=new List<Edit>();long bytes;
    internal string SavedNewline="\n";
    internal void RebindSurface(SourceEditor newSource){
        if(newSource==null)throw new ArgumentNullException("newSource");
        newSource.BreakTypingRun();
    }
    bool savePointKnown;Edit saveAnchor;
    internal void MarkSaved(){savePointKnown=true;saveAnchor=undo.Count>0?undo[undo.Count-1]:null;}
    internal void ResetSavePoint(){savePointKnown=false;saveAnchor=null;}
    internal bool? SavePointMatch(){if(!savePointKnown)return null;if(saveAnchor==null)return undo.Count==0;return undo.Count>0&&Object.ReferenceEquals(undo[undo.Count-1],saveAnchor);}
    internal sealed class EditGroup {internal DocumentHistory Owner;internal ITextSource Document;internal int Depth;internal int ReadingCheckboxOffset=-1;internal int BeforeStart=-1,BeforeLength,AfterStart=-1,AfterLength;internal bool Typed,Separate,Disjoint,MergedTyping,BackspaceKey,BeforeHasSelection,PartsValid,LogicalRewrite,PendingLogicalRewrite,ProvisionalLogicalRewrite;internal int Changes,RemovedChanges,InsertedChanges;internal int SpanStart,SpanEnd,PartsOrder,PartsFirstAt,PartsCurEnd,PendingBefore;internal long PartsShift;internal string Original;internal List<string> OriginalFront,OriginalBack;internal List<Edit> Parts;internal List<EditStep> Steps;internal Edit Provisional;internal int ProvisionalMerge,ProvisionalAt,ProvisionalIndex=-1,ProvisionalTypedEnd=-1;internal string ProvisionalRemoved,ProvisionalInserted;internal List<Edit> ProvisionalRedo,ProvisionalEvicted;internal bool ProvisionalSaveKnown;internal Edit ProvisionalSaveAnchor;}
    internal static void NoteLogicalRewrite(ITextSource document){EditGroup current=group;if(current!=null&&current.Depth>0&&Object.ReferenceEquals(current.Document,document)){current.LogicalRewrite=true;current.PendingLogicalRewrite=true;}}
    internal void SealTypingRun(){if(undo.Count>0){var last=undo[undo.Count-1];last.Typed=false;last.Deletion=DeletionKind.None;last.Atomic=true;}}
    static EditGroup group;
    internal static void BeginEditGroup(ITextSource document,int beforeStart,int beforeLength,bool typed){BeginEditGroup(document,beforeStart,beforeLength,typed,false,false,beforeLength>0);}
    internal static void BeginEditGroup(ITextSource document,int beforeStart,int beforeLength,bool typed,bool separate){BeginEditGroup(document,beforeStart,beforeLength,typed,separate,false,beforeLength>0);}
    internal static void BeginEditGroup(ITextSource document,int beforeStart,int beforeLength,bool typed,bool separate,bool backspaceKey){BeginEditGroup(document,beforeStart,beforeLength,typed,separate,backspaceKey,beforeLength>0);}
    internal static void BeginEditGroup(ITextSource document,int beforeStart,int beforeLength,bool typed,bool separate,bool backspaceKey,bool beforeHasSelection){
        EditGroup current=group;
        if(current==null){current=new EditGroup();group=current;}
        if(current.Depth>0&&current.Document!=null&&!Object.ReferenceEquals(current.Document,document))current.Depth=0;
        if(current.Depth==0){LineMarks.BeginEdit(document as TextDocument);current.Depth=0;current.Owner=null;current.Document=document;current.BeforeStart=beforeStart;current.BeforeLength=beforeLength;current.AfterStart=-1;current.AfterLength=0;current.Typed=typed;current.Separate=separate;current.BackspaceKey=backspaceKey;current.BeforeHasSelection=beforeHasSelection||beforeLength>0;current.Disjoint=false;current.MergedTyping=false;current.LogicalRewrite=false;current.PendingLogicalRewrite=false;current.ProvisionalLogicalRewrite=false;current.Changes=0;current.RemovedChanges=0;current.InsertedChanges=0;current.SpanStart=0;current.SpanEnd=0;current.Original=null;current.OriginalFront=null;current.OriginalBack=null;current.Parts=null;current.Steps=null;current.PartsValid=true;current.PartsOrder=0;current.PartsFirstAt=0;current.PartsCurEnd=0;current.PartsShift=0;current.PendingBefore=0;current.Provisional=null;current.ProvisionalMerge=0;current.ProvisionalAt=0;current.ProvisionalIndex=-1;current.ProvisionalTypedEnd=-1;current.ProvisionalRemoved=null;current.ProvisionalInserted=null;current.ProvisionalRedo=null;current.ProvisionalEvicted=null;}
        current.Depth++;
    }
    static void NoteGroupGap(EditGroup current,string left,string right){
        if(!String.IsNullOrEmpty(left)){if(current.OriginalFront==null)current.OriginalFront=new List<string>();current.OriginalFront.Add(left);}
        if(!String.IsNullOrEmpty(right)){if(current.OriginalBack==null)current.OriginalBack=new List<string>();current.OriginalBack.Add(right);}
    }
    static string GroupOriginal(EditGroup current){
        string middle=current.Original==null?"":current.Original;
        List<string> front=current.OriginalFront,back=current.OriginalBack;
        if(front==null&&back==null)return middle;
        int length=middle.Length;
        if(front!=null)foreach(string piece in front)length+=piece.Length;
        if(back!=null)foreach(string piece in back)length+=piece.Length;
        var builder=new System.Text.StringBuilder(length);
        if(front!=null)for(int i=front.Count-1;i>=0;i--)builder.Append(front[i]);
        builder.Append(middle);
        if(back!=null)foreach(string piece in back)builder.Append(piece);
        current.Original=builder.ToString();current.OriginalFront=null;current.OriginalBack=null;
        return current.Original;
    }
    static bool GroupUnchanged(EditGroup current,int at,int length){
        long originalLength=current.Original==null?0:current.Original.Length;
        if(current.OriginalFront!=null)foreach(string piece in current.OriginalFront)originalLength+=piece.Length;
        if(current.OriginalBack!=null)foreach(string piece in current.OriginalBack)originalLength+=piece.Length;
        if(originalLength!=length)return false;
        if(current.OriginalFront!=null)for(int i=current.OriginalFront.Count-1;i>=0;i--){
            string piece=current.OriginalFront[i];
            if(!SourceMatchesAt(current.Document,at,piece))return false;
            at+=piece.Length;
        }
        string middle=current.Original??"";
        if(!SourceMatchesAt(current.Document,at,middle))return false;
        at+=middle.Length;
        if(current.OriginalBack!=null)foreach(string piece in current.OriginalBack){
            if(!SourceMatchesAt(current.Document,at,piece))return false;
            at+=piece.Length;
        }
        return true;
    }
    internal static void BeforeDocumentChange(ITextSource document,int at,int removalLength,int insertedLength){
        EditGroup current=group;
        if(current==null||current.Depth<=0||current.Changes<=0||at<0||removalLength<0||insertedLength<0)return;
        if(!Object.ReferenceEquals(current.Document,document))return;
        if((long)at+(long)removalLength>(long)document.TextLength)return;
        if(removalLength>0)current.RemovedChanges++;
        if(insertedLength>0)current.InsertedChanges++;
        int start=current.SpanStart,end=current.SpanEnd;
        if(at>=end){
            if(at>end)current.Disjoint=true;
            NoteGroupGap(current,null,document.GetText(end,at+removalLength-end));
            current.SpanEnd=at+insertedLength;
        }else if(at+removalLength<=start){
            if(at+removalLength<start)current.Disjoint=true;
            NoteGroupGap(current,document.GetText(at,start-at),null);
            current.SpanStart=at;current.SpanEnd=end+insertedLength-removalLength;
        }else{
            NoteGroupGap(current,at<start?document.GetText(at,start-at):"",at+removalLength>end?document.GetText(end,at+removalLength-end):"");
            if(at<start)current.SpanStart=at;
            current.SpanEnd=end<=at+removalLength?at+insertedLength:end+insertedLength-removalLength;
        }
        if(current.PendingBefore>0){current.PartsValid=false;current.Parts=null;current.Steps=null;}
        current.PendingBefore++;
        current.Changes++;
    }
    static void RecordGroupPart(EditGroup current,int at,string removed,string inserted,bool logicalRewrite){
        if(current.Parts==null){
            var first=new Edit {At=current.ProvisionalAt,Removed=current.ProvisionalRemoved,Inserted=current.ProvisionalInserted,LogicalRewrite=current.ProvisionalLogicalRewrite};
            current.Parts=new List<Edit>();current.Parts.Add(first);
            current.PartsOrder=0;current.PartsFirstAt=first.At;current.PartsShift=(long)first.Inserted.Length-first.Removed.Length;current.PartsCurEnd=first.At+first.Inserted.Length;
        }
        if(current.PartsOrder<=0&&at<current.PartsFirstAt&&(long)at+removed.Length<=current.PartsFirstAt){
            current.PartsOrder=-1;current.PartsFirstAt=at;
            current.Parts.Add(new Edit {At=at,Removed=removed,Inserted=inserted,LogicalRewrite=logicalRewrite});
            return;
        }
        if(current.PartsOrder>=0&&at>=current.PartsCurEnd){
            long originalAt=(long)at-current.PartsShift;
            Edit previous=current.Parts[current.Parts.Count-1];
            if(originalAt>previous.At&&originalAt>=(long)previous.At+previous.Removed.Length&&originalAt<=Int32.MaxValue){
                current.PartsOrder=1;current.PartsShift+=(long)inserted.Length-removed.Length;current.PartsCurEnd=at+inserted.Length;
                current.Parts.Add(new Edit {At=(int)originalAt,Removed=removed,Inserted=inserted,LogicalRewrite=logicalRewrite});
                return;
            }
        }
        current.Steps=StepsFromParts(current);
        if(current.Steps!=null)current.Steps.Add(new EditStep(at,removed,inserted,logicalRewrite));
        current.PartsValid=false;current.Parts=null;
    }
    static List<EditStep> StepsFromParts(EditGroup current){
        var steps=new List<EditStep>(current.Parts.Count);
        long shift=0;
        bool forward=current.PartsOrder>0;
        for(int i=0;i<current.Parts.Count;i++){
            Edit part=current.Parts[i];
            long offset=forward?(long)part.At+shift:(long)part.At;
            if(offset<0||offset>Int32.MaxValue)return null;
            steps.Add(new EditStep((int)offset,part.Removed,part.Inserted,part.LogicalRewrite));
            if(forward)shift+=(long)part.Inserted.Length-part.Removed.Length;
        }
        return steps;
    }
    internal static bool EndEditGroup(int afterStart,int afterLength){
        EditGroup current=group;if(current==null)return false;
        if(current.Depth>0)current.Depth--;
        if(current.Depth>0)return false;
        group=null;
        DocumentHistory owner=current.Owner;
        if(owner==null||current.Changes<=0||current.Document==null){LineMarks.Cancel(current.Document as TextDocument,false);return false;}
        int at=current.SpanStart;long length=(long)current.SpanEnd-at;long total=current.Document.TextLength;
        if(at<0||length<0||at>total-length)return false;
        bool compoundCandidate=current.Changes>1&&current.Disjoint&&current.PartsValid&&current.PendingBefore==0&&current.Parts!=null&&current.Parts.Count>1;
        Edit entry;
        if(current.Changes==1){
            entry=current.Provisional;
            if(entry==null||GroupUnchanged(current,at,(int)length)){owner.DropProvisional(current);LineMarks.Cancel(current.Document as TextDocument,true);return false;}
            if(current.ProvisionalMerge==0)entry.Typed=!entry.ReadingCheckboxTick&&current.Typed&&length>0&&!current.BackspaceKey&&current.Document.IndexOf('\n',at,(int)length)<0&&current.Document.IndexOf('\r',at,(int)length)<0;
        }else if(compoundCandidate&&!current.Typed){
            bool unchanged=GroupUnchanged(current,at,(int)length);
            owner.DropProvisional(current);
            if(unchanged){LineMarks.Cancel(current.Document as TextDocument,true);return false;}
            if(current.PartsOrder<0)current.Parts.Reverse();
            entry=new Edit {At=current.Parts[0].At,Removed="",Inserted="",Parts=current.Parts,Atomic=true};
            owner.Add(entry);
        }else{
            string inserted=current.Document.GetText(at,(int)length),original=GroupOriginal(current);
            bool blockReplace=current.Typed&&current.Disjoint&&current.RemovedChanges>=2&&current.InsertedChanges==1&&original.Length>0&&inserted.Length>0;
            owner.DropProvisional(current);
            if(inserted==original){LineMarks.Cancel(current.Document as TextDocument,true);return false;}
            entry=current.Typed&&!current.Separate&&!blockReplace?owner.FoldTypedGroup(at,original,inserted,current.BackspaceKey):null;
            if(entry!=null)current.MergedTyping=true;
            else{
                bool typedEntry=current.Typed&&!blockReplace&&inserted.Length>0&&!current.BackspaceKey&&inserted.IndexOf('\n')<0&&inserted.IndexOf('\r')<0;
                if(compoundCandidate&&!typedEntry){
                    if(current.PartsOrder<0)current.Parts.Reverse();
                    entry=new Edit {At=current.Parts[0].At,Removed="",Inserted="",Parts=current.Parts,Atomic=true};
                }else{
                    List<EditStep> steps=null;
                    if(!typedEntry&&current.PendingBefore==0){
                        if(current.Steps!=null&&current.Steps.Count>1)steps=current.Steps;
                        else if(current.PartsValid&&current.Parts!=null&&current.Parts.Count>1)steps=StepsFromParts(current);
                        if(steps!=null){
                            long stepChars=0,hullChars=(long)original.Length+inserted.Length;
                            for(int si=0;si<steps.Count;si++){
                                stepChars+=(long)steps[si].Removed.Length+steps[si].Inserted.Length;
                                if(stepChars>hullChars){steps=null;break;}
                            }
                        }
                    }
                    entry=new Edit {At=at,Removed=original,Inserted=inserted,Atomic=true,Typed=typedEntry,Steps=steps};
                }
                owner.Add(entry);
            }
        }
        if(owner.undo.Count>0&&Object.ReferenceEquals(owner.undo[owner.undo.Count-1],entry)){
            if(entry.Parts==null&&!entry.BeforeMode.HasValue&&!entry.AfterMode.HasValue&&String.Equals(entry.Removed,entry.Inserted,StringComparison.Ordinal)){
                owner.bytes-=entry.Bytes;owner.undo.RemoveAt(owner.undo.Count-1);LineMarks.Discard(current.Document as TextDocument,entry);return false;
            }
            entry.Source=true;
            if(current.LogicalRewrite)entry.LogicalRewrite=true;
            if(entry.BeforeSelStart<0){entry.BeforeSelStart=current.BeforeStart;entry.BeforeSelLength=current.BeforeLength;}
            entry.AfterSelStart=afterStart;entry.AfterSelLength=afterLength;
            if((current.ProvisionalMerge==0||current.ProvisionalMerge==5||current.MergedTyping)&&entry.Typed){
                int typedEnd=afterStart;
                if(typedEnd<entry.At||typedEnd>entry.At+entry.Inserted.Length)typedEnd=entry.At+entry.Inserted.Length;
                entry.TypedEnd=typedEnd;
            }
            LineMarks.Keep(current.Document as TextDocument,entry);
            return true;
        }
        return true;
    }
    void DropProvisional(EditGroup current){
        Edit provisional=current.Provisional;int merge=current.ProvisionalMerge;
        current.Provisional=null;current.ProvisionalMerge=0;
        if(provisional==null)return;
        if(merge==0){
            if(undo.Count>0&&Object.ReferenceEquals(undo[undo.Count-1],provisional)){
                bytes-=provisional.Bytes;undo.RemoveAt(undo.Count-1);
                if(current.ProvisionalEvicted!=null){undo.InsertRange(0,current.ProvisionalEvicted);foreach(var lost in current.ProvisionalEvicted)bytes+=lost.Bytes;}
                if(current.ProvisionalRedo!=null){foreach(var lost in current.ProvisionalRedo)bytes+=lost.Bytes;redo.AddRange(current.ProvisionalRedo);}
                savePointKnown=current.ProvisionalSaveKnown;saveAnchor=current.ProvisionalSaveAnchor;
            }
            current.ProvisionalRedo=null;current.ProvisionalEvicted=null;current.ProvisionalSaveKnown=false;current.ProvisionalSaveAnchor=null;
            return;
        }
        string removed=current.ProvisionalRemoved==null?"":current.ProvisionalRemoved,inserted=current.ProvisionalInserted==null?"":current.ProvisionalInserted;
        if(merge==1){provisional.Inserted=provisional.Inserted.Substring(0,provisional.Inserted.Length-inserted.Length);provisional.TypedEnd=current.ProvisionalTypedEnd;bytes-=inserted.Length*2L;}
        else if(merge==2){provisional.Removed=provisional.Removed.Substring(removed.Length);provisional.At=current.ProvisionalAt+removed.Length;provisional.TypedEnd=current.ProvisionalTypedEnd;bytes-=removed.Length*2L;}
        else if(merge==4){
            int index=current.ProvisionalIndex;
            if(index<0||index+inserted.Length>provisional.Inserted.Length)index=provisional.Inserted.Length-inserted.Length;
            if(index<0)index=0;
            provisional.Inserted=provisional.Inserted.Substring(0,index)+provisional.Inserted.Substring(index+inserted.Length);
            provisional.TypedEnd=current.ProvisionalTypedEnd;bytes-=inserted.Length*2L;
        }
        else if(merge==5){
            int index=current.ProvisionalIndex;
            if(index<0||index+inserted.Length>provisional.Inserted.Length)index=provisional.Inserted.Length-inserted.Length;
            if(index<0)index=0;
            provisional.Inserted=provisional.Inserted.Substring(0,index)+removed+provisional.Inserted.Substring(index+inserted.Length);
            provisional.TypedEnd=current.ProvisionalTypedEnd;bytes+=(removed.Length-inserted.Length)*2L;
        }
        else{provisional.Removed=provisional.Removed.Substring(0,provisional.Removed.Length-removed.Length);bytes-=removed.Length*2L;}
    }
    internal bool CanUndo {get{return undo.Count>0;}}
    internal bool CanRedo {get{return redo.Count>0;}}
    internal int UndoDepth {get{return undo.Count;}}
    internal int RedoDepth {get{return redo.Count;}}
    internal static void ReplaceReadingCheckbox(TextDocument document,int at,string replacement){
        var previous=group;
        document.BeginUpdate();
        try{
            var current=group;
            if(current!=null&&current!=previous&&Object.ReferenceEquals(current.Document,document))current.ReadingCheckboxOffset=at;
            document.Replace(at,1,replacement);
        }finally{document.EndUpdate();}
    }
    internal bool ReadingTick(bool redo,ITextSource document){
        var stack=redo?this.redo:undo;if(document==null||stack.Count==0)return false;var edit=stack[stack.Count-1];
        if(!edit.ReadingCheckboxTick||edit.NewlineToggle||edit.Parts!=null||edit.BeforeMode.HasValue||edit.AfterMode.HasValue||edit.Removed==null||edit.Inserted==null)return false;
        bool tick=((edit.Removed=="x"||edit.Removed=="X")&&edit.Inserted==" ")||(edit.Removed==" "&&(edit.Inserted=="x"||edit.Inserted=="X"));
        if(!tick||edit.At<1||edit.At+1>=document.TextLength)return false;
        return document.GetCharAt(edit.At-1)=='['&&document.GetCharAt(edit.At+1)==']';
    }
    // AvalonEdit raises UpdateFinished only when its own update depth returns to zero; a stale history depth cannot be balanced by later updates.
    internal void Clear(){undo.Clear();redo.Clear();bytes=0;ResetSavePoint();EditGroup current=group;if(current!=null&&Object.ReferenceEquals(current.Owner,this)){current.Owner=null;current.Depth=0;current.Document=null;current.Changes=0;current.RemovedChanges=0;current.InsertedChanges=0;current.MergedTyping=false;current.BackspaceKey=false;current.Original=null;current.OriginalFront=null;current.OriginalBack=null;current.Parts=null;current.Steps=null;current.PartsValid=false;current.PartsOrder=0;current.PartsFirstAt=0;current.PartsCurEnd=0;current.PartsShift=0;current.PendingBefore=0;current.Provisional=null;current.ProvisionalMerge=0;current.ProvisionalRedo=null;current.ProvisionalEvicted=null;current.ProvisionalSaveKnown=false;current.ProvisionalSaveAnchor=null;if(Object.ReferenceEquals(group,current))group=null;}}
    internal bool? UndoMode {get{return CanUndo?undo[undo.Count-1].BeforeMode:null;}}
    internal bool? RedoMode {get{return CanRedo?redo[redo.Count-1].AfterMode:null;}}
    void ClearRedo(){foreach(var edit in redo)bytes-=edit.Bytes;redo.Clear();}
    const long HistoryLimitBytes=8L*1024*1024;
    void Add(Edit edit){Add(edit,null);}
    void Add(Edit edit,EditGroup provisional){
        if(provisional!=null){provisional.ProvisionalRedo=redo.Count==0?null:new List<Edit>(redo);provisional.ProvisionalSaveKnown=savePointKnown;provisional.ProvisionalSaveAnchor=saveAnchor;}
        if(savePointKnown&&saveAnchor!=null&&redo.Contains(saveAnchor))ResetSavePoint();
        ClearRedo();undo.Add(edit);bytes+=edit.Bytes;
        while(undo.Count>1&&(undo.Count>512||bytes>HistoryLimitBytes)){if(savePointKnown&&(saveAnchor==null||Object.ReferenceEquals(undo[0],saveAnchor)))ResetSavePoint();if(provisional!=null){if(provisional.ProvisionalEvicted==null)provisional.ProvisionalEvicted=new List<Edit>();provisional.ProvisionalEvicted.Add(undo[0]);}bytes-=undo[0].Bytes;undo.RemoveAt(0);}
    }
    internal void RecordChanges(IList<Edit> changes,int beforeCaret=-1,int afterCaret=-1,int beforeSelectionStart=-1,int beforeSelectionLength=0,int afterSelectionStart=-1,int afterSelectionLength=0,ChapterMoveDescriptor chapterMove=null,TextDocument document=null,bool logicalRewrite=false){
        if(changes==null)throw new ArgumentNullException("changes");var parts=new List<Edit>();
        foreach(var part in changes){if(part==null||part.At<0||part.Removed==null||part.Inserted==null||part.Parts!=null||part.BeforeMode.HasValue||part.AfterMode.HasValue)throw new ArgumentException("Invalid compound history part");if(part.Removed!=part.Inserted)parts.Add(new Edit {At=part.At,Removed=part.Removed,Inserted=part.Inserted,LogicalRewrite=part.LogicalRewrite});}
        if(parts.Count==0)return;parts.Sort(delegate(Edit a,Edit b){return a.At.CompareTo(b.At);});
        for(int i=1;i<parts.Count;i++)if(parts[i].At==parts[i-1].At||(long)parts[i-1].At+parts[i-1].Removed.Length>parts[i].At)throw new ArgumentException("Compound history parts overlap");
        var edit=new Edit {At=parts[0].At,Removed="",Inserted="",Parts=parts,ChapterMove=chapterMove,BeforeCaret=beforeCaret,AfterCaret=afterCaret,BeforeSelStart=beforeSelectionStart,BeforeSelLength=beforeSelectionLength,AfterSelStart=afterSelectionStart,AfterSelLength=afterSelectionLength,Source=beforeSelectionStart>=0,LogicalRewrite=logicalRewrite};
        Add(edit);LineMarks.Keep(document,edit);
    }
    static string Splice(string value,ITextSource source,int at,int removed,string replacement){
        int length=source==null?value.Length:source.TextLength;
        if(removed==length)return replacement;
        if(source==null){
            if(removed==0)return replacement.Length==0?value:value.Insert(at,replacement);
            if(replacement.Length==0)return value.Remove(at,removed);
            if(length<SavedBaseline.LargeThresholdChars)return value.Remove(at,removed).Insert(at,replacement);
        }
        var result=new MainWindow.ExactTextBuffer(checked(length-removed+replacement.Length));
        if(source==null)result.Append(value,0,at);else result.Append(source,0,at);
        result.Append(replacement,0,replacement.Length);
        int end=at+removed;
        if(source==null)result.Append(value,end,length-end);else result.Append(source,end,length-end);
        return result.Finish();
    }
    static string ApplyParts(string value,Edit edit,bool forward){
        if(edit.Parts==null){
            var recorded=edit as RecordedEdit;
            if(recorded!=null){
                string retained=recorded.Reuse(value,null,forward);
                if(retained!=null)return retained;
            }
            string expected=forward?edit.Removed:edit.Inserted;
            if(edit.At<0||edit.At>value.Length-expected.Length||String.CompareOrdinal(value,edit.At,expected,0,expected.Length)!=0)throw new MismatchException("History does not match its source");
            return Splice(value,null,edit.At,expected.Length,forward?edit.Inserted:edit.Removed);
        }
        long shift=0;foreach(var part in edit.Parts){long at=part.At+(forward?0:shift);string expected=forward?part.Removed:part.Inserted;if(at<0||at>value.Length-expected.Length||String.CompareOrdinal(value,(int)at,expected,0,expected.Length)!=0)throw new MismatchException("Compound history does not match its source");shift+=part.Inserted.Length-part.Removed.Length;}
        long length=value.Length+(forward?shift:-shift);if(length<0||length>Int32.MaxValue)throw new InvalidOperationException("History result exceeds the text limit");
        var result=new MainWindow.ExactTextBuffer((int)length);int cursor=0;shift=0;
        foreach(var part in edit.Parts){
            int at=(int)(part.At+(forward?0:shift));
            string expected=forward?part.Removed:part.Inserted,replacement=forward?part.Inserted:part.Removed;
            result.Append(value,cursor,at-cursor);result.Append(replacement,0,replacement.Length);
            cursor=at+expected.Length;shift+=part.Inserted.Length-part.Removed.Length;
        }
        result.Append(value,cursor,value.Length-cursor);return result.Finish();
    }
    const int CompareBlock=16384;
    static int CommonPrefix(string before,int a,string after,int b,int limit){
        int n=0;
        while(limit-n>=CompareBlock&&String.CompareOrdinal(before,a+n,after,b+n,CompareBlock)==0)n+=CompareBlock;
        while(n<limit&&before[a+n]==after[b+n])n++;
        return n;
    }
    static int CommonSuffix(string before,int a,string after,int b,int limit){
        int n=0;
        while(limit-n>=CompareBlock&&String.CompareOrdinal(before,a-n-CompareBlock,after,b-n-CompareBlock,CompareBlock)==0)n+=CompareBlock;
        while(n<limit&&before[a-1-n]==after[b-1-n])n++;
        return n;
    }
    static int FindBlock(string before,int anchor,string after,int start,int end,int aligned,ref int[] borders){
        if(String.CompareOrdinal(before,anchor,after,aligned,CompareBlock)==0)return aligned;
        if(borders==null)borders=new int[CompareBlock];
        for(int i=1,n=0;i<CompareBlock;i++){
            char c=before[anchor+i];
            while(n>0&&before[anchor+n]!=c)n=borders[n-1];
            if(before[anchor+n]==c)n++;
            borders[i]=n;
        }
        int best=-1;
        for(int i=start,n=0;i<end;i++){
            char c=after[i];
            while(n>0&&before[anchor+n]!=c)n=borders[n-1];
            if(before[anchor+n]!=c||++n!=CompareBlock)continue;
            int at=i+1-CompareBlock;
            if(best<0||at-aligned<aligned-best)best=at;
            if(at>=aligned)break;
            n=borders[n-1];
        }
        return best;
    }
    static Edit SparseRecord(string before,string after,int start,int oldEnd,int newEnd){
        int a=start,b=start;
        int[] borders=null;
        List<Edit> parts=null;
        while(oldEnd-a>=CompareBlock*2&&newEnd-b>=CompareBlock){
            int x=-1,y=-1;
            for(long distance=CompareBlock;distance<=oldEnd-a-CompareBlock;distance*=2){
                x=a+(int)distance;
                int aligned=(int)Math.Min(newEnd-CompareBlock,b+distance);
                y=FindBlock(before,x,after,b,(int)Math.Min(newEnd,b+2*distance+CompareBlock),aligned,ref borders);
                if(y>=0)break;
            }
            if(y<0)break;
            int back=CommonSuffix(before,x,after,y,Math.Min(x-a,y-b));
            if(parts==null)parts=new List<Edit>();
            parts.Add(new Edit {At=a,Removed=before.Substring(a,x-a-back),Inserted=after.Substring(b,y-b-back)});
            x+=CompareBlock;y+=CompareBlock;
            int next=CommonPrefix(before,x,after,y,Math.Min(oldEnd-x,newEnd-y));
            a=x+next;b=y+next;
        }
        if(parts==null)return null;
        parts.Add(new Edit {At=a,Removed=before.Substring(a,oldEnd-a),Inserted=after.Substring(b,newEnd-b)});
        return new Edit {At=start,Removed="",Inserted="",Parts=parts,BeforeCaret=oldEnd,AfterCaret=newEnd};
    }
    internal Edit Record(string before,string after,bool? beforeMode=null,bool? afterMode=null){
        bool same=Object.ReferenceEquals(before,after);
        if(same&&beforeMode==afterMode)return null;
        int limit=Math.Min(before.Length,after.Length),prefix=same?limit:CommonPrefix(before,0,after,0,limit);
        if(prefix==limit&&before.Length==after.Length&&beforeMode==afterMode)return null;
        int suffix=CommonSuffix(before,before.Length,after,after.Length,limit-prefix);
        int removedLen=before.Length-prefix-suffix,insertedLen=after.Length-prefix-suffix;
        if(!beforeMode.HasValue&&!afterMode.HasValue&&Math.Min(removedLen,insertedLen)>=SavedBaseline.LargeThresholdChars){
            Edit sparse=SparseRecord(before,after,prefix,before.Length-suffix,after.Length-suffix);
            if(sparse!=null){Add(sparse);return sparse;}
        }
        bool aliasWhole=(beforeMode.HasValue||afterMode.HasValue)&&((long)removedLen+insertedLen)*2L>HistoryLimitBytes;
        int at=aliasWhole?0:prefix;
        string removed=aliasWhole?before:before.Substring(prefix,removedLen),inserted=aliasWhole?after:after.Substring(prefix,insertedLen);
        bool retain=!aliasWhole&&prefix+suffix!=0&&(removedLen!=0||insertedLen!=0)&&Math.Max(before.Length,after.Length)>=SavedBaseline.LargeThresholdChars;
        Edit edit=retain?new RecordedEdit(before,after,at,removed,inserted):new Edit {At=at,Removed=removed,Inserted=inserted};
        edit.BeforeMode=beforeMode;edit.AfterMode=afterMode;
        Add(edit);return edit;
    }
    internal void RecordDelta(int at,string removed,string inserted){
        if(at<0||removed==null||inserted==null)throw new ArgumentException("Invalid history delta");
        EditGroup current=group;
        if(removed==inserted){
            if(current!=null&&current.Depth>0&&Object.ReferenceEquals(current.Owner,this)){current.PendingLogicalRewrite=false;if(current.PendingBefore>0)current.PendingBefore--;}
            return;
        }
        if(current!=null&&current.Depth>0){
            if(current.Owner==null)current.Owner=this;
            if(Object.ReferenceEquals(current.Owner,this)){
                bool stepRewrite=current.PendingLogicalRewrite;current.PendingLogicalRewrite=false;
                if(current.Changes<=0){
                    if(removed.Length>0)current.RemovedChanges++;
                    if(inserted.Length>0)current.InsertedChanges++;
                    current.Changes=1;current.SpanStart=at;current.SpanEnd=at+inserted.Length;current.Original=removed;
                    current.ProvisionalAt=at;current.ProvisionalRemoved=removed;current.ProvisionalInserted=inserted;current.ProvisionalLogicalRewrite=stepRewrite;
                    current.Provisional=RecordDeltaCore(at,removed,inserted,current,out current.ProvisionalMerge);
                }else if(current.PendingBefore>0){
                    current.PendingBefore--;
                    if(current.PartsValid)RecordGroupPart(current,at,removed,inserted,stepRewrite);
                    else if(current.Steps!=null)current.Steps.Add(new EditStep(at,removed,inserted,stepRewrite));
                }else{
                    current.PartsValid=false;current.Parts=null;current.Steps=null;
                }
                return;
            }
        }
        int merge;RecordDeltaCore(at,removed,inserted,null,out merge);
    }
    static DeletionKind ClassifyDeletion(EditGroup current,string removed,string inserted){
        if(current==null||current.BeforeLength!=0||current.BeforeHasSelection||inserted.Length!=0)return DeletionKind.None;
        if(removed.Length==1){
            if(removed[0]=='\n'||removed[0]=='\r')return DeletionKind.None;
        }else if(removed.Length!=2||!Char.IsSurrogatePair(removed,0))return DeletionKind.None;
        return current.Typed?DeletionKind.Backspace:DeletionKind.Untyped;
    }
    Edit RecordDeltaCore(int at,string removed,string inserted,EditGroup provisional,out int merge){
        merge=0;int typedEnd=-1;
        bool readingCheckbox=provisional!=null&&provisional.ReadingCheckboxOffset==at;
        DeletionKind deletion=ClassifyDeletion(provisional,removed,inserted);
        if(!readingCheckbox&&redo.Count==0&&undo.Count>0){
            Edit last=undo[undo.Count-1];
            if(provisional!=null)typedEnd=last.TypedEnd;
            if(provisional!=null&&!provisional.Separate)merge=Coalesce(last,at,removed,inserted,provisional,deletion);
        }
        if(merge!=0){
            if(provisional!=null){if(merge==4||merge==5)provisional.ProvisionalIndex=at-undo[undo.Count-1].At;provisional.ProvisionalTypedEnd=typedEnd;}
            return undo[undo.Count-1];
        }
        var edit=new Edit {At=at,Removed=removed,Inserted=inserted,ReadingCheckboxTick=readingCheckbox,Atomic=readingCheckbox,Deletion=deletion};Add(edit,provisional);return edit;
    }
    int Coalesce(Edit last,int at,string removed,string inserted,EditGroup current,DeletionKind deletion){
        if(last.NewlineToggle||last.Parts!=null||(last.Atomic&&!last.Typed)||last.BeforeMode.HasValue||last.AfterMode.HasValue||(savePointKnown&&Object.ReferenceEquals(last,saveAnchor)))return 0;
        if(current.Typed&&last.Typed){
            int runStart=last.At,runEnd=last.At+last.Inserted.Length;
            if(last.Inserted.Length>=1024)return 0;
            if(removed.Length==0&&inserted.Length>0&&inserted.IndexOf('\n')<0&&inserted.IndexOf('\r')<0){
                bool endedWithNewline=last.Inserted.Length>0&&(last.Inserted[last.Inserted.Length-1]=='\n'||last.Inserted[last.Inserted.Length-1]=='\r');
                if(at==runEnd&&!endedWithNewline){bytes+=inserted.Length*2L;last.Inserted+=inserted;last.TypedEnd=at+inserted.Length;return 1;}
                if(last.TypedEnd>=0&&at==last.TypedEnd&&at>=runStart&&at<runEnd){
                    int index=at-runStart;bytes+=inserted.Length*2L;last.Inserted=last.Inserted.Insert(index,inserted);last.TypedEnd=at+inserted.Length;return 4;
                }
            }
            if(inserted.Length==0&&removed.Length>0)return 0;
            if(!current.BackspaceKey&&inserted.IndexOf('\n')<0&&inserted.IndexOf('\r')<0&&last.Inserted.IndexOf('\n')<0&&last.Inserted.IndexOf('\r')<0&&SpliceTypedRun(last,at,removed,inserted))return 5;
        }
        if(deletion!=DeletionKind.None&&last.Deletion==deletion&&last.Removed.Length<256){
            if(at+removed.Length==last.At){bytes+=removed.Length*2L;last.Removed=removed+last.Removed;last.At=at;return 2;}
            if(at==last.At){bytes+=removed.Length*2L;last.Removed+=removed;return 3;}
        }
        return 0;
    }
    bool SpliceTypedRun(Edit last,int at,string removed,string inserted){
        if(!last.Typed||removed.Length==0)return false;
        int runStart=last.At,runEnd=last.At+last.Inserted.Length;
        if(at<runStart||at+removed.Length>runEnd)return false;
        int index=at-runStart;
        if(String.CompareOrdinal(last.Inserted,index,removed,0,removed.Length)!=0)return false;
        bytes+=(inserted.Length-removed.Length)*2L;
        last.Inserted=last.Inserted.Substring(0,index)+inserted+last.Inserted.Substring(index+removed.Length);
        int typedEnd=last.TypedEnd;
        if(typedEnd>at){
            if(typedEnd>=at+removed.Length)typedEnd+=inserted.Length-removed.Length;
            else typedEnd=at+inserted.Length;
        }
        last.TypedEnd=typedEnd;
        return true;
    }
    Edit FoldTypedGroup(int at,string original,string inserted,bool backspace){
        if(redo.Count>0||undo.Count==0||inserted.Length==0)return null;
        if(inserted.IndexOf('\n')>=0||inserted.IndexOf('\r')>=0)return null;
        Edit last=undo[undo.Count-1];
        if(last.NewlineToggle||last.Parts!=null||!last.Typed||last.BeforeMode.HasValue||last.AfterMode.HasValue||(savePointKnown&&Object.ReferenceEquals(last,saveAnchor)))return null;
        if(last.Inserted.Length>=1024)return null;
        if(original.Length>0)return (!backspace&&SpliceTypedRun(last,at,original,inserted))?last:null;
        int runStart=last.At,runEnd=last.At+last.Inserted.Length;
        if(at<runStart||at>runEnd)return null;
        if(at==runEnd){
            if(last.Inserted.Length>0&&(last.Inserted[last.Inserted.Length-1]=='\n'||last.Inserted[last.Inserted.Length-1]=='\r'))return null;
            bytes+=inserted.Length*2L;last.Inserted+=inserted;last.TypedEnd=at+inserted.Length;return last;
        }
        if(last.TypedEnd<0||at!=last.TypedEnd)return null;
        bytes+=inserted.Length*2L;last.Inserted=last.Inserted.Insert(at-runStart,inserted);last.TypedEnd=at+inserted.Length;return last;
    }
    internal static bool Applying;
    internal void RecordNewlineToggle(string before,string after,string beforeBuffer,byte[] beforeMixed,NewlineConverter.SelectionState selection){
        Add(new NewlineEdit {BeforeNewline=before,AfterNewline=after,BeforeBufferNewline=beforeBuffer,BeforeMixed=beforeMixed,Selection=selection,Atomic=true,Source=true,Removed="",Inserted=""});
    }
    internal bool IsNewlineStep(bool forward){var stack=forward?redo:undo;return stack.Count>0&&stack[stack.Count-1].NewlineToggle;}
    internal Edit Next(bool forward){var stack=forward?redo:undo;return stack.Count==0?null:stack[stack.Count-1];}
    internal ChapterMoveDescriptor PendingChapterMove(bool forward){
        var stack=forward?redo:undo;if(stack.Count==0)return null;var move=stack[stack.Count-1].ChapterMove;
        return move==null?null:forward?move:move.Reversed();
    }
    internal bool ApplySource(bool forward,SourceEditor editor){string newline=null;return ApplySource(forward,editor,ref newline);}
    internal bool ApplySource(bool forward,SourceEditor editor,ref string newline){return ApplySource(forward,editor,ref newline,null);}
    internal bool ApplySource(bool forward,SourceEditor editor,ref string newline,SavedBaseline baseline){bool was=Applying;Applying=true;try{return ApplySourceCore(forward,editor,ref newline,baseline);}finally{Applying=was;}}
    static bool SourceMatchesAt(ITextSource document,long offset,string expected){
        int length=expected.Length;
        if(offset<0||offset>document.TextLength-length)return false;
        int at=(int)offset;
        if(length<=4096){
            for(int i=0;i<length;i++)if(document.GetCharAt(at+i)!=expected[i])return false;
            return true;
        }
        return SavedBaseline.SourceMatchesString(length==document.TextLength?document:document.CreateSnapshot(at,length),expected);
    }
    System.Runtime.CompilerServices.ConditionalWeakTable<string,WeakReference> replaySpans;
    bool VerifyReplay(TextDocument document,long offset,string expected){
        if(expected.Length<SavedBaseline.LargeThresholdChars)return SourceMatchesAt(document,offset,expected);
        if(offset<0||offset>document.TextLength-expected.Length)return false;
        var span=document.CreateSnapshot((int)offset,expected.Length);
        if(!SavedBaseline.SourceMatchesString(span,expected))return false;
        if(span is RopeTextSource){
            if(replaySpans==null)replaySpans=new System.Runtime.CompilerServices.ConditionalWeakTable<string,WeakReference>();
            WeakReference cached;
            if(replaySpans.TryGetValue(expected,out cached))cached.Target=span;
            else replaySpans.Add(expected,new WeakReference(span));
        }
        return true;
    }
    void ReplaceReplay(TextDocument document,int at,int length,string replacement,SavedBaseline baseline){
        WeakReference cached;
        if(replacement.Length>=SavedBaseline.LargeThresholdChars){
            if(replaySpans!=null&&replaySpans.TryGetValue(replacement,out cached)){
                var span=cached.Target as RopeTextSource;
                if(span!=null){document.Replace(at,length,span);return;}
            }
            if(baseline!=null&&baseline.Snapshot is RopeTextSource&&baseline.Length-replacement.Length==document.TextLength-length){
                var saved=baseline.Length==replacement.Length?baseline.Snapshot:baseline.Snapshot.CreateSnapshot(at,replacement.Length);
                if(SavedBaseline.SourceMatchesString(saved,replacement)){document.Replace(at,length,saved);return;}
            }
        }
        document.Replace(at,length,replacement);
    }
    bool ApplySourceCore(bool forward,SourceEditor editor,ref string newline,SavedBaseline baseline){
        var from=forward?redo:undo;var to=forward?undo:redo;if(from.Count==0)return false;var edit=from[from.Count-1];if(edit.BeforeMode.HasValue||edit.AfterMode.HasValue)return false;
        var newlineEdit=edit as NewlineEdit;
        if(newlineEdit!=null){
            string expected=forward?newlineEdit.BeforeNewline:newlineEdit.AfterNewline;
            string target=forward?newlineEdit.AfterNewline:newlineEdit.BeforeNewline;
            string expectedBuffer=forward?newlineEdit.BeforeBufferNewline:newlineEdit.AfterNewline;
            string targetBuffer=forward?newlineEdit.AfterNewline:(newlineEdit.BeforeBufferNewline??target);
            byte[] targetMixed=forward?null:newlineEdit.BeforeMixed;
            byte[] expectedMixed=forward?newlineEdit.BeforeMixed:null;
            if(newline!=expected||!NewlineConverter.Replay(editor.Document,targetBuffer,expectedBuffer,targetMixed,expectedMixed,editor))throw new MismatchException("Newline history does not match its source");
            newline=target;newlineEdit.Selection.Restore(editor);
        }
        else if(edit.Parts==null){
            string expected=forward?edit.Removed:edit.Inserted;
            if(!VerifyReplay(editor.Document,edit.At,expected))throw new MismatchException("History does not match its source");
            if(edit.Steps!=null&&edit.Steps.Count>0){
                editor.RunBulkUpdate(delegate{
                    if(forward){for(int i=0;i<edit.Steps.Count;i++){var step=edit.Steps[i];if(step.LogicalRewrite)LineMarks.NoteRewrite(editor.Document);ReplaceReplay(editor.Document,step.Offset,step.Removed.Length,step.Inserted,baseline);}}
                    else{for(int i=edit.Steps.Count-1;i>=0;i--){var step=edit.Steps[i];if(step.LogicalRewrite)LineMarks.NoteRewrite(editor.Document);ReplaceReplay(editor.Document,step.Offset,step.Inserted.Length,step.Removed,baseline);}}
                });
            }else{
                string replacement=forward?edit.Inserted:edit.Removed;
                editor.RunBulkUpdate(delegate{if(edit.LogicalRewrite)LineMarks.NoteRewrite(editor.Document);ReplaceReplay(editor.Document,edit.At,expected.Length,replacement,baseline);});
            }
            RestoreSourceSelection(editor,forward,edit,edit.At,edit.Removed.Length,edit.Inserted.Length);
        }
        else{
            long shift=0;foreach(var part in edit.Parts){long at=part.At+(forward?0:shift);string expected=forward?part.Removed:part.Inserted;if(!VerifyReplay(editor.Document,at,expected))throw new MismatchException("Compound history does not match its source");shift+=part.Inserted.Length-part.Removed.Length;}
            editor.RunBulkUpdate(delegate{
                if(forward){for(int i=edit.Parts.Count-1;i>=0;i--){var part=edit.Parts[i];if(part.LogicalRewrite||(edit.LogicalRewrite&&edit.Parts.Count==1))LineMarks.NoteRewrite(editor.Document);ReplaceReplay(editor.Document,part.At,part.Removed.Length,part.Inserted,baseline);}}
                else foreach(var part in edit.Parts){if(part.LogicalRewrite||(edit.LogicalRewrite&&edit.Parts.Count==1))LineMarks.NoteRewrite(editor.Document);ReplaceReplay(editor.Document,part.At,part.Inserted.Length,part.Removed,baseline);}
            });
            RestoreSourceSelection(editor,forward,edit,edit.Parts[0].At,edit.Parts[0].Removed.Length,edit.Parts[0].Inserted.Length);
        }
        from.RemoveAt(from.Count-1);to.Add(edit);
        if(forward)SealTypingRun();
        return true;
    }
    // Setting AvalonEdit's caret alone does not synchronously clear an existing selection; restore even an empty selection explicitly.
    static void RestoreSourceSelection(SourceEditor editor,bool forward,Edit edit,int at,int removedLength,int insertedLength){
        int start=forward?edit.AfterSelStart:edit.BeforeSelStart,length=forward?edit.AfterSelLength:edit.BeforeSelLength;
        if(start>=0){MainWindow.SelectClamped(editor,start,length);return;}
        int caret=forward?edit.AfterCaret:edit.BeforeCaret;if(caret>=0){editor.CaretIndex=MainWindow.ClampCaretOffset(editor.Document,caret);return;}
        if(edit.Source&&edit.Parts==null&&removedLength>0&&insertedLength>0){MainWindow.SelectClamped(editor,at,forward?insertedLength:removedLength);return;}
        editor.CaretIndex=MainWindow.ClampCaretOffset(editor.Document,at+(forward?insertedLength:removedLength));
    }
    internal string ReplayModeSource(bool forward,ITextSource document){
        var from=forward?redo:undo;var to=forward?undo:redo;var edit=from[from.Count-1];
        string expected=forward?edit.Removed:edit.Inserted,replacement=forward?edit.Inserted:edit.Removed;
        var recorded=edit as RecordedEdit;
        string result=recorded==null?null:recorded.Reuse(null,document,forward);
        if(result==null){
            if(!SourceMatchesAt(document,edit.At,expected))throw new MismatchException("History does not match its source");
            if(expected!=replacement)result=Splice(null,document,edit.At,expected.Length,replacement);
        }
        from.RemoveAt(from.Count-1);to.Add(edit);return result;
    }
    internal string Undo(string value){if(!CanUndo)return value;var edit=undo[undo.Count-1];string result=ApplyParts(value,edit,false);undo.RemoveAt(undo.Count-1);redo.Add(edit);return result;}
    internal string Redo(string value){if(!CanRedo)return value;var edit=redo[redo.Count-1];string result=ApplyParts(value,edit,true);redo.RemoveAt(redo.Count-1);undo.Add(edit);return result;}
}
public partial class MainWindow {
    readonly DocumentHistory fallbackHistory=new DocumentHistory();
    DocumentHistory History {get{return activeDocument==null?fallbackHistory:activeDocument.History;}}
    void AcceptEdit(string value){if(!BufferMatchesSavedString(value))value=NormalizeLineEndings(value,documentNewline);History.Record(text,value);text=value;}
    bool SourceMatchesSaved(){
        if(documentNewline!=savedNewline)return false;
        if(History.SavePointMatch()==true){
            if(savedBaseline!=null&&source!=null&&source.Document!=null){
                savedBaseline.DirtyVersion=null;
                savedBaseline.CleanVersion=new WeakReference(source.Document.Version);
            }
            return true;
        }
        if(!String.IsNullOrEmpty(saved)){savedBaseline=null;return SavedBaseline.SourceMatchesString(source.Document,saved);}
        if(savedBaseline!=null)return savedBaseline.MatchesDocument(source.Document);
        return source.Document.TextLength==0;
    }
    System.Windows.Threading.DispatcherTimer historyResetNoticeTimer;
    void ResetMismatchedHistory(){
#if PROBES
        DocumentHistory.ResetCount++;
#endif
        History.Clear();
        if(historyResetNoticeTimer==null){historyResetNoticeTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(4)};historyResetNoticeTimer.Tick+=delegate{historyResetNoticeTimer.Stop();UpdateTitle();};Closed+=delegate{historyResetNoticeTimer.Stop();};}
        historyResetNoticeTimer.Stop();historyResetNoticeTimer.Start();UpdateTitle();
    }
    void RestoreHistory(bool redo){try{RestoreHistoryCore(redo);}catch(DocumentHistory.MismatchException){ResetMismatchedHistory();}}
    void RestoreHistoryCore(bool redo){
        if(documentOperationBusy)return;FlushDocumentChanges();if(redo?!History.CanRedo:!History.CanUndo)return;if(!editing&&(PlainText||!History.ReadingTick(redo,source.Document)))return;
        bool newlineStep=History.IsNewlineStep(redo),applied=false;
        var restoredMode=redo?History.RedoMode:History.UndoMode;
        if(SaveAlreadyPending&&(newlineStep||(restoredMode.HasValue&&restoredMode.Value!=PlainText)))return;
        var anchor=newlineStep?NewlineConverter.ViewAnchor.Capture(source):default(NewlineConverter.ViewAnchor);
        var chapterMove=newlineStep?null:History.PendingChapterMove(redo);
        var modeSelection=default(NewlineConverter.SelectionState);
        int start=0,length=0;double scroll=0;
        var nextEdit=History.Next(redo);
        var marks=LineMarks.Replay(source==null?null:source.Document,nextEdit,redo);
        bool replayApplied=false;
        try{
            if(chapterMove!=null&&source!=null&&source.Document!=null){
                var doc=source.Document;
                RunWithoutNavigationHistory(delegate{
                    applied=ApplyLineRemap(doc,chapterMove,delegate{loading=true;try{return History.ApplySource(redo,source,ref documentNewline,savedBaseline);}finally{loading=false;}});
                });
            }else{loading=true;try{applied=History.ApplySource(redo,source,ref documentNewline,savedBaseline);}finally{loading=false;}}
            replayApplied=applied;
            if(!applied){
                if(restoredMode.HasValue)modeSelection=NewlineConverter.SelectionState.Capture(source);
                else{start=source.SelectionStart;length=source.SelectionLength;}
                scroll=source.VerticalOffset;
                string afterText;bool changed;
                if(nextEdit!=null&&nextEdit.Parts==null&&source.Document!=null&&
                    (sourceSnapshotDirty?source.Document.TextLength>=SavedBaseline.LargeThresholdChars:bufferTextElided)){
                    documentText="";sourceSnapshotDirty=false;bufferTextElided=true;
                    afterText=History.ReplayModeSource(redo,source.Document);
                    changed=afterText!=null;
                }else{
                    string beforeText=text;
                    afterText=redo?History.Redo(beforeText):History.Undo(beforeText);
                    changed=!String.Equals(beforeText,afterText,StringComparison.Ordinal);
                }
                if(changed)text=afterText;
                if(restoredMode.HasValue)textMode=restoredMode;
                RenderSurface(changed);
                replayApplied=true;
            }
        }finally{marks(replayApplied);}
        if(textGutter!=null)textGutter.InvalidateIfChanged();
        if(applied){
            SyncSourceHistorySnapshot();
            if(newlineStep){RefreshAfterNewlineChange(anchor);return;}
            UpdateTitle();if(searchTextPending)RefreshSearchNow();RefreshOutline();source.Focus();
            QueueCaretRowVisible();return;
        }
        bool clean=SourceMatchesSaved();if(source!=null&&source.Document!=null&&(savedBaseline!=null||source.Document.TextLength>=SavedBaseline.LargeThresholdChars)){if(clean&&savedBaseline!=null)savedBaseline.CleanVersion=new WeakReference(source.Document.Version);documentText="";bufferTextElided=true;sourceSnapshotDirty=!clean;}LayoutMode();
        if(textGutter!=null)textGutter.InvalidateIfChanged();
        RunWithoutNavigationHistory(delegate{if(restoredMode.HasValue)modeSelection.Restore(source);else SelectClamped(source,start,length);});source.ScrollToVerticalOffset(scroll);source.Focus();
    }
    void SyncSourceHistorySnapshot(){
        if(!SourceMatchesSaved()){sourceSnapshotDirty=true;return;}
        if(savedBaseline!=null||bufferTextElided){documentText="";sourceSnapshotDirty=false;bufferTextElided=true;}
        else{documentText=saved;sourceSnapshotDirty=false;sourceMirrorOutdated=false;bufferTextElided=false;}
    }
}
}
