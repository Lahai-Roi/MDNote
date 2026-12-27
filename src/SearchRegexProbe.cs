using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Rx=System.Text.RegularExpressions;
namespace MDNote {
// --search-regex-probe <folder>: the Find/Replace regular-expression option (".*" beside "Aa") driven through
// the window's own search bar and entry points (ShowSearch/ShowReplace/FindNext/ReplaceOne/ReplaceAll/Undo),
// on both surfaces (live: markers shown, source text searched; basic: markers hidden, visible text searched).
// Documents are generated here; no user file is read. Report: <folder>\search-regex-probe.txt, plus
// search-regex-probe-PASS.txt only when every check held (search-regex-probe-FAIL.txt otherwise).
static class SearchRegexProbe {
    static readonly BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly List<string> lines=new List<string>();
    static bool all;
    static string mode="";
    static int checks;
    static bool dispatcherFailed;
    static string dispatcherNote="";

    internal static int Run(string outDir){
        string dir;
        try{dir=Path.GetFullPath(outDir);}catch(Exception){dir=outDir;}
        Directory.CreateDirectory(dir);
        string passFile=Path.Combine(dir,"search-regex-probe-PASS.txt"),failFile=Path.Combine(dir,"search-regex-probe-FAIL.txt");
        TryDelete(passFile);TryDelete(failFile);
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        all=true;checks=0;lines.Clear();dispatcherFailed=false;
        bool oldSelf=Program.IsSelfTest,oldLive=ProbeDefaults.Live,oldHide=false;
        DispatcherUnhandledExceptionEventHandler handler=null;
        var timer=Stopwatch.StartNew();
        try{
            Program.IsSelfTest=true;
            oldHide=(bool)RequireField("hideMarkers").GetValue(null);
            ProbeDefaults.Live=true;
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            handler=delegate(object sender,DispatcherUnhandledExceptionEventArgs args){dispatcherFailed=true;args.Handled=true;if(dispatcherNote.Length==0&&args.Exception!=null)dispatcherNote=args.Exception.GetType().Name+": "+args.Exception.Message;};
            Application.Current.DispatcherUnhandledException+=handler;Application.Current.Dispatcher.UnhandledException+=handler;
            try{RunPatternCases();}catch(Exception ex){Fail("pattern-cases-exception",ex.GetType().Name+": "+ex.Message.Replace("\r","").Replace("\n","\\n"));}
            RunMode(true);
            RunMode(false);
        }catch(Exception ex){all=false;lines.Add("FATAL "+ex.GetType().Name+": "+ex.Message.Replace("\r","").Replace("\n","\\n")+" @ "+Flat(ex.StackTrace));}
        finally{
            try{if(handler!=null&&Application.Current!=null){Application.Current.DispatcherUnhandledException-=handler;Application.Current.Dispatcher.UnhandledException-=handler;}}catch(Exception){}
            try{RequireField("hideMarkers").SetValue(null,oldHide);}catch(Exception){}
            ProbeDefaults.Live=oldLive;Program.IsSelfTest=oldSelf;timer.Stop();
        }
        if(dispatcherFailed){all=false;lines.Add("FAIL dispatcher-exception "+dispatcherNote);}
        var text=new StringBuilder();
        text.Append("search-regex-probe: ").Append(all?"PASS":"FAIL").Append(", checks ").Append(checks).Append(", ").Append(timer.ElapsedMilliseconds).Append(" ms\n");
        foreach(string line in lines)text.Append(line).Append('\n');
        try{
            File.WriteAllText(Path.Combine(dir,"search-regex-probe.txt"),text.ToString(),new UTF8Encoding(false));
            if(all)File.WriteAllText(passFile,"PASS\n",new UTF8Encoding(false));else File.WriteAllText(failFile,text.ToString(),new UTF8Encoding(false));
        }catch(IOException){return 1;}
        return all?0:1;
    }

