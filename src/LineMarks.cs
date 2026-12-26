using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal static class LineMarks {
    sealed class Mark {
        internal DocumentLine Line;
        internal bool Dead;
    }
    sealed class Delta : Dictionary<Mark, int> { }
    struct Shift { internal int Below, Count; }
    sealed class State : ILineTracker {
        internal readonly Dictionary<DocumentLine, List<Mark>> Lines = new Dictionary<DocumentLine, List<Mark>>();
        internal readonly ConditionalWeakTable<DocumentHistory.Edit, Delta> History = new ConditionalWeakTable<DocumentHistory.Edit, Delta>();
        internal Delta Pending;
        internal bool Replaying, Unchanged, rewrite;
        internal int Changes;
        internal long Version;
        internal List<int> Sorted;
        readonly TextDocument document;
        readonly List<Shift> shifts = new List<Shift>();
        int count, target, prefix, suffix, totalShift;
        internal int gapOffset, gapTarget, gapFallback;
        internal string gapText, gapCheck;
        List<Mark> landing;
        internal void ClearGap() { gapText = null; gapCheck = null; }
        internal State(TextDocument document) { this.document = document; document.LineTrackers.Add(this); }
        internal void Touch() { Version = ++lastVersion; Sorted = null; }
        internal void Begin() {
            Pending = null;
            Unchanged = true;
            rewrite = false;
            Changes = 0;
            prefix = document.LineCount;
            suffix = totalShift = 0;
            shifts.Clear();
        }
        internal void Place(Mark mark, DocumentLine line) {
            if (mark.Dead || mark.Line == line) return;
            List<Mark> list;
            if (mark.Line != null) {
                list = Lines[mark.Line];
                list.Remove(mark);
                if (list.Count == 0) Lines.Remove(mark.Line);
            }
            mark.Line = line;
            if (line != null) {
                if (!Lines.TryGetValue(line, out list)) Lines.Add(line, list = new List<Mark>());
                list.Add(mark);
            }
            Touch();
        }
        internal void Restore(Delta delta) {
            if (delta == null) return;
            foreach (var item in delta)
                if (!item.Key.Dead) Place(item.Key, item.Value <= 0 || item.Value > document.LineCount ? null : document.GetLineByNumber(item.Value));
        }
        internal void Save(Mark mark) {
            if (Pending == null) Pending = new Delta();
            if (Pending.ContainsKey(mark)) return;
            int number = mark.Line == null ? 0 : mark.Line.LineNumber;
            if (number > suffix) number -= totalShift;
            else if (number > prefix)
                for (int i = shifts.Count - 1; i >= 0; i--)
                    if (number > shifts[i].Below) number -= shifts[i].Count;
            Pending.Add(mark, number);
        }
        internal void SaveSpan(int start, int end) {
            for (var line = document.GetLineByOffset(start); line != null && line.Offset <= end; line = line.NextLine) {
                List<Mark> list;
                if (Lines.TryGetValue(line, out list)) foreach (var mark in list) Save(mark);
            }
        }
        internal void BeforeChange(int offset, int removal, int insertion) {
            if (Lines.Count == 0) { rewrite = false; return; }
            Changes++;
            count = document.LineCount;
            int end = offset + removal;
            bool whole = !rewrite && offset == 0 && end == document.TextLength;
            rewrite = false;
            var line = document.GetLineByOffset(offset);
            int start = line.Offset;
            while (line != null && start <= end) {
                List<Mark> list;
                if (start >= offset && Lines.TryGetValue(line, out list)) {
                    foreach (var mark in list) { Save(mark); mark.Line = null; }
                    Lines.Remove(line);
                    Touch();
                    if (!whole && (start == end || start == offset && (line.DelimiterLength == 0 || removal < line.TotalLength))) {
                        landing = list;
                        int fallback = start == end ? offset + insertion : offset;
                        if (!Replaying && gapText != null && offset == gapOffset && insertion == gapText.Length) {
                            target = gapTarget;
                            gapCheck = gapText;
                            gapFallback = fallback;
                            gapText = null;
                        } else target = fallback;
                    }
                }
                start += line.TotalLength;
                if (start > end) break;
                line = line.NextLine;
            }
            if (!Replaying && gapText != null && offset <= gapOffset) gapText = null;
        }
        public void BeforeRemoveLine(DocumentLine line) { }
        public void RebuildDocument() { }
        public void SetLineLength(DocumentLine line, int newTotalLength) { }
        public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) { }
        public void ChangeComplete(DocumentChangeEventArgs e) {
            if (Unchanged && !Replaying)
                Unchanged = e.RemovalLength == e.InsertionLength && e.RemovedText.Text == e.InsertedText.Text;
            if (landing != null) {
                int landed = target;
                if (gapCheck != null) {
                    if (e.InsertedText.Text != gapCheck) landed = gapFallback;
                    gapCheck = null;
                }
                var line = document.GetLineByOffset(Math.Min(landed, document.TextLength));
                foreach (var mark in landing) Place(mark, line);
                landing = null;
            }
            if (Lines.Count != 0 && count != document.LineCount) {
                var line = document.GetLineByOffset(e.Offset);
                int below = line.LineNumber - (line.Offset == e.Offset ? 1 : 0);
                int shift = document.LineCount - count;
                shifts.Add(new Shift { Below = below, Count = shift });
                prefix = Math.Min(prefix, below);
                suffix = Math.Max(suffix + shift, below);
                totalShift += shift;
                Touch();
            }
        }
    }
    sealed class LineOrder {
        readonly int first, count;
        readonly int[] sources;
        int[] targets;
        internal LineOrder(int first, int count, int[] sources) { this.first = first; this.count = count; this.sources = sources; }
        internal int Forward(int line) {
            if (line < first) return line;
            if (line >= first + count) return line - count + sources.Length;
            if (targets == null) {
                targets = new int[count];
                for (int i = 0; i < sources.Length; i++) targets[sources[i]] = first + i;
            }
            return targets[line - first];
        }
        internal int Back(int line) {
            if (line < first) return line;
            return line < first + sources.Length ? first + sources[line - first] : line + count - sources.Length;
        }
    }
    static long lastVersion;
    static readonly ConditionalWeakTable<TextDocument, State> states = new ConditionalWeakTable<TextDocument, State>();
    static readonly ConditionalWeakTable<DocumentHistory.ChapterMoveDescriptor, LineOrder> orders =
        new ConditionalWeakTable<DocumentHistory.ChapterMoveDescriptor, LineOrder>();

    static State Find(TextDocument document) {
        State state;
        return document != null && states.TryGetValue(document, out state) ? state : null;
    }
    internal static void BeforeChange(TextDocument document, int offset, int removal, int insertion) {
        State state = Find(document);
        if (state != null) state.BeforeChange(offset, removal, insertion);
    }
    internal static bool HasAny(TextDocument document) {
        State state = Find(document);
        return state != null && state.Lines.Count != 0;
    }
    internal static bool IsMarked(TextDocument document, DocumentLine line) {
        State state = Find(document);
        return state != null && state.Lines.ContainsKey(line);
    }
    internal static long Version(TextDocument document) {
        State state = Find(document);
        return state == null ? 0 : state.Version;
    }
    internal static List<int> Numbers(TextDocument document) {
        State state = Find(document);
        if (state == null) return new List<int>();
        if (state.Sorted == null) {
            state.Sorted = new List<int>(state.Lines.Count);
            foreach (var line in state.Lines.Keys) state.Sorted.Add(line.LineNumber);
            state.Sorted.Sort();
        }
        return new List<int>(state.Sorted);
    }
    internal static void Toggle(TextDocument document, DocumentLine line) {
        State state = states.GetValue(document, d => new State(d));
        List<Mark> list;
        if (!state.Lines.TryGetValue(line, out list)) state.Place(new Mark(), line);
        else {
            foreach (var mark in list) { mark.Dead = true; mark.Line = null; }
            state.Lines.Remove(line);
            state.Touch();
        }
    }
    internal static void Clear(TextDocument document) {
        State state = Find(document);
        if (state == null) return;
        document.LineTrackers.Remove(state);
        states.Remove(document);
    }
    internal static void BeginEdit(TextDocument document) {
        State state = Find(document);
        if (state != null && !state.Replaying) state.Begin();
    }
    internal static void NoteGapInsertion(TextDocument document, int offset, string text, int target) {
        State state = Find(document);
        if (state == null || state.Replaying || state.Lines.Count == 0) return;
        state.gapOffset = offset;
        state.gapTarget = target;
        state.gapText = text;
        state.gapCheck = null;
    }
    internal static void ExtendGapNote(TextDocument document, int offset, string oldText, string newText, int fallbackTarget, int shiftIfMatched = 0) {
        State state = Find(document);
        if (state == null || state.Replaying || state.Lines.Count == 0) return;
        if (state.gapText != null && state.gapOffset == offset && state.gapText == oldText) {
            state.gapText = newText;
            state.gapTarget += shiftIfMatched;
            state.gapCheck = null;
        } else {
            state.gapOffset = offset;
            state.gapTarget = fallbackTarget;
            state.gapText = newText;
            state.gapCheck = null;
        }
    }
    internal static void NoteRewrite(TextDocument document) {
        State state = Find(document);
        if (state == null || !state.Replaying) DocumentHistory.NoteLogicalRewrite(document);
        if (state != null && state.Lines.Count != 0) state.rewrite = true;
    }
    internal static void Discard(TextDocument document, DocumentHistory.Edit edit) {
        State state = Find(document);
        if (state == null) return;
        state.ClearGap();
        if (state.Replaying) return;
        state.Restore(state.Pending);
        Delta kept;
        if (edit != null && state.History.TryGetValue(edit, out kept)) {
            state.Restore(kept);
            state.History.Remove(edit);
        }
        state.Pending = null;
    }
    internal static object Capture(TextDocument document) {
        State state = Find(document);
        if (state == null || state.Lines.Count == 0) return null;
        var delta = new Delta();
        foreach (var list in state.Lines.Values)
            foreach (var mark in list) delta.Add(mark, mark.Line.LineNumber);
        return delta;
    }
    internal static void Restore(TextDocument document, object snapshot) {
        Delta delta = snapshot as Delta;
        State state = Find(document);
        if (state == null || delta == null) return;
        state.Restore(delta);
    }
    internal static void KeepSnapshot(TextDocument document, DocumentHistory.Edit edit, object snapshot) {
        Delta delta = snapshot as Delta;
        State state = Find(document);
        if (state == null || edit == null || delta == null) return;
        Delta kept;
        if (!state.History.TryGetValue(edit, out kept)) state.History.Add(edit, delta);
        else foreach (var item in delta) if (!kept.ContainsKey(item.Key)) kept.Add(item.Key, item.Value);
    }
    internal static void Cancel(TextDocument document, bool recorded) {
        State state = Find(document);
        if (state == null) return;
        state.ClearGap();
        state.rewrite = false;
        if (!state.Replaying && (recorded || state.Unchanged)) state.Restore(state.Pending);
    }
    internal static void Keep(TextDocument document, DocumentHistory.Edit edit) {
        State state = Find(document);
        if (state == null) return;
        if (state.gapText != null && edit.At <= state.gapOffset) state.ClearGap();
        if (state.Changes > 1 && edit.Parts == null) state.SaveSpan(edit.At, edit.At + edit.Inserted.Length);
        if (edit.ChapterMove != null && state.Pending == null) state.Pending = new Delta();
        if (state.Pending == null) return;
        Delta kept;
        if (!state.History.TryGetValue(edit, out kept)) state.History.Add(edit, state.Pending);
        else {
            foreach (var item in state.Pending) if (!kept.ContainsKey(item.Key)) kept.Add(item.Key, item.Value);
        }
        if (edit.ChapterMove == null) state.Pending = null;
    }
    internal static Action<bool> Replay(TextDocument document, DocumentHistory.Edit edit, bool redo) {
        State state = Find(document);
        if (state == null || edit == null) return delegate { };
        state.ClearGap();
        state.Begin();
        state.Replaying = true;
        Delta kept;
        if (state.History.TryGetValue(edit, out kept))
            foreach (var mark in kept.Keys) if (!mark.Dead) state.Save(mark);
        return delegate(bool applied) {
            state.Replaying = false;
            if (applied) {
                state.Restore(kept);
                if (kept != null) state.History.Remove(edit);
                if (state.Pending != null) state.History.Add(edit, state.Pending);
            } else state.Restore(state.Pending);
            state.Pending = null;
        };
    }
    internal static Action<Func<int, int>> CaptureRemap(TextDocument document) {
        State state = Find(document);
        if (state == null) return delegate { };
        var marks = new Delta();
        foreach (var list in state.Lines.Values)
            foreach (var mark in list) marks.Add(mark, mark.Line.LineNumber);
        return delegate(Func<int, int> map) {
            foreach (var item in marks) {
                int number = map(item.Value);
                if (number <= 0 || number > document.LineCount) {
                    if (state.Pending == null) state.Pending = new Delta();
                    state.Pending[item.Key] = item.Value;
                    state.Place(item.Key, null);
                } else state.Place(item.Key, document.GetLineByNumber(number));
            }
            if (!state.Replaying) state.Pending = null;
        };
    }
    // The descriptor only knows blocks; a sort also needs which source line each new line came from.
    internal static void KeepOrder(DocumentHistory.ChapterMoveDescriptor move, int first, int count, int[] sources) {
        orders.Add(move, new LineOrder(first, count, sources));
    }
    internal static Func<int, int> MapOf(DocumentHistory.ChapterMoveDescriptor move, DocumentHistory.ChapterMoveDescriptor undone) {
        LineOrder order;
        if (undone != null && orders.TryGetValue(undone, out order)) return order.Back;
        if (orders.TryGetValue(move, out order)) return order.Forward;
        return move.MapLine;
    }
}

