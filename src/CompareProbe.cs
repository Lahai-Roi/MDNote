#if PROBES
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal DiffWindow CompareProbeWindow { get { return diffWindow; } }
    internal DocumentTab CompareProbeTab { get { return activeDocument; } }
    internal bool CompareProbePending { get { return diskCompareTab != null; } }
    internal string CompareProbeNotice { get { return statusNotice; } set { statusNotice = value; } }
    internal void CompareProbeLoad(string file) { LoadFileCore(file); CaptureTab(); SetMode(true); }
    internal void CompareProbeDocument(string value, string newline, bool plain) {
        documentNewline = newline;
        textMode = plain ? (bool?)true : null;
        SetText(value);
        SetMode(true);
    }
    internal bool CompareProbeSave() { return Save(false); }
    internal bool CompareProbeConfirmTabs() { return ConfirmTabs(); }
    internal void CompareProbeRequest(DocumentTab tab) { RequestDiskCompare(tab); }
    internal void CompareProbeEnding(bool approved, bool session) { closeApproved = approved; sessionEnding = session; }
    internal string CompareProbeClipboardText(DiffSourceOption counterpart) {
        if (diffHostBridge == null) diffHostBridge = new DiffHostBridge(this);
        diffHostBridge.ReadClipboard();
        DiffSnapshotData data = diffHostBridge.CaptureSnapshot(diffHostBridge.ClipboardOption(), counterpart);
        return data.ErrorKey ?? data.Text.Text;
    }
    internal string[] CompareProbeClipboardTexts(params DiffSourceOption[] counterparts) {
        diffHostBridge.ReadClipboard();
        return Array.ConvertAll(counterparts, delegate(DiffSourceOption counterpart) {
            DiffSnapshotData data = diffHostBridge.CaptureSnapshot(diffHostBridge.ClipboardOption(), counterpart);
            return data.ErrorKey ?? data.Text.Text;
        });
    }
    internal DiffSourceOption CompareProbeTabOption() { return MakeTabDiffOption(activeDocument); }
    internal DiffSourceOption CompareProbeSavedOption() { return MakeSavedDiffOption(activeDocument); }
    internal void CompareProbeOther(DiffSourceOption mine) { ShowDocumentDiff((DocumentTab)mine.TabToken); }
    internal void CompareProbeTop(bool value) { SetAlwaysOnTop(value); }
    internal void CompareProbeMode(bool plain) { textMode = plain; }
    internal void CompareProbeToggleMode() { ToggleTextModeNow(); }
    internal void CompareProbeDiscard() { DiscardEditExitChanges(); }
    internal bool CompareProbeOpening { get { return fileOpenRunning; } }
    internal void CompareProbeOpen(string file) { QueueFileOpen(file); }
    internal void CompareProbeStartOpen(bool converting) {
        fileOpenRunning = true;
        if (converting) activeSaveConversionOperation = new FileOperation { ConvertMode = true, SaveMode = true, Document = activeDocument };
    }
    internal void CompareProbeCancelOpen() { CancelFileOpen(); }
    internal string CompareProbeApply(DiffSourceOption target, int line, int count, string text) { return CompareProbeApply(target, diffHostBridge.ClipboardOption(), line, count, text); }
    internal string CompareProbeApply(DiffSourceOption target, DiffSourceOption from, int line, int count, string text) {
        string outcome = null;
        diffHostBridge.BeginApplyHunk(target, source.Document.Version, from, from.IsTab ? source.Document.Version : null, line, count, new[] { text }, 1, 1,
            delegate(bool ok, string message) { outcome = ok ? "" : message; });
        return outcome;
    }
}

internal static class CompareProbe {
    const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly List<string> report = new List<string>();
    static int failures, notes;
    static int tick;

    static void Check(string name, bool ok, string detail) {
        report.Add((ok ? "PASS " : "FAIL ") + name + (String.IsNullOrEmpty(detail) ? "" : ": " + Show(detail)));
        if (!ok) failures++;
    }
    static string Show(string value) { return value == null ? "<gone>" : value.Replace("\r", "\\r").Replace("\n", "\\n"); }

