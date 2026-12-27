using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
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
            Step("r15-09-saved-fold-zoom");CaseR15SavedFoldZoom(outRoot);
            Step("external-change-discard");CaseExternalChangeAndDiscard(outRoot);
            Step("mixed-newline");CaseMixedNewlineCleanSave(outRoot);
            Step("mixed-recreate");CaseMixedRecreate(outRoot);
            Step("newline-toggle");CaseNewlineToggle(outRoot);
            Step("newline-scroll");CaseNewlineScroll(outRoot);
            Step("newline-fold");CaseNewlineFold(outRoot);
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
            Step("shortcuts-round-trip");CaseShortcutRoundTrip(outRoot);
            Step("r6-multiwindow-prefs");CaseR6MultiWindowPreferencesMerge(outRoot);
            Step("r6-open-errors");CaseR6OpenErrors(outRoot);
            Step("r2-launch-tab-routing");CaseR2LaunchTabRouting(outRoot);
            Step("r7-shutdown-retry");CaseR7SecondShutdownKeepsSessionGroup(outRoot);
            Step("r7-oversized-draft");CaseR7OversizedDraftFailsCapture(outRoot);
            Step("r7-gpu-prefs");CaseR7GpuAccelerationBaselineSync(outRoot);
            Step("r7-gotoline-guard");CaseR7GoToLineDialogGuard(outRoot);
            Step("r7-session-blank-tabs");CaseR7SessionRestoreBlankTabs(outRoot);
            Step("r10-async-save-unlock");CaseR10FormatChangingSaveUnlockRace(outRoot);
            Step("r10-conversion-recovery");CaseR10ConversionRecovery(outRoot);
            Step("r10-conversion-cancel");CaseR10ConversionCancel(outRoot);
            Step("r10-document-action-guard");CaseR10DocumentActionGuard(outRoot);
            Step("r8-save-interruption");CaseR8SaveInterruption(outRoot);
            Step("r8-save-snapshot");CaseR8SaveSnapshot(outRoot);
            Step("r9-format-history-during-save");CaseR9FormatHistoryDuringSave(outRoot);
            Step("r8-reopen-confirm-save");CaseR8ReopenConfirmSave(outRoot);
            Step("r8-reopen-save-as");CaseR8ReopenConfirmSave(outRoot,true);
            Step("r9-save-consent");CaseR9SaveDestinationConsent(outRoot);
            Step("r9-save-folder-history");CaseR8SaveSnapshot(outRoot,true);
            Step("r9-save-image-stale");CaseR9SaveStaleImagePlan(outRoot);
            Step("save-while-typing");CaseSaveWhileTyping(outRoot);
            Step("save-while-typing-rewrites");CaseSaveWhileTypingRewrites(outRoot);
            Step("save-while-typing-leave");CaseLeaveAsksAgainAfterLaterEdit(outRoot);
            Step("recreated-file");CaseRecreatedFile(outRoot);
            Step("reopen-recreated-file");CaseReopenRecreatedFile(outRoot);
            Step("r9-save-commit-cancel");CaseR9SaveCommitCancel(outRoot);
            Step("r15-close-scope");CaseR15CloseScope(outRoot,true);CaseR15CloseScope(outRoot,false);
            Step("r29-session-disabled");CaseR29SessionDisabled(outRoot);
            Step("r15-startup-merge");CaseR15StartupMerge(outRoot,false);CaseR15StartupMerge(outRoot,true);
            Step("r15-save-modal-wait");CaseR15SaveModalWait();
            Step("r53-close-tab-defer");CaseR53CloseTabDeferActivation(outRoot);
            Step("r53-recovery-retry-disabled");CaseR53RecoveryRetryDisabledOpensLaunch(outRoot);
            Step("r54-dialog-queue-and-cross-window");CaseR54DialogQueueAndCrossWindowWake(outRoot);
            Step("r54-recovery-rewaits-in-loop");CaseR54RecoveryRewaitsBetweenRetries(outRoot);
            Step("r55-reservation-dialog-link");CaseR55ReservationDialogAndLinkHandoff(outRoot);
            Step("close-startup-inbox");CaseCloseStartupInbox(outRoot);
            Step("session-path-ownership");CaseSessionPathOwnership(outRoot);
            Step("restored-session-cleanup");CaseRestoredSessionCleanup(outRoot);
            Step("second-save-prompt");CaseSecondSavePrompt();
            Step("f3-file-positions");CaseF3FilePositions(outRoot);
            Step("f3-position-lifecycle");CaseF3PositionLifecycle(outRoot);
            Step("a2-a6-shortcut-lru");CaseA2A6ShortcutAndLruTouch(outRoot);
            Step("window-placement-last-interacted");CaseWindowPlacementLastInteracted();
            Step("non-md-default-txt");CaseNonMarkdownDefaultTxt(outRoot);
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
                tab.SavedTextMode=IsPlainTextMode(tab.TextMode,tab.Path);
                tab.Dirty=false;tab.Recovered=false;
            }
            window.queuedSaveChoices.Clear();
            for(int i=0;i<window.documents.Count;i++)window.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Discard);
            window.Close();
        }catch(Exception){}
        LongLineBench.Idle();
    }

    static void CaseR15SavedFoldZoom(string outRoot){
        const string fixture="<details>\n<summary>Title</summary>\nbody\n</details>\nafter\n";
        string file=Path.Combine(outRoot,"r15-09-fold.md");
        var utf8=new UTF8Encoding(false);
        foreach(string scenario in new[]{"undo","redo","newline"}){
            File.WriteAllText(file,fixture,utf8);
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);LongLineBench.Idle();
                var doc=window.source.Document;
                window.source.Select(0,0);LongLineBench.Idle();
                bool opened=window.livePreview!=null&&LivePreviewProbe.ClickDetails(window.source,window.livePreview,2,true);
                LongLineBench.Idle();
                window.source.Select(doc.GetLineByNumber(5).EndOffset,0);
                bool setup=opened;
                if(scenario=="newline"){
                    window.ToggleDocumentNewline();window.ToggleDocumentNewline();
                }else{
                    window.source.TextArea.PerformTextInput("x");LongLineBench.Idle();
                    if(scenario=="redo")setup&=window.Save(false);
                    window.Undo();LongLineBench.Idle();
                    if(scenario=="redo")window.Redo();
                }
                LongLineBench.Idle();
                string expected=scenario=="redo"?fixture.Replace("after\n","afterx\n"):fixture;
                bool clean=!window.HasUnsavedChanges&&doc.Text==expected&&!window.sourceMirrorOutdated;
                if(scenario=="newline"&&window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(3))){
                    window.source.Select(0,0);LongLineBench.Idle();
                    setup&=LivePreviewProbe.ClickDetails(window.source,window.livePreview,2,true);LongLineBench.Idle();
                    window.source.Select(doc.GetLineByNumber(5).EndOffset,0);
                }
                var anchor=doc.CreateAnchor(doc.GetLineByNumber(5).Offset);
                var version=doc.Version;
                window.Zoom(1);LongLineBench.Idle();
                bool kept=Object.ReferenceEquals(window.source.Document,doc)&&Object.ReferenceEquals(version,doc.Version)&&
                    !anchor.IsDeleted&&window.livePreview!=null&&!window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(3))&&doc.Text==expected;
                Assert("r15-09."+scenario+"-saved-zoom-preserves-buffer-and-fold",setup&&clean&&kept,
                    "opened="+opened+" clean="+clean+" kept="+kept+" anchorDeleted="+anchor.IsDeleted);
            }finally{SafeClose(window);}
        }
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

    static void CaseMixedRecreate(string outRoot){
        string file=Path.Combine(outRoot,"mixed-recreate.txt");
        byte[] raw=new UTF8Encoding(false).GetBytes("first\r\nmiddle\nlast\r\n");
        File.WriteAllBytes(file,raw);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);
            MainWindow.ExternalChangeDialog=delegate{return true;};
            File.Delete(file);window.RunExternalCheck();
            bool missing=window.documentFingerprint=="missing";
            bool saved=window.Save(false);
            Assert("mixed.recreate-original-bytes",missing&&saved&&BytesEqual(raw,File.ReadAllBytes(file)),"missing="+missing+" saved="+saved);
        }finally{MainWindow.ExternalChangeDialog=null;SafeClose(window);}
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

    static void CaseNewlineToggle(string outRoot){
        string dir=Path.Combine(outRoot,"case-newline-toggle");Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        string[] endings={"\r\n","\n","\r",""},captions={"CRLF","LF","CR","LF"};
        for(int i=0;i<endings.Length;i++){
            string file=Path.Combine(dir,"newline-"+i+".txt");
            string before=i==3?"one":"one"+endings[i]+"two";
            string after=i==3?before:i==0?"one\ntwo":"one\r\ntwo";
            string caption=i==0?"LF":"CRLF";
            File.WriteAllText(file,before,utf8);
            MainWindow window=null,detached=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);LongLineBench.Idle();
                Assert("newline."+i+".open",window.DocumentNewlineCaption==captions[i]&&!window.HasUnsavedChanges,"caption="+window.DocumentNewlineCaption);
                window.ToggleDocumentNewline();LongLineBench.Idle();
                Assert("newline."+i+".toggle",window.DocumentNewlineCaption==caption&&window.source.Document.Text==after&&window.HasUnsavedChanges,"caption="+window.DocumentNewlineCaption+" dirty="+window.HasUnsavedChanges);
                bool saved=window.SaveToPath(file,utf8,false);
                Assert("newline."+i+".save",saved&&!window.HasUnsavedChanges&&File.ReadAllText(file,utf8)==after,"saved="+saved+" dirty="+window.HasUnsavedChanges);
                window.Undo();LongLineBench.Idle();
                Assert("newline."+i+".undo",window.DocumentNewlineCaption==captions[i]&&window.source.Document.Text==before&&window.HasUnsavedChanges,"caption="+window.DocumentNewlineCaption+" dirty="+window.HasUnsavedChanges);
                window.Redo();LongLineBench.Idle();
                Assert("newline."+i+".redo",window.DocumentNewlineCaption==caption&&window.source.Document.Text==after&&!window.HasUnsavedChanges,"caption="+window.DocumentNewlineCaption+" dirty="+window.HasUnsavedChanges);
                if(i==3){
                    window.Undo();LongLineBench.Idle();
                    string second=Path.Combine(dir,"second.txt");File.WriteAllText(second,"second",utf8);
                    window.SetOpenInTabs(true);window.LoadFile(second);LongLineBench.Idle();
                    window.SetOpenInTabs(false);LongLineBench.Idle();
                    foreach(Window candidate in Application.Current.Windows){
                        var editor=candidate as MainWindow;
                        if(editor!=null&&editor!=window&&String.Equals(editor.path,file,StringComparison.OrdinalIgnoreCase)){detached=editor;break;}
                    }
                    bool preserved=detached!=null&&detached.HasUnsavedChanges&&detached.DocumentNewlineCaption=="LF"&&detached.History.CanRedo;
                    if(detached!=null&&detached.History.CanRedo){detached.Redo();LongLineBench.Idle();}
                    Assert("newline.detach",preserved&&detached.DocumentNewlineCaption=="CRLF"&&!detached.HasUnsavedChanges&&detached.source.Document.Text==before,"detached="+(detached!=null)+" preserved="+preserved);
                }
            }catch(Exception ex){Assert("newline."+i+".exception",false,ex.ToString());}
            finally{if(detached!=null)detached.savedNewline=detached.documentNewline;if(window!=null)window.savedNewline=window.documentNewline;SafeClose(detached);SafeClose(window);}
        }
    }

    static int FirstVisibleLine(SourceEditor editor){
        var view=editor.TextArea.TextView;
        view.EnsureVisualLines();
        foreach(var line in view.VisualLines)
            if(!line.IsDisposed&&line.VisualTop+line.Height>view.VerticalOffset)return line.FirstDocumentLine.LineNumber;
        return 0;
    }
    static void CaseNewlineScroll(string outRoot){
        string file=Path.Combine(outRoot,"newline-scroll.md");
        var text=new StringBuilder();
        for(int i=1;i<=500;i++){
            text.Append(i);
            for(int j=0;j<4;j++)text.Append(" 강을 따라 천천히 걸으며 다리 건너편을 바라봤다. The morning sky was clear.");
            text.Append("\r\n");
        }
        File.WriteAllText(file,text.ToString(),new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            var editor=window.source;editor.WordWrap=true;LongLineBench.Idle();
            var view=editor.TextArea.TextView;
            for(int line=50;line<=250;line+=50){
                editor.ScrollToVerticalOffset(view.GetVisualTopByDocumentLine(line)+3);
                editor.UpdateLayout();
            }
            LongLineBench.Idle();
            int before=FirstVisibleLine(editor);
            Assert("newline.scroll.start",Math.Abs(before-250)<=1,"line="+before);
            foreach(string step in new[]{"toggle","undo","redo"}){
                if(step=="toggle")window.ToggleDocumentNewline();
                else if(step=="undo")window.Undo();
                else window.Redo();
                LongLineBench.Idle();
                int after=FirstVisibleLine(editor);
                Assert("newline.scroll."+step,window.DocumentNewlineCaption==(step=="undo"?"CRLF":"LF")&&Math.Abs(after-before)<=1,
                    "before="+before+" after="+after+" caption="+window.DocumentNewlineCaption);
            }
            editor.Select(0,0);
            double prevHeight=-1;
            for(int tries=0;tries<10;tries++){
                editor.ScrollToEnd();editor.UpdateLayout();LongLineBench.Idle();
                if(Math.Abs(editor.ExtentHeight-prevHeight)<0.5)break;
                prevHeight=editor.ExtentHeight;
            }
            int bottomBefore=FirstVisibleLine(editor);
            Assert("newline.scroll.bottom.start",bottomBefore>=450,"line="+bottomBefore);
            foreach(string step in new[]{"toggle","undo","redo"}){
                if(step=="toggle")window.ToggleDocumentNewline();
                else if(step=="undo")window.Undo();
                else window.Redo();
                LongLineBench.Idle();
                int after=FirstVisibleLine(editor);
                Assert("newline.scroll.bottom."+step,Math.Abs(after-bottomBefore)<=1,
                    "before="+bottomBefore+" after="+after+" caption="+window.DocumentNewlineCaption);
            }
        }catch(Exception ex){Assert("newline.scroll.exception",false,ex.ToString());}
        finally{if(window!=null)window.savedNewline=window.documentNewline;SafeClose(window);}
    }

    static void CaseUnicodeNewlines(){
        string[] before={"first\u2028second\nthird\n","first\r\nsecond\u2029third\r\n","A\nB\u2028C\r\nD\rE\u2029F"};
        string[] after={"first\u2028second\r\nthird\r\n","first\nsecond\u2029third\n","A\r\nB\u2028C\r\nD\r\nE\u2029F"};
        for(int i=0;i<before.Length;i++){
            var doc=new ICSharpCode.AvalonEdit.Document.TextDocument(before[i]);
            int lines=doc.LineCount;
            string target=i==1?"\n":"\r\n",previous;byte[] mixed;
            NewlineConverter.Normalize(doc,target,out previous,out mixed);
            bool normalized=doc.Text==after[i]&&doc.LineCount==lines;
            bool captured=i==2?previous==null&&mixed!=null&&mixed.Length==3&&mixed[0]==1&&mixed[1]==3&&mixed[2]==2:
                previous==(i==0?"\n":"\r\n")&&mixed==null;
            bool undone=NewlineConverter.Replay(doc,previous??target,target,mixed,null)&&doc.Text==before[i]&&doc.LineCount==lines;
            bool redone=NewlineConverter.Replay(doc,target,previous,null,mixed)&&doc.Text==after[i]&&doc.LineCount==lines;
            Assert("newline.unicode."+i,normalized&&captured&&undone&&redone,
                "normalize="+normalized+" captured="+captured+" undo="+undone+" redo="+redone);
            if(i==1){
                bool forLine=NewlineConverter.ForLine(doc,doc.GetLineByNumber(2),"\r\n")=="\n";
                Assert("newline.unicode.previous",forLine,"U+2029 line uses its previous LF");
            }
        }
        var leading=new ICSharpCode.AvalonEdit.Document.TextDocument(before[0]);
        bool selected=NewlineConverter.ForLine(leading,leading.GetLineByNumber(1),"\r\n")=="\r\n";
        bool detected=SourceEditor.FirstDocumentDelimiter(leading)=="\n";
        Assert("newline.unicode.leading",selected&&detected,"selected="+selected+" detected="+detected);
        const string separatorsOnly="A\u2028B\u2029C";
        var only=new ICSharpCode.AvalonEdit.Document.TextDocument(separatorsOnly);
        int onlyLines=only.LineCount;
        string onlyPrevious;byte[] onlyMixed;
        NewlineConverter.Normalize(only,"\r\n",out onlyPrevious,out onlyMixed);
        bool replay=NewlineConverter.Replay(only,"\n","\r\n",null,null);
        bool rejected=!NewlineConverter.Replay(only,"\n",null,null,new byte[0])&&
            !NewlineConverter.Replay(only,"\n",null,new byte[0],null);
        bool fallback=NewlineConverter.ForLine(only,only.GetLineByNumber(2),"\r\n")=="\r\n"&&SourceEditor.FirstDocumentDelimiter(only)==null;
        Assert("newline.unicode.only",onlyPrevious==null&&onlyMixed==null&&replay&&rejected&&fallback&&only.Text==separatorsOnly&&only.LineCount==onlyLines,
            "replay="+replay+" rejected="+rejected+" fallback="+fallback);
    }

    static void CaseNewlineFold(string outRoot){
        CaseUnicodeNewlines();
        const string mixed="a\r\rb\n\nc\r\n";
        var mixedDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(mixed);
        string previous;byte[] previousMixed;
        NewlineConverter.Normalize(mixedDoc,"\n",out previous,out previousMixed);
        bool normalized=mixedDoc.Text=="a\n\nb\n\nc\n";
        bool replayed=NewlineConverter.Replay(mixedDoc,previous??"\n","\n",previousMixed,null)&&mixedDoc.Text==mixed;
        bool repeated=NewlineConverter.Replay(mixedDoc,"\n",previous, null,previousMixed)&&mixedDoc.Text=="a\n\nb\n\nc\n";
        Assert("newline.fold.mixed-empty-lines",normalized&&replayed&&repeated,"normalize="+normalized+" undo="+replayed+" redo="+repeated);
        var utf8=new UTF8Encoding(false);
        string[] inputs={
            "above\n<details open>\n<summary>One</summary>\nbody one\n</details>\n<details>\n<summary>Two</summary>\nbody two\n</details>\nafter\n",
            "above\r\n<details open>\r\n<summary>One</summary>\r\nbody one\r\n</details>\r\n<details>\r\n<summary>Two</summary>\r\nbody two\r\n</details>\r\nafter\r\n",
            "above\r\n<details open>\n<summary>One</summary>\rbody one\r\n</details>\n<details>\r\n<summary>Two</summary>\nbody two\r</details>\r\nafter\n"
        };
        for(int i=0;i<inputs.Length;i++){
            string file=Path.Combine(outRoot,"newline-fold-"+i+".md");File.WriteAllText(file,inputs[i],utf8);
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);LongLineBench.Idle();
                var doc=window.source.Document;
                window.source.Select(doc.GetLineByNumber(10).EndOffset,0);LongLineBench.Idle();
                bool first=window.livePreview!=null&&LivePreviewProbe.ClickDetails(window.source,window.livePreview,3,true);LongLineBench.Idle();
                bool second=window.livePreview!=null&&LivePreviewProbe.ClickDetails(window.source,window.livePreview,7,true);LongLineBench.Idle();
                bool setup=first&&second&&window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(4))&&!window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(8));
                string before=doc.Text;
                var opener=doc.GetLineByNumber(6);var anchor=doc.CreateAnchor(opener.Offset);
                window.ToggleDocumentNewline();LongLineBench.Idle();
                string after=doc.Text;
                bool converted=Object.ReferenceEquals(doc,window.source.Document)&&!anchor.IsDeleted&&Object.ReferenceEquals(opener,doc.GetLineByNumber(6))&&
                    window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(4))&&!window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(8))&&after!=before;
                window.Undo();LongLineBench.Idle();
                bool undone=doc.Text==before&&window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(4))&&!window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(8));
                window.Redo();LongLineBench.Idle();
                bool redone=doc.Text==after&&window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(4))&&!window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(8));
                Assert("newline.fold."+i,setup&&converted&&undone&&redone,"setup="+setup+" converted="+converted+" undo="+undone+" redo="+redone);
            }catch(Exception ex){Assert("newline.fold."+i+".exception",false,ex.ToString());}
            finally{SafeClose(window);}
        }
        string large=Path.Combine(outRoot,"newline-large.md");
        var text=new StringBuilder();for(int n=0;n<100000;n++)text.Append("- item ").Append(n).Append(" with some words\r\n");
        File.WriteAllText(large,text.ToString(),utf8);
        MainWindow big=null;
        try{
            big=OpenLargeWindow(large);big.SetMode(true);LongLineBench.Idle();
            var timer=System.Diagnostics.Stopwatch.StartNew();big.ToggleDocumentNewline();LongLineBench.Idle();timer.Stop();
            long toggle=timer.ElapsedMilliseconds;
            timer=System.Diagnostics.Stopwatch.StartNew();big.Undo();LongLineBench.Idle();timer.Stop();
            Assert("newline.large.100k-lines",toggle<3000&&timer.ElapsedMilliseconds<3000,"toggleMs="+toggle+" undoMs="+timer.ElapsedMilliseconds);
        }catch(Exception ex){Assert("newline.large.exception",false,ex.ToString());}
        finally{SafeClose(big);}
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

        // Items 1 & 6a: SetOpenInTabs(false) detaching a clean background large tab must show clean title/caption and keep a matching baseline.
        MainWindow tabHost=null;
        MainWindow detached=null;
        try{
            tabHost=new MainWindow();
            tabHost.Show();
            tabHost.SetOpenInTabs(true);
            tabHost.LoadFile(file1);
            LongLineBench.Idle();
            tabHost.LoadFile(file2);
            LongLineBench.Idle();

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
            // 2.7.0: zero-copy transfer keeps the baseline
            Assert("round4.detachedBaselineKept",detached!=null&&detached.savedBaseline!=null&&!detached.HasUnsavedChanges&&detached.source!=null&&SavedBaseline.SourcesEqual(detached.savedBaseline.Snapshot,detached.source.Document),
                "baseline="+(detached!=null&&detached.savedBaseline!=null)+" dirty="+(detached!=null?detached.HasUnsavedChanges.ToString():"null"));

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
            // 2.7.0: the converted text keeps the document's newline (CommitTextMode normalizes), so a CRLF file stays CRLF.
            Assert("sol9.toggleToTxtDirty",window.PlainText&&window.HasUnsavedChanges&&window.text=="Heading\r\n",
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

    static void CaseShortcutRoundTrip(string outRoot){
        string dir=Path.Combine(outRoot,"case-shortcuts");Directory.CreateDirectory(dir);
        string settings=Path.Combine(dir,"settings.xml"),import=Path.Combine(dir,"shortcuts.txt");
        var utf8=new UTF8Encoding(false);var defaults=ShortcutStore.Defaults;
        try{
            File.WriteAllText(settings,"<Settings><FunctionKey key=\"3\" command=\"list\"/><FunctionKey key=\"4\" command=\"heading\"/><FunctionKey key=\"10\" command=\"none\"/></Settings>",utf8);
            var xml=new System.Xml.XmlDocument();xml.Load(settings);
            bool migrated;var profile=ShortcutStore.ReadSettings(xml.DocumentElement,out migrated);
            ShortcutStore.WriteSettings(xml.DocumentElement,profile);xml.Save(settings);xml.Load(settings);
            var reloaded=ShortcutStore.ReadSettings(xml.DocumentElement,out migrated);
            Assert("shortcut.legacy-swap-unbind",!migrated&&profile.ContentEquals(reloaded)&&ShortcutCommandAt(reloaded,System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F3)=="format.list"&&ShortcutCommandAt(reloaded,System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F4)=="format.heading"&&ShortcutCommandAt(reloaded,System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F10)==null,"expected F3 list, F4 heading, F10 unbound");
            var f1Only=new StringBuilder("<MDNote><FunctionKey key=\"1\" command=\"edit\"/>");
            for(int k=2;k<=12;k++)f1Only.Append("<FunctionKey key=\"").Append(k).Append("\" command=\"none\"/>");
            f1Only.Append("</MDNote>");
            File.WriteAllText(settings,f1Only.ToString(),utf8);
            var roundPrefs=ViewPreferences.Load(settings);
            string serialized270=roundPrefs.Serialize();
            var roundXml=new System.Xml.XmlDocument();roundXml.LoadXml(serialized270);
            int fnNodes=0;bool fnMirrorOk=true;
            foreach(System.Xml.XmlNode n in roundXml.DocumentElement.ChildNodes){
                var el=n as System.Xml.XmlElement;if(el==null||el.LocalName!="FunctionKey")continue;
                fnNodes++;string k=el.GetAttribute("key"),c=el.GetAttribute("command");
                if(k=="1"&&c!="edit")fnMirrorOk=false;
                if(k!="1"&&c!="none")fnMirrorOk=false;
            }
            var shortcutsNode=roundXml.DocumentElement["Shortcuts"];
            if(shortcutsNode!=null)roundXml.DocumentElement.RemoveChild(shortcutsNode);
            bool reMigrated;var afterLegacy=ShortcutStore.ReadSettings(roundXml.DocumentElement,out reMigrated);
            bool onlyF1=ShortcutCommandAt(afterLegacy,System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F1)=="edit.toggleEdit";
            for(int k=2;k<=12;k++)if(ShortcutCommandAt(afterLegacy,System.Windows.Input.ModifierKeys.None,(System.Windows.Input.Key)((int)System.Windows.Input.Key.F1+k-1))!=null)onlyF1=false;
            Assert("shortcut.legacy-functionkey-mirror-roundtrip",fnNodes==12&&fnMirrorOk&&reMigrated&&onlyF1,"nodes="+fnNodes+" mirror="+fnMirrorOk+" reMigrated="+reMigrated+" onlyF1="+onlyF1);
            var ctrl=System.Windows.Input.ModifierKeys.Control;
            Assert("shortcut.numpad-aliases",ShortcutCommandAt(defaults,ctrl,System.Windows.Input.Key.Add)=="view.zoomIn"&&ShortcutCommandAt(defaults,ctrl,System.Windows.Input.Key.Subtract)=="view.zoomOut"&&ShortcutCommandAt(defaults,ctrl,System.Windows.Input.Key.NumPad0)=="view.zoomReset","expected all three zoom commands");
            ShortcutProfile parsed;ShortcutImportReport result;
            bool imported=ShortcutStore.TryImportText(ShortcutStore.ExportText(defaults),out parsed,out result);
            Assert("shortcut.defaults-equivalent",imported&&defaults.ContentEquals(parsed),"import error="+result.Error);
            foreach(string gesture in new[]{"Alt+F4","Ctrl+C","Ctrl+Alt+Delete","Ctrl+Escape","Ctrl","Ctrl+Shift"}){
                imported=ShortcutStore.TryImportText("version=1\nedit.dateTime = "+gesture,out parsed,out result);
                Assert("shortcut.reject."+gesture,!imported&&parsed==null&&result.Error==ShortcutImportError.NoValidBindings,"import error="+result.Error);
            }
            imported=ShortcutStore.TryImportText("version=1\nedit.dateTime = F13\nformat.italic = Ctrl+Shift",out parsed,out result);
            int skipped=result.Skipped;
            ShortcutProfile roundTripped=null;
            bool modifierRoundTrip=imported&&ShortcutStore.TryImportText(ShortcutStore.ExportText(parsed),out roundTripped,out result);
            Assert("shortcut.modifier-only-row-round-trip",modifierRoundTrip&&skipped==1&&parsed.ContentEquals(roundTripped)&&ShortcutCommandAt(roundTripped,ctrl,System.Windows.Input.Key.I)=="format.italic"&&ShortcutCommandAt(roundTripped,System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F13)=="edit.dateTime","modifier-only row skipped="+skipped+" roundTrip="+modifierRoundTrip);
            File.WriteAllText(import,"not a shortcut header\nedit.dateTime = F13",utf8);
            imported=ShortcutStore.TryImportFile(import,out parsed,out result);
            Assert("shortcut.malformed-file",!imported&&parsed==null&&result.Error==ShortcutImportError.InvalidHeader,"import error="+result.Error);
            File.WriteAllText(import,new string('x',ShortcutStore.MaxImportBytes+1),utf8);
            imported=ShortcutStore.TryImportFile(import,out parsed,out result);
            Assert("shortcut.large-file",!imported&&parsed==null&&result.Error==ShortcutImportError.TooLarge,"import error="+result.Error);
            ShortcutGesture reassigned;ShortcutProfile rebound,unbound;string conflict;
            if(!ShortcutGesture.TryParse("Ctrl+I",out reassigned)||!defaults.TrySetBinding("edit.dateTime",0,reassigned,true,out rebound,out conflict)||!rebound.TrySetBinding("edit.dateTime",0,default(ShortcutGesture),false,out unbound,out conflict))throw new InvalidOperationException("Cannot set or clear Ctrl+I");
            var key=System.Windows.Input.Key.I;
            File.WriteAllText(settings,new ViewPreferences {Shortcuts=rebound}.Serialize(),utf8);
            var loaded=ViewPreferences.Load(settings).Shortcuts;
            Assert("shortcut.ctrl-i-rebind-and-reload",rebound.ContentEquals(loaded)&&ShortcutCommandAt(loaded,ctrl,key)=="edit.dateTime","Ctrl+I="+ShortcutCommandAt(loaded,ctrl,key));
            File.WriteAllText(settings,new ViewPreferences {Shortcuts=unbound}.Serialize(),utf8);
            loaded=ViewPreferences.Load(settings).Shortcuts;
            Assert("shortcut.ctrl-i-unbind-and-reload",unbound.ContentEquals(loaded)&&ShortcutCommandAt(loaded,ctrl,key)==null,"Ctrl+I="+ShortcutCommandAt(loaded,ctrl,key));
            CaseShortcutCapture();
        }catch(Exception ex){Assert("shortcut.exception",false,ex.ToString());}
    }
    static void CaseShortcutCapture(){
        const ModifierKeys ctrl=ModifierKeys.Control,alt=ModifierKeys.Alt,none=ModifierKeys.None;
        var capture=new ShortcutDialog.ChordCapture();
        ShortcutGesture gesture;
        capture.KeyDown(Key.LeftCtrl,ctrl);
        capture.ModifierUp(none);
        bool cleared=!capture.HasInput;
        capture.KeyDown(Key.F5,none);
        Assert("shortcut.capture-released-ctrl",cleared&&capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="F5","Ctrl released before F5");

        capture=new ShortcutDialog.ChordCapture();
        capture.KeyDown(Key.K,ctrl);
        capture.KeyDown(Key.LeftAlt,ctrl|alt);
        capture.ModifierUp(ctrl);
        capture.ModifierUp(none);
        Assert("shortcut.capture-held-extension",capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Ctrl+Alt+K","Alt pressed while Ctrl was held, then both released");

        capture=new ShortcutDialog.ChordCapture();
        capture.KeyDown(Key.K,ctrl);
        capture.ModifierUp(none);
        capture.KeyDown(Key.LeftAlt,alt);
        Assert("shortcut.capture-no-extension-after-release",capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Ctrl+K","Alt pressed after Ctrl was released");
        capture.KeyDown(Key.K,alt);
        Assert("shortcut.capture-replace-main-key",capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Alt+K","K pressed again with Alt alone");

        capture=new ShortcutDialog.ChordCapture();
        capture.KeyDown(Key.B,ctrl);
        capture.ModifierUp(none);
        Assert("shortcut.capture-bare-enter-confirms",capture.Confirms(Key.Return,none)&&!capture.Confirms(Key.Return,ctrl)&&
            capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Ctrl+B","bare Enter confirms; Ctrl+Enter remains a chord");
        capture.KeyDown(Key.Return,ctrl);
        Assert("shortcut.capture-modified-enter",capture.TryGetAssignable(out gesture)&&gesture.ToStorageText()=="Ctrl+Enter","a physically held Ctrl allows Enter as the main key");
    }
    static string ShortcutCommandAt(ShortcutProfile profile,System.Windows.Input.ModifierKeys modifiers,System.Windows.Input.Key key){
        string id;return profile.TryGetCommand(modifiers,key,out id)?id:null;
    }

    static void CaseR6MultiWindowPreferencesMerge(string outRoot){
        string dir=Path.Combine(outRoot,"case-r6-prefs-merge");
        Directory.CreateDirectory(dir);
        string prefsPath=Path.Combine(dir,"settings.xml");
        bool oldHide=MainWindow.hideMarkers;
        int oldHeadingStyle=MainWindow.headingMarkStyle,oldHeadingLast=MainWindow.headingMarkLast;
        bool? oldAutoUpdate=MainWindow.autoUpdateChoice;
        string oldCheckedDate=MainWindow.updateCheckedDate,oldSkipped=MainWindow.skippedUpdateVersion;
        var oldProfile=ShortcutStore.Current;
        MainWindow winA=null,winB=null;
        try{
            var initial=new ViewPreferences {HideMarkers=true,Language="ko",Dark=false,FocusMode=0,TypewriterMode=false,HeadingMarkStyle=0,AutoUpdateChoice=false};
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

            // Both windows see a profile edit, then the second window resets it. Closing the first
            // window with its older state must not write the removed binding back over that reset.
            ShortcutProfile withoutOutlineKey;string conflict;
            if(!ShortcutStore.Defaults.TrySetBinding("view.outline",0,default(ShortcutGesture),false,out withoutOutlineKey,out conflict))
                throw new InvalidOperationException("Cannot clear the outline shortcut");
            winA.ApplyShortcutProfile(withoutOutlineKey);LongLineBench.Idle();
            bool cleared=winB.outlineMenuToggle.InputGestureText==""&&ViewPreferences.Load(prefsPath).Shortcuts.ContentEquals(withoutOutlineKey);
            winB.ApplyShortcutProfile(ShortcutStore.Defaults);LongLineBench.Idle();
            bool shared=winA.outlineMenuToggle.InputGestureText=="F10"&&winB.outlineMenuToggle.InputGestureText=="F10";
            bool resetWritten=ViewPreferences.Load(prefsPath).Shortcuts.ContentEquals(ShortcutStore.Defaults);
            SafeClose(winA);LongLineBench.Idle();
            bool closed=!winA.IsVisible;
            if(closed)winA=null;
            bool retained=closed&&ShortcutStore.Current.ContentEquals(ShortcutStore.Defaults)&&ViewPreferences.Load(prefsPath).Shortcuts.ContentEquals(ShortcutStore.Defaults);
            Assert("r6.prefsSharedShortcutProfileRevert",cleared&&shared&&resetWritten&&retained,
                "cleared="+cleared+" shared="+shared+" resetWritten="+resetWritten+" retainedAfterClose="+retained);
            bool wasOpen=winB.outlinePanelOpen;
            var oldFocus=FunctionKeyFocus;
            try{
                FunctionKeyFocus=delegate{return winB.source.TextArea;};
                var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(winB),0,System.Windows.Input.Key.F10);args.RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent;
                bool routed=winB.DispatchShortcut(args,System.Windows.Input.ModifierKeys.None);LongLineBench.Idle();
                Assert("shortcut.routes-after-other-window-closes",closed&&routed&&winB.outlinePanelOpen!=wasOpen,"closed="+closed+" handled="+routed+" outline="+winB.outlinePanelOpen);
            }finally{FunctionKeyFocus=oldFocus;}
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
            ShortcutStore.Apply(oldProfile);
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

            // R44-07: clicking a local document link from an open tab-mode window opens in a tab, not a new window.
            host.openInTabs=true;
            int winsBeforeLink=CountOpenMainWindows();
            int tabsBeforeLink=host.OpenDocumentCount;
            MainWindow.OpenLinkedDocument(validTxt,"",host);
            var tabLinkWatch=System.Diagnostics.Stopwatch.StartNew();
            while((host.OpenDocumentCount<=tabsBeforeLink||host.fileOpenRunning)&&tabLinkWatch.ElapsedMilliseconds<5000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            LongLineBench.Idle();
            Assert("r44-07.linkedDocOpensInTabWhenTabModeOn",
                CountOpenMainWindows()==winsBeforeLink&&host.OpenDocumentCount==tabsBeforeLink+1&&MainWindow.WindowWithFile(Application.Current,validTxt)==host,
                "wins="+CountOpenMainWindows()+"/"+winsBeforeLink+" tabs="+host.OpenDocumentCount+"/"+tabsBeforeLink);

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

    static void WaitFileOpenIdle(MainWindow window){
        var watch=System.Diagnostics.Stopwatch.StartNew();
        LongLineBench.Idle();
        while((window.fileOpenRunning||window.fileOpenQueue.Count>0)&&watch.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
        LongLineBench.Idle();
    }

    static FilePositionEntry F3Entry(string path,int line,long ticks){return new FilePositionEntry {Path=FilePositionStore.Normalize(path),Line=line,Column=1,TopLine=line,UpdatedTicks=ticks};}

    static FilePositionEntry F3Disk(string store,string path){bool io;FilePositionEntry found;return FilePositionStore.Read(store,out io).TryGetValue(FilePositionStore.Normalize(path),out found)?found:null;}

    static int F3CaretLine(MainWindow window){return window.source.Document.GetLineByOffset(window.source.CaretIndex).LineNumber;}

    static void CaseF3FilePositions(string outRoot){
        string dir=Path.Combine(outRoot,"case-f3-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        string settings=Path.Combine(dir,"settings.xml");
        var on=new ViewPreferences {RememberFilePosition=true,RecentOff=true};
        ViewPreferences.Save(settings,on.Serialize());
        var loadedPrefs=ViewPreferences.Load(settings);
        Assert("f3.settingsRoundTrip",loadedPrefs.RememberFilePosition&&loadedPrefs.RecentOff&&loadedPrefs.Copy().RememberFilePosition&&on.Serialize().IndexOf("rememberFilePosition=\"true\"",StringComparison.Ordinal)>=0&&new ViewPreferences().Serialize().IndexOf("rememberFilePosition",StringComparison.Ordinal)<0,
            "loaded="+loadedPrefs.RememberFilePosition+" recentOff="+loadedPrefs.RecentOff);
        var mergedMine=ViewPreferences.MergePreferences(new ViewPreferences {RememberFilePosition=true},new ViewPreferences(),new ViewPreferences());
        var mergedDisk=ViewPreferences.MergePreferences(new ViewPreferences(),new ViewPreferences(),new ViewPreferences {RememberFilePosition=true});
        Assert("f3.settingsMerge",mergedMine.RememberFilePosition&&mergedDisk.RememberFilePosition,"mine="+mergedMine.RememberFilePosition+" disk="+mergedDisk.RememberFilePosition);

        string oldStore=FilePositionStore.TestFilePositionsPath;
        MainWindow host=null,host2=null,hostOff=null;
        try{
            string store=Path.Combine(dir,"book.xml");
            FilePositionStore.TestFilePositionsPath=store;
            var lru=new FilePositionBook();
            for(int i=0;i<205;i++)lru.Note(F3Entry(Path.Combine(dir,"lru"+i+".md"),i+1,1000+i));
            bool lruFlushed=lru.Flush();
            bool io;var lruDisk=FilePositionStore.Read(store,out io);
            Assert("f3.lruCap200",lruFlushed&&lruDisk.Count==200&&F3Disk(store,Path.Combine(dir,"lru204.md"))!=null&&F3Disk(store,Path.Combine(dir,"lru5.md"))!=null&&F3Disk(store,Path.Combine(dir,"lru0.md"))==null&&F3Disk(store,Path.Combine(dir,"lru4.md"))==null,
                "count="+lruDisk.Count);

            string xPath=Path.Combine(dir,"x.md"),yPath=Path.Combine(dir,"y.md");
            var bookA=new FilePositionBook();var bookB=new FilePositionBook();
            bookA.Note(F3Entry(xPath,40,2000000));bookA.Flush();
            bookB.Note(F3Entry(xPath,3,1500000));bookB.Note(F3Entry(yPath,9,1500000));bookB.Flush();
            var mx=F3Disk(store,xPath);var my=F3Disk(store,yPath);
            Assert("f3.idleWindowKeepsNewerEntry",mx!=null&&mx.Line==40&&my!=null&&my.Line==9&&bookB.DirtyCount==0,"x="+(mx==null?"-":mx.Line.ToString())+" y="+(my==null?"-":my.Line.ToString()));
            bookB.Note(F3Entry(xPath,77,3000000));bookB.Flush();
            mx=F3Disk(store,xPath);
            Assert("f3.newerDirtyEntryWins",mx!=null&&mx.Line==77,"x="+(mx==null?"-":mx.Line.ToString()));

            string badStore=Path.Combine(dir,"bad.xml");
            FilePositionStore.TestFilePositionsPath=badStore;
            File.WriteAllText(badStore,"<MDNotePositions><File path=\"x\"",utf8);
            bool badIo;int truncated=FilePositionStore.Read(badStore,out badIo).Count;
            File.WriteAllText(badStore,"<!DOCTYPE MDNotePositions [<!ENTITY e \"x\">]><MDNotePositions/>",utf8);
            int dtd=FilePositionStore.Read(badStore,out badIo).Count;
            File.WriteAllText(badStore,"<MDNotePositions>"+new string(' ',600*1024)+"</MDNotePositions>",utf8);
            int oversized=FilePositionStore.Read(badStore,out badIo).Count;
            var heal=new FilePositionBook();heal.Note(F3Entry(xPath,5,5000000));
            bool healed=heal.Flush()&&F3Disk(badStore,xPath)!=null;
            Assert("f3.malformedStoreRejectedAndRewritten",truncated==0&&dtd==0&&oversized==0&&!badIo&&healed,"truncated="+truncated+" dtd="+dtd+" oversized="+oversized+" healed="+healed);

            var text=new ICSharpCode.AvalonEdit.Document.TextDocument("a\U0001F600b\nxyz");
            int mid=MainWindow.ClampFilePositionOffset(text,1,2),after=MainWindow.ClampFilePositionOffset(text,1,3),past=MainWindow.ClampFilePositionOffset(text,99,99);
            Assert("f3.surrogateAndRangeClamp",mid==1&&after==3&&past==text.TextLength,"mid="+mid+" after="+after+" past="+past);

            string storeW=Path.Combine(dir,"window.xml");
            FilePositionStore.TestFilePositionsPath=storeW;
            var body=new StringBuilder();
            for(int i=1;i<=400;i++)body.Append("line ").Append(i).Append(" some body text for scrolling\n");
            string fileA=Path.Combine(dir,"doc-a.md"),fileB=Path.Combine(dir,"doc-b.md"),fileD=Path.Combine(dir,"doc-d.md");
            File.WriteAllText(fileA,body.ToString(),utf8);File.WriteAllText(fileB,body.ToString(),utf8);File.WriteAllText(fileD,body.ToString(),utf8);
            ViewPreferences.Save(settings,new ViewPreferences {HideMarkers=true,AlwaysEditing=true,RememberFilePosition=true,RecentOff=true,Language="ko"}.Serialize());
            TestPreferencesPath=settings;
            host=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            host.Show();LongLineBench.Idle();host.recoveryTimer.Stop();
            bool menuOn=host.rememberFilePosition&&host.rememberFilePositionToggle!=null&&host.rememberFilePositionToggle.IsChecked==true;
            host.EnqueueFileOperation(new FileOperation {Name=fileA});WaitFileOpenIdle(host);
            bool freshNoEntry=host.path==Path.GetFullPath(fileA)&&host.source.CaretIndex==0&&!host.activeDocument.PositionPending;
            Assert("f3.menuLoadedAndNoEntryNoMove",menuOn&&freshNoEntry,"menu="+menuOn+" caret="+host.source.CaretIndex);
            host.source.Select(host.source.Document.GetLineByNumber(300).Offset+5,0);host.source.ScrollToLine(300);LongLineBench.Idle();
            double recordedTop=host.source.VerticalOffset;
            host.EnqueueFileOperation(new FileOperation {Name=fileB});WaitFileOpenIdle(host);
            host.FlushFilePositions();
            var diskA=F3Disk(storeW,fileA);
            Assert("f3.captureOnTabSwitch",host.documents.Count==2&&diskA!=null&&diskA.Line==300&&diskA.Column==5&&diskA.TopLine>1&&recordedTop>0,
                "tabs="+host.documents.Count+" line="+(diskA==null?"-":diskA.Line.ToString())+" col="+(diskA==null?"-":diskA.Column.ToString())+" top="+recordedTop);
            SafeClose(host);host=null;

            host2=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            host2.Show();LongLineBench.Idle();host2.recoveryTimer.Stop();
            host2.EnqueueFileOperation(new FileOperation {Name=fileA});WaitFileOpenIdle(host2);
            int caret2=host2.source.CaretIndex;
            Assert("f3.freshDiskOpenRestoresCaretAndScroll",F3CaretLine(host2)==300&&caret2-host2.source.Document.GetLineByOffset(caret2).Offset==5&&host2.source.VerticalOffset>0&&Math.Abs(host2.source.VerticalOffset-recordedTop)<100,
                "line="+F3CaretLine(host2)+" top="+host2.source.VerticalOffset+" expectedTop="+recordedTop);

            var seed=new FilePositionBook();seed.Note(F3Entry(fileD,200,DateTime.UtcNow.Ticks));seed.Flush();
            host2.LoadFile(fileD);LongLineBench.Idle();
            var tabD=host2.activeDocument;var docD=host2.source.Document;object versionD=docD.Version;
            bool syncOpenKeepsHome=host2.source.CaretIndex==0;
            host2.source.Select(5,0);
            bool movedSkips=!host2.TryRestoreFilePosition(tabD,fileD,docD,versionD)&&host2.source.CaretIndex==5;
            host2.source.Select(0,0);host2.source.ScrollToHome();LongLineBench.Idle();
            tabD.PositionPending=true;
            bool restored=host2.TryRestoreFilePosition(tabD,fileD,docD,versionD)&&F3CaretLine(host2)==200&&!tabD.PositionPending;
            Assert("f3.restoreGuardSkipsAfterUserMove",syncOpenKeepsHome&&movedSkips&&restored,"sync="+syncOpenKeepsHome+" moved="+movedSkips+" restored="+restored);
            host2.source.Select(9,0);
            var tabA=host2.documents[0];
            host2.switchingTabs=true;host2.documentTabs.SelectedItem=tabA.Item;host2.switchingTabs=false;host2.SwitchTab(tabA);LongLineBench.Idle();
            host2.switchingTabs=true;host2.documentTabs.SelectedItem=tabD.Item;host2.switchingTabs=false;host2.SwitchTab(tabD);LongLineBench.Idle();
            Assert("f3.tabSwitchDoesNotRestore",Object.ReferenceEquals(host2.activeDocument,tabD)&&host2.source.CaretIndex==9,"caret="+host2.source.CaretIndex);
            host2.source.Select(0,0);docD.Insert(0,"x");tabD.PositionPending=true;
            bool editedSkips=!host2.TryRestoreFilePosition(tabD,fileD,docD,versionD);
            Assert("f3.restoreGuardSkipsAfterEdit",editedSkips&&!tabD.PositionPending,"skips="+editedSkips);
            string fileH=Path.Combine(dir,"doc-heading.md");
            var headingBody=new StringBuilder("# 제목 첫 줄\n\n");for(int i=1;i<=300;i++)headingBody.Append("## 섹션 ").Append(i).Append(" 본문 내용입니다.\n");
            File.WriteAllText(fileH,headingBody.ToString(),utf8);
            var seedH=new FilePositionBook();seedH.Note(F3Entry(fileH,180,DateTime.UtcNow.Ticks));seedH.Flush();
            host2.LoadFile(fileH);LongLineBench.Idle();
            var tabH=host2.activeDocument;var docH=host2.source.Document;object versionH=docH.Version;
            var validatedH=host2.source.TextArea.Caret.Position;
            int homeAfterHide=host2.source.CaretIndex;
            tabH.PositionPending=true;
            bool headingRestored=host2.TryRestoreFilePosition(tabH,fileH,docH,versionH)&&F3CaretLine(host2)==180&&!tabH.PositionPending;
            Assert("f3.headingPrefixHomeCaretStillRestores",homeAfterHide==2&&validatedH.Line==1&&headingRestored,"home="+homeAfterHide+" line="+F3CaretLine(host2)+" restored="+headingRestored);

            host2.SetRememberFilePosition(false);
            bool offSaved=!ViewPreferences.Load(settings).RememberFilePosition&&host2.rememberFilePositionToggle.IsChecked==false;
            host2.SetRememberFilePosition(true);
            Assert("f3.toggleSavesSetting",offSaved&&ViewPreferences.Load(settings).RememberFilePosition,"offSaved="+offSaved);
            SafeClose(host2);host2=null;

            string storeOff=Path.Combine(dir,"disabled.xml");
            File.WriteAllText(storeOff,"<MDNotePositions/>",utf8);
            string offBefore=File.ReadAllText(storeOff);DateTime offStamp=File.GetLastWriteTimeUtc(storeOff);
            FilePositionStore.TestFilePositionsPath=storeOff;
            ViewPreferences.Save(settings,new ViewPreferences {HideMarkers=true,AlwaysEditing=true,RememberFilePosition=false,Language="ko"}.Serialize());
            hostOff=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            hostOff.Show();LongLineBench.Idle();hostOff.recoveryTimer.Stop();
            hostOff.EnqueueFileOperation(new FileOperation {Name=fileA});WaitFileOpenIdle(hostOff);
            hostOff.source.Select(hostOff.source.Document.GetLineByNumber(120).Offset,0);
            hostOff.EnqueueFileOperation(new FileOperation {Name=fileB});WaitFileOpenIdle(hostOff);
            hostOff.CaptureCurrentFilePosition();bool offFlush=hostOff.FlushFilePositions();
            bool offDisabled=!hostOff.rememberFilePosition&&!offFlush;
            SafeClose(hostOff);hostOff=null;
            Assert("f3.disabledNoStoreIo",offDisabled&&File.ReadAllText(storeOff)==offBefore&&File.GetLastWriteTimeUtc(storeOff)==offStamp,"disabled="+offDisabled);
        }finally{
            TestPreferencesPath=null;
            FilePositionStore.TestFilePositionsPath=oldStore;
            SafeClose(hostOff);SafeClose(host2);SafeClose(host);
        }
    }

    static MainWindow F3Window(){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
        window.Show();LongLineBench.Idle();window.recoveryTimer.Stop();
        return window;
    }

    static void F3Seed(string path,int line,int top){var seed=new FilePositionBook();seed.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(path),Line=line,Column=0,TopLine=top,UpdatedTicks=DateTime.UtcNow.Ticks});seed.Flush();}

    static void F3Switch(MainWindow window,DocumentTab tab){window.switchingTabs=true;window.documentTabs.SelectedItem=tab.Item;window.switchingTabs=false;window.SwitchTab(tab);LongLineBench.Idle();}

    static RecoveryRecord F3SessionRecord(string path,int line,bool active){
        var record=new RecoveryRecord {Name=Path.GetFileName(path),OriginalPath=path,PlainText=false,CodePage=65001,Bom=false,Newline="\n",Clean=true,Active=active};
        ReadSessionFile(record,null);
        record.Fingerprint=record.LoadFingerprint;
        record.Caret=new ICSharpCode.AvalonEdit.Document.TextDocument(record.LoadedText??"").GetLineByNumber(line).Offset;
        return record;
    }

    static string F3Line(FilePositionEntry entry){return entry==null?"-":entry.Line+":"+entry.Column+" top="+entry.TopLine;}

    static void CaseF3PositionLifecycle(string outRoot){
        string dir=Path.Combine(outRoot,"case-f3-life-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        string settings=Path.Combine(dir,"settings.xml"),store=Path.Combine(dir,"positions.xml");
        var body=new StringBuilder();
        for(int i=1;i<=400;i++)body.Append("line ").Append(i).Append(" some body text for scrolling\n");
        Func<string,string> make=delegate(string name){string file=Path.GetFullPath(Path.Combine(dir,name));File.WriteAllText(file,body.ToString(),utf8);return file;};
        string fileA=make("close-a.md"),fileB=make("close-b.md"),fileS1=make("session-1.md"),fileS2=make("session-2.md"),fileD=make("cancel-d.md"),fileE=make("discard-e.md"),fileF=make("wheel-f.md"),fileG=make("suppress-g.md"),fileH=make("scope-h.md"),fileI=make("scope-i.md");
        string oldStore=FilePositionStore.TestFilePositionsPath;
        MainWindow host=null,extra=null;
        try{
            FilePositionStore.TestFilePositionsPath=store;
            ViewPreferences.Save(settings,new ViewPreferences {HideMarkers=true,AlwaysEditing=true,RememberFilePosition=true,RecentOff=true,Language="ko"}.Serialize());
            TestPreferencesPath=settings;

            string rollPath=Path.Combine(dir,"roll.md");
            var rollA=new FilePositionBook();rollA.Note(F3Entry(rollPath,10,DateTime.UtcNow.Ticks+TimeSpan.FromDays(1).Ticks));bool rollFirst=rollA.Flush();
            rollA.Note(F3Entry(rollPath,20,DateTime.UtcNow.Ticks));bool rollSelf=rollA.Flush();var rollSelfDisk=F3Disk(store,rollPath);
            var rollB=new FilePositionBook();rollB.Find(rollPath);rollB.Note(F3Entry(rollPath,30,DateTime.UtcNow.Ticks));bool rollOther=rollB.Flush();var rollOtherDisk=F3Disk(store,rollPath);
            Assert("f3.clockRollbackKeepsNewerNote",rollFirst&&rollSelf&&rollSelfDisk!=null&&rollSelfDisk.Line==20&&rollOther&&rollOtherDisk!=null&&rollOtherDisk.Line==30,
                "self="+F3Line(rollSelfDisk)+" other="+F3Line(rollOtherDisk));

            string lockedPath=Path.Combine(dir,"locked.md");
            var mutexHeld=new System.Threading.ManualResetEventSlim();var mutexRelease=new System.Threading.ManualResetEventSlim();
            var holder=new System.Threading.Thread(delegate(){using(var mutex=new System.Threading.Mutex(false,"Local\\MDNote-file-positions")){mutex.WaitOne();mutexHeld.Set();mutexRelease.Wait(10000);mutex.ReleaseMutex();}});
            holder.IsBackground=true;holder.Start();
            bool holding=mutexHeld.Wait(5000);
            var timedBook=new FilePositionBook();timedBook.Note(F3Entry(lockedPath,7,DateTime.UtcNow.Ticks));
            bool timedOut=!timedBook.Flush()&&timedBook.DirtyCount==1&&F3Disk(store,lockedPath)==null;
            mutexRelease.Set();holder.Join(5000);
            bool retried=timedBook.Flush()&&timedBook.DirtyCount==0&&F3Disk(store,lockedPath)!=null;
            Assert("f3.lockTimeoutKeepsDirtyWithoutWriting",holding&&timedOut&&retried,"holding="+holding+" timedOut="+timedOut+" retried="+retried);

            host=F3Window();
            host.EnqueueFileOperation(new FileOperation {Name=fileA});WaitFileOpenIdle(host);var tabA=host.activeDocument;
            host.EnqueueFileOperation(new FileOperation {Name=fileB});WaitFileOpenIdle(host);
            F3Switch(host,tabA);
            host.source.Select(host.source.Document.GetLineByNumber(300).Offset+5,0);host.source.ScrollToLine(300);LongLineBench.Idle();
            bool tabClosed=host.CloseTab(tabA);LongLineBench.Idle();host.FlushFilePositions();
            var closedA=F3Disk(store,fileA);
            host.EnqueueFileOperation(new FileOperation {Name=fileA});WaitFileOpenIdle(host);
            int reopenedLine=F3CaretLine(host);
            Assert("f3.multiTabCloseKeepsPosition",tabClosed&&closedA!=null&&closedA.Line==300&&closedA.Column==5&&reopenedLine==300,
                "closed="+tabClosed+" disk="+F3Line(closedA)+" reopened="+reopenedLine);
            SafeClose(host);host=null;

            F3Seed(fileS1,250,230);F3Seed(fileS2,250,230);
            var group=new List<RecoveryRecord> {F3SessionRecord(fileS1,250,false),F3SessionRecord(fileS2,250,true)};
            host=F3Window();
            bool sessionRestored=host.RestoreSessionGroup(group);LongLineBench.Idle();host.FlushFilePositions();
            int sessionTabs=host.documents.Count;
            var sessionDisk=F3Disk(store,fileS1);
            SafeClose(host);host=null;
            var sessionClosed=F3Disk(store,fileS1);
            Assert("f3.sessionRestoreKeepsTopLine",sessionRestored&&sessionTabs==2&&sessionDisk!=null&&sessionDisk.Line==250&&sessionDisk.TopLine==230&&sessionClosed!=null&&sessionClosed.Line==250&&sessionClosed.TopLine==230,
                "restored="+sessionRestored+" tabs="+sessionTabs+" disk="+F3Line(sessionDisk)+" closed="+F3Line(sessionClosed));

            F3Seed(fileD,200,190);
            host=F3Window();
            var cancelHost=host;DocumentTab cancelledTab=null;
            host.FileOpenMeasurement=delegate(string phase){if(phase=="open-refresh-done"&&cancelledTab==null){cancelledTab=cancelHost.activeDocument;cancelHost.CancelFileOpen();}};
            host.EnqueueFileOperation(new FileOperation {Name=fileD});
            var cancelWatch=System.Diagnostics.Stopwatch.StartNew();
            while((cancelledTab==null||cancelledTab.PositionPending||host.fileOpenRunning)&&cancelWatch.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            LongLineBench.Idle();host.FileOpenMeasurement=null;
            bool cancelAtHome=cancelledTab!=null&&Object.ReferenceEquals(host.activeDocument,cancelledTab)&&host.source.CaretIndex==0;
            host.CaptureCurrentFilePosition();host.FlushFilePositions();
            var cancelDisk=F3Disk(store,fileD);
            SafeClose(host);host=null;
            var cancelClosed=F3Disk(store,fileD);
            Assert("f3.cancelledOpenKeepsPosition",cancelAtHome&&cancelDisk!=null&&cancelDisk.Line==200&&cancelDisk.TopLine==190&&cancelClosed!=null&&cancelClosed.Line==200,
                "home="+cancelAtHome+" disk="+F3Line(cancelDisk)+" closed="+F3Line(cancelClosed));

            F3Seed(fileE,180,170);
            host=F3Window();
            host.EnqueueFileOperation(new FileOperation {Name=fileE});WaitFileOpenIdle(host);
            bool discardRestored=F3CaretLine(host)==180;
            var tabE=host.activeDocument;int editAt=host.source.Document.GetLineByNumber(10).Offset;
            host.source.Select(editAt,0);host.source.Document.Insert(editAt,"x");LongLineBench.Idle();host.FlushDocumentChanges();
            bool discardDirty=host.HasUnsavedChanges;
            host.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Discard);
            bool discardClosed=host.CloseTab(tabE);LongLineBench.Idle();host.FlushFilePositions();
            var discardDisk=F3Disk(store,fileE);
            SafeClose(host);host=null;
            Assert("f3.discardCloseKeepsPosition",discardRestored&&discardDirty&&discardClosed&&discardDisk!=null&&discardDisk.Line==180&&discardDisk.TopLine==170,
                "restored="+discardRestored+" dirty="+discardDirty+" closed="+discardClosed+" disk="+F3Line(discardDisk));

            F3Seed(fileE,180,170);F3Seed(fileB,120,110);
            host=F3Window();
            host.EnqueueFileOperation(new FileOperation {Name=fileE});WaitFileOpenIdle(host);
            var dirtyTabE=host.activeDocument;int dirtyEditAt=host.source.Document.GetLineByNumber(10).Offset;
            host.source.Select(dirtyEditAt,0);host.source.Document.Insert(dirtyEditAt,"x");LongLineBench.Idle();host.FlushDocumentChanges();
            host.EnqueueFileOperation(new FileOperation {Name=fileB});WaitFileOpenIdle(host);
            int dirtyEditB=host.source.Document.GetLineByNumber(20).Offset;
            host.source.Select(dirtyEditB,0);host.source.Document.Insert(dirtyEditB,"y");LongLineBench.Idle();host.FlushDocumentChanges();
            host.SwitchTab(dirtyTabE);LongLineBench.Idle();host.FlushFilePositions();
            host.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Discard);
            host.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Discard);
            bool multiDiscardConfirmed=host.ConfirmTabs();
            host.FlushFilePositions();
            var dirtySwitchDiskE=F3Disk(store,fileE);var dirtySwitchDiskB=F3Disk(store,fileB);
            SafeClose(host);host=null;
            Assert("f3.dirtySwitchAndMultiDiscardKeepPositions",multiDiscardConfirmed&&dirtySwitchDiskE!=null&&dirtySwitchDiskE.Line==180&&dirtySwitchDiskE.TopLine==170&&dirtySwitchDiskB!=null&&dirtySwitchDiskB.Line==120&&dirtySwitchDiskB.TopLine==110,
                "confirmed="+multiDiscardConfirmed+" e="+F3Line(dirtySwitchDiskE)+" b="+F3Line(dirtySwitchDiskB));

            F3Seed(fileF,200,200);
            host=F3Window();
            host.LoadFileSynchronously(fileF);LongLineBench.Idle();
            var tabF=host.activeDocument;var docF=host.source.Document;object versionF=docF.Version;
            bool wheelRestored=host.TryRestoreFilePosition(tabF,fileF,docF,versionF);
            host.source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=UIElement.PreviewMouseWheelEvent});
            double userTop=host.source.TextArea.TextView.DefaultLineHeight*50;
            host.source.ScrollToVerticalOffset(userTop);
            LongLineBench.Idle();LongLineBench.Idle();
            double wheelTop=host.source.VerticalOffset;int wheelLine=F3CaretLine(host);
            SafeClose(host);host=null;
            Assert("f3.wheelBeforeBackgroundPassKeepsUserScroll",wheelRestored&&wheelLine==200&&Math.Abs(wheelTop-userTop)<2,
                "restored="+wheelRestored+" line="+wheelLine+" top="+wheelTop+" expected="+userTop);

            F3Seed(fileG,150,150);
            host=F3Window();
            host.EnqueueFileOperation(new FileOperation {Name=fileG,SuppressPositionRestore=true});WaitFileOpenIdle(host);
            bool suppressedAtHome=host.source.CaretIndex==0&&!host.activeDocument.PositionPending;
            SafeClose(host);host=null;
            string originFile=Path.Combine(dir,"anchor-origin.md");File.WriteAllText(originFile,"# Origin\n\nbody\n",utf8);
            var anchorBody=new StringBuilder("# Top\n\n");
            for(int i=1;i<=300;i++)anchorBody.Append("line ").Append(i).Append('\n');
            anchorBody.Append("## Target Anchor\n\nbody\n");
            for(int i=1;i<=100;i++)anchorBody.Append("tail ").Append(i).Append('\n');
            string anchorFile=Path.GetFullPath(Path.Combine(dir,"anchor-target.md"));File.WriteAllText(anchorFile,anchorBody.ToString(),utf8);
            const int anchorLine=303;
            F3Seed(anchorFile,20,20);
            host=F3Window();host.ConfigureActivationTest(false);
            host.LoadFileSynchronously(originFile);LongLineBench.Idle();
            var prepared=ReadOpenCandidate(anchorFile,null,"folder",System.Threading.CancellationToken.None);
            host.OpenFileWithAnchor(anchorFile,"#target-anchor",false,prepared);
            var anchorWatch=System.Diagnostics.Stopwatch.StartNew();
            while(anchorWatch.ElapsedMilliseconds<4000){
                LongLineBench.Idle();
                extra=FindFileWindow(Application.Current,anchorFile,prepared.Target);
                if(extra!=null&&!Object.ReferenceEquals(extra,host)&&extra.source!=null&&!extra.fileOpenRunning&&F3CaretLine(extra)==anchorLine)break;
                System.Threading.Thread.Sleep(15);
            }
            LongLineBench.Idle();System.Threading.Thread.Sleep(50);LongLineBench.Idle();
            bool anchorWindow=extra!=null&&!Object.ReferenceEquals(extra,host)&&extra.source!=null;
            int anchorCaretLine=anchorWindow?F3CaretLine(extra):-1;
            double anchorTop=anchorWindow?extra.source.VerticalOffset:-1,anchorFloor=anchorWindow?extra.source.TextArea.TextView.DefaultLineHeight*100:0;
            Assert("f3.anchoredOpenSkipsPositionRestore",suppressedAtHome&&anchorWindow&&anchorCaretLine==anchorLine&&anchorTop>anchorFloor,
                "suppressed="+suppressedAtHome+" window="+anchorWindow+" line="+anchorCaretLine+" top="+anchorTop+" floor="+anchorFloor);
            SafeClose(extra);extra=null;SafeClose(host);host=null;

            host=F3Window();
            host.ApplyOpenInTabs(true);
            host.EnqueueFileOperation(new FileOperation {Name=fileH});WaitFileOpenIdle(host);var tabH=host.activeDocument;
            host.EnqueueFileOperation(new FileOperation {Name=fileI});WaitFileOpenIdle(host);
            host.source.Select(10,20);
            bool scopeLocked=host.LockSearchScope();var scopeDoc=host.source.Document;
            bool inactiveSurface=tabH.Source!=null&&!Object.ReferenceEquals(tabH.Source,host.source);
            host.ReleaseTabSurfaces(tabH,true);host.RemoveTabFromStrip(tabH);LongLineBench.Idle();
            bool scopeKept=host.searchScopeDocument!=null&&Object.ReferenceEquals(host.searchScopeDocument,scopeDoc)&&Object.ReferenceEquals(host.source.Document,scopeDoc);
            Assert("b10.inactiveReleaseKeepsSelectionScope",scopeLocked&&scopeKept,"locked="+scopeLocked+" kept="+scopeKept+" inactiveSurface="+inactiveSurface);
            SafeClose(host);host=null;
        }finally{
            TestPreferencesPath=null;
            FilePositionStore.TestFilePositionsPath=oldStore;
            SafeClose(extra);SafeClose(host);
        }
    }

    static void CaseR2LaunchTabRouting(string outRoot){
        string dir=Path.Combine(outRoot,"case-r2-launch-tab-routing");
        Directory.CreateDirectory(dir);
        string settings=Path.Combine(dir,"settings.xml"),restored=Path.Combine(dir,"restored.md"),launch=Path.Combine(dir,"launch.md"),nextLaunch=Path.Combine(dir,"next-launch.md");
        var utf8=new UTF8Encoding(false);
        const string restoredText="RESTORED\n";
        File.WriteAllText(restored,restoredText,utf8);
        File.WriteAllText(launch,"LAUNCH\n",utf8);
        File.WriteAllText(nextLaunch,"NEXT LAUNCH\n",utf8);
        ViewPreferences.Save(settings,new ViewPreferences {OpenInTabs=false,ContinueSession=true}.Serialize());
        MainWindow.TestPreferencesPath=settings;
        MainWindow host=null;
        try{
            host=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            host.Show();LongLineBench.Idle();
            var record=new RecoveryRecord {Name="restored.md",OriginalPath=restored,CodePage=65001,Newline="\n",Clean=true,Active=true,
                LoadedText=restoredText,LoadEncoding=utf8,LoadFingerprint=FileVersion.Read(restored)};
            var groups=new List<List<RecoveryRecord>> {new List<RecoveryRecord> {record}};
            bool preferenceStayedOffDuringOpen=false;
            host.FileOpenMeasurement=delegate(string phase){
                if(phase!="parse-done")return;
                host.SavePreferences();
                preferenceStayedOffDuringOpen=!host.openInTabs&&!ViewPreferences.Load(settings).OpenInTabs;
            };
            MainWindow.PrepareLaunchFiles(new[]{launch});
            host.RestoreSessionGroupsAndLaunch(groups);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(host.fileOpenRunning&&watch.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            LongLineBench.Idle();
            Assert("r2.launchUsesRestoredWindowWithoutSavingTabOverride",!host.fileOpenRunning&&preferenceStayedOffDuringOpen&&host.documents.Count==2&&host.ContainsFile(restored)&&host.ContainsFile(launch)&&!host.openInTabs&&!ViewPreferences.Load(settings).OpenInTabs,
                "tabs="+host.documents.Count+" in-flight preference off="+preferenceStayedOffDuringOpen+" final option="+host.openInTabs);

            host.FileOpenMeasurement=delegate(string phase){if(phase=="parse-done")host.SetOpenInTabs(true);};
            MainWindow.PrepareLaunchFiles(new[]{nextLaunch});
            host.OpenLaunchFiles(true);
            watch.Restart();
            while(host.fileOpenRunning&&watch.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            LongLineBench.Idle();
            Assert("r2.launchDoesNotUndoPreferenceChangeDuringOpen",!host.fileOpenRunning&&host.ContainsFile(nextLaunch)&&host.openInTabs&&ViewPreferences.Load(settings).OpenInTabs,
                "tabs="+host.documents.Count+" final option="+host.openInTabs);
        }finally{
            if(host!=null)host.FileOpenMeasurement=null;
            MainWindow.TestPreferencesPath=null;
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

    static MainWindow OpenR15RecoveryWindow(){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
        window.Show();LongLineBench.Idle();window.recoveryTimer.Stop();
        window.continueSession=true;
        return window;
    }

    static void CaseR15CloseScope(string outRoot,bool singleWindowClose){
        string previousRoot=RecoveryStore.TestRoot;
        int? previousLimit=RecoveryStore.TestMaxDraftCharacters;
        Exception previousError=RecoveryStore.LastError;
        MainWindow first=null,second=null;
        try{
            RecoveryStore.TestRoot=Path.Combine(outRoot,"r15-close-"+Guid.NewGuid().ToString("N"));
            first=OpenR15RecoveryWindow();second=OpenR15RecoveryWindow();
            first.SetMode(true);first.source.Document.Insert(0,"first unsaved");
            second.SetMode(true);second.source.Document.Insert(0,"second unsaved");
            if(singleWindowClose){
                RecoveryStore.TestMaxDraftCharacters="first unsaved".Length-1;
                first.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
                QueueWindowClose(first);ProcessWindowCloses();
                RecoveryStore.ReleaseTestOwner();
                bool prompted=!first.placementClosed&&!second.placementClosed&&first.queuedSaveChoices.Count==0
                    &&first.source.Document.Text=="first unsaved"&&RecoveryStore.ReadSessions().Count==0;
                Assert("r15.singleWindowCaptureFailureAsksToSave",prompted,"close cancelled and no session group written");
                if(!prompted)return;

                RecoveryStore.TestMaxDraftCharacters=null;
                first.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
                QueueWindowClose(first);ProcessWindowCloses();
                RecoveryStore.ReleaseTestOwner();
                var singleSession=RecoveryStore.ReadSessions();
                bool capturedSilently=first.placementClosed&&!second.placementClosed&&first.queuedSaveChoices.Count==1
                    &&second.source.Document.Text=="second unsaved"&&singleSession.Count==1&&!singleSession[0].Clean
                    &&RecoveryStore.Read(singleSession[0].File).Text=="first unsaved";
                Assert("r15.singleWindowCloseCapturesWithoutPrompt",capturedSilently,"session records="+singleSession.Count);
                return;
            }

            RecoveryStore.TestMaxDraftCharacters="first unsaved".Length;
            first.queuedSaveChoices.Enqueue(SaveChoice.Cancel);second.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
            QueueWindowClose(first);QueueWindowClose(second);ProcessWindowCloses();
            RecoveryStore.ReleaseTestOwner();
            bool rolledBack=!first.placementClosed&&!second.placementClosed&&first.queuedSaveChoices.Count==0
                &&RecoveryStore.ReadSessions().Count==0;
            Assert("r15.failedBatchCaptureFallsBackWithoutLeavingSession",rolledBack,"both windows must remain open when the fallback prompt is cancelled");
            if(!rolledBack)return;

            RecoveryStore.TestMaxDraftCharacters=null;
            first.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
            QueueWindowClose(first);QueueWindowClose(second);ProcessWindowCloses();
            RecoveryStore.ReleaseTestOwner();
            var sessions=RecoveryStore.ReadSessions();
            bool hasFirst=sessions.Exists(delegate(RecoveryRecord record){return !record.Clean&&RecoveryStore.Read(record.File).Text=="first unsaved";});
            bool hasSecond=sessions.Exists(delegate(RecoveryRecord record){return !record.Clean&&RecoveryStore.Read(record.File).Text=="second unsaved";});
            bool captured=first.placementClosed&&second.placementClosed&&sessions.Count==2&&sessions[0].SessionGroup!=sessions[1].SessionGroup
                &&first.queuedSaveChoices.Count==1&&second.queuedSaveChoices.Count==1&&hasFirst&&hasSecond;
            Assert("r15.allWindowCloseKeepsBothGroupsWithoutPrompt",captured,"session records="+sessions.Count);
        }finally{
            if(first!=null&&!first.placementClosed)SafeClose(first);
            if(second!=null&&!second.placementClosed)SafeClose(second);
            RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=previousRoot;
            RecoveryStore.TestMaxDraftCharacters=previousLimit;RecoveryStore.LastError=previousError;
        }
    }

    static void CaseR29SessionDisabled(string outRoot){
        string previousRoot=RecoveryStore.TestRoot,previousPrefs=TestPreferencesPath;
        bool oldAttempted=sessionRestoreAttempted,oldEnding=sessionEnding;string[] oldLaunch=pendingLaunchFiles;
        int? oldLimit=RecoveryStore.TestMaxDraftCharacters;Exception oldError=RecoveryStore.LastError;
        MainWindow first=null,second=null,launched=null;
        try{
            string dir=Path.Combine(outRoot,"r29-disabled-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            string settings=Path.Combine(dir,"settings.xml"),savedFile=Path.Combine(dir,"saved.md");
            File.WriteAllText(savedFile,"saved file",new UTF8Encoding(false));
            ViewPreferences.Save(settings,new ViewPreferences {ContinueSession=true}.Serialize());
            TestPreferencesPath=settings;RecoveryStore.TestRoot=Path.Combine(dir,"drafts");
            first=OpenR15RecoveryWindow();second=OpenR15RecoveryWindow();
            first.LoadFileCore(savedFile);first.CreateTab();first.SetMode(true);first.source.Document.Insert(0,"closed dirty draft");
            first.queuedSaveChoices.Enqueue(SaveChoice.Cancel);QueueWindowClose(first);ProcessWindowCloses();
            bool closed=first.placementClosed&&!second.placementClosed&&first.queuedSaveChoices.Count==1;
            string[] closedFiles=Directory.Exists(RecoveryStore.Root)?Directory.GetFiles(RecoveryStore.Root,"*.draft"):new string[0];
            second.SetMode(true);second.source.Document.Insert(0,"live window draft");
            sessionEnding=true;second.FlushForSessionEnd();
            string fallbackGroup=second.sessionEndGroup;
            var fallback=fallbackGroup==null?null:ReadR10Recovery(RecoveryStore.SessionId(fallbackGroup,second.sessionOrder,0));
            RecoveryStore.TestMaxDraftCharacters=0;
            ResetSessionEndState();
            RecoveryStore.TestMaxDraftCharacters=oldLimit;
            second.SetContinueSession(false);
            var drafts=RecoveryStore.List();
            bool preserved=drafts.Count==1&&RecoveryStore.Read(drafts[0].File).Text=="closed dirty draft";
            bool purged=closedFiles.Length==2&&Array.TrueForAll(closedFiles,delegate(string file){return !File.Exists(file);})&&
                File.ReadAllText(savedFile,new UTF8Encoding(false))=="saved file";
            Assert("r29.disabledSessionDoesNotRestoreClosedWindow",closed&&purged&&preserved,
                "closed="+closed+" purged="+purged+" listed in same process="+preserved);
            bool kept=fallback!=null&&second.cancelledSessionGroup==fallbackGroup&&File.Exists(fallback.File);
            bool liveOwned=second.CaptureRecoveryDraft(second.activeDocument,true)&&ReadR10Recovery(second.activeDocument.RecoveryId)!=null&&RecoveryStore.List().Count==1;
            second.DropCancelledSessionGroupIfDurable();
            Assert("r31.disabledSessionKeepsLiveFallbackUntilDurable",kept&&liveOwned&&second.cancelledSessionGroup==null&&!File.Exists(fallback.File),
                "group kept="+kept+" live draft hidden="+liveOwned);
            SafeClose(second);

            RecoveryStore.TestRoot=Path.Combine(dir,"startup-drafts");
            var stale=new RecoveryRecord {Name="saved.md",OriginalPath=savedFile,CodePage=65001,Newline="\n",Clean=true};
            var dirty=new RecoveryRecord {Name="startup.md",OriginalPath="",CodePage=65001,Newline="\n",Active=true};
            string startupGroup=NewSessionGroupId();
            bool seeded=RecoveryStore.WriteSession(startupGroup,1,0,stale,null,"")&&RecoveryStore.WriteSession(startupGroup,1,1,dirty,null,"startup dirty draft");
            RecoveryStore.ReleaseTestOwner();
            sessionRestoreAttempted=false;pendingLaunchFiles=null;
            launched=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700,Left=-20000,Top=-20000};
            launched.Show();LongLineBench.Idle();
            var restore=launched.RestoreSession();
            var startupDrafts=RecoveryStore.List();
            bool offered=startupDrafts.Count==1&&RecoveryStore.Read(startupDrafts[0].File).Text=="startup dirty draft";
            Assert("r31.disabledStartupOffersDirtySessionDraft",seeded&&second.placementClosed&&offered&&
                restore.Status==System.Threading.Tasks.TaskStatus.RanToCompletion&&!launched.continueSession&&launched.documents.Count==1&&launched.path==""&&launched.IsActiveTextEmpty&&
                Directory.GetFiles(RecoveryStore.Root,"*.draft").Length==1,
                "seeded="+seeded+" listed for recovery="+offered+" tabs="+launched.documents.Count);
        }finally{
            sessionEnding=oldEnding;RecoveryStore.TestMaxDraftCharacters=oldLimit;
            if(first!=null&&!first.placementClosed){first.continueSession=false;SafeClose(first);}
            if(second!=null&&!second.placementClosed){second.continueSession=false;SafeClose(second);}
            if(launched!=null){launched.continueSession=false;SafeClose(launched);}
            sessionRestoreAttempted=oldAttempted;pendingLaunchFiles=oldLaunch;
            RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=previousRoot;TestPreferencesPath=previousPrefs;RecoveryStore.LastError=oldError;
        }
    }

    static void CaseR15StartupMerge(string outRoot,bool openDuringRead){
        string previousRoot=RecoveryStore.TestRoot;
        bool oldAttempted=sessionRestoreAttempted;
        string[] oldLaunch=pendingLaunchFiles;
        MainWindow window=null;
        try{
            RecoveryStore.TestRoot=Path.Combine(outRoot,"r15-startup-"+Guid.NewGuid().ToString("N"));
            string original="",initial="typed before restore";
            if(openDuringRead){
                original=Path.Combine(outRoot,"r15-startup-open.md");initial="disk text opened during restore";
                File.WriteAllText(original,initial,new UTF8Encoding(false));
            }
            string group=NewSessionGroupId();
            var draft=new RecoveryRecord {Name="r15-startup-open.md",OriginalPath=original,Active=true,CodePage=65001,Newline="\n"};
            if(!RecoveryStore.WriteSession(group,1,0,draft,null,"restored unsaved draft"))throw new InvalidOperationException("probe: could not seed session draft",RecoveryStore.LastError);
            if(openDuringRead){
                var clean=new RecoveryRecord {Name=draft.Name,OriginalPath=original,Clean=true,CodePage=65001,Newline="\n"};
                if(!RecoveryStore.WriteSession(group,1,1,clean,null,""))throw new InvalidOperationException("probe: could not seed clean duplicate",RecoveryStore.LastError);
            }
            RecoveryStore.ReleaseTestOwner();
            window=OpenR15RecoveryWindow();
            var initialTab=window.activeDocument;
            if(!openDuringRead){window.SetMode(true);window.source.Document.Insert(0,initial);window.source.Select(3,0);}
            sessionRestoreAttempted=false;pendingLaunchFiles=null;
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task restore;
            window.BeginDocumentDialog();
            try{
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                restore=window.RestoreSession();
                if(openDuringRead)window.LoadFileCore(original);
                LongLineBench.Idle();
                Assert("r15.restoreWaitsForDocumentAction."+openDuringRead,!restore.IsCompleted&&window.documents.Count==1,"restore must not apply while the window is busy");
            }finally{
                System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
                window.EndDocumentDialog();
            }
            var watch=System.Diagnostics.Stopwatch.StartNew();
            while(!restore.IsCompleted&&watch.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            if(restore.IsCompleted)restore.GetAwaiter().GetResult();
            var restored=window.documents.Find(delegate(DocumentTab tab){return tab!=initialTab&&tab.Recovered;});
            bool keptDraft=restored!=null&&restored.Path==""&&String.Equals(restored.RecoveryOriginalPath??"",original,StringComparison.Ordinal)
                &&restored.Source!=null&&restored.Source.Document.Text=="restored unsaved draft"&&File.Exists(restored.RestoredSessionFile);
            bool keptActive=window.activeDocument==initialTab&&window.source.Document.Text==initial&&window.path==original
                &&(openDuringRead||window.source.CaretIndex==3);
            Assert("r15.startupMergesWithoutReplacingActiveTab."+openDuringRead,restore.IsCompleted&&window.documents.Count==2&&keptActive&&keptDraft,
                "completed="+restore.IsCompleted+" tabs="+window.documents.Count+" active="+keptActive+" draft="+keptDraft);
        }finally{
            SafeClose(window);sessionRestoreAttempted=oldAttempted;pendingLaunchFiles=oldLaunch;
            RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=previousRoot;
        }
    }

    static void CaseR15SaveModalWait(){
        var window=OpenR15RecoveryWindow();
        try{
            var completed=new System.Threading.Tasks.TaskCompletionSource<bool>();
            window.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{
                window.RunModalDialog(delegate{
                    var nested=new DispatcherFrame();
                    var answer=new DispatcherTimer(DispatcherPriority.Normal,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(600)};
                    answer.Tick+=delegate{answer.Stop();nested.Continue=false;};
                    answer.Start();try{Dispatcher.PushFrame(nested);}finally{answer.Stop();}
                });
                window.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{completed.TrySetResult(true);}));
            }));
            bool survived=window.WaitForSaveTask(completed.Task,250);
            Assert("r15.modalTimeExcludedFromSaveWait",survived,"a 600 ms modal answer must not exhaust a 250 ms save budget");

            var stalled=new System.Threading.Tasks.TaskCompletionSource<bool>();
            var fallback=new DispatcherTimer(DispatcherPriority.Normal,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(1500)};
            fallback.Tick+=delegate{fallback.Stop();stalled.TrySetResult(true);};
            fallback.Start();
            try{
                bool timedOut=window.RunDocumentDialog(delegate{return !window.WaitForSaveTask(stalled.Task,50);},false,false);
                Assert("r15.nonModalSaveStallStillTimesOut",timedOut&&!stalled.Task.IsCompleted,"broad document guard must not pause the watchdog");
            }finally{fallback.Stop();}
        }finally{SafeClose(window);}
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

    static void CaseR10DocumentActionGuard(string outRoot){
        string dir=Path.Combine(outRoot,"case-r10-action-guard-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        var previousPicker=MainWindow.SaveTargetPicker;
        var previousWriter=MainWindow.CutClipboardWriterHook;
        foreach(bool startEditing in new[]{true,false}){
            string label=startEditing?"r10.guard.edit":"r10.guard.read";
            string file=Path.Combine(dir,startEditing?"edit.md":"read.md"),target=file+".saved.md";
            const string body="alpha alpha\n";
            File.WriteAllText(file,body,utf8);
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);
                window.SetMode(true);
                if(startEditing){
                    window.ShowReplace();window.query.Text="alpha";window.replacement.Text="beta";
                    window.source.Select(0,5);
                    Assert(label+".replace-ready",window.ReplaceAllowed()&&window.replaceAllButton.IsEnabled,"replace is available before save");
                }else{
                    window.SetReadingImmersion(true);
                    Assert(label+".immersed-from-edit",window.readingImmersion&&!window.editing,"exit would normally restore editing");
                }
                var expectedTab=window.activeDocument;
                var version=window.source.Document.Version;
                int tabs=window.documents.Count,cutWrites=0;
                System.Threading.Tasks.Task<bool> startupReady=null;
                MainWindow.CutClipboardWriterHook=delegate{cutWrites++;return true;};
                MainWindow.SaveTargetPicker=delegate{
                    Assert(label+".save-pending",window.SaveAlreadyPending&&!window.documentOperationBusy,"guard must cover the pending command before the write lock");
                    window.ShowReplace();
                    if(startEditing){
                        Assert(label+".replace-disabled",!window.ReplaceAllowed()&&!window.replaceOneButton.IsEnabled&&!window.replaceAllButton.IsEnabled,"replace buttons must follow the pending state");
                        window.ReplaceAll();
                        window.source.Select(0,5);window.PrepareBodyMenu(0);
                        Assert(label+".body-cut-disabled",!window.bodyCut.IsEnabled,"selection exists but cut is disabled");
                        window.bodyCut.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                        foreach(var entry in window.shortcutMenus){
                            if(entry.Value=="edit.cut"&&!Object.ReferenceEquals(entry.Key,window.bodyCut))
                                entry.Key.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                        }
                        window.readingImmersionToggle.IsChecked=true;
                        window.SetReadingImmersion(true);
                        Assert(label+".immersion-entry-refused",!window.readingImmersion&&!window.readingImmersionToggle.IsChecked,"toggle resynced");
                    }else{
                        window.readingImmersionToggle.IsChecked=false;
                        window.SetReadingImmersion(false);
                        window.ReadingImmersionEscape();
                        Assert(label+".immersion-exit-refused",window.readingImmersion&&window.readingImmersionToggle.IsChecked,"toggle resynced");
                    }
                    var offer=window.OfferRecovery(false);
                    var restore=window.RestoreRecovery(null);
                    Assert(label+".recovery-refused",offer.Status==System.Threading.Tasks.TaskStatus.RanToCompletion&&restore.Status==System.Threading.Tasks.TaskStatus.RanToCompletion,"manual recovery must return before doing I/O");
                    if(!startEditing){
                        startupReady=window.WaitForStartupRecovery();
                        Assert(label+".startup-recovery-waits",!startupReady.IsCompleted,"startup recovery must defer instead of dropping the request");
                    }
                    Assert(label+".view-and-document-kept",window.editing==startEditing&&cutWrites==0&&window.documents.Count==tabs&&Object.ReferenceEquals(expectedTab,window.activeDocument)&&Object.ReferenceEquals(version,window.source.Document.Version),"mode, document and clipboard remain unchanged");
                    return target;
                };
                Assert(label+".saved",window.Save(true)&&File.ReadAllText(target,utf8)==body&&!window.HasUnsavedChanges,"save completes with the original text and clean baseline");
                if(startEditing)Assert(label+".replace-reenabled",window.ReplaceAllowed()&&window.replaceAllButton.IsEnabled,"replace unlocks when the save finishes");
                if(startupReady!=null){
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    while(!startupReady.IsCompleted&&watch.ElapsedMilliseconds<5000)LongLineBench.Idle();
                    Assert(label+".startup-recovery-resumes",startupReady.IsCompleted&&startupReady.GetAwaiter().GetResult(),"startup recovery resumes after the save");
                }
            }finally{
                MainWindow.SaveTargetPicker=previousPicker;
                MainWindow.CutClipboardWriterHook=previousWriter;
                if(window!=null&&window.readingImmersion)window.SetReadingImmersion(false);
                SafeClose(window);
            }
        }
    }

    static void CaseR8SaveSnapshot(string outRoot,bool crossFolder=false){
        string dir=Path.Combine(outRoot,crossFolder?"case-r9-save-folder-history":"case-r8-save-snapshot");
        string targetFolder=crossFolder?Path.Combine(dir,"new-base"):dir;
        Directory.CreateDirectory(targetFolder);
        string file=Path.Combine(dir,"source.md"),target=Path.Combine(targetFolder,"target.md");
        var utf8=new UTF8Encoding(false);
        const string oldLink="![old](relative.png)\n";
        File.WriteAllText(file,(crossFolder?oldLink:"")+"original\n",utf8);File.WriteAllText(target,"old target\n",utf8);
        string label=crossFolder?"r9.folder-history":"r8.snapshot";
        MainWindow window=null,other=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            other=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Left=-20000,Top=-20000};other.Show();
            if(crossFolder){window.source.Document.Remove(0,oldLink.Length);Assert(label+".old-history-present",window.History.CanUndo,"the deleted relative link should be undoable before Save As");}
            else window.source.Document.Insert(0,"before ");
            string snapshot=window.source.Document.Text;
            bool typed=false,saveBlocked=false,openBlocked=false,oldDiskDuringWait=false;
            Exception inputError=null;
            MainWindow.SaveTargetPicker=delegate{return target;};
            using(var inputDone=new System.Threading.ManualResetEventSlim(false)){
                MainWindow.AtomicWriteObserver=delegate(string phase){
                    if(phase!="durable-temp")return;
                    if(window.Dispatcher.CheckAccess())throw new InvalidOperationException("Save write ran on the dispatcher");
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                        try{
                            oldDiskDuringWait=File.ReadAllText(target,utf8)=="old target\n";
                            try{other.SaveToPath(target,utf8,false);}catch(SaveTargetInUseException){saveBlocked=true;}
                            other.LoadFile(target);openBlocked=!other.ContainsFile(target);
                            window.source.Select(0,0);
                            window.source.TextArea.PerformTextInput("after ");
                            typed=!window.source.IsReadOnly&&window.source.Document.Text=="after "+snapshot;
                        }catch(Exception error){inputError=error;}
                        finally{inputDone.Set();}
                    }));
                    if(!inputDone.Wait(5000))throw new TimeoutException("Dispatcher did not service input during the save write");
                };
                Assert(label+".save-succeeds",window.Save(true),"Save As did not complete");
            }
            MainWindow.AtomicWriteObserver=null;
            Assert(label+".input-during-write",typed&&oldDiskDuringWait,inputError==null?"editable with old target still on disk":inputError.Message);
            Assert(label+".target-reserved",saveBlocked&&openBlocked&&!other.ContainsFile(target),"other window cannot save or open the target");
            Assert(label+".new-input-stays-dirty",window.HasUnsavedChanges&&window.Title.StartsWith("* ")&&window.source.Document.Text=="after "+snapshot&&File.ReadAllText(target,utf8)==snapshot,"disk and editor diverge at the captured version");
            if(crossFolder){
                bool cleared=!window.History.CanUndo&&!window.History.CanRedo;
                window.Undo();
                Assert(label+".undo-cannot-restore-old-base-link",cleared&&window.source.Document.Text=="after "+snapshot&&window.HasUnsavedChanges,"undo must not restore the deleted relative link or remove the newer text");
                return;
            }
            window.Undo();
            Assert("r8.snapshot.undo-returns-to-saved-version",!window.HasConfirmedUnsavedChanges()&&window.source.Document.Text==snapshot,"undo removes only the input made during save");
            window.Redo();
            Assert("r8.snapshot.redo-restores-new-input",window.HasUnsavedChanges&&window.source.Document.Text=="after "+snapshot,"redo restores the newer input");
        }finally{MainWindow.AtomicWriteObserver=null;MainWindow.SaveTargetPicker=null;SafeClose(other);SafeClose(window);}
    }

    static void CaseR9FormatHistoryDuringSave(string outRoot){
        string dir=Path.Combine(outRoot,"case-r9-format-history-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        foreach(bool modeStep in new[]{true,false})foreach(bool redo in new[]{false,true}){
            string label="r9.format-history."+(modeStep?"mode":"newline")+(redo?".redo":".undo");
            string file=Path.Combine(dir,(modeStep?"mode":"newline")+(redo?"-redo.md":"-undo.md"));
            string target=modeStep&&!redo?Path.ChangeExtension(file,".txt"):file;
            File.WriteAllText(file,modeStep?"# Heading":"One line",utf8);
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);
                if(modeStep)window.ToggleTextModeNow();else window.ToggleDocumentNewline();
                LongLineBench.Idle();
                if(redo){window.Undo();LongLineBench.Idle();}
                var document=window.source.Document;
                var version=document.Version;
                string snapshot=document.Text,newline=window.documentNewline;
                bool plain=window.PlainText;
                int undoDepth=window.History.UndoDepth,redoDepth=window.History.RedoDepth;
                Assert(label+".setup",(redo?redoDepth:undoDepth)>0&&plain==(modeStep&&!redo)&&newline==(!modeStep&&!redo?"\r\n":"\n"),"expected a mode or single-line newline step at the top of history");
                bool held=false,unchanged=false;
                Exception inputError=null;
                MainWindow.SaveTargetPicker=delegate{return target;};
                using(var inputDone=new System.Threading.ManualResetEventSlim(false)){
                    MainWindow.AtomicWriteObserver=delegate(string phase){
                        if(phase!="durable-temp")return;
                        if(window.Dispatcher.CheckAccess())throw new InvalidOperationException("Save write ran on the dispatcher");
                        window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                            try{
                                held=window.SaveAlreadyPending&&!window.documentOperationBusy;
                                if(redo)window.Redo();else window.Undo();
                                unchanged=window.PlainText==plain&&window.documentNewline==newline&&Object.ReferenceEquals(version,document.Version)
                                    &&window.History.UndoDepth==undoDepth&&window.History.RedoDepth==redoDepth;
                            }catch(Exception error){inputError=error;}
                            finally{inputDone.Set();}
                        }));
                        if(!inputDone.Wait(5000))throw new TimeoutException("Dispatcher did not service history during the save write");
                    };
                    Assert(label+".saved",window.Save(false),"save did not complete");
                }
                MainWindow.AtomicWriteObserver=null;
                Assert(label+".blocked",held&&unchanged&&inputError==null,inputError==null?"only the pending save should block this history step":inputError.Message);
                Assert(label+".committed",window.PlainText==plain&&window.documentNewline==newline&&window.source.Document.Text==snapshot
                    &&window.savedTextMode==plain&&window.savedNewline==newline&&window.History.SavePointMatch()==true
                    &&!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&File.ReadAllText(target,utf8)==snapshot,"baseline, editor and disk must agree with the snapshot");
                if(redo)window.Redo();else window.Undo();
                LongLineBench.Idle();
                Assert(label+".available-after-save",window.PlainText==(modeStep?!plain:plain)&&window.documentNewline==(modeStep?newline:redo?"\r\n":"\n")
                    &&window.HasUnsavedChanges&&window.Title.StartsWith("* "),"the same step should now apply and make the editor dirty");
                if(redo)window.Undo();else window.Redo();
                LongLineBench.Idle();
                Assert(label+".back-to-baseline",window.PlainText==plain&&window.documentNewline==newline&&window.source.Document.Text==snapshot
                    &&window.History.SavePointMatch()==true&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* "),"the reverse step should return to the committed state");
            }finally{MainWindow.AtomicWriteObserver=null;MainWindow.SaveTargetPicker=null;SafeClose(window);}
        }
    }

    static void CaseR8SaveInterruption(string outRoot){
        string file=Path.Combine(outRoot,"r8-save-interruption.md");
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(file,"original\n",utf8);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            window.source.Document.Insert(0,"LOCAL ");
            File.WriteAllText(file,"external\n",utf8);
            File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddSeconds(10));
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){return false;};
            bool declined=window.Save(false);
            Assert("r8.save-declined-is-user-cancel",!declined&&window.LastSaveCancelled,"cancelled="+window.LastSaveCancelled);
            int overwritePrompts=0;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){
                if(kind=="overwrite"){overwritePrompts++;window.source.Document.Insert(0,"LATE ");}
                return true;
            };
            bool wrote=window.Save(false);
            Assert("r8.stale-save-is-not-interrupted",overwritePrompts==1,"prompts="+overwritePrompts);
            AssertCaptureSaved("r8.stale-save",window,wrote,file,"LOCAL original\n","LATE LOCAL original\n");
        }finally{MainWindow.ExternalChangeDialog=null;SafeClose(window);}
    }

    static void CaseR8ReopenConfirmSave(string outRoot,bool saveAs=false){
        string file=Path.Combine(outRoot,"r8-reopen-confirm-save.txt");
        string target=saveAs?Path.Combine(outRoot,"r8-reopen-other.txt"):file;
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(file,"original\n",utf8);
        MainWindow window=null;
        DispatcherTimer timeout=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);window.ToggleTextModeNow();
            if(!saveAs){
                string before=window.source.Document.Text;
                window.source.Select(0,3);
                window.PasteCapturedNow(new PasteSnapshot {Markdown="***",MarkdownKind=MarkdownClipboard.PayloadKind.BlockMarkdown,Value="***"},true);
                Assert("plain.empty-keeps-selection",window.source.Document.Text==before&&window.source.SelectionLength==3,"selection="+window.source.SelectionLength);
                window.source.Select(0,0);
            }
            window.source.Document.Insert(0,BuildLargeText(270000,"\n"));
            bool requiresConversion=window.FormatChangeNeedsAsync(file,true);
            var tab=window.activeDocument;
            window.queuedSaveChoices.Enqueue(MainWindow.SaveChoice.Save);
            int picks=0;MainWindow.SaveTargetPicker=delegate{picks++;return target;};
            bool expired=false;
            timeout=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(15)};
            timeout.Tick+=delegate{expired=true;timeout.Stop();window.CancelFileOpen();};
            timeout.Start();
            window.EnqueueFileOperation(new MainWindow.FileOperation {Name=file,Reopen=true,CodePage=65001,ForceTab=saveAs,ForceEditing=saveAs});
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(window.fileOpenRunning&&wait.ElapsedMilliseconds<16000)LongLineBench.Idle();
            Assert("r8.reopen-confirmed-large-save-completes",requiresConversion&&picks==1&&!expired&&!window.fileOpenRunning&&window.LastFileOpenError==null,"conversion="+requiresConversion+" picker="+picks+" timeout="+expired+" openError="+window.LastFileOpenError);
            if(saveAs){
                bool newTab=window.activeDocument!=tab;
                bool savedHeading=File.Exists(target)&&File.ReadAllText(target,utf8).StartsWith("Heading 0",StringComparison.Ordinal);
                string reopened=window.source.Document.Text;
                var overlay=window.fileOpenOverlay.Visibility;
                Assert("r8.reopen-save-as-unlocks",newTab&&SameFullPath(window.path,file)&&SameFullPath(tab.Path,target)
                    &&savedHeading&&reopened=="original\n"&&window.editing&&!window.documentOperationBusy&&!window.source.IsReadOnly&&overlay==Visibility.Collapsed,
                    "newTab="+newTab+" path="+window.path+" savedTabPath="+tab.Path+" savedHeading="+savedHeading
                    +" reopenedLength="+reopened.Length+" prefix="+reopened.Substring(0,Math.Min(16,reopened.Length)).Replace("\r","\\r").Replace("\n","\\n")
                    +" editing="+window.editing+" busy="+window.documentOperationBusy+" readOnly="+window.source.IsReadOnly+" overlay="+overlay);
            }else Assert("r8.reopen-confirmed-save-reloads-committed-file",window.activeDocument==tab&&window.PlainText&&window.explicitCodePage==65001&&!window.source.IsReadOnly&&!window.HasUnsavedChanges&&File.ReadAllText(file,utf8)==window.source.Document.Text&&window.source.Document.Text.StartsWith("Heading 0",StringComparison.Ordinal),"same tab, saved TXT, requested encoding and unlocked editor");
        }finally{if(timeout!=null)timeout.Stop();MainWindow.SaveTargetPicker=null;SafeClose(window);}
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

    static void CaseR10ConversionRecovery(string outRoot){
        string dir=Path.Combine(outRoot,"case-r10-conversion-recovery-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"source.md"),target=Path.Combine(dir,"target.txt");
        var utf8=new UTF8Encoding(false);string original=BuildLargeText(270000,"\r\n"),edited="**Unsaved**\r\n"+original;
        File.WriteAllText(file,original,utf8);
        bool oldEnding=sessionEnding;
        MainWindow window=null;
        try{
            RecoveryStore.TestRoot=Path.Combine(Path.GetTempPath(),"mdr"+Guid.NewGuid().ToString("N").Substring(0,8));
            window=OpenLargeWindow(file);window.recoveryTimer.Stop();window.SetMode(true);
            window.source.Document.Insert(0,"**Unsaved**\r\n");
            var tab=window.activeDocument;
            bool held=false,periodic=false,shutdownDraft=false,shutdownSession=false;string observed="",observerError="";
            AtomicWriteObserver=delegate(string phase){
                observed+=phase+",";
                if(phase!="before-move")return;
                window.Dispatcher.Invoke(new Action(delegate{
                  try{
                    held=window.PlainText&&window.source.Document.Text!=edited&&!File.Exists(target);
                    bool durable=window.CaptureRecoveryDraft(tab,true);
                    var periodicRecord=ReadR10Recovery(tab.RecoveryId);
                    if(periodicRecord==null)observerError+=" periodicRecord=null durable="+durable+" lastError="+RecoveryStore.LastError+" held="+(window.RecoverySnapshotUntilSaveCommit(tab)!=null)+" id="+tab.RecoveryId;else observerError+=" clean="+periodicRecord.Clean+" path="+(periodicRecord.OriginalPath==file)+" plain="+periodicRecord.PlainText+" nl="+(periodicRecord.Newline=="\r\n")+" textLen="+(periodicRecord.Text==null?-1:periodicRecord.Text.Length)+"/"+edited.Length+" crlf="+(periodicRecord.Text!=null&&periodicRecord.Text.IndexOf("\r\n",StringComparison.Ordinal)>=0)+" startsUnsaved="+(periodicRecord.Text!=null&&periodicRecord.Text.StartsWith("**Unsaved**",StringComparison.Ordinal));
                    periodic=durable&&MatchesR10Recovery(periodicRecord,file,false,edited);
                    shutdownDraft=window.FlushRecoveryDraftsForSessionEnd()&&MatchesR10Recovery(ReadR10Recovery(tab.RecoveryId),file,false,edited);
                    sessionEnding=true;window.continueSession=true;
                    try{window.FlushForSessionEnd();}finally{sessionEnding=oldEnding;}
                    string group=window.sessionEndGroup;
                    shutdownSession=group!=null&&MatchesR10Recovery(ReadR10Recovery(RecoveryStore.SessionId(group,window.sessionOrder,0)),file,false,edited);
                  }catch(Exception ex){observerError=ex.GetType().Name+": "+ex.Message;}
                }));
            };
            bool saved=false;string saveError="";
            try{saved=window.SaveToPath(target,utf8,true);}catch(Exception ex){saveError=ex.GetType().Name+": "+ex.Message;}
            Assert("r10.conversion.recovery-while-staged",held&&periodic&&shutdownDraft&&shutdownSession,
                "saved="+saved+" saveError="+saveError+" phases="+observed+" observerError="+observerError+" converted buffer="+held+" periodic="+periodic+" shutdown draft="+shutdownDraft+" shutdown session="+shutdownSession);
            window.source.Document.Insert(0,"after commit ");
            bool live=window.CaptureRecoveryDraft(tab,true)&&MatchesR10Recovery(ReadR10Recovery(tab.RecoveryId),target,true,window.source.Document.Text);
            Assert("r10.conversion.recovery-after-commit",saved&&live,"recovery must switch to the live TXT document once committed");
        }finally{
            AtomicWriteObserver=null;sessionEnding=oldEnding;
            if(window!=null){RecoveryStore.DropOwnGroup(window.sessionEndGroup);window.sessionEndGroup=null;window.sessionEndFlushed=false;window.continueSession=false;}
            SafeClose(window);RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=null;
        }
    }

    static RecoveryRecord ReadR10Recovery(string id){
        if(!Directory.Exists(RecoveryStore.Root))return null;
        string[] files=Directory.GetFiles(RecoveryStore.Root,"*-"+id+".draft");
        return files.Length==1?RecoveryStore.Read(files[0]):null;
    }
    static bool MatchesR10Recovery(RecoveryRecord record,string path,bool plain,string text){
        return record!=null&&!record.Clean&&record.OriginalPath==path&&record.PlainText==plain&&record.Newline=="\r\n"&&record.Text==text;
    }

    static void CaseR10ConversionCancel(string outRoot){
        string dir=Path.Combine(outRoot,"case-r10-conversion-cancel-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"source.md"),target=Path.Combine(dir,"target.txt");
        var utf8=new UTF8Encoding(false);string original=BuildLargeText(270000,"\n");
        File.WriteAllText(file,original,utf8);
        var delayed=new System.Threading.Tasks.TaskCompletionSource<ModeConversionResult>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        System.Threading.Tasks.Task<ModeConversionResult> computed=null;
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            window.SaveConversionWorkProbe=delegate(System.Threading.Tasks.Task<ModeConversionResult> work){computed=work;return delayed.Task;};
            var save=window.SaveToPathAsync(target,utf8,true);
            bool ready=LongLineWindowProbe.WaitUntil(delegate{return computed!=null&&computed.IsCompleted;},10000);
            if(!ready){Assert("r10.conversion.cancel-ready",false,"conversion did not reach the held result");return;}
            var converted=computed.GetAwaiter().GetResult();
            bool locked=window.documentOperationBusy&&window.saveRewriteLocked&&window.source.IsReadOnly&&!save.IsCompleted;
            window.CancelFileOpen();
            bool unlocked=!window.documentOperationBusy&&!window.saveRewriteLocked&&!window.source.IsReadOnly&&
                window.fileOpenOverlay.Visibility==Visibility.Collapsed&&window.editing&&!window.PlainText&&window.source.Document.Text==original;
            Assert("r10.conversion.cancel-unlocks-synchronously",locked&&unlocked,"cancel must restore editability before the held result is released");
            bool finished=LongLineWindowProbe.WaitUntil(delegate{return save.IsCompleted;},5000);
            window.source.Document.Insert(0,"after cancel ");
            delayed.TrySetResult(converted);
            LongLineBench.Idle();
            Assert("r10.conversion.cancel-ignores-late-result",finished&&!save.GetAwaiter().GetResult()&&converted.After!=original&&
                !window.PlainText&&window.path==file&&!window.source.IsReadOnly&&window.source.Document.Text=="after cancel "+original&&!File.Exists(target),
                "cancelled save must finish without consuming the result or changing the document or target");
        }finally{
            if(window!=null){window.CancelFileOpen();window.SaveConversionWorkProbe=null;}
            delayed.TrySetCanceled();SafeClose(window);
        }
    }

    static void CaseR9SaveDestinationConsent(string outRoot){
        string dir=Path.Combine(outRoot,"case-r9-save-consent");Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"source.md");var utf8=new UTF8Encoding(false);
        File.WriteAllText(file,"# Local\n",utf8);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            foreach(string extension in new[]{"md","html"}){
                string target=Path.Combine(dir,"target."+extension);
                File.WriteAllText(target,"before approval\n",utf8);
                string expected=FileVersion.Read(target);
                bool captured=false;
                MainWindow.ConflictAnswer=MessageBoxResult.No;
                MainWindow.ConflictPrompts=0;
                MainWindow.SaveTargetPicker=delegate{return target;};
                MainWindow.SaveDestinationConsent=delegate(DiskFile.Target observed,string version){
                    captured=observed.Exists&&DiskFile.SamePath(observed.Name,target)&&version==expected;
                    File.WriteAllText(target,"changed during approval\n",utf8);
                    return true;
                };
                bool saved=window.Save(true);
                Assert("r9.consent."+extension,captured&&!saved&&window.LastSaveReported&&MainWindow.ConflictPrompts==1&&File.ReadAllText(target,utf8)=="changed during approval\n"&&window.path==file,
                    "consent must identify the pre-prompt target; the later version must survive");
            }
        }finally{
            MainWindow.SaveDestinationConsent=null;MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;MainWindow.ConflictPrompts=0;
            SafeClose(window);
        }
    }

    static void CaseR9SaveStaleImagePlan(string outRoot){
        string dir=Path.Combine(outRoot,"case-r9-image-stage-"+Guid.NewGuid().ToString("N")),temp=Path.Combine(dir,"temp");
        Directory.CreateDirectory(temp);
        string original=Path.Combine(dir,"source.md"),target=Path.Combine(dir,"target.md"),image=Path.Combine(temp,"staged.png");
        string body="![staged]("+MarkdownCommands.ImageReference("",image)+")\n";
        WriteTestPng(image);File.WriteAllText(original,body,new UTF8Encoding(false));
        var prior=System.Threading.SynchronizationContext.Current;
        MainWindow window=null;
        try{
            MainWindow.ImageTempFolderOverride=temp;
            window=OpenLargeWindow(original);window.SetMode(true);
            string assetFolder=Path.Combine(dir,"target");
            bool staged=false,saved;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            using(var reservation=window.ReserveSaveTarget(DiskFile.Resolve(target))){
                saved=window.WaitForSaveTask(window.SaveReservedDocumentAsync(reservation,new UTF8Encoding(false),true,null,null,null,null,window.CaptureForSave(),delegate{
                    staged=window.Dispatcher.CheckAccess()&&SaveTargetReservation.Matches(target,reservation.Target)&&File.Exists(Path.Combine(assetFolder,"staged.png"));
                    window.source.Document.Insert(0,"new edit\n");
                    return true;
                }));
            }
            Assert("r9.images.stale-plan",staged&&!saved&&!File.Exists(target)&&!Directory.Exists(assetFolder)&&File.Exists(image)&&window.source.Document.Text=="new edit\n"+body,
                "stale staging must leave the source image and edited links intact, and roll back its own copies");
        }finally{
            System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
            MainWindow.ImageTempFolderOverride=null;
            SafeClose(window);
        }
    }

    static void AssertCaptureSaved(string label,MainWindow window,bool saved,string target,string captured,string live){
        string disk=File.ReadAllText(target,new UTF8Encoding(false));
        Assert(label+".writes-captured-text",saved&&!window.LastSaveCancelled&&window.LastSaveFailure==null&&disk==captured,
            "saved="+saved+" cancelled="+window.LastSaveCancelled+" failure="+window.LastSaveFailure+" lengths="+disk.Length+"/"+captured.Length);
        Assert(label+".later-edit-stays-dirty",window.source.Document.Text==live&&window.HasConfirmedUnsavedChanges()&&window.Title.StartsWith("* "),
            "text="+(window.source.Document.Text==live)+" dirty="+window.HasUnsavedChanges+" title="+window.Title);
        window.Undo();LongLineBench.Idle();
        Assert(label+".undo-returns-clean",window.source.Document.Text==captured&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* "),
            "text="+(window.source.Document.Text==captured)+" dirty="+window.HasUnsavedChanges+" title="+window.Title);
    }

    static void CaseSaveWhileTyping(string outRoot){
        string dir=Path.Combine(outRoot,"case-save-typing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"source.md"),target=Path.Combine(dir,"target.md"),page=Path.Combine(dir,"page.html");
        string largeFile=Path.Combine(dir,"large.md"),largeTarget=Path.Combine(dir,"large-target.md");
        string mixedFile=Path.Combine(dir,"mixed.md"),mixedTarget=Path.Combine(dir,"mixed-target.md");
        var utf8=new UTF8Encoding(false);
        byte[] raw=utf8.GetBytes("one\r\ntwo\nthree\r\n");
        File.WriteAllText(file,"body\n",utf8);File.WriteAllText(target,"old target\n",utf8);
        File.WriteAllText(largeFile,BuildLargeText(SavedBaseline.LargeThresholdChars+1024,"\n"),utf8);
        File.WriteAllBytes(mixedFile,raw);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            window.source.Select(0,0);window.source.TextArea.PerformTextInput("A");LongLineBench.Idle();
            string captured=window.source.Document.Text;
            MainWindow.SaveTargetPicker=delegate{return target;};
            MainWindow.SaveDestinationConsent=delegate{window.source.TextArea.PerformTextInput("B");return true;};
            bool saved=window.Save(true);
            MainWindow.SaveDestinationConsent=null;
            AssertCaptureSaved("save-typing.consent",window,saved,target,captured,"AB"+captured.Substring(1));

            MainWindow.SaveTargetPicker=delegate{window.source.Document.Insert(0,"LATER ");return page;};
            bool exported=window.Save(true);
            string html=File.Exists(page)?File.ReadAllText(page,utf8):"";
            Assert("save-typing.html-export-reads-current-text",!exported&&window.LastSaveCancelled&&!window.LastSaveReported&&html.Contains("LATER Abody")
                &&window.path==target&&window.HasUnsavedChanges&&File.ReadAllText(target,utf8)==captured,"result="+exported+" html="+html.Length+" dirty="+window.HasUnsavedChanges);
            SafeClose(window);window=null;

            window=OpenLargeWindow(largeFile);window.SetMode(true);
            window.source.Document.Insert(0,"X");LongLineBench.Idle();
            captured=window.source.Document.Text;
            MainWindow.SaveTargetPicker=delegate{window.source.Document.Replace(0,1,"Y");return largeTarget;};
            saved=window.Save(true);
            Assert("save-typing.large.baseline-is-captured-text",window.savedBaseline!=null&&window.savedBaseline.Snapshot.GetText(0,1)=="X","baseline="+(window.savedBaseline!=null));
            AssertCaptureSaved("save-typing.large",window,saved,largeTarget,captured,"Y"+captured.Substring(1));
            SafeClose(window);window=null;

            window=OpenLargeWindow(mixedFile);window.SetMode(true);
            captured=window.source.Document.Text;
            bool kept=window.documentOriginalBytes!=null&&!window.HasUnsavedChanges;
            MainWindow.SaveTargetPicker=delegate{window.source.Document.Insert(0,"Z");return mixedTarget;};
            saved=window.Save(true);
            Assert("save-typing.mixed-newlines-keep-bytes",kept&&saved&&BytesEqual(raw,File.ReadAllBytes(mixedTarget))&&window.source.Document.Text=="Z"+captured&&window.HasConfirmedUnsavedChanges(),
                "kept="+kept+" saved="+saved+" dirty="+window.HasUnsavedChanges);
            window.Undo();LongLineBench.Idle();
            bool clean=!window.HasUnsavedChanges&&window.source.Document.Text==captured;
            saved=window.Save(false);
            Assert("save-typing.mixed-newlines-clean-again",clean&&saved&&BytesEqual(raw,File.ReadAllBytes(mixedTarget)),"clean="+clean+" saved="+saved);
        }finally{MainWindow.SaveTargetPicker=null;MainWindow.SaveDestinationConsent=null;SafeClose(window);}
    }

    static void CaseSaveWhileTypingRewrites(string outRoot){
        string dir=Path.Combine(outRoot,"case-save-rewrites-"+Guid.NewGuid().ToString("N")),temp=Path.Combine(dir,"temp");
        Directory.CreateDirectory(temp);
        string image=Path.Combine(temp,"staged.png"),staged=MarkdownCommands.ImageReference("",image),body="![staged]("+staged+")\n";
        WriteTestPng(image);
        var utf8=new UTF8Encoding(false);
        var prior=System.Threading.SynchronizationContext.Current;
        MainWindow window=null;
        try{
            MainWindow.ImageTempFolderOverride=temp;
            foreach(bool remove in new[]{false,true}){
                string name=remove?"remove":"insert",label="save-typing.picture-"+name;
                string file=Path.Combine(dir,name+".md"),target=Path.Combine(dir,name+"-target.md"),assets=Path.Combine(dir,name+"-target");
                string live=remove?"no picture\n":"new edit\n"+body;
                File.WriteAllText(file,body,utf8);
                window=OpenLargeWindow(file);window.SetMode(true);
                MainWindow.SaveTargetPicker=delegate{
                    if(remove)window.source.Document.Replace(0,window.source.Document.TextLength,live);
                    else window.source.Document.Insert(0,"new edit\n");
                    return target;
                };
                bool saved=window.Save(true);
                Assert(label+"-interrupts",!saved&&window.LastSaveReported&&!window.LastSaveCancelled&&!File.Exists(target)&&!Directory.Exists(assets)&&File.Exists(image)
                    &&window.path==file&&window.source.Document.Text==live&&window.HasUnsavedChanges,
                    "saved="+saved+" reported="+window.LastSaveReported+" target="+File.Exists(target)+" text="+(window.source.Document.Text==live));
                MainWindow.SaveTargetPicker=delegate{return target;};
                saved=window.Save(true);
                string disk=File.Exists(target)?File.ReadAllText(target,utf8):"";
                Assert(label+"-next-save-completes",saved&&disk==window.source.Document.Text&&disk.IndexOf(staged,StringComparison.Ordinal)<0
                    &&File.Exists(Path.Combine(assets,"staged.png"))!=remove&&!window.HasUnsavedChanges,"saved="+saved+" disk="+disk);
                SafeClose(window);window=null;
            }

            string oldFolder=Path.Combine(dir,"from"),newFolder=Path.Combine(dir,"to");
            string origin=Path.Combine(oldFolder,"doc.md"),moved=Path.Combine(newFolder,"doc.md"),picture=Path.Combine(oldFolder,"doc","p.png");
            Directory.CreateDirectory(Path.Combine(oldFolder,"doc"));Directory.CreateDirectory(newFolder);
            WriteTestPng(picture);
            string linked="![p]("+MarkdownCommands.ImageReference(origin,picture)+")\n";
            File.WriteAllText(origin,linked,utf8);
            window=OpenLargeWindow(origin);window.SetMode(true);
            bool copied;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
            using(var reservation=window.ReserveSaveTarget(DiskFile.Resolve(moved))){
                copied=window.WaitForSaveTask(window.SaveReservedDocumentAsync(reservation,utf8,true,null,null,null,null,window.CaptureForSave(),delegate{
                    window.source.Document.Insert(0,"new edit\n");
                    return true;
                }));
            }
            System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
            Assert("save-typing.picture-copy-without-rewrite",copied&&File.Exists(moved)&&File.ReadAllText(moved,utf8)==linked&&File.Exists(Path.Combine(newFolder,"doc","p.png"))
                &&window.path==moved&&window.source.Document.Text=="new edit\n"+linked&&window.HasConfirmedUnsavedChanges(),
                "saved="+copied+" path="+window.path+" dirty="+window.HasUnsavedChanges);
            SafeClose(window);window=null;

            foreach(bool composing in new[]{false,true}){
                string label="save-typing.picture-copy-"+(composing?"composing":"typed"),folder=Path.Combine(dir,composing?"to-composing":"to-typed");
                string copy=Path.Combine(folder,"doc.md"),live=composing?linked:"new edit\n"+linked;
                Directory.CreateDirectory(folder);
                window=OpenLargeWindow(origin);window.SetMode(true);
                MainWindow.SaveTargetPicker=delegate{
                    if(composing)window.source.SimulateImeComposition();else window.source.Document.Insert(0,"new edit\n");
                    return copy;
                };
                bool saved=window.Save(true);
                Assert(label+"-completes",saved&&window.path==copy&&File.Exists(copy)&&File.ReadAllText(copy,utf8)==linked&&File.Exists(Path.Combine(folder,"doc","p.png"))
                    &&window.source.Document.Text==live&&window.source.ImeBusy==composing&&!window.source.IsReadOnly,
                    "saved="+saved+" path="+window.path+" busy="+window.source.ImeBusy+" text="+(window.source.Document.Text==live));
                window.source.ResetCompositionSimulation();
                SafeClose(window);window=null;
            }

            foreach(bool large in new[]{false,true}){
                string label="save-typing.format-change-"+(large?"large":"small");
                string file=Path.Combine(dir,large?"format-large.md":"format-small.md"),target=Path.ChangeExtension(file,".txt");
                string original=large?BuildLargeText(270000,"\n"):"# Heading\n";
                File.WriteAllText(file,original,utf8);
                window=OpenLargeWindow(file);window.SetMode(true);
                MainWindow.SaveTargetPicker=delegate{window.source.Document.Insert(0,"new edit\n");return target;};
                bool saved=window.Save(true);
                Assert(label+"-interrupts",!saved&&window.LastSaveReported&&!window.LastSaveCancelled&&!File.Exists(target)&&!window.PlainText&&window.path==file
                    &&window.source.Document.Text=="new edit\n"+original&&window.HasUnsavedChanges&&!window.documentOperationBusy&&!window.source.IsReadOnly,
                    "saved="+saved+" plain="+window.PlainText+" target="+File.Exists(target)+" busy="+window.documentOperationBusy);
                SafeClose(window);window=null;
            }

            foreach(string kind in new[]{"picture","format-small","format-large","plain"}){
                string label="save-composing."+kind,file=Path.Combine(dir,"composing-"+kind+".md"),target=Path.Combine(dir,"composing-"+kind+"-target"+(kind.StartsWith("format",StringComparison.Ordinal)?".txt":".md"));
                string original=kind=="picture"?body:kind=="format-large"?BuildLargeText(270000,"\n"):"# Heading\n";
                File.WriteAllText(file,original,utf8);
                window=OpenLargeWindow(file);window.SetMode(true);
                MainWindow.SaveTargetPicker=delegate{window.source.SimulateImeComposition();return target;};
                bool saved=window.Save(true);
                bool untouched=window.source.ImeBusy&&!window.source.IsReadOnly&&!window.documentOperationBusy&&!window.PlainText&&window.source.Document.Text==original;
                if(kind=="plain")Assert(label+"-completes",saved&&untouched&&window.path==target&&File.ReadAllText(target,utf8)==original,"saved="+saved+" untouched="+untouched+" path="+window.path);
                else Assert(label+"-interrupts",!saved&&untouched&&window.LastSaveReported&&!window.LastSaveCancelled&&!File.Exists(target)&&window.path==file,
                    "saved="+saved+" untouched="+untouched+" reported="+window.LastSaveReported+" target="+File.Exists(target)+" path="+window.path);
                window.source.ResetCompositionSimulation();
                SafeClose(window);window=null;
            }
        }finally{
            System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
            MainWindow.SaveTargetPicker=null;MainWindow.ImageTempFolderOverride=null;
            SafeClose(window);
        }
    }

    static bool LeaveDocument(MainWindow window,string route){
        if(route=="tab")return window.CloseTab(window.activeDocument);
        if(route=="window")return window.ConfirmTabs();
        return window.WaitForSaveTask(window.ConfirmAndExitEditingAsync());
    }

    static void CaseLeaveAsksAgainAfterLaterEdit(string outRoot){
        string dir=Path.Combine(outRoot,"case-save-leave-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        var prior=System.Threading.SynchronizationContext.Current;
        foreach(string route in new[]{"tab","window","exit-editing"}){
            string file=Path.Combine(dir,route+".md"),label="save-typing.leave-"+route;
            File.WriteAllText(file,"body\n",utf8);
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                window.source.Document.Insert(0,"one ");
                var tab=window.activeDocument;
                bool typed=false;
                MainWindow.AtomicWriteObserver=delegate(string phase){
                    if(phase!="durable-temp"||typed)return;
                    typed=true;
                    window.Dispatcher.Invoke(new Action(delegate{window.source.Document.Insert(0,"two ");}));
                };
                window.queuedSaveChoices.Enqueue(SaveChoice.Save);window.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
                bool left=LeaveDocument(window,route);
                MainWindow.AtomicWriteObserver=null;
                Assert(label+"-asks-again",typed&&!left&&window.queuedSaveChoices.Count==0&&Object.ReferenceEquals(tab,window.activeDocument)&&window.editing
                    &&File.ReadAllText(file,utf8)=="one body\n"&&window.source.Document.Text=="two one body\n"&&window.HasUnsavedChanges,
                    "typed="+typed+" left="+left+" choices left="+window.queuedSaveChoices.Count+" dirty="+window.HasUnsavedChanges);
                window.queuedSaveChoices.Clear();window.queuedSaveChoices.Enqueue(SaveChoice.Save);
                left=LeaveDocument(window,route);
                Assert(label+"-after-second-save",left&&window.queuedSaveChoices.Count==0&&File.ReadAllText(file,utf8)=="two one body\n",
                    "left="+left+" choices left="+window.queuedSaveChoices.Count);
            }finally{
                MainWindow.AtomicWriteObserver=null;
                System.Threading.SynchronizationContext.SetSynchronizationContext(prior);
                SafeClose(window);
            }
        }
    }

    static bool MarkedUnsaved(MainWindow window,DocumentTab tab){
        return window.HasUnsavedChanges&&window.Title.StartsWith("* ")&&tab.Caption!=null&&tab.Caption.StartsWith("\u2022 ");
    }
    static bool DraftHolds(DocumentTab tab,string text){
        var record=ReadR10Recovery(tab.RecoveryId);
        return record!=null&&!record.Clean&&record.Text==text;
    }

    static void CaseRecreatedFile(string outRoot){
        const string kept="kept text\n",other="other text\n";
        string dir=Path.Combine(outRoot,"case-recreated-"+Guid.NewGuid().ToString("N")),previousRoot=RecoveryStore.TestRoot;
        Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        int tick=0;
        Action<string,string> writeOutside=delegate(string name,string value){File.WriteAllText(name,value,utf8);tick++;File.SetLastWriteTimeUtc(name,DateTime.UtcNow.AddSeconds(5*tick));};
        try{
            RecoveryStore.TestRoot=Path.Combine(Path.GetTempPath(),"mdr"+Guid.NewGuid().ToString("N").Substring(0,8));
            foreach(bool saving in new[]{false,true})foreach(bool compare in new[]{false,true}){
                string label="recreated."+(saving?"save":"notice")+(compare?"-compare":"-decline"),file=Path.Combine(dir,label+".md");
                File.WriteAllText(file,kept,utf8);
                MainWindow window=null;
                try{
                    window=OpenLargeWindow(file);window.recoveryTimer.Stop();window.SetMode(true);
                    var tab=window.activeDocument;
                    var kinds=new List<string>();
                    bool accept=false,requested=false;
                    MainWindow.ExternalChangeDialog=delegate(string kind,string full){kinds.Add(kind);return accept;};
                    MainWindow.ExternalCompareDialog=delegate(string kind,string full){if(!compare||accept)return false;kinds.Add(kind);return true;};
                    Func<Action,string> asked=delegate(Action step){
                        kinds.Clear();step();
                        requested=Object.ReferenceEquals(window.diskCompareTab,tab);window.diskCompareTab=null;
                        return String.Join(",",kinds.ToArray());
                    };
                    Action check=delegate{window.RunExternalCheck();};
                    File.Delete(file);
                    string removed=asked(check);
                    bool drafted=window.CaptureRecoveryDraft(tab,true)&&DraftHolds(tab,kept);
                    writeOutside(file,other);
                    bool refused=true;
                    string question=saving?asked(delegate{refused=!window.Save(false)&&window.LastSaveCancelled;}):asked(check);
                    bool compared=requested;
                    LongLineBench.Idle();window.CaptureRecoveryDraft(tab,false);
                    Assert(label+".stays-unsaved",removed=="removed"&&drafted&&refused&&question==(saving?"overwrite":"changed-dirty")&&compared==compare
                        &&MarkedUnsaved(window,tab)&&DraftHolds(tab,kept)&&window.source.Document.Text==kept&&File.ReadAllText(file,utf8)==other,
                        "removed="+removed+" question="+question+" drafted="+drafted+" refused="+refused+" compared="+compared+" dirty="+window.HasUnsavedChanges+" title="+window.Title+" caption="+tab.Caption+" draft="+DraftHolds(tab,kept));
                    string repeated=asked(check);
                    window.queuedSaveChoices.Enqueue(SaveChoice.Cancel);
                    bool closed=window.CloseTab(tab);
                    Assert(label+".close-asks",repeated==""&&!closed&&window.queuedSaveChoices.Count==0&&window.documents.Contains(tab),
                        "repeated="+repeated+" closed="+closed+" choices left="+window.queuedSaveChoices.Count);
                    window.queuedSaveChoices.Clear();
                    writeOutside(file,"third text\n");
                    string again=asked(check);
                    File.Delete(file);
                    string removedAgain=asked(check);
                    Assert(label+".later-changes-ask-again",again=="changed-dirty"&&removedAgain=="removed"&&MarkedUnsaved(window,tab),
                        "again="+again+" removed="+removedAgain+" dirty="+window.HasUnsavedChanges);
                    writeOutside(file,kept);
                    string same=asked(check);
                    window.CaptureRecoveryDraft(tab,false);
                    Assert(label+".same-content-clears",same==""&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* ")&&ReadR10Recovery(tab.RecoveryId)==null,
                        "asked="+same+" dirty="+window.HasUnsavedChanges+" title="+window.Title);
                    File.Delete(file);asked(check);
                    writeOutside(file,other);
                    accept=true;
                    bool saved=false;
                    question=asked(delegate{saved=window.Save(false);});
                    Assert(label+".accepted-overwrite-is-clean",saved&&question=="overwrite"&&File.ReadAllText(file,utf8)==kept&&!window.HasUnsavedChanges&&!window.Title.StartsWith("* "),
                        "saved="+saved+" question="+question+" dirty="+window.HasUnsavedChanges+" title="+window.Title);
                }finally{MainWindow.ExternalChangeDialog=null;MainWindow.ExternalCompareDialog=null;SafeClose(window);}
            }
        }finally{RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=previousRoot;}
    }

    static void CaseReopenRecreatedFile(string outRoot){
        const string kept="kept body\n",other="other text\n";
        string dir=Path.Combine(outRoot,"case-reopen-recreated-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var utf8=new UTF8Encoding(false);
        foreach(string answer in new[]{"save","save-refused","discard","cancel"}){
            string file=Path.Combine(dir,answer+".txt");
            File.WriteAllText(file,"body\n",utf8);
            bool overwrites=answer=="save",reloads=overwrites||answer=="discard";
            MainWindow window=null;
            try{
                window=OpenLargeWindow(file);window.SetMode(true);
                window.source.Document.Insert(0,"kept ");
                bool ready=window.Save(false)&&!window.HasUnsavedChanges&&window.History.CanUndo;
                int prompts=0;
                MainWindow.ExternalChangeDialog=delegate(string kind,string full){if(kind!="overwrite")return false;prompts++;return overwrites;};
                File.Delete(file);window.RunExternalCheck();
                File.WriteAllText(file,other,utf8);
                window.queuedSaveChoices.Enqueue(answer=="discard"?SaveChoice.Discard:answer=="cancel"?SaveChoice.Cancel:SaveChoice.Save);
                window.EnqueueFileOperation(new MainWindow.FileOperation {Name=file,Reopen=true,CodePage=65001});
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while(window.fileOpenRunning&&wait.ElapsedMilliseconds<10000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
                LongLineBench.Idle();
                Assert("reopen-recreated."+answer,ready&&!window.fileOpenRunning&&window.LastFileOpenError==null&&window.queuedSaveChoices.Count==0
                    &&prompts==(answer.StartsWith("save",StringComparison.Ordinal)?1:0)&&window.source.Document.Text==(answer=="discard"?other:kept)
                    &&File.ReadAllText(file,utf8)==(overwrites?kept:other)&&window.HasUnsavedChanges!=reloads&&(window.explicitCodePage==65001)==reloads&&(reloads||window.History.CanUndo),
                    "ready="+ready+" running="+window.fileOpenRunning+" error="+window.LastFileOpenError+" choices left="+window.queuedSaveChoices.Count+" prompts="+prompts
                    +" text="+window.source.Document.Text+" dirty="+window.HasUnsavedChanges+" codePage="+window.explicitCodePage+" undo="+window.History.CanUndo);
            }finally{MainWindow.ExternalChangeDialog=null;SafeClose(window);}
        }
    }

    static void CaseR9SaveCommitCancel(string outRoot){
        string dir=Path.Combine(outRoot,"case-r9-save-commit-cancel-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"source.md"),target=Path.Combine(dir,"target.txt");
        var utf8=new UTF8Encoding(false);string original=BuildLargeText(270000,"\n");
        File.WriteAllText(file,original,utf8);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(file);window.SetMode(true);
            MainWindow.SaveTargetPicker=delegate{return target;};
            bool cancelledBeforeCommit=false,restoredImmediately=false;
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase!="durable-temp")return;
                window.Dispatcher.Invoke(new Action(delegate{
                    cancelledBeforeCommit=!window.fileOpenSaveCommitting&&window.fileOpenCancel.IsEnabled&&window.PlainText;
                    window.CancelFileOpen();
                    restoredImmediately=!window.documentOperationBusy&&!window.saveRewriteLocked&&!window.source.IsReadOnly&&
                        !window.PlainText&&window.source.Document.Text==original&&window.fileOpenOverlay.Visibility==Visibility.Collapsed;
                }));
            };
            bool stopped=!window.Save(true);
            Assert("r9.commit-cancel.before",cancelledBeforeCommit&&restoredImmediately&&stopped&&!File.Exists(target)&&!window.PlainText&&window.path==file&&window.source.Document.Text==original&&Directory.GetFiles(dir,".mdnote-*.tmp").Length==0,
                "cancel during staging must prevent the write and restore the Markdown document");
            if(!stopped||window.PlainText)return;
            bool ignoredDuringCommit=false;
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase!="before-move")return;
                window.Dispatcher.Invoke(new Action(delegate{
                    var visibility=window.fileOpenOverlay.Visibility;
                    string label=window.fileOpenLabel.Text;
                    window.CancelFileOpen();
                    ignoredDuringCommit=window.fileOpenSaveCommitting&&!window.fileOpenCancel.IsEnabled&&window.documentOperationBusy
                        &&!window.fileOpenCancellation.IsCancellationRequested&&window.fileOpenOverlay.Visibility==visibility
                        &&label==window.T("저장을 마무리하는 중…")&&window.fileOpenLabel.Text==label;
                }));
            };
            bool saved=window.Save(true);
            Assert("r9.commit-cancel.after",ignoredDuringCommit&&saved&&!window.fileOpenSaveCommitting&&window.PlainText&&window.path==target&&File.ReadAllText(target,utf8)==window.source.Document.Text,
                "cancel after commit starts must not change the finishing overlay or stop the save");
        }finally{MainWindow.AtomicWriteObserver=null;MainWindow.SaveTargetPicker=null;SafeClose(window);}
    }

    static void CaseR53CloseTabDeferActivation(string outRoot){
        string dir=Path.Combine(outRoot,"case-r53-close-defer-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string fileA=Path.Combine(dir,"a.md"),fileB=Path.Combine(dir,"b.md"),fileC=Path.Combine(dir,"c.md");
        var utf8=new UTF8Encoding(false);
        File.WriteAllText(fileA,"Tab A\r\n",utf8);
        File.WriteAllText(fileB,"Tab B\r\n",utf8);
        File.WriteAllText(fileC,"Tab C\r\n",utf8);
        MainWindow window=null;
        try{
            window=OpenLargeWindow(fileA);
            var tabA=window.activeDocument;
            window.LoadFile(fileB);LongLineBench.Idle();
            var tabB=window.activeDocument;
            window.LoadFile(fileC);LongLineBench.Idle();
            var tabC=window.activeDocument;
            window.SwitchTab(tabA);window.SetMode(true);LongLineBench.Idle();
            window.source.Document.Insert(0,"Edited ");
            window.queuedSaveChoices.Enqueue(SaveChoice.Save);
            bool activatedDuringSave=false;
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase!="durable-temp"||activatedDuringSave)return;
                activatedDuringSave=true;
                window.Dispatcher.Invoke(new Action(delegate{window.ActivateOpenFile(fileC);}));
            };
            bool closed=window.CloseTab(tabA);
            LongLineBench.Idle();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            LongLineBench.Idle();
            string savedA=File.ReadAllText(fileA,utf8);
            Assert("r53.closeTabDeferActivation",
                activatedDuringSave&&closed&&!window.documents.Contains(tabA)&&savedA=="Edited Tab A\r\n"&&Object.ReferenceEquals(window.activeDocument,tabC),
                "activated="+activatedDuringSave+" closed="+closed+" hasA="+window.documents.Contains(tabA)+" activeC="+Object.ReferenceEquals(window.activeDocument,tabC));
        }finally{
            MainWindow.AtomicWriteObserver=null;
            SafeClose(window);
        }
    }

    static void CaseR53RecoveryRetryDisabledOpensLaunch(string outRoot){
        string previousRoot=RecoveryStore.TestRoot,previousPrefs=TestPreferencesPath;
        bool oldAttempted=sessionRestoreAttempted;string[] oldLaunch=pendingLaunchFiles;
        MainWindow window=null;
        try{
            string dir=Path.Combine(outRoot,"r53-rr");
            Directory.CreateDirectory(dir);
            string cp949File=Path.Combine(dir,"cp949.txt");
            string launchFile=Path.Combine(dir,"launch.md");
            string settings=Path.Combine(dir,"settings.xml");
            File.WriteAllBytes(cp949File,new byte[]{0xB0,0xA1});
            File.WriteAllText(launchFile,"launch body\r\n",new UTF8Encoding(false));
            ViewPreferences.Save(settings,new ViewPreferences {ContinueSession=true}.Serialize());
            TestPreferencesPath=settings;
            RecoveryStore.TestRoot=Path.Combine(dir,"d");
            sessionRestoreAttempted=true;
            window=OpenR15RecoveryWindow();
            window.continueSession=true;
            var record=new RecoveryRecord {
                Name="cp949.txt",OriginalPath=cp949File,PlainText=true,CodePage=65001,ExplicitCodePage=65001,
                Bom=false,Newline="\n",Caret=0,Fingerprint="",Clean=true,Active=true
            };
            bool wrote=RecoveryStore.WriteSession("abcdef012345",1,0,record,null,"");
            RecoveryStore.ReleaseTestOwner();
            sessionRestoreAttempted=false;
            MainWindow.PrepareLaunchFiles(new[]{launchFile});
            bool prompted=false;
            MainWindow.ExternalChangeDialog=delegate(string kind,string targetPath){
                if(kind=="encoding-conflict"){
                    prompted=true;
                    window.continueSession=false;
                    window.sessionPreferenceRevision++;
                    return true;
                }
                return false;
            };
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task task;
            try{
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                task=window.RestoreSession();
            }finally{
                System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
            }
            var sw=System.Diagnostics.Stopwatch.StartNew();
            while(!task.IsCompleted&&sw.ElapsedMilliseconds<10000){
                LongLineBench.Idle();
                System.Threading.Thread.Sleep(10);
            }
            if(task.IsCompleted)task.GetAwaiter().GetResult();
            LongLineBench.Idle();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            LongLineBench.Idle();
            bool openedLaunch=window.ContainsFile(launchFile);
            bool skippedSession=!window.ContainsFile(cp949File);
            Assert("r53.recoveryRetryDisabledOpensLaunch",
                wrote&&task.IsCompleted&&prompted&&openedLaunch&&skippedSession,
                "wrote="+wrote+" done="+task.IsCompleted+" prompted="+prompted+" launch="+openedLaunch+" skipped="+skippedSession);
        }finally{
            MainWindow.ExternalChangeDialog=null;
            MainWindow.PrepareLaunchFiles(oldLaunch);
            SafeClose(window);
            sessionRestoreAttempted=oldAttempted;
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=previousRoot;
            TestPreferencesPath=previousPrefs;
        }
    }

    static void CaseR54DialogQueueAndCrossWindowWake(string outRoot){
        string dir=Path.Combine(outRoot,"r54-q");
        Directory.CreateDirectory(dir);
        string fileA=Path.Combine(dir,"a.md");
        string fileB=Path.Combine(dir,"b.md");
        string fileC=Path.Combine(dir,"c.md");
        File.WriteAllText(fileA,"A\r\n",new UTF8Encoding(false));
        File.WriteAllText(fileB,"B\r\n",new UTF8Encoding(false));
        File.WriteAllText(fileC,"C\r\n",new UTF8Encoding(false));
        MainWindow winA=null,winB=null;
        try{
            winA=OpenLargeWindow(fileA);
            var tabA=winA.activeDocument;
            winA.BeginDocumentDialog();
            var op=new FileOperation {Name=fileB,Completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously)};
            winA.EnqueueFileOperation(op);
            LongLineBench.Idle();
            bool deferredWhileOpen=!op.Completion.Task.IsCompleted&&Object.ReferenceEquals(winA.activeDocument,tabA)&&!winA.ContainsFile(fileB);
            winA.EndDocumentDialog();
            var sw=System.Diagnostics.Stopwatch.StartNew();
            while(!op.Completion.Task.IsCompleted&&sw.ElapsedMilliseconds<5000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            LongLineBench.Idle();
            bool openedAfterClose=op.Completion.Task.IsCompleted&&winA.ContainsFile(fileB);
            Assert("r54.fileOpenQueueDefersDuringDialog",deferredWhileOpen&&openedAfterClose,
                "deferred="+deferredWhileOpen+" opened="+openedAfterClose);

            winB=OpenLargeWindow(fileA);
            var tabB1=winB.activeDocument;
            winB.LoadFile(fileC);
            LongLineBench.Idle();
            var tabB2=winB.activeDocument;
            winB.SwitchTab(tabB1);
            LongLineBench.Idle();
            var fakeDialog=new Window();
            var prevDialog=saveConfirmationDialog;
            saveConfirmationDialog=fakeDialog;
            bool deferredOther=false,wokeOther=false;
            try{
                winB.ActivateOpenFile(Path.GetFullPath(fileC));
                LongLineBench.Idle();
                deferredOther=Object.ReferenceEquals(winB.activeDocument,tabB1);
            }finally{
                saveConfirmationDialog=prevDialog;
                if(saveConfirmationDialog==null)NotifyDocumentDialogClosed();
            }
            LongLineBench.Idle();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
            LongLineBench.Idle();
            wokeOther=Object.ReferenceEquals(winB.activeDocument,tabB2);
            Assert("r54.crossWindowSaveDialogWake",deferredOther&&wokeOther,
                "deferred="+deferredOther+" woke="+wokeOther);
        }finally{
            SafeClose(winB);
            SafeClose(winA);
        }
    }

    static void CaseR54RecoveryRewaitsBetweenRetries(string outRoot){
        string dir=Path.Combine(outRoot,"r54-r");
        string recoveryDir=Path.Combine(dir,"d");
        Directory.CreateDirectory(recoveryDir);
        string f1=Path.Combine(dir,"c1.md");
        string f2=Path.Combine(dir,"c2.md");
        File.WriteAllBytes(f1,Encoding.GetEncoding(949).GetBytes("하나\r\n"));
        File.WriteAllBytes(f2,Encoding.GetEncoding(949).GetBytes("둘\r\n"));
        string previousRoot=RecoveryStore.TestRoot;
        bool oldAttempted=sessionRestoreAttempted;
        string[] oldLaunch=pendingLaunchFiles;
        MainWindow window=null;
        try{
            RecoveryStore.TestRoot=recoveryDir;
            var r1=new RecoveryRecord {Name="c1.md",OriginalPath=f1,Clean=true,CodePage=65001,ExplicitCodePage=65001,Newline="\r\n",Active=true};
            var r2=new RecoveryRecord {Name="c2.md",OriginalPath=f2,Clean=true,CodePage=65001,ExplicitCodePage=65001,Newline="\r\n",Active=false};
            bool w1=RecoveryStore.WriteSession("545400000001",1,0,r1,null,"");
            bool w2=RecoveryStore.WriteSession("545400000001",1,1,r2,null,"");
            RecoveryStore.ReleaseTestOwner();
            sessionRestoreAttempted=true;
            window=OpenR15RecoveryWindow();
            window.continueSession=true;
            sessionRestoreAttempted=false;
            int promptCount=0;
            bool secondSawDialogOpen=false;
            MainWindow.ExternalChangeDialog=delegate(string kind,string full){
                if(kind!="encoding-conflict")return false;
                promptCount++;
                if(promptCount==1){
                    window.BeginDocumentDialog();
                    var release=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(180)};
                    release.Tick+=delegate{release.Stop();window.EndDocumentDialog();};
                    release.Start();
                }else if(promptCount==2){
                    secondSawDialogOpen=window.IsDocumentDialogOpen;
                }
                return true;
            };
            var previousContext=System.Threading.SynchronizationContext.Current;
            System.Threading.Tasks.Task task;
            try{
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
                task=window.RestoreSession();
            }finally{
                System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
            }
            var sw=System.Diagnostics.Stopwatch.StartNew();
            while(!task.IsCompleted&&sw.ElapsedMilliseconds<10000){LongLineBench.Idle();System.Threading.Thread.Sleep(10);}
            if(task.IsCompleted)task.GetAwaiter().GetResult();
            LongLineBench.Idle();
            Assert("r54.recoveryRewaitsBeforeSecondPrompt",
                w1&&w2&&task.IsCompleted&&promptCount==2&&!secondSawDialogOpen,
                "w="+w1+"/"+w2+" done="+task.IsCompleted+" prompts="+promptCount+" secondSawOpen="+secondSawDialogOpen);
        }finally{
            MainWindow.ExternalChangeDialog=null;
            MainWindow.PrepareLaunchFiles(oldLaunch);
            SafeClose(window);
            sessionRestoreAttempted=oldAttempted;
            RecoveryStore.ReleaseTestOwner();
            RecoveryStore.TestRoot=previousRoot;
        }
    }

    static void CaseR55ReservationDialogAndLinkHandoff(string outRoot){
        string dir=Path.Combine(outRoot,"r55");
        Directory.CreateDirectory(dir);
        string reservedFile=Path.Combine(dir,"reserved.md");
        string originFile=Path.Combine(dir,"origin.md");
        string targetFile=Path.Combine(dir,"target.md");
        File.WriteAllText(reservedFile,"# Reserved\n",new UTF8Encoding(false));
        File.WriteAllText(originFile,"# Origin\n",new UTF8Encoding(false));
        File.WriteAllText(targetFile,"# Top\n\nline\n\n## Target Anchor\n\nbody\n",new UTF8Encoding(false));
        MainWindow wA=null,wB=null,extra=null;
        try{
            // R55-S1: SessionFileIsOpen honors SaveTargetReservation.
            wA=new MainWindow();wA.Show();LongLineBench.Idle();
            var rec=new RecoveryRecord {OriginalPath=reservedFile,Clean=true};
            bool beforeRes=wA.SessionFileIsOpen(Path.GetFullPath(reservedFile),rec);
            bool duringRes=false;
            using(var res=wA.ReserveSaveTarget(DiskFile.Resolve(reservedFile))){
                duringRes=wA.SessionFileIsOpen(Path.GetFullPath(reservedFile),rec);
            }
            bool afterRes=wA.SessionFileIsOpen(Path.GetFullPath(reservedFile),rec);
            Assert("r55.sessionFileIsOpenRespectsSaveReservation",!beforeRes&&duringRes&&!afterRes,
                "before="+beforeRes+" during="+duringRes+" after="+afterRes);

            // R55-N1: Non-save modal dialog defers taskbar/WM_CLOSE on window A while clean window B still closes.
            wB=new MainWindow();wB.Show();LongLineBench.Idle();
            wA.BeginDocumentDialog();
            bool closedWhileDialog=false;
            bool bClosedImmediately=false;
            bool closedAfterDialog=false;
            try{
                MainWindow.QueueWindowClose(wA);
                MainWindow.QueueWindowClose(wB);
                var sw=System.Diagnostics.Stopwatch.StartNew();
                while(!wB.placementClosed&&sw.ElapsedMilliseconds<2500){LongLineBench.Idle();System.Threading.Thread.Sleep(15);}
                closedWhileDialog=wA.placementClosed||wA.closeApproved;
                bClosedImmediately=wB.placementClosed;
            }finally{
                wA.EndDocumentDialog();
            }
            var swClose=System.Diagnostics.Stopwatch.StartNew();
            while(!wA.placementClosed&&swClose.ElapsedMilliseconds<2500){LongLineBench.Idle();System.Threading.Thread.Sleep(15);}
            closedAfterDialog=wA.placementClosed;
            Assert("r55.nonSaveModalDefersCloseWithoutBlockingCleanWindow",
                !closedWhileDialog&&bClosedImmediately&&closedAfterDialog,
                "whileDialog="+closedWhileDialog+" bClosed="+bClosedImmediately+" afterDialog="+closedAfterDialog);
            wA=null;wB=null;

            // R55-S2a: OpenFileWithAnchor handed off to OpenFileInNewWindow preserves #anchor jump.
            wA=new MainWindow();wA.Show();LongLineBench.Idle();
            wA.ConfigureActivationTest(false);
            wA.LoadFileSynchronously(originFile);
            LongLineBench.Idle();
            var prepared=ReadOpenCandidate(Path.GetFullPath(targetFile),null,"folder",System.Threading.CancellationToken.None);
            wA.OpenFileWithAnchor(Path.GetFullPath(targetFile),"#target-anchor",false,prepared);
            var swLink=System.Diagnostics.Stopwatch.StartNew();
            int expectedHeadingOffset="# Top\n\nline\n\n".Length;
            while(swLink.ElapsedMilliseconds<4000){
                LongLineBench.Idle();
                extra=FindFileWindow(Application.Current,Path.GetFullPath(targetFile),prepared.Target);
                if(extra!=null&&extra.source!=null&&extra.source.CaretOffset>=expectedHeadingOffset)break;
                System.Threading.Thread.Sleep(15);
            }
            bool handoffAnchorOk=extra!=null&&!Object.ReferenceEquals(extra,wA)&&extra.source!=null&&extra.source.CaretOffset>=expectedHeadingOffset;
            Assert("r55.linkHandoffNewWindowPreservesAnchor",handoffAnchorOk,
                "extra="+(extra!=null)+" same="+Object.ReferenceEquals(extra,wA)+" caret="+(extra!=null&&extra.source!=null?extra.source.CaretOffset:-1)+" expected>="+expectedHeadingOffset);
        }finally{
            SafeClose(extra);
            SafeClose(wB);
            SafeClose(wA);
        }
    }

    static void CaseCloseStartupInbox(string outRoot){
        string file=Path.Combine(outRoot,"startup-inbox.md");
        File.WriteAllText(file,"accepted before close",new UTF8Encoding(false));
        var app=Application.Current;
        var oldActive=DocumentActivation.ActiveWindow;
        bool oldPending=DocumentActivation.StartupPending,oldOfferShown=recoveryOfferShown;
        MainWindow window=null,forwarded=null;
        try{
            recoveryOfferShown=true;
            window=OpenR15RecoveryWindow();
            DocumentActivation.ActiveWindow=window;
            DocumentActivation.WithTestInbox(delegate(Func<string[],bool> enqueue){
                bool blocked=false;
                System.ComponentModel.CancelEventHandler cancel=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                    blocked=!enqueue(new[]{file});
                    e.Cancel=true;
                };
                window.Closing+=cancel;
                bool closed;
                try{closed=window.CloseWithApproval();}finally{window.Closing-=cancel;}
                bool accepted=enqueue(new[]{file});
                Assert("close.cancelRestoresApprovalAndInbox",blocked&&!closed&&!window.closeApproved&&window.CanTakeForwardedFile&&accepted,
                    "blocked while closing="+blocked+" closed="+closed+" accepted after veto="+accepted);
                DocumentActivation.StartupPending=true;
                bool finished=window.CloseWithApproval();
                forwarded=WindowWithFile(app,file);
                Assert("close.startupFlushDeliversAcceptedFile",finished&&!DocumentActivation.StartupPending&&forwarded!=null&&forwarded!=window&&forwarded.text=="accepted before close",
                    "closed="+finished+" forwarded="+(forwarded!=null));
            });
        }finally{
            if(window!=null&&!window.placementClosed)SafeClose(window);
            SafeClose(forwarded);
            DocumentActivation.ActiveWindow=oldActive;
            DocumentActivation.StartupPending=oldPending;
            recoveryOfferShown=oldOfferShown;
        }
    }

    static void CaseSessionPathOwnership(string outRoot){
        string dir=Path.Combine(outRoot,"ownership-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string current=Path.Combine(dir,"current.md"),declined=Path.Combine(dir,"declined.md"),tie=Path.Combine(dir,"tie.md");
        File.WriteAllText(current,"latest disk text",new UTF8Encoding(false));
        File.WriteAllText(declined,"encoding changed",new UTF8Encoding(true));
        var oldDialog=ExternalChangeDialog;
        string[] oldLaunch=pendingLaunchFiles;
        MainWindow window=null;
        try{
            pendingLaunchFiles=null;
            window=OpenR15RecoveryWindow();
            DateTime earlier=new DateTime(1,DateTimeKind.Utc),later=earlier.AddTicks(1);
            var records=new List<RecoveryRecord>();
            foreach(string file in new[]{current,declined,tie}){
                records.Add(new RecoveryRecord {SessionIndex=records.Count,OriginalPath=file,Name=Path.GetFileName(file),CodePage=65001,
                    Newline="\n",Updated=earlier,LoadedText="draft "+Path.GetFileName(file)});
            }
            var latest=new RecoveryRecord {SessionIndex=3,OriginalPath=current,Clean=true,Updated=later};
            ReadSessionFile(latest,null);records.Add(latest);
            var conflict=new RecoveryRecord {SessionIndex=4,OriginalPath=declined,Clean=true,Updated=later,ExplicitCodePage=1200};
            ReadSessionFile(conflict,1200);records.Add(conflict);
            records.Add(new RecoveryRecord {SessionIndex=5,OriginalPath=tie,Name="tie.md",CodePage=65001,Newline="\n",Updated=earlier,LoadedText="other tied draft"});
            records.Add(new RecoveryRecord {SessionIndex=6,OriginalPath=current.ToUpperInvariant(),Clean=true,EncodingConflict=true,ExplicitCodePage=1200,Updated=earlier});
            int prompts=0;
            ExternalChangeDialog=delegate(string kind,string file){if(kind=="encoding-conflict")prompts++;return false;};
            var restore=window.RestoreSessionRecords(records,window.sessionPreferenceRevision);
            if(!restore.IsCompleted)throw new InvalidOperationException("Declined encoding reload must not schedule another read");
            restore.GetAwaiter().GetResult();
            var tabs=window.documents;
            Assert("session.latestCleanOwnsPath",tabs.Exists(delegate(DocumentTab t){return t.Path==current&&!t.Recovered&&t.Source.Document.Text=="latest disk text";})
                &&tabs.Exists(delegate(DocumentTab t){return t.Path==""&&t.RecoveryOriginalPath==current&&t.Source.Document.Text=="draft current.md";}),
                "tabs="+tabs.Count);
            Assert("session.declinedWinnerReleasesPath",prompts==1&&conflict.LoadFailed&&tabs.Exists(delegate(DocumentTab t){return t.Path==declined&&t.Recovered&&t.Source.Document.Text=="draft declined.md";}),
                "encoding prompts="+prompts);
            Assert("session.tiedDraftsBothDetached",!window.ContainsFile(tie)&&tabs.FindAll(delegate(DocumentTab t){return t.Path==""&&t.RecoveryOriginalPath==tie&&t.Recovered;}).Count==2,
                "ambiguous drafts must not own the file");
        }finally{ExternalChangeDialog=oldDialog;pendingLaunchFiles=oldLaunch;SafeClose(window);}
    }

    static void CaseRestoredSessionCleanup(string outRoot){
        string previousRoot=RecoveryStore.TestRoot;
        var previousError=RecoveryStore.LastError;
        MainWindow window=null;
        try{
            string dir=Path.Combine(outRoot,"commit-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
            RecoveryStore.TestRoot=Path.Combine(dir,"drafts");
            string file=Path.Combine(dir,"saved.md");
            File.WriteAllText(file,"disk",new UTF8Encoding(false));
            var seed=new RecoveryRecord {Name="saved.md",OriginalPath=file,CodePage=65001,Newline="\n",Fingerprint=FileVersion.Read(file)};
            string group=NewSessionGroupId();
            if(!RecoveryStore.WriteSession(group,1,0,seed,null,"restored")||!RecoveryStore.WriteSession(group,1,1,seed,null,"stale"))
                throw new InvalidOperationException("Unable to seed session cleanup",RecoveryStore.LastError);
            RecoveryStore.ReleaseTestOwner();
            var sessions=RecoveryStore.ReadSessions();
            var first=sessions[0];ReadSessionRecord(first);
            window=OpenR15RecoveryWindow();
            if(!window.RestoreSessionGroup(new List<RecoveryRecord>{first}))throw new InvalidOperationException("Unable to restore draft");
            var tab=window.activeDocument;
            bool held=File.Exists(first.File)&&tab.RestoredSessionFile==first.File;
            window.WriteConvertedToPathAsync(window.CaptureForSave(),file,new UTF8Encoding(false),false,null,null,null,null,DiskFile.Resolve(file),false,
                delegate{window.source.Document.Insert(0,"next ");}).GetAwaiter().GetResult();
            Assert("session.commitRetiresDraftWithConcurrentEdit",held&&File.ReadAllText(file)=="restored"&&window.HasUnsavedChanges
                &&window.source.Document.Text=="next restored"&&!File.Exists(first.File)&&tab.RestoredSessionFile==null,
                "old session retained="+File.Exists(first.File));
            tab.RestoredSessionFile=sessions[1].File;
            window.Undo();window.FlushDocumentChanges();
            bool clean=!window.HasConfirmedUnsavedChanges()&&File.Exists(sessions[1].File);
            window.CaptureRecoveryDraft(tab,false);
            Assert("session.undoCleanRetiresUnreplacedDraft",clean&&tab.RestoredSessionFile==null&&!File.Exists(sessions[1].File),
                "clean before first recovery tick="+clean);
        }finally{
            SafeClose(window);RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=previousRoot;RecoveryStore.LastError=previousError;
        }
    }

    static void CaseSecondSavePrompt(){
        var window=OpenR15RecoveryWindow();
        var answer=new DispatcherTimer(DispatcherPriority.Normal,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(600)};
        try{
            window.SetMode(true);window.source.Document.Insert(0,"still dirty");
            window.queuedSaveChoices.Enqueue(SaveChoice.Save);
            bool askedAgain=false;
            answer.Tick+=delegate{
                answer.Stop();
                var dialog=saveConfirmationDialog;
                askedAgain=dialog!=null&&dialog.Owner==window&&window.modalDialogDepth>0;
                if(dialog!=null)dialog.Close();
            };
            var done=new System.Threading.Tasks.TaskCompletionSource<bool>();
            window.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(async delegate{
                try{
                    bool approved=await window.ConfirmDocumentAsync(async delegate{
                        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Normal);
                        answer.Start();
                        return true;
                    });
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    done.TrySetResult(!approved&&askedAgain);
                }catch(Exception error){done.TrySetException(error);}
            }));
            bool completed=window.WaitForSaveTask(done.Task,250);
            Assert("save.secondPromptExcludesModalTime",completed&&window.HasUnsavedChanges,"second prompt reached="+askedAgain+" returned before timeout="+completed);
        }finally{answer.Stop();SafeClose(window);}
    }

    static void CaseA2A6ShortcutAndLruTouch(string outRoot){
        // A2: reserving Alt+L preserves valid sibling slot in both settings and import
        var xml=new System.Xml.XmlDocument();
        xml.LoadXml("<MDNote><Shortcuts version=\"1\">"
            +"<Bind id=\"view.focusMode\" primary=\"Alt+L\" secondary=\"Ctrl+J\" />"
            +"<Bind id=\"view.darkMode\" primary=\"Ctrl+Shift+J\" secondary=\"Alt+L\" />"
            +"<Bind id=\"view.zoomIn\" primary=\"Alt+L\" secondary=\"\" />"
            +"<Bind id=\"view.zoomOut\" primary=\"Alt+L\" secondary=\"Alt+L\" />"
            +"<Bind id=\"view.zoomReset\" primary=\"\" secondary=\"\" />"
            +"</Shortcuts></MDNote>");
        var loaded=ShortcutStore.ReadSettings(xml.DocumentElement);
        var bWrap=loaded.GetBinding("view.focusMode");
        var bDark=loaded.GetBinding("view.darkMode");
        var bZoomIn=loaded.GetBinding("view.zoomIn");
        var bZoomOut=loaded.GetBinding("view.zoomOut");
        var bZoomReset=loaded.GetBinding("view.zoomReset");
        Assert("a2.readSettingsPreservesValidSlot",
            bWrap.Primary.IsEmpty&&bWrap.Secondary.ToDisplayText()=="Ctrl+J"
            &&bDark.Primary.ToDisplayText()=="Ctrl+Shift+J"&&bDark.Secondary.IsEmpty
            &&bZoomIn.Equals(ShortcutStore.Defaults.GetBinding("view.zoomIn"))
            &&bZoomOut.Equals(ShortcutStore.Defaults.GetBinding("view.zoomOut"))
            &&bZoomReset.Primary.IsEmpty&&bZoomReset.Secondary.IsEmpty,
            "wrap="+bWrap.Primary.ToDisplayText()+"/"+bWrap.Secondary.ToDisplayText()+" dark="+bDark.Primary.ToDisplayText()+"/"+bDark.Secondary.ToDisplayText());
        string exported=ShortcutStore.ExportText(loaded);
        ShortcutProfile imported;ShortcutImportReport importReport;
        bool importOk=ShortcutStore.TryImportText("version=1\nview.focusMode = Alt+L, Ctrl+J\nview.darkMode = Ctrl+Shift+J, Alt+L\nview.zoomIn = Alt+L\n",out imported,out importReport);
        ShortcutProfile roundTrip;ShortcutImportReport rtReport;
        bool rtOk=ShortcutStore.TryImportText(exported,out roundTrip,out rtReport);
        Assert("a2.importAndRoundTripPreserveValidSlot",
            importOk&&imported.GetBinding("view.focusMode").Primary.IsEmpty&&imported.GetBinding("view.focusMode").Secondary.ToDisplayText()=="Ctrl+J"
            &&imported.GetBinding("view.darkMode").Primary.ToDisplayText()=="Ctrl+Shift+J"&&imported.GetBinding("view.darkMode").Secondary.IsEmpty
            &&importReport.Skipped==1
            &&rtOk&&roundTrip.GetBinding("view.focusMode").Primary.IsEmpty&&roundTrip.GetBinding("view.focusMode").Secondary.ToDisplayText()=="Ctrl+J",
            "importOk="+importOk+" skipped="+importReport.Skipped+" rtOk="+rtOk);

        // A6: FilePositionBook.Touch refreshes LRU recency without creating or overwriting coordinates
        string dir=Path.Combine(outRoot,"case-a6-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        string store=Path.Combine(dir,"positions.xml");
        string prevStore=FilePositionStore.TestFilePositionsPath;
        FilePositionStore.TestFilePositionsPath=store;
        try{
            var seed=new FilePositionBook();
            string oldest=Path.Combine(dir,"f000.md");
            for(int i=0;i<FilePositionStore.Capacity;i++){
                string p=Path.Combine(dir,"f"+i.ToString("D3",System.Globalization.CultureInfo.InvariantCulture)+".md");
                seed.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(p),Line=10+i,Column=3,TopLine=5+i,UpdatedTicks=1000+i});
            }
            seed.Flush();
            var bookA=new FilePositionBook();
            string absent=Path.Combine(dir,"absent.md");
            bookA.Touch(oldest,5000);
            bookA.Touch(absent,5001);
            var findAfterTouch=bookA.Find(oldest);
            bool findKeepsDisk=findAfterTouch!=null&&findAfterTouch.Line==10&&findAfterTouch.Column==3;
            bool flushedA=bookA.Flush();
            bool absentSkipped=F3Disk(store,absent)==null&&bookA.DirtyCount==0;
            var bookExtra=new FilePositionBook();
            string added=Path.Combine(dir,"f200.md");
            bookExtra.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(added),Line=42,Column=1,TopLine=20,UpdatedTicks=6000});
            bookExtra.Flush();
            var survivedOldest=F3Disk(store,oldest);
            var evictedSecond=F3Disk(store,Path.Combine(dir,"f001.md"));
            Assert("a6.touchPreservesOldestAtCapacity",
                findKeepsDisk&&flushedA&&absentSkipped&&survivedOldest!=null&&survivedOldest.Line==10&&survivedOldest.Column==3&&evictedSecond==null,
                "find="+findKeepsDisk+" survived="+(survivedOldest!=null)+" evicted="+(evictedSecond==null));

            // Multi-window: A touches, B writes newer coordinates & flushes, then A flushes -> B's coordinates survive
            var winA=new FilePositionBook();
            var winB=new FilePositionBook();
            winA.Touch(oldest,8000);
            winB.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(oldest),Line=77,Column=9,TopLine=33,UpdatedTicks=7500});
            winB.Flush();
            winA.Flush();
            var merged=F3Disk(store,oldest);
            Assert("a6.touchNeverOverwritesNewerCoordinates",
                merged!=null&&merged.Line==77&&merged.Column==9&&merged.UpdatedTicks>=8000,
                "line="+(merged==null?-1:merged.Line)+" ticks="+(merged==null?-1:merged.UpdatedTicks));

            // Touch then Note keeps Note coordinates; Discard clears touch
            var winC=new FilePositionBook();
            winC.Touch(oldest,9000);
            winC.Discard();
            bool discarded=winC.DirtyCount==0;
            winC.Touch(oldest,9100);
            winC.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(oldest),Line=88,Column=4,TopLine=40,UpdatedTicks=9200});
            winC.Flush();
            var afterNote=F3Disk(store,oldest);
            Assert("a6.touchDiscardAndNoteSupersede",
                discarded&&afterNote!=null&&afterNote.Line==88&&afterNote.Column==4,
                "discarded="+discarded+" line="+(afterNote==null?-1:afterNote.Line));
            // R1: stale pending Note beaten by newer disk position must not overwrite disk on Touch + Flush
            var staleWin=new FilePositionBook();
            var freshWin=new FilePositionBook();
            staleWin.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(oldest),Line=12,Column=2,TopLine=4,UpdatedTicks=9500});
            freshWin.Note(new FilePositionEntry {Path=FilePositionStore.Normalize(oldest),Line=99,Column=7,TopLine=45,UpdatedTicks=9600});
            freshWin.Flush();
            var seenOnOpen=staleWin.Find(oldest);
            staleWin.Touch(oldest,9700);
            staleWin.Flush();
            var afterStaleTouch=F3Disk(store,oldest);
            Assert("r1.touchNeverPromotesStaleDirtyNote",
                seenOnOpen!=null&&seenOnOpen.Line==99&&afterStaleTouch!=null&&afterStaleTouch.Line==99&&afterStaleTouch.Column==7&&afterStaleTouch.UpdatedTicks>=9700,
                "seen="+(seenOnOpen==null?-1:seenOnOpen.Line)+" disk="+(afterStaleTouch==null?-1:afterStaleTouch.Line)+" ticks="+(afterStaleTouch==null?-1:afterStaleTouch.UpdatedTicks));
        }finally{FilePositionStore.TestFilePositionsPath=prevStore;}
    }

    static void CaseWindowPlacementLastInteracted(){
        var members=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic;
        var fRemembered=typeof(MainWindow).GetField("rememberedWindow",members);
        var fLastClosed=typeof(MainWindow).GetField("lastClosedPlacement",members);
        var fLastMoved=typeof(MainWindow).GetField("lastMovedWindow",members);
        var fWasClose=typeof(MainWindow).GetField("lastInteractionWasClose",members);
        var fInFlight=typeof(MainWindow).GetField("closeInFlight",members);
        var fReady=typeof(MainWindow).GetField("placementReady",members);
        var fSuppress=typeof(MainWindow).GetField("suppressClosePlacement",members);
        var mRecordClose=typeof(MainWindow).GetMethod("RecordCloseAnchor",members);
        var mEndInFlight=typeof(MainWindow).GetMethod("EndCloseInFlight",members);
        var mNoteInteraction=typeof(MainWindow).GetMethod("NoteWindowInteraction",members);
        var mClaim=typeof(MainWindow).GetMethod("ClaimPlacementAnchor",members);
        var mReserveInit=typeof(MainWindow).GetMethod("ReserveInitialPlacement",members);
        object oldRemembered=fRemembered.GetValue(null),oldLastClosed=fLastClosed.GetValue(null),oldLastMoved=fLastMoved.GetValue(null),oldWasClose=fWasClose.GetValue(null),oldInFlight=fInFlight.GetValue(null);
        bool oldSelfTest=Program.IsSelfTest;
        MainWindow wA=null,wB=null,wC=null,wD=null;
        try{
            wA=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=720,Height=520,Left=120,Top=100};
            wB=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=720,Height=520,Left=260,Top=180};
            wA.Show();wB.Show();LongLineBench.Idle();
            fReady.SetValue(wA,true);fReady.SetValue(wB,true);
            Program.IsSelfTest=false;
            // 1) User closes B: closed anchor records B's placement and ignores auto-activation of A while closeInFlight > 0
            fRemembered.SetValue(null,"260|180|720|520|normal");
            mRecordClose.Invoke(wB,null);
            bool closeMarked=(bool)fWasClose.GetValue(null)&&(int)fInFlight.GetValue(null)==1;
            mNoteInteraction.Invoke(wA,new object[]{false});
            bool autoActivateIgnored=(bool)fWasClose.GetValue(null);
            mClaim.Invoke(wA,null);
            bool lateRenderIgnored=(bool)fWasClose.GetValue(null);
            mEndInFlight.Invoke(wB,null);
            bool inFlightCleared=(int)fInFlight.GetValue(null)==0;
            Assert("placement.closeAnchorSurvivesAutoActivate",closeMarked&&autoActivateIgnored&&lateRenderIgnored&&inFlightCleared,
                "marked="+closeMarked+" auto="+autoActivateIgnored+" late="+lateRenderIgnored+" cleared="+inFlightCleared);
            // 2) Next window C opens at B's closed spot without cascading even though A is still open
            Program.IsSelfTest=true;
            wC=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=720,Height=520,Left=120,Top=100};
            Program.IsSelfTest=false;
            bool cCascaded=(bool)mReserveInit.Invoke(wC,new object[]{true});
            bool cAtB=Math.Abs(wC.Left-260)<=1&&Math.Abs(wC.Top-180)<=1&&!(bool)fWasClose.GetValue(null);
            Assert("placement.newWindowUsesClosedSpot",!cCascaded&&cAtB,"cascaded="+cCascaded+" left="+wC.Left+" top="+wC.Top);
            // 3) User actually interacts with A -> next window D cascades from A
            wA.ReserveMovedPlacement(new Rect(120,100,720,520));
            Program.IsSelfTest=true;
            wD=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=720,Height=520,Left=260,Top=180};
            Program.IsSelfTest=false;
            bool dCascaded=(bool)mReserveInit.Invoke(wD,new object[]{true});
            bool dFromA=Math.Abs(wD.Left-148)<=1&&Math.Abs(wD.Top-128)<=1;
            Assert("placement.liveInteractionCascadesFromTouchedWindow",dCascaded&&dFromA,"cascaded="+dCascaded+" left="+wD.Left+" top="+wD.Top);
            // 4) Programmatic close with suppressClosePlacement does not set lastInteractionWasClose
            fSuppress.SetValue(wB,true);
            mRecordClose.Invoke(wB,null);
            Assert("placement.programmaticCloseOptOut",!(bool)fWasClose.GetValue(null)&&(int)fInFlight.GetValue(null)==0,
                "wasClose="+fWasClose.GetValue(null)+" inFlight="+fInFlight.GetValue(null));
            // 5) Standalone modifier / OS switch keys do not count as window interaction
            var mNonKey=typeof(MainWindow).GetMethod("IsNonInteractionKey",members);
            var src=System.Windows.PresentationSource.FromVisual(wA);
            if(mNonKey!=null&&src!=null){
                var kb=System.Windows.Input.Keyboard.PrimaryDevice;
                var altEv=new System.Windows.Input.KeyEventArgs(kb,src,0,System.Windows.Input.Key.LeftAlt);
                var winEv=new System.Windows.Input.KeyEventArgs(kb,src,0,System.Windows.Input.Key.LWin);
                var ctrlEv=new System.Windows.Input.KeyEventArgs(kb,src,0,System.Windows.Input.Key.LeftCtrl);
                var aEv=new System.Windows.Input.KeyEventArgs(kb,src,0,System.Windows.Input.Key.A);
                bool nonOk=(bool)mNonKey.Invoke(null,new object[]{altEv})&&(bool)mNonKey.Invoke(null,new object[]{winEv})&&
                    (bool)mNonKey.Invoke(null,new object[]{ctrlEv})&&!(bool)mNonKey.Invoke(null,new object[]{aEv});
                Assert("placement.modifierKeysIgnoredAsInteraction",nonOk,"nonOk="+nonOk);
            }
        }finally{
            Program.IsSelfTest=oldSelfTest;
            fRemembered.SetValue(null,oldRemembered);fLastClosed.SetValue(null,oldLastClosed);fLastMoved.SetValue(null,oldLastMoved);fWasClose.SetValue(null,oldWasClose);fInFlight.SetValue(null,oldInFlight);
            SafeClose(wD);SafeClose(wC);SafeClose(wB);SafeClose(wA);
        }
    }

    static void CaseNonMarkdownDefaultTxt(string outRoot){
        string dir=Path.Combine(outRoot,"non-md-txt");
        Directory.CreateDirectory(dir);
        string js=Path.Combine(dir,"sample.js");
        string json=Path.Combine(dir,"data.json");
        string noExt=Path.Combine(dir,"README");
        string mdUpper=Path.Combine(dir,"DOC.MD");
        string markdown=Path.Combine(dir,"notes.markdown");
        File.WriteAllText(js,"if (a === b && c !== d) return 1;\n",new UTF8Encoding(false));
        File.WriteAllText(json,"{\"a\": 1}\n",new UTF8Encoding(false));
        File.WriteAllText(noExt,"plain text === note\n",new UTF8Encoding(false));
        File.WriteAllText(mdUpper,"# Heading\n",new UTF8Encoding(false));
        File.WriteAllText(markdown,"**bold**\n",new UTF8Encoding(false));
        MainWindow w=null;
        try{
            w=OpenLargeWindow(js);
            Assert("nonmd.js-opens-txt",w.PlainText&&!w.LivePreviewAttached,"plain="+w.PlainText+" live="+w.LivePreviewAttached);
            Assert("nonmd.js-format-mismatch-false-in-txt",!FormatMismatch(js,true)&&!FormatMismatch(Path.Combine(dir,"notes.mdx"),false)&&FormatMismatch(Path.Combine(dir,"a.txt"),false)&&FormatMismatch(mdUpper,true),"");
            w.LoadFile(json);LongLineBench.Idle();
            Assert("nonmd.json-opens-txt",w.PlainText,"plain="+w.PlainText);
            w.LoadFile(noExt);LongLineBench.Idle();
            Assert("nonmd.noext-opens-txt",w.PlainText,"plain="+w.PlainText);
            w.LoadFile(mdUpper);LongLineBench.Idle();
            Assert("nonmd.MD-upper-opens-md",!w.PlainText,"plain="+w.PlainText);
            w.LoadFile(markdown);LongLineBench.Idle();
            Assert("nonmd.markdown-opens-md",!w.PlainText,"plain="+w.PlainText);
            Assert("nonmd.untitled-null-stays-md",!IsPlainTextMode(null,""),"");
        }finally{SafeClose(w);}
    }

    static bool BytesEqual(byte[] a,byte[] b){
        if(a==null||b==null||a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }
}
}
}
