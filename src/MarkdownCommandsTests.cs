using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
// Helpers live in their own class: names such as Inline/Task/Table would hide WPF types inside MainWindow.
internal static class MarkdownCommandsProbe {
    // --commands-probe <outDir>: pure MarkdownCommands checks. TextDocument needs no
    // dispatcher or window; every case builds a fresh document and applies the returned
    // edits in list order, exactly like the host will.
    internal static int Run(string outDir) {
        string dir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(dir);
        StringBuilder report = new StringBuilder();
        report.Append("# MarkdownCommands probe\n\n");
        bool all = true;
        int passed = 0;
        int failed = 0;
        int cases = 0;
        int exit = 0;
        try {
            List<CommandCase> list = BuildCommandCases();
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
            cases++;
            if (LargeCommandReferenceLookupIsBounded()) {
                passed++;
                report.Append("PASS R20-02 large detached command reference lookup is bounded\n");
            } else {
                failed++;
                all = false;
                report.Append("FAIL R20-02 large detached command reference lookup is bounded\n");
            }
            // The "#heading" rule the live jump shares with the basic view (AnchorRule): Korean
            // letters survive, text is trimmed and lower-cased, everything outside letters, digits,
            // '_', ' ' and '-' is dropped, and then every space becomes '-'.
            string[][] anchors = BuildAnchorCases();
            for (int i = 0; i < anchors.Length; i++) {
                cases++;
                string actual = anchors[i][0] == "target" ? AnchorRule.Target(anchors[i][1]) : AnchorRule.Slug(anchors[i][1]);
                if (actual == anchors[i][2]) {
                    passed++;
                    report.Append("PASS anchor ").Append(anchors[i][0]).Append(" \"").Append(anchors[i][1]).Append("\"\n");
                } else {
                    failed++;
                    all = false;
                    report.Append("FAIL anchor ").Append(anchors[i][0]).Append(" \"").Append(anchors[i][1])
                        .Append("\": expected \"").Append(anchors[i][2]).Append("\" actual \"").Append(actual).Append("\"\n");
                }
            }
            // The image reference rule the button and a drop share (bughunt4 P3-3): '#' and '?'
            // would start a fragment or a query for a Uri, a lone '%' is an invalid escape and a
            // space ends the target, so the reference percent-encodes all of them and both
            // renderers decode it before opening the file.
            string[][] references = BuildImageReferenceCases();
            for (int i = 0; i < references.Length; i++) {
                cases++;
                string actual = MarkdownCommands.ImageReference(references[i][0], references[i][1]);
                if (String.Equals(actual, references[i][2], StringComparison.Ordinal)) {
                    passed++;
                    report.Append("PASS image reference \"").Append(references[i][1]).Append("\"\n");
                } else {
                    failed++;
                    all = false;
                    report.Append("FAIL image reference \"").Append(references[i][1]).Append("\": expected \"")
                        .Append(references[i][2]).Append("\" actual \"").Append(actual).Append("\"\n");
                }
            }
            foreach (KeyValuePair<string, Func<string>> check in Fix280Checks()) {
                cases++;
                string detail;
                try { detail = check.Value(); } catch (Exception ex) { detail = ex.GetType().Name + ": " + ex.Message; }
                if (detail == null) {
                    passed++;
                    report.Append("PASS ").Append(check.Key).Append('\n');
                } else {
                    failed++;
                    all = false;
                    report.Append("FAIL ").Append(check.Key).Append(": ").Append(detail).Append('\n');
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
                File.WriteAllText(Path.Combine(dir, "commands-probe.txt"), report.ToString(), new UTF8Encoding(false));
                string passFile = Path.Combine(dir, "commands-probe-PASS.txt");
                if (exit == 0 && all) File.WriteAllText(passFile, "PASS\n", new UTF8Encoding(false));
                else if (File.Exists(passFile)) File.Delete(passFile);
            } catch (Exception) {
                exit = 2;
            }
        }
        if (exit == 0 && !all) exit = 1;
        return exit;
    }

    static bool LargeCommandReferenceLookupIsBounded() {
        const string line = "[guide]";
        const string markdown = line + "\n\n[guide]: https://example.com";
        string larger = "\n\n" + new string('x', 1048576);
        var cold = new TextDocument(markdown + larger);
        int scans = MarkdownLivePreview.Session.ReferenceScansProbe;
        var coldTokens = MarkdownLivePreview.CommandInlineTokens(cold, line);
        bool coldSkipped = coldTokens.Count == 0 && MarkdownLivePreview.Session.ReferenceScansProbe == scans;
        var warm = new TextDocument(markdown);
        var warmTokens = MarkdownLivePreview.CommandInlineTokens(warm, line);
        bool found = warmTokens.Count == 1 && warmTokens[0].Kind == MarkdownLivePreview.InlineTokenKind.Reference;
        warm.Insert(warm.TextLength, larger);
        scans = MarkdownLivePreview.Session.ReferenceScansProbe;
        var reused = MarkdownLivePreview.CommandInlineTokens(warm, line);
        return coldSkipped && found && reused.Count == 1 && reused[0].Kind == MarkdownLivePreview.InlineTokenKind.Reference &&
            MarkdownLivePreview.Session.ReferenceScansProbe == scans;
    }

    sealed class CommandCase {
        internal string Name;
        internal string Input;
        internal string Expected;   // null means the command must return null
        internal Func<TextDocument, int, int, CommandResult> Command;
        internal int Repeat = 1;    // >1 runs the command again on its own result
        // A caret-only style toggle arms the style instead of writing an empty pair: the command
        // must return this pair with no edits, and Typed (when set) is the first input wrapped by
        // MarkdownCommands.WrapTyped, whose result is compared with Expected.
        internal string ArmOpen;
        internal string ArmClose;
        internal string Typed;
        internal string SteppedPast;
        internal string DisarmedProperty;
    }

    static void Add(List<CommandCase> cases, string name, string input, string expected,
        Func<TextDocument, int, int, CommandResult> command) {
        Add(cases, name, input, expected, command, 1);
    }

    static void Add(List<CommandCase> cases, string name, string input, string expected,
        Func<TextDocument, int, int, CommandResult> command, int repeat) {
        CommandCase item = new CommandCase();
        item.Name = name;
        item.Input = input;
        item.Expected = expected;
        item.Command = command;
        item.Repeat = repeat;
        cases.Add(item);
    }

    // A caret-only toggle: no edit, the armed pair, and the caret left where it was.
    static void AddArm(List<CommandCase> cases, string name, string input, string armOpen, string armClose,
        Func<TextDocument, int, int, CommandResult> command) {
        AddArm(cases, name, input, armOpen, armClose, null, input, command);
    }

    // A caret-only toggle followed by the first typed input, wrapped into the pair.
    static void AddArm(List<CommandCase> cases, string name, string input, string armOpen, string armClose,
        string typed, string expected, Func<TextDocument, int, int, CommandResult> command) {
        CommandCase item = new CommandCase();
        item.Name = name;
        item.Input = input;
        item.Expected = expected;
        item.Command = command;
        item.ArmOpen = armOpen;
        item.ArmClose = armClose;
        item.Typed = typed;
        cases.Add(item);
    }

    static Func<TextDocument, int, int, CommandResult> Inline(string marker) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleInline(document, start, length, marker);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Heading(int level) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.SetHeading(document, start, length, level);
        };
    }

    static Func<TextDocument, int, int, CommandResult> ListAs(ListKind kind) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleList(document, start, length, kind);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Task() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleTaskCheck(document, start);
        };
    }

    static Func<TextDocument, int, int, CommandResult> QuoteCommand() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleQuote(document, start, length);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Rule() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertRule(document, start);
        };
    }

    static Func<TextDocument, int, int, CommandResult> CodeBlock(string language) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertCodeBlock(document, start, length, language);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Link(string url) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertLink(document, start, length, url);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Image(string path, string alt) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertImage(document, start, path, alt);
        };
    }

    // A file drop (one result, so one undo step) at the caret.
    static Func<TextDocument, int, int, CommandResult> Images(string[] references, string[] alts) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertImages(document, start, references, alts);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Table(int rows, int columns) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertTable(document, start, rows, columns);
        };
    }

    static Func<TextDocument, int, int, CommandResult> TableHead(int columns, string header) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.InsertTable(document, start, 0, columns, header);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Span(string color) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.SetSpanColor(document, start, length, color);
        };
    }

    static Func<TextDocument, int, int, CommandResult> SpanSize(int pixels) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.SetSpanSize(document, start, length, pixels);
        };
    }

    static Func<TextDocument, int, int, CommandResult> TypingSize(int pixels) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.SetTypingSize(document, start, pixels);
        };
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

    static bool RunCase(CommandCase test, out string detail) {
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
        if (test.ArmOpen != null)
            return RunArmCase(test, input, inputStart, inputLength, expected, expectedStart, expectedLength, out detail);
        TextDocument edited = new TextDocument(input);
        CommandResult result = null;
        int start = inputStart;
        int length = inputLength;
        for (int pass = 0; pass < test.Repeat; pass++) {
            result = test.Command(edited, start, length);
            if (result == null) {
                detail = pass == 0 ? "command returned null" : "repeat returned null";
                return false;
            }
            string invalid = ValidateEdits(edited.TextLength, result);
            if (invalid != null) {
                detail = invalid;
                return false;
            }
            for (int i = 0; i < result.Edits.Count; i++) {
                SourceEdit edit = result.Edits[i];
                edited.Replace(edit.Offset, edit.Length, edit.Text);
            }
            start = result.SelectionStart;
            length = result.SelectionLength;
        }
        if (test.SteppedPast != null && test.SteppedPast != result.SteppedPast) {
            detail = "expected ended marker " + test.SteppedPast + ", got " + result.SteppedPast;
            return false;
        }
        if (test.DisarmedProperty != null && (test.DisarmedProperty != result.DisarmedProperty || result.Edits.Count != 0)) {
            detail = "expected disarm-only result for " + test.DisarmedProperty;
            return false;
        }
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

    // Two steps, exactly as the host runs them: the toggle arms the style (no edit, no history
    // entry) and the first typed input is wrapped into the pair by WrapTyped.
    static bool RunArmCase(CommandCase test, string input, int inputStart, int inputLength,
        string expected, int expectedStart, int expectedLength, out string detail) {
        TextDocument document = new TextDocument(input);
        CommandResult arm = test.Command(document, inputStart, inputLength);
        if (arm == null) {
            detail = "expected an armed style, got null";
            return false;
        }
        if (arm.Edits.Count != 0) {
            detail = "armed style wrote " + arm.Edits.Count.ToString(CultureInfo.InvariantCulture) + " edit(s)";
            return false;
        }
        if (!String.Equals(arm.TypingOpen, test.ArmOpen, StringComparison.Ordinal)
            || !String.Equals(arm.TypingClose, test.ArmClose, StringComparison.Ordinal)) {
            detail = "arm expected [" + test.ArmOpen + "]/[" + test.ArmClose + "] actual ["
                + arm.TypingOpen + "]/[" + arm.TypingClose + "]";
            return false;
        }
        if (arm.SelectionStart != inputStart || arm.SelectionLength != 0) {
            detail = "arm moved the caret to " + arm.SelectionStart.ToString(CultureInfo.InvariantCulture)
                + "+" + arm.SelectionLength.ToString(CultureInfo.InvariantCulture)
                + " (was " + inputStart.ToString(CultureInfo.InvariantCulture) + ")";
            return false;
        }
        if (test.Typed == null) {
            detail = document.Text == expected ? null : "arm changed the text";
            return document.Text == expected;
        }
        CommandResult wrap = MarkdownCommands.WrapTyped(document, arm.SelectionStart, arm.TypingOpen, arm.TypingClose, test.Typed);
        if (wrap == null) {
            detail = "WrapTyped returned null";
            return false;
        }
        string invalid = ValidateEdits(document.TextLength, wrap);
        if (invalid != null) {
            detail = invalid;
            return false;
        }
        for (int i = 0; i < wrap.Edits.Count; i++) {
            SourceEdit edit = wrap.Edits[i];
            document.Replace(edit.Offset, edit.Length, edit.Text);
        }
        if (document.Text != expected) {
            detail = "typed text expected=\"" + Escape(expected) + "\" actual=\"" + Escape(document.Text) + "\"";
            return false;
        }
        if (wrap.SelectionStart != expectedStart || wrap.SelectionLength != expectedLength) {
            detail = "typed caret expected=" + expectedStart.ToString(CultureInfo.InvariantCulture)
                + "+" + expectedLength.ToString(CultureInfo.InvariantCulture)
                + " actual=" + wrap.SelectionStart.ToString(CultureInfo.InvariantCulture)
                + "+" + wrap.SelectionLength.ToString(CultureInfo.InvariantCulture);
            return false;
        }
        detail = null;
        return true;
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

    static List<CommandCase> BuildCommandCases() {
        List<CommandCase> cases = new List<CommandCase>();

        // ToggleInline: bold.
        AddArm(cases, "bold caret at word start arms the style", "hello ‸world", "**", "**", Inline("**"));
        AddArm(cases, "bold caret at word start wraps the first input", "hello ‸world", "**", "**", "abc", "hello **abc‸**world", Inline("**"));
        Add(cases, "bold selection", "«world» peace", "**«world»** peace", Inline("**"));
        Add(cases, "bold keeps end spaces outside", "« hello »", " **«hello»** ", Inline("**"));
        Add(cases, "bold removes outside markers", "**«world»**", "«world»", Inline("**"));
        Add(cases, "bold removes inside markers", "«**world**»", "«world»", Inline("**"));
        Add(cases, "bold removes underscores outside selection", "__«world»__", "«world»", Inline("**"));
        Add(cases, "bold removes underscores inside selection", "«__world__»", "«world»", Inline("**"));
        Add(cases, "bold splits an underscore run", "__«a» b__", "«a» __b__", Inline("**"));
        Add(cases, "italic removes underscores outside selection", "_«world»_", "«world»", Inline("*"));
        Add(cases, "underscore bold remove right", "__hello«world»__", "**hello**«world»", Inline("**"));
        Add(cases, "underscore bold remove left", "__«hello»world__", "«hello»**world**", Inline("**"));
        Add(cases, "underscore italic remove middle", "_hello«wor»ld_", "*hello*«wor»*ld*", Inline("*"));
        Add(cases, "underscore bold keep valid left", "__hello «wor»ld__", "__hello__ «wor»**ld**", Inline("**"));
        Add(cases, "underscore bold extend from left", "pr«e __bold__»", "pr**«e bold**»", Inline("**"));
        Add(cases, "underscore bold extend to right", "__bold__« wo»rd", "**bold« wo»**rd", Inline("**"));
        Add(cases, "underscore bold merge two runs", "pr«e __one__ two __three__ f»oo", "pr**«e one two three f»**oo", Inline("**"));
        Add(cases, "underscore bold keep valid remainder", "__hello «world»__", "__hello__ «world»", Inline("**"));
        Add(cases, "underscore insertion repair touches only the affected run in a virtual quote/list line",
            "> - before ‸_word_ after", "> - before x‸*word* after",
            delegate(TextDocument document, int start, int length) {
                string line = document.GetText(0, document.TextLength);
                var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseInlineText(line, false), line);
                var plan = MarkdownInlineSpans.PlanUnderscoreInsertion(spans, line, start, "x");
                return plan != null && plan.Edits.Count == 1 && plan.Edits[0].Offset == start && plan.Edits[0].Length == 6 ? plan : null;
            });
        Add(cases, "table pipe separates emphasis for URL paste", "| «*a» | b* |", null,
            delegate(TextDocument document, int start, int length) {
                string row = document.GetText(0, document.TextLength);
                return LinkPasteRules.CutsInlinePair(row, start, start + length) &&
                    !LinkPasteRules.CutsInlinePair(row, start, start + length, true) ? null : new CommandResult();
            });
        Add(cases, "table pipe separates link labels for URL paste", "| «[a» | b](https://example.com) |", null,
            delegate(TextDocument document, int start, int length) {
                string row = document.GetText(0, document.TextLength);
                return LinkPasteRules.TouchesLinkOrReference(row, start, start + length) &&
                    !LinkPasteRules.TouchesLinkOrReference(row, start, start + length, true) ? null : new CommandResult();
            });
        Add(cases, "mermaid fence follows shared backtick tail rule", "‸", null,
            delegate(TextDocument document, int start, int length) {
                return !MermaidRender.IsMermaidFence("```mermaid `x") && MermaidRender.IsMermaidFence("  ~~~~\tMermaid `x") &&
                    MermaidRender.IsMermaidFence("```mermaid option") ? null : new CommandResult();
            });
        AddArm(cases, "bold caret with no word arms the style", "ab ‸", "**", "**", Inline("**"));
        AddArm(cases, "bold caret with no word wraps the first input", "ab ‸", "**", "**", "x", "ab **x‸**", Inline("**"));
        Add(cases, "bold multi-line adds per line", "«one\ntwo»", "**«one**\n**two»**", Inline("**"));
        Add(cases, "bold multi-line leaves wrapped line", "«**one**\ntwo»", "**«one**\n**two»**", Inline("**"));
        Add(cases, "bold multi-line all wrapped removes", "«**one**\n**two**»", "«one\ntwo»", Inline("**"));
        Add(cases, "bold multi-line toggles off inner selection", "**«one**\n**two»**", "«one\ntwo»", Inline("**"));
        Add(cases, "bold multi-line skips empty line", "«a\n\nb»", "**«a**\n\n**b»**", Inline("**"));
        Add(cases, "bold excludes next line at column zero", "«a\n»b", "**«a»**\nb", Inline("**"));
        Add(cases, "bold multi-line CRLF", "«a\r\nb»", "**«a**\r\n**b»**", Inline("**"));
        Add(cases, "bold multi-line CRLF removes", "«**a**\r\n**b**»", "«a\r\nb»", Inline("**"));
        Add(cases, "bold inside fence returns null", "```\n«x»\n```", null, Inline("**"));

        // ToggleInline on a whole link: a style already active in the label is removed (pair and
        // all) instead of wrapped again; otherwise the link is wrapped and the label's own pairs
        // of that style go, so the two never nest.
        Add(cases, "bold caret in a bold link label removes the pair", "m [**a‸b**](#x) n", "m [a‸b](#x) n", Inline("**"));
        Add(cases, "italic caret in an italic link label removes the pair", "m [*a‸b*](#x) n", "m [a‸b](#x) n", Inline("*"));
        Add(cases, "bold caret in a bold link label keeps a span", "m [**<span style=\"color:#FF0000\">a‸b</span>**](#x) n",
            "m [<span style=\"color:#FF0000\">a‸b</span>](#x) n", Inline("**"));
        Add(cases, "bold caret on a bold word edge in a link label removes the pair", "m [a **b‸** c](#x) n", "m [a b‸ c](#x) n", Inline("**"));
        Add(cases, "bold caret on a plain word wraps the link and drops inner pairs", "m [‸a **b** c](#x) n", "m **«[a b c](#x)»** n", Inline("**"));
        Add(cases, "italic keeps an inner bold pair when wrapping the link", "m [‸a **b** c](#x) n", "m *«[a **b** c](#x)»* n", Inline("*"));
        Add(cases, "bold on an outer-bold link with a bold label removes both", "m **[**a‸b**](#x)** n", "m [a‸b](#x) n", Inline("**"));
        Add(cases, "bold selection of the text of a bold link label removes the pair", "m [**«ab»**](#x) n", "m [«ab»](#x) n", Inline("**"));
        Add(cases, "removing bold keeps the shortcut reference id",
            "[**«foo»**]\n\n[**foo**]: target", "[«foo»][**foo**]\n\n[**foo**]: target", Inline("**"));
        Add(cases, "wide bold removal does not redirect a shortcut to its plain label",
            "«**A** [**foo**]»\n\n[**foo**]: /target\n[foo]: /other", "«A [foo][**foo**]»\n\n[**foo**]: /target\n[foo]: /other", Inline("**"));
        Add(cases, "wide bold application keeps a collapsed reference outside the new markers",
            "«A [foo][]»\n\n[foo]: /target", "**«A [foo][]»**\n\n[foo]: /target", Inline("**"));
        Add(cases, "wide bold application keeps the id when filling gaps in a collapsed label",
            "«A [**foo** bar][]»\n\n[**foo** bar]: /target", "**«A** [**foo** **bar**][**foo** bar]»\n\n[**foo** bar]: /target", Inline("**"));
        Add(cases, "removing code keeps the shortcut reference id",
            "[`«foo»`]\n\n[`foo`]: target", "[«foo»][`foo`]\n\n[`foo`]: target", Inline("`"));
        Add(cases, "wide code removal keeps the reference id and following selection",
            "«`A` [`foo`][] `B`»\n\n[`foo`]: /target\n[foo]: /other", "«A [foo][`foo`] B»\n\n[`foo`]: /target\n[foo]: /other", Inline("`"));
        Add(cases, "code removal before a link does not create an image", "`«!»`[x](u)", "«\\!»[x](u)", Inline("`"));
        Add(cases, "code removal before a link keeps the trailing backslash literal",
            @"`«C:\»`[Docs](url)", @"«C:\\»[Docs](url)", Inline("`"));
        Add(cases, "code removal before a link leaves a balanced backslash pair alone",
            @"`«C:\\»`[Docs](url)", @"«C:\\»[Docs](url)", Inline("`"));
        Add(cases, "code to highlight protects the adjacent link while removing code",
            "`«!»`[Docs](url)", "==«\\!»==[Docs](url)", Inline("=="));
        Add(cases, "code removal exposes a link after a bang without selecting the bang",
            "참고!`«[문서](a.md)»`", "참고\\!«[문서](a.md)»", Inline("`"));
        // A selection that covers the pair's own markers (all of them or one side) is still inside
        // that styled pair, so the style comes off instead of wrapping the link a second time.
        Add(cases, "bold selection with its stars in a bold link label removes the pair", "m [«**ab**»](#x) n", "m [«ab»](#x) n", Inline("**"));
        Add(cases, "italic selection with its stars in an italic link label removes the pair", "m [«*ab*»](#x) n", "m [«ab»](#x) n", Inline("*"));
        Add(cases, "bold selection with only the opening stars removes the pair", "m [«**ab»**](#x) n", "m [«ab»](#x) n", Inline("**"));
        Add(cases, "bold selection with only the closing stars removes the pair", "m [**a«b**»](#x) n", "m [a«b»](#x) n", Inline("**"));
        // A caret on a space or punctuation in the label (no word character beside it) stays a
        // plain caret after the link is wrapped or unwrapped, like the caret inside a word.
        Add(cases, "bold caret on a label space wraps the link and keeps a plain caret", "m [**a**‸ - b](#x) n", "m **[a‸ - b](#x)** n", Inline("**"));
        Add(cases, "bold caret on a label dash wraps the link and keeps a plain caret", "m [**a** ‸- b](#x) n", "m **[a ‸- b](#x)** n", Inline("**"));
        Add(cases, "bold caret on a label dash of an outer-bold link removes both and keeps a plain caret", "m **[**a** ‸- b](#x)** n", "m [a ‸- b](#x) n", Inline("**"));
        Add(cases, "bold caret in a bold link label in a table cell removes the pair",
            "| h | h | h |\n|---|---|---|\n| l | m [**a‸b**](#x) n | r |", "| h | h | h |\n|---|---|---|\n| l | m [a‸b](#x) n | r |", Inline("**"));
        Add(cases, "bold caret on a plain link word in a table cell wraps the link",
            "| h | h | h |\n|---|---|---|\n| l | m [‸a **b** c](#x) n | r |", "| h | h | h |\n|---|---|---|\n| l | m **«[a b c](#x)»** n | r |", Inline("**"));
        Add(cases, "bold removes the HTML alias inside the selected link", "«[<b>hello</b>](url)»", "«[hello](url)»", Inline("**"));
        Add(cases, "italic removes the HTML alias inside the selected link", "«[<i>hello</i>](url)»", "«[hello](url)»", Inline("*"));
        Add(cases, "bold wraps the whole plain link", "«[text](url)»", "**«[text](url)»**", Inline("**"));
        Add(cases, "bold ending in a label keeps the destination attached", "m «a [lab»el](url)", "m **«a [label](url)»**", Inline("**"));
        Add(cases, "bold gaps in outer italic stop on each side of the label",
            "«*a [**b** c](https://example.com)* d»", "«***a** [**b** **c**](https://example.com)* **d»**", Inline("**"));
        Add(cases, "bold gaps around nested italic stay inside the link brackets",
            "«a [*x **y***](https://example.com)»", "**«a** [***x** **y***](https://example.com)»", Inline("**"));
        Add(cases, "bold cannot move a closer through an image and autolink",
            "«**a** ![alt](p.png) <https://example.com>»", "«**a** **![alt](p.png) <https://example.com>»**", Inline("**"));
        Add(cases, "bold splits only the middle cell despite ticks in both neighbors",
            "| h | h | h |\n|---|---|---|\n| a` | **b *c «d»* e** | `f |",
            "| h | h | h |\n|---|---|---|\n| a` | **b *c*** *«d»* **e** | `f |", Inline("**"));

        // ToggleInline: a caret-only toggle at an edge arms the style for the text typed next
        // (no empty pair in the source), and an inside-word toggle keeps the word but never
        // leaves it selected (Hangul input).
        AddArm(cases, "bold caret at word end arms the style", "가나다‸", "**", "**", Inline("**"));
        AddArm(cases, "bold caret at word end wraps the first input", "가나다‸", "**", "**", "abc", "가나다**abc‸**", Inline("**"));
        Add(cases, "bold caret inside word keeps caret collapsed", "가‸나다", "**가‸나다**", Inline("**"));
        AddArm(cases, "bold caret after space arms the style", "가나다 ‸", "**", "**", Inline("**"));
        AddArm(cases, "bold caret after space wraps the first input", "가나다 ‸", "**", "**", "가", "가나다 **가‸**", Inline("**"));
        AddArm(cases, "bold caret at line start wraps the first input", "‸abc", "**", "**", "x", "**x‸**abc", Inline("**"));
        Add(cases, "bold caret before closing marker steps out", "**가나‸**", "**가나**‸", Inline("**"));
        // An empty pair alone on its line is a thematic break ("****"), so a caret-only command
        // declines on structure (see "bold caret on a rule returns null"). Keep the pair inside
        // text so this tests the empty-pair removal itself.
        Add(cases, "bold caret between empty pair removes pair", "x **‸** y", "x ‸ y", Inline("**"));
        Add(cases, "italic empty pair inside formula is literal", "$x*‸*y$", null, Inline("*"));
        Add(cases, "italic empty pair outside formula still disappears", "$x$ *‸* y", "$x$ ‸ y", Inline("*"));
        // Arming twice writes nothing either time; the host cancels the second toggle.
        AddArm(cases, "bold double toggle at word end stays armed without text", "가나다‸", "**", "**", Inline("**"));
        Add(cases, "bold double toggle inside word restores", "가‸나다", "가‸나다", Inline("**"), 2);
        AddArm(cases, "bold double toggle at empty line stays armed without text", "‸", "**", "**", Inline("**"));
        AddArm(cases, "italic caret at word end arms the style", "가나다‸", "*", "*", Inline("*"));
        AddArm(cases, "italic caret at word end wraps the first input", "가나다‸", "*", "*", "가", "가나다*가‸*", Inline("*"));
        Add(cases, "italic caret inside word keeps caret collapsed", "가‸나다", "*가‸나다*", Inline("*"));
        AddArm(cases, "italic caret after space arms the style", "가나다 ‸", "*", "*", Inline("*"));
        Add(cases, "italic caret before closing marker steps out", "*가나‸*", "*가나*‸", Inline("*"));
        AddArm(cases, "italic does not treat bold pair as marker", "**가나‸**", "*", "*", Inline("*"));
        // Same rule-line caveat as the bold empty-pair case above: the bold pair sits inside text.
        AddArm(cases, "italic caret inside bold empty pair is not italic pair", "x **‸** y", "*", "*", Inline("*"));
        AddArm(cases, "strike caret at word end arms the style", "가나다‸", "~~", "~~", Inline("~~"));
        AddArm(cases, "strike caret at word end wraps the first input", "가나다‸", "~~", "~~", "x", "가나다~~x‸~~", Inline("~~"));
        Add(cases, "strike caret inside word keeps caret collapsed", "가‸나다", "~~가‸나다~~", Inline("~~"));
        AddArm(cases, "strike caret after space arms the style", "가나다 ‸", "~~", "~~", Inline("~~"));
        Add(cases, "strike caret before closing marker steps out", "~~가나‸~~", "~~가나~~‸", Inline("~~"));

        // A pair written at a line start must not merge with a tilde run into a fence opener.
        Add(cases, "strike at line start reuses the opening run", "«~~abc»", "«~~abc»~~", Inline("~~"));
        Add(cases, "strike at line start leaves a single tilde alone", "«~abc»", null, Inline("~~"));
        Add(cases, "strike at line start leaves a tilde-only run alone", "«~~»", null, Inline("~~"));
        AddArm(cases, "strike arm at line start does not wrap a typed tilde into a fence", "‸~~abc", "~~", "~~", "~", "~‸~~abc", Inline("~~"));

        // ToggleInline: italic and strike.
        Add(cases, "italic wraps", "«x»", "*«x»*", Inline("*"));
        Add(cases, "italic does not treat bold as wrapped", "**«x»**", "***«x»***", Inline("*"));
        Add(cases, "italic removes outside", "*«x»*", "«x»", Inline("*"));
        Add(cases, "italic removes inside", "«*x*»", "«x»", Inline("*"));
        Add(cases, "strike wraps", "«x»", "~~«x»~~", Inline("~~"));
        Add(cases, "strike removes", "~~«x»~~", "«x»", Inline("~~"));

        // ToggleInline: code.
        Add(cases, "code wraps", "«x»", "`«x»`", Inline("`"));
        Add(cases, "code uses longer fence for backtick", "«a`b»", "`` «a`b» ``", Inline("`"));
        Add(cases, "code keeps a single tick beside a longer run", "«a```b»", "`«a```b»`", Inline("`"));
        Add(cases, "code pads a single tick beside leading backticks", "«``a»", "` «``a» `", Inline("`"));
        Add(cases, "code pads a single tick beside trailing backticks", "«a``»", "` «a``» `", Inline("`"));
        Add(cases, "code uses the shortest run away from a line start", "x «a``b»", "x `«a``b»`", Inline("`"));
        Add(cases, "code needing three ticks at a line start returns null", "«`a``b»", null, Inline("`"));
        Add(cases, "code removes a padded single tick", "«` ``a `»", "«``a»", Inline("`"));
        Add(cases, "code removes single fence", "`«x»`", "«x»", Inline("`"));
        Add(cases, "code between adjacent spans preserves both pairs and spaces", "`foo` «and» `bar`", "`foo` `«and»` `bar`", Inline("`"));
        Add(cases, "code caret between adjacent spans wraps its word", "`foo` a‸nd `bar`", "`foo` `a‸nd` `bar`", Inline("`"));
        Add(cases, "code across two spans wraps the plain word between them", "«`a` and `b`»", "`«a` `and` `b»`", Inline("`"));
        Add(cases, "code over two separate spans removes both", "«`foo` `bar`»", "«foo bar»", Inline("`"));
        Add(cases, "code over a span and a separate word wraps the word", "«`foo` bar»", "`«foo` `bar»`", Inline("`"));
        Add(cases, "code twice over a span and a separate word removes both", "«`foo` bar»", "«foo bar»", Inline("`"), 2);
        Add(cases, "code over a span touching a word joins them", "«`foo`bar»", "`«foobar»`", Inline("`"));
        Add(cases, "code over text touching an inner span joins them", "«a``b``c»", "`«abc»`", Inline("`"));
        Add(cases, "code over a long-fence span touching a word joins them", "«``foo``bar»", "`«foobar»`", Inline("`"));
        Add(cases, "code on a word touching an unselected span joins it", "`foo`«bar»", "`foo«bar»`", Inline("`"));
        Add(cases, "code twice on a word touching an unselected span restores it", "`foo`«bar»", "`foo`«bar»", Inline("`"), 2);
        Add(cases, "code removes only the selected prefix of a span", "`«foo»bar`", "«foo»`bar`", Inline("`"));
        Add(cases, "code removes only the selected interior of a span", "`a«b»c`", "`a`«b»`c`", Inline("`"));
        Add(cases, "code removes only the selected word of a spaced span", "`foo «bar»`", "`foo` «bar»", Inline("`"));
        Add(cases, "code removes only the selected parts of two spans", "`red «apple` `green» pear`", "`red` «apple green» `pear`", Inline("`"));
        Add(cases, "code removes only the selected prefix when the opening tick is selected", "«`foo» bar`", "«foo» `bar`", Inline("`"));
        Add(cases, "code removes only the selected suffix when the closing tick is selected", "`foo «bar`»", "`foo` «bar»", Inline("`"));
        Add(cases, "code keeps a span whose opening tick alone is selected", "«`foo` `»bar`", "«foo» `bar`", Inline("`"));
        Add(cases, "code refuses a partial removal that opens a fence", "`«~~~ a» b`", null, Inline("`"));
        Add(cases, "code refuses a partial removal whose trailing backslash would escape the remaining tick", "`«C:\\Temp\\»report.txt`", null, Inline("`"));
        Add(cases, "code refuses a backtick-only fallback removal that opens a fence", "`` ```«foo» ``", null, Inline("`"));
        Add(cases, "code between adjacent spans in a cell preserves both pairs", "| h |\n|---|\n| `foo` «and» `bar` |", "| h |\n|---|\n| `foo` `«and»` `bar` |", Inline("`"));
        Add(cases, "code removes one pair around literal HTML after an unmatched tick in another cell",
            "| h | h |\n|---|---|\n| a` | «`<b>x</b>`» |", "| h | h |\n|---|---|\n| a` | «<b>x</b>» |", Inline("`"));
        Add(cases, "code inside paired HTML toggles twice independently of the preceding cell",
            "| h | h |\n|---|---|\n| a` | <b>«x»</b> |", "| h | h |\n|---|---|\n| a` | <b>«x»</b> |", Inline("`"), 2);
        Add(cases, "code after a math tick treats literal HTML as one body",
            "$a`$ «`<b>x</b>`»", "$a`$ «<b>x</b>»", Inline("`"));
        Add(cases, "code skips opaque images and autolinks between text runs",
            "«a ![alt](p.png) <https://example.com> b»", "`«a` ![alt](p.png) <https://example.com> `b»`", Inline("`"));
        Add(cases, "code removes long fence with padding", "`` «a`b» ``", "«a`b»", Inline("`"));
        Add(cases, "code removes long fence selected whole", "«`` a`b ``»", "«a`b»", Inline("`"));
        // 11-08 user video: "`코드`" pasted from a page whose code showed the backticks ("`` `코드` ``"), then the code button on it split the markers.
        Add(cases, "code removes a long fence around backticked text (visible text selected)", "`` «`코드`» ``", "«`코드`»", Inline("`"));
        Add(cases, "code removes a long fence around backticked text (selected whole)", "«`` `코드` ``»", "«`코드`»", Inline("`"));
        Add(cases, "code removes a long fence around backticked text (word inside selected)", "`` `«코드»` ``", "«`코드`»", Inline("`"));
        Add(cases, "code twice on backticked text comes back", "«`코드`»", "`«코드»`", Inline("`"), 2);
        AddArm(cases, "code caret with no word arms the style", "‸", "`", "`", Inline("`"));
        AddArm(cases, "code caret with no word wraps the first input", "‸", "`", "`", "x", "`x‸`", Inline("`"));
        AddArm(cases, "code caret at word end wraps the first input", "가나다‸", "`", "`", "a", "가나다`a‸`", Inline("`"));
        Add(cases, "code multi-line", "«a\nb»", "`«a`\n`b»`", Inline("`"));
        Add(cases, "code multi-line CRLF", "«a\r\nb»", "`«a`\r\n`b»`", Inline("`"));
        Add(cases, "inline skips heading prefix", "# «title»", "# **«title»**", Inline("**"));
        Add(cases, "inline skips list prefix", "- «item»", "- **«item»**", Inline("**"));
        Add(cases, "inline keeps trailing space outside", "«word » tail", "**«word»**  tail", Inline("**"));

        // SetHeading.
        Add(cases, "heading h1", "«title»", "# «title»", Heading(1));
        Add(cases, "heading h2 multi-line", "«one\ntwo»", "## «one\n## two»", Heading(2));
        Add(cases, "heading replaces level", "## «title»", "### «title»", Heading(3));
        Add(cases, "heading toggles same level to body", "# «title»", "«title»", Heading(1));
        Add(cases, "heading level zero removes", "### «title»", "«title»", Heading(0));
        Add(cases, "heading keeps quote prefix", "> «title»", "> ## «title»", Heading(2));
        Add(cases, "heading removes list marker", "- «item»", "# «item»", Heading(1));
        Add(cases, "heading removes list and old heading", "- ## «item»", "# «item»", Heading(1));
        // The item's room after the quote markers is part of the item (ParsePrefix reads the marker
        // past it): a heading over a quoted item takes that room with the marker, so ">    - b"
        // becomes "> # b" instead of "> #    b". A one-level quote and a plain indented list keep
        // their existing answer.
        Add(cases, "heading replaces nested quoted list item", ">    - «b»", "> # «b»", Heading(1));
        Add(cases, "heading replaces quoted list item", "> - «b»", "> # «b»", Heading(1));
        Add(cases, "heading keeps indentation outside a quote", "  - «b»", "  # «b»", Heading(1));
        // ATX markers set a heading only within the first three columns (CommonMark; the live view
        // and the basic view read the same limit), and ParsePrefix finds a marker after the whole
        // leading run. A line indented four or more columns therefore has no heading slot: the
        // command takes that room with the marker and writes the marker at the line start. H3 on
        // "    - item" used to leave "    ### item", which both views kept as plain paragraph
        // text, so the button looked dead (b56c6 format-abuse, seed 7 step 34).
        Add(cases, "heading replaces a deeply indented list item", "    - «item»", "### «item»", Heading(3));
        Add(cases, "heading replaces a deeply indented task item", "    - [ ] «item»", "### «item»", Heading(3));
        Add(cases, "heading over deeply indented text writes at the line start", "    «text»", "### «text»", Heading(3));
        Add(cases, "heading strips deep indentation per line", "«    - one\n  - two»", "### «one\n  ### two»", Heading(3));
        Add(cases, "heading keeps three columns of indentation", "   - «item»", "   # «item»", Heading(1));
        Add(cases, "heading keeps a quoted slot after indentation", "    > - «b»", "    > # «b»", Heading(1));
        // A marker already written at that depth is plain text too, so the same command rewrites
        // it at the line start (and the next press toggles the real heading off).
        Add(cases, "heading normalizes a deeply indented marker", "    ### «deep»", "### «deep»", Heading(3));
        Add(cases, "heading normalizes a deeply indented marker then toggles", "    ### «deep»", "«deep»", Heading(3), 2);
        Add(cases, "heading level zero on a deeply indented marker removes the marker", "    ### «deep»", "    «deep»", Heading(0));
        // A heading after a list marker is the one both views read at any depth (the marker is
        // read after the item's own marker, not from the line start), so a nested item's heading
        // keeps its level: the same level toggles it off in place, and another level takes the
        // item's place at the line start like every other deep write.
        Add(cases, "heading toggles a deeply indented list heading off", "    - ### «t»", "    «t»", Heading(3));
        Add(cases, "heading replaces a deeply indented list heading", "    - ### «t»", "## «t»", Heading(2));
        Add(cases, "mixed heading levels keep the matching nested heading active after list removal",
            "    - ## «Title\nOther»", "## «Title\n## Other»", Heading(2));
        Add(cases, "bold wraps the body of an indented center frame",
            "  «<center>Title</center>»", "  <center>**«Title»**</center>", Inline("**"));
        // The heading writes its separator space even on an empty body: "#" alone is a heading,
        // but the first character typed after it would make "#제목" and the line would lose the
        // heading the button just drew (bughunt2 insert 2). The caret lands after the space.
        Add(cases, "heading on empty line", "‸", "# ‸", Heading(1));
        Add(cases, "heading on empty list item", "- ‸", "# ‸", Heading(1));
        Add(cases, "heading on empty quoted list item", "> - ‸", "> # ‸", Heading(1));
        Add(cases, "heading on empty quoted line", "> ‸", "> # ‸", Heading(1));
        Add(cases, "heading mixed levels keeps line and sets all", "«# one\ntwo»", "«## one\n## two»", Heading(2));
        Add(cases, "R7-03 heading decides once across a table",
            "«# one\n| a |\n|---|\ntwo»", "«# one\n| a |\n|---|\n# two»", Heading(1));
        Add(cases, "heading CRLF multi-line", "«one\r\ntwo»", "# «one\r\n# two»", Heading(1));
        Add(cases, "heading level zero on body returns null", "«x»", null, Heading(0));
        Add(cases, "heading invalid level returns null", "«x»", null, Heading(7));
        Add(cases, "heading inside fence returns null", "```\n«title»\n```", null, Heading(1));
        // A selection that spans a fence takes only the ordinary lines around it: the two fence
        // lines and the code between them keep their bytes (b56c9 format-abuse: cmd:h2 and cmd:h0
        // left a code fence unclosed on selections like this one).
        Add(cases, "heading over paragraphs around a fence leaves the fence alone",
            "«above\n```\ncode\n```\nbelow»", "## «above\n```\ncode\n```\n## below»", Heading(2));
        // The body command drops the ordinary heading's marker only: the "# code" line is code
        // text inside the block, the fences keep every byte, and the heading whose body is a
        // fence run keeps its marker (dropping it would leave "```" at the line start and open a
        // block with no partner).
        Add(cases, "level zero over paragraphs around a fence leaves the fence alone",
            "«# ```\n```\n# code\n```\n# below»", "«# ```\n```\n# code\n```\nbelow»", Heading(0));
        Add(cases, "heading caret on a fence line returns null", "‸```\ntext\n```", null, Heading(2));
        // A closing fence cannot supply a setext paragraph. Dashes are a rule here;
        // equals signs are ordinary text and can take a heading without touching the fence.
        Add(cases, "heading on a rule under a closing fence returns null",
            "```\ncode\n```\n«---»\ntail", null, Heading(2));
        Add(cases, "heading on literal equals under a closing fence leaves the fence alone",
            "```\ncode\n```\n«====»\ntail", "```\ncode\n```\n## «====»\ntail", Heading(2));
        Add(cases, "heading skips a spaced rule inside a quote",
            "> «- - -»", null, Heading(2));
        // A setext heading ("제목" + "====" / "----") is the heading the screen draws, so the
        // heading command writes the ATX marker and takes the underline with it in one command
        // (the old marker left the "====" as a body line or turned "----" into a rule), and the
        // body command turns it into a plain paragraph by dropping the underline alone
        // (bughunt4 P2-2).
        Add(cases, "heading over a setext h1 writes ATX and drops the underline", "«제목\n====»", "## «제목»", Heading(2));
        Add(cases, "heading over a setext h2 writes ATX and drops the underline", "«제목»\n----", "# «제목»", Heading(1));
        Add(cases, "heading same level on a setext heading returns to body", "«제목»\n====", "«제목»", Heading(1));
        Add(cases, "heading level zero on a setext heading drops the underline", "«제목»\n====", "«제목»", Heading(0));
        Add(cases, "heading caret on the underline edits its paragraph", "제목\n«====»", "## 제목‸", Heading(2));
        Add(cases, "heading preserves rule below a link definition", "«[ref]: https://example.com»\n---", "## «[ref]: https://example.com»\n---", Heading(2));
        Add(cases, "heading preserves equals below a footnote definition", "«[^1]: note»\n===", "# «[^1]: note»\n===", Heading(1));
        Add(cases, "heading over a setext heading keeps the next line", "«제목»\n====\n본문", "## «제목»\n본문", Heading(2));
        Add(cases, "heading over a setext heading CRLF", "«제목»\r\n====", "## «제목»", Heading(2));
        Add(cases, "heading skips blank lines in multi-paragraph selection", "«a\n\nb»", "## «a\n\n## b»", Heading(2));
        Add(cases, "heading toggles off across blank lines", "«## a\n\n## b»", "«a\n\nb»", Heading(2));
        Add(cases, "heading toggles off across quoted blank lines", "«> ## a\n>\n> ## b»", "«> a\n>\n> b»", Heading(2));

        // ToggleList.
        Add(cases, "bullet add", "«a»", "- «a»", ListAs(ListKind.Bullet));
        Add(cases, "bullet add multi-line", "«a\nb»", "- «a\n- b»", ListAs(ListKind.Bullet));
        Add(cases, "bullet remove", "- «a»", "«a»", ListAs(ListKind.Bullet));
        Add(cases, "R6-02 merged descending list edits map both selection endpoints", "- «aaa\n- bbb»", "«aaa\nbbb»",
            delegate(TextDocument document, int start, int length) {
                CommandResult part = MarkdownCommands.ToggleList(document, start, length, ListKind.Bullet);
                if (part == null) return null;
                var merged = new CommandResult();
                merged.Edits.AddRange(part.Edits);
                MarkdownCommands.FinishSelection(merged, start, start + length);
                return merged;
            });
        Add(cases, "R6-17 list removal keeps the marker that hides a fence opener", "- «```code»\nbody", null, ListAs(ListKind.Bullet));
        Add(cases, "number add", "«a»", "1. «a»", ListAs(ListKind.Number));
        Add(cases, "number renumbers converted lines", "«1. a\n- b»", "«1. a\n2. b»", ListAs(ListKind.Number));
        Add(cases, "number indentation levels are independent", "«a\n  b\nc»", "1. «a\n  1. b\n2. c»", ListAs(ListKind.Number));
        Add(cases, "R44-06 nested bullet list to numbered preserves nesting and resets sub-counters",
            "«- a\n  - a1\n  - a2\n- b\n  - b1»", "«1. a\n   1. a1\n   2. a2\n2. b\n   1. b1»", ListAs(ListKind.Number));
        Add(cases, "R44-01 bullet link labeled X is not a task box", "- ‸[X](https://x.com)", null, Task());
        Add(cases, "number converts to bullet", "1. «a»", "- «a»", ListAs(ListKind.Bullet));
        Add(cases, "task add", "«a»", "- [ ] «a»", ListAs(ListKind.Task));
        Add(cases, "task remove", "- [ ] «a»", "«a»", ListAs(ListKind.Task));
        Add(cases, "bullet converts to task", "- «a»", "- [ ] «a»", ListAs(ListKind.Task));
        Add(cases, "list marker goes after quote prefix", "> «a»", "> - «a»", ListAs(ListKind.Bullet));
        Add(cases, "list keeps indentation", "  «a»", "  - «a»", ListAs(ListKind.Bullet));
        Add(cases, "list CRLF", "«a»\r\nb", "- «a»\r\nb", ListAs(ListKind.Bullet));
        Add(cases, "list removes mixed indentation", "«- a\n  - b»", "«a\n  b»", ListAs(ListKind.Bullet));
        Add(cases, "list inside fence returns null", "```\n«a»\n```", null, ListAs(ListKind.Bullet));
        // Quoted lists (bughunt 11): the item's room after the quote markers is the nesting level,
        // the same key MarkdownStructuralInput uses, so a nested item starts at 1 and lists at
        // different quote depths never share a counter. Outside a quote nothing changes.
        Add(cases, "number quoted nested items keep their own levels",
            "«> 1. a\n>    1. b\n>    - c\n> 2. d»", "«> 1. a\n>    1. b\n>    2. c\n> 2. d»", ListAs(ListKind.Number));
        Add(cases, "number add three quoted lines",
            "«> a\n> b\n> c»", "«> 1. a\n> 2. b\n> 3. c»", ListAs(ListKind.Number));
        Add(cases, "number add in a nested quote",
            "«> > a\n> > b»", "«> > 1. a\n> > 2. b»", ListAs(ListKind.Number));
        Add(cases, "number nested quote level starts at one",
            "«> 1. a\n> > - b»", "«> 1. a\n> > 1. b»", ListAs(ListKind.Number));
        Add(cases, "number removes a quoted list",
            "«> 1. a\n>    1. b»", "«> a\n>    b»", ListAs(ListKind.Number));
        Add(cases, "list marker follows a quote's own indentation",
            "«>    hello»", "«>    1. hello»", ListAs(ListKind.Number));
        Add(cases, "number levels outside quotes stay independent",
            "«- a\n    - b\n- c»", "«1. a\n    1. b\n2. c»", ListAs(ListKind.Number));
        Add(cases, "bullet skips blank lines in multi-paragraph selection", "«a\n\nb»", "- «a\n\n- b»", ListAs(ListKind.Bullet));
        Add(cases, "number skips blank lines in multi-paragraph selection", "«a\n\nb»", "1. «a\n\n2. b»", ListAs(ListKind.Number));
        Add(cases, "task skips blank lines in multi-paragraph selection", "«a\n\nb»", "- [ ] «a\n\n- [ ] b»", ListAs(ListKind.Task));
        Add(cases, "bullet removes loose list across blank lines", "«- a\n\n- b»", "«a\n\nb»", ListAs(ListKind.Bullet));
        Add(cases, "bullet skips quoted blank line in selection", "«> a\n>\n> b»", "«> - a\n>\n> - b»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r9-neon2 bullet skips spaced rule", "«- - -»", null, ListAs(ListKind.Bullet));
        Add(cases, "fb18r9-neon2 bullet skips quoted spaced rule", "> «- - -»", null, ListAs(ListKind.Bullet));
        Add(cases, "fb18r9-neon2 number skips spaced rule in selection", "«a\n- - -\nb»", "1. «a\n- - -\n2. b»", ListAs(ListKind.Number));
        Add(cases, "fb18r9-neon2 bullet removes list across spaced rule", "«- a\n- - -\n- b»", "«a\n- - -\nb»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-1 bullet off across dash rule neutralizes rule", "«- a\n---\n- b»", "«a\n***\nb»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-1 single bullet off above dash rule neutralizes rule", "- «a»\n---", "«a»\n***", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-1 number off across dash rule neutralizes rule", "«1. a\n---\n2. b»", "«a\n***\nb»", ListAs(ListKind.Number));
        Add(cases, "fb18r10-1 quote off across quoted dash rule neutralizes rule", "«> a\n> ---»", "«a\n***»", QuoteCommand());
        Add(cases, "fb18r10-1 quote off on quoted dash rule under paragraph neutralizes rule", "a\n> «---»", "a\n«***»", QuoteCommand());
        Add(cases, "fb18r10-1 number off on ordered dash rule under paragraph neutralizes rule", "a\n1. «---»", "a\n«***»", ListAs(ListKind.Number));
        Add(cases, "fb18r10-1 heading off exposing next dash rule neutralizes rule", "«a\n===\n---»", "«a\n***»", Heading(0));
        Add(cases, "fb18r10-1 heading off above equals inserts blank line", "# «a»\n===", "«a»\n\n===", Heading(0));
        Add(cases, "fb18r10-1 bullet off under lazy quote keeps dash rule", "> q\n- «a»\n---", "> q\n«a»\n---", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-1 backspace list marker above dash rule neutralizes rule", "- ‸a\n---", "‸a\n***",
            delegate(TextDocument document, int start, int length) { return MarkdownStructuralInput.Backspace(document, start, false); });
        Add(cases, "fb18r10-1 backspace quote on dash rule under paragraph neutralizes rule", "a\n> ‸---", "a\n‸***",
            delegate(TextDocument document, int start, int length) { return MarkdownStructuralInput.Backspace(document, start, false); });
        Add(cases, "fb18r10-1 backspace quote on equals under paragraph inserts blank line", "a\n> ‸===", "a\n\n‸===",
            delegate(TextDocument document, int start, int length) { return MarkdownStructuralInput.Backspace(document, start, false); });
        Add(cases, "fb18r10-2 bullet on setext h1 converts to atx and drops underline", "«Title\n===»", "- # «Title»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-2 number on setext h2 converts to atx and drops underline", "«Title\n---»", "1. ## «Title»", ListAs(ListKind.Number));
        Add(cases, "fb18r10-2 bullet on setext underline redirects to title", "Title\n«===»", "- # Title‸", ListAs(ListKind.Bullet));
        Add(cases, "fb18r10-2 quote on setext h1 converts to atx and drops underline", "«Title\n===»", "> # «Title»", QuoteCommand());
        Add(cases, "fb18r10-2 quote on deeply indented setext collapses indent", "«    Title\n===»", "> # «Title»", QuoteCommand());
        Add(cases, "fb18r11-1 unquote above lazy quote neutralizes trailing dash rule", "> «a»\nb\n---", "«a»\nb\n***", QuoteCommand());
        Add(cases, "fb18r11-1 unquote above multi-line lazy quote neutralizes trailing dash rule", "> «a»\nb\nc\n---", "«a»\nb\nc\n***", QuoteCommand());
        Add(cases, "fb18r11-1 unquote above lazy quote inserts blank before equals", "> «a»\nb\n===", "«a»\nb\n\n===", QuoteCommand());
        Add(cases, "fb18r11-1 backspace quote above lazy quote neutralizes trailing dash rule", "> ‸a\nb\n---", "‸a\nb\n***",
            delegate(TextDocument document, int start, int length) { return MarkdownStructuralInput.Backspace(document, start, false); });
        Add(cases, "fb18r11-1 bullet inside quote above lazy quote neutralizes trailing dash rule", "> «a»\nb\n---", "> - «a»\nb\n***", ListAs(ListKind.Bullet));
        Add(cases, "fb18r11-1 heading inside quote above lazy quote neutralizes trailing dash rule", "> «a»\nb\n---", "> # «a»\nb\n***", Heading(1));
        Add(cases, "fb18r11-1 unquote above lazy quote preserves dash inside closed math block", "> «a»\nb\n$$\nx\n---\n$$", "«a»\nb\n$$\nx\n---\n$$", QuoteCommand());
        Add(cases, "fb18r11-7 mixed CR before LF equals preserves blank line", "a\r> «===»\n", "a\r\r«===»\n", QuoteCommand());
        Add(cases, "fb18r11-2 setext h1 to atx h2 escapes trailing hashes", "«Title ###\n===»", "## «Title \\###»", Heading(2));
        Add(cases, "fb18r11-2 setext h1 to bullet escapes trailing hashes", "«Title ###\n===»", "- # «Title \\###»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r11-2 setext h1 to quote escapes trailing hashes", "«Title ###\n===»", "> # «Title \\###»", QuoteCommand());
        Add(cases, "fb18r11-2 setext all-hash title to atx h2 escapes leading hash", "«#######\n===»", "## \\«#######»", Heading(2));
        Add(cases, "fb18r11-2 setext seven-hash title to bullet escapes leading hash", "«#######\n===»", "- # \\«#######»", ListAs(ListKind.Bullet));
        Add(cases, "fb18r11-2 plain text trailing hashes to h1 escapes closing hashes", "«Title ###»", "# «Title \\###»", Heading(1));
        Add(cases, "fb18r11-2 deeply indented seven hashes heading keeps freshStart before escape", "«    #######»", "# «\\#######»", Heading(1));
        Add(cases, "fb18r12-neon4 front-matter formation still guards exposed setext underline",
            "> «---»\n\n\n```\n---\nfoo\n===", "«---»\n\n\n```\n---\nfoo\n\n===", QuoteCommand());

        // ToggleTaskCheck.
        Add(cases, "task check flips unchecked", "- [ ] ‸task", "- [x] ‸task", Task());
        Add(cases, "task check flips checked", "- [x] ‸task", "- [ ] ‸task", Task());
        Add(cases, "task check flips uppercase", "- [X] ‸task", "- [ ] ‸task", Task());
        Add(cases, "task check ignores plain bullet", "- ‸item", null, Task());
        Add(cases, "R5-13 task check preserves both separator runs", "- \t[ ]  ‸item", "- \t[x]  ‸item", Task());
        Add(cases, "R5-13 task check ignores an ordered item's literal box", "1)  [x]  ‸item", null, Task());
        Add(cases, "task check ignores plain line", "‸text", null, Task());
        Add(cases, "task check inside fence returns null", "```\n- [ ] ‸x\n```", null, Task());
        Add(cases, "task check CRLF", "- [ ] ‸a\r\nb", "- [x] ‸a\r\nb", Task());
        // The box ends at "]": the screen draws "- [x]done" as a task, so the commands read the
        // same marker (bughunt2 insert 11) and never write a second box in front of it.
        Add(cases, "task check flips a box without a following space", "- [x]‸done", "- [ ]‸done", Task());
        Add(cases, "task toggle removes a box without a following space", "- [x]«done»", "«done»", ListAs(ListKind.Task));
        Add(cases, "bullet replaces a box without a following space", "- [ ]«done»", "- «done»", ListAs(ListKind.Bullet));
        Add(cases, "heading takes a box without a following space", "- [x]«done»", "# «done»", Heading(1));

        // ToggleQuote.
        Add(cases, "quote add", "«abc»", "> «abc»", QuoteCommand());
        Add(cases, "quote add multi-line", "«a\nb»", "> «a\n> b»", QuoteCommand());
        Add(cases, "quote adds marker on empty interior line", "«a\n\nb»", "> «a\n>\n> b»", QuoteCommand());
        Add(cases, "quote remove", "> «abc»", "«abc»", QuoteCommand());
        Add(cases, "quote remove ignores blank interior line", "«> a\n\n> b»", "«a\n\nb»", QuoteCommand());
        Add(cases, "table cell code to highlight keeps escaped pipe", "| h |\n| --- |\n| «`a\\|b`» |", "| h |\n| --- |\n| ==«a\\|b»== |", Inline("=="));
        Add(cases, "table cell code keeps the line break outside both runs",
            "| h |\n| --- |\n| «alpha<br>beta» |", "| h |\n| --- |\n| `«alpha`<br>`beta»` |", Inline("`"));
        Add(cases, "table cell highlight back to code keeps escaped pipe", "| h |\n| --- |\n| «==a\\|b==» |", "| h |\n| --- |\n| `«a\\|b»` |", Inline("`"));
        Add(cases, "highlight to code skips blank and image lines",
            "«==one==\n\n![alt](p.png)\nplain\n==two==»", "`«one`\n\n![alt](p.png)\n`plain`\n`two»`", Inline("`"));
        Add(cases, "code to highlight skips blank, image and rule lines",
            "«`one`\n\n![alt](p.png)\n***\n`two`»", "==«one==\n\n![alt](p.png)\n***\n==two»==", Inline("=="));
        Add(cases, "quote add when one line is unquoted", "«> a\nb»", "> «> a\n> b»", QuoteCommand());
        Add(cases, "quote mixed selection respects depth limit", "«> > > > > > deep\nplain»", "«> > > > > > deep\n> plain»", QuoteCommand());
        Add(cases, "quote mixed selection adds at five levels", "«> > > > > deep\nplain»", "> «> > > > > deep\n> plain»", QuoteCommand());
        Add(cases, "quote removes one nested level", "> > «a»", "> «a»", QuoteCommand());
        Add(cases, "quote inside fence returns null", "```\n«a»\n```", null, QuoteCommand());
        Add(cases, "quote CRLF multi-line", "«a\r\nb»", "> «a\r\n> b»", QuoteCommand());
        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF";
            foreach (var row in new[] {
                new[] { "last row leaves the quote", "> a|> ‸b", "> a||‸b" },
                new[] { "caret at the row start stays on its row", "> a|‸> b", "> a||‸b" },
                new[] { "middle row leaves the quote", "> a|> ‸b|> c", "> a||‸b|> c" },
                new[] { "row below an alert title leaves the alert", "> [!NOTE]|> ‸b", "> [!NOTE]||‸b" },
                new[] { "second alert row leaves the alert", "> [!NOTE]|> a|> ‸b", "> [!NOTE]|> a||‸b" },
                new[] { "mixed depth keeps the shallow row out", "«> > a|> b»", "«> a||b»" },
                new[] { "nested row leaves the inner quote only", "> > a|> > ‸b", "> > a|>|> ‸b" },
                new[] { "three rows get one blank row", "> x|> «a|> b|> c»", "> x||«a|b|c»" },
                new[] { "list row needs no blank row", "> a|> - ‸b", "> a|- ‸b" },
                new[] { "row below a quoted fence needs no blank row", "> ```|> x|> ```|> ‸b", "> ```|> x|> ```|‸b" },
                new[] { "row inside a nested quoted fence needs no blank row", "> > ```|> > ‸x", "> > ```|> ‸x" } })
                Add(cases, "quote remove: " + row[0] + name, row[1].Replace("|", newline), row[2].Replace("|", newline), QuoteCommand());
            Add(cases, "quote remove: fence row stays quoted" + name, "> a" + newline + "> ‸```", null, QuoteCommand());
            Add(cases, "quote remove: table below quoted text needs no blank row" + name,
                String.Join(newline, "> Notes", "> «| A | B |", "> | --- | --- |", "> | 1 | 2 |»"),
                String.Join(newline, "> Notes", "«| A | B |", "| --- | --- |", "| 1 | 2 |»"), QuoteCommand());
            Add(cases, "quote remove: nested table below quoted text needs no blank row" + name,
                String.Join(newline, "> > Notes", "> > «| A | B |", "> > | --- | --- |»"),
                String.Join(newline, "> > Notes", "> «| A | B |", "> | --- | --- |»"), QuoteCommand());
            Add(cases, "quote remove: table header leaving its quoted delimiter row gets a blank row" + name,
                String.Join(newline, "> Notes", "> ‸| A | B |", "> | --- | --- |"),
                String.Join(newline, "> Notes", "", "‸| A | B |", "> | --- | --- |"), QuoteCommand());
        }

        // InsertRule. The caret lands on the new empty line under the rule: typing right after
        // "---" would turn the rule into a paragraph ("---text").
        Add(cases, "rule after non-empty last line", "abc\n‸def", "abc\ndef\n\n---\n‸", Rule());
        Add(cases, "rule between non-empty lines", "‸abc\ndef", "abc\n\n---\n‸\ndef", Rule());
        Add(cases, "rule after non-empty document end", "abc‸", "abc\n\n---\n‸", Rule());
        Add(cases, "rule in empty document", "‸", "---\n‸", Rule());
        Add(cases, "rule after empty interior line", "abc\n‸\ndef", "abc\n\n---\n‸\ndef", Rule());
        Add(cases, "rule CRLF", "‸abc\r\ndef", "abc\r\n\r\n---\r\n‸\r\ndef", Rule());
        Add(cases, "rule after empty trailing line", "abc\n‸", "abc\n\n---\n‸", Rule());
        // A fence line and the code inside a fence are literal: a rule written there is code text,
        // and a "---" code line must never be removed as if it were a rule (bughunt2 insert 1).
        Add(cases, "rule inside a fence returns null", "```\n‸code\n```", null, Rule());
        Add(cases, "rule on a code line returns null", "```\n‸---\n```", null, Rule());
        Add(cases, "rule on a fence line returns null", "‸```\ntext\n```", null, Rule());
        Add(cases, "rule right after a closing fence is written", "```\ncode\n```\n‸below\ntail",
            "```\ncode\n```\nbelow\n\n---\n‸\ntail", Rule());

        // InsertCodeBlock.
        Add(cases, "code block wraps selection", "«a\nb»", "```\n«a\nb»\n```", CodeBlock(null));
        Add(cases, "code block language", "«a»", "```csharp\n«a»\n```", CodeBlock("csharp"));
        Add(cases, "code block empty selection", "‸", "```\n‸\n```", CodeBlock(null));
        Add(cases, "code block empty selection after text", "abc‸", "abc\n```\n‸\n```", CodeBlock(null));
        Add(cases, "code block CRLF", "«a\r\nb»", "```\r\n«a\r\nb»\r\n```", CodeBlock(null));
        Add(cases, "code block before following text", "«a»\nb", "```\n«a»\n```\nb", CodeBlock(null));
        Add(cases, "code block inside fence removes the fences", "```\n«x»\n```", "«x»", CodeBlock(null));

        AddHtmlInlineCases(cases);

        // InsertLink.
        Add(cases, "link selection", "«text»", "<ins>[«text»](https://e)</ins>", Link("https://e"));
        Add(cases, "link empty selection shows the address and keeps the caret after it", "a ‸b",
            "a <ins>[https://e.test/x](https://e.test/x)</ins>‸b", Link("https://e.test/x"));
        Add(cases, "link empty selection without a scheme", "‸", "<ins>[u](u)</ins>‸", Link("u"));
        Add(cases, "link empty selection with a space escapes the target", "‸", "<ins>[a b](a%20b)</ins>‸", Link("a b"));
        Add(cases, "link empty selection preserves parentheses in the label only", "‸", "<ins>[https://e.test/(a)](https://e.test/%28a%29)</ins>‸", Link("https://e.test/(a)"));
        Add(cases, "link escapes url", "«x»", "<ins>[«x»](a%20b%29c)</ins>", Link("a b)c"));
        Add(cases, "R2-10 inserted bare destination encodes an unmatched angle and tab", "«x»",
            "<ins>[«x»](https://e.test/?q=%3C1%09a)</ins>", Link("https://e.test/?q=<1\ta"));
        Add(cases, "R2-10 insertion at a caret leaves label and target on one line", "‸",
            "<ins>[a%0D%0Ab](a%0D%0Ab)</ins>‸", Link("a\r\nb"));
        Add(cases, "R3-08 inserted drive path is recognized when the same link is edited again", "«folder» (note)",
            "<ins>[«folder»](C:%5Cdocs%5C)</ins> (note)", Link(@"C:\docs\"), 2);
        Add(cases, "R3-08 inserted address at caret escapes the target separately from the label", "‸",
            @"<ins>[C:\docs\\](C:%5Cdocs%5C)</ins>‸", Link(@"C:\docs\"));
        Add(cases, "R3-08 edited UNC destination closes before following text and is re-editable", "[a‸bc](old) (note)",
            "[a‸bc](%5C%5Cserver%5Cshare%5C) (note)", Link(@"\\server\share\"), 2);
        Add(cases, "link multi-line selection becomes one link per line", "«a\nb»", "«<ins>[a](u)</ins>\n<ins>[b](u)</ins>»", Link("u"));
        Add(cases, "link CRLF document", "«a»\r\nb", "<ins>[«a»](u)</ins>\r\nb", Link("u"));
        Add(cases, "link inside ins does not add another underline", "<ins>«text»</ins>", "<ins>[«text»](u)</ins>", Link("u"));
        Add(cases, "link inside u does not add another underline", "<U>«text»</U>", "<U>[«text»](u)</U>", Link("u"));
        Add(cases, "link at a caret inside u does not add another underline", "<u>a‸</u>", "<u>a[u](u)‸</u>", Link("u"));
        Add(cases, "link outside a completed ins adds its own underline", "<ins>x</ins>‸", "<ins>x</ins><ins>[u](u)</ins>‸", Link("u"));
        Add(cases, "link after bang does not form an image opener", "x!‸", "x!<ins>[https://e.test](https://e.test)</ins>‸", Link("https://e.test"));
        Add(cases, "R2-07 selected link after bang inside ins", "<ins>!«text»</ins>", "<ins>\\![«text»](u)</ins>", Link("u"));
        Add(cases, "new link underline cannot be escaped by the path separator",
            @"C:\«docs»", @"C:\\<ins>[«docs»](u)</ins>", Link("u"));
        Add(cases, "R2-07 address link after bang at caret inside u", "<u>!‸</u>",
            "<u>\\![https://e.test](https://e.test)‸</u>", Link("https://e.test"));
        Add(cases, "R2-07 already escaped bang stays escaped once", "<ins>\\!«text»</ins>",
            "<ins>\\![«text»](u)</ins>", Link("u"));
        Add(cases, "R2-07 editing destination next to escaped bang does not rewrite it", "<ins>\\![a‸bc](u)</ins>",
            "<ins>\\![a‸bc](new)</ins>", Link("new"));
        Add(cases, "link beside hand-written link leaves its source alone", "[a](b) ‸", "[a](b) <ins>[u](u)</ins>‸", Link("u"));
        Add(cases, "link edits destination from partial label selection", "[a«b»c](u)", "[a«b»c](new%20url)", Link("new url"));
        Add(cases, "link edits destination from full label selection", "[«abc»](u)", "[«abc»](new)", Link("new"));
        Add(cases, "link edits destination from caret in underlined label", "<ins>[a‸bc](u)</ins>", "<ins>[a‸bc](new)</ins>", Link("new"));
        Add(cases, "link edits whole selected link without changing underline or title", "«<ins>[abc](<old url> \"keep ) me\")</ins>»", "«<ins>[abc](<new> \"keep ) me\")</ins>»", Link("new"));
        Add(cases, "R2-10 edit writes one bare destination and preserves the title", "[a‸bc](old \"keep\")",
            "[a‸bc](x%3Cy%3E%09z%0Ad \"keep\")", Link("x<y>\tz\nd"));
        Add(cases, "R2-10 edit keeps angle delimiters and escapes the destination inside them", "[a‸bc](<old> \"keep\")",
            "[a‸bc](<x%3Cy%3E%09z> \"keep\")", Link("x<y>\tz"));
        Add(cases, "link edit replaces an address with a space", "[a‸bc](old doc.md)", "[a‸bc](new.md)", Link("new.md"));
        Add(cases, "link edits single overlapping link without nesting selected prose", "pre «text [a»bc](u)", "pre «text [a»bc](new)", Link("new"));
        Add(cases, "link replaces only the selected reference occurrence", "[a‸bc][id] [other][id]\n\n[id]: old", "[a‸bc](new) [other][id]\n\n[id]: old", Link("new"));
        Add(cases, "R19-01 link next to undefined tag edits only its destination", "[TODO][See ‸docs](https://old.com)",
            "[TODO][See ‸docs](https://new.com)", Link("https://new.com"));
        Add(cases, "R19-01 link insertion preserves adjacent undefined tags", "[2026-12-06][«Meeting»] Notes",
            "[2026-12-06][<ins>[«Meeting»](https://example.com)</ins>] Notes", Link("https://example.com"));
        Add(cases, "link declines ambiguous selection across two links", "«[a](u) [b](v)»", null, Link("new"));
        Add(cases, "link edits a cell destination without adding a pipe", "| h |\n|---|\n| [a‸bc](u) |", "| h |\n|---|\n| [a‸bc](x%7Cy) |", Link("x|y"));
        Add(cases, "link crossing an underline boundary does not break the tag", "<ins>a«b</ins> c»", null, Link("u"));
        Add(cases, "link inside fence returns null", "```\n«text»\n```", null, Link("u"));
        Add(cases, "link on opening fence line returns null", "‸```\ntext\n```", null, Link("u"));
        Add(cases, "link selection ending at fence line returns null", "```\n«text\n»```", null, Link("u"));
        // A label's own brackets end it early and a trailing backslash escapes its closing "]", so
        // the selected text is escaped instead of dropped (bughunt2 insert 8; the live parser
        // reads "\x" as x and skips escaped brackets in a label).
        Add(cases, "link escapes a closing bracket in the label", "«a]b»", "<ins>[«a\\]b»](u)</ins>", Link("u"));
        Add(cases, "link escapes an opening bracket in the label", "«a[b»", "<ins>[«a\\[b»](u)</ins>", Link("u"));
        Add(cases, "link escapes a trailing backslash in the label", "«a\\»", "<ins>[«a\\\\»](u)</ins>", Link("u"));
        Add(cases, "link escapes brackets per line", "«a]b\nc[d»", "«<ins>[a\\]b](u)</ins>\n<ins>[c\\[d](u)</ins>»", Link("u"));

        // InsertImage.
        Add(cases, "image", "‸", "![그림](img.png)‸", Image("img.png", "그림"));
        Add(cases, "image path with spaces", "x‸", "x![alt](<a b.png>)‸", Image("a b.png", "alt"));
        Add(cases, "image empty alt", "‸", "![](p.png)‸", Image("p.png", ""));
        Add(cases, "image CRLF document", "x‸\r\ny", "x![alt](p.png)‸\r\ny", Image("p.png", "alt"));

        // Image files dropped on the source take the image button's three guards too, and one
        // image per source line must not split a table row (bughunt2 insert 9).
        string[] twoRefs = new string[] { "a.png", "b.png" };
        string[] twoAlts = new string[] { "a", "b" };
        // 11-05 user decision: a caret in a closed fenced block puts the pictures on new lines right
        // under the closing fence (one command, one undo step); a block open to the end still declines.
        Add(cases, "images inside a fence go below the block", "```\n‸\n```", "```\n\n```\n![a](a.png)\n![b](b.png)‸", Images(twoRefs, twoAlts));
        Add(cases, "images on a fence line go below the block", "‸```\ntext\n```\nnext", "```\ntext\n```\n![a](a.png)\n![b](b.png)‸\nnext", Images(twoRefs, twoAlts));
        Add(cases, "images in an unclosed fence return null", "```\nte‸xt", null, Images(twoRefs, twoAlts));
        Add(cases, "images below a formula ending the document", "$$\nx+1\n$$‸", "$$\nx+1\n$$\n![a](a.png)\n![b](b.png)‸", Images(twoRefs, twoAlts));
        Add(cases, "images inside a formula go below it", "$$\nx‸+1\n$$\nnext", "$$\nx+1\n$$\n![a](a.png)\n![b](b.png)‸\nnext", Images(twoRefs, twoAlts));
        Add(cases, "images on a formula opener go below it in CRLF", "a\r\n\r\n‸$$\r\nx\r\n$$\r\nz", "a\r\n\r\n$$\r\nx\r\n$$\r\n![a](a.png)\r\n![b](b.png)‸\r\nz", Images(twoRefs, twoAlts));
        Add(cases, "images below a one-line formula", "$$x$$‸", "$$x$$\n![a](a.png)\n![b](b.png)‸", Images(twoRefs, twoAlts));
        Add(cases, "images below a one-line formula use the chosen line break", "$$x$$‸", "$$x$$\r\n![a](a.png)\r\n![b](b.png)‸",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.InsertImages(document, start, twoRefs, twoAlts, "\r\n"); });
        Add(cases, "images below a formula keep a rule below", "$$\nx\n$$‸\n---", "$$\nx\n$$\n![a](a.png)\n![b](b.png)‸\n***", Images(twoRefs, twoAlts));
        Add(cases, "images after an unclosed formula stay in the text", "$$\nx‸", "$$\nx![a](a.png)\n![b](b.png)‸", Images(twoRefs, twoAlts));
        Add(cases, "images inside inline code return null", "`ab‸cd`", null, Images(twoRefs, twoAlts));
        Add(cases, "images on a rule return null", "‸---", null, Images(twoRefs, twoAlts));
        // The delimiter row must match the header's cell count to be table structure (TableLineKind's
        // two-line rule); a short "|---|" row under a two-cell header is only a pipe paragraph.
        Add(cases, "images on a delimiter row return null", "| a | b |\n«|---|---|»", null, Images(twoRefs, twoAlts));
        // The whole document is compared: the header and delimiter rows stay above the row (11-01:
        // the old literal had dropped them, so the case could never pass).
        Add(cases, "several images in a table row stay in one cell", "| a |\n|---|\n| ‸x |", "| a |\n|---|\n| ![a](a.png) ![b](b.png)‸x |", Images(twoRefs, twoAlts));
        Add(cases, "one image in a table cell is inserted", "| a |\n|---|\n| ‸x |",
            "| a |\n|---|\n| ![p](p.png)‸x |", Images(new string[] { "p.png" }, new string[] { "p" }));
        Add(cases, "images below a paragraph land one per line", "ab‸",
            "ab![a](a.png)\n![b](b.png)‸", Images(twoRefs, twoAlts));

        // InsertTable.
        Add(cases, "table one body row", "‸", "| «제목1» | 제목2 |\n|---|---|\n|  |  |", Table(1, 2));
        Add(cases, "table zero body rows", "‸", "| «제목1» | 제목2 | 제목3 |\n|---|---|---|", Table(0, 3));
        Add(cases, "table CRLF after content", "abc‸\r\ndef",
            "abc\r\n| «제목1» | 제목2 |\r\n|---|---|\r\n|  |  |\r\ndef", Table(1, 2));
        Add(cases, "table rejects zero columns", "‸", null, Table(1, 0));
        // A grid written straight above another table joins it: the old header and its delimiter
        // row read as rows of the new grid, so one blank line keeps the two tables apart
        // (bughunt2 insert 5).
        Add(cases, "table above an existing table keeps a blank line", "para‸\n| a | b |\n|---|---|\n| 1 | 2 |",
            "para\n| «제목1» | 제목2 |\n|---|---|\n|  |  |\n\n| a | b |\n|---|---|\n| 1 | 2 |", Table(1, 2));
        Add(cases, "table above a pipe paragraph keeps a blank line", "para‸\nsee a | b",
            "para\n| «제목1» | 제목2 |\n|---|---|\n|  |  |\n\nsee a | b", Table(1, 2));
        // Fenced code is literal text: the grid would draw as code, so the button declines the
        // same way the other block commands do (bughunt2 insert 6).
        Add(cases, "table inside a fence returns null", "```\n‸code\n```", null, Table(1, 2));
        Add(cases, "table on a fence line returns null", "‸```\ntext\n```", null, Table(1, 2));
        Add(cases, "R6-06 removing a missing column leaves the short row unchanged",
            "| a | b | ‸c |\n|---|---|---|\n| 1 | 2 |", "| a | ‸b |\n|---|---|\n| 1 | 2 |",
            delegate(TextDocument document, int start, int length) { return MarkdownTableCommands.RemoveColumn(document, start); });
        Add(cases, "Removing the only column ignores blank overflow cells",
            "| ‸a |\n|---|\n| b | |", "‸",
            delegate(TextDocument document, int start, int length) { return MarkdownTableCommands.RemoveColumn(document, start); });
        Add(cases, "R6-06 adding after a missing column fills the gap without shifting existing cells",
            "| a | b | ‸c |\n|---|---|---|\n| 1 | 2 |\n3 | 4", "| a | b | c | ‸  |\n|---|---|---| --- |\n| 1 | 2 |   |   |\n3 | 4|   |   |",
            delegate(TextDocument document, int start, int length) { return MarkdownTableCommands.AddColumnRight(document, start); });
        Add(cases, "R6-10 adding below the header keeps the list indent and column",
            "- item\r\n  | a | ‸b |\r\n  | --- | --- |\r\n  | 1 | 2 |",
            "- item\r\n  | a | b |\r\n  | --- | --- |\r\n  |  | ‸ |\r\n  | 1 | 2 |",
            delegate(TextDocument document, int start, int length) { return MarkdownTableCommands.AddRowBelow(document, start); });
        Add(cases, "R6-10 tab appends an indented row and enters its first cell",
            "- item\n  | a | b |\n  | --- | --- |\n  | 1 | ‸2 |",
            "- item\n  | a | b |\n  | --- | --- |\n  | 1 | 2 |\n  | ‸ |  |",
            delegate(TextDocument document, int start, int length) { return MarkdownStructuralInput.Tab(document, start, length, false); });

        Add(cases, "R6-20 table indent follows a one-digit ordered marker",
            "1. item\n| ‸a |\n|---|", "1. item\n   | ‸a |\n   |---|", MarkdownTableCommands.IndentTable);
        Add(cases, "R6-20 table indent follows a two-digit ordered marker",
            "10. item\n| a |\n|---|\n| ‸b |", "10. item\n    | a |\n    |---|\n    | ‸b |", MarkdownTableCommands.IndentTable);
        Add(cases, "R6-20 table already at ordered content column cannot indent again",
            "10. item\n    | ‸a |\n    |---|", null, MarkdownTableCommands.IndentTable);
        Add(cases, "R6-20 nested table outdents to the ordered parent's content column",
            "10. parent\n    - child\n      | ‸a |\n      |---|", "10. parent\n    - child\n    | ‸a |\n    |---|", MarkdownTableCommands.OutdentTable);
        Add(cases, "R6-20 top-level ordered table outdents with its blank continuation",
            "10. item\n    | ‸a |\n    |---|\n    \nnext", "10. item\n| ‸a |\n|---|\n\nnext", MarkdownTableCommands.OutdentTable);

        // SetSpanColor.
        Add(cases, "span wraps selection", "«text»", "<span style=\"color:#FF0000\">«text»</span>", Span("#FF0000"));
        Add(cases, "crossing style replacement protects a link after a stripped span",
            "<ins>ab«c</ins> <span style='color:red'>!</span>[Docs](u)»",
            "<ins>ab</ins><span style=\"color:#FF0000\">«<ins>c</ins> \\![Docs](u)»</span>", Span("#FF0000"));
        Add(cases, "S11-01 color across underline closing edge preserves unselected underline",
            "<ins>밑«줄</ins> 뒤»", "<ins>밑</ins><span style=\"color:#FF0000\">«<ins>줄</ins> 뒤»</span>", Span("#FF0000"));
        Add(cases, "S11-01 size across legacy underline opening edge preserves unselected underline",
            "«앞 <u>밑»줄</u>", "<span style=\"font-size:24px\">«앞 <u>밑</u>»</span><u>줄</u>", SpanSize(24));
        Add(cases, "S11-01 color across an adjacent emphasis and underline edge",
            "**<ins>밑«줄</ins>** 뒤»", "**<ins>밑</ins>**<span style=\"color:#FF0000\">«**<ins>줄</ins>** 뒤»</span>", Span("#FF0000"));
        Add(cases, "S11-01 color starts inside a bold closing delimiter",
            "**ab*«* after»", "**ab**<span style=\"color:#FF0000\">« after»</span>", Span("#FF0000"));
        Add(cases, "S12-02 color stops within underline",
            "«red <ins>blue» green</ins> end", "<span style=\"color:#FF0000\">«red <ins>blue</ins>»</span><ins> green</ins> end", Span("#FF0000"));
        Add(cases, "S12-02 size preserves flanking at a bold split",
            "«red **blue» green** end", "<span style=\"font-size:24px\">«red **blue**»</span> **green** end", SpanSize(24));
        Add(cases, "S12-02 selected whitespace stays selected but outside the bold closer",
            "«red **blue »green** end", "<span style=\"color:#FF0000\">«red **blue** »</span>**green** end", Span("#FF0000"));
        Add(cases, "S11-01 color wholly inside underline leaves the unselected text alone",
            "<ins>밑«줄»</ins>", "<ins>밑<span style=\"color:#FF0000\">«줄»</span></ins>", Span("#FF0000"));
        Add(cases, "span replaces color from outside", "<span style=\"color:#FF0000\">«text»</span>",
            "<span style=\"color:#00FF00\">«text»</span>", Span("#00FF00"));
        Add(cases, "span replaces color from inside", "«<span style=\"color:#FF0000\">text</span>»",
            "«<span style=\"color:#0000FF\">text</span>»", Span("#0000FF"));
        Add(cases, "span removes from outside", "<span style=\"color:#FF0000\">«text»</span>", "«text»", Span(null));
        Add(cases, "span removes from inside", "«<span style=\"color:#FF0000\">text</span>»", "«text»", Span(null));
        Add(cases, "R10-16 partial color clear splits both sides", "<span style='color:red'>ab«cd»ef</span>",
            "<span style='color:red'>ab</span>«cd»<span style='color:red'>ef</span>", Span(null));
        Add(cases, "R10-16 partial size clear preserves other properties and attributes", "<span class='x' style='color:red;font-size:20px'>a«b»c</span>",
            "<span class='x' style='color:red;font-size:20px'>a</span><span class='x' style='color:red'>«b»</span><span class='x' style='color:red;font-size:20px'>c</span>", SpanSize(0));
        Add(cases, "R10-16 partial color clear with a whole enclosed span", "<span style='color:red'>a«x <span style='color:blue'>y</span> z»b</span>",
            "<span style='color:red'>a</span>«x y z»<span style='color:red'>b</span>", Span(null));
        Add(cases, "R6-03 clearing sibling spans never pairs their outside tags",
            "«<span style=\"color:#FF0000\">red</span> and <span style=\"color:#0000FF\">blue</span>»", "«red and blue»", Span(null));
        Add(cases, "R9-05 color clear spans plain text and one colored span",
            "«hello <span style=\"color:#E03131\">world</span>»", "«hello world»", Span(null));
        Add(cases, "S10-09 color clear single quoted enclosed span",
            "«before <span style='color:red'>red</span> after»", "«before red after»", Span(null));
        Add(cases, "S10-09 color clear keeps preceding attribute",
            "«<span class=\"x\" style=\"color:red\">a</span>»", "«<span class=\"x\">a</span>»", Span(null));
        Add(cases, "S10-09 color clear keeps following attribute",
            "<span style='color:red' id='x'>«a»</span>", "<span id='x'>«a»</span>", Span(null));
        Add(cases, "S10-09 color clear keeps size",
            "«<span style=\"color:red; font-size:20px\">a</span>»", "«<span style=\"font-size:20px\">a</span>»", Span(null));
        Add(cases, "S10-09 color clear preserves semicolons inside other values",
            "«<span style='color:red;background:url(data:x;y)'>a</span>»",
            "«<span style='background:url(data:x;y)'>a</span>»", Span(null));
        Add(cases, "S10-09 size reset keeps attribute and color",
            "«before <span class='x' style='font-size:20px;color:red'>a</span> after»",
            "«before <span class='x' style='color:red'>a</span> after»", SpanSize(0));
        Add(cases, "S10-09 clear nested spans with attributes",
            "«<span class='x' style='color:red'>a <span style='color:blue' id='y'>b</span></span>»",
            "«<span class='x'>a <span id='y'>b</span></span>»", Span(null));
        Add(cases, "S10-09 clear unquoted style",
            "«before <SPAN data-x='z' STYLE=color:red>a</SPAN> after»",
            "«before <SPAN data-x='z'>a</SPAN> after»", Span(null));
        Add(cases, "S10-09 set color keeps other attributes",
            "<span class='x' style='color:red'>«a»</span>", "<span class='x' style='color:#00FF00'>«a»</span>", Span("#00FF00"));
        Add(cases, "S10-09 caret at single quoted color closing edge",
            "<span class='x' style='color:red'>a‸</span>", "<span class='x' style='color:red'>a</span>‸", Span(null));
        Add(cases, "R9-05 color clear preserves outer size and removes nested color",
            "«<span style=\"font-size:24px\">a <span style=\"color:#E03131\">b</span></span>»",
            "«<span style=\"font-size:24px\">a b</span>»", Span(null));
        Add(cases, "R9-05 color clear unwraps both nested colors",
            "«<span style=\"color:#E03131\">a <span style=\"color:#2F9E44\">b</span></span>»",
            "«a b»", Span(null));
        Add(cases, "R9-05 color clear keeps other properties in nested spans",
            "«before <span style=\"color:#E03131;font-size:24px\">a <span style=\"color:#2F9E44;background:#EEE\">b</span></span> after»",
            "«before <span style=\"font-size:24px\">a <span style=\"background:#EEE\">b</span></span> after»", Span(null));
        Add(cases, "R9-05 color clear nested spans with content selected",
            "<span style=\"font-size:24px\">«a <span style=\"color:#E03131\">b</span>»</span>",
            "<span style=\"font-size:24px\">«a b»</span>", Span(null));
        Add(cases, "R7-02 restyling across whole spans removes only the replaced property",
            "«before <span style=\"color:#FF0000;font-size:12px\">red</span> and <span style=\"color:#0000FF\">blue</span> after»",
            "<span style=\"color:#00FF00\">«before <span style=\"font-size:12px\">red</span> and blue after»</span>", Span("#00FF00"));
        Add(cases, "R6-03 restyling across sibling content wraps both spans",
            "<span style=\"color:#FF0000\">«red</span> and <span style=\"color:#0000FF\">blue»</span>",
            "<span style=\"font-size:24px\">«<span style=\"color:#FF0000\">red</span> and <span style=\"color:#0000FF\">blue</span>»</span>", SpanSize(24));
        Add(cases, "R6-17 emphasis after a balanced link ignores the target tail",
            "[x](a(b)*tail) *«word»*", "[x](a(b)*tail) <span style=\"color:#FF0000\">«*word*»</span>", Span("#FF0000"));
        Add(cases, "whole underline content wraps the pair outside",
            "<ins>«word»</ins>", "<span style=\"color:#FF0000\">«<ins>word</ins>»</span>", Span("#FF0000"));
        Add(cases, "whole nested pair content wraps both pairs outside",
            "<ins>*«word»*</ins>", "<span style=\"font-size:24px\">«<ins>*word*</ins>»</span>", SpanSize(24));
        Add(cases, "partial emphasis content stays inside the pair",
            "*«wor»d*", "*<span style=\"color:#FF0000\">«wor»</span>d*", Span("#FF0000"));
        Add(cases, "partial sibling style spans split and recolor",
            "<span style='color:red'>r«ed</span> and <span style='color:blue'>bl»ue</span>",
            "<span style='color:red'>r</span><span style=\"color:#FF0000\">«ed and bl»</span><span style='color:blue'>ue</span>", Span("#FF0000"));
        Add(cases, "span null without span returns null", "«text»", null, Span(null));
        AddArm(cases, "span empty selection arms the style", "‸", "<span style=\"color:#FF0000\">", "</span>", Span("#FF0000"));
        AddArm(cases, "span empty selection wraps the first input", "‸", "<span style=\"color:#FF0000\">", "</span>", "한", "<span style=\"color:#FF0000\">한‸</span>", Span("#FF0000"));
        AddArm(cases, "span color caret at word end arms the style", "가나다‸", "<span style=\"color:#FF0000\">", "</span>", Span("#FF0000"));
        AddArm(cases, "span color caret at word end wraps the first input", "가나다‸", "<span style=\"color:#FF0000\">", "</span>", "한", "가나다<span style=\"color:#FF0000\">한‸</span>", Span("#FF0000"));
        AddArm(cases, "span color caret after space arms the style", "가나다 ‸", "<span style=\"color:#FF0000\">", "</span>", Span("#FF0000"));
        Add(cases, "span color caret inside word keeps caret collapsed", "가‸나다", "<span style=\"color:#FF0000\">가‸나다</span>", Span("#FF0000"));
        Add(cases, "span color caret inside color span replaces color", "<span style=\"color:#FF0000\">가‸나</span>", "<span style=\"color:#00FF00\">가‸나</span>", Span("#00FF00"));
        Add(cases, "span color caret inside word removes span", "<span style=\"color:#FF0000\">가‸나</span>", "가‸나", Span(null));
        Add(cases, "span color null caret before color close steps out", "<span style=\"color:#FF0000\">가나‸</span>", "<span style=\"color:#FF0000\">가나</span>‸", Span(null));
        Add(cases, "span color null caret before size close returns null", "<span style=\"font-size:24px\">가나‸</span>", null, Span(null));
        Add(cases, "span color null at plain caret returns null", "가나다‸", null, Span(null));
        Add(cases, "span same color returns null", "<span style=\"color:#FF0000\">«text»</span>", null, Span("#FF0000"));
        Add(cases, "span partial selection nests", "<span style=\"color:#FF0000\">«te»xt</span>",
            "<span style=\"color:#FF0000\"><span style=\"color:#00FF00\">«te»</span>xt</span>", Span("#00FF00"));
        Add(cases, "span adds missing hash", "«x»", "<span style=\"color:#FF0000\">«x»</span>", Span("FF0000"));
        Add(cases, "span CRLF document", "«a»\r\nb", "<span style=\"color:#FF0000\">«a»</span>\r\nb", Span("#FF0000"));
        Add(cases, "span inside fence returns null", "```\n«x»\n```", null, Span("#FF0000"));

        // SetSpanSize and combined color/font-size spans.
        Add(cases, "span size wraps selection", "«text»", "<span style=\"font-size:24px\">«text»</span>", SpanSize(24));
        Add(cases, "span size replaces from outside", "<span style=\"font-size:12px\">«text»</span>",
            "<span style=\"font-size:24px\">«text»</span>", SpanSize(24));
        Add(cases, "span size replaces from inside", "«<span style=\"font-size:12px\">text</span>»",
            "«<span style=\"font-size:24px\">text</span>»", SpanSize(24));
        Add(cases, "span size removes and unwraps", "<span style=\"font-size:24px\">«text»</span>",
            "«text»", SpanSize(0));
        Add(cases, "span size removes from inside and unwraps", "«<span style=\"font-size:24px\">text</span>»",
            "«text»", SpanSize(0));
        Add(cases, "R9-05 size reset spans plain text and one sized span",
            "«hello <span style=\"font-size:24px\">world</span>»", "«hello world»", SpanSize(0));
        Add(cases, "R9-05 size reset across sibling spans",
            "«<span style=\"font-size:24px\">a</span> <span style=\"font-size:32px\">b</span>»", "«a b»", SpanSize(0));
        Add(cases, "R9-05 size reset preserves outer color and removes nested size",
            "«<span style=\"color:#E03131\">a <span style=\"font-size:24px\">b</span></span>»",
            "«<span style=\"color:#E03131\">a b</span>»", SpanSize(0));
        Add(cases, "R9-05 size reset unwraps both nested sizes",
            "«<span style=\"font-size:24px\">a <span style=\"font-size:32px\">b</span></span>»",
            "«a b»", SpanSize(0));
        Add(cases, "R9-05 size reset keeps other properties in nested spans",
            "«before <span style=\"color:#E03131;font-size:24px\">a <span style=\"font-size:32px;background:#EEE\">b</span></span> after»",
            "«before <span style=\"color:#E03131\">a <span style=\"background:#EEE\">b</span></span> after»", SpanSize(0));
        Add(cases, "R9-05 size reset nested spans with content selected",
            "<span style=\"color:#E03131\">«a <span style=\"font-size:24px\">b</span>»</span>",
            "<span style=\"color:#E03131\">«a b»</span>", SpanSize(0));
        Add(cases, "span size adds to color span", "<span style=\"color:#FF0000\">«text»</span>",
            "<span style=\"color:#FF0000;font-size:24px\">«text»</span>", SpanSize(24));
        Add(cases, "span color adds to size span", "<span style=\"font-size:24px\">«text»</span>",
            "<span style=\"color:#FF0000;font-size:24px\">«text»</span>", Span("#FF0000"));
        Add(cases, "span color replaces on combined span", "<span style=\"color:#FF0000;font-size:24px\">«text»</span>",
            "<span style=\"color:#00FF00;font-size:24px\">«text»</span>", Span("#00FF00"));
        Add(cases, "span color removes and keeps size", "<span style=\"color:#FF0000;font-size:24px\">«text»</span>",
            "<span style=\"font-size:24px\">«text»</span>", Span(null));
        Add(cases, "span size removes and keeps color", "<span style=\"color:#FF0000;font-size:24px\">«text»</span>",
            "<span style=\"color:#FF0000\">«text»</span>", SpanSize(0));
        Add(cases, "span color after size property", "<span style=\"font-size:24px;color:#FF0000\">«text»</span>",
            "<span style=\"color:#00FF00;font-size:24px\">«text»</span>", Span("#00FF00"));
        Add(cases, "span size keeps other properties", "<span style=\"background:#EEE\">«text»</span>",
            "<span style=\"font-size:24px;background:#EEE\">«text»</span>", SpanSize(24));
        Add(cases, "span color null on size span returns null", "<span style=\"font-size:24px\">«text»</span>",
            null, Span(null));
        Add(cases, "span size same value returns null", "<span style=\"font-size:24px\">«text»</span>",
            null, SpanSize(24));
        Add(cases, "span size zero without size span returns null", "<span style=\"color:#FF0000\">«text»</span>",
            null, SpanSize(0));
        Add(cases, "span size empty selection returns null", "‸", null, SpanSize(24));
        AddArm(cases, "size typing caret arms the style", "‸", "<span style=\"font-size:24px\">", "</span>", TypingSize(24));
        AddArm(cases, "size typing caret wraps the first input", "‸", "<span style=\"font-size:24px\">", "</span>", "한", "<span style=\"font-size:24px\">한‸</span>", TypingSize(24));
        AddArm(cases, "size typing at word end wraps the first input", "가나다‸", "<span style=\"font-size:24px\">", "</span>", "한", "가나다<span style=\"font-size:24px\">한‸</span>", TypingSize(24));
        Add(cases, "span size negative returns null", "«text»", null, SpanSize(-1));
        Add(cases, "span size inside fence returns null", "```\n«x»\n```", null, SpanSize(24));

        // Regression: a TXT paragraph with several logical lines.
        Add(cases, "regression heading touches selected line only", "para one\n«para two»\npara three",
            "para one\n# «para two»\npara three", Heading(1));
        Add(cases, "regression list touches selected line only", "para one\n«para two»\npara three",
            "para one\n- «para two»\npara three", ListAs(ListKind.Bullet));
        Add(cases, "regression bold touches selected line only", "para one\n«para two»\npara three",
            "para one\n**«para two»**\npara three", Inline("**"));
        Add(cases, "regression quote first two lines only", "«para one\npara two\n»para three",
            "> «para one\n> para two\n»para three", QuoteCommand());
        Add(cases, "regression bullet excludes next line at column zero", "«aa\nbb\n»cc",
            "- «aa\n- bb\n»cc", ListAs(ListKind.Bullet));

        // Fenced code inside a selection keeps its text and the block command still applies to
        // the selection's other lines, instead of refusing the whole selection (bughunt2 insert 13).
        Add(cases, "heading applies around a fence", "«para\n```\ncode\n```\nafter»",
            "# «para\n```\ncode\n```\n# after»", Heading(1));
        Add(cases, "heading applies after a selection that starts in a fence", "```\n«code\n```\npara»",
            "```\n«code\n```\n# para»", Heading(1));
        Add(cases, "list applies around a fence", "«para\n```\ncode\n```\nafter»",
            "- «para\n```\ncode\n```\n- after»", ListAs(ListKind.Bullet));
        Add(cases, "quote applies around a fence", "«para\n```\ncode\n```\nafter»",
            "> «para\n```\ncode\n```\n> after»", QuoteCommand());
        Add(cases, "heading on a fence line still returns null", "«```»\ntext\n```", null, Heading(1));

        // Inline commands on structure (bughunt 2): table rows are edited inside their cells,
        // the delimiter row / setext underline / rule are skipped, and the pipes stay put.
        Add(cases, "bold on table cells keeps pipes and skips delimiter",
            "«| a | b |\n|---|---|\n| c | d |»",
            "| **«a** | **b** |\n|---|---|\n| **c** | **d»** |", Inline("**"));
        Add(cases, "bold skips a setext underline", "«title\n---\nbody»", "**«title**\n---\n**body»**", Inline("**"));
        Add(cases, "bold on a delimiter row returns null", "| a | b |\n«|---|---|»", null, Inline("**"));
        Add(cases, "bold on a rule returns null", "«---»", null, Inline("**"));
        Add(cases, "bold caret on a rule returns null", "---‸", null, Inline("**"));
        Add(cases, "span color on table cells keeps pipes",
            "«| a | b |\n|---|---|»",
            "«| <span style=\"color:#FF0000\">a</span> | <span style=\"color:#FF0000\">b</span> |\n|---|---|»", Span("#FF0000"));

        // A span closes only inside one line, so a multi-line selection is wrapped per line
        // (one command, one undo step).
        Add(cases, "span color wraps each line", "«a\nb»",
            "«<span style=\"color:#FF0000\">a</span>\n<span style=\"color:#FF0000\">b</span>»", Span("#FF0000"));
        Add(cases, "span size wraps each line", "«a\nb»",
            "«<span style=\"font-size:24px\">a</span>\n<span style=\"font-size:24px\">b</span>»", SpanSize(24));

        // A link closes its label inside one line as well: one link per line body / cell.
        Add(cases, "link on table cells keeps pipes", "«| a | b |\n|---|---|»",
            "«| <ins>[a](u)</ins> | <ins>[b](u)</ins> |\n|---|---|»", Link("u"));
        Add(cases, "link escapes a pipe in the target inside a table cell", "| h |\n|---|\n| «a» |",
            "| h |\n|---|\n| <ins>[«a»](https://e.test/a%7Cb)</ins> |", Link("https://e.test/a|b"));
        Add(cases, "link escapes a pipe in the visible address inside a table cell", "| h |\n|---|\n| ‸a |",
            "| h |\n|---|\n| <ins>[https://e.test/a\\|b](https://e.test/a%7Cb)</ins>‸a |", Link("https://e.test/a|b"));

        // Inline code (bughunt 8): a marker inside the backticks stays literal, so an emphasis
        // takes the whole run and a caret or link inside one declines.
        Add(cases, "bold at inline code inner edge returns null", "`‸abcd`", null, Inline("**"));
        Add(cases, "bold inside inline code word wraps the run", "`a‸b`", "**`a‸b`**", Inline("**"));
        Add(cases, "bold around inline code widens to the run", "`«abcd»`", "**«`abcd`»**", Inline("**"));
        Add(cases, "bold on part of inline code widens to the run", "`ab«cd»`", "**«`abcd`»**", Inline("**"));
        Add(cases, "link inside inline code returns null", "`ab‸cd`", null, Link("u"));
        Add(cases, "image inside inline code returns null", "`ab‸cd`", null, Image("p.png", "a"));
        Add(cases, "image inside fence goes below the block", "```\n‸\n```", "```\n\n```\n![a](p.png)‸", Image("p.png", "a"));
        Add(cases, "image inside python fence goes below the block", "x\n```python\nab‸c\n```\ny", "x\n```python\nabc\n```\n![a](p.png)‸\ny", Image("p.png", "a"));
        Add(cases, "image on a closing fence goes below the block", "~~~~\nabc\n~~~~‸", "~~~~\nabc\n~~~~\n![a](p.png)‸", Image("p.png", "a"));
        Add(cases, "image inside fence CRLF goes below the block", "```\r\na‸\r\n```\r\nz", "```\r\na\r\n```\r\n![a](p.png)‸\r\nz", Image("p.png", "a"));
        Add(cases, "image in an unclosed fence returns null", "```\na‸\nb", null, Image("p.png", "a"));
        Add(cases, "span color at inline code inner edge returns null", "`‸ab`", null, Span("#FF0000"));
        Add(cases, "span color inside inline code wraps the run", "`a‸b`",
            "<span style=\"color:#FF0000\">`a‸b`</span>", Span("#FF0000"));

        // Toggling off at the inner edge right after the opening marker steps outside the run
        // instead of arming a second pair ("****x**abc**", bughunt 7).
        Add(cases, "bold caret right after opener steps outside", "**‸abc**", "‸**abc**", Inline("**"));
        Add(cases, "italic caret right after opener steps outside", "*‸abc*", "‸*abc*", Inline("*"));
        Add(cases, "strike caret right after opener steps outside", "~~‸abc~~", "‸~~abc~~", Inline("~~"));

        // Image labels drop brackets and line breaks: a ']' in a file name ended the alt label
        // early (bughunt 13).
        Add(cases, "image alt drops a closing bracket", "‸", "![ab](p.png)‸", Image("p.png", "a]b"));
        Add(cases, "image alt drops brackets and line breaks", "‸", "![ab](p.png)‸", Image("p.png", "[a]\r\nb"));

        // Markers followed by a tab are the same markers the screen draws (bughunt 14).
        Add(cases, "heading sees a tab after the marker", "#\t«title»", "«title»", Heading(1));
        Add(cases, "bullet sees a tab after the marker", "-\t«item»", "«item»", ListAs(ListKind.Bullet));
        Add(cases, "number sees a tab after the marker", "1.\t«a»", "«a»", ListAs(ListKind.Number));
        Add(cases, "quote sees a tab after the marker", ">\t«a»", "«a»", QuoteCommand());
        Add(cases, "task check sees a tab after the box", "- [ ]\t‸a", "- [x]\t‸a", Task());
        Add(cases, "task toggle sees a tab after the box", "- [ ]\t«a»", "«a»", ListAs(ListKind.Task));

        // The inserted placeholder text follows the UI language (bughunt 16): the host passes
        // T("제목") into the command. (A link without a selection shows its address, user 11-29.)
        Add(cases, "table header follows the UI language", "‸", "| «Title1» | Title2 |\n|---|---|", TableHead(2, "Title"));

        // Finding #1 (r8): literal "```" inside YAML front matter, <pre>, <table>, or $$ must not
        // flip fence parity for commands or pair with real fenced blocks below.
        Add(cases, "front matter literal fence does not pair with code block below",
            "---\ncode: ```\n---\n\n```js\n«x»\n```",
            "---\ncode: ```\n---\n\n«x»", CodeBlock(""));
        Add(cases, "front matter literal fence does not mark paragraph below as code",
            "---\ncode: ```\n---\n\n«paragraph»",
            "---\ncode: ```\n---\n\n# «paragraph»", Heading(1));
        Add(cases, "front matter literal fence is not removed by DeleteFenceBlock",
            "---\n``‸`\n---\n\nparagraph",
            null,
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.DeleteFenceBlock(document, start);
            });
        Add(cases, "DeleteFenceBlock returns null when detached (raw/Live)",
            "---\nx: ```\n---\n\n```\ncode\n``‸`",
            null,
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.DeleteFenceBlock(document, start);
            });
        Add(cases, "DeleteFenceBlock pairs real closer after front matter literal fence",
            "---\nx: ```\n---\n\n```\ncode\n``‸`",
            "---\nx: ```\n---\n\ncode‸",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.DeleteFenceBlock(document, start, false);
            });
        Add(cases, "pre block literal fence does not pair with code block below",
            "<pre>\n```\n</pre>\n\n```\n«x»\n```",
            "<pre>\n```\n</pre>\n\n«x»", CodeBlock(""));
        Add(cases, "pre block literal fence leaves paragraph editable for list toggle",
            "<pre>\n```\n</pre>\n\n«paragraph»",
            "<pre>\n```\n</pre>\n\n- «paragraph»", ListAs(ListKind.Bullet));
        Add(cases, "html table literal fence leaves BelowCodeBlock accurate for image drop",
            "<table>\n<tr><td>\n```\n</td></tr>\n</table>\n\n```\nco‸de\n```",
            "<table>\n<tr><td>\n```\n</td></tr>\n</table>\n\n```\ncode\n```\n![a](p.png)‸",
            Image("p.png", "a"));
        Add(cases, "display math literal fence does not pair with code block below",
            "$$\n```\n$$\n\n```\n«x»\n```",
            "$$\n```\n$$\n\n«x»", CodeBlock(""));
        Add(cases, "RemoveSelectionWithFences returns null when detached (raw/Live)",
            "<table>\n```\n</table>\n\n«```js\nbo»dy\n```",
            null,
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length);
            });
        Add(cases, "RemoveSelectionWithFences ignores literal fence inside pre block",
            "<pre>\n«```\n</pre>\n\np»aragraph",
            null,
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "RemoveSelectionWithFences pairs real fence after html table literal fence",
            "<table>\n```\n</table>\n\n«```js\nbo»dy\n```",
            "<table>\n```\n</table>\n\n‸dy",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });

        Add(cases, "inline code removal permits a non-fence backtick tail", "`` «```a`» ``", "«```a`»", Inline("`"));
        Add(cases, "link edit inserts before the separator of a title-only target", "[a‸bc]( \"keep\")", "[a‸bc](new \"keep\")", Link("new"));
        Add(cases, "one-letter scheme does not protect a false autolink", "<a:‸b>", "<a:<ins>[new](new)</ins>‸b>", Link("new"));
        Add(cases, "escaped bold opener is not removed as a pair", "\\**«x»**", "\\****«x»****", Inline("**"));
        AddArm(cases, "escaped empty bold markers are not deleted", "x \\**‸** y", "**", "**", Inline("**"));
        Add(cases, "seventh quote symbol is outside the shared prefix", ">>>>>>«> body»", ">>>>>>**«> body»**", Inline("**"));
        Add(cases, "heading in a padded quote toggles off at the shared ATX level", ">  # «title»", ">  «title»", Heading(1));
        Add(cases, "inline skips all ATX separator space", "«#   title»", "#   **«title»**", Inline("**"));
        Add(cases, "heading toggle cuts the shared closing hash range", "## «title» ###", "«title»", Heading(2));
        Add(cases, "HTML heading level edit preserves attributes and the body", "<H2 id='x'>«title»</H2>", "<H3 id='x'>«title»</H3>", Heading(3));
        Add(cases, "a heading's stars are not a thematic break", "# «***»", "«***»", Heading(1));
        Add(cases, "paste keeps the pasted list number and adds only the missing quote", "‸", "> a\n> 3. b\n> 2. c‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("> a\n3. b\nc", "> 2. ", "\n");
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 ordered paste terminates at standalone rule", "‸", "x\n- - -\ny‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n- - -\ny", "2. ", "\n", false, 2, 3);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 bullet paste terminates at spaced dash rule", "‸", "x\n- - -\ny‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n- - -\ny", "- ", "\n", false, 0, 2);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 3-space indented rule terminates ordered continuation", "‸", "x\n   - - -\ny‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n   - - -\ny", "2. ", "\n", false, 2, 3);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 4-space child-indented dash keeps list continuation", "‸", "x\n    - - -\n10. y‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n    - - -\ny", "10. ", "\n", false, 10, 4);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 last rule line with suffix stays in list", "‸", "x\n2. - - -‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n- - -", "2. ", "\n", true, 2, 3);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 quoted rule into unquoted list keeps list", "‸", "x\n2. > - - -\n3. y‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n> - - -\ny", "2. ", "\n", false, 2, 3);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 quoted ordered paste keeps quote on rule and tail", "‸", "x\n> - - -\n> y‸",
            delegate(TextDocument document, int start, int length) {
                string text = MainWindow.ContinuePastedLines("x\n- - -\ny", "> 2. ", "\n", false, 2, 5);
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        Add(cases, "fb18r9-sol2 container paste preserves rule after ordered item", "1. item‸", "1. itemx\n- - -‸",
            delegate(TextDocument document, int start, int length) {
                return MainWindow.PlanContainerPaste(document, null, start, length, "x\n- - -", "\n", false, true, false, false, false);
            });
        Add(cases, "fb18r13-sol2 indented child quote after pasted ordered item renumbers tail",
            "1. x‸\n2. tail", "1. xa\n2. b\n   > child‸\n3. tail",
            delegate(TextDocument document, int start, int length) {
                return MainWindow.PlanContainerPaste(document, null, start, length, "a\n2. b\n   > child", "\n", false, true, false, false, false);
            });
        Add(cases, "fb18r13-sol2 indented child quote after rule and pasted ordered item keeps numbering",
            "1. x‸y\n2. tail", "1. xa\n- - -\n2. b\n   > child\n3. ‸y\n4. tail",
            delegate(TextDocument document, int start, int length) {
                return MainWindow.PlanContainerPaste(document, null, start, length, "a\n- - -\n2. b\n   > child\n", "\n", false, true, false, false, false);
            });
        Add(cases, "fb18r13-sol2 quoted ordered paste preserves indented child quote and renumbers tail",
            "> 1. x‸\n> 2. tail", "> 1. xa\n> 2. b\n>    > child‸\n> 3. tail",
            delegate(TextDocument document, int start, int length) {
                return MainWindow.PlanContainerPaste(document, null, start, length, "a\n2. b\n   > child", "\n", false, true, false, false, false);
            });
        Add(cases, "fb18r13-neon2 negative childDelta rejects 4-to-3 shallow block per item",
            "1. ‸", "1. first\n    hello\n    ---\n2. second\n   world‸",
            delegate(TextDocument document, int start, int length) {
                return MainWindow.PlanContainerPaste(document, null, start, length, "10. first\n    hello\n    ---\n11. second\n    world", "\n", false, true, false, false, false);
            });
        Add(cases, "fb18r13-neon2 NumberInsertedListRun rejects 4-to-3 shallow block child shift",
            "1. a\n2. b\n‸3. c", "1. a\n2. b\n3. x\n    ---\n‸4. c",
            delegate(TextDocument document, int start, int length) {
                var result = new CommandResult { SelectionStart = start + "10. x\n    ---\n".Length };
                result.Add(start, 0, "10. x\n    ---\n");
                MarkdownStructuralInput.RenumberAfterPaste(document, result, "3. ", -1, -1, true);
                return result;
            });
        Add(cases, "fb18r13-neon2 StageChildIndents skips negative shift crossing 4-to-3 shallow block",
            "1. a‸\n10. b\n    ---\n11. c", "1. a\n2. x‸\n3. b\n    ---\n4. c",
            RawNumberedPaste("\n2. x", "1. "));
        Add(cases, "paste escapes equals after an even backslash run", "‸", @"\\\=\= ‸",
            delegate(TextDocument document, int start, int length) {
                string text = MarkdownInlineSpans.EscapeEquals(@"\\== ");
                var result = new CommandResult { SelectionStart=text.Length };
                result.Add(0, 0, text);
                return result;
            });
        AddVerbatimCases(cases);
        AddLongTableCases(cases);
        AddPasteSplitCases(cases);
        AddRound12Cases(cases);
        AddRound13Cases(cases);
        AddRound14Cases(cases);
        AddRound15Cases(cases);
        AddRound16ListPasteCases(cases);
        AddDeferredPasteCases(cases);
        AddRound24PasteCases(cases);
        AddRound24BoundaryCases(cases);
        AddRound25BoundaryCases(cases);
        AddRound25PasteCases(cases);
        AddRound26Cases(cases);
        AddRound27Cases(cases);
        AddPlannedMarkerCases(cases);
        AddArmedMarkerCases(cases);
        AddStructuralLineCases(cases);
        AddListDependentCases(cases);
        Add(cases, "S19-01 edits the following inline link, not its brackets",
            "[NEW][D‸ocs](https://old.example)\n\n[Docs]: https://ref.example",
            "[NEW][D‸ocs](https://new.example)\n\n[Docs]: https://ref.example",
            Link("https://new.example"));
        Add(cases, "R20-04 edits only this shortcut occurrence",
            "[gu‸ide] [guide]\n\n[guide]: https://old.example",
            "[gu‸ide](https://new.example) [guide]\n\n[guide]: https://old.example",
            Link("https://new.example"));
        Add(cases, "S18-03 removes strong", "<strong>«Word»</strong>", "«Word»", Inline("**"));
        Add(cases, "S18-03 splits em", "<em>first «second»</em>", "<em>first</em> «second»", Inline("*"));
        Add(cases, "R22-13 rejects partial math link", "Formula $«a» + b$ here", null, Link("https://example.com"));
        Add(cases, "R22-13 rejects whole math link", "Formula «$a + b$» here", null, Link("https://example.com"));
        AddRound24CopyClassCases(cases);
        Add(cases, "S21-01 date from the middle of a sentence is not a copied list",
            "Date: «2026. 12. 6.» today", null, CopiedListFlag(true, false, "2026. 12. 6."));
        Add(cases, "S21-01 list copied from its line start includes the marker",
            "intro\n\n«1. apples\n2. pears»", null, CopiedListFlag(false, true, "1. apples\n2. pears"));
        Add(cases, "S21-01 hidden prefix includes a quoted list marker",
            "> 1. «apples»", null, CopiedListFlag(true, true, "> 1. apples"));
        Add(cases, "S21-01 unextended selection at content start omits the marker",
            "1. «apples»", null, CopiedListFlag(false, false, "apples"));
        Add(cases, "S21-01 list-body fragment that resembles a list is not flagged",
            "1. Date: «2026. 12. 6.»", null, CopiedListFlag(true, false, "2026. 12. 6."));
        Add(cases, "S21-01 partial marker is not flagged",
            "«2026.» 12. 6.", null, CopiedListFlag(true, false, "2026."));
        return cases;
    }

    static Func<TextDocument, int, int, CommandResult> StyleCommand(string open) {
        return open == "<ins>" ? Underline() : open[0] == '<' ? Span("#FF0000") : Inline(open);
    }

    static Func<TextDocument, int, int, CommandResult> ArmedTyping(string marker, string typed) { return ArmedTyping(marker, marker, typed); }

    static Func<TextDocument, int, int, CommandResult> ArmedTyping(string open, string close, string typed) {
        return delegate(TextDocument document, int start, int length) { return MarkdownCommands.WrapTyped(document, start, open, close, typed); };
    }

    static Func<TextDocument, int, int, CommandResult> ArmedCell(string marker, string typed) { return ArmedCell(marker, marker, typed); }

    static Func<TextDocument, int, int, CommandResult> ArmedCell(string open, string close, string typed) {
        return delegate(TextDocument document, int start, int length) {
            string text, tail;
            return MainWindow.TryArmedCellTypingText(document, start, open, typed, close, MarkdownTableCommands.CellsAt(document, start), out text, out tail)
                ? MarkdownCommands.WrapTyped(document, start, open, close + tail, text) : null;
        };
    }

    static void AddPlannedMarkerCases(List<CommandCase> cases) {
        Func<TextDocument, int, int, CommandResult> bold = Inline("**");
        Add(cases, "bold ending in punctuation before a letter closes", "«가격:»100원", "<strong>«가격:»</strong>100원", bold);
        Add(cases, "bold ending in punctuation before a letter toggles back", "«가격:»100원", "«가격:»100원", bold, 2);
        Add(cases, "italic ending in punctuation before a letter closes", "«가격:»100원", "<em>«가격:»</em>100원", Inline("*"));
        Add(cases, "bold starting with punctuation after a letter opens", "release«(draft)»", "release<strong>«(draft)»</strong>", bold);
        Add(cases, "bold starting with punctuation after a letter toggles back", "release«(draft)»", "release«(draft)»", bold, 2);
        Add(cases, "removing part of a bold keeps the rest closed", "**가격:«100원»**", "<strong>가격:</strong>«100원»", bold);
        Add(cases, "removing part of a bold and applying it again joins the pair", "**가격:«100원»**", "<strong>가격:«100원»</strong>", bold, 2);
        Add(cases, "removing a bold tail after a backslash keeps the rest closed", @"**C:\«Users»**", @"<strong>C:\\</strong>«Users»", bold);
        Add(cases, "bold in a cell ending in punctuation before a letter closes",
            "| h |\n|---|\n| «가격:»100원 |", "| h |\n|---|\n| <strong>«가격:»</strong>100원 |", bold);
        Add(cases, "bold in a cell after a backslash opens",
            "| h |\n|---|\n| C:\\«Users» |", "| h |\n|---|\n| C:\\\\**«Users»** |", bold);
        Add(cases, "bold over lines repairs only the pair that cannot close", "«a:\nb:»1", "**«a:**\n<strong>b:»</strong>1", bold);
        Add(cases, "bold over an italic word nests", "a «*word* b» c", "a **«*word* b»** c", bold);
        Add(cases, "bold over an italic word toggles back", "a «*word* b» c", "a «*word* b» c", bold, 2);
        Add(cases, "bold over exactly an italic word nests", "«*word*»", "**«*word*»**", bold);
        Add(cases, "highlight ending in an equals sign closes", "«1 + 2 =»", "<mark>«1 + 2 =»</mark>", Inline("=="));
        Add(cases, "highlight ending in an equals sign toggles back", "«1 + 2 =»", "«1 + 2 =»", Inline("=="), 2);
        Add(cases, "highlight ending in an equals sign closes in a cell",
            "| h |\n|---|\n| «1 + 2 =» |", "| h |\n|---|\n| <mark>«1 + 2 =»</mark> |", Inline("=="));
        Add(cases, "highlight grown over an equals sign closes", "==a==« =»", "<mark>a« =»</mark>", Inline("=="));
        Add(cases, "strike after a tilde opens", "10~«20»", "10~<del>«20»</del>", Inline("~~"));
        Add(cases, "strike after a tilde toggles back", "10~«20»", "10~«20»", Inline("~~"), 2);
        Add(cases, "strike closes before a literal tilde", "«10»~20", "~~«10»~~~20", Inline("~~"));
        Add(cases, "removing strike leaves the third closing tilde literal", "~~«10»~~~20", "«10»~20", Inline("~~"));
        Add(cases, "highlight over a whole formula stays outside it", "«$a = b$»", "==«$a = b$»==", Inline("=="));
        foreach (string marker in new[] { "**", "*", "~~", "==", "`", "<ins>", "<span style=\"color:#FF0000\">" })
            Add(cases, "part of a formula refuses " + marker, "x $«a» = b$", null, StyleCommand(marker));
        foreach (var pair in new[] { new[] { "**", "**" }, new[] { "*", "*" }, new[] { "~~", "~~" }, new[] { "==", "==" }, new[] { "<ins>", "</ins>" } })
            Add(cases, "pasted line ending in a backslash closes " + pair[0], pair[0] + "a‸b" + pair[1],
                pair[0] + "aC:\\\\" + pair[1] + "\n" + pair[0] + "D‸b" + pair[1], InlinePasteSplit("C:\\\nD", "\n", false, false));
        AddArm(cases, "armed bold typed before a letter closes after punctuation", "‸100원", "**", "**", ":", "<strong>:‸</strong>100원", bold);
        AddArm(cases, "armed bold typed after a letter opens before punctuation", "release‸", "**", "**", "(", "release<strong>(‸</strong>", bold);
        AddArm(cases, "armed bold typed after a backslash opens", "C:\\‸", "**", "**", "U", "C:\\\\**U‸**", bold);
        AddArm(cases, "armed bold with a typed backslash closes", "‸", "**", "**", "\\", "**\\\\‸**", bold);
        AddArm(cases, "armed code with a typed backslash stays literal", "‸", "`", "`", "\\", "`\\‸`", Inline("`"));

        foreach (var pair in new[] { new[] { "**", "**" }, new[] { "*", "*" }, new[] { "~~", "~~" }, new[] { "==", "==" },
            new[] { "<ins>", "</ins>" }, new[] { "<span style=\"color:#FF0000\">", "</span>" } }) {
            string open = pair[0], close = pair[1];
            Add(cases, "a backslash does not escape the opener " + open, @"C:\«Users»", @"C:\\" + open + "«Users»" + close, StyleCommand(open));
            Add(cases, "a backslash does not escape the closer " + open, @"«C:\»", open + @"«C:\\»" + close, StyleCommand(open));
            Add(cases, "an escaped backslash stays as it is " + open, @"C:\\«Users»", @"C:\\" + open + "«Users»" + close, StyleCommand(open));
            if (open != "<span style=\"color:#FF0000\">")
                Add(cases, "an existing escape stays whole " + open, @"\«*lit»", open + @"«\*lit»" + close, StyleCommand(open));
        }
        Add(cases, "code after a backslash opens", @"C:\«Users»", @"C:\\`«Users»`", Inline("`"));
        Add(cases, "code ending in a backslash keeps it literal", @"«C:\»", @"`«C:\»`", Inline("`"));
        Add(cases, "toggling after a backslash does not pile up backslashes", @"C:\«Users»", @"C:\\**«Users»**", bold, 3);
        Add(cases, "bold grown over punctuation before a letter closes", "**a**«:»1", "<strong>a«:»</strong>1", bold);
        Add(cases, "bold over a link after a letter opens", "a«[**b** c](u)»d", "a<strong>«[b c](u)»</strong>d", bold);
        Add(cases, "removing a highlight keeps the bold inside it closed", "==«a**b:**»==c", "«a<strong>b:</strong>»c", Inline("=="));
        Add(cases, "removing an underline keeps the bold inside it closed", "<ins>«a**b:**»</ins>c", "«a<strong>b:</strong>»c", Underline());
        Add(cases, "clearing a color keeps the bold inside it closed", "<span style=\"color:#FF0000\">«a**b:**»</span>c", "«a<strong>b:</strong>»c", Span(null));
        Add(cases, "clearing part of a color never leaves a dead bold marker", "x<span style=\"color:#FF0000\">**«(a)»b**</span>", null, Span(null));
        Add(cases, "armed bold highlight before code after a letter opens", "a`‸b`", "a<strong>==x‸==</strong>`b`",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.WrapTyped(document, start, "**==", "==**", "x", "=="); });

        foreach (var pair in new[] { new[] { "strong", "**", "strong" }, new[] { "b", "**", "strong" }, new[] { "em", "*", "em" }, new[] { "i", "*", "em" } }) {
            string outerOpen = "<" + pair[0] + ">", outerClose = "</" + pair[0] + ">", innerOpen = "<" + pair[2] + ">", innerClose = "</" + pair[2] + ">";
            Add(cases, "typed punctuation shows no marker inside " + outerOpen, outerOpen + "release ‸draft" + outerClose,
                outerOpen + "release " + innerOpen + "(‸" + innerClose + "draft" + outerClose, ArmedTyping(pair[1], "("));
            Add(cases, "a typed backslash shows no marker inside " + outerOpen, outerOpen + "a‸b" + outerClose,
                outerOpen + "a" + innerOpen + "\\\\‸" + innerClose + "b" + outerClose, ArmedTyping(pair[1], "\\"));
            Add(cases, "a pair that parses inside " + outerOpen + " stays as typed", outerOpen + "a ‸ b" + outerClose,
                outerOpen + "a " + pair[1] + "x‸" + pair[1] + " b" + outerClose, ArmedTyping(pair[1], "x"));
        }
        Add(cases, "removing a highlight inside strong leaves no dead bold marker", "<strong>==«a**b:**»==c</strong>",
            "<strong>«a<strong>b:</strong>»c</strong>", Inline("=="));
        Add(cases, "armed bold inside an italic pair nests", "*a ‸b*", "*a **x‸**b*", ArmedTyping("**", "x"));
        Add(cases, "armed bold typed backtick before code is plain", "‸run `cmd`", "`‸run `cmd`", ArmedTyping("**", "`"));
        Add(cases, "armed bold typed backslash before a word and code closes", "‸run `cmd`", "<strong>\\\\‸</strong>run `cmd`", ArmedTyping("**", "\\"));
        Add(cases, "armed bold typed backslash before code closes", "‸`cmd`", "**\\\\‸**`cmd`", ArmedTyping("**", "\\"));

        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF", head = "| h | g |" + newline + "|---|---|" + newline, after = " | b |" + newline + "after";
            Add(cases, "armed bold in cell math types plainly" + name, head + "| $x+‸y$" + after, head + "| $x+z‸y$" + after, ArmedCell("**", "z"));
            Add(cases, "armed bold in cell math keeps a pipe in the cell" + name, head + "| $x+‸y$" + after, head + "| $x+\\|‸y$" + after, ArmedCell("**", "|"));
            Add(cases, "armed bold in cell math after a backslash types a pipe as plain typing does" + name,
                head + "| $x\\‸y$" + after, head + "| $x\\|‸y$" + after, ArmedCell("**", "|"));
            Add(cases, "armed bold backtick in a cell types plainly" + name, head + "| ‸hello `world" + after, head + "| `‸hello `world" + after, ArmedCell("**", "`"));
            Add(cases, "armed bold closing a link in a cell types plainly" + name, head + "| [a](b‸" + after, head + "| [a](b)‸" + after, ArmedCell("**", ")"));
            Add(cases, "armed bold plain text keeps the cell bar after a backslash" + name,
                head + "| `a‸| b |" + newline + "after", head + "| `a`\\\\‸| b |" + newline + "after", ArmedCell("**", "`\\"));
            Add(cases, "armed bold refuses what plain typing refuses in cell code" + name, head + "| `a\\‸b`" + after, null, ArmedCell("**", "|"));
            Add(cases, "armed italic inside em in a cell shows no marker" + name, head + "| <em>a ‸b</em>" + after,
                head + "| <em>a <em>(‸</em>b</em>" + after, ArmedCell("*", "("));
        }

        Add(cases, "paste ending in a space at a bold end keeps the space outside", "**a‸**", "**ax**\n**y** ‸",
            InlinePasteSplit("x\ny ", "\n", false, false));
        Add(cases, "paste ending in a space at a bold italic end keeps the space outside", "***a‸***", "***ax***\n***y*** ‸",
            InlinePasteSplit("x\ny ", "\n", false, false));
        Add(cases, "paste starting with a space at a bold start keeps the space outside", "**‸a**", " **x**\n**y‸a**",
            InlinePasteSplit(" x\ny", "\n", false, false));
    }

    static void AddArmedMarkerCases(List<CommandCase> cases) {
        const string red = "<span style=\"color:#FF0000\">", span = "</span>";
        foreach (var pair in new[] { new[] { red, span }, new[] { "<span style=\"font-size:20px\">", span }, new[] { "<u>", "</u>" }, new[] { "<ins>", "</ins>" },
            new[] { "<sup>", "</sup>" }, new[] { "<sub>", "</sub>" }, new[] { "~~", "~~" }, new[] { "==", "==" }, new[] { "**", "**" }, new[] { "`", "`" },
            new[] { red + "**", "**" + span }, new[] { "***", "***" }, new[] { "**" + red + "~~`", "`~~" + span + "**" } }) {
            string open = pair[0], close = pair[1];
            Add(cases, "armed " + open + " in ordinary text stays styled", "가나 ‸ 다", "가나 " + open + "z‸" + close + " 다", ArmedTyping(open, close, "z"));
            Add(cases, "armed " + open + " in math types plainly", "a $x+‸y$ b", "a $x+z‸y$ b", ArmedTyping(open, close, "z"));
            Add(cases, "armed " + open + " in a link address types plainly", "[a](http://x‸y)", "[a](http://xz‸y)", ArmedTyping(open, close, "z"));
            Add(cases, "armed " + open + " in inline code types plainly", "a `x ‸ y` b", "a `x z‸ y` b", ArmedTyping(open, close, "z"));
            foreach (string newline in new[] { "\n", "\r\n" }) {
                string name = newline == "\n" ? " LF" : " CRLF", head = "| h | g |" + newline + "|---|---|" + newline, after = " | b |" + newline + "after";
                Add(cases, "armed " + open + " in a cell stays styled" + name, head + "| a ‸" + after, head + "| a " + open + "z‸" + close + after, ArmedCell(open, close, "z"));
                Add(cases, "armed " + open + " in cell math types plainly" + name, head + "| a $x+‸y$" + after, head + "| a $x+z‸y$" + after, ArmedCell(open, close, "z"));
                Add(cases, "armed " + open + " keeps a typed pipe in the cell" + name, head + "| a ‸" + after, head + "| a " + open + "\\|‸" + close + after, ArmedCell(open, close, "|"));
                Add(cases, "armed " + open + " inside an escaped pipe keeps the cell" + name,
                    head + "| a \\‸|b" + after, head + "| a " + open + "z‸" + close + "\\|b" + after, ArmedCell(open, close, "z"));
            }
        }
        Add(cases, "armed bold bracket before a letter stays styled", "‸에서", "**[‸**에서", ArmedTyping("**", "["));
        Add(cases, "armed bold after a letter stays styled", "가나‸", "가나**다‸**", ArmedTyping("**", "다"));
        Add(cases, "armed code before an unclosed backtick is plain", "‸`rest ", "z‸`rest ", ArmedTyping("`", "z"));
        Add(cases, "armed color typed dollar that opens math is plain", "‸x$ b", "$‸x$ b", ArmedTyping(red, span, "$"));
        Add(cases, "armed italic between two stars never becomes bold", "<em>a *‸*b</em>", "<em>a *x‸*b</em>", ArmedTyping("*", "x"));
        Add(cases, "armed code in math inside a highlight is plain", "==a $x‸y$ b==", "==a $xz‸y$ b==",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.WrapTyped(document, start, "`", "`", "z", "`"); });
        Add(cases, "armed code inside a highlight still splits it", "==a‸b==", "==a==`z‸`==b==",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.WrapTyped(document, start, "`", "`", "z", "`"); });
        Add(cases, "armed bold preserves the shortcut reference id",
            "[a‸b]\n\n[ab]: /target", "[a**x‸**b][ab]\n\n[ab]: /target", ArmedTyping("**", "x"));
        Add(cases, "armed code splitting highlight preserves the collapsed reference id",
            "[==a‸b==][]\n\n[==ab==]: /target", "[==a==`z‸`==b==][==ab==]\n\n[==ab==]: /target",
            (document, start, length) => MarkdownCommands.WrapTyped(document, start, "`", "`", "z", "`"));
        AddArmedPlainCases(cases);
        AddArmedBlockCases(cases);
    }

    static void AddArmedPlainCases(List<CommandCase> cases) {
        const string red = "<span style=\"color:#FF0000\">", span = "</span>";
        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF", above = "aa" + newline + newline, below = newline + newline + "bb";
            foreach (var row in new[] { new[] { "~~", "~" }, new[] { "~~", "~10" }, new[] { "`", "`" }, new[] { "==", "=" } })
                Add(cases, "armed " + row[0] + " with " + row[1] + " on an empty line is plain" + name, above + "‸" + below, above + row[1] + "‸" + below, ArmedTyping(row[0], row[1]));
            Add(cases, "armed strike after a typed tilde is plain" + name, above + "~‸" + below, above + "~a‸" + below, ArmedTyping("~~", "a"));
            foreach (string container in new[] { "> ", "- ", "> - ", "1. " })
                Add(cases, "armed strike with ~10 is plain after " + container + name, above + container + "‸" + below, above + container + "~10‸" + below, ArmedTyping("~~", "~10"));
            foreach (var pair in new[] { new[] { "**", "**" }, new[] { "`", "`" }, new[] { "~~", "~~" }, new[] { red, span } }) {
                string typed = "p" + newline + "q", head = "| h | g |" + newline + "|---|---|" + newline, after = " | b |" + newline + "after";
                Add(cases, "armed " + pair[0] + " with a line break is plain" + name, "aa ‸ bb" + newline + "cc", "aa " + typed + "‸ bb" + newline + "cc", ArmedTyping(pair[0], pair[1], typed));
                Add(cases, "armed " + pair[0] + " with a final line break is plain" + name, "> aa‸" + newline + "cc", "> aap" + newline + "‸" + newline + "cc", ArmedTyping(pair[0], pair[1], "p" + newline));
                Add(cases, "armed " + pair[0] + " with a line break keeps the cell" + name, head + "| a‸" + after, head + "| a" + pair[0] + "p<br>q‸" + pair[1] + after, ArmedCell(pair[0], pair[1], typed));
                Add(cases, "armed " + pair[0] + " with an unconverted line break keeps the cell" + name, head + "| a‸" + after, head + "| ap<br>q‸" + after, ArmedTyping(pair[0], pair[1], typed));
            }
        }
        Add(cases, "armed strike before a contents marker is plain", "‸[TOC]", "~‸[TOC]", ArmedTyping("~~", "~"));
        Add(cases, "armed bold with a line break in a link definition is plain", "[id]: u‸rl", "[id]: up\nq‸rl", ArmedTyping("**", "p\nq"));
        Add(cases, "armed code in a link address inside a highlight is plain", "==a [b](x‸y) c==", "==a [b](xz‸y) c==",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.WrapTyped(document, start, "`", "`", "z", "`"); });
        foreach (var row in new[] {
            new[] { "**", "*", "<strong>*‸</strong>" }, new[] { "**", "\\", "**\\\\‸**" }, new[] { "**", "-", "**-‸**" }, new[] { "**", "p\nq", "p\nq‸" },
            new[] { "*", "*", "<em>*‸</em>" }, new[] { "*", "\\", "*\\\\‸*" }, new[] { "***", "*", "<em><strong>*‸</strong></em>" },
            new[] { "==", "=", "=‸" }, new[] { "==", "==", "====‸==" }, new[] { "~~", "~", "~‸" }, new[] { "~~", "~10", "~10‸" },
            new[] { "`", "`", "`‸" }, new[] { "`", "``", "``‸" }, new[] { "`", "\\", "`\\‸`" } })
            Add(cases, "armed " + row[0] + " with " + row[1] + " in an empty document", "‸", row[2], ArmedTyping(row[0], row[1]));
    }

    // marker, typed text, marked line, line afterwards
    static readonly string[][] ArmedBlockRows = {
        new[] { "~~", "~10", "- [ ] ‸", "- [ ] ~~~10‸~~" }, new[] { "~~", "~까지", "- [ ] ‸", "- [ ] ~~~까지‸~~" },
        new[] { "~~", "~10", "> - [ ] ‸", "> - [ ] ~~~10‸~~" }, new[] { "~~", "~10", "# ‸", "# ~~~10‸~~" },
        new[] { "~~", "~10", "[^1]: ‸", "[^1]: ~~~10‸~~" }, new[] { "~~", "~10", "> [!NOTE] ‸", "> [!NOTE] ~~~10‸~~" },
        new[] { "~~", "~10", "> [!NOTE] ‸T", "> [!NOTE] ~~~10‸~~T" },
        new[] { "==", "==", "‸", "====‸==" }, new[] { "==", "==", "# h\n‸", "# h\n====‸==" },
        new[] { "==", "==", "> ‸", "> ====‸==" }, new[] { "==", "==", "- ‸", "- ====‸==" },
        new[] { "**", "x", "    ~~~ ‸", "    ~~~ **x‸**" }, new[] { "**", "x", "***‸", "*****x‸**" },
        new[] { "~~", "~10", "   ‸", "   ~10‸" }, new[] { "~~", "~10", "- > ‸", "- > ~10‸" }, new[] { "~~", "~", "~~‸", "~~~‸" },
        new[] { "==", "==", "text\n‸", "text\n==‸" }, new[] { "**", "x", "- ~~~ ‸", "- ~~~ x‸" }, new[] { "**", "x", "```\n‸\n```", "```\nx‸\n```" },
        new[] { "*", "*", "‸   ", "*‸   " }, new[] { "**", "*", "‸   ", "*‸   " }, new[] { "*", "*", "‸* ", "*‸* " }, new[] { "**", "*", "‸* ", "*‸* " }
    };

    static void AddArmedBlockCases(List<CommandCase> cases) {
        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF", above = "aa" + newline + newline, below = newline + newline + "bb";
            foreach (string[] row in ArmedBlockRows)
                Add(cases, "armed " + row[0] + " with " + row[1] + " in [" + Escape(row[2]) + "]" + name,
                    above + row[2].Replace("\n", newline) + below, above + row[3].Replace("\n", newline) + below, ArmedTyping(row[0], row[1]));
            string head = "| h | g |" + newline + "|---|---|" + newline, open = "h | g" + newline + "---|---" + newline;
            Add(cases, "armed strike with ~10 in a first cell behind a pipe stays styled" + name, head + "| ‸ | b |", head + "| ~~~10‸~~ | b |", ArmedCell("~~", "~10"));
            Add(cases, "armed strike with ~10 in a first cell at the line start is plain" + name, open + "‸x | b", open + "~10‸x | b", ArmedCell("~~", "~10"));
            string front = "---" + newline + "title: ", closed = newline + "---" + newline + "bb";
            Add(cases, "armed bold in front matter is plain" + name, front + "‸" + closed, front + "x‸" + closed, ArmedTyping("**", "x"));
        }
        string unread = new string('\n', MarkdownLivePreview.KeystrokeBlockScanLimit + 1);
        foreach (var row in new[] { new[] { "**", "x", "**x‸**" }, new[] { "==", "==", "==‸" }, new[] { "~~", "~10", "~10‸" } })
            Add(cases, "armed " + row[0] + " with " + row[1] + " below lines not read yet", unread + "‸", unread + row[2], ArmedTyping(row[0], row[1]));
    }

    static void AddStructuralLineCases(List<CommandCase> cases) {
        const string lines = "> [!NOTE] {0}Title{1}\n> {0}body{1}\n\n[^1]: {0}note{1}\n[id]: url\n\n[TOC]\n\n- > {0}quote{1}";
        string plain = String.Format(CultureInfo.InvariantCulture, lines, string.Empty, string.Empty);
        string plainBody = plain.Insert(plain.Length, "»").Insert(plain.IndexOf("Title", StringComparison.Ordinal), "«");
        foreach (var pair in new[] { new[] { "**", "**" }, new[] { "*", "*" }, new[] { "~~", "~~" }, new[] { "==", "==" }, new[] { "<ins>", "</ins>" } }) {
            string styled = String.Format(CultureInfo.InvariantCulture, lines, pair[0], pair[1]);
            styled = styled.Insert(styled.Length - pair[1].Length, "»").Insert(styled.IndexOf(pair[0], StringComparison.Ordinal) + pair[0].Length, "«");
            Add(cases, "select-all skips structural markers " + pair[0], "«" + plain + "»", styled, StyleCommand(pair[0]));
            Add(cases, "select-all twice restores structural lines " + pair[0], "«" + plain + "»", plainBody, StyleCommand(pair[0]), 2);
        }
        string colored = String.Format(CultureInfo.InvariantCulture, lines, "<span style=\"color:#FF0000\">", "</span>");
        Add(cases, "select-all color skips structural markers", "«" + plain + "»", "«" + colored + "»", Span("#FF0000"));
        Add(cases, "select-all color clear restores structural lines", "«" + colored + "»", "«" + plain + "»", Span(null));
        Func<TextDocument, int, int, CommandResult> bold = Inline("**");
        Add(cases, "bold skips an alert head without a title", "«> [!NOTE]\n> body»", "> [!NOTE]\n> **«body»**", bold);
        Add(cases, "bold on only an untitled alert head returns null", "«> [!NOTE]»", null, bold);
        Add(cases, "bold keeps an alert marker inside a list item", "«- > [!TIP] Title»", "- > [!TIP] **«Title»**", bold);
        Add(cases, "bold treats a later alert marker in a quote as text", "> text\n«> [!NOTE]»", "> text\n> **«[!NOTE]»**", bold);
        Add(cases, "bold on a TOC line returns null", "«[TOC]»", null, bold);
        Add(cases, "bold caret on a TOC line returns null", "[TOC]‸", null, bold);
        Add(cases, "underline caret on a TOC line returns null", "[T‸OC]", null, Underline());
        Add(cases, "color caret on a link definition returns null", "[id]: url‸", null, Span("#FF0000"));
        Add(cases, "bold caret on a link definition returns null", "[id]: u‸rl", null, bold);
        Add(cases, "bold caret in a footnote label arms at its body", "[^‸1]: note", "[^1]: ‸note", bold);
        Add(cases, "heading goes inside a quote in a list item", "- > «note»", "- > # «note»", Heading(1));
        Add(cases, "heading inside a quote in a list item toggles back", "- > «note»", "- > «note»", Heading(1), 2);
        Add(cases, "heading level changes inside a quote in a list item", "- > # «note»", "- > ## «note»", Heading(2));
        Add(cases, "quote wraps a list item that holds a quote", "- > «note»", "> - > «note»", QuoteCommand());
        Add(cases, "number keeps the quote inside a list item", "- > «note»", "1. > «note»", ListAs(ListKind.Number));
        Add(cases, "bullet off keeps the quote inside a list item", "- > «note»", "> «note»", ListAs(ListKind.Bullet));
    }

    static void AddListDependentCases(List<CommandCase> cases) {
        Func<TextDocument, int, int, CommandResult> number = ListAs(ListKind.Number);
        Add(cases, "number at a caret keeps the children of the item", "- ‸a\n  - a1\n  - a2\n- b", "1. ‸a\n   - a1\n   - a2\n- b", number);
        Add(cases, "number keeps a continuation paragraph after a blank line", "- ‸a\n\n  para\n\nnext", "1. ‸a\n\n   para\n\nnext", number);
        Add(cases, "number keeps a selected continuation paragraph inside the item", "«- a\n\n  para»", "«1. a\n\n   1. para»", number);
        Add(cases, "number over part of a subtree moves the unselected rest",
            "«- a\n  - a1»\n    - x\n  - a2\n    - deep\n- b", "«1. a\n   1. a1»\n      - x\n   - a2\n     - deep\n- b", number);
        Add(cases, "number on a task keeps its children", "- [ ] ‸a\n  - [ ] a1", "1. ‸a\n   - [ ] a1", number);
        Add(cases, "number over a task and its child keeps the nesting", "«- [ ] a\n  - a1»", "«1. a\n   1. a1»", number);
        Add(cases, "number in a quote keeps the children of the item", "> - ‸a\n>   - a1\n>\n>   para", "> 1. ‸a\n>    - a1\n>\n>    para", number);
        Add(cases, "number keeps a quote inside the item", "- ‸a\n  > q\n  >\n  > - b", "1. ‸a\n   > q\n   >\n   > - b", number);
        Add(cases, "number keeps a fence inside the item",
            "- ‸a\n  ```\n  code\n    more\n  ```\n  tail", "1. ‸a\n   ```\n   code\n     more\n   ```\n   tail", number);
        Add(cases, "number CRLF keeps the children of the item", "- ‸a\r\n  - a1\r\n- b", "1. ‸a\r\n   - a1\r\n- b", number);
        var ten = new StringBuilder("«");
        for (int i = 0; i < 9; i++) ten.Append("- i\n");
        Add(cases, "number refuses the whole list when a child fence cannot move", ten + "- i»\n  ```\n  x\n  ```", null, number);
        Add(cases, "number keeps a deeper sibling level aligned", "«- a\n   - a1»\n   - a2", "«1. a\n   1. a1»\n   - a2", number);

        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF";
            foreach (string rule in new[] { "  ***", "   ***" })
                Add(cases, "number leaves the list after the rule \"" + rule + "\" as it is" + name,
                    String.Join(newline, "- ‸parent", rule, "  - separate", "    detail"),
                    String.Join(newline, "1. ‸parent", rule, "  - separate", "    detail"), number);
            foreach (var block in new[] { new[] { "```", "- code", "---", "    deep", "```" }, new[] { "$$", "x", "$$" },
                new[] { "<pre>", "- code", "---", "</pre>" }, new[] { "<table>", "<tr><td>A</td></tr>", "</table>" } }) {
                foreach (var place in new[] { new[] { "- ", "1. ", "  ", "   ", "end" }, new[] { "- ", "1. ", "  > ", "   > ", "end" },
                    new[] { "> - ", "> 1. ", ">   ", ">    ", "> end" }, new[] { "> - ", "> 1. ", ">   > ", ">    > ", "> end" } }) {
                    string input = place[0] + "‸item" + newline, moved = place[1] + "‸item" + newline;
                    foreach (string row in block) { input += place[2] + row + newline; moved += place[3] + row + newline; }
                    Add(cases, "number moves " + block[0] + " after \"" + place[2] + "\" as one block" + name, input + place[4], moved + place[4], number);
                }
                foreach (string quote in new[] { "", "> " }) {
                    var items = new StringBuilder("«");
                    for (int i = 0; i < 9; i++) items.Append(quote).Append("- i").Append(newline);
                    items.Append(quote).Append("- i»");
                    foreach (string row in block) items.Append(newline).Append(quote).Append("  ").Append(row);
                    Add(cases, "number at ten refuses when " + block[0] + " cannot move after \"" + quote + "\"" + name, items.ToString(), null, number);
                }
            }
            string before = "«", after = "«";
            for (int i = 1; i < 10; i++) { before += "- i" + newline; after += i.ToString(CultureInfo.InvariantCulture) + ". i" + newline; }
            Add(cases, "number at ten moves a quoted fence before its quote mark" + name,
                before + String.Join(newline, "- i»", "  > ```", "  > x", "  > ```", "end"),
                after + String.Join(newline, "10. i»", "    > ```", "    > x", "    > ```", "end"), number);
            Add(cases, "number in a quote below an item's quoted fence moves only its own rows" + name,
                String.Join(newline, "- parent", "  > ~~~", "> - ‸a", ">   child"), String.Join(newline, "- parent", "  > ~~~", "> 1. ‸a", ">    child"), number);
            Add(cases, "number in a nested quote below an item's quoted fence moves only its own rows" + name,
                String.Join(newline, "> - parent", ">   > ~~~", "> > - ‸a", "> >   child"), String.Join(newline, "> - parent", ">   > ~~~", "> > 1. ‸a", "> >    child"), number);
            Add(cases, "number in an item's quote keeps the children after quoted text" + name,
                String.Join(newline, "- parent", "  > text", "  > - ‸a", "  >   child"), String.Join(newline, "- parent", "  > text", "  > 1. ‸a", "  >    child"), number);
            Add(cases, "number in a quote moves rows on both sides of an item that holds a quote" + name,
                String.Join(newline, "> - ‸a", ">   - > q", ">   - kid"), String.Join(newline, "> 1. ‸a", ">    - > q", ">    - kid"), number);
            Add(cases, "number in a quote moves the child of one item only" + name,
                String.Join(newline, "> - ‸a", ">   child", "> - b"), String.Join(newline, "> 1. ‸a", ">    child", "> - b"), number);
            Add(cases, "number over a quote keeps a selected child row inside its item" + name,
                String.Join(newline, "«> - a", ">   child", "> - b»"), String.Join(newline, "«> 1. a", ">    1. child", "> 2. b»"), number);
            foreach (var table in new[] {
                new[] { "a quoted pipe row above an unmarked delimiter row stays in its item", "> - ‸a|>   child|>   x ¦ y|--- ¦ ---", "> 1. ‸a|>    child|>    x ¦ y|--- ¦ ---" },
                new[] { "a table below the quote stays where it is", "> - ‸a|>   child|x ¦ y|--- ¦ ---", "> 1. ‸a|>    child|x ¦ y|--- ¦ ---" },
                new[] { "a table below a nested quote stays where it is", "> > - ‸a|> >   child|> x ¦ y|> --- ¦ ---", "> > 1. ‸a|> >    child|> x ¦ y|> --- ¦ ---" },
                new[] { "a table inside the quoted item moves after a bare quote mark", "> - ‸a|>|>   x ¦ y|>   --- ¦ ---|>   1 ¦ 2", "> 1. ‸a|>|>    x ¦ y|>    --- ¦ ---|>    1 ¦ 2" },
                new[] { "a line without a quote mark stays where it is", "> - ‸a|>   child|lazy", "> 1. ‸a|>    child|lazy" } })
                Add(cases, "number in a quote: " + table[0] + name, table[1].Replace("|", newline).Replace('¦', '|'), table[2].Replace("|", newline).Replace('¦', '|'), number);
        }
        AddLargeQuoteCase(cases, 1000, 2, "\n");
        AddLargeQuoteCase(cases, 400, 3, "\r\n");
    }

    static void AddLargeQuoteCase(List<CommandCase> cases, int count, int depths, string newline) {
        var input = new StringBuilder("«");
        var expected = new StringBuilder("«");
        string quote = string.Empty, digits = string.Empty;
        for (int i = 1; i <= count; i++) {
            digits = i.ToString(CultureInfo.InvariantCulture);
            quote = string.Empty;
            for (int depth = 1; depth <= depths; depth++) {
                if (input.Length > 1) { input.Append(newline); expected.Append(newline); }
                quote += "> ";
                input.Append(quote).Append("- item ").Append(digits);
                expected.Append(quote).Append(digits).Append(". item ").Append(digits);
                if (depth > 1) continue;
                input.Append(newline).Append(quote).Append("  - detail");
                expected.Append(newline).Append(quote).Append(' ', digits.Length + 2).Append("1. detail");
            }
        }
        input.Append('»').Append(newline).Append(quote).Append("  tail");
        expected.Append('»').Append(newline).Append(quote).Append(' ', digits.Length + 2).Append("tail");
        Add(cases, "number over " + count.ToString(CultureInfo.InvariantCulture) + " items at " + depths.ToString(CultureInfo.InvariantCulture) + " quote depths",
            input.ToString(), expected.ToString(), ListAs(ListKind.Number));
    }

    static void AddRound12Cases(List<CommandCase> cases) {
        foreach (string marker in new[] { "_", "__", "___" }) {
            string toggle = marker == "__" ? "**" : "*";
            Add(cases, "R12-01 underscore closing edge " + marker, marker + "word‸" + marker,
                marker + "word" + marker + "‸", Inline(toggle));
            cases[cases.Count - 1].SteppedPast = toggle;
        }
        Add(cases, "R12-01 ended underscore pair is not reopened", "__word__ ‸", "__word__ next‸", ClosedSpaceTyping("**"));
        Add(cases, "R12-02 pending combined emphasis keeps only bold", "***word*** ‸", "***word*** **next‸**", ClosedSpaceTyping("*"));
        Add(cases, "R12-02 pending combined underscores keeps only italic", "___word___ ‸", "___word___ _next‸_", ClosedSpaceTyping("**"));
        Add(cases, "R12-02 pending mixed closers keep only bold", "**<ins>word</ins>** ‸", "**<ins>word</ins>** **next‸**", ClosedSpaceTyping("</ins>"));
        Add(cases, "R12-02 pending mixed closers keep only underline", "<ins>**word**</ins> ‸", "<ins>**word**</ins> <ins>next‸</ins>", ClosedSpaceTyping("**"));
        Add(cases, "R12-03 color across a link preserves the destination",
            "«See [the» guide](https://example.test) now", "<span style=\"color:#FF0000\">«See [the guide](https://example.test)»</span> now", Span("#FF0000"));
        Add(cases, "R12-03 size over a link and following text wraps the whole link",
            "See [the «guide](https://example.test) now»", "See <span style=\"font-size:20px\">«[the guide](https://example.test) now»</span>", SpanSize(20));
        Add(cases, "R12-03 remove color without crossing a nested underline",
            "<span style='color:red'>«hello <ins>big» world</ins></span>",
            "«hello <ins>big</ins>»<span style='color:red'><ins> world</ins></span>", Span(null));
        Add(cases, "R12-03 remove color without splitting a nested link",
            "<span style='color:red'>«hello [big» world](url) tail</span>",
            "«hello [big world](url)»<span style='color:red'> tail</span>", Span(null));
        Add(cases, "R12-04 matched bold paste does not double the delimiters", "**hello ‸world**",
            "**hello one**\n**two‸world**", InlinePasteSplit("**one**\n**two**", "\n", false, false));
        Add(cases, "R12-04 a trailing newline leaves existing whitespace before the opener", "**hello‸ world**",
            "**hellocopied**\n‸ **world**", InlinePasteSplit("copied\n", "\n", false, false));
        Add(cases, "R12-08 base size requests disarm without editing the document", "plain ‸", "plain ‸", TypingSize(0));
        cases[cases.Count - 1].DisarmedProperty = "font-size";
        Add(cases, "R12 whole visible bold gets size outside the pair", "**«작성 팁»**",
            "<span style=\"font-size:20px\">«**작성 팁**»</span>", SpanSize(20));
        Add(cases, "R12 whole raw bold gets color outside the pair", "«**작성 팁**»",
            "<span style=\"color:#0000FF\">«**작성 팁**»</span>", Span("#0000FF"));
        Add(cases, "R12 whole visible code gets size outside the pair", "`«x»`",
            "<span style=\"font-size:20px\">«`x`»</span>", SpanSize(20));
        Add(cases, "R12 whole visible padded code gets color outside the pair", "`` «`x`» ``",
            "<span style=\"color:#0000FF\">«`` `x` ``»</span>", Span("#0000FF"));
        Add(cases, "R12 whole raw code gets size outside the pair", "«`x`»",
            "<span style=\"font-size:20px\">«`x`»</span>", SpanSize(20));
        Add(cases, "R12 whole visible table bold gets size outside the pair", "| a | b |\n| --- | --- |\n| **«굵은셀»** | 보통 |",
            "| a | b |\n| --- | --- |\n| <span style=\"font-size:20px\">«**굵은셀**»</span> | 보통 |", SpanSize(20));
    }

    static void AddRound13Cases(List<CommandCase> cases) {
        foreach (var pair in new[] { new[] { "**", "**" }, new[] { "<ins>", "</ins>" }, new[] { "<span style=\"color:#FF0000\">", "</span>" } }) {
            string open = pair[0], close = pair[1];
            foreach (bool plain in new[] { false, true }) {
                Add(cases, "R13-01 multiline paste across the opener " + open + " plain=" + plain,
                    "Start «from " + open + "dis»card keep" + close,
                    "Start line1\nline2‸" + open + "card keep" + close,
                    InlinePasteSplit("line1\nline2", "\n", plain, false));
                Add(cases, "R13-01 multiline paste across the closer " + open + " plain=" + plain,
                    "Start " + open + "important «keep" + close + " end»",
                    "Start " + open + "important line1" + close + "\n" + open + "line2‸" + close,
                    InlinePasteSplit("line1\nline2", "\n", plain, false));
            }
        }
        Add(cases, "R13-01 Shift+End retains the start of a bold line", "**hello «world**»",
            "**hello line1**\r\n**line2‸**", InlinePasteSplit("line1\r\nline2", "\r\n", false, false));
        Add(cases, "R13-01 crossing italic inside bold retains both original runs", "**hello *wo«rld* today»**",
            "**hello *woline1***\n***line2‸***", InlinePasteSplit("line1\nline2", "\n", false, false));

        const string color = "<span style='color:red'>", size = "<span style='font-size:24px'>", closeSpan = "</span>";
        foreach (var pair in new[] { new[] { "**", "**" }, new[] { "*", "*" }, new[] { "~~", "~~" },
            new[] { "==", "==" }, new[] { "<ins>", "</ins>" } }) {
            string open = pair[0], close = pair[1];
            string left = open == "<ins>" ? open + "hello " + close : open + "hello" + close + " ";
            Add(cases, "R13-02 clear color but retain " + open, color + open + "hello «world»" + close + closeSpan,
                color + left + closeSpan + "«" + open + "world" + close + "»", Span(null));
            Add(cases, "S13-03 reset size but retain " + open, size + open + "hello wo‸rld" + close + closeSpan,
                size + left + closeSpan + open + "wo‸rld" + close, TypingSize(0));
        }
        Add(cases, "R13-04 clear color from Home through the first word", "«" + color + "**hello» world**" + closeSpan,
            "«**hello**»" + color + " **world**" + closeSpan, Span(null));
        Add(cases, "R13-04 reset size through Shift+End", size + "**hello «world**" + closeSpan + "»",
            size + "**hello** " + closeSpan + "«**world**»", SpanSize(0));
        Add(cases, "R13-02 clear color inside nested emphasis and underline", color + "**<ins>left «word» right</ins>**" + closeSpan,
            color + "**<ins>left</ins>** " + closeSpan + "«**<ins>word</ins>**»" + color + " **<ins>right</ins>**" + closeSpan,
            Span(null));
        Add(cases, "R6-03 clear splits sibling styled runs without pairing their tags",
            color + "r«ed</span> and <span style='color:blue'>bl»ue</span>",
            color + "r</span>«ed and bl»<span style='color:blue'>ue</span>", Span(null));

        foreach (var run in new[] { new[] { color, closeSpan, "color" }, new[] { size, closeSpan, "font-size" },
            new[] { "<sup>", "</sup>", "</sup>" }, new[] { "<sub>", "</sub>", "</sub>" } }) {
            string text = run[0] + "**word**" + run[1];
            Add(cases, "R13-06 pending Space keeps bold when ending " + run[2], text + " ‸",
                text + " **next‸**", ClosedSpaceTyping(run[2], true));
        }

        Add(cases, "R13-06 pending Space keeps outer bold when ending inner color", "**" + color + "word</span>** ‸",
            "**" + color + "word</span>** **next‸**", ClosedSpaceTyping("color", true));

        const string blocks = "- bullet\n1. numbered\n```cs\n**raw**\n```\n# heading\n> quote\n\n| first | second |\n| --- | --- |\n| A | B |";
        Add(cases, "S13-01 isolate block lines from the bold prefix and suffix", "**hello ‸world**",
            "**hello** \n" + blocks + "\n**‸world**", InlinePasteSplit(blocks, "\n", false, false));
        Add(cases, "S13-01 prose around a fence still inherits bold", "**hello ‸world**",
            "**hello one**\n```\n**raw**\n```\n**two‸world**", InlinePasteSplit("one\n```\n**raw**\n```\ntwo", "\n", false, false));
    }

    static void AddRound14Cases(List<CommandCase> cases) {
        Add(cases, "list paste replaces a full label without deleting its link",
            "- [«old»](url)", "- [new‸](url)", ReplaceAcrossLines("new", false));
        Add(cases, "quote paste replaces a full bold body without deleting the pair",
            "> **«old»**", "> **new‸**", ReplaceAcrossLines("new", true));
        Add(cases, "ordered list paste balances a full selected link on both new lines",
            "1. [«old»](url)\n2. tail", "1. [a](url)\n2. [b‸](url)\n3. tail", ReplaceAcrossLines("a\nb", false));
        Add(cases, "paste in bold keeps a shortcut id with matching style markers",
            "- **a ‸b**\n\n[**foo**]: /target\n[foo]: /other",
            "- **a [**foo**]‸b**\n\n[**foo**]: /target\n[foo]: /other", ReplaceAcrossLines("[**foo**]", false));
        Add(cases, "paste continues a new numbered run after a different delimiter",
            "1) x‸", "1) x\n7. restart\n8. next‸", ReplaceAcrossLines("\n7. restart\nnext", false));
        Add(cases, "paste continues a new numbered run after a bullet",
            "- x‸", "- x\n7. restart\n8. next‸", ReplaceAcrossLines("\n7. restart\nnext", false));
        foreach (string[] block in new[] { new[] { "- ", "- " }, new[] { "1. ", "2. " },
            new[] { "- [ ] ", "- [ ] " }, new[] { "> ", "> " } }) {
            foreach (bool plain in new[] { false, true }) {
                Add(cases, "R14-01 multiline replacement retains " + block[0] + " plain=" + plain,
                    block[0] + "**hello «world**\n" + block[1] + "**second» line**",
                    block[0] + "**hello AAA**\n" + block[1] + "**BBB‸ line**", ReplaceAcrossLines("AAA\nBBB", plain));
            }
        }
        Add(cases, "R14-01 multiline replacement keeps list structure with visible markers",
            "- **hello «world**\n- **second» line**", "- **hello AAA**\n- **BBB‸ line**",
            ReplaceAcrossLines("AAA\nBBB", false, "\n", false));
        Add(cases, "R14-01 plain paste escapes a highlight delimiter across lines",
            "==hello «world==\r\n==second» line==", "==hello foo\\===\r\n==bar‸ line==",
            ReplaceAcrossLines("foo=\r\nbar", true, "\r\n"));
        Add(cases, "R14-02 clear a full span from its inner start into plain text",
            "<span style='color:red'>«hello</span> world»", "«hello» world", Span(null));
        Add(cases, "R14-02 reset full size at its inner end but keep color",
            "«plain <span style='font-size:24px;color:red'>hello»</span>",
            "plain <span style='color:red'>«hello»</span>", SpanSize(0));
        Add(cases, "R14-02 clear only the overlapping word and keep its bold",
            "<span style='color:red'>**hello «world**</span> plain»",
            "<span style='color:red'>**hello** </span>«**world**» plain", Span(null));
        Add(cases, "R14-02 reset only the overlapping part of a sized span from the left",
            "«plain <span style='font-size:24px'>hel»lo</span>",
            "plain «hel»<span style='font-size:24px'>lo</span>", SpanSize(0));
        Add(cases, "R14-02 clears both styled edges across plain text",
            "<span style='color:red'>r«ed</span> plain <span style='color:blue'>bl»ue</span>",
            "<span style='color:red'>r</span>«ed plain bl»<span style='color:blue'>ue</span>", Span(null));
    }

    static void AddRound15Cases(List<CommandCase> cases) {
        const string table = "| Name | Value |\r\n| --- | --- |\r\n| A | 1 |";
        const string fence = "```cs\r\nvar x = 1;\r\n```\r\nAfter";
        foreach (string block in new[] { table, fence }) {
            foreach (bool hideMarkers in new[] { false, true }) {
                foreach (bool plain in new[] { false, true }) {
                    Add(cases, "R15-02 preserve block on the next unselected line " + block[0] + " plain=" + plain + " hidden=" + hideMarkers,
                        "- «item 1\r\n»" + block, "- alpha\r\n- beta‸\r\n" + block,
                        ReplaceAcrossLines("alpha\r\nbeta", plain, "\r\n", hideMarkers));
                }
            }
        }
        Add(cases, "R15-02 keep the delimiter in the general guarded replacement planner",
            "before «item\r\n»" + fence, "before alpha\r\nbeta‸\r\n" + fence,
            ReplaceAcrossLines("alpha\r\nbeta", false, "\r\n", true, true));
        foreach (bool plain in new[] { false, true }) {
            Add(cases, "S15-02 replacing both list bodies keeps two bullets plain=" + plain,
                "- «alpha\n- beta»", "- first\n- second‸", ReplaceAcrossLines("first\nsecond", plain));
            Add(cases, "S15-02 replacing both quote bodies keeps the quote prefix plain=" + plain,
                "> «alpha\n> beta»", "> first\n> second‸", ReplaceAcrossLines("first\nsecond", plain));
        }

        const string red = "<span style='color:red'>", blue = "<span style='color:blue'>",
            size = "<span style='font-size:24px'>", close = "</span>";
        Add(cases, "R15-07 clear both full visible words",
            "see " + red + "«red" + close + " and " + blue + "blue»" + close + " now", "see «red and blue» now", Span(null));
        Add(cases, "R15-07 reset both sizes but preserve the foreground color",
            size + "a«bc" + close + " and <span style='color:blue;font-size:24px'>de»f" + close,
            size + "a" + close + "«bc and " + blue + "de»" + close + "<span style='color:blue;font-size:24px'>f" + close, SpanSize(0));
        Add(cases, "R15-07 clear only the selected color inside a size span extending into plain text",
            red + "hello " + size + "wo«rld" + close + close + " plain»",
            red + "hello " + size + "wo" + close + close + "«" + size + "rld" + close + "» plain", Span(null));
        Add(cases, "R15-07 reset only the selected size inside a color span extending into plain text",
            red + "hello " + size + "wo«rld" + close + close + " plain»",
            red + "hello " + size + "wo" + close + "«rld»" + close + " plain", SpanSize(0));
        Add(cases, "R15-07 clear inherited and overriding color only in the selection",
            red + "hello " + blue + "wo«rl»d" + close + close,
            red + "hello " + blue + "wo" + close + close + "«rl»" + red + blue + "d" + close + close, Span(null));

        const string backgroundAndSize = "<span style='background-color:#ff0;font-size:20px'>";
        string nested = red + backgroundAndSize + "word" + close + close;
        Add(cases, "R15-13 ending color keeps nested size on the next word", nested + " ‸",
            nested + " " + backgroundAndSize + "next‸" + close, ClosedSpaceTyping("color"));
    }

    static void AddRound16ListPasteCases(List<CommandCase> cases) {
        foreach (bool plain in new[] { false, true }) {
            foreach (bool attached in new[] { false, true }) {
                foreach (string prefix in new[] { "- ", "1. ", "- [ ] ", "> " }) {
                    string second = prefix == "1. " ? "2. " : prefix;
                    string third = prefix == "1. " ? "3. " : prefix;
                    Add(cases, "R16-02/S16-03 empty prefix " + prefix + " plain=" + plain + " attached=" + attached,
                        prefix + "‸", prefix + "a\n" + second + "b\n" + third + "c‸", MultilinePaste("a\nb\nc", plain, attached));
                }
                Add(cases, "R16-02 trailing newline keeps suffix in the list plain=" + plain + " attached=" + attached,
                    "- x‸yz", "- xa\r\n- ‸yz", MultilinePaste("a\r\n", plain, attached, "\r\n"));
                Add(cases, "R16-03 ordered paste renumbers its run plain=" + plain + " attached=" + attached,
                    "1. first‸\n2. next\n\n1. unrelated", "1. firsta\n2. b\n3. c‸\n4. next\n\n5. unrelated",
                    MultilinePaste("a\nb\nc", plain, attached));
                Add(cases, "R19-05 selected bullet body is replaced plain=" + plain + " attached=" + attached,
                    "- «old item»", "- new 1\n- new 2‸", SelectedListPaste("- new 1\n- new 2", plain, attached, false));
                Add(cases, "R19-05 selected bullet bodies are replaced plain=" + plain + " attached=" + attached,
                    "- «old 1\n- old 2»\n- next", "- new 1\n- new 2‸\n- next",
                    SelectedListPaste("- new 1\n- new 2", plain, attached, false));
                Add(cases, "R19-05 verbatim selection is not treated as a list plain=" + plain + " attached=" + attached,
                    "```\n- «old»\n```", null, SelectedListPaste("- new 1\n- new 2", plain, attached, false));
                Add(cases, "R19-05 selected ordered body renumbers next plain=" + plain + " attached=" + attached,
                    "3. «old»\n4. next", "3. new 1\n4. new 2‸\n5. next",
                    SelectedListPaste("1. new 1\n2. new 2", plain, attached, false));
                Add(cases, "R19-05 selected ordered bodies renumber next plain=" + plain + " attached=" + attached,
                    "1. «old 1\n2. old 2»\n3. next", "1. new 1\n2. new 2‸\n3. next",
                    SelectedListPaste("1. new 1\n2. new 2", plain, attached, false));
                Add(cases, "R19-05 quoted task list replaces selected item plain=" + plain + " attached=" + attached,
                    "> - «old»", "> - [x] new\n> - [ ] next‸",
                    SelectedListPaste("- [x] new\n- [ ] next", plain, attached, false));
                Add(cases, "R19-05 partial selection keeps ordinary paste plain=" + plain + " attached=" + attached,
                    "- o«ld»", null, SelectedListPaste("- new 1\n- new 2", plain, attached, false));
                Add(cases, "R19-05 unstructured single line is not treated as list plain=" + plain + " attached=" + attached,
                    "3. «old»", null, SelectedListPaste("2026. 12. 6.", plain, attached, false));
                Add(cases, "R19-05 structured single item replaces marker plain=" + plain + " attached=" + attached,
                    "3. «old»\n8. next", "3. new‸\n4. next", SelectedListPaste("1. new", plain, attached, true));
                Add(cases, "S18-04 numbered list replaces empty numbered item plain=" + plain + " attached=" + attached,
                    "1. ‸", "1. Apples\n2. Pears‸", MultilinePaste("1. Apples\n2. Pears", plain, attached));
                Add(cases, "S18-04 numbered list continues destination run plain=" + plain + " attached=" + attached,
                    "1. a\n2. b\n3. ‸\n4. x", "1. a\n2. b\n3. Apples\n4. Pears‸\n5. x", MultilinePaste("1. Apples\n2. Pears", plain, attached));
                Add(cases, "S18-04 bullet list replaces empty item plain=" + plain + " attached=" + attached,
                    "- ‸", "- a\n- b‸", MultilinePaste("- a\n- b", plain, attached));
                Add(cases, "S18-04 quoted list keeps quote plain=" + plain + " attached=" + attached,
                    "> 1. ‸", "> 1. Apples\n> 2. Pears‸", MultilinePaste("1. Apples\n2. Pears", plain, attached));
                Add(cases, "S18-04 single list item replaces marker plain=" + plain + " attached=" + attached,
                    "1. ‸", "1. Apples‸", MultilinePaste("1. Apples", plain, attached));
                Add(cases, "S18-04 single list item renumbers next plain=" + plain + " attached=" + attached,
                    "3. ‸\n8. x", "3. Apples‸\n4. x", MultilinePaste("1. Apples", plain, attached));
                Add(cases, "S18-04 preserves pasted task kind plain=" + plain + " attached=" + attached,
                    "1. ‸", "- [x] a\n- [ ] b‸", MultilinePaste("- [x] a\n- [ ] b", plain, attached));
                Add(cases, "S18-04 preserves pasted bullet and nesting in quote plain=" + plain + " attached=" + attached,
                    ">   * ‸", ">   - a\n>     - child\n>   - b‸", MultilinePaste("- a\n  - child\n- b", plain, attached));
                Add(cases, "S18-04 ordered child keeps nesting and run plain=" + plain + " attached=" + attached,
                    "3. ‸\n4. x", "3. a\n   - child\n4. b‸\n5. x", MultilinePaste("1. a\n   - child\n2. b", plain, attached));
                Add(cases, "S18-04 last pasted child renumbers following item plain=" + plain + " attached=" + attached,
                    "3. ‸\n4. x", "3. a\n   - child‸\n4. x", MultilinePaste("1. a\n   - child", plain, attached));
                Add(cases, "S18-04 wider pasted number retains its child plain=" + plain + " attached=" + attached,
                    "9. ‸\n10. x", "9. a\n10. b\n    - child‸\n11. x", MultilinePaste("1. a\n2. b\n   - child", plain, attached));
                Add(cases, "S18-04 narrower pasted number retains its child plain=" + plain + " attached=" + attached,
                    "3. ‸\n4. x", "3. a\n   - child‸\n4. x", MultilinePaste("10. a\n    - child", plain, attached));
                Add(cases, "S19-02 plain-text single line keeps a date literal plain=" + plain + " attached=" + attached,
                    "3. ‸", "3. 2026\\. 12. 6.‸", ClassifiedListPaste("2026. 12. 6.", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                Add(cases, "S20-01 trailing newline plain date remains literal plain=" + plain + " attached=" + attached,
                    "3. ‸", "3. 2026\\. 12. 6.\n‸", ClassifiedListPaste("2026. 12. 6.\n", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                Add(cases, "S20-01 literal MDNote date remains literal plain=" + plain + " attached=" + attached,
                    "3. ‸", "3. 2026\\. 12. 6.‸", ClassifiedListPaste("2026. 12. 6.", plain, attached, !plain, true, MarkdownClipboard.PayloadKind.Literal.WithPlainText("2026. 12. 6."), false));
                Add(cases, "S20-01 literal MDNote date with newline remains literal plain=" + plain + " attached=" + attached,
                    "3. ‸", "3. 2026\\. 12. 6.\n‸", ClassifiedListPaste("2026. 12. 6.\n", plain, attached, !plain, true, MarkdownClipboard.PayloadKind.Literal, false));
                Add(cases, "S20-01 real two-line list still replaces marker plain=" + plain + " attached=" + attached,
                    "3. ‸", "3. apples\n4. pears‸", ClassifiedListPaste("1. apples\n2. pears", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                const string date = "2026. 12. 6.", dates = date + "\n2026. 12. 7.";
                string variant = " plain=" + plain + " attached=" + attached;
                Add(cases, "S21-01 own BlockMarkdown single date fragment keeps its year" + variant,
                    "3. ‸", "3. " + (plain ? "2026\\. 12. 6." : date) + "‸", ClassifiedListPaste(date, plain, attached, !plain, true, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                string literalDates = "2026\\. 12. 6.\n4. 2026\\. 12. 7.";
                Add(cases, "S21-01 own BlockMarkdown date fragment does not replace the first marker or escape the second line" + variant,
                    "3. ‸", "3. " + (plain ? literalDates : dates) + "‸", ClassifiedListPaste(dates, plain, attached, !plain, true, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                Add(cases, "S21-01 own Literal two-line dates keep both years" + variant,
                    "3. ‸", "3. " + literalDates + "‸", ClassifiedListPaste(dates, plain, attached, !plain, true, MarkdownClipboard.PayloadKind.Literal, false));
                if (!plain) {
                    Add(cases, "S22-01 own Literal dates keep their years and shift the next item by one" + variant,
                        "1. ‸\n2. Next", "1. 2026\\. 12. 6.\n2. 2026\\. 12. 7.‸\n3. Next",
                        ClassifiedListPaste(dates, false, attached, true, true, MarkdownClipboard.PayloadKind.Literal, false));
                    Add(cases, "S22-01 own unflagged BlockMarkdown keeps the second ordered marker as Markdown" + variant,
                        "1. ‸\n2. Next", "1. " + dates + "‸\n2027. Next",
                        ClassifiedListPaste(dates, false, attached, true, true, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                    Add(cases, "R23-01 own BlockMarkdown heading in an empty quote stays Markdown" + variant,
                        "> ‸", "> ## Summary‸",
                        ClassifiedListPaste("## Summary", false, attached, true, true, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                    Add(cases, "R23-01 own BlockMarkdown bullet in an empty item stays Markdown" + variant,
                        "- ‸", "- Todo:\n- Milk‸",
                        ClassifiedListPaste("Todo:\n- Milk", false, attached, true, true, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                    Add(cases, "R23-03 both literal dates in an empty quote stay text" + variant,
                        "> ‸", "> 2026\\. 12. 7.\n> 2026\\. 12. 8.‸",
                        ClassifiedListPaste("2026. 12. 7.\n2026. 12. 8.", false, attached, true, true, MarkdownClipboard.PayloadKind.Literal, false));
                    Add(cases, "R23-03 an inline fragment in an empty quote does not start an ordered item" + variant,
                        "> ‸", "> 2026\\) Notes‸",
                        ClassifiedListPaste("2026) Notes", false, attached, true, true, MarkdownClipboard.PayloadKind.InlineMarkdown, false));
                    Add(cases, "S22-01 external ordered list still shifts the following item" + variant,
                        "1. ‸\n2. Next", "1. a\n2. b‸\n3. Next",
                        ClassifiedListPaste("1. a\n2. b", false, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                    Add(cases, "S22-01 quoted literal lines keep heading markers as text" + variant,
                        "> ‸", "> \\# a\n> \\# b‸",
                        ClassifiedListPaste("# a\n# b", false, attached, true, true, MarkdownClipboard.PayloadKind.Literal, false));
                    Add(cases, "S22-01 non-list block markers stay visible as continued items" + variant,
                        "1. ‸\n2. Next", "1. \\# head\n2. \\- bullet\n3. \\> quote\n4. \\```text\n5. \\---‸\n6. Next",
                        ClassifiedListPaste("# head\n- bullet\n> quote\n```text\n---", false, attached, true, true, MarkdownClipboard.PayloadKind.Literal, false));
                }
                if (plain) Add(cases, "R21-01 plain list paste escapes block markers in item bodies and lines" + variant,
                    "- ‸", "- a\n- \\# b\n\\> c‸", ClassifiedListPaste("- a\n- # b\n> c", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
                Add(cases, "S21-01 own flagged list replaces marker and adopts its number" + variant,
                    "3. ‸", "3. apples\n4. pears‸", ClassifiedListPaste("1. apples\n2. pears", plain, attached, !plain, true,
                        MarkdownClipboard.PayloadKind.BlockMarkdown.WithStartsWithList(true), false));
                Add(cases, "S20-01 selected item rejects plain single line with newline plain=" + plain + " attached=" + attached,
                    "3. «old»", null, ClassifiedSelectedListPaste("2026. 12. 6.\n", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown));
                Add(cases, "S20-01 selected item rejects single-line literal with newline plain=" + plain + " attached=" + attached,
                    "3. «old»", null, ClassifiedSelectedListPaste("2026. 12. 6.\n", plain, attached, !plain, true, MarkdownClipboard.PayloadKind.Literal));
                Add(cases, "S18-04 CRLF list plain=" + plain + " attached=" + attached,
                    "- [ ] ‸", "* a\r\n* b‸", MultilinePaste("* a\r\n* b", plain, attached, "\r\n"));
                Add(cases, "S18-04 nonempty item retains its marker plain=" + plain + " attached=" + attached,
                    "1. x‸", "1. x1. a\n2. b‸", MultilinePaste("1. a\n2. b", plain, attached));
                Add(cases, "S17-01 numbered paste ending in a child bullet renumbers the rest plain=" + plain + " attached=" + attached,
                    "1. a‸\n2. b\n   - child\n3. c", "1. a\n2. x\n   - sub‸\n3. b\n   - child\n4. c",
                    MultilinePaste("\n2. x\n   - sub", plain, attached));
                Add(cases, "S17-01 widened following marker keeps its child plain=" + plain + " attached=" + attached,
                    "8. a‸\n9. b\n   - child", "8. a\n9. x\n   - sub‸\n10. b\n    - child",
                    MultilinePaste("\n9. x\n   - sub", plain, attached));
            }
            Add(cases, "R16-03 ordered paste after a cross-line replacement plain=" + plain,
                "1. «old\n2. gone»tail\n3. next", "1. a\n2. b\n3. c‸tail\n4. next",
                ReplaceAcrossLines("a\nb\nc", plain, "\n", false));
            foreach (bool hidden in new[] { false, true }) {
                foreach (string newline in new[] { "\n", "\r\n" }) {
                    string input = "1. «First" + newline + "2. Second»" + newline + "3. Third" + newline + "4. Fourth";
                    string label = " plain=" + plain + " hidden=" + hidden + " crlf=" + (newline.Length == 2);
                    Add(cases, "R18-03 single-line replacement renumbers following items" + label, input,
                        "1. Updated‸" + newline + "2. Third" + newline + "3. Fourth",
                        ReplaceAcrossLines("Updated", plain, newline, hidden));
                    Add(cases, "R18-03 multiline replacement renumbers following items" + label, input,
                        "1. Updated" + newline + "2. More‸" + newline + "3. Third" + newline + "4. Fourth",
                        ReplaceAcrossLines("Updated" + newline + "More", plain, newline, hidden));
                    if (!plain) Add(cases, "R18-03 replacement ending with child renumbers following items" + label, input,
                        "1. Updated" + newline + "   - detail‸" + newline + "2. Third" + newline + "3. Fourth",
                        ReplaceAcrossLines("Updated" + newline + "   - detail", plain, newline, hidden));
                    else Add(cases, "R18-03 plain replacement keeps the child nested and renumbers" + label,
                        "1. «First" + newline + "2. Second»" + newline + "7. Third",
                        "1. Updated" + newline + "   - detail‸" + newline + "2. Third",
                        ReplaceAcrossLines("Updated" + newline + "   - detail", plain, newline, hidden));
                }
            }
        }
        Add(cases, "S20-01 CRLF endings do not make a single line into a list", "3. ‸", "3. 2026\\. 12. 6.\r\n\r\n‸",
            ClassifiedListPaste("2026. 12. 6.\r\n\r\n", false, false, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false, "\r\n"));
        Add(cases, "S20-01 literal insertion skips even a two-line list", "3. ‸", null,
            delegate(TextDocument document, int start, int length) {
                string payload = "1. apples\n2. pears";
                bool allowed = MainWindow.ListPasteAllowed(payload, true, false, MarkdownClipboard.PayloadKind.BlockMarkdown, true);
                return OnlyListReplacement(document, start, MainWindow.PlanContainerPaste(document, null, start, length, payload, "\n", false, allowed, false));
            });
        Add(cases, "S20-01 structured single item with newline replaces marker", "3. ‸", "3. apples\n‸",
            ClassifiedListPaste("1. apples\n", false, false, true, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
        Add(cases, "R19-05 CRLF replacement and renumber undo and redo together",
            "3. «old 1\r\n4. old 2»\r\n9. next", "3. new 1\r\n4. new 2‸\r\n5. next",
            SelectedListPasteUndo("1. new 1\r\n2. new 2", false, false, "\r\n"));
        Add(cases, "R19-05 selection and renumber undo and redo together",
            "3. «old»\n4. next", "3. new 1\n4. new 2‸\n5. next",
            SelectedListPasteUndo("1. new 1\n2. new 2", false, true, "\n"));
        Add(cases, "R18-03 selection replacement and renumber undo and redo together",
            "1. «First\n2. Second»\n3. Third", "1. Updated‸\n2. Third",
            ReplaceAcrossLinesUndo("Updated", false));
        Add(cases, "R18-03 child replacement and renumber undo and redo together",
            "1. «First\n2. Second»\n3. Third", "1. Updated\n   - detail‸\n2. Third",
            ReplaceAcrossLinesUndo("Updated\n   - detail", false));
        Add(cases, "R18-03 quoted replacement ending with child renumbers the next item",
            "> 1. «First\n> 2. Second»\n> 3. Third", "> 1. Updated\n>    - detail‸\n> 2. Third",
            ReplaceAcrossLines("Updated\n   - detail", false));
        Add(cases, "R16-02 newline at the end does not create an empty marker",
            "- x‸", "- xa\n- b\n‸", MultilinePaste("a\nb\n", false, true));
        Add(cases, "R16-03 quoted ordered paste balances formatting and renumbers",
            "> 1. **x‸yz**\n> 2. next", "> 1. **xa**\n> 2. **b**\n> 3. **c‸yz**\n> 4. next",
            MultilinePaste("a\nb\nc", false, true));
        Add(cases, "R16-02 trailing newline keeps a styled suffix in the list",
            "- **x‸yz**", "- **xa**\n- **‸yz**", MultilinePaste("a\n", false, true));
        Add(cases, "Pasted bullet replaces ordered continuation",
            "1. first‸", "1. firsttail\n- bullet\n- plain one\n- plain two‸", MultilinePaste("tail\n- bullet\nplain one\nplain two", false, true));
        Add(cases, "Pasted bullet replaces task continuation",
            "- [ ] first‸", "- [ ] firsttail\n- bullet\n- plain‸", MultilinePaste("tail\n- bullet\nplain", false, true));
        Add(cases, "Pasted bullet keeps quote container",
            "> 1. first‸", "> 1. firsttail\n> - bullet\n> - plain‸", MultilinePaste("tail\n- bullet\nplain", false, true));
        Add(cases, "fb18r10-3 trailing newline after rule keeps bullet suffix in list",
            "- x‸yz", "- xa\n- - -\n- ‸yz", MultilinePaste("a\n- - -\n", false, true));
        Add(cases, "fb18r10-3 trailing newline after rule keeps styled suffix in list",
            "- **x‸yz**", "- **xa**\n- - -\n- **‸yz**", MultilinePaste("a\n- - -\n", false, true));
        Add(cases, "fb18r10-3 padded rule before styled suffix keeps suffix in list",
            "- **x‸yz**", "- **xa**\n- - -\n- **‸yz**", MultilinePaste("a\n- - -", false, true));
        Add(cases, "fb18r10-3 quoted styled suffix after rule avoids double quote",
            "> - **x‸yz**", "> - **xa**\n> - - -\n> - **‸yz**", MultilinePaste("a\n- - -\n", false, true));
        Add(cases, "fb18r10-3 ordered suffix after rule starts at 1 and renumbers next",
            "1. x‸yz\n2. next", "1. xa\n- - -\n1. ‸yz\n2. next", MultilinePaste("a\n- - -\n", false, true));
        Add(cases, "fb18r10-3 ordered suffix after pasted new list continues numbering",
            "1. x‸yz", "1. xa\n- - -\n1. b\n2. ‸yz", MultilinePaste("a\n- - -\n1. b\n", false, true));
        Add(cases, "fb18r11-3 ordered suffix after rule preserves number across child item",
            "1. x‸yz\n2. next", "1. xa\n- - -\n1. b\n   - child\n2. ‸yz\n3. next", MultilinePaste("a\n- - -\n1. b\n   - child\n", false, true));
        Add(cases, "fb18r11-3 quoted ordered suffix after rule preserves number across child item",
            "> 1. x‸yz", "> 1. xa\n> - - -\n> 1. b\n>    - child\n> 2. ‸yz", MultilinePaste("a\n- - -\n1. b\n   - child\n", false, true));
        Add(cases, "fb18r11-3 ordered suffix after rule preserves number across indented continuation",
            "1. x‸yz", "1. xa\n- - -\n1. b\n   continued\n2. ‸yz", MultilinePaste("a\n- - -\n1. b\n   continued\n", false, true));
        Add(cases, "fb18r11-3 ordered suffix after rule resets on top-level paragraph",
            "1. x‸yz", "1. xa\n- - -\n1. b\nplain\n1. ‸yz", MultilinePaste("a\n- - -\n1. b\nplain\n", false, true));
        Add(cases, "fb18r12-sol2 second indented rule after resumed ordered item resets suffix",
            "1. x‸yz", "1. xa\n- - -\n8. parent\n   * * *\n1. ‸yz", MultilinePaste("a\n- - -\n8. parent\n   * * *\n", false, true));
        Add(cases, "fb18r12-neon2 column-0 quote after resumed ordered item resets suffix",
            "1. x‸yz", "1. xa\n- - -\n1. b\n> quote\n1. ‸yz", MultilinePaste("a\n- - -\n1. b\n> quote\n", false, true));
        Add(cases, "fb18r12-neon2 deeper quote after quoted resumed ordered item resets suffix",
            "> 1. x‸yz", "> 1. xa\n> - - -\n> 1. b\n> >> deep\n> 1. ‸yz", MultilinePaste("a\n> - - -\n> 1. b\n>> deep\n", false, true));
        Add(cases, "fb18r12-c2 indented child quote preserves quoted resumed ordered suffix",
            "> 1. x‸yz", "> 1. xa\n> - - -\n> 1. b\n>    > child\n> 2. ‸yz", MultilinePaste("a\n- - -\n1. b\n   > child\n", false, true));
        Add(cases, "fb18r12-c2 indented child quote preserves unquoted resumed ordered suffix",
            "1. x‸yz", "1. xa\n- - -\n1. b\n   > child\n2. ‸yz", MultilinePaste("a\n- - -\n1. b\n   > child\n", false, true));
        Add(cases, "fb18r12-neon3 indented 3-space rule breaks continuing ordered list",
            "1. x‸yz", "1. xa\n   ---\nb‸yz", MultilinePaste("a\n   ---\nb", false, true));
        Add(cases, "R16-03 existing pasted number is preserved and the next item follows it",
            "1. x‸\n2. next", "1. xa\n2. b‸\n3. next", MultilinePaste("a\n2. b", false, false));
        Add(cases, "R16-03 a widened numbered marker keeps its child",
            "9) x‸\n   - child\n10) next", "9) xa\n10) b\n11) c‸\n    - child\n12) next",
            MultilinePaste("a\nb\nc", false, false));
        Add(cases, "S22-01 existing ordered marker alone cannot trigger paste renumbering",
            "1. a‸\n9. Next", "1. ab‸\n9. Next", RawNumberedPaste("b", "2. "));
        Add(cases, "S22-01 continuation and blank alone cannot trigger paste renumbering",
            "1. a‸\n9. Next", "1. a\n   continuation\n‸\n9. Next", RawNumberedPaste("\n   continuation\n", "2. "));
        Add(cases, "S23-02 literal lines over several numbered items renumber the rest",
            "1. «a\n2. b\n3. c»\n4. d", "1. One\n2. Two‸\n3. d",
            ReplaceAcrossLines("One\nTwo", false, literalPayload: true));
        foreach (bool hidden in new[] { false, true }) {
            Add(cases, "R23-02 deletion through the start of a numbered item renumbers the rest hidden=" + hidden,
                "1. al«pha\n2. beta\n»3. gamma\n4. delta", "1. alX‸3. gamma\n2. delta",
                ReplaceAcrossLines("X", false, hideMarkers: hidden));
            Add(cases, "R23-02 deletion through a child bullet renumbers the rest hidden=" + hidden,
                "1. al«pha\n2. beta\n   - child»\n3. gamma\n4. delta", "1. alX‸\n2. gamma\n3. delta",
                ReplaceAcrossLines("X", false, hideMarkers: hidden));
        }
        Add(cases, "S17-01 pasted continuation and blank retain the list run",
            "1. a‸\n2. b", "1. a\n2. x\n   continuation\n\n   - sub‸\n3. b",
            RawNumberedPaste("\n2. x\n   continuation\n\n   - sub", "2. "));
        Add(cases, "S17-01 item-level paragraph breaks the list run",
            "1. a‸\n2. b", "1. a\n2. x\nparagraph‸\n2. b",
            RawNumberedPaste("\n2. x\nparagraph", "2. "));
        Add(cases, "S17-01 replacing through a child still finds the next sibling",
            "1. a«old\n   - removed»\n2. b", "1. a\n2. x\n   - sub‸\n3. b",
            RawNumberedPaste("\n2. x\n   - sub", "2. "));
        Add(cases, "S17-01 CRLF child bullet renumbers the rest",
            "1. a‸\r\n2. b", "1. a\r\n2. x\r\n   - sub‸\r\n3. b",
            RawNumberedPaste("\r\n2. x\r\n   - sub", "2. "));
        Add(cases, "S17-01 insufficient child indentation breaks the list run",
            "1. a‸\n2. b", "1. a\n2. x\n  - sub‸\n2. b",
            RawNumberedPaste("\n2. x\n  - sub", "2. "));
        Add(cases, "S17-01 quoted child bullet renumbers the rest",
            "> 1. a‸\n> 2. b", "> 1. a\n> 2. x\n>    - sub‸\n> 3. b",
            MultilinePaste("\n2. x\n   - sub", false, false));
    }

    static void AddDeferredPasteCases(List<CommandCase> cases) {
        foreach (bool attached in new[] { false, true }) foreach (bool plain in new[] { false, true }) {
            string label = " plain=" + plain + " attached=" + attached;
            Add(cases, "S18-01 existing children follow pasted parent width" + label,
                "9. Existing‸\n   - old child\n10. Next", "9. Existing\n10. Added\n    - new child‸\n    - old child\n11. Next",
                MultilinePaste("\n10. Added\n    - new child", plain, attached));
            Add(cases, "S19-03 empty item replacement keeps existing child" + label,
                "9. ‸\n   - old child\n10. Next", "9. First\n10. Second‸\n    - old child\n11. Next",
                MultilinePaste("1. First\n2. Second", plain, attached));
            Add(cases, "R21-06 loose list stays in one quote" + label, "> - ‸", "> - First\n>\n> - Second‸",
                MultilinePaste("- First\n\n- Second", plain, attached));
            Add(cases, "R22-05 quoted list uses destination depth" + label, "- ‸", "- alpha\n- beta‸",
                MultilinePaste("> - alpha\n> - beta", plain, attached));
            Add(cases, "R22-05 quoted list replaces selected body" + label, "> - «old»", "> - alpha\n> - beta‸",
                MultilinePaste("> - alpha\n> - beta", plain, attached));
            Add(cases, "R22-08 numbered prose stays text in quote" + label, "> ‸", "> 1\\. Note‸",
                ClassifiedListPaste("1. Note", plain, attached, false, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false));
        }
        Add(cases, "R22-08 numbered prose below an existing list", "1. First item\n‸", "1. First item\n5\\. Final note‸",
            delegate(TextDocument d, int start, int length) {
                string value = MainWindow.PlainPasteWithContext(d, start, length, "5. Final note");
                var result = new CommandResult { SelectionStart = start + value.Length };
                result.Add(start, length, value);
                return result;
            });
        foreach (string payload in new[] { null, "a|b" }) {
            const string table = "| A | B |\n| --- | --- |\n";
            Add(cases, "R15-05 partial cell pair " + (payload ?? "Enter"), table + "| he«llo **wo»rld** | next |",
                table + (payload == null ? "| he<br>‸**rld** | next |" : "| hea\\|b‸**rld** | next |"),
                delegate(TextDocument d, int start, int length) {
                    var cells = MarkdownTableCommands.CellsAt(d, start);
                    return payload == null ? MarkdownTableCommands.EnterInCell(d, start, length, cells)
                        : MarkdownTableCommands.PasteInCell(d, start, length, payload, cells);
                });
        }
        Add(cases, "R24-03 armed cell pipe stays content",
            "| A | B |\n| --- | --- |\n| he‸llo | world |", "| A | B |\n| --- | --- |\n| he<strong>\\|‸</strong>llo | world |",
            delegate(TextDocument d, int start, int length) {
                string tail;
                string text = MainWindow.ArmedCellTypingText(d, start, "**", "|", "**", MarkdownTableCommands.CellsAt(d, start), out tail);
                return MarkdownCommands.WrapTyped(d, start, "**", "**" + tail, text);
            });
        Add(cases, "ordered Enter does not renumber a different delimiter run", "8. here‸\n7) separate", "8. here\n9. ‸\n7) separate",
            (d, start, length) => MarkdownStructuralInput.Enter(d, start, length));
        Add(cases, "S18-02 italic fragment stays italic against bold closer", "**abc‸**", null,
            delegate(TextDocument d, int start, int length) {
                string line = d.GetText(0, d.TextLength);
                string text = MarkdownInlineSpans.RepairPastedEmphasis(line, start, start, "*x*", false);
                string result = line.Insert(start, text);
                return MarkdownLivePreview.InlineTokens(result).Exists(token =>
                    (token.Kind == MarkdownLivePreview.InlineTokenKind.Emphasis ||
                    (token.Kind == MarkdownLivePreview.InlineTokenKind.Html && token.Tag != null && token.Tag.Name == "em")) &&
                    result.Substring(token.BodyStart, token.BodyEnd - token.BodyStart) == "x") ? null : new CommandResult();
            });
        Add(cases, "S18-06 pasted strong keeps punctuation bold at word edge", "release‸", "release<strong>(draft)</strong>‸",
            delegate(TextDocument d, int start, int length) {
                string text = MarkdownInlineSpans.RepairPastedEmphasis(d.GetText(0, d.TextLength), start, start, "**(draft)**", false);
                var result = new CommandResult { SelectionStart = start + text.Length };
                result.Add(start, 0, text);
                return result;
            });
    }

    static void AddRound24BoundaryCases(List<CommandCase> cases) {
        foreach (string block in new[] {
            "```js\nlet x = 1;\n```\nAfter",
            "| A | B |\n| --- | --- |\n| 1 | 2 |",
            "$$\nx = 1\n$$\nAfter",
            "<table>\n<tr><td>A</td></tr>\n</table>\nAfter"
        }) {
            Add(cases, "R24-01 typed replacement " + block[0], "«Intro\n»" + block, "New‸\n" + block, ReplaceAcrossLines("New", false, guardOnly: true));
            Add(cases, "R24-01 single-line paste " + block[0], "In«tro\n»" + block, "InNew‸\n" + block, ReplaceAcrossLines("New", false, guardOnly: true));
            Add(cases, "R24-01 multiline paste " + block[0], "«Intro\n»" + block, "New\nMore‸\n" + block, ReplaceAcrossLines("New\nMore", false, guardOnly: true));
            Add(cases, "R24-01 delete from mid-line " + block[0], "In«tro\n»" + block, "In‸\n" + block, ReplaceAcrossLines("", false, guardOnly: true));
        }
        Add(cases, "R24-01 CRLF delimiter-only selection is refused", "Intro«\r\n»```js\r\nx\r\n```", null, ReplaceAcrossLines("", false, "\r\n", guardOnly: true));
        foreach (bool hideMarkers in new[] { false, true }) {
            bool hidden = hideMarkers;
            Add(cases, "R24-01 delete whole code row inside fence hidden=" + hidden,
                "```\n«a\n»b\n```\n", "```\n‸b\n```\n",
                delegate(TextDocument document, int start, int length) {
                    string before = document.Text;
                    var editor = new SourceEditor { Document = new TextDocument(before) };
                    using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                        FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hidden })) {
                        editor.Select(start, length);
                        var outcome = session.TryGuardedReplace(start, length, string.Empty, MarkdownLivePreview.EditOrigin.Delete);
                        if (outcome == MarkdownLivePreview.GuardOutcome.Refused) return null;
                        if (outcome == MarkdownLivePreview.GuardOutcome.PassThrough)
                            editor.TextArea.Selection.ReplaceSelectionWithText(string.Empty);
                        if (editor.Document.Text != before.Remove(start, length)) return null;
                        var result = new CommandResult { SelectionStart = editor.CaretOffset, SelectionLength = editor.SelectionLength };
                        result.Add(start, length, string.Empty);
                        return result;
                    }
                });
        }
    }
    static void AddRound25BoundaryCases(List<CommandCase> cases) {
        foreach (bool hidden in new[] { false, true }) {
            foreach (string newline in new[] { "\n", "\r\n" }) {
                foreach (string block in new[] {
                    "```js\nx\n```", "| A |\n| --- |\n| 1 |", "$$\nx\n$$",
                    "<table>\n<tr><td>A</td></tr>\n</table>", "<pre>\nx\n</pre>", "<details>\nx\n</details>"
                }) {
                    string tail = block.Replace("\n", newline);
                    int caretInTail = hidden && block.StartsWith("```", StringComparison.Ordinal)
                        ? tail.IndexOf(newline, StringComparison.Ordinal) + newline.Length
                        : block.StartsWith("|", StringComparison.Ordinal) ? 2 : 0;
                    string caretTail = tail.Insert(caretInTail, "‸");
                    string label = " block=" + block.Substring(0, Math.Min(block.IndexOf('\n'), 12)) + " hidden=" + hidden + " crlf=" + (newline.Length == 2);
                    Add(cases, "R25-02 blank typing" + label, "before" + newline + "«" + newline + "»" + tail,
                        "before" + newline + "X‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.Typing, "X", hidden));
                    Add(cases, "R25-02 blank delete" + label, "before" + newline + "«" + newline + "»" + tail,
                        "before" + newline + caretTail, Round25Edit(MarkdownLivePreview.EditOrigin.Delete, "", hidden));
                    Add(cases, "R25-02 whole-line delete" + label, "«Intro" + newline + "»" + tail,
                        caretTail, Round25Edit(MarkdownLivePreview.EditOrigin.Delete, "", hidden));
                    Add(cases, "R25-02 whole-line cut" + label, "«Intro" + newline + "»" + tail,
                        caretTail, Round25Edit(MarkdownLivePreview.EditOrigin.Cut, "", hidden));
                    Add(cases, "R25-02 IME clear and commit" + label, "before" + newline + "«" + newline + "»" + tail,
                        "before" + newline + "한‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.ImeStartComposition, "한", hidden));
                    Add(cases, "R25-02 IME whole-line clear and commit" + label, "«Intro" + newline + "»" + tail,
                        "한‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.ImeStartComposition, "한", hidden));
                    Add(cases, "R25-02 newline-only paste" + label, "Intro«" + newline + "»" + tail,
                        "IntroX‸" + newline + tail, Round25Paste("X", hidden));
                    Add(cases, "R25-02 newline-only delete is a no-op" + label, "Intro«" + newline + "»" + tail,
                        "Intro‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.Delete, "", hidden));
                    Add(cases, "R25-02 newline-only typing" + label, "Intro«" + newline + "»" + tail,
                        "IntroX‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.Typing, "X", hidden));
                    Add(cases, "R25-09 date replacement" + label, "«Intro" + newline + "»" + tail,
                        "2026-12-06‸" + newline + tail, Round25Edit(MarkdownLivePreview.EditOrigin.DateTime, "2026-12-06", hidden));
                }
                foreach (string[] sample in new[] {
                    new[] { "```js\nlet a = 1;\n", "let b = 2;", "```\nAfter" },
                    new[] { "$$\na\n", "b", "$$\nAfter" },
                    new[] { "before\n", "last", "<pre>\nx\n</pre>" },
                    new[] { "<pre>\n", "old line", "</pre>\n\n## Next" },
                    new[] { "<details>\n<summary>S</summary>\n", "body", "</details>\nAfter" },
                    new[] { "---\n", "title: My Note", "---\n\nBody" },
                    new[] { "메모: ", "이전", "<pre>a < b</pre>" }
                }) {
                    string before = sample[0].Replace("\n", newline), tail = sample[2].Replace("\n", newline);
                    string label = " boundary=" + sample[2].Substring(0, 3) + " hidden=" + hidden + " crlf=" + (newline.Length == 2);
                    Add(cases, "R25-01 typing before delimiter" + label,
                        before + "«" + sample[1] + newline + "»" + tail, before + "new‸" + newline + tail,
                        Round25Edit(MarkdownLivePreview.EditOrigin.Typing, "new", hidden));
                    Add(cases, "R25-01 paste before delimiter" + label,
                        before + "«" + sample[1] + newline + "»" + tail, before + "new‸" + newline + tail,
                        Round25Paste("new", hidden));
                }
            }
        }
    }
    static Func<TextDocument,int,int,CommandResult> Round25Edit(MarkdownLivePreview.EditOrigin origin, string text, bool hidden) {
        return delegate(TextDocument document, int start, int length) {
            var editor = new SourceEditor { Document = new TextDocument(document.Text) };
            using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hidden })) {
                session.HostCutCopy = delegate { return true; };
                editor.Select(start, length);
                if (origin == MarkdownLivePreview.EditOrigin.ImeStartComposition) {
                    if (editor.GuardedSelectionClear == null || editor.GuardedSelectionClear(start, length) != MarkdownLivePreview.GuardOutcome.Applied) return null;
                    int at = editor.CaretOffset;
                    editor.Document.Insert(at, text);
                    editor.Select(at + text.Length, 0);
                } else {
                    var outcome = session.TryGuardedReplace(start, length, text, origin);
                    if (outcome == MarkdownLivePreview.GuardOutcome.Refused) return null;
                    if (outcome == MarkdownLivePreview.GuardOutcome.PassThrough) {
                        if (editor.TextArea.Selection.IsEmpty) {
                            if (origin == MarkdownLivePreview.EditOrigin.Typing || origin == MarkdownLivePreview.EditOrigin.DateTime)
                                editor.TextArea.Selection.ReplaceSelectionWithText(text);
                        } else editor.TextArea.Selection.ReplaceSelectionWithText(text);
                    }
                }
                var result = new CommandResult { SelectionStart = editor.CaretOffset, SelectionLength = editor.SelectionLength };
                result.Add(0, document.TextLength, editor.Document.Text);
                return result;
            }
        };
    }
    static Func<TextDocument,int,int,CommandResult> Round25Paste(string text, bool hidden) {
        return delegate(TextDocument document, int start, int length) {
            var editor = new SourceEditor { Document = new TextDocument(document.Text) };
            using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hidden })) {
                editor.Select(start, length);
                if (session.PrepareGuardedPaste(start, length) == MarkdownLivePreview.GuardOutcome.Refused) return null;
                editor.TextArea.Selection.ReplaceSelectionWithText(text);
                var result = new CommandResult { SelectionStart = editor.CaretOffset, SelectionLength = editor.SelectionLength };
                result.Add(0, document.TextLength, editor.Document.Text);
                return result;
            }
        };
    }
    static void AddRound24CopyClassCases(List<CommandCase> cases) {
        string[] r24Fragments = { "2026. 12. 7.", "# 1 priority", "> 50% faster", "- verbose" };
        string[] r24Quote = { "2026\\. 12. 7.", "\\# 1 priority", "\\> 50% faster", "\\- verbose" };
        string[] r24List = { "2026\\. 12. 7.", "\\# 1 priority", "\\> 50% faster", "\\- verbose" };
        foreach (bool extend in new[] { false, true }) {
            foreach (bool attached in new[] { false, true }) {
                for (int i = 0; i < r24Fragments.Length; i++) {
                    string fragment = r24Fragments[i];
                    var source = new TextDocument("prefix: " + fragment);
                    bool startsWithList;
                    string copied = MarkdownClipboard.LiveSelection(source, 8, fragment.Length, extend, out startsWithList);
                    var segments = MarkdownPlainText.ClassifySelection(source, 8, fragment.Length, extend);
                    var kind = MarkdownPlainText.SelectionPayloadKind(segments, false, copied).WithStartsWithList(startsWithList);
                    string label = " R24-02 fragment=" + i + " extend=" + extend + " attached=" + attached;
                    Add(cases, "copy classifies inline" + label, "‸", null,
                        delegate(TextDocument document, int start, int length) {
                            return kind == MarkdownClipboard.PayloadKind.InlineMarkdown && !kind.StartsWithList ? null : new CommandResult();
                        });
                    Add(cases, "paste in quote" + label, "> ‸", "> " + r24Quote[i] + "‸", ClassifiedListPaste(copied, false, attached, true, true, kind, false));
                    Add(cases, "paste in bullet" + label, "- ‸", "- " + r24List[i] + "‸", ClassifiedListPaste(copied, false, attached, true, true, kind, false));
                    Add(cases, "paste in numbered item" + label, "1. ‸", "1. " + r24List[i] + "‸", ClassifiedListPaste(copied, false, attached, true, true, kind, false));
                }
                var whole = new TextDocument("# Title");
                bool wholeList;
                string wholeCopy = MarkdownClipboard.LiveSelection(whole, 0, whole.TextLength, extend, out wholeList);
                var wholeSegments = MarkdownPlainText.ClassifySelection(whole, 0, whole.TextLength, extend);
                var wholeKind = MarkdownPlainText.SelectionPayloadKind(wholeSegments, false, wholeCopy).WithStartsWithList(wholeList);
                Add(cases, "R24-02 whole heading remains block extend=" + extend + " attached=" + attached, "> ‸", "> # Title‸", ClassifiedListPaste(wholeCopy, false, attached, true, true, wholeKind, false));
            }
        }
    }
    static void AddRound25PasteCases(List<CommandCase> cases) {
        foreach (int mode in new[] { 0, 1, 2 }) {
            bool attached = mode != 0, hidden = mode == 2;
            string label = " mode=" + mode;
            Add(cases, "R25 plain nested list bodies are literal" + label,
                "- ‸", "- parent\n  - \\*\\*child\\*\\*‸",
                ContainerPaste("- parent\n  - **child**", true, attached, "\n", true, false, hidden));
            Add(cases, "R25 plain nested list after existing text" + label,
                "- note ‸", "- note parent\n  - \\*\\*child\\*\\*‸",
                ContainerPaste("parent\n  - **child**", true, attached, "\n", false, false, hidden));
            Add(cases, "R25 quoted body with extra whitespace guards inline heading" + label,
                ">  ‸", ">  \\# heading‸",
                ContainerPaste("# heading", false, attached, "\n", false, true, hidden));
            Add(cases, "R25 quoted body with extra whitespace guards plain heading" + label,
                ">  ‸", ">  \\# heading‸",
                ContainerPaste("# heading", true, attached, "\n", false, false, hidden));
            Add(cases, "R25 different ordered delimiter keeps its own start" + label,
                "1. Alpha\n2. ‸\n3. Gamma", "1. Alpha\n1) Beta\n2) Delta‸\n3. Gamma",
                ContainerPaste("1) Beta\n2) Delta", false, attached, "\n", true, false, hidden));
            Add(cases, "R25 ordered tail after mixed pasted list" + label,
                "1. ‸\n2. next", "- intro\n1. step one\n2. step two‸\n3. next",
                ContainerPaste("- intro\n1. step one\n2. step two", false, attached, "\n", true, false, hidden));
            Add(cases, "R25 removed ordered item past different list kind" + label,
                "1. «alpha\n- note\n2. beta»\n3. gamma", "1. Updated‸\n2. gamma",
                ContainerPaste("Updated", false, attached, "\n", false, false, hidden));
        }
        Add(cases, "R25 task Enter preserves star", "* [x] ready‸", "* [x] ready\n* [ ] ‸",
            (d, start, length) => MarkdownStructuralInput.Enter(d, start, length));
        Add(cases, "R25 task Enter preserves plus", "+ [x] ready‸", "+ [x] ready\n+ [ ] ‸",
            (d, start, length) => MarkdownStructuralInput.Enter(d, start, length));
        foreach (bool hidden in new[] { false, true }) {
            bool hide = hidden;
            Add(cases, "R25 Enter selection preserves fence boundary hidden=" + hidden,
                "1. «Old\n»```js\nconst x = 1;\n```", "1. \n2. ‸\n```js\nconst x = 1;\n```",
                delegate(TextDocument document, int start, int length) {
                    var editor = new SourceEditor { Document = document };
                    using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                        FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hide })) {
                        int end = session.ProtectedSelectionEnd(start, start + length);
                        return MarkdownStructuralInput.Enter(document, start, end - start);
                    }
                });
        }
    }

    static void AddRound26Cases(List<CommandCase> cases) {
        foreach (string newline in new[] { "\n", "\r\n" }) {
            foreach (int mode in new[] { 0, 1, 2 }) {
                bool attached = mode != 0, hidden = mode == 2;
                string label = " mode=" + mode + " crlf=" + (newline.Length == 2);
                Add(cases, "R26-06 mixed list before ordered siblings" + label,
                    "- ‸" + newline + "1. next", "- intro" + newline + "1. step one" + newline + "2. step two‸" + newline + "3. next",
                    ContainerPaste("- intro\n1. step one\n2. step two", false, attached, newline, true, false, hidden));
                Add(cases, "R26-06 changed ordered delimiter" + label,
                    "1. ‸" + newline + "2) next", "1) alpha" + newline + "2) beta‸" + newline + "3) next",
                    ContainerPaste("1) alpha\n2) beta", false, attached, newline, true, false, hidden));
                Add(cases, "R26-03 whole-line front matter remains first" + label,
                    "‸---" + newline + "title: Note" + newline + "---" + newline + "Body", null,
                    Round27WholeLine("copied" + newline, attached, hidden));
                Add(cases, "R26-03 whole-line numbering" + label,
                    "1. first" + newline + "2. se‸cond" + newline + "3. third",
                    "1. first" + newline + "2. second" + newline + "3. se‸cond" + newline + "4. third",
                    Round27WholeLine("2. second" + newline, attached, hidden, startsWithList: true));
            }
            foreach (bool hidden in new[] { false, true }) {
                bool hide = hidden;
                Add(cases, "R26-08 Enter above fence hidden=" + hidden + " crlf=" + (newline.Length == 2),
                    "before" + newline + "«" + newline + "»```js" + newline + "x" + newline + "```",
                    "before" + newline + newline + "‸" + newline + "```js" + newline + "x" + newline + "```",
                    delegate(TextDocument document, int start, int length) {
                        var editor = new SourceEditor { Document = document };
                        using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                            FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hide })) {
                            int end = session.ProtectedSelectionEnd(start, start + length);
                            return end == start ? MainWindow.EnterAtProtectedBoundary(document, start, true, newline) : null;
                        }
                    });
            }
        }
        Add(cases, "R26-05 link at heading prefix", "‸# Title", "# <ins>[u](u)</ins>‸Title", Link("u"));
        Add(cases, "R26-05 image inside task prefix", "- [‸ ] task", "- [ ] ![a](p.png)‸task", Image("p.png", "a"));
        Add(cases, "R26-05 bold at list prefix arms at body", "‸- item", "- ‸item", Inline("**"));
        Add(cases, "R26-05 underline at quote prefix arms at body", "‸> text", "> ‸text",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.ToggleUnderline(document, start, length); });
        Add(cases, "R26-05 color at task prefix arms at body", "- [‸ ] task", "- [ ] ‸task", Span("#FF0000"));
    }

    static void AddRound27Cases(List<CommandCase> cases) {
        foreach (string newline in new[] { "\n", "\r\n" }) foreach (int mode in new[] { 0, 1, 2 }) {
            bool attached = mode != 0, hidden = mode == 2;
            string label = " mode=" + mode + " crlf=" + (newline.Length == 2);
            Add(cases, "R27-02 copied preceding item joins its list" + label,
                "1. 준비" + newline + "2. 실‸행" + newline + "3. 확인",
                "1. 준비" + newline + "2. 준비" + newline + "3. 실‸행" + newline + "4. 확인",
                Round27WholeLine("1. 준비" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R27-02 copied item widens and shifts following siblings" + label,
                "9. first" + newline + "10. se‸cond" + newline + "11. third",
                "9. first" + newline + "10. first" + newline + "11. se‸cond" + newline + "12. third",
                Round27WholeLine("9. first" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R27-02 pasted children follow widened marker" + label,
                "9. first" + newline + "10. se‸cond",
                "9. first" + newline + "10. first" + newline + "    - child" + newline + "11. se‸cond",
                Round27WholeLine("9. first" + newline + "   - child" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R27-02 different delimiter does not join" + label,
                "1) first" + newline + "2. se‸cond" + newline + "3. third",
                "1) first" + newline + "1) first" + newline + "2. se‸cond" + newline + "3. third",
                Round27WholeLine("1) first" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R27-02 no previous sibling preserves pasted start" + label,
                "2. se‸cond" + newline + "3. third",
                "7. other" + newline + "8. se‸cond" + newline + "9. third",
                Round27WholeLine("7. other" + newline, attached, hidden, startsWithList: true));
            Add(cases, "N27-02 table row pasted into a table stays a separate table" + label,
                "| A | B |" + newline + "| --- | --- |" + newline + "| 3 | 4‸ |",
                "| 1 | 2 |" + newline + "| --- | --- |" + newline + newline + "| A | B |" + newline + "| --- | --- |" + newline + "| 3 | 4‸ |",
                Round27WholeLine("| 1 | 2 |" + newline + "| --- | --- |" + newline, attached, hidden));
            Add(cases, "N27-02 regular multiline paste at a table start is separated" + label,
                "‸| A | B |" + newline + "| --- | --- |" + newline + "| 3 | 4 |",
                "| 1 | 2 |" + newline + "| --- | --- |" + newline + newline + "‸| A | B |" + newline + "| --- | --- |" + newline + "| 3 | 4 |",
                ContainerPaste("| 1 | 2 |\n| --- | --- |\n", false, attached, newline, false, false, hidden));
            Add(cases, "N27-02 table row pasted below a table is separated" + label,
                "| A | B |" + newline + "| --- | --- |" + newline + "# af‸ter",
                "| A | B |" + newline + "| --- | --- |" + newline + newline + "| 1 | 2 |" + newline + "| --- | --- |" + newline + "# af‸ter",
                Round27WholeLine("| 1 | 2 |" + newline + "| --- | --- |" + newline, attached, hidden));
            Add(cases, "R29 pipe table pasted inside prose gets blank lines on both sides" + label,
                "before‸after",
                "before" + newline + newline + "| a |" + newline + "| --- |" + newline + "| b |‸" + newline + newline + "after",
                ContainerPaste("| a |\n| --- |\n| b |", false, attached, newline, false, false, hidden));
            Add(cases, "N27-04 literal whole line keeps raw text on normal paste" + label,
                "bo‸dy" + newline + "end",
                "# title" + newline + "bo‸dy" + newline + "end",
                Round27WholeLine("# title" + newline, attached, hidden, kind: MarkdownClipboard.PayloadKind.Literal));
            Add(cases, "N27-04 plain whole-line paste escapes markers" + label,
                "bo‸dy" + newline + "end",
                "\\# title" + newline + "bo‸dy" + newline + "end",
                Round27WholeLine("# title" + newline, attached, hidden, true));
            Add(cases, "R27-04 whole-line paste before thematic break" + label,
                "copied" + newline + "***‸" + newline + "end",
                "copied" + newline + "copied" + newline + "***‸" + newline + "end",
                Round27WholeLine("copied" + newline, attached, hidden));
            Add(cases, "R28-02 ordered-looking literal does not join or escape" + label,
                "1. 준비" + newline + "2. 실‸행" + newline + "3. 확인",
                "1. 준비" + newline + "1. 예제" + newline + "2. 실‸행" + newline + "3. 확인",
                Round27WholeLine("1. 예제" + newline, attached, hidden, kind: MarkdownClipboard.PayloadKind.Literal));
            Add(cases, "R28-02 plain paste escapes an ordered-looking literal" + label,
                "1. 준비" + newline + "2. 실‸행" + newline + "3. 확인",
                "1. 준비" + newline + "1\\. 예제" + newline + "2. 실‸행" + newline + "3. 확인",
                Round27WholeLine("1. 예제", attached, hidden, plain: true, kind: MarkdownClipboard.PayloadKind.Literal));
            Add(cases, "R28-03 raw whole line in a fenced code body" + label,
                "```js" + newline + "const a = 1;" + newline + "const b ‸= 2;" + newline + "```",
                "```js" + newline + "const a = 1;" + newline + "const a = 1;" + newline + "const b ‸= 2;" + newline + "```",
                Round27WholeLine("const a = 1;" + newline, attached, hidden, kind: MarkdownClipboard.PayloadKind.Literal));
            Add(cases, "R29-05 paste cut last body line before closing fence" + label,
                "```js" + newline + "‸```",
                "```js" + newline + "const a = 1;" + newline + "‸```",
                Round27WholeLine("const a = 1;" + newline, attached, hidden, kind: MarkdownClipboard.PayloadKind.Literal));
            Add(cases, "R28-04 whole-line ordered paste joins a loose list" + label,
                "1. 준비" + newline + newline + "2. 실‸행" + newline + newline + "3. 확인",
                "1. 준비" + newline + newline + "2. 준비" + newline + "3. 실‸행" + newline + newline + "4. 확인",
                Round27WholeLine("1. 준비" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R29-06 whole-line paste crosses a continuation paragraph" + label,
                "1. 준비" + newline + newline + "   설명 문단" + newline + newline + "2. 실‸행" + newline + newline + "3. 확인",
                "1. 준비" + newline + newline + "   설명 문단" + newline + newline + "2. 준비" + newline + "3. 실‸행" + newline + newline + "4. 확인",
                Round27WholeLine("1. 준비" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R29-06 whole-line paste stops at an outdented paragraph" + label,
                "1. 준비" + newline + newline + "설명 문단" + newline + newline + "2. 실‸행" + newline + newline + "3. 확인",
                "1. 준비" + newline + newline + "설명 문단" + newline + newline + "1. 준비" + newline + "2. 실‸행" + newline + newline + "3. 확인",
                Round27WholeLine("1. 준비" + newline, attached, hidden, startsWithList: true));
            Add(cases, "R28-04 regular multiline paste at line start joins a loose list" + label,
                "1. 준비" + newline + newline + "‸2. 실행" + newline + newline + "3. 확인",
                "1. 준비" + newline + newline + "2. 메모" + newline + "3. 점검" + newline + "‸4. 실행" + newline + newline + "5. 확인",
                ContainerPaste("1. 메모\n2. 점검\n", false, attached, newline, true, false, hidden));
            Add(cases, "R28-04 regular multiline paste within an item continues across a gap" + label,
                "1. fir‸st" + newline + newline + "2. second" + newline + newline + "3. third",
                "1. firx" + newline + "2. y‸st" + newline + newline + "3. second" + newline + newline + "4. third",
                ContainerPaste("x\ny", false, attached, newline, false, false, hidden));
            Add(cases, "R28-04 loose numbering stops at a different delimiter" + label,
                "1. first" + newline + newline + "2. se‸cond" + newline + newline + "7) other" + newline + newline + "8. separate",
                "1. first" + newline + newline + "2. copied" + newline + "3. se‸cond" + newline + newline + "7) other" + newline + newline + "8. separate",
                Round27WholeLine("1. copied" + newline, attached, hidden, startsWithList: true));
            foreach (string[] sample in new[] {
                new[] { "$$", "a = b", "$$" }, new[] { "<pre>", "code", "</pre>" },
                new[] { "<details>", "body", "</details>" }, new[] { "---", "title: Note", "---" }
            }) {
                string prefix = sample[0] + newline, suffix = sample[1] + newline + sample[2];
                Add(cases, "N28-01 raw whole line in " + sample[0] + " body" + label,
                    prefix + "‸" + suffix, prefix + "1. raw" + newline + "‸" + suffix,
                    Round27WholeLine("1. raw" + newline, attached, hidden, startsWithList: true));
            }
            if (attached) Add(cases, "R27-04 still rejects a rendered HTML table interior" + label,
                "<table>" + newline + "‸<tr><td>x</td></tr>" + newline + "</table>", null,
                Round27WholeLine("copied" + newline, attached, hidden));
            Add(cases, "N28-01 refuses a fence opener" + label,
                "```j‸s" + newline + "code" + newline + "```", null, Round27WholeLine("copied" + newline, attached, hidden));
            Add(cases, "N28-01 refuses a fence closer" + label,
                "```js" + newline + "code" + newline + "``‸`", null, Round27WholeLine("copied" + newline, attached, hidden));
        }
    }

    static Func<TextDocument,int,int,CommandResult> Round27WholeLine(string text, bool attached, bool hidden,
        bool plain = false, MarkdownClipboard.PayloadKind? kind = null, bool startsWithList = false) {
        var payloadKind = kind ?? MarkdownClipboard.PayloadKind.BlockMarkdown.WithStartsWithList(startsWithList);
        return delegate(TextDocument document, int start, int length) {
            if (!attached) return Round27WholeLinePlan(document, null, start, text, plain, payloadKind);
            var editor = new SourceEditor { Document = document };
            using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hidden })) {
                editor.Select(start, 0);
                if (session.PrepareGuardedPaste(start, 0) == MarkdownLivePreview.GuardOutcome.Refused) return null;
                return Round27WholeLinePlan(document, session, start, text, plain, payloadKind);
            }
        };
    }

    static CommandResult Round27WholeLinePlan(TextDocument document, MarkdownLivePreview.Session session, int caret,
        string text, bool plain, MarkdownClipboard.PayloadKind kind) {
        return MainWindow.PlanWholeLinePaste(document, session, caret, text, true, plain, true, kind, "\n");
    }

    static void AddRound24PasteCases(List<CommandCase> cases) {
        var block = MarkdownClipboard.PayloadKind.BlockMarkdown;
        foreach (int mode in new[] { 0, 1, 2 }) {
            bool attached = mode != 0, hidden = mode == 2;
            string label = " mode=" + mode;
            foreach (bool own in new[] { false, true }) {
                string payload = "Updated\n";
                bool allowed = MainWindow.ListPasteAllowed(payload, own, own, block, false);
                Add(cases, "S24-02 ordered boundary own BlockMarkdown=" + own + label,
                    "1. «First\n2. Second\n»3. Third", "1. Updated\n‸2. Third",
                    ContainerPaste(payload, false, attached, "\n", allowed, false, hidden));
            }
            Add(cases, "S24-02 paste without formatting" + label, "1. «First\n2. Second\n»3. Third", "1. Updated\n‸2. Third",
                ContainerPaste("Updated\n", true, attached, "\n", false, false, hidden));
            Add(cases, "S24-02 bullet boundary" + label, "- «a\n- b\n»- c", "- Updated\n‸- c",
                ContainerPaste("Updated\n", false, attached, "\n", false, false, hidden));
            Add(cases, "S24-02 quote boundary and CRLF" + label, "> «a\r\n> b\r\n»> c", "> Updated\r\n‸> c",
                ContainerPaste("Updated\r\n", true, attached, "\r\n", false, false, hidden));
            Add(cases, "S24-02 child boundary only renumbers child siblings" + label,
                "1. parent\n   1. «a\n   2. b\n»   3. c\n2. next", "1. parent\n   1. Updated\n‸   2. c\n2. next",
                ContainerPaste("Updated\n", false, attached, "\n", false, false, hidden));
            Add(cases, "S24-02 structured list replaces empty body before surviving marker" + label,
                "3. «First\n4. Second\n»5. Third", "3. Updated\n‸4. Third",
                ContainerPaste("1. Updated\n", false, attached, "\n", true, false, hidden));
            Add(cases, "S24-02 multiline without a terminal newline also keeps the next item" + label,
                "1. «a\n2. b\n»3. c", "1. x\n2. y‸\n3. c",
                ContainerPaste("x\ny", false, attached, "\n", false, false, hidden));
            Add(cases, "ordered item merged at column zero" + label, "1. «alpha\n»2. beta\n3. gamma",
                "1. new ‸2. beta\n2. gamma", ContainerPaste("new ", false, attached, "\n", false, false, hidden));
            Add(cases, "ordered item merged inside its marker" + label, "1. «alpha\n2». beta\n3. gamma",
                hidden ? "1. new ‸beta\n2. gamma" : "1. new ‸. beta\n2. gamma",
                ContainerPaste("new ", false, attached, "\n", false, false, hidden));
            foreach (var sample in new[] {
                new[] { "- ", "2026. 12. 7.", @"2026\. 12. 7." },
                new[] { "1. ", "# 1 priority", @"\# 1 priority" },
                new[] { "- ", "> 50% faster", @"\> 50% faster" },
                new[] { "> ", "- verbose", @"\- verbose" }
            }) {
                Add(cases, "inline payload guards block starter after " + sample[0] + sample[1] + label,
                    sample[0] + "‸", sample[0] + sample[2] + "‸", CopiedInlinePaste(sample[1], attached, hidden));
                Add(cases, "literal payload guards the same block starter after deletion " + sample[0] + sample[1] + label,
                    sample[0] + "«old»", sample[0] + sample[2] + "‸",
                    ContainerPaste(sample[1], false, attached, "\n", false,
                        MainWindow.IsLiteralPastePayload(true, MarkdownClipboard.PayloadKind.Literal), hidden));
            }
            Add(cases, "own BlockMarkdown keeps heading under an empty item" + label, "- ‸", "- # Title‸",
                ContainerPaste("# Title", false, attached, "\n", false, MainWindow.IsLiteralPastePayload(true, block), hidden));
        }
        Add(cases, "S24-02 uses the pasted newline convention at a mixed boundary", "1. «First\n2. Second\n»3. Third",
            "1. Updated\r\n‸2. Third", ContainerPaste("Updated\n", false, false, "\r\n", false, false));
        Add(cases, "Source View replacement renumbers without a session", "1. «first\n2. second»\n3. third",
            "1. replaced‸\n2. third", ContainerPaste("replaced", false, false, "\n", false, false));
        Add(cases, "Source View Delete joins and renumbers without a session", "1. first‸\n2. second\n3. third",
            "1. first‸2. second\n2. third", (document, start, length) => MainWindow.PlanSourceDelete(document, start, null));
    }

    static Func<TextDocument,int,int,CommandResult> CopiedInlinePaste(string fragment, bool attached, bool hideMarkers) {
        return delegate(TextDocument document, int start, int length) {
            const string before = "before ";
            var copied = new TextDocument(before + fragment + " after");
            var segments = MarkdownPlainText.ClassifySelection(copied, before.Length, fragment.Length, true);
            string markdown = MarkdownClipboard.LiveSelection(copied, before.Length, fragment.Length, true);
            var kind = MarkdownPlainText.SelectionPayloadKind(segments, false, markdown);
            if (kind != MarkdownClipboard.PayloadKind.InlineMarkdown || markdown != fragment) return null;
            return ContainerPaste(markdown, false, attached, "\n", MainWindow.ListPasteAllowed(markdown, true, true, kind, false),
                MainWindow.IsLiteralPastePayload(true, kind), hideMarkers)(document, start, length);
        };
    }

    static Func<TextDocument,int,int,CommandResult> CopiedListFlag(bool extendPrefix, bool expectedFlag, string expectedText) {
        return delegate(TextDocument document, int start, int length) {
            bool startsWithList;
            string markdown = MarkdownClipboard.LiveSelection(document, start, length, extendPrefix, out startsWithList);
            var data = new System.Windows.DataObject();
            var block = MarkdownClipboard.PayloadKind.BlockMarkdown;
            MarkdownClipboard.Set(data, markdown, block.WithStartsWithList(startsWithList).WithPlainText("readable"));
            var kind = MarkdownClipboard.GetKind(data);
            return markdown == expectedText && startsWithList == expectedFlag && kind.StartsWithList == expectedFlag &&
                kind == block && kind.PlainText == "readable" ? null : new CommandResult();
        };
    }

    static Func<TextDocument,int,int,CommandResult> ClassifiedListPaste(string payload, bool plain, bool attached,
        bool structured, bool own, MarkdownClipboard.PayloadKind kind, bool literalInsert, string newline = "\n") {
        bool allowed = MainWindow.ListPasteAllowed(payload, structured, own, kind, literalInsert);
        bool literalPayload = !literalInsert && MainWindow.IsLiteralPastePayload(own, kind, !structured && !allowed);
        return ContainerPaste(payload, plain, attached, newline, allowed, literalPayload);
    }

    static Func<TextDocument,int,int,CommandResult> ClassifiedSelectedListPaste(string payload, bool plain, bool attached,
        bool structured, bool own, MarkdownClipboard.PayloadKind kind) {
        var paste = ClassifiedListPaste(payload, plain, attached, structured, own, kind, false);
        return (document, start, length) => OnlyListReplacement(document, start, paste(document, start, length));
    }

    static Func<TextDocument,int,int,CommandResult> SelectedListPaste(string payload, bool plain, bool attached, bool singleLineList, string newline = "\n") {
        bool allowed = MainWindow.ListPasteAllowed(payload, singleLineList, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false);
        var paste = ContainerPaste(payload, plain, attached, newline, allowed, false);
        return (document, start, length) => OnlyListReplacement(document, start, paste(document, start, length));
    }

    static CommandResult OnlyListReplacement(TextDocument document, int start, CommandResult result) {
        if (result == null) return null;
        int lineStart = document.GetLineByOffset(start).Offset;
        return result.Edits.Exists(edit => edit.Offset == lineStart && edit.Length > 0) ? result : null;
    }

    static Func<TextDocument,int,int,CommandResult> ContainerPaste(string payload, bool plain, bool attached,
        string newline, bool allowed, bool literalPayload, bool hideMarkers = true) {
        return delegate(TextDocument document, int start, int length) {
            if (!attached) return MainWindow.PlanContainerPaste(document, null, start, length, payload, newline, plain, allowed, literalPayload);
            var editor = new SourceEditor { Document = document };
            using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hideMarkers })) {
                return MainWindow.PlanContainerPaste(document, session, start, length, payload, newline, plain, allowed, literalPayload);
            }
        };
    }

    static Func<TextDocument,int,int,CommandResult> SelectedListPasteUndo(string payload, bool plain, bool attached, string newline) {
        return delegate(TextDocument document, int start, int length) {
            CommandResult result = SelectedListPaste(payload, plain, attached, false, newline)(document, start, length);
            if (result == null || result.Edits.Count < 2 || ValidateEdits(document.TextLength, result) != null) return null;
            string original = document.Text;
            var copy = new TextDocument(original);
            var parts = new List<DocumentHistory.Edit>();
            foreach (SourceEdit edit in result.Edits)
                parts.Add(new DocumentHistory.Edit { At=edit.Offset, Removed=document.GetText(edit.Offset, edit.Length), Inserted=edit.Text });
            foreach (SourceEdit edit in result.Edits) copy.Replace(edit.Offset, edit.Length, edit.Text);
            var history = new DocumentHistory();
            history.RecordChanges(parts);
            string updated = copy.Text;
            if (history.UndoDepth != 1 || history.Undo(updated) != original || history.CanUndo || history.Redo(original) != updated) return null;
            return result;
        };
    }

    static Func<TextDocument,int,int,CommandResult> ReplaceAcrossLinesUndo(string payload, bool plain) {
        return delegate(TextDocument document, int start, int length) {
            CommandResult result = ReplaceAcrossLines(payload, plain)(document, start, length);
            if (result == null || result.Edits.Count < 2 || ValidateEdits(document.TextLength, result) != null) return null;
            string original = document.Text;
            var copy = new TextDocument(original);
            var parts = new List<DocumentHistory.Edit>();
            foreach (SourceEdit edit in result.Edits)
                parts.Add(new DocumentHistory.Edit { At=edit.Offset, Removed=document.GetText(edit.Offset, edit.Length), Inserted=edit.Text });
            foreach (SourceEdit edit in result.Edits) copy.Replace(edit.Offset, edit.Length, edit.Text);
            var history = new DocumentHistory();
            history.RecordChanges(parts);
            string updated = copy.Text;
            if (history.UndoDepth != 1 || history.Undo(updated) != original || history.CanUndo || history.Redo(original) != updated) return null;
            return result;
        };
    }

    static Func<TextDocument,int,int,CommandResult> RawNumberedPaste(string payload, string prefix) {
        return delegate(TextDocument document, int start, int length) {
            var result = new CommandResult { SelectionStart=start + payload.Length };
            result.Add(start, length, payload);
            MarkdownStructuralInput.RenumberAfterPaste(document, result, prefix);
            return result;
        };
    }

    static Func<TextDocument,int,int,CommandResult> MultilinePaste(string payload, bool plain, bool attached, string newline = "\n") {
        return ClassifiedListPaste(payload, plain, attached, true, false, MarkdownClipboard.PayloadKind.BlockMarkdown, false, newline);
    }

    static Func<TextDocument,int,int,CommandResult> ReplaceAcrossLines(string payload, bool plain, string newline = "\n", bool hideMarkers = true, bool guardOnly = false, bool literalPayload = false) {
        if (!guardOnly) return ContainerPaste(payload, plain, true, newline, false, literalPayload, hideMarkers);
        return delegate(TextDocument document, int start, int length) {
            var editor = new SourceEditor { Document = document };
            using (var session = MarkdownLivePreview.Attach(editor, new MarkdownLivePreview.Settings {
                FontSize = 16, Family = "Malgun Gothic", LinePercent = 150, HideMarkers = hideMarkers })) {
                int editStart, editLength, caret;
                string editText;
                if (!session.PlanGuardedReplace(start, length, payload, out editStart, out editLength, out editText, out caret)) return null;
                var result = new CommandResult { SelectionStart=caret };
                result.Add(editStart, editLength, editText);
                return result;
            }
        };
    }

    static Func<TextDocument,int,int,CommandResult> ClosedSpaceTyping(string ended, bool checkMixedRun = false) {
        return delegate(TextDocument document, int start, int length) {
            string text = document.GetText(0, start);
            var info = MarkdownLivePreview.ParseInlineText(text, false);
            var spans = MarkdownInlineSpans.Build(info, text);
            if (checkMixedRun) {
                int word = text.IndexOf("word", StringComparison.Ordinal);
                int first, last;
                if (word < 0 || !MarkdownLivePreview.Session.HiddenCloseRun(info, word + 4, out first, out last) || last != start - 1 ||
                    !MarkdownLivePreview.Session.IncludesMixedSpaceClosers(info, first, last)) return null;
            }
            string open, close;
            MarkdownLivePreview.Session.PendingCloseMarkers(spans, new List<string> { ended }, out open, out close);
            var result = new CommandResult { SelectionStart=start + open.Length + 4 };
            result.Add(start, 0, open + "next" + close);
            return result;
        };
    }

    static void AddPasteSplitCases(List<CommandCase> cases) {
        string[][] pairs = {
            new[] { "<ins>", "</ins>" }, new[] { "<u>", "</u>" },
            new[] { "**", "**" }, new[] { "*", "*" }, new[] { "~~", "~~" },
            new[] { "<sup>", "</sup>" }, new[] { "<sub>", "</sub>" },
            new[] { "**<ins>", "</ins>**" }, new[] { "<ins>**", "**</ins>" },
            new[] { "==<span style='color:red'>", "</span>==" }
        };
        foreach (string[] pair in pairs) {
            string open = pair[0], close = pair[1];
            Add(cases, "R11-03 multiline paste inside " + open,
                open + "important ‸note" + close,
                open + "important line1" + close + "\n" + open + "line2‸note" + close,
                InlinePasteSplit("line1\nline2", "\n", false, false));
        }
        const string highlightedColor = "==<span style=\"color:#B91C1C\">";
        const string fragments = "테스트</span>\n==테스트입력";
        const string firstLine = "==a<span style=\"color:#B91C1C\">b테스트</span>==\n";
        Add(cases, "multiline paste inside nested highlight and color repairs clipboard fragments",
            "==a<span style=\"color:#B91C1C\">b‸c</span>==",
            firstLine + highlightedColor + "\\=\\=테스트입력‸c</span>==", InlinePasteSplit(fragments, "\n", false, false));
        Add(cases, "multiline paste over the last colored character repairs clipboard fragments",
            "==a<span style=\"color:#B91C1C\">b«c»</span>==",
            firstLine + highlightedColor + "\\=\\=테스트입력‸</span>==", InlinePasteSplit(fragments, "\n", false, false));
        Add(cases, "normal paste inside highlight and color preserves paired HTML and literal code and link targets",
            "==a<span style=\"color:#B91C1C\">b‸c</span>==",
            "==a<span style=\"color:#B91C1C\">b<span style='color:blue'>one</span></span>==\n" +
            highlightedColor + "`==` [link](https://e.test/?x=1)‸c</span>==",
            InlinePasteSplit("<span style='color:blue'>one</span>\n`==` [link](https://e.test/?x=1)", "\n", false, false));
        Add(cases, "R11-03 selection, CRLF, blank line and delimiter escaping",
            "**a«b»c**", "**aX** \r\n \r\n **\\*\\*Y‸c**",
            InlinePasteSplit("X \r\n \r\n **Y", "\r\n", true, false));
        Add(cases, "R11-03 code retains its literal clipboard payload",
            "`a‸b`", "`aX*`\n`Y~‸b`", InlinePasteSplit("X*\nY~", "\n", false, true));
        Add(cases, "S12-01 normal paste preserves Markdown inside bold",
            "**important ‸note**", "**important [name](https://example.test)**\n**`code` and *italic* ‸note**",
            InlinePasteSplit("[name](https://example.test)\n`code` and *italic* ", "\n", false, false));
        Add(cases, "S12-03 trailing newline at bold line end drops the empty ending pair",
            "**bold‸**", "**bold text**\n‸", InlinePasteSplit(" text\n", "\n", false, false));
        Add(cases, "S12-03 trailing CRLF in the middle still reopens for original content",
            "**bold ‸tail**", "**bold text**\r\n**‸tail**", InlinePasteSplit("text\r\n", "\r\n", false, false));
        Add(cases, "S12-03 leading newline at the opener drops the empty starting pair",
            "**‸bold**", "\n**text ‸bold**", InlinePasteSplit("\ntext ", "\n", false, false));
        Add(cases, "S12-03 empty first paste line keeps original edge whitespace outside the closer",
            "**bold ‸tail**", "**bold** \n**text ‸tail**", InlinePasteSplit("\ntext ", "\n", false, false));
        Add(cases, "S12-03 nested ending splits only spans with remaining content",
            "**<ins>bold‸</ins> tail**", "**<ins>bold text</ins>**\n‸ **tail**",
            InlinePasteSplit(" text\n", "\n", false, false));
    }

    static Func<TextDocument,int,int,CommandResult> InlinePasteSplit(string payload, string newline, bool plain, bool code) {
        return delegate(TextDocument document, int start, int length) {
            string text = document.GetText(0, document.TextLength);
            return MainWindow.PlanSpanBalancedPaste(MarkdownLivePreview.ParseInlineText(text, false), 0,
                start, length, payload, newline, plain, code, null);
        };
    }

    static void AddHtmlInlineCases(List<CommandCase> cases) {
        Func<TextDocument, int, int, CommandResult> underline = MarkdownCommands.ToggleUnderline;
        Add(cases, "underline selection round trip", "«abc»", "«abc»", underline, 2);
        Add(cases, "underline does not remove tags in the reference id",
            "«[Guide][<u>Guide</u>]»\n\n[<u>Guide</u>]: /target",
            "<ins>«[Guide][<u>Guide</u>]»</ins>\n\n[<u>Guide</u>]: /target", underline);
        Add(cases, "underline keeps spaces outside", "« abc »", " <ins>«abc»</ins> ", underline);
        Add(cases, "underline inside word keeps a collapsed caret", "가‸나다", "<ins>가‸나다</ins>", underline);
        Add(cases, "underline removes from caret word", "<ins>가‸나다</ins>", "가‸나다", underline);
        Add(cases, "underline removes legacy u tags", "«<U>abc</U >»", "«abc»", underline);
        Add(cases, "underline removes from part of legacy u only", "<U class=\"c\">a«b»c</U>", "<U class=\"c\">a</U>«b»<U class=\"c\">c</U>", underline);
        Add(cases, "underline removes nested aliases without empty fragments", "<ins><u>«abc»</u></ins>", "«abc»", underline);
        Add(cases, "underline caret removes an empty pair", "x <u>‸</u>", "x ‸", underline);
        Add(cases, "underline caret steps past an ins closer", "<ins>abc‸</ins>", "<ins>abc</ins>‸", underline);
        cases[cases.Count - 1].SteppedPast = "</ins>";
        Add(cases, "underline caret steps past a u closer", "<u>abc‸</u>", "<u>abc</u>‸", underline);
        cases[cases.Count - 1].SteppedPast = "</u>";
        Add(cases, "underline caret steps past adjacent alias closers", "<ins><u>abc‸</u></ins>", "<ins><u>abc</u></ins>‸", underline);
        cases[cases.Count - 1].SteppedPast = "</ins>";
        Add(cases, "R11-01 end outer bold across underline", "**<ins>hello‸</ins>**", "**<ins>hello</ins>**‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "R11-01 end inner underline without ending outer bold", "**<ins>hello‸</ins>**", "**<ins>hello</ins>**‸", underline);
        cases[cases.Count - 1].SteppedPast = "</ins>";
        Add(cases, "R11-01 end bold from between the two closers", "**<ins>hello</ins>‸**", "**<ins>hello</ins>**‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "R11-01 end outer underline across bold", "<ins>**hello‸**</ins>", "<ins>**hello**</ins>‸", underline);
        cases[cases.Count - 1].SteppedPast = "</ins>";
        Add(cases, "R11-01 end inner bold without ending outer underline", "<ins>**hello‸**</ins>", "<ins>**hello**</ins>‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "bold steps past a spaced outer tag", "<ins>**a‸**</ins >", "<ins>**a**</ins >‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "underline keeps quoted markers and spaced close", "<ins title=\">**\">**a‸**</ins >", "<ins title=\">**\">**a**</ins >‸", underline);
        Add(cases, "R11-01 end underline after the whole mixed run", "<ins>**hello**</ins>‸", "<ins>**hello**</ins>‸", underline);
        cases[cases.Count - 1].SteppedPast = "</ins>";
        Add(cases, "R11-01 end outer bold across color", "**<span style='color:red'>hello‸</span>**", "**<span style='color:red'>hello</span>**‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "R11-01 end inner bold without ending outer size", "<span style='font-size:24px'>**hello‸**</span>", "<span style='font-size:24px'>**hello**</span>‸", Inline("**"));
        cases[cases.Count - 1].SteppedPast = "**";
        Add(cases, "R11-01 end color without ending outer bold", "**<span style='color:red'>hello‸</span>**", "**<span style='color:red'>hello</span>**‸", Span(null));
        cases[cases.Count - 1].SteppedPast = "color";
        Add(cases, "underline caret steps before the opener", "<ins>‸abc</ins>", "‸<ins>abc</ins>", underline);
        AddArm(cases, "underline non-word caret wraps the first input", "x ‸", "<ins>", "</ins>", "한", "x <ins>한‸</ins>", underline);
        Add(cases, "underline keeps bold and strike", "«**abc** ~~def~~»", "<ins>«**abc** ~~def~~»</ins>", underline);
        Add(cases, "R2-08 underline at the inner opening edge stays on the first word",
            "**«bold» text**", "**<ins>«bold»</ins> text**", underline);
        Add(cases, "R2-08 underline at the inner closing edge stays on the last word",
            "**bold «text»**", "**bold <ins>«text»</ins>**", underline);
        Add(cases, "R2-08 removing underline inside bold retains unselected underline",
            "<ins>**bold «text»**</ins>", "**<ins>bold </ins>«text»**", underline);
        Add(cases, "R2-08 removing underline inside a span keeps both outside fragments",
            "<ins><span style=\"color:red\">red «and» blue</span></ins>",
            "<span style=\"color:red\"><ins>red </ins>«and»<ins> blue</ins></span>", underline);
        Add(cases, "R2-08 superscript at an emphasis edge affects only the selected digit",
            "**E = mc«2»**", "**E = mc<sup>«2»</sup>**",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.ToggleScript(document, start, length, true); });
        Add(cases, "R2-08 subscript at a span edge affects only the selected digit",
            "<span style=\"color:red\">«2» atoms</span>", "<span style=\"color:red\"><sub>«2»</sub> atoms</span>",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.ToggleScript(document, start, length, false); });
        Add(cases, "underline adds a pair per table cell",
            "| «abc | def» |\n|---|---|", "| <ins>«abc</ins> | <ins>def»</ins> |\n|---|---|", underline);
        Add(cases, "underline can remove in one table cell without touching the next",
            "| <ins>«abc»</ins> | <u>def</u> |\n|---|---|", "| «abc» | <u>def</u> |\n|---|---|", underline);
        Add(cases, "underline of a hand-written link wraps the whole link on request",
            "[«abc»](u)", "<ins>«[abc](u)»</ins>", underline);
        Add(cases, "underline removal keeps the generated link and target",
            "<ins>[«abc»](u)</ins>", "«[abc](u)»", underline);
        Add(cases, "underline inside a fence returns null", "```\n«abc»\n```", null, underline);
        Add(cases, "underline does not split a code span", "`a«b»c`", "<ins>«`abc`»</ins>", underline);
        Add(cases, "superscript toggle still round trips", "«abc»", "«abc»",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.ToggleScript(document, start, length, true); }, 2);
        Add(cases, "subscript unwraps without removing the enclosing superscript", "<sup><sub>«abc»</sub></sup>", "<sup>«abc»</sup>",
            delegate(TextDocument document, int start, int length) { return MarkdownCommands.ToggleScript(document, start, length, false); });
        Add(cases, "deleting the label empties the link and its underline pairs",
            "<U><ins>[«abc»](u)</ins></U >", "‸", DeleteAndRebalanceInline);
        Add(cases, "deleting part of the label preserves its link and underline pairs",
            "<u><ins>[a«b»c](u)</ins></u>", "<u><ins>[a‸c](u)</ins></u>", DeleteAndRebalanceInline);
    }

    static CommandResult DeleteAndRebalanceInline(TextDocument document, int start, int length) {
        string text = document.GetText(0, document.TextLength);
        var spans = MarkdownInlineSpans.Build(MarkdownLivePreview.ParseInlineText(text, false), text);
        int caret;
        string edited = MarkdownInlineSpans.Rebalance(spans, text, start, start + length, string.Empty, out caret);
        var result = new CommandResult { SelectionStart=caret };
        result.Add(0, text.Length, edited);
        return result;
    }

    // 2.6.0 leftover 1: every verbatim block (LineBlockInfo.IsVerbatim: front matter, fence, <pre>,
    // display math, HTML table, delimiter lines included) refuses Markdown from the commands, not
    // only fenced code.
    static void AddVerbatimCases(List<CommandCase> cases) {
        const string fm = "---\ntitle: «x»\n---\n\nbody";
        Add(cases, "verbatim: bold inside front matter is refused", fm, null, Inline("**"));
        Add(cases, "verbatim: link inside front matter is refused", fm, null, Link("https://a.b"));
        Add(cases, "verbatim: color inside front matter is refused", fm, null, Span("#FF0000"));
        Add(cases, "verbatim: heading inside front matter is refused", fm, null, Heading(2));
        Add(cases, "verbatim: list inside front matter is refused", fm, null, ListAs(ListKind.Bullet));
        Add(cases, "verbatim: quote inside front matter is refused", fm, null, QuoteCommand());
        Add(cases, "verbatim: rule inside front matter is refused", "---\ntit‸le: x\n---\n\nbody", null, Rule());
        Add(cases, "verbatim: table inside front matter is refused", "---\ntit‸le: x\n---\n\nbody", null, Table(1, 2));
        Add(cases, "verbatim: image inside front matter is refused", "---\ntit‸le: x\n---\n\nbody", null, Image("p.png", "a"));
        Add(cases, "verbatim: code block inside front matter is refused", fm, null, CodeBlock(""));
        Add(cases, "verbatim: heading on the front matter closer is refused", "---\ntitle: x\n---‸\n\nbody", null, Heading(1));
        Add(cases, "verbatim: bold inside <pre> is refused", "<pre>\n«code»\n</pre>", null, Inline("**"));
        Add(cases, "verbatim: heading on the </pre> line is refused", "<pre>\nx\n</pre>‸", null, Heading(1));
        Add(cases, "verbatim: heading on the <pre> line is refused", "<pre>‸\nx\n</pre>", null, Heading(1));
        Add(cases, "verbatim: bold inside one-line <pre> is refused", "<pre>«code»</pre>", null, Inline("**"));
        Add(cases, "verbatim: bold inside $$ block is refused", "$$\n«a+b»\n$$", null, Inline("**"));
        Add(cases, "verbatim: list on the $$ closer is refused", "$$\na\n$$‸", null, ListAs(ListKind.Bullet));
        Add(cases, "verbatim: bold inside one-line $$ is refused", "$$«a+b»$$", null, Inline("**"));
        Add(cases, "verbatim: bold inside an HTML table block is refused", "<table>\n<tr><td>«a»</td></tr>\n</table>", null, Inline("**"));
        // A selection that runs from a verbatim block into a paragraph formats the paragraph only.
        Add(cases, "verbatim: list skips the $$ block and takes the paragraph",
            "«$$\na\n$$\npara»", "«$$\na\n$$\n- para»", ListAs(ListKind.Bullet));
        // The rule button on the front matter's own "---" (원문 view reads it as a rule with the raw
        // grammar) must not delete the delimiter; a real rule still goes with one blank neighbour.
        Add(cases, "verbatim: rule toggle on the front matter opener does nothing",
            "-‸--\ntitle: x\n---\n\nbody", null, RuleToggle(true));
        Add(cases, "verbatim: rule toggle on the front matter closer does nothing",
            "---\ntitle: x\n--‸-\n\nbody", null, RuleToggle(true));
        Add(cases, "rule toggle removes a real rule with its blank line",
            "a\n\n-‸--\n\nb", "a\n‸\nb", RuleToggle(true));
        Add(cases, "R7-08 source rule toggle leaves a Setext underline intact",
            "Heading\n-‸--", "Heading\n---\n\n---\n‸",
            delegate(TextDocument document, int start, int length) {
                DocumentLine line = document.GetLineByOffset(start);
                return MarkdownCommands.ToggleRule(document, line, start, MarkdownCommands.IsDrawnRuleLine(document, line), "\n");
            });
        Add(cases, "fb18r15 rule toggle guards exposed dash rule below paragraph",
            "Title\n\n*‸**\n---", "Title\n‸***", RuleToggle(true));
        Add(cases, "fb18r15 remove code block guards exposed dash rule below paragraph",
            "Title\n```‸\ncode\n```\n---", "Title\n«code\n»***",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.InsertCodeBlock(document, start, length, string.Empty, "\n");
            });
        Add(cases, "fb18r16 fence selection merge does not invent setext or overlapping guard",
            "Title«\n```\nX»=\n```\nEnd", "Title‸=\nEnd",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "fb18r16 fence selection keeps line break and guards exposed equals without overlap",
            "Title\n«```\nX»===\n```", "Title\n‸\n===",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "fb18r16 fence selection neutralizes exposed dashes after partial line delete",
            "Title\n«```\nX»---\n```", "Title\n‸***",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "fb18r16 fence selection merge onto title does not guard merged equals",
            "Title«\n```\nX»===\n```\nEnd", "Title‸===\nEnd",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "fb18r17 front matter collapse guards exposed setext equals inside former front matter",
            "---\ntitle: a\n===\n«---\n```»\nx\n```", "---\ntitle: a\n\n===\n‸x",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        Add(cases, "fb18r17 mixed lf and cr preserves blank line after fence selection delete",
            "Title«\n```\nX»\r```\n===", "Title‸\r\r===",
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.RemoveSelectionWithFences(document, start, length, false);
            });
        StringBuilder manyQuoteIn = new StringBuilder();
        StringBuilder manyQuoteOut = new StringBuilder();
        manyQuoteIn.Append("«");
        manyQuoteOut.Append("«");
        for (int mq = 0; mq < 2000; mq++) {
            manyQuoteIn.Append("> a\n> ===\n");
            manyQuoteOut.Append("a\n\n===\n");
        }
        manyQuoteIn.Append("> a»");
        manyQuoteOut.Append("a»");
        Add(cases, "fb18r17 large quote toggle off stays linear",
            manyQuoteIn.ToString(), manyQuoteOut.ToString(),
            delegate(TextDocument document, int start, int length) {
                return MarkdownCommands.ToggleQuote(document, start, length);
            });
    }

    // The host's rule button: drawnRule is what the view (or the raw grammar in 원문 view) says.
    static Func<TextDocument, int, int, CommandResult> RuleToggle(bool drawnRule) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleRule(document, document.GetLineByOffset(start), start + length, drawnRule);
        };
    }

    // 2.6.0 leftover 2: a table longer than 401 rows is still a table for the inline commands, so a
    // selection across a pipe is formatted per cell (the old 400-line walk back lost the header).
    static void AddLongTableCases(List<CommandCase> cases) {
        StringBuilder input = new StringBuilder("| h1 | h2 |\n|---|---|\n");
        StringBuilder expected = new StringBuilder("| h1 | h2 |\n|---|---|\n");
        for (int row = 1; row <= 450; row++) {
            if (row == 440) {
                input.Append("| «x | y» |");
                expected.Append("| **«x** | **y»** |");
            } else {
                input.Append("| a | b |");
                expected.Append("| a | b |");
            }
            if (row < 450) { input.Append('\n'); expected.Append('\n'); }
        }
        Add(cases, "long table: bold across a pipe in row 440 of 450 stays in the cells",
            input.ToString(), expected.ToString(), Inline("**"));
    }

    // Rows are document path, image path, expected reference. A same-drive file under the
    // document's folder keeps a relative '/'-separated path; '#', '?', '%', the space and the
    // parentheses are percent-encoded (bughunt4 P3-3), so a file named "a#b%.png" is written as
    // "a%23b%25.png" and the loaders decode that once before opening the file.
    static string[][] BuildImageReferenceCases() {
        return new string[][] {
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\pic.png", "pic.png" },
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\a#b.png", "a%23b.png" },
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\50%.png", "50%25.png" },
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\a b.png", "a%20b.png" },
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\a(1).png", "a%281%29.png" },
            new string[] { "C:\\docs\\doc.md", "C:\\docs\\img\\a#b% c.png", "img/a%23b%25%20c.png" }
        };
    }

    static List<KeyValuePair<string, Func<string>>> Fix280Checks() {
        var checks = new List<KeyValuePair<string, Func<string>>>();
        checks.Add(new KeyValuePair<string, Func<string>>("typed wrappers skip quoted delimiters and retain caller policy", delegate {
            const string tag = "<ins title=\">**\">";
            if (MarkdownInlineSpans.DelimiterRuns(tag, false).Count != 0) return "phantom strong opener";
            foreach (bool include in new[] { false, true }) {
                var pairs = new List<MarkdownInlineSpans.Span>(MarkdownInlineSpans.TypedPairs("*" + tag + "~~==", 2, "==~~</ins >*", 30, include));
                if (pairs.Count != (include ? 3 : 1)) return "pair count " + pairs.Count;
                var outer = pairs[pairs.Count-1];
                if (outer.OpenStart != 2 || outer.CloseStart != 30 + "==~~</ins >".Length || outer.OpenText != "*") return "outer pair moved";
                if (include && (pairs[0].OpenText != "==" || pairs[1].OpenText != "~~")) return "inner pair order";
            }
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("E4 link over code keeps index brackets",
            delegate { return AppliedContains("`a[0]`", 0, 6, Link("u"), "[`a[0]`](u)", false); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E4 link over code keeps closing bracket",
            delegate { return AppliedContains("`x](y`", 0, 6, Link("u"), "[`x](y`](u)", false); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E3 underline leaves ins inside code",
            delegate { return AppliedContains("a `<ins>text</ins>` b", 0, 21, Underline(), "`<ins>text</ins>`", true); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E3 script leaves sup inside code",
            delegate { return AppliedContains("a `<sup>x</sup>` b", 0, 18, Script(true), "`<sup>x</sup>`", true); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E3 underline with lone u tag", delegate {
            MarkdownCommands.ToggleUnderline(new TextDocument("x <u>y"), 5, 1);
            MarkdownCommands.ToggleUnderline(new TextDocument("x <u>y"), 6, 0);
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("E10 CR line before emptied list keeps blank line",
            delegate { return SeamEnter("A\r- \nB", 4); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E10 CR line before emptied quote keeps blank line",
            delegate { return SeamEnter("A\r> \nB", 4); }));
        checks.Add(new KeyValuePair<string, Func<string>>("E10 armed code then bold nests code inside", ArmedCodeThenBold));
        checks.Add(new KeyValuePair<string, Func<string>>("a quoted pipe row above an unmarked delimiter row is read as item text", delegate {
            foreach (string text in new[] { "> - a\n>   child\n>   x | y\n--- | ---", "> 1. a\n>    child\n>    x | y\n--- | ---" }) {
                var document = new TextDocument(text);
                MarkdownLivePreview.LineBlockInfo block = MarkdownLivePreview.BlockAt(document, document.GetLineByNumber(3));
                if (block.InTable || MarkdownLivePreview.DocumentQuoteDepthAt(block) != 1 || block.After.List == null)
                    return Escape(text) + " table=" + block.InTable + " quote=" + MarkdownLivePreview.DocumentQuoteDepthAt(block) + " item=" + (block.After.List != null);
            }
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N87 bold inside summary preserves tag", delegate {
            string partial = AppliedEquals("<summary>title</summary>", 9, 2, Bold(), "<summary>**ti**tle</summary>");
            if (partial != null) return "partial: " + partial;
            string word = AppliedEquals("<summary>title</summary>", 11, 0, Bold(), "<summary>**title**</summary>");
            if (word != null) return "word: " + word;
            string whole = AppliedEquals("<summary>title</summary>", 0, 24, Bold(), "<summary>**title**</summary>");
            if (whole != null) return "whole: " + whole;
            return AppliedEquals("<dt>term</dt>", 0, 13, Bold(), "<dt>**term**</dt>");
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N87 italic inside cite preserves tag", delegate {
            string inner = AppliedEquals("<cite>work</cite>", 6, 4, Italic(), "<cite>*work*</cite>");
            if (inner != null) return "inner: " + inner;
            string whole = AppliedEquals("<cite>work</cite>", 0, 17, Italic(), "*<cite>work</cite>*");
            return whole;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N103 color on aligned div wraps inside block frame", delegate {
            return AppliedEquals("<div align=\"center\">hello</div>", 0, 31, Color("#FF0000"),
                "<div align=\"center\"><span style=\"color:#FF0000\">hello</span></div>");
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N88 mark and inline code mutual exclusion", delegate {
            string toggled = AppliedEquals("<mark>1 + 2 =</mark>", 0, 20, Code(), "`1 + 2 =`");
            if (toggled != null) return "toggle: " + toggled;
            var doc = new TextDocument("<mark>a=b</mark>");
            CommandResult split = MarkdownCommands.WrapTyped(doc, 8, "`", "`", "x", "`");
            if (split == null) return "split returned null";
            string invalid = ValidateEdits(doc.TextLength, split);
            if (invalid != null) return invalid;
            foreach (SourceEdit edit in split.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
            return doc.Text == "<mark>a=</mark>`x`<mark>b</mark>" ? null : "split got \"" + Escape(doc.Text) + "\"";
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N1 N100 inline math boundary guards", delegate {
            if (MarkdownCommands.ToggleInline(new TextDocument("$a + b$"), 0, 2, "`") != null) return "partial $a code allowed";
            string whole = AppliedEquals("$a + b$", 0, 7, Code(), "`$a + b$`");
            if (whole != null) return "whole math code: " + whole;
            if (MarkdownCommands.SetSpanColor(new TextDocument("<span style=\"color:red\">x $a + b$ y</span>"), 29, 6, null) != null)
                return "clear partial math span allowed";
            if (MarkdownCommands.SetSpanColor(new TextDocument("**bold** $a + b$"), 4, 7, "#FF0000") != null)
                return "color crossing bold into math allowed";
            if (MarkdownCommands.SetSpanColor(new TextDocument("$a + b$"), 2, 0, "#FF0000") != null)
                return "caret color inside math allowed";
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N2 armed strike and italic keeps both styles", delegate {
            var doc = new TextDocument(string.Empty);
            CommandResult strike = MarkdownCommands.ToggleInline(doc, 0, 0, "~~");
            CommandResult italic = MarkdownCommands.ToggleInline(doc, 0, 0, "*");
            if (strike == null || italic == null) return "arm returned null";
            var armed = new List<MainWindow.ArmedPair>();
            armed.Add(new MainWindow.ArmedPair { Open=strike.TypingOpen, Close=strike.TypingClose, Marker=strike.TypingMarker });
            armed.Add(new MainWindow.ArmedPair { Open=italic.TypingOpen, Close=italic.TypingClose, Marker=italic.TypingMarker });
            CommandResult wrap = MarkdownCommands.WrapTyped(doc, 0, MainWindow.CombineArmed(armed, true), MainWindow.CombineArmed(armed, false), "x", null);
            if (wrap == null) return "WrapTyped returned null";
            foreach (SourceEdit edit in wrap.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
            if (doc.Text != "~~*x*~~") return "got \"" + Escape(doc.Text) + "\"";
            var mismatchDoc = new TextDocument(string.Empty);
            CommandResult mismatch = MarkdownCommands.WrapTyped(mismatchDoc, 0, "~~", "**", "x", null);
            if (mismatch != null) {
                foreach (SourceEdit edit in mismatch.Edits) mismatchDoc.Replace(edit.Offset, edit.Length, edit.Text);
                if (mismatchDoc.Text == "~~x**") return "cross-paired ~~ with **";
            }
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N104 clear across span edges has no overlap", delegate {
            foreach (string marker in new[] { "**", "~~" }) {
                string input = "<span style=\"color:#FF0000\">" + marker + "hello</span><span style=\"color:#FF0000\"> </span>" + marker;
                var doc = new TextDocument(input);
                CommandResult res = MarkdownCommands.SetSpanColor(doc, 30, input.Length - 30, null);
                if (res == null) return marker + " returned null";
                string invalid = ValidateEdits(doc.TextLength, res);
                if (invalid != null) return marker + ": " + invalid;
                foreach (SourceEdit edit in res.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
                if (doc.Text.IndexOf("hello</span><span", StringComparison.Ordinal) >= 0)
                    return marker + " did not clear middle span: \"" + Escape(doc.Text) + "\"";
            }
            return null;
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N104 clear across span edges preserves unselected color after delimiter rewrite", delegate {
            const string input = "preface\n**<span style=\"color:red\">hello world</span> <span style=\"color:red\">z </span>**";
            var doc = new TextDocument(input);
            int start = input.IndexOf("world", StringComparison.Ordinal);
            int end = input.IndexOf("z ", StringComparison.Ordinal) + 2;
            CommandResult res = MarkdownCommands.SetSpanColor(doc, start, end - start, null);
            if (res == null) return "returned null";
            string invalid = ValidateEdits(doc.TextLength, res);
            if (invalid != null) return invalid;
            foreach (SourceEdit edit in res.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
            string result = doc.Text;
            if (res.SelectionStart < 0 || res.SelectionStart + res.SelectionLength > result.Length ||
                result.Substring(res.SelectionStart, res.SelectionLength) != "world z ")
                return "wrong selection in \"" + Escape(result) + "\"";
            int coloredSpans = 0;
            foreach (InlineHtml.Tag tag in InlineHtml.Parse(result).Values) {
                if (tag.Name != "span") continue;
                if (result.Substring(tag.Start, tag.End - tag.Start) != "<span style=\"color:red\">" ||
                    result.Substring(tag.End, tag.CloseStart - tag.End) != "hello ")
                    return "wrong color span in \"" + Escape(result) + "\"";
                coloredSpans++;
            }
            return coloredSpans == 1 ? null : "unselected color was removed";
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N95 rule below line 1 dashes emits stars", delegate {
            var doc = new TextDocument("---\nhello");
            CommandResult res = MarkdownCommands.InsertRule(doc, doc.TextLength);
            if (res == null) return "InsertRule returned null";
            string invalid = ValidateEdits(doc.TextLength, res);
            if (invalid != null) return invalid;
            foreach (SourceEdit edit in res.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
            if (doc.Text.IndexOf("***", StringComparison.Ordinal) < 0) return "got \"" + Escape(doc.Text) + "\"";
            return MarkdownLivePreview.FrontMatterEnd(doc) == 0 ? null : "turned into front matter";
        }));
        checks.Add(new KeyValuePair<string, Func<string>>("N99 N102 image and link setext and nested anchor guards", delegate {
            var imgDoc = new TextDocument("\n---");
            CommandResult img = MarkdownCommands.InsertImages(imgDoc, 0, new string[] { "pic.png" }, new string[] { "alt" });
            if (img == null) return "InsertImages returned null";
            string invalid = ValidateEdits(imgDoc.TextLength, img);
            if (invalid != null) return invalid;
            foreach (SourceEdit edit in img.Edits) imgDoc.Replace(edit.Offset, edit.Length, edit.Text);
            if (MarkdownLivePreview.IsSetextUnderline(imgDoc, imgDoc.GetLineByNumber(2), MarkdownLivePreview.CommandBlockScanLimit))
                return "image triggered setext: \"" + Escape(imgDoc.Text) + "\"";
            var linkDoc = new TextDocument("\n---");
            CommandResult link = MarkdownCommands.InsertLink(linkDoc, 0, 0, "https://example.com");
            if (link == null) return "InsertLink returned null";
            invalid = ValidateEdits(linkDoc.TextLength, link);
            if (invalid != null) return invalid;
            foreach (SourceEdit edit in link.Edits) linkDoc.Replace(edit.Offset, edit.Length, edit.Text);
            if (MarkdownLivePreview.IsSetextUnderline(linkDoc, linkDoc.GetLineByNumber(2), MarkdownLivePreview.CommandBlockScanLimit))
                return "link triggered setext: \"" + Escape(linkDoc.Text) + "\"";
            var anchorDoc = new TextDocument("<a href=\"https://a\">click</a>");
            if (MarkdownCommands.InsertLink(anchorDoc, 22, 0, "https://b") != null) return "caret inside <a> allowed";
            if (MarkdownCommands.InsertLink(anchorDoc, 20, 5, "https://b") != null) return "selection inside <a> allowed";
            return null;
        }));
        return checks;
    }

    static Func<TextDocument, int, int, CommandResult> Bold() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleInline(document, start, length, "**");
        };
    }

    static Func<TextDocument, int, int, CommandResult> Italic() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleInline(document, start, length, "*");
        };
    }

    static Func<TextDocument, int, int, CommandResult> Code() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleInline(document, start, length, "`");
        };
    }

    static Func<TextDocument, int, int, CommandResult> Color(string cssColor) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.SetSpanColor(document, start, length, cssColor);
        };
    }

    static string AppliedEquals(string input, int start, int length, Func<TextDocument, int, int, CommandResult> command, string expected) {
        var document = new TextDocument(input);
        CommandResult result = command(document, start, length);
        if (result == null) return "command returned null";
        string invalid = ValidateEdits(document.TextLength, result);
        if (invalid != null) return invalid;
        foreach (SourceEdit edit in result.Edits) document.Replace(edit.Offset, edit.Length, edit.Text);
        return document.Text == expected ? null : "got \"" + Escape(document.Text) + "\" expected \"" + Escape(expected) + "\"";
    }

    static string ArmedCodeThenBold() {
        var document = new TextDocument(string.Empty);
        CommandResult code = MarkdownCommands.ToggleInline(document, 0, 0, "`");
        CommandResult bold = MarkdownCommands.ToggleInline(document, 0, 0, "**");
        if (code == null || bold == null) return "arm returned null";
        var armed = new List<MainWindow.ArmedPair>();
        armed.Add(new MainWindow.ArmedPair { Open=code.TypingOpen, Close=code.TypingClose, Marker=code.TypingMarker });
        armed.Add(new MainWindow.ArmedPair { Open=bold.TypingOpen, Close=bold.TypingClose, Marker=bold.TypingMarker });
        CommandResult wrap = MarkdownCommands.WrapTyped(document, 0, MainWindow.CombineArmed(armed, true), MainWindow.CombineArmed(armed, false), "x", "`");
        if (wrap == null) return "WrapTyped returned null";
        foreach (SourceEdit edit in wrap.Edits) document.Replace(edit.Offset, edit.Length, edit.Text);
        return document.Text == "**`x`**" ? null : "got \"" + Escape(document.Text) + "\"";
    }

    static Func<TextDocument, int, int, CommandResult> Underline() {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleUnderline(document, start, length);
        };
    }

    static Func<TextDocument, int, int, CommandResult> Script(bool superscript) {
        return delegate(TextDocument document, int start, int length) {
            return MarkdownCommands.ToggleScript(document, start, length, superscript);
        };
    }

    static string AppliedContains(string input, int start, int length, Func<TextDocument, int, int, CommandResult> command, string expected, bool nullAllowed) {
        var document = new TextDocument(input);
        CommandResult result = command(document, start, length);
        if (result == null) return nullAllowed ? null : "command returned null";
        string invalid = ValidateEdits(document.TextLength, result);
        if (invalid != null) return invalid;
        foreach (SourceEdit edit in result.Edits) document.Replace(edit.Offset, edit.Length, edit.Text);
        return document.Text.IndexOf(expected, StringComparison.Ordinal) >= 0 ? null : "got \"" + Escape(document.Text) + "\"";
    }

    static string SeamEnter(string input, int caret) {
        var document = new TextDocument(input);
        CommandResult result = MarkdownStructuralInput.Enter(document, caret, 0, true);
        if (result == null) return "Enter returned null";
        List<DocumentHistory.Edit> parts = MainWindow.PrepareCommandParts(document, result);
        foreach (DocumentHistory.Edit part in parts) document.Replace(part.At, part.Removed.Length, part.Inserted);
        string applied = document.Text;
        foreach (DocumentHistory.Edit part in parts) document.Replace(part.At, part.Inserted.Length, part.Removed);
        if (ModeLines.Canonical(applied) != "A\n\nB") return "got \"" + Escape(applied) + "\"";
        return document.Text == input ? null : "undo got \"" + Escape(document.Text) + "\"";
    }

    // Rows are operation ("slug" or "target"), input, expected.
    static string[][] BuildAnchorCases() {
        return new string[][] {
            new string[] { "slug", "제목", "제목" },
            new string[] { "slug", "한글 제목", "한글-제목" },
            new string[] { "slug", "Hello World", "hello-world" },
            new string[] { "slug", "  앞뒤 공백  ", "앞뒤-공백" },
            new string[] { "slug", "A & B", "a--b" },
            new string[] { "slug", "C# 기초", "c-기초" },
            new string[] { "slug", "snake_case 이름", "snake_case-이름" },
            new string[] { "slug", "dot.name", "dotname" },
            new string[] { "slug", "a  b", "a--b" },
            new string[] { "slug", "", "" },
            new string[] { "target", "#제목", "제목" },
            new string[] { "target", "#HELLO-World", "hello-world" },
            new string[] { "target", "#%ED%95%9C%EA%B8%80", "한글" }
        };
    }
}
public partial class MainWindow {
    internal static int VerifyMarkdownCommands(string outDir) { return MarkdownCommandsProbe.Run(outDir); }
}
}
