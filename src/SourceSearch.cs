using System;using System.Collections.Generic;using System.Threading;using System.Threading.Tasks;using System.Windows;using ICSharpCode.AvalonEdit.Document;
namespace MDNote {public partial class MainWindow {
CancellationTokenSource parallelSearchCancellation;TextDocument parallelSearchDocument;ITextSourceVersion parallelSearchVersion;string parallelSearchQuery;StringComparison parallelSearchComparison;SearchProjectionKey parallelSearchKey;SearchMap parallelSearchMap;List<int> parallelSearchMatches;int pendingSearchDirection;bool pendingSearchStrictAfter;TextAnchor pendingSearchAnchor;TextDocument pendingSearchAnchorDocument;bool pendingSearchAfterCaption;int pendingSearchAfterVis=-1;bool searchWindowClosed;
bool LargeSourceSearch {get{return CodeMode&&source!=null&&source.Document!=null&&source.Document.TextLength>=32*1024;}}
bool UsesParallelSearch {get{return LargeSourceSearch;}}
bool ParallelSearchKeyCurrent(){return parallelSearchKey.Equals(CurrentSearchProjectionKey())&&parallelSearchQuery==QueryText()&&parallelSearchComparison==Comparison;}
bool ParallelSearchReferenceGenerationChanged(SearchProjectionKey current){
    if(!current.LiveVisible||!parallelSearchKey.LiveVisible||parallelSearchQuery!=QueryText()||parallelSearchComparison!=Comparison||
        current.LiveKey.ReferenceIdsGeneration==parallelSearchKey.LiveKey.ReferenceIdsGeneration)return false;
    current.LiveKey.ReferenceIdsGeneration=parallelSearchKey.LiveKey.ReferenceIdsGeneration;
    return parallelSearchKey.Equals(current);
}
bool LargeSearchCurrent(){return parallelSearchMap!=null&&!parallelSearchMap.TimedOut&&ParallelSearchKeyCurrent();}
void CancelParallelSearch(){CancelReplaceExpansion();if(parallelSearchCancellation!=null){parallelSearchCancellation.Cancel();parallelSearchCancellation.Dispose();parallelSearchCancellation=null;}parallelSearchMap=null;parallelSearchMatches=null;parallelSearchDocument=null;parallelSearchVersion=null;parallelSearchKey=new SearchProjectionKey();pendingSearchDirection=0;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;}
static List<int> ParallelTextMatches(string text,string needle,StringComparison comparison,CancellationToken token){return ParallelSourceMatches(new StringTextSource(text),needle,comparison,token);}
static List<int> ParallelSourceMatches(ITextSource source,string needle,StringComparison comparison,CancellationToken token){var result=new List<int>();int length=source.TextLength;if(needle.Length==0||needle.Length>length)return result;int workers=length>=1024*1024?Math.Max(1,Math.Min(4,Environment.ProcessorCount-1)):1;var parts=new List<int>[workers];Parallel.For(0,workers,new ParallelOptions {MaxDegreeOfParallelism=workers,CancellationToken=token},delegate(int worker){int from=(int)((long)length*worker/workers),until=(int)((long)length*(worker+1)/workers);var matches=new List<int>();for(int at=from;at<until&&at<=length-needle.Length;){token.ThrowIfCancellationRequested();int primary=Math.Min(16384,until-at);int count=(int)Math.Min((long)length-at,(long)primary+needle.Length-1);string segment=source.GetText(at,count);int local=0;while(local<=segment.Length-needle.Length){token.ThrowIfCancellationRequested();int found=segment.IndexOf(needle,local,comparison);if(found<0||found>=primary)break;matches.Add(at+found);local=found+1;}at+=primary;}parts[worker]=matches;});int next=0;foreach(var part in parts)foreach(int found in part){token.ThrowIfCancellationRequested();if(found>=next){result.Add(found);next=found+needle.Length;}}return result;}

bool RefreshParallelSearch(bool retryTimeout=false){
    if(!UsesParallelSearch){if(parallelSearchCancellation!=null)CancelParallelSearch();return false;}
    if(parallelSearchCancellation!=null&&ParallelSearchKeyCurrent()){
        if(parallelSearchMap==null)return true;
        if(!parallelSearchMap.TimedOut||!retryTimeout){ApplySearchDisplay(parallelSearchMap,parallelSearchMatches,Current(parallelSearchMap,parallelSearchMatches));return true;}
    }
    var key=CurrentSearchProjectionKey();
    bool sameRefOnly=ParallelSearchReferenceGenerationChanged(key);
    int direction=sameRefOnly?pendingSearchDirection:0;
    bool strictAfter=sameRefOnly&&pendingSearchStrictAfter;
    TextAnchor anchor=sameRefOnly?pendingSearchAnchor:null;
    TextDocument anchorDocument=sameRefOnly?pendingSearchAnchorDocument:null;
    bool afterCaption=sameRefOnly&&pendingSearchAfterCaption;
    CancelParallelSearch();
    pendingSearchDirection=direction;
    pendingSearchStrictAfter=strictAfter;
    pendingSearchAnchor=anchor;
    pendingSearchAnchorDocument=anchorDocument;
    pendingSearchAfterCaption=afterCaption;
    parallelSearchKey=key;parallelSearchDocument=key.Document;parallelSearchVersion=key.Version as ITextSourceVersion;parallelSearchQuery=QueryText();parallelSearchComparison=Comparison;
    parallelSearchCancellation=new CancellationTokenSource();
    matchCount.Text=T("검색 중…");matchCount.ToolTip=null;RefreshReplaceButtonState();UpdateSearchHighlight(null,-1);
    StartLargeSearch(parallelSearchCancellation,parallelSearchDocument.CreateSnapshot(),parallelSearchKey,parallelSearchQuery,parallelSearchComparison);
    return true;
}
bool CanPublishParallelSearch(CancellationTokenSource request){return !searchWindowClosed&&parallelSearchCancellation==request&&searchHost.Visibility==Visibility.Visible&&ParallelSearchKeyCurrent();}
void PublishParallelSearch(SearchMap map,List<int> matches){
    parallelSearchMap=map;parallelSearchMatches=matches;
    ApplySearchDisplay(map,matches,Current(map,matches));
    int direction=pendingSearchDirection;bool strictAfter=pendingSearchStrictAfter;TextAnchor anchor=pendingSearchAnchor;TextDocument anchorDocument=pendingSearchAnchorDocument;bool afterCaption=pendingSearchAfterCaption;int afterVis=pendingSearchAfterVis;pendingSearchDirection=0;pendingSearchStrictAfter=false;pendingSearchAnchor=null;pendingSearchAnchorDocument=null;pendingSearchAfterCaption=false;pendingSearchAfterVis=-1;if(direction!=0&&!map.TimedOut)FindNextStep(direction<0,strictAfter,anchor,anchorDocument,afterCaption,afterVis,parallelSearchKey);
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
    var regex=key.RegexOn?SearchRegex(needle,SearchRegexOptionsNow()):null;
    string cachedText=null;int[] cachedView=null,cachedDoc=null;
    if(key.RegexOn&&!key.LiveVisible&&Object.ReferenceEquals(rawLfDocument,key.Document)&&Object.ReferenceEquals(rawLfVersion,key.Version)){
        cachedText=rawLfText;cachedView=rawLfLineViewStarts;cachedDoc=rawLfLineDocStarts;
    }
    try{
        await Task.Delay(100,token);
        if(!CanPublishParallelSearch(cancellation))return;
        SearchMap projection=session==null||(key.RegexOn&&regex==null)?null:FromVisibleProjection(await session.VisibleProjectionAsync(key.LiveKey,token));
        List<int> matches=null;
        SearchMap result=await Task.Run(delegate{
            token.ThrowIfCancellationRequested();
            var map=projection??new SearchMap {Snapshot=snapshot};
            if(key.RegexOn){
                if(projection==null&&regex!=null){
                    string lf=cachedText;int[] view=cachedView,doc=cachedDoc;
                    if(lf==null)BuildLfView(snapshot.Text,out lf,out view,out doc);
                    map.Text=lf;map.LineViewStarts=view;map.LineDocStarts=doc;
                }
                matches=CollectRegexMatches(map,regex,token,5000);
            }else{
                matches=projection==null?ParallelSourceMatches(snapshot,needle,comparison,token):ParallelTextMatches(map.Text,needle,comparison,token);
            }
            token.ThrowIfCancellationRequested();
            SearchHighlight.PrepareMatches(map,matches,needle.Length,snapshot.TextLength);
            return map;
        },token);
        if(!CanPublishParallelSearch(cancellation))return;
        if(key.RegexOn&&!key.LiveVisible&&cachedText==null&&regex!=null){rawLfDocument=key.Document;rawLfVersion=key.Version;rawLfText=result.Text;rawLfLineViewStarts=result.LineViewStarts;rawLfLineDocStarts=result.LineDocStarts;}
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
