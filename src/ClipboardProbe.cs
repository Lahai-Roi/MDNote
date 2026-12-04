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
            RunCases();RunWholeDocument();RunBlankLine();RunWord();RunRichEmphasis();RunPrecedence();RunParagraphGaps();RunReadableCopy();RunLiveTableCells();RunMergedTable();RunWordList();RunPasteEscapes();RunRawCopy();RunRectangle();RunCut();RunDragMoveParity();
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

        bool reseeded=ClipboardRetry.TrySetText(sentinel);
        CloseWindow(liveTarget);
        bool noWindows=app.Windows.Count==0;
        if(noWindows)liveTarget=null;
        bool keptOnClose=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
        Check("R4-01.no-owner-fixture",reseeded&&noWindows&&keptOnClose,"seeded="+reseeded+", no windows="+noWindows+", payload survived close="+keptOnClose);
        if(!reseeded||!noWindows||!keptOnClose)return;
        bool refused=!ClipboardRetry.TrySetText(expected);
        bool kept=ClipboardRetry.TryGetText(out actual)&&actual==sentinel;
        Check("R4-01.no-owner-preserves-clipboard",refused&&kept,"refused="+refused+", prior text unchanged="+kept);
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
        Check("rectangle.copy-payload-plain",Canonical(plainText)=="1\n2\n3","plain="+Show(plainText));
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
}
}}
