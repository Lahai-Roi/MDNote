using System;
using System.Collections.Generic;
using System.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal struct HeadingEntry {
    internal int LineNumber, Offset, Level, BodyStartLine, SectionEndLine, SectionEndOffset;
    internal bool IsSetext;
    internal string RawTitle;
}

internal sealed class HeadingStructure {
    internal readonly ITextSourceVersion Version;
    internal readonly List<HeadingEntry> Entries;
    HeadingStructure(ITextSource snapshot, CancellationToken cancellation, Action<MarkdownLivePreview.StreamBlockLine> observe) {
        Version = snapshot.Version; Entries = Build(snapshot, cancellation, observe);
    }
    internal static HeadingStructure Capture(TextDocument document, CancellationToken cancellation, Action<MarkdownLivePreview.StreamBlockLine> observe = null) {
        return new HeadingStructure(document.CreateSnapshot(), cancellation, observe);
    }
    internal static List<HeadingEntry> Build(TextDocument document, CancellationToken cancellation) {
        return Build(document.CreateSnapshot(), cancellation);
    }
    internal static List<HeadingEntry> Build(ITextSource snapshot, CancellationToken cancellation, Action<MarkdownLivePreview.StreamBlockLine> observe = null) {
        var entries = new List<HeadingEntry>();
        var open = new Stack<int>();
        var prevRow = new MarkdownLivePreview.StreamBlockLine();
        var currentRow = new MarkdownLivePreview.StreamBlockLine();
        Action<int, int> close = delegate(int last, int offset) {
            int index = open.Pop();
            HeadingEntry entry = entries[index];
            entry.SectionEndLine = last;
            entry.SectionEndOffset = offset;
            entries[index] = entry;
        };
        MarkdownLivePreview.WalkHeadings(snapshot, cancellation, delegate(int offset, int level, string title) {
            bool setext = offset != currentRow.Offset;
            var row = setext ? prevRow : currentRow;
            if (!MarkdownLivePreview.IsTopLevelSectionHeading(row.Text, row.Block, setext, setext ? currentRow.Block : default(MarkdownLivePreview.LineBlockInfo))) return;
            int number = row.LineNumber;
            while (open.Count != 0 && entries[open.Peek()].Level >= level) close(number - 1, offset);
            open.Push(entries.Count);
            entries.Add(new HeadingEntry { LineNumber = number, Offset = offset, Level = level, RawTitle = title,
                IsSetext = setext, BodyStartLine = number + (setext ? 2 : 1) });
        }, delegate(MarkdownLivePreview.StreamBlockLine line) {
            prevRow = currentRow; currentRow = line;
            if (observe != null) observe(line);
        });
        while (open.Count != 0) close(currentRow.LineNumber, snapshot.TextLength);
        return entries;
    }
    internal static bool TryFindSectionRange(TextDocument document, DocumentLine headingLine, int headingLevel,
        bool isSetext, Func<DocumentLine, bool> isLiteralOrNonHeading, Func<DocumentLine, int> headingLevelOfLine,
        out DocumentLine collapseStart, out DocumentLine collapseEnd) {
        collapseStart = collapseEnd = null;
        DocumentLine start = headingLine.NextLine;
        DocumentLine body = isSetext && start != null ? start.NextLine : start;
        for (DocumentLine line = body; line != null; line = line.NextLine) {
            int level = isLiteralOrNonHeading(line) ? 0 : headingLevelOfLine(line);
            if (level > 0 && level <= headingLevel) break;
            collapseEnd = line;
        }
        if (collapseEnd == null) return false;
        collapseStart = start;
        return true;
    }
    internal static bool HasFoldableBodyQuick(DocumentLine headingLine, int headingLevel, bool isSetext,
        Func<DocumentLine, int> headingLevelOfLine) {
        DocumentLine body = headingLine.NextLine;
        if (isSetext && body != null) body = body.NextLine;
        if (body == null) return false;
        int level = headingLevelOfLine(body);
        return level == 0 || level > headingLevel;
    }
}
}
