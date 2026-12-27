using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
// --structural-probe <outDir>: table checks for MarkdownStructuralInput. Every case builds
// a fresh TextDocument, applies the returned edits in list order exactly like the host and
// compares text and selection with the «»/‸ marked expectation. The probe class is kept
// separate so helper names never land in MainWindow. The optional extra section drives the
// live view's list autoformat through a real window (see LiveAutoFormatProbe).
internal static class MarkdownStructuralInputProbe {
    internal static int Run(string outDir, Action<Action<string,bool,string>> extra) {
        string dir;
        try {
            dir = Path.GetFullPath(outDir);
            Directory.CreateDirectory(dir);
        } catch (Exception) {
            return 2;
        }
        StringBuilder report = new StringBuilder();
        report.Append("# MarkdownStructuralInput probe\n\n");
        bool all = true;
        int passed = 0;
        int failed = 0;
        int cases = 0;
        int exit = 0;
        try {
            List<InputCase> list = BuildCases();
            for (int i = 0; i < list.Count; i++) {
                cases++;
                string detail = null;
                bool ok = RunCase(list[i], out detail);
                if (ok) {
                    passed++;
                    report.Append("PASS ").Append(list[i].Name).Append('\n');
                } else {
                    failed++;
                    all = false;
                    report.Append("FAIL ").Append(list[i].Name);
                    if (detail != null) report.Append(": ").Append(detail);
                    report.Append('\n');
                }
            }

            string sequenceDetail;
            cases++;
            if (RunEnterSequence(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence empty ordered item repeats 1..4\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence empty ordered item repeats 1..4");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunBackspaceSequence(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence backspace removes marker then indentation\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence backspace removes marker then indentation");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunAutoFormatUndo(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence autoformat undo restores the exact text\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence autoformat undo restores the exact text");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunTableEndTabUndo(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence table-end Tab appends one row as one undo step\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence table-end Tab appends one row as one undo step");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunBigTableChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence table keys read a 2503-row table\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence table keys read a 2503-row table");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunLineStructureChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence caret-row line-structure detection\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence caret-row line-structure detection");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunFenceDeleteChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence Delete at a fence boundary is detected\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence Delete at a fence boundary is detected");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunDetachedBlockCacheChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence detached incremental block index stays O(1) after edits\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence detached incremental block index stays O(1) after edits");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunOneLineHtmlTableChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence one-line HTML table BlockAt and WalkBlocks classification\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence one-line HTML table BlockAt and WalkBlocks classification");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunHtmlCommentReopenChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS sequence --> closing a <table><!-- comment re-reads the opener above a one-line table\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL sequence --> closing a <table><!-- comment re-reads the opener above a one-line table");
                if (sequenceDetail != null) report.Append(": ").Append(sequenceDetail);
                report.Append('\n');
            }
            cases++;
            if (RunQuotedListDepthCheck(out sequenceDetail)) {
                passed++;
                report.Append("PASS R5-06 quoted list Tab/Shift+Tab changes rendered depth\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL R5-06 quoted list Tab/Shift+Tab changes rendered depth: ").Append(sequenceDetail).Append('\n');
            }
            cases++;
            if (RunTableLevelRoundTrip(out sequenceDetail)) {
                passed++;
                report.Append("PASS table numbering carries independently of table indent and outdent\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL table numbering carries independently of table indent and outdent: ").Append(sequenceDetail).Append('\n');
            }
            cases++;
            if (Run271Fix2AndFix3Checks(out sequenceDetail)) {
                passed++;
                report.Append("PASS 2.7.1 fix2 pasted fences + symmetric child shift and fix3 ScanListRun continuations\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL 2.7.1 fix2 pasted fences + symmetric child shift and fix3 ScanListRun continuations: ").Append(sequenceDetail).Append('\n');
            }
            cases++;
            if (RunCodeMapAndStructuralRegressionChecks(out sequenceDetail)) {
                passed++;
                report.Append("PASS regression checks N123/N108/N110/N93/N81/N19\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL regression checks N123/N108/N110/N93/N81/N19: ").Append(sequenceDetail).Append('\n');
            }
            if (extra != null) {
                report.Append("\n## Live view list autoformat\n");
                Action<string, bool, string> extraCheck = delegate(string name, bool ok, string detail) {
                    cases++;
                    if (ok) {
                        passed++;
                        report.Append("PASS ").Append(name).Append('\n');
                    } else {
                        failed++;
                        all = false;
                        report.Append("FAIL ").Append(name);
                        if (detail != null) report.Append(": ").Append(detail);
                        report.Append('\n');
                    }                };
                try {
                    extra(extraCheck);
                } catch (Exception ex) {
                    failed++;
                    all = false;
                    report.Append("FAIL live view list autoformat: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
                }
            }
        } catch (Exception ex) {
            exit = 2;
            all = false;
            report.Append("EXCEPTION ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');
            report.Append(ex.StackTrace).Append('\n');
        } finally {
            report.Append("\nCases: ").Append(cases.ToString(CultureInfo.InvariantCulture))
                .Append("  PASS: ").Append(passed.ToString(CultureInfo.InvariantCulture))
                .Append("  FAIL: ").Append(failed.ToString(CultureInfo.InvariantCulture)).Append('\n');
            report.Append("Result: ").Append(exit == 0 && all ? "PASS" : "FAIL").Append('\n');
            try {
                File.WriteAllText(Path.Combine(dir, "structural-probe.txt"), report.ToString(), new UTF8Encoding(false));
                string passFile = Path.Combine(dir, "structural-probe-PASS.txt");
                if (exit == 0 && all) File.WriteAllText(passFile, "PASS\n", new UTF8Encoding(false));
                else if (File.Exists(passFile)) File.Delete(passFile);
            } catch (Exception) {
                exit = 2;
            }
        }
        if (exit == 0 && !all) exit = 1;
        return exit;
    }

    sealed class InputCase {
        internal string Name;
        internal string Input;
        internal string Expected;   // null means the command must return null
        internal Func<TextDocument, int, int, CommandResult> Command;
        internal bool RequireNoEdits;
    }

    static void Add(List<InputCase> cases, string name, string input, string expected,
        Func<TextDocument, int, int, CommandResult> command) {
        InputCase item = new InputCase();
        item.Name = name;
        item.Input = input;
        item.Expected = expected;
        item.Command = command;
        cases.Add(item);
    }

    static void AddNoEdits(List<InputCase> cases, string name, string input, string expected,
        Func<TextDocument, int, int, CommandResult> command) {
        InputCase item = new InputCase();
        item.Name = name;
        item.Input = input;
        item.Expected = expected;
        item.Command = command;
        item.RequireNoEdits = true;
        cases.Add(item);
    }

    static Func<TextDocument, int, int, CommandResult> EnterKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.Enter(document, start, length);
        };
    }

    // The host's Delete / Backspace arm that joins a line into the ordered item above it (LiveMarkdownCommands.SourceDelete,
    // SourceBackspace): the line break goes and the items after it keep counting. Null leaves the key to the editor's own delete.
    static Func<TextDocument, int, int, CommandResult> JoinOrderedKey(bool back) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.JoinOrdered(document, start, back, true);
        };
    }

    static Func<TextDocument, int, int, CommandResult> TabKey(bool shift) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.Tab(document, start, length, shift);
        };
    }

    // Tab whose answer must be the swallowed one (no move for the live host to normalise): any
    // other answer reads as null, which fails a case that expects a result.
    static Func<TextDocument, int, int, CommandResult> SwallowedTabKey(bool shift) {
        return delegate(TextDocument document, int start, int length) {
            bool swallowed;
            CommandResult result = MarkdownStructuralInput.Tab(document, start, length, shift, out swallowed);
            return swallowed ? result : null;
        };
    }

    static Func<TextDocument, int, int, CommandResult> BackspaceKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.Backspace(document, start);
        };
    }

    static Func<TextDocument, int, int, CommandResult> BasicFenceBackspaceKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.Backspace(document, start, true);
        };
    }

    // The host's Delete planner, with Basic-view fence handling enabled on a detached document.
    static Func<TextDocument, int, int, CommandResult> FenceDeleteKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.DeleteFenceForward(document, start, true);
        };
    }

    // `count` one-letter lines, each with its line break: filler that puts a block far down a
    // long document (the pair read must not stop at a 400-line bound).
    static string Rows(int count) {
        StringBuilder builder = new StringBuilder();
        for (int i = 0; i < count; i++) builder.Append("x\n");
        return builder.ToString();
    }

    // The editor's own Delete/Backspace/Cut over a selection (MarkdownLivePreview.
    // FenceSelectionDelete): the selected text and both fence lines of every block it touches.
    static Func<TextDocument, int, int, CommandResult> FenceSelectionKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
        };
    }

    static Func<TextDocument, int, int, CommandResult> OutdentTableKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownTableCommands.OutdentTable(document, start, length);
        };
    }

    static Func<TextDocument, int, int, CommandResult> IndentTableKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownTableCommands.IndentTable(document, start, length);
        };
    }

    static Func<TextDocument, int, int, CommandResult> AutoFormatKey() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownStructuralInput.AutoFormatListMarker(document, start, length);
        };
    }

    // Undo of one result must restore the exact input. The command's edits are applied in list
    // order (descending), so the text each one removed is captured from the untouched document;
    // undoing then walks ascending, where every offset left of the edit already holds its original
    // text again.
    static bool UndoRestores(string input, CommandResult result, out string detail) {
        TextDocument document = new TextDocument(input);
        List<string> removed = new List<string>();
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            removed.Insert(0, document.GetText(edit.Offset, edit.Length));
            document.Replace(edit.Offset, edit.Length, edit.Text);
        }
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[result.Edits.Count - 1 - i];
            document.Replace(edit.Offset, edit.Text.Length, removed[i]);
        }
        if (document.Text != input) {
            detail = "undo expected=\"" + Escape(input) + "\" actual=\"" + Escape(document.Text) + "\"";
            return false;
        }
        detail = null;
        return true;
    }

    static void ParseMarked(string marked, out string text, out int selectionStart, out int selectionLength) {
        int caret = marked.IndexOf('‸');
        if (caret >= 0) {
            text = marked.Remove(caret, 1);
            selectionStart = caret;
            selectionLength = 0;
            return;
        }
        int open = marked.IndexOf('«');
        if (open >= 0) {
            int close = marked.IndexOf('»', open + 1);
            if (close < 0) throw new InvalidOperationException("unclosed selection marker");
            text = marked.Substring(0, open) + marked.Substring(open + 1, close - open - 1) + marked.Substring(close + 1);
            selectionStart = open;
            selectionLength = close - open - 1;
            return;
        }
        text = marked;
        selectionStart = 0;
        selectionLength = 0;
    }

    static bool RunCase(InputCase test, out string detail) {
        string input;
        int inputStart, inputLength;
        ParseMarked(test.Input, out input, out inputStart, out inputLength);
        if (test.Expected == null) {
            CommandResult nil = test.Command(new TextDocument(input), inputStart, inputLength);
            detail = nil == null ? null : "expected null, got " + nil.Edits.Count.ToString(CultureInfo.InvariantCulture) + " edit(s)";
            return nil == null;
        }

        string expected;
        int expectedStart, expectedLength;
        ParseMarked(test.Expected, out expected, out expectedStart, out expectedLength);
        CommandResult result = test.Command(new TextDocument(input), inputStart, inputLength);
        if (result == null) {
            detail = "command returned null";
            return false;
        }
        if (test.RequireNoEdits && result.Edits.Count != 0) {
            detail = "expected no edits, got " + result.Edits.Count.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        string invalid = ValidateEdits(input.Length, result);
        if (invalid != null) {
            detail = invalid;
            return false;
        }
        TextDocument edited = new TextDocument(input);
        ApplyEdits(edited, result);
        string actual = edited.Text;
        if (actual != expected) {
            detail = "text expected=\"" + Escape(expected) + "\" actual=\"" + Escape(actual) + "\"";
            return false;
        }
        if (result.SelectionStart != expectedStart || result.SelectionLength != expectedLength) {
            detail = "selection expected=" + expectedStart.ToString(CultureInfo.InvariantCulture)
                + "+" + expectedLength.ToString(CultureInfo.InvariantCulture)
                + " actual=" + result.SelectionStart.ToString(CultureInfo.InvariantCulture)
                + "+" + result.SelectionLength.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        detail = null;
        return true;
    }

    static void ApplyEdits(TextDocument document, CommandResult result) {
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            document.Replace(edit.Offset, edit.Length, edit.Text);
        }
    }

    static string ValidateEdits(int textLength, CommandResult result) {
        int limit = int.MaxValue;
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            if (edit.Offset < 0 || edit.Length < 0 || edit.Offset + edit.Length > textLength)
                return "edit out of range offset=" + edit.Offset + " length=" + edit.Length;
            if (edit.Offset + edit.Length > limit)
                return "edits overlap or are not sorted descending at index " + i;
            limit = edit.Offset;
        }
        return null;
    }

    static string Escape(string text) {
        return text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }

    static string ApplyEditsForTest(TextDocument doc, CommandResult res) {
        if (res != null && res.Edits != null) ApplyEdits(doc, res);
        return doc.Text;
    }

    static bool Run271Fix2AndFix3Checks(out string detail) {
        detail = null;
        // Fix 2a: fence containing --- inside pasted list does not break list numbering
        {
            var doc = new TextDocument("1. ");
            var res = MainWindow.PlanContainerPaste(doc, null, 3, 0, "1. a\n   ```\n---\n   ```\n2. b", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. a\n   ```\n---\n   ```\n2. b";
            if (got != want) { detail = "fix2a got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2b (advisor Input A): RenumberAfterPaste skips fenced fake list item
        {
            var doc = new TextDocument("1. \n2. b");
            var res = MainWindow.PlanContainerPaste(doc, null, 3, 0, "1. x\n   ```\n7. fake\n   ```", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. x\n   ```\n7. fake\n   ```\n2. b";
            if (got != want) { detail = "fix2b got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2c (advisor Input B): NumberInsertedListRun skips fenced fake list item and renumbers following anchor
        {
            var doc = new TextDocument("1. a\n2. b");
            var res = MainWindow.PlanContainerPaste(doc, null, 5, 0, "1. x\n   ```\n1. fake\n   ```\n", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. a\n2. x\n   ```\n1. fake\n   ```\n3. b";
            if (got != want) { detail = "fix2c got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2d: unclosed fence in paste does not renumber following items (PlacementKeepsShape guards container paste, and RenumberAfterPaste also refuses)
        {
            var doc = new TextDocument("1. \n2. b");
            var res = new CommandResult { SelectionStart = 20 };
            res.Add(0, 3, "1. x\n   ```\n7. fake");
            MarkdownStructuralInput.RenumberAfterPaste(doc, res, "1. ");
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. x\n   ```\n7. fake\n2. b";
            if (got != want) { detail = "fix2d got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2e: ContinuePastedLines keeps fenced --- and fake list items verbatim
        {
            string got = MainWindow.ContinuePastedLines("a\n   ```\n---\n1. fake\n   ```\nb", "1. ", "\n", false, 2);
            const string want = "a\n   ```\n---\n1. fake\n   ```\n2. b";
            if (got != want) { detail = "fix2e got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2f: symmetric ChildShiftCrosses prevents positive delta from pushing 3-space fence to 4 spaces
        {
            if (!MarkdownStructuralInput.ChildShiftCrosses("   ```", 0, 3, 1)) {
                detail = "fix2f ChildShiftCrosses(+1) returned false for 3-space fence";
                return false;
            }
            var doc = new TextDocument("10. ");
            var res = MainWindow.PlanContainerPaste(doc, null, 4, 0, "9. a\n   ```\ncode\n   ```", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "10. a\n   ```\ncode\n   ```";
            if (got != want) { detail = "fix2f paste got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2g: StartsShallowBlock does not false-positive on inline HTML, autolinks, non-math $$, or +delta [TOC]
        {
            string[] allowPos = new string[] { "   <ins>t</ins>", "   <u>t</u>", "   <kbd>Ctrl</kbd>", "   <https://example.com>", "   < 10", "   $$100", "   [TOC]" };
            for (int k = 0; k < allowPos.Length; k++) {
                if (MarkdownStructuralInput.ChildShiftCrosses(allowPos[k], 0, 3, 1)) {
                    detail = "fix2g false positive on [" + allowPos[k] + "]";
                    return false;
                }
            }
            string[] blockPos = new string[] { "   <div>", "   </details>", "   <h2>t</h2>", "   <table>", "   $$", "   $$x$$" };
            for (int k = 0; k < blockPos.Length; k++) {
                if (!MarkdownStructuralInput.ChildShiftCrosses(blockPos[k], 0, 3, 1)) {
                    detail = "fix2g missed shallow block [" + blockPos[k] + "]";
                    return false;
                }
            }
            if (!MarkdownStructuralInput.ChildShiftCrosses("    <div>", 0, 4, -1) ||
                !MarkdownStructuralInput.ChildShiftCrosses("    [TOC]", 0, 4, -1)) {
                detail = "fix2g missed negative crossing for <div> or [TOC]";
                return false;
            }
        }
        // Fix 2h: 9.->10. shifts inline HTML, autolink, sublist, and [TOC] children to 4 spaces
        {
            var doc = new TextDocument("8. eighth\n9. ninth\n   1. sub\n   <ins>note</ins>\n   <https://example.com>\n   [TOC]\n10. tenth");
            var res = MarkdownStructuralInput.Enter(doc, 9, 0);
            string got = ApplyEditsForTest(doc, res);
            const string want = "8. eighth\n9. \n10. ninth\n    1. sub\n    <ins>note</ins>\n    <https://example.com>\n    [TOC]\n11. tenth";
            if (got != want) { detail = "fix2h got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
            var checkDoc = new TextDocument(got);
            var tocBlock = MarkdownLivePreview.BlockAt(checkDoc, checkDoc.GetLineByNumber(7));
            if (tocBlock.IsToc) { detail = "fix2h [TOC] became live TOC"; return false; }
        }
        // Fix 2i: 9.->10. shifts intro paragraph before 3-space fence to 4 spaces while keeping fence at 3 spaces and list alive
        {
            var doc = new TextDocument("8. eighth\n9. ninth\n   intro\n   ```js\n   code\n   ```\n10. tenth");
            var res = MarkdownStructuralInput.Enter(doc, 9, 0);
            string got = ApplyEditsForTest(doc, res);
            const string want = "8. eighth\n9. \n10. ninth\n    intro\n   ```js\n   code\n   ```\n10. tenth";
            if (got != want) { detail = "fix2i enter got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
            var checkDoc = new TextDocument(got);
            var nextBlock = MarkdownLivePreview.BlockAt(checkDoc, checkDoc.GetLineByNumber(8));
            if (nextBlock.After.List == null || nextBlock.After.List.Number != 11) {
                detail = "fix2i list broken after fence";
                return false;
            }
            var pasteDoc = new TextDocument("10. ");
            var pasteRes = MainWindow.PlanContainerPaste(pasteDoc, null, 4, 0, "1. a\n   intro\n   ```js\n   code\n   ```\n2. b", "\n", false, true, false);
            string pasteGot = ApplyEditsForTest(pasteDoc, pasteRes);
            const string pasteWant = "10. a\n    intro\n   ```js\n   code\n   ```\n11. b";
            if (pasteGot != pasteWant) { detail = "fix2i paste got=[" + Escape(pasteGot) + "] want=[" + Escape(pasteWant) + "]"; return false; }
        }
        // Fix 3a: ScanListRun recognizes indented continuation after Tab indent
        {
            var doc = new TextDocument("1. p\n2. q\n      cont\n   1. r");
            var res = MarkdownStructuralInput.Tab(doc, 6, 0, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. p\n   1. q\n      cont\n   2. r";
            if (got != want) { detail = "fix3a got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 3b (advisor Shift+Tab): unmoved sibling seeds runLevel while moved item keeps its continuation
        {
            var doc = new TextDocument("- a\n  1. b\n1. x\n  1. y\n     cont\n1. z");
            int start = doc.GetLineByNumber(2).Offset;
            int end = doc.GetLineByNumber(4).EndOffset;
            var res = MarkdownStructuralInput.Tab(doc, start, end - start, true);
            string got = ApplyEditsForTest(doc, res);
            const string want = "- a\n1. b\n2. x\n3. y\n     cont\n4. z";
            if (got != want) { detail = "fix3b got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 3c (negative): insufficient indent non-continuation does not merge list runs
        {
            var doc = new TextDocument("1. p\n2. q\n   plain3\n   1. r");
            var res = MarkdownStructuralInput.Tab(doc, 6, 0, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. p\n   1. q\n   plain3\n   1. r";
            if (got != want) { detail = "fix3c got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 3d (negative): plain paragraph separates ordered list runs
        {
            var doc = new TextDocument("1. a\npara\n1. x");
            var res = MarkdownStructuralInput.Enter(doc, 4, 0);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. a\n2. \npara\n1. x";
            if (got != want) { detail = "fix3d got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 2j (A1): 3-space fence opener inside 1.->10. paste keeps downstream renumbering; col-0 fence or 3-space outro still stops it
        {
            var doc = new TextDocument("10. \n11. eleven");
            var res = MainWindow.PlanContainerPaste(doc, null, 4, 0, "1. first\n2. second\n   ```\n   code\n   ```", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "10. first\n11. second\n   ```\n   code\n   ```\n12. eleven";
            if (got != want) { detail = "fix2j caret got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }

            var lineStartDoc = new TextDocument("9. nine\n10. ten");
            int lineStart = lineStartDoc.GetLineByNumber(2).Offset;
            var lineStartRes = MainWindow.PlanContainerPaste(lineStartDoc, null, lineStart, 0, "1. inserted\n   ```\n   code\n   ```\n", "\n", false, true, false);
            string lineStartGot = ApplyEditsForTest(lineStartDoc, lineStartRes);
            const string lineStartWant = "9. nine\n10. inserted\n   ```\n   code\n   ```\n11. ten";
            if (lineStartGot != lineStartWant) { detail = "fix2j lineStart got=[" + Escape(lineStartGot) + "] want=[" + Escape(lineStartWant) + "]"; return false; }

            var col0Doc = new TextDocument("10. \n11. eleven");
            var col0Res = MainWindow.PlanContainerPaste(col0Doc, null, 4, 0, "1. first\n2. second\n```\ncode\n```", "\n", false, true, false);
            string col0Got = ApplyEditsForTest(col0Doc, col0Res);
            const string col0Want = "10. first\n11. second\n```\ncode\n```\n11. eleven";
            if (col0Got != col0Want) { detail = "fix2j col0 got=[" + Escape(col0Got) + "] want=[" + Escape(col0Want) + "]"; return false; }

            var outroDoc = new TextDocument("10. \n11. eleven");
            var outroRes = MainWindow.PlanContainerPaste(outroDoc, null, 4, 0, "1. first\n2. second\n   ```\n   code\n   ```\n   outro", "\n", false, true, false);
            string outroGot = ApplyEditsForTest(outroDoc, outroRes);
            const string outroWant = "10. first\n11. second\n   ```\n   code\n   ```\n    outro\n12. eleven";
            if (outroGot != outroWant) { detail = "fix2j outro got=[" + Escape(outroGot) + "] want=[" + Escape(outroWant) + "]"; return false; }
        }
        // Fix 2k (A1 non-Tab delta>0 break + owned $$ / <table> vs one-line $$x$$)
        {
            var enterDoc = new TextDocument("8. eight\n9. nine\n   # heading\n10. ten");
            var enterRes = MarkdownStructuralInput.Enter(enterDoc, 8, 0);
            string enterGot = ApplyEditsForTest(enterDoc, enterRes);
            const string enterWant = "8. eight\n9. \n10. nine\n   # heading\n10. ten";
            if (enterGot != enterWant) { detail = "fix2k enter got=[" + Escape(enterGot) + "] want=[" + Escape(enterWant) + "]"; return false; }

            var caretDoc = new TextDocument("10. \n11. eleven");
            var caretRes = MainWindow.PlanContainerPaste(caretDoc, null, 4, 0, "1. a\n   # heading\n2. b", "\n", false, true, false);
            string caretGot = ApplyEditsForTest(caretDoc, caretRes);
            const string caretWant = "10. a\n   # heading\n2. b\n3. eleven";
            if (caretGot != caretWant) { detail = "fix2k caret got=[" + Escape(caretGot) + "] want=[" + Escape(caretWant) + "]"; return false; }

            var lsDoc = new TextDocument("9. nine\n10. ten");
            var lsRes = MainWindow.PlanContainerPaste(lsDoc, null, lsDoc.GetLineByNumber(2).Offset, 0, "1. a\n   # heading\n2. b\n", "\n", false, true, false);
            string lsGot = ApplyEditsForTest(lsDoc, lsRes);
            const string lsWant = "9. nine\n10. a\n   # heading\n2. b\n3. ten";
            if (lsGot != lsWant) { detail = "fix2k lineStart got=[" + Escape(lsGot) + "] want=[" + Escape(lsWant) + "]"; return false; }

            var mathDoc = new TextDocument("10. ");
            var mathRes = MainWindow.PlanContainerPaste(mathDoc, null, 4, 0, "1. x\n   $$\n   y\n   $$\n2. z", "\n", false, true, false);
            string mathGot = ApplyEditsForTest(mathDoc, mathRes);
            const string mathWant = "10. x\n   $$\n   y\n   $$\n11. z";
            if (mathGot != mathWant) { detail = "fix2k math got=[" + Escape(mathGot) + "] want=[" + Escape(mathWant) + "]"; return false; }

            var tblDoc = new TextDocument("10. ");
            var tblRes = MainWindow.PlanContainerPaste(tblDoc, null, 4, 0, "1. x\n   <table>\n   <tr><td>y</td></tr>\n   </table>\n2. z", "\n", false, true, false);
            string tblGot = ApplyEditsForTest(tblDoc, tblRes);
            const string tblWant = "10. x\n   <table>\n   <tr><td>y</td></tr>\n   </table>\n11. z";
            if (tblGot != tblWant) { detail = "fix2k table got=[" + Escape(tblGot) + "] want=[" + Escape(tblWant) + "]"; return false; }

            var oneMathDoc = new TextDocument("10. ");
            var oneMathRes = MainWindow.PlanContainerPaste(oneMathDoc, null, 4, 0, "1. x\n   $$y$$\n2. z", "\n", false, true, false);
            string oneMathGot = ApplyEditsForTest(oneMathDoc, oneMathRes);
            const string oneMathWant = "10. x\n   $$y$$\n2. z";
            if (oneMathGot != oneMathWant) { detail = "fix2k oneLineMath got=[" + Escape(oneMathGot) + "] want=[" + Escape(oneMathWant) + "]"; return false; }
        }
        // Fix 2l (A2 quoted fence and setext === shift cleanly on delta>0)
        {
            var qFenceDoc = new TextDocument("> 8. eight\n> 9. nine\n>    ```\n>    code\n>    ```\n> 10. ten");
            var qFenceRes = MarkdownStructuralInput.Enter(qFenceDoc, 10, 0);
            string qFenceGot = ApplyEditsForTest(qFenceDoc, qFenceRes);
            const string qFenceWant = "> 8. eight\n> 9. \n> 10. nine\n>     ```\n>     code\n>     ```\n> 11. ten";
            if (qFenceGot != qFenceWant) { detail = "fix2l qFence got=[" + Escape(qFenceGot) + "] want=[" + Escape(qFenceWant) + "]"; return false; }

            var qSetextDoc = new TextDocument("> 8. eight\n> 9. nine\n>    ===\n> 10. ten");
            var qSetextRes = MarkdownStructuralInput.Enter(qSetextDoc, 10, 0);
            string qSetextGot = ApplyEditsForTest(qSetextDoc, qSetextRes);
            const string qSetextWant = "> 8. eight\n> 9. \n> 10. nine\n>     ===\n> 11. ten";
            if (qSetextGot != qSetextWant) { detail = "fix2l qSetext got=[" + Escape(qSetextGot) + "] want=[" + Escape(qSetextWant) + "]"; return false; }
        }
        // Fix 2m (A3 1-2 space owned fence opener keeps NumberInsertedListRun and PlanListBlockAtCaret aligned with RenumberAfterPaste)
        {
            var lsDoc = new TextDocument("1. one\n2. two\n3. three\n4. four\n5. five");
            var lsRes = MainWindow.PlanContainerPaste(lsDoc, null, lsDoc.GetLineByNumber(5).Offset, 0, "1. inserted\n  ```\n  code\n  ```\n", "\n", false, true, false);
            string lsGot = ApplyEditsForTest(lsDoc, lsRes);
            const string lsWant = "1. one\n2. two\n3. three\n4. four\n5. inserted\n  ```\n  code\n  ```\n6. five";
            if (lsGot != lsWant) { detail = "fix2m lineStart got=[" + Escape(lsGot) + "] want=[" + Escape(lsWant) + "]"; return false; }

            var caretDoc = new TextDocument("5. \n6. six");
            var caretRes = MainWindow.PlanContainerPaste(caretDoc, null, 3, 0, "1. a\n2. b\n  ```\n  code\n  ```", "\n", false, true, false);
            string caretGot = ApplyEditsForTest(caretDoc, caretRes);
            const string caretWant = "5. a\n6. b\n  ```\n  code\n  ```\n7. six";
            if (caretGot != caretWant) { detail = "fix2m caret got=[" + Escape(caretGot) + "] want=[" + Escape(caretWant) + "]"; return false; }
        }
        // Fix 2n (R4 A1): closed owned $$ and <table> preserve childDelta for post-block children, handle col-0 body lines, and reject unclosed $$
        {
            var mDoc = new TextDocument("10. ");
            var mRes = MainWindow.PlanContainerPaste(mDoc, null, 4, 0, "1. first\n   $$\n   x^2\n   $$\n   child para\n2. second", "\n", false, true, false);
            string mGot = ApplyEditsForTest(mDoc, mRes);
            const string mWant = "10. first\n   $$\n   x^2\n   $$\n    child para\n11. second";
            if (mGot != mWant) { detail = "fix2n math-child got=[" + Escape(mGot) + "] want=[" + Escape(mWant) + "]"; return false; }

            var tDoc = new TextDocument("10. ");
            var tRes = MainWindow.PlanContainerPaste(tDoc, null, 4, 0, "1. first\n   <table><tr><td>a</td></tr></table>\n   child para\n2. second", "\n", false, true, false);
            string tGot = ApplyEditsForTest(tDoc, tRes);
            const string tWant = "10. first\n   <table><tr><td>a</td></tr></table>\n    child para\n11. second";
            if (tGot != tWant) { detail = "fix2n table1-child got=[" + Escape(tGot) + "] want=[" + Escape(tWant) + "]"; return false; }

            var lsDoc = new TextDocument("9. prev\n10. existing");
            var lsRes = MainWindow.PlanContainerPaste(lsDoc, null, lsDoc.GetLineByNumber(2).Offset, 0, "1. first\n   $$\n   x^2\n   $$\n   child para\n2. second\n", "\n", false, true, false);
            string lsGot = ApplyEditsForTest(lsDoc, lsRes);
            const string lsWant = "9. prev\n10. first\n   $$\n   x^2\n   $$\n    child para\n11. second\n12. existing";
            if (lsGot != lsWant) { detail = "fix2n lineStart-math got=[" + Escape(lsGot) + "] want=[" + Escape(lsWant) + "]"; return false; }

            var uncDoc = new TextDocument("10. ");
            var uncRes = MainWindow.PlanContainerPaste(uncDoc, null, 4, 0, "1. first\n   $$\n   plain text\n2. second", "\n", false, true, false);
            string uncGot = ApplyEditsForTest(uncDoc, uncRes);
            const string uncWant = "10. first\n   $$\n   plain text\n2. second";
            if (uncGot != uncWant) { detail = "fix2n unclosed-math got=[" + Escape(uncGot) + "] want=[" + Escape(uncWant) + "]"; return false; }

            var bodyDoc = new TextDocument("9. prev\n10. existing");
            var bodyRes = MainWindow.PlanContainerPaste(bodyDoc, null, bodyDoc.GetLineByNumber(2).Offset, 0, "1. first\n   $$\nx^2\n   $$\n", "\n", false, true, false);
            string bodyGot = ApplyEditsForTest(bodyDoc, bodyRes);
            const string bodyWant = "9. prev\n10. first\n   $$\nx^2\n   $$\n11. existing";
            if (bodyGot != bodyWant) { detail = "fix2n col0-math-body got=[" + Escape(bodyGot) + "] want=[" + Escape(bodyWant) + "]"; return false; }

            var tblBodyDoc = new TextDocument("10. ");
            var tblBodyRes = MainWindow.PlanContainerPaste(tblBodyDoc, null, 4, 0, "1. first\n   <table>\n<tr><td>a</td></tr>\n</table>\n2. second", "\n", false, true, false);
            string tblBodyGot = ApplyEditsForTest(tblBodyDoc, tblBodyRes);
            const string tblBodyWant = "10. first\n   <table>\n<tr><td>a</td></tr>\n</table>\n11. second";
            if (tblBodyGot != tblBodyWant) { detail = "fix2n col0-table-body got=[" + Escape(tblBodyGot) + "] want=[" + Escape(tblBodyWant) + "]"; return false; }
        }
        // Fix 2o (R4 A2 + advisor): ContinuePastedLines owned fence in 2-digit/indented lists, hasSuffix math closer exclusion, aligned tight table
        {
            string ordGot = MainWindow.ContinuePastedLines(" more\n   ```\nx = 1\n   ```\nnext", "11. ", "\n", false, 11, 4);
            const string ordWant = " more\n   ```\nx = 1\n   ```\n11. next";
            if (ordGot != ordWant) { detail = "fix2o ord10 got=[" + Escape(ordGot) + "] want=[" + Escape(ordWant) + "]"; return false; }

            string indGot = MainWindow.ContinuePastedLines(" more\n   ```\nx = 1\n   ```\nnext", "  - ", "\n", false, 0, 4);
            const string indWant = " more\n   ```\nx = 1\n   ```\n  - next";
            if (indGot != indWant) { detail = "fix2o indBullet got=[" + Escape(indGot) + "] want=[" + Escape(indWant) + "]"; return false; }

            string sufGot = MainWindow.ContinuePastedLines("x\n $$\ny\n $$", "- ", "\n", true, 0, 2);
            const string sufWant = "x\n-  $$\n- y\n-  $$";
            if (sufGot != sufWant) { detail = "fix2o hasSuffix-math got=[" + Escape(sufGot) + "] want=[" + Escape(sufWant) + "]"; return false; }

            string tblGot = MainWindow.ContinuePastedLines("x\n<table>\n<tr><td>a</td></tr>\n</table>\ny", "- ", "\n", false, 0, 2);
            const string tblWant = "x\n<table>\n<tr><td>a</td></tr>\n</table>\n- y";
            if (tblGot != tblWant) { detail = "fix2o aligned-table got=[" + Escape(tblGot) + "] want=[" + Escape(tblWant) + "]"; return false; }
        }
        // Fix 2p (R4 A3 + R5 Opus A1 + advisor): PlanListBlockAtCaret rebases verbatim indent and clamps closers <= 3 spaces
        {
            var deepDoc = new TextDocument("  1. ");
            var deepRes = MainWindow.PlanContainerPaste(deepDoc, null, 5, 0, "1. first\n ```\nlet x = 1;\n  ```\n2. second", "\n", false, true, false);
            string deepGot = ApplyEditsForTest(deepDoc, deepRes);
            const string deepWant = "  1. first\n   ```\n  let x = 1;\n   ```\n  2. second";
            if (deepGot != deepWant) { detail = "fix2p deep-head got=[" + Escape(deepGot) + "] want=[" + Escape(deepWant) + "]"; return false; }

            var opusDoc = new TextDocument("  - ");
            var opusRes = MainWindow.PlanContainerPaste(opusDoc, null, 4, 0, "- step\n```bash\nif x; then\n  echo\nfi\n```", "\n", false, true, false);
            string opusGot = ApplyEditsForTest(opusDoc, opusRes);
            const string opusWant = "  - step\n  ```bash\n  if x; then\n    echo\n  fi\n  ```";
            if (opusGot != opusWant) { detail = "fix2p opus-a1 got=[" + Escape(opusGot) + "] want=[" + Escape(opusWant) + "]"; return false; }

            var shalDoc = new TextDocument("1. ");
            var shalRes = MainWindow.PlanContainerPaste(shalDoc, null, 3, 0, "  1. a\n     ```\n     x\n     ```\n  2. b", "\n", false, true, false);
            string shalGot = ApplyEditsForTest(shalDoc, shalRes);
            const string shalWant = "1. a\n   ```\n   x\n   ```\n2. b";
            if (shalGot != shalWant) { detail = "fix2p shallow-fence got=[" + Escape(shalGot) + "] want=[" + Escape(shalWant) + "]"; return false; }

            var shalMathDoc = new TextDocument("10. ");
            var shalMathRes = MainWindow.PlanContainerPaste(shalMathDoc, null, 4, 0, "  1. first\n     $$\n     x^2\n     $$\n     child para\n  2. second", "\n", false, true, false);
            string shalMathGot = ApplyEditsForTest(shalMathDoc, shalMathRes);
            const string shalMathWant = "10. first\n   $$\n   x^2\n   $$\n    child para\n11. second";
            if (shalMathGot != shalMathWant) { detail = "fix2p shallow-math got=[" + Escape(shalMathGot) + "] want=[" + Escape(shalMathWant) + "]"; return false; }
        }
        // Fix 2q (advisor R2): list-absorbed quote line before owned fence or math keeps Quote=0
        {
            string contGot = MainWindow.ContinuePastedLines("a\n   > note\n   ```\ncode\n   ```\nb", "1. ", "\n", false, 2, 3);
            const string contWant = "a\n   > note\n   ```\ncode\n   ```\n2. b";
            if (contGot != contWant) { detail = "fix2q continue got=[" + Escape(contGot) + "] want=[" + Escape(contWant) + "]"; return false; }

            var renDoc = new TextDocument("1. \n2. b");
            var renRes = MainWindow.PlanContainerPaste(renDoc, null, 3, 0, "1. x\n2. y\n   > note\n   ```\n   code\n   ```", "\n", false, true, false);
            string renGot = ApplyEditsForTest(renDoc, renRes);
            const string renWant = "1. x\n2. y\n   > note\n   ```\n   code\n   ```\n3. b";
            if (renGot != renWant) { detail = "fix2q renumber got=[" + Escape(renGot) + "] want=[" + Escape(renWant) + "]"; return false; }

            var caretDoc = new TextDocument("10. ");
            var caretRes = MainWindow.PlanContainerPaste(caretDoc, null, 4, 0, "9. a\n   > q\n   $$\n   x\n   $$\n10. b", "\n", false, true, false);
            string caretGot = ApplyEditsForTest(caretDoc, caretRes);
            const string caretWant = "10. a\n    > q\n   $$\n   x\n   $$\n11. b";
            if (caretGot != caretWant) { detail = "fix2q caret-math got=[" + Escape(caretGot) + "] want=[" + Escape(caretWant) + "]"; return false; }
        }
        // Fix 2r: math block opened in paste and closed in document below anchor aborts renumbering
        {
            var doc = new TextDocument("9. prev\n10. existing\n$$");
            var res = new CommandResult { SelectionStart = doc.GetLineByNumber(2).Offset + 23 };
            res.Add(doc.GetLineByNumber(2).Offset, 0, "1. first\n   $$\n7. fake\n");
            MarkdownStructuralInput.RenumberAfterPaste(doc, res, "10. ", -1, -1, true);
            string got = ApplyEditsForTest(doc, res);
            const string want = "9. prev\n1. first\n   $$\n7. fake\n10. existing\n$$";
            if (got != want) { detail = "fix2r afterLines-math-includeAnchor got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }

            var doc2 = new TextDocument("1. \n2. b\n$$");
            var res2 = new CommandResult { SelectionStart = 22 };
            res2.Add(0, 3, "1. first\n   $$\n7. fake");
            MarkdownStructuralInput.RenumberAfterPaste(doc2, res2, "1. ");
            string got2 = ApplyEditsForTest(doc2, res2);
            const string want2 = "1. first\n   $$\n7. fake\n2. b\n$$";
            if (got2 != want2) { detail = "fix2r afterLines-math-midline got=[" + Escape(got2) + "] want=[" + Escape(want2) + "]"; return false; }

            var doc3 = new TextDocument("9. prev\n10. existing\n$$");
            var res3 = MainWindow.PlanContainerPaste(doc3, null, doc3.GetLineByNumber(2).Offset, 0, "1. first\n   $$\n7. fake\n", "\n", false, true, false);
            string got3 = ApplyEditsForTest(doc3, res3);
            const string want3 = "9. prev\n10. first\n   $$\n7. fake\n\n8. existing\n$$";
            if (got3 != want3) { detail = "fix2r placement-separates-math got=[" + Escape(got3) + "] want=[" + Escape(want3) + "]"; return false; }
        }
        // Fix 2s (R5 Neon A1): nested list + outer absorbed quote + verbatim block preserves outer list ownership
        {
            var docMath = new TextDocument("1. first\n2. second");
            var resMath = MainWindow.PlanContainerPaste(docMath, null, docMath.GetLineByNumber(2).Offset, 0,
                "1. outer\n   - inner\n   > quote\n   $$\n9. fake\n   $$\n", "\n", false, true, false);
            string gotMath = ApplyEditsForTest(docMath, resMath);
            const string wantMath = "1. first\n2. outer\n   - inner\n   > quote\n   $$\n9. fake\n   $$\n3. second";
            if (gotMath != wantMath) { detail = "fix2s nested-quote-math got=[" + Escape(gotMath) + "] want=[" + Escape(wantMath) + "]"; return false; }

            var docFence = new TextDocument("1. first\n2. second");
            var resFence = MainWindow.PlanContainerPaste(docFence, null, docFence.GetLineByNumber(2).Offset, 0,
                "1. outer\n   - inner\n   outer text\n   > quote\n   ```\n   code\n   ```\n", "\n", false, true, false);
            string gotFence = ApplyEditsForTest(docFence, resFence);
            const string wantFence = "1. first\n2. outer\n   - inner\n   outer text\n   > quote\n   ```\n   code\n   ```\n3. second";
            if (gotFence != wantFence) { detail = "fix2s nested-quote-fence got=[" + Escape(gotFence) + "] want=[" + Escape(wantFence) + "]"; return false; }
        }
        // Fix 2t (R5 Neon A2 + advisor B1): ContinuePastedLines resumed list after --- owns verbatim, and dedented list updates listIndent
        {
            var doc = new TextDocument("1. first");
            var res = MainWindow.PlanContainerPaste(doc, null, 6, 0, "end\n---\n1. after rule\n   ```\n   code\n   ```\n", "\n", false, true, false);
            string got = ApplyEditsForTest(doc, res);
            const string want = "1. firend\n---\n1. after rule\n   ```\n   code\n   ```\n2. st";
            if (got != want) { detail = "fix2t resumed-fence got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }

            var docUnowned = new TextDocument("1. first");
            var resUnowned = MainWindow.PlanContainerPaste(docUnowned, null, 6, 0, "end\n---\n1. after rule\n```\ncode\n```\n", "\n", false, true, false);
            string gotUnowned = ApplyEditsForTest(docUnowned, resUnowned);
            const string wantUnowned = "1. firend\n---\n1. after rule\n```\ncode\n```\n1. st";
            if (gotUnowned != wantUnowned) { detail = "fix2t resumed-col0-fence got=[" + Escape(gotUnowned) + "] want=[" + Escape(wantUnowned) + "]"; return false; }

            string dedentGot = MainWindow.ContinuePastedLines("x\n1. top\n  ```\n  code\n  ```", "  - ", "\n", false, 0, 4);
            const string dedentWant = "x\n1. top\n  ```\n  code\n  ```";
            if (dedentGot != dedentWant) { detail = "fix2t dedent-listIndent got=[" + Escape(dedentGot) + "] want=[" + Escape(dedentWant) + "]"; return false; }
        }
        // Fix 2u (R5 Neon A3): lazy blockquote continuation blocks $$ / <table> openers so following ordered list renumbers
        {
            var docTbl = new TextDocument("1. \n2. existing");
            var resTbl = MainWindow.PlanContainerPaste(docTbl, null, 3, 0, "1. first\n> quote\nlazy line\n<table>\n5. item\n   </table>", "\n", false, true, false);
            string gotTbl = ApplyEditsForTest(docTbl, resTbl);
            const string wantTbl = "1. first\n> quote\nlazy line\n<table>\n5. item\n   </table>\n6. existing";
            if (gotTbl != wantTbl) { detail = "fix2u lazy-quote-table got=[" + Escape(gotTbl) + "] want=[" + Escape(wantTbl) + "]"; return false; }

            var docMath = new TextDocument("1. \n2. existing");
            var resMath = MainWindow.PlanContainerPaste(docMath, null, 3, 0, "1. first\n> quote\nlazy line\n$$\n5. item\n   $$", "\n", false, true, false);
            string gotMath = ApplyEditsForTest(docMath, resMath);
            const string wantMath = "1. first\n> quote\nlazy line\n$$\n5. item\n   $$\n6. existing";
            if (gotMath != wantMath) { detail = "fix2u lazy-quote-math got=[" + Escape(gotMath) + "] want=[" + Escape(wantMath) + "]"; return false; }
        }
        // Fix 2v (R6 Neon A1/A2 + advisor ParseLimit): real line0 lead, oversized lead fallback, and listIndent restore after dedented list
        {
            var docRule = new TextDocument("- item");
            var resRule = MainWindow.PlanContainerPaste(docRule, null, 6, 0, "--\n<table>\n<tr><td>a</td></tr>\n</table>\nafter", "\n", false, true, false);
            string gotRule = ApplyEditsForTest(docRule, resRule);
            const string wantRule = "- item--\n<table>\n<tr><td>a</td></tr>\n</table>\n- after";
            if (gotRule != wantRule) { detail = "fix2v non-empty-rule-table got=[" + Escape(gotRule) + "] want=[" + Escape(wantRule) + "]"; return false; }

            string longLead = "- " + new string('a', 16400);
            var docLong = new TextDocument(longLead);
            var resLong = MainWindow.PlanContainerPaste(docLong, null, longLead.Length, 0, "x\n<table>\n<tr><td>a</td></tr>\n</table>\ny", "\n", false, true, false);
            string gotLong = ApplyEditsForTest(docLong, resLong);
            string wantLong = longLead + "x\n<table>\n<tr><td>a</td></tr>\n</table>\n- y";
            if (gotLong != wantLong) { detail = "fix2v oversized-lead-table got.len=" + gotLong.Length + " want.len=" + wantLong.Length; return false; }

            var docRestore = new TextDocument("  1. inner");
            var resRestore = MainWindow.PlanContainerPaste(docRestore, null, 10, 0, " a\n- outer\nnext\n  ```\n  code\n  ```\nafter", "\n", false, true, false);
            string gotRestore = ApplyEditsForTest(docRestore, resRestore);
            const string wantRestore = "  1. inner a\n- outer\n  2. next\n  ```\n  code\n  ```\nafter";
            if (gotRestore != wantRestore) { detail = "fix2v restore-listIndent-ordered got=[" + Escape(gotRestore) + "] want=[" + Escape(wantRestore) + "]"; return false; }

            string gotBullet = MainWindow.ContinuePastedLines("x\n1. top\ntext\n   ```\ncode\n   ```\nafter", "  - ", "\n", false, 0, 4);
            const string wantBullet = "x\n1. top\n  - text\n   ```\ncode\n   ```\n  - after";
            if (gotBullet != wantBullet) { detail = "fix2v restore-listIndent-bullet got=[" + Escape(gotBullet) + "] want=[" + Escape(wantBullet) + "]"; return false; }
        }
        // Fix 2w (R7 Neon A1/A2 + advisor R1/R2): post-renumber lookahead state, symmetric closer protection, math fallback, and <pre> closer cap
        {
            var docA1Caret = new TextDocument("1. ");
            var resA1Caret = MainWindow.PlanContainerPaste(docA1Caret, null, 3, 0, "10. item\n   <pre>\n   code\n   </pre>\n    # heading", "\n", false, true, false);
            string gotA1Caret = ApplyEditsForTest(docA1Caret, resA1Caret);
            const string wantA1Caret = "1. item\n   <pre>\n   code\n   </pre>\n    # heading";
            if (gotA1Caret != wantA1Caret) { detail = "fix2w a1-caret-pre got=[" + Escape(gotA1Caret) + "] want=[" + Escape(wantA1Caret) + "]"; return false; }

            var docA1Ins = new TextDocument("1. existing\n2. anchor");
            var resA1Ins = MainWindow.PlanContainerPaste(docA1Ins, null, docA1Ins.GetLineByNumber(2).Offset, 0, "10. item\n   <pre>\n   code\n   </pre>\n    # heading\n", "\n", false, true, false);
            string gotA1Ins = ApplyEditsForTest(docA1Ins, resA1Ins);
            const string wantA1Ins = "1. existing\n2. item\n   <pre>\n   code\n   </pre>\n    # heading\n3. anchor";
            if (gotA1Ins != wantA1Ins) { detail = "fix2w a1-inserted-pre got=[" + Escape(gotA1Ins) + "] want=[" + Escape(wantA1Ins) + "]"; return false; }

            var docTabFence = new TextDocument("1. ");
            var resTabFence = MainWindow.PlanContainerPaste(docTabFence, null, 3, 0, "\t1. Example\n   ```markdown\n    ```\n   ```\n\t2. Next", "\n", false, true, false);
            string gotTabFence = ApplyEditsForTest(docTabFence, resTabFence);
            const string wantTabFence = "1. Example\n   ```markdown\n    ```\n   ```\n2. Next";
            if (gotTabFence != wantTabFence) { detail = "fix2w a2-tab-fence got=[" + Escape(gotTabFence) + "] want=[" + Escape(wantTabFence) + "]"; return false; }

            var docSpFence = new TextDocument("1. ");
            var resSpFence = MainWindow.PlanContainerPaste(docSpFence, null, 3, 0, "  1. Example\n   ```markdown\n    ```\n   ```\n  2. Next", "\n", false, true, false);
            string gotSpFence = ApplyEditsForTest(docSpFence, resSpFence);
            const string wantSpFence = "1. Example\n ```markdown\n    ```\n ```\n2. Next";
            if (gotSpFence != wantSpFence) { detail = "fix2w a2-space-fence got=[" + Escape(gotSpFence) + "] want=[" + Escape(wantSpFence) + "]"; return false; }

            var docSpMath = new TextDocument("1. ");
            var resSpMath = MainWindow.PlanContainerPaste(docSpMath, null, 3, 0, "  1. Example\n   $$\n    $$\n   $$\n  2. Next", "\n", false, true, false);
            string gotSpMath = ApplyEditsForTest(docSpMath, resSpMath);
            const string wantSpMath = "1. Example\n $$\n    $$\n $$\n2. Next";
            if (gotSpMath != wantSpMath) { detail = "fix2w a2-space-math got=[" + Escape(gotSpMath) + "] want=[" + Escape(wantSpMath) + "]"; return false; }

            var docMathFb1 = new TextDocument("5. ");
            var resMathFb1 = MainWindow.PlanContainerPaste(docMathFb1, null, 3, 0, " 1. a\n   $$\n 2. fake\n    $$\n 3. b", "\n", false, true, false);
            string gotMathFb1 = ApplyEditsForTest(docMathFb1, resMathFb1);
            const string wantMathFb1 = "5. a\n  $$\n2. fake\n   $$\n6. b";
            if (gotMathFb1 != wantMathFb1) { detail = "fix2w adv-math-fb1 got=[" + Escape(gotMathFb1) + "] want=[" + Escape(wantMathFb1) + "]"; return false; }

            var docMathFb2 = new TextDocument("5. ");
            var resMathFb2 = MainWindow.PlanContainerPaste(docMathFb2, null, 3, 0, "    1. a\n   $$\n    9. x\n    $$\n    3. b", "\n", false, true, false);
            string gotMathFb2 = ApplyEditsForTest(docMathFb2, resMathFb2);
            const string wantMathFb2 = "5. a\n   $$\n9. x\n$$\n6. b";
            if (gotMathFb2 != wantMathFb2) { detail = "fix2w adv-math-fb2 got=[" + Escape(gotMathFb2) + "] want=[" + Escape(wantMathFb2) + "]"; return false; }

            var docPrePos = new TextDocument("   - ");
            var resPrePos = MainWindow.PlanContainerPaste(docPrePos, null, 5, 0, "- a\n<pre>\nx\n </pre>\n- b", "\n", false, true, false);
            string gotPrePos = ApplyEditsForTest(docPrePos, resPrePos);
            const string wantPrePos = "   - a\n   <pre>\n   x\n   </pre>\n   - b";
            if (gotPrePos != wantPrePos) { detail = "fix2w adv-pre-pos got=[" + Escape(gotPrePos) + "] want=[" + Escape(wantPrePos) + "]"; return false; }

            var docPreNeg = new TextDocument("1. ");
            var resPreNeg = MainWindow.PlanContainerPaste(docPreNeg, null, 3, 0, "  1. a\n   <pre>\n    </pre>\n   </pre>\n  2. b", "\n", false, true, false);
            string gotPreNeg = ApplyEditsForTest(docPreNeg, resPreNeg);
            const string wantPreNeg = "1. a\n <pre>\n    </pre>\n </pre>\n2. b";
            if (gotPreNeg != wantPreNeg) { detail = "fix2w adv-pre-neg got=[" + Escape(gotPreNeg) + "] want=[" + Escape(wantPreNeg) + "]"; return false; }
        }
        // Fix 3e (A2-1): Shift+Tab digit growth shifts adopted 3-space continuation to 4 spaces and renumbers sibling
        {
            var doc1 = new TextDocument("10. ten\n  1. inner\n   cont\n1. separate");
            var res1 = MarkdownStructuralInput.Tab(doc1, doc1.GetLineByNumber(2).Offset, 0, true);
            string got1 = ApplyEditsForTest(doc1, res1);
            const string want1 = "10. ten\n11. inner\n    cont\n12. separate";
            if (got1 != want1) { detail = "fix3e-10 got=[" + Escape(got1) + "] want=[" + Escape(want1) + "]"; return false; }

            var doc2 = new TextDocument("9. nine\n  1. inner\n   cont\n1. separate");
            var res2 = MarkdownStructuralInput.Tab(doc2, doc2.GetLineByNumber(2).Offset, 0, true);
            string got2 = ApplyEditsForTest(doc2, res2);
            const string want2 = "9. nine\n10. inner\n    cont\n11. separate";
            if (got2 != want2) { detail = "fix3e-9 got=[" + Escape(got2) + "] want=[" + Escape(want2) + "]"; return false; }
        }
        // Fix 3f (A2-1 negative): unshiftable 3-space shallow block stops shift and does not bridge sibling
        {
            var doc1 = new TextDocument("9. nine\n  1. inner\n   <details>\n1. separate");
            var res1 = MarkdownStructuralInput.Tab(doc1, doc1.GetLineByNumber(2).Offset, 0, true);
            string got1 = ApplyEditsForTest(doc1, res1);
            const string want1 = "9. nine\n10. inner\n   <details>\n1. separate";
            if (got1 != want1) { detail = "fix3f-details got=[" + Escape(got1) + "] want=[" + Escape(want1) + "]"; return false; }

            var doc2 = new TextDocument("10. ten\n  1. inner\n   # heading\n1. separate");
            var res2 = MarkdownStructuralInput.Tab(doc2, doc2.GetLineByNumber(2).Offset, 0, true);
            string got2 = ApplyEditsForTest(doc2, res2);
            const string want2 = "10. ten\n11. inner\n   # heading\n1. separate";
            if (got2 != want2) { detail = "fix3f-heading got=[" + Escape(got2) + "] want=[" + Escape(want2) + "]"; return false; }
        }
        // Fix 3g (A2-2): Shift+Tab digit shrink absorbs 3-space continuation and renumbers sibling
        {
            var doc1 = new TextDocument("1. one\n  10. inner\n   cont\n2. two");
            var res1 = MarkdownStructuralInput.Tab(doc1, doc1.GetLineByNumber(2).Offset, 0, true);
            string got1 = ApplyEditsForTest(doc1, res1);
            const string want1 = "1. one\n2. inner\n   cont\n3. two";
            if (got1 != want1) { detail = "fix3g-after1 got=[" + Escape(got1) + "] want=[" + Escape(want1) + "]"; return false; }

            var doc2 = new TextDocument("  10. inner\n   cont\n2. two");
            var res2 = MarkdownStructuralInput.Tab(doc2, 0, 0, true);
            string got2 = ApplyEditsForTest(doc2, res2);
            const string want2 = "1. inner\n   cont\n2. two";
            if (got2 != want2) { detail = "fix3g-top got=[" + Escape(got2) + "] want=[" + Escape(want2) + "]"; return false; }
        }
        // Fix 3h (A2 blank gap): blank line after adopted continuation stays a list gap for both scan and child shift
        {
            var doc1 = new TextDocument("10. ten\n  1. inner\n   cont1\n\n   cont2\n1. separate");
            var res1 = MarkdownStructuralInput.Tab(doc1, doc1.GetLineByNumber(2).Offset, 0, true);
            string got1 = ApplyEditsForTest(doc1, res1);
            const string want1 = "10. ten\n11. inner\n    cont1\n\n    cont2\n12. separate";
            if (got1 != want1) { detail = "fix3h-cont2 got=[" + Escape(got1) + "] want=[" + Escape(want1) + "]"; return false; }

            var doc2 = new TextDocument("10. ten\n  1. inner\n   cont1\n\n1. separate");
            var res2 = MarkdownStructuralInput.Tab(doc2, doc2.GetLineByNumber(2).Offset, 0, true);
            string got2 = ApplyEditsForTest(doc2, res2);
            const string want2 = "10. ten\n11. inner\n    cont1\n\n12. separate";
            if (got2 != want2) { detail = "fix3h-sibling got=[" + Escape(got2) + "] want=[" + Escape(want2) + "]"; return false; }
        }
        // Fix 3i (A2 floor + crossing child list): second moved anchor does not re-cross crossing child list into first run
        {
            var doc = new TextDocument("9. nine\n   1. a\n      - - -\n   1. b");
            int start = doc.GetLineByNumber(2).Offset;
            int end = doc.GetLineByNumber(4).EndOffset;
            var res = MarkdownStructuralInput.Tab(doc, start, end - start, true);
            string got = ApplyEditsForTest(doc, res);
            const string want = "9. nine\n10. a\n   - - -\n1. b";
            if (got != want) { detail = "fix3i got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        // Fix 3j (A2 quoted): Shift+Tab digit growth inside blockquote shifts continuation and renumbers sibling
        {
            var doc = new TextDocument("> 9. nine\n>   1. inner\n>    cont\n> 1. separate");
            var res = MarkdownStructuralInput.Tab(doc, doc.GetLineByNumber(2).Offset, 0, true);
            string got = ApplyEditsForTest(doc, res);
            const string want = "> 9. nine\n> 10. inner\n>     cont\n> 11. separate";
            if (got != want) { detail = "fix3j got=[" + Escape(got) + "] want=[" + Escape(want) + "]"; return false; }
        }
        if (!TabLineIndent("b09-cont-lift", "1. Parent\n   detail\n   1. Child\n2. Next", 3, true, 0, out detail)) return false;
        if (!TabLineIndent("b09-closed-child-lift", "1. Parent\n   - First\n   detail\n   1. Second", 4, true, 0, out detail)) return false;
        if (!TabLineIndent("b09-rule-stops", "1. Parent\n***\n2. Next", 3, false, 2, out detail)) return false;
        if (!TabLineIndent("b09-heading-stops", "1. Parent\n# Heading\n2. Next", 3, false, 2, out detail)) return false;
        {
            var doc = new TextDocument("1. Parent\n   detail\n1. Child");
            string tabbed = ApplyEditsForTest(doc, MarkdownStructuralInput.Tab(doc, doc.GetLineByNumber(3).Offset, 0, false));
            if (LeadSpaces(tabbed, 3) != 3) { detail = "b09-cont-tab got=[" + Escape(tabbed) + "]"; return false; }
            var back = new TextDocument(tabbed);
            string got = ApplyEditsForTest(back, MarkdownStructuralInput.Tab(back, back.GetLineByNumber(3).Offset, 0, true));
            if (LeadSpaces(got, 3) != 0) { detail = "b09-cont-roundtrip got=[" + Escape(got) + "]"; return false; }
        }
        {
            var doc = new TextDocument("1. Parent\n   detail\n   1. ");
            string got = ApplyEditsForTest(doc, MarkdownStructuralInput.Enter(doc, doc.TextLength, 0));
            if (LeadSpaces(got, 3) != 0) { detail = "b09-empty-enter got=[" + Escape(got) + "]"; return false; }
        }
        if (!TabChain("b10-first-child", "1. Parent\n   1. Child", 2, "+-- ", new[] { 5, 3, 0 }, "", out detail)) return false;
        if (!TabChain("b10-repeat", "1. Parent\n   1. Child", 2, "++---", new[] { 5, 7, 5, 3, 0 }, "", out detail)) return false;
        if (!TabChain("b10-established", "1. P\n     1. A\n2. B", 3, "+-", new[] { 5, 0 }, "", out detail)) return false;
        if (!TabChain("b10-quoted", "> 1. Parent\n>    1. Child", 2, "+--", new[] { 5, 3, 0 }, "> ", out detail)) return false;
        {
            var doc = new TextDocument("1. P\n\t1. A");
            string tabbed = ApplyEditsForTest(doc, MarkdownStructuralInput.Tab(doc, doc.GetLineByNumber(2).Offset, 0, false));
            if (tabbed != "1. P\n\t\t1. A") { detail = "b10-tab got=[" + Escape(tabbed) + "]"; return false; }
            var back = new TextDocument(tabbed);
            string once = ApplyEditsForTest(back, MarkdownStructuralInput.Tab(back, back.GetLineByNumber(2).Offset, 0, true));
            if (once != "1. P\n\t1. A") { detail = "b10-tab-back got=[" + Escape(once) + "]"; return false; }
            var last = new TextDocument(once);
            string got = ApplyEditsForTest(last, MarkdownStructuralInput.Tab(last, last.GetLineByNumber(2).Offset, 0, true));
            if (got != "1. P\n1. A" && got != "1. P\n2. A") { detail = "b10-tab-out got=[" + Escape(got) + "]"; return false; }
        }
        return true;
    }

    static bool TabChain(string name, string input, int lineNumber, string steps, int[] want, string prefix, out string detail) {
        detail = null;
        string text = input;
        int w = 0;
        for (int i = 0; i < steps.Length; i++) {
            if (steps[i] == ' ') continue;
            var doc = new TextDocument(text);
            text = ApplyEditsForTest(doc, MarkdownStructuralInput.Tab(doc, doc.GetLineByNumber(lineNumber).Offset + prefix.Length, 0, steps[i] == '-'));
            string line = text.Split('\n')[lineNumber - 1];
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) { detail = name + " lost prefix got=[" + Escape(text) + "]"; return false; }
            int n = prefix.Length;
            while (n < line.Length && line[n] == ' ') n++;
            if (n - prefix.Length != want[w]) { detail = name + " step " + w + " got=[" + Escape(text) + "] want indent " + want[w]; return false; }
            w++;
        }
        return true;
    }

    static int LeadSpaces(string text, int lineNumber) {
        string line = text.Split('\n')[lineNumber - 1];
        int n = 0;
        while (n < line.Length && line[n] == ' ') n++;
        return n;
    }

    static bool TabLineIndent(string name, string input, int lineNumber, bool shift, int want, out string detail) {
        detail = null;
        var doc = new TextDocument(input);
        string got = ApplyEditsForTest(doc, MarkdownStructuralInput.Tab(doc, doc.GetLineByNumber(lineNumber).Offset, 0, shift));
        if (LeadSpaces(got, lineNumber) == want) return true;
        detail = name + " got=[" + Escape(got) + "] want indent " + want;
        return false;
    }

    static bool RunTableLevelRoundTrip(out string detail) {
        const string original = "9. prior\n10. item\n| a |\n|---|\n1. next";
        const string nested = "9. prior\n10. item\n    | a |\n    |---|\n1. next";
        var document = new TextDocument(original);
        var header = document.GetLineByNumber(3);
        var carried = MarkdownLivePreview.BlockAt(document, header).After.List;
        var next = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(5)).After.List;
        if (carried == null || carried.Number != 10 || next == null || next.Number != 11) {
            detail = "the adjacent column-zero table did not carry the ordered list";
            return false;
        }
        int caret = header.Offset + 2;
        var indent = MarkdownTableCommands.IndentTable(document, caret, 0);
        if (indent == null) { detail = "the indent command declined the column-zero table"; return false; }
        ApplyEdits(document, indent);
        if (document.Text != nested || indent.SelectionStart != caret + 4 ||
            MarkdownTableCommands.IndentTable(document, indent.SelectionStart, 0) != null) {
            detail = "indent did not move the table and caret to the content column exactly once";
            return false;
        }
        var outdent = MarkdownTableCommands.OutdentTable(document, indent.SelectionStart, 0);
        if (outdent == null) { detail = "the outdent command declined the nested table"; return false; }
        ApplyEdits(document, outdent);
        if (document.Text != original || outdent.SelectionStart != caret) {
            detail = "outdent did not restore the original table and caret";
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunEnterSequence(out string detail) {
        TextDocument document = new TextDocument("1. ");
        int caret = document.TextLength;
        for (int step = 0; step < 3; step++) {
            // The newline path (Shift+Enter, the IME's line break) keeps continuing an empty
            // item; the Enter key itself ends it (see "enter empty ordered item").
            CommandResult result = MarkdownStructuralInput.Enter(document, caret, 0, false);
            if (result == null) {
                detail = "Enter returned null at step " + (step + 1).ToString(CultureInfo.InvariantCulture);
                return false;
            }
            string invalid = ValidateEdits(document.TextLength, result);
            if (invalid != null) {
                detail = invalid;
                return false;
            }
            ApplyEdits(document, result);
            caret = result.SelectionStart;
        }
        string expected = "1. \n2. \n3. \n4. ";
        if (document.Text != expected) {
            detail = "text expected=\"" + Escape(expected) + "\" actual=\"" + Escape(document.Text) + "\"";
            return false;
        }
        if (caret != expected.Length) {
            detail = "caret expected=" + expected.Length.ToString(CultureInfo.InvariantCulture)
                + " actual=" + caret.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunQuotedListDepthCheck(out string detail) {
        var document = new TextDocument("> 10. parent\n> 11. child");
        var child = document.GetLineByNumber(2);
        var tab = MarkdownStructuralInput.Tab(document, child.EndOffset, 0, false);
        if (tab == null) { detail = "Tab was not handled"; return false; }
        ApplyEdits(document, tab);
        var nested = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2)).After.List;
        if (nested == null || nested.Depth != 1) { detail = "after Tab the renderer did not nest the child"; return false; }
        var lift = MarkdownStructuralInput.Tab(document, tab.SelectionStart, 0, true);
        if (lift == null) { detail = "Shift+Tab was not handled"; return false; }
        ApplyEdits(document, lift);
        var raised = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2)).After.List;
        if (raised == null || raised.Depth != 0 || raised.Number != 11) {
            detail = "after Shift+Tab the renderer did not restore the sibling";
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunBackspaceSequence(out string detail) {
        TextDocument document = new TextDocument("  - ");
        int caret = document.TextLength;
        CommandResult first = MarkdownStructuralInput.Backspace(document, caret);
        if (first == null) {
            detail = "first Backspace returned null";
            return false;
        }
        string invalid = ValidateEdits(document.TextLength, first);
        if (invalid != null) {
            detail = invalid;
            return false;
        }
        ApplyEdits(document, first);
        caret = first.SelectionStart;
        if (document.Text != "  ") {
            detail = "after first Backspace expected=\"  \" actual=\"" + Escape(document.Text) + "\"";
            return false;
        }
        if (caret != 2) {
            detail = "after first Backspace caret expected=2 actual=" + caret.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        CommandResult second = MarkdownStructuralInput.Backspace(document, caret);
        if (second == null) {
            detail = "second Backspace returned null";
            return false;
        }
        invalid = ValidateEdits(document.TextLength, second);
        if (invalid != null) {
            detail = invalid;
            return false;
        }
        ApplyEdits(document, second);
        caret = second.SelectionStart;
        if (document.Text != "") {
            detail = "after second Backspace expected empty actual=\"" + Escape(document.Text) + "\"";
            return false;
        }
        if (caret != 0) {
            detail = "after second Backspace caret expected=0 actual=" + caret.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunAutoFormatUndo(out string detail) {
        // Every autoformat case must undo back to its own input text (one undo entry = one result).
        string[] inputs = new string[] { "*", "+", "007.", "12.", "1.", "-", "0.", "a*", "  *" };
        for (int i = 0; i < inputs.Length; i++) {
            TextDocument document = new TextDocument(inputs[i]);
            CommandResult result = MarkdownStructuralInput.AutoFormatListMarker(document, document.TextLength, 0);
            if (result == null) continue;
            string invalid = ValidateEdits(document.TextLength, result);
            if (invalid != null) { detail = inputs[i] + ": " + invalid; return false; }
            if (!UndoRestores(inputs[i], result, out detail)) { detail = inputs[i] + ": " + detail; return false; }
        }
        detail = null;
        return true;
    }

    // Tab in the last cell of the table's last row is one insertion, so the host records it as one
    // undo entry: undoing that entry restores the exact text (the host's history also puts the
    // caret back before the key). The row text and the caret after the append are the case
    // expectations above; this sequence checks the one-entry contract.
    static bool RunTableEndTabUndo(out string detail) {
        string input = "| a | b |\n| --- | --- |\n| c | d |";
        TextDocument document = new TextDocument(input);
        int caret = document.GetLineByNumber(3).Offset + 7;
        CommandResult result = MarkdownStructuralInput.Tab(document, caret, 0, false);
        if (result == null) { detail = "Tab at the table end returned null"; return false; }
        if (result.Edits.Count != 1) {
            detail = "expected one edit for the appended row, got " + result.Edits.Count.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        return UndoRestores(input, result, out detail);
    }

    // A table is structure however many rows it has: the keys read its extent with the table
    // commands' own rule and cap (MarkdownTableCommands.MaxExpandLines, the renderer has none), so
    // a row far below the header is still a table row. Tab there moves to the next cell instead of
    // reaching the editor's TabForward, which replaced the selected cell text with one tab
    // character and left the table (bughunt3 tables item 1: the keys' own 400-line cap made a
    // table the screen drew invisible to the key).
    static bool RunBigTableChecks(out string detail) {
        StringBuilder builder = new StringBuilder("| a | b |\n| --- | --- |");
        for (int r = 0; r < 2501; r++) {
            builder.Append("\n| c").Append(r.ToString(CultureInfo.InvariantCulture))
                .Append(" | d").Append(r.ToString(CultureInfo.InvariantCulture)).Append(" |");
        }
        // A paragraph after the table keeps the document longer than the table, so the whole-table
        // selection below is decided by the table rule and not by the whole-document shortcut.
        builder.Append("\npost");
        TextDocument document = new TextDocument(builder.ToString());
        if (document.LineCount != 2504) {
            detail = "fixture line count " + document.LineCount.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        DocumentLine row = document.GetLineByNumber(2500);
        string rowText = document.GetText(row.Offset, row.Length);
        if (rowText != "| c2497 | d2497 |") {
            detail = "row 2500 is [" + Escape(rowText) + "]";
            return false;
        }
        int cell = row.Offset + 2;
        if (!MarkdownStructuralInput.TableAtCaret(document, cell)) {
            detail = "row 2500 is not a table row for the keys";
            return false;
        }
        CommandResult tab = MarkdownStructuralInput.Tab(document, cell, 5, false);
        if (tab == null) { detail = "Tab in row 2500 returned null"; return false; }
        if (tab.Edits.Count != 0) {
            detail = "Tab in row 2500 wrote " + tab.Edits.Count.ToString(CultureInfo.InvariantCulture) + " edit(s)";
            return false;
        }
        int expected = row.Offset + 10;
        if (tab.SelectionStart != expected || tab.SelectionLength != 5) {
            detail = "Tab in row 2500 selection expected=" + expected.ToString(CultureInfo.InvariantCulture)
                + "+5 actual=" + tab.SelectionStart.ToString(CultureInfo.InvariantCulture)
                + "+" + tab.SelectionLength.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        // Whole-table detection at the same depth: both edges of the 2503-row table resolve, so a
        // selection that covers all of it is ordinary text for the table commands.
        DocumentLine first = document.GetLineByNumber(1);
        DocumentLine last = document.GetLineByNumber(2503);
        if (!MarkdownTableCommands.SelectionCoversWholeTables(document, first.Offset, last.EndOffset - first.Offset)) {
            detail = "a selection over the whole 2503-row table is not whole-table text";
            return false;
        }
        detail = null;
        return true;
    }

    // Editor.LineStructureChanged decides whether the caret-row check is posted after an edit:
    // a line break on either side counts at any length (a multi-line delete is one big removal,
    // which the old 8-character cap ignored), and a whole-document replacement is answered
    // without reading its buffer (Render on load, tab switch or discard rebuilt every line, and
    // the posted check is what reveals a caret the caller restored). The removal cases also
    // cover the RopeTextSource path of a long removal, which is scanned through
    // ITextSource.IndexOfAny instead of being materialized as one string.
    static bool RunLineStructureChecks(out string detail) {
        string error;
        if ((error = LineStructureCase("head\nAAAAAAAA\nBBBBBBBB\ntail\n", 5, 9, "", true)) != null) { detail = error; return false; }
        if ((error = LineStructureCase("head\nAAAAAAAAA\ntail\n", 5, 9, "", false)) != null) { detail = error; return false; }
        if ((error = LineStructureCase("head\ntail\n", 4, 0, "x\ny", true)) != null) { detail = error; return false; }
        if ((error = LineStructureCase("head\ntail\n", 4, 1, "", true)) != null) { detail = error; return false; }
        string longText = new string('a', 150) + "\n" + new string('b', 60) + "\ntail";
        if ((error = LineStructureCase(longText, 10, 205, "", true)) != null) { detail = error; return false; }
        TextDocument document = new TextDocument("old\r\ntext\r\n");
        DocumentChangeEventArgs whole = CaptureChange(document, delegate { document.Text = "new\ntext\nwith\nbreaks\n"; });
        if (whole == null) { detail = "whole-document replacement captured no change"; return false; }
        if (!MainWindow.LineStructureChanged(whole, document.TextLength)) {
            detail = "whole-document replacement was not treated as a line-structure edit";
            return false;
        }
        // The same answer without a line break in the new buffer: the whole-document case must
        // not depend on scanning the text (the old path returned false here).
        document = new TextDocument("old\r\ntext\r\n");
        whole = CaptureChange(document, delegate { document.Text = "single line without a break"; });
        if (whole == null || !MainWindow.LineStructureChanged(whole, document.TextLength)) {
            detail = "whole-document replacement without a line break was not treated as structural";
            return false;
        }
        document = new TextDocument("old\ntext\n");
        whole = CaptureChange(document, delegate { document.Remove(0, document.TextLength); });
        if (whole == null) { detail = "whole-document removal captured no change"; return false; }
        if (MainWindow.LineStructureChanged(whole, document.TextLength)) {
            detail = "whole-document removal counted as a line-structure edit";
            return false;
        }
        detail = null;
        return true;
    }

    static string LineStructureCase(string text, int offset, int length, string replacement, bool expected) {
        TextDocument document = new TextDocument(text);
        DocumentChangeEventArgs change = CaptureChange(document, delegate {
            if (length > 0) document.Remove(offset, length);
            if (replacement.Length > 0) document.Insert(offset, replacement);
        });
        if (change == null) return "no change captured for \"" + Escape(text) + "\"";
        bool actual = MainWindow.LineStructureChanged(change, document.TextLength);
        if (actual != expected) {
            return "text=\"" + Escape(text) + "\" offset=" + offset.ToString(CultureInfo.InvariantCulture)
                + " length=" + length.ToString(CultureInfo.InvariantCulture)
                + " actual=" + actual + " expected=" + expected;
        }
        return null;
    }

    static DocumentChangeEventArgs CaptureChange(TextDocument document, Action change) {
        DocumentChangeEventArgs captured = null;
        EventHandler<DocumentChangeEventArgs> handler = delegate(object sender, DocumentChangeEventArgs e) { captured = e; };
        document.Changed += handler;
        try { change(); } finally { document.Changed -= handler; }
        return captured;
    }

    // F2 (Delete): the host asks MarkdownStructuralInput.DeleteAtFenceBoundary before it answers
    // a Delete at a fence line; true sends the key to the fence-pair rule (MarkdownCommands.
    // DeleteFenceBlock) instead of the ordinary character delete. These are the boundary
    // positions the rule must catch and the ordinary edits it must leave to the editor
    // (bughunt2 insert 10; the key's own outcome is checked by the fence-pair cases above).
    static bool RunFenceDeleteChecks(out string detail) {
        string[][] cases = new string[][] {
            // text, caret offset, expected ("1" = the key is swallowed)
            new string[] { "```\ncode\n```", "3", "1" },          // end of the opening fence: the code line would become its info string
            new string[] { "```\ncode\n```", "0", "1" },          // deletes the first marker character
            new string[] { "```\ncode\n```", "1", "1" },          // inside the marker run
            new string[] { "```\ncode\n```", "5", "0" },          // inside the code text
            new string[] { "```\ncode\n```", "8", "1" },          // end of the code line: joins the closing fence
            new string[] { "```csharp\ncode", "9", "1" },         // end of the fence's info string
            new string[] { "text\n```\ncode", "4", "1" },         // end of the text line: joins the fence line
            new string[] { "text\n```", "2", "0" },               // inside the text, not at the line end
            new string[] { "```\ncode\n```\nnext", "12", "1" },   // end of the closing fence
            new string[] { "```\ncode\n```\nnext", "13", "0" },   // the next line's own text
            new string[] { "```", "3", "0" },                     // nothing follows the last fence line
            new string[] { "```\ncode\n```\n\nnext", "12", "0" }, // a blank line after the closing fence may be joined
            new string[] { "```\n\ncode\n```", "3", "0" },        // a blank line after the opening fence may be joined
            new string[] { "\n```\ncode\n```", "0", "0" }         // an empty line before the opening fence is just removed
        };
        for (int i = 0; i < cases.Length; i++) {
            TextDocument document = new TextDocument(cases[i][0]);
            int caret = Int32.Parse(cases[i][1], CultureInfo.InvariantCulture);
            bool expected = cases[i][2] == "1";
            bool actual = MarkdownStructuralInput.DeleteAtFenceBoundary(document, caret, true);
            if (actual != expected) {
                detail = "text=\"" + Escape(cases[i][0]) + "\" caret=" + cases[i][1]
                    + " expected=" + expected + " actual=" + actual;
                return false;
            }
            // Detached / raw views never pair-delete fences.
            if (MarkdownStructuralInput.DeleteAtFenceBoundary(document, caret)) {
                detail = "detached DeleteAtFenceBoundary should be false for text=\"" + Escape(cases[i][0]) + "\" caret=" + cases[i][1];
                return false;
            }
        }
        detail = null;
        return true;
    }

    static bool RunDetachedBlockCacheChecks(out string detail) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 89995; i++) sb.Append("line\n");
        sb.Append("```\ncode\n```\n| a | b |\n| --- | --- |\n| 1 | 2 |\ntail");
        TextDocument document = new TextDocument(sb.ToString());
        int targetLine = 89997; // "code" inside closed fence
        DocumentLine codeLine = document.GetLineByNumber(targetLine);
        MarkdownLivePreview.LineBlockInfo first = MarkdownLivePreview.ContainerBlockAt(document, codeLine, MarkdownLivePreview.CommandBlockScanLimit);
        if (!first.StateKnown || !first.InFence) {
            detail = "expected cached fence at line " + targetLine + ", got known=" + first.StateKnown + " inFence=" + first.InFence;
            return false;
        }
        long scansBefore = MarkdownLivePreview.DiagDetachedBlockScans;
        document.Replace(codeLine.Offset, 0, "x");
        MarkdownLivePreview.LineBlockInfo afterEdit = MarkdownLivePreview.ContainerBlockAt(document, document.GetLineByNumber(targetLine), MarkdownLivePreview.CommandBlockScanLimit);
        long editScans = MarkdownLivePreview.DiagDetachedBlockScans - scansBefore;
        if (!afterEdit.StateKnown || !afterEdit.InFence || editScans > 4) {
            detail = "expected O(1) incremental re-scan after edit near line 90000, scans=" + editScans;
            return false;
        }
        DocumentLine pipeLine = document.GetLineByNumber(89999);
        MarkdownLivePreview.TableRowSnapshot snapshot = MarkdownLivePreview.SnapshotTableRows(document);
        long snapBefore = MarkdownLivePreview.DiagDetachedBlockScans;
        bool tableHit1 = snapshot.IsTableRow(document.GetLineByNumber(90001).Offset);
        bool nonTable = snapshot.IsTableRow(document.GetLineByNumber(90002).Offset);
        bool fencePipeFalse = snapshot.IsTableRow(pipeLine.PreviousLine.Offset);
        long snapAfter = MarkdownLivePreview.DiagDetachedBlockScans;
        bool repeatHit = snapshot.IsTableRow(document.GetLineByNumber(90000).Offset);
        long repeatScans = MarkdownLivePreview.DiagDetachedBlockScans - snapAfter;
        if (!tableHit1 || nonTable || fencePipeFalse || !repeatHit || (snapAfter - snapBefore) > 10 || repeatScans != 0) {
            detail = "snapshot mismatch or rescan: hit=" + tableHit1 + " nonTable=" + nonTable + " fence=" + fencePipeFalse + " repeat=" + repeatHit + " delta=" + (snapAfter - snapBefore) + " repeatScans=" + repeatScans;
            return false;
        }
        // Multi-line $$ math block in a detached document: inserting a blank line (Enter twice
        // after "a") or breaking the closer must invalidate the opener above and drop InMath.
        TextDocument mathDoc = new TextDocument("$$\na\n![p](C:\\temp\\pic.png)\n$$");
        if (!MarkdownLivePreview.BlockAt(mathDoc, mathDoc.GetLineByNumber(3)).InMath ||
            MarkdownLivePreview.ImageSpans(mathDoc).Count != 0) {
            detail = "expected mathDoc line 3 to be InMath and ImageSpans empty before edit";
            return false;
        }
        DocumentLine mathLineA = mathDoc.GetLineByNumber(2);
        mathDoc.Insert(mathLineA.EndOffset, "\n\n");
        MarkdownLivePreview.LineBlockInfo brokenMath = MarkdownLivePreview.BlockAt(mathDoc, mathDoc.GetLineByNumber(5));
        List<MarkdownLivePreview.InlineImageSpan> recoveredImages = MarkdownLivePreview.ImageSpans(mathDoc);
        if (brokenMath.InMath || brokenMath.Kind != MarkdownLivePreview.LineBlockKind.None || recoveredImages.Count != 1) {
            detail = "after breaking math block with blank lines: inMath=" + brokenMath.InMath + " kind=" + brokenMath.Kind + " imgs=" + recoveredImages.Count;
            return false;
        }
        TextDocument mathCloseDoc = new TextDocument("$$\na\nb\n$$");
        if (!MarkdownLivePreview.BlockAt(mathCloseDoc, mathCloseDoc.GetLineByNumber(3)).InMath) {
            detail = "expected mathCloseDoc line 3 InMath";
            return false;
        }
        DocumentLine closerLine = mathCloseDoc.GetLineByNumber(4);
        mathCloseDoc.Replace(closerLine.Offset, closerLine.Length, "plain");
        MarkdownLivePreview.LineBlockInfo unclosedMath = MarkdownLivePreview.BlockAt(mathCloseDoc, mathCloseDoc.GetLineByNumber(3));
        if (unclosedMath.InMath || unclosedMath.Kind != MarkdownLivePreview.LineBlockKind.None) {
            detail = "after breaking $$ closer: inMath=" + unclosedMath.InMath + " kind=" + unclosedMath.Kind;
            return false;
        }
        // Multiline <table> block in a detached document: breaking </table> invalidates opener above.
        TextDocument htmlDoc = new TextDocument("<table>\n<tr><td>cell</td></tr>\n</table>\nafter");
        if (!MarkdownLivePreview.BlockAt(htmlDoc, htmlDoc.GetLineByNumber(2)).InHtmlTable) {
            detail = "expected htmlDoc line 2 InHtmlTable";
            return false;
        }
        DocumentLine tableCloser = htmlDoc.GetLineByNumber(3);
        htmlDoc.Replace(tableCloser.Offset, tableCloser.Length, "plain");
        if (MarkdownLivePreview.BlockAt(htmlDoc, htmlDoc.GetLineByNumber(2)).InHtmlTable) {
            detail = "after breaking </table>: line 2 remained InHtmlTable";
            return false;
        }
        return RunDetachedWarmupChecks(out detail);
    }

    static bool RunDetachedWarmupChecks(out string detail) {
        Dispatcher.CurrentDispatcher.VerifyAccess();
        var document = new TextDocument(Rows(MarkdownLivePreview.CommandBlockScanLimit) + "```\n- literal\n```\n- item");
        DocumentLine item = document.GetLineByNumber(document.LineCount);
        long start = MarkdownLivePreview.DiagDetachedBlockScans;
        var cold = MarkdownLivePreview.StructuralBlockAt(document, item);
        long foreground = MarkdownLivePreview.DiagDetachedBlockScans - start;
        if (cold.StateKnown || !cold.BlocksStructuralEditing || foreground == 0 || foreground > MarkdownLivePreview.KeystrokeBlockScanLimit) {
            detail = "cold structural lookup: known=" + cold.StateKnown + " foreground scans=" + foreground;
            return false;
        }
        LongLineBench.Idle();
        long total = MarkdownLivePreview.DiagDetachedBlockScans - start;
        if (total != document.LineCount) {
            detail = "detached warmup did not reach the target once without more input: scans=" + total;
            return false;
        }
        var fenced = item.PreviousLine.PreviousLine;
        var enter = MarkdownStructuralInput.Enter(document, item.EndOffset, 0);
        var tab = MarkdownStructuralInput.Tab(document, item.EndOffset, 0, false);
        var backspace = MarkdownStructuralInput.Backspace(document, item.Offset + 2);
        if (enter == null || enter.Edits.Count != 1 || !enter.Edits[0].Text.EndsWith("- ", StringComparison.Ordinal) ||
            tab == null || tab.Edits.Count != 1 || tab.Edits[0].Text != "  " ||
            backspace == null || backspace.Edits.Count != 1 || backspace.Edits[0].Length != 2 ||
            !MarkdownLivePreview.IsVerbatimLine(document, fenced) ||
            MarkdownLivePreview.DiagDetachedBlockScans - start != total) {
            detail = "warm structural keys lost their list/fence behavior or rescanned the prefix";
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunOneLineHtmlTableChecks(out string detail) {
        const string oneLine = "<table><tr><td>가</td><td>나</td></tr></table>";
        string[] lines = new string[] {
            oneLine,
            "다음 문단",
            oneLine,
            "---",
            "<table><tr><td>1</td></tr></table>",
            "<table><tr><td>2</td></tr></table>",
            oneLine + " tail",
            "    " + oneLine,
            "\t" + oneLine,
            "```html",
            oneLine,
            "```",
            "> quote",
            oneLine
        };
        string text = string.Join("\n", lines);
        TextDocument document = new TextDocument(text);

        // BlockAt checks on TextDocument (DetachedBlockCache path).
        MarkdownLivePreview.LineBlockInfo b1 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(1));
        MarkdownLivePreview.LineBlockInfo b2 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2));
        MarkdownLivePreview.LineBlockInfo b3 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(3));
        MarkdownLivePreview.LineBlockInfo b4 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(4));
        MarkdownLivePreview.LineBlockInfo b5 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(5));
        MarkdownLivePreview.LineBlockInfo b6 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(6));
        MarkdownLivePreview.LineBlockInfo b7 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(7));
        MarkdownLivePreview.LineBlockInfo b8 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(8));
        MarkdownLivePreview.LineBlockInfo b9 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(9));
        MarkdownLivePreview.LineBlockInfo b11 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(11));
        MarkdownLivePreview.LineBlockInfo b14 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(14));

        if (!b1.InHtmlTable || b1.Kind != MarkdownLivePreview.LineBlockKind.NonInline || b1.After.HtmlTable != 0 || !b1.After.HtmlTableOne || b1.After.Setext) {
            detail = "BlockAt line 1 mismatch: in=" + b1.InHtmlTable + " kind=" + b1.Kind + " after=" + b1.After.HtmlTable + " one=" + b1.After.HtmlTableOne + " setext=" + b1.After.Setext;
            return false;
        }
        if (b2.InHtmlTable || b2.Kind != MarkdownLivePreview.LineBlockKind.None || b2.Before.HtmlTable != 0 || b2.Before.Setext) {
            detail = "BlockAt line 2 (next paragraph) mismatch: in=" + b2.InHtmlTable + " kind=" + b2.Kind + " beforeTable=" + b2.Before.HtmlTable + " beforeSetext=" + b2.Before.Setext;
            return false;
        }
        if (!b3.InHtmlTable || b4.InHtmlTable || b4.Before.Setext) {
            detail = "BlockAt line 3/4 (table before ---) mismatch: b3=" + b3.InHtmlTable + " b4=" + b4.InHtmlTable + " b4Setext=" + b4.Before.Setext;
            return false;
        }
        if (!b5.InHtmlTable || !b5.After.HtmlTableOne || !b6.InHtmlTable || !b6.After.HtmlTableOne) {
            detail = "BlockAt consecutive one-line tables mismatch: b5=" + b5.InHtmlTable + "/" + b5.After.HtmlTableOne + " b6=" + b6.InHtmlTable + "/" + b6.After.HtmlTableOne;
            return false;
        }
        if (b7.InHtmlTable || b7.Kind != MarkdownLivePreview.LineBlockKind.None) {
            detail = "BlockAt trailing-text line 7 should not be InHtmlTable: in=" + b7.InHtmlTable + " kind=" + b7.Kind;
            return false;
        }
        if (b8.InHtmlTable || b9.InHtmlTable) {
            detail = "BlockAt 4-space/tab indented openers should not be InHtmlTable: b8=" + b8.InHtmlTable + " b9=" + b9.InHtmlTable;
            return false;
        }
        if (b11.InHtmlTable || !b11.InFence || b14.InHtmlTable) {
            detail = "BlockAt fence/quote context mismatch: b11=" + b11.InHtmlTable + "/" + b11.InFence + " b14=" + b14.InHtmlTable;
            return false;
        }

        // WalkBlocks(string[]) and WalkBlocks(ITextSource) must agree line-for-line with BlockAt.
        bool[] expectedInTable = new bool[] { true, false, true, false, true, true, false, false, false, false, false, false, false, false };
        var arraySeen = new List<bool>();
        MarkdownLivePreview.WalkBlocks(lines, 0, delegate(MarkdownLivePreview.ArrayBlockLine item) {
            arraySeen.Add(item.Block.InHtmlTable);
            return true;
        });
        var streamSeen = new List<bool>();
        MarkdownLivePreview.WalkBlocks(document.CreateSnapshot(), System.Threading.CancellationToken.None, delegate(MarkdownLivePreview.StreamBlockLine item) {
            streamSeen.Add(item.Block.InHtmlTable);
        });
        if (arraySeen.Count != expectedInTable.Length || streamSeen.Count != expectedInTable.Length) {
            detail = "WalkBlocks count mismatch: array=" + arraySeen.Count + " stream=" + streamSeen.Count;
            return false;
        }
        for (int i = 0; i < expectedInTable.Length; i++) {
            if (arraySeen[i] != expectedInTable[i] || streamSeen[i] != expectedInTable[i]) {
                detail = "WalkBlocks line " + (i + 1) + " mismatch: expected=" + expectedInTable[i] + " array=" + arraySeen[i] + " stream=" + streamSeen[i];
                return false;
            }
        }

        // Editing line 2 below a known one-line table to insert "</table>" must not mis-attribute line 1 as open.
        TextDocument editDoc = new TextDocument(oneLine + "\nplain");
        MarkdownLivePreview.LineBlockInfo beforeEdit1 = MarkdownLivePreview.BlockAt(editDoc, editDoc.GetLineByNumber(1));
        MarkdownLivePreview.LineBlockInfo beforeEdit2 = MarkdownLivePreview.BlockAt(editDoc, editDoc.GetLineByNumber(2));
        if (!beforeEdit1.InHtmlTable || beforeEdit2.InHtmlTable) {
            detail = "editDoc initial mismatch: l1=" + beforeEdit1.InHtmlTable + " l2=" + beforeEdit2.InHtmlTable;
            return false;
        }
        DocumentLine editLine2 = editDoc.GetLineByNumber(2);
        editDoc.Replace(editLine2.Offset, editLine2.Length, "</table>");
        MarkdownLivePreview.LineBlockInfo afterEdit1 = MarkdownLivePreview.BlockAt(editDoc, editDoc.GetLineByNumber(1));
        MarkdownLivePreview.LineBlockInfo afterEdit2 = MarkdownLivePreview.BlockAt(editDoc, editDoc.GetLineByNumber(2));
        if (!afterEdit1.InHtmlTable || afterEdit2.InHtmlTable) {
            detail = "editDoc after inserting </table> on line 2: l1=" + afterEdit1.InHtmlTable + " l2=" + afterEdit2.InHtmlTable;
            return false;
        }

        detail = null;
        return true;
    }

    // 2.6.0 leftover 4 (Opus review #4), detached DetachedBlockCache path: line 1 "<table><!--" opens
    // a comment no line closes, so it is no table and line 2 reads as a one-line table. Typing "-->"
    // on line 3 closes the comment, line 4's </table> now closes line 1's block, and line 2 is inside
    // it. The edit has no table tag, and the backward walk used to stop at line 2.
    static bool RunHtmlCommentReopenChecks(out string detail) {
        TextDocument document = new TextDocument("<table><!--\n<table><tr><td>x</td></tr></table>\nx\n</table>\nafter");
        MarkdownLivePreview.LineBlockInfo before2 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2));
        MarkdownLivePreview.LineBlockInfo before1 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(1));
        if (before1.After.HtmlTable != 0 || !before2.After.HtmlTableOne) {
            detail = "setup: line1 after=" + before1.After.HtmlTable + " line2 one=" + before2.After.HtmlTableOne;
            return false;
        }
        DocumentLine third = document.GetLineByNumber(3);
        document.Insert(third.EndOffset, "-->");
        MarkdownLivePreview.LineBlockInfo after1 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(1));
        MarkdownLivePreview.LineBlockInfo after2 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2));
        MarkdownLivePreview.LineBlockInfo after5 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(5));
        if (after1.After.HtmlTable != 3 || after2.Before.HtmlTable <= 0 || after2.After.HtmlTableOne || after5.InHtmlTable) {
            detail = "after typing -->: line1 after=" + after1.After.HtmlTable + " line2 before=" + after2.Before.HtmlTable
                + " one=" + after2.After.HtmlTableOne + " line5 in=" + after5.InHtmlTable;
            return false;
        }
        // Removing the "-->" again leaves line 1 unclosed and line 2 a one-line table once more.
        third = document.GetLineByNumber(3);
        document.Remove(third.EndOffset - 3, 3);
        MarkdownLivePreview.LineBlockInfo undo1 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(1));
        MarkdownLivePreview.LineBlockInfo undo2 = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(2));
        if (undo1.After.HtmlTable != 0 || !undo2.After.HtmlTableOne) {
            detail = "after removing -->: line1 after=" + undo1.After.HtmlTable + " line2 one=" + undo2.After.HtmlTableOne;
            return false;
        }
        // Plain typing on a comment line keeps the delimiter count and reads no line above.
        TextDocument quiet = new TextDocument("<table><tr><td>a</td></tr></table>\ntext <!-- note --> more\ntail");
        MarkdownLivePreview.BlockAt(quiet, quiet.GetLineByNumber(3));
        long walks = HtmlTableRender.DiagInvalidateWalks;
        DocumentLine noteLine = quiet.GetLineByNumber(2);
        quiet.Insert(noteLine.EndOffset, "!");
        MarkdownLivePreview.BlockAt(quiet, quiet.GetLineByNumber(3));
        if (HtmlTableRender.DiagInvalidateWalks != walks) {
            detail = "typing on a comment line walked " + (HtmlTableRender.DiagInvalidateWalks - walks) + " line(s)";
            return false;
        }
        detail = null;
        return true;
    }

    static bool RunCodeMapAndStructuralRegressionChecks(out string detail) {
        if (MarkdownLivePreview.PossibleDefinitionText("\t[a]: b", true) ||
            MarkdownLivePreview.PossibleDefinitionText(" \t[TODO]: done", true) ||
            !MarkdownLivePreview.PossibleDefinitionText("   [a]: https://example.com", true)) {
            detail = "N123 PossibleDefinitionText tab indent check failed";
            return false;
        }

        var fencedCommentDoc = new TextDocument("```\n<!--\n```\n<table><tr><td>a</td></tr></table>");
        var fencedComments = new MarkdownLivePreview.HtmlCommentAbove(fencedCommentDoc, 1);
        if (fencedComments.StartsInComment(fencedCommentDoc.GetLineByNumber(4))) {
            detail = "N108 fenced <!-- should not start a comment";
            return false;
        }
        var inlineCommentDoc = new TextDocument("`<!--`\n<table><tr><td>a</td></tr></table>");
        var inlineComments = new MarkdownLivePreview.HtmlCommentAbove(inlineCommentDoc, 1);
        if (inlineComments.StartsInComment(inlineCommentDoc.GetLineByNumber(2))) {
            detail = "N108 inline code `<!--` should not start a comment";
            return false;
        }
        var realCommentDoc = new TextDocument("<!--\n<table><tr><td>a</td></tr></table>");
        var realComments = new MarkdownLivePreview.HtmlCommentAbove(realCommentDoc, 1);
        if (!realComments.StartsInComment(realCommentDoc.GetLineByNumber(2))) {
            detail = "N108 real <!-- should start a comment";
            return false;
        }

        var codeDoc = new TextDocument("`foo` bar");
        bool codeA, codeB;
        MarkdownLivePreview.ClassifyCodeEndpoints(codeDoc, 0, 4, out codeA, out codeB);
        if (codeA || codeB) {
            detail = "N110 whole `foo` selection should not be code: a=" + codeA + " b=" + codeB;
            return false;
        }
        MarkdownLivePreview.ClassifyCodeEndpoints(codeDoc, 0, 3, out codeA, out codeB);
        if (codeA || !codeB) {
            detail = "N110 partial `foo selection should end in code: a=" + codeA + " b=" + codeB;
            return false;
        }
        MarkdownLivePreview.ClassifyCodeEndpoints(codeDoc, 4, 4, out codeA, out codeB);
        if (!codeA || !codeB) {
            detail = "N110 caret before closing backtick should be code: a=" + codeA + " b=" + codeB;
            return false;
        }

        StringBuilder longDetails = new StringBuilder("<details>\nbody\n</details>\n");
        for (int i = 0; i < 220; i++) longDetails.Append("plain\n");
        var detailsDoc = new TextDocument(longDetails.ToString());
        using (var cache = new MarkdownLivePreview.BlockCache(detailsDoc)) {
            cache.TryEnsure(detailsDoc.LineCount, int.MaxValue);
            int bodyOffset = detailsDoc.GetLineByNumber(2).Offset;
            if (!MarkdownLivePreview.Session.StructureGate(detailsDoc, cache, new SourceEdit[] { new SourceEdit(bodyOffset, detailsDoc.TextLength - bodyOffset, "") })) {
                detail = "N93 deleting from inside closed <details> to EOF in >200-line doc should be rejected";
                return false;
            }
        }
        var fenceAboveUnclosedDoc = new TextDocument("```\ncode\n```\n```\nunclosed");
        using (var cache = new MarkdownLivePreview.BlockCache(fenceAboveUnclosedDoc)) {
            cache.TryEnsure(fenceAboveUnclosedDoc.LineCount, int.MaxValue);
            DocumentLine closer = fenceAboveUnclosedDoc.GetLineByNumber(3);
            if (!MarkdownLivePreview.Session.StructureGate(fenceAboveUnclosedDoc, cache, new SourceEdit[] { new SourceEdit(closer.Offset, closer.Length, "") })) {
                detail = "N93 deleting closer above unclosed fence should be rejected";
                return false;
            }
        }

        var quotedPasteDoc = new TextDocument("> 1. first\n> 2. existing");
        var quotedPasteRes = new CommandResult { SelectionStart = quotedPasteDoc.GetLineByNumber(2).Offset + "> 1. a\n>\n> 2. b\n".Length };
        quotedPasteRes.Add(quotedPasteDoc.GetLineByNumber(2).Offset, 0, "> 1. a\n>\n> 2. b\n");
        MarkdownStructuralInput.RenumberAfterPaste(quotedPasteDoc, quotedPasteRes, "> 1. ", -1, -1, true);
        string quotedGot = ApplyEditsForTest(quotedPasteDoc, quotedPasteRes);
        const string quotedWant = "> 1. first\n> 2. a\n>\n> 3. b\n> 4. existing";
        if (quotedGot != quotedWant) {
            detail = "N81 quoted blank paste got=[" + Escape(quotedGot) + "] want=[" + Escape(quotedWant) + "]";
            return false;
        }
        var crossQuoteDoc = new TextDocument("> 1. first\n> 2. existing");
        var crossQuoteRes = new CommandResult { SelectionStart = crossQuoteDoc.GetLineByNumber(2).Offset + "> 1. a\n\n> 1. b\n".Length };
        crossQuoteRes.Add(crossQuoteDoc.GetLineByNumber(2).Offset, 0, "> 1. a\n\n> 1. b\n");
        MarkdownStructuralInput.RenumberAfterPaste(crossQuoteDoc, crossQuoteRes, "> 1. ", -1, -1, true);
        string crossGot = ApplyEditsForTest(crossQuoteDoc, crossQuoteRes);
        const string crossWant = "> 1. first\n> 1. a\n\n> 1. b\n> 2. existing";
        if (crossGot != crossWant) {
            detail = "N81 empty line should not bleed across quotes: got=[" + Escape(crossGot) + "] want=[" + Escape(crossWant) + "]";
            return false;
        }

        var mixedDoc = new TextDocument("1. alpha\n2. beta\n1) gamma\n2) delta");
        int selStart = mixedDoc.GetLineByNumber(2).Offset;
        int selEnd = mixedDoc.GetLineByNumber(3).EndOffset;
        var mixedRes = MarkdownStructuralInput.Tab(mixedDoc, selStart, selEnd - selStart, false);
        string mixedGot = ApplyEditsForTest(mixedDoc, mixedRes);
        const string mixedWant = "1. alpha\n   1. beta\n   1) gamma\n1) delta";
        if (mixedGot != mixedWant) {
            detail = "N19 mixed ordered Tab got=[" + Escape(mixedGot) + "] want=[" + Escape(mixedWant) + "]";
            return false;
        }

        detail = null;
        return true;
    }
    internal static string TabNumberedRows(int count, string prefix, int first, bool repeat) {
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < count; i++) {
            if (i > 0) text.Append('\n');
            text.Append(prefix).Append((first + (repeat ? 0 : i)).ToString(CultureInfo.InvariantCulture)).Append(". row");
        }
        return text.ToString();
    }

    static void AddOrderedRunCases(List<InputCase> cases) {
        Add(cases, "S6-01 Enter does not renumber an adjacent table header",
            "1. Intro‸\n2. A | B\n--- | ---\nx | y",
            "1. Intro\n2. ‸\n2. A | B\n--- | ---\nx | y", EnterKey());
        Add(cases, "S6-01 Enter still renumbers an item with a pipe but no table delimiter",
            "1. Intro‸\n2. A | B\n3. Next",
            "1. Intro\n2. ‸\n3. A | B\n4. Next", EnterKey());
        Add(cases, "S6-01 Tab renumbers the old list only up to the table",
            "1. Intro\n2. Move‸\n3. A | B\n--- | ---\nx | y",
            "1. Intro\n   1. Move‸\n3. A | B\n--- | ---\nx | y", TabKey(false));
        Add(cases, "S6-01 Tab nests under a numbered item that ends the table above",
            "A | B\n--- | ---\n10. X | Y\n7. Move‸",
            "A | B\n--- | ---\n10. X | Y\n    1. Move‸", TabKey(false));
        Add(cases, "S6-01 joining ordered items stops renumbering at a table",
            "1. Intro‸\n2. Join\n3. Next\n4. A | B\n--- | ---\nx | y",
            "1. Intro‸2. Join\n2. Next\n4. A | B\n--- | ---\nx | y", JoinOrderedKey(false));
        Add(cases, "S4-03 Shift+Tab grows a later marker without detaching its child",
            "8. Alpha\n   1. Promote me‸\n9. Beta\n   - Beta child\n10. Gamma",
            "8. Alpha\n9. Promote me‸\n10. Beta\n    - Beta child\n11. Gamma", TabKey(true));
        Add(cases, "S4-03 Tab shrinks a later marker and moves its child with it",
            "8. a\n9. b‸\n10. c\n    - child",
            "8. a\n   1. b‸\n9. c\n   - child", TabKey(false));
        Add(cases, "S4-03 Tab composes selected child indentation with marker growth",
            "1. top\n   9. prior\n«1. moved\n    - child»",
            "1. top\n   9. prior\n   «10. moved\n       - child»", TabKey(false));
        Add(cases, "S4-03 Enter shifts children and continuations of renumbered items",
            "8. a‸\r\n9. b\r\n   continuation\r\n   - child\r\n     - grandchild",
            "8. a\r\n9. ‸\r\n10. b\r\n    continuation\r\n    - child\r\n      - grandchild", EnterKey());
        Add(cases, "S4-03 Enter shifts the children below a widened inserted marker",
            "9. a‸\n   - child\n10. b", "9. a\n10. ‸\n    - child\n11. b", EnterKey());
        Add(cases, "S4-03 join shrinks a marker and moves its child with it",
            "8. a‸\n9. b\n10. c\n    - child\n11. d",
            "8. a‸9. b\n9. c\n   - child\n10. d", JoinOrderedKey(false));
        Add(cases, "S4-03 wider marker does not capture a previously too-shallow list",
            "8. a‸\n9. b\n  - unrelated\n10. c", "8. a\n9. ‸\n10. b\n  - unrelated\n11. c", EnterKey());

        Add(cases, "R4-08 Enter does not renumber across an unindented quote",
            "1. first‸\n> - quote\n1. second", "1. first\n2. ‸\n> - quote\n1. second", EnterKey());
        Add(cases, "R4-08 Enter does not cross a deeper quote in a quoted list",
            "> 1. first‸\n> > - quote\n> 1. second", "> 1. first\n> 2. ‸\n> > - quote\n> 1. second", EnterKey());
        Add(cases, "R4-08 Tab does not renumber the list past a quote",
            "1. first‸\n> - quote\n7. second", "  1. first‸\n> - quote\n7. second", TabKey(false));
        Add(cases, "R4-08 Shift+Tab does not renumber the list past a quote",
            "1. first\n   1. move‸\n> - quote\n1. second", "1. first\n2. move‸\n> - quote\n1. second", TabKey(true));
        Add(cases, "R4-08 join does not renumber across an indented quote",
            "1. first‸\n2. second\n  > - quote\n1. third", null, JoinOrderedKey(false));

        string atLimit = TabNumberedRows(200, "", 2, false);
        string overLimit = TabNumberedRows(201, "", 2, false);
        Add(cases, "R4-23 Enter renumbers the entire suffix at the scan limit",
            "1. head‸\n" + atLimit + "\n\nafter",
            "1. head\n2. ‸\n" + TabNumberedRows(200, "", 3, false) + "\n\nafter", EnterKey());
        Add(cases, "R4-23 Enter leaves all markers untouched if the suffix exceeds the scan limit",
            "1. head‸\n" + overLimit, "1. head\n2. ‸\n" + overLimit, EnterKey());
        Add(cases, "R4-23 join declines partial renumbering on an over-limit suffix",
            "1. head\n‸2. joined\n" + TabNumberedRows(201, "", 3, false), null, JoinOrderedKey(true));

        Add(cases, "whole-line paste takes its number from an item in a list that starts over 200 lines above",
            TabNumberedRows(239, "", 1, false) + "\n‸" + TabNumberedRows(11, "", 240, false),
            TabNumberedRows(239, "", 1, false) + "\n240. e\n‸" + TabNumberedRows(11, "", 241, false), WholeItemPaste("5. e\n", "240. "));
        Add(cases, "whole-line paste renumbers a list that ends over 200 lines below",
            TabNumberedRows(9, "", 1, false) + "\n‸" + TabNumberedRows(241, "", 10, false),
            TabNumberedRows(9, "", 1, false) + "\n10. e\n‸" + TabNumberedRows(241, "", 11, false), WholeItemPaste("5. e\n", "10. "));
        var children = new StringBuilder();
        for (int i = 0; i < 230; i++) children.Append("   - child\n");
        Add(cases, "whole-line paste finds the previous item above over 200 child lines",
            "1. a\n" + children + "‸2. b\n3. c", "1. a\n" + children + "2. e\n‸3. b\n4. c", WholeItemPaste("5. e\n", "2. "));
        Add(cases, "whole-line paste at the start of a long list keeps its own number",
            "‸" + TabNumberedRows(250, "", 1, false), "5. e\n‸" + TabNumberedRows(250, "", 6, false), WholeItemPaste("5. e\n", "1. "));
        Add(cases, "paste inside an item renumbers a list that ends over 200 lines below",
            "1. ‸\n" + TabNumberedRows(250, "", 2, false), "1. x\n2. y‸\n" + TabNumberedRows(250, "", 3, false),
            delegate(TextDocument document, int start, int length) {
                var result = new CommandResult { SelectionStart = start + "x\n2. y".Length };
                result.Add(start, length, "x\n2. y");
                MarkdownStructuralInput.RenumberAfterPaste(document, result, "1. ");
                return result;
            });
    }

    static Func<TextDocument, int, int, CommandResult> WholeItemPaste(string payload, string prefix) {
        return delegate(TextDocument document, int start, int length) {
            var result = new CommandResult { SelectionStart = start + payload.Length };
            result.Add(start, length, payload);
            MarkdownStructuralInput.RenumberAfterPaste(document, result, prefix, -1, -1, true);
            return result;
        };
    }

    static List<InputCase> BuildCases() {
        List<InputCase> cases = new List<InputCase>();

        // Enter: bullet items keep the character and the indentation.
        Add(cases, "enter bullet end", "- a‸", "- a\n- ‸", EnterKey());
        Add(cases, "enter bullet middle", "- a‸bc", "- a\n- ‸bc", EnterKey());
        Add(cases, "enter bullet at body start", "- ‸abc", "- \n- ‸abc", EnterKey());
        Add(cases, "enter bullet empty item", "- ‸", "‸", EnterKey());
        Add(cases, "enter star bullet", "* a‸", "* a\n* ‸", EnterKey());
        Add(cases, "enter plus bullet", "+ a‸", "+ a\n+ ‸", EnterKey());
        Add(cases, "enter indented bullet", "  - a‸", "  - a\n  - ‸", EnterKey());
        Add(cases, "enter tab indented bullet", "\t- a‸", "\t- a\n\t- ‸", EnterKey());
        Add(cases, "enter bullet CRLF", "- a‸\r\nb", "- a\r\n- ‸\r\nb", EnterKey());
        // A marker's separator may be a tab, exactly like MarkdownCommands.ParsePrefix reads it;
        // before, the line looked like a paragraph and Enter wrote no continuation at all.
        Add(cases, "enter bullet with tab separator", "-\titem‸", "-\titem\n- ‸", EnterKey());
        Add(cases, "enter quoted bullet with tab separator", ">\t- item‸", ">\t- item\n>\t- ‸", EnterKey());
        Add(cases, "enter task with tab separator", "- [ ]\titem‸", "- [ ]\titem\n- [ ] ‸", EnterKey());

        // Enter: task items always continue unchecked with the same indentation.
        Add(cases, "enter task unchecked", "- [ ] a‸", "- [ ] a\n- [ ] ‸", EnterKey());
        Add(cases, "enter task checked", "- [x] a‸", "- [x] a\n- [ ] ‸", EnterKey());
        Add(cases, "enter task uppercase X", "- [X] a‸", "- [X] a\n- [ ] ‸", EnterKey());
        Add(cases, "enter task empty", "- [ ] ‸", "‸", EnterKey());
        Add(cases, "R5-13 Enter continues a task with mixed marker separators",
            "- \t[X]  task‸", "- \t[X]  task\n- [ ] ‸", EnterKey());
        Add(cases, "R5-13 Enter exits an empty task with multiple separators", "-  [ ]  ‸", "‸", EnterKey());
        Add(cases, "R5-13 Backspace strips a task and all its separators", "-  [ ] \t‸task", "‸task", BackspaceKey());
        Add(cases, "R5-13 Backspace on an ordered prefix preserves bracket text", "1)  ‸[x] item", "‸[x] item", BackspaceKey());
        Add(cases, "enter task without trailing space", "- [x]‸", "‸", EnterKey());
        Add(cases, "enter nested empty bullet outdents", "- a\n  - ‸", "- a\n- ‸", EnterKey());
        Add(cases, "enter nested empty task outdents", "- a\n  - [ ] ‸", "- a\n- [ ] ‸", EnterKey());
        Add(cases, "BH-17 enter empty child lifts to the numbered parent's level", "1. a\n   1. ‸", "1. a\n2. ‸", EnterKey());
        Add(cases, "BH-17 enter empty child maps the caret through a wider number", "9. a\r\n   1. ‸\r\n10. b",
            "9. a\r\n10. ‸\r\n11. b", EnterKey());
        // The box ends at "]": the screen draws "- [ ]x" as a task, so Enter, Tab and Backspace
        // read the same marker (bughunt2 insert 11) instead of treating the line as a bullet.
        Add(cases, "enter task without a space before its text", "- [ ]x‸", "- [ ]x\n- [ ] ‸", EnterKey());
        Add(cases, "enter task CRLF", "- [ ] a‸\r\nb", "- [ ] a\r\n- [ ] ‸\r\nb", EnterKey());

        // Enter: ordered items increase and renumber the following items.
        Add(cases, "enter ordered end", "1. a‸", "1. a\n2. ‸", EnterKey());
        Add(cases, "enter ordered middle", "2. a‸b", "2. a\n3. ‸b", EnterKey());
        Add(cases, "enter ordered multi digit", "9. a‸", "9. a\n10. ‸", EnterKey());
        Add(cases, "enter ordered renumbers following", "1. a‸\n1. b\n1. c", "1. a\n2. ‸\n3. b\n4. c", EnterKey());
        Add(cases, "enter ordered continues across one blank line", "1. a‸\n1. b\n\n1. c", "1. a\n2. ‸\n3. b\n\n4. c", EnterKey());
        Add(cases, "enter ordered stops renumbering at ideographic space text",
            "1. a‸\n1. b\n\u3000\n1. c", "1. a\n2. ‸\n3. b\n\u3000\n1. c", EnterKey());
        Add(cases, "enter ordered stops at other indent", "1. a‸\n  1. b", "1. a\n2. ‸\n  1. b", EnterKey());
        Add(cases, "enter ordered fixes following numbers", "1. a‸\n2. b\n3. c", "1. a\n2. ‸\n3. b\n4. c", EnterKey());
        Add(cases, "enter ordered keeps paren separator", "1) a‸", "1) a\n2) ‸", EnterKey());
        Add(cases, "enter ordered after larger number", "3. a‸\n4. b", "3. a\n4. ‸\n5. b", EnterKey());
        Add(cases, "R5-07 Enter stops renumbering at a same-level bullet",
            "1. a‸\n- note\n1. b", "1. a\n2. ‸\n- note\n1. b", EnterKey());
        Add(cases, "R5-07 Enter crosses a nested bullet but stops at a same-level task",
            "> 1. a‸\n>    - child\n> 1. b\n> - [ ] note\n> 1. c",
            "> 1. a\n> 2. ‸\n>    - child\n> 3. b\n> - [ ] note\n> 1. c", EnterKey());
        Add(cases, "R5-07 Shift+Tab starts a separate ordered run after a bullet",
            "1. a\n- note\n  1. b‸", "1. a\n- note\n1. b‸", TabKey(true));
        Add(cases, "enter ordered renumbers siblings only up to a same-indent bullet", "1. a‸\n1. b\n- c\n1. d", "1. a\n2. ‸\n3. b\n- c\n1. d", EnterKey());
        // A nested item between the new item and the later siblings does not end the run: the
        // siblings after it are renumbered too, so the level never shows the same number twice
        // (bughunt2 insert 4).
        Add(cases, "enter ordered renumber past a nested item", "1. a‸\n   - child\n2. b",
            "1. a\n2. ‸\n   - child\n3. b", EnterKey());
        Add(cases, "enter ordered renumber past two nested items", "1. a‸\n   - one\n      - two\n2. b",
            "1. a\n2. ‸\n   - one\n      - two\n3. b", EnterKey());
        Add(cases, "enter ordered CRLF", "1. a‸\r\n1. b", "1. a\r\n2. ‸\r\n3. b", EnterKey());
        Add(cases, "enter empty ordered item", "1. ‸\n1. b", "‸\n1. b", EnterKey());

        // Enter: quote lines repeat the quote prefix, then the list rules.
        Add(cases, "enter quote end", "> a‸", "> a\n> ‸", EnterKey());
        Add(cases, "enter quote middle", "> a‸b", "> a\n> ‸b", EnterKey());
        Add(cases, "enter nested quote", "> > a‸", "> > a\n> > ‸", EnterKey());
        Add(cases, "enter quote without space", ">a‸", ">a\n>‸", EnterKey());
        Add(cases, "enter quote with heading", "> # t‸", "> # t\n> ‸", EnterKey());
        Add(cases, "enter caret inside quote prefix", "> ‸> a", null, EnterKey());
        Add(cases, "enter caret before quote space", ">‸ a", null, EnterKey());

        // Enter on an empty quote line leaves the quote: the line loses its prefix and nothing is
        // inserted, so the heading the user types next is outside the quote.
        Add(cases, "enter empty quote leaves the quote", "> ‸", "‸", EnterKey());
        Add(cases, "enter empty quote CRLF leaves the quote", "> ‸\r\nb", "‸\r\nb", EnterKey());
        Add(cases, "enter quote without space leaves the quote", ">‸", "‸", EnterKey());
        Add(cases, "enter nested empty quote leaves one level", "> > ‸", "> ‸", EnterKey());
        Add(cases, "enter indented empty quote keeps the line indent", "  > ‸", "  ‸", EnterKey());
        Add(cases, "enter empty quote at column zero still makes room", "‸> ", null, EnterKey());
        Add(cases, "enter empty quote inside a fence stays literal", "```\n> ‸\n```", "```\n> \n‸\n```", EnterKey());

        // Enter: quoted lists.
        Add(cases, "enter quoted bullet", "> - a‸", "> - a\n> - ‸", EnterKey());
        Add(cases, "enter quoted ordered renumbers", "> 1. a‸\n> 1. b", "> 1. a\n> 2. ‸\n> 3. b", EnterKey());
        Add(cases, "enter quoted ordered renumbers its own level only", "> 1. a‸\n>   1. b", "> 1. a\n> 2. ‸\n>   1. b", EnterKey());
        Add(cases, "enter quoted task", "> - [ ] a‸", "> - [ ] a\n> - [ ] ‸", EnterKey());
        Add(cases, "enter quoted ordered after quoted backticks continues the list",
            "> ```\n> x\n> 1. a‸", "> ```\n> x\n> 1. a\n> 2. ‸", EnterKey());
        Add(cases, "enter quoted ordered after quoted dollars continues the list",
            "> $$\n> x\n> 1. a‸", "> $$\n> x\n> 1. a\n> 2. ‸", EnterKey());
        // An empty quoted list item drops its marker first; the next Enter takes the quote.
        Add(cases, "enter quoted empty bullet removes the list marker", "> - ‸", "> ‸", EnterKey());
        Add(cases, "enter quoted empty ordered removes the list marker", "> 5. ‸", "> ‸", EnterKey());
        Add(cases, "enter quoted empty task removes the list marker", "> - [ ] ‸", "> ‸", EnterKey());
        Add(cases, "enter nested quoted empty bullet keeps the outer quote", "> > - ‸", "> > ‸", EnterKey());

        // Enter: plain lines and the column zero escape.
        Add(cases, "enter plain line", "abc‸", null, EnterKey());
        Add(cases, "enter treats ideographic space after a dash as text", "-\u3000item‸", null, EnterKey());
        Add(cases, "enter treats ideographic space after a number as text", "1.\u3000item‸", null, EnterKey());
        Add(cases, "enter empty document", "‸", null, EnterKey());
        Add(cases, "enter indented plain line", "  abc‸", null, EnterKey());
        Add(cases, "enter heading line", "# t‸", null, EnterKey());
        Add(cases, "enter list at column zero", "‸- a", null, EnterKey());
        Add(cases, "enter quote at column zero", "‸> a", null, EnterKey());
        Add(cases, "enter caret inside bullet marker", "-‸ a", null, EnterKey());
        Add(cases, "enter caret inside task box", "- [‸ ] a", null, EnterKey());
        // The box is already part of ListEnd: a body that starts with "[a]" is text, not a second box.
        Add(cases, "enter task body starting with brackets", "- [ ] [a‸] b", "- [ ] [a\n- [ ] ‸] b", EnterKey());

        // Enter inside a marker run splits at the run's outer edge, so "**굵게**" stays one
        // pair on one line (H9). A heading's own prefix is not a marker run.
        Add(cases, "enter inside opening bold run", "# *‸*굵게** *기울임*", "# \n‸**굵게** *기울임*", EnterKey());
        Add(cases, "enter inside closing bold run", "# **굵게*‸* *기울임*", "# **굵게**\n‸ *기울임*", EnterKey());
        Add(cases, "enter inside closing bold run CRLF", "# **굵게*‸* *기울임*\r\nx", "# **굵게**\r\n‸ *기울임*\r\nx", EnterKey());
        Add(cases, "enter inside closing strike run", "~~b~‸~", "~~b~~\n‸", EnterKey());
        Add(cases, "enter inside literal marker run takes the nearer edge", "a*‸*b", "a**\n‸b", EnterKey());
        Add(cases, "enter inside marker run in a fence stays literal", "```\n*‸*a**\n```", "```\n*\n‸*a**\n```", EnterKey());
        // A lone literal marker followed by whitespace stays where the caret is: plain Enter
        // splits like the editor's own key (the bullet marker case "-‸ a" above is the same
        // shape), and only the cell's "<br>" Enter asks for the single-marker edge
        // (MarkdownTableCommands.EnterInCell passes singleMarkerEdge: true). A marker that can
        // close (content before it) and a multi-character run keep the split at the run's edge.
        Add(cases, "enter after lone star before a space keeps the split", "x *‸ y", null, EnterKey());
        Add(cases, "enter after a closer star keeps the split", "x*‸ y", null, EnterKey());
        Add(cases, "enter after a bold run keeps the split", "x**‸ y", null, EnterKey());

        // Enter: fenced code keeps only the leading whitespace.
        Add(cases, "enter in fence repeats indent", "```\n  abc‸\n```", "```\n  abc\n  ‸\n```", EnterKey());
        Add(cases, "enter in fence at line start", "```\n‸  abc\n```", null, EnterKey());
        Add(cases, "enter in fence at indent end", "```\n  ‸abc\n```", "```\n  \n  ‸abc\n```", EnterKey());
        Add(cases, "enter in tilde fence", "~~~\na‸\n~~~", "~~~\na\n‸\n~~~", EnterKey());
        Add(cases, "enter after closed fence uses list", "```\na\n```\n- b‸", "```\na\n```\n- b\n- ‸", EnterKey());
        Add(cases, "enter in fence does not continue list", "```\n- a‸\n```", "```\n- a\n‸\n```", EnterKey());
        Add(cases, "enter in fence does not continue quote", "```\n> a‸\n```", "```\n> a\n‸\n```", EnterKey());
        Add(cases, "enter on fence line is plain", "‸```", "\n‸```", EnterKey());
        Add(cases, "enter in fence CRLF", "```\r\n  a‸\r\n```", "```\r\n  a\r\n  ‸\r\n```", EnterKey());

        // Enter: E0 replaces a selection, then continues the line.
        Add(cases, "enter selection plain line", "a«b»c", "a\n‸c", EnterKey());
        Add(cases, "enter selection in bullet", "- a«b»c", "- a\n- ‸c", EnterKey());
        Add(cases, "enter selection to bullet end", "- a«bc»", "- a\n- ‸", EnterKey());
        Add(cases, "enter selection in quote", "> a«b»c", "> a\n> ‸c", EnterKey());
        Add(cases, "enter selection in ordered item", "1. a«b»c\n1. d", "1. a\n2. ‸c\n3. d", EnterKey());
        Add(cases, "enter selection at list column zero", "«- a»", "\n‸", EnterKey());
        Add(cases, "enter selection in bullet CRLF", "- a«b»\r\nc", "- a\r\n- ‸\r\nc", EnterKey());
        Add(cases, "enter whole plain line selection", "«abc»", "\n‸", EnterKey());
        Add(cases, "enter multi line selection", "- a«b\nc»d", "- a\n- ‸d", EnterKey());
        Add(cases, "enter selection to the next bullet keeps one marker", "- a«b\n»- c", "- a\n- ‸c", EnterKey());
        Add(cases, "enter selection to the next task keeps its box", "- [ ] a«b\r\n»- [x] c", "- [ ] a\r\n- [x] ‸c", EnterKey());
        Add(cases, "enter selection to a later number keeps one marker", "1. x«x\n2. a\n»3. y\n4. z", "1. x\n2. ‸y\n3. z", EnterKey());
        Add(cases, "enter selection to a later two digit number keeps one marker", "9. x«x\n10. a\n»11. y", "9. x\n10. ‸y", EnterKey());
        Add(cases, "enter selection to a one digit shorter number moves the caret with it", "1. x«x\n»10. y", "1. x\n2. ‸y", EnterKey());
        Add(cases, "enter selection past the next marker still continues the list", "1. x«x\n2. »y\n3. z", "1. x\n2. ‸y\n3. z", EnterKey());
        Add(cases, "enter selection to a nested item keeps its level", "1. a«b\n   - x\n»   - c\n2. d", "1. a\n   - ‸c\n2. d", EnterKey());
        Add(cases, "enter selection to the next quote line keeps one marker", "> a«b\n»> c", "> a\n> ‸c", EnterKey());
        Add(cases, "enter selection to a quoted bullet keeps its quote", "> - a«b\n> »- c", "> - a\n> - ‸c", EnterKey());
        Add(cases, "enter selection in task", "- [ ] a«b»c", "- [ ] a\n- [ ] ‸c", EnterKey());
        Add(cases, "enter selection in quote CRLF", "> a«b»c\r\nz", "> a\r\n> ‸c\r\nz", EnterKey());
        Add(cases, "enter selection in fence", "```\n  a«b»c\n```", "```\n  a\n  ‸c\n```", EnterKey());

        // Tab: one indent unit before the marker of every touched list line.
        Add(cases, "tab bullet", "- a‸", "  - a‸", TabKey(false));
        Add(cases, "tab bullet at line start", "‸- a", "  ‸- a", TabKey(false));
        Add(cases, "tab star bullet", "* a‸", "  * a‸", TabKey(false));
        Add(cases, "tab plus bullet", "+ a‸", "  + a‸", TabKey(false));
        Add(cases, "tab keeps two space unit", "  - a‸", "    - a‸", TabKey(false));
        Add(cases, "tab uses existing tab", "\t- a‸", "\t\t- a‸", TabKey(false));
        Add(cases, "tab ordered first in list becomes one", "5. a‸", "  1. a‸", TabKey(false));
        Add(cases, "tab ordered starts at one after a same-indent bullet", "    - x\n  3. a‸", "    - x\n    1. a‸", TabKey(false));
        Add(cases, "tab ordered after shallower bullet becomes one", "- x\n5. a‸", "- x\n  1. a‸", TabKey(false));
        Add(cases, "tab task", "  - [ ] a‸", "    - [ ] a‸", TabKey(false));
        Add(cases, "BH-09 tab under task uses only the bullet width", "- [ ] a\n- [ ] b‸", "- [ ] a\n  - [ ] b‸", TabKey(false));
        Add(cases, "BH-09 tab under checked task without checkbox separator", "* [X]a\n- b‸", "* [X]a\n  - b‸", TabKey(false));
        Add(cases, "BH-18 tab keeps the caret before LF when the marker shrinks", "9. x\n10. y‸\n11. z",
            "9. x\n   1. y‸\n10. z", TabKey(false));
        Add(cases, "BH-18 tab keeps the caret before CRLF when the marker shrinks", "9. x\r\n10. y‸\r\n11. z",
            "9. x\r\n   1. y‸\r\n10. z", TabKey(false));
        Add(cases, "BH-18 tab keeps the marker and body selected, not the new indentation", "9. x\n«10. y»\n11. z",
            "9. x\n   «1. y»\n10. z", TabKey(false));
        Add(cases, "tab empty task", "  - ‸", "    - ‸", TabKey(false));
        Add(cases, "tab multi line selection", "«- a\n- b»", "  «- a\n  - b»", TabKey(false));
        Add(cases, "tab selection ending at line start excludes next", "«- a\n»- b", "  «- a\n»- b", TabKey(false));
        Add(cases, "tab ordered multi line renumbers in order", "«1. a\n1. b»", "  «1. a\n  2. b»", TabKey(false));
        // The moved lines of one level number as one block, in document order, and the block
        // restarts at 1 at its new level (bughunt2 insert 3), like Word.
        Add(cases, "tab ordered multi line numbers as one block", "«3. a\n4. b»", "  «1. a\n  2. b»", TabKey(false));
        Add(cases, "tab ordered multi line numbers three as one block", "«7. a\n8. b\n9. c»",
            "  «1. a\n  2. b\n  3. c»", TabKey(false));
        Add(cases, "tab ordered multi line joins an existing run", "  1. x\n«1. a\n1. b»",
            "  1. x\n  «2. a\n  3. b»", TabKey(false));
        Add(cases, "tab ordered multi line skips a nested item", "«1. a\n   - child\n2. b»",
            "  «1. a\n     - child\n  2. b»", TabKey(false));
        // R2-04: the former per-anchor windows emitted duplicate edits on these 202 rows.
        string repeated = TabNumberedRows(202, "", 1, true);
        string nested = TabNumberedRows(202, "  ", 1, true);
        Add(cases, "R2-04 Tab renumbers the 202-item destination once", "«" + repeated + "»",
            "  «" + TabNumberedRows(202, "  ", 1, false).Substring(2) + "»", TabKey(false));
        Add(cases, "R2-04 Shift+Tab joins 202 items to the parent run once", "1. parent\n«" + nested + "»",
            "1. parent\n«" + TabNumberedRows(202, "", 2, false) + "»", TabKey(true));
        Add(cases, "R2-04 Tab renumbers the old run once when two of 203 items move",
            "1. row\n«2. row\n3. row»\n" + TabNumberedRows(200, "", 4, false),
            "1. row\n   «1. row\n   2. row»\n" + TabNumberedRows(200, "", 2, false), TabKey(false));
        Add(cases, "R2-04 renumbers a level that both loses and gains items only once",
            "1. parent\n   7. «child\n2. moved»\n   4. stays\n   9. tail",
            "1. parent\n     1. «child\n   1. moved»\n   2. stays\n   3. tail", TabKey(false));
        Add(cases, "R3-05 Tab does not merge child runs across a moved parent",
            "  1. «A\n1. Mid\n  1. B»", "    1. «A\n  1. Mid\n    1. B»", TabKey(false));
        Add(cases, "R3-05 Shift+Tab does not merge child runs across a moved parent",
            "1. Parent\n  1. Stays\n    1. «A\n  1. Mid\n    1. B»",
            "1. Parent\n  1. Stays\n  2. «A\n2. Mid\n  1. B»", TabKey(true));
        Add(cases, "R3-05 the departing anchor itself separates the old child runs",
            "1. Parent\n  1. A\n  2. Mid‸\n  1. B", "1. Parent\n  1. A\n2. Mid‸\n  1. B", TabKey(true));
        string longRows = TabNumberedRows(450, "", 7, false);
        string longNested = TabNumberedRows(450, "  ", 7, false);
        Add(cases, "R2-04 over-budget Tab indents without changing any markers", "«" + longRows + "»",
            "  «" + longNested.Substring(2) + "»", TabKey(false));
        Add(cases, "R2-04 over-budget Shift+Tab outdents without changing any markers", "«" + longNested + "»",
            "«" + longRows + "»", TabKey(true));
        Add(cases, "tab keeps selection inside line", "- «a»", "  - «a»", TabKey(false));
        Add(cases, "tab quoted bullet", "> - a‸", ">   - a‸", TabKey(false));
        // A quoted ordered item restarts at 1 at its new level, exactly like an unquoted one
        // (the reported "> 1. a" / "> 2. b" Enter then Tab showed "3.").
        Add(cases, "tab quoted ordered first in list becomes one", "> 5. a‸", ">   1. a‸", TabKey(false));
        Add(cases, "tab quoted ordered empty item becomes one", "> 1. a\n> 2. ‸", "> 1. a\n>    1. ‸", TabKey(false));
        Add(cases, "R5-06 Tab reaches the quoted parent's content column", "> 1. a\n> 3. b‸", "> 1. a\n>    1. b‸", TabKey(false));
        Add(cases, "R5-06 Tab reaches a wider marker inside a nested quote",
            "  > > 10. a\r\n  > > 11. b‸", "  > > 10. a\r\n  > >     1. b‸", TabKey(false));
        Add(cases, "R5-06 Shift+Tab lifts to the quoted owner's marker column",
            "  > > 10. a\r\n  > >     1. b‸", "  > > 10. a\r\n  > > 11. b‸", TabKey(true));
        Add(cases, "R5-06 Tab counts all separator columns but not the checkbox",
            "> -  [ ] a\n> - b‸", "> -  [ ] a\n>    - b‸", TabKey(false));
        Add(cases, "R5-06 Tab does not use the width of a marker in another quote level",
            "> > 10. a\n> 1. b‸", "> > 10. a\n>   1. b‸", TabKey(false));
        // A moved ordered item's new level starts at 1 unless it joins an existing run.
        Add(cases, "tab quoted ordered beside same level sibling continues the run", ">   7. x\n> 3. a‸", ">   7. x\n>   8. a‸", TabKey(false));
        // An item moved into a deeper level of the quote is the first there.
        Add(cases, "tab quoted nested ordered restarts at one", ">   3. a‸", ">     1. a‸", TabKey(false));
        Add(cases, "tab bullet CRLF", "- a‸\r\n- b", "  - a‸\r\n- b", TabKey(false));
        Add(cases, "tab bullet with tab separator", "-\titem‸", "  -\titem‸", TabKey(false));
        Add(cases, "tab multi line CRLF", "«- a\r\n- b»", "  «- a\r\n  - b»", TabKey(false));
        Add(cases, "tab plain line not handled", "plain‸", null, TabKey(false));
        Add(cases, "tab mixed selection not handled", "«- a\nplain»", null, TabKey(false));
        Add(cases, "tab quote line not handled", "> a‸", null, TabKey(false));
        Add(cases, "tab in fence not handled", "```\n- a‸\n```", null, TabKey(false));

        // Shift+Tab: one indent unit off every touched line; no indent means no edit.
        Add(cases, "shift tab removes two spaces", "  - a‸", "- a‸", TabKey(true));
        Add(cases, "shift tab removes two of four", "    - a‸", "  - a‸", TabKey(true));
        Add(cases, "shift tab removes one space", " - a‸", "- a‸", TabKey(true));
        Add(cases, "shift tab removes tab", "\t- a‸", "- a‸", TabKey(true));
        Add(cases, "shift tab removes tab only", "\t  - a‸", "  - a‸", TabKey(true));
        AddNoEdits(cases, "shift tab without indent swallows", "- a‸", "- a‸", TabKey(true));
        Add(cases, "shift tab at indent end", "  ‸- a", "‸- a", TabKey(true));
        Add(cases, "shift tab multi line", "«  - a\n- b»", "«- a\n- b»", TabKey(true));
        Add(cases, "shift tab mixed tab and spaces", "«\t- a\n  - b»", "«- a\n- b»", TabKey(true));
        AddNoEdits(cases, "shift tab multi line without indent", "«- a\n- b»", "«- a\n- b»", TabKey(true));
        AddNoEdits(cases, "shift tab task without indent", "- [ ] ‸", "- [ ] ‸", TabKey(true));
        AddNoEdits(cases, "shift tab quoted bullet without indent", "> - a‸", "> - a‸", TabKey(true));
        // Item 9: the quoted item's own indentation sits after the quote prefix, so Shift+Tab
        // removes the unit there instead of doing nothing at column 0 and swallowing the key.
        Add(cases, "shift tab quoted bullet removes the unit after the quote",
            ">   - a‸", "> - a‸", TabKey(true));
        Add(cases, "shift tab quoted ordered removes the unit after the quote",
            ">   1. a‸", "> 1. a‸", TabKey(true));
        Add(cases, "shift tab quoted one space removes it", ">  - a‸", "> - a‸", TabKey(true));
        // The moved item changes level, so the numbered runs it leaves and joins stay consecutive
        // (the same J5 rule the unquoted levels use).
        Add(cases, "shift tab quoted list renumbers the joined level",
            "> 1. a\n>   3. b‸\n>   4. c", "> 1. a\n> 2. b‸\n>   4. c", TabKey(true));
        // J5: moving an ordered item changes levels, so the runs it leaves and joins stay
        // consecutive; the first number of each run is kept.
        Add(cases, "shift tab outdent renumbers the joined level", "3. 번호 둘\n  1. 하‸위", "3. 번호 둘\n4. 하‸위", TabKey(true));
        // A moved block numbers as one block at the level it joins, in document order
        // (bughunt2 insert 3), so Shift+Tab on several lines never leaves the same number twice.
        Add(cases, "shift tab ordered multi line numbers as one block", "«  3. a\n  4. b»",
            "«1. a\n2. b»", TabKey(true));
        Add(cases, "shift tab ordered multi line joins an existing run", "1. x\n«  5. a\n  9. b»",
            "1. x\n«2. a\n3. b»", TabKey(true));
        Add(cases, "shift tab outdent into a bullet run keeps its number", "- a\n  1. 하‸위", "- a\n1. 하‸위", TabKey(true));
        Add(cases, "shift tab outdent joins the top level run", "1. a\n  1. b\n  2. c‸", "1. a\n  1. b\n2. c‸", TabKey(true));
        Add(cases, "tab indent continues the new level run", "1. a\n   1. x\n2. b‸", "1. a\n   1. x\n   2. b‸", TabKey(false));
        Add(cases, "shift tab bullet CRLF", "  - a‸\r\nb", "- a‸\r\nb", TabKey(true));
        Add(cases, "shift tab removes indent on one line only", "«- a\n  - b»", "«- a\n- b»", TabKey(true));
        Add(cases, "RC-05 tab moves a selected child with its parent's step",
            "1. a\n«2. b\n   1. c»", "1. a\n   «1. b\n      1. c»", TabKey(false));
        Add(cases, "RC-05 tab moves selected children siblings with their parent's step",
            "1. a\n«2. b\n   1. c\n   2. d»", "1. a\n   «1. b\n      1. c\n      2. d»", TabKey(false));
        Add(cases, "RC-05 shift tab moves a selected grandchild with its parent",
            "- parent\n«  1. child\n     1. grandchild»", "- parent\n«1. child\n   1. grandchild»", TabKey(true));
        Add(cases, "RC-05 shift tab keeps equally indented selected siblings together",
            "1. Parent\n«    1. Apple\n    2. Pear»", "1. Parent\n«   1. Apple\n   2. Pear»", TabKey(true));
        Add(cases, "RC-05 tab nests a bullet under an ordered item at its content column",
            "1. parent\n- child‸", "1. parent\n   - child‸", TabKey(false));
        Add(cases, "RC-05 tab nests a task under an ordered item at its content column",
            "1. parent\n- [ ] task‸", "1. parent\n   - [ ] task‸", TabKey(false));
        Add(cases, "RC-05 tab nests a bullet under a two-digit ordered item",
            "10. parent\n- child‸", "10. parent\n    - child‸", TabKey(false));
        Add(cases, "RC-05 shift tab outdents a bullet nested under an ordered item cleanly",
            "1. parent\n   - child‸", "1. parent\n- child‸", TabKey(true));
        Add(cases, "RC-05 shift tab outdents a bullet nested under a two-digit ordered item cleanly",
            "10. parent\n    - child‸", "10. parent\n- child‸", TabKey(true));
        Add(cases, "shift tab in fence not handled", "```\n  - a‸\n```", null, TabKey(true));
        Add(cases, "shift tab plain line not handled", "  text‸", null, TabKey(true));

        AddOrderedRunCases(cases);

        // Backspace B1: caret at body start removes marker and task box.
        Add(cases, "backspace bullet marker", "- ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace indented bullet", "  - ‸item", "  ‸item", BackspaceKey());
        Add(cases, "backspace one space indented bullet", " - ‸item", " ‸item", BackspaceKey());
        Add(cases, "backspace task box", "- [ ] ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace checked task box", "- [x] ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace ordered marker", "12. ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace nine digit ordered marker", "123456789. ‸x", "‸x", BackspaceKey());
        Add(cases, "backspace empty bullet item", "- ‸", "‸", BackspaceKey());
        Add(cases, "backspace empty indented bullet item", "  - ‸", "  ‸", BackspaceKey());
        // Delete / Backspace that takes the line break after an ordered item: the items below keep counting (FormatAbuseProbe k).
        Add(cases, "delete joins the next ordered item and renumbers the rest", "1. a‸\n2. b\n3. c\n4. d", "1. a‸2. b\n2. c\n3. d", JoinOrderedKey(false));
        Add(cases, "backspace at an item start joins it and renumbers the rest", "1. a\n‸2. b\n3. c", "1. a‸2. b\n2. c", JoinOrderedKey(true));
        Add(cases, "delete joins a blank line and the run below keeps counting", "2. a\n3. b‸\n\n2. c", "2. a\n3. b‸\n4. c", JoinOrderedKey(false));
        Add(cases, "delete joins a plain line and the run below keeps counting", "1. a‸\n문단\n1. b", "1. a‸문단\n2. b", JoinOrderedKey(false));
        Add(cases, "delete renumbers the item's own level only", "1. a\n   1. x‸\n   2. y\n   3. z\n2. b", "1. a\n   1. x‸   2. y\n   2. z\n2. b", JoinOrderedKey(false));
        Add(cases, "delete renumbers quoted ordered items", "> 1. a‸\n> 2. b\n> 3. c", "> 1. a‸> 2. b\n> 2. c", JoinOrderedKey(false));
        string[] verbatimBlocks = new string[] { "<table><tr><td>a</td></tr></table>", "<pre>code</pre>", "$$x^2$$" };
        for (int i = 0; i < verbatimBlocks.Length; i++) {
            string block = verbatimBlocks[i];
            string back = "1. item\n‸" + block + "\n3. next";
            string forward = "1. item‸\n" + block + "\n3. next";
            AddNoEdits(cases, "R5-05 Backspace preserves " + block, back, back, JoinOrderedKey(true));
            AddNoEdits(cases, "R5-05 Delete preserves " + block, forward, forward, JoinOrderedKey(false));
        }
        AddNoEdits(cases, "R5-05 Delete keeps a multiline math opener even without renumbering",
            "1. item‸\r\n$$\r\nx\r\n$$", "1. item‸\r\n$$\r\nx\r\n$$", JoinOrderedKey(false));
        Add(cases, "ordered join leaves fence keys to the fence policy", "1. item‸\n```\ncode\n```\n3. next", null, JoinOrderedKey(false));
        Add(cases, "delete with nothing to renumber is left to the editor", "1. a‸\n2. b", null, JoinOrderedKey(false));
        Add(cases, "delete mid line is left to the editor", "1. ‸a\n2. b\n3. c", null, JoinOrderedKey(false));
        Add(cases, "delete after a bullet is left to the editor", "- a‸\n1. b\n2. c", null, JoinOrderedKey(false));
        Add(cases, "backspace at the first line is left to the editor", "‸1. a\n2. b", null, JoinOrderedKey(true));
        Add(cases, "delete inside a fence is left to the editor", "~~~\n1. a‸\n2. b\n3. c\n~~~", null, JoinOrderedKey(false));
        Add(cases, "backspace empty task item", "- [ ] ‸", "‸", BackspaceKey());
        Add(cases, "backspace quoted bullet marker", "> - ‸item", "> ‸item", BackspaceKey());
        Add(cases, "backspace bullet with tab separator", "-\t‸item", "‸item", BackspaceKey());
        Add(cases, "backspace quoted tab separator", ">\t‸item", "‸item", BackspaceKey());
        Add(cases, "backspace bullet marker CRLF", "- ‸a\r\nb", "‸a\r\nb", BackspaceKey());

        // Backspace B2: caret after indentation removes one indent unit.
        Add(cases, "backspace two space indent", "  ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace one space indent", " ‸item", "‸item", BackspaceKey());
        Add(cases, "backspace two of four spaces", "    ‸item", "  ‸item", BackspaceKey());
        Add(cases, "backspace tab indent", "\t‸item", "‸item", BackspaceKey());
        Add(cases, "backspace tab indent before spaces", "\t  ‸item", "  ‸item", BackspaceKey());
        Add(cases, "backspace space then tab removes one space", " \t‸x", "\t‸x", BackspaceKey());
        Add(cases, "backspace empty indented line", "  ‸", "‸", BackspaceKey());
        Add(cases, "backspace indent on plain line", "  ‸# t", "‸# t", BackspaceKey());
        Add(cases, "backspace indent before quote", "  ‸> a", "‸> a", BackspaceKey());
        Add(cases, "backspace indent CRLF", "  ‸a\r\nb", "‸a\r\nb", BackspaceKey());

        // Backspace B3: caret right after one quote level removes it.
        Add(cases, "backspace quote space", "> ‸abc", "‸abc", BackspaceKey());
        Add(cases, "backspace quote without space", ">‸abc", "‸abc", BackspaceKey());
        Add(cases, "backspace outer quote level", "> ‸> abc", "‸> abc", BackspaceKey());
        Add(cases, "backspace inner quote level", "> > ‸abc", "> ‸abc", BackspaceKey());
        Add(cases, "backspace only quote marker", ">‸", "‸", BackspaceKey());
        Add(cases, "backspace quote CRLF", "> ‸a\r\nb", "‸a\r\nb", BackspaceKey());

        // Backspace: caret elsewhere is left to the editor.
        Add(cases, "backspace inside list body", "- i‸tem", null, BackspaceKey());
        Add(cases, "backspace before list marker", "‸- item", null, BackspaceKey());
        Add(cases, "backspace at list body end", "- a‸", null, BackspaceKey());
        Add(cases, "table Enter splits padded double-backtick code at the shared raw ranges",
            "| h |\n| --- |\n| `` ab‸cd `` |", "| h |\n| --- |\n| ``ab``<br>``‸cd`` |",
            delegate(TextDocument document, int start, int length) {
                DocumentLine row = document.GetLineByOffset(start);
                return MarkdownTableCommands.EnterInCell(document, start, length, MarkdownLivePreview.SplitCells(document.GetText(row)));
            });
        Add(cases, "backspace inside quote body", "> a‸", null, BackspaceKey());
        Add(cases, "backspace removes exactly the second explicit quote marker and its tab", "  >>\t‸> text", "  >‸> text", BackspaceKey());
        Add(cases, "backspace after quote space", ">‸ abc", null, BackspaceKey());
        Add(cases, "backspace after indented list marker", "  ‸- item", null, BackspaceKey());
        Add(cases, "backspace inside plain line", "abc‸", null, BackspaceKey());
        Add(cases, "backspace at end of indented line", "  abc‸", null, BackspaceKey());
        Add(cases, "backspace in fence quote", "```\n> ‸a\n```", null, BackspaceKey());
        Add(cases, "backspace in fence indent", "```\n  ‸a\n```", null, BackspaceKey());
        Add(cases, "backspace in fence list", "```\n- ‸a\n```", null, BackspaceKey());
        // 11-06 user (forum report: after inserting a code block the closing ``` could not be
        // deleted). Basic-view key that would break a closed fence pair takes the block's two
        // fence lines and keeps every other line as plain text; detached raw views leave all of
        // these to the editor's ordinary character delete.
        Add(cases, "detached raw backspace at first code line stays ordinary", "```\n‸code\n```", null, BackspaceKey());
        Add(cases, "detached raw backspace at closing fence stays ordinary", "```\ncode\n```‸", null, BackspaceKey());
        Add(cases, "detached raw backspace after closing fence stays ordinary", "```\ncode\n```\n‸below", null, BackspaceKey());
        Add(cases, "backspace at the first code line takes the fence pair", "```\n‸code\n```",
            "‸code", BasicFenceBackspaceKey());
        Add(cases, "backspace at a line start right after a closing fence takes the pair",
            "```\ncode\n```\n‸below", "code\n‸below", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a closing fence takes the pair", "```\ncode\n```‸",
            "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of an opening fence takes the pair", "```‸\ncode\n```",
            "‸code", BasicFenceBackspaceKey());
        Add(cases, "backspace inside the closing fence run takes the pair", "```\ncode\n``‸`",
            "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace in an unclosed code block keeps the ordinary key", "```\n‸code", null, BasicFenceBackspaceKey());
        Add(cases, "backspace at a code line after a fence-like code line keeps the ordinary key",
            "```\n```inner\n‸code\n```", null, BasicFenceBackspaceKey());
        Add(cases, "delete at the end of a code line takes the fence pair", "```\ncode‸\n```",
            "code‸", FenceDeleteKey());
        Add(cases, "delete at the end of a closing fence takes the fence pair", "```\ncode\n```‸\nnext",
            "code\n‸next", FenceDeleteKey());
        Add(cases, "delete at the end of a line before an opening fence takes the pair", "text‸\n```\ncode\n```",
            "text‸\ncode", FenceDeleteKey());
        Add(cases, "delete inside a fence-like code line keeps the ordinary key", "```\n``‸`inner\ncode\n```", null, FenceDeleteKey());
        // More shapes of the same rule: the empty block, tilde and longer closing runs, CRLF, text
        // above the opener, the opener's marker run, and blocks far from the top of the document.
        Add(cases, "backspace at the end of an empty block's closing fence takes the block", "```\n```‸",
            "‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a tilde closing fence takes the pair", "~~~\ncode\n~~~‸",
            "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a longer closing fence takes the pair", "```\ncode\n````‸",
            "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a closing fence takes the pair CRLF", "```\r\ncode\r\n```‸",
            "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at an opening fence under text takes the pair", "text\n‸```\ncode\n```",
            "text\n‸code", BasicFenceBackspaceKey());
        Add(cases, "backspace at an opening fence under an empty line is left to the editor", "\n‸```\ncode\n```",
            null, BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a closing fence far down the document takes the pair",
            Rows(450) + "```\ncode\n```‸", Rows(450) + "code‸", BasicFenceBackspaceKey());
        Add(cases, "backspace at the end of a block longer than the old scan bound takes the pair",
            "```\n" + Rows(450) + "```‸", Rows(449) + "x‸", BasicFenceBackspaceKey());
        Add(cases, "delete inside the opening fence run takes the pair", "`‸``\ncode\n```",
            "‸code", FenceDeleteKey());
        Add(cases, "delete before the opening fence takes the pair", "‸```\ncode\n```",
            "‸code", FenceDeleteKey());
        Add(cases, "delete in an indented fence run uses the original marker column", "  ‸~~~ lang\ncode\n   ~~~~",
            "‸code", FenceDeleteKey());
        const string adjacentFences = "```\na\n```\n‸```\nb\n```";
        Add(cases, "R2-18 Delete selects the following fence pair", adjacentFences,
            "```\na\n```\n‸b", FenceDeleteKey());
        Add(cases, "R2-18 Backspace selects the preceding fence pair", adjacentFences,
            "a\n‸```\nb\n```", BasicFenceBackspaceKey());
        Add(cases, "delete inside the closing fence run takes the pair", "```\ncode\n`‸``",
            "code‸", FenceDeleteKey());
        Add(cases, "delete at the end of an opening fence takes the pair", "```‸\ncode\n```",
            "‸code", FenceDeleteKey());
        Add(cases, "delete at the end of an empty block's opening fence takes the block", "```‸\n```",
            "‸", FenceDeleteKey());
        Add(cases, "delete at the end of a code line takes the fence pair CRLF", "```\r\ncode‸\r\n```",
            "code‸", FenceDeleteKey());
        Add(cases, "delete at the end of a closing fence above a blank line is left to the editor",
            "```\ncode\n```‸\n\nnext", null, FenceDeleteKey());
        Add(cases, "delete at the end of an unclosed opening fence is left to the editor", "```‸\ncode",
            null, FenceDeleteKey());
        // A selection that touches one fence: the selected text and both fence lines of every
        // touched block go, the block's other lines stay as plain text. A selection that holds
        // both fences of a block is ordinary text for the editor (null here), and a fence still
        // being typed (no closer) is ordinary text too.
        Add(cases, "selection over the closing fence takes the pair", "```\ncode\n«```»",
            "code‸", FenceSelectionKey());
        Add(cases, "selection over the opening fence takes the pair", "«```»\ncode\n```",
            "‸code", FenceSelectionKey());
        Add(cases, "selection from code into the closing fence takes the pair", "```\nco«de\n```»",
            "co‸", FenceSelectionKey());
        Add(cases, "selection from the opening fence into code takes the pair", "«```\nco»de\n```",
            "‸de", FenceSelectionKey());
        Add(cases, "selection over the closing fence takes the pair CRLF", "```\r\ncode\r\n«```»",
            "code‸", FenceSelectionKey());
        Add(cases, "selection from one block into the next takes both pairs", "```\na«b\n```\ntext\n```\nc»d\n```",
            "a‸d", FenceSelectionKey());
        Add(cases, "selection of a whole block is ordinary text", "a\n«```\ncode\n```»\nb",
            null, FenceSelectionKey());
        Add(cases, "selection of the whole document is ordinary text", "«```\ncode\n```»",
            null, FenceSelectionKey());
        Add(cases, "selection inside the code text touches no fence", "```\n«cod»e\n```",
            null, FenceSelectionKey());
        Add(cases, "selection that ends where the closing fence line starts touches no fence", "```\n«code\n»```",
            null, FenceSelectionKey());
        Add(cases, "selection over an unclosed opening fence is ordinary text", "«```»\ncode",
            null, FenceSelectionKey());
        // A character of the info string is ordinary text, and a blank line may be joined: the
        // fence line keeps its shape either way, so the editor's own key still runs there.
        Add(cases, "backspace inside a fence info string is left to the editor", "```csharp‸", null, BackspaceKey());
        Add(cases, "backspace on a blank line after a closing fence is left to the editor",
            "```\ncode\n```\n‸\n", null, BackspaceKey());
        Add(cases, "backspace task box without a space", "- [x]‸done", "‸done", BackspaceKey());

        // Table outdent: one indent unit off every line of the table on the caret's line. The
        // list ends there, so the table (and the blank line after it) becomes top level.
        Add(cases, "table outdent two spaces", "- a\n  ‸| x | y |\n  | --- | --- |\n  | 1 | 2 |\n",
            "- a\n‸| x | y |\n| --- | --- |\n| 1 | 2 |\n", OutdentTableKey());
        Add(cases, "table outdent four spaces", "- a\n    ‸| x |\n    | --- |\n",
            "- a\n‸| x |\n| --- |\n", OutdentTableKey());
        Add(cases, "table outdent one tab", "- a\n\t‸| x |\n\t| --- |\n",
            "- a\n‸| x |\n| --- |\n", OutdentTableKey());
        Add(cases, "table outdent keeps caret inside the table", "- a\n  ‸| x | y |\n  | --- | --- |\n",
            "- a\n‸| x | y |\n| --- | --- |\n", OutdentTableKey());
        Add(cases, "table outdent from a body row", "- a\n  | x |\n  | --- |\n  | ‸1 |\n",
            "- a\n| x |\n| --- |\n| ‸1 |\n", OutdentTableKey());
        Add(cases, "table outdent CRLF", "- a\r\n  ‸| x |\r\n  | --- |\r\n",
            "- a\r\n‸| x |\r\n| --- |\r\n", OutdentTableKey());
        Add(cases, "table outdent takes the item's blank line with it", "- a\n  ‸| x |\n  | --- |\n  \n",
            "- a\n‸| x |\n| --- |\n\n", OutdentTableKey());
        Add(cases, "table outdent leaves a following block alone", "- a\n  ‸| x |\n  | --- |\n  \n  next\n",
            "- a\n‸| x |\n| --- |\n\n  next\n", OutdentTableKey());
        Add(cases, "table outdent at top level is not handled", "| x |\n| --- |\n| ‸1 |\n",
            null, OutdentTableKey());
        Add(cases, "table outdent of a plain pipe line is not handled", "- a\n  ‸| not a table |\n",
            null, OutdentTableKey());
        Add(cases, "table outdent outside a table is not handled", "- a\n  ‸text\n  | x |\n  | --- |\n",
            null, OutdentTableKey());
        Add(cases, "table outdent in fence is not handled", "```\n  ‸| x |\n  | --- |\n```\n",
            null, OutdentTableKey());

        Add(cases, "R6-20 product outdent removes a three-space ordered item's table indentation",
            "1. item\n   ‸| x |\n   | --- |\n", "1. item\n‸| x |\n| --- |\n", OutdentTableKey());
        Add(cases, "R6-20 product indent declines a quoted list owner",
            "> - item\n‸| x |\n| --- |\n", null, IndentTableKey());
        Add(cases, "table between parent and child content columns outdents from the parent",
            "10. parent\n    - child\n     ‸| x |\n     |---|", "10. parent\n    - child\n‸| x |\n|---|", OutdentTableKey());
        Add(cases, "table at the parent content column can indent under the child",
            "10. parent\n    - child\n    ‸| x |\n    |---|", "10. parent\n    - child\n      ‸| x |\n      |---|", IndentTableKey());

        // Table indent: one unit before every line so the table joins the item above it. The
        // blank line directly under the table joins too, so indent undoes outdent exactly.
        Add(cases, "table indent under a list item", "- a\n‸| x | y |\n| --- | --- |\n",
            "- a\n  ‸| x | y |\n  | --- | --- |\n", IndentTableKey());
        Add(cases, "table indent from a body row", "- a\n| x |\n| --- |\n| ‸1 |\n",
            "- a\n  | x |\n  | --- |\n  | ‸1 |\n", IndentTableKey());
        Add(cases, "table indent adds a second level", "- a\n  | x |\n  | --- |\n- b\n‸| y |\n| --- |\n",
            "- a\n  | x |\n  | --- |\n- b\n  ‸| y |\n  | --- |\n", IndentTableKey());
        // The unit follows the table line's own indentation, so an unindented table always
        // takes the two-space unit even when the item above is written with tabs.
        Add(cases, "table indent uses the table's own unit", "- a\n\t| x |\n\t| --- |\n- b\n‸| y |\n| --- |\n",
            "- a\n\t| x |\n\t| --- |\n- b\n  ‸| y |\n  | --- |\n", IndentTableKey());
        Add(cases, "table indent CRLF", "- a\r\n‸| x |\r\n| --- |\r\n",
            "- a\r\n  ‸| x |\r\n  | --- |\r\n", IndentTableKey());
        Add(cases, "table indent leaves a blank line with its own indent", "- a\n‸| x |\n| --- |\n  \nnext\n",
            "- a\n  ‸| x |\n  | --- |\n  \nnext\n", IndentTableKey());
        // A line with nothing on it stays empty: indenting it would leave two trailing spaces.
        Add(cases, "table indent leaves a truly empty line empty", "- a\n‸| x |\n| --- |\n\nnext\n",
            "- a\n  ‸| x |\n  | --- |\n\nnext\n", IndentTableKey());
        // The outdent and the indent are exact inverses of each other.
        Add(cases, "table indent inverts the outdent", "- a\n‸| x |\n| --- |\n  \nnext\n",
            "- a\n  ‸| x |\n  | --- |\n  \nnext\n", IndentTableKey());
        Add(cases, "table indent without a list above is not handled", "text\n‸| x |\n| --- |\n",
            null, IndentTableKey());
        // A table already at the item's content indent has no deeper list level: a second unit
        // would turn it into an indented code block, so the command declines (no-op).
        Add(cases, "table indent inside the item is a no-op", "- a\n  ‸| x |\n  | --- |\n",
            null, IndentTableKey());
        Add(cases, "table indent twice is a no-op", "- a\n    ‸| x |\n    | --- |\n",
            null, IndentTableKey());
        Add(cases, "table indent under a nested item is a no-op", "- a\n  - b\n    ‸| x |\n    | --- |\n",
            null, IndentTableKey());
        // The ready check uses the same header + delimiter rule as MarkdownTableCommands and the
        // renderer (one cell each here), so the short one-dash delimiter cells a table command
        // accepts also identify a table here. A delimiter row with more cells than its header is
        // not a table for the renderer, and neither parser takes it for one.
        Add(cases, "table indent of a one-dash delimiter table", "- a\n‸| x |\n|-|\n",
            "- a\n  ‸| x |\n  |-|\n", IndentTableKey());
        Add(cases, "table outdent of a colon delimiter table", "- a\n  ‸| x |\n  |:-:|\n",
            "- a\n‸| x |\n|:-:|\n", OutdentTableKey());
        Add(cases, "table indent of a single colon table", "- a\n‸| x |\n|:-|\n",
            "- a\n  ‸| x |\n  |:-|\n", IndentTableKey());
        Add(cases, "table indent above a blank line still joins the list", "- a\n\n‸| x |\n| --- |\n",
            "- a\n\n  ‸| x |\n  | --- |\n", IndentTableKey());
        Add(cases, "table indent skips blank lines to the list", "- a\n\n\n‸| x |\n| --- |\n",
            "- a\n\n\n  ‸| x |\n  | --- |\n", IndentTableKey());
        Add(cases, "table indent outside a table is not handled", "- a\n‸text\n| x |\n| --- |\n",
            null, IndentTableKey());
        Add(cases, "table indent of a plain pipe line is not handled", "- a\n‸| not a table |\n",
            null, IndentTableKey());
        Add(cases, "table indent in fence is not handled", "```\n- a\n‸| x |\n| --- |\n```\n",
            null, IndentTableKey());

        // Tab/Shift+Tab inside a table are cell navigation: the next/previous cell of the row (or
        // the first/last cell of the neighbour row) is selected, and the table never moves. These
        // navigation cases compare the selection only (the table-end Tab below is the one edit).
        AddNoEdits(cases, "tab in a table selects the next cell", "- a\n  | x‸ | y |\n  | --- | --- |\n",
            "- a\n  | x | «y» |\n  | --- | --- |\n", TabKey(false));
        AddNoEdits(cases, "tab at the line indentation enters the first cell", "- a\n‸  | x | y |\n  | --- | --- |\n",
            "- a\n  | «x» | y |\n  | --- | --- |\n", TabKey(false));
        AddNoEdits(cases, "shift tab in a table selects the previous cell", "- a\n  | x | ‸y |\n  | --- | --- |\n",
            "- a\n  | «x» | y |\n  | --- | --- |\n", TabKey(true));
        AddNoEdits(cases, "tab in a plain table cell is cell navigation", "| x‸ | y |\n| --- | --- |\n",
            "| x | «y» |\n| --- | --- |\n", TabKey(false));
        // Tab in the last cell of the table's last row appends one empty row and puts the caret in
        // its first cell (Word/Typora), with or without the row's trailing pipe; the row keeps the
        // table's own cell padding and the outer pipes the add-row command writes. A selection in
        // that cell is collapsed and the row added, so no selected text goes, and one result is one
        // undo entry (checked by the sequence below). Shift+Tab and Tab in any earlier row keep
        // their old cell move.
        Add(cases, "tab in the last cell of the last row appends a row",
            "| h | i |\n| --- | --- |\n| c | ‸d |",
            "| h | i |\n| --- | --- |\n| c | d |\n| ‸ |  |", TabKey(false));
        Add(cases, "tab at the table end without a trailing pipe appends a row",
            "| h | i |\n| --- | --- |\n| c | d‸",
            "| h | i |\n| --- | --- |\n| c | d\n| ‸ |  |", TabKey(false));
        Add(cases, "tab at the table end CRLF appends a row",
            "| a | b |\r\n|---|---|\r\n| c | d‸ |",
            "| a | b |\r\n|---|---|\r\n| c | d |\r\n| ‸ |  |", TabKey(false));
        // A table without the outer pipes keeps its own padding for the new row; the outer pipes
        // are the add-row command's own, because a padding-only row without them is not a row the
        // renderer keeps (and the caret could not type into it).
        Add(cases, "tab at the end of a table without outer pipes appends a row",
            "Name | Age\n--- | ---\nKim | 30‸",
            "Name | Age\n--- | ---\nKim | 30\n| ‸| |", TabKey(false));
        AddNoEdits(cases, "tab in the last cell of a middle row goes to the next row",
            "| a | b |\n|---|---|\n| c | ‸d |\n| e | f |",
            "| a | b |\n|---|---|\n| c | d |\n| «e» | f |", TabKey(false));
        AddNoEdits(cases, "shift tab in the last cell moves to the previous cell",
            "| h | i |\n| --- | --- |\n| c | ‸d |",
            "| h | i |\n| --- | --- |\n| «c» | d |", TabKey(true));
        // A selection in the last cell is collapsed and the row added: the selected text stays.
        Add(cases, "tab selection in the last cell appends a row",
            "| h | i |\n| --- | --- |\n| c | «d» |",
            "| h | i |\n| --- | --- |\n| c | d |\n| ‸ |  |", TabKey(false));
        Add(cases, "tab selection in the last cell without a trailing pipe appends a row",
            "| h | i |\n| --- | --- |\n| c | «d»",
            "| h | i |\n| --- | --- |\n| c | d\n| ‸ |  |", TabKey(false));
        // A selection inside a table is navigation too, whatever it covers. Tab must never reach
        // the editor's TabForward, which replaces the selected text (and the "|" in it) with one
        // tab and ends the table. Tab takes the cell after the selection end and Shift+Tab the
        // cell before the selection start; no case edits the document.
        AddNoEdits(cases, "tab multi cell selection moves after its end",
            "| «a | b» | c |\n|---|---|---|\n| 1 | 2 | 3 |",
            "| a | b | «c» |\n|---|---|---|\n| 1 | 2 | 3 |", TabKey(false));
        AddNoEdits(cases, "shift tab multi cell selection moves before its start",
            "| a | «b | c» |\n|---|---|---|\n| 1 | 2 | 3 |",
            "| «a» | b | c |\n|---|---|---|\n| 1 | 2 | 3 |", TabKey(true));
        AddNoEdits(cases, "tab partial cell selection moves to the next cell",
            "| a | b«c» | z |\n|---|---|---|\n| 1 | 2 | 3 |",
            "| a | bc | «z» |\n|---|---|---|\n| 1 | 2 | 3 |", TabKey(false));
        AddNoEdits(cases, "tab multi row selection moves to the next row",
            "| a | b |\n|---|---|\n| «1 | 2» |\n| 3 | 4 |",
            "| a | b |\n|---|---|\n| 1 | 2 |\n| «3» | 4 |", TabKey(false));
        // A selection that crosses the table from outside is swallowed: no edit, no move, and the
        // selection stays exactly as it was (Sol r2 #4). SwallowedTabKey also requires the swallowed
        // flag, the answer the live host returns untouched.
        AddNoEdits(cases, "tab selection covering a table writes nothing",
            "«head\n| a | b |\n| --- | --- |\n| 1 | 2 |\ntail»",
            "«head\n| a | b |\n| --- | --- |\n| 1 | 2 |\ntail»", SwallowedTabKey(false));
        // A selection that starts outside the table and ends in its last cell never appends a
        // row: the append belongs to the caret or to a selection inside that cell, so this key
        // writes nothing and keeps the selection.
        AddNoEdits(cases, "tab selection from a paragraph into the last cell does not append",
            "«hello\n| a | b |\n| --- | --- |\n| c | d» |",
            "«hello\n| a | b |\n| --- | --- |\n| c | d» |", SwallowedTabKey(false));
        // Sol r2 #4: Ctrl+A over a paragraph, a $$ block and a table that ends the document right
        // after its last "|" (no final newline). Both keys are swallowed with the selection kept.
        AddNoEdits(cases, "tab select all over a table ending the document is swallowed",
            "«para\n\n$$\nx\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2 |»",
            "«para\n\n$$\nx\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2 |»", SwallowedTabKey(false));
        AddNoEdits(cases, "shift tab select all over a table ending the document is swallowed",
            "«para\n\n$$\nx\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2 |»",
            "«para\n\n$$\nx\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2 |»", SwallowedTabKey(true));
        // Under GFM, an escaped "\|" is cell text (not a separator), so Tab lands on the next real
        // cell; an unescaped pipe inside a `code` span still splits cells, so Tab lands on the
        // split second cell.
        AddNoEdits(cases, "tab in a table skips an escaped pipe",
            "| a‸ \\| b | c |\n| --- | --- |\n| 1 | 2 |",
            "| a \\| b | «c» |\n| --- | --- |\n| 1 | 2 |", TabKey(false));
        AddNoEdits(cases, "tab in a table splits a raw pipe inside a code span",
            "| `x‸|y` | z |\n| --- | --- | --- |\n| 1 | 2 | 3 |",
            "| `x|«y`» | z |\n| --- | --- | --- |\n| 1 | 2 | 3 |", TabKey(false));
        // The delimiter row is structure, not a row: no cell move ever targets it, and a row's
        // trailing pipe leaves no phantom cell past its last real one. Shift+Tab from a body
        // row's first cell therefore reaches the last real header cell.
        AddNoEdits(cases, "shift tab from a body row skips the delimiter row",
            "a | b |\n--- | --- |\n1‸ | 2 |",
            "a | «b» |\n--- | --- |\n1 | 2 |", TabKey(true));
        AddNoEdits(cases, "shift tab from a body row skips the delimiter row CRLF",
            "a | b |\r\n--- | --- |\r\n1‸ | 2 |",
            "a | «b» |\r\n--- | --- |\r\n1 | 2 |", TabKey(true));
        AddNoEdits(cases, "shift tab from a body row skips the delimiter row with outer pipes",
            "| a | b |\n|---|---|\n| 1‸ | 2 |",
            "| a | «b» |\n|---|---|\n| 1 | 2 |", TabKey(true));
        AddNoEdits(cases, "tab from the header row steps over the delimiter row",
            "| a | b‸ |\n|---|---|\n| 1 | 2 |",
            "| a | b |\n|---|---|\n| «1» | 2 |", TabKey(false));
        // Header-only table: there is no body row below the delimiter yet, so Tab in the header's
        // last cell adds the first body row; a selection there is collapsed and the row added.
        Add(cases, "tab in a header-only table adds the first body row",
            "| a | b‸ |\n|---|---|",
            "| a | b |\n|---|---|\n| ‸ |  |", TabKey(false));
        Add(cases, "tab in a header-only table without outer pipes adds the first body row",
            "Name | Age‸\n--- | ---",
            "Name | Age\n--- | ---\n| ‸| |", TabKey(false));
        Add(cases, "tab selection in a header-only table adds the first body row",
            "| a | «b» |\n|---|---|",
            "| a | b |\n|---|---|\n| ‸ |  |", TabKey(false));
        // The delimiter row is structure, so Tab on it never appends: the raw view keeps the key
        // where it is (the live view steps to the row on the other side, SourceTab).
        AddNoEdits(cases, "tab in the last cell of a header-only delimiter row stays",
            "| a | b |\n|---|---‸|",
            "| a | b |\n|---|---‸|", TabKey(false));
        // A selection inside the table that cannot move rests on the key's own anchor: the
        // selection start for Shift+Tab (the selection end for Tab).
        AddNoEdits(cases, "shift tab selection at the table start collapses to its start",
            "| «a» | b |\n|---|---|",
            "| ‸a | b |\n|---|---|", TabKey(true));
        // Item 6: rows without the outer pipes are the same rows the renderer draws (GFM). The
        // command/structural parsers used to need a leading pipe, so these keys were dead here.
        AddNoEdits(cases, "tab in a table without outer pipes selects the next cell",
            "Name‸ | Age\n--- | ---\nKim | 30",
            "Name | «Age»\n--- | ---\nKim | 30", TabKey(false));
        AddNoEdits(cases, "shift tab in a table without outer pipes selects the previous cell",
            "Name | ‸Age\n--- | ---\nKim | 30",
            "«Name» | Age\n--- | ---\nKim | 30", TabKey(true));
        AddNoEdits(cases, "tab finds a table below a pipe paragraph",
            "see a | b\n| h | i |\n| --- | --- |\n| x‸ | y |",
            "see a | b\n| h | i |\n| --- | --- |\n| x | «y» |", TabKey(false));
        Add(cases, "table indent without outer pipes",
            "- a\n‸Name | Age\n--- | ---\nKim | 30\n",
            "- a\n  ‸Name | Age\n  --- | ---\n  Kim | 30\n", IndentTableKey());
        Add(cases, "table outdent without outer pipes",
            "- a\n  ‸Name | Age\n  --- | ---\n  Kim | 30\n",
            "- a\n‸Name | Age\n--- | ---\nKim | 30\n", OutdentTableKey());
        Add(cases, "table indent of a pipe paragraph over a rule is not handled",
            "- a\n‸a | b\n---\n", null, IndentTableKey());
        // A list item outside any table keeps the indent rule.
        Add(cases, "tab list item outside a table still indents", "- a‸\n", "  - a‸\n", TabKey(false));

        // Autoformat: the space that commits "-" / "*" / "+" / "N." rewrites the marker to the
        // form the writer emits (every bullet "- ", an ordered item "<value>. "). The space itself
        // is part of the same result, so these expect the space in the text and the caret after it.
        Add(cases, "autoformat star becomes canonical bullet", "*‸", "- ‸", AutoFormatKey());
        Add(cases, "autoformat plus becomes canonical bullet", "+‸", "- ‸", AutoFormatKey());
        Add(cases, "autoformat leading zero number", "007.‸", "7. ‸", AutoFormatKey());
        Add(cases, "autoformat two digit with a leading zero", "012.‸", "12. ‸", AutoFormatKey());
        Add(cases, "autoformat star CRLF document", "*‸\r\nnext", "- ‸\r\nnext", AutoFormatKey());
        // A real table cell never converts: the marker must be the whole text after the indent, and
        // in a cell a pipe always sits in front of it.
        Add(cases, "autoformat declines in a table cell", "‸| * |\n|---|\n", null, AutoFormatKey());
        Add(cases, "autoformat declines in a fenced block", "```\n*‸\n```", null, AutoFormatKey());
        // Already canonical (or not a list) text: the editor inserts the space itself.
        Add(cases, "autoformat leaves a canonical bullet alone", "-‸", null, AutoFormatKey());
        Add(cases, "autoformat leaves a canonical number alone", "1.‸", null, AutoFormatKey());
        Add(cases, "autoformat declines zero", "0.‸", null, AutoFormatKey());
        Add(cases, "autoformat declines ten digits", "1234567890.‸", null, AutoFormatKey());
        Add(cases, "autoformat declines a word before the marker", "a*‸", null, AutoFormatKey());
        Add(cases, "autoformat declines a bare number", "12‸", null, AutoFormatKey());
        Add(cases, "autoformat declines a lone digit", "1‸", null, AutoFormatKey());
        Add(cases, "autoformat declines with no marker", "word‸", null, AutoFormatKey());
        // An indented marker declines, like the basic view (the marker must be the whole text
        // before the caret, indentation included).
        Add(cases, "autoformat declines an indented marker", "  *‸", null, AutoFormatKey());

        // 2.6.0 leftover 1: the keys treat every verbatim block (front matter, <pre>, $$, HTML
        // table) like a fence: no list continuation, marker removal, indent or autoformat there.
        Add(cases, "verbatim: enter in front matter repeats only the indentation",
            "---\n  - a‸\n---\n\nbody", "---\n  - a\n  ‸\n---\n\nbody", EnterKey());
        Add(cases, "verbatim: enter in <pre> does not continue a list",
            "<pre>\n- a‸\n</pre>", "<pre>\n- a\n‸\n</pre>", EnterKey());
        Add(cases, "verbatim: enter in $$ does not continue a list",
            "$$\n- a‸\n$$", "$$\n- a\n‸\n$$", EnterKey());
        Add(cases, "verbatim: backspace after a marker in front matter is a plain delete",
            "---\n- ‸a\n---\n\nbody", null, BackspaceKey());
        Add(cases, "verbatim: tab on a front matter list line is a plain tab",
            "---\n- ‸a\n---\n\nbody", null, TabKey(false));
        // 2.6.1 regression: a selection from a table into a verbatim block (or back) must never
        // reach the editor's TabForward, which indents every selected line and breaks the rows.
        // The table is structure, so the key writes nothing and keeps the selection (Sol r2 #4).
        AddNoEdits(cases, "verbatim: tab from a table cell into a $$ block writes nothing",
            "| a | «b |\n| --- | --- |\n| 1 | 2 |\n\n$$\nx»\n$$",
            "| a | «b |\n| --- | --- |\n| 1 | 2 |\n\n$$\nx»\n$$", SwallowedTabKey(false));
        AddNoEdits(cases, "verbatim: shift tab from a $$ block into a table cell writes nothing",
            "$$\n«x\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2» |",
            "$$\n«x\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2» |", SwallowedTabKey(true));
        AddNoEdits(cases, "verbatim: tab from a table cell into a fenced block writes nothing",
            "| a | «b |\n| --- | --- |\n| 1 | 2 |\n\n```\ncode»\n```",
            "| a | «b |\n| --- | --- |\n| 1 | 2 |\n\n```\ncode»\n```", SwallowedTabKey(false));
        // Verbatim and ordinary lines without a table: swallowed too, so the opener keeps its column.
        AddNoEdits(cases, "verbatim: tab from a paragraph into a $$ block writes nothing",
            "«para\n\n$$\nx»\n$$", "«para\n\n$$\nx»\n$$", SwallowedTabKey(false));
        AddNoEdits(cases, "verbatim: shift tab from a $$ block into a paragraph writes nothing",
            "$$\n«x\n$$\npara»", "$$\n«x\n$$\npara»", SwallowedTabKey(true));
        // Unchanged: a selection wholly inside a verbatim block (even one that holds a sample
        // table) and a paragraph-only selection still go to the editor's own indent.
        Add(cases, "verbatim: tab over lines inside a $$ block is a plain tab",
            "$$\n«x\ny»\n$$", null, TabKey(false));
        Add(cases, "verbatim: tab over a sample table inside a fence is a plain tab",
            "```\n«x\n| a | b |\n| --- | --- |\n| 1 | 2 |»\n```", null, TabKey(false));
        Add(cases, "tab over paragraph lines is a plain tab", "«one\ntwo»", null, TabKey(false));
        Add(cases, "verbatim: autoformat declines inside <pre>",
            "<pre>\n*‸\n</pre>", null, AutoFormatKey());
        Add(cases, "verbatim: autoformat declines inside an HTML table block",
            "<table>\n*‸\n</table>", null, AutoFormatKey());

        return cases;
    }
}
public partial class MainWindow {
    internal static int VerifyStructuralInput(string outDir) { return MarkdownStructuralInputProbe.Run(outDir, delegate(Action<string,bool,string> check) { LiveAutoFormatProbe.Run(outDir, check); LiveTableSpaceProbe.Run(outDir, check); LiveTabStayProbe.Run(check); SourceBlockWarmupProbe.Run(check); }); }
}
internal static class SourceBlockWarmupProbe {
    const System.Reflection.BindingFlags Instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    internal static void Run(Action<string,bool,string> check) {
        if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
        var type = typeof(MainWindow);
        try {
            window.Show(); window.Left = -20000;
            window.SetMode(true);
            var toggle = (System.Windows.Controls.CheckBox)type.GetField("preview", Instance).GetValue(window);
            toggle.IsChecked = true;
            const int farLine = 100257;
            var text = new StringBuilder(farLine * 4);
            for (int i = 1; i <= farLine; i++) text.Append("- x\n");
            window.SetText(text.ToString());
            LongLineBench.Idle();
            toggle.IsChecked = true;
            LongLineBench.Idle();
            var editor = (SourceEditor)type.GetField("source", Instance).GetValue(window);
            var doc = editor.Document;
            var caches = (System.Runtime.CompilerServices.ConditionalWeakTable<TextDocument, MarkdownLivePreview.DetachedBlockCache>)
                typeof(MarkdownLivePreview).GetField("detachedCaches", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null);
            MarkdownLivePreview.DetachedBlockCache cache;
            bool before = caches.TryGetValue(doc, out cache) && cache.IsKnown(farLine);
            editor.CaretOffset = doc.GetLineByNumber(farLine).EndOffset;
            LongLineBench.Idle();
            bool after = caches.TryGetValue(doc, out cache) && cache.IsKnown(farLine);
            bool attached = (bool)type.GetProperty("LivePreviewAttached", Instance).GetValue(window, null);
            check("R6-18 detached Source View warms the far line before a structural key",
                toggle.IsChecked == true && !attached && editor.TextArea.Caret.Line == farLine && !before && after,
                "line=" + editor.TextArea.Caret.Line + ", before=" + before + ", after=" + after);
            int sigBroken = HtmlTableModel.TableCloseScanner.LineSignature("-- >");
            int sigClosed = HtmlTableModel.TableCloseScanner.LineSignature("-->");
            check("fb18r13-rest1 LineSignature distinguishes broken and closed html comment end",
                sigBroken != sigClosed, "broken=" + sigBroken + ", closed=" + sigClosed);
            var commentDoc = new TextDocument("<table>\n<!--\n-- >\n</table>\nafter");
            var beforeClose = MarkdownLivePreview.BlockAt(commentDoc, commentDoc.GetLineByNumber(2), false, MarkdownLivePreview.CommandBlockScanLimit);
            commentDoc.Remove(commentDoc.GetLineByNumber(3).Offset + 2, 1);
            var afterClose = MarkdownLivePreview.BlockAt(commentDoc, commentDoc.GetLineByNumber(2), false, MarkdownLivePreview.CommandBlockScanLimit);
            commentDoc.Insert(commentDoc.GetLineByNumber(3).Offset + 2, " ");
            var afterReopen = MarkdownLivePreview.BlockAt(commentDoc, commentDoc.GetLineByNumber(2), false, MarkdownLivePreview.CommandBlockScanLimit);
            check("fb18r13-rest1 deleting space to form html comment closer invalidates cached table state",
                beforeClose.After.HtmlTable == 0 && afterClose.After.HtmlTable > 0 && afterReopen.After.HtmlTable == 0,
                "before=" + beforeClose.After.HtmlTable + ", after=" + afterClose.After.HtmlTable + ", reopen=" + afterReopen.After.HtmlTable);
        } finally {
            type.GetField("saved", Instance).SetValue(window, type.GetProperty("text", Instance).GetValue(window, null));
            window.Close();
        }
    }
}
public partial class MainWindow {
    // Sol r2 #4, end to end on the live surface: Tab / Shift+Tab over a selection that crosses a
    // table from outside goes through SourceTab (the key handler's path) and must leave the
    // document TEXT and the selection exactly as they were - the host's cell normalisation used to
    // read the kept anchor as the row-end slot and append a row or jump to the next row. A
    // selection inside the table that crossed a "|" and ends on the last row's trailing-pipe slot
    // must not take the caret's row append either.
    static class LiveTabStayProbe {
        static MainWindow window;
        static string view = "";

        internal static void Run(Action<string,bool,string> check) {
            // Both views: the live view (markers shown) and the basic view (markers hidden).
            RunView(check, false);
            RunView(check, true);
        }

        static void RunView(Action<string,bool,string> check, bool basic) {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            bool old = ProbeDefaults.Live, oldHide = hideMarkers;
            ProbeDefaults.Live = true; hideMarkers = basic;
            view = basic ? "basic " : "live ";
            try {
                window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
                window.Show(); window.Left = -20000;
                window.SetMode(true); LongLineBench.Idle();
                if (!window.LivePreviewAttached || !window.LiveFormat) {
                    check("live tab stay " + view + "needs the live surface", false, "attached=" + window.LivePreviewAttached + ", live=" + window.LiveFormat);
                    return;
                }
                string repeated = MarkdownStructuralInputProbe.TabNumberedRows(202, "", 1, true);
                string numbered = MarkdownStructuralInputProbe.TabNumberedRows(202, "  ", 1, false);
                ChangesList(check, repeated, numbered, false);
                ChangesList(check, "1. parent\n" + MarkdownStructuralInputProbe.TabNumberedRows(202, "  ", 1, true),
                    "1. parent\n" + MarkdownStructuralInputProbe.TabNumberedRows(202, "", 2, false), true);
                const string eof = "para\n\n$$\nx\n$$\n\n| a | b |\n| --- | --- |\n| 1 | 2 |";
                Stay(check, "select all over a table ending the document, Tab", eof, 0, eof.Length, false);
                Stay(check, "select all over a table ending the document, Shift+Tab", eof, 0, eof.Length, true);
                const string paragraphTable = "para\n\n| a | b |\n| --- | --- |\n| 1 | 2 |";
                Stay(check, "paragraph into a table ending the document, Tab", paragraphTable, 0, paragraphTable.Length, false);
                // The selection ends on an earlier row's trailing-pipe slot: no jump to the next row.
                const string twoRows = "para\n\n| a | b |\n| --- | --- |\n| 1 | 2 |\n| 3 | 4 |";
                int rowEnd = twoRows.IndexOf("| 1 | 2 |", StringComparison.Ordinal) + "| 1 | 2 |".Length;
                Stay(check, "paragraph into an earlier row's end, Tab", twoRows, 0, rowEnd, false);
                Stay(check, "paragraph into an earlier row's end, Shift+Tab", twoRows, 0, rowEnd, true);
                // Inside the table: "1 | 2 |" of the last row crossed a "|", so Tab adds no row. A
                // selection inside one table is not swallowed: like every table Tab whose append the
                // rules refuse, it rests on the key's own anchor (the selection end), so only the
                // text is compared here.
                const string inside = "| a | b |\n| --- | --- |\n| 1 | 2 |";
                int crossStart = inside.LastIndexOf("1", StringComparison.Ordinal);
                Stay(check, "selection across the last row's pipe to the document end, Tab", inside, crossStart, inside.Length - crossStart, false, -2);
                // A swallowed Tab keeps the selection object itself (no Select): a backward selection
                // keeps its caret at the start and a rectangle stays a rectangle - Select rebuilt both
                // as a forward span. The basic view cannot make a rectangle (Alt+drag is off there).
                KeepsSelection(check, "backward selection from a paragraph into a table keeps its active end, Tab", paragraphTable, false, false);
                KeepsSelection(check, "backward selection from a paragraph into a table keeps its active end, Shift+Tab", paragraphTable, false, true);
                if (!basic) {
                    KeepsSelection(check, "rectangle from a paragraph into a table stays a rectangle, Tab", paragraphTable, true, false);
                    KeepsSelection(check, "rectangle from a paragraph into a table stays a rectangle, Shift+Tab", paragraphTable, true, true);
                }
            } finally {
                if (window != null) { try { window.saved = window.text; window.Close(); } catch (Exception) { } window = null; }
                ProbeDefaults.Live = old; hideMarkers = oldHide;
            }
        }

        static void ChangesList(Action<string,bool,string> check, string markdown, string expected, bool shift) {
            window.SetText(markdown); LongLineBench.Idle();
            var document = window.source.Document;
            int start = shift ? document.GetLineByNumber(2).Offset : 0;
            window.source.Select(start, document.TextLength - start); LongLineBench.Idle();
            bool handled = window.SourceTabPathProbe(shift); LongLineBench.Idle();
            bool changed = window.source.Text.Replace("\r\n", "\n") == expected;
            check("R2-04 " + view + (shift ? "Shift+Tab" : "Tab") + " applies a 202-item list plan", handled && changed,
                "handled=" + handled + ", expected text=" + changed);
        }

        static void Stay(Action<string,bool,string> check, string name, string markdown, int start, int length, bool shift) {
            Stay(check, name, markdown, start, length, shift, -1);
        }
        // anchor >= 0: the key is not swallowed but rests on that caret (a selection inside one
        // table whose move or append the rules refuse); -2: it rests on the selection end as the
        // editor left it after Select; -1: the selection must stay as it was.
        static void Stay(Action<string,bool,string> check, string name, string markdown, int start, int length, bool shift, int anchor) {
            window.SetText(markdown); LongLineBench.Idle();
            window.source.Select(start, length); LongLineBench.Idle();
            int selectedStart = window.source.SelectionStart, selectedLength = window.source.SelectionLength;
            bool handled = window.SourceTabPathProbe(shift); LongLineBench.Idle();
            string after = window.source.Text;
            if (anchor == -2) anchor = selectedStart + selectedLength;
            int expectedStart = anchor >= 0 ? anchor : selectedStart, expectedLength = anchor >= 0 ? 0 : selectedLength;
            bool ok = handled && after == markdown && window.source.SelectionStart == expectedStart && window.source.SelectionLength == expectedLength;
            check("live tab stay " + view + name, ok,
                "handled=" + handled + ", selection " + selectedStart + "+" + selectedLength + " -> " + window.source.SelectionStart + "+" + window.source.SelectionLength +
                ", text=\"" + after.Replace("\r", "\\r").Replace("\n", "\\n") + "\"");
        }
        // rectangle: rows 1-5, columns 1-3, from the paragraph down to the last body row (its end
        // lies inside the table however the drawn rows map the column); otherwise the whole text
        // selected backward (caret at 0). Both cross the table from outside, so Tab and Shift+Tab
        // are swallowed.
        static void KeepsSelection(Action<string,bool,string> check, string name, string markdown, bool rectangle, bool shift) {
            window.SetText(markdown); LongLineBench.Idle();
            var area = window.source.TextArea;
            if (rectangle) {
                area.Selection = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area, new ICSharpCode.AvalonEdit.TextViewPosition(1, 1), new ICSharpCode.AvalonEdit.TextViewPosition(5, 3));
            } else {
                area.Caret.Offset = 0;
                area.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(area, markdown.Length, 0);
            }
            LongLineBench.Idle();
            Type before = area.Selection.GetType();
            int selectedStart = window.source.SelectionStart, selectedLength = window.source.SelectionLength, caret = area.Caret.Offset;
            bool shaped = rectangle ? before == typeof(ICSharpCode.AvalonEdit.Editing.RectangleSelection) && window.MultiRowRectangle() : caret == 0 && selectedLength == markdown.Length;
            bool handled = window.SourceTabPathProbe(shift); LongLineBench.Idle();
            string after = window.source.Text;
            bool ok = shaped && handled && after == markdown && area.Selection.GetType() == before &&
                window.source.SelectionStart == selectedStart && window.source.SelectionLength == selectedLength && area.Caret.Offset == caret;
            check("live tab stay " + view + name, ok,
                "shaped=" + shaped + ", handled=" + handled + ", type " + before.Name + " -> " + area.Selection.GetType().Name +
                ", selection " + selectedStart + "+" + selectedLength + " -> " + window.source.SelectionStart + "+" + window.source.SelectionLength +
                ", caret " + caret + " -> " + area.Caret.Offset + ", text=\"" + after.Replace("\r", "\\r").Replace("\n", "\\n") + "\"");
        }
    }
    // Live view: the same automatic list conversion on the source surface, end to end.
    // TextEntering is driven through PerformTextInput (the path a real keystroke takes), so the
    // cases cover the wiring in LiveMarkdownCommands plus the app undo history: one Ctrl+Z has to
    // put the line back exactly as it was before the space.
    static class LiveAutoFormatProbe {
        static MainWindow window;

        internal static void Run(string outDir, Action<string,bool,string> check) {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            bool old = ProbeDefaults.Live;
            ProbeDefaults.Live = true;
            try {
                window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
                window.Show(); window.Left = -20000;
                 window.SetMode(true); LongLineBench.Idle();
                if (!window.LivePreviewAttached || !window.LiveFormat) {
                    check("live autoformat needs the live surface", false, "attached=" + window.LivePreviewAttached + ", live=" + window.LiveFormat);
                    return;
                }
                Typed(check, "star bullet", "*", "a", "- a");
                Typed(check, "plus bullet", "+", "a", "- a");
                Typed(check, "leading zero ordered", "007.", "a", "7. a");
                Typed(check, "canonical bullet stays", "-", "a", "- a");
                Typed(check, "ordered stays", "1.", "a", "1. a");
                Literal(check, "quote marker is not a list", ">", "> b");
                Literal(check, "word before the marker", "a*", "a* b");
                Literal(check, "number without a dot", "1", "1 b");
                // A marker typed at the head of a table row is a cell edit, not a list.
                TableCell(check);
                Fenced(check);
                SourceToggle(check);
                Undo(check);
            } finally {
                if (window != null) { try { window.saved = window.text; window.Close(); } catch (Exception) { } window = null; }
                ProbeDefaults.Live = old;
            }
        }

        // The whole document typed with PerformTextInput, so every character goes through the same
        // TextEntering hook a keystroke does.
        static void Typed(Action<string,bool,string> check, string name, string marker, string rest, string expected) {
            Reset("");
            Type(marker); Type(" "); Type(rest);
            string saved = window.text;
            check("live autoformat " + name, saved == expected, "\"" + saved + "\"");
        }
        static void Literal(Action<string,bool,string> check, string name, string marker, string expected) {
            Reset("");
            Type(marker); Type(" b");
            string saved = window.text;
            check("live autoformat " + name + " stays literal", saved == expected, "\"" + saved + "\"");
        }
        static void TableCell(Action<string,bool,string> check) {
            // Inside a table cell the marker is never the whole text before the caret, so nothing
            // converts; the typed characters stay exactly as typed. H7 keeps the caret inside the
            // last row's last cell, so the marker lands in that cell (the row-end slot is not a
            // caret stop any more).
            Reset("| a |\n| --- |\n| b |");
            window.source.Select(window.source.Document.TextLength, 0);
            Type("*");
            Type(" ");
            string saved = window.text;
            check("live autoformat declines inside a table cell", saved == "| a |\n| --- |\n| b*  |", "\"" + saved + "\"");
        }
        static void Fenced(Action<string,bool,string> check) {
            Reset("```\n");
            Type("* "); Type("a");
            string saved = window.text;
            check("live autoformat inside a fenced block stays literal", saved == "```\n* a", "\"" + saved + "\"");
        }
        static void SourceToggle(Action<string,bool,string> check) {
            Reset("");
            window.loading = true; window.preview.IsChecked = true; window.loading = false;
            window.SwitchSurface(); LongLineBench.Idle();
            bool detached = !window.LivePreviewAttached;
            Type("* "); Type("a");
            string saved = window.text;
            window.loading = true; window.preview.IsChecked = false; window.loading = false;
            window.SwitchSurface(); LongLineBench.Idle();
            check("live autoformat is off with the source toggle", detached && saved == "* a", "detached=" + detached + ", \"" + saved + "\"");
        }
        static void Undo(Action<string,bool,string> check) {
            // A word before the marker is never converted.
            Reset("x");
            Type(" * ");
            bool literal = window.text == "x * ";
            // The autoformat itself is one undo entry: undoing straight after the space restores
            // the exact pre-space line, marker character and all.
            Reset("");
            Type("*");
            Type(" ");
            string converted = window.text;
            window.Undo(); LongLineBench.Idle();
            string restored = window.text;
            check("live autoformat undo restores the exact text",
                literal && converted == "- " && restored == "*",
                "literal=" + literal + ", converted=\"" + converted + "\", restored=\"" + restored + "\"");
        }

        static void Reset(string markdown) {
            window.SetText(markdown); LongLineBench.Idle();
            window.source.Select(window.source.Document.TextLength, 0);
            window.source.Focus(); LongLineBench.Idle();
        }
        static void Type(string value) {
            // One character per PerformTextInput, like the keyboard: the space must arrive as its
            // own TextEntering event, which is what the autoformat hooks.
            for (int i = 0; i < value.Length; i++) {
                window.source.TextArea.PerformTextInput(value.Substring(i, 1));
                LongLineBench.Idle();
            }
        }
    }

    // E1 (real keyboard/mouse test): a space typed inside a table cell must stay the word gap it
    // looks like. The cell's trailing spaces are its padding, so the character typed after the
    // space has to land after it; with the caret pulled back to the cell's end, "ab", Space, "cd"
    // reads back as "abcd". Every key goes through PerformTextInput (the TextEntering path a real
    // keystroke takes) in a real window with the product's Basic mode (markers hidden, every line
    // formatted), and the saved Markdown source is the authority.
    static class LiveTableSpaceProbe {
        static MainWindow window;

        internal static void Run(string outDir, Action<string,bool,string> check) {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            bool oldLive = ProbeDefaults.Live, oldHide = hideMarkers;
            ProbeDefaults.Live = true; hideMarkers = true;
            try {
                window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 900, Height = 700 };
                window.Show(); window.Left = -20000;
                window.SetMode(true); LongLineBench.Idle();
                if (!window.LivePreviewAttached || !window.LiveFormat || window.livePreview == null || window.livePreview.Options == null || !window.livePreview.Options.HideMarkers) {
                    check("live table space needs the Basic live surface", false,
                        "attached=" + window.LivePreviewAttached + ", live=" + window.LiveFormat + ", hide=" +
                        (window.livePreview == null || window.livePreview.Options == null ? "-" : window.livePreview.Options.HideMarkers.ToString()));
                    return;
                }
                // The space itself is kept in the source (it is the cell's padding until a word
                // follows) and the next word must land after it without losing it.
                Typed(check, "space at the last cell's end", "| h |\n| --- |\n| ab |", 3, 0, new string[] { " " }, "| h |\n| --- |\n| ab  |");
                Typed(check, "word after a space in the last cell", "| h |\n| --- |\n| ab |", 3, 0, new string[] { " ", "c", "d" }, "| h |\n| --- |\n| ab cd |");
                Typed(check, "word after a space in a middle cell", "| h | i |\n| --- | --- |\n| ab | cd |", 3, 0, new string[] { " ", "x" }, "| h | i |\n| --- | --- |\n| ab x | cd |");
                Typed(check, "double space at the last cell's end", "| h |\n| --- |\n| ab |", 3, 0, new string[] { " ", " ", "x" }, "| h |\n| --- |\n| ab  x |");
                Typed(check, "Korean words keep the space between them", "| h |\n| --- |\n| 가 |", 3, 0, new string[] { " ", "나" }, "| h |\n| --- |\n| 가 나 |");
                Typed(check, "space then word in a one column header cell", "| ab |\n| --- |\n| x |", 1, 0, new string[] { " ", "c" }, "| ab c |\n| --- |\n| x |");
                // The caret the space leaves behind draws at the end of its own cell: a caret
                // stop that resolves to the neighbour's column would look like the text jumped
                // a column while the user is still in the middle of a word.
                CaretDrawsAtCellEnd(check);
            } finally {
                if (window != null) { try { window.saved = window.text; window.Close(); } catch (Exception) { } window = null; }
                ProbeDefaults.Live = oldLive; hideMarkers = oldHide;
            }
        }

        // Types the keys at the end of one cell's text and compares the saved Markdown.
        static void Typed(Action<string,bool,string> check, string name, string markdown, int lineNumber, int cell, string[] keys, string expected) {
            window.SetText(markdown); LongLineBench.Idle();
            ICSharpCode.AvalonEdit.Document.TextDocument document = window.source.Document;
            ICSharpCode.AvalonEdit.Document.DocumentLine line = document.GetLineByNumber(lineNumber);
            MarkdownLivePreview.LineInfo info = window.livePreview.Info(line);
            if (info == null || info.Cells == null || cell >= info.Cells.Count) {
                check("live table space " + name, false, "fixture has no cell " + cell + " on line " + lineNumber);
                return;
            }
            window.source.Select(line.Offset + info.Cells[cell].End, 0);
            window.source.Focus(); LongLineBench.Idle();
            for (int k = 0; k < keys.Length; k++) Type(keys[k]);
            string saved = window.text;
            string detail = "\"" + saved.Replace("\r", "\\r").Replace("\n", "\\n") + "\" expected \"" +
                expected.Replace("\r", "\\r").Replace("\n", "\\n") + "\", caret=" + window.source.CaretIndex;
            check("live table space " + name, saved == expected, detail);
        }
        static void Type(string value) {
            for (int i = 0; i < value.Length; i++) {
                window.source.TextArea.PerformTextInput(value.Substring(i, 1));
                LongLineBench.Idle();
            }
        }
        static void CaretDrawsAtCellEnd(Action<string,bool,string> check) {
            window.SetText("| h | i |\n| --- | --- |\n| ab | cd |"); LongLineBench.Idle();
            ICSharpCode.AvalonEdit.Document.TextDocument document = window.source.Document;
            ICSharpCode.AvalonEdit.Document.DocumentLine line = document.GetLineByNumber(3);
            MarkdownLivePreview.LineInfo info = window.livePreview.Info(line);
            if (info == null || info.Cells == null || info.Cells.Count < 2) {
                check("live table space caret draws at its cell end", false, "fixture has no two cells");
                return;
            }
            window.source.Select(line.Offset + info.Cells[0].End, 0);
            window.source.Focus(); LongLineBench.Idle();
            Type(" ");
            line = document.GetLineByNumber(3);
            info = window.livePreview.Info(line);
            ICSharpCode.AvalonEdit.Rendering.VisualLine visual = window.livePreview.View.GetOrConstructVisualLine(line);
            MarkdownLivePreview.TableRowElement row = visual == null ? null : window.livePreview.RowElement(visual);
            if (row == null) {
                check("live table space caret draws at its cell end", false, "row has no table element");
                return;
            }
            int caretColumn = row.GetVisualColumn(window.source.CaretIndex - line.Offset);
            int cellColumn = row.GetVisualColumn(info.Cells[0].End);
            check("live table space caret draws at its cell end", caretColumn == cellColumn,
                "caret column=" + caretColumn + ", cell end column=" + cellColumn + ", caret=" + window.source.CaretIndex +
                ", text=\"" + window.text.Replace("\n", "\\n") + "\"");
        }
    }
}
}
