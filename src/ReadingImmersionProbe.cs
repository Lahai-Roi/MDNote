using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
namespace MDNote {
public partial class MainWindow {
    internal static int RunReadingImmersionProbe(string dir){return ReadingImmersionProbe.Run(dir);}
}
internal sealed class ImmersionChromeSnapshot {
    internal Visibility TopBar,Tabs,Ribbon,TableTools,Status,OutlineHost,OutlineGrip,Search,Gutter;internal bool OutlineOpen;
    internal double GutterLeft,PaddingLeft,PaddingRight,SourceMarginLeft,AreaWidth;
}
// --reading-immersion-probe <dir>: 보기 > 몰입형 읽기 모드 (ReadingImmersion.cs), off screen, no clipboard,
// no real keys (synthesized PreviewKeyDown on the window, the ShortcutModifiersProbe / KeyboardCommandFocus
// seams). a) enter/exit restores state, bounds, style, chrome and the outline panel; b) the placement
// saved and lent while immersed is the pre-immersion one; c) the centred column and the gutter beside it;
// d) Space / Shift+Space page a reading view by the viewport minus ~1.5 lines, from the view, not the
// caret; Space while editing is left to text input; e) Esc: the find bar first, then immersion; f) the
// chrome stays hidden through Ctrl+E and the outline toggle. Basic and live views (MD) and TXT.
// Review r1: g) the size / colour F-key functions open nothing on the collapsed ribbon and Esc still ends
// the mode; h) 타자기 모드 keeps a scrolled reading view across enter and exit; i) synthetic Ctrl+Alt+A/R
// does not trigger a replace, but Alt+R and Ctrl+Alt+Enter do; j) a non-Korean composition in the find box keeps
// Esc, a Korean one closes the bar (a synthesized key cannot be Key.ImeProcessed: the composition is the
// field's recorded syllable, the IME-claimed key is asked of FindFieldOwnsEscape directly).
// Review r2: k) the bar left open and a Japanese/Chinese reading composing in the body keeps Esc, a Korean
// one closes the bar with one Esc (pre-2.6.1); without one Esc closes the bar; immersed, the composition
// holds the mode too.
static class ReadingImmersionProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Rect Monitor=new Rect(-25000,-21000,1700,1050);
    static StringBuilder report;static bool all;static string progressPath;
    internal static int Run(string outDir){
        string dir;try{dir=Path.GetFullPath(outDir);}catch(Exception){dir=outDir;}
        Directory.CreateDirectory(dir);
        string passPath=Path.Combine(dir,"reading-immersion-PASS.txt"),failPath=Path.Combine(dir,"reading-immersion-FAIL.txt"),textPath=Path.Combine(dir,"reading-immersion-probe.txt");
        RemoveFile(passPath);RemoveFile(failPath);progressPath=Path.Combine(dir,"reading-immersion-progress.txt");RemoveFile(progressPath);
        report=new StringBuilder();all=true;
        report.Append("# ReadingImmersionProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o",System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var previousContext=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        Rect? oldMonitor=MainWindow.ImmersionMonitorProbe;ModifierKeys? oldModifiers=MainWindow.ShortcutModifiersProbe;Func<bool> oldFocus=MainWindow.KeyboardCommandFocus;
        MainWindow window=null,plainWindow=null;
        try{
            MainWindow.ImmersionMonitorProbe=Monitor;
            MainWindow.KeyboardCommandFocus=delegate{return true;};
            Check("pure step = viewport - 1.5 lines",Math.Abs(MainWindow.ReadingPageStep(600,20)-570)<.01,"step="+MainWindow.ReadingPageStep(600,20));
            Check("pure step never below one line",Math.Abs(MainWindow.ReadingPageStep(10,20)-20)<.01,"step="+MainWindow.ReadingPageStep(10,20));
            Check("pure column 680..920 by font",Math.Abs(MainWindow.ImmersionColumnWidth(16,1700)-736)<.01&&Math.Abs(MainWindow.ImmersionColumnWidth(30,1900)-920)<.01&&Math.Abs(MainWindow.ImmersionColumnWidth(8,1700)-680)<.01,"");
            Check("pure column fits a narrow screen",MainWindow.ImmersionColumnWidth(16,600)<=536.01,"column="+MainWindow.ImmersionColumnWidth(16,600));
            /* 12-03 본문 폭 top follows the screen (user "최대 폭은 화면 비율로"): the limit's column fills the screen
               less 32 px a side, the step below does not; an ultra-wide reaches far past the old 136 cap. */
            foreach(double screen in new[]{1366.0,1920.0,3440.0,5120.0}){
                int limit=MainWindow.ImmersionWidthLimit(16,screen);
                double full=MainWindow.ImmersionColumnWidth(16,screen,limit),below=MainWindow.ImmersionColumnWidth(16,screen,limit-2);
                Check("pure 본문 폭 limit fills the screen at "+screen,full>=screen-64-.5&&below<screen-64-.5&&limit>ViewPreferences.ReadingWidthDefault,"limit="+limit+" column="+N(full)+" below="+N(below));
            }
            Check("pure 본문 폭 limit on an ultra-wide passes 136",MainWindow.ImmersionWidthLimit(16,5120)>136,"limit="+MainWindow.ImmersionWidthLimit(16,5120));
            var pinPrefs=new ViewPreferences();pinPrefs.ImmersionBarPinned=true;pinPrefs.ReadingWidth=300;
            string pinFile=Path.Combine(dir,"pin-prefs.xml");File.WriteAllText(pinFile,pinPrefs.Serialize(),new UTF8Encoding(false));
            var pinBack=ViewPreferences.Load(pinFile);
            Check("settings: 압정 and a wide 본문 폭 round-trip",pinBack!=null&&pinBack.ImmersionBarPinned&&pinBack.ReadingWidth==300&&!new ViewPreferences().Serialize().Contains("immersionBarPinned"),"pinned="+(pinBack!=null&&pinBack.ImmersionBarPinned)+" width="+(pinBack==null?0:pinBack.ReadingWidth));
            var body=new StringBuilder("# 몰입 검사\n\n");
            for(int i=1;i<=400;i++)body.Append("문단 ").Append(i).Append(" 몰입형 읽기 모드의 화면 넘김을 재는 줄입니다. 글이 충분히 길어야 합니다.\n\n");
            string file=Path.Combine(dir,"reading-immersion.md");File.WriteAllText(file,body.ToString(),new UTF8Encoding(false));
            window=OpenWindow(file);
            Progress("escape-outside");
            window.SetMode(false);Pump();
            Check("Esc outside immersion is not taken",!Raise(window,Key.Escape,ModifierKeys.None),"");
            Progress("space-outside");
            SourceEditor editor=window.ImmersionProbeEditor;
            editor.ScrollToVerticalOffset(0);Pump();
            double before=editor.VerticalOffset;
            double expected=Math.Min(Math.Max(0,editor.ExtentHeight-editor.ViewportHeight),before+MainWindow.ReadingPageStep(editor.ViewportHeight,window.ReadingLineHeight()));
            bool handled=Raise(window,Key.Space,ModifierKeys.None);Pump();
            Check("Space pages a normal reading view too",handled&&Math.Abs(editor.VerticalOffset-expected)<1,"handled="+handled+" offset="+N(editor.VerticalOffset)+" expected="+N(expected));
            editor.ScrollToVerticalOffset(0);Pump();
            foreach(bool basic in new[]{true,false})Cycle(window,basic?"basic":"live",basic,false);
            Outline(window);
            Escape(window);
            HiddenRibbonKeys(window);
            EditReturn(window);
            SourceViewReturn(window,false);
            SourceViewReturnWithEdits(window);
            Pinned(window);
            WidthSlider(window);
            // the strip's 수정 / 압정 toggles are the top bar's own button (user "너 같은 박스 쓴 거 맞아?"); PNGs for a look
            Progress("render-bar");
            window.SetMode(false);Pump();
            string barInfo=window.ImmersionProbeRenderBar(Path.Combine(dir,"strip-reading.png"),Path.Combine(dir,"top-reading.png"),false);
            window.SetMode(true);Pump();
            string barEditing=window.ImmersionProbeRenderBar(Path.Combine(dir,"strip-editing-pinned.png"),Path.Combine(dir,"top-editing.png"),true);
            window.SetMode(false);Pump();
            Check("strip 수정 toggle is the top bar's button (same template)",barInfo.Contains("strip template True")&&barEditing.Contains("strip template True"),barInfo+" | "+barEditing);
            Check("strip 수정 toggle has the top button's size in both states",SameEditSize(barInfo)&&SameEditSize(barEditing),barInfo+" | "+barEditing);
            /* 12-03 user "슬라이더 핸들 색이랑 두께랑 테두리가 왜 아직도 네모낳냐?": the system template's square thumb had
               outranked the face; the size is the user's pick "A에서 높이만 22로" */
            const string face="thumb 11x22 face=Border r=6 line=1 sameLine=True fill=True";
            Check("본문 폭 handle wears the toggles' face (11x22, corner 6, 1 px ButtonLine, strip colour)",barInfo.Contains(face)&&barEditing.Contains(face),barInfo+" | "+barEditing);
            TypewriterPlace(window);
            ReplaceAltGr(window);
            CompositionEscape(window);
            BodyCompositionEscape(window);
            SearchPopupEscapeAndDpiMask(window);
            PinnedTitle(window,file,dir);
            string plain=Path.Combine(dir,"reading-immersion.txt");File.WriteAllText(plain,body.ToString(),new UTF8Encoding(false));
            plainWindow=OpenWindow(plain);plainWindow.SetMode(false);Pump();
            Cycle(plainWindow,"text",true,true);
            SourceViewReturn(plainWindow,true);
        }catch(Exception ex){Check("exception",false,ex.ToString());}
        finally{
            foreach(MainWindow open in new[]{window,plainWindow})if(open!=null){try{if(open.ReadingImmersed)open.SetReadingImmersion(false);Discard(open);open.Close();}catch(Exception ex){Check("close",false,ex.Message);}}
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);
            MainWindow.ImmersionMonitorProbe=oldMonitor;MainWindow.ShortcutModifiersProbe=oldModifiers;MainWindow.KeyboardCommandFocus=oldFocus;
            MainWindow.FindEscapeFocusProbe=null;MainWindow.FindEscapeKoreanProbe=null;
            System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
        }
        report.Append('\n').Append(all?"RESULT: PASS":"RESULT: FAIL").Append('\n');
        File.WriteAllText(textPath,report.ToString(),new UTF8Encoding(false));
        File.WriteAllText(all?passPath:failPath,report.ToString(),new UTF8Encoding(false));
        Progress("done");
        return all?0:1;
    }
    static void Cycle(MainWindow window,string mode,bool basic,bool plain){
        Progress("cycle-"+mode);
        if(!plain)SetHideMarkers(window,basic);
        window.SetMode(false);Pump();
        SourceEditor editor=window.ImmersionProbeEditor;
        Rect start=new Rect(window.Left,window.Top,window.ActualWidth,window.ActualHeight);
        WindowStyle style=window.WindowStyle;ResizeMode resize=window.ResizeMode;WindowState state=window.WindowState;
        var chrome=window.ImmersionProbeChrome();
        window.SetReadingImmersion(true);Pump();Pump();
        var inside=window.ImmersionProbeChrome();
        Check(mode+" a enters",window.ReadingImmersed&&ToggleChecked(window),"immersed="+window.ReadingImmersed+" menu="+ToggleChecked(window));
        Check(mode+" a borderless window on the monitor rectangle",window.WindowStyle==WindowStyle.None&&window.ResizeMode==ResizeMode.NoResize&&window.WindowState==WindowState.Normal&&Near(window.Left,Monitor.Left)&&Near(window.Top,Monitor.Top)&&Near(window.Width,Monitor.Width)&&Near(window.Height,Monitor.Height),"style="+window.WindowStyle+" resize="+window.ResizeMode+" state="+window.WindowState+" bounds="+N(window.Left)+","+N(window.Top)+" "+N(window.Width)+"x"+N(window.Height));
        Check(mode+" a not topmost",!window.Topmost,"");
        Check(mode+" a chrome hidden",inside.TopBar==Visibility.Collapsed&&inside.Tabs==Visibility.Collapsed&&inside.Ribbon==Visibility.Collapsed&&inside.TableTools==Visibility.Collapsed&&inside.Status==Visibility.Collapsed&&inside.OutlineHost==Visibility.Collapsed&&inside.OutlineGrip==Visibility.Collapsed,Describe(inside));
        Rect saved;WindowState savedState;window.ImmersionProbePlacement(out saved,out savedState);
        Check(mode+" b placement to save is the pre-immersion one",NearRect(saved,start)&&savedState==state,"saved="+R(saved)+" "+savedState+" start="+R(start)+" "+state);
        Rect lent;bool anchored=window.ImmersionProbeAnchorBounds(out lent);
        Check(mode+" b cascade anchor is the pre-immersion one",anchored&&NearRect(lent,start),"anchored="+anchored+" lent="+R(lent));
        Check(mode+" b restorable state stays Normal",window.ImmersionProbeRestorableState==WindowState.Normal,"state="+window.ImmersionProbeRestorableState);
        double font=(double)typeof(MainWindow).GetField("fontSize",Members).GetValue(window);
        double column=MainWindow.ImmersionColumnWidth(font,inside.AreaWidth),centre=Math.Floor((inside.AreaWidth-column)/2);
        Check(mode+" c centred column (reading, no gutter)",inside.Gutter!=Visibility.Visible&&Math.Abs(inside.PaddingLeft-centre)<=1&&Math.Abs(inside.PaddingRight-(inside.AreaWidth-centre-column))<=1.5,"area="+N(inside.AreaWidth)+" column="+N(column)+" padding="+N(inside.PaddingLeft)+"/"+N(inside.PaddingRight)+" expected left="+N(centre));
        Progress("space-"+mode);
        /* The viewport, and so the step, is read right before each key: the top inset (ApplySourceInset)
           makes the viewport 24 px shorter at offset 0 than further down. */
        editor.ScrollToVerticalOffset(0);Pump();
        double line=window.ReadingLineHeight(),step=MainWindow.ReadingPageStep(editor.ViewportHeight,line),max=Math.Max(0,editor.ExtentHeight-editor.ViewportHeight);
        bool handled=Raise(window,Key.Space,ModifierKeys.None);Pump();
        Check(mode+" d Space one screen down",handled&&Math.Abs(editor.VerticalOffset-Math.Min(max,step))<1,"handled="+handled+" offset="+N(editor.VerticalOffset)+" step="+N(step)+" line="+N(line)+" viewport="+N(editor.ViewportHeight));
        // the caret stays at the top while the view was scrolled away: paging starts from the view
        editor.TextArea.Caret.Offset=0;editor.ScrollToVerticalOffset(Math.Min(max,3*step));Pump();double from=editor.VerticalOffset;
        step=MainWindow.ReadingPageStep(editor.ViewportHeight,line);max=Math.Max(0,editor.ExtentHeight-editor.ViewportHeight);
        handled=Raise(window,Key.Space,ModifierKeys.None);Pump();
        Check(mode+" d Space pages from the view, not the caret",handled&&Math.Abs(editor.VerticalOffset-Math.Min(max,from+step))<1,"from="+N(from)+" offset="+N(editor.VerticalOffset)+" step="+N(step));
        double down=editor.VerticalOffset;step=MainWindow.ReadingPageStep(editor.ViewportHeight,line);
        handled=Raise(window,Key.Space,ModifierKeys.Shift);Pump();
        Check(mode+" d Shift+Space one screen up",handled&&Math.Abs(editor.VerticalOffset-Math.Max(0,down-step))<1,"offset="+N(editor.VerticalOffset)+" expected="+N(Math.Max(0,down-step)));
        double held=editor.VerticalOffset;
        handled=Raise(window,Key.Space,ModifierKeys.Control);Pump();
        Check(mode+" d Ctrl+Space does not page",!handled&&Math.Abs(editor.VerticalOffset-held)<.5,"handled="+handled+" offset="+N(editor.VerticalOffset));
        Progress("edit-"+mode);
        window.ImmersionProbeToggleEdit();Pump();Pump();
        var editingChrome=window.ImmersionProbeChrome();
        Check(mode+" f Ctrl+E keeps immersion and the chrome hidden",window.ImmersionProbeEditing&&window.ReadingImmersed&&editingChrome.Ribbon==Visibility.Collapsed&&editingChrome.TopBar==Visibility.Collapsed&&editingChrome.Status==Visibility.Collapsed,"editing="+window.ImmersionProbeEditing+" "+Describe(editingChrome));
        double textStart=editingChrome.SourceMarginLeft+editingChrome.PaddingLeft,gutterRight=editingChrome.GutterLeft+editingChrome.SourceMarginLeft;
        Check(mode+" c line numbers sit at the column's left",editingChrome.Gutter==Visibility.Visible&&Math.Abs(textStart-centre)<=1&&Math.Abs(textStart-gutterRight-8)<=1,"gutter="+editingChrome.Gutter+" gutterLeft="+N(editingChrome.GutterLeft)+" width="+N(editingChrome.SourceMarginLeft)+" textStart="+N(textStart)+" centre="+N(centre));
        int length=editor.Document.TextLength;double offset=editor.VerticalOffset;
        handled=Raise(window,Key.Space,ModifierKeys.None);Pump();
        Check(mode+" d Space while editing is left to text input",!handled&&editor.Document.TextLength==length&&Math.Abs(editor.VerticalOffset-offset)<.5,"handled="+handled+" length="+editor.Document.TextLength+"/"+length);
        /* a plain paragraph line (line 3, "문단 1 …"), so no heading or list rule shapes the typed space */
        int end=editor.Document.GetLineByNumber(3).EndOffset;editor.TextArea.Caret.Offset=end;editor.TextArea.PerformTextInput(" ");Pump();
        bool typed=editor.Document.TextLength==length+1&&editor.Document.GetText(end,1)==" ";
        Check(mode+" d a space types while immersed",typed,"length="+editor.Document.TextLength+"/"+length);
        if(typed)editor.Document.Remove(end,1);
        window.ImmersionProbeToggleEdit();Pump();Pump();
        Progress("exit-"+mode);
        window.SetReadingImmersion(false);Pump();Pump();
        var after=window.ImmersionProbeChrome();
        Check(mode+" a exits",!window.ReadingImmersed&&!ToggleChecked(window),"immersed="+window.ReadingImmersed);
        Check(mode+" a style, state and bounds restored",window.WindowStyle==style&&window.ResizeMode==resize&&window.WindowState==state&&NearRect(new Rect(window.Left,window.Top,window.ActualWidth,window.ActualHeight),start),"style="+window.WindowStyle+" resize="+window.ResizeMode+" state="+window.WindowState+" bounds="+N(window.Left)+","+N(window.Top)+" "+N(window.ActualWidth)+"x"+N(window.ActualHeight)+" start="+R(start));
        Check(mode+" a chrome restored",after.TopBar==chrome.TopBar&&after.Tabs==chrome.Tabs&&after.Ribbon==chrome.Ribbon&&after.TableTools==chrome.TableTools&&after.Status==chrome.Status&&after.OutlineHost==chrome.OutlineHost&&after.OutlineGrip==chrome.OutlineGrip,"before: "+Describe(chrome)+" after: "+Describe(after));
        Check(mode+" a insets restored",Math.Abs(after.PaddingLeft-chrome.PaddingLeft)<.5&&Math.Abs(after.PaddingRight-chrome.PaddingRight)<.5&&after.GutterLeft==0,"padding="+N(after.PaddingLeft)+"/"+N(after.PaddingRight)+" before="+N(chrome.PaddingLeft)+"/"+N(chrome.PaddingRight)+" gutterLeft="+N(after.GutterLeft));
        Rect back;WindowState backState;window.ImmersionProbePlacement(out back,out backState);
        Check(mode+" b placement after exit is the live window",NearRect(back,start)&&backState==state&&window.ImmersionProbeRestorableState==WindowState.Normal,"placement="+R(back)+" "+backState);
    }
    static void Outline(MainWindow window){
        Progress("outline");
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();
        window.ImmersionProbeSetOutline(true);Pump();Pump();
        var inside=window.ImmersionProbeChrome();
        Check("f outline key while immersed keeps the panel hidden",inside.OutlineOpen&&inside.OutlineHost==Visibility.Collapsed&&inside.OutlineGrip==Visibility.Collapsed,Describe(inside));
        window.SetReadingImmersion(false);Pump();Pump();
        var after=window.ImmersionProbeChrome();
        Check("f the panel opened while immersed shows after the exit",after.OutlineOpen&&after.OutlineHost==Visibility.Visible&&after.OutlineGrip==Visibility.Visible,Describe(after));
        window.SetReadingImmersion(true);Pump();
        inside=window.ImmersionProbeChrome();
        Check("f an open panel hides on entry",inside.OutlineHost==Visibility.Collapsed&&inside.OutlineGrip==Visibility.Collapsed,Describe(inside));
        window.SetReadingImmersion(false);Pump();
        window.ImmersionProbeSetOutline(false);Pump();
        after=window.ImmersionProbeChrome();
        Check("f panel closes again",!after.OutlineOpen&&after.OutlineGrip==Visibility.Collapsed,Describe(after));
    }
    static void Escape(MainWindow window){
        Progress("escape");
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();
        window.ImmersionProbeOpenSearch();Pump();
        Check("e find bar opens while immersed",window.ImmersionProbeSearchOpen&&window.ReadingImmersed,"search="+window.ImmersionProbeSearchOpen);
        bool handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
        Check("e first Esc closes the find bar only",handled&&!window.ImmersionProbeSearchOpen&&window.ReadingImmersed,"handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
        handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();Pump();
        var after=window.ImmersionProbeChrome();
        Check("e second Esc ends immersion",handled&&!window.ReadingImmersed&&after.TopBar==Visibility.Visible&&after.Status==Visibility.Visible,"handled="+handled+" immersed="+window.ReadingImmersed+" "+Describe(after));
        handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
        Check("e Esc after the exit is not taken",!handled,"");
    }
    static void HiddenRibbonKeys(MainWindow window){
        Progress("hidden-ribbon");
        window.SetMode(true);Pump();
        /* positive control: outside immersion the same function opens the list (as WindowAbuseProbe checks) */
        window.ImmersionProbeFunction("size");Pump();
        bool opens=window.ImmersionProbeSizesOpen,shown=window.ImmersionProbeSizesShown;window.ImmersionProbeSizesOpen=false;window.ImmersionProbeCloseOverflow();Pump();
        // a narrow ribbon moves the box into the » list, which then opens instead
        Check("g size F-key opens the list outside immersion",opens||!shown,"open="+opens+" box shown="+shown);
        window.ImmersionProbeColorOpen=true;Pump();
        bool colorBefore=window.ImmersionProbeColorOpen;
        /* 12-03: entering from editing switches to reading (EnterImmersionFromEditing); edit again inside */
        window.SetMode(false);Pump();window.SetReadingImmersion(true);Pump();window.SetMode(true);Pump();
        Check("g entering closes an open palette",window.ReadingImmersed&&!window.ImmersionProbeColorOpen&&!window.ImmersionProbeSizesOpen,"before="+colorBefore+" color="+window.ImmersionProbeColorOpen+" sizes="+window.ImmersionProbeSizesOpen);
        window.ImmersionProbeFunction("size");Pump();
        Check("g size F-key opens nothing while immersed",!window.ImmersionProbeSizesOpen,"open="+window.ImmersionProbeSizesOpen);
        window.ImmersionProbeFunction("color");Pump();
        Check("g colour F-key opens nothing while immersed",!window.ImmersionProbeColorOpen,"open="+window.ImmersionProbeColorOpen);
        bool handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();Pump();
        Check("g Esc ends immersion after those keys",handled&&!window.ReadingImmersed,"handled="+handled+" immersed="+window.ReadingImmersed);
        /* the r0 state: a size list left open on the collapsed box neither holds Esc nor drops open on exit */
        window.SetMode(false);Pump();window.SetReadingImmersion(true);Pump();window.SetMode(true);Pump();
        window.ImmersionProbeSizesOpen=true;Pump();
        handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();Pump();
        Check("g a hidden open size list does not hold Esc",handled&&!window.ReadingImmersed&&!window.ImmersionProbeSizesOpen,"handled="+handled+" immersed="+window.ReadingImmersed+" sizes="+window.ImmersionProbeSizesOpen);
        if(window.ReadingImmersed)window.SetReadingImmersion(false);
        window.ImmersionProbeSizesOpen=false;window.SetMode(false);Pump();
    }
    /* 12-03 user test ("일기 몰입 모드 들어가면 이전 상태가 어땠든 일단 읽기모드로 … 나오면 이전 상태로 복구"). */
    static void EditReturn(MainWindow window){
        Progress("edit-return");
        SourceEditor editor=window.ImmersionProbeEditor;
        window.SetMode(true);Pump();
        int end=editor.Document.GetLineByNumber(3).EndOffset;editor.Document.Insert(end,"Z");Pump();
        window.ProbeSaveQueue.Clear();window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Cancel);
        window.SetReadingImmersion(true);Pump();Pump();
        Check("l unsaved edit + Cancel on the save prompt: not immersed, still editing",!window.ReadingImmersed&&window.ImmersionProbeEditing&&!ToggleChecked(window)&&window.ProbeSaveQueue.Count==0,"immersed="+window.ReadingImmersed+" editing="+window.ImmersionProbeEditing+" queue="+window.ProbeSaveQueue.Count);
        window.ProbeSaveQueue.Clear();window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.SetReadingImmersion(true);Pump();Pump();Pump();
        Check("l unsaved edit + Discard: immersed in reading",window.ReadingImmersed&&!window.ImmersionProbeEditing&&ToggleChecked(window),"immersed="+window.ReadingImmersed+" editing="+window.ImmersionProbeEditing);
        window.SetReadingImmersion(false);Pump();Pump();
        Check("l exit puts the tab back to editing",!window.ReadingImmersed&&window.ImmersionProbeEditing,"immersed="+window.ReadingImmersed+" editing="+window.ImmersionProbeEditing);
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();Pump();
        bool readingIn=window.ReadingImmersed&&!window.ImmersionProbeEditing;
        window.SetReadingImmersion(false);Pump();Pump();
        Check("l from reading: in and out stay reading",readingIn&&!window.ReadingImmersed&&!window.ImmersionProbeEditing,"in="+readingIn+" editing="+window.ImmersionProbeEditing);
        window.SetMode(true);Pump();
        int revertAt=editor.Document.GetLineByNumber(3).EndOffset;
        editor.Document.Insert(revertAt," ");Pump();
        editor.Document.Remove(revertAt,1);Pump();
        window.ProbeSaveQueue.Clear();window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Cancel);
        window.SetReadingImmersion(true);Pump();Pump();
        bool cleanRevertedIn=window.ReadingImmersed&&!window.ImmersionProbeEditing&&window.ProbeSaveQueue.Count==1;
        window.SetReadingImmersion(false);Pump();Pump();
        Check("l edit reverted without undo enters immersion with no save prompt",cleanRevertedIn&&!window.ReadingImmersed&&window.ImmersionProbeEditing,"in="+cleanRevertedIn+" queue="+window.ProbeSaveQueue.Count+" editing="+window.ImmersionProbeEditing);
        window.SetMode(false);Pump();
        window.ProbeSaveQueue.Clear();
    }
    static void SourceViewReturn(MainWindow window,bool plain){
        Progress(plain?"source-return-txt":"source-return-md");
        foreach(bool basic in plain?new[]{false}:new[]{true,false}){
            if(!plain)SetHideMarkers(window,basic);
            string mode=plain?"TXT":basic?"Basic":"Live";
            foreach(bool requestSource in plain?new[]{true}:new[]{false,true}){
                bool raw=requestSource&&!plain;
                window.SetMode(true);
                if(requestSource){
                    if(plain)window.SetModeRestoring(true,true);
                    else ((System.Windows.Controls.CheckBox)typeof(MainWindow).GetField("preview",Members).GetValue(window)).IsChecked=true;
                }
                Pump();
                bool start=window.ImmersionProbeEditing&&window.ImmersionProbeSourceView==raw&&window.ImmersionProbePreviewAttached==(!plain&&!raw);
                window.SetReadingImmersion(true);Pump();
                bool entered=window.ReadingImmersed&&!window.ImmersionProbeEditing&&window.ImmersionProbePreviewAttached==!plain;
                if(raw&&!basic){
                    window.ImmersionProbeToggleEdit();Pump();
                    entered&=window.ReadingImmersed&&window.ImmersionProbeEditing&&!window.ImmersionProbeSourceView&&window.ImmersionProbePreviewAttached;
                    window.ImmersionProbeToggleEdit();Pump();
                    entered&=window.ReadingImmersed&&!window.ImmersionProbeEditing;
                }
                bool handled=true;
                if(basic)handled=Raise(window,Key.Escape,ModifierKeys.None);else window.SetReadingImmersion(false);
                Pump();
                Check("A-4 "+mode+" restores editing after immersion (source requested="+requestSource+")",
                    start&&entered&&handled&&!window.ReadingImmersed&&window.ImmersionProbeEditing&&window.ImmersionProbeSourceView==raw&&window.ImmersionProbePreviewAttached==(!plain&&!raw),
                    "start="+start+" entered="+entered+" handled="+handled+" editing="+window.ImmersionProbeEditing+" source="+window.ImmersionProbeSourceView+" attached="+window.ImmersionProbePreviewAttached);
                if(window.ReadingImmersed)window.SetReadingImmersion(false);
                window.SetMode(false);Pump();
            }
        }
    }
    static void SourceViewReturnWithEdits(MainWindow window){
        Progress("source-return-with-edits");
        foreach(bool explicitChoice in new[]{false,true}){
            window.SetModeRestoring(true,true);Pump();
            window.SetReadingImmersion(true);Pump();
            window.ImmersionProbeToggleEdit();Pump();
            bool resumed=window.ReadingImmersed&&window.ImmersionProbeEditing&&!window.ImmersionProbeSourceView&&window.ImmersionProbePreviewAttached;
            var editor=window.ImmersionProbeEditor;
            string before=editor.Document.Text;
            int end=editor.Document.GetLineByNumber(3).EndOffset;
            editor.Select(end,0);editor.TextArea.PerformTextInput("Z");Pump();
            bool choseView=true;
            if(explicitChoice){
                window.ImmersionProbeFunction("source");Pump();
                choseView=window.ImmersionProbeSourceView;
                window.ImmersionProbeFunction("source");Pump();
                choseView&=!window.ImmersionProbeSourceView;
            }
            bool handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            bool expectedSource=!explicitChoice;
            bool kept=editor.Document.Text==before.Insert(end,"Z");
            Check("R1-07 Esc restores the right Source View and keeps edits (explicit="+explicitChoice+")",
                resumed&&choseView&&handled&&!window.ReadingImmersed&&window.ImmersionProbeEditing&&
                window.ImmersionProbeSourceView==expectedSource&&window.ImmersionProbePreviewAttached!=expectedSource&&kept,
                "resumed="+resumed+" handled="+handled+" source="+window.ImmersionProbeSourceView+" kept="+kept);
            Call(window,"Undo");Pump();
            Check("R1-07 the immersion edit is still undoable (explicit="+explicitChoice+")",editor.Document.Text==before,"original text restored="+(editor.Document.Text==before));
            window.SetMode(false);Pump();
        }
    }
    // "top edit WxH / strip edit WxH" in ImmersionProbeRenderBar's report: the two sizes must be equal
    static bool SameEditSize(string info){
        var match=System.Text.RegularExpressions.Regex.Match(info,@"top edit ([0-9.]+)x([0-9.]+) / strip edit ([0-9.]+)x([0-9.]+)");
        if(!match.Success)return false;
        double topWidth=Double.Parse(match.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),stripWidth=Double.Parse(match.Groups[3].Value,System.Globalization.CultureInfo.InvariantCulture);
        double topHeight=Double.Parse(match.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture),stripHeight=Double.Parse(match.Groups[4].Value,System.Globalization.CultureInfo.InvariantCulture);
        return Math.Abs(topWidth-stripWidth)<.5&&Math.Abs(topHeight-stripHeight)<.5;
    }
    // 압정 (user "상단바 계속 고정"): pinned, the text area starts below the strip while immersed only.
    static void Pinned(MainWindow window){
        Progress("pinned");
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();
        bool offTop=window.ImmersionProbeAreaTop==0;
        double barUnpinned=window.ImmersionProbeScrollBarTop;
        window.ImmersionProbePinned=true;Pump();
        double pinnedTop=window.ImmersionProbeAreaTop;
        double barPinned=window.ImmersionProbeScrollBarTop;
        window.SetReadingImmersion(false);Pump();
        double exitTop=window.ImmersionProbeAreaTop;
        double barExit=window.ImmersionProbeScrollBarTop;
        // 12-03 user "오른쪽 스크롤바 영역을 상단바 아래로 내려"
        Check("p scrollbar starts below the strip while immersed (unpinned 32, pinned 0 inside the lowered area, normal 0)",Math.Abs(barUnpinned-32)<.01&&barPinned==0&&barExit==0,"unpinned="+N(barUnpinned)+" pinned="+N(barPinned)+" exit="+N(barExit));
        window.SetReadingImmersion(true);Pump();
        double againTop=window.ImmersionProbeAreaTop;
        window.ImmersionProbePinned=false;Pump();
        double unpinnedTop=window.ImmersionProbeAreaTop;
        window.ImmersionProbeReadingWidth=90;Pump();
        double wide=window.ImmersionProbeChrome().PaddingLeft;
        window.ResetReadingWidth();Pump();
        double reset=window.ImmersionProbeChrome().PaddingLeft;
        Check("p double click resets 본문 폭 to the default",window.ImmersionProbeReadingWidth==ViewPreferences.ReadingWidthDefault&&reset>wide,"width="+window.ImmersionProbeReadingWidth+" padding "+N(wide)+"->"+N(reset));
        window.SetReadingImmersion(false);Pump();
        Check("p pin: text starts below the strip only while pinned and immersed",offTop&&Math.Abs(pinnedTop-32)<.01&&exitTop==0&&Math.Abs(againTop-32)<.01&&unpinnedTop==0,"off="+offTop+" pinned="+N(pinnedTop)+" exit="+N(exitTop)+" again="+N(againTop)+" unpinned="+N(unpinnedTop));
    }
    static void PinnedTitle(MainWindow window,string firstFile,string dir){
        Progress("pinned-title");
        string secondFile=Path.Combine(dir,"reading-immersion-second.md");
        File.WriteAllText(secondFile,"# Second tab\n",new UTF8Encoding(false));
        Call(window,"LoadFileCore",firstFile);window.SetMode(false);
        Call(window,"CreateTab");Call(window,"LoadFileCore",secondFile);window.SetMode(false);Pump();
        bool toFirst=Raise(window,Key.Tab,ModifierKeys.Control);Pump();
        window.SetModeRestoring(true,true);Pump();
        window.SetReadingImmersion(true);Pump();
        window.ImmersionProbePinned=true;
        var popup=window.ImmersionProbeOpenBar();Pump();
        int closed=0;popup.Closed+=delegate{closed++;};
        string firstTitle=Path.GetFileName(firstFile)+" — MDNote";
        string secondTitle=Path.GetFileName(secondFile)+" — MDNote";
        try{
            Check("A-5 pinned strip starts on the clean first tab",toFirst&&window.ReadingImmersed&&popup.IsOpen&&window.ImmersionProbeBarTitle==firstTitle&&!window.ImmersionProbeBarEditing,window.ImmersionProbeBarTitle);
            PinnedAppearance(window,(System.Windows.Controls.Border)popup.Child);
            Check("BH-13 changing theme and language does not reopen the strip",popup.IsOpen&&closed==0,"closed="+closed);
            window.ImmersionProbeToggleEdit();Pump();
            var editor=window.ImmersionProbeEditor;
            int end=editor.Document.GetLineByNumber(3).EndOffset;editor.Select(end,0);editor.TextArea.PerformTextInput("Z");Pump();
            Check("A-5 typing adds the dirty mark to the open pinned strip",popup.IsOpen&&closed==0&&window.ImmersionProbeBarTitle=="* "+firstTitle&&window.ImmersionProbeBarEditing,window.ImmersionProbeBarTitle);
            bool saved=(bool)Call(window,"SaveToPath",firstFile,(Encoding)typeof(MainWindow).GetField("documentEncoding",Members).GetValue(window),false);Pump();
            Check("A-5 saving clears the dirty mark without reopening the strip",saved&&popup.IsOpen&&closed==0&&window.ImmersionProbeBarTitle==firstTitle,window.ImmersionProbeBarTitle);
            bool toSecond=Raise(window,Key.Tab,ModifierKeys.Control);Pump();
            Check("A-5 Ctrl+Tab updates the pinned strip to the second tab's title and read state",toSecond&&popup.IsOpen&&closed==0&&window.ImmersionProbeBarTitle==secondTitle&&!window.ImmersionProbeEditing&&!window.ImmersionProbeBarEditing,window.ImmersionProbeBarTitle+" editing="+window.ImmersionProbeEditing+" button="+window.ImmersionProbeBarEditing);
            toFirst=Raise(window,Key.Tab,ModifierKeys.Control|ModifierKeys.Shift);Pump();
            Check("A-5 Ctrl+Shift+Tab updates the pinned strip back to the first tab's edit state",toFirst&&popup.IsOpen&&closed==0&&window.ImmersionProbeBarTitle==firstTitle&&window.ImmersionProbeEditing&&window.ImmersionProbeBarEditing,window.ImmersionProbeBarTitle+" editing="+window.ImmersionProbeEditing+" button="+window.ImmersionProbeBarEditing);
            window.ImmersionProbeToggleEdit();Pump();
            bool entryRead=!window.ImmersionProbeEditing;
            toSecond=Raise(window,Key.Tab,ModifierKeys.Control);Pump();
            var secondEditor=window.ImmersionProbeEditor;
            bool escaped=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            Check("R2-06 exiting on another tab leaves its editor and reading view alone",entryRead&&toSecond&&escaped&&!window.ReadingImmersed&&window.Title==secondTitle&&Object.ReferenceEquals(secondEditor,window.ImmersionProbeEditor)&&!window.ImmersionProbeEditing&&!window.ImmersionProbeSourceView,window.Title+" editing="+window.ImmersionProbeEditing+" source="+window.ImmersionProbeSourceView);
            toFirst=Raise(window,Key.Tab,ModifierKeys.Control|ModifierKeys.Shift);Pump();
            Check("R2-06 the entry tab reopens in editable Source View",toFirst&&window.Title==firstTitle&&Object.ReferenceEquals(editor,window.ImmersionProbeEditor)&&!editor.IsReadOnly&&window.ImmersionProbeEditing&&window.ImmersionProbeSourceView&&!window.ImmersionProbePreviewAttached,window.Title+" editing="+window.ImmersionProbeEditing+" source="+window.ImmersionProbeSourceView);
        }finally{
            if(window.ReadingImmersed)window.SetReadingImmersion(false);
            window.ImmersionProbePinned=false;Pump();
        }
    }
    static void PinnedAppearance(MainWindow window,System.Windows.Controls.Border strip){
        var label=(System.Windows.Controls.TextBlock)typeof(MainWindow).GetField("immersionBarWidthLabel",Members).GetValue(window);
        var pin=(System.Windows.Controls.Button)typeof(MainWindow).GetField("immersionBarPin",Members).GetValue(window);
        var previousLanguage=(string)typeof(MainWindow).GetField("language",Members).GetValue(window);
        bool previousDark=(bool)typeof(MainWindow).GetField("dark",Members).GetValue(window);
        var previousBackground=strip.Background;
        try{
            Call(window,"SetDark",!previousDark);Pump();strip.UpdateLayout();
            string thumb=(string)Call(window,"ProbeThumb");
            Check("BH-13 open strip and thumb follow the theme",!Object.ReferenceEquals(previousBackground,strip.Background)&&Object.ReferenceEquals(strip.Background,window.Resources["Ribbon"])&&Object.ReferenceEquals(label.Foreground,window.Resources["Ink"])&&thumb.Contains("sameLine=True fill=True"),"background="+strip.Background+" thumb="+thumb);
            string next=previousLanguage=="ja"?"en":"ja";
            window.ToolbarLanguage(next);Pump();
            Check("BH-13 open strip follows language and chrome font",label.Text==window.TranslateLabel("본문 폭")&&Object.Equals(pin.ToolTip,window.TranslateLabel("제목 띠 고정"))&&label.FontFamily.Source==window.FontFamily.Source,"label="+label.Text+" tip="+pin.ToolTip+" font="+label.FontFamily.Source);
        }finally{window.ToolbarLanguage(previousLanguage);Call(window,"SetDark",previousDark);Pump();}
    }
    static void WidthSlider(MainWindow window){
        Progress("width-slider");
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();Pump();
        SourceEditor editor=window.ImmersionProbeEditor;
        try{
            double max=Math.Max(0,editor.ExtentHeight-editor.ViewportHeight);
            editor.TextArea.Caret.Offset=0;
            editor.ScrollToVerticalOffset(Math.Min(max,editor.ViewportHeight*3));Pump();Pump();
            int topBefore=TopLine(editor);
            var slider=window.ImmersionProbeWidthSlider;
            int applies0=window.ImmersionProbeWidthApplies;
            slider.Value=54;slider.Value=62;slider.Value=70;slider.Value=78;slider.Value=86;
            int appliesSync=window.ImmersionProbeWidthApplies;
            Pump();
            int appliesAfterBurst=window.ImmersionProbeWidthApplies;
            var afterBurst=window.ImmersionProbeChrome();
            double font=(double)typeof(MainWindow).GetField("fontSize",Members).GetValue(window);
            double expectedCol86=MainWindow.ImmersionColumnWidth(font,afterBurst.AreaWidth,86);
            double expectedLeft86=Math.Floor((afterBurst.AreaWidth-expectedCol86)/2);
            int topAfterBurst=TopLine(editor);
            Check("q width slider burst coalesces to one apply and final value wins",
                appliesSync==applies0&&appliesAfterBurst==applies0+1&&window.ImmersionProbeReadingWidth==86&&Math.Abs(afterBurst.PaddingLeft-expectedLeft86)<=1.5,
                "applies="+applies0+"->"+appliesSync+"->"+appliesAfterBurst+" width="+window.ImmersionProbeReadingWidth+" pad="+N(afterBurst.PaddingLeft)+"/"+N(expectedLeft86));
            Check("q width slider keeps scrolled reading anchor",topBefore>5&&Math.Abs(topAfterBurst-topBefore)<=2,"line="+topBefore+"->"+topAfterBurst);
            slider.Value=64;
            int appliesBeforeRelease=window.ImmersionProbeWidthApplies;
            slider.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=UIElement.LostMouseCaptureEvent});
            int appliesOnRelease=window.ImmersionProbeWidthApplies;
            int widthOnRelease=window.ImmersionProbeReadingWidth;
            Pump();
            int appliesAfterRelease=window.ImmersionProbeWidthApplies;
            int topAfterRelease=TopLine(editor);
            Check("q width slider drag end commits pending width immediately",
                appliesBeforeRelease==appliesAfterBurst&&appliesOnRelease==appliesAfterBurst+1&&appliesAfterRelease==appliesOnRelease&&widthOnRelease==64&&Math.Abs(topAfterRelease-topBefore)<=2,
                "applies="+appliesBeforeRelease+"->"+appliesOnRelease+"->"+appliesAfterRelease+" width="+widthOnRelease+" line="+topBefore+"->"+topAfterRelease);
            slider.Value=92;
            window.ResetReadingWidth();
            int widthImmediateReset=window.ImmersionProbeReadingWidth;
            double sliderAfterReset=slider.Value;
            Pump();
            int widthSettledReset=window.ImmersionProbeReadingWidth;
            int topAfterReset=TopLine(editor);
            Check("q reset cancels pending slider value and restores 46 immediately",
                widthImmediateReset==ViewPreferences.ReadingWidthDefault&&widthSettledReset==ViewPreferences.ReadingWidthDefault&&Math.Abs(sliderAfterReset-ViewPreferences.ReadingWidthDefault)<.01&&Math.Abs(topAfterReset-topBefore)<=2,
                "width="+widthImmediateReset+"/"+widthSettledReset+" slider="+N(sliderAfterReset)+" line="+topBefore+"->"+topAfterReset);
        }finally{
            window.ResetReadingWidth();
            if(window.ReadingImmersed)window.SetReadingImmersion(false);
            Pump();
        }
    }
    static void TypewriterPlace(MainWindow window){
        Progress("typewriter");
        window.SetMode(false);Pump();
        SourceEditor editor=window.ImmersionProbeEditor;
        window.FocusProbeSet(false,true,false);Pump();Pump();
        try{
            var surface=MainWindow.FocusSurfaceOf(editor);
            /* the caret stays on line 1 while the wheel took the view away from it */
            editor.TextArea.Caret.Offset=0;Pump();Pump();
            double max=Math.Max(0,editor.ExtentHeight-editor.ViewportHeight);
            editor.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,0) {RoutedEvent=Mouse.PreviewMouseWheelEvent});
            editor.ScrollToVerticalOffset(Math.Min(max,editor.ViewportHeight*4));Pump();Pump();
            int before=TopLine(editor),centres=surface==null?-1:surface.Centres;
            window.SetReadingImmersion(true);Pump();Pump();
            int inside=TopLine(editor),centresInside=surface==null?-1:surface.Centres;
            Check("h typewriter: entering keeps a scrolled reading place",surface!=null&&window.ReadingImmersed&&before>5&&Math.Abs(inside-before)<=2&&centresInside==centres,"line="+before+"->"+inside+" centres="+centres+"->"+centresInside+" offset="+N(editor.VerticalOffset));
            window.SetReadingImmersion(false);Pump();Pump();
            int after=TopLine(editor),centresAfter=surface==null?-1:surface.Centres;
            Check("h typewriter: leaving keeps it too",surface!=null&&!window.ReadingImmersed&&Math.Abs(after-before)<=2&&centresAfter==centres,"line="+before+"->"+after+" centres="+centres+"->"+centresAfter+" offset="+N(editor.VerticalOffset));
        }finally{if(window.ReadingImmersed)window.SetReadingImmersion(false);window.FocusProbeSet(false,false,false);Pump();}
    }
    static int TopLine(SourceEditor editor){
        var view=editor.TextArea.TextView;view.EnsureVisualLines();
        var line=view.GetDocumentLineByVisualTop(editor.VerticalOffset);
        return line==null?-1:line.LineNumber;
    }
    static void ReplaceAltGr(MainWindow window){
        Progress("replace-altgr");
        window.SetMode(true);Pump();
        window.ImmersionProbeOpenReplace();Pump();
        var field=window.ImmersionProbeReplacement;var query=window.ImmersionProbeQuery;SourceEditor editor=window.ImmersionProbeEditor;
        if(field==null||query==null){Check("i replace row",false,"not built");return;}
        try{
            query.Text="문단 1 ";field.Text="문단 1 X";Pump();
            int length=editor.Document.TextLength;
            const ModifierKeys ctrlAlt=ModifierKeys.Control|ModifierKeys.Alt;
            bool ctrlAltA=RaiseOn(field,Key.A,ctrlAlt);Pump();
            bool ctrlAltR=RaiseOn(field,Key.R,ctrlAlt);Pump();
            Check("i synthetic Ctrl+Alt+A/R do not run a replace",!ctrlAltA&&!ctrlAltR&&editor.Document.TextLength==length,"handled="+ctrlAltA+"/"+ctrlAltR+" length="+editor.Document.TextLength+"/"+length);
            /* The same text back, so the positive controls leave the document unchanged. */
            field.Text="문단 1 ";Pump();
            bool altR=RaiseOn(field,Key.R,ModifierKeys.Alt);Pump();
            Check("i Alt+R still runs Replace One",altR&&editor.Document.TextLength==length,"handled="+altR+" length="+editor.Document.TextLength+"/"+length);
            Call(window,"ClearStatusNotice");
            bool ctrlAltEnter=RaiseOn(field,Key.Enter,ctrlAlt);
            string notice=(string)typeof(MainWindow).GetField("statusNotice",Members).GetValue(window);
            Pump();
            Check("i Ctrl+Alt+Enter still runs Replace All",ctrlAltEnter&&!String.IsNullOrEmpty(notice)&&editor.Document.TextLength==length,"handled="+ctrlAltEnter+" notice="+notice+" length="+editor.Document.TextLength+"/"+length);
        }finally{field.Text="";query.Text="";Call(window,"CloseSearch");window.SetMode(false);Pump();}
    }
    static void CompositionEscape(MainWindow window){
        Progress("composition-escape");
        window.SetMode(false);Pump();
        window.SetReadingImmersion(true);Pump();
        window.ImmersionProbeOpenSearch();Pump();
        var query=window.ImmersionProbeQuery;
        if(query==null){Check("j find bar",false,"not built");return;}
        MainWindow.FindEscapeFocusProbe=delegate{return query;};
        MainWindow.FindEscapeKoreanProbe=delegate{return false;};
        try{
            window.ImmersionProbeQueryComposing="か";
            bool handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            Check("j a Japanese composition keeps Esc: the bar and the mode stay",!handled&&window.ImmersionProbeSearchOpen&&window.ReadingImmersed&&window.ImmersionProbeQueryComposing.Length==0,"handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed+" record=["+window.ImmersionProbeQueryComposing+"]");
            handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            Check("j the next Esc (reading cancelled) closes the bar, the mode stays",handled&&!window.ImmersionProbeSearchOpen&&window.ReadingImmersed,"handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
            window.ImmersionProbeOpenSearch();Pump();
            window.ImmersionProbeQueryComposing="";
            bool claimed=window.FindFieldOwnsEscape(Key.ImeProcessed,query),plain=window.FindFieldOwnsEscape(Key.Escape,query),body=window.FindFieldOwnsEscape(Key.ImeProcessed,window.ImmersionProbeEditor.TextArea);
            Check("j an IME-claimed Esc in the field is the composition's, a plain one and the body's are not",claimed&&!plain&&!body,"claimed="+claimed+" plain="+plain+" body="+body);
            MainWindow.FindEscapeKoreanProbe=delegate{return true;};
            window.ImmersionProbeQueryComposing="가";
            bool korean=window.FindFieldOwnsEscape(Key.ImeProcessed,query);
            handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            Check("j Korean keeps one Esc: the bar closes, the mode stays",!korean&&handled&&!window.ImmersionProbeSearchOpen&&window.ReadingImmersed,"korean owns="+korean+" handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
            handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();Pump();
            Check("j the next Esc ends immersion",handled&&!window.ReadingImmersed,"handled="+handled+" immersed="+window.ReadingImmersed);
        }finally{
            MainWindow.FindEscapeFocusProbe=null;MainWindow.FindEscapeKoreanProbe=null;window.ImmersionProbeQueryComposing="";
            if(window.ImmersionProbeSearchOpen)Call(window,"CloseSearch");
            if(window.ReadingImmersed)window.SetReadingImmersion(false);
            Pump();
        }
    }
    /* k) Sol r2 #6: the find bar left open, the keyboard back in the body and a reading composing there.
       The composition is the editor's own imeComposing flag (what ImeBusy reads; set by reflection, no
       real IME off screen), the focus is FindEscapeFocusProbe; the IME's spelling of Esc cannot be
       synthesized, so it is asked of CompositionOwnsEscape directly, the test SearchEscapeKey makes. */
    static void BodyCompositionEscape(MainWindow window){
        Progress("body-composition-escape");
        window.SetMode(false);Pump();
        SourceEditor editor=window.ImmersionProbeEditor;
        FieldInfo composing=typeof(SourceEditor).GetField("imeComposing",Members);
        if(composing==null){Check("k composition flag",false,"SourceEditor.imeComposing not found");return;}
        MainWindow.FindEscapeFocusProbe=delegate{return editor.TextArea;};
        MainWindow.FindEscapeKoreanProbe=delegate{return false;};
        try{
            foreach(bool immersed in new[]{false,true}){
                string mode=immersed?"immersed":"normal";
                if(immersed)window.SetReadingImmersion(true);Pump();
                window.ImmersionProbeOpenSearch();Pump();
                composing.SetValue(editor,true);
                bool claimed=window.CompositionOwnsEscape(Key.ImeProcessed),plainOwned=window.CompositionOwnsEscape(Key.Escape);
                Check("k "+mode+" a body composition owns both spellings of Esc",claimed&&plainOwned&&editor.ImeBusy,"ime="+claimed+" plain="+plainOwned+" "+editor.CompositionState());
                bool handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
                Check("k "+mode+" Esc in a body composition is left to the IME: the bar and the mode stay",!handled&&window.ImmersionProbeSearchOpen&&window.ReadingImmersed==immersed,"handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
                /* Korean keeps the pre-2.6.1 one Esc in the body too (b57, like the field) */
                MainWindow.FindEscapeKoreanProbe=delegate{return true;};
                composing.SetValue(editor,true); /* again: an idle pass may have refreshed the flag from the (empty) IMM */
                bool korean=window.CompositionOwnsEscape(Key.ImeProcessed);
                handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
                Check("k "+mode+" a Korean body composition does not own Esc: one Esc closes the bar, the mode stays",!korean&&handled&&!window.ImmersionProbeSearchOpen&&window.ReadingImmersed==immersed,"owns="+korean+" handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
                MainWindow.FindEscapeKoreanProbe=delegate{return false;};
                composing.SetValue(editor,false);
                window.ImmersionProbeOpenSearch();Pump();
                /* Neon r3 #1: an Esc the IME claimed (Key.ImeProcessed, e.g. a candidate list after a commit) is the IME's
                   even with no composition string, as in the find field; a plain Esc is not. */
                bool claimedIdle=window.CompositionOwnsEscape(Key.ImeProcessed);
                Check("k "+mode+" an Esc the IME claimed stays the IME's without a composition string",claimedIdle,"owns="+claimedIdle);
                bool free=!window.CompositionOwnsEscape(Key.Escape);
                handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
                Check("k "+mode+" without a composition Esc closes the bar, the mode stays",free&&handled&&!window.ImmersionProbeSearchOpen&&window.ReadingImmersed==immersed,"free="+free+" handled="+handled+" search="+window.ImmersionProbeSearchOpen+" immersed="+window.ReadingImmersed);
                if(!immersed)continue;
                composing.SetValue(editor,true);
                handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
                Check("k immersed, bar closed: a body composition keeps Esc and the mode",!handled&&window.ReadingImmersed,"handled="+handled+" immersed="+window.ReadingImmersed);
                composing.SetValue(editor,false);
                handled=Raise(window,Key.Escape,ModifierKeys.None);Pump();Pump();
                Check("k immersed: the next Esc ends immersion",handled&&!window.ReadingImmersed,"handled="+handled+" immersed="+window.ReadingImmersed);
            }
        }finally{
            composing.SetValue(editor,false);
            MainWindow.FindEscapeFocusProbe=null;MainWindow.FindEscapeKoreanProbe=null;
            if(window.ImmersionProbeSearchOpen)Call(window,"CloseSearch");
            if(window.ReadingImmersed)window.SetReadingImmersion(false);
            Pump();
        }
    }
    static void SearchPopupEscapeAndDpiMask(MainWindow window){
        Progress("r48-search-popup-escape");
        window.SetMode(true);Pump();
        var colorPopup=typeof(MainWindow).GetField("colorPopup",Members).GetValue(window) as System.Windows.Controls.Primitives.Popup;
        try{
            window.ImmersionProbeOpenSearch();Pump();
            if(colorPopup!=null)colorPopup.IsOpen=true;
            Pump();
            bool firstHandled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            bool popupClosed=colorPopup==null||!colorPopup.IsOpen;
            bool searchStayed=window.ImmersionProbeSearchOpen;
            bool secondHandled=Raise(window,Key.Escape,ModifierKeys.None);Pump();
            bool searchClosed=!window.ImmersionProbeSearchOpen;
            Check("r48 Esc closes open popup before closing find bar",firstHandled&&popupClosed&&searchStayed&&secondHandled&&searchClosed,
                "first="+firstHandled+" popupClosed="+popupClosed+" stayed="+searchStayed+" second="+secondHandled+" closed="+searchClosed);
            Call(window,"BeginViewTransition");Pump();
            var area=typeof(MainWindow).GetField("area",Members).GetValue(window) as System.Windows.Media.Visual;
            var mask=typeof(MainWindow).GetField("transitionMask",Members).GetValue(window) as System.Windows.Controls.Canvas;
            var img=mask!=null&&mask.Children.Count>0?mask.Children[0] as System.Windows.Controls.Image:null;
            var bmp=img==null?null:img.Source as System.Windows.Media.Imaging.BitmapSource;
            bool dpiOk=false;string dpiDetail="no mask";
            if(area!=null&&bmp!=null){
                System.Windows.DpiScale dpi=System.Windows.Media.VisualTreeHelper.GetDpi(area);
                dpiOk=Math.Abs(bmp.DpiX-dpi.PixelsPerInchX)<0.5&&Math.Abs(bmp.DpiY-dpi.PixelsPerInchY)<0.5;
                dpiDetail="bmp="+N(bmp.DpiX)+"x"+N(bmp.DpiY)+" win="+N(dpi.PixelsPerInchX)+"x"+N(dpi.PixelsPerInchY);
            }
            Call(window,"ClearTransitionMask");
            Check("r48 BeginViewTransition captures mask at visual DPI",dpiOk,dpiDetail);
        }finally{
            if(colorPopup!=null)colorPopup.IsOpen=false;
            if(window.ImmersionProbeSearchOpen)Call(window,"CloseSearch");
            Pump();
        }
    }
    static bool RaiseOn(UIElement target,Key key,ModifierKeys modifiers){
        var presentation=PresentationSource.FromVisual(target);
        if(presentation==null){Check("presentation source",false,"none");return false;}
        ModifierKeys? old=MainWindow.ShortcutModifiersProbe;MainWindow.ShortcutModifiersProbe=modifiers;
        try{var args=new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=Keyboard.KeyDownEvent};target.RaiseEvent(args);return args.Handled;}
        finally{MainWindow.ShortcutModifiersProbe=old;}
    }
    static bool Raise(MainWindow window,Key key,ModifierKeys modifiers){
        var presentation=PresentationSource.FromVisual(window);
        if(presentation==null){Check("presentation source",false,"none");return false;}
        ModifierKeys? old=MainWindow.ShortcutModifiersProbe;MainWindow.ShortcutModifiersProbe=modifiers;
        try{var args=new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};window.RaiseEvent(args);return args.Handled;}
        finally{MainWindow.ShortcutModifiersProbe=old;}
    }
    static bool ToggleChecked(MainWindow window){var item=typeof(MainWindow).GetField("readingImmersionToggle",Members).GetValue(window) as System.Windows.Controls.MenuItem;return item!=null&&item.IsChecked;}
    static string Describe(ImmersionChromeSnapshot c){return "top="+c.TopBar+" tabs="+c.Tabs+" ribbon="+c.Ribbon+" table="+c.TableTools+" status="+c.Status+" outline="+c.OutlineHost+"/"+c.OutlineGrip+(c.OutlineOpen?" open":"")+" search="+c.Search;}
    static bool Near(double a,double b){return Math.Abs(a-b)<=1;}
    static bool NearRect(Rect a,Rect b){return !a.IsEmpty&&!b.IsEmpty&&Near(a.Left,b.Left)&&Near(a.Top,b.Top)&&Near(a.Width,b.Width)&&Near(a.Height,b.Height);}
    static string R(Rect r){return r.IsEmpty?"empty":N(r.Left)+","+N(r.Top)+" "+N(r.Width)+"x"+N(r.Height);}
    static string N(double value){return value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);}
    static MainWindow OpenWindow(string file){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        window.Show();window.Left=-20000;window.Top=-20000;
        Call(window,"LoadFileCore",file);window.SetMode(true);window.UpdateLayout();Pump();Pump();
        return window;
    }
    static void SetHideMarkers(MainWindow window,bool hidden){
        typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,hidden);Call(window,"UpdateLivePreview");window.UpdateLayout();Pump();
    }
    static void Discard(MainWindow window){
        var busy=typeof(MainWindow).GetField("documentOperationBusy",Members);if(busy!=null)busy.SetValue(window,false);
        var text=typeof(MainWindow).GetProperty("text",Members);var saved=typeof(MainWindow).GetField("saved",Members);
        if(text!=null&&saved!=null)saved.SetValue(window,text.GetValue(window,null));
        var recovered=typeof(MainWindow).GetField("recoveredDocument",Members);if(recovered!=null)recovered.SetValue(window,false);
    }
    static object Call(MainWindow window,string name,params object[] args){
        foreach(MethodInfo method in typeof(MainWindow).GetMethods(Members))if(method.Name==name&&method.GetParameters().Length==args.Length)return method.Invoke(window,args);
        throw new MissingMethodException("MainWindow",name);
    }
    static void Check(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail==null?"":detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');}
    static void Progress(string step){try{File.AppendAllText(progressPath,step+" "+DateTime.Now.ToString("HH:mm:ss.fff")+"\r\n");}catch(Exception){}}
    static void RemoveFile(string path){try{if(File.Exists(path))File.Delete(path);}catch(Exception){}}
    static void Pump(){
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
    }
}
}
