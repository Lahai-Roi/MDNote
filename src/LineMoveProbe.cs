using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyLineMove(string outDir) { return LineMoveProbe.Run(outDir); }
}

// --line-move-probe <outDir>: pure checks of LineMoveCommands (Alt+Up/Down move, Shift+Alt+Up/Down
// duplicate), of the web-address and inline-pair/link guards behind "paste a URL over selected text",
// then (LineMoveHostProbe, last in this file) a few offscreen MainWindow cases for LineMoveKeys and
// TryPasteUrlAsLink. The pure part opens no window; nothing here touches the clipboard or sends input.
// Every pure case builds a fresh TextDocument, applies the returned edits in list order like the
// host and compares text and selection with the marked expectation: "{" "}" the selection, "^" a caret.
// Ops: up, down, dup-up, dup-down; "txt-" in front = plain-text document (no list/table rules).
internal static class LineMoveProbe {
    static StringBuilder report;
    static int cases;
    static int passed;
    static int failed;

    internal static int Run(string outDir) {
        string dir;
        try {
            dir = Path.GetFullPath(outDir);
            Directory.CreateDirectory(dir);
        } catch (Exception) {
            return 2;
        }
        report = new StringBuilder("# line-move probe\n\n");
        cases = 0;
        passed = 0;
        failed = 0;
        try {
            RunMoveCases();
            RunListCases();
            RunTableCases();
            RunDuplicateCases();
            RunEdgeCases();
            RunRound2Cases();
            RunSolFenceCases();
            RunVerbatimCases();
            RunDetailsCases();
            RunR5CommandCases();
            RunInlineGuardCases();
            RunWebAddressCases();
        } catch (Exception ex) {
            failed++;
            report.Append("EXCEPTION ").Append(ex.ToString().Replace("\r", " ").Replace("\n", " ")).Append('\n');
        }
        try {
            LineMoveHostProbe.Run(dir, Host);
        } catch (Exception ex) {
            failed++;
            report.Append("EXCEPTION host cases ").Append(ex.ToString().Replace("\r", " ").Replace("\n", " ")).Append('\n');
        }
        bool all = failed == 0 && passed > 0;
        report.Append("\nCases: ").Append(cases).Append("  PASS: ").Append(passed).Append("  FAIL: ").Append(failed).Append('\n');
        report.Append("Result: ").Append(all ? "PASS" : "FAIL").Append('\n');
        string passFile = Path.Combine(dir, "line-move-PASS.txt");
        string failFile = Path.Combine(dir, "line-move-FAIL.txt");
        try {
            if (File.Exists(passFile)) File.Delete(passFile);
            if (File.Exists(failFile)) File.Delete(failFile);
            File.WriteAllText(all ? passFile : failFile, report.ToString(), new UTF8Encoding(false));
        } catch (Exception) {
            return 2;
        }
        return all ? 0 : 1;
    }

    #region Cases
    static void RunMoveCases() {
        Case("setext title moves with underline", "down", "^Title\n====\npara", "para\n^Title\n====");
        Case("setext underline moves with title", "down", "Title\n^----\npara", "para\nTitle\n^----");
        Case("paragraph moves above setext heading", "up", "Title\n====\n^para", "^para\nTitle\n====");
        Case("R39-01 paragraph down onto dash divider preserves divider", "down", "^para\n\n---", "\n^para\n***");
        Case("R39-01 dash divider up under paragraph preserves divider", "up", "para\n\n^---", "para\n^***\n");
        Case("R39-01 paragraph up across dash divider preserves divider", "up", "para\n\n---\n^other", "para\n\n^other\n***");
        Case("duplicating a dash divider preserves the Unicode break and selected text", "dup-down",
            "\n{---\u2028body}\nend", "\n---\u2028body\n{***\u2028body}\nend");
        Case("moving a dash divider preserves the paragraph separator and suffix", "up",
            "para\n\n{---\u2029body}", "para\n{***\u2029body}\n");
        Case("R39-01 atx heading down onto dash divider keeps dashes", "down", "^# Heading\n\n---", "\n^# Heading\n---");
        Case("R52 moving dash divider to line 1 creating front matter is blocked", "up", "key: val\n^---\n---", null);
        Case("R52 moving line down over dash divider creating front matter is blocked", "down", "^key: val\n---\n---", null);
        Case("paragraph moves below setext heading", "down", "^para\nTitle\n----", "Title\n----\n^para");
        Case("setext underline duplicates with title", "dup-down", "Title\n^====", "Title\n====\nTitle\n^====");
        Case("single line up", "up", "a\n^b\nc", "^b\na\nc");
        Case("single line down", "down", "^a\nb\nc", "b\n^a\nc");
        Case("selection keeps its columns", "up", "a\nb{cd}e\nf", "b{cd}e\na\nf");
        Case("two selected lines down", "down", "x\n{a\nb}\ny", "x\ny\n{a\nb}");
        Case("selection ending at column 0 leaves the next line", "down", "x\n{a\nb\n}y\nz", "x\ny\n{a\nb\n}z");
        Case("first line up does nothing", "up", "^a\nb", null);
        Case("last line down does nothing", "down", "a\n^b", null);
        Case("empty document does nothing", "up", "^", null);
        Case("last line without newline up", "up", "a\n^b", "^b\na");
        Case("last line with newline up", "up", "a\n^b\n", "^b\na\n");
        Case("down onto a last line without newline", "down", "^a\nb", "b\n^a");
        Case("CRLF up", "up", "a\n^b\nc", "^b\na\nc", true);
        Case("CRLF down onto the last line", "down", "x\n^a\nb", "x\nb\n^a", true);
        Case("TXT keeps list lines plain", "txt-up", "- a\n  - a1\n- ^b", "- a\n- ^b\n  - a1");
        Case("fence content moves one line", "up", "```\n- a\n  x\n- ^b\n```", "```\n- a\n- ^b\n  x\n```");
    }

    static void RunListCases() {
        Case("underindented ordered marker does not move as a child", "down", "10. ^A\n  11. B\ntail", "  11. B\n10. ^A\ntail");
        Case("ordered child at content column stays with parent", "dup-down", "10. ^A\n    - child\nend", "10. A\n    - child\n11. ^A\n    - child\nend");
        Case("underindented ordered marker is not duplicated with parent", "dup-down", "10. ^A\n  11. B", "10. A\n11. ^A\n  11. B");
        Case("item with children over previous sibling", "up", "- a\n  - a1\n- ^b\n  - b1\n- c", "- ^b\n  - b1\n- a\n  - a1\n- c");
        Case("item with children over next sibling", "down", "- ^a\n  - a1\n- b\n  - b1\n- c", "- b\n  - b1\n- ^a\n  - a1\n- c");
        Case("r15-14 quoted item moves without outside paragraph", "up",
            "> - item 1\n> - ^item 2\n\n  outside", "> - ^item 2\n> - item 1\n\n  outside");
        Case("r15-14 quoted item duplicates without outside paragraph", "dup-down",
            "> - item 1\n> - ^item 2\n\n  outside", "> - item 1\n> - item 2\n> - ^item 2\n\n  outside");
        Case("r15-14 quoted child remains with item", "dup-down",
            "> - ^item\n>   child\n\n  outside", "> - item\n>   child\n> - ^item\n>   child\n\n  outside");
        Case("nested item stays at its level", "down", "- a\n  - ^a1\n  - a2", "- a\n  - a2\n  - ^a1");
        Case("item jumps a parent's children to its sibling", "up", "- a\n  - b1\n- ^c", "- ^c\n- a\n  - b1");
        Case("item moves above sibling ending in an indented setext heading", "up",
            "- item 1\n  heading\n  ---\n- ^item 2", "- ^item 2\n- item 1\n  heading\n  ---");
        Case("item moves above a top-level setext heading as a pair", "up",
            "heading\n---\n- ^item", "- ^item\nheading\n---");
        Case("blank line between items stays between", "up", "- a\n\n- ^b", "- ^b\n\n- a");
        Case("ordered items renumber", "down", "1. ^a\n2. b\n3. c", "1. b\n2. ^a\n3. c");
        Case("ordered items inside a quote renumber without touching a plain list", "down",
            ">> 1. ^a\n> > 2. b\n3. c", "> > 1. b\n>> 2. ^a\n3. c");
        Case("ordered items with children renumber", "up", "1. a\n   - x\n2. ^b\n3. c", "1. ^b\n2. a\n   - x\n3. c");
        Case("lazy numbering is left alone", "up", "1. a\n1. ^b\n1. c", "1. ^b\n1. a\n1. c");
        Case("renumber across 9 and 10", "down", "9. ^a\n10. b", "9. b\n10. ^a");
        Case("move down across marker width preserves children", "down",
            "9. ^First\n   - child a\n10. Second\n    - child b", "9. Second\n   - child b\n10. ^First\n    - child a");
        Case("move up across marker width preserves children", "up",
            "9. First\n   - child a\n10. ^Second\n    - child b", "9. ^Second\n   - child b\n10. First\n    - child a");
        Case("move across marker width preserves selection and CRLF", "down",
            "9. {First\n   - child a}\n10. Second\n    - child b", "9. Second\n   - child b\n10. {First\n    - child a}", true);
        Case("move across 99 and 100 preserves children", "down",
            "99. ^First\n    - child a\n100. Second\n     - child b", "99. Second\n    - child b\n100. ^First\n     - child a");
        Case("move quoted items across marker width preserves children", "down",
            "> 9. ^First\n>    - child a\n> 10. Second\n>     - child b",
            "> 9. Second\n>    - child b\n> 10. ^First\n>     - child a");
        Case("move across marker width shifts nested continuations and blank-separated children", "down",
            "9. ^First\n   - child\n     continuation\n\n   - next\n10. Second\n    - other",
            "9. Second\n   - other\n10. ^First\n    - child\n      continuation\n\n    - next");
        Case("move across marker width preserves tab indentation", "down",
            "9. ^First\n   - child\n10. Second\n\t- other", "9. Second\n   - other\n10. ^First\n    - child");
        Case("move leaves all numbers unchanged if a dependent block cannot be planned", "down",
            "9. ^First\n   ```\n   code\n   ```\n10. Second\n    - child",
            "10. Second\n    - child\n9. ^First\n   ```\n   code\n   ```");
        Case("plain line passes a list item with its children", "down", "^x\n- a\n  - a1\ny", "- a\n  - a1\n^x\ny");
    }

    static void RunTableCases() {
        Case("body row up", "up", "| a | b |\n|---|---|\n| 1 | 2 |\n| ^3 | 4 |", "| a | b |\n|---|---|\n| ^3 | 4 |\n| 1 | 2 |");
        Case("body row down", "down", "| a | b |\n|---|---|\n| ^1 | 2 |\n| 3 | 4 |", "| a | b |\n|---|---|\n| 3 | 4 |\n| ^1 | 2 |");
        Case("first body row up does nothing", "up", "| a | b |\n|---|---|\n| ^1 | 2 |\n| 3 | 4 |", null);
        Case("last body row down does nothing", "down", "| a | b |\n|---|---|\n| 1 | 2 |\n| ^3 | 4 |", null);
        Case("header row does nothing", "down", "| ^a | b |\n|---|---|\n| 1 | 2 |", null);
        Case("delimiter row does nothing", "up", "| a | b |\n|-^--|---|\n| 1 | 2 |", null);
        Case("selection touching the header does nothing", "down", "{| a | b |\n|---|---|\n| 1 | 2 |}\n| 3 | 4 |", null);
        Case("item moves over a sibling whose children end with a table", "up", "- a\n  | h |\n  |---|\n  | r |\n- ^b", "- ^b\n- a\n  | h |\n  |---|\n  | r |");
        Case("line below a table jumps the whole table", "up", "para\n\n" + "| a | b |\n|---|---|\n| 1 | 2 |\n^x", "para\n\n^x\n| a | b |\n|---|---|\n| 1 | 2 |");
        Case("line above a table jumps the whole table", "down", "^x\n| a | b |\n|---|---|\n| 1 | 2 |\nend", "| a | b |\n|---|---|\n| 1 | 2 |\n^x\nend");
        Case("TXT moves a pipe line like any other line", "txt-up", "| a | b |\n|---|---|\n| 1 | 2 |\n| ^3 | 4 |", "| a | b |\n|---|---|\n| ^3 | 4 |\n| 1 | 2 |");
        Case("TXT moves a header line", "txt-down", "| ^a | b |\n|---|---|\n| 1 | 2 |", "|---|---|\n| ^a | b |\n| 1 | 2 |");
    }

