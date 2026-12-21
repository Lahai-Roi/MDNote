using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using Microsoft.Win32;

namespace MDNote {
public partial class MainWindow {
    DiffWindow diffWindow;
    DiffHostBridge diffHostBridge;

    internal static void ApplyDiffTitleTheme(Window window, bool dark) {
        IntPtr handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        try {
            int enabled = dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, 4) != 0) DwmSetWindowAttribute(handle, 19, ref enabled, 4);
            int caption = dark ? 0x202020 : -1;
            DwmSetWindowAttribute(handle, 35, ref caption, 4);
            int ink = dark ? 0xE8E8E8 : -1;
            DwmSetWindowAttribute(handle, 36, ref ink, 4);
        } catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }

    internal Rect DiffWorkArea(out Rect ownerBounds) {
        if (!TryActualPlacement(this, out ownerBounds)) {
            Rect restore = RestoreBounds;
            ownerBounds = UsablePlacement(restore) ? restore : Rect.Empty;
        }
        Rect work = WorkAreaFor(this, ownerBounds);
        if (!(work.Width > 0) || !(work.Height > 0)) work = SystemParameters.WorkArea;
        return work;
    }

    internal void NotifyDiffSourcesChanged() {
        if (diffHostBridge != null) diffHostBridge.RaiseSourcesChanged();
    }

    internal void ShowDocumentDiff(DocumentTab initialLeft = null, DocumentTab initialRight = null) {
        if (fileOpenClosed || DocumentActionBlocked || source == null) return;
        if (diffWindow != null && diffWindow.IsLoaded) {
            if (diffWindow.WindowState == WindowState.Minimized) diffWindow.WindowState = WindowState.Normal;
            diffWindow.Activate();
            if (initialLeft != null || initialRight != null) {
                diffWindow.ReloadWithSelection(MakeTabDiffOption(initialLeft), MakeTabDiffOption(initialRight));
            }
            return;
        }
        if (diffHostBridge == null) diffHostBridge = new DiffHostBridge(this);
        DocumentTab leftTab = initialLeft ?? activeDocument;
        DocumentTab rightTab = initialRight;
        DiffSourceOption leftOpt = null;
        DiffSourceOption rightOpt = null;
        if (rightTab == null && leftTab != null) {
            int leftIdx = documents.IndexOf(leftTab);
            if (documents.Count >= 2) {
                int otherIdx = leftIdx == 0 ? 1 : 0;
                leftOpt = MakeTabDiffOption(leftTab);
                rightOpt = MakeTabDiffOption(documents[otherIdx]);
            } else {
                string file = TabFilePath(leftTab);
                if (!String.IsNullOrEmpty(file)) {
                    leftOpt = MakeSavedDiffOption(leftTab);
                    rightOpt = MakeTabDiffOption(leftTab);
                } else {
                    leftOpt = MakeTabDiffOption(leftTab);
                }
            }
        } else {
            leftOpt = MakeTabDiffOption(leftTab);
            rightOpt = MakeTabDiffOption(rightTab);
        }
        var window = new DiffWindow(this, diffHostBridge, leftOpt, rightOpt);
        diffWindow = window;
        EventHandler closeDiff = delegate {
            if (Object.ReferenceEquals(diffWindow, window)) {
                try { window.Close(); } catch (InvalidOperationException) { }
            }
        };
        Closed += closeDiff;
        window.SourceInitialized += delegate { window.RefreshTheme(dark); };
        diffWindow.Closed += delegate {
            Closed -= closeDiff;
            if (Object.ReferenceEquals(diffWindow, window)) diffWindow = null;
        };
        if (Program.IsSelfTest) {
            diffWindow.ShowActivated = false;
            diffWindow.ShowInTaskbar = false;
        }
        diffWindow.Show();
    }

    string TabDisplayTitle(DocumentTab tab, int index) {
        string file = TabFilePath(tab);
        string name = String.IsNullOrEmpty(file) ? T("새 문서") : Path.GetFileName(file);
        bool dirty = Object.ReferenceEquals(tab, activeDocument) ? HasUnsavedChanges : tab.Dirty;
        return (dirty ? "* " : "") + name + " (#" + (index + 1).ToString() + ")";
    }

    DiffSourceOption MakeTabDiffOption(DocumentTab tab) {
        if (tab == null) return null;
        int idx = documents.IndexOf(tab);
        if (idx < 0) return null;
        string file = TabFilePath(tab);
        bool canEdit = IsTabDiffEditable(tab);
        return new DiffSourceOption {
            Id = "tab:" + idx.ToString(),
            Label = TabDisplayTitle(tab, idx),
            FullPath = file,
            IsTab = true,
            IsEditable = canEdit,
            TabToken = tab
        };
    }

    bool IsTabDiffEditable(DocumentTab tab) {
        return Object.ReferenceEquals(tab, activeDocument)
            ? editing && source != null && source.Document != null
            : tab.Editing && tab.Source != null && tab.Source.Document != null;
    }

    DiffSourceOption MakeSavedDiffOption(DocumentTab tab) {
        if (tab == null) return null;
        int idx = documents.IndexOf(tab);
        string file = TabFilePath(tab);
        if (idx < 0 || String.IsNullOrEmpty(file)) return null;
        return new DiffSourceOption {
            Id = "saved:" + idx.ToString(),
            Label = T("저장본 (디스크)") + " — " + Path.GetFileName(file),
            FullPath = file,
            IsTab = false,
            IsEditable = false,
            TabToken = tab
        };
    }

    sealed class DiffHostBridge : IDiffHost {
        readonly MainWindow owner;
        internal DiffHostBridge(MainWindow owner) { this.owner = owner; }
        public event EventHandler SourcesChanged;
        internal void RaiseSourcesChanged() {
            EventHandler handler = SourcesChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
        public string Translate(string key) { return owner.T(key); }
        public string EditorFontFamily { get { return owner.family; } }
        public double EditorFontSize { get { return owner.fontSize; } }

        public List<DiffSourceOption> GetSourceOptions() {
            var list = new List<DiffSourceOption>();
            for (int i = 0; i < owner.documents.Count; i++) {
                DocumentTab tab = owner.documents[i];
                DiffSourceOption tabOpt = owner.MakeTabDiffOption(tab);
                if (tabOpt != null) list.Add(tabOpt);
                DiffSourceOption savedOpt = owner.MakeSavedDiffOption(tab);
                if (savedOpt != null) list.Add(savedOpt);
            }
            return list;
        }

        public DiffSnapshotData CaptureSnapshot(DiffSourceOption option) {
            if (option == null) return new DiffSnapshotData { Text = new StringTextSource(""), DisplayTitle = "" };
            DocumentTab savedTab = option.TabToken as DocumentTab;
            int? explicitCp = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.explicitCodePage : savedTab.ExplicitCodePage);
            System.Text.Encoding knownEnc = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.documentEncoding : savedTab.Encoding);
            int? inferredCp = DocumentEncoding.InferredLegacyCodePage(explicitCp, knownEnc);
            string expectedFp = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.documentFingerprint : savedTab.Fingerprint);
            if (option.IsTab) {
                DocumentTab tab = option.TabToken as DocumentTab;
                if (tab == null || !owner.documents.Contains(tab))
                    return new DiffSnapshotData { ErrorKey = "선택한 탭이 닫혔습니다.", ErrorMessage = owner.T("선택한 탭이 닫혔습니다."), DisplayTitle = option.Label };
                if (Object.ReferenceEquals(tab, owner.activeDocument) && owner.source != null && owner.source.Document != null) {
                    return new DiffSnapshotData {
                        Text = owner.source.Document.CreateSnapshot(),
                        Version = owner.source.Document.Version, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp,
                        DisplayTitle = option.Label
                    };
                }
                if (tab.Source != null && tab.Source.Document != null) {
                    return new DiffSnapshotData {
                        Text = tab.Source.Document.CreateSnapshot(),
                        Version = tab.Source.Document.Version, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp,
                        DisplayTitle = option.Label
                    };
                }
                if (!tab.TextElided) {
                    return new DiffSnapshotData {
                        Text = new StringTextSource(tab.Text ?? ""),
                        Version = null, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp,
                        DisplayTitle = option.Label
                    };
                }
                string tabFile = owner.TabFilePath(tab);
                if (!String.IsNullOrEmpty(tabFile)) {
                    return new DiffSnapshotData { DiskPath = tabFile, NeedsDiskRead = true, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp, DisplayTitle = option.Label };
                }
                return new DiffSnapshotData { Text = new StringTextSource(""), DisplayTitle = option.Label };
            }
            if (!String.IsNullOrEmpty(option.FullPath)) {
                return new DiffSnapshotData { DiskPath = option.FullPath, NeedsDiskRead = true, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp, DisplayTitle = option.Label };
            }
            return new DiffSnapshotData { Text = new StringTextSource(""), DisplayTitle = option.Label };
        }

        public DiffSnapshotData ResolveDiskSnapshot(DiffSnapshotData descriptor, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            OpenedFile loaded = ReadOpenCandidate(descriptor.DiskPath, descriptor.CodePage,
                owner.T("폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다."), token, null, descriptor.InferredCodePage, descriptor.ExpectedFingerprint);
            if (loaded.Error is FileNotFoundException || loaded.Error is DirectoryNotFoundException)
                throw new FileNotFoundException(owner.T("파일을 찾을 수 없습니다."), loaded.Error);
            if (loaded.Error != null) throw loaded.Error;
            descriptor.Text = new StringTextSource(loaded.Buffer ?? loaded.Text ?? "");
            descriptor.LastWriteTimeUtc = loaded.Stamp.Utc;
            descriptor.FileLength = loaded.Stamp.Length;
            descriptor.NeedsDiskRead = false;
            return descriptor;
        }

        public DiffSourceOption PickExternalFile(Window dialogOwner) {
            var dialog = new OpenFileDialog {
                Filter = owner.T("Markdown / 텍스트|*.md;*.markdown;*.txt|모든 파일|*.*"),
                CheckFileExists = true
            };
            bool? ok = owner.RunModalDialog(delegate { return dialog.ShowDialog(dialogOwner ?? owner); });
            if (ok != true || String.IsNullOrEmpty(dialog.FileName)) return null;
            return CreateFileOption(dialog.FileName);
        }

        public DiffSourceOption CreateFileOption(string fullPath) {
            if (String.IsNullOrEmpty(fullPath)) return null;
            return new DiffSourceOption {
                Id = "file:" + fullPath,
                Label = Path.GetFileName(fullPath),
                FullPath = fullPath,
                IsTab = false,
                IsEditable = false,
                TabToken = null
            };
        }

        public bool CanApplyHunkTo(DiffSourceOption target) {
            if (target == null || !target.IsTab || owner.fileOpenClosed || owner.DocumentActionBlocked) return false;
            DocumentTab tab = target.TabToken as DocumentTab;
            if (tab == null || !owner.documents.Contains(tab)) return false;
            return owner.IsTabDiffEditable(tab);
        }

        int applyGeneration;
        public bool IsApplyParked { get; private set; }
        public void CancelPendingApply() { applyGeneration++; IsApplyParked = false; }

        public void BeginApplyHunk(DiffSourceOption target, ITextSourceVersion expectedTargetVersion,
            DiffSourceOption sourceOption, ITextSourceVersion expectedSourceVersion,
            int targetStartLine, int targetLineCount, string[] sourceLines, int sourceStartLine, int sourceLineCount, Action<bool,string> completed) {
            int generation = ++applyGeneration;
            IsApplyParked = false;
            bool finished = false;
            Func<bool> isCurrent = delegate { return !finished && generation == applyGeneration; };
            Action<bool,string> finishOnce = delegate(bool ok, string message) {
                if (!isCurrent()) return;
                finished = true;
                IsApplyParked = false;
                completed(ok, message);
            };
            Action onDropped = delegate { finishOnce(false, "대상 탭이 바뀌어 반영을 취소했습니다."); };
            if (target == null || !target.IsTab || expectedTargetVersion == null) {
                finishOnce(false, "수정 가능한 열린 탭에만 변경을 반영할 수 있습니다."); return;
            }
            DocumentTab targetTab = target.TabToken as DocumentTab;
            if (!CanApplyHunkTo(target) || !owner.CanRunTabAction()) {
                finishOnce(false, "지금은 문서를 수정할 수 없습니다."); return;
            }
            Action apply = delegate {
                if (!isCurrent()) return;
                IsApplyParked = false;
                ApplyHunkAfterActiveComposition(targetTab, expectedTargetVersion, sourceOption, expectedSourceVersion,
                    targetStartLine, targetLineCount, sourceLines, sourceStartLine, sourceLineCount, isCurrent, finishOnce, onDropped);
            };
            if (!Object.ReferenceEquals(targetTab, owner.activeDocument) && owner.EditorOwnsComposition()) {
                IsApplyParked = true;
                owner.RunAfterEditorComposition("apply diff hunk", apply, onDropped: onDropped);
                return;
            }
            apply();
        }

        void ApplyHunkAfterActiveComposition(DocumentTab targetTab, ITextSourceVersion expectedTargetVersion,
            DiffSourceOption sourceOption, ITextSourceVersion expectedSourceVersion,
            int targetStartLine, int targetLineCount, string[] sourceLines, int sourceStartLine, int sourceLineCount,
            Func<bool> isCurrent, Action<bool,string> finishOnce, Action onDropped) {
            if (targetTab == null || !owner.documents.Contains(targetTab) || !owner.CanRunTabAction() ||
                owner.DocumentActionBlocked || !owner.IsTabDiffEditable(targetTab)) {
                finishOnce(false, "지금은 문서를 수정할 수 없습니다."); return;
            }
            if (!Object.ReferenceEquals(targetTab, owner.activeDocument)) {
                try { owner.SelectTabForSwitchCore(targetTab, null, false); }
                catch (Exception ex) { finishOnce(false, ex.Message); return; }
            }
            if (!Object.ReferenceEquals(targetTab, owner.activeDocument) || !owner.IsTabDiffEditable(targetTab)) {
                finishOnce(false, "대상 탭이 수정 모드가 아닙니다."); return;
            }
            TextDocument expectedDoc = owner.source.Document;
            DocumentTab sourceTab = sourceOption != null && sourceOption.IsTab ? sourceOption.TabToken as DocumentTab : null;
            Func<string> validate = delegate {
                if (!isCurrent() || !owner.CanRunTabAction())
                    return "지금은 문서를 수정할 수 없습니다.";
                if (!Object.ReferenceEquals(targetTab, owner.activeDocument) || !owner.IsTabDiffEditable(targetTab) || !Object.ReferenceEquals(owner.source.Document, expectedDoc)) {
                    return "대상 탭이 바뀌어 반영을 취소했습니다.";
                }
                if (!Object.ReferenceEquals(expectedDoc.Version, expectedTargetVersion)) {
                    return "문서가 변경되어 비교 결과를 새로 고칩니다.";
                }
                if (sourceTab != null) {
                    if (!owner.documents.Contains(sourceTab)) {
                        return "원본 탭이 닫혀 반영을 취소했습니다.";
                    }
                    TextDocument srcDoc = Object.ReferenceEquals(sourceTab, owner.activeDocument)
                        ? owner.source.Document
                        : (sourceTab.Source != null ? sourceTab.Source.Document : null);
                    if (!Object.ReferenceEquals(srcDoc == null ? null : srcDoc.Version, expectedSourceVersion))
                        return "원본 문서가 변경되어 비교 결과를 새로 고칩니다.";
                }
                return null;
            };
            string error = validate();
            if (error != null) { finishOnce(false, error); return; }
            IsApplyParked = true;
            owner.source.RunAfterComposition(delegate {
                if (!isCurrent()) return;
                IsApplyParked = false;
                string message = validate();
                if (message != null) { finishOnce(false, message); return; }
                bool applied = false;
                try {
                int replaceOffset, replaceLength;
                string replaceText;
                if (!DocumentDiff.TryBuildHunkEdit(expectedDoc, targetStartLine, targetLineCount,
                    sourceLines, sourceStartLine, sourceLineCount, owner.documentNewline,
                    out replaceOffset, out replaceLength, out replaceText)) {
                    message = "변경 범위를 계산할 수 없습니다.";
                } else if (owner.LiveFormat) {
                    var cmd = new CommandResult {
                        SelectionStart = replaceOffset,
                        SelectionLength = 0
                    };
                    cmd.Edits.Add(new SourceEdit { Offset = replaceOffset, Length = replaceLength, Text = replaceText });
                    applied = owner.ExecuteLiveCommandCore(expectedDoc, replaceOffset, replaceLength, delegate { return cmd; }, true, focusSource: false);
                } else {
                    owner.source.RunBulkUpdate(delegate {
                        using (expectedDoc.RunUpdate()) {
                            expectedDoc.Replace(replaceOffset, replaceLength, replaceText);
                        }
                        owner.source.Select(Math.Min(replaceOffset, expectedDoc.TextLength), 0);
                    });
                    applied = true;
                }
                } catch (Exception ex) { message = ex.Message; }
                finishOnce(applied, applied ? null : message ?? "보호된 영역이라 변경을 반영할 수 없습니다.");
            }, onDropped: onDropped);
        }
    }
}
}
