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
        return BuildCore(snapshot, cancellation, observe, true);
    }
    internal sealed class FoldScan {
        internal readonly List<HeadingEntry> Entries;
        readonly byte[] details;
        readonly System.Collections.BitArray literal;
        internal bool RequiresDocumentState;
        internal FoldScan(TextDocument document) {
            details = new byte[document.LineCount + 1];
            literal = new System.Collections.BitArray(details.Length);
            Entries = BuildCore(document.CreateSnapshot(), CancellationToken.None, Observe, false);
        }
        void Observe(MarkdownLivePreview.StreamBlockLine row) {
            if (row.LineNumber >= details.Length || row.Length > HtmlTableModel.SourceLimit) {
                RequiresDocumentState = true;
                return;
            }
            if (row.Block.After.HtmlDepth != 0)
                details[row.LineNumber] = (byte)MarkdownLivePreview.FoldDetailsDepth(ref row.Block.After);
            if (row.Length >= 9 && (row.Block.InFrontMatter || MarkdownLivePreview.IsVerbatimOpen(row.Block.Before)))
                literal[row.LineNumber] = true;
        }
        bool Literal(DocumentLine line) { return literal[line.LineNumber]; }
        internal bool Crosses(TextDocument document, int from, int to) {
            int starts = details[from - 1];
            if (starts != details[to]) return true;
            return starts != 0 && !DetailsFold.SameBoundary(document, from, to, starts, Literal, this);
        }
    }
    static List<HeadingEntry> BuildCore(ITextSource snapshot, CancellationToken cancellation,
        Action<MarkdownLivePreview.StreamBlockLine> observe, bool titles) {
        var entries = new List<HeadingEntry>();
        var open = new Stack<int>();
        Action<int, int> close = delegate(int last, int offset) {
            int index = open.Pop();
            HeadingEntry entry = entries[index];
            entry.SectionEndLine = last;
            entry.SectionEndOffset = offset;
            entries[index] = entry;
        };
        int lastLine = MarkdownLivePreview.WalkHeadingRows(snapshot, cancellation, true, titles, delegate(HeadingEntry row) {
            while (open.Count != 0 && entries[open.Peek()].Level >= row.Level) close(row.LineNumber - 1, row.Offset);
            open.Push(entries.Count);
            entries.Add(row);
        }, observe);
        while (open.Count != 0) close(lastLine, snapshot.TextLength);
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
