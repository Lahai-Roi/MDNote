using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal sealed class ChapterMovePlan {
    internal CommandResult Command;
    internal int NewHeadingOffset, SourceStartOffset, SourceEndOffset, TargetInsertOffset;
    internal Func<int,int> MapOffset, MapLine;
}

internal static class OutlineReorder {
    struct FailedOpener { internal int Line,ReachEnd; internal bool Guarded; }
    struct OpenGap { internal int First,Last; }
    sealed class Boundaries {
        internal ITextSourceVersion Version;
        readonly List<int> changes=new List<int>(),owners=new List<int>();
        readonly List<int> verbatimChanges=new List<int>();
        readonly List<FailedOpener> failedOpeners=new List<FailedOpener>();
        readonly List<OpenGap> gaps=new List<OpenGap>();
        readonly HashSet<int> literalTags=new HashSet<int>();
        readonly Dictionary<int,List<DetailsFold.Block>> enclosing=new Dictionary<int,List<DetailsFold.Block>>();
        internal readonly MarkdownLivePreview.ChapterSlotScan Slots;
        internal Boundaries(TextDocument document):this(document,delegate(Action<MarkdownLivePreview.StreamBlockLine> visit){
            MarkdownLivePreview.WalkBlocks(document.CreateSnapshot(),CancellationToken.None,visit);
        }){}
        internal Boundaries(TextDocument document,Action<Action<MarkdownLivePreview.StreamBlockLine>> walk){
            Version=document.Version;
            var stack=new List<int>();
            bool verbatim=false,openAfter=false;
            var slots=new MarkdownLivePreview.ChapterSlotScan(document.LineCount);Slots=slots;
            walk(delegate(MarkdownLivePreview.StreamBlockLine row){
                string text=row.Text;
                slots.Visit(row);
                var b=row.Block;
                bool openBefore=b.InFrontMatter||MarkdownLivePreview.IsVerbatimOpen(b.Before);
                if(openBefore!=verbatim){verbatimChanges.Add(row.LineNumber);verbatim=openBefore;}
                openAfter=MarkdownLivePreview.IsVerbatimOpen(b.After);
                if(openBefore){
                    if(text!=null&&text.TrimStart().StartsWith("<",StringComparison.Ordinal))literalTags.Add(row.LineNumber);
                }
                int reachEnd;bool guarded;
                if(!b.IsVerbatim&&MarkdownLivePreview.IsFailedChapterLookaheadOpener(document,row,out reachEnd,out guarded))
                    failedOpeners.Add(new FailedOpener {Line=row.LineNumber,ReachEnd=reachEnd,Guarded=guarded});
                int depth=b.After.HtmlDepth;
                if(stack.Count==depth)return;
                while(stack.Count>depth)stack.RemoveAt(stack.Count-1);
                while(stack.Count<depth)stack.Add(row.LineNumber);
                changes.Add(row.LineNumber+1);owners.Add(depth==0?0:stack[depth-1]);
            });
            if(openAfter!=verbatim)verbatimChanges.Add(document.LineCount+1);
            BuildGaps(document.LineCount+1);
        }
        void BuildGaps(int last){
            int change=0,owner=0,verb=0,failed=0,through=0,start=0;
            for(int line=1;line<=last;line++){
                if(change<changes.Count&&changes[change]==line)owner=owners[change++];
                if(verb<verbatimChanges.Count&&verbatimChanges[verb]==line)verb++;
                if(failed<failedOpeners.Count&&failedOpeners[failed].Line<line){
                    var op=failedOpeners[failed++];
                    through=Math.Max(through,op.Guarded?op.ReachEnd:op.ReachEnd+1);
                }
                if(owner==0&&(verb&1)==0&&line>through&&!Slots.Blocked(line)){
                    if(start==0)start=line;
                }else if(start!=0){
                    gaps.Add(new OpenGap {First=start,Last=line-1});start=0;
                }
            }
            if(start!=0)gaps.Add(new OpenGap {First=start,Last=last});
        }
        int FirstGapEndingAtOrAfter(int line){
            int lo=0,hi=gaps.Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(gaps[mid].Last<line)lo=mid+1;else hi=mid;
            }
            return lo;
        }
        internal bool Open(int line){
            int index=FirstGapEndingAtOrAfter(line);
            return index<gaps.Count&&gaps[index].First<=line;
        }
        internal int Nearest(int line,bool down,int limit,Func<int,bool> hidden){
            int right=FirstGapEndingAtOrAfter(line);
            int left=right<gaps.Count&&gaps[right].First<=line?right:right-1;
            int lower=left<0?0:Math.Min(gaps[left].Last,line);
            int upper=right==gaps.Count?0:Math.Max(gaps[right].First,line);
            while(lower!=0||upper!=0){
                long upDistance=lower==0?Int64.MaxValue:(long)line-lower;
                long downDistance=upper==0?Int64.MaxValue:(long)upper-line;
                if(Math.Min(upDistance,downDistance)>limit)break;
                if(downDistance<upDistance||downDistance==upDistance&&down){
                    if(!hidden(upper))return upper;
                    if(upper<gaps[right].Last)upper++;
                    else upper=++right<gaps.Count?gaps[right].First:0;
                }else{
                    if(!hidden(lower))return lower;
                    if(lower>gaps[left].First)lower--;
                    else lower=--left>=0?gaps[left].Last:0;
                }
            }
            return 0;
        }
        internal int Before(int line){
            int i=changes.BinarySearch(line);if(i<0)i=~i-1;
            return i<0?0:owners[i];
        }
        internal bool InsideVerbatim(int line){
            int i=verbatimChanges.BinarySearch(line);if(i<0)i=~i-1;
            return (i&1)==0;
        }
        internal bool AffectsFailedOpener(int srcFirst,int srcLast,int targetLine){
            for(int i=0;i<failedOpeners.Count;i++){
                var op=failedOpeners[i];
                if(op.Line>srcLast&&op.Line>=targetLine)break;
                if(op.Line>=srcFirst&&op.Line<=srcLast)return true;
                int insertLimit=op.Guarded?op.ReachEnd:op.ReachEnd+1;
                if(op.Line<srcFirst&&srcFirst<=op.ReachEnd)return true;
                if(op.Line<targetLine&&targetLine<=insertLimit)return true;
            }
            return false;
        }
        internal bool Literal(DocumentLine line){return literalTags.Contains(line.LineNumber);}
        internal List<DetailsFold.Block> Enclosing(TextDocument document,int n,Func<DocumentLine,bool> literal){
            var line=n<=document.LineCount?document.GetLineByNumber(n):null;
            if(literal!=null)return DetailsFold.EnclosingBlocks(document,line,literal);
            List<DetailsFold.Block> found;
            if(!enclosing.TryGetValue(n,out found))enclosing[n]=found=DetailsFold.IndexedEnclosures(document,line,Literal,false,this);
            return found;
        }
    }
    static readonly ConditionalWeakTable<List<HeadingEntry>,Boundaries> boundaries=new ConditionalWeakTable<List<HeadingEntry>,Boundaries>();
    internal static HeadingStructure Capture(TextDocument document){
        HeadingStructure headings=null;
        var bounds=new Boundaries(document,delegate(Action<MarkdownLivePreview.StreamBlockLine> visit){
            headings=HeadingStructure.Capture(document,CancellationToken.None,visit);
        });
        boundaries.Add(headings.Entries,bounds);
        return headings;
    }
