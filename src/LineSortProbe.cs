#if PROBES
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace MDNote {
public partial class MainWindow {
    internal int ProbeUndoDepth { get { return History.UndoDepth; } }
    internal string ProbeStatusNotice { get { return statusNotice; } }
    internal bool ProbeLiveAttached { get { return LivePreviewAttached; } }
    internal string ProbeText(string key) { return T(key); }
    internal System.Windows.Controls.MenuItem[] ProbeBodyLineItems(int offset) { PrepareBodyMenu(offset); return new[] { bodySortUp, bodySortDown, bodyUnique }; }
    internal bool ProbeBodyLineSeparator { get { return bodySepLines.Visibility == System.Windows.Visibility.Visible; } }
    internal void ProbeLineSortView(string value, bool plain, bool sourceView) {
        textMode = plain;
        SetText(value);
        SetMode(true);
        loading = true;
        preview.IsChecked = sourceView;
        loading = false;
        SwitchSurface();
    }
}

internal static class LineSortProbe {
    static readonly List<string> report = new List<string>();
    static int failures;

    static void Check(string name, bool ok, string detail) {
        report.Add((ok ? "PASS " : "FAIL ") + name + (ok || String.IsNullOrEmpty(detail) ? "" : ": " + detail));
        if (!ok) failures++;
    }
    static string Show(string text) { return text == null ? "(null)" : text.Replace("\r", "\\r").Replace("\n", "\\n"); }
    static void Pump() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }

    internal static int Run(string dir) {
        Directory.CreateDirectory(dir);
        report.Clear();
        failures = 0;
        foreach (string stale in new[] { "line-sort-probe-PASS.txt", "line-sort-probe-FAIL.txt" }) File.Delete(Path.Combine(dir, stale));
        CultureInfo culture = Thread.CurrentThread.CurrentCulture;
        try {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ko-KR");
            Ordering();
            Allowed();
            Refused();
            PlainText();
            Generated();
            Windowed();
        } catch (Exception ex) {
            Check("unhandled exception", false, ex.ToString());
        } finally {
            Thread.CurrentThread.CurrentCulture = culture;
        }
        File.WriteAllLines(Path.Combine(dir, "line-sort-probe.txt"), report.ToArray(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, failures == 0 ? "line-sort-probe-PASS.txt" : "line-sort-probe-FAIL.txt"),
            failures == 0 ? "PASS" : "FAIL (" + failures + ")", new UTF8Encoding(false));
        return failures == 0 ? 0 : 1;
    }

    static int Compared(string a, string b) {
        CompareInfo culture = CultureInfo.CurrentCulture.CompareInfo;
        var buffer = new List<byte>();
        return LineSortCommands.Compare(LineSortCommands.SortKeyOf(a, 0, culture, buffer), LineSortCommands.SortKeyOf(b, 0, culture, buffer));
    }
    static void Ordering() {
        Check("order 2 before 10", Compared("2화", "10화") < 0, "");
        Check("order leading zeros tie", Compared("제007화", "제7화") == 0, "");
        Check("order case tie", Compared("Alpha", "aLPHA") == 0, "");
        Check("order Korean", Compared("가나", "나가") < 0 && Compared("가", "가나") < 0, "");
        Check("order number after shared text", Compared("a", "a1") < 0 && Compared("a1", "a1b") < 0 && Compared("A1", "a2") < 0, "");
        Check("order very long digits", Compared(new string('9', 5000), "1" + new string('0', 5000)) < 0 &&
            Compared(new string('0', 9000) + "7", "8") < 0, "");
        var samples = new List<string> { "", " ", "0", "00", "-0.67:-0.33:0.33", "0.67:-0.33:0.33", "-0.67:0.33:-0.33", "co-op", "coop", "co op",
            "a\u0301", "\u00e1", "\ud800", "\ud83d\ude00", "\u0001", "가1", "가01나", "가1나", "１", "a\0b", "2", "10", "1e5" };
        var random = new Random(291);
        const string letters = "aA-'1290 가나.\u0301";
        for (int i = 0; i < 60; i++) {
            var text = new StringBuilder();
            for (int n = random.Next(1, 9); n > 0; n--) text.Append(letters[random.Next(letters.Length)]);
            samples.Add(text.ToString());
        }
        int broken = 0;
        foreach (string a in samples) foreach (string b in samples) {
            int ab = Compared(a, b);
            if (Math.Sign(ab) != -Math.Sign(Compared(b, a))) broken++;
            if (ab <= 0) foreach (string c in samples) if (Compared(b, c) <= 0 && Compared(a, c) > 0) broken++;
        }
        Check("order is total and transitive", broken == 0, "violations=" + broken);
        var liveSamples = new List<string>();
        foreach (string s in samples) if (s.Trim().Length != 0) liveSamples.Add(s);
        liveSamples.AddRange(new[] { "\uFEFF2", "\u00AD2", "\u200B2", "item 1\uFEFF", "item 1" });
        int liveCount = liveSamples.Count;
        var cmp = new int[liveCount, liveCount];
        for (int i = 0; i < liveCount; i++) {
            for (int j = 0; j < liveCount; j++) {
                if (i == j) continue;
                var doc = new TextDocument(liveSamples[i] + "\n" + liveSamples[j]);
                var plan = LineSortCommands.Prepare(doc, 1, 2, LineSortMode.Ascending, false);
                if (plan.Command != null) cmp[i, j] = 1;
            }
        }
        int liveBroken = 0;
        var vDetail = new StringBuilder();
        for (int i = 0; i < liveCount; i++) {
            for (int j = 0; j < liveCount; j++) {
                int ij = cmp[i, j] != 0 ? 1 : (cmp[j, i] != 0 ? -1 : 0);
                if (cmp[i, j] != 0 && cmp[j, i] != 0) { liveBroken++; if (liveBroken <= 10) vDetail.Append("ANTI(" + i + "," + j + ") "); }
                if (ij <= 0) {
                    for (int k = 0; k < liveCount; k++) {
                        int jk = cmp[j, k] != 0 ? 1 : (cmp[k, j] != 0 ? -1 : 0);
                        int ik = cmp[i, k] != 0 ? 1 : (cmp[k, i] != 0 ? -1 : 0);
                        if (jk <= 0 && ik > 0) { liveBroken++; if (liveBroken <= 10) vDetail.Append("TR(" + Show(liveSamples[i]) + "|" + Show(liveSamples[j]) + "|" + Show(liveSamples[k]) + ") "); }
                    }
                }
            }
        }
        Check("live Prepare order is total and transitive", liveBroken == 0, "violations=" + liveBroken + " " + vDetail);
    }

    static string Apply(TextDocument document, CommandResult command) {
        foreach (SourceEdit edit in command.Edits) document.Replace(edit.Offset, edit.Length, edit.Text);
        return document.GetText(command.SelectionStart, command.SelectionLength);
    }
    static void Case(string name, string text, int first, int last, LineSortMode mode, bool markdown, string expected) {
        var document = new TextDocument(text);
        var plan = LineSortCommands.Prepare(document, first, last, mode, markdown);
        if (expected == null) {
            Check(name + " has nothing to do", plan.Refusal == MarkdownLivePreview.LineOrderRefusal.None && plan.Command == null, "refusal=" + plan.Refusal);
            return;
        }
        if (plan.Command == null) { Check(name, false, "refusal=" + plan.Refusal); return; }
        int start = document.GetLineByNumber(first).Offset;
        string selected = Apply(document, plan.Command);
        int end = document.GetLineByNumber(last - plan.Removed).EndOffset;
        Check(name, document.Text == expected && selected == document.GetText(start, end - start), Show(document.Text) + " selected=" + Show(selected));
    }
    static void Allowed() {
        LineSortMode up = LineSortMode.Ascending, down = LineSortMode.Descending, once = LineSortMode.Unique;
        Case("numbers", "10화\n2화\n1화", 1, 3, up, true, "1화\n2화\n10화");
        Case("numbers down", "10화\n2화\n1화\n30화", 1, 4, down, true, "30화\n10화\n2화\n1화");
        Case("Korean", "앞\n\n나비\n가지\n다람쥐\n\n뒤", 3, 5, up, true, "앞\n\n가지\n나비\n다람쥐\n\n뒤");
        Case("CRLF", "b\r\na\r\n", 1, 2, up, true, "a\r\nb\r\n");
        Case("mixed breaks and open last line", "c\r\nb\na", 1, 3, up, true, "a\r\nb\nc");
        Case("unicode separators stay in place", "c\u2028b\u2029a", 1, 3, up, true, "a\u2028b\u2029c");
        Case("unicode separator before LF", "a\u2028a\n\nz", 1, 3, once, true, "a\u2028\nz");
        Case("quoted list above a bare quote mark", "> - b\n> - a\n>\n\nz", 1, 2, up, true, "> - a\n> - b\n>\n\nz");
        Case("quoted list between quote gaps", "> - b\n> - a\n>\n> text", 1, 2, up, true, "> - a\n> - b\n>\n> text");
        Case("blank lines stay", "b\n\na\n\nz", 1, 4, up, true, "a\n\nb\n\nz");
        Case("ties keep order down", "A\na\nb", 1, 3, down, true, "b\nA\na");
        Case("ties keep order up", "A\na\nb", 1, 3, up, true, null);
        Case("bullets", "- 10\n- 2", 1, 2, up, true, "- 2\n- 10");
        Case("tasks move with their boxes", "- [x] b\n- [ ] a", 1, 2, up, true, "- [ ] a\n- [x] b");
        Case("ordered numbers stay", "9. c\n10. a\n11. b", 1, 3, up, true, "9. a\n10. b\n11. c");
        Case("quoted ordered numbers stay", "> 1. b\n> 2. a", 1, 2, up, true, "> 1. a\n> 2. b");
        Case("siblings of one sub list", "- p\n  - b\n  - a\n- q", 2, 3, up, true, "- p\n  - a\n  - b\n- q");
        Case("quotes", "> b\n> a", 1, 2, up, true, "> a\n> b");
        Case("quote gap stays", "> b\n>\n> a", 1, 3, up, true, "> a\n>\n> b");
        Case("deep quotes", ">> b\n>> a", 1, 2, up, true, ">> a\n>> b");
        Case("line formatting moves along", "**b** `x`\n[a](u)", 1, 2, up, true, "[a](u)\n**b** `x`");
        Case("hidden marks do not order", "**나비**\n가지\n*다람쥐*", 1, 3, up, true, "가지\n**나비**\n*다람쥐*");
        Case("numbers inside marks", "- **10화**\n- 3화\n- ==2화==", 1, 3, up, true, "- ==2화==\n- 3화\n- **10화**");
        Case("reference link sorts by its label", "b\n[a][r]\n\n[r]: <http://x.example/a b>", 1, 2, up, true, "[a][r]\nb\n\n[r]: <http://x.example/a b>");
        Case("unknown reference stays literal", "b\n[a][r]", 1, 2, down, true, null);
        Case("escaped mark is text", "a\n\\*b", 1, 2, up, true, "\\*b\na");
        Case("image sorts by its description", "![zeta](1.png)\nalpha", 1, 2, up, true, "alpha\n![zeta](1.png)");
        Case("full width numbers", "\uff11\uff10話\n\uff12話\n3話", 1, 3, up, true, "\uff12話\n3話\n\uff11\uff10話");
        Case("formatting above a selected blank", "**x\ny**\n\nb\na", 3, 5, up, true, "**x\ny**\n\na\nb");
        Case("formatting below a selected blank", "b\na\n\n**x\ny**", 1, 3, up, true, "a\nb\n\n**x\ny**");
        Case("formatting above in the same paragraph", "**x\ny**\nb\na", 3, 4, up, true, "**x\ny**\na\nb");
        Case("formatting below in the same paragraph", "b\na\n**x\ny**", 1, 2, up, true, "a\nb\n**x\ny**");
        Case("quoted formatting above", "> **x\n> y**\n> b\n> a", 3, 4, up, true, "> **x\n> y**\n> a\n> b");
        Case("quote between rules", "> ---\n> b\n> a\n>\n> ---", 2, 3, up, true, "> ---\n> a\n> b\n>\n> ---");
        Case("TXT marks are text", "가지\n**나비**", 1, 2, up, false, "**나비**\n가지");
        Case("duplicates", "a\nb\na\nc\nb", 1, 5, once, true, "a\nb\nc");
        Case("duplicates ignore end spaces", "a  \na\nb", 1, 3, once, true, "a  \nb");
        Case("duplicates keep case", "A\na", 1, 2, once, true, null);
        Case("duplicates keep blank lines", "a\n\n\na", 1, 4, once, true, "a\n\n");
        Case("duplicates mixed breaks", "a\r\nb\na\r\nc", 1, 4, once, true, "a\r\nb\nc");
        Case("duplicates keep the last break in place", "a\r\nb\r\na\nz", 1, 3, once, true, "a\r\nb\nz");
        Case("duplicates open last line", "a\r\nb\r\na", 1, 3, once, true, "a\r\nb");
        Case("duplicates never join CR and LF", "a\ra\n\nz", 1, 3, once, false, "a\r\n\nz");
        Case("ordered duplicates keep numbers", "5. a\n6. b\n7. a\n8. c", 1, 4, once, true, "5. a\n6. b\n7. c");
        Case("numbers below continue", "1. a\n2. b\n3. a\n4. c\n5. d\n\nz", 1, 3, once, true, "1. a\n2. b\n3. c\n4. d\n\nz");
        Case("numbers below continue in CRLF", "5. a\r\n6. a\r\n7. b\r\n", 1, 2, once, true, "5. a\r\n6. b\r\n");
        Case("numbers below keep their sub items", "8. a\n9. a\n10. b\n    - x\n11. c", 1, 2, once, true, "8. a\n9. b\n   - x\n10. c");
        Case("numbers below in a quote", "> 1. a\n> 2. a\n> 3. b\n\n1. z", 1, 2, once, true, "> 1. a\n> 2. b\n\n1. z");
        Case("equal numbers stay equal", "1. a\n1. a\n1. b", 1, 2, once, true, "1. a\n1. b");
        Case("another list below keeps its numbers", "1. a\n2. a\n\ntext\n\n3. b", 1, 2, once, true, "1. a\n\ntext\n\n3. b");
        foreach (string newline in new[] { "\n", "\r\n" }) {
            string name = newline == "\n" ? " LF" : " CRLF";
            Case("numbers stop at another list" + name, String.Join(newline, "1. tea", "2. tea", "3. coffee", "  - note", "1. start", "2. end"), 1, 2, once, true,
                String.Join(newline, "1. tea", "2. coffee", "  - note", "1. start", "2. end"));
            Case("numbers stop at another list that would continue" + name, String.Join(newline, "1. tea", "2. tea", "3. coffee", "  - note", "4. start"), 1, 2, once, true,
                String.Join(newline, "1. tea", "2. coffee", "  - note", "4. start"));
            Case("numbers continue behind a sub list" + name, String.Join(newline, "1. a", "2. a", "3. b", "   1. x", "   2. y", "4. c"), 1, 2, once, true,
                String.Join(newline, "1. a", "2. b", "   1. x", "   2. y", "3. c"));
            foreach (var block in new[] { new[] { "```", "7. code", "```" }, new[] { "$$", "x", "$$" }, new[] { "<table>", "<tr><td>A</td></tr>", "</table>" } })
                Case("numbers continue behind an owned " + block[0] + name, String.Join(newline, "1. a", "2. a", "3. b", "   " + block[0], "   " + block[1], "   " + block[2], "4. last"), 1, 2, once, true,
                    String.Join(newline, "1. a", "2. b", "   " + block[0], "   " + block[1], "   " + block[2], "3. last"));
            Case("numbers stop at a block outside the item" + name, String.Join(newline, "1. a", "2. a", "3. b", "```", "code", "```", "4. last"), 1, 2, once, true,
                String.Join(newline, "1. a", "2. b", "```", "code", "```", "4. last"));
            string broken = String.Join(newline, "1. A", "2. A", "5. B", "6. C"), kept = String.Join(newline, "1. A", "5. B", "6. C");
            Case("numbers below stay after a break" + name, broken, 1, 2, once, true, kept);
            Case("selected numbers stay after a break" + name, broken, 1, 4, once, true, kept);
            Case("numbers continue up to a later break" + name, String.Join(newline, "1. a", "2. a", "3. b", "7. c", "8. d"), 1, 2, once, true, String.Join(newline, "1. a", "2. b", "7. c", "8. d"));
            Case("numbers continue after the break they start from" + name, String.Join(newline, "1. x", "5. y", "6. y", "7. z", "8. w"), 1, 4, once, true, String.Join(newline, "1. x", "5. y", "6. z", "7. w"));
            Case("a repeated number line leaves the rest" + name, String.Join(newline, "1. a", "1. a", "2. b", "3. c"), 1, 3, once, true, String.Join(newline, "1. a", "2. b", "3. c"));
            Case("numbers from the middle of a list" + name, String.Join(newline, "1. a", "2. b", "3. a", "4. c"), 1, 4, once, true, String.Join(newline, "1. a", "2. b", "3. c"));
            Case("one number everywhere stays" + name, String.Join(newline, "1. a", "1. a", "1. b", "1. c"), 1, 3, once, true, String.Join(newline, "1. a", "1. b", "1. c"));
            Case("numbers stay when a shorter one would adopt the next list" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. c", "   - separate"), 1, 2, once, true,
                String.Join(newline, "7. a", "9. b", "10. c", "   - separate"));
            Case("numbers stay when a sub list would join the next list" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. c", "    - kid", "   - separate"), 1, 2, once, true,
                String.Join(newline, "7. a", "9. b", "10. c", "    - kid", "   - separate"));
            Case("numbers stay when a shorter one would adopt the text below" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. c", "", "   text"), 1, 2, once, true,
                String.Join(newline, "7. a", "9. b", "10. c", "", "   text"));
            Case("a shorter number moves its sub item" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. c", "    - kid"), 1, 2, once, true,
                String.Join(newline, "7. a", "8. b", "9. c", "   - kid"));
            Case("selected numbers stay with the numbers below" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. c", "   - separate"), 1, 3, once, true,
                String.Join(newline, "7. a", "9. b", "10. c", "   - separate"));
            Case("quoted selected numbers stay with the numbers below" + name, String.Join(newline, "> 7. a", "> 8. a", "> 9. b", "> 10. c", ">    - separate"), 1, 3, once, true,
                String.Join(newline, "> 7. a", "> 9. b", "> 10. c", ">    - separate"));
            Case("selected numbers stay when the last one would adopt the next list" + name, String.Join(newline, "8. a", "9. a", "10. b", "   - separate"), 1, 3, once, true,
                String.Join(newline, "8. a", "10. b", "   - separate"));
            Case("every selected run stays with the numbers below" + name, String.Join(newline, "1. x", "2. x", "3. y", "7. a", "8. a", "9. b", "10. c", "   - separate"), 1, 6, once, true,
                String.Join(newline, "1. x", "3. y", "7. a", "9. b", "10. c", "   - separate"));
            Case("several duplicates continue inside and below" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. a", "11. b", "12. c", "    - kid", "13. d"), 1, 5, once, true,
                String.Join(newline, "7. a", "8. b", "9. c", "   - kid", "10. d"));
            Case("duplicates continue to the end of the list" + name, String.Join(newline, "7. a", "8. a", "9. b", "10. b", "11. c", "", "after"), 1, 5, once, true,
                String.Join(newline, "7. a", "8. b", "9. c", "", "after"));
            Case("numbers continue behind an owned tilde fence" + name, String.Join(newline, "1. a", "2. a", "3. b", "   ~~~", "   code", "   ~~~", "4. c"), 1, 2, once, true,
                String.Join(newline, "1. a", "2. b", "   ~~~", "   code", "   ~~~", "3. c"));
            foreach (string quoted in new[] { "   > - quoted note", "   > 4. quoted item", "   > quoted text" })
                Case("numbers continue behind" + quoted + name, String.Join(newline, "1. alpha", "2. alpha", "3. beta", quoted, "4. gamma"), 1, 2, once, true,
                    String.Join(newline, "1. alpha", "2. beta", quoted, "3. gamma"));
        }
        Case("TXT numbers below stay", "1. a\n1. a\n3. b", 1, 2, once, false, "1. a\n3. b");
        Case("bullet duplicates", "- a\n- a\n- b", 1, 3, once, true, "- a\n- b");
        Case("quote separators are not duplicates", "> a\n>\n> b\n>\n> a", 1, 5, once, true, "> a\n>\n> b\n>");
    }

    static void Refuse(string name, string text, int first, int last, LineSortMode mode, MarkdownLivePreview.LineOrderRefusal expected) {
        var document = new TextDocument(text);
        var plan = LineSortCommands.Prepare(document, first, last, mode, true);
        Check("refuses " + name, plan.Refusal == expected && plan.Command == null && document.Text == text, "refusal=" + plan.Refusal + ", expected=" + expected);
    }
    static void Refused() {
        LineSortMode up = LineSortMode.Ascending, down = LineSortMode.Descending, once = LineSortMode.Unique;
        var structure = MarkdownLivePreview.LineOrderRefusal.Structure;
        var mixed = MarkdownLivePreview.LineOrderRefusal.Mixed;
        var dependent = MarkdownLivePreview.LineOrderRefusal.Dependent;
        var spanning = MarkdownLivePreview.LineOrderRefusal.Spanning;
        var position = MarkdownLivePreview.LineOrderRefusal.Position;
        Refuse("table rows", "| a | b |\n|---|---|\n| d | e |\n| c | f |", 3, 4, up, structure);
        Refuse("code", "```\nb\na\n```", 2, 3, up, structure);
        Refuse("math", "$$\nb\na\n$$", 2, 3, up, structure);
        Refuse("html", "<div>\nb\na\n</div>", 2, 3, up, structure);
        Refuse("details body", "<details>\nb\na\n</details>", 2, 3, up, structure);
        Refuse("html items", "<li>b\n<li>a", 1, 2, up, structure);
        Refuse("comment", "<!--\nb\n\na\n-->", 1, 5, up, structure);
        Refuse("headings", "# b\n# a", 1, 2, up, structure);
        Refuse("setext heading", "b\n===\na", 1, 3, up, structure);
        Refuse("rule", "b\n***\na", 1, 3, up, structure);
        Refuse("front matter", "---\nb: 1\na: 2\n---\nx", 2, 3, up, structure);
        Refuse("link definitions", "[b]: http://b.example\n[a]: http://a.example", 1, 2, up, structure);
        Refuse("text above a definition", "text\n[b]: http://b.example", 1, 2, down, structure);
        Refuse("footnote body", "[^1]: note\n    b\n    a", 2, 3, up, structure);
        Refuse("contents marker", "[TOC]\nb", 1, 2, up, structure);
        Refuse("quoted code", "> ```\n> b\n> a\n> ```", 2, 3, up, structure);
        Refuse("quoted table", "> | a | b |\n> |---|---|\n> | d | e |\n> | c | f |", 3, 4, up, structure);
        Refuse("oversized line", new string('b', MarkdownLivePreview.ParseLimit + 1) + "\na", 1, 2, up, structure);
        Refuse("indented child", "- b\n  - c\n- a", 1, 3, up, mixed);
        Refuse("item continuation", "- b\n  more\n- a", 1, 3, up, mixed);
        Refuse("bullet and number", "- b\n1. a", 1, 2, up, mixed);
        Refuse("list delimiters", "1. b\n2) a", 1, 2, up, mixed);
        Refuse("quote depths", "> b\n>> a", 1, 2, up, mixed);
        Refuse("paragraph and list", "b\n\n- a", 1, 3, up, mixed);
        Refuse("lazy quote line", "> b\na", 1, 2, up, mixed);
        Refuse("child after the range", "- b\n- a\n  - child", 1, 2, up, dependent);
        Refuse("child after a blank", "- b\n- a\n\n  child", 1, 2, up, dependent);
        Refuse("quoted child after a bare quote mark", "> - b\n> - a\n>\n>   child", 1, 2, up, dependent);
        Refuse("quote continuation after the range", "> b\n> a\nlazy", 1, 2, up, dependent);
        Refuse("underline after the range", "b\na\n---", 1, 2, up, dependent);
        Refuse("bold across lines", "**b\nc**\na", 1, 3, up, spanning);
        Refuse("code across lines", "`b\na`", 1, 2, up, spanning);
        Refuse("quoted bold across lines", "> **b\n> a**", 1, 2, up, spanning);
        Refuse("bold ending on the first selected line", "**x\ny**\na", 2, 3, up, spanning);
        Refuse("bold starting on the last selected line", "b\n**a\ny**", 1, 2, up, spanning);
        Refuse("bold reaching out of the range", "**x\nb\na\ny**", 2, 3, up, spanning);
        Refuse("quoted heading in a list", "- > # b\n- > # a", 1, 2, up, mixed);
        Refuse("quote and plain list items", "- > z\n- a", 1, 2, up, mixed);
        Refuse("reference link across lines", "[zeta\nalpha][r]\n\n[r]: https://example.com", 1, 2, up, spanning);
        Refuse("new reference link across lines", "alpha][r]\n[zeta\n\n[r]: https://example.com", 1, 2, up, position);
        Refuse("line that would head a table", "a | b\nz\n---|---", 1, 2, down, position);
        Refuse("alert title leaving the first row", "> [!NOTE]\n> b", 1, 2, down, position);
        Refuse("new formatting across lines", "b* x\na *y", 1, 2, up, position);
        Refuse("structure even without a change", "# a\n# b", 1, 2, up, structure);
        Refuse("duplicates in mixed kinds", "- a\n1. a", 1, 2, once, mixed);
        Refuse("a removal that adopts the next list", "8. a\n9. b\n10. a\n   - separate", 1, 3, once, position);
    }
    static void PlainText() {
        Case("TXT headings", "# b\n# a", 1, 2, LineSortMode.Ascending, false, "# a\n# b");
        Case("TXT code fence", "```\nb\na\n```", 1, 4, LineSortMode.Unique, false, "```\nb\na");
        Case("TXT numbers move", "2. a\n1. b", 1, 2, LineSortMode.Ascending, false, "1. b\n2. a");
        Case("TXT unicode blank stays", "b\n\u3000\na", 1, 3, LineSortMode.Ascending, false, "a\n\u3000\nb");
        Case("TXT BOM before number stays", "\uFEFF2\n10", 1, 2, LineSortMode.Ascending, false, null);
        Case("TXT BOM before number moves", "10\n\uFEFF2", 1, 2, LineSortMode.Ascending, false, "\uFEFF2\n10");
        Case("TXT soft hyphen before number moves", "10\n\u00AD2", 1, 2, LineSortMode.Ascending, false, "\u00AD2\n10");
        Case("TXT BOM tail stays tied", "item 1\uFEFF\nitem 1", 1, 2, LineSortMode.Ascending, false, null);
        Case("TXT soft hyphen tail stays tied", "item 1\u00AD\nitem 1", 1, 2, LineSortMode.Ascending, false, null);
    }

    static List<string> Shape(string text, bool withText, out List<string> breaks) {
        var document = new TextDocument(text);
        var result = new List<string>();
        MarkdownLivePreview.WalkBlocks(document.CreateSnapshot(), CancellationToken.None, delegate(MarkdownLivePreview.StreamBlockLine line) {
            var block = line.Block;
            var after = block.After;
            result.Add(String.Join("|", new[] { block.Kind.ToString(), block.InTable.ToString(), block.InMath.ToString(), block.InFence.ToString(),
                block.InHtmlTable.ToString(), block.IsThematicBreak.ToString(), block.IsToc.ToString(), block.InFrontMatter.ToString(), after.Setext.ToString(),
                after.Quote.ToString(), after.ItemQuote.ToString(), after.HtmlDepth.ToString(),
                after.List == null ? "-" : after.List.Depth + "/" + after.List.Indent + "/" + after.List.Delimiter + "/" + after.List.Task,
                withText ? line.Text : "" }));
        });
        breaks = new List<string>();
        foreach (DocumentLine line in document.Lines) breaks.Add(document.GetText(line.EndOffset, line.DelimiterLength));
        return result;
    }
    static void Generated() {
        string[] pool = { "b", "a", "c **x**", "a", "", "- a", "- b", "  - c", "1. a", "2. b", "> q", "> p", ">", ">> d", "---", "===", "$$", "```", "<div>", "</div>",
            "<details>", "</details>", "| a | b |", "|---|---|", "a | b", "[a]: x", "[^1]: n", "    i", "*s", "t*", "> ```", "> - a", "> - b", "<table>", "</table>", "[TOC]", "- [ ] t", "`", "    " };
        string[] endings = { "\n", "\r\n", "\r" };
        var random = new Random(2910);
        int applied = 0;
        string failed = null;
        for (int round = 0; round < 20000 && failed == null; round++) {
            int count = random.Next(2, 9);
            int near = random.Next(pool.Length);
            var text = new StringBuilder();
            for (int i = 0; i < count; i++) {
                text.Append(random.Next(3) == 0 ? pool[random.Next(pool.Length)] : pool[(near + random.Next(3)) % pool.Length]);
                if (i < count - 1 || random.Next(2) == 0) text.Append(endings[random.Next(4) == 0 ? random.Next(3) : 0]);
            }
            string original = text.ToString();
            var document = new TextDocument(original);
            if (document.LineCount < 2) continue;
            int first = random.Next(1, document.LineCount), last = random.Next(first + 1, document.LineCount + 1);
            var mode = (LineSortMode)random.Next(3);
            string head = document.GetText(0, document.GetLineByNumber(first).Offset);
            int tailAt = document.GetLineByNumber(last).EndOffset;
            string tail = document.GetText(tailAt, document.TextLength - tailAt);
            var plan = LineSortCommands.Prepare(document, first, last, mode, true);
            if (plan.Command == null) continue;
            applied++;
            Apply(document, plan.Command);
            string changed = document.Text;
            List<string> oldBreaks, newBreaks;
            List<string> before = Shape(original, false, out oldBreaks), after = Shape(changed, false, out newBreaks);
            bool ok = changed.StartsWith(head, StringComparison.Ordinal) && (changed.EndsWith(tail, StringComparison.Ordinal) || plan.Removed > 0);
            if (mode != LineSortMode.Unique) ok &= Same(before, after) && Same(oldBreaks, newBreaks);
            else {
                List<string> beforeText = Numberless(Shape(original, true, out oldBreaks)), afterText = Numberless(Shape(changed, true, out newBreaks));
                ok &= after.Count == before.Count - plan.Removed && Same(beforeText.GetRange(0, first - 1), afterText.GetRange(0, first - 1)) &&
                    Same(beforeText.GetRange(last, before.Count - last), afterText.GetRange(last - plan.Removed, before.Count - last));
            }
            if (!ok) failed = mode + " " + first + "-" + last + " [" + Show(original) + "] -> [" + Show(changed) + "]";
        }
        Check("generated documents keep structure", failed == null, failed);
        Check("generated documents exercised edits", applied > 200, "applied=" + applied);
        report.Add("INFO generated edits applied=" + applied);
    }
    static List<string> Numberless(List<string> rows) {
        return rows.ConvertAll(delegate(string row) { return System.Text.RegularExpressions.Regex.Replace(row, @"\d+(?=[.)] )", "0"); });
    }
    static bool Same(List<string> a, List<string> b) {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
    }

    static void Select(MainWindow window, int start, int length) { window.ProbeSource.Select(start, length); Pump(); }
    static void Windowed() {
        var window = new MainWindow { ShowActivated = false, ShowInTaskbar = false, Width = 900, Height = 640 };
        window.Show();
        Pump();
        try {
            foreach (string view in new[] { "live", "source", "txt" }) {
                bool plain = view == "txt", raw = view == "source";
                const string text = "앞\r\n\r\n10\n2\r\n1\r\n\r\n끝";
                window.ProbeLineSortView(text, plain, raw);
                Pump();
                var source = window.ProbeSource;
                Check(view + " surface", window.ProbeLiveAttached == (view == "live") && source.Document.Text == text, "attached=" + window.ProbeLiveAttached + " " + Show(source.Document.Text));
                int start = source.Document.GetLineByNumber(3).Offset, end = source.Document.GetLineByNumber(6).Offset;
                Select(window, start, 1);
                Check(view + " one line is not enough", !window.CanEditSelectedLines(), "");
                Select(window, start, source.Document.GetLineByNumber(4).Offset - start);
                Check(view + " one line ending at column 0 is not enough", !window.CanEditSelectedLines(), "");
                Select(window, start + 1, end - start - 1);
                Check(view + " several lines are enough", window.CanEditSelectedLines(), "");
                int depth = window.ProbeUndoDepth;
                var items = window.ProbeBodyLineItems(start + 1);
                Check(view + " body menu offers line commands", window.ProbeBodyLineSeparator && Array.TrueForAll(items, delegate(System.Windows.Controls.MenuItem item) {
                    return item.Visibility == System.Windows.Visibility.Visible && item.IsEnabled; }), "");
                items[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                Pump();
                string sorted = "앞\r\n\r\n1\n2\r\n10\r\n\r\n끝";
                Check(view + " sorts", source.Document.Text == sorted, Show(source.Document.Text));
                Check(view + " keeps the result selected", source.SelectedText == "1\n2\r\n10", Show(source.SelectedText));
                Check(view + " adds one undo step", window.ProbeUndoDepth == depth + 1, "depth=" + window.ProbeUndoDepth);
                Check(view + " reports the sort", window.ProbeStatusNotice == window.ProbeText("줄을 정렬했습니다."), window.ProbeStatusNotice);
                window.SortSelectedLines(false);
                Pump();
                Check(view + " sorted again adds nothing", window.ProbeUndoDepth == depth + 1 && source.Document.Text == sorted &&
                    window.ProbeStatusNotice == window.ProbeText("이미 정렬되어 있습니다."), window.ProbeStatusNotice);
                window.ProbeUndo();
                Pump();
                source = window.ProbeSource;
                Check(view + " one undo restores text and selection", source.Document.Text == text && source.SelectionStart == start + 1 && source.SelectionLength == end - start - 1,
                    Show(source.Document.Text) + " at=" + source.SelectionStart + "+" + source.SelectionLength);

                window.ProbeLineSortView("a\r\nb\r\na\r\n\r\nb\r\nc", plain, raw);
                Pump();
                source = window.ProbeSource;
                var area = source.TextArea;
                area.Selection = new RectangleSelection(area, new TextViewPosition(1, 1), new TextViewPosition(6, 2));
                Pump();
                Check(view + " rectangle covers lines", window.CanEditSelectedLines(), "");
                window.RemoveDuplicateLines();
                Pump();
                Check(view + " rectangle duplicates", source.Document.Text == "a\r\nb\r\n\r\nc" && source.SelectedText == source.Document.Text, Show(source.Document.Text));
                Check(view + " reports the count", window.ProbeStatusNotice == String.Format(window.ProbeText("중복된 줄 {0:N0}개를 지웠습니다."), 2), window.ProbeStatusNotice);

                if (!plain) {
                    window.ProbeLineSortView("# b\n# a", false, raw);
                    Pump();
                    source = window.ProbeSource;
                    Select(window, 0, source.Document.TextLength);
                    depth = window.ProbeUndoDepth;
                    window.SortSelectedLines(false);
                    Pump();
                    Check(view + " refusal changes nothing", source.Document.Text == "# b\n# a" && window.ProbeUndoDepth == depth &&
                        source.SelectionLength == source.Document.TextLength && !String.IsNullOrEmpty(window.ProbeStatusNotice), Show(source.Document.Text));
                    const string numbered = "1. a\r\n2. a\r\n3. b\r\n   ```\r\n   code\r\n   ```\r\n4. last\r\n9. far";
                    window.ProbeLineSortView(numbered, false, raw);
                    Pump();
                    source = window.ProbeSource;
                    int selected = source.Document.GetLineByNumber(2).EndOffset;
                    Select(window, 0, selected);
                    depth = window.ProbeUndoDepth;
                    window.RemoveDuplicateLines();
                    Pump();
                    Check(view + " renumbers below in one undo step", source.Document.Text == "1. a\r\n2. b\r\n   ```\r\n   code\r\n   ```\r\n3. last\r\n9. far" &&
                        source.SelectionStart == 0 && source.SelectedText == "1. a" && window.ProbeUndoDepth == depth + 1, Show(source.Document.Text) + " selected=" + Show(source.SelectedText));
                    window.ProbeUndo();
                    Pump();
                    source = window.ProbeSource;
                    Check(view + " one undo restores the numbers below", source.Document.Text == numbered && source.SelectionStart == 0 && source.SelectionLength == selected, Show(source.Document.Text));
                }
                Composition(window, view, plain, raw);
            }
            FoldAfterRemoval(window);
            FoldedView(window);
            ColumnMenu(window);
            window.ProbeSetMode(false);
            Pump();
            Select(window, 0, window.ProbeSource.Document.TextLength);
            string reading = window.ProbeSource.Document.Text;
            window.SortSelectedLines(true);
            Pump();
            Check("reading mode hides the line commands", Array.TrueForAll(window.ProbeBodyLineItems(0), delegate(System.Windows.Controls.MenuItem item) {
                return item.Visibility == System.Windows.Visibility.Collapsed; }) && !window.ProbeBodyLineSeparator, "");
            Check("reading mode is refused", !window.CanEditSelectedLines() && window.ProbeSource.Document.Text == reading, "");
            Large(window);
            window.ProbeSetMode(true);
            LargeMarkdown(window);
        } finally {
            window.ProbeMarkClean();
            window.Close();
            Pump();
        }
    }
    static void Composition(MainWindow window, string view, bool plain, bool raw) {
        window.ProbeLineSortView("b\na", plain, raw);
        Pump();
        var source = window.ProbeSource;
        Select(window, 0, 3);
        bool open = true;
        source.NativeCompositionOverride = delegate { return open; };
        try {
            source.SimulateImeComposition();
            window.SortSelectedLines(false);
            source.SimulateImeTimeout();
            Pump();
            Check(view + " waits for the composition", source.HasParkedCommand && source.Document.Text == "b\na", Show(source.Document.Text));
            open = false;
            source.SimulateImeTimeout();
            Pump();
            Check(view + " runs after the composition", !source.HasParkedCommand && source.Document.Text == "a\nb", Show(source.Document.Text));
        } finally {
            source.NativeCompositionOverride = null;
            source.ResetCompositionSimulation();
        }
        Pump();
    }
    static void FoldAfterRemoval(MainWindow window) {
        window.ProbeLineSortView("a\nb\na\n# H\nbody", false, false);
        Pump();
        bool folded = window.ProbeHeadingFoldClick(4, true, false);
        Pump();
        Select(window, 0, 5);
        window.RemoveDuplicateLines();
        Pump();
        Check("fold below the range survives", folded && window.ProbeSource.Document.Text == "a\nb\n# H\nbody" && window.ProbeLineHeadingCollapsed(4),
            "folded=" + folded + " " + Show(window.ProbeSource.Document.Text));
        foreach (string text in new[] { "a\nb\na\n# H\nbody", "a\r\nb\r\na\n# H\r\nbody" }) {
            window.ProbeLineSortView(text, false, false);
            Pump();
            folded = window.ProbeHeadingFoldClick(4, true, false);
            Pump();
            Select(window, 0, window.ProbeSource.Document.GetLineByNumber(3).EndOffset);
            window.RemoveDuplicateLines();
            Pump();
            bool kept = window.ProbeLineHeadingCollapsed(4);
            window.ProbeUndo();
            Pump();
            Check("fold below the range survives undo " + Show(text), folded && kept && window.ProbeSource.Document.Text == text && window.ProbeLineHeadingCollapsed(5),
                "folded=" + folded + " kept=" + kept + " " + Show(window.ProbeSource.Document.Text));
        }
    }
    static void FoldedView(MainWindow window) {
        foreach (bool folds in new[] { true, false }) foreach (bool unique in new[] { true, false }) {
            string name = (unique ? "removing duplicates" : "sorting") + (folds ? " below folds" : " without folds");
            string text = V290Probe.FoldedView("b\na\nb", folds), changed = V290Probe.FoldedView(unique ? "b\na" : "a\nb\nb", folds);
            window.ProbeLineSortView(text, false, false);
            Pump();
            bool ready = V290Probe.PlaceFoldedView(window, folds);
            Select(window, window.ProbeSource.Document.GetLineByNumber(window.ProbeLineOf("b")).Offset, 5);
            string top = window.ProbeTopLine(), headings = window.ProbeFoldedHeadings;
            int depth = window.ProbeUndoDepth;
            if (unique) window.RemoveDuplicateLines(); else window.SortSelectedLines(false);
            Settle();
            Check(name + " keeps the view", ready && window.ProbeSource.Document.Text == changed && window.ProbeTopLine() == top, "ready=" + ready + " " + top + " became " + window.ProbeTopLine());
            Check(name + " keeps the folds", window.ProbeFoldedHeadings == headings && (!folds || window.ProbeLineFolded(window.ProbeLineOf("hidden 1"))), window.ProbeFoldedHeadings);
            Check(name + " adds one undo step", window.ProbeUndoDepth == depth + 1, "depth=" + window.ProbeUndoDepth);
            window.ProbeUndo();
            Settle();
            Check(name + " undo keeps the view", window.ProbeSource.Document.Text == text && window.ProbeTopLine() == top, top + " became " + window.ProbeTopLine());
            Check(name + " undo keeps the folds", window.ProbeFoldedHeadings == headings && (!folds || window.ProbeLineFolded(window.ProbeLineOf("hidden 1"))), window.ProbeFoldedHeadings);
        }
    }
    static void Settle() {
        for (int i = 0; i < 4; i++) {
            Pump();
            Thread.Sleep(20);
        }
    }
    static void ColumnMenu(MainWindow window) {
        window.ProbeLineSortView("b\na", false, false);
        Pump();
        var area = window.ProbeSource.TextArea;
        area.Selection = new RectangleSelection(area, new TextViewPosition(1, 1), new TextViewPosition(2, 1));
        Pump();
        window.ProbeBodyLineItems(0);
        Check("zero width column selection offers line commands", window.CanEditSelectedLines() && window.ProbeBodyLineSeparator, "");
    }
    static void LargeMarkdown(MainWindow window) {
        const int count = 100000;
        foreach (string kind in new[] { "paragraphs", "list", "quote" }) foreach (bool raw in new[] { false, true }) {
            var text = new StringBuilder();
            for (int i = 0; i < count; i++) {
                text.Append(kind == "list" ? "- " : kind == "quote" ? "> " : "").Append("줄 **").Append((i * 7919L) % count).Append("** 끝");
                if (i < count - 1) text.Append(kind == "paragraphs" && i % 5 == 4 ? "\r\n\r\n" : "\r\n");
            }
            string original = text.ToString();
            window.ProbeLineSortView(original, false, raw);
            Pump();
            var document = window.ProbeSource.Document;
            foreach (bool all in new[] { false, true }) {
                int start = all ? 0 : document.GetLineByNumber(document.LineCount - 1).Offset;
                Select(window, start, document.TextLength - start);
                var watch = Stopwatch.StartNew();
                window.SortSelectedLines(true);
                watch.Stop();
                Pump();
                report.Add("INFO large MD " + kind + (raw ? " source" : " live") + (all ? " all" : " last two") + ": " + watch.ElapsedMilliseconds + " ms, changed=" + (document.Text != original) + ", " + window.ProbeStatusNotice);
            }
        }
        window.ProbeLineSortView("", true, false);
        Pump();
    }
    static void Large(MainWindow window) {
        const int count = 200000;
        var random = new Random(7);
        var text = new StringBuilder();
        for (int i = 0; i < count; i++) text.Append("줄 ").Append(random.Next(count)).Append(i < count - 1 ? "\r\n" : "");
        string original = text.ToString();
        window.ProbeLineSortView(original, true, false);
        Pump();
        Select(window, 0, original.Length);
        var watch = Stopwatch.StartNew();
        window.SortSelectedLines(false);
        watch.Stop();
        Pump();
        string[] rows = window.ProbeSource.Document.Text.Split(new[] { "\r\n" }, StringSplitOptions.None);
        bool ordered = rows.Length == count;
        for (int i = 1; ordered && i < rows.Length; i++) ordered = Int32.Parse(rows[i - 1].Substring(2)) <= Int32.Parse(rows[i].Substring(2));
        Check("large TXT sorts by value", ordered && window.ProbeSource.Document.TextLength == original.Length, "rows=" + rows.Length);
        report.Add("INFO large TXT " + count + " lines, one run: " + watch.ElapsedMilliseconds + " ms");
        window.ProbeUndo();
        Pump();
        Check("large TXT undo", window.ProbeSource.Document.Text == original, "");
        window.ProbeLineSortView("", true, false);
        Pump();
    }
}
}
#endif
