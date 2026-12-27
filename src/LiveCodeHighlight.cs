using System;
using System.Collections.Generic;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using LiveKind = MDNote.LiveCodeHighlight.TokenKind;
namespace MDNote {
internal sealed class LiveCodeHighlight : DocumentColorizingTransformer {
    internal enum TokenKind { None=0, Comment=1, String=2, Number=3, Keyword=4 }
    internal struct Token { internal int Start, Length; internal TokenKind Kind; }
    const string CommentTextHex="#1F7A50", CommentDarkHex="#78C09A";
    const string StringTextHex="#A9431A", StringDarkHex="#F0A56E";
    const string NumberTextHex="#0064E0", NumberDarkHex="#79B8FF";
    const string KeywordTextHex="#842DBD", KeywordDarkHex="#D0A3FF";
    static readonly Brush CommentText=Ui.Brush(CommentTextHex), CommentDark=Ui.Brush(CommentDarkHex);
    static readonly Brush StringText=Ui.Brush(StringTextHex), StringDark=Ui.Brush(StringDarkHex);
    static readonly Brush NumberText=Ui.Brush(NumberTextHex), NumberDark=Ui.Brush(NumberDarkHex);
    static readonly Brush KeywordText=Ui.Brush(KeywordTextHex), KeywordDark=Ui.Brush(KeywordDarkHex);
    internal delegate string LineContext(DocumentLine line, out DocumentLine opener, out string text);
    readonly LineContext contextOf;
    readonly Func<DocumentLine,string> languageOf;
    readonly Func<bool> isDark;
    internal LiveCodeHighlight(LineContext contextOf, Func<bool> isDark) {
        this.contextOf = contextOf;
        this.isDark = isDark;
    }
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
        internal string Language;
        internal System.Windows.Threading.DispatcherOperation Work;
        internal int Start, StartState, LineCount;
        internal readonly List<DocumentLine> Lines = new List<DocumentLine>();
        internal readonly List<int> Exit = new List<int>();
        internal ITextSourceVersion Version;
    }
    readonly Dictionary<DocumentLine,FenceRun> runs = new Dictionary<DocumentLine,FenceRun>();
    TextDocument runDocument;
    TextView runView;
    List<Token> tokenBuffer;
    static readonly Action<VisualLineElement>[] lightInk = InkActions(false), darkInk = InkActions(true);
    static Action<VisualLineElement>[] InkActions(bool dark) {
        var actions = new Action<VisualLineElement>[(int)TokenKind.Keyword + 1];
        for (int i = 1; i < actions.Length; i++) {
            Brush brush = TokenBrush((TokenKind)i, dark);
            actions[i] = delegate(VisualLineElement element) { element.TextRunProperties.SetForegroundBrush(brush); };
        }
        return actions;
    }
    bool flipRequested, redrawPending;
    protected override void ColorizeLine(DocumentLine line) {
        if (line == null || contextOf == null && languageOf == null) return;
        DocumentLine opener = null;
        string source = null;
        string language = contextOf == null ? languageOf(line) : contextOf(line, out opener, out source);
        if (language == null || language.Length == 0) return;
        var scanner = new Markdown.LiveTokenScanner(language);
        if (!scanner.Known) return;
        bool track = scanner.HasBlock, colorize = Markdown.CanColorizeCode(line.Length);
        if (!track && !colorize) return;
        TextDocument document = CurrentContext.Document;
        FenceRun run = null;
        int index = 0;
        int entering = 0;
        if (track) {
            runView = CurrentContext.TextView;
            DocumentLine fence = FenceFor(document, line, opener);
            RequestFlip();
            if (fence == null) return;
            run = runs[fence];
            if (run.Language != language) {
                ResetRun(run);
                run.Language = language;
            }
            index = line.LineNumber - fence.LineNumber - 1;
            entering = IncomingState(document, run, index, language);
            if (entering < 0) return;
        }
        int offset = line.Offset;
        string text = source ?? document.GetText(offset, line.Length);
        int exiting = entering;
        if (colorize) {
            var ink = isDark != null && isDark() ? darkInk : lightInk;
            var tokens = tokenBuffer ?? new List<Token>();
            tokenBuffer = null;
            scanner.Scan(text, tokens, true, ref exiting);
            foreach (Token token in tokens) {
                int start = offset + token.Start;
                ChangeLinePart(start, start + token.Length, ink[(int)token.Kind]);
            }
            tokens.Clear();
            tokenBuffer = tokens;
        } else exiting = Markdown.BlockCommentExit(text, language, entering);
        if (run != null && index - run.Start == run.Lines.Count) AppendExit(run, line, exiting);
    }
    DocumentLine FenceFor(TextDocument document, DocumentLine line, DocumentLine fence) {
        if (!Object.ReferenceEquals(runDocument, document)) { runs.Clear(); runDocument = document; }
        if (fence == null) {
            MarkdownLivePreview.LineBlockInfo info = MarkdownLivePreview.BlockAt(document, line, false, FenceSearchLimit);
            if (!info.StateKnown) return null;
            fence = info.FenceOpener;
        }
        if (fence == null || fence == line || fence.IsDeleted) return null;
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
    static int LineExit(TextDocument document, DocumentLine line, string language, Markdown.LiveTokenScanner scanner, int state) {
        string text = document.GetText(line.Offset, line.Length);
        if (Markdown.CanColorizeCode(text.Length)) scanner.Scan(text, null, true, ref state);
        else state = Markdown.BlockCommentExit(text, language, state);
        return state;
    }
    static void FillRun(TextDocument document, FenceRun run, string language, int end, int target) {
        DocumentLine at = run.Lines.Count == 0 ? document.GetLineByNumber(run.Fence.LineNumber + 1 + end) : run.Lines[run.Lines.Count - 1].NextLine;
        int state = run.Exit.Count == 0 ? run.StartState : run.Exit[run.Exit.Count - 1];
        var scanner = new Markdown.LiveTokenScanner(language);
        for (int i = end; i < target; i++) {
            state = LineExit(document, at, language, scanner, state);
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
        if (!multiline && firstLine == lastLine && keep < run.Exit.Count && run.Language != null) {
            DocumentLine line = document.GetLineByNumber(firstLine);
            if (line == run.Lines[keep]) {
                int entering = keep == 0 ? run.StartState : run.Exit[keep - 1];
                if (LineExit(document, line, run.Language, new Markdown.LiveTokenScanner(run.Language), entering) == run.Exit[keep]) return true;
            }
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
    [ThreadStatic] static List<Token> scratchTokens;
    internal static List<Token> Tokens(string text, string language) {
        if (text == null || !Markdown.CanColorizeCode(text.Length)) return new List<Token>();
        var buffer = scratchTokens ?? new List<Token>();
        scratchTokens = null;
        int depth = 0;
        new Markdown.LiveTokenScanner(language).Scan(text, buffer, false, ref depth);
        var result = new List<Token>(buffer);
        buffer.Clear();
        scratchTokens = buffer;
        return result;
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
public static partial class Markdown {
    internal struct LiveTokenScanner {
        const byte Word = 1, Digit = 2, Quote = 4, Comment = 8;
        static readonly byte[] ascii = Classify();
        readonly CodeCommentStyle style;
        readonly string open, close;
        internal readonly bool Known;
        internal bool HasBlock { get { return open != null; } }
        internal LiveTokenScanner(string language) {
            Known = Resolve(language, out style);
            if (Known) BlockCommentDelimiters(style, out open, out close);
            else open = close = null;
        }
        static bool Resolve(string language, out CodeCommentStyle result) {
            result = default(CodeCommentStyle);
            if (string.IsNullOrEmpty(language)) return false;
            int start = 0;
            while (start < language.Length && char.IsWhiteSpace(language[start])) start++;
            int end = start;
            while (end < language.Length && !char.IsWhiteSpace(language[end])) end++;
            if (start == 0 && end == language.Length) return codeLanguages.TryGetValue(language, out result);
            foreach (var pair in codeLanguages)
                if (pair.Key.Length == end - start && string.Compare(language, start, pair.Key, 0, pair.Key.Length, StringComparison.OrdinalIgnoreCase) == 0) {
                    result = pair.Value;
                    return true;
                }
            return false;
        }
        static byte[] Classify() {
            var map = new byte[128];
            for (int i = 'a'; i <= 'z'; i++) map[i] = map[i - 'a' + 'A'] = Word;
            map['_'] = Word;
            for (int i = '0'; i <= '9'; i++) map[i] = Word | Digit;
            map['"'] = map['\''] = map['`'] = Quote;
            map['/'] = map['#'] = map['<'] = map['-'] = Comment;
            return map;
        }
        static bool BoundaryChar(char c) {
            if (c < 128) return (ascii[c] & Word) != 0;
            if (char.IsLetterOrDigit(c) || c == '\u200c' || c == '\u200d') return true;
            var category = char.GetUnicodeCategory(c);
            return category == System.Globalization.UnicodeCategory.NonSpacingMark ||
                category == System.Globalization.UnicodeCategory.ConnectorPunctuation;
        }
        static bool Decimal(char c) { return c < 128 ? (ascii[c] & Digit) != 0 : char.IsDigit(c); }
        sealed class WordIndex {
            internal static readonly WordIndex Code = new WordIndex(codeKeywords), Sql = new WordIndex(sqlKeywords), Json = new WordIndex(jsonKeywords);
            readonly int[] heads, next;
            readonly string[] words;
            WordIndex(HashSet<string> source) {
                int longest = 0;
                foreach (string word in source) longest = Math.Max(longest, word.Length);
                heads = new int[(longest + 1) << 7];
                next = new int[source.Count + 1];
                words = new string[next.Length];
                int n = 0;
                foreach (string word in source) {
                    int key = (word.Length << 7) | word[0];
                    words[++n] = word;
                    next[n] = heads[key];
                    heads[key] = n;
                }
            }
            internal bool Has(string text, int start, int length, bool sql) {
                int key = (length << 7) | (sql ? text[start] | 32 : text[start]);
                if (key >= heads.Length) return false;
                for (int at = heads[key]; at != 0; at = next[at]) {
                    string word = words[at];
                    int i = length - 1;
                    if (sql) { while (i > 0 && (text[start+i] | 32) == word[i]) i--; }
                    else { while (i > 0 && text[start+i] == word[i]) i--; }
                    if (i == 0) return true;
                }
                return false;
            }
        }
        bool Keyword(string text, int start, int length) {
            if (style == CodeCommentStyle.Css || style == CodeCommentStyle.Markup) return false;
            bool sql = style == CodeCommentStyle.Sql;
            var index = sql ? WordIndex.Sql : style == CodeCommentStyle.None ? WordIndex.Json : WordIndex.Code;
            return index.Has(text, start, length, sql);
        }
        bool LineComment(string text, int at, char c) {
            if (c == '/') return (style == CodeCommentStyle.Slash || style == CodeCommentStyle.Rust) &&
                at + 1 < text.Length && text[at + 1] == '/';
            if (c == '-') return style == CodeCommentStyle.Sql && at + 1 < text.Length && text[at + 1] == '-';
            if (c != '#') return false;
            if (style == CodeCommentStyle.Hash) return true;
            if (style != CodeCommentStyle.Shell && style != CodeCommentStyle.PowerShell) return false;
            if (at == 0) return true;
            char prev = text[at - 1];
            return char.IsWhiteSpace(prev) || prev == ';' || prev == '|' || prev == '&' || prev == '(';
        }
        static bool Hex(char c) {
            return c >= '0' && c <= '9' || c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F';
        }
        static int RustCharacter(string text, int p) {
            if (p + 1 >= text.Length || text[p] == '\'') return -1;
            if (text[p] == '\\') {
                p++;
                if (text[p] == '\n') return -1;
                if (text[p] == 'x' && p + 2 < text.Length && Hex(text[p + 1]) && Hex(text[p + 2])) p += 2;
                else if (text[p] == 'u' && p + 1 < text.Length && text[p + 1] == '{') {
                    p += 2;
                    int first = p;
                    while (p < text.Length && p - first < 6 && (Hex(text[p]) || text[p] == '_')) p++;
                    if (p == first || p >= text.Length || text[p] != '}') return -1;
                }
            }
            return p + 1 < text.Length && text[p + 1] == '\'' ? p + 2 : -1;
        }
        static int PowerSingle(string text, int p) {
            int last = -1;
            while (p < text.Length) {
                char c = text[p++];
                if (c == '\r' || c == '\n') break;
                if (c != '\'') continue;
                if (p == text.Length || text[p] != '\'') return p;
                last = p++;
            }
            return last;
        }
        static int MarkupSingle(string text, int p, ref int checkedTo, ref bool inside) {
            int prev = p - 1;
            while (prev >= 0 && char.IsWhiteSpace(text[prev])) prev--;
            if (prev < 0 || text[prev] != '=') return -1;
            while (checkedTo < p) {
                char c = text[checkedTo++];
                if (c == '<' || c == '>') inside = c == '<';
            }
            if (!inside) return -1;
            while (++p < text.Length) {
                char c = text[p];
                if (c == '\'') return p + 1;
                if (c == '<' || c == '>') break;
            }
            return -1;
        }
        static int EscapedString(string text, int start, char quote, bool power, ref int failedThrough) {
            if (start < failedThrough) return -1;
            char escape = power ? '`' : '\\';
            int p = start + 1;
            while (p < text.Length) {
                char c = text[p++];
                if (c == quote) return p;
                if (power && (c == '\r' || c == '\n')) break;
                if (c != escape) continue;
                if (p >= text.Length || text[p] == '\n' || power && text[p] == '\r') break;
                p++;
            }
            failedThrough = p;
            return -1;
        }
        int Quoted(string text, int at, char c, ref int single, ref int dbl, ref int tick, ref int checkedTo, ref bool inside) {
            bool power = style == CodeCommentStyle.PowerShell;
            if (c == '"') {
                if (style != CodeCommentStyle.Markup) return EscapedString(text, at, c, power, ref dbl);
                int end = text.IndexOf('"', at + 1);
                return end < 0 ? -1 : end + 1;
            }
            if (style == CodeCommentStyle.None) return -1;
            if (c == '\'') {
                if (style == CodeCommentStyle.Rust) return RustCharacter(text, at + 1);
                if (power) return PowerSingle(text, at + 1);
                if (style == CodeCommentStyle.Markup) return MarkupSingle(text, at, ref checkedTo, ref inside);
                return EscapedString(text, at, c, false, ref single);
            }
            if (power || style == CodeCommentStyle.Css || style == CodeCommentStyle.Markup || style == CodeCommentStyle.Rust) return -1;
            return EscapedString(text, at, c, false, ref tick);
        }
        static void Emit(List<LiveCodeHighlight.Token> tokens, int start, int end, LiveKind kind) {
            if (tokens != null && tokens.Count < MaxColoredTokens)
                tokens.Add(new LiveCodeHighlight.Token { Start = start, Length = end - start, Kind = kind });
        }
        internal void Scan(string text, List<LiveCodeHighlight.Token> tokens, bool track, ref int depth) {
            if (!Known) return;
            int at = 0, end = text.Length;
            bool nested = IsNestedBlockComment(style);
            if (track && depth > 0 && close != null) {
                if (nested) at = ScanNestedBlockComment(text, 0, open, close, ref depth);
                else {
                    int pos = text.IndexOf(close, StringComparison.Ordinal);
                    at = pos < 0 ? end : pos + close.Length;
                    if (pos >= 0) depth = 0;
                }
                Emit(tokens, 0, at, LiveKind.Comment);
            }
            if (tokens == null && (open == null || text.IndexOf(open, at, StringComparison.Ordinal) < 0)) return;
            int single = 0, dbl = 0, tick = 0, checkedTo = 0;
            bool inside = false, noClose = false;
            while (at < end) {
                int start = at;
                char c = text[at++];
                int flags = c < 128 ? ascii[c] : char.IsDigit(c) ? Word | Digit : 0;
                if (flags == 0) continue;
                bool output = tokens != null && tokens.Count < MaxColoredTokens;
                if (!output && (!track || open == null)) return;
                if ((flags & Word) != 0) {
                    if (!output || start != 0 && BoundaryChar(text[start - 1])) continue;
                    if ((flags & Digit) != 0) {
                        while (at < end && Decimal(text[at])) at++;
                        if (at < end && BoundaryChar(text[at])) continue;
                        if (at + 1 < end && text[at] == '.' && Decimal(text[at + 1])) {
                            int stop = at + 2;
                            while (stop < end && Decimal(text[stop])) stop++;
                            if (stop == end || !BoundaryChar(text[stop])) at = stop;
                        }
                        Emit(tokens, start, at, LiveKind.Number);
                    } else {
                        while (at < end && text[at] < 128 && (ascii[text[at]] & Word) != 0) at++;
                        if ((at == end || !BoundaryChar(text[at])) && Keyword(text, start, at - start))
                            Emit(tokens, start, at, LiveKind.Keyword);
                    }
                } else if (flags == Quote) {
                    int stop = Quoted(text, start, c, ref single, ref dbl, ref tick, ref checkedTo, ref inside);
                    if (stop < 0) continue;
                    at = stop;
                    Emit(tokens, start, at, LiveKind.String);
                } else if (LineComment(text, start, c)) {
                    while (at < end && text[at] != '\r' && text[at] != '\n') at++;
                    Emit(tokens, start, at, LiveKind.Comment);
                } else if (open != null && !noClose && c == open[0] && start + open.Length <= end &&
                    string.CompareOrdinal(text, start, open, 0, open.Length) == 0) {
                    int after = start + open.Length;
                    if (nested) {
                        int level = 1;
                        at = ScanNestedBlockComment(text, after, open, close, ref level);
                        if (track) depth = level;
                    } else {
                        int pos = text.IndexOf(close, after, StringComparison.Ordinal);
                        if (pos < 0) {
                            if (!track) { noClose = true; continue; }
                            depth = 1;
                            at = end;
                        } else at = pos + close.Length;
                    }
                    Emit(tokens, start, at, LiveKind.Comment);
                }
            }
        }
    }
}
}
