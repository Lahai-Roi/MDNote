using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace MDNote {
// Generated-data, offscreen regression for the per-window live switch (each window owns its
// surface; a new window starts from the last choice anywhere) and the reading-position restore
// (N23). Reflection keeps probe helpers out of MainWindow without exposing private editor state.
internal static class LiveSyncProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal static int VerifyLiveSync(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        string passFile=Path.Combine(outDir,"livesync-probe-PASS.txt"),failFile=Path.Combine(outDir,"livesync-probe-FAIL.txt");
        if(File.Exists(passFile))File.Delete(passFile);if(File.Exists(failFile))File.Delete(failFile);
        var report=new StringBuilder();bool all=true;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');};
        bool oldHide=ReadStatic<bool>("hideMarkers"),oldSelfTest=Program.IsSelfTest;
        MainWindow a=null,b=null,c=null,d=null,e=null,f=null,g=null,h=null,iTxt=null,j=null,k=null,tabs=null,tabsBasic=null,saveTxt=null,readLive=null,huge=null;Application application=null;ShutdownMode oldShutdown=ShutdownMode.OnExplicitShutdown;
        var detached=new System.Collections.Generic.List<MainWindow>();
        string fileA=Path.Combine(outDir,"livesync-generated-A.md"),fileB=Path.Combine(outDir,"livesync-generated-B.md"),fileC=Path.Combine(outDir,"livesync-generated-C.md"),fileD=Path.Combine(outDir,"livesync-generated-D.md"),fileE=Path.Combine(outDir,"livesync-generated-E.md");
        string fileLarge=Path.Combine(outDir,"livesync-large-310k.md"),fileMiddle=Path.Combine(outDir,"livesync-large-290k.md"),fileLargeTxt=Path.Combine(outDir,"livesync-large-400k.txt");
        string fileConvertTxt=Path.Combine(outDir,"livesync-convert-310k.txt"),fileSaveMd=Path.Combine(outDir,"livesync-saved-310k.md"),fileHuge=Path.Combine(outDir,"livesync-huge-3m.md");
        string fileReading=Path.Combine(outDir,"livesync-reading.md"),fileTall=Path.Combine(outDir,"livesync-tall.png");
        try{
            Program.IsSelfTest=true;
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            application=Application.Current;oldShutdown=application.ShutdownMode;application.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            WriteStatic("hideMarkers",false);
            var generated=new StringBuilder("# Generated live sync document\n\n");
            for(int i=0;i<180;i++)generated.Append("Paragraph ").Append(i).Append(" with **bold** generated text for scrolling.\n\n");
            string document=generated.ToString();
            File.WriteAllText(fileA,document,new UTF8Encoding(false));File.WriteAllText(fileB,document,new UTF8Encoding(false));File.WriteAllText(fileC,document,new UTF8Encoding(false));
            a=OpenWindow(fileA);b=OpenWindow(fileB);Pump();
            check("one live engine",ShowsSource(a)&&ShowsSource(b)&&ReadProperty<bool>(a,"CodeMode")&&ReadProperty<bool>(b,"CodeMode"),"both windows use the source surface");
            check("live sessions attach",ReadProperty<bool>(a,"LivePreviewAttached")&&ReadProperty<bool>(b,"LivePreviewAttached"),"attached A="+ReadProperty<bool>(a,"LivePreviewAttached")+", B="+ReadProperty<bool>(b,"LivePreviewAttached"));
            check("live flags on",MenuChecked(a)==true&&MenuChecked(b)==true,"A="+MenuChecked(a)+", B="+MenuChecked(b));
            CheckWheel(a,true,check,"A live wheel");
            var source=ReadField<SourceEditor>(a,"source");

            // Basic/Live view modes change only the caret-line reveal; both keep the source surface.
            Invoke(a,"SetLiveMode",false);Pump();
            check("basic view keeps the source",ShowsSource(a)&&ReadStatic<bool>("hideMarkers")&&ReadProperty<bool>(a,"CodeMode"),
                "hideMarkers="+ReadStatic<bool>("hideMarkers")+", code="+ReadProperty<bool>(a,"CodeMode"));
            Invoke(a,"SetLiveMode",true);Pump();
            check("live view keeps the source",ShowsSource(a)&&!ReadStatic<bool>("hideMarkers")&&ReadProperty<bool>(a,"CodeMode"),
                "hideMarkers="+ReadStatic<bool>("hideMarkers")+", code="+ReadProperty<bool>(a,"CodeMode"));
            check("view modes preserve text",ReadProperty<string>(a,"text")==document&&ReadProperty<string>(b,"text")==document,"both generated buffers unchanged");
            CheckLiveCommandContracts(b,check);

            // N9: the size box used to commit on every focus loss. In live mode that ran a size
            // command and source.Focus(), which closed the drop-down the moment it opened.
            var sizes=ReadField<ComboBox>(a,"sizes");
            source.Select(0,1);Pump();
            sizes.SelectedIndex=3;Pump();/* the list pick is the one intended command ("16 px") */
            string picked=sizes.Text;
            source.Select(source.Document.GetLineByNumber(3).Offset,3);Pump();
            string textBefore=source.Document.Text;
            Keyboard.Focus(sizes);Pump();
            sizes.IsDropDownOpen=true;Pump();
            bool dropDownOpened=sizes.IsDropDownOpen;
            source.CaretIndex=source.Document.GetLineByNumber(3).Offset+3;source.TextArea.Caret.BringCaretToView();a.UpdateLayout();Pump();
            check("size box keeps its drop-down",dropDownOpened&&sizes.IsDropDownOpen,"opened="+dropDownOpened+", after caret/layout="+sizes.IsDropDownOpen+", box focused="+sizes.IsKeyboardFocusWithin);
            sizes.IsDropDownOpen=false;Pump();
            // A focus loss with nothing typed must not commit; the synthetic event is the same
            // path the popup used to take (the old handler ran a size command and source.Focus()).
            /* 2.4.0: a mouse pick now hands focus back to the editor, so the box already follows the new selection here; the check is that the focus loss itself changes nothing */
            picked=sizes.Text;
            var lost=new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,Environment.TickCount,sizes,null);
            lost.RoutedEvent=Keyboard.LostKeyboardFocusEvent;
            sizes.RaiseEvent(lost);Pump();
            check("a size box focus loss without an edit leaves the text alone",source.Document.Text==textBefore&&sizes.Text==picked,"text unchanged="+(source.Document.Text==textBefore)+", box=\""+sizes.Text+"\", picked=\""+picked+"\"");

            // #11: a short document gets no 24px end margin (which used to add a scrollbar) and
            // must not be scrolled to the end.
            File.WriteAllText(fileD,"# Short\n\nOne line.\n",new UTF8Encoding(false));
            d=OpenWindow(fileD);Invoke(d,"SetLiveMode",true);Pump();
            var shortSource=ReadField<SourceEditor>(d,"source");
            d.UpdateLayout();Invoke(d,"ApplySourceInset",shortSource);d.UpdateLayout();Pump();Invoke(d,"ApplySourceInset",shortSource);
            var shortView=shortSource.TextArea.TextView;
            check("short live document has no end margin",Math.Abs(shortView.Margin.Bottom)<.1&&shortSource.VerticalOffset<=0,
                "bottom="+shortView.Margin.Bottom+", offset="+shortSource.VerticalOffset.ToString("0.0")+", extent="+shortSource.ExtentHeight.ToString("0.0")+", viewport="+shortSource.ViewportHeight.ToString("0.0"));

            // Finding 7: RestoreView's deferred callback belongs to the transition generation that
            // scheduled it. A newer transition started before it runs must keep its own mask; the
            // stale callback must not end it (the same guard as RestoreReadingAnchor).
            Pump();
            c=OpenWindow(fileC);Pump();
            Invoke(c,"SetMode",true);
            int scheduled=ReadField<int>(c,"viewTransitionVersion");
            Invoke(c,"BeginViewTransition");
            Pump();
            bool transitionOpen=ReadField<bool>(c,"viewTransition");
            int current=ReadField<int>(c,"viewTransitionVersion");
            check("stale RestoreView keeps the newer transition",transitionOpen&&current>scheduled,
                "open="+transitionOpen+", version="+current+" scheduled="+scheduled);
            Invoke(c,"EndViewTransition",false);Pump();

            // A generated 3,000,000-character Markdown body must open with no question window:
            // only the window itself is created, the live session attaches, and editing works.
            string hugeBody=LargeGeneratedBody(3000000);
            File.WriteAllText(fileHuge,hugeBody,new UTF8Encoding(false));
            int windowsBefore=0;foreach(Window candidate in Application.Current.Windows)if(candidate is MainWindow)windowsBefore++;
            huge=OpenWindow(fileHuge);Pump();
            int windowsAfter=0;foreach(Window candidate in Application.Current.Windows)if(candidate is MainWindow)windowsAfter++;
            check("3M open shows no question window",windowsAfter==windowsBefore+1,"main windows "+windowsBefore+" -> "+windowsAfter);
            check("3M open attaches the live session",ReadProperty<bool>(huge,"LivePreviewAttached")&&ReadProperty<bool>(huge,"CodeMode")&&ShowsSource(huge)&&ReadProperty<string>(huge,"text").Length>=3000000,
                "attached="+ReadProperty<bool>(huge,"LivePreviewAttached")+", code="+ReadProperty<bool>(huge,"CodeMode")+", length="+ReadProperty<string>(huge,"text").Length);
            var hugeSource=ReadField<SourceEditor>(huge,"source");
            int hugeLength=hugeSource.Document.TextLength;
            hugeSource.CaretIndex=hugeSource.Document.GetLineByNumber(2).EndOffset;
            hugeSource.TextArea.PerformTextInput("X");Pump();
            check("3M open is editable",hugeSource.Document.TextLength==hugeLength+1&&ReadProperty<bool>(huge,"HasUnsavedChanges"),
                "length "+hugeLength+" -> "+hugeSource.Document.TextLength+", dirty="+ReadProperty<bool>(huge,"HasUnsavedChanges"));

            // A large TXT converted to Markdown and saved as .md stays on the live surface and writes
            // the literal-markdown conversion; there is no size question left to ask.
            File.WriteAllText(fileConvertTxt,LargeGeneratedBody(310000),new UTF8Encoding(false));
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try{
                j=OpenWindow(fileConvertTxt);
                WaitFor((System.Threading.Tasks.Task)Invoke(j,"ConvertTextModeAsync",System.Threading.CancellationToken.None,null,null),60000);
                Invoke(j,"CancelFileOpen");
                string convertedText=ReadProperty<string>(j,"text");
                check("large txt conversion keeps the live surface",ReadProperty<bool>(j,"CodeMode")&&ShowsSource(j)&&!ReadProperty<bool>(j,"PlainText")&&convertedText.IndexOf("&#35; Generated large document",StringComparison.Ordinal)==0,
                    "code="+ReadProperty<bool>(j,"CodeMode")+", plain="+ReadProperty<bool>(j,"PlainText")+", literalPrefix="+(convertedText.Length>=2&&convertedText.StartsWith("&#35;",StringComparison.Ordinal)));
            }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);}

            saveTxt=OpenWindow(fileConvertTxt);
            if(File.Exists(fileSaveMd))File.Delete(fileSaveMd);
            string saveBuffer=ReadProperty<string>(saveTxt,"text");
            bool savedOk=false;
            var saveContext=System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try{
                var saveTask=(System.Threading.Tasks.Task<bool>)Invoke(saveTxt,"SaveToPathAsync",fileSaveMd,new UTF8Encoding(false),true);
                WaitFor(saveTask,60000);
                savedOk=saveTask.Result;
            }finally{System.Threading.SynchronizationContext.SetSynchronizationContext(saveContext);}
            string saveMdText=ReadProperty<string>(saveTxt,"text");
            string saveText=File.Exists(fileSaveMd)?File.ReadAllText(fileSaveMd):null;
            bool converted=saveText!=null&&saveText.IndexOf("&#35; Generated large document",StringComparison.Ordinal)==0;
            check("large txt save as md keeps the live surface",savedOk&&!ReadProperty<bool>(saveTxt,"PlainText")&&ReadProperty<bool>(saveTxt,"CodeMode")&&ShowsSource(saveTxt)&&saveMdText!=saveBuffer&&saveText==saveMdText&&converted,
                "saved="+savedOk+", plain="+ReadProperty<bool>(saveTxt,"PlainText")+", code="+ReadProperty<bool>(saveTxt,"CodeMode")+", bufferChanged="+(saveMdText!=saveBuffer)+", fileMatchesBuffer="+(saveText==saveMdText)+", converted="+converted);

            // Moving a tab into a window with "새 탭으로 보기" off still lands on the live surface.
            WriteStatic("hideMarkers",false);
            tabs=OpenWindow(fileA);
            Invoke(tabs,"CreateTab");Invoke(tabs,"LoadFileCore",fileD);Pump();
            var beforeMove=new System.Collections.Generic.List<Window>();foreach(Window candidate in Application.Current.Windows)beforeMove.Add(candidate);
            Invoke(tabs,"SetOpenInTabs",false);Pump();
            var moved=new System.Collections.Generic.List<MainWindow>();foreach(Window candidate in Application.Current.Windows){var window=candidate as MainWindow;if(window!=null&&!beforeMove.Contains(window)){moved.Add(window);detached.Add(window);}}
            bool movedLive=moved.Count==1;
            foreach(MainWindow window in moved)movedLive&=ReadProperty<bool>(window,"CodeMode")&&ShowsSource(window)&&ReadProperty<bool>(window,"LivePreviewAttached");
            check("moving a tab keeps the live surface",movedLive,"windows="+moved.Count);
            CheckFencedCodeLimits(a,check);
            CheckWholeLineTableCut(a,check);
            CheckTransitionAfterTabSwitch(c,check);
            CheckHorizontalClamp(a,check);
            CheckOverflowSubmenu(c,check);
            File.WriteAllText(fileReading,"seed\n",new UTF8Encoding(false));WriteTallImage(fileTall);
            var reading=OpenWindow(fileReading);detached.Add(reading);Pump();
            CheckReadingPlace(reading,check);
            CheckTallRowPlace(reading,Path.GetFileName(fileTall),check);
            CheckCaretRowAfterLateRows(reading,Path.GetFileName(fileTall),check);
            CheckViewHold(reading,outDir,Path.GetFileName(fileTall),check);
        }catch(Exception ex){check("exception",false,ex.ToString().Replace('\r',' ').Replace('\n',' '));}
        finally{
            foreach(var window in new[]{huge,readLive,iTxt,saveTxt,tabsBasic,tabs,k,j,h,g,f,e,d,c,b,a})if(window!=null){
                try{WriteField(window,"documentOperationBusy",false);WriteField(window,"saved",ReadProperty<string>(window,"text"));WriteField(window,"savedTextMode",ReadProperty<bool>(window,"PlainText"));window.Close();}
                catch(Exception ex){check("close",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
            }
            foreach(var window in detached)if(window!=null){
                try{WriteField(window,"documentOperationBusy",false);WriteField(window,"saved",ReadProperty<string>(window,"text"));WriteField(window,"savedTextMode",ReadProperty<bool>(window,"PlainText"));window.Close();}
                catch(Exception ex){check("close",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
            }
            WriteStatic("hideMarkers",oldHide);Program.IsSelfTest=oldSelfTest;
            if(application!=null)application.ShutdownMode=oldShutdown;
            foreach(string file in new[]{fileA,fileB,fileC,fileD,fileE,fileLarge,fileMiddle,fileLargeTxt,fileConvertTxt,fileSaveMd,fileHuge,fileReading,fileTall})try{if(File.Exists(file))File.Delete(file);}catch(IOException ex){check("cleanup",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
        }
        File.WriteAllText(all?passFile:failFile,report.ToString(),new UTF8Encoding(false));
        return all?0:1;
    }
    static void CheckLiveCommandContracts(MainWindow window,Action<string,bool,string> check){
        Invoke(window,"SetText","abcdef");Pump();
        var editor=ReadField<SourceEditor>(window,"source");
        var doc=editor.Document;
        editor.Focus();editor.Select(2,0);
        int requests=editor.CompositionRequests,calls=0,start=-1,length=-1;
        Func<ICSharpCode.AvalonEdit.Document.TextDocument,int,int,CommandResult> observe=delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){
            calls++;start=s;length=l;return null;
        };
        editor.SimulateImeCommit(1);
        try{
            Invoke(window,"RunLiveCommand",observe,false);
            bool deferred=calls==0&&editor.HasParkedCommand&&editor.CompositionRequests>requests;
            editor.TextArea.PerformTextInput("한");
            editor.Select(3,2);Pump();
            check("format reads selection after IME commit",deferred&&calls==1&&start==3&&length==2&&doc.Text=="ab한cdef",
                "deferred="+deferred+" calls="+calls+" selection="+start+"+"+length+" text="+doc.Text);
        }finally{editor.ResetCompositionSimulation();}
        Invoke(window,"Undo");Pump();
        var invalid=new CommandResult();
        invalid.Add(3,2,"X");
        invalid.Add(2,2,"Y");
        bool undone=doc.Text=="abcdef";
        bool refused=!(bool)Invoke(window,"ApplyCommandResult",invalid,-1,0);
        bool intact=doc.Text=="abcdef";
        Invoke(window,"Redo");Pump();
        check("overlapping edits preserve text and redo",undone&&refused&&intact&&doc.Text=="ab한cdef",
            "undone="+undone+" refused="+refused+" intact="+intact+" redo="+doc.Text);

        editor.Select(1,3);
        int caret=editor.CaretIndex;
        var edit=new CommandResult();
        edit.Add(0,1,"XX");
        bool injected=false;
        EventHandler<ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs> fail=delegate{
            if(injected)return;
            injected=true;throw new InvalidOperationException("probe post-edit failure");
        };
        doc.Changed+=fail;
        try{refused=!(bool)Invoke(window,"ApplyCommandResult",edit,-1,0);}
        finally{doc.Changed-=fail;}
        check("failed live edit restores document and selection",injected&&refused&&doc.Text=="ab한cdef"&&editor.SelectionStart==1&&editor.SelectionLength==3&&editor.CaretIndex==caret,
            "injected="+injected+" text="+doc.Text+" selection="+editor.SelectionStart+"+"+editor.SelectionLength+" caret="+editor.CaretIndex);
    }
    internal static void WriteTallImage(string file){WriteImage(file,200,900);}
    static void WriteImage(string file,int width,int height){
        var visual=new System.Windows.Media.DrawingVisual();
        using(var drawing=visual.RenderOpen())drawing.DrawRectangle(System.Windows.Media.Brushes.SteelBlue,null,new Rect(0,0,width,height));
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }
    static void SetSourceView(MainWindow window,bool on){ReadField<System.Windows.Controls.Primitives.ToggleButton>(window,"preview").IsChecked=on;Pump();}
    static double RowEdge(SourceEditor source,int line,bool bottom){
        return source.TextArea.TextView.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(line,1),
            bottom?ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineBottom:ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop).Y;
    }
    static int TopLine(SourceEditor source){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        foreach(var visual in view.VisualLines)if(visual.VisualTop+visual.Height>view.VerticalOffset+.5)return visual.FirstDocumentLine.LineNumber;
        return 0;
    }
    // The hold treats a probe's own scroll as foreign and undoes it; a zero wheel notch is the user action that ends it.
    static void UserActs(SourceEditor source){source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,0) {RoutedEvent=Mouse.PreviewMouseWheelEvent});}
    static void PutOnTop(MainWindow window,int line){
        var source=ReadField<SourceEditor>(window,"source");
        UserActs(source);source.ScrollToLine(line-1);window.UpdateLayout();Pump();
        for(int round=0;round<2;round++){source.ScrollToVerticalOffset(RowEdge(source,line,false)+2);window.UpdateLayout();Pump();}
    }
    static int LineOf(SourceEditor source,string text){
        foreach(var line in source.Document.Lines)if(source.Document.GetText(line)==text)return line.LineNumber;
        throw new InvalidOperationException("probe: no line '"+text+"'");
    }
    // Returns how far the row itself moved in the document, the shift a kept pixel offset would show.
    static double CheckTopLine(MainWindow window,Action<string,bool,string> check,string name,int line,int expected,Action change){
        var source=ReadField<SourceEditor>(window,"source");
        PutOnTop(window,line);
        int before=TopLine(source);double rowBefore=RowEdge(source,line,false),offsetBefore=source.VerticalOffset;
        bool caretAway=!(bool)Invoke(window,"CaretLineOnScreen");
        change();window.UpdateLayout();Pump();
        int after=TopLine(source);double moved=RowEdge(source,line,false)-rowBefore;
        check(name,caretAway&&before==line&&Math.Abs(after-expected)<=1,
            "top line="+before+" -> "+after+" (put="+line+", expected="+expected+"), caret off screen="+caretAway+", row moved="+moved.ToString("0.0")+", offset="+offsetBefore.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0"));
        return moved;
    }
    static void CheckReadingPlace(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n# Fold A\n\n");
        for(int i=0;i<60;i++)text.Append("Body A ").Append(i).Append('\n');
        text.Append("\n# Fold B\n\n");
        for(int i=0;i<40;i++)text.Append("Body B ").Append(i).Append('\n');
        text.Append("\n# Open C\n\n");
        for(int i=0;i<40;i++)text.Append("Plain ").Append(i).Append("\n\nSee [link](https://example.com/").Append(new string('p',240)).Append(") here.\n\n```js\nlet x=1;\n```\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n\n");
        Invoke(window,"SetLiveMode",false);Pump();
        Invoke(window,"SetText",text.ToString());window.SetMode(true);Pump();
        var source=ReadField<SourceEditor>(window,"source");
        int foldA=LineOf(source,"# Fold A"),foldB=LineOf(source,"# Fold B"),insideB=LineOf(source,"Body B 20"),plain=LineOf(source,"Plain 15");
        bool folded=true;
        foreach(int heading in new[]{foldA,foldB}){
            source.Select(source.Document.GetLineByNumber(heading).Offset,0);Pump();
            folded&=ReadField<MarkdownLivePreview.Session>(window,"livePreview").ToggleHeadingFoldAtCaret();Pump();
        }
        source.Select(0,0);Pump();
        check("view.fixture-folds-two-headings",folded&&window.ProbeLineHeadingCollapsed(foldA+1)&&window.ProbeLineHeadingCollapsed(insideB),"toggled="+folded);

        double moved=CheckTopLine(window,check,"view.source-keeps-top-line",plain,plain,delegate{SetSourceView(window,true);});
        check("view.fixture-rows-move-between-views",Math.Abs(moved)>200,"row moved="+moved.ToString("0.0")+"; without this the top-line rows prove nothing");
        CheckTopLine(window,check,"view.basic-keeps-top-line",plain,plain,delegate{SetSourceView(window,false);});
        CheckTopLine(window,check,"view.folded-heading-stays-on-top-in-source",foldB,foldB,delegate{SetSourceView(window,true);});
        CheckTopLine(window,check,"view.line-inside-fold-shows-its-heading",insideB,foldB,delegate{SetSourceView(window,false);});
        check("view.folds-survive-source-view",window.ProbeLineHeadingCollapsed(foldA+1)&&window.ProbeLineHeadingCollapsed(insideB),
            "A="+window.ProbeLineHeadingCollapsed(foldA+1)+", B="+window.ProbeLineHeadingCollapsed(insideB));
        CheckTopLine(window,check,"view.folded-heading-stays-on-top-in-live",foldB,foldB,delegate{Invoke(window,"SetLiveMode",true);});
        CheckTopLine(window,check,"view.live-to-basic-keeps-top-line",plain,plain,delegate{Invoke(window,"SetLiveMode",false);});
        CheckTopLine(window,check,"view.basic-to-live-keeps-top-line",plain,plain,delegate{Invoke(window,"SetLiveMode",true);});
        Invoke(window,"SetLiveMode",false);Pump();
        SetSourceView(window,true);
        CheckTopLine(window,check,"view.source-to-read-keeps-top-line",plain,plain,delegate{window.SetMode(false);});
        CheckTopLine(window,check,"view.read-to-source-keeps-top-line",plain,plain,delegate{Invoke(window,"SetModeRestoring",true,true);});
        SetSourceView(window,false);

        window.FocusProbeSet(false,true,false);Pump();
        try{
            CheckTopLine(window,check,"view.typewriter-source-keeps-top-line",plain,plain,delegate{SetSourceView(window,true);});
            CheckTopLine(window,check,"view.typewriter-basic-keeps-top-line",plain,plain,delegate{SetSourceView(window,false);});
            CheckTopLine(window,check,"view.typewriter-read-keeps-top-line",plain,plain,delegate{window.SetMode(false);});
            CheckTopLine(window,check,"view.typewriter-edit-keeps-top-line",plain,plain,delegate{window.SetMode(true);});
        }finally{window.FocusProbeSet(false,false,false);Pump();}

        source.Select(source.Document.GetLineByNumber(plain).Offset,0);PutOnTop(window,plain-2);
        bool shown=(bool)Invoke(window,"CaretLineOnScreen");
        SetSourceView(window,true);bool shownInSource=(bool)Invoke(window,"CaretLineOnScreen");
        SetSourceView(window,false);bool shownInBasic=(bool)Invoke(window,"CaretLineOnScreen");
        Invoke(window,"SetLiveMode",true);Pump();bool shownInLive=(bool)Invoke(window,"CaretLineOnScreen");
        Invoke(window,"SetLiveMode",false);Pump();bool shownAgain=(bool)Invoke(window,"CaretLineOnScreen");
        check("view.visible-caret-stays-visible",shown&&shownInSource&&shownInBasic&&shownInLive&&shownAgain,"before="+shown+", source="+shownInSource+", basic="+shownInBasic+", live="+shownInLive+", basic again="+shownAgain);

        foreach(double height in new[]{0.0,.5}){
            string at=height==0?"top":"middle";
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-in-source",plain,height,delegate{SetSourceView(window,true);});
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-in-basic",plain,height,delegate{SetSourceView(window,false);});
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-basic-to-live",plain,height,delegate{Invoke(window,"SetLiveMode",true);});
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-live-to-source",plain,height,delegate{SetSourceView(window,true);});
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-source-to-read",plain,height,delegate{window.SetMode(false);});
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-read-to-source",plain,height,delegate{Invoke(window,"SetModeRestoring",true,true);});
            SetSourceView(window,false);
            CheckCaretRow(window,check,"view.caret-row-stays-"+at+"-live-to-basic",plain,height,delegate{Invoke(window,"SetLiveMode",false);});
            CheckCaretRow(window,check,"view.caret-row-returns-"+at+"-after-two-switches",plain,height,delegate{SetSourceView(window,true);SetSourceView(window,false);});
        }
    }
    static void CheckCaretRowAfterLateRows(MainWindow window,string image,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");
        for(int i=0;i<60;i++)text.Append("Before ").Append(i).Append("\n\n");
        text.Append("![tall](").Append(image).Append(")\n\nAfter picture\n\n");
        for(int i=0;i<60;i++)text.Append("Middle ").Append(i).Append("\n\n");
        text.Append("| a | b |\n| --- | --- |\n");
        for(int i=0;i<4;i++)text.Append("| ").Append(new string('가',120)).Append(" | [link](https://example.com/").Append(new string('q',300)).Append(") |\n");
        text.Append("\nAfter table\n\n");
        for(int i=0;i<30;i++)text.Append("[ref").Append(i).Append("]: https://example.com/").Append(i).Append('\n');
        text.Append("\nAfter references\n\n## Tall heading\n\n");
        for(int i=0;i<60;i++)text.Append("End ").Append(i).Append("\n\n");
        Invoke(window,"SetLiveMode",false);Pump();
        Invoke(window,"SetText",text.ToString());window.SetMode(true);Pump();
        var source=ReadField<SourceEditor>(window,"source");
        int picture=LineOf(source,"After picture")-2;
        foreach(string name in new[]{"After picture","After table","After references"}){
            int line=LineOf(source,name);string id=name.Replace(' ','-').ToLowerInvariant();
            SetSourceView(window,true);
            CheckCaretRow(window,check,"view.caret-row-stays-"+id+"-in-basic",line,.4,delegate{
                MarkdownLivePreview.ProbeImageDecodeDelay=name=="After picture"?400:0;
                try{SetSourceView(window,false);}finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
                if(name!="After picture")return;
                Func<double> rowHeight=delegate{return source.TextArea.TextView.GetVisualTopByDocumentLine(picture+1)-source.TextArea.TextView.GetVisualTopByDocumentLine(picture);};
                double settled=rowHeight();
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(rowHeight()<300&&watch.ElapsedMilliseconds<5000){Pump();System.Threading.Thread.Sleep(10);}
                check("view.fixture-picture-grew-after-switch",settled<300&&rowHeight()>=300,"picture row="+settled.ToString("0.0")+" -> "+rowHeight().ToString("0.0")+" after "+watch.ElapsedMilliseconds+" ms");
            });
            CheckCaretRow(window,check,"view.caret-row-stays-"+id+"-in-source",line,.4,delegate{SetSourceView(window,true);});
            SetSourceView(window,false);
            CheckCaretRow(window,check,"view.caret-row-stays-"+id+"-basic-to-live",line,.4,delegate{Invoke(window,"SetLiveMode",true);});
            Invoke(window,"SetLiveMode",false);Pump();
        }
        int heading=LineOf(source,"## Tall heading");
        SetSourceView(window,true);
        source.Select(source.Document.GetLineByNumber(heading).Offset,0);
        UserActs(source);source.ScrollToLine(heading-1);window.UpdateLayout();Pump();
        source.ScrollToVerticalOffset(RowEdge(source,heading,true)-source.ViewportHeight);window.UpdateLayout();Pump();
        SetSourceView(window,false);
        double bottom=RowEdge(source,heading,true)-source.VerticalOffset;
        check("view.taller-caret-row-at-bottom-is-not-cut",bottom<=source.ViewportHeight+1.5&&bottom>source.ViewportHeight-30,"row bottom="+bottom.ToString("0.0")+", viewport="+source.ViewportHeight.ToString("0.0"));

        Invoke(window,"SetWrap",false);
        Invoke(window,"SetText","short\n\n"+new string('W',600)+"\n\nend\n");window.SetMode(true);Pump();
        SetSourceView(window,true);source.Select(0,0);Pump();
        UserActs(source);source.ScrollToHorizontalOffset(300);window.UpdateLayout();Pump();
        double left=source.HorizontalOffset;
        SetSourceView(window,false);double basic=source.HorizontalOffset;
        SetSourceView(window,true);double back=source.HorizontalOffset;
        check("view.horizontal-place-stays-without-wrap",left>200&&Math.Abs(basic-left)<=1.5&&Math.Abs(back-left)<=1.5,"left="+left.ToString("0.0")+" -> "+basic.ToString("0.0")+" -> "+back.ToString("0.0"));
        SetSourceView(window,false);Invoke(window,"SetWrap",true);Pump();
    }
    static void CheckCaretRow(MainWindow window,Action<string,bool,string> check,string name,int line,double height,Action change){
        var source=ReadField<SourceEditor>(window,"source");
        source.Select(source.Document.GetLineByNumber(line).Offset,0);
        UserActs(source);source.ScrollToLine(line-1);window.UpdateLayout();Pump();
        for(int round=0;round<6;round++){
            source.ScrollToVerticalOffset(Math.Max(0,RowEdge(source,line,false)-height*source.ViewportHeight));window.UpdateLayout();Pump();
            Rect current=source.GetRectFromCharacterIndex(source.CaretIndex);
            if(!current.IsEmpty&&Math.Abs(current.Top-(ViewTop(source)+height*source.ViewportHeight))<=2)break;
        }
        double before=source.GetRectFromCharacterIndex(source.CaretIndex).Top;
        change();window.UpdateLayout();Pump();
        double after=source.GetRectFromCharacterIndex(source.CaretIndex).Top;
        check(name,Math.Abs(after-before)<=1.5,"caret row top="+before.ToString("0.0")+" -> "+after.ToString("0.0")+", viewport="+source.ViewportHeight.ToString("0.0"));
    }
    static void CheckTallRowPlace(MainWindow window,string image,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");
        for(int i=0;i<60;i++)text.Append("Before ").Append(i).Append("\n\n");
        string picture="![tall]("+image+")";text.Append(picture).Append("\n\n");
        for(int i=0;i<60;i++)text.Append("After ").Append(i).Append("\n\n");
        Invoke(window,"SetText",text.ToString());window.SetMode(true);Pump();
        var source=ReadField<SourceEditor>(window,"source");source.Select(0,0);Pump();
        int line=LineOf(source,picture);PutOnTop(window,line);
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(RowEdge(source,line,true)-RowEdge(source,line,false)<300&&watch.ElapsedMilliseconds<5000){Pump();System.Threading.Thread.Sleep(10);}
        PutOnTop(window,line);
        double height=RowEdge(source,line,true)-RowEdge(source,line,false);
        source.ScrollToVerticalOffset(RowEdge(source,line,false)+height/2);window.UpdateLayout();Pump();
        SetSourceView(window,true);
        double top=RowEdge(source,line,false)-source.VerticalOffset,bottom=RowEdge(source,line,true)-source.VerticalOffset;
        check("view.half-scrolled-image-row-stays-on-screen",height>=300&&bottom>0&&top<source.ViewportHeight,
            "image row height="+height.ToString("0.0")+", source row="+top.ToString("0.0")+".."+bottom.ToString("0.0")+", viewport="+source.ViewportHeight.ToString("0.0"));
        SetSourceView(window,false);
    }
    static Rect CaretRow(SourceEditor source){source.TextArea.TextView.EnsureVisualLines();return source.GetRectFromCharacterIndex(source.CaretIndex);}
    static double ViewTop(SourceEditor source){return source.TextArea.TextView.TranslatePoint(new Point(0,0),source).Y;}
    static double RowHeight(SourceEditor source,int line){var view=source.TextArea.TextView;return view.GetVisualTopByDocumentLine(line+1)-view.GetVisualTopByDocumentLine(line);}
    static void Settle(int milliseconds){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        do{Pump();System.Threading.Thread.Sleep(10);}while(watch.ElapsedMilliseconds<milliseconds);
        Pump();
    }
    static bool WaitRow(SourceEditor source,int line,double height){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(RowHeight(source,line)<height&&watch.ElapsedMilliseconds<5000){Pump();System.Threading.Thread.Sleep(10);}
        return RowHeight(source,line)>=height;
    }
    static void Repeat(StringBuilder text,string name,int count){for(int i=0;i<count;i++)text.Append(name).Append(' ').Append(i).Append("\n\n");}
    static SourceEditor LoadHoldText(MainWindow window,string text){
        Invoke(window,"SetLiveMode",false);Invoke(window,"SetText",text);window.SetMode(true);Pump();
        return ReadField<SourceEditor>(window,"source");
    }
    // Puts the caret row at a share of the viewport; 1 is the last fully visible row.
    static void PutCaret(MainWindow window,int offset,double height){
        var source=ReadField<SourceEditor>(window,"source");
        int line=source.Document.GetLineByOffset(offset).LineNumber;
        source.Select(offset,0);UserActs(source);
        source.ScrollToLine(line-1);window.UpdateLayout();Pump();
        for(int round=0;round<6;round++){
            double wantedOffset=Math.Min(height*source.ViewportHeight,Math.Max(0,source.ViewportHeight-24));
            source.ScrollToVerticalOffset(Math.Max(0,RowEdge(source,line,false)-wantedOffset));window.UpdateLayout();Pump();
            if(!CaretRow(source).IsEmpty)break;
        }
        for(int round=0;round<3;round++){
            Rect row=CaretRow(source);
            if(row.IsEmpty)break;
            double wanted=ViewTop(source)+Math.Min(height*source.ViewportHeight,source.ViewportHeight-row.Height);
            source.ScrollToVerticalOffset(Math.Max(0,source.VerticalOffset+row.Top-wanted));window.UpdateLayout();Pump();
        }
    }
    // A row that became taller than the space left under it moves up by exactly the part that would be cut.
    static void CheckHeldCaret(MainWindow window,Action<string,bool,string> check,string name,int picture,double grown,Action change){
        var source=ReadField<SourceEditor>(window,"source");
        Rect before=CaretRow(source);bool late=true;double offset=source.VerticalOffset;
        MarkdownLivePreview.ProbeImageDecodeDelay=picture>0?400:0;
        try{change();if(picture>0)late=WaitRow(source,picture,grown);}
        finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
        Settle(600);
        Rect after=CaretRow(source);
        double bottom=ViewTop(source)+source.ViewportHeight,cut=after.IsEmpty?0:Math.Max(0,before.Top+after.Height-bottom);
        check(name,late&&!before.IsEmpty&&!after.IsEmpty&&Math.Abs(after.Top-(before.Top-cut))<=1.5,
            "caret row="+before.Top.ToString("0.0")+"+"+before.Height.ToString("0.0")+" -> "+after.Top.ToString("0.0")+"+"+after.Height.ToString("0.0")+", view bottom="+bottom.ToString("0.0")+
            ", late picture row="+(picture>0?RowHeight(source,picture).ToString("0.0"):"none")+", offset="+offset.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0"));
    }
    static void CheckViewHold(MainWindow window,string outDir,string tall,Action<string,bool,string> check){
        var files=new System.Collections.Generic.List<string>();
        try{
            files.Add(Path.Combine(outDir,"livesync-late.png"));WriteImage(files[0],200,160);
            for(int i=0;i<8;i++){files.Add(Path.Combine(outDir,"livesync-large-"+i+".png"));WriteImage(files[i+1],1400,1400);}
            CheckHoldPictures(window,tall,check);
            CheckHoldTables(window,tall,check);
            CheckHoldDefinitions(window,check);
            CheckHoldLargePictures(window,check);
            CheckHoldTypewriter(window,check);
            CheckHoldDocumentTop(window,check);
            CheckHoldTabSwitch(window,check);
            CheckHoldGivesWay(window,tall,check);
            CheckHoldFenceCaretGuard(window,tall,check);
            CheckHoldHeadingMarkStyle(window,check);
            CheckTypewriterTabSwitchKeepsScroll(window,check);
        }finally{
            foreach(string file in files)try{if(File.Exists(file))File.Delete(file);}catch(IOException ex){check("hold cleanup",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
        }
    }
    static void CheckHoldPictures(MainWindow window,string tall,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![one](livesync-large-0.png)\n\n![two](").Append(tall).Append(")\n\nBelow pictures\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int below=LineOf(source,"Below pictures");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,.8);
        CheckHeldCaret(window,check,"hold.caret-below-two-late-pictures",below-2,300,delegate{SetSourceView(window,false);});

        text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![late](").Append(tall).Append(')');for(int i=0;i<400;i++)text.Append(" word").Append(i);
        text.Append("\n\n");Repeat(text,"After",60);
        source=LoadHoldText(window,text.ToString());
        SetSourceView(window,true);
        int inside=source.Document.Text.IndexOf(" word300",StringComparison.Ordinal)+3,line=source.Document.GetLineByOffset(inside).LineNumber;
        PutCaret(window,inside,.6);
        CheckHeldCaret(window,check,"hold.late-picture-and-caret-on-one-wrapped-line",line,RowHeight(source,line)+300,delegate{SetSourceView(window,false);});
    }
    static void CheckHoldTables(MainWindow window,string tall,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("| pic | text |\n| --- | --- |\n| ![cell](").Append(tall).Append(") |");for(int i=0;i<60;i++)text.Append(" word").Append(i);
        text.Append(" |\n\nBelow picture table\n\n");Repeat(text,"Middle",60);
        text.Append("| a | b |\n| --- | --- |\n");
        for(int i=0;i<12;i++)text.Append("| row ").Append(i).Append(" | ").Append(new string('가',90)).Append(" |\n");
        text.Append("\nBelow plain table\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int picture=LineOf(source,"Below picture table"),plain=LineOf(source,"Below plain table");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(picture).Offset,.8);
        CheckHeldCaret(window,check,"hold.caret-below-table-with-late-picture",picture-2,150,delegate{SetSourceView(window,false);});
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(plain).Offset,.8);
        CheckHeldCaret(window,check,"hold.caret-below-twelve-row-table",0,0,delegate{SetSourceView(window,false);});

        text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![late](").Append(tall).Append(")\n\n<table>\n<tr><th>Name</th><th>Value</th></tr>\n");
        for(int i=0;i<4;i++)text.Append("<tr><td>cell ").Append(i).Append("</td><td>value</td></tr>\n");
        text.Append("</table>\n\n");Repeat(text,"After",60);
        source=LoadHoldText(window,text.ToString());
        int table=LineOf(source,"<table>"),row=LineOf(source,"<tr><td>cell 2</td><td>value</td></tr>");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(row).Offset+9,.3);
        bool folded=false;
        CheckHeldCaret(window,check,"hold.caret-inside-html-table-to-reading",table-2,300,delegate{
            window.SetMode(false);Pump();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!folded&&watch.ElapsedMilliseconds<5000){
                var shown=source.TextArea.TextView.GetVisualLine(row);folded=shown!=null&&shown.FirstDocumentLine.LineNumber<row;
                Pump();System.Threading.Thread.Sleep(10);
            }
        });
        check("hold.fixture-html-table-drawn-in-reading",folded,"table row "+row+" folded into the table at "+table+"="+folded);
        window.SetMode(true);Pump();
    }
    static void CheckHoldDefinitions(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        for(int i=0;i<400;i++)text.Append("[ref").Append(i).Append("]: https://example.com/").Append(i).Append('\n');
        text.Append("\nBelow definitions\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int below=LineOf(source,"Below definitions");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,.8);
        CheckHeldCaret(window,check,"hold.caret-below-link-definitions-in-basic",0,0,delegate{SetSourceView(window,false);});
        CheckHeldCaret(window,check,"hold.caret-below-link-definitions-in-source",0,0,delegate{SetSourceView(window,true);});
        SetSourceView(window,false);
    }
    static void CheckHoldLargePictures(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",30);
        for(int i=0;i<8;i++)text.Append("![large](livesync-large-").Append(i).Append(".png)\n\n");
        text.Append("Below large pictures\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int below=LineOf(source,"Below large pictures"),drawn=0;
        for(int line=below-16;line<below;line+=2){PutOnTop(window,line);if(WaitRow(source,line,300))drawn++;}
        check("hold.fixture-large-pictures-scrolled-through",drawn==8,"drawn="+drawn);
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,1);
        CheckHeldCaret(window,check,"hold.caret-on-last-row-below-large-pictures-to-live",below-2,300,delegate{Invoke(window,"SetLiveMode",true);});
        CheckHeldCaret(window,check,"hold.caret-on-last-row-below-large-pictures-to-source",0,0,delegate{SetSourceView(window,true);});
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,1);
        CheckHeldCaret(window,check,"hold.caret-on-last-row-below-large-pictures-from-source",below-2,300,delegate{SetSourceView(window,false);});
        Invoke(window,"SetLiveMode",false);Pump();
    }
    static void CheckHoldTypewriter(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("See [link](https://example.com/").Append(new string('q',3000)).Append(") here.\n\nLast line");
        var source=LoadHoldText(window,text.ToString());
        try{
            source.Select(source.Document.TextLength,0);UserActs(source);
            window.FocusProbeSet(false,true,false);Pump();Pump();
            CheckHeldCaret(window,check,"hold.typewriter-last-line-below-long-link-in-source",0,0,delegate{SetSourceView(window,true);});
            CheckHeldCaret(window,check,"hold.typewriter-last-line-below-long-link-in-basic",0,0,delegate{SetSourceView(window,false);});
        }finally{window.FocusProbeSet(false,false,false);Pump();}
    }
    static void CheckHoldDocumentTop(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder();
        for(int i=0;i<12;i++)text.Append("# Heading ").Append(i).Append('\n');
        for(int i=0;i<80;i++)text.Append("Body ").Append(i).Append('\n');
        var source=LoadHoldText(window,text.ToString());
        SetSourceView(window,true);
        UserActs(source);source.ScrollToVerticalOffset(0);window.UpdateLayout();Pump();
        var view=source.TextArea.TextView;view.EnsureVisualLines();int last=0;
        foreach(var visual in view.VisualLines)if(visual.VisualTop+visual.Height<=source.VerticalOffset+source.ViewportHeight+.5)last=visual.LastDocumentLine.LineNumber;
        source.Select(source.Document.GetLineByNumber(last).Offset,0);Pump();
        check("hold.fixture-document-stays-at-the-top",last>12&&source.VerticalOffset<.5,"last row="+last+", offset="+source.VerticalOffset.ToString("0.0"));
        CheckHeldCaret(window,check,"hold.caret-on-last-row-at-document-top",0,0,delegate{SetSourceView(window,false);});
    }
    static void CheckHoldTabSwitch(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![late](livesync-late.png)\n\nBelow late picture\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int below=LineOf(source,"Below late picture");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,.6);
        SetSourceView(window,false);
        bool drawn=WaitRow(source,below-2,120),late;Settle(300);
        double offset=source.VerticalOffset;
        object tab=ReadField<object>(window,"activeDocument");
        Invoke(window,"CreateTab");Pump();
        MarkdownLivePreview.ProbeImageDecodeDelay=400;
        try{Invoke(window,"SelectTabForSwitch",tab,null);Pump();late=WaitRow(source,below-2,120);}
        finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
        Settle(600);
        check("hold.tab-switch-keeps-the-exact-offset",drawn&&late&&Object.ReferenceEquals(source,ReadField<SourceEditor>(window,"source"))&&Math.Abs(source.VerticalOffset-offset)<=.5,
            "offset="+offset.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0")+", picture row="+RowHeight(source,below-2).ToString("0.0"));
    }
    static void CheckHoldGivesWay(MainWindow window,string tall,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![late](").Append(tall).Append(")\n\nBelow picture\n\n");Repeat(text,"Middle",60);
        text.Append("# Outline target\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int below=LineOf(source,"Below picture"),target=source.Document.GetLineByNumber(LineOf(source,"# Outline target")).Offset;
        SetSourceView(window,true);
        source.Select(target,0);PutOnTop(window,below-6);
        bool away=!(bool)Invoke(window,"CaretLineOnScreen"),shown;double landed;
        MarkdownLivePreview.ProbeImageDecodeDelay=400;
        try{
            SetSourceView(window,false);Invoke(window,"SelectOutlineOffset",source.CaretIndex);Pump();
            shown=(bool)Invoke(window,"CaretLineOnScreen");landed=source.VerticalOffset;Settle(1200);
        }finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
        check("hold.outline-jump-to-the-same-caret-wins",away&&shown&&(bool)Invoke(window,"CaretLineOnScreen")&&Math.Abs(source.VerticalOffset-landed)<=.5,
            "caret off screen before="+away+", shown after jump="+shown+", offset="+landed.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0"));

        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(below).Offset,.4);
        bool late;double wheeled;
        MarkdownLivePreview.ProbeImageDecodeDelay=400;
        try{
            SetSourceView(window,false);
            source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,120) {RoutedEvent=Mouse.PreviewMouseWheelEvent});Pump();
            wheeled=source.VerticalOffset;late=WaitRow(source,below-2,300);
        }finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
        Settle(600);
        check("hold.wheel-stops-all-correction",late&&Math.Abs(source.VerticalOffset-wheeled)<=.5,
            "offset after wheel="+wheeled.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0")+", picture row="+RowHeight(source,below-2).ToString("0.0"));
    }
    static void CheckHoldFenceCaretGuard(MainWindow window,string tall,Action<string,bool,string> check){
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",60);
        text.Append("![late](").Append(tall).Append(")\n\n```js\nlet value = 1;\nlet other = 2;\n```\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        int fence=LineOf(source,"```js");
        SetSourceView(window,true);
        PutCaret(window,source.Document.GetLineByNumber(fence).Offset+1,.6);
        bool heldDuring=false,late=false;
        Rect landed=Rect.Empty,after=Rect.Empty;
        double offsetLanded=0;
        MarkdownLivePreview.ProbeImageDecodeDelay=400;
        try{
            SetSourceView(window,false);
            heldDuring=MainWindow.ViewHeld(source);
            landed=source.GetRectFromCharacterIndex(source.CaretIndex);
            offsetLanded=source.VerticalOffset;
            late=WaitRow(source,fence-2,300);
        }finally{MarkdownLivePreview.ProbeImageDecodeDelay=0;}
        Settle(600);
        after=source.GetRectFromCharacterIndex(source.CaretIndex);
        check("n14 hold.caret-on-code-fence-survives-late-image",
            late&&!landed.IsEmpty&&!after.IsEmpty&&Math.Abs(after.Top-landed.Top)<=1.5,
            "landed="+landed.Top.ToString("0.0")+" -> "+after.Top.ToString("0.0")+", offset="+offsetLanded.ToString("0.0")+" -> "+source.VerticalOffset.ToString("0.0")+", picture="+RowHeight(source,fence-2).ToString("0.0"));
        check("n14 hold.view-hold-remained-active-on-code-fence",heldDuring,"held="+heldDuring);
    }
    static void CheckHoldHeadingMarkStyle(MainWindow window,Action<string,bool,string> check){
        int oldStyle=ReadField<int>(window,"headingMarkStyle");
        var text=new StringBuilder("Start\n\n");Repeat(text,"Before",40);
        text.Append("<table>\n<tr><th>A</th><th>B</th></tr>\n<tr><td>1</td><td>2</td></tr>\n</table>\n\n");
        text.Append("$$\nx^2 + y^2 = z^2\n$$\n\n");
        for(int i=0;i<30;i++)text.Append("[ref").Append(i).Append("]: https://example.com/").Append(i).Append('\n');
        text.Append("\n# Target Heading\n\nBelow heading\n\n");Repeat(text,"After",60);
        var source=LoadHoldText(window,text.ToString());
        try{
            Invoke(window,"SetLiveMode",true);Pump();
            int below=LineOf(source,"Below heading");
            PutCaret(window,source.Document.GetLineByNumber(below).Offset,.5);
            double before=CaretRow(source).Top;
            bool ok=true;var detail=new StringBuilder("top="+before.ToString("0.0"));
            foreach(int style in new[]{1,2,0}){
                Invoke(window,"SetHeadingMarkStyle",style);window.UpdateLayout();Pump();Settle(150);
                double now=CaretRow(source).Top;
                detail.Append(" -> ").Append(now.ToString("0.0"));
                ok&=Math.Abs(now-before)<=1.5;
            }
            check("n56 heading-mark-style-keeps-view-position",ok,detail.ToString());
        }finally{
            Invoke(window,"SetHeadingMarkStyle",oldStyle);Invoke(window,"SetLiveMode",false);Pump();
        }
    }
    static void CheckTypewriterTabSwitchKeepsScroll(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder();
        for(int i=0;i<140;i++)text.Append("Typewriter line ").Append(i).Append("\n\n");
        var source=LoadHoldText(window,text.ToString());
        object tabA=ReadField<object>(window,"activeDocument");
        try{
            source.Select(source.Document.GetLineByNumber(10).Offset,0);
            window.FocusProbeSet(false,true,false);Pump();Settle(150);
            UserActs(source);
            double target=Math.Max(0,RowEdge(source,100,false));
            source.ScrollToVerticalOffset(target);window.UpdateLayout();Pump();
            double scrolled=source.VerticalOffset;
            Invoke(window,"CreateTab");Pump();
            Invoke(window,"SelectTabForSwitch",tabA,null);Pump();Settle(200);
            double after=source.VerticalOffset;
            check("n18 typewriter-tab-switch-keeps-scrolled-position",scrolled>200&&Math.Abs(after-scrolled)<=1.5,
                "offset="+scrolled.ToString("0.0")+" -> "+after.ToString("0.0"));
        }finally{
            window.FocusProbeSet(false,false,false);Pump();
        }
    }
    static string PlainLineStartCaret(string markdown,string line){
        string plain=new MarkdownPlainText.ModeSource(markdown).Plain(null);
        int caret=MainWindow.LivePlainCaret(markdown,markdown.IndexOf(line,StringComparison.Ordinal),null,plain);
        bool ok=caret>=0&&caret<=plain.Length&&(caret==0||plain[caret-1]=='\n')&&String.CompareOrdinal(plain,caret,line,0,line.Length)==0;
        return ok?null:caret+" in \""+plain.Replace("\n","\\n")+"\"";
    }
    static void CheckTransitionAfterTabSwitch(MainWindow window,Action<string,bool,string> check){
        Invoke(window,"BeginViewTransition");
        var mask=ReadField<Canvas>(window,"transitionMask");
        var area=ReadField<Grid>(window,"area");
        bool first=mask!=null&&area.Children.Contains(mask);
        Invoke(window,"EndViewTransition",false);Pump();
        Invoke(window,"CreateTab");Pump();
        bool detached=mask!=null&&!area.Children.Contains(mask);
        Invoke(window,"BeginViewTransition");
        bool attached=mask!=null&&area.Children.Contains(mask)&&mask.Visibility==Visibility.Visible;
        check("r18-08 transition mask reattaches after tab switch",first&&detached&&attached,
            "first="+first+", detached="+detached+", reattached="+attached);
        Invoke(window,"EndViewTransition",false);Pump();
    }
    static void CheckHorizontalClamp(MainWindow window,Action<string,bool,string> check){
        Invoke(window,"SetWrap",false);
        Invoke(window,"SetText",new string('W',400));Pump();
        var source=ReadField<SourceEditor>(window,"source");
        source.Select(150,0);Pump();
        var view=source.TextArea.TextView;
        Rect rect=source.GetRectFromCharacterIndex(source.CaretIndex);
        double left=view.TranslatePoint(new Point(0,0),source).X;
        double right=view.TranslatePoint(new Point(view.ActualWidth,0),source).X;
        if(!rect.IsEmpty)source.ScrollToHorizontalOffset(Math.Max(0,source.HorizontalOffset+rect.Left-(left+right)/2));
        window.UpdateLayout();Pump();
        rect=source.GetRectFromCharacterIndex(source.CaretIndex);
        left=view.TranslatePoint(new Point(0,0),source).X;
        right=view.TranslatePoint(new Point(view.ActualWidth,0),source).X;
        double before=source.HorizontalOffset;
        bool visible=!rect.IsEmpty&&rect.Left>=left&&rect.Right<=right&&before>0;
        double spacing=ReadField<double>(window,"linePercent");
        Invoke(window,"SetLinePercent",spacing==150?125.0:150.0);Pump();
        double afterSpacing=source.HorizontalOffset;
        Rect spacingRect=source.GetRectFromCharacterIndex(source.CaretIndex);
        double size=ReadField<double>(window,"fontSize");
        Invoke(window,"SetBaseFont",ReadField<string>(window,"family"),size>8?size-1:size+1);Pump();
        double afterSize=source.HorizontalOffset;
        Rect sizeRect=source.GetRectFromCharacterIndex(source.CaretIndex);
        left=view.TranslatePoint(new Point(0,0),source).X;
        right=view.TranslatePoint(new Point(view.ActualWidth,0),source).X;
        check("r21-05 visible caret keeps horizontal offset through settings",visible&&!spacingRect.IsEmpty&&spacingRect.Left>=left&&spacingRect.Right<=right&&
            !sizeRect.IsEmpty&&sizeRect.Left>=left&&sizeRect.Right<=right&&Math.Abs(afterSpacing-before)<.5&&Math.Abs(afterSize-afterSpacing)<.5,
            "initial caret="+rect+", spacing caret="+spacingRect+", size caret="+sizeRect+", viewport="+left+".."+right+", offset="+before+" -> "+afterSpacing+" -> "+afterSize);
    }
    static void CheckOverflowSubmenu(MainWindow window,Action<string,bool,string> check){
        var menu=ReadField<ContextMenu>(window,"ribbonOverflowMenu");
        var item=new MenuItem {Header="probe"};item.Items.Add(new MenuItem {Header="child"});
        menu.Items.Add(item);
        Invoke(window,"HookOverflowSubmenu",item);
        try{
            menu.PlacementTarget=ReadField<SourceEditor>(window,"source");menu.IsOpen=true;Pump();
            item.IsSubmenuOpen=true;Pump();
            var popup=(System.Windows.Controls.Primitives.Popup)Invoke(window,"OverflowSubmenuPopup",item);
            object state=null;
            if(popup!=null){
                object states=ReadStatic<object>("overflowSubmenuStates");
                object[] lookup={popup,null};
                if((bool)states.GetType().GetMethod("TryGetValue").Invoke(states,lookup))state=lookup[1];
            }
            int firstRuns=state==null?0:(int)state.GetType().GetField("DropRuns",Members).GetValue(state);
            double firstOffset=popup==null?Double.NaN:popup.VerticalOffset;
            bool firstOpen=popup!=null&&popup.IsOpen;
            item.IsSubmenuOpen=false;Pump();
            if(popup!=null)popup.VerticalOffset=firstOffset+50;
            item.IsSubmenuOpen=true;Pump();
            int secondRuns=state==null?0:(int)state.GetType().GetField("DropRuns",Members).GetValue(state);
            double secondOffset=popup==null?Double.NaN:popup.VerticalOffset;
            bool reopened=popup!=null&&popup.IsOpen;
            check("r22-09 first opening and reopening run submenu placement",firstOpen&&firstRuns>0&&reopened&&secondRuns>firstRuns&&Math.Abs(secondOffset-firstOffset)<.5,
                "first open="+firstOpen+", reopened="+reopened+", placement runs="+firstRuns+" -> "+secondRuns+", offsets="+firstOffset+" -> "+secondOffset);
        }finally{item.IsSubmenuOpen=false;menu.IsOpen=false;menu.Items.Remove(item);Pump();}
    }
    static void CheckFencedCodeLimits(MainWindow window,Action<string,bool,string> check){
        // A valid keyword at the visible start would be colored without the length guard.
        const string keyword="return";
        int limit=Math.Min(MarkdownLivePreview.ParseLimit,LongLineWindow.Threshold);
        string atLimit=keyword+" "+new string('x',limit-keyword.Length-1);
        string fixture="```js\n"+atLimit+"\n"+atLimit+"x\n```\n";
        foreach(bool live in new[]{false,true}){
            Invoke(window,"SetLiveMode",live);Pump();
            Invoke(window,"SetText",fixture);Pump();
            var source=ReadField<SourceEditor>(window,"source");
            var session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var view=source.TextArea.TextView;
            source.Select(source.Document.GetLineByNumber(3).Offset+1,0);
            Pump();
            var expected=session==null?null:LiveCodeHighlight.TokenBrush(LiveCodeHighlight.TokenKind.Keyword,session.Options.Dark);
            var normalInk=CodeLineStartInk(view.GetOrConstructVisualLine(source.Document.GetLineByNumber(2)),2);
            var longInk=CodeLineStartInk(view.GetOrConstructVisualLine(source.Document.GetLineByNumber(3)),3);
            check((live?"live":"basic")+" fenced code respects the line-coloring limit",
                expected!=null&&Object.ReferenceEquals(normalInk,expected)&&longInk!=null&&!Object.ReferenceEquals(longInk,expected)&&source.Document.Text==fixture,
                "boundary colored="+(expected!=null&&Object.ReferenceEquals(normalInk,expected))+", over-limit plain="+(longInk!=null&&!Object.ReferenceEquals(longInk,expected)));
        }
        var dense=new StringBuilder();
        for(int i=0;i<512;i++)dense.Append("1,");
        int count=LiveCodeHighlight.Tokens(dense.ToString(),"json").Count;
        check("dense fenced code bounds visual splits",count==256,"colored tokens="+count);
        // R41-02: editing opener language recolors visible body lines; single-edit setext swap updates heading level.
        Invoke(window,"SetLiveMode",true);Pump();
        Invoke(window,"SetText","```\nreturn 1;\n```\n");Pump();
        {
            var source=ReadField<SourceEditor>(window,"source");
            var session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var view=source.TextArea.TextView;
            view.EnsureVisualLines();Pump();
            var keywordBrush=session==null?null:LiveCodeHighlight.TokenBrush(LiveCodeHighlight.TokenKind.Keyword,session.Options.Dark);
            var beforeBrush=CodeLineStartInk(view.GetVisualLine(2),2);
            source.Document.Insert(3,"js");Pump();view.EnsureVisualLines();Pump();
            var afterAdd=CodeLineStartInk(view.GetVisualLine(2),2);
            source.Document.Remove(3,2);Pump();view.EnsureVisualLines();Pump();
            var afterRemove=CodeLineStartInk(view.GetVisualLine(2),2);
            check("R41-02 live fence language edit recolors body immediately",
                keywordBrush!=null&&!Object.ReferenceEquals(beforeBrush,keywordBrush)
                &&Object.ReferenceEquals(afterAdd,keywordBrush)&&!Object.ReferenceEquals(afterRemove,keywordBrush),
                "before="+Object.ReferenceEquals(beforeBrush,keywordBrush)+", add="+Object.ReferenceEquals(afterAdd,keywordBrush)+", remove="+Object.ReferenceEquals(afterRemove,keywordBrush));
            Invoke(window,"SetText","Heading\n===\n");Pump();view.EnsureVisualLines();Pump();
            int hBefore=session.Info(source.Document.GetLineByNumber(1)).Heading;
            var ul=source.Document.GetLineByNumber(2);
            source.Document.Replace(ul.Offset,ul.Length,"---");Pump();view.EnsureVisualLines();Pump();
            int hAfter=session.Info(source.Document.GetLineByNumber(1)).Heading;
            check("R41-02 single-edit setext underline swap updates heading level",
                hBefore==1&&hAfter==2,"before="+hBefore+", after="+hAfter);
            // R42-01: structural edits to quote/HTML containers invalidate cached LineInfo on visible lines below.
            Invoke(window,"SetText","First\nSecond\n");Pump();view.EnsureVisualLines();Pump();
            bool lazyBefore=session.Info(source.Document.GetLineByNumber(2)).LazyQuote;
            source.Document.Insert(0,"> ");Pump();view.EnsureVisualLines();Pump();
            bool lazyAfter=session.Info(source.Document.GetLineByNumber(2)).LazyQuote;
            check("R42-01 quote edit updates lazy quote below",!lazyBefore&&lazyAfter,"before="+lazyBefore+", after="+lazyAfter);
            Invoke(window,"SetText","<div>\nBody\n</div>\n");Pump();view.EnsureVisualLines();Pump();
            int alignBefore=session.Info(source.Document.GetLineByNumber(2)).HtmlAlign;
            source.Document.Replace(0,5,"<div align=\"center\">");Pump();view.EnsureVisualLines();Pump();
            int alignAfter=session.Info(source.Document.GetLineByNumber(2)).HtmlAlign;
            check("R42-01 div align edit updates visible line below",alignBefore==0&&alignAfter==1,"before="+alignBefore+", after="+alignAfter);
            Invoke(window,"SetText","<p>\nBody\n</p>\n");Pump();view.EnsureVisualLines();Pump();
            bool preBefore=session.Info(source.Document.GetLineByNumber(2)).HtmlInPre;
            source.Document.Replace(0,3,"<pre>");Pump();view.EnsureVisualLines();Pump();
            bool preAfter=session.Info(source.Document.GetLineByNumber(2)).HtmlInPre;
            check("R42-01 pre edit updates visible line below",!preBefore&&preAfter,"before="+preBefore+", after="+preAfter);
            Invoke(window,"SetText","<p>\nBody\n</p>\n");Pump();view.EnsureVisualLines();Pump();
            int bqBefore=session.Info(source.Document.GetLineByNumber(2)).HtmlQuote;
            source.Document.Replace(0,3,"<blockquote>");Pump();view.EnsureVisualLines();Pump();
            int bqAfter=session.Info(source.Document.GetLineByNumber(2)).HtmlQuote;
            check("R42-01 blockquote edit updates visible line below",bqBefore==0&&bqAfter==1,"before="+bqBefore+", after="+bqAfter);
            // R43-07: breaking an adjacent js block's closing fence redraws the former python body with js colors.
            Invoke(window,"SetText","```js\nlet a=1;\n```\n```python\n# note\n```\n");Pump();view.EnsureVisualLines();Pump();
            var commentBrush=session==null?null:LiveCodeHighlight.TokenBrush(LiveCodeHighlight.TokenKind.Comment,session.Options.Dark);
            var pyBefore=CodeLineStartInk(view.GetVisualLine(5),5);
            var closeFence=source.Document.GetLineByNumber(3);
            source.Document.Insert(closeFence.EndOffset,"x");Pump();view.EnsureVisualLines();Pump();
            var pyAfter=CodeLineStartInk(view.GetVisualLine(5),5);
            check("R43-07 adjacent fence merge redraws former python body without stale comment color",
                commentBrush!=null&&Object.ReferenceEquals(pyBefore,commentBrush)&&!Object.ReferenceEquals(pyAfter,commentBrush),
                "before="+Object.ReferenceEquals(pyBefore,commentBrush)+", after="+Object.ReferenceEquals(pyAfter,commentBrush));
            // R44-03: one-line <details><summary>...</summary> folds and omits raw <details> in plain text.
            Invoke(window,"SetText","<details><summary>제목</summary>\n본문\n</details>\n");Pump();view.EnsureVisualLines();Pump();
            var detLine1=source.Document.GetLineByNumber(1);
            var detInfo=session.Info(detLine1);
            string detPlain=MarkdownPlainText.Convert("<details><summary>제목</summary>\n본문\n</details>\n");
            check("R44-03 one-line details summary folds and strips raw tag in plain text",
                detInfo.SummaryStart==0&&detInfo.HtmlDetailDepth==1&&session.DetailsBelow(detLine1)!=null&&detPlain.IndexOf("<details>",StringComparison.Ordinal)<0,
                "sum="+detInfo.SummaryStart+", depth="+detInfo.HtmlDetailDepth+", folded="+(session.DetailsBelow(detLine1)!=null)+", plain="+detPlain.Replace("\n","\\n"));
            // R44-09: inserting >200 lines above an HTML container keeps HtmlStart position-independent.
            Invoke(window,"SetText","<details open>\n<summary>t</summary>\nbody\n</details>\n");Pump();view.EnsureVisualLines();Pump();
            var prefix210=new System.Text.StringBuilder();
            for(int k=0;k<210;k++)prefix210.Append("pad ").Append(k).Append('\n');
            source.Document.Insert(0,prefix210.ToString());Pump();view.EnsureVisualLines();Pump();
            var shiftedBody=source.Document.GetLineByNumber(213);
            source.Document.Insert(shiftedBody.EndOffset,"!");Pump();view.EnsureVisualLines();Pump();
            int shiftedDepth=session.Info(source.Document.GetLineByNumber(213)).HtmlDetailDepth;
            check("R44-09 HTML container survives >200 lines inserted above",shiftedDepth==1,"depth="+shiftedDepth);
            // R44-10: rebuilding a row of an LRU-evicted small table inside LayoutRow does not throw.
            var manyTables=new System.Text.StringBuilder();
            for(int t=0;t<20;t++)manyTables.Append("| H").Append(t).Append(" | B |\n| --- | --- |\n| r").Append(t).Append(" | v |\n\n");
            Invoke(window,"SetText",manyTables.ToString());Pump();view.EnsureVisualLines();Pump();
            bool tableEvictOk=true;string tableEvictErr="";
            try{
                for(int t=0;t<20;t++)session.LayoutRow(session.Info(source.Document.GetLineByNumber(t*4+1)),false);
                var firstTableRow3=source.Document.GetLineByNumber(3);
                source.Document.Insert(firstTableRow3.Offset+2,"x");Pump();view.EnsureVisualLines();Pump();
            }catch(Exception ex){tableEvictOk=false;tableEvictErr=ex.GetType().Name+": "+ex.Message;}
            check("R44-10 evicted small table rebuild defers redraw safely",tableEvictOk,tableEvictErr);

            // R45-01: MD->TXT caret inside inline formatting stays on exact plain character.
            int boldCaret=MainWindow.LivePlainCaret("**bold** tail",4,null,"bold tail");
            int linkCaret=MainWindow.LivePlainCaret("[click](https://example.com) tail",3,null,"click tail");
            check("R45-01 LivePlainCaret keeps exact caret inside bold and link",boldCaret==2&&linkCaret==2,
                "boldCaret="+boldCaret+", linkCaret="+linkCaret);
            int lsLf=MainWindow.LivePlainCaret("ab\ncd",3);
            int lsCrlf=MainWindow.LivePlainCaret("ab\r\ncd",4);
            int lsBlank=MainWindow.LivePlainCaret("ab\n\ncd",3);
            int lsHead=MainWindow.LivePlainCaret("# ab\ncd",5);
            int lsInline=MainWindow.LivePlainCaret("a **b**\ncd",8);
            int lsHeadCrlf=MainWindow.LivePlainCaret("# ab\r\ncd",6);
            int lsFence=MainWindow.LivePlainCaret("```\na\nb\n```",6);
            check("rev280 LivePlainCaret preserves exact line-start offsets",
                lsLf==3&&lsCrlf==3&&lsBlank==3&&lsHead==3&&lsInline==4&&lsHeadCrlf==3&&lsFence==2,
                "lf="+lsLf+" crlf="+lsCrlf+" blank="+lsBlank+" head="+lsHead+" inline="+lsInline+" headCrlf="+lsHeadCrlf+" fence="+lsFence);
            string tocCaret=PlainLineStartCaret("[toc]\n\n# A\n\nab","ab");
            string refCaret=PlainLineStartCaret("[a][r]\n\ncd\n\n[r]: http://x","cd");
            string crCaret=PlainLineStartCaret("# ab\rcd","cd");
            check("B28 LivePlainCaret line start with toc, trailing reference and CR-only lines",tocCaret==null&&refCaret==null&&crCaret==null,
                "toc="+tocCaret+" ref="+refCaret+" cr="+crCaret);
            string codeLabel=new MarkdownPlainText.ModeSource("[see <code>[0,1)</code>](u)").Plain(null);
            check("A2 ProtectEscapes scans link label with html code brackets",codeLabel.IndexOf("see [0,1)",StringComparison.Ordinal)>=0,"plain="+codeLabel);

            // R45-02: Link reference definition is recognized as outline-structural text.
            check("R45-02 PossibleLinkDefinitionText matches link def and excludes footnote",
                MarkdownLivePreview.PossibleLinkDefinitionText("[ref]: https://example.com")&&!MarkdownLivePreview.PossibleLinkDefinitionText("[^1]: note"),
                "link="+MarkdownLivePreview.PossibleLinkDefinitionText("[ref]: https://example.com")+", note="+MarkdownLivePreview.PossibleLinkDefinitionText("[^1]: note"));

            // R45-04: Basic view unclosed fence opener selection can be edited or replaced with DateTime.
            Invoke(window,"SetLiveMode",false);
            Invoke(window,"SetText","intro\n```python\ncode line");Pump();
            var r45Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var openerLine=source.Document.GetLineByNumber(2);
            int langStart=openerLine.Offset+3;
            source.Select(langStart,6);Pump();
            var dtOutcome=r45Session.TryGuardedReplace(langStart,6,"2026-12-07",MarkdownLivePreview.EditOrigin.DateTime);
            var delOutcome=r45Session.TryGuardedReplace(openerLine.Offset,openerLine.Length,"",MarkdownLivePreview.EditOrigin.Backspace);
            check("R45-04 unclosed fence opener allows selection edit and DateTime in basic view",
                dtOutcome!=MarkdownLivePreview.GuardOutcome.Refused&&delOutcome!=MarkdownLivePreview.GuardOutcome.Refused,
                "dt="+dtOutcome+", del="+delOutcome);

            // R50-01: <ol reversed> middle item edit is not refused by StructureGate.
            Invoke(window,"SetLiveMode",true);
            Invoke(window,"SetText","<ol reversed>\n<li>a</li>\n<li>b</li>\n<li>c</li>\n</ol>");Pump();
            var r50Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var r50Mid=source.Document.GetLineByNumber(3);
            source.Select(r50Mid.Offset,r50Mid.TotalLength);Pump();
            var r50Del=r50Session.TryGuardedReplace(r50Mid.Offset,r50Mid.TotalLength,"",MarkdownLivePreview.EditOrigin.Delete);
            check("R50-01 reversed ol middle item delete is not refused by StructureGate",
                r50Del!=MarkdownLivePreview.GuardOutcome.Refused,"outcome="+r50Del);

            // R50-02: Nested <ol reversed> inside <details> updates countdown after adding an item.
            Invoke(window,"SetText","<details>\n<ol reversed>\n<li>a</li>\n<li>b</li>\n</ol>\n</details>");Pump();
            r50Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long nBefore1=r50Session.Info(source.Document.GetLineByNumber(3)).HtmlListNumber;
            long nBefore2=r50Session.Info(source.Document.GetLineByNumber(4)).HtmlListNumber;
            source.Document.Insert(source.Document.GetLineByNumber(4).EndOffset,"\n<li>c</li>");Pump();
            long nAfter1=r50Session.Info(source.Document.GetLineByNumber(3)).HtmlListNumber;
            long nAfter2=r50Session.Info(source.Document.GetLineByNumber(4)).HtmlListNumber;
            long nAfter3=r50Session.Info(source.Document.GetLineByNumber(5)).HtmlListNumber;
            check("R50-02 nested reversed ol inside details recalculates countdown on item insert",
                nBefore1==2&&nBefore2==1&&nAfter1==3&&nAfter2==2&&nAfter3==1,
                "before="+nBefore1+","+nBefore2+" after="+nAfter1+","+nAfter2+","+nAfter3);

            // R53-S3: <ol reversed> shares MathOpenAt / HtmlTableOpenAt rules (blank line in $$ and multiline comment in <table>).
            Invoke(window,"SetText","<ol reversed>\n<li>a</li>\n$$\nx\n\n<li>b</li>\n$$\n<li>c</li>\n</ol>");Pump();
            var r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r53Math1=r53Session.Info(source.Document.GetLineByNumber(2)).HtmlListNumber;
            long r53Math2=r53Session.Info(source.Document.GetLineByNumber(6)).HtmlListNumber;
            long r53Math3=r53Session.Info(source.Document.GetLineByNumber(8)).HtmlListNumber;
            check("R53-S3 reversed ol math opener respects blank-line rule",
                r53Math1==3&&r53Math2==2&&r53Math3==1,
                "nums="+r53Math1+","+r53Math2+","+r53Math3);

            Invoke(window,"SetText","<ol reversed>\n<li>a</li>\n<table>\n<!--\n</table>\n-->\n<tr><td>\n<li>fake</li>\n</td></tr>\n</table>\n<li>b</li>\n</ol>");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r53Tbl1=r53Session.Info(source.Document.GetLineByNumber(2)).HtmlListNumber;
            long r53Tbl2=r53Session.Info(source.Document.GetLineByNumber(11)).HtmlListNumber;
            check("R53-S3 reversed ol html table respects multiline comment before closing tag",
                r53Tbl1==2&&r53Tbl2==1,
                "nums="+r53Tbl1+","+r53Tbl2);

            // R54-A4/S4: <ol reversed> shares full StepBlockCore quote suppression and expired outer HTML origin reset.
            Invoke(window,"SetText","<ol reversed>\n> note\n$$\n<li>a</li>\n$$\n<li>b</li>\n</ol>");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r54Quote1=r53Session.Info(source.Document.GetLineByNumber(4)).HtmlListNumber;
            long r54Quote2=r53Session.Info(source.Document.GetLineByNumber(6)).HtmlListNumber;
            check("R54 reversed ol respects quote-suppressed math opener",
                r54Quote1==2&&r54Quote2==1,
                "nums="+r54Quote1+","+r54Quote2);

            var r54Expired=new StringBuilder("<div align=\"center\">\n");
            for(int ei=0;ei<205;ei++)r54Expired.Append("line ").Append(ei).Append('\n');
            r54Expired.Append("<ol reversed>\n<li>first</li>\n<li>second</li>\n</ol>\n");
            Invoke(window,"SetText",r54Expired.ToString());Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r54Exp1=r53Session.Info(source.Document.GetLineByNumber(208)).HtmlListNumber;
            long r54Exp2=r53Session.Info(source.Document.GetLineByNumber(209)).HtmlListNumber;
            check("R54 reversed ol resets expired outer HTML origin",
                r54Exp1==2&&r54Exp2==1,
                "nums="+r54Exp1+","+r54Exp2);

            // R55-S4: <ol reversed start="2024"> and <li value="2024"> preserve full numbers without 11-bit truncation.
            Invoke(window,"SetText","<ol reversed start=\"2024\">\n<li>a</li>\n<li>b</li>\n</ol>");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r55Yr1=r53Session.Info(source.Document.GetLineByNumber(2)).HtmlListNumber;
            long r55Yr2=r53Session.Info(source.Document.GetLineByNumber(3)).HtmlListNumber;
            check("R55-S4 ol reversed start=2024 preserves year numbers",
                r55Yr1==2024&&r55Yr2==2023,
                "nums="+r55Yr1+","+r55Yr2);

            Invoke(window,"SetText","<ol>\n<li value=\"2024\">a</li>\n<li>b</li>\n</ol>");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            long r55ValNext=r53Session.Info(source.Document.GetLineByNumber(3)).HtmlListNumber;
            check("R55-S4 li value=2024 advances next item to 2025",
                r55ValNext==2025,
                "next="+r55ValNext);

            // R55-S5: Leading unclosed <li>First inside <ol reversed> renders marker and number in live preview.
            Invoke(window,"SetText","<ol reversed>\n<li>First\n<li>Second\n</ol>");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var r55LeadInfo1=r53Session.Info(source.Document.GetLineByNumber(2));
            var r55LeadInfo2=r53Session.Info(source.Document.GetLineByNumber(3));
            bool r55Lead1Ok=r55LeadInfo1.HtmlListNumber==2&&r55LeadInfo1.Replacements.Count>0&&r55LeadInfo1.Replacements[0].Label=="2.";
            bool r55Lead2Ok=r55LeadInfo2.HtmlListNumber==1&&r55LeadInfo2.Replacements.Count>0&&r55LeadInfo2.Replacements[0].Label=="1.";
            check("R55-S5 leading unclosed li renders reversed numbers in live preview",
                r55Lead1Ok&&r55Lead2Ok,
                "n1="+r55LeadInfo1.HtmlListNumber+" n2="+r55LeadInfo2.HtmlListNumber);

            // R53-S5: Typing on blank line between pipe table / single-line HTML table and --- still guards Setext rule.
            Invoke(window,"SetText","| a | b |\n| --- | --- |\n| 1 | 2 |\n\n---");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var r53PipeBlank=source.Document.GetLineByNumber(4);
            source.Select(r53PipeBlank.Offset,0);Pump();
            source.TextArea.PerformTextInput("x");Pump();
            var r53PipeTyped=source.Document.GetLineByNumber(source.Document.LineCount-1);
            var r53PipeRuleLine=source.Document.GetLineByNumber(source.Document.LineCount);
            string r53PipeRule=source.Document.GetText(r53PipeRuleLine);
            bool r53PipeGuarded=source.Document.GetText(r53PipeTyped)=="x"&&r53Session.Info(r53PipeTyped).Heading==0&&r53PipeRule=="***";
            check("R53-S5 typing on blank line after pipe table guards following --- rule",
                r53PipeGuarded,"lines="+source.Document.LineCount+" typed=["+source.Document.GetText(r53PipeTyped)+"] rule=["+r53PipeRule+"] heading="+r53Session.Info(r53PipeTyped).Heading);

            Invoke(window,"SetText","<table><tr><td>1</td></tr></table>\n\n---");Pump();
            r53Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            var r53HtmlBlank=source.Document.GetLineByNumber(2);
            source.Select(r53HtmlBlank.Offset,0);Pump();
            source.TextArea.PerformTextInput("x");Pump();
            string r53HtmlRule=source.Document.GetText(source.Document.GetLineByNumber(3));
            bool r53HtmlGuarded=r53Session.Info(source.Document.GetLineByNumber(2)).Heading==0&&r53HtmlRule=="***";
            check("R53-S5 typing on blank line after single-line HTML table guards following --- rule",
                r53HtmlGuarded,"rule=["+r53HtmlRule+"] heading="+r53Session.Info(source.Document.GetLineByNumber(2)).Heading);

            // R45-05: >4KB document footnote/ref definition keeps registered styling while editing.
            Invoke(window,"SetLiveMode",true);
            var bigDef=new StringBuilder();
            for(int pi=0;pi<120;pi++)bigDef.Append("Paragraph ").Append(pi).Append(" padding text to exceed 4KB limit with ref [^1] and [go][r1].\n");
            bigDef.Append("[^1]: footnote body\n[r1]: https://example.com\n");
            Invoke(window,"SetText",bigDef.ToString());Pump();
            var defDoc=source.Document;
            var fnLine=defDoc.GetLineByNumber(121);
            var refLine=defDoc.GetLineByNumber(122);
            r45Session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            r45Session.Info(fnLine);
            var swDef=System.Diagnostics.Stopwatch.StartNew();
            while(swDef.ElapsedMilliseconds<2000){
                Pump();
                if(r45Session.RegisteredDefinition(fnLine,"1",true)&&r45Session.RegisteredDefinition(refLine,"r1",false))break;
                System.Threading.Thread.Sleep(25);
            }
            bool initialReg=r45Session.RegisteredDefinition(fnLine,"1",true)&&r45Session.RegisteredDefinition(refLine,"r1",false);
            defDoc.Insert(fnLine.EndOffset,"!");
            bool fnAfterEdit=r45Session.RegisteredDefinition(defDoc.GetLineByNumber(121),"1",true);
            defDoc.Insert(refLine.EndOffset,"/x");
            bool refAfterEdit=r45Session.RegisteredDefinition(defDoc.GetLineByNumber(122),"r1",false);
            check("R45-05 >4KB definition lines keep registered styling across edits",
                initialReg&&fnAfterEdit&&refAfterEdit,
                "initial="+initialReg+", fnAfter="+fnAfterEdit+", refAfter="+refAfterEdit);

            // R45-06: >16 small tables visible simultaneously do not trigger redraw loop or evict visible tables.
            double oldHeight=window.Height;
            double oldFontSize=ReadField<double>(window,"fontSize");
            bool manyTablesOk=true;string manyTablesErr="ok";
            try{
                window.Height=1400;
                WriteField(window,"fontSize",8.0);
                var manySmall=new StringBuilder();
                for(int ti=0;ti<20;ti++)manySmall.Append("| A").Append(ti).Append(" | B |\n| - | - |\n| 1 | 2 |\n\n");
                Invoke(window,"SetText",manySmall.ToString());Pump();
                source.TextArea.TextView.EnsureVisualLines();Pump();
                var tablesField=typeof(MarkdownLivePreview.Session).GetField("tables",Members);
                var tableList=tablesField.GetValue(ReadField<MarkdownLivePreview.Session>(window,"livePreview")) as System.Collections.ICollection;
                if(tableList==null||tableList.Count<17){manyTablesOk=false;manyTablesErr="tables.Count="+(tableList==null?-1:tableList.Count);}
            }catch(Exception ex){manyTablesOk=false;manyTablesErr=ex.GetType().Name+": "+ex.Message;}
            finally{WriteField(window,"fontSize",oldFontSize);window.Height=oldHeight;Pump();}
            check("R45-06 20 simultaneously visible small tables stay cached without redraw loop",manyTablesOk,manyTablesErr);

            // R45-07: MathRun scales wide equations down to available viewport width.
            Invoke(window,"SetText","hello");Pump();view.EnsureVisualLines();Pump();
            var sampleLine=view.GetVisualLine(1);
            var dummyProps=sampleLine!=null&&sampleLine.Elements.Count>0?sampleLine.Elements[0].TextRunProperties:null;
            var wideVisual=new MathVisual {Source="x",Width=800,Ascent=20,Descent=10};
            var displayMath=new MathRun(dummyProps,wideVisual,true,delegate{return 300;},1);
            var displayMetrics=displayMath.Format(300);
            var inlineMath=new MathRun(dummyProps,wideVisual,false,delegate{return 300;},1);
            var inlineMetrics=inlineMath.Format(300);
            check("R45-07 MathRun scales wide display and inline math to fit narrow viewport",
                dummyProps!=null&&displayMath.Scale<1&&displayMetrics.Width<=300.1&&inlineMath.Scale<1&&inlineMetrics.Width<=300.1,
                "displayScale="+displayMath.Scale.ToString("0.000")+", w="+displayMetrics.Width.ToString("0.0")+", inlineScale="+inlineMath.Scale.ToString("0.000")+", w="+inlineMetrics.Width.ToString("0.0"));

            // R45-09: BuildSaveDialog uses FileSystemLabel for documentName so Localization skips translating it.
            var saveDlgMethod=typeof(MainWindow).GetMethod("BuildSaveDialog",Members);
            var saveDlg=(Window)saveDlgMethod.Invoke(window,new object[]{"Document.md",new Action<MainWindow.SaveChoice>(delegate{}),false});
            var saveStack=saveDlg.Content as StackPanel;
            var nameBorder=saveStack!=null&&saveStack.Children.Count>1?saveStack.Children[1] as Border:null;
            var nameBlock=nameBorder!=null?nameBorder.Child as TextBlock:null;
            bool isFsLabel=nameBlock!=null&&nameBlock.GetType().Name=="FileSystemLabel"&&nameBlock.Text=="Document.md";
            check("R45-09 BuildSaveDialog wraps document filename in FileSystemLabel",isFsLabel,
                "child="+(nameBorder==null||nameBorder.Child==null?"null":nameBorder.Child.GetType().Name));
        }
    }
    static void CheckWholeLineTableCut(MainWindow window,Action<string,bool,string> check){
        const string fixture="| A | B |\n| --- | --- |\n| one | two |";
        foreach(bool live in new[]{false,true}){
            Invoke(window,"SetLiveMode",live);Invoke(window,"SetText",fixture);Pump();
            var source=ReadField<SourceEditor>(window,"source");
            var session=ReadField<MarkdownLivePreview.Session>(window,"livePreview");
            if(session==null){check("r4-09 table cut",false,"no session");continue;}
            var writer=session.HostCutCopy;
            bool wholeLine=source.Options.CutCopyWholeLine;
            int copies=0;
            try{
                session.HostCutCopy=delegate{copies++;return true;};
                source.Options.CutCopyWholeLine=true;
                source.Select(2,0);Pump();
                int offset=source.CaretOffset;
                var version=source.Document.Version;
                var result=session.TryGuardedReplace(offset,0,null,MarkdownLivePreview.EditOrigin.Cut);
                check("r4-09 whole-line table header cut (live="+live+")",
                    source.Document.GetLineByOffset(offset).LineNumber==1&&result==MarkdownLivePreview.GuardOutcome.Refused&&copies==0&&
                    Object.ReferenceEquals(version,source.Document.Version)&&source.Document.Text==fixture,
                    "result="+result+", clipboard attempts="+copies);
            }finally{session.HostCutCopy=writer;source.Options.CutCopyWholeLine=wholeLine;}
        }
    }
    static System.Windows.Media.Brush CodeLineStartInk(ICSharpCode.AvalonEdit.Rendering.VisualLine visual,int lineNumber){
        if(visual.FirstDocumentLine.LineNumber!=lineNumber)return null;
        foreach(var element in visual.Elements)
            if(element.RelativeTextOffset==0&&element.DocumentLength>0&&!(element is LongLineWindow.FoldElement)&&!(element is LongLineWindow.HFoldElement))
                return element.TextRunProperties.ForegroundBrush;
        return null;
    }
    static MainWindow OpenWindow(string file){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        try{window.Show();window.Left=-20000;Invoke(window,"LoadFileCore",file);window.SetMode(true);return window;}
        catch{WriteField(window,"saved",ReadProperty<string>(window,"text"));WriteField(window,"savedTextMode",ReadProperty<bool>(window,"PlainText"));window.Close();throw;}
    }
    // A window that keeps the loaded file in read mode: a large Markdown body then takes the live
    // read surface without asking.
    static MainWindow OpenReadWindow(string file){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        try{window.Show();window.Left=-20000;Invoke(window,"LoadFileCore",file);return window;}
        catch{WriteField(window,"saved",ReadProperty<string>(window,"text"));WriteField(window,"savedTextMode",ReadProperty<bool>(window,"PlainText"));window.Close();throw;}
    }
    // A window that loads the file through the app's always-editing path (the Edit menu's
    // "항상 수정 기능 활성화"), which is the open that still asks the large-document question.
    static MainWindow OpenEditWindow(string file){
        bool previous=ReadStatic<bool>("alwaysEditing");
        MainWindow window=null;
        try{
            WriteStatic("alwaysEditing",true);
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;Invoke(window,"LoadFileCore",file);window.SetMode(true);return window;
        }
        catch{WriteField(window,"saved",ReadProperty<string>(window,"text"));WriteField(window,"savedTextMode",ReadProperty<bool>(window,"PlainText"));window.Close();throw;}
        finally{WriteStatic("alwaysEditing",previous);}
    }
    // Generated Markdown of at least `length` characters for the large-document guard cases.
    static string LargeGeneratedBody(int length){
        var body=new StringBuilder("# Generated large document\n\n");int line=0;
        while(body.Length<length)body.Append("Line ").Append(line++).Append(" generated text for the large document guard.\n");
        return body.ToString();
    }
    // One paragraph that wraps over many visual rows, with following paragraphs so the caret can
    // sit high in the viewport; the caret is three quarters into the wrapped line.
    static string LongParagraph(out int caret){
        var words=new StringBuilder();
        for(int i=0;i<900;i++){if(i>0)words.Append(' ');words.Append("word").Append(i);}
        string paragraph=words.ToString();caret=paragraph.Length*3/4;
        var text=new StringBuilder(paragraph);
        for(int i=0;i<20;i++)text.Append("\n\n꼬리 문단 ").Append(i).Append(" generated text.");
        return text.ToString();
    }
    static bool ShowsSource(MainWindow window){return ReadField<SourceEditor>(window,"source").Visibility==Visibility.Visible;}
    // The 보기 > 라이브 모드 item holds the same state the removed per-window flag did.
    static bool? MenuChecked(MainWindow window){var menu=ReadField<MenuItem>(window,"liveModeMenu");return menu==null?null:(bool?)menu.IsChecked;}
    static void CheckWheel(MainWindow window,bool sourceShown,Action<string,bool,string> check,string name){
        var editor=ReadField<SourceEditor>(window,"source");
        editor.ScrollToVerticalOffset(0);Pump();
        double before=editor.VerticalOffset;
        // FastScroll is registered on the source surface, not on TextArea/TextView or
        // another child that cannot deliver a directly raised mouse event to it.
        var args=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120) {RoutedEvent=Mouse.PreviewMouseWheelEvent};
        editor.RaiseEvent(args);Pump();
        double after=editor.VerticalOffset;
        check(name,args.Handled&&after>before+.1&&sourceShown,
            "offset="+before.ToString("0.0")+" -> "+after.ToString("0.0")+", handled="+args.Handled+", source shown="+sourceShown);
    }
    static void Pump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    // Queue-backed view changes outlive the menu handler. Wait for its finally block, not
    // ApplicationIdle/ContextIdle (full rich-document pagination can keep those waiting).
    static void WaitForDocumentOperation(MainWindow window,int milliseconds){
        Func<bool> complete=delegate{return !ReadField<bool>(window,"fileOpenRunning")&&!ReadField<bool>(window,"documentOperationBusy");};
        if(!complete()){
            var watch=System.Diagnostics.Stopwatch.StartNew();var frame=new DispatcherFrame();bool timedOut=false;
            var timer=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromMilliseconds(10)};
            timer.Tick+=delegate{if(complete()||watch.ElapsedMilliseconds>=milliseconds){timedOut=!complete();timer.Stop();frame.Continue=false;}};
            timer.Start();try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
            if(timedOut)throw new TimeoutException("Queued view switch timed out after "+milliseconds+" ms");
        }
        var error=ReadField<Exception>(window,"LastFileOpenError");if(error!=null)throw new InvalidOperationException("Queued view switch failed",error);
    }
    // Pumps the dispatcher until an async probe step finishes (the same pattern as RC9Tests).
    static void WaitFor(System.Threading.Tasks.Task task,int milliseconds){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        while(!task.IsCompleted&&watch.ElapsedMilliseconds<milliseconds){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background,new Action(delegate{}));System.Threading.Thread.Sleep(1);}
        if(!task.IsCompleted)throw new TimeoutException("Probe task timed out after "+milliseconds+" ms");
        task.GetAwaiter().GetResult();
    }
    // A missing member is a probe fixture error, not a silent crash: name it in the FAIL line.
    static FieldInfo RequireField(string name){var field=typeof(MainWindow).GetField(name,Members);if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");return field;}
    static PropertyInfo RequireProperty(string name){var property=typeof(MainWindow).GetProperty(name,Members);if(property==null)throw new MissingMemberException("probe: MainWindow has no property '"+name+"'");return property;}
    static MethodInfo RequireMethod(string name){var method=typeof(MainWindow).GetMethod(name,Members);if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");return method;}
    static T ReadField<T>(MainWindow window,string name){return (T)RequireField(name).GetValue(window);}
    static void WriteField(MainWindow window,string name,object value){RequireField(name).SetValue(window,value);}
    static T ReadProperty<T>(MainWindow window,string name){return (T)RequireProperty(name).GetValue(window,null);}
    static object Invoke(MainWindow window,string name,params object[] args){return RequireMethod(name).Invoke(window,args);}
    static T ReadStatic<T>(string name){return (T)RequireField(name).GetValue(null);}
    static void WriteStatic(string name,object value){RequireField(name).SetValue(null,value);}
}
public partial class MainWindow {
    internal static int VerifyLiveSync(string outDir){return LiveSyncProbe.VerifyLiveSync(outDir);}
}
// b54: the live surface with hidden markers is now the only Markdown editing surface a normal
// run gets, but NoRevealProbe measures one MarkdownLivePreview session that the probe builds
// itself. This probe opens a real MainWindow on a generated document and runs the same rules
// through the window's own paths (the 원문 편집 escape hatch, the session's command hook, the
// table Enter rule, the table tool row's mouse schedule and the text getter a save reads). It
// sends no real keyboard or mouse input: keys and button events are raised on the TextArea and
// the window the same way TableCaretProbe raises them.
internal static class NoRevealWindowProbe {
    const BindingFlags WndMembers=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    const string DocumentText=
        "# Generated heading\n"+
        "- generated item\n"+
        "plain **bold** and `code` text\n"+
        "\n"+
        "| alpha | beta |\n"+
        "| --- | --- |\n"+
        "| one | two |\n"+
        "\n"+
        "tail paragraph for the edit cycle\n";
    internal static int RunNoRevealWindowProbe(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        string passFile=Path.Combine(outDir,"noreveal-window-PASS.txt"),failFile=Path.Combine(outDir,"noreveal-window-FAIL.txt");
        if(File.Exists(passFile))File.Delete(passFile);if(File.Exists(failFile))File.Delete(failFile);
        var report=new StringBuilder();bool all=true;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');};
        bool oldHide=WndStatic<bool>("hideMarkers");
        MainWindow window=null;string file=Path.Combine(outDir,"noreveal-window-generated.md");
        try{
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            // LoadPreferences returns before it touches this on a self-test, so the probe sets the
            // static the normal run loads (markers hidden = the Basic view).
            WndStatic("hideMarkers",true);
            File.WriteAllText(file,DocumentText,new UTF8Encoding(false));
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;
            WndInvoke(window,"LoadFileCore",file);WndInvoke(window,"SetMode",true);WndPump();
            var source=WndField<SourceEditor>(window,"source");
            var preview=WndField<CheckBox>(window,"preview");
            string original=WndProperty<string>(window,"text");
            var session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
            check("window opens live with hidden markers",
                WndProperty<bool>(window,"CodeMode")&&session!=null&&session.Options.HideMarkers&&!session.Options.ReadOnly&&original==DocumentText,
                "code="+WndProperty<bool>(window,"CodeMode")+", hideMarkers="+(session==null?"-":session.Options.HideMarkers.ToString())+", readOnly="+(session==null?"-":session.Options.ReadOnly.ToString())+", text matches="+(original==DocumentText));

            // (a) 원문 편집 is the escape hatch: on, the session is detached and the raw Markdown is
            // the whole surface; off, the hidden-marker view comes back with the same text.
            preview.IsChecked=true;WndPump();
            bool detached=WndField<MarkdownLivePreview.Session>(window,"livePreview")==null;
            check("원문 편집 shows the raw markdown",detached&&source.Text.IndexOf("**bold**",StringComparison.Ordinal)>=0&&WndProperty<string>(window,"text")==original,
                "session detached="+detached+", marker in source="+(source.Text.IndexOf("**bold**",StringComparison.Ordinal)>=0)+", text unchanged="+(WndProperty<string>(window,"text")==original));
            preview.IsChecked=false;WndPump();
            source=WndField<SourceEditor>(window,"source");session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
            var boldLine=source.Document.GetLineByNumber(3);var boldInfo=session==null?null:session.Info(boldLine);
            int marker=source.Document.GetText(boldLine).IndexOf("**",StringComparison.Ordinal);
            bool hiddenPair=boldInfo!=null&&HiddenWindowRange(boldInfo,marker,2)&&!session.Raw(boldLine);
            check("원문 편집 off hides the markers again",session!=null&&session.Options.HideMarkers&&hiddenPair&&WndProperty<string>(window,"text")==original,
                "hideMarkers="+(session==null?"-":session.Options.HideMarkers.ToString())+", hidden pair="+hiddenPair+", text unchanged="+(WndProperty<string>(window,"text")==original));
            int seekTo=boldLine.Offset+marker+1;
            source.TextArea.Caret.Offset=seekTo;WndPump();
            int settled=source.TextArea.Caret.Offset;
            check("a direct caret seek cannot stop inside a hidden marker",settled!=seekTo&&(boldInfo==null||HiddenWindowMarkerAt(boldInfo,settled-boldLine.Offset)<0),
                "asked="+seekTo+", settled="+settled);

            // (e) a no-op edit cycle leaves the exact Markdown a save writes.
            int tailAt=source.Document.Text.IndexOf("tail paragraph",StringComparison.Ordinal)+6;
            source.Select(tailAt,0);source.TextArea.Caret.Offset=tailAt;WndPump();
            source.TextArea.PerformTextInput("Z");WndPump();
            EditingCommands.Backspace.Execute(null,source.TextArea);WndPump();
            WndInvoke(window,"FlushDocumentChanges");WndPump();
            string cycled=WndProperty<string>(window,"text");
            check("the text getter returns the exact original markdown",cycled==original&&!WndProperty<bool>(window,"HasUnsavedChanges"),
                "text matches="+(cycled==original)+", dirty="+WndProperty<bool>(window,"HasUnsavedChanges"));

            // (b) a hidden "**" pair is skipped by unselected character deletion.
            WndInvoke(window,"SetText","a **bold** b");WndPump();
            source=WndField<SourceEditor>(window,"source");
            source.Select(4,0);source.TextArea.Caret.Offset=4;WndPump();
            EditingCommands.Backspace.Execute(null,source.TextArea);WndPump();
            check("Backspace after an opening ** deletes visible space",source.Document.Text=="a**bold** b","text=["+source.Document.Text+"]");
            WndInvoke(window,"SetText","a **bold** b");WndPump();
            source=WndField<SourceEditor>(window,"source");
            source.Select(8,0);source.TextArea.Caret.Offset=8;WndPump();
            EditingCommands.Delete.Execute(null,source.TextArea);WndPump();
            check("Delete before a closing ** deletes visible space",source.Document.Text=="a **bold**b","text=["+source.Document.Text+"]");
            HiddenWindowBoundaryCases(window,check);
            HiddenLeadBackspaceCases(window,check);
            // With the markers shown they are real characters on the real key route too: the same
            // caret offset takes the character it sits after, never the line's marker.
            session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
            var shownOptions=session==null?null:session.Options;
            if(shownOptions!=null){
                WndInvoke(window,"SetText","- **abc**");WndPump();
                shownOptions=WndField<MarkdownLivePreview.Session>(window,"livePreview").Options;
                shownOptions.HideMarkers=false;
                WndField<MarkdownLivePreview.Session>(window,"livePreview").Update(shownOptions);WndPump();
                source=WndField<SourceEditor>(window,"source");
                source.Select(4,0);source.CaretOffset=4;WndPump();
                PressWindowKey(source,Key.Back);
                string shownText=source.Document.Text;
                check("window backspace past a shown ** takes one character",shownText=="- *abc**",
                    "text=["+shownText+"]");
                shownOptions=WndField<MarkdownLivePreview.Session>(window,"livePreview").Options;
                shownOptions.HideMarkers=true;
                WndField<MarkdownLivePreview.Session>(window,"livePreview").Update(shownOptions);WndPump();
            }else check("window backspace past a shown ** takes one character",false,"no live session");

            // (b2) the whole inner text of a pair: deleting it takes the pair with it, and the
            // window's own one-step undo restores the exact Markdown the user typed.
            WndInvoke(window,"SetText","본문 **굵게** 글자");WndPump();
            source=WndField<SourceEditor>(window,"source");
            source.Select(5,2);source.TextArea.Caret.Offset=7;WndPump();
            EditingCommands.Backspace.Execute(null,source.TextArea);WndPump();
            string shell=source.Document.Text;
            WndInvoke(window,"Undo");WndPump();
            string shellUndone=source.Document.Text;
            check("whole-pair delete is one undo step in the window",shell=="본문  글자"&&shellUndone=="본문 **굵게** 글자",
                "after delete=["+shell+"], after undo=["+shellUndone+"]");

            // (c) Home/End never stop before or inside a hidden line prefix.
            WndInvoke(window,"SetText","# Heading line\n- item line\nplain tail\n");WndPump();
            source=WndField<SourceEditor>(window,"source");session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
            for(int number=1;number<=2;number++){
                var line=source.Document.GetLineByNumber(number);var info=session.Info(line);
                source.Select(line.EndOffset,0);source.TextArea.Caret.Offset=line.EndOffset;WndPump();
                EditingCommands.MoveToLineStart.Execute(null,source.TextArea);WndPump();
                int home=source.TextArea.Caret.Offset;
                EditingCommands.MoveToLineEnd.Execute(null,source.TextArea);WndPump();
                int end=source.TextArea.Caret.Offset;
                check("Home/End never stop before the hidden prefix on line "+number,
                    info.LeadEnd>0&&home>=line.Offset+info.LeadEnd&&HiddenWindowMarkerAt(info,home-line.Offset)<0&&end>=line.Offset+info.LeadEnd&&HiddenWindowMarkerAt(info,end-line.Offset)<0,
                    "lead="+info.LeadEnd+", home="+(home-line.Offset)+", end="+(end-line.Offset)+", line=["+source.Document.GetText(line)+"]");
            }

            // (d) Enter inside a table cell writes one "<br>" and never a new source line.
            string fixture="before\n\n| a | b |\n| --- | --- |\n| c | d |\n\nafter\n";
            WndInvoke(window,"SetText",fixture);WndPump();
            source=WndField<SourceEditor>(window,"source");session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
            var row=source.Document.GetLineByNumber(5);var rowInfo=session.Info(row);
            int cellStart=row.Offset+rowInfo.Cells[0].Start;
            source.Select(cellStart+1,0);WndPump();
            bool handled=PressWindowKey(source,Key.Enter);
            check("Enter in a table cell writes <br>",handled&&source.Document.Text==fixture.Replace("| c | d |","| c<br> | d |")&&source.Document.LineCount==8&&source.CaretIndex==cellStart+5,
                "handled="+handled+", text=["+FlatWindowText(source.Document.Text)+"], caret="+source.CaretIndex+"/"+(cellStart+5)+", lines="+source.Document.LineCount);

            TableGapTypingCases(window,check);

            // (f) Esc closes the find bar from the query field. The Korean IME spells its own keys
            // as Key.ImeProcessed with the real key in ImeProcessedKey, so a query typed in Korean
            // took the window's plain-Escape test off the path and the bar stayed open; both
            // spellings now close it, and the field route runs from the query box itself.
            WndInvoke(window,"ShowSearch");WndPump();
            var queryBox=WndField<TextBox>(window,"query");
            var bar=WndField<Border>(window,"searchHost");
            bool barOpen=queryBox!=null&&bar!=null&&bar.Visibility==Visibility.Visible;
            if(queryBox!=null){queryBox.Text="tail";WndPump();}
            bool imeMaps=MainWindow.SearchKey(Key.ImeProcessed,Key.Escape)==Key.Escape&&MainWindow.SearchKey(Key.Escape,Key.None)==Key.Escape;
            bool escHandled=false,barClosed=false;
            if(queryBox!=null){
                var esc=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                queryBox.RaiseEvent(esc);WndPump();
                escHandled=esc.Handled;barClosed=bar!=null&&bar.Visibility==Visibility.Collapsed;
            }
            check("Esc in the find box closes the bar",barOpen&&imeMaps&&escHandled&&barClosed,
                "open="+barOpen+", ime key mapping="+imeMaps+", handled="+escHandled+", closed="+barClosed);
            // The replace field stands on the same window route: the bar is open there and one Esc
            // from that field closes it too.
            WndInvoke(window,"ShowReplace");WndPump();
            var replaceBox=WndField<TextBox>(window,"replacement");
            bool replaceOpen=replaceBox!=null&&bar!=null&&bar.Visibility==Visibility.Visible;
            bool replaceHandled=false,replaceClosed=false;
            if(replaceBox!=null){
                var esc=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                replaceBox.RaiseEvent(esc);WndPump();
                replaceHandled=esc.Handled;replaceClosed=bar!=null&&bar.Visibility==Visibility.Collapsed;
            }
            check("Esc in the replace box closes the bar",replaceOpen&&replaceHandled&&replaceClosed,
                "open="+replaceOpen+", handled="+replaceHandled+", closed="+replaceClosed);

            TableToolbarMouseCases(window,check);
            WndInvoke(window,"SetLiveMode",true);WndPump();
        }catch(Exception ex){check("exception",false,ex.ToString().Replace('\r',' ').Replace('\n',' '));}
        finally{
            if(window!=null){
                try{WndSet(window,"documentOperationBusy",false);WndSet(window,"saved",WndProperty<string>(window,"text"));WndSet(window,"savedTextMode",WndProperty<bool>(window,"PlainText"));WndSet(window,"recoveredDocument",false);window.Close();}
                catch(Exception ex){check("close",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
            }
            WndStatic("hideMarkers",oldHide);
            try{if(File.Exists(file))File.Delete(file);}catch(IOException ex){check("cleanup",false,ex.Message.Replace('\r',' ').Replace('\n',' '));}
        }
        File.WriteAllText(Path.Combine(outDir,"noreveal-window-probe.txt"),report.ToString(),new UTF8Encoding(false));
        if(all)File.WriteAllText(passFile,"PASS\n",new UTF8Encoding(false));else File.WriteAllText(failFile,report.ToString(),new UTF8Encoding(false));
        return all?0:1;
    }
    // fix9: the table tool row sits above the editor, so showing or hiding it moves the text
    // under the pointer. AvalonEdit hit-tests the pointer again when the button comes up
    // (SelectionMouseHandler.textArea_MouseLeftButtonUp), so a visibility change between press
    // and release put the caret on another line: a click on the paragraph under a table typed
    // into the table's last cell, and a click into a cell typed into the row above. A hidden
    // desktop cannot hold a real button, so the press is the remembered PreviewMouseDown with
    // the caret move AvalonEdit performs, and the release is the bubbling MouseUp.
    static void TableToolbarMouseCases(MainWindow window,Action<string,bool,string> check){
        string fixture="위 문단\n\n| 이름 | 값 | 메모 |\n|---|---|---|\n| 가 | 1 | 짧음 |\n| 나 | 2 |  |\n\n아래 문단\n\n그 다음 문단\n\n마지막 문단\n";
        WndInvoke(window,"SetText",fixture);WndPump();
        var source=WndField<SourceEditor>(window,"source");
        var host=WndField<Border>(window,"tableToolsHost");
        window.UpdateLayout();WndPump();
        var cellLine=source.Document.GetLineByNumber(5);var belowLine=source.Document.GetLineByNumber(8);
        int cellOffset=cellLine.Offset+source.Document.GetText(cellLine).IndexOf("가",StringComparison.Ordinal);
        int belowOffset=belowLine.Offset+source.Document.GetText(belowLine).IndexOf("단",StringComparison.Ordinal);
        // The user's starting state: the caret sits in a cell and the tool row is up.
        source.Select(cellOffset,0);WndPump();
        bool startsShown=host.Visibility==Visibility.Visible;
        // The screen point is what the pointer stays on: the editor moving under it is the bug.
        Point belowScreen=WndScreenAt(source,belowOffset);
        int pressHit=WndHitAtScreen(source,belowScreen);
        bool onParagraph=pressHit>=belowLine.Offset&&pressHit<=belowLine.EndOffset;
        check("probe point maps to the paragraph",onParagraph,"screen="+belowScreen+" hit="+pressHit+" line="+belowLine.Offset+".."+belowLine.EndOffset+", scroll="+source.TextArea.TextView.ScrollOffset);
        if(!onParagraph)return;
        double pressTop=WndSurfaceTop(source,window);
        var session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
        WndPress(window,session);
        source.TextArea.Caret.Offset=pressHit;
        WndPump();
        bool heldShown=host.Visibility==Visibility.Visible;
        double heldTop=WndSurfaceTop(source,window);
        int releaseHit=WndHitAtScreen(source,belowScreen);
        // AvalonEdit's release hit-tests the same screen point again and takes that offset.
        if(releaseHit>=0)source.TextArea.Caret.Offset=releaseHit;
        WndRelease(window,session);
        bool collapsedAfter=host.Visibility==Visibility.Collapsed;
        source.TextArea.PerformTextInput("Z");WndPump();
        bool typedBelow=source.Document.GetText(source.Document.GetLineByNumber(8)).Contains("Z")&&
            !source.Document.GetText(source.Document.GetLineByNumber(5)).Contains("Z");
        check("click under a table types in that paragraph",
            startsShown&&onParagraph&&heldShown&&Math.Abs(heldTop-pressTop)<.5&&releaseHit==pressHit&&collapsedAfter&&typedBelow,
            "shown="+startsShown+", on paragraph="+onParagraph+", shown during press="+heldShown+
            ", editor top "+pressTop.ToString("0.0")+"->"+heldTop.ToString("0.0")+", hit "+pressHit+"/"+releaseHit+
            ", collapsed after release="+collapsedAfter+", typed below="+typedBelow+", line=["+FlatWindowText(source.Document.GetText(source.Document.GetLineByNumber(8)))+"]");

        // The other direction: from the paragraph under the table the tool row must not appear
        // while the button is down, and the click must stay in the cell it landed on.
        WndInvoke(window,"SetText",fixture);WndPump();
        source=WndField<SourceEditor>(window,"source");session=WndField<MarkdownLivePreview.Session>(window,"livePreview");
        window.UpdateLayout();WndPump();
        cellLine=source.Document.GetLineByNumber(5);belowLine=source.Document.GetLineByNumber(8);
        cellOffset=cellLine.Offset+source.Document.GetText(cellLine).IndexOf("가",StringComparison.Ordinal);
        belowOffset=belowLine.Offset+source.Document.GetText(belowLine).IndexOf("단",StringComparison.Ordinal);
        source.Select(belowOffset,0);WndPump();
        bool startsHidden=host.Visibility==Visibility.Collapsed;
        Point cellScreen=WndScreenAt(source,cellOffset);
        int cellHit=WndHitAtScreen(source,cellScreen);
        bool onCell=cellHit>=cellLine.Offset&&cellHit<=cellLine.EndOffset;
        if(!onCell){check("probe point maps to the cell",false,"screen="+cellScreen+" hit="+cellHit+" line="+cellLine.Offset+".."+cellLine.EndOffset);return;}
        double cellTop=WndSurfaceTop(source,window);
        WndPress(window,session);
        source.TextArea.Caret.Offset=cellHit;
        WndPump();
        bool hiddenDuringPress=host.Visibility==Visibility.Collapsed;
        double cellHeldTop=WndSurfaceTop(source,window);
        int cellReleaseHit=WndHitAtScreen(source,cellScreen);
        if(cellReleaseHit>=0)source.TextArea.Caret.Offset=cellReleaseHit;
        WndRelease(window,session);
        bool shownAfter=host.Visibility==Visibility.Visible;
        source.TextArea.PerformTextInput("Y");WndPump();
        bool typedInCell=source.Document.GetText(source.Document.GetLineByNumber(5)).Contains("Y")&&
            !source.Document.GetText(source.Document.GetLineByNumber(8)).Contains("Y");
        check("click into a table types in that cell",
            startsHidden&&onCell&&hiddenDuringPress&&Math.Abs(cellHeldTop-cellTop)<.5&&cellReleaseHit==cellHit&&shownAfter&&typedInCell,
            "hidden="+startsHidden+", on cell="+onCell+", hidden during press="+hiddenDuringPress+
            ", editor top "+cellTop.ToString("0.0")+"->"+cellHeldTop.ToString("0.0")+", hit "+cellHit+"/"+cellReleaseHit+
            ", shown after release="+shownAfter+", typed in cell="+typedInCell+", line=["+FlatWindowText(source.Document.GetText(source.Document.GetLineByNumber(5)))+"]");

        // A scrolled document: the row is a bar above the editor, so a visibility change must be
        // paid back with the scroll offset to keep the clicked line under the pointer.
        var longLines=new StringBuilder();
        for(int i=0;i<40;i++)longLines.Append("앞 줄 ").Append(i).Append("\n\n");
        longLines.Append("| a | b |\n| --- | --- |\n| c | d |\n\n");
        for(int i=0;i<40;i++)longLines.Append("뒤 줄 ").Append(i).Append("\n\n");
        WndInvoke(window,"SetText",longLines.ToString());WndPump();
        source=WndField<SourceEditor>(window,"source");window.UpdateLayout();WndPump();
        source.ScrollToLine(78);WndPump();
        var longRow=source.Document.GetLineByNumber(83);
        int longAnchor=source.Document.GetLineByNumber(88).Offset+2;
        source.Select(longRow.Offset+2,0);WndPump();
        window.UpdateLayout();WndPump();
        bool longShown=host.Visibility==Visibility.Visible;
        double anchorBefore=WndScreenAt(source,longAnchor).Y;
        source.Select(longAnchor,0);WndPump();
        double anchorAfter=WndScreenAt(source,longAnchor).Y;
        check("the tool row keeps scrolled text under the pointer",longShown&&host.Visibility==Visibility.Collapsed&&Math.Abs(anchorAfter-anchorBefore)<1.5,
            "shown before="+longShown+", collapsed="+(host.Visibility==Visibility.Collapsed)+", anchor "+anchorBefore.ToString("0.0")+"->"+anchorAfter.ToString("0.0")+", scroll="+source.VerticalOffset.ToString("0.0"));

        // Keyboard caret moves have no pointer under them: the row still changes at once.
        WndInvoke(window,"SetText",fixture);WndPump();
        source=WndField<SourceEditor>(window,"source");
        cellLine=source.Document.GetLineByNumber(5);belowLine=source.Document.GetLineByNumber(8);
        cellOffset=cellLine.Offset+source.Document.GetText(cellLine).IndexOf("가",StringComparison.Ordinal);
        belowOffset=belowLine.Offset+source.Document.GetText(belowLine).IndexOf("단",StringComparison.Ordinal);
        source.Select(cellOffset,0);WndPump();
        bool keyShown=host.Visibility==Visibility.Visible;
        source.Select(belowOffset,0);WndPump();
        bool keyHidden=host.Visibility==Visibility.Collapsed;
        check("keyboard caret keeps the immediate tool row",keyShown&&keyHidden,"in table="+keyShown+", below="+keyHidden);
    }
    // The screen point over a document offset, held fixed through a press the way a real pointer
    // is: the editor moving under it is what moves the release hit-test to another line.
    static Point WndScreenAt(SourceEditor source,int offset){
        var view=source.TextArea.TextView;
        view.EnsureVisualLines();
        var location=source.Document.GetLocation(offset);
        Point document=view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location.Line,location.Column),ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
        return view.PointToScreen(new Point(document.X-view.ScrollOffset.X+2,document.Y-view.ScrollOffset.Y));
    }
    // GetOffsetFromMousePosition's own steps, from a screen point: back into the text view, plus
    // the scroll offset, resolved to a visual line and a document offset.
    static int WndHitAtScreen(SourceEditor source,Point screen){
        var view=source.TextArea.TextView;
        view.EnsureVisualLines();
        var position=view.GetPosition(view.PointFromScreen(screen)+view.ScrollOffset);
        return position.HasValue?source.Document.GetOffset(position.Value.Location):-1;
    }
    // The press and release halves of a click on the window: the window's own handlers see the
    // button state, and the live session freezes the reveal the way a real press does.
    static void WndPress(MainWindow window,MarkdownLivePreview.Session session){
        var source=WndField<SourceEditor>(window,"source");
        var down=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};
        if(source!=null)source.TextArea.RaiseEvent(down);else window.RaiseEvent(down);
        WndCaptureMouse(window);
        if(session!=null)session.BeginPress();
        WndPump();
    }
    static void WndRelease(MainWindow window,MarkdownLivePreview.Session session){
        var source=WndField<SourceEditor>(window,"source");
        // The bubbling release, raised on the text area so it reaches the window the way a real
        // one does: after the editor's own release handler and its final hit-test.
        var up=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.MouseUpEvent};
        if(source!=null)source.TextArea.RaiseEvent(up);else window.RaiseEvent(up);
        if(source!=null&&source.TextArea.IsMouseCaptured)source.TextArea.ReleaseMouseCapture();
        WndPump();
        if(session!=null)session.EndPress();WndPump();
    }
    // A real press leaves the editor holding the mouse. A hidden desktop refuses the capture, so
    // this only records what it could get; the window press flag carries the schedule.
    static void WndCaptureMouse(MainWindow window){
        var source=WndField<SourceEditor>(window,"source");
        if(source!=null)source.TextArea.CaptureMouse();
    }
    static double WndSurfaceTop(SourceEditor source,MainWindow window){
        source.UpdateLayout();
        return source.TranslatePoint(new Point(0,0),window).Y;
    }
    // Raise the real PreviewKeyDown -> KeyDown route, not just an editing command: the
    // window's structural Backspace handler runs first and must not consume a hidden pair.
    static void HiddenWindowBoundaryCases(MainWindow window,Action<string,bool,string> check){
        foreach(string marker in new[]{"**","~~","`","*"}){
            string text="본문 "+marker+"굵게"+marker+" 글자";
            for(int side=0;side<2;side++)for(int delta=0;delta<=marker.Length;delta++)foreach(bool back in new[]{true,false}){
                WndInvoke(window,"SetText",text);WndPump();
                var source=WndField<SourceEditor>(window,"source");
                int at=3+(side==0?0:marker.Length+2)+delta;
                source.Select(at,0);source.CaretOffset=at;WndPump();
                int settled=source.CaretOffset;
                PressWindowKey(source,back?Key.Back:Key.Delete);
                string actual=source.Document.Text;
                string expected=side==0 ? back ? "본문"+marker+"굵게"+marker+" 글자" : "본문 "+marker+"게"+marker+" 글자" :
                    back ? "본문 "+marker+"굵"+marker+" 글자" : "본문 "+marker+"굵게"+marker+"글자";
                WndInvoke(window,"Undo");WndPump();
                check("window hidden boundary "+marker+" "+(side==0?"open":"close")+"+"+delta+" "+(back?"Backspace":"Delete"),
                    actual==expected&&source.Document.Text==text,
                    "requested="+at+", settled="+settled+", text=["+actual+"], expected=["+expected+"], one undo="+(source.Document.Text==text));
            }
            foreach(bool back in new[]{true,false}){
                string single="x "+marker+"게"+marker+" y";
                WndInvoke(window,"SetText",single);WndPump();
                var source=WndField<SourceEditor>(window,"source");
                int at=back?3+marker.Length*2:2;
                source.Select(at,0);source.CaretOffset=at;WndPump();
                PressWindowKey(source,back?Key.Back:Key.Delete);
                string actual=source.Document.Text;
                WndInvoke(window,"Undo");WndPump();
                check("window last character beside "+marker+" "+(back?"Backspace":"Delete"),
                    actual=="x  y"&&source.Document.Text==single,"text=["+actual+"], one undo="+(source.Document.Text==single));
            }
            foreach(bool back in new[]{true,false}){
                string prefix="| head | h2 |\n| --- | --- |\n";
                string textInTable=prefix+"| "+marker+"게"+marker+" | z |\n";
                WndInvoke(window,"SetText",textInTable);WndPump();
                var source=WndField<SourceEditor>(window,"source");
                int at=prefix.Length+(back?3+marker.Length*2:2);
                source.Select(at,0);source.CaretOffset=at;WndPump();
                PressWindowKey(source,back?Key.Back:Key.Delete);
                string actual=source.Document.Text;
                WndInvoke(window,"Undo");WndPump();
                check("window table last character beside "+marker+" "+(back?"Backspace":"Delete"),
                    actual==prefix+"|  | z |\n"&&source.Document.Text==textInTable,
                    "text=["+FlatWindowText(actual)+"], one undo="+(source.Document.Text==textInTable));
            }
        }
        foreach(string newline in new[]{"\n","\r\n"})foreach(bool back in new[]{true,false}){
            string text=back?"앞"+newline+"**굵게**":"**굵게**"+newline+"뒤";
            string expected=back?"앞**굵게**":"**굵게**뒤";
            WndInvoke(window,"SetText",text);WndPump();
            var source=WndField<SourceEditor>(window,"source");int at=back?3+newline.Length:6;
            source.Select(at,0);source.CaretOffset=at;WndPump();
            PressWindowKey(source,back?Key.Back:Key.Delete);string actual=source.Document.Text;
            WndInvoke(window,"Undo");WndPump();
            check("window hidden pair joins a whole newline "+newline.Length+" "+(back?"Backspace":"Delete"),
                actual==expected&&source.Document.Text==text,
                "text=["+FlatWindowText(actual)+"], one undo="+(source.Document.Text==text));
        }
    }
    // b55: the caret at the text start of a line whose text opens with an inline pair is the plain
    // line's marker Backspace - the real key route (PreviewKeyDown structural handler first), at
    // both offsets that draw on that one spot: the structural prefix's end and the far side of the
    // opening marker. The text keeps its bold and the marker goes, in one undo step.
    static void HiddenLeadBackspaceCases(MainWindow window,Action<string,bool,string> check){
        string[] cases={
            "- **목록굵게** 항목","2","4","**목록굵게** 항목",
            "# **제목**","2","4","**제목**",
            "> **인용**","2","4","**인용**",
            "- [ ] **할 일**","6","8","**할 일**"
        };
        for(int i=0;i<cases.Length;i+=4){
            string text=cases[i],expected=cases[i+3];
            int leadEnd=Int32.Parse(cases[i+1]),afterMarker=Int32.Parse(cases[i+2]);
            foreach(int at in new[]{leadEnd,afterMarker}){
                WndInvoke(window,"SetText",text);WndPump();
                var source=WndField<SourceEditor>(window,"source");
                source.Select(at,0);source.CaretOffset=at;WndPump();
                int settled=source.CaretOffset;
                bool handled=PressWindowKey(source,Key.Back);
                string actual=source.Document.Text;
                WndInvoke(window,"Undo");WndPump();
                check("window backspace at the text start of "+text+" from "+at,
                    actual==expected&&source.Document.Text==text,
                    "settled="+settled+", handled="+handled+", text=["+FlatWindowText(actual)+"], expected=["+expected+"], one undo="+(source.Document.Text==text));
            }
        }
    }
    // fix13: the first text typed on the empty line directly under a table row (or directly above
    // a header row) writes the blank separator line in the same document update as the text, so
    // the table keeps its shape and one undo takes the newline and the text back together. The
    // window's own TextArea input path types, its own history undoes, and the IME commit runs the
    // editor's simulated composition the way ImeProbe does.
    static void TableGapTypingCases(MainWindow window,Action<string,bool,string> check){
        const string Below="before\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\n\nafter\n";
        const string BelowTyped="before\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\n\nk\nafter\n";
        const string Above="before\n\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\ntail\n";
        const string AboveTyped="before\n\nk\n\n| h1 | h2 |\n| --- | --- |\n| c1 | c2 |\ntail\n";
        WndInvoke(window,"SetText",Below);WndPump();
        var source=WndField<SourceEditor>(window,"source");
        int blank=source.Document.GetLineByNumber(6).Offset;
        source.Select(blank,0);WndPump();
        source.TextArea.PerformTextInput("k");WndPump();
        check("typing under a table keeps one blank line",source.Document.Text==BelowTyped&&source.CaretIndex==blank+2,
            "text=["+FlatWindowText(source.Document.Text)+"] caret="+source.CaretIndex+"/"+(blank+2));
        WndInvoke(window,"Undo");WndPump();
        check("one undo takes back the newline and the typed text",source.Document.Text==Below,
            "text=["+FlatWindowText(source.Document.Text)+"]");
        WndInvoke(window,"SetText",Above);WndPump();
        source=WndField<SourceEditor>(window,"source");
        int aboveLine=source.Document.GetLineByNumber(3).Offset;
        source.Select(aboveLine,0);WndPump();
        source.TextArea.PerformTextInput("k");WndPump();
        check("typing above a table keeps one blank line",source.Document.Text==AboveTyped&&source.CaretIndex==aboveLine+1,
            "text=["+FlatWindowText(source.Document.Text)+"] caret="+source.CaretIndex+"/"+(aboveLine+1));
        WndInvoke(window,"Undo");WndPump();
        check("one undo above a table takes back the newline and the typed text",source.Document.Text==Above,
            "text=["+FlatWindowText(source.Document.Text)+"]");
        WndInvoke(window,"SetText",Below);WndPump();
        source=WndField<SourceEditor>(window,"source");
        blank=source.Document.GetLineByNumber(6).Offset;
        source.Select(blank,0);WndPump();
        source.SimulateImeCommit(1);source.TextArea.PerformTextInput("한");source.ResetCompositionSimulation();WndPump();
        check("an IME commit on that line keeps the blank line",source.Document.Text==BelowTyped.Replace("\nk\n","\n한\n")&&source.CaretIndex==blank+2&&!source.ImeBusy,
            "text=["+FlatWindowText(source.Document.Text)+"] caret="+source.CaretIndex+"/"+(blank+2)+" busy="+source.ImeBusy);
        WndInvoke(window,"SetText",Below);WndPump();
        source=WndField<SourceEditor>(window,"source");
        blank=source.Document.GetLineByNumber(6).Offset;
        source.Select(blank,0);WndPump();
        bool idle;
        try{
            source.SimulateImeCommit(2);
            source.TextArea.PerformTextInput("한");
            source.TextArea.PerformTextInput("글");
            idle=!source.ImeBusy;
        }finally{source.ResetCompositionSimulation();}
        WndPump();
        string split=source.Document.GetText(0,source.Document.TextLength);
        check("a split IME result inserts both characters and just one separator",idle&&!source.ImeBusy&&
            split==BelowTyped.Replace("\nk\n","\n한글\n")&&source.CaretIndex==blank+3,
            "text=["+FlatWindowText(split)+"] caret="+source.CaretIndex+"/"+(blank+3)+" idle="+idle);
        WndInvoke(window,"Undo");WndPump();
        check("one undo takes back the split result and the separator",source.Document.GetText(0,source.Document.TextLength)==Below,
            "caret="+source.CaretIndex);
        // A paste on the same line is the same rule, in the paste's own one-step undo.
        WndInvoke(window,"SetText",Below);WndPump();
        source=WndField<SourceEditor>(window,"source");
        blank=source.Document.GetLineByNumber(6).Offset;
        source.Select(blank,0);WndPump();
        DataObject data=new DataObject();
        data.SetData(DataFormats.UnicodeText,"past");
        WndInvoke(window,"PasteData",data,true);WndPump();
        check("a paste under a table keeps one blank line",source.Document.Text==BelowTyped.Replace("\nk\n","\npast\n")&&source.CaretIndex==blank+5,
            "text=["+FlatWindowText(source.Document.Text)+"] caret="+source.CaretIndex+"/"+(blank+5));
        WndInvoke(window,"Undo");WndPump();
        check("one undo takes back the newline and the pasted text",source.Document.Text==Below,
            "text=["+FlatWindowText(source.Document.Text)+"]");
    }
    // A replacement range that covers [start,start+length): the "**" pair is hidden as one range.
    static bool HiddenWindowRange(MarkdownLivePreview.LineInfo info,int start,int length){
        foreach(MarkdownLivePreview.Replacement replacement in info.Replacements){
            if(replacement.Length<=0)continue;
            if(replacement.Start<=start&&replacement.Start+replacement.Length>=start+length)return true;
        }
        return false;
    }
    // Strictly inside a hidden marker, the same failure rule NoRevealProbe measures: the two
    // marker edges are legal caret stops, the characters between them are not.
    static int HiddenWindowMarkerAt(MarkdownLivePreview.LineInfo info,int relative){
        foreach(MarkdownLivePreview.Replacement replacement in info.Replacements){
            if(replacement.Length<=0)continue;
            if(relative>replacement.Start&&relative<replacement.Start+replacement.Length)return replacement.Start;
        }
        return -1;
    }
    // The same two-stage key raise TableCaretProbe uses: the structural handler sees PreviewKeyDown
    // first, then AvalonEdit's own KeyDown when that handler declined. No real input is sent.
    static bool PressWindowKey(SourceEditor source,Key key){
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(source),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        source.TextArea.RaiseEvent(args);
        bool handled=args.Handled;WndPump();
        if(!handled){
            var down=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(source),0,key){RoutedEvent=Keyboard.KeyDownEvent};
            source.TextArea.RaiseEvent(down);WndPump();
        }
        return handled;
    }
    static string FlatWindowText(string text){return text==null?"null":text.Replace("\r","").Replace("\n","\\n");}
    static void WndPump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    static FieldInfo WndRequireField(string name){var field=typeof(MainWindow).GetField(name,WndMembers);if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");return field;}
    static PropertyInfo WndRequireProperty(string name){var property=typeof(MainWindow).GetProperty(name,WndMembers);if(property==null)throw new MissingMemberException("probe: MainWindow has no property '"+name+"'");return property;}
    static T WndField<T>(MainWindow window,string name){return (T)WndRequireField(name).GetValue(window);}
    static void WndSet(MainWindow window,string name,object value){WndRequireField(name).SetValue(window,value);}
    static T WndProperty<T>(MainWindow window,string name){return (T)WndRequireProperty(name).GetValue(window,null);}
    static object WndInvoke(MainWindow window,string name,params object[] args){var method=typeof(MainWindow).GetMethod(name,WndMembers);if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");return method.Invoke(window,args);}
    static T WndStatic<T>(string name){return (T)WndRequireField(name).GetValue(null);}
    static void WndStatic(string name,object value){WndRequireField(name).SetValue(null,value);}
}
}
