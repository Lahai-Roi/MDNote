using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;

namespace MDNote {
public partial class MainWindow {
internal static class SavedStateProbe {
    static StringBuilder report;
    static int passed,failed;

    internal static int Run(string outputDirectory){
        string outRoot=Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(outRoot);
        report=new StringBuilder("# saved-state-probe\n");
        passed=0;failed=0;
        bool oldLive=ProbeDefaults.Live,oldSelf=Program.IsSelfTest;
        progressPath=Path.Combine(outRoot,"saved-state-progress.txt");
        StartHangWatch(outRoot,System.Threading.Thread.CurrentThread);
        try{
            Program.IsSelfTest=true;
            ProbeDefaults.Live=false;
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Step("open-edit-undo-save");CaseOpenEditUndoAndSave(outRoot);
            Step("external-change-discard");CaseExternalChangeAndDiscard(outRoot);
            Step("mixed-newline");CaseMixedNewlineCleanSave(outRoot);
            Step("recovery-draft");CaseRecoveryDraftForDirtyLargeTab(outRoot);
            Step("tab-switch");CaseTabSwitchRoundTrip(outRoot);
            Step("round4-fixes");CaseRound4Fixes(outRoot);
            Step("sol-conflict-approval");CaseSolConflictAndApproval(outRoot);
            Step("sol-dialog-deferral");CaseSolDialogActivationDeferral(outRoot);
            Step("sol-session-recovery");CaseSolSessionRestoreKeepsDurableCopy(outRoot);
            Step("sol-explicit-encoding");CaseSolExplicitEncodingReloadAndRestore(outRoot);
            Step("sol-discard-format");CaseSolDiscardRestoresFormatAndModeDirty(outRoot);
            Step("sol-cr-roundtrip");CaseSolCrOnlyTxtMdRoundTrip();
            Step("r5-save-races");CaseR5SaveRacesAndConflicts(outRoot);
            Step("r5-recovery-launch");CaseR5RecoveryAndLaunch(outRoot);
            Step("r5-modes-history-zoom");CaseR5ModesHistoryImagesAndZoom(outRoot);
            Step("r6-recovery-committed");CaseR6RecoveryCommittedVersion(outRoot);
            Step("r6-multiwindow-prefs");CaseR6MultiWindowPreferencesMerge(outRoot);
            Step("r6-open-errors");CaseR6OpenErrors(outRoot);
            Step("r7-shutdown-retry");CaseR7SecondShutdownKeepsSessionGroup(outRoot);
            Step("r7-oversized-draft");CaseR7OversizedDraftFailsCapture(outRoot);
            Step("r7-gpu-prefs");CaseR7GpuAccelerationBaselineSync(outRoot);
            Step("r7-gotoline-guard");CaseR7GoToLineDialogGuard(outRoot);
            Step("r7-session-blank-tabs");CaseR7SessionRestoreBlankTabs(outRoot);
            Step("r10-async-save-unlock");CaseR10FormatChangingSaveUnlockRace(outRoot);
            Step("done");
        }catch(Exception ex){
            failed++;
            report.Append("EXCEPTION ").Append(ex.ToString().Replace("\r\n","\\n")).Append('\n');
        }finally{
            ProbeDefaults.Live=oldLive;
            Program.IsSelfTest=oldSelf;
            MainWindow.ExternalChangeDialog=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.SaveTargetInUseNotice=null;
            MainWindow.FileOpenErrorNotice=null;
            MainWindow.ForceAsyncLinkOpenInProbe=false;
            MainWindow.TestPreferencesPath=null;
            MainWindow.GoToLineDialogHook=null;
            MainWindow.PrepareLaunchFiles(null);
            RecoveryStore.TestMaxDraftCharacters=null;
            RecoveryStore.TestRoot=null;
        }
        finished=true;
        report.Append("\nSummary: passed=").Append(passed).Append(", failed=").Append(failed).Append('\n');
        report.Append("Result: ").Append(failed==0?"PASS":"FAIL").Append('\n');
        File.WriteAllText(Path.Combine(outRoot,"saved-state-probe.txt"),report.ToString(),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outRoot,failed==0?"saved-state-PASS.txt":"saved-state-FAIL.txt"),report.ToString(),new UTF8Encoding(false));
        return failed==0?0:1;
    }

    static string progressPath;
    static volatile string currentStep="start";
    static volatile bool finished;
    static void Step(string name){
        currentStep=name;
        try{File.WriteAllText(progressPath,"step="+name+"\n"+report.ToString(),new UTF8Encoding(false));}catch(Exception){}
    }
    // A modal prompt or a loop on the hidden desktop would otherwise wait for the 900 s runner timeout with no report.
    static void StartHangWatch(string outRoot,System.Threading.Thread ui){
        var watch=new System.Threading.Thread(delegate(){
            string seen=null;int still=0;
            while(!finished){
                System.Threading.Thread.Sleep(5000);
                string now=currentStep+"|"+passed+"|"+failed;
                if(now==seen)still+=5;else{seen=now;still=0;}
                if(still<120)continue;
                var text=new StringBuilder("HANG at step=").Append(currentStep).Append('\n');
                bool suspended=false;
                try{
#pragma warning disable 618
                    ui.Suspend();suspended=true;
                    var trace=new System.Diagnostics.StackTrace(ui,false);
#pragma warning restore 618
                    var frames=trace.GetFrames();
                    int limit=frames==null?0:Math.Min(frames.Length,60);
                    for(int f=0;f<limit;f++){var m=frames[f].GetMethod();if(m==null)continue;text.Append("  ").Append(m.DeclaringType==null?"?":m.DeclaringType.FullName).Append('.').Append(m.Name).Append('\n');}
                }catch(Exception ex){text.Append("stack failed: ").Append(ex.Message).Append('\n');}
#pragma warning disable 618
                finally{if(suspended)try{ui.Resume();}catch(Exception){}}
#pragma warning restore 618
                text.Append('\n').Append(report.ToString());
                try{File.WriteAllText(Path.Combine(outRoot,"saved-state-FAIL.txt"),text.ToString(),new UTF8Encoding(false));}catch(Exception){}
                Environment.Exit(3);
            }
        });
        watch.IsBackground=true;watch.Start();
    }

    static void Assert(string name,bool ok,string detail){
        if(ok){passed++;report.Append("- PASS ").Append(name).Append('\n');}
        else{failed++;report.Append("- FAIL ").Append(name).Append(": ").Append(detail).Append('\n');}
    }

    static string BuildLargeText(int minChars,string newline){
        var builder=new StringBuilder(minChars+4096);
        int index=0;
        while(builder.Length<minChars){
            builder.Append("## Heading ").Append(index++).Append(newline)
                .Append("Body paragraph line with **bold** and `code` for saved state verification.").Append(newline).Append(newline);
        }
        return builder.ToString();
    }

    static MainWindow OpenLargeWindow(string filePath){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
        window.Show();
        window.LoadFile(filePath);
        LongLineBench.Idle();
        return window;
    }

    static void SafeClose(MainWindow window){
        if(window==null)return;
        try{
            window.FlushDocumentChanges();
            if(window.HasUnsavedChanges){
                if(window.savedBaseline!=null&&window.source!=null&&window.source.Document!=null){
                    window.savedBaseline=SavedBaseline.Capture(window.source.Document);
                    window.sourceSnapshotDirty=false;
                }else{
                    window.saved=window.text;
                }
            }
            window.savedTextMode=window.PlainText;
            window.recoveredDocument=false;
            window.CaptureTab();
            foreach(var tab in window.documents){
                // A dirty elided background tab would otherwise make Close show the save prompt on the hidden desktop.
                if((tab.SavedBaseline!=null||tab.TextElided)&&tab.Source!=null&&tab.Source.Document!=null){tab.SavedBaseline=SavedBaseline.Capture(tab.Source.Document);tab.Saved="";}
                else if(tab.SavedBaseline==null&&!tab.TextElided)tab.Saved=tab.Text;
                tab.SavedTextMode=tab.TextMode??String.Equals(Path.GetExtension(tab.Path??""),".txt",StringComparison.OrdinalIgnoreCase);
                tab.Dirty=false;tab.Recovered=false;
            }
            window.Close();
        }catch(Exception){}
        LongLineBench.Idle();
    }

    static void CaseOpenEditUndoAndSave(string outRoot){
        string dir=Path.Combine(outRoot,"case-open-save");
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"large.md");
        string saveAsFile=Path.Combine(dir,"large-save-as.md");
        string saveAsTxt=Path.Combine(dir,"large-save-as.txt");
        string initial=BuildLargeText(SavedBaseline.LargeThresholdChars+120000,"\r\n");
        File.WriteAllText(file,initial,new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);
            // Finding 5: open sets clean title and caption immediately after installing baseline.
            Assert("open.clean",!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&(window.activeDocument.Caption==null||!window.activeDocument.Caption.StartsWith("• ")),
                "dirty="+window.HasUnsavedChanges+" title="+window.Title+" caption="+window.activeDocument.Caption);
            Assert("open.compact",window.savedBaseline!=null&&window.saved==""&&window.documentText==""&&window.activeDocument.Saved==""&&window.activeDocument.Text=="",
                "baseline="+(window.savedBaseline!=null)+" savedLen="+window.saved.Length+" docTextLen="+window.documentText.Length);

            // Finding 3: version WeakReference must not pin the TextDocument change chain.
            WeakReference oldVersion=new WeakReference(window.source.Document.Version);
            window.SetMode(true);
            window.source.CaretIndex=0;
            window.source.TextArea.PerformTextInput("x");
            LongLineBench.Idle();
            Assert("type.dirty",window.HasUnsavedChanges&&window.Title.StartsWith("* "),"dirty="+window.HasUnsavedChanges);
            EditingCommands.Backspace.Execute(null,window.source.TextArea);
            LongLineBench.Idle();
            Assert("backspace.staysDirty",window.HasUnsavedChanges,"typing+backspace cleared dirty");

            window.Undo();
            window.Undo();
            LongLineBench.Idle();
            Assert("undoToClean.clean",!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&window.source.Document.Text==initial,
                "dirty="+window.HasUnsavedChanges+" title="+window.Title);
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Assert("version.notPinned",!oldVersion.IsAlive,"previous ITextSourceVersion remained pinned");

            // Finding 4: typing A -> Ctrl+S -> typing B at the same caret must keep A as a separate undo stop.
            window.source.Select(0,0);
            window.source.TextArea.PerformTextInput("A");
            LongLineBench.Idle();
            bool savedOk=window.Save(false);
            Assert("save.clean",savedOk&&!window.HasUnsavedChanges&&window.savedBaseline!=null&&window.saved=="",
                "savedOk="+savedOk+" dirty="+window.HasUnsavedChanges);
            window.source.TextArea.PerformTextInput("B");
            LongLineBench.Idle();
            Assert("typeAcrossSave.dirty",window.HasUnsavedChanges&&window.source.Document.GetText(0,2)=="AB",
                "dirty="+window.HasUnsavedChanges+" prefix="+window.source.Document.GetText(0,2));
            window.Undo();
            LongLineBench.Idle();
            Assert("typeAcrossSave.undoToSavedClean",!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&window.source.Document.GetText(0,1)=="A"&&window.source.Document.GetText(1,1)!="B",
                "dirty="+window.HasUnsavedChanges+" prefix="+window.source.Document.GetText(0,2));
            window.Undo();
            LongLineBench.Idle();
            Assert("typeAcrossSave.secondUndoDirty",window.HasUnsavedChanges&&window.Title.StartsWith("* ")&&window.source.Document.Text==initial,
                "dirty="+window.HasUnsavedChanges);
            window.Redo();
            LongLineBench.Idle();

            window.source.Document.Insert(0,"SECOND ");
            MainWindow.SaveTargetPicker=delegate(string suggested){return saveAsFile;};
            bool saveAsOk=window.Save(true);
            MainWindow.SaveTargetPicker=null;
            Assert("saveAs.clean",saveAsOk&&!window.HasUnsavedChanges&&String.Equals(window.path,saveAsFile,StringComparison.OrdinalIgnoreCase)&&window.savedBaseline!=null&&window.saved=="",
                "ok="+saveAsOk+" path="+window.path);
            Assert("saveAs.fingerprintMatches",File.Exists(saveAsFile)&&FileVersion.Read(saveAsFile)==window.documentFingerprint,
                "fpMatch="+(File.Exists(saveAsFile)?(FileVersion.Read(saveAsFile)==window.documentFingerprint).ToString():"missing"));

