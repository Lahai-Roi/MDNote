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
            var tip=(ToolTip)count.ToolTip;
            bool lazy=tip.Content==null&&Cache.GetValue(null)==null;
            Check(ref all,report,"no computation before balloon opens",lazy,"before opening="+(lazy?"empty":"populated"));
            typeof(MainWindow).GetMethod("OpenDocumentStats",Members).Invoke(window,new object[]{count,null});
            Check(ref all,report,"opening computes stats",tip.Content is string&&Cache.GetValue(null)!=null,"content="+tip.Content);
        }finally{
            typeof(MainWindow).GetMethod("StoreSavedBaseline",Members).Invoke(window,new object[]{"alpha beta",true});
            window.Close();
        }
    }
    static void Check(ref bool all,StringBuilder report,string name,bool ok,string detail){
        all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');
    }
}
}
