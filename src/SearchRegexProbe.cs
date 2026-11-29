using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
            Invoke(window,"CloseSearch");Pump();
        }catch(Exception ex){Fail("exception-"+mode,ex.GetType().Name+": "+ex.Message.Replace("\r","").Replace("\n","\\n")+" @ "+Flat(ex.StackTrace));}
        finally{CloseWindow(window);}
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
        Open(window,"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!",false);
        var watch=Stopwatch.StartNew();
        Query(window,"(a+)+$",true,true);
        Find(window);
        watch.Stop();
        bool timedOut=(bool)RequireField("searchRegexTimedOut").GetValue(window);
        Check("catastrophic-returns",watch.ElapsedMilliseconds<9000&&Count(window)==0&&Source(window).SelectionLength==0&&timedOut,"elapsed="+watch.ElapsedMilliseconds+" ms, count="+Count(window)+", timedOut="+timedOut);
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
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
        string replaced=DocText(window);
        Check("large-replace-all",replaced.StartsWith("line 0 bar-foo\nline 1 bar-foo\n",StringComparison.Ordinal)&&replaced.Length==bigText.Length+4000*4,"len="+replaced.Length+" expected="+(bigText.Length+4000*4)+" start=["+Short(replaced).Replace("\n","\\n")+"]");
        Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
        Check("large-replace-all-one-undo",DocText(window)==bigText,"after one undo len="+DocText(window).Length+" expected="+bigText.Length);
        Query(window,"",false,true);
        RunG2aCases(window);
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
        return field==null?default(T):(T)field.GetValue(target);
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
            Query(window,"a(?<"+groupName+">b)?",true,true);
            Replacement(window,repl.ToString());
            Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s7-shrinking-regex-overflow",DocText(window).Length==0,"len="+DocText(window).Length);
            Invoke(window,"Undo");Pump();Invoke(window,"FlushDocumentChanges");
            Check("s7-shrinking-regex-undo",DocText(window).Length==250000,"len="+DocText(window).Length);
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
        // R6-#5: zero-width ^ / $ protects alert head, [TOC], standalone image, while image + visible text still allows ^/$
        string r6s5Doc="> [!NOTE]\n> alert body\n[TOC]\n![alt](img.png)\n![icon](a.png) text";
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
        Invoke(window,"ReplaceAll");Pump();Invoke(window,"FlushDocumentChanges");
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
