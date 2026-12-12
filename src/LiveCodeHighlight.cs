using System;
using System.Collections.Generic;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
internal sealed class LiveCodeHighlight : DocumentColorizingTransformer {
    internal enum TokenKind { None=0, Comment=1, String=2, Number=3, Keyword=4 }
    internal struct Token { internal int Start, Length; internal TokenKind Kind; }
    const string CommentTextHex="#5A7150", CommentDarkHex="#91A18C";
    const string StringTextHex="#92512D", StringDarkHex="#DAB48B";
    const string NumberTextHex="#246D58", NumberDarkHex="#A6C7B7";
    const string KeywordTextHex="#7541A0", KeywordDarkHex="#BAA8E0";
    static readonly Brush CommentText=Ui.Brush(CommentTextHex), CommentDark=Ui.Brush(CommentDarkHex);
    static readonly Brush StringText=Ui.Brush(StringTextHex), StringDark=Ui.Brush(StringDarkHex);
    static readonly Brush NumberText=Ui.Brush(NumberTextHex), NumberDark=Ui.Brush(NumberDarkHex);
    static readonly Brush KeywordText=Ui.Brush(KeywordTextHex), KeywordDark=Ui.Brush(KeywordDarkHex);
    readonly Func<DocumentLine,string> languageOf;
    readonly Func<bool> isDark;
    internal LiveCodeHighlight(Func<DocumentLine,string> languageOf, Func<bool> isDark) {
        this.languageOf = languageOf;
        this.isDark = isDark;
    }
    internal LiveCodeHighlight(TextDocument document, Func<DocumentLine,bool> isCodeBody, Func<bool> isDark) {
        languageOf = LanguageResolver(document, isCodeBody);
        this.isDark = isDark;
    }
    const int BlockCommentWindow = 512, BlockCommentRuns = 16, FenceSearchLimit = 1024;
    sealed class FenceRun {
        internal DocumentLine Fence, Pending;
        internal System.Windows.Threading.DispatcherOperation Work;
        internal int Start, StartState, LineCount;
        internal readonly List<DocumentLine> Lines = new List<DocumentLine>();
        internal readonly List<int> Exit = new List<int>();
        internal ITextSourceVersion Version;
    }
    readonly Dictionary<DocumentLine,FenceRun> runs = new Dictionary<DocumentLine,FenceRun>();
    TextDocument runDocument;
    TextView runView;
    bool flipRequested, redrawPending;
    protected override void ColorizeLine(DocumentLine line) {
        if (line == null || languageOf == null) return;
        string language = languageOf(line);
        if (language == null || language.Length == 0) return;
        bool track = Markdown.HasBlockComment(language), colorize = Markdown.CanColorizeCode(line.Length);
        if (!track && !colorize) return;
        TextDocument document = CurrentContext.Document;
        FenceRun run = null;
        int index = 0;
        int entering = 0;
        if (track) {
            runView = CurrentContext.TextView;
            DocumentLine fence = FenceFor(document, line);
            RequestFlip();
            if (fence == null) return;
            run = runs[fence];
            index = line.LineNumber - fence.LineNumber - 1;
            entering = IncomingState(document, run, index, language);
            if (entering < 0) return;
        }
        string text = document.GetText(line.Offset, line.Length);
        int exiting = entering;
        if (colorize) {
            bool complete;
            bool dark = isDark != null && isDark();
            foreach (Token token in Markdown.ScanCodeTokens(text, language, null, true, ref exiting, out complete)) {
                int start = line.Offset + token.Start;
                Brush brush = TokenBrush(token.Kind, dark);
                if (brush == null) continue;
                ChangeLinePart(start, start + token.Length, delegate(VisualLineElement element) {
                    element.TextRunProperties.SetForegroundBrush(brush);
                });
            }
        } else exiting = Markdown.BlockCommentExit(text, language, entering);
        if (run != null && index - run.Start == run.Lines.Count) AppendExit(run, line, exiting);
    }
    DocumentLine FenceFor(TextDocument document, DocumentLine line) {
        if (!Object.ReferenceEquals(runDocument, document)) { runs.Clear(); runDocument = document; }
        MarkdownLivePreview.LineBlockInfo info = MarkdownLivePreview.BlockAt(document, line, false, FenceSearchLimit);
        DocumentLine fence = info.FenceOpener;
        if (!info.StateKnown || fence == null || fence == line || fence.IsDeleted) return null;
        FenceRun run;
        if (runs.TryGetValue(fence, out run)) SyncRun(document, run);
        else {
            if (runs.Count >= BlockCommentRuns) runs.Clear();
            runs[fence] = new FenceRun { Fence = fence, Version = document.Version, LineCount = document.LineCount };
        }
        return fence;
    }
    int IncomingState(TextDocument document, FenceRun run, int index, string language) {
        if (index < run.Start) ResetRun(run);
        int end = run.Start + run.Lines.Count;
        if (index - end > BlockCommentWindow) {
            if (runView == null) return -1;
            run.Pending = document.GetLineByNumber(run.Fence.LineNumber + 1 + index);
            if (run.Work == null) ContinueRun(document, run, language);
            return -1;
        }
        if (index > end) FillRun(document, run, language, end, index);
        return index == run.Start ? run.StartState : run.Exit[index - run.Start - 1];
    }
    void ContinueRun(TextDocument document, FenceRun run, string language) {
        TextView view = runView;
        run.Work = view.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate {
            run.Work = null;
            FenceRun current;
            if (view.Document != document || !view.LineTransformers.Contains(this) ||
                !runs.TryGetValue(run.Fence, out current) || current != run || run.Pending == null) return;
            SyncRun(document, run);
            RequestFlip();
            if (run.Pending == null || run.Fence.IsDeleted || run.Pending.IsDeleted) { run.Pending = null; return; }
            int target = run.Pending.LineNumber - run.Fence.LineNumber - 1;
            int end = run.Start + run.Lines.Count;
            if (target > end) FillRun(document, run, language, end, end + Math.Min(target - end, BlockCommentWindow));
            if (target > run.Start + run.Lines.Count) ContinueRun(document, run, language);
            else { run.Pending = null; ScheduleRedraw(view); }
        }));
    }
    static void FillRun(TextDocument document, FenceRun run, string language, int end, int target) {
        DocumentLine at = run.Lines.Count == 0 ? document.GetLineByNumber(run.Fence.LineNumber + 1 + end) : run.Lines[run.Lines.Count - 1].NextLine;
        int state = run.Exit.Count == 0 ? run.StartState : run.Exit[run.Exit.Count - 1];
        for (int i = end; i < target; i++) {
            state = Markdown.BlockCommentExit(document.GetText(at.Offset, at.Length), language, state);
            AppendExit(run, at, state);
            at = at.NextLine;
        }
    }
    static void AppendExit(FenceRun run, DocumentLine line, int exit) {
        if (run.Lines.Count == BlockCommentWindow * 2) EvictPrefix(run);
        run.Lines.Add(line);
        run.Exit.Add(exit);
    }
    static void EvictPrefix(FenceRun run) {
        run.StartState = run.Exit[BlockCommentWindow - 1];
        run.Start += BlockCommentWindow;
        run.Lines.RemoveRange(0, BlockCommentWindow);
        run.Exit.RemoveRange(0, BlockCommentWindow);
    }
    static void CancelRunWork(FenceRun run) {
        if (run.Work != null) { run.Work.Abort(); run.Work = null; }
        run.Pending = null;
    }
    static void ResetRun(FenceRun run) {
        CancelRunWork(run);
        run.Start = 0;
        run.StartState = 0;
        run.Lines.Clear();
        run.Exit.Clear();
    }
    static bool HasNewline(ITextSource text) {
        return text != null && text.TextLength > 0 &&
            (text.IndexOf('\n', 0, text.TextLength) >= 0 || text.IndexOf('\r', 0, text.TextLength) >= 0);
    }
    internal void NotifyDocumentChanged(TextDocument document, int firstLine, int lastLine, bool multiline) {
        if (document == null || document != runDocument) return;
        List<DocumentLine> removed = null;
        foreach (FenceRun run in runs.Values) {
            if (Object.ReferenceEquals(document.Version, run.Version)) continue;
            if (InvalidateRun(document, run, firstLine, lastLine, multiline)) continue;
            if (removed == null) removed = new List<DocumentLine>();
            removed.Add(run.Fence);
        }
        if (removed != null) foreach (DocumentLine fence in removed) runs.Remove(fence);
        RequestFlip();
    }
    static int FenceNumber(TextDocument document, DocumentLine fence, bool multiline) {
        if (fence.IsDeleted) return 0;
        int number;
        try { number = fence.LineNumber; }
        catch (InvalidOperationException) { return 0; }
        if (number < 1 || number > document.LineCount || multiline && document.GetLineByNumber(number) != fence) return 0;
        return number;
    }
    bool InvalidateRun(TextDocument document, FenceRun run, int firstLine, int lastLine, bool multiline) {
        run.Version = document.Version;
        run.LineCount = document.LineCount;
        int fenceNumber = FenceNumber(document, run.Fence, multiline);
        if (fenceNumber == 0) {
            ResetRun(run);
            flipRequested = true;
            return false;
        }
        if (lastLine < fenceNumber) return true;
        int keep = firstLine - fenceNumber - 1 - run.Start;
        if (keep < 0) {
            ResetRun(run);
            flipRequested = true;
            return true;
        }
        if (run.Pending != null && (run.Pending.IsDeleted || firstLine <= run.Pending.LineNumber)) {
            CancelRunWork(run);
            flipRequested = true;
        }
        if (keep >= run.Exit.Count) return true;
        run.Lines.RemoveRange(keep, run.Lines.Count - keep);
        run.Exit.RemoveRange(keep, run.Exit.Count - keep);
        flipRequested = true;
        return true;
    }
    void SyncRun(TextDocument document, FenceRun run) {
        ITextSourceVersion now = document.Version;
        if (Object.ReferenceEquals(run.Version, now)) return;
        int changes = 0, offset = 0, length = 0;
        bool multiline = document.LineCount != run.LineCount;
        foreach (TextChangeEventArgs change in run.Version.GetChangesTo(now)) {
            if (++changes > 1) break;
            offset = change.Offset;
            length = change.InsertedText == null ? 0 : change.InsertedText.TextLength;
            if (!multiline && (HasNewline(change.RemovedText) || HasNewline(change.InsertedText))) multiline = true;
        }
        if (changes != 1) { InvalidateRun(document, run, 1, document.LineCount, true); return; }
        int first = document.GetLineByOffset(Math.Min(offset, document.TextLength)).LineNumber;
        int last = multiline ? document.GetLineByOffset(Math.Min(offset + length, document.TextLength)).LineNumber : first;
        InvalidateRun(document, run, first, last, multiline);
    }
    void RequestFlip() {
        if (!flipRequested || runView == null) return;
        flipRequested = false;
        ScheduleRedraw(runView);
    }
    void ScheduleRedraw(TextView view) {
        if (redrawPending || view == null) return;
        redrawPending = true;
        view.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate {
            redrawPending = false;
            if (view.Document == runDocument && view.LineTransformers.Contains(this)) view.Redraw();
        }));
    }
    internal static List<Token> Tokens(string text, string language) {
        bool complete;
        return Markdown.ScanCodeTokens(text, language, null, out complete);
    }
    internal static Brush TokenBrush(TokenKind kind, bool dark) {
        switch (kind) {
            case TokenKind.Comment: return dark ? CommentDark : CommentText;
            case TokenKind.String: return dark ? StringDark : StringText;
            case TokenKind.Number: return dark ? NumberDark : NumberText;
            case TokenKind.Keyword: return dark ? KeywordDark : KeywordText;
        }
        return null;
    }