    static void RunDuplicateCases() {
        Case("duplicate down", "dup-down", "^a\nb", "a\n^a\nb");
        Case("duplicate at the nine-digit limit retains the raw number", "dup-down",
            "999999999. ^a", "999999999. a\n999999999. ^a");
        Case("duplicate uses the raw number rather than the display number", "dup-down",
            "1000000. ^a", "1000000. a\n1000001. ^a");
        Case("duplicate up keeps the selection on the copy", "dup-up", "^a\nb", "^a\na\nb");
        Case("duplicate selection down", "dup-down", "x\n{ab}\ny", "x\nab\n{ab}\ny");
        Case("duplicate selection up", "dup-up", "x\n{ab}\ny", "x\n{ab}\nab\ny");
        Case("duplicate last line without newline down", "dup-down", "a\n^b", "a\nb\n^b");
        Case("duplicate last line without newline up", "dup-up", "a\n^b", "a\n^b\nb");
        Case("duplicate CRLF down", "dup-down", "^a\nb", "a\n^a\nb", true);
        Case("first delimiter uses selected CRLF (Markdown, duplicate up)", "dup-up", "a^b", "a^b\nab", true);
        Case("duplicate item with children", "dup-down", "- ^a\n  - a1\n- b", "- a\n  - a1\n- ^a\n  - a1\n- b");
        Case("duplicate ordered item renumbers the run", "dup-down", "1. ^a\n2. b\n3. c", "1. a\n2. ^a\n3. b\n4. c");
        Case("duplicate ordered item up renumbers the run", "dup-up", "1. ^a\n2. b", "1. ^a\n2. a\n3. b");
        Case("duplicate keeps following numbered table header", "dup-down",
            "1. ^Parent\n2. Topic | Value\n--- | ---\nx | y",
            "1. Parent\n2. ^Parent\n2. Topic | Value\n--- | ---\nx | y");
        Case("duplicate up keeps following numbered table header", "dup-up",
            "1. ^Parent\n2. Topic | Value\n--- | ---\nx | y",
            "1. ^Parent\n2. Parent\n2. Topic | Value\n--- | ---\nx | y");
        Case("duplicate renumbers plain siblings but not a following table", "dup-down",
            "1. ^Parent\n2. Sibling\n3. Topic | Value\n--- | ---\nx | y",
            "1. Parent\n2. ^Parent\n3. Sibling\n3. Topic | Value\n--- | ---\nx | y");
        Case("move across numbered table header leaves it unchanged", "down",
            "1. ^Parent\n2. Topic | Value\n--- | ---\nx | y",
            "2. Topic | Value\n--- | ---\nx | y\n1. ^Parent");
        Case("move up across numbered table header leaves it unchanged", "up",
            "1. Topic | Value\n--- | ---\nx | y\n2. ^Parent",
            "2. ^Parent\n1. Topic | Value\n--- | ---\nx | y");
        Case("moving down across a gap never takes a numbered table header as a sibling", "down",
            "1. ^Parent\n\n2. Topic | Value\n--- | ---\nx | y",
            "\n1. ^Parent\n2. Topic | Value\n--- | ---\nx | y");
        Case("moving up across a gap skips indented table rows but never takes the header as a sibling", "up",
            "- H | B\n  ---|---\n  x | y\n\n- ^item",
            "- H | B\n  ---|---\n  x | y\n- ^item\n");
        Case("a list item with a pipe ends the table and remains a sibling across a gap", "up",
            "- H | B\n---|---\n- x | y\n\n- ^item",
            "- H | B\n---|---\n- ^item\n\n- x | y");
        Case("duplicate still renumbers list text containing a pipe", "dup-down",
            "1. ^Parent\n2. Topic | Value\n3. Last",
            "1. Parent\n2. ^Parent\n3. Topic | Value\n4. Last");
        Case("duplicate does not renumber past a separate fenced block", "dup-down",
            "1. ^Parent\n```\ncode\n```\n2. Later",
            "1. Parent\n2. ^Parent\n```\ncode\n```\n2. Later");
        Case("duplicate down across marker width preserves copied children", "dup-down",
            "9. ^First\n   - child a\n10. Second\n    - child b",
            "9. First\n   - child a\n10. ^First\n    - child a\n11. Second\n    - child b");
        Case("duplicate up across marker width preserves copied children", "dup-up",
            "9. ^First\n   - child a\n10. Second\n    - child b",
            "9. ^First\n   - child a\n10. First\n    - child a\n11. Second\n    - child b");
        Case("duplicate shifts the following sibling's children across marker width", "dup-down",
            "8. ^First\n   - child a\n9. Second\n   - child b",
            "8. First\n   - child a\n9. ^First\n   - child a\n10. Second\n    - child b");
        Case("duplicate leaves all numbers unchanged if a dependent block cannot be planned", "dup-down",
            "8. ^First\n9. Second\n   ```\n   code\n   ```",
            "8. First\n8. ^First\n9. Second\n   ```\n   code\n   ```");
        Case("duplicate table body row", "dup-down", "| a |\n|---|\n| ^1 |", "| a |\n|---|\n| 1 |\n| ^1 |");
        Case("duplicate table header does nothing", "dup-down", "| ^a |\n|---|\n| 1 |", null);
        Case("duplicate in TXT is plain", "txt-dup-down", "- ^a\n  - a1", "- a\n- ^a\n  - a1");
    }

    // 2.6.0 review (Neon bug hunt 3, 4, 11): mixed CRLF/LF breaks, indented fences inside list items, a
    // table that runs on past an item's children, pipe lines inside a fence.
    static void RunEdgeCases() {
        Case("mixed breaks, up: the selection keeps the break now after the unit", "up", "a\r\n{b\n}c", "{b\r\n}a\nc");
        Case("mixed breaks, up (unit has CRLF)", "up", "a\n{b\r\n}c", "{b\n}a\r\nc");
        Case("mixed breaks, down: the break after the neighbour is the one covered", "down", "{a\r\n}b\nc", "b\r\n{a\n}c");
        Case("mixed breaks, duplicate down keeps the copy's own break", "dup-down", "{a\r\n}b\nc", "a\r\n{a\r\n}b\nc");
        Case("lone CR seam: blank line moves up without fusing into CRLF", "up", "foo\rA\n^\nB", "foo\r^\r\nA\nB");
        Case("lone CR seam: selected blank line moves up with its break", "up", "foo\rA\n{\n}B", "foo\r{\r\n}A\nB");
        Case("lone CR seam: blank line moves down", "down", "foo\rA\n^\nB", "foo\rA\nB\n^");
        Case("lone CR seam: duplicate blank line up keeps the extra line", "dup-up", "foo\rA\n^\nB", "foo\rA\n^\n\nB");
        Case("lone CR seam: duplicate blank line down keeps the extra line", "dup-down", "foo\rA\n^\nB", "foo\rA\n\n^\nB");
        Case("lone CR seam: duplicate up ending in CR splits from the next LF", "dup-up", "{\nA\r}B", "{\nA\r\n}\nA\rB");
        Case("item with an indented fence (code at column 0) moves whole", "down", "- ^a\n  ```\ncol0 code\n  ```\n- b", "- b\n- ^a\n  ```\ncol0 code\n  ```");
        Case("item with an indented fence duplicates whole", "dup-down", "- ^a\n  ```\ncol0 code\n  ```\n- b", "- a\n  ```\ncol0 code\n  ```\n- ^a\n  ```\ncol0 code\n  ```\n- b");
        Case("item moves up over a sibling whose children end with a fence", "up", "- a\n  ```\ncol0 code\n  ```\n- ^b", "- ^b\n- a\n  ```\ncol0 code\n  ```");
        Case("plain line below a fenced block jumps the whole block", "up", "para\n```\ncode\n```\n^x", "para\n^x\n```\ncode\n```");
        Case("plain line above a fenced block jumps the whole block", "down", "^x\n```\ncode\n```\npara", "```\ncode\n```\n^x\npara");
        Case("item whose fence never closes does nothing", "up", "p\n- ^a\n  ```\n  code", null);
        // 11-29 Sol r4 #8: past a fence that never closes the line would still be inside it.
        Case("plain line above a fence that never closes does nothing", "down", "^x\n```\ncode", null);
        Case("selection ending inside a fence does nothing", "up", "p\n{x\n```\ny}\n```", null);
        Case("selection holding a whole fenced block moves", "up", "p\n{x\n```\ny\n```}", "{x\n```\ny\n```}\np");
        // MDNote reads a fence line's text after the marks as free text, so a closing line can carry a pipe; the
        // table scan must not take the pipe lines of the fence for a table that the selection runs across.
        // 2.6.0 round 2: a closing fence line carries nothing but blanks after the marks (like the live preview's
        // ReadFence), so "``` | b" does not close; the closing line here is a plain one.
        Case("pipe lines inside a fenced selection are code, not a table", "up", "p\n{x\n```\n| a |\n|---|\n| 1 |\n```}", "{x\n```\n| a |\n|---|\n| 1 |\n```}\np");
        Case("item does not swap with an earlier sibling across a column-0 fenced block", "up", "- a\n\n```\ncode\n```\n- ^b", "- a\n\n- ^b\n```\ncode\n```");
        Case("ordered number-looking line inside an indented fence is not renumbered (move)", "down", "1. ^a\n2. b\n   ```\n3. in\n   ```\n4. c", "1. b\n   ```\n3. in\n   ```\n2. ^a\n4. c");
        Case("ordered number-looking line inside an indented fence is not renumbered (duplicate)", "dup-down", "1. ^a\n2. b\n   ```\n3. inside fence\n   ```", "1. a\n2. ^a\n3. b\n   ```\n3. inside fence\n   ```");
        Case("table that runs on past the item's children does nothing (move)", "down", "- ^a\n  | h |\n  |---|\n  | 1 |\n| 2 |", null);
        Case("table that runs on past the item's children does nothing (duplicate)", "dup-down", "- ^a\n  | h |\n  |---|\n  | 1 |\n| 2 |", null);
        Case("item whose child table ends with its children still moves", "down", "- ^a\n  | h |\n  |---|\n  | 1 |\n- b", "- b\n- ^a\n  | h |\n  |---|\n  | 1 |");
    }