#if PROBES
    internal static void PrepareBoundaries(TextDocument document,List<HeadingEntry> headings){
        boundaries.GetValue(headings,key=>new Boundaries(document));
    }
#endif
    internal static int FindHeadingIndexByOffset(List<HeadingEntry> headings,int offset){
        int lo=0,hi=headings.Count-1;
        while(lo<=hi){int mid=lo+(hi-lo)/2,at=headings[mid].Offset;
            if(offset==at)return mid;if(offset<at)hi=mid-1;else lo=mid+1;
        }
        return -1;
    }
    static bool SourceComplete(TextDocument document,Boundaries bounds,HeadingEntry src,Func<DocumentLine,bool> isLiteralLine){
        int owner=bounds.Before(src.LineNumber);
        if(owner!=bounds.Before(src.SectionEndLine+1)||bounds.InsideVerbatim(src.LineNumber)||bounds.InsideVerbatim(src.SectionEndLine+1))return false;
        if(owner==0)return true;
        var start=bounds.Enclosing(document,src.LineNumber,isLiteralLine);
        var end=bounds.Enclosing(document,src.SectionEndLine,isLiteralLine);
        for(int i=0;i<start.Count;i++)
            if(i>=end.Count||start[i].Opener!=end[i].Opener||start[i].Closer.LineNumber<=src.SectionEndLine)return false;
        return true;
    }
    static bool TargetOutsideVerbatim(Boundaries bounds,int sourceFirst,int sourceLast,int targetLine){
        return !bounds.InsideVerbatim(targetLine)&&!bounds.AffectsFailedOpener(sourceFirst,sourceLast,targetLine);
    }
    static Boundaries CurrentBoundaries(TextDocument document,List<HeadingEntry> headings){
        var bounds=boundaries.GetValue(headings,key=>new Boundaries(document));
        return Object.ReferenceEquals(bounds.Version,document.Version)?bounds:null;
    }
    internal static bool CanCopy(TextDocument document,List<HeadingEntry> headings,int sourceIndex){
        if(document==null||headings==null||sourceIndex<0||sourceIndex>=headings.Count)return false;
        var bounds=CurrentBoundaries(document,headings);
        return bounds!=null&&SourceComplete(document,bounds,headings[sourceIndex],null);
    }
    internal static bool SlotOpen(TextDocument document,List<HeadingEntry> headings,int line){
        if(document==null||headings==null||line<1||line>document.LineCount+1)return false;
        var bounds=CurrentBoundaries(document,headings);
        return bounds!=null&&bounds.Open(line);
    }
    internal static int NearestSlot(TextDocument document,List<HeadingEntry> headings,int line,bool down,Func<int,bool> hidden){
        var bounds=CurrentBoundaries(document,headings);
        return bounds==null?0:bounds.Nearest(line,down,document.LineCount+1,hidden);
    }
    internal static bool InsideObject(TextDocument document,List<HeadingEntry> headings,int line){
        var bounds=CurrentBoundaries(document,headings);
        return bounds==null||bounds.Slots.Solid(line);
    }
    internal static bool CanMove(TextDocument document,List<HeadingEntry> headings,int sourceIndex,int targetIndex,bool insertAfter,Func<DocumentLine,bool> isLiteralLine){
        if(document==null||headings==null||sourceIndex<0||sourceIndex>=headings.Count||targetIndex<0||targetIndex>=headings.Count)return false;
        var src=headings[sourceIndex];var tgt=headings[targetIndex];
        if(tgt.LineNumber>=src.LineNumber&&tgt.LineNumber<=src.SectionEndLine)return false;
        int at=insertAfter?tgt.SectionEndOffset:tgt.Offset;
        if(at>=src.Offset&&at<=src.SectionEndOffset)return false;
        var bounds=CurrentBoundaries(document,headings);
        if(bounds==null)return false;
        int targetLine=insertAfter?tgt.SectionEndLine+1:tgt.LineNumber;
        int owner=bounds.Before(src.LineNumber);
        if(owner!=bounds.Before(targetLine)||!SourceComplete(document,bounds,src,isLiteralLine)||
            !TargetOutsideVerbatim(bounds,src.LineNumber,src.SectionEndLine,targetLine))return false;
        if(!MarkdownLivePreview.ChapterSeamsKeepStructure(document,src.LineNumber,src.SectionEndLine,targetLine))return false;
        if(owner==0)return true;
        var start=bounds.Enclosing(document,src.LineNumber,isLiteralLine);
        var target=bounds.Enclosing(document,targetLine,isLiteralLine);
        if(start.Count!=target.Count)return false;
        for(int i=0;i<start.Count;i++)if(start[i].Opener!=target[i].Opener)return false;
        return true;
    }
    internal static ChapterMovePlan PlanMove(TextDocument document,List<HeadingEntry> headings,int sourceIndex,int targetIndex,bool insertAfter,string documentNewline,Func<DocumentLine,bool> isLiteralLine){
        if(!CanMove(document,headings,sourceIndex,targetIndex,insertAfter,isLiteralLine))return null;
        var src=headings[sourceIndex];var tgt=headings[targetIndex];
        int s=src.Offset,e=src.SectionEndOffset,t=insertAfter?tgt.SectionEndOffset:tgt.Offset;
        int deleteAt=s,prefix=0,keep=e-s;
        string nl=documentNewline??NewlineConverter.DefaultNewline;
        var last=document.GetLineByNumber(document.LineCount);
        bool unterminated=last.Length!=0;
        bool tail=e==document.TextLength&&unterminated,append=t==document.TextLength&&unterminated;
        string text=document.GetText(s,keep);
        if(tail){
            deleteAt=document.GetLineByNumber(src.LineNumber-1).EndOffset;text+=nl;
        }else if(append){
            keep-=document.GetLineByOffset(e-1).DelimiterLength;
            text=nl+text.Substring(0,keep);prefix=nl.Length;
        }
        int removed=e-deleteAt,added=text.Length,landing=t-(t>s?removed:0)+prefix;
        var command=new CommandResult {SelectionStart=landing};
        command.Add(deleteAt,removed,String.Empty);command.Add(t,0,text);command.SortEdits();
        int first=src.LineNumber,limit=document.GetLineByOffset(e).LineNumber+(tail?1:0);
        int dest=document.GetLineByOffset(t).LineNumber+(append?1:0),count=limit-first;
        int landingLine=dest-(dest>first?count:0);
        return new ChapterMovePlan {Command=command,SourceStartOffset=s,SourceEndOffset=e,TargetInsertOffset=t,NewHeadingOffset=landing,
            MapOffset=delegate(int p){
                if(p>=s&&(p<e||tail&&p==e))return landing+Math.Min(p-s,keep);
                if(p>=deleteAt&&p<s)return deleteAt+added;
                return p-(p>=e?removed:0)+(p>=t&&!(append&&p==t)?added:0);
            },
            MapLine=delegate(int n){
                if(n>=first&&n<limit)return landingLine+n-first;
                return n-(n>=limit?count:0)+(n>=dest?count:0);
            }};
    }
}

