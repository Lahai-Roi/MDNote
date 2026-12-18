using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyDocumentStats(string outDir){return DocumentStatsProbe.Run(outDir);}
}
internal static class DocumentStatsProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly FieldInfo Cache=typeof(DocumentStats).GetField("last",BindingFlags.Static|BindingFlags.NonPublic);
    internal static int Run(string outDir){
        Directory.CreateDirectory(outDir);
        var report=new StringBuilder("# DocumentStatsProbe\n");bool all=true;
        object previous=Cache.GetValue(null);
        try{
            Verify(ref all,report,"multilingual",new TextDocument("한글 단어\r\nかな 中文 hello world"),0,0,18,8,2,false);
            Verify(ref all,report,"cjk brackets",new TextDocument("「東京」"),0,0,4,2,1,false);
            Verify(ref all,report,"cjk punctuation",new TextDocument("你好，世界！"),0,0,6,4,1,false);
            Verify(ref all,report,"latin punctuation",new TextDocument("Hello, world! (test)"),0,0,18,3,1,false);
            Verify(ref all,report,"split emoji",new TextDocument(new string(' ',4095)+"\U0001F600\nend"),0,0,4,2,2,false);
            Verify(ref all,report,"lone high surrogate",new TextDocument("\uD83D\nend"),0,0,4,2,2,false);
            Verify(ref all,report,"lone low surrogate",new TextDocument("\uDE00\nend"),0,0,4,2,2,false);
            Verify(ref all,report,"empty",new TextDocument(),0,0,0,0,1,false);
            const string front="---\ntitle: sample\n---";
            Verify(ref all,report,"front matter only",new TextDocument(front),front.Length,3,0,0,0,false);
            Verify(ref all,report,"cap keeps exact lines",new TextDocument(new string('x',DocumentStats.MaxChars)+"\r\ny\nz"),0,0,DocumentStats.MaxChars,1,3,true);
            VerifyCache(ref all,report);
            VerifyChecklists(ref all,report);
            VerifyIncrementalSelection(ref all,report);
            VerifyGutterPairEdits(ref all,report);
            VerifyBalloon(ref all,report);
        }catch(Exception ex){Check(ref all,report,"exception",false,ex.ToString());}
        finally{Cache.SetValue(null,previous);}
        File.WriteAllText(Path.Combine(outDir,all?"document-stats-PASS.txt":"document-stats-FAIL.txt"),report.ToString(),new UTF8Encoding(false));
        return all?0:1;
    }
    static void Verify(ref bool all,StringBuilder report,string name,TextDocument document,int offset,int frontLines,int chars,int words,int lines,bool truncated){
        var result=DocumentStats.Compute(document,offset,frontLines,DocumentStats.MaxChars);
        Check(ref all,report,name,result.NonWhitespaceChars==chars&&result.Words==words&&result.Lines==lines&&result.Truncated==truncated,
            "chars="+result.NonWhitespaceChars+" words="+result.Words+" lines="+result.Lines+" truncated="+result.Truncated);
    }
    static void VerifyCache(ref bool all,StringBuilder report){
        var document=new TextDocument("alpha");var version=document.Version;
        DocumentStats.Compute(document,0,0,DocumentStats.MaxChars);object first=Cache.GetValue(null);
        var second=DocumentStats.Compute(document,0,0,DocumentStats.MaxChars);
        bool reused=first!=null&&Object.ReferenceEquals(first,Cache.GetValue(null));
        document.Insert(5," beta");
        var changed=DocumentStats.Compute(document,0,0,DocumentStats.MaxChars);
        Check(ref all,report,"reuse and invalidate cache",reused&&second.Words==1&&changed.Words==2&&!Object.ReferenceEquals(first,Cache.GetValue(null)),"reused="+reused+" words after edit="+changed.Words);
        GC.KeepAlive(version);
    }
    static void VerifyChecklists(ref bool all,StringBuilder report){
        string md="---\ntitle: t\n- [x] fm\n---\n"
            +"- [ ] a\n"
            +"- [x] b\n"
            +"  * [X] c\n"
            +"> - [ ] d\n"
            +"1. [x] ordered-not-task\n"
            +"- [x](https://example.com)\n"
            +"```\n- [x] fence\n```\n"
            +"<pre>\n- [x] pre\n</pre>\n"
            +"$$\n- [x] math\n$$\n"
            +"<table><tr><td>\n- [x] htmltable\n</td></tr></table>\n"
            +"<div>\n- [x] htmlblock\n</div>\n"
            +"| col |\n| --- |\n| - [x] mdtable |\n";
        var doc=new TextDocument(md);
        int fmEnd=md.IndexOf("---\n",4,StringComparison.Ordinal)+4;
        var txtMode=DocumentStats.Compute(doc,0,0,DocumentStats.MaxChars,false);
        var mdMode=DocumentStats.Compute(doc,fmEnd,4,DocumentStats.MaxChars,true);
        Check(ref all,report,"checklist excludes verbatim/tables/html and respects mode cache",
            txtMode.ChecklistTotal==0&&mdMode.ChecklistDone==2&&mdMode.ChecklistTotal==4&&mdMode.ChecklistPercent==50,
            "txt="+txtMode.ChecklistDone+"/"+txtMode.ChecklistTotal+" md="+mdMode.ChecklistDone+"/"+mdMode.ChecklistTotal+" ("+mdMode.ChecklistPercent+"%)");
        var zero=new DocumentStats.StatsResult {ChecklistDone=0,ChecklistTotal=3};
        var full=new DocumentStats.StatsResult {ChecklistDone=3,ChecklistTotal=3};
        var tiny=new DocumentStats.StatsResult {ChecklistDone=1,ChecklistTotal=200};
        var almost=new DocumentStats.StatsResult {ChecklistDone=199,ChecklistTotal=200};
        Check(ref all,report,"checklist percent boundary clamping",
            zero.ChecklistPercent==0&&full.ChecklistPercent==100&&tiny.ChecklistPercent==1&&almost.ChecklistPercent==99,
            zero.ChecklistPercent+"/"+full.ChecklistPercent+"/"+tiny.ChecklistPercent+"/"+almost.ChecklistPercent);
        string cappedText="- [x] in\n"+new string('a',60)+"\n- [ ] out\n";
        var cappedDoc=new TextDocument(cappedText);
        var capped=DocumentStats.Compute(cappedDoc,0,0,20,true);
        Check(ref all,report,"checklist respects bounded maxChars",
            capped.Truncated&&capped.ChecklistDone==1&&capped.ChecklistTotal==1,
            "trunc="+capped.Truncated+" "+capped.ChecklistDone+"/"+capped.ChecklistTotal);
        var linkCut=DocumentStats.Compute(new TextDocument("- [x] in\n- [x](https://example.com)\n"),0,0,14,true);
        Check(ref all,report,"checklist skips link line cut at the bracket",
            linkCut.Truncated&&linkCut.ChecklistDone==1&&linkCut.ChecklistTotal==1,
            "trunc="+linkCut.Truncated+" "+linkCut.ChecklistDone+"/"+linkCut.ChecklistTotal);
        var lineEndCut=DocumentStats.Compute(new TextDocument("- [x] a\n- [ ] b\n- [x] c\n"),0,0,15,true);
        Check(ref all,report,"checklist keeps complete line ending exactly at the cap",
            lineEndCut.Truncated&&lineEndCut.ChecklistDone==1&&lineEndCut.ChecklistTotal==2,
            "trunc="+lineEndCut.Truncated+" "+lineEndCut.ChecklistDone+"/"+lineEndCut.ChecklistTotal);
        string detailsMd="<details>\n<summary>s</summary>\n- [x] d1\n- [ ] d2\n</details>\n"
            +"<details><summary>inline</summary>\n- [x] d3\n</details>\n"
            +"<details>\n<details>\n- [x] nested\n</details>\n</details>\n"
            +"<div>\n<details>\n- [x] div-details\n</details>\n</div>\n"
            +"<details>\n<div>\n- [x] details-div\n</div>\n<pre>\n- [x] details-pre\n</pre>\n```\n- [x] details-fence\n```\n<table><tr><td>\n- [x] details-table\n</td></tr></table>\n</details>\n"
            +"- [ ] after\n"
            +"<details>\n- [x] unclosed\n";
        var detailsStats=DocumentStats.Compute(new TextDocument(detailsMd),0,0,DocumentStats.MaxChars,true);
        Check(ref all,report,"checklist counts details-only blocks and excludes div/pre/fence/table inside details",
            detailsStats.ChecklistDone==4&&detailsStats.ChecklistTotal==6,
            detailsStats.ChecklistDone+"/"+detailsStats.ChecklistTotal);
    }
    static void VerifyIncrementalSelection(ref bool all,StringBuilder report){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var editor=new SourceEditor();var gutter=new TextGutter {Editor=editor};
        try{
            var doc=new TextDocument("ab\r\n\U0001F600cd\r\nef\U0001F601g");
            editor.Document=doc;
            bool ok=true;string mismatch="";
            for(int end=1;end<=doc.TextLength;end++){
                int got=gutter.SelectionCharacters(doc,0,end),exp=TextCount.Characters(doc,0,end);
                if(got!=exp){ok=false;mismatch="fwd 0.."+end+" got="+got+" exp="+exp;break;}
            }
            for(int end=doc.TextLength;ok&&end>=1;end--){
                int got=gutter.SelectionCharacters(doc,0,end),exp=TextCount.Characters(doc,0,end);
                if(got!=exp){ok=false;mismatch="shr 0.."+end+" got="+got+" exp="+exp;break;}
            }
            for(int start=doc.TextLength-1;ok&&start>=0;start--){
                int got=gutter.SelectionCharacters(doc,start,doc.TextLength),exp=TextCount.Characters(doc,start,doc.TextLength);
                if(got!=exp){ok=false;mismatch="rev "+start+"..end got="+got+" exp="+exp;break;}
            }
            for(int start=0;ok&&start<doc.TextLength;start++){
                int got=gutter.SelectionCharacters(doc,start,doc.TextLength),exp=TextCount.Characters(doc,start,doc.TextLength);
                if(got!=exp){ok=false;mismatch="rshr "+start+"..end got="+got+" exp="+exp;break;}
            }
            doc.Insert(2,"XY");
            int afterEdit=gutter.SelectionCharacters(doc,0,6),expEdit=TextCount.Characters(doc,0,6);
            if(ok&&afterEdit!=expEdit){ok=false;mismatch="post-edit got="+afterEdit+" exp="+expEdit;}
            Check(ref all,report,"T1 incremental selection matches TextCount oracle across CRLF/surrogates",ok,ok?"all matched":mismatch);
        }finally{gutter.Editor=null;}
    }
    static void VerifyGutterPairEdits(ref bool all,StringBuilder report){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var editor=new SourceEditor();var gutter=new TextGutter {Editor=editor};
        try{
            var document=new TextDocument("😀X");editor.Document=document;
            int line,column;gutter.LineColumn(3,out line,out column);bool initial=line==1&&column==3;
            document.Insert(1,"a");gutter.LineColumn(4,out line,out column);bool split=column==5;
            document.Remove(1,1);gutter.LineColumn(3,out line,out column);bool joined=column==3;
            Check(ref all,report,"N29-10 cached column after splitting and joining a surrogate pair",initial&&split&&joined,"initial="+initial+" split="+split+" joined="+joined);
            document.Text="a\uDE00X";gutter.LineColumn(1,out line,out column);initial=column==2;
            document.Replace(0,1,"\uD83D");gutter.LineColumn(1,out line,out column);joined=column==2;
            document.Replace(0,1,"a");gutter.LineColumn(1,out line,out column);split=column==2;
            Check(ref all,report,"N29-10 cached column at a surrogate boundary",initial&&joined&&split,"initial="+initial+" joined="+joined+" split="+split);
        }finally{gutter.Editor=null;}
    }
    static void VerifyBalloon(ref bool all,StringBuilder report){
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Cache.SetValue(null,null);
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=800,Height=600};
        try{
            window.Left=-20000;window.Top=-20000;window.Show();window.SetText("alpha beta");window.SetMode(true);LongLineBench.Idle();
            var count=(System.Windows.Documents.Run)typeof(MainWindow).GetField("statusCount",Members).GetValue(window);
            var caret=(System.Windows.Documents.Run)typeof(MainWindow).GetField("statusCaret",Members).GetValue(window);
            var hostSpan=count.Parent as System.Windows.Documents.Span;
            Check(ref all,report,"statusCaret and statusCount share stats tooltip span",hostSpan!=null&&Object.ReferenceEquals(caret.Parent,hostSpan)&&ToolTipService.GetInitialShowDelay(hostSpan)==250&&ToolTipService.GetBetweenShowDelay(hostSpan)==0,
                "span="+(hostSpan!=null)+" sameParent="+(hostSpan!=null&&Object.ReferenceEquals(caret.Parent,hostSpan))+" delay="+(hostSpan==null?-1:ToolTipService.GetInitialShowDelay(hostSpan)));
            var tip=(ToolTip)hostSpan.ToolTip;
            bool lazy=tip.Content==null&&Cache.GetValue(null)==null;
            Check(ref all,report,"no computation before balloon opens",lazy,"before opening="+(lazy?"empty":"populated"));
            typeof(MainWindow).GetMethod("OpenDocumentStats",Members).Invoke(window,new object[]{count,null});
            Check(ref all,report,"opening computes stats",tip.Content is string&&Cache.GetValue(null)!=null,"content="+tip.Content);
            string plainTip=tip.Content as string ?? "";
            Check(ref all,report,"balloon hides checklist when none",plainTip.IndexOf("1/2",StringComparison.Ordinal)<0&&plainTip.IndexOf('%')<0,plainTip);
            var textModeField=typeof(MainWindow).GetField("textMode",Members);
            window.SetText("- [x] done\n- [ ] todo\n");textModeField.SetValue(window,false);LongLineBench.Idle();
            typeof(MainWindow).GetMethod("OpenDocumentStats",Members).Invoke(window,new object[]{count,null});
            string mdTip=tip.Content as string ?? "";
            Check(ref all,report,"balloon shows checklist in MD mode",mdTip.IndexOf("1/2 (50%)",StringComparison.Ordinal)>=0,mdTip);
            textModeField.SetValue(window,true);LongLineBench.Idle();
            typeof(MainWindow).GetMethod("OpenDocumentStats",Members).Invoke(window,new object[]{count,null});
            string txtTip=tip.Content as string ?? "";
            Check(ref all,report,"balloon hides checklist in TXT mode",txtTip.IndexOf("1/2 (50%)",StringComparison.Ordinal)<0,txtTip);
        }finally{
            typeof(MainWindow).GetMethod("StoreSavedBaseline",Members).Invoke(window,new object[]{"- [x] done\n- [ ] todo\n",true});
            window.Close();
        }
    }
    static void Check(ref bool all,StringBuilder report,string name,bool ok,string detail){
        all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');
    }
}
}
