using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
// Generated text only. Drive routed input and the actual combo/button handlers, then read
// the saved Markdown from disk (not a pending-style flag or a command's own result).
internal static class InputFormatProbeRunner {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal static int Run(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        var report=new StringBuilder();bool all=true;int serial=0;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');};
        bool old=ProbeDefaults.Live;MainWindow window=null;
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            ProbeDefaults.Live=true;
            string fixture=Path.Combine(outDir,"inputformat-live.md");File.WriteAllText(fixture,"seed",new UTF8Encoding(false));
            window=new MainWindow {ShowInTaskbar=false,Width=900,Height=700};window.Show();window.Left=-20000;window.Activate();
            Call(window,"LoadFileCore",fixture);window.SetMode(true);Pump();
            var editor=Field<SourceEditor>(window,"source");var combo=Field<ComboBox>(window,"sizes");
            string prefix="live ";
            foreach(string format in new[]{"bold","italic","color","size"}){
                Reset(window,"seed ");
                if(format=="bold"||format=="italic")Field<Button>(window,format=="bold"?"boldButton":"italicButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                else if(format=="color")Call(window,"SetTextColor",Colors.Red);
                else ChooseSize(window,combo,"28 px");
                Type(window,"한글");
                string markdown=Save(window,outDir,ref serial);
                string expected=format=="bold"?"**한글**":format=="italic"?"*한글*":format=="color"?"color:#FF0000":"font-size:28px";
                bool ok=markdown.Contains(expected)&&markdown.Contains("한글")&&MarkdownPlainText.Convert(markdown).Contains("seed 한글");
                check(prefix+"empty selection "+format+" survives input and save",ok,markdown);
            }
            // Typing style: a toggle with no selection arms the style and writes nothing. The
            // pair appears only with the first input, so an abandoned toggle leaves no "****"
            // (or empty span) in the source and no undo step of its own.
            Reset(window,"seed ");Click(window,"boldButton");
            bool armedQuiet=editor.Document.Text=="seed "&&editor.CaretIndex==5;
            bool armedTag=Object.Equals(Field<Button>(window,"boldButton").Tag,"Active");
            editor.Select(0,0);Pump();
            bool movedQuiet=editor.Document.Text=="seed "&&!Object.Equals(Field<Button>(window,"boldButton").Tag,"Active");
            editor.Select(editor.Document.TextLength,0);Pump();Type(window,"x");
            check(prefix+"an armed style writes nothing and a caret move cancels it",
                armedQuiet&&armedTag&&movedQuiet&&editor.Document.Text=="seed x",
                "quiet="+armedQuiet+", active="+armedTag+", moved="+movedQuiet+", text=["+editor.Document.Text+"]");
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"abc");
            check(prefix+"the first input is wrapped by the armed pair",
                editor.Document.Text=="seed **abc**"&&editor.CaretIndex==10,
                "text=["+editor.Document.Text+"] caret="+editor.CaretIndex);
            // The pair is written with the caret inside it, so the undo entry records that spot:
            // redo must put the caret back in front of the closing markers, not after them.
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"a");
            Call(window,"Undo");Pump();Call(window,"Redo");Pump();
            check(prefix+"redo of a pending-style pair restores the caret inside the pair",
                editor.Document.Text=="seed **a**"&&editor.CaretIndex==8,
                "text=["+editor.Document.Text+"] caret="+editor.CaretIndex);
            Reset(window,"seed ");Click(window,"boldButton");Click(window,"boldButton");Type(window,"abc");
            check(prefix+"a second toggle cancels the armed style",
                editor.Document.Text=="seed abc",
                "text=["+editor.Document.Text+"]");
            // An edit that keeps the caret where it was (removing the character after it) also ends
            // the arm; the toolbar must drop the lit button without waiting for a caret move.
            Reset(window,"seed END");editor.Select(5,0);Pump();
            Click(window,"boldButton");
            bool armedLit=Object.Equals(Field<Button>(window,"boldButton").Tag,"Active");
            editor.Document.Remove(5,1);Pump();
            bool armCleared=!Object.Equals(Field<Button>(window,"boldButton").Tag,"Active");
            Type(window,"X");
            check(prefix+"an armed style ends on an edit that keeps the caret",
                armedLit&&armCleared&&editor.Document.Text=="seed XND",
                "lit="+armedLit+", cleared="+armCleared+", text=["+editor.Document.Text+"]");
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"abc");Call(window,"Undo");Pump();
            check(prefix+"undo after armed typing leaves no markers",
                editor.Document.Text=="seed "&&editor.CaretIndex==5,
                "text=["+editor.Document.Text+"] caret="+editor.CaretIndex);
            // One character per input, the way a keyboard delivers them: the pair written by the
            // first character belongs to the same typing run, so one Ctrl+Z takes all of `**abc**`.
            Reset(window,"seed ");Click(window,"boldButton");
            Type(window,"a");Type(window,"b");Type(window,"c");
            string perChar=editor.Document.Text;
            Call(window,"Undo");Pump();
            string afterOneUndo=editor.Document.Text;
            Call(window,"Redo");Pump();
            string afterRedo=editor.Document.Text;
            check(prefix+"one undo takes a pending-style run typed one character at a time",
                perChar=="seed **abc**"&&afterOneUndo=="seed "&&afterRedo==perChar,
                "typed=["+perChar+"] undo=["+afterOneUndo+"] redo=["+afterRedo+"] caret="+editor.CaretIndex);
            Reset(window,"seed ");Call(window,"SetTextColor",Colors.Red);
            editor.Select(editor.Document.TextLength,0);Pump();
            check(prefix+"an abandoned colour arm leaves no span",editor.Document.Text=="seed ",
                "text=["+editor.Document.Text+"]");
            Reset(window,"seed ");ChooseSize(window,combo,"28 px");
            editor.Select(editor.Document.TextLength,0);Pump();
            check(prefix+"an abandoned size arm leaves no span",editor.Document.Text=="seed ",
                "text=["+editor.Document.Text+"]");
            Reset(window,"seed ");ChooseSize(window,combo,"28 px");Type(window,"재선택");
            string sameSize=Save(window,outDir,ref serial);check(prefix+"same dropdown item applies at a new caret",sameSize.Contains("font-size:28px"),sameSize);
            // A size chosen at a caret with no selection arms the style for the text typed next,
            // exactly like the bold toggle: the box shows the pending size until the first input,
            // and a caret move before typing drops it.
            Reset(window,"seed ");ChooseSize(window,combo,"20 px");
            string pendingCaption=combo.Text;
            Type(window,"가");
            string sizedTyping=Save(window,outDir,ref serial);
            check(prefix+"a chosen size is a pending style shown in the box",
                pendingCaption=="20 px"&&sizedTyping.Contains("font-size:20px")&&sizedTyping.Contains("가"),
                "box=["+pendingCaption+"] md=["+sizedTyping.Replace('\r',' ').Replace('\n','|')+"]");
            Reset(window,"seed ");ChooseSize(window,combo,"20 px");
            editor.Select(0,0);Pump();
            Type(window,"가");
            string cancelledSize=Save(window,outDir,ref serial);
            check(prefix+"a caret move cancels the pending size",cancelledSize=="가seed "&&combo.Text!="20 px",
                "md=["+cancelledSize.Replace('\r',' ').Replace('\n','|')+"] box=["+combo.Text+"]");
            foreach(Key key in new[]{Key.Enter,Key.Escape}){
                Reset(window,"seed ");FocusSize(window,combo);combo.Text="32";
                var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(combo),Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};combo.RaiseEvent(args);Pump();
                editor.Focus();Pump();Type(window,"키");
                string markdown=Save(window,outDir,ref serial);
                bool size=markdown.Contains("font-size:32px");
                check(prefix+"size box "+key+(key==Key.Enter?" applies":" cancels"),args.Handled&&(key==Key.Enter?size:markdown=="seed 키"),markdown+", handled="+args.Handled);
            }
            // Matching a dropdown label must not auto-apply while the editable box owns
            // focus: WPF also raises SelectionChanged for this typed text.
            foreach(Key key in new[]{Key.Enter,Key.Escape}){
                Reset(window,"seed ");FocusSize(window,combo);combo.Text="48 px";Pump();
                var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(combo),Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};combo.RaiseEvent(args);Pump();Type(window,"라벨");
                string markdown=Save(window,outDir,ref serial);bool size=markdown.Contains("font-size:48px");check(prefix+"exact size label "+key,args.Handled&&(key==Key.Enter?size:markdown=="seed 라벨"),markdown);
            }
            // An open popup stages its selection; Escape must discard that choice too.
            Reset(window,"seed ");FocusSize(window,combo);combo.IsDropDownOpen=true;Pump();combo.SelectedItem="40 px";
            combo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(combo),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump();Type(window,"취소");
            string cancelled=Save(window,outDir,ref serial);check(prefix+"dropdown Escape cancels",!cancelled.Contains("font-size:40px"),cancelled);
            VerifyUndoRuns(window,check);
            VerifyLinkFormats(window,check);
            VerifyWholeSelectionFormats(window,check);
            VerifyReleaseFixes(window,check);
            VerifyOverlapFormatting(window,check);
            VerifyHighlightToggles(window,check);
            VerifyFenceDeletes(window,check);
            VerifyBasicLineJoinDeletes(window,check);
            VerifySharedKeyPlans(window,check);
            VerifyStructureGateMatrix(window,check);
            // The picker polling and save-dialog ownership checks do not use the removed rich
            // surface; the source-only window still runs their product paths.
            VerifyPickerTimer(window,check);VerifySaveDialog(window,check);
            VerifyDirectClosers(window,check);
            FieldSet(window,"saved",Property<string>(window,"text"));FieldSet(window,"savedTextMode",Property<bool>(window,"PlainText"));window.Close();window=null;
        }catch(Exception ex){check("exception",false,ex.ToString());}
        finally{if(window!=null){FieldSet(window,"imeComposing",false);FieldSet(window,"saved",Property<string>(window,"text"));FieldSet(window,"savedTextMode",Property<bool>(window,"PlainText"));window.Close();}ProbeDefaults.Live=old;}
        foreach(string state in new[]{"PASS","FAIL"}){string file=Path.Combine(outDir,"inputformat-probe-"+state+".txt");if(File.Exists(file))File.Delete(file);}
        File.WriteAllText(Path.Combine(outDir,"inputformat-probe-"+(all?"PASS":"FAIL")+".txt"),report.ToString(),new UTF8Encoding(false));return all?0:1;
    }
    // 11-09 user video: every drag edge of ==테스트== must light/remove highlight, and code
    // and highlight replace one another for selections and for the next typed run. No clipboard/IME.
    static void VerifyHighlightToggles(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        foreach(bool live in new[]{false,true}){
            Call(window,"SetLiveMode",live);Pump();
            string mode=live?"live highlight ":"basic highlight ";
            string seed="==테스트==";
            foreach(bool reverse in new[]{false,true})for(int a=0;a<=2;a++)for(int b=5;b<=7;b++){
                Reset(window,seed);
                editor.Select(a,b-a);
                if(reverse){editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(editor.TextArea,b,a);editor.TextArea.Caret.Offset=a;}
                Pump();
                bool lit=FormatLit(window,"markButton")&&!FormatLit(window,"codeButton");
                Click(window,"markButton");string plain=editor.Document.Text;
                bool off=!FormatLit(window,"markButton");
                Call(window,"Undo");Pump();string undone=editor.Document.Text;
                Call(window,"Redo");Pump();
                check(mode+"drag edges "+a+".."+b+(reverse?" reverse":" forward"),
                    lit&&off&&plain=="테스트"&&undone==seed&&editor.Document.Text==plain,
                    "lit="+lit+", off="+off+", removed=["+plain+"] undo=["+undone+"] redo=["+editor.Document.Text+"]");
            }
            Reset(window,seed);editor.Select(3,1);Pump();bool innerLit=FormatLit(window,"markButton");
            Click(window,"markButton");
            check(mode+"one selected syllable loses only its highlight",innerLit&&editor.Document.Text=="==테==스==트==",
                "lit="+innerLit+", text=["+editor.Document.Text+"]");
            Reset(window,"==테스트== 보통");editor.Select(0,editor.Document.TextLength);Pump();
            bool mixedOff=!FormatLit(window,"markButton");Click(window,"markButton");string mixed=editor.Document.Text;
            Click(window,"markButton");
            check(mode+"mixed selection applies then removes",mixedOff&&mixed=="==테스트 보통=="&&editor.Document.Text=="테스트 보통",
                "mixed off="+mixedOff+", applied=["+mixed+"] removed=["+editor.Document.Text+"]");
            for(int a=0;a<=2;a++)for(int b=5;b<=7;b++){
                HighlightReplacement(window,check,mode+"selection to code "+a+".."+b,seed,a,b-a,"codeButton","`테스트`");
            }
            HighlightReplacement(window,check,mode+"code selection to highlight","`테스트`",1,3,"markButton","==테스트==");
            HighlightReplacement(window,check,mode+"whole code selection to highlight","`테스트`",0,5,"markButton","==테스트==");
            HighlightReplacement(window,check,mode+"partial code selection to highlight","`테스트`",2,1,"markButton","==테스트==");
            HighlightReplacement(window,check,mode+"partial highlight to code","==앞 테스트 뒤==",4,3,"codeButton","==앞== `테스트` ==뒤==");
            HighlightReplacement(window,check,mode+"padded code to highlight","` 테스트 `",2,3,"markButton","==테스트==");
            HighlightReplacement(window,check,mode+"literal equals in code stay visible","`==x==`",0,7,"markButton","=="+"\\=\\=x\\=\\="+"==");
            HighlightReplacement(window,check,mode+"nested bold keeps bold","==**테스트**==",4,3,"codeButton","**`테스트`**");
            HighlightReplacement(window,check,mode+"code in link loses code","[`테스트`](u)",2,3,"markButton","==[테스트](u)==");
            HighlightReplacement(window,check,mode+"table cell keeps pipes","| ==테스트== | b |\n|---|---|",4,3,"codeButton","| `테스트` | b |\n|---|---|");
            HighlightReplacement(window,check,mode+"heading keeps prefix","## ==테스트==",5,3,"codeButton","## `테스트`");
            HighlightReplacement(window,check,mode+"CRLF selection keeps lines","==하나==\r\n==둘==",0,13,"codeButton","`하나`\r\n`둘`");
            foreach(bool codeLast in new[]{false,true}){
                string first=codeLast?"markButton":"codeButton",last=codeLast?"codeButton":"markButton";
                Reset(window,"");Click(window,first);Click(window,last);
                bool exclusive=FormatLit(window,last)&&!FormatLit(window,first);
                Type(window,"테스트");string typed=editor.Document.Text;
                Call(window,"Undo");Pump();string undone=editor.Document.Text;
                Call(window,"Redo");Pump();
                string expected=codeLast?"`테스트`":"==테스트==";
                check(mode+"later armed choice wins "+last,exclusive&&typed==expected&&undone==""&&editor.Document.Text==typed,
                    "exclusive="+exclusive+", typed=["+typed+"] undo=["+undone+"] redo=["+editor.Document.Text+"]");
                Reset(window,"");Click(window,"boldButton");Click(window,first);Click(window,last);Type(window,"테스트");
                check(mode+"replacement preserves other armed styles "+last,editor.Document.Text=="**"+expected+"**","text=["+editor.Document.Text+"]");
                Reset(window,"");Click(window,first);Click(window,last);Click(window,last);Type(window,"테스트");
                check(mode+"second press cancels the replacement "+last,editor.Document.Text=="테스트","text=["+editor.Document.Text+"]");
            }
            HighlightTypingReplacement(window,check,mode+"code at highlight start",seed,2,"codeButton","`X`==테스트==");
            HighlightTypingReplacement(window,check,mode+"code at highlight end",seed,5,"codeButton","==테스트==`X`");
            HighlightTypingReplacement(window,check,mode+"code after highlight closer",seed,7,"codeButton","==테스트==`X`");
            HighlightTypingReplacement(window,check,mode+"highlight at code start","`테스트`",1,"markButton","==X==`테스트`");
            HighlightTypingReplacement(window,check,mode+"highlight at code end","`테스트`",4,"markButton","`테스트`==X==");
            HighlightTypingReplacement(window,check,mode+"typing splits a highlight run","==앞 뒤==",4,"codeButton","==앞== `X`==뒤==");
        }
        Call(window,"SetLiveMode",true);Pump();
    }
    static bool FormatLit(MainWindow window,string name){return Object.Equals(Field<Button>(window,name).Tag,"Active");}
    static void HighlightReplacement(MainWindow window,Action<string,bool,string> check,string name,string seed,int start,int length,string button,string expected){
        Reset(window,seed);var editor=Field<SourceEditor>(window,"source");editor.Select(start,length);Pump();
        Click(window,button);string actual=editor.Document.Text;
        // Multi-line selections deliberately report neither inline button rather than scanning
        // the entire selected document on every caret event. They still must never report both.
        bool multipleLines=editor.Document.GetLineByOffset(editor.SelectionStart)!=editor.Document.GetLineByOffset(editor.SelectionStart+editor.SelectionLength);
        bool exclusive=(multipleLines||FormatLit(window,button))&&!FormatLit(window,button=="codeButton"?"markButton":"codeButton");
        Call(window,"Undo");Pump();string undone=editor.Document.Text;
        Call(window,"Redo");Pump();
        check(name,actual==expected&&exclusive&&undone==seed&&editor.Document.Text==actual,
            "exclusive="+exclusive+", text=["+Flat(actual)+"] expected=["+Flat(expected)+"] undo=["+Flat(undone)+"]");
    }
    static void HighlightTypingReplacement(MainWindow window,Action<string,bool,string> check,string name,string seed,int caret,string button,string expected){
        Reset(window,seed);var editor=Field<SourceEditor>(window,"source");editor.Select(caret,0);Pump();Click(window,button);
        bool exclusive=FormatLit(window,button)&&!FormatLit(window,button=="codeButton"?"markButton":"codeButton");
        string inputTrace="";
        EventHandler moved=delegate{inputTrace+=" move="+editor.CaretIndex+" arm="+Property<bool>(window,"TypingStyleArmed");};
        editor.TextArea.Caret.PositionChanged+=moved;
        Type(window,"X");editor.TextArea.Caret.PositionChanged-=moved;
        string actual=editor.Document.Text;Call(window,"Undo");Pump();
        check(name,exclusive&&actual==expected&&editor.Document.Text==seed,
            "exclusive="+exclusive+", text=["+actual+"] expected=["+expected+"] undo=["+editor.Document.Text+"]"+inputTrace);
    }

    // Real-use regressions on the basic (markers hidden) surface, built through the toolbar the
    // way a user does it, not from a loaded literal:
    //  1. Enter between "b" and "c" of a nested run closes every pair on the first line and opens
    //     the same pairs on the second, so no marker is drawn as text; one undo restores the line.
    //  2. Typing at the drawn end of the run lands inside every pair, bold included (11-05 user decision:
    //     the toolbar shows the style lit there, so the typed text takes it; it replaced the 11-01 rule).
    static void VerifyOverlapFormatting(MainWindow window,Action<string,bool,string> check){
        Call(window,"SetLiveMode",false);Pump();
        string[] names={"bold","italic","strike","code","size","color","bold+size","bold+color","size+color","bold+size+color"};
        string[][] sets={new[]{"bold"},new[]{"italic"},new[]{"strike"},new[]{"code"},new[]{"size"},new[]{"color"},new[]{"bold","size"},new[]{"bold","color"},new[]{"size","color"},new[]{"bold","size","color"}};
        for(int i=0;i<names.Length;i++){
            string built=BuildOverlapRun(window,sets[i]);
            int abc=built.IndexOf("abc",StringComparison.Ordinal);
            if(abc<0){check("basic overlap build "+names[i],false,"text=["+Flat(built)+"]");continue;}
            VerifyOverlapEnter(window,check,names[i],built,abc);
            VerifyOverlapAppend(window,check,names[i],built,abc);
        }
        // The user's document is a normal CRLF file with lines above the edited line.
        Reset(window,"first\r\n");Type(window,"abc");
        string onLaterLine=ApplyOverlapStyles(window,new[]{"bold","size","color"});
        int later=onLaterLine.IndexOf("abc",StringComparison.Ordinal);
        if(later>=0){
            VerifyOverlapEnter(window,check,"CRLF line after text",onLaterLine,later);
            Reset(window,"first\r\n");Type(window,"abc");
            string again=ApplyOverlapStyles(window,new[]{"bold","size","color"});
            VerifyOverlapAppend(window,check,"CRLF line after text",again,again.IndexOf("abc",StringComparison.Ordinal));
        }
        // The same rules on nestings a command-built run does not produce: two separate spans
        // outside the emphasis, a span inside the emphasis, and mixed emphasis pairs.
        string[] literals={
            "<span style=\"color:#FF0000\"><span style=\"font-size:20px\">**abc**</span></span>",
            "**<span style=\"color:#FF0000;font-size:20px\">abc</span>**",
            "<span style=\"font-size:20px\">***abc***</span>",
            "<span style=\"font-size:20px\">~~abc~~</span>",
            "**~~abc~~**"
        };
        for(int i=0;i<literals.Length;i++){
            string source=literals[i];int abc=source.IndexOf("abc",StringComparison.Ordinal);
            Reset(window,source);Pump();
            VerifyOverlapEnter(window,check,"literal "+i,source,abc);
            // VerifyOverlapEnter undoes back to the built text; the literal survives that.
            Reset(window,source);Pump();
            VerifyOverlapAppend(window,check,"literal "+i,source,abc);
        }
        Call(window,"SetLiveMode",true);Pump();
    }
    // Applies the requested formats to a fresh `abc` through the real buttons, dropdown and colour
    // command, re-selecting the visible word before each step like the user's selection.
    static string BuildOverlapRun(MainWindow window,string[] styles){
        Reset(window,"");Type(window,"abc");
        return ApplyOverlapStyles(window,styles);
    }
    static string ApplyOverlapStyles(MainWindow window,string[] styles){
        var editor=Field<SourceEditor>(window,"source");var combo=Field<ComboBox>(window,"sizes");
        foreach(string style in styles){
            int at=editor.Document.Text.IndexOf("abc",StringComparison.Ordinal);
            if(at<0)break;
            editor.Select(at,3);Pump();
            if(style=="bold")Click(window,"boldButton");
            else if(style=="italic")Click(window,"italicButton");
            else if(style=="strike")Click(window,"strikeButton");
            else if(style=="code")Click(window,"codeButton");
            else if(style=="size")ChooseSize(window,combo,"20 px");
            else if(style=="color")Call(window,"SetTextColor",Colors.Red);
        }
        return editor.Document.Text;
    }
    static void VerifyOverlapEnter(MainWindow window,Action<string,bool,string> check,string name,string built,int abc){
        var editor=Field<SourceEditor>(window,"source");
        editor.Select(abc+2,0);Pump();
        bool handled=PressEnter(window);
        string actual=editor.Document.Text;
        int lineStart=Math.Max(built.LastIndexOf('\n',Math.Max(0,abc-1))+1,0);
        string openers=built.Substring(lineStart,abc-lineStart),closers=built.Substring(abc+3);
        // InlineEnter inherits the nearest earlier line delimiter ("\n" in a one-line buffer).
        string newline=built.IndexOf('\r')>=0?"\r\n":"\n";
        string expected=built.Substring(0,abc+2)+closers+newline+openers+built.Substring(abc+2,1)+closers;
        check("basic overlap Enter "+name,handled&&actual==expected,
            "handled="+handled+", text=["+Flat(actual)+"], built=["+Flat(built)+"], expected=["+Flat(expected)+"]");
        Call(window,"Undo");Pump();
        check("basic overlap Enter undo "+name,editor.Document.Text==built,"text=["+Flat(editor.Document.Text)+"]");
    }
    static void VerifyOverlapAppend(MainWindow window,Action<string,bool,string> check,string name,string built,int abc){
        var editor=Field<SourceEditor>(window,"source");
        // The drawn end draws the closers as nothing: the caret may sit at their outer edge.
        editor.Select(built.Length,0);Pump();
        Type(window,"d");
        string outer=editor.Document.Text;
        string expected=built.Insert(abc+3,"d");
        check("basic overlap typing at the drawn end "+name,outer==expected,
            "text=["+Flat(outer)+"], expected=["+Flat(expected)+"]");
        Call(window,"Undo");Pump();
        bool undone=editor.Document.Text==built;
        // And from the inner edge, directly in front of the hidden closers.
        editor.Select(abc+3,0);Pump();
        Type(window,"e");
        string inner=editor.Document.Text;
        string innerExpected=built.Insert(abc+3,"e");
        check("basic overlap typing at the inner edge "+name,undone&&inner==innerExpected,
            "undo=["+undone+"] text=["+Flat(inner)+"], expected=["+Flat(innerExpected)+"]");
        Call(window,"Undo");Pump();
        // The caret a command leaves between the emphasis closer and the tag closer draws on the
        // same spot as the text end; input there belongs inside every pair as well. Only a
        // leading emphasis closer gives a valid boundary there (a tag closer has no caret stop
        // between its characters).
        int closerStart=abc+3,emphasis=0;
        if(closerStart+2<=built.Length&&(built.Substring(closerStart,2)=="**"||built.Substring(closerStart,2)=="~~"))emphasis=2;
        else if(closerStart<built.Length&&(built[closerStart]=='*'||built[closerStart]=='`'))emphasis=1;
        if(emphasis>0){
            editor.Select(closerStart+emphasis,0);Pump();
            Type(window,"f");
            string between=editor.Document.Text;
            // A caret between the emphasis closer and a tag closer draws on the same spot: inside every pair.
            string betweenExpected=built.Insert(abc+3,"f");
            check("basic overlap typing just past the emphasis closer "+name,between==betweenExpected,
                "text=["+Flat(between)+"], expected=["+Flat(betweenExpected)+"]");
            Call(window,"Undo");Pump();
        }
    }
    // The keyboard path SourceStructuralKeys takes: PreviewKeyDown, then KeyDown when the
    // structural handler declined. No real key is sent.
    static bool PressEnter(MainWindow window){
        var editor=Field<SourceEditor>(window,"source");
        var preview=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(editor.TextArea),Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        editor.TextArea.RaiseEvent(preview);Pump();
        bool handled=preview.Handled;
        if(!handled){
            var down=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(editor.TextArea),Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent};
            editor.TextArea.RaiseEvent(down);Pump();
        }
        return handled;
    }
    static string Flat(string text){return text==null?"null":text.Replace("\r","\\r").Replace("\n","\\n");}
    // Undo step boundaries: a caret the user moved into an older typing run is its own step, a
    // pending-style pair typed on one character at a time stays one step, and a caret moved
    // inside that pair splits the run. Run in both views (basic hides the markers, live shows
    // the caret line as source); the source/typing path is shared, the document edits differ.
    static void VerifyUndoRuns(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");var combo=Field<ComboBox>(window,"sizes");
        foreach(bool live in new[]{false,true}){
            Call(window,"SetLiveMode",live);Pump();
            string prefix=live?"live run ":"basic run ";
            // (a) hello, two presses of ←, then X: X alone must be one step and the run the next.
            Reset(window,"seed ");Type(window,"hello");editor.Select(editor.Document.TextLength-2,0);Pump();Type(window,"X");
            string typed=editor.Document.Text;Call(window,"Undo");Pump();string once=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"a caret moved into a typed run keeps its own undo step",
                typed=="seed helXlo"&&once=="seed hello"&&editor.Document.Text=="seed ",
                "typed=["+typed+"] once=["+once+"] twice=["+editor.Document.Text+"]");
            // (b) one continuous typing run is one step: the space and the word typed after it
            // join the run (the old word-boundary split is gone).
            Reset(window,"seed ");Type(window,"a");Type(window,"b");Type(window," ");Type(window,"c");
            string run=editor.Document.Text;Call(window,"Undo");Pump();string runOnce=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"one undo takes the space and the word typed after it",
                run=="seed ab c"&&runOnce=="seed "&&editor.Document.Text=="seed ",
                "typed=["+run+"] once=["+runOnce+"] twice=["+editor.Document.Text+"]");
            // (c) the armed pair typed one character at a time is one undo step, in every style.
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"a");Type(window,"b");Type(window,"c");
            string pair=editor.Document.Text;Call(window,"Undo");Pump();string pairOnce=editor.Document.Text;
            check(prefix+"one undo takes a pending-style run typed one character at a time",
                pair=="seed **abc**"&&pairOnce=="seed ","typed=["+pair+"] undo=["+pairOnce+"]");
            Reset(window,"seed ");ChooseSize(window,combo,"20 px");Type(window,"a");Type(window,"b");
            string sized=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"one undo takes a size-pair run typed one character at a time",
                sized.StartsWith("seed <span style=\"font-size:20px\">ab</span>")&&editor.Document.Text=="seed ",
                "typed=["+sized+"] undo=["+editor.Document.Text+"]");
            Reset(window,"seed ");Call(window,"SetTextColor",Colors.Red);Type(window,"a");Type(window,"b");
            string coloured=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"one undo takes a colour-pair run typed one character at a time",
                coloured.StartsWith("seed <span style=\"color:#FF0000\">ab</span>")&&editor.Document.Text=="seed ",
                "typed=["+coloured+"] undo=["+editor.Document.Text+"]");
            // (d) a caret moved inside the pair starts a new step, before and after the run's
            // second character.
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"a");editor.Select(editor.CaretIndex-1,0);Pump();Type(window,"b");
            string back=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"a caret moved inside the pair starts its own step",
                back=="seed **ba**"&&editor.Document.Text=="seed **a**","typed=["+back+"] undo=["+editor.Document.Text+"]");
            Reset(window,"seed ");Click(window,"boldButton");Type(window,"a");Type(window,"b");editor.Select(editor.CaretIndex-1,0);Pump();Type(window,"c");
            string moved=editor.Document.Text;Call(window,"Undo");Pump();
            check(prefix+"a caret moved into a typed pair run starts its own step",
                moved=="seed **acb**"&&editor.Document.Text=="seed **ab**","typed=["+moved+"] undo=["+editor.Document.Text+"]");
            // (e) The same offset reached again after a caret left the run is still a new step: the
            // user's report moved away with the arrows and typed on at the run's end, and one undo
            // took both runs.
            Reset(window,"seed ");Type(window,"a");Type(window,"b");
            int runEnd=editor.CaretIndex;
            editor.Select(runEnd-1,0);Pump();editor.Select(runEnd,0);Pump();Type(window,"c");
            string returned=editor.Document.Text;Call(window,"Undo");Pump();string returnedOnce=editor.Document.Text;
            check(prefix+"a caret that left and came back still starts a new step",
                returned=="seed abc"&&returnedOnce=="seed ab",
                "typed=["+returned+"] once=["+returnedOnce+"]");
            // (f) A space typed while the closing-edge move is waiting only extends that gap. It
            // must stay a typing entry: an empty update opened for the refused move used to take
            // the typing-run flag, and the space that landed after it was recorded as a plain edit.
            Reset(window,"");Type(window,"ab");editor.Select(0,2);Pump();Click(window,"boldButton");
            string pairText=editor.Document.Text;
            editor.Select(pairText.Length-2,0);Pump();Type(window," ");Type(window," ");
            // Both views keep the space outside the pair: the closing-edge move puts it past the
            // closers on the live raw caret line too (MarkdownLivePreview.HiddenCloseTypingEntering),
            // and only the next non-space character takes the gap back inside the pair.
            string gapTypedText=pairText+"  ";
            bool gapTyped=LastEntryTyped(window);
            check(prefix+"a space that only extends a closing-edge gap stays a typing entry",
                pairText=="**ab**"&&editor.Document.Text==gapTypedText&&gapTyped,
                "pair=["+pairText+"] text=["+editor.Document.Text+"] typed="+gapTyped);
        }
        Call(window,"SetLiveMode",true);Pump();
    }
    // A toolbar style on a selection that covers a link's visible text wraps the whole link from
    // outside its markup (user, 2026-10-31, b56: the pen button wrote its pair inside "[...]",
    // which the live parse never reads, so the link showed raw source). The selection is the
    // label's first character, the buttons are the real ones, and the second press uses the
    // selection the command left, exactly the toggle a user gets.
    static void VerifyLinkFormats(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        foreach(bool live in new[]{false,true}){
            Call(window,"SetLiveMode",live);Pump();
            string prefix=live?"live link ":"basic link ";
            LinkCase(window,check,editor,prefix+"bold wraps the whole link","[t](u)","boldButton","**[t](u)**","[t](u)");
            // Backticks around "[t](u)" would draw the link's markup as code: the pen styles the
            // whole label inside the brackets, so the link stays a link.
            LinkCase(window,check,editor,prefix+"pen styles the whole label inside the link","[t](u)","codeButton","[`t`](u)","[t](u)");
            LinkCase(window,check,editor,prefix+"bold toggles a bold link off","**[t](u)**","boldButton","[t](u)","**[t](u)**");
            LinkCase(window,check,editor,prefix+"pen keeps a bold link a link","**[t](u)**","codeButton","**[`t`](u)**","**[t](u)**");
            LinkCase(window,check,editor,prefix+"a partial label selection takes the whole link","[가나다](https://example.com)","boldButton",
                "**[가나다](https://example.com)**","[가나다](https://example.com)");
        }
        Call(window,"SetLiveMode",true);Pump();
        // One undo takes the wrap back, and the text around the link keeps its own place.
        Reset(window,"앞 [t](u) 뒤");
        editor.Select(3,1);Pump();
        Click(window,"codeButton");
        string wrapped=editor.Document.Text;
        Call(window,"Undo");Pump();
        check("link one undo restores the line",wrapped=="앞 [`t`](u) 뒤"&&editor.Document.Text=="앞 [t](u) 뒤",
            "wrapped=["+wrapped+"] undo=["+editor.Document.Text+"]");
    }
    static void LinkCase(MainWindow window,Action<string,bool,string> check,SourceEditor editor,string name,string source,string button,string first,string second){
        Reset(window,source);
        editor.Select(source.IndexOf('[')+1,1);Pump();
        Click(window,button);
        string after=editor.Document.Text;
        Click(window,button);
        string back=editor.Document.Text;
        check(name,after==first&&back==second,"press=["+after+"] toggle=["+back+"] expected=["+first+"] / ["+second+"]");
    }
    // Word/Google Docs behavior the user asked for (release blockers, videos 14:37/14:38): a
    // selection that mixes styled and plain text takes the style as a whole, a selection already
    // in the style loses it as a whole (also from the middle of a longer run), and no result may
    // leave a pair the parser cannot draw ("****", a closer after a space, a marker inside
    // backticks). Read back from the drawn text: the line must still render, not show the source.
    static void VerifyWholeSelectionFormats(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        Call(window,"SetLiveMode",false);Pump();
        string plain="빌드 결과가 「지금 번역」과 같을 때만 바뀝니다.";
        // Rule A: half bold -> one pair around the whole selection -> no bold at all.
        Reset(window,"**가나다** 라마");
        editor.Select(2,8);Pump();
        Click(window,"boldButton");
        string applied=editor.Document.Text;
        Click(window,"boldButton");
        string removed=editor.Document.Text;
        check("rule A half-bold selection takes the whole style",
            applied=="**가나다 라마**"&&removed=="가나다 라마"&&applied.IndexOf("****",StringComparison.Ordinal)<0,
            "applied=["+applied+"] removed=["+removed+"]");
        // Rule B: the user's line, a word selected inside the longer run. The closer moves to the
        // last spot the parser accepts (before the space), so the rest stays bold and nothing is
        // drawn as raw source.
        string line="**빌드 결과가 「지금 번역」과 같을 때만** 바뀝니다.";
        Reset(window,line);
        int at=line.IndexOf('「');
        editor.Select(at,"「지금 번역」".Length);Pump();
        Click(window,"boldButton");
        string split=editor.Document.Text;
        string expected="**빌드 결과가** 「지금 번역」**과 같을 때만** 바뀝니다.";
        check("rule B unbold inside a run splits it",split==expected,"text=["+split+"] expected=["+expected+"]");
        check("rule B split renders without markers",NoVisibleMarker(window,plain),"visible=["+Visible(window)+"]");
        Click(window,"boldButton");
        string rebold=editor.Document.Text;
        check("rule B toggle back re-bolds only the word",
            rebold=="**빌드 결과가** **「지금 번역」과 같을 때만** 바뀝니다."&&NoVisibleMarker(window,plain),
            "text=["+rebold+"] visible=["+Visible(window)+"]");
        // Bug C: italic and colour on the same word, then the B and I toggles: every pair stays
        // balanced and the drawn line keeps its text and shows no marker.
        Reset(window,line);
        editor.Select(at,"「지금 번역」".Length);Pump();
        Click(window,"italicButton");
        Call(window,"SetTextColor",Colors.Red);Pump();
        bool colored=NoVisibleMarker(window,plain);
        Click(window,"boldButton");
        bool afterBold=NoVisibleMarker(window,plain);
        Click(window,"italicButton");
        bool afterItalic=NoVisibleMarker(window,plain);
        string bugC=editor.Document.Text;
        check("bug C toggles keep the line balanced and rendered",
            colored&&afterBold&&afterItalic&&bugC.IndexOf("****",StringComparison.Ordinal)<0&&EvenStars(bugC)&&EvenTildes(bugC),
            "colored="+colored+", after B="+afterBold+", after I="+afterItalic+", visible=["+Visible(window)+"], text=["+bugC+"]");
        // A selection inside inline code never takes emphasis markers between the backticks:
        // emphasis wraps the whole run, while code toggles only the selected part and round-trips.
        Reset(window,"`{행, 원문, ...}`");
        editor.Select(2,1);Pump();
        Click(window,"boldButton");
        string aroundCode=editor.Document.Text;
        Click(window,"strikeButton");
        string strikeCode=editor.Document.Text;
        bool insideWhole=aroundCode=="**`{행, 원문, ...}`**"
            &&strikeCode=="**~~`{행, 원문, ...}`~~**";
        Reset(window,"`{행, 원문, ...}`");
        editor.Select(2,1);Pump();
        Click(window,"codeButton");
        string penInCode=editor.Document.Text;
        bool penDrawn=NoVisibleMarker(window,"{행, 원문, ...}");
        Click(window,"codeButton");
        string penRestored=editor.Document.Text;
        check("a selection inside inline code keeps its backticks whole",
            insideWhole&&penInCode=="`{`행`, 원문, ...}`"&&penDrawn&&penRestored=="`{행, 원문, ...}`",
            "bold=["+aroundCode+"] strike=["+strikeCode+"] pen=["+penInCode+"] drawn="+penDrawn+" restored=["+penRestored+"]");
        // The user's 14:26 video: a drag from the line start takes the hidden "**[" too, and the
        // pen turned the whole bold link into raw code. The label takes the code inside the link,
        // the line still draws as text, and a second press restores the source.
        string video="**[다운로드 페이지](https://example.com/r)**에서 `x.exe`를 받으면 돼.";
        Reset(window,video);
        editor.Select(0,"**[다운로드 페이지".Length);Pump();
        Click(window,"codeButton");
        string penLink=editor.Document.Text;
        bool penLinkDrawn=Visible(window)=="다운로드 페이지에서 x.exe를 받으면 돼.";
        Click(window,"codeButton");
        check("pen on a dragged bold link keeps the link",
            penLink=="**[`다운로드 페이지`](https://example.com/r)**에서 `x.exe`를 받으면 돼."&&penLinkDrawn&&editor.Document.Text==video,
            "pen=["+penLink+"] drawn="+penLinkDrawn+" visible=["+Visible(window)+"] toggle=["+editor.Document.Text+"]");
        // A selection that cuts a bold run: the "**" stays outside the backticks on both presses.
        Reset(window,"**굵은 글자** 보통");
        editor.Select(5,"글자** 보통".Length);Pump();
        Click(window,"codeButton");
        string penCut=editor.Document.Text;
        bool penCutDrawn=NoVisibleMarker(window,"굵은 글자 보통");
        Click(window,"codeButton");
        check("pen across a bold edge keeps the pair closed",
            penCut=="**굵은 `글자`** `보통`"&&penCutDrawn&&editor.Document.Text=="**굵은 글자** 보통",
            "pen=["+penCut+"] drawn="+penCutDrawn+" toggle=["+editor.Document.Text+"]");
        Call(window,"SetLiveMode",true);Pump();
    }
    // Release-blocker videos (11-01 16:45, 16:46 and the list dropdown, basic view): the code
    // button takes a fenced block back to plain lines and fences it again, one syllable inside a
    // word takes every inline style, and converting/removing a list marker leaves no spaces
    // behind (the view hides a marker's separator run, so a stray one showed only after removal).
    static void VerifyReleaseFixes(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        Call(window,"SetLiveMode",false);Pump();
        Reset(window,"a\nb");Pump();
        string nl=editor.Document.Text.IndexOf('\r')>=0?"\r\n":"\n";
        string block="```"+nl+"원화 = 엔화 × 8.5"+nl+"예) 1,000엔 × 8.5 = 약 8,500원"+nl+"```";
        string inside="원화 = 엔화 × 8.5"+nl+"예) 1,000엔 × 8.5 = 약 8,500원";
        Reset(window,block);
        editor.Select(block.IndexOf("원화"),0);Pump();
        Click(window,"blockButton");
        string opened=editor.Document.Text;
        Click(window,"blockButton");
        string refenced=editor.Document.Text;
        check("code button inside a block removes its fences and keeps the code",opened==inside&&refenced==block,
            "opened=["+Flat(opened)+"] refenced=["+Flat(refenced)+"]");
        // The user's drag takes both fence lines with the code; the same press still toggles off.
        Reset(window,block);
        editor.Select(0,block.Length);Pump();
        Click(window,"blockButton");
        check("code button over a whole dragged block removes its fences",editor.Document.Text==inside,
            "text=["+Flat(editor.Document.Text)+"]");
        // One syllable inside a word: the pair lands around that syllable for every style, and the
        // second press (on the selection the command left) takes it back.
        string line="표에는 굵직한 동선만. **자주 바뀌는** 세부 일정은 아래에 따로 적기.";
        string[] buttons={"strikeButton","boldButton","italicButton"};
        string[] marks={"~~","**","*"};
        string[] names={"strike","bold","italic"};
        int syllable=line.IndexOf("세부",StringComparison.Ordinal)+1;
        for(int i=0;i<buttons.Length;i++){
            string expected=line.Substring(0,syllable)+marks[i]+"부"+marks[i]+line.Substring(syllable+1);
            Reset(window,line);
            editor.Select(syllable,1);Pump();
            Click(window,buttons[i]);
            string applied=editor.Document.Text;
            Click(window,buttons[i]);
            check("one syllable inside a word takes "+names[i],applied==expected&&editor.Document.Text==line,
                "applied=["+Flat(applied)+"] toggle=["+Flat(editor.Document.Text)+"] expected=["+Flat(expected)+"]");
        }
        // A bullet converts in place and the removal leaves the text at column 0. The second row
        // types the marker's separator as two spaces: the screen draws the item the same, and the
        // removal must not leave a leading space (user's list/task video).
        string item="표 도구 줄의 들여쓰기 버튼을 누르면 표가 바로 위 목록 항목 안으로 들어갑니다.";
        string[] sources={"- "+item,"-  "+item};
        string[] labels={""," with a two-space marker"};
        for(int i=0;i<sources.Length;i++){
            Reset(window,sources[i]);
            editor.Select(0,sources[i].Length);Pump();
            Call(window,"ToggleListStyle",true);
            string numbered=editor.Document.Text;
            Call(window,"ToggleListStyle",true);
            string removed=editor.Document.Text;
            check("numbered list conversion keeps the column"+labels[i],numbered=="1. "+item&&removed==item,
                "numbered=["+Flat(numbered)+"] removed=["+Flat(removed)+"]");
        }
        for(int i=0;i<sources.Length;i++){
            Reset(window,sources[i]);
            editor.Select(0,sources[i].Length);Pump();
            Click(window,"taskButton");
            string tasked=editor.Document.Text;
            Click(window,"taskButton");
            string removed=editor.Document.Text;
            check("task conversion keeps the column"+labels[i],tasked=="- [ ] "+item&&removed==item,
                "tasked=["+Flat(tasked)+"] removed=["+Flat(removed)+"]");
        }
        Call(window,"SetLiveMode",true);Pump();
    }
    // 2.5.3 hidden code-fence deletion in Basic view: Backspace, Delete, Ctrl+Backspace,
    // Ctrl+Delete, selection delete and Cut (no clipboard) must all obey the single fence-pair
    // rule (both fences removed, content kept; blank lines outside a block remove only the blank
    // line), while Live view and raw-source view stay unchanged.
    static void VerifyFenceDeletes(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        var previewBox=Field<CheckBox>(window,"preview");
        try{
            Call(window,"SetLiveMode",false);Pump();
            Reset(window,"a\nb");Pump();
            string nl=editor.Document.Text.IndexOf('\r')>=0?"\r\n":"\n";
            // Bug A: select all content lines, delete to leave an empty content line, then Delete.
            {
                string doc="```text"+nl+"line1"+nl+"line2"+nl+"```"+nl+"after";
                Reset(window,doc);
                int cStart=doc.IndexOf("line1",StringComparison.Ordinal);
                int cLen=("line1"+nl+"line2").Length;
                editor.Select(cStart,cLen);Pump();
                FenceProbeKey(window,Key.Delete);
                string emptyBlock="```text"+nl+nl+"```"+nl+"after";
                string afterClear=editor.Document.Text;
                int emptyOffset=editor.CaretOffset;
                FenceProbeKey(window,Key.Delete);
                string afterDel=editor.Document.Text;
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                int afterIdx=afterDel.IndexOf("after",StringComparison.Ordinal);
                bool afterPlain=session!=null&&afterIdx>=0&&!session.InCode(afterIdx);
                Call(window,"Undo");Pump();
                string afterUndo=editor.Document.Text;
                check("basic fence Bug A: select content -> Delete -> Delete removes both fences",
                    afterClear==emptyBlock&&afterDel==nl+"after"&&afterPlain&&afterUndo==emptyBlock,
                    "clear=["+Flat(afterClear)+"] at="+emptyOffset+" del=["+Flat(afterDel)+"] plain="+afterPlain+" undo=["+Flat(afterUndo)+"]");
            }
            // Bug A at EOF: empty only content line + Delete removes both fences cleanly.
            {
                string doc="```text"+nl+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                check("basic fence: empty only content line at EOF Delete removes both fences",
                    editor.Document.Text==""&&editor.CaretOffset==0,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset);
            }
            // Empty last content line with code above + Delete removes both fences and keeps caret on empty line.
            {
                string doc="```text"+nl+"code"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                string want="code"+nl+nl+"after";
                int wantCaret=("code"+nl).Length;
                check("basic fence: empty last content line Delete removes both fences",
                    editor.Document.Text==want&&editor.CaretOffset==wantCaret,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset+"/"+wantCaret);
            }
            // Non-empty last content line + Delete removes both fences and keeps content + caret.
            {
                string doc="```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).EndOffset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                string want="code"+nl+"after";
                check("basic fence: non-empty last content line Delete removes both fences",
                    editor.Document.Text==want&&editor.CaretOffset==4,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset);
            }
            // Bug B: start of first content line + Backspace removes both fences and keeps caret at text start.
            {
                string doc="before"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string want="before"+nl+"code"+nl+"after";
                int wantCaret=("before"+nl).Length;
                check("basic fence Bug B: first content line Backspace removes both fences",
                    editor.Document.Text==want&&editor.CaretOffset==wantCaret,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset+"/"+wantCaret);
            }
            // Empty first content line with more content below + Backspace removes both fences.
            {
                string doc="```text"+nl+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string want=nl+"code";
                check("basic fence: empty first content line Backspace removes both fences",
                    editor.Document.Text==want&&editor.CaretOffset==0,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset);
            }
            // Empty only content line + Backspace (with text below and at EOF) removes both fences (never unclosed).
            {
                string doc="before"+nl+"```text"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string want="before"+nl+nl+"after";
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                int afterIdx=editor.Document.Text.IndexOf("after",StringComparison.Ordinal);
                bool afterPlain=session!=null&&afterIdx>=0&&!session.InCode(afterIdx);
                check("basic fence: empty only content line Backspace removes both fences",
                    editor.Document.Text==want&&afterPlain,
                    "text=["+Flat(editor.Document.Text)+"] plain="+afterPlain);
            }
            {
                string doc="```text"+nl+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                check("basic fence: empty only content line at EOF Backspace removes both fences",
                    editor.Document.Text==""&&editor.CaretOffset==0,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset);
            }
            // Empty line ABOVE opening fence + Delete removes only the blank line (never deletes opener alone).
            {
                string doc="before"+nl+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                string want="before"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                check("basic fence: empty line above opener Delete removes only blank line",
                    editor.Document.Text==want,
                    "text=["+Flat(editor.Document.Text)+"] want=["+Flat(want)+"]");
            }
            // Empty line BELOW closing fence + Backspace / Ctrl+Backspace keeps closing fence intact.
            {
                string doc="```text"+nl+"code"+nl+"```"+nl+nl+"after";
                string want="```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(4).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string afterBack=editor.Document.Text;
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(4).Offset,0);Pump();
                EditingCommands.DeletePreviousWord.Execute(null,editor.TextArea);Pump();
                string afterWordBack=editor.Document.Text;
                check("basic fence: empty line below closer Backspace and Ctrl+Backspace keep closer",
                    afterBack==want&&afterWordBack==want,
                    "back=["+Flat(afterBack)+"] wordBack=["+Flat(afterWordBack)+"]");
            }
            // Ctrl+Backspace reaching opener (start of first content line, empty only line, after spaces).
            {
                string doc="```text"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                EditingCommands.DeletePreviousWord.Execute(null,editor.TextArea);Pump();
                check("basic fence: Ctrl+Backspace at first content line removes both fences",
                    editor.Document.Text=="code"&&editor.CaretOffset==0,
                    "text=["+Flat(editor.Document.Text)+"] caret="+editor.CaretOffset);
            }
            {
                string doc="```text"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                EditingCommands.DeletePreviousWord.Execute(null,editor.TextArea);Pump();
                check("basic fence: Ctrl+Backspace on empty only line removes both fences",
                    editor.Document.Text==nl+"after",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+"  code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset+2,0);Pump();
                EditingCommands.DeletePreviousWord.Execute(null,editor.TextArea);Pump();
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                int afterIdx=editor.Document.Text.IndexOf("after",StringComparison.Ordinal);
                bool afterPlain=session!=null&&afterIdx>=0&&!session.InCode(afterIdx);
                bool balanced=editor.Document.Text=="  code"+nl+"after"||editor.Document.Text=="```text"+nl+"code"+nl+"```"+nl+"after";
                check("basic fence: Ctrl+Backspace after leading spaces never corrupts opener",
                    balanced&&afterPlain,
                    "text=["+Flat(editor.Document.Text)+"] plain="+afterPlain);
            }
            // Ctrl+Delete reaching closer (end of last line, empty only line) vs word still on line.
            {
                string doc="```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).EndOffset,0);Pump();
                EditingCommands.DeleteNextWord.Execute(null,editor.TextArea);Pump();
                check("basic fence: Ctrl+Delete at last content line removes both fences",
                    editor.Document.Text=="code"+nl+"after",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                EditingCommands.DeleteNextWord.Execute(null,editor.TextArea);Pump();
                check("basic fence: Ctrl+Delete on empty only line removes both fences",
                    editor.Document.Text==nl+"after",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                EditingCommands.DeleteNextWord.Execute(null,editor.TextArea);Pump();
                check("basic fence: Ctrl+Delete at word start deletes only word and keeps fences",
                    editor.Document.Text=="```text"+nl+nl+"```",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            // Whole-block selection deletes block normally.
            {
                string doc="before"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                int s=doc.IndexOf("```text",StringComparison.Ordinal);
                int e=doc.LastIndexOf("```",StringComparison.Ordinal)+3;
                editor.Select(s,e-s);Pump();
                FenceProbeKey(window,Key.Delete);
                check("basic fence: whole-block selection deletes block normally",
                    editor.Document.Text=="before"+nl+nl+"after",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="before"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);
                editor.Select(2,doc.Length-5);Pump();
                FenceProbeKey(window,Key.Delete);
                check("basic fence: selection from text above to text below deletes block normally",
                    editor.Document.Text=="beter",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            // Partial-fence and boundary-joining selections: Delete, Backspace and no-clipboard Cut.
            {
                string doc="```text"+nl+"code"+nl+"```"+nl+"after";
                int deStart=doc.IndexOf("de",StringComparison.Ordinal);
                int closeStart=doc.LastIndexOf("```",StringComparison.Ordinal);
                // S1: ends at closing fence column 0 with non-empty prefix "co".
                Reset(window,doc);editor.Select(deStart,closeStart-deStart);Pump();FenceProbeKey(window,Key.Delete);
                string s1Del=editor.Document.Text;
                Reset(window,doc);editor.Select(deStart,closeStart-deStart);Pump();FenceProbeKey(window,Key.Back);
                string s1Back=editor.Document.Text;
                Reset(window,doc);editor.Select(deStart,closeStart-deStart);Pump();FenceProbeCut(window);
                string s1Cut=editor.Document.Text;
                string s1Want="```text"+nl+"co"+nl+"```"+nl+"after";
                check("basic fence: selection ending at closer column 0 keeps both fences",
                    s1Del==s1Want&&s1Back==s1Want&&s1Cut==s1Want,
                    "del=["+Flat(s1Del)+"] back=["+Flat(s1Back)+"] cut=["+Flat(s1Cut)+"]");
                // Direct single-fence selection + Cut.
                Reset(window,doc);editor.Select(deStart,closeStart+3-deStart);Pump();FenceProbeCut(window);
                check("basic fence: Cut over closing fence removes both fences",
                    editor.Document.Text=="coafter",
                    "cut=["+Flat(editor.Document.Text)+"]");
            }
            {
                // S2: ends at opening fence column 0 with non-empty prefix "bef".
                string doc="before"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                int openStart=doc.IndexOf("```text",StringComparison.Ordinal);
                string want="bef"+nl+"```text"+nl+"code"+nl+"```"+nl+"after";
                Reset(window,doc);editor.Select(3,openStart-3);Pump();FenceProbeKey(window,Key.Delete);
                string s2Del=editor.Document.Text;
                Reset(window,doc);editor.Select(3,openStart-3);Pump();FenceProbeCut(window);
                string s2Cut=editor.Document.Text;
                check("basic fence: selection ending at opener column 0 keeps the block",
                    s2Del==want&&s2Cut==want,
                    "del=["+Flat(s2Del)+"] cut=["+Flat(s2Cut)+"] want=["+Flat(want)+"]");
            }
            {
                // S3: starts at closing fence end and ends mid-line on "after".
                string doc="```text"+nl+"code"+nl+"```"+nl+"after";
                int closeEnd=doc.LastIndexOf("```",StringComparison.Ordinal)+3;
                int afEnd=doc.IndexOf("ter",StringComparison.Ordinal);
                string want="code"+nl+"ter";
                Reset(window,doc);editor.Select(closeEnd,afEnd-closeEnd);Pump();FenceProbeKey(window,Key.Delete);
                string s3Del=editor.Document.Text;
                Reset(window,doc);editor.Select(closeEnd,afEnd-closeEnd);Pump();FenceProbeCut(window);
                string s3Cut=editor.Document.Text;
                check("basic fence: selection joining tail onto closer removes both fences",
                    s3Del==want&&s3Cut==want,
                    "del=["+Flat(s3Del)+"] cut=["+Flat(s3Cut)+"] want=["+Flat(want)+"]");
            }
            {
                // S4: starts at opening fence end and ends mid-line on "code".
                string doc="```text"+nl+"code"+nl+"```"+nl+"after";
                int openEnd="```text".Length;
                int coEnd=doc.IndexOf("de",StringComparison.Ordinal);
                string want="de"+nl+"after";
                Reset(window,doc);editor.Select(openEnd,coEnd-openEnd);Pump();FenceProbeKey(window,Key.Delete);
                string s4Del=editor.Document.Text;
                Reset(window,doc);editor.Select(openEnd,coEnd-openEnd);Pump();FenceProbeCut(window);
                string s4Cut=editor.Document.Text;
                check("basic fence: selection joining content onto opener removes both fences",
                    s4Del==want&&s4Cut==want,
                    "del=["+Flat(s4Del)+"] cut=["+Flat(s4Cut)+"] want=["+Flat(want)+"]");
            }
            // Selection strictly inside content leaves both fences intact.
            {
                string doc="```text"+nl+"line1"+nl+"line2"+nl+"```";
                Reset(window,doc);
                editor.Select(doc.IndexOf("line1",StringComparison.Ordinal),("line1"+nl+"line2").Length);Pump();
                FenceProbeKey(window,Key.Delete);
                check("basic fence: selection strictly inside content keeps both fences",
                    editor.Document.Text=="```text"+nl+nl+"```",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            // Two consecutive code blocks: Backspace at block 2's first line (non-empty or empty) removes only block 2's fences.
            {
                string doc="```"+nl+"a"+nl+"```"+nl+"```"+nl+"b"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(5).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string want="```"+nl+"a"+nl+"```"+nl+"b";
                string emptyDoc="```"+nl+"a"+nl+"```"+nl+"```"+nl+nl+"```";
                Reset(window,emptyDoc);
                editor.Select(editor.Document.GetLineByNumber(5).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string wantEmpty="```"+nl+"a"+nl+"```"+nl;
                check("basic fence: consecutive blocks Backspace removes only block 2 fences",
                    editor.Document.Text==wantEmpty,
                    "emptyText=["+Flat(editor.Document.Text)+"] wantEmpty=["+Flat(wantEmpty)+"]");
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(5).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                check("basic fence: consecutive blocks non-empty Backspace removes only block 2 fences",
                    editor.Document.Text==want,
                    "text=["+Flat(editor.Document.Text)+"] want=["+Flat(want)+"]");
            }
            // Unclosed fence keeps existing ordinary behavior.
            {
                string doc="```text"+nl+"code";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                check("basic fence: unclosed fence keeps existing Backspace behavior",
                    editor.Document.Text=="```textcode",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            // Literal "```" inside front matter / <pre> / <table> / $$ must not flip fence parity in
            // Backspace/Enter structural input or Basic-view fence deletion below them.
            {
                string doc="---"+nl+"code: ```"+nl+"---"+nl+nl+"```js"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(6).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                string want="---"+nl+"code: ```"+nl+"---"+nl+nl+"code";
                check("basic fence after front matter literal fence removes only real fences",
                    editor.Document.Text==want,
                    "text=["+Flat(editor.Document.Text)+"] want=["+Flat(want)+"]");
            }
            {
                string[] containers={
                    "---"+nl+"x: ```"+nl+"---",
                    "<pre>"+nl+"```"+nl+"</pre>",
                    "<table>"+nl+"<tr><td>"+nl+"```"+nl+"</td></tr>"+nl+"</table>",
                    "$$"+nl+"```"+nl+"$$"
                };
                string[] names={"front matter","pre","table","math"};
                for(int i=0;i<containers.Length;i++){
                    string doc=containers[i]+nl+nl+"- item";
                    Reset(window,doc);
                    DocumentLine listLine=editor.Document.GetLineByNumber(editor.Document.LineCount);
                    bool inside=MarkdownStructuralInput.IsInsideFence(editor.Document,listLine);
                    MarkdownLivePreview.LineBlockInfo info=MarkdownLivePreview.BlockAt(editor.Document,listLine);
                    CommandResult enterResult=MarkdownStructuralInput.Enter(editor.Document,listLine.EndOffset,0);
                    string cont=enterResult==null||enterResult.Edits.Count==0?null:enterResult.Edits[enterResult.Edits.Count-1].Text.TrimStart('\r','\n');
                    check("structural input ignores literal fence inside "+names[i],
                        !inside&&info.StateKnown&&!info.InFence&&cont=="- ",
                        "inside="+inside+" known="+info.StateKnown+" inFence="+info.InFence+" cont=["+cont+"]");
                }
            }
            // <pre> with a lone ``` inside must stay literal <pre> code (never open a fence or leak
            // past </pre>) on BOTH attached BlockCache/ParseLine and detached BlockAt/WalkBlocks.
            {
                string doc="<pre>"+nl+"```"+nl+"</pre>"+nl+"paragraph";
                Reset(window,doc);
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                DocumentLine attachedPreCode=editor.Document.GetLineByNumber(2);
                DocumentLine attachedPara=editor.Document.GetLineByNumber(4);
                var attachedPreInfo=MarkdownLivePreview.BlockAt(editor.Document,attachedPreCode);
                var attachedParaInfo=MarkdownLivePreview.BlockAt(editor.Document,attachedPara);
                var attachedLineInfo=session!=null?session.Info(attachedPreCode):null;
                bool attachedOk=session!=null&&attachedLineInfo!=null
                    &&attachedLineInfo.HtmlInPre&&attachedLineInfo.Code&&!attachedLineInfo.FenceLine
                    &&!session.InCode(attachedPara.Offset)
                    &&attachedPreInfo.InHtmlPre&&!attachedPreInfo.InFence&&!attachedPreInfo.IsFenceLine
                    &&!attachedParaInfo.InHtmlPre&&!attachedParaInfo.InFence&&attachedParaInfo.Kind==MarkdownLivePreview.LineBlockKind.None;
                var detached=new ICSharpCode.AvalonEdit.Document.TextDocument(doc);
                var detachedPreInfo=MarkdownLivePreview.BlockAt(detached,detached.GetLineByNumber(2));
                var detachedParaInfo=MarkdownLivePreview.BlockAt(detached,detached.GetLineByNumber(4));
                bool streamOk=false,streamPreSeen=false;
                MarkdownLivePreview.WalkBlocks(detached,System.Threading.CancellationToken.None,delegate(MarkdownLivePreview.StreamBlockLine sLine){
                    if(sLine.LineNumber==2)streamPreSeen=sLine.Block.InHtmlPre&&!sLine.Block.InFence&&!sLine.Block.IsFenceLine;
                    if(sLine.LineNumber==4)streamOk=streamPreSeen&&!sLine.Block.InHtmlPre&&!sLine.Block.InFence&&sLine.Block.Kind==MarkdownLivePreview.LineBlockKind.None;
                });
                bool detachedOk=detachedPreInfo.InHtmlPre&&!detachedPreInfo.InFence&&!detachedPreInfo.IsFenceLine
                    &&!detachedParaInfo.InHtmlPre&&!detachedParaInfo.InFence&&detachedParaInfo.Kind==MarkdownLivePreview.LineBlockKind.None
                    &&streamOk;
                check("pre with lone fence stays literal and closes on </pre> (attached and detached)",
                    attachedOk&&detachedOk,
                    "attached="+attachedOk+" detached="+detachedOk+" stream="+streamOk);
            }
            // Detached BlockAt hits KeystrokeBlockScanLimit explicitly as Unknown (never silently Unclosed).
            {
                var sb=new StringBuilder();
                sb.Append("```text");
                for(int i=0;i<MarkdownLivePreview.KeystrokeBlockScanLimit+50;i++)sb.Append(nl).Append("line");
                var bigDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(sb.ToString());
                DocumentLine line1=bigDoc.GetLineByNumber(1);
                DocumentLine tail=bigDoc.GetLineByNumber(bigDoc.LineCount);
                MarkdownLivePreview.LineBlockInfo tailInfo=MarkdownLivePreview.BlockAt(bigDoc,tail);
                MarkdownLivePreview.LineBlockInfo pairInfo=MarkdownLivePreview.BlockAt(bigDoc,line1,true,MarkdownLivePreview.KeystrokeBlockScanLimit);
                check("bounded detached BlockAt reports Unknown instead of silently Unclosed",
                    !tailInfo.StateKnown&&tailInfo.Fence==MarkdownLivePreview.FenceStatus.Unknown
                    &&pairInfo.StateKnown&&pairInfo.IsFenceOpener&&pairInfo.Fence==MarkdownLivePreview.FenceStatus.Unknown,
                    "tailKnown="+tailInfo.StateKnown+" tailFence="+tailInfo.Fence+" openerFence="+pairInfo.Fence);
            }
            // R41-01: attached long document (>2000 lines below caret) resolves open/closed fences definitively.
            {
                Call(window,"SetLiveMode",false);Pump();
                var sb=new StringBuilder();
                sb.Append("```");
                for(int i=0;i<MarkdownLivePreview.KeystrokeBlockScanLimit+50;i++)sb.Append(nl).Append("line");
                Reset(window,sb.ToString());
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                DocumentLine line1=editor.Document.GetLineByNumber(1);
                bool unclosedEditable=session!=null&&session.EditableFence(line1);
                editor.Select(line1.EndOffset,0);Pump();
                FenceProbeKey(window,Key.Return);
                bool unclosedClosed=editor.Document.LineCount==MarkdownLivePreview.KeystrokeBlockScanLimit+53
                    &&editor.Document.GetText(editor.Document.GetLineByNumber(3))=="```";
                check("R41-01 attached long doc unclosed fence stays editable and Enter closes it",
                    unclosedEditable&&unclosedClosed,
                    "editable="+unclosedEditable+" closed="+unclosedClosed+" lines="+editor.Document.LineCount);
                sb.Append(nl).Append("```");
                Reset(window,sb.ToString());
                session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                line1=editor.Document.GetLineByNumber(1);
                bool closedNotEditable=session!=null&&!session.EditableFence(line1);
                int beforeCount=editor.Document.LineCount;
                editor.Select(line1.EndOffset,0);Pump();
                FenceProbeKey(window,Key.Return);
                bool closedNoExtraFence=editor.Document.LineCount==beforeCount+1
                    &&editor.Document.GetText(editor.Document.GetLineByNumber(2))=="";
                check("R41-01 attached long doc closed fence stays non-editable and does not auto-close",
                    closedNotEditable&&closedNoExtraFence,
                    "notEditable="+closedNotEditable+" noExtra="+closedNoExtraFence);
            }
            // Live view (HideMarkers = false) edits raw source: Backspace on an empty code-block line
            // deletes only that line break and keeps the closing fence so the rest of the document
            // never turns into code.
            Call(window,"SetLiveMode",true);Pump();
            {
                string doc="hello"+nl+"```python"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                int afterIdx=editor.Document.Text.IndexOf("after",StringComparison.Ordinal);
                bool afterPlain=session!=null&&afterIdx>=0&&!session.InCode(afterIdx);
                check("live fence: empty block Backspace deletes one newline and keeps closing fence",
                    editor.Document.Text=="hello"+nl+"```python"+nl+"```"+nl+"after"&&afterPlain,
                    "text=["+Flat(editor.Document.Text)+"] afterPlain="+afterPlain);
            }
            {
                string doc="hello"+nl+"```python"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                check("live fence: first nonblank code line Backspace edits raw newline without dropping fences",
                    editor.Document.Text=="hello"+nl+"```pythoncode"+nl+"```",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(editor.Document.GetLineByNumber(1).EndOffset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                check("live fence: opener end Delete edits raw newline without dropping fences",
                    editor.Document.Text=="```textcode"+nl+"```",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+"code"+nl+"```";
                int openEnd="```text".Length;
                int coEnd=doc.IndexOf("de",StringComparison.Ordinal);
                Reset(window,doc);
                editor.Select(openEnd,coEnd-openEnd);Pump();
                FenceProbeKey(window,Key.Delete);
                string selDel=editor.Document.Text;
                Reset(window,doc);
                editor.Select(openEnd,coEnd-openEnd);Pump();
                FenceProbeCut(window);
                string selCut=editor.Document.Text;
                check("live fence: selection Delete and Cut across opener edit raw text without dropping closer",
                    selDel=="```textde"+nl+"```"&&selCut=="```textde"+nl+"```",
                    "del=["+Flat(selDel)+"] cut=["+Flat(selCut)+"]");
            }
            {
                string doc=nl+"```text"+nl+"code"+nl+"```";
                Reset(window,doc);
                editor.Select(0,0);Pump();
                FenceProbeKey(window,Key.Delete);
                check("live fence: empty line before opener Delete removes only newline",
                    editor.Document.Text=="```text"+nl+"code"+nl+"```",
                    "text=["+Flat(editor.Document.Text)+"]");
            }
            // Raw-source view (원문 view, preview detached) stays raw on closed fence Backspace & Delete.
            FieldSet(window,"loading",true);previewBox.IsChecked=true;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");Pump();
            {
                string doc="hello"+nl+"```python"+nl+"code"+nl+"```";
                Reset(window,doc);
                bool detached=Field<MarkdownLivePreview.Session>(window,"livePreview")==null;
                editor.Select(editor.Document.GetLineByNumber(3).Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                check("raw view: first nonblank line inside closed code block Backspace keeps both fences",
                    detached&&editor.Document.Text=="hello"+nl+"```pythoncode"+nl+"```",
                    "detached="+detached+" text=["+Flat(editor.Document.Text)+"]");
            }
            {
                string doc="```text"+nl+nl+"```"+nl+"after";
                Reset(window,doc);
                bool detached=Field<MarkdownLivePreview.Session>(window,"livePreview")==null;
                editor.Select(editor.Document.GetLineByNumber(2).Offset,0);Pump();
                FenceProbeKey(window,Key.Delete);
                check("raw view: empty line Delete deletes only newline",
                    detached&&editor.Document.Text=="```text"+nl+"```"+nl+"after",
                    "detached="+detached+" text=["+Flat(editor.Document.Text)+"]");
            }
            // #10: Detached incremental block cache stays O(1) near line 90,000 + single-pass TableRowSnapshot.
            {
                var hugeSb=new StringBuilder();
                for(int i=0;i<89995;i++)hugeSb.Append("row").Append(nl);
                hugeSb.Append("```python").Append(nl).Append("code").Append(nl).Append("```").Append(nl)
                    .Append("| h1 | h2 |").Append(nl).Append("| --- | --- |").Append(nl).Append("| a | b |");
                Reset(window,hugeSb.ToString());
                DocumentLine fenceBody=editor.Document.GetLineByNumber(89997);
                editor.Select(fenceBody.Offset,0);Pump();
                FenceProbeKey(window,Key.Back);
                long scansAfterFirst=MarkdownLivePreview.DiagDetachedBlockScans;
                editor.Document.Insert(editor.Document.GetLineByNumber(89996).EndOffset," ");
                FenceProbeKey(window,Key.Back);
                long scansDelta=MarkdownLivePreview.DiagDetachedBlockScans-scansAfterFirst;
                var snap=MarkdownLivePreview.SnapshotTableRows(editor.Document);
                long snapStart=MarkdownLivePreview.DiagDetachedBlockScans;
                bool bodyRow=snap.IsTableRow(editor.Document.GetLineByNumber(editor.Document.LineCount).Offset);
                bool nonRow=snap.IsTableRow(editor.Document.GetLineByNumber(1).Offset);
                long snapCost=MarkdownLivePreview.DiagDetachedBlockScans-snapStart;
                bool secondQueryFree=snap.IsTableRow(editor.Document.GetLineByNumber(editor.Document.LineCount).Offset)
                    &&MarkdownLivePreview.DiagDetachedBlockScans==(snapStart+snapCost);
                check("raw view: Backspace near line 90,000 is incremental and TableRowSnapshot reuses cache",
                    scansDelta<=6&&bodyRow&&!nonRow&&snapCost<=6&&secondQueryFree,
                    "scansDelta="+scansDelta+" bodyRow="+bodyRow+" nonRow="+nonRow+" snapCost="+snapCost+" secondFree="+secondQueryFree);
            }
        }finally{
            FieldSet(window,"loading",true);previewBox.IsChecked=false;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");
            Call(window,"SetLiveMode",true);Pump();
        }
    }
    static void VerifyBasicLineJoinDeletes(MainWindow window,Action<string,bool,string> check){
        Call(window,"SetLiveMode",false);Pump();
        try{
            const string fence="```js\nlet x = 1;\n```", table="| a | b |\n| --- | --- |", front="---\ntitle: a\n---";
            BasicLineJoinCase(window,check,"Delete before fence removes both fences", "**hello‸**\n"+fence,Key.Delete,false,"**hello**\nlet x = 1;",9);
            BasicLineJoinCase(window,check,"Backspace after fence removes both fences",fence+"\n**‸hello**",Key.Back,false,"let x = 1;\n**hello**",11);
            BasicLineJoinCase(window,check,"Backspace refuses front matter join",front+"\n**‸hello**",Key.Back,false,front+"\n**hello**",-1);
            BasicLineJoinCase(window,check,"Ctrl+Backspace refuses front matter join",front+"\n**‸hello**",Key.Back,true,front+"\n**hello**",-1);
            BasicLineJoinCase(window,check,"Backspace moves to header cell on header-only table",table+"\n**‸hello**",Key.Back,false,table+"\n**hello**",7);
            BasicLineJoinCase(window,check,"Delete moves to first table cell","**hello‸**\n"+table,Key.Delete,false,"**hello**\n"+table,12);
            BasicLineJoinCase(window,check,"Ctrl+Delete moves to first table cell","hello‸\n"+table,Key.Delete,true,"hello\n"+table,8);
            string rows=table+"\n| 1 | 2 |";
            BasicLineJoinCase(window,check,"Ctrl+Backspace moves to last table cell",rows+"\n‸hello",Key.Back,true,rows+"\nhello",rows.Length-2);
            const string math="$$\nx^2\n$$";
            BasicLineJoinCase(window,check,"Backspace refuses math closing join",math+"\n‸결과",Key.Back,false,math+"\n결과",-1);
            BasicLineJoinCase(window,check,"Ctrl+Backspace refuses math closing join",math+"\n**‸결과**",Key.Back,true,math+"\n**결과**",-1);
            BasicLineJoinCase(window,check,"Delete refuses math opening join","앞‸\n"+math,Key.Delete,false,"앞\n"+math,-1);
            BasicLineJoinCase(window,check,"Ctrl+Backspace at document start keeps the formatted word","**‸bold** end",Key.Back,true,"**bold** end",-1);
            BasicLineJoinCase(window,check,"Ctrl+Delete at document end keeps the formatted word","start **bold‸**",Key.Delete,true,"start **bold**",-1);
            BasicLineJoinCase(window,check,"Backspace joins ordinary text over hidden markers","prev\n**‸hello**",Key.Back,false,"prev**hello**",4);
            BasicLineJoinCase(window,check,"Ctrl+Delete joins ordinary text over hidden markers","**hello‸**\r\nnext word",Key.Delete,true,"**hello**next word",9);
            BasicLineJoinCase(window,check,"Ctrl+Backspace joins only the CRLF","prev word\r\n‸hello",Key.Back,true,"prev wordhello",9);
            foreach(string block in new[]{"$$x^2$$","<pre>a &lt; b</pre>","***","[TOC]","> [!NOTE]","[ref]: https://example.com"}){
                foreach(bool word in new[]{false,true}){
                    BasicLineJoinCase(window,check,"Backspace preserves "+block,block+"\n‸after",Key.Back,word,block+"\nafter",-1);
                    BasicLineJoinCase(window,check,"Delete preserves "+block,"before‸\n"+block,Key.Delete,word,"before\n"+block,-1);
                }
            }
        }finally{Call(window,"SetLiveMode",true);Pump();}
    }
    static void VerifySharedKeyPlans(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        var oldWriter=MainWindow.CutClipboardWriterHook;
        bool oldWholeLine=editor.Options.CutCopyWholeLine;
        var cutKey=new KeyBinding(ApplicationCommands.Cut,Key.F24,ModifierKeys.None);
        var wordBackKey=new KeyBinding(EditingCommands.DeletePreviousWord,Key.F23,ModifierKeys.None);
        var wordDeleteKey=new KeyBinding(EditingCommands.DeleteNextWord,Key.F22,ModifierKeys.None);
        editor.TextArea.InputBindings.Add(cutKey);
        editor.TextArea.InputBindings.Add(wordBackKey);editor.TextArea.InputBindings.Add(wordDeleteKey);
        try{
            editor.Options.CutCopyWholeLine=true;
            foreach(bool live in new[]{true,false}){
                Call(window,"SetLiveMode",live);Pump();
                string mode=live?"live ":"basic ";
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                check(mode+"shared key planner attached",session!=null&&session.Options.HideMarkers!=live,"session="+(session!=null));
                if(session==null)continue;
                const string fenced="```\nabc\n```";
                int body=fenced.IndexOf("abc",StringComparison.Ordinal);
                int writes=0;
                MainWindow.CutClipboardWriterHook=delegate{writes++;return false;};
                Reset(window,fenced);editor.Select(body+1,0);Pump();
                Call(window,"CutFromMenu");Pump();
                check(mode+"whole-line Cut is atomic if copying fails",writes==1&&editor.Document.Text==fenced,Flat(editor.Document.Text));
                MainWindow.CutClipboardWriterHook=delegate{writes++;return true;};
                RaiseProbeKey(editor,Key.F24);
                string keyCut=editor.Document.Text;
                Reset(window,fenced);editor.Select(body+1,0);Pump();
                Call(window,"CutFromMenu");Pump();
                string expectedCut=live?"```\n```":"```\n\n```";
                check(mode+"keyboard Cut and menu Cut remove the same line content",
                    writes==3&&keyCut==expectedCut&&editor.Document.Text==expectedCut,
                    "key="+Flat(keyCut)+" menu="+Flat(editor.Document.Text)+" writes="+writes);

                foreach(string block in new[]{"$$x^2$$","<pre>a &lt; b</pre>","***","[TOC]","> [!NOTE]","[ref]: https://example.com"}){
                    if(live&&block.StartsWith("[ref]",StringComparison.Ordinal))continue;
                    if(!live)foreach(bool back in new[]{false,true})foreach(bool word in new[]{false,true}){
                        string joinText=back?block+"\nafter":"before\n"+block;
                        int edge=back?block.Length+1:"before".Length;
                        Reset(window,joinText);editor.Select(edge,0);Pump();
                        if(word)RaiseProbeKey(editor,back?Key.F23:Key.F22);else FenceProbeKey(window,back?Key.Back:Key.Delete);
                        string keyText=editor.Document.Text;
                        Reset(window,joinText);editor.Select(edge,0);Pump();
                        (word?(back?EditingCommands.DeletePreviousWord:EditingCommands.DeleteNextWord)
                            :(back?EditingCommands.Backspace:EditingCommands.Delete)).Execute(null,editor.TextArea);Pump();
                        check(mode+"block join "+block+" back="+back+" word="+word,
                            keyText==joinText&&editor.Document.Text==joinText,
                            "key="+Flat(keyText)+" command="+Flat(editor.Document.Text));
                    }
                    string protectedText="before\n"+block+"\nafter";int blockStart="before\n".Length;
                    Reset(window,protectedText);
                    int safeEnd=session.ProtectedSelectionEnd(2,blockStart);
                    int cutWrites=0;MainWindow.CutClipboardWriterHook=delegate{cutWrites++;return true;};
                    var cutOutcome=session.TryGuardedReplace(blockStart,0,null,MarkdownLivePreview.EditOrigin.Cut);Pump();
                    check(mode+"protected block selection and whole-line Cut "+block,
                        safeEnd=="before".Length&&cutOutcome==MarkdownLivePreview.GuardOutcome.Refused&&cutWrites==0&&editor.Document.Text==protectedText,
                        "safeEnd="+safeEnd+" cut="+cutOutcome+" writes="+cutWrites+" text="+Flat(editor.Document.Text));
                }
                MainWindow.CutClipboardWriterHook=delegate{return true;};
                const string ordered="1. a\n2. b\n3. c";
                foreach(bool back in new[]{false,true}){
                    Reset(window,ordered);editor.Select(back?5:4,0);Pump();
                    FenceProbeKey(window,back?Key.Back:Key.Delete);
                    string keyDelete=editor.Document.Text;
                    Reset(window,ordered);editor.Select(back?5:4,0);Pump();
                    (back?EditingCommands.Backspace:EditingCommands.Delete).Execute(null,editor.TextArea);Pump();
                    string expectedJoin=!live&&back?"1. a\nb\n3. c":"1. a2. b\n2. c";
                    check(mode+(back?"Backspace":"Delete")+" key and command use the same ordered edit",
                        keyDelete==expectedJoin&&editor.Document.Text==expectedJoin,
                        "key="+Flat(keyDelete)+" command="+Flat(editor.Document.Text));
                }

                foreach(bool back in new[]{false,true}){
                    bool blankBoundary=!live&&back;
                    string wordSeed=blankBoundary?"1. a\n\n3. c":ordered;
                    string expectedWord=blankBoundary?"1. a\n2. c":"1. a2. b\n2. c";
                    int edge=back?5:4;
                    Reset(window,wordSeed);editor.Select(edge,0);Pump();
                    int keyStart=editor.CaretOffset;
                    RaiseProbeKey(editor,back?Key.F23:Key.F22);
                    string keyWord=editor.Document.Text;int keyCaret=editor.CaretOffset;
                    Reset(window,wordSeed);editor.Select(edge,0);Pump();
                    int commandStart=editor.CaretOffset;
                    (back?EditingCommands.DeletePreviousWord:EditingCommands.DeleteNextWord).Execute(null,editor.TextArea);Pump();
                    check(mode+(back?"Ctrl+Backspace":"Ctrl+Delete")+" key and command renumber after a line join",
                        keyStart==edge&&commandStart==edge&&keyWord==expectedWord&&editor.Document.Text==keyWord&&keyCaret==4&&editor.CaretOffset==4,
                        "starts="+keyStart+"/"+commandStart+" expected="+edge+" key="+Flat(keyWord)+"/"+keyCaret+
                        " command="+Flat(editor.Document.Text)+"/"+editor.CaretOffset);
                }
                const string tableEdge="| a | b |\n| --- | --- |\n| 1 | 2 |\nhello";
                int tableEnd=tableEdge.LastIndexOf('\n'),tableTarget=tableEnd-2;
                Reset(window,tableEdge);editor.Select(tableEnd+1,0);Pump();RaiseProbeKey(editor,Key.F23);
                int keyEdge=editor.CaretOffset;string keyEdgeText=editor.Document.Text;
                Reset(window,tableEdge);editor.Select(tableEnd+1,0);Pump();EditingCommands.DeletePreviousWord.Execute(null,editor.TextArea);Pump();
                check(mode+"Ctrl+Backspace key and command step into the last table cell",
                    keyEdgeText==tableEdge&&editor.Document.Text==tableEdge&&keyEdge==tableTarget&&editor.CaretOffset==tableTarget,
                    "key="+keyEdge+" command="+editor.CaretOffset+" target="+tableTarget+" text="+Flat(editor.Document.Text));

                const string tableGap="  | \\|**** |  |\n  | :---: | :-: |\n  |  |  |\n  | 나 | 2\\|**0 |\n  | 가 \\| 나 \\| 다 |  |\n\n\n| x | y | z |끝 문단입니다.가나다";
                const string expectedGap="  | \\|**** |  |\n  | :---: | :-: |\n  |  |  |\n  | 나 | 2\\|**0 |\n  | 가 \\| 나 \\| 다 |  |\n\n| x | y | z |끝 문단입니다.가나다";
                int gapAt=tableGap.IndexOf("\n\n\n",StringComparison.Ordinal)+1;
                Reset(window,tableGap);editor.Select(gapAt,0);Pump();
                for(int press=0;press<4;press++)FenceProbeKey(window,Key.Delete);
                string keyGap=editor.Document.Text;
                int keyGapCaret=editor.CaretOffset;
                Reset(window,tableGap);editor.Select(gapAt,0);Pump();
                for(int press=0;press<4;press++){EditingCommands.Delete.Execute(null,editor.TextArea);Pump();}
                check(mode+"Delete key and command do not pull a piped line into an adjacent table",
                    keyGap==expectedGap&&editor.Document.Text==expectedGap&&keyGapCaret==gapAt&&editor.CaretOffset==gapAt,
                    "key="+Flat(keyGap)+" caret="+keyGapCaret+" command="+Flat(editor.Document.Text)+" caret="+editor.CaretOffset);
                Reset(window,expectedGap);editor.Select(gapAt,0);Pump();
                EditingCommands.DeleteNextWord.Execute(null,editor.TextArea);Pump();
                check(mode+"Ctrl+Delete does not pull a piped line into an adjacent table",
                    editor.Document.Text==expectedGap&&editor.CaretOffset==gapAt,
                    "text="+Flat(editor.Document.Text)+" caret="+editor.CaretOffset);

                const string markerBelow="| a | b |\n| --- | --- |\n| 1 | 2 |\n- | x | y |";
                int markerAt=markerBelow.LastIndexOf('\n')+1;
                Reset(window,markerBelow);editor.Select(markerAt,2);Pump();
                EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();
                check(mode+"deleting a list marker under a table does not turn the line into a table row",
                    editor.Document.Text==markerBelow,"text="+Flat(editor.Document.Text));
                const string escapedBelow="| a | b |\n| --- | --- |\n| 1 | 2 |\n\\\\\\|x";
                int escapedAt=escapedBelow.LastIndexOf('\n')+1;
                Reset(window,escapedBelow);editor.Select(escapedAt,0);Pump();
                FenceProbeKey(window,Key.Delete);
                string keyEscaped=editor.Document.Text;
                int keyEscapedCaret=editor.CaretOffset;
                Reset(window,escapedBelow);editor.Select(escapedAt,0);Pump();
                EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
                string expectedEscaped=live?escapedBelow:"| a | b |\n| --- | --- |\n| 1 | 2 |\n\\|x";
                check(mode+"Delete key and command do not unescape a pipe directly below a table",
                    keyEscaped==expectedEscaped&&editor.Document.Text==expectedEscaped&&keyEscapedCaret==escapedAt&&editor.CaretOffset==escapedAt,
                    "key="+Flat(keyEscaped)+" caret="+keyEscapedCaret+" command="+Flat(editor.Document.Text)+" caret="+editor.CaretOffset);

                const string table="| H1 | H2 |\n| --- | --- |\n| first | last | hidden |\n| next | end |";
                int last=table.IndexOf("last",StringComparison.Ordinal), target=table.IndexOf(live?"hidden":"next",StringComparison.Ordinal);
                Reset(window,table);editor.Select(last+1,0);Pump();
                RaiseProbeKey(editor,Key.Tab);
                int keyTab=editor.SelectionStart, keyLength=editor.SelectionLength;
                Reset(window,table);editor.Select(last+1,0);Pump();
                EditingCommands.TabForward.Execute(null,editor.TextArea);Pump();
                check(mode+"Tab honors the navigable column count once",
                    keyTab==target&&keyLength==(live?6:4)&&editor.SelectionStart==keyTab&&editor.SelectionLength==keyLength&&editor.Document.Text==table,
                    "key="+keyTab+"/"+keyLength+" command="+editor.SelectionStart+"/"+editor.SelectionLength);

                Reset(window,fenced);int close=fenced.LastIndexOf("```",StringComparison.Ordinal);
                editor.Select(body+1,close-body-1);Pump();
                var range=session.PlanProtectedRange(body+1,close,false,true);
                var paste=session.PrepareGuardedPaste(body+1,close-body-1);
                check(mode+"selection ending at the closing fence preserves its preceding newline",
                    range.End==close-1&&range.Refusal==MarkdownLivePreview.Session.SelectionRefusal.None&&
                    paste==MarkdownLivePreview.GuardOutcome.PassThrough&&editor.SelectionStart+editor.SelectionLength==range.End&&editor.Document.Text==fenced,
                    "end="+range.End+" selection end="+(editor.SelectionStart+editor.SelectionLength)+" refusal="+range.Refusal);
                Reset(window,fenced);editor.Select(body+1,close-body-1);Pump();
                RaiseProbeKey(editor,Key.Enter);
                check(mode+"Enter replaces only the protected selection range",editor.Document.Text=="```\na\n\n```",Flat(editor.Document.Text));
            }
        }finally{
            editor.TextArea.InputBindings.Remove(cutKey);
            editor.TextArea.InputBindings.Remove(wordBackKey);editor.TextArea.InputBindings.Remove(wordDeleteKey);
            editor.Options.CutCopyWholeLine=oldWholeLine;
            MainWindow.CutClipboardWriterHook=oldWriter;
            Call(window,"SetLiveMode",true);Pump();
        }
    }
    static void VerifyStructureGateMatrix(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        var oldWriter=MainWindow.CutClipboardWriterHook;
        bool oldWholeLine=editor.Options.CutCopyWholeLine;
        var bindings=new[]{new KeyBinding(EditingCommands.DeletePreviousWord,Key.F23,ModifierKeys.None),
            new KeyBinding(EditingCommands.DeleteNextWord,Key.F22,ModifierKeys.None),new KeyBinding(ApplicationCommands.Cut,Key.F24,ModifierKeys.None)};
        foreach(var binding in bindings)editor.TextArea.InputBindings.Add(binding);
        var keys=new[]{Key.Back,Key.Delete,Key.F23,Key.F22,Key.F24};
        var commands=new[]{EditingCommands.Backspace,EditingCommands.Delete,EditingCommands.DeletePreviousWord,EditingCommands.DeleteNextWord,ApplicationCommands.Cut};
        string[][] fixtures={
            new[]{"table header","| h | j |\n| --- | --- |\n| a | b |","0"},
            new[]{"table delimiter","| h | j |\n| --- | --- |\n| a | b |","1"},
            new[]{"table row","| h | j |\n| --- | --- |\n| a | b |","2"},
            new[]{"fence opener","```lang\ncode\n```","0"},new[]{"fence body","```lang\ncode\n```","1"},new[]{"fence closer","```lang\ncode\n```","2"},
            new[]{"math","$$\nx^2\n$$","2"},new[]{"front matter","---\nkey: value\n---","2"},
            new[]{"HTML block","<pre>\ncode\n</pre>","2"},new[]{"HTML table","<table>\n<tr><td>v</td></tr>\n</table>","2"},
            new[]{"setext","Title\n===","1"},new[]{"rule","***","0"},new[]{"TOC","[TOC]","0"},
            new[]{"alert head","> [!NOTE]\n> body","0"},new[]{"reference definition","[ref]: target","0"},new[]{"one-line pre","<pre>code</pre>","0"}
        };
        try{
            editor.Options.CutCopyWholeLine=true;
            MainWindow.CutClipboardWriterHook=delegate{return true;};
            foreach(bool live in new[]{true,false}){
                Call(window,"SetLiveMode",live);Pump();
                var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                foreach(string block in new[]{"$$\na\nb\n$$","<table>\n<tr><td>a</td></tr>\n<tr><td>b</td></tr>\n</table>"}){
                    string lookahead=block+"\n\nafter";
                    Reset(window,lookahead);
                    int closer=block.LastIndexOf('\n')+1;
                    check("structure gate matrix lookahead "+(live?"live ":"basic ")+block[0],
                        session!=null&&session.StructureGate(closer,1,string.Empty)&&editor.Document.Text==lookahead,
                        Flat(lookahead));
                }
                const string emptyCells="| a | b | c |\n| --- | --- | --- |\n| <br>word<br><br> | <br> |   |\n|  |  |   |\n\nend";
                const string acrossEmpty="  |\n|  |  |  ";
                int emptyAt=emptyCells.IndexOf(acrossEmpty,StringComparison.Ordinal);
                Reset(window,emptyCells);
                check("structure gate rejects merging surviving table rows "+live,
                    session.StructureGate(emptyAt,acrossEmpty.Length,string.Empty),Flat(emptyCells));
                foreach(bool key in new[]{true,false}){
                    Reset(window,emptyCells);editor.Select(emptyAt,acrossEmpty.Length);Pump();
                    if(key)RaiseProbeKey(editor,Key.Back);else EditingCommands.Backspace.Execute(null,editor.TextArea);
                    Pump();
                    check("Backspace consumes a selection across empty table cells "+live+" key="+key,
                        editor.Document.Text==emptyCells&&editor.SelectionLength==0,Flat(editor.Document.Text)+" selection="+editor.SelectionLength);
                }
                const string listBelow="| a | b |\n- | -\n| x | y |\n| m | n |\n- ##### span style\\=\"font-size:";
                const string pipes="| x | y | z |";
                int listAt=listBelow.IndexOf("span",StringComparison.Ordinal);
                Reset(window,listBelow);editor.Select(listAt,0);Pump();
                Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,pipes),false);Pump();
                check("a piped list item pasted directly below a table stays outside it "+live,
                    editor.Document.Text==listBelow.Insert(listAt,pipes)&&session.Info(editor.Document.GetLineByNumber(2)).Delimiter&&
                    session.Info(editor.Document.GetLineByNumber(4)).Table&&!session.Info(editor.Document.GetLineByNumber(5)).Table,
                    Flat(editor.Document.Text));
                const string fencePayload="```csharp\nint x = 1;\n```";
                const string prose="leftright\n\nafter";
                foreach(int pasteAt in new[]{0,4}){
                    Reset(window,prose);editor.Select(pasteAt,0);Pump();
                    Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,fencePayload),false);Pump();
                    string got=editor.Document.Text.Replace("\r\n","\n");
                    string expected=prose.Insert(pasteAt,(pasteAt==0?"":"\n")+fencePayload+"\n");
                    Call(window,"Undo");Pump();
                    check("paste isolates a fenced block and undoes in one step "+live+" at="+pasteAt,
                        got==expected&&editor.Document.Text==prose,Flat(got));
                }
                foreach(string blockPayload in new[]{"title\n===","$$\nx^2\n$$","<pre>code</pre>","## heading","- item"}){
                    Reset(window,prose);editor.Select(4,0);Pump();
                    Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,blockPayload),false);Pump();
                    string placed=editor.Document.Text.Replace("\r\n","\n");
                    check("shared placement preserves the pasted block and its neighbors "+live+" "+Flat(blockPayload),
                        placed.StartsWith("left\n",StringComparison.Ordinal)&&placed.EndsWith("\nright\n\nafter",StringComparison.Ordinal)&&
                        placed.IndexOf("\n"+blockPayload+"\n",StringComparison.Ordinal)>=0,Flat(placed));
                }
                const string tableAbove="| A | B |\n| --- | --- |\n| 1 | 2 |\n| 3 | 4 |\n| 5 | 6 |";
                const string listTableSeed=tableAbove+"\n- | x | y | z |끝 문단입니다.가나다";
                const string pastedTable="| 가 | 나 |\n| --- | --- |\n| 다 | 라 |\n";
                Reset(window,listTableSeed);Call(window,"ClearStatusNotice");
                editor.Select(tableAbove.Length+1,2);Pump();
                Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,pastedTable),false);Pump();
                string listTableAfter=editor.Document.Text;
                string notice=Field<string>(window,"statusNotice");
                bool refused=listTableAfter==listTableSeed&&notice==(string)Call(window,"T","이 항목은 구조에 걸려 바꿀 수 없습니다");
                int originalFirst,originalLast,pastedFirst,pastedLast;
                int pastedAt=listTableAfter.IndexOf("| 가 | 나 |",StringComparison.Ordinal);
                bool separate=pastedAt>=0&&MarkdownTableCommands.FindTable(editor.Document,0,out originalFirst,out originalLast)&&
                    originalFirst==1&&originalLast==5&&MarkdownTableCommands.FindTable(editor.Document,pastedAt,out pastedFirst,out pastedLast)&&
                    pastedFirst>originalLast&&pastedLast>=pastedFirst+2;
                if(!refused){Call(window,"Undo");Pump();}
                check("pasted table replacing list marker stays separate and undoes "+live,
                    (refused||separate)&&editor.Document.Text==listTableSeed,
                    "refused="+refused+" separate="+separate+" after="+Flat(listTableAfter)+" undo="+Flat(editor.Document.Text));
                Call(window,"ClearStatusNotice");
                const string literalMarks="** a호 **#";
                Reset(window,literalMarks);editor.Select(3,2);Pump();
                EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
                check("deleting between literal asterisks does not rebalance emphasis "+live,
                    MarkdownLivePreview.InlineTokens(literalMarks).Count==0&&editor.Document.Text=="**  **#",Flat(editor.Document.Text));
                foreach(string[] edit in new[]{
                    new[]{"unclosed fence opener","```\nHello world","3","``\nHello world"},
                    new[]{"unclosed math opener","$$\nHello world","2","$\nHello world"},
                    new[]{"setext underline","Title\n=","7",live?"Title\n":"Title"},
                    new[]{"closing fence at document end","```js\nlet a = 1;\n```","16","```js\nlet a = 1;\n```"}}){
                    if(!live&&edit[0].StartsWith("closing",StringComparison.Ordinal))continue;
                    foreach(bool key in new[]{true,false}){
                        bool forward=edit[0].StartsWith("closing",StringComparison.Ordinal);
                        Reset(window,edit[1]);editor.Select(int.Parse(edit[2]),0);Pump();
                        if(key)RaiseProbeKey(editor,forward?Key.Delete:Key.Back);
                        else (forward?EditingCommands.Delete:EditingCommands.Backspace).Execute(null,editor.TextArea);
                        Pump();
                        check("structure gate "+edit[0]+" "+live+" key="+key,editor.Document.Text.Replace("\r\n","\n")==edit[3],Flat(editor.Document.Text));
                    }
                }
                const string twoTables="| A | B |\n| --- | --- |\n| 1 | 2 |\n\n| C | D |\n| --- | --- |\n| 3 | 4 |";
                int between=twoTables.IndexOf("\n\n",StringComparison.Ordinal)+1;
                Reset(window,twoTables);editor.Select(between,0);Pump();
                editor.TextArea.PerformTextInput("x");Pump();
                check("typing between two tables keeps a blank line on both sides "+live,
                    editor.Document.Text.Replace("\r\n","\n")==twoTables.Insert(between,"\nx\n"),Flat(editor.Document.Text));
                VerifyR30WriteOwners(window,editor,live,bindings,check);
                VerifyR31GateOwners(window,editor,session,live,bindings,check);
                const string transfer="abc\n\nbody";
                Reset(window,transfer);editor.Select(1,1);Pump();
                Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,"x"),false);Pump();
                bool pasted=editor.Document.Text=="axc\n\nbody"&&MatrixOuterRowsStable(new TextDocument(transfer),editor.Document);
                Call(window,"Undo");Pump();
                check("structure gate matrix paste "+live,pasted&&editor.Document.Text==transfer,Flat(editor.Document.Text));
                Reset(window,transfer);editor.Select(0,1);Pump();
                Call(window,"MoveSelectionThroughOwners",0,1,transfer.Length);Pump();
                bool moved=editor.Document.Text=="bc\n\nbodya"&&MatrixOuterRowsStable(new TextDocument(transfer),editor.Document);
                Call(window,"Undo");Pump();
                check("structure gate matrix drag "+live,moved&&editor.Document.Text==transfer,Flat(editor.Document.Text));
                if(!live){
                    VerifyFenceLanding(window,check,editor);
                    const string formula="before\n\n$$\nx^2\n$$\n\nafter";
                    foreach(bool back in new[]{false,true}){
                        var word=back?EditingCommands.DeletePreviousWord:EditingCommands.DeleteNextWord;
                        Reset(window,formula);var body=editor.Document.GetLineByNumber(4);
                        editor.Select(back?body.EndOffset:body.Offset,0);Pump();word.Execute(null,editor.TextArea);Pump();
                        string emptied=editor.Document.Text;
                        bool bodyKept=emptied==formula.Replace("x^2",back?"x^":"^2")&&MarkdownLivePreview.BlockAt(editor.Document,editor.Document.GetLineByNumber(4)).InMath;
                        Reset(window,formula);var closer=editor.Document.GetLineByNumber(5);
                        editor.Select(back?closer.EndOffset:closer.Offset,0);Pump();word.Execute(null,editor.TextArea);Pump();
                        check("structure gate matrix math body editable and closer protected "+word.Name,
                            bodyKept&&editor.Document.Text==formula,"body="+Flat(emptied)+" closer="+Flat(editor.Document.Text));
                    }
                } else {
                    Reset(window,"[id]: first\n[id]: second\n\n[id]");
                    session.Info(editor.Document.GetLineByNumber(1));Pump();
                    check("live only the registered reference definition gets definition formatting",
                        session.Info(editor.Document.GetLineByNumber(1)).RefDefinition&&!session.Info(editor.Document.GetLineByNumber(2)).RefDefinition,
                        Flat(editor.Document.Text));
                }
                foreach(var fixture in fixtures){
                    bool front=fixture[0]=="front matter";
                    string seed=(front?"":"before\n\n")+fixture[1]+"\n\nafter";
                    int focus=int.Parse(fixture[2])+(front?1:3);
                    var baseline=new TextDocument(seed);
                    for(int line=focus-1;line<=focus+1;line++)foreach(bool end in new[]{false,true}){
                        var row=baseline.GetLineByNumber(line);
                        int at=end?row.EndOffset:row.Offset;
                        string tag="structure gate matrix "+(live?"live ":"basic ")+fixture[0]+" "+line+(end?" end ":" start ");
                        for(int op=0;op<keys.Length;op++){
                            Reset(window,seed);editor.Select(at,0);Pump();RaiseProbeKey(editor,keys[op]);
                            string keyText=editor.Document.Text;int keyCaret=editor.CaretOffset;
                            Reset(window,seed);editor.Select(at,0);Pump();commands[op].Execute(null,editor.TextArea);Pump();
                            string commandText=editor.Document.Text;
                            bool parity=keyText==commandText&&keyCaret==editor.CaretOffset;
                            bool stable=MatrixOuterRowsStable(baseline,editor.Document);
                            if(commandText!=seed){Call(window,"Undo");Pump();}
                            check(tag+commands[op].Name,parity&&stable&&editor.Document.Text==seed,
                                "parity="+parity+" stable="+stable+" key="+Flat(keyText)+" command="+Flat(commandText));
                        }
                        foreach(string text in new[]{"x","|"}){
                            Reset(window,seed);editor.Select(at,0);Pump();Type(window,text);
                            string typed=editor.Document.Text;
                            if(typed!=seed){Call(window,"Undo");Pump();}
                            check(tag+"type "+text,editor.Document.Text==seed,Flat(typed));
                        }
                    }
                }
            }
            var previewButton=Field<System.Windows.Controls.Primitives.ToggleButton>(window,"preview");
            bool prevRaw=previewButton.IsChecked==true;
            try{
                previewButton.IsChecked=true;Call(window,"SwitchSurface");Pump();
                Reset(window,"xxa\nxxb");R30Box(editor,1,1,2,3);
                editor.ClearSelectionForImeComposition();Pump();
                bool rawKeptOnStart=editor.Document.Text=="xxa\nxxb";
                editor.CancelCompositionSession();Pump();
                bool rawKeptOnCancel=editor.Document.Text=="xxa\nxxb";
                R30Box(editor,1,1,2,3);
                editor.ClearSelectionForImeComposition();Pump();
                editor.TextArea.PerformTextInput("한");Pump();
                bool rawCommitted=editor.Document.Text=="한a\n한b";
                Call(window,"Undo");Pump();
                check("R34 raw source rectangle IME cancel preserves text and commit undoes in one step",
                    rawKeptOnStart&&rawKeptOnCancel&&rawCommitted&&editor.Document.Text=="xxa\nxxb",
                    "start="+rawKeptOnStart+" cancel="+rawKeptOnCancel+" commit="+rawCommitted+" afterUndo="+Flat(editor.Document.Text));
            }finally{
                previewButton.IsChecked=prevRaw;Call(window,"SwitchSurface");Pump();
            }
        }finally{
            foreach(var binding in bindings)editor.TextArea.InputBindings.Remove(binding);
            editor.Options.CutCopyWholeLine=oldWholeLine;
            MainWindow.CutClipboardWriterHook=oldWriter;
            Call(window,"SetLiveMode",true);Pump();
        }
    }
    static void VerifyR31GateOwners(MainWindow window,SourceEditor editor,MarkdownLivePreview.Session session,bool live,KeyBinding[] bindings,Action<string,bool,string> check){
        string mode=live?"R31 live ":"R31 basic ";
        const string table="| A | B |\n| --- | --- |\n| 1 | 2 |";
        const string ime=table+"\n- a | b\n- c | d";
        Reset(window,ime);R30Box(editor,4,1,5,3);
        var imeBox=editor.TextArea.Selection;
        bool imeSelected=imeBox.Length==4;
        editor.ClearSelectionForImeComposition();Pump();
        check(mode+"rectangle IME pre-clear refuses table absorption",imeSelected&&
            Object.ReferenceEquals(imeBox,editor.TextArea.Selection)&&editor.Document.Text==ime,Flat(editor.Document.Text));
        Reset(window,"xxa\nxxb");editor.Select(0,2);
        editor.ClearSelectionForImeComposition();Pump();
        check(mode+"ordinary stream IME pre-clear still deletes selection",editor.Document.Text=="a\nxxb",Flat(editor.Document.Text));

        const string move="hello\nworld\n\n"+ime;
        Reset(window,move);R30Box(editor,7,1,8,3);
        var box=editor.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        bool moved=box!=null&&(bool)Call(window,"MoveRectangleTo",box,0);
        Pump();check(mode+"disjoint rectangle move refuses table absorption",box!=null&&box.Length==4&&!moved&&
            editor.Document.Text==move,Flat(editor.Document.Text));
        check(mode+"piped list item ends table extent",session.LastTableRow(editor.Document.GetLineByNumber(6)),Flat(editor.Document.Text));

        bool spaces=editor.Options.ConvertTabsToSpaces;
        int indentation=editor.Options.IndentationSize;
        var modifiers=MainWindow.ShortcutModifiersProbe;
        try{
            editor.Options.ConvertTabsToSpaces=false;
            editor.Options.IndentationSize=4;
            foreach(bool key in new[]{true,false}){
                const string indentedFence="plain\n\t```\nuntouched";
                Reset(window,indentedFence);editor.Select("plain\n\t".Length,0);Pump();
                MainWindow.ShortcutModifiersProbe=ModifierKeys.Shift;
                if(key)RaiseProbeKey(editor,Key.Tab);else EditingCommands.TabBackward.Execute(null,editor.TextArea);
                Pump();check(mode+"caret Shift+Tab cannot open a fence key="+key,editor.Document.Text==indentedFence,Flat(editor.Document.Text));
                MainWindow.ShortcutModifiersProbe=ModifierKeys.None;
                foreach(string block in new[]{"```js\ncode\n```","---\ntitle: a\n---","$$\nx^2\n$$","<pre>\ncode\n</pre>"}){
                    editor.Options.ConvertTabsToSpaces=block[0]=='<';
                    foreach(int row in new[]{1,3}){
                        Reset(window,block);editor.Select(editor.Document.GetLineByNumber(row).Offset,0);Pump();
                        if(key)RaiseProbeKey(editor,Key.Tab);else EditingCommands.TabForward.Execute(null,editor.TextArea);
                        Pump();string[] was=block.Split('\n'),now=editor.Document.Text.Split('\n');
                        check(mode+"caret Tab protects "+block[0]+" row="+row+" key="+key,(session.Options.HideMarkers?now.Length==was.Length&&now[0]==was[0]&&now[2]==was[2]&&now[1].Trim()==was[1]:editor.Document.Text==block),Flat(editor.Document.Text));
                    }
                }
                editor.Options.ConvertTabsToSpaces=false;
                foreach(string ordinary in new[]{"prose","```\ncode\n```"}){
                    int at=ordinary[0]=='`'?6:2;
                    Reset(window,ordinary);editor.Select(at,0);Pump();
                    if(key)RaiseProbeKey(editor,Key.Tab);else EditingCommands.TabForward.Execute(null,editor.TextArea);
                    Pump();check(mode+"ordinary caret Tab key="+key+" "+ordinary[0],editor.Document.Text==ordinary.Insert(at,"\t"),Flat(editor.Document.Text));
                }
            }
        }finally{
            editor.Options.ConvertTabsToSpaces=spaces;
            editor.Options.IndentationSize=indentation;
            MainWindow.ShortcutModifiersProbe=modifiers;
        }
        const string header="- foo | bar\n| --- | --- |\n| 1 | 2 |";
        foreach(bool key in new[]{true,false}){
            var deleteKeys=new[]{Key.Back,Key.Delete,bindings[0].Key};
            var deletes=new[]{EditingCommands.Backspace,EditingCommands.Delete,EditingCommands.DeletePreviousWord};
            for(int i=0;i<deletes.Length;i++){
                Reset(window,header);editor.Select(i==1?4:5,0);Pump();
                if(key)RaiseProbeKey(editor,deleteKeys[i]);else deletes[i].Execute(null,editor.TextArea);
                Pump();string expected=header.Remove(i==2?2:4,i==2?3:1);
                var head=session.Info(editor.Document.GetLineByNumber(1));
                check(mode+"list-prefixed table header "+deletes[i].Name+" key="+key,head.Header&&editor.Document.Text==expected,Flat(editor.Document.Text));
            }
            foreach(string soft in new[]{"===","<pre>","<div>"}){
                string prefix=soft=="==="?"Title\n":"";
                string seed=prefix+soft+"\nafter";
                Reset(window,seed);editor.Select(prefix.Length+soft.Length+1,0);Pump();
                if(key)RaiseProbeKey(editor,Key.Back);else EditingCommands.Backspace.Execute(null,editor.TextArea);
                Pump();check(mode+"line join at "+soft+" key="+key,editor.Document.Text==prefix+soft+"after",Flat(editor.Document.Text));
            }
            foreach(string opener in new[]{"```","<pre>","<div>"}){
                Reset(window,opener+"\nafter");editor.Select(0,0);Pump();
                if(key)RaiseProbeKey(editor,bindings[2].Key);else ApplicationCommands.Cut.Execute(null,editor.TextArea);
                Pump();check(mode+"whole-line Cut at unclosed "+opener+" key="+key,editor.Document.Text=="after",Flat(editor.Document.Text));
            }
        }
        foreach(string row in new[]{"===","```","<pre>","<div>"}){
            const string above="Title\n";
            Reset(window,above+row+"\nafter");
            int end=session.ProtectedSelectionEnd(1,above.Length);
            check(mode+"selection and zero-width edits at "+row,end==above.Length&&session.CanInsertZeroWidthAt(above.Length)==(!session.Options.HideMarkers||row!="==="),"end="+end);
        }
        VerifyR32GateFixes(window,editor,session,live,check);
    }
    static void VerifyR32GateFixes(MainWindow window,SourceEditor editor,MarkdownLivePreview.Session session,bool live,Action<string,bool,string> check){
        string mode=live?"R32 live ":"R32 basic ";
        const string pre="<pre>\nalpha\nbeta\ngamma\n</pre>";
        Reset(window,pre);
        editor.Select(pre.IndexOf("beta",StringComparison.Ordinal),0);Pump();
        EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();
        check(mode+"closed pre backspace join",editor.Document.Text=="<pre>\nalphabeta\ngamma\n</pre>",Flat(editor.Document.Text));

        Reset(window,pre);
        editor.Select(pre.IndexOf("alpha",StringComparison.Ordinal)+5,0);Pump();
        EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
        check(mode+"closed pre delete join",editor.Document.Text=="<pre>\nalphabeta\ngamma\n</pre>",Flat(editor.Document.Text));

        Reset(window,pre);
        int betaAt=pre.IndexOf("beta",StringComparison.Ordinal);
        editor.Select(betaAt+1,2);Pump();
        EditingCommands.EnterParagraphBreak.Execute(null,editor.TextArea);Pump();
        check(mode+"closed pre selection enter",editor.Document.Text.Replace("\r\n","\n")=="<pre>\nalpha\nb\na\ngamma\n</pre>",Flat(editor.Document.Text));

        Reset(window,pre);
        int betaEnd=pre.IndexOf("beta",StringComparison.Ordinal)+4;
        check(mode+"closed pre multiline paste gate allows",!session.StructureGate(betaEnd,0," one\ntwo"),"refused");
        check(mode+"closed pre whole-line cut gate allows",!session.StructureGate(betaAt,5,""),"refused");
        check(mode+"closed pre split gate refuses",session.StructureGate(betaAt,4,"</pre>\n<pre>"),"allowed");

        string nearLimit="<pre>\n"+String.Concat(System.Linq.Enumerable.Repeat("x\n",MarkdownLivePreview.HtmlLineLimit-1))+"</pre>";
        Reset(window,nearLimit);
        int nearAt=nearLimit.IndexOf("x\n",StringComparison.Ordinal);
        check(mode+"closed pre HtmlLineLimit overflow refuses",session.StructureGate(nearAt,0,"y\nz\n"),"allowed");

        const string details="<details>\n<summary>t</summary>\nalpha\nbeta\ngamma\n</details>";
        Reset(window,details);
        editor.Select(details.IndexOf("beta",StringComparison.Ordinal),0);Pump();
        EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();
        check(mode+"closed details backspace join",editor.Document.Text=="<details>\n<summary>t</summary>\nalphabeta\ngamma\n</details>",Flat(editor.Document.Text));
        Reset(window,details);
        int dBetaEnd=details.IndexOf("beta",StringComparison.Ordinal)+4;
        check(mode+"closed details multiline paste gate allows",!session.StructureGate(dBetaEnd,0," one\ntwo"),"refused");

        Reset(window,"xxa\nxxb");R30Box(editor,1,1,2,3);
        Call(window,"ClearStatusNotice");
        bool plainRefused=editor.RefuseRectangleImeStart(IntPtr.Zero);
        if(editor.Document.Text=="xxa\nxxb")editor.ClearSelectionForImeComposition();
        Pump();
        check(mode+"rectangle IME pre-clear defers write so cancel keeps selection",!plainRefused&&editor.Document.Text=="xxa\nxxb","refused="+plainRefused+" text="+Flat(editor.Document.Text));
        editor.CancelCompositionSession();Pump();
        check(mode+"rectangle IME cancel leaves source untouched",editor.Document.Text=="xxa\nxxb","text="+Flat(editor.Document.Text));
        R30Box(editor,1,1,2,3);
        plainRefused=editor.RefuseRectangleImeStart(IntPtr.Zero);
        editor.ClearSelectionForImeComposition();Pump();
        editor.TextArea.PerformTextInput("한");Pump();
        bool committed=editor.Document.Text=="한a\n한b";
        Call(window,"Undo");Pump();
        check(mode+"rectangle IME ordinary box commits and restores in one undo",!plainRefused&&committed&&editor.Document.Text=="xxa\nxxb","refused="+plainRefused+" committed="+committed+" afterUndo="+Flat(editor.Document.Text));

        Reset(window,"a\nb");R30Box(editor,1,1,2,1);
        Call(window,"ClearStatusNotice");
        bool zeroRefused=editor.RefuseRectangleImeStart(IntPtr.Zero);
        Pump();
        editor.TextArea.PerformTextInput("ㅎ");Pump();
        check(mode+"rectangle IME zero-width column allowed and commits",!zeroRefused&&editor.Document.Text=="ㅎa\nㅎb","refused="+zeroRefused+" text="+Flat(editor.Document.Text));

        const string tbl="| A | B |\n| --- | --- |\n| 1 | 2 |\n- a | b\n- c | d";
        Reset(window,tbl);R30Box(editor,4,1,5,3);
        var clearOutcome=editor.ClearSelectionForImeComposition();Pump();
        check(mode+"rectangle IME protected pre-clear returns Refused",clearOutcome==MarkdownLivePreview.GuardOutcome.Refused&&editor.Document.Text==tbl,"outcome="+clearOutcome+" text="+Flat(editor.Document.Text));

        string nestedOverflow="<details open>\n<summary>t</summary>\n"+String.Concat(System.Linq.Enumerable.Repeat("x\n",MarkdownLivePreview.HtmlLineLimit-7))+"```\ncode\n```\n\n</details>";
        Reset(window,nestedOverflow);
        int beforeFenceEnd=editor.Document.GetLineByNumber(MarkdownLivePreview.HtmlLineLimit-5).EndOffset;
        check(mode+"nested fence inside details still refuses HtmlLineLimit overflow",session.StructureGate(beforeFenceEnd,0," updated\nnew1\nnew2"),"allowed");
        string nestedRoom="<details open>\n<summary>t</summary>\n"+String.Concat(System.Linq.Enumerable.Repeat("x\n",MarkdownLivePreview.HtmlLineLimit-10))+"```\ncode\n```\n\n</details>";
        Reset(window,nestedRoom);
        int roomEnd=editor.Document.GetLineByNumber(MarkdownLivePreview.HtmlLineLimit-8).EndOffset;
        check(mode+"nested fence inside details allows growth within HtmlLineLimit",!session.StructureGate(roomEnd,0," updated\nnew1"),"refused");

        const string collapsed="<details>\n<summary>제목</summary>\n\n본문 1\n본문 2\n</details>\n다음 줄";
        Reset(window,collapsed);
        editor.Select(editor.Document.GetLineByNumber(2).EndOffset,0);Pump();
        EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
        check(mode+"delete at end of collapsed summary expands without deleting body",editor.Document.Text==collapsed&&!session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4)),Flat(editor.Document.Text));

        const string collapsedTrailing="<details>\n<summary>제목</summary>\n\n본문 1\n</details>\n";
        Reset(window,collapsedTrailing);
        editor.Select(editor.Document.GetLineByNumber(6).Offset,0);Pump();
        EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();
        string expectedTrailing=live?"<details>\n<summary>제목</summary>\n\n본문 1\n</details>":collapsedTrailing;
        check(mode+"backspace on empty line after collapsed details keeps body and closer",editor.Document.Text==expectedTrailing,Flat(editor.Document.Text));

        const string replaceAroundDetails="alpha OLD\n<details>\n<summary>t</summary>\nbody\n</details>\nomega OLD";
        Reset(window,replaceAroundDetails);
        var detailsOpenerBefore=editor.Document.GetLineByNumber(2);
        editor.Select(editor.Document.GetLineByNumber(4).Offset,0);Pump();
        editor.Select(0,0);Pump();
        bool expandedBefore=!session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4));
        Call(window,"ShowReplace");Pump();
        Field<CheckBox>(window,"matchRegex").IsChecked=false;
        Field<TextBox>(window,"query").Text="OLD";Field<TextBox>(window,"replacement").Text="NEW";Pump();
        Call(window,"ReplaceAll");Pump();
        bool expandedAfter=!session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4));
        string afterReplaceAll=editor.Document.Text;
        Call(window,"Undo");Pump();
        bool expandedAfterUndo=!session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4));
        bool sameOpenerUndo=Object.ReferenceEquals(detailsOpenerBefore,editor.Document.GetLineByNumber(2));
        string afterReplaceUndo=editor.Document.Text;
        Call(window,"Redo");Pump();
        bool expandedAfterRedo=!session.IsDetailsCollapsedLine(editor.Document.GetLineByNumber(4));
        bool sameOpenerRedo=Object.ReferenceEquals(detailsOpenerBefore,editor.Document.GetLineByNumber(2));
        string afterReplaceRedo=editor.Document.Text;
        check(mode+"R34/R35 Replace All and Undo/Redo preserve expanded details fold between matches",
            expandedBefore&&expandedAfter&&expandedAfterUndo&&expandedAfterRedo&&sameOpenerUndo&&sameOpenerRedo&&
            afterReplaceAll=="alpha NEW\n<details>\n<summary>t</summary>\nbody\n</details>\nomega NEW"&&
            afterReplaceUndo==replaceAroundDetails&&afterReplaceRedo==afterReplaceAll,
            "before="+expandedBefore+" after="+expandedAfter+" undo="+expandedAfterUndo+" redo="+expandedAfterRedo+" sameUndo="+sameOpenerUndo+" sameRedo="+sameOpenerRedo+" text="+Flat(afterReplaceUndo));

        var pipeLines=new StringBuilder("first\n");
        for(int i=0;i<2005;i++)pipeLines.Append("event | INFO | ready\n");
        pipeLines.Append("last");
        string manyPipes=pipeLines.ToString();
        Reset(window,manyPipes);
        editor.Select(0,editor.Document.TextLength);Pump();
        EditingCommands.TabForward.Execute(null,editor.TextArea);Pump();
        bool pipesIndented=editor.Document.GetText(editor.Document.GetLineByNumber(1))=="\tfirst"&&
            editor.Document.GetText(editor.Document.GetLineByNumber(2007))=="\tlast";
        EditingCommands.TabBackward.Execute(null,editor.TextArea);Pump();
        bool pipesUnindented=editor.Document.Text==manyPipes;
        check(mode+"R34 Tab/Shift+Tab indents >2000 non-table pipe lines",pipesIndented&&pipesUnindented,"indented="+pipesIndented+" unindented="+pipesUnindented);
    }
    static void VerifyR30WriteOwners(MainWindow window,SourceEditor editor,bool live,KeyBinding[] bindings,Action<string,bool,string> check){
        string mode=live?"R30 live ":"R30 basic ";
        const string table="| A | B |\n| --- | --- |\n| 1 | 2 |";
        const string second="| C | D |\n| --- | --- |\n| 3 | 4 |";
        const string yaml="---\ntitle: Note\n---\n\n";
        foreach(bool all in new[]{false,true}){
            if(live||all)R30Replace(window,editor,check,mode,yaml+table,"---","—",yaml+table,all);
            R30Replace(window,editor,check,mode,"foo --- bar","---","—","foo — bar",all);
            if(live){
                R30Replace(window,editor,check,mode,"```\ncode\n```","```","x","```\ncode\n```",all);
                R30Replace(window,editor,check,mode,"$$\nx^2\n$$","$$","x","$$\nx^2\n$$",all);
                R30Replace(window,editor,check,mode,table,"| --- | --- |","x",table,all);
            }
        }
        R30Replace(window,editor,check,mode,yaml+table+"\n\nfoo --- bar","---","—",yaml+table+"\n\nfoo — bar",true);
        foreach(bool all in new[]{false,true}){
            string list=table+"\n- x | y";
            R30Replace(window,editor,check,mode,list,"- x","x",list,all);
        }
        var enterOps=new[]{EditingCommands.EnterParagraphBreak,EditingCommands.EnterLineBreak};
        foreach(string marked in new[]{"bef«ore\n$$\nx»^2\n$$", "---\ntitle: «a\n---\n\nbo»dy",
            "bef«ore\n```js\nlet» a = 1;\n```\nafter", "bef«ore\n<pre>\nco»de\n</pre>\nafter",
            "bef«ore\n<table>\n<tr»><td>a</td></tr>\n</table>\nafter"}){
            foreach(var command in enterOps){
                string seed=R30Select(window,editor,marked);command.Execute(null,editor.TextArea);Pump();
                check(mode+"Enter command "+command.Name+" "+Flat(marked),editor.Document.Text==seed,Flat(editor.Document.Text));
            }
            string before=R30Select(window,editor,marked);RaiseProbeKey(editor,Key.Enter);
            check(mode+"Enter key "+Flat(marked),editor.Document.Text==before,Flat(editor.Document.Text));
        }
        string tableTailMarked=table.Replace("2 |","«2 |")+"\n\n»foo | bar";
        string tableTailExpected=table.Replace("2 |","<br> |")+"\n\nfoo | bar";
        foreach(var command in enterOps){
            R30Select(window,editor,tableTailMarked);command.Execute(null,editor.TextArea);Pump();
            check(mode+"Enter command "+command.Name+" table-tail keeps blank gap",editor.Document.Text.Replace("\r\n","\n")==tableTailExpected,Flat(editor.Document.Text));
        }
        R30Select(window,editor,tableTailMarked);RaiseProbeKey(editor,Key.Enter);
        check(mode+"Enter key table-tail keeps blank gap",editor.Document.Text.Replace("\r\n","\n")==tableTailExpected,Flat(editor.Document.Text));
        R30Select(window,editor,"ab«cd»ef");RaiseProbeKey(editor,Key.Enter);
        check(mode+"ordinary selection Enter",editor.Document.Text.Replace("\r\n","\n")=="ab\nef",Flat(editor.Document.Text));
        foreach(string marked in new[]{"$$\n«x^2\n$$»","---\n«title: a\n---»","```js\n«let a = 1;\n```»","<pre>\n«x\n</pre>»",
            "$$\nx^2\n«$$»","---\ntitle: a\n«---»","```\ncode\n«```»"}){
            foreach(int path in new[]{0,1,2}){
                string seed=R30Select(window,editor,marked);
                if(path==0)RaiseProbeKey(editor,Key.Tab);
                else (path==1?EditingCommands.TabForward:EditingCommands.TabBackward).Execute(null,editor.TextArea);
                Pump();check(mode+"Tab "+path+" "+Flat(marked),editor.Document.Text==seed,Flat(editor.Document.Text));
            }
        }
        foreach(bool up in new[]{true,false}){
            string seed=table+"\n\n"+second;
            Reset(window,seed);editor.Select(table.Length+1,0);Pump();Call(window,"RunLineMove",false,up);Pump();
            check(mode+"move blank between tables up="+up,editor.Document.Text==seed,Flat(editor.Document.Text));
        }
        Reset(window,table+"\n\nfoo | bar");editor.Select(editor.Document.TextLength,0);Pump();Call(window,"RunLineMove",false,true);Pump();
        check(mode+"move piped prose up",editor.Document.Text==table+"\n\nfoo | bar",Flat(editor.Document.Text));
        Reset(window,"a\nb");editor.Select(0,0);Pump();Call(window,"RunLineMove",false,false);Pump();
        check(mode+"ordinary Alt+Down",editor.Document.Text=="b\na",Flat(editor.Document.Text));
        foreach(string[] action in new[]{new[]{table+"\n- | x | y |","LiveList"},new[]{table+"\n> | x | y |","LiveQuote"},
            new[]{table+"\n## | x | y |","LiveHeading"},new[]{"> ```\nHello","LiveQuote"},new[]{table+"\n\n---\n"+second,"LiveRule"}}){
            string seed=action[0];int caretLine=action[1]=="LiveRule"?5:seed.StartsWith(">",StringComparison.Ordinal)?1:4;
            Reset(window,seed);editor.Select(editor.Document.GetLineByNumber(caretLine).EndOffset,0);Pump();
            if(action[1]=="LiveList")Call(window,"LiveList",ListKind.Bullet);
            else if(action[1]=="LiveHeading")Call(window,"LiveHeading",0);
            else Call(window,action[1]);
            Pump();check(mode+action[1]+" preserves structure "+Flat(seed),editor.Document.Text==seed,Flat(editor.Document.Text));
        }
        Reset(window,"ordinary");Call(window,"LiveList",ListKind.Bullet);Pump();
        check(mode+"ordinary bullet toggle",editor.Document.Text=="- ordinary",Flat(editor.Document.Text));
        var ops=new[]{EditingCommands.Backspace,EditingCommands.Delete,EditingCommands.DeletePreviousWord,EditingCommands.DeleteNextWord};
        var keys=new[]{Key.Back,Key.Delete,bindings[0].Key,bindings[1].Key};
        string piped=table+"\n- a | b\n- c | d";
        for(int path=0;path<9;path++){
            Reset(window,piped);R30Box(editor,4,1,5,3);
            if(path<4)RaiseProbeKey(editor,keys[path]);
            else if(path<8)ops[path-4].Execute(null,editor.TextArea);
            else editor.TextArea.PerformTextInput("x");
            Pump();check(mode+"rectangle gate "+path,editor.Document.Text==piped,Flat(editor.Document.Text));
        }
        Reset(window,"xxa\nxxb");R30Box(editor,1,1,2,3);EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
        check(mode+"ordinary rectangle Delete",editor.Document.Text=="a\nb",Flat(editor.Document.Text));
        Reset(window,"alpha\nTitle\n===");R30Box(editor,1,1,2,1);RaiseProbeKey(editor,Key.Tab);
        check(mode+"rectangle Tab may change a soft Setext heading",editor.Document.Text!="alpha\nTitle\n===",Flat(editor.Document.Text));
        const string indentedFence="plain\n\t```\nuntouched";
        Reset(window,indentedFence);R30Box(editor,1,1,2,2);EditingCommands.TabBackward.Execute(null,editor.TextArea);Pump();
        check(mode+"rectangle Shift+Tab cannot absorb an untouched row into a fence",editor.Document.Text==indentedFence,Flat(editor.Document.Text));
    }
    static void R30Replace(MainWindow window,SourceEditor editor,Action<string,bool,string> check,string mode,string seed,string query,string value,string expected,bool all){
        Reset(window,seed);editor.Select(0,0);Call(window,"ShowReplace");Pump();
        Field<CheckBox>(window,"matchRegex").IsChecked=false;
        Field<TextBox>(window,"query").Text=query;Field<TextBox>(window,"replacement").Text=value;Pump();
        Call(window,all?"ReplaceAll":"ReplaceOne");Pump();
        check(mode+(all?"Replace All ":"Replace ")+Flat(seed),editor.Document.Text==expected,Flat(editor.Document.Text));
        Call(window,"CloseSearch");Pump();
    }
    static string R30Select(MainWindow window,SourceEditor editor,string marked){
        int start=marked.IndexOf('«'),end=marked.IndexOf('»');
        string seed=marked.Remove(end,1).Remove(start,1);
        Reset(window,seed);editor.Select(start,end-start-1);Pump();return seed;
    }
    static void R30Box(SourceEditor editor,int first,int col,int last,int lastCol){
        var area=editor.TextArea;
        var start=new ICSharpCode.AvalonEdit.TextViewPosition(first,col);
        var end=new ICSharpCode.AvalonEdit.TextViewPosition(last,lastCol);
        area.Caret.Position=end;
        area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,start,end);
    }
    static void VerifyFenceLanding(MainWindow window,Action<string,bool,string> check,SourceEditor editor){
        foreach(string top in new[]{"---\ntitle: a\n---","```\ncode\n```"})foreach(bool table in new[]{true,false}){
            string seed=top+(table?"\n| A | B |\n| --- | --- |\n| 1 | 2 |":"\n# Heading");
            foreach(string input in new[]{"x","|","paste"}){
                Reset(window,seed);editor.Select(0,0);Pump();
                editor.Select(top.LastIndexOf('\n')+1,0);
                if(input=="paste"){
                    var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
                    var previous=session.HostPaste;
                    session.HostPaste=delegate{return (bool)Call(window,"PasteData",new DataObject(DataFormats.UnicodeText,"x"),false);};
                    try{session.TryGuardedReplace(editor.CaretOffset,0,null,MarkdownLivePreview.EditOrigin.Paste);}
                    finally{session.HostPaste=previous;}
                    Pump();
                }else Type(window,input);
                string actual=editor.Document.Text;
                var row=editor.Document.GetLineByNumber(4);
                string text=editor.Document.GetText(row);
                var block=MarkdownLivePreview.BlockAt(editor.Document,row);
                string inserted=input=="paste"?"x":input;
                bool intact=table?block.InTable&&MarkdownLivePreview.SplitCells(text).Count==2&&text.StartsWith("|",StringComparison.Ordinal):
                    text.StartsWith("# ",StringComparison.Ordinal);
                check("basic hidden closer landing "+top[0]+" "+(table?"table ":"heading ")+input,
                    actual.StartsWith(top+"\n",StringComparison.Ordinal)&&intact&&text.Contains(inserted=="|"&&table?"\\|":inserted),Flat(actual));
            }
        }
    }
    static bool MatrixOuterRowsStable(TextDocument before,TextDocument after){
        int first=1,oldLast=before.LineCount,newLast=after.LineCount;
        while(first<=oldLast&&first<=newLast&&before.GetText(before.GetLineByNumber(first))==after.GetText(after.GetLineByNumber(first))){
            if(!MatrixSameBlock(before,first,after,first))return false;
            first++;
        }
        while(oldLast>=first&&newLast>=first&&before.GetText(before.GetLineByNumber(oldLast))==after.GetText(after.GetLineByNumber(newLast))){
            if(!MatrixSameBlock(before,oldLast,after,newLast))return false;
            oldLast--;newLast--;
        }
        return true;
    }
    static bool MatrixSameBlock(TextDocument before,int oldNumber,TextDocument after,int newNumber){
        var a=MarkdownLivePreview.BlockAt(before,before.GetLineByNumber(oldNumber));
        var b=MarkdownLivePreview.BlockAt(after,after.GetLineByNumber(newNumber));
        return a.StateKnown&&b.StateKnown&&a.Kind==b.Kind&&a.InTable==b.InTable&&a.After.TableHeader==b.After.TableHeader&&
            a.InFrontMatter==b.InFrontMatter&&a.IsFenceOpener==b.IsFenceOpener&&a.IsFenceCloser==b.IsFenceCloser&&
            a.InMath==b.InMath&&a.InHtmlPre==b.InHtmlPre&&a.InHtmlTable==b.InHtmlTable&&a.IsThematicBreak==b.IsThematicBreak&&a.IsToc==b.IsToc;
    }
    static void RaiseProbeKey(SourceEditor editor,Key key){
        var source=PresentationSource.FromVisual(editor.TextArea);
        var preview=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        editor.TextArea.RaiseEvent(preview);
        if(!preview.Handled){
            var down=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.KeyDownEvent};
            editor.TextArea.RaiseEvent(down);
        }
        Pump();
    }
    static void BasicLineJoinCase(MainWindow window,Action<string,bool,string> check,string name,string marked,Key key,bool word,string expected,int expectedCaret){
        int inner=marked.IndexOf('‸');string text=marked.Remove(inner,1);
        int raw=key==Key.Back?text.LastIndexOf('\n',Math.Max(0,inner-1))+1:text.IndexOf('\n',inner);
        if(key==Key.Delete&&raw<0)raw=text.Length;
        if(key==Key.Delete&&raw>0&&text[raw-1]=='\r')raw--;
        var editor=Field<SourceEditor>(window,"source");
        foreach(int start in inner==raw?new[]{raw}:new[]{raw,inner}){
            Reset(window,text);editor.Select(start,0);Pump();
            int before=editor.CaretOffset;
            var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
            bool basic=session!=null&&session.Options.HideMarkers;
            if(word){(key==Key.Back?EditingCommands.DeletePreviousWord:EditingCommands.DeleteNextWord).Execute(null,editor.TextArea);Pump();}
            else FenceProbeKey(window,key);
            int want=expectedCaret<0?start:expectedCaret;
            check("basic join: "+name+(start==raw?" (raw edge)":" (hidden edge)"),
                basic&&before==start&&editor.Document.Text==expected&&editor.CaretOffset==want,
                "basic="+basic+" start="+before+"/"+start+" caret="+editor.CaretOffset+"/"+want+" text=["+Flat(editor.Document.Text)+"]");
        }
    }
    static void FenceProbeKey(MainWindow window,Key key){
        var editor=Field<SourceEditor>(window,"source");
        PresentationSource source=PresentationSource.FromVisual(editor);
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        editor.TextArea.RaiseEvent(args);
        if(!args.Handled)(key==Key.Back?EditingCommands.Backspace:EditingCommands.Delete).Execute(null,editor.TextArea);
        Pump();
    }
    // Drives the session's Cut path through the single guarded edit owner (TryGuardedReplace with
    // EditOrigin.Cut) without touching the system clipboard: CutClipboardWriterHook intercepts the
    // session's clipboard write.
    static void FenceProbeCut(MainWindow window){
        var editor=Field<SourceEditor>(window,"source");
        var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
        if(session!=null){
            Func<System.Windows.DataObject,bool> prevHook=MainWindow.CutClipboardWriterHook;
            MainWindow.CutClipboardWriterHook=delegate(System.Windows.DataObject data){return true;};
            MarkdownLivePreview.GuardOutcome outcome;
            try{outcome=session.TryGuardedReplace(editor.SelectionStart,editor.SelectionLength,string.Empty,MarkdownLivePreview.EditOrigin.Cut);}
            finally{MainWindow.CutClipboardWriterHook=prevHook;}
            Pump();
            if(outcome!=MarkdownLivePreview.GuardOutcome.PassThrough)return;
        }
        if(editor.SelectionLength>0){editor.SelectedText="";Pump();}
    }
    static bool EvenStars(string text){int n=0;for(int i=0;i<text.Length;i++)if(text[i]=='*')n++;return n%2==0;}
    static bool EvenTildes(string text){int n=0;for(int i=0;i<text.Length;i++)if(text[i]=='~')n++;return n%2==0;}
    // The drawn text of the whole document (basic view draws every line formatted).
    static string Visible(MainWindow window){
        var session=Field<MarkdownLivePreview.Session>(window,"livePreview");
        if(session==null||session.IsDisposed)return "<no session>";
        int[] offsets;
        return session.VisibleText(out offsets);
    }
    static bool NoVisibleMarker(MainWindow window,string expected){
        string visible=Visible(window);
        return visible==expected&&visible.IndexOf('*')<0&&visible.IndexOf('~')<0;
    }
    // The newest source entry a typing run wrote (DocumentHistory.Edit.Typed): true when the last
    // edit came from a text input, not from a command or a paste.
    static bool LastEntryTyped(MainWindow window){
        object history=typeof(MainWindow).GetProperty("History",Members).GetValue(window,null);
        if(history==null)return false;
        var list=(System.Collections.IList)history.GetType().GetField("undo",Members).GetValue(history);
        if(list==null||list.Count==0)return false;
        object edit=list[list.Count-1];
        return (bool)edit.GetType().GetField("Typed",Members).GetValue(edit);
    }
    static void VerifyPickerTimer(MainWindow window,Action<string,bool,string> check){
        Reset(window,"picker test");Call(window,"OpenTablePicker");Pump();var menu=Field<ContextMenu>(window,"tablePickerMenu");var button=Field<Button>(window,"tableButton");DateTime now=DateTime.UtcNow;
        Point pointer=button.PointToScreen(new Point(2,2));FieldSet(window,"tablePickerPointerPosition",new Func<Point>(delegate{return pointer;}));FieldSet(window,"tablePickerHoverOpened",true);Call(window,"QueueTablePickerClose");
        Call(window,"PollTablePicker",now);Call(window,"PollTablePicker",now.AddMilliseconds(400));bool buttonKept=menu.IsOpen;
        pointer=menu.PointToScreen(new Point(5,5));Call(window,"PollTablePicker",now.AddMilliseconds(500));bool menuKept=menu.IsOpen;
        // The 2026-10-24 pointer policy keeps the grid open only over the button, the popup and the
        // gap between them; the old 200ms re-entry grace is gone, so leaving closes on the same poll.
        Point a=button.PointToScreen(new Point()),b=button.PointToScreen(new Point(button.ActualWidth,button.ActualHeight)),c=menu.PointToScreen(new Point()),d=menu.PointToScreen(new Point(menu.ActualWidth,menu.ActualHeight));
        double top=Math.Min(b.Y,d.Y),bottom=Math.Max(a.Y,c.Y);if(bottom<top){double swap=top;top=bottom;bottom=swap;}
        pointer=new Point((a.X+b.X)/2,(top+bottom)/2);Call(window,"PollTablePicker",now.AddMilliseconds(550));bool gap=menu.IsOpen;
        pointer=new Point(-100000,-100000);Call(window,"PollTablePicker",now.AddMilliseconds(600));bool closed=!menu.IsOpen;
        check("picker polling keeps button popup and gap and closes immediately outside",buttonKept&&menuKept&&gap&&closed,"button="+buttonKept+", popup="+menuKept+", gap="+gap+", closed="+closed);
        Call(window,"OpenTablePicker");menu=Field<ContextMenu>(window,"tablePickerMenu");Call(window,"PollTablePicker",now.AddSeconds(5));bool keyboard=menu.IsOpen;menu.IsOpen=false;FieldSet(window,"tablePickerPointerPosition",null);
        var timer=Field<DispatcherTimer>(window,"tablePickerCloseTimer");check("keyboard picker ignores pointer and closed picker stops timer",keyboard&&timer!=null&&!timer.IsEnabled,"keyboard open="+keyboard+", timer stopped="+(timer!=null&&!timer.IsEnabled));
    }
    static void VerifySaveDialog(MainWindow window,Action<string,bool,string> check){
        var dialog=new Window {Owner=window,ShowInTaskbar=false,Width=200,Height=100,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        Call(window,"ForegroundSaveWindow",dialog);bool premature=dialog.IsVisible;
        check("E foreground does not show an unopened dialog",!premature,"visible before ShowDialog="+premature);dialog.Close();
        dialog=new Window {Owner=window,ShowInTaskbar=false,Width=200,Height=100,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        var target=dialog;bool injected=false,shownInGap=false,loaded=false;Exception failure=null;
        dialog.Loaded+=delegate{loaded=true;dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{target.Close();}));};
        window.WindowState=WindowState.Minimized;
        EventHandler restoring=delegate{
            if(injected||window.WindowState==WindowState.Minimized)return;injected=true;
            object[] args={IntPtr.Zero,0x10,IntPtr.Zero,IntPtr.Zero,false};Call(window,"SaveCloseMessage",args);shownInGap=target.IsVisible;
        };
        window.StateChanged+=restoring;
        try{Call(window,"ShowSaveConfirmation",dialog);}catch(TargetInvocationException ex){failure=ex.InnerException;}finally{window.StateChanged-=restoring;target.Close();}
        check("E close message before ShowDialog stays modal",injected&&!shownInGap&&loaded&&failure==null,"injected="+injected+", shown in gap="+shownInGap+", Loaded="+loaded+", exception="+(failure==null?"none":failure.GetType().Name));Pump();
    }
    static void Reset(MainWindow window,string text){
        window.SetText(text);Pump();window.Activate();
        var editor=Field<SourceEditor>(window,"source");editor.Select(editor.Document.TextLength,0);editor.Focus();Keyboard.Focus(editor.TextArea);
        Pump();
    }
    static void VerifyDirectClosers(MainWindow window,Action<string,bool,string> check){
        var editor=Field<SourceEditor>(window,"source");
        foreach(bool live in new[]{false,true}){
            Call(window,"SetLiveMode",live);Pump();
            string mode=live?"live ":"basic ";
            foreach(string source in new[]{"`code`","``a`b``","`````a`````","**a**","__a__","*a*","_a_","~~a~~","==a==",
                "<ins>a</ins>","<u>a</u>","<span style=\"color:red\">a</span>","<sup>a</sup>","<sub>a</sub>",
                "<b>a</b>","<strong>a</strong>","<i>a</i>","<em>a</em>","<s>a</s>","<del>a</del>","<mark>a</mark>"}){
                Reset(window,"seed ");
                foreach(char ch in source)Type(window,ch.ToString());
                Type(window," ");Type(window,"x");
                check(mode+"typed closer "+source,editor.Document.Text=="seed "+source+" x",editor.Document.Text);
            }
            Reset(window,"seed ");Click(window,"codeButton");Type(window,"a");Type(window," ");Type(window,"b");
            bool extended=editor.Document.Text=="seed `a b`"&&FormatLit(window,"codeButton");
            Click(window,"codeButton");Type(window,"c");
            check(mode+"armed code extends then exits",extended&&editor.Document.Text=="seed `a b`c",editor.Document.Text);
            foreach(bool code in new[]{false,true}){
                string open=code?"**`":"<em>*",outer=code?"**":"</em>",close=code?"`":"*";
                Reset(window,open+"a"+outer);editor.Select(open.Length+1,0);Pump();
                Type(window,close);
                bool active=FormatLit(window,code?"boldButton":"italicButton");
                Type(window,"x");
                check(mode+"nested direct "+close,active&&editor.Document.Text==open+"a"+close+"x"+outer,editor.Document.Text);
            }
            Reset(window,"<ins>**a</ins>");editor.Select(8,0);Pump();Type(window,"*");Type(window,"*");
            check(mode+"nested promotion",editor.Document.Text=="<ins>**a**</ins>",editor.Document.Text);
            Reset(window,"seed ***a**");Type(window,"*");Type(window," ");Type(window,"x");
            check(mode+"triple promotion",editor.Document.Text=="seed ***a*** x",editor.Document.Text);
            Reset(window,"seed `a");
            int placed;bool committed=editor.TryInsertCommittedText(editor.CaretIndex,"`",out placed);
            Pump();Type(window," ");Type(window,"x");
            check(mode+"IME commit closes code",committed&&placed==8&&editor.Document.Text=="seed `a` x",editor.Document.Text);
            Reset(window,"seed ");Type(window,"**`a`**");Click(window,"codeButton");
            bool resumed=FormatLit(window,"codeButton");
            Click(window,"codeButton");
            bool ended=!FormatLit(window,"codeButton");Type(window,"x");
            check(mode+"resumed code toggles off",resumed&&ended&&editor.Document.Text=="seed **`a`**x",editor.Document.Text);
        }
    }
    static void Type(MainWindow window,string value){
        Field<SourceEditor>(window,"source").TextArea.PerformTextInput(value);
        Pump();Call(window,"FlushDocumentChanges");
    }
    static void Click(MainWindow window,string name){
        Field<Button>(window,name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));Pump();
    }
    static void FocusSize(MainWindow window,ComboBox combo){window.Activate();combo.ApplyTemplate();var text=combo.Template.FindName("PART_EditableTextBox",combo) as TextBox;if(text!=null){text.Focus();Keyboard.Focus(text);}else combo.Focus();Pump();}
    static void ChooseSize(MainWindow window,ComboBox combo,string size){FocusSize(window,combo);combo.IsDropDownOpen=true;Pump();var item=combo.ItemContainerGenerator.ContainerFromItem(size) as ComboBoxItem;if(item==null)throw new InvalidOperationException("probe: size item not generated: "+size);item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseUpEvent,Source=item});Pump();if(combo.IsDropDownOpen){combo.IsDropDownOpen=false;Pump();}}
    static string Save(MainWindow window,string outDir,ref int serial){Call(window,"FinishComposition");string path=Path.Combine(outDir,"saved-"+(++serial)+".md");Call(window,"SaveToPath",path,new UTF8Encoding(false),false);return File.ReadAllText(path);}
    static void Pump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    static FieldInfo RequireField(string name){var field=typeof(MainWindow).GetField(name,Members);if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");return field;}
    static T Field<T>(MainWindow window,string name){return (T)RequireField(name).GetValue(window);}
    static void FieldSet(MainWindow window,string name,object value){RequireField(name).SetValue(window,value);}
    static T Property<T>(MainWindow window,string name){var property=typeof(MainWindow).GetProperty(name,Members);if(property==null)throw new MissingMemberException("probe: MainWindow has no property '"+name+"'");return (T)property.GetValue(window,null);}
    static object Call(MainWindow window,string name,params object[] args){var method=typeof(MainWindow).GetMethod(name,Members);if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");return method.Invoke(window,args);}
}
public partial class MainWindow {
    internal static int VerifyInputFormat(string outDir){return InputFormatProbeRunner.Run(outDir);}
}
}