    // 2.6.0 round 2 (Neon bug hunt A5, A6, A7, A11): the fence guard past line 400, a closing fence with info
    // text, indented code that looks like a fence, a table torn from an item's children, blank lines around a
    // unit that goes up or down with its line break selected.
    static void RunRound2Cases() {
        string pre = Repeat("p\n", 450);
        Case("past line 400: plain line below a fenced block jumps the whole block", "up", pre + "```\ncode\n```\n^x", pre + "^x\n```\ncode\n```");
        Case("past line 400: plain line above a fenced block jumps the whole block", "down", pre + "^x\n```\ncode\n```\npara", pre + "```\ncode\n```\n^x\npara");
        Case("past line 400: selection ending inside a fence does nothing", "up", pre + "{x\n```\ny}\n```", null);
        Case("past line 400: list-looking lines inside a fence are code (one line moves)", "up", pre + "```\n- a\n  x\n- ^b\n```", pre + "```\n- a\n- ^b\n  x\n```");
        Case("past line 400: ordered number inside an indented fence is not renumbered (duplicate)", "dup-down", pre + "1. ^a\n2. b\n   ```\n3. inside fence\n   ```", pre + "1. a\n2. ^a\n3. b\n   ```\n3. inside fence\n   ```");
        Case("past line 2000: plain line below a fenced block jumps the whole block", "up", Repeat("p\n", 2100) + "```\ncode\n```\n^x", Repeat("p\n", 2100) + "^x\n```\ncode\n```");
        Case("a line indented four spaces is indented code, not a fence (the editor reads it so)", "down", "- ^a\n    ```\nx\n- b", "x\n- ^a\n    ```\n- b");
        Case("a closing line with info text does not close the fence (the item stays blocked)", "down", "- ^a\n  ```\n  code\n  ``` js\n- b", null);
        Case("a closing fence with trailing blanks still closes", "down", "- ^a\n  ```\n  code\n  ```  \n- b", "- b\n- ^a\n  ```\n  code\n  ```  ");
        Case("a fence line with info text inside a backtick fence is code: the block moves whole", "down", "^x\n```\n```foo\ncode\n```\npara", "```\n```foo\ncode\n```\n^x\npara");
        Case("item does not move down across a sibling whose table runs on past its children", "down", "- ^b\n- a\n  | h |\n  |---|\n  | 1 |\n| 2 |", null);
        Case("item does not move up across a table that runs on past an earlier sibling's children", "up", "- a\n  | h |\n  |---|\n  | 1 |\n| 2 |\n- ^b", null);
        Case("blank line before the unit stays out of the selection going up", "up", "- a\n\n{- b\n}c", "{- b\n}\n- a\nc");
        Case("blank line after the unit stays out of the selection going down", "down", "{- a\n}\n- b\nc", "- b\n\n{- a\n}c");
        Case("blank line before the unit, CRLF breaks", "up", "- a\n\n{- b\n}c", "{- b\n}\n- a\nc", true);
        Case("two blank lines before the unit stay out of the selection going up", "up", "- a\n\n\n{- b\n}c", "{- b\n}\n\n- a\nc");
        Cut("cross-pair bold (two pairs, selection from inside one to inside the next)", "**{a** and **b}**", true);
        Cut("cross-pair html tags", "<b>{a</b> and <b>b}</b>", true);
        Cut("triple stars cut between emphasis and strong", "*{**hello*}**", true);
        Cut("two whole bold pairs", "{**a** and **b**}", false);
        Cut("whole inner pair inside an outer pair", "**a {*b*} c**", false);
        Cut("selection inside an outer pair across an inner pair", "**{a *b* c}**", false);
        Cut("a star between spaces is text", "{2 * 3} = 6", false);
        Cut("a lone tilde before a number is text", "wait {~10 min} left", false);
        Cut("a star alone is text", "a {*} b", false);
        Cut("escaped stars are text", "{\\*a\\*} x", false);
        Cut("double backticks cut after the opener", "{``a }` b``", true);
        Cut("double-backtick code span held whole", "x {``a ` b``} y", false);
        Cut("a code span with a single backtick inside, closer half held", "``{a`b`}`", true);
        Cut("whole code span", "{`x`} y", false);
        Cut("inside a code span", "`x {y} z`", false);
        Cut("a backtick with no partner is text", "{`a} b", false);
        Cut("start inside an autolink", "<https://exa{mple.com>} x", true);
        Touch("an autolink", "see {<https://example.com>} now", true);
        Touch("part of an autolink", "see <https://exam{ple.com> n}ow", true);
        Touch("a bare bracketed word is text", "text {[draft]} more", false);
        Touch("a footnote reference", "text {[^1]} more", true);
        Touch("a reference definition label", "[{ref}]: https://example.com", true);
        Touch("a colon after a bracket inside a sentence is text", "a {[x]}: b", false);
    }

    // 2.6.0 Sol whole-app finding 11: Alt+Up/Down never takes a code line out of its fence, never swaps with
    // or moves a fence line, and finds an opener thousands of lines above without a line string per key.
    static void RunSolFenceCases() {
        string far = Repeat("c\n", 2500);
        Case("first code line up does nothing (would pass its opener)", "up", "p\n```\n^a\nb\n```", null);
        Case("last code line down does nothing (would pass its closer)", "down", "```\na\n^b\n```\nq", null);
        Case("code line moves up among code lines", "up", "```\na\n^b\n```", "```\n^b\na\n```");
        Case("code line moves down among code lines", "down", "```\n^a\nb\n```", "```\nb\n^a\n```");
        Case("opening fence line up does nothing", "up", "p\n^```\na\n```", null);
        Case("opening fence line down does nothing", "down", "^```\na\n```\nq", null);
        Case("closing fence line up does nothing", "up", "```\na\n^```\nq", null);
        Case("closing fence line down does nothing", "down", "```\na\n^```\nq", null);
        Case("selection of code lines ending on the closing line does nothing", "down", "```\n{a\nb\n```}\nq", null);
        Case("selection of code lines up to the last one still stops at the closer", "down", "```\n{a\nb\n}```\nq", null);
        Case("a tilde fence line inside a backtick fence is code and moves", "down", "```\n^~~~\na\n```", "```\na\n^~~~\n```");
        Case("a backtick-looking line inside a tilde fence is code and moves", "down", "~~~\n^```\na\n~~~", "~~~\na\n^```\n~~~");
        Case("plain text document: fence marks are plain lines", "txt-up", "a\n```\n^b", "a\n^b\n```");
        Case("opener 2500 lines above: last code line down does nothing", "down", "```\n" + far + "^z\n```\nq", null);
        Case("fence of 2500 lines: first code line up does nothing", "up", "p\n```\n^z\n" + far + "```", null);
        Case("opener 2500 lines above: a code line still moves among code lines", "up", "```\n" + far + "^z\nc\n```\nq", "```\n" + far.Substring(0, far.Length - 2) + "^z\nc\nc\n```\nq");
        Case("opener 2500 lines above: plain line below the closer jumps the whole block", "up", "```\n" + far + "```\n^x", "^x\n```\n" + far + "```");
        Case("opener 2500 lines above: plain line above the opener jumps the whole block down", "down", "^x\n```\n" + far + "```\nq", "```\n" + far + "```\n^x\nq");

        // 2.6.0 R5 (S#11): >FenceReach (100,000) lines deep declines rather than guessing the fence state.
        string over = Repeat("c\n", 100005);
        Case("opener >100k lines above: code line down declines safely (S#11)", "down", "```\n" + over + "^z\n```\nq", null);
        Case("opener >100k lines above: code line up declines safely (S#11)", "up", "```\n" + over + "a\n^z\n```\nq", null);
        Case("opener >100k lines above: duplicate code line declines safely (S#11)", "dup-down", "```\n" + over + "^z\n```\nq", null);

        // 2.6.0 R5 (N4 = K7): duplicating fence opener/closer or selection touching a fence edge is declined.
        Case("duplicate opening fence line does nothing (N4/K7)", "dup-down", "p\n^```\na\n```", null);
        Case("duplicate closing fence line up does nothing (N4/K7)", "dup-up", "```\na\n^```\nq", null);
        Case("duplicate closing fence line down does nothing (N4/K7)", "dup-down", "```\na\n^```\nq", null);
        Case("duplicate selection including opening fence does nothing (N4/K7)", "dup-down", "{```\na}\n```", null);
        Case("duplicate selection ending on closing fence does nothing (N4/K7)", "dup-down", "```\n{a\n```}\nq", null);
        Case("duplicate inner code line still copies (N4/K7)", "dup-down", "```\n^a\nb\n```", "```\na\n^a\nb\n```");
        Case("plain text document: duplicate fence line still copies (N4/K7)", "txt-dup-down", "a\n^```\nb", "a\n```\n^```\nb");

        // 2.6.0 R5 (K4-commands): CommonMark forbids backticks in a backtick fence's info string.
        Case("K4: inline backtick run in paragraph moves normally", "down", "^```foo```\nbar", "bar\n^```foo```");
        Case("K4: inline backtick run in paragraph duplicates normally", "dup-down", "^```foo```\nbar", "```foo```\n^```foo```\nbar");
        Case("K4: tilde fence with backticks in info string is still a fence", "down", "~~~foo`bar\n^a\n~~~\nq", null);

        // 2.6.0 R7 (#10): when list-item scan hits ScanLimit (2000) and a continuation may follow, decline instead of truncating.
        string deepBody = Repeat("  cont\n", 2005);
        Case("R7-#10: list item with >2000 continuations down declines safely", "down", "^- head\n" + deepBody + "- next", null);
        Case("R7-#10: list item with >2000 continuations dup-down declines safely", "dup-down", "^- head\n" + deepBody + "- next", null);
        Case("R7-#10: sibling up across >2000 continuation lines declines safely", "up", "- head\n" + deepBody + "^- next", null);
        Case("R7-#10: list item with 2005 blanks before continuation down declines safely", "down", "^- head\n" + Repeat("\n", 2005) + "  tail\n- next", null);

        // 2.6.0 R11: shared MarkdownCodeMap block rules prevent literal ``` inside front matter, <pre>, <table>, and $$ from acting as fences.
        Case("R11: move line down across ``` inside front matter", "down", "---\n^alpha\n```\n---", "---\n```\n^alpha\n---");
        Case("R11: list item moves up after front matter with ```", "up", "---\nnote: |\n  ```\n---\n- a\n  child\n^- b", "---\nnote: |\n  ```\n---\n^- b\n- a\n  child");
        Case("R11: move line down across ``` inside <pre>", "down", "<pre>\n^alpha\n```\nbeta\n</pre>", "<pre>\n```\n^alpha\nbeta\n</pre>");
        Case("R11: list item moves up after <pre> with ```", "up", "<pre>\n```\n</pre>\n- a\n  child\n^- b", "<pre>\n```\n</pre>\n^- b\n- a\n  child");
        Case("R11: ordered item with <pre> holding ``` and numbered line duplicates cleanly", "dup-down", "^1. first\n   <pre>\n```\n   2. in\n   </pre>\n2. second", "1. first\n   <pre>\n```\n   2. in\n   </pre>\n^2. first\n   <pre>\n```\n   2. in\n   </pre>\n3. second");
        Case("R11: move line down across ``` inside HTML table", "down", "<table>\n<tr><td>^alpha</td></tr>\n```\n<tr><td>beta</td></tr>\n</table>", "<table>\n```\n<tr><td>^alpha</td></tr>\n<tr><td>beta</td></tr>\n</table>");
        Case("R11: list item moves up after HTML table with ```", "up", "<table>\n<tr><td>x</td></tr>\n```\n</table>\n- a\n  child\n^- b", "<table>\n<tr><td>x</td></tr>\n```\n</table>\n^- b\n- a\n  child");
        Case("R11: move line down across ``` inside $$ math", "down", "$$\n^alpha\n```\nbeta\n$$", "$$\n```\n^alpha\nbeta\n$$");
        Case("R11: list item moves up after $$ math with ```", "up", "$$\n```\n$$\n- a\n  child\n^- b", "$$\n```\n$$\n^- b\n- a\n  child");
        Case("R12-#7: list item above unindented closed fence moves item alone", "down", "^- item\n```\ncode\n```\nafter", "```\ncode\n```\n^- item\nafter");
        Case("R12-#7: list item above unindented closed fence duplicates item alone", "dup-down", "^- item\n```\ncode\n```\nafter", "- item\n^- item\n```\ncode\n```\nafter");
        Case("R12-#7: list item below unindented closed fence jumps fence cleanly on up", "up", "- item\n```\ncode\n```\n^- after", "- item\n^- after\n```\ncode\n```");
        Case("R12-#7: list item above indented closed fence still moves fence with it", "down", "^- item\n  ```\ncol0\n  ```\nafter", "after\n^- item\n  ```\ncol0\n  ```");
    }

