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
        internal DocumentLine Fence;
        internal int Start, LineCount;
        internal readonly List<DocumentLine> Lines = new List<DocumentLine>();
        internal readonly List<int> Exit = new List<int>();
        internal ITextSourceVersion Version;
        internal bool Check;
    }
    readonly Dictionary<DocumentLine,FenceRun> runs = new Dictionary<DocumentLine,FenceRun>();
    TextDocument runDocument;
    bool flipRequested, redrawPending;
    protected override void ColorizeLine(DocumentLine line) {
        if (line == null || languageOf == null) return;
        string language = languageOf(line);
        if (language == null || language.Length == 0) return;
        bool track = Markdown.HasBlockComment(language), colorize = Markdown.CanColorizeCode(line.Length);
        if (!track && !colorize) return;
        TextDocument document = CurrentContext.Document;
        string text = document.GetText(line.Offset, line.Length);
        FenceRun run = null;
        int index = 0;
        int entering = 0;
        if (track) {
            DocumentLine fence = FenceFor(document, line);
            if (fence != null) {
                run = runs[fence];
                index = line.LineNumber - fence.LineNumber - 1;
                entering = IncomingState(document, run, index, language);
            }
        }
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
        if (flipRequested) {
            flipRequested = false;
            ScheduleRedraw(CurrentContext.TextView);
        }
    }
    DocumentLine FenceFor(TextDocument document, DocumentLine line) {
        if (!Object.ReferenceEquals(runDocument, document)) { runs.Clear(); runDocument = document; }
        DocumentLine previous = line.PreviousLine;
        if (previous == null) return null;
        foreach (FenceRun run in runs.Values) {
            DocumentLine fence = run.Fence;
            if (fence.IsDeleted) continue;
            SyncRun(document, run);
            bool adjacent = Object.ReferenceEquals(previous, fence);
            if (!adjacent) {
                int at = previous.LineNumber - fence.LineNumber - 1 - run.Start;
                adjacent = at >= 0 && at < run.Lines.Count && Object.ReferenceEquals(run.Lines[at], previous);
            }
            if (adjacent && languageOf(fence) == null) return fence;
        }
        int steps = 0;
        while (previous != null && languageOf(previous) != null) {
            if (++steps > FenceSearchLimit) return null;
            previous = previous.PreviousLine;
        }
        if (previous == null) return null;
        if (!runs.ContainsKey(previous)) {
            if (runs.Count >= BlockCommentRuns) runs.Clear();
            runs[previous] = new FenceRun { Fence = previous, Version = document.Version, LineCount = document.LineCount };
        }
        return previous;
    }
    int IncomingState(TextDocument document, FenceRun run, int index, string language) {
        if (index <= 0) return 0;
        int need = index - 1, end = run.Start + run.Lines.Count;
        if (need < run.Start || need - end >= BlockCommentWindow) {
            run.Start = Math.Max(0, need - BlockCommentWindow + 1);
            ClearRun(run);
            end = run.Start;
        }
        if (need >= end) {
            DocumentLine at = run.Lines.Count > 0 ? run.Lines[run.Lines.Count - 1].NextLine : document.GetLineByNumber(run.Fence.LineNumber + 1 + end);
            int state = run.Lines.Count > 0 ? run.Exit[run.Lines.Count - 1] : 0;
            for (int i = end; i <= need; i++) {
                int exit = Markdown.BlockCommentExit(document.GetText(at.Offset, at.Length), language, state);
                AppendExit(run, at, exit);
                state = exit;
                at = at.NextLine;
            }
        }
        return run.Exit[need - run.Start];
    }
    void AppendExit(FenceRun run, DocumentLine line, int exit) {
        int at = run.Lines.Count;
        if (run.Check) {
            if (at < run.Exit.Count && run.Exit[at] != exit) flipRequested = true;
            run.Check = false;
        }
        run.Lines.Add(line);
        if (at < run.Exit.Count) run.Exit[at] = exit; else run.Exit.Add(exit);
    }
    static void ClearRun(FenceRun run) {
        run.Lines.Clear();
        run.Exit.Clear();
        run.Check = false;
    }
    static bool HasNewline(ITextSource text) {
        return text != null && text.TextLength > 0 &&
            (text.IndexOf('\n', 0, text.TextLength) >= 0 || text.IndexOf('\r', 0, text.TextLength) >= 0);
    }
    void MarkUnknown(FenceRun run, int keep) {
        bool rendered = run.Exit.Count > keep;
        if (run.Lines.Count > keep) run.Lines.RemoveRange(keep, run.Lines.Count - keep);
        if (run.Exit.Count > keep) run.Exit.RemoveRange(keep, run.Exit.Count - keep);
        run.Check = false;
        if (rendered) flipRequested = true;
    }
    void SyncRun(TextDocument document, FenceRun run) {
        ITextSourceVersion now = document.Version;
        if (Object.ReferenceEquals(run.Version, now)) return;
        int changes = 0, offset = 0;
        bool multiline = document.LineCount != run.LineCount;
        foreach (TextChangeEventArgs change in run.Version.GetChangesTo(now)) {
            if (++changes > 1) break;
            offset = change.Offset;
            if (!multiline && (HasNewline(change.RemovedText) || HasNewline(change.InsertedText))) multiline = true;
        }
        run.Version = now;
        run.LineCount = document.LineCount;
        if (changes != 1) { MarkUnknown(run, 0); return; }
        int fenceNumber = run.Fence.LineNumber;
        int changeLine = document.GetLineByOffset(Math.Min(offset, document.TextLength)).LineNumber;
        if (changeLine < fenceNumber) return;
        if (changeLine == fenceNumber) { ClearRun(run); return; }
        int raw = changeLine - fenceNumber - 1 - run.Start;
        int keep = Math.Max(0, Math.Min(run.Lines.Count, raw));
        if (multiline) { MarkUnknown(run, keep); return; }
        if (run.Lines.Count > keep) run.Lines.RemoveRange(keep, run.Lines.Count - keep);
        if (raw <= keep) run.Check = true;
    }
    void ScheduleRedraw(TextView view) {
        if (redrawPending || view == null) return;
        redrawPending = true;
        view.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(delegate {
            redrawPending = false;
            view.Redraw();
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