    internal static int Run(string dir) {
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(dir);
        string pass = Path.Combine(dir, "compare-probe-PASS.txt"), fail = Path.Combine(dir, "compare-probe-FAIL.txt");
        if (File.Exists(pass)) File.Delete(pass);
        if (File.Exists(fail)) File.Delete(fail);
        report.Clear(); failures = 0; tick = 0; notes = 0;
        string root = Path.Combine(dir, "compare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        RunCase("frame model LF", delegate { FrameModel("LF", "\n"); });
        RunCase("frame model CRLF", delegate { FrameModel("CRLF", "\r\n"); });
        RunCase("frame model mixed", delegate { FrameModel("mixed", "\n", "\r\n", "\r"); });
        RunCase("frame repeated", FrameRepeated);
        RunCase("frame cost", FrameCost);
        RunCase("frame edges", FrameEdges);
        RunCase("frame builder", FrameBuilder);
        RunCase("frame lone CR", FrameLoneCr);
        RunCase("apply random LF", delegate { ApplyRandom("\n"); });
        RunCase("apply random CRLF", delegate { ApplyRandom("\r\n"); });
        RunCase("trailing newline", TrailingNewline);
        RunCase("tall rows", TallRows);
        RunCase("selection apply", SelectionApply);
        RunCase("selection lost", SelectionLost);
        RunCase("clipboard reads", ClipboardReads);
        RunCase("refresh width", RefreshWidth);
        RunCase("refresh replaced width", RefreshReplacedWidth);
        RunCase("clipboard conversion", ClipboardConversion);
        RunCase("clipboard source text", ClipboardSourceText);
        RunCase("clipboard empty", ClipboardEmpty);
        RunCase("reopened comparison", ReopenedComparison);
        RunCase("my side", delegate { MySide(root); });
        RunCase("selection file tab", delegate { SelectionFileTab(root); });
        RunCase("file kinds", delegate { FileKinds(root); });
        RunCase("selection surroundings", SelectionSurroundings);
        RunCase("selection as source", SelectionAsSource);
            RunCase("selection and its document", SelectionAndItsDocument);
        RunCase("selection lone CR", SelectionLoneCr);
        RunCase("selection reloaded", delegate { SelectionReloaded(root); });
        RunCase("external changed", delegate { ExternalChanged(root); });
        RunCase("external recreated", delegate { ExternalRecreated(root); });
        RunCase("external save", delegate { ExternalSave(root); });
        RunCase("external close", delegate { ExternalClose(root); });
        RunCase("external request", delegate { ExternalRequest(root); });
        RunCase("external cancelled open", delegate { ExternalCancelledOpen(root); });
        RunCase("external asked per document", delegate { ExternalAcknowledged(root); });
        RunCase("external queued open", delegate { ExternalQueuedOpen(root); });
        report.Add("Checks: " + (report.Count - notes) + " failed: " + failures);
        File.WriteAllLines(Path.Combine(dir, "compare-probe.txt"), report.ToArray(), new UTF8Encoding(false));
        File.WriteAllText(failures == 0 ? pass : fail, failures == 0 ? "PASS" : "FAIL (" + failures + ")", new UTF8Encoding(false));
        return failures == 0 ? 0 : 1;
    }
    static void RunCase(string name, Action body) {
        try { body(); }
        catch (Exception error) { Check(name + " no exception", false, error.ToString()); }
        finally {
            MainWindow.DiffClipboardSource = null;
            MainWindow.ExternalChangeDialog = null;
            MainWindow.ExternalCompareDialog = null;
        }
    }

    sealed class FrameStep {
        internal int At;
        internal string Old, New;
    }
    static readonly string[] Alphabet = { "a", "b", "" };
    static string[] RandomRows(Random random, int count) {
        var rows = new string[count];
        for (int i = 0; i < count; i++) rows[i] = Alphabet[random.Next(Alphabet.Length)];
        return rows;
    }
    static string RandomText(Random random, int count, string[] newlines) {
        var text = new StringBuilder();
        for (int line = 1; line <= count; line++) text.Append(Alphabet[random.Next(Alphabet.Length)]).Append(line < count ? newlines[random.Next(newlines.Length)] : "");
        return text.ToString();
    }
    static string Slice(DiffFrame frame) { return frame.IsAvailable ? frame.Text.Text : null; }
    static string Above(TextDocument document, int first) { return document.GetText(0, document.GetLineByNumber(first).Offset); }
    static string Below(TextDocument document, int last) { return document.Text.Substring(document.GetLineByNumber(last).EndOffset); }
    static string Middle(string head, string tail, string text) {
        int end = text.Length - tail.Length;
        if (end < head.Length || !text.StartsWith(head, StringComparison.Ordinal) || !text.EndsWith(tail, StringComparison.Ordinal)) return null;
        if (head.EndsWith("\r", StringComparison.Ordinal) && head.Length < text.Length && text[head.Length] == '\n') return null;
        if (end > 0 && end < text.Length && text[end - 1] == '\r' && text[end] == '\n') return null;
        return text.Substring(head.Length, end - head.Length);
    }
    static string FrameState(DiffFrame frame, string head, string tail) {
        string wanted = Middle(head, tail, frame.Document.Text), found = Slice(frame);
        if (!String.Equals(wanted, found, StringComparison.Ordinal)) return "wanted " + Show(wanted) + ", found " + Show(found);
        if (found == null) return null;
        int first = frame.Document.GetLineByOffset(head.Length).LineNumber, lines = DocumentDiff.SplitLines(found).Length;
        return frame.FirstLine == first && frame.LastLine == first + lines - 1 ? null : "lines " + frame.FirstLine + "-" + frame.LastLine;
    }
    static void Replay(TextDocument document, FrameStep step, bool undo) {
        document.Replace(step.At, (undo ? step.New : step.Old).Length, undo ? step.Old : step.New);
    }
    static FrameStep FrameArrow(DiffFrame frame, int start, int taken, string[] lines, string newline) {
        int offset, length;
        string text;
        if (!DocumentDiff.TryBuildHunkEdit(frame.Document, frame.FirstLine, frame.LastLine, start, taken, lines, 1, lines.Length, newline, out offset, out length, out text) ||
            !frame.Contains(offset, length)) return null;
        var step = new FrameStep { At = offset, Old = frame.Document.GetText(offset, length), New = text };
        Replay(frame.Document, step, false);
        return step;
    }

    static void FrameModel(string name, params string[] newlines) {
        var random = new Random(291);
        string bad = null;
        int arrows = 0, refused = 0, undone = 0, redone = 0, held = 0, lost = 0;
        for (int round = 0; round < 3000 && bad == null; round++) {
            var document = new TextDocument(RandomText(random, 1 + random.Next(6), newlines));
            int count = document.LineCount, first = 1 + random.Next(count), last = first + random.Next(count - first + 1);
            string head = Above(document, first), tail = Below(document, last), steps = document.Text + " [" + first + "-" + last + "]";
            var frame = new DiffFrame(document, first, last);
            Stack<FrameStep> undo = new Stack<FrameStep>(), redo = new Stack<FrameStep>();
            for (int turn = 0; (turn < 24 || undo.Count > 0) && bad == null; turn++) {
                int kind = turn < 24 ? random.Next(10) : 0;
                if (kind < 5) {
                    bool back = kind < 3;
                    Stack<FrameStep> from = back ? undo : redo, to = back ? redo : undo;
                    if (from.Count == 0) continue;
                    FrameStep move = from.Pop();
                    Replay(document, move, back);
                    to.Push(move);
                    if (back) undone++; else redone++;
                    steps += (back ? " | undo " : " | redo ") + move.At;
                } else if (kind < 7 && frame.IsAvailable) {
                    string[] rows = DocumentDiff.SplitLines(Slice(frame)), given = RandomRows(random, random.Next(3));
                    int start = random.Next(rows.Length + 1), taken = random.Next(rows.Length - start + 1);
                    string newline = newlines[random.Next(newlines.Length)];
                    if (taken == 0 && given.Length == 0) continue;
                    steps += " | arrow " + (first + start) + "," + taken + " <- " + given.Length + ":" + String.Join(",", given);
                    FrameStep move = FrameArrow(frame, first + start, taken, given, newline);
                    if (move == null) {
                        refused++;
                        if (!head.EndsWith("\r", StringComparison.Ordinal)) bad = steps + " refused";
                        continue;
                    }
                    var wanted = new List<string>(rows);
                    wanted.RemoveRange(start, taken);
                    wanted.InsertRange(start, given);
                    if (wanted.Count == 0) wanted.Add("");
                    string now = Middle(head, tail, document.Text);
                    if (now == null || String.Join("\n", DocumentDiff.SplitLines(now)) != String.Join("\n", wanted.ToArray())) bad = steps + " => " + document.Text;
                    undo.Push(move); redo.Clear(); arrows++;
                } else {
                    int at = random.Next(document.TextLength + 1), length = random.Next(Math.Min(4, document.TextLength - at) + 1);
                    string put = RandomText(random, random.Next(3), newlines);
                    if (length == 0 && put.Length == 0) continue;
                    var edit = new FrameStep { At = at, Old = document.GetText(at, length), New = put };
                    Replay(document, edit, false);
                    undo.Push(edit); redo.Clear();
                    steps += " | " + at + "," + length + "," + put;
                }
                if (bad != null || round % 2 == 1 && random.Next(3) > 0) continue;
                string wrong = FrameState(frame, head, tail);
                if (wrong != null) bad = steps + " => " + wrong;
                if (frame.IsAvailable) held++; else lost++;
            }
        }
        Check("frame follows the text alone " + name, bad == null && arrows > 0 && undone > 0 && redone > 0 && held > 0 && lost > 0,
            bad ?? arrows + " arrows, " + refused + " refused, " + undone + " undone, " + redone + " redone, " + held + " available, " + lost + " not");
    }

    static string RepeatedCase(string text, string newline, int first, int last, int deleted, ref int cases) {
        var document = new TextDocument(text);
        var frame = new DiffFrame(document, first, last);
        string head = Above(document, first), tail = Below(document, last), mine = Slice(frame);
        DocumentLine line = document.GetLineByNumber(deleted);
        int at = line.DelimiterLength == 0 ? line.Offset - newline.Length : line.Offset, length = line.Length + newline.Length;
        document.Remove(at, length);
        string without = document.Text, wrong = FrameState(frame, head, tail);
        for (int put = 0; put <= without.Length && wrong == null; put++) {
            if (text.Remove(put, length) != without) continue;
            cases++;
            document.Insert(put, text.Substring(put, length));
            if (Slice(frame) != mine) wrong = "put back at " + put + ": " + Show(Slice(frame));
            document.Remove(put, length);
            if (wrong == null) wrong = FrameState(frame, head, tail);
        }
        return wrong;
    }
    static void FrameRepeated() {
        var document = new TextDocument("N\nB\nD");
        var frame = new DiffFrame(document, 2, 2);
        document.Remove(0, 2);
        bool off = !frame.IsAvailable;
        document.Insert(0, "N\n");
        string back = Slice(frame);
        document.Remove(0, 2);
        off &= !frame.IsAvailable;
        document.Insert(0, "N\n");
        Check("frame N/B/D: line above deleted, put back and undone twice", off && back == "B" && Slice(frame) == "B", back + " " + Slice(frame));
        string bad = null;
        int cases = 0;
        foreach (string rows in new[] { "N\nB\nD", "N\nN\nN\nD", "D\nN\nN\nN", "N\n\n\nD" }) foreach (string newline in new[] { "\n", "\r\n" }) {
            int count = rows.Split('\n').Length;
            for (int first = 1; first <= count; first++) for (int last = first; last <= count; last++) for (int deleted = 1; deleted <= count && bad == null; deleted++) {
                string wrong = RepeatedCase(rows.Replace("\n", newline), newline, first, last, deleted, ref cases);
                if (wrong != null) bad = rows + " [" + first + "-" + last + "] without " + deleted + " => " + wrong;
            }
        }
        Check("frame repeated lines: equal texts give equal parts", bad == null && cases > 0, bad ?? cases + " ways back");
    }
    static void FrameCost() {
        var text = new StringBuilder();
        for (int i = 0; i < 50000; i++) text.Append("line ").Append(i).Append('\n');
        var document = new TextDocument(text.ToString());
        var frame = new DiffFrame(document, 20001, 30000);
        int at = document.GetLineByNumber(25000).Offset, around = document.TextLength - frame.Text.TextLength;
        for (int batch = 0; batch < 2; batch++) {
            bool asked = batch == 0, held = true;
            DiffFrame.ComparedChars = 0;
            for (int i = 0; i < 10000; i++) {
                document.Remove(at, 1);
                if (asked) held &= frame.IsAvailable;
            }
            held &= frame.IsAvailable;
            Check("frame compares nothing for 10,000 deletes inside, asked " + (asked ? "every time" : "once"), held && DiffFrame.ComparedChars == 0, DiffFrame.ComparedChars.ToString());
        }
        for (int place = 0; place < 2; place++) {
            int outside = place == 0 ? 5 : document.TextLength;
            string name = place == 0 ? "above" : "below";
            DiffFrame.ComparedChars = 0;
            document.Insert(outside, "x");
            bool off = !frame.IsAvailable;
            long one = DiffFrame.ComparedChars;
            Check("frame compares the surroundings at most once after an edit " + name, off && one <= around, one + " of " + around);
            int typed = 1;
            for (; typed <= 1000; typed++) { document.Insert(outside, "x"); off &= !frame.IsAvailable; }
            long more = DiffFrame.ComparedChars - one;
            Check("frame does not compare the surroundings again while typing goes on " + name, off && (place == 0 ? more == 0 : more < around / 10), more + " of " + around);
            document.Remove(outside, typed);
            Check("frame is available again after the edits " + name, frame.IsAvailable, "");
        }

        text.Clear();
        while (text.Length < 10 * 1024 * 1024) text.Append("0123456789012345678901234567890123456789012345678901234567890\n");
        document = new TextDocument(text.ToString());
        int middle = document.LineCount / 2;
        frame = new DiffFrame(document, middle, middle + 1);
        around = document.TextLength - frame.Text.TextLength;
        string times = "";
        bool full = true;
        for (int run = 0; run < 5; run++) {
            document.Insert(0, "x");
            full &= !frame.IsAvailable;
            document.Remove(0, 1);
            DiffFrame.ComparedChars = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            full &= frame.IsAvailable;
            watch.Stop();
            full &= DiffFrame.ComparedChars == around;
            times += " " + watch.Elapsed.TotalMilliseconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        }
        Check("frame compares a 10 MB document once when it matches again", full, DiffFrame.ComparedChars + " of " + around);
        report.Add("INFO one full compare of " + around + " characters, 5 runs, ms:" + times);
        notes++;
    }

    static void EdgeCase(string name, string newline, string rows, int first, int last, int start, int taken, string given, string expected) {
        string text = rows.Replace(",", newline);
        var document = new TextDocument(text);
        var frame = new DiffFrame(document, first, last);
        string head = Above(document, first), tail = Below(document, last), mine = Slice(frame);
        FrameStep step = FrameArrow(frame, start, taken, given == null ? new string[0] : given.Split(','), newline);
        string after = document.Text, part = Slice(frame);
        bool applied = step != null && after == expected.Replace(",", newline) && part != null && part == Middle(head, tail, after);
        if (step != null) Replay(document, step, true);
        Check("frame edge " + name + (newline == "\n" ? " LF" : " CRLF"), applied && document.Text == text && Slice(frame) == mine, step == null ? "refused" : after);
    }
    static void FrameEdges() {
        foreach (string newline in new[] { "\n", "\r\n" }) {
            EdgeCase("insert after the last line", newline, "o1,s1,s2,o2", 2, 3, 4, 0, "n", "o1,s1,s2,n,o2");
            EdgeCase("insert two lines after the last line", newline, "o1,s1,s2,o2", 2, 3, 4, 0, "n,", "o1,s1,s2,n,,o2");
            EdgeCase("insert before the first line", newline, "o1,s1,s2,o2", 2, 3, 2, 0, "n", "o1,n,s1,s2,o2");
            EdgeCase("delete the last line", newline, "o1,s1,s2,o2", 2, 3, 3, 1, null, "o1,s1,o2");
            EdgeCase("delete the first line", newline, "o1,s1,s2,o2", 2, 3, 2, 1, null, "o1,s2,o2");
            EdgeCase("delete all lines", newline, "o1,s1,s2,o2", 2, 3, 2, 2, null, "o1,,o2");
            EdgeCase("delete all lines at the top", newline, "s1,s2,o2", 1, 2, 1, 2, null, ",o2");
            EdgeCase("delete all lines at the bottom", newline, "o1,s1,s2", 2, 3, 2, 2, null, "o1,");
            EdgeCase("insert after the last line at the bottom", newline, "o1,s1,s2", 2, 3, 4, 0, "n", "o1,s1,s2,n");
            EdgeCase("delete the last line at the bottom", newline, "o1,s1,s2", 2, 3, 3, 1, null, "o1,s1");
        }
        const string text = "o1\ns1\ns2\no2";
        var document = new TextDocument(text);
        var frame = new DiffFrame(document, 2, 3);
        bool refused = true;
        foreach (int[] range in new[] { new[] { 1, 0 }, new[] { 1, 1 }, new[] { 2, 3 }, new[] { 3, 2 }, new[] { 4, 1 }, new[] { 5, 0 }, new[] { 2, -1 } })
            refused &= FrameArrow(frame, range[0], range[1], new[] { "x" }, "\n") == null;
        Check("frame refuses lines outside", refused && document.Text == text, document.Text);
    }

    static bool Fits(int start, int count, int total) { return start >= 1 && count >= 0 && start - 1 <= total && count <= total - (start - 1); }
    static bool WholeHunkEdit(TextDocument document, int start, int count, string[] lines, int sourceStart, int sourceCount, string newline, out int offset, out int length, out string text) {
        offset = length = 0; text = "";
        if (!Fits(start, count, document.LineCount) || !Fits(sourceStart, sourceCount, lines.Length) || count == 0 && sourceCount == 0) return false;
        string joined = String.Join(newline, lines, sourceStart - 1, sourceCount);
        if (count == 0) {
            if (start <= document.LineCount) { offset = document.GetLineByNumber(start).Offset; text = joined + newline; }
            else { offset = document.TextLength; text = newline + joined; }
        } else {
            DocumentLine first = document.GetLineByNumber(start), last = document.GetLineByNumber(start - 1 + count);
            offset = first.Offset;
            if (sourceCount == 0) {
                if (last.DelimiterLength == 0 && first.PreviousLine != null) offset = first.PreviousLine.EndOffset;
                length = last.EndOffset + last.DelimiterLength - offset;
            } else { length = last.EndOffset - offset; text = joined; }
        }
        int end = offset + length;
        char right = end < document.TextLength ? document.GetCharAt(end) : '\0';
        if (offset > 0 && document.GetCharAt(offset - 1) == '\r' && (text.Length > 0 ? text[0] : right) == '\n') {
            offset--; length++;
            text = (offset > 0 && document.GetCharAt(offset - 1) == '\r' ? "\r\n" : "\n") + text;
        }
        if (right == '\n' && text.EndsWith("\r", StringComparison.Ordinal)) text += "\n";
        return true;
    }
    static void FrameBuilder() {
        var random = new Random(293);
        string[] newlines = { "\n", "\r\n", "\r" };
        string bad = null;
        int built = 0, refused = 0;
        for (int round = 0; round < 20000 && bad == null; round++) {
            var document = new TextDocument(RandomText(random, 1 + random.Next(6), newlines));
            string[] lines = RandomRows(random, random.Next(4));
            int start = random.Next(document.LineCount + 3), count = random.Next(-1, document.LineCount + 2);
            int from = 1 + random.Next(lines.Length + 1), given = random.Next(lines.Length - from + 2);
            string newline = newlines[random.Next(newlines.Length)], wholeText, frameText;
            int wholeOffset, wholeLength, frameOffset, frameLength;
            bool whole = WholeHunkEdit(document, start, count, lines, from, given, newline, out wholeOffset, out wholeLength, out wholeText);
            bool framed = DocumentDiff.TryBuildHunkEdit(document, 1, document.LineCount, start, count, lines, from, given, newline, out frameOffset, out frameLength, out frameText);
            if (whole) built++; else refused++;
            if (whole != framed || wholeOffset != frameOffset || wholeLength != frameLength || wholeText != frameText)
                bad = document.Text + " " + start + "," + count + " <- " + String.Join("|", lines) + " " + from + "," + given + " " + newline +
                    " => " + wholeOffset + "," + wholeLength + "," + wholeText + " / " + frameOffset + "," + frameLength + "," + frameText;
        }
        Check("whole document hunks are built as before", bad == null && built > 0 && refused > 0, bad ?? built + " built, " + refused + " refused");
    }
    static void FrameLoneCr() {
        const string text = "o1\rs1\n\no2";
        var document = new TextDocument(text);
        var frame = new DiffFrame(document, 2, 3);
        int offset, length;
        string value;
        Check("reject blank insertion across protected CR",
            !DocumentDiff.TryBuildHunkEdit(document, 2, 3, 2, 0, new[] { "" }, 1, 1, "\n", out offset, out length, out value), document.Text);
        Check("reject replacement across protected CR",
            !DocumentDiff.TryBuildHunkEdit(document, 2, 3, 2, 1, new[] { "", "x" }, 1, 2, "\n", out offset, out length, out value), document.Text);
        bool refused = FrameArrow(frame, 2, 1, new string[0], "\n") == null;
        Check("frame refuses to rewrite a lone CR above", refused && document.Text == text && Slice(frame) == "s1\n", document.Text);
        FrameStep step = FrameArrow(frame, 2, 1, new[] { "x" }, "\n");
        Check("frame below a lone CR takes other lines", step != null && document.Text == "o1\rx\n\no2" && Slice(frame) == "x\n", document.Text);
        document.Insert(3, "\n");
        bool above = !frame.IsAvailable;
        document.Remove(3, 1);
        above &= Slice(frame) == "x\n";
        int end = document.TextLength - "\no2".Length;
        document.Insert(end, "\r");
        bool below = !frame.IsAvailable;
        document.Remove(end, 1);
        below &= Slice(frame) == "x\n";
        Check("frame is not available while a newline joins at the edge", above && below, "above=" + above + " below=" + below);
    }
    static string[] RandomLines(Random random, int count, int first, int last) {
        var lines = new string[count];
        for (int i = 0; i < count; i++) lines[i] = (i + 1 >= first && i + 1 <= last ? "s" : "o") + i + (random.Next(3) == 0 ? "" : " text");
        return lines;
    }
    static bool ApplyAll(DiffFrame frame, string[] clip, string newline, Random random, Stack<FrameStep> steps) {
        for (int guard = 0; guard < 60; guard++) {
            if (!frame.IsAvailable) return false;
            var result = DocumentDiff.Compute(clip, DocumentDiff.SplitLines(Slice(frame)), new DiffOptions(), CancellationToken.None);
            if (result.Hunks.Count == 0) return true;
            var hunk = result.Hunks[random.Next(result.Hunks.Count)];
            FrameStep step = FrameArrow(frame, frame.FirstLine - 1 + hunk.RightStartLine, hunk.RightLineCount, result.SliceLines(true, hunk.LeftStartLine, hunk.LeftLineCount), newline);
            if (step == null) return false;
            steps.Push(step);
        }
        return false;
    }
    static void ApplyRandom(string newline) {
        var random = new Random(292);
        int token = 0;
        string bad = null;
        for (int round = 0; round < 600 && bad == null; round++) {
            int count = 1 + random.Next(8), first = 1 + random.Next(count), last = first + random.Next(count - first + 1);
            string[] lines = RandomLines(random, count, first, last);
            var clip = new List<string>();
            for (int i = first - 1; i < last; i++) {
                int kind = random.Next(6);
                if (kind == 0) continue;
                if (kind == 1) { clip.Add("c" + (++token)); continue; }
                if (kind == 2) clip.Add("c" + (++token));
                clip.Add(lines[i]);
                if (kind == 3) clip.Add("c" + (++token));
            }
            if (clip.Count == 0) clip.Add("c" + (++token));
            var expected = new List<string>();
            for (int i = 0; i < first - 1; i++) expected.Add(lines[i]);
            expected.AddRange(clip);
            for (int i = last; i < count; i++) expected.Add(lines[i]);
            string original = String.Join(newline, lines), wanted = String.Join(newline, expected.ToArray()), wantedSlice = String.Join(newline, clip.ToArray());
            var document = new TextDocument(original);
            var frame = new DiffFrame(document, first, last);
            string slice = Slice(frame), detail = original + " [" + first + "-" + last + "] <- " + wantedSlice + " => ";
            for (int pass = 0; pass < 2 && bad == null; pass++) {
                var steps = new Stack<FrameStep>();
                bool finished = ApplyAll(frame, clip.ToArray(), newline, random, steps);
                if (!finished || document.Text != wanted || Slice(frame) != wantedSlice) { bad = "pass " + pass + " " + detail + document.Text; break; }
                if (pass == 1) break;
                while (steps.Count > 0) Replay(document, steps.Pop(), true);
                if (document.Text != original || Slice(frame) != slice) bad = "undo " + detail + document.Text;
            }
        }
        Check("apply, undo and apply again only change the selected lines " + newline.Length, bad == null, bad ?? "");
    }

    static string Aligned(string clip, string other) {
        return DiffWindow.AlignLastNewline(new DiffSnapshotData { Text = new StringTextSource(clip) }, new StringTextSource(other)).Text.Text;
    }
    static void TrailingNewline() {
        Check("one extra newline is dropped", Aligned("a\nb\n", "a\nb") == "a\nb", Aligned("a\nb\n", "a\nb"));
        Check("one extra CRLF is dropped", Aligned("a\r\nb\r\n", "a\nb") == "a\r\nb", Aligned("a\r\nb\r\n", "a\nb"));
        Check("one missing newline is added", Aligned("a\nb", "a\nb\n") == "a\nb\n", Aligned("a\nb", "a\nb\n"));
        Check("equal endings stay", Aligned("a\n\n", "b\n\n") == "a\n\n" && Aligned("a", "b") == "a", "");
        Check("only one newline is adjusted", Aligned("a\n\n\n", "a") == "a\n\n" && Aligned("a", "a\n\n") == "a\n", "");
        Check("a newline added after a lone CR stays separate", Aligned("a\r", "a\n\n") == "a\r\r", Aligned("a\r", "a\n\n"));
    }
    static double RowTop(ListBox list, int row, out double height) {
        var item = list.ItemContainerGenerator.ContainerFromIndex(row) as FrameworkElement;
        height = item == null ? 0 : item.ActualHeight;
        return item == null ? Double.NaN : item.TranslatePoint(new Point(), list).Y;
    }
    static int BuiltRows(DependencyObject root) {
        if (root is ListBoxItem) return 1;
        int count = 0;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++) count += BuiltRows(System.Windows.Media.VisualTreeHelper.GetChild(root, i));
        return count;
    }
    static void TallRows() {
        var lines = new List<string> { "first", new string('가', 6000) };
        for (int i = 2; i < 3000; i++) lines.Add("line " + i);
        string left = String.Join("\n", lines.ToArray());
        lines[2000] = "changed";
        string right = String.Join("\n", lines.ToArray());
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(left, "\n", true);
            window.ProbeNewFile();
            Pump();
            window.CompareProbeDocument(right, "\n", true);
            Pump();
            DiffWindow win = window.ProbeOpenDiffWindow(0, 1);
            Settle(win); PumpWait(200);
            var list = (ListBox)Get(win, "list");
            var view = (ScrollViewer)Get(win, "listScroll");
            double height, top = RowTop(list, 2000, out height);
            Check("tall rows: opening shows the difference", top >= 0 && top + height <= list.ActualHeight, "top=" + top + " list=" + list.ActualHeight);
            Check("tall rows: rows stay virtualized", BuiltRows(list) < 300, "built=" + BuiltRows(list));
            view.ScrollToVerticalOffset(0); PumpWait(100);
            view.PageDown(); PumpWait(100);
            top = RowTop(list, 1, out height);
            Check("tall rows: a page down stays inside the paragraph", top < 0 && top + height > list.ActualHeight, "top=" + top + " height=" + height);
            Call(win, "StartDiff", true, false, true);
            Settle(win); PumpWait(200);
            double kept = RowTop(list, 1, out height);
            Check("tall rows: refresh keeps the place", top < 0 && Math.Abs(kept - top) < 2, "top=" + top + " kept=" + kept);
            win.SelectHunk(0); PumpWait(200);
            top = RowTop(list, 2000, out height);
            Check("tall rows: jump shows the difference", top >= 0 && top + height <= list.ActualHeight, "top=" + top);
            Call(win, "JumpToFraction", 0.5); PumpWait(100);
            top = RowTop(list, 1500, out height);
            Check("tall rows: overview jumps by row", top > -height && top < list.ActualHeight, "top=" + top);
            Call(win, "ToggleWordWrap"); PumpWait(200);
            Call(win, "SetHorizontalOffset", 120.0, true);
            Call(win, "StartDiff", true, false, true);
            Settle(win); PumpWait(200);
            Check("refresh keeps the sideways place", Math.Abs((double)Get(win, "hOffset") - 120) < 1, "offset=" + Get(win, "hOffset"));
        } finally { CloseWindow(window); }
    }

    static readonly string[] Body = { "above one", "above two", "alpha", "beta", "gamma", "below one", "below two" };
    static int reads;
    static void Clip(string text) { Clip(delegate(DataObject data) { data.SetData(DataFormats.UnicodeText, text); }); }
    static void Clip(Action<DataObject> fill) {
        MainWindow.DiffClipboardSource = delegate { reads++; var data = new DataObject(); fill(data); return data; };
    }
    static void Pump() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }
    static void PumpWait(int ms) {
        int end = Environment.TickCount + ms;
        while (unchecked(Environment.TickCount - end) < 0) { Pump(); Thread.Sleep(10); }
    }
    static object Get(object target, string name) {
        FieldInfo field = target.GetType().GetField(name, Members);
        if (field == null) throw new MissingMemberException(target.GetType().Name, name);
        return field.GetValue(target);
    }
    static void Call(DiffWindow win, string name, params object[] args) {
        MethodInfo method = typeof(DiffWindow).GetMethod(name, Members);
        if (method == null) throw new MissingMemberException("DiffWindow", name);
        method.Invoke(win, args);
    }
    static bool Settle(DiffWindow win) {
        PumpWait(60);
        int end = Environment.TickCount + 10000;
        while (unchecked(Environment.TickCount - end) < 0) {
            if (Get(win, "diffCts") == null && !((DispatcherTimer)Get(win, "sourcesTimer")).IsEnabled && !(bool)Get(win, "applyPending")) return true;
            PumpWait(30);
        }
        return false;
    }
    static MainWindow NewWindow() {
        var window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, Width = 900, Height = 700 };
        window.Show();
        Pump();
        return window;
    }
    static void CloseWindow(MainWindow window) {
        window.CompareProbeEnding(false, false);
        window.ProbeSaveQueue.Clear();
        for (int i = 0; i < window.ProbeTabCount; i++) window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.Close();
        Pump();
    }
    static string DocumentText(MainWindow window) { return window.ProbeSource.Document.Text; }
    static DiffSourceOption Side(DiffWindow win, bool left) { return (DiffSourceOption)Get(win, left ? "leftOption" : "rightOption"); }
    static bool CanApply(DiffWindow win, bool left) { return (bool)Get(win, left ? "canApplyLeft" : "canApplyRight"); }
    static string LeftText(DiffWindow win) {
        object published = Get(win, "published");
        return published == null ? null : ((DiffSnapshotData)Get(published, "LeftSnapshot")).Text.Text;
    }
    static string Notice(DiffWindow win) { return ((TextBlock)Get(win, "noticeText")).Text; }
    static void SelectLines(MainWindow window, int first, int last) {
        TextDocument document = window.ProbeSource.Document;
        int start = document.GetLineByNumber(first).Offset + 1;
        window.ProbeSource.Select(start, document.GetLineByNumber(last).Offset + 2 - start);
    }
    static int ApplyArrows(DiffWindow win, bool toRight) {
        int applied = 0;
        while (applied < 20 && Settle(win) && win.CurrentResult != null && win.CurrentResult.Hunks.Count > 0) {
            Call(win, "CopyHunk", win.CurrentResult.Hunks[0].Index, toRight);
            applied++;
        }
        return applied;
    }

    static void SelectionApply() {
        for (int mode = 0; mode < 2; mode++) {
            bool plain = mode == 1;
            string newline = plain ? "\r\n" : "\n";
            ApplyCase(plain, newline, 3, 5, "alpha", "beta two", "gamma");
            ApplyCase(plain, newline, 3, 5, "first new", "alpha", "beta", "gamma", "last new");
            ApplyCase(plain, newline, 3, 5, "beta");
            ApplyCase(plain, newline, 1, 2, "above zero", "above one");
            ApplyCase(plain, newline, 6, 7, "below one", "below two", "below three");
            ApplyCase(plain, newline, 4, 4, "beta one", "beta two");
        }
    }
    static void ApplyCase(bool plain, string newline, int first, int last, params string[] clip) {
        string name = "compare " + (plain ? "txt " : "md ") + first + "-" + last + " <- " + String.Join(",", clip);
        var lines = new List<string>(Body);
        lines.RemoveRange(first - 1, last - first + 1);
        lines.InsertRange(first - 1, clip);
        string original = String.Join(newline, Body), wanted = String.Join(newline, lines.ToArray());
        string range = first == last ? first.ToString() : first + "\u2013" + last;
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(original, newline, plain);
            Pump();
            SelectLines(window, first, last);
            Clip(String.Join("\r\n", clip) + "\r\n");
            window.CompareWithClipboardFromMenu();
            DiffWindow win = window.CompareProbeWindow;
            if (win == null) { Check(name + " opens", false, window.CompareProbeNotice); return; }
            Settle(win);
            Check(name + " sides", Side(win, true).IsClipboard && Side(win, false).IsSelection && Side(win, false).Label.Contains(range), Side(win, false).Label);
            Check(name + " arrows", CanApply(win, false) && !CanApply(win, true), "right=" + CanApply(win, false) + " left=" + CanApply(win, true));
            int applied = ApplyArrows(win, true);
            Check(name + " applied", DocumentText(window) == wanted, DocumentText(window) + " " + Notice(win));
            for (int i = 0; i < applied; i++) window.ProbeUndo();
            Settle(win);
            Check(name + " undone", DocumentText(window) == original && Side(win, false).Label.Contains(range), DocumentText(window) + " " + Side(win, false).Label);
            ApplyArrows(win, true);
            Check(name + " applied again", DocumentText(window) == wanted, DocumentText(window) + " " + Notice(win));
        } finally { CloseWindow(window); }
    }
    static DiffWindow OpenSelection(MainWindow window, int first, int last, string clip) {
        SelectLines(window, first, last);
        Clip(clip);
        window.CompareWithClipboardFromMenu();
        DiffWindow win = window.CompareProbeWindow;
        if (win != null) Settle(win);
        return win;
    }
    static void SelectionLost() {
        string original = String.Join("\n", Body);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(original, "\n", false);
            DiffWindow win = OpenSelection(window, 3, 5, "alpha\nbeta two\ngamma");
            DiffSourceOption mine = Side(win, false);
            Check("lines outside the selection are refused",
                !String.IsNullOrEmpty(window.CompareProbeApply(mine, 2, 1, "bad")) && !String.IsNullOrEmpty(window.CompareProbeApply(mine, 5, 2, "bad")) &&
                !String.IsNullOrEmpty(window.CompareProbeApply(mine, 6, 1, "bad")) && !String.IsNullOrEmpty(window.CompareProbeApply(mine, 7, 0, "bad")) &&
                DocumentText(window) == original, DocumentText(window));
            TextDocument document = window.ProbeSource.Document;
            int start = document.GetLineByNumber(3).Offset;
            document.Remove(start, document.GetLineByNumber(6).Offset - start);
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Check("deleted selection keeps the comparison with arrows off", Frozen(win, "alpha\nbeta\ngamma"), Described(win));
            Check("deleted selection refuses an apply", !String.IsNullOrEmpty(window.CompareProbeApply(mine, 3, 0, "bad")) && document.Text == "above one\nabove two\nbelow one\nbelow two", document.Text);
            window.ProbeUndo();
            Settle(win);
            ApplyArrows(win, true);
            Check("undo brings the selection back", DocumentText(window) == original.Replace("beta", "beta two"), DocumentText(window));
            document.Insert(0, "x");
            window.NotifyDiffSourcesChanged();
            Settle(win);
            bool frozen = Frozen(win, "alpha\nbeta two\ngamma");
            window.SetText(original + "\n");
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Check("reloaded document drops the selection and the notice", frozen && win.CurrentResult == null && (string)Get(win, "emptyKey") == "선택한 부분이 없어졌습니다." && !NoticeShown(win), Described(win));
            Check("dropped selection is not turned into a file", Side(win, false).IsSelection, Side(win, false).Id);
        } finally { CloseWindow(window); }

        window = NewWindow();
        try {
            window.ProbeNewFile();
            Pump();
            window.CompareProbeDocument(original, "\n", false);
            DiffWindow win = OpenSelection(window, 3, 5, "alpha");
            window.ProbeMarkClean();
            window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
            bool closed = window.ProbeCloseTab(1);
            Settle(win);
            Check("closed tab shows an error", closed && win.CurrentResult == null && (string)Get(win, "emptyKey") == "선택한 탭이 닫혔습니다.", (string)Get(win, "emptyKey"));
        } finally { CloseWindow(window); }
    }

    static void RefreshWidth() {
        MainWindow window = NewWindow();
        try {
            string lines = new string('한', 300) + "\n" + new string('i', 301) + "\n";
            window.CompareProbeDocument(lines + "mine", "\n", false);
            DiffWindow win = OpenSelection(window, 1, 3, lines + "old");
            if ((bool)Get(win, "wordWrap")) Call(win, "ToggleWordWrap");
            foreach (bool unified in new[] { false, true }) {
                win.ToggleUnified(unified);
                Settle(win);
                var bar = (System.Windows.Controls.Primitives.ScrollBar)Get(win, "hScrollBar");
                double before = bar.Maximum;
                bar.Value = before;
                Clip(lines + (unified ? "other" : "new"));
                Call(win, "RefreshAll");
                bool ready = Settle(win);
                Check("refresh keeps horizontal range unified=" + unified, ready && before > 0 &&
                    bar.Visibility == Visibility.Visible && bar.Maximum >= before - 1 && bar.Value >= before - 1,
                    before + " -> " + bar.Maximum + ", offset " + bar.Value);
            }
        } finally { CloseWindow(window); }
    }
    static void RefreshReplacedWidth() {
        MainWindow window = NewWindow();
        try {
            string tail = "\n" + new string('i', 301);
            window.CompareProbeDocument("mine" + tail, "\n", false);
            DiffWindow win = OpenSelection(window, 1, 2, new string('한', 300) + tail);
            if ((bool)Get(win, "wordWrap")) Call(win, "ToggleWordWrap");
            foreach (bool unified in new[] { false, true }) {
                win.ToggleUnified(unified);
                Settle(win);
                var bar = (System.Windows.Controls.Primitives.ScrollBar)Get(win, "hScrollBar");
                double before = bar.Maximum;
                string replacement = new string(unified ? '한' : '글', 300) + tail;
                Clip(replacement);
                Call(win, "RefreshAll");
                Check("same-width replacement unified=" + unified, Settle(win) && LeftText(win) == replacement &&
                    before > 0 && bar.Visibility == Visibility.Visible && bar.Maximum >= before - 1,
                    before + " -> " + bar.Maximum);
            }
        } finally { CloseWindow(window); }
    }
    static void ClipboardReads() {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(String.Join("\n", Body), "\n", false);
            reads = 0;
            DiffWindow win = OpenSelection(window, 3, 5, "alpha\nold");
            string id = Side(win, false).Id;
            var leftFirst = (DiffSourceOption)((ComboBoxItem)((ComboBox)Get(win, "leftCombo")).Items[0]).Tag;
            var rightFirst = (DiffSourceOption)((ComboBoxItem)((ComboBox)Get(win, "rightCombo")).Items[0]).Tag;
            Check("clipboard is first in both lists", leftFirst.IsClipboard && rightFirst.IsClipboard, leftFirst.Id + " " + rightFirst.Id);
            Check("menu reads the clipboard once", reads == 1, reads.ToString());
            Clip("alpha\nnew");
            window.ProbeSource.Document.Insert(window.ProbeSource.Document.GetLineByNumber(4).Offset, "x");
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Call(win, "ToggleIgnoreCase");
            Settle(win);
            Check("recomputing keeps the captured text", reads == 1 && LeftText(win) == "alpha\nold", reads + " " + LeftText(win));
            Call(win, "RefreshAll");
            Settle(win);
            Check("refresh reads again", reads == 2 && LeftText(win) == "alpha\nnew", reads + " " + LeftText(win));
            DiffWindow again = OpenSelection(window, 1, 2, "above one");
            Check("open window is reused with a new selection", Object.ReferenceEquals(again, win) && reads == 3 && Side(win, false).IsSelection && Side(win, false).Id != id, Side(win, false).Id);
            Call(win, "SwapSides");
            Settle(win);
            Check("swapped selection can still take changes", reads == 3 && Side(win, false).IsClipboard && CanApply(win, true) && !CanApply(win, false), "");
            Clip(delegate(DataObject data) { });
            window.CompareProbeNotice = null;
            window.CompareWithClipboardFromMenu();
            Settle(win);
            Check("an empty clipboard leaves the open comparison alone", window.CompareProbeNotice != null && Side(win, true).IsSelection && win.CurrentResult != null, window.CompareProbeNotice);
            win.Close();
            Pump();
            window.ShowDocumentDiff();
            win = window.CompareProbeWindow;
            Settle(win);
            bool listed = false;
            foreach (object item in ((ComboBox)Get(win, "rightCombo")).Items) listed |= ((DiffSourceOption)((ComboBoxItem)item).Tag).IsSelection;
            Check("closing the window forgets the selection", !listed, "");
        } finally { CloseWindow(window); }
    }
    static void ClipboardConversion() {
        MainWindow window = NewWindow();
        try {
            for (int mode = 0; mode < 2; mode++) {
                bool plain = mode == 1;
                string kind = plain ? "txt" : "md";
                window.CompareProbeDocument("body", "\n", plain);
                Clip(delegate(DataObject data) { data.SetData(DataFormats.UnicodeText, "own"); MarkdownClipboard.Set(data, "*own*"); });
                string text = window.CompareProbeClipboardText(window.CompareProbeTabOption());
                Check("own payload " + kind, text == (plain ? "own" : "*own*"), text);
                Clip(delegate(DataObject data) {
                    data.SetData(DataFormats.UnicodeText, "plain bold");
                    data.SetData(DataFormats.Html, "<html><body><!--StartFragment--><p>plain <b>bold</b></p><!--EndFragment--></body></html>");
                });
                text = window.CompareProbeClipboardText(window.CompareProbeTabOption());
                Check("html payload " + kind, plain ? text == "plain bold" : text.Contains("**bold**"), text);
                Clip("a\u00A0b");
                text = window.CompareProbeClipboardText(window.CompareProbeTabOption());
                Check("plain payload " + kind, text == "a\u00A0b", text);
                foreach (bool styled in new[] { false, true }) {
                    window.CompareProbeDocument("a b\nc", "\n", plain);
                    if (styled) ClipHtml("a\u00A0b\nc", EditorHtml("a\u00A0b\nc"));
                    else Clip("a\u00A0b\nc");
                    window.CompareWithClipboardFromMenu();
                    DiffWindow spaced = window.CompareProbeWindow;
                    Settle(spaced);
                    Check("a no-break space differs from a space " + kind + " html=" + styled, spaced.CurrentResult != null && spaced.CurrentResult.Hunks.Count == 1 &&
                        MarkdownClipboard.CanonicalNewlines(LeftText(spaced)) == "a\u00A0b\nc", LeftText(spaced));
                    spaced.Close();
                    Pump();
                }
            }
            window.CompareProbeDocument("alpha\nbeta\n", "\n", false);
            Clip("alpha\r\nbeta");
            window.CompareWithClipboardFromMenu();
            DiffWindow win = window.CompareProbeWindow;
            Settle(win);
            Check("whole document without a selection, newline differences ignored", !Side(win, false).IsSelection && Side(win, false).IsTab &&
                win.CurrentResult != null && win.CurrentResult.Hunks.Count == 0, Side(win, false).Id);
        } finally { CloseWindow(window); }
    }
    const string WebParagraph = "<p>see <b>bold</b> and <a href=\"https://example.com/\">link</a></p>", WebText = "see bold and link";
    static void ClipHtml(string text, string html) {
        Clip(delegate(DataObject data) {
            data.SetData(DataFormats.UnicodeText, text.Replace("\n", "\r\n"));
            data.SetData(DataFormats.Html, "<html><body><!--StartFragment-->" + html + "<!--EndFragment--></body></html>");
        });
    }
    static string EditorHtml(string text) {
        var html = new StringBuilder("<div style=\"color:#d4d4d4;background-color:#1e1e1e;font-family:Consolas,monospace;white-space:pre;\">");
        foreach (string line in text.Split('\n')) html.Append("<div><span style=\"color:#9cdcfe;\">").Append(System.Net.WebUtility.HtmlEncode(line)).Append("</span></div>");
        return html.Append("</div>").ToString();
    }
    static string SideText(DiffWindow win, bool left) {
        object published = Get(win, "published");
        return published == null ? null : ((DiffSnapshotData)Get(published, left ? "LeftSnapshot" : "RightSnapshot")).Text.Text;
    }
    static void SourceTextCase(string name, string body, int first, int last, string clip) {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(body, "\n", false);
            SelectLines(window, first, last);
            ClipHtml(clip, EditorHtml(clip));
            window.CompareWithClipboardFromMenu();
            DiffWindow win = window.CompareProbeWindow;
            Settle(win);
            Check(name + " keeps the copied text", MarkdownClipboard.CanonicalNewlines(SideText(win, true)) == clip, SideText(win, true));
            Call(win, "SwapSides");
            Settle(win);
            Check(name + " swapped keeps the copied text", MarkdownClipboard.CanonicalNewlines(SideText(win, false)) == clip, SideText(win, false));
            var lines = new List<string>(body.Split('\n'));
            lines.RemoveRange(first - 1, last - first + 1);
            lines.InsertRange(first - 1, clip.Split('\n'));
            ApplyArrows(win, false);
            Check(name + " applied", DocumentText(window) == String.Join("\n", lines.ToArray()), DocumentText(window) + " " + Notice(win));
        } finally { CloseWindow(window); }
    }
    static void ClipboardSourceText() {
        const string fence = "top\n\n```js\nlet a_b = 1*2;\nlet c_d = 3*4;\n```\n\nend";
        SourceTextCase("one code line", fence, 4, 4, "let a_b = 5*2*1;");
        SourceTextCase("code lines", fence, 4, 5, "let a_b = 5*2*1;\nlet c_d = [3];");
        SourceTextCase("formula lines", "top\n\n$$\na_b*c\nd_e*f\n$$\n\nend", 4, 5, "a_b*c*d\nd_e*f");
        SourceTextCase("html table line", "<table>\n<tr><td>a_b</td></tr>\n</table>\n\nend", 2, 2, "<tr><td>a_b*c*</td></tr>");
        SourceTextCase("one Markdown line", "**one** _two_\n# head one\nend text", 1, 1, "**one** _2_");
        SourceTextCase("Markdown lines", "**one** _two_\n# head one\nend text", 1, 2, "**one** _2_\n# head [1]");
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(fence, "\n", false);
            SelectLines(window, 4, 5);
            ClipHtml(WebText, WebParagraph);
            window.CompareWithClipboardFromMenu();
            Settle(window.CompareProbeWindow);
            DiffSourceOption code = Side(window.CompareProbeWindow, false), tab = window.CompareProbeTabOption();
            string[] texts = window.CompareProbeClipboardTexts(code, tab, code);
            Check("a web paragraph is converted unless every compared line is code", texts[0] == WebText && texts[2] == WebText &&
                texts[1].Contains("**bold**") && texts[1].Contains("](https://example.com/)"), String.Join(" | ", texts));
            ClipHtml("Title\none\ntwo", "<h2>Title</h2><ul><li>one</li><li>two</li></ul>");
            string list = window.CompareProbeClipboardTexts(tab)[0];
            Check("a web heading and list are converted", list.Contains("## Title") && list.Contains("- one"), list);
        } finally { CloseWindow(window); }
    }
    static void ClipboardEmpty() {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument("body", "\n", false);
            Clip(delegate(DataObject data) { });
            window.CompareProbeNotice = null;
            window.CompareWithClipboardFromMenu();
            Pump();
            string empty = window.CompareProbeNotice;
            Check("no text opens no window", window.CompareProbeWindow == null && !String.IsNullOrEmpty(empty), empty);
            MainWindow.DiffClipboardSource = delegate { return null; };
            window.CompareProbeNotice = null;
            window.CompareWithClipboardFromMenu();
            Pump();
            Check("busy clipboard opens no window", window.CompareProbeWindow == null && !String.IsNullOrEmpty(window.CompareProbeNotice) && window.CompareProbeNotice != empty, window.CompareProbeNotice);
        } finally { CloseWindow(window); }
    }

    static void ReopenedComparison() {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument("one\ntwo\nthree\nfour\nfive", "\n", false);
            DiffSourceOption first = window.CompareProbeTabOption();
            window.ProbeNewFile();
            Pump();
            window.CompareProbeDocument(String.Join("\n", Body), "\n", false);
            DiffSourceOption mine = window.CompareProbeTabOption();
            window.Topmost = true;
            DiffWindow win = OpenSelection(window, 3, 5, "alpha\nold");
            Check("comparison stays above an always-on-top window", win.Topmost, "");
            win.SetAlwaysOnTop(false);
            window.CompareProbeOther(mine);
            Settle(win);
            Check("comparing with another document leaves the selection and the clipboard", win.Topmost && Object.ReferenceEquals(Side(win, true).TabToken, mine.TabToken) &&
                !Side(win, true).IsSelection && Side(win, false) != null && Side(win, false).IsTab && !Side(win, false).IsSelection && !Object.ReferenceEquals(Side(win, false).TabToken, mine.TabToken),
                Side(win, true).Id + " " + (Side(win, false) == null ? "" : Side(win, false).Id));
            win.SetAlwaysOnTop(false);
            window.Topmost = false;
            window.CompareProbeTop(true);
            bool raised = win.Topmost;
            window.CompareProbeTop(false);
            Check("turning always-on-top on later raises an open comparison", raised && win.Topmost, "raised=" + raised);
            foreach (bool swapped in new[] { false, true }) {
                OpenSelection(window, 3, 5, "alpha\nold");
                if (swapped) { Call(win, "SwapSides"); Settle(win); }
                window.CompareProbeOther(first);
                Settle(win);
                Check("another tab is not compared with a leftover selection" + (swapped ? " after swapping" : ""), Object.ReferenceEquals(Side(win, true).TabToken, first.TabToken) &&
                    Side(win, false) != null && Side(win, false).IsTab && !Side(win, false).IsSelection && Object.ReferenceEquals(Side(win, false).TabToken, mine.TabToken),
                    Side(win, false) == null ? "" : Side(win, false).Id);
            }

            window.ProbeSource.Select(0, 0);
            Clip("above one");
            window.CompareWithClipboardFromMenu();
            Settle(win);
            var folds = (HashSet<int>)Get(win, "expandedFoldIds");
            folds.Add(12345);
            Clip("other");
            window.CompareWithClipboardFromMenu();
            Settle(win);
            Check("a new clipboard comparison starts over", LeftText(win).StartsWith("other", StringComparison.Ordinal) && !folds.Contains(12345), LeftText(win));
        } finally { CloseWindow(window); }
    }

    static CheckBox MineBox(DiffWindow win) { return (CheckBox)Get(win, "mineLeftBox"); }
    static string Sides(DiffWindow win) {
        return (Side(win, true) == null ? "-" : Side(win, true).Id) + " | " + (Side(win, false) == null ? "-" : Side(win, false).Id) + " box=" + MineBox(win).Visibility + "," + MineBox(win).IsChecked;
    }
    static bool MineAt(DiffWindow win, bool left, bool clipboard) {
        DiffSourceOption mine = Side(win, left), other = Side(win, !left);
        return mine != null && other != null && mine.IsTab && (clipboard ? other.IsClipboard : other.Id.StartsWith("saved:", StringComparison.Ordinal)) &&
            MineBox(win).Visibility == Visibility.Visible;
    }
    static DiffWindow Reopen(MainWindow window, Action open) {
        if (window.CompareProbeWindow != null) { window.CompareProbeWindow.Close(); Pump(); }
        open();
        Settle(window.CompareProbeWindow);
        return window.CompareProbeWindow;
    }
    static void MySide(string root) {
        string text = String.Join("\n", Body), file = NewFile(root, "side.md", text);
        MainWindow window = NewWindow(), second = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            TypeAtEnd(window, " mine");
            DiffWindow win = Reopen(window, delegate { window.ShowDocumentDiff(); });
            Check("side off: saved copy left, my text right", MineAt(win, false, false) && MineBox(win).IsChecked == false, Sides(win));
            window.CompareProbeOther(window.CompareProbeTabOption());
            Settle(win);
            Check("side off: the tab menu keeps my text right in an open window", MineAt(win, false, false), Sides(win));
            MineBox(win).IsChecked = true;
            Settle(win);
            Check("side on: the open comparison turns around", MineAt(win, true, false) && SideText(win, true).EndsWith(" mine", StringComparison.Ordinal) &&
                !SideText(win, false).EndsWith(" mine", StringComparison.Ordinal) && CanApply(win, true) && !CanApply(win, false), Sides(win));
            Call(win, "SwapSides");
            Settle(win);
            Call(win, "RefreshAll");
            Settle(win);
            Check("side on: swapping by hand stays and keeps the option", MineAt(win, false, false) && MineBox(win).IsChecked == true, Sides(win));

            win = Reopen(window, delegate { window.ShowDocumentDiff(); });
            Check("side on: my text opens left of the saved copy", MineAt(win, true, false) && MineBox(win).IsChecked == true, Sides(win));
            win = Reopen(window, delegate { window.CompareProbeRequest(window.CompareProbeTab); PumpWait(100); });
            Check("side on: the external change comparison follows", MineAt(win, true, false), Sides(win));
            win = Reopen(window, delegate { OpenSelection(window, 3, 5, "alpha\nbeta two\ngamma"); });
            Check("side on: a selection opens left of the clipboard", MineAt(win, true, true) && Side(win, true).IsSelection && CanApply(win, true) && !CanApply(win, false), Sides(win));
            ApplyArrows(win, false);
            Check("side on: arrows take the clipboard into my text", DocumentText(window) == text.Replace("beta", "beta two") + " mine", DocumentText(window));

            second.CompareProbeDocument("body", "\n", false);
            Clip("other");
            DiffWindow away = Reopen(second, delegate { second.CompareWithClipboardFromMenu(); });
            Check("side on: another window follows", MineAt(away, true, true) && MineBox(away).IsChecked == true, Sides(away));
            string settings = Path.Combine(root, "side-settings.xml");
            MainWindow.TestPreferencesPath = settings;
            try {
                foreach (bool on in new[] { false, true }) {
                    MineBox(away).IsChecked = on;
                    Settle(away);
                    MainWindow restarted = NewWindow();
                    try {
                        restarted.CompareProbeDocument("body", "\n", false);
                        DiffWindow loaded = Reopen(restarted, delegate { restarted.CompareWithClipboardFromMenu(); });
                        Check("side is saved to the settings file and loaded by a new window: " + on, File.ReadAllText(settings).Contains("compareMineLeft") == on &&
                            MineAt(loaded, on, true) && MineBox(loaded).IsChecked == on, Sides(loaded));
                    } finally { CloseWindow(restarted); }
                }
            } finally { MainWindow.TestPreferencesPath = null; }
            foreach (double width in new[] { 640.0, 1100.0 }) {
                away.Width = width;
                Settle(away);
                TextBlock hint = (TextBlock)Get(away, "statusHint");
                double room = ((Grid)Get(away, "statusGrid")).ActualWidth, used = MineBox(away).DesiredSize.Width + hint.DesiredSize.Width;
                Check("the side box and the hint are both shown at " + width, MineBox(away).ActualWidth > 0 && hint.Visibility == Visibility.Visible && used <= room, used + " of " + room);
            }

            window.ProbeNewFile();
            Pump();
            window.CompareProbeDocument("two", "\n", false);
            DiffSourceOption mine = window.CompareProbeTabOption();
            win = Reopen(window, delegate { window.ShowDocumentDiff(); });
            Check("side on: two documents keep their places without the box", Object.ReferenceEquals(Side(win, true).TabToken, mine.TabToken) && Side(win, false).IsTab &&
                MineBox(win).Visibility != Visibility.Visible, Sides(win));
            Clip("two more");
            window.CompareWithClipboardFromMenu();
            Settle(win);
            MineBox(win).IsChecked = false;
            Settle(win);
            Settle(away);
            Check("side off again: both windows turn back", MineAt(win, false, true) && MineAt(away, false, true) && MineBox(away).IsChecked == false, Sides(win) + " / " + Sides(away));
        } finally { CloseWindow(window); CloseWindow(second); }
    }

    static string NewFile(string root, string name, string text) {
        string file = Path.Combine(root, name);
        File.WriteAllText(file, text, new UTF8Encoding(false));
        return file;
    }
    static void ExternalWrite(string file, string text) {
        File.WriteAllText(file, text, new UTF8Encoding(false));
        tick++;
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(3 * tick));
    }
    static void TypeAt(MainWindow window, int offset, string text) {
        window.ProbeSource.Select(offset, 0);
        window.ProbeSource.TextArea.PerformTextInput(text);
        Pump();
    }
    static void TypeAtEnd(MainWindow window, string text) { TypeAt(window, window.ProbeSource.Document.TextLength, text); }
    static void SelectionFileTab(string root) {
        string file = NewFile(root, "selection.md", String.Join("\n", Body) + "\n");
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            DiffWindow win = OpenSelection(window, 3, 5, "alpha");
            Call(win, "RefreshSourceLists");
            Check("selection of a file tab stays a selection", Side(win, false).IsSelection && Side(win, false).Label.Contains("selection.md"), Side(win, false).Label);
            OpenSelection(window, 1, 2, "alpha");
            Check("a replaced selection leaves no file entry", ((List<DiffSourceOption>)Get(win, "extraOptions")).Count == 0, "");
        } finally { CloseWindow(window); }
    }
    static void FileKinds(string root) {
        for (int mode = 0; mode < 2; mode++) {
            bool plain = mode == 1;
            string kind = plain ? "txt" : "md", file = NewFile(root, "kind." + kind, "body\n");
            MainWindow window = NewWindow();
            try {
                window.CompareProbeLoad(file);
                Pump();
                window.CompareProbeMode(!plain);
                Clip(delegate(DataObject data) { data.SetData(DataFormats.UnicodeText, "own"); MarkdownClipboard.Set(data, "*own*"); });
                string disk = plain ? "own" : "*own*", live = plain ? "*own*" : "own";
                string saved = window.CompareProbeClipboardText(window.CompareProbeSavedOption());
                string picked = window.CompareProbeClipboardText(new DiffSourceOption { Id = "file:" + file, Label = kind, FullPath = file });
                string tab = window.CompareProbeClipboardText(window.CompareProbeTabOption());
                Check("saved copy and file follow the disk file " + kind, saved == disk && picked == disk, saved + " " + picked);
                Check("tab follows the mode in use " + kind, tab == live, tab);
            } finally { CloseWindow(window); }
        }
    }
    static string RightText(DiffWindow win) {
        object published = Get(win, "published");
        return published == null ? null : ((DiffSnapshotData)Get(published, "RightSnapshot")).Text.Text;
    }
    static string Described(DiffWindow win) {
        return RightText(win) + " / right=" + CanApply(win, false) + " left=" + CanApply(win, true) + " " + (string)Get(win, "emptyKey") + " " + Notice(win);
    }
    static bool NoticeShown(DiffWindow win) { return ((TextBlock)Get(win, "noticeText")).Visibility == Visibility.Visible; }
    static bool Frozen(DiffWindow win, string mine) {
        return win.CurrentResult != null && RightText(win) == mine && !CanApply(win, false) && !CanApply(win, true) && !Side(win, false).IsEditable &&
            (string)Get(win, "noticeKey") == DiffWindow.SurroundingsKey && NoticeShown(win);
    }
    static bool Available(DiffWindow win, string mine) {
        return win.CurrentResult != null && RightText(win) == mine && CanApply(win, false) && Get(win, "noticeKey") == null && !NoticeShown(win);
    }
    static void SurroundingCase(MainWindow window, string name, string original, string mine, Action change) {
        DiffWindow win = window.CompareProbeWindow;
        change();
        Settle(win);
        string changed = DocumentText(window), state = Described(win);
        bool frozen = changed != original && Frozen(win, mine) && win.CurrentResult.Hunks.Count > 0;
        bool refused = !String.IsNullOrEmpty(window.CompareProbeApply(Side(win, false), 3, 1, "bad")) && DocumentText(window) == changed;
        Check(name + " keeps the comparison with arrows off", frozen && refused, state + " / " + changed);
        for (int i = 0; i < 10 && DocumentText(window) != original; i++) window.ProbeUndo();
        Settle(win);
        Check(name + " undone brings the arrows back", DocumentText(window) == original && Available(win, mine), Described(win) + " / " + DocumentText(window));
    }
    static void SelectionSurroundings() {
        for (int mode = 0; mode < 4; mode++) {
            bool plain = mode % 2 == 1;
            string newline = mode < 2 ? "\n" : "\r\n", name = "surroundings " + (plain ? "txt " : "md ") + (mode < 2 ? "LF" : "CRLF");
            var rows = new List<string>(Body);
            rows[0] = "*above* one";
            string original = String.Join(newline, rows.ToArray()), mine = String.Join(newline, new[] { "alpha", "beta", "gamma" });
            rows[3] = "beta two";
            string wanted = String.Join(newline, rows.ToArray()), taken = String.Join(newline, new[] { "alpha", "beta two", "gamma" });
            MainWindow window = NewWindow();
            try {
                window.CompareProbeDocument(original, newline, plain);
                DiffWindow win = OpenSelection(window, 3, 5, "alpha\nbeta two\ngamma");
                ApplyArrows(win, true);
                bool applied = DocumentText(window) == wanted;
                window.ProbeUndo();
                Settle(win);
                bool undone = DocumentText(window) == original && Available(win, mine);
                window.ProbeRedo();
                Settle(win);
                bool redone = DocumentText(window) == wanted && Available(win, taken);
                window.ProbeUndo();
                Settle(win);
                ApplyArrows(win, true);
                Check(name + " arrow, undo, redo, arrow again", applied && undone && redone && DocumentText(window) == wanted,
                    "applied=" + applied + " undone=" + undone + " redone=" + redone + " " + DocumentText(window));
                window.ProbeUndo();
                Settle(win);
                TypeAt(window, window.ProbeSource.Document.GetLineByNumber(4).EndOffset, "x");
                Settle(win);
                Check(name + " typing inside keeps the arrows", Available(win, mine.Replace("beta", "betax")), Described(win));
                for (int i = 0; i < 10 && DocumentText(window) != original; i++) window.ProbeUndo();
                Settle(win);
                SurroundingCase(window, name + " typing above", original, mine, delegate { TypeAt(window, 0, "x"); });
                SurroundingCase(window, name + " typing below", original, mine, delegate { TypeAtEnd(window, "x"); });
                SurroundingCase(window, name + " newline toggle", original, mine, delegate { window.ToggleDocumentNewline(); });
                SurroundingCase(window, name + " mode conversion", original, mine, delegate { window.CompareProbeToggleMode(); });
                ApplyArrows(win, true);
                Check(name + " arrow after everything was undone", DocumentText(window) == wanted, DocumentText(window) + " " + Notice(win));
            } finally { CloseWindow(window); }
        }
    }
    static void SelectionAsSource() {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeDocument(String.Join("\n", Body), "\n", false);
            DiffWindow win = OpenSelection(window, 3, 5, "alpha");
            TextDocument document = window.ProbeSource.Document;
            window.ProbeNewFile();
            Pump();
            window.CompareProbeDocument("alpha\nother", "\n", false);
            Call(win, "SetSide", true, window.CompareProbeTabOption());
            Settle(win);
            bool both = CanApply(win, true) && CanApply(win, false);
            document.Insert(0, "x");
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Check("a stale selection gives no arrows to the other document", both && Frozen(win, "alpha\nbeta\ngamma"), "both=" + both + " " + Described(win));
            document.Remove(0, 1);
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Check("both arrows return with the surroundings", CanApply(win, true) && Available(win, "alpha\nbeta\ngamma"), Described(win));
        } finally { CloseWindow(window); }
    }
    static void SelectionAndItsDocument() {
        MainWindow window = NewWindow();
        try {
            string original = String.Join("\n", Body);
            window.CompareProbeDocument(original, "\n", true);
            DiffWindow win = OpenSelection(window, 3, 5, "alpha");
            for (int side = 0; side < 2; side++) {
                bool left = side == 0;
                if (!left) { Call(win, "SwapSides"); Settle(win); }
                else { Call(win, "SetSide", true, window.CompareProbeTabOption()); Settle(win); }
                bool shown = win.CurrentResult != null && win.CurrentResult.Hunks.Count > 0 && Side(win, left).IsTab && !Side(win, left).IsSelection && Side(win, !left).IsSelection;
                bool off = !CanApply(win, true) && !CanApply(win, false);
                Call(win, "CopyHunk", win.CurrentResult.Hunks[0].Index, true);
                Call(win, "CopyHunk", win.CurrentResult.Hunks[0].Index, false);
                Settle(win);
                Check("a selection beside its own document has no arrows, selection " + (left ? "right" : "left"), shown && off && DocumentText(window) == original, Described(win) + " / " + DocumentText(window));
            }
            string outcome = window.CompareProbeApply(window.CompareProbeTabOption(), Side(win, true), 1, 1, "bad");
            Check("an apply from a selection to its own document is refused", !String.IsNullOrEmpty(outcome) && DocumentText(window) == original, outcome + " " + DocumentText(window));
        } finally { CloseWindow(window); }
    }
    static void SelectionLoneCr() {
        for (int mode = 0; mode < 2; mode++) {
            MainWindow window = NewWindow();
            try {
                window.CompareProbeDocument("seed", "\n", mode == 1);
                TextDocument document = window.ProbeSource.Document;
                document.Replace(0, document.TextLength, "o1\rs1\no2");
                DiffWindow win = OpenSelection(window, 2, 2, "alpha");
                string outcome = window.CompareProbeApply(Side(win, false), 2, 0, "");
                Check("lone CR above the selection is not rewritten " + (mode == 1 ? "txt" : "md"),
                    outcome == "변경 범위를 계산할 수 없습니다." && document.Text == "o1\rs1\no2", outcome + " " + document.Text);
            } finally { CloseWindow(window); }
        }
    }
    static void ReloadCase(string name, string file, int first, int last, Action<MainWindow> reload) {
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            DiffWindow win = OpenSelection(window, first, last, "alpha");
            bool selected = win != null && Side(win, false).IsSelection && win.CurrentResult != null;
            reload(window);
            window.NotifyDiffSourcesChanged();
            Settle(win);
            Check("reload drops the selection: " + name, selected && win.CurrentResult == null && !CanApply(win, false) && (string)Get(win, "emptyKey") == "선택한 부분이 없어졌습니다.", "selected=" + selected + " " + (string)Get(win, "emptyKey"));
        } finally { CloseWindow(window); }
    }
    static void SelectionReloaded(string root) {
        string text = String.Join("\n", Body), file = NewFile(root, "reload.md", text), changing = NewFile(root, "reload-disk.md", text);
        ReloadCase("whole document", file, 1, 7, delegate(MainWindow window) { window.SetText("one\ntwo"); });
        ReloadCase("to the end of the document", file, 3, 7, delegate(MainWindow window) { window.SetText(text); });
        ReloadCase("same text", file, 3, 5, delegate(MainWindow window) { window.SetText(text); });
        ReloadCase("changed on disk", changing, 1, 7, delegate(MainWindow window) {
            ExternalWrite(changing, "one\ntwo");
            Answer(true, false);
            window.RunExternalCheck();
            PumpWait(60);
        });
        ReloadCase("edits discarded", file, 1, 7, delegate(MainWindow window) { TypeAtEnd(window, "MINE"); window.CompareProbeDiscard(); });
        ReloadCase("nothing to discard", file, 3, 5, delegate(MainWindow window) { window.CompareProbeDiscard(); });
        var large = new StringBuilder(text);
        while (large.Length < SavedBaseline.LargeThresholdChars) large.Append("\nfiller line of a large document");
        ReloadCase("large document discarded", NewFile(root, "reload-large.txt", large.ToString()), 3, 5, delegate(MainWindow window) { window.CompareProbeDiscard(); });

        MainWindow kept = NewWindow();
        try {
            kept.CompareProbeDocument(text, "\n", false);
            DiffWindow win = OpenSelection(kept, 1, 7, "alpha");
            TextDocument document = kept.ProbeSource.Document;
            document.Replace(0, document.TextLength, "one\ntwo");
            kept.NotifyDiffSourcesChanged();
            Settle(win);
            Check("rewriting every selected line keeps the selection", win.CurrentResult != null && CanApply(win, false) && RightText(win) == "one\ntwo", RightText(win));
            kept.ProbeNewFile();
            Pump();
            kept.SetText("another tab");
            kept.NotifyDiffSourcesChanged();
            Settle(win);
            Check("text set in another tab keeps the selection", !Object.ReferenceEquals(kept.CompareProbeTab, Side(win, false).TabToken) &&
                Side(win, false).IsSelection && win.CurrentResult != null && RightText(win) == "one\ntwo", (string)Get(win, "emptyKey"));
        } finally { CloseWindow(kept); }
    }

    const string Original = "line1\nline2\nline3\n";
    const string Changed = "line1\nline2 changed\nline3\n";
    static readonly List<string> asked = new List<string>();
    static readonly List<string> compared = new List<string>();
    static void Answer(bool accept, bool compare) {
        asked.Clear(); compared.Clear();
        MainWindow.ExternalChangeDialog = delegate(string kind, string full) { asked.Add(kind); return accept; };
        MainWindow.ExternalCompareDialog = delegate(string kind, string full) { compared.Add(kind); return compare; };
    }
    static bool ComparesDisk(DiffWindow win, MainWindow.DocumentTab tab) {
        return win != null && Side(win, true).Id.StartsWith("saved:", StringComparison.Ordinal) && Object.ReferenceEquals(Side(win, true).TabToken, tab) &&
            Side(win, false).Id.StartsWith("tab:", StringComparison.Ordinal) && Object.ReferenceEquals(Side(win, false).TabToken, tab);
    }
    static void ExternalChanged(string root) {
        string file = NewFile(root, "changed.md", Original);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            ExternalWrite(file, Changed);
            Answer(false, true);
            window.RunExternalCheck();
            PumpWait(60);
            DiffWindow win = window.CompareProbeWindow;
            Check("changed: compare opens the disk copy against the tab", ComparesDisk(win, window.CompareProbeTab) && String.Join(",", compared.ToArray()) == "changed", String.Join(",", compared.ToArray()));
            Check("changed: the document is untouched", DocumentText(window) == Original, DocumentText(window));
            window.RunExternalCheck();
            PumpWait(60);
            Check("changed: the same change is not asked again", compared.Count == 1 && asked.Count == 0, compared.Count + "/" + asked.Count);
            if (win != null) ApplyArrows(win, true);
            Check("changed: arrows take the disk lines", DocumentText(window) == Changed, DocumentText(window));
            ExternalWrite(file, Changed + "line4\n");
            Answer(false, true);
            window.RunExternalCheck();
            PumpWait(60);
            Check("changed: a dirty document offers compare too", String.Join(",", compared.ToArray()) == "changed-dirty" && DocumentText(window) == Changed, String.Join(",", compared.ToArray()));
            if (win != null) Settle(win);
            File.Delete(file);
            Answer(false, true);
            window.RunExternalCheck();
            PumpWait(60);
            Check("removed: no compare choice", compared.Count == 0 && String.Join(",", asked.ToArray()) == "removed", String.Join(",", asked.ToArray()));
        } finally { CloseWindow(window); }
    }
    static void ExternalRecreated(string root) {
        string file = NewFile(root, "recreated.md", Original);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            File.Delete(file);
            Answer(false, true);
            window.RunExternalCheck();
            ExternalWrite(file, Changed);
            window.RunExternalCheck();
            PumpWait(60);
            Check("recreated: compare opens and the document stays unsaved", String.Join(",", asked.ToArray()) == "removed" && String.Join(",", compared.ToArray()) == "changed-dirty" &&
                ComparesDisk(window.CompareProbeWindow, window.CompareProbeTab) && window.Title.StartsWith("* ", StringComparison.Ordinal) && DocumentText(window) == Original,
                String.Join(",", asked.ToArray()) + "/" + String.Join(",", compared.ToArray()) + " " + window.Title);
        } finally { CloseWindow(window); }
    }
    static void ExternalSave(string root) {
        string file = NewFile(root, "save.md", Original);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            TypeAtEnd(window, "MINE");
            string mine = DocumentText(window);
            ExternalWrite(file, Changed);
            Answer(true, true);
            bool saved = window.CompareProbeSave();
            Check("overwrite: compare cancels the save", !saved && window.LastSaveCancelled && File.ReadAllText(file) == Changed && DocumentText(window) == mine, "saved=" + saved + " " + File.ReadAllText(file));
            PumpWait(60);
            Check("overwrite: compare opens after the save ended", ComparesDisk(window.CompareProbeWindow, window.CompareProbeTab) && !window.CompareProbePending, String.Join(",", compared.ToArray()));
            saved = window.CompareProbeSave();
            Check("overwrite: the next save asks again", !saved && String.Join(",", compared.ToArray()) == "overwrite,overwrite" && File.ReadAllText(file) == Changed, String.Join(",", compared.ToArray()));
            PumpWait(60);
            if (window.CompareProbeWindow != null) { window.CompareProbeWindow.Close(); Pump(); }
            Answer(false, false);
            saved = window.CompareProbeSave();
            Check("overwrite: cancel still cancels", !saved && !window.CompareProbePending && File.ReadAllText(file) == Changed, "");
            Answer(true, false);
            saved = window.CompareProbeSave();
            Check("overwrite: overwrite still writes", saved && File.ReadAllText(file) == mine && String.Join(",", asked.ToArray()) == "overwrite", File.ReadAllText(file));
        } finally { CloseWindow(window); }
    }
    static void ExternalClose(string root) {
        string file = NewFile(root, "close.md", Original);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            TypeAtEnd(window, "MINE");
            MainWindow.DocumentTab tab = window.CompareProbeTab;
            string mine = DocumentText(window);
            window.ProbeNewFile();
            Pump();
            MainWindow.DocumentTab active = window.CompareProbeTab;
            ExternalWrite(file, Changed);
            Answer(true, true);
            window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Save);
            bool closing = window.CompareProbeConfirmTabs();
            Check("close: compare cancels the close and returns to the previous tab", !closing && !Object.ReferenceEquals(tab, active) && Object.ReferenceEquals(window.CompareProbeTab, active), "closing=" + closing);
            PumpWait(60);
            DiffWindow win = window.CompareProbeWindow;
            Check("close: the comparison belongs to the asked tab", ComparesDisk(win, tab), win == null ? "no window" : Side(win, false).Id);
            Check("close: nothing was written", File.ReadAllText(file) == Changed && tab.Source.Document.Text == mine, File.ReadAllText(file));
        } finally { CloseWindow(window); }
    }
    static void ExternalRequest(string root) {
        string file = NewFile(root, "request.md", Original);
        MainWindow window = NewWindow();
        try {
            window.CompareProbeLoad(file);
            Pump();
            MainWindow.DocumentTab tab = window.CompareProbeTab;
            bool held = false;
            window.RunModalDialog(delegate { window.CompareProbeRequest(tab); PumpWait(40); held = window.CompareProbeWindow == null && window.CompareProbePending; });
            PumpWait(60);
            Check("request waits for the dialog", held && ComparesDisk(window.CompareProbeWindow, tab) && !window.CompareProbePending, "held=" + held);
            if (window.CompareProbeWindow != null) window.CompareProbeWindow.Close();
            Pump();
            for (int mode = 0; mode < 2; mode++) {
                window.CompareProbeEnding(mode == 0, mode == 1);
                window.CompareProbeRequest(tab);
                PumpWait(40);
                bool dropped = window.CompareProbeWindow == null && !window.CompareProbePending;
                window.CompareProbeEnding(false, false);
                PumpWait(40);
                Check(mode == 0 ? "request is dropped while closing" : "request is dropped at session end", dropped && window.CompareProbeWindow == null, "");
            }
            window.CompareProbeRequest(new MainWindow.DocumentTab());
            PumpWait(40);
            Check("request for a closed tab opens nothing", window.CompareProbeWindow == null && !window.CompareProbePending, "");
        } finally { CloseWindow(window); }
    }
    static void ExternalCancelledOpen(string root) {
        string file = NewFile(root, "cancel.md", Original);
        for (int mode = 0; mode < 2; mode++) {
            MainWindow window = NewWindow();
            try {
                window.CompareProbeLoad(file);
                Pump();
                MainWindow.DocumentTab tab = window.CompareProbeTab;
                window.CompareProbeStartOpen(mode == 1);
                window.CompareProbeRequest(tab);
                PumpWait(40);
                bool held = window.CompareProbeWindow == null && window.CompareProbePending;
                window.CompareProbeCancelOpen();
                PumpWait(60);
                Check(mode == 0 ? "cancelled open: the waiting comparison opens" : "cancelled conversion: the waiting comparison opens",
                    held && ComparesDisk(window.CompareProbeWindow, tab) && !window.CompareProbePending, "held=" + held + " pending=" + window.CompareProbePending);
            } finally { CloseWindow(window); }
        }
    }
    static void ExternalAcknowledged(string root) {
        string one = NewFile(root, "asked-one.md", Original), two = NewFile(root, "asked-two.md", Original);
        MainWindow window = NewWindow(), moved = null;
        try {
            window.CompareProbeLoad(one);
            Pump();
            TypeAtEnd(window, "ONE");
            window.ProbeNewFile();
            Pump();
            window.CompareProbeLoad(two);
            Pump();
            TypeAtEnd(window, "TWO");
            Answer(false, true);
            for (int index = 1; index >= 0; index--) {
                window.ProbeActivateTab(index);
                PumpWait(60);
                ExternalWrite(index == 0 ? one : two, Changed);
                window.CompareProbeSave();
                PumpWait(60);
                if (window.CompareProbeWindow != null) { window.CompareProbeWindow.Close(); Pump(); }
            }
            Check("asked: both saves offer compare", String.Join(",", compared.ToArray()) == "overwrite,overwrite", String.Join(",", compared.ToArray()));
            Answer(false, false);
            window.ProbeActivateTab(1);
            PumpWait(60);
            window.RunExternalCheck();
            PumpWait(60);
            Check("asked: an answer in another tab does not repeat the question", compared.Count == 0, String.Join(",", compared.ToArray()));
            bool saved = window.CompareProbeSave();
            Check("asked: the next save still asks", !saved && String.Join(",", asked.ToArray()) == "overwrite" && File.ReadAllText(two) == Changed, String.Join(",", asked.ToArray()));
            Answer(false, false);
            MainWindow.DocumentTab tab = window.CompareProbeTab;
            moved = TabTransfer.MoveToNewWindow(window, tab.Item, null, true);
            PumpWait(60);
            if (moved != null) { moved.RunExternalCheck(); PumpWait(60); }
            Check("asked: a moved tab does not repeat the question", moved != null && Object.ReferenceEquals(moved.CompareProbeTab, tab) && compared.Count == 0, String.Join(",", compared.ToArray()));
        } finally {
            if (moved != null) CloseWindow(moved);
            CloseWindow(window);
        }
    }
    static void ExternalQueuedOpen(string root) {
        for (int mode = 0; mode < 3; mode++) {
            string name = mode == 0 ? "keep" : mode == 1 ? "compare" : "reload", file = NewFile(root, "queued-" + name + ".md", Original);
            MainWindow window = NewWindow();
            try {
                window.CompareProbeLoad(file);
                Pump();
                ExternalWrite(file, Changed);
                Answer(mode == 2, mode == 1);
                bool opening = false;
                Func<string, string, bool> answer = MainWindow.ExternalCompareDialog;
                MainWindow.ExternalCompareDialog = delegate(string kind, string full) {
                    window.CompareProbeOpen(file);
                    opening = window.CompareProbeOpening;
                    return answer(kind, full);
                };
                window.RunExternalCheck();
                bool waits = opening && DocumentText(window) == Original && window.CompareProbeWindow == null;
                int end = Environment.TickCount + 10000;
                while (window.CompareProbeOpening && unchecked(Environment.TickCount - end) < 0) PumpWait(20);
                PumpWait(60);
                if (mode == 1) Check("queued open: compare opens after it", waits && ComparesDisk(window.CompareProbeWindow, window.CompareProbeTab), "waits=" + waits);
                MainWindow.ExternalCompareDialog = answer;
                window.RunExternalCheck();
                PumpWait(60);
                Check(mode == 2 ? "queued open: reload waits for the next question" : "queued open: " + name + " is recorded",
                    waits && compared.Count == (mode == 2 ? 2 : 1) && DocumentText(window) == (mode == 2 ? Changed : Original), "waits=" + waits + " " + String.Join(",", compared.ToArray()));
            } finally { CloseWindow(window); }
        }
    }
}
}
#endif