    // ---------------------------------------------------------------- one surface
    static void RunMode(bool live){
        mode=live?"live":"basic";
        MainWindow window=null;
        try{
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Width=900,Height=700};
            window.Show();window.Left=-20000;window.Top=-20000;window.UpdateLayout();Pump();
            window.SetText("seed");window.SetMode(true);Pump();
            Invoke(window,"SetLiveMode",live);Pump();window.UpdateLayout();
            Invoke(window,"FlushDocumentChanges");
            Check("surface-"+mode,(bool)RequireField("hideMarkers").GetValue(null)==!live&&(bool)RequireField("editing").GetValue(window),"hideMarkers="+RequireField("hideMarkers").GetValue(null)+" editing="+RequireField("editing").GetValue(window));
            RunCases(window);
            PreviewCases(window);
            PreviewWindowCases(window);
            Invoke(window,"CloseSearch");Pump();
        }catch(Exception ex){Fail("exception-"+mode,ex.GetType().Name+": "+ex.Message.Replace("\r","").Replace("\n","\\n")+" @ "+Flat(ex.StackTrace));}
        finally{CloseWindow(window);}
    }
    static void RunVisibleReplaceEdgeCases(MainWindow window){
        bool basic=mode=="basic";
        string[] markers={"**","*","~~"};
        for(int i=0;i<markers.Length;i++){
            string m=markers[i];
            string seed="P "+m+"edge mid edge"+m+" Q";
            Open(window,seed,true);
            Query(window,"edge(?="+(basic?" Q":Rx.Regex.Escape(m)+" Q")+")",true,true);
            Replacement(window," new ");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string one=basic?"P "+m+"edge mid  new"+m+"  Q":"P "+m+"edge mid  new "+m+" Q";
            Check("r5-16-edge-one-"+i,DocText(window)==one,"got=["+DocText(window)+"]");

            Open(window,seed,true);
            Query(window,"edge",false,true);Replacement(window," new ");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string allEdges=basic?"P  "+m+"new  mid  new"+m+"  Q":"P "+m+" new  mid  new "+m+" Q";
            Check("r5-16-edge-all-"+i,DocText(window)==allEdges,"got=["+DocText(window)+"]");
            Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r5-16-edge-undo-"+i,DocText(window)==seed,"got=["+DocText(window)+"]");
        }
        Open(window,"**hello world**",true);
        Query(window,"world",false,true);Replacement(window,"");
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r5-16-delete-edge",DocText(window)==(basic?"**hello** ":"**hello **"),"got=["+DocText(window)+"]");

        if(basic){
            Open(window,"**a b**",true);
            Query(window," |b",true,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r5-16-moved-pending-match",DocText(window)=="**a**","got=["+DocText(window)+"]");

            Open(window,"**xx**",true);
            Query(window,"x",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r2-emptied-bold-all",DocText(window)=="","got=["+DocText(window)+"]");

            Open(window,"**xx**",true);
            Query(window,"x",false,true);Replacement(window," ");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r2-blank-bold-all",DocText(window)=="  ","got=["+DocText(window)+"]");

            Open(window,"**a b**",true);
            Query(window,"a|b",true,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r2-emptied-bold-keep-space",DocText(window)==" ","got=["+DocText(window)+"]");

            Open(window,"==**xx**==",true);
            Query(window,"x",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r2-emptied-nested-all",DocText(window)=="","got=["+DocText(window)+"]");

            Open(window,"**foo** bar",true);
            Query(window,"oo ba",false,true);Replacement(window,"Z ");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r5-16-cross-closer",DocText(window)=="**fZ** r","got=["+DocText(window)+"]");

            Open(window,"P **only** Q",true);
            Query(window,"only",false,true);Replacement(window," ");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r5-16-blanks-only",DocText(window)=="P   Q","got=["+DocText(window)+"]");

            Open(window,"**foo  foo**",true);
            Query(window,"foo ?",true,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("c2-batch-keeps-earlier-match-delete",DocText(window)==" ","got=["+DocText(window)+"]");

            Open(window,"**foo  foo**",true);
            Query(window,"foo ?",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("c2-batch-keeps-earlier-match-replace",DocText(window)=="**X X**","got=["+DocText(window)+"]");

            Open(window,"**z a a a** *a y*",true);
            Query(window,"a a",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-four-repair-batch-keeps-earlier-match",DocText(window)=="**z**   *y*","got=["+DocText(window)+"]");

            Open(window,"**ha ha** world",true);
            Query(window,"ha ",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-ha-ha-world-delete-keeps-valid-markdown",DocText(window)=="world","got=["+DocText(window)+"]");

            Open(window,"**ha ha** world",true);
            Query(window,"ha ",false,true);Replacement(window," ");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-ha-ha-world-space-keeps-valid-markdown",DocText(window)=="  world","got=["+DocText(window)+"]");

            Open(window,"a *a b*",true);
            Query(window,"a",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-opener-shift-batch-keeps-earlier-match",DocText(window)=="  *b*","got=["+DocText(window)+"]");

            const string boundarySeed="**a b**";
            Open(window,boundarySeed,true);
            Query(window,"\\b",true,true);Replacement(window," ");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string boundary=DocText(window);
            int boundaryMarkers=0;
            for(int at=boundary.IndexOf("**",StringComparison.Ordinal);at>=0;at=boundary.IndexOf("**",at+2,StringComparison.Ordinal))boundaryMarkers++;
            Check("c2-zero-width-after-closer-shift",boundary!=boundarySeed&&(boundaryMarkers&1)==0,"got=["+boundary+"]");
            Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
            Check("c2-zero-width-after-closer-shift-undo",DocText(window)==boundarySeed,"got=["+DocText(window)+"]");

            CheckPartialReplace(window,"link","See [MDNote docs](https://example.org)","See MDNote","Read","Read[ docs](https://example.org)");
            CheckPartialReplace(window,"bold","See **MDNote docs**","See MDNote","Read","Read **docs**");
            CheckPartialReplace(window,"code-pad","See ` aX `","See a","Read","Read` X `");
            CheckPartialReplace(window,"code-tick","See ``a`X``","See a","Read","Read`` `X ``");
            CheckPartialReplace(window,"code-spaces","See `a X `","See a","Read","Read`  X  `");
            CheckPartialReplace(window,"underscore","See _ab_","See a","Read","Read*b*");
            CheckPartialReplace(window,"shortcut","See [abc]\n\n[abc]: /target","See a","Read","Read[bc][abc]\n\n[abc]: /target");
            CheckPartialReplace(window,"collapsed","See [abc][]\n\n[abc]: /target","See a","Read","Read[bc][abc]\n\n[abc]: /target");
            CheckPartialReplace(window,"atomic","See <https://example.org>","See https","Read","See <https://example.org>");
            const string angle="See <https://example.org> now";
            CheckPartialReplace(window,"angle-body",angle,"example.org","example.com","See <https://example.com> now");
            CheckPartialReplace(window,"angle-close",angle,"example.org now","later",angle);
            CheckPartialReplace(window,"angle-whole",angle,"See https://example.org now","Read","Read");
            CheckPartialReplace(window,"footnote","See [^note] now","not","ref","See [^note] now");
            CheckPartialReplace(window,"invalid-label","[abc](target)","b","]","[abc](target)");
            CheckPartialReplace(window,"open-cell","H|I\n---|---\nA|B","B","","H|I\n---|---\nA||");
        }
    }

    static void CheckPartialReplace(MainWindow window,string name,string seed,string query,string replacement,string expected){
        Open(window,seed,true);
        Query(window,query,false,true);Replacement(window,replacement);
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("visible-partial-"+name,DocText(window)==expected,"got=["+DocText(window)+"]");
    }

    static void CheckCellSearch(MainWindow window,string name,string row,string query,string replacement,string expected,bool allMatches,bool detached,bool regex=false,int skipped=0,int expectedCaret=-1){
        const string header="SKU|Qty\n---|---\n";
        Open(window,header+row,true);
        var toggle=Field<CheckBox>(window,"preview");
        try{
            if(detached){
                RequireField("loading").SetValue(window,true);toggle.IsChecked=true;RequireField("loading").SetValue(window,false);
                Invoke(window,"SwitchSurface");Pump();
            }
            Query(window,query,regex,true);Replacement(window,replacement);
            bool attached=(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
            if(expectedCaret>=0)Source(window).Select(header.Length+row.Length,0);
            Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");
            string notice=Field<string>(window,"statusNotice");
            Pump();Invoke(window,"FlushDocumentChanges");
            bool refused=skipped==0||notice==(allMatches?"0"+Invoke(window,"T","개를 바꿨습니다.")+" "+skipped+Invoke(window,"T","개는 구조에 걸려 건너뛰었습니다."):
                (string)Invoke(window,"T","이 항목은 구조에 걸려 바꿀 수 없습니다"));
            int caret=Source(window).CaretOffset-header.Length;
            Check("cell-search-"+name+(detached?"-detached":""),attached!=detached&&DocText(window)==header+expected&&refused&&(expectedCaret<0||caret==expectedCaret),
                "got=["+DocText(window)+"] notice="+notice+" caret="+caret);
        }finally{
            if(detached){
                RequireField("loading").SetValue(window,true);toggle.IsChecked=false;RequireField("loading").SetValue(window,false);
                Invoke(window,"SwitchSurface");Pump();
            }
        }
    }

    static void RunCases(MainWindow window){
        // 1 simple regex find; the count and the selection are the regex match.
        Open(window,"Alpha beta\nbeta Gamma\nalpha alpha\nLine four",false);
        Query(window,"b.ta",true,true);
        Check("simple-count",Count(window)==2,"count="+Count(window)+" text="+CountText(window));
        Find(window);
        Check("simple-find",Selected(window)=="beta"&&Source(window).SelectionStart==6,"selected=["+Selected(window)+"] at "+Source(window).SelectionStart+" "+CountText(window));
        Find(window);
        Check("simple-find-second",Selected(window)=="beta"&&Source(window).SelectionStart==11&&CountText(window)=="2 / 2","selected=["+Selected(window)+"] at "+Source(window).SelectionStart+" "+CountText(window));
        // 2 IgnoreCase follows the case option.
        Query(window,"alpha",true,false);
        Check("ignorecase-on",Count(window)==3,"case off: count="+Count(window));
        Query(window,"alpha",true,true);
        Check("ignorecase-off",Count(window)==2,"case on: count="+Count(window));
        // 3 ^ and $ are per line.
        Query(window,"^\\w+",true,true);
        int starts=Count(window);
        Query(window,"\\w+$",true,true);
        int ends=Count(window);
        Source(window).Select(0,0);
        Find(window);
        Check("line-anchors",starts==4&&ends==4&&Selected(window)=="beta","^\\w+ count="+starts+", \\w+$ count="+ends+", first \\w+$ selected=["+Selected(window)+"]");
        // 4 a match spans two lines.
        Query(window,"beta\\nbeta",true,true);
        Find(window);
        Check("multi-line-match",Count(window)==1&&Selected(window)=="beta\nbeta","count="+Count(window)+" selected=["+Selected(window).Replace("\n","\\n")+"]");
        // 5 zero-length: find next steps through the lines and wraps; \b never loops.
        Open(window,"a\nb\nc",false);
        Source(window).Select(0,0);
        Query(window,"^",true,true);
        Check("zero-length-count",Count(window)==3,"count="+Count(window)+" "+CountText(window));
        var carets=new List<int>();
        for(int i=0;i<4;i++){Find(window);carets.Add(Source(window).CaretOffset);}
        Check("zero-length-advances",carets[0]==2&&carets[1]==4&&carets[2]==0&&carets[3]==2,"carets="+String.Join(",",carets.ConvertAll<string>(delegate(int value){return value.ToString();}).ToArray()));
        Check("zero-length-no-selection",Source(window).SelectionLength==0,"selection length="+Source(window).SelectionLength);
        Open(window,"ab cd",false);
        Query(window,"\\b",true,true);
        int word=Count(window);
        for(int i=0;i<7;i++)Find(window);
        Check("word-boundary-find",word==4,"count="+word+" "+CountText(window));
        // 6 replace all with $1/$2 swap, one undo step.
        string swapDocument="hello world\nfoo bar";
        Open(window,swapDocument,true);
        Query(window,"(\\w+) (\\w+)",true,true);Replacement(window,"$2 $1");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-swap",DocText(window)=="world hello\nbar foo","doc=["+DocText(window).Replace("\n","\\n")+"]");
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-all-one-undo",DocText(window)==swapDocument,"after one undo doc=["+DocText(window).Replace("\n","\\n")+"]");
        // 7 ${name}, $$, $0.
        Open(window,"ab-x cd-x",true);
        Query(window,"(?<w>\\w+)-x",true,true);Replacement(window,"${w}!");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-named-group",DocText(window)=="ab! cd!","doc=["+DocText(window)+"]");
        Open(window,"a b a",true);
        Query(window,"a",true,true);Replacement(window,"$$");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-dollar-literal",DocText(window)=="$ b $","doc=["+DocText(window)+"]");
        Open(window,"a b a",true);
        Query(window,"b",true,true);Replacement(window,"[$0]");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-whole-match",DocText(window)=="a [b] a","doc=["+DocText(window)+"]");
        // 8 replace one reads the substitution against the match it replaces.
        Open(window,"hello world",true);
        Query(window,"(\\w+) (\\w+)",true,true);Replacement(window,"$2 $1");
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-one-swap",DocText(window)=="world hello","doc=["+DocText(window)+"]");
        // 9 a replacement that lands in a table cell escapes its pipe, as plain text does.
        string table="| name | value |\n| --- | --- |\n| ab | cd |\n";
        Open(window,table,true);
        Query(window,"(a)(b)",true,true);Replacement(window,"$1|$2");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string after=DocText(window);
        Check("replace-table-cell-escapes-pipe",after.IndexOf("a\\|b",StringComparison.Ordinal)>=0&&after.IndexOf("| a\\|b | cd |",StringComparison.Ordinal)>=0,"doc=["+after.Replace("\n","\\n")+"]");
        foreach(bool allMatches in new bool[]{false,true}){
            foreach(string lineBreak in new string[]{"\n","\r\n","\r"}){
                const string cellTable="| A | B | C |\n| --- | --- | --- |\n| 1 | 2 | 3 |";
                Open(window,cellTable,true);
                Query(window,"2",true,true);Replacement(window,"a"+lineBreak+"b");
                Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                Check("r31-cell-newline-"+(allMatches?"all":"one")+"-"+lineBreak.Length+"-"+(int)lineBreak[0],
                    DocText(window)==cellTable.Replace("2","a<br>b"),"got=["+DocText(window)+"]");
            }
        }
        if(mode=="basic"){
            const string r25Visible="| h | i |\n| --- | --- |\n| a a | b |";
            foreach(bool allMatches in new bool[]{false,true}){
                Open(window,r25Visible,true);
                Query(window,"a",false,true);Replacement(window,"x|y");
                Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                string expected=allMatches?"| h | i |\n| --- | --- |\n| x\\|y x\\|y | b |":"| h | i |\n| --- | --- |\n| x\\|y a | b |";
                Check("r25-05-visible-cell-"+(allMatches?"all":"one"),DocText(window)==expected,"got=["+DocText(window)+"]");
            }
            Open(window,"| h | i |\n| --- | --- |\n| a\\|b | c |\n",true);
            Query(window,@"(?=\|)",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s5-03-zero-width-before-escaped-pipe",DocText(window).Contains(@"aX\|b"),DocText(window));
            Open(window,"\\-dash\n\\#hash",true);
            Query(window,"^",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s5-03-zero-width-line-start-before-escape",DocText(window)=="X\\-dash\nX\\#hash",DocText(window));
            Open(window,@"a\-b a\#b",true);
            Query(window,@"\b(?=[-#])",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s5-03-zero-width-word-boundary-before-escape",DocText(window)==@"aX\-b aX\#b",DocText(window));
        }
        // 10 an invalid pattern: nothing found, nothing selected, nothing thrown, and a valid one clears it.
        Open(window,"Alpha beta\nbeta Gamma",true);
        Source(window).Select(3,0);
        Query(window,"(",true,true);
        string invalidFlow="";
        try{Find(window);Invoke(window,"ReplaceAll");Invoke(window,"ReplaceOne");}catch(Exception ex){invalidFlow=ex.GetType().Name+": "+ex.Message;}
        Check("invalid-no-exception",invalidFlow.Length==0,invalidFlow);
        Check("invalid-no-result",Count(window)==0&&CountText(window)=="0 / 0"&&Source(window).SelectionLength==0&&DocText(window)=="Alpha beta\nbeta Gamma","count text="+CountText(window)+" selection="+Source(window).SelectionLength+" doc=["+DocText(window).Replace("\n","\\n")+"]");
        object tip=QueryBox(window).ToolTip;
        Check("invalid-tooltip",tip!=null&&tip.ToString().Length>0,"tooltip="+(tip==null?"<none>":tip.ToString()));
        Query(window,"b.ta",true,true);
        Check("valid-clears-invalid",Count(window)==2&&QueryBox(window).ToolTip==null,"count="+Count(window)+" tooltip="+(QueryBox(window).ToolTip==null?"<none>":QueryBox(window).ToolTip.ToString()));
        // 11 a catastrophic pattern comes back inside the 2 s timeout and finds nothing.
        const string slow="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!";
        Open(window,slow,true);
        var watch=Stopwatch.StartNew();
        Query(window,"(a+)+$",true,true);
        var timedOutMap=Field<MainWindow.SearchMap>(window,"searchCacheMap");
        Replacement(window,"X");Invoke(window,"ReplaceOne");Invoke(window,"ReplaceAll");
        bool refused=DocText(window)==slow&&!Field<Button>(window,"replaceOneButton").IsEnabled&&!Field<Button>(window,"replaceAllButton").IsEnabled;
        Find(window);
        watch.Stop();
        var retriedMap=Field<MainWindow.SearchMap>(window,"searchCacheMap");
        bool timedOut=timedOutMap!=null&&timedOutMap.TimedOut&&retriedMap!=null&&retriedMap.TimedOut;
        Check("r4-11-catastrophic-returns",watch.ElapsedMilliseconds<9000&&Count(window)<0&&CountText(window)!="0 / 0"&&Source(window).SelectionLength==0&&timedOut&&refused&&!Object.ReferenceEquals(timedOutMap,retriedMap),"elapsed="+watch.ElapsedMilliseconds+" ms, display="+CountText(window)+", timedOut="+timedOut+", refused="+refused);
        Query(window,"!",true,true);
        Check("r4-11-new-query-clears-timeout",Count(window)==1&&Field<Button>(window,"replaceOneButton").IsEnabled,"display="+CountText(window));
        // 12 the option off: "." is only a dot; on, it is any character.
        Open(window,"abc a.c",false);
        Query(window,"a.c",false,true);
        int plain=Count(window);
        Find(window);
        bool plainAt=Source(window).SelectionStart==4&&Selected(window)=="a.c";
        Query(window,"a.c",true,true);
        int regex=Count(window);
        Query(window,"a.c",false,true);
        Check("option-off-literal",plain==1&&plainAt&&regex==2&&Count(window)==1,"off="+plain+" at "+Source(window).SelectionStart+" on="+regex+" off again="+Count(window));
        // 13 a CRLF document: $ stops before the CR and . never takes it.
        Open(window,"ab\r\ncd\r\n",false);
        bool hasCr=DocText(window).IndexOf('\r')>=0;
        Query(window,"b$",true,true);
        int dollar=Count(window);
        Query(window,"a.*$",true,true);
        Find(window);
        Check("crlf-anchors",!hasCr||(dollar==1&&Selected(window)=="ab"),"hasCr="+hasCr+" b$ count="+dollar+" a.*$ selected=["+Selected(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
        /* 13b the same text through the bar: one zero-width $ per line end (not a second one between the
           CR and the LF), and a replace must never split a CRLF pair. The basic surface searches the
           visible text, whose line breaks are all \n, so the CRLF half can only be judged on live. */
        bool crlf=mode=="live"&&hasCr;
        Query(window,"$",true,true);
        int lineEnds=Count(window);
        Check("crlf-dollar-count",!crlf||lineEnds==3,"count="+lineEnds+" "+CountText(window));
        Open(window,"ab\r\ncd",true);
        hasCr=DocText(window).IndexOf('\r')>=0;
        Query(window,"$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("crlf-dollar-replace",!crlf||!hasCr||DocText(window)=="abX\r\ncdX","doc=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
        Open(window,"ab\r\ncd",true);
        hasCr=DocText(window).IndexOf('\r')>=0;
        Query(window,".",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("crlf-dot-replace",!hasCr||DocText(window)=="XX\r\nXX","doc=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
        // 13c the replacement string is never adapted: a literal dot and $$ stay what the user typed.
        Open(window,"ab\r\ncd",true);
        hasCr=DocText(window).IndexOf('\r')>=0;
        Query(window,"b",true,true);Replacement(window,"$$.");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("replace-text-not-adapted",!hasCr||DocText(window)=="a$.\r\ncd","doc=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
        Query(window,"",false,true);
        /* 13d (Sol 12) zero-width matches are inserted at safe points on both surfaces: on the basic one the
           match sits at the first visible character of the line (after "**"), at the line end on the live one
           it is the source line start. Every insertion used to be skipped (counted, none written) in basic. */
        Open(window,"a\nb\nc",true);
        Query(window,"^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("zero-width-line-start-replace-all",DocText(window)=="Xa\nXb\nXc","doc=["+DocText(window).Replace("\n","\\n")+"]");
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("zero-width-replace-all-one-undo",DocText(window)=="a\nb\nc","after one undo doc=["+DocText(window).Replace("\n","\\n")+"]");
        Open(window,"a\nb\nc",true);
        Query(window,"$",true,true);Replacement(window,"!");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("zero-width-line-end-replace-all",DocText(window)=="a!\nb!\nc!","doc=["+DocText(window).Replace("\n","\\n")+"]");
        Open(window,"**bold** x\nplain",true);
        Query(window,"^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string markedStart=mode=="basic"?"**Xbold** x\nXplain":"X**bold** x\nXplain";
        Check("zero-width-line-start-marked-line",DocText(window)==markedStart,"doc=["+DocText(window).Replace("\n","\\n")+"] expected=["+markedStart.Replace("\n","\\n")+"]");
        Open(window,"**bold** x\nplain",true);
        Query(window,"$",true,true);Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("zero-width-line-end-marked-line",DocText(window)=="**bold** xY\nplainY","doc=["+DocText(window).Replace("\n","\\n")+"]");
        Open(window,"ab",true);
        Query(window,"^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("zero-width-replace-one",DocText(window)=="Xab","doc=["+DocText(window).Replace("\n","\\n")+"]");
        Open(window,"TODO one\nTODO two",true);
        Query(window,"(?=TODO)",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("R43-05 zero-width lookahead replace-one advances to next match",DocText(window)=="XTODO one\nXTODO two","doc=["+DocText(window).Replace("\n","\\n")+"]");
        /* Protected structure stays out of reach on the basic surface (it draws no delimiter row or setext
           underline, and the pipes of a row are its cell edges): the folded rows and the places outside a row's
           pipes are skipped, the rest is written. The live surface searches the raw source, which has no such
           rule, so only the basic one is judged here. */
        if(mode=="basic"){
            Open(window,"| h | i |\n| --- | --- |\n| a | b |",true);
            Query(window,"^",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string[] caretRows=DocText(window).Split('\n');
            Check("zero-width-table-line-start",caretRows.Length==3&&caretRows[1]=="| --- | --- |"&&caretRows[0].StartsWith("|",StringComparison.Ordinal)&&caretRows[0].EndsWith("|",StringComparison.Ordinal)&&caretRows[2].StartsWith("|",StringComparison.Ordinal)&&caretRows[2].EndsWith("|",StringComparison.Ordinal),"doc=["+DocText(window).Replace("\n","\\n")+"]");
            Open(window,"| h | i |\n| --- | --- |\n| a | b |",true);
            Query(window,"$",true,true);Replacement(window,"Y");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string[] endRows=DocText(window).Split('\n');
            Check("zero-width-table-line-end",endRows.Length==3&&endRows[1]=="| --- | --- |"&&endRows[0].EndsWith("|",StringComparison.Ordinal)&&endRows[2].EndsWith("|",StringComparison.Ordinal),"doc=["+DocText(window).Replace("\n","\\n")+"]");
            Open(window,"Title\n=====\nbody",true);
            Query(window,"^",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("zero-width-setext-underline-untouched",DocText(window)=="XTitle\n=====\nXbody","doc=["+DocText(window).Replace("\n","\\n")+"]");
            Open(window,"Title\n=====\nbody",true);
            Query(window,"$",true,true);Replacement(window,"Y");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("zero-width-setext-underline-untouched-end",DocText(window)=="TitleY\n=====\nbodyY","doc=["+DocText(window).Replace("\n","\\n")+"]");
        }
        Query(window,"",false,true);
        /* 13d2 (Sol 14) the first key after a pause no longer rebuilds the match set inside the keystroke: the
           document change marks the state stale and owed at Changing, the count follows after the pause. The
           insert goes straight into the document, as a typed character does; nothing pumps in between. */
        Open(window,"a b a",true);
        Query(window,"a",false,true);
        string countBefore=CountText(window);
        ICSharpCode.AvalonEdit.Document.TextDocument typedInto=Source(window).Document;
        typedInto.Insert(typedInto.TextLength," a");
        string countInKey=CountText(window);
        Pump(900);
        string countAfter=CountText(window);
        Check("typing-defers-match-rebuild",countBefore.EndsWith("/ 2",StringComparison.Ordinal)&&countInKey==countBefore&&countAfter.EndsWith("/ 3",StringComparison.Ordinal),"before=["+countBefore+"] in key=["+countInKey+"] after pause=["+countAfter+"]");
        Query(window,"",false,true);
        /* 13e (Sol 7) Replace All sizes its result in long before it allocates: the projection is checked as pure
           numbers (nothing of that size exists here), then once through the button on a 100K-char text whose
           replacement would make 75M chars. The text stays as it was and nothing escapes the handler. */
        MethodInfo projection=typeof(MainWindow).GetMethod("ReplaceProjectionTooLarge",Members);
        bool overflowing=false,modest=true,shrinking=true,sameSize=true;
        if(projection!=null){
            overflowing=(bool)projection.Invoke(null,new object[]{1500000L,1500000L,2250000000L});
            modest=(bool)projection.Invoke(null,new object[]{1000L,100L,200L});
            shrinking=(bool)projection.Invoke(null,new object[]{200000000L,100000000L,0L});
            sameSize=(bool)projection.Invoke(null,new object[]{200000000L,100L,100L});
        }
        Check("replace-all-size-guard-math",projection!=null&&overflowing&&!modest&&!shrinking&&!sameSize,"found="+(projection!=null)+" overflowing="+overflowing+" modest="+modest+" shrinking="+shrinking+" sameSize="+sameSize);
        var guardText=new StringBuilder();
        for(int i=0;i<50000;i++)guardText.Append("a\n");
        string guardDocument=guardText.ToString();
        Open(window,guardDocument,true);
        Query(window,"a",false,true);WaitForCount(window);
        Replacement(window,new String('x',1500));
        string guardFlow="";
        try{Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");}catch(Exception ex){guardFlow=ex.GetType().Name+": "+(ex.InnerException==null?ex.Message:ex.InnerException.GetType().Name+": "+ex.InnerException.Message);}
        Check("replace-all-size-guard-refuses",guardFlow.Length==0&&DocText(window)==guardDocument,"flow=["+guardFlow+"] len="+DocText(window).Length+" expected="+guardDocument.Length);
        Query(window,"",false,true);
        // 14 a document past 32K: found off the UI thread, navigation and Replace All still work, one undo.
        var big=new StringBuilder();
        for(int i=0;i<4000;i++)big.Append("line ").Append(i).Append(" foo\n");
        string bigText=big.ToString();
        Open(window,bigText,true);
        Query(window,"fo+$",true,true);
        bool settled=WaitForCount(window);
        Check("large-count",settled&&Count(window)==4000,"settled="+settled+" "+CountText(window));
        Find(window);settled=WaitForCount(window);
        Check("large-find",Selected(window)=="foo"&&Source(window).SelectionStart==bigText.IndexOf("foo",StringComparison.Ordinal),"selected=["+Selected(window)+"] at "+Source(window).SelectionStart+" "+CountText(window));
        Replacement(window,"bar-$0");
        Invoke(window,"ReplaceAll");
        bool expanding=Field<object>(window,"replaceExpansion")!=null&&DocText(window)==bigText&&!Field<Button>(window,"replaceAllButton").IsEnabled;
        bool expansionFinished=WaitForExpansion(window);
        Invoke(window,"FlushDocumentChanges");
        string replaced=DocText(window);
        Check("r4-10-large-replace-all-async",expanding&&expansionFinished,"pending="+expanding+" finished="+expansionFinished);
        Check("large-replace-all",replaced.StartsWith("line 0 bar-foo\nline 1 bar-foo\n",StringComparison.Ordinal)&&replaced.Length==bigText.Length+4000*4,"len="+replaced.Length+" expected="+(bigText.Length+4000*4)+" start=["+Short(replaced).Replace("\n","\\n")+"]");
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("large-replace-all-one-undo",DocText(window)==bigText,"after one undo len="+DocText(window).Length+" expected="+bigText.Length);
        Query(window,"",false,true);
        RunG2aCases(window);
        LongMatchHighlight(window);
        IndexedNewlineHighlight(window);
        WideLineHighlight(window);
        RoundThreeSearch(window);
        RoundFourSearch(window);
        ScopeSearch(window);
    }

    static void RoundFourSearch(MainWindow window){
        const string table="| A | B |\n| --- | --- |\n| one | two |";
        if(mode=="live"){
            Open(window,table,true);
            // Test only the protected match so ReplaceOne cannot pick a different match near the caret.
            Query(window,"^(?=\\| A)",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceOne");
            bool oneRefused=DocText(window)==table;
            Query(window,"^(?=\\| A)|(?<=B)(?= )",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s4-04-zero-width-table-boundary",oneRefused&&DocText(window)==table.Replace("B |","BX |"),"one refused="+oneRefused+", doc="+DocText(window));
            Open(window,table,true);
            var preview=Field<CheckBox>(window,"preview");
            try{
                preview.IsChecked=true;Pump();
                Query(window,"^(?=\\| A)",true,true);Replacement(window,"X");
                Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
                Check("s4-04-source-view-unrestricted",DocText(window)=="X"+table,"doc="+DocText(window));
            }finally{preview.IsChecked=false;Pump();}
        }
        var body=new StringBuilder();
        for(int i=0;i<2500;i++)body.Append("row **alpha** beta\n");
        string original=body.ToString();
        Open(window,original,true);
        if(mode=="basic"){
            QueryBox(window).Text="row alpha";
            bool literalPending=Count(window)<0;
            Find(window);
            bool literal=WaitForCount(window)&&Count(window)==2500&&Source(window).SelectionStart==0;
            var literalMap=Field<MainWindow.SearchMap>(window,"parallelSearchMap");
            window.SetMode(false);Pump();
            Query(window,"row\\s+alpha",true,true);
            bool reading=WaitForCount(window)&&Count(window)==2500;
            var readingMap=Field<MainWindow.SearchMap>(window,"parallelSearchMap");
            Check("s4-02-large-basic-and-reading-projection",literalPending&&literal&&reading&&literalMap!=null&&literalMap.SourceOffsets!=null&&readingMap!=null&&readingMap.SourceOffsets!=null,"literal pending="+literalPending+", count="+CountText(window));
            window.SetMode(true);Pump();
        }
        Query(window,"(alpha)",true,true);
        bool ready=WaitForCount(window)&&Count(window)==2500;
        int last=original.LastIndexOf("alpha",StringComparison.Ordinal);
        Source(window).Select(last,5);
        Replacement(window,"[$1]");Invoke(window,"ReplaceOne");
        bool pending=Field<object>(window,"replaceExpansion")!=null&&DocText(window)==original;
        bool done=WaitForExpansion(window);
        Check("s4-05-large-replace-one-late-match",ready&&pending&&done&&DocText(window)==original.Insert(last+5,"]").Insert(last,"["),"ready="+ready+", pending="+pending+", done="+done);
        Open(window,original,true);Query(window,"(alpha)",true,true);WaitForCount(window);
        Replacement(window,"[$1]");Invoke(window,"ReplaceAll");
        bool stalePending=Field<object>(window,"replaceExpansion")!=null;
        Source(window).Document.Insert(0,"edit ");Pump(400);WaitForCount(window);
        Check("s4-05-discards-stale-replacement",stalePending&&DocText(window)=="edit "+original,"pending="+stalePending);
    }

    static void RoundThreeSearch(MainWindow window){
        foreach(string newline in new string[]{"\n","\r\n","\r"}){
            Open(window,"abc"+newline+"abc",true);
            Query(window,"(a)bc",true,true);Replacement(window,"$10/$1");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            bool one=DocText(window)=="$10/a"+newline+"abc";
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r3-14-numbered-group-parity",one&&DocText(window)=="$10/a"+newline+"$10/a","one="+one+" doc="+DocText(window));
            Open(window,"abc"+newline+"end",true);
            Query(window,"(?<10>a)bc",true,true);Replacement(window,"$10");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r3-14-existing-sparse-group",DocText(window)=="a"+newline+"end","doc="+DocText(window));
        }

        var body=new StringBuilder();
        for(int i=0;i<5200;i++)body.Append("row alpha beta\n");
        string original=body.ToString();
        Open(window,original,true);
        RegexBox(window).IsChecked=true;
        Replacement(window,"Z");
        Button oneButton=Field<Button>(window,"replaceOneButton"),allButton=Field<Button>(window,"replaceAllButton");
        QueryBox(window).Text="alpha"; // No dispatcher pump: the new snapshot result cannot be ready.
        bool pending=Count(window)<0&&!oneButton.IsEnabled&&!allButton.IsEnabled;
        bool enter=RaiseReplaceKey(window,System.Windows.Input.Key.Enter,System.Windows.Input.ModifierKeys.None);
        bool altA=RaiseReplaceKey(window,System.Windows.Input.Key.A,System.Windows.Input.ModifierKeys.Alt);
        Check("s3-04-keys-share-pending-gate",pending&&enter&&altA&&DocText(window)==original,"pending="+pending+" handled="+enter+"/"+altA);
        bool settled=WaitForCount(window);
        Invoke(window,"RefreshSearchForView");
        bool ready=oneButton.IsEnabled&&allButton.IsEnabled;
        RequireField("documentOperationBusy").SetValue(window,true);
        Invoke(window,"RefreshReplaceButtonState");
        bool disabled=!oneButton.IsEnabled&&!allButton.IsEnabled;
        RequireField("documentOperationBusy").SetValue(window,false);
        Invoke(window,"RefreshReplaceButtonState");
        Check("r3-04-refresh-keeps-large-result",settled&&Count(window)==5200&&ready&&disabled&&oneButton.IsEnabled&&allButton.IsEnabled,"count="+Count(window)+" ready="+ready+" busy disabled="+disabled);
        var editor=Source(window);
        var highlight=Field<SearchHighlight>(window,"sourceHighlight");
        editor.ScrollToLine(5050);window.UpdateLayout();Pump();
        var view=editor.TextArea.TextView;
        view.EnsureVisualLines();
        int first=view.VisualLines.Count==0?0:view.VisualLines[0].FirstDocumentLine.LineNumber;
        int rectangles=highlight==null?0:highlight.GeometryCount;
        Check("r3-20-s3-08-scroll-past-4000",first>4000&&rectangles>0&&Count(window)==5200&&highlight.SourceStart<0,"first="+first+" rectangles="+rectangles);
        editor.Document.Insert(editor.Document.TextLength,"row alpha\n");
        bool staleDisabled=!oneButton.IsEnabled&&!allButton.IsEnabled;
        bool staleKey=RaiseReplaceKey(window,System.Windows.Input.Key.A,System.Windows.Input.ModifierKeys.Alt);
        Check("s3-04-keys-refuse-stale-version",staleDisabled&&staleKey&&DocText(window)==original+"row alpha\n","disabled="+staleDisabled+" handled="+staleKey);

        foreach(string seed in new string[]{"alpha one\nalpha two\n",original})foreach(bool all in new bool[]{false,true}){
            Open(window,seed,false);
            Query(window,"alpha",false,true);Replacement(window,"Z");WaitForCount(window);
            Source(window).Select(0,0);
            Invoke(window,"NoteReplacePress",all?allButton:oneButton);
            Source(window).Document.Insert(Source(window).Document.TextLength,"한");
            bool kept=(all?allButton:oneButton).IsEnabled;
            Release(all?allButton:oneButton,true);Pump(400);WaitForCount(window);Invoke(window,"FlushDocumentChanges");
            string expected=all?seed.Replace("alpha","Z")+"한":new Rx.Regex("alpha").Replace(seed,"Z",1)+"한";
            Check("replace-press-survives-composition-commit",kept&&DocText(window)==expected,"all="+all+" length="+seed.Length+" kept="+kept+" doc="+Short(DocText(window)));
        }
        foreach(string seed in new string[]{"alpha one\nalpha two\n",original})foreach(string step in new string[]{"hold","cancel","retype"}){
            Open(window,seed,false);
            Query(window,"alpha",false,true);Replacement(window,"Z");WaitForCount(window);
            Source(window).Select(0,0);
            Invoke(window,"NoteReplacePress",allButton);
            Source(window).Document.Insert(Source(window).Document.TextLength,"한");
            bool kept=allButton.IsEnabled;
            if(step=="hold"){for(int i=0;i<8;i++){Pump(50);kept&=allButton.IsEnabled;}Release(allButton,true);}
            else if(step=="cancel"){Release(allButton,false);Pump();kept&=!allButton.IsEnabled;}
            else{Release(allButton,true);Replacement(window,"late");}
            Pump(400);WaitForCount(window);Invoke(window,"FlushDocumentChanges");
            string expected=(step=="cancel"||step=="retype"&&seed==original?seed:seed.Replace("alpha","Z"))+"한";
            Check("replace-press-"+step,kept&&DocText(window)==expected,"length="+seed.Length+" kept="+kept+" doc="+Short(DocText(window)));
        }
        foreach(string filler in new string[]{"row\n",original.Replace("alpha","gamma")})foreach(int hold in new int[]{0,500}){
            Open(window,filler+"alpha",false);
            Query(window,"alpha",false,true);Replacement(window,"Z");WaitForCount(window);
            Invoke(window,"NoteReplacePress",allButton);
            Source(window).Document.Insert(filler.Length+2,"한");
            bool kept=allButton.IsEnabled;
            if(hold>0)Pump(hold);
            Release(allButton,true);Pump(400);WaitForCount(window);
            Check("replace-press-last-match-gone",kept&&Count(window)==0&&!oneButton.IsEnabled&&!allButton.IsEnabled&&DocText(window)==filler+"al한pha",
                "length="+filler.Length+" hold="+hold+" kept="+kept+" count="+CountText(window)+" enabled="+oneButton.IsEnabled+"/"+allButton.IsEnabled);
        }
        Open(window,original,false);
        Query(window,"alpha",false,true);Replacement(window,"Z");WaitForCount(window);
        Invoke(window,"NoteReplacePress",allButton);
        Source(window).Document.Insert(original.Length,"한");
        Invoke(window,"RefreshSearchCore","pause");
        bool searching=Count(window)<0&&allButton.IsEnabled;
        Release(allButton,true);Pump();
        bool settledState=Count(window)>=0||!allButton.IsEnabled;
        Pump(400);WaitForCount(window);Invoke(window,"FlushDocumentChanges");
        Check("replace-press-released-while-searching",searching&&settledState&&DocText(window)==original.Replace("alpha","Z")+"한","searching="+searching+" state="+settledState+" doc="+Short(DocText(window)));

        // The small path retains immediate results but has a much shorter per-engine-call limit.
        Open(window,"small",false);
        var regex=window.SearchRegex(".",Rx.RegexOptions.None);
        Check("r3-21-short-ui-regex-timeout",regex!=null&&regex.MatchTimeout<TimeSpan.FromSeconds(1),"timeout="+(regex==null?"missing":regex.MatchTimeout.ToString()));
        var starts=new List<int>();var lengths=new List<int>();
        bool deadline=false;
        try{Invoke(window,"ScanRegex",regex,"small",starts,lengths,System.Threading.CancellationToken.None,0);}
        catch(TargetInvocationException ex){deadline=ex.InnerException is Rx.RegexMatchTimeoutException;}
        Check("r3-21-scan-deadline",deadline&&starts.Count==0&&lengths.Count==0,"deadline="+deadline+" starts="+starts.Count);
        // This is a new regex request on both surfaces, including the hidden-marker projection.
        Open(window,original,false);
        RegexBox(window).IsChecked=true;
        QueryBox(window).Text="(?<=row )alpha";
        bool background=Count(window)<0;
        bool resolved=WaitForCount(window);
        Check("r3-21-large-regex-off-ui",background&&resolved&&Count(window)==5200,"background="+background+" count="+Count(window));

        if(mode=="live"){
            foreach(bool wrap in new bool[]{true,false}){
                const int interior=12000;
                Open(window,new String('a',interior)+"needle"+new String('b',9000),false);
                Invoke(window,"SetWrap",wrap);Pump();
                editor=Source(window);
                Query(window,"(?=needle)",true,true);Find(window);
                bool inside=editor.SelectionLength==0&&editor.CaretOffset==interior&&LongLineWindow.IsRealOffset(editor,interior)&&LongLineWindow.Reveal(editor,interior,0);
                Query(window,"\\z",true,true);Find(window);
                int end=editor.Document.TextLength;
                bool eof=editor.SelectionLength==0&&editor.CaretOffset==end&&LongLineWindow.Reveal(editor,end,0)&&LongLineWindow.IsRealOffset(editor,end-1);
                Check("r3-11-zero-width-long-line",inside&&eof,"wrap="+wrap+" inside="+inside+" EOF="+eof);
            }
        }
    }

    // ---------------------------------------------------------------- find/replace inside a locked selection (F5)
    static CheckBox ScopeBox(MainWindow window){return Field<CheckBox>(window,"matchSelection");}
    static bool LockScope(MainWindow window,int start,int length){
        CheckBox box=ScopeBox(window);
        if(box.IsChecked==true)box.IsChecked=false;
        Source(window).Select(start,length);
        box.IsChecked=true;Pump();
        var first=Field<ICSharpCode.AvalonEdit.Document.TextAnchor>(window,"searchScopeStart");
        var last=Field<ICSharpCode.AvalonEdit.Document.TextAnchor>(window,"searchScopeEnd");
        return box.IsChecked==true&&first!=null&&last!=null&&first.Offset==start&&last.Offset==start+length;
    }
    static bool ScopeHeld(MainWindow window){return ScopeBox(window).IsChecked==true&&Field<object>(window,"searchScopeDocument")!=null;}
    static string ScopeRange(MainWindow window){
        var first=Field<ICSharpCode.AvalonEdit.Document.TextAnchor>(window,"searchScopeStart");
        var last=Field<ICSharpCode.AvalonEdit.Document.TextAnchor>(window,"searchScopeEnd");
        return first==null||last==null?"none":first.Offset+".."+last.Offset;
    }
    static void ReplaceAllNow(MainWindow window){Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");}
    static void ReplaceOneNow(MainWindow window){Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");}
    static void CheckScopeContext(MainWindow window,string name,string seed,int start,int length,string basicExpected,string liveExpected){
        string expected=mode=="basic"?basicExpected:liveExpected;
        foreach(bool allMatches in new bool[]{false,true}){
            Open(window,seed,true);
            bool locked=LockScope(window,start,length);
            Query(window,"cc",true,true);
            var map=Field<MainWindow.SearchMap>(window,"searchCacheMap");
            bool surface=map!=null&&(mode=="basic"?map.SourceOffsets!=null&&map.LineViewStarts==null:map.SourceOffsets==null&&map.LineViewStarts!=null);
            int count=Count(window);
            Replacement(window,"[$`|$_|$']");
            if(allMatches)ReplaceAllNow(window);else ReplaceOneNow(window);
            Check("f5-scope-context-"+name+(allMatches?"-all":"-one"),locked&&surface&&count==1&&DocText(window)==expected,
                "locked="+locked+" surface="+surface+" count="+count+" doc=["+DocText(window)+"] expected=["+expected+"]");
        }
    }
    static void ScopeSearch(MainWindow window){
        Open(window,"aaa",true);
        bool locked=LockScope(window,1,2);
        Query(window,"aa",false,true);
        int count=Count(window);Find(window);
        Check("f5-scope-literal-tail",locked&&count==1&&Source(window).SelectionStart==1&&Source(window).SelectionLength==2,
            "locked="+locked+" "+CountText(window)+" sel="+Source(window).SelectionStart+"+"+Source(window).SelectionLength);
        Open(window,"aaa",true);locked=LockScope(window,1,2);
        Query(window,"(a)a",true,true);count=Count(window);
        Replacement(window,"[$1]");ReplaceAllNow(window);
        Check("f5-scope-regex-tail-capture-all",locked&&count==1&&DocText(window)=="a[a]","count="+count+" doc=["+DocText(window)+"]");
        Open(window,"aaa",true);locked=LockScope(window,1,2);
        Query(window,"(?=a)",true,true);count=Count(window);
        Replacement(window,"-");ReplaceAllNow(window);
        Check("f5-scope-zero-width-lookahead",locked&&count==2&&DocText(window)=="a-a-a","count="+count+" doc=["+DocText(window)+"]");
        Open(window,"ab\ncd\nef",true);locked=LockScope(window,3,5);
        Query(window,"^",true,true);count=Count(window);
        Replacement(window,"Z");ReplaceAllNow(window);
        Check("f5-scope-zero-width-caret",locked&&count==2&&DocText(window)=="ab\nZcd\nZef","count="+count+" doc=["+DocText(window)+"]");

        Open(window,"k1 k2 k3",true);locked=LockScope(window,3,5);
        Query(window,"k(\\d)",true,true);count=Count(window);
        Replacement(window,"v$1");
        ReplaceOneNow(window);string first=DocText(window);
        ReplaceOneNow(window);string second=DocText(window);
        ReplaceOneNow(window);string third=DocText(window);
        Check("f5-scope-capture-replace-one",locked&&count==2&&first=="k1 v2 k3"&&second=="k1 v2 v3"&&third=="k1 v2 v3",
            "count="+count+" docs=["+first+"|"+second+"|"+third+"]");
        Open(window,"k1 k2 k3",true);locked=LockScope(window,3,5);
        Query(window,"k(\\d)",true,true);Replacement(window,"v$1");ReplaceAllNow(window);
        Check("f5-scope-capture-replace-all",locked&&DocText(window)=="k1 v2 v3"&&ScopeRange(window)=="3..8","doc=["+DocText(window)+"] scope="+ScopeRange(window));
        CheckScopeContext(window,"plain-tail","aa bb cc dd ee",3,8,"aa bb [bb |bb cc dd| dd] dd ee","aa bb [bb |bb cc dd| dd] dd ee");
        CheckScopeContext(window,"after-hidden","aa **bb cc dd** ee",5,8,"aa **bb [bb |bb cc dd| dd] dd** ee","aa **bb [bb |bb cc dd| dd] dd** ee");
        CheckScopeContext(window,"across-hidden","aa **bb** cc *dd* ee",3,14,"aa **bb** [bb |bb cc dd| dd] *dd* ee","aa **bb** [**bb** |**bb** cc *dd*| *dd*] *dd* ee");
        CheckScopeContext(window,"crlf-lines","**xx**\r\nyy **bb** cc\r\ndd zz",11,13,"**xx**\r\nyy **bb** [bb |bb cc\r\ndd|\r\ndd]\r\ndd zz","**xx**\r\nyy **bb** [**bb** |**bb** cc\r\ndd|\r\ndd]\r\ndd zz");
        CheckScopeContext(window,"lf-lines","**xx**\nyy **bb** cc\ndd zz",10,12,"**xx**\nyy **bb** [bb |bb cc\ndd|\ndd]\ndd zz","**xx**\nyy **bb** [**bb** |**bb** cc\ndd|\ndd]\ndd zz");
        CheckScopeContext(window,"mixed-lines","aa\r\nbb cc\ndd\r\nee",0,16,"aa\r\nbb [aa\r\nbb |aa\r\nbb cc\ndd\r\nee|\ndd\r\nee]\ndd\r\nee","aa\r\nbb [aa\r\nbb |aa\r\nbb cc\ndd\r\nee|\ndd\r\nee]\ndd\r\nee");
        CheckScopeContext(window,"crlf-after-hidden","aa **bb**\r\ncc dd\r\nee",0,20,"aa **bb**\r\n[aa bb\r\n|aa bb\r\ncc dd\r\nee| dd\r\nee] dd\r\nee","aa **bb**\r\n[aa **bb**\r\n|aa **bb**\r\ncc dd\r\nee| dd\r\nee] dd\r\nee");

        const string marked="x **bold** bold bold";
        Open(window,marked,true);locked=LockScope(window,4,11);
        Query(window,"bold",false,true);count=Count(window);
        Replacement(window,"B");ReplaceAllNow(window);
        Check("f5-scope-hidden-markers",locked&&count==2&&DocText(window)=="x **B** B bold","count="+count+" doc=["+DocText(window)+"]");

        const string html="<table>\n<tr><td>hit</td></tr>\n<caption>hit</caption>\n</table>\nhit";
        int caption=html.IndexOf("<caption>",StringComparison.Ordinal),captionLength="<caption>hit</caption>".Length;
        Open(window,html,true);locked=LockScope(window,caption,captionLength);
        Query(window,"hit",false,true);count=Count(window);
        Replacement(window,"done");ReplaceOneNow(window);
        Check("f5-scope-caption-only",locked&&count==1&&DocText(window)==html.Replace("<caption>hit","<caption>done"),"count="+count+" doc=["+DocText(window).Replace("\n","\\n")+"]");
        int row=html.IndexOf("<tr>",StringComparison.Ordinal);
        Open(window,html,true);locked=LockScope(window,row,caption+captionLength-row);
        Query(window,"hit",false,true);count=Count(window);
        Replacement(window,"done");ReplaceAllNow(window);
        Check("f5-scope-caption-and-cell",locked&&count==2&&DocText(window)=="<table>\n<tr><td>done</td></tr>\n<caption>done</caption>\n</table>\nhit",
            "count="+count+" doc=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"ab\ncd\nef",true);
        Source(window).Select(0,0);ScopeBox(window).IsChecked=true;Pump();
        string notice=Field<string>(window,"statusNotice");
        Check("f5-scope-empty-selection-rejected",!ScopeHeld(window)&&ScopeBox(window).IsChecked!=true&&notice==(string)Invoke(window,"T","찾을 영역을 먼저 선택하세요."),"notice="+notice);
        var area=Source(window).TextArea;
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(2,2));
        ScopeBox(window).IsChecked=true;Pump();
        notice=Field<string>(window,"statusNotice");
        Check("f5-scope-rectangle-rejected",!ScopeHeld(window)&&ScopeBox(window).IsChecked!=true&&notice==(string)Invoke(window,"T","여러 줄 사각형 선택에서는 선택 영역만 찾을 수 없습니다."),"notice="+notice);
        Source(window).Select(3,2);
        bool keyOn=RaiseReplacePreviewKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        bool heldOn=ScopeHeld(window)&&ScopeRange(window)=="3..5"&&Field<bool>(window,"shortcutAltRelease");
        bool keyOff=RaiseReplacePreviewKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        Check("f5-scope-alt-l-toggles",keyOn&&heldOn&&keyOff&&!ScopeHeld(window)&&ScopeBox(window).IsChecked!=true,"on="+keyOn+" held="+heldOn+" off="+keyOff+" scope="+ScopeRange(window));
        RequireField("shortcutAltRelease").SetValue(window,false);
        RaiseReplaceKey(window,System.Windows.Input.Key.R,System.Windows.Input.ModifierKeys.Alt);
        bool altRSet=Field<bool>(window,"shortcutAltRelease");
        RequireField("shortcutAltRelease").SetValue(window,false);
        RaiseReplaceKey(window,System.Windows.Input.Key.A,System.Windows.Input.ModifierKeys.Alt);
        bool altASet=Field<bool>(window,"shortcutAltRelease");
        Check("a3-replace-alt-chords-set-release-flag",altRSet&&altASet,"altR="+altRSet+" altA="+altASet);
        TextBox repBox=Field<TextBox>(window,"replacement");
        repBox.Focus();Pump();
        Source(window).SimulateImeCommit(1);
        RequireField("shortcutAltRelease").SetValue(window,false);
        bool imeAltOn=RaiseReplacePreviewKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        bool imeScopeOn=ScopeHeld(window)&&Field<bool>(window,"shortcutAltRelease");
        RaiseReplacePreviewKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        Check("r2-alt-l-in-search-field-ignores-editor-ime-busy",imeAltOn&&imeScopeOn,"on="+imeAltOn+" scope="+imeScopeOn);

        ScopeLifecycle(window);
        ScopeLarge(window);
        ScopeRoundOne(window);
        Query(window,"",false,true);
    }
    static int ScopeCurrentAt(MainWindow window,int start,int length){
        Source(window).Select(start,length);Pump();
        Invoke(window,"RefreshSearchNow");Pump();
        var args=new object[]{null,null};
        if(!(bool)Invoke(window,"TryGetCurrentSearch",args))return -2;
        return (int)Invoke(window,"Current",args[0],args[1]);
    }
    static bool RaiseWindowKey(MainWindow window,System.Windows.Input.Key key,System.Windows.Input.ModifierKeys modifiers){
        UIElement target=Source(window);
        var presentation=PresentationSource.FromVisual(target);if(presentation==null)return false;
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        var previous=MainWindow.ShortcutModifiersProbe;MainWindow.ShortcutModifiersProbe=modifiers;
        var previousFocus=MainWindow.KeyboardCommandFocus;MainWindow.KeyboardCommandFocus=delegate{return true;};
        try{target.RaiseEvent(args);return args.Handled;}finally{MainWindow.ShortcutModifiersProbe=previous;MainWindow.KeyboardCommandFocus=previousFocus;}
    }
    static void ScopeRoundOne(MainWindow window){
        if(mode=="basic"){
            const string cat="**cat** dog";
            string[] patterns={"$","\\z","(?<=t)$"};
            for(int p=0;p<patterns.Length;p++){
                Open(window,cat,true);bool locked=LockScope(window,0,7);
                Query(window,patterns[p],true,true);int count=Count(window);
                Replacement(window,"X");ReplaceAllNow(window);
                string scoped=DocText(window);int xAt=scoped.IndexOf('X');
                Check("w2-b11-scoped-end-before-hidden-closer-"+p,locked&&count==1&&xAt>=5&&xAt<=7&&scoped.EndsWith(" dog",StringComparison.Ordinal),"count="+count+" doc=["+scoped+"]");
            }
            Open(window,cat,true);ScopeBox(window).IsChecked=false;
            Query(window,"$",true,true);Replacement(window,"X");ReplaceAllNow(window);
            Check("w2-b11-unscoped-end-unchanged",DocText(window)==cat+"X","doc=["+DocText(window)+"]");
        }

        Open(window,"aa bb aa",true);bool held=LockScope(window,3,2);
        Query(window,"bb",false,true);
        int before=ScopeCurrentAt(window,0,2),inside=ScopeCurrentAt(window,3,2),after=ScopeCurrentAt(window,6,2),wide=ScopeCurrentAt(window,2,4);
        Check("w2-b11-current-outside-scope",held&&before==-1&&inside==0&&after==-1&&wide==-1,"before="+before+" inside="+inside+" after="+after+" wide="+wide);
        ScopeBox(window).IsChecked=false;Pump();

        Open(window,"aa bb aa",true);Source(window).Select(3,2);
        Func<bool> focusSeam=MainWindow.KeyboardCommandFocus;
        bool on=RaiseWindowKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        bool heldOn=ScopeHeld(window)&&ScopeRange(window)=="3..5";
        bool altRelease=Field<bool>(window,"shortcutAltRelease");
        RequireField("shortcutAltRelease").SetValue(window,false);
        bool off=RaiseWindowKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt);Pump();
        RequireField("shortcutAltRelease").SetValue(window,false);
        Source(window).Select(3,2);
        bool altGr=RaiseWindowKey(window,System.Windows.Input.Key.L,System.Windows.Input.ModifierKeys.Alt|System.Windows.Input.ModifierKeys.Control);Pump();
        Check("w2-b12b-alt-l-editor-focus",on&&heldOn&&altRelease&&off&&!ScopeHeld(window)&&!altGr&&ScopeBox(window).IsChecked!=true&&!Field<bool>(window,"shortcutAltRelease")&&Object.ReferenceEquals(focusSeam,MainWindow.KeyboardCommandFocus),
            "on="+on+" held="+heldOn+" release="+altRelease+" off="+off+" altGr="+altGr+" scope="+ScopeRange(window));

        if(mode=="live"){
            const string table="h|i\n---|---\n  a|a a|";
            int rowAt=table.IndexOf("  a|",StringComparison.Ordinal),scopeAt=rowAt+2;
            Open(window,table,true);
            var preview=Field<CheckBox>(window,"preview");
            try{
                preview.IsChecked=true;Pump();
                bool rowLocked=LockScope(window,scopeAt,table.Length-scopeAt);
                Query(window,"a",false,true);Replacement(window,"");ReplaceAllNow(window);
                string row=DocText(window);
                Check("w2-b13-source-view-scoped-cell-split",rowLocked&&row=="h|i\n---|---\n  a| |","doc=["+row.Replace("\n","\\n")+"]");
            }finally{ScopeBox(window).IsChecked=false;preview.IsChecked=false;Pump();}
        }
    }
    static void ScopeLifecycle(MainWindow window){
        Open(window,"aa bb aa",true);bool locked=LockScope(window,3,2);
        Query(window,"bb",false,true);int before=Count(window);
        Source(window).Document.Remove(3,2);Pump();Invoke(window,"FlushDocumentChanges");Invoke(window,"RefreshSearchNow");Pump();
        int afterDelete=Count(window);
        Query(window,"aa",false,true);int literal=Count(window);
        Query(window,"^|$|(?=a)",true,true);int zeroWidth=Count(window);
        Check("f5-scope-deleted-range-stays-scoped",locked&&before==1&&afterDelete==0&&literal==0&&zeroWidth==0&&ScopeHeld(window)&&ScopeRange(window)=="3..3",
            "before="+before+" after="+afterDelete+" aa="+literal+" zero="+zeroWidth+" scope="+ScopeRange(window));

        Open(window,"aa bb aa",true);locked=LockScope(window,3,2);
        Query(window,"bb",false,true);Replacement(window,"");ReplaceAllNow(window);
        string emptied=DocText(window);
        Query(window,"aa",false,true);int scoped=Count(window);
        ScopeBox(window).IsChecked=false;Pump();int unscoped=Count(window);
        Check("f5-scope-replace-to-empty-keeps-scope",locked&&emptied=="aa  aa"&&scoped==0&&unscoped==2,"doc=["+emptied+"] scoped="+scoped+" unscoped="+unscoped);

        Open(window,"aa bb aa",true);locked=LockScope(window,3,2);
        var document=Source(window).Document;
        document.BeginUpdate();try{document.Remove(3,2);document.Insert(3,"bbb");}finally{document.EndUpdate();}
        Pump();Invoke(window,"FlushDocumentChanges");
        Query(window,"b",false,true);int grown=Count(window);
        Query(window,"aa",false,true);int outside=Count(window);
        Check("f5-scope-remove-insert-group",locked&&grown==3&&outside==0&&ScopeRange(window)=="3..6","b="+grown+" aa="+outside+" scope="+ScopeRange(window));

        Open(window,"foo foo foo foo",true);locked=LockScope(window,4,7);
        Query(window,"foo",false,true);int firstCount=Count(window);
        Replacement(window,"x");ReplaceAllNow(window);string shrunk=DocText(window);string shrunkScope=ScopeRange(window);
        Query(window,"x",false,true);int xCount=Count(window);
        Replacement(window,"yyyy");ReplaceAllNow(window);string grownDoc=DocText(window);
        Query(window,"foo",false,true);int fooCount=Count(window);
        Query(window,"y",false,true);int yCount=Count(window);
        Check("f5-scope-anchors-follow-replace",locked&&firstCount==2&&shrunk=="foo x x foo"&&shrunkScope=="4..7"&&xCount==2&&grownDoc=="foo yyyy yyyy foo"&&fooCount==0&&yCount==8,
            "counts="+firstCount+"/"+xCount+"/"+fooCount+"/"+yCount+" docs=["+shrunk+"|"+grownDoc+"] scope="+shrunkScope);

        Open(window,"one two three",true);locked=LockScope(window,4,3);
        Type cellType=typeof(MainWindow).GetNestedType("SearchCell",BindingFlags.NonPublic);
        object cell=Activator.CreateInstance(cellType);
        bool before4=(bool)Invoke(window,"SearchScopeAllows",3,7),after7=(bool)Invoke(window,"SearchScopeAllows",4,8),inside=(bool)Invoke(window,"SearchScopeAllows",4,7);
        bool spill=(bool)Invoke(window,"ApplySearchMatchPrepared",false,0,7,"Z",cell,false);
        bool spillEnd=(bool)Invoke(window,"ApplySearchMatchPrepared",false,4,9,"Z",cell,false);
        bool kept=DocText(window)=="one two three";
        bool applied=(bool)Invoke(window,"ApplySearchMatchPrepared",false,4,7,"2",cell,false);
        Check("f5-scope-guard-refuses-spill",locked&&!before4&&!after7&&inside&&!spill&&!spillEnd&&kept&&applied&&DocText(window)=="one 2 three",
            "allows="+before4+"/"+after7+"/"+inside+" spill="+spill+"/"+spillEnd+" doc=["+DocText(window)+"]");
        ScopeBox(window).IsChecked=false;Pump();
    }
    static bool SameList(List<int> a,List<int> b){
        if(a==null||b==null||a.Count!=b.Count)return false;
        for(int i=0;i<a.Count;i++)if(a[i]!=b[i])return false;
        return true;
    }
    static void ScopeLarge(MainWindow window){
        var big=new StringBuilder();
        for(int i=0;i<3000;i++)big.Append("line ").Append(i).Append(" **foo** fooo\n");
        string text=big.ToString();
        int start=text.IndexOf("line 100 ",StringComparison.Ordinal)+7,end=text.IndexOf("line 2900 ",StringComparison.Ordinal)-3;
        Open(window,text,true);
        bool locked=LockScope(window,start,end-start);
        string[] patterns={"foo","fo+","(?=o)"};
        for(int p=0;p<patterns.Length;p++){
            Query(window,patterns[p],p>0,true);
            bool settled=WaitForCount(window);
            var parallelMap=Field<MainWindow.SearchMap>(window,"parallelSearchMap");
            var parallel=Field<List<int>>(window,"parallelSearchMatches");
            var syncMap=(MainWindow.SearchMap)Invoke(window,"Map");
            var sync=(List<int>)Invoke(window,"Matches",syncMap);
            bool lengths=p==0?parallelMap!=null&&parallelMap.Lengths==null&&syncMap.Lengths==null:parallelMap!=null&&SameList(parallelMap.Lengths,syncMap.Lengths);
            bool bounded=parallel!=null&&parallel.Count>0&&parallel.Count<(p==2?15000:6000);
            Check("f5-scope-large-parallel-equals-sync-"+p,locked&&settled&&bounded&&SameList(parallel,sync)&&lengths,
                "parallel="+(parallel==null?-1:parallel.Count)+" sync="+(sync==null?-1:sync.Count)+" lengths="+lengths+" "+CountText(window));
            if(p==0&&mode=="live"){
                var naive=new List<int>();int at=start;
                while(true){int found=text.IndexOf("foo",at,StringComparison.Ordinal);if(found<0||found+3>end)break;naive.Add(found);at=found+3;}
                Check("f5-scope-large-literal-naive",SameList(parallel,naive),"parallel="+(parallel==null?-1:parallel.Count)+" naive="+naive.Count);
            }
        }
        var random=new Random(77);var data=new StringBuilder();
        for(int i=0;i<1200000;i++)data.Append("ab"[random.Next(2)]);
        string value=data.ToString();
        var map=new MainWindow.SearchMap {Text=value,ScopeStart=1001,ScopeEnd=value.Length-999,ScopeTextLength=value.Length};
        var got=(List<int>)typeof(MainWindow).GetMethod("ScopedLiteralMatches",Members).Invoke(null,new object[]{map,null,"aba",StringComparison.Ordinal,System.Threading.CancellationToken.None});
        var expected=new List<int>();int from=1001;
        while(true){int found=value.IndexOf("aba",from,StringComparison.Ordinal);if(found<0||found+3>value.Length-999)break;expected.Add(found);from=found+3;}
        Check("f5-scope-multi-worker-literal",SameList(got,expected),"got="+(got==null?-1:got.Count)+" expected="+expected.Count);
        ScopeBox(window).IsChecked=false;Pump();
    }

    static bool RaiseReplaceKey(MainWindow window,System.Windows.Input.Key key,System.Windows.Input.ModifierKeys modifiers){
        TextBox box=Field<TextBox>(window,"replacement");
        var presentation=PresentationSource.FromVisual(box);if(presentation==null)return false;
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};
        var previous=MainWindow.ShortcutModifiersProbe;MainWindow.ShortcutModifiersProbe=modifiers;
        try{box.RaiseEvent(args);return args.Handled;}finally{MainWindow.ShortcutModifiersProbe=previous;}
    }
    static bool RaiseReplacePreviewKey(MainWindow window,System.Windows.Input.Key key,System.Windows.Input.ModifierKeys modifiers){
        TextBox box=Field<TextBox>(window,"replacement");
        var presentation=PresentationSource.FromVisual(box);if(presentation==null)return false;
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        var previous=MainWindow.ShortcutModifiersProbe;MainWindow.ShortcutModifiersProbe=modifiers;
        try{box.RaiseEvent(args);return args.Handled;}finally{MainWindow.ShortcutModifiersProbe=previous;}
    }

    static void LongMatchHighlight(MainWindow window){
        var body=new StringBuilder();
        string row="viewport sample "+new String('x',48);
        for(int i=0;i<5000;i++){if(i>0)body.Append('\n');body.Append(row);}
        Open(window,body.ToString(),false);
        Query(window,"(?s).+",true,true);
        bool settled=WaitForCount(window);
        var editor=Source(window);
        var highlight=Field<SearchHighlight>(window,"sourceHighlight");
        if(highlight==null){Check("r2-07-highlight-present",false,"no adorner");return;}
        CheckLongMatchHighlight(window,editor,highlight,false,settled);
        Find(window);settled=WaitForCount(window);
        CheckLongMatchHighlight(window,editor,highlight,true,settled);
        Query(window,"",false,true);
    }
    static void WideLineHighlight(MainWindow window){
        Open(window," "+new string('x',3000),false);
        var editor=Source(window);
        bool wordWrap=editor.WordWrap;
        var bar=editor.HorizontalScrollBarVisibility;
        try{
            editor.WordWrap=false;
            editor.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
            Query(window,"x",false,true);
            bool settled=WaitForCount(window);
            window.UpdateLayout();Pump();
            bool scrollable=editor.ExtentWidth>editor.ViewportWidth;
            editor.ScrollToHorizontalOffset(editor.ExtentWidth/2);window.UpdateLayout();Pump();
            editor.TextArea.TextView.EnsureVisualLines();
            var highlight=Field<SearchHighlight>(window,"sourceHighlight");
            if(highlight!=null)highlight.Reposition();
            Check("wide-line-highlight-no-wrap",settled&&Count(window)==3000&&scrollable&&editor.HorizontalOffset>0&&
                highlight!=null&&highlight.GeometryCount>0&&highlight.MeasuredCharacters<2000,
                "settled="+settled+" count="+Count(window)+" offset="+editor.HorizontalOffset+" extent="+editor.ExtentWidth+" viewport="+editor.ViewportWidth+
                " geom="+(highlight==null?-1:highlight.GeometryCount)+" measured="+(highlight==null?-1:highlight.MeasuredCharacters));
        }finally{
            editor.WordWrap=wordWrap;
            editor.HorizontalScrollBarVisibility=bar;
            Query(window,"",false,true);
        }
    }
    static void IndexedNewlineHighlight(MainWindow window){
        const int rows=4200;
        var body=new StringBuilder();
        for(int i=0;i<rows;i++)body.Append("short row\n");
        Open(window,body.ToString(),false);
        var editor=Source(window);
        bool wordWrap=editor.WordWrap;
        try{
            editor.WordWrap=false;
            Query(window,"\\n",true,true);
            bool settled=WaitForCount(window);
            editor.ScrollToLine(4100);window.UpdateLayout();Pump();
            editor.TextArea.TextView.EnsureVisualLines();
            var highlight=Field<SearchHighlight>(window,"sourceHighlight");
            if(highlight!=null)highlight.Reposition();
            int rectangles=highlight==null?0:highlight.GeometryCount;
            Check("indexed-newline-highlight-no-wrap",
                settled&&Count(window)==rows&&highlight!=null&&highlight.SourceStart<0&&highlight.ExtraCount==rows&&rectangles>0,
                "count="+Count(window)+" rectangles="+rectangles);
        }finally{
            editor.WordWrap=wordWrap;
            Query(window,"",false,true);
        }
    }
    static void CheckLongMatchHighlight(MainWindow window,SourceEditor editor,SearchHighlight highlight,bool current,bool settled){
        editor.ScrollToLine(2500);window.UpdateLayout();Pump();
        var view=editor.TextArea.TextView;
        view.EnsureVisualLines();
        int first=0,visible=0;
        foreach(var visual in view.VisualLines){
            var line=visual.FirstDocumentLine;
            if(first==0)first=line.LineNumber;
            visible+=line.TotalLength;
        }
        highlight.Reposition();
        bool expectedMatch=current?highlight.SourceStart==0&&highlight.SourceLength>300000:highlight.SourceStart<0&&highlight.ExtraCount==1;
        Check("r2-07-viewport-"+(current?"current":"extra"),settled&&Count(window)==1&&expectedMatch&&first>1000&&
            highlight.GeometryCount>0&&highlight.MeasuredCharacters>0&&highlight.MeasuredCharacters<=visible&&visible<10000,
            "first="+first+" visible chars="+visible+" measured="+highlight.MeasuredCharacters+" geometry="+highlight.GeometryCount+" expected match="+expectedMatch);
    }

    // ---------------------------------------------------------------- raw LF view and line-table mapping
    /* Raw-surface regex searches an LF view of the document (CRLF and lone CR become one '\n') and maps
       view offsets back to document offsets with a line table (no per-char array, identity on LF-only).
       These checks verify BuildLfView, line-table round-tripping, and unchanged .NET Regex matches on
       CRLF, lone-CR, and LF texts. */
    static void RunPatternCases(){
        mode="pattern";
        // LF-only uses identity map (same string reference, no copy, null line table).
        string lfOnly="alpha\nbeta\ngamma";
        string lfOut;int[] lfV,lfD;
        MainWindow.BuildLfView(lfOnly,out lfOut,out lfV,out lfD);
        Check("lf-identity-map",Object.ReferenceEquals(lfOut,lfOnly)&&lfV==null&&lfD==null,"sameRef="+Object.ReferenceEquals(lfOut,lfOnly)+" vNull="+(lfV==null));

        // Explicit \r does not match in a CRLF document (view has no CR).
        IndexesCase("explicit-cr-none-in-crlf","\\r","a\r\nb","");

        // Anchors, dot, and greedy .* across CRLF, lone-CR, and LF.
        IndexesCase("abc-dollar-crlf","abc$","abc\r\ndef","0:3");
        IndexesCase("abc-dollar-cr","abc$","abc\rdef","0:3");
        IndexesCase("abc-dollar-lf","abc$","abc\ndef","0:3");
        IndexesCase("caret-crlf","^","ab\r\ncd\r\n","0:0,4:0,8:0");
        IndexesCase("caret-cr-only","^","ab\rcd\ref","0:0,3:0,6:0");
        IndexesCase("caret-lf","^","ab\ncd\nef","0:0,3:0,6:0");
        IndexesCase("caret-word-cr-only","^[a-z]","ab\rcd\ref","0:1,3:1,6:1");
        IndexesCase("dollar-crlf","$","ab\r\ncd","2:0,6:0");
        IndexesCase("dollar-cr-only","$","ab\rcd","2:0,5:0");
        IndexesCase("dollar-lf","$","ab\ncd","2:0,5:0");
        IndexesCase("dollar-before-cr","b$","ab\r\ncd","1:1");
        IndexesCase("dollar-word-cr-only","b$","ab\rcd","1:1");
        IndexesCase("dollar-lookahead-crlf","b(?=$)","ab\r\ncd","1:1");
        IndexesCase("empty-line-cr-only","^$","a\r\rb","2:0");
        IndexesCase("dot-star-never-eats-cr","a.*$","abc\r\ndef","0:3");
        // . never matches a line break (the LF view's '\n' stands for the whole CRLF).
        IndexesCase("dot-crlf",".","a\r\nb","0:1,3:1");
        IndexesCase("dot-lf",".","a\nb","0:1,2:1");
        IndexesCase("quantifier-not-across-cr","a.{2}","a\r\nb","");

        // Line-end match selects whole CRLF (never splits CR and LF).
        IndexesCase("not-a-whole-crlf","[^a]","a\r\na","1:2");
        IndexesCase("ws-whole-crlf","\\s","a\r\na","1:2");
        IndexesCase("not-a-whole-cr","[^a]","a\ra","1:1");

        // (?s) singleline, (?m)/(?-m) scopes, and complex classes directly under .NET Regex.
        IndexesCase("dot-all-crlf","(?s).","a\r\nb","0:1,1:2,3:1");
        IndexesCase("dot-all-span-crlf","(?s)a.b","a\r\nb","0:4");
        IndexesCase("dot-all-span-cr","(?s)a.b","a\rb","0:3");
        IndexesCase("dot-all-scope-restored","(?s:a.b).","a\rb\rc","");
        IndexesCase("dot-all-cleared","(?s)(?-s)a.b","a\rb","");
        IndexesCase("multiline-off-caret-crlf","(?-m)^","ab\r\ncd","0:0");
        IndexesCase("multiline-off-caret-cr","(?-m)^","ab\rcd","0:0");
        IndexesCase("multiline-off-dollar-crlf","(?-m)$","ab\r\ncd","6:0");
        IndexesCase("multiline-scoped-crlf","(?-m:^a)|^c","a\r\na\r\nc","0:1,6:1");
        IndexesCase("multiline-reenabled-crlf","(?-m)^b|(?m)^c","a\r\nb\r\nc","6:1");
        IndexesCase("leading-hyphen-bracket-class-crlf","[-[a].","a\r\nax","3:2");
        IndexesCase("negated-leading-hyphen-bracket-class-crlf-none","[^-[a].","b\r\n","");
        IndexesCase("negated-leading-hyphen-bracket-class-crlf-hit","[^-[a].","bx\r\n","0:2");
        // .NET: a subtraction must be the last element of its class, so "[\d-[0-2].]" is invalid; the class is closed before the dot.
        IndexesCase("shorthand-subtraction-dot-crlf","[\\d-[0-2]].","0a3\r\n5b","5:2");
        IndexesCase("ctrl-caret-crlf","\\c^.","\u001ea\r\n\u001e\r\n","0:2");
        IndexesCase("class-subtraction-crlf","[a-z-[]a.]].","a.b\r\nzx","5:2");
        IndexesCase("end-z","b\\z","ab","1:1");
        IndexesCase("end-Z","b\\Z","ab\n","1:1");
        IndexesCase("comment-untouched","a(?#x.$)b","ab","0:2");

        // Large CRLF document: line table is O(lines), never per-char, and scan + mapping stays fast.
        var bigCrlf=new StringBuilder();
        for(int i=0;i<50000;i++)bigCrlf.Append("line ").Append(i).Append(" foo\r\n");
        string bigRaw=bigCrlf.ToString();
        var watch=Stopwatch.StartNew();
        string bigLf;int[] bigV,bigD;
        MainWindow.BuildLfView(bigRaw,out bigLf,out bigV,out bigD);
        var map=new MainWindow.SearchMap {Text=bigLf,LineViewStarts=bigV,LineDocStarts=bigD};
        var regex=new Rx.Regex("fo+$",Rx.RegexOptions.Multiline|Rx.RegexOptions.CultureInvariant);
        var mapped=new List<int>(50000);
        for(Rx.Match m=regex.Match(bigLf);m.Success;m=m.NextMatch()){
            int docStart=map.DocumentOffset(m.Index);
            int docEnd=map.DocumentOffset(m.Index+m.Length);
            if(docEnd-docStart==3)mapped.Add(docStart);
        }
        watch.Stop();
        Check("large-crlf-line-table",bigV!=null&&bigD!=null&&bigV.Length==50002&&bigV.Length<bigRaw.Length/10&&mapped.Count==50000&&mapped[0]==bigRaw.IndexOf("foo",StringComparison.Ordinal)&&watch.ElapsedMilliseconds<5000,"lines="+(bigV==null?-1:bigV.Length)+" docLen="+bigRaw.Length+" matches="+mapped.Count+" ms="+watch.ElapsedMilliseconds);
    }
    // Every match as docIndex:docLength, joined, mapped through BuildLfView + SearchMap.DocumentOffset.
    static void IndexesCase(string name,string pattern,string text,string expected){
        string actual;
        try{
            string lfText;int[] vStarts,dStarts;
            MainWindow.BuildLfView(text,out lfText,out vStarts,out dStarts);
            var map=new MainWindow.SearchMap {Text=lfText,LineViewStarts=vStarts,LineDocStarts=dStarts};
            var regex=new Rx.Regex(pattern,Rx.RegexOptions.Multiline|Rx.RegexOptions.CultureInvariant);
            var found=new List<string>();
            for(Rx.Match match=regex.Match(lfText);match.Success;match=match.NextMatch()){
                int docStart=map.DocumentOffset(match.Index);
                int docEnd=match.Length==0?docStart:map.DocumentOffset(match.Index+match.Length);
                found.Add(docStart+":"+(docEnd-docStart));
            }
            actual=String.Join(",",found.ToArray());
        }catch(Exception ex){actual="exception "+ex.GetType().Name;}
        Check("match-"+name,actual==expected,"indices=["+actual+"] expected=["+expected+"]");
    }

    // ---------------------------------------------------------------- replace-all preview
    static string PreviewReplace(MainWindow window,string seed,string query,bool regex,string replacement,int scopeStart,int scopeLength,Action<ReplacePreviewWindow> choose,bool confirm){
        Open(window,seed,true);
        if(scopeLength>0)LockScope(window,scopeStart,scopeLength);
        Query(window,query,regex,true);Replacement(window,replacement);
        Invoke(window,"SetReplacePreview",true);
        int shown=0;
        window.ReplacePreviewDialog=delegate(ReplacePreviewWindow dialog){shown++;if(choose!=null)choose(dialog);return confirm;};
        try{Invoke(window,"ReplaceAll");Pump(50);Invoke(window,"FlushDocumentChanges");}
        finally{window.ReplacePreviewDialog=null;Invoke(window,"SetReplacePreview",false);}
        return shown==1?DocText(window):"shown="+shown;
    }
    static Action<ReplacePreviewWindow> Only(params int[] keep){
        return delegate(ReplacePreviewWindow dialog){dialog.Selected.SetAll(false);foreach(int index in keep)dialog.Selected[index]=true;};
    }
    static void CheckPreview(MainWindow window,string name,string seed,string query,bool regex,string replacement,int scopeStart,int scopeLength,int[] keep,string expected){
        string got=PreviewReplace(window,seed,query,regex,replacement,scopeStart,scopeLength,Only(keep),true);
        Check("preview-"+name,got==expected,"got=["+got+"] expected=["+expected+"]");
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("preview-"+name+"-one-undo",DocText(window)==seed,"got=["+DocText(window)+"]");
        Open(window,seed,true);
        if(scopeLength>0)LockScope(window,scopeStart,scopeLength);
        Query(window,query,regex,true);Replacement(window,replacement);ReplaceAllNow(window);
        string direct=DocText(window);
        string all=PreviewReplace(window,seed,query,regex,replacement,scopeStart,scopeLength,null,true);
        Check("preview-"+name+"-all-equals-direct",all==direct,"preview=["+all+"] direct=["+direct+"]");
    }
    static void PreviewCases(MainWindow window){
        CheckPreview(window,"plain","a a a a","a",false,"bb",0,0,new[]{0,2},"bb a bb a");
        CheckPreview(window,"lines","x1\r\nx2\r\nx3\r\nx4","x",false,"",0,0,new[]{1,3},"x1\r\n2\r\nx3\r\n4");
        CheckPreview(window,"values","k1 kk22 k3 kkk4","(k+)(\\d+)",true,"$2$1",0,0,new[]{1,3},"k1 22kk k3 4kkk");
        CheckPreview(window,"markup","**foo** foo *foo* `foo`","foo",false,"bar",0,0,new[]{0,2},"**bar** foo *bar* `foo`");
        CheckPreview(window,"table","H | I\n--- | ---\nx a | a\nx a | a","a",false,"p|q",0,0,new[]{1,3},"H | I\n--- | ---\nx a | p\\|q\nx a | p\\|q");
        CheckPreview(window,"scope","k1 k2 k3 k4","k(\\d)",true,"v$1",3,8,new[]{0,2},"k1 v2 k3 v4");
        CheckPreview(window,"html-table","<table><tr><td>a a</td><td>a</td></tr></table>\n\na","a",false,"zz",0,0,mode=="live"?new[]{2,5}:new[]{1,3},"<table><tr><td>a zz</td><td>a</td></tr></table>\n\nzz");
        if(mode=="live")CheckPreview(window,"structure","# a\n\na\n\n- a","a",false,"b\\",0,0,new[]{1},"# a\n\nb\\\n\n- a");

        string cancelled=PreviewReplace(window,"a a","a",false,"b",0,0,null,false);
        Check("preview-cancel",cancelled=="a a","got=["+cancelled+"]");
        string none=PreviewReplace(window,"a a","a",false,"b",0,0,Only(),true);
        Check("preview-none",none=="a a","got=["+none+"]");
        string changed=PreviewReplace(window,"a a","a",false,"b",0,0,delegate{Source(window).Document.Insert(0,"z");},true);
        Check("preview-document-changed",changed=="za a","got=["+changed+"]");

        PreviewRequestCases(window);
        PreviewAfterDefinitionEdit(window);
        CountAfterLanguageChange(window);

        ReplacePreviewRow first=null,second=null;
        PreviewReplace(window,"one\nleft key right\nlast key","key",false,"door",0,0,delegate(ReplacePreviewWindow dialog){
            var rows=(IReplacePreviewSource)RequireFieldOf(dialog,"source").GetValue(dialog);first=rows.Row(0);second=rows.Row(1);
        },false);
        Check("preview-row",first!=null&&first.Line==2&&first.Lead=="left "&&first.Before=="key"&&first.After=="door"&&first.Tail==" right"&&second.Line==3&&second.Lead=="last "&&second.Tail=="",
            first==null?"none":first.Line+"|"+first.Lead+"|"+first.Before+"|"+first.After+"|"+first.Tail+" / "+second.Line+"|"+second.Lead+"|"+second.Tail);

        var other=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        try{
            other.Show();Pump();Invoke(other,"EnsureSearchBuilt");
            Invoke(window,"SetReplacePreview",true);
            bool shared=Field<bool>(window,"replacePreview")&&Field<CheckBox>(other,"replacePreviewBox").IsChecked==true;
            var preferences=(ViewPreferences)Invoke(window,"WindowPreferences");
            string xml=preferences.Serialize();
            Invoke(window,"SetReplacePreview",false);
            Check("preview-option-shared",shared&&Field<CheckBox>(other,"replacePreviewBox").IsChecked==false,"shared="+shared);
            string file=Path.Combine(Path.GetTempPath(),"replace-preview-"+Guid.NewGuid().ToString("N")+".xml");
            File.WriteAllText(file,xml,new UTF8Encoding(false));
            bool saved=ViewPreferences.Load(file).ReplacePreview;
            File.WriteAllText(file,xml.Replace(" replacePreview=\"true\"",""),new UTF8Encoding(false));
            bool old=ViewPreferences.Load(file).ReplacePreview;
            File.Delete(file);
            Check("preview-option-persisted",saved&&!old&&preferences.Copy().ReplacePreview,"saved="+saved+" old="+old);
        }finally{CloseWindow(other);}
    }
    // The background reference scan (250 ms) runs while the preview is open; it must not void the previewed matches.
    static void PreviewAfterDefinitionEdit(MainWindow window){
        const string head="foo [a][id]\n\n[id]: https://e.com/a\n[^1]: note\n\n";
        foreach(int size in new[]{5000,40000})foreach(string typedAfter in new[]{"[^1]: note","[id]: https://e.com/a"}){
            string name="preview-kept-after-typing-in-"+(typedAfter[1]=='^'?"footnote":"reference")+"-definition-"+size;
            var text=new StringBuilder(head);
            while(text.Length<size)text.Append("filler line\n");
            string seed=text.ToString(),notice="";int shown=0;
            Open(window,seed,true);Query(window,"foo",false,true);bool ready=WaitForCount(window);Replacement(window,"bar");
            Invoke(window,"SetReplacePreview",true);RequireField("statusNotice").SetValue(window,null);
            window.ReplacePreviewDialog=delegate(ReplacePreviewWindow dialog){shown++;Pump(600);return true;};
            try{
                int at=seed.IndexOf(typedAfter,StringComparison.Ordinal)+typedAfter.Length;
                Source(window).Document.Insert(at,"가");
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                bool stale=session!=null&&session.CurrentReferenceDestinations()==null;
                RequireField("replacePress").SetValue(window,true);
                Invoke(window,"ReplaceAll");
                var watch=Stopwatch.StartNew();
                while(shown==0&&watch.ElapsedMilliseconds<15000)Pump(50);
                Pump(50);Invoke(window,"FlushDocumentChanges");
                notice=Field<string>(window,"statusNotice")??"";
                string expected=seed.Insert(at,"가").Replace("foo","bar"),got=DocText(window);
                Check(name,ready&&stale&&shown==1&&got==expected,
                    "ready="+ready+" reference index stale="+stale+" shown="+shown+" replaced="+(got==expected)+" notice=["+notice+"] start=["+Short(got)+"]");
            }finally{window.ReplacePreviewDialog=null;Invoke(window,"SetReplacePreview",false);}
        }
    }
    static void CountAfterLanguageChange(MainWindow window){
        FieldInfo language=RequireField("language");object previous=language.GetValue(window);
        try{
            foreach(int size in new[]{0,40000}){
                var text=new StringBuilder("a a a\n");
                while(text.Length<size)text.Append("filler\n");
                Open(window,text.ToString(),false);Query(window,"a",false,true);bool ready=WaitForCount(window);
                Find(window);Find(window);
                string before=CountText(window),seen="";bool kept=true;
                foreach(string code in new[]{"en","ja","ko"}){
                    language.SetValue(window,code);Invoke(window,"ApplyLanguage");
                    string now=CountText(window);kept&=now==before;seen+=" "+code+"="+now;
                }
                Check("match-count-kept-after-language-change-"+(size==0?"small":"large"),ready&&before=="2 / 3"&&kept,"ready="+ready+" before="+before+seen);
            }
        }finally{language.SetValue(window,previous);Invoke(window,"ApplyLanguage");Pump();}
    }
    static void PreviewRequestCases(MainWindow window){
        int shown=0;
        window.ReplacePreviewDialog=delegate(ReplacePreviewWindow dialog){shown++;return true;};
        try{
            var large=new StringBuilder();
            for(int i=0;i<4000;i++)large.Append("line foo ").Append(i).Append('\n');
            string seed=large.ToString();
            foreach(bool preview in new[]{true,false}){
                Open(window,seed,true);Query(window,"(foo)",true,true);bool ready=WaitForCount(window);Replacement(window,"$1!");
                Invoke(window,"SetReplacePreview",preview);shown=0;
                Invoke(window,"ReplaceAll");
                bool pending=Field<object>(window,"replaceExpansion")!=null;
                Invoke(window,"SetReplacePreview",!preview);
                WaitForExpansion(window);Pump(50);Invoke(window,"FlushDocumentChanges");
                Check("preview-choice-kept-while-expanding-"+preview,ready&&pending&&shown==(preview?1:0)&&DocText(window)==seed.Replace("foo","foo!"),"ready="+ready+" pending="+pending+" shown="+shown);
            }
            Invoke(window,"SetReplacePreview",true);
            Open(window,"a a",true);Query(window,"a",false,true);Replacement(window,"b");shown=0;
            window.ReplacePreviewOwnerAway=true;
            Invoke(window,"ReplaceAll");Pump(50);
            bool away=shown==0&&DocText(window)=="a a";
            window.ReplacePreviewOwnerAway=false;
            Invoke(window,"OnActivated",EventArgs.Empty);Pump(50);Invoke(window,"FlushDocumentChanges");
            bool returned=shown==1&&DocText(window)=="b b";
            Invoke(window,"OnActivated",EventArgs.Empty);Pump(50);
            Check("preview-waits-until-its-window-is-active",away&&returned&&shown==1,"away="+away+" returned="+returned+" shown="+shown+" got=["+DocText(window)+"]");
            Open(window,"a a",true);Query(window,"a",false,true);Replacement(window,"b");shown=0;
            Invoke(window,"ReplaceAll");
            RequireField("tabSelectionIntent").SetValue(window,Field<int>(window,"tabSelectionIntent")+1);
            Pump(50);
            Check("preview-dropped-after-tab-intent",shown==0&&DocText(window)=="a a","shown="+shown);
            var confirm=window.ReplacePreviewDialog;
            window.ReplacePreviewDialog=delegate(ReplacePreviewWindow dialog){shown++;return false;};
            Open(window,"a a",true);Query(window,"a",false,true);Replacement(window,"b");shown=0;
            Invoke(window,"ReplaceAll");Invoke(window,"ReplaceAll");Pump(50);
            Check("preview-asked-twice-opens-once",shown==1&&DocText(window)=="a a","shown="+shown+" got=["+DocText(window)+"]");
            window.ReplacePreviewDialog=confirm;
            Open(window,"a a",true);Query(window,"a",false,true);Replacement(window,"b");
            var source=Source(window);bool open=true;shown=0;
            source.NativeCompositionOverride=delegate{return open;};
            try{
                source.SimulateImeComposition();
                Invoke(window,"ReplaceAll");source.SimulateImeTimeout();Pump(50);
                bool waited=shown==0&&DocText(window)=="a a";
                source.Document.Insert(3," a");
                open=false;source.SimulateImeTimeout();Pump(100);Invoke(window,"FlushDocumentChanges");
                Check("preview-waits-for-body-composition",waited&&shown==1&&DocText(window)=="b b b","waited="+waited+" shown="+shown+" got=["+DocText(window)+"]");
            }finally{source.NativeCompositionOverride=null;source.ResetCompositionSimulation();}
            Invoke(window,"SetReplacePreview",false);
            foreach(string command in new[]{"ReplaceAll","ReplaceOne"}){
                Open(window,"a a",true);Query(window,"a",false,true);Replacement(window,"b");
                source=Source(window);open=true;
                source.NativeCompositionOverride=delegate{return open;};
                try{
                    source.SimulateImeComposition();
                    Invoke(window,command);source.SimulateImeTimeout();Pump(50);
                    bool waited=DocText(window)=="a a";
                    open=false;source.SimulateImeTimeout();Pump(100);Invoke(window,"FlushDocumentChanges");
                    string wanted=command=="ReplaceAll"?"b b":"b a";
                    Check("replace-waits-for-body-composition-"+command,waited&&DocText(window)==wanted,"waited="+waited+" got=["+DocText(window)+"]");
                }finally{source.NativeCompositionOverride=null;source.ResetCompositionSimulation();}
            }
            Invoke(window,"SetReplacePreview",true);
            foreach(string field in new[]{"query","replacement"}){
                Open(window,"xa xa",true);Query(window,field=="query"?"x":"xa",false,true);Replacement(window,field=="query"?"b":"");
                shown=0;
                var box=Field<TextBox>(window,field);box.CaretIndex=box.Text.Length;
                Invoke(window,"ChangeSearchComposition",box,field=="query"?"a":"b",true);
                Invoke(window,"ReplaceAll");
                bool deferred=shown==0;
                box.Text=field=="query"?"xa":"b";Pump(100);Invoke(window,"FlushDocumentChanges");
                Check("preview-settles-"+field+"-composition",deferred&&shown==1&&DocText(window)=="b b","deferred="+deferred+" shown="+shown+" got=["+DocText(window)+"]");
            }
        }finally{window.ReplacePreviewDialog=null;Invoke(window,"SetReplacePreview",false);}
    }
    sealed class PreviewFixture : IReplacePreviewSource {
        internal int Rows,Reads;
        public int Count {get{return Rows;}}
        public bool IsBlocked(int index){return index==4;}
        public ReplacePreviewRow Row(int index){
            Reads++;
            string[] leads={"그날 밤 ","","“","아주 긴 문단의 앞부분이 이렇게 한참 이어지다가 마침내 ","[","끝에서 "};
            string[] tails={"은 창가에 앉아 있었다.","은 아무 말도 하지 않았다.",", 거기 있어?”","을 부르는 소리가 들렸고 그 뒤로도 문장은 한참 더 길게 이어졌다.","](https://example.org)",""};
            int k=index%6;
            return new ReplacePreviewRow {Line=index*7+3,Lead=leads[k],Before=k==3?"민준\r\n":"민준",After=k==5?"":k==3?"서준\r\n":"서준",Tail=tails[k]};
        }
    }
    static void PreviewWindowCases(MainWindow window){
        var fixture=new PreviewFixture {Rows=200000};
        var clock=Stopwatch.StartNew();
        var dialog=new ReplacePreviewWindow(window,fixture,delegate(string key){return (string)Invoke(window,"T",key);},"Malgun Gothic",false);
        try{
            dialog.Show();Pump();long opened=clock.ElapsedMilliseconds;
            Check("preview-window-lazy-rows",fixture.Reads<200&&dialog.SelectedCount==199999,"reads="+fixture.Reads+" selected="+dialog.SelectedCount+" ms="+opened);
            dialog.ProbeToggle(0);dialog.ProbeToggle(4);
            bool mixed=!dialog.Selected[0]&&!dialog.Selected[4]&&dialog.SelectedCount==199998&&dialog.ProbeSelectAllBox.IsChecked==null;
            dialog.ProbeToggleAll();bool full=dialog.SelectedCount==199999&&dialog.Selected[0]&&!dialog.Selected[4]&&dialog.ProbeSelectAllBox.IsChecked==true;
            dialog.ProbeToggleAll();bool empty=dialog.SelectedCount==0&&!dialog.ProbePrimary.IsEnabled&&dialog.ProbeSelectAllBox.IsChecked==false;
            Check("preview-window-selection",mixed&&full&&empty,"mixed="+mixed+" full="+full+" empty="+empty);
            var box=dialog.ProbeSelectAllBox;
            foreach(Key key in new[]{Key.OemPlus,Key.Add})box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(box),0,key){RoutedEvent=Keyboard.KeyDownEvent});
            bool plus=box.IsChecked==false&&dialog.SelectedCount==0;
            dialog.ProbeToggleAll();
            foreach(Key key in new[]{Key.OemMinus,Key.Subtract})box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(box),0,key){RoutedEvent=Keyboard.KeyDownEvent});
            Check("preview-window-plus-minus-keys",plus&&box.IsChecked==true&&dialog.SelectedCount==199999,"plus="+plus+" checked="+box.IsChecked+" selected="+dialog.SelectedCount);
            dialog.ProbeToggleAll();
            dialog.ProbeToggleAll();dialog.ProbeToggle(1);Pump();
            string shots=Environment.GetEnvironmentVariable("MDNOTE_V291_SHOTS");
            if(!String.IsNullOrEmpty(shots)&&mode=="live"){
                Directory.CreateDirectory(shots);
                foreach(bool night in new bool[]{false,true}){
                    window.ProbeSetDark(night);Pump(100);
                    dialog.Width=960;Pump(50);V290Probe.SaveVisualPng((FrameworkElement)dialog.Content,Path.Combine(shots,"preview-"+(night?"dark":"light")+".png"));
                    dialog.Width=640;Pump(50);V290Probe.SaveVisualPng((FrameworkElement)dialog.Content,Path.Combine(shots,"preview-narrow-"+(night?"dark":"light")+".png"));
                }
                window.ProbeSetDark(false);
                V290Probe.SaveVisualPng(Field<Border>(window,"searchHost"),Path.Combine(shots,"replace-bar-light.png"));
            }
        }finally{dialog.Close();Pump();}
    }
    static FieldInfo RequireFieldOf(object owner,string name){
        FieldInfo field=owner.GetType().GetField(name,Members);
        if(field==null)throw new MissingFieldException(owner.GetType().Name,name);
        return field;
    }

    // ---------------------------------------------------------------- the window's own search bar
    static void Open(MainWindow window,string document,bool replace){
        try{Invoke(window,"CloseSearch");}catch(Exception){}
        Pump();
        Invoke(window,"EnsureSearchBuilt");
        CheckBox regexBox=RegexBox(window);if(regexBox.IsChecked==true)regexBox.IsChecked=false;
        window.SetText(document);window.SetMode(true);Pump();window.UpdateLayout();
        Invoke(window,"FlushDocumentChanges");Pump();
        Source(window).Select(0,0);
        Invoke(window,replace?"ShowReplace":"ShowSearch");Pump();
        QueryBox(window).Text="";Replacement(window,"");
    }
    static void Query(MainWindow window,string pattern,bool regex,bool caseOn){
        CheckBox caseBox=Field<CheckBox>(window,"matchCase"),regexBox=RegexBox(window);
        if(caseBox.IsChecked!=caseOn)caseBox.IsChecked=caseOn;
        if(regexBox.IsChecked!=regex)regexBox.IsChecked=regex;
        TextBox box=QueryBox(window);
        if(box.Text==pattern)box.Text="\u0001";
        box.Text=pattern;box.CaretIndex=box.Text.Length;Pump();
    }
    static void Replacement(MainWindow window,string value){TextBox box=Field<TextBox>(window,"replacement");box.Text=value;box.CaretIndex=box.Text.Length;}
    static void Release(Button button,bool inside){
        button.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=UIElement.LostMouseCaptureEvent});
        if(inside)button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }
    static void Find(MainWindow window){Invoke(window,"FindNext",false);Pump();}
    static CheckBox RegexBox(MainWindow window){return Field<CheckBox>(window,"matchRegex");}
    static TextBox QueryBox(MainWindow window){return Field<TextBox>(window,"query");}
    static string CountText(MainWindow window){return Field<TextBlock>(window,"matchCount").Text;}
    static int Count(MainWindow window){
        string text=CountText(window);int at=text.IndexOf(" / ",StringComparison.Ordinal);int value;
        return at>=0&&Int32.TryParse(text.Substring(at+3),out value)?value:-1;
    }
    // The large search answers from a background scan: the count reads "searching" until it lands.
    static bool WaitForCount(MainWindow window){
        var watch=Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<15000){
            Pump(100);
            if(Count(window)>=0)return true;
        }
        return false;
    }
    static bool WaitForExpansion(MainWindow window){
        var watch=Stopwatch.StartNew();
        while(Field<object>(window,"replaceExpansion")!=null&&watch.ElapsedMilliseconds<15000)Pump(50);
        return Field<object>(window,"replaceExpansion")==null;
    }
    static string Selected(MainWindow window){return Source(window).SelectedText;}
    static string DocText(MainWindow window){SourceEditor source=Source(window);return source==null||source.Document==null?"":source.Document.Text;}
    static SourceEditor Source(MainWindow window){return Field<SourceEditor>(window,"source");}
    static string Short(string value){return value.Length<=60?value:value.Substring(0,60)+"...";}
    static string Flat(string value){if(value==null)return "";string text=value.Replace("\r","").Replace("\n"," < ");return text.Length<=500?text:text.Substring(0,500)+"...";}

    // ---------------------------------------------------------------- report and reflection
    static void Check(string name,bool ok,string detail){
        checks++;
        if(!ok)all=false;
        lines.Add((ok?"PASS ":"FAIL ")+mode+" "+name+(ok&&detail.Length>60?"":": "+detail.Replace("\r","\\r").Replace("\n","\\n")));
    }
    static void Fail(string name,string detail){checks++;all=false;lines.Add("FAIL "+name+": "+detail);}
    static void Pump(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));}
    static void Pump(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);Pump();
    }
    static string MatchesText(Rx.Regex regex,string text){
        if(regex==null)return "null";
        var found=new List<string>();
        for(Rx.Match match=regex.Match(text);match.Success;match=match.NextMatch())found.Add(match.Index+":"+match.Length);
        return String.Join(",",found.ToArray());
    }
    static T FieldValue<T>(object target,string name){
        if(target==null)return default(T);
        FieldInfo field=target.GetType().GetField(name,Members);
        if(field!=null)return (T)field.GetValue(target);
        PropertyInfo prop=target.GetType().GetProperty(name,Members);
        return prop==null?default(T):(T)prop.GetValue(target,null);
    }
    static void RunG2aCases(MainWindow window){
        SourceEditor ed=Source(window);
        MarkdownLivePreview.Session session=Field<MarkdownLivePreview.Session>(window,"livePreview");
        // S#7: shrinking regex replace must not overflow int capacity from template length
        if(mode=="live"){
            string groupName="g"+new String('x',61);
            var repl=new StringBuilder(64*140);
            string token="${"+groupName+"}";
            for(int i=0;i<140;i++)repl.Append(token);
            string s7Doc=new String('a',250000);
            Open(window,s7Doc,true);
            Query(window,"a(?<"+groupName+">b)?",true,true);WaitForCount(window);
            Replacement(window,repl.ToString());
            Invoke(window,"ReplaceAll");WaitForExpansion(window);Invoke(window,"FlushDocumentChanges");
            Check("s7-shrinking-regex-overflow",DocText(window).Length==0,"len="+DocText(window).Length);
            Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s7-shrinking-regex-undo",DocText(window).Length==250000,"len="+DocText(window).Length);
            // Regression: CRLF interior insert on >20000-char line must not bypass StructureGate
            string crlfDoc=new String('a',21000)+"\r\ncode\r\n```";
            Open(window,crlfDoc,true);
            bool crlfBlocked=session!=null&&session.StructureGate(21001,0,"```");
            Check("s7-long-crlf-gate",crlfBlocked,"blocked="+crlfBlocked);
            // Regression: mixed table row + standalone long line coalesces fast while escaping pipes in cell
            string mixedHead="| a | b |\n| --- | --- |\n| c | d |\n\n";
            string mixedExpectedHead="| x\\|y | b |\n| --- | --- |\n| c | d |\n\n";
            string mixedDoc=mixedHead+new String('a',30000);
            Open(window,mixedDoc,true);
            Query(window,"a",false,true);WaitForCount(window);
            Replacement(window,"x|y");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string mixedAfter=DocText(window);
            bool mixedOk=mixedAfter.StartsWith(mixedExpectedHead,StringComparison.Ordinal)&&mixedAfter.EndsWith("x|yx|y",StringComparison.Ordinal)&&mixedAfter.Length==mixedExpectedHead.Length+90000;
            Check("s7-mixed-table-and-long-line",mixedOk,"len="+mixedAfter.Length+" head=["+Short(mixedAfter).Replace("\n","\\n")+"]");
            // Regression: replacing ',' with '\n' on a scrolled long line preserves top visible line anchor
            var scrollDoc=new StringBuilder();
            for(int li=0;li<40;li++)scrollDoc.Append("head ").Append(li).Append('\n');
            for(int ci=0;ci<2000;ci++)scrollDoc.Append(ci==0?"z":",z");
            Open(window,scrollDoc.ToString(),true);
            ed.ScrollToLine(41);Pump();
            Query(window,",",false,true);
            Replacement(window,"\n");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            int firstVisAfter=ed.GetFirstVisibleLineIndex()+1;
            Check("s7-long-line-newline-view",ed.Document.LineCount==2040&&firstVisAfter<=45,"lines="+ed.Document.LineCount+" topLine="+firstVisAfter);
        }
        // S#12: zero-width replace must not touch structural rows (fence, front-matter delimiter, folded math)
        string s12Doc="---\ntitle: t\n---\n```md\ncode\n```\n$$\nx+1\n$$\nbody\n";
        Open(window,s12Doc,true);
        ed.Select(s12Doc.IndexOf("body",StringComparison.Ordinal),0);Pump();
        Query(window,"^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string s12Start=DocText(window);
        Check("s12-zero-width-start",!s12Start.Contains("X---")&&!s12Start.Contains("X```")&&!s12Start.Contains("X$$")&&!s12Start.Contains("Xx+1")&&s12Start.Contains("Xbody"),"text=["+s12Start.Replace("\n","|")+"]");
        Open(window,s12Doc,true);
        ed.Select(s12Doc.IndexOf("body",StringComparison.Ordinal),0);Pump();
        Query(window,"$",true,true);Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string s12End=DocText(window);
        Check("s12-zero-width-end",!s12End.Contains("---Y")&&!s12End.Contains("```mdY")&&!s12End.Contains("```Y")&&!s12End.Contains("$$Y")&&!s12End.Contains("x+1Y")&&s12End.Contains("bodyY"),"text=["+s12End.Replace("\n","|")+"]");
        // S#13 = K5: HtmlTableOpen tracks multiline comments via TableCloseScanner
        Open(window,"<table>\n<!--\n</table>\n-->\n<tr><td>cell</td></tr>\n</table>\n# After\n",false);
        var tLine5=ed.Document.GetLineByNumber(5);
        var tLine7=ed.Document.GetLineByNumber(7);
        object tInfo5=session==null?null:session.Info(tLine5);
        object tInfo7=session==null?null:session.Info(tLine7);
        int htmlBefore5=tInfo5==null?-1:FieldValue<int>(FieldValue<object>(tInfo5,"Before"),"HtmlTable");
        int htmlBefore7=tInfo7==null?-1:FieldValue<int>(FieldValue<object>(tInfo7,"Before"),"HtmlTable");
        Check("s13-html-table-comment",htmlBefore5>0&&htmlBefore7==0,"before5="+htmlBefore5+" before7="+htmlBefore7);
        // S#14: edit under loading keeps searchTextPending and defers cheap refresh
        Open(window,"- first\n- second",false);
        Query(window,"first",false,true);
        RequireField("loading").SetValue(window,true);
        try{ed.Document.Replace(2,0,"x");}
        finally{RequireField("loading").SetValue(window,false);}
        bool s14Pending=Field<bool>(window,"searchTextPending");
        bool s14Sync=(bool)Invoke(window,"RefreshSearchCore","cheap");
        Check("s14-loading-edit-defers",s14Pending&&!s14Sync,"pending="+s14Pending+" sync="+s14Sync);
        Pump(300);
        // N3: replacing last/first char of a bold span with empty text keeps the pair
        Open(window,"**ab**",true);
        Query(window,"b",false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("n3-replace-last-bold-char",DocText(window)=="**a**","got=["+DocText(window)+"]");
        Open(window,"**ab**",true);
        Query(window,"a",false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("n3-replace-first-bold-char",DocText(window)=="**b**","got=["+DocText(window)+"]");
        // N6: GoToLineNumber onto a hidden row must not succeed on another line
        Open(window,"| h | i |\n| --- | --- |\n| x | y |\n\n```js\na\n```\n",false);
        ed.Select(0,0);Pump();
        bool n6Delim=(bool)Invoke(window,"GoToLineNumber",2);
        int n6Caret=(int)Invoke(window,"CaretLineNumber");
        bool n6BasicOk=true;
        if(mode=="basic"){
            bool n6Fence=(bool)Invoke(window,"GoToLineNumber",5);
            int n6FenceCaret=(int)Invoke(window,"CaretLineNumber");
            n6BasicOk=!n6Fence&&n6FenceCaret==1;
        }
        Check("n6-goto-hidden-row",!n6Delim&&n6Caret==1&&n6BasicOk,"delim="+n6Delim+" caret="+n6Caret+" basicOk="+n6BasicOk);
        // N9: raw LF view & visible text handle ^ and $ in CR-only text
        Open(window,"ab\rcd\ref",true);
        Query(window,"^",true,true);
        int n9CaretCount=Count(window);
        Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string n9CaretDoc=DocText(window);
        Open(window,"ab\rcd\ref",true);
        Query(window,"$",true,true);
        int n9DollarCount=Count(window);
        Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string n9DollarDoc=DocText(window);
        Check("n9-searchregex-cr",n9CaretCount==3&&n9DollarCount==3&&n9CaretDoc=="Xab\rXcd\rXef"&&n9DollarDoc=="abY\rcdY\refY","caretCount="+n9CaretCount+" dollarCount="+n9DollarCount+" caretDoc=["+n9CaretDoc.Replace("\r","\\r")+"] dollarDoc=["+n9DollarDoc.Replace("\r","\\r")+"]");
        // K3: WordAtPoint when scrolled past View.ActualHeight
        var wordDoc=new StringBuilder();
        for(int i=0;i<200;i++)wordDoc.Append("word").Append(i).Append('\n');
        Open(window,wordDoc.ToString(),false);
        ICSharpCode.AvalonEdit.Rendering.TextView view=ed.TextArea.TextView;
        ed.ScrollToLine(150);Pump();view.EnsureVisualLines();
        var vline=view.GetVisualLine(150);
        int ws=0,we=0;
        bool gotWord=false;
        string picked="";
        if(vline!=null&&session!=null){
            double yInView=vline.VisualTop-view.VerticalOffset+2;
            gotWord=session.WordAtPoint(new Point(8,yInView),out ws,out we);
            if(gotWord&&ws>=0&&we<=ed.Document.TextLength&&we>=ws)picked=ed.Document.GetText(ws,we-ws);
        }
        Check("k3-word-at-point-scrolled",gotWord&&picked=="word149"&&view.VerticalOffset>view.ActualHeight,"scroll="+view.VerticalOffset+" actualH="+view.ActualHeight+" got="+gotWord+" picked=["+picked+"]");
        var wrapFindDoc=new StringBuilder();
        for(int i=0;i<100;i++)wrapFindDoc.Append("short line ").Append(i).Append('\n');
        for(int i=0;i<350;i++)wrapFindDoc.Append("long wrapped paragraph filler words ");
        wrapFindDoc.Append("UNIQUE_WRAP_TAIL\n");
        Open(window,wrapFindDoc.ToString(),false);
        Query(window,"UNIQUE_WRAP_TAIL",false,true);
        Find(window);Pump(120);
        bool wrapVisible=(bool)typeof(MainWindow).GetMethod("CaretRowOnScreen",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{ed});
        Check("r1-wrapped-paragraph-find-visible",wrapVisible&&ed.SelectedText=="UNIQUE_WRAP_TAIL","visible="+wrapVisible+" sel=["+ed.SelectedText+"] voff="+view.VerticalOffset);
        var tableWrapDoc=new StringBuilder("| ColA | ColB |\n| --- | --- |\n| TARGET_FIND | cell |\n\n");
        for(int i=0;i<40;i++)tableWrapDoc.Append("filler line ").Append(i).Append('\n');
        for(int i=0;i<300;i++)tableWrapDoc.Append("wrapped paragraph body text words ");
        tableWrapDoc.Append("TARGET_FIND\n");
        Open(window,tableWrapDoc.ToString(),false);
        Query(window,"TARGET_FIND",false,true);
        Find(window);Pump(120);
        Find(window);Pump(120);
        bool tableWrapVisible=(bool)typeof(MainWindow).GetMethod("CaretRowOnScreen",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{ed});
        Check("r2-table-to-wrapped-paragraph-find-visible",tableWrapVisible&&ed.SelectedText=="TARGET_FIND"&&ed.CaretOffset>1000,
            "visible="+tableWrapVisible+" caret="+ed.CaretOffset+" voff="+view.VerticalOffset);
        // K4-live: backtick fence with backtick in info string is not a fence; tilde with backticks still is
        Open(window,"```foo``` bar\nplain\n",false);
        object k4Info1=session==null?null:session.Info(ed.Document.GetLineByNumber(1));
        object k4Info2=session==null?null:session.Info(ed.Document.GetLineByNumber(2));
        Open(window,"~~~foo```bar\ncode\n~~~\n",false);
        object k4Tilde1=session==null?null:session.Info(ed.Document.GetLineByNumber(1));
        object k4Tilde2=session==null?null:session.Info(ed.Document.GetLineByNumber(2));
        bool btFence=FieldValue<bool>(k4Info1,"FenceLine");
        char btBefore=FieldValue<char>(FieldValue<object>(k4Info2,"Before"),"Fence");
        bool tildeFence=FieldValue<bool>(k4Tilde1,"FenceLine");
        char tildeBefore=FieldValue<char>(FieldValue<object>(k4Tilde2,"Before"),"Fence");
        Check("k4-backtick-info-fence",k4Info1!=null&&k4Info2!=null&&!btFence&&btBefore=='\0'&&k4Tilde1!=null&&k4Tilde2!=null&&tildeFence&&tildeBefore=='~',"bt="+btFence+" tilde="+tildeFence);
        // K15-live: MultiCellDelete + HiddenMarkerDelete single FenceSelectionDelete pass without clipboard
        Open(window,"```\na\nb\n```\n",false);
        ed.Select(4,2);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();Invoke(window,"FlushDocumentChanges");
        FieldInfo lastFenceField=typeof(MarkdownLivePreview.Session).GetField("lastFenceCheckedEvent",Members);
        object leftoverFence=session==null||lastFenceField==null?null:lastFenceField.GetValue(session);
        Check("k15-fence-delete-state",DocText(window)=="```\nb\n```\n"&&leftoverFence==null,"text=["+DocText(window).Replace("\n","|")+"] leftover="+(leftoverFence!=null));
        if(mode=="basic"){
            Open(window,"Title\n```\nX=\n```\nEnd",false);
            ed.Select(5,6);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r16-fence-delete-merge",DocText(window)=="Title=\nEnd","text=["+DocText(window).Replace("\n","|")+"]");
            Open(window,"Title\n```\nX===\n```",false);
            ed.Select(6,5);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r16-fence-delete-guard-equals",DocText(window)=="Title\n\n===","text=["+DocText(window).Replace("\n","|")+"]");
        }
        var fb16OutlineStyle=(System.Windows.Style)Invoke(window,"OutlineHeadingRowStyle");
        var fb16Parent=new System.Windows.Controls.TreeViewItem { Style=fb16OutlineStyle };
        var fb16Child=new System.Windows.Controls.TreeViewItem { Style=fb16OutlineStyle };
        fb16Parent.Items.Add(fb16Child);
        fb16Parent.SetValue(OutlineHighlight.IsCurrentProperty,true);
        Check("fb18r16-outline-child-weight",fb16Parent.FontWeight==System.Windows.FontWeights.SemiBold&&fb16Child.FontWeight==System.Windows.FontWeights.Normal,"parent="+fb16Parent.FontWeight+" child="+fb16Child.FontWeight);
        // K18: PreviewKeyDown triggers LinkModifierChanged
        Open(window,"[link](https://example.com)",false);
        bool k18Checked=false;
        bool k18Cleared=false;
        if(session!=null){
            FieldInfo hoverOffsetField=typeof(MarkdownLivePreview.Session).GetField("hoverOffset",Members);
            FieldInfo hoverCtrlField=typeof(MarkdownLivePreview.Session).GetField("hoverCtrl",Members);
            var sourceVisual=System.Windows.PresentationSource.FromVisual(ed);
            if(hoverOffsetField!=null&&hoverCtrlField!=null&&sourceVisual!=null){
                hoverOffsetField.SetValue(session,2);
                hoverCtrlField.SetValue(session,true);
                var keyArgs=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,sourceVisual,0,System.Windows.Input.Key.LeftCtrl);
                keyArgs.RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent;
                ed.RaiseEvent(keyArgs);Pump();
                k18Cleared=!(bool)hoverCtrlField.GetValue(session);
                hoverOffsetField.SetValue(session,-1);
                k18Checked=true;
            }
        }
        Check("k18-preview-key-down-link-cursor",k18Checked&&k18Cleared,"checked="+k18Checked+" cleared="+k18Cleared);
        // R6-#3 & R6-#4: empty ReplaceVisible crossing closer / nested outer span / attribute-less tags
        if(mode=="basic"){
            Open(window,"**foo** bar",true);
            Query(window,"oo ba",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-3-empty-cross-closer",DocText(window)=="**f**r","got=["+DocText(window)+"]");

            Open(window,"==foo **bar**==",true);
            Query(window,"foo bar",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-3-empty-nested-outer",DocText(window)=="","got=["+DocText(window)+"]");

            Open(window,"==**foo** bar==",true);
            Query(window,"foo bar",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-3-empty-nested-opener-start",DocText(window)=="","got=["+DocText(window)+"]");

            Open(window,"**<u>foo</u>**",true);
            Query(window,"foo",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-4-nested-u-empty",DocText(window)=="","got=["+DocText(window)+"]");

            Open(window,"<u>foo</u> bar",true);
            Query(window,"oo ba",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-4-u-cross-closer-empty",DocText(window)=="<u>f</u>r","got=["+DocText(window)+"]");

            Open(window,"<u>foo</u> bar",true);
            Query(window,"oo ba",false,true);Replacement(window,"Z");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r6-4-u-cross-closer-text",DocText(window)=="<u>fZ</u>r","got=["+DocText(window)+"]");
        }
        RunVisibleReplaceEdgeCases(window);
        // R6-#5: zero-width ^ / $ protects alert head, [TOC], standalone image, while image + visible text still allows ^/$
        string r6s5Doc="[TOC]\n> [!NOTE]\n> alert body\n![alt](img.png)\n![icon](a.png) text";
        Open(window,r6s5Doc,true);
        ed.Select(r6s5Doc.IndexOf("text",StringComparison.Ordinal),0);Pump();
        Query(window,"^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string r6s5Start=DocText(window);
        bool s5StartProtected=!r6s5Start.Contains("[!NOTE]X")&&!r6s5Start.Contains("X> [!NOTE]")&&!r6s5Start.Contains("X[TOC]")&&!r6s5Start.Contains("[TOC]X")&&!r6s5Start.Contains("X![alt]")&&!r6s5Start.Contains("![alt](img.png)X");
        bool s5StartApplied=mode=="basic"
            ?(r6s5Start.Contains("Xalert body")&&r6s5Start.Contains("![icon](a.png)X text"))
            :(r6s5Start.Contains("X> alert body")&&r6s5Start.Contains("X![icon](a.png) text"));
        Check("r6-5-zero-width-start",s5StartProtected&&s5StartApplied,"text=["+r6s5Start.Replace("\n","|")+"]");

        Open(window,r6s5Doc,true);
        ed.Select(r6s5Doc.IndexOf("text",StringComparison.Ordinal),0);Pump();
        Query(window,"$",true,true);Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string r6s5End=DocText(window);
        bool s5EndOk=!r6s5End.Contains("[!NOTE]Y")&&!r6s5End.Contains("[TOC]Y")&&!r6s5End.Contains("![alt](img.png)Y")&&r6s5End.Contains("alert bodyY")&&r6s5End.Contains("![icon](a.png) textY");
        Check("r6-5-zero-width-end",s5EndOk,"text=["+r6s5End.Replace("\n","|")+"]");

        const string codePath=@"`C:\Temp\|name`|B";
        const string codeSlash=@"`x\a`|B";
        foreach(bool detachedSource in mode=="live"?new[]{false,true}:new[]{false}){
            if(mode=="live"){
                CheckCellSearch(window,"first-open","SKUA|23","SKUA","","||23",false,detachedSource);
                CheckCellSearch(window,"last-open","SKUA|23","23","","SKUA||",true,detachedSource,expectedCaret:5);
                CheckCellSearch(window,"both-open","XX|YY","[XY]","","|||",true,detachedSource,true,expectedCaret:2);
                CheckCellSearch(window,"code-coalesced",codePath,"Te|mp","",codePath,true,detachedSource,true,2);
            }
            CheckCellSearch(window,"code-remove",codePath,"Temp","",codePath,true,detachedSource,false,1);
            CheckCellSearch(window,"code-reuse",codeSlash,"a","|",codeSlash,false,detachedSource,skipped:1);
        }

        // R7-#5: empty/any replacement inside a compact pipe-table cell keeps backslash parity before '|' (ReplaceOne & ReplaceAll, live & basic)
        const string r7TblCompact="| h | i |\n| --- | --- |\n| a\\b| c |";
        Open(window,r7TblCompact,true);
        Query(window,"b",false,true);Replacement(window,"");
        Invoke(window,"Find");Pump();Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-replace-one-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblCompact,true);
        Query(window,"b",false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-replace-all-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"| h | i |\n| --- | --- |\n| a\\bb| c |",true);
        Query(window,"b",false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-replace-all-double",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        if(mode=="basic"){
            // Note: `a\**b**` escapes the first `*` (CommonMark §2.4), so `**b**` is not a bold span there;
            // `a\x**b**` keeps `\` literal before `x` and `**b**` bold directly before `|`.
            const string r7TblStyled="| h | i |\n| --- | --- |\n| a\\x**b**| c |";
            Open(window,r7TblStyled,true);
            Query(window,"xb",false,true);Replacement(window,"");
            Invoke(window,"Find");Pump();Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r7-5-replace-one-styled-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

            Open(window,r7TblStyled,true);
            Query(window,"xb",false,true);Replacement(window,"");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r7-5-replace-all-styled-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");
        }

        // Compact cell ending in an escaped pipe (`| a\|| c |`): replacing the literal pipe with "", "X", or "|"
        // must neither leave an extra/missing backslash nor split columns (Basic searches visible `|`, Live searches raw `\|`).
        const string r7TblEscPipe="| h | i |\n| --- | --- |\n| a\\|| c |";
        string escPipeQuery=mode=="basic"?"|":"\\|";
        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"");
        Invoke(window,"Find");Pump();Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-one-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-all-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"X");
        Invoke(window,"Find");Pump();Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-one-text",DocText(window)=="| h | i |\n| --- | --- |\n| aX| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-all-text",DocText(window)=="| h | i |\n| --- | --- |\n| aX| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"|");
        Invoke(window,"Find");Pump();Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-one-pipe",DocText(window)=="| h | i |\n| --- | --- |\n| a\\|| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"|");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-replace-all-pipe",DocText(window)=="| h | i |\n| --- | --- |\n| a\\|| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        const string r7TblBsEscPipe="| h | i |\n| --- | --- |\n| a\\\\\\|| c |";
        Open(window,r7TblBsEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-after-bs-replace-all-empty",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,r7TblBsEscPipe,true);
        Query(window,escPipeQuery,false,true);Replacement(window,"|");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r7-5-esc-pipe-after-bs-replace-all-pipe",DocText(window)=="| h | i |\n| --- | --- |\n| a\\\\\\|| c |","got=["+DocText(window).Replace("\n","\\n")+"]");

        // R4-W3: inline multiline option (?-m) / (?m) / (?-m:...) and ^ in character class / escaped \^
        Open(window,"a\nb\nc",true);
        Query(window,"(?-m)^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-off-caret",DocText(window)=="Xa\nb\nc","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb\nc",true);
        Query(window,"(?-m)$",true,true);Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-off-dollar",DocText(window)=="a\nb\ncY","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\na\na",true);
        Query(window,"(?-m:^)a",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-scoped-caret",DocText(window)=="X\na\na","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\na\nc",true);
        Query(window,"(?-m:^a)|^c",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-scoped-restored",DocText(window)=="X\na\nX","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb\nc",true);
        Query(window,"(?-m)^b|(?m)^c",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-reenabled",DocText(window)=="a\nb\nX","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb\nc",true);
        Query(window,"(?:(?-m)^b)|^c",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-multiline-nested-group",DocText(window)=="a\nb\nX","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"x^y",true);
        Query(window,"[x^]",true,true);Replacement(window,"Z");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-caret-in-char-class",DocText(window)=="ZZy","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"aba",true);
        Query(window,"[^a]",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-caret-negated-char-class",DocText(window)=="aXa","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a^b\ncd",true);
        Query(window,"\\^",true,true);Replacement(window,"Z");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-escaped-caret",DocText(window)=="aZb\ncd","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\na\nb",true);
        Query(window,"(?x)(?-m:^a#)\n)|^b",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r4-w3-x-mode-comment-paren",DocText(window)=="X\na\nX","got=["+DocText(window).Replace("\n","\\n")+"]");

        // R8-W3 A: complete escapes (\c^, \xhh, \uhhhh, \0oo, \p{...}, \k<name>/\k'name')
        Open(window,"\u001ea\u001eb\n^c",true);
        Query(window,"\\c^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-ctrl-caret",DocText(window)=="XaXb\n^c","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a^b\nc",true);
        Query(window,"\\x5e",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-hex-caret",DocText(window)=="aXb\nc","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a^b\nc",true);
        Query(window,"\\u005e",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-unicode-caret",DocText(window)=="aXb\nc","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb\nc",true);
        Query(window,"\\012^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        // The basic surface never replaces across a line break (ReplaceVisible, as in 2.5.4): there the text stays.
        Check("r8-w3-escape-octal-caret",DocText(window)==(mode=="live"?"aXbXc":"a\nb\nc"),"got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"aB\ncd\neF",true);
        Query(window,"\\p{Lu}$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-unicode-prop",DocText(window)=="aX\ncd\neX","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"aa\naa\nbb",true);
        Query(window,"(?<g>a)\\k<g>$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-backref-angle",DocText(window)=="X\nX\nbb","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"aa\naa\nbb",true);
        Query(window,"(?<g>a)\\k'g'$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-escape-backref-quote",DocText(window)=="X\nX\nbb","got=["+DocText(window).Replace("\n","\\n")+"]");

        // R8-W3 B: character-class subtraction [a-z-[]a.]] and negated [^]...]
        Open(window,"a.b]z",true);
        Query(window,"[a-z-[]a.]]",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-class-subtraction",DocText(window)=="a.X]X","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a.b]z",true);
        Query(window,"[a-z-[^]a.]]",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-class-subtraction-negated",DocText(window)=="X.b]z","got=["+DocText(window).Replace("\n","\\n")+"]");

        // R8-W3 C: inline options (multi '-', '+', uppercase) and invalid option sequence
        Open(window,"\nb",true);
        Query(window,"(?-m-s)^.",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-options-multi-minus",DocText(window)=="\nb","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"\nb",true);
        Query(window,"(?-m+s)^.",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-options-plus-singleline",DocText(window)==(mode=="live"?"Xb":"\nb"),"got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb\nc",true);
        Query(window,"(?-M)^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r8-w3-options-uppercase-m",DocText(window)=="Xa\nb\nc","got=["+DocText(window).Replace("\n","\\n")+"]");

        Open(window,"a\nb",true);
        Query(window,"(?r)^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        object r8InvalidTip=QueryBox(window).ToolTip;
        Check("r8-w3-options-invalid-rejected",DocText(window)=="a\nb"&&r8InvalidTip!=null&&r8InvalidTip.ToString().Length>0,"got=["+DocText(window).Replace("\n","\\n")+"] tip="+r8InvalidTip);

        // R9-rootB: CRLF raw-LF-view match, selection, Replace All, and large CRLF timing cases
        Open(window,"abc\r\ndef",true);
        Query(window,"abc$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-abc-dollar",DocText(window)=="X\r\ndef","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"abc\r\ndef",true);
        Query(window,"a.*$",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-dot-star-no-cr",DocText(window)=="X\r\ndef","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"a\r\nb\r\nc",true);
        Query(window,"(?-m)^",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-multiline-off-caret",DocText(window)=="Xa\r\nb\r\nc","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"a\r\nb\r\nc",true);
        Query(window,"(?-m)$",true,true);Replacement(window,"Y");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-multiline-off-dollar",DocText(window)=="a\r\nb\r\ncY","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"a\r\na\r\nc",true);
        Query(window,"(?-m:^a)|^c",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-multiline-scoped",DocText(window)=="X\r\na\r\nX","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"a\r\nax",true);
        Query(window,"[-[a].",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-leading-hyphen-class",DocText(window)=="a\r\nX","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        Open(window,"0a3\r\n5b",true);
        Query(window,"[\\d-[0-2]].",true,true);Replacement(window,"X");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-crlf-shorthand-subtraction",DocText(window)=="0a3\r\nX","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

        if(mode=="live"){
            Open(window,"a\r\nb",true);
            Query(window,"\\s",true,true);
            Find(window);
            Check("r9-crlf-ws-selects-whole-crlf",Selected(window)=="\r\n","selected=["+Selected(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
            Replacement(window,"_");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r9-crlf-ws-replace-no-orphan",DocText(window)=="a_b","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\na",true);
            Query(window,"[^a]",true,true);
            Find(window);
            Check("r9-crlf-not-a-selects-whole-crlf",Selected(window)=="\r\n","selected=["+Selected(window).Replace("\r","\\r").Replace("\n","\\n")+"]");
            Replacement(window,"_");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r9-crlf-not-a-replace-no-orphan",DocText(window)=="a_a","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb",true);
            Query(window,"(?s).",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r9-crlf-singleline-dot",DocText(window)=="XXX","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb",true);
            Query(window,"(?s)a.b",true,true);Replacement(window,"X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r9-crlf-singleline-span",DocText(window)=="X","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb",true);
            Query(window,"\\r",true,true);
            Check("r9-crlf-explicit-cr-no-match",Count(window)==0,"count="+Count(window));
        }

        // Large CRLF document (>32K): off-UI scan with line table (no per-char map), exact Find/ReplaceAll/Undo.
        var bigCrlf=new StringBuilder();
        for(int i=0;i<4000;i++)bigCrlf.Append("line ").Append(i).Append(" foo\r\n");
        string bigCrlfText=bigCrlf.ToString();
        Open(window,bigCrlfText,true);
        var crlfWatch=Stopwatch.StartNew();
        Query(window,"fo+$",true,true);
        bool crlfSettled=WaitForCount(window);
        crlfWatch.Stop();
        MainWindow.SearchMap bigMap=Field<MainWindow.SearchMap>(window,"parallelSearchMap");
        bool lineTableOk=mode!="live"||(bigMap!=null&&bigMap.SourceOffsets==null&&bigMap.LineViewStarts!=null&&bigMap.LineViewStarts.Length==4002);
        Check("r9-large-crlf-count",crlfSettled&&Count(window)==4000&&lineTableOk&&crlfWatch.ElapsedMilliseconds<5000,"settled="+crlfSettled+" count="+Count(window)+" lineTableOk="+lineTableOk+" ms="+crlfWatch.ElapsedMilliseconds);
        Find(window);crlfSettled=WaitForCount(window);
        Check("r9-large-crlf-find",Selected(window)=="foo"&&Source(window).SelectionStart==bigCrlfText.IndexOf("foo",StringComparison.Ordinal),"selected=["+Selected(window)+"] at "+Source(window).SelectionStart);
        Replacement(window,"bar-$0");
        Invoke(window,"ReplaceAll");WaitForExpansion(window);Invoke(window,"FlushDocumentChanges");
        string crlfReplaced=DocText(window);
        Check("r9-large-crlf-replace-all",crlfReplaced.StartsWith("line 0 bar-foo\r\nline 1 bar-foo\r\n",StringComparison.Ordinal)&&crlfReplaced.Length==bigCrlfText.Length+4000*4,"len="+crlfReplaced.Length+" expected="+(bigCrlfText.Length+4000*4));
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("r9-large-crlf-undo",DocText(window)==bigCrlfText,"len="+DocText(window).Length+" expected="+bigCrlfText.Length);

        // R10 Finding 7: ReplaceOne shares full-match enumeration (\G anchors match ReplaceAll) and CRLF $0/${name} preservation.
        Open(window,"a b",true);
        Query(window,"\\G(\\w)|(b)",true,true);Replacement(window,"[$1|$2]");
        Find(window);Find(window);
        Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
        string replOneAnchor=DocText(window);
        Open(window,"a b",true);
        Query(window,"\\G(\\w)|(b)",true,true);Replacement(window,"[$1|$2]");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string replAllAnchor=DocText(window);
        Check("r10-replace-one-anchor-parity",replOneAnchor=="a [|b]"&&replAllAnchor=="[a|] [|b]","one=["+replOneAnchor+"] all=["+replAllAnchor+"]");

        if(mode=="live"){
            Open(window,"a\r\nb",true);
            Query(window,"a\\n",true,true);Replacement(window,"[$0]");
            Find(window);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r10-crlf-replace-one-dollar0",DocText(window)=="[a\r\n]b","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb\r\nc",true);
            Query(window,"(?<brk>\\n)",true,true);Replacement(window,"${brk}X");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("r10-crlf-replace-all-named-brk",DocText(window)=="a\r\nXb\r\nXc","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb",true);
            Query(window,"a\\n",true,true);Replacement(window,"[$+]");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r15-crlf-dollar-plus-nogroup",DocText(window)=="[a\r\n]b","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            Open(window,"a\r\nb",true);
            Query(window,"(a)|(b)",true,true);Replacement(window,"[$+]");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r15-crlf-dollar-plus-failed-last",DocText(window)=="[]\r\n[b]","got=["+DocText(window).Replace("\r","\\r").Replace("\n","\\n")+"]");

            // R10 Finding 8: toggling Live vs Basic while ReadOnly invalidates HideMarkers projection & search cache.
            Open(window,"[id]: https://example.com\n\nidref",false);
            window.SetMode(false);Pump();
            Query(window,"example",false,false);
            int readLiveCount=Count(window);
            Invoke(window,"SetLiveMode",false);Pump();
            int readBasicCount=Count(window);
            Invoke(window,"SetLiveMode",true);Pump();
            int readLiveBackCount=Count(window);
            window.SetMode(true);Pump();
            Check("r10-readonly-hidemarkers-key",readLiveCount==1&&readBasicCount==0&&readLiveBackCount==1,"live="+readLiveCount+" basic="+readBasicCount+" back="+readLiveBackCount);

            // R10 Low-B: CloseSearch clears all search caches to null; CreateTab/CloseTab drops oldDoc from every cache before refreshing for the new tab.
            Open(window,"a\r\nb",false);
            Query(window,"\\n",true,true);
            bool populatedBeforeClose=Field<object>(window,"rawLfDocument")!=null&&Field<string>(window,"rawLfText")!=null&&Field<object>(window,"searchCacheSource")!=null;
            Invoke(window,"CloseSearch");Pump();
            bool clearedAfterClose=Field<object>(window,"rawLfDocument")==null&&Field<string>(window,"rawLfText")==null&&Field<object>(window,"searchCacheSource")==null&&Field<object>(window,"protectedActiveDoc")==null;
            Open(window,"a\r\nb",false);
            Query(window,"\\n",true,true);
            var oldTabDoc=Source(window).Document;
            bool populatedBeforeTab=Object.ReferenceEquals(Field<object>(window,"rawLfDocument"),oldTabDoc)&&Object.ReferenceEquals(Field<object>(window,"searchCacheSource"),oldTabDoc);
            RequireField("saved").SetValue(window,typeof(MainWindow).GetProperty("text",Members).GetValue(window,null));
            RequireField("savedTextMode").SetValue(window,typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null));
            RequireField("savedBaseline").SetValue(window,null);
            RequireField("sourceSnapshotDirty").SetValue(window,false);
            RequireField("recoveredDocument").SetValue(window,false);
            Invoke(window,"CreateTab");Pump();
            var newTabDoc=Source(window).Document;
            bool releasedOldOnTabSwitch=!Object.ReferenceEquals(newTabDoc,oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"rawLfDocument"),oldTabDoc)&&
                Field<string>(window,"rawLfText")==""&&
                !Object.ReferenceEquals(Field<object>(window,"searchCacheSource"),oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"parallelSearchDocument"),oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"protectedActiveDoc"),oldTabDoc);
            System.Collections.IList tabList=(System.Collections.IList)RequireField("documents").GetValue(window);
            if(tabList!=null&&tabList.Count>1){
                Invoke(window,"CloseTab",tabList[0]);Pump();
            }
            bool releasedOldAfterCloseTab=!Object.ReferenceEquals(Field<object>(window,"rawLfDocument"),oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"searchCacheSource"),oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"parallelSearchDocument"),oldTabDoc)&&
                !Object.ReferenceEquals(Field<object>(window,"protectedActiveDoc"),oldTabDoc);
            Check("r10-drop-search-cache-owner",populatedBeforeClose&&clearedAfterClose&&populatedBeforeTab&&releasedOldOnTabSwitch&&releasedOldAfterCloseTab,
                "popClose="+populatedBeforeClose+" clrClose="+clearedAfterClose+" popTab="+populatedBeforeTab+
                " relSwitch="+releasedOldOnTabSwitch+" relCloseTab="+releasedOldAfterCloseTab);

            // R8 #11: 원문 (Raw, !LivePreviewAttached) Replace in a fenced pipe table does not escape '|',
            // while replacing in a real pipe table outside the fence still escapes '|' as '\|'.
            const string rawFenceDoc="```md\n| a | b |\n| - | - |\n| cell | 2 |\n```\n\n| x | y |\n| - | - |\n| real | 2 |\n";
            Open(window,rawFenceDoc,true);
            var previewToggle=Field<CheckBox>(window,"preview");
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=true;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();
            bool rawDetached=!(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
            Query(window,"cell",false,true);Replacement(window,"u|v");
            Find(window);Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string afterFencedReplace=DocText(window);
            Query(window,"real",false,true);Replacement(window,"r|s");
            Find(window);Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string afterBothReplaces=DocText(window);
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=false;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();
            bool reattachedAfter=(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
            Check("r8-11-raw-source-in-table-row-fence-guard",
                rawDetached&&reattachedAfter&&
                afterFencedReplace.IndexOf("| u|v | 2 |",StringComparison.Ordinal)>=0&&
                afterFencedReplace.IndexOf("u\\|v",StringComparison.Ordinal)<0&&
                afterBothReplaces.IndexOf("| r\\|s | 2 |",StringComparison.Ordinal)>=0,
                "detached="+rawDetached+" reattached="+reattachedAfter+" got=["+afterBothReplaces.Replace("\n","\\n")+"]");

            const string rawDelimiterDoc="| State | Other |\n| --- | --- |\n|Open|Now|\n|Open|Later|\n";
            Open(window,rawDelimiterDoc,true);
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=true;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();
            Query(window,"|Open|",false,true);Replacement(window,"|Closed|");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string afterRawDelimiterReplace=DocText(window);
            Check("s15-01-raw-structural-pipes-stay-literal",afterRawDelimiterReplace==rawDelimiterDoc.Replace("|Open|","|Closed|"),
                "got=["+afterRawDelimiterReplace.Replace("\n","\\n")+"]");
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=false;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();

            const string r31Table="| A | B | C |\n| --- | --- | --- |\n| 1 | 2 | 3 |";
            foreach(bool allMatches in new bool[]{false,true}){
                Open(window,r31Table,true);
                RequireField("loading").SetValue(window,true);previewToggle.IsChecked=true;RequireField("loading").SetValue(window,false);
                Invoke(window,"SwitchSurface");Pump();
                Query(window,"2",true,true);Replacement(window,"a\nb");
                Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                Check("r31-cell-newline-source-"+(allMatches?"all":"one"),DocText(window)==r31Table.Replace("2","a<br>b"),"got=["+DocText(window)+"]");
                RequireField("loading").SetValue(window,true);previewToggle.IsChecked=false;RequireField("loading").SetValue(window,false);
                Invoke(window,"SwitchSurface");Pump();
            }
            const string r25Table="| h | i |\n| --- | --- |\n| a | b |\n| a | b |";
            foreach(bool detached in new bool[]{false,true}){
                foreach(bool allMatches in new bool[]{false,true}){
                    Open(window,r25Table,true);
                    if(detached){RequireField("loading").SetValue(window,true);previewToggle.IsChecked=true;RequireField("loading").SetValue(window,false);Invoke(window,"SwitchSurface");Pump();}
                    bool attached=(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
                    Query(window,"a | b",false,true);Replacement(window,"c | d");
                    var r25Map=Field<MainWindow.SearchMap>(window,"searchCacheMap");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    string expected=allMatches?r25Table.Replace("a | b","c | d"):r25Table.Replace("| a | b |\n","| c | d |\n");
                    Check("r25-05-cross-cell-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),attached!=detached&&r25Map!=null&&r25Map.SourceOffsets==null&&DocText(window)==expected,"attached="+attached+" got=["+DocText(window)+"]");

                    Open(window,r25Table,true);
                    Query(window,"|",false,true);Replacement(window,"|");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    Check("r25-05-structural-pipe-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),DocText(window)==r25Table,"got=["+DocText(window)+"]");

                    Open(window,r25Table,true);
                    Query(window,"---",false,true);Replacement(window,"x|y");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    expected=r25Table;
                    Check("r25-05-delimiter-row-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),DocText(window)==expected,"got=["+DocText(window)+"]");

                    Open(window,r25Table,true);
                    Query(window,"a",false,true);Replacement(window,"c|d");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    expected=allMatches?r25Table.Replace("a | b","c\\|d | b"):r25Table.Replace("| a | b |\n","| c\\|d | b |\n");
                    Check("r25-05-single-cell-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),DocText(window)==expected,"got=["+DocText(window)+"]");

                    const string r25Body="| h | i |\n| --- | --- |\n| --- | --- |\nend";
                    Open(window,r25Body,true);
                    Query(window,@"(?<=\n\| )---(?= \| --- \|\nend)",true,true);Replacement(window,"x|y");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    Check("r25-05-delimiter-shaped-body-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),DocText(window)=="| h | i |\n| --- | --- |\n| x\\|y | --- |\nend","got=["+DocText(window)+"]");

                    string r25Crlf=r25Table.Replace("\n","\r\n");
                    Open(window,r25Crlf,true);
                    Query(window,@"a \| b",true,true);Replacement(window,"c | d");
                    Invoke(window,allMatches?"ReplaceAll":"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
                    expected=allMatches?r25Crlf.Replace("a | b","c | d"):r25Crlf.Replace("| a | b |\r\n","| c | d |\r\n");
                    Check("r25-05-crlf-regex-cross-cell-"+(detached?"raw":"live")+"-"+(allMatches?"all":"one"),DocText(window)==expected,"got=["+DocText(window)+"]");
                    if(detached){RequireField("loading").SetValue(window,true);previewToggle.IsChecked=false;RequireField("loading").SetValue(window,false);Invoke(window,"SwitchSurface");Pump();}
                }
            }

            // Sol r5 #10: 원문 (Raw, !LivePreviewAttached) Replace All with '|' over many hits inside
            // a fenced pipe table vs outside in a real pipe table and plain prose uses a single
            // pre-edit block walk (no repeated from-line-1 walk per hit).
            var manyBuilder=new StringBuilder();
            manyBuilder.Append("lead hit line\n```md\n| f | v |\n| - | - |\n");
            for(int r=0;r<400;r++)manyBuilder.Append("| hit | 1 |\n");
            manyBuilder.Append("```\n\n| r | v |\n| - | - |\n");
            for(int r=0;r<400;r++)manyBuilder.Append("| hit | 2 |\n");
            manyBuilder.Append("tail hit line\n");
            Open(window,manyBuilder.ToString(),true);
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=true;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();
            bool rawBatchDetached=!(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
            Query(window,"hit",false,true);Replacement(window,"a|b");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string afterBatch=DocText(window);
            RequireField("loading").SetValue(window,true);previewToggle.IsChecked=false;RequireField("loading").SetValue(window,false);
            Invoke(window,"SwitchSurface");Pump();
            int fencedRawCount=0,idx=0;
            while((idx=afterBatch.IndexOf("| a|b | 1 |",idx,StringComparison.Ordinal))>=0){fencedRawCount++;idx+=11;}
            int escapedTableCount=0;idx=0;
            while((idx=afterBatch.IndexOf("| a\\|b | 2 |",idx,StringComparison.Ordinal))>=0){escapedTableCount++;idx+=12;}
            int totalEscapedCount=0;idx=0;
            while((idx=afterBatch.IndexOf("a\\|b",idx,StringComparison.Ordinal))>=0){totalEscapedCount++;idx+=4;}
            bool proseUnescaped=afterBatch.StartsWith("lead a|b line\n",StringComparison.Ordinal)&&
                afterBatch.EndsWith("tail a|b line\n",StringComparison.Ordinal);
            bool zeroLeftoverHits=afterBatch.IndexOf("hit",StringComparison.Ordinal)<0;
            Check("r5-10-raw-replace-all-pipe-snapshot",
                rawBatchDetached&&fencedRawCount==400&&escapedTableCount==400&&totalEscapedCount==400&&proseUnescaped&&zeroLeftoverHits,
                "detached="+rawBatchDetached+" fencedRaw="+fencedRawCount+" escaped="+escapedTableCount+
                " totalEsc="+totalEscapedCount+" prose="+proseUnescaped+" zeroHits="+zeroLeftoverHits);
        }

        Open(window,"x x x x END",true);
        Source(window).Select("x x x x ".Length,0);
        Query(window,"x",false,false);Replacement(window,"xxxx");
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string r44Text=DocText(window);
        int r44Caret=Source(window).CaretOffset;
        int r44Expected=r44Text.IndexOf("END",StringComparison.Ordinal);
        Check("r44-05-replace-all-keeps-anchored-caret",r44Text=="xxxx xxxx xxxx xxxx END"&&r44Caret==r44Expected,
            "caret="+r44Caret+" expected="+r44Expected+" text=["+r44Text+"]");

        Open(window,"| A | B |\n| --- | --- |\n| 1 | 2 | EXTRA |\n| 3 | 4 | EXTRA |\n",false);
        Source(window).Select(0,0);
        Query(window,"EXTRA",false,false);
        bool fb2Basic=mode=="basic";
        if(fb2Basic){
            int fb2Count=Count(window);
            Check("fb2-ragged-table-excess-hidden-basic",fb2Count==0,"count="+fb2Count);
            Open(window,"| A | B |\n| --- | --- |\n| 1 | 2 | EXTRA |\n",true);
            Source(window).Select(0,0);
            Query(window,"$",true,false);Replacement(window,"!");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string sol1Doc=DocText(window);
            bool sol1Ok=sol1Doc.Contains("| 1 | 2! | EXTRA |")&&!sol1Doc.Contains("EXTRA!");
            Check("fb18-sol1-ragged-table-regex-end-replace",sol1Ok,"doc=["+sol1Doc.Replace("\n","\\n")+"]");
            Open(window,"| A | B |\n| --- | --- |\n| 1 | 2 | EXTRA |",true);
            Source(window).Select(0,0);
            Query(window,"$",true,false);Replacement(window,"!");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string sol1EofDoc=DocText(window);
            bool sol1EofOk=sol1EofDoc.Contains("| 1 | 2! | EXTRA |")&&!sol1EofDoc.Contains("EXTRA!");
            Check("fb18-sol1-ragged-table-regex-eof-replace",sol1EofOk,"doc=["+sol1EofDoc.Replace("\n","\\n")+"]");
            Open(window,"| A | B |\n| --- | --- |\n| 1 | 2 |",true);
            Source(window).Select(0,0);
            Query(window,"$",true,false);Replacement(window,"!");
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            string neon1Doc=DocText(window);
            Check("fb18r2-neon1-standard-table-dollar-replace-all",neon1Doc=="| A | B! |\n| --- | --- |\n| 1 | 2! |",
                "doc=["+neon1Doc.Replace("\n","\\n")+"]");
            Open(window,"| A | B |\n| --- | --- |\n| 1 |   | EXTRA |",true);
            Source(window).Select(0,0);
            Query(window,"\\z",true,false);Replacement(window,"!");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string sol1EmptyZ=DocText(window);
            Check("fb18r2-sol1-ragged-empty-cell-z-replace",sol1EmptyZ.Contains("| 1 |   !| EXTRA |")&&!sol1EmptyZ.Contains("EXTRA!"),
                "doc=["+sol1EmptyZ.Replace("\n","\\n")+"]");
            Open(window,"| A | B |\n| --- | --- |\n| 1 |   |",true);
            Source(window).Select(0,0);
            Query(window,"$",true,false);Replacement(window,"!");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string advADoc=DocText(window);
            Check("fb18r2-sol1-advA-empty-cell-no-double-replace",advADoc=="| A | B! |\n| --- | --- |\n| 1 |   !|",
                "doc=["+advADoc.Replace("\n","\\n")+"]");
            Open(window,"| A | B |\n| --- | --- |\n| a\\|b | c |",true);
            Source(window).Select(0,0);
            Query(window,"(?<=a)(?=\\|)",true,false);Replacement(window,"!");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string escPipeDoc=DocText(window);
            Check("fb18r2-sol1-escaped-pipe-lookahead-replace",escPipeDoc=="| A | B |\n| --- | --- |\n| a!\\|b | c |",
                "doc=["+escPipeDoc.Replace("\n","\\n")+"]");
            Open(window,"ab b",true);
            Source(window).Select(0,0);
            Query(window,"(?=b)",true,false);
            Invoke(window,"FindNext",false);Pump();
            Query(window,"b",false,false);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r2-sol1-advB-query-change-clears-active",Source(window).SelectionStart==1&&Source(window).SelectionLength==1,
                "start="+Source(window).SelectionStart+" len="+Source(window).SelectionLength);
            Open(window,"| H1 | H2 |\n| --- | --- |\n| a\\|b | c |",true);
            Source(window).Select(0,0);
            Query(window,"(?=\\||b)",true,true);Replacement(window,"X");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r3ZeroDoc=DocText(window);
            Check("fb18r3-sol1-escaped-pipe-zero-width-advance",r3ZeroDoc=="| H1 | H2 |\n| --- | --- |\n| aX\\|Xb | c |",
                "doc=["+r3ZeroDoc.Replace("\n","\\n")+"]");
            Open(window,"| H1 | H2 |\n| --- | --- |\n| a\\|b | a |",true);
            Source(window).Select(0,0);
            Query(window,"a",false,true);Replacement(window,"aa");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r3GrowDoc=DocText(window);
            Check("fb18r3-sol1-nonzero-replace-anchor-advance",r3GrowDoc=="| H1 | H2 |\n| --- | --- |\n| aa\\|b | aa |",
                "doc=["+r3GrowDoc.Replace("\n","\\n")+"]");
            Open(window,"| H1 | H2 |\n| --- | --- |\n| a\\|b | c |",true);
            Source(window).Select(0,0);
            Query(window,"a|(?=\\|)",true,false);Replacement(window,"");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Replacement(window,"!");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r3DelDoc=DocText(window);
            Check("fb18r3-sol1-nonzero-delete-next-escaped-pipe",r3DelDoc=="| H1 | H2 |\n| --- | --- |\n| !\\|b | c |",
                "doc=["+r3DelDoc.Replace("\n","\\n")+"]");
            Open(window,"<table>\n<tr><td>foo</td></tr>\n<caption>bar</caption>\n</table>\nfoo",true);
            Source(window).Select(0,0);
            Query(window,"foo",false,true);Replacement(window,"foo1");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r4LoopDoc=DocText(window);
            Check("fb18r4-html-table-trailing-caption-replace-advance",r4LoopDoc=="<table>\n<tr><td>foo1</td></tr>\n<caption>bar</caption>\n</table>\nfoo1",
                "doc=["+r4LoopDoc.Replace("\n","\\n")+"]");
            Open(window,"<table>\n<tr><td>hit</td></tr>\n<caption>hit</caption>\n</table>\nhit",true);
            Source(window).Select(0,0);
            Query(window,"hit",false,true);Replacement(window,"done");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r4BackDoc=DocText(window);
            Check("fb18r4-html-table-trailing-caption-no-backward-jump",r4BackDoc=="<table>\n<tr><td>done</td></tr>\n<caption>hit</caption>\n</table>\ndone",
                "doc=["+r4BackDoc.Replace("\n","\\n")+"]");
            Open(window,"<table>\n<tr><td>A</td></tr>\n<caption>X X</caption>\n</table>\nX",true);
            Source(window).Select(0,0);
            Query(window,"X",false,true);Replacement(window,"");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Replacement(window,"Y");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r5CapWsDoc=DocText(window);
            Check("fb18r5-neon1-trailing-caption-delete-leading-ws",r5CapWsDoc=="<table>\n<tr><td>A</td></tr>\n<caption> Y</caption>\n</table>\nX",
                "doc=["+r5CapWsDoc.Replace("\n","\\n")+"]");
            Open(window,"<table>\n<tr><td>X</td></tr>\n<caption>X</caption>\n</table>\nX",true);
            Source(window).Select(0,0);
            Query(window,"X",false,true);Replacement(window,"");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Replacement(window,"Y");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r5CapEmptyDoc=DocText(window);
            Check("fb18r5-neon1-trailing-caption-emptied-reaches-td",r5CapEmptyDoc=="<table>\n<tr><td>Y</td></tr>\n<caption></caption>\n</table>\nX",
                "doc=["+r5CapEmptyDoc.Replace("\n","\\n")+"]");
            string r6NavDoc="<table>\n<tr><td>Cell</td></tr>\n<caption>Cap</caption>\n</table>\nCell";
            Open(window,r6NavDoc,true);
            int r6CloseOff=r6NavDoc.IndexOf("</table>",StringComparison.Ordinal);
            int r6SecondCell=r6NavDoc.LastIndexOf("Cell",StringComparison.Ordinal);
            int r6FirstCell=r6NavDoc.IndexOf("Cell",StringComparison.Ordinal);
            Query(window,"Cell",false,true);
            Source(window).Select(r6CloseOff+2,0);
            Invoke(window,"FindNext",false);Pump();
            int r6FwdStart=Source(window).SelectionStart;
            Source(window).Select(r6CloseOff+2,0);
            Invoke(window,"FindNext",true);Pump();
            int r6BwdStart=Source(window).SelectionStart;
            Check("fb18r6-neon1-after-trailing-caption-f3-and-shift-f3",r6FwdStart==r6SecondCell&&r6BwdStart==r6FirstCell,
                "fwd="+r6FwdStart+"(exp "+r6SecondCell+") bwd="+r6BwdStart+"(exp "+r6FirstCell+")");
            Source(window).Select(r6FirstCell,r6NavDoc.IndexOf("</table>",StringComparison.Ordinal)+8-r6FirstCell);
            Replacement(window,"DONE");
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r6CrossDoc=DocText(window);
            Check("fb18r6-neon1-cross-caption-selection-current-rejected",r6CrossDoc=="<table>\n<tr><td>Cell</td></tr>\n<caption>Cap</caption>\n</table>\nDONE",
                "doc=["+r6CrossDoc.Replace("\n","\\n")+"]");
            Open(window,"<table>\n<tr><td>Cell</td></tr>\n<caption>hello\n</table>",true);
            Source(window).Select(0,0);
            Query(window,"hello",false,true);Replacement(window,"world");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            string r6UnclosedCap=DocText(window);
            Check("fb18r6-neon2-sol3-unclosed-caption-trailing-space-replace",r6UnclosedCap=="<table>\n<tr><td>Cell</td></tr>\n<caption>world\n</table>",
                "doc=["+r6UnclosedCap.Replace("\n","\\n")+"]");
            string r7EmptyCap="<table><tr><td>foo</td></tr><caption></caption><tr><td>foo</td></tr></table>";
            Open(window,r7EmptyCap,true);
            int r7EmptyPos=r7EmptyCap.IndexOf("</caption>",StringComparison.Ordinal);
            int r7SecondFoo=r7EmptyCap.LastIndexOf("foo",StringComparison.Ordinal);
            Query(window,"foo",false,true);
            Source(window).Select(r7EmptyPos,0);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r7-neon1-empty-caption-caret-advances-to-row1",Source(window).SelectionStart==r7SecondFoo,
                "sel="+Source(window).SelectionStart+"(exp "+r7SecondFoo+")");
            string r7EmptySel="a\n<table><tr><td>abc</td><caption></caption><td>def</td></tr></table>";
            Open(window,r7EmptySel,true);
            int r7CloseCap=r7EmptySel.IndexOf("</caption>",StringComparison.Ordinal);
            int r7DefEnd=r7EmptySel.IndexOf("def",StringComparison.Ordinal)+3;
            int r7AbcStart=r7EmptySel.IndexOf("abc",StringComparison.Ordinal);
            Query(window,"abc\\ndef",true,true);
            Source(window).Select(r7CloseCap,r7DefEnd-r7CloseCap);
            Invoke(window,"RefreshSearchNow");Pump();
            string r7EmptyCount=CountText(window);
            Query(window,"a",false,true);
            Source(window).Select(r7CloseCap,r7DefEnd-r7CloseCap);
            Invoke(window,"FindNext",true);Pump();
            Check("fb18r7-neon1-empty-caption-selection-not-false-current",r7EmptyCount=="0 / 1"&&Source(window).SelectionStart==r7AbcStart,
                "count=["+r7EmptyCount+"] sel="+Source(window).SelectionStart+"(exp "+r7AbcStart+")");
            string r7Trail="foo\n<table><tr><td>foo</td></tr><caption>bar</caption><tr><td>baz</td></tr></table>";
            Open(window,r7Trail,true);
            int r7TrailClose=r7Trail.IndexOf("</caption>",StringComparison.Ordinal);
            int r7Row0Foo=r7Trail.IndexOf("<td>foo",StringComparison.Ordinal)+4;
            int r7BazStart=r7Trail.IndexOf("baz",StringComparison.Ordinal);
            Query(window,"foo",false,true);
            Source(window).Select(r7TrailClose,r7BazStart+3-r7TrailClose);
            Invoke(window,"FindNext",true);Pump();
            int r7TrailBwd1=Source(window).SelectionStart;
            Source(window).Select(r7TrailClose,r7BazStart-r7TrailClose);
            Invoke(window,"FindNext",true);Pump();
            int r7TrailBwd2=Source(window).SelectionStart;
            Check("fb18r7-neon2-trailing-caption-markup-selection-shift-f3-hits-row0",r7TrailBwd1==r7Row0Foo&&r7TrailBwd2==r7Row0Foo,
                "bwd1="+r7TrailBwd1+" bwd2="+r7TrailBwd2+" exp="+r7Row0Foo);
            string r7Pre="hello\n<table><tr><td>foo</td></tr><caption>bar</caption></table>\nbar";
            Open(window,r7Pre,true);
            int r7PreEnd=r7Pre.IndexOf("</td>",StringComparison.Ordinal);
            Query(window,"hello[\\s\\S]*foo",true,true);
            Source(window).Select(0,r7PreEnd);
            Invoke(window,"RefreshSearchNow");Pump();
            Check("fb18r7-neon2-pretable-discontinuous-selection-not-current",CountText(window)=="0 / 1",
                "count=["+CountText(window)+"]");
            string r7Impl="<table><tr><td>cat</td></tr><caption>cat<tr><td>cat</td></tr></table>";
            Open(window,r7Impl,true);
            int r7Row0Cat=r7Impl.IndexOf("cat",StringComparison.Ordinal);
            Source(window).Select(0,0);
            Query(window,"cat",false,true);Replacement(window,"dog");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r7-sol1-neon3-implicit-tr-caption-replace-reaches-row0",
                DocText(window)=="<table><tr><td>cat</td></tr><caption>dog<tr><td>cat</td></tr></table>"&&Source(window).SelectionStart==r7Row0Cat,
                "sel="+Source(window).SelectionStart+"(exp "+r7Row0Cat+") doc=["+DocText(window)+"]");
            string r7ImplEmpty="<table><tr><td>cat</td></tr><caption>cat</table>\ncat";
            Open(window,r7ImplEmpty,true);
            Source(window).Select(0,0);
            Query(window,"cat",false,true);Replacement(window,"");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r7-sol1-neon3-implicit-table-caption-empty-reaches-row0",
                DocText(window)=="<table><tr><td>cat</td></tr><caption></table>\ncat"&&Source(window).SelectionStart==r7Row0Cat,
                "sel="+Source(window).SelectionStart+"(exp "+r7Row0Cat+") doc=["+DocText(window).Replace("\n","\\n")+"]");
            string r7Surr="<table><tr><td>Z</td></tr><caption>&#x1F600;Z</caption></table>";
            Open(window,r7Surr,true);
            int r7CapZ=r7Surr.IndexOf(";Z",StringComparison.Ordinal)+1;
            Source(window).Select(0,0);
            Query(window,"(?=\\uDE00)|(?=Z)",true,true);Replacement(window,"");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r7-advisor2-surrogate-zw-noop-advances-to-Z",Source(window).SelectionStart==r7CapZ,
                "sel="+Source(window).SelectionStart+"(exp "+r7CapZ+")");

            string r8Cap="<table><tr><td>foo</td><caption>bar</caption><tr><td>baz</td></tr></table>";
            Open(window,r8Cap,true);
            int r8CapStart=r8Cap.IndexOf("<caption>",StringComparison.Ordinal);
            int r8CapOpenEnd=r8CapStart+"<caption>".Length;
            int r8CapEnd=r8Cap.IndexOf("</caption>",StringComparison.Ordinal)+"</caption>".Length;
            int r8Row0Foo=r8Cap.IndexOf("foo",StringComparison.Ordinal);
            int r8BarStart=r8Cap.IndexOf("bar",StringComparison.Ordinal);
            Query(window,"bar",false,true);
            Source(window).Select(r8CapStart,r8CapEnd-r8CapStart);
            Invoke(window,"RefreshSearchNow");Pump();
            string r8BarCount=CountText(window);
            Source(window).Select(r8CapStart,r8CapOpenEnd-r8CapStart);
            Invoke(window,"FindNext",false);Pump();
            int r8TagOnlyBar=Source(window).SelectionStart;
            Query(window,"foo",false,true);
            Source(window).Select(r8CapStart,r8CapEnd-r8CapStart);
            Invoke(window,"FindNext",false);Pump();
            int r8CapToRow0=Source(window).SelectionStart;
            Source(window).Select(r8CapStart,r8CapOpenEnd-r8CapStart);
            Invoke(window,"FindNext",false);Pump();
            int r8TagOnlyFoo=Source(window).SelectionStart;
            Check("fb18r8-group1-caption-selection-current-and-f3",
                r8BarCount=="1 / 1"&&r8TagOnlyBar==r8BarStart&&r8CapToRow0==r8Row0Foo&&r8TagOnlyFoo==r8Row0Foo,
                "barCount=["+r8BarCount+"] tagBar="+r8TagOnlyBar+"(exp "+r8BarStart+") capFoo="+r8CapToRow0+" tagFoo="+r8TagOnlyFoo+"(exp "+r8Row0Foo+")");

            string r8Unclosed="<table><tr><td>foo<caption>foo</caption><tr><td>foo</td></tr></table>";
            Open(window,r8Unclosed,true);
            int r8UcRow0=r8Unclosed.IndexOf("foo",StringComparison.Ordinal);
            int r8UcRow1Exp="<table><tr><td>X<caption>foo</caption><tr><td>".Length;
            Query(window,"foo",false,true);Replacement(window,"X");
            Source(window).Select(r8UcRow0,3);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r8-group1-unclosed-td-replace-advances-to-row1",
                DocText(window)=="<table><tr><td>X<caption>foo</caption><tr><td>foo</td></tr></table>"&&Source(window).SelectionStart==r8UcRow1Exp,
                "sel="+Source(window).SelectionStart+"(exp "+r8UcRow1Exp+") doc=["+DocText(window)+"]");

            Open(window,r8Unclosed,true);
            int r8UcCapStartAfterX="<table><tr><td>X".Length;
            Query(window,"foo|\\n",true,true);Replacement(window,"X");
            Source(window).Select(r8UcRow0,3);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r8-group1-unclosed-td-replace-hits-row-sep",
                DocText(window)=="<table><tr><td>X<caption>foo</caption><tr><td>foo</td></tr></table>"&&Source(window).SelectionStart==r8UcCapStartAfterX&&Source(window).SelectionLength==0,
                "sel="+Source(window).SelectionStart+" len="+Source(window).SelectionLength+"(exp "+r8UcCapStartAfterX+",0)");

            Open(window,r8Unclosed,true);
            int r8UcRow1Empty="<table><tr><td><caption>foo</caption><tr><td>".Length;
            Query(window,"foo",false,true);Replacement(window,"");
            Source(window).Select(r8UcRow0,3);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r8-group1-unclosed-td-empty-replace-advances-to-row1",
                DocText(window)=="<table><tr><td><caption>foo</caption><tr><td>foo</td></tr></table>"&&Source(window).SelectionStart==r8UcRow1Empty,
                "sel="+Source(window).SelectionStart+"(exp "+r8UcRow1Empty+")");

            string r8OnlyTd="bar\n<table><tr><td>foo<caption>foo</caption></table>\nfoo";
            Open(window,r8OnlyTd,true);
            int r8OnlyRow0=r8OnlyTd.IndexOf("foo",StringComparison.Ordinal);
            int r8OnlyAfter="bar\n<table><tr><td><caption>foo</caption></table>\n".Length;
            Query(window,"foo",false,true);Replacement(window,"");
            Source(window).Select(r8OnlyRow0,3);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r8-group1-empty-only-td-advances-past-table",
                DocText(window)=="bar\n<table><tr><td><caption>foo</caption></table>\nfoo"&&Source(window).SelectionStart==r8OnlyAfter,
                "sel="+Source(window).SelectionStart+"(exp "+r8OnlyAfter+")");

            string r8BeforeTable="foo<table><caption>foo</caption><tr><td>bar</td></tr></table>";
            Open(window,r8BeforeTable,true);
            int r8BeforeCapFoo="X<table><caption>".Length;
            Query(window,"foo",false,true);Replacement(window,"X");
            Source(window).Select(0,3);
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r8-group1-replace-before-table-enters-caption",
                DocText(window)=="X<table><caption>foo</caption><tr><td>bar</td></tr></table>"&&Source(window).SelectionStart==r8BeforeCapFoo,
                "sel="+Source(window).SelectionStart+"(exp "+r8BeforeCapFoo+")");

            string r8Large=new string('a',33000)+"\n[x]: https://example.com\nZ";
            Open(window,r8Large,true);
            Query(window,"Z",false,true);
            Invoke(window,"RefreshParallelSearch",false);
            var r8Key=(MainWindow.SearchProjectionKey)RequireField("parallelSearchKey").GetValue(window);
            r8Key.LiveKey.ReferenceIdsGeneration--;
            RequireField("parallelSearchKey").SetValue(window,r8Key);
            RequireField("pendingSearchDirection").SetValue(window,1);
            RequireField("pendingSearchStrictAfter").SetValue(window,true);
            RequireField("pendingSearchAfterCaption").SetValue(window,true);
            RequireField("pendingSearchAfterVis").SetValue(window,42);
            Invoke(window,"RefreshParallelSearch",false);
            int r8AfterVis=Field<int>(window,"pendingSearchAfterVis");
            int r8Dir=Field<int>(window,"pendingSearchDirection");
            bool r8Strict=Field<bool>(window,"pendingSearchStrictAfter");
            bool r8AfterCap=Field<bool>(window,"pendingSearchAfterCaption");
            Invoke(window,"CancelParallelSearch");
            Check("fb18r8-group2-same-ref-only-drops-aftervis-keeps-anchor-state",
                r8AfterVis==-1&&r8Dir==1&&r8Strict&&r8AfterCap,
                "afterVis="+r8AfterVis+" dir="+r8Dir+" strict="+r8Strict+" cap="+r8AfterCap);

            string r9CloseCap="<table><tr><td>foo</td></tr><caption>Title</caption></table>\nfoo";
            Open(window,r9CloseCap,true);
            int r9Row0Foo=r9CloseCap.IndexOf("foo",StringComparison.Ordinal);
            int r9CloseCapStart=r9CloseCap.IndexOf("</caption>",StringComparison.Ordinal);
            Query(window,"foo",false,true);
            Source(window).Select(r9CloseCapStart,"</caption>".Length);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r9-sol1-close-caption-only-finds-row0",Source(window).SelectionStart==r9Row0Foo,
                "sel="+Source(window).SelectionStart+"(exp "+r9Row0Foo+")");

            int r9OpenerStart=r9CloseCap.IndexOf("<tr><td>",StringComparison.Ordinal);
            int r9TitleStart=r9CloseCap.IndexOf("Title",StringComparison.Ordinal);
            Query(window,"Title",false,true);
            Source(window).Select(r9OpenerStart,"<tr><td>".Length);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r9-sol1-opener-selection-finds-caption",Source(window).SelectionStart==r9TitleStart,
                "sel="+Source(window).SelectionStart+"(exp "+r9TitleStart+")");

            string r9TwoRows="<table><tr><td>foo</td></tr><caption>Title</caption><tr><td>foo</td></tr></table>";
            Open(window,r9TwoRows,true);
            int r9Row1Foo=r9TwoRows.LastIndexOf("foo",StringComparison.Ordinal);
            int r9BetweenStart=r9TwoRows.IndexOf("</td></tr>",StringComparison.Ordinal);
            Query(window,"foo",false,true);
            Source(window).Select(r9BetweenStart,"</td></tr>".Length);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r9-sol1-between-row0-and-caption-finds-row1",Source(window).SelectionStart==r9Row1Foo,
                "sel="+Source(window).SelectionStart+"(exp "+r9Row1Foo+")");

            string r9ImplicitCap="<table><tr><td>foo</td></tr><caption>Title   <tr><td>baz</td></tr></table>\nfoo";
            Open(window,r9ImplicitCap,true);
            int r9ImpRow0=r9ImplicitCap.IndexOf("foo",StringComparison.Ordinal);
            int r9TrailSpace=r9ImplicitCap.IndexOf("   ",StringComparison.Ordinal);
            Query(window,"foo",false,true);
            Source(window).Select(r9TrailSpace,3);
            Invoke(window,"FindNext",false);Pump();
            Check("fb18r9-sol1-implicit-caption-trailing-spaces-finds-row0",Source(window).SelectionStart==r9ImpRow0,
                "sel="+Source(window).SelectionStart+"(exp "+r9ImpRow0+")");

            Open(window,"**foo**bar",true);
            Query(window,"(foo)(?<x>bar)",true,true);Replacement(window,"${01}-${02}-${00}-${99}-${99$1}");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r18-sol16c1-braced-numeric-groups",
                DocText(window)=="**foo-bar-foobar-${99}-${99foo}**",
                "text="+DocText(window));

            Open(window,"**foo**bar",true);
            Query(window,"(foo)(?<x>bar)",true,true);Replacement(window,"${99999999999999999999}");
            Invoke(window,"FindNext",false);Pump();
            Invoke(window,"ReplaceOne");Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r18-sol16c1-braced-overflow-no-corrupt",
                DocText(window)=="**foo**bar",
                "text="+DocText(window));

            string r18Table="| A | B |\n| - | - |\n| a | b | secret |\nafter";
            Open(window,r18Table,true);
            Query(window,"(?<=b)\\n",true,true);
            Invoke(window,"FindNext",false);Pump();
            var r18Ed=Source(window);
            System.Windows.Documents.EditingCommands.Delete.Execute(null,r18Ed.TextArea);Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r18-sol17a1-regex-newline-delete-preserves-hidden-col",
                DocText(window)==r18Table,
                "text="+DocText(window).Replace("\n","\\n"));

            Open(window,r18Table,true);
            int r18Sec=r18Table.IndexOf("secret",StringComparison.Ordinal);
            Source(window).Select(r18Sec,"secret".Length);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,Source(window).TextArea);Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r18-sol17a1-hidden-cell-delete-preserves-hidden-col",
                DocText(window).Contains("| secret |"),
                "text="+DocText(window).Replace("\n","\\n"));

            string r18Multi="| A | B |\n| - | - |\n| a | b | secret1 |\n| c | d | secret2 |";
            Open(window,r18Multi,true);
            int r18A=r18Multi.IndexOf("a",StringComparison.Ordinal);
            int r18D=r18Multi.IndexOf("d",StringComparison.Ordinal)+1;
            Source(window).Select(r18A,r18D-r18A);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,Source(window).TextArea);Pump();Invoke(window,"FlushDocumentChanges");
            Check("fb18r18-sol17a1-multirow-delete-preserves-hidden-cols",
                DocText(window).Contains("| secret1 |")&&DocText(window).Contains("| secret2 |"),
                "text="+DocText(window).Replace("\n","\\n"));
        }else{
            Invoke(window,"FindNext",false);Pump();int firstStart=Source(window).SelectionStart;
            Invoke(window,"FindNext",false);Pump();int secondStart=Source(window).SelectionStart;
            Invoke(window,"FindNext",false);Pump();int wrapStart=Source(window).SelectionStart;
            Check("fb2-ragged-table-excess-live-advances",firstStart>0&&secondStart>firstStart&&wrapStart==firstStart,
                "first="+firstStart+" second="+secondStart+" wrap="+wrapStart+" count="+Count(window));
        }

        Query(window,"",false,true);
    }

    static void CloseWindow(MainWindow window){
        if(window==null)return;
        try{
            Invoke(window,"FlushDocumentChanges");
            RequireField("documentOperationBusy").SetValue(window,false);
            RequireField("saved").SetValue(window,typeof(MainWindow).GetProperty("text",Members).GetValue(window,null));
            RequireField("savedTextMode").SetValue(window,typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null));
            RequireField("recoveredDocument").SetValue(window,false);
            window.Close();
        }catch(Exception){}
    }
    static FieldInfo RequireField(string name){
        FieldInfo field=typeof(MainWindow).GetField(name,Members);
        if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");
        return field;
    }
    static T Field<T>(MainWindow window,string name){return (T)RequireField(name).GetValue(window);}
    static object Invoke(MainWindow window,string name,params object[] args){
        MethodInfo method=typeof(MainWindow).GetMethod(name,Members);
        if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");
        return method.Invoke(window,args);
    }
    static void TryDelete(string path){try{if(File.Exists(path))File.Delete(path);}catch(Exception){}}
}
}