#if PROBES
    internal static string TokenColorHex(TokenKind kind, bool dark) {
        switch (kind) {
            case TokenKind.Comment: return dark ? CommentDarkHex : CommentTextHex;
            case TokenKind.String: return dark ? StringDarkHex : StringTextHex;
            case TokenKind.Number: return dark ? NumberDarkHex : NumberTextHex;
            case TokenKind.Keyword: return dark ? KeywordDarkHex : KeywordTextHex;
        }
        return null;
    }
#endif
    internal static string FenceLanguage(string text) {
        return MarkdownLivePreview.FenceInfo(text);
    }
    internal static Func<DocumentLine,string> LanguageResolver(TextDocument document, Func<DocumentLine,bool> isCodeBody) {
        return new FenceLanguages(document, isCodeBody).LanguageFor;
    }
    sealed class FenceLanguages {
        readonly TextDocument document;
        readonly Func<DocumentLine,bool> isCodeBody;
        DocumentLine fence, lastBody;
        internal FenceLanguages(TextDocument document, Func<DocumentLine,bool> isCodeBody) {
            this.document = document;
            this.isCodeBody = isCodeBody;
        }
        internal string LanguageFor(DocumentLine line) {
            if (line == null || isCodeBody == null || !isCodeBody(line)) { lastBody = null; return null; }
            if (fence != null && lastBody != null &&
                (line == lastBody || line.PreviousLine == lastBody || line.NextLine == lastBody) &&
                Alive(fence) && !isCodeBody(fence)) {
                lastBody = line;
                return FenceLanguage(document.GetText(fence.Offset, fence.Length));
            }
            DocumentLine previous = line.PreviousLine;
            while (previous != null && isCodeBody(previous)) previous = previous.PreviousLine;
            fence = previous;
            lastBody = previous == null ? null : line;
            return previous == null ? null : FenceLanguage(document.GetText(previous.Offset, previous.Length));
        }
        bool Alive(DocumentLine line) {
            return document != null && line != null && !line.IsDeleted && line.LineNumber >= 1 && line.LineNumber <= document.LineCount &&
                document.GetLineByNumber(line.LineNumber) == line;
        }
    }
}
}