internal static partial class MarkdownLivePreview {
    struct ChapterBlockSource : IBlockLineSource {
        readonly TextDocument document;
        readonly int first, middle, end, split;
        internal int Number;
        internal ChapterBlockSource(TextDocument document,int first,int middle,int end,int number) {
            this.document=document;this.first=first;this.middle=middle;this.end=end;
            split=first+end-middle;Number=number;
        }
        int OriginalNumber(int n) {
            return n<first||n>=end?n:n<split?n+middle-first:n-(end-middle);
        }
        public bool HasLine(int ahead) { return Number+ahead>=1&&Number+ahead<=document.LineCount; }
        public int LineNumber(int ahead) { return HasLine(ahead)?Number+ahead:0; }
        public DocumentLine DocumentLineAt(int ahead) {
            return HasLine(ahead)?document.GetLineByNumber(OriginalNumber(Number+ahead)):null;
        }
        DocumentLineSource At(int ahead) { return new DocumentLineSource(document,DocumentLineAt(ahead)); }
        public int LineLength(int ahead) { return At(ahead).LineLength(0); }
        public int CharScanLimit(int ahead) { return LineLength(ahead); }
        public char CharAt(int ahead,int column) { return At(ahead).CharAt(0,column); }
        public string ShortText(int ahead) { return At(ahead).ShortText(0); }
        public string Text(int ahead,int maxChars) { return At(ahead).Text(0,maxChars); }
        public TextDocument DocumentAt() { return document; }
        internal int PreviousOriginalNumber { get { return OriginalNumber(Number-1); } }
    }
    internal static bool ChapterSeamsKeepStructure(TextDocument document,int start,int last,int target) {
        var final=document.GetLineByNumber(document.LineCount);
        int limit=final.Length==0?final.LineNumber:final.LineNumber+1;
        int finish=Math.Min(last+1,limit);
        target=Math.Min(target,limit);
        int first=target<start?target:start,middle=target<start?start:finish,end=target<start?finish:target;
        int[] seams={first,first+end-middle,end};
        int front;
        BlockCache cache=AttachedBlocks(document,out front);
        if(cache==null||front<0)front=EffectiveFrontMatterEnd(document);
        if(first<=200&&front!=PlannedFrontMatterEnd(new ChapterBlockSource(document,first,middle,end,1)))return false;
        int checkedThrough=0;
        foreach(int right in seams) {
            int n=Math.Max(Math.Max(1,right-1),checkedThrough+1);
            if(n>right||n>document.LineCount)continue;
            var source=new ChapterBlockSource(document,first,middle,end,n);
            var left=source.DocumentLineAt(-1);
            BlockState state=left==null?new BlockState():ChapterOriginalBlock(document,left,cache,front).After;
            for(;source.HasLine(0);source.Number++) {
                var line=source.DocumentLineAt(0);
                var original=ChapterOriginalBlock(document,line,cache,front);
                bool sawTable;
                int counted;
                string text;
                var after=StepBlockCore(source,state,front,false,false,out sawTable,out text,out counted,false);
                var placed=BuildLineBlockInfo(source,ref text,front,state,after);
                if(!SamePlannedRow(original,placed)||original.After.Quote!=after.Quote||original.After.ItemQuote!=after.ItemQuote||
                    original.After.HtmlDepth!=after.HtmlDepth||original.After.HtmlStart!=after.HtmlStart)return false;
                if(!BlankLine(source.ShortText(0))&&original.After.List!=after.List&&
                    (original.After.List==null||!original.After.List.Same(after.List)))return false;
                if(ReadSetextUnderlineLevel(text)>0) {
                    bool wasHeading=HeadingBlock(original)&&original.Before.Setext;
                    bool isHeading=HeadingBlock(placed)&&state.Setext;
                    if(wasHeading!=isHeading||isHeading&&source.PreviousOriginalNumber!=line.LineNumber-1)return false;
                }
                checkedThrough=source.Number;
                if(source.Number>=right&&original.After.Equals(after))break;
                state=after;
            }
        }
        return true;
    }
    static LineBlockInfo ChapterOriginalBlock(TextDocument document,DocumentLine line,BlockCache cache,int front) {
        if(cache==null)return BlockAt(document,line,false,int.MaxValue);
        cache.TryEnsure(line.LineNumber,int.MaxValue);
        return GateBlock(new DocumentLineSource(document,line),front,cache.Before(line.LineNumber),cache.After(line.LineNumber));
    }
    internal static bool IsFailedChapterLookaheadOpener(TextDocument document,StreamBlockLine row,out int reachEnd,out bool guarded){
        reachEnd=row.LineNumber;guarded=false;
        if(row.Text==null)return false;
        int p=SkipHeadingSpace(row.Text,0);
        if(p>3||p==row.Text.Length||(row.Text[p]!='$'&&row.Text[p]!='<'))return false;
        var source=new DocumentLineSource(document,document.GetLineByNumber(row.LineNumber));
        int closer;
        var closure=LookaheadClosure(source,row.Block.Before,CommandBlockScanLimit,out closer);
        if(closure!=BlockClosure.Unclosed&&closure!=BlockClosure.Unknown)return false;
        if(row.Text[p]=='$'){
            int limit=Math.Min(CommandBlockScanLimit,MathRender.BlockLines);
            for(int count=1;count<=limit&&source.HasLine(count);count++){
                if(source.LineLength(count)>ParseLimit){reachEnd=row.LineNumber+count;guarded=true;return true;}
                if(BlankLine(source.ShortText(count))){
                    reachEnd=Math.Min(document.LineCount,row.LineNumber+(count==1?2:count));
                    guarded=count>1||row.LineNumber+2<=document.LineCount;
                    return true;
                }
                reachEnd=row.LineNumber+count;
            }
            return true;
        }
        string htmlText=HtmlTableOpenerAt(source,row.Block.Before);
        if(htmlText==null)return false;
        var scanner=new HtmlTableModel.TableCloseScanner(true);
        int firstScan=scanner.ScanLine(htmlText);
        if(firstScan!=0)return false;
        int totalChars=source.LineLength(0)+1,htmlLimit=HtmlTableModel.BlockLines-1;
        for(int count=1;count<=htmlLimit&&source.HasLine(count);count++){
            totalChars+=source.LineLength(count)+1;
            if(totalChars>HtmlTableModel.SourceLimit+2){reachEnd=row.LineNumber+count;guarded=true;return true;}
            string nextText=source.Text(count,HtmlTableModel.SourceLimit);
            if(nextText!=null&&scanner.ScanLine(nextText)<0){reachEnd=row.LineNumber+count;guarded=true;return true;}
            reachEnd=row.LineNumber+count;
        }
        return true;
    }
}
}
