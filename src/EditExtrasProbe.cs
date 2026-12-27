// Edit extras probe: Ctrl+G go to line, the status line's selected-character count and 날짜·시간 넣기
// (offscreen, no SendInput, no clipboard).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MDNote;

// --edit-extras-probe <outDir>
// a) Shortcut id "dateTime": valid, labelled, parallel to the labels, not a default key, survives the
//    settings file, and prints as its F-key when assigned.
// b) Go to line: the prompt's parser (valid, first, last, out of range, empty, overflow), the caret move
//    itself in Markdown edit, raw (원문), reading mode and TXT, the status line's own 줄 value, a wrapped
//    line (rows are not lines) and a >16K line.
// c) Selection status: nothing for an empty selection, "선택 N자" for a normal one, the document count for
//    Ctrl+A (front matter left out, the same number the status line prints for the document), the sum of the
//    row segments for a rectangle selection (front matter left out there too), the "N0" thousands separator,
//    and the patched status text.
// d) 날짜·시간 넣기: one undo step, replaces the selection, caret after the text, Markdown and TXT, through
//    the F-key function and the command (there is no Edit menu item, only the F1-F12 list); nothing happens
//    in reading mode. In Markdown it goes through the paste guards: a table delimiter row, a selection that
//    breaks a hidden fence or touches the delimiter and a cut hidden inline marker never corrupt the document.
// e) Go to line's paste (PasteGoToDigits, no clipboard) and the busy guard of the prompt.
internal static class EditExtrasProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    const string MarkdownText="line one\nline two\nline three\nline four\nline five";
    internal static int Run(string outputPath){
        string dir;
        try{dir=Path.GetFullPath(outputPath);}catch(Exception){dir=outputPath;}
        Directory.CreateDirectory(dir);
        string passPath=Path.Combine(dir,"editextras-PASS.txt"),failPath=Path.Combine(dir,"editextras-FAIL.txt");
        RemoveFile(passPath);RemoveFile(failPath);
        var report=new StringBuilder();
        report.Append("# EditExtrasProbe\n\n- Timestamp: ").Append(DateTime.Now.ToString("o",CultureInfo.InvariantCulture)).Append('\n');
        bool all=true;
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var previousContext=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try{
            string markdown=Path.Combine(dir,"editextras-document.md");
            File.WriteAllText(markdown,MarkdownText,new UTF8Encoding(false));
            string plain=Path.Combine(dir,"editextras-document.txt");
            File.WriteAllText(plain,MarkdownText,new UTF8Encoding(false));
            string wrapped=Path.Combine(dir,"editextras-wrapped.md");
            File.WriteAllText(wrapped,"short\n"+Repeat("wrapped words go on and on ",24)+"\nthree\nfour\nfive",new UTF8Encoding(false));
            string longLine=Path.Combine(dir,"editextras-long.md");
            File.WriteAllText(longLine,"short\n"+Repeat("abc def ghi ",2000)+"\nthree\nfour",new UTF8Encoding(false));
            VerifyIds(ref all,report,dir);
            VerifyAltGrCapture(ref all,report);
            FieldInfo hideMarkersField=typeof(MainWindow).GetField("hideMarkers",Members);
            bool savedHideMarkers=(bool)hideMarkersField.GetValue(null);
            MainWindow mdWindow=OpenDoc(markdown,true);
            bool defaultLive=!(bool)FieldOf(mdWindow,"hideMarkers");
            MainWindow txtWindow=OpenDoc(plain,true);
            try{
                Check(ref all,report,"R4-18 OK retains the invalid shortcut banner",ShortcutDialog.ProbeInvalidOk(mdWindow),"");
                VerifyToolbarOverflowTarget(ref all,report,mdWindow);
                VerifyFontSizeEdit(ref all,report,mdWindow,defaultLive);
                VerifyNewlineReading(ref all,report,mdWindow,defaultLive);
                VerifyGoToLine(ref all,report,mdWindow,txtWindow,wrapped,longLine,defaultLive);
                VerifySelectionStatus(ref all,report,mdWindow,txtWindow,defaultLive);
                VerifyFrontMatterStatus(ref all,report,mdWindow,defaultLive);
                VerifyDateTime(ref all,report,mdWindow,txtWindow,defaultLive);
                VerifyDateTimeGuards(ref all,report,mdWindow,defaultLive);
                VerifyDateTimeGuards2(ref all,report,mdWindow,defaultLive);
                VerifyGoToLinePrompt(ref all,report,mdWindow,defaultLive);
                VerifyR6H2Cases(ref all,report,mdWindow);
                VerifyR11CCases(ref all,report,mdWindow,defaultLive);
                VerifyGuardedEditOwner(ref all,report,mdWindow);
                VerifyStructuralRows(ref all,report,mdWindow);
                VerifyRectangleBackspace(ref all,report,mdWindow);
                VerifyWave7bLiveRectangleFlow(ref all,report,mdWindow);
                VerifyWave8RectangleAnchors(ref all,report,mdWindow);
                VerifyRectangleExactRows(ref all,report,mdWindow);
                VerifyR3Rectangle(ref all,report,mdWindow,txtWindow);
                VerifyW4RectangleSlices(ref all,report,mdWindow,txtWindow);
                VerifyFoldedRectangle(ref all,report,mdWindow);
                VerifyBoxEveryCharacter(ref all,report,mdWindow,txtWindow);
                VerifyBoxState(ref all,report,mdWindow,txtWindow);
                VerifyR12CCases(ref all,report,mdWindow);
                VerifyOpusR6Cases(ref all,report,mdWindow);
                VerifyFix292InlineCases(ref all,report,mdWindow);
                VerifyLiveSelectionDelete(ref all,report,mdWindow);
                VerifyShrunkHtmlTable(ref all,report,mdWindow);
                VerifyWave293TableAndEditCases(ref all,report,mdWindow);
                VerifyBasicInlineEditSeams(ref all,report,mdWindow);
            }finally{
                Discard(mdWindow);mdWindow.Close();
                Discard(txtWindow);txtWindow.Close();
                hideMarkersField.SetValue(null,savedHideMarkers);
            }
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
        File.WriteAllText(Path.Combine(dir,"editextras-report.txt"),report.ToString(),new UTF8Encoding(false));
        if(all){
            File.WriteAllText(passPath,"edit-extras-probe PASS\n"+DateTime.Now.ToString("o",CultureInfo.InvariantCulture)+"\n",new UTF8Encoding(false));
            return 0;
        }
        File.WriteAllText(failPath,"edit-extras-probe FAIL\n",new UTF8Encoding(false));
        return 1;
    }
    static void VerifyToolbarOverflowTarget(ref bool all,StringBuilder report,MainWindow window){
        double width=window.Width;
        try{
            window.Width=400;window.UpdateLayout();
            var frame=new DispatcherFrame();window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));Dispatcher.PushFrame(frame);
            var target=(Button)typeof(MainWindow).GetMethod("ToolbarOverflowFocusTarget",Members).Invoke(window,null);
            Check(ref all,report,"R4-06 narrow window exposes a keyboard overflow target",target!=null&&target.IsVisible&&target.Focusable&&target.IsTabStop,"");
        }finally{window.Width=width;window.UpdateLayout();}
    }
    static void VerifyFontSizeEdit(ref bool all,StringBuilder report,MainWindow window,bool live){
        ResetWindow(window,MarkdownText,true,live,false);
        var editor=SourceOf(window);
        editor.Select(0,4);
        Call(window,"RefreshSizeBox");
        var sizes=(ComboBox)FieldOf(window,"sizes");
        string before=(string)FieldOf(window,"sizeText");
        var version=editor.Document.Version;
        sizes.Text="999";
        Call(window,"CommitFontSize",false);
        Check(ref all,report,"R6-08 invalid size restores the committed caption without editing the document",
            sizes.Text==before&&(string)FieldOf(window,"sizeText")==before&&Object.ReferenceEquals(version,editor.Document.Version),"caption="+sizes.Text);
        sizes.Text="28";
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent};
        Call(window,"FontSizeKeyDown",sizes,escape);
        Check(ref all,report,"R6-08 Escape still restores the original caption after invalid input",
            escape.Handled&&sizes.Text==before&&Object.ReferenceEquals(version,editor.Document.Version),"caption="+sizes.Text);
        sizes.IsDropDownOpen=true;
        sizes.SelectedItem=before=="48 px"?"40 px":"48 px";
        bool browsed=sizes.IsDropDownOpen&&!Object.Equals(sizes.SelectedItem,before);
        sizes.IsDropDownOpen=false;
        Pump();
        Check(ref all,report,"R6-08 dismissing the dropdown does not commit a browsed item",
            browsed&&sizes.Text==before&&Object.ReferenceEquals(version,editor.Document.Version),"caption="+sizes.Text);
    }
    const string DateTimeShortcutId="edit.dateTime";
    static ShortcutProfile DateTimeProfile(ShortcutProfile profile,Key key){
        ShortcutGesture gesture;ShortcutProfile updated;string conflict;
        if(!ShortcutGesture.TryCreate(ModifierKeys.None,key,out gesture)||
           !profile.TrySetBinding(DateTimeShortcutId,0,gesture,true,out updated,out conflict))
            throw new InvalidOperationException("Cannot assign the date/time shortcut to "+key);
        return updated;
    }
    // a) the shortcut id.
    static void VerifyIds(ref bool all,StringBuilder report,string dir){
        var command=ShortcutCatalog.Find(DateTimeShortcutId);
        Check(ref all,report,"a1 date/time is a valid shortcut id",command!=null&&!command.Fixed,"id="+DateTimeShortcutId);
        Check(ref all,report,"a2 the catalog names the command",command!=null&&command.LabelKey=="날짜·시간 넣기","label="+(command==null?"-":command.LabelKey));
        var defaults=ShortcutStore.Defaults.GetBinding(DateTimeShortcutId);
        Check(ref all,report,"a3 there is no default shortcut",defaults.Primary.IsEmpty&&defaults.Secondary.IsEmpty,"keys="+ShortcutStore.Defaults.DisplayText(DateTimeShortcutId,true));
        var preferences=new ViewPreferences {Shortcuts=DateTimeProfile(ShortcutStore.Defaults,Key.F5)};
        string file=Path.Combine(dir,"editextras-settings.xml");
        File.WriteAllText(file,preferences.Serialize(),new UTF8Encoding(false));
        bool unreadable;
        var loaded=ViewPreferences.Load(file,out unreadable);
        string assigned=null,unchanged=null;
        bool persisted=loaded!=null&&loaded.Shortcuts.TryGetCommand(ModifierKeys.None,Key.F5,out assigned)&&assigned==DateTimeShortcutId&&
            loaded.Shortcuts.TryGetCommand(ModifierKeys.None,Key.F1,out unchanged)&&unchanged=="edit.toggleEdit";
        Check(ref all,report,"a4 date/time round-trips through the settings file",!unreadable&&persisted,"unreadable="+unreadable+" F5="+assigned+" F1="+unchanged);
        var previous=ShortcutStore.Current;
        string printed;
        try{
            ShortcutStore.Apply(DateTimeProfile(previous,Key.F7));
            printed=ShortcutStore.DisplayText(DateTimeShortcutId,true);
        }finally{ShortcutStore.Apply(previous);}
        Check(ref all,report,"a5 an assigned key prints as F7",printed=="F7","printed="+printed);
    }
    static void VerifyAltGrCapture(ref bool all,StringBuilder report){
        const ModifierKeys ctrl=ModifierKeys.Control,altGr=ModifierKeys.Control|ModifierKeys.Alt;
        Func<Key,ModifierKeys,bool> germanQ=delegate(Key key,ModifierKeys modifiers){return key==Key.Q&&modifiers==altGr;};
        var capture=new ShortcutDialog.ChordCapture();ShortcutGesture gesture;
        capture.KeyDown(Key.Q,altGr,germanQ);
        bool blockedWhileHeld=!capture.TryGetAssignable(out gesture);
        capture.ModifierUp(ModifierKeys.None);
        bool blockedOnCommit=!capture.TryGetAssignable(out gesture)&&!capture.Confirms(Key.Return,ModifierKeys.None);
        Check(ref all,report,"R2-17 text-producing AltGr chord cannot be committed",blockedWhileHeld&&blockedOnCommit,"held="+blockedWhileHeld+" released="+blockedOnCommit);

        capture=new ShortcutDialog.ChordCapture();
        capture.KeyDown(Key.Q,ctrl,germanQ);
        bool plainCtrlAccepted=capture.TryGetAssignable(out gesture);
        capture.KeyDown(Key.RightAlt,altGr,germanQ);
        bool extensionBlocked=!capture.TryGetAssignable(out gesture);
        capture.KeyDown(Key.F13,altGr,germanQ);
        capture.ModifierUp(ModifierKeys.None);
        bool replacementAccepted=capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Ctrl+Alt+F13";
        Check(ref all,report,"R2-17 modifier extension rechecks text; replacement clears rejection",
            plainCtrlAccepted&&extensionBlocked&&replacementAccepted,"ctrl="+plainCtrlAccepted+" blocked="+extensionBlocked+" replacement="+replacementAccepted);
    }
    static void RunDateTimeShortcut(MainWindow window){
        var previous=ShortcutStore.Current;
        var previousFocus=MainWindow.FunctionKeyFocus;
        var previousModifiers=MainWindow.ShortcutModifiersProbe;
        var editor=SourceOf(window);
        try{
            ShortcutStore.Apply(DateTimeProfile(previous,Key.F13));
            MainWindow.FunctionKeyFocus=delegate{return editor.TextArea;};
            MainWindow.ShortcutModifiersProbe=ModifierKeys.None;
            var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.F13){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            window.RaiseEvent(args);
            if(!args.Handled)throw new InvalidOperationException("Window did not route the date/time shortcut");
        }finally{
            MainWindow.ShortcutModifiersProbe=previousModifiers;
            MainWindow.FunctionKeyFocus=previousFocus;
            ShortcutStore.Apply(previous);
        }
    }
    static void VerifyNewlineReading(ref bool all,StringBuilder report,MainWindow window,bool defaultLive){
        ResetWindow(window,MarkdownText,true,defaultLive,false);
        var button=(Button)FieldOf(window,"newlineToggle");
        bool enabled=button.IsEnabled&&window.CanToggleDocumentNewline;
        window.SetMode(false);Pump();
        string caption=window.DocumentNewlineCaption;
        window.ToggleDocumentNewline();Pump();
        Check(ref all,report,"newline button is disabled in reading mode",enabled&&!button.IsEnabled&&!window.CanToggleDocumentNewline&&window.DocumentNewlineCaption==caption&&SourceOf(window).Document.Text==MarkdownText,"editEnabled="+enabled+" readEnabled="+button.IsEnabled+" caption="+caption);
        window.SetMode(true);Pump();
    }
    // b) go to line.
    static void VerifyGoToLine(ref bool all,StringBuilder report,MainWindow mdWindow,MainWindow txtWindow,string wrapped,string longLine,bool defaultLive){
        MainWindow window=mdWindow;
        string error;
        Check(ref all,report,"b1 parser accepts 1, the middle and the last line",window.ParseGoToLine("1",5,out error)==1&&error==null&&window.ParseGoToLine(" 3 ",5,out error)==3&&error==null&&window.ParseGoToLine("5",5,out error)==5&&error==null,"error="+error);
        string over=Tr(window,"줄 번호가 전체 줄 수를 넘습니다.");
        string e6,e0,eEmpty,eBig,eText;
        int r6=window.ParseGoToLine("6",5,out e6),r0=window.ParseGoToLine("0",5,out e0),rEmpty=window.ParseGoToLine("",5,out eEmpty),rBig=window.ParseGoToLine("99999999999",5,out eBig),rText=window.ParseGoToLine("1a",5,out eText);
        Check(ref all,report,"b2 a number past the last line answers the out-of-range message",r6==0&&e6==over,"result="+r6+" message="+e6);
        Check(ref all,report,"b3 overflow answers the out-of-range message",rBig==0&&eBig==over,"result="+rBig+" message="+eBig);
        Check(ref all,report,"b4 zero, empty and non-digit text are refused with a message",r0==0&&e0!=null&&rEmpty==0&&eEmpty!=null&&rText==0&&eText!=null,"zero="+e0+" empty="+eEmpty+" text="+eText);
        GoToChecks(ref all,report,"b5 markdown edit",window);
        var raw=(CheckBox)FieldOf(window,"preview");
        raw.IsChecked=true;Pump();
        GoToChecks(ref all,report,"b6 markdown 원문",window);
        raw.IsChecked=false;Pump();
        window.SetMode(false);Pump();
        Check(ref all,report,"b7 reading mode is read-only",SourceOf(window).IsReadOnly,"readOnly="+SourceOf(window).IsReadOnly);
        GoToChecks(ref all,report,"b8 markdown reading",window);

        window=txtWindow;
        Check(ref all,report,"b9 the .txt document is plain text",(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null),"");
        GoToChecks(ref all,report,"b10 TXT edit",window);
        window.SetMode(false);Pump();
        GoToChecks(ref all,report,"b11 TXT reading",window);

        ResetWindow(mdWindow,File.ReadAllText(wrapped,new UTF8Encoding(false)),true,defaultLive,false);
        var editor=SourceOf(mdWindow);
        bool ok=mdWindow.GoToLineNumber(4);Pump();
        Check(ref all,report,"b12 rows of a wrapped line are not lines",ok&&mdWindow.CaretLineNumber()==4&&editor.CaretIndex==editor.Document.GetLineByNumber(4).Offset&&(string)Call(mdWindow,"CaretStatus")==(string)Call(mdWindow,"CaretPositionText",4,1),"caretLine="+mdWindow.CaretLineNumber()+" status="+Call(mdWindow,"CaretStatus"));

        ResetWindow(mdWindow,File.ReadAllText(longLine,new UTF8Encoding(false)),true,defaultLive,false);
        editor=SourceOf(mdWindow);
        bool onLong=mdWindow.GoToLineNumber(2);Pump();
        int atLong=editor.CaretIndex;
        bool past=mdWindow.GoToLineNumber(3);Pump();
        Check(ref all,report,"b13 a >16K line: jump onto it and past it",onLong&&past&&atLong==editor.Document.GetLineByNumber(2).Offset&&editor.CaretIndex==editor.Document.GetLineByNumber(3).Offset&&mdWindow.CaretLineNumber()==3,"onLong="+onLong+" past="+past+" caret="+editor.CaretIndex);
    }
    static void GoToChecks(ref bool all,StringBuilder report,string label,MainWindow window){
        var editor=SourceOf(window);var document=editor.Document;int count=document.LineCount;
        editor.Select(2,4);Pump();
        bool ok=window.GoToLineNumber(3);Pump();
        Check(ref all,report,label+": line 3 clears the selection and lands on its start",ok&&editor.CaretIndex==document.GetLineByNumber(3).Offset&&editor.SelectionLength==0&&editor.TextArea.Selection.IsEmpty,"ok="+ok+" caret="+editor.CaretIndex+" selection="+editor.SelectionLength);
        Check(ref all,report,label+": the status line says 3줄, 1열",(string)Call(window,"CaretStatus")==(string)Call(window,"CaretPositionText",3,1)&&window.CaretLineNumber()==3,"status="+Call(window,"CaretStatus"));
        bool first=window.GoToLineNumber(1);Pump();
        bool firstOk=first&&editor.CaretIndex==0;
        bool last=window.GoToLineNumber(count);Pump();
        bool lastOk=last&&editor.CaretIndex==document.GetLineByNumber(count).Offset;
        Check(ref all,report,label+": first and last line",firstOk&&lastOk,"first="+firstOk+" last="+lastOk+" count="+count);
        int before=editor.CaretIndex;
        bool tooFar=window.GoToLineNumber(count+1),zero=window.GoToLineNumber(0),negative=window.GoToLineNumber(-3);Pump();
        Check(ref all,report,label+": a line past the end or below 1 moves nothing",!tooFar&&!zero&&!negative&&editor.CaretIndex==before,"caret="+editor.CaretIndex+" before="+before);
    }
    // c) the selection count in the status line.
    static void VerifySelectionStatus(ref bool all,StringBuilder report,MainWindow mdWindow,MainWindow txtWindow,bool defaultLive){
        MainWindow[] windows=new MainWindow[]{mdWindow,txtWindow};
        for(int wi=0;wi<windows.Length;wi++){
            MainWindow window=windows[wi];
            string label=wi==0?"c-md":"c-txt";
            ResetWindow(window,MarkdownText,true,wi==0?defaultLive:false,false);
            var editor=SourceOf(window);var status=(TextBlock)FieldOf(window,"status");
            editor.Select(3,0);Pump();
            string empty=(string)Call(window,"CaretStatus");
            Check(ref all,report,label+"1 an empty selection prints the caret only",empty==(string)Call(window,"CaretPositionText",1,4)&&(int)Call(window,"SelectedCharacterCount")==0,"status="+empty);
            editor.Select(2,5);Pump();
            string expected=Call(window,"CaretPositionText",1,8)+"   "+String.Format(CultureInfo.InvariantCulture,Tr(window,"선택 {0}자"),5);
            string chosen=(string)Call(window,"CaretStatus");
            Check(ref all,report,label+"2 a selection prints 선택 5자 after the caret",chosen==expected,"status="+chosen+" expected="+expected);
            Check(ref all,report,label+"3 the live status text carries it through the caret refresh",status.Text.IndexOf("["+expected+"]",StringComparison.Ordinal)>=0,"text="+status.Text);
            editor.Select(2,0);Pump();
            Check(ref all,report,label+"4 clearing the selection takes it away",status.Text.IndexOf(String.Format(CultureInfo.InvariantCulture,Tr(window,"선택 {0}자"),5),StringComparison.Ordinal)<0,"text="+status.Text);
            editor.SelectAll();Pump();
            int all1=(int)Call(window,"SelectedCharacterCount");
            Check(ref all,report,label+"5 Select All counts the whole document",all1==editor.Document.TextLength&&status.Text.IndexOf(String.Format(CultureInfo.InvariantCulture,Tr(window,"선택 {0}자"),all1),StringComparison.Ordinal)>=0,"count="+all1+" length="+editor.Document.TextLength+" text="+status.Text);
            editor.Select(0,0);Pump();
            try{
                editor.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(1,2),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
                Pump();
                int sum=0;foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment segment in editor.TextArea.Selection.Segments)sum+=segment.Length;
                int counted=(int)Call(window,"SelectedCharacterCount");
                Check(ref all,report,label+"6 a rectangle selection counts the sum of its rows",counted==sum&&sum>=3&&counted!=editor.SelectionLength,"counted="+counted+" sum="+sum+" surrounding="+editor.SelectionLength);
            }catch(Exception ex){Check(ref all,report,label+"6 a rectangle selection counts the sum of its rows",false,ex.GetType().Name+": "+ex.Message);}
        }
        // 11-29 user ("글자수 잘못세고 있는 거 같다?", 선택만 보이는 대로): the basic view counts the selection as it is
        // seen (the hidden "**" left out); the live and 원문 views show their markers and keep the source count.
        string boldLine="**굵은 글자** 뒤 문단";
        int boldFrom=boldLine.IndexOf("자",StringComparison.Ordinal);
        int[] counts=new int[3];
        for(int mode=0;mode<3;mode++){
            ResetWindow(mdWindow,boldLine,true,mode==1,mode==2);
            var boldEditor=SourceOf(mdWindow);
            boldEditor.Select(boldFrom,boldLine.Length-boldFrom);Pump();
            counts[mode]=(int)Call(mdWindow,"SelectedCharacterCount");
        }
        Check(ref all,report,"c-md7 basic view counts visible characters, live and 원문 the source",counts[0]==6&&counts[1]==8&&counts[2]==8,
            "basic="+counts[0]+" live="+counts[1]+" raw="+counts[2]);
    }
    // d) 날짜·시간 넣기.
    static void VerifyDateTime(ref bool all,StringBuilder report,MainWindow mdWindow,MainWindow txtWindow,bool defaultLive){
        ResetWindow(mdWindow,MarkdownText,true,defaultLive,false);
        MainWindow window=mdWindow;
        DateTimeCase(ref all,report,"d1 markdown caret (command)",window,6,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
        DateTimeCase(ref all,report,"d2 markdown selection (F-key function)",window,0,4,RunDateTimeShortcut);
        /* A3: a short date that starts like a list marker ("2026. 11. 28. ..." on older Korean Windows, "28.11.2026 ..." on German) is written as the user sees it: no backslash, at the line start and mid-line. */
        var cultureSaved=System.Threading.Thread.CurrentThread.CurrentCulture;
        try{
            System.Threading.Thread.CurrentThread.CurrentCulture=StampCulture("yyyy. M. d.","tt h:mm");
            Check(ref all,report,"d10a the test culture prints a list-like stamp",MainWindow.DateTimeStamp().StartsWith("20",StringComparison.Ordinal)&&MainWindow.DateTimeStamp().IndexOf(". ",StringComparison.Ordinal)==4,"stamp="+MainWindow.DateTimeStamp());
            DateTimeCase(ref all,report,"d10 list-like date at the line start",window,0,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
            DateTimeCase(ref all,report,"d11 list-like date mid-line (caret)",window,5,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
            DateTimeCase(ref all,report,"d12 list-like date over a mid-line selection",window,5,3,RunDateTimeShortcut);
            System.Threading.Thread.CurrentThread.CurrentCulture=StampCulture("dd.MM.yyyy","HH:mm");
            DateTimeCase(ref all,report,"d13 dotted day-first date at the line start",window,0,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
            DateTimeCase(ref all,report,"d14 dotted day-first date mid-line",window,5,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
        }finally{System.Threading.Thread.CurrentThread.CurrentCulture=cultureSaved;}
        MenuItem item=EditMenuItem(window,"날짜·시간 넣기");
        Check(ref all,report,"d3 the Edit menu has no date/time item (user 11-28: only the F-key list)",item==null,"item="+(item!=null));
        
        MenuItem go=EditMenuItem(window,"줄 번호로 이동…");
        Check(ref all,report,"d5 the Edit menu has 줄 번호로 이동… with Ctrl+G",go!=null&&go.InputGestureText=="Ctrl+G","item="+(go!=null)+" gesture="+(go==null?"-":go.InputGestureText));
        window.SetMode(false);Pump();
        NothingCase(ref all,report,"d6 markdown reading mode",window);

        ResetWindow(txtWindow,MarkdownText,true,false,false);
        window=txtWindow;
        DateTimeCase(ref all,report,"d7 TXT caret (command)",window,6,0,delegate(MainWindow w){Call(w,"InsertDateTime");});
        DateTimeCase(ref all,report,"d8 TXT selection (F-key function)",window,0,4,RunDateTimeShortcut);
        window.SetMode(false);Pump();
        NothingCase(ref all,report,"d9 TXT reading mode",window);
    }
    static void DateTimeCase(ref bool all,StringBuilder report,string label,MainWindow window,int at,int length,Action<MainWindow> run){
        var editor=SourceOf(window);
        string before=editor.Document.Text;
        editor.Select(at,length);Pump();
        string first=MainWindow.DateTimeStamp();
        run(window);Pump();
        string second=MainWindow.DateTimeStamp();
        string after=editor.Document.Text;
        int grown=after.Length-before.Length+length;
        string stamp=grown>0&&at+grown<=after.Length?after.Substring(at,grown):"";
        /* The stamp is exactly the short date and time the user sees: no escape character is written, not even for a leading "2026. 11" (A3 of the 2.6.0 round-2 hunt). */
        bool text=grown>0&&(stamp==first||stamp==second)&&after==before.Substring(0,at)+stamp+before.Substring(at+length);
        Check(ref all,report,label+": the stamp replaces the selection",text,"before=["+before.Replace('\n','|')+"] after=["+after.Replace('\n','|')+"] stamp=["+stamp+"]");
        Check(ref all,report,label+": the caret sits after it",text&&editor.CaretIndex==at+grown&&editor.SelectionLength==0,"caret="+editor.CaretIndex+" selection="+editor.SelectionLength+" expected="+(at+grown));
        Call(window,"Undo");Pump();
        Check(ref all,report,label+": one undo takes it back",editor.Document.Text==before,"text=["+editor.Document.Text.Replace('\n','|')+"]");
    }
    static void NothingCase(ref bool all,StringBuilder report,string label,MainWindow window){
        var editor=SourceOf(window);
        string before=editor.Document.Text;
        editor.Select(2,0);Pump();
        Call(window,"InsertDateTime");Pump();
        RunDateTimeShortcut(window);Pump();
        Check(ref all,report,label+": nothing is inserted",editor.IsReadOnly&&editor.Document.Text==before,"readOnly="+editor.IsReadOnly+" text=["+editor.Document.Text.Replace('\n','|')+"]");
    }
    static MenuItem EditMenuItem(MainWindow window,string header){
        var menu=FieldOf(window,"topMenu") as Menu;
        if(menu==null)return null;
        string wanted=Tr(window,header);
        foreach(object top in menu.Items){
            var parent=top as MenuItem;
            if(parent==null)continue;
            foreach(object child in parent.Items){
                var item=child as MenuItem;
                if(item!=null&&(item.Header as string)==wanted)return item;
            }
        }
        return null;
    }
    // c, continued) a document with YAML front matter: the selected count leaves it out like the document count.
    static void VerifyFrontMatterStatus(ref bool all,StringBuilder report,MainWindow window,bool defaultLive){
        var builder=new StringBuilder("---\ntitle: Sample\ntags: [a, b]\n---\n");
        for(int i=0;i<30;i++)builder.Append("body line ").Append(i.ToString(CultureInfo.InvariantCulture)).Append(" with filler text that makes the document long enough\n");
        ResetWindow(window,builder.ToString(),true,defaultLive,false);
        var editor=SourceOf(window);var status=(TextBlock)FieldOf(window,"status");var document=editor.Document;
        int fm=MarkdownLivePreview.FrontMatterOffset(document);
        int recorded=(int)FieldOf(window,"statusFrontMatterLength");
        Check(ref all,report,"c7 the status line knows the front matter length",fm>0&&recorded==fm,"fm="+fm+" recorded="+recorded);
        editor.SelectAll();Pump();
        int selected=(int)Call(window,"SelectedCharacterCount");
        int expected=document.TextLength-fm;
        string documentCount=expected.ToString("N0");
        Check(ref all,report,"c8 Select All counts the same number as the document count (front matter left out)",selected==expected&&status.Text.IndexOf("]   "+documentCount+Tr(window,"자"),StringComparison.Ordinal)>=0,"selected="+selected+" expected="+expected+" text="+status.Text);
        string chosen=String.Format(CultureInfo.InvariantCulture,Tr(window,"선택 {0}자"),documentCount);
        string group=CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator;
        Check(ref all,report,"c9 the selected count uses the N0 thousands separator of the document count",expected>=1000&&status.Text.IndexOf(chosen,StringComparison.Ordinal)>=0&&(group.Length==0||documentCount.IndexOf(group,StringComparison.Ordinal)>=0),"expected="+documentCount+" text="+status.Text);
        editor.Select(0,0);Pump();
        try{
            /* Rows 2..7, columns 1..5: the first rows lie in the front matter, the last ones in the body. */
            editor.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(2,1),new ICSharpCode.AvalonEdit.TextViewPosition(7,6));
            Pump();
            int raw=0,inBody=0;
            foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment segment in editor.TextArea.Selection.Segments){raw+=segment.Length;inBody+=Math.Max(0,segment.EndOffset-Math.Max(segment.StartOffset,fm));}
            int counted=(int)Call(window,"SelectedCharacterCount");
            Check(ref all,report,"c10 a rectangle selection over the front matter leaves it out",inBody>0&&inBody<raw&&counted==inBody,"counted="+counted+" body="+inBody+" raw="+raw);
            editor.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(editor.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(2,1),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));
            Pump();
            Check(ref all,report,"c11 a rectangle selection only inside the front matter counts nothing",!editor.TextArea.Selection.IsEmpty&&(int)Call(window,"SelectedCharacterCount")==0,"counted="+Call(window,"SelectedCharacterCount"));
        }catch(Exception ex){Check(ref all,report,"c10 a rectangle selection over the front matter leaves it out",false,ex.GetType().Name+": "+ex.Message);}
    }
    // d, continued) the Markdown insert obeys the paste guards.
    static void VerifyDateTimeGuards(ref bool all,StringBuilder report,MainWindow window,bool defaultLive){
        const string table="intro\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\nend";
        GuardCase(ref all,report,"g1 caret on a table delimiter row: the row stays and the table stays valid",window,defaultLive,table,
            delegate(SourceEditor e){e.Select(e.Document.GetLineByNumber(4).Offset+4,0);},
            delegate(string before,string after){
                string[] b=before.Split('\n'),a=after.Split('\n');
                if(a.Length!=b.Length||a[3]!="|---|---|")return false;
                for(int i=0;i<b.Length;i++)if(i!=2&&a[i]!=b[i])return false;
                return a[2]==b[2]||(a[2].StartsWith("|",StringComparison.Ordinal)&&a[2].TrimEnd().EndsWith("|",StringComparison.Ordinal));
            });
        GuardCase(ref all,report,"g2 a selection across the delimiter row changes nothing",window,defaultLive,table,
            delegate(SourceEditor e){int begin=e.Document.GetLineByNumber(3).Offset+4;int end=e.Document.GetLineByNumber(5).Offset+3;e.Select(begin,end-begin);},
            delegate(string before,string after){return after==before;});
        const string fence="before\n```\ncode\n```\nafter";
        GuardCase(ref all,report,"g3 a selection holding only one fence line keeps the fences paired",window,defaultLive,fence,
            delegate(SourceEditor e){int begin=e.Document.GetLineByNumber(1).Offset+2;int end=e.Document.GetLineByNumber(3).Offset+2;e.Select(begin,end-begin);},
            delegate(string before,string after){return CountOf(after,"```")%2==0;});
        GuardCase(ref all,report,"g4 a selection that cuts a bold pair leaves no lone marker",window,defaultLive,"**hello** world",
            delegate(SourceEditor e){e.Select(5,7);},
            delegate(string before,string after){return CountOf(after,"**")%2==0;});
        GuardCase(ref all,report,"g5 a rectangle selection inserts one stamp at the caret",window,defaultLive,MarkdownText,
            delegate(SourceEditor e){e.TextArea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(e.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(1,2),new ICSharpCode.AvalonEdit.TextViewPosition(3,5));},
            delegate(string before,string after){
                string stamp=MainWindow.DateTimeStamp();
                return after.Length==before.Length+stamp.Length&&CountOf(after,stamp)==1;
            });
    }
    /* A writable copy of en-US with the given short date and time patterns, so "g" prints them: the same shape as the culture a user's Windows would give. */
    static CultureInfo StampCulture(string datePattern,string timePattern){
        var culture=(CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.DateTimeFormat.ShortDatePattern=datePattern;culture.DateTimeFormat.ShortTimePattern=timePattern;
        culture.DateTimeFormat.AMDesignator="오전";culture.DateTimeFormat.PMDesignator="오후";
        return culture;
    }
    // A8 (multi-backtick spans), the culture stamp mid-line and A4 (a large selection) of the date/time guard.
    static void VerifyDateTimeGuards2(ref bool all,StringBuilder report,MainWindow window,bool defaultLive){
        const string spans="x ``a ` b`` y";
        GuardCase(ref all,report,"g6 a selection that cuts a double-backtick span (even backtick count) changes nothing",window,defaultLive,spans,
            delegate(SourceEditor e){e.Select(2,4);},
            delegate(string before,string after){return after==before;});
        GuardCase(ref all,report,"g7 a selection that holds the whole double-backtick span replaces it",window,defaultLive,spans,
            delegate(SourceEditor e){e.Select(2,9);},
            delegate(string before,string after){return after.Length==before.Length-9+MainWindow.DateTimeStamp().Length&&after.StartsWith("x ",StringComparison.Ordinal)&&after.EndsWith(" y",StringComparison.Ordinal)&&after.IndexOf('`')<0;});
        GuardCase(ref all,report,"g8 a selection that cuts two single-backtick spans (even count) changes nothing",window,defaultLive,"`a` and `b`",
            delegate(SourceEditor e){e.Select(1,8);},
            delegate(string before,string after){return after==before;});
        GuardCase(ref all,report,"g9 a selection inside plain text next to a closed span still inserts",window,defaultLive,"`a` and plain",
            delegate(SourceEditor e){e.Select(4,3);},
            delegate(string before,string after){return after.StartsWith("`a` ",StringComparison.Ordinal)&&after.EndsWith(" plain",StringComparison.Ordinal)&&after.Length==before.Length-3+MainWindow.DateTimeStamp().Length;});
        bool cutDouble=MainWindow.DateTimeCutsCodeSpan(spans,2,6),coverDouble=MainWindow.DateTimeCutsCodeSpan(spans,2,11),lone=MainWindow.DateTimeCutsCodeSpan("a ` b",0,3),escaped=MainWindow.DateTimeCutsCodeSpan("\\`a` b",0,4),innerRun=MainWindow.DateTimeCutsCodeSpan("`` ` ``",0,3),triple=MainWindow.DateTimeCutsCodeSpan("``` `` ```",1,5);
        Check(ref all,report,"g6b the code-span scan: cut double, whole double, lone backtick, escaped opener, run inside a span, triple span",cutDouble&&!coverDouble&&!lone&&!escaped&&innerRun&&triple,"cutDouble="+cutDouble+" coverDouble="+coverDouble+" lone="+lone+" escaped="+escaped+" innerRun="+innerRun+" triple="+triple);
        var saved=System.Threading.Thread.CurrentThread.CurrentCulture;
        try{
            System.Threading.Thread.CurrentThread.CurrentCulture=StampCulture("yyyy. M. d.","tt h:mm");
            GuardCase(ref all,report,"g10 a list-like stamp after text on a line is written without a backslash",window,defaultLive,"memo: ",
                delegate(SourceEditor e){e.Select(e.Document.TextLength,0);},
                delegate(string before,string after){string stamp=MainWindow.DateTimeStamp();return after.StartsWith("memo: ",StringComparison.Ordinal)&&after.EndsWith(stamp,StringComparison.Ordinal)&&after.IndexOf('\\')<0;});
            GuardCase(ref all,report,"g11 a list-like stamp after a list marker is written without a backslash",window,defaultLive,"- ",
                delegate(SourceEditor e){e.Select(e.Document.TextLength,0);},
                delegate(string before,string after){string stamp=MainWindow.DateTimeStamp();return after.StartsWith("- ",StringComparison.Ordinal)&&after.EndsWith(stamp,StringComparison.Ordinal)&&after.IndexOf('\\')<0;});
        }finally{System.Threading.Thread.CurrentThread.CurrentCulture=saved;}
        LargeGuardCase(ref all,report,window,defaultLive,"g12 20000 lines without fences or tables: the guard answers safe",0,false);
        LargeGuardCase(ref all,report,window,defaultLive,"g13 20000 lines holding one unpaired fence: unsafe",1,true);
        LargeGuardCase(ref all,report,window,defaultLive,"g14 20000 lines holding a whole fence pair: safe",2,false);
    }
    // One large selection (everything except the first two and last four characters). fences = how many "```" lines sit inside it.
    static void LargeGuardCase(ref bool all,StringBuilder report,MainWindow window,bool defaultLive,string label,int fences,bool expectUnsafe){
        var text=new StringBuilder("head\n");
        for(int i=0;i<20000;i++){
            if(fences>0&&i==5000)text.Append("```\n");
            if(fences>1&&i==15000)text.Append("```\n");
            text.Append("row ").Append(i.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        text.Append(fences==1?"```\ntail":"tail");
        ResetWindow(window,text.ToString(),true,defaultLive,false);
        var editor=SourceOf(window);
        editor.Select(2,editor.Document.TextLength-(fences==1?10:6));Pump();
        var watch=System.Diagnostics.Stopwatch.StartNew();
        bool unsafeSelection=(bool)Call(window,"DateTimeSelectionUnsafe");
        watch.Stop();
        Check(ref all,report,label,unsafeSelection==expectUnsafe&&watch.ElapsedMilliseconds<3000,"unsafe="+unsafeSelection+" expected="+expectUnsafe+" ms="+watch.ElapsedMilliseconds);
        if(fences==0){
            editor.SelectAll();Pump();
            watch.Restart();
            bool wholeUnsafe=(bool)Call(window,"DateTimeSelectionUnsafe");
            watch.Stop();
            Check(ref all,report,"g15 Ctrl+A is never unsafe and costs no line walk",!wholeUnsafe&&watch.ElapsedMilliseconds<200,"unsafe="+wholeUnsafe+" ms="+watch.ElapsedMilliseconds);
            editor.Select(editor.Document.TextLength,0);Pump();
            watch.Restart();
            bool emptyUnsafe=(bool)Call(window,"DateTimeSelectionUnsafe");
            watch.Stop();
            Check(ref all,report,"g16 an empty selection is never unsafe and costs nothing",!emptyUnsafe&&watch.ElapsedMilliseconds<200,"unsafe="+emptyUnsafe+" ms="+watch.ElapsedMilliseconds);
        }
    }
    static int CountOf(string text,string piece){
        int count=0,at=0;
        while((at=text.IndexOf(piece,at,StringComparison.Ordinal))>=0){count++;at+=piece.Length;}
        return count;
    }
    // One guarded insert: the document is reset, the selection is set, the date/time command runs, the result must satisfy the rule, and one undo brings the original back.
    static void GuardCase(ref bool all,StringBuilder report,string label,MainWindow window,bool defaultLive,string text,Action<SourceEditor> select,Func<string,string,bool> accept){
        ResetWindow(window,text,true,defaultLive,false);
        var editor=SourceOf(window);
        string before=editor.Document.Text;
        select(editor);Pump();
        Call(window,"InsertDateTime");Pump();
        string after=editor.Document.Text;
        Check(ref all,report,label,accept(before,after),"before=["+before.Replace('\n','|')+"] after=["+after.Replace('\n','|')+"]");
        Call(window,"Undo");Pump();
        Check(ref all,report,label+" (undo)",editor.Document.Text==before,"text=["+editor.Document.Text.Replace('\n','|')+"]");
    }
    // e) the Go to line prompt: its paste and its busy guard.
    static void VerifyGoToLinePrompt(ref bool all,StringBuilder report,MainWindow window,bool defaultLive){
        TextBox box=new TextBox {Text="5",MaxLength=10};box.Select(1,0);
        bool took=MainWindow.PasteGoToDigits(box," 123 ");
        Check(ref all,report,"e1 a paste with spaces around the digits is trimmed into the box",took&&box.Text=="5123"&&box.SelectionLength==0&&box.CaretIndex==4,"took="+took+" text=["+box.Text+"] caret="+box.CaretIndex);
        box=new TextBox {Text="5",MaxLength=10};box.SelectAll();
        took=MainWindow.PasteGoToDigits(box,"\r\n 7 \r\n");
        Check(ref all,report,"e2 a paste over the selection replaces it with the trimmed digits",took&&box.Text=="7","took="+took+" text=["+box.Text+"]");
        box=new TextBox {Text="5",MaxLength=10};box.Select(1,0);
        bool letters=MainWindow.PasteGoToDigits(box,"12a"),inner=MainWindow.PasteGoToDigits(box," 12 34 ");
        Check(ref all,report,"e3 text that is not one run of digits is refused",!letters&&!inner&&box.Text=="5","text=["+box.Text+"]");
        box=new TextBox {Text="123456789",MaxLength=10};box.Select(9,0);
        took=MainWindow.PasteGoToDigits(box,"  12  ");
        Check(ref all,report,"e4 digits that would pass MaxLength are refused (spaces never count)",!took&&box.Text=="123456789","took="+took+" text=["+box.Text+"]");
        box=new TextBox {Text="123456789",MaxLength=10};box.Select(9,0);
        took=MainWindow.PasteGoToDigits(box,"  1  ");
        Check(ref all,report,"e5 a single digit still fits next to trimmed spaces",took&&box.Text=="1234567891","took="+took+" text=["+box.Text+"]");
        ResetWindow(window,MarkdownText,true,defaultLive,false);
        FieldInfo busy=typeof(MainWindow).GetField("documentOperationBusy",Members);
        bool opened=false;
        /* Without the guard the prompt is modal and would stop the probe: a timer closes any window owned by the editor, which is also how the failure is seen. */
        var timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(500)};
        timer.Tick+=delegate{
            timer.Stop();
            var found=new List<Window>();
            foreach(Window candidate in Application.Current.Windows)if(!Object.ReferenceEquals(candidate,window)&&Object.ReferenceEquals(candidate.Owner,window))found.Add(candidate);
            foreach(Window candidate in found){opened=true;try{candidate.Close();}catch(Exception){}}
        };
        timer.Start();
        busy.SetValue(window,true);
        try{Call(window,"ShowGoToLine");}finally{busy.SetValue(window,false);}
        Pump(600);
        timer.Stop();
        Check(ref all,report,"e6 no prompt opens while a document operation is busy",!opened,"opened="+opened);
    }
    static void VerifyR6H2Cases(ref bool all,StringBuilder report,MainWindow window){
        // f1: attribute-less inline HTML tags pair cleanly in TagPartner (PairOf)
        string[] tagSamples={"<u>a</u>","<kbd>a</kbd>","<mark>a</mark>","<sup>a</sup>","<sub>a</sub>","<small>a</small>","<b>a</b>","<i>a</i>","<s>a</s>","<abbr>a</abbr>"};
        bool tagsOk=true;
        string tagsDetail="";
        foreach(string sample in tagSamples){
            MarkdownLivePreview.LineInfo parsed=MarkdownLivePreview.ParseInlineText(sample,false);
            if(parsed.Replacements.Count<2){tagsOk=false;tagsDetail=sample+" count="+parsed.Replacements.Count;break;}
            MarkdownLivePreview.Replacement open=parsed.Replacements[0],close=parsed.Replacements[parsed.Replacements.Count-1];
            MarkdownLivePreview.Replacement? fwd=MarkdownLivePreview.Session.PairOf(parsed,open,true);
            MarkdownLivePreview.Replacement? bwd=MarkdownLivePreview.Session.PairOf(parsed,close,false);
            if(!fwd.HasValue||!bwd.HasValue||fwd.Value.Start!=close.Start||bwd.Value.Start!=open.Start){
                tagsOk=false;tagsDetail=sample+" fwd="+fwd.HasValue+" bwd="+bwd.HasValue;break;
            }
        }
        if(tagsOk){
            MarkdownLivePreview.LineInfo nested=MarkdownLivePreview.ParseInlineText("<u>x<u>y</u>z</u>",false);
            if(nested.Replacements.Count<4){tagsOk=false;tagsDetail="nested count="+nested.Replacements.Count;}
            else{
                MarkdownLivePreview.Replacement? outerClose=MarkdownLivePreview.Session.PairOf(nested,nested.Replacements[0],true);
                MarkdownLivePreview.Replacement? innerClose=MarkdownLivePreview.Session.PairOf(nested,nested.Replacements[1],true);
                if(!outerClose.HasValue||!innerClose.HasValue||outerClose.Value.Start!=nested.Replacements[3].Start||innerClose.Value.Start!=nested.Replacements[2].Start){
                    tagsOk=false;tagsDetail="nested mismatch";
                }
            }
        }
        Check(ref all,report,"f1 attribute-less HTML tags pair in TagPartner",tagsOk,tagsDetail);

        // f2: Basic view delete / backspace inside <u>...</u> never leaves orphan tag
        ResetWindow(window,"<u>foo</u>",true,false,false);
        SourceEditor uEd=SourceOf(window);
        uEd.Select(3,3);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,uEd.TextArea);Pump();
        string delAfter=uEd.Document.Text;
        Call(window,"Undo");Pump();
        bool delOk=delAfter==""&&uEd.Document.Text=="<u>foo</u>";
        uEd.Document.Text="<u>a</u>";Pump();
        uEd.Select(4,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,uEd.TextArea);Pump();
        string bsAfter=uEd.Document.Text;
        Call(window,"Undo");Pump();
        bool bsOk=bsAfter==""&&uEd.Document.Text=="<u>a</u>";
        uEd.Document.Text="<u></u>";Pump();
        uEd.Select(3,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,uEd.TextArea);Pump();
        string emptyAfter=uEd.Document.Text;
        Check(ref all,report,"f2 Basic delete/backspace inside <u> leaves no orphan tag",delOk&&bsOk&&emptyAfter=="","del=["+delAfter+"] bs=["+bsAfter+"] empty=["+emptyAfter+"]");

        // f3: compact pipe-table backslash before unescaped separator '|' (Basic & Live)
        const string CompactTable="| h | i |\n| --- | --- |\n| a\\b| c |\n";
        foreach(bool liveMode in new bool[]{false,true}){
            ResetWindow(window,CompactTable,true,liveMode,false);
            SourceEditor ed=SourceOf(window);
            string tag=liveMode?"live":"basic";
            int row3Start=ed.Document.GetLineByNumber(3).Offset;
            // Backspace on 'b' at row3Start+4 (caret row3Start+5)
            ed.Select(row3Start+5,0);Pump();
            System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
            string rowAfterBs=ed.Document.GetText(ed.Document.GetLineByNumber(3));
            int colsBs=MarkdownLivePreview.SplitCells(rowAfterBs).Count;
            Call(window,"Undo");Pump();
            Check(ref all,report,"f3a "+tag+" Backspace after compact backslash keeps 2 columns",colsBs==2&&ed.Document.Text==CompactTable,"row=["+rowAfterBs+"] cols="+colsBs);

            // Delete on 'b' at row3Start+4
            ed.Select(row3Start+4,0);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();
            string rowAfterDel=ed.Document.GetText(ed.Document.GetLineByNumber(3));
            int colsDel=MarkdownLivePreview.SplitCells(rowAfterDel).Count;
            Call(window,"Undo");Pump();
            Check(ref all,report,"f3b "+tag+" Delete on compact backslash keeps 2 columns",colsDel==2&&ed.Document.Text==CompactTable,"row=["+rowAfterDel+"] cols="+colsDel);

            // Selection Delete of "b" (row3Start+4, length 1)
            ed.Select(row3Start+4,1);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();
            string rowAfterSel=ed.Document.GetText(ed.Document.GetLineByNumber(3));
            int colsSel=MarkdownLivePreview.SplitCells(rowAfterSel).Count;
            Call(window,"Undo");Pump();
            Check(ref all,report,"f3c "+tag+" Selection Delete on compact backslash keeps 2 columns",colsSel==2&&ed.Document.Text==CompactTable,"row=["+rowAfterSel+"] cols="+colsSel);

            // ClearCellSelection & PlanSelectionReplace directly
            List<MarkdownLivePreview.Cell> cells=MarkdownTableCommands.CellsAt(ed.Document,row3Start+4);
            CommandResult clr=MarkdownTableCommands.ClearCellSelection(ed.Document,row3Start+4,1,cells);
            bool clrOk=clr!=null&&clr.Edits.Count==1&&clr.Edits[0].Text=="\\";
            Check(ref all,report,"f3d "+tag+" ClearCellSelection pairs trailing backslash before pipe",clrOk,"edits="+(clr==null?-1:clr.Edits.Count));
            if(!liveMode){
                MarkdownLivePreview.Session sess=(MarkdownLivePreview.Session)FieldOf(window,"livePreview");
                int es=0,el=0,ec=0;string et=null;
                bool planned=sess!=null&&sess.PlanSelectionReplace(row3Start+4,row3Start+5,"",out es,out el,out et,out ec);
                Check(ref all,report,"f3e basic PlanSelectionReplace keeps compact pipe separator",planned&&et=="\\","planned="+planned+" et=["+et+"]");
            }
        }

        // f4: LiveCodeHighlight.FenceLanguages caches opener across body lines, bare ``` blocks, and line==lastBody
        ResetWindow(window,"```python\n"+Repeat("x = 1\n",80)+"```\n",true,true,false);
        var pyDoc=SourceOf(window).Document;
        var pySession=(MarkdownLivePreview.Session)FieldOf(window,"livePreview");
        pySession.FenceLanguageBodyChecks=0;
        Func<ICSharpCode.AvalonEdit.Document.DocumentLine,string> pyLang=pySession.ResolveFenceLanguage;
        bool pyOk=true;
        for(int n=2;n<=81;n++) if(pyLang(pyDoc.GetLineByNumber(n))!="python"){pyOk=false;break;}
        var pyLast=pyDoc.GetLineByNumber(81);
        for(int k=0;k<40;k++) if(pyLang(pyLast)!="python"){pyOk=false;break;}
        int pyCalls=pySession.FenceLanguageBodyChecks;
        Check(ref all,report,"f4a FenceLanguages O(1) cached language & same-line lookup",pyOk&&pyCalls<=260,"ok="+pyOk+" calls="+pyCalls);

        ResetWindow(window,"```\n"+Repeat("x = 1\n",80)+"```\n",true,true,false);
        var bareDoc=SourceOf(window).Document;
        var bareSession=(MarkdownLivePreview.Session)FieldOf(window,"livePreview");
        bareSession.FenceLanguageBodyChecks=0;
        Func<ICSharpCode.AvalonEdit.Document.DocumentLine,string> bareLang=bareSession.ResolveFenceLanguage;
        bool bareOk=true;
        for(int n=2;n<=81;n++) if(bareLang(bareDoc.GetLineByNumber(n))!=null){bareOk=false;break;}
        var bareLast=bareDoc.GetLineByNumber(81);
        for(int k=0;k<40;k++) if(bareLang(bareLast)!=null){bareOk=false;break;}
        int bareCalls=bareSession.FenceLanguageBodyChecks;
        Check(ref all,report,"f4b FenceLanguages O(1) cached bare ``` fence lookup",bareOk&&bareCalls<=260,"ok="+bareOk+" calls="+bareCalls);

        // R7-#12: typing or moving caret in unrelated text must not iterate every tracked Mermaid diagram.
        var mmdText=new StringBuilder();
        for(int b=0;b<30;b++)mmdText.Append("```mermaid\ngraph LR\nA").Append(b).Append("-->B\n```\n\n");
        for(int p=0;p<15;p++)mmdText.Append("Unrelated prose line ").Append(p).Append(".\n");
        ResetWindow(window,mmdText.ToString(),true,false,false);
        SourceEditor mEd=SourceOf(window);
        MarkdownLivePreview.Session mSess=(MarkdownLivePreview.Session)FieldOf(window,"livePreview");
        for(int ln=1;ln<=mEd.Document.LineCount;ln+=12){mEd.ScrollToLine(ln);mEd.UpdateLayout();Pump();}
        int tracked=mSess==null?0:mSess.MermaidBlockCount;
        int proseLine=mEd.Document.LineCount-3;
        mEd.TextArea.Caret.Line=proseLine;mEd.TextArea.Caret.Column=1;Pump();
        long editBefore=MermaidRender.DiagEditBlockVisits;
        long caretBefore=MermaidRender.DiagCaretBlockVisits;
        for(int k=0;k<10;k++){
            mEd.Document.Insert(mEd.TextArea.Caret.Offset,"x");
            Pump();
        }
        for(int k=0;k<10;k++){
            mEd.TextArea.Caret.Line=proseLine+(k%2==0?1:-1);
            mEd.TextArea.Caret.Column=1;
            Pump();
        }
        long editVisits=MermaidRender.DiagEditBlockVisits-editBefore;
        long caretVisits=MermaidRender.DiagCaretBlockVisits-caretBefore;
        Check(ref all,report,"r7-12 prose edits and caret moves do not scan all mermaid diagrams",
            tracked>=25&&editVisits<=15&&caretVisits<=30,
            "tracked="+tracked+" editVisits="+editVisits+" caretVisits="+caretVisits);
        long insideEditBefore=MermaidRender.DiagEditBlockVisits;
        mEd.ScrollToLine(1);mEd.UpdateLayout();Pump();
        mEd.TextArea.Caret.Line=3;mEd.TextArea.Caret.Column=1;Pump();
        mEd.Document.Insert(mEd.TextArea.Caret.Offset," ");Pump();
        long insideEditVisits=MermaidRender.DiagEditBlockVisits-insideEditBefore;
        Check(ref all,report,"r7-12 edit inside a mermaid diagram visits that diagram",
            insideEditVisits>=1&&insideEditVisits<=3,
            "insideEditVisits="+insideEditVisits);
    }
    // Round 11 Track C regressions (no clipboard):
    // - #8: Ctrl+A trailing fenced block (no trailing newline) never oscillates back from whole-doc,
    //       and empty-body fenced block selects whole doc instead of collapsing to empty selection.
    // - #3: IME start-composition selection clear goes through guarded delete (multi-cell table,
    //       delimiter row, single fence, inline marker split, cross-table boundary).
    // - #4: Basic-view closed fenced block >400 lines is NOT treated as EditableFence; Backspace
    //       at first code line removes both fences instead of swallowing code into opener.
    static void VerifyR11CCases(ref bool all,StringBuilder report,MainWindow sWin,bool defaultLive){
        // #8: Ctrl+A on trailing closed fenced code block (no trailing newline) and empty-body block.
        string trailingDoc="intro\n\n```\ncode\n```";
        ResetWindow(sWin,trailingDoc,true,defaultLive,false);
        SourceEditor ed=SourceOf(sWin);
        int codeAt=ed.Document.Text.IndexOf("code",StringComparison.Ordinal);
        ed.Select(codeAt+1,0);Pump();
        System.Windows.Input.ApplicationCommands.SelectAll.Execute(null,ed.TextArea);Pump();
        string first=ed.SelectedText;
        System.Windows.Input.ApplicationCommands.SelectAll.Execute(null,ed.TextArea);Pump();
        int secondStart=ed.SelectionStart,secondLen=ed.SelectionLength;
        System.Windows.Input.ApplicationCommands.SelectAll.Execute(null,ed.TextArea);Pump();
        int thirdStart=ed.SelectionStart,thirdLen=ed.SelectionLength;
        int total=ed.Document.TextLength;
        Check(ref all,report,"r11c-#8a Ctrl+A third press keeps whole document on trailing fence",
            first=="code"&&secondStart==0&&secondLen==total&&thirdStart==0&&thirdLen==total,
            "first=["+first+"] second="+secondStart+"/"+secondLen+" third="+thirdStart+"/"+thirdLen+" total="+total);

        // Empty-body code block in Live mode with caret on opening fence line.
        Call(sWin,"SetLiveMode",true);Pump();
        ed.Text="intro\n```\n\n```";Pump();
        ed.Select(ed.Document.GetLineByNumber(2).Offset+1,0);Pump();
        System.Windows.Input.ApplicationCommands.SelectAll.Execute(null,ed.TextArea);Pump();
        Check(ref all,report,"r11c-#8b Ctrl+A on empty-body code block selects whole document",
            ed.SelectionStart==0&&ed.SelectionLength==ed.Document.TextLength&&ed.SelectionLength>0,
            "sel="+ed.SelectionStart+"/"+ed.SelectionLength+" total="+ed.Document.TextLength);

        // #3: IME start-composition selection clear respects all live edit guards (Basic view).
        Call(sWin,"SetLiveMode",false);Pump();
        MarkdownLivePreview.Session sess=(MarkdownLivePreview.Session)FieldOf(sWin,"livePreview");

        // #3a: Multi-cell table selection preserves pipes and column count.
        ed.Text="| a | b |\n| --- | --- |\n| 1 | 2 |";Pump();
        int row3Off=ed.Document.GetLineByNumber(3).Offset;
        ed.Select(row3Off+2,5);Pump(); // "1 | 2"
        ed.ClearSelectionForImeComposition();Pump();
        string row3Text=ed.Document.GetText(ed.Document.GetLineByNumber(3));
        Check(ref all,report,"r11c-#3a IME start over multi-cell selection keeps pipes",
            MarkdownLivePreview.SplitCells(row3Text).Count==2&&row3Text.IndexOf('1')<0&&row3Text.IndexOf('2')<0,
            "row3=["+row3Text+"]");

        // #3b: Delimiter row selection is refused so table survives.
        string tableBefore="| a | b |\n| --- | --- |\n| 1 | 2 |";
        ed.Text=tableBefore;Pump();
        int delimOff=ed.Document.GetLineByNumber(2).Offset;
        ed.Select(delimOff,ed.Document.GetLineByNumber(2).Length);Pump();
        ed.ClearSelectionForImeComposition();Pump();
        Check(ref all,report,"r11c-#3b IME start over table delimiter row keeps delimiter intact",
            ed.Document.Text==tableBefore,
            "text=["+ed.Document.Text.Replace('\n','|')+"]");

        // #3c: Single-fence selection removes both fences cleanly (never leaves text below in code).
        ed.Text="```text\ncode\n```\nafter";Pump();
        int deAt=ed.Document.Text.IndexOf("de",StringComparison.Ordinal);
        int closeEnd=ed.Document.GetLineByNumber(3).EndOffset;
        ed.Select(deAt,closeEnd-deAt);Pump();
        ed.ClearSelectionForImeComposition();Pump();
        int afterIdx=ed.Document.Text.IndexOf("after",StringComparison.Ordinal);
        bool afterPlain=sess!=null&&afterIdx>=0&&!sess.InCode(afterIdx);
        Check(ref all,report,"r11c-#3c IME start over closing fence removes both fences cleanly",
            ed.Document.Text=="coafter"&&afterPlain,
            "text=["+ed.Document.Text.Replace('\n','|')+"] plain="+afterPlain);

        // #3d: Partial inline marker selection rebalances markers instead of leaving dangling **.
        ed.Text="**hello** world";Pump();
        int loAt=ed.Document.Text.IndexOf("lo",StringComparison.Ordinal);
        ed.Select(loAt,("lo** wo").Length);Pump();
        ed.ClearSelectionForImeComposition();Pump();
        int starCount=0;
        for(int i=0;i<ed.Document.Text.Length;i++)if(ed.Document.Text[i]=='*')starCount++;
        Check(ref all,report,"r11c-#3d IME start over partial bold selection rebalances markers",
            ed.Document.Text=="**hel**rld"&&starCount%2==0,
            "text=["+ed.Document.Text+"] stars="+starCount);

        // #3e: Cross-table-boundary selection preserves row pipes and line break.
        ed.Text="| a | b |\n| --- | --- |\n| 1 | 2 |\nhello";Pump();
        int twoAt=ed.Document.Text.IndexOf("2",StringComparison.Ordinal);
        int helEnd=ed.Document.Text.IndexOf("lo",StringComparison.Ordinal);
        ed.Select(twoAt,helEnd-twoAt);Pump();
        ed.ClearSelectionForImeComposition();Pump();
        string bRow3=ed.Document.GetText(ed.Document.GetLineByNumber(3));
        Check(ref all,report,"r11c-#3e IME start over cross-table-boundary keeps table pipes",
            ed.Document.LineCount==4&&MarkdownLivePreview.SplitCells(bRow3).Count==2,
            "lines="+ed.Document.LineCount+" row3=["+bRow3+"]");

        // #4: Basic-view closed fenced block >400 lines is not EditableFence; Backspace removes both fences.
        var longBlock=new StringBuilder();
        longBlock.Append("```js\n");
        for(int n=0;n<410;n++)longBlock.Append("line").Append(n).Append('\n');
        longBlock.Append("```\nafter");
        ed.Text=longBlock.ToString();Pump();
        bool editableClosed=sess!=null&&sess.EditableFence(ed.Document.GetLineByNumber(1));
        ed.Select(ed.Document.GetLineByNumber(2).Offset,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
        string firstLineAfter=ed.Document.GetText(ed.Document.GetLineByNumber(1));
        int tailIdx=ed.Document.Text.LastIndexOf("after",StringComparison.Ordinal);
        bool tailPlain=sess!=null&&tailIdx>=0&&!sess.InCode(tailIdx);
        Check(ref all,report,"r11c-#4a closed >400-line fenced block is protected and Backspace removes both fences",
            !editableClosed&&firstLineAfter=="line0"&&tailPlain,
            "editable="+editableClosed+" line1=["+firstLineAfter+"] tailPlain="+tailPlain);

        // Truly unclosed fence remains EditableFence = true.
        ed.Text="```js\nline0";Pump();
        bool editableOpen=sess!=null&&sess.EditableFence(ed.Document.GetLineByNumber(1));
        Check(ref all,report,"r11c-#4b truly unclosed fence remains EditableFence",
            editableOpen,"editable="+editableOpen);
    }
    // r11-C2: single guarded edit owner (Session.TryGuardedReplace / PrepareGuardedPaste / PlanGuardedReplace).
    // Non-clipboard verification across Delete, WordBackspace, Typing, Paste, DateTime, and ImeStartComposition.
    static void VerifyGuardedEditOwner(ref bool all,StringBuilder report,MainWindow win){
        ResetWindow(win,"| a | b |\n| --- | --- |\n| 1 | 2 |",true,false,false);
        SourceEditor ed=SourceOf(win);
        var sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        Check(ref all,report,"r11c2-0 session attached and IME guard callback wired",
            sess!=null&&ed.GuardedSelectionClear!=null,"sess="+(sess!=null)+" cb="+(ed.GuardedSelectionClear!=null));
        if(sess==null)return;

        // 1. Delimiter row refusal is uniform across all edit origins.
        string tbl="| a | b |\n| --- | --- |\n| 1 | 2 |";
        ed.Text=tbl;Pump();
        int dStart=ed.Document.GetLineByNumber(2).Offset+2;
        ed.Select(dStart,3);Pump();
        bool delimOk=
            sess.TryGuardedReplace(dStart,3,string.Empty,MarkdownLivePreview.EditOrigin.Delete)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(dStart,3,string.Empty,MarkdownLivePreview.EditOrigin.WordDelete)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(dStart,3,"x",MarkdownLivePreview.EditOrigin.Typing)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(dStart,3,"x",MarkdownLivePreview.EditOrigin.Paste)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(dStart,3,null,MarkdownLivePreview.EditOrigin.DateTime)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(dStart,3,string.Empty,MarkdownLivePreview.EditOrigin.ImeStartComposition)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.PrepareGuardedPaste(dStart,3)==MarkdownLivePreview.GuardOutcome.Refused&&
            ed.Document.Text==tbl;
        Check(ref all,report,"r11c2-1 delimiter selection refused identically across all origins",delimOk,
            "text=["+ed.Document.Text.Replace('\n','|')+"]");

        // 2. Ctrl+Backspace (WordBackspace) over multi-cell table selection preserves pipes.
        ed.Text="| aa | bb |\n| --- | --- |\n| 11 | 22 |";Pump();
        int m1=ed.Document.Text.IndexOf("11",StringComparison.Ordinal);
        int m2=ed.Document.Text.IndexOf("22",StringComparison.Ordinal)+2;
        ed.Select(m1,m2-m1);Pump();
        System.Windows.Documents.EditingCommands.DeletePreviousWord.Execute(null,ed.TextArea);Pump();
        string row3=ed.Document.GetText(ed.Document.GetLineByNumber(3));
        Check(ref all,report,"r11c2-2 WordBackspace over multi-cell table selection preserves pipes",
            MarkdownLivePreview.SplitCells(row3).Count==2,"row3=["+row3+"]");

        // 3. Fence-pair rule consistency across Typing, Paste, DateTime, and Delete (Basic view).
        string fenced="before\n```\ncode\n```\nafter";
        ed.Text=fenced;Pump();
        int fStart=ed.Document.GetLineByNumber(2).Offset;
        int fEnd=ed.Document.GetLineByNumber(3).Offset+2;
        ed.Select(fStart,fEnd-fStart);Pump();
        bool fenceRefused=
            sess.TryGuardedReplace(fStart,fEnd-fStart,"z",MarkdownLivePreview.EditOrigin.Typing)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(fStart,fEnd-fStart,"z",MarkdownLivePreview.EditOrigin.Paste)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(fStart,fEnd-fStart,null,MarkdownLivePreview.EditOrigin.DateTime)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.PrepareGuardedPaste(fStart,fEnd-fStart)==MarkdownLivePreview.GuardOutcome.Refused&&
            ed.Document.Text==fenced;
        MarkdownLivePreview.GuardOutcome fDel=sess.TryGuardedReplace(fStart,fEnd-fStart,string.Empty,MarkdownLivePreview.EditOrigin.Delete);Pump();
        int afterIdx=ed.Document.Text.IndexOf("after",StringComparison.Ordinal);
        bool afterPlain=afterIdx>=0&&!sess.InCode(afterIdx);
        Check(ref all,report,"r11c2-3 unpaired fence refused by Typing/Paste/DateTime and removed cleanly by Delete",
            fenceRefused&&fDel==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text.IndexOf("```",StringComparison.Ordinal)<0&&afterPlain,
            "refused="+fenceRefused+" fDel="+fDel+" text=["+ed.Document.Text.Replace('\n','|')+"]");

        // 4. Backslash-before-pipe parity and pipe escaping via Typing origin.
        ed.Text="| a | b |\n| --- | --- |\n| x| y |";Pump();
        int beforePipe=ed.Document.GetLineByNumber(3).Offset+3;
        ed.Select(beforePipe,0);Pump();
        MarkdownLivePreview.GuardOutcome bsOut=sess.TryGuardedReplace(beforePipe,0,"\\",MarkdownLivePreview.EditOrigin.Typing);Pump();
        string rowBs=ed.Document.GetText(ed.Document.GetLineByNumber(3));
        ed.Text="| a | b |\n| --- | --- |\n| x | y |";Pump();
        int inCell=ed.Document.GetLineByNumber(3).Offset+3;
        ed.Select(inCell,0);Pump();
        MarkdownLivePreview.GuardOutcome pipeOut=sess.TryGuardedReplace(inCell,0,"|",MarkdownLivePreview.EditOrigin.Typing);Pump();
        string rowPipe=ed.Document.GetText(ed.Document.GetLineByNumber(3));
        Check(ref all,report,"r11c2-4 Typing origin enforces backslash-before-pipe parity and pipe escaping",
            bsOut==MarkdownLivePreview.GuardOutcome.Applied&&MarkdownLivePreview.SplitCells(rowBs).Count==2&&
            pipeOut==MarkdownLivePreview.GuardOutcome.Applied&&rowPipe.IndexOf("\\|",StringComparison.Ordinal)>=0&&MarkdownLivePreview.SplitCells(rowPipe).Count==2,
            "bs=["+rowBs+"] pipe=["+rowPipe+"]");

        // 5. Hidden inline marker rebalance (Typing) and PlanGuardedReplace (caret underscore repair).
        ed.Text="**hello** world";Pump();
        int loAt=ed.Document.Text.IndexOf("lo",StringComparison.Ordinal);
        ed.Select(loAt,("lo** wo").Length);Pump();
        MarkdownLivePreview.GuardOutcome rebOut=sess.TryGuardedReplace(loAt,("lo** wo").Length,"X",MarkdownLivePreview.EditOrigin.Typing);Pump();
        string rebText=ed.Document.Text;
        ed.Text="m _ab_ n";Pump();
        int uAt=2;
        int eStart,eLen,eCaret;string eText;
        bool planned=sess.PlanGuardedReplace(uAt,0,"P",out eStart,out eLen,out eText,out eCaret);
        Check(ref all,report,"r11c2-5 Typing rebalances cut markers and PlanGuardedReplace repairs underscore point insert",
            rebOut==MarkdownLivePreview.GuardOutcome.Applied&&rebText=="**helX**rld"&&planned&&eText.IndexOf('*')>=0,
            "reb=["+rebText+"] planned="+planned+" eText=["+eText+"]");

        // 6. Detached raw view (원문 편집): callback cleared and IME selection clear deletes raw source.
        var rawToggle=(CheckBox)FieldOf(win,"preview");
        rawToggle.IsChecked=true;Pump();
        ed=SourceOf(win);
        bool detachedCleared=ed.GuardedSelectionClear==null;
        ed.Text="| a | b |\n| --- | --- |\n| 1 | 2 |";Pump();
        int rawStart=ed.Document.GetLineByNumber(2).Offset+2;
        ed.Select(rawStart,3);Pump();
        ed.ClearSelectionForImeComposition();Pump();
        string rawRow2=ed.Document.GetText(ed.Document.GetLineByNumber(2));
        Check(ref all,report,"r11c2-6 detached raw view clears callback and deletes raw source verbatim",
            detachedCleared&&rawRow2=="|  | --- |","detached="+detachedCleared+" row2=["+rawRow2+"]");
        rawToggle.IsChecked=false;Pump();
    }
    // Round 12-C (Sol r5 #2 and #3):
    // #2: Reading mode read-only gate at guarded edit entry (multi-cell table Delete/Backspace,
    //     partial fence Delete, and direct TryGuardedReplace / PrepareGuardedPaste calls).
    // #3: Cut clipboard-write failure refuses deletion and restores selection across formatting-pair
    //     rebalance, fence-pair Cut, multi-cell table Cut, plain-text Cut, and empty-selection whole-line
    //     Cut; deletion commits only when the clipboard write succeeds (via CutClipboardWriterHook,
    //     never touching the system clipboard).
    static void VerifyR12CCases(ref bool all,StringBuilder report,MainWindow win){
        // #2a: Reading mode + multi-cell table selection + Delete / Backspace / guarded edit calls.
        string tbl="| a | b |\n| --- | --- |\n| 1 | 2 |";
        ResetWindow(win,tbl,false,false,false);Pump(150);
        var ed=SourceOf(win);
        var sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        int m1=ed.Document.Text.IndexOf("1",StringComparison.Ordinal);
        int m2=ed.Document.Text.IndexOf("2",StringComparison.Ordinal)+1;
        ed.Select(m1,m2-m1);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
        System.Windows.Input.ApplicationCommands.Delete.Execute(null,ed.TextArea);Pump();
        bool roRefused=sess!=null&&
            sess.TryGuardedReplace(m1,m2-m1,string.Empty,MarkdownLivePreview.EditOrigin.Delete)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(m1,m2-m1,"x",MarkdownLivePreview.EditOrigin.Typing)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.TryGuardedReplace(m1,m2-m1,"x",MarkdownLivePreview.EditOrigin.Paste)==MarkdownLivePreview.GuardOutcome.Refused&&
            sess.PrepareGuardedPaste(m1,m2-m1)==MarkdownLivePreview.GuardOutcome.Refused;
        Check(ref all,report,"r12c-1 reading mode refuses multi-cell table Delete/Backspace and guarded edits",
            ed.IsReadOnly&&roRefused&&ed.Document.Text==tbl&&ed.SelectionStart==m1&&ed.SelectionLength==m2-m1,
            "ro="+ed.IsReadOnly+" refused="+roRefused+" text=["+ed.Document.Text.Replace('\n','|')+"] sel="+ed.SelectionStart+":"+ed.SelectionLength);

        // #2b: Reading mode + partial fence selection + Delete.
        string fenced="before\n```\ncode\n```\nafter";
        ResetWindow(win,fenced,false,false,false);Pump(150);
        ed=SourceOf(win);
        int cf1=ed.Document.Text.IndexOf("co",StringComparison.Ordinal);
        int cf2=ed.Document.Text.LastIndexOf("```",StringComparison.Ordinal)+3;
        ed.Select(cf1,cf2-cf1);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();
        Check(ref all,report,"r12c-2 reading mode refuses partial fence Delete",
            ed.IsReadOnly&&ed.Document.Text==fenced,
            "ro="+ed.IsReadOnly+" text=["+ed.Document.Text.Replace('\n','|')+"]");

        // Switch back to edit mode (Basic view) for Cut clipboard-failure/success tests.
        ResetWindow(win,"**hello** world",true,false,false);
        ed=SourceOf(win);
        sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        if(sess==null){
            Check(ref all,report,"r12c-3..6 session attached for Cut tests",false,"livePreview=null");
            return;
        }
        Func<DataObject,bool> prevHook=MainWindow.CutClipboardWriterHook;
        DataObject captured=null;
        bool allowWrite=false;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){captured=data;return allowWrite;};
        try{
            // #3a: Formatting-pair repair Cut (RebalanceSelection).
            int loAt=ed.Document.Text.IndexOf("lo",StringComparison.Ordinal);
            int loLen="lo** wo".Length;
            ed.Select(loAt,loLen);Pump();
            allowWrite=false;captured=null;
            MarkdownLivePreview.GuardOutcome rebFail=sess.TryGuardedReplace(loAt,loLen,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool rebKept=rebFail==MarkdownLivePreview.GuardOutcome.Refused&&ed.Document.Text=="**hello** world"&&
                ed.SelectionStart==loAt&&ed.SelectionLength==loLen&&captured!=null;
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome rebOk=sess.TryGuardedReplace(loAt,loLen,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool rebCut=rebOk==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text=="**hel**rld"&&
                captured!=null&&captured.GetDataPresent(DataFormats.UnicodeText);
            Check(ref all,report,"r12c-3 formatting-pair Cut keeps text on clipboard failure and rebalances on success",
                rebKept&&rebCut,
                "failOut="+rebFail+" kept="+rebKept+" okOut="+rebOk+" text=["+ed.Document.Text+"]");

            // R53-Neon: Nested formatting-pair rebalance cancels cascading banned boundaries (e.g. ~~ + ** + ** + ~~).
            ed.Text="**~~hello~~** **~~world~~**";Pump();
            int casStart=ed.Document.Text.IndexOf("lo",StringComparison.Ordinal);
            int casLen="lo~~** **~~wo".Length;
            ed.Select(casStart,casLen);Pump();
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome casOk=sess.TryGuardedReplace(casStart,casLen,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            Check(ref all,report,"r53 nested delimiter rebalance cascades banned-boundary cancellation",
                casOk==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text=="**~~helrld~~**",
                "out="+casOk+" text=["+ed.Document.Text+"]");

            // #3b: Fence-pair Cut (FenceSelectionDelete).
            ed.Text=fenced;Pump();
            int fStart=ed.Document.GetLineByNumber(2).Offset;
            int fEnd=ed.Document.GetLineByNumber(3).Offset+2;
            ed.Select(fStart,fEnd-fStart);Pump();
            allowWrite=false;captured=null;
            MarkdownLivePreview.GuardOutcome fenceFail=sess.TryGuardedReplace(fStart,fEnd-fStart,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool fenceKept=fenceFail==MarkdownLivePreview.GuardOutcome.Refused&&ed.Document.Text==fenced&&
                ed.SelectionStart==fStart&&ed.SelectionLength==fEnd-fStart&&captured!=null;
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome fenceOk=sess.TryGuardedReplace(fStart,fEnd-fStart,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool fenceCut=fenceOk==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text.IndexOf("```",StringComparison.Ordinal)<0&&
                ed.Document.Text.IndexOf("de",StringComparison.Ordinal)>=0&&captured!=null;
            Check(ref all,report,"r12c-4 fence-pair Cut keeps text on clipboard failure and removes pair on success",
                fenceKept&&fenceCut,
                "failOut="+fenceFail+" kept="+fenceKept+" okOut="+fenceOk+" text=["+ed.Document.Text.Replace('\n','|')+"]");

            // #3c: Multi-cell table Cut (ReplaceMultiCell / ClearTableSelectionCells).
            ed.Text=tbl;Pump();
            int t1=ed.Document.Text.IndexOf("1",StringComparison.Ordinal);
            int t2=ed.Document.Text.IndexOf("2",StringComparison.Ordinal)+1;
            ed.Select(t1,t2-t1);Pump();
            allowWrite=false;captured=null;
            MarkdownLivePreview.GuardOutcome tblFail=sess.TryGuardedReplace(t1,t2-t1,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool tblKept=tblFail==MarkdownLivePreview.GuardOutcome.Refused&&ed.Document.Text==tbl&&captured!=null;
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome tblOk=sess.TryGuardedReplace(t1,t2-t1,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            string tblRow3=ed.Document.GetText(ed.Document.GetLineByNumber(3));
            bool tblCut=tblOk==MarkdownLivePreview.GuardOutcome.Applied&&MarkdownLivePreview.SplitCells(tblRow3).Count==2&&
                tblRow3.IndexOf('1')<0&&tblRow3.IndexOf('2')<0&&captured!=null;
            Check(ref all,report,"r12c-5 multi-cell table Cut keeps text on clipboard failure and clears cells on success",
                tblKept&&tblCut,
                "failOut="+tblFail+" kept="+tblKept+" okOut="+tblOk+" row3=["+tblRow3+"]");

            // #3d: Plain-text selection Cut and empty-selection whole-line Cut.
            ed.Text="hello world\nsecond line";Pump();
            ed.Select(0,5);Pump();
            allowWrite=false;captured=null;
            MarkdownLivePreview.GuardOutcome plainFail=sess.TryGuardedReplace(0,5,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool plainKept=plainFail==MarkdownLivePreview.GuardOutcome.Refused&&ed.Document.Text=="hello world\nsecond line"&&
                ed.SelectionStart==0&&ed.SelectionLength==5&&captured!=null;
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome plainOk=sess.TryGuardedReplace(0,5,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            bool plainCut=plainOk==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text==" world\nsecond line"&&captured!=null;
            bool lineOk=true;
            if(ed.Options!=null&&ed.Options.CutCopyWholeLine){
                ed.Select(0,0);Pump();
                allowWrite=false;captured=null;
                MarkdownLivePreview.GuardOutcome wlFail=sess.TryGuardedReplace(0,0,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
                bool wlKept=wlFail==MarkdownLivePreview.GuardOutcome.Refused&&ed.Document.Text==" world\nsecond line"&&captured!=null;
                allowWrite=true;captured=null;
                MarkdownLivePreview.GuardOutcome wlCut=sess.TryGuardedReplace(0,0,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
                lineOk=wlKept&&wlCut==MarkdownLivePreview.GuardOutcome.Applied&&ed.Document.Text=="second line"&&captured!=null;
            }
            Check(ref all,report,"r12c-6 plain selection and whole-line Cut refuse deletion on clipboard failure and cut on success",
                plainKept&&plainCut&&lineOk,
                "plainFail="+plainFail+" plainOk="+plainOk+" lineOk="+lineOk+" text=["+ed.Document.Text.Replace('\n','|')+"]");

            // #3e: Mixed CR+LF whole-table Cut/Delete refused by StructureGate JoinsNewline before clipboard write.
            string mixedTbl="intro\r| A | B |\n| - | - |\n| 1 | 2 |\n\nafter";
            ed.Text=mixedTbl;Pump();
            int mtStart=6,mtLen=30;
            ed.Select(mtStart,mtLen);Pump();
            allowWrite=true;captured=null;
            MarkdownLivePreview.GuardOutcome mtCut=sess.TryGuardedReplace(mtStart,mtLen,string.Empty,MarkdownLivePreview.EditOrigin.Cut);Pump();
            MarkdownLivePreview.GuardOutcome mtDel=sess.TryGuardedReplace(mtStart,mtLen,string.Empty,MarkdownLivePreview.EditOrigin.Delete);Pump();
            Check(ref all,report,"w290-structure-gate-joins-newline-table-cut-and-delete",
                mtCut==MarkdownLivePreview.GuardOutcome.Refused&&mtDel==MarkdownLivePreview.GuardOutcome.Refused&&
                ed.Document.Text==mixedTbl&&captured==null,
                "cut="+mtCut+" del="+mtDel+" clip="+(captured!=null)+" text=["+ed.Document.Text.Replace("\r","\\r").Replace("\n","\\n")+"]");

            // #3f: Shift+Enter over line-2 col-0 selection in CR file must not be falsely refused.
            ed.Text="hello\rworld";Pump();
            ed.Select(6,5);Pump();
            MarkdownLivePreview.GuardOutcome crShiftEnter=sess.TryGuardedReplace(6,5,"\n",MarkdownLivePreview.EditOrigin.Typing);Pump();
            Check(ref all,report,"w290-shift-enter-cr-selection-not-refused",
                crShiftEnter==MarkdownLivePreview.GuardOutcome.PassThrough,
                "out="+crShiftEnter);

            // #3g: Mixed CR+LF block placement paste at LF line start after bare CR succeeds via normalized gate.
            ed.Text="A\rB\nC";Pump();
            CommandResult mixedPaste=MainWindow.PlanContainerPaste(ed.Document,sess,2,0,"\r\nnew\r\n","\r\n",true,true,false);
            string mixedAfter=null;
            if(mixedPaste!=null&&mixedPaste.Edits.Count>0){
                var parts=MainWindow.PrepareCommandParts(ed.Document,mixedPaste);
                var copy=new ICSharpCode.AvalonEdit.Document.TextDocument(ed.Document.Text);
                for(int p=0;p<parts.Count;p++)copy.Replace(parts[p].At,parts[p].Removed.Length,parts[p].Inserted);
                mixedAfter=copy.Text;
            }
            Check(ref all,report,"w290-mixed-eol-block-placement-paste",
                mixedPaste!=null&&mixedPaste.Edits.Count>0&&mixedAfter=="A\n\nnew\nB\nC",
                "edits="+(mixedPaste==null?-1:mixedPaste.Edits.Count)+" after=["+(mixedAfter==null?"null":mixedAfter.Replace("\r","\\r").Replace("\n","\\n"))+"]");

            // #3h: Mixed CR+LF multiline selection plain paste passes through PlacementKeepsShape normalized gate.
            ed.Text="A\rB\nC\nD";Pump();
            CommandResult mixedSelPaste=MainWindow.PlanContainerPaste(ed.Document,sess,2,3,"\nnew","\n",true,true,false);
            string mixedSelAfter=null;
            if(mixedSelPaste!=null&&mixedSelPaste.Edits.Count>0){
                var parts=MainWindow.PrepareCommandParts(ed.Document,mixedSelPaste);
                var copy=new ICSharpCode.AvalonEdit.Document.TextDocument(ed.Document.Text);
                for(int p=0;p<parts.Count;p++)copy.Replace(parts[p].At,parts[p].Removed.Length,parts[p].Inserted);
                mixedSelAfter=copy.Text;
            }
            Check(ref all,report,"w290-mixed-eol-selection-plain-paste",
                mixedSelPaste!=null&&mixedSelPaste.Edits.Count>0&&mixedSelAfter=="A\n\nnew\nD",
                "edits="+(mixedSelPaste==null?-1:mixedSelPaste.Edits.Count)+" after=["+(mixedSelAfter==null?"null":mixedSelAfter.Replace("\r","\\r").Replace("\n","\\n"))+"]");
        }finally{
            MainWindow.CutClipboardWriterHook=prevHook;
        }
    }
    // Opus round-6 #2 and #3:
    // #2: Live-view Backspace on the empty line of an empty fenced code block deletes only one line
    //     break as raw text (never orphans the opener by deleting the closer); Basic view keeps its
    //     fence-pair removal rule.
    // #3: Basic-view empty-selection whole-line Cut on a table header whose delimiter row is hidden
    //     is refused without writing to the clipboard (via CutClipboardWriterHook); Live view stays raw.
    static void VerifyFix292InlineCases(ref bool all,StringBuilder report,MainWindow win){
        // F17: joining ordered list item with inline code/italic continuation rebalances markers and keeps renumbering + undo.
        string codeDoc="1. `code`\n`code`\n3. next";
        ResetWindow(win,codeDoc,true,false,false);
        SourceEditor ed=SourceOf(win);
        ed.Select(ed.Document.GetLineByNumber(1).EndOffset,0);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,ed.TextArea);Pump();
        string codeAfter=ed.Document.Text;
        int codeUndo=UndoSteps(win,codeDoc);
        Check(ref all,report,"F17 basic Delete joins ordered item with inline code without exposing markers",
            codeAfter=="1. `codecode`\n2. next"&&codeUndo==1,
            "after=["+Shown(codeAfter)+"] undoSteps="+codeUndo+" undo=["+Shown(ed.Document.Text)+"]");

        string italicDoc="1. *a*\n*b*\n3. next";
        ResetWindow(win,italicDoc,true,false,false);
        ed=SourceOf(win);
        ed.Select(ed.Document.GetLineByNumber(2).Offset,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
        string italicAfter=ed.Document.Text;
        int italicUndo=UndoSteps(win,italicDoc);
        Check(ref all,report,"F17 basic Backspace joins ordered item with italic without exposing markers",
            italicAfter=="1. *ab*\n2. next"&&italicUndo==1,
            "after=["+Shown(italicAfter)+"] undoSteps="+italicUndo+" undo=["+Shown(ed.Document.Text)+"]");

        // 6a: multi-cell ReplaceMultiCell with newline serialized to <br> breaks outside inline code.
        string tbl="| `ab` | cd |\n| --- | --- |\n| 1 | 2 |";
        ResetWindow(win,tbl,true,false,false);
        ed=SourceOf(win);
        var sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        int cStart=ed.Document.Text.IndexOf("b",StringComparison.Ordinal);
        int cEnd=ed.Document.Text.IndexOf("c",StringComparison.Ordinal)+1;
        ed.Select(cStart,cEnd-cStart);Pump();
        int multiOut=sess==null?-1:sess.ReplaceMultiCell("x\ny",false,true);Pump();
        string row1=ed.Document.GetText(ed.Document.GetLineByNumber(1));
        int brIdx=row1.IndexOf("<br>",StringComparison.Ordinal);
        int ticksBefore=0;
        for(int i=0;i<brIdx;i++)if(row1[i]=='`')ticksBefore++;
        Check(ref all,report,"6a multi-cell paste with <br> breaks outside inline code",
            multiOut>=0&&brIdx>=0&&ticksBefore%2==0,
            "out="+multiOut+" row1=["+Shown(row1)+"] ticksBefore="+ticksBefore);

        // 6b: InlineEnter on ~~10|~20~~ must not form a ~~~ tilde fence.
        string strikeDoc="~~10~20~~";
        ResetWindow(win,strikeDoc,true,false,false);
        ed=SourceOf(win);
        sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        ed.Select(4,0);Pump();
        var enterStrike=typeof(MainWindow).GetMethod("PlanSourceEnter",Members).Invoke(win,new object[]{true}) as CommandResult;
        if(enterStrike!=null&&enterStrike.Edits.Count>0){
            ed.Document.BeginUpdate();
            try{foreach(SourceEdit edit in enterStrike.Edits)ed.Document.Replace(edit.Offset,edit.Length,edit.Text);}
            finally{ed.Document.EndUpdate();}
            ed.Select(enterStrike.SelectionStart,0);
        }
        Pump();
        string sLine1=ed.Document.LineCount>=1?ed.Document.GetText(ed.Document.GetLineByNumber(1)):"";
        string sLine2=ed.Document.LineCount>=2?ed.Document.GetText(ed.Document.GetLineByNumber(2)):"";
        bool notFence=ed.Document.LineCount==2&&!sLine2.StartsWith("~~~",StringComparison.Ordinal)&&sess!=null&&!sess.Info(ed.Document.GetLineByNumber(2)).FenceLine;
        Check(ref all,report,"6b InlineEnter on ~~10|~20~~ escapes leading tilde instead of creating fence",
            notFence&&sLine1=="~~10~~"&&sLine2=="~~\\~20~~",
            "l1=["+Shown(sLine1)+"] l2=["+Shown(sLine2)+"]");

        // 6c: Enter across bold text into next list item balances closing marker on first line.
        string listBold="- **abcdef**\n- ghi";
        ResetWindow(win,listBold,true,false,false);
        ed=SourceOf(win);
        int bStart=ed.Document.Text.IndexOf("d",StringComparison.Ordinal);
        int bEnd=ed.Document.Text.IndexOf("g",StringComparison.Ordinal);
        ed.Select(bStart,bEnd-bStart);Pump();
        var enterList=typeof(MainWindow).GetMethod("PlanSourceEnter",Members).Invoke(win,new object[]{true}) as CommandResult;
        if(enterList!=null&&enterList.Edits.Count>0){
            ed.Document.BeginUpdate();
            try{foreach(SourceEdit edit in enterList.Edits)ed.Document.Replace(edit.Offset,edit.Length,edit.Text);}
            finally{ed.Document.EndUpdate();}
            ed.Select(enterList.SelectionStart,0);
        }
        Pump();
        string lLine1=ed.Document.LineCount>=1?ed.Document.GetText(ed.Document.GetLineByNumber(1)):"";
        bool balancedList=lLine1=="- **abc**";
        int listUndo=UndoSteps(win,listBold);
        Check(ref all,report,"6c Enter across bold into next list item closes bold marker on first line",
            balancedList&&listUndo==1,
            "l1=["+Shown(lLine1)+"] undoSteps="+listUndo+" undo=["+Shown(ed.Document.Text)+"]");

        string paraBold="**abcdef**\n- ghi";
        ResetWindow(win,paraBold,true,false,false);
        ed=SourceOf(win);
        bStart=ed.Document.Text.IndexOf("d",StringComparison.Ordinal);
        bEnd=ed.Document.Text.IndexOf("g",StringComparison.Ordinal);
        ed.Select(bStart,bEnd-bStart);Pump();
        var enterPara=typeof(MainWindow).GetMethod("PlanSourceEnter",Members).Invoke(win,new object[]{true}) as CommandResult;
        if(enterPara!=null&&enterPara.Edits.Count>0){
            ed.Document.BeginUpdate();
            try{foreach(SourceEdit edit in enterPara.Edits)ed.Document.Replace(edit.Offset,edit.Length,edit.Text);}
            finally{ed.Document.EndUpdate();}
            ed.Select(enterPara.SelectionStart,0);
        }
        Pump();
        string pLine1=ed.Document.LineCount>=1?ed.Document.GetText(ed.Document.GetLineByNumber(1)):"";
        Check(ref all,report,"6c Enter across bold paragraph into list item closes bold marker on first line",
            pLine1=="**abc**",
            "l1=["+Shown(pLine1)+"] text=["+Shown(ed.Document.Text)+"]");
    }
    static void VerifyOpusR6Cases(ref bool all,StringBuilder report,MainWindow win){
        // #2a: Live view (HideMarkers = false) keeps closing fence and leaves trailing prose outside code.
        string emptyFence="hello\n```python\n\n```\nafter";
        ResetWindow(win,emptyFence,true,true,false);
        SourceEditor ed=SourceOf(win);
        var sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        ed.Select(ed.Document.GetLineByNumber(3).Offset,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
        int afterIdx=ed.Document.Text.IndexOf("after",StringComparison.Ordinal);
        bool afterPlain=sess!=null&&afterIdx>=0&&!sess.InCode(afterIdx);
        Check(ref all,report,"opusr6-1 live empty code-block Backspace deletes one newline and keeps closing fence",
            sess!=null&&!sess.Options.HideMarkers&&ed.Document.Text=="hello\n```python\n```\nafter"&&ed.CaretOffset==15&&afterPlain,
            "text=["+ed.Document.Text.Replace('\n','|')+"] caret="+ed.CaretOffset+" afterPlain="+afterPlain);

        // #2b: Basic view (HideMarkers = true) keeps pair removal on the same empty code block.
        ResetWindow(win,emptyFence,true,false,false);
        ed=SourceOf(win);
        sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        ed.Select(ed.Document.GetLineByNumber(3).Offset,0);Pump();
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,ed.TextArea);Pump();
        int basicAfterIdx=ed.Document.Text.IndexOf("after",StringComparison.Ordinal);
        bool basicAfterPlain=sess!=null&&basicAfterIdx>=0&&!sess.InCode(basicAfterIdx);
        Check(ref all,report,"opusr6-2 basic empty code-block Backspace still removes both fences",
            sess!=null&&sess.Options.HideMarkers&&ed.Document.Text=="hello\n\nafter"&&ed.Document.Text.IndexOf("```",StringComparison.Ordinal)<0&&basicAfterPlain,
            "text=["+ed.Document.Text.Replace('\n','|')+"] caret="+ed.CaretOffset+" afterPlain="+basicAfterPlain);

        // #3a: Basic view whole-line Cut on table header with hidden delimiter is refused without clipboard write.
        string tbl="| a | b |\n| --- | --- |\n| 1 | 2 |";
        ResetWindow(win,tbl,true,false,false);
        ed=SourceOf(win);
        sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
        Func<DataObject,bool> prevHook=MainWindow.CutClipboardWriterHook;
        bool wrote=false;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){wrote=true;return true;};
        try{
            ed.Select(2,0);Pump();
            System.Windows.Input.ApplicationCommands.Cut.Execute(null,ed.TextArea);Pump();
            MarkdownLivePreview.GuardOutcome directBasic=sess==null
                ?MarkdownLivePreview.GuardOutcome.PassThrough
                :sess.TryGuardedReplace(2,0,string.Empty,MarkdownLivePreview.EditOrigin.Cut);
            bool basicRefused=sess!=null&&sess.Options.HideMarkers&&
                (ed.Options==null||!ed.Options.CutCopyWholeLine||directBasic==MarkdownLivePreview.GuardOutcome.Refused)&&
                !wrote&&ed.Document.Text==tbl;
            Check(ref all,report,"opusr6-3 basic whole-line Cut on table header is refused without clipboard write",
                basicRefused,
                "direct="+directBasic+" wrote="+wrote+" text=["+ed.Document.Text.Replace('\n','|')+"]");

            // #3b: Live view whole-line Cut on a table header is refused like Basic (R4-09: the
            // delimiter row would be stranded); RangeSplitsTableHeader is the one rule for both.
            ResetWindow(win,tbl,true,true,false);
            ed=SourceOf(win);
            sess=FieldOf(win,"livePreview") as MarkdownLivePreview.Session;
            wrote=false;
            bool liveWholeLineOk=true;
            if(ed.Options!=null&&ed.Options.CutCopyWholeLine){
                ed.Select(2,0);Pump();
                System.Windows.Input.ApplicationCommands.Cut.Execute(null,ed.TextArea);Pump();
                liveWholeLineOk=sess!=null&&!sess.Options.HideMarkers&&!wrote&&ed.Document.Text==tbl;
            }
            Check(ref all,report,"opusr6-4 live whole-line Cut on table header is refused without clipboard write",
                liveWholeLineOk,
                "wrote="+wrote+" text=["+ed.Document.Text.Replace('\n','|')+"]");
        }finally{
            MainWindow.CutClipboardWriterHook=prevHook;
        }
    }
    static void VerifyRectangleBackspace(ref bool all,StringBuilder report,MainWindow win){
        foreach(bool raw in new[]{true,false}){
            string doc=raw?"abcdX\n\n":"abcd\n\n";
            ResetWindow(win,doc,true,true,raw);
            var area=SourceOf(win).TextArea;
            area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(1,5);Pump();
            ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);Pump();
            ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);Pump();
            var initialBox=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            int prevEndCol=initialBox==null?-1:initialBox.EndPosition.VisualColumn;
            string initInfo=initialBox==null?"null":(initialBox.StartPosition+"->"+initialBox.EndPosition+" len="+initialBox.Length);
            string[] expected=raw?new[]{"abcX\n\n","abX\n\n"}:new[]{"abc\n\n","ab\n\n"};
            for(int step=0;step<expected.Length;step++){
                System.Windows.Documents.EditingCommands.Backspace.Execute(null,area);Pump();
                var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
                int curEndCol=box==null?-1:box.EndPosition.VisualColumn;
                Check(ref all,report,"P2-11 rectangle Backspace deletes leftward without virtual-space jump raw="+raw+" step="+(step+1),
                    area.Document.Text==expected[step]&&box!=null&&box.Length==0&&
                    box.StartPosition.Line==1&&box.EndPosition.Line==3&&
                    box.StartPosition.Column==4-step&&curEndCol>=0&&curEndCol<=prevEndCol&&
                    area.Caret.Position.VisualColumn==curEndCol,
                    "init="+initInfo+" caret="+area.Caret.Position+" prevEndCol="+prevEndCol+" curEndCol="+curEndCol+" text=["+area.Document.Text.Replace('\n','|')+"]");
                prevEndCol=curEndCol;
            }
        }
    }
    static void VerifyWave7bLiveRectangleFlow(ref bool all,StringBuilder report,MainWindow win){
        foreach(bool reverse in new[]{false,true}){
            string label="W7b live FillElement rectangle flow reverse="+reverse;
            ResetWindow(win,"abcd\n\nefgh",true,true,false);
            var area=SourceOf(win).TextArea;
            area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(reverse?3:1,5);Pump();
            var stepCmd=reverse?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;
            stepCmd.Execute(null,area);Pump();
            stepCmd.Execute(null,area);Pump();
            System.Windows.Documents.EditingCommands.Backspace.Execute(null,area);Pump();
            var afterBkspBox=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            bool bkspOk=area.Document.Text=="abc\n\nefg"&&afterBkspBox!=null&&afterBkspBox.Length==0&&
                afterBkspBox.StartPosition.Line==(reverse?3:1)&&afterBkspBox.EndPosition.Line==(reverse?1:3);
            Check(ref all,report,label+" backspace",bkspOk,"text=["+area.Document.Text.Replace('\n','|')+"] box="+(afterBkspBox==null?"null":(afterBkspBox.StartPosition+"->"+afterBkspBox.EndPosition)));

            area.PerformTextInput("X");Pump();
            var afterTypeBox=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            string[] typedLines=area.Document.Text.Split('\n');
            bool typeOk=typedLines.Length==3&&typedLines[0]=="abcX"&&typedLines[2]=="efgX"&&typedLines[1].EndsWith("X",StringComparison.Ordinal)&&typedLines[1].Length>=2&&
                afterTypeBox!=null&&afterTypeBox.Length==0&&afterTypeBox.StartPosition.Line==(reverse?3:1)&&afterTypeBox.EndPosition.Line==(reverse?1:3);
            Check(ref all,report,label+" type",typeOk,"text=["+area.Document.Text.Replace('\n','|')+"] box="+(afterTypeBox==null?"null":(afterTypeBox.StartPosition+"->"+afterTypeBox.EndPosition)));

            string beforeTab=area.Document.Text;
            bool tabHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{false});Pump();
            var afterTabBox=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            bool tabOk=tabHandled&&area.Document.Text!=beforeTab&&afterTabBox!=null&&afterTabBox.Length==0&&
                afterTabBox.StartPosition.Line==(reverse?3:1)&&afterTabBox.EndPosition.Line==(reverse?1:3);
            Check(ref all,report,label+" tab",tabOk,"handled="+tabHandled+" text=["+area.Document.Text.Replace('\n','|')+"] box="+(afterTabBox==null?"null":(afterTabBox.StartPosition+"->"+afterTabBox.EndPosition)));

            bool shiftHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{true});Pump();
            var afterShiftBox=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            bool shiftOk=shiftHandled&&afterShiftBox!=null&&afterShiftBox.StartPosition.Line==(reverse?3:1)&&afterShiftBox.EndPosition.Line==(reverse?1:3);
            Check(ref all,report,label+" shift-tab",shiftOk,"handled="+shiftHandled+" text=["+area.Document.Text.Replace('\n','|')+"] box="+(afterShiftBox==null?"null":(afterShiftBox.StartPosition+"->"+afterShiftBox.EndPosition)));

            bool pasted=(bool)typeof(MainWindow).GetMethod("PasteRowsIntoRectangle",Members).Invoke(win,new object[]{new[]{"P","Q","R"},false});Pump();
            string[] pastedLines=area.Document.Text.Split('\n');
            bool pasteOk=pasted&&pastedLines.Length==3&&pastedLines[0].Contains("P")&&pastedLines[1].Contains("Q")&&pastedLines[2].Contains("R");
            Check(ref all,report,label+" multiline-paste",pasteOk,"pasted="+pasted+" text=["+area.Document.Text.Replace('\n','|')+"]");
        }
    }
    static void VerifyWave8RectangleAnchors(ref bool all,StringBuilder report,MainWindow win){
        ResetWindow(win,"abcdefgh\nabcdefgh\nabcdefgh",true,false,true);
        var area=SourceOf(win).TextArea;Pump();
        var view=area.TextView;
        double x2=RectangleSelectionHelper.CornerX(view,new ICSharpCode.AvalonEdit.TextViewPosition(1,3));
        double x6=RectangleSelectionHelper.CornerX(view,new ICSharpCode.AvalonEdit.TextViewPosition(1,7));
        var up=RectangleSelectionHelper.BuildAnchoredRectangle(area,3,1,x2,x6,null);
        Check(ref all,report,"B04 bottom-to-top box keeps start X at the start corner",
            up.StartPosition.Line==3&&up.StartPosition.Column==3&&up.EndPosition.Line==1&&up.EndPosition.Column==7,
            "box="+up.StartPosition+"->"+up.EndPosition);

        var editor=SourceOf(win);bool oldWrap=editor.WordWrap;
        var words=new StringBuilder();for(int i=0;i<80;i++)words.Append("word ");
        string longLine=words.ToString();
        ResetWindow(win,longLine+"\n"+longLine+"\n"+longLine,true,true,false);
        editor=SourceOf(win);area=editor.TextArea;view=area.TextView;
        editor.WordWrap=true;Pump();view.UpdateLayout();
        try{
            var firstVisual=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(1));
            if(firstVisual.TextLines.Count<2){
                Check(ref all,report,"B04 wrapped-row probe setup wraps the line",false,"rows="+firstVisual.TextLines.Count);
                return;
            }
            var row1=firstVisual.TextLines[1];
            double x=firstVisual.GetTextLineVisualXPosition(row1,firstVisual.GetTextLineVisualStartColumn(row1)+10);
            var references=new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>();
            for(int line=1;line<=3;line++){
                var visual=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(line));
                int column=visual.GetTextLineVisualStartColumn(visual.TextLines[1])+10;
                references[line]=new ICSharpCode.AvalonEdit.TextViewPosition(area.Document.GetLocation(visual.FirstDocumentLine.Offset+visual.GetRelativeOffset(column)),column);
            }
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,1,3,x,x,references);
            area.Selection=box;area.Caret.Position=box.EndPosition;Pump();
            Check(ref all,report,"B04 wrapped-row zero-width box starts on the continuation row",WrappedRowsAre(area,1),RowInfo(area));
            area.PerformTextInput("X");Pump();
            Check(ref all,report,"B04 wrapped-row zero-width box keeps its row after typing",WrappedRowsAre(area,1),RowInfo(area));
            ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter.Execute(null,area);Pump();
            Check(ref all,report,"B04 wrapped-row box keeps its row after Alt+Shift+Right",WrappedRowsAre(area,1),RowInfo(area));
            ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByCharacter.Execute(null,area);Pump();
            bool tabHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{false});Pump();
            Check(ref all,report,"B04 wrapped-row zero-width box keeps its row after Tab",tabHandled&&WrappedRowsAre(area,1),"handled="+tabHandled+" "+RowInfo(area));
        }finally{editor.WordWrap=oldWrap;Pump();}
    }
    static void VerifyRectangleExactRows(ref bool all,StringBuilder report,MainWindow win){
        foreach(bool reverse in new[]{false,true}){
            const string row0Src="\t12345",row1Src="    12345";
            ResetWindow(win,row0Src+"\n"+row1Src,true,true,false);
            var editor=SourceOf(win);var area=editor.TextArea;Pump();
            double x=RectangleSelectionHelper.CornerX(area.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,2));
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,reverse?2:1,reverse?1:2,x,x,null);
            area.Selection=box;area.Caret.Position=box.EndPosition;Pump();
            var initSlices=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(box.Segments);
            int col0=initSlices.Count>=2?initSlices[0].StartOffset-area.Document.GetLineByNumber(1).Offset:-1;
            int col1=initSlices.Count>=2?initSlices[1].StartOffset-area.Document.GetLineByNumber(2).Offset:-1;
            area.PerformTextInput("a");Pump();
            area.PerformTextInput("b");Pump();
            area.PerformTextInput("c");Pump();
            string exp0=col0>=0?row0Src.Insert(col0,"abc"):"",exp1=col1>=0?row1Src.Insert(col1,"abc"):"";
            Check(ref all,report,"Mixed tab/space zero-width box types forward on every row reverse="+reverse,
                col0==1&&col1>=1&&area.Document.Text==exp0+"\n"+exp1,"text=["+area.Document.Text.Replace("\t","\\t").Replace('\n','|')+"] "+RowInfo(area));
            bool tabHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{false});Pump();
            area.PerformTextInput("d");Pump();
            string[] lines=area.Document.Text.Split('\n');
            string pre0=col0>=0?row0Src.Substring(0,col0)+"abc":"",suf0=col0>=0?"d"+row0Src.Substring(col0):"";
            string pre1=col1>=0?row1Src.Substring(0,col1)+"abc":"",suf1=col1>=0?"d"+row1Src.Substring(col1):"";
            Check(ref all,report,"Mixed tab/space zero-width box keeps order after Tab reverse="+reverse,
                tabHandled&&lines.Length==2&&lines[0].StartsWith(pre0,StringComparison.Ordinal)&&lines[0].EndsWith(suf0,StringComparison.Ordinal)&&
                lines[1].StartsWith(pre1,StringComparison.Ordinal)&&lines[1].EndsWith(suf1,StringComparison.Ordinal),
                "text=["+area.Document.Text.Replace("\t","\\t").Replace('\n','|')+"] "+RowInfo(area));
        }

        var words=new StringBuilder();for(int i=0;i<80;i++)words.Append("word ");
        string longLine=words.ToString();
        ResetWindow(win,longLine+"\n"+longLine+"\n"+longLine,true,true,false);
        var wrapEditor=SourceOf(win);bool oldWrap=wrapEditor.WordWrap;
        var warea=wrapEditor.TextArea;var view=warea.TextView;
        wrapEditor.WordWrap=true;Pump();view.UpdateLayout();
        try{
            var firstVisual=view.GetOrConstructVisualLine(warea.Document.GetLineByNumber(1));
            if(firstVisual.TextLines.Count<2){Check(ref all,report,"Wrapped Alt+drag setup wraps the line",false,"rows="+firstVisual.TextLines.Count);return;}
            foreach(bool up in new[]{false,true}){
                int startLine=up?3:1,endLine=up?1:3;
                var startVisual=view.GetOrConstructVisualLine(warea.Document.GetLineByNumber(startLine));
                var row1=startVisual.TextLines[1];
                int column=startVisual.GetTextLineVisualStartColumn(row1)+10;
                double x=startVisual.GetTextLineVisualXPosition(row1,column);
                var references=new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>();
                references[startLine]=new ICSharpCode.AvalonEdit.TextViewPosition(warea.Document.GetLocation(startVisual.FirstDocumentLine.Offset+startVisual.GetRelativeOffset(column)),column);
                var click=RectangleSelectionHelper.BuildAnchoredRectangle(warea,startLine,startLine,x,x,references);
                warea.Selection=click;warea.Caret.Position=click.EndPosition;Pump();
                double anchorX;Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> anchorRows;
                bool anchored=RectangleSelectionHelper.TryGetStartAnchor(warea,click,out anchorX,out anchorRows);
                var endVisual=view.GetOrConstructVisualLine(warea.Document.GetLineByNumber(endLine));
                double y=endVisual.GetTextLineVisualYPosition(endVisual.TextLines[1],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
                ICSharpCode.AvalonEdit.TextViewPosition hit;
                bool hitOk=RectangleSelectionHelper.TryHitPointerPosition(warea,x,y,out hit)&&hit.Line==endLine;
                RectangleSelectionHelper.NormalizeBoxAfterMouse(warea,anchorX,x,y,anchorRows,startLine);Pump();
                var after=warea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
                Check(ref all,report,"Wrapped Alt+drag keeps the continuation-row anchor up="+up,
                    anchored&&hitOk&&after!=null&&after.StartPosition.Line==startLine&&after.EndPosition.Line==endLine&&WrappedEndpointsAre(warea,1,3),
                    "anchored="+anchored+" hit="+hit+" "+RowInfo(warea));
                Check(ref all,report,"W4 wrapped Alt+drag keeps the middle line on the continuation row up="+up,
                    anchored&&hitOk&&after!=null&&WrappedRowsAre(warea,1,3),RowInfo(warea));
                warea.Selection=click;warea.Caret.Position=click.EndPosition;Pump();
                double ySame=startVisual.GetTextLineVisualYPosition(row1,ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
                RectangleSelectionHelper.NormalizeBoxAfterMouse(warea,anchorX,x+view.WideSpaceWidth*3,ySame,anchorRows,startLine);Pump();
                after=warea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
                Check(ref all,report,"Wrapped Alt+drag on the same line keeps the clicked row up="+up,
                    after!=null&&after.StartPosition.Line==startLine&&after.EndPosition.Line==startLine&&WrappedRowsAre(warea,1,1),RowInfo(warea));
            }
        }finally{wrapEditor.WordWrap=oldWrap;Pump();}
    }
    static bool CanUndo(MainWindow win){
        var history=typeof(MainWindow).GetProperty("History",Members).GetValue(win,null) as DocumentHistory;
        return history!=null&&history.CanUndo;
    }
    static void VerifyR3Rectangle(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        foreach(MainWindow win in new[]{md,txt}){
            string label=" txt="+(win==txt);
            const string seam="a\r \nb";
            ResetWindow(win,seam,true,true,false);
            var area=SourceOf(win).TextArea;Pump();
            if(area.Document.Text!=seam||area.Document.LineCount!=3){Check(ref all,report,"R3b Shift+Tab seam setup"+label,false,"text=["+area.Document.Text+"]");continue;}
            double x=RectangleSelectionHelper.CornerX(area.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,2));
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,1,3,x,x,null);
            area.Selection=box;area.Caret.Position=box.EndPosition;Pump();
            bool undoBefore=CanUndo(win);
            bool handled=false;string error="";
            try{handled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{true});Pump();}
            catch(Exception ex){error=(ex.InnerException??ex).GetType().Name;}
            var after=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            Check(ref all,report,"R3b rectangle Shift+Tab that would join a lone CR to LF is refused"+label,
                error.Length==0&&handled&&area.Document.Text==seam&&area.Document.LineCount==3&&CanUndo(win)==undoBefore&&
                after!=null&&after.StartPosition.Line==1&&after.EndPosition.Line==3&&after.Length==0,
                "error="+error+" handled="+handled+" text=["+area.Document.Text.Replace("\r","\\r").Replace("\n","\\n")+"] "+RowInfo(area));
        }

        ResetWindow(txt,"ab\ncd\nef",true,true,false);
        var tarea=SourceOf(txt).TextArea;Pump();
        tarea.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(tarea,new ICSharpCode.AvalonEdit.TextViewPosition(1,2),new ICSharpCode.AvalonEdit.TextViewPosition(3,2));Pump();
        tarea.PerformTextInput("\n");Pump();
        Check(ref all,report,"R3a TXT rectangle Enter still adds a line","a\nb\ncd\nef"==tarea.Document.Text,"text=["+tarea.Document.Text.Replace('\n','|')+"]");

        var words=new StringBuilder();for(int i=0;i<80;i++)words.Append("word ");
        string longLine=words.ToString();
        var editor=SourceOf(txt);bool oldWrap=editor.WordWrap;
        ResetWindow(txt,longLine+"\n"+longLine+"\n"+longLine,true,true,false);
        editor=SourceOf(txt);tarea=editor.TextArea;var view=tarea.TextView;
        editor.WordWrap=true;Pump();view.UpdateLayout();
        try{
            var firstVisual=view.GetOrConstructVisualLine(tarea.Document.GetLineByNumber(1));
            if(firstVisual.TextLines.Count<2){Check(ref all,report,"R3a TXT wrapped-row setup",false,"rows="+firstVisual.TextLines.Count);}
            else{
                var references=new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>();
                for(int line=1;line<=3;line++){
                    var visual=view.GetOrConstructVisualLine(tarea.Document.GetLineByNumber(line));
                    references[line]=new ICSharpCode.AvalonEdit.TextViewPosition(tarea.Document.GetLocation(visual.FirstDocumentLine.Offset),0);
                }
                var row0=firstVisual.TextLines[0];
                double x=firstVisual.GetTextLineVisualXPosition(row0,10);
                var box=RectangleSelectionHelper.BuildAnchoredRectangle(tarea,1,3,x,x,references);
                tarea.Selection=box;tarea.Caret.Position=box.EndPosition;Pump();
                bool tabHandled=false;bool moved=false;
                for(int i=0;i<40&&!moved;i++){
                    tabHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(txt,new object[]{false});Pump();
                    moved=WrappedRowsAre(tarea,1);
                }
                Check(ref all,report,"R3a TXT Tab moves the zero-width box to the continuation row",tabHandled&&moved,RowInfo(tarea));
                tarea.PerformTextInput("X");Pump();
                bool first=WrappedRowsAre(tarea,1);
                tarea.PerformTextInput("Y");Pump();
                Check(ref all,report,"R3a TXT rectangle typing twice keeps the continuation row",moved&&first&&WrappedRowsAre(tarea,1)&&tarea.Document.Text.Split('\n')[2].Contains("XY"),
                    "first="+first+" "+RowInfo(tarea));
            }
        }finally{editor.WordWrap=oldWrap;Pump();}

        ResetWindow(md,"short\n"+longLine+"\nshort",true,true,false);
        editor=SourceOf(md);var marea=editor.TextArea;view=marea.TextView;oldWrap=editor.WordWrap;
        editor.WordWrap=true;Pump();view.UpdateLayout();
        try{
            int rows=view.GetOrConstructVisualLine(marea.Document.GetLineByNumber(2)).TextLines.Count;
            if(rows<2){Check(ref all,report,"R3c wrapped-line box walk setup",false,"rows="+rows);return;}
            foreach(bool down in new[]{true,false}){
                marea.ClearSelection();
                marea.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(down?1:3,3);Pump();
                var command=down?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine;
                int target=down?3:1;bool reached=false;
                for(int i=0;i<rows+2&&!reached;i++){
                    command.Execute(null,marea);Pump();
                    reached=marea.Caret.Line==target;
                }
                Check(ref all,report,"R3c keyboard box extension walks through a wrapped line down="+down,
                    reached&&marea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection,"caret="+marea.Caret.Position+" rows="+rows+" "+RowInfo(marea));
            }
        }finally{editor.WordWrap=oldWrap;Pump();}
    }
    static void VerifyW4RectangleSlices(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        var words=new StringBuilder();for(int i=0;i<80;i++)words.Append("word ");
        string longLine=words.ToString();
        foreach(MainWindow win in new[]{md,txt}){
            string label=" txt="+(win==txt);
            ResetWindow(win,longLine+"\n"+longLine+"\n"+longLine,true,true,false);
            var editor=SourceOf(win);var area=editor.TextArea;var view=area.TextView;bool oldWrap=editor.WordWrap;
            editor.WordWrap=true;Pump();view.UpdateLayout();
            try{
                int rows=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(1)).TextLines.Count;
                if(rows<2){Check(ref all,report,"W4 wrapped box-down setup"+label,false,"rows="+rows);continue;}
                area.ClearSelection();
                area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(1,11);Pump();
                ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);Pump();
                string before=SliceRows(area);
                Check(ref all,report,"W4 Ctrl+Shift+Alt+Down on a wrapped line keeps row 0 and row 1"+label,before=="1:0 1:1",before+" "+RowInfo(area));
                area.PerformTextInput("Z");Pump();
                string first=area.Document.GetText(area.Document.GetLineByNumber(1));
                int typed=first.Split('Z').Length-1;
                string after=SliceRows(area);
                Check(ref all,report,"W4 typing in a two-row wrapped box edits both rows"+label,
                    before=="1:0 1:1"&&typed==2&&after=="1:0 1:1"&&area.Document.GetLineByNumber(2).Length==longLine.Length,
                    "typed="+typed+" rows="+after+" "+RowInfo(area));
            }finally{editor.WordWrap=oldWrap;Pump();}
        }

        const string shortRow="        abcdef\n  \n        abcdef";
        ResetWindow(txt,shortRow,true,true,false);
        var tarea=SourceOf(txt).TextArea;Pump();
        int oldIndent=tarea.Options.IndentationSize;
        tarea.Options.IndentationSize=4;Pump();
        try{
            double x8=RectangleSelectionHelper.CornerX(tarea.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,9));
            var vbox=RectangleSelectionHelper.BuildAnchoredRectangle(tarea,1,3,x8,x8,null);
            tarea.Selection=vbox;tarea.Caret.Position=vbox.EndPosition;Pump();
            var setupSlices=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(vbox.Segments);
            bool virtualSetup=setupSlices.Count==3&&setupSlices[1].StartOffset==tarea.Document.GetLineByNumber(2).EndOffset&&setupSlices[1].StartVisualColumn>2;
            bool shiftHandled=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(txt,new object[]{true});Pump();
            var shifted=tarea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            var shiftedSlices=shifted==null?new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>():new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(shifted.Segments);
            Check(ref all,report,"W4 zero-width Shift+Tab keeps a virtual-space row's trailing spaces and column",
                virtualSetup&&shiftHandled&&tarea.Document.Text=="    abcdef\n  \n    abcdef"&&shiftedSlices.Count==3&&
                shiftedSlices[0].StartVisualColumn==4&&shiftedSlices[1].StartVisualColumn>2,
                "setup="+virtualSetup+" handled="+shiftHandled+" text=["+tarea.Document.Text.Replace('\n','|')+"] "+RowInfo(tarea));
        }finally{tarea.Options.IndentationSize=oldIndent;Pump();}

        const string seam="A\rB\nC";
        ResetWindow(txt,seam,true,true,false);
        var cutEditor=SourceOf(txt);Pump();
        if(cutEditor.Document.Text!=seam){Check(ref all,report,"W4 TXT lone-CR cut setup",false,"text=["+cutEditor.Document.Text.Replace("\r","\\r").Replace("\n","\\n")+"]");return;}
        cutEditor.Select(2,1);Pump();
        bool undoBefore=CanUndo(txt);
        int writes=0;
        var writer=MainWindow.CutClipboardWriterHook;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){writes++;return true;};
        try{ApplicationCommands.Cut.Execute(null,cutEditor.TextArea);Pump();}
        finally{MainWindow.CutClipboardWriterHook=writer;}
        Check(ref all,report,"W4 TXT cut that would join a lone CR to LF is refused before the clipboard",
            writes==0&&cutEditor.Document.Text==seam&&CanUndo(txt)==undoBefore,
            "writes="+writes+" text=["+cutEditor.Document.Text.Replace("\r","\\r").Replace("\n","\\n")+"]");
    }
    static string SliceLines(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return "none";
        var text=new StringBuilder();
        foreach(var slice in box.Segments){
            int from=area.Document.GetLineByOffset(slice.StartOffset).LineNumber,to=area.Document.GetLineByOffset(slice.EndOffset).LineNumber;
            if(text.Length>0)text.Append(' ');
            text.Append(from);
            if(to!=from)text.Append('-').Append(to);
        }
        return text.ToString();
    }
    static string TypedInSlices(string source,List<int> offsets,string typed){
        for(int i=offsets.Count-1;i>=0;i--)source=source.Insert(offsets[i],typed);
        return source;
    }
    static List<int> SliceOffsets(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var offsets=new List<int>();
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box!=null)foreach(var slice in box.Segments)offsets.Add(slice.StartOffset);
        return offsets;
    }
    static int UndoSteps(MainWindow win,string original){
        int steps=0;
        while(steps<10&&SourceOf(win).Document.Text!=original&&CanUndo(win)){Call(win,"RestoreEditorHistory",false);Pump();steps++;}
        return SourceOf(win).Document.Text==original?steps:-1;
    }
    static void WalkBox(ICSharpCode.AvalonEdit.Editing.TextArea area,int from,int column,int to){
        area.ClearSelection();
        area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(from,column);Pump();
        var command=from<to?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine;
        for(int i=0;i<12&&area.Caret.Line!=to;i++){command.Execute(null,area);Pump();}
    }
    static bool FoldHeading(MainWindow win,int line){
        var editor=SourceOf(win);
        editor.Select(editor.Document.GetLineByNumber(line).EndOffset,0);Pump();
        bool folded=editor.RectangleEditSession!=null&&editor.RectangleEditSession.ToggleHeadingFoldAtCaret();Pump();
        return folded&&editor.RectangleEditSession.IsUserCollapsedLine(editor.Document.GetLineByNumber(line+1));
    }
    static void VerifyFoldedRectangle(ref bool all,StringBuilder report,MainWindow win){
        const string doc="aaaaaaaaaaaaaaaa\n# Headings long enough\nbody one is here\nbody two is here\n# Following heading\nbbbbbbbbbbbbbbbb";
        int plainUndo=0;
        foreach(bool folded in new[]{false,true})foreach(bool up in new[]{false,true}){
            string label="C5 box over a "+(folded?"folded":"open")+" heading up="+up;
            ResetWindow(win,doc,true,true,false);
            var editor=SourceOf(win);var area=editor.TextArea;
            if(folded&&!FoldHeading(win,2)){Check(ref all,report,label+" setup folds the heading",false,"text=["+area.Document.Text.Replace('\n','|')+"]");continue;}
            string rows=folded?"1 2 5 6":"1 2 3 4 5 6";
            WalkBox(area,up?6:1,7,up?1:6);
            var drawn=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            Check(ref all,report,label+" keyboard rows",SliceLines(area)==rows&&drawn!=null&&drawn.Length==0,SliceLines(area)+" "+RowInfo(area));
            var at=SliceOffsets(area);
            area.PerformTextInput("x");
            string afterFirst=area.Document.Text;
            area.PerformTextInput("y");Pump();
            Check(ref all,report,label+" two typed characters stay on the drawn rows",at.Count==(folded?4:6)&&afterFirst==TypedInSlices(doc,at,"x")&&area.Document.Text==TypedInSlices(doc,at,"xy")&&SliceLines(area)==rows,
                "first=["+afterFirst.Replace('\n','|')+"] text=["+area.Document.Text.Replace('\n','|')+"] "+SliceLines(area));
            Check(ref all,report,label+" keeps the fold",editor.RectangleEditSession.UserFoldCount==(folded?1:0),"folds="+editor.RectangleEditSession.UserFoldCount);
            area.PerformTextInput("z");Pump();
            bool third=area.Document.Text==TypedInSlices(doc,at,"xyz");
            System.Windows.Documents.EditingCommands.Backspace.Execute(null,area);Pump();
            Check(ref all,report,label+" Backspace removes the last typed character",third&&area.Document.Text==TypedInSlices(doc,at,"xy")&&SliceLines(area)==rows,
                "third="+third+" text=["+area.Document.Text.Replace('\n','|')+"] "+SliceLines(area));
            var back=up?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine;
            var forth=up?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;
            back.Execute(null,area);Pump();
            string shorter=SliceLines(area);
            forth.Execute(null,area);Pump();
            Check(ref all,report,label+" shrinks and grows over the fold",shorter==(up?rows.Substring(2):rows.Substring(0,rows.Length-2))&&SliceLines(area)==rows,shorter+" / "+SliceLines(area));
            int steps=UndoSteps(win,doc);
            if(!folded&&!up)plainUndo=steps;
            Check(ref all,report,label+" undo returns the original text in as many steps as an open box",steps>0&&steps==plainUndo,"steps="+steps+" open="+plainUndo);
        }

        ResetWindow(win,doc,true,true,false);
        var cutEditor=SourceOf(win);var cutArea=cutEditor.TextArea;
        bool ready=FoldHeading(win,2);
        WalkBox(cutArea,1,7,6);
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter.Execute(null,cutArea);Pump();
        var wide=cutArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        string wideRows=SliceLines(cutArea);int wideLength=wide==null?-1:wide.Length;
        string copied=null;
        var writer=MainWindow.CutClipboardWriterHook;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){copied=data.GetData(DataFormats.UnicodeText) as string;return true;};
        try{ApplicationCommands.Cut.Execute(null,cutArea);Pump();}
        finally{MainWindow.CutClipboardWriterHook=writer;}
        Check(ref all,report,"C5 widening a box over a folded heading opens it and cuts one piece per row",
            ready&&cutEditor.RectangleEditSession.UserFoldCount==0&&wideRows=="1 2 3 4 5 6"&&wideLength>0&&copied!=null&&copied.Split('\n').Length==6&&
            cutArea.Document.LineCount==6&&cutArea.Document.TextLength==doc.Length-wideLength,
            "rows="+wideRows+" length="+wideLength+" copied=["+(copied??"null").Replace("\r\n","|")+"] text=["+cutArea.Document.Text.Replace('\n','|')+"]");

        foreach(bool widened in new[]{false,true}){
            ResetWindow(win,doc,true,true,false);
            var lateEditor=SourceOf(win);var lateArea=lateEditor.TextArea;
            WalkBox(lateArea,6,7,1);
            if(widened){ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter.Execute(null,lateArea);Pump();}
            bool hadWidth=!lateArea.Selection.IsEmpty;
            lateEditor.RectangleEditSession.FoldAllHeadings();Pump();
            bool hidden=lateEditor.RectangleEditSession.IsUserCollapsedLine(lateArea.Document.GetLineByNumber(3));
            bool box=lateArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            int caret=lateArea.Caret.Offset;
            bool shownCaret=!lateEditor.RectangleEditSession.IsUserCollapsedLine(lateArea.Document.GetLineByNumber(lateArea.Caret.Line));
            string state="hidden="+hidden+" width="+hadWidth+" box="+box+" caret="+lateArea.Caret.Position+" "+RowInfo(lateArea);
            lateArea.PerformTextInput("x");Pump();
            if(widened)Check(ref all,report,"C5 folding under a box with width drops the box and types at the visible heading caret",
                hidden&&hadWidth&&!box&&shownCaret&&caret==lateArea.Document.GetLineByNumber(2).EndOffset-1&&lateArea.Document.Text==doc.Insert(caret,"x"),
                state+" text=["+lateArea.Document.Text.Replace('\n','|')+"]");
            else Check(ref all,report,"C5 folding under an existing box refuses to type into the hidden rows",
                hidden&&!hadWidth&&box&&lateArea.Document.Text==doc,state+" text=["+lateArea.Document.Text.Replace('\n','|')+"]");
        }

        const string shortHeading="aaaaaaaaaaaaaaaa\n# Hi\nbody one is here\n# Following heading\nbbbbbbbbbbbbbbbb";
        foreach(bool up in new[]{false,true}){
            ResetWindow(win,shortHeading,true,true,false);
            var tailEditor=SourceOf(win);var tailArea=tailEditor.TextArea;
            bool tailFolded=FoldHeading(win,2);
            WalkBox(tailArea,up?5:1,13,up?1:5);
            string tailRows=SliceLines(tailArea);var tailAt=SliceOffsets(tailArea);
            int tailFolds=tailEditor.RectangleEditSession.UserFoldCount;
            tailArea.PerformTextInput("x");tailArea.PerformTextInput("y");Pump();
            string tailText=System.Text.RegularExpressions.Regex.Replace(tailArea.Document.Text,"\n# Hi +xy\n","\n# Hi>xy\n");
            Check(ref all,report,"C5 box right of a short folded heading keeps the fold and its hidden text up="+up,
                tailFolded&&tailRows=="1 2 4 5"&&tailFolds==1&&tailEditor.RectangleEditSession.UserFoldCount==1&&
                tailAt[1]==shortHeading.IndexOf("\nbody",StringComparison.Ordinal)&&tailText==TypedInSlices(shortHeading,tailAt,"xy").Replace("\n# Hixy\n","\n# Hi>xy\n"),
                "folded="+tailFolded+" rows="+tailRows+" folds="+tailFolds+" text=["+tailArea.Document.Text.Replace('\n','|')+"]");

            ResetWindow(win,doc,true,true,false);
            var edgeEditor=SourceOf(win);var edgeArea=edgeEditor.TextArea;
            bool edgeFolded=FoldHeading(win,2);
            WalkBox(edgeArea,up?6:1,1,up?1:6);
            string edgeRows=SliceLines(edgeArea);int edgeFolds=edgeEditor.RectangleEditSession.UserFoldCount;
            string edgeError=TypeEach("typing",edgeArea,new BoxText(doc,SliceOffsets(edgeArea)),"x","y","z");
            Check(ref all,report,"C5 box at the first column stays off the hidden rows after its typing ends the heading up="+up,
                edgeFolded&&edgeRows=="1 2 5 6"&&edgeFolds==1&&edgeError==null,"folded="+edgeFolded+" rows="+edgeRows+" folds="+edgeFolds+" "+edgeError);
        }

        const string details="aaaaaaaaaaaaaaaa\n<details>\n<summary>Title long enough</summary>\nbody one is here\n</details>\n\nbbbbbbbbbbbbbbbb";
        SourceOf(win).Select(0,0);
        ResetWindow(win,details,true,true,false);
        var foldEditor=SourceOf(win);var foldArea=foldEditor.TextArea;var session=foldEditor.RectangleEditSession;
        var shown=new StringBuilder();
        for(int line=1;line<=7;line++)if(!session.IsUserCollapsedLine(foldArea.Document.GetLineByNumber(line)))shown.Append(shown.Length>0?" ":"").Append(line);
        double x=RectangleSelectionHelper.CornerX(foldArea.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,7));
        var overDetails=RectangleSelectionHelper.BuildAnchoredRectangle(foldArea,1,7,x,x,null);
        foldArea.Selection=overDetails;foldArea.Caret.Position=overDetails.EndPosition;Pump();
        string detailRows=SliceLines(foldArea);
        foldArea.PerformTextInput("x");foldArea.PerformTextInput("y");Pump();
        Check(ref all,report,"C5 box over a closed details block skips its hidden rows and refuses to edit its tags",
            session.UserFoldCount==1&&shown.ToString()!="1 2 3 4 5 6 7"&&detailRows==shown.ToString()&&foldArea.Document.Text==details,
            "folds="+session.UserFoldCount+" shown="+shown+" rows="+detailRows+" text=["+foldArea.Document.Text.Replace('\n','|')+"]");

        const string setext="aaaaaaaaaaaaaaaa\nTitle long enough\n=================\nbbbbbbbbbbbbbbbb";
        ResetWindow(win,setext,true,true,false);
        var setextArea=SourceOf(win).TextArea;
        double sx=RectangleSelectionHelper.CornerX(setextArea.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,7));
        var overSetext=RectangleSelectionHelper.BuildAnchoredRectangle(setextArea,1,4,sx,sx,null);
        setextArea.Selection=overSetext;setextArea.Caret.Position=overSetext.EndPosition;Pump();
        string setextRows=SliceLines(setextArea);var setextAt=SliceOffsets(setextArea);
        setextArea.PerformTextInput("x");setextArea.PerformTextInput("y");Pump();
        Check(ref all,report,"C5 box over a setext heading leaves its hidden underline out",setextRows=="1 2 4"&&setextArea.Document.Text==TypedInSlices(setext,setextAt,"xy"),
            "rows="+setextRows+" text=["+setextArea.Document.Text.Replace('\n','|')+"]");
    }
    sealed class BoxText {
        readonly List<string> kept=new List<string>(),typed=new List<string>();
        internal BoxText(string text,List<int> offsets){
            int from=0;
            foreach(int at in offsets){kept.Add(text.Substring(from,at-from));typed.Add("");from=at;}
            kept.Add(text.Substring(from));
        }
        internal void Type(string value){for(int i=0;i<typed.Count;i++)typed[i]+=value;}
        internal void TypeRow(int row,string value){typed[row]+=value;}
        internal void Back(){
            for(int i=0;i<typed.Count;i++){
                if(typed[i].Length>0)typed[i]=typed[i].Substring(0,typed[i].Length-1);
                else if(kept[i].Length>0&&kept[i][kept[i].Length-1]!='\n')kept[i]=kept[i].Substring(0,kept[i].Length-1);
            }
        }
        internal void Delete(){
            for(int i=0;i<typed.Count;i++)if(kept[i+1].Length>0&&kept[i+1][0]!='\n')kept[i+1]=kept[i+1].Substring(1);
        }
        internal string Show(){
            var text=new StringBuilder();
            for(int i=0;i<typed.Count;i++)text.Append(kept[i]).Append(typed[i]).Append('^');
            return text.Append(kept[kept.Count-1]).Replace('\n','|').ToString();
        }
        internal string Text(){
            var text=new StringBuilder();
            for(int i=0;i<typed.Count;i++)text.Append(kept[i]).Append(typed[i]);
            return text.Append(kept[kept.Count-1]).ToString();
        }
    }
    static string ShowBox(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var text=new StringBuilder(area.Document.Text);
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return "no box: "+text.Replace('\n','|');
        var slices=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(box.Segments);
        for(int i=slices.Count-1;i>=0;i--){
            if(slices[i].Length>0)text.Insert(slices[i].EndOffset,"$");
            text.Insert(slices[i].StartOffset,"^");
        }
        return text.Replace('\n','|').ToString();
    }
    static string Compare(string step,ICSharpCode.AvalonEdit.Editing.TextArea area,BoxText model){
        Pump();
        string want=model.Show(),got=ShowBox(area);
        return want==got?null:step+": want ["+want+"] got ["+got+"]";
    }
    static double WalkSteps(ICSharpCode.AvalonEdit.Editing.TextArea area,int line,int column,int steps){
        area.ClearSelection();
        area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(line,column);Pump();
        double x=RectangleSelectionHelper.CornerX(area.TextView,area.Caret.Position);
        var command=steps>0?ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine:ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine;
        for(int i=0;i<Math.Abs(steps);i++){command.Execute(null,area);Pump();}
        return x;
    }
    static List<string> RowPads(ICSharpCode.AvalonEdit.Editing.TextArea area,List<int> offsets,double x){
        var pads=new List<string>();
        foreach(int at in offsets){
            var line=area.Document.GetLineByOffset(at);
            double end=RectangleSelectionHelper.CornerX(area.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(line.LineNumber,line.Length+1));
            int pad=at<line.EndOffset?0:(int)Math.Round((x-end)/area.TextView.WideSpaceWidth,MidpointRounding.AwayFromZero);
            pads.Add(new string(' ',Math.Max(0,pad)));
        }
        return pads;
    }
    static string TypeEach(string step,ICSharpCode.AvalonEdit.Editing.TextArea area,BoxText model,params string[] values){
        string typed="";
        foreach(string value in values){
            area.PerformTextInput(value);model.Type(value);typed+=value;
            string error=Compare(step+" after ["+typed+"]",area,model);
            if(error!=null)return error;
        }
        return null;
    }
    static string EraseEach(string step,ICSharpCode.AvalonEdit.Editing.TextArea area,BoxText model,bool back,int count){
        for(int i=1;i<=count;i++){
            (back?System.Windows.Documents.EditingCommands.Backspace:System.Windows.Documents.EditingCommands.Delete).Execute(null,area);
            if(back)model.Back();else model.Delete();
            string error=Compare(step+" "+i,area,model);
            if(error!=null)return error;
        }
        return null;
    }
    static string PasteOnce(MainWindow win,string text,int line,int column,int steps,bool same){
        var area=SourceOf(win).TextArea;
        double x=WalkSteps(area,line,column,steps);
        var at=SliceOffsets(area);var pads=RowPads(area,at,x);
        var model=new BoxText(text,at);
        var lines=new string[same?1:at.Count];
        for(int i=0;i<lines.Length;i++)lines[i]="p"+i;
        bool pasted=(bool)typeof(MainWindow).GetMethod("PasteRowsIntoRectangle",Members).Invoke(win,new object[]{lines,false});Pump();
        for(int i=0;i<at.Count;i++)model.TypeRow(i,pads[i]+lines[same?0:i]);
        int caret=at[0]+pads[0].Length+lines[0].Length;
        if(!pasted||area.Document.Text!=model.Text()||area.Caret.Offset!=caret||!area.Selection.IsEmpty)
            return "paste same="+same+" pasted="+pasted+" caret="+area.Caret.Offset+"/"+caret+": want ["+model.Text().Replace('\n','|')+"] got ["+area.Document.Text.Replace('\n','|')+"]";
        area.PerformTextInput("W");Pump();
        string want=model.Text().Insert(caret,"W");
        return area.Document.Text==want?null:"key after paste same="+same+": want ["+want.Replace('\n','|')+"] got ["+area.Document.Text.Replace('\n','|')+"]";
    }
    static string CommitEach(SourceEditor editor,BoxText model,params string[] syllables){
        foreach(string syllable in syllables){
            int landed;var selection=editor.TextArea.Selection;
            bool taken=editor.TryInsertCommittedText(editor.CaretOffset,syllable,out landed,selection.SurroundingSegment,selection,editor.Document.Version);
            model.Type(syllable);
            string error=Compare("commit ["+syllable+"] taken="+taken,editor.TextArea,model);
            if(error!=null)return error;
        }
        return null;
    }
    static void VerifyBoxEveryCharacter(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        string wide=Repeat("W",16)+"\n"+Repeat("i",60)+"\n가나다라마바사아자차카타파하가나\n# Headings long enough here\nbody one is here and longer\n"+Repeat("a",28);
        string shortRows=Repeat("W",12)+"\nab\n\n가나\nbody one is here and longer\n"+Repeat("a",28);
        string wrapped=Repeat("Wide iii 가나 text ",24)+"end\n"+Repeat("Wide iii 가나 text ",24)+"end";
        foreach(string mode in new[]{"live","raw","txt"}){
            var win=mode=="txt"?txt:md;bool raw=mode=="raw";
            foreach(bool up in new[]{false,true}){
                string label="Box typing "+mode+" up="+up;
                VerifyBoxTyping(ref all,report,win,raw,label+" wide and narrow letters",wide,false,up?6:1,up?13:7,up?-5:5,true);
                VerifyBoxTyping(ref all,report,win,raw,label+" short lines",shortRows,false,up?6:1,up?13:7,up?-5:5,false);
                VerifyBoxTyping(ref all,report,win,raw,label+" wrapped lines",wrapped,true,up?2:1,11,up?-2:2,false);
            }
            VerifyBoxCorners(ref all,report,win,raw,"Box corners "+mode,wide);
        }
    }
    static void VerifyBoxTyping(ref bool all,StringBuilder report,MainWindow win,bool raw,string label,string text,bool wrap,int line,int column,int steps,bool deep){
        ResetWindow(win,text,true,true,raw);
        var editor=SourceOf(win);var area=editor.TextArea;bool oldWrap=editor.WordWrap;
        if(wrap){editor.WordWrap=true;Pump();area.TextView.UpdateLayout();}
        try{
            double x=WalkSteps(area,line,column,steps);
            var at=SliceOffsets(area);var pads=RowPads(area,at,x);
            var model=new BoxText(text,at);
            string error=at.Count==Math.Abs(steps)+1?Compare("walk",area,model):"walk: slices="+at.Count;
            Check(ref all,report,label+": the walked box holds insertion points",error==null,error??RowInfo(area));
            if(error!=null)return;

            error=EraseEach("Delete before typing",area,model,false,2);
            var later=RowPads(area,SliceOffsets(area),x);
            if(error==null)for(int i=0;i<at.Count;i++)if(pads[i].Length>0)model.TypeRow(i,later[i]);
            if(error==null)error=TypeEach("typing",area,model,"W","i","i","W","가","힣","x");
            if(error==null)error=EraseEach("Backspace",area,model,true,3);
            if(error==null)error=TypeEach("typing after Backspace",area,model,"나","W");
            if(error==null)error=EraseEach("Delete",area,model,false,2);
            if(error==null)error=TypeEach("typing after Delete",area,model,"i");
            Check(ref all,report,label+": every character, Backspace and Delete touches one place per row",error==null,error??"");
            if(error!=null)return;

            error=CommitEach(editor,model,"한","글","을","둘","셋");
            if(error==null)error=TypeEach("typing after commits",area,model,"i","W");
            Check(ref all,report,label+": every input-method commit lands in one place per row",error==null,error??"");
            if(error!=null)return;

            if(deep){
                error=EraseEach("deep Backspace",area,model,true,16);
                if(error==null)error=TypeEach("typing after deep Backspace",area,model,"W","i");
                Check(ref all,report,label+": Backspace past the typed text keeps every row in place",error==null,error??"");
            }

            error=null;
            foreach(bool same in new[]{true,false}){
                editor.Select(0,0);
                ResetWindow(win,text,true,true,raw);
                editor=SourceOf(win);area=editor.TextArea;
                if(wrap){editor.WordWrap=true;Pump();area.TextView.UpdateLayout();}
                if(error==null)error=PasteOnce(win,text,line,column,steps,same);
            }
            Check(ref all,report,label+": a paste leaves one caret after the first row",error==null,error??"");
        }finally{if(wrap){editor.WordWrap=oldWrap;Pump();}}
    }
    static void VerifyBoxCorners(ref bool all,StringBuilder report,MainWindow win,bool raw,string label,string text){
        ResetWindow(win,text,true,true,raw);
        var area=SourceOf(win).TextArea;
        WalkSteps(area,1,7,5);
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter.Execute(null,area);Pump();
        bool widened=!area.Selection.IsEmpty;
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByCharacter.Execute(null,area);Pump();
        var model=new BoxText(text,SliceOffsets(area));
        string error=Compare("right and left",area,model)??TypeEach("typing",area,model,"W","i","가");
        Check(ref all,report,label+": widening and returning leaves insertion points",widened&&error==null,"widened="+widened+" "+error);

        ResetWindow(win,text,true,true,raw);area=SourceOf(win).TextArea;
        WalkSteps(area,1,7,3);
        model=new BoxText(text,SliceOffsets(area));
        error=TypeEach("typing",area,model,"W","i");
        string before=ShowBox(area);
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);Pump();
        bool grown=area.Selection.IsEmpty&&SliceOffsets(area).Count==5;
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine.Execute(null,area);Pump();
        if(error==null&&ShowBox(area)!=before)error="shrunk: want ["+before+"] got ["+ShowBox(area)+"]";
        if(error==null)error=TypeEach("typing after growing and shrinking",area,model,"가","x");
        Check(ref all,report,label+": growing and shrinking keeps the typed insertion points",grown&&error==null,"grown="+grown+" "+error);

        ResetWindow(win,text,true,true,raw);area=SourceOf(win).TextArea;
        area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(1,7);Pump();
        area.Caret.DesiredXPos=area.TextView.WideSpaceWidth*40;
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);Pump();
        model=new BoxText(text,SliceOffsets(area));
        error=Compare("remembered column",area,model)??TypeEach("typing",area,model,"W","i");
        Check(ref all,report,label+": a remembered caret column does not widen the box",error==null&&SliceLines(area)=="1 2",SliceLines(area)+" "+error);

        foreach(bool drag in new[]{false,true}){
            ResetWindow(win,text,true,true,raw);area=SourceOf(win).TextArea;var view=area.TextView;
            var corner=new ICSharpCode.AvalonEdit.TextViewPosition(1,7);
            double x=RectangleSelectionHelper.CornerX(view,corner),endX=drag?x+view.WideSpaceWidth*12:x;
            var last=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(6));
            var end=last.GetTextViewPosition(last.GetVisualColumn(last.TextLines[0],endX,true));
            area.Caret.Position=end;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,corner,end);Pump();
            last=view.GetOrConstructVisualLine(area.Document.GetLineByNumber(6));
            double y=last.GetTextLineVisualYPosition(last.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
            RectangleSelectionHelper.NormalizeBoxAfterMouse(area,x,endX,y,new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>{{1,corner}},1);Pump();
            if(drag){
                Check(ref all,report,label+": a sideways drag selects text",!area.Selection.IsEmpty&&SliceLines(area)=="1 2 3 4 5 6",RowInfo(area));
                continue;
            }
            model=new BoxText(text,SliceOffsets(area));
            error=Compare("drag",area,model)??TypeEach("typing",area,model,"W","i","가");
            Check(ref all,report,label+": a straight-down drag leaves insertion points",error==null&&SliceLines(area)=="1 2 3 4 5 6",SliceLines(area)+" "+error);
        }
    }
    static ICSharpCode.AvalonEdit.Editing.TextArea StartBox(MainWindow win,string text,int line,int column,int steps){
        SourceOf(win).Select(0,0);
        ResetWindow(win,text,true,true,false);
        var area=SourceOf(win).TextArea;
        WalkSteps(area,line,column,steps);
        return area;
    }
    static string Shown(string text){return text.Replace("\r","\\r").Replace('\n','|');}
    static string KeyOnce(ICSharpCode.AvalonEdit.Editing.TextArea area,string key){
        string before=area.Document.Text;int caret=area.Caret.Offset;
        area.PerformTextInput(key);Pump();
        string want=before.Insert(caret,key);
        return area.Document.Text==want?null:"caret="+caret+" want ["+Shown(want)+"] got ["+Shown(area.Document.Text)+"]";
    }
    static void VerifyBoxState(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        VerifyBoxMarkers(ref all,report,md);
        VerifyBoxDropped(ref all,report,md,txt);
        VerifyBoxHiddenTails(ref all,report,md);
        VerifyBoxLayout(ref all,report,md,txt);
        VerifyBoxMoves(ref all,report,md,txt);
        VerifyBoxStaleDrag(ref all,report,md);
        VerifyBoxDrawCount(ref all,report,md);
        ReportBoxTimes(report,md);
    }
    static void VerifyBoxMarkers(ref bool all,StringBuilder report,MainWindow md){
        const string bold="**one**\n**two**";
        foreach(int zooms in new[]{0,2}){
            var area=StartBox(md,bold,1,8,1);
            var at=SliceOffsets(area);
            for(int i=0;i<zooms;i++)Call(md,"Zoom",-2.0);
            Pump();
            area=SourceOf(md).TextArea;
            area.PerformTextInput(",");Pump();
            string got=area.Document.Text;
            for(int i=0;i<zooms;i++)Call(md,"Zoom",2.0);
            Pump();
            Check(ref all,report,"Box state: a character at the end of bold rows adds no spaces, zoomed out "+zooms+" times",
                at.Count==2&&at[0]==7&&got==TypedInSlices(bold,at,","),"text=["+Shown(got)+"]");
        }
        const string mixed="**bold** t\nplain\n# Head";
        var mixedArea=StartBox(md,mixed,1,4,2);
        string mixedRows=SliceLines(mixedArea);var mixedAt=SliceOffsets(mixedArea);
        mixedArea.PerformTextInput("a");Pump();mixedArea.PerformTextInput("b");Pump();
        Check(ref all,report,"Box state: typing over bold, plain and heading rows stays in place",
            mixedRows=="1 2 3"&&mixedArea.Document.Text==TypedInSlices(mixed,mixedAt,"ab"),"rows="+mixedRows+" text=["+Shown(mixedArea.Document.Text)+"]");

        const string three="**one** aaaaaa\nplain text here\n**two** aaaaaa";
        var stepArea=StartBox(md,three,1,9,2);
        ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine.Execute(null,stepArea);Pump();
        string stepRows=SliceLines(stepArea);var stepAt=SliceOffsets(stepArea);
        stepArea.PerformTextInput("x");Pump();
        Check(ref all,report,"Box state: down, down, up leaves two rows to type in",
            stepRows=="1 2"&&stepAt.Count==2&&stepAt[0]==8&&stepArea.Document.Text==TypedInSlices(three,stepAt,"x"),"rows="+stepRows+" text=["+Shown(stepArea.Document.Text)+"]");
    }
    static void VerifyBoxDropped(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        const string ragged="- [ ] task\naaaaaaaaaaaa\nbb\naaaaaaaaaaaa";
        foreach(MainWindow win in new[]{md,txt})foreach(string stage in new[]{"checkbox click","newline toggle","newline toggle and undo","newline toggle, undo and redo","undo","undo and redo"}){
            if(win==txt&&stage=="checkbox click")continue;
            var area=StartBox(win,ragged,2,9,2);
            int rows=SliceOffsets(area).Count;
            area.PerformTextInput("x");Pump();
            string typed=area.Document.Text,want=typed;
            if(stage=="checkbox click"){
                SourceOf(win).RectangleEditSession.ToggleTask(area.Document.GetLineByNumber(1),2);
                want=typed.Replace("[ ]","[x]");
            }else{
                bool newline=stage.StartsWith("newline",StringComparison.Ordinal),undone=stage.IndexOf("undo",StringComparison.Ordinal)>=0,redone=stage.EndsWith("redo",StringComparison.Ordinal);
                if(newline)win.ToggleDocumentNewline();
                Pump();
                if(undone){Call(win,"RestoreEditorHistory",false);Pump();}
                if(redone){Call(win,"RestoreEditorHistory",true);Pump();}
                if(newline)want=undone&&!redone?typed:typed.Replace("\n","\r\n");
                else if(!redone)want=ragged;
            }
            Pump();
            string changed=area.Document.Text,error=KeyOnce(area,"k");
            Check(ref all,report,"Box state: after "+stage+" the next key types once, txt="+(win==txt),rows==3&&changed==want&&error==null,
                "rows="+rows+" text=["+Shown(changed)+"] "+error);
        }

        const string same="abcdef\nabcdef\nabcdef";
        foreach(MainWindow win in new[]{md,txt}){
            var area=StartBox(win,same,1,4,2);
            var data=new DataObject();data.SetData(DataFormats.UnicodeText,"1\r\n22\r\n333");
            Call(win,"PasteData",data,false);Pump();
            string pasted=area.Document.Text;
            area.PerformTextInput("k");Pump();
            Check(ref all,report,"Box state: after a paste into a box the next key types once, txt="+(win==txt),
                pasted=="abc1def\nabc22def\nabc333def"&&area.Document.Text=="abc1kdef\nabc22def\nabc333def","pasted=["+Shown(pasted)+"] text=["+Shown(area.Document.Text)+"]");
        }
    }
    static void VerifyBoxHiddenTails(ref bool all,StringBuilder report,MainWindow md){
        const string folded="aaaaaaaaaaaa\n# A\nhidden line";
        SourceOf(md).Select(0,0);
        ResetWindow(md,folded,true,true,false);
        var foldEditor=SourceOf(md);var foldArea=foldEditor.TextArea;
        bool hidden=FoldHeading(md,2);
        WalkSteps(foldArea,1,11,1);
        string foldRows=SliceLines(foldArea);
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,foldArea);Pump();
        string erased=foldArea.Document.Text;
        foldArea.PerformTextInput("x");Pump();
        Check(ref all,report,"Box state: Backspace right of a folded heading keeps its letter, then a character is padded to the box",
            hidden&&foldRows=="1 2"&&erased=="aaaaaaaaaaa\n# A\nhidden line"&&foldEditor.RectangleEditSession.UserFoldCount==1&&
            System.Text.RegularExpressions.Regex.IsMatch(foldArea.Document.Text,"^a{9}xaa\n# A +x\nhidden line$"),
            "hidden="+hidden+" rows="+foldRows+" erased=["+Shown(erased)+"] text=["+Shown(foldArea.Document.Text)+"] folds="+foldEditor.RectangleEditSession.UserFoldCount);

        const string setext="Title\n===\nbody long enough";
        foreach(bool up in new[]{false,true}){
            var area=StartBox(md,setext,up?3:1,4,up?-1:1);
            string rows=SliceLines(area);var at=SliceOffsets(area);
            area.PerformTextInput("x");Pump();area.PerformTextInput("y");Pump();
            string typed=area.Document.Text;
            System.Windows.Documents.EditingCommands.Backspace.Execute(null,area);Pump();
            Check(ref all,report,"Box state: a box over a setext heading and its body leaves the underline alone up="+up,
                rows=="1 3"&&typed==TypedInSlices(setext,at,"xy")&&area.Document.Text==TypedInSlices(setext,at,"x"),"rows="+rows+" typed=["+Shown(typed)+"] text=["+Shown(area.Document.Text)+"]");
        }
    }
    static void VerifyBoxLayout(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        const string uneven="abcdef\nab\nabcdef";
        var padArea=StartBox(txt,uneven,1,6,2);
        padArea.PerformTextInput("X");Pump();
        string padded=padArea.Document.Text;
        int pad=padded.Length-uneven.Length-3;string blank=new string(' ',Math.Max(1,pad));
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,padArea);Pump();
        string once=padArea.Document.Text;
        System.Windows.Documents.EditingCommands.Backspace.Execute(null,padArea);Pump();
        Check(ref all,report,"Box state: TXT character over a short row, then Backspace twice",
            pad>0&&padded=="abcdeXf\nab"+blank+"X\nabcdeXf"&&once=="abcdef\nab"+blank+"\nabcdef"&&padArea.Document.Text=="abcdf\nab"+blank.Substring(1)+"\nabcdf",
            "padded=["+Shown(padded)+"] once=["+Shown(once)+"] twice=["+Shown(padArea.Document.Text)+"]");

        string paragraph=Repeat("word ",60)+"end\nbbbbbbbbbbbbbbbbbbbb";
        SourceOf(md).Select(0,0);
        ResetWindow(md,paragraph,true,true,false);
        var wrapEditor=SourceOf(md);var wrapArea=wrapEditor.TextArea;bool oldWrap=wrapEditor.WordWrap;double width=md.Width;
        try{
            wrapEditor.WordWrap=true;Pump();md.UpdateLayout();
            WalkSteps(wrapArea,2,3,-1);
            string wrapRows=SliceLines(wrapArea);var wrapAt=SliceOffsets(wrapArea);
            wrapArea.PerformTextInput("a");Pump();
            int wide=wrapArea.TextView.GetOrConstructVisualLine(wrapArea.Document.GetLineByNumber(1)).TextLines.Count;
            md.Width=width*0.6;md.UpdateLayout();Pump();
            int narrow=wrapArea.TextView.GetOrConstructVisualLine(wrapArea.Document.GetLineByNumber(1)).TextLines.Count;
            wrapArea.PerformTextInput("b");Pump();
            Check(ref all,report,"Box state: narrowing the window between two characters keeps both together",
                wrapRows=="1 2"&&narrow>wide&&wide>1&&wrapArea.Document.Text==TypedInSlices(paragraph,wrapAt,"ab"),
                "rows="+wrapRows+" wrapped="+wide+"->"+narrow+" text=["+Shown(wrapArea.Document.Text)+"]");
        }finally{md.Width=width;wrapEditor.WordWrap=oldWrap;md.UpdateLayout();Pump();}

        const string ragged="aaaaaaaaaaaa\nbb\naaaaaaaaaaaa";
        foreach(MainWindow win in new[]{md,txt}){
            SourceOf(win).Select(0,0);
            ResetWindow(win,ragged,true,true,false);
            var editor=SourceOf(win);
            double x=WalkSteps(editor.TextArea,1,9,2);
            var at=SliceOffsets(editor.TextArea);var pads=RowPads(editor.TextArea,at,x);
            var model=new BoxText(ragged,at);
            for(int i=0;i<at.Count;i++)model.TypeRow(i,pads[i]);
            string error=CommitEach(editor,model,"한","글");
            Check(ref all,report,"Box state: two input-method commits land once on each of three rows, txt="+(win==txt),at.Count==3&&error==null,"rows="+at.Count+" "+error);
        }
    }
    static void BoxKeys(MainWindow win,string keys){
        var area=SourceOf(win).TextArea;
        foreach(char key in keys){
            RoutedCommand command=null;
            switch(key){
                case 'D':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine;break;
                case 'U':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectUpByLine;break;
                case 'L':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByCharacter;break;
                case 'R':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByCharacter;break;
                case 'W':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectLeftByWord;break;
                case 'E':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectRightByWord;break;
                case 'H':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectToLineStart;break;
                case 'N':command=ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectToLineEnd;break;
                case 'B':command=System.Windows.Documents.EditingCommands.Backspace;break;
                case 'C':command=System.Windows.Documents.EditingCommands.DeletePreviousWord;break;
                case 'K':command=ApplicationCommands.Cut;break;
            }
            if(command!=null)command.Execute(null,area);
            else if(key=='T'||key=='S')Call(win,"TabRectangle",key=='S');
            else if(key=='F'){
                if(!(bool)Call(win,"RunSourceStructuralKey",Key.Delete,ModifierKeys.None))System.Windows.Documents.EditingCommands.Delete.Execute(null,area);
            }
            else area.PerformTextInput(key.ToString());
            Pump();
        }
    }
    static void BoxCase(ref bool all,StringBuilder report,MainWindow win,bool raw,string name,string text,int line,int column,string keys,string want){
        string got="",error="";
        try{
            SourceOf(win).Select(0,0);
            ResetWindow(win,text,true,true,raw);
            var area=SourceOf(win).TextArea;
            area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(line,column);Pump();
            BoxKeys(win,keys);
            got=area.Document.Text;
        }catch(Exception ex){error=(ex.InnerException??ex).GetType().Name+" ";}
        Check(ref all,report,"Box moves "+name+" ["+keys+"]",error.Length==0&&got==want,error+"want ["+Shown(want)+"] got ["+Shown(got)+"]");
    }
    static void VerifyBoxMoves(ref bool all,StringBuilder report,MainWindow md,MainWindow txt){
        foreach(MainWindow win in new[]{txt,md}){
            string family=(string)FieldOf(win,"family");double size=(double)FieldOf(win,"fontSize");bool wrapped=(bool)FieldOf(win,"wordWrap");
            var options=SourceOf(win).TextArea.Options;int indent=options.IndentationSize;
            try{
                Call(win,"SetBaseFont","Consolas",16.0);options.IndentationSize=4;
                foreach(bool wrap in new[]{false,true}){
                    Call(win,"SetWrap",wrap);Pump();
                    VerifyBoxColumns(ref all,report,win,(win==txt?"txt":"live")+(wrap?" wrapped":"")+": ",win==md);
                    if(wrap){VerifyBoxDragRows(ref all,report,win,(win==txt?"txt":"live")+" wrapped: ");VerifyBoxWrapSteps(ref all,report,win,(win==txt?"txt":"live")+" wrapped: ");}
                    VerifyBoxEdgeDrag(ref all,report,win,(win==txt?"txt":"live")+(wrap?" wrapped":"")+": ");
                }
            }finally{
                options.IndentationSize=indent;
                Call(win,"SetBaseFont",family,size);Call(win,"SetWrap",wrapped);Pump();
            }
        }
    }
    static void VerifyBoxColumns(ref bool all,StringBuilder report,MainWindow win,string view,bool live){
        const string uneven="abcdef\nab\nabcdef";
        BoxCase(ref all,report,win,false,view+"Backspace keeps the short row in the column",uneven,1,6,"DDBX","abcdXf\nab  X\nabcdXf");
        BoxCase(ref all,report,win,false,view+"Backspace in a box drawn upward",uneven,3,6,"UUBX","abcdXf\nab  X\nabcdXf");
        BoxCase(ref all,report,win,false,view+"Ctrl+Backspace keeps the short row in the column","abc defgh\nab\nabc defgh",1,10,"DDCX","abc X\nab  X\nabc X");
        BoxCase(ref all,report,win,false,view+"the space of the short row runs out",uneven,1,4,"DDB","abdef\nab\nabdef");
        BoxCase(ref all,report,win,false,view+"after the space ran out the letter goes",uneven,1,4,"DDBB","adef\na\nadef");
        BoxCase(ref all,report,win,false,view+"two steps right from a short caret row","abcdefgh\nab",1,3,"DRRX","abXefgh\nabX");
        BoxCase(ref all,report,win,false,view+"one step left past a short caret row","abcdefgh\nab",1,6,"DLX","abcdXfgh\nab  X");
        BoxCase(ref all,report,win,false,view+"left and right return to the same places","abcdefgh\nab",1,6,"DLRX","abcdeXfgh\nab   X");
        BoxCase(ref all,report,win,false,view+"right and left return to the same places","abcdefgh\nab",1,6,"DRLX","abcdeXfgh\nab   X");
        BoxCase(ref all,report,win,false,view+"Backspace over empty space only","ab\nab",1,3,"DRRRB","ab\nab");
        BoxCase(ref all,report,win,false,view+"Backspace over empty space only leaves the left edge","ab\nab",1,3,"DRRRBX","abX\nabX");
        const string words="alpha beta gamma\nalpha beta gamma";
        BoxCase(ref all,report,win,false,view+"word right",words,1,1,"DEX","Xbeta gamma\nXbeta gamma");
        BoxCase(ref all,report,win,false,view+"word left",words,1,12,"DWX","alpha Xgamma\nalpha Xgamma");
        BoxCase(ref all,report,win,false,view+"line start",words,1,12,"DHX","Xgamma\nXgamma");
        BoxCase(ref all,report,win,false,view+"line end",words,1,12,"DNX","alpha beta X\nalpha beta X");
        BoxCase(ref all,report,win,false,view+"word left inside empty space","abcdefgh\nab",1,6,"DWX","abXfgh\nabX");
        BoxCase(ref all,report,win,false,view+"Home on a line of spaces goes left","    \nabcd",1,3,"HX","X  \nabcd");
        BoxCase(ref all,report,win,false,view+"Home from empty space on a line of spaces","abcdef\n    ",1,7,"DHX","X\nX");
        BoxCase(ref all,report,win,false,view+"word right onto a line of spaces lands at its end","ab\n    \nabcd",1,3,"EX","abX\n  X\nabcd");
        BoxCase(ref all,report,win,false,view+"Backspace moves the short row by one letter, not by hidden markers","**ab** cd\nxy",1,10,"DBX","**ab** cX\nxy      X");
        BoxCase(ref all,report,win,false,view+"Delete over empty space in one row keeps the next line","ab\ncd",1,3,"DURRRFX","abX\ncd");
        var writer=MainWindow.CutClipboardWriterHook;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){return true;};
        try{BoxCase(ref all,report,win,false,view+"Cut over empty space in one row keeps the line","ab\ncd",1,3,"DURRRKX","abX\ncd");}
        finally{MainWindow.CutClipboardWriterHook=writer;}
        if(live)BoxCase(ref all,report,win,false,view+"bold rows stay without added spaces","**one**\n**two**",1,8,"DLR,","**one**,\n**two**,");
        if(live)BoxCase(ref all,report,win,false,view+"bold rows widen in the drawn columns","**one** aaa\n**two** aaa\n**six** aaa",1,9,"DDRRX","**one** Xa\n**two** Xa\n**six** Xa");
        if(live)foreach(string keys in new[]{"DDX","DDUDX","UDDX"})
            BoxCase(ref all,report,win,false,view+"headings count as one row without their underlines","T1\n---\nT2\n---\nT3\n---\nend",keys[0]=='U'?2:1,1,keys,"XT1\n---\nXT2\n---\nXT3\n---\nend");
        string tab=SourceOf(win).TextArea.Options.IndentationString,raw=live?"raw "+view:view;
        BoxCase(ref all,report,win,live,raw+"Shift+Tab to the first column","    abcd\n\n    abcd",1,5,"DDSX","Xabcd\nX\nXabcd");
        BoxCase(ref all,report,win,live,raw+"Shift+Tab with a row of two spaces","        abcd\n  \n        abcd",1,9,"DDSX","    Xabcd\n    X\n    Xabcd");
        BoxCase(ref all,report,win,live,raw+"Tab with an empty last row","abcd\nabcd\n",1,2,"DDRRTX",tab+"aXd\n"+tab+"aXd\n"+tab+" X");

        string error="",got="",want="";
        try{
            var area=StartBox(win,"가나다라\nab\n가나다라",1,5,2);var textView=area.TextView;
            BoxKeys(win,"B");
            double x=RectangleSelectionHelper.CornerX(textView,new ICSharpCode.AvalonEdit.TextViewPosition(1,4)),end=RectangleSelectionHelper.CornerX(textView,new ICSharpCode.AvalonEdit.TextViewPosition(2,3));
            want="가나다X\nab"+new string(' ',Math.Max(0,(int)Math.Round((x-end)/textView.WideSpaceWidth,MidpointRounding.AwayFromZero)))+"X\n가나다X";
            BoxKeys(win,"X");got=area.Document.Text;
        }catch(Exception ex){error=ex.GetType().Name+" ";}
        Check(ref all,report,"Box moves "+view+"Backspace over wide letters keeps one column",error.Length==0&&got==want,error+"want ["+Shown(want)+"] got ["+Shown(got)+"]");

        var committed=StartBox(win,uneven,1,6,2);
        BoxKeys(win,"B");
        var editor=SourceOf(win);int landed;var selection=editor.TextArea.Selection;
        editor.TryInsertCommittedText(editor.CaretOffset,"가",out landed,selection.SurroundingSegment,selection,editor.Document.Version);Pump();
        Check(ref all,report,"Box moves "+view+"a committed syllable after Backspace lands in the same column",committed.Document.Text=="abcd가f\nab  가\nabcd가f","text=["+Shown(committed.Document.Text)+"]");

        var padded=StartBox(win,"ab\nab\nab",1,3,0);var paddedView=padded.TextView;
        var corner=new ICSharpCode.AvalonEdit.TextViewPosition(1,3);
        double right=RectangleSelectionHelper.CornerX(paddedView,corner)+paddedView.WideSpaceWidth*3;
        padded.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(3,1);
        padded.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(padded,corner,padded.Caret.Position);Pump();
        DragTo(padded,right,right,3,new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>{{1,corner}},1);
        BoxKeys(win,"BX");
        Check(ref all,report,"Box moves "+view+"Backspace with every row in empty space moves one column",padded.Document.Text=="ab  X\nab  X\nab  X","text=["+Shown(padded.Document.Text)+"]");
    }
    static void DragTo(ICSharpCode.AvalonEdit.Editing.TextArea area,double startX,double x,int line,Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> rows,int startLine){
        var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(line));
        double y=visual.GetTextLineVisualYPosition(visual.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
        RectangleSelectionHelper.NormalizeBoxAfterMouse(area,startX,x,y,rows,startLine);Pump();
    }
    static void VerifyBoxDragRows(ref bool all,StringBuilder report,MainWindow win,string view){
        string paragraph=Repeat("word ",60)+"end";
        foreach(string way in new[]{"down","up","sideways"}){
            bool up=way=="up",sideways=way=="sideways";
            string text=up?"first line\n"+paragraph+"\nlast line":paragraph+"\nsecond line\nthird line";
            string want=text,info="",error="";bool drawn=false;
            var area=StartBox(win,text,1,1,0);
            try{
                int count=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(up?2:1)).TextLines.Count;
                WalkSteps(area,up?3:1,4,up?-count:count);
                int walked=SliceOffsets(area).Count;
                double x;Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> rows;
                RectangleSelectionHelper.TryGetStartAnchor(area,(ICSharpCode.AvalonEdit.Editing.RectangleSelection)area.Selection,out x,out rows);
                DragTo(area,x,sideways?x+area.TextView.WideSpaceWidth*3:x,up?1:sideways?2:3,rows,up?3:1);
                var slices=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(((ICSharpCode.AvalonEdit.Editing.RectangleSelection)area.Selection).Segments);
                for(int i=slices.Count-1;i>=0;i--)want=want.Remove(slices[i].StartOffset,slices[i].Length).Insert(slices[i].StartOffset,"a");
                drawn=count>=3&&walked==count+1&&slices.Count==(sideways?count+1:count+2)&&slices[0].Length==(sideways?3:0);
                info="displayed="+count+" walked="+walked+" dragged="+slices.Count+" rows="+SliceRows(area);
                BoxKeys(win,"a");
            }catch(Exception ex){error=ex.GetType().Name+" ";}
            Check(ref all,report,"Box moves "+view+"Shift+Alt+drag "+way+" keeps every displayed row",error.Length==0&&drawn&&area.Document.Text==want,error+info+" text=["+Shown(area.Document.Text)+"]");
        }
    }
    static void VerifyBoxWrapSteps(ref bool all,StringBuilder report,MainWindow win,string view){
        string paragraph=Repeat("word ",60)+"end";
        foreach(string keys in new[]{"HHX","NRLX"}){
            string got="",want="",error="";
            try{
                var area=StartBox(win,paragraph,1,1,0);
                var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(1));
                int cut=visual.GetRelativeOffset(visual.TextLines[0].Length),at=keys[0]=='H'?cut+8:cut-6;
                want=paragraph.Remove(Math.Min(at,cut),Math.Abs(at-cut)).Insert(Math.Min(at,cut),"X");
                area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(1,at+1);Pump();
                BoxKeys(win,keys);
                got=area.Document.Text;
            }catch(Exception ex){error=(ex.InnerException??ex).GetType().Name+" ";}
            Check(ref all,report,"Box moves "+view+(keys[0]=='H'?"Home stays at the start of its displayed row":"right and left at a wrap end return to the same row"),
                error.Length==0&&got==want,error+"want ["+want+"] got ["+Shown(got)+"]");
        }
        if(!view.StartsWith("txt",StringComparison.Ordinal))return;
        string indented=new string(' ',8)+paragraph,joined="",expected="",failure="";
        try{
            var area=StartBox(win,indented+"\nab",1,1,0);
            var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(1));
            int cut=visual.GetRelativeOffset(visual.GetTextLineVisualStartColumn(visual.TextLines[visual.TextLines.Count-1]));
            expected=indented.Remove(cut-1,1).Insert(cut-1,"X")+"\nab"+new string(' ',10)+"X";
            area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(1,cut+1);Pump();
            BoxKeys(win,"DBX");
            joined=area.Document.Text;
        }catch(Exception ex){failure=(ex.InnerException??ex).GetType().Name+" ";}
        Check(ref all,report,"Box moves "+view+"Backspace at the start of an indented wrapped row keeps the column",failure.Length==0&&joined==expected,failure+"want ["+Shown(expected)+"] got ["+Shown(joined)+"]");
    }
    static void VerifyBoxEdgeDrag(ref bool all,StringBuilder report,MainWindow win,string view){
        const int lines=200;
        string got="",want="",error="";int line=0;
        try{
            var area=StartBox(win,"abcdef"+Repeat("\nab",lines),1,6,0);var textView=area.TextView;
            var corner=new ICSharpCode.AvalonEdit.TextViewPosition(1,6);
            double x=RectangleSelectionHelper.CornerX(textView,corner),endX=x+textView.WideSpaceWidth*2;
            textView.EnsureVisualLines();
            var edge=textView.VisualLines[textView.VisualLines.Count-1];line=edge.FirstDocumentLine.LineNumber;
            var end=edge.GetTextViewPosition(edge.GetVisualColumn(edge.TextLines[0],endX,true));end.IsAtEndOfLine=true;
            area.Caret.Position=end;
            area.Selection=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,corner,end);Pump();
            textView.EnsureVisualLines();
            edge=textView.VisualLines[textView.VisualLines.Count-1];
            RectangleSelectionHelper.NormalizeBoxAfterMouse(area,x,endX,edge.VisualTop+edge.Height+50,new Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition>{{1,corner}},1);Pump();
            BoxKeys(win,"X");
            got=area.Document.Text;
            want="abcdeX"+Repeat("\nab   X",line-1)+Repeat("\nab",lines+1-line);
        }catch(Exception ex){error=(ex.InnerException??ex).GetType().Name+" ";}
        Check(ref all,report,"Box moves "+view+"a drag past the bottom edge keeps the pointer's column",error.Length==0&&line>1&&line<lines&&got==want,
            error+"edge="+line+" got ["+Shown(got.Length>400?got.Substring(0,400):got)+"]");
    }
    static void VerifyBoxDrawCount(ref bool all,StringBuilder report,MainWindow win){
        const int count=600;
        long drawn=-1;string error="";
        try{
            SourceOf(win).Select(0,0);
            ResetWindow(win,Repeat("abcdefgh\n",count),true,true,false);
            var area=SourceOf(win).TextArea;var textView=area.TextView;
            double x=RectangleSelectionHelper.CornerX(textView,new ICSharpCode.AvalonEdit.TextViewPosition(1,5)),startX;
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,1,count,x,x,null);
            area.Selection=box;area.Caret.Position=box.EndPosition;area.Caret.BringCaretToView();Pump();
            Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> rows;
            RectangleSelectionHelper.TryGetStartAnchor(area,(ICSharpCode.AvalonEdit.Editing.RectangleSelection)area.Selection,out startX,out rows);
            var visual=textView.GetOrConstructVisualLine(area.Document.GetLineByNumber(count));
            double y=visual.GetTextLineVisualYPosition(visual.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
            long before=MarkdownLivePreview.DiagLineBuilds;
            RectangleSelectionHelper.NormalizeBoxAfterMouse(area,startX,startX+textView.WideSpaceWidth*2,y,rows,1);
            drawn=MarkdownLivePreview.DiagLineBuilds-before;
            if(area.Selection.Length!=count*2)error="length="+area.Selection.Length+" ";
        }catch(Exception ex){error=(ex.InnerException??ex).GetType().Name+" ";}
        Check(ref all,report,"Box moves live: a wider drag over 600 plain rows lays the rows out once, not twice",error.Length==0&&drawn>0&&drawn<count*3/2,error+"laid out="+drawn);
    }
    static void SetEditorField(SourceEditor editor,string name,object value){
        var field=typeof(SourceEditor).GetField(name,Members);
        if(field!=null)field.SetValue(editor,value);
    }
    static void VerifyBoxStaleDrag(ref bool all,StringBuilder report,MainWindow win){
        foreach(string stage in new[]{"undo","document switch"}){
            string error="";bool untouched=false,shorter=false;
            try{
                SourceOf(win).Select(0,0);
                ResetWindow(win,"abc\nabc",true,true,false);
                var editor=SourceOf(win);var area=editor.TextArea;
                area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(2,4);Pump();
                area.PerformTextInput(Repeat("W",40));Pump();
                WalkSteps(area,2,30,-1);
                double x;Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> rows;
                RectangleSelectionHelper.TryGetStartAnchor(area,(ICSharpCode.AvalonEdit.Editing.RectangleSelection)area.Selection,out x,out rows);
                var carried=rows.GetType().GetField("State",Members);
                SetEditorField(editor,"altBoxStartX",x);SetEditorField(editor,"altBoxRows",rows);SetEditorField(editor,"altBoxStartLine",2);
                if(carried!=null)SetEditorField(editor,"altBoxAnchor",carried.GetValue(rows));
                SetEditorField(editor,"altBoxDragging",true);
                if(stage=="undo")Call(win,"RestoreEditorHistory",false);else win.SetText("abc\nabc");
                Pump();
                shorter=area.Document.Text=="abc\nabc";
                var placed=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,area.Caret.Position,area.Caret.Position);
                area.Selection=placed;
                area.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseUpEvent});
                untouched=Object.ReferenceEquals(area.Selection,placed);
            }catch(Exception ex){error=(ex.InnerException??ex).GetType().Name+" ";}
            Check(ref all,report,"Box moves live: "+stage+" while a box is dragged leaves no box from the old rows",error.Length==0&&shorter&&untouched,error+"shorter="+shorter+" untouched="+untouched);
            SetEditorField(SourceOf(win),"altBoxDragging",false);
        }
    }
    static void ReportBoxTimes(StringBuilder report,MainWindow win){
        var times=new StringBuilder();
        try{
            SourceOf(win).Select(0,0);
            ResetWindow(win,Repeat("abcdefgh\n",3010),true,true,false);
            var area=SourceOf(win).TextArea;
            double x=RectangleSelectionHelper.CornerX(area.TextView,new ICSharpCode.AvalonEdit.TextViewPosition(1,5));
            var box=RectangleSelectionHelper.BuildAnchoredRectangle(area,1,3000,x,x,null);
            area.Selection=box;area.Caret.Position=box.EndPosition;area.Caret.BringCaretToView();Pump();
            foreach(string part in new[]{"vertical step","typed letter","mouse extension"}){
                times.Append(times.Length>0?"; ":"").Append(part);
                for(int run=0;run<3;run++){
                    double startX=x,y=0;Dictionary<int,ICSharpCode.AvalonEdit.TextViewPosition> rows=null;
                    if(part=="mouse extension"){
                        RectangleSelectionHelper.TryGetStartAnchor(area,(ICSharpCode.AvalonEdit.Editing.RectangleSelection)area.Selection,out startX,out rows);
                        var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByNumber(area.Caret.Line));
                        y=visual.GetTextLineVisualYPosition(visual.TextLines[0],ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
                    }
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    if(part=="vertical step")ICSharpCode.AvalonEdit.Editing.RectangleSelection.BoxSelectDownByLine.Execute(null,area);
                    else if(part=="typed letter")area.PerformTextInput("W");
                    else RectangleSelectionHelper.NormalizeBoxAfterMouse(area,startX,startX,y,rows,1);
                    times.Append(' ').Append(watch.Elapsed.TotalMilliseconds.ToString("0.0",CultureInfo.InvariantCulture));
                    Pump();
                }
            }
        }catch(Exception ex){times.Append(" ").Append(ex.GetType().Name);}
        report.Append("INFO Box times in ms, three runs each, 3,000 live rows: ").Append(times).Append('\n');
        SourceOf(win).Select(0,0);
        ResetWindow(win,MarkdownText,true,true,false);
    }
    static string SliceRows(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return "none";
        var text=new StringBuilder();
        foreach(var slice in box.Segments){
            var line=area.Document.GetLineByOffset(slice.StartOffset);
            var visual=area.TextView.GetOrConstructVisualLine(line);
            if(text.Length>0)text.Append(' ');
            text.Append(line.LineNumber).Append(':').Append(visual.TextLines.IndexOf(visual.GetTextLine(slice.StartVisualColumn,false)));
        }
        return text.ToString();
    }
    static bool WrappedRowsAre(ICSharpCode.AvalonEdit.Editing.TextArea area,int expected,int expectedCount=3){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return false;
        int count=0;
        foreach(var slice in box.Segments){
            var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByOffset(slice.StartOffset));
            if(visual.TextLines.IndexOf(visual.GetTextLine(slice.StartVisualColumn,false))!=expected)return false;
            count++;
        }
        return count==expectedCount;
    }
    static bool WrappedEndpointsAre(ICSharpCode.AvalonEdit.Editing.TextArea area,int expected,int expectedCount){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return false;
        var slices=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>(box.Segments);
        if(slices.Count!=expectedCount||slices.Count==0)return false;
        var firstVisual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByOffset(slices[0].StartOffset));
        var lastVisual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByOffset(slices[slices.Count-1].StartOffset));
        return firstVisual.TextLines.IndexOf(firstVisual.GetTextLine(slices[0].StartVisualColumn,false))==expected
            &&lastVisual.TextLines.IndexOf(lastVisual.GetTextLine(slices[slices.Count-1].StartVisualColumn,false))==expected;
    }
    static string RowInfo(ICSharpCode.AvalonEdit.Editing.TextArea area){
        var box=area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if(box==null)return "box=null";
        var text=new StringBuilder("box="+box.StartPosition+"->"+box.EndPosition+" slices=");
        foreach(var slice in box.Segments){
            var visual=area.TextView.GetOrConstructVisualLine(area.Document.GetLineByOffset(slice.StartOffset));
            text.Append(slice.StartOffset+(slice.Length>0?"+"+slice.Length:"")+"@"+slice.StartVisualColumn+"/row"+visual.TextLines.IndexOf(visual.GetTextLine(slice.StartVisualColumn,false))+" ");
        }
        return text.ToString();
    }
    static void VerifyLiveSelectionDelete(ref bool all,StringBuilder report,MainWindow win){
        string[] source={"[hello](url)","<u>hello</u>","## title","<span style=\"color:red\">x</span>","**hello**","[hello](url)"};
        string[] selected={"hello","hello","#","red","hello","url"};
        string[] expected={"[](url)","<u></u>","# title","<span style=\"color:\">x</span>","","[hello]()"};
        for(int i=0;i<source.Length;i++){
            ResetWindow(win,source[i],true,true,false);
            var editor=SourceOf(win);
            editor.Select(source[i].IndexOf(selected[i],StringComparison.Ordinal),selected[i].Length);Pump();
            System.Windows.Documents.EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
            Check(ref all,report,"N55 Live selection delete: "+source[i]+" / "+selected[i],
                editor.Document.Text==expected[i],"text="+editor.Document.Text);
        }
    }
    static void VerifyShrunkHtmlTable(ref bool all,StringBuilder report,MainWindow win){
        const string start="<table>\n<tr>\n<td>";
        const string end="\nvalue\n</td>\n</tr>\n</table>\n\nafter";
        foreach(string padding in new[]{Repeat("padding\n",400),Repeat("padding",2900)}){
            ResetWindow(win,start+padding+end,true,false,false);
            var editor=SourceOf(win);
            var session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
            session.Info(editor.Document.GetLineByNumber(1));
            editor.Document.Remove(start.Length,padding.Length);Pump();
            int value=editor.Document.GetLineByNumber(4).Offset;
            bool replaced=session.ReplaceVisible(value,value+5,"a & b");
            Check(ref all,report,"N106 shrunk HTML table escapes visible replacement, padding length="+padding.Length,
                replaced&&editor.Document.Text==start+end.Replace("value","a &amp; b"),"replaced="+replaced);
        }
        foreach(bool lines in new[]{false,true}){
            string body=lines?Repeat("a\n",HtmlTableModel.BlockLines-5):Repeat("x",HtmlTableModel.SourceLimit/2)+"\n"+Repeat("y",HtmlTableModel.SourceLimit/2)+"\n";
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument(start+"\n"+body+"</td>\n</tr>\n</table>");
            var before=MarkdownLivePreview.BlockAt(doc,doc.GetLineByNumber(4));
            if(lines)doc.Replace(doc.GetLineByNumber(4).EndOffset,1," ");
            else doc.Remove(doc.GetLineByNumber(4).Offset,100);
            var after=MarkdownLivePreview.BlockAt(doc,doc.GetLineByNumber(4));
            Check(ref all,report,"N106 detached HTML table shrinks below "+(lines?"line":"character")+" limit",
                before.StateKnown&&!before.InHtmlTable&&after.StateKnown&&after.InHtmlTable,"before="+before.InHtmlTable+" after="+after.InHtmlTable);
        }
    }
    static void VerifyBasicInlineEditSeams(ref bool all,StringBuilder report,MainWindow win){
        ResetWindow(win,"`foo`",true,false,false);
        var editor=SourceOf(win);
        editor.Select(4,0);Pump();
        editor.TextArea.PerformTextInput(" ");Pump();
        bool armed=(bool)Call(win,"LiveInline","bold");
        editor.TextArea.PerformTextInput("b");Pump();
        Check(ref all,report,"N47 bold typing after space at an inline code closer",
            armed&&editor.Document.Text=="`foo` **b**","text=["+editor.Document.Text+"]");

        const string code="``a`bxcxd``";
        ResetWindow(win,code,true,false,false);
        editor=SourceOf(win);
        var session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        int left=code.IndexOf('x'),right=code.LastIndexOf('x');
        bool later,earlier;
        session.BeginVisibleReplaceBatch();
        try{
            later=session.ReplaceVisible(right,right+1,"`");
            earlier=session.ReplaceVisible(left,left+1,"`");
        }finally{session.EndVisibleReplaceBatch();}
        Check(ref all,report,"N37 replace all in one inline code span",
            later&&earlier&&editor.Document.Text=="``a`b`c`d``","text=["+editor.Document.Text+"]");

        ResetWindow(win,code,true,false,false);
        editor=SourceOf(win);
        session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        bool scoped=session.ReplaceVisible(left,left+1,"`",left,left+1);
        Check(ref all,report,"N37 scoped replacement inside an inline code span",
            scoped&&editor.Document.Text=="``a`b`cxd``","text=["+editor.Document.Text+"]");

        VisibleCodeBatch(ref all,report,win,"`a b a`","`","`` ` b ` ``");
        VisibleCodeBatch(ref all,report,win,"``a` `a``","","`` ` ` ``");
        ResetWindow(win,"`a b`",true,false,false);
        editor=SourceOf(win);
        session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        bool outside=session.ReplaceVisible(1,2,"`",2,4);
        scoped=session.ReplaceVisible(1,2,"`",1,4);
        Check(ref all,report,"scoped replacement permits only hidden code fences outside the selection",
            !outside&&scoped&&editor.Document.Text=="`` ` b ``","outside="+outside+" scoped="+scoped+" text=["+editor.Document.Text+"]");

        ResetWindow(win,"`foo`*a x*",true,false,false);
        editor=SourceOf(win);
        session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        outside=session.ReplaceVisible(3,7,"`",2,7);
        scoped=session.ReplaceVisible(3,7,"`",2,8);
        Check(ref all,report,"scoped code wrapper excludes only fences, not the moved emphasis marker",
            !outside&&scoped&&editor.Document.Text=="`` fo` `` *x*","outside="+outside+" scoped="+scoped+" text=["+editor.Document.Text+"]");
        VisibleCodeBatch(ref all,report,win,"*x a*`` `a` ``"," ","*x*  ` `",6,2);

        const string math="$$\n\\alpha\\beta\n$$";
        ResetWindow(win,math,true,false,false);
        editor=SourceOf(win);
        editor.Select(math.IndexOf("alpha",StringComparison.Ordinal),5);Pump();
        System.Windows.Documents.EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
        string mathDeleted=editor.Document.Text;
        editor.TextArea.PerformTextInput("gamma");Pump();
        Check(ref all,report,"math command selection Delete then typing keeps literal slashes",
            mathDeleted=="$$\n\\\\beta\n$$"&&editor.Document.Text=="$$\n\\gamma\\beta\n$$",
            "deleted=["+mathDeleted+"] text=["+editor.Document.Text+"]");

        const string yaml="---\npath: C:\\temp\\file\n---",yamlDeleted="---\npath: C:\\\\file\n---";
        int temp=yaml.IndexOf("temp",StringComparison.Ordinal);
        foreach(bool selection in new[]{false,true}){
            ResetWindow(win,yaml,true,false,false);
            editor=SourceOf(win);
            if(selection){
                editor.Select(temp,4);Pump();
                System.Windows.Documents.EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
            }else{
                editor.Select(temp+4,0);Pump();
                for(int i=0;i<4;i++){System.Windows.Documents.EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();}
            }
            Check(ref all,report,"YAML path "+(selection?"selection Delete":"four Backspaces")+" keeps literal slashes",
                editor.Document.Text==yamlDeleted,"text=["+editor.Document.Text+"]");
        }
        VisibleSeam(ref all,report,win,yaml,temp,temp+4,"",yamlDeleted);
        VisibleSeam(ref all,report,win,@"C:\x*a*\b",3,6,"",@"C:\\\b");

        const string plainPath=@"C:\temp\file";
        foreach(bool selection in new[]{false,true}){
            ResetWindow(win,plainPath,true,false,false);
            editor=SourceOf(win);
            if(selection){
                editor.Select(3,4);Pump();
                System.Windows.Documents.EditingCommands.Delete.Execute(null,editor.TextArea);Pump();
            }else{
                editor.Select(7,0);Pump();
                for(int i=0;i<4;i++){System.Windows.Documents.EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();}
            }
            string deleted=editor.Document.Text;
            int caret=editor.CaretOffset;
            editor.TextArea.PerformTextInput("new");Pump();
            Check(ref all,report,(selection?"selection Delete":"four Backspaces")+" then type a new path component",
                deleted==@"C:\\\file"&&caret==4&&editor.Document.Text==@"C:\\new\file",
                "deleted=["+deleted+"] caret="+caret+" text=["+editor.Document.Text+"]");
        }
        VisibleSeam(ref all,report,win,plainPath,3,7,"",@"C:\\\file");
        const string path=@"**C:\temp**";
        ResetWindow(win,path,true,false,false);
        editor=SourceOf(win);
        editor.Select(path.Length-2,0);Pump();
        foreach(string expected in new[]{@"**C:\tem**",@"**C:\te**",@"**C:\t**",@"**C:\\**","**C:**","**C**",""}){
            System.Windows.Documents.EditingCommands.Backspace.Execute(null,editor.TextArea);Pump();
            string actual=editor.Document.Text;
            Check(ref all,report,"N77 Backspace inside bold yields ["+expected+"]",actual==expected,"text=["+actual+"]");
            if(actual!=expected)break;
        }
        VisibleSeam(ref all,report,win,"``a`b``",2,3,"","`` `b ``");
        VisibleSeam(ref all,report,win,"``a`b``",4,5,"","`` a` ``");
        VisibleSeam(ref all,report,win,"``a`b`` foo",4,11,"","`` a` ``");
        VisibleSeam(ref all,report,win,"x ``a`b``",0,5,"","`` `b ``");
        VisibleSeam(ref all,report,win,"`a b `",1,2,"","`  b  `");
        VisibleSeam(ref all,report,win,"` a `",2,3," ","` `");
        VisibleSeam(ref all,report,win,"x ``a`x`b``",6,7,"","x ```a``b```");
        VisibleSeam(ref all,report,win,@"**a\b**",4,5,"",@"**a\\**");
        VisibleSeam(ref all,report,win,@"<u>a\b</u>",5,6,"",@"<u>a\\</u>");
        VisibleSeam(ref all,report,win,@"[a\b](https://x)",3,4,"",@"[a\\](https://x)");
        VisibleSeam(ref all,report,win,@"**a\ b**",5,6,"",@"**a\\** ");
        VisibleSeam(ref all,report,win,@"**a\\b**",5,6,"",@"**a\\**");
        foreach(bool back in new[]{false,true}){
            DeleteSeam(ref all,report,win,@"**a\ \***",back?5:4,back,@"**a\\\***",5);
            DeleteSeam(ref all,report,win,@"a\ \*b*",back?3:2,back,@"a\\\*b*",3);
        }
        DeleteSeam(ref all,report,win,@"| a\b\|c |"+"\n| --- |",4,false,@"| a\\\|c |"+"\n| --- |",5);
        foreach(string text in new[]{"<tt>foo</tt>","<samp>foo</samp>","<var>foo</var>","`` foo ``"})
            CodeSpaceSeam(ref all,report,win,text,true,text+" **b**");
        CodeSpaceSeam(ref all,report,win,"`` foo ``",false,@"`` foo \ ``");
        CodeSpaceSeam(ref all,report,win,"<code>foo</code>",false,@"<code>foo \</code>");
    }
    static void VisibleCodeBatch(ref bool all,StringBuilder report,MainWindow win,string text,string insert,string expected,int leftLength=1,int rightLength=1){
        ResetWindow(win,text,true,false,false);
        var editor=SourceOf(win);
        var session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        int left=text.IndexOf('a'),right=text.LastIndexOf('a');
        var first=editor.Document.CreateAnchor(left);
        var last=editor.Document.CreateAnchor(left+leftLength);
        first.MovementType=ICSharpCode.AvalonEdit.Document.AnchorMovementType.AfterInsertion;
        last.MovementType=ICSharpCode.AvalonEdit.Document.AnchorMovementType.BeforeInsertion;
        first.SurviveDeletion=last.SurviveDeletion=true;
        bool later,earlier;
        session.BeginVisibleReplaceBatch();
        try{
            later=session.ReplaceVisible(right,right+rightLength,insert);
            earlier=session.ReplaceVisible(first.Offset,last.Offset,insert);
        }finally{session.EndVisibleReplaceBatch();}
        Check(ref all,report,"replace all with changed inline code fences ["+text+"]",
            later&&earlier&&editor.Document.Text==expected,"later="+later+" earlier="+earlier+" text=["+editor.Document.Text+"]");
    }
    static void VisibleSeam(ref bool all,StringBuilder report,MainWindow win,string text,int start,int end,string insert,string expected){
        ResetWindow(win,text,true,false,false);
        var editor=SourceOf(win);
        var session=(MarkdownLivePreview.Session)FieldOf(win,"livePreview");
        bool replaced=session.ReplaceVisible(start,end,insert);
        Check(ref all,report,"ReplaceVisible ["+text+"] at "+start,replaced&&editor.Document.Text==expected,
            "replaced="+replaced+" text=["+editor.Document.Text+"] expected=["+expected+"]");
    }
    static void DeleteSeam(ref bool all,StringBuilder report,MainWindow win,string text,int at,bool back,string expected,int caret){
        ResetWindow(win,text,true,false,false);
        var editor=SourceOf(win);
        editor.Select(at,0);Pump();
        var command=back?System.Windows.Documents.EditingCommands.Backspace:System.Windows.Documents.EditingCommands.Delete;
        command.Execute(null,editor.TextArea);Pump();
        Check(ref all,report,(back?"Backspace":"Delete")+" escape seam ["+text.Replace("\n"," ")+"]",
            editor.Document.Text==expected&&editor.CaretOffset==caret,"text=["+editor.Document.Text.Replace("\n"," ")+"] caret="+editor.CaretOffset);
    }
    static void CodeSpaceSeam(ref bool all,StringBuilder report,MainWindow win,string text,bool bold,string expected){
        ResetWindow(win,text,true,false,false);
        var editor=SourceOf(win);
        editor.Select(text.IndexOf("foo",StringComparison.Ordinal)+3,0);Pump();
        editor.TextArea.PerformTextInput(" ");Pump();
        bool armed=!bold||(bool)Call(win,"LiveInline","bold");
        editor.TextArea.PerformTextInput(bold?"b":"\\");Pump();
        Check(ref all,report,"N47 "+(bold?"bold":"slash")+" after space at ["+text+"]",
            armed&&editor.Document.Text==expected,"text=["+editor.Document.Text+"] expected=["+expected+"]");
    }
    static void VerifyWave293TableAndEditCases(ref bool all,StringBuilder report,MainWindow win){
        // N80: literal <br> pasted into table code span stays inside code (breakOutsideCode == false).
        {
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument("| `a` | b |\n| --- | --- |\n");
            var cells=MarkdownLivePreview.SplitCells(doc.GetText(doc.GetLineByNumber(1)));
            string serialized;bool hasBreak;
            bool ok=MarkdownTableCommands.TryCellInsertText(doc,3,0,"<br>",cells,out serialized,out hasBreak)&&!hasBreak;
            var plan=MarkdownTableCommands.PasteInCell(doc,3,0,"<br>",cells);
            string after=doc.Text;
            if(plan!=null&&plan.Edits.Count>0){
                var built=new ICSharpCode.AvalonEdit.Document.TextDocument(doc.Text);
                for(int i=0;i<plan.Edits.Count;i++)built.Replace(plan.Edits[i].Offset,plan.Edits[i].Length,plan.Edits[i].Text);
                after=built.Text;
            }
            Check(ref all,report,"N80 literal <br> paste inside table code span stays inside code",
                ok&&after.StartsWith("| `<br>a` |",StringComparison.Ordinal),"hasBreak="+hasBreak+" after='"+after.Replace("\n","\\n")+"'");
        }
        // N45: SeparateJoinedNewlines iterates right-to-left to prevent chained \r+\n joins.
        {
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument("\r> \r> \n");
            var parts=new List<DocumentHistory.Edit>{
                new DocumentHistory.Edit {At=4,Removed="> ",Inserted=""},
                new DocumentHistory.Edit {At=1,Removed="> ",Inserted=""}
            };
            MethodInfo sep=typeof(MainWindow).GetMethod("SeparateJoinedNewlines",Members);
            string err=null;
            try{if(sep!=null)sep.Invoke(null,new object[]{doc,parts});}catch(Exception ex){err=ex.GetType().Name;}
            var applied=new ICSharpCode.AvalonEdit.Document.TextDocument(doc.Text);
            for(int i=0;i<parts.Count;i++)applied.Replace(parts[i].At,parts[i].Removed.Length,parts[i].Inserted);
            Check(ref all,report,"N45 mixed CR/LF quote strip avoids chained CRLF join",
                err==null&&applied.Text.IndexOf("\r\n",StringComparison.Ordinal)<0,"text='"+applied.Text.Replace("\r","\\r").Replace("\n","\\n")+"' err="+err);
        }
        // N52: Source view rectangle readable text preserves raw markdown.
        {
            ResetWindow(win,"**aa**\n**bb**",true,true,true);
            var ed=SourceOf(win);
            var rect=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(ed.TextArea,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(2,7));
            ed.TextArea.Selection=rect;Pump();
            string text=(string)Call(win,"ReadableRectangleText");
            Check(ref all,report,"N52 source view rectangle readable text keeps raw markdown",
                text!=null&&text.Contains("**aa**")&&text.Contains("**bb**"),"text='"+(text==null?"null":text.Replace("\r","").Replace("\n","\\n"))+"'");
        }
        // N83: multiline paste across paragraph-to-table boundary balances inline markers.
        {
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument("**bold**\n\n| a | b |\n| --- | --- |\n| 1 | 2 |");
            var plan=MarkdownTableCommands.PlanBoundarySelection(doc,4,10);
            var result=plan==null?null:plan.Build("x\ny");
            string after=doc.Text;
            if(result!=null){
                var built=new ICSharpCode.AvalonEdit.Document.TextDocument(doc.Text);
                for(int i=0;i<result.Edits.Count;i++)built.Replace(result.Edits[i].Offset,result.Edits[i].Length,result.Edits[i].Text);
                after=built.Text;
            }
            string firstLine=after.Split('\n')[0];
            int count=0,pos=0;
            while((pos=firstLine.IndexOf("**",pos,StringComparison.Ordinal))>=0){count++;pos+=2;}
            Check(ref all,report,"N83 multiline paste across paragraph-table boundary balances markers",
                result!=null&&(count&1)==0,"first='"+firstLine+"' markers="+count);
        }
        // N84: BreaksCodeBackslashes refuses backslash doubling when selection ends right after closing backtick.
        {
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument("| `a\\` | b |\n| --- | --- |\n");
            var cells=MarkdownLivePreview.SplitCells(doc.GetText(doc.GetLineByNumber(1)));
            MethodInfo breaks=typeof(MarkdownTableCommands).GetMethod("BreaksCodeBackslashes",Members);
            bool hit=breaks!=null&&(bool)breaks.Invoke(null,new object[]{doc.GetText(doc.GetLineByNumber(1)),cells,3,6,false});
            Check(ref all,report,"N84 BreaksCodeBackslashes includes selection ending at close backtick",hit,"hit="+hit);
        }
    }
    static void VerifyStructuralRows(ref bool all,StringBuilder report,MainWindow win){
        const string yaml="---\ntitle: test\n---\nbody";
        const string fence="lead\n```text\ncode\n```\ntail";
        const string math="lead\n$$\nx^2\n$$\ntail";
        const string html="lead\n<table>\n<tr><td>A</td></tr>\n</table>\ntail";
        var writer=MainWindow.CutClipboardWriterHook;
        int writes=0;
        MainWindow.CutClipboardWriterHook=delegate(DataObject data){writes++;return true;};
        try{
            foreach(bool live in new[]{false,true}){
                string[] documents={yaml,math,html,"lead\n\nTitle\n===\ntail","lead\n\n***\ntail",fence};
                int[] firstRows={2,1,1,3,2,1};
                for(int i=0;i<documents.Length;i++){
                    ResetWindow(win,documents[i],true,live,false);
                    var ed=SourceOf(win);
                    ed.Select(ed.Document.GetLineByNumber(firstRows[i]).Offset,0);
                    var version=ed.Document.Version;
                    bool pasted=(bool)typeof(MainWindow).GetMethod("TryPasteRowsAtCaret",Members).Invoke(win,new object[]{new[]{"X","Y"}});
                    Check(ref all,report,"R5-03/S5-01 rectangle paste refuses entire edit, live="+live+" fixture="+i,
                        !pasted&&Object.ReferenceEquals(version,ed.Document.Version),"pasted="+pasted);
                }
                ResetWindow(win,"aa\nbb",true,live,false);
                var plainRows=SourceOf(win);
                plainRows.Select(1,0);
                bool ordinaryPaste=(bool)typeof(MainWindow).GetMethod("TryPasteRowsAtCaret",Members).Invoke(win,new object[]{new[]{"X","Y"}});
                Check(ref all,report,"R5-03 rectangle paste still edits unprotected rows, live="+live,
                    ordinaryPaste&&plainRows.Document.Text=="aXa\nbYb","pasted="+ordinaryPaste);
                string[] cutDocuments={yaml,math,html,fence};
                for(int i=0;i<cutDocuments.Length;i++){
                    ResetWindow(win,cutDocuments[i],true,live,false);
                    var ed=SourceOf(win);var session=ed.RectangleEditSession;
                    ed.Options.CutCopyWholeLine=true;
                    foreach(int row in i==0?new[]{1,3}:new[]{2,4}){
                        ed.Select(0,0);
                        int at=ed.Document.GetLineByNumber(row).Offset;
                        writes=0;var version=ed.Document.Version;
                        var result=session.TryGuardedReplace(at,0,null,MarkdownLivePreview.EditOrigin.Cut);
                        Check(ref all,report,"R5-04 whole-line block delimiter cut, live="+live+" fixture="+i+" row="+row,
                            result==MarkdownLivePreview.GuardOutcome.Refused&&writes==0&&Object.ReferenceEquals(version,ed.Document.Version)&&ed.Document.Text==cutDocuments[i],
                            "result="+result+" writes="+writes);
                    }
                }
            }
            ResetWindow(win,fence,true,true,false);
            var editor=SourceOf(win);var area=editor.TextArea;
            editor.Options.CutCopyWholeLine=true;
            var box=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(3,2));
            area.Selection=box;
            var unchanged=editor.Document.Version;writes=0;
            var sessionLive=editor.RectangleEditSession;
            bool refused=true;
            foreach(var origin in new[]{MarkdownLivePreview.EditOrigin.Delete,MarkdownLivePreview.EditOrigin.Backspace,MarkdownLivePreview.EditOrigin.Cut,MarkdownLivePreview.EditOrigin.Typing,MarkdownLivePreview.EditOrigin.Paste})
                refused &= sessionLive.TryGuardedReplace(editor.SelectionStart,editor.SelectionLength,"X",origin)==MarkdownLivePreview.GuardOutcome.Refused;
            editor.ClearSelectionForImeComposition();
            bool tab=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{false});
            bool shiftTab=(bool)typeof(MainWindow).GetMethod("TabRectangle",Members).Invoke(win,new object[]{true});
            bool moved=(bool)typeof(MainWindow).GetMethod("MoveRectangleTo",Members).Invoke(win,new object[]{box,editor.Document.GetLineByNumber(5).Offset});
            Check(ref all,report,"R5-03 protected box refusals for edits, IME, Tab and drag source",
                refused&&tab&&shiftTab&&!moved&&writes==0&&Object.ReferenceEquals(unchanged,editor.Document.Version)&&Object.ReferenceEquals(box,area.Selection),
                "guards="+refused+" tab="+tab+" shiftTab="+shiftTab+" moved="+moved+" writes="+writes);

            // An ordinary source rectangle cannot move onto a later protected destination row.
            const string drag="aa\nbb\ncc\n```text\ncode\n```\ntail";
            ResetWindow(win,drag,true,true,false);editor=SourceOf(win);area=editor.TextArea;
            box=new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,new ICSharpCode.AvalonEdit.TextViewPosition(1,1),new ICSharpCode.AvalonEdit.TextViewPosition(2,2));
            area.Selection=box;unchanged=editor.Document.Version;
            moved=(bool)typeof(MainWindow).GetMethod("MoveRectangleTo",Members).Invoke(win,new object[]{box,editor.Document.GetLineByNumber(3).Offset});
            Check(ref all,report,"R5-03 drag destination refuses entire edit",!moved&&Object.ReferenceEquals(unchanged,editor.Document.Version),"moved="+moved);

            foreach(int fenceRow in new[]{2,4}){
                ResetWindow(win,fence,true,true,false);editor=SourceOf(win);
                editor.Options.CutCopyWholeLine=true;
                editor.Select(editor.Document.GetLineByNumber(fenceRow).Offset,0);
                writes=0;unchanged=editor.Document.Version;
                ApplicationCommands.Cut.Execute(null,editor.TextArea);
                Check(ref all,report,"R5-04 Live Cut command refuses a closed fence line without copying, row="+fenceRow,
                    writes==0&&Object.ReferenceEquals(unchanged,editor.Document.Version)&&editor.Document.Text==fence,"writes="+writes);
            }
        }finally{MainWindow.CutClipboardWriterHook=writer;}
    }
    // Helpers (the same shapes UiFixProbe uses).
    static string Repeat(string piece,int count){var text=new StringBuilder();for(int i=0;i<count;i++)text.Append(piece);return text.ToString();}
    static MainWindow OpenDoc(string path,bool edit){
        MainWindow window=NewWindow();
        typeof(MainWindow).GetMethod("LoadFileCore",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(window,new object[]{path});Pump();
        window.SetMode(edit);Pump();
        return window;
    }
    static void ResetWindow(MainWindow window,string text,bool edit,bool live,bool raw){
        FieldSet(window,"documentOperationBusy",false);
        Call(window,"CancelEditorRefresh");
        Call(window,"ClearStatusNotice");
        Call(window,"ClearTypingStyle");
        Call(window,"CloseSearch");
        object searchBuiltObj=FieldOf(window,"searchBuilt");
        if(searchBuiltObj is bool&&(bool)searchBuiltObj){
            var q=FieldOf(window,"query") as TextBox;if(q!=null)q.Text="";
            var r=FieldOf(window,"replacement") as TextBox;if(r!=null)r.Text="";
            var mc=FieldOf(window,"matchCase") as CheckBox;if(mc!=null)mc.IsChecked=false;
            var mr=FieldOf(window,"matchRegex") as CheckBox;if(mr!=null)mr.IsChecked=false;
        }
        Discard(window);
        FieldSet(window,"savedBaseline",null);
        FieldSet(window,"recoveredDocument",false);
        FieldSet(window,"documentNewline","\n");
        window.SetText(text);
        FieldSet(window,"saved",text);
        window.SetMode(edit);
        bool plain=(bool)typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null);
        if(!plain){
            if((bool)FieldOf(window,"hideMarkers")==live)Call(window,"SetLiveMode",live);
            var preview=FieldOf(window,"preview") as CheckBox;
            if(preview!=null&&(preview.IsChecked==true)!=(edit&&raw))preview.IsChecked=edit&&raw;
        }
        var liveSess=FieldOf(window,"livePreview") as MarkdownLivePreview.Session;
        if(liveSess!=null){
            FieldInfo mTimer=typeof(MarkdownLivePreview.Session).GetField("mermaidTimer",Members);
            if(mTimer!=null){var dt=mTimer.GetValue(liveSess) as DispatcherTimer;if(dt!=null)dt.Stop();}
            FieldInfo mEditSeen=typeof(MarkdownLivePreview.Session).GetField("mermaidEditSeen",Members);
            if(mEditSeen!=null)mEditSeen.SetValue(liveSess,false);
            liveSess.MermaidRebuilt();
        }
        Discard(window);
        var editor=SourceOf(window);
        if(editor!=null){
            editor.BreakTypingRun();
            editor.ClearDragSource();
            editor.Select(0,0);
            editor.ScrollToVerticalOffset(0);
            if(liveSess!=null)editor.TextArea.TextView.Redraw();
        }
        Pump();
    }
    static SourceEditor SourceOf(MainWindow window){return (SourceEditor)FieldOf(window,"source");}
    // MainWindow.T is an instance method; the exact (string) overload keeps the lookup unambiguous.
    static string Tr(MainWindow window,string key){
        var method=typeof(MainWindow).GetMethod("T",Members,null,new Type[]{typeof(string)},null);
        return method==null?key:(string)method.Invoke(window,new object[]{key});
    }
    static void Check(ref bool all,StringBuilder report,string name,bool ok,string detail){
        all&=ok;
        report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail==null?"":detail.Replace('\r',' ').Replace('\n',' ')).Append('\n');
    }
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
        if(documents!=null)foreach(object tab in (System.Collections.IEnumerable)documents){
            var type=tab.GetType();
            var textField=type.GetField("Text",Members);
            var savedField=type.GetField("Saved",Members);
            var recoveredField=type.GetField("Recovered",Members);
            var dirtyField=type.GetField("Dirty",Members);
            if(textField!=null&&savedField!=null)savedField.SetValue(tab,textField.GetValue(tab));
            if(recoveredField!=null)recoveredField.SetValue(tab,false);
            if(dirtyField!=null)dirtyField.SetValue(tab,false);
        }
        var text=typeof(MainWindow).GetProperty("text",Members);
        var saved=typeof(MainWindow).GetField("saved",Members);
        if(text!=null&&saved!=null)saved.SetValue(window,text.GetValue(window,null));
        var recovered=typeof(MainWindow).GetField("recoveredDocument",Members);
        if(recovered!=null)recovered.SetValue(window,false);
    }
    static void FieldSet(MainWindow window,string name,object value){
        var field=typeof(MainWindow).GetField(name,Members);
        if(field!=null)field.SetValue(window,value);
    }
    static object FieldOf(MainWindow window,string name){
        var field=typeof(MainWindow).GetField(name,Members);
        return field==null?null:field.GetValue(window);
    }
    static object Call(MainWindow window,string name,params object[] args){
        var method=typeof(MainWindow).GetMethod(name,Members);
        return method==null?null:method.Invoke(window,args);
    }
    static void Pump(){
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
    }
    // Waits real time at idle priority: Background-priority work runs first.
    static void Pump(int milliseconds){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=delegate{timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
        Pump();
    }
}