    static void RunVerbatimCases() {
        VerbatimMoveCases("HTML pre", "<pre>", "alpha", "beta", "</pre>");
        VerbatimMoveCases("display math", "$$", "alpha", "beta", "$$");
        VerbatimMoveCases("HTML table", "<table>", "<tr><td>alpha</td></tr>", "<tr><td>beta</td></tr>", "</table>");
        Case("line below front matter cannot jump the header ending in dots", "up", "---\na: 1\nb: 2\n...\n^paragraph", null);
        Case("S7-06 moving body up keeps front matter ending in dashes at the top", "up", "---\ntitle: Notes\n---\n^Body", null);
        Case("front matter body cannot swap with its opener", "up", "---\n^a: 1\nb: 2\n---\nparagraph", null);
        Case("front matter body cannot swap with its closer", "down", "---\na: 1\n^b: 2\n---\nparagraph", null);
        Case("front matter delimiter cannot move alone", "down", "---\na: 1\n^---\nparagraph", null);
        Case("unclosed HTML pre body cannot move", "down", "<pre>\n^alpha\nbeta", null);
        Case("HTML pre closer beyond the HTML line cap", "down", "^paragraph\n<pre>\n" + Repeat("code\n", 200) + "</pre>", null);
        Case("list-owned HTML pre is not split at unindented content", "up", "- a\n  <pre>\ncol0\n</pre>\n^- b", "^- b\n- a\n  <pre>\ncol0\n</pre>");
        Case("a list item with a partial HTML pre selection cannot move", "up", "p\n{- a\n  <pre>\ncol0}\n</pre>", null);
        Case("HTML pre nested in another HTML container has its own extent", "down", "<div>\n^p\n<pre>\na\n</pre>\n</div>", "<div>\n<pre>\na\n</pre>\n^p\n</div>");
        string[] singles = { "<pre>alpha</pre>", "$$ alpha $$", "<table><tr><td>alpha</td></tr></table>" };
        foreach (string line in singles) {
            Case("single-line block jumped down " + line, "down", "^paragraph\n" + line, line + "\n^paragraph");
            Case("single-line block jumped up " + line, "up", line + "\n^paragraph", "^paragraph\n" + line);
            string selected = line.Replace("alpha", "{alpha}");
            string original = "before\n" + selected + "\nafter";
            Case("single-line block moves up " + line, "up", original, selected + "\nbefore\nafter");
            Case("single-line block moves down " + line, "down", original, "before\nafter\n" + selected);
            Case("single-line block duplicates up " + line, "dup-up", original, "before\n" + selected + "\n" + line + "\nafter");
            Case("single-line block duplicates down " + line, "dup-down", original, "before\n" + line + "\n" + selected + "\nafter");
        }
    }

    static void RunDetailsCases() {
        const string block = "<details>\n<summary>title</summary>\nbody\n</details>";
        const string summaryCaret = "<details>\n<summary>ti^tle</summary>\nbody\n</details>";
        Case("BH-05 the line below jumps over closed details", "up", block + "\n^outside", "^outside\n" + block);
        Case("BH-05 the line above jumps over closed details", "down", "^outside\n" + block, block + "\n^outside");
        Case("BH-05 moving the summary moves all details", "down", summaryCaret + "\noutside", "outside\n" + summaryCaret);
        Case("BH-05 moving the opener moves all details", "up", "outside\n^" + block, "^" + block + "\noutside");
        Case("BH-05 duplicating the summary copies all details", "dup-down", summaryCaret, block + "\n" + summaryCaret, true);
        Case("BH-05 duplicating the closer copies all details", "dup-up", block.Replace("</details>", "^</details>"),
            block.Replace("</details>", "^</details>") + "\n" + block);
        Case("BH-05 selection starting outside cannot cut a details block", "dup-down", "{outside\n<details>\n<summary>title</summary>}\nbody\n</details>", null);
        Case("BH-05 an unpaired details opener cannot be crossed", "down", "^outside\n<details>\n<summary>title</summary>\nbody", null);
        Case("BH-05 a details-looking tag in fenced code is not a container", "down", "```\n^<details>\nliteral\n```", "```\nliteral\n^<details>\n```");
        string nested = "<details open>\n<summary>outer</summary>\n```\n</details>\n```\n" + block + "\n</details>";
        Case("BH-05 nested details and apparent closers in code stay with outer details", "up", nested + "\n^outside", "^outside\n" + nested);
        Case("BH-05 a list-owned details block moves with its parent", "up", "- a\n  " + block + "\n- ^b", "- ^b\n- a\n  " + block);
        string numberedDetails = "\n   " + block.Replace("body", "2. not a sibling");
        Case("BH-05 ordered duplicate does not renumber the details body", "dup-down", "1. ^first" + numberedDetails + "\n2. second",
            "1. first" + numberedDetails + "\n2. ^first" + numberedDetails + "\n3. second");
        TextDocument doc = new TextDocument(block);
        int first, last;
        bool unknown;
        bool found = MarkdownLivePreview.TryVerbatimBlockExtent(doc, doc.GetLineByNumber(1), 3, out first, out last, out unknown);
        Tally("BH-05 details extent over caller bound is unknown", !found && unknown, null);
    }

    static void VerbatimMoveCases(string name, string opener, string a, string b, string closer) {
        string block = opener + "\n" + a + "\n" + b + "\n" + closer;
        Case(name + " jumped down atomically", "down", "^paragraph\n" + block, block + "\n^paragraph");
        Case(name + " jumped up atomically", "up", block + "\n^paragraph", "^paragraph\n" + block);
        Case(name + " interior moves as plain lines", "down", opener + "\n^" + a + "\n" + b + "\n" + closer, opener + "\n" + b + "\n^" + a + "\n" + closer);
        Case(name + " interior stays below opener", "up", opener + "\n^" + a + "\n" + b + "\n" + closer, null);
        Case(name + " interior stays above closer", "down", opener + "\n" + a + "\n^" + b + "\n" + closer, null);
        Case(name + " opener cannot move alone", "up", "paragraph\n^" + block, null);
        Case(name + " closer cannot move alone", "down", opener + "\n" + a + "\n" + b + "\n^" + closer + "\nparagraph", null);
        Case(name + " selection ending inside block cannot move", "up", "p\n{paragraph\n" + opener + "\n" + a + "}\n" + b + "\n" + closer, null);
        Case(name + " unclosed opener cannot be crossed", "down", "^paragraph\n" + opener + "\n" + a, null);
        TextDocument doc = new TextDocument(block);
        int first, last;
        bool unknown;
        bool found = MarkdownLivePreview.TryVerbatimBlockExtent(doc, doc.GetLineByNumber(1), 3, out first, out last, out unknown);
        Tally(name + " extent over caller bound is unknown", !found && unknown, null);
    }

    static void CheckR5(string name, bool ok, string detail) {
        cases++;
        if (ok) {
            passed++;
            report.Append("PASS ").Append(name).Append('\n');
        } else {
            failed++;
            report.Append("FAIL ").Append(name);
            if (detail != null) report.Append(": ").Append(detail);
            report.Append('\n');
        }
    }

    static void RunR5CommandCases() {
        // K4-commands in MarkdownCommands: "```foo```" does not open a fence.
        TextDocument k4Doc = new TextDocument("```foo```\nbar");
        CommandResult k4Bold = MarkdownCommands.ToggleInline(k4Doc, 10, 3, "**");
        // ToggleInline may return the two markers as separate edits; compare the applied text (same order as MarkdownTableCommandsTests.Apply).
        string k4After = null;
        if (k4Bold != null) { TextDocument k4Edited = new TextDocument(k4Doc.Text); for (int i = 0; i < k4Bold.Edits.Count; i++) k4Edited.Replace(k4Bold.Edits[i].Offset, k4Bold.Edits[i].Length, k4Bold.Edits[i].Text); k4After = k4Edited.Text; }
        CheckR5("K4: Bold after ```foo``` paragraph formats normally",
            k4After == "```foo```\n**bar**",
            k4After == null ? "null" : k4After.Replace("\n", "\\n"));

        TextDocument k4SelDoc = new TextDocument("```foo```\nbar\n```\n");
        CommandResult k4Sel = MarkdownCommands.RemoveSelectionWithFences(k4SelDoc, 0, 3, false);
        CheckR5("K4: RemoveSelectionWithFences ignores non-fence ```foo``` line", k4Sel == null, k4Sel == null ? null : "unexpected edits");

        TextDocument k4TildeDoc = new TextDocument("~~~foo`bar\nbar\n~~~\n");
        CommandResult k4TildeSel = MarkdownCommands.RemoveSelectionWithFences(k4TildeDoc, 0, 3, false);
        if (k4TildeSel != null) {
            for (int i = 0; i < k4TildeSel.Edits.Count; i++) {
                SourceEdit edit = k4TildeSel.Edits[i];
                k4TildeDoc.Replace(edit.Offset, edit.Length, edit.Text);
            }
        }
        CheckR5("K4: tilde fence with backtick in info string pairs cleanly on fence deletion",
            k4TildeSel != null && k4TildeDoc.Text == "bar\n",
            "text=[" + Show(k4TildeDoc.Text) + "]");

        // K15-commands: single-pass RemoveSelectionWithFences handles partial selection spanning two fence blocks.
        TextDocument k15Doc = new TextDocument("```\na\n```\nmid\n```\nb\n```\n");
        CommandResult k15Res = MarkdownCommands.RemoveSelectionWithFences(k15Doc, 6, 12, false);
        if (k15Res != null) {
            for (int i = 0; i < k15Res.Edits.Count; i++) {
                SourceEdit edit = k15Res.Edits[i];
                k15Doc.Replace(edit.Offset, edit.Length, edit.Text);
            }
        }
        CheckR5("K15: RemoveSelectionWithFences removes both touched fence pairs in one pass",
            k15Res != null && k15Doc.Text == "a\nb\n",
            "text=[" + Show(k15Doc.Text) + "]");

        // K15-commands: MayStartFence ignores lines with < 3 markers and avoids OpenFenceAbove walk.
        var nonFence = new StringBuilder();
        for (int i = 0; i < 2000; i++) nonFence.Append("`inline`\n~~strike~~\n");
        TextDocument k15SkipDoc = new TextDocument(nonFence.ToString());
        CommandResult k15Skip = MarkdownCommands.RemoveSelectionWithFences(k15SkipDoc, 10, k15SkipDoc.TextLength - 20, false);
        CheckR5("K15: RemoveSelectionWithFences skips non-fence backtick/tilde lines cleanly", k15Skip == null, null);
    }

