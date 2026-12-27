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
    bool diffBlockedByDialog;
    void RefreshDiffAfterDialog() {
        if (!diffBlockedByDialog || DocumentActionBlocked) return;
        diffBlockedByDialog = false;
        NotifyDiffSourcesChanged();
    }
    void DropReloadedSelection() {
        if (diffHostBridge != null && source != null) diffHostBridge.DocumentReloaded(source.Document);
    }

#if PROBES
    internal static Func<IDataObject> DiffClipboardSource;
#endif
    DocumentTab diskCompareTab;
    bool diskCompareQueued;
    void RequestDiskCompare(DocumentTab tab) {
        diskCompareTab = tab;
        ScheduleDiskCompare();
    }
    void ScheduleDiskCompare() {
        if (diskCompareTab == null || diskCompareQueued) return;
        diskCompareQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate {
            diskCompareQueued = false;
            DocumentTab tab = diskCompareTab;
            if (tab == null) return;
            if (fileOpenClosed || placementClosed || closeApproved || sessionEnding) { diskCompareTab = null; return; }
            if (!CanRunTabAction()) return;
            diskCompareTab = null;
            RunAfterEditorComposition("compare disk", delegate {
                if (documents.Contains(tab)) ShowDiffOptions(MakeSavedDiffOption(tab), MakeTabDiffOption(tab));
            });
        }));
    }

    internal void CompareWithClipboardFromMenu() {
        if (fileOpenClosed || DocumentActionBlocked || source == null || source.Document == null) return;
        var copy = new ClipboardCopy(this);
        string problem = copy.ErrorKey(PlainText);
        if (problem != null) { ShowStatusNotice(T(problem)); return; }
        RunAfterEditorComposition("compare clipboard", delegate {
            if (fileOpenClosed || DocumentActionBlocked || source == null || source.Document == null) return;
            if (diffHostBridge == null) diffHostBridge = new DiffHostBridge(this);
            int first, last;
            DiffSourceOption mine = SelectedDiffLines(out first, out last)
                ? diffHostBridge.TrackSelection(activeDocument, source.Document, first, last)
                : MakeTabDiffOption(activeDocument);
            diffHostBridge.UseClipboard(copy);
            ShowDiffOptions(diffHostBridge.ClipboardOption(), mine);
        });
    }

    bool SelectedDiffLines(out int first, out int last) {
        first = last = 0;
        var rectangle = source.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
        if (rectangle != null && MultiRowRectangle()) {
            first = Math.Min(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            last = Math.Max(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            return true;
        }
        int start = source.SelectionStart, length = source.SelectionLength;
        if (length <= 0) return false;
        first = source.Document.GetLineByOffset(start).LineNumber;
        last = source.Document.GetLineByOffset(start + length - 1).LineNumber;
        return true;
    }

    void ShowDiffOptions(DiffSourceOption left, DiffSourceOption right) {
        if (fileOpenClosed || DocumentActionBlocked || source == null) return;
        if (!BringDiffForward()) { OpenDiffWindow(left, right); return; }
        diffWindow.ReloadWithSelection(left, right);
    }

    bool BringDiffForward() {
        if (diffWindow == null || !diffWindow.IsLoaded) return false;
        if (diffWindow.WindowState == WindowState.Minimized) diffWindow.WindowState = WindowState.Normal;
        if (Topmost) diffWindow.SetAlwaysOnTop(true);
        diffWindow.Activate();
        return true;
    }

    internal void ShowDocumentDiff(DocumentTab initialLeft = null, DocumentTab initialRight = null) {
        if (fileOpenClosed || DocumentActionBlocked || source == null) return;
        if (BringDiffForward()) {
            if (initialLeft != null || initialRight != null) {
                diffWindow.ReloadWithSelection(MakeTabDiffOption(initialLeft), MakeTabDiffOption(initialRight));
            }
            return;
        }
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
        OpenDiffWindow(leftOpt, rightOpt);
    }

    bool compareMineLeft;
    void SetCompareMineLeft(bool value) {
        if (compareMineLeft == value) return;
        ShowCompareMineLeft(value);
        SyncOtherWindowPreferences(delegate(MainWindow other) {
            other.ShowCompareMineLeft(value);
            if (other.savedPreferences != null) { other.savedPreferences.CompareMineLeft = value; other.lastPreferences = null; }
        });
        SavePreferences();
    }
    void ShowCompareMineLeft(bool value) {
        compareMineLeft = value;
        if (diffWindow != null) diffWindow.RefreshMineSide();
    }

    void OpenDiffWindow(DiffSourceOption leftOpt, DiffSourceOption rightOpt) {
        if (diffHostBridge == null) diffHostBridge = new DiffHostBridge(this);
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
            if (Object.ReferenceEquals(diffWindow, window)) { diffWindow = null; diffHostBridge.Release(); }
        };
        if (Topmost) diffWindow.SetAlwaysOnTop(true);
        if (Program.IsSelfTest) {
            diffWindow.ShowActivated = false;
            diffWindow.ShowInTaskbar = false;
        }
        diffWindow.Show();
    }

    string TabDisplayName(DocumentTab tab) {
        string file = TabFilePath(tab);
        return String.IsNullOrEmpty(file) ? T("새 문서") : Path.GetFileName(file);
    }

    string TabDisplayTitle(DocumentTab tab, int index) {
        bool dirty = Object.ReferenceEquals(tab, activeDocument) ? HasUnsavedChanges : tab.Dirty;
        return (dirty ? "* " : "") + TabDisplayName(tab) + " (#" + (index + 1).ToString() + ")";
    }

    TextDocument TabDocument(DocumentTab tab) {
        SourceEditor editor = Object.ReferenceEquals(tab, activeDocument) ? source : tab.Source;
        return editor == null ? null : editor.Document;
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

    sealed class ClipboardCopy {
        readonly MainWindow owner;
        readonly PasteSnapshot snapshot;
        readonly ITextSource[] converted = new ITextSource[2];
        internal ClipboardCopy(MainWindow owner) {
            this.owner = owner;
            IDataObject data;
#if PROBES
            if (DiffClipboardSource != null) data = DiffClipboardSource();
            else
#endif
            if (!ClipboardRetry.TryGetDataObject(out data)) data = null;
            if (data != null) snapshot = owner.CapturePaste(data, false);
        }
        internal bool HasText { get { return snapshot != null && !String.IsNullOrEmpty(snapshot.Value); } }
        internal string ErrorKey(bool raw) {
            if (snapshot == null) return "클립보드를 열 수 없습니다. 잠시 후 다시 시도하세요.";
            return Text(raw).TextLength == 0 ? "클립보드에 글자가 없습니다." : null;
        }
        internal ITextSource Text(bool raw) {
            int slot = raw ? 1 : 0;
            if (converted[slot] == null) converted[slot] = new StringTextSource((raw ? snapshot.Value : Markdown()) ?? "");
            return converted[slot];
        }
        string Markdown() {
            if (!String.IsNullOrEmpty(snapshot.Markdown)) return snapshot.Markdown;
            if (!snapshot.HasHtml && !snapshot.HasRtf && !snapshot.Spreadsheet) return snapshot.Value;
            if (snapshot.HasHtml && SameHtmlText(snapshot.Html, snapshot.Value)) return snapshot.Value;
            string rich = owner.ResolveRichPaste(CapturedPasteData(snapshot, false), snapshot.Value);
            if (rich == null) return snapshot.Value;
            bool plain = MarkdownClipboard.FirstExternalSpace(snapshot.Value) < 0
                ? AddsNoFormatting(rich, snapshot.Value) : SamePlainText(rich, snapshot.Value, true);
            return plain ? snapshot.Value : rich;
        }
        static bool UnwrapHtml(string html, ref int from, ref int end, string open, string close, bool trim = true) {
            if (trim) {
                while (from < end && PasteSpace(html[from])) from++;
                while (end > from && PasteSpace(html[end - 1])) end--;
            }
            if (end - from < open.Length + close.Length || !PasteEquals(html, from, from + open.Length, open) ||
                !PasteEquals(html, end - close.Length, end, close)) return false;
            from += open.Length;
            end -= close.Length;
            return true;
        }
        static bool SameHtmlText(string html, string plain) {
            if (String.IsNullOrEmpty(plain) || pasteInTableCell) return false;
            int a = 0, end = html.Length, b = 0, stop = plain.Length;
            bool header = html.StartsWith("Version:", StringComparison.OrdinalIgnoreCase);
            if (header) {
                a = html.IndexOf('<');
                if (a < 0) return false;
            }
            UnwrapHtml(html, ref a, ref end, "<html>", "</html>");
            UnwrapHtml(html, ref a, ref end, "<body>", "</body>");
            bool fragment = UnwrapHtml(html, ref a, ref end, "<!--StartFragment-->", "<!--EndFragment-->");
            if (header && !fragment) return false;
            bool pre = UnwrapHtml(html, ref a, ref end, "<pre>", "</pre>");
            if (pre) {
                UnwrapHtml(html, ref a, ref end, "<code>", "</code>", false);
                TrimBreaks(html, ref a, ref end);
            } else {
                if (!UnwrapHtml(html, ref a, ref end, "<p>", "</p>") &&
                    !UnwrapHtml(html, ref a, ref end, "<div>", "</div>")) return false;
                if (a == end || Char.IsWhiteSpace(html[a]) || Char.IsWhiteSpace(html[end - 1]) ||
                    !MarkdownPlainText.BareLine(html, a, end)) return false;
            }
            TrimBreaks(plain, ref b, ref stop);
            Dictionary<PasteSlice, char> entities = null;
            while (a < end && b < stop) {
                char x = html[a++], y = plain[b++];
                if (x == '<' || x == '\u200B' || x == '\uFEFF') return false;
                if (x == '&') {
                    int semi = MarkdownPlainText.FindEntityEnd(html, a - 1, end);
                    if (semi < a) return false;
                    var entity = new PasteSlice(html, a - 1, semi + 2 - a);
                    if (entities == null) entities = new Dictionary<PasteSlice, char>();
                    if (!entities.TryGetValue(entity, out x)) {
                        string decoded = System.Net.WebUtility.HtmlDecode(entity.ToString());
                        if (decoded.Length != 1 || IsBreak(decoded[0]) || decoded[0] == '\u200B' || decoded[0] == '\uFEFF') return false;
                        entities.Add(entity, x = decoded[0]);
                    }
                    a = semi + 1;
                }
                if (!pre && PasteSpace(x) && (x != ' ' || html[a - 2] == ' ')) return false;
                if (x == '\r') {
                    if (a < end && html[a] == '\n') a++;
                    x = '\n';
                }
                if (y == '\r') {
                    if (b < stop && plain[b] == '\n') b++;
                    y = '\n';
                }
                if (x != y && (x == '\u00A0' ? ' ' : x) != (y == '\u00A0' ? ' ' : y)) return false;
            }
            return a == end && b == stop;
        }
        static bool AddsNoFormatting(string markdown, string text) {
            return !String.IsNullOrEmpty(text) && SamePlainText(markdown, text, false);
        }
        static bool IsBreak(char c) { return c == '\r' || c == '\n'; }
        static void TrimBreaks(string value, ref int from, ref int end) {
            while (from < end && IsBreak(value[from])) from++;
            while (end > from && IsBreak(value[end - 1])) end--;
        }
        static bool UnwrapFence(string rich, ref int from, ref int end) {
            int first = from;
            while (first < end && rich[first] == '`') first++;
            int width = first - from;
            if (width < 3 || first == end || !IsBreak(rich[first])) return false;
            int body = first + (rich[first] == '\r' && first + 1 < end && rich[first + 1] == '\n' ? 2 : 1);
            int last = end - width;
            if (last <= body || !IsBreak(rich[last - 1]) || String.CompareOrdinal(rich, from, rich, last, width) != 0) return false;
            from = body;
            end = last;
            TrimBreaks(rich, ref from, ref end);
            return true;
        }
        static bool SamePlainText(string rich, string plain, bool external) {
            int a = 0, b = 0, end = rich.Length, stop = plain.Length;
            TrimBreaks(rich, ref a, ref end);
            TrimBreaks(plain, ref b, ref stop);
            bool decoded = false, escapes = false;
            if (!UnwrapFence(rich, ref a, ref end)) {
                int amp = rich.IndexOf('&', a, end - a);
                escapes = rich.IndexOf('\\', a, end - a) >= 0;
                if (amp >= 0 && rich.IndexOf(';', amp, end - amp) >= 0 ||
                    rich.IndexOf(MarkdownPlainText.EscapeLead, a, end - a) >= 0 ||
                    escapes && (rich.IndexOf('`', a, end - a) >= 0 || rich.IndexOf('<', a, end - a) >= 0)) {
                    rich = MarkdownPlainText.DecodeLiteral(MarkdownClipboard.CanonicalNewlines(rich.Substring(a, end - a)));
                    a = 0;
                    end = rich.Length;
                    decoded = true;
                    escapes = false;
                }
            }
            if (!external && !decoded && !escapes && end - a == stop - b &&
                String.CompareOrdinal(rich, a, plain, b, end - a) == 0) return true;
            while (b < stop) {
                char y = plain[b++];
                if (external && y >= '\u00A0') {
                    if (y == '\u00A0') y = ' ';
                    else if (MarkdownClipboard.RemoveExternalSpace(plain, b - 1)) continue;
                }
                if (a >= end) return false;
                char x = rich[a++];
                if (escapes && x == '\\' && a < end && MarkdownPlainText.EscapablePunctuation.IndexOf(rich[a]) >= 0) x = rich[a++];
                if (y == '\r') {
                    if (b < stop && plain[b] == '\n') b++;
                    y = '\n';
                }
                if (x == '\r' && !decoded) {
                    if (a < end && rich[a] == '\n') a++;
                    x = '\n';
                }
                if (x != y) return false;
            }
            return a == end;
        }
    }

    sealed class DiffHostBridge : IDiffHost {
        readonly MainWindow owner;
        ClipboardCopy clipboard;
        DocumentTab selectionTab;
        DiffFrame selectionFrame;
        string selectionId, selectionLabel;
        int selectionCount;
        ITextSourceVersion verbatimVersion;
        bool selectionVerbatim;
        internal DiffHostBridge(MainWindow owner) { this.owner = owner; }
        internal void Release() { clipboard = null; DropSelection(); }
        void DropSelection() {
            selectionFrame = null; selectionTab = null; selectionId = null; selectionLabel = null;
            verbatimVersion = null; selectionVerbatim = false;
        }
        internal void DocumentReloaded(TextDocument document) {
            if (selectionFrame != null && Object.ReferenceEquals(selectionFrame.Document, document)) selectionFrame = null;
        }
        public void ReadClipboard() { clipboard = new ClipboardCopy(owner); }
        internal void UseClipboard(ClipboardCopy copy) { clipboard = copy; }
        internal DiffSourceOption ClipboardOption() {
            return new DiffSourceOption { Id = DiffSourceOption.ClipboardId, Label = owner.T("클립보드") };
        }
        internal DiffSourceOption TrackSelection(DocumentTab tab, TextDocument document, int firstLine, int lastLine) {
            DropSelection();
            selectionTab = tab;
            selectionId = DiffSourceOption.SelectionPrefix + (++selectionCount).ToString();
            selectionFrame = new DiffFrame(document, firstLine, lastLine);
            return SelectionOption();
        }
        DiffSourceOption SelectionOption() {
            if (selectionFrame != null && (!owner.documents.Contains(selectionTab) || !Object.ReferenceEquals(owner.TabDocument(selectionTab), selectionFrame.Document)))
                selectionFrame = null;
            bool usable = selectionFrame != null && selectionFrame.IsAvailable;
            if (usable) {
                int first = selectionFrame.FirstLine, last = selectionFrame.LastLine;
                selectionLabel = String.Format(owner.T("선택한 부분 — {0} ({1}줄)"), owner.TabDisplayName(selectionTab),
                    first == last ? first.ToString() : first.ToString() + "–" + last.ToString());
            }
            return new DiffSourceOption {
                Id = selectionId, Label = selectionLabel, IsTab = true,
                IsEditable = usable && owner.IsTabDiffEditable(selectionTab), TabToken = selectionTab
            };
        }
        DiffFrame SelectionFrame(DiffSourceOption option) {
            return selectionFrame != null && String.Equals(option.Id, selectionId, StringComparison.Ordinal) &&
                owner.documents.Contains(selectionTab) && Object.ReferenceEquals(owner.TabDocument(selectionTab), selectionFrame.Document) ? selectionFrame : null;
        }
        bool IsPlainText(DiffSourceOption option) {
            if (option == null) return false;
            DocumentTab tab = option.IsTab ? option.TabToken as DocumentTab : null;
            if (tab != null) return Object.ReferenceEquals(tab, owner.activeDocument) ? owner.PlainText : tab.PlainText;
            return MainWindow.IsPlainTextPath(option.FullPath);
        }
        DiffSnapshotData FailedSnapshot(string key, DiffSourceOption option) {
            return new DiffSnapshotData { ErrorKey = key, ErrorMessage = owner.T(key), DisplayTitle = option.Label };
        }
        DiffSnapshotData CaptureClipboard(DiffSourceOption option, DiffSourceOption counterpart) {
            bool raw = IsPlainText(counterpart) || clipboard != null && clipboard.HasText && IsVerbatimSelection(counterpart);
            string problem = clipboard == null ? "클립보드에 글자가 없습니다." : clipboard.ErrorKey(raw);
            if (problem != null) return FailedSnapshot(problem, option);
            return new DiffSnapshotData { Text = clipboard.Text(raw), DisplayTitle = option.Label };
        }
        bool IsVerbatimSelection(DiffSourceOption option) {
            DiffFrame frame = option != null && option.IsSelection ? SelectionFrame(option) : null;
            if (frame == null) return false;
            if (!frame.IsAvailable || Object.ReferenceEquals(frame.TextVersion, verbatimVersion)) return selectionVerbatim;
            verbatimVersion = frame.TextVersion;
            selectionVerbatim = true;
            int last = frame.LastLine;
            for (DocumentLine line = frame.Document.GetLineByNumber(frame.FirstLine); selectionVerbatim && line != null && line.LineNumber <= last; line = line.NextLine)
                selectionVerbatim = ClassifyPasteTarget(frame.Document, line).InsideVerbatim;
            return selectionVerbatim;
        }
        DiffSnapshotData CaptureSelection(DiffSourceOption option) {
            if (!owner.documents.Contains(option.TabToken as DocumentTab)) return FailedSnapshot("선택한 탭이 닫혔습니다.", option);
            DiffFrame frame = SelectionFrame(option);
            if (frame == null) return FailedSnapshot("선택한 부분이 없어졌습니다.", option);
            bool available = frame.IsAvailable;
            return new DiffSnapshotData {
                Text = frame.Text, Version = frame.TextVersion, FirstLine = frame.FirstLine, SurroundingsChanged = !available, DisplayTitle = option.Label
            };
        }
        public event EventHandler SourcesChanged;
        internal void RaiseSourcesChanged() {
            EventHandler handler = SourcesChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
        public string Translate(string key) { return owner.T(key); }
        public string EditorFontFamily { get { return owner.family; } }
        public double EditorFontSize { get { return owner.fontSize; } }
        public bool MineOnLeft { get { return owner.compareMineLeft; } set { owner.SetCompareMineLeft(value); } }

        public List<DiffSourceOption> GetSourceOptions() {
            var list = new List<DiffSourceOption>();
            list.Add(ClipboardOption());
            if (selectionId != null) list.Add(SelectionOption());
            for (int i = 0; i < owner.documents.Count; i++) {
                DocumentTab tab = owner.documents[i];
                DiffSourceOption tabOpt = owner.MakeTabDiffOption(tab);
                if (tabOpt != null) list.Add(tabOpt);
                DiffSourceOption savedOpt = owner.MakeSavedDiffOption(tab);
                if (savedOpt != null) list.Add(savedOpt);
            }
            return list;
        }

        public DiffSnapshotData CaptureSnapshot(DiffSourceOption option, DiffSourceOption counterpart = null) {
            if (option == null) return new DiffSnapshotData { Text = new StringTextSource(""), DisplayTitle = "" };
            if (option.IsClipboard) return CaptureClipboard(option, counterpart);
            if (option.IsSelection) return CaptureSelection(option);
            DocumentTab savedTab = option.TabToken as DocumentTab;
            int? explicitCp = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.explicitCodePage : savedTab.ExplicitCodePage);
            System.Text.Encoding knownEnc = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.documentEncoding : savedTab.Encoding);
            int? inferredCp = DocumentEncoding.InferredLegacyCodePage(explicitCp, knownEnc);
            string expectedFp = savedTab == null ? null : (Object.ReferenceEquals(savedTab, owner.activeDocument) ? owner.documentFingerprint : savedTab.Fingerprint);
            if (option.IsTab) {
                DocumentTab tab = option.TabToken as DocumentTab;
                if (tab == null || !owner.documents.Contains(tab))
                    return new DiffSnapshotData { ErrorKey = "선택한 탭이 닫혔습니다.", ErrorMessage = owner.T("선택한 탭이 닫혔습니다."), DisplayTitle = option.Label };
                TextDocument document = Object.ReferenceEquals(tab, owner.activeDocument) && owner.source != null ? owner.source.Document : null;
                if (document == null && tab.Source != null) document = tab.Source.Document;
                if (document != null) {
                    ITextSourceVersion version = document.Version;
                    ITextSource retained = owner.diffWindow == null ? null : owner.diffWindow.PublishedTabText(version);
                    return new DiffSnapshotData {
                        Text = retained ?? document.CreateSnapshot(),
                        Version = version, CodePage = explicitCp, InferredCodePage = inferredCp, ExpectedFingerprint = expectedFp,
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
            OpenBuffer buffer = loaded.Buffer;
            if (!Object.ReferenceEquals(buffer, null) && buffer.Snapshot != null) descriptor.Text = buffer.Snapshot;
            else descriptor.Text = new StringTextSource(Object.ReferenceEquals(buffer, null) ? loaded.Text ?? "" : buffer.Text);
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

        static bool IsPartAndWhole(DiffSourceOption a, DiffSourceOption b) {
            return a != null && b != null && (a.IsSelection || b.IsSelection) && a.IsTab && b.IsTab && Object.ReferenceEquals(a.TabToken, b.TabToken);
        }
        public bool CanApplyHunkTo(DiffSourceOption target, DiffSourceOption sourceOption) {
            if (owner.IsDocumentDialogOpen) owner.diffBlockedByDialog = true;
            if (target == null || !target.IsTab || owner.fileOpenClosed || owner.DocumentActionBlocked || IsPartAndWhole(target, sourceOption)) return false;
            DocumentTab tab = target.TabToken as DocumentTab;
            if (tab == null || !owner.documents.Contains(tab)) return false;
            if (target.IsSelection) {
                DiffFrame frame = SelectionFrame(target);
                if (frame == null || !frame.IsAvailable) return false;
            }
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
            if (!CanApplyHunkTo(target, sourceOption) || !owner.CanRunTabAction()) {
                finishOnce(false, "지금은 문서를 수정할 수 없습니다."); return;
            }
            Action apply = delegate {
                if (!isCurrent()) return;
                IsApplyParked = false;
                ApplyHunkAfterActiveComposition(target, targetTab, expectedTargetVersion, sourceOption, expectedSourceVersion,
                    targetStartLine, targetLineCount, sourceLines, sourceStartLine, sourceLineCount, isCurrent, finishOnce, onDropped);
            };
            if (!Object.ReferenceEquals(targetTab, owner.activeDocument) && owner.EditorOwnsComposition()) {
                IsApplyParked = true;
                owner.RunAfterEditorComposition("apply diff hunk", apply, onDropped: onDropped);
                return;
            }
            apply();
        }

        void ApplyHunkAfterActiveComposition(DiffSourceOption target, DocumentTab targetTab, ITextSourceVersion expectedTargetVersion,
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
                if (target.IsSelection) {
                    DiffFrame frame = SelectionFrame(target);
                    if (frame == null) return "선택한 부분이 없어졌습니다.";
                    if (!frame.IsAvailable) return DiffWindow.SurroundingsKey;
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
                DiffFrame frame = target.IsSelection ? SelectionFrame(target) : null;
                int replaceOffset, replaceLength;
                string replaceText;
                if (!DocumentDiff.TryBuildHunkEdit(expectedDoc, frame == null ? 1 : frame.FirstLine, frame == null ? expectedDoc.LineCount : frame.LastLine,
                    targetStartLine, targetLineCount, sourceLines, sourceStartLine, sourceLineCount, owner.documentNewline,
                    out replaceOffset, out replaceLength, out replaceText) || frame != null && !frame.Contains(replaceOffset, replaceLength)) {
                    message = "변경 범위를 계산할 수 없습니다.";
                } else {
                    Func<bool> edit = delegate {
                        if (owner.LiveFormat) {
                            var cmd = new CommandResult {
                                SelectionStart = replaceOffset,
                                SelectionLength = 0
                            };
                            cmd.Edits.Add(new SourceEdit { Offset = replaceOffset, Length = replaceLength, Text = replaceText });
                            return owner.ExecuteLiveCommandCore(expectedDoc, replaceOffset, replaceLength, delegate { return cmd; }, true, focusSource: false);
                        }
                        owner.source.RunBulkUpdate(delegate {
                            using (expectedDoc.RunUpdate()) {
                                expectedDoc.Replace(replaceOffset, replaceLength, replaceText);
                            }
                            owner.source.Select(Math.Min(replaceOffset, expectedDoc.TextLength), 0);
                        });
                        return true;
                    };
                    applied = edit();
                }
                } catch (Exception ex) { message = ex.Message; }
                finishOnce(applied, applied ? null : message ?? "보호된 영역이라 변경을 반영할 수 없습니다.");
            }, onDropped: onDropped);
        }
    }
}

internal sealed class DiffFrame {
#if PROBES
    internal static long ComparedChars;
#endif
    internal readonly TextDocument Document;
    internal readonly int FirstLine;
    readonly ITextSource head, tail;
    ITextSourceVersion seen;
    ITextSource failed;
    int failedAt, end;
    bool matched = true, available;

    internal DiffFrame(TextDocument document, int firstLine, int lastLine) {
        Document = document;
        FirstLine = firstLine;
        int last = document.GetLineByNumber(lastLine).EndOffset;
        head = document.CreateSnapshot(0, document.GetLineByNumber(firstLine).Offset);
        tail = document.CreateSnapshot(last, document.TextLength - last);
        seen = document.Version;
        Keep();
    }

    internal ITextSource Text { get; private set; }
    internal ITextSourceVersion TextVersion { get; private set; }
    internal int LastLine { get { return Document.GetLineByOffset(end).LineNumber; } }
    internal bool IsAvailable {
        get {
            ITextSourceVersion now = Document.Version;
            if (Object.ReferenceEquals(now, seen)) return available;
            matched = matched && ChangedInside(now) || Matches();
            seen = now;
            Keep();
            return available;
        }
    }
    internal bool Contains(int offset, int length) {
        return IsAvailable && offset >= head.TextLength && offset + length <= end;
    }

    void Keep() {
        available = false;
        if (!matched) return;
        end = Document.TextLength - tail.TextLength;
        available = Document.GetLineByOffset(head.TextLength).Offset == head.TextLength && Document.GetLineByOffset(end).EndOffset == end;
        if (!available) return;
        Text = Document.CreateSnapshot(head.TextLength, end - head.TextLength);
        TextVersion = seen;
    }
    bool ChangedInside(ITextSourceVersion now) {
        int limit = end;
        foreach (TextChangeEventArgs change in seen.GetChangesTo(now)) {
            if (change.Offset < head.TextLength || change.Offset + change.RemovalLength > limit) return false;
            limit += change.InsertionLength - change.RemovalLength;
        }
        return true;
    }
    bool Matches() {
        int length = Document.TextLength, below = length - tail.TextLength;
        if (below < head.TextLength) return false;
        bool tailFirst = Object.ReferenceEquals(failed, tail);
        if (failed != null && Document.GetCharAt((tailFirst ? below : 0) + failedAt) != failed.GetCharAt(failedAt)) return false;
        failed = null;
        return tailFirst ? Same(tail, below) && Same(head, 0) : Same(head, 0) && Same(tail, below);
    }
    bool Same(ITextSource frozen, int offset) {
        char[] wanted = new char[DocumentDiff.BufferSize], found = new char[DocumentDiff.BufferSize];
        int at = 0, count;
        using (TextReader reader = frozen.CreateReader())
        using (TextReader check = Document.CreateReader(offset, frozen.TextLength)) {
            while ((count = reader.Read(wanted, 0, wanted.Length)) != 0) {
                check.ReadBlock(found, 0, count);
                int same = 0;
                while (same < count && wanted[same] == found[same]) same++;
#if PROBES
                ComparedChars += Math.Min(same + 1, count);
#endif
                if (same < count) { failed = frozen; failedAt = at + same; return false; }
                at += count;
            }
        }
        return true;
    }
}
}
