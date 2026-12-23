using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MDNote {
// --inline-spans-probe <outDir>: pure checks for MarkdownInlineSpans on single lines. Every
// case parses the line with the live preview's own inline parser (ParseInlineText), builds the
// span map and then runs Enter (StepOut + Split) or a selection replacement (Rebalance). The
// probe class is kept separate so helper names never land in MainWindow. Writes
// inline-spans-PASS.txt when every case passes, otherwise inline-spans-FAIL.txt with the
// failing cases, the same convention as the other probes.
internal static class MarkdownInlineSpansTests {
    internal static int Run(string outDir) {
        string dir;
        try {
            dir = Path.GetFullPath(outDir);
            Directory.CreateDirectory(dir);
        } catch (Exception) {
            return 2;
        }
        var failures = new List<string>();
        int cases = 0;
        int exit = 0;
        try {
            RunEnterCases(failures, ref cases);
            RunSelectCases(failures, ref cases);
            RunNestedRestoreCases(failures, ref cases);
            RunUnderscoreCases(failures, ref cases);
            RunBuildCases(failures, ref cases);
            RunCrCase(failures, ref cases);
            RunReviewFixCases(failures, ref cases);
            RunSpanColorCases(failures, ref cases);
            RunLargeFootnoteIndexCase(failures, ref cases);
            RunCodeFusionCases(failures, ref cases);
            RunEdgeBlankAndPlannerCases(failures, ref cases);
        } catch (Exception ex) {
            exit = 2;
            failures.Add("EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
        }
        try {
            string passFile = Path.Combine(dir, "inline-spans-PASS.txt");
            string failFile = Path.Combine(dir, "inline-spans-FAIL.txt");
            if (exit == 0 && failures.Count == 0) {
                if (File.Exists(failFile)) File.Delete(failFile);
                File.WriteAllText(passFile, "PASS\n", new UTF8Encoding(false));
            } else {
                if (File.Exists(passFile)) File.Delete(passFile);
                var report = new StringBuilder();
                for (int i = 0; i < failures.Count; i++) report.Append("FAIL ").Append(failures[i]).Append('\n');
                report.Append("\nCases: ").Append(cases.ToString(CultureInfo.InvariantCulture))
                    .Append("  FAIL: ").Append(failures.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                report.Append("Result: FAIL\n");
                File.WriteAllText(failFile, report.ToString(), new UTF8Encoding(false));
            }
        } catch (Exception) {
            exit = 2;
        }
        if (exit == 0 && failures.Count > 0) exit = 1;
        return exit;
    }

    static void RunCodeFusionCases(List<string> failures, ref int cases) {
        SelectCase(failures, ref cases, "B27 delete between single fences fuses code", "`a`x`b`", 2, 5, "", "`ab`", 2);
        SelectCase(failures, ref cases, "B27 delete between double fences fuses code", "``a`b`` x ``c`d``", 5, 12, "", "``a`bc`d``", 5);
        SelectCase(failures, ref cases, "B27 delete between mixed fences fuses code", "`a` x ``b`c``", 2, 8, "", "``ab`c``", 3);
        SelectCase(failures, ref cases, "B27 padded fusion with typed text drops pad", "` ab `x`c`", 3, 7, "Z", "`aZc`", 3);
        CodeEnterCase(failures, ref cases, "E6 enter inside fenced code with backtick", "``a`bc``", 5, "``a`b``\n`c`", 9);
        CodeEnterCase(failures, ref cases, "E6 enter inside padded code", "` a b `", 3, "`a`\n`b`", 5);
        string text = "`xy`";
        CommandResult paste = MainWindow.PlanSpanBalancedPaste(Build(text), text, 0, 2, 0, "a`b\nc", "\n", false, true, null);
        string pasted = paste == null ? null : Apply(text, paste);
        Check(failures, ref cases, "E6 multi-line paste inside code re-encodes fences",
            pasted == "``xa`b``\n`cy`" && paste.SelectionStart == 11,
            paste == null ? "null plan" : "got " + Describe(pasted) + " caret " + paste.SelectionStart.ToString(CultureInfo.InvariantCulture));
    }

    static void CodeEnterCase(List<string> failures, ref int cases, string name, string text, int caret, string expected, int expectedCaret) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        int left, right;
        string closing, opening;
        bool split = MarkdownInlineSpans.Split(spans, text, caret, out left, out right, out closing, out opening);
        if (!split) { Check(failures, ref cases, name, false, "no split"); return; }
        string leftSpace = text.Substring(left, caret - left);
        string codeLeft, codeRight;
        int lead;
        MainWindow.SplitInlineCode(spans, text, caret, ref left, ref right, ref closing, ref opening, out codeLeft, out codeRight, out lead);
        string inserted = codeLeft + closing + leftSpace + "\n" + opening + codeRight;
        string result = text.Substring(0, left) + inserted + text.Substring(right);
        int placed = left + inserted.Length - codeRight.Length + lead;
        Check(failures, ref cases, name, result == expected && placed == expectedCaret,
            "got " + Describe(result) + " caret " + placed.ToString(CultureInfo.InvariantCulture));
    }

    static string Apply(string text, CommandResult result) {
        var document = new ICSharpCode.AvalonEdit.Document.TextDocument(text);
        var edits = new List<SourceEdit>(result.Edits);
        edits.Sort(delegate(SourceEdit a, SourceEdit b) { return b.Offset.CompareTo(a.Offset); });
        foreach (SourceEdit edit in edits) document.Replace(edit.Offset, edit.Length, edit.Text);
        return document.Text;
    }

    static void RunSpanColorCases(List<string> failures, ref int cases) {
        string[][] samples = {
            new[] { "<span style=\"background-color:#FFF3CD\">Note</span>", "" },
            new[] { "<span style='background-color:#FFFFFF;  COLOR : #222222'>Badge</span>", "color:#222222;" },
            new[] { "<span style=' color:red; border-color:blue; text-decoration-color:green'>Note</span>", "color:red;" },
            new[] { "<span style=\"background-image:url('x;color:red;y'); font-size:18px\">Note</span>", "font-size:18px;" },
            new[] { "<span style='font-size:18px background-color:red; COLOR:blue'>Note</span>", "color:blue;font-size:18px background-color;" },
            new[] { "<font color='#D1242F'>Alert</font>", "color:#D1242F;" }
        };
        foreach (string[] sample in samples) {
            InlineHtml.Tag tag = InlineHtml.Read(sample[0], 0);
            string actual = tag == null ? null : InlineHtml.StyleSource(sample[0], tag);
            Check(failures, ref cases, "R14-03 foreground declaration " + sample[0], actual == sample[1], actual);
        }
    }

    static void RunLargeFootnoteIndexCase(List<string> failures, ref int cases) {
        string text = new string('x', 1048577) + "\n```\n[^n]\n```\ntext [^n]\n[^n]: body\n[id]: https://example.test";
        var snapshot = new ICSharpCode.AvalonEdit.Document.TextDocument(text).CreateSnapshot();
        var map = MarkdownLivePreview.Session.ScanFootnotes(snapshot);
        MarkdownLivePreview.Session.FootnoteEntry note, link;
        bool ok = map.TryGetValue("n", out note) && note.FirstReference == text.IndexOf("[^n]", text.IndexOf("text ", StringComparison.Ordinal), StringComparison.Ordinal) &&
            note.LineNumber == 6 && map.TryGetValue("id", out link) && link.LinkLineNumber == 7;
        Check(failures, ref cases, "large footnote index skips fenced reference", ok, null);
    }

    static void RunEnterCases(List<string> failures, ref int cases) {
        // "m **[ab](#x)** n" with the caret on all four marker edges and inside the label.
        EnterCase(failures, ref cases, "enter link before opener", "m **[ab](#x)** n", 4, "m ", "**[ab](#x)** n");
        EnterCase(failures, ref cases, "enter link after bracket", "m **[ab](#x)** n", 5, "m ", "**[ab](#x)** n");
        EnterCase(failures, ref cases, "enter link inside label", "m **[ab](#x)** n", 6, "m **[a](#x)**", "**[b](#x)** n");
        EnterCase(failures, ref cases, "enter link before tail", "m **[ab](#x)** n", 7, "m **[ab](#x)**", " n");
        EnterCase(failures, ref cases, "enter crossed triple", "***ab***", 4, "***a***", "***b***");
        EnterCase(failures, ref cases, "enter adjacency after opener", "**a***b*", 2, "", "**a***b*");
        EnterCase(failures, ref cases, "enter adjacency inside closer run", "**a***b*", 4, "**a**", "*b*");
        EnterCase(failures, ref cases, "enter adjacency before neighbour", "**a***b*", 6, "**a**", "*b*");
        EnterCase(failures, ref cases, "enter adjacent bold strike", "**a**~~b~~", 5, "**a**", "~~b~~");
        EnterCase(failures, ref cases, "enter tag and bold",
            "<span style=\"color:red\">**ab**</span>", 27,
            "<span style=\"color:red\">**a**</span>", "<span style=\"color:red\">**b**</span>");
        EnterCase(failures, ref cases, "enter bold around code", "**`ab`**", 4, "**`a`**", "**`b`**");
        EnterCase(failures, ref cases, "enter padded code", "` a b `", 3, "` a`", "`b `");
        EnterCase(failures, ref cases, "enter reference link", "[ab][id]", 2, "[a][id]", "[b][id]");
        EnterCase(failures, ref cases, "enter right after link bracket", "m [ab](#x) n", 3, "m ", "[ab](#x) n");
        EnterCase(failures, ref cases, "enter plain bold", "m **ab** n", 5, "m **a**", "**b** n");
        // Table cells go through the same inline parse.
        EnterCase(failures, ref cases, "enter table cell bold", "| **ab** |", 5, true, "| **a**", "**b** |");
    }

    static void RunSelectCases(List<string> failures, ref int cases) {
        // Select-Z over "b** " (content b, closer, space): only the selected text goes, the
        // unselected a stays and the closer is restored after Z.
        SelectCase(failures, ref cases, "select replaces content and closer", "m **ab** n", 5, 9, "Z", "m **aZ**n", 6);
        // The whole content selected with the markers outside: the markers survive.
        SelectCase(failures, ref cases, "select replaces whole content", "m **ab** n", 4, 6, "Z", "m **Z** n", 5);
        // Deleting the whole content removes the empty pair ("****" never remains).
        SelectCase(failures, ref cases, "select deletes whole content", "m **ab** n", 4, 6, "", "m  n", 2);
        // Opener only inside. The text takes the format of the first selected character: a
        // selection that starts before the pair (visible "m a") keeps it plain and restores the
        // opener after it; one that starts on the opener (visible "a") puts it inside the pair.
        SelectCase(failures, ref cases, "select starting before opener keeps text plain", "m **ab** n", 0, 5, "Z", "Z**b** n", 1);
        SelectCase(failures, ref cases, "select starting on opener keeps text bold", "m **ab** n", 2, 5, "Z", "m **Zb** n", 5);
        SelectCase(failures, ref cases, "select deletes opener side", "m **ab** n", 2, 5, "", "m **b** n", 2);
        // Closer side mirror: a selection that begins on the closer (visible " n") is outside the pair.
        SelectCase(failures, ref cases, "select starting on closer keeps text plain", "m **ab** n", 6, 9, "Z", "m **ab**Zn", 9);
        // The same visible selection written with the markers outside or inside gives one result.
        SelectCase(failures, ref cases, "select whole pair with markers inside", "m **ab** n", 2, 8, "Z", "m **Z** n", 5);
        SelectCase(failures, ref cases, "select whole pair keeps blank text out", "m **ab** n", 2, 8, " ", "m   n", 3);
        // A selection across two pairs that took characters from both ends merges them.
        SelectCase(failures, ref cases, "select across two pairs merges", "**a** **b**", 2, 9, "Z", "**Z**", 3);
        // Nested pairs lose every empty level together, never "****".
        SelectCase(failures, ref cases, "select deletes nested content", "**~~a~~**", 4, 5, "", "", 0);
        SelectCase(failures, ref cases, "select replaces nested content", "**~~a~~**", 4, 5, "Z", "**~~Z~~**", 5);
        // A selection that runs from one line into the next is rebalanced as one joined line.
        JoinCase(failures, ref cases, "select across lines merges pairs", "m **ab** n", "p **cd** q", 5, 15, "Z", "m **aZd** q", 6);
        JoinCase(failures, ref cases, "select across lines deletes", "m **ab** n", "p **cd** q", 5, 15, "", "m **ad** q", 5);
        JoinCase(failures, ref cases, "line break only fuses bold runs", "**abc**", "**def**", 7, 7, "", "**abcdef**", 5);
        JoinCase(failures, ref cases, "joining a word after emphasis repairs the closer", "_abc_", "def", 5, 5, "", "*abc*def", 5);
        JoinCase(failures, ref cases, "joining before emphasis repairs the opener", "hello", "_world_", 5, 5, "", "hello*world*", 5);
        // Links: tail only, opener only, and the label emptied by a delete.
        SelectCase(failures, ref cases, "select replaces link tail", "m [ab](#x) n", 4, 10, "Z", "m [aZ](#x) n", 5);
        SelectCase(failures, ref cases, "select replaces link opener", "m [ab](#x) n", 2, 3, "Z", "m Z[ab](#x) n", 3);
        SelectCase(failures, ref cases, "select deletes link label", "m [ab](#x) n", 3, 5, "", "m  n", 2);
        // A tag whose content is deleted goes whole.
        SelectCase(failures, ref cases, "select deletes tag content",
            "<span style=\"color:red\">ab</span>", 24, 26, "", "", 0);
        // Both markers and characters outside the pair inside the selection: the pair disappears.
        SelectCase(failures, ref cases, "select replaces pair and its neighbour", "m **ab** n", 1, 8, "Z", "mZ n", 2);
        SelectCase(failures, ref cases, "select crossed triple closer", "***ab***", 4, 8, "Z", "***aZ***", 5);
        // A trailing space typed with the replacement moves outside the restored closer.
        SelectCase(failures, ref cases, "select replacement trailing space", "m **ab** n", 5, 9, "Z ", "m **aZ** n", 6);
        // The restored opener takes the whitespace after it with it (outside the pair).
        SelectCase(failures, ref cases, "select tag opener with space",
            "<span style=\"color:red\"> ab</span>", 0, 24, "Z",
            "Z <span style=\"color:red\">ab</span>", 1);
        // Only the gap between two pairs selected (visible " "): the new text is plain between them.
        SelectCase(failures, ref cases, "select gap between adjacent pairs", "**a** **b**", 3, 8, "Z", "**a**Z**b**", 6);
        SelectCase(failures, ref cases, "select deletes between adjacent pairs", "**a** **b**", 3, 8, "", "**ab**", 3);
        // A plain insertion (no selection) never repairs or removes a pair.
        SelectCase(failures, ref cases, "insert keeps pair", "**a**", 2, 2, "Z", "**Za**", 3);
        SelectCase(failures, ref cases, "no-op keeps pair", "**a**", 2, 2, "", "**a**", 2);
        // An atomic unit is replaced as plain text, never split or restored.
        SelectCase(failures, ref cases, "select replaces image", "m ![alt](x) n", 2, 11, "Z", "m Z n", 3);
    }

    // Nested pairs of different kinds: the restored closers keep their source order, inner to outer.
    static void RunNestedRestoreCases(List<string> failures, ref int cases) {
        SelectCase(failures, ref cases, "select restores link around bold in order", "m [**ab**](#x) n", 6, 15, "Z", "m [**aZ**](#x)n", 7);
        SelectCase(failures, ref cases, "select restores bold around code in order", "m **`ab`** n", 6, 11, "Z", "m **`aZ`**n", 7);
        string colored = "m [**<span style=\"color:#FF0000\">ab</span>**](#x) n";
        int start = colored.IndexOf("b</span>", StringComparison.Ordinal);
        int end = colored.IndexOf(") n", StringComparison.Ordinal) + 2;
        SelectCase(failures, ref cases, "select restores link bold tag in order", colored, start, end, "Z",
            "m [**<span style=\"color:#FF0000\">aZ</span>**](#x)n", colored.IndexOf("ab</span>", StringComparison.Ordinal) + 2);
    }

    // Underscore emphasis next to a word character stops parsing, so the pair is written with "*".
    static void RunUnderscoreCases(List<string> failures, ref int cases) {
        SelectCase(failures, ref cases, "select closer side rewrites underscore", "m _ab_ n", 4, 7, "Z", "m *aZ*n", 5);
        SelectCase(failures, ref cases, "select closer side rewrites double underscore", "m __ab__ n", 5, 9, "Z", "m **aZ**n", 6);
        SelectCase(failures, ref cases, "select opener side rewrites underscore", "m _ab_ n", 0, 3, "Z", "Z*ab* n", 1);
        SelectCase(failures, ref cases, "select delete rewrites underscore", "m _ab_ n", 4, 7, "", "m *a*n", 4);
        SelectCase(failures, ref cases, "select keeps a valid underscore pair", "m _ab_ n", 3, 5, "Z", "m _Z_ n", 4);
        SelectCase(failures, ref cases, "select keeps a valid underscore pair with space", "m _ab_ n", 4, 7, "Z ", "m _aZ_ n", 5);
        // Selection edits that leave a blank right inside a marker move the blank outside it.
        SelectCase(failures, ref cases, "select deletes last word keeps closer outside blank", "**a b**", 4, 5, "", "**a** ", 3);
        SelectCase(failures, ref cases, "select deletes first word keeps opener outside blank", "**a b**", 2, 3, "", " **b**", 3);
        SelectCase(failures, ref cases, "space over last character leaves the pair", "**ab**", 3, 4, " ", "**a** ", 6);
        SelectCase(failures, ref cases, "space over last character and closer leaves the pair", "**ab**", 3, 6, " ", "**a** ", 6);
        RepairCase(failures, ref cases, "backspace before opener repairs", "m _ab_ n", 1, 2, "", new int[] { 2, 5 });
        RepairCase(failures, ref cases, "delete after closer repairs", "m _ab_ n", 6, 7, "", new int[] { 2, 5 });
        RepairCase(failures, ref cases, "delete inside content repairs nothing", "m _ab_ n", 3, 4, "", new int[0]);
        RepairCase(failures, ref cases, "paste before opener repairs", "m _ab_ n", 2, 2, "P", new int[] { 2, 5 });
        RepairCase(failures, ref cases, "paste after closer repairs", "m _ab_ n", 6, 6, "P", new int[] { 2, 5 });
        RepairCase(failures, ref cases, "paste inside the pair repairs nothing", "m _ab_ n", 3, 3, "P", new int[0]);
        RepairCase(failures, ref cases, "paste of a space repairs nothing", "m _ab_ n", 2, 2, " ", new int[0]);
        RepairCase(failures, ref cases, "double underscore repairs both runs", "m __ab__ n", 1, 2, "", new int[] { 2, 3, 6, 7 });
        RepairCase(failures, ref cases, "star pair is never rewritten", "m **ab** n", 1, 2, "", new int[0]);
        InsertionRepairCase(failures, ref cases, "punctuation needs tags and caret after suffix", "_(example)_", 11, "s", "<em>(example)</em>s", 19);
        InsertionRepairCase(failures, ref cases, "nested stars survive Korean suffix", "__*강조*__", 8, "는", "<strong>*강조*</strong>는", 22);
        InsertionRepairCase(failures, ref cases, "literal underscore cannot consume a closer", "_ab_", 4, "_", "*ab*_", 5);
        InsertionRepairCase(failures, ref cases, "tags after a new code span do not advance the caret", "__*강조*__", 0, "`x`", "`x`<strong>*강조*</strong>", 3);
        const string gap = "_(example)_ s";
        int repairedCaret;
        var repairs = MarkdownInlineSpans.UnderscoreRepairs(Build(gap), gap, 11, 12, "");
        string repaired = MarkdownInlineSpans.ReplaceWithRepairs(gap, 11, 12, "", repairs, out repairedCaret);
        Check(failures, ref cases, "deleting a gap remaps the caret past tags", repaired == "<em>(example)</em>s" && repairedCaret == 18,
            repaired + " caret=" + repairedCaret);
        double spanPx, spanEm;
        bool spacedPt = InlineHtml.TryFontSize("font-size:12 pt;", out spanPx, out spanEm) && Math.Abs(spanPx - 16) < 0.01 && spanEm == 0;
        bool leadingDot = InlineHtml.TryFontSize("font-size:.5em;", out spanPx, out spanEm) && spanPx == 0 && Math.Abs(spanEm - 0.5) < 0.0001;
        bool zero = !InlineHtml.TryFontSize("font-size:0em;", out spanPx, out spanEm);
        bool huge = InlineHtml.TryFontSize("font-size:123456789px;", out spanPx, out spanEm) && spanPx == 120;
        bool percent = InlineHtml.TryFontSize("font-size:150%;", out spanPx, out spanEm) && Math.Abs(spanEm - 1.5) < 0.0001;
        bool rem = InlineHtml.TryFontSize("font-size: 1.5rem", out spanPx, out spanEm) && spanPx == 0 && Math.Abs(spanEm - 1.5) < 0.0001;
        bool unknown = !InlineHtml.TryFontSize("font-size:2vw", out spanPx, out spanEm);
        Check(failures, ref cases, "r11-05 rem and unknown font-size units", rem && unknown, "rem=" + rem + " unknown=" + unknown);
        Check(failures, ref cases, "r10-17 shared span font-size parser", spacedPt && leadingDot && zero && huge && percent,
            "pt=" + spacedPt + " dot=" + leadingDot + " zero=" + zero + " huge=" + huge + " percent=" + percent);
        Check(failures, ref cases, "intraword opener", MarkdownInlineSpans.UnderscoreIntraword("m_ab_ n", 1, 1, true), null);
        Check(failures, ref cases, "spaced opener is fine", !MarkdownInlineSpans.UnderscoreIntraword("m _ab_ n", 2, 1, true), null);
        Check(failures, ref cases, "intraword closer", MarkdownInlineSpans.UnderscoreIntraword("m _ab_n", 5, 1, false), null);
        Check(failures, ref cases, "line edge is fine", !MarkdownInlineSpans.UnderscoreIntraword("_ab_", 0, 1, true) &&
            !MarkdownInlineSpans.UnderscoreIntraword("_ab_", 3, 1, false), null);
        Check(failures, ref cases, "punctuation neighbour is fine", !MarkdownInlineSpans.UnderscoreIntraword("(_ab_)", 1, 1, true) &&
            !MarkdownInlineSpans.UnderscoreIntraword("(_ab_)", 4, 1, false), null);
        Check(failures, ref cases, "rev280 backslash before bold closer does not emit escaped strong tag",
            MarkdownInlineSpans.PlanDelimiterEdit(Build("**C:\\Temp**"), "**C:\\Temp**", 9, 9, "\\", false) == null, null);
        Check(failures, ref cases, "rev280 backspace leaving backslash before bold closer does not emit strong tag",
            MarkdownInlineSpans.PlanDelimiterEdit(Build("**C:\\a**"), "**C:\\a**", 5, 6, "", false) == null, null);
        Check(failures, ref cases, "rev280 delete exposing backslash before bold opener does not emit strong tag",
            MarkdownInlineSpans.PlanDelimiterEdit(Build("C:\\old **folder**"), "C:\\old **folder**", 3, 7, "", false) == null, null);
        Check(failures, ref cases, "rev280 escaped nested closer does not partially rewrite outer star run",
            MarkdownInlineSpans.PlanDelimiterEdit(Build("*a **b***"), "*a **b***", 6, 6, "\\", false) == null, null);
        Check(failures, ref cases, "rev280 escaped triple-star closer does not partially rewrite outer pair",
            MarkdownInlineSpans.PlanDelimiterEdit(Build("***a***"), "***a***", 4, 4, "\\", false) == null, null);
        string codeWrapped = "Type `echo **foo** bar` now.";
        var keptInCode = new List<MarkdownInlineSpans.Span> {
            new MarkdownInlineSpans.Span { Kind = MarkdownInlineSpans.SpanKind.Emphasis, OpenStart = 11, OpenLen = 2, OpenText = "**", CloseStart = 16, CloseLen = 2, CloseText = "**" }
        };
        string repairedCode = MarkdownInlineSpans.RepairVisibleDelimiters(keptInCode, codeWrapped, false, null);
        Check(failures, ref cases, "rev280 joined inline code preserves literal asterisks inside code",
            repairedCode == codeWrapped, Describe(repairedCode));
        SelectCase(failures, ref cases, "rev280 code fusion keeps unselected spaces on left fragment",
            "` abc def` and `ghi`", 6, 15, "", "` abc ghi`", 6);
        SelectCase(failures, ref cases, "rev280 code fusion keeps unselected spaces on right fragment",
            "`ls` and `dir -a `", 4, 13, "", "`ls -a `", 3);
        SelectCase(failures, ref cases, "rev280 code fusion still strips original intact padding on left",
            "` a ` and `b`", 4, 10, "", "`ab`", 2);
        SelectCase(failures, ref cases, "rev280 code fusion still strips original intact padding on right",
            "`a` and ` b `", 3, 9, "", "`ab`", 2);
    }

    static void RepairCase(List<string> failures, ref int cases, string name, string text, int start, int end,
        string inserted, int[] expected) {
        var fixes = MarkdownInlineSpans.UnderscoreRepairs(Build(text), text, start, end, inserted);
        var target = new StringBuilder(text);
        foreach (int offset in expected) target[offset] = '*';
        target.Remove(start, end - start).Insert(start, inserted);
        int caret;
        string got = MarkdownInlineSpans.ReplaceWithRepairs(text, start, end, inserted, fixes, out caret);
        Check(failures, ref cases, name, got == target.ToString() && caret == start + inserted.Length,
            "got " + Describe(got) + " caret=" + caret + " expected " + target);
    }

    static void InsertionRepairCase(List<string> failures, ref int cases, string name, string text, int at, string inserted, string expected, int expectedCaret) {
        var plan = MarkdownInlineSpans.PlanUnderscoreInsertion(Build(text), text, at, inserted);
        if (plan == null) { Check(failures, ref cases, name, false, "no repair"); return; }
        var edit = plan.Edits[0];
        string got = text.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Text);
        Check(failures, ref cases, name, got == expected && plan.SelectionStart == expectedCaret,
            "got " + Describe(got) + " caret=" + plan.SelectionStart);
    }

    static void RunBuildCases(List<string> failures, ref int cases) {
        SpanCase(failures, ref cases, "build nested triple outer", "***ab***", 0,
            MarkdownInlineSpans.SpanKind.Emphasis, 0, 1, 7, 1);
        SpanCase(failures, ref cases, "build nested triple inner", "***ab***", 1,
            MarkdownInlineSpans.SpanKind.Emphasis, 1, 2, 5, 2);
        SpanCase(failures, ref cases, "build cjk bold after bracket", "**[팁]**에서", 0,
            MarkdownInlineSpans.SpanKind.Emphasis, 0, 2, 5, 2);
        SpanCase(failures, ref cases, "build cjk bold after corner quote", "は**「注意」**です", 0,
            MarkdownInlineSpans.SpanKind.Emphasis, 1, 2, 7, 2);
        SpanCase(failures, ref cases, "build bold strike", "**a**~~b~~", 1,
            MarkdownInlineSpans.SpanKind.Emphasis, 5, 2, 8, 2);
        SpanCase(failures, ref cases, "build code inside bold", "**`ab`**", 1,
            MarkdownInlineSpans.SpanKind.Code, 2, 1, 5, 1);
        SpanCase(failures, ref cases, "build tag pair", "<span style=\"color:red\">**ab**</span>", 0,
            MarkdownInlineSpans.SpanKind.Tag, 0, 24, 30, 7);
        SpanCase(failures, ref cases, "build inline link", "m [ab](#x) n", 0,
            MarkdownInlineSpans.SpanKind.Link, 2, 1, 5, 5);
        SpanCase(failures, ref cases, "build reference link", "[ab][id]", 0,
            MarkdownInlineSpans.SpanKind.Link, 0, 1, 3, 5);
        AtomicCase(failures, ref cases, "build footnote is atomic", "[^id]", 0, 5);
        AtomicCase(failures, ref cases, "build image is atomic", "![alt](x)", 0, 9);
        AtomicCase(failures, ref cases, "build autolink is atomic", "<https://x.y>", 0, 13);
        AtomicCase(failures, ref cases, "build comment is atomic", "m <!-- x --> n", 2, 10);
        PlainCase(failures, ref cases, "build plain line has no spans", "m ab n");

        // Atomic units step the caret to the nearer edge, in front on a tie.
        StepCase(failures, ref cases, "step footnote left edge", "[^id]", 2, 0);
        StepCase(failures, ref cases, "step footnote right edge", "[^id]", 4, 5);
        StepCase(failures, ref cases, "step image left edge", "![alt](x)", 4, 0);
        StepCase(failures, ref cases, "step autolink left edge", "<https://x.y>", 5, 0);
        StepCase(failures, ref cases, "step comment left edge", "m <!-- x --> n", 6, 2);
        // The link map names both sides of every marker and the replacement that is on it.
        SpanOfCase(failures, ref cases);
        // Enter trusts the parsed position on a marker and leaves plain text (and a literal,
        // unpaired run) to H9's raw-run snap.
        TouchCase(failures, ref cases, "touch boundary between closer and opener", "**a**~~b~~", 5, true);
        TouchCase(failures, ref cases, "touch inside closer run", "**a***b*", 4, true);
        TouchCase(failures, ref cases, "touch link tail edge", "m [ab](#x) n", 5, true);
        TouchCase(failures, ref cases, "touch plain text", "m ab n", 3, false);
        TouchCase(failures, ref cases, "touch inside content", "m **ab** n", 5, false);
        TouchCase(failures, ref cases, "touch literal run is not a marker", "a *** b", 4, false);
    }

    // Review defects: restored markers that touch cross trailing/leading whitespace together, and
    // Split never closes one side of a pair while the other side has nothing to reopen.
    static void RunReviewFixCases(List<string> failures, ref int cases) {
        // "m **~~ab~~** n": selecting "b~~** " widened to the markers, typing "Z " leaves the space
        // outside both restored closers (the outer bold must stay closed right after the strike).
        SelectCase(failures, ref cases, "select nested closers cross trailing space", "m **~~ab~~** n", 7, 13, "Z ", "m **~~aZ~~** n", 8);
        // Mirror: " Z" typed over "**~~a" puts the leading space in front of both restored openers.
        SelectCase(failures, ref cases, "select nested openers cross leading space", "m **~~ab~~** n", 2, 7, " Z", "m  **~~Zb~~** n", 8);
        // Single-pair controls stay as they were.
        SelectCase(failures, ref cases, "select single opener crosses leading space", "m **ab** n", 2, 5, " Z", "m  **Zb** n", 6);
        // Enter with the caret right behind a nested opener settles outside every pair.
        EnterCase(failures, ref cases, "enter after nested strike opener", "**~~ab~~**", 4, "", "**~~ab~~**");
        EnterCase(failures, ref cases, "enter after link opener inside bold", "**[ab](#x)**", 3, "", "**[ab](#x)**");
        // Split called directly with a caret that StepOut leaves alone (behind blanks).
        string blankLeft = "**  ab**";
        SplitCase(failures, ref cases, "split blank left side is no pair split", blankLeft, 4,
            new MarkdownInlineSpans.Span[] { Pair(0, 2, 6, 2, "**", blankLeft) }, false, null, null);
        string blankRight = "**ab  **";
        SplitCase(failures, ref cases, "split blank right side is no pair split", blankRight, 4,
            new MarkdownInlineSpans.Span[] { Pair(0, 2, 6, 2, "**", blankRight) }, false, null, null);
        string markerLeft = "**~~ab~~**";
        SplitCase(failures, ref cases, "split left side of only markers is no pair split", markerLeft, 4,
            new MarkdownInlineSpans.Span[] { Pair(0, 2, 8, 2, "**", markerLeft), Pair(2, 2, 6, 2, "~~", markerLeft) },
            false, null, null);
        string bothBlank = "**    **";
        SplitCase(failures, ref cases, "split blank pair is left alone", bothBlank, 4,
            new MarkdownInlineSpans.Span[] { Pair(0, 2, 6, 2, "**", bothBlank) }, false, null, null);
        string visible = "**ab cd**";
        SplitCase(failures, ref cases, "split visible both sides closes and reopens", visible, 5,
            new MarkdownInlineSpans.Span[] { Pair(0, 2, 7, 2, "**", visible) }, true, "**", "**");
        SelectCase(failures, ref cases, "r54 adjacent single star cancels", "*a* *b*", 2, 5, "", "*ab*", 2);
        SelectCase(failures, ref cases, "r54 adjacent single underscore cancels", "_a_ _b_", 2, 5, "", "_ab_", 2);
        SelectCase(failures, ref cases, "r54 adjacent triple star cascades", "***a*** ***b***", 4, 11, "", "***ab***", 4);
        SelectCase(failures, ref cases, "r54 valid four-star junction preserved", "**a *b*** *c*", 6, 11, "", "**a *b****c*", 6);
        SelectCase(failures, ref cases, "r54 rule-of-three five-star junction preserves both styles via html", "*a **b*** **c**", 6, 12, "", "<em>a **b**</em>**c**", 9);
        SelectCase(failures, ref cases, "r54 mismatched backtick lengths fuse with safe fence", "`a` ``b``", 2, 6, "", "`ab`", 2);
        SelectCase(failures, ref cases, "r54 reverse mismatched backtick lengths fuse with safe fence", "``a`` `b`", 3, 7, "", "`ab`", 2);
    }

    static void RunEdgeBlankAndPlannerCases(List<string> failures, ref int cases) {
        SelectContainsCase(failures, ref cases, "b1 repaired italic keeps its tags after a cross-pair selection", "**draft** *file.txt*", 5, 15, "A", "<em>.txt</em>");
        SelectContainsCase(failures, ref cases, "b1 bold after italic keeps its text", "*drax***.txt**", 3, 5, "A", ".txt");
        SelectContainsCase(failures, ref cases, "b1 adjacent underscore and star pairs keep the right pair", "_a_*b*", 2, 4, "", "b");
        StepTextCase(failures, ref cases, "b2 enter at padded code visual start steps out before the marker", "`` a`b ``", 3, 0);
        StepTextCase(failures, ref cases, "b2 enter at padded code visual end steps out after the marker", "`` a`b ``", 6, 9);
        StepTextCase(failures, ref cases, "b2 enter inside padded code stays", "`` a`b ``", 4, 4);
        StepTextCase(failures, ref cases, "b2 enter before trailing space steps past the closer", "`hello `", 6, 8);
        StepTextCase(failures, ref cases, "b2 enter after leading html space steps before the opener", "<ins> hello</ins>", 6, 0);
        StepTextCase(failures, ref cases, "b2 enter inside blank-only code steps to its opener", "x `  ` y", 4, 2);
        StepTextCase(failures, ref cases, "b2 enter at nested code visual start leaves every pair", "**`` a`b ``**", 5, 0);
        StepTextCase(failures, ref cases, "b2 enter at nested code visual end leaves every pair", "**`` a`b ``**", 8, 13);
        PasteCase(failures, ref cases, "b2 paste newline at padded code visual start", "`` a`b ``", 3, 3, new string[] { "", "x" }, "\n`` xa`b ``");
        PasteCase(failures, ref cases, "b2 paste newline at padded code visual end", "`` a`b ``", 6, 6, new string[] { "x", "" }, "`` a`bx ``\n");
        PasteCase(failures, ref cases, "paste ending in a space keeps the space outside a kept closer", "**a**", 3, 3, new string[] { "x", "y " }, "**ax**\n**y** ");
        PasteCase(failures, ref cases, "paste starting with a space keeps the space outside a kept opener", "**a**", 2, 2, new string[] { " x", "y" }, " **x**\n**ya**");
        PasteCase(failures, ref cases, "paste ending in a space before more bold text keeps the space", "**a b**", 3, 3, new string[] { "x", "y " }, "**ax**\n**y  b**");
        string paste = null;
        try {
            string source = "`` a`b ``";
            List<MarkdownInlineSpans.Span> spans = Build(source);
            int editStart, editEnd;
            string before, after;
            bool trailing;
            paste = MarkdownInlineSpans.BalancePastedLines(spans, MarkdownInlineSpans.PasteSplitSpans(spans, 2, 2), source, 2, 2,
                new string[] { "", "x" }, null, "\n", false, out editStart, out editEnd, out before, out after, out trailing);
        } catch (ArgumentOutOfRangeException ex) {
            paste = "EXCEPTION " + ex.Message;
        }
        Check(failures, ref cases, "b2 paste between the fence and the pad space stays in range",
            paste != null && !paste.StartsWith("EXCEPTION", StringComparison.Ordinal), paste);
        CodePasteCase(failures, ref cases, "r5 code paste with whitespace middle line and dropped closer keeps exact spaces",
            "`` a`b ``", 5, 6, new string[] { "X", "    ", "" }, "``a`X``\n`    `\n");
        CodePasteCase(failures, ref cases, "r5 code paste with whitespace first line and dropped closer keeps exact spaces",
            "`` a`b ``", 3, 6, new string[] { "   ", "X", "" }, "`   `\n`X`\n");
        CodePasteCase(failures, ref cases, "r5 code paste with whitespace last line and dropped opener keeps exact spaces",
            "`` a`b ``", 3, 6, new string[] { "", "X", "   " }, "\n`X`\n`   `");
        CodePasteCase(failures, ref cases, "r5 code paste dropping both edges produces plain newline",
            "`` a`b ``", 3, 6, new string[] { "", "" }, "\n");
        string mixed = "**_안녕_**_하_하세요";
        var tracks = new int[] { 10, 11 };
        string planned = MarkdownInlineSpans.RepairPlannedDelimiters(new List<MarkdownInlineSpans.Span> {
            Pair(0, 2, 6, 2, "**", mixed), Pair(2, 1, 5, 1, "_", mixed), Pair(8, 1, 10, 1, "_", mixed)
        }, mixed, false, -1, -1, tracks);
        Check(failures, ref cases, "b4 planner repairs CJK intraword closer cleanly",
            planned == "**_안녕_***하*하세요" && tracks[0] == 10 && tracks[1] == 11,
            Describe(planned) + " tracks " + tracks[0].ToString(CultureInfo.InvariantCulture) + "," + tracks[1].ToString(CultureInfo.InvariantCulture));
        string ascii = "**_hi_**_a_there";
        var asciiTracks = new int[] { 10, 11 };
        string asciiPlan = MarkdownInlineSpans.RepairPlannedDelimiters(new List<MarkdownInlineSpans.Span> {
            Pair(0, 2, 6, 2, "**", ascii), Pair(2, 1, 5, 1, "_", ascii), Pair(8, 1, 10, 1, "_", ascii)
        }, ascii, false, -1, -1, asciiTracks);
        Check(failures, ref cases, "b4 planner falls back to html when both star and underscore fail",
            asciiPlan == "**_hi_**<em>a</em>there" && asciiTracks[0] == 13 && asciiTracks[1] == 18,
            Describe(asciiPlan) + " tracks " + asciiTracks[0].ToString(CultureInfo.InvariantCulture) + "," + asciiTracks[1].ToString(CultureInfo.InvariantCulture));
        string moved = "**Required ***";
        var movedTracks = new int[] { 12, 14 };
        string movedPlan = MarkdownInlineSpans.RepairPlannedDelimiters(new List<MarkdownInlineSpans.Span> {
            Pair(0, 2, 12, 2, "**", moved)
        }, moved, false, -1, -1, movedTracks);
        Check(failures, ref cases, "b5 planner repairs a moved closer and tracks offsets",
            movedPlan == "<strong>Required *</strong>" && movedTracks[0] == 18 && movedTracks[1] == 27,
            Describe(movedPlan) + " tracks " + movedTracks[0].ToString(CultureInfo.InvariantCulture) + "," + movedTracks[1].ToString(CultureInfo.InvariantCulture));
        Check(failures, ref cases, "b4 planner returns null without retained spans",
            MarkdownInlineSpans.RepairPlannedDelimiters(new List<MarkdownInlineSpans.Span>(), mixed, false, -1, -1) == null, null);
    }

    static void SelectContainsCase(List<string> failures, ref int cases, string name, string text,
        int start, int end, string inserted, string expectedPart) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        int caret;
        string result = MarkdownInlineSpans.Rebalance(spans, text, start, end, inserted, out caret);
        Check(failures, ref cases, name, result != null && result.IndexOf(expectedPart, StringComparison.Ordinal) >= 0 &&
            caret >= 0 && caret <= result.Length, "got " + Describe(result) + " caret " + caret.ToString(CultureInfo.InvariantCulture));
    }

    static void StepTextCase(List<string> failures, ref int cases, string name, string text, int caret, int expected) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        int settled = MarkdownInlineSpans.StepOut(spans, text, caret);
        Check(failures, ref cases, name, settled == expected,
            "settled " + settled.ToString(CultureInfo.InvariantCulture) + " expected " + expected.ToString(CultureInfo.InvariantCulture));
    }

    static void PasteCase(List<string> failures, ref int cases, string name, string source, int from, int to,
        string[] lines, string expected) {
        List<MarkdownInlineSpans.Span> spans = Build(source);
        int editStart, editEnd;
        string before, after;
        bool trailing;
        string balanced = MarkdownInlineSpans.BalancePastedLines(spans, MarkdownInlineSpans.PasteSplitSpans(spans, from, to), source, from, to,
            lines, null, "\n", false, out editStart, out editEnd, out before, out after, out trailing);
        string got = source.Substring(0, editStart) + before + balanced + after + source.Substring(editEnd);
        Check(failures, ref cases, name, got == expected, "got " + Describe(got) + " expected " + Describe(expected));
    }

    static void CodePasteCase(List<string> failures, ref int cases, string name, string source, int from, int to,
        string[] lines, string expected) {
        List<MarkdownInlineSpans.Span> spans = Build(source);
        int editStart, editEnd;
        string before, after;
        bool trailing;
        string balanced = MarkdownInlineSpans.BalancePastedLines(spans, MarkdownInlineSpans.PasteSplitSpans(spans, from, to), source, from, to,
            lines, null, "\n", true, out editStart, out editEnd, out before, out after, out trailing);
        string got = source.Substring(0, editStart) + before + balanced + after + source.Substring(editEnd);
        Check(failures, ref cases, name, got == expected, "got " + Describe(got) + " expected " + Describe(expected));
    }

    static MarkdownInlineSpans.Span Pair(int openStart, int openLen, int closeStart, int closeLen, string marker, string text) {
        MarkdownInlineSpans.Span span = new MarkdownInlineSpans.Span();
        span.Kind = MarkdownInlineSpans.SpanKind.Emphasis;
        span.OpenStart = openStart;
        span.OpenLen = openLen;
        span.CloseStart = closeStart;
        span.CloseLen = closeLen;
        span.OpenText = marker;
        span.CloseText = marker;
        return span;
    }

    static void SplitCase(List<string> failures, ref int cases, string name, string text, int caret,
        MarkdownInlineSpans.Span[] spans, bool expected, string expectedClosing, string expectedOpening) {
        int editStart, editEnd;
        string closing, opening;
        bool got = MarkdownInlineSpans.Split(new List<MarkdownInlineSpans.Span>(spans), text, caret,
            out editStart, out editEnd, out closing, out opening);
        bool ok = got == expected;
        if (ok && expected) ok = closing == expectedClosing && opening == expectedOpening;
        if (ok && !expected) ok = closing.Length == 0 && opening.Length == 0;
        Check(failures, ref cases, name, ok,
            "got " + (got ? "split" : "no split") + " closing " + Describe(closing) + " opening " + Describe(opening));
    }

    static void TouchCase(List<string> failures, ref int cases, string name, string text, int caret, bool expected) {
        bool got = MarkdownInlineSpans.TouchesMarker(Build(text), caret);
        Check(failures, ref cases, name, got == expected, "got " + (got ? "yes" : "no") + " expected " + (expected ? "yes" : "no"));
    }

    static void RunCrCase(List<string> failures, ref int cases) {
        string text = "m **ab** n";
        MarkdownLivePreview.LineInfo info = MarkdownLivePreview.ParseInlineText(text, false);
        List<MarkdownInlineSpans.Span> spans = MarkdownInlineSpans.Build(info, text);
        int settled = MarkdownInlineSpans.StepOut(spans, 5);
        int editStart, editEnd;
        string closing, opening;
        bool split = MarkdownInlineSpans.Split(spans, text, settled, out editStart, out editEnd, out closing, out opening);
        bool ok = split && closing.IndexOf('\r') < 0 && opening.IndexOf('\r') < 0 && info.Text.IndexOf('\r') < 0;
        Check(failures, ref cases, "single line split writes no CR", ok, null);
    }

    static void EnterCase(List<string> failures, ref int cases, string name, string text, int caret,
        string expectedLeft, string expectedRight) {
        EnterCase(failures, ref cases, name, text, caret, false, expectedLeft, expectedRight);
    }

    static void EnterCase(List<string> failures, ref int cases, string name, string text, int caret, bool table,
        string expectedLeft, string expectedRight) {
        string detail;
        bool ok = RunEnter(text, caret, table, expectedLeft, expectedRight, out detail);
        Check(failures, ref cases, name, ok, detail);
    }

    static bool RunEnter(string text, int caret, bool table, string expectedLeft, string expectedRight, out string detail) {
        detail = null;
        MarkdownLivePreview.LineInfo info = MarkdownLivePreview.ParseInlineText(text, table, conservativeReferences: true);
        List<MarkdownInlineSpans.Span> spans = MarkdownInlineSpans.Build(info, text);
        int settled = MarkdownInlineSpans.StepOut(spans, caret);
        int editStart, editEnd;
        string closing, opening;
        bool split = MarkdownInlineSpans.Split(spans, text, settled, out editStart, out editEnd, out closing, out opening);
        string left, right;
        if (split) {
            left = text.Substring(0, editStart) + closing + text.Substring(editStart, settled - editStart);
            // The product's Enter drops what lies between the break and editEnd (the blanks after it,
            // LiveMarkdownCommands.InlineEnter), so the new line starts at the reopened marker.
            right = opening + text.Substring(editEnd);
        } else {
            left = text.Substring(0, settled);
            right = text.Substring(settled);
        }
        if (left == expectedLeft && right == expectedRight) return true;
        detail = "got " + Describe(left) + " | " + Describe(right) + " expected " +
            Describe(expectedLeft) + " | " + Describe(expectedRight) +
            " (settled " + settled.ToString(CultureInfo.InvariantCulture) + ", split " + (split ? "yes" : "no") + ")";
        return false;
    }

    static void SelectCase(List<string> failures, ref int cases, string name, string text,
        int start, int end, string inserted, string expected, int expectedCaret) {
        MarkdownLivePreview.LineInfo info = MarkdownLivePreview.ParseInlineText(text, false);
        List<MarkdownInlineSpans.Span> spans = MarkdownInlineSpans.Build(info, text);
        int caret;
        string result = MarkdownInlineSpans.Rebalance(spans, text, start, end, inserted, out caret);
        bool ok = result == expected && caret == expectedCaret;
        string detail = ok ? null : "got " + Describe(result) + " caret " + caret.ToString(CultureInfo.InvariantCulture) +
            " expected " + Describe(expected) + " caret " + expectedCaret.ToString(CultureInfo.InvariantCulture);
        Check(failures, ref cases, name, ok, detail);
    }

    // Two lines joined (first + last), the last line's spans moved right, then one Rebalance.
    static void JoinCase(List<string> failures, ref int cases, string name, string first, string last,
        int start, int end, string inserted, string expected, int expectedCaret) {
        List<MarkdownInlineSpans.Span> joined = MarkdownInlineSpans.Join(Build(first), Build(last), first.Length);
        int caret;
        string result = MarkdownInlineSpans.Rebalance(joined, first + last, start, end, inserted, out caret, end == first.Length);
        bool ok = result == expected && caret == expectedCaret;
        string detail = ok ? null : "got " + Describe(result) + " caret " + caret.ToString(CultureInfo.InvariantCulture) +
            " expected " + Describe(expected) + " caret " + expectedCaret.ToString(CultureInfo.InvariantCulture);
        Check(failures, ref cases, name, ok, detail);
    }

    static void SpanCase(List<string> failures, ref int cases, string name, string text, int index,
        MarkdownInlineSpans.SpanKind kind, int openStart, int openLen, int closeStart, int closeLen) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        bool ok = spans.Count > index &&
            spans[index].Kind == kind &&
            spans[index].OpenStart == openStart && spans[index].OpenLen == openLen &&
            spans[index].CloseStart == closeStart && spans[index].CloseLen == closeLen;
        string detail = null;
        if (!ok) {
            detail = "spans " + spans.Count.ToString(CultureInfo.InvariantCulture);
            if (spans.Count > index) {
                detail += " first " + spans[index].Kind + " " +
                    spans[index].OpenStart.ToString(CultureInfo.InvariantCulture) + "+" +
                    spans[index].OpenLen.ToString(CultureInfo.InvariantCulture) + "-" +
                    spans[index].CloseStart.ToString(CultureInfo.InvariantCulture) + "+" +
                    spans[index].CloseLen.ToString(CultureInfo.InvariantCulture);
            }
        }
        Check(failures, ref cases, name, ok, detail);
    }

    static void AtomicCase(List<string> failures, ref int cases, string name, string text, int start, int length) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        bool ok = spans.Count == 1 &&
            spans[0].Kind == MarkdownInlineSpans.SpanKind.Atomic &&
            spans[0].OpenStart == start && spans[0].OpenLen == length;
        string detail = ok ? null : "spans " + spans.Count.ToString(CultureInfo.InvariantCulture);
        Check(failures, ref cases, name, ok, detail);
    }

    static void PlainCase(List<string> failures, ref int cases, string name, string text) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        Check(failures, ref cases, name, spans.Count == 0,
            spans.Count == 0 ? null : "spans " + spans.Count.ToString(CultureInfo.InvariantCulture));
    }

    static void StepCase(List<string> failures, ref int cases, string name, string text, int caret, int expected) {
        List<MarkdownInlineSpans.Span> spans = Build(text);
        int settled = MarkdownInlineSpans.StepOut(spans, caret);
        Check(failures, ref cases, name, settled == expected,
            settled == expected ? null : "settled " + settled.ToString(CultureInfo.InvariantCulture) +
            " expected " + expected.ToString(CultureInfo.InvariantCulture));
    }

    static void SpanOfCase(List<string> failures, ref int cases) {
        string text = "m **[ab](#x)** n";
        MarkdownLivePreview.LineInfo info = MarkdownLivePreview.ParseInlineText(text, false);
        List<MarkdownInlineSpans.Span> spans = MarkdownInlineSpans.Build(info, text);
        bool openerFound = false, closerFound = false;
        for (int i = 0; i < info.Replacements.Count; i++) {
            MarkdownLivePreview.Replacement run = info.Replacements[i];
            if (run.Kind != MarkdownLivePreview.ReplacementKind.Hidden || run.Length != 2) continue;
            bool isOpener;
            MarkdownInlineSpans.Span? found = MarkdownInlineSpans.SpanOf(spans, run, out isOpener);
            if (!found.HasValue || found.Value.Kind != MarkdownInlineSpans.SpanKind.Emphasis) continue;
            if (run.Start == 2 && isOpener && found.Value.CloseStart == 12) openerFound = true;
            if (run.Start == 12 && !isOpener && found.Value.OpenStart == 2) closerFound = true;
        }
        Check(failures, ref cases, "span lookup names both link-wrapped bold markers",
            openerFound && closerFound, null);
    }

    static List<MarkdownInlineSpans.Span> Build(string text) {
        MarkdownLivePreview.LineInfo info = MarkdownLivePreview.ParseInlineText(text, false, conservativeReferences: true);
        return MarkdownInlineSpans.Build(info, text);
    }

    static void Check(List<string> failures, ref int cases, string name, bool ok, string detail) {
        cases++;
        if (ok) return;
        failures.Add(name + (detail == null ? string.Empty : ": " + detail));
    }

    static string Describe(string value) {
        if (value == null) return "<null>";
        return value.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}
}
