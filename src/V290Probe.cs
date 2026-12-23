#if PROBES
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal static int VerifyV290(string outDir) {
        return V290Probe.Run(outDir);
    }
    internal SourceEditor ProbeSource { get { return source; } }
    internal void ProbeSetMode(bool edit) {
        if (!edit) ProbeMarkClean();
        SetMode(edit);
    }
    internal void ProbeMarkClean() {
        if (source != null && source.Document != null) {
            text = source.Document.Text;
            saved = text;
            History.Clear();
            savedBaseline = null;
            recoveredDocument = false;
            sourceSnapshotDirty = false;
        }
        foreach (var tab in documents) {
            tab.Dirty = false;
            tab.Recovered = false;
            tab.SavedBaseline = null;
            tab.History.Clear();
            if (tab.Source != null && tab.Source.Document != null) tab.Text = tab.Source.Document.Text;
            tab.Saved = tab.Text ?? "";
        }
    }
    internal void ProbeRunLineMove(bool duplicate, bool up) { RunLineMove(duplicate, up); }
    internal void ProbeUndo() { RestoreEditorHistory(false); }
    internal void ProbeRedo() { RestoreEditorHistory(true); }
    internal int ProbeOutlineHeadingCount { get { return outlineHeadingItems == null ? -1 : outlineHeadingItems.Length; } }
    internal void ProbeNewFile() { NewFile(); }
    internal void ProbeShowOutline(bool on) { SetOutlinePanel(on); }
    internal bool ProbeHeadingFoldCaret() {
        return LivePreviewAttached && livePreview != null && livePreview.ToggleHeadingFoldAtCaret();
    }
    internal bool ProbeLineHeadingCollapsed(int lineNumber) {
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        if (lineNumber < 1 || lineNumber > source.Document.LineCount) return false;
        return livePreview.IsHeadingCollapsedLine(source.Document.GetLineByNumber(lineNumber));
    }
    internal bool ProbeLineFolded(int lineNumber) {
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        if (lineNumber < 1 || lineNumber > source.Document.LineCount) return false;
        return livePreview.IsUserCollapsedLine(source.Document.GetLineByNumber(lineNumber));
    }
    internal bool ProbeLineOnScreen(int lineNumber) {
        if (lineNumber < 1 || lineNumber > source.Document.LineCount || ProbeLineFolded(lineNumber)) return false;
        UpdateLayout();
        var view = source.TextArea.TextView;
        view.EnsureVisualLines();
        double top = view.GetVisualTopByDocumentLine(lineNumber) - view.VerticalOffset;
        return top > -1 && top < view.ActualHeight - 1;
    }
    internal string ProbeTopLine() {
        UpdateLayout();
        var view = source.TextArea.TextView;
        view.EnsureVisualLines();
        var line = view.GetDocumentLineByVisualTop(view.VerticalOffset);
        return source.Document.GetText(line) + " @" + Math.Round(view.GetVisualTopByDocumentLine(line.LineNumber) - view.VerticalOffset);
    }
    internal int ProbeLineOf(string value) {
        for (var line = source.Document.GetLineByNumber(1); line != null; line = line.NextLine)
            if (source.Document.GetText(line) == value) return line.LineNumber;
        return 0;
    }
    internal string ProbeFoldedHeadings {
        get {
            if (!LivePreviewAttached || livePreview == null) return "no live view";
            string found = "";
            for (var line = source.Document.GetLineByNumber(1); line != null; line = line.NextLine)
                if (livePreview.HeadingFoldBelow(line) != null) found += source.Document.GetText(line).TrimStart('#', ' ') + " ";
            return found.TrimEnd();
        }
    }
    internal bool ProbeHeadingFoldClick(int lineNumber, bool ctrl, bool shift) {
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        var view = source.TextArea.TextView;
        view.EnsureVisualLines();
        var docLine = source.Document.GetLineByNumber(lineNumber);
        var visual = view.GetOrConstructVisualLine(docLine);
        if (visual == null || visual.IsDisposed) return false;
        Point docPt = visual.GetVisualPosition(Math.Min(1, visual.VisualLength), ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
        Point viewPt = new Point(docPt.X - view.HorizontalOffset, docPt.Y - view.VerticalOffset);
        return livePreview.ToggleHeadingFoldAt(viewPt, ctrl, shift);
    }
    internal bool ProbeHeadingFoldBadgeClick(int lineNumber, bool ctrl, bool shift) {
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        var view = source.TextArea.TextView;
        view.EnsureVisualLines();
        var docLine = source.Document.GetLineByNumber(lineNumber);
        var visual = view.GetOrConstructVisualLine(docLine);
        if (visual == null || visual.IsDisposed) return false;
        var info = livePreview.Info(docLine);
        Rect rect;
        if (!livePreview.TryHeadingFoldRect(view, visual, info, out rect)) return false;
        return livePreview.ToggleHeadingFoldAt(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), ctrl, shift);
    }
    internal bool ProbeVerifyPostSpaceImeSpan(string initialText, int insideOffset, string committedWord, out bool mappedInside, out bool hasBg, out string detail) {
        mappedInside = false; hasBg = false; detail = "";
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        bool oldHide = hideMarkers;
        try {
            hideMarkers = true;
            UpdateLivePreview();
            SetText(initialText);
            source.TextArea.TextView.EnsureVisualLines();
            source.CaretOffset = insideOffset;
            source.TextArea.PerformTextInput(" ");
            int afterSpace = source.CaretOffset;
            int landed;
            if (!source.TryInsertCommittedText(source.CaretOffset, committedWord, out landed)) { detail = "commit-fail"; return false; }
            int caret = source.CaretOffset;
            int styleOffset = livePreview.ImeStyleOffsetAt(caret);
            mappedInside = styleOffset < caret;
            hasBg = livePreview.ImeSpanBackgroundAt(styleOffset, caret) != null;
            detail = "hide=" + hideMarkers + " afterSp=" + afterSpace + " caret=" + caret + " style=" + styleOffset + " doc=" + source.Document.Text;
            return true;
        } finally {
            hideMarkers = oldHide;
            UpdateLivePreview();
        }
    }
    internal bool ProbeVerifyDirectCloseNoImeBg(out string detail) {
        detail = "";
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return false;
        bool oldHide = hideMarkers;
        try {
            hideMarkers = true;
            UpdateLivePreview();
            SetText("`코드");
            source.TextArea.TextView.EnsureVisualLines();
            source.CaretOffset = 3;
            source.TextArea.PerformTextInput("`");
            int caret = source.CaretOffset;
            int styleOffset = livePreview.ImeStyleOffsetAt(caret);
            bool hasBg = livePreview.ImeSpanBackgroundAt(styleOffset, caret) != null;
            detail = "caret=" + caret + " style=" + styleOffset + " bg=" + hasBg + " doc=" + source.Document.Text;
            return styleOffset == caret && !hasBg;
        } finally {
            hideMarkers = oldHide;
            UpdateLivePreview();
        }
    }
    internal bool ProbeOutlineDropSeamMatch(out string detail) {
        detail = "";
        if (source == null || source.Document == null || outline == null) return false;
        var doc = source.Document;
        outline.UpdateLayout();
        var rows = new List<TreeViewItem>();
        Action<ItemsControl> collect = null;
        collect = delegate(ItemsControl parent) {
            foreach (object item in parent.Items) {
                var tvi = item as TreeViewItem ?? parent.ItemContainerGenerator.ContainerFromItem(item) as TreeViewItem;
                if (tvi == null) continue;
                rows.Add(tvi);
                if (tvi.IsExpanded) collect(tvi);
            }
        };
        collect(outline);
        if (rows.Count < 6) { detail = "rows=" + rows.Count; return false; }
        dragHeadings = HeadingStructure.Capture(doc, CancellationToken.None);
        OutlineReorder.PrepareBoundaries(doc, dragHeadings.Entries);
        outlineDragSourceIndex = 2; // ### 2-1
        outlineDragging = true;
        outlineDragScroller = ScrollViewerIn(outline);
        try {
            var r22 = rows[3]; var r3 = rows[4]; var r31 = rows[5];
            var h22 = r22.Template.FindName("Row", r22) as FrameworkElement;
            var h3 = r3.Template.FindName("Row", r3) as FrameworkElement;
            var h31 = r31.Template.FindName("Row", r31) as FrameworkElement;
            if (h22 == null || h3 == null || h31 == null) { detail = "missing Row"; return false; }
            Point o22 = h22.TranslatePoint(new Point(), outline);
            Point o3 = h3.TranslatePoint(new Point(), outline);
            Point o31 = h31.TranslatePoint(new Point(), outline);
            UpdateOutlineDrop(new Point(o22.X + 10, o22.Y + h22.ActualHeight - 2));
            Rect e1 = outlineDropLine != null && outlineDropLine.Visibility == Visibility.Visible ? outlineDropLine.Edge : Rect.Empty;
            UpdateOutlineDrop(new Point(o3.X + 10, o3.Y + 2));
            Rect e2 = outlineDropLine != null && outlineDropLine.Visibility == Visibility.Visible ? outlineDropLine.Edge : Rect.Empty;
            UpdateOutlineDrop(new Point(o3.X + 10, o3.Y + h3.ActualHeight - 2));
            Rect e3 = outlineDropLine != null && outlineDropLine.Visibility == Visibility.Visible ? outlineDropLine.Edge : Rect.Empty;
            UpdateOutlineDrop(new Point(o31.X + 10, o31.Y + 2));
            Rect e4 = outlineDropLine != null && outlineDropLine.Visibility == Visibility.Visible ? outlineDropLine.Edge : Rect.Empty;
            bool ok = !e1.IsEmpty && e1 == e2 && !e3.IsEmpty && e3 == e4;
            detail = "22b=" + e1 + " 3t=" + e2 + " 3b=" + e3 + " 31t=" + e4;
            return ok;
        } finally {
            CancelOutlineDrag();
        }
    }
    internal void ProbeSetDark(bool on) { SetDark(on); }
    internal void ProbeHoverHeadingLine(int lineNumber) {
        if (!LivePreviewAttached || livePreview == null || source == null || source.Document == null) return;
        if (lineNumber < 1 || lineNumber > source.Document.LineCount) return;
        var docLine = source.Document.GetLineByNumber(lineNumber);
        var mi = livePreview.GetType().GetMethod("SetHeadingHover", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (mi != null) mi.Invoke(livePreview, new object[] { docLine });
    }
    internal DiffWindow ProbeOpenDiffWindow(int leftIndex = -1, int rightIndex = -1) {
        if (leftIndex >= 0 && leftIndex < documents.Count && rightIndex >= 0 && rightIndex < documents.Count)
            ShowDocumentDiff(documents[leftIndex], documents[rightIndex]);
        else
            ShowDocumentDiff();
        return diffWindow;
    }
    internal int ProbeTabCount { get { return documents.Count; } }
    internal bool ProbeCopyDiffHunkToRight(DiffWindow win, int hunkIndex) {
        if (win == null || win.CurrentResult == null || diffHostBridge == null) return false;
        if (hunkIndex < 0 || hunkIndex >= win.CurrentResult.Hunks.Count) return false;
        if (documents.Count < 2) return false;
        var leftOpt = MakeTabDiffOption(documents[0]);
        var rightOpt = MakeTabDiffOption(documents[1]);
        var leftSnap = diffHostBridge.CaptureSnapshot(leftOpt);
        var rightSnap = diffHostBridge.CaptureSnapshot(rightOpt);
        string[] leftLines = DocumentDiff.SplitLines(leftSnap.Text, CancellationToken.None);
        var h = win.CurrentResult.Hunks[hunkIndex];
        bool done = false, applied = false;
        diffHostBridge.BeginApplyHunk(rightOpt, rightSnap.Version, leftOpt, leftSnap.Version,
            h.RightStartLine, h.RightLineCount, leftLines, h.LeftStartLine, h.LeftLineCount,
            delegate(bool ok, string msg) { applied = ok; done = true; });
        int deadline = Environment.TickCount + 3000;
        while (!done && unchecked(Environment.TickCount - deadline) < 0) {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
            Dispatcher.PushFrame(frame);
            if (!done) Thread.Sleep(10);
        }
        return done && applied;
    }
}