    static void RunInlineGuardCases() {
        Cut("cut closing bold", "**hel{lo** wo}rld", true);
        Cut("cut opening bold", "{**hel}lo** world", true);
        Cut("inside a bold pair", "**{hello} world**", false);
        Cut("whole bold pair", "{**hello**} world", false);
        Cut("whole bold pair and text", "x {**hello** wo}rld", false);
        Cut("one marker of a bold pair", "{**hello} world**", true);
        Cut("tag pair held whole", "<span style=\"c\">{te}xt</span>", false);
        Cut("closing tag without its opener", "<span style=\"c\">te{xt</span>}", true);
        Cut("start inside a tag", "<span sty{le=\"c\">te}xt</span>", true);
        Cut("highlight cut", "==hi{gh== li}ght", true);
        Cut("highlight inside", "==h{igh}t==", false);
        Cut("strike cut", "~~x{~~ y}", true);
        Cut("strike whole", "{~~x~~}", false);
        Cut("snake_case word is text", "{snake_case} word", false);
        Cut("emphasis underscores held whole", "a {_b_} c", false);
        Cut("emphasis underscore cut", "a _b{_ c}", true);
        Cut("plain text", "plain {text} here", false);
        Cut("less-than sign as text", "a {< b >} c", false);
        Touch("inside a link label", "[{foo}](https://old.example)", true);
        Touch("a whole link", "{[foo](https://old.example)}", true);
        Touch("the address part of a link", "[foo](https://o{ld.exam}ple)", true);
        Touch("inside an image alt", "![{alt}](x.png)", true);
        Touch("inside a reference link", "[foo][{ref}]", true);
        Touch("plain text next to a link", "see [a](u) and {plain}", false);
        Touch("plain text before a link", "{see} [a](u)", false);
        Touch("a task box is not a link", "- [ ] {task}", false);
        Touch("parentheses in prose", "text {a(b)c} more", false);
        Touch("escaped bracket", "x \\[{y}\\] z", false);
        Touch("link spelling inside code", "`[{x}](y)`", false);
        Touch("email autolink", "<u@{host}.example>", true);
        Touch("incomplete definition", "{[id]}:", false);
        Cut("quoted greater-than inside a tag", "<span title=\"a>{b}\">x</span>", true);
        Cut("punctuation-blocked emphasis remains literal when selected", "a{*\"b} the rest\"*", false);
    }

    static void RunWebAddressCases() {
        Web("https address", "https://example.com/a?b=1&c=2", true);
        Web("http address", "http://example.com", true);
        Web("upper case scheme", "HTTPS://Example.com/Path", true);
        Web("trailing line break", "https://example.com/x\r\n", true);
        Web("trailing blanks", "https://example.com/x  ", true);
        Web("space inside", "https://example.com/a b", false);
        Web("two lines", "https://example.com/a\nhttps://example.com/b", false);
        Web("ftp", "ftp://example.com/x", false);
        Web("www only", "www.example.com", false);
        Web("mailto", "mailto:a@b.co", false);
        Web("scheme only", "https://", false);
        Web("empty", "", false);
        Web("null", null, false);
        Web("sentence with an address", "see https://example.com now", false);
        HtmlCase("html fragment holding only the address", "<html><body><!--StartFragment--><a href=\"https://example.com\">https://example.com</a><!--EndFragment--></body></html>", "https://example.com", true);
        HtmlCase("html link with a page title as text", "<html><body><!--StartFragment--><a href=\"https://example.com\">Example site</a><!--EndFragment--></body></html>", "https://example.com", true);
        HtmlCase("html link to another address", "<html><body><!--StartFragment--><a href=\"https://other.example\">Example site</a><!--EndFragment--></body></html>", "https://example.com", false);
        HtmlCase("html link with text around it", "<html><body><!--StartFragment-->see <a href=\"https://example.com\">Example site</a> now<!--EndFragment--></body></html>", "https://example.com", false);
        HtmlCase("html two links", "<html><body><!--StartFragment--><a href=\"https://example.com\">a</a><a href=\"https://example.com\">b</a><!--EndFragment--></body></html>", "https://example.com", false);
        HtmlCase("html fragment with an image", "<html><body><!--StartFragment--><img src=\"x.png\">https://example.com<!--EndFragment--></body></html>", "https://example.com", false);
        HtmlCase("html without fragment markers", "<html><body>https://example.com</body></html>", "https://example.com", false);
        HtmlCase("html visible text is the address inside markup", "<html><body><!--StartFragment--><b>https://example.com</b><!--EndFragment--></body></html>", "https://example.com", true);
        HtmlCase("quoted greater-than does not end a clipboard tag", Fragment("<span title='a>b'>https://example.com</span>"), "https://example.com", true);
        // 2.6.0 review (Neon bug hunt 17): malformed or huge CF_HTML must neither hang nor match.
        string address = "https://example.com";
        HtmlTimed("html many unclosed anchors", Fragment(Repeat("<a href=\"x\">", 1200)), address, false);
        HtmlTimed("html many unclosed anchors, no quotes", Fragment(Repeat("<a href=", 1900)), address, false);
        HtmlTimed("html many less-than signs without a greater-than", Fragment(Repeat("<", 15000)), address, false);
        HtmlTimed("html many nested open tags then an address", Fragment(Repeat("<b", 7000) + address), address, false);
        HtmlTimed("html over the size cap", Fragment(Repeat("<a href=\"x\">y</a>", 200000)), address, false);
        HtmlTimed("html fragment over its cap even when it holds the address link", Fragment("<a href=\"" + address + "\">" + address + "</a>" + new String(' ', 20000)), address, false);
        HtmlTimed("html address link inside the cap still matches", Fragment("<a href=\"" + address + "\">Example site</a>" + new String(' ', 2000)), address, true);
    }

    static string Fragment(string inner) {
        return "<html><body><!--StartFragment-->" + inner + "<!--EndFragment--></body></html>";
    }

    static string Repeat(string piece, int count) {
        StringBuilder text = new StringBuilder(piece.Length * count);
        for (int i = 0; i < count; i++) text.Append(piece);
        return text.ToString();
    }
    #endregion

    #region Runner
    static void Case(string name, string op, string input, string expected) {
        Case(name, op, input, expected, false);
    }

    static void Case(string name, string op, string input, string expected, bool crlf) {
        cases++;
        string detail = null;
        bool ok;
        try {
            ok = RunCase(op, input, expected, crlf, out detail);
        } catch (Exception ex) {
            ok = false;
            detail = "exception " + ex.GetType().Name + ": " + ex.Message;
        }
        if (ok) {
            passed++;
            report.Append("PASS ").Append(name).Append('\n');
        } else {
            failed++;
            report.Append("FAIL ").Append(name);
            if (detail != null) report.Append(": ").Append(detail);
            report.Append('\n');
        }
    }

    static bool RunCase(string op, string input, string expected, bool crlf, out string detail) {
        detail = null;
        bool markdown = true;
        if (op.StartsWith("txt-", StringComparison.Ordinal)) {
            markdown = false;
            op = op.Substring(4);
        }
        bool duplicate = op.StartsWith("dup-", StringComparison.Ordinal);
        if (duplicate) op = op.Substring(4);
        bool up = op == "up";
        string text;
        int start;
        int length;
        ParseMarked(crlf ? input.Replace("\n", "\r\n") : input, out text, out start, out length);
        TextDocument document = new TextDocument(text);
        CommandResult result = duplicate
            ? LineMoveCommands.Duplicate(document, start, length, up, markdown, crlf ? "\r\n" : "\n")
            : LineMoveCommands.Move(document, start, length, up, markdown);
        if (expected == null) {
            if (result == null) return true;
            detail = "expected no change, got edits";
            return false;
        }
        if (result == null) {
            detail = "expected a change, got null";
            return false;
        }
        for (int i = 0; i < result.Edits.Count; i++) {
            SourceEdit edit = result.Edits[i];
            document.Replace(edit.Offset, edit.Length, edit.Text);
        }
        string actual = Mark(document.Text, result.SelectionStart, result.SelectionLength);
        string wanted = crlf ? expected.Replace("\n", "\r\n") : expected;
        if (String.Equals(actual, wanted, StringComparison.Ordinal)) return true;
        detail = "expected [" + Show(wanted) + "] got [" + Show(actual) + "]";
        return false;
    }

    static void ParseMarked(string marked, out string text, out int start, out int length) {
        int open = marked.IndexOf('{');
        if (open >= 0) {
            int close = marked.IndexOf('}', open + 1);
            text = marked.Remove(close, 1).Remove(open, 1);
            start = open;
            length = close - open - 1;
            return;
        }
        int caret = marked.IndexOf('^');
        text = marked.Remove(caret, 1);
        start = caret;
        length = 0;
    }

    static string Mark(string text, int start, int length) {
        if (start < 0 || length < 0 || start + length > text.Length) return "(selection out of range " + start + "," + length + ") " + text;
        if (length == 0) return text.Insert(start, "^");
        return text.Insert(start + length, "}").Insert(start, "{");
    }

    static string Show(string value) {
        return value.Replace("\r", "\\r").Replace("\n", "\\n");
    }

    static void Web(string name, string text, bool expected) {
        cases++;
        bool actual = LinkPasteRules.IsSingleWebAddress(text);
        if (actual == expected) {
            passed++;
            report.Append("PASS web address ").Append(name).Append('\n');
        } else {
            failed++;
            report.Append("FAIL web address ").Append(name).Append(": expected ").Append(expected).Append(" got ").Append(actual).Append('\n');
        }
    }

    // "{" and "}" mark the selection inside a one-line text.
    static void ParseLine(string marked, out string line, out int from, out int to) {
        int open = marked.IndexOf('{');
        int close = marked.IndexOf('}', open + 1);
        line = marked.Remove(close, 1).Remove(open, 1);
        from = open;
        to = close - 1;
    }

    static void Cut(string name, string marked, bool expected) {
        string line;
        int from;
        int to;
        ParseLine(marked, out line, out from, out to);
        Tally("inline pair " + name, LinkPasteRules.CutsInlinePair(line, from, to) == expected, "expected " + expected + " for [" + marked + "]");
    }

    static void Touch(string name, string marked, bool expected) {
        string line;
        int from;
        int to;
        ParseLine(marked, out line, out from, out to);
        Tally("link guard " + name, LinkPasteRules.TouchesLinkOrReference(line, from, to) == expected, "expected " + expected + " for [" + marked + "]");
    }

    // The markup must be refused (or accepted) and the call must come back fast.
    static void HtmlTimed(string name, string html, string address, bool expected) {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        bool actual = LinkPasteRules.HtmlIsOnlyAddress(html, address);
        watch.Stop();
        Tally("web address " + name, actual == expected && watch.ElapsedMilliseconds < 1500, "expected " + expected + " got " + actual + " in " + watch.ElapsedMilliseconds + " ms");
    }

    static void Host(string name, bool ok, string detail) {
        Tally("host " + name, ok, detail);
    }

    static void Tally(string name, bool ok, string detail) {
        cases++;
        if (ok) {
            passed++;
            report.Append("PASS ").Append(name).Append('\n');
        } else {
            failed++;
            report.Append("FAIL ").Append(name);
            if (detail != null) report.Append(": ").Append(detail.Replace("\r", "\\r").Replace("\n", "\\n"));
            report.Append('\n');
        }
    }

    static void HtmlCase(string name, string html, string address, bool expected) {
        cases++;
        bool actual = LinkPasteRules.HtmlIsOnlyAddress(html, address);
        if (actual == expected) {
            passed++;
            report.Append("PASS web address ").Append(name).Append('\n');
        } else {
            failed++;
            report.Append("FAIL web address ").Append(name).Append(": expected ").Append(expected).Append(" got ").Append(actual).Append('\n');
        }
    }
    #endregion
}

