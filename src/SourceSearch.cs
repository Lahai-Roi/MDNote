using System;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;using System.Windows;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {public partial class MainWindow {
CancellationTokenSource parallelSearchCancellation;TextDocument parallelSearchDocument;ITextSourceVersion parallelSearchVersion;string parallelSearchQuery;StringComparison parallelSearchComparison;SearchProjectionKey parallelSearchKey;SearchMap parallelSearchMap;List<int> parallelSearchMatches;int pendingSearchDirection;bool pendingSearchStrictAfter;TextAnchor pendingSearchAnchor;TextDocument pendingSearchAnchorDocument;bool pendingSearchAfterCaption;int pendingSearchAfterVis=-1;bool searchWindowClosed;
const int ParallelSearchThreshold=32*1024;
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
void CancelParallelSearch(){CancelReplaceExpansion();if(parallelSearchCancellation!=null){parallelSearchCancellation.Cancel();parallelSearchCancellation.Dispose();parallelSearchCancellation=null;}parallelSearchMap=null;parallelSearchMatches=null;parallelSearchDocument=null;parallelSearchVersion=null;parallelSearchKey=new SearchProjectionKey();pendingSearchDirection=0;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;pendingReplace=null;}
const int SearchBlockSize=16384;
static List<int> ParallelTextMatches(string text,string needle,StringComparison comparison,CancellationToken token){
    return LiteralSearch(null,text,needle,comparison,token,0,text.Length);
}
static List<int> ParallelSourceMatches(ITextSource source,string needle,StringComparison comparison,CancellationToken token){
    return LiteralSearch(source,source is StringTextSource?source.Text:null,needle,comparison,token,0,source.TextLength);
}
static List<int> ScopedLiteralMatches(SearchMap map,ITextSource source,string needle,StringComparison comparison,CancellationToken token){
    string text=source==null?map.Text:(source is StringTextSource?source.Text:null);
    int origin=map.LiteralBase;
    List<int> runs=SearchScopeRuns(map,origin+(text!=null?text.Length:source.TextLength),token);
    var result=new List<int>();
    for(int r=0;r<runs.Count;r+=2){
        List<int> part=LiteralSearch(source,text,needle,comparison,token,runs[r]-origin,runs[r+1]-origin);
        for(int i=0;i<part.Count;i++){
            int pos=origin+part[i];
            if(SearchScopeKeeps(map,pos,needle.Length))result.Add(pos);
        }
    }
    return result;
}
static List<int> LiteralSearch(ITextSource source,string text,string needle,StringComparison comparison,CancellationToken token,int from,int to){
    int length=to-from,width=needle.Length;
    if(width==0||width>length)return new List<int>();
    token.ThrowIfCancellationRequested();
    int limit=to-width+1,slots=length/width;
    int workers=length>=1024*1024?Math.Min(slots,Math.Max(1,Math.Min(4,Environment.ProcessorCount-1))):1;
    if(workers==1){
        var result=new List<int>();
        ScanLiteralRange(source,text,needle,comparison,token,from,limit,result,null);
        return result;
    }
    var bounds=new int[workers+1];
    bounds[0]=from;
    for(int i=1;i<workers;i++)bounds[i]=from+(int)((long)slots*i/workers)*width;
    bounds[workers]=limit;
    var parts=new List<int>[workers];
    Parallel.For(0,workers,new ParallelOptions {MaxDegreeOfParallelism=workers,CancellationToken=token},delegate(int worker){
        var hits=new List<int>();
        ScanLiteralRange(source,text,needle,comparison,token,bounds[worker],bounds[worker+1],hits,null);
        parts[worker]=hits;
    });
    var merged=parts[0];
    int capacity=merged.Count;
    for(int i=1;i<workers;i++)capacity+=parts[i].Count;
    if(merged.Capacity<capacity)merged.Capacity=capacity;
    for(int i=1;i<workers;i++){
        token.ThrowIfCancellationRequested();
        int next=merged.Count==0?0:merged[merged.Count-1]+width;
        ScanLiteralRange(source,text,needle,comparison,token,Math.Max(next,bounds[i]),bounds[i+1],merged,parts[i]);
    }
    return merged;
}
static void ScanLiteralRange(ITextSource source,string text,string needle,StringComparison comparison,CancellationToken token,int at,int until,List<int> hits,List<int> suffix){
    int width=needle.Length,blockSize=Math.Max(SearchBlockSize,width);
    int blockEnd=0,origin=0,saved=0;
    string segment=text;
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
            if(text==null){
                origin=at;
                segment=source.GetText(at,blockEnd-at+(width-1));
            }
        }
        int local=at-origin;
        int found=segment[local]==needle[0]&&String.CompareOrdinal(segment,local,needle,0,width)==0
            ?local:segment.IndexOf(needle,local,blockEnd-at+(width-1),comparison);
        if(found<0){at=blockEnd;continue;}
        hits.Add(origin+found);
        at=origin+found+width;
    }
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
    StartLargeSearch(parallelSearchCancellation,key.LiveVisible?null:parallelSearchDocument.CreateSnapshot(),parallelSearchKey,parallelSearchQuery,parallelSearchComparison);
    return true;
}
bool CanPublishParallelSearch(CancellationTokenSource request){return !searchWindowClosed&&parallelSearchCancellation==request&&searchHost.Visibility==Visibility.Visible&&ParallelSearchKeyCurrent();}
void PublishParallelSearch(SearchMap map,List<int> matches){
    parallelSearchMap=map;parallelSearchMatches=matches;
    ApplySearchDisplay(map,matches,Current(map,matches));
    int direction=pendingSearchDirection;bool strictAfter=pendingSearchStrictAfter;TextAnchor anchor=pendingSearchAnchor;TextDocument anchorDocument=pendingSearchAnchorDocument;bool afterCaption=pendingSearchAfterCaption;int afterVis=pendingSearchAfterVis;bool recordNavHistory=pendingSearchRecordNavHistory;pendingSearchDirection=0;pendingSearchRecordNavHistory=false;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;Action replace=pendingReplace;pendingReplace=null;if(direction!=0&&!map.TimedOut)FindNextStep(direction<0,strictAfter,anchor,anchorDocument,afterCaption,afterVis,parallelSearchKey,recordNavHistory);
    if(replace!=null&&!map.TimedOut)replace();
}
void StartLargeSearch(CancellationTokenSource cancellation,ITextSource snapshot,SearchProjectionKey key,string needle,StringComparison comparison){
    var previous=SynchronizationContext.Current;
    if(previous==null)SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
    try{RunLargeSearch(cancellation,snapshot,key,needle,comparison);}
    finally{if(previous==null)SynchronizationContext.SetSynchronizationContext(null);}
}
async void RunLargeSearch(CancellationTokenSource cancellation,ITextSource snapshot,SearchProjectionKey key,string needle,StringComparison comparison){
    CancellationToken token=cancellation.Token;
    var session=key.LiveSession;
    int documentLength=key.Document.TextLength;
    var regex=key.RegexOn?SearchRegex(needle,SearchRegexOptionsNow()):null;
    string cachedText=null;int[] cachedView=null,cachedDoc=null;
    if(key.RegexOn&&!key.LiveVisible&&RawLfCurrent(key.Document,key.Version,key.ScopeStart,key.ScopeEnd)){
        cachedText=rawLfText;cachedView=rawLfLineViewStarts;cachedDoc=rawLfLineDocStarts;
    }
    try{
        await Task.Delay(100,token);
        if(!CanPublishParallelSearch(cancellation))return;
        SearchMap projection=session==null||(key.RegexOn&&regex==null)?null:FromVisibleProjection(await session.VisibleProjectionAsync(key.LiveKey,token));
        List<int> matches=null;
        SearchMap result=await Task.Run(delegate{
            token.ThrowIfCancellationRequested();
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
}
}}