internal static class V290Probe {
    static void Pump() {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { frame.Continue = false; }));
        Dispatcher.PushFrame(frame);
    }
    static void PumpWait(int ms) {
        int end = Environment.TickCount + ms;
        while (unchecked(Environment.TickCount - end) < 0) {
            Pump();
            Thread.Sleep(15);
        }
    }

    internal static string Chapters(int count) {
        var text = new StringBuilder();
        for (int i = 1; i <= count; i++) {
            text.Append("# C").Append(i).Append('\n');
            for (int j = 1; j <= 10; j++) text.Append("line ").Append(i).Append('.').Append(j).Append('\n');
            text.Append('\n');
        }
        return text.ToString();
    }
    internal static bool Fold(MainWindow window, params string[] headings) {
        bool folded = true;
        window.ProbeSource.Select(0, 0);
        PumpWait(30);
        foreach (string heading in headings) {
            int line = window.ProbeLineOf(heading);
            if (line == 0) return false;
            window.ProbeSource.ScrollToVerticalOffset(window.ProbeSource.TextArea.TextView.GetVisualTopByDocumentLine(line));
            window.UpdateLayout();
            PumpWait(30);
            folded &= window.ProbeHeadingFoldClick(line, true, false);
            PumpWait(30);
        }
        return folded;
    }
    internal static string FoldedView(string middle, bool folds) {
        var text = new StringBuilder();
        if (folds) {
            text.Append("<details>\n<summary>S</summary>\n");
            for (int i = 1; i <= 30; i++) text.Append("hidden ").Append(i).Append('\n');
            text.Append("</details>\n\n");
        }
        text.Append("# Folded\n");
        for (int i = 1; i <= 30; i++) text.Append("body ").Append(i).Append('\n');
        text.Append("\n# Open\n\n");
        for (int i = 1; i <= 60; i++) {
            if (i == 17) text.Append(middle).Append("\n\n");
            text.Append('p').Append(i).Append("\n\n");
        }
        return text.Append("# Tail\ntail 1\ntail 2\n").ToString();
    }
    internal static bool PlaceFoldedView(MainWindow window, bool folds) {
        window.ProbeSource.Select(0, 0);
        window.ProbeSource.ScrollToVerticalOffset(0);
        window.UpdateLayout();
        PumpWait(60);
        bool ready = !folds || window.ProbeLineFolded(window.ProbeLineOf("hidden 1")) && Fold(window, "# Folded", "# Tail");
        window.ProbeSource.ScrollToVerticalOffset(window.ProbeSource.TextArea.TextView.GetVisualTopByDocumentLine(window.ProbeLineOf("p12")) + 5);
        window.UpdateLayout();
        PumpWait(60);
        return ready && window.ProbeFoldedHeadings == (folds ? "Folded Tail" : "") && window.ProbeTopLine().StartsWith("p12 ", StringComparison.Ordinal);
    }

    internal static int Run(string outDir) {
        Directory.CreateDirectory(outDir);
        var lines = new List<string>();
        int failures = 0;
        Action<string, bool, string> check = delegate(string name, bool ok, string detail) {
            lines.Add((ok ? "PASS " : "FAIL ") + name + (String.IsNullOrEmpty(detail) ? "" : ": " + detail));
            if (!ok) failures++;
        };

        try {
            VerifyDiffEngine(check);
            VerifyOutlineReorderPure(check);

            var window = new MainWindow();
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Width = 1000;
            window.Height = 720;
            window.Show();
            Pump();
            try {
                VerifyHeadingFoldLive(window, check);
                VerifyOutlineReorderLive(window, check);
                VerifyChapterFoldsLive(window, check);
                VerifyLineChangeNavigation(window, check);
                VerifyNavHistoryLive(window, check);
                VerifyDiffWindowLive(window, check);
                string shotDir = Environment.GetEnvironmentVariable("MDNOTE_V290_SHOTS");
                if (!String.IsNullOrEmpty(shotDir)) CaptureV290Shots(window, shotDir);
            } finally {
                window.ProbeMarkClean();
                window.Close();
                Pump();
            }
        } catch (Exception ex) {
            check("unhandled exception", false, ex.ToString());
        }

        string report = Path.Combine(outDir, "v290-report.txt");
        File.WriteAllLines(report, lines.ToArray(), new UTF8Encoding(false));
        string marker = Path.Combine(outDir, failures == 0 ? "v290-PASS.txt" : "v290-FAIL.txt");
        File.WriteAllText(marker, failures == 0 ? "PASS" : "FAIL (" + failures + ")", new UTF8Encoding(false));
        return failures == 0 ? 0 : 1;
    }

    static void VerifyDiffEngine(Action<string, bool, string> check) {
        string left = "alpha\nhello world\nkeep1\nkeep2\nkeep3\nkeep4\nkeep5\nkeep6\nkeep7\nkeep8\n삭제줄\n끝";
        string right = "alpha\nhello MDNote\nkeep1\nkeep2\nkeep3\nkeep4\nkeep5\nkeep6\nkeep7\nkeep8\n추가줄1\n추가줄2\n끝";
        var opts = new DiffOptions { ContextLines = 2, DiffOnly = true };
        var res = DocumentDiff.Compute(DocumentDiff.SplitLines(left), DocumentDiff.SplitLines(right), opts, CancellationToken.None);
        check("diff finds 2 hunks", res.Hunks.Count == 2, "hunks=" + res.Hunks.Count);
        check("diff is exact (not approximate)", !res.IsApproximate, "");
        bool hasFold = false;
        int foldId = -1;
        foreach (var r in res.SideBySideRows) if (r.Kind == DiffRowKind.FoldedContext) { hasFold = true; foldId = r.FoldId; break; }
        check("diffOnly folds unchanged middle context", hasFold && res.SideBySideRows.Count < res.AllSideBySideRows.Count, "rows=" + res.SideBySideRows.Count + "/" + res.AllSideBySideRows.Count);
        if (hasFold) {
            var expanded = new HashSet<int>();
            expanded.Add(foldId);
            DocumentDiff.RebuildDisplayRows(res, opts, expanded);
            check("expanding fold restores all rows", res.SideBySideRows.Count == res.AllSideBySideRows.Count, "rows=" + res.SideBySideRows.Count);
        }
        DiffSpan[] ls, rs;
        DocumentDiff.ComputeIntraLine("안녕하세요 세계", "안녕하세요 믹스독", opts, out ls, out rs);
        check("diff intra-line highlights Korean difference", ls.Length > 0 && rs.Length > 0, "ls=" + ls.Length + " rs=" + rs.Length);

        DiffSpan[] uls, urs;
        DocumentDiff.ComputeIntraLine("이 문서로 2.9.0 새 기능 4종과 닫는 기호 탈출을 시험해 볼 수 있습니다.", "이 파일은 나란히 열어 문서 비교 기능을 시험하기 위한 수정본입니다.", opts, out uls, out urs);
        check("diff intra-line suppresses noisy highlight on unrelated lines", uls.Length == 0 && urs.Length == 0, "uls=" + uls.Length + " urs=" + urs.Length);

        bool lazyIntra = true; int modifiedRows = 0;
        foreach (var r in res.AllSideBySideRows) if (r.Kind == DiffRowKind.Modified) { modifiedRows++; if (r.IntraComputed || r.LeftSpans != null || r.RightSpans != null) lazyIntra = false; }
        check("diff rows do not compute intra-line spans eagerly", modifiedRows > 0 && lazyIntra, "modified=" + modifiedRows);

        var alignRes = DocumentDiff.Compute(
            new string[] { "공통 머리", "아래 빈 줄에서 직접 코드와 굵게 형광펜을 쳐 보세요.", "닫는 기호를 직접 치면 커서가 바깥으로 나가 일반 글자로 이어집니다.", "공통 꼬리" },
            new string[] { "공통 머리", "닫는 기호를 직접 입력하면 커서가 바깥으로 빠져나옵니다.", "도구줄 버튼이나 단축키로 켠 경우에만 유지합니다.", "공통 꼬리" },
            new DiffOptions(), CancellationToken.None);
        check("diff aligns similar lines inside a hunk instead of pairing by index",
            alignRes.Hunks.Count == 1 && alignRes.ModifiedLines == 1 && alignRes.DeletedLines == 1 && alignRes.AddedLines == 1 &&
            alignRes.SideBySideRows[1].Kind == DiffRowKind.Deleted && alignRes.SideBySideRows[2].Kind == DiffRowKind.Modified && alignRes.SideBySideRows[3].Kind == DiffRowKind.Added,
            "mod=" + alignRes.ModifiedLines + " del=" + alignRes.DeletedLines + " add=" + alignRes.AddedLines);

        var wsOpts = new DiffOptions { IgnoreWhitespace = true, IgnoreCase = true };
        var wsRes = DocumentDiff.Compute(DocumentDiff.SplitLines("  Hello   World  \nLine Two"), DocumentDiff.SplitLines("hello world\nline two"), wsOpts, CancellationToken.None);
        check("diff ignore whitespace + case yields 0 hunks", wsRes.Hunks.Count == 0, "hunks=" + wsRes.Hunks.Count);

        var doc = new TextDocument("a\r\nb\r\nc");
        int off, len; string rep;
        bool built = DocumentDiff.TryBuildHunkEdit(doc, 2, 1, new string[] { "X", "Y" }, 1, 2, "\r\n", out off, out len, out rep);
        if (built) doc.Replace(off, len, rep);
        check("TryBuildHunkEdit middle replace preserves CRLF", built && doc.Text == "a\r\nX\r\nY\r\nc", doc.Text.Replace("\r", "\\r").Replace("\n", "\\n"));

        var delDoc = new TextDocument("a\nb\nc");
        built = DocumentDiff.TryBuildHunkEdit(delDoc, 3, 1, new string[0], 1, 0, "\n", out off, out len, out rep);
        if (built) delDoc.Replace(off, len, rep);
        check("TryBuildHunkEdit EOF pure delete removes preceding newline", built && delDoc.Text == "a\nb", delDoc.Text.Replace("\n", "\\n"));

        var insDoc = new TextDocument("a\nb");
        built = DocumentDiff.TryBuildHunkEdit(insDoc, 3, 0, new string[] { "c" }, 1, 1, "\n", out off, out len, out rep);
        if (built) insDoc.Replace(off, len, rep);
        check("TryBuildHunkEdit EOF pure insert adds newline", built && insDoc.Text == "a\nb\nc", insDoc.Text.Replace("\n", "\\n"));

        var eofTrailDoc = new TextDocument("A\n");
        var eofTrailRes = DocumentDiff.Compute(DocumentDiff.SplitLines("A\n"), DocumentDiff.SplitLines("A\nB"), new DiffOptions(), CancellationToken.None);
        check("B1 EOF trailing newline diff finds 1 hunk", eofTrailRes.Hunks.Count == 1, "hunks=" + eofTrailRes.Hunks.Count);
        if (eofTrailRes.Hunks.Count == 1) {
            var eh = eofTrailRes.Hunks[0];
            built = DocumentDiff.TryBuildHunkEdit(eofTrailDoc, eh.LeftStartLine, eh.LeftLineCount, DocumentDiff.SplitLines("A\nB"), eh.RightStartLine, eh.RightLineCount, "\n", out off, out len, out rep);
            if (built) eofTrailDoc.Replace(off, len, rep);
            check("B1 EOF trailing newline replace yields exact A\\nB", built && eofTrailDoc.Text == "A\nB", eofTrailDoc.Text.Replace("\n", "\\n"));
        }

        var emptyDoc = new TextDocument("");
        var emptyRes = DocumentDiff.Compute(DocumentDiff.SplitLines(""), DocumentDiff.SplitLines("\nB"), new DiffOptions(), CancellationToken.None);
        if (emptyRes.Hunks.Count == 1) {
            var eh = emptyRes.Hunks[0];
            built = DocumentDiff.TryBuildHunkEdit(emptyDoc, eh.LeftStartLine, eh.LeftLineCount, DocumentDiff.SplitLines("\nB"), eh.RightStartLine, eh.RightLineCount, "\n", out off, out len, out rep);
            if (built) emptyDoc.Replace(off, len, rep);
            check("B1 empty doc insert preserves leading blank line \\nB", built && emptyDoc.Text == "\nB", emptyDoc.Text.Replace("\n", "\\n"));
        }

        var seamDoc1 = new TextDocument("A\rX\nB");
        built = DocumentDiff.TryBuildHunkEdit(seamDoc1, 2, 1, new string[] { "" }, 1, 1, "\n", out off, out len, out rep);
        if (built) seamDoc1.Replace(off, len, rep);
        check("B1 mixed CR+LF empty replace preserves 3 logical lines", built && seamDoc1.LineCount == 3, "lines=" + seamDoc1.LineCount);

        var seamDoc2 = new TextDocument("A\rX\nB");
        built = DocumentDiff.TryBuildHunkEdit(seamDoc2, 2, 1, new string[] { "", "Y" }, 1, 2, "\n", out off, out len, out rep);
        if (built) seamDoc2.Replace(off, len, rep);
        check("B1 mixed CR+LF non-empty replace preserves 4 logical lines", built && seamDoc2.LineCount == 4, "lines=" + seamDoc2.LineCount);

        var uniDoc = new TextDocument("A\u2028B\nold");
        var uniRes = DocumentDiff.Compute(DocumentDiff.SplitLines("A\u2028B\nold"), DocumentDiff.SplitLines("A\u2028B\nnew"), new DiffOptions(), CancellationToken.None);
        check("B1 Unicode U+2028 splits into 3 lines matching AvalonEdit", uniDoc.LineCount == 3 && uniRes.LeftTotalLines == 3 && uniRes.Hunks.Count == 1, "docLines=" + uniDoc.LineCount + " diffLines=" + uniRes.LeftTotalLines);
        if (uniRes.Hunks.Count == 1) {
            var uh = uniRes.Hunks[0];
            built = DocumentDiff.TryBuildHunkEdit(uniDoc, uh.LeftStartLine, uh.LeftLineCount, DocumentDiff.SplitLines("A\u2028B\nnew"), uh.RightStartLine, uh.RightLineCount, "\n", out off, out len, out rep);
            if (built) uniDoc.Replace(off, len, rep);
            check("B1 Unicode U+2028 hunk edit replaces exact line 3", built && uniDoc.Text == "A\u2028B\nnew", uniDoc.Text.Replace("\u2028", "\\u2028").Replace("\n", "\\n"));
        }

        int? cp949 = DocumentEncoding.InferredLegacyCodePage(null, Encoding.GetEncoding(949));
        int? utf16Hint = DocumentEncoding.InferredLegacyCodePage(null, Encoding.Unicode);
        check("B2 InferredLegacyCodePage returns 949 for ANSI and null for UTF-16", cp949.HasValue && cp949.Value == 949 && !utf16Hint.HasValue, "cp=" + (cp949.HasValue ? cp949.Value.ToString() : "null"));

        var bigL = new string[5000];
        var bigR = new string[5000];
        for (int i = 0; i < 5000; i++) { bigL[i] = "L" + i; bigR[i] = "R" + i; }
        var bigRes = DocumentDiff.Compute(bigL, bigR, new DiffOptions(), CancellationToken.None);
        check("diff huge edit distance falls back safely with IsApproximate", bigRes.IsApproximate && bigRes.Hunks.Count > 0, "approx=" + bigRes.IsApproximate);
        if (bigRes.Hunks.Count > 0) {
            bool refused = !DocumentDiff.TryBuildHunkEdit(new TextDocument("L0"), bigRes.Hunks[0], true, bigR, "\n", out off, out len, out rep);
            check("TryBuildHunkEdit(hunk) refuses approximate hunk", refused, "");
        }
    }

    static void VerifyOutlineReorderPure(Action<string, bool, string> check) {
        string sample = "# 1\nbody1\n# 2\nbody2\n# 3\nbody3\n## 3-1\nbody3-1\n### 3-1-1\nbody3-1-1\n## 3-2\nbody3-2";
        var doc = new TextDocument(sample);
        var headings = HeadingStructure.Build(doc, CancellationToken.None);
        check("HeadingStructure finds 6 headings", headings.Count == 6, "count=" + headings.Count);

        bool selfBlocked = !OutlineReorder.CanMove(doc, headings, 3, 3, false, null);
        bool childBlocked = !OutlineReorder.CanMove(doc, headings, 3, 4, false, null);
        bool childAfterBlocked = !OutlineReorder.CanMove(doc, headings, 3, 4, true, null);
        check("OutlineReorder blocks self and descendant drops", selfBlocked && childBlocked && childAfterBlocked,
            "self=" + selfBlocked + " child=" + childBlocked + " childAfter=" + childAfterBlocked);

        var plan = OutlineReorder.PlanMove(doc, headings, 3, 2, false, "\n", null);
        check("OutlineReorder plans moving ## 3-1 subtree above # 3", plan != null && plan.Command.Edits.Count == 2, "");
        if (plan != null) {
            foreach (var edit in plan.Command.Edits) doc.Replace(edit.Offset, edit.Length, edit.Text);
            string expected = "# 1\nbody1\n# 2\nbody2\n## 3-1\nbody3-1\n### 3-1-1\nbody3-1-1\n# 3\nbody3\n## 3-2\nbody3-2";
            check("OutlineReorder preserves subtree, # levels, and numbers verbatim", doc.Text == expected, doc.Text.Replace("\n", "\\n"));
        }

        string eofSample = "# A\nalpha\n# B\nbeta";
        var eofDoc = new TextDocument(eofSample);
        var eofHeads = HeadingStructure.Build(eofDoc, CancellationToken.None);
        var eofPlan = OutlineReorder.PlanMove(eofDoc, eofHeads, 1, 0, false, "\n", null);
        if (eofPlan != null) foreach (var edit in eofPlan.Command.Edits) eofDoc.Replace(edit.Offset, edit.Length, edit.Text);
        check("OutlineReorder EOF missing newline moves cleanly", eofPlan != null && eofDoc.Text == "# B\nbeta\n# A\nalpha", eofDoc.Text.Replace("\n", "\\n"));

        string detSample = "# Top\n<details>\n<summary>S</summary>\n## Inside\ntext\n</details>\n# Outside\nout";
        var detDoc = new TextDocument(detSample);
        var detHeads = HeadingStructure.Build(detDoc, CancellationToken.None);
        bool detailsBlocked = !OutlineReorder.CanMove(detDoc, detHeads, 1, 0, false, null);
        check("OutlineReorder blocks moving heading out of <details> container", detailsBlocked, "");

        var lsDoc = new TextDocument("# A\nx\u2028y\n# B\nb");
        var lsHeads = HeadingStructure.Build(lsDoc, CancellationToken.None);
        var lsPlan = OutlineReorder.PlanMove(lsDoc, lsHeads, 1, 0, false, "\n", null);
        if (lsPlan != null) foreach (var edit in lsPlan.Command.Edits) lsDoc.Replace(edit.Offset, edit.Length, edit.Text);
        check("OutlineReorder keeps U+2028 text inside the moved neighbour", lsPlan != null && lsDoc.Text == "# B\nb\n# A\nx\u2028y", lsDoc.Text.Replace("\u2028", "\\u2028").Replace("\n", "\\n"));
    }

    static void VerifyHeadingFoldLive(MainWindow window, Action<string, bool, string> check) {
        string sample = "# Title 1\nPara 1\n## Sub 1\nSub body\n# Title 2\nPara 2\n\nSetext Head\n===========\nSetext body\n# Title 3\nEnd";
        window.SetText(sample);
        window.ProbeSetMode(true);
        Pump();
        string original = window.ProbeSource.Document.Text;

        window.ProbeSource.Select(0, 0);
        Pump();
        bool plainEditNoToggle = !window.ProbeHeadingFoldClick(1, false, false);
        check("HeadingFold edit-mode plain click on text does not fold", plainEditNoToggle && !window.ProbeLineHeadingCollapsed(2), "");

        bool badgeShiftNoToggle = !window.ProbeHeadingFoldBadgeClick(1, false, true);
        check("HeadingFold edit-mode Shift+click on badge does not fold", badgeShiftNoToggle && !window.ProbeLineHeadingCollapsed(2), "");

        bool badgePlainFold = window.ProbeHeadingFoldBadgeClick(1, false, false);
        Pump();
        check("HeadingFold edit-mode plain click on chevron badge folds without Ctrl", badgePlainFold && window.ProbeLineHeadingCollapsed(2) && window.ProbeSource.Document.Text == original, "");

        bool badgePlainUnfold = window.ProbeHeadingFoldBadgeClick(1, false, false);
        Pump();
        check("HeadingFold edit-mode plain click on ellipsis badge unfolds without Ctrl", badgePlainUnfold && !window.ProbeLineHeadingCollapsed(2) && window.ProbeSource.Document.Text == original, "");

        bool ctrlEditFold = window.ProbeHeadingFoldClick(1, true, false);
        Pump();
        check("HeadingFold edit-mode Ctrl+click collapses ATX section with 0 byte change",
            ctrlEditFold && window.ProbeLineHeadingCollapsed(2) && window.ProbeLineHeadingCollapsed(4) && !window.ProbeLineHeadingCollapsed(5) && window.ProbeSource.Document.Text == original,
            "l2=" + window.ProbeLineHeadingCollapsed(2) + " l4=" + window.ProbeLineHeadingCollapsed(4) + " l5=" + window.ProbeLineHeadingCollapsed(5));

        bool went = window.GoToLineNumber(4);
        Pump();
        check("HeadingFold GoToLine into collapsed body auto-expands", went && !window.ProbeLineHeadingCollapsed(4) && window.CaretLineNumber() == 4, "line=" + window.CaretLineNumber());

        window.ProbeSetMode(false);
        Pump();
        bool readPlainFold = window.ProbeHeadingFoldClick(1, false, false);
        Pump();
        check("HeadingFold read-mode plain click collapses section", readPlainFold && window.ProbeLineHeadingCollapsed(2), "");
        bool readPlainUnfold = window.ProbeHeadingFoldClick(1, false, false);
        Pump();
        check("HeadingFold read-mode plain click unfolds section", readPlainUnfold && !window.ProbeLineHeadingCollapsed(2), "");

        // Setext heading fold
        window.ProbeSetMode(true);
        Pump();
        bool setextFold = window.ProbeHeadingFoldClick(8, true, false);
        Pump();
        check("HeadingFold Setext composes underline+body into single fold", setextFold && window.ProbeLineHeadingCollapsed(10) && !window.ProbeLineHeadingCollapsed(11), "");
        bool setextExpand = window.GoToLineNumber(10);
        Pump();
        check("HeadingFold Setext auto-expands on GoToLine to body", setextExpand && !window.ProbeLineHeadingCollapsed(10), "");

        window.FoldAllDocumentHeadings();
        Pump();
        check("FoldAllDocumentHeadings folds top-level sections", window.ProbeLineHeadingCollapsed(2) && window.ProbeLineHeadingCollapsed(6), "");
        window.UnfoldAllDocumentHeadings();
        Pump();
        check("UnfoldAllDocumentHeadings expands all sections", !window.ProbeLineHeadingCollapsed(2) && !window.ProbeLineHeadingCollapsed(6) && window.ProbeSource.Document.Text == original, "");
    }

    static void VerifyOutlineReorderLive(MainWindow window, Action<string, bool, string> check) {
        string sample = "# 1\nbody1\n# 2\nbody2\n## 2-1\nsub2-1\n# 3\nbody3";
        window.SetText(sample);
        window.ProbeSetMode(true);
        window.ProbeShowOutline(true);
        Pump();
        window.ProbeSource.Select(0, 0);
        Pump();
        window.GoToLineNumber(7);
        Pump();

        // Fold ## 2-1 before moving # 2
        window.ProbeHeadingFoldClick(5, true, false);
        Pump();
        bool foldedBefore = window.ProbeLineHeadingCollapsed(6);

        bool moved = window.ProbeMoveOutlineChapter(1, 0, false);
        Pump();
        string expected = "# 2\nbody2\n## 2-1\nsub2-1\n# 1\nbody1\n# 3\nbody3";
        check("OutlineReorder live move relocates chapter subtree", moved && window.ProbeSource.Document.Text == expected, window.ProbeSource.Document.Text.Replace("\n", "\\n"));
        check("OutlineReorder remaps heading fold to moved line", foldedBefore && window.ProbeLineHeadingCollapsed(4), "before=" + foldedBefore + " afterL4=" + window.ProbeLineHeadingCollapsed(4));

        window.ProbeUndo();
        Pump();
        check("OutlineReorder single Ctrl+Z restores exact original document", window.ProbeSource.Document.Text == sample, window.ProbeSource.Document.Text.Replace("\n", "\\n"));
        check("OutlineReorder Ctrl+Z restores moved child fold", window.ProbeLineHeadingCollapsed(6) && !window.ProbeLineHeadingCollapsed(4), "l6=" + window.ProbeLineHeadingCollapsed(6) + " l4=" + window.ProbeLineHeadingCollapsed(4));
        window.ProbeRedo();
        Pump();
        check("OutlineReorder Ctrl+Y replays move with child fold", window.ProbeSource.Document.Text == expected && window.ProbeLineHeadingCollapsed(4), "l4=" + window.ProbeLineHeadingCollapsed(4));
        window.ProbeUndo();
        Pump();
        bool navBack = window.NavigateBack();
        Pump();
        var navDoc = window.ProbeSource.Document;
        string navText = navDoc.GetText(navDoc.GetLineByNumber(window.CaretLineNumber()));
        check("OutlineReorder Undo/Redo keeps navigation anchors on their headings", navBack && (navText == "# 1" || navText == "# 3"), "line=" + window.CaretLineNumber() + " text=" + navText);

        window.SetText("# T\n```\na\n```\n# Mid\n```\nb\n```\n# End");
        PumpWait(200);
        int headingsBefore = window.ProbeOutlineHeadingCount;
        var codeDoc = window.ProbeSource.Document;
        int from = codeDoc.GetLineByNumber(3).Offset, to = codeDoc.GetLineByNumber(7).Offset;
        codeDoc.Replace(from, to - from, "");
        PumpWait(300);
        check("Outline updates after deleting across two code blocks around a heading", headingsBefore == 3 && window.ProbeOutlineHeadingCount == 2, "before=" + headingsBefore + " after=" + window.ProbeOutlineHeadingCount);

        window.SetText("# 1\n## 2\n### 2-1\n### 2-2\n## 3\n### 3-1\n");
        PumpWait(120);
        string seamDetail;
        bool seamMatch = window.ProbeOutlineDropSeamMatch(out seamDetail);
        check("OutlineDrop draws one identical seam line for equivalent drop zones", seamMatch, seamDetail);

        bool codeMapped, codeBg, hlMapped, hlBg;
        string codeDet, hlDet;
        bool codeRan = window.ProbeVerifyPostSpaceImeSpan("`코드`", 3, "왜", out codeMapped, out codeBg, out codeDet);
        check("Inline code retains IME background on 2nd syllable after space", codeRan && codeMapped && codeBg, codeDet);
        bool hlRan = window.ProbeVerifyPostSpaceImeSpan("==형광==", 4, "왜", out hlMapped, out hlBg, out hlDet);
        check("Highlight retains IME background on 2nd syllable after space", hlRan && hlMapped && hlBg, hlDet);
        string escDet;
        bool escOk = window.ProbeVerifyDirectCloseNoImeBg(out escDet);
        check("Direct closing backtick does not leak IME background outside", escOk, escDet);
    }

    static void VerifyChapterFoldsLive(MainWindow window, Action<string, bool, string> check) {
        string text = Chapters(12);
        window.SetText(text);
        window.ProbeSetMode(true);
        window.ProbeShowOutline(true);
        PumpWait(300);
        window.ProbeSource.Select(0, 0);
        bool ready = Fold(window, "# C1", "# C2", "# C3", "# C4", "# C5", "# C6");
        const string above = "C1 C2 C3 C4 C5 C6";
        ChapterMove(window, check, "unfolded chapter below folded ones", ready, 7, 11, true, "# C8", text, above, above);

        ready = Fold(window, "# C10", "# C12");
        ChapterMove(window, check, "folded chapter between folded ones", ready, 9, 3, false, "# C10", text,
            "C1 C2 C3 C4 C5 C6 C10 C12", "C1 C2 C3 C10 C4 C5 C6 C12");

        window.SetText(text);
        PumpWait(300);
        window.ProbeSource.Select(0, 0);
        window.ProbeSource.ScrollToVerticalOffset(0);
        PumpWait(30);
        int depth = window.ProbeUndoDepth;
        bool moved = window.ProbeMoveOutlineChapter(0, 1, true);
        PumpWait(60);
        check("ChapterFolds without folds a move on screen does not scroll and is one undo step",
            moved && window.ProbeSource.VerticalOffset == 0 && window.ProbeUndoDepth == depth + 1 && window.CaretLineNumber() == window.ProbeLineOf("# C1"),
            "moved=" + moved + " offset=" + window.ProbeSource.VerticalOffset + " depth=" + window.ProbeUndoDepth);
        window.ProbeUndo();
        PumpWait(60);
        check("ChapterFolds without folds undo does not scroll", window.ProbeSource.Document.Text == text && window.ProbeSource.VerticalOffset == 0,
            "offset=" + window.ProbeSource.VerticalOffset);

        foreach (bool gone in new[] { true, false }) {
            window.SetText("> quote\n\nTitle\n===\nbody\n\n# A\na\n\n# B\nb\n");
            PumpWait(300);
            var doc = window.ProbeSource.Document;
            int shown = window.ProbeOutlineHeadingCount;
            moved = window.ProbeMoveOutlineChapter(gone ? 0 : 2, 1, gone, delegate { doc.Remove(doc.GetLineByNumber(1).EndOffset, 1); });
            PumpWait(300);
            int read = HeadingStructure.Build(doc, CancellationToken.None).Count;
            string expected = gone ? "> quote\nTitle\n===\nbody\n\n# A\na\n\n# B\nb\n" : "> quote\nTitle\n===\nbody\n\n# B\nb\n# A\na\n\n";
            check("ChapterFolds a drag that started on an older version " + (gone ? "drops a heading that is gone" : "moves the right chapter"),
                shown == 3 && moved == !gone && doc.Text == expected, "shown=" + shown + " moved=" + moved + " " + doc.Text.Replace("\n", "\\n"));
            check("ChapterFolds the outline drops a setext heading that joined the quote above" + (gone ? "" : " after a move"),
                read == 2 && window.ProbeOutlineHeadingCount == read, "read=" + read + " shown=" + window.ProbeOutlineHeadingCount);
        }

        window.SetText("> quote\n\nTitle\n===\nbody\n\n# A\na\n");
        PumpWait(300);
        var joined = window.ProbeSource.Document;
        joined.Remove(joined.GetLineByNumber(1).EndOffset, 1);
        PumpWait(300);
        check("ChapterFolds deleting the blank line below a quote refreshes the outline", window.ProbeOutlineHeadingCount == 1, "shown=" + window.ProbeOutlineHeadingCount);
    }
    static void ChapterMove(MainWindow window, Action<string, bool, string> check, string name, bool ready, int from, int to, bool after,
        string heading, string original, string before, string expected) {
        bool started = ready && window.ProbeFoldedHeadings == before;
        bool moved = window.ProbeMoveOutlineChapter(from, to, after);
        PumpWait(60);
        string result = window.ProbeSource.Document.Text;
        check("ChapterFolds " + name + " lands on screen", started && moved && result != original && window.CaretLineNumber() == window.ProbeLineOf(heading) &&
            window.ProbeLineOnScreen(window.ProbeLineOf(heading)), "ready=" + ready + " moved=" + moved + " caret=" + window.CaretLineNumber() + " top=" + window.ProbeTopLine());
        check("ChapterFolds " + name + " keeps the folds", window.ProbeFoldedHeadings == expected, window.ProbeFoldedHeadings);
        window.ProbeUndo();
        PumpWait(60);
        check("ChapterFolds " + name + " undo returns the folds", window.ProbeSource.Document.Text == original && window.ProbeFoldedHeadings == before, window.ProbeFoldedHeadings);
        window.ProbeRedo();
        PumpWait(60);
        check("ChapterFolds " + name + " redo keeps the folds and shows the chapter", window.ProbeSource.Document.Text == result && window.ProbeFoldedHeadings == expected &&
            window.ProbeLineOnScreen(window.ProbeLineOf(heading)), window.ProbeFoldedHeadings + " top=" + window.ProbeTopLine());
        window.ProbeUndo();
        PumpWait(60);
        check("ChapterFolds " + name + " second undo", window.ProbeSource.Document.Text == original && window.ProbeFoldedHeadings == before, window.ProbeFoldedHeadings);
    }

    static void VerifyLineChangeNavigation(MainWindow window, Action<string, bool, string> check) {
        var copied = new TextDocument("# N\nnew\n");
        var chapter = ChapterPayload.Capture(copied, HeadingStructure.Build(copied, CancellationToken.None)[0], null);
        const string moving = "one\ntwo\ndelta\nfour\n\n# Next\nend\n";
        const string numbered = "9. one\n   - child\n10. delta\n    - other\n\n# Next\nend\n";
        const string chapters = "# One\none\n\n# Two\ndelta\n\n# Next\nend\n";
        const string unterminated = "# Next\nend\n# One\none\n# Two\ndelta";
        Action unique = delegate { window.RemoveDuplicateLines(); };
        Action sort = delegate { window.SortSelectedLines(false); };
        Action down = delegate { window.ProbeRunLineMove(false, false); };
        Action copyDown = delegate { window.ProbeRunLineMove(true, false); };
        Action copyUp = delegate { window.ProbeRunLineMove(true, true); };
        Action moveFirst = delegate { window.ProbeMoveOutlineChapter(0, 1, true); };
        Action moveLast = delegate { window.ProbeMoveOutlineChapter(2, 1, false); };
        Action insert = delegate { window.ChapterProbePlace(chapter, 1); };
        Action append = delegate { window.ChapterProbePlace(chapter, window.ProbeSource.Document.LineCount + 1); };
        foreach (string newline in new[] { "\n", "\r\n" }) {
            LineChange(window, check, "duplicate removal", "alpha\nalpha\nbeta\ngamma\ndelta\n# Next\nend\n", newline, "alpha", "delta", unique, "delta", false);
            LineChange(window, check, "scattered duplicate removal", "alpha\nbeta\nalpha\ngamma\ndelta\n# Next\nend\n", newline, "alpha", "delta", unique, "gamma", false);
            LineChange(window, check, "sort", "bravo\nalpha\ncharlie\ndelta\n# Next\nend\n", newline, "bravo", "delta", sort, "delta", false);
            LineChange(window, check, "line move, passed line", moving, newline, "two", "two", down, "delta", false);
            LineChange(window, check, "line move, moved line", moving, newline, "two", "two", down, "two", false);
            LineChange(window, check, "line move, line below", moving, newline, "two", "two", down, "four", false);
            LineChange(window, check, "numbered line move, passed item", numbered, newline, "one", "one", down, "delta", false);
            LineChange(window, check, "numbered line move, child of the passed item", numbered, newline, "one", "one", down, "other", false);
            LineChange(window, check, "numbered line move, child of the moved item", numbered, newline, "one", "one", down, "child", true);
            LineChange(window, check, "line duplicate", moving, newline, "two", "two", copyDown, "delta", false);
            LineChange(window, check, "numbered duplicate below", "8. one\n9. two\n10. delta\n\n# Next\nend\n", newline, "two", "two", copyDown, "delta", false);
            LineChange(window, check, "numbered duplicate above", "8. one\n9. two\n   - delta\n   - tail\n\n# Next\nend\n", newline, "two", "two", copyUp, "delta", false);
            LineChange(window, check, "chapter move, passed chapter", chapters, newline, null, null, moveFirst, "delta", false);
            LineChange(window, check, "chapter move, moved chapter", chapters, newline, null, null, moveFirst, "one", false);
            LineChange(window, check, "last chapter move, line above it", unterminated, newline, null, null, moveLast, "one", true);
            LineChange(window, check, "last chapter move, moved chapter", unterminated, newline, null, null, moveLast, "delta", false);
            LineChange(window, check, "chapter insert above", "# One\ndelta\n\n# Next\nend\n", newline, null, null, insert, "delta", false);
            LineChange(window, check, "chapter insert at the end", "# Next\nend\n\n# One\ndelta", newline, null, null, append, "delta", true);

            string text = "# Top\nhidden\n\n# List\n\nalpha\nalpha\nbeta\ndelta\n\n# Next\nend\n\n# Tail\nlast\n".Replace("\n", newline);
            string name = "LineNav " + (newline == "\n" ? "LF " : "CRLF ") + "duplicate removal between folded headings";
            window.SetText(text);
            PumpWait(300);
            bool ready = Fold(window, "# Top", "# Next", "# Tail");
            SelectLines(window, "alpha", "delta");
            window.RemoveDuplicateLines();
            PumpWait(30);
            string changed = window.ProbeSource.Document.Text;
            check(name + " keeps the folds", ready && changed == text.Replace("alpha" + newline + "alpha", "alpha") && window.ProbeFoldedHeadings == "Top Next Tail", window.ProbeFoldedHeadings);
            string undone = JumpedBack(window, "delta", false, window.ProbeUndo);
            check(name + " undo", undone.Length == 0 && window.ProbeSource.Document.Text == text && window.ProbeFoldedHeadings == "Top Next Tail", undone + " " + window.ProbeFoldedHeadings);
            string redone = JumpedBack(window, "delta", false, window.ProbeRedo);
            check(name + " redo", redone.Length == 0 && window.ProbeSource.Document.Text == changed && window.ProbeFoldedHeadings == "Top Next Tail", redone + " " + window.ProbeFoldedHeadings);
        }
    }
    static void LineChange(MainWindow window, Action<string, bool, string> check, string name, string text, string newline, string from, string to,
        Action change, string mark, bool atEnd) {
        name = "LineNav " + (newline == "\n" ? "LF " : "CRLF ") + name;
        text = text.Replace("\n", newline);
        window.SetText(text);
        window.ProbeSource.Select(0, 0);
        PumpWait(300);
        if (from == null) {
            change();
            PumpWait(30);
        } else {
            string done = JumpedBack(window, mark, atEnd, delegate { SelectLines(window, from, to); change(); });
            check(name + " returns to the line", done.Length == 0, done);
        }
        string changed = window.ProbeSource.Document.Text;
        string undone = JumpedBack(window, mark, atEnd, window.ProbeUndo);
        check(name + " undo returns to the line", changed != text && undone.Length == 0 && window.ProbeSource.Document.Text == text,
            undone + " changed=" + changed.Replace("\r", "\\r").Replace("\n", "\\n"));
        string redone = JumpedBack(window, mark, atEnd, window.ProbeRedo);
        check(name + " redo returns to the line", redone.Length == 0 && window.ProbeSource.Document.Text == changed, redone);
        string both = JumpedBack(window, mark, atEnd, delegate { window.ProbeUndo(); window.ProbeRedo(); });
        check(name + " undo and redo return to the line", both.Length == 0 && window.ProbeSource.Document.Text == changed, both);
    }
    static void SelectLines(MainWindow window, string from, string to) {
        string text = window.ProbeSource.Document.Text;
        int start = text.IndexOf(from, StringComparison.Ordinal) + 1;
        window.ProbeSource.Select(start, from == to ? 0 : text.IndexOf(to, StringComparison.Ordinal) + to.Length - start);
        Pump();
    }
    static int MarkOffset(MainWindow window, string mark, bool atEnd) {
        return window.ProbeSource.Document.Text.LastIndexOf(mark, StringComparison.Ordinal) + (atEnd ? mark.Length : 0);
    }
    static string JumpedBack(MainWindow window, string mark, bool atEnd, Action change) {
        window.ProbeSource.Select(MarkOffset(window, mark, atEnd), 0);
        Pump();
        window.JumpLiveAnchor(window.ProbeSource.Document.Text.IndexOf("# Next", StringComparison.Ordinal));
        Pump();
        change();
        PumpWait(30);
        bool back = window.NavigateBack();
        Pump();
        int expected = MarkOffset(window, mark, atEnd), caret = window.ProbeSource.CaretIndex;
        return back && caret == expected ? "" : "back=" + back + " caret=" + caret + " expected=" + expected;
    }

    static void VerifyNavHistoryLive(MainWindow window, Action<string, bool, string> check) {
        var sb = new StringBuilder();
        for (int i = 1; i <= 40; i++) sb.Append("# Heading ").Append(i).Append("\nBody ").Append(i).Append('\n');
        window.SetText(sb.ToString());
        window.ProbeSetMode(true);
        Pump();

        window.ProbeSource.Select(0, 0);
        Pump();
        window.GoToLineNumber(41);
        Pump();
        window.GoToLineNumber(71);
        Pump();
        check("NavHistory landed at line 71", window.CaretLineNumber() == 71, "line=" + window.CaretLineNumber());

        bool back1 = window.NavigateBack();
        Pump();
        check("NavHistory first Alt+Left returns to line 41", back1 && window.CaretLineNumber() == 41, "line=" + window.CaretLineNumber());

        bool back2 = window.NavigateBack();
        Pump();
        check("NavHistory second Alt+Left returns to line 1", back2 && window.CaretLineNumber() == 1, "line=" + window.CaretLineNumber());

        bool fwd1 = window.NavigateForward();
        Pump();
        check("NavHistory Alt+Right returns to line 41", fwd1 && window.CaretLineNumber() == 41, "line=" + window.CaretLineNumber());

        // Reading mode check
        window.ProbeSetMode(false);
        Pump();
        bool fwd2 = window.NavigateForward();
        Pump();
        check("NavHistory works in Reading mode too", fwd2 && window.CaretLineNumber() == 71, "line=" + window.CaretLineNumber());
    }

    static void VerifyDiffWindowLive(MainWindow window, Action<string, bool, string> check) {
        window.ProbeSetMode(true);
        window.SetText("line 1\nleft two\nline 3");
        Pump();
        window.ProbeNewFile();
        Pump();
        window.SetText("line 1\nright two\nline 3");
        Pump();

        var win = window.ProbeOpenDiffWindow();
        check("DiffWindow opens cleanly", win != null && win.IsVisible, "");
        if (win == null) return;
        try {
            int deadline = Environment.TickCount + 5000;
            while (win.CurrentResult == null && unchecked(Environment.TickCount - deadline) < 0) {
                Pump();
                Thread.Sleep(20);
            }
            check("DiffWindow computes async result with 1 hunk", win.CurrentResult != null && win.CurrentResult.Hunks.Count == 1,
                win.CurrentResult == null ? "null" : "hunks=" + win.CurrentResult.Hunks.Count);
            win.SelectHunk(0);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var diffOnlyBtn = win.GetType().GetField("diffOnlyButton", flags).GetValue(win) as FrameworkElement;
            var spaceBtn = win.GetType().GetField("ignoreSpaceButton", flags).GetValue(win) as FrameworkElement;
            var caseBtn = win.GetType().GetField("ignoreCaseButton", flags).GetValue(win) as FrameworkElement;
            var sideBtn = win.GetType().GetField("sideModeButton", flags).GetValue(win) as FrameworkElement;
            var uniBtn = win.GetType().GetField("unifiedModeButton", flags).GetValue(win) as FrameworkElement;
            var refBtn = win.GetType().GetField("refreshButton", flags).GetValue(win) as FrameworkElement;
            var pinBtn = win.GetType().GetField("pinButton", flags).GetValue(win) as Button;
            check("DiffWindow is independent and Topmost defaults off", win.Owner == null && !win.Topmost && pinBtn != null && pinBtn.Tag == null,
                "owner=" + (win.Owner != null) + " topmost=" + win.Topmost + " tag=" + (pinBtn == null ? "null" : Convert.ToString(pinBtn.Tag)));
            PumpWait(60);
            Func<FrameworkElement, double> btnX = delegate(FrameworkElement el) { return el.TranslatePoint(new Point(), win).X; };
            double x0 = btnX(diffOnlyBtn), x1 = btnX(spaceBtn), x2 = btnX(caseBtn), x3 = btnX(sideBtn), x4 = btnX(uniBtn), x5 = btnX(refBtn), x6 = btnX(pinBtn);
            var mDiffOnly = win.GetType().GetMethod("ToggleDiffOnly", flags);
            var mSpace = win.GetType().GetMethod("ToggleIgnoreWhitespace", flags);
            var mCase = win.GetType().GetMethod("ToggleIgnoreCase", flags);
            double maxShift = 0;
            Action measureShift = delegate {
                PumpWait(40);
                maxShift = Math.Max(maxShift, Math.Abs(btnX(diffOnlyBtn) - x0));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(spaceBtn) - x1));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(caseBtn) - x2));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(sideBtn) - x3));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(uniBtn) - x4));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(refBtn) - x5));
                maxShift = Math.Max(maxShift, Math.Abs(btnX(pinBtn) - x6));
            };
            if (mDiffOnly != null) { mDiffOnly.Invoke(win, null); measureShift(); mDiffOnly.Invoke(win, null); measureShift(); }
            if (mSpace != null) { mSpace.Invoke(win, null); measureShift(); mSpace.Invoke(win, null); measureShift(); }
            if (mCase != null) { mCase.Invoke(win, null); measureShift(); mCase.Invoke(win, null); measureShift(); }
            if (pinBtn != null) {
                pinBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                measureShift();
                bool pinOn = win.Topmost && Object.Equals(pinBtn.Tag, "Active");
                pinBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                measureShift();
                bool pinOff = !win.Topmost && pinBtn.Tag == null;
                check("DiffWindow always-on-top pin toggles cleanly", pinOn && pinOff, "on=" + pinOn + " off=" + pinOff);
            }
            win.ToggleUnified(true);
            measureShift();
            win.ToggleUnified(false);
            measureShift();
            check("DiffWindow toolbar buttons never shift horizontally on click", maxShift < 0.5, "maxShift=" + maxShift.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            check("DiffWindow switches Unified and Side-by-Side cleanly", win.CurrentResult != null, "");

            var sideWField = win.GetType().GetField("sideNumberWidth", flags);
            var uniWField = win.GetType().GetField("unifiedNumberWidth", flags);
            var detWField = win.GetType().GetField("detailNumberWidth", flags);
            double smallSideW = sideWField != null ? (double)sideWField.GetValue(win) : 0;
            double smallUniW = uniWField != null ? (double)uniWField.GetValue(win) : 0;
            double smallDetW = detWField != null ? (double)detWField.GetValue(win) : 0;
            check("DiffWindow keeps default line-number widths on small docs",
                Math.Abs(smallSideW - 46) < 0.1 && Math.Abs(smallUniW - 42) < 0.1 && Math.Abs(smallDetW - 36) < 0.1,
                "side=" + smallSideW + " uni=" + smallUniW + " det=" + smallDetW);

            System.Windows.Input.Keyboard.ClearFocus();
            bool copied = window.ProbeCopyDiffHunkToRight(win, 0);
            Pump();
            check("DiffWindow hunk copy updates target open tab", copied && window.ProbeSource.Document.Text == "line 1\nleft two\nline 3", window.ProbeSource.Document.Text.Replace("\n", "\\n"));
            check("DiffWindow hunk copy does not move focus into the editor", !window.ProbeSource.IsKeyboardFocusWithin, "");
            window.ProbeUndo();
            Pump();
            check("DiffWindow hunk copy reverts in single Ctrl+Z", window.ProbeSource.Document.Text == "line 1\nright two\nline 3", window.ProbeSource.Document.Text.Replace("\n", "\\n"));

            var bigRes = new DiffResult {
                AllSideBySideRows = win.CurrentResult.AllSideBySideRows,
                SideBySideRows = win.CurrentResult.SideBySideRows,
                UnifiedRows = win.CurrentResult.UnifiedRows,
                Hunks = win.CurrentResult.Hunks,
                LeftTotalLines = 250000,
                RightTotalLines = 250000
            };
            var resField = win.GetType().GetField("result", flags);
            var updWidths = win.GetType().GetMethod("UpdateNumberWidths", flags);
            if (resField != null && updWidths != null) {
                var savedRes = resField.GetValue(win);
                resField.SetValue(win, bigRes);
                updWidths.Invoke(win, null);
                double bigSideW = sideWField != null ? (double)sideWField.GetValue(win) : 0;
                double bigUniW = uniWField != null ? (double)uniWField.GetValue(win) : 0;
                double bigDetW = detWField != null ? (double)detWField.GetValue(win) : 0;
                check("DiffWindow auto-expands line-number widths for 6-digit line counts",
                    bigSideW > 46 && bigUniW > 42 && bigDetW > 36,
                    "side=" + bigSideW + " uni=" + bigUniW + " det=" + bigDetW);
                resField.SetValue(win, savedRes);
                updWidths.Invoke(win, null);
            }
        } finally {
            win.Close();
            Pump();
        }
    }

    internal static void SaveVisualPng(FrameworkElement element, string path) {
        element.UpdateLayout();
        Pump();
        int w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        int h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(element);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(path)) enc.Save(fs);
    }

    static void CaptureV290Shots(MainWindow window, string shotDir) {
        Directory.CreateDirectory(shotDir);
        window.ProbeMarkClean();
        window.ProbeSetDark(false);
        window.ProbeSetMode(false);
        window.ProbeShowOutline(true);
        window.SetText(
            "# MDNote 2.9.0 기능 안내\n\n" +
            "새 버전에서 추가된 **제목별 섹션 접기** 화면입니다. 원문은 1바이트도 바뀌지 않습니다.\n\n" +
            "## 1. 평소 상태 (펼쳐진 섹션)\n\n" +
            "마우스를 올리지 않은 제목은 평소와 똑같이 깔끔하게 보입니다.\n\n" +
            "## 2. 마우스 올린 제목 (호버 ⌄)\n\n" +
            "제목 줄에 마우스를 올리면 오른쪽 끝에 얇은 꺾쇠(`⌄`)가 나타납니다.\n" +
            "- 읽기 모드: 일반 클릭으로 바로 접기/펼치기\n" +
            "- 수정 모드: `Ctrl + 클릭`으로 접기/펼치기\n\n" +
            "## 3. 접힌 섹션 (배지 ⋯)\n\n" +
            "이 아래 본문과 하위 제목은 접혀서 숨겨집니다.\n\n" +
            "### 3-1. 하위 섹션\n\n" +
            "하위 섹션 내용도 함께 숨겨집니다.\n\n" +
            "## 4. 다음 펼쳐진 섹션\n\n" +
            "접힌 구역 바로 아래에 다음 섹션이 자연스럽게 이어집니다.\n"
        );
        PumpWait(120);
        var doc = window.ProbeSource.Document;
        int hoverLine = doc.GetLineByOffset(doc.Text.IndexOf("## 2.")).LineNumber;
        int foldLine = doc.GetLineByOffset(doc.Text.IndexOf("## 3.")).LineNumber;
        window.ProbeHeadingFoldClick(foldLine, false, false);
        PumpWait(100);
        window.ProbeHoverHeadingLine(hoverLine);
        PumpWait(120);
        var content = window.Content as FrameworkElement;
        if (content != null) SaveVisualPng(content, Path.Combine(shotDir, "heading-fold-light.png"));
        window.ProbeSetDark(true);
        PumpWait(120);
        window.ProbeHoverHeadingLine(hoverLine);
        PumpWait(120);
        if (content != null) SaveVisualPng(content, Path.Combine(shotDir, "heading-fold-dark.png"));

        window.ProbeSetDark(false);
        window.ProbeShowOutline(false);
        window.ProbeSetMode(true);
        window.ProbeNewFile();
        Pump();
        int leftIdx = window.ProbeTabCount - 1;
        window.SetText(
            "# MDNote 2.9.0 출시 회의록\n\n" +
            "- 목표 일정: 12월 22일 오후 테스트 빌드 공유\n" +
            "- 문서 비교 모드: 읽기 전용으로만 제공\n\n" +
            "## 공통 안내 1\n같은 내용 A\n같은 내용 B\n같은 내용 C\n같은 내용 D\n같은 내용 E\n같은 내용 F\n같은 내용 G\n같은 내용 H\n같은 내용 I\n같은 내용 J\n\n" +
            "## 확인 사항\n" +
            "- 구버전 단축키 마이그레이션 별도 팝업 유지\n" +
            "- 제목 접기 원문 불변 검증 완료\n"
        );
        Pump();
        window.ProbeNewFile();
        Pump();
        int rightIdx = window.ProbeTabCount - 1;
        window.SetText(
            "# MDNote 2.9.0 출시 회의록\n\n" +
            "- 목표 일정: 12월 20일 오후 테스트 빌드 공유\n" +
            "- 문서 비교 모드: 열린 탭에 화살표로 변경 복사 지원\n\n" +
            "## 공통 안내 1\n같은 내용 A\n같은 내용 B\n같은 내용 C\n같은 내용 D\n같은 내용 E\n같은 내용 F\n같은 내용 G\n같은 내용 H\n같은 내용 I\n같은 내용 J\n\n" +
            "## 확인 사항\n" +
            "- 제목 접기 원문 불변 검증 완료\n\n" +
            "- 목차 드래그로 챕터 통째 이동 + 단일 Ctrl+Z 지원\n" +
            "- Alt+← / Alt+→ 이전·다음 위치 이동 추가\n"
        );
        PumpWait(100);
        var win = window.ProbeOpenDiffWindow(leftIdx, rightIdx);
        if (win != null) {
            try {
                win.Width = 1040;
                win.Height = 640;
                int deadline = Environment.TickCount + 5000;
                while (win.CurrentResult == null && unchecked(Environment.TickCount - deadline) < 0) {
                    Pump();
                    Thread.Sleep(20);
                }
                var toggleDiffOnly = win.GetType().GetMethod("ToggleDiffOnly", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (toggleDiffOnly != null) toggleDiffOnly.Invoke(win, null);
                PumpWait(120);
                win.SelectHunk(0);
                PumpWait(150);
                var diffContent = win.Content as FrameworkElement;
                if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-light.png"));
                window.ProbeSetDark(true);
                PumpWait(150);
                if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-dark.png"));
                window.ProbeSetDark(false);
                win.ToggleUnified(true);
                PumpWait(150);
                if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-unified-light.png"));
                win.ToggleUnified(false);
                win.Width = 660;
                PumpWait(150);
                if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-narrow-light.png"));
                win.Width = 1040;
                win.ReloadWithSelection(null, null);
                var clearRight = win.GetType().GetField("rightOption", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var refreshSources = win.GetType().GetMethod("RefreshSourceLists", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var sourcesPicked = win.GetType().GetMethod("SourcesPicked", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (clearRight != null && refreshSources != null && sourcesPicked != null) {
                    clearRight.SetValue(win, null);
                    refreshSources.Invoke(win, null);
                    sourcesPicked.Invoke(win, null);
                    PumpWait(150);
                    if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-empty-light.png"));
                    window.ProbeSetDark(true);
                    PumpWait(150);
                    if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-empty-dark.png"));
                }
                string realLeft = Environment.GetEnvironmentVariable("MDNOTE_V290_REAL_LEFT");
                string realRight = Environment.GetEnvironmentVariable("MDNOTE_V290_REAL_RIGHT");
                if (!String.IsNullOrEmpty(realLeft) && !String.IsNullOrEmpty(realRight) && File.Exists(realLeft) && File.Exists(realRight)) {
                    var hostField = win.GetType().GetField("host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var hostObj = hostField == null ? null : hostField.GetValue(win) as IDiffHost;
                    if (hostObj != null) {
                        window.ProbeSetDark(false);
                        if (toggleDiffOnly != null) toggleDiffOnly.Invoke(win, null);
                        win.Width = 1175;
                        win.Height = 763;
                        win.ReloadWithSelection(hostObj.CreateFileOption(realLeft), hostObj.CreateFileOption(realRight));
                        int deadline2 = Environment.TickCount + 5000;
                        while (win.CurrentResult == null && unchecked(Environment.TickCount - deadline2) < 0) {
                            Pump();
                            Thread.Sleep(20);
                        }
                        PumpWait(200);
                        win.SelectHunk(0);
                        PumpWait(180);
                        if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-real-light.png"));
                        window.ProbeSetDark(true);
                        PumpWait(180);
                        if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-real-dark.png"));
                        window.ProbeSetDark(false);
                        win.ToggleUnified(true);
                        PumpWait(180);
                        if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-real-unified.png"));
                        win.ToggleUnified(false);
                        win.Width = 719;
                        win.Height = 755;
                        win.SelectHunk(2);
                        PumpWait(180);
                        if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-real-narrow-hunk2.png"));
                        var toggleWrap = win.GetType().GetMethod("ToggleWordWrap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (toggleWrap != null) {
                            win.Width = 1175;
                            win.Height = 763;
                            toggleWrap.Invoke(win, null);
                            PumpWait(180);
                            if (diffContent != null) SaveVisualPng(diffContent, Path.Combine(shotDir, "diff-real-nowrap.png"));
                        }
                    }
                }
            } finally {
                win.Close();
                Pump();
            }
        }
        window.ProbeSetDark(false);
    }
}
}
#endif
