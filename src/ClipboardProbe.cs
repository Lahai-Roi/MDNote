using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
namespace MDNote {public partial class MainWindow {
internal static int VerifyClipboard(string outDir){return ClipboardProbe.Run(outDir);}
// #27 probe: copy -> paste through the real DataObject handlers. Only the live surface is
// left: the basic view's clipboards were removed with the rich renderer.
// Samples are generated text. Only RunNativeTextCopy uses the OS clipboard (VM only).
static class ClipboardProbe {
    static StringBuilder report;
    static bool all;
    static MainWindow liveSource,liveTarget;
    internal static int Run(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        report=new StringBuilder("# clipboard-probe\n");all=true;
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        bool old=ProbeDefaults.Live;
        try{
            liveSource=Create();liveTarget=Create();
            RunCases();RunCodeFenceCut();RunMixedCodeSelections();RunWholeDocument();RunBlankLine();RunWord();RunRichEmphasis();RunPrecedence();RunParagraphGaps();RunReadableCopy();RunLiveTableCells();RunMergedTable();RunWordList();RunPasteEscapes();RunRawCopy();RunRawBulkData();RunRectangle();RunCut();RunDragMoveParity();
            RunEagerClipboardContract();
            RunNativeTextCopy();
        }catch(Exception ex){all=false;report.Append("EXCEPTION: ").Append(ex.ToString()).Append('\n');}
        finally{
            CloseWindow(liveSource);CloseWindow(liveTarget);
            ProbeDefaults.Live=old;
        }
        File.WriteAllText(Path.Combine(outDir,"clipboard-probe.txt"),report.ToString(),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir,all?"clipboard-probe-PASS.txt":"clipboard-probe-FAIL.txt"),report.ToString(),new UTF8Encoding(false));
        return all?0:1;
    }
    static void Check(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');}
    static string Show(string value){if(value==null)return "<null>";return "\""+value.Replace("\r","\\r").Replace("\n","\\n")+"\"";}
    static string Canonical(string value){return (value??"").Replace("\r\n","\n").Replace('\r','\n').Trim('\n');}
    static void Use(bool live,Action action){bool old=ProbeDefaults.Live;ProbeDefaults.Live=live;try{action();}finally{ProbeDefaults.Live=old;}}
    static MainWindow Create(){
        bool old=ProbeDefaults.Live;ProbeDefaults.Live=true;
        try{
            var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.SetMode(true);LongLineBench.Idle();
            return window;
        }finally{ProbeDefaults.Live=old;}
    }
    static void CloseWindow(MainWindow window){
        if(window==null)return;
        try{window.saved=window.text;window.savedTextMode=window.PlainText;window.Close();}catch(Exception){}
    }
    // VM only: the same native writer used by code-block and path Copy.
    static void RunNativeTextCopy(){
        var app=Application.Current;
        app.MainWindow=liveSource;
        const string sentinel="R4-01 before copy",expected="R4-01 코드 복사";
        bool seeded=ClipboardRetry.TrySetText(sentinel);
        CloseWindow(liveSource);
        bool closed=new System.Windows.Interop.WindowInteropHelper(liveSource).Handle==IntPtr.Zero;
        bool survivor=new System.Windows.Interop.WindowInteropHelper(liveTarget).Handle!=IntPtr.Zero;
        Check("R4-01.native-copy-fixture",seeded&&closed&&survivor,"seeded="+seeded+", first closed="+closed+", second live="+survivor);
        if(!seeded||!closed||!survivor)return;
        liveSource=null;
        liveTarget.CopyLiveCode(expected);
        string actual;
        bool copied=ClipboardRetry.TryGetText(out actual)&&actual==expected;
        Check("R4-01.native-copy-after-first-close",copied,"second window's code text reached the clipboard="+copied);

        var rich=new DataObject();
        MarkdownClipboard.SetTextFormats(rich,"**rich**");
        MarkdownClipboard.Set(rich,"**rich**",MarkdownClipboard.PayloadKind.InlineMarkdown.WithPlainText("rich"));
        bool richCopied=ClipboardRetry.TrySetDataObject(rich);
        IDataObject richRead;
        bool richOk=richCopied&&ClipboardRetry.TryGetDataObject(out richRead)
            &&(ReadFormat(richRead,DataFormats.UnicodeText) as string)=="**rich**"
            &&ReadMarkdown(richRead)=="**rich**";
        Check("R4-01.rich-after-first-close",richOk,"copied="+richCopied);

        bool reseeded=ClipboardRetry.TrySetText(sentinel);
        CloseWindow(liveTarget);
        bool noWindows=app.Windows.Count==0;
        if(noWindows)liveTarget=null;
        bool keptOnClose=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
        Check("R4-01.no-owner-fixture",reseeded&&noWindows&&keptOnClose,"seeded="+reseeded+", no windows="+noWindows+", payload survived close="+keptOnClose);
        if(!reseeded||!noWindows||!keptOnClose)return;
        bool refused=!ClipboardRetry.TrySetText(expected);
        bool richRefused=!ClipboardRetry.TrySetDataObject(rich);
        bool kept=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
        Check("R4-01.no-owner-preserves-clipboard",refused&&richRefused&&kept,"refused="+refused+", richRefused="+richRefused+", prior text unchanged="+kept);
    }
    static void SetLive(MainWindow window,string text){Use(true,delegate{window.SetText(text);LongLineBench.Idle();});}
    static DataObject LiveCopy(MainWindow window,int start,int length){
        DataObject data=null;
        Use(true,delegate{
            window.source.Select(start,length);
            data=new DataObject();
            window.SourceCopying(window.source.TextArea,new DataObjectCopyingEventArgs(data,false));
        });
        return data;
    }
    static string LivePasteAtEnd(MainWindow window,IDataObject data){return LivePasteAtEnd(window,data,false);}
    static string LivePasteAtEnd(MainWindow window,IDataObject data,bool plain){
        string result="";
        Use(true,delegate{
            window.SetText("");
            window.source.Select(window.source.Document.TextLength,0);
            window.PasteData(data,plain);window.FlushDocumentChanges();LongLineBench.Idle();
            result=Canonical(window.source.Text);
        });
        return result;
    }
    static void Case(string name,string sample,int liveStart,int liveLength,string expected){
        SetLive(liveSource,sample);
        DataObject liveData=LiveCopy(liveSource,liveStart,liveLength);
        string payload=MarkdownClipboard.Get(liveData);
        Check(name+".live-copy",payload==expected,"payload="+Show(payload)+" expected="+Show(expected));
        string got=LivePasteAtEnd(liveTarget,liveData);
        Check(name+".live-to-live",got==expected,"got="+Show(got));
    }
    static void RunCases(){
        string footnote="각주 예시[^1]와 참조 링크 [공식 문서][docs].";
        Case("footnote",footnote+"\n\n[^1]: 각주 본문\n[docs]: https://example.invalid/docs",0,footnote.Length,footnote);
        string link="[예제](https://example.invalid) 링크";
        Case("inline-link",link,0,link.Length,link);
        string styles="**굵게** *기울임* ~~취소~~ <span style=\"color:#D03030\">빨강</span>";
        Case("inline-styles",styles,0,styles.Length,styles);
        string item="- 항목";
        Case("list-item",item,2,item.Length-2,item);
        string nested="- 첫째 항목\n  - 들여쓴 항목\n- 둘째 항목";
        Case("list-nested",nested,2,nested.Length-2,nested);
        string open="- [ ] 할 일";
        Case("task-open",open,6,open.Length-6,open);
        string done="- [x] 끝난 일";
        Case("task-done",done,6,done.Length-6,done);
        string quote="> 인용문입니다.";
        Case("quote",quote,2,quote.Length-2,quote);
        string quoteTwo="> 첫째 인용\n> 둘째 인용";
        Case("quote-two",quoteTwo,2,quoteTwo.Length-2,quoteTwo);
        string heading="## 목록";
        Case("heading",heading,3,heading.Length-3,heading);
        string table="| a | b |\n| --- | --- |\n| 1 | 2 |";
        Case("table",table,0,table.Length,table);
    }
    static void RunCodeFenceCut(){
        const string sample="head\n\n```text\none\ntwo\n```\n\ntail";
        bool old=hideMarkers;
        try{
            foreach(bool basic in new[]{true,false}){
                hideMarkers=basic;
                SetLive(liveSource,sample);liveSource.UpdateLivePreview();liveTarget.UpdateLivePreview();LongLineBench.Idle();
                string mode=basic?".basic":".live";
                int two=sample.IndexOf("two",StringComparison.Ordinal),below=sample.IndexOf("\n\ntail",StringComparison.Ordinal)+1,open=sample.IndexOf("```",StringComparison.Ordinal);
                DataObject data=LiveCopy(liveSource,two,below-two);
                string payload=Canonical(MarkdownClipboard.Get(data)),plain=Canonical(data.GetData(DataFormats.UnicodeText) as string);
                Check("code-fence.below"+mode,payload=="```text\ntwo\n```"&&plain==payload,"payload="+Show(payload)+" text="+Show(plain));
                string exact=MarkdownClipboard.LiveSelection(liveSource.source.Document,two,below-two,false);
                Check("code-fence.below-keeps-delimiter"+mode,exact=="```text\ntwo\n```\n","payload="+Show(exact));
                string got=LivePasteAtEnd(liveTarget,data);
                Check("code-fence.below-paste"+mode,got=="```text\ntwo\n```","got="+Show(got));
                payload=MarkdownClipboard.Get(LiveCopy(liveSource,two,3));
                Check("code-fence.inside"+mode,payload=="two","payload="+Show(payload));
                payload=Canonical(MarkdownClipboard.Get(LiveCopy(liveSource,open,below-open)));
                Check("code-fence.whole"+mode,payload=="```text\none\ntwo\n```","payload="+Show(payload));
                RunFenceBoundaryCopyAndCut(basic,mode);
            }
        }finally{hideMarkers=old;liveSource.UpdateLivePreview();liveTarget.UpdateLivePreview();LongLineBench.Idle();}
    }
    const string MixedCodeSample="```text\none\ntwo\n```\ntail";
    static void RunFenceBoundaryCopyAndCut(bool basic,string mode){
        SetLive(liveSource,MixedCodeSample);
        var source=liveSource.source;
        var closer=source.Document.GetLineByNumber(4);
        bool whole=source.Options.CutCopyWholeLine;
        try{
            source.Options.CutCopyWholeLine=true;
            source.Select(closer.Offset,0);
            var data=new DataObject();
            var args=new DataObjectCopyingEventArgs(data,false);
            liveSource.SourceCopying(source.TextArea,args);
            string payload=MarkdownClipboard.Get(data);
            if(basic)
                Check("r3-closer-whole-line-copy"+mode,!args.CommandCancelled&&source.CaretIndex>=closer.Offset+closer.TotalLength&&payload=="tail",
                    "cancelled="+args.CommandCancelled+" caret="+source.CaretIndex+" payload="+Show(payload));
            else
                Check("r3-closer-whole-line-copy"+mode,!args.CommandCancelled&&payload=="```\n"&&UnicodeOf(data)=="```\r\n",
                    "cancelled="+args.CommandCancelled+" payload="+Show(payload)+" text="+Show(UnicodeOf(data)));
        }finally{source.Options.CutCopyWholeLine=whole;}
        foreach(bool bodyEnd in new[]{false,true}){
            SetLive(liveSource,MixedCodeSample);
            closer=source.Document.GetLineByNumber(4);
            int start=bodyEnd?closer.PreviousLine.EndOffset:closer.Offset;
            source.Select(start,source.Document.TextLength-start);
            DataObject data;
            int calls=CutThroughHook(liveSource,true,out data);
            string payload=data==null?null:MarkdownClipboard.Get(data);
            string remaining=SourceText(liveSource);
            if(basic)
                Check((bodyEnd?"r3-body-eol-cut":"r3-closer-cut")+mode,
                    calls==1&&payload=="tail"&&UnicodeOf(data)=="tail"&&remaining.Contains("one\ntwo")&&!remaining.Contains("tail"),
                    "calls="+calls+" payload="+Show(payload)+" remaining="+Show(remaining));
            else
                Check((bodyEnd?"r3-body-eol-cut":"r3-closer-cut")+mode,
                    calls==0&&remaining==MixedCodeSample,
                    "calls="+calls+" payload="+Show(payload)+" remaining="+Show(remaining));
        }
    }
    static void RunMixedCodeSelections(){
        const string empty="Intro\n~~~python\n~~~\nNext\n~~~js\nx";
        MixedCodeCase("n5.keeps-empty-tilde-fence",empty+"\n~~~",0,empty.Length,empty+"\n~~~");
        const string nested="1. First\n\n   ```js\n   x = 1;\n   ```\n\n2. Second\n\n```py\ny";
        MixedCodeCase("n5.keeps-list-fence-indent",nested+"\n``` ",0,nested.Length,nested+"\n``` ");
        const string whole="---\r\ntitle: Sample\r\n---\n\n1. First\n\n   ~~~js\r\n   ~~~\r\n\nTail\n";
        MixedCodeCase("n5.keeps-front-matter-on-select-all",whole,0,whole.Length,whole);
        const string pre="Intro\n\n<pre>\r\n  a &amp; b\r\n</pre>\n\n  ~~~~ js {#sample}\r\n  x";
        MixedCodeCase("n5.keeps-pre-and-matching-tilde-closer",pre+"\r\n  ~~~~~ ",0,pre.Length,pre+"\r\n  ~~~~~ ");
        MixedCodeCase("n5.completes-a-cut-closer",pre+"\r\n  ~~~~~ ",0,pre.Length+6,pre+"\r\n  ~~~~~ ");
        const string opening="  ~~~~ js {#sample}\r\n  x\r\n  ~~~~~ \nTail";
        MixedCodeCase("n5.completes-a-cut-opener",opening,4,opening.Length-4,opening);
        const string closerStart="```text\none\n```\ntail";
        int closerAt=closerStart.IndexOf("```\ntail",StringComparison.Ordinal);
        MixedCodeCase("n5.r2-closer-start-drops-orphan",closerStart,closerAt,closerStart.Length-closerAt,"tail");
        const string closerToSecond="```text\none\n```\nmiddle\n```js\nx\n```";
        int c2At=closerToSecond.IndexOf("```\nmiddle",StringComparison.Ordinal);
        int c2End=closerToSecond.LastIndexOf('\n');
        MixedCodeCase("n5.r2-closer-start-to-second-fence",closerToSecond,c2At,c2End-c2At,"middle\n```js\nx\n```");
        const string midOpener="hello world\n```python\nprint(1)\n```";
        MixedCodeCase("n5.r2-mid-opener-end-closes",midOpener,5,12," world\n```py\n```");
        const string unclosed="```python\nprint(1)";
        MixedCodeCase("n5.r2-unclosed-mid-opener-no-extend",unclosed,3,unclosed.Length-3,"python\nprint(1)");

        const string d=MixedCodeSample;
        int one=d.IndexOf("one",StringComparison.Ordinal),two=d.IndexOf("two",StringComparison.Ordinal);
        int close=d.LastIndexOf("```",StringComparison.Ordinal),eol=close-1;
        MixedCodeCase("r3-body-eol-to-tail",d,eol,d.Length-eol,"tail");
        MixedCodeCase("r3-body-eol-inside",d,two-1,4,"\ntwo");
        MixedCodeCase("r3-body-eol-to-closer",d,eol,4,"\n```");
        MixedCodeCase("r3-body-eol-more-body",d,two-1,d.Length-two+1,"```text\ntwo\n```\ntail");
        MixedCodeCase("r3-closer-only-break",d,close,4,"```\n");
        MixedCodeCase("r3-closer-only",d,close,3,"```");
        MixedCodeCase("r3-closer-slice-break",d,close+1,3,"``\n");
        MixedCodeCase("r3-closer-mid-to-tail",d,close+1,d.Length-close-1,"tail");
        MixedCodeCase("r3-closer-eol-to-tail",d,close+3,5,"\ntail");
        MixedCodeCase("r3-body-only-break",d,two,4,"two\n");
        MixedCodeCase("r3-body-to-partial-closer",d,two+1,4,"```text\nwo\n```");
        MixedCodeCase("r3-body-to-body",d,one+1,5,"ne\ntw");
        MixedCodeCase("r3-opener-only-break",d,0,one,"```text\n```");
        MixedCodeCase("r3-opener-partial-break",d,1,one-1,"``text\n");
        MixedCodeCase("r3-opener-partial-info",d,0,5,"```te\n```");
        MixedCodeCase("r3-opener-info-to-body",d,3,one-1,"```text\non\n```");
        MixedCodeCase("r3-opener-indent-slice","  ~~~~js\nx\n~~~~",1,7," ~~~~js\n~~~~");
        MixedCodeCase("r3-opener-other-fence","~~~ ```\nx\n~~~",4,3,"```");
        MixedCodeCase("r3-opener-longer-slice","~~~ ~~~~\nx\n~~~",4,4,"~~~~");
        MixedCodeCase("r3-opener-shorter-slice","~~~~js\nx\n~~~~",1,5,"~~~js\n~~~~");
        MixedCodeCase("r3-truncated-body-closes","~~~\n~~~more\n~~~\ntail",0,7,"~~~\n~~~more\n~~~");
        MixedCodeCase("r3-truncated-body-short","~~~~\n~~~more\n~~~~\nx",0,8,"~~~~\n~~~\n~~~~");
        MixedCodeCase("r3-truncated-body-spaces","```\n  ``` x\n```\nz",0,10,"```\n  ``` x\n```");
        MixedCodeCase("r3-body-start-closes","~~~\nab ~~~\n~~~\ntail",7,12,"~~~\nab ~~~\n~~~\ntail");
        MixedCodeCase("r3-body-start-short","~~~~\nab ~~~\n~~~~\ntail",8,13,"~~~~\n~~~\n~~~~\ntail");
        MixedCodeCase("r3-body-slice-only","~~~\n~~~more\n~~~",4,3,"~~~");
        MixedCodeCase("r3-body-half-crlf","~~~\r\nabc\r\n~~~",0,9,"~~~\r\nabc\r\n~~~");
        MixedCodeCase("r3-opener-crlf","~~~\r\nabc\r\n~~~",0,5,"~~~\r\n~~~");
        MixedCodeCase("r3-empty-body-to-tail","~~~\n\n~~~\nx",4,6,"~~~\n\n~~~\nx");
        MixedCodeCase("r3-adjacent-fences","```\nx\n```\n~~~\ny\n~~~",6,9,"~~~\ny\n~~~");
        RunMixedCodeListFlags();
        RunMixedCodeSweep();
    }
    static void MixedCodeCase(string name,string text,int start,int length,string expected){
        var editor=new SourceEditor{Text=text};
        using(var session=MarkdownLivePreview.Attach(editor,new MarkdownLivePreview.Settings{Family="Malgun Gothic",FontSize=16,LinePercent=150})){
            string copied=MarkdownClipboard.LiveSelection(editor.Document,start,length,false);
            Check(name,copied==expected,"payload="+Show(copied)+" expected="+Show(expected));
        }
    }
    static void RunMixedCodeListFlags(){
        const string text="```text\none\n```\n- item";
        var editor=new SourceEditor{Text=text};
        using(var session=MarkdownLivePreview.Attach(editor,new MarkdownLivePreview.Settings{Family="Malgun Gothic",FontSize=16,LinePercent=150})){
            var closer=editor.Document.GetLineByNumber(3);
            foreach(bool extend in new[]{false,true})foreach(bool bodyEnd in new[]{false,true}){
                int start=bodyEnd?closer.PreviousLine.EndOffset:closer.Offset;
                bool startsWithList;
                string copied=MarkdownClipboard.LiveSelection(editor.Document,start,text.Length-start,extend,out startsWithList);
                Check((bodyEnd?"r3-body-eol-list":"r3-closer-list")+" extend="+extend,
                    copied=="- item"&&startsWithList,"payload="+Show(copied)+" list="+startsWithList);
            }
        }
    }
    static void RunMixedCodeSweep(){
        foreach(string text in new[]{MixedCodeSample,"~~~\nab ~~~\n~~~more\n~~~\ntail",
            "```\nx\n```\n~~~\ny\n~~~","a\r\n  ~~~~js\r\nx\r\n ~~~~~ \r\nb"}){
            var editor=new SourceEditor{Text=text};
            using(var session=MarkdownLivePreview.Attach(editor,new MarkdownLivePreview.Settings{Family="Malgun Gothic",FontSize=16,LinePercent=150})){
                var document=editor.Document;
                int total=0,balanced=0,failures=0;
                string failure=null;
                for(int start=0;start<document.TextLength;start++){
                    var first=document.GetLineByOffset(start);
                    var head=MarkdownPlainText.BlockAtKnown(document,first);
                    bool body=head.InFence&&!head.IsFenceLine;
                    for(int end=start+1;end<=document.TextLength;end++){
                        total++;
                        string copied=MarkdownClipboard.LiveSelection(document,start,end-start,false);
                        var last=document.GetLineByOffset(end-1);
                        var tail=MarkdownPlainText.BlockAtKnown(document,last);
                        bool single=first==last||body&&start>first.Offset&&start==first.EndOffset&&first.NextLine==last;
                        bool inside=body&&!tail.IsFenceLine&&head.FenceOpener==tail.FenceOpener;
                        bool ok=!String.IsNullOrEmpty(copied);
                        if(ok&&!single&&!inside){
                            balanced++;
                            string[] lines=MarkdownClipboard.CanonicalNewlines(copied).Split('\n');
                            var state=new MarkdownLivePreview.BlockState();
                            for(int i=0;i<lines.Length;i++){
                                bool opened;
                                state=MarkdownLivePreview.StepPastedBlock(lines,i,null,-1,state,out opened);
                            }
                            ok=state.Fence=='\0';
                        }
                        if(!ok){
                            failures++;
                            if(failure==null)failure=" range="+start+".."+end+" payload="+Show(copied);
                        }
                    }
                }
                Check("r3-mixed-sweep "+Show(text),failures==0&&balanced>0,
                    "ranges="+total+" balance checks="+balanced+" failures="+failures+failure);
            }
        }
    }
    static void RunWholeDocument(){
        string expected="# 제목\n\n본문 **굵게** 문단.";
        SetLive(liveSource,expected);
        DataObject liveData=LiveCopy(liveSource,0,expected.Length);
        Check("whole.live-copy",MarkdownClipboard.Get(liveData)==expected,"payload="+Show(MarkdownClipboard.Get(liveData)));
        string got=LivePasteAtEnd(liveTarget,liveData);
        Check("whole.live-to-live",got==expected,"got="+Show(got));
    }
    // A range that crosses a blank line keeps it; the writer joins blocks with one newline per
    // boundary and the blank paragraph contributes the second one.
    static void RunBlankLine(){
        string expected="첫 문단.\n\n둘째 **문단**.";
        SetLive(liveSource,expected+"\n\n꼬리말");
        DataObject liveData=LiveCopy(liveSource,0,expected.Length);
        Check("blank-line.live-copy",MarkdownClipboard.Get(liveData)==expected,"payload="+Show(MarkdownClipboard.Get(liveData)));
        string got=LivePasteAtEnd(liveTarget,liveData);
        Check("blank-line.live-to-live",got==expected,"got="+Show(got));
    }
    static void RunWord(){
        string html="<html><body><!--StartFragment--><p><b>굵게&nbsp;</b>본문</p><!--EndFragment--></body></html>";
        /* the NBSP after the bold text becomes a space and moves outside the pair (Y1) */
        string expected="**굵게** 본문";
        var data=new DataObject();
        data.SetData(DataFormats.Html,html);data.SetData(DataFormats.UnicodeText,"굵게 본문");
        string got=LivePasteAtEnd(liveTarget,data);
        Check("word.live-paste",got==expected,"got="+Show(got));
        DataObject liveRecopy=LiveCopy(liveTarget,0,expected.Length);
        Check("word.live-recopy",MarkdownClipboard.Get(liveRecopy)==expected,"payload="+Show(MarkdownClipboard.Get(liveRecopy)));
        string repaste=LivePasteAtEnd(liveTarget,liveRecopy);
        Check("word.live-repaste",repaste==expected,"got="+Show(repaste));
    }
    static DataObject RichHtml(string fragment,string plain){
        var data=new DataObject();
        data.SetData(DataFormats.Html,"<html><body><!--StartFragment-->"+fragment+"<!--EndFragment--></body></html>");
        data.SetData(DataFormats.UnicodeText,plain);
        return data;
    }
    static DataObject RichRtf(string rtf,string plain){
        var data=new DataObject();
        data.SetData(DataFormats.Rtf,rtf);data.SetData(DataFormats.UnicodeText,plain);
        return data;
    }
    // Pastes a rich payload at a caret inside the given text (no selection).
    static string LivePasteInto(MainWindow window,string text,int caret,IDataObject data){
        string result="";
        Use(true,delegate{
            window.SetText(text);LongLineBench.Idle();
            window.source.Select(caret,0);LongLineBench.Idle();
            window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
            result=Canonical(window.source.Text);
        });
        return result;
    }
    // Y1: emphasis must not be emitted with whitespace inside its delimiters; Y2: a rich paste
    // inside an existing emphasis run of the same kind must not nest (and close) that pair.
    static void RunRichEmphasis(){
        foreach(int count in new[]{2100,100005})foreach(bool fenced in new[]{false,true}){
            var text=new StringBuilder();
            if(fenced)text.Append("```text\n");
            for(int i=0;i<count;i++)text.Append("line\n");
            int start=text.Length;
            text.Append("- alpha\n- beta");
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument(text.ToString());
            bool startsWithList;
            string copied=MarkdownClipboard.LiveSelection(doc,start,doc.TextLength-start,false,out startsWithList);
            Check("R22-04 list classification count="+count+" fenced="+fenced,
                copied=="- alpha\n- beta"&&startsWithList==!fenced,Show(copied)+" list="+startsWithList);
        }
        var line=new DataObject();
        line.SetData(DataFormats.UnicodeText,"copied\r\n");
        line.SetData("MSDEVLineSelect",new MemoryStream(new byte[]{1}),false);
        string whole=LivePasteInto(liveTarget,"alpha\nbeta","alpha\nbe".Length,line);
        Check("R16-08 whole line inserts above caret line",whole=="alpha\ncopied\nbeta"&&
            liveTarget.source.SelectionStart==liveTarget.source.Document.GetLineByNumber(3).Offset+2,Show(whole));
        MainWindow txt=Create();
        try{
            txt.textMode=true;txt.SetText("alpha\nbeta");LongLineBench.Idle();txt.SetMode(true);LongLineBench.Idle();
            txt.source.Select(txt.source.Document.GetLineByNumber(2).Offset+2,0);
            txt.PasteData(line,false);txt.FlushDocumentChanges();LongLineBench.Idle();
            string value=Canonical(txt.source.Text);
            Check("R16-08 whole line also works in TXT",txt.PlainText&&value=="alpha\ncopied\nbeta"&&
                txt.source.SelectionStart==txt.source.Document.GetLineByNumber(3).Offset+2,Show(value));
            SetLive(liveSource,"**bold**");
            DataObject boldCopy=LiveCopy(liveSource,0,8);
            txt.SetText("head ");LongLineBench.Idle();txt.source.Select(5,0);
            txt.PasteData(boldCopy,true);txt.FlushDocumentChanges();LongLineBench.Idle();
            Check("R38-01 plain paste into TXT drops Markdown markers",Canonical(txt.source.Text)=="head bold",Show(Canonical(txt.source.Text)));
            txt.SetText("head ");LongLineBench.Idle();txt.source.Select(5,0);
            txt.PasteData(boldCopy,false);txt.FlushDocumentChanges();LongLineBench.Idle();
            Check("R38-01 normal paste into TXT keeps Markdown source",Canonical(txt.source.Text)=="head **bold**",Show(Canonical(txt.source.Text)));
            DataObject boldLine=LiveCopy(liveSource,0,8);
            boldLine.SetData("MSDEVLineSelect",new MemoryStream(new byte[]{1}),false);
            txt.SetText("alpha\nbeta");LongLineBench.Idle();txt.source.Select(txt.source.Document.GetLineByNumber(2).Offset+2,0);
            txt.PasteData(boldLine,true);txt.FlushDocumentChanges();LongLineBench.Idle();
            Check("R38-01 plain whole-line paste into TXT drops Markdown markers",Canonical(txt.source.Text)=="alpha\nbold\nbeta",Show(Canonical(txt.source.Text)));
            txt.SetText("ab12cd\nab34cd");LongLineBench.Idle();
            var txtArea=txt.source.TextArea;
            txtArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(txtArea,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(2,5));
            LongLineBench.Idle();
            txt.PasteData(boldCopy,true);txt.FlushDocumentChanges();LongLineBench.Idle();
            Check("R38-01 plain rectangle paste into TXT drops Markdown markers",Canonical(txt.source.Text)=="abboldcd\nabboldcd",Show(Canonical(txt.source.Text)));
            Use(true,delegate{
                liveTarget.SetText("```text\n\n```");LongLineBench.Idle();
                liveTarget.source.Select(liveTarget.source.Document.GetLineByNumber(2).Offset,0);
                liveTarget.PasteData(boldCopy,true);liveTarget.FlushDocumentChanges();LongLineBench.Idle();
                Check("R38-01 plain paste into fenced code drops Markdown markers",Canonical(liveTarget.source.Text)=="```text\nbold\n```",Show(Canonical(liveTarget.source.Text)));
                liveTarget.SetText("```text\n\n```");LongLineBench.Idle();
                liveTarget.source.Select(liveTarget.source.Document.GetLineByNumber(2).Offset,0);
                liveTarget.PasteData(boldCopy,false);liveTarget.FlushDocumentChanges();LongLineBench.Idle();
                Check("R38-01 normal paste into fenced code keeps Markdown source",Canonical(liveTarget.source.Text)=="```text\n**bold**\n```",Show(Canonical(liveTarget.source.Text)));
                liveTarget.SetText("`a`");LongLineBench.Idle();
                liveTarget.source.Select(2,0);
                liveTarget.PasteData(boldCopy,true);liveTarget.FlushDocumentChanges();LongLineBench.Idle();
                Check("R38-01 plain paste into inline code drops Markdown markers",Canonical(liveTarget.source.Text)=="`abold`",Show(Canonical(liveTarget.source.Text)));
            });
        }finally{CloseWindow(txt);}
        var literal=new DataObject();
        literal.SetData(DataFormats.UnicodeText,"a == b");
        string highlight=LivePasteInto(liveTarget,"==check this==","==check ".Length,literal);
        Check("R17-02 highlight survives single-line paste",highlight=="==check a \\=\\= bthis==",Show(highlight));
        literal.SetData(DataFormats.UnicodeText,"foo</span>");
        const string colorHead="<span style=\"color:red\">hello ";
        string color=LivePasteInto(liveTarget,colorHead+"world</span>",colorHead.Length,literal);
        Check("R17-02 pasted end tag does not close destination span",color==colorHead+"fooworld</span>",Show(color));
        string draft=LivePasteInto(liveTarget,"release",7,RichHtml("<p><strong>(draft)</strong></p>","(draft)"));
        Check("S18-06 adjacent pasted punctuation stays bold",draft=="release<strong>(draft)</strong>",Show(draft));
        Use(true,delegate{
            liveTarget.SetText("**alpha**");LongLineBench.Idle();
            bool handled=liveTarget.PasteDropAt(RichHtml("<p><b>X</b></p>","X"),false,4);
            liveTarget.FlushDocumentChanges();LongLineBench.Idle();
            string dropped=Canonical(liveTarget.source.Text);
            Check("R22-10 drop shares destination paste formatting",handled&&dropped=="**alXpha**",Show(dropped));
        });
        string got=LivePasteAtEnd(liveTarget,RichHtml("<p><b>Word </b><span style=\"color:#C00000\">문서</span> 본문</p>","Word 문서 본문"));
        Check("rich.trailing-space",got=="**Word** <span style=\"color:#C00000\">문서</span> 본문","got="+Show(got));
        got=LivePasteAtEnd(liveTarget,RichHtml("<p>x<b> y </b>z</p>","x y z"));
        Check("rich.leading-trailing-space",got=="x **y** z","got="+Show(got));
        got=LivePasteAtEnd(liveTarget,RichHtml("<p>a<b> </b>b</p>","a b"));
        Check("rich.empty-run",got=="a b","got="+Show(got));
        got=LivePasteAtEnd(liveTarget,RichRtf("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Malgun Gothic;}}\\f0\\fs24 \\b word \\b0 tail}","word tail"));
        Check("rich.rtf-trailing-space",got=="**word** tail","got="+Show(got));
        got=LivePasteInto(liveTarget,"**굵은글자** 중간",6,RichHtml("<p><b>plain</b> text</p>","plain text"));
        Check("rich.bold-inside-bold",got=="**굵은글자plain text** 중간","got="+Show(got));
        got=LivePasteInto(liveTarget,"**굵은글자**",4,RichHtml("<p><i>it</i></p>","it"));
        Check("rich.italic-inside-bold",got=="**굵은*it*글자**","got="+Show(got));
        got=LivePasteInto(liveTarget,"**굵은글자**",6,RichHtml("<p><i>it</i></p>","it"));
        Check("rich.italic-at-bold-close-edge",got=="**굵은글자*it***","got="+Show(got));
        got=LivePasteInto(liveTarget,"*기울임글자* 끝",6,RichHtml("<p><i>it</i> x</p>","it x"));
        Check("rich.italic-inside-italic",got=="*기울임글자it x* 끝","got="+Show(got));
        got=LivePasteInto(liveTarget,"~~취소글자~~",5,RichHtml("<p><s>gone</s></p>","gone"));
        Check("rich.strike-inside-strike",got=="~~취소글gone자~~","got="+Show(got));
        got=LivePasteInto(liveTarget,"**굵은글자** 중간",6,RichRtf("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Malgun Gothic;}}\\f0\\fs24 plain \\b bold\\b0{} text}","plain bold text"));
        Check("rich.rtf-inside-bold",got=="**굵은글자plain bold text** 중간","got="+Show(got));
        var underlined=RichHtml("<p><u>X</u></p>","X");
        got=LivePasteInto(liveTarget,"<ins>ab</ins>",6,underlined);
        Check("rich.underline-inside-ins",got=="<ins>aXb</ins>","got="+Show(got));
        got=LivePasteInto(liveTarget,"<u>ab</u>",4,underlined);
        Check("rich.underline-inside-u",got=="<u>aXb</u>","got="+Show(got));
        got=LivePasteAtEnd(liveTarget,underlined);
        Check("rich.underline-does-not-leak",got=="<ins>X</ins>","got="+Show(got));
    }
    // #18: every paste path separates source paragraphs with exactly one blank line, while a
    // line break inside a paragraph stays a single line break.
    static void RunParagraphGaps(){
        string html="<html><body><!--StartFragment--><h1>제목</h1><p>부제</p><p>본문</p><!--EndFragment--></body></html>";
        var rich=new DataObject();
        rich.SetData(DataFormats.Html,html);rich.SetData(DataFormats.UnicodeText,"제목\r\n부제\r\n본문");
        string expected="# 제목\n\n부제\n\n본문";
        string got=LivePasteAtEnd(liveTarget,rich);
        Check("gaps.word-to-live",got==expected,"got="+Show(got));
        string text="제목\r\n\r\n부제\r\n\r\n본문";
        var plain=new DataObject();plain.SetData(DataFormats.UnicodeText,text);
        string plainExpected="제목\n\n부제\n\n본문";
        got=LivePasteAtEnd(liveTarget,plain,true);
        Check("gaps.text-plain-to-live",got==plainExpected,"got="+Show(got));
        // A single line break inside a paragraph stays inside it.
        string lines="첫 줄\r\n둘째 줄\r\n\r\n새 문단",linesExpected="첫 줄\n둘째 줄\n\n새 문단";
        var soft=new DataObject();soft.SetData(DataFormats.UnicodeText,lines);
        got=LivePasteAtEnd(liveTarget,soft,true);
        Check("gaps.text-linebreak-to-live",got==linesExpected,"got="+Show(got));
        // <br> stays inside the paragraph; the sibling paragraph gets the blank line.
        var br=new DataObject();
        br.SetData(DataFormats.Html,"<html><body><!--StartFragment--><p>제목<br>둘째 줄</p><p>본문</p><!--EndFragment--></body></html>");
        string brExpected="제목\n둘째 줄\n\n본문";
        got=LivePasteAtEnd(liveTarget,br);
        Check("gaps.br-html-to-live",got==brExpected,"got="+Show(got));
    }
    // #22: copy without formatting keeps nested list indentation and the task state.
    static void RunReadableCopy(){
        string sample="## 제목\n\n- 첫째 항목\n  1. 하위 항목\n- [ ] 할 일\n- [x] 끝난 일\n\n> 인용문입니다.\n\n본문입니다.";
        SetLive(liveSource,sample);
        string live=null;
        Use(true,delegate{
            liveSource.source.Select(0,liveSource.source.Document.TextLength);
            live=Canonical(MarkdownPlainText.Convert(liveSource.source.SelectedText));
        });
        string liveExpected="제목\n\n- 첫째 항목\n  1. 하위 항목\n☐ 할 일\n☑ 끝난 일\n\n인용문입니다.\n\n본문입니다.";
        Check("readable.live-nested-task",live==liveExpected,"payload="+Show(live)+" expected="+Show(liveExpected));
    }
    static void RunPrecedence(){
        string expected="각주 예시[^1]와 참조 링크 [공식 문서][docs].";
        SetLive(liveSource,expected+"\n\n[^1]: 각주 본문\n[docs]: https://example.invalid/docs");
        DataObject liveData=LiveCopy(liveSource,0,expected.Length);
        string liveUnicode=liveData.GetDataPresent(DataFormats.UnicodeText)?liveData.GetData(DataFormats.UnicodeText) as string:null;
        Check("precedence.live-unicode-text",liveUnicode==expected.Replace("\n","\r\n"),"unicode="+Show(liveUnicode));
        // The Markdown payload wins over the HTML fragment on the live surface too.
        var data=new DataObject();
        MarkdownClipboard.Set(data,expected);
        data.SetData(DataFormats.Html,"<html><body><!--StartFragment--><span style='color:#2563D2'>1</span><!--EndFragment--></body></html>");
        string got=LivePasteAtEnd(liveTarget,data);
        Check("precedence.live-beats-html",got==expected,"got="+Show(got));
    }
    // Stage 4: a selection through live table cells copies the basic view's projection (one cell
    // keeps its clipped text, several cells become a fragment with only those columns and the
    // table's own delimiter row), and a paste/cut inside a cell keeps the "|" delimiters while a
    // pasted line becomes a cell break. Nothing reads or writes the real clipboard: the cut payload
    // is captured through LiveTableCutHook.
    static void RunLiveTableCells(){
        string table="| a | b |\n| --- | --- |\n| c | d |";
        string expected="| c | d |\n| --- | --- |";
        Use(true,delegate{
            liveSource.SetText(table+"\n\ntail");LongLineBench.Idle();
            var document=liveSource.source.Document;var row=document.GetLineByNumber(3);var info=liveSource.livePreview.Info(row);
            int c0=row.Offset+info.Cells[0].Start,e1=row.Offset+info.Cells[1].End;
            DataObject cells=LiveCopy(liveSource,c0,e1-c0);
            Check("table-cells.live-copy",MarkdownClipboard.Get(cells)==expected,"payload="+Show(MarkdownClipboard.Get(cells))+" expected="+Show(expected));
            string unicode=cells.GetDataPresent(DataFormats.UnicodeText)?cells.GetData(DataFormats.UnicodeText) as string:null;
            Check("table-cells.live-unicode",unicode==expected.Replace("\n","\r\n"),"unicode="+Show(unicode));
            DataObject one=LiveCopy(liveSource,c0,1);
            Check("table-cells.live-copy-one-cell",MarkdownClipboard.Get(one)=="c","payload="+Show(MarkdownClipboard.Get(one)));
            // A whole-line selection (triple click, or CutCopyWholeLine's TotalLength) ends exactly
            // where the next row starts: that row holds no selected character and must not become
            // an extra empty row; a selection that ends inside it still keeps its touched cell.
            var headerLine=document.GetLineByNumber(1);var bodyLine=document.GetLineByNumber(3);
            DataObject lineEnd=LiveCopy(liveSource,headerLine.Offset,bodyLine.Offset-headerLine.Offset);
            Check("table-cells.live-copy-row-end",MarkdownClipboard.Get(lineEnd)=="| a | b |\n| --- | --- |","payload="+Show(MarkdownClipboard.Get(lineEnd)));
            DataObject partialRow=LiveCopy(liveSource,headerLine.Offset,bodyLine.Offset+3-headerLine.Offset);
            Check("table-cells.live-copy-row-partial",MarkdownClipboard.Get(partialRow)=="| a | b |\n| --- | --- |\n| c |  |","payload="+Show(MarkdownClipboard.Get(partialRow)));
            // The same boundary at the selection start: the header row ends where this selection
            // begins, so none of its cells are selected and the fragment starts at the body row.
            int rowStart=headerLine.Offset+headerLine.Length;
            DataObject fromRowEnd=LiveCopy(liveSource,rowStart,bodyLine.Offset+bodyLine.Length-rowStart);
            Check("table-cells.live-copy-row-start",MarkdownClipboard.Get(fromRowEnd)=="| c | d |\n| --- | --- |","payload="+Show(MarkdownClipboard.Get(fromRowEnd)));
            liveSource.SetText("| a | b |\n| ---: | --- |\n| c | d |");LongLineBench.Idle();
            document=liveSource.source.Document;row=document.GetLineByNumber(3);info=liveSource.livePreview.Info(row);
            DataObject aligned=LiveCopy(liveSource,row.Offset+info.Cells[0].Start,info.Cells[1].End-info.Cells[0].Start);
            Check("table-cells.live-copy-alignment",MarkdownClipboard.Get(aligned)=="| c | d |\n| ---: | --- |","payload="+Show(MarkdownClipboard.Get(aligned)));
        });
        Use(true,delegate{
            liveSource.SetText(table);LongLineBench.Idle();
            var document=liveSource.source.Document;var row=document.GetLineByNumber(3);var info=liveSource.livePreview.Info(row);
            liveSource.source.Select(row.Offset+info.Cells[0].End,0);LongLineBench.Idle();
            var data=new DataObject();data.SetData(DataFormats.UnicodeText,"x\ny");
            liveSource.PasteData(data,false);liveSource.FlushDocumentChanges();LongLineBench.Idle();
            string got=Canonical(liveSource.text);
            Check("table-cells.live-paste-newline",got=="| a | b |\n| --- | --- |\n| cx<br>y | d |","text="+Show(got));
        });
        Use(true,delegate{
            liveSource.SetText(table);LongLineBench.Idle();
            var document=liveSource.source.Document;var row=document.GetLineByNumber(3);var info=liveSource.livePreview.Info(row);
            liveSource.source.Select(row.Offset+info.Cells[0].End,0);LongLineBench.Idle();
            var data=new DataObject();data.SetData(DataFormats.UnicodeText,"a\tb");
            liveSource.PasteData(data,false);liveSource.FlushDocumentChanges();LongLineBench.Idle();
            string got=Canonical(liveSource.text);
            Check("table-cells.live-paste-tab",got=="| a | b |\n| --- | --- |\n| ca\tb | d |","text="+Show(got));
        });
        Use(true,delegate{
            liveSource.SetText(table);LongLineBench.Idle();
            var document=liveSource.source.Document;var row=document.GetLineByNumber(3);var info=liveSource.livePreview.Info(row);
            liveSource.source.Select(row.Offset+info.Cells[0].Start,info.Cells[1].End-info.Cells[0].Start);LongLineBench.Idle();
            var data=new DataObject();data.SetData(DataFormats.UnicodeText,"Q");
            liveSource.PasteData(data,false);liveSource.FlushDocumentChanges();LongLineBench.Idle();
            string got=Canonical(liveSource.text);
            Check("table-cells.live-paste-over-cells",got=="| a | b |\n| --- | --- |\n| Q |  |","text="+Show(got));
        });
        Use(true,delegate{
            liveSource.SetText(table);LongLineBench.Idle();
            var document=liveSource.source.Document;var row=document.GetLineByNumber(3);var info=liveSource.livePreview.Info(row);
            liveSource.source.Select(row.Offset+info.Cells[0].Start,info.Cells[1].End-info.Cells[0].Start);LongLineBench.Idle();
            DataObject captured=null;
            Action<DataObject> previous=LiveTableCutHook;
            LiveTableCutHook=delegate(DataObject data){captured=data;};
            try{liveSource.source.Cut();}finally{LiveTableCutHook=previous;}
            liveSource.FlushDocumentChanges();LongLineBench.Idle();
            Check("table-cells.live-cut-copy",captured!=null&&MarkdownClipboard.Get(captured)==expected,"payload="+Show(captured==null?null:MarkdownClipboard.Get(captured)));
            string got=Canonical(liveSource.text);
            Check("table-cells.live-cut-keeps-pipes",got=="| a | b |\n| --- | --- |\n|  |  |","text="+Show(got));
            liveSource.Undo();liveSource.FlushDocumentChanges();LongLineBench.Idle();
            Check("table-cells.live-cut-undo",Canonical(liveSource.text)==table,"text="+Show(Canonical(liveSource.text)));
        });
    }
    // #5: a Word/Excel table with merged cells must still become a table: colspan fills its extra
    // columns with empty cells and a rowspan keeps its column empty on the rows it continues into.
    // Print and TXT cut or pad a data row to the header's cell count so the columns never shift.
    static void RunMergedTable(){
        string fragment="<table><tr><th colspan=\"2\">제목</th></tr><tr><td rowspan=\"2\">a</td><td>b</td></tr><tr><td>c</td></tr></table>";
        string expected="| 제목 |  |\n| --- | --- |\n| a | b |\n|  | c |";
        string converted=ClipboardMarkdown("<html><body><!--StartFragment-->"+fragment+"<!--EndFragment--></body></html>");
        Check("merged-table.convert",converted==expected,"got="+Show(converted));
        string pasted=LivePasteAtEnd(liveTarget,RichHtml(fragment,"제목 a b c"));
        Check("merged-table.live-paste",pasted==expected,"got="+Show(pasted));
        string uneven="| a | b |\n| --- | --- |\n| 1 | 2 | 3 |\n| 4 |";
        string shown="a\tb\n1\t2\n4\t";
        string printed=ReadableText(Markdown.Parse(uneven,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,""));
        Check("merged-table.print-fits",printed==shown,"printed="+Show(printed));
        string text=MarkdownPlainText.Convert(uneven);
        Check("merged-table.txt-fits",text==shown,"txt="+Show(text));
    }
    // #15: Word list paragraphs (mso-list) become Markdown list items, numbered from the hidden
    // label, nested by the mso-list level, with the "·" marker span dropped.
    static void RunWordList(){
        string fragment="<p class=MsoListParagraphCxSpFirst style='margin-left:36.0pt;mso-list:l0 level1 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>&#183;<span>&nbsp;&nbsp;</span></span><![endif]>첫째 항목</p>\r\n"
            +"<p class=MsoListParagraphCxSpMiddle style='margin-left:72.0pt;mso-list:l0 level2 lfo1'><![if !supportLists]><span style='mso-list:Ignore'>o<span>&nbsp;</span></span><![endif]>둘째 단계</p>\r\n"
            +"<p class=MsoListParagraphCxSpLast style='mso-list:l1 level1 lfo2'><![if !supportLists]><span style='mso-list:Ignore'>1.<span>&nbsp;</span></span><![endif]>번호 항목</p>";
        string expected="- 첫째 항목\n  - 둘째 단계\n1. 번호 항목";
        string converted=ClipboardMarkdown("<html><body><!--StartFragment-->"+fragment+"<!--EndFragment--></body></html>");
        Check("word-list.convert",converted==expected,"got="+Show(converted));
        string pasted=LivePasteAtEnd(liveTarget,RichHtml(fragment,"첫째 항목 둘째 단계 번호 항목"));
        Check("word-list.live-paste",pasted==expected,"got="+Show(pasted));
    }
    // #4: the escapes the rich paste writes ("\_", "\*", "\\") show the literal character in
    // print and in TXT, and an RTF paste writes a literal backslash as "\\" so it round-trips.
    // 11-01 user decision (HtmlPaste.RelaxPasteBrackets): a line keeps its "[" and "]" unescaped
    // when it reads back the same, so the live paste writes "[1]" and not "\[1\]".
    static void RunPasteEscapes(){
        string fragment="<p>see [1] and a_b *c* C:\\path</p>";
        string expected="see [1] and a\\_b \\*c\\* C:\\\\path";
        string pasted=LivePasteAtEnd(liveTarget,RichHtml(fragment,"see [1] and a_b *c* C:\\path"));
        Check("escapes.source",pasted==expected,"got="+Show(pasted));
        string paired=MainWindow.HtmlPasteProbeMarkdown("<p>use `max_retries` and ``a *b* ` c`` and `&amp;` and `&amp;amp;` outside_a &amp;amp;</p>",true);
        Check("escapes.paired-code",paired==@"use `max_retries` and ``a *b* ` c`` and `&` and `&amp;` outside\_a \&amp;","got="+Show(paired));
        string unpaired=MainWindow.HtmlPasteProbeMarkdown("<p>use `max_retries</p>",true);
        Check("escapes.unpaired-code",unpaired==@"use \`max\_retries","got="+Show(unpaired));
        string mixed=MainWindow.HtmlPasteProbeMarkdown("<p>`a_b` then `c</p>",true);
        Check("escapes.unpaired-cancels-line",mixed==@"\`a\_b\` then \`c","got="+Show(mixed));
        string shown="see [1] and a_b *c* C:\\path";
        string printed=ReadableText(Markdown.Parse(expected,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,""));
        Check("escapes.print",printed==shown,"printed="+Show(printed));
        string text=MarkdownPlainText.Convert(expected);
        Check("escapes.txt",text==shown,"txt="+Show(text));
        string rtf="{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Malgun Gothic;}}\\f0\\fs24 C:\\\\path \\\\[x\\\\]}";
        string expectedRtf="C:\\\\path \\\\&#91;x\\\\&#93;";
        string rtfPasted=LivePasteAtEnd(liveTarget,RichRtf(rtf,"C:\\path \\[x\\]"));
        Check("escapes.rtf-source",rtfPasted==expectedRtf,"got="+Show(rtfPasted));
        string rtfShown="C:\\path \\[x\\]";
        Check("escapes.rtf-print",ReadableText(Markdown.Parse(rtfPasted,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,""))==rtfShown,"printed="+Show(ReadableText(Markdown.Parse(rtfPasted,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,""))));
        Check("escapes.rtf-txt",MarkdownPlainText.Convert(rtfPasted)==rtfShown,"txt="+Show(MarkdownPlainText.Convert(rtfPasted)));
    }
    // Raw source mode ("원문 편집": the preview detached) copies the literal source, so a selection
    // that starts at a line's first character keeps its list/quote/heading marker without any
    // preview data.
    static void RunRawCopy(){
        string sample="- 항목\n> 인용\n## 제목";
        SetLive(liveSource,sample);
        liveSource.loading=true;liveSource.preview.IsChecked=true;liveSource.loading=false;liveSource.SwitchSurface();LongLineBench.Idle();
        Check("raw-copy.raw-mode",liveSource.CodeMode&&liveSource.editing&&!liveSource.LivePreviewAttached,"code="+liveSource.CodeMode+", editing="+liveSource.editing+", attached="+liveSource.LivePreviewAttached);
        string[] expected={"- 항목","> 인용","## 제목"};
        for(int i=0;i<expected.Length;i++){
            var line=liveSource.source.Document.GetLineByNumber(i+1);
            DataObject data=LiveCopy(liveSource,line.Offset,line.Length);
            Check("raw-copy.line-"+(i+1),MarkdownClipboard.Get(data)==expected[i],"payload="+Show(MarkdownClipboard.Get(data))+" expected="+Show(expected[i]));
        }
    }
    static void RunRawBulkData(){
        const string line="# title **bold**";
        SetLive(liveSource,line);
        var area=liveSource.source.TextArea;
        liveSource.source.Select(0,line.Length);
        DataObject drag=area.Selection.CreateDataObject(area);
        liveSource.SourceCopying(area,new DataObjectCopyingEventArgs(drag,true));
        string dropped="";
        bool oldHide=hideMarkers;
        try{
            hideMarkers=true;liveTarget.UpdateLivePreview();LongLineBench.Idle();
            Use(true,delegate{
                liveTarget.SetText("");LongLineBench.Idle();
                liveTarget.PasteDropAt(drag,false,0);liveTarget.FlushDocumentChanges();LongLineBench.Idle();
                dropped=Canonical(liveTarget.source.Text);
            });
        }finally{hideMarkers=oldHide;liveTarget.UpdateLivePreview();LongLineBench.Idle();}
        Check("raw-bulk.drag-to-basic",!liveSource.LivePreviewAttached&&!drag.GetDataPresent(DataFormats.Html,false)&&dropped==line,"attached="+liveSource.LivePreviewAttached+", got="+Show(dropped));

        var bulk=new StringBuilder(line);
        while(bulk.Length<=MarkdownClipboard.MaxCopyChars)bulk.Append('\n').Append('x',1000);
        string text=bulk.ToString();
        SetLive(liveSource,text);
        liveSource.source.Select(0,text.Length);
        DataObject big=area.Selection.CreateDataObject(area);
        liveSource.SourceCopying(area,new DataObjectCopyingEventArgs(big,false));
        string pasted=LivePasteAtEnd(liveTarget,big);
        Check("raw-bulk.copy-over-limit",MarkdownClipboard.Get(big)==null&&!big.GetDataPresent(DataFormats.Html,false)&&pasted==text,"length="+pasted.Length+", starts="+Show(pasted.Substring(0,Math.Min(40,pasted.Length))));

        MainWindow txt=Create();
        try{
            txt.textMode=true;txt.SetText(line);LongLineBench.Idle();txt.SetMode(true);LongLineBench.Idle();
            var txtArea=txt.source.TextArea;
            txt.source.Select(0,line.Length);
            DataObject plain=txtArea.Selection.CreateDataObject(txtArea);
            txt.SourceCopying(txtArea,new DataObjectCopyingEventArgs(plain,true));
            string escaped=LivePasteAtEnd(liveTarget,plain);
            Check("raw-bulk.txt-still-escaped",txt.PlainText&&plain.GetDataPresent(DataFormats.Html,false)&&escaped=="\\# title \\*\\*bold\\*\\*","got="+Show(escaped));
        }finally{CloseWindow(txt);}
    }
    // Sol r2 #5: an Alt+drag rectangle over three rows (two columns each) with text outside it on
    // every row. Copy without formatting, the Markdown copy, both pastes and the link command touch
    // the rectangle's cells only; one undo takes a paste back. The rows share their outside text and
    // the cells are digits, so the corners land on the same columns in a proportional font. Nothing
    // here reads or writes the system clipboard (a DataObject in, a string out).
    const string RectangleSample="ab12cd\nab34cd\nab56cd";
    static void RunRectangle(){
        Use(true,delegate{
            MainWindow window=liveTarget;
            string rows=SetRectangle(window);
            Check("rectangle.rows",rows=="12|34|56","rows="+Show(rows)+", type="+window.source.TextArea.Selection.GetType().Name);
            if(rows!="12|34|56")return;
            Check("rectangle.multi-row",window.MultiRowRectangle(),"surrounding="+window.source.SelectionStart+"+"+window.source.SelectionLength);
            string readable=window.ReadableSelectionText();
            Check("rectangle.copy-plain",Canonical(readable)=="12\n34\n56","readable="+Show(readable));
            var copied=new DataObject();
            window.SourceCopying(window.source.TextArea,new DataObjectCopyingEventArgs(copied,false));
            Check("rectangle.copy-markdown-rows-only",MarkdownClipboard.Get(copied)=="12\n34\n56","payload="+Show(MarkdownClipboard.Get(copied)));
            RectanglePaste(window,"rectangle.paste-one-line","X",false,"abXcd\nabXcd\nabXcd");
            RectanglePaste(window,"rectangle.paste-rows","P\nQ\nR",false,"abPcd\nabQcd\nabRcd");
            RectanglePaste(window,"rectangle.paste-plain-one-line","X",true,"abXcd\nabXcd\nabXcd");
            RectanglePaste(window,"rectangle.paste-plain-rows","P\nQ\nR",true,"abPcd\nabQcd\nabRcd");
            RectangleRowCount(window,"rectangle.paste-rect-3rows-into-2","abxxcd\nabyycd",2,"12\n34\n",true,"ab12cd\nab34cd");
            RectangleRowCount(window,"rectangle.paste-3rows-into-2","ab12cd\nab34cd",2,"P\nQ\nR",false,"abPcd\nabQcd");
            RectangleRowCount(window,"rectangle.paste-2rows-into-3","ab12cd\nab34cd\nab56cd",3,"P\nQ",false,"abPcd\nabQcd\nabcd");
            // Sol r9 #4: U+2028 is a line break to the editor, so it ends a row like LF (it split the second slice's row)
            RectangleRowCount(window,"rectangle.paste-unicode-separator","abXXcd\nabYYcd\nabZZcd",3,"P\nQ"+(char)0x2028+"R",false,"abPcd\nabQcd\nabRcd");
            // Sol r9 #1: Enter / Shift+Enter over a rectangle empties every slice and breaks the line at the top-left corner
            RectangleEnter(window,"rectangle.enter",System.Windows.Documents.EditingCommands.EnterParagraphBreak);
            RectangleEnter(window,"rectangle.shift-enter",System.Windows.Documents.EditingCommands.EnterLineBreak);
            SetRectangle(window);
            bool rejects=window.LinkRejectsSelection();
            Check("rectangle.link-rejects",rejects,"multiRow="+window.MultiRowRectangle());
            // LiveLink is called only after its refusal is known: otherwise its address dialog would
            // wait for input in this hidden run.
            if(rejects){
                bool taken=window.LiveLink();LongLineBench.Idle();
                Check("rectangle.link-does-nothing",taken&&window.source.Text==RectangleSample&&window.source.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection,
                    "taken="+taken+", text="+Show(window.source.Text)+", type="+window.source.TextArea.Selection.GetType().Name);
            }
            // A one-row rectangle is its own span and keeps the ordinary paths.
            window.SetText(RectangleSample);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(2,3),new ICSharpCode.AvalonEdit.TextViewPosition(2,5));
            LongLineBench.Idle();
            Check("rectangle.one-row-is-ordinary",!window.MultiRowRectangle()&&!window.LinkRejectsSelection(),"type="+area.Selection.GetType().Name);
        });
        RunRectangleCopyRoundTrip();
        RunRectangleOverTable();
        RectangleRefusalNotice(liveSource,"raw");
        RectangleRefusalNotice(liveTarget,"live");
        RectangleOverFence(liveTarget);
        RectangleCaretPaste(liveSource,"raw");
        bool oldHide=hideMarkers;
        try{
            foreach(bool basic in new[]{false,true}){
                hideMarkers=basic;liveTarget.UpdateLivePreview();LongLineBench.Idle();
                RectangleCaretPaste(liveTarget,basic?"basic":"live");
                if(basic)RectangleHiddenVisualPadding(liveTarget);
                else RectangleTab(liveTarget,"live");
            }
        }finally{hideMarkers=oldHide;liveTarget.UpdateLivePreview();LongLineBench.Idle();}
        RectangleTab(liveSource,"raw");
        RectangleVirtualPadding(liveSource);
        RectangleMoveEmptyFirst(liveSource);
    }
    static void RectangleRefusalNotice(MainWindow window,string mode){
        foreach(bool plain in new[]{false,true}){
            if(!SetTableRectangle(window)){Check("N29-10.rectangle-notice."+mode+"."+plain,false,"rectangle setup failed");continue;}
            window.History.Clear();window.ClearStatusNotice();
            var selection=window.source.TextArea.Selection;
            window.PasteData(new DataObject(DataFormats.UnicodeText,"X\nY"),plain);
            string notice=window.statusNotice;
            bool shown=notice==window.T("이 항목은 구조에 걸려 바꿀 수 없습니다")&&window.statusLead.Text.StartsWith(notice,StringComparison.Ordinal);
            Check("N29-10.rectangle-notice."+mode+"."+plain,shown&&SourceText(window)==CutTable&&Object.ReferenceEquals(selection,window.source.TextArea.Selection)&&!window.History.CanUndo,
                "notice="+Show(notice)+", text="+Show(SourceText(window)));
            window.ClearStatusNotice();
        }
    }
    static void RectangleOverFence(MainWindow window){
        bool oldHide=hideMarkers;
        try{
            hideMarkers=false;window.UpdateLivePreview();
            const string before="lead\n```text\ncode\n```\ntail";
            window.SetText(before);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(3,2));
            bool setup=window.MultiRowRectangle();
            var version=window.source.Document.Version;window.History.Clear();
            window.PasteData(new DataObject(DataFormats.UnicodeText,"X\nY\nZ"),false);
            Check("rectangle.fenced-row-paste-refused",setup&&Object.ReferenceEquals(version,window.source.Document.Version)&&SourceText(window)==before&&!window.History.CanUndo,
                "setup="+setup+", text="+Show(SourceText(window)));
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void RectangleVirtualPadding(MainWindow window){
        var area=window.source.TextArea;bool old=area.Options.ShowEndOfLine;
        try{
            area.Options.ShowEndOfLine=true;
            window.SetText("ab\ncd");LongLineBench.Idle();
            var line=area.Document.GetLineByNumber(1);
            var visual=area.TextView.GetOrConstructVisualLine(line);
            const int column=4;
            var slice=new ICSharpCode.AvalonEdit.Editing.SelectionSegment(line.EndOffset,column,line.EndOffset,column);
            string padded=RectangleSelectionHelper.PadToSlice(area,slice,"X");
            var slices=new System.Collections.Generic.List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>{slice};
            bool zeroWidth;var edits=RectangleSelectionHelper.PlanTabEdits(area,slices,false,out zeroWidth);
            Check("BH-12 paste and Tab pad from the text end, not the visible EOL mark",visual.VisualLength==2&&visual.VisualLengthWithEndOfLineMarker==3&&padded=="  X"&&zeroWidth&&edits.Count==1&&edits[0].Text=="  "+area.Options.GetIndentationString(column+1),"padded="+Show(padded)+", visual="+visual.VisualLength+"/"+visual.VisualLengthWithEndOfLineMarker);
        }finally{area.Options.ShowEndOfLine=old;LongLineBench.Idle();}
    }
    static void RectangleHiddenVisualPadding(MainWindow window){
        window.SetText("anchor\n\n[x](https://example.invalid/a-long-target)");LongLineBench.Idle();
        var area=window.source.TextArea;var line=area.Document.GetLineByNumber(3);
        var visual=area.TextView.GetOrConstructVisualLine(line);
        int column=RectangleSelectionHelper.ContentVisualLength(visual)+2;
        var slice=new ICSharpCode.AvalonEdit.Editing.SelectionSegment(line.EndOffset,column,line.EndOffset,column);
        string padded=RectangleSelectionHelper.PadToSlice(area,slice,"X");
        Check("BH-12 padding works even when the virtual column is within the raw length",column<=line.Length&&padded=="  X","visual="+visual.VisualLength+", raw="+line.Length+", padded="+Show(padded));
    }
    static void RectangleCaretPaste(MainWindow window,string mode){
        string oldFamily=window.family;bool oldWrap=window.wordWrap;
        var options=window.source.TextArea.Options;int oldIndent=options.IndentationSize;bool oldEol=options.ShowEndOfLine;
        try{
            window.family="Consolas";window.wordWrap=false;options.IndentationSize=4;options.ShowEndOfLine=false;
            RectangleCaretCases(window,mode);
        }finally{
            options.IndentationSize=oldIndent;options.ShowEndOfLine=oldEol;
            window.family=oldFamily;window.wordWrap=oldWrap;window.source.WordWrap=oldWrap;window.UpdateLivePreview();LongLineBench.Idle();
        }
    }
    static void RectangleCaretCases(MainWindow window,string mode){
        string name="rectangle.caret-"+mode;
        const string before="abcd\nx\nyz",expected="abPcd\nx Q\nyz\n  S";
        window.SetText(before);LongLineBench.Idle();window.source.Select(2,0);
        var data=new DataObject();RectangleSelectionHelper.WriteRectangleDataObject(data,"P\nQ\n\nS",true);
        window.History.Clear();window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name,SourceText(window)==expected&&window.source.CaretIndex==3&&window.source.SelectionLength==0,"text="+Show(SourceText(window)));
        window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name+".one-undo",SourceText(window)==before&&!window.History.CanUndo,"text="+Show(SourceText(window)));
        if(window.PlainText){
            const string tabs="\t0\n00000\n0",aligned="\tP0\n0000Q0\n0   R\n    S";
            window.SetText(tabs);LongLineBench.Idle();window.source.Select(1,0);window.History.Clear();
            var tabRows=new DataObject();RectangleSelectionHelper.WriteRectangleDataObject(tabRows,"P\nQ\nR\nS",true);
            window.PasteData(tabRows,false);window.FlushDocumentChanges();LongLineBench.Idle();
            Check("R2-08 rectangle caret pastes at the tab stop on long, short and new rows",SourceText(window)==aligned&&window.source.CaretIndex==2&&window.source.SelectionLength==0,"text="+Show(SourceText(window)));
            window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
            Check("R2-08 rectangle caret tab paste is one undo",SourceText(window)==tabs&&!window.History.CanUndo,"text="+Show(SourceText(window)));
            return;
        }
        const string table="zz\n| a | b |\n| --- | --- |\n| c | d |";
        RectangleCaretRefusal(window,name+".later-table-refused",table,data);
        if(mode=="basic"){
            const string fence="zz\n```\nline\n```";
            RectangleCaretRefusal(window,name+".later-fence-refused",fence,data);
            const string hidden="<ins>00000</ins>\n00000",aligned="<ins>00P000</ins>\n00Q000";
            window.SetText(hidden);LongLineBench.Idle();window.source.Select(7,0);window.History.Clear();
            var hiddenRows=new DataObject();RectangleSelectionHelper.WriteRectangleDataObject(hiddenRows,"P\nQ",true);
            window.PasteData(hiddenRows,false);window.FlushDocumentChanges();LongLineBench.Idle();
            Check("R2-08 rectangle caret ignores hidden markup when aligning the next row",SourceText(window)==aligned,"text="+Show(SourceText(window)));
        }
    }
    static void RectangleCaretRefusal(MainWindow window,string name,string before,DataObject data){
        window.SetText(before);LongLineBench.Idle();window.source.Select(1,0);window.History.Clear();
        window.ClearStatusNotice();
        window.PasteData(data,false);
        string notice=window.statusNotice;
        bool shown=notice==window.T("이 항목은 구조에 걸려 바꿀 수 없습니다")&&window.statusLead.Text.StartsWith(notice,StringComparison.Ordinal);
        window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name,SourceText(window)==before&&!window.History.CanUndo&&shown,"text="+Show(SourceText(window))+", notice="+Show(notice));
        window.ClearStatusNotice();
    }
    static void RectangleTab(MainWindow window,string mode){
        string name="rectangle.tab-"+mode;
        string rows=SetRectangle(window);
        if(rows!="12|34|56"){Check(name,false,"rows="+Show(rows));return;}
        var area=window.source.TextArea;
        string indent=area.Options.IndentationString;
        string expected=indent+"ab12cd\n"+indent+"ab34cd\n"+indent+"ab56cd";
        window.History.Clear();
        EditingCommands.TabForward.Execute(null,area);window.FlushDocumentChanges();LongLineBench.Idle();
        var rect=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        Check(name,SourceText(window)==expected&&rect!=null&&RowsOf(window)==rows&&rect.StartPosition.Line==1&&rect.EndPosition.Line==3&&
            rect.StartPosition.Column==3+indent.Length&&rect.EndPosition.Column==5+indent.Length,"text="+Show(SourceText(window))+", rows="+Show(RowsOf(window)));
        EditingCommands.TabBackward.Execute(null,area);window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name+".shift",SourceText(window)==RectangleSample&&RowsOf(window)==rows,"text="+Show(SourceText(window))+", rows="+Show(RowsOf(window)));
        window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name+".shift-undo",SourceText(window)==expected,"text="+Show(SourceText(window)));
        window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name+".undo",SourceText(window)==RectangleSample&&!window.History.CanUndo,"text="+Show(SourceText(window)));
        const string caretSample="abcd\nabcd\nabcd";
        window.SetText(caretSample);LongLineBench.Idle();
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,3));
        string atColumn=area.Options.GetIndentationString(3);
        EditingCommands.TabForward.Execute(null,area);window.FlushDocumentChanges();LongLineBench.Idle();
        string edited="ab"+atColumn+"cd";
        rect=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        Check(name+".zero-width",SourceText(window)==edited+"\n"+edited+"\n"+edited&&rect!=null&&rect.Length==0&&rect.StartPosition.Column==3+atColumn.Length,
            "text="+Show(SourceText(window))+", rows="+Show(RowsOf(window)));
        EditingCommands.TabBackward.Execute(null,area);window.FlushDocumentChanges();LongLineBench.Idle();
        Check(name+".zero-width-shift",SourceText(window)==caretSample&&window.MultiRowRectangle(),"text="+Show(SourceText(window)));
        if(!window.PlainText){
            if(!SetTableRectangle(window)){Check(name+".table",false,"not a table rectangle");return;}
            window.History.Clear();EditingCommands.TabForward.Execute(null,area);EditingCommands.TabBackward.Execute(null,area);
            Check(name+".table",SourceText(window)==CutTable&&window.MultiRowRectangle()&&!window.History.CanUndo,"text="+Show(SourceText(window)));
        }
    }
    static void RectangleMoveEmptyFirst(MainWindow window){
        const string before="ab\nab34cd\nab56cd\naaZZzz\naaZZzz\naaZZzz";
        const string expected="ab\nabcd\nabcd\naaZZzz\naa34ZZzz\naa56ZZzz";
        window.SetText(before);LongLineBench.Idle();
        var area=window.source.TextArea;
        var box=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
        area.Selection=box;window.History.Clear();
        bool moved=window.MoveRectangleTo(box,window.source.Document.GetLineByNumber(4).Offset+2);
        window.FlushDocumentChanges();LongLineBench.Idle();
        Check("rectangle.drag-move.empty-first",moved&&SourceText(window)==expected,"text="+Show(SourceText(window)));
        window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
        Check("rectangle.drag-move.one-undo",SourceText(window)==before&&!window.History.CanUndo,"text="+Show(SourceText(window)));
    }
    // The rectangle's copy carries MDNote's payload built from its rows (never the span between
    // them), so a paste writes the rows' Markdown back in both views. The copy is made in the 원문
    // view (liveSource is detached by RunRawCopy), where every column is the source's own and
    // AvalonEdit's HTML of the raw markup is on the data object too.
    static void RunRectangleCopyRoundTrip(){
        const string marked="a **1** b\na **2** b\na **3** b";
        const string rowsSource="**1**\n**2**\n**3**";
        DataObject data=null;
        Use(true,delegate{
            MainWindow window=liveSource;
            window.SetText(marked);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,8));
            LongLineBench.Idle();
            string rows=RowsOf(window);
            Check("rectangle.copy-rows",rows=="**1**|**2**|**3**","rows="+Show(rows)+", attached="+window.LivePreviewAttached);
            if(rows!="**1**|**2**|**3**")return;
            data=area.Selection.CreateDataObject(area);
            window.SourceCopying(area,new DataObjectCopyingEventArgs(data,false));
        });
        if(data==null)return;
        string payload=MarkdownClipboard.Get(data);
        Check("rectangle.copy-payload",payload==rowsSource,"payload="+Show(payload));
        string plainText=MarkdownClipboard.GetKind(data).PlainText;
        Check("rectangle.copy-payload-plain",Canonical(plainText)==rowsSource,"plain="+Show(plainText));
        bool oldHide=hideMarkers;DataObject liveData=null;
        try{
            hideMarkers=false;liveTarget.UpdateLivePreview();LongLineBench.Idle();
            Use(true,delegate{
                liveTarget.SetText(marked);LongLineBench.Idle();
                var area=liveTarget.source.TextArea;
                area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,8));
                LongLineBench.Idle();
                liveData=area.Selection.CreateDataObject(area);
                liveTarget.SourceCopying(area,new DataObjectCopyingEventArgs(liveData,false));
            });
        }finally{hideMarkers=oldHide;liveTarget.UpdateLivePreview();LongLineBench.Idle();}
        string livePlain=liveData==null?null:MarkdownClipboard.GetKind(liveData).PlainText;
        Check("rectangle.copy-payload-plain-live",Canonical(livePlain)=="1\n2\n3","plain="+Show(livePlain));
        string live=LivePasteAtEnd(liveTarget,data);
        Check("rectangle.copy-paste-live",live==rowsSource,"got="+Show(live));
        string raw=LivePasteAtEnd(liveSource,data);
        Check("rectangle.copy-paste-raw",raw==rowsSource,"got="+Show(raw)+", attached="+liveSource.LivePreviewAttached);
    }
    // A rectangle over pipe-table rows takes no paste: "X|Y" per row would add a cell to each.
    static void RunRectangleOverTable(){
        const string table="| h | i |\n| --- | --- |\n| 1 | 2 |\n| 3 | 4 |";
        Use(true,delegate{
            MainWindow window=liveSource;
            window.SetText(table);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(3,3),new ICSharpCode.AvalonEdit.TextViewPosition(4,4));
            LongLineBench.Idle();
            string rows=RowsOf(window);
            Check("rectangle.table-rows",rows=="1|3","rows="+Show(rows)+", attached="+window.LivePreviewAttached);
            if(rows!="1|3")return;
            window.PasteData(new DataObject(DataFormats.UnicodeText,"X|Y"),false);window.FlushDocumentChanges();LongLineBench.Idle();
            Check("rectangle.table-paste-declined",window.source.Text.Replace("\r\n","\n")==table,"text="+Show(window.source.Text));
            // r4 #2: word deletes through the key handler (the modifier seam stands in for the held Ctrl) leave the raw view's table alone
            System.Windows.Input.Key[] wordKeys={System.Windows.Input.Key.Back,System.Windows.Input.Key.Delete};
            System.Windows.Input.ModifierKeys? oldModifiers=MainWindow.ShortcutModifiersProbe;
            try{
                MainWindow.ShortcutModifiersProbe=System.Windows.Input.ModifierKeys.Control;
                for(int i=0;i<wordKeys.Length;i++){
                    window.SetText(table);LongLineBench.Idle();
                    area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(3,3),new ICSharpCode.AvalonEdit.TextViewPosition(4,4));
                    LongLineBench.Idle();
                    bool handled=RaisePreviewKey(window,wordKeys[i]);
                    window.FlushDocumentChanges();LongLineBench.Idle();
                    Check("rectangle.raw-table-ctrl-"+wordKeys[i]+"-refused",handled&&window.source.Text.Replace("\r\n","\n")==table,"handled="+handled+", text="+Show(window.source.Text));
                }
            }finally{MainWindow.ShortcutModifiersProbe=oldModifiers;}
            // r4 #2 (b): the IME pre-clear (called directly, WM_IME_STARTCOMPOSITION itself cannot be raised here) collapses to the caret
            window.SetText(table);LongLineBench.Idle();
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(3,3),new ICSharpCode.AvalonEdit.TextViewPosition(4,4));
            LongLineBench.Idle();
            if(window.source.GuardedSelectionClear==null){
                window.source.ClearSelectionForImeComposition();window.FlushDocumentChanges();LongLineBench.Idle();
                Check("rectangle.raw-table-ime-preclear-keeps-text",window.source.Text.Replace("\r\n","\n")==table&&area.Selection.IsEmpty,"text="+Show(window.source.Text)+", empty="+area.Selection.IsEmpty);
            }else report.Append("INFO rectangle.raw-table-ime-preclear skipped: session guard attached\n");
        });
    }
    // Sol r3: every Cut (Ctrl+X, both menus, TextEditor.Cut) ends in SourceCut, which copies through
    // TryCopySelectionForCut before any text goes. CutClipboardWriterHook stands in for the clipboard
    // (false = another process holds it), so nothing here reads or writes the system clipboard.
    // Surfaces: TXT (its own window), the 원문 view (liveSource, detached by RunRawCopy) and the live
    // view (liveTarget). The basic view cannot make a rectangle (Alt+drag is off there), so its
    // rectangle cases would only be a selection assigned by hand and are left out.
    static void RunDragMoveParity(){
        bool oldHide=hideMarkers;
        try{
            foreach(bool basic in new[]{false,true}){
                hideMarkers=basic;liveTarget.UpdateLivePreview();LongLineBench.Idle();
                string[] names={"paragraph","list-body","fence-boundary","emphasis-boundary"};
                string[] texts={"alpha beta\ngamma","alpha\n- beta","lead\n```text\nbody\n```\ntail","alpha\n**beta** tail"};
                for(int i=0;i<texts.Length;i++){
                    string text=texts[i];
                    int start=i==2?3:0,length=i==2?text.IndexOf("body",StringComparison.Ordinal)+2-start:5;
                    int target=i==1?text.IndexOf("beta",StringComparison.Ordinal)+2:i==3?text.IndexOf("**",text.IndexOf("beta",StringComparison.Ordinal),StringComparison.Ordinal)+2:text.Length;
                    MainWindow window=liveTarget;
                    window.SetText(text);LongLineBench.Idle();
                    var editor=window.source;editor.Select(start,length);LongLineBench.Idle();
                    var anchor=editor.Document.CreateAnchor(target);
                    DataObject payload;int calls=CutThroughHook(window,true,out payload);
                    if(calls>0&&payload!=null&&!anchor.IsDeleted){editor.Select(anchor.Offset,0);window.PasteData(payload,false);LongLineBench.Idle();}
                    string expected=editor.Document.Text;int expectedCaret=editor.CaretIndex,expectedLength=editor.SelectionLength;
                    window.SetText(text);LongLineBench.Idle();editor.Select(start,length);LongLineBench.Idle();
                    window.History.Clear();editor.NoteDragSource();
                    bool handled=window.MoveSelectionTo(target);LongLineBench.Idle();
                    string actual=editor.Document.Text;int actualCaret=editor.CaretIndex,actualLength=editor.SelectionLength;
                    bool cutWidens=i==2&&basic;
                    bool parity=cutWidens?actual==text:handled&&actual==expected&&actualLength>0&&actualCaret==expectedCaret;
                    Check("drag.cut-paste-parity."+names[i]+".basic="+basic,parity,
                        "cut="+calls+", text="+Show(actual)+" expected="+Show(expected)+", caret="+actualCaret+"/"+expectedCaret+", selection="+actualLength+"/"+expectedLength);
                    if(actual!=text){
                        window.Undo();LongLineBench.Idle();
                        bool undo=editor.Document.Text==text&&!window.History.CanUndo;
                        window.Redo();LongLineBench.Idle();
                        Check("drag.one-undo-redo."+names[i]+".basic="+basic,undo&&editor.Document.Text==actual&&editor.CaretIndex==actualCaret&&editor.SelectionLength==actualLength,
                            "undo="+undo+", redo="+Show(editor.Document.Text));
                    }
                }
            }
        }finally{hideMarkers=oldHide;liveTarget.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void RunCut(){
        RunCutTxt();
        CutFailureAndSuccess(liveSource,"cut.raw");
        RectangleCutOverTable(liveSource,"cut.raw");
        RectangleCutPlain(liveSource,"cut.raw");
        RectangleCutSeam(liveSource,"cut.raw");
        RectangleCutWrappedRow(liveSource,"cut.raw");
        // The live view (markers shown, Alt+drag on) is pinned here, as LiveTabStayProbe does.
        bool oldHide=hideMarkers;
        try{
            hideMarkers=false;liveTarget.UpdateLivePreview();LongLineBench.Idle();
            bool live=liveTarget.LivePreviewAttached&&liveTarget.livePreview.Options!=null&&!liveTarget.livePreview.Options.HideMarkers;
            Check("cut.live.surface",live,"attached="+liveTarget.LivePreviewAttached);
            if(!live)return;
            CutFailureAndSuccess(liveTarget,"cut.live");
            RectangleCutOverTable(liveTarget,"cut.live");
            RectangleEditsOverTable(liveTarget,"cut.live");
            RectangleCutPlain(liveTarget,"cut.live");
            RectangleCutSeam(liveTarget,"cut.live");
            RectangleCutWrappedRow(liveTarget,"cut.live");
            RectangleCutListTimed(liveTarget,"cut.live");
            LinearCutTimed(liveTarget,"cut.live");
            RunRectangleEmptyRows();
        }finally{hideMarkers=oldHide;liveTarget.UpdateLivePreview();LongLineBench.Idle();}
    }
    // The TXT surface is built the way HistoryCapProbe builds it (a window started outside the
    // live view, then TXT mode).
    static void RunCutTxt(){
        MainWindow window=null;
        bool old=ProbeDefaults.Live;
        try{
            ProbeDefaults.Live=false;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.SetMode(true);LongLineBench.Idle();window.UpdateLayout();
            window.textMode=true;window.SetText("");LongLineBench.Idle();window.SetMode(true);LongLineBench.Idle();
            bool txt=window.PlainText&&window.editing&&!window.LivePreviewAttached;
            Check("cut.txt.surface",txt,"plain="+window.PlainText+", editing="+window.editing+", attached="+window.LivePreviewAttached);
            if(txt){
                CutFailureAndSuccess(window,"cut.txt");
                RectangleCaretPaste(window,"txt");
                RectangleTab(window,"txt");
            }
        }finally{CloseWindow(window);ProbeDefaults.Live=old;}
    }
    // Runs the Cut command with the writer hook answering allow; the number of writes it saw.
    static int CutThroughHook(MainWindow window,bool allow,out DataObject captured){
        int calls=0;DataObject got=null;
        Func<DataObject,bool> previous=CutClipboardWriterHook;
        CutClipboardWriterHook=delegate(DataObject data){calls++;got=data;return allow;};
        try{System.Windows.Input.ApplicationCommands.Cut.Execute(null,window.source.TextArea);}
        finally{CutClipboardWriterHook=previous;}
        window.FlushDocumentChanges();LongLineBench.Idle();
        captured=got;
        return calls;
    }
    static string UnicodeOf(DataObject data){
        if(data==null||!data.GetDataPresent(DataFormats.UnicodeText))return null;
        return data.GetData(DataFormats.UnicodeText) as string;
    }
    static string SourceText(MainWindow window){return window.source.Text.Replace("\r\n","\n");}
    static string SelectionType(MainWindow window){return window.source.TextArea.Selection.GetType().Name;}
    const string CutSample="hello world\nsecond line";
    // (a) A locked clipboard leaves the text and the selection as they were; a written one removes
    // exactly what it received. The empty selection's whole-line cut follows the same rule.
    static void CutFailureAndSuccess(MainWindow window,string name){
        Use(!window.PlainText,delegate{
            window.SetText(CutSample);LongLineBench.Idle();
            window.source.Select(6,5);LongLineBench.Idle();
            DataObject data;
            int calls=CutThroughHook(window,false,out data);
            Check(name+".locked-keeps-text",calls==1&&SourceText(window)==CutSample&&window.source.SelectionStart==6&&window.source.SelectionLength==5,
                "calls="+calls+", text="+Show(SourceText(window))+", selection="+window.source.SelectionStart+"+"+window.source.SelectionLength);
            calls=CutThroughHook(window,true,out data);
            Check(name+".written-removes",calls==1&&SourceText(window)=="hello \nsecond line"&&Canonical(UnicodeOf(data))=="world",
                "calls="+calls+", text="+Show(SourceText(window))+", copied="+Show(UnicodeOf(data)));
            if(window.source.Options==null||!window.source.Options.CutCopyWholeLine)return;
            window.SetText(CutSample);LongLineBench.Idle();
            window.source.Select(2,0);LongLineBench.Idle();
            calls=CutThroughHook(window,false,out data);
            Check(name+".line-locked-keeps-text",calls==1&&SourceText(window)==CutSample&&window.source.CaretIndex==2&&window.source.SelectionLength==0,
                "calls="+calls+", text="+Show(SourceText(window))+", caret="+window.source.CaretIndex);
            calls=CutThroughHook(window,true,out data);
            Check(name+".line-written-removes",calls==1&&SourceText(window)=="second line"&&Canonical(UnicodeOf(data))=="hello world",
                "calls="+calls+", text="+Show(SourceText(window))+", copied="+Show(UnicodeOf(data)));
        });
    }
    const string CutTable="| h | i |\n| --- | --- |\n| 1 | 2 |\n| 3 | 4 |\n| 5 | 6 |";
    // The first column's text of the three body rows; the second column is left out. In the 원문 view
    // every column is the source's own, so the rows are exact; the live view draws the rows as
    // cells, so there it is enough that the selection is a multi-row rectangle on the table.
    static bool SetTableRectangle(MainWindow window){
        window.SetText(CutTable);LongLineBench.Idle();
        var area=window.source.TextArea;
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(3,3),new ICSharpCode.AvalonEdit.TextViewPosition(5,4));
        LongLineBench.Idle();
        if(window.LivePreviewAttached)return window.MultiRowRectangle()&&RectangleOverTable(area);
        return RowsOf(window)=="1|3|5";
    }
    // (b) A rectangle over table rows: the cut is declined before the clipboard or the document changes.
    static void RectangleCutOverTable(MainWindow window,string name){
        Use(true,delegate{
            if(!SetTableRectangle(window)){Check(name+".table-rectangle",false,"rows="+Show(RowsOf(window))+", attached="+window.LivePreviewAttached);return;}
            DataObject data;
            int calls=CutThroughHook(window,true,out data);
            Check(name+".table-rectangle-cut-declined",calls==0&&SourceText(window)==CutTable&&window.source.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection,
                "calls="+calls+", text="+Show(SourceText(window))+", type="+SelectionType(window));
        });
    }
    static void RectangleCutSeam(MainWindow window,string name){
        Use(true,delegate{
            const string seam="a\r \nb";
            window.SetText(seam);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(3,2));
            LongLineBench.Idle();
            if(window.source.Text!=seam||!window.MultiRowRectangle()){Check(name+".seam-cut-setup",false,"text="+Show(window.source.Text)+", rows="+Show(RowsOf(window)));return;}
            window.History.Clear();
            DataObject data;
            int calls=CutThroughHook(window,true,out data);
            Check("R3b "+name+" rectangle cut joining a lone CR to LF is refused before the clipboard",
                calls==0&&window.source.Text==seam&&window.MultiRowRectangle()&&!window.History.CanUndo,
                "calls="+calls+", text="+Show(window.source.Text)+", type="+SelectionType(window));
        });
    }
    static void RectangleCutWrappedRow(MainWindow window,string name){
        bool oldWrap=window.wordWrap;
        try{
            var words=new StringBuilder();for(int i=0;i<80;i++)words.Append("word ");
            string line=words.ToString();
            window.SetText(line+"\n"+line+"\n"+line);
            window.wordWrap=true;window.source.WordWrap=true;LongLineBench.Idle();
            var area=window.source.TextArea;var view=area.TextView;view.UpdateLayout();
            var references=new System.Collections.Generic.Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>();
            double left=0,right=0;
            for(int number=1;number<=3;number++){
                var visual=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(number));
                if(visual.TextLines.Count<2){Check(name+".wrapped-cut-setup",false,"rows="+visual.TextLines.Count);return;}
                var row=visual.TextLines[1];
                int column=visual.GetTextLineVisualStartColumn(row)+10;
                references[number]=new ICSharpCode.AvalonEdit.TextViewPosition(area.Document.GetLocation(visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(column)),column);
                if(number==1){left=visual.GetTextLineVisualXPosition(row,column);right=visual.GetTextLineVisualXPosition(row,column+3);}
            }
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,1,3,left,right,references);
            area.Selection=box;area.Caret.Position=box.EndPosition;LongLineBench.Idle();
            if(!ContinuationRows(area)){Check(name+".wrapped-cut-setup",false,"box not on the continuation rows");return;}
            DataObject data;
            int calls=CutThroughHook(window,true,out data);
            bool cutKept=calls==1&&ContinuationRows(area);
            area.PerformTextInput("X");window.FlushDocumentChanges();LongLineBench.Idle();
            Check("R3a "+name+" wrapped-row rectangle cut then typing keeps the continuation row",cutKept&&ContinuationRows(area)&&SourceText(window).Split('\n')[2].Contains("X"),
                "calls="+calls+", cutKept="+cutKept+", text="+Show(SourceText(window)));
        }finally{window.wordWrap=oldWrap;window.source.WordWrap=oldWrap;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static bool ContinuationRows(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return false;
        int count=0;
        foreach(var slice in box.Segments){
            var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByOffset(slice.StartOffset));
            if(visual.TextLines.IndexOf(visual.GetTextLine(slice.StartVisualColumn,false))!=1)return false;
            count++;
        }
        return count==3;
    }
    static bool RaisePreviewKey(MainWindow window,System.Windows.Input.Key key){
        PresentationSource presentation=PresentationSource.FromVisual(window.source);
        if(presentation==null)return false;
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,presentation,0,key) {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        window.source.TextArea.RaiseEvent(args);
        return args.Handled;
    }
    // (A) The same rule for the other edits in the live view: the Delete and Backspace keys (the
    // key handler first, then the editor's command when it passes), the commands themselves, a
    // word delete and typing leave every cell as it was.
    static void RectangleEditsOverTable(MainWindow window,string name){
        Use(true,delegate{
            System.Windows.Input.Key[] keys={System.Windows.Input.Key.Delete,System.Windows.Input.Key.Back};
            System.Windows.Input.RoutedUICommand[] commands={System.Windows.Documents.EditingCommands.Delete,System.Windows.Documents.EditingCommands.Backspace};
            for(int i=0;i<keys.Length;i++){
                if(!SetTableRectangle(window)){Check(name+".table-rectangle-key-"+keys[i],false,"rows="+Show(RowsOf(window)));continue;}
                bool handled=RaisePreviewKey(window,keys[i]);
                if(!handled)commands[i].Execute(null,window.source.TextArea);
                window.FlushDocumentChanges();LongLineBench.Idle();
                Check(name+".table-rectangle-key-"+keys[i]+"-refused",SourceText(window)==CutTable,"handled="+handled+", text="+Show(SourceText(window)));
            }
            System.Windows.Input.RoutedUICommand[] direct={System.Windows.Documents.EditingCommands.Delete,System.Windows.Documents.EditingCommands.Backspace,System.Windows.Documents.EditingCommands.DeletePreviousWord,System.Windows.Documents.EditingCommands.DeleteNextWord};
            foreach(System.Windows.Input.RoutedUICommand command in direct){
                if(!SetTableRectangle(window)){Check(name+".table-rectangle-command-"+command.Name,false,"rows="+Show(RowsOf(window)));continue;}
                command.Execute(null,window.source.TextArea);
                window.FlushDocumentChanges();LongLineBench.Idle();
                Check(name+".table-rectangle-command-"+command.Name+"-refused",SourceText(window)==CutTable,"text="+Show(SourceText(window)));
            }
            if(SetTableRectangle(window)){
                window.source.TextArea.PerformTextInput("X");
                window.FlushDocumentChanges();LongLineBench.Idle();
                Check(name+".table-rectangle-typing-refused",SourceText(window)==CutTable,"text="+Show(SourceText(window)));
            }else Check(name+".table-rectangle-typing",false,"rows="+Show(RowsOf(window)));
            if(SetTableRectangle(window)){
                var editor=window.source;var area=editor.TextArea;
                var selection=area.Selection;int sessionId=editor.ImeSessionId;
                window.ClearStatusNotice();
                bool refused=editor.RefuseRectangleImeStart(IntPtr.Zero);
                string notice=window.statusNotice;
                bool shown=notice==window.T("이 항목은 구조에 걸려 바꿀 수 없습니다")&&window.statusLead.Text.StartsWith(notice,StringComparison.Ordinal);
                Check("R29-05 live rectangle IME start refused with notice",refused&&shown&&!editor.ImeComposing&&!editor.ImeBusy&&editor.ImeSessionId==sessionId&&Object.ReferenceEquals(selection,area.Selection)&&SourceText(window)==CutTable,
                    "refused="+refused+", notice="+Show(notice)+", composing="+editor.ImeComposing+", session="+editor.ImeSessionId);
                window.ClearStatusNotice();
            }else Check("R29-05 live rectangle IME setup",false,"rows="+Show(RowsOf(window)));
            if(SetTableRectangle(window)){
                var editor=window.source;var area=editor.TextArea;
                var box=area.Selection;
                var row=editor.Document.GetLineByNumber(3);
                int at=row.Offset+2; // just before the 1, inside the first body cell
                editor.Select(at,0);LongLineBench.Idle();area.Selection=box;
                bool attached=editor.GuardedSelectionClear!=null&&editor.RectangleEditSession!=null;
                editor.ClearSelectionForImeComposition();
                bool kept=window.MultiRowRectangle()&&!area.Selection.IsEmpty&&SourceText(window)==CutTable;
                editor.SimulateImeCommit(1);area.PerformTextInput("가");window.FlushDocumentChanges();LongLineBench.Idle();
                Check("BH-11 live table rectangle stays refused across IME start and commit",attached&&kept&&window.MultiRowRectangle()&&SourceText(window)==CutTable,"attached="+attached+", kept="+kept+", text="+Show(SourceText(window)));
            }else Check("BH-11 live table rectangle setup",false,"rows="+Show(RowsOf(window)));
        });
    }
    // (c) A rectangle over plain lines: a locked clipboard keeps everything; a written one removes
    // only the slices, carries the rows and AvalonEdit's rectangle marker, and one undo restores it.
    const string ListDocument="# t\n\n```\nlet value = 1;\n```\n\n> ```\n> q\n> 1. a\n\n- 사과\n- 바나나\n- 포도\n- 딸기\n\nend";
    static void RectangleCutListTimed(MainWindow window,string name){
        int[][] cases={new int[]{1,2},new int[]{3,4},new int[]{1,4}};
        foreach(var range in cases){
            foreach(bool realClipboard in new bool[]{false,true}){
                string label=name+".list-rect-"+range[0]+"-"+range[1]+(realClipboard?"-clipboard":"-hook");
                Use(true,delegate{
                    window.SetText(ListDocument);LongLineBench.Idle();
                    var area=window.source.TextArea;
                    area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(11,range[0]),new ICSharpCode.AvalonEdit.TextViewPosition(14,range[1]));
                    LongLineBench.Idle();
                    bool multi=window.MultiRowRectangle();
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    DataObject data=null;int calls=-1;
                    if(realClipboard){
                        try{System.Windows.Input.ApplicationCommands.Cut.Execute(null,window.source.TextArea);}catch(Exception ex){Check(label+".no-throw",false,ex.GetType().Name+": "+ex.Message);}
                        window.FlushDocumentChanges();LongLineBench.Idle();
                    }else calls=CutThroughHook(window,true,out data);
                    watch.Stop();
                    string text=SourceText(window);
                    Check(label+".fast",watch.ElapsedMilliseconds<1500,"ms="+watch.ElapsedMilliseconds+", multi="+multi+", calls="+calls+", type="+SelectionType(window)+", text="+Show(text.Substring(Math.Max(0,text.IndexOf("- ")-2)))+", copied="+Show(UnicodeOf(data)));
                    window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
                    Check(label+".undo",SourceText(window)==ListDocument,"text="+Show(SourceText(window)));
                });
            }
        }
    }
    const string FullTestDocument="# 2.7.1 시험용 문서\n\n코드 블록:\n\n```\nlet value = 1;\n```\n\n인용 안 번호 목록:\n\n> ```\n> 인용 안 백틱 줄\n> 1. 첫째\n\n목록:\n\n- 사과\n- 바나나\n- 포도\n- 딸기\n\n표:\n\n| SKU | Qty |\n| --- | --- |\n| SKUA | 23 |\n| SKUB | 7 |\n\n바깥 | 없는 표:\n\nSKU | Qty\n--- | ---\nSKUC | 5\nSKUD | 9";
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetOpenClipboardWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int max);
    static string DescribeWindow(IntPtr hwnd){
        if(hwnd==IntPtr.Zero)return "none";
        uint pid;uint tid=GetWindowThreadProcessId(hwnd,out pid);
        var cls=new StringBuilder(128);GetClassName(hwnd,cls,128);
        string proc="?";
        try{proc=System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;}catch(Exception){}
        return proc+"("+pid+",t"+tid+(pid==(uint)System.Diagnostics.Process.GetCurrentProcess().Id?",self":"")+")/"+cls;
    }
    static string WatchClipboard(Action action){
        var seen=new System.Collections.Generic.Dictionary<string,int>();
        bool stop=false;
        var watcher=new System.Threading.Thread(delegate(){
            while(!stop){
                string key="open="+DescribeWindow(GetOpenClipboardWindow())+" owner="+DescribeWindow(GetClipboardOwner());
                lock(seen){int n;seen.TryGetValue(key,out n);seen[key]=n+1;}
                System.Threading.Thread.Sleep(20);
            }
        });
        watcher.IsBackground=true;watcher.Start();
        try{action();}finally{stop=true;watcher.Join(500);}
        var text=new StringBuilder();
        lock(seen){foreach(var pair in seen)text.Append(pair.Key).Append(" x").Append(pair.Value).Append("; ");}
        return text.ToString();
    }
    static void LinearCutTimed(MainWindow window,string name){
        int[][] cases={new int[]{17,1,20,6},new int[]{17,3,20,3},new int[]{13,1,20,6},new int[]{5,1,7,4},new int[]{11,1,13,8},new int[]{24,1,27,13},new int[]{17,1,27,13},new int[]{31,1,34,9},new int[]{1,1,34,9}};
        foreach(var c in cases){
            string hookCopy=null;
            foreach(bool realClipboard in new bool[]{false,true}){
                string label=name+".linear-"+c[0]+"."+c[1]+"-"+c[2]+"."+c[3]+(realClipboard?"-clipboard":"-hook");
                Use(true,delegate{
                    window.SetText(FullTestDocument);LongLineBench.Idle();
                    var document=window.source.Document;
                    int a=document.GetOffset(c[0],c[1]),b=document.GetOffset(c[2],c[3]);
                    window.source.Select(a,b-a);LongLineBench.Idle();
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    DataObject data=null;int calls=-1;string holders="";
                    if(realClipboard){
                        holders=WatchClipboard(delegate{
                            try{System.Windows.Input.ApplicationCommands.Cut.Execute(null,window.source.TextArea);}catch(Exception ex){Check(label+".no-throw",false,ex.GetType().Name+": "+ex.Message);}
                        });
                        window.FlushDocumentChanges();LongLineBench.Idle();
                    }else calls=CutThroughHook(window,true,out data);
                    watch.Stop();
                    int removed=FullTestDocument.Length-SourceText(window).Length;
                    string clip=null;
                    if(realClipboard)ClipboardRetry.TryGetText(out clip);else clip=UnicodeOf(data);
                    if(!realClipboard)hookCopy=Canonical(clip);
                    Check(label+".fast-and-cut",watch.ElapsedMilliseconds<1500&&removed==b-a&&clip!=null&&Canonical(clip)==hookCopy,"ms="+watch.ElapsedMilliseconds+", calls="+calls+", removed="+removed+"/"+(b-a)+", clip="+Show(clip)+", holders="+holders);
                    window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
                    Check(label+".undo",SourceText(window)==FullTestDocument,"len="+SourceText(window).Length);
                });
            }
        }
        Use(true,delegate{
            window.SetText(FullTestDocument);LongLineBench.Idle();
            var document=window.source.Document;
            var times=new StringBuilder();
            bool ok=true;
            int[][] rapidSlices={new int[]{1,5,7},new int[]{3,1,3},new int[]{6,1,4},new int[]{17,4,5},new int[]{18,4,6},new int[]{19,4,5},new int[]{20,4,5},new int[]{26,3,6}};
            for(int round=0;round<rapidSlices.Length;round++){
                int a=document.GetOffset(rapidSlices[round][0],rapidSlices[round][1]),b=document.GetOffset(rapidSlices[round][0],rapidSlices[round][2]);
                string expectedSlice=document.GetText(a,b-a);
                window.source.Select(a,b-a);
                string before=SourceText(window);
                var w=System.Diagnostics.Stopwatch.StartNew();
                System.Windows.Input.ApplicationCommands.Cut.Execute(null,window.source.TextArea);
                w.Stop();
                string clip;bool read=ClipboardRetry.TryGetText(out clip);
                int removed=before.Length-SourceText(window).Length;
                times.Append(w.ElapsedMilliseconds).Append('(').Append(removed).Append('/').Append(b-a).Append(") ");
                ok&=w.ElapsedMilliseconds<1500&&removed==b-a&&read&&clip==expectedSlice;
            }
            LongLineBench.Idle();
            Check(name+".rapid-cut",ok,"ms="+times);
            window.SetText(FullTestDocument);LongLineBench.Idle();
            times.Length=0;ok=true;
            for(int round=0;round<6;round++){
                int a=document.GetOffset(24,1),b=document.GetOffset(27,13);
                window.source.Select(a,b-a);
                var w=System.Diagnostics.Stopwatch.StartNew();
                System.Windows.Input.ApplicationCommands.Copy.Execute(null,window.source.TextArea);
                long copyMs=w.ElapsedMilliseconds;
                string clip;bool read=ClipboardRetry.TryGetText(out clip);
                window.source.Select(document.TextLength,0);
                w.Restart();
                System.Windows.Input.ApplicationCommands.Paste.Execute(null,window.source.TextArea);
                window.FlushDocumentChanges();
                long pasteMs=w.ElapsedMilliseconds;
                times.Append(copyMs).Append('/').Append(pasteMs).Append(' ');
                ok&=copyMs<1500&&pasteMs<1500&&read&&Canonical(clip)==FullTestDocument.Substring(a,b-a);
            }
            LongLineBench.Idle();
            Check(name+".copy-paste",ok,"ms(copy/paste)="+times+", len="+SourceText(window).Length);
        });
        foreach(var r in new int[][]{new int[]{17,1,20,2},new int[]{17,3,20,4},new int[]{24,3,27,5},new int[]{13,3,20,4}}){
            string label=name+".fullrect-"+r[0]+"."+r[1]+"-"+r[2]+"."+r[3];
            Use(true,delegate{
                window.SetText(FullTestDocument);LongLineBench.Idle();
                var area=window.source.TextArea;
                area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(r[0],r[1]),new ICSharpCode.AvalonEdit.TextViewPosition(r[2],r[3]));
                LongLineBench.Idle();
                var watch=System.Diagnostics.Stopwatch.StartNew();
                try{System.Windows.Input.ApplicationCommands.Cut.Execute(null,window.source.TextArea);}catch(Exception ex){Check(label+".no-throw",false,ex.GetType().Name+": "+ex.Message);}
                window.FlushDocumentChanges();LongLineBench.Idle();
                watch.Stop();
                Check(label+".fast",watch.ElapsedMilliseconds<1500,"ms="+watch.ElapsedMilliseconds+", removed="+(FullTestDocument.Length-SourceText(window).Length));
                window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
            });
        }
    }
    static void RectangleCutPlain(MainWindow window,string name){
        Use(true,delegate{
            string rows=SetRectangle(window);
            if(rows!="12|34|56"){Check(name+".rectangle-cut",false,"rows="+Show(rows));return;}
            DataObject data;
            int calls=CutThroughHook(window,false,out data);
            Check(name+".rectangle-cut-locked-keeps-text",calls==1&&SourceText(window)==RectangleSample&&window.source.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection,
                "calls="+calls+", text="+Show(SourceText(window))+", type="+SelectionType(window));
            calls=CutThroughHook(window,true,out data);
            bool marker=data!=null&&data.GetDataPresent(ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType);
            Check(name+".rectangle-cut-slices-only",calls==1&&SourceText(window)=="abcd\nabcd\nabcd"&&UnicodeOf(data)=="12\r\n34\r\n56"&&marker,
                "calls="+calls+", text="+Show(SourceText(window))+", copied="+Show(UnicodeOf(data))+", marker="+marker);
            window.Undo();window.FlushDocumentChanges();LongLineBench.Idle();
            Check(name+".rectangle-cut-one-undo",SourceText(window)==RectangleSample,"text="+Show(SourceText(window)));
        });
    }
    // C: AvalonEdit's rectangle text drops the break before an empty first row; the copy's text
    // formats keep every row, and a rectangle paste keeps an empty first or last row in place.
    static void RunRectangleEmptyRows(){
        RectangleRowsRoundTrip("rectangle.empty-first-row","ab\nab34cd\nab56cd",1,3,3,5,"34|56","\r\n34\r\n56","abcd\nab34cd\nab56cd");
        RectangleRowsRoundTrip("rectangle.empty-last-row","ab12cd\nab34cd\nab",1,5,3,3,"12|34|","12\r\n34\r\n","ab12cd\nab34cd\nabcd");
        RectangleRowsRoundTrip("rectangle.empty-middle-row","ab12cd\nab\nab56cd",1,3,3,5,"12||56","12\r\n\r\n56","ab12cd\nabcd\nab56cd");
    }
    static void RectangleRowsRoundTrip(string name,string sample,int startLine,int startColumn,int endLine,int endColumn,string expectedRows,string expectedUnicode,string expectedPaste){
        DataObject data=null;
        Use(true,delegate{
            MainWindow window=liveSource;
            window.SetText(sample);LongLineBench.Idle();
            var area=window.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(startLine,startColumn),new ICSharpCode.AvalonEdit.TextViewPosition(endLine,endColumn));
            LongLineBench.Idle();
            string rows=RowsOf(window);
            Check(name+".rows",rows==expectedRows,"rows="+Show(rows));
            if(rows!=expectedRows)return;
            data=area.Selection.CreateDataObject(area);
            window.SourceCopying(area,new DataObjectCopyingEventArgs(data,false));
            var drag=area.Selection.CreateDataObject(area);
            area.RaiseEvent(new DataObjectCopyingEventArgs(drag,true));
            bool marker=drag.GetDataPresent(ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType,false);
            Check(name+".drag-text",marker&&UnicodeOf(drag)==expectedUnicode&&
                (drag.GetData(DataFormats.Text,false) as string)==expectedUnicode&&(drag.GetData(DataFormats.StringFormat,false) as string)==expectedUnicode&&
                MarkdownClipboard.Get(drag)==null&&!drag.GetDataPresent(DataFormats.Html,false)&&!drag.GetDataPresent(DataFormats.Rtf,false),
                "unicode="+Show(UnicodeOf(drag))+", marker="+marker);
        });
        if(data==null)return;
        Check(name+".copy-text",UnicodeOf(data)==expectedUnicode,"unicode="+Show(UnicodeOf(data)));
        Use(true,delegate{
            MainWindow window=liveTarget;
            string rows=SetRectangle(window);
            if(rows!="12|34|56"){Check(name+".paste",false,"rows="+Show(rows));return;}
            window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
            Check(name+".paste",SourceText(window)==expectedPaste,"text="+Show(SourceText(window))+" expected="+Show(expectedPaste));
        });
    }
    static string RowsOf(MainWindow window){
        var area=window.source.TextArea;
        if(!(area.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection))return "<not a rectangle>";
        var rows=new StringBuilder();
        foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment segment in area.Selection.Segments){
            if(rows.Length>0)rows.Append('|');
            rows.Append(window.source.Document.GetText(segment.StartOffset,segment.Length));
        }
        return rows.ToString();
    }
    // The sample with the rectangle rows 1-3, columns 3-5 selected; answers the rows' texts.
    static string SetRectangle(MainWindow window){
        window.SetText(RectangleSample);LongLineBench.Idle();
        var area=window.source.TextArea;
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
        LongLineBench.Idle();
        return RowsOf(window);
    }
    // r4 #1: rows pasted into a rectangle with a different row count: slice i gets row i, the rest of the selected slices
    // are emptied, extra rows are dropped, no line break ever lands in a slice, one undo. asRectangle: the clipboard
    // carries AvalonEdit's rectangle marker (a trailing break is then an empty last row).
    static void RectangleRowCount(MainWindow window,string name,string sample,int lines,string value,bool asRectangle,string expected){
        window.SetText(sample);LongLineBench.Idle();
        var area=window.source.TextArea;
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(lines,5));
        LongLineBench.Idle();
        if(!window.MultiRowRectangle()){Check(name,false,"not a multi-row rectangle, rows="+Show(RowsOf(window)));return;}
        var data=new DataObject(DataFormats.UnicodeText,value);
        if(asRectangle)data.SetData(ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType,true);
        window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
        string pasted=window.source.Text.Replace("\r\n","\n");
        Check(name,pasted==expected,"text="+Show(pasted)+" expected="+Show(expected));
        int caretAfter=window.source.CaretIndex;int selectedAfter=window.source.SelectionLength;
        window.Undo();LongLineBench.Idle();
        // Sol r9 #2: the undo puts back the rectangle's top-left caret, not a continuous selection across the rows
        Check(name+".one-undo",window.source.Text.Replace("\r\n","\n")==sample&&window.source.SelectionLength==0,"text="+Show(window.source.Text)+", selection="+window.source.SelectionStart+"+"+window.source.SelectionLength);
        // r5: the history's end-of-group snapshot is a collapsed caret, so Undo then Redo leaves the caret, not a selection across the rows
        window.Redo();LongLineBench.Idle();
        Check(name+".redo-caret",window.source.Text.Replace("\r\n","\n")==expected&&window.source.SelectionLength==0&&selectedAfter==0&&window.source.CaretIndex==caretAfter,
            "text="+Show(window.source.Text)+", selection="+window.source.SelectionStart+"+"+window.source.SelectionLength+", caret="+window.source.CaretIndex+" wanted "+caretAfter);
        window.Undo();LongLineBench.Idle();
    }
    static void RectangleEnter(MainWindow window,string name,System.Windows.Input.RoutedUICommand command){
        string rows=SetRectangle(window);
        if(rows!="12|34|56"){Check(name,false,"rows="+Show(rows));return;}
        command.Execute(null,window.source.TextArea);window.FlushDocumentChanges();LongLineBench.Idle();
        string entered=window.source.Text.Replace("\r\n","\n");
        const string expected="ab\ncd\nabcd\nabcd";
        Check(name,entered==expected&&window.source.SelectionLength==0,"text="+Show(entered)+" expected="+Show(expected)+", selection="+window.source.SelectionStart+"+"+window.source.SelectionLength);
        window.Undo();LongLineBench.Idle();
        Check(name+".one-undo",window.source.Text.Replace("\r\n","\n")==RectangleSample&&window.source.SelectionLength==0,"text="+Show(window.source.Text)+", selection="+window.source.SelectionStart+"+"+window.source.SelectionLength);
    }
    static void RectanglePaste(MainWindow window,string name,string value,bool plain,string expected){
        string rows=SetRectangle(window);
        if(rows!="12|34|56"){Check(name,false,"rows="+Show(rows));return;}
        window.PasteData(new DataObject(DataFormats.UnicodeText,value),plain);window.FlushDocumentChanges();LongLineBench.Idle();
        string pasted=window.source.Text.Replace("\r\n","\n");
        Check(name,pasted==expected,"text="+Show(pasted)+" expected="+Show(expected));
        window.Undo();LongLineBench.Idle();
        Check(name+".one-undo",window.source.Text.Replace("\r\n","\n")==RectangleSample,"text="+Show(window.source.Text));
    }
    static string RtfVisibleText(string rtf){
        if(String.IsNullOrEmpty(rtf))return null;
        var doc=new System.Windows.Documents.FlowDocument();
        using(var stream=new MemoryStream(Encoding.ASCII.GetBytes(rtf))){
            new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd).Load(stream,DataFormats.Rtf);
        }
        return new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd).Text.Replace("\r\n","\n").TrimEnd('\n');
    }
    static object ReadFormat(IDataObject data,string format){object value=null;ClipboardRetry.Try(delegate{value=data.GetData(format,false);});return value;}
    static string ReadMarkdown(IDataObject data){string value=null;ClipboardRetry.Try(delegate{value=MarkdownClipboard.Read(data);});return value;}
    static MarkdownClipboard.PayloadKind ReadMarkdownKind(IDataObject data){var value=MarkdownClipboard.PayloadKind.Literal;ClipboardRetry.Try(delegate{value=MarkdownClipboard.ReadKind(data);});return value;}
    static void RunEagerClipboardContract(){
        const string sentinel="EAGER_SENTINEL_271";
        string actual;
        Check("eager.seed",ClipboardRetry.TrySetText(sentinel)&&ClipboardRetry.TryGetText(out actual)&&actual==sentinel,"seeded");

        var markerOnly=new DataObject();
        var ms=new MemoryStream(1);ms.WriteByte(1);
        markerOnly.SetData("MSDEVLineSelect",ms,false);
        var kindOnly=new DataObject();
        kindOnly.SetData(MarkdownClipboard.KindFormat,"block");
        var ansiOnly=new DataObject();
        ansiOnly.SetData(DataFormats.Text,"ansi only",false);
        var nulData=new DataObject();
        MarkdownClipboard.SetTextFormats(nulData,"앞\0가운데\0끝");
        bool badRefused=!ClipboardRetry.TrySetDataObject(markerOnly)
            &&!ClipboardRetry.TrySetDataObject(kindOnly)
            &&!ClipboardRetry.TrySetDataObject(ansiOnly)
            &&!ClipboardRetry.TrySetDataObject(nulData)
            &&!ClipboardRetry.TrySetText("앞\0뒤");
        bool sentinelKept=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
        Check("eager.reject-malformed-and-nul",badRefused&&sentinelKept,"refused="+badRefused+", sentinel="+Show(actual));

        Use(true,delegate{
            const string nulDoc="앞\0가운데\0끝";
            liveTarget.SetText(nulDoc);LongLineBench.Idle();
            liveTarget.source.Select(0,nulDoc.Length);
            System.Windows.Input.ApplicationCommands.Cut.Execute(null,liveTarget.source.TextArea);
            liveTarget.FlushDocumentChanges();LongLineBench.Idle();
            bool keptDoc=SourceText(liveTarget)==nulDoc&&liveTarget.source.SelectionLength==nulDoc.Length;
            bool keptClip=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
            Check("eager.cut-nul-refused",keptDoc&&keptClip,"docLen="+SourceText(liveTarget).Length+", sel="+liveTarget.source.SelectionLength+", clip="+Show(actual));
        });

        Use(true,delegate{
            const string sample="## 제목\n본문";
            liveTarget.SetText(sample);LongLineBench.Idle();
            liveTarget.source.Select(3,2);
            int calls=0;
            ClipboardRetry.SetClipboardDataOverride=delegate(uint fmt,IntPtr mem){
                calls++;
                if(calls==1&&fmt==13)return NativeSetClipboardData(fmt,mem);
                return IntPtr.Zero;
            };
            try{
                System.Windows.Input.ApplicationCommands.Cut.Execute(null,liveTarget.source.TextArea);
                liveTarget.FlushDocumentChanges();LongLineBench.Idle();
            }finally{ClipboardRetry.SetClipboardDataOverride=null;}
            bool keptDoc=SourceText(liveTarget)==sample;
            bool uniAlive=ClipboardRetry.TryGetText(out actual)&&actual=="## 제목";
            Check("eager.partial-native-failure-refuses-cut",keptDoc&&uniAlive&&calls>=2,"calls="+calls+", keptDoc="+keptDoc+", clip="+Show(actual));
        });

        Use(true,delegate{
            liveTarget.SetText("## 목록\n\n| SKU | Qty |\n| --- | --- |\n| SKUA | 23 |");LongLineBench.Idle();
            liveTarget.source.Select(3,2);
            System.Windows.Input.ApplicationCommands.Copy.Execute(null,liveTarget.source.TextArea);
            IDataObject read;
            bool got=ClipboardRetry.TryGetDataObject(out read);
            string uni=got?ReadFormat(read,DataFormats.UnicodeText) as string:null;
            string str=got?ReadFormat(read,DataFormats.StringFormat) as string:null;
            string md=got?ReadMarkdown(read):null;
            var kind=got?ReadMarkdownKind(read):MarkdownClipboard.PayloadKind.Literal;
            string rtf=got?ReadFormat(read,DataFormats.Rtf) as string:null;
            string rtfText=RtfVisibleText(rtf);
            Check("eager.roundtrip-heading-live",got&&uni=="## 목록"&&str=="## 목록"&&md=="## 목록"&&kind==MarkdownClipboard.PayloadKind.BlockMarkdown&&kind.PlainText=="목록"&&rtfText=="목록",
                "uni="+Show(uni)+", str="+Show(str)+", md="+Show(md)+", kind="+kind+", plain="+Show(kind.PlainText)+", rtf="+Show(rtfText));

            int tblStart=liveTarget.source.Text.IndexOf("SKUA",StringComparison.Ordinal);
            liveTarget.source.Select(tblStart,9);
            System.Windows.Input.ApplicationCommands.Copy.Execute(null,liveTarget.source.TextArea);
            got=ClipboardRetry.TryGetDataObject(out read);
            uni=got?ReadFormat(read,DataFormats.UnicodeText) as string:null;
            str=got?ReadFormat(read,DataFormats.StringFormat) as string:null;
            md=got?ReadMarkdown(read):null;
            rtf=got?ReadFormat(read,DataFormats.Rtf) as string:null;
            const string wantTable="| SKUA | 23 |\r\n| --- | --- |";
            Check("eager.roundtrip-table-live",got&&uni==wantTable&&str==wantTable&&md==wantTable.Replace("\r\n","\n")&&!String.IsNullOrEmpty(rtf),
                "uni="+Show(uni)+", str="+Show(str)+", md="+Show(md)+", hasRtf="+(!String.IsNullOrEmpty(rtf)));

            liveTarget.SetText("alpha line\nbeta line");LongLineBench.Idle();
            liveTarget.source.Select(2,0);
            System.Windows.Input.ApplicationCommands.Copy.Execute(null,liveTarget.source.TextArea);
            got=ClipboardRetry.TryGetDataObject(out read);
            var lineMarker=got?ReadFormat(read,"MSDEVLineSelect") as MemoryStream:null;
            uni=got?ReadFormat(read,DataFormats.UnicodeText) as string:null;
            Check("eager.roundtrip-whole-line-marker",got&&lineMarker!=null&&lineMarker.Length==1&&uni=="alpha line\r\n",
                "marker="+(lineMarker==null?-1:lineMarker.Length)+", uni="+Show(uni));

            liveTarget.SetText("ab\nab12cd\nab34cd");LongLineBench.Idle();
            var area=liveTarget.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
            LongLineBench.Idle();
            System.Windows.Input.ApplicationCommands.Copy.Execute(null,area);
            got=ClipboardRetry.TryGetDataObject(out read);
            var rectMarker=got?ReadFormat(read,ICSharpCode.AvalonEdit.Editing.RectangleSelection.RectangularSelectionDataType) as MemoryStream:null;
            uni=got?ReadFormat(read,DataFormats.UnicodeText) as string:null;
            liveTarget.SetText("xx\nxx\nxx");LongLineBench.Idle();
            liveTarget.source.Select(1,0);
            System.Windows.Input.ApplicationCommands.Paste.Execute(null,area);
            liveTarget.FlushDocumentChanges();LongLineBench.Idle();
            Check("eager.roundtrip-rect-empty-first",got&&rectMarker!=null&&rectMarker.Length==1&&uni=="\r\n12\r\n34"&&SourceText(liveTarget)=="xx\nx12x\nx34x",
                "marker="+(rectMarker==null?-1:rectMarker.Length)+", uni="+Show(uni)+", pasted="+Show(SourceText(liveTarget)));
        });

        Use(false,delegate{
            liveSource.SetText("raw **bold** text");LongLineBench.Idle();
            liveSource.source.Select(0,17);
            System.Windows.Input.ApplicationCommands.Copy.Execute(null,liveSource.source.TextArea);
            IDataObject read;
            bool got=ClipboardRetry.TryGetDataObject(out read);
            string uni=got?ReadFormat(read,DataFormats.UnicodeText) as string:null;
            string str=got?ReadFormat(read,DataFormats.StringFormat) as string:null;
            string html=got?ReadFormat(read,DataFormats.Html) as string:null;
            Check("eager.roundtrip-raw-text-only",got&&uni=="raw **bold** text"&&str=="raw **bold** text"&&String.IsNullOrEmpty(html),
                "uni="+Show(uni)+", str="+Show(str)+", hasHtml="+(!String.IsNullOrEmpty(html)));
        });

        Use(true,delegate{
            ClipboardRetry.TrySetText(sentinel);
            liveTarget.SetText("| a | b |\n| --- | --- |\n| c | d |");LongLineBench.Idle();
            var area=liveTarget.source.TextArea;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,3),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
            LongLineBench.Idle();
            var dragArgs=new DataObjectCopyingEventArgs(new DataObject(),true);
            area.RaiseEvent(dragArgs);
            bool kept=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
            Check("eager.cancelled-drag-preserves-clipboard",dragArgs.CommandCancelled&&kept,"cancelled="+dragArgs.CommandCancelled+", clip="+Show(actual));
        });

        Use(false,delegate{
            var sb=new StringBuilder(1024*1024);
            const string chunk="한글과 이모지😀 테스트 줄 0123456789\n";
            while(sb.Length<512*1024)sb.Append(chunk);
            string large=sb.ToString();
            liveSource.SetText(large);LongLineBench.Idle();
            liveSource.source.Select(0,large.Length);
            var w=System.Diagnostics.Stopwatch.StartNew();
            System.Windows.Input.ApplicationCommands.Cut.Execute(null,liveSource.source.TextArea);
            liveSource.FlushDocumentChanges();LongLineBench.Idle();
            long cutMs=w.ElapsedMilliseconds;
            string clip;bool read=ClipboardRetry.TryGetText(out clip);
            w.Restart();
            System.Windows.Input.ApplicationCommands.Paste.Execute(null,liveSource.source.TextArea);
            liveSource.FlushDocumentChanges();LongLineBench.Idle();
            long pasteMs=w.ElapsedMilliseconds;
            Check("eager.large-cut-paste",cutMs<3000&&pasteMs<5000&&read&&clip==large.Replace("\n","\r\n")&&SourceText(liveSource)==large,
                "chars="+large.Length+", cutMs="+cutMs+", pasteMs="+pasteMs+", read="+read+", match="+(SourceText(liveSource)==large));
        });
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetClipboardData",SetLastError=true)] static extern IntPtr NativeSetClipboardData(uint format,IntPtr memory);
}
}}
