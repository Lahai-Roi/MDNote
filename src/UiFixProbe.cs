// UI fix probe: help-document tab bar and find-box IME composition highlight (offscreen, no SendInput).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MDNote;

// --uifix-probe <outDir>
// a) The help document is opened through the same call the Help menu makes (OpenAppUsage). It must
//    never land in a tab strip the user cannot see: either a new window, or a strip that is Visible,
//    laid out (>= 24 px) and holding one item per document. Checked with "새 탭으로 보기" on and off,
//    and with a second document forced into a window whose option is off.
// b) The find field during a Korean IME composition. The composing syllable is not in TextBox.Text
//    until it is committed, so the count and the highlight have to read it before the commit, and
//    the commit itself must not count the syllable twice.
internal static class UiFixProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal static int Run(string outDir){
        string dir;
        try{dir=Path.GetFullPath(outDir);}catch(Exception){dir=outDir;}
        Directory.CreateDirectory(dir);
        string passPath=Path.Combine(dir,"uifix-PASS.txt"),failPath=Path.Combine(dir,"uifix-FAIL.txt");
        RemoveFile(passPath);RemoveFile(failPath);
        progressPath=Path.Combine(dir,"uifix-progress.txt");try{if(File.Exists(progressPath))File.Delete(progressPath);}catch(Exception){}
        Progress("start");
        var report=new StringBuilder();
        report.Append("# UiFixProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o",System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        oldWaitMs=0;actualWaitMs=0;keptWaitMs=0;
        bool all=true;
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        /* The app always runs its async UI work inside a dispatcher operation; this probe is called
           straight from Main, so without a dispatcher context an await (the large outline's
           background scan) would resume on a pool thread and fail silently (RC9Tests, FindAbuseProbe
           and LargeDocAbuseProbe install the same context). */
        var previousContext=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        try{
            string markdown=Path.Combine(dir,"uifix-document.md");
            File.WriteAllText(markdown,"# 첫 문서\n\n본문 내용입니다.\n",new UTF8Encoding(false));
            string plain=Path.Combine(dir,"uifix-find.txt");
            File.WriteAllText(plain,"목록 하나\n목 둘\n",new UTF8Encoding(false));
            /* The Help menu opens the documents through MainWindow.HelpFile: the help\ folder next to
               the exe first, the exe folder only for a copy shipped without it. Looking in the exe
               folder alone failed a0 on every build whose documents sit in help\. */
            string help=HelpDocument("MDNote 사용법.md");
            bool helpExists=File.Exists(help);
            Check(ref all,report,"a0 help document resolved the way the Help menu does",helpExists,help);

            if(helpExists){
                // a1: the option is on, so the help document has to become a second tab in this window.
                Progress("a1-window");
                MainWindow tabsOn=NewWindow();
                Progress("a1-window-made");
                Call(tabsOn,"SetOpenInTabs",true);
                tabsOn.LoadFile(markdown);
                WaitUntil(delegate{var ed=FieldValue<SourceEditor>(tabsOn,"source");return tabsOn.OpenDocumentCount==1&&ed!=null&&ed.Document.TextLength>0;},800,"a1 markdown load",ref all,report);
                Progress("a1-loaded");
                Check(ref all,report,"a1 one document before the help open",tabsOn.OpenDocumentCount==1,"documents="+tabsOn.OpenDocumentCount);
                Call(tabsOn,"OpenAppUsage");
                WaitUntil(delegate{var tabs=TabControlOf(tabsOn);return tabsOn.OpenDocumentCount>=2&&tabsOn.ContainsFile(help)&&tabs!=null&&tabs.Visibility==Visibility.Visible&&tabs.ActualHeight>=24&&tabs.Items.Count==tabsOn.OpenDocumentCount;},1600,"a1 help opened as second tab",ref all,report);
                Progress("a1-opened");
                int count=tabsOn.OpenDocumentCount;
                Check(ref all,report,"a1 help opened as a second tab in the same window",count>=2&&tabsOn.ContainsFile(help),"documents="+count+" helpInWindow="+tabsOn.ContainsFile(help));
                CheckStrip(ref all,report,"a1",tabsOn);

                // a2: the option is off, so the help document belongs to its own window.
                Progress("a2-window");
                MainWindow tabsOff=NewWindow();
                Call(tabsOff,"SetOpenInTabs",false);
                tabsOff.LoadFile(markdown);
                WaitUntil(delegate{var tabs=TabControlOf(tabsOff);return tabsOff.OpenDocumentCount==1&&tabs!=null&&tabs.Visibility==Visibility.Collapsed;},800,"a2 markdown load",ref all,report);
                Progress("a2-loaded");
                Check(ref all,report,"a2 one document with the option off",tabsOff.OpenDocumentCount==1&&TabControlOf(tabsOff).Visibility==Visibility.Collapsed,"documents="+tabsOff.OpenDocumentCount+" visibility="+TabControlOf(tabsOff).Visibility);
                Call(tabsOff,"OpenAppUsage");
                WaitUntil(delegate{return FindHelpWindow(tabsOff,help)!=null;},1800,"a2 help opened in own window",ref all,report);
                MainWindow helpWindow=FindHelpWindow(tabsOff,help);
                Check(ref all,report,"a2 option off opens the help in its own window",helpWindow!=null&&tabsOff.OpenDocumentCount==1,"helpWindow="+(helpWindow!=null)+" documentsInFirst="+tabsOff.OpenDocumentCount);
                CheckStrip(ref all,report,"a2 first",tabsOff);
                if(helpWindow!=null)CheckStrip(ref all,report,"a2 help",helpWindow);

                // a3: the invariant behind the async open - a second document in an option-off window shows the strip.
                Call(tabsOff,"CreateTab");
                WaitUntil(delegate{var tabs=TabControlOf(tabsOff);return tabsOff.OpenDocumentCount==2&&tabs!=null&&tabs.Visibility==Visibility.Visible&&tabs.ActualHeight>=24&&tabs.Items.Count==2;},400,"a3 second tab strip visible",ref all,report);
                Check(ref all,report,"a3 second document in an option-off window",tabsOff.OpenDocumentCount==2,"documents="+tabsOff.OpenDocumentCount);
                Check(ref all,report,"a3 strip is visible with the option off",TabControlOf(tabsOff).Visibility==Visibility.Visible,"visibility="+TabControlOf(tabsOff).Visibility);
                CheckStrip(ref all,report,"a3",tabsOff);

                // a4: closing back to one document while the option is off puts the strip away again.
                var documents=(IList)FieldOf(tabsOff,"documents");
                object last=documents[documents.Count-1];
                Call(tabsOff,"CloseTab",last);
                WaitUntil(delegate{var tabs=TabControlOf(tabsOff);return tabsOff.OpenDocumentCount==1&&tabs!=null&&tabs.Visibility==Visibility.Collapsed;},500,"a4 tab strip collapsed",ref all,report);
                Check(ref all,report,"a4 one document after closing the second tab",tabsOff.OpenDocumentCount==1,"documents="+tabsOff.OpenDocumentCount);
                Check(ref all,report,"a4 strip collapses for a single option-off document",TabControlOf(tabsOff).Visibility==Visibility.Collapsed,"visibility="+TabControlOf(tabsOff).Visibility);
            }
            Progress("a-done");

            // b: the find field during a Korean composition.
            MainWindow findWindow=NewWindow();
            findWindow.LoadFile(plain);
            WaitUntil(delegate{var ed=FieldValue<SourceEditor>(findWindow,"source");return findWindow.OpenDocumentCount==1&&ed!=null&&ed.Document.TextLength>0;},800,"b plain load",ref all,report);
            Call(findWindow,"ShowSearch");
            WaitUntil(delegate{var q=FieldOf(findWindow,"query") as TextBox;return q!=null&&q.IsVisible;},500,"b ShowSearch visible",ref all,report);
            TextBox box=(TextBox)FieldOf(findWindow,"query");
            Check(ref all,report,"b0 find field exists",box!=null,"box="+(box!=null));
            if(box!=null){
                box.Text="목";
                box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{var th=FieldValue<SearchHighlight>(findWindow,"sourceHighlight");return Total(CountOf(findWindow))=="2"&&th!=null&&th.GeometryCount>=2;},600,"b1 committed syllable search",ref all,report);
                string before=CountOf(findWindow);
                Check(ref all,report,"b1 count for the committed first syllable",Total(before)=="2","count="+before+" text="+box.Text);
                SearchHighlight typingHighlight=FieldValue<SearchHighlight>(findWindow,"sourceHighlight");
                int typingExtras=typingHighlight==null?-1:typingHighlight.ExtraCount;
                int typingRects=typingHighlight==null?-1:typingHighlight.GeometryCount;
                int typingStart=typingHighlight==null?-2:typingHighlight.SourceStart;
                Check(ref all,report,"b1 every visible match is highlighted while typing",typingExtras==2&&typingRects>=2&&typingStart<0,"extras="+typingExtras+" rectangles="+typingRects+" currentStart="+typingStart);
                Progress("b1-checked");
                Raise(box,TextCompositionManager.PreviewTextInputStartEvent,"록");
                WaitUntil(delegate{return Total(CountOf(findWindow))=="1";},700,"b2 composing StartEvent search",ref all,report);
                Check(ref all,report,"b2 composing syllable is not in the field text",box.Text=="목","text="+box.Text);
                string composingQuery=(string)Call(findWindow,"QueryText");
                Check(ref all,report,"b2 query text holds the composing syllable",String.Equals(composingQuery,"목록"),"query="+composingQuery);
                string composing=CountOf(findWindow);
                Check(ref all,report,"b2 count follows the composing text before commit",Total(composing)=="1","count="+composing);
                Raise(box,TextCompositionManager.PreviewTextInputUpdateEvent,"록");
                WaitUntil(delegate{var t=FieldValue<DispatcherTimer>(findWindow,"searchRefreshTimer");var ch=FieldValue<SearchHighlight>(findWindow,"sourceHighlight");return (t==null||!t.IsEnabled)&&Total(CountOf(findWindow))=="1"&&ch!=null&&ch.GeometryCount>=1;},700,"b2 composing UpdateEvent highlight",ref all,report);
                string updated=CountOf(findWindow);
                Check(ref all,report,"b2 update keeps the count on the composed word",Total(updated)=="1"&&box.Text=="목","count="+updated+" text="+box.Text);
                SearchHighlight composingHighlight=FieldValue<SearchHighlight>(findWindow,"sourceHighlight");
                int composingExtras=composingHighlight==null?-1:composingHighlight.ExtraCount;
                int composingRects=composingHighlight==null?-1:composingHighlight.GeometryCount;
                int composingStart=composingHighlight==null?-2:composingHighlight.SourceStart;
                Check(ref all,report,"b2 composing matches are highlighted before commit",composingExtras==1&&composingRects>=1&&composingStart<0,"extras="+composingExtras+" rectangles="+composingRects+" currentStart="+composingStart);
                Call(findWindow,"Find");
                WaitUntil(delegate{return CountOf(findWindow).StartsWith("1 / ",StringComparison.Ordinal);},600,"b3 Find current match",ref all,report);
                string found=CountOf(findWindow);
                SearchHighlight highlight=FieldValue<SearchHighlight>(findWindow,"sourceHighlight");
                if(highlight==null)highlight=FieldValue<SearchHighlight>(findWindow,"bodyHighlight");
                int length=highlight==null?-1:highlight.SourceLength;
                int rectangles=highlight==null?-1:highlight.GeometryCount;
                Check(ref all,report,"b3 find selects the composed match",found.StartsWith("1 / ",StringComparison.Ordinal)&&Total(found)=="1","count="+found);
                Check(ref all,report,"b3 highlight covers the composed match",length==2&&rectangles>=1,"sourceLength="+length+" rectangles="+rectangles);
                box.Text="목록";
                WaitUntil(delegate{var t=FieldValue<DispatcherTimer>(findWindow,"searchRefreshTimer");string comp=FieldOf(findWindow,"searchComposing") as string;return (t==null||!t.IsEnabled)&&String.IsNullOrEmpty(comp)&&Total(CountOf(findWindow))=="1";},600,"b4 committed word search",ref all,report);
                string committed=(string)Call(findWindow,"QueryText");
                Check(ref all,report,"b4 commit keeps one copy of the word",String.Equals(committed,"목록"),"query="+committed);
                Check(ref all,report,"b4 committed count is unchanged",Total(CountOf(findWindow))=="1","count="+CountOf(findWindow));
                FieldSet(findWindow,"searchComposing","록");FieldSet(findWindow,"searchComposingStart",1);
                string guarded=(string)Call(findWindow,"QueryText");
                FieldSet(findWindow,"searchComposing","");FieldSet(findWindow,"searchComposingStart",-1);
                Check(ref all,report,"b5 committed characters are not added twice",String.Equals(guarded,"목록"),"query="+guarded);
                box.Text="목";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(findWindow))=="2";},500,"b5 reset query to 목",ref all,report);
                FieldSet(findWindow,"searchComposing","록");FieldSet(findWindow,"searchComposingStart",1);
                string inserted=(string)Call(findWindow,"QueryText");
                FieldSet(findWindow,"searchComposing","");FieldSet(findWindow,"searchComposingStart",-1);
                Check(ref all,report,"b5 composing syllable is inserted at its start",String.Equals(inserted,"목록"),"query="+inserted);
                VerifyCompositionCommands(findWindow,box,ref all,report);
            }
            Progress("b-done");
            VerifyFindReplaceRegressions(ref all,report);
            Progress("f1-find-replace-done");
            VerifySaveAndReplaceFixes(dir,ref all,report);
            Progress("s4-save-replace-done");
            VerifyFindBarLayoutAndEscape(ref all,report);
            Progress("bh-find-bar-done");
            VerifyInlineCodeButton(ref all,report);
            Progress("c-code-button-done");
            VerifyUndoRedoToolbar(ref all,report);
            Progress("d-undo-toolbar-done");
            VerifyFunctionKeys(ref all,report);
            Progress("c-fkeys-done");
            VerifyKeyboardCompositionCommit(ref all,report);
            Progress("kbd-ime-done");
            VerifyStatusEncodingName(ref all,report);
            Progress("encoding-name-done");
            VerifyCloseSpaceAndTableCommands(ref all,report);
            Progress("g-close-space-done");
            VerifySizeCaptionFit(ref all,report);
            Progress("d-size-done");
            VerifyUndoCaretScroll(ref all,report);
            Progress("e-undo-done");
            VerifyCaretRowClear(ref all,report);
            Progress("bottom-row-done");
            VerifyOverflowAndDialogs(ref all,report);
            Progress("f-overflow-done");
            VerifyMenuSkinAndOverflow(ref all,report);
            Progress("x29-diag-done");
            VerifyFixRound(ref all,report);
            Progress("fix-round-done");
            VerifyViewBughuntRound(ref all,report);
            VerifyRound8ViewFixes(ref all,report);
            Progress("view-bughunt-done");
            VerifyOverflowStability(ref all,report);
            VerifyInkRegistryPruning(ref all,report);
            Progress("overflow-stability-done");
            VerifyOutlineAndStatusSurfaces(ref all,report);
            VerifyCurrentOutline(ref all,report);
            Progress("p2-surfaces-done");
            VerifyFolderPanelAfterSave(dir,ref all,report);
            Progress("folder-panel-done");
        }catch(Exception error){
            all=false;
            report.Append("FAIL exception: ").Append(error.ToString().Replace('\r',' ').Replace('\n',' ')).Append('\n');
        }finally{
            var open=new List<Window>();
            if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows)open.Add(candidate);
            foreach(Window candidate in open){
                try{
                    var editor=candidate as MainWindow;
                    if(editor!=null)Discard(editor);
                    candidate.Close();
                }catch(Exception){}
            }
            System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
        }
        report.Append("\nWait summary: oldFixed=").Append(oldWaitMs).Append(" ms, actual=").Append(actualWaitMs).Append(" ms, keptFixed=").Append(keptWaitMs).Append(" ms\n");
        File.WriteAllText(Path.Combine(dir,"uifix-report.txt"),report.ToString(),new UTF8Encoding(false));
        if(all){
            File.WriteAllText(passPath,"uifix-probe PASS\n"+DateTime.Now.ToString("o",System.Globalization.CultureInfo.InvariantCulture)+"\n",new UTF8Encoding(false));
            return 0;
        }
        File.WriteAllText(failPath,"uifix-probe FAIL\n",new UTF8Encoding(false));
        return 1;
    }
    static void VerifyCompositionCommands(MainWindow window,TextBox box,ref bool all,StringBuilder report){
        Call(window,"SetText","목록 목");Call(window,"ShowReplace");
        WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");var rr=FieldValue<StackPanel>(window,"replaceRow");return sh!=null&&sh.Visibility==Visibility.Visible&&rr!=null&&rr.Visibility==Visibility.Visible;},300,"review5 ShowReplace visible",ref all,report);
        var source=(SourceEditor)FieldOf(window,"source");
        box.Text="";box.CaretIndex=0;
        FieldSet(window,"searchComposing","목");FieldSet(window,"searchComposingStart",0);
        source.Select(0,0);
        Call(window,"FindNext",false);Pump();
        int first=source.SelectionStart;
        bool found=box.Text.Length==0&&source.SelectionLength==1&&source.SelectedText=="목";
        Call(window,"FindNext",false);Pump();
        int next=source.SelectionStart;
        Call(window,"FindNext",true);Pump();
        Check(ref all,report,"review5 composing-only Next/Prev navigate",found&&next>first&&source.SelectionStart==first&&source.SelectedText=="목",
            "first="+first+", next="+next+", previous="+source.SelectionStart+", text="+box.Text);
        ((TextBox)FieldOf(window,"replacement")).Text="끝";
        Call(window,"ReplaceOne");Pump();
        Check(ref all,report,"review5 ReplaceOne uses the composing match",source.Text=="끝록 목","text="+source.Text);

        Call(window,"SetText","목록 목록X");
        box.Text="목";box.CaretIndex=1;
        FieldSet(window,"searchComposing","록");FieldSet(window,"searchComposingStart",1);
        source.Select(0,0);Call(window,"Find");Pump();
        bool length=source.SelectionLength==2&&source.SelectedText=="목록";
        Call(window,"ReplaceAll");Pump();
        Check(ref all,report,"review5 ReplaceAll uses composed length",length&&source.Text=="끝 끝X","text="+source.Text+", highlightedTwo="+length);
        Call(window,"SetText","목 목");
        box.Text="";
        FieldSet(window,"searchComposing","목");FieldSet(window,"searchComposingStart",0);
        Call(window,"ReplaceAll");Pump();
        Check(ref all,report,"review5 composing-only ReplaceAll",source.Text=="끝 끝","text="+source.Text);
        FieldSet(window,"searchComposing","");FieldSet(window,"searchComposingStart",-1);
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        try{
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,true);
            foreach(bool plain in new[]{true,false})foreach(bool one in new[]{true,false}){
                FieldSet(window,"textMode",plain);
                string seed=plain?"목록 목록X":"**목록** <span style=\"color:red\">목록</span>X";
                Call(window,"SetText",seed);Call(window,"ShowReplace");Pump();
                box.Text="목";box.CaretIndex=1;
                FieldSet(window,"searchComposing","록");FieldSet(window,"searchComposingStart",1);
                ((TextBox)FieldOf(window,"replacement")).Text="완료됨";
                source.Select(0,0);
                Call(window,one?"ReplaceOne":"ReplaceAll");Pump();
                var session=FieldValue<MarkdownLivePreview.Session>(window,"livePreview");
                int[] offsets;
                string actual=plain?source.Text:session.VisibleText(out offsets);
                string expected=one?"완료됨 목록X":"완료됨 완료됨X";
                Check(ref all,report,"x8 composing Replace"+(one?"One":"All")+(plain?" TXT":" visible MD"),actual==expected&&(string)Call(window,"QueryText")=="목록"&&box.Text=="목",
                    "visible="+actual+", query="+Call(window,"QueryText")+", field="+box.Text);
                Call(window,"Undo");Pump();
                Check(ref all,report,"x8 composed replacement one-step undo",source.Text==seed,"restored="+(source.Text==seed));
            }
        }finally{typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);}
        FieldSet(window,"searchComposing","");FieldSet(window,"searchComposingStart",-1);
        // Closing the bar must also drop an IME latch the find field left in the editor. The
        // window-level hook in SourceEditor sees every WM_IME_* of this HwndSource, so a Korean
        // clause typed in the field is booked for the body too, while its result text never
        // reaches the TextArea. The stale latch made RestoreEditorHistory skip every Ctrl+Z after
        // Esc (real input 2026-10-31: the z typed into the body could not be undone). CloseSearch
        // now abandons it when no composition string is left in the context.
        Call(window,"SetText","가나다");
        source.Select(0,0);
        Call(window,"ShowSearch");
        WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh!=null&&sh.Visibility==Visibility.Visible;},300,"review5 ShowSearch visible",ref all,report);
        source.SimulateImeComposition();
        Call(window,"CloseSearch");
        WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh!=null&&sh.Visibility!=Visibility.Visible;},300,"review5 CloseSearch hidden",ref all,report);
        bool free=!source.ImeBusy&&!(bool)Call(window,"CompositionOwnsStore");
        source.Select(0,0);
        source.SelectedText="z";
        WaitUntil(delegate{return source.Text=="z가나다";},200,"review5 insert z",ref all,report);
        string dirty=source.Text;
        Call(window,"Undo");
        WaitUntil(delegate{return source.Text=="가나다";},300,"review5 undo z",ref all,report);
        Check(ref all,report,"review5 find close drops the field's IME latch and undo runs",
            free&&dirty=="z가나다"&&source.Text=="가나다",
            "free="+free+", typed=["+dirty+"], after undo=["+source.Text+"]");
    }
    /* UI bug hunt items 10, 16 and 22 (2026-10-31): the replace row at the window's 360 px minimum, the
       Aa toggle taking the keyboard out of the find field, and Escape while the table size grid or the
       colour palette is open over the bar. Bounds come from the layout, not a screenshot, so the window
       stays off the desktop; the focus check activates it on the hidden desktop, as the menu checks do. */
    static void VerifyFindBarLayoutAndEscape(ref bool all,StringBuilder report){
        Progress("bh-start");
        MainWindow window=NewWindow();
        try{
            window.SetText("alpha beta\nalpha\n");window.SetMode(true);
            WaitUntil(delegate{var ed=FieldValue<SourceEditor>(window,"source");return ed!=null&&!ed.IsReadOnly&&ed.Text=="alpha beta\nalpha\n";},800,"bh initial SetText+SetMode",ref all,report);
            Call(window,"ShowReplace");
            var host=FieldValue<Border>(window,"searchHost");
            var queryBox=FieldValue<TextBox>(window,"query");
            var entry=FieldValue<TextBox>(window,"replacement");
            var one=FieldValue<Button>(window,"replaceOneButton");
            var replaceAll=FieldValue<Button>(window,"replaceAllButton");
            var matchCaseBox=FieldValue<CheckBox>(window,"matchCase");
            var row=FieldValue<StackPanel>(window,"replaceRow");
            WaitUntil(delegate{return host!=null&&host.Visibility==Visibility.Visible&&row!=null&&row.Visibility==Visibility.Visible;},600,"bh ShowReplace visible",ref all,report);
            if(entry!=null){
                var hint=((Grid)entry.Parent).Children[1] as TextBlock;
                bool empty=hint!=null&&hint.Visibility==Visibility.Visible;
                Raise(entry,TextCompositionManager.PreviewTextInputStartEvent,"ㅎ");
                bool started=hint!=null&&hint.Visibility==Visibility.Collapsed&&entry.Text.Length==0;
                Raise(entry,TextCompositionManager.PreviewTextInputUpdateEvent,"한");
                bool updated=hint!=null&&hint.Visibility==Visibility.Collapsed&&entry.Text.Length==0;
                Raise(entry,TextCompositionManager.PreviewTextInputEvent,"한");
                entry.Text="한";
                bool committed=hint!=null&&hint.Visibility==Visibility.Collapsed;
                entry.Text="";
                bool cleared=hint!=null&&hint.Visibility==Visibility.Visible;
                Raise(entry,TextCompositionManager.PreviewTextInputUpdateEvent,"ㅎ");
                Raise(entry,TextCompositionManager.PreviewTextInputUpdateEvent,"");
                Check(ref all,report,"R5-21 replace hint follows composition, commit, clearing and cancellation",
                    empty&&started&&updated&&committed&&cleared&&hint.Visibility==Visibility.Visible,
                    "empty="+empty+" start="+started+" update="+updated+" commit="+committed+" clear="+cleared);
            }else Check(ref all,report,"R5-21 replace field exists",false,"");
            if(queryBox!=null){queryBox.Text="alpha";WaitUntil(delegate{return replaceAll!=null&&replaceAll.IsEnabled&&Total(CountOf(window))=="2";},600,"bh query alpha ready",ref all,report);}
            /* h1: Aa must not be a stop for the keyboard. Focus() is the claim a mouse click makes on a
               focusable button; it has to fail while the field keeps the keyboard, and the IsChecked
               handler must not move the focus either. */
            if(matchCaseBox!=null&&queryBox!=null){
                window.Activate();Pump();
                queryBox.Focus();Keyboard.Focus(queryBox);
                WaitUntil(delegate{return queryBox.IsKeyboardFocusWithin;},300,"bh16 queryBox keyboard focus",ref all,report);
                bool inQuery=queryBox.IsKeyboardFocusWithin;
                bool claimed=matchCaseBox.Focus();
                KeptPump(200);
                bool afterClaim=queryBox.IsKeyboardFocusWithin;
                matchCaseBox.IsChecked=true;KeptPump(400);
                bool afterToggle=queryBox.IsKeyboardFocusWithin;
                Check(ref all,report,"bh16 Aa is not a focus target and the query keeps the keyboard",
                    !matchCaseBox.Focusable&&inQuery&&!claimed&&afterClaim&&afterToggle&&!matchCaseBox.IsKeyboardFocusWithin,
                    "focusable="+matchCaseBox.Focusable+" inQuery="+inQuery+" claimed="+claimed+" afterClaim="+afterClaim+" afterToggle="+afterToggle+" aaFocus="+matchCaseBox.IsKeyboardFocusWithin);
                matchCaseBox.IsChecked=false;
                WaitUntil(delegate{return matchCaseBox.IsChecked==false;},300,"bh16 matchCase unchecked",ref all,report);
            }
            /* h2: Escape with the table size grid open over the bar - the grid goes, the bar stays. */
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen;},800,"bh22 table picker open",ref all,report);
            var picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool pickerOpened=picker!=null&&picker.IsOpen;
            RaiseKey(window,window,Key.Escape);
            WaitUntil(delegate{return picker!=null&&!picker.IsOpen;},600,"bh22 table picker closed on Escape",ref all,report);
            Check(ref all,report,"bh22 Escape closes the table grid and keeps the find bar",
                pickerOpened&&picker!=null&&!picker.IsOpen&&host!=null&&host.Visibility==Visibility.Visible,
                "opened="+pickerOpened+" grid="+(picker!=null&&picker.IsOpen)+" bar="+(host==null?"missing":host.Visibility.ToString()));
            /* h3: the same key with the colour palette open. */
            var palette=FieldValue<Popup>(window,"colorPopup");
            bool paletteOpened=false;
            if(palette!=null){
                try{palette.IsOpen=true;WaitUntil(delegate{return palette.IsOpen;},400,"bh22 color palette open",ref all,report);paletteOpened=palette.IsOpen;}
                catch(Exception failure){paletteOpened=false;report.Append("palette open failed: ").Append(OneLine(failure.Message)).Append('\n');}
            }
            RaiseKey(window,window,Key.Escape);
            WaitUntil(delegate{return palette==null||!palette.IsOpen;},500,"bh22 color palette closed on Escape",ref all,report);
            Check(ref all,report,"bh22 Escape closes the colour palette and keeps the find bar",
                paletteOpened&&palette!=null&&!palette.IsOpen&&host!=null&&host.Visibility==Visibility.Visible,
                "opened="+paletteOpened+" palette="+(palette!=null&&palette.IsOpen)+" bar="+(host==null?"missing":host.Visibility.ToString()));
            /* h4: with nothing open the same key still closes the bar. */
            RaiseKey(window,window,Key.Escape);
            WaitUntil(delegate{return host!=null&&host.Visibility==Visibility.Collapsed;},600,"bh22 find bar closed on Escape",ref all,report);
            Check(ref all,report,"bh22 Escape with no popup still closes the find bar",host!=null&&host.Visibility==Visibility.Collapsed,"bar="+(host==null?"missing":host.Visibility.ToString()));
            /* h5: the 360 px minimum window. The row has to wrap rather than run past the right edge:
               both buttons fully inside the content, enabled for the "alpha" matches, and not sitting on
               top of the replace field. */
            Call(window,"ShowReplace");
            WaitUntil(delegate{return host!=null&&host.Visibility==Visibility.Visible&&row!=null&&row.Visibility==Visibility.Visible;},500,"bh10 ShowReplace reopened",ref all,report);
            window.Width=360;window.UpdateLayout();
            var root=window.Content as FrameworkElement;
            WaitUntil(delegate{window.UpdateLayout();return root!=null&&root.ActualWidth>0&&root.ActualWidth<=365&&replaceAll!=null&&replaceAll.IsVisible&&replaceAll.ActualWidth>0&&row!=null&&row.ActualWidth>0;},1200,"bh10 360px layout settled",ref all,report);
            bool barOpen=host!=null&&host.Visibility==Visibility.Visible&&row!=null&&row.Visibility==Visibility.Visible;
            Check(ref all,report,"bh10 the replace row opens in a 360 px window",barOpen,
                "bar="+(host==null?"missing":host.Visibility.ToString())+" row="+(row==null?"missing":row.Visibility.ToString())+" width="+window.ActualWidth.ToString("0")+" content="+(root==null?-1:root.ActualWidth).ToString("0"));
            if(barOpen&&root!=null){
                Check(ref all,report,"bh10 모두 바꾸기 is fully inside and enabled at 360 px",
                    FindBarInside(replaceAll,root)&&replaceAll.IsEnabled,
                    FindBarBoundsText(replaceAll,root)+" root="+root.ActualWidth.ToString("0")+"x"+root.ActualHeight.ToString("0")+" rowWidth="+row.ActualWidth.ToString("0")+" enabled="+replaceAll.IsEnabled);
                Check(ref all,report,"bh10 바꾸기 is fully inside the window at 360 px",FindBarInside(one,root),FindBarBoundsText(one,root)+" root="+root.ActualWidth.ToString("0"));
                Check(ref all,report,"bh10 the row keeps the field and the buttons apart",!FindBarOverlap(root,entry,one,replaceAll),
                    FindBarBoundsText(entry,root)+" | "+FindBarBoundsText(one,root)+" | "+FindBarBoundsText(replaceAll,root));
            }
        }catch(Exception error){all=false;report.Append("FAIL h find-bar layout/escape exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{Discard(window);window.Close();}
    }
    static Rect FindBarBounds(FrameworkElement element,FrameworkElement root){
        if(element==null||root==null||element.ActualWidth<=0||element.ActualHeight<=0)return Rect.Empty;
        try{return new Rect(element.TransformToAncestor(root).Transform(new Point(0,0)),new Size(element.ActualWidth,element.ActualHeight));}
        catch(InvalidOperationException){return Rect.Empty;}
    }
    static bool FindBarInside(FrameworkElement element,FrameworkElement root){
        Rect bounds=FindBarBounds(element,root);
        return !bounds.IsEmpty&&element.IsVisible&&bounds.Left>=-0.5&&bounds.Top>=-0.5&&bounds.Right<=root.ActualWidth+0.5&&bounds.Bottom<=root.ActualHeight+0.5;
    }
    static string FindBarBoundsText(FrameworkElement element,FrameworkElement root){
        Rect bounds=FindBarBounds(element,root);
        if(element==null)return "missing";
        if(bounds.IsEmpty)return "no bounds";
        return "bounds="+bounds.Left.ToString("0")+","+bounds.Top.ToString("0")+" "+bounds.Width.ToString("0")+"x"+bounds.Height.ToString("0");
    }
    static bool FindBarOverlap(FrameworkElement root,FrameworkElement first,FrameworkElement second,FrameworkElement third){
        Rect a=FindBarBounds(first,root),b=FindBarBounds(second,root),c=FindBarBounds(third,root);
        if(a.IsEmpty||b.IsEmpty||c.IsEmpty)return true;
        return a.IntersectsWith(b)||a.IntersectsWith(c)||b.IntersectsWith(c);
    }
    // Two find/replace defects: a "|" typed into a replacement that lands inside a table cell used
    // to add a cell (replace one and replace all, both search paths), and a view switch with the bar
    // open used to leave the old view's count and current index until the next find action
    // (basic/live, 원문 toggle, TXT conversion).
    static void VerifyFindReplaceRegressions(ref bool all,StringBuilder report){
        Progress("f1-find-replace-start");
        MainWindow window=NewWindow();
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        try{
            Call(window,"EnsureSearchBuilt");
            var source=(SourceEditor)FieldOf(window,"source");
            var box=(TextBox)FieldOf(window,"query");
            var field=(TextBox)FieldOf(window,"replacement");
            var matchCaseBox=(CheckBox)FieldOf(window,"matchCase");
            matchCaseBox.IsChecked=false;
            string table="| a | b |\n| --- | --- |\n| alpha | beta |\n";
            string tableEscaped="| a | b |\n| --- | --- |\n| A\\|B | beta |\n";
            string tableTwo="| alpha | b |\n| --- | --- |\n| alpha | beta |\n";
            string tableTwoEscaped="| A\\|B | b |\n| --- | --- |\n| A\\|B | beta |\n";
            foreach(bool hide in new[]{true,false}){
                string mode=hide?" (basic)":" (live)";
                typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,hide);
                // W1: replace one writes "\|" into the cell.
                window.SetText(table);window.SetMode(true);
                WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},400,"f1 table SetText",ref all,report);
                Call(window,"ShowReplace");
                WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");var rr=FieldValue<StackPanel>(window,"replaceRow");return sh!=null&&sh.Visibility==Visibility.Visible&&rr!=null&&rr.Visibility==Visibility.Visible;},300,"f1 ShowReplace",ref all,report);
                box.Text="alpha";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(window))=="1";},400,"f1 query alpha 1",ref all,report);
                field.Text="A|B";
                source.Select(0,0);Call(window,"Find");
                WaitUntil(delegate{return CountOf(window)=="1 / 1";},300,"f1 Find 1/1",ref all,report);
                Call(window,"ReplaceOne");
                WaitUntil(delegate{return source.Text==tableEscaped;},400,"f1 ReplaceOne escaped",ref all,report);
                Check(ref all,report,"f1 table cell replace-one escapes the pipe"+mode,source.Text==tableEscaped,"text=["+OneLine(source.Text)+"]");
                Call(window,"Undo");
                WaitUntil(delegate{return source.Text==table;},300,"f1 Undo table",ref all,report);
                Check(ref all,report,"f1 table replace-one is one undo step"+mode,source.Text==table,"text=["+OneLine(source.Text)+"]");
                // W1: replace all escapes every cell and stays one undo step.
                window.SetText(tableTwo);window.SetMode(true);
                WaitUntil(delegate{return source.Text==tableTwo&&!source.IsReadOnly;},400,"f1 tableTwo SetText",ref all,report);
                box.Text="alpha";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(window))=="2";},400,"f1 query alpha 2",ref all,report);
                field.Text="A|B";
                Call(window,"ReplaceAll");
                WaitUntil(delegate{return source.Text==tableTwoEscaped;},500,"f1 ReplaceAll escaped",ref all,report);
                Check(ref all,report,"f1 table cells replace-all escapes every pipe"+mode,source.Text==tableTwoEscaped,"text=["+OneLine(source.Text)+"]");
                Call(window,"Undo");
                WaitUntil(delegate{return source.Text==tableTwo;},300,"f1 Undo tableTwo",ref all,report);
                Check(ref all,report,"f1 table replace-all is one undo step"+mode,source.Text==tableTwo,"text=["+OneLine(source.Text)+"]");
                // W1: a pipe that already carries a backslash is not escaped twice.
                window.SetText(table);window.SetMode(true);
                WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},400,"f1 table backslash SetText",ref all,report);
                box.Text="alpha";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(window))=="1";},400,"f1 query alpha 1 backslash",ref all,report);
                field.Text="A\\|B";
                source.Select(0,0);Call(window,"Find");
                WaitUntil(delegate{return CountOf(window)=="1 / 1";},300,"f1 Find 1/1 backslash",ref all,report);
                Call(window,"ReplaceOne");
                WaitUntil(delegate{return source.Text==tableEscaped;},400,"f1 ReplaceOne already escaped",ref all,report);
                Check(ref all,report,"f1 an escaped pipe is not escaped twice"+mode,source.Text==tableEscaped,"text=["+OneLine(source.Text)+"]");
                // W1: outside a table the pipe is written as typed.
                window.SetText("alpha beta\n");window.SetMode(true);
                WaitUntil(delegate{return source.Text=="alpha beta\n"&&!source.IsReadOnly;},400,"f1 prose SetText",ref all,report);
                box.Text="alpha";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(window))=="1";},400,"f1 query alpha prose",ref all,report);
                field.Text="A|B";
                source.Select(0,0);Call(window,"Find");
                WaitUntil(delegate{return CountOf(window)=="1 / 1";},300,"f1 Find 1/1 prose",ref all,report);
                Call(window,"ReplaceOne");
                WaitUntil(delegate{return source.Text=="A|B beta\n";},400,"f1 ReplaceOne prose",ref all,report);
                Check(ref all,report,"f1 a pipe outside a table is literal"+mode,source.Text=="A|B beta\n","text=["+OneLine(source.Text)+"]");
            }
            // W2: basic (visible text: one "alpha") to live (source: two) and back, bar open.
            // SetLiveMode(false) is the basic view (markers hidden), SetLiveMode(true) the live view.
            Call(window,"SetLiveMode",false);
            WaitUntil(delegate{return (bool)FieldOf(window,"hideMarkers");},400,"f1 SetLiveMode false",ref all,report);
            window.SetText("[링크](https://x.invalid/alpha) alpha\n");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="[링크](https://x.invalid/alpha) alpha\n"&&!source.IsReadOnly;},500,"f1 link alpha SetText",ref all,report);
            Call(window,"ShowSearch");
            WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh!=null&&sh.Visibility==Visibility.Visible;},300,"f1 ShowSearch link",ref all,report);
            box.Text="alpha";box.CaretIndex=box.Text.Length;
            WaitUntil(delegate{return Total(CountOf(window))=="1";},500,"f1 basic visible count",ref all,report);
            Check(ref all,report,"f1 basic visible count before the switch",Total(CountOf(window))=="1","count="+CountOf(window));
            source.Select(0,0);Call(window,"Find");
            WaitUntil(delegate{return CountOf(window)=="1 / 1";},300,"f1 basic Find 1/1",ref all,report);
            Check(ref all,report,"f1 basic current index after find",CountOf(window)=="1 / 1","count="+CountOf(window));
            Call(window,"SetLiveMode",true);
            WaitUntil(delegate{return CountOf(window)=="2 / 2";},500,"f1 basic to live count 2/2",ref all,report);
            Check(ref all,report,"f1 basic to live updates count and index",CountOf(window)=="2 / 2","count="+CountOf(window));
            Call(window,"SetLiveMode",false);
            WaitUntil(delegate{return CountOf(window)=="1 / 1";},500,"f1 live to basic count 1/1",ref all,report);
            Check(ref all,report,"f1 live to basic updates count and index",CountOf(window)=="1 / 1","count="+CountOf(window));
            // W2: the 원문 toggle detaches the preview, the bar must follow to the source text.
            var preview=(CheckBox)FieldOf(window,"preview");
            FieldSet(window,"loading",true);preview.IsChecked=true;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");
            WaitUntil(delegate{return CountOf(window)=="2 / 2";},500,"f1 raw toggle count 2/2",ref all,report);
            Check(ref all,report,"f1 원문 toggle updates the count",CountOf(window)=="2 / 2","count="+CountOf(window));
            FieldSet(window,"loading",true);preview.IsChecked=false;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");
            WaitUntil(delegate{return CountOf(window)=="1 / 1";},500,"f1 raw toggle back count 1/1",ref all,report);
            Check(ref all,report,"f1 원문 toggle back updates the count",CountOf(window)=="1 / 1","count="+CountOf(window));
            // W2: TXT conversion rewrites the document; the count must be the converted text's.
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null);},700,"f1 ToggleTextModeNow to TXT",ref all,report);
            int textTotal=Occurrences(source.Text,"alpha");
            Check(ref all,report,"f1 TXT conversion updates the count",Total(CountOf(window))==textTotal.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "count="+CountOf(window)+", expected="+textTotal+", text=["+OneLine(source.Text)+"]");
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&!(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null);},700,"f1 ToggleTextModeNow to MD",ref all,report);
            var session=FieldValue<MarkdownLivePreview.Session>(window,"livePreview");
            int[] offsets=null;
            bool attached=(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);
            string shown=session==null||!attached||!session.SearchHiddenMarkup?source.Text:session.VisibleText(out offsets);
            int markdownTotal=Occurrences(shown,"alpha");
            Check(ref all,report,"f1 MD conversion back updates the count",Total(CountOf(window))==markdownTotal.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "count="+CountOf(window)+", expected="+markdownTotal+", text=["+OneLine(shown)+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL f1 find/replace regression exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);
            FieldSet(window,"loading",false);
            Discard(window);window.Close();
        }
    }
    static int Occurrences(string text,string needle){
        if(String.IsNullOrEmpty(text)||String.IsNullOrEmpty(needle))return 0;
        int count=0,at=0;
        while(at<=text.Length-needle.Length){
            int found=text.IndexOf(needle,at,StringComparison.OrdinalIgnoreCase);
            if(found<0)break;
            count++;at=found+needle.Length;
        }
        return count;
    }
    /* UI bug hunt 4, save/find round (2026-10-31). Four user-visible defects: (1) 모두 바꾸기 left
       the whole document selected in TXT, live and 원문 view, so the next keystroke wiped it; (2) a
       Save As onto a file another tab or window held made a second editor for one path; (3) a
       conflict the user approved by keeping the same file name asked again; (4) the replace row had
       no keyboard command and its shortcuts were not named. The review findings of that round add
       two more: the conflict approval is a parameter of its own retry save (finding 1) and both
       replace runs refuse to write while a file open or conversion owns the document (finding 4).
       Everything runs offscreen and every fixture lives under the probe's own output folder; no
       clipboard, no native file dialog. */
    static void VerifySaveAndReplaceFixes(string dir,ref bool all,StringBuilder report){
        Progress("s4-start");
        MainWindow window=NewWindow();
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        var preview=(CheckBox)FieldOf(window,"preview");
        try{
            // 1: basic view (visible text), live view (source), 원문 (detached source), TXT.
            Call(window,"SetLiveMode",false);
            WaitUntil(delegate{return (bool)FieldOf(window,"hideMarkers");},300,"s4 SetLiveMode false",ref all,report);
            CheckReplaceAllSurface(window,"basic view",false,ref all,report);
            Call(window,"SetLiveMode",true);
            WaitUntil(delegate{return !(bool)FieldOf(window,"hideMarkers");},300,"s4 SetLiveMode true",ref all,report);
            CheckReplaceAllSurface(window,"live view",false,ref all,report);
            FieldSet(window,"loading",true);preview.IsChecked=true;FieldSet(window,"loading",false);Call(window,"SwitchSurface");
            WaitUntil(delegate{return !(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);},400,"s4 raw SwitchSurface",ref all,report);
            CheckReplaceAllSurface(window,"원문 view",true,ref all,report);
            FieldSet(window,"loading",true);preview.IsChecked=false;FieldSet(window,"loading",false);Call(window,"SwitchSurface");
            WaitUntil(delegate{return (bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);},400,"s4 raw SwitchSurface back",ref all,report);
            Call(window,"CloseSearch");
            WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh==null||sh.Visibility!=Visibility.Visible;},200,"s4 CloseSearch before TXT",ref all,report);
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null);},500,"s4 ToggleTextModeNow to TXT",ref all,report);
            CheckReplaceAllSurface(window,"TXT",false,ref all,report);
            Call(window,"CloseSearch");
            WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh==null||sh.Visibility!=Visibility.Visible;},200,"s4 CloseSearch after TXT",ref all,report);
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&!(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null);},500,"s4 ToggleTextModeNow to MD",ref all,report);
            Call(window,"SetLiveMode",true);
            WaitUntil(delegate{return !(bool)FieldOf(window,"hideMarkers");},300,"s4 SetLiveMode true viewport",ref all,report);
            CheckReplaceAllKeepsViewport(window,ref all,report);
        }catch(Exception error){
            all=false;report.Append("FAIL s4 replace-all exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);
            FieldSet(window,"loading",false);
            Discard(window);window.Close();
        }
        CheckSaveAsOntoOpenTab(dir,ref all,report);
        CheckConflictRetryOnePrompt(dir,ref all,report);
        CheckConflictApprovalNotShared(dir,ref all,report);
        CheckOpenWithEncodingSwitchesTab(dir,ref all,report);
        CheckReplaceFieldKeys(ref all,report);
        CheckReplaceRefusedWhileBusy(ref all,report);
    }
    // Item 1: one surface at a time. The caret starts inside "beta" (offset 1), so a document that
    // stays selected, a caret that moved to the end and a selection left over from a match all fail.
    static void CheckReplaceAllSurface(MainWindow window,string label,bool sourceView,ref bool all,StringBuilder report){
        var source=(SourceEditor)FieldOf(window,"source");
        var preview=(CheckBox)FieldOf(window,"preview");
        const string seed="alpha beta alpha\n";
        const string expected="X beta X\n";
        Call(window,"SetText",seed);window.SetMode(true);
        WaitUntil(delegate{return source.Document.Text==seed&&!source.IsReadOnly;},300,"s4 "+label+" SetText",ref all,report);
        if(sourceView){FieldSet(window,"loading",true);preview.IsChecked=true;FieldSet(window,"loading",false);Call(window,"SwitchSurface");WaitUntil(delegate{return !(bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);},400,"s4 "+label+" raw attach off",ref all,report);}
        Call(window,"ShowReplace");
        WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");var rr=FieldValue<StackPanel>(window,"replaceRow");return sh!=null&&sh.Visibility==Visibility.Visible&&rr!=null&&rr.Visibility==Visibility.Visible;},400,"s4 "+label+" ShowReplace",ref all,report);
        var box=(TextBox)FieldOf(window,"query");var field=(TextBox)FieldOf(window,"replacement");
        box.Text="alpha";box.CaretIndex=box.Text.Length;
        WaitUntil(delegate{return Total(CountOf(window))=="2";},500,"s4 "+label+" query alpha",ref all,report);
        field.Text="X";
        WaitUntil(delegate{return field.Text=="X";},100,"s4 "+label+" replacement X",ref all,report);
        source.Select(1,0);
        WaitUntil(delegate{return source.CaretIndex==1&&source.SelectionLength==0;},150,"s4 "+label+" caret 1",ref all,report);
        Call(window,"ReplaceAll");
        WaitUntil(delegate{return String.Equals(source.Document.Text,expected,StringComparison.Ordinal);},500,"s4 "+label+" ReplaceAll",ref all,report);
        bool replaced=String.Equals(source.Document.Text,expected,StringComparison.Ordinal);
        bool caret=source.SelectionLength==0&&source.CaretIndex==1;
        string shown=OneLine(source.Document.Text);
        Call(window,"Undo");
        WaitUntil(delegate{return String.Equals(source.Document.Text,seed,StringComparison.Ordinal);},400,"s4 "+label+" Undo",ref all,report);
        bool undone=String.Equals(source.Document.Text,seed,StringComparison.Ordinal);
        Check(ref all,report,"s4 replace-all "+label+" leaves no selection and keeps the caret",replaced&&caret,
            "text=["+shown+"] selection="+source.SelectionLength+" caret="+source.CaretIndex);
        Check(ref all,report,"s4 replace-all "+label+" is one undo step",undone,"after undo text=["+OneLine(source.Document.Text)+"]");
        if(sourceView){FieldSet(window,"loading",true);preview.IsChecked=false;FieldSet(window,"loading",false);Call(window,"SwitchSurface");WaitUntil(delegate{return (bool)typeof(MainWindow).GetProperty("LivePreviewAttached",Members).GetValue(window,null);},300,"s4 "+label+" restore live",ref all,report);}
    }
    static void FirstVisibleLine(SourceEditor source,out int line,out double top){
        line=0;top=Double.NaN;
        ICSharpCode.AvalonEdit.Rendering.TextView view=source.TextArea.TextView;
        view.EnsureVisualLines();
        if(view.VisualLines.Count==0)return;
        ICSharpCode.AvalonEdit.Rendering.VisualLine first=view.VisualLines[0];
        line=first.FirstDocumentLine.LineNumber;
        top=first.VisualTop-view.VerticalOffset;
    }
    // Item 1: the same run must not scroll the reader away (source path: whole-document replace).
    static void CheckReplaceAllKeepsViewport(MainWindow window,ref bool all,StringBuilder report){
        var source=(SourceEditor)FieldOf(window,"source");
        var builder=new StringBuilder();
        for(int i=0;i<60;i++)builder.Append("alpha line ").Append(i).Append('\n');
        string seed=builder.ToString();
        Call(window,"SetText",seed);window.SetMode(true);
        WaitUntil(delegate{return source.Document.Text==seed&&!source.IsReadOnly;},400,"s4 viewport SetText",ref all,report);
        Call(window,"ShowReplace");
        WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");var rr=FieldValue<StackPanel>(window,"replaceRow");return sh!=null&&sh.Visibility==Visibility.Visible&&rr!=null&&rr.Visibility==Visibility.Visible;},400,"s4 viewport ShowReplace",ref all,report);
        var box=(TextBox)FieldOf(window,"query");var field=(TextBox)FieldOf(window,"replacement");
        box.Text="alpha";box.CaretIndex=box.Text.Length;
        WaitUntil(delegate{return Total(CountOf(window))=="60";},500,"s4 viewport query alpha",ref all,report);
        field.Text="X";
        WaitUntil(delegate{return field.Text=="X";},100,"s4 viewport replacement X",ref all,report);
        int caret=source.Document.GetLineByNumber(40).Offset;
        source.Select(caret,0);
        WaitUntil(delegate{return source.CaretIndex==caret;},150,"s4 viewport caret 40",ref all,report);
        source.ScrollToLine(40);window.UpdateLayout();
        WaitUntil(delegate{var tv=source.TextArea.TextView;tv.EnsureVisualLines();return source.VerticalOffset>0&&tv.VisualLinesValid;},500,"s4 viewport ScrollToLine 40",ref all,report);
        double before=source.VerticalOffset;
        int lineBefore;double topBefore;FirstVisibleLine(source,out lineBefore,out topBefore);
        Call(window,"ReplaceAll");
        WaitUntil(delegate{return source.Document.Text.IndexOf("alpha",StringComparison.Ordinal)<0;},600,"s4 viewport ReplaceAll",ref all,report);
        window.UpdateLayout();
        WaitUntil(delegate{var tv=source.TextArea.TextView;return tv.VisualLinesValid;},200,"s4 viewport VisualLinesValid",ref all,report);
        double after=source.VerticalOffset;
        int lineAfter;double topAfter;FirstVisibleLine(source,out lineAfter,out topAfter);
        /* The reader's view is the first visible line and where it sits on screen. A replacement
           that rewrites the lines above the view drops their measured heights, so the scroll
           offset in pixels can change while the same text stays in the same place (11-01). */
        int expectedCaret=source.Document.GetLineByNumber(40).Offset;
        Check(ref all,report,"s4 replace-all keeps the view and the caret in place",
            lineAfter==lineBefore&&Math.Abs(topAfter-topBefore)<=1.0&&source.SelectionLength==0&&source.CaretIndex==expectedCaret,
            "first line="+lineBefore+"->"+lineAfter+", top="+topBefore.ToString("0.##")+"->"+topAfter.ToString("0.##")+", offset="+before.ToString("0.##")+"->"+after.ToString("0.##")+", caret="+caret+"->"+source.CaretIndex+" (expected="+expectedCaret+"), selection="+source.SelectionLength);
    }
    // Item 2: the Save As target is another tab's file. It must be refused with the localized
    // message before anything is written, and both tabs must survive.
    static void CheckSaveAsOntoOpenTab(string dir,ref bool all,StringBuilder report){
        string first=Path.Combine(dir,"s4-open-first.md"),second=Path.Combine(dir,"s4-open-second.md");
        File.WriteAllText(first,"first file\n",new UTF8Encoding(false));
        File.WriteAllText(second,"second file\n",new UTF8Encoding(false));
        MainWindow window=NewWindow();
        string notice=null;
        try{
            /* The field, not SetOpenInTabs: the check needs two tabs, not the user's saved option. */
            FieldSet(window,"openInTabs",true);Pump();
            window.LoadFile(first);WaitUntil(delegate{return window.OpenDocumentCount==1;},300,"s4 save-as load first",ref all,report);
            window.LoadFile(second);WaitUntil(delegate{return window.OpenDocumentCount==2;},300,"s4 save-as load second",ref all,report);
            int tabs=window.OpenDocumentCount;
            string expected=MainWindow.TranslatedText((string)FieldOf(window,"language"),"이 파일은 다른 탭이나 창에서 이미 열려 있습니다. 그 탭이나 창에서 저장해 주세요.");
            MainWindow.SaveTargetInUseNotice=delegate(string text){notice=text;};
            MainWindow.SaveTargetPicker=delegate(string name){return first;};
            bool saved=(bool)Call(window,"Save",true);
            WaitUntil(delegate{return notice!=null;},200,"s4 save-as in-use notice",ref all,report);
            bool messaged=notice!=null&&String.Equals(notice,expected,StringComparison.Ordinal);
            bool untouched=String.Equals(File.ReadAllText(first,new UTF8Encoding(false)),"first file\n",StringComparison.Ordinal);
            Check(ref all,report,"s4 save-as onto a file open in another tab is refused",
                !saved&&messaged&&untouched&&window.OpenDocumentCount==tabs,
                "saved="+saved+" notice=["+OneLine(notice)+"] expected=["+OneLine(expected)+"] first=["+OneLine(File.ReadAllText(first,new UTF8Encoding(false)))+"] tabs="+window.OpenDocumentCount+"/"+tabs);
        }catch(Exception error){
            all=false;report.Append("FAIL s4 save-as duplicate exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.SaveTargetPicker=null;MainWindow.SaveTargetInUseNotice=null;
            Discard(window);window.Close();
        }
    }
    // Item 3: approve the conflict and keep the same name; the write goes through once, and the
    // stored fingerprint follows it, so the next save of the same file does not ask again.
    static void CheckConflictRetryOnePrompt(string dir,ref bool all,StringBuilder report){
        string file=Path.Combine(dir,"s4-conflict.md");
        File.WriteAllText(file,"origin line\r\n",new UTF8Encoding(false));
        MainWindow window=NewWindow();
        try{
            window.LoadFile(file);WaitUntil(delegate{return window.OpenDocumentCount==1&&((SourceEditor)FieldOf(window,"source")).Document.TextLength>0;},300,"s4 conflict load",ref all,report);
            window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return !source.IsReadOnly;},200,"s4 conflict edit mode",ref all,report);
            string newline=(string)FieldOf(window,"documentNewline");
            source.Select(source.Document.TextLength,0);Pump();
            TypeText(source," LOCAL");
            WaitUntil(delegate{return source.Document.Text.EndsWith(" LOCAL",StringComparison.Ordinal);},250,"s4 conflict type LOCAL",ref all,report);
            Call(window,"FlushDocumentChanges");
            string expected=NormalizeNewlines(source.Document.Text,newline);
            File.WriteAllText(file,"external version\r\nsecond\r\n",new UTF8Encoding(false));
            int promptsBefore=MainWindow.ConflictPrompts;
            MainWindow.ConflictAnswer=MessageBoxResult.Yes;
            MainWindow.SaveTargetPicker=delegate(string name){return file;};
            bool saved=(bool)Call(window,"Save",false);
            int prompts=MainWindow.ConflictPrompts-promptsBefore;
            string disk=File.Exists(file)?File.ReadAllText(file,new UTF8Encoding(false)):null;
            Check(ref all,report,"s4 an approved conflict retry overwrites the same name once",
                saved&&prompts==1&&String.Equals(disk,expected,StringComparison.Ordinal),
                "saved="+saved+" prompts="+prompts+" disk=["+OneLine(disk)+"] expected=["+OneLine(expected)+"]");
            MainWindow.ConflictAnswer=null;MainWindow.SaveTargetPicker=null;
            source.Select(source.Document.TextLength,0);Pump();
            TypeText(source," AGAIN");
            WaitUntil(delegate{return source.Document.Text.EndsWith(" AGAIN",StringComparison.Ordinal);},250,"s4 conflict type AGAIN",ref all,report);
            Call(window,"FlushDocumentChanges");
            string expectedAgain=NormalizeNewlines(source.Document.Text,newline);
            int promptsBeforeAgain=MainWindow.ConflictPrompts;
            Exception error=null;bool savedAgain=false;
            try{savedAgain=(bool)Call(window,"Save",false);}catch(Exception saveError){error=saveError;}
            string diskAgain=File.Exists(file)?File.ReadAllText(file,new UTF8Encoding(false)):null;
            Check(ref all,report,"s4 the overwrite updates the fingerprint so the conflict does not return",
                error==null&&savedAgain&&MainWindow.ConflictPrompts==promptsBeforeAgain&&String.Equals(diskAgain,expectedAgain,StringComparison.Ordinal),
                "error="+(error==null?"none":OneLine(error.Message))+" saved="+savedAgain+" prompts="+(MainWindow.ConflictPrompts-promptsBeforeAgain)+" disk=["+OneLine(diskAgain)+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL s4 conflict retry exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.ConflictAnswer=null;MainWindow.SaveTargetPicker=null;
            Discard(window);window.Close();
        }
    }
    /* The conflict approval belongs to the retry, and an overlapping save is ignored. */
    static void CheckConflictApprovalNotShared(string dir,ref bool all,StringBuilder report){
        string file=Path.Combine(dir,"s4-approval.md");
        File.WriteAllText(file,"origin line\r\n",new UTF8Encoding(false));
        MainWindow window=NewWindow();
        try{
            window.LoadFile(file);WaitUntil(delegate{return window.OpenDocumentCount==1&&((SourceEditor)FieldOf(window,"source")).Document.TextLength>0;},300,"s4 approval load",ref all,report);
            window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return !source.IsReadOnly;},200,"s4 approval edit mode",ref all,report);
            string newline=(string)FieldOf(window,"documentNewline");
            source.Select(source.Document.TextLength,0);Pump();
            TypeText(source," LOCAL");
            WaitUntil(delegate{return source.Document.Text.EndsWith(" LOCAL",StringComparison.Ordinal);},250,"s4 approval type LOCAL",ref all,report);
            Call(window,"FlushDocumentChanges");
            string expected=NormalizeNewlines(source.Document.Text,newline);
            File.WriteAllText(file,"external version\r\nsecond\r\n",new UTF8Encoding(false));
            string approved=Path.GetFullPath(file);
            string approvedVersion=FileVersion.Read(approved);
            int promptsBefore=MainWindow.ConflictPrompts;
            MainWindow.ConflictAnswer=MessageBoxResult.No;
            MainWindow.SaveTargetPicker=delegate(string name){return file;};
            /* A retry save holding its Save As dialog until the counted IME result lands. */
            source.SimulateImeComposition();source.SimulateImeCommit(1);
            var retry=(System.Threading.Tasks.Task<bool>)Call(window,"RetrySaveOnDispatcher",approved,approvedVersion);
            bool waiting=retry!=null&&!retry.IsCompleted;
            /* Same turn, before that wait ends: an overlapping save is ignored. */
            var second=(System.Threading.Tasks.Task<bool>)Call(window,"SaveTaskOnDispatcher",false);
            bool secondSaved=second!=null&&second.GetAwaiter().GetResult();
            int prompts=MainWindow.ConflictPrompts-promptsBefore;
            WaitUntil(delegate{return retry!=null&&retry.IsCompleted;},1200,"s4 retry save completion",ref all,report);
            source.ResetCompositionSimulation();
            bool retried=retry!=null&&retry.IsCompleted&&retry.GetAwaiter().GetResult();
            string disk=File.Exists(file)?File.ReadAllText(file,new UTF8Encoding(false)):null;
            bool stored=typeof(MainWindow).GetField("conflictApprovedPath",Members)!=null;
            Check(ref all,report,"s4 the conflict approval is not reused by a second save",
                waiting&&!secondSaved&&prompts==0&&retried&&String.Equals(disk,expected,StringComparison.Ordinal)&&!stored,
                "waiting="+waiting+" second="+secondSaved+" prompts="+prompts+" retried="+retried+" storedField="+stored+" disk=["+OneLine(disk)+"] expected=["+OneLine(expected)+"]");
            string external="fresh external version\r\n";
            File.WriteAllText(file,external,new UTF8Encoding(false));
            int freshPromptsBefore=MainWindow.ConflictPrompts;
            var fresh=(System.Threading.Tasks.Task<bool>)Call(window,"SaveTaskOnDispatcher",false);
            WaitUntil(delegate{return fresh!=null&&fresh.IsCompleted;},1200,"s4 fresh save completion",ref all,report);
            bool freshSaved=fresh!=null&&fresh.IsCompleted&&fresh.GetAwaiter().GetResult();
            int freshPrompts=MainWindow.ConflictPrompts-freshPromptsBefore;
            string freshDisk=File.Exists(file)?File.ReadAllText(file,new UTF8Encoding(false)):null;
            Check(ref all,report,"s4 the completed retry does not share its approval with a fresh save",
                fresh!=null&&fresh.IsCompleted&&!freshSaved&&freshPrompts==1&&String.Equals(freshDisk,external,StringComparison.Ordinal),
                "saved="+freshSaved+" prompts="+freshPrompts+" disk=["+OneLine(freshDisk)+"] expected=["+OneLine(external)+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL s4 conflict approval exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.ConflictAnswer=null;MainWindow.SaveTargetPicker=null;
            try{((SourceEditor)FieldOf(window,"source")).ResetCompositionSimulation();}catch(Exception){}
            Discard(window);window.Close();
        }
    }
    // Item 2, open-with-encoding half: the queued explicit-encoding open of a file this window
    // already holds switches to that tab (user rule A26) instead of reading a second copy.
    static void CheckOpenWithEncodingSwitchesTab(string dir,ref bool all,StringBuilder report){
        string first=Path.Combine(dir,"s4-encoding-first.md"),second=Path.Combine(dir,"s4-encoding-second.md");
        File.WriteAllText(first,"encoding first\n",new UTF8Encoding(false));
        File.WriteAllText(second,"encoding second\n",new UTF8Encoding(false));
        MainWindow window=NewWindow();
        try{
            /* The field, not SetOpenInTabs: the check needs two tabs, not the user's saved option. */
            FieldSet(window,"openInTabs",true);Pump();
            window.LoadFile(first);WaitUntil(delegate{return window.OpenDocumentCount==1;},300,"s4 encoding load first",ref all,report);
            window.LoadFile(second);WaitUntil(delegate{return window.OpenDocumentCount==2;},300,"s4 encoding load second",ref all,report);
            int tabs=window.OpenDocumentCount;
            EnqueueEncodingOpen(window,first,65001);
            bool finished=WaitForOpenQueue(window,10000);
            WaitUntil(delegate{return String.Equals((string)FieldOf(window,"path"),Path.GetFullPath(first),StringComparison.OrdinalIgnoreCase);},400,"s4 encoding active tab switched to first",ref all,report);
            string activePath=(string)FieldOf(window,"path");
            Exception error=(Exception)FieldOf(window,"LastFileOpenError");
            Check(ref all,report,"s4 open-with-encoding switches to the tab that holds the file",
                finished&&error==null&&window.OpenDocumentCount==tabs&&String.Equals(activePath,Path.GetFullPath(first),StringComparison.OrdinalIgnoreCase),
                "finished="+finished+" error="+(error==null?"none":OneLine(error.Message))+" tabs="+window.OpenDocumentCount+"/"+tabs+" active=["+activePath+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL s4 encoding switch exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            Discard(window);window.Close();
        }
    }
    // Item 4: Enter / Alt+R / Alt+A in the replace field, the IME guard, and the tooltips that name
    // the shortcuts. A key the IME owns or a composing syllable must never run a replace.
    static void CheckReplaceFieldKeys(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            window.SetText("alpha alpha alpha\n");window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.Text=="alpha alpha alpha\n"&&!source.IsReadOnly;},400,"s4 replaceKeys SetText",ref all,report);
            Call(window,"ShowReplace");
            var box=(TextBox)FieldOf(window,"query");var field=(TextBox)FieldOf(window,"replacement");
            var one=FieldValue<Button>(window,"replaceOneButton");var allButton=FieldValue<Button>(window,"replaceAllButton");
            WaitUntil(delegate{var rr=FieldValue<StackPanel>(window,"replaceRow");return rr!=null&&rr.Visibility==Visibility.Visible;},400,"s4 replaceKeys ShowReplace",ref all,report);
            box.Text="alpha";box.CaretIndex=box.Text.Length;
            WaitUntil(delegate{return Total(CountOf(window))=="3";},500,"s4 replaceKeys query alpha 3",ref all,report);
            field.Text="X";
            WaitUntil(delegate{return field.Text=="X";},100,"s4 replaceKeys replacement X",ref all,report);
            source.Select(0,0);
            WaitUntil(delegate{return source.CaretIndex==0;},100,"s4 replaceKeys select 0",ref all,report);
            RaiseTextKey(field,window,Key.Enter);
            WaitUntil(delegate{return String.Equals(source.Document.Text,"X alpha alpha\n",StringComparison.Ordinal);},500,"s4 replaceKeys Enter replace",ref all,report);
            bool enter=String.Equals(source.Document.Text,"X alpha alpha\n",StringComparison.Ordinal)&&String.Equals(source.SelectedText,"alpha",StringComparison.Ordinal);
            FieldSet(window,"replaceComposing","록");FieldSet(window,"replaceComposingStart",0);
            RaiseTextKey(field,window,Key.Enter);RaiseTextKey(field,window,Key.ImeProcessed);KeptPump(300);
            bool composing=String.Equals(source.Document.Text,"X alpha alpha\n",StringComparison.Ordinal);
            FieldSet(window,"replaceComposing","");FieldSet(window,"replaceComposingStart",-1);
            Call(window,"SetText","alpha alpha\n");window.SetMode(true);
            WaitUntil(delegate{return source.Document.Text=="alpha alpha\n"&&!source.IsReadOnly;},300,"s4 replaceKeys SetText Alt+A",ref all,report);
            box.Text="alpha";box.CaretIndex=box.Text.Length;
            WaitUntil(delegate{return Total(CountOf(window))=="2";},500,"s4 replaceKeys query alpha 2 Alt+A",ref all,report);
            field.Text="X";
            ModifierKeys? oldModifiers=MainWindow.ShortcutModifiersProbe;
            MainWindow.ShortcutModifiersProbe=ModifierKeys.Alt;
            RaiseTextKey(field,window,Key.A);
            MainWindow.ShortcutModifiersProbe=oldModifiers;
            WaitUntil(delegate{return String.Equals(source.Document.Text,"X X\n",StringComparison.Ordinal);},500,"s4 replaceKeys Alt+A replace",ref all,report);
            bool altAll=String.Equals(source.Document.Text,"X X\n",StringComparison.Ordinal);
            Call(window,"SetText","alpha alpha\n");window.SetMode(true);
            WaitUntil(delegate{return source.Document.Text=="alpha alpha\n"&&!source.IsReadOnly;},300,"s4 replaceKeys SetText Alt+R",ref all,report);
            box.Text="alpha";box.CaretIndex=box.Text.Length;
            WaitUntil(delegate{return Total(CountOf(window))=="2";},500,"s4 replaceKeys query alpha 2 Alt+R",ref all,report);
            field.Text="X";
            oldModifiers=MainWindow.ShortcutModifiersProbe;
            MainWindow.ShortcutModifiersProbe=ModifierKeys.Alt;
            RaiseTextKey(field,window,Key.R);
            MainWindow.ShortcutModifiersProbe=oldModifiers;
            WaitUntil(delegate{return String.Equals(source.Document.Text,"X alpha\n",StringComparison.Ordinal);},500,"s4 replaceKeys Alt+R replace",ref all,report);
            bool altOne=String.Equals(source.Document.Text,"X alpha\n",StringComparison.Ordinal);
            string oneTip=one==null?"":Convert.ToString(one.ToolTip);
            string allTip=allButton==null?"":Convert.ToString(allButton.ToolTip);
            bool tips=oneTip.IndexOf("Enter",StringComparison.Ordinal)>=0&&oneTip.IndexOf("Alt+R",StringComparison.Ordinal)>=0&&allTip.IndexOf("Alt+A",StringComparison.Ordinal)>=0;
            Check(ref all,report,"s4 Enter in the replace field replaces and steps to the next match",enter,
                "text=["+OneLine(source.Document.Text)+"] selection=["+source.SelectedText+"]");
            Check(ref all,report,"s4 Enter does not run a replace while the field composes",composing,
                "text=["+OneLine(source.Document.Text)+"]");
            Check(ref all,report,"s4 Alt+A replaces every match",altAll,"text=["+OneLine(source.Document.Text)+"]");
            Check(ref all,report,"s4 Alt+R replaces the current match",altOne,"text=["+OneLine(source.Document.Text)+"]");
            Check(ref all,report,"s4 replace buttons name their shortcuts",tips,"one=["+oneTip+"] all=["+allTip+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL s4 replace keys exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.ShortcutModifiersProbe=null;
            Discard(window);window.Close();
        }
    }
    /* Finding 4: a file open or a save's mode conversion owns the document (documentOperationBusy).
       Both replace runs must do nothing then and the two buttons must read as disabled; the field's
       Enter/Alt+A/Alt+R go through the same entries, so they are covered by the same guard. */
    static void CheckReplaceRefusedWhileBusy(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            window.SetText("alpha alpha\n");window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.Text=="alpha alpha\n"&&!source.IsReadOnly;},400,"s4 busy SetText",ref all,report);
            Call(window,"ShowReplace");
            var box=(TextBox)FieldOf(window,"query");var field=(TextBox)FieldOf(window,"replacement");
            var one=FieldValue<Button>(window,"replaceOneButton");var allButton=FieldValue<Button>(window,"replaceAllButton");
            WaitUntil(delegate{var rr=FieldValue<StackPanel>(window,"replaceRow");return rr!=null&&rr.Visibility==Visibility.Visible;},400,"s4 busy ShowReplace",ref all,report);
            box.Text="alpha";box.CaretIndex=box.Text.Length;
            WaitUntil(delegate{return Total(CountOf(window))=="2"&&one!=null&&allButton!=null&&one.IsEnabled&&allButton.IsEnabled;},500,"s4 busy query alpha 2",ref all,report);
            field.Text="X";
            WaitUntil(delegate{return field.Text=="X";},100,"s4 busy replacement X",ref all,report);
            source.Select(0,0);
            WaitUntil(delegate{return source.CaretIndex==0;},100,"s4 busy select 0",ref all,report);
            bool lit=one!=null&&allButton!=null&&one.IsEnabled&&allButton.IsEnabled;
            FieldSet(window,"documentOperationBusy",true);
            Call(window,"LayoutMode");
            WaitUntil(delegate{return one!=null&&allButton!=null&&!one.IsEnabled&&!allButton.IsEnabled;},200,"s4 busy disabled buttons",ref all,report);
            bool off=one!=null&&allButton!=null&&!one.IsEnabled&&!allButton.IsEnabled;
            Call(window,"ReplaceAll");KeptPump(300);
            bool allRefused=String.Equals(source.Document.Text,"alpha alpha\n",StringComparison.Ordinal);
            ModifierKeys? oldModifiers=MainWindow.ShortcutModifiersProbe;
            MainWindow.ShortcutModifiersProbe=ModifierKeys.Alt;
            RaiseTextKey(field,window,Key.A);
            MainWindow.ShortcutModifiersProbe=oldModifiers;
            KeptPump(300);
            bool keyRefused=String.Equals(source.Document.Text,"alpha alpha\n",StringComparison.Ordinal);
            RaiseTextKey(field,window,Key.Enter);KeptPump(300);
            bool enterRefused=String.Equals(source.Document.Text,"alpha alpha\n",StringComparison.Ordinal);
            FieldSet(window,"documentOperationBusy",false);
            Call(window,"LayoutMode");
            WaitUntil(delegate{return one!=null&&allButton!=null&&one.IsEnabled&&allButton.IsEnabled;},200,"s4 busy re-enabled buttons",ref all,report);
            bool back=one!=null&&allButton!=null&&one.IsEnabled&&allButton.IsEnabled;
            Check(ref all,report,"s4 replace is refused and disabled while a document operation runs",
                lit&&off&&allRefused&&keyRefused&&enterRefused&&back,
                "lit="+lit+" off="+off+" allRefused="+allRefused+" keyRefused="+keyRefused+" enterRefused="+enterRefused+" back="+back);
        }catch(Exception error){
            all=false;report.Append("FAIL s4 replace busy exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.ShortcutModifiersProbe=null;
            FieldSet(window,"documentOperationBusy",false);
            Discard(window);window.Close();
        }
    }
    // The key event the field's own handler sees (bubbling KeyDown, not the window's PreviewKeyDown).
    static void RaiseTextKey(UIElement target,Visual visual,Key key){
        var presentation=PresentationSource.FromVisual(visual);
        if(presentation==null)return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=Keyboard.KeyDownEvent});
    }
    static string NormalizeNewlines(string value,string newline){
        if(value==null)return null;
        if(String.IsNullOrEmpty(newline)||newline=="\n")return value.Replace("\r\n","\n").Replace('\r','\n');
        if(newline=="\r\n")return value.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n");
        return value.Replace("\r\n","\r").Replace('\n','\r');
    }
    // The app's own queued open path, shaped like the "인코딩을 지정하여 열기" menu entry.
    static void EnqueueEncodingOpen(MainWindow window,string path,int? codePage){
        Type operation=typeof(MainWindow).GetNestedType("FileOperation",Members);
        if(operation==null)throw new MissingMemberException("probe: MainWindow has no nested FileOperation");
        object item=Activator.CreateInstance(operation,true);
        operation.GetField("Name",Members).SetValue(item,path);
        operation.GetField("CodePage",Members).SetValue(item,codePage);
        MethodInfo enqueue=typeof(MainWindow).GetMethod("EnqueueFileOperation",Members);
        if(enqueue==null)throw new MissingMemberException("probe: MainWindow has no EnqueueFileOperation");
        enqueue.Invoke(window,new object[]{item});
    }
    static bool WaitForOpenQueue(MainWindow window,int timeoutMilliseconds){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        FieldInfo running=typeof(MainWindow).GetField("fileOpenRunning",Members);
        while(watch.ElapsedMilliseconds<timeoutMilliseconds){
            Pump();
            if(running!=null&&!Object.Equals(running.GetValue(window),true))return true;
            System.Threading.Thread.Sleep(10);
        }
        return false;
    }
    // The inline-code toolbar button must be lit exactly where the caret is inside an inline code
    // run. A caret one step past the closing backtick is outside it (the hidden closing run draws
    // on the pair's inside, which the old rule reported as code), and F7 on a selected word must
    // leave the button on only while the caret stays in the new run.
    static void VerifyInlineCodeButton(ref bool all,StringBuilder report){
        Progress("c1-code-start");
        MainWindow window=NewWindow();
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        try{
            var source=(SourceEditor)FieldOf(window,"source");
            var button=(Button)FieldOf(window,"codeButton");
            const string body="seed `code` tail\n";
            foreach(bool hide in new[]{true,false}){
                typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,hide);
                window.SetText(body);window.SetMode(true);
                WaitUntil(delegate{return source.Document.Text==body&&!source.IsReadOnly;},400,"c1 inline SetText",ref all,report);
                int open=body.IndexOf('`'),close=body.IndexOf('`',open+1);
                var boxes=new List<string>();
                source.Select(open+3,0);WaitUntil(delegate{return Object.Equals(button.Tag,"Active");},200,"c1 code inside active",ref all,report);bool inside=Object.Equals(button.Tag,"Active");boxes.Add("inside="+inside);
                source.Select(close+1,0);WaitUntil(delegate{return !Object.Equals(button.Tag,"Active");},200,"c1 code afterClose cleared",ref all,report);bool after=Object.Equals(button.Tag,"Active");boxes.Add("afterClose="+after);
                source.Select(open,0);Pump();oldWaitMs+=200;bool before=Object.Equals(button.Tag,"Active");boxes.Add("beforeOpen="+before);
                source.Select(body.Length-1,0);Pump();oldWaitMs+=200;bool lineEnd=Object.Equals(button.Tag,"Active");boxes.Add("lineEnd="+lineEnd);
                Check(ref all,report,"c1 inline code button follows the caret"+(hide?" (markers hidden)":" (markers shown)"),
                    inside&&!after&&!before&&!lineEnd,String.Join(", ",boxes.ToArray()));
            }
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,true);
            // F7 on a selected word: the caret lands inside the new run, then leaves it.
            window.SetText("seed word tail\n");window.SetMode(true);
            WaitUntil(delegate{return source.Document.Text=="seed word tail\n"&&!source.IsReadOnly;},400,"c1 F7 SetText",ref all,report);
            source.Select(5,4);WaitUntil(delegate{return source.SelectionStart==5&&source.SelectionLength==4;},200,"c1 F7 select word",ref all,report);
            RaiseFunctionKey(window,Key.F7);
            WaitUntil(delegate{return source.Text.Contains("`word`")&&Object.Equals(button.Tag,"Active");},350,"c1 F7 applied and active",ref all,report);
            string applied=source.Text;
            bool lit=Object.Equals(button.Tag,"Active");
            source.Select(source.Document.TextLength-1,0);
            WaitUntil(delegate{return !Object.Equals(button.Tag,"Active");},250,"c1 F7 cleared outside run",ref all,report);
            bool cleared=!Object.Equals(button.Tag,"Active");
            Check(ref all,report,"c1 F7 inline code lights the button only inside the run",applied.Contains("`word`")&&lit&&cleared,
                "text=["+OneLine(applied)+"] lit="+lit+" cleared="+cleared+" tag="+button.Tag);
        }catch(Exception error){
            all=false;report.Append("FAIL c inline code button exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);Discard(window);window.Close();}
    }
    // The undo/redo toolbar buttons follow the document history, not keyboard focus: clicking a
    // menu or the find field must not gray them, and pressing one while focus is elsewhere still
    // undoes the document and hands the keyboard back to the editor.
    static void VerifyUndoRedoToolbar(ref bool all,StringBuilder report){
        Progress("d1-undo-start");
        MainWindow window=NewWindow();
        try{
            window.SetText("seed");window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            var undo=(Button)FieldOf(window,"undoButton");var redo=(Button)FieldOf(window,"redoButton");
            WaitUntil(delegate{return source.Text=="seed"&&!source.IsReadOnly;},400,"d1 undo toolbar SetText",ref all,report);
            source.Select(source.Document.TextLength,0);source.Focus();
            WaitUntil(delegate{return source.CaretIndex==4;},150,"d1 undo caret end",ref all,report);
            source.TextArea.PerformTextInput("abc");
            WaitUntil(delegate{return source.Text=="seedabc"&&undo.IsEnabled;},350,"d1 undo PerformTextInput abc",ref all,report);
            bool typed=source.Text=="seedabc"&&undo.IsEnabled;
            Call(window,"ShowSearch");
            WaitUntil(delegate{var q=FieldOf(window,"query") as TextBox;return q!=null&&q.IsVisible;},300,"d1 undo ShowSearch",ref all,report);
            var box=(TextBox)FieldOf(window,"query");
            box.Focus();Keyboard.Focus(box);
            WaitUntil(delegate{return box.IsKeyboardFocusWithin;},250,"d1 undo query focus",ref all,report);
            bool inField=undo.IsEnabled&&!redo.IsEnabled;
            MenuItem first=null;
            var menu=window.ToolbarMenu();
            if(menu!=null&&menu.Items.Count>0)first=menu.Items[0] as MenuItem;
            if(first!=null){first.IsSubmenuOpen=true;Pump();oldWaitMs+=250;}
            bool inMenu=undo.IsEnabled&&!redo.IsEnabled;
            if(first!=null){first.IsSubmenuOpen=false;WaitUntil(delegate{return !first.IsSubmenuOpen;},150,"d1 undo submenu close",ref all,report);}
            undo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            WaitUntil(delegate{return source.Text=="seed"&&redo.IsEnabled&&!undo.IsEnabled&&source.TextArea.IsKeyboardFocusWithin;},350,"d1 undo click restored text and focus",ref all,report);
            bool undone=source.Text=="seed";
            bool enabledAfter=redo.IsEnabled&&!undo.IsEnabled;
            bool focused=source.TextArea.IsKeyboardFocusWithin;
            Call(window,"CloseSearch");
            WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh!=null&&sh.Visibility!=Visibility.Visible;},150,"d1 undo CloseSearch",ref all,report);
            redo.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            WaitUntil(delegate{return source.Text=="seedabc";},300,"d1 redo click",ref all,report);
            bool redone=source.Text=="seedabc";
            Check(ref all,report,"d1 undo/redo buttons follow the history without focus",typed&&inField&&inMenu&&undone&&enabledAfter&&focused&&redone,
                "typed="+typed+" inField="+inField+" inMenu="+inMenu+" undone="+undone+" flags="+enabledAfter+" focusBack="+focused+" redone="+redone
                +" text=["+OneLine(source.Text)+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL d undo/redo toolbar exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{Discard(window);window.Close();}
    }
    // The strip the user can see: 2+ documents require Visible, laid out at its real height, one item each.
    static void CheckStrip(ref bool all,StringBuilder report,string name,MainWindow window){
        var tabs=TabControlOf(window);
        int documents=window.OpenDocumentCount;
        bool visible=tabs!=null&&tabs.Visibility==Visibility.Visible;
        double height=tabs==null?0:tabs.ActualHeight;
        int items=tabs==null?-1:tabs.Items.Count;
        bool ok=documents<2||(visible&&height>=24&&items==documents);
        Check(ref all,report,name+" tab strip shows every document",ok,"documents="+documents+" visible="+visible+" height="+height.ToString("0.0")+" items="+items);
    }
    static string OneLine(string value){return value==null?"":value.Replace("\r"," ").Replace("\n","|");}
    static void ResetDocument(MainWindow window,string body,ref bool all,StringBuilder report){
        window.SetText(body);window.SetMode(true);
        var source=(SourceEditor)FieldOf(window,"source");
        WaitUntil(delegate{return source!=null&&!source.IsReadOnly&&source.Text==body;},300,"c1 ResetDocument",ref all,report);
        string clean=(string)typeof(MainWindow).GetProperty("text",Members).GetValue(window,null);
        FieldSet(window,"saved",clean);FieldSet(window,"recoveredDocument",false);
        // Strictly inside the word: a caret at a word edge is the "style for the text typed
        // next" case (ToggleInlineAtEdge writes nothing until the first input), so the F-key
        // and toolbar outputs would both equal the body and prove nothing.
        source.Select(source.Document.GetLineByNumber(3).Offset+1,0);
    }
    static void RaiseFunctionKey(MainWindow window,Key key){
        var source=(SourceEditor)FieldOf(window,"source");
        KeyEventArgs args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(source),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        source.TextArea.RaiseEvent(args);
    }
    static string RunFunctionKey(MainWindow window,string body,Key key,ref bool all,StringBuilder report){
        ResetDocument(window,body,ref all,report);
        var source=(SourceEditor)FieldOf(window,"source");
        RaiseFunctionKey(window,key);
        WaitUntil(delegate{return !String.Equals(source.Text,body,StringComparison.Ordinal);},350,"c1 RunFunctionKey "+key,ref all,report);
        return source.Text;
    }
    static string RunToolbarControl(MainWindow window,string body,string field,ref bool all,StringBuilder report){
        ResetDocument(window,body,ref all,report);
        var source=(SourceEditor)FieldOf(window,"source");
        var control=(FrameworkElement)FieldOf(window,field);
        var button=control as Button;var item=control as MenuItem;
        if(button!=null)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        else if(item!=null)item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WaitUntil(delegate{return !String.Equals(source.Text,body,StringComparison.Ordinal);},350,"c1 RunToolbarControl "+field,ref all,report);
        return source.Text;
    }
    // B3: every default F-key runs the control the toolbar runs, not a second copy of the command.
    static void VerifyFunctionKeys(ref bool all,StringBuilder report){
        Progress("c1-start");
        MainWindow window=NewWindow();
        try{
            const string body="# 첫 제목\n\n본문 한 줄\n\n본문 둘째 줄\n";
            string[] labels={"F3 heading","F4 list","F5 task","F6 quote","F7 inline code","F8 code block"};
            Key[] keys={Key.F3,Key.F4,Key.F5,Key.F6,Key.F7,Key.F8};
            string[] controls={"headingButton","listButton","taskButton","quoteButton","codeButton","blockButton"};
            for(int i=0;i<keys.Length;i++){
                Progress("c1-"+labels[i]);
                string keyText=RunFunctionKey(window,body,keys[i],ref all,report);
                string toolText=RunToolbarControl(window,body,controls[i],ref all,report);
                Check(ref all,report,"c1 "+labels[i]+" runs the toolbar command",keyText==toolText&&!String.Equals(keyText,body,StringComparison.Ordinal),"key='"+OneLine(keyText)+"' toolbar='"+OneLine(toolText)+"'");
            }
            ResetDocument(window,body,ref all,report);
            var outline=(TreeView)FieldOf(window,"outline");
            bool beforeOutline=outline.Visibility==Visibility.Visible;
            RaiseFunctionKey(window,Key.F10);
            WaitUntil(delegate{return (outline.Visibility==Visibility.Visible)!=beforeOutline;},350,"c1 F10 toggle outline",ref all,report);
            bool afterOutline=outline.Visibility==Visibility.Visible;
            Check(ref all,report,"c1 F10 toggles the outline like its toolbar button",afterOutline!=beforeOutline,"before="+beforeOutline+" after="+afterOutline);
            // Ctrl+B / Ctrl+I: the shortcut path needs a real modifier state, so the same command
            // it calls is driven here (the key handler is the one tested above).
            ResetDocument(window,body,ref all,report);
            var source=(SourceEditor)FieldOf(window,"source");
            source.Select(source.Document.GetLineByNumber(3).Offset,2);
            Call(window,"ToggleFormat","bold");
            WaitUntil(delegate{return source.Text.Contains("**본문**");},300,"c2 bold toggle",ref all,report);
            bool bold=source.Text.Contains("**본문**");
            ResetDocument(window,body,ref all,report);
            source=(SourceEditor)FieldOf(window,"source");
            source.Select(source.Document.GetLineByNumber(3).Offset,2);
            Call(window,"ToggleFormat","italic");
            WaitUntil(delegate{return source.Text.Contains("*본문*");},300,"c2 italic toggle",ref all,report);
            Check(ref all,report,"c2 bold and italic commands still wrap the selection",bold&&source.Text.Contains("*본문*"),"bold="+bold+" text="+OneLine(source.Text));
        }catch(Exception error){all=false;report.Append("FAIL c function keys exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{Discard(window);window.Close();}
    }
    /* 2026-10-31 bug hunt 1: a keyboard command that opens the find bar or moves the focus used to
       lose a live IME composition (AvalonEdit cancels it from LostKeyboardFocus). Ctrl+F and an F-key
       (F5 = 글자 크기 선택, which focuses the size box) are raised through the window's own
       PreviewKeyDown handler while a counted IME result is pending. The commit request must name the
       body caret, and the command must wait until the result lands in the document before opening
       the new control. Keyboard.Modifiers cannot be set from a probe, so the handler's
       ShortcutModifiersProbe seam supplies Ctrl; KeyboardCommandFocus stands in for the body's
       keyboard focus (the same seam pattern as FunctionKeyFocus). */
    static void VerifyKeyboardCompositionCommit(ref bool all,StringBuilder report){
        Progress("kbd-ime-start");
        MainWindow window=NewWindow();
        var oldProfile=ShortcutStore.Current;
        var oldFocus=MainWindow.KeyboardCommandFocus;
        var oldShortcutFocus=MainWindow.FunctionKeyFocus;
        var oldModifiers=MainWindow.ShortcutModifiersProbe;
        try{
            window.SetText("가나");window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            MainWindow.FunctionKeyFocus=delegate{return source.TextArea;};
            WaitUntil(delegate{return source.Text=="가나"&&!source.IsReadOnly;},300,"k1 SetText",ref all,report);
            source.Select(source.Document.TextLength,0);
            WaitUntil(delegate{return source.CaretIndex==2;},120,"k1 caret end",ref all,report);
            MainWindow.KeyboardCommandFocus=delegate{return true;};
            /* k1: Ctrl+F through the window's key handler; the find field takes the keyboard next. */
            source.SimulateImeCommit(1);
            int requests=source.CompositionRequests,caret=source.CaretIndex;
            MainWindow.ShortcutModifiersProbe=ModifierKeys.Control;
            RaiseKey(window,window,Key.F);MainWindow.ShortcutModifiersProbe=oldModifiers;
            bool asked=source.CompositionRequests>requests&&source.CompositionRequestCaret==caret;
            var host=FieldValue<Border>(window,"searchHost");
            bool barWaited=host!=null&&host.Visibility!=Visibility.Visible&&source.Text=="가나";
            Keyboard.ClearFocus();
            bool adopted=source.AcceptLateImeCommit("다");
            WaitUntil(delegate{return host!=null&&host.Visibility==Visibility.Visible;},150,"k1 find opens after commit",ref all,report);
            Check(ref all,report,"k1 Ctrl+F commits the composing syllable before the find bar takes focus",
                asked&&adopted&&barWaited&&host.Visibility==Visibility.Visible&&source.Text=="가나다",
                "asked="+asked+" adopted="+adopted+" waited="+barWaited+" text=["+OneLine(source.Text)+"]");
            Call(window,"CloseSearch");
            WaitUntil(delegate{return host==null||host.Visibility!=Visibility.Visible;},150,"k1 CloseSearch",ref all,report);
            /* k2: an F-key that moves the focus (F5 = 글자 크기 선택) through the same handler. */
            ShortcutGesture sizeKey;ShortcutProfile withSize;string conflict;
            if(!ShortcutGesture.TryCreate(ModifierKeys.None,Key.F5,out sizeKey)||
               !oldProfile.TrySetBinding("format.fontSize",0,sizeKey,true,out withSize,out conflict))
                throw new InvalidOperationException("Cannot assign F5 to font size for k2");
            ShortcutStore.Apply(withSize);
            Keyboard.ClearFocus();
            MainWindow.ShortcutModifiersProbe=ModifierKeys.None;
            source.SimulateImeCommit(1);
            requests=source.CompositionRequests;caret=source.CaretIndex;
            RaiseFunctionKey(window,Key.F5);
            bool fAsked=source.CompositionRequests>requests&&source.CompositionRequestCaret==caret;
            var sizes=FieldValue<ComboBox>(window,"sizes");
            var overflow=FieldValue<ContextMenu>(window,"ribbonOverflowMenu");
            Func<bool> sizeOpened=delegate{return sizes!=null&&sizes.IsDropDownOpen||overflow!=null&&overflow.IsOpen;};
            bool sizeWaited=!sizeOpened()&&source.Text=="가나다";
            Keyboard.ClearFocus();
            bool fAdopted=source.AcceptLateImeCommit("라");
            WaitUntil(sizeOpened,150,"k2 size chooser opens after commit",ref all,report);
            Check(ref all,report,"k2 an F-key that moves the focus commits the composing syllable first",
                fAsked&&fAdopted&&sizeWaited&&sizeOpened()&&source.Text=="가나다라",
                "asked="+fAsked+" adopted="+fAdopted+" waited="+sizeWaited+" text=["+OneLine(source.Text)+"]");
            if(sizes!=null)sizes.IsDropDownOpen=false;
            if(overflow!=null)overflow.IsOpen=false;

            // F10 was classified as a non-committing shortcut. A toggle also detects a double run.
            ShortcutStore.Apply(ShortcutStore.Defaults);
            Keyboard.ClearFocus();
            source.Select(source.Document.TextLength,0);
            source.SimulateImeCommit(1);
            requests=source.CompositionRequests;
            bool outlineOpen=(bool)FieldOf(window,"outlinePanelOpen");
            RaiseFunctionKey(window,Key.F10);
            bool outlineWaited=(bool)FieldOf(window,"outlinePanelOpen")==outlineOpen&&source.Text=="가나다라";
            bool outlineAsked=source.CompositionRequests==requests+1;
            bool outlineAdopted=source.AcceptLateImeCommit("마");
            WaitUntil(delegate{return (bool)FieldOf(window,"outlinePanelOpen")!=outlineOpen;},150,"k3 outline toggles after commit",ref all,report);
            Check(ref all,report,"k3 F10 waits for the pending syllable and toggles outline once",
                outlineAsked&&outlineWaited&&outlineAdopted&&(bool)FieldOf(window,"outlinePanelOpen")!=outlineOpen&&source.Text=="가나다라마",
                "asked="+outlineAsked+" waited="+outlineWaited+" adopted="+outlineAdopted+" text=["+OneLine(source.Text)+"]");
        }catch(Exception error){
            all=false;report.Append("FAIL k keyboard composition exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            MainWindow.KeyboardCommandFocus=oldFocus;
            MainWindow.FunctionKeyFocus=oldShortcutFocus;
            MainWindow.ShortcutModifiersProbe=oldModifiers;
            ShortcutStore.Apply(oldProfile);
            Discard(window);window.Close();
        }
    }
    /* 2026-10-31 bug hunt 4: the status bar showed .NET's web name for an ANSI document
       (KS_C_5601-1987) while the save dialog names the same encoding ANSI (CP949). The bar now uses
       EncodingCaption - the name the save dialog's keep-current entry and its fixed list carry. */
    static void VerifyStatusEncodingName(ref bool all,StringBuilder report){
        Progress("encoding-name-start");
        MainWindow window=NewWindow();
        object oldEncoding=null;
        try{
            oldEncoding=FieldOf(window,"documentEncoding");
            // The typed overload keeps the lookup exact: a same-named helper added later must not
            // turn the call into an ambiguous match.
            var caption=typeof(MainWindow).GetMethod("EncodingCaption",Members,null,new Type[]{typeof(System.Text.Encoding)},null);
            var status=FieldValue<TextBlock>(window,"status");
            int[] codePages=new int[]{949,932,936};
            for(int i=0;i<codePages.Length;i++){
                var encoding=Encoding.GetEncoding(codePages[i]);
                FieldSet(window,"documentEncoding",encoding);
                var updateTitle=typeof(MainWindow).GetMethod("UpdateTitle",Members|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);if(updateTitle!=null)updateTitle.Invoke(window,null);
                string text=status==null?"":status.Text;
                string expected=caption==null?"":(string)caption.Invoke(null,new object[]{encoding});
                bool named=!String.IsNullOrEmpty(expected)&&text.IndexOf(expected,StringComparison.Ordinal)>=0;
                bool webName=text.IndexOf("KS_C_5601",StringComparison.OrdinalIgnoreCase)>=0||text.IndexOf("SHIFT_JIS",StringComparison.OrdinalIgnoreCase)>=0||text.IndexOf("GB2312",StringComparison.OrdinalIgnoreCase)>=0;
                Check(ref all,report,"k3 status bar names CP"+codePages[i]+" like the save dialog",named&&!webName,
                    "expected=["+expected+"] webName="+webName+" status=["+OneLine(text)+"]");
            }
        }catch(Exception error){
            all=false;report.Append("FAIL k encoding name exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            if(oldEncoding!=null)FieldSet(window,"documentEncoding",oldEncoding);
            Discard(window);window.Close();
        }
    }
    // B1/B2/B3 (2026-10-31): a space typed on a bold run's closing edge leaves the pair outside in
    // the Basic view and on the Live view's raw caret line; the style toggle at that spot ends the
    // run without a second pair or an undo step; and every block command refuses a table row while
    // inline commands keep working inside a cell.
    static void VerifyCloseSpaceAndTableCommands(ref bool all,StringBuilder report){
        Progress("g-close-space-start");
        MainWindow window=NewWindow();
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        try{
            var source=(SourceEditor)FieldOf(window,"source");
            var bold=(Button)FieldOf(window,"boldButton");
            var italic=(Button)FieldOf(window,"italicButton");
            const string table="| h1 | h2 |\n| --- | --- |\n| a | b |\n";
            // (a) Basic: x, B on, a, Space, b, Space, B off, c  =>  x**a b** c
            ApplyHideMarkers(window,true,ref all,report);
            window.SetText("x");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="x"&&!source.IsReadOnly;},300,"g1 basic SetText",ref all,report);
            ClearTyping(window);
            source.Select(1,0);WaitUntil(delegate{return source.CaretIndex==1;},100,"g1 select 1",ref all,report);
            Click(bold);WaitUntil(delegate{return Object.Equals(bold.Tag,"Active");},120,"g1 bold active",ref all,report);
            TypeText(source,"a");TypeText(source," ");TypeText(source,"b");TypeText(source," ");
            object version=source.Document.Version;int caret=source.CaretIndex;
            Click(bold);WaitUntil(delegate{return !Object.Equals(bold.Tag,"Active");},250,"g1 bold off",ref all,report);
            bool off=!Object.Equals(bold.Tag,"Active");
            bool untouched=Object.ReferenceEquals(version,source.Document.Version)&&source.CaretIndex==caret;
            TypeText(source,"c");
            Check(ref all,report,"g1 basic closing-edge space ends bold at the toggle",source.Text=="x**a b** c"&&off&&untouched,
                "text=["+OneLine(source.Text)+"] off="+off+" untouched="+untouched);
            // (b) Basic, no second toggle: the next character takes the space back inside.
            ApplyHideMarkers(window,true,ref all,report);
            window.SetText("x");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="x"&&!source.IsReadOnly;},250,"g2 basic SetText",ref all,report);
            ClearTyping(window);source.Select(1,0);WaitUntil(delegate{return source.CaretIndex==1;},100,"g2 select 1",ref all,report);
            Click(bold);WaitUntil(delegate{return Object.Equals(bold.Tag,"Active");},120,"g2 bold active",ref all,report);
            TypeText(source,"a");TypeText(source," ");TypeText(source,"b");TypeText(source," ");TypeText(source,"c");
            Check(ref all,report,"g2 basic closing-edge space is taken back by the next character",source.Text=="x**a b c**","text=["+OneLine(source.Text)+"]");
            // (b2) Same with text after the caret, and with the italic toggle.
            ApplyHideMarkers(window,true,ref all,report);
            window.SetText("x tail");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="x tail"&&!source.IsReadOnly;},250,"g2b basic SetText",ref all,report);
            ClearTyping(window);source.Select(1,0);WaitUntil(delegate{return source.CaretIndex==1;},100,"g2b select 1",ref all,report);
            Click(bold);WaitUntil(delegate{return Object.Equals(bold.Tag,"Active");},120,"g2b bold active",ref all,report);
            TypeText(source,"a");TypeText(source," ");TypeText(source,"b");TypeText(source," ");TypeText(source,"c");
            Check(ref all,report,"g2b basic closing-edge space with text after the caret",source.Text=="x**a b c** tail","text=["+OneLine(source.Text)+"]");
            ApplyHideMarkers(window,true,ref all,report);
            window.SetText("x");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="x"&&!source.IsReadOnly;},250,"g2c basic SetText",ref all,report);
            ClearTyping(window);source.Select(1,0);WaitUntil(delegate{return source.CaretIndex==1;},100,"g2c select 1",ref all,report);
            Call(window,"ToggleFormat","italic");
            WaitUntil(delegate{return italic!=null&&Object.Equals(italic.Tag,"Active");},120,"g2c italic active",ref all,report);
            TypeText(source,"a");TypeText(source," ");TypeText(source,"b");TypeText(source," ");TypeText(source,"c");
            Check(ref all,report,"g2c basic italic closing-edge space is taken back by the next character",source.Text=="x*a b c*","text=["+OneLine(source.Text)+"]");
            // (c) Live: B on, a, Space, b
            ApplyHideMarkers(window,false,ref all,report);
            window.SetText("");window.SetMode(true);
            WaitUntil(delegate{return source.Text==""&&!source.IsReadOnly;},250,"g3 live SetText",ref all,report);
            ClearTyping(window);source.Select(0,0);WaitUntil(delegate{return source.CaretIndex==0;},100,"g3 select 0",ref all,report);
            Click(bold);WaitUntil(delegate{return Object.Equals(bold.Tag,"Active");},120,"g3 bold active",ref all,report);
            TypeText(source,"a");TypeText(source," ");TypeText(source,"b");
            Check(ref all,report,"g3 live closing-edge space is taken back on the raw line",source.Text=="**a b**","text=["+OneLine(source.Text)+"]");
            // (d) Live: B on, a, Space, B off, c
            ApplyHideMarkers(window,false,ref all,report);
            window.SetText("");window.SetMode(true);
            WaitUntil(delegate{return source.Text==""&&!source.IsReadOnly;},250,"g4 live SetText",ref all,report);
            ClearTyping(window);source.Select(0,0);WaitUntil(delegate{return source.CaretIndex==0;},100,"g4 select 0",ref all,report);
            Click(bold);WaitUntil(delegate{return Object.Equals(bold.Tag,"Active");},120,"g4 bold active",ref all,report);
            TypeText(source,"a");TypeText(source," ");
            object liveVersion=source.Document.Version;
            Click(bold);WaitUntil(delegate{return !Object.Equals(bold.Tag,"Active");},250,"g4 bold off",ref all,report);
            bool liveOff=!Object.Equals(bold.Tag,"Active");
            bool liveUntouched=Object.ReferenceEquals(liveVersion,source.Document.Version)&&source.Text=="**a** ";
            TypeText(source,"c");
            Check(ref all,report,"g4 live toggle at the closing edge closes bold without an edit",source.Text=="**a** c"&&liveOff&&liveUntouched,
                "text=["+OneLine(source.Text)+"] off="+liveOff+" untouched="+liveUntouched);
            // (e) Every block command is a no-op with the caret in a header, delimiter or body cell.
            ApplyHideMarkers(window,true,ref all,report);
            var listTool=(Button)FieldOf(window,"listButton");var taskTool=(Button)FieldOf(window,"taskButton");
            var quoteTool=(Button)FieldOf(window,"quoteButton");var headingTool=(Button)FieldOf(window,"headingButton");
            var ruleTool=(Button)FieldOf(window,"ruleButton");var blockTool=(Button)FieldOf(window,"blockButton");
            string[] commands={"h0","h1","h2","h3","h4","h5","h6","bullet","number","task","quote","rule"};
            string[] places={"header","delimiter","body"};
            for(int place=0;place<places.Length;place++){
                window.SetText(table);window.SetMode(true);
                WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},250,"g5 "+places[place]+" SetText",ref all,report);
                var placeLine=source.Document.GetLineByNumber(place==0?1:place==1?2:3);
                int at=placeLine.Offset+(place==0?3:2);
                bool placeOk=true;string placeDetail="";
                for(int c=0;c<commands.Length;c++){
                    source.Select(at,0);Call(window,"UpdateTools");
                    WaitUntil(delegate{return !listTool.IsEnabled;},30,"g5 UpdateTools disabled in table",ref all,report);
                    string before=source.Document.Text;
                    RunBlockCommand(window,commands[c]);KeptPump(120);
                    if(source.Document.Text!=before){
                        placeOk=false;
                        placeDetail+=" "+commands[c]+"=["+OneLine(source.Document.Text)+"]";
                        window.SetText(table);window.SetMode(true);
                        WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},200,"g5 recover table",ref all,report);
                        source.Select(at,0);Call(window,"UpdateTools");
                        WaitUntil(delegate{return !listTool.IsEnabled;},30,"g5 recover UpdateTools",ref all,report);
                    }
                }
                Check(ref all,report,"g5 block commands are no-ops in a "+places[place]+" cell",placeOk,placeOk?"":placeDetail.Trim());
            }
            // The default F-key table reaches the same command method; F4 (list) must change nothing.
            window.SetText(table);window.SetMode(true);
            WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},250,"g5b SetText",ref all,report);
            source.Select(source.Document.GetLineByNumber(1).Offset+3,0);Call(window,"UpdateTools");
            WaitUntil(delegate{return !listTool.IsEnabled;},60,"g5b UpdateTools disabled in table",ref all,report);
            string beforeKey=source.Document.Text;
            RaiseFunctionKey(window,Key.F4);KeptPump(250);
            Check(ref all,report,"g5b the F-key list command is a no-op inside a table row",source.Document.Text==beforeKey,
                "text=["+OneLine(source.Document.Text)+"]");
            // The same row must also show the block buttons disabled (the code button stays live).
            window.SetText(table);window.SetMode(true);
            WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},250,"g6 SetText",ref all,report);
            source.Select(source.Document.GetLineByNumber(1).Offset+3,0);Call(window,"UpdateTools");
            WaitUntil(delegate{return !listTool.IsEnabled&&!taskTool.IsEnabled&&!quoteTool.IsEnabled&&!headingTool.IsEnabled&&!ruleTool.IsEnabled&&!blockTool.IsEnabled;},120,"g6 block tools disabled",ref all,report);
            // 11-01 user (HANDOFF): the code block button is off inside a table too, like the other five.
            Check(ref all,report,"g6 block buttons read disabled inside a table cell",
                !listTool.IsEnabled&&!taskTool.IsEnabled&&!quoteTool.IsEnabled&&!headingTool.IsEnabled&&!ruleTool.IsEnabled&&!blockTool.IsEnabled,
                "list="+listTool.IsEnabled+" task="+taskTool.IsEnabled+" quote="+quoteTool.IsEnabled+" heading="+headingTool.IsEnabled+" rule="+ruleTool.IsEnabled+" code="+blockTool.IsEnabled);
            source.Select(source.Document.TextLength,0);Call(window,"UpdateTools");
            WaitUntil(delegate{return listTool.IsEnabled&&taskTool.IsEnabled&&quoteTool.IsEnabled&&headingTool.IsEnabled&&ruleTool.IsEnabled&&blockTool.IsEnabled;},120,"g6 block tools re-enabled",ref all,report);
            Check(ref all,report,"g6 block buttons return outside the table",listTool.IsEnabled&&taskTool.IsEnabled&&quoteTool.IsEnabled&&headingTool.IsEnabled&&ruleTool.IsEnabled&&blockTool.IsEnabled,
                "list="+listTool.IsEnabled+" quote="+quoteTool.IsEnabled+" code="+blockTool.IsEnabled);
            // (f) 코드 with no selection in a cell arms inline code instead of writing an empty
            // pair; the first typed character writes "`x`" inside the cell, never a fence.
            foreach(bool header in new[]{true,false}){
                window.SetText(table);window.SetMode(true);
                WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},250,"g7 SetText",ref all,report);
                var cellLine=source.Document.GetLineByNumber(header?1:3);
                int at=cellLine.Offset+(header?3:2);
                source.Select(at,0);ClearTyping(window);
                WaitUntil(delegate{return source.CaretIndex==at;},80,"g7 select cell",ref all,report);
                Click(blockTool);KeptPump(250);
                bool armed=source.Document.Text==table&&source.CaretIndex==at&&source.Document.LineCount==4;
                TypeText(source,"x");
                string expected=table.Substring(0,at)+"`x`"+table.Substring(at);
                bool pair=source.Document.Text==expected&&source.CaretIndex==at+2&&source.Document.LineCount==4;
                Check(ref all,report,"g7 코드 in a "+(header?"header":"body")+" cell arms inline code and the first input writes the pair",armed&&pair,
                    "armed="+armed+" text=["+OneLine(source.Document.Text)+"] caret="+source.CaretIndex+"/"+(at+2));
            }
            // g7b (11-08 VM, real clicks): in an empty cell ("|  |") the inline code / bold button with no selection,
            // then the first typed character, must write the pair there ("| `x` |"); it wrote the bare character.
            foreach(string kind in new[]{"code","bold"})foreach(int click in new[]{7,6}){
                const string emptyRow="| h1 | h2 |\n| --- | --- |\n| a |  |\n";
                window.SetText(emptyRow);window.SetMode(true);
                WaitUntil(delegate{return source.Text==emptyRow&&!source.IsReadOnly;},250,"g7b SetText",ref all,report);
                var rowLine=source.Document.GetLineByNumber(3);
                source.Select(rowLine.Offset+click,0);ClearTyping(window);
                WaitUntil(delegate{return source.TextArea.Caret.Line==3&&source.CaretIndex>=rowLine.Offset+5&&source.CaretIndex<=rowLine.Offset+7&&source.SelectionLength==0;},80,"g7b select empty cell",ref all,report);
                int caret0=source.CaretIndex;
                Call(window,"ToggleFormat",kind);KeptPump(250);
                int caret1=source.CaretIndex;
                string mark=kind=="code"?"`":"**";
                string want="| h1 | h2 |\n| --- | --- |\n| a | "+mark+"x"+mark+" |\n";
                TypeText(source,"x");
                WaitUntil(delegate{return source.Document.Text==want;},80,"g7b "+kind+" pair written",ref all,report);
                Check(ref all,report,"g7b "+kind+" with no selection in an empty cell (caret "+click+") writes the pair with the first input",source.Document.Text==want,
                    "caret="+caret0+"->"+caret1+" text=["+OneLine(source.Document.Text)+"]");
            }
            // Inline bold still wraps a cell's own text and keeps the row shape.
            window.SetText(table);window.SetMode(true);
            WaitUntil(delegate{return source.Text==table&&!source.IsReadOnly;},250,"g8 SetText",ref all,report);
            var boldLine=source.Document.GetLineByNumber(1);
            source.Select(boldLine.Offset+2,2);
            WaitUntil(delegate{return source.SelectionStart==boldLine.Offset+2&&source.SelectionLength==2;},80,"g8 select h1",ref all,report);
            Call(window,"ToggleFormat","bold");
            WaitUntil(delegate{return source.Document.Text=="| **h1** | h2 |\n| --- | --- |\n| a | b |\n";},250,"g8 bold cell text",ref all,report);
            Check(ref all,report,"g8 inline bold still wraps text inside a table cell",source.Document.Text=="| **h1** | h2 |\n| --- | --- |\n| a | b |\n","text=["+OneLine(source.Document.Text)+"]");
        }catch(Exception error){all=false;report.Append("FAIL g close-space/table exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);Discard(window);window.Close();}
    }
    static void Click(Button button){if(button!=null)button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void TypeText(SourceEditor source,string text){oldWaitMs+=60;foreach(char ch in text)source.TextArea.PerformTextInput(ch.ToString());Pump();}
    static void ClearTyping(MainWindow window){oldWaitMs+=60;Call(window,"ClearTypingStyle");Call(window,"UpdateTools");Pump();}
    static void ApplyHideMarkers(MainWindow window,bool hide,ref bool all,StringBuilder report){
        typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,hide);
        Call(window,"UpdateLivePreview");
        WaitUntil(delegate{var s=FieldValue<MarkdownLivePreview.Session>(window,"livePreview");return (bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null)==hide&&(s==null||s.Options.HideMarkers==hide);},200,"ApplyHideMarkers "+hide,ref all,report);
    }
    // The same commands the toolbar buttons and the F-key table run, called directly so a disabled
    // button cannot make the no-op check vacuous.
    static void RunBlockCommand(MainWindow window,string id){
        if(id=="bullet"){Call(window,"ToggleListStyle",false);return;}
        if(id=="number"){Call(window,"ToggleListStyle",true);return;}
        if(id=="task"){Call(window,"ToggleTaskList");return;}
        if(id=="quote"){Call(window,"Quote");return;}
        if(id=="rule"){Call(window,"InsertMarkdownBlock","---");return;}
        if(id.Length==2&&id[0]=='h'){Call(window,"SetHeading",id[1]-'0');return;}
    }
    static double MeasureSizeText(TextBox field,string text,double size){
        var face=new Typeface(field.FontFamily,field.FontStyle,field.FontWeight,field.FontStretch);
        var formatted=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,size,Brushes.Black,1.0);
        return formatted.WidthIncludingTrailingWhitespace;
    }
    // D1 (size box): a heading's scaled size such as "20.8 px" used to be cut to "20.8 p" by the
    // box's caption slot. The value stays exact; the caption type shrinks only when it must.
    static void VerifySizeCaptionFit(ref bool all,StringBuilder report){
        Progress("d1-start");
        MainWindow window=NewWindow();
        try{
            window.SetText("# 제목 하나\n\n## 제목 둘\n\n본문 문단입니다.\n");
            window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.LineCount>=5&&!source.IsReadOnly;},400,"d1 size SetText",ref all,report);
            source.Select(source.Document.GetLineByNumber(3).Offset+3,0);
            Call(window,"RefreshSizeBox");
            var sizes=(ComboBox)FieldOf(window,"sizes");
            WaitUntil(delegate{return !String.IsNullOrEmpty(sizes.Text)&&sizes.Text.EndsWith(" px",StringComparison.Ordinal);},300,"d1 size RefreshSizeBox",ref all,report);
            sizes.ApplyTemplate();
            var field=sizes.Template.FindName("PART_EditableTextBox",sizes) as TextBox;
            WaitUntil(delegate{return field!=null&&field.ActualWidth>0;},100,"d1 size PART_EditableTextBox width",ref all,report);
            string shown=sizes.Text;
            double available=field==null?0:field.ActualWidth-field.Padding.Left-field.Padding.Right;
            double full=field==null?0:MeasureSizeText(field,shown,13);
            double fitted=field==null?0:MeasureSizeText(field,shown,field.FontSize);
            bool exact=shown!=null&&shown.EndsWith(" px",StringComparison.Ordinal)&&field!=null&&field.Text==shown;
            Check(ref all,report,"d1 scaled size caption keeps its value and fits the box",field!=null&&exact&&full>available&&fitted<=available+0.51,"text="+shown+" font="+(field==null?0:field.FontSize)+" width="+fitted.ToString("0.00")+" full="+full.ToString("0.00")+" available="+available.ToString("0.0"));
            Call(window,"ToolbarSizeCaption","48 px");Call(window,"FitSizeCaption");
            WaitUntil(delegate{return sizes.Text=="48 px"&&field!=null&&Math.Abs(field.FontSize-13)<.01;},200,"d1 whole size caption",ref all,report);
            bool whole=field!=null&&Math.Abs(field.FontSize-13)<.01&&MeasureSizeText(field,"48 px",field.FontSize)<=available+0.51;
            Check(ref all,report,"d1 whole pixel caption keeps the label size",whole,"font="+(field==null?0:field.FontSize)+" text="+sizes.Text);
            VerifyChromeInkLimits(field,ref all,report);
            if(field!=null)VerifySizeEscape(window,source,sizes,field,ref all,report);
        }finally{Discard(window);window.Close();}
    }
    static void VerifySizeEscape(MainWindow window,SourceEditor source,ComboBox sizes,TextBox field,ref bool all,StringBuilder report){
        Call(window,"ShowSearch");Pump();
        source.Select(source.Document.GetLineByNumber(5).Offset,2);
        Call(window,"RefreshSizeBox");
        window.Activate();Keyboard.Focus(field);
        WaitUntil(delegate{return sizes.IsKeyboardFocusWithin;},300,"R5-09 size field focus",ref all,report);
        var version=source.Document.Version;
        string previous=(string)FieldOf(window,"sizeText");
        field.Text="28";
        bool entered=sizes.Text=="28"&&!sizes.IsDropDownOpen;
        var modifiers=MainWindow.ShortcutModifiersProbe;
        try{MainWindow.ShortcutModifiersProbe=ModifierKeys.None;RaiseKey(field,window,Key.Escape);}
        finally{MainWindow.ShortcutModifiersProbe=modifiers;}
        Pump();
        bool unchanged=Object.ReferenceEquals(version,source.Document.Version);
        bool barKept=FieldValue<Border>(window,"searchHost").Visibility==Visibility.Visible;
        Check(ref all,report,"R5-09 Escape cancels the typed size before leaving the field",
            entered&&unchanged&&sizes.Text==previous&&source.IsKeyboardFocusWithin&&barKept,
            "entered="+entered+" unchanged="+unchanged+" text="+sizes.Text+" previous="+previous+" bar="+barKept);
    }
    static void VerifyChromeInkLimits(TextBox field,ref bool all,StringBuilder report){
        Check(ref all,report,"R3-01 font-size editor has a 16-character input limit",field!=null&&field.MaxLength==16,"limit="+(field==null?0:field.MaxLength));
        if(field==null)return;
        var converter=new Ui.ChromeInkConverter();
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        string normal=field.Text;
        bool normalCentered=converter.Convert(new object[]{field,28.0},typeof(Transform),"field",culture) is TranslateTransform;
        try{
            // Setting Text directly bypasses MaxLength, so the converter's backstop must still hold.
            field.Text=new string('x',300);
            object result=converter.Convert(new object[]{field,28.0},typeof(Transform),"field",culture);
            Check(ref all,report,"R3-01 a long caption skips optical correction but normal sizes still use it",
                normalCentered&&field.Text.Length==300&&Object.ReferenceEquals(result,Transform.Identity),"normal="+normalCentered+" length="+field.Text.Length);
        }finally{field.Text=normal;}
        var face=new Typeface(Ui.LabelFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        var wide=new FormattedText(new string('W',256),culture,FlowDirection.LeftToRight,face,32,Brushes.Black,1.0);
        var tall=new FormattedText("W",culture,FlowDirection.LeftToRight,face,300,Brushes.Black,1.0);
        bool width=Double.IsNaN(Ui.ChromeInkConverter.InkCentre(wide,"probe:wide"));
        bool height=Double.IsNaN(Ui.ChromeInkConverter.InkCentre(tall,"probe:tall"));
        Check(ref all,report,"R3-01 oversized raster dimensions skip optical correction",width&&height,"width="+width+" height="+height);
    }
    // E1: an undo/redo restores a caret that can be a screenful away from the scrolled view.
    static void VerifyUndoCaretScroll(ref bool all,StringBuilder report){
        Progress("e1-start");
        MainWindow window=NewWindow();
        try{
            var builder=new StringBuilder();
            for(int i=1;i<=240;i++)builder.Append("line ").Append(i).Append('\n');
            string body=builder.ToString();
            window.SetText(body);window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.LineCount>=240&&!source.IsReadOnly;},400,"e1 SetText 240 lines",ref all,report);
            var line=source.Document.GetLineByNumber(180);
            source.Select(line.Offset+2,0);
            source.TextArea.PerformTextInput("X");
            WaitUntil(delegate{return source.Text!=body;},300,"e1 PerformTextInput X",ref all,report);
            string typed=source.Text;
            source.ScrollToVerticalOffset(0);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.VerticalOffset<1;},400,"e1 scroll top before undo",ref all,report);
            bool atTop=source.VerticalOffset<1;
            Call(window,"RestoreEditorHistory",false);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.Text!=typed&&source.TextArea.TextView.VisualLinesValid&&source.VerticalOffset>0;},500,"e1 undo scrolled caret into view",ref all,report);
            Rect caret=source.TextArea.Caret.CalculateCaretRectangle();
            bool visible=!caret.IsEmpty&&caret.Top>=source.VerticalOffset-1&&caret.Bottom<=source.VerticalOffset+source.ViewportHeight+1;
            Check(ref all,report,"e1 undo scrolls the restored caret into view",atTop&&source.Text!=typed&&visible,"atTop="+atTop+" caretLine="+source.TextArea.Caret.Line+" caret="+caret+" offset="+source.VerticalOffset.ToString("0.0")+" viewport="+source.ViewportHeight.ToString("0.0"));
            source.ScrollToVerticalOffset(0);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.VerticalOffset<1;},400,"e1 scroll top before redo",ref all,report);
            Call(window,"RestoreEditorHistory",true);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.Text==typed&&source.TextArea.TextView.VisualLinesValid&&source.VerticalOffset>0;},500,"e1 redo scrolled caret into view",ref all,report);
            Rect redoCaret=source.TextArea.Caret.CalculateCaretRectangle();
            bool redoVisible=!redoCaret.IsEmpty&&redoCaret.Top>=source.VerticalOffset-1&&redoCaret.Bottom<=source.VerticalOffset+source.ViewportHeight+1;
            Check(ref all,report,"e1 redo scrolls the restored caret into view",source.Text==typed&&redoVisible,"caretLine="+source.TextArea.Caret.Line+" caret="+redoCaret+" offset="+source.VerticalOffset.ToString("0.0")+" viewport="+source.ViewportHeight.ToString("0.0"));
        }finally{Discard(window);window.Close();}
    }
    /* 11-06 (user video 193550): typing at the end of a window-sized document left the last row cut
       off under the sliding 24 px end margin (ApplySourceInset), and the view shook on fast input /
       arrow keys. The fix verifies the caret row after the frame's layout and scrolls the missing
       pixels (EnsureCaretRowClear, Editor.cs:361-406), queued from the caret's PositionChanged
       (Editor.cs:139). This types at the document end the way the user did and reads the caret's own
       rectangle against the box TextView actually shows (its own two numbers).
       Depends on: EnsureCaretRowClear and the QueueCaretClearance post from Caret.PositionChanged.
       A revert leaves the row below the visible bottom by the margin step (> 1 px) and this check
       fails; removing either method fails it through the missing member. The clip is produced by the
       product's own layout order, so it is the end state that is asserted, not a forced scroll. */
    static void VerifyCaretRowClear(ref bool all,StringBuilder report){
        Progress("bottom-row-start");
        MainWindow window=NewWindow();
        try{
            var builder=new StringBuilder();
            for(int i=1;i<=60;i++)builder.Append("줄 ").Append(i).Append('\n');
            window.SetText(builder.ToString());window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.LineCount>=61&&!source.IsReadOnly;},500,"bottom-row SetText",ref all,report);
            IntPtr handle=IntPtr.Zero;try{handle=new WindowInteropHelper(window).Handle;}catch(Exception){}
            bool focused=source.TextArea.IsKeyboardFocusWithin;
            for(int attempt=0;attempt<12&&!focused;attempt++){
                window.Activate();if(attempt==4&&handle!=IntPtr.Zero)Win32.SetForegroundWindow(handle);
                source.Focus();Keyboard.Focus(source.TextArea);
                oldWaitMs+=250;
                var fw=System.Diagnostics.Stopwatch.StartNew();
                while(fw.ElapsedMilliseconds<750){
                    Pump();
                    if(source.TextArea.IsKeyboardFocusWithin)break;
                    System.Threading.Thread.Sleep(5);
                }
                fw.Stop();actualWaitMs+=fw.ElapsedMilliseconds;
                focused=source.TextArea.IsKeyboardFocusWithin;
            }
            source.Select(source.Document.TextLength,0);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.TextArea.Caret.Line==source.Document.LineCount&&source.TextArea.TextView.VisualLinesValid;},600,"bottom-row select end",ref all,report);
            /* Type at the end the way the user does: the extent grows and the end margin slides in
               while the frame's own follow-up scroll may land before the new margin is laid out. */
            source.TextArea.PerformTextInput("\n");window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return FieldOf(window,"caretClearanceCheck")==null&&FieldOf(window,"caretRowCheck")==null&&source.TextArea.Caret.Line==source.Document.LineCount&&source.TextArea.TextView.VisualLinesValid&&source.TextArea.TextView.ScrollOffset.Y>0;},1100,"bottom-row newline clearance",ref all,report);
            source.TextArea.PerformTextInput("끝");window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return FieldOf(window,"caretClearanceCheck")==null&&FieldOf(window,"caretRowCheck")==null&&source.Text.EndsWith("\n끝",StringComparison.Ordinal)&&source.TextArea.TextView.VisualLinesValid;},1100,"bottom-row 끝 clearance",ref all,report);
            var view=source.TextArea.TextView;
            Rect caret;
            try{caret=source.TextArea.Caret.CalculateCaretRectangle();}catch(Exception){caret=Rect.Empty;}
            double offset=view.ScrollOffset.Y,visible=view.ActualHeight,extent=source.ExtentHeight;
            bool measured=!caret.IsEmpty&&!Double.IsNaN(caret.Bottom)&&!Double.IsInfinity(caret.Bottom);
            bool inside=measured&&caret.Bottom<=offset+visible+1&&caret.Top>=offset-1;
            bool helper=typeof(MainWindow).GetMethod("EnsureCaretRowClear",BindingFlags.Static|BindingFlags.NonPublic)!=null
                &&typeof(MainWindow).GetMethod("QueueCaretClearance",BindingFlags.Instance|BindingFlags.NonPublic)!=null;
            bool atEnd=source.TextArea.Caret.Line==source.Document.LineCount&&extent>visible+1&&offset>0;
            Check(ref all,report,"11-06 typing at the document end leaves the last row inside the text view",
                focused&&helper&&atEnd&&inside,
                "focus="+focused+" helper="+helper+" end="+atEnd
                    +" caret="+caret.Top.ToString("0.0")+".."+caret.Bottom.ToString("0.0")
                    +" view="+offset.ToString("0.0")+".."+(offset+visible).ToString("0.0")
                    +" extent="+extent.ToString("0.0")+" line="+source.TextArea.Caret.Line+"/"+source.Document.LineCount);
        }catch(Exception error){all=false;report.Append("FAIL bottom row clear exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{Discard(window);window.Close();}
    }
    /* X25 (user real-input run 2026-10-30): dark + 450 px » crash, Esc on the table grid and the link prompt,
       the dark table-grid surface, and submenus of the » list staying inside the window. The » submenu check
       needs the popups placed against real screen coordinates, so this window sits on the hidden desktop
       instead of the usual -20000 offset (nothing is painted on the user's desktop). */
    static void VerifyOverflowAndDialogs(ref bool all,StringBuilder report){
        Progress("f-start");
        MainWindow window=NewWindow();
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=120;window.Top=120;window.Width=450;window.Height=620;
        window.UpdateLayout();
        WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5&&Math.Abs(window.ActualHeight-620)<=5;},400,"f1 450x620 layout",ref all,report);
        try{
            window.SetText("# 첫 제목\n\n본문 한 줄\n");
            window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source!=null&&!source.IsReadOnly&&source.Text=="# 첫 제목\n\n본문 한 줄\n";},700,"f1 SetText",ref all,report);
            Call(window,"SetDark",true);
            WaitUntil(delegate{window.UpdateLayout();return (bool)FieldOf(window,"dark");},1000,"f1 SetDark true",ref all,report);
            window.ToolbarRefreshOverflow();
            WaitUntil(delegate{window.UpdateLayout();return (bool)Call(window,"ToolbarOverflowShown",false);},700,"f1 ToolbarRefreshOverflow",ref all,report);
            var top=FieldOf(window,"topOverflow") as Button;
            var menu=FieldValue<ContextMenu>(window,"topOverflowMenu");
            bool shown=(bool)Call(window,"ToolbarOverflowShown",false);
            string error="none",opened="";
            try{
                Call(window,"OpenOverflowMenu",top,menu);
                var menuBar=FieldValue<Menu>(window,"topMenu");
                var topPanel=menuBar==null?null:menuBar.Parent as FrameworkElement;
                WaitUntil(delegate{return menu!=null&&menu.IsOpen;},300,"f1 » menu open",ref all,report);
                if(topPanel!=null){topPanel.InvalidateMeasure();window.UpdateLayout();}
                Pump();oldWaitMs+=300;
                if(topPanel!=null){topPanel.InvalidateMeasure();window.UpdateLayout();}
                Pump();oldWaitMs+=200;
                opened="open="+(menu!=null&&menu.IsOpen);
            }
            catch(Exception failure){error=failure.GetType().Name+": "+OneLine(failure.Message);}
            Check(ref all,report,"f1 dark + 450 px » menu opens without an exception",shown&&top!=null&&menu!=null&&menu.IsOpen&&error=="none",
                "shown="+shown+" "+opened+" items="+(menu==null?-1:menu.Items.Count)+" error="+error);
            if(menu!=null&&menu.IsOpen){
                MenuItem first=null;
                foreach(object entry in menu.Items){var item=entry as MenuItem;if(item!=null&&item.Items.Count>0){first=item;break;}}
                string bounds="no submenu item in the » list";
                if(first!=null){
                    first.IsSubmenuOpen=true;
                    WaitUntil(delegate{window.UpdateLayout();return first.IsSubmenuOpen&&!PopupScreenRect(first).IsEmpty&&!ScreenRect(first).IsEmpty;},1200,"f5 » submenu bounds ready",ref all,report);
                    bounds=SubmenuBounds(window,first);
                }
                Check(ref all,report,"f5 » submenu unfolds to the right of its entry, to the other side only at the screen edge",bounds.Contains(" ok=True"),bounds);
                if(first!=null)first.IsSubmenuOpen=false;
                /* f1b: the invariant behind the crash. A width exists where the menu divider is still painted
                   while the first menu item already lives in the » list; this layout at 450 px keeps the file
                   menu in the bar one unit longer, so the move is made here exactly as ApplyTopOverflowVisibility
                   makes it, and the next main-tree layout pass must not throw. */
                var menuBar=FieldValue<Menu>(window,"topMenu");
                var topPanel=menuBar==null?null:menuBar.Parent as FrameworkElement;
                var fileItem=menuBar==null||menuBar.Items.Count==0?null:menuBar.Items[0] as MenuItem;
                string moved="no file menu";
                if(fileItem==null&&topPanel!=null&&menuBar!=null&&menuBar.Items.Count==0){
                    /* The dark menu skin widens the bar entries, so at 450 px the file menu can already live in
                       the » list; that is the state this check builds, so only the layout passes remain. */
                    try{
                        topPanel.InvalidateMeasure();window.UpdateLayout();Pump();oldWaitMs+=250;
                        topPanel.InvalidateMeasure();window.UpdateLayout();
                        MenuItem listed=menu.Items.Count==0?null:menu.Items[0] as MenuItem;
                        if(listed!=null)moved="moved=True parent="+(listed.Parent==null?"null":listed.Parent.GetType().Name)+" bar=0 already-in-list size="+listed.ActualWidth.ToString("0")+"x"+listed.ActualHeight.ToString("0");
                    }catch(Exception failure){moved="moved-throw="+failure.GetType().Name+": "+OneLine(failure.Message);}
                    fileItem=menu.Items.Count==0?null:menu.Items[0] as MenuItem;
                }
                else if(fileItem!=null&&topPanel!=null){
                    try{
                        menuBar.Items.Remove(fileItem);
                        window.UpdateLayout();
                        menu.Items.Insert(0,fileItem);
                        window.UpdateLayout();
                        topPanel.InvalidateMeasure();window.UpdateLayout();
                        Pump();oldWaitMs+=250;
                        topPanel.InvalidateMeasure();window.UpdateLayout();
                        moved="moved=True parent="+(fileItem.Parent==null?"null":fileItem.Parent.GetType().Name)+" bar="+menuBar.Items.Count+" size="+fileItem.ActualWidth.ToString("0")+"x"+fileItem.ActualHeight.ToString("0");
                    }catch(Exception failure){moved="moved-throw="+failure.GetType().Name+": "+OneLine(failure.Message);}
                    try{menu.Items.Remove(fileItem);if(menuBar.Items.IndexOf(fileItem)<0)menuBar.Items.Insert(0,fileItem);window.UpdateLayout();}catch(Exception){}
                }
                Check(ref all,report,"f1b a menu item moved into the » list does not break the divider pass",fileItem!=null&&moved.StartsWith("moved=",StringComparison.Ordinal)&&!moved.Contains("throw"),moved);
                menu.IsOpen=false;WaitUntil(delegate{return !menu.IsOpen;},300,"f1b » menu closed",ref all,report);
            }
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen;},600,"f2 table grid open",ref all,report);
            var picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            Check(ref all,report,"f2 table size grid opens",picker!=null&&picker.IsOpen,"open="+(picker!=null&&picker.IsOpen));
            if(picker!=null&&picker.IsOpen){
                RaiseKey(picker,window,Key.Escape);
                WaitUntil(delegate{return !picker.IsOpen;},400,"f2 Escape inside grid closes it",ref all,report);
                Check(ref all,report,"f2 Escape raised inside the grid closes it",!picker.IsOpen,"open="+picker.IsOpen);
            }
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen;},500,"f2 table grid reopen",ref all,report);
            picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool reopened=picker!=null&&picker.IsOpen;
            RaiseKey(window,window,Key.Escape);
            WaitUntil(delegate{return picker!=null&&!picker.IsOpen&&source.TextArea.IsKeyboardFocusWithin;},400,"f2 Escape in body closes grid",ref all,report);
            Check(ref all,report,"f2 Escape in the body closes the grid and returns the caret",
                reopened&&picker!=null&&!picker.IsOpen&&source.TextArea.IsKeyboardFocusWithin,
                "reopened="+reopened+" open="+(picker!=null&&picker.IsOpen)+" focus="+source.TextArea.IsKeyboardFocusWithin);
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen&&VisualTreeHelper.GetChildrenCount(p)>0;},500,"f4 dark table grid open",ref all,report);
            picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            Color paper=((SolidColorBrush)window.Resources["Paper"]).Color;
            string surface=PickerSurface(picker);
            bool darkSurface=surface.Contains("bg="+ColorText(paper))&&surface.Contains("root="+ColorText(paper));
            Check(ref all,report,"f4 dark table grid uses the dark popup surface",reopened&&darkSurface,"paper="+ColorText(paper)+" "+surface);
            var gridItem=picker==null||picker.Items.Count==0?null:picker.Items[0] as MenuItem;
            var pickerTemplate=typeof(MainWindow).GetMethod("PickerSurfaceTemplate",Members).Invoke(null,null);
            Check(ref all,report,"R8-23 dark picker keeps its own surface and grid style",picker!=null&&Object.ReferenceEquals(picker.Template,pickerTemplate)&&picker.Padding==new Thickness(4)&&gridItem!=null&&!Object.ReferenceEquals(gridItem.Style,Ui.DarkSubMenuItemStyle()),"padding="+(picker==null?"missing":picker.Padding.ToString()));
            if(picker!=null){picker.IsOpen=false;WaitUntil(delegate{return !picker.IsOpen;},200,"f4 table grid closed",ref all,report);}else oldWaitMs+=200;
            string untouched=source.Text;
            bool linkSaw,linkRaised,linkForced;
            bool linkEsc=RunModalWithEscape(window,delegate{Call(window,"LiveLink");},out linkSaw,out linkRaised,out linkForced);
            Check(ref all,report,"f3 link prompt closes on Escape and the caret returns",
                linkEsc&&linkSaw&&linkRaised&&!linkForced&&source.Text==untouched&&source.TextArea.IsKeyboardFocusWithin,
                "esc="+linkEsc+" dialog="+linkSaw+" key="+linkRaised+" forced="+linkForced+" textChanged="+(source.Text!=untouched)+" focus="+source.TextArea.IsKeyboardFocusWithin);
            bool tableSaw,tableRaised,tableForced;
            bool tableEsc=RunModalWithEscape(window,delegate{Call(window,"ShowCustomTable");},out tableSaw,out tableRaised,out tableForced);
            Check(ref all,report,"f3 custom table prompt closes on Escape and inserts nothing",
                tableEsc&&tableSaw&&tableRaised&&!tableForced&&source.Text==untouched,
                "esc="+tableEsc+" dialog="+tableSaw+" key="+tableRaised+" forced="+tableForced+" textChanged="+(source.Text!=untouched));
            bool cancelSaw,cancelClicked,cancelForced;
            bool cancelWorks=RunModalWithCancel(window,delegate{Call(window,"ShowCustomTable");},out cancelSaw,out cancelClicked,out cancelForced);
            Check(ref all,report,"f3 custom table prompt has a cancel button that closes it",
                cancelWorks&&cancelSaw&&cancelClicked&&!cancelForced&&source.Text==untouched,
                "cancel="+cancelWorks+" dialog="+cancelSaw+" click="+cancelClicked+" forced="+cancelForced+" textChanged="+(source.Text!=untouched));
        }catch(Exception error){all=false;report.Append("FAIL f overflow/dialog exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{Discard(window);window.Close();}
    }
    static void RaiseKey(UIElement target,Visual source,Key key){
        var presentation=PresentationSource.FromVisual(source);
        if(presentation==null)return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
    }
    /* Menu skin and » checks: one real Escape must close the table grid and keep it closed while the pointer still rests on
       the button; every menu takes the app's dark surfaces; a » submenu clicked at a narrow width must
       never run the entry under the pointer. */
    static void VerifyMenuSkinAndOverflow(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            /* A popup's screen rectangle is meaningless while its window sits off the desktop, so this
               window lives on the hidden desktop at 20,20 (hidden-run never shows it to the user). */
            window.Left=20;window.Top=20;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return PresentationSource.FromVisual(window)!=null;},400,"g1 window visual ready",ref all,report);
            window.SetText("# 제목\n\n본문\n");window.SetMode(true);
            var source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source!=null&&!source.IsReadOnly&&source.Text=="# 제목\n\n본문\n";},700,"g1 SetText",ref all,report);
            window.Activate();source.Focus();Keyboard.Focus(source.TextArea);
            WaitUntil(delegate{return source.TextArea.IsKeyboardFocusWithin;},500,"g1 body keyboard focus",ref all,report);
            var tableButton=FieldOf(window,"tableButton") as Button;
            IntPtr windowHandle=IntPtr.Zero;
            try{windowHandle=new WindowInteropHelper(window).Handle;}catch(Exception){}
            /* g1: the real key path is WM_KEYDOWN on the focused top-level window, not a synthesized event. */
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen;},900,"g1 table picker open",ref all,report);
            var picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool pickerOpened=picker!=null&&picker.IsOpen;
            SendEscape(windowHandle);
            WaitUntil(delegate{return picker!=null&&!picker.IsOpen&&source.TextArea.IsKeyboardFocusWithin;},800,"g1 SendEscape closes picker",ref all,report);
            bool pickerClosed=pickerOpened&&picker!=null&&!picker.IsOpen;
            bool caretBack=source.TextArea.IsKeyboardFocusWithin;
            bool hoverReopened=false;
            if(tableButton!=null){
                // Closing the popup hands the mouse back; WPF raises MouseEnter on whatever is under it.
                tableButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent});
                KeptPump(700);
                picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
                hoverReopened=picker!=null&&picker.IsOpen;
                if(hoverReopened){picker.IsOpen=false;WaitUntil(delegate{return !picker.IsOpen;},300,"g1 hover close",ref all,report);}else oldWaitMs+=300;
            }
            Check(ref all,report,"g1 one real Escape closes the table grid, returns the caret and survives the hover",
                pickerOpened&&pickerClosed&&caretBack&&!hoverReopened,
                "opened="+pickerOpened+" closed="+pickerClosed+" caret="+caretBack+" hoverReopened="+hoverReopened);
            if(tableButton!=null){try{Keyboard.Focus(tableButton);}catch(Exception){}PollUntil(delegate{return tableButton.IsKeyboardFocusWithin;},300,300);}
            Call(window,"OpenTablePicker");
            WaitUntil(delegate{var p=FieldValue<ContextMenu>(window,"tablePickerMenu");return p!=null&&p.IsOpen;},900,"g1 table picker open on button focus",ref all,report);
            picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool buttonOpened=picker!=null&&picker.IsOpen;
            SendEscape(windowHandle);
            WaitUntil(delegate{return picker!=null&&!picker.IsOpen&&source.TextArea.IsKeyboardFocusWithin;},800,"g1 SendEscape returns focus from button",ref all,report);
            Check(ref all,report,"g1 one real Escape also closes the grid when the table button holds focus",
                buttonOpened&&picker!=null&&!picker.IsOpen&&source.TextArea.IsKeyboardFocusWithin,
                "opened="+buttonOpened+" open="+(picker!=null&&picker.IsOpen)+" caret="+source.TextArea.IsKeyboardFocusWithin);
            if(picker!=null&&picker.IsOpen){picker.IsOpen=false;WaitUntil(delegate{return !picker.IsOpen;},400,"g1 cleanup close picker",ref all,report);}else oldWaitMs+=400;
            /* g2: dark menus. The system menu templates paint their popup, entry, highlight, check and
               separator from static theme brushes, so the dark skin supplies its own (Ui.MenuSurface ...);
               light mode must stay the system chrome. */
            Call(window,"SetDark",true);
            WaitUntil(delegate{return (bool)FieldOf(window,"dark");},600,"g2 SetDark true",ref all,report);
            var bar=FieldValue<Menu>(window,"topMenu");
            MenuItem barFirst=bar==null||bar.Items.Count==0?null:bar.Items[0] as MenuItem;
            bool barDark=false;string barState="no menu bar item";
            if(barFirst!=null&&barFirst.IsVisible&&barFirst.ActualWidth>0&&PresentationSource.FromVisual(barFirst)!=null){
                /* The theme switch alone must restyle the bar (Theme() ends in UpdateHeadingCaption); a
                   click then must keep it. Raising PreviewMouseDown runs the handlers a real click runs
                   (Window -> Menu -> item); mouse messages sent with SendMessage never reach the menu bar
                   on the hidden desktop (measured submenu=False with the window active). */
                Popup barPopup=null;
                try{barPopup=barFirst.Template==null?null:barFirst.Template.FindName("PART_Popup",barFirst) as Popup;}catch(Exception){}
                Border barBorder=barPopup==null?null:barPopup.Child as Border;
                MenuItem barEntry=barFirst.Items.Count==0?null:barFirst.Items[0] as MenuItem;
                bool themeDark=Object.ReferenceEquals(barFirst.Template,Ui.DarkTopMenuItemTemplate())
                    &&barBorder!=null&&SameBrush(barBorder.Background,Ui.MenuSurface)&&SameBrush(barBorder.BorderBrush,Ui.MenuLine)
                    &&barEntry!=null&&Object.ReferenceEquals(barEntry.Style,Ui.DarkSubMenuItemStyle())&&SameBrush(barEntry.Foreground,Ui.MenuInk);
                try{barFirst.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseDownEvent});}catch(Exception){}
                Pump();window.UpdateLayout();Pump();oldWaitMs+=800;
                MenuItem barEntryAfter=barFirst.Items.Count==0?null:barFirst.Items[0] as MenuItem;
                bool clickDark=Object.ReferenceEquals(barFirst.Template,Ui.DarkTopMenuItemTemplate())
                    &&barEntryAfter!=null&&Object.ReferenceEquals(barEntryAfter.Style,Ui.DarkSubMenuItemStyle());
                barDark=themeDark&&clickDark;
                barState="theme="+themeDark+" click="+clickDark+" surface="+(barBorder==null?"none":BrushText(barBorder.Background)+"/"+BrushText(barBorder.BorderBrush))+" entryInk="+(barEntry==null?"none":BrushText(barEntry.Foreground));
                if(barFirst.IsSubmenuOpen)barFirst.IsSubmenuOpen=false;
                Pump();oldWaitMs+=300;SendEscape(windowHandle);
                WaitUntil(delegate{return !barFirst.IsSubmenuOpen;},400,"g2 barFirst SendEscape close",ref all,report);
            }
            Check(ref all,report,"g2 the menu bar opens the dark submenu surface with dark entries",barDark,barState);
            /* The narrow-row checks need real screen geometry: an off-screen window makes a popup's
               screen rect meaningless, so this window sits on the hidden desktop at 20,20. */
            window.Width=360;window.Height=620;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-360)<=5;},400,"g2 360px layout",ref all,report);
            window.ToolbarRefreshOverflow();
            WaitUntil(delegate{window.UpdateLayout();return (bool)Call(window,"ToolbarOverflowShown",false)&&(bool)Call(window,"ToolbarOverflowShown",true);},1000,"g2 360px overflow shown",ref all,report);
            var top=FieldOf(window,"topOverflow") as Button;
            var menu=FieldValue<ContextMenu>(window,"topOverflowMenu");
            bool overflowShown=(bool)Call(window,"ToolbarOverflowShown",false);
            bool ribbonShown=(bool)Call(window,"ToolbarOverflowShown",true);
            MenuItem first=null;
            bool topDark=false;string topState="the » menu did not open";
            if(menu!=null&&overflowShown){
                Call(window,"OpenOverflowMenu",top,menu);
                WaitUntil(delegate{window.UpdateLayout();return menu.IsOpen&&VisualTreeHelper.GetChildrenCount(menu)>0;},1200,"g2 » dark menu open",ref all,report);
                foreach(object entry in menu.Items){var item=entry as MenuItem;if(item!=null&&item.Items.Count>0){first=item;break;}}
                bool skin=Object.ReferenceEquals(menu.Template,Ui.DarkMenuTemplate());
                bool surface=SameBrush(MenuSurfaceBrush(menu),Ui.MenuSurface);
                bool entryDark=first!=null&&Object.ReferenceEquals(first.Style,Ui.DarkSubMenuItemStyle())&&SameBrush(first.Foreground,Ui.MenuInk);
                bool separator=false;
                foreach(object line in menu.Items){var sep=line as Separator;if(sep!=null){separator=Object.ReferenceEquals(sep.Style,Ui.DarkSeparatorStyle());break;}}
                topDark=menu.IsOpen&&skin&&surface&&entryDark&&separator;
                topState="open="+menu.IsOpen+" skin="+skin+" surface="+BrushText(MenuSurfaceBrush(menu))+" entryInk="+(first==null?"none":BrushText(first.Foreground))+" separator="+separator;
                menu.IsOpen=false;WaitUntil(delegate{return !menu.IsOpen;},300,"g2 » dark menu closed",ref all,report);
            }
            Check(ref all,report,"g2 the » menu paints the app's dark surface, entries and separators",overflowShown&&topDark,topState);
            bool ribbonDark=false;string ribbonState="the ribbon » button is not shown";
            var ribbonMenu=FieldValue<ContextMenu>(window,"ribbonOverflowMenu");
            var ribbon=FieldOf(window,"ribbonOverflow") as Button;
            if(ribbonShown&&ribbonMenu!=null&&ribbon!=null){
                try{Call(window,"OpenOverflowMenu",ribbon,ribbonMenu);}catch(Exception){}
                WaitUntil(delegate{window.UpdateLayout();return ribbonMenu.IsOpen&&VisualTreeHelper.GetChildrenCount(ribbonMenu)>0;},1200,"g2 ribbon » dark menu open",ref all,report);
                bool skin=Object.ReferenceEquals(ribbonMenu.Template,Ui.DarkMenuTemplate());
                bool surface=SameBrush(MenuSurfaceBrush(ribbonMenu),Ui.MenuSurface);
                bool anyEntry=false;
                foreach(object entry in ribbonMenu.Items){var item=entry as MenuItem;if(item!=null&&Object.ReferenceEquals(item.Style,Ui.DarkSubMenuItemStyle())){anyEntry=true;break;}}
                ribbonDark=ribbonMenu.IsOpen&&skin&&surface&&anyEntry;
                ribbonState="open="+ribbonMenu.IsOpen+" skin="+skin+" surface="+BrushText(MenuSurfaceBrush(ribbonMenu))+" entry="+anyEntry;
                ribbonMenu.IsOpen=false;WaitUntil(delegate{return !ribbonMenu.IsOpen;},300,"g2 ribbon » dark menu closed",ref all,report);
            }
            Check(ref all,report,"g2 the ribbon » menu uses the same dark chrome",ribbonDark,ribbonState);
            /* Light keeps the system menu chrome the user knows (same popup, same entry colours). */
            Call(window,"SetDark",false);
            WaitUntil(delegate{return !(bool)FieldOf(window,"dark");},700,"g2 SetDark false",ref all,report);
            bool lightSystem=false;string lightState="the » menu did not open";
            if(menu!=null&&overflowShown){
                Call(window,"OpenOverflowMenu",top,menu);
                WaitUntil(delegate{window.UpdateLayout();return menu.IsOpen;},1200,"g2 » light menu open",ref all,report);
                bool system=!Object.ReferenceEquals(menu.Template,Ui.DarkMenuTemplate());
                bool entryRestored=first==null||!Object.ReferenceEquals(first.Style,Ui.DarkSubMenuItemStyle());
                bool surfaceLight=!SameBrush(MenuSurfaceBrush(menu),Ui.MenuSurface);
                lightSystem=menu.IsOpen&&system&&entryRestored&&surfaceLight;
                lightState="open="+menu.IsOpen+" system="+system+" surface="+BrushText(MenuSurfaceBrush(menu))+" entryRestored="+entryRestored;
                menu.IsOpen=false;WaitUntil(delegate{return !menu.IsOpen;},300,"g2 » light menu closed",ref all,report);
            }
            if(barFirst!=null){
                // The bar item must also go back to the system chrome: same routed event, light theme.
                try{barFirst.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseDownEvent});}catch(Exception){}
                Pump();window.UpdateLayout();Pump();oldWaitMs+=400;
                bool barRestored=!Object.ReferenceEquals(barFirst.Template,Ui.DarkTopMenuItemTemplate());
                lightSystem=lightSystem&&barRestored;
                lightState+=" barRestored="+barRestored;
            }
            Check(ref all,report,"g2 light keeps the system menu chrome",lightSystem,lightState);
            /* g4: a theme only changes colours. The bar items, the submenu rows and the » hand-over point must
               measure the same in light (system Aero2 templates) and dark (our templates). */
            bool metricsOk=false;string metricsState="no menu bar";
            window.Width=900;window.UpdateLayout();window.ToolbarRefreshOverflow();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-900)<=5;},500,"g4 900px initial",ref all,report);
            if(bar!=null&&bar.Items.Count>0){
                var lightWidths=new List<double>();var darkWidths=new List<double>();var lightSub=new List<double>();var darkSub=new List<double>();
                window.Width=900;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-900)<=5;},500,"g4 light 900px",ref all,report);
                Call(window,"ApplyMenuBarSkin",bar);Pump();oldWaitMs+=300;window.UpdateLayout();
                string lightBar=BarMetrics(window,bar,lightWidths,lightSub);
                window.Width=450;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5;},500,"g4 light 450px",ref all,report);
                int lightCount=bar.Items.Count;
                Call(window,"SetDark",true);WaitUntil(delegate{return (bool)FieldOf(window,"dark");},600,"g4 SetDark true",ref all,report);
                window.Width=900;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-900)<=5;},500,"g4 dark 900px",ref all,report);
                Call(window,"ApplyMenuBarSkin",bar);Pump();oldWaitMs+=300;window.UpdateLayout();
                string darkBar=BarMetrics(window,bar,darkWidths,darkSub);
                window.Width=450;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5;},500,"g4 dark 450px",ref all,report);
                int darkCount=bar.Items.Count;
                bool same=lightWidths.Count>0&&lightWidths.Count==darkWidths.Count&&lightCount==darkCount&&lightSub.Count==darkSub.Count;
                if(same){for(int i=0;i<lightWidths.Count;i++)if(Math.Abs(lightWidths[i]-darkWidths[i])>0.5)same=false;for(int i=0;i<lightSub.Count;i++)if(Math.Abs(lightSub[i]-darkSub[i])>0.5)same=false;}
                metricsOk=same;
                metricsState="light "+lightBar+" at450="+lightCount+" | dark "+darkBar+" at450="+darkCount;
                Call(window,"SetDark",false);WaitUntil(delegate{return !(bool)FieldOf(window,"dark");},600,"g4 SetDark false",ref all,report);
                window.Width=360;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-360)<=5&&(bool)Call(window,"ToolbarOverflowShown",false);},500,"g4 360px overflow restored",ref all,report);
            }
            Check(ref all,report,"g4 dark menu bar and submenu rows measure the same as light",metricsOk,metricsState);
            Call(window,"SetDark",true);WaitUntil(delegate{return (bool)FieldOf(window,"dark");},600,"g3 SetDark true",ref all,report);
            /* g3: the click that opens a moved » parent must only unfold its submenu - the submenu used to be
               pushed back inside the window over the parent, so the same click's release ran 새로 만들기. */
            bool clickOk=false;string clickState="the » menu did not open";
            if(menu!=null&&overflowShown){
                Call(window,"OpenOverflowMenu",top,menu);
                WaitUntil(delegate{window.UpdateLayout();return menu.IsOpen;},1200,"g3 » menu open",ref all,report);
                MenuItem header=null;
                foreach(object entry in menu.Items){var item=entry as MenuItem;if(item!=null&&item.Items.Count>0){header=item;break;}}
                if(header!=null&&menu.IsOpen){
                    var popupSource=PresentationSource.FromVisual(menu) as HwndSource;
                    int windowsBefore=Application.Current.Windows.Count;int docsBefore=window.OpenDocumentCount;
                    string mouse="no hwnd";bool covers=false;
                    if(popupSource!=null){
                        Point screen=header.PointToScreen(new Point(header.ActualWidth/2,header.ActualHeight/2));
                        Point client=ToClient(popupSource.Handle,screen);
                        Win32.SendMessage(popupSource.Handle,0x0200,IntPtr.Zero,LParam(client));KeptPump(300);
                        bool openAfterMove=header.IsSubmenuOpen;
                        Win32.SendMessage(popupSource.Handle,0x0201,(IntPtr)1,LParam(client));
                        WaitUntil(delegate{Popup cp=null;try{cp=header.Template==null?null:header.Template.FindName("PART_Popup",header) as Popup;}catch(Exception){}var cc=cp==null?null:cp.Child as FrameworkElement;return header.IsSubmenuOpen&&cc!=null&&cc.ActualWidth>0&&PresentationSource.FromVisual(cc)!=null;},900,"g3 lbuttondown opened submenu",ref all,report);
                        bool openAfterDown=header.IsSubmenuOpen;
                        Popup clickPopup=null;
                        try{clickPopup=header.Template==null?null:header.Template.FindName("PART_Popup",header) as Popup;}catch(Exception){}
                        var clickChild=clickPopup==null?null:clickPopup.Child as FrameworkElement;
                        if(clickChild!=null&&clickChild.ActualWidth>0&&PresentationSource.FromVisual(clickChild)!=null){
                            Point corner=clickChild.PointToScreen(new Point(0,0));
                            covers=new Rect(corner,clickChild.PointToScreen(new Point(clickChild.ActualWidth,clickChild.ActualHeight))).Contains(screen);
                        }
                        IntPtr capture=Win32.GetCapture();
                        Point up=ToClient(capture,screen);
                        Win32.SendMessage(capture,0x0202,IntPtr.Zero,LParam(up));KeptPump(1200);
                        mouse="click="+client+" capture="+capture.ToInt64()+" header=["+header.Header+"] move="+openAfterMove+" down="+openAfterDown+" popup="+popupSource.Handle.ToInt64()+" hover="+header.IsMouseOver+" menuShow="+SystemParameters.MenuShowDelay;
                    }
                    bool sameDocs=window.OpenDocumentCount==docsBefore;
                    bool sameWindows=Application.Current.Windows.Count==windowsBefore;
                    bool submenuOpened=header.IsSubmenuOpen;
                    bool inkOk=SameBrush(header.Foreground,Ui.MenuInk);
                    clickOk=sameDocs&&sameWindows&&submenuOpened&&!covers&&inkOk;
                    clickState=mouse+" docs="+sameDocs+" windows="+sameWindows+" submenu="+submenuOpened+" coversClick="+covers+" ink="+BrushText(header.Foreground);
                    if(menu.IsOpen)menu.IsOpen=false;
                    header.IsSubmenuOpen=false;WaitUntil(delegate{return !menu.IsOpen&&!header.IsSubmenuOpen;},300,"g3 menus closed",ref all,report);
                }
            }
            Check(ref all,report,"g3 a click on a moved » parent opens only its submenu",clickOk,clickState);
        }catch(Exception error){all=false;report.Append("FAIL g menu skin exception: ").Append(OneLine(error.ToString())).Append((char)10);}
        finally{Discard(window);window.Close();}
    }
    /* b56/b57 UI fixes that need no synthetic input: a view command keeps the selection, black is a
       colour, Escape closes the colour palette before it reaches the find bar, the table tool row stays
       inside a 360 px window, line spacing keeps the reading place when the caret line is off screen,
       Alt+Down reaches the », a bar item returning from the » list takes the bar skin again, and the
       table grid waits for real pointer movement before it opens under a still pointer. */
    static void VerifyFixRound(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            window.Left=20;window.Top=20;window.Width=900;window.Height=620;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-900)<=5;},300,"h1 900px layout",ref all,report);
            var source=(SourceEditor)FieldOf(window,"source");
            /* h1: zoom / base font / colour re-render the text, which used to keep only the caret. */
            window.SetText("# 제목\n\n선택 영역 보존 검사 문단입니다.\n");window.SetMode(true);
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source!=null&&!source.IsReadOnly&&source.Text=="# 제목\n\n선택 영역 보존 검사 문단입니다.\n";},700,"h1 SetText",ref all,report);
            int selectionAt=source.Text.IndexOf("보존",StringComparison.Ordinal);
            source.Select(selectionAt,2);
            WaitUntil(delegate{return source.SelectionStart==selectionAt&&source.SelectionLength==2;},250,"h1 select 보존",ref all,report);
            int selectionBefore=source.SelectionLength;
            double fontBefore=source.FontSize;
            Call(window,"Zoom",new object[]{2.0});
            WaitUntil(delegate{return Math.Abs(source.FontSize-fontBefore)>0.5&&source.SelectionLength==2;},700,"h1 Zoom applied",ref all,report);
            Check(ref all,report,"h1 zoom keeps the selection",selectionBefore==2&&source.SelectionLength==2&&source.SelectionStart==selectionAt,
                "before="+selectionBefore+" after="+source.SelectionLength+" start="+source.SelectionStart+" expected="+selectionAt);
            /* h2: #000000 is a real colour, not the "no colour" value. */
            window.SetText("# 제목\n\n검정 글자 검사\n");
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Text=="# 제목\n\n검정 글자 검사\n";},400,"h2 SetText",ref all,report);
            int wordAt=source.Text.IndexOf("검정",StringComparison.Ordinal);
            source.Select(wordAt,2);
            WaitUntil(delegate{return source.SelectionStart==wordAt&&source.SelectionLength==2;},250,"h2 select 검정",ref all,report);
            Call(window,"ChooseTextColor",new object[]{Colors.Black});
            WaitUntil(delegate{return source.Text.IndexOf("<span style=\"color:#000000\">",StringComparison.Ordinal)>=0;},600,"h2 black span inserted",ref all,report);
            bool colorNone=Object.Equals(FieldOf(window,"lastColorNone"),true);
            string colored=source.Text;
            bool blackSpan=colored.IndexOf("<span style=\"color:#000000\">",StringComparison.Ordinal)>=0;
            Check(ref all,report,"h2 the black swatch writes a black span",!colorNone&&blackSpan,"lastColorNone="+colorNone+" span="+blackSpan+" text="+OneLine(colored));
            /* h3: Escape closes the palette; the find bar keeps its own Escape. */
            window.SetText("팔레트 검사\n");
            WaitUntil(delegate{return source.Text=="팔레트 검사\n";},300,"h3 SetText",ref all,report);
            var arrow=FieldOf(window,"colorArrow") as Button;
            var popup=FieldOf(window,"colorPopup") as Popup;
            bool popupOpened=false,popupClosed=false,barOpen=false,popupWithBar=false,closedWithBar=false,barKept=false,barClosed=false;
            if(arrow!=null&&popup!=null){
                arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(delegate{return popup.IsOpen;},400,"h3 color popup open",ref all,report);
                popupOpened=popup.IsOpen;
                RaiseKey(window,window,Key.Escape);
                WaitUntil(delegate{return !popup.IsOpen;},400,"h3 Escape closes palette",ref all,report);
                popupClosed=!popup.IsOpen;
            }
            Call(window,"ShowSearch");
            var search=(StackPanel)FieldOf(window,"search");
            WaitUntil(delegate{search=(StackPanel)FieldOf(window,"search");return search!=null&&search.Visibility==Visibility.Visible;},400,"h3 ShowSearch visible",ref all,report);
            barOpen=search!=null&&search.Visibility==Visibility.Visible;
            if(barOpen&&arrow!=null&&popup!=null){
                arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(delegate{return popup.IsOpen;},400,"h3 palette open with bar",ref all,report);
                popupWithBar=popup.IsOpen;
                RaiseKey(window,window,Key.Escape);
                WaitUntil(delegate{return !popup.IsOpen;},400,"h3 Escape closes palette over bar",ref all,report);
                closedWithBar=!popup.IsOpen;
                barKept=search.Visibility==Visibility.Visible;
                RaiseKey(window,window,Key.Escape);
                WaitUntil(delegate{return search.Visibility!=Visibility.Visible;},400,"h3 Escape closes bar",ref all,report);
                barClosed=search.Visibility!=Visibility.Visible;
            }
            Check(ref all,report,"h3 Escape closes the palette and the find bar keeps its own Escape",
                popupOpened&&popupClosed&&barOpen&&popupWithBar&&closedWithBar&&barKept&&barClosed,
                "open="+popupOpened+" closed="+popupClosed+" bar="+barOpen+" popupWithBar="+popupWithBar+" closedWithBar="+closedWithBar+" barKept="+barKept+" barClosed="+barClosed);
            VerifyColorChrome(window,ref all,report);
            /* h4: every table tool button has to stay inside a 360 px window (the row was clipped). */
            window.Width=360;window.Height=620;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-360)<=5;},400,"h4 360px layout",ref all,report);
            window.SetText("| a | b |\n| --- | --- |\n| 1 | 2 |\n");
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Text=="| a | b |\n| --- | --- |\n| 1 | 2 |\n";},500,"h4 table SetText",ref all,report);
            source.Select(source.Text.IndexOf("| 1",StringComparison.Ordinal)+2,0);
            WaitUntil(delegate{return source.CaretIndex==source.Text.IndexOf("| 1",StringComparison.Ordinal)+2;},700,"h4 select table row",ref all,report);
            Call(window,"UpdateTableTools");window.UpdateLayout();
            var toolsHost=FieldOf(window,"tableToolsHost") as Border;
            var actions=FieldOf(window,"tableActions") as IList;
            var rootPanel=FieldOf(window,"root") as Panel;
            WaitUntil(delegate{window.UpdateLayout();return toolsHost!=null&&toolsHost.Visibility==Visibility.Visible&&rootPanel!=null&&rootPanel.ActualWidth<=365&&actions!=null&&actions.Count>=11&&((Button)actions[0]).ActualWidth>0;},800,"h4 table tools row laid out",ref all,report);
            bool rowShown=toolsHost!=null&&toolsHost.Visibility==Visibility.Visible;
            double limit=rootPanel==null?window.ActualWidth:rootPanel.ActualWidth;
            int inside=0,outside=0;
            if(actions!=null&&rootPanel!=null)foreach(object entry in actions){
                var button=entry as Button;if(button==null||!button.IsVisible)continue;
                Rect box=button.TransformToAncestor(rootPanel).TransformBounds(new Rect(0,0,button.ActualWidth,button.ActualHeight));
                if(box.Right<=limit+0.5&&box.Left>=-0.5)inside++;else outside++;
            }
            Check(ref all,report,"h4 all 11 table tool buttons stay inside a 360 px window",rowShown&&inside>=11&&outside==0,
                "shown="+rowShown+" inside="+inside+" outside="+outside+" width="+limit.ToString("0.#"));
            foreach(bool searchFirst in new[]{false,true}){
                var orderWin=NewWindow();
                try{
                    orderWin.Width=760;orderWin.Height=520;orderWin.Show();Pump();
                    orderWin.SetText("intro\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n");orderWin.SetMode(true);Pump();
                    var orderSource=(SourceEditor)FieldOf(orderWin,"source");
                    var orderRoot=FieldOf(orderWin,"root") as Panel;
                    var orderRibbon=FieldOf(orderWin,"ribbonHost") as Border;
                    var orderSearch=FieldOf(orderWin,"searchHost") as Border;
                    var orderTable=FieldOf(orderWin,"tableToolsHost") as Border;
                    bool orderMatched;
                    if(searchFirst){
                        orderMatched=!(bool)FieldOf(orderWin,"tableToolsBuilt");
                        Call(orderWin,"ShowSearch");Pump();
                        orderSource.Select(orderSource.Text.IndexOf("| 1",StringComparison.Ordinal)+2,0);
                        Call(orderWin,"UpdateTableTools");Pump();
                    }else{
                        orderSource.Select(orderSource.Text.IndexOf("| 1",StringComparison.Ordinal)+2,0);
                        Call(orderWin,"UpdateTableTools");Pump();
                        orderMatched=!(bool)FieldOf(orderWin,"searchBuilt");
                        Call(orderWin,"ShowSearch");Pump();
                    }
                    orderWin.UpdateLayout();
                    double ry=orderRibbon!=null&&orderRoot!=null?orderRibbon.TranslatePoint(new Point(0,0),orderRoot).Y:-1;
                    double sy=orderSearch!=null&&orderRoot!=null?orderSearch.TranslatePoint(new Point(0,0),orderRoot).Y:-1;
                    double ty=orderTable!=null&&orderRoot!=null?orderTable.TranslatePoint(new Point(0,0),orderRoot).Y:-1;
                    bool stacked=orderMatched&&orderSearch!=null&&orderTable!=null&&orderSearch.Visibility==Visibility.Visible&&orderTable.Visibility==Visibility.Visible&&ry>=0&&sy>ry+10&&ty>sy+10;
                    Check(ref all,report,"h4b search bar sits above table toolbar ("+(searchFirst?"search-first":"table-first")+")",stacked,
                        "orderMatched="+orderMatched+" ribbonY="+ry.ToString("0.#")+" searchY="+sy.ToString("0.#")+" tableY="+ty.ToString("0.#"));
                }finally{Discard(orderWin);orderWin.Close();Pump();}
            }
            /* h5: line spacing keeps the reading place when the caret line is off screen. */
            window.Width=700;window.Height=520;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-700)<=5;},300,"h5 700px layout",ref all,report);
            var lines=new StringBuilder();
            for(int i=0;i<500;i++)lines.Append("본문 줄 ").Append(i).Append('\n');
            window.SetText(lines.ToString());
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return source.Document.LineCount>=500;},500,"h5 500-line SetText",ref all,report);
            source.CaretIndex=0;source.ScrollToVerticalOffset(1500);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.VerticalOffset>=1000&&source.GetFirstVisibleLineIndex()>0;},400,"h5 scroll offset 1500",ref all,report);
            int firstBefore=source.GetFirstVisibleLineIndex();
            Call(window,"SetLinePercent",new object[]{200.0});window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs((double)FieldOf(window,"linePercent")-200.0)<0.1&&source.TextArea.TextView.VisualLinesValid;},900,"h5 SetLinePercent 200",ref all,report);
            int firstAfter=source.GetFirstVisibleLineIndex();
            Check(ref all,report,"h5 line spacing keeps the reading place with the caret off screen",
                firstBefore>0&&Math.Abs(firstAfter-firstBefore)<=2,"before="+firstBefore+" after="+firstAfter+" viewport="+source.ViewportHeight.ToString("0.#"));
            Call(window,"SetLinePercent",new object[]{150.0});
            WaitUntil(delegate{return Math.Abs((double)FieldOf(window,"linePercent")-150.0)<0.1;},400,"h5 SetLinePercent 150",ref all,report);
            /* h6 / S3-06: the same chord belongs to the document or to the focused overflow row. */
            window.Width=360;window.UpdateLayout();window.ToolbarRefreshOverflow();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-360)<=5&&window.ToolbarOverflowShown(false)&&window.ToolbarOverflowShown(true);},1000,"h6 both 360px overflow rows shown",ref all,report);
            var topMenu=FieldValue<ContextMenu>(window,"topOverflowMenu");
            var topButton=FieldValue<Button>(window,"topOverflow");
            VerifyOverflowKeyOwnership(window,source,ref all,report);
            /* h7: a bar item that was parked in the » list takes the bar skin again when it comes back. */
            window.Width=450;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5;},300,"h7 450px layout",ref all,report);
            Call(window,"SetDark",true);
            WaitUntil(delegate{return (bool)FieldOf(window,"dark");},700,"h7 SetDark true",ref all,report);
            window.Width=450;window.UpdateLayout();window.ToolbarRefreshOverflow();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5&&(bool)Call(window,"ToolbarOverflowShown",false);},1000,"h7 dark 450px overflow",ref all,report);
            var bar=FieldValue<Menu>(window,"topMenu");
            MenuItem parked=null;bool parkedDark=false,backOnBar=false,barSkin=false;
            if(topMenu!=null&&bar!=null&&topButton!=null){
                /* the parked bar menus are the ones that are in the bar now but reappear inside the » list */
                var onBar=new List<MenuItem>();
                foreach(object entry in bar.Items){var item=entry as MenuItem;if(item!=null)onBar.Add(item);}
                Call(window,"OpenOverflowMenu",topButton,topMenu);
                WaitUntil(delegate{window.UpdateLayout();return topMenu.IsOpen&&topMenu.Items.Count>0;},1000,"h7 OpenOverflowMenu dark",ref all,report);
                foreach(object entry in topMenu.Items){
                    var item=entry as MenuItem;
                    /* bar menus carry no Tag; a ribbon command that moved into the list is tagged with its
                       OverflowCommand, so only a real bar item answers this check */
                    if(item!=null&&item.Tag==null&&item.Items.Count>0&&!onBar.Contains(item)){parked=item;break;}
                }
                parkedDark=parked!=null&&Object.ReferenceEquals(parked.Style,Ui.DarkSubMenuItemStyle());
                if(topMenu.IsOpen){topMenu.IsOpen=false;WaitUntil(delegate{return !topMenu.IsOpen;},300,"h7 close overflow menu",ref all,report);}else oldWaitMs+=300;
                Call(window,"SetDark",false);
                WaitUntil(delegate{return !(bool)FieldOf(window,"dark");},700,"h7 SetDark false",ref all,report);
                window.Width=1400;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-1400)<=5&&(parked==null||bar.Items.IndexOf(parked)>=0);},1000,"h7 1400px light return",ref all,report);
                backOnBar=parked!=null&&bar.Items.IndexOf(parked)>=0;
                barSkin=parked!=null&&!Object.ReferenceEquals(parked.Style,Ui.DarkSubMenuItemStyle())&&!Object.ReferenceEquals(parked.Template,Ui.DarkTopMenuItemTemplate());
            }
            /* the other direction: parked in light, themed while parked, then returned in dark. Only the
               move itself can restore the bar shape here - RefreshMenuBarSkin sees the same theme flag. */
            bool darkReturn=false;
            if(parked!=null&&topButton!=null){
                window.Width=450;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-450)<=5&&bar.Items.IndexOf(parked)<0;},600,"h7 park at 450px light",ref all,report);
                Call(window,"SetDark",true);
                WaitUntil(delegate{return (bool)FieldOf(window,"dark");},700,"h7 SetDark true while parked",ref all,report);
                window.Width=1400;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-1400)<=5&&bar.Items.IndexOf(parked)>=0;},900,"h7 dark return at 1400px",ref all,report);
                darkReturn=bar.Items.IndexOf(parked)>=0&&Object.ReferenceEquals(parked.Style,Ui.DarkTopMenuItemStyle());
                Call(window,"SetDark",false);
                WaitUntil(delegate{return !(bool)FieldOf(window,"dark");},500,"h7 SetDark false restore",ref all,report);
            }
            Check(ref all,report,"h7 a bar item back from the » list takes the bar skin",parkedDark&&backOnBar&&barSkin&&darkReturn,
                "parkedDark="+parkedDark+" backOnBar="+backOnBar+" barSkin="+barSkin+" darkReturn="+darkReturn);
            /* h8: the table grid must not open just because the ribbon appeared under a still pointer. */
            window.Width=1000;window.Height=620;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-1000)<=5;},300,"h8 1000px layout",ref all,report);
            Call(window,"SetMode",new object[]{false});
            WaitUntil(delegate{return source.IsReadOnly;},700,"h8 SetMode false",ref all,report);
            var tableButton=FieldOf(window,"tableButton") as Button;
            Call(window,"SetMode",new object[]{true});
            WaitUntil(delegate{return !source.IsReadOnly&&(tableButton==null||tableButton.IsVisible);},700,"h8 SetMode true",ref all,report);
            /* the layout change alone raises MouseEnter on the button that appeared under the pointer */
            if(tableButton!=null)tableButton.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent});
            KeptPump(300);
            var picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool stillClosed=picker==null||!picker.IsOpen;
            object anchorValue=FieldOf(window,"tableHoverScreen");
            Point anchor=(anchorValue is Point)?(Point)anchorValue:new Point(0,0);
            Call(window,"TableHoverMoved",new object[]{anchor});
            picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool samePointClosed=picker==null||!picker.IsOpen;
            bool openedOnMove=(bool)Call(window,"TableHoverMoved",new object[]{new Point(anchor.X+40,anchor.Y)});
            picker=FieldValue<ContextMenu>(window,"tablePickerMenu");
            bool hoverOpened=openedOnMove&&picker!=null&&picker.IsOpen;
            if(picker!=null){picker.IsOpen=false;WaitUntil(delegate{return !picker.IsOpen;},200,"h8 close hover picker",ref all,report);}else oldWaitMs+=200;
            Check(ref all,report,"h8 the table grid waits for real pointer movement before it opens",
                stillClosed&&samePointClosed&&hoverOpened,
                "still="+stillClosed+" samePoint="+samePointClosed+" moved="+hoverOpened);
        }catch(Exception error){all=false;report.Append("FAIL h fix-round exception: ").Append(OneLine(error.ToString())).Append((char)10);}
        finally{Discard(window);window.Close();}
    }
    static void VerifyOverflowKeyOwnership(MainWindow window,SourceEditor source,ref bool all,StringBuilder report){
        var oldModifiers=MainWindow.ShortcutModifiersProbe;
        var oldProfile=ShortcutStore.Current;
        var top=FieldValue<ContextMenu>(window,"topOverflowMenu");
        var ribbon=FieldValue<ContextMenu>(window,"ribbonOverflowMenu");
        try{
            ShortcutStore.Apply(ShortcutStore.Defaults);
            window.SetText("alpha\nbeta\ngamma");window.SetMode(true);Pump();
            source.Select(0,0);
            window.Activate();Keyboard.Focus(source.TextArea);
            WaitUntil(delegate{return source.TextArea.IsKeyboardFocusWithin;},500,"S3-06 editor focus",ref all,report);
            MainWindow.ShortcutModifiersProbe=ModifierKeys.Alt;
            RaiseKey(source.TextArea,window,Key.Down);
            bool moved=source.Document.GetText(source.Document.GetLineByNumber(1))=="beta"&&
                source.Document.GetText(source.Document.GetLineByNumber(2))=="alpha";
            Check(ref all,report,"S3-06 editor Alt+Down moves the line instead of opening either overflow",moved&&!top.IsOpen&&!ribbon.IsOpen,"moved="+moved);
            foreach(bool topRow in new[]{true,false}){
                var button=FieldValue<Button>(window,topRow?"topOverflow":"ribbonOverflow");
                var menu=topRow?top:ribbon;var other=topRow?ribbon:top;
                Keyboard.Focus(button);
                WaitUntil(delegate{return button.IsKeyboardFocused;},500,"S3-06 overflow button focus",ref all,report);
                bool focused=button.IsKeyboardFocused;
                RaiseKey(button,window,Key.Down);
                Check(ref all,report,"S3-06 focused "+(topRow?"top":"ribbon")+" overflow opens from Alt+Down",focused&&button.IsTabStop&&menu.IsOpen&&!other.IsOpen,
                    "focused="+focused+" open="+menu.IsOpen);
                menu.IsOpen=false;Pump();
            }
        }finally{
            top.IsOpen=false;ribbon.IsOpen=false;
            FieldSet(window,"shortcutAltRelease",false);
            MainWindow.ShortcutModifiersProbe=oldModifiers;
            ShortcutStore.Apply(oldProfile);
        }
    }
    static void VerifyColorChrome(MainWindow window,ref bool all,StringBuilder report){
        bool oldDark=(bool)FieldOf(window,"dark");
        try{
            Call(window,"EnsureColorPopupBuilt");
            var faces=FieldValue<List<Border>>(window,"colorSwatchFaces");
            var indicator=FieldValue<Border>(window,"colorSwatch");
            var overflow=new ContextMenu();
            var items=(object[])Call(window,"ColorOverflowItems");
            foreach(object item in items)overflow.Items.Add(item);
            var palette=(UniformGrid)((MenuItem)items[3]).Header;
            var clone=(Canvas)Call(window,"OverflowColorIcon");
            var overflowIndicator=(Border)clone.Children[clone.Children.Count-1];
            Call(window,"ChooseNoColor");
            foreach(bool darkTheme in new[]{true,false}){
                Call(window,"SetDarkNow",darkTheme);
                Call(window,"ApplyMenuSkin",overflow);
                Pump();
                var ink=(Brush)window.Resources["Ink"];
                var line=(Brush)window.Resources["ButtonLine"];
                bool borders=faces.Count==32&&palette.Children.Count==faces.Count;
                for(int i=0;borders&&i<faces.Count;i++){
                    var face=(Border)((Button)palette.Children[i]).Content;
                    borders=SameBrush(faces[i].BorderBrush,line)&&SameBrush(face.BorderBrush,line)&&SameBrush(face.Background,faces[i].Background);
                }
                Check(ref all,report,"R2-22 regular and overflow swatch borders follow ButtonLine",borders,"dark="+darkTheme);
                Check(ref all,report,"R2-22 default-colour glyphs follow Ink",SameBrush(indicator.Background,ink)&&SameBrush(overflowIndicator.Background,ink),"dark="+darkTheme);
                FieldSet(window,"colorKeyboardIndex",0);
                Call(window,"ShowColorKeyboardSelection");
                bool selected=SameBrush(faces[0].BorderBrush,ink)&&SameBrush(faces[1].BorderBrush,line);
                Call(window,"ClearColorKeyboardSelection");
                Check(ref all,report,"R2-22 keyboard highlight resets to ButtonLine",selected&&SameBrush(faces[0].BorderBrush,line),"dark="+darkTheme);
            }
            Call(window,"RecordTextColorChoice",Colors.Black);
            Pump();
            Check(ref all,report,"R2-22 explicit black still paints both glyphs black",SameBrush(indicator.Background,Brushes.Black)&&SameBrush(overflowIndicator.Background,Brushes.Black),"");
        }finally{Call(window,"SetDarkNow",oldDark);}
    }
    /* b58 view items (view bughunt, 2026-10-31): the table outdent/indent tooltips were rewritten in
       Korean on every toolbar refresh, word wrap dropped the reading place and left a far-right caret
       off screen, and reading mode left the size dropdown and the colour palette floating over the
       folded ribbon. */
    static void VerifyViewBughuntRound(ref bool all,StringBuilder report){
        Progress("v-start");
        MainWindow window=NewWindow();
        bool oldHide=(bool)typeof(MainWindow).GetField("hideMarkers",Members).GetValue(null);
        string oldLanguage=null;
        try{
            window.Left=20;window.Top=20;window.Width=900;window.Height=620;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-900)<=5;},300,"v1 900px layout",ref all,report);
            var source=(SourceEditor)FieldOf(window,"source");
            /* v1: every update rewrites both tooltips, so the disabled reason and the plain caption must
               follow the UI language without any document or caret change in between. */
            window.SetText("- item\n  | a |\n  | --- |\n  | b |\n");window.SetMode(true);ApplyHideMarkers(window,false,ref all,report);
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return !source.IsReadOnly&&source.Text.IndexOf("| b",StringComparison.Ordinal)>=0;},600,"v1 SetText+SetMode",ref all,report);
            source.Select(source.Text.IndexOf("| b",StringComparison.Ordinal)+2,0);
            WaitUntil(delegate{return source.CaretIndex==source.Text.IndexOf("| b",StringComparison.Ordinal)+2;},200,"v1 select table cell",ref all,report);
            oldLanguage=(string)FieldOf(window,"language");
            FieldSet(window,"language","en");Call(window,"UpdateTools");
            var actions=FieldOf(window,"tableActions") as IList;
            var outdentButton=actions==null?null:actions[9] as Button;
            var indentButton=actions==null?null:actions[10] as Button;
            WaitUntil(delegate{return outdentButton==null||String.Equals(outdentButton.ToolTip as string,"Outdent table",StringComparison.Ordinal);},250,"v1 en tooltip",ref all,report);
            string enOutdent=outdentButton==null?null:(outdentButton.ToolTip as string);
            string enIndent=indentButton==null?null:(indentButton.ToolTip as string);
            bool enOk=String.Equals(enOutdent,"Outdent table",StringComparison.Ordinal)
                &&String.Equals(enIndent,"Cannot indent further because the table is already inside a list item",StringComparison.Ordinal);
            FieldSet(window,"language","ko");Call(window,"UpdateTools");
            WaitUntil(delegate{return outdentButton==null||String.Equals(outdentButton.ToolTip as string,"표 내어쓰기",StringComparison.Ordinal);},250,"v1 ko tooltip",ref all,report);
            string koOutdent=outdentButton==null?null:(outdentButton.ToolTip as string);
            string koIndent=indentButton==null?null:(indentButton.ToolTip as string);
            bool koOk=String.Equals(koOutdent,"표 내어쓰기",StringComparison.Ordinal)
                &&String.Equals(koIndent,"표가 이미 목록 항목 안에 있어 더 들여쓸 수 없습니다.",StringComparison.Ordinal);
            Check(ref all,report,"v1 table level tooltips follow the UI language on every refresh",enOk&&koOk,
                "en=["+enIndent+"]/["+enOutdent+"] ko=["+koIndent+"]/["+koOutdent+"]");
            /* v2: word wrap off re-lays every line; a caret the reader scrolled away from must keep the
               same line at the top instead of the same pixel offset. */
            window.Width=700;window.Height=520;window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-700)<=5;},300,"v2 700px layout",ref all,report);
            var wrapped=new StringBuilder();
            for(int i=0;i<300;i++){
                wrapped.Append("문단 ").Append(i).Append(' ');
                for(int j=0;j<40;j++)wrapped.Append("가나다라마바사 ");
                wrapped.Append('\n');
            }
            window.SetText(wrapped.ToString());Call(window,"SetWrap",new object[]{true});
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return (bool)FieldOf(window,"wordWrap")&&source.Document.LineCount>=300;},700,"v2 SetText+SetWrap true",ref all,report);
            source.CaretIndex=0;source.ScrollToVerticalOffset(4000);window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return source.VerticalOffset>=2000&&source.GetFirstVisibleLineIndex()>0;},500,"v2 scroll offset 4000",ref all,report);
            int wrapFirst=source.GetFirstVisibleLineIndex();
            Call(window,"SetWrap",new object[]{false});window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return !(bool)FieldOf(window,"wordWrap")&&source.TextArea.TextView.VisualLinesValid;},1100,"v2 SetWrap false",ref all,report);
            int noWrapFirst=source.GetFirstVisibleLineIndex();
            Check(ref all,report,"v2 word wrap off keeps the reading line with the caret off screen",
                wrapFirst>0&&Math.Abs(noWrapFirst-wrapFirst)<=2,
                "before="+wrapFirst+" after="+noWrapFirst+" offset="+source.VerticalOffset.ToString("0.#")+" viewport="+source.ViewportHeight.ToString("0.#"));
            /* v3: a caret at the end of a long wrapped line is at the viewport's right edge only after
               wrap leaves; turning wrap off must scroll horizontally to it. */
            var longLine=new StringBuilder();
            for(int i=0;i<120;i++)longLine.Append("가나다라마바사 ");
            window.SetText(longLine.ToString());Call(window,"SetWrap",new object[]{true});
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return (bool)FieldOf(window,"wordWrap")&&source.Text.Length>=800;},600,"v3 SetText+SetWrap true",ref all,report);
            source.CaretIndex=source.Document.TextLength;source.TextArea.Caret.BringCaretToView();window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return (bool)Call(window,"CaretLineOnScreen");},400,"v3 CaretLineOnScreen",ref all,report);
            bool caretLineOnScreen=(bool)Call(window,"CaretLineOnScreen");
            Call(window,"SetWrap",new object[]{false});window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();return !(bool)FieldOf(window,"wordWrap")&&source.TextArea.TextView.VisualLinesValid;},1100,"v3 SetWrap false",ref all,report);
            Rect caretRect=source.TextArea.Caret.CalculateCaretRectangle();
            bool caretRight=!caretRect.IsEmpty&&caretRect.Right>=source.HorizontalOffset-1&&caretRect.Right<=source.HorizontalOffset+source.ViewportWidth+1;
            Check(ref all,report,"v3 word wrap off pulls a far-right caret back on screen",
                caretLineOnScreen&&caretRight,
                "onScreen="+caretLineOnScreen+" caret="+caretRect.Left.ToString("0.#")+".."+caretRect.Right.ToString("0.#")+" offset="+source.HorizontalOffset.ToString("0.#")+" viewport="+source.ViewportWidth.ToString("0.#"));
            /* v4: reading mode folds the ribbon; the size dropdown and the colour palette must fold with it. */
            var sizesBox=FieldValue<ComboBox>(window,"sizes");
            var palette=FieldValue<Popup>(window,"colorPopup");
            bool sizeOpened=false,sizeClosed=false,paletteOpened=false,paletteClosed=false;
            if(sizesBox!=null){
                sizesBox.IsDropDownOpen=true;WaitUntil(delegate{return sizesBox.IsDropDownOpen;},400,"v4 size dropdown open",ref all,report);
                sizeOpened=sizesBox.IsDropDownOpen;
                Call(window,"SetMode",new object[]{false});WaitUntil(delegate{return source.IsReadOnly&&!sizesBox.IsDropDownOpen;},700,"v4 SetMode false closed sizes",ref all,report);
                sizeClosed=!sizesBox.IsDropDownOpen;
                Call(window,"SetMode",new object[]{true});WaitUntil(delegate{return !source.IsReadOnly;},700,"v4 SetMode true",ref all,report);
            }
            if(palette!=null){
                palette.IsOpen=true;WaitUntil(delegate{return palette.IsOpen;},400,"v4 palette open",ref all,report);
                paletteOpened=palette.IsOpen;
                Call(window,"SetMode",new object[]{false});WaitUntil(delegate{return source.IsReadOnly&&!palette.IsOpen;},700,"v4 SetMode false closed palette",ref all,report);
                paletteClosed=!palette.IsOpen;
            }
            Check(ref all,report,"v4 reading mode closes the size dropdown and the colour palette",
                sizeOpened&&sizeClosed&&paletteOpened&&paletteClosed,
                "size="+sizeOpened+"->"+sizeClosed+" palette="+paletteOpened+"->"+paletteClosed);
            /* v5: the 원문 toggle attaches or detaches the preview, which changes whether the
               caret line is a table row. The table tool row and the five block buttons its gate
               owns must follow immediately, without a caret move or a keystroke. */
            window.SetText("before\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n\nafter\n");
            Call(window,"SetMode",new object[]{true});
            source=(SourceEditor)FieldOf(window,"source");
            WaitUntil(delegate{return !source.IsReadOnly&&source.Text.IndexOf("| 1",StringComparison.Ordinal)>=0;},500,"v5 SetText+SetMode",ref all,report);
            var toolsHost=FieldOf(window,"tableToolsHost") as Border;
            var headingButton=FieldOf(window,"headingButton") as Button;
            var listButton=FieldOf(window,"listButton") as Button;
            var taskButton=FieldOf(window,"taskButton") as Button;
            var quoteButton=FieldOf(window,"quoteButton") as Button;
            var ruleButton=FieldOf(window,"ruleButton") as Button;
            source.Select(source.Text.IndexOf("| 1",StringComparison.Ordinal)+2,0);Call(window,"UpdateTools");
            WaitUntil(delegate{return toolsHost!=null&&toolsHost.Visibility==Visibility.Visible;},600,"v5 live table tools visible",ref all,report);
            bool rowLive=toolsHost!=null&&toolsHost.Visibility==Visibility.Visible;
            bool gatedLive=headingButton!=null&&listButton!=null&&taskButton!=null&&quoteButton!=null&&ruleButton!=null
                &&!headingButton.IsEnabled&&!listButton.IsEnabled&&!taskButton.IsEnabled&&!quoteButton.IsEnabled&&!ruleButton.IsEnabled;
            var previewBox=(CheckBox)FieldOf(window,"preview");
            FieldSet(window,"loading",true);previewBox.IsChecked=true;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");
            WaitUntil(delegate{return toolsHost!=null&&toolsHost.Visibility==Visibility.Collapsed;},800,"v5 raw SwitchSurface collapsed table tools",ref all,report);
            bool rowHiddenRaw=toolsHost!=null&&toolsHost.Visibility==Visibility.Collapsed;
            bool openRaw=headingButton!=null&&listButton!=null&&taskButton!=null&&quoteButton!=null&&ruleButton!=null
                &&headingButton.IsEnabled&&listButton.IsEnabled&&taskButton.IsEnabled&&quoteButton.IsEnabled&&ruleButton.IsEnabled;
            FieldSet(window,"loading",true);previewBox.IsChecked=false;FieldSet(window,"loading",false);
            Call(window,"SwitchSurface");
            WaitUntil(delegate{return toolsHost!=null&&toolsHost.Visibility==Visibility.Visible;},800,"v5 raw SwitchSurface back restored table tools",ref all,report);
            bool rowBack=toolsHost!=null&&toolsHost.Visibility==Visibility.Visible;
            bool gatedBack=headingButton!=null&&listButton!=null&&taskButton!=null&&quoteButton!=null&&ruleButton!=null
                &&!headingButton.IsEnabled&&!listButton.IsEnabled&&!taskButton.IsEnabled&&!quoteButton.IsEnabled&&!ruleButton.IsEnabled;
            Check(ref all,report,"v5 원문 toggle updates the table tool row and the in-table button gate at once",
                rowLive&&gatedLive&&rowHiddenRaw&&openRaw&&rowBack&&gatedBack,
                "liveRow="+rowLive+" liveGate="+gatedLive+" rawRow="+rowHiddenRaw+" rawOpen="+openRaw+" backRow="+rowBack+" backGate="+gatedBack);
        }catch(Exception error){all=false;report.Append("FAIL v view bughunt exception: ").Append(OneLine(error.ToString())).Append((char)10);}
        finally{
            typeof(MainWindow).GetField("hideMarkers",Members).SetValue(null,oldHide);
            if(oldLanguage!=null)FieldSet(window,"language",oldLanguage);
            Discard(window);window.Close();
        }
    }
    static void VerifyRound8ViewFixes(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        var editor=FieldValue<SourceEditor>(window,"source");
        try{
            window.SetText("view settings\n");window.SetMode(true);Pump();
            editor.SimulateImeComposition();
            Call(window,"SetLinePercent",200.0);Call(window,"SetWrapNow",false);Call(window,"SetBaseFont",editor.FontFamily.Source,18.0);
            bool queued=(bool)FieldOf(window,"linePercentQueued")&&(bool)FieldOf(window,"wrapQueued")&&FieldOf(window,"pendingViewSettings")!=null;
            editor.AbandonComposition("view probe");Pump();
            Check(ref all,report,"R8-02 composition defers view changes until settlement",queued&&!(bool)FieldOf(window,"linePercentQueued")&&!(bool)FieldOf(window,"wrapQueued")&&FieldOf(window,"pendingViewSettings")==null&&Math.Abs((double)FieldOf(window,"linePercent")-200)<.01&&!(bool)FieldOf(window,"wordWrap")&&Math.Abs(editor.FontSize-18)<.01,"queued="+queued);
            editor.SimulateImeCommit(1);
            Call(window,"SetLinePercent",125.0);Call(window,"SetWrapNow",true);Call(window,"SetBaseFont",editor.FontFamily.Source,20.0);
            bool parked=(bool)FieldOf(window,"linePercentQueued")&&(bool)FieldOf(window,"wrapQueued")&&FieldOf(window,"pendingViewSettings")!=null;
            editor.Document=new ICSharpCode.AvalonEdit.Document.TextDocument("replacement");
            editor.ResetCompositionSimulation();Pump();
            bool cleared=!(bool)FieldOf(window,"linePercentQueued")&&!(bool)FieldOf(window,"wrapQueued")&&FieldOf(window,"pendingViewSettings")==null;
            Call(window,"SetLinePercent",150.0);Call(window,"SetWrapNow",true);Call(window,"SetBaseFont",editor.FontFamily.Source,16.0);Pump();
            Check(ref all,report,"R8-02 document replacement clears parked view changes and permits new ones",parked&&cleared&&Math.Abs((double)FieldOf(window,"linePercent")-150)<.01&&(bool)FieldOf(window,"wordWrap")&&Math.Abs(editor.FontSize-16)<.01,"parked="+parked+" cleared="+cleared);
            window.SetMode(false);window.SetReadingImmersion(true);Pump();
            var area=FieldValue<Grid>(window,"area");var host=FieldValue<Border>(window,"searchHost");
            window.ImmersionProbePinned=true;Call(window,"ShowSearch");window.UpdateLayout();Pump();
            bool pinned=window.ReadingImmersed&&host.Visibility==Visibility.Visible&&Math.Abs(host.Margin.Top-32)<.01&&Math.Abs(area.Margin.Top)<.01;
            window.ImmersionProbePinned=false;window.UpdateLayout();Pump();
            bool hover=host.Margin.Top==32&&area.Margin.Top==0;
            Call(window,"CloseSearch");Pump();bool closed=host.Margin.Top==0&&area.Margin.Top==0;
            window.ImmersionProbePinned=true;Pump();bool editorInset=area.Margin.Top==32;
            Call(window,"ShowSearch");window.SetReadingImmersion(false);Pump();
            bool exited=host.Margin.Top==0&&area.Margin.Top==0;
            Check(ref all,report,"R8-11 immersive search receives the top inset and exit clears it",pinned&&hover&&closed&&editorInset&&exited,"pinned="+pinned+" hover="+hover+" closed="+closed+" editor="+editorInset+" exit="+exited);
            Call(window,"EnsureFolderTabContent");
            FieldSet(window,"folderRootRequest",123);FieldSet(window,"pendingFolderPick",123);
            Call(window,"RebuildFolderRoot",Path.GetTempPath(),true,null,null,false,false);
            bool folderKept=(int)FieldOf(window,"folderRootRequest")==123&&(int)FieldOf(window,"pendingFolderPick")==123;
            Check(ref all,report,"R8-24 automatic refresh cannot supersede pending manual folder pick",folderKept,"pending="+FieldOf(window,"pendingFolderPick")+" request="+FieldOf(window,"folderRootRequest"));
        }catch(Exception error){all=false;report.Append("FAIL R8 view fixes exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{FieldSet(window,"pendingFolderPick",0);if(editor!=null)editor.ResetCompositionSimulation();Discard(window);window.Close();}
    }
    static void VerifyInkRegistryPruning(ref bool all,StringBuilder report){
        var paths=(IList)typeof(Ui).GetField("inkPaths",Members).GetValue(null);
        var keep=(Canvas)Ui.GridIcon("image");
        var keptPath=keep.Children[0];
        var retired=new List<WeakReference>();
        for(int i=0;i<64;i++){
            Ui.GridIcon("image");
            retired.Add((WeakReference)paths[paths.Count-1]);
        }
        Pump();GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        // The next ordinary icon creation must reap the dead registrations without a theme change.
        Ui.GridIcon("image");
        int dead=0,remaining=0;
        foreach(var reference in retired)if(!reference.IsAlive){dead++;if(paths.Contains(reference))remaining++;}
        bool live=false;
        foreach(WeakReference reference in paths)if(Object.ReferenceEquals(reference.Target,keptPath)){live=true;break;}
        GC.KeepAlive(keep);
        Check(ref all,report,"R3-22 icon creation reaps dead registrations and preserves a live path",dead>0&&remaining==0&&live,
            "retired="+dead+" remaining="+remaining+" live="+live);
    }
    /* b57: the two measured toolbar rows must settle in one pass per width, and a bar menu that spent time
       in the » list must open its dropdown where it did before the move. The resize walk goes through the
       real path: setting Width raises SizeChanged at the forced layout, and the posted Background pass then
       runs inside Pump. */
    static void VerifyOverflowStability(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            window.Left=20;window.Top=20;window.Width=1100;window.Height=620;
            window.SetMode(true);Call(window,"SetDark",false);
            window.UpdateLayout();
            WaitUntil(delegate{window.UpdateLayout();var u=FieldOf(window,"undoButton") as Button;return u!=null&&u.IsVisible;},800,"i1 initial layout",ref all,report);
            var undo=FieldOf(window,"undoButton") as Button;
            bool firstKept=undo!=null;
            int firstHiddenAt=-1,worstPasses=0,selfPasses=0;
            int previous=window.overflowPassCount;
            var walk=new StringBuilder();
            for(int width=1100;width>=450;width-=25){
                window.Width=width;window.UpdateLayout();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-width)<=5;},300,"i1 width "+width,ref all,report);
                int passes=window.overflowPassCount-previous;previous=window.overflowPassCount;
                if(passes>worstPasses)worstPasses=passes;
                if(undo==null||!undo.IsVisible){firstKept=false;if(firstHiddenAt<0)firstHiddenAt=width;}
                /* The » gap and the visibility changes this pass made are laid out next; neither may post
                   another full pass (that would feed the pass its own result again). */
                int settled=window.overflowPassCount;
                window.UpdateLayout();KeptPump(140);window.UpdateLayout();
                int extra=window.overflowPassCount-settled;
                if(extra>selfPasses)selfPasses=extra;
                if(width==1100||width==950||width==750||width==550||width==450)
                    walk.Append(' ').Append(width).Append(':').Append(passes).Append('p')
                        .Append(passes>3?"!":"").Append(undo!=null&&undo.IsVisible?"":"/hidden");
            }
            Check(ref all,report,"i1 the toolbar overflow settles in one pass per width and keeps the first unit",
                undo!=null&&firstKept&&selfPasses==0&&worstPasses<=3&&(bool)Call(window,"ToolbarOverflowShown",true),
                "firstUnitHiddenAt="+firstHiddenAt+" worstPasses="+worstPasses+" selfScheduled="+selfPasses
                    +" narrowOverflow="+(bool)Call(window,"ToolbarOverflowShown",true)+" walk="+walk);
            /* i2: the same bar MenuItem is put back on the bar when the window widens; its dropdown must
               open at the position it had before it moved into the » list. A hidden desktop can refuse to
               keep a bar submenu popup open, so the placements the hook records on the popup are read as
               well - the real rectangle is compared whenever both opens really stayed open. */
            bool menuOk=false;string menuState="no menu bar";
            var bar=FieldValue<Menu>(window,"topMenu");
            var topButton=FieldOf(window,"topOverflow") as Button;
            var overflowMenu=FieldValue<ContextMenu>(window,"topOverflowMenu");
            MenuItem item=null;
            int parkedWidth=0;
            if(bar!=null&&topButton!=null&&overflowMenu!=null){
                window.Width=1000;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-1000)<=5&&bar.Items.Count>0;},500,"i2 1000px initial",ref all,report);
                var topItems=new List<MenuItem>();
                foreach(var entry in window.ToolbarOverflowSources(false)){
                    var candidate=entry as MenuItem;
                    if(candidate!=null&&candidate.HasItems&&bar.Items.Contains(candidate))topItems.Add(candidate);
                }
                /* At the end of i1, every menu may already be parked in »; look for a submenu on
                   the restored wide bar first. Skip the shortcut settings item: it opens a dialog
                   on click, not a dropdown. Try narrower widths until a real submenu moves. */
                for(int width=450;width>=360&&item==null;width-=30){
                    window.Width=width;window.UpdateLayout();window.ToolbarRefreshOverflow();
                    WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-width)<=5;},240,"i2 find parked item at "+width,ref all,report);
                    if(!(bool)Call(window,"ToolbarOverflowShown",false))continue;
                    for(int i=overflowMenu.Items.Count-1;i>=0;i--){
                        var candidate=overflowMenu.Items[i] as MenuItem;
                        if(candidate==null||topItems.IndexOf(candidate)<0)continue;
                        if(!(bool)Call(window,"ToolbarOverflowMenuHas",false,candidate))continue;
                        item=candidate;parkedWidth=width;break;
                    }
                }
                if(item==null)menuState="no bar menu moved into the » list at 450..360";
            }
            if(item!=null&&topButton!=null&&overflowMenu!=null){
                window.Width=1000;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-1000)<=5&&bar.Items.IndexOf(item)>=0;},500,"i2 1000px wide item",ref all,report);
                Rect wideItem=ScreenRect(item);
                bool wideOpen=false;
                Rect widePopup=OpenSubmenuRect(window,item,2,out wideOpen);
                Popup templatePopup=ItemPopup(item);
                double baseH=templatePopup==null?0:templatePopup.HorizontalOffset;
                double baseV=templatePopup==null?0:templatePopup.VerticalOffset;
                double gapX=wideOpen&&!wideItem.IsEmpty?widePopup.Left-wideItem.Left:0;
                double gapY=wideOpen&&!wideItem.IsEmpty?widePopup.Top-wideItem.Top:0;
                double popupWidth=wideOpen?widePopup.Width:0;
                /* the narrowest width where the item still sits on the bar and its normal dropdown would
                   run past the window edge: that is where the » placement clamp visibly moves a hook */
                int probeWidth=0;bool crossed=false;string scan="";
                for(int width=800;width>=480;width-=10){
                    window.Width=width;window.UpdateLayout();window.ToolbarRefreshOverflow();
                    WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-width)<=5;},120,"i2 scan width "+width,ref all,report);
                    if(bar.Items.IndexOf(item)<0){scan+=" parked@"+width;break;}
                    Rect box=ScreenRect(item),client=WindowScreenRect(window);
                    probeWidth=width;
                    if(popupWidth>0&&!box.IsEmpty&&!client.IsEmpty&&box.Left+gapX+popupWidth>client.Right-6){crossed=true;scan+=" cross@"+width;break;}
                }
                Rect beforeItem=Rect.Empty,beforePopup=Rect.Empty;bool beforeOpen=false;
                if(probeWidth>0){
                    window.Width=probeWidth;window.UpdateLayout();window.ToolbarRefreshOverflow();
                    WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-probeWidth)<=5&&bar.Items.IndexOf(item)>=0;},400,"i2 probeWidth before",ref all,report);
                    beforeItem=ScreenRect(item);
                    beforePopup=OpenSubmenuRect(window,item,2,out beforeOpen);
                }
                bool parked=false;double parkedH=baseH,parkedV=baseV;
                window.Width=parkedWidth;window.UpdateLayout();window.ToolbarRefreshOverflow();
                WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-parkedWidth)<=5&&(bool)Call(window,"ToolbarOverflowShown",false);},500,"i2 parkedWidth overflow",ref all,report);
                if((bool)Call(window,"ToolbarOverflowShown",false)){
                    Call(window,"OpenOverflowMenu",topButton,overflowMenu);
                    WaitUntil(delegate{window.UpdateLayout();return overflowMenu.IsOpen&&overflowMenu.Items.IndexOf(item)>=0;},900,"i2 overflowMenu open with parked item",ref all,report);
                    parked=overflowMenu.IsOpen&&overflowMenu.Items.IndexOf(item)>=0;
                    /* two opens: the popup hook is installed on the first SubmenuOpened, so the second one
                       is where the » clamp really runs */
                    if(parked){
                        bool parkedOpen=false;
                        OpenSubmenuRect(window,item,2,out parkedOpen);
                        Popup parkedPopup=ItemPopup(item);
                        parkedH=parkedPopup==null?baseH:parkedPopup.HorizontalOffset;
                        parkedV=parkedPopup==null?baseV:parkedPopup.VerticalOffset;
                        window.UpdateLayout();
                    }
                    overflowMenu.IsOpen=false;WaitUntil(delegate{return !overflowMenu.IsOpen;},400,"i2 overflowMenu closed",ref all,report);
                }
                bool back=false;Rect afterItem=Rect.Empty,afterPopup=Rect.Empty;bool afterOpen=false;
                if(probeWidth>0){
                    window.Width=probeWidth;window.UpdateLayout();window.ToolbarRefreshOverflow();
                    WaitUntil(delegate{window.UpdateLayout();return Math.Abs(window.ActualWidth-probeWidth)<=5&&bar.Items.IndexOf(item)>=0;},800,"i2 probeWidth after",ref all,report);
                    back=bar.Items.IndexOf(item)>=0;
                    if(back){
                        afterItem=ScreenRect(item);
                        afterPopup=OpenSubmenuRect(window,item,2,out afterOpen);
                    }
                }
                Popup afterTemplate=ItemPopup(item);
                double afterH=afterTemplate==null?baseH:afterTemplate.HorizontalOffset;
                double afterV=afterTemplate==null?baseV:afterTemplate.VerticalOffset;
                bool offsetsOk=Math.Abs(afterH-baseH)<=0.5&&Math.Abs(afterV-baseV)<=0.5;
                bool rectMeasured=beforeOpen&&afterOpen&&!beforePopup.IsEmpty&&!afterPopup.IsEmpty;
                bool rectOk=true;
                if(rectMeasured){
                    rectOk=Math.Abs(afterItem.Left-beforeItem.Left)<=1.5&&Math.Abs(afterItem.Top-beforeItem.Top)<=1.5
                        &&Math.Abs((afterPopup.Left-afterItem.Left)-(beforePopup.Left-beforeItem.Left))<=2
                        &&Math.Abs((afterPopup.Top-afterItem.Top)-(beforePopup.Top-beforeItem.Top))<=2;
                }
                bool clamped=Math.Abs(parkedH-baseH)>2||Math.Abs(parkedV-baseV)>2;
                menuOk=parked&&back&&offsetsOk&&rectOk;
                menuState="parked="+parked+" back="+back+" width="+probeWidth+" parkedAt="+parkedWidth+" crossed="+crossed+" clamped="+clamped
                    +" offsets="+baseH.ToString("0.#")+","+baseV.ToString("0.#")+" -> "+afterH.ToString("0.#")+","+afterV.ToString("0.#")
                    +" rect="+(rectMeasured?rectOk.ToString():"not-measured")
                    +" item="+beforeItem.Left.ToString("0.#")+"/"+afterItem.Left.ToString("0.#")+" scan="+scan;
                if(overflowMenu.IsOpen)overflowMenu.IsOpen=false;
            }
            Check(ref all,report,"i2 a bar menu back from the » list keeps its dropdown position",menuOk,menuState);
        }catch(Exception error){all=false;report.Append("FAIL i overflow stability exception: ").Append(OneLine(error.ToString())).Append((char)10);}
        finally{Discard(window);window.Close();}
    }
    /* UI bug hunt round 4's P2 items (2026-10-31), all offscreen on the product surface:
       P2-1 the heading panel leaves with TXT mode and comes back open;
       P2-3 a transient status answer sits next to the normal line and clears;
       P2-4 an outline rebuild keeps the reader's fold, selection and scroll (small and large trees);
       P2-5 the heading-change test reads headings behind list/quote prefixes and leaves ordinary
            typing, an Enter in a plain paragraph and a bullet line below alone;
       P3-1 the outline grammar matches the line the view draws. */
    static void VerifyCurrentOutline(ref bool all,StringBuilder report){
        MainWindow window=NewWindow();
        try{
            var tree=FieldValue<TreeView>(window,"outline");
            Call(window,"ShowOutlineTab",false);Call(window,"SetOutlinePanel",true);
            foreach(int size in new[]{3,1100}){
                var body=new StringBuilder("intro\n");
                for(int i=0;i<size;i++)body.Append("# Heading ").Append(i).Append("\nbody\n");
                window.SetText(body.ToString());window.SetMode(true);Pump();Call(window,"RefreshOutline");
                var editor=FieldValue<SourceEditor>(window,"source");
                string label="outline-current-"+size;
                WaitUntil(delegate{return tree.Items.Count==size;},3000,label+" items",ref all,report);
                editor.Select(0,0);Pump(150);
                CheckOutlineMarks(window,-1,label+" above first",ref all,report);
                editor.Select(editor.Document.GetLineByNumber(4).Offset,0);Pump(150);
                CheckOutlineMarks(window,1,label+" unique current",ref all,report);
                editor.Document.Insert(0,"another intro line\n");
                editor.Select(editor.Document.GetLineByNumber(5).Offset,0);Pump(250);
                CheckOutlineMarks(window,1,label+" shifted heading",ref all,report);
                if(size>3){
                    VerifyOutlineAfterParagraphEdits(window,editor,label,ref all,report);
                    var scroll=ScrollChild(tree);
                    if(scroll!=null){
                        scroll.ScrollToTop();tree.UpdateLayout();Pump(100);
                        var old=tree.ItemContainerGenerator.ContainerFromIndex(1) as TreeViewItem;
                        editor.Select(editor.Document.GetLineByNumber(2*size+1).Offset,0);Pump(150);
                        scroll.ScrollToBottom();tree.UpdateLayout();Pump(150);
                        var last=tree.ItemContainerGenerator.ContainerFromIndex(size-1) as TreeViewItem;
                        bool tailCurrent=last!=null&&(bool)last.GetValue(OutlineHighlight.IsCurrentProperty);
                        scroll.ScrollToTop();tree.UpdateLayout();Pump(150);
                        var first=tree.ItemContainerGenerator.ContainerFromIndex(1) as TreeViewItem;
                        Check(ref all,report,label+" virtualized rows reflect the current node",old!=null&&tailCurrent&&first!=null&&!(bool)first.GetValue(OutlineHighlight.IsCurrentProperty),"tail current="+tailCurrent+" top realized="+(first!=null));
                    }else Check(ref all,report,label+" virtualized rows",false,"no outline scroll viewer");
                }
                Call(window,"ShowOutlineTab",true);editor.Select(1,0);Pump(150);
                CheckOutlineDormant(window,label+" files tab",ref all,report);
                Call(window,"ShowOutlineTab",false);Call(window,"SetOutlinePanel",false);editor.Select(0,0);Pump(150);
                CheckOutlineDormant(window,label+" closed",ref all,report);
                Call(window,"SetOutlinePanel",true);
            }
            FieldSet(window,"openInTabs",true);
            var tabs=FieldValue<System.Windows.Controls.Primitives.Selector>(window,"documentTabs");
            int original=tabs.SelectedIndex;
            Call(window,"CreateTab");Pump();
            window.SetText("intro\n# Other document\nbody");window.SetMode(true);Pump();
            Call(window,"RefreshOutline");
            var other=FieldValue<SourceEditor>(window,"source");other.Select(other.Document.GetLineByNumber(2).Offset,0);Pump(180);
            CheckOutlineMarks(window,0,"outline-current second document",ref all,report);
            tabs.SelectedIndex=original;Pump();
            WaitUntil(delegate{return tree.Items.Count==1100;},3000,"outline-current restore original document",ref all,report);
            var restored=FieldValue<SourceEditor>(window,"source");restored.Select(restored.Document.GetLineByNumber(5).Offset,0);Pump(180);
            CheckOutlineMarks(window,1,"outline-current original document again",ref all,report);
        }finally{Discard(window);window.Close();}
    }
    static void VerifyOutlineAfterParagraphEdits(MainWindow window,SourceEditor editor,string label,ref bool all,StringBuilder report){
        object publishedRows=FieldOf(window,"outlineHeadingItems");
        var document=editor.Document;
        int oldSecond=document.GetLineByNumber(5).Offset;
        // 512 edits confined to the intro paragraph, with a net shift of 256 characters.
        for(int i=0;i<384;i++){
            document.Insert(1,"x");
            if(i%3==0)document.Remove(1,1);
        }
        int first=document.GetLineByNumber(3).Offset,second=document.GetLineByNumber(5).Offset;
        editor.Select(second-1,0);Pump(150);
        CheckOutlineMarks(window,0,label+" paragraph edits just before shifted second heading",ref all,report);
        editor.Select(second,0);Pump(150);
        CheckOutlineMarks(window,1,label+" paragraph edits at shifted second heading",ref all,report);
        editor.Select(first-1,0);Pump(150);
        CheckOutlineMarks(window,-1,label+" paragraph edits above shifted first heading",ref all,report);
        bool same=publishedRows!=null&&Object.ReferenceEquals(publishedRows,FieldOf(window,"outlineHeadingItems"));
        Check(ref all,report,label+" paragraph edits shifted headings without republishing",same&&second-oldSecond==256,
            "same rows="+same+" shift="+(second-oldSecond));
    }
    static void CheckOutlineMarks(MainWindow window,int expected,string label,ref bool all,StringBuilder report){
        var items=FieldOf(window,"outlineHeadingItems") as object[];
        int count=0,index=-1;
        if(items!=null)for(int i=0;i<items.Length;i++){
            var row=items[i] as TreeViewItem;
            bool marked=row!=null?(bool)row.GetValue(OutlineHighlight.IsCurrentProperty):(bool)items[i].GetType().GetProperty("IsCurrent").GetValue(items[i],null);
            if(marked){count++;index=i;}
        }
        Check(ref all,report,label,items!=null&&count==(expected<0?0:1)&&index==expected,"marked="+count+" index="+index+" expected="+expected);
    }
    static void CheckOutlineDormant(MainWindow window,string label,ref bool all,StringBuilder report){
        var timer=FieldOf(window,"outlineCurrentTimer") as DispatcherTimer;
        bool stopped=FieldOf(window,"outlineCaretSource")==null&&(timer==null||!timer.IsEnabled);
        Check(ref all,report,label,stopped&&(int)FieldOf(window,"outlineCurrentIndex")==-1,"caret detached and timer stopped="+stopped);
    }
    static void VerifyOutlineAndStatusSurfaces(ref bool all,StringBuilder report){
        Progress("p2-start");
        MainWindow window=NewWindow();
        try{
            var source=FieldOf(window,"source") as SourceEditor;
            var outline=FieldValue<TreeView>(window,"outline");
            var outlineButton=FieldOf(window,"outlineButton") as Button;
            var status=FieldValue<TextBlock>(window,"status");
            if(source==null||outline==null||outlineButton==null||status==null){
                Check(ref all,report,"p2-0 outline and status surfaces exist",false,
                    "source="+(source!=null)+" outline="+(outline!=null)+" button="+(outlineButton!=null)+" status="+(status!=null));
                return;
            }
            /* P2-1: the panel belongs to the mode that can fill it. Two H1 roots so the tree's item
               count is the root count. */
            string headingDoc="# 첫 제목\n\n# 둘째 제목\n\n본문 문단입니다.\n";
            window.SetText(headingDoc);window.SetMode(true);
            WaitUntil(delegate{return source.Text==headingDoc&&!source.IsReadOnly;},400,"p2-1 SetText",ref all,report);
            outline.Visibility=Visibility.Visible;Call(window,"RefreshOutline");
            WaitUntil(delegate{return outline.Items.Count==2;},300,"p2-1 initial outline items",ref all,report);
            bool opened=outline.Items.Count==2;
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&(bool)FieldOf(window,"outlineFilesTab")&&outline.Items.Count==0;},700,"p2-1 switch to TXT",ref all,report);
            /* 2.6.0 (Neon K10): in TXT the side panel stays usable on the Files tab; only the 목차 tab
               and its items leave, and the toggle stays enabled. */
            var outlineTab=FieldOf(window,"outlineTabButton") as UIElement;
            bool hiddenInTxt=(bool)FieldOf(window,"outlineFilesTab")&&outlineButton.IsEnabled&&(outlineTab==null||outlineTab.Visibility==Visibility.Collapsed);
            bool emptied=outline.Items.Count==0;
            Call(window,"ToggleTextModeNow");
            WaitUntil(delegate{return !(bool)FieldOf(window,"documentOperationBusy")&&!(bool)FieldOf(window,"outlineFilesTab");},700,"p2-1 switch back to MD",ref all,report);
            bool backInMarkdown=outline.Visibility==Visibility.Visible&&outlineButton.IsEnabled&&!(bool)FieldOf(window,"outlineFilesTab")&&(outlineTab==null||outlineTab.Visibility==Visibility.Visible);
            window.SetText(headingDoc);
            WaitUntil(delegate{return outline.Items.Count==2;},400,"p2-1 outline restored after MD switch",ref all,report);
            bool backItems=outline.Items.Count==2;
            Check(ref all,report,"p2-1 the outline leaves with TXT mode and comes back open",
                opened&&hiddenInTxt&&emptied&&backInMarkdown&&backItems,
                "opened="+opened+" hiddenInTxt="+hiddenInTxt+" emptied="+emptied+" back="+backInMarkdown+" items="+outline.Items.Count);

            /* P2-3: a replace run's count and a shared notice sit next to the normal status and are
               gone on the next caret move; the notice slot also expires on its own timer. */
            window.SetText("alpha beta alpha\n");window.SetMode(true);
            WaitUntil(delegate{return source.Text=="alpha beta alpha\n"&&!source.IsReadOnly;},300,"p2-3 SetText",ref all,report);
            Call(window,"ShowReplace");
            var box=FieldValue<TextBox>(window,"query");
            var field=FieldValue<TextBox>(window,"replacement");
            WaitUntil(delegate{return box!=null&&field!=null&&field.IsVisible;},400,"p2-3 ShowReplace",ref all,report);
            bool statusOk=false;string statusDetail="replacement field missing";
            if(box!=null&&field!=null){
                box.Text="alpha";box.CaretIndex=box.Text.Length;
                WaitUntil(delegate{return Total(CountOf(window))=="2";},500,"p2-3 query alpha 2",ref all,report);
                field.Text="X";
                WaitUntil(delegate{return field.Text=="X";},150,"p2-3 replacement X",ref all,report);
                source.Select(0,0);
                WaitUntil(delegate{return source.CaretIndex==0;},150,"p2-3 select 0",ref all,report);
                Call(window,"ReplaceAll");
                WaitUntil(delegate{return status.Text.IndexOf("개를 바꿨습니다",StringComparison.Ordinal)>=0;},600,"p2-3 replace count status notice",ref all,report);
                string noticed=status.Text;
                bool appended=noticed.IndexOf("개를 바꿨습니다",StringComparison.Ordinal)>=0
                    &&noticed.IndexOf("[",StringComparison.Ordinal)>=0&&noticed.IndexOf("%",StringComparison.Ordinal)>=0;
                source.Select(1,0);
                WaitUntil(delegate{return status.Text.IndexOf("개를 바꿨습니다",StringComparison.Ordinal)<0;},300,"p2-3 notice cleared on caret move",ref all,report);
                bool cleared=status.Text.IndexOf("개를 바꿨습니다",StringComparison.Ordinal)<0
                    &&status.Text.IndexOf("[",StringComparison.Ordinal)>=0;
                Call(window,"ShowStatusNotice","잠깐 알림");
                WaitUntil(delegate{return status.Text.IndexOf("잠깐 알림",StringComparison.Ordinal)>=0;},200,"p2-3 ShowStatusNotice shown",ref all,report);
                bool helperShown=status.Text.IndexOf("잠깐 알림",StringComparison.Ordinal)>=0&&status.Text.IndexOf("[",StringComparison.Ordinal)>=0;
                WaitUntil(delegate{return status.Text.IndexOf("잠깐 알림",StringComparison.Ordinal)<0;},4700,"p2-3 4s status notice timer expired",ref all,report);
                bool expired=status.Text.IndexOf("잠깐 알림",StringComparison.Ordinal)<0&&status.Text.IndexOf("[",StringComparison.Ordinal)>=0;
                statusOk=appended&&cleared&&helperShown&&expired;
                statusDetail="appended="+appended+" clearedOnCaret="+cleared+" helper="+helperShown+" expired="+expired+" line=["+OneLine(status.Text)+"]";
                Call(window,"CloseSearch");
                WaitUntil(delegate{var sh=FieldValue<Border>(window,"searchHost");return sh==null||sh.Visibility!=Visibility.Visible;},200,"p2-3 CloseSearch",ref all,report);
            }
            Check(ref all,report,"p2-3 a transient status answer keeps the normal line",statusOk,statusDetail);

            /* P2-4, small tree: fold the first root, select the second, then type a marker that
               rebuilds the list; both have to come back. The scroll is checked on a plain rebuild
               with nothing selected, so a selection's BringIntoView cannot mask it. */
            var tree=new StringBuilder("# 머리 하나\n## 아래 하나\n## 아래 둘\n# 머리 둘\n");
            for(int i=0;i<40;i++)tree.Append("## 가지 ").Append(i).Append('\n');
            tree.Append("\n중간 본문 줄\n마지막 본문 줄\n");
            window.SetText(tree.ToString());window.SetMode(true);
            WaitUntil(delegate{return source.Document.LineCount>=45&&!source.IsReadOnly;},400,"p2-4 small tree SetText",ref all,report);
            outline.Visibility=Visibility.Visible;Call(window,"RefreshOutline");
            WaitUntil(delegate{return outline.Items.Count==2;},400,"p2-4 small tree RefreshOutline",ref all,report);
            bool smallListed=outline.Items.Count==2;
            var firstRoot=outline.Items.Count>0?outline.Items[0] as TreeViewItem:null;
            var secondRoot=outline.Items.Count>1?outline.Items[1] as TreeViewItem:null;
            if(firstRoot!=null)firstRoot.IsExpanded=false;
            if(secondRoot!=null)secondRoot.IsSelected=true;
            WaitUntil(delegate{return (firstRoot==null||!firstRoot.IsExpanded)&&(secondRoot==null||secondRoot.IsSelected);},300,"p2-4 fold first and select second",ref all,report);
            string selectedBefore=secondRoot==null?"":System.Windows.Automation.AutomationProperties.GetName(secondRoot);
            object itemBefore=outline.Items.Count>0?outline.Items[0]:null;
            int middle=LineNumberWithText(source,"중간 본문 줄");
            if(middle>0){
                source.Select(source.Document.GetLineByNumber(middle).Offset,0);
                source.TextArea.PerformTextInput("#");source.TextArea.PerformTextInput(" ");
                WaitUntil(delegate{var t=FieldOf(window,"sourceOutlineTask") as System.Threading.Tasks.Task;return (t==null||t.IsCompleted)&&outline.Items.Count>0&&!Object.ReferenceEquals(itemBefore,outline.Items[0]);},600,"p2-4 heading insert rebuilt outline",ref all,report);
            }
            var newFirst=outline.Items.Count>0?outline.Items[0] as TreeViewItem:null;
            bool rebuilt=middle>0&&itemBefore!=null&&!Object.ReferenceEquals(itemBefore,outline.Items.Count>0?outline.Items[0]:null);
            bool stillFolded=newFirst!=null&&!newFirst.IsExpanded;
            var selectedAfterItem=outline.SelectedItem as TreeViewItem;
            string selectedAfter=selectedAfterItem==null?"":System.Windows.Automation.AutomationProperties.GetName(selectedAfterItem);
            Check(ref all,report,"p2-4 an outline rebuild keeps the fold and the selection",
                smallListed&&rebuilt&&stillFolded&&selectedBefore.Length>0&&selectedAfter==selectedBefore,
                "listed="+smallListed+" rebuilt="+rebuilt+" folded="+stillFolded+" selection=["+selectedBefore+"]->["+selectedAfter+"]");
            var selectedNow=outline.SelectedItem as TreeViewItem;
            if(selectedNow!=null)selectedNow.IsSelected=false;
            var scrollHost=ScrollChild(outline);
            if(scrollHost!=null)scrollHost.ScrollToVerticalOffset(90);
            WaitUntil(delegate{return scrollHost==null||scrollHost.VerticalOffset>0;},400,"p2-4 outline scroll 90",ref all,report);
            double scrollBefore=scrollHost==null?0:scrollHost.VerticalOffset;
            object beforeScrollRefresh=outline.Items.Count>0?outline.Items[0]:null;
            int expectedScrollCount=outline.Items.Count+1;
            source.Document.Insert(source.Document.TextLength,"\n# 스크롤 확인");
            Call(window,"RefreshOutline");
            WaitUntil(delegate{var t=FieldOf(window,"sourceOutlineTask") as System.Threading.Tasks.Task;return (t==null||t.IsCompleted)&&outline.Items.Count==expectedScrollCount&&outline.Items.Count>=2&&outline.Items[0]!=null&&!Object.ReferenceEquals(outline.Items[0],beforeScrollRefresh);},500,"p2-4 RefreshOutline after scroll",ref all,report);
            double scrollAfter=scrollHost==null?0:scrollHost.VerticalOffset;
            bool scrollKept=scrollBefore>0&&Math.Abs(scrollAfter-scrollBefore)<=2;
            Check(ref all,report,"p2-4 an outline rebuild keeps the scroll",scrollKept,
                "scroll="+scrollBefore.ToString("0.#")+"->"+scrollAfter.ToString("0.#"));

            /* P2-5, Enter in a plain paragraph: no rebuild (the same item object stays in place). */
            object stable=outline.Items.Count>0?outline.Items[0]:null;
            int stableCount=outline.Items.Count;
            int lastLineNumber=LineNumberWithText(source,"마지막 본문 줄");
            if(lastLineNumber>0){
                var line=source.Document.GetLineByNumber(lastLineNumber);
                source.Select(line.EndOffset,0);source.TextArea.PerformTextInput("\n");KeptPump(500);
            }
            bool enterKept=lastLineNumber>0&&stable!=null&&outline.Items.Count==stableCount
                &&Object.ReferenceEquals(stable,outline.Items.Count>0?outline.Items[0]:null);
            Check(ref all,report,"p2-5 an Enter in a plain paragraph does not rebuild the outline",enterKept,
                "items="+stableCount+"->"+outline.Items.Count+" same="+Object.ReferenceEquals(stable,outline.Items.Count>0?outline.Items[0]:null));

            /* P2-4, large tree: the background scan publishes through ItemsSource and binds
               IsExpanded to the node, so a fold made on the container has to reach the rebuilt one. */
            var big=new StringBuilder("# 큰 하나\n## 큰 둘\n");
            for(int i=0;i<2050;i++)big.Append("본문 ").Append(i).Append('\n');
            window.SetText(big.ToString());window.SetMode(true);
            WaitUntil(delegate{return source.Document.LineCount>=2050&&!source.IsReadOnly;},500,"p2-4 large SetText",ref all,report);
            outline.Visibility=Visibility.Visible;Call(window,"RefreshOutline");
            WaitUntil(delegate{var t=FieldOf(window,"sourceOutlineTask") as System.Threading.Tasks.Task;outline.UpdateLayout();return (t==null||t.IsCompleted)&&outline.ItemsSource!=null&&outline.Items.Count==1;},1000,"p2-4 large initial RefreshOutline",ref all,report);
            /* A scroll the previous document left is not this tree's; start at the top so the first
               row's container exists to be folded. */
            var largeScroll=ScrollChild(outline);
            if(largeScroll!=null)largeScroll.ScrollToVerticalOffset(0);
            outline.UpdateLayout();
            WaitUntil(delegate{outline.UpdateLayout();return (largeScroll==null||largeScroll.VerticalOffset<1)&&outline.ItemContainerGenerator.ContainerFromIndex(0)!=null;},200,"p2-4 large scroll top & container",ref all,report);
            bool largeUsed=outline.ItemsSource!=null&&outline.Items.Count==1;
            var largeRoot=outline.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;
            bool largeReady=largeRoot!=null;
            if(largeRoot!=null){largeRoot.IsExpanded=false;largeRoot.IsSelected=true;}
            WaitUntil(delegate{return largeRoot==null||(!largeRoot.IsExpanded&&largeRoot.IsSelected);},300,"p2-4 large root folded and selected",ref all,report);
            var tailLine=source.Document.GetLineByNumber(Math.Max(1,source.Document.LineCount-1));
            source.Select(tailLine.Offset,0);
            source.TextArea.PerformTextInput("#");source.TextArea.PerformTextInput(" ");
            WaitUntil(delegate{return source.Document.GetText(tailLine).StartsWith("# ",StringComparison.Ordinal);},400,"p2-4 large heading typed",ref all,report);
            object oldLargeSource=outline.ItemsSource;
            Call(window,"RefreshOutline");
            WaitUntil(delegate{var t=FieldOf(window,"sourceOutlineTask") as System.Threading.Tasks.Task;outline.UpdateLayout();var r0=outline.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;return (t==null||t.IsCompleted)&&r0!=null&&!Object.ReferenceEquals(outline.ItemsSource,oldLargeSource);},1400,"p2-4 large RefreshOutline rebuild",ref all,report);
            var rebuiltRoot=outline.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;
            bool largeFolded=rebuiltRoot!=null&&!rebuiltRoot.IsExpanded;
            bool largeSelected=rebuiltRoot!=null&&rebuiltRoot.IsSelected;
            Check(ref all,report,"p2-4 the large outline keeps its fold and selection",largeUsed&&largeReady&&largeFolded&&largeSelected,
                "large="+largeUsed+" ready="+largeReady+" folded="+largeFolded+" selected="+largeSelected);

            /* P2-5: the decision itself, on a bare document and the change the editor would raise. */
            bool bodyTyping=!OutlineChangeDecision(window,"alpha beta\n- 항목\n",5,"x");
            bool tagTyping=!OutlineChangeDecision(window,"#태그 줄\n",3,"x");
            bool listHeading=OutlineChangeDecision(window,"- ## 목록 제목\n",6,"x");
            bool quoteHeading=OutlineChangeDecision(window,"> # 인용 제목\n",6,"x");
            bool plainEnter=!OutlineChangeDecision(window,"alpha\nbeta\n",5,"\r\n");
            bool setextEnter=OutlineChangeDecision(window,"제목\n====\n본문\n",2,"\r\n");
            bool setextJoin=OutlineChangeDecision(window,"제목\n====\n본문\n",2,null);
            Check(ref all,report,"p2-5 heading changes are judged by the edited lines",
                bodyTyping&&tagTyping&&listHeading&&quoteHeading&&plainEnter&&setextEnter&&setextJoin,
                "body="+bodyTyping+" tag="+tagTyping+" listHeading="+listHeading+" quoteHeading="+quoteHeading
                    +" plainEnter="+plainEnter+" setextEnter="+setextEnter+" setextJoin="+setextJoin);

            /* P3-1: the outline's grammar against the view's. A quoted heading counts the spaces
               after its marker (four is text, three is a heading) and an indented paragraph line
               over an underline is a heading the view draws. */
            var spacedQuote=OutlineNodes(">     # 글자\n");
            var fourSpaceQuote=OutlineNodes(">    # 글자\n");
            var indentedSetext=OutlineNodes("    들여쓴 줄\n---\n");
            /* A line of hashes only is an empty heading in the view (AtxStart takes the line's
               end), so the "---" under it is a rule: the scan must not promote the pair to a
               setext H2. */
            var emptyAtx=OutlineNodes("###\n---\n");
            bool quoteLimit=spacedQuote.Count==0&&fourSpaceQuote.Count==1&&OutlineNodeLevel(fourSpaceQuote[0])==1;
            bool setextIndent=indentedSetext.Count==1&&OutlineNodeLevel(indentedSetext[0])==2;
            bool hashOnly=emptyAtx.Count==0;
            Check(ref all,report,"p3-1 the outline grammar matches the view",quoteLimit&&setextIndent&&hashOnly,
                "fiveSpaceQuote="+spacedQuote.Count+" fourSpaceQuote="+fourSpaceQuote.Count
                    +" indentedSetext="+indentedSetext.Count+" level="+(indentedSetext.Count==0?"-":OutlineNodeLevel(indentedSetext[0]).ToString(System.Globalization.CultureInfo.InvariantCulture))
                    +" hashOnlyAtx="+emptyAtx.Count);

            /* 11-01 #8 (user video 16:48): a press on a nested outline row jumped to the document's
               first H1. The old press path asked ItemsControl.ContainerFromElement for the row, which
               answers with the top-level heading a nested row hangs under (SourceOutline.cs:254-257);
               the fix walks up from the pressed element instead (OutlineRowUnder, :309) and jumps from
               the row it finds (JumpOutlineItem, :332). This drives the same pair the press handler
               runs (OutlineRowUnder(args.OriginalSource) -> JumpOutlineItem). Depends on: OutlineRowUnder
               returning the pressed nested row (not its root) and JumpOutlineItem carrying that row's
               offset to the caret. Reverting to ContainerFromElement sends the caret to line 1
               ("# 머리 하나") instead of line 2 and this check fails; removing either method fails it
               through the missing member. */
            string outlineJumpDoc="# 머리 하나\n## 아래 제목\n본문 줄\n# 머리 둘\n";
            window.SetText(outlineJumpDoc);window.SetMode(true);
            WaitUntil(delegate{return source.Document.LineCount>=4&&!source.IsReadOnly;},400,"11-01 #8 SetText",ref all,report);
            outline.Visibility=Visibility.Visible;Call(window,"RefreshOutline");
            WaitUntil(delegate{window.UpdateLayout();outline.UpdateLayout();return outline.Items.Count==2;},700,"11-01 #8 RefreshOutline",ref all,report);
            var jumpRoot=outline.Items.Count>0?outline.Items[0] as TreeViewItem:null;
            if(jumpRoot!=null)jumpRoot.IsExpanded=true;
            WaitUntil(delegate{outline.UpdateLayout();return jumpRoot==null||jumpRoot.ItemContainerGenerator.ContainerFromIndex(0)!=null;},600,"11-01 #8 nested row realised",ref all,report);
            TreeViewItem jumpRow=jumpRoot==null?null:jumpRoot.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;
            if(jumpRow==null&&jumpRoot!=null){jumpRoot.UpdateLayout();Pump();oldWaitMs+=150;jumpRow=jumpRoot.ItemContainerGenerator.ContainerFromIndex(0) as TreeViewItem;}else oldWaitMs+=150;
            var pressTarget=jumpRow==null?null:FirstTextBlock(jumpRow);
            var rowUnder=typeof(MainWindow).GetMethod("OutlineRowUnder",BindingFlags.Static|BindingFlags.NonPublic);
            var jumpItem=typeof(MainWindow).GetMethod("JumpOutlineItem",BindingFlags.Instance|BindingFlags.NonPublic);
            bool rowResolved=false,clickMoved=false;
            string jumpState="no nested row realised";
            int headingOffset=source.Document.GetLineByNumber(2).Offset;
            if(pressTarget!=null&&rowUnder!=null&&jumpItem!=null){
                TreeViewItem resolved=null;
                try{resolved=rowUnder.Invoke(null,new object[]{pressTarget}) as TreeViewItem;}catch(TargetInvocationException){}
                rowResolved=jumpRow!=null&&Object.ReferenceEquals(resolved,jumpRow);
                if(resolved!=null){
                    try{jumpItem.Invoke(window,new object[]{resolved});}catch(TargetInvocationException){}
                    WaitUntil(delegate{return source.CaretIndex==headingOffset;},300,"11-01 #8 JumpOutlineItem caret",ref all,report);
                }else oldWaitMs+=300;
                clickMoved=source.CaretIndex==headingOffset&&source.TextArea.Caret.Line==2;
                jumpState="resolved="+(resolved==null?"null":(rowResolved?"row":"other"))+" caret="+source.CaretIndex+"/line"+source.TextArea.Caret.Line+" want="+headingOffset;
            }
            Check(ref all,report,"11-01 #8 a press on a nested outline row jumps to that heading",rowResolved&&clickMoved,jumpState);
        }catch(Exception error){all=false;report.Append("FAIL p2 outline/status exception: ").Append(OneLine(error.ToString())).Append('\n');}
        finally{Discard(window);window.Close();}
    }
    // The first TextBlock inside a realised row, the element a press inside the row names.
    static TextBlock FirstTextBlock(DependencyObject root){
        var text=root as TextBlock;
        if(text!=null)return text;
        int count=root==null?-1:VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++){var found=FirstTextBlock(VisualTreeHelper.GetChild(root,i));if(found!=null)return found;}
        return null;
    }
    // The scroll host of a templated control, found by walking the visual tree (the tree's own
    // ScrollViewer is the first one on the way down).
    static ScrollViewer ScrollChild(DependencyObject root){
        var scroll=root as ScrollViewer;
        if(scroll!=null)return scroll;
        int count=root==null?-1:VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++){var found=ScrollChild(VisualTreeHelper.GetChild(root,i));if(found!=null)return found;}
        return null;
    }
    static int LineNumberWithText(SourceEditor source,string text){
        for(int i=1;i<=source.Document.LineCount;i++)if(String.Equals(source.Document.GetText(source.Document.GetLineByNumber(i)),text,StringComparison.Ordinal))return i;
        return -1;
    }
    // One edit on a bare document, answered by the window's own OutlineMayChange (the same call the
    // document-change handler makes). inserted==null removes one character at the offset.
    static bool OutlineChangeDecision(MainWindow window,string seed,int offset,string inserted){
        var document=new ICSharpCode.AvalonEdit.Document.TextDocument(seed);
        ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs captured=null;
        EventHandler<ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs> handler=delegate(object sender,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){if(captured==null)captured=change;};
        document.Changed+=handler;
        try{if(inserted==null)document.Remove(offset,1);else document.Insert(offset,inserted);}
        finally{document.Changed-=handler;}
        return captured!=null&&(bool)Call(window,"OutlineMayChange",document,captured);
    }
    static IList OutlineNodes(string markdown){
        var scan=typeof(MainWindow).GetMethod("ScanSourceOutline",BindingFlags.Static|BindingFlags.NonPublic);
        if(scan==null)return new ArrayList();
        var nodes=scan.Invoke(null,new object[]{new ICSharpCode.AvalonEdit.Document.StringTextSource(markdown),System.Threading.CancellationToken.None});
        return nodes as IList??new ArrayList();
    }
    static int OutlineNodeLevel(object node){
        var property=node==null?null:node.GetType().GetProperty("Level",Members);
        return property==null?0:(int)property.GetValue(node,null);
    }
    static void SendEscape(IntPtr hwnd){
        if(hwnd==IntPtr.Zero)return;
        Win32.SendMessage(hwnd,0x0100,(IntPtr)0x1B,(IntPtr)0x00010001);
        Win32.SendMessage(hwnd,0x0101,(IntPtr)0x1B,unchecked((IntPtr)(int)0xC0010001u));
    }
    /* The popup surface a ContextMenu actually paints: its template root Border (absent on the system
       template when no brush is set), so a theme pass is read from the pixels' brush, not a screenshot. */
    static Brush MenuSurfaceBrush(ContextMenu menu){
        try{
            if(menu==null||VisualTreeHelper.GetChildrenCount(menu)==0)return null;
            var border=VisualTreeHelper.GetChild(menu,0) as Border;
            return border==null?null:border.Background;
        }catch(Exception){return null;}
    }
    static bool SameBrush(Brush first,Brush second){
        var a=first as SolidColorBrush;var b=second as SolidColorBrush;
        if(a==null||b==null)return false;
        return a.Color==b.Color;
    }
    static IntPtr LParam(Point point){return (IntPtr)(((int)Math.Round(point.Y)&0xFFFF)<<16|((int)Math.Round(point.X)&0xFFFF));}
    static Point ToClient(IntPtr hwnd,Point screen){
        if(hwnd==IntPtr.Zero)return screen;
        var point=new Win32.POINT{X=(int)Math.Round(screen.X),Y=(int)Math.Round(screen.Y)};
        Win32.ScreenToClient(hwnd,ref point);
        return new Point(point.X,point.Y);
    }
    static class Win32{
        [StructLayout(LayoutKind.Sequential)] internal struct POINT{internal int X;internal int Y;}
        [DllImport("user32.dll")] internal static extern IntPtr SendMessage(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] internal static extern IntPtr GetCapture();
        [DllImport("user32.dll")] internal static extern bool ScreenToClient(IntPtr hwnd,ref POINT point);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr hwnd,ref POINT point);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
    }
    static string SubmenuBounds(MainWindow window,MenuItem item){
        Popup popup=null;
        try{popup=item.Template==null?null:item.Template.FindName("PART_Popup",item) as Popup;}catch(Exception){}
        if(popup==null||!popup.IsOpen)return "submenu popup is not open";
        var child=popup.Child as FrameworkElement;
        if(child==null)return "submenu has no child";
        try{
            Point left=child.PointToScreen(new Point(0,0)),right=child.PointToScreen(new Point(child.ActualWidth,0));
            Point windowLeft=window.PointToScreen(new Point(0,0)),windowRight=window.PointToScreen(new Point(window.ActualWidth,0));
            /* User rule (HANDOFF, 11-01): a submenu of the » list unfolds to the right of its entry, even past the
               window's edge; only the screen edge sends it to the other side. So the check is against the entry
               and the screen, not the window. The template overlaps the entry by 4 px, 8 px of slack covers it. */
            Rect entry=ScreenRect(item);
            if(entry.IsEmpty)return "submenu entry is not realised";
            Rect screen=new Rect(SystemParameters.VirtualScreenLeft,SystemParameters.VirtualScreenTop,SystemParameters.VirtualScreenWidth,SystemParameters.VirtualScreenHeight);
            bool onRightSide=left.X>=entry.Right-8;
            bool flippedLeft=right.X<=entry.Left+8;
            bool onScreen=left.X>=screen.Left-1&&right.X<=screen.Right+1;
            bool roomOnRight=entry.Right-8+(right.X-left.X)<=screen.Right+1;
            bool ok=onScreen&&(onRightSide||(flippedLeft&&!roomOnRight));
            return "submenu="+left.X.ToString("0")+".."+right.X.ToString("0")+" entry="+entry.Left.ToString("0")+".."+entry.Right.ToString("0")+" screen="+screen.Left.ToString("0")+".."+screen.Right.ToString("0")+" window="+windowLeft.X.ToString("0")+".."+windowRight.X.ToString("0")+" right="+onRightSide+" flipped="+flippedLeft+" room="+roomOnRight+" ok="+ok;
        }catch(Exception failure){return "submenu measure error "+failure.GetType().Name;}
    }
    /* Screen rectangles for the overflow placement checks: the window, an element on it, and the popup a
       MenuItem's template opens. Empty means the visual is not realised, so a caller can report it. */
    static Rect ScreenRect(FrameworkElement element){
        if(element==null||!element.IsVisible||element.ActualWidth<=0||element.ActualHeight<=0)return Rect.Empty;
        try{return new Rect(element.PointToScreen(new Point(0,0)),element.PointToScreen(new Point(element.ActualWidth,element.ActualHeight)));}
        catch(Exception){return Rect.Empty;}
    }
    static Rect WindowScreenRect(MainWindow window){
        if(window==null)return Rect.Empty;
        try{return new Rect(window.PointToScreen(new Point(0,0)),window.PointToScreen(new Point(window.ActualWidth,window.ActualHeight)));}
        catch(Exception){return Rect.Empty;}
    }
    static Rect PopupScreenRect(MenuItem item){
        Popup popup=null;
        try{popup=item==null||item.Template==null?null:item.Template.FindName("PART_Popup",item) as Popup;}catch(Exception){}
        var child=popup==null?null:popup.Child as FrameworkElement;
        if(popup==null||!popup.IsOpen||child==null||child.ActualWidth<=0||child.ActualHeight<=0)return Rect.Empty;
        return ScreenRect(child);
    }
    /* Opens a MenuItem submenu the given number of times and returns the last open popup's screen rect
       (Empty when the popup did not stay open). Two opens let the popup's Opened hook, installed on the
       first SubmenuOpened, run on a later open. */
    static Rect OpenSubmenuRect(MainWindow window,MenuItem item,int opens,out bool stayedOpen){
        Rect rect=Rect.Empty;stayedOpen=false;
        for(int i=0;i<opens;i++){
            try{item.IsSubmenuOpen=true;}catch(Exception){return rect;}
            PollUntil(delegate{window.UpdateLayout();return !PopupScreenRect(item).IsEmpty;},500,500);
            if(i==opens-1){rect=PopupScreenRect(item);stayedOpen=!rect.IsEmpty;}
            try{item.IsSubmenuOpen=false;}catch(Exception){}
            PollUntil(delegate{return !item.IsSubmenuOpen;},150,450);
        }
        return rect;
    }
    /* The popup part of a MenuItem's template; the overflow hook writes its placement offsets here. */
    static Popup ItemPopup(MenuItem item){
        if(item==null)return null;
        try{item.ApplyTemplate();}catch(Exception){}
        try{return item.Template==null?null:item.Template.FindName("PART_Popup",item) as Popup;}catch(Exception){return null;}
    }
    static string PickerSurface(ContextMenu picker){
        if(picker==null)return "picker missing";
        string root="";
        if(VisualTreeHelper.GetChildrenCount(picker)>0){var border=VisualTreeHelper.GetChild(picker,0) as Border;if(border!=null)root=BrushText(border.Background);}
        return "bg="+BrushText(picker.Background)+" border="+BrushText(picker.BorderBrush)+" ink="+BrushText(picker.Foreground)+" root="+root;
    }
    static string BrushText(Brush brush){var solid=brush as SolidColorBrush;return solid==null?(brush==null?"null":brush.ToString()):ColorText(solid.Color);}
    static string ColorText(Color color){return "#"+color.R.ToString("X2")+color.G.ToString("X2")+color.B.ToString("X2");}
    static Window OwnedDialog(MainWindow window){
        if(Application.Current==null)return null;
        foreach(Window candidate in Application.Current.Windows){
            if(Object.ReferenceEquals(candidate,window))continue;
            if(Object.ReferenceEquals(candidate.Owner,window)&&candidate.IsVisible)return candidate;
        }
        return null;
    }
    // Runs one modal prompt, sends Escape once the dialog is up, and force-closes it if it ignored the key.
    static bool RunModalWithEscape(MainWindow window,Action action,out bool saw,out bool raised,out bool forced){
        bool found=false,keyed=false,closed=false,stop=false;
        var guard=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(4000)};
        Action attempt=null;
        attempt=delegate{
            if(stop)return;
            Window dialog=OwnedDialog(window);
            var presentation=dialog==null?null:PresentationSource.FromVisual(dialog);
            if(dialog==null||presentation==null){Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);return;}
            found=true;
            try{dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});keyed=true;}catch(Exception){}
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);
        };
        guard.Tick+=delegate{guard.Stop();if(stop)return;var dialog=OwnedDialog(window);if(dialog!=null){try{dialog.Close();}catch(Exception){}}closed=true;};
        guard.Start();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);
        try{action();}finally{stop=true;guard.Stop();}
        saw=found;raised=keyed;forced=closed;
        return found&&keyed&&!closed;
    }

    // Same shape for the visible cancel button (the custom table prompt): the button must exist and close it.
    static bool RunModalWithCancel(MainWindow window,Action action,out bool saw,out bool clicked,out bool forced){
        bool found=false,hit=false,closed=false,stop=false;
        var guard=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(4000)};
        Action attempt=null;
        attempt=delegate{
            if(stop)return;
            Window dialog=OwnedDialog(window);
            if(dialog==null||PresentationSource.FromVisual(dialog)==null){Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);return;}
            var button=FindCancelButton(dialog);
            if(button==null){Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);return;}
            found=true;
            try{button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));hit=true;}catch(Exception){}
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);
        };
        guard.Tick+=delegate{guard.Stop();if(stop)return;var dialog=OwnedDialog(window);if(dialog!=null){try{dialog.Close();}catch(Exception){}}closed=true;};
        guard.Start();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,attempt);
        try{action();}finally{stop=true;guard.Stop();}
        saw=found;clicked=hit;forced=closed;
        return found&&hit&&!closed;
    }
    static Button FindCancelButton(DependencyObject node){
        int count=VisualTreeHelper.GetChildrenCount(node);
        for(int i=0;i<count;i++){
            var child=VisualTreeHelper.GetChild(node,i);
            var button=child as Button;
            if(button!=null&&button.IsCancel)return button;
            var nested=FindCancelButton(child);
            if(nested!=null)return nested;
        }
        return null;
    }
    /* Bar item widths/heights plus the first submenu's row heights and widths (opened once, then closed). */
    static string BarMetrics(MainWindow window,Menu bar,List<double> widths,List<double> sub){
        var text=new StringBuilder();text.Append("bar[");
        MenuItem opener=null;
        foreach(object entry in bar.Items){
            var item=entry as MenuItem;if(item==null)continue;
            widths.Add(item.ActualWidth);widths.Add(item.ActualHeight);
            text.Append(item.ActualWidth.ToString("0.#")).Append('x').Append(item.ActualHeight.ToString("0.#")).Append(' ');
            if(opener==null&&item.Items.Count>0&&item.IsVisible)opener=item;
        }
        text.Append("] fs=").Append(bar.FontSize.ToString("0.#"));
        if(opener!=null){
            /* Rows are measured on their own (natural size, no popup needed): the template is applied and the row arranged at its desired size. */
            text.Append(" sub[");
            int taken=0;
            foreach(object entry in opener.Items){
                var row=entry as MenuItem;if(row==null)continue;
                row.ApplyTemplate();row.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));row.Arrange(new Rect(new Point(0,0),row.DesiredSize));row.UpdateLayout();
                sub.Add(row.DesiredSize.Width);sub.Add(row.DesiredSize.Height);
                text.Append(row.DesiredSize.Width.ToString("0.#")).Append('x').Append(row.DesiredSize.Height.ToString("0.#")).Append(' ');
                if(++taken>=6)break;
            }
            text.Append(']');
        }
        return text.ToString();
    }
    static bool FolderRowsLoaded(TreeView tree,int count){
        var first=tree.Items.Count==0?null:tree.Items[0] as TreeViewItem;
        return tree.Items.Count>=count&&first!=null&&first.Tag is FolderTreeEntry;
    }
    static TreeViewItem FolderRow(TreeView tree,string name){
        foreach(object item in tree.Items){
            var row=item as TreeViewItem;var entry=row==null?null:row.Tag as FolderTreeEntry;
            if(entry!=null&&entry.Name==name)return row;
        }
        return null;
    }
    static bool FolderDocumentIs(MainWindow window,string file){return String.Equals(FieldOf(window,"path") as string,file,StringComparison.OrdinalIgnoreCase);}
    static bool SaveFolderDocument(MainWindow window){
        window.SetMode(true);Pump();
        var source=(SourceEditor)FieldOf(window,"source");
        source.Document.Insert(source.Document.TextLength,"x");Call(window,"FlushDocumentChanges");
        return (bool)Call(window,"Save",false);
    }
    static void VerifyFolderPanelAfterSave(string dir,ref bool all,StringBuilder report){
        string folder=Path.Combine(dir,"folder-panel"),cut=Path.Combine(dir,"folder-panel-cut");
        MainWindow window=null;
        try{
            Directory.CreateDirectory(folder);Directory.CreateDirectory(cut);
            var utf8=new UTF8Encoding(false);
            for(int i=0;i<80;i++)File.WriteAllText(Path.Combine(folder,"a"+i.ToString("00")+".md"),"note\n",utf8);
            string log=Path.Combine(folder,"x.log"),note=Path.Combine(folder,"a00.md");File.WriteAllText(log,"log\n",utf8);
            window=NewWindow();
            /* The field, not SetOpenInTabs: the check needs two tabs, not the user's saved option. */
            FieldSet(window,"openInTabs",true);FieldSet(window,"folderManual",true);
            Call(window,"SetOutlinePanel",true);Call(window,"ShowOutlineTab",true);Call(window,"SetFolderRoot",folder,false);
            var tree=(TreeView)FieldOf(window,"folderTree");
            WaitUntil(delegate{return FolderRowsLoaded(tree,80);},1500,"folder panel rows",ref all,report);
            window.LoadFile(note);WaitUntil(delegate{return FolderDocumentIs(window,note);},500,"folder panel note",ref all,report);
            window.LoadFile(log);WaitUntil(delegate{return FolderDocumentIs(window,log);},500,"folder panel log",ref all,report);
            KeptPump(300);
            WaitUntil(delegate{return FolderRowsLoaded(tree,80);},1500,"folder panel rows after open",ref all,report);
            var scroll=ScrollChild(tree);scroll.ScrollToVerticalOffset(200);window.UpdateLayout();Pump();
            int generation=(int)FieldOf(window,"folderGeneration");object first=tree.Items[0];double offset=scroll.VerticalOffset;
            bool saved=SaveFolderDocument(window);KeptPump(300);
            Check(ref all,report,"folder.unlisted-save-keeps-panel",
                saved&&offset>0&&(int)FieldOf(window,"folderGeneration")==generation&&tree.Items.Count>0&&Object.ReferenceEquals(tree.Items[0],first)&&Math.Abs(scroll.VerticalOffset-offset)<1,
                "saved="+saved+" reloads="+((int)FieldOf(window,"folderGeneration")-generation)+" scroll="+offset.ToString("0.0")+"->"+scroll.VerticalOffset.ToString("0.0"));

            generation=(int)FieldOf(window,"folderGeneration");
            Call(window,"CycleTab",1);bool toNote=WaitUntil(delegate{return FolderDocumentIs(window,note);},500,"folder panel switch to note",ref all,report);KeptPump(100);
            Call(window,"CycleTab",1);bool toLog=WaitUntil(delegate{return FolderDocumentIs(window,log);},500,"folder panel switch to log",ref all,report);KeptPump(300);
            Check(ref all,report,"folder.unlisted-tab-switch-keeps-panel",toNote&&toLog&&(int)FieldOf(window,"folderGeneration")==generation,
                "reloads="+((int)FieldOf(window,"folderGeneration")-generation));

            Call(window,"CycleTab",1);WaitUntil(delegate{return FolderDocumentIs(window,note);},500,"folder panel back to note",ref all,report);KeptPump(100);
            generation=(int)FieldOf(window,"folderGeneration");
            /* Removing the row stands for a list read before the file existed. */
            var row=FolderRow(tree,"a00.md");if(row!=null)tree.Items.Remove(row);
            Call(window,"FolderDocumentSaved");
            bool listed=PollUntil(delegate{return FolderRow(tree,"a00.md")!=null;},500,3000);
            Check(ref all,report,"folder.missing-listed-type-still-reloads",row!=null&&listed&&(int)FieldOf(window,"folderGeneration")>generation,
                "row found="+(row!=null)+" listed again="+listed);

            int most=FolderTree.MaxEntries;
            for(int i=0;i<most;i++)File.WriteAllText(Path.Combine(cut,"a"+i.ToString("0000")+".md"),"",utf8);
            string beyond=Path.Combine(cut,"zz.md");File.WriteAllText(beyond,"beyond\n",utf8);
            Call(window,"SetFolderRoot",cut,false);
            WaitUntil(delegate{return FolderRowsLoaded(tree,most+1);},3000,"folder panel cut list",ref all,report);
            window.LoadFile(beyond);WaitUntil(delegate{return FolderDocumentIs(window,beyond);},500,"folder panel beyond",ref all,report);
            KeptPump(500);
            WaitUntil(delegate{return FolderRowsLoaded(tree,most+1);},3000,"folder panel cut list after open",ref all,report);
            bool hidden=FolderRow(tree,"zz.md")==null;
            generation=(int)FieldOf(window,"folderGeneration");
            saved=SaveFolderDocument(window);KeptPump(300);
            Check(ref all,report,"folder.cut-list-save-keeps-panel",hidden&&saved&&(int)FieldOf(window,"folderGeneration")==generation,
                "file beyond the list="+hidden+" saved="+saved+" reloads="+((int)FieldOf(window,"folderGeneration")-generation));
        }catch(Exception error){
            all=false;report.Append("FAIL folder panel exception: ").Append(OneLine(error.ToString())).Append('\n');
        }finally{
            if(window!=null){Discard(window);window.Close();}
            foreach(string made in new[]{folder,cut})try{if(Directory.Exists(made))Directory.Delete(made,true);}catch(Exception){}
        }
    }
    static void Check(ref bool all,StringBuilder report,string name,bool ok,string detail){
        all&=ok;
        report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail==null?"":detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');
    }
    static string progressPath;
    static void Progress(string step){try{if(!String.IsNullOrEmpty(progressPath))File.AppendAllText(progressPath,step+" "+DateTime.Now.ToString("HH:mm:ss.fff")+"\r\n");}catch(Exception){}}
    static void RemoveFile(string path){try{if(File.Exists(path))File.Delete(path);}catch(Exception){}}
    static MainWindow NewWindow(){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=1000,Height=720};
        window.Show();
        window.Left=-20000;window.Top=-20000;
        window.UpdateLayout();
        Pump();
        return window;
    }
    // Every window this probe creates is thrown away: the tabs are marked saved first so Close cannot prompt.
    static void Discard(MainWindow window){
        object documents=typeof(MainWindow).GetField("documents",Members).GetValue(window);
        if(documents!=null)foreach(object tab in (IEnumerable)documents){
            var type=tab.GetType();
            var textField=type.GetField("Text",Members);
            var savedField=type.GetField("Saved",Members);
            var recoveredField=type.GetField("Recovered",Members);
            if(textField!=null&&savedField!=null)savedField.SetValue(tab,textField.GetValue(tab));
            if(recoveredField!=null)recoveredField.SetValue(tab,false);
        }
        /* text is a property (EditPipeline.cs), not a field: reading it as a field gave null, so the
           window stayed dirty once the replace checks had edited the body, and Close raised the save
           prompt and waited on a hidden desktop forever (the run that stopped after uifix-find.txt).
           The property getter is also what clears sourceSnapshotDirty, so it must be the one read. */
        var text=typeof(MainWindow).GetProperty("text",Members);
        var saved=typeof(MainWindow).GetField("saved",Members);
        if(text!=null&&saved!=null)saved.SetValue(window,text.GetValue(window,null));
        var savedMode=typeof(MainWindow).GetField("savedTextMode",Members);var plainMode=typeof(MainWindow).GetProperty("PlainText",Members);
        if(savedMode!=null&&plainMode!=null)savedMode.SetValue(window,plainMode.GetValue(window,null));
        var recovered=typeof(MainWindow).GetField("recoveredDocument",Members);
        if(recovered!=null)recovered.SetValue(window,false);
    }
    static TabControl TabControlOf(MainWindow window){return (TabControl)typeof(MainWindow).GetField("documentTabs",Members).GetValue(window);}
    static object FieldOf(MainWindow window,string name){
        var field=typeof(MainWindow).GetField(name,Members);
        return field==null?null:field.GetValue(window);
    }
    static T FieldValue<T>(MainWindow window,string name) where T:class{return FieldOf(window,name) as T;}
    static void FieldSet(MainWindow window,string name,object value){
        var field=typeof(MainWindow).GetField(name,Members);
        if(field!=null)field.SetValue(window,value);
    }
    static object Call(MainWindow window,string name,params object[] args){
        var method=typeof(MainWindow).GetMethod(name,Members);
        return method==null?null:method.Invoke(window,args);
    }
    /* The path a help document really opens from: MainWindow.HelpFile itself, so the probe cannot
       drift from the menu again. The mirror below only runs if that method is ever renamed. */
    static string HelpDocument(string name){
        var method=typeof(MainWindow).GetMethod("HelpFile",Members);
        if(method!=null){
            try{
                string found=method.Invoke(null,new object[]{name}) as string;
                if(!String.IsNullOrEmpty(found))return found;
            }catch(TargetInvocationException){}
        }
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        string inHelp=Path.Combine(Path.Combine(folder,"help"),name);
        return File.Exists(inHelp)?inHelp:Path.Combine(folder,name);
    }
    static string CountOf(MainWindow window){
        var label=FieldOf(window,"matchCount") as TextBlock;
        return label==null?"":label.Text;
    }
    static string Total(string count){
        if(count==null)return "";
        int slash=count.LastIndexOf('/');
        return slash<0?"":count.Substring(slash+1).Trim();
    }
    // A composition update as WPF raises it for a TextBox: the text is in the event, not in Text.
    static void Raise(TextBox box,RoutedEvent routedEvent,string text){
        var composition=new TextComposition(InputManager.Current,box,text);
        box.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice,composition) {RoutedEvent=routedEvent});
    }
    static long oldWaitMs,actualWaitMs,keptWaitMs;
    static bool WaitUntil(Func<bool> condition,int oldSleepMs,string what,ref bool all,StringBuilder report){
        oldWaitMs+=oldSleepMs;
        int timeoutMs=Math.Max(oldSleepMs*3,1500);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(true){
            Pump();
            if(condition()){watch.Stop();actualWaitMs+=watch.ElapsedMilliseconds;return true;}
            if(watch.ElapsedMilliseconds>=timeoutMs){
                watch.Stop();actualWaitMs+=watch.ElapsedMilliseconds;
                all=false;
                report.Append("FAIL timeout (").Append(timeoutMs).Append(" ms, was ").Append(oldSleepMs).Append(" ms): ").Append(what).Append('\n');
                return false;
            }
            System.Threading.Thread.Sleep(5);
        }
    }
    static bool PollUntil(Func<bool> condition,int oldSleepMs,int maxWaitMs){
        oldWaitMs+=oldSleepMs;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(true){
            Pump();
            if(condition()){watch.Stop();actualWaitMs+=watch.ElapsedMilliseconds;return true;}
            if(watch.ElapsedMilliseconds>=maxWaitMs){watch.Stop();actualWaitMs+=watch.ElapsedMilliseconds;return false;}
            System.Threading.Thread.Sleep(5);
        }
    }
    static void KeptPump(int milliseconds){
        oldWaitMs+=milliseconds;keptWaitMs+=milliseconds;actualWaitMs+=milliseconds;
        Pump(milliseconds);
    }
    static MainWindow FindHelpWindow(MainWindow exclude,string help){
        foreach(Window candidate in Application.Current.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null&&!Object.ReferenceEquals(editor,exclude)&&editor.ContainsFile(help))return editor;
        }
        return null;
    }
    static void Pump(){
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
    }
    // Waits real time at idle priority: Background-priority work (the search debounce) runs first.
    static void Pump(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
        Pump();
    }
}