public partial class MainWindow {
    bool CanUseLineMarks { get { return LineEditAllowed() && !DocumentActionBlocked && source.Document != null; } }

    void AddLineMarkMenu(MenuItem edit) {
        var menu = new MenuItem { Header = "줄 표시" };
        Item(menu, "이 줄 표시 켜기/끄기", "edit.toggleLineMark", ToggleCaretLineMark);
        Item(menu, "다음 표시로 이동", "edit.nextLineMark", delegate { GoToLineMark(true); });
        Item(menu, "이전 표시로 이동", "edit.previousLineMark", delegate { GoToLineMark(false); });
        Item(menu, "모든 표시 지우기", "edit.clearLineMarks", ClearLineMarks);
        edit.Items.Add(menu);
        edit.SubmenuOpened += delegate {
            bool usable = CanUseLineMarks, any = usable && LineMarks.HasAny(source.Document);
            bool reachable = any && LineMarks.Numbers(source.Document).Exists(LineMarkReachable);
            menu.IsEnabled = usable;
            ((MenuItem)menu.Items[0]).IsEnabled = usable;
            ((MenuItem)menu.Items[1]).IsEnabled = ((MenuItem)menu.Items[2]).IsEnabled = reachable;
            ((MenuItem)menu.Items[3]).IsEnabled = any;
        };
    }
    void RunLineMark(Action action) {
        if (!CanUseLineMarks) return;
        RunAfterEditorComposition("line mark", delegate { if (CanUseLineMarks) action(); });
    }
    void ToggleLineMark(DocumentLine line) {
        History.SealTypingRun();
        LineMarks.Toggle(source.Document, line);
        textGutter.InvalidateIfChanged();
    }
    internal void ToggleCaretLineMark() {
        RunLineMark(delegate {
            var view = source.TextArea.TextView;
            DocumentLine line = source.Document.GetLineByNumber(CaretLineNumber());
            var row = view.VisualLinesValid ? view.GetVisualLine(line.LineNumber) : null;
            ToggleLineMark(row == null ? line : row.FirstDocumentLine);
        });
    }
    internal void ClearLineMarks() {
        RunLineMark(delegate {
            History.SealTypingRun();
            LineMarks.Clear(source.Document);
            textGutter.InvalidateIfChanged();
        });
    }
    WeakReference lastMarkDocument;
    WeakReference lastMarkVersion;
    int lastMarkLine, lastMarkCaret;
    int CurrentMarkLine() {
        var document = source.Document;
        if (lastMarkDocument != null && Object.ReferenceEquals(lastMarkDocument.Target, document) &&
            lastMarkVersion != null && Object.ReferenceEquals(lastMarkVersion.Target, document.Version) &&
            source.CaretIndex == lastMarkCaret &&
            lastMarkLine >= 1 && lastMarkLine <= document.LineCount &&
            !PlainText && livePreview != null && livePreview.IsHiddenCaretRow(document.GetLineByNumber(lastMarkLine)))
            return lastMarkLine;
        lastMarkDocument = null;
        lastMarkVersion = null;
        return CaretLineNumber();
    }
    bool LineMarkReachable(int number) {
        var document = source == null ? null : source.Document;
        if (document == null || number < 1 || number > document.LineCount) return false;
        if (!PlainText && livePreview != null) {
            var target = document.GetLineByNumber(number);
            livePreview.ResolveEditThrough(target.EndOffset, MarkdownLivePreview.CommandBlockScanLimit);
            if (livePreview.IsMarkInCollapsedSection(target)) return false;
            if (livePreview.IsCollapsedLine(target)) return false;
            if (livePreview.IsHiddenCaretRow(target)) {
                int unusedOffset;
                return livePreview.TryHiddenMarkCaretTargetState(target, out unusedOffset, true) >= 0;
            }
        }
        return true;
    }
    internal void GoToLineMark(bool forward) {
        RunLineMark(delegate {
            List<int> marks = LineMarks.Numbers(source.Document);
            int count = marks.Count, caret = CurrentMarkLine(), split = 0;
            while (split < count && (forward ? marks[split] <= caret : marks[split] < caret)) split++;
            for (int i = 0; i < count; i++) {
                int number = marks[forward ? (split + i) % count : (split - 1 - i + 2 * count) % count];
                if (LineMarkReachable(number) && GoToLineMarkNumber(number, forward)) return;
            }
        });
    }
}
}