// The host half of the probe: a MainWindow offscreen (the same shape UiFixProbe and EditExtrasProbe use), the
// key handler called directly with a faked modifier state (MainWindow.LineMoveModifiersProbe), no SendInput and
// no clipboard: TryPasteUrlAsLink gets an in-memory DataObject. IME states (ImeBusy and friends) cannot be
// produced here; the guards are read from the code.
internal static class LineMoveHostProbe {
    const System.Reflection.BindingFlags Members = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    const string Alpha = "alpha\nbeta\ngamma";
    static Action<string, bool, string> note;

    internal static void Run(string dir, Action<string, bool, string> report) {
        note = report;
        if (System.Windows.Application.Current == null) new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        System.Threading.SynchronizationContext previousContext = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        try {
            string markdown = Write(dir, "linemove-host.md", Alpha);
            string plain = Write(dir, "linemove-host.txt", "one\ntwo\nthree");
            MoveCases(markdown);
            VerbatimUndoCase(markdown);
            FoldedViewCases(markdown);
            PlainCases(plain);
            FirstDelimiterCases(Write(dir, "linemove-first-delimiter.txt", "one"));
            MarkdownFirstDelimiterCases(markdown);
            UrlCases(dir);
        } finally {
            List<System.Windows.Window> open = new List<System.Windows.Window>();
            if (System.Windows.Application.Current != null) foreach (System.Windows.Window candidate in System.Windows.Application.Current.Windows) open.Add(candidate);
            foreach (System.Windows.Window candidate in open) {
                try {
                    MainWindow editor = candidate as MainWindow;
                    if (editor != null) Discard(editor);
                    candidate.Close();
                } catch (Exception) {
                }
            }
            MainWindow.LineMoveModifiersProbe = null;
            System.Threading.SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    static string Write(string dir, string name, string text) {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    // Alt+Up/Down, Shift+Alt+Up/Down, Ctrl+Shift+Alt+Up/Down, Ctrl+D through LineMoveKeys.
    static void MoveCases(string markdown) {
        MainWindow window = OpenDoc(markdown, true);
        try {
            SourceEditor editor = SourceOf(window);
            System.Windows.Input.Key down = System.Windows.Input.Key.Down;
            System.Windows.Input.Key up = System.Windows.Input.Key.Up;
            System.Windows.Input.ModifierKeys alt = System.Windows.Input.ModifierKeys.Alt;
            System.Windows.Input.ModifierKeys shiftAlt = System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift;
            System.Windows.Input.ModifierKeys all = System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift | System.Windows.Input.ModifierKeys.Control;
            note("md document opened in edit mode", editor.Document.Text == Alpha, "text=[" + editor.Document.Text + "]");

            editor.Select(0, 0);
            Pump(50);
            bool handled = SendKey(window, down, alt);
            Pump(150);
            note("Alt+Down moves the line, is handled, caret follows", handled && editor.Document.Text == "beta\nalpha\ngamma" && editor.CaretIndex == 5, "handled=" + handled + " text=[" + editor.Document.Text + "] caret=" + editor.CaretIndex);
            Call(window, "Undo");
            Pump(150);
            note("one undo step takes the move back", editor.Document.Text == Alpha, "text=[" + editor.Document.Text + "]");

            editor.Select(0, 0);
            Pump(50);
            handled = SendKey(window, down, shiftAlt);
            Pump(150);
            note("Shift+Alt+Down duplicates the line below and is handled", handled && editor.Document.Text == "alpha\nalpha\nbeta\ngamma" && editor.CaretIndex == 6, "handled=" + handled + " text=[" + editor.Document.Text + "] caret=" + editor.CaretIndex);
            Call(window, "Undo");
            Pump(150);
            note("one undo step takes the duplicate back", editor.Document.Text == Alpha, "text=[" + editor.Document.Text + "]");

            editor.Select(6, 0);
            Pump(50);
            handled = SendKey(window, up, shiftAlt);
            Pump(150);
            note("Shift+Alt+Up duplicates the line above", handled && editor.Document.Text == "alpha\nbeta\nbeta\ngamma" && editor.CaretIndex == 6, "handled=" + handled + " text=[" + editor.Document.Text + "] caret=" + editor.CaretIndex);
            Call(window, "Undo");
            Pump(150);
            note("undo after duplicate up", editor.Document.Text == Alpha, "text=[" + editor.Document.Text + "]");

            editor.Select(6, 0);
            Pump(50);
            handled = SendKey(window, up, alt);
            Pump(150);
            note("Alt+Up moves the second line up", handled && editor.Document.Text == "beta\nalpha\ngamma" && editor.CaretIndex == 0, "handled=" + handled + " text=[" + editor.Document.Text + "] caret=" + editor.CaretIndex);
            Call(window, "Undo");
            Pump(150);
            note("undo after Alt+Up", editor.Document.Text == Alpha, "text=[" + editor.Document.Text + "]");

            editor.Select(0, 0);
            Pump(50);
            handled = SendKey(window, up, alt);
            Pump(100);
            note("Alt+Up on the first line is handled and changes nothing", handled && editor.Document.Text == Alpha, "handled=" + handled + " text=[" + editor.Document.Text + "]");

            editor.Select(6, 0);
            Pump(50);
            handled = SendKey(window, System.Windows.Input.Key.D, System.Windows.Input.ModifierKeys.Control);
            Pump(100);
            note("Ctrl+D does nothing and is swallowed", handled && editor.Document.Text == Alpha, "handled=" + handled + " text=[" + editor.Document.Text + "]");

            handled = SendKey(window, down, all);
            Pump(100);
            note("Ctrl+Shift+Alt+Down is handled (box selection) and never edits", handled && editor.Document.Text == Alpha, "handled=" + handled + " text=[" + editor.Document.Text + "]");

            handled = SendKey(window, down, System.Windows.Input.ModifierKeys.None);
            bool home = SendKey(window, System.Windows.Input.Key.Home, alt);
            note("plain Down and Alt+Home are left to the editor", !handled && !home, "down=" + handled + " altHome=" + home);

            ResetCase(window, "alpha\nbeta\ngamma\ndelta", false);
            var area = editor.TextArea;
            area.Selection = new ICSharpCode.AvalonEdit.Editing.RectangleSelection(area,
                new ICSharpCode.AvalonEdit.TextViewPosition(1, 2), new ICSharpCode.AvalonEdit.TextViewPosition(3, 3));
            handled = SendKey(window, down, alt);
            Pump();
            note("R10-12 rectangle moves all three lines", handled && editor.Document.Text == "delta\nalpha\nbeta\ngamma" &&
                editor.Document.GetText(editor.SelectionStart, editor.SelectionLength) == "alpha\nbeta\ngamma", "text=[" + editor.Document.Text + "]");
            ResetCase(window, Alpha, false);

            window.SetMode(false);
            Pump(200);
            editor.Select(0, 0);
            handled = SendKey(window, down, alt);
            bool copied = SendKey(window, down, shiftAlt);
            Pump(100);
            note("reading mode: Alt+Down and Shift+Alt+Down are handled and change nothing", handled && copied && editor.Document.Text == Alpha && editor.IsReadOnly, "handled=" + handled + "/" + copied + " readOnly=" + editor.IsReadOnly + " text=[" + editor.Document.Text + "]");
        } finally {
            Discard(window);
            window.Close();
        }
    }

    static void VerbatimUndoCase(string markdown) {
        MainWindow window = OpenDoc(markdown, true);
        try {
            const string block = "<pre>\nalpha\nbeta\n</pre>";
            const string original = "paragraph\n" + block + "\nafter";
            ResetCase(window, original, false);
            SourceEditor editor = SourceOf(window);
            editor.Select(1, 3);
            Pump();
            bool handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt);
            Pump();
            note("Alt+Down jumps a whole HTML pre and preserves the selection", handled &&
                editor.Document.Text == block + "\nparagraph\nafter" && editor.SelectionStart == block.Length + 2 && editor.SelectionLength == 3,
                "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("one undo step restores a whole HTML pre jump", editor.Document.Text == original,
                "text=[" + editor.Document.Text + "]");

            const string numbered = "9. First\n   - child a\n10. Second\n    - child b";
            ResetCase(window, numbered, false);
            editor.Select(3, 0);
            handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt);
            Pump();
            note("Alt+Down preserves children across marker width", handled && editor.Document.Text ==
                "9. Second\n   - child b\n10. First\n    - child a", "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("one undo restores move and dependent indentation", editor.Document.Text == numbered, "text=[" + editor.Document.Text + "]");

            ResetCase(window, numbered, false);
            editor.Select(3, 0);
            handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift);
            Pump();
            note("duplicate preserves children across marker width", handled && editor.Document.Text ==
                "9. First\n   - child a\n10. First\n    - child a\n11. Second\n    - child b", "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("one undo restores duplicate and dependent indentation", editor.Document.Text == numbered, "text=[" + editor.Document.Text + "]");
        } finally {
            Discard(window);
            window.Close();
        }
    }

    static void FoldedViewCases(string markdown) {
        MainWindow window = OpenDoc(markdown, true);
        try {
            SourceEditor editor = SourceOf(window);
            foreach (bool folds in new[] { true, false }) foreach (bool duplicate in new[] { false, true }) {
                string name = (duplicate ? "duplicate" : "move") + (folds ? " below folds" : " without folds");
                string text = V290Probe.FoldedView("a\nb\nc", folds), changed = V290Probe.FoldedView(duplicate ? "a\na\nb\nc" : "b\na\nc", folds);
                ResetCase(window, text, false);
                bool ready = V290Probe.PlaceFoldedView(window, folds);
                editor.Select(editor.Document.GetLineByNumber(window.ProbeLineOf("a")).Offset, 0);
                Pump(50);
                string top = window.ProbeTopLine(), headings = window.ProbeFoldedHeadings;
                int depth = window.ProbeUndoDepth;
                SendKey(window, System.Windows.Input.Key.Down, duplicate ? System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift : System.Windows.Input.ModifierKeys.Alt);
                Pump(80);
                note(name + " keeps the view and adds one undo step", ready && editor.Document.Text == changed && window.ProbeTopLine() == top && window.ProbeUndoDepth == depth + 1,
                    "ready=" + ready + " " + top + " became " + window.ProbeTopLine() + " depth=" + window.ProbeUndoDepth);
                note(name + " keeps the folds", window.ProbeFoldedHeadings == headings && (!folds || window.ProbeLineFolded(window.ProbeLineOf("hidden 1"))), window.ProbeFoldedHeadings);
                Call(window, "Undo");
                Pump(80);
                note(name + " undo keeps the view", editor.Document.Text == text && window.ProbeTopLine() == top, top + " became " + window.ProbeTopLine());
                note(name + " undo keeps the folds", window.ProbeFoldedHeadings == headings && (!folds || window.ProbeLineFolded(window.ProbeLineOf("hidden 1"))), window.ProbeFoldedHeadings);
            }
        } finally {
            Discard(window);
            window.Close();
        }
    }

    static void PlainCases(string plain) {
        MainWindow window = OpenDoc(plain, true);
        try {
            SourceEditor editor = SourceOf(window);
            editor.Select(0, 0);
            Pump(50);
            bool handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt);
            Pump(150);
            note("TXT: Alt+Down moves the line", handled && editor.Document.Text == "two\none\nthree", "handled=" + handled + " text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump(150);
            note("TXT: one undo step", editor.Document.Text == "one\ntwo\nthree", "text=[" + editor.Document.Text + "]");
            handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift);
            Pump(150);
            note("TXT: Shift+Alt+Down duplicates", handled && editor.Document.Text == "one\none\ntwo\nthree", "handled=" + handled + " text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump(150);
        } finally {
            Discard(window);
            window.Close();
        }
    }

    static void FirstDelimiterCases(string path) {
        MainWindow window = OpenDoc(path, true);
        try {
            SourceEditor editor = SourceOf(window);
            window.ToggleDocumentNewline();
            Pump();
            editor.Select(0, 0);
            bool handled = SendKey(window, System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift);
            Pump();
            note("one-line TXT: duplicate uses the selected CRLF", handled && window.DocumentNewlineCaption == "CRLF" && editor.Document.Text == "one\r\none" && editor.CaretIndex == 5, "handled=" + handled + " text=[" + editor.Document.Text + "]");
            editor.Select(editor.Document.TextLength, 0);
            var data = new System.Windows.DataObject();
            data.SetData(System.Windows.DataFormats.UnicodeText, "\ntwo\nthree");
            Call(window, "PasteData", data, false);
            Pump();
            const string crlf = "one\r\none\r\ntwo\r\nthree";
            note("TXT paste uses the same delimiter as duplicate", editor.Document.Text == crlf, "text=[" + editor.Document.Text + "]");
            window.ToggleDocumentNewline();
            Pump();
            note("newline toggle works after duplicate and paste", window.DocumentNewlineCaption == "LF" && editor.Document.Text == "one\none\ntwo\nthree", "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("one undo restores all CRLF delimiters and the caption", window.DocumentNewlineCaption == "CRLF" && editor.Document.Text == crlf, "text=[" + editor.Document.Text + "]");

            editor.EndTypingRun();
            // Insert directly to exercise the mixed editing buffer: ordinary file open and paste normalize.
            editor.Document.Insert(editor.Document.TextLength, "\nmixed\rtail\r");
            Pump();
            const string mixed = crlf + "\nmixed\rtail\r";
            const string lf = "one\none\ntwo\nthree\nmixed\ntail\n";
            var status = (System.Windows.Controls.Primitives.ButtonBase)FieldOf(window, "newlineToggle");
            note("mixed delimiter fixture starts at CRLF", editor.Document.Text == mixed && status.IsEnabled && window.DocumentNewlineCaption == "CRLF", "text=[" + editor.Document.Text + "] enabled=" + status.IsEnabled + " caption=" + window.DocumentNewlineCaption + " content=" + status.Content);
            status.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Pump();
            note("mixed delimiter status switch normalizes all breaks to LF", editor.Document.Text == lf && window.DocumentNewlineCaption == "LF", "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("mixed delimiter undo restores exact text and CRLF status", editor.Document.Text == mixed && window.DocumentNewlineCaption == "CRLF", "text=[" + editor.Document.Text + "]");
            Call(window, "Undo");
            Pump();
            note("the edit before mixed normalization still undoes at the original offset", editor.Document.Text == crlf && window.DocumentNewlineCaption == "CRLF", "text=[" + editor.Document.Text + "]");
            Call(window, "Redo");
            Pump();
            note("redone earlier edit recreates the original mixed buffer", editor.Document.Text == mixed, "text=[" + editor.Document.Text + "]");
            Call(window, "Redo");
            Pump();
            note("mixed delimiter redo normalizes all breaks to LF again", editor.Document.Text == lf && window.DocumentNewlineCaption == "LF", "text=[" + editor.Document.Text + "]");
        } finally {
            Call(window, "DiscardEditExitChanges");
            Discard(window);
            window.Close();
        }
    }

    static void MarkdownFirstDelimiterCases(string path) {
        MainWindow window = OpenDoc(path, true);
        try {
            SourceEditor editor = SourceOf(window);
            string[] inputs = { "- word", "**word**" };
            string[] expected = { "- word\r\n- ", "**wo**\r\n**rd**" };
            int[] positions = { 6, 4 };
            for (int i = 0; i < inputs.Length; i++) {
                ResetCase(window, inputs[i], false);
                window.ToggleDocumentNewline();
                editor.Select(positions[i], 0);
                Pump();
                var result = Call(window, "SourceEnter") as CommandResult;
                if (result != null) Call(window, "ApplyKeyResult", result);
                Pump();
                note("first Markdown delimiter follows CRLF: " + inputs[i], window.DocumentNewlineCaption == "CRLF" && editor.Document.Text == expected[i], "text=[" + editor.Document.Text + "]");
                Call(window, "DiscardEditExitChanges");
            }
        } finally {
            Discard(window);
            window.Close();
        }
    }

    // TryPasteUrlAsLink with an in-memory DataObject: the address over a selection, no clipboard involved.
    static void UrlCases(string dir) {
        string livePath = Write(dir, "linemove-url.md", "seed");
        string rawPath = Write(dir, "linemove-url-raw.md", "seed");
        MainWindow liveWindow = OpenDoc(livePath, true);
        MainWindow rawWindow = OpenDoc(rawPath, true);
        try {
            string address = "https://example.com";
            UrlCase(liveWindow, "prose line with a pipe is no table: the link is made", "foo | bar", 0, 9, address, true, "<ins>[foo | bar](https://example.com)</ins>", false);
            UrlCase(liveWindow, "prose line with a pipe, address holding a pipe", "foo | bar", 0, 3, "https://example.com/a|b", true, "<ins>[foo](https://example.com/a|b)</ins> | bar", false);
            UrlCase(liveWindow, "address with a bracket-free word", "plain word here", 6, 4, address, true, "plain <ins>[word](https://example.com)</ins> here", false);
            UrlCase(liveWindow, "parentheses in the selected text's link target are encoded", "plain word here", 6, 4, "https://en.wikipedia.org/wiki/Foo_(bar)", true, "plain <ins>[word](https://en.wikipedia.org/wiki/Foo_%28bar%29)</ins> here", false);
            UrlCase(liveWindow, "over an existing link label", "see [foo](https://old.example) now", 5, 3, address, false, "see [foo](https://old.example) now", false);
            UrlCase(rawWindow, "over an existing link label in the 원문 view", "see [foo](https://old.example) now", 5, 3, address, false, "see [foo](https://old.example) now", true);
            UrlCase(liveWindow, "selection that cuts a bold pair", "**hello** world", 5, 7, address, false, "**hello** world", false);
            UrlCase(rawWindow, "selection that cuts a bold pair in the 원문 view", "**hello** world", 5, 7, address, false, "**hello** world", true);
            UrlCase(liveWindow, "selection across two bold pairs", "**a** and **b**", 2, 11, address, false, "**a** and **b**", false);
            UrlCase(rawWindow, "selection across two bold pairs in the 원문 view", "**a** and **b**", 2, 11, address, false, "**a** and **b**", true);
            // 11-29: code stays verbatim in the 원문 view too (no live preview to say "code" there).
            UrlCase(rawWindow, "inside a fenced block in the 원문 view", "```\nword here\n```", 4, 4, address, false, "```\nword here\n```", true);
            UrlCase(rawWindow, "inside an inline code span in the 원문 view", "a `code word` b", 3, 4, address, false, "a `code word` b", true);
            UrlCase(rawWindow, "plain prose in the 원문 view still links", "plain word here", 6, 4, address, true, "plain <ins>[word](https://example.com)</ins> here", true);
            // 11-29 Neon review: <code> tags are code too; in a table row a backtick pair does not cross a "|".
            UrlCase(rawWindow, "inside a <code> tag in the 원문 view", "a <code>foo</code> b", 8, 3, address, false, "a <code>foo</code> b", true);
            UrlCase(rawWindow, "table cell between backticks of other cells in the 원문 view", "| a | b | c |\n|---|---|---|\n| x `y | target | z` w |", 37, 6, address, true, "| a | b | c |\n|---|---|---|\n| x `y | <ins>[target](https://example.com)</ins> | z` w |", true);
            UrlCase(rawWindow, "mismatched table header/delimiter keeps line inline-code in the 원문 view", "| a | b |\n| --- |\n| `y | target | z` |", 25, 6, address, false, "| a | b |\n| --- |\n| `y | target | z` |", true);
            UrlCase(rawWindow, "backticks on two lines of a paragraph do not make inline code in the 원문 view", "`open\ntarget\nclose`", 6, 6, address, true, "`open\n<ins>[target](https://example.com)</ins>\nclose`", true);
            // A browser link copy (HTML) pasted into a fenced block in the 원문 view stays plain text, as in the live views.
            RawHtmlPasteCase(rawWindow);
            // 11-29: a <pre> block is code in the 원문 view as in the live preview; a fence opened more than 2000 lines up too.
            UrlCase(rawWindow, "inside a <pre> block in the 원문 view", "<pre>\nword here\n</pre>", 6, 4, address, false, "<pre>\nword here\n</pre>", true);
            UrlCase(rawWindow, "after a closed <pre> block in the 원문 view still links", "<pre>\nx\n</pre>\nword here", 15, 4, address, true, "<pre>\nx\n</pre>\n<ins>[word](https://example.com)</ins> here", true);
            // A pasted address is both label and target; only the target's parentheses are encoded.
            string addressLink = "[https://example.com](https://example.com)";
            string underlinedLink = "<ins>" + addressLink + "</ins>";
            UrlCase(liveWindow, "caret paste writes an underlined link", "a b", 2, 0, address, true, "a " + underlinedLink + "b", false);
            UrlCase(rawWindow, "caret paste writes an underlined link in the 원문 view", "a b", 2, 0, address, true, "a " + underlinedLink + "b", true);
            UrlCase(liveWindow, "caret paste keeps parentheses in the link label only", "x ", 2, 0, "https://en.wikipedia.org/wiki/Foo_(bar)", true, "x <ins>[https://en.wikipedia.org/wiki/Foo_(bar)](https://en.wikipedia.org/wiki/Foo_%28bar%29)</ins>", false);
            UrlCase(liveWindow, "caret paste after ! needs no escape before a new underline", "x!", 2, 0, address, true, "x!" + underlinedLink, false);
            UrlCase(liveWindow, "caret paste after ! inside an underline escapes the bang", "<ins>x! tail</ins>", 7, 0, address, true, "<ins>x\\!" + addressLink + " tail</ins>", false);
            var parsedLink = MarkdownLivePreview.ParseInlineText(SourceOf(liveWindow).Document.Text, false);
            note("address paste: escaped bang inside underline stays a link", parsedLink.Links != null && parsedLink.Links.Count == 1 && parsedLink.Links[0].Start == 8 && parsedLink.Links[0].Url == address, "expected one link immediately after the escaped bang");
            UrlCase(liveWindow, "caret paste inside a link label stays plain", "see [foo](https://old.example) now", 6, 0, address, false, "see [foo](https://old.example) now", false);
            UrlCase(rawWindow, "caret paste inside a link label in the 원문 view stays plain", "see [foo](https://old.example) now", 6, 0, address, false, "see [foo](https://old.example) now", true);
            UrlCase(liveWindow, "caret paste right after a link creates a second link", "see [foo](https://old.example) now", 30, 0, address, true, "see [foo](https://old.example)" + underlinedLink + " now", false);
            UrlCase(rawWindow, "caret paste inside an inline code span in the 원문 view stays plain", "a `code` b", 4, 0, address, false, "a `code` b", true);
            string far = "```\n" + new StringBuilder().Insert(0, "a\n", 2500).ToString() + "word here\n```";
            UrlCase(rawWindow, "inside a fence opened 2500 lines up in the 원문 view", far, 4 + 5000, 4, address, false, far, true);
        } finally {
            Discard(liveWindow);
            liveWindow.Close();
            Discard(rawWindow);
            rawWindow.Close();
        }
    }

    static void RawHtmlPasteCase(MainWindow window) {
        string url = "https://example.com/a_b";
        RawHtmlPaste(window, "browser link copy inside a fenced block in the 원문 view stays plain", "```\nword here\n```", 4, 4, url, url, "```\n" + url + " here\n```");
        // 11-29 Sol r4 #6: the caret just before a closing backtick / </code> is inside the pair; just after it is not.
        RawHtmlPaste(window, "browser link copy just before a closing backtick in the 원문 view stays plain", "a `code` b", 7, 0, url, "Site", "a `codeSite` b");
        RawHtmlPaste(window, "browser link copy just before </code> in the 원문 view stays plain", "a <code>code</code> b", 12, 0, url, "Site", "a <code>codeSite</code> b");
        string plainUrl = "https://example.com/a";
        RawHtmlPaste(window, "browser link copy just after a closing backtick in the 원문 view converts", "a `code` b", 8, 0, plainUrl, "Site", "a `code`[Site](" + plainUrl + ") b");
        // 11-29 Sol r4 #7: a "```" inside front matter YAML opens no fence for the body below.
        RawHtmlPaste(window, "browser link copy in prose after front matter with a fence-looking YAML line converts", "---\nk: |\n  ```\n---\nword here", 19, 4, plainUrl, "Site", "---\nk: |\n  ```\n---\n[Site](" + plainUrl + ") here");
        // 11-29 Sol r10 #9 / #2: single-line <pre>word</pre> is literal code in 원문 view, and a lone ``` inside a multiline <table> does not mark prose below as code.
        RawHtmlPaste(window, "browser link copy inside single-line <pre> in the 원문 view stays plain", "<pre>word here</pre>", 5, 4, url, "Site", "<pre>Site here</pre>");
        RawHtmlPaste(window, "browser link copy with URL label inside single-line <pre> in the 원문 view stays plain", "<pre>word here</pre>", 5, 4, url, url, "<pre>" + url + " here</pre>");
        RawHtmlPaste(window, "browser link copy just before </pre> in the 원문 view stays plain", "<pre>word</pre>", 9, 0, url, "Site", "<pre>wordSite</pre>");
        RawHtmlPaste(window, "browser link copy in prose after single-line <pre> in the 원문 view converts", "<pre>code</pre>\nword here", 16, 4, plainUrl, "Site", "<pre>code</pre>\n[Site](" + plainUrl + ") here");
        RawHtmlPaste(window, "browser link copy in prose below lone fence inside multiline HTML table in the 원문 view converts", "<table>\n<tr><td>\n```\n</td></tr>\n</table>\nword here", 41, 4, plainUrl, "Site", "<table>\n<tr><td>\n```\n</td></tr>\n</table>\n[Site](" + plainUrl + ") here");
        // 11-29 r11-B #10: Excel TSV range pasted inside code in 원문 view stays verbatim (not converted to a pipe table);
        // outside code in 원문 view it still converts to a Markdown pipe table.
        string tsv = "a\tb\r\n1\t2";
        RawExcelTsvPaste(window, "excel TSV inside fenced code in the 원문 view stays verbatim", "```\nword\n```", 4, 4, tsv, "```\na\tb\n1\t2\n```");
        RawExcelTsvPaste(window, "excel TSV inside <pre> in the 원문 view stays verbatim", "<pre>\nword\n</pre>", 6, 4, tsv, "<pre>\na\tb\n1\t2\n</pre>");
        RawExcelTsvPaste(window, "excel TSV inside front matter in the 원문 view stays verbatim", "---\nk: v\n---\nbody", 7, 1, tsv, "---\nk: a\tb\n1\t2\n---\nbody");
        RawExcelTsvPaste(window, "excel TSV inside inline code span in the 원문 view stays verbatim", "a `code` b", 3, 4, tsv, "a `a\tb\n1\t2` b");
        RawExcelTsvPaste(window, "excel TSV outside code in the 원문 view converts to pipe table", "prose\nword", 6, 4, tsv, "prose\n| a | b |\n| --- | --- |\n| 1 | 2 |");
    }

    static void RawExcelTsvPaste(MainWindow window, string name, string text, int start, int length, string tsv, string expected) {
        ResetCase(window, text, true);
        SourceEditor editor = SourceOf(window);
        editor.Select(start, length);
        Pump();
        System.Windows.DataObject data = new System.Windows.DataObject();
        data.SetData(System.Windows.DataFormats.UnicodeText, tsv);
        data.SetData("Csv", "a,b\r\n1,2");
        data.SetData(System.Windows.DataFormats.Html, "Version:0.9\r\nStartHTML:0\r\nEndHTML:0\r\nStartFragment:0\r\nEndFragment:0\r\n<html><body><!--StartFragment--><col width=64><!--EndFragment--></body></html>");
        System.Reflection.MethodInfo method = typeof(MainWindow).GetMethod("PasteData", Members);
        object answer = method == null ? null : method.Invoke(window, new object[] { data, false });
        Pump();
        note("address paste: " + name, editor.Document.Text == expected, "result=" + answer + " text=[" + editor.Document.Text + "]");
    }

    static void RawHtmlPaste(MainWindow window, string name, string text, int start, int length, string url, string label, string expected) {
        ResetCase(window, text, true);
        SourceEditor editor = SourceOf(window);
        editor.Select(start, length);
        Pump();
        System.Windows.DataObject data = new System.Windows.DataObject();
        data.SetData(System.Windows.DataFormats.UnicodeText, label);
        data.SetData(System.Windows.DataFormats.Html, "Version:0.9\r\nStartHTML:0\r\nEndHTML:0\r\nStartFragment:0\r\nEndFragment:0\r\n<html><body><!--StartFragment--><a href=\"" + url + "\">" + label + "</a><!--EndFragment--></body></html>");
        System.Reflection.MethodInfo method = typeof(MainWindow).GetMethod("LivePaste", Members);
        object answer = method == null ? null : method.Invoke(window, new object[] { data, false, label });
        Pump();
        note("address paste: " + name, editor.Document.Text == expected, "result=" + answer + " text=[" + editor.Document.Text + "]");
    }

    static void UrlCase(MainWindow window, string name, string text, int start, int length, string url, bool linked, string expected, bool raw) {
        ResetCase(window, text, raw);
        SourceEditor editor = SourceOf(window);
        editor.Select(start, length);
        Pump();
        System.Reflection.MethodInfo method = typeof(MainWindow).GetMethod("TryPasteUrlAsLink", Members);
        object answer = method == null ? null : method.Invoke(window, new object[] { new System.Windows.DataObject(), url, false });
        Pump();
        bool result = answer is bool && (bool)answer;
        note("address paste: " + name, result == linked && editor.Document.Text == expected, "result=" + answer + " text=[" + editor.Document.Text + "]");
    }

    static bool SendKey(MainWindow window, System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers) {
        SourceEditor editor = SourceOf(window);
        System.Windows.PresentationSource presentation = System.Windows.PresentationSource.FromVisual(editor.TextArea);
        if (presentation == null) presentation = System.Windows.PresentationSource.FromVisual(window);
        System.Windows.Input.KeyEventArgs args = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, presentation, Environment.TickCount, key);
        args.RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent;
        MainWindow.LineMoveModifiersProbe = modifiers;
        try {
            typeof(MainWindow).GetMethod("LineMoveKeys", Members).Invoke(window, new object[] { editor.TextArea, args });
        } finally {
            MainWindow.LineMoveModifiersProbe = null;
        }
        return args.Handled;
    }

    static void FieldSet(MainWindow window, string name, object value) {
        System.Reflection.FieldInfo field = typeof(MainWindow).GetField(name, Members);
        if (field != null) field.SetValue(window, value);
    }

    static void ResetCase(MainWindow window, string text, bool raw) {
        MainWindow.LineMoveModifiersProbe = null;
        Call(window, "CancelEditorRefresh");
        Call(window, "ClearStatusNotice");
        Call(window, "ClearTypingStyle");
        Discard(window);
        FieldSet(window, "savedBaseline", null);
        FieldSet(window, "recoveredDocument", false);
        FieldSet(window, "textMode", false);
        FieldSet(window, "savedTextMode", false);
        FieldSet(window, "documentNewline", "\n");
        window.SetText(text);
        object editingObj = FieldOf(window, "editing");
        bool isEditing = editingObj is bool && (bool)editingObj;
        if (!isEditing) window.SetMode(true);
        System.Windows.Controls.CheckBox preview = FieldOf(window, "preview") as System.Windows.Controls.CheckBox;
        if (preview != null && (preview.IsChecked == true) != raw) preview.IsChecked = raw;
        Discard(window);
        FieldSet(window, "saved", text);
        SourceEditor editor = SourceOf(window);
        if (editor != null) {
            editor.BreakTypingRun();
            editor.ClearDragSource();
            editor.Select(0, 0);
            editor.ScrollToVerticalOffset(0);
        }
        Pump();
    }

    static MainWindow OpenDoc(string path, bool edit) {
        MainWindow window = new MainWindow { ShowInTaskbar = false, ShowActivated = false, Width = 1000, Height = 720 };
        window.Show();
        window.Left = -20000;
        window.Top = -20000;
        window.UpdateLayout();
        Pump();
        typeof(MainWindow).GetMethod("LoadFileCore", Members).Invoke(window, new object[] { path });
        Pump();
        window.SetMode(edit);
        Pump();
        return window;
    }

    static SourceEditor SourceOf(MainWindow window) {
        return (SourceEditor)FieldOf(window, "source");
    }

    static object FieldOf(MainWindow window, string name) {
        System.Reflection.FieldInfo field = typeof(MainWindow).GetField(name, Members);
        return field == null ? null : field.GetValue(window);
    }

    static object Call(MainWindow window, string name, params object[] args) {
        System.Reflection.MethodInfo method = typeof(MainWindow).GetMethod(name, Members);
        return method == null ? null : method.Invoke(window, args);
    }

    // Every window of the probe is thrown away: tabs and window are marked saved first so Close cannot prompt.
    static void Discard(MainWindow window) {
        object documents = typeof(MainWindow).GetField("documents", Members).GetValue(window);
        if (documents != null) {
            foreach (object tab in (System.Collections.IEnumerable)documents) {
                Type type = tab.GetType();
                System.Reflection.FieldInfo textField = type.GetField("Text", Members);
                System.Reflection.FieldInfo savedField = type.GetField("Saved", Members);
                System.Reflection.FieldInfo recoveredField = type.GetField("Recovered", Members);
                System.Reflection.FieldInfo dirtyField = type.GetField("Dirty", Members);
                if (textField != null && savedField != null) savedField.SetValue(tab, textField.GetValue(tab));
                if (recoveredField != null) recoveredField.SetValue(tab, false);
                if (dirtyField != null) dirtyField.SetValue(tab, false);
            }
        }
        System.Reflection.PropertyInfo text = typeof(MainWindow).GetProperty("text", Members);
        System.Reflection.FieldInfo saved = typeof(MainWindow).GetField("saved", Members);
        if (text != null && saved != null) saved.SetValue(window, text.GetValue(window, null));
        System.Reflection.PropertyInfo plainText = typeof(MainWindow).GetProperty("PlainText", Members);
        System.Reflection.FieldInfo savedTextMode = typeof(MainWindow).GetField("savedTextMode", Members);
        if (plainText != null && savedTextMode != null) savedTextMode.SetValue(window, plainText.GetValue(window, null));
        System.Reflection.FieldInfo recovered = typeof(MainWindow).GetField("recoveredDocument", Members);
        if (recovered != null) recovered.SetValue(window, false);
    }

    static void Pump() {
        System.Windows.Threading.DispatcherFrame frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(delegate { frame.Continue = false; }));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    static void Pump(int milliseconds) {
        System.Windows.Threading.DispatcherFrame frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.DispatcherTimer timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        Pump();
    }
}
}
