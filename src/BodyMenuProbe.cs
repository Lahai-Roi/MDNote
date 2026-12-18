using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
/* Probe seams for BodyMenuProbe (test build only). One line is the entry; the rest reads the menu state the
   BodyContextMenu.cs methods leave behind. */
public partial class MainWindow {
    internal static int VerifyBodyMenu(string folder){return BodyMenuProbe.Run(folder);}
    internal SourceEditor ProbeBodyEditor {get{return source;}}
    internal bool ProbeBodyMenuBuilt {get{return bodyMenu!=null;}}
    internal ContextMenu ProbeBodyMenu {get{return bodyMenu;}}
    internal bool ProbeBodyHideMarkers {get{return hideMarkers;}}
    internal void ProbeBodyLoad(string file){LoadFileCore(file);}
    internal string ProbeBodyT(string key){return T(key);}
    internal void ProbeBodyLive(bool live){SetLiveMode(live);}
    internal void ProbeBodyRaw(bool raw){loading=true;preview.IsChecked=raw;loading=false;SwitchSurface();}
    // code, cut, copy, copy plain, paste, paste plain, select all, link (the order BuildBodyMenu adds them)
    internal MenuItem[] ProbeBodyItems(){return new[]{bodyCodeCopy,bodyCut,bodyCopy,bodyCopyPlain,bodyPaste,bodyPastePlain,bodySelectAll,bodyLink};}
    internal MenuItem[] ProbeBodyTableItems(){return new[]{bodyTableColumnLeft,bodyTableColumnRight,bodyTableRowUp,bodyTableRowDown};}
    internal Separator[] ProbeBodySeparators(){return new[]{bodySepCode,bodySepAll,bodySepPaste,bodySepLink,bodySepTable};}
    // A right press over the character at offset (a TextView point; no real pointer, no clipboard).
    internal bool ProbeBodyPressAt(int offset){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        Rect rect=source.GetRectFromCharacterIndex(offset);
        if(rect.IsEmpty)return false;
        Point local=source.TranslatePoint(new Point(rect.X+1,rect.Y+rect.Height/2),view);
        return BodyMenuPress(local);
    }
    // A right press in the blank space right of the row that holds offset (the point is at the text view's right edge).
    internal bool ProbeBodyPressRightOf(int offset){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        Rect rect=source.GetRectFromCharacterIndex(offset);
        if(rect.IsEmpty)return false;
        Point local=source.TranslatePoint(new Point(rect.X,rect.Y+rect.Height/2),view);
        return BodyMenuPress(new Point(view.ActualWidth-4,local.Y));
    }
    // A right press gap device units left of the boundary at offset, in the row's middle (gap 2: the right part of the glyph that ends there).
    internal bool ProbeBodyPressLeftOf(int offset,double gap){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        Rect rect=source.GetRectFromCharacterIndex(offset);
        if(rect.IsEmpty)return false;
        Point local=source.TranslatePoint(new Point(rect.X,rect.Y+rect.Height/2),view);
        return BodyMenuPress(new Point(local.X-gap,local.Y));
    }
    // A right press below the row that holds offset (empty area under the last line), at the row's own x.
    internal bool ProbeBodyPressBelow(int offset){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        Rect rect=source.GetRectFromCharacterIndex(offset);
        if(rect.IsEmpty)return false;
        Point local=source.TranslatePoint(new Point(rect.X,rect.Y+rect.Height*3),view);
        return BodyMenuPress(new Point(local.X-2,local.Y));
    }
    // A right press in the middle of the visual line that starts on line number (a drawn picture can be taller than its caret rectangle).
    internal bool ProbeBodyPressLine(int number){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual=view.GetVisualLine(number);
        if(visual==null)return false;
        return BodyMenuPress(new Point(8,visual.VisualTop-view.ScrollOffset.Y+visual.Height/2));
    }
    internal TextDocument ProbeBodyCodeDocument {get{return bodyCodeDocument;}}
    internal SourceEditor ProbeBodyMenuTarget {get{return bodyMenuSource;}}
    internal void ProbeBodyClearReferences(SourceEditor closing){ClearBodyMenuReferences(closing);}
    internal ContextMenu ProbeBodyOpen(bool keyboard){return BodyMenuForOpen(keyboard);}
    internal ContextMenu ProbeBodyPrepare(int offset){return PrepareBodyMenu(offset);}
    internal ContextMenu ProbePrepareTabMenu(){UpdateTabMenu(activeDocument);return tabMenu;}
    internal void ProbeClearMenus(){ClearBodyMenuReferences(null);ClearTabMenuReferences(null);}
    internal void ProbeMenuDark(bool value){SetDarkNow(value);}
    internal bool ProbeMenuIsDark {get{return dark;}}
    internal string LiveCodeBodyProbe(int offset){return LiveCodeBodyAt(offset);}
    internal bool ProbePressOnBody(bool onBody){
        var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Right) {RoutedEvent=UIElement.PreviewMouseDownEvent};
        args.Source=onBody?(object)source.TextArea:this;
        return PressOnBody(args);
    }
}
// --body-menu-probe <folder>: the body right-click menu on the reading view, the basic and live edit views, the raw
// 원문 view and TXT: which items show and which are enabled, the caret rule of a right press (outside the selection
// moves the caret, inside - rectangle selections included - keeps it), 코드 복사 first inside a fence (also raw, also
// an empty fence disabled), the keyboard path never moving the caret. Offscreen window, generated text only, and the
// clipboard is never touched: only 코드 복사 is clicked, through LiveCodeCopyHook. Report <folder>\body-menu-probe.txt
// plus body-menu-probe-PASS.txt / -FAIL.txt.
static class BodyMenuProbe {
    static bool all=true;
    static readonly StringBuilder report=new StringBuilder();
    const string Text="# 제목\n\n본문 문단 하나.\n\n```text\nalpha\nbeta\n```\n\n다음 문단 둘.\n\n```text\n```\n\n```text\n\n\n```\n\n끝 문단.\n";
    static void Check(string name,bool ok,string detail){report.Append(ok?"PASS ":"FAIL ").Append(name);if(!String.IsNullOrEmpty(detail))report.Append(": ").Append(detail);report.Append('\n');if(!ok)all=false;}
    static void Note(string text){report.Append("INFO ").Append(text).Append('\n');}
    static void Pump(MainWindow window){
        window.UpdateLayout();
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
        window.UpdateLayout();
        if(window.ProbeBodyEditor!=null)window.ProbeBodyEditor.TextArea.TextView.EnsureVisualLines();
    }
    // E visible and enabled, D visible but disabled, H hidden - one letter per item.
    static string State(MainWindow window){
        var text=new StringBuilder();
        foreach(MenuItem item in window.ProbeBodyItems())text.Append(item.Visibility!=Visibility.Visible?'H':item.IsEnabled?'E':'D');
        return text.ToString();
    }
    static string TableState(MainWindow window){
        var text=new StringBuilder();
        foreach(MenuItem item in window.ProbeBodyTableItems())text.Append(item.Visibility!=Visibility.Visible?'H':item.IsEnabled?'E':'D');
        return text.ToString();
    }
    // A separator never ends a group: hidden at an edge or next to another separator.
    static bool SeparatorsTidy(MainWindow window){
        var entries=new List<Control>();
        foreach(object entry in window.ProbeBodyMenu.Items){var control=entry as Control;if(control!=null&&control.Visibility==Visibility.Visible)entries.Add(control);}
        if(entries.Count==0)return true;
        if(entries[0] is Separator||entries[entries.Count-1] is Separator)return false;
        for(int i=1;i<entries.Count;i++)if(entries[i] is Separator&&entries[i-1] is Separator)return false;
        return true;
    }
    static void Menu(MainWindow window,string name,bool keyboard,string expected){
        ContextMenu menu=window.ProbeBodyOpen(keyboard);
        string actual=menu==null?"(none)":State(window);
        Check(name,actual==expected&&menu!=null&&SeparatorsTidy(window),"state="+actual+" expected="+expected+" separators="+(menu==null?"-":SeparatorsTidy(window).ToString()));
    }
    // "start-end;start-end" of the selection's segments, for the failure detail.
    static string RectSegments(SourceEditor editor){
        var text=new StringBuilder();
        foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment segment in editor.TextArea.Selection.Segments){if(text.Length>0)text.Append(';');text.Append(segment.StartOffset).Append('-').Append(segment.EndOffset);}
        return text.ToString();
    }
    static string Where(SourceEditor editor){return "caret="+editor.CaretIndex+", selection="+editor.SelectionStart+"+"+editor.SelectionLength;}

    internal static int Run(string outDir){
        string folder=Path.GetFullPath(outDir);Directory.CreateDirectory(folder);
        string pass=Path.Combine(folder,"body-menu-probe-PASS.txt"),fail=Path.Combine(folder,"body-menu-probe-FAIL.txt");
        report.Append("# BodyMenuProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o",CultureInfo.InvariantCulture)).Append('\n');
        int exit=0;var total=Stopwatch.StartNew();MainWindow window=null;bool oldHide=true;
        try{
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            string mdFile=Path.Combine(folder,"body-menu-probe.md"),txtFile=Path.Combine(folder,"body-menu-probe.txt.fixture.txt");
            File.WriteAllText(mdFile,Text,new UTF8Encoding(false));
            File.WriteAllText(txtFile,Text,new UTF8Encoding(false));
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();window.UpdateLayout();
            oldHide=window.ProbeBodyHideMarkers;
            window.ProbeBodyLoad(mdFile);Pump(window);
            Check("nothing is built before the first open",!window.ProbeBodyMenuBuilt,"built="+window.ProbeBodyMenuBuilt);
            CheckMenuSkinBeforeOpen(window);
            SourceEditor editor=window.ProbeBodyEditor;
            Check("the TextArea keeps no stock menu",editor.TextArea.ContextMenu==null,"menu="+(editor.TextArea.ContextMenu==null?"none":"set"));
            Check("a right press on the body belongs to the body menu",window.ProbePressOnBody(true)&&!window.ProbePressOnBody(false),"body="+window.ProbePressOnBody(true)+", window="+window.ProbePressOnBody(false));
            Locate(window);
            Check("fixture offsets found",bodyAt>0&&alphaAt>bodyAt&&betaAt>alphaAt&&nextAt>betaAt&&emptyAt>nextAt&&betaLine==alphaLine+1,"body="+bodyAt+", alpha="+alphaAt+", beta="+betaAt+", next="+nextAt+", empty="+emptyAt+", lines="+alphaLine+"/"+betaLine);

            window.SetMode(true);Pump(window);
            for(int pass2=0;pass2<2;pass2++){
                bool live=pass2==1;
                window.ProbeBodyLive(live);Pump(window);
                EditChecks(window,live?"live edit":"basic edit");
            }
            window.ProbeBodyLive(!oldHide);Pump(window);
            ReadChecks(window);
            RawChecks(window);
            Check("one menu serves every open",Object.ReferenceEquals(window.ProbeBodyOpen(true),window.ProbeBodyOpen(true))&&Object.ReferenceEquals(window.ProbeBodyOpen(true),window.ProbeBodyMenu),"same instance");
            DrawnChecks(window,folder);
            ReleaseChecks(window);
            window.ProbeBodyLive(!oldHide);Pump(window);
            TableMenuChecks(window,folder);

            window.ProbeBodyLoad(txtFile);Pump(window);
            Locate(window);
            Check("TXT fixture offsets found",bodyAt>0&&alphaAt>bodyAt&&betaAt>alphaAt&&nextAt>betaAt&&emptyAt>nextAt,"body="+bodyAt+", alpha="+alphaAt+", next="+nextAt);
            TextChecks(window);
            EndChecks(window,folder);
        }catch(Exception ex){exit=1;all=false;report.Append("FAIL probe exception: ").Append(ex).Append('\n');}
        finally{
            if(window!=null){try{window.ProbeBodyLive(!oldHide);}catch(Exception){}try{window.Close();}catch(Exception){}}
        }
        Note("probe time "+total.ElapsedMilliseconds+" ms");
        report.Append("\n").Append(all?"RESULT PASS":"RESULT FAIL").Append('\n');
        string text=report.ToString();
        File.WriteAllText(Path.Combine(folder,"body-menu-probe.txt"),text,new UTF8Encoding(false));
        File.WriteAllText(all&&exit==0?pass:fail,text,new UTF8Encoding(false));
        return all&&exit==0?0:1;
    }

    static void CheckMenuSkinBeforeOpen(MainWindow window){
        bool oldDark=window.ProbeMenuIsDark;
        try{
            window.ProbeMenuDark(true);
            ContextMenu body=window.ProbeBodyPrepare(0),tabs=window.ProbePrepareTabMenu();
            Check("body menu is dark before popup opens",HasDarkMenuSkin(body),"");
            Check("tab menu is dark before popup opens",HasDarkMenuSkin(tabs),"");
            window.ProbeMenuDark(false);
            Check("body menu restores system skin before popup opens",HasSystemMenuSkin(window.ProbeBodyPrepare(0)),"");
            Check("tab menu restores system skin before popup opens",HasSystemMenuSkin(window.ProbePrepareTabMenu()),"");
        }finally{window.ProbeClearMenus();window.ProbeMenuDark(oldDark);}
    }
    static bool HasDarkMenuSkin(ContextMenu menu){
        return !menu.IsOpen&&Object.ReferenceEquals(menu.Template,Ui.DarkMenuTemplate())&&Object.ReferenceEquals(((MenuItem)menu.Items[0]).Style,Ui.DarkSubMenuItemStyle());
    }
    static bool HasSystemMenuSkin(ContextMenu menu){
        return !menu.IsOpen&&!Object.ReferenceEquals(menu.Template,Ui.DarkMenuTemplate())&&!Object.ReferenceEquals(((MenuItem)menu.Items[0]).Style,Ui.DarkSubMenuItemStyle());
    }

    // Offsets and line numbers are read from the loaded document, not from the fixture constant.
    static int bodyAt,alphaAt,betaAt,nextAt,emptyAt,blankAt,alphaLine,betaLine;
    static void Locate(MainWindow window){
        var document=window.ProbeBodyEditor.Document;string text=document.Text;
        bodyAt=text.IndexOf("본문 문단",StringComparison.Ordinal);alphaAt=text.IndexOf("alpha",StringComparison.Ordinal);betaAt=text.IndexOf("beta",StringComparison.Ordinal);nextAt=text.IndexOf("다음 문단",StringComparison.Ordinal);
        int secondFence=nextAt<0?-1:text.IndexOf("```text",nextAt,StringComparison.Ordinal);
        emptyAt=secondFence<0?-1:secondFence+1;
        int thirdFence=secondFence<0?-1:text.IndexOf("```text",secondFence+1,StringComparison.Ordinal);
        blankAt=thirdFence<0?-1:thirdFence+1;
        alphaLine=alphaAt<0?0:document.GetLineByOffset(alphaAt).LineNumber;betaLine=betaAt<0?0:document.GetLineByOffset(betaAt).LineNumber;
    }
    static void EditChecks(MainWindow window,string tag){
        SourceEditor editor=window.ProbeBodyEditor;
        string copied=null;
        // outside a selection: the caret moves to the pressed place
        editor.Select(bodyAt,0);Pump(window);
        bool moved=window.ProbeBodyPressAt(nextAt);
        Check(tag+": a right press outside the selection moves the caret",moved&&editor.CaretIndex==nextAt&&editor.SelectionLength==0,Where(editor)+", wanted "+nextAt);
        Menu(window,tag+": no selection, no fence",false,"HDDDEEEH");
        // inside a selection: the selection stays
        editor.Select(bodyAt,4);Pump(window);
        window.ProbeBodyPressAt(bodyAt+2);
        Check(tag+": a right press inside the selection keeps it",editor.SelectionStart==bodyAt&&editor.SelectionLength==4,Where(editor));
        Menu(window,tag+": selection, no fence",false,"HEEEEEEE");
        // outside it again: the selection goes, the caret moves
        window.ProbeBodyPressAt(nextAt);
        Check(tag+": a right press outside a selection clears it",editor.SelectionLength==0&&editor.CaretIndex==nextAt,Where(editor)+", wanted "+nextAt);
        Menu(window,tag+": the link item leaves with the selection",false,"HDDDEEEH");
        // a rectangle selection: only its rows count as inside
        // The rectangle's edges are visual columns of the rows' laid-out lines, so both rows are revealed and measured first
        // (a selection over them keeps their layout stable), as LivePreviewProbe does.
        editor.Select(alphaAt,betaAt+4-alphaAt);Pump(window);
        editor.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(alphaLine,2),new ICSharpCode.AvalonEdit.TextViewPosition(betaLine,4));
        int rectImmediate=editor.SelectionLength;string rectSegments=RectSegments(editor);Pump(window);
        int rectLength=editor.SelectionLength;
        Check(tag+": the rectangle selection is established",editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection&&rectLength>0,"type="+editor.TextArea.Selection.GetType().Name+", length right after="+rectImmediate+", after idle="+rectLength+", segments="+rectSegments);
        window.ProbeBodyPressAt(betaAt+2);
        Check(tag+": a press inside a rectangle row keeps the rectangle",editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection&&editor.SelectionLength==rectLength&&rectLength>0,Where(editor)+", length before="+rectLength);
        window.ProbeBodyPressAt(alphaAt+4);
        Check(tag+": a press between rectangle rows moves the caret",editor.SelectionLength==0&&editor.CaretIndex==alphaAt+4,Where(editor)+", wanted "+(alphaAt+4));
        // a fence: 코드 복사 leads the menu
        editor.Select(bodyAt,0);Pump(window);
        window.ProbeBodyPressAt(alphaAt);
        Check(tag+": a right press in a fence puts the caret there",editor.CaretIndex==alphaAt,Where(editor)+", wanted "+alphaAt);
        ContextMenu menu=window.ProbeBodyOpen(false);
        var first=menu==null||menu.Items.Count==0?null:menu.Items[0] as MenuItem;
        Check(tag+": 코드 복사 is the first item inside a fence",first!=null&&Object.ReferenceEquals(first,window.ProbeBodyItems()[0])&&first.Visibility==Visibility.Visible&&first.IsEnabled&&(first.Header as string)==window.ProbeBodyT("코드 복사"),"header="+(first==null?"-":Convert.ToString(first.Header)));
        Check(tag+": a separator follows 코드 복사",menu!=null&&menu.Items.Count>1&&menu.Items[1] is Separator&&((Separator)menu.Items[1]).Visibility==Visibility.Visible,"items="+(menu==null?0:menu.Items.Count));
        Check(tag+": fence, no selection",State(window)=="EDDDEEEH"&&SeparatorsTidy(window),"state="+State(window));
        try{
            MainWindow.LiveCodeCopyHook=delegate(string value){copied=value;};
            if(first!=null)first.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }finally{MainWindow.LiveCodeCopyHook=null;}
        Check(tag+": 코드 복사 copies the body without the fences",copied!=null&&copied.Replace("\r\n","\n")=="alpha\nbeta","copied="+(copied==null?"-":copied.Replace("\n","\\n")));
        // r4 #3: text lands above the fence after the menu opened (a late IME commit): the anchors keep the range on the body
        {
            var anchorMenu=window.ProbeBodyPrepare(alphaAt);
            var anchorItem=anchorMenu==null||anchorMenu.Items.Count==0?null:anchorMenu.Items[0] as MenuItem;
            string anchorCopied=null;
            editor.Document.Insert(0,"ZZZ\n");
            try{
                MainWindow.LiveCodeCopyHook=delegate(string value){anchorCopied=value;};
                if(anchorItem!=null)anchorItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }finally{MainWindow.LiveCodeCopyHook=null;}
            editor.Document.Remove(0,4);
            Pump(window);
            Check(tag+": 코드 복사 after text landed above the fence still copies the body",anchorCopied!=null&&anchorCopied.Replace("\r\n","\n")=="alpha\nbeta","copied="+(anchorCopied==null?"-":anchorCopied.Replace("\n","\\n")));
        }
        // r5: text typed exactly at the body's start and end offsets belongs to the body (start anchor stays before it, end anchor moves after it)
        {
            var edgeMenu=window.ProbeBodyPrepare(alphaAt);
            var edgeItem=edgeMenu==null||edgeMenu.Items.Count==0?null:edgeMenu.Items[0] as MenuItem;
            string edgeCopied=null;
            int edgeEnd=betaAt+4;
            editor.Document.Insert(edgeEnd,"R");
            editor.Document.Insert(alphaAt,"Q");
            try{
                MainWindow.LiveCodeCopyHook=delegate(string value){edgeCopied=value;};
                if(edgeItem!=null)edgeItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }finally{MainWindow.LiveCodeCopyHook=null;}
            editor.Document.Remove(edgeEnd+1,1);
            editor.Document.Remove(alphaAt,1);
            Pump(window);
            Check(tag+": 코드 복사 includes text inserted exactly at the body's start and end",edgeCopied!=null&&edgeCopied.Replace("\r\n","\n")=="Qalpha\nbetaR","copied="+(edgeCopied==null?"-":edgeCopied.Replace("\n","\\n")));
        }
        editor.Select(alphaAt,5);Pump(window);
        window.ProbeBodyPressAt(alphaAt+2);
        Check(tag+": a selection inside a fence stays",editor.SelectionStart==alphaAt&&editor.SelectionLength==5,Where(editor));
        Menu(window,tag+": fence, selection",false,"EEEEEEEE");
        // an empty fence shows the item, disabled
        Menu(window,tag+": keyboard open, fence, selection",true,"EEEEEEEE");
        /* the lookup offset is passed directly: in the basic view a hidden fence line is not a place the caret can rest */
        editor.Select(nextAt,0);Pump(window);
        ContextMenu emptyMenu=window.ProbeBodyPrepare(emptyAt);
        copied=null;
        try{
            MainWindow.LiveCodeCopyHook=delegate(string value){copied=value;};
            if(emptyMenu!=null)((MenuItem)emptyMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }finally{MainWindow.LiveCodeCopyHook=null;}
        Check(tag+": an empty fence shows 코드 복사 disabled",State(window)=="DDDDEEEH"&&copied==null,"state="+State(window)+", copied="+(copied==null?"-":"text"));
        window.ProbeBodyPrepare(blankAt);
        Check(tag+": a fence holding only blank lines shows 코드 복사 disabled",blankAt>emptyAt&&State(window)=="DDDDEEEH"&&window.LiveCodeBodyProbe(blankAt)=="","state="+State(window)+", body="+window.LiveCodeBodyProbe(blankAt));
        // the keyboard path never moves the caret and looks the fence up at the caret
        editor.Select(alphaAt,0);Pump(window);
        Menu(window,tag+": keyboard open in a fence",true,"EDDDEEEH");
        Check(tag+": keyboard open keeps the caret",editor.CaretIndex==alphaAt&&editor.SelectionLength==0,Where(editor));
        editor.Select(nextAt,0);Pump(window);
        Menu(window,tag+": keyboard open outside a fence",true,"HDDDEEEH");
        editor.Select(bodyAt,4);Pump(window);
        Menu(window,tag+": keyboard open keeps a selection",true,"HEEEEEEE");
        Check(tag+": keyboard open keeps the selection",editor.SelectionStart==bodyAt&&editor.SelectionLength==4,Where(editor));
        ImeChecks(window,tag);
    }
    // A right press during a composition (review 2.6.1 r3): the caret stays until the composition lands, then moves to the
    // pressed place, shifted by the text that landed before it. The offscreen run has no IME, so the composition is the
    // simulated one (SimulateImeComposition); the 500 ms release of a composition that never delivers stands for the
    // commit, and the "committed" text is inserted by hand at the caret in between. The document is restored afterwards.
    static void ImeChecks(MainWindow window,string tag){
        SourceEditor editor=window.ProbeBodyEditor;
        TextDocument document=editor.Document;
        string before=document.Text;
        editor.Select(bodyAt,0);Pump(window);
        try{
            editor.SimulateImeComposition();
            bool pressed=window.ProbeBodyPressAt(nextAt);
            Check(tag+": a press during a composition does not move the caret at once",pressed&&editor.CaretIndex==bodyAt,Where(editor)+", wanted "+bodyAt);
            document.Insert(bodyAt,"XY");
            bool moved=WaitFor(window,delegate{return editor.CaretIndex==nextAt+2;},3000);
            Check(tag+": the press moves the caret after the composition landed, past the committed text",moved&&editor.SelectionLength==0,Where(editor)+", wanted "+(nextAt+2));
        }finally{editor.ResetCompositionSimulation();}
        if(document.Text!=before){document.Remove(bodyAt,2);}
        editor.Select(bodyAt,0);Pump(window);
        Check(tag+": the composition check left the text as it was",document.Text==before,"length "+before.Length+" -> "+document.TextLength);
    }

    static void ReadChecks(MainWindow window){
        SourceEditor editor=window.ProbeBodyEditor;
        window.SetMode(false);Pump(window);
        editor.Select(bodyAt,0);Pump(window);
        window.ProbeBodyPressAt(nextAt);
        Menu(window,"reading: no selection",false,"HHDDHHEH");
        editor.Select(bodyAt,4);Pump(window);
        window.ProbeBodyPressAt(bodyAt+2);
        Check("reading: a right press inside the selection keeps it",editor.SelectionStart==bodyAt&&editor.SelectionLength==4,Where(editor));
        Menu(window,"reading: selection (copy, plain copy, select all only)",false,"HHEEHHEH");
        window.ProbeBodyPressAt(alphaAt);
        Check("reading: a right press outside the selection moves the caret",editor.SelectionLength==0&&editor.CaretIndex==alphaAt,Where(editor)+", wanted "+alphaAt);
        Menu(window,"reading: fence, no selection",false,"EHDDHHEH");
        editor.Select(alphaAt,5);Pump(window);
        Menu(window,"reading: fence, selection",true,"EHEEHHEH");
        window.SetMode(true);Pump(window);
    }

    static void RawChecks(MainWindow window){
        SourceEditor editor=window.ProbeBodyEditor;
        window.SetMode(true);window.ProbeBodyRaw(true);Pump(window);
        editor.Select(bodyAt,0);Pump(window);
        window.ProbeBodyPressAt(alphaAt);
        Check("raw: a right press moves the caret",editor.CaretIndex==alphaAt&&editor.SelectionLength==0,Where(editor)+", wanted "+alphaAt);
        Menu(window,"raw: fence, no selection",false,"EDDDEEEH");
        editor.Select(alphaAt,5);Pump(window);
        Menu(window,"raw: fence, selection",true,"EEEEEEEE");
        editor.Select(bodyAt,4);Pump(window);
        Menu(window,"raw: outside a fence, selection",true,"HEEEEEEE");
        window.ProbeBodyRaw(false);Pump(window);
    }

    /* Drawn pictures (review 2.6.1 r1, Neon 3 / Sol 1): a right press on a rendered one-line HTML table, one-line and
       multi-line $$, and Live's [TOC] box leaves the caret off it and the picture drawn, in both edit views; with a word
       selected elsewhere the press drops it (as any press outside a selection does) while the caret stays off the
       picture, the open offers nothing that acts on the old caret (cut, copy, paste, link), and no text changes. */
    const string Drawn="# 제목\n\n선택 문단 단어.\n\n<table><tr><td>a</td><td>b</td></tr></table>\n\n$$ x^2 + y^2 $$\n\n$$\na+b\n$$\n\n[TOC]\n\n끝 문단.\n\n```text\ncode\n```\n";
    const int DrawnPara=3,DrawnTable=5,DrawnOne=7,DrawnBlock=9,DrawnToc=13,DrawnCode=18;
    static string LineText(TextDocument document,int number){return number<1||number>document.LineCount?"":document.GetText(document.GetLineByNumber(number));}
    static bool WaitFor(MainWindow window,Func<bool> condition,int milliseconds){
        var watch=Stopwatch.StartNew();
        while(true){
            Pump(window);
            if(condition())return true;
            if(watch.ElapsedMilliseconds>=milliseconds)return false;
            System.Threading.Thread.Sleep(10);
        }
    }
    // The visual line that starts on line number holds the picture: the HTML table, a display formula, or the whole-line [TOC] box.
    static bool Pictured(MainWindow window,int number){
        var editor=window.ProbeBodyEditor;
        if(number<1||number>editor.Document.LineCount)return false;
        ICSharpCode.AvalonEdit.Rendering.VisualLine visual=editor.TextArea.TextView.GetVisualLine(number);
        if(visual==null||visual.FirstDocumentLine.LineNumber!=number)return false;
        foreach(ICSharpCode.AvalonEdit.Rendering.VisualLineElement element in visual.Elements){
            if(element is HtmlTableElement)return true;
            var math=element as MathElement;
            if(math!=null&&math.Display)return true;
            var toc=element as MarkdownLivePreview.TocElement;
            if(toc!=null&&toc.WholeLine)return true;
        }
        return false;
    }
    static void DrawnChecks(MainWindow window,string folder){
        string file=Path.Combine(folder,"body-menu-drawn.md");
        File.WriteAllText(file,Drawn,new UTF8Encoding(false));
        window.ProbeBodyLoad(file);Pump(window);
        window.SetMode(true);Pump(window);
        SourceEditor editor=window.ProbeBodyEditor;
        TextDocument document=editor.Document;
        bool lines=LineText(document,DrawnPara).StartsWith("선택",StringComparison.Ordinal)&&LineText(document,DrawnTable).StartsWith("<table>",StringComparison.Ordinal)
            &&LineText(document,DrawnOne).StartsWith("$$ x",StringComparison.Ordinal)&&LineText(document,DrawnBlock)=="$$"&&LineText(document,DrawnToc)=="[TOC]"&&LineText(document,DrawnCode)=="code";
        Check("drawn fixture lines found",lines,"lines="+document.LineCount);
        if(!lines)return;
        int paraAt=document.GetLineByNumber(DrawnPara).Offset;
        int wordAt=paraAt+LineText(document,DrawnPara).IndexOf("단어",StringComparison.Ordinal);
        string before=document.Text;
        for(int pass=0;pass<2;pass++){
            bool live=pass==1;string tag=live?"live edit":"basic edit";
            window.ProbeBodyLive(live);Pump(window);
            int[] targets=live?new[]{DrawnTable,DrawnOne,DrawnBlock,DrawnToc}:new[]{DrawnTable,DrawnOne,DrawnBlock};
            string[] names=live?new[]{"one-line HTML table","one-line $$","multi-line $$","[TOC]"}:new[]{"one-line HTML table","one-line $$","multi-line $$"};
            for(int i=0;i<targets.Length;i++){
                int number=targets[i];string name=names[i];
                editor.Select(paraAt,0);
                bool shown=WaitFor(window,delegate{return Pictured(window,number);},3000);
                bool pressed=window.ProbeBodyPressLine(number);
                Pump(window);
                Check(tag+": a right press on a drawn "+name+" keeps the caret off it and the picture drawn",shown&&pressed&&editor.CaretIndex==paraAt&&editor.SelectionLength==0&&Pictured(window,number),
                    "drawn before="+shown+", pressed="+pressed+", "+Where(editor)+", wanted "+paraAt+", drawn after="+Pictured(window,number));
                Menu(window,tag+": the open on a drawn "+name+" offers no cut, copy, paste or link",false,"HDDDDDEH");
                // a word selected elsewhere: a press outside it drops it (collapsed at the caret, off the picture), and
                // nothing in the open acts on it
                editor.Select(wordAt,2);Pump(window);
                WaitFor(window,delegate{return Pictured(window,number);},3000);
                pressed=window.ProbeBodyPressLine(number);
                Pump(window);
                Check(tag+": a press on a drawn "+name+" drops a selection elsewhere and leaves the caret there",pressed&&editor.SelectionLength==0&&editor.CaretIndex==wordAt+2&&Pictured(window,number),Where(editor)+", wanted caret "+(wordAt+2)+", drawn="+Pictured(window,number));
                Menu(window,tag+": selection elsewhere, drawn "+name+": cut, copy, paste and link are off",false,"HDDDDDEH");
            }
            // the picture state belongs to that one open: the keyboard open on the same selection offers it again
            editor.Select(wordAt,2);Pump(window);
            Menu(window,tag+": a keyboard open afterwards acts on the selection",true,"HEEEEEEE");
        }
        Check("drawn: no text changed",document.Text==before,"length "+before.Length+" -> "+document.TextLength);
        // reading view: the copy items follow the same rule
        window.SetMode(false);Pump(window);
        editor.Select(wordAt,2);Pump(window);
        bool readShown=WaitFor(window,delegate{return Pictured(window,DrawnBlock);},3000);
        window.ProbeBodyPressLine(DrawnBlock);Pump(window);
        Check("reading: a press on a drawn formula drops a selection elsewhere",readShown&&editor.SelectionLength==0&&editor.CaretIndex==wordAt+2&&Pictured(window,DrawnBlock),Where(editor));
        Menu(window,"reading: selection elsewhere, drawn formula: copy items off",false,"HHDDHHEH");
        window.SetMode(true);Pump(window);
    }
    // The menu's target lives for one open (Sol 6): closing the popup drops the editor and the fenced block's document;
    // an open that starts before the deferred release keeps its own. The popup is never shown: Closed is raised directly.
    static void ReleaseChecks(MainWindow window){
        SourceEditor editor=window.ProbeBodyEditor;
        TextDocument document=editor.Document;
        if(document.LineCount<DrawnCode){Check("release fixture",false,"lines="+document.LineCount);return;}
        int codeAt=document.GetLineByNumber(DrawnCode).Offset;
        ContextMenu menu=window.ProbeBodyPrepare(codeAt);
        menu.PlacementTarget=editor;
        bool held=Object.ReferenceEquals(window.ProbeBodyCodeDocument,document)&&Object.ReferenceEquals(window.ProbeBodyMenuTarget,editor);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,menu));
        Pump(window);
        Check("after the menu closes it holds no document or editor",held&&window.ProbeBodyCodeDocument==null&&window.ProbeBodyMenuTarget==null&&menu.PlacementTarget==null,
            "held="+held+", document="+(window.ProbeBodyCodeDocument==null?"null":"kept")+", editor="+(window.ProbeBodyMenuTarget==null?"null":"kept")+", placement="+(menu.PlacementTarget==null?"null":"kept"));
        // a close followed at once by the next open: the late release leaves the new open alone
        window.ProbeBodyPrepare(codeAt);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,menu));
        window.ProbeBodyPrepare(codeAt);
        Pump(window);
        Check("a release that arrives after the next open keeps that open's target",Object.ReferenceEquals(window.ProbeBodyCodeDocument,document)&&Object.ReferenceEquals(window.ProbeBodyMenuTarget,editor),
            "document="+(window.ProbeBodyCodeDocument==null?"null":"kept")+", editor="+(window.ProbeBodyMenuTarget==null?"null":"kept"));
        string copied=null;
        try{
            MainWindow.LiveCodeCopyHook=delegate(string value){copied=value;};
            window.ProbeBodyItems()[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }finally{MainWindow.LiveCodeCopyHook=null;}
        Check("코드 복사 still works on that open, then lets the document go",copied=="code"&&window.ProbeBodyCodeDocument==null,"copied="+(copied==null?"-":copied)+", document="+(window.ProbeBodyCodeDocument==null?"null":"kept"));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,menu));
        Pump(window);
        Check("the last close releases it too",window.ProbeBodyCodeDocument==null&&window.ProbeBodyMenuTarget==null,"");
        // the host's release for a surface going away: another editor leaves the target alone, the menu's own clears it
        window.ProbeBodyPrepare(codeAt);
        menu.PlacementTarget=editor;
        window.ProbeBodyClearReferences(new SourceEditor());
        bool kept=Object.ReferenceEquals(window.ProbeBodyCodeDocument,document)&&Object.ReferenceEquals(window.ProbeBodyMenuTarget,editor)&&Object.ReferenceEquals(menu.PlacementTarget,editor);
        window.ProbeBodyClearReferences(editor);
        Check("a closing tab's editor releases the menu's references, another editor does not",kept&&window.ProbeBodyCodeDocument==null&&window.ProbeBodyMenuTarget==null&&menu.PlacementTarget==null,
            "kept for another="+kept+", document="+(window.ProbeBodyCodeDocument==null?"null":"kept")+", placement="+(menu.PlacementTarget==null?"null":"kept"));
    }

    /* A press in blank space after a line's end (review 2.6.1 r2, Sol 1): the hit-test answers the line-end offset there,
       which is the selection's end when the selection ends at a line end, but the press is outside the drawn highlight, so
       the selection goes (nothing left for Paste / Cut to act on). A press on the highlight, the right part of the last
       selected glyph included, keeps it; a rectangle selection keeps its rows only. TXT without a final newline. */
    const string EndText="첫 줄 텍스트\n둘째 줄 마지막 글자";
    static void EndChecks(MainWindow window,string folder){
        string file=Path.Combine(folder,"body-menu-end.txt");
        File.WriteAllText(file,EndText,new UTF8Encoding(false));
        window.ProbeBodyLoad(file);Pump(window);
        window.SetMode(true);Pump(window);
        SourceEditor editor=window.ProbeBodyEditor;
        TextDocument document=editor.Document;
        int length=document.TextLength;
        int firstEnd=document.LineCount>0?document.GetLineByNumber(1).EndOffset:0;
        int lastStart=document.LineCount>1?document.GetLineByNumber(2).Offset:0;
        int wordAt=document.Text.IndexOf("텍스트",StringComparison.Ordinal);
        bool found=document.LineCount==2&&length==EndText.Length&&wordAt>0&&wordAt+3==firstEnd&&lastStart>firstEnd;
        Check("end fixture loaded (no final newline)",found,"lines="+document.LineCount+", length="+length+", firstEnd="+firstEnd+", word="+wordAt);
        if(!found)return;
        // Ctrl+A, then a press far right of the last line (the line end is the selection end)
        editor.SelectAll();Pump(window);
        Check("Ctrl+A selects the whole text",editor.SelectionStart==0&&editor.SelectionLength==length,Where(editor));
        bool pressed=window.ProbeBodyPressRightOf(length);
        Check("TXT: a press far right of the last line after Ctrl+A clears the selection and puts the caret at the line end",pressed&&editor.SelectionLength==0&&editor.CaretIndex==length,Where(editor)+", wanted caret "+length);
        Menu(window,"TXT: after that press, cut and copy are off and paste has nothing selected to replace",false,"HDDDEEEH");
        Check("TXT: the text is untouched and nothing is selected for Paste to replace",editor.SelectionLength==0&&document.TextLength==length,Where(editor)+", length "+length+" -> "+document.TextLength);
        // below the last line
        editor.SelectAll();Pump(window);
        pressed=window.ProbeBodyPressBelow(length);
        Check("TXT: a press below the last line after Ctrl+A clears the selection (caret at the document end)",pressed&&editor.SelectionLength==0&&editor.CaretIndex==length,Where(editor)+", wanted caret "+length);
        // far right of the first row, with everything selected: that row's highlight ends at the line break, the press is past it
        editor.SelectAll();Pump(window);
        pressed=window.ProbeBodyPressRightOf(0);
        Check("TXT: a press far right of the first row after Ctrl+A clears the selection",pressed&&editor.SelectionLength==0&&editor.CaretIndex==firstEnd,Where(editor)+", wanted caret "+firstEnd);
        // inside the highlight and on the right part of the last glyph
        editor.SelectAll();Pump(window);
        window.ProbeBodyPressAt(2);
        Check("TXT: a press on the highlighted text keeps the Ctrl+A selection",editor.SelectionStart==0&&editor.SelectionLength==length,Where(editor));
        Menu(window,"TXT: Ctrl+A selection kept: cut and copy on",false,"HEEEEEEH");
        window.ProbeBodyPressLeftOf(length,2);
        Check("TXT: a press on the right half of the last selected glyph keeps the selection",editor.SelectionStart==0&&editor.SelectionLength==length,Where(editor));
        // a word selected at the end of a line
        editor.Select(wordAt,3);Pump(window);
        pressed=window.ProbeBodyPressRightOf(firstEnd);
        Check("TXT: a press far right of a word selected at a line end clears the selection and puts the caret at the line end",pressed&&editor.SelectionLength==0&&editor.CaretIndex==firstEnd,Where(editor)+", wanted caret "+firstEnd);
        editor.Select(wordAt,3);Pump(window);
        window.ProbeBodyPressLeftOf(firstEnd,2);
        Check("TXT: a press on the right half of the word's last glyph keeps the selection",editor.SelectionStart==wordAt&&editor.SelectionLength==3,Where(editor));
        window.ProbeBodyPressAt(wordAt+1);
        Check("TXT: a press inside the word keeps the selection",editor.SelectionStart==wordAt&&editor.SelectionLength==3,Where(editor));
        // a rectangle selection over both rows (columns 2-4): its rows are inside, blank space right of them is not
        editor.Select(0,length);Pump(window);
        editor.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(1,2),new ICSharpCode.AvalonEdit.TextViewPosition(2,4));
        Pump(window);
        int rectLength=editor.SelectionLength;
        Check("TXT: the rectangle selection is established",editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection&&rectLength>0,"type="+editor.TextArea.Selection.GetType().Name+", length="+rectLength+", segments="+RectSegments(editor));
        window.ProbeBodyPressAt(lastStart+2);
        Check("TXT: a press inside a rectangle row keeps the rectangle",editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection&&editor.SelectionLength==rectLength&&rectLength>0,Where(editor)+", length before="+rectLength);
        window.ProbeBodyPressRightOf(lastStart+2);
        Check("TXT: a press far right of a rectangle row clears the rectangle",editor.SelectionLength==0&&!(editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection),Where(editor)+", type="+editor.TextArea.Selection.GetType().Name);
        editor.Select(0,0);Pump(window);
    }

    static void TextChecks(MainWindow window){
        SourceEditor editor=window.ProbeBodyEditor;
        window.SetMode(true);Pump(window);
        editor.Select(bodyAt,0);Pump(window);
        window.ProbeBodyPressAt(alphaAt);
        Check("TXT: a right press moves the caret",editor.CaretIndex==alphaAt&&editor.SelectionLength==0,Where(editor)+", wanted "+alphaAt);
        Menu(window,"TXT edit: no selection, no code item inside what looks like a fence",false,"HDDDEEEH");
        editor.Select(bodyAt,4);Pump(window);
        Menu(window,"TXT edit: selection, no link item",true,"HEEEEEEH");
        window.SetMode(false);Pump(window);
        editor.Select(bodyAt,4);Pump(window);
        Menu(window,"TXT reading: copy items and select all",true,"HHEEHHEH");
        window.SetMode(true);Pump(window);
    }

    static void TableMenuChecks(MainWindow window,string folder){
        string tableFile=Path.Combine(folder,"body-menu-table-probe.md");
        const string tableText="앞 문단.\n\n| A | B | C |\n| --- | --- | --- |\n| r1 | r2 | r3 |\n| s1 | s2 | s3 |\n";
        File.WriteAllText(tableFile,tableText,new UTF8Encoding(false));
        window.ProbeBodyLoad(tableFile);Pump(window);
        window.SetMode(true);window.ProbeBodyLive(true);Pump(window);
        SourceEditor editor=window.ProbeBodyEditor;
        string doc=editor.Document.Text;
        int paraAt=doc.IndexOf("문단",StringComparison.Ordinal);
        int headA=doc.IndexOf("| A",StringComparison.Ordinal)+2;
        int cellR2=doc.IndexOf("r2",StringComparison.Ordinal);
        int cellS3=doc.IndexOf("s3",StringComparison.Ordinal);
        editor.Select(paraAt,0);Pump(window);
        window.ProbeBodyOpen(true);
        Check("F4 outside table hides table move items",TableState(window)=="HHHH"&&SeparatorsTidy(window),"table="+TableState(window));
        editor.Select(headA,0);Pump(window);
        window.ProbeBodyOpen(true);
        Check("F4 header col 0 enables only column right",TableState(window)=="DEDD"&&SeparatorsTidy(window),"table="+TableState(window));
        editor.Select(cellR2,0);Pump(window);
        window.ProbeBodyOpen(true);
        Check("F4 first body row middle col enables left, right, down",TableState(window)=="EEDE"&&SeparatorsTidy(window),"table="+TableState(window));
        editor.Select(cellS3,0);Pump(window);
        window.ProbeBodyOpen(true);
        Check("F4 last body row last col enables left and up",TableState(window)=="EDED"&&SeparatorsTidy(window),"table="+TableState(window));
        // Selection spans across col 0..col 1 with caret at col 0; right-click inside selection on col 1 moves col 1 left.
        int cellR1=doc.IndexOf("r1",StringComparison.Ordinal);
        editor.Select(cellR1,(cellR2+2)-cellR1);Pump(window);
        editor.TextArea.Caret.Offset=cellR1;
        window.ProbeBodyPrepare(cellR2);
        Check("F4 right-click offset inside selection targets clicked cell rather than caret",TableState(window)=="EEDE"&&SeparatorsTidy(window),"table="+TableState(window));
        window.ProbeBodyTableItems()[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Pump(window);
        string after=editor.Document.Text;
        Check("F4 clicking move column left swaps clicked column 1 with column 0",after.IndexOf("| B | A | C |",StringComparison.Ordinal)>=0&&after.IndexOf("| r2 | r1 | r3 |",StringComparison.Ordinal)>=0,"after="+after.Replace("\r","\\r").Replace("\n","\\n"));
        window.ProbeBodyRaw(true);Pump(window);
        SourceEditor rawEditor=window.ProbeBodyEditor;
        window.ProbeBodyPrepare(rawEditor.Document.Text.IndexOf("r2",StringComparison.Ordinal));
        Check("B23 Source View right-click inside a table hides table move items",TableState(window)=="HHHH"&&SeparatorsTidy(window),"table="+TableState(window));
        window.ProbeBodyRaw(false);Pump(window);
        window.ProbeBodyLive(true);Pump(window);
        window.ProbeBodyPrepare(window.ProbeBodyEditor.Document.Text.IndexOf("r2",StringComparison.Ordinal));
        Check("B23 live right-click inside a table still shows table move items",TableState(window)=="DEDE"&&SeparatorsTidy(window),"table="+TableState(window));
        // Reading mode hides table move items
        window.SetMode(false);Pump(window);
        window.ProbeBodyPrepare(editor.Document.Text.IndexOf("r2",StringComparison.Ordinal));
        Check("F4 reading mode hides table move items",TableState(window)=="HHHH"&&SeparatorsTidy(window),"table="+TableState(window));
        window.SetMode(true);Pump(window);
    }
}
}
