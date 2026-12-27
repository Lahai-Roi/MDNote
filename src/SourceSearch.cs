using System;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;using System.Windows;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {public partial class MainWindow {
CancellationTokenSource parallelSearchCancellation;TextDocument parallelSearchDocument;ITextSourceVersion parallelSearchVersion;string parallelSearchQuery;StringComparison parallelSearchComparison;SearchProjectionKey parallelSearchKey;SearchMap parallelSearchMap;List<int> parallelSearchMatches;int pendingSearchDirection;bool pendingSearchStrictAfter;TextAnchor pendingSearchAnchor;TextDocument pendingSearchAnchorDocument;bool pendingSearchAfterCaption;int pendingSearchAfterVis=-1;bool searchWindowClosed;
const int ParallelSearchThreshold=32*1024;
ITextSource pendingRegexSnapshot;
bool pendingSearchRecordNavHistory;Action pendingReplace;
bool LargeSourceSearch {get{
    if(!CodeMode||source==null||source.Document==null)return false;
    int start,end;
    return (SearchScopeBounds(out start,out end)?end-start:source.Document.TextLength)>=ParallelSearchThreshold;
}}
bool UsesParallelSearch {get{return LargeSourceSearch;}}
bool ParallelSearchKeyCurrent(){return parallelSearchKey.Equals(CurrentSearchProjectionKey())&&parallelSearchQuery==QueryText()&&parallelSearchComparison==Comparison;}
bool ParallelSearchReferenceGenerationChanged(SearchProjectionKey current){
    if(!current.LiveVisible||!parallelSearchKey.LiveVisible||parallelSearchQuery!=QueryText()||parallelSearchComparison!=Comparison||
        current.LiveKey.ReferenceIdsGeneration==parallelSearchKey.LiveKey.ReferenceIdsGeneration)return false;
    current.LiveKey.ReferenceIdsGeneration=parallelSearchKey.LiveKey.ReferenceIdsGeneration;
    return parallelSearchKey.Equals(current);
}
bool LargeSearchCurrent(){return parallelSearchMap!=null&&!parallelSearchMap.TimedOut&&ParallelSearchKeyCurrent();}
void CancelParallelSearch(){CancelReplaceExpansion();if(parallelSearchCancellation!=null){parallelSearchCancellation.Cancel();parallelSearchCancellation.Dispose();parallelSearchCancellation=null;}pendingRegexSnapshot=null;parallelSearchMap=null;parallelSearchMatches=null;parallelSearchDocument=null;parallelSearchVersion=null;parallelSearchKey=new SearchProjectionKey();pendingSearchDirection=0;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;pendingReplace=null;}
const int SearchBlockSize=16384;
static readonly int SearchParallelism=Math.Max(1,Environment.ProcessorCount-1);
static bool ImmutableSearchSnapshot(ITextSource source){
    return source.GetType()==typeof(RopeTextSource)||source.GetType()==typeof(StringTextSource);
}
static int SearchWorkers(int length,int slots){
    if(length<1024*1024)return 1;
    return Math.Min(Math.Min(slots,length/ParallelSearchThreshold),SearchParallelism);
}
sealed class LiteralSkip {
    internal readonly string Word;
    readonly int[] distances=new int[256],ordinalDistances;
    readonly bool ignoreCase,regex;
    internal const int UseFramework=-2;
    internal LiteralSkip(string word,bool ignoreCase,bool regex){
        this.ignoreCase=ignoreCase;this.regex=regex;
        if(ignoreCase&&!regex)ordinalDistances=new int[256];
        Word=regex&&ignoreCase?word.ToLowerInvariant():word;
        int last=Word.Length-1;
        for(int i=0;i<distances.Length;i++)distances[i]=Word.Length;
        for(int i=0;i<=last;i++){
            char c=Word[i];
            distances[c&255]=last-i;
            if(ignoreCase&&(uint)((c|32)-'a')<26)distances[c^32]=last-i;
        }
    }
    internal static LiteralSkip ForLiteral(string word,StringComparison comparison){
        if(comparison==StringComparison.Ordinal)return new LiteralSkip(word,false,false);
        if(comparison!=StringComparison.OrdinalIgnoreCase)return null;
        const string letters="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        for(int i=0;i<word.Length;i++){
            char c=word[i];
            if(c>=128&&(Char.IsSurrogate(c)||letters.IndexOf(c.ToString(),StringComparison.OrdinalIgnoreCase)>=0))return null;
        }
        return new LiteralSkip(word,true,false);
    }
    int OrdinalDistance(char c){
        int slot=c&255,entry=Volatile.Read(ref ordinalDistances[slot]);
        if(((uint)entry>>16)==c)return entry&65535;
        int distance=Word.Length-1-Word.LastIndexOf(c.ToString(),StringComparison.OrdinalIgnoreCase);
        Volatile.Write(ref ordinalDistances[slot],(c<<16)|distance);
        return distance;
    }
    internal int Find(string text,char[] buffer,int at,int until){
        string word=Word;
        int last=word.Length-1,work=until-at+last;
        int[] skip=distances;
        while(at<until){
            char tail=text!=null?text[at+last]:buffer[at+last];
            int shift=tail==word[last]?0:ignoreCase&&tail>=128?(regex?skip[Char.ToLowerInvariant(tail)&255]:OrdinalDistance(tail)):skip[tail&255];
            if(shift!=0){
                if(shift>=until-at)break;
                at+=shift;continue;
            }
            int i=0;
            for(;i<=last;i++){
                char c=text!=null?text[at+i]:buffer[at+i],n=word[i];
                if(c==n)continue;
                if(!ignoreCase)break;
                if((c|n)<128){
                    if((c^n)==32&&(uint)((c|32)-'a')<26)continue;
                    break;
                }
                if(regex){
                    if(Char.ToLowerInvariant(c)==n)continue;
                    break;
                }
                if(c>=128){
                    int same=last-OrdinalDistance(c);
                    if(same==i||same>i&&String.Compare(word,same,word,i,1,StringComparison.OrdinalIgnoreCase)==0)continue;
                }
                break;
            }
            if(i>last)return at;
            work-=i;
            if(work<0)return UseFramework;
            at++;
        }
        return -1;
    }
}
sealed class SearchBufferWriter : System.IO.TextWriter {
    static readonly Stack<SearchBufferWriter> pool=new Stack<SearchBufferWriter>();
    internal List<int> Hits=new List<int>();
    ICSharpCode.AvalonEdit.Utils.Rope<char> rope;
    char[] target;
    int next,end,used;
    internal static SearchBufferWriter Rent(ITextSource source){
        SearchBufferWriter writer;
        lock(pool)writer=pool.Count==0?new SearchBufferWriter():pool.Pop();
        if(source!=null&&source.GetType()==typeof(RopeTextSource))writer.rope=((RopeTextSource)source).GetRope();
        return writer;
    }
    internal void Release(){
        rope=null;
        if(used>0){Array.Clear(target,0,used);used=0;}
        if(Hits.Capacity>SearchBlockSize)Hits=new List<int>();else Hits.Clear();
        lock(pool)if(pool.Count<SearchParallelism)pool.Push(this);
    }
    public override System.Text.Encoding Encoding {get{return System.Text.Encoding.Unicode;}}
    public override void Write(char value){
        if(next>=end)throw new System.IO.InvalidDataException();
        target[next++]=value;
    }
    public override void Write(char[] buffer,int index,int count){
        if(count>end-next)throw new System.IO.InvalidDataException();
        Array.Copy(buffer,index,target,next,count);next+=count;
    }
    public override void Write(string value){
        if(value==null)return;
        if(value.Length>end-next)throw new System.IO.InvalidDataException();
        value.CopyTo(0,target,next,value.Length);next+=value.Length;
    }
    internal char[] Fill(ITextSource source,int offset,int count){
        if(target==null)target=new char[2*SearchBlockSize];
        used=Math.Max(used,count);
        if(rope!=null)rope.CopyTo(offset,target,0,count);
        else if(source is StringTextSource)source.Text.CopyTo(offset,target,0,count);
        else{
            next=0;end=count;
            source.WriteTextTo(this,offset,count);
            if(next!=end)throw new System.IO.EndOfStreamException();
        }
        return target;
    }
}
static List<int> ParallelTextMatches(string text,string needle,StringComparison comparison,CancellationToken token){
    return LiteralSearch(null,text,needle,comparison,token,0,text.Length);
}
static List<int> ParallelSourceMatches(ITextSource source,string needle,StringComparison comparison,CancellationToken token){
    return LiteralSearch(source,source is StringTextSource?source.Text:null,needle,comparison,token,0,source.TextLength);
}
static List<int> ScopedLiteralMatches(SearchMap map,ITextSource source,string needle,StringComparison comparison,CancellationToken token){
    token.ThrowIfCancellationRequested();
    string text=source==null?map.Text:(source is StringTextSource?source.Text:null);
    int origin=map.LiteralBase;
    List<int> runs=SearchScopeRuns(map,origin+(text!=null?text.Length:source.TextLength),token);
    if(map.SourceOffsets==null&&map.LineViewStarts==null&&runs.Count==2){
        var direct=LiteralSearch(source,text,needle,comparison,token,runs[0]-origin,runs[1]-origin);
        if(origin!=0)for(int i=0;i<direct.Count;i++){
            if((i&(SearchBlockSize-1))==0)token.ThrowIfCancellationRequested();
            direct[i]+=origin;
        }
        return direct;
    }
    var result=new List<int>();
    for(int r=0;r<runs.Count;r+=2){
        List<int> part=LiteralSearch(source,text,needle,comparison,token,runs[r]-origin,runs[r+1]-origin);
        for(int i=0;i<part.Count;i++){
            if((i&(SearchBlockSize-1))==0)token.ThrowIfCancellationRequested();
            int pos=origin+part[i];
            if(SearchScopeKeeps(map,pos,needle.Length))result.Add(pos);
        }
    }
    return result;
}
static List<int> LiteralSearch(ITextSource source,string text,string needle,StringComparison comparison,CancellationToken token,int from,int to){
    int length=to-from,width=needle.Length;
    token.ThrowIfCancellationRequested();
    if(width==0||width>length)return new List<int>();
    int limit=to-width+1,slots=length/width;
    int workers=text!=null||ImmutableSearchSnapshot(source)?SearchWorkers(length,slots):1;
    LiteralSkip skip=width<=SearchBlockSize&&(text==null||length>=SearchBlockSize)?LiteralSkip.ForLiteral(needle,comparison):null;
    ITextSource buffered=text==null&&skip!=null?source:null;
    if(workers==1){
        var result=new List<int>();
        var writer=buffered==null?null:SearchBufferWriter.Rent(buffered);
        try{ScanPlannedRange(source,text,needle,comparison,token,from,limit,result,null,skip,writer);}
        finally{if(writer!=null)writer.Release();}
        token.ThrowIfCancellationRequested();
        return result;
    }
    var bounds=new int[workers+1];
    bounds[0]=from;
    for(int i=1;i<workers;i++)bounds[i]=from+(int)((long)slots*i/workers)*width;
    bounds[workers]=limit;
    var parts=new SearchBufferWriter[workers];
    try{
        Parallel.For(0,workers,new ParallelOptions {MaxDegreeOfParallelism=workers,CancellationToken=token},delegate(int worker){
            var part=parts[worker]=SearchBufferWriter.Rent(buffered);
            ScanPlannedRange(source,text,needle,comparison,token,bounds[worker],bounds[worker+1],part.Hits,null,skip,part);
        });
        int capacity=0;
        for(int i=0;i<workers;i++)capacity+=parts[i].Hits.Count;
        var merged=new List<int>(capacity);
        merged.AddRange(parts[0].Hits);
        for(int i=1;i<workers;i++){
            token.ThrowIfCancellationRequested();
            int next=merged.Count==0?0:merged[merged.Count-1]+width;
            ScanPlannedRange(source,text,needle,comparison,token,Math.Max(next,bounds[i]),bounds[i+1],merged,parts[i].Hits,skip,parts[i]);
        }
        token.ThrowIfCancellationRequested();
        return merged;
    }finally{foreach(var part in parts)if(part!=null)part.Release();}
}
static void ScanPlannedRange(ITextSource source,string text,string needle,StringComparison comparison,CancellationToken token,int at,int until,List<int> hits,List<int> suffix,LiteralSkip skip,SearchBufferWriter writer){
    int width=needle.Length,blockSize=Math.Max(SearchBlockSize,width);
    int blockEnd=0,origin=0,saved=0;
    string segment=text;
    char[] buffer=null;
    bool native=skip==null;
    while(at<until){
        token.ThrowIfCancellationRequested();
        if(suffix!=null){
            while(saved<suffix.Count&&suffix[saved]<at)saved++;
            if(saved==0){hits.AddRange(suffix);return;}
            if(at>=suffix[saved-1]+width){
                for(int i=saved;i<suffix.Count;i++){
                    if((i&16383)==0)token.ThrowIfCancellationRequested();
                    hits.Add(suffix[i]);
                }
                return;
            }
        }
        if(at>=blockEnd){
            blockEnd=at+Math.Min(blockSize,until-at);
            native=skip==null;
            if(text==null){
                origin=at;
                int size=blockEnd-at+(width-1);
                if(native)segment=source.GetText(at,size);
                else{buffer=writer.Fill(source,at,size);segment=null;}
            }
        }
        int local=at-origin;
        int found=native?LiteralSkip.UseFramework:skip.Find(text,buffer,local,blockEnd-origin);
        if(found==LiteralSkip.UseFramework){
            native=true;
            if(segment==null)segment=new string(buffer,0,blockEnd-origin+(width-1));
            found=segment[local]==needle[0]&&String.CompareOrdinal(segment,local,needle,0,width)==0
                ?local:segment.IndexOf(needle,local,blockEnd-at+(width-1),comparison);
        }
        if(found<0){at=blockEnd;continue;}
        hits.Add(origin+found);
        at=origin+found+width;
    }
}

static readonly char[] ParagraphBreaks={'\r','\n'};
static SearchMap SimpleParagraphProjection(ITextSource snapshot,bool visible,CancellationToken token){
    token.ThrowIfCancellationRequested();
    if(snapshot.TextLength==0||!Char.IsLetter(snapshot.GetCharAt(0)))return null;
    int initial=MarkdownLivePreview.ParseLimit+1;
    if(snapshot.TextLength>=initial&&snapshot.IndexOf('\n',0,initial)<0&&snapshot.IndexOf('\r',0,initial)<0)return null;
    string raw=snapshot.Text;
    int size=raw.Length;
    bool crlf=false,changed=false;
    for(int at=0;at<raw.Length;){
        token.ThrowIfCancellationRequested();
        int end=raw.IndexOfAny(ParagraphBreaks,at,Math.Min(raw.Length-at,MarkdownLivePreview.ParseLimit+1));
        if(end<0)end=raw.Length;
        if(end-at>MarkdownLivePreview.ParseLimit)return null;
        if(end>at){
            int hidden;
            if(!Char.IsLetter(raw[at])||!SimpleVisibleWordLine(raw,at,end,out hidden))return null;
            if(hidden>0){size-=hidden;changed=true;}
        }
        if(end==raw.Length)break;
        at=end+1;
        if(raw[end]=='\r'){
            changed=true;
            if(at<raw.Length&&raw[at]=='\n'){at++;size--;crlf=true;}
        }
    }
    if(!visible)return new SearchMap {Text=raw,Snapshot=snapshot,ParagraphSource=raw};
    var starts=new int[size];
    var ends=crlf?new int[size]:null;
    string text=raw;
    using(var projected=changed?new SearchStringBuffer(size):null){
        int written=0;
        for(int i=0;i<raw.Length;i++){
            if((i&(SearchBlockSize-1))==0)token.ThrowIfCancellationRequested();
            char c=raw[i];
            if(c=='*')continue;
            starts[written]=i;
            if(c=='\r'){
                if(i+1<raw.Length&&raw[i+1]=='\n')i++;
                c='\n';
            }
            if(projected!=null)projected.Append(c);
            if(ends!=null)ends[written]=i+1;
            written++;
        }
        if(projected!=null)text=projected.Finish();
    }
    return new SearchMap {Text=text,ParagraphSource=raw,SourceOffsets=starts,SourceEnds=ends};
}
bool RefreshParallelSearch(bool retryTimeout=false){
    if(!UsesParallelSearch){if(parallelSearchCancellation!=null)CancelParallelSearch();return false;}
    if(parallelSearchCancellation!=null&&ParallelSearchKeyCurrent()){
        if(parallelSearchMap==null)return true;
        if(!parallelSearchMap.TimedOut||!retryTimeout){ApplySearchDisplay(parallelSearchMap,parallelSearchMatches,Current(parallelSearchMap,parallelSearchMatches));return true;}
    }
    var key=CurrentSearchProjectionKey();
    bool sameRefOnly=ParallelSearchReferenceGenerationChanged(key);
    int direction=sameRefOnly?pendingSearchDirection:0;
    bool recordNavHistory=direction!=0&&pendingSearchRecordNavHistory;
    bool strictAfter=sameRefOnly&&pendingSearchStrictAfter;
    TextAnchor anchor=sameRefOnly?pendingSearchAnchor:null;
    TextDocument anchorDocument=sameRefOnly?pendingSearchAnchorDocument:null;
    bool afterCaption=sameRefOnly&&pendingSearchAfterCaption;
    Action replace=sameRefOnly?pendingReplace:null;
    ITextSource snapshot=pendingRegexSnapshot!=null&&parallelSearchKey.Equals(key)?pendingRegexSnapshot:null;
    bool debounce=parallelSearchCancellation!=null&&!sameRefOnly&&parallelSearchQuery!=QueryText();
    SearchMap paragraphs=parallelSearchMap!=null&&parallelSearchMap.ParagraphSource!=null&&parallelSearchKey.Equals(key)
        ?parallelSearchMap.ForSubset(null):null;
    CancelParallelSearch();
    pendingReplace=replace;
    pendingSearchDirection=direction;
    pendingSearchRecordNavHistory=recordNavHistory;
    pendingSearchStrictAfter=strictAfter;
    pendingSearchAnchor=anchor;
    pendingSearchAnchorDocument=anchorDocument;
    pendingSearchAfterCaption=afterCaption;
    parallelSearchKey=key;parallelSearchDocument=key.Document;parallelSearchVersion=key.Version as ITextSourceVersion;parallelSearchQuery=QueryText();parallelSearchComparison=Comparison;
    parallelSearchCancellation=new CancellationTokenSource();
    matchCount.Text=T("검색 중…");matchCount.ToolTip=null;RefreshReplaceButtonState();UpdateSearchHighlight(null,-1);
    if(!key.LiveVisible&&snapshot==null)snapshot=parallelSearchDocument.CreateSnapshot();
    if(key.RegexOn&&!key.LiveVisible&&!key.ScopeActive&&ImmutableSearchSnapshot(snapshot))pendingRegexSnapshot=snapshot;
    StartLargeSearch(parallelSearchCancellation,snapshot,parallelSearchKey,parallelSearchQuery,parallelSearchComparison,debounce,paragraphs);
    return true;
}
bool CanPublishParallelSearch(CancellationTokenSource request){return !searchWindowClosed&&parallelSearchCancellation==request&&searchHost.Visibility==Visibility.Visible&&ParallelSearchKeyCurrent();}
void PublishParallelSearch(SearchMap map,List<int> matches){
    parallelSearchMap=map;parallelSearchMatches=matches;
    ApplySearchDisplay(map,matches,Current(map,matches));
    int direction=pendingSearchDirection;bool strictAfter=pendingSearchStrictAfter;TextAnchor anchor=pendingSearchAnchor;TextDocument anchorDocument=pendingSearchAnchorDocument;bool afterCaption=pendingSearchAfterCaption;int afterVis=pendingSearchAfterVis;bool recordNavHistory=pendingSearchRecordNavHistory;pendingSearchDirection=0;pendingSearchRecordNavHistory=false;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;Action replace=pendingReplace;pendingReplace=null;if(direction!=0&&!map.TimedOut)FindNextStep(direction<0,strictAfter,anchor,anchorDocument,afterCaption,afterVis,parallelSearchKey,recordNavHistory);
    if(replace!=null&&!map.TimedOut)replace();
}
void StartLargeSearch(CancellationTokenSource cancellation,ITextSource snapshot,SearchProjectionKey key,string needle,StringComparison comparison,bool debounce,SearchMap paragraphs){
    var previous=SynchronizationContext.Current;
    if(previous==null)SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{RunLargeSearch(cancellation,snapshot,key,needle,comparison,debounce,paragraphs);}
    finally{if(previous==null)SynchronizationContext.SetSynchronizationContext(null);}
}
async void RunLargeSearch(CancellationTokenSource cancellation,ITextSource snapshot,SearchProjectionKey key,string needle,StringComparison comparison,bool debounce,SearchMap paragraphs){
    CancellationToken token=cancellation.Token;
    var session=key.LiveSession;
    int documentLength=key.Document.TextLength;
    var regex=key.RegexOn?SearchRegex(needle,SearchRegexOptionsNow()):null;
    string cachedText=null;int[] cachedView=null,cachedDoc=null;
    if(key.RegexOn&&!key.LiveVisible&&RawLfCurrent(key.Document,key.Version,key.ScopeStart,key.ScopeEnd)){
        cachedText=rawLfText;cachedView=rawLfLineViewStarts;cachedDoc=rawLfLineDocStarts;
    }
    try{
        if(debounce)await Task.Delay(100,token);
        else await Task.Yield();
        if(!CanPublishParallelSearch(cancellation))return;
        SearchMap projection=paragraphs;
        bool checkRaw=projection==null&&session==null&&LivePreviewAttached&&!key.RegexOn&&!key.ScopeActive&&
            replaceRow.Visibility==Visibility.Visible&&SearchWord(needle,0,needle.Length);
        if(projection==null&&session!=null&&(!key.RegexOn||regex!=null)){
            if(!key.RegexOn&&!key.ScopeActive){
                ITextSource input=key.Document.CreateSnapshot();
                projection=await Task.Run(delegate{return SimpleParagraphProjection(input,true,token);},token);
                if(!CanPublishParallelSearch(cancellation))return;
            }
            if(projection==null)projection=FromVisibleProjection(await session.VisibleProjectionAsync(key.LiveKey,token));
        }
        List<int> matches=null;
        SearchMap result=await Task.Run(delegate{
            token.ThrowIfCancellationRequested();
            if(checkRaw)projection=SimpleParagraphProjection(snapshot,false,token);
            var map=projection??new SearchMap {Snapshot=key.RegexOn?null:snapshot};
            if(key.ScopeActive){map.ScopeStart=key.ScopeStart;map.ScopeEnd=key.ScopeEnd;map.ScopeTextLength=documentLength;}
            if(key.RegexOn){
                if(projection==null&&regex!=null){
                    map.Text=cachedText;map.LineViewStarts=cachedView;map.LineDocStarts=cachedDoc;
                    if(key.ScopeActive)BuildScopedLfView(map,snapshot,token);
                    else if(cachedText==null){
                        string lf;
                        BuildSnapshotLfView(snapshot,token,out lf,out map.LineViewStarts,out map.LineDocStarts);
                        map.Text=lf;
                    }
                }
                matches=CollectRegexMatches(map,regex,token,5000);
            }else{
                if(key.ScopeActive)matches=ScopedLiteralMatches(map,projection==null?snapshot:null,needle,comparison,token);
                else matches=projection==null?ParallelSourceMatches(snapshot,needle,comparison,token):ParallelTextMatches(map.Text,needle,comparison,token);
            }
            token.ThrowIfCancellationRequested();
            SearchHighlight.PrepareMatches(map,matches,needle.Length,documentLength);
            return map;
        },token);
        if(!CanPublishParallelSearch(cancellation))return;
        if(key.RegexOn&&!key.LiveVisible&&cachedText==null&&regex!=null){
            rawLfDocument=key.Document;rawLfVersion=key.Version;rawLfStart=key.ScopeStart;rawLfEnd=key.ScopeEnd;
            rawLfText=result.Text;rawLfLineViewStarts=result.LineViewStarts;rawLfLineDocStarts=result.LineDocStarts;
        }
        PublishParallelSearch(result,matches);
    }catch(OperationCanceledException){
        if(token.IsCancellationRequested)return;
        Action restart=delegate{
            if(parallelSearchCancellation==cancellation&&ParallelSearchReferenceGenerationChanged(CurrentSearchProjectionKey()))
                SearchProjectionInvalidated(session,EventArgs.Empty);
        };
        if(Dispatcher.CheckAccess())restart();else if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(restart);
    }
    catch(Exception){if(CanPublishParallelSearch(cancellation))matchCount.Text=T("검색 실패");}
    finally{if(parallelSearchCancellation==cancellation)pendingRegexSnapshot=null;}
}
}}