            // Finding 2: format-changing Save As CRLF MD -> TXT, then edit 1 char, then Ctrl+E Discard.
            MainWindow.SaveTargetPicker=delegate(string suggested){return saveAsTxt;};
            bool saveTxtOk=window.Save(true);
            MainWindow.SaveTargetPicker=null;
            string expectedTxt=window.source.Document.Text;
            Assert("saveAsTxt.clean",saveTxtOk&&window.PlainText&&!window.HasUnsavedChanges&&window.savedBaseline!=null,
                "ok="+saveTxtOk+" plain="+window.PlainText+" dirty="+window.HasUnsavedChanges);
            window.SetMode(true);
            window.source.Select(0,0);
            window.source.TextArea.PerformTextInput("Q");
            LongLineBench.Idle();
            Assert("saveAsTxt.editDirty",window.HasUnsavedChanges&&window.source.Document.GetCharAt(0)=='Q',"dirty="+window.HasUnsavedChanges);
            bool discardTxt=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            Assert("saveAsTxt.discardRestores",discardTxt&&!window.HasUnsavedChanges&&!window.editing&&window.source.Document.Text==expectedTxt,
                "ok="+discardTxt+" dirty="+window.HasUnsavedChanges+" editing="+window.editing+" eq="+(window.source.Document.Text==expectedTxt));
        }finally{
            MainWindow.SaveTargetPicker=null;
            SafeClose(window);
        }
    }

    static void CaseExternalChangeAndDiscard(string outRoot){
        string dir=Path.Combine(outRoot,"case-external-discard");
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"large-ext.md");
        string initial=BuildLargeText(SavedBaseline.LargeThresholdChars+80000,"\r\n");
        File.WriteAllText(file,initial,new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);
            window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            LongLineBench.Idle();
            bool exitDiscard=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            Assert("discard.snapshotRestore",exitDiscard&&!window.HasUnsavedChanges&&!window.editing&&window.source.Document.Text==initial&&window.savedBaseline!=null&&window.saved=="",
                "ok="+exitDiscard+" dirty="+window.HasUnsavedChanges+" editing="+window.editing);

            // Finding 1: 515 separate edits (past 512-entry history cap) + external edit + Keep + Discard.
            window.SetMode(true);
            for(int i=0;i<515;i++){
                window.source.Document.Insert(0,(i%10).ToString());
                window.source.BreakTypingRun();
            }
            LongLineBench.Idle();
            File.AppendAllText(file,"\r\nEXTERNAL_LINE\r\n",new UTF8Encoding(false));
            string seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKind=kind;return false;};
            window.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            Assert("external.keepStillHasSnapshot",seenKind=="changed-dirty"&&window.HasUnsavedChanges&&window.savedBaseline!=null&&window.saved=="",
                "kind="+seenKind+" dirty="+window.HasUnsavedChanges);

            bool exitDiscardEvicted=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            Assert("discard.after515EditsAndExternalKeep",exitDiscardEvicted&&!window.HasUnsavedChanges&&!window.editing&&window.source.Document.Text==initial,
                "ok="+exitDiscardEvicted+" dirty="+window.HasUnsavedChanges+" editing="+window.editing+" eq="+(window.source.Document.Text==initial));

            // External clean reload replaces the snapshot cleanly.
            File.AppendAllText(file,"RELOAD_MARKER\r\n",new UTF8Encoding(false));
            seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKind=kind;return true;};
            window.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            Assert("external.reloadCompact",seenKind=="changed"&&!window.HasUnsavedChanges&&window.source.Document.Text.EndsWith("RELOAD_MARKER\r\n")&&window.savedBaseline!=null&&window.saved=="",
                "kind="+seenKind+" baseline="+(window.savedBaseline!=null)+" savedLen="+window.saved.Length);
        }finally{
            MainWindow.ExternalChangeDialog=null;
            SafeClose(window);
        }
    }

    static void CaseMixedNewlineCleanSave(string outRoot){
        string dir=Path.Combine(outRoot,"case-mixed");
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"mixed.md");
        string body=BuildLargeText(SavedBaseline.LargeThresholdChars+80000,"\r\n")+"trailing lf\nmore\r\n";
        byte[] raw=new UTF8Encoding(false).GetBytes(body);
        File.WriteAllBytes(file,raw);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);
            Assert("mixed.loadedBytesKept",!window.HasUnsavedChanges&&window.documentOriginalBytes!=null&&window.savedBaseline!=null&&window.saved=="",
                "origBytes="+(window.documentOriginalBytes!=null)+" baseline="+(window.savedBaseline!=null));
            bool cleanSave=window.Save(false);
            byte[] afterClean=File.ReadAllBytes(file);
            Assert("mixed.cleanSaveKeepsBytes",cleanSave&&BytesEqual(raw,afterClean),"saved="+cleanSave+" lenMatch="+(raw.Length==afterClean.Length));

            window.SetMode(true);
            window.source.Document.Insert(0,"Z");
            window.Undo();
            LongLineBench.Idle();
            Assert("mixed.undoClean",!window.HasUnsavedChanges,"dirty after undo");
            bool undoSave=window.Save(false);
            byte[] afterUndoSave=File.ReadAllBytes(file);
            Assert("mixed.undoCleanSaveKeepsBytes",undoSave&&BytesEqual(raw,afterUndoSave),"saved="+undoSave+" lenMatch="+(raw.Length==afterUndoSave.Length));
        }finally{
            SafeClose(window);
        }
    }

    static void CaseRecoveryDraftForDirtyLargeTab(string outRoot){
        string dir=Path.Combine(outRoot,"case-recovery");
        string recoveryDir=Path.Combine(dir,"drafts");
        Directory.CreateDirectory(recoveryDir);
        string file=Path.Combine(dir,"large-rec.md");
        string initial=BuildLargeText(SavedBaseline.LargeThresholdChars+80000,"\n");
        File.WriteAllText(file,initial,new UTF8Encoding(false));
        MainWindow window=null;
        try{
            RecoveryStore.TestRoot=recoveryDir;
            window=OpenLargeWindow(file);
            var largeTab=window.activeDocument;
            window.SetMode(true);
            window.source.Document.Insert(0,"RECOVER_ME ");
            LongLineBench.Idle();
            window.CreateTab();
            LongLineBench.Idle();
            Assert("recovery.bgTabElided",largeTab.TextElided&&largeTab.Text==""&&largeTab.Dirty,
                "elided="+largeTab.TextElided+" textLen="+largeTab.Text.Length+" dirty="+largeTab.Dirty);

            window.CaptureRecoveryDraft(largeTab,true);
            RecoveryStore.ReleaseTestOwner();
            var list=RecoveryStore.List();
            RecoveryRecord found=null;
            foreach(var item in list)if(RecoveryStore.RecordId(item.File)==largeTab.RecoveryId)found=item;
            string recovered=found==null?null:RecoveryStore.Read(found.File).Text;
            Assert("recovery.draftWritten",found!=null&&recovered!=null&&recovered.StartsWith("RECOVER_ME ")&&recovered.Length==initial.Length+11,
                "found="+(found!=null)+" len="+(recovered==null?-1:recovered.Length));
        }finally{
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseTabSwitchRoundTrip(string outRoot){
        string dir=Path.Combine(outRoot,"case-tab-switch");
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"large-tab.md");
        string initial=BuildLargeText(SavedBaseline.LargeThresholdChars+80000,"\r\n");
        File.WriteAllText(file,initial,new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);
            var largeTab=window.activeDocument;
            window.SetMode(true);
            int selStart=2000;
            window.source.Select(selStart,17);
            window.source.ScrollToVerticalOffset(420);
            LongLineBench.Idle();
            double expectedOffset=window.source.VerticalOffset;

            window.CreateTab();
            window.SetText("small tab");
            window.saved="small tab";
            LongLineBench.Idle();
            Assert("tabSwitch.bgElided",largeTab.TextElided&&largeTab.Text==""&&largeTab.Saved==""&&largeTab.SavedBaseline!=null&&!largeTab.Dirty,
                "elided="+largeTab.TextElided+" dirty="+largeTab.Dirty);

            window.SwitchTab(largeTab);
            LongLineBench.Idle();
            Assert("tabSwitch.roundTripClean",!window.HasUnsavedChanges&&window.source.SelectionStart==selStart&&window.source.SelectionLength==17&&Math.Abs(window.source.VerticalOffset-expectedOffset)<2.0,
                "dirty="+window.HasUnsavedChanges+" sel="+window.source.SelectionStart+","+window.source.SelectionLength+" scroll="+window.source.VerticalOffset+"/"+expectedOffset);

            window.source.Document.Insert(0,"TAB_EDIT ");
            LongLineBench.Idle();
            window.CycleTab(1);
            LongLineBench.Idle();
            Assert("tabSwitch.bgDirtyCaption",largeTab.Dirty&&largeTab.Text==""&&largeTab.Caption.StartsWith("• "),
                "dirty="+largeTab.Dirty+" caption="+largeTab.Caption);

            window.CycleTab(1);
            LongLineBench.Idle();
            Assert("tabSwitch.roundTripDirty",window.HasUnsavedChanges&&window.source.Document.GetText(0,9)=="TAB_EDIT ",
                "dirty="+window.HasUnsavedChanges);
        }finally{
            SafeClose(window);
        }
    }

    static void CaseRound4Fixes(string outRoot){
        string dir=Path.Combine(outRoot,"case-round4-fixes");
        Directory.CreateDirectory(dir);
        string file1=Path.Combine(dir,"large-detach.md");
        string file2=Path.Combine(dir,"second-tab.md");
        string file3=Path.Combine(dir,"large-ops.md");
        string initial=BuildLargeText(SavedBaseline.LargeThresholdChars+80000,"\r\n");
        File.WriteAllText(file1,initial,new UTF8Encoding(false));
        File.WriteAllText(file2,"# Second Tab\r\n",new UTF8Encoding(false));
        File.WriteAllText(file3,initial,new UTF8Encoding(false));

        // Items 1 & 6a: SetOpenInTabs(false) detaching a clean background large tab must show clean title/caption and re-capture baseline.
        MainWindow tabHost=null;
        MainWindow detached=null;
        try{
            tabHost=new MainWindow();
            tabHost.Show();
            tabHost.SetOpenInTabs(true);
            tabHost.LoadFile(file1);
            LongLineBench.Idle();
            DocumentTab largeTab=tabHost.activeDocument;
            ICSharpCode.AvalonEdit.Document.ITextSource oldSnapshot=tabHost.savedBaseline!=null?tabHost.savedBaseline.Snapshot:null;
            tabHost.LoadFile(file2);
            LongLineBench.Idle();
            if(largeTab!=null&&largeTab.SavedBaseline!=null)oldSnapshot=largeTab.SavedBaseline.Snapshot;

            tabHost.SetOpenInTabs(false);
            LongLineBench.Idle();
            foreach(Window candidate in Application.Current.Windows){
                var candidateWindow=candidate as MainWindow;
                if(candidateWindow!=null&&!Object.ReferenceEquals(candidateWindow,tabHost)&&String.Equals(candidateWindow.path,file1,StringComparison.OrdinalIgnoreCase)){
                    detached=candidateWindow;
                    break;
                }
            }
            Assert("round4.detachedFound",detached!=null,"detached clean large window not found");
            Assert("round4.detachedCleanTitle",detached!=null&&!detached.HasUnsavedChanges&&!detached.Title.StartsWith("* ")&&detached.activeDocument!=null&&!detached.activeDocument.Caption.StartsWith("• "),
                "dirty="+(detached!=null?detached.HasUnsavedChanges.ToString():"null")+" title="+(detached!=null?detached.Title:"null")+" caption="+(detached!=null&&detached.activeDocument!=null?detached.activeDocument.Caption:"null"));
            Assert("round4.detachedFreshBaseline",detached!=null&&detached.savedBaseline!=null&&(oldSnapshot==null||!Object.ReferenceEquals(detached.savedBaseline.Snapshot,oldSnapshot)),
                "freshBaseline="+(detached!=null&&detached.savedBaseline!=null));

            if(detached!=null){
                MainWindow closedDetached=detached;
                detached=null;
                SafeClose(closedDetached);
                // Item 6c(ii): Closed must clear savedBaseline and bufferTextElided.
                Assert("round4.closedClearsElision",closedDetached.savedBaseline==null&&!closedDetached.bufferTextElided,
                    "baselineNull="+(closedDetached.savedBaseline==null)+" elided="+closedDetached.bufferTextElided);
            }
        }finally{
            if(detached!=null)SafeClose(detached);
            SafeClose(tabHost);
        }

        // Items 3, 4, 5, 6c(i), 7.
        MainWindow window=null;
        try{
            window=new MainWindow();
            window.Show();
            window.SetOpenInTabs(false);
            window.LoadFile(file3);
            LongLineBench.Idle();

            // Item 4: UpdateStatusText / ShowStatusNotice / ClearStatusNotice must not materialize documentText on clean elided docs.
            window.UpdateStatusText();
            window.ShowStatusNotice("notice");
            window.ClearStatusNotice();
            window.UpdateStatusText();
            LongLineBench.Idle();
            Assert("round4.statusKeepsElision",window.bufferTextElided&&window.documentText==""&&!window.sourceSnapshotDirty,
                "elided="+window.bufferTextElided+" docLen="+window.documentText.Length+" dirty="+window.sourceSnapshotDirty);

            // Item 3: Backspace -> Ctrl+S -> Backspace -> Undo must stop cleanly at the post-save state.
            window.SetMode(true);
            window.source.Select(2,0);
            EditingCommands.Backspace.Execute(null,window.source.TextArea);
            LongLineBench.Idle();
            string afterFirstBackspace=window.source.Document.GetText(0,16);
            bool savedOk=window.Save(false);
            Assert("round4.backspaceSaveClean",savedOk&&!window.HasUnsavedChanges,"savedOk="+savedOk+" dirty="+window.HasUnsavedChanges);
            EditingCommands.Backspace.Execute(null,window.source.TextArea);
            LongLineBench.Idle();
            Assert("round4.backspaceAfterSaveDirty",window.HasUnsavedChanges,"dirty="+window.HasUnsavedChanges);
            window.Undo();
            LongLineBench.Idle();
            Assert("round4.backspaceUndoToSavedClean",!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&window.source.Document.GetText(0,16)==afterFirstBackspace,
                "dirty="+window.HasUnsavedChanges+" title="+window.Title);
            window.Undo();
            LongLineBench.Idle();
            Assert("round4.backspaceSecondUndoDirty",window.HasUnsavedChanges&&window.source.Document.Text==initial,
                "dirty="+window.HasUnsavedChanges);
            window.Redo();
            LongLineBench.Idle();
            Assert("round4.backspaceRedoToSavedClean",!window.HasUnsavedChanges,"dirty="+window.HasUnsavedChanges);

            // Item 5: Reading text on a dirty elided doc caches DirtyVersion so repeated HasUnsavedChanges stays O(1) and accurate.
            window.source.Document.Replace(0,1,"X");
            LongLineBench.Idle();
            Assert("round4.dirtyBeforeTextRead",window.HasUnsavedChanges,"dirty="+window.HasUnsavedChanges);
            string materialized=window.text;
            Assert("round4.dirtyAfterTextRead",materialized.Length>0&&window.bufferTextElided&&window.documentText==""&&window.HasUnsavedChanges&&window.HasUnsavedChanges&&window.savedBaseline!=null&&window.savedBaseline.DirtyVersion!=null&&Object.ReferenceEquals(window.savedBaseline.DirtyVersion.Target,window.source.Document.Version),
                "dirty="+window.HasUnsavedChanges+" hasDirtyVer="+(window.savedBaseline!=null&&window.savedBaseline.DirtyVersion!=null));
            window.Undo();
            LongLineBench.Idle();
            Assert("round4.undoClearsDirtyVersion",!window.HasUnsavedChanges&&(window.savedBaseline==null||window.savedBaseline.DirtyVersion==null),
                "dirty="+window.HasUnsavedChanges);

            // Item 6c(i): Saving a document that shrunk below LargeThresholdChars resets elision flags and stores full documentText.
            window.source.Document.Replace(0,window.source.Document.TextLength,"small after large");
            LongLineBench.Idle();
            bool shrunkSaved=window.Save(false);
            Assert("round4.shrunkSaveResetsElision",shrunkSaved&&!window.HasUnsavedChanges&&window.savedBaseline==null&&!window.bufferTextElided&&window.documentText=="small after large"&&window.saved=="small after large",
                "savedOk="+shrunkSaved+" elided="+window.bufferTextElided+" baselineNull="+(window.savedBaseline==null));

            // Item 7: Translations exist for discard-restore failure notice.
            string koNotice="마지막 저장 상태를 복원할 수 없어 편집 상태를 유지합니다.";
            Assert("round4.localization",MainWindow.TranslatedText("en",koNotice)!=koNotice&&MainWindow.TranslatedText("ja",koNotice)!=koNotice&&MainWindow.TranslatedText("zh-CN",koNotice)!=koNotice&&MainWindow.TranslatedText("zh-TW",koNotice)!=koNotice,
                "missing translation for discard-restore failure notice");
        }finally{
            SafeClose(window);
        }
    }

    static void CaseSolConflictAndApproval(string outRoot){
        string dir=Path.Combine(outRoot,"case-sol-conflict");
        Directory.CreateDirectory(dir);
        // Files moved away by an earlier run would make the File.Move below throw.
        foreach(string stale in new[]{"removed-1.md","removed-2.md"}){string old=Path.Combine(dir,stale);if(File.Exists(old))File.Delete(old);}
        string file1=Path.Combine(dir,"removed-replaced.md");
        string file2=Path.Combine(dir,"overwrite-stale.md");
        string file3=Path.Combine(dir,"flush-race.md");
        string file4=Path.Combine(dir,"saveas-retry.md");
        File.WriteAllText(file1,"orig1\r\n",new UTF8Encoding(false));
        File.WriteAllText(file2,"v0\r\n",new UTF8Encoding(false));
        File.WriteAllText(file3,"v0\r\n",new UTF8Encoding(false));
        File.WriteAllText(file4,"v0\r\n",new UTF8Encoding(false));

        MainWindow window=null;
        try{
            // Item 1: removed -> dismissal records "missing" -> sync replacement triggers conflict; absent still recreates.
            window=OpenLargeWindow(file1);
            window.SetMode(true);
            window.source.Document.Insert(0,"EDIT ");
            LongLineBench.Idle();
            File.Move(file1,Path.Combine(dir,"removed-1.md"));
            string seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKind=kind;return true;};
            window.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            Assert("sol1.removedRecordedMissing",seenKind=="removed"&&window.documentFingerprint=="missing"&&window.documentStamp!=null&&!window.documentStamp.Exists,
                "kind="+seenKind+" fp="+window.documentFingerprint);

            File.WriteAllText(file1,"SYNC_REPLACEMENT\r\n",new UTF8Encoding(false));
            bool threwConflict=false;
            try{window.Save(false);}catch(SaveConflictException){threwConflict=true;}
            Assert("sol1.replacementTriggersConflict",threwConflict&&File.ReadAllText(file1,new UTF8Encoding(false))=="SYNC_REPLACEMENT\r\n",
                "threw="+threwConflict);

            seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKind=kind;return false;};
            bool savedCancelled=window.Save(false);
            MainWindow.ExternalChangeDialog=null;
            Assert("sol1.overwritePromptShown",seenKind=="overwrite"&&!savedCancelled&&File.ReadAllText(file1,new UTF8Encoding(false))=="SYNC_REPLACEMENT\r\n",
                "kind="+seenKind+" saved="+savedCancelled);

            File.Move(file1,Path.Combine(dir,"removed-2.md"));
            bool recreated=window.Save(false);
            Assert("sol1.missingAllowsRecreation",recreated&&File.Exists(file1)&&File.ReadAllText(file1,new UTF8Encoding(false))=="EDIT orig1\r\n",
                "recreated="+recreated);
            SafeClose(window);window=null;

            // Item 2a: Overwrite approval must bind to pre-prompt hash, not newer external edits made while prompt is open.
            window=OpenLargeWindow(file2);
            window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            LongLineBench.Idle();
            File.WriteAllText(file2,"v1\r\n",new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(file2,DateTime.UtcNow.AddSeconds(5));
            seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){
                seenKind=kind;
                File.WriteAllText(file2,"v2_unseen\r\n",new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(file2,DateTime.UtcNow.AddSeconds(10));
                return true;
            };
            bool threwStale=false;
            try{window.Save(false);}catch(SaveConflictException){threwStale=true;}
            MainWindow.ExternalChangeDialog=null;
            Assert("sol2a.staleOverwriteBlocked",seenKind=="overwrite"&&threwStale&&File.ReadAllText(file2,new UTF8Encoding(false))=="v2_unseen\r\n",
                "kind="+seenKind+" threw="+threwStale);
            SafeClose(window);window=null;

            // Item 2b: Revalidate right before atomic replace after temp file is flushed.
            window=OpenLargeWindow(file3);
            window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            LongLineBench.Idle();
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase=="durable-temp")File.WriteAllText(file3,"v_flush_race\r\n",new UTF8Encoding(false));
            };
            bool threwFlush=false;
            try{window.Save(false);}catch(SaveConflictException){threwFlush=true;}
            MainWindow.AtomicWriteObserver=null;
            Assert("sol2b.preReplaceRevalidates",threwFlush&&File.ReadAllText(file3,new UTF8Encoding(false))=="v_flush_race\r\n"&&Directory.GetFiles(dir,".mdnote-*.tmp").Length==0,
                "threw="+threwFlush+" temps="+Directory.GetFiles(dir,".mdnote-*.tmp").Length);
            SafeClose(window);window=null;

            // Item 2c: Save As conflict retry exempts per version, not per path.
            window=OpenLargeWindow(file4);
            window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            LongLineBench.Idle();
            File.WriteAllText(file4,"v1\r\n",new UTF8Encoding(false));
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.Yes;
            int pickerCalls=0;
            MainWindow.SaveTargetPicker=delegate(string suggested){
                pickerCalls++;
                File.WriteAllText(file4,"v2_during_saveas\r\n",new UTF8Encoding(false));
                MainWindow.ConflictAnswer=MessageBoxResult.No;
                return file4;
            };
            bool retrySaved=window.Save(false);
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            Assert("sol2c.saveAsRetryPerVersion",!retrySaved&&pickerCalls==1&&MainWindow.ConflictPrompts==2&&File.ReadAllText(file4,new UTF8Encoding(false))=="v2_during_saveas\r\n",
                "saved="+retrySaved+" picker="+pickerCalls+" prompts="+MainWindow.ConflictPrompts);

            // Same version (unchanged since conflict) still succeeds in one prompt.
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.Yes;
            MainWindow.SaveTargetPicker=delegate(string suggested){return file4;};
            bool sameVersionSaved=window.Save(false);
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            Assert("sol2c.sameVersionRetrySucceeds",sameVersionSaved&&MainWindow.ConflictPrompts==1&&File.ReadAllText(file4,new UTF8Encoding(false))=="LOCAL v0\r\n",
                "saved="+sameVersionSaved+" prompts="+MainWindow.ConflictPrompts);
        }finally{
            MainWindow.ExternalChangeDialog=null;
            MainWindow.AtomicWriteObserver=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            SafeClose(window);
        }
    }

    static void CaseSolDialogActivationDeferral(string outRoot){
        string dir=Path.Combine(outRoot,"case-sol-activation");
        Directory.CreateDirectory(dir);
        string fileA=Path.Combine(dir,"tabA.md");
        string fileB=Path.Combine(dir,"tabB.md");
        File.WriteAllText(fileA,"Tab A\r\n",new UTF8Encoding(false));
        File.WriteAllText(fileB,"Tab B\r\n",new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(fileA);
            var tabA=window.activeDocument;
            window.LoadFile(fileB);
            LongLineBench.Idle();
            var tabB=window.activeDocument;
            window.SwitchTab(tabA);
            LongLineBench.Idle();

            window.BeginDocumentDialog();
            DocumentActivation.DispatchFiles(Application.Current,new[]{fileB});
            LongLineBench.Idle();
            bool stayedOnA=Object.ReferenceEquals(window.activeDocument,tabA);
            window.EndDocumentDialog();
            LongLineBench.Idle();
            bool switchedToB=Object.ReferenceEquals(window.activeDocument,tabB);
            Assert("sol3.deferredActivationDuringDialog",stayedOnA&&switchedToB,"stayedOnA="+stayedOnA+" switchedToB="+switchedToB);
        }finally{
            SafeClose(window);
        }
    }

    static void CaseSolSessionRestoreKeepsDurableCopy(string outRoot){
        string dir=Path.Combine(outRoot,"case-sol-session");
        string recoveryDir=Path.Combine(dir,"drafts");
        Directory.CreateDirectory(recoveryDir);
        RecoveryStore.TestRoot=recoveryDir;
        MainWindow window=null;
        try{
            string sessionGroup="0123456789ab";
            var record=new RecoveryRecord {
                Name="unsaved.md",OriginalPath="",PlainText=false,CodePage=65001,Bom=false,
                Newline="\r\n",Caret=4,Fingerprint="",Clean=false,Active=true
            };
            bool wroteSession=RecoveryStore.WriteSession(sessionGroup,1,0,record,null,"UNSAVED SESSION\r\n");
            RecoveryStore.ReleaseTestOwner();
            var sessions=RecoveryStore.ReadSessions();
            Assert("sol4.sessionPrepared",wroteSession&&sessions.Count==1,"wrote="+wroteSession+" count="+sessions.Count);
            string sessionFile=sessions[0].File;
            sessions[0].LoadedText=RecoveryStore.Read(sessionFile).Text;

            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            window.RestoreSessionGroup(sessions);
            LongLineBench.Idle();
            Assert("sol4.keptBeforeReplacement",File.Exists(sessionFile)&&window.text=="UNSAVED SESSION\r\n"&&window.HasUnsavedChanges,
                "exists="+File.Exists(sessionFile)+" dirty="+window.HasUnsavedChanges);

            // Replacement write queued while writer is held: session file still stays until commit.
            var tab=window.activeDocument;
            RecoveryStore.TestWriter.Wait();
            bool stillThereWhileWriting=false;
            try{
                window.CaptureRecoveryDraft(tab,false);
                stillThereWhileWriting=File.Exists(sessionFile);
            }finally{
                RecoveryStore.TestWriter.Release();
            }
            // Wait for background SaveAsync + continuation to finish.
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(File.Exists(sessionFile)&&watch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            RecoveryStore.ReleaseTestOwner();
            var crashList=RecoveryStore.List();
            bool hasReplacement=false;
            foreach(var item in crashList)if(RecoveryStore.RecordId(item.File)==tab.RecoveryId)hasReplacement=true;
            Assert("sol4.deletedOnlyAfterCommit",stillThereWhileWriting&&!File.Exists(sessionFile)&&hasReplacement,
                "whileWriting="+stillThereWhileWriting+" sessionGone="+(!File.Exists(sessionFile))+" hasReplacement="+hasReplacement);
        }finally{
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseSolExplicitEncodingReloadAndRestore(string outRoot){
        string dir=Path.Combine(outRoot,"case-sol-encoding");
        string recoveryDir=Path.Combine(dir,"drafts");
        Directory.CreateDirectory(recoveryDir);
        string file=Path.Combine(dir,"utf16-nobom.txt");
        Encoding utf16NoBom=new UnicodeEncoding(false,false,true);
        File.WriteAllBytes(file,utf16NoBom.GetBytes("Hello\r\nWorld\r\n"));
        MainWindow window=null,restoredWindow=null;
        try{
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            window.EnqueueFileOperation(new MainWindow.FileOperation {Name=file,CodePage=1200});
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(window.fileOpenRunning&&wait.ElapsedMilliseconds<10000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            LongLineBench.Idle();
            Assert("sol5.explicitOpen",window.explicitCodePage==1200&&window.documentEncoding.CodePage==1200&&window.text=="Hello\r\nWorld\r\n",
                "cp="+(window.explicitCodePage.HasValue?window.explicitCodePage.Value.ToString():"null")+" docCp="+window.documentEncoding.CodePage);

            // External reload preserves BOM-less UTF-16 LE instead of decoding as UTF-8 with NULs.
            File.WriteAllBytes(file,utf16NoBom.GetBytes("Reloaded\r\nOK\r\n"));
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(5));
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){return true;};
            window.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            Assert("sol5.reloadKeepsExplicit",window.explicitCodePage==1200&&window.documentEncoding.CodePage==1200&&window.text=="Reloaded\r\nOK\r\n",
                "cp="+(window.explicitCodePage.HasValue?window.explicitCodePage.Value.ToString():"null")+" docCp="+window.documentEncoding.CodePage);

            // Clean session capture + restore preserves explicitCodePage.
            RecoveryStore.TestRoot=recoveryDir;
            bool captured=window.CaptureSessionForClose();
            RecoveryStore.ReleaseTestOwner();
            var sessions=RecoveryStore.ReadSessions();
            Assert("sol5.sessionCapturedCodePage",captured&&sessions.Count==1&&sessions[0].ExplicitCodePage==1200,
                "captured="+captured+" count="+sessions.Count);
            SafeClose(window);window=null;

            // Simulate RestoreSession background read + UI apply.
            var rec=sessions[0];
            string nl;bool norm;
            rec.LoadedText=MainWindow.ReadTextFileForOpen(rec.OriginalPath,rec.ExplicitCodePage,out rec.LoadEncoding,out rec.LoadFingerprint,out rec.LoadBytes,out nl,out norm);
            restoredWindow=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            restoredWindow.Show();
            restoredWindow.RestoreSessionGroup(sessions);
            LongLineBench.Idle();
            Assert("sol5.sessionRestoreKeepsExplicit",restoredWindow.explicitCodePage==1200&&restoredWindow.documentEncoding.CodePage==1200&&restoredWindow.text=="Reloaded\r\nOK\r\n",
                "cp="+(restoredWindow.explicitCodePage.HasValue?restoredWindow.explicitCodePage.Value.ToString():"null")+" docCp="+restoredWindow.documentEncoding.CodePage);

            // External reload conflict (file rewritten with UTF-8 BOM): asks user and falls back if approved.
            byte[] utf8Bom=new byte[]{0xEF,0xBB,0xBF};
            byte[] body=new UTF8Encoding(false).GetBytes("UTF8_NOW\r\n");
            byte[] combined=new byte[utf8Bom.Length+body.Length];
            Buffer.BlockCopy(utf8Bom,0,combined,0,utf8Bom.Length);
            Buffer.BlockCopy(body,0,combined,utf8Bom.Length,body.Length);
            File.WriteAllBytes(file,combined);
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(10));
            var seenKinds=new List<string>();
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKinds.Add(kind);return true;};
            restoredWindow.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            Assert("sol5.reloadConflictAsksAndFallsBack",seenKinds.Count==2&&seenKinds[0]=="changed"&&seenKinds[1]=="encoding-conflict"&&restoredWindow.documentEncoding.CodePage==65001&&!restoredWindow.explicitCodePage.HasValue&&restoredWindow.text=="UTF8_NOW\r\n",
                "kinds="+String.Join(",",seenKinds.ToArray())+" docCp="+restoredWindow.documentEncoding.CodePage);
        }finally{
            MainWindow.ExternalChangeDialog=null;
            SafeClose(restoredWindow);
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseSolDiscardRestoresFormatAndModeDirty(string outRoot){
        string dir=Path.Combine(outRoot,"case-sol-discard-format");
        Directory.CreateDirectory(dir);
        string mdFile=Path.Combine(dir,"heading.md");
        string plainMdFile=Path.Combine(dir,"plain.md");
        File.WriteAllText(mdFile,"# Heading\r\n",new UTF8Encoding(false));
        File.WriteAllText(plainMdFile,"plain only\n",new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(mdFile);
            window.SetMode(true);
            window.ToggleTextModeNow();
            LongLineBench.Idle();
            Assert("sol9.toggleToTxtDirty",window.PlainText&&window.HasUnsavedChanges&&window.text=="Heading\n",
                "plain="+window.PlainText+" dirty="+window.HasUnsavedChanges+" text="+window.text.Replace("\r","\\r").Replace("\n","\\n"));
            bool discarded=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            LongLineBench.Idle();
            Assert("sol9.discardRestoresFormat",discarded&&!window.PlainText&&!window.HasUnsavedChanges&&window.text=="# Heading\r\n",
                "ok="+discarded+" plain="+window.PlainText+" dirty="+window.HasUnsavedChanges);
            SafeClose(window);window=null;

            // Identical text after mode change still counts as unsaved.
            window=OpenLargeWindow(plainMdFile);
            window.SetMode(true);
            window.ToggleTextModeNow();
            LongLineBench.Idle();
            Assert("sol9.identicalTextModeDirty",window.PlainText&&window.text=="plain only\n"&&window.text==window.saved&&window.HasUnsavedChanges&&window.Title.StartsWith("* "),
                "plain="+window.PlainText+" dirty="+window.HasUnsavedChanges+" title="+window.Title+" text="+window.text.Replace("\r","\\r").Replace("\n","\\n"));
            var bgTab=window.activeDocument;
            window.CreateTab();
            LongLineBench.Idle();
            Assert("sol9.bgTabModeDirty",window.TabHasUnsavedChanges(bgTab),"bg dirty=false");
            window.SwitchTab(bgTab);
            bool discardedPlain=window.ApplyEditExit(MainWindow.SaveChoice.Discard);
            Assert("sol9.identicalDiscardRestoresMode",discardedPlain&&!window.PlainText&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* "),
                "ok="+discardedPlain+" plain="+window.PlainText+" dirty="+window.HasUnsavedChanges);
        }finally{
            SafeClose(window);
        }
    }

    static void CaseSolCrOnlyTxtMdRoundTrip(){
        string crSample="1. first\r5. fifth\r1) paren\r  \rplain";
        string crMd=MainWindow.LiteralMarkdown(crSample);
        string crBack=MarkdownPlainText.Convert(crMd);
        Assert("sol10.crPreservesNumberingAndBlankSpaces",crMd.IndexOf('\n')<0&&crMd.Contains("5&#46;")&&crMd.Contains("1&#41;")&&crMd.Contains("&#32;&#32;")&&MainWindow.Canonical(crBack)==MainWindow.Canonical(crSample),
            "md="+crMd.Replace("\r","\\r")+" back="+crBack.Replace("\n","\\n"));

        string lfSample="a\n1. x\n5. y";
        string crlfSample="a\r\n1. x\r\n5. y";
        string crNum="a\r1. x\r5. y";
        string backLf=MainWindow.Canonical(MarkdownPlainText.Convert(MainWindow.LiteralMarkdown(lfSample)));
        string backCrlf=MainWindow.Canonical(MarkdownPlainText.Convert(MainWindow.LiteralMarkdown(crlfSample)));
        string backCr=MainWindow.Canonical(MarkdownPlainText.Convert(MainWindow.LiteralMarkdown(crNum)));
        Assert("sol10.crLfCrlfUniform",backLf==backCrlf&&backLf==backCr&&backCr=="a\n1. x\n5. y",
            "lf="+backLf.Replace("\n","\\n")+" cr="+backCr.Replace("\n","\\n"));
    }

    static void WriteTestPng(string file){
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(8,8,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        var visual=new System.Windows.Media.DrawingVisual();
        using(var context=visual.RenderOpen())context.DrawRectangle(System.Windows.Media.Brushes.SteelBlue,null,new Rect(0,0,8,8));
        bitmap.Render(visual);
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }

    static void CaseR5SaveRacesAndConflicts(string outRoot){
        string dir=Path.Combine(outRoot,"case-r5-save-races");
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        string s1=Path.Combine(dir,"s1.md");
        // A fresh name per run: a file moved here by an earlier run would make File.Move throw.
        string s1Moved=Path.Combine(dir,"s1-moved-"+DateTime.Now.Ticks+".md");
        string k1=Path.Combine(dir,"k1.md");
        string s2Src=Path.Combine(dir,"s2-src.md");
        string s2Dst=Path.Combine(dir,"s2-dst.md");
        File.WriteAllText(s1,"s1_init\r\n",utf8);
        File.WriteAllText(k1,"H1\r\n",utf8);
        File.WriteAllText(s2Src,"SRC\r\n",utf8);
        File.WriteAllText(s2Dst,"DST_V1\r\n",utf8);
        MainWindow window=null;
        try{
            // S#1: Recreated file appearing before move must throw SaveConflictException instead of overwriting.
            window=OpenLargeWindow(s1);
            window.SetMode(true);
            File.Move(s1,s1Moved);
            string seenKind=null;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){seenKind=kind;return true;};
            window.RunExternalCheck();
            MainWindow.ExternalChangeDialog=null;
            window.source.Document.Insert(0,"NEW ");
            LongLineBench.Idle();
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase=="before-move"&&!File.Exists(s1))File.WriteAllText(s1,"APPEARED\r\n",utf8);
            };
            bool threwS1=false;
            try{window.Save(false);}catch(SaveConflictException){threwS1=true;}
            MainWindow.AtomicWriteObserver=null;
            Assert("r5.s1MissingRecreateRace",seenKind=="removed"&&threwS1&&File.ReadAllText(s1,utf8)=="APPEARED\r\n",
                "kind="+seenKind+" threw="+threwS1+" disk="+File.ReadAllText(s1,utf8));
            SafeClose(window);window=null;

            // K1: Approved overwrite that fails during write must NOT adopt the external disk version.
            window=OpenLargeWindow(k1);
            window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            LongLineBench.Idle();
            File.WriteAllText(k1,"H2\r\n",utf8);
            File.SetLastWriteTimeUtc(k1,DateTime.UtcNow.AddSeconds(5));
            string h2Version=FileVersion.Read(k1);
            int k1Prompts=0;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){if(kind=="overwrite")k1Prompts++;return true;};
            MainWindow.AtomicWriteObserver=delegate(string phase){if(phase=="durable-temp")throw new IOException("simulated write failure");};
            bool threwK1=false;
            try{window.Save(false);}catch(IOException){threwK1=true;}
            MainWindow.AtomicWriteObserver=null;
            bool versionKeptOld=window.documentFingerprint!=h2Version&&File.ReadAllText(k1,utf8)=="H2\r\n";
            bool secondSaveOk=window.Save(false);
            MainWindow.ExternalChangeDialog=null;
            Assert("r5.k1FailedOverwriteKeepsOldVersion",threwK1&&versionKeptOld&&k1Prompts==2&&secondSaveOk&&File.ReadAllText(k1,utf8)=="LOCAL H1\r\n",
                "threw="+threwK1+" kept="+versionKeptOld+" prompts="+k1Prompts+" second="+secondSaveOk);
            SafeClose(window);window=null;

            // S#2: Save As destination version captured at target pick and validated before commit.
            window=OpenLargeWindow(s2Src);
            window.SetMode(true);
            window.source.Document.Insert(0,"NEW_");
            LongLineBench.Idle();
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.Yes;
            bool racedOnce=false;
            MainWindow.SaveTargetPicker=delegate(string suggested){return s2Dst;};
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase=="durable-temp"&&!racedOnce){racedOnce=true;File.WriteAllText(s2Dst,"DST_V2_RACE\r\n",utf8);}
            };
            bool savedS2=window.Save(true);
            MainWindow.AtomicWriteObserver=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            Assert("r5.s2SaveAsDestinationRace",racedOnce&&savedS2&&MainWindow.ConflictPrompts==1&&File.ReadAllText(s2Dst,utf8)=="NEW_SRC\r\n",
                "raced="+racedOnce+" saved="+savedS2+" prompts="+MainWindow.ConflictPrompts);
            SafeClose(window);window=null;
        }finally{
            MainWindow.ExternalChangeDialog=null;
            MainWindow.AtomicWriteObserver=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            SafeClose(window);
        }
    }

    static void CaseR5RecoveryAndLaunch(string outRoot){
        string dir=Path.Combine(outRoot,"case-r5-recovery-launch");
        string recoveryDir=Path.Combine(dir,"drafts");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(recoveryDir);
        var utf8=new UTF8Encoding(false);
        RecoveryStore.TestRoot=recoveryDir;
        MainWindow window=null;
        var extraWindows=new List<MainWindow>();
        bool oldSession=MainWindow.sessionEnding;
        try{
            // S#4: Cancelled shutdown writes synchronous crash draft BEFORE dropping session group.
            string s4=Path.Combine(dir,"s4.md");
            File.WriteAllText(s4,"S4_BASE\r\n",utf8);
            window=OpenLargeWindow(s4);
            window.continueSession=true;
            window.SetMode(true);
            window.source.Document.Insert(0,"UNSAVED_S4 ");
            LongLineBench.Idle();
            MainWindow.FlushAllForSessionEnd();
            RecoveryStore.ReleaseTestOwner();
            var sessionBeforeCancel=RecoveryStore.ReadSessions();
            MainWindow.ResetSessionEndState();
            RecoveryStore.ReleaseTestOwner();
            var sessionAfterCancel=RecoveryStore.ReadSessions();
            var crashDraftsAfterCancel=RecoveryStore.List();
            window.continueSession=false;
            Assert("r5.s4CancelledShutdownKeepsDraft",sessionBeforeCancel.Count==1&&sessionAfterCancel.Count==0&&crashDraftsAfterCancel.Count==1,
                "before="+sessionBeforeCancel.Count+" afterSess="+sessionAfterCancel.Count+" crash="+crashDraftsAfterCancel.Count);
            SafeClose(window);window=null;

            // K9: All multi-window session groups are restored before OpenLaunchFiles runs.
            string k9a=Path.Combine(dir,"k9a.md");
            string k9b=Path.Combine(dir,"k9b.md");
            File.WriteAllText(k9a,"K9A\r\n",utf8);
            File.WriteAllText(k9b,"K9B\r\n",utf8);
            var recA=new RecoveryRecord {
                Name="k9a.md",OriginalPath=k9a,PlainText=false,CodePage=65001,Bom=false,Newline="\r\n",Clean=true,Active=true,
                LoadedText="K9A\r\n",LoadEncoding=utf8,LoadFingerprint=FileVersion.Read(k9a)
            };
            var recB=new RecoveryRecord {
                Name="k9b.md",OriginalPath=k9b,PlainText=false,CodePage=65001,Bom=false,Newline="\r\n",Clean=true,Active=true,
                LoadedText="K9B\r\n",LoadEncoding=utf8,LoadFingerprint=FileVersion.Read(k9b)
            };
            var groups=new List<List<RecoveryRecord>> {new List<RecoveryRecord> {recA},new List<RecoveryRecord> {recB}};
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            MainWindow.PrepareLaunchFiles(new[]{k9b});
            window.RestoreSessionGroupsAndLaunch(groups);
            LongLineBench.Idle();
            int holders=0;
            string fullK9b=Path.GetFullPath(k9b);
            foreach(Window candidate in Application.Current.Windows){
                var editor=candidate as MainWindow;
                if(editor==null)continue;
                if(!Object.ReferenceEquals(editor,window))extraWindows.Add(editor);
                foreach(var tab in editor.documents){
                    string tabPath=Object.ReferenceEquals(tab,editor.activeDocument)?editor.path:tab.Path;
                    if(!String.IsNullOrEmpty(tabPath)&&String.Equals(Path.GetFullPath(tabPath),fullK9b,StringComparison.OrdinalIgnoreCase))holders++;
                }
            }
            Assert("r5.k9MultiWindowSessionBeforeLaunchFile",holders==1,"holders="+holders);
            foreach(var extra in extraWindows)SafeClose(extra);
            extraWindows.Clear();
            SafeClose(window);window=null;

            // K13: Closing the last window synchronously flushes deferred Explorer activation before Close completes.
            string k13a=Path.Combine(dir,"k13a.md");
            string k13b=Path.Combine(dir,"k13b.md");
            File.WriteAllText(k13a,"KEEP\r\n",utf8);
            File.WriteAllText(k13b,"DEFERRED\r\n",utf8);
            window=OpenLargeWindow(k13a);
            window.BeginDocumentDialog();
            DocumentActivation.DispatchFiles(Application.Current,new[]{k13b});
            window.EndDocumentDialog();
            // Close immediately (before Background idle) to confirm OnWindowClosing flushes synchronously for the last window.
            window.Close();
            window=null;
            MainWindow openedDeferred=null;
            string fullK13b=Path.GetFullPath(k13b);
            foreach(Window candidate in Application.Current.Windows){
                var editor=candidate as MainWindow;
                if(editor==null||editor.placementClosed)continue;
                if(!String.IsNullOrEmpty(editor.path)&&String.Equals(Path.GetFullPath(editor.path),fullK13b,StringComparison.OrdinalIgnoreCase)){openedDeferred=editor;extraWindows.Add(editor);}
            }
            LongLineBench.Idle();
            Assert("r5.k13LastWindowCloseFlushesDeferred",openedDeferred!=null&&openedDeferred.text=="DEFERRED\r\n",
                "opened="+(openedDeferred!=null));
            foreach(var extra in extraWindows)SafeClose(extra);
            extraWindows.Clear();
        }finally{
            MainWindow.PrepareLaunchFiles(null);
            MainWindow.sessionEnding=oldSession;
            foreach(var extra in extraWindows)SafeClose(extra);
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseR5ModesHistoryImagesAndZoom(string outRoot){
        string dir=Path.Combine(outRoot,"case-r5-modes-history-zoom");
        string tempDir=Path.Combine(dir,"img-temp");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(tempDir);
        var utf8=new UTF8Encoding(false);
        MainWindow window=null,otherWindow=null;
        try{
            // K11: Toggling TXT on a brand-new empty untitled tab keeps it clean (active and in background).
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            window.SetMode(true);
            var firstTab=window.activeDocument;
            window.ToggleTextModeNow();
            LongLineBench.Idle();
            bool cleanActive=window.PlainText&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* ");
            window.CreateTab();
            LongLineBench.Idle();
            bool cleanBg=!window.TabHasUnsavedChanges(firstTab);
            Assert("r5.k11EmptyUntitledTxtToggleClean",cleanActive&&cleanBg,"active="+cleanActive+" bg="+cleanBg);
            SafeClose(window);window=null;

            // K14: Cancelling a queued large (>=256 KB) TXT toggle from Read mode returns to Read mode.
            string k14File=Path.Combine(dir,"k14-large.md");
            File.WriteAllText(k14File,BuildLargeText(270000,"\n"),utf8);
            window=OpenLargeWindow(k14File);
            window.SetMode(false);
            LongLineBench.Idle();
            bool startsRead=!window.editing;
            window.ToggleTextModeNow();
            window.CancelFileOpen();
            LongLineBench.Idle();
            Assert("r5.k14CancelledLargeTxtToggleKeepsRead",startsRead&&!window.editing&&!window.PlainText,
                "startsRead="+startsRead+" editing="+window.editing+" plain="+window.PlainText);
            SafeClose(window);window=null;

            // S#6 & N1: Failed Save As keeps History free of image link rewrites; blocked image folder fails visibly.
            string stagedPng=Path.Combine(tempDir,"staged.png");
            WriteTestPng(stagedPng);
            MainWindow.ImageTempFolderOverride=tempDir;
            string otherFile=Path.Combine(dir,"in-use.md");
            File.WriteAllText(otherFile,"OTHER\r\n",utf8);
            otherWindow=OpenLargeWindow(otherFile);

            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            window.SetMode(true);
            string stagedRef=MarkdownCommands.ImageReference("",stagedPng);
            string baseImgText="hello ![staged]("+stagedRef+")\n";
            window.SetText(baseImgText);
            window.History.Clear();
            window.source.Document.Insert(5,"!");
            LongLineBench.Idle();
            string editedImgText=window.text;
            string inUseMsg=null;
            MainWindow.SaveTargetInUseNotice=delegate(string msg){inUseMsg=msg;};
            MainWindow.SaveTargetPicker=delegate(string s){return otherFile;};
            bool s6Saved=window.Save(true);
            MainWindow.SaveTargetPicker=null;
            MainWindow.SaveTargetInUseNotice=null;
            bool s6Restored=!s6Saved&&inUseMsg!=null&&File.Exists(stagedPng)&&window.text==editedImgText&&!window.History.CanRedo&&window.History.CanUndo;
            window.Undo();
            LongLineBench.Idle();
            bool s6UndoClean=window.text==baseImgText;
            Assert("r5.s6PastedImageFailedSaveHistory",s6Restored&&s6UndoClean,"restored="+s6Restored+" undoClean="+s6UndoClean);

            // N1: A regular file occupying <docname> prevents creating the image folder and must fail the save cleanly.
            // A fresh name per run: a blocked.md left by an earlier (failing) run would read as this save's output.
            string blockedName="blocked-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(dir,blockedName),"file blocks directory",utf8);
            string blockedMd=Path.Combine(dir,blockedName+".md");
            MainWindow.SaveTargetPicker=delegate(string s){return blockedMd;};
            bool threwN1=false;
            try{window.Save(true);}catch(IOException){threwN1=true;}
            MainWindow.SaveTargetPicker=null;
            Assert("r5.n1ImageFolderBlockedFailsSave",threwN1&&!File.Exists(blockedMd)&&File.Exists(stagedPng)&&window.text.Contains(stagedRef),
                "threw="+threwN1+" existsMd="+File.Exists(blockedMd)+" hasRef="+window.text.Contains(stagedRef));
            SafeClose(window);window=null;
            SafeClose(otherWindow);otherWindow=null;
            MainWindow.ImageTempFolderOverride=null;

            // K16, N10, N11 on >512K doc with YAML front matter.
            string fmHeader="---\ntitle: Probe\ncount: 1\n---\n\n";
            string fmLarge=Path.Combine(dir,"fm-large.md");
            File.WriteAllText(fmLarge,fmHeader+BuildLargeText(SavedBaseline.LargeThresholdChars+20000,"\n"),utf8);
            window=OpenLargeWindow(fmLarge);
            window.SetMode(true);
            LongLineBench.Idle();
            int expectedFm=("---\ntitle: Probe\ncount: 1\n---\n").Length;
            var doc=window.source.Document;
            var verBeforeZoom=doc.Version;
            window.Zoom(2);
            LongLineBench.Idle();
            Assert("r5.k16ZoomPreservesDocument",Object.ReferenceEquals(verBeforeZoom,doc.Version)&&window.statusFrontMatterLength==expectedFm,
                "sameVer="+Object.ReferenceEquals(verBeforeZoom,doc.Version)+" fm="+window.statusFrontMatterLength);

            int eofPos=doc.TextLength-5;
            string repl=doc.GetCharAt(eofPos)=='Q'?"W":"Q";
            doc.Replace(eofPos,1,repl);
            LongLineBench.Idle();
            bool n10Cached=window.frontMatterCacheWatchEnd>=0&&window.statusFrontMatterLength==expectedFm;
            bool n11Dirty=window.HasUnsavedChanges&&window.Title.StartsWith("* ")&&window.History.SavePointMatch()==false;
            window.CaptureTab();
            bool n11DirtyCached=window.HasUnsavedChanges&&window.savedBaseline.DirtyVersion!=null&&Object.ReferenceEquals(window.savedBaseline.DirtyVersion.Target,doc.Version);
            window.Undo();
            LongLineBench.Idle();
            bool n11UndoClean=!window.HasUnsavedChanges&&window.savedBaseline.DirtyVersion==null&&window.savedBaseline.CleanVersion!=null;
            window.Redo();
            LongLineBench.Idle();
            bool n11RedoDirty=window.HasUnsavedChanges&&window.savedBaseline.DirtyVersion!=null;
            window.Undo();
            LongLineBench.Idle();
            doc.Insert(5,"X");
            LongLineBench.Idle();
            bool n10Invalidated=window.statusFrontMatterLength==expectedFm+1;
            Assert("r5.n10FrontMatterCacheAndInvalidation",n10Cached&&n10Invalidated,"cached="+n10Cached+" invalidated="+n10Invalidated);
            Assert("r5.n11LargeSameLengthUndoFast",n11Dirty&&n11DirtyCached&&n11UndoClean&&n11RedoDirty,"dirty="+n11Dirty+" dirtyCached="+n11DirtyCached+" undoClean="+n11UndoClean+" redoDirty="+n11RedoDirty);
        }finally{
            MainWindow.ImageTempFolderOverride=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.SaveTargetInUseNotice=null;
            SafeClose(otherWindow);
            SafeClose(window);
        }
    }

    static int CountOpenMainWindows(){
        int count=0;
        if(Application.Current!=null)foreach(Window candidate in Application.Current.Windows){
            var editor=candidate as MainWindow;
            if(editor!=null&&!editor.placementClosed)count++;
        }
        return count;
    }

    static void CaseR6RecoveryCommittedVersion(string outRoot){
        string dir=Path.Combine(outRoot,"case-r6-recovery-committed");
        string recoveryDir=Path.Combine(dir,"drafts");
        string blockedRoot=Path.Combine(dir,"blocked-root");
        Directory.CreateDirectory(recoveryDir);
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(blockedRoot,"not a directory",utf8);
        MainWindow window=null;
        bool oldSession=MainWindow.sessionEnding;
        try{
            RecoveryStore.TestRoot=recoveryDir;
            RecoveryStore.LastError=null;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            window.recoveryTimer.Stop();
            window.continueSession=true;
            var tab1=window.activeDocument;
            window.SetMode(true);
            window.source.Document.Insert(0,"TAB1_UNSAVED\n");
            LongLineBench.Idle();
            window.CreateTab();
            LongLineBench.Idle();
            var tab2=window.activeDocument;
            window.SetMode(true);
            window.source.Document.Insert(0,"TAB2_UNSAVED\n");
            LongLineBench.Idle();

            MainWindow.FlushAllForSessionEnd();
            RecoveryStore.ReleaseTestOwner();
            int sessionAtShutdown=RecoveryStore.ReadSessions().Count;

            // Force synchronous fallback write to fail during ResetSessionEndState so cancelledSessionGroup is kept.
            RecoveryStore.TestRoot=blockedRoot;
            MainWindow.ResetSessionEndState();
            bool groupKeptAfterSyncFail=window.cancelledSessionGroup!=null&&tab1.RecoveryCommittedVersion==null&&tab2.RecoveryCommittedVersion==null;

            // Failed async write must leave RecoveryCommittedVersion null and keep cancelledSessionGroup.
            window.CaptureRecoveryDraft(tab2,false);
            var failWatch=System.Diagnostics.Stopwatch.StartNew();
            while((RecoveryStore.LastError==null||tab2.RecoveryVersion!=null)&&failWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            RecoveryStore.TestRoot=recoveryDir;
            RecoveryStore.ReleaseTestOwner();
            bool keptOnAsyncFail=tab2.RecoveryCommittedVersion==null&&!window.AllDirtyDraftsDurable()&&window.cancelledSessionGroup!=null&&RecoveryStore.ReadSessions().Count==sessionAtShutdown;

            // Queued async write (writer held) must keep RecoveryCommittedVersion null and keep cancelledSessionGroup.
            RecoveryStore.LastError=null;
            bool writerHeld=false;
            bool keptWhileQueued=false;
            RecoveryStore.TestWriter.Wait();
            writerHeld=true;
            try{
                window.CaptureRecoveryDrafts();
                keptWhileQueued=tab1.RecoveryVersion!=null&&tab2.RecoveryVersion!=null&&tab1.RecoveryCommittedVersion==null&&tab2.RecoveryCommittedVersion==null&&!window.AllDirtyDraftsDurable()&&window.cancelledSessionGroup!=null&&RecoveryStore.ReadSessions().Count==sessionAtShutdown;
            }finally{
                if(writerHeld)RecoveryStore.TestWriter.Release();
            }

            // Once both async writes commit, UI continuation updates RecoveryCommittedVersion and drops cancelledSessionGroup.
            var commitWatch=System.Diagnostics.Stopwatch.StartNew();
            while((window.cancelledSessionGroup!=null||tab1.RecoveryCommittedVersion==null||tab2.RecoveryCommittedVersion==null)&&commitWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            RecoveryStore.ReleaseTestOwner();
            bool droppedAfterCommit=window.cancelledSessionGroup==null&&Object.ReferenceEquals(tab1.RecoveryCommittedVersion,tab1.RecoveryVersion)&&Object.ReferenceEquals(tab2.RecoveryCommittedVersion,tab2.RecoveryVersion)&&window.AllDirtyDraftsDurable()&&RecoveryStore.ReadSessions().Count==0;
            Assert("r6.recoveryCommittedVersionGuardsSessionGroup",sessionAtShutdown==2&&groupKeptAfterSyncFail&&keptOnAsyncFail&&keptWhileQueued&&droppedAfterCommit,
                "sess="+sessionAtShutdown+" syncFail="+groupKeptAfterSyncFail+" asyncFail="+keptOnAsyncFail+" queued="+keptWhileQueued+" committed="+droppedAfterCommit);
        }finally{
            MainWindow.sessionEnding=oldSession;
            if(window!=null)window.continueSession=false;
            RecoveryStore.LastError=null;
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseR6MultiWindowPreferencesMerge(string outRoot){
        string dir=Path.Combine(outRoot,"case-r6-prefs-merge");
        Directory.CreateDirectory(dir);
        string prefsPath=Path.Combine(dir,"settings.xml");
        bool oldHide=MainWindow.hideMarkers;
        int oldHeadingStyle=MainWindow.headingMarkStyle,oldHeadingLast=MainWindow.headingMarkLast;
        bool? oldAutoUpdate=MainWindow.autoUpdateChoice;
        string oldCheckedDate=MainWindow.updateCheckedDate,oldSkipped=MainWindow.skippedUpdateVersion;
        string[] oldKeys=(string[])MainWindow.functionKeys.Clone();
        MainWindow winA=null,winB=null;
        try{
            var initial=new ViewPreferences {HideMarkers=true,Language="ko",Dark=false,FocusMode=0,TypewriterMode=false,HeadingMarkStyle=0,AutoUpdateChoice=false,FunctionKeys=MainWindow.DefaultFunctionKeys()};
            ViewPreferences.Save(prefsPath,initial.Serialize());
            MainWindow.TestPreferencesPath=prefsPath;
            winA=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            winB=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            winA.Show();winB.Show();
            LongLineBench.Idle();
            winA.recoveryTimer.Stop();winB.recoveryTimer.Stop();

            // Per-window Dark mode: winA sets dark, winB refreshes lastPreferences via recent, winB sets dark then reverts to light.
            winA.SetDark(true);LongLineBench.Idle();
            winB.RememberRecent(Path.Combine(dir,"recent-trigger.md"));LongLineBench.Idle();
            winB.SetDark(true);LongLineBench.Idle();
            winB.SetDark(false);LongLineBench.Idle();
            bool darkReverted=!ViewPreferences.Load(prefsPath).Dark&&winA.dark&&!winB.dark;
            Assert("r6.prefsPerWindowDarkRevert",darkReverted,"diskDark="+ViewPreferences.Load(prefsPath).Dark+" a="+winA.dark+" b="+winB.dark);

            // Language: switch to en in winA, revert to ko in winB.
            winA.languageItems[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));LongLineBench.Idle();
            bool langSyncedToB=winA.language=="en"&&winB.language=="en"&&ViewPreferences.Load(prefsPath).Language=="en";
            winB.languageItems[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));LongLineBench.Idle();
            bool langReverted=langSyncedToB&&winA.language=="ko"&&winB.language=="ko"&&ViewPreferences.Load(prefsPath).Language=="ko";
            Assert("r6.prefsSharedLanguageRevert",langReverted,"synced="+langSyncedToB+" a="+winA.language+" b="+winB.language+" disk="+ViewPreferences.Load(prefsPath).Language);

            // Live mode: enable in winA, revert to basic in winB.
            winA.SetLiveMode(true);LongLineBench.Idle();
            winB.SetLiveMode(false);LongLineBench.Idle();
            bool liveReverted=MainWindow.hideMarkers&&ViewPreferences.Load(prefsPath).HideMarkers;
            Assert("r6.prefsSharedLiveModeRevert",liveReverted,"hide="+MainWindow.hideMarkers+" disk="+ViewPreferences.Load(prefsPath).HideMarkers);

            // Focus & typewriter: enable in winA, revert in winB.
            winA.SetFocusModes(2,true,true);LongLineBench.Idle();
            bool focusSynced=winB.focusMode==2&&winB.typewriterMode;
            winB.SetFocusModes(0,false,true);LongLineBench.Idle();
            var diskFocus=ViewPreferences.Load(prefsPath);
            bool focusReverted=focusSynced&&winA.focusMode==0&&!winA.typewriterMode&&diskFocus.FocusMode==0&&!diskFocus.TypewriterMode;
            Assert("r6.prefsSharedFocusTypewriterRevert",focusReverted,"synced="+focusSynced+" aFocus="+winA.focusMode+" diskFocus="+diskFocus.FocusMode+" diskType="+diskFocus.TypewriterMode);

            // Heading marks: set # symbols in winA, revert to slash bars in winB.
            winA.SetHeadingMarkStyle(1);LongLineBench.Idle();
            winB.SetHeadingMarkStyle(0);LongLineBench.Idle();
            bool headingReverted=MainWindow.headingMarkStyle==0&&ViewPreferences.Load(prefsPath).HeadingMarkStyle==0;
            Assert("r6.prefsSharedHeadingMarksRevert",headingReverted,"style="+MainWindow.headingMarkStyle+" disk="+ViewPreferences.Load(prefsPath).HeadingMarkStyle);

            // Auto-update: enable in winA, revert to false in winB.
            winA.SetAutoUpdateCheck(true);LongLineBench.Idle();
            winB.SetAutoUpdateCheck(false);LongLineBench.Idle();
            bool autoUpdateReverted=MainWindow.autoUpdateChoice==false&&ViewPreferences.Load(prefsPath).AutoUpdateChoice==false;
            Assert("r6.prefsSharedAutoUpdateRevert",autoUpdateReverted,"choice="+MainWindow.autoUpdateChoice+" disk="+ViewPreferences.Load(prefsPath).AutoUpdateChoice);

            // Function keys: change F10 in winA, revert in winB.
            string[] modifiedKeys=MainWindow.DefaultFunctionKeys();modifiedKeys[9]="none";
            winA.ApplyFunctionKeys(modifiedKeys);LongLineBench.Idle();
            string[] revertedKeys=MainWindow.DefaultFunctionKeys();
            winB.ApplyFunctionKeys(revertedKeys);LongLineBench.Idle();
            var diskKeys=ViewPreferences.Load(prefsPath);
            bool keysReverted=MainWindow.functionKeys[9]=="outline"&&diskKeys.FunctionKeys[9]=="outline";
            Assert("r6.prefsSharedFunctionKeysRevert",keysReverted,"mem="+MainWindow.functionKeys[9]+" disk="+diskKeys.FunctionKeys[9]);
        }finally{
            MainWindow.TestPreferencesPath=null;
            SafeClose(winB);
            SafeClose(winA);
            MainWindow.hideMarkers=oldHide;
            MainWindow.headingMarkStyle=oldHeadingStyle;
            MainWindow.headingMarkLast=oldHeadingLast;
            MainWindow.autoUpdateChoice=oldAutoUpdate;
            MainWindow.updateCheckedDate=oldCheckedDate;
            MainWindow.skippedUpdateVersion=oldSkipped;
            MainWindow.functionKeys=oldKeys;
        }
    }

    static void CaseR6OpenErrors(string outRoot){
        string dir=Path.Combine(outRoot,"case-r6-open-errors");
        Directory.CreateDirectory(dir);
        var notices=new List<string>();
        var utf8=new UTF8Encoding(false);
        MainWindow host=null,largeWin=null,linkedTxtWin=null;
        try{
            MainWindow.FileOpenErrorNotice=delegate(string msg){notices.Add(msg);};
            MainWindow.ForceAsyncLinkOpenInProbe=true;

            // Broken relative link open: reports error and closes the freshly created empty window.
            int windowsBefore=CountOpenMainWindows();
            string missingLink=Path.Combine(dir,"missing-link.md");
            MainWindow.OpenLinkedDocument(missingLink,"#sec");
            var linkWatch=System.Diagnostics.Stopwatch.StartNew();
            while((notices.Count<1||CountOpenMainWindows()>windowsBefore)&&linkWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            Assert("r6.brokenLinkReportsAndClosesWindow",notices.Count==1&&notices[0].Contains("파일을 열 수 없습니다.")&&CountOpenMainWindows()==windowsBefore,
                "notices="+notices.Count+" windows="+CountOpenMainWindows()+"/"+windowsBefore);

            // Valid .txt relative link must stay open and not be closed by TargetPlain==PlainText.
            string validTxt=Path.Combine(dir,"linked-note.txt");
            File.WriteAllText(validTxt,"LINKED TXT BODY\n",utf8);
            MainWindow.OpenLinkedDocument(validTxt,"");
            var txtWatch=System.Diagnostics.Stopwatch.StartNew();
            while((linkedTxtWin==null||linkedTxtWin.fileOpenRunning)&&txtWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                linkedTxtWin=MainWindow.WindowWithFile(Application.Current,validTxt);
                if(linkedTxtWin==null||linkedTxtWin.fileOpenRunning)System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            bool txtStayedOpen=linkedTxtWin!=null&&!linkedTxtWin.placementClosed&&linkedTxtWin.PlainText&&notices.Count==1;
            Assert("r6.validTxtLinkStaysOpen",txtStayedOpen,"found="+(linkedTxtWin!=null)+" notices="+notices.Count);
            SafeClose(linkedTxtWin);linkedTxtWin=null;

            // Launch file failing after session restore with openInTabs=false reports error and restores openInTabs.
            host=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            host.Show();
            LongLineBench.Idle();
            host.openInTabs=false;
            string missingLaunch=Path.Combine(dir,"missing-launch.md");
            MainWindow.PrepareLaunchFiles(new[]{missingLaunch});
            host.OpenLaunchFiles(true);
            var launchWatch=System.Diagnostics.Stopwatch.StartNew();
            while((notices.Count<2||host.fileOpenRunning||host.openInTabs)&&launchWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            Assert("r6.launchFileErrorReported",notices.Count==2&&notices[1].Contains("파일을 열 수 없습니다.")&&!host.openInTabs,
                "notices="+notices.Count+" openInTabs="+host.openInTabs);

            // Save-mode conversion failure must NOT double-report through FileOpenErrorNotice.
            string heldPath=Path.Combine(dir,"held-target.txt");
            File.WriteAllText(heldPath,"HELD\n",utf8);
            host.LoadFile(heldPath);
            LongLineBench.Idle();
            string largeMd=Path.Combine(dir,"large-save-conv.md");
            File.WriteAllText(largeMd,BuildLargeText(270000,"\n"),utf8);
            largeWin=OpenLargeWindow(largeMd);
            largeWin.SetMode(true);
            string inUseMsg=null;
            int noticesBeforeSave=notices.Count;
            MainWindow.SaveTargetInUseNotice=delegate(string msg){inUseMsg=msg;};
            MainWindow.SaveTargetPicker=delegate(string s){return heldPath;};
            bool saveResult=largeWin.Save(true);
            MainWindow.SaveTargetPicker=null;
            MainWindow.SaveTargetInUseNotice=null;
            Assert("r6.saveModeNoDoubleReport",!saveResult&&inUseMsg!=null&&notices.Count==noticesBeforeSave,
                "saved="+saveResult+" inUse="+(inUseMsg!=null)+" notices="+notices.Count+"/"+noticesBeforeSave);
        }finally{
            MainWindow.ForceAsyncLinkOpenInProbe=false;
            MainWindow.FileOpenErrorNotice=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.SaveTargetInUseNotice=null;
            MainWindow.PrepareLaunchFiles(null);
            SafeClose(linkedTxtWin);
            SafeClose(largeWin);
            SafeClose(host);
        }
    }

    static void CaseR7SecondShutdownKeepsSessionGroup(string outRoot){
        string dir=Path.Combine(outRoot,"case-r7-shutdown-retry");
        string recoveryDir=Path.Combine(dir,"drafts-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string blockedRoot=Path.Combine(dir,"blocked-root");
        Directory.CreateDirectory(recoveryDir);
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(blockedRoot,"not a directory",utf8);
        MainWindow window=null;
        bool oldSession=MainWindow.sessionEnding;
        try{
            RecoveryStore.TestRoot=recoveryDir;
            RecoveryStore.LastError=null;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            window.recoveryTimer.Stop();
            window.continueSession=true;
            window.SetMode(true);
            window.source.Document.Insert(0,"SECOND_SHUTDOWN_TEXT\n");
            LongLineBench.Idle();

            // First shutdown commits session group G1.
            MainWindow.FlushAllForSessionEnd();
            RecoveryStore.ReleaseTestOwner();
            var firstSessions=RecoveryStore.ReadSessions();
            string firstFile=firstSessions.Count==1?firstSessions[0].File:null;

            // Cancel shutdown while crash-draft writes fail -> G1 preserved in cancelledSessionGroup.
            RecoveryStore.TestRoot=blockedRoot;
            MainWindow.ResetSessionEndState();
            bool cancelledKept=window.cancelledSessionGroup!=null&&!window.sessionEndFlushed;

            // Second shutdown while writes still fail -> must NOT drop G1!
            MainWindow.FlushAllForSessionEnd();
            RecoveryStore.TestRoot=recoveryDir;
            RecoveryStore.ReleaseTestOwner();
            var afterFailedRetry=RecoveryStore.ReadSessions();
            bool keptAfterFailedRetry=afterFailedRetry.Count==1&&firstFile!=null&&File.Exists(firstFile);

            // Cancel second shutdown with failing writes, then retry a third shutdown with working writes.
            RecoveryStore.TestRoot=blockedRoot;
            MainWindow.ResetSessionEndState();
            RecoveryStore.TestRoot=recoveryDir;
            MainWindow.FlushAllForSessionEnd();
            RecoveryStore.ReleaseTestOwner();
            var afterSuccessRetry=RecoveryStore.ReadSessions();
            bool replacedCleanly=afterSuccessRetry.Count==1&&firstFile!=null&&!File.Exists(firstFile)&&afterSuccessRetry[0].File!=firstFile&&window.cancelledSessionGroup==null&&RecoveryStore.Read(afterSuccessRetry[0].File).Text=="SECOND_SHUTDOWN_TEXT\n";

            Assert("r7.secondShutdownKeepsPreservedGroupUntilCommit",firstSessions.Count==1&&cancelledKept&&keptAfterFailedRetry&&replacedCleanly,
                "first="+firstSessions.Count+" cancelled="+cancelledKept+" keptRetry="+keptAfterFailedRetry+" replaced="+replacedCleanly);
        }finally{
            MainWindow.sessionEnding=oldSession;
            if(window!=null)window.continueSession=false;
            RecoveryStore.LastError=null;
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseR7OversizedDraftFailsCapture(string outRoot){
        string dir=Path.Combine(outRoot,"case-r7-oversized-draft");
        string recoveryDir=Path.Combine(dir,"drafts-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(recoveryDir);
        MainWindow window=null;
        bool oldSession=MainWindow.sessionEnding;
        try{
            RecoveryStore.TestRoot=recoveryDir;
            RecoveryStore.TestMaxDraftCharacters=32;
            RecoveryStore.LastError=null;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            window.Show();
            LongLineBench.Idle();
            window.recoveryTimer.Stop();
            window.continueSession=true;
            var tab=window.activeDocument;
            window.SetMode(true);
            window.source.Document.Insert(0,new string('A',50));
            LongLineBench.Idle();

            bool syncOk=window.CaptureRecoveryDraft(tab,true);
            RecoveryStore.ReleaseTestOwner();
            bool syncFailed= !syncOk&&RecoveryStore.LastError!=null&&tab.RecoveryCommittedVersion==null&&RecoveryStore.List().Count==0;

            RecoveryStore.LastError=null;
            window.CaptureRecoveryDraft(tab,false);
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while((RecoveryStore.LastError==null||tab.RecoveryVersion!=null)&&wait.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            RecoveryStore.ReleaseTestOwner();
            bool asyncFailed=RecoveryStore.LastError!=null&&tab.RecoveryVersion==null&&tab.RecoveryCommittedVersion==null&&!window.AllDirtyDraftsDurable()&&RecoveryStore.List().Count==0;

            bool sessionOk=window.CaptureSessionForClose();
            MainWindow.sessionEnding=true;
            bool tryClose=window.TryCloseWithSession();
            MainWindow.sessionEnding=oldSession;
            RecoveryStore.ReleaseTestOwner();
            bool sessionRejected=!sessionOk&&!tryClose&&RecoveryStore.ReadSessions().Count==0;

            bool oldClosingBatch=MainWindow.closingBatch;
            MainWindow.closingBatch=true;
            window.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Cancel);
            var confirmTask=window.ConfirmTabsAsync();
            var confirmWait=System.Diagnostics.Stopwatch.StartNew();
            while(!confirmTask.IsCompleted&&confirmWait.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            MainWindow.closingBatch=oldClosingBatch;
            bool promptKept=confirmTask.IsCompleted&&!confirmTask.GetAwaiter().GetResult()&&window.queuedSaveChoices.Count==0;

            // Write-side and read-side agree at the exact threshold.
            string exactId=Guid.NewGuid().ToString("N");
            var exactRec=new RecoveryRecord {Name="exact.md",OriginalPath="",PlainText=false,CodePage=65001,Bom=false,Newline="\n"};
            bool exactWrote=RecoveryStore.WriteSync(exactId,exactRec,null,new string('B',32));
            RecoveryStore.ReleaseTestOwner();
            var listAt32=RecoveryStore.List();
            RecoveryStore.TestMaxDraftCharacters=31;
            var listAt31=RecoveryStore.List();
            bool readRefusedAt31=false;
            if(listAt32.Count==1){try{RecoveryStore.Read(listAt32[0].File);}catch(InvalidDataException){readRefusedAt31=true;}}
            bool limitsMatch=exactWrote&&listAt32.Count==1&&listAt31.Count==0&&readRefusedAt31;

            Assert("r7.oversizedDraftRefusedAndKeepsSavePrompt",syncFailed&&asyncFailed&&sessionRejected&&promptKept&&limitsMatch,
                "sync="+syncFailed+" async="+asyncFailed+" sess="+sessionRejected+" prompt="+promptKept+" limits="+limitsMatch);
        }finally{
            MainWindow.sessionEnding=oldSession;
            if(window!=null){window.continueSession=false;window.queuedSaveChoices.Clear();}
            RecoveryStore.TestMaxDraftCharacters=null;
            RecoveryStore.LastError=null;
            SafeClose(window);
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=null;
        }
    }

    static void CaseR7GpuAccelerationBaselineSync(string outRoot){
        string dir=Path.Combine(outRoot,"case-r7-gpu-prefs");
        Directory.CreateDirectory(dir);
        string prefsPath=Path.Combine(dir,"settings.xml");
        bool oldGpu=MainWindow.gpuAcceleration;
        MainWindow winA=null,winB=null;
        try{
            var initial=new ViewPreferences {HideMarkers=true,Language="ko",GpuAcceleration=false,FunctionKeys=MainWindow.DefaultFunctionKeys()};
            ViewPreferences.Save(prefsPath,initial.Serialize());
            MainWindow.TestPreferencesPath=prefsPath;
            winA=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            winB=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            winA.Show();winB.Show();
            LongLineBench.Idle();
            winA.recoveryTimer.Stop();winB.recoveryTimer.Stop();

            winA.SetGpuAcceleration(true);LongLineBench.Idle();
            bool enabledSynced=MainWindow.gpuAcceleration&&winB.gpuToggle!=null&&winB.gpuToggle.IsChecked==true&&winB.savedPreferences!=null&&winB.savedPreferences.GpuAcceleration&&ViewPreferences.Load(prefsPath).GpuAcceleration;

            winB.SetGpuAcceleration(false);LongLineBench.Idle();
            bool disabledPersisted=!MainWindow.gpuAcceleration&&winA.gpuToggle!=null&&winA.gpuToggle.IsChecked==false&&!ViewPreferences.Load(prefsPath).GpuAcceleration;

            Assert("r7.gpuAccelerationSyncsOtherBaseline",enabledSynced&&disabledPersisted,
                "enabled="+enabledSynced+" disabled="+disabledPersisted);
        }finally{
            MainWindow.TestPreferencesPath=null;
            SafeClose(winB);
            SafeClose(winA);
            MainWindow.gpuAcceleration=oldGpu;
            MainWindow.ApplyGpuAcceleration();
        }
    }

    static void CaseR7GoToLineDialogGuard(string outRoot){
        string dir=Path.Combine(outRoot,"case-r7-gotoline-guard");
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        string fileA=Path.Combine(dir,"a.md");
        string fileB=Path.Combine(dir,"b.md");
        string fileC=Path.Combine(dir,"c.md");
        var sbA=new StringBuilder();for(int i=1;i<=10;i++)sbA.Append("A").Append(i).Append('\n');
        var sbB=new StringBuilder();for(int i=1;i<=20;i++)sbB.Append("B").Append(i).Append('\n');
        File.WriteAllText(fileA,sbA.ToString(),utf8);
        File.WriteAllText(fileB,sbB.ToString(),utf8);
        File.WriteAllText(fileC,"C1\nC2\nC3\nC4\nC5\n",utf8);
        MainWindow window=null;
        MainWindow oldActive=DocumentActivation.ActiveWindow;
        try{
            window=OpenLargeWindow(fileA);
            DocumentActivation.ActiveWindow=window;
            var tabA=window.activeDocument;
            window.LoadFile(fileB);
            LongLineBench.Idle();
            var tabB=window.activeDocument;
            window.SwitchTab(tabA);
            LongLineBench.Idle();

            bool sawGuardOpen=false,stayedDeferred=false;
            MainWindow.GoToLineDialogHook=delegate(Window dlg,System.Windows.Controls.TextBox box,System.Windows.Controls.Button go,System.Windows.Controls.TextBlock msg){
                sawGuardOpen=window.IsDocumentDialogOpen;
                DocumentActivation.DispatchFiles(Application.Current,new[]{fileC});
                stayedDeferred=window.documents.Count==2&&Object.ReferenceEquals(window.activeDocument,tabA);
                box.Text="4";
                go.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            window.ShowGoToLine();
            MainWindow.GoToLineDialogHook=null;
            bool jumpedOnOriginal=Object.ReferenceEquals(window.activeDocument,tabA)&&window.CaretLineNumber()==4;
            LongLineBench.Idle();
            bool flushedAfterDialog=window.documents.Count==3;

            window.SwitchTab(tabB);LongLineBench.Idle();
            window.GoToLineNumber(1);
            window.SwitchTab(tabA);LongLineBench.Idle();
            window.GoToLineNumber(1);
            int caretABefore=tabA.Source.CaretIndex;

            bool validatedAgainstOriginal=false;
            MainWindow.GoToLineDialogHook=delegate(Window dlg,System.Windows.Controls.TextBox box,System.Windows.Controls.Button go,System.Windows.Controls.TextBlock msg){
                window.SwitchTab(tabB);
                box.Text="15";
                go.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                validatedAgainstOriginal=msg.Visibility==Visibility.Visible&&dlg.DialogResult==null;
                box.Text="5";
                go.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            };
            window.ShowGoToLine();
            MainWindow.GoToLineDialogHook=null;
            LongLineBench.Idle();
            bool didNothingAfterSwitch=Object.ReferenceEquals(window.activeDocument,tabB)&&window.CaretLineNumber()==1&&tabA.Source.CaretIndex==caretABefore;

            Assert("r7.goToLineDialogGuardAndDocBinding",sawGuardOpen&&stayedDeferred&&jumpedOnOriginal&&flushedAfterDialog&&validatedAgainstOriginal&&didNothingAfterSwitch,
                "guard="+sawGuardOpen+" def="+stayedDeferred+" jump="+jumpedOnOriginal+" flush="+flushedAfterDialog+" val="+validatedAgainstOriginal+" noJump="+didNothingAfterSwitch);
        }finally{
            DocumentActivation.ActiveWindow=oldActive;
            MainWindow.GoToLineDialogHook=null;
            SafeClose(window);
        }
    }

    static void CaseR7SessionRestoreBlankTabs(string outRoot){
        MainWindow win1=null,win2=null;
        try{
            win1=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            win1.Show();
            LongLineBench.Idle();
            win1.recoveryTimer.Stop();
            var group1=new List<RecoveryRecord> {
                new RecoveryRecord {Name="u1.md",OriginalPath="",PlainText=false,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=false},
                new RecoveryRecord {Name="u2.txt",OriginalPath="",PlainText=true,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=true},
                new RecoveryRecord {Name="u3.md",OriginalPath="",PlainText=false,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=false}
            };
            win1.RestoreSessionGroup(group1);
            LongLineBench.Idle();
            bool threeUntitled=win1.documents.Count==3&&win1.documents[0].TextMode!=true&&win1.documents[1].TextMode==true&&win1.documents[2].TextMode!=true&&Object.ReferenceEquals(win1.activeDocument,win1.documents[1]);

            win2=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            win2.Show();
            LongLineBench.Idle();
            win2.recoveryTimer.Stop();
            var group2=new List<RecoveryRecord> {
                new RecoveryRecord {Name="missing.md",OriginalPath=Path.Combine(outRoot,"missing-restore.md"),Clean=true,LoadFailed=true},
                new RecoveryRecord {Name="a.md",OriginalPath="",PlainText=false,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=false},
                new RecoveryRecord {Name="b.txt",OriginalPath="",PlainText=true,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=true}
            };
            win2.RestoreSessionGroup(group2);
            LongLineBench.Idle();
            bool skippedFailedThenRestoredTwo=win2.documents.Count==2&&win2.documents[0].TextMode!=true&&win2.documents[1].TextMode==true&&Object.ReferenceEquals(win2.activeDocument,win2.documents[1]);

            Assert("r7.sessionRestoreKeepsMultipleEmptyUntitledTabs",threeUntitled&&skippedFailedThenRestoredTwo,
                "three="+threeUntitled+" count1="+win1.documents.Count+" two="+skippedFailedThenRestoredTwo+" count2="+win2.documents.Count);
        }finally{
            SafeClose(win2);
            SafeClose(win1);
        }
    }

    static void CaseR10FormatChangingSaveUnlockRace(string outRoot){
        string dir=Path.Combine(outRoot,"case-r10-save-unlock-race");
        string folderA=Path.Combine(dir,"folder-a");
        string folderB=Path.Combine(dir,"folder-b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);
        string sourceFile=Path.Combine(folderA,"large-source.md");
        string targetFile=Path.Combine(folderB,"converted.txt");
        File.WriteAllText(sourceFile,BuildLargeText(280*1024,"\r\n"),new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(sourceFile);
            window.SetMode(true);
            LongLineBench.Idle();

            bool sawUnlock=false,injectedRan=false,writableInGap=false;
            window.FileOpenMeasurement=delegate(string phase){
                if(!sawUnlock&&String.Equals(phase,"editing-unlocked",StringComparison.Ordinal)){
                    sawUnlock=true;
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(delegate{
                        injectedRan=true;
                        writableInGap=!window.documentOperationBusy&&!window.source.IsReadOnly;
                        window.source.Select(0,0);
                        window.source.TextArea.PerformTextInput("Z");
                    }));
                }
            };
            MainWindow.SaveTargetPicker=delegate(string suggested){return targetFile;};
            var saveTask=window.SaveTaskOnDispatcher(true);
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(!saveTask.IsCompleted&&wait.ElapsedMilliseconds<10000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            window.FileOpenMeasurement=null;
            MainWindow.SaveTargetPicker=null;

            bool saveOk=saveTask.IsCompleted&&!saveTask.IsFaulted&&saveTask.Result;
            bool textKept=window.PlainText&&String.Equals(window.path,targetFile,StringComparison.OrdinalIgnoreCase)&&window.source.Document.GetText(0,1)=="Z";
            bool dirtyKept=window.HasUnsavedChanges&&window.Title.StartsWith("* ");
            window.Undo();
            LongLineBench.Idle();
            bool undoRestoredClean=!window.HasUnsavedChanges&&window.source.Document.GetText(0,1)!="Z";
            window.Redo();
            LongLineBench.Idle();
            bool redoDirty=window.HasUnsavedChanges&&window.source.Document.GetText(0,1)=="Z";

            Assert("r10.asyncFormatSaveTypingBetweenUnlockAndContinuation",
                saveOk&&sawUnlock&&injectedRan&&writableInGap&&textKept&&dirtyKept&&undoRestoredClean&&redoDirty,
                "saveOk="+saveOk+" unlock="+sawUnlock+" typed="+injectedRan+" writable="+writableInGap+
                " textKept="+textKept+" dirtyKept="+dirtyKept+" undoClean="+undoRestoredClean+" redoDirty="+redoDirty);
        }finally{
            if(window!=null)window.FileOpenMeasurement=null;
            MainWindow.SaveTargetPicker=null;
            SafeClose(window);
        }
    }

    static bool BytesEqual(byte[] a,byte[] b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }
}
}
}
