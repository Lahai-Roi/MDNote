using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Utils;

namespace MDNote {
internal static class LiveCompositionGeometry {
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Form { public int Style,X,Y,Left,Top,Right,Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    struct Font {
        public int Height,Width,Escapement,Orientation,Weight;
        public byte Italic,Underline,Strike,CharSet,OutPrecision,ClipPrecision,Quality,Pitch;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr,SizeConst=32)] public string Face;
    }
    [System.Runtime.InteropServices.DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr context);
    [System.Runtime.InteropServices.DllImport("imm32.dll")] static extern bool ImmSetCompositionWindow(IntPtr context,ref Form form);
    [System.Runtime.InteropServices.DllImport("imm32.dll")] static extern bool ImmGetCompositionWindow(IntPtr context,out Form form);
    [System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)] static extern bool ImmSetCompositionFontW(IntPtr context,ref Font font);
    [System.Runtime.InteropServices.DllImport("imm32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)] static extern bool ImmGetCompositionFontW(IntPtr context,out Font font);
    internal sealed class BaselineMetric { internal Typeface Face; internal double Size,Baseline,Height; }
    static readonly List<BaselineMetric> baselines=new List<BaselineMetric>();
    internal static int BaselineCacheCount { get { return baselines.Count; } }
#if PROBES
    internal static long NativeWrites;
#endif
    internal static BaselineMetric Metric(Typeface face,double size) {
        foreach (BaselineMetric entry in baselines) if (entry.Face.Equals(face) && entry.Size==size) return entry;
        FormattedText text=new FormattedText("가",CultureInfo.CurrentCulture,FlowDirection.LeftToRight,face,size,Brushes.Black);
        BaselineMetric metric=new BaselineMetric {Face=face,Size=size,Baseline=text.Baseline,Height=text.Height};
        if (baselines.Count==16) baselines.RemoveAt(0);
        baselines.Add(metric);return metric;
    }
    static double Baseline(Typeface face,double size) { return Metric(face,size).Baseline; }
    internal static TextRunProperties CellFont(MarkdownLivePreview.CellText text,int relative) {
        if (text.Properties.Length==0) return text.Default;
        int target=Math.Max(text.Map[0],relative-1),lo=0,hi=text.Properties.Length-1;
        while (lo<hi) { int middle=(lo+hi)/2;if (text.Map[middle]<target) lo=middle+1;else hi=middle; }
        while (text.IsPad(lo) && lo+1<text.Properties.Length) lo++;
        return text.Properties[lo];
    }
    internal static Point Position(SourceEditor editor,out double size,out Typeface face) {
        var view=editor.TextArea.TextView;var caret=editor.TextArea.Caret;
        size=editor.FontSize;face=new Typeface(editor.FontFamily,editor.FontStyle,editor.FontWeight,editor.FontStretch);
        var visual=view.GetVisualLine(caret.Line);
        if (visual==null || visual.IsDisposed) return new Point(Double.NaN,Double.NaN);
        // A wrapped table row can map one source offset to visual stops on different rows or cells.
        ICSharpCode.AvalonEdit.TextViewPosition position=caret.Position;
        int relative=caret.Offset-visual.FirstDocumentLine.Offset;
        int canonical=visual.GetVisualColumn(relative);
        // AvalonEdit can retain a stale visual column after a table row is reprojected.
        int column=position.VisualColumn;
        bool trusted=column>=0 && (column==canonical || visual.GetRelativeOffset(column)==relative);
        if (!trusted) column=canonical;
        bool atEnd=position.IsAtEndOfLine && column==canonical;
        Rect rectangle=trusted ? caret.CalculateCaretRectangle() : Rect.Empty;
        TextRunProperties properties=null;
        ImeInlineElement drawnIme=editor.ImeDrawnElement();
        foreach (VisualLineElement element in visual.Elements) {
            var strut=element as MarkdownLivePreview.StrutElement;
            if (strut==null || strut.Layout==null) continue;
            MarkdownLivePreview.CellText chosen=null;
            foreach (MarkdownLivePreview.CellText text in strut.Layout.Texts) {
                if (text==null || text.Map.Length==0) continue;
                int first=text.Map[0],last=text.Map[text.Map.Length-1];
                if (relative<first || relative>last) continue;
                if (chosen==null) chosen=text;
                if (relative<last) { chosen=text; break; }
            }
            if (chosen!=null) properties=CellFont(chosen,relative);
            break;
        }
        bool hasDrawnFont=drawnIme!=null && drawnIme.DrawnFace!=null && drawnIme.DrawnEm>=4;
        if (properties==null && !hasDrawnFont) {
            bool afterMarker;
            var run=ImeInlineStyle.CaretRun(visual,relative,out afterMarker);
            if (afterMarker) properties=run.TextRunProperties;
        }
        if (properties==null && !hasDrawnFont) {
            TextLine line=visual.GetTextLine(column,atEnd);
            int start=0;foreach (TextLine previous in visual.TextLines) { if (previous==line) break; start+=previous.Length; }
            int target=Math.Max(0,column-start-1),at=0;
            foreach (var span in line.GetTextRunSpans()) {
                if (span.Value is TextCharacters) properties=span.Value.Properties;
                if (target<at+span.Length) break;
                at+=span.Length;
            }
            if (properties==null || properties.FontRenderingEmSize<4) {
                properties=null;
                int pass=0;
                foreach (var span in line.GetTextRunSpans()) {
                    if (pass+span.Length>target && span.Value is TextCharacters && span.Value.Properties.FontRenderingEmSize>=4) { properties=span.Value.Properties;break; }
                    pass+=span.Length;
                }
            }
        }
        if (properties!=null) { size=properties.FontRenderingEmSize;face=properties.Typeface; }
        else if (hasDrawnFont) { size=drawnIme.DrawnEm;face=drawnIme.DrawnFace; }
        double pendingSize=editor.PendingImeSize();
        if (pendingSize>=6) size=pendingSize;
        TextLine own=rectangle.IsEmpty ? visual.GetTextLine(column,atEnd) : visual.GetTextLineByVisualYPosition(rectangle.Y);
        double x=rectangle.IsEmpty ? visual.GetTextLineVisualXPosition(own,column) : rectangle.X;
        // AvalonEdit's stock caret can sit on the right border of a right-aligned cell, outside the usable IME area.
        MarkdownLivePreview.Session session=MarkdownLivePreview.SessionFor(editor);
        bool inCell=false;
        if (session!=null) {
            double cellLeft,cellRight;
            if (session.CaretCellHorizontal(out cellLeft,out cellRight)) {
                inCell=true;
                Rect drawn=session.DrawnTableCaret;
                double localX=x-view.HorizontalOffset;
                Rect compStart;
                if (session.CompositionStartRect(out compStart)) {
                    localX=compStart.X;
                    TextLine startRow=visual.GetTextLineByVisualYPosition(compStart.Y+view.VerticalOffset+1);
                    if (startRow!=null) own=startRow;
                }
                else if (!drawn.IsEmpty && drawn.Left>=cellLeft-0.5 && drawn.Left<=cellRight+0.5) localX=drawn.X;
                else {
                    double limit=cellRight-Math.Max(1,SystemParameters.CaretWidth);
                    if (limit<cellLeft) limit=cellLeft;
                    if (localX<cellLeft) localX=cellLeft;
                    if (localX>limit) localX=limit;
                }
                x=localX+view.HorizontalOffset;
            }
        }
        // The IME anchors candidate windows to the composition form point, which must mark the start of the preedit string.
        if (!inCell) {
            int imeStart=drawnIme==null ? -1 : drawnIme.VisualColumn;
            if (imeStart>=0) {
                TextLine startLine=visual.GetTextLine(imeStart,false);
                own=startLine;x=visual.GetTextLineVisualXPosition(startLine,imeStart);
            }
        }
        double baseline=visual.GetTextLineVisualYPosition(own,VisualYPosition.Baseline);
        return new Point(x,baseline-Baseline(face,size))-view.ScrollOffset;
    }
    internal static Point ToDevice(SourceEditor editor,System.Windows.Interop.HwndSource source,Point position) {
        var view=editor.TextArea.TextView;
        Point transformed=view.TransformToAncestor(source.RootVisual).Transform(position);
        return source.CompositionTarget.TransformToDevice.Transform(transformed);
    }
    // CFS_RECT bounds IME wrapping to the editor body while keeping the first row at ptCurrentPos.
    internal const int CompositionFormStyle=0x0001;
    internal static Rect BodyArea(SourceEditor editor,System.Windows.Interop.HwndSource source) {
        if (source==null || source.RootVisual==null || !source.RootVisual.IsAncestorOf(editor.TextArea.TextView)) return Rect.Empty;
        var view=editor.TextArea.TextView;
        Rect bounds=view.TransformToAncestor(source.RootVisual).TransformBounds(new Rect(0,0,view.ActualWidth,view.ActualHeight));
        return Rect.Transform(bounds,source.CompositionTarget.TransformToDevice);
    }
    internal static void Apply(SourceEditor editor,System.Windows.Interop.HwndSource source) {
        if (source.RootVisual==null || !source.RootVisual.IsAncestorOf(editor.TextArea.TextView)) return;
        double size;Typeface face;Point position=Position(editor,out size,out face);
        if (Double.IsNaN(position.X) || Double.IsNaN(position.Y)) return;
        var view=editor.TextArea.TextView;
        var visual=view.GetVisualLine(editor.TextArea.Caret.Line);
        if (visual==null) return;
        foreach (VisualLineElement element in visual.Elements) if (element is MarkdownLivePreview.TableRowElement) {
            element.TextRunProperties.SetFontRenderingEmSize(size);element.TextRunProperties.SetTypeface(face);
        }
        var transform=view.TransformToAncestor(source.RootVisual);
        Rect bounds=BodyArea(editor,source);
        position=transform.Transform(position);
        Matrix device=source.CompositionTarget.TransformToDevice;
        position=device.Transform(position);
        double x=Math.Min(Math.Max(position.X,bounds.Left),Math.Max(bounds.Left,bounds.Right));
        double y=Math.Min(Math.Max(position.Y,bounds.Top),Math.Max(bounds.Top,bounds.Bottom));
        string name=face.FontFamily.Source;int comma=name.IndexOf(',');if (comma>0) name=name.Substring(0,comma).Trim();
        // IMM font quality must match SourceEditor.CompositionFont to prevent reciprocal font writes.
        var font=new Font {Height=-Math.Max(1,(int)Math.Round(size*VisualTreeHelper.GetDpi(editor).DpiScaleY)),Weight=face.Weight.ToOpenTypeWeight(),Italic=(byte)(face.Style==FontStyles.Normal ? 0 : 1),CharSet=1,Quality=4,Face=name.Length>31 ? name.Substring(0,31) : name};
        var form=new Form {Style=CompositionFormStyle,X=(int)x,Y=(int)y,Left=(int)bounds.Left,Top=(int)bounds.Top,Right=(int)bounds.Right,Bottom=(int)bounds.Bottom};
        IntPtr context=ImmGetContext(source.Handle);if (context==IntPtr.Zero) return;
        try {
            // IMM setters can re-notify SourceEditor, so writing unchanged geometry can create a dispatcher loop.
            Font currentFont;Form currentForm;
            if (!ImmGetCompositionFontW(context,out currentFont) || currentFont.Height!=font.Height ||
                currentFont.Weight!=font.Weight || currentFont.Italic!=font.Italic || currentFont.Face!=font.Face) {
                ImmSetCompositionFontW(context,ref font);
#if PROBES
                NativeWrites++;
#endif
                if (ImeTrace.Enabled) ImeTrace.Write("ime live font "+font.Face+"/"+font.Height);
            }
            if (!ImmGetCompositionWindow(context,out currentForm) || currentForm.Style!=form.Style ||
                currentForm.X!=form.X || currentForm.Y!=form.Y || currentForm.Left!=form.Left || currentForm.Top!=form.Top ||
                currentForm.Right!=form.Right || currentForm.Bottom!=form.Bottom) {
                ImmSetCompositionWindow(context,ref form);
#if PROBES
                NativeWrites++;
#endif
            }
            editor.NoteCompositionFormWritten(source.Handle);
        } finally { ImmReleaseContext(source.Handle,context); }
    }
}
internal static partial class MarkdownLivePreview {
    internal sealed class Settings {
        internal double FontSize=16;
        internal double FontScale { get { return FontSize>0 ? FontSize/16 : 1; } }
        internal string Family="Malgun Gothic";
        internal double LinePercent=150;
        internal bool Dark;
        internal Color? TextColor;
        internal bool WordWrap=true;
        internal Func<string> Newline;
        internal bool HeadingMarks=true;
        internal bool HeadingHash;
        internal string BaseDirectory;
        internal bool ReadOnly;
        internal Func<string,string> Translate;
        internal Action<string> Notice;
        internal bool Busy;
        internal TocData Toc;
        internal Action TocRequested;
        internal bool HideMarkers = HideMarkersFromEnvironment();
        internal static bool HideMarkersFromEnvironment() {
            return Program.IsSelfTest && Environment.GetEnvironmentVariable("MDNOTE_HIDE_MARKERS") == "1";
        }
    }

#if PROBES
    internal static long DiagParses, DiagParseTicks, DiagDraws;
    internal static long DiagMeasureCells, DiagMeasureTicks, DiagRows, DiagRowTicks, DiagTableTicks, DiagMarkers, DiagMarkerTicks;
    internal static long DiagBlockScans, DiagBlockTicks, DiagStructural;
    internal static long DiagLineBuilds;
    internal static long DiagFoldGuards, DiagFoldRecoveries;
    internal static long DiagReferenceScanLines;
    internal static int ProbeImageDecodeDelay;
    internal static long DiagImageRuns;
    internal static double DiagImageWidth, DiagImageHeight;
#endif

    internal static Session Attach(SourceEditor editor, Settings settings) {
        if (editor == null) throw new ArgumentNullException("editor");
        if (settings == null) throw new ArgumentNullException("settings");
        return new Session(editor, settings);
    }
    static readonly List<Session> attachedSessions = new List<Session>();
    internal static Session SessionFor(SourceEditor editor) {
        if (editor == null) return null;
        for (int i = 0; i < attachedSessions.Count; i++) {
            Session session = attachedSessions[i];
            if (!session.IsDisposed && Object.ReferenceEquals(session.Editor, editor)) return session;
        }
        return null;
    }

    static readonly double[] HeadingScale = { 1, 2, 1.6, 1.3, 1.15, 1.1, 1.06 };
    internal const int ParseLimit = 16384;
    const int MaxSpans = 256;
    static readonly FontFamily CodeFamily = new FontFamily("Consolas, Malgun Gothic");
    static readonly Geometry CopyIconGeometry = Geometry.Parse(Ui.CopyIconData);
    static readonly Geometry CopyCheckGeometry = Geometry.Parse(Ui.CopyCheckData);
    internal static FontFamily InlineCodeFamily { get { return CodeFamily; } }
    internal static FontFamily SourceFace(string family) {
        if (String.IsNullOrEmpty(family)) return CodeFamily;
        family=family.Trim();
        if (family.Length==0) return CodeFamily;
        if (family.IndexOf(',')>=0) return new FontFamily(family);
        FontFamily cached;
        if (!sourceFaces.TryGetValue(family,out cached)) {
            cached=new FontFamily(HangulAndProportional(family) ? "Consolas, "+family : family);
            if (sourceFaces.Count>=16) sourceFaces.Clear();
            sourceFaces.Add(family,cached);
        }
        return cached;
    }
    static readonly Dictionary<string,FontFamily> sourceFaces=new Dictionary<string,FontFamily>();
    static bool HangulAndProportional(string family) {
        try {
            GlyphTypeface glyphs;
            if (!new Typeface(new FontFamily(family),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal).TryGetGlyphTypeface(out glyphs)) return false;
            ushort hangul,narrow,wide;
            if (!glyphs.CharacterToGlyphMap.TryGetValue(0xAC00,out hangul)) return false;
            if (!glyphs.CharacterToGlyphMap.TryGetValue('i',out narrow) || !glyphs.CharacterToGlyphMap.TryGetValue('W',out wide)) return false;
            double narrowWidth,wideWidth;
            if (!glyphs.AdvanceWidths.TryGetValue(narrow,out narrowWidth) || !glyphs.AdvanceWidths.TryGetValue(wide,out wideWidth)) return false;
            return Math.Abs(narrowWidth-wideWidth)>0.001;
        } catch (Exception) { return false; }
    }
    internal static double NumberSlot(FontFamily family,double size) {
        var text=new FormattedText("100.",CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),size,Brushes.Black);
        return Math.Max(18,Math.Ceiling(text.WidthIncludingTrailingWhitespace+size*.75+1));
    }
    internal const double MinimumColumnWidth=140;
    internal const double CellPadding=10.5;
    internal const double TableRowPad=6.5;
    internal const double KeyboardPadEm=.35;
    internal const double ScriptShiftEm=.33;
    internal const double SubScriptShiftEm=.2;
    internal enum ScriptPiece { Skip, Source, Glyph }
    internal static ScriptPiece ClassifyScriptElement(VisualLineElement element) {
        if (element==null || element.DocumentLength<=0 || element.VisualLength<=0) return ScriptPiece.Skip;
        if (element is VisualLineText) return element.DocumentLength==element.VisualLength ? ScriptPiece.Source : ScriptPiece.Skip;
        if (element is FormattedTextElement || element is EmojiElement) return ScriptPiece.Glyph;
        return ScriptPiece.Skip;
    }
    internal static double ColumnFloor(double viewWidth,int count) {
        return ColumnFloor(viewWidth,count,1);
    }
    internal static double ColumnFloor(double viewWidth,int count,double scale) {
        double available=Math.Max(40,viewWidth-4);
        double floor=MinimumColumnWidth*(scale>0?scale:1);
        return count>0 ? Math.Max(CellPadding*2+1,Math.Min(floor,available/count)) : floor;
    }
    internal static double ColumnCap(double viewWidth,int count) {
        return ColumnCap(viewWidth,count,1);
    }
    internal static double ColumnCap(double viewWidth,int count,double scale) {
        double available=Math.Max(200,viewWidth-40);
        return Math.Max(MinimumColumnWidth*(scale>0?scale:1),available/Math.Max(1,count));
    }
    internal static double[] TableWidths(double[] preferredWidths,double[] minima,int count,double viewWidth,bool wrap) {
        return TableWidths(preferredWidths,minima,count,viewWidth,wrap,1);
    }
    internal static double[] TableWidths(double[] preferredWidths,double[] minima,int count,double viewWidth,bool wrap,double scale) {
        const double padding=10.5;
        double available=Math.Max(40,viewWidth-4),boundary=0;
        double floor=ColumnFloor(viewWidth,count,scale);
        var min=new double[count];var want=new double[count];var widths=new double[count];
        double preferred=0,minimum=0;
        for(int c=0;c<count;c++) {
            min[c]=Math.Max(padding*2+1,(c<minima.Length ? minima[c] : 0)+padding*2);
            want[c]=Math.Max(floor,(c<preferredWidths.Length ? preferredWidths[c] : 0)+padding*2);
            if(want[c]<min[c]) want[c]=min[c];
            preferred+=want[c];minimum+=min[c];
        }
        if(wrap && preferred>available && count>0) {
            var extra=new double[count];double reserve=0,extraTotal=0,extraMax=0;
            for(int c=0;c<count;c++) {
                reserve+=floor;
                if(min[c]>floor) { extra[c]=min[c]-floor;extraTotal+=extra[c];if(extra[c]>extraMax) extraMax=extra[c]; }
            }
            double spare=Math.Max(0,available-.5-reserve);
            if(extraTotal>spare) {
                double low=0,high=extraMax;
                for(int step=0;step<60;step++) {
                    double level=(low+high)/2,sum=0;
                    for(int c=0;c<count;c++) sum+=Math.Min(extra[c],level);
                    if(sum>spare) high=level; else low=level;
                }
                preferred=0;minimum=0;
                for(int c=0;c<count;c++) {
                    if(extra[c]>low) min[c]-=extra[c]-low;
                    if(want[c]<min[c]) want[c]=min[c];
                    preferred+=want[c];minimum+=min[c];
                }
            }
        }
        if(preferred<=available) {
            Array.Copy(want,widths,count);
        } else if(minimum>available) {
            for(int c=0;c<count;c++) widths[c]=wrap ? Math.Max(padding*2+1,available/count) : min[c];
        } else {
            double low=0,high=0;
            for(int c=0;c<count;c++) if(want[c]>high) high=want[c];
            for(int step=0;step<60;step++) {
                double level=(low+high)/2,sum=0;
                for(int c=0;c<count;c++) sum+=Math.Min(want[c],Math.Max(min[c],level));
                if(sum>available) high=level; else low=level;
            }
            for(int c=0;c<count;c++) widths[c]=Math.Min(want[c],Math.Max(min[c],low));
        }
        for(int c=0;c<count;c++) {
            double next=Math.Floor((boundary+widths[c])*100)/100;widths[c]=next-boundary;boundary=next;
        }
        return widths;
    }

    internal sealed class ListState {
        internal int Indent, Depth, Number, Content;
        internal int QuoteDepth;
        internal bool Ordered, Task;
        internal char Delimiter;
        internal DocumentLine Start;
        internal ListState Parent;
        internal bool Same(ListState other) {
            return other != null && Indent == other.Indent && Depth == other.Depth && Number == other.Number && QuoteDepth == other.QuoteDepth &&
                Content == other.Content && SameListKind(Ordered, Task, Delimiter, other.Ordered, other.Task, other.Delimiter) && Start == other.Start &&
                (Parent == other.Parent || Parent != null && Parent.Same(other.Parent));
        }
    }
    internal struct ListPrefix {
        internal int Indent, Start, MarkerEnd, End, Number, Body;
        internal int Content;
        internal bool Ordered, Task, Checked;
        internal char Delimiter;
        internal string NumberSource;
        internal string RawNumber { get { return Ordered ? NumberSource.Substring(Start, MarkerEnd - Start - 1) : null; } }
    }
    internal static bool ReadList(string text, out ListPrefix prefix) {
        return ReadList(text, 0, out prefix);
    }
    static int RuleIndentAt(string text, int from, int scannedIndent) {
        if (from <= 0) return scannedIndent;
        int origin = ListScanStart(text);
        if (origin < 0 || origin >= from) return scannedIndent;
        int extra = 0;
        for (int i = origin; i < from; i++) {
            char c = text[i];
            if (c == ' ') extra++;
            else if (c == '\t') extra += 4;
            else return scannedIndent;
        }
        return extra + scannedIndent;
    }
    internal static bool ReadList(string text, int from, out ListPrefix prefix) {
        prefix = new ListPrefix(); int p = Math.Max(0, Math.Min(from, text.Length)); int column = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { int width = text[p] == '\t' ? 4 : 1; prefix.Indent += width; column += width; p++; }
        prefix.Start = p;
        if (p + 1 < text.Length && "-*+".IndexOf(text[p]) >= 0 && (text[p + 1] == ' ' || text[p + 1] == '\t')) {
            if ((text[p] == '-' || text[p] == '*') && IsContainerRule(text, p, RuleIndentAt(text, from, prefix.Indent))) return false;
            prefix.Delimiter = text[p]; p++; column++;
        }
        else {
            int start = p, number = 0;
            while (p < text.Length && p - start < 9 && text[p] >= '0' && text[p] <= '9') number = number * 10 + (text[p++] - '0');
            if (p == start || p + 1 >= text.Length || (text[p] != '.' && text[p] != ')') || (text[p + 1] != ' ' && text[p + 1] != '\t')) return false;
            column += p - start + 1;
            prefix.Ordered = true;
            prefix.NumberSource = text;
            prefix.Delimiter = text[p];
            prefix.Number = ListDisplayNumber(number);
            p++;
        }
        prefix.MarkerEnd = p;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { column += text[p] == '\t' ? 4 : 1; p++; }
        prefix.Content = column;
        prefix.End = prefix.Body = p;
        prefix.Task = !prefix.Ordered && p + 2 < text.Length && text[p] == '[' && text[p + 2] == ']' && " xX".IndexOf(text[p + 1]) >= 0 &&
            (p + 3 >= text.Length || (text[p + 3] != '(' && text[p + 3] != '['));
        if (prefix.Task) { prefix.Checked = text[p + 1] != ' '; p += 3; while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++; prefix.Body = p; }
        return true;
    }
    internal static int ListDisplayNumber(int number) { return number > 0 && number < 1000000 ? number : 1; }
    static int ListScanStart(string text) {
        QuotePrefix quote = QuoteMarkers(text);
        return quote.Depth > 0 ? quote.BodyStart : 0;
    }
    internal struct QuotePrefix {
        internal int Depth, BodyStart, FirstBodyStart, IndentEnd;
        internal int WideMarkers;
        internal int MarkerStart(int index) {
            int result = IndentEnd;
            for (int i = 0; i < index; i++) result += 1 + ((WideMarkers >> i) & 1);
            return result;
        }
        internal int MarkerEnd(int index) { return MarkerStart(index) + 1 + ((WideMarkers >> index) & 1); }
    }
    internal static QuotePrefix QuoteMarkers(string text, int alreadyRead = 0) {
        if (text == null || alreadyRead >= MaxQuoteMarkers) return new QuotePrefix();
        int p = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
        return QuoteMarkersAt(text, p, alreadyRead);
    }
    internal const int MaxQuoteMarkers = 6;
    static QuotePrefix QuoteMarkersAt(string text, int p, int alreadyRead = 0) {
        int levels = 0, first = p, indentEnd = p, wide = 0;
        while (levels < MaxQuoteMarkers - alreadyRead && p < text.Length && text[p] == '>') {
            p++;
            if (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { p++; wide |= 1 << levels; }
            if (++levels == 1) first = p;
        }
        return new QuotePrefix { Depth = levels, BodyStart = p, FirstBodyStart = first, IndentEnd = indentEnd, WideMarkers = wide };
    }
    static int QuoteMarkers(string text, out int bodyStart) {
        QuotePrefix quote = QuoteMarkers(text);
        bodyStart = quote.BodyStart;
        return quote.Depth;
    }
    static bool QuoteBodyParagraph(string text, int bodyStart) {
        int p = bodyStart, indent = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { indent += text[p] == '\t' ? 4 : 1; p++; }
        if (p >= text.Length) return false;
        if (AtxStart(text, p)) return false;
        if (IsRule(text, p, indent)) return false;
        if (FenceStart(text, p)) return false;
        ListPrefix prefix;
        if (ReadList(text, bodyStart, out prefix)) return false;
        return true;
    }
    static bool LazyQuoteLine(string text, BlockState before, TextDocument document, DocumentLine line) {
        return LazyQuoteLineAt(text, before, new DocumentLineSource(document, line));
    }
    static bool FenceStart(string text, int start) {
        int p = start;
        if (p >= text.Length || (text[p] != '`' && text[p] != '~')) return false;
        char marker = text[p];
        int count = 0;
        while (p < text.Length && text[p] == marker) { count++; p++; }
        if (count < 3) return false;
        if (marker == '`') {
            while (p < text.Length) {
                if (text[p] == '`') return false;
                p++;
            }
        }
        return true;
    }
    internal static bool SameListKind(bool ordered, bool task, bool otherOrdered, bool otherTask) {
        return ordered == otherOrdered && task == otherTask;
    }
    internal static bool SameListKind(bool ordered, bool task, char delimiter, bool otherOrdered, bool otherTask, char otherDelimiter) {
        return SameListKind(ordered, task, otherOrdered, otherTask) && delimiter == otherDelimiter;
    }

    static int ColumnsToNextQuoteMarker(string text, int skipQuotes) {
        int p = 0, columns = 0;
        for (int q = 0; q < skipQuotes; q++) {
            if (q == 0) while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
            if (p >= text.Length || text[p] != '>') break;
            p++;
            if (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
        }
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        return columns;
    }
    internal static ListState PreviousListForQuote(ListState beforeList, int beforeQuote, int quote, string text) {
        if (beforeList == null || quote == beforeQuote) return beforeList;
        if (quote > beforeQuote) {
            int columns = ColumnsToNextQuoteMarker(text, beforeQuote);
            for (ListState state = beforeList; state != null; state = state.Parent) if (state.QuoteDepth <= beforeQuote && state.Content <= columns) return state;
            return null;
        }
        for (ListState state = beforeList; state != null; state = state.Parent) {
            if (state.QuoteDepth == quote) return state;
            if (state.QuoteDepth < quote && state.Content <= ColumnsToNextQuoteMarker(text, state.QuoteDepth)) return state;
        }
        return null;
    }
    static ListState NextList(string text, int start, DocumentLine line, ListState previous, int quoteDepth) {
        ListPrefix prefix; if (!ReadList(text, start, out prefix)) return null;
        while (previous != null && previous.QuoteDepth == quoteDepth && (previous.Indent > prefix.Indent ||
            previous.Indent == prefix.Indent && !SameListKind(previous.Ordered, previous.Task, previous.Delimiter, prefix.Ordered, prefix.Task, prefix.Delimiter) ||
            previous.Indent < prefix.Indent && prefix.Indent < previous.Content)) previous = previous.Parent;
        bool same = previous != null && previous.QuoteDepth == quoteDepth && previous.Indent == prefix.Indent;
        return new ListState { Indent=prefix.Indent, Content=prefix.Content, QuoteDepth=quoteDepth,
            Depth=same ? previous.Depth : previous == null || previous.QuoteDepth != quoteDepth ? 0 : previous.Depth + 1,
            Ordered=prefix.Ordered, Task=prefix.Task, Delimiter=prefix.Delimiter, Number=prefix.Ordered ? same ? previous.Number + 1 : prefix.Number : 0,
            Start=same ? previous.Start : line, Parent=same ? previous.Parent : previous };
    }
    static bool TryContinuationColumns(string text, int start, bool underline, out int columns) {
        int p = Math.Max(0, Math.Min(start, text.Length));
        columns = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        if (p >= text.Length || text[p] == '>') return false;
        if (!underline && IsRule(text, p, columns)) return false;
        if (columns <= 3) {
            bool note; int idStart, idEnd, colon, bodyStart;
            if (DefinitionLine(text, p, out note, out idStart, out idEnd, out colon, out bodyStart)) return false;
        }
        return true;
    }
    internal static bool IsContinuationLineText(string text, int start, int contentColumn) {
        int columns;
        return TryContinuationColumns(text, start, false, out columns) && columns >= contentColumn;
    }
    static ListState ContinuationList(string text, int start, ListState previous, bool underline, int quote) {
        int columns;
        if (!TryContinuationColumns(text, start, underline, out columns)) return null;
        for (ListState state = previous; state != null; state = state.Parent) {
            if (state.QuoteDepth > quote) continue;
            if (state.QuoteDepth == quote ? columns >= state.Content : state.Content <= ColumnsToNextQuoteMarker(text, state.QuoteDepth)) return state;
        }
        return null;
    }
    static ListState QuoteContinuationList(string text, ListState previous) {
        if (previous == null) return null;
        int p = 0, columns = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        if (p >= text.Length || text[p] != '>') return null;
        ListPrefix prefix;
        if (ReadList(text, ListScanStart(text), out prefix)) return null;
        for (ListState state = previous; state != null; state = state.Parent) if (columns >= state.Content) return state;
        return null;
    }
    static bool BlankLine(string text) {
        return BlankLine(text, 0);
    }
    static bool BlankLine(string text, int start) {
        for (int i = start; i < text.Length; i++) if (text[i] != ' ' && text[i] != '\t') return false;
        return true;
    }
    internal const double ListMarkerSlot=35;
    internal const double MarkerGapEm=0.35;
    internal const double MarkerLeadEm=0.2;
    internal const double TaskBoxWidth=ListMarkerSlot-16*MarkerLeadEm;
    internal const double TaskBoxDrawn=14;
    internal const double TaskBoxLeftBase=TaskBoxWidth-16*MarkerGapEm-TaskBoxDrawn;
    internal const double TaskBoxDropEm=0.0625;
    internal static double AxisFromText(double em) {
        return em*MarkerGapEm+TaskBoxDrawn*(em/16)/2;
    }
    internal static double IndentStepWidth(double scale) {
        if (scale<=0) scale=1;
        return ListMarkerSlot*scale;
    }
    internal static double CodeLeadWidth(double scale) {
        if (scale<=0) scale=1;
        return 16*scale;
    }
    internal static double NumberMarkerWidth(double scale) {
        return ListMarkerSlot*(scale<=0?1:scale);
    }
    internal static double ListSlotWidth(ListState state) {
        return ListSlotWidth(state,1);
    }
    internal static double ListSlotWidth(ListState state,double scale) {
        if (scale<=0) scale=1;
        return state==null ? ListMarkerSlot*scale : IndentStepWidth(scale);
    }
    internal static double ListContentWidth(ListState list) {
        return ListContentWidth(list,1);
    }
    internal static double ListContentWidth(ListState list,double scale) {
        if (list==null) return 0;
        if (scale<=0) scale=1;
        var chain=new List<ListState>();
        for (ListState state=list;state!=null&&chain.Count<=16&&state.QuoteDepth==list.QuoteDepth;state=state.Parent) chain.Add(state);
        double step=IndentStepWidth(scale);
        if (chain.Count!=list.Depth+1) return list.Depth*step+ListSlotWidth(list,scale);
        double content=ListSlotWidth(chain[chain.Count-1],scale),error=0;
        for (int i=chain.Count-2;i>=0;i--) {
            double ideal=step+ListSlotWidth(chain[i],scale)-ListSlotWidth(chain[i+1],scale)-error;
            double margin=ideal>0 ? ideal : 0;
            error=error+margin-ideal;
            content+=margin;
        }
        return content;
    }

    internal sealed class HtmlOlState {
        internal readonly int Level;
        internal readonly long Number;
        internal readonly bool Reversed;
        internal readonly HtmlOlState Parent;
        internal HtmlOlState(int level, long number, bool reversed, HtmlOlState parent) {
            Level = level; Number = number; Reversed = reversed; Parent = parent;
        }
        internal static bool Same(HtmlOlState a, HtmlOlState b) {
            while (a != b) {
                if (a == null || b == null || a.Level != b.Level || a.Number != b.Number || a.Reversed != b.Reversed) return false;
                a = a.Parent; b = b.Parent;
            }
            return true;
        }
    }

    internal struct BlockState : IEquatable<BlockState> {
        internal char Fence;
        internal int FenceLength;
        internal DocumentLine FenceStart;
        internal bool Table, TableHeader;
        internal DocumentLine TableStart;
        internal int TableColumns;
        internal ListState List;
        internal bool ListGap;
        internal bool Setext;
        internal int Quote;
        internal bool QuoteParagraph;
        internal AlertKind Alert;
        internal int AlertLevel;
        internal int ItemQuote;
        internal AlertKind ItemAlert;
        internal int ItemAlertLevel;
        internal int HtmlDepth;
        internal long HtmlKinds;
        internal HtmlOlState HtmlOl;
        internal int HtmlSince;
        internal DocumentLine HtmlStart;
        internal int HtmlOriginLine() { return HtmlStart != null && !HtmlStart.IsDeleted ? HtmlStart.LineNumber : HtmlSince; }
        internal int HtmlKindAt(int level) { return MarkdownLivePreview.HtmlKindAt(HtmlKinds, level); }
        internal int Math;
        internal DocumentLine MathStart;
        internal int HtmlTable;
        internal DocumentLine HtmlTableStart;
        internal bool HtmlTableOne;
        public bool Equals(BlockState other) {
            return Fence == other.Fence && FenceLength == other.FenceLength && FenceStart == other.FenceStart &&
                Table == other.Table && TableHeader == other.TableHeader && TableStart == other.TableStart && TableColumns == other.TableColumns &&
                Math == other.Math && MathStart == other.MathStart &&
                HtmlTable == other.HtmlTable && HtmlTableStart == other.HtmlTableStart && HtmlTableOne == other.HtmlTableOne &&
                ListGap == other.ListGap && Setext == other.Setext && Quote == other.Quote && QuoteParagraph == other.QuoteParagraph &&
                Alert == other.Alert && AlertLevel == other.AlertLevel &&
                ItemQuote == other.ItemQuote && ItemAlert == other.ItemAlert && ItemAlertLevel == other.ItemAlertLevel &&
                HtmlDepth == other.HtmlDepth && HtmlKinds == other.HtmlKinds && HtmlOlState.Same(HtmlOl, other.HtmlOl) &&
                HtmlSince == other.HtmlSince && HtmlStart == other.HtmlStart &&
                (List == other.List || List != null && List.Same(other.List));
        }
    }

    internal sealed class FrontMatterCache {
        readonly TextDocument document;
        int endLine = -1;
        bool candidate;
        int watchEnd;
        int generation;
        int published = -1;
        internal FrontMatterCache(TextDocument document) { this.document = document; }
        internal int Generation { get { return generation; } }
        internal int EndLine { get { if (endLine < 0) Scan(); return endLine; } }
        internal void Reset() { endLine = -1; candidate = false; watchEnd = 0; }
        void Scan() {
            candidate = IsFrontMatterOpener(document);
            int next = candidate ? FrontMatterEnd(document) : 0;
            if (published >= 0 && next != published) generation++;
            published = next;
            endLine = next;
            if (endLine > 0) watchEnd = document.GetLineByNumber(endLine).EndOffset;
            else if (candidate) watchEnd = document.GetLineByNumber(Math.Min(200, document.LineCount)).EndOffset;
            else watchEnd = document.GetLineByNumber(1).EndOffset;
        }
        internal int Invalidate(DocumentChangeEventArgs e) {
            if (endLine < 0) return -1;
            if (e.Offset > watchEnd) return -1;
            int old = endLine;
            Reset();
            return old;
        }
    }

    internal const int HtmlMaxLevels = 8;
    internal const int HtmlLineLimit = 200;
    const int HtmlNibbleMax = 15;
    const int HtmlDiv = 1, HtmlDivCenter = 2, HtmlDivRight = 3;
    const int HtmlP = 4, HtmlPCenter = 5, HtmlPRight = 6, HtmlCenter = 7;
    const int HtmlDetails = 8, HtmlQuoteTag = 9;
    const int HtmlUl = 10, HtmlOl = 11, HtmlDl = 12, HtmlFigure = 13, HtmlPre = 14, HtmlPicture = 15;
    static int HtmlKindAt(long kinds, int level) { return (int)((kinds >> (level * 4)) & HtmlNibbleMax); }
    static long HtmlPack(long packed, int shift, int mask, int value) {
        return (packed & ~((long)mask << shift)) | ((long)value << shift);
    }
    static void HtmlSetLevel(ref long kinds, int level, int kind) {
        kinds = HtmlPack(kinds, level * 4, HtmlNibbleMax, kind);
    }
    static bool HtmlTagHasAttribute(string text, InlineHtml.Tag tag, string name) {
        int p = tag.Start + 1 + tag.Name.Length, end = tag.End - 1;
        while (p < end) {
            while (p < end && char.IsWhiteSpace(text[p])) p++;
            int first = p;
            while (p < end && (char.IsLetterOrDigit(text[p]) || text[p] == '-' || text[p] == '_' || text[p] == ':')) p++;
            if (p == first) { p++; continue; }
            bool match = string.Equals(text.Substring(first, p - first), name, StringComparison.OrdinalIgnoreCase);
            while (p < end && char.IsWhiteSpace(text[p])) p++;
            if (p < end && text[p] == '=') {
                p++;
                while (p < end && char.IsWhiteSpace(text[p])) p++;
                if (p < end) {
                    char quote = text[p] == '\'' || text[p] == '"' ? text[p++] : '\0';
                    while (p < end && (quote != '\0' ? text[p] != quote : !char.IsWhiteSpace(text[p]))) p++;
                    if (quote != '\0' && p < end) p++;
                }
            }
            if (match) return true;
        }
        return false;
    }
    static bool HtmlIntAttribute(string text, InlineHtml.Tag tag, string name, out int value) {
        return Int32.TryParse(InlineHtml.Attribute(text, tag, name).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
    internal static void ReadHtmlOlAttributes(string text, InlineHtml.Tag tag, out bool reversed, out int start, out bool hasStart) {
        reversed = HtmlTagHasAttribute(text, tag, "reversed");
        hasStart = HtmlIntAttribute(text, tag, "start", out start);
    }
    internal static bool TryHtmlLiValue(string text, InlineHtml.Tag tag, out int value) {
        return HtmlIntAttribute(text, tag, "value", out value);
    }
    static HtmlOlState HtmlOlInitial(int level, string text, InlineHtml.Tag tag, int reversedItems, HtmlOlState parent) {
        bool reversed, hasStart;
        int start;
        ReadHtmlOlAttributes(text, tag, out reversed, out start, out hasStart);
        if (hasStart) return new HtmlOlState(level, start, reversed, parent);
        return reversedItems >= 0 ? new HtmlOlState(level, reversedItems, true, parent) : new HtmlOlState(level, 1, false, parent);
    }
    static int HtmlOpenKind(InlineHtml.Tag tag, string text) {
        switch (tag.Name) {
            case "div": {
                string align = InlineHtml.Attribute(text, tag, "align");
                if (String.Equals(align, "center", StringComparison.OrdinalIgnoreCase)) return HtmlDivCenter;
                if (String.Equals(align, "right", StringComparison.OrdinalIgnoreCase)) return HtmlDivRight;
                return HtmlDiv;
            }
            case "p": {
                string align = InlineHtml.Attribute(text, tag, "align");
                if (String.Equals(align, "center", StringComparison.OrdinalIgnoreCase)) return HtmlPCenter;
                if (String.Equals(align, "right", StringComparison.OrdinalIgnoreCase)) return HtmlPRight;
                return HtmlP;
            }
            case "center": return HtmlCenter;
            case "details": return HtmlDetails;
            case "blockquote": return HtmlQuoteTag;
            case "ul": return HtmlUl;
            case "ol": return HtmlOl;
            case "dl": return HtmlDl;
            case "figure": return HtmlFigure;
            case "pre": return HtmlPre;
            case "picture": return HtmlPicture;
            default: return 0;
        }
    }
    static bool HtmlKindCloses(int kind, string name) {
        switch (name) {
            case "div": return kind == HtmlDiv || kind == HtmlDivCenter || kind == HtmlDivRight;
            case "p": return kind == HtmlP || kind == HtmlPCenter || kind == HtmlPRight;
            case "center": return kind == HtmlCenter;
            case "details": return kind == HtmlDetails;
            case "blockquote": return kind == HtmlQuoteTag;
            case "ul": return kind == HtmlUl;
            case "ol": return kind == HtmlOl;
            case "dl": return kind == HtmlDl;
            case "figure": return kind == HtmlFigure;
            case "pre": return kind == HtmlPre;
            case "picture": return kind == HtmlPicture;
            default: return false;
        }
    }
    static void HtmlScanLine(string text, int lineNumber, DocumentLine docLine, ref int depth, ref long kinds, ref HtmlOlState ol, ref int since, ref DocumentLine htmlStart, int reversedItems = -1) {
        int countedLevel;
        HtmlScanLine(text, lineNumber, docLine, ref depth, ref kinds, ref ol, ref since, ref htmlStart, reversedItems, out countedLevel);
    }
    static void HtmlScanLine(string text, int lineNumber, DocumentLine docLine, ref int depth, ref long kinds, ref HtmlOlState ol, ref int since, ref DocumentLine htmlStart, int reversedItems, out int countedOlLevel) {
        countedOlLevel = -1;
        int origin = htmlStart != null && !htmlStart.IsDeleted ? htmlStart.LineNumber : since;
        if (depth > 0 && origin > 0 && lineNumber - origin > HtmlLineLimit) { depth = 0; kinds = 0; ol = null; since = 0; htmlStart = null; }
        if (text == null || text.Length < 3) return;
        bool inPre = false;
        for (int i = 0; i < depth; i++) if (HtmlKindAt(kinds, i) == HtmlPre) { inPre = true; break; }
        int start;
        InlineHtml.Tag lineTag = InlineHtml.BlockTagLine(text, out start);
        if (inPre && !(lineTag != null && lineTag.Closing && lineTag.Name == "pre")) return;
        if (lineTag != null) {
            if (lineTag.Closing) {
                int found = -1;
                for (int i = depth - 1; i >= 0; i--) if (HtmlKindCloses(HtmlKindAt(kinds, i), lineTag.Name)) { found = i; break; }
                if (found >= 0) {
                    while (depth > found) HtmlSetLevel(ref kinds, --depth, 0);
                    while (ol != null && ol.Level >= depth) ol = ol.Parent;
                    if (depth == 0) { since = 0; htmlStart = null; }
                }
                return;
            }
            if (lineTag.Name == "li") { countedOlLevel = HtmlCountItem(kinds, ref ol, depth, text, lineTag); return; }
            if (lineTag.Name == "hr") return;
            int open = HtmlOpenKind(lineTag, text);
            if (open <= 0 || depth >= HtmlMaxLevels) return;
            HtmlSetLevel(ref kinds, depth, open);
            if (open == HtmlOl) ol = HtmlOlInitial(depth, text, lineTag, reversedItems, ol);
            depth++;
            if (depth == 1) { if (docLine != null && !docLine.IsDeleted && docLine.LineNumber == lineNumber) { htmlStart = docLine; since = 0; } else { htmlStart = null; since = lineNumber; } }
            return;
        }
        InlineHtml.Tag detTag, sumTag;
        if (InlineHtml.DetailsSummaryLine(text, out detTag, out sumTag)) {
            int open = HtmlOpenKind(detTag, text);
            if (open > 0 && depth < HtmlMaxLevels) {
                HtmlSetLevel(ref kinds, depth, open);
                depth++;
                if (depth == 1) { if (docLine != null && !docLine.IsDeleted && docLine.LineNumber == lineNumber) { htmlStart = docLine; since = 0; } else { htmlStart = null; since = lineNumber; } }
            }
            return;
        }
        InlineHtml.Tag lead = InlineHtml.LeadingBlockTag(text, out start);
        if (lead != null && !lead.Closing && lead.Name == "li") countedOlLevel = HtmlCountItem(kinds, ref ol, depth, text, lead);
    }
    static int HtmlCountItem(long kinds, ref HtmlOlState ol, int depth, string text, InlineHtml.Tag item) {
        for (int i = depth - 1; i >= 0; i--) {
            int kind = HtmlKindAt(kinds, i);
            if (kind == HtmlUl) return -1;
            if (kind == HtmlOl) {
                while (ol != null && ol.Level > i) ol = ol.Parent;
                bool reversed = ol != null && ol.Level == i && ol.Reversed;
                long number = ol != null && ol.Level == i ? ol.Number : 1;
                int value;
                if (HtmlIntAttribute(text, item, "value", out value)) number = value;
                HtmlOlState parent = ol != null && ol.Level == i ? ol.Parent : ol;
                ol = new HtmlOlState(i, number + (reversed ? -1L : 1L), reversed, parent);
                return i;
            }
        }
        return -1;
    }
    static BlockState HtmlCarry(BlockState before, BlockState next) {
        next.HtmlDepth = before.HtmlDepth;
        next.HtmlKinds = before.HtmlKinds;
        next.HtmlOl = before.HtmlOl;
        next.HtmlSince = before.HtmlSince;
        next.HtmlStart = before.HtmlStart;
        return next;
    }
    static int HtmlAlignTag(InlineHtml.Tag tag, string text) {
        if (tag.Name == "center") return 1;
        string align = InlineHtml.Attribute(text, tag, "align");
        if (String.Equals(align, "center", StringComparison.OrdinalIgnoreCase)) return 1;
        if (String.Equals(align, "right", StringComparison.OrdinalIgnoreCase)) return 2;
        return 0;
    }
    static int HtmlAlignOf(BlockState state) {
        for (int i = state.HtmlDepth - 1; i >= 0; i--) {
            int kind = state.HtmlKindAt(i);
            if (kind == HtmlDivCenter || kind == HtmlPCenter || kind == HtmlCenter) return 1;
            if (kind == HtmlDivRight || kind == HtmlPRight) return 2;
        }
        return 0;
    }
    static void FillHtmlBars(BlockState state, LineInfo info) {
        for (int i = 0; i < state.HtmlDepth; i++) {
            int kind = state.HtmlKindAt(i);
            if (kind == HtmlQuoteTag) info.PushHtmlBar(false);
            else if (kind == HtmlDetails) info.PushHtmlBar(true);
        }
    }
    static bool HtmlHas(BlockState state, int wanted) {
        for (int i = 0; i < state.HtmlDepth; i++) if (state.HtmlKindAt(i) == wanted) return true;
        return false;
    }
    static int HtmlListOf(BlockState state, out long number) {
        number = 1;
        for (int i = state.HtmlDepth - 1; i >= 0; i--) {
            int kind = state.HtmlKindAt(i);
            if (kind == HtmlUl) return 1;
            if (kind == HtmlOl) {
                HtmlOlState cur = state.HtmlOl;
                while (cur != null && cur.Level > i) cur = cur.Parent;
                number = cur != null && cur.Level == i ? cur.Number : 1;
                return 2;
            }
        }
        return 0;
    }

    internal sealed class BlockCache : ILineTracker, IDisposable {
        readonly TextDocument document;
        internal readonly FrontMatterCache FrontMatter;
        readonly CompressingTreeList<BlockState> states = new CompressingTreeList<BlockState>(delegate(BlockState a, BlockState b) { return a.Equals(b); });
        readonly CompressingTreeList<bool> valid = new CompressingTreeList<bool>(delegate(bool a, bool b) { return a == b; });
        readonly WeakLineTracker tracker;
        ITextSourceVersion version;
        int firstInvalid;
        internal bool SawHtmlTableOpener;
        internal bool SawReversedList;
        ITextSourceVersion tableExtentVersion;
        DocumentLine tableExtentStart;
        int tableExtentLast;
        int tableExtentLimit;
        bool tableExtentUnknown;
        ITextSourceVersion fenceCloserVersion;
        DocumentLine fenceCloserOpener;
        char fenceCloserChar;
        int fenceCloserLength;
        DocumentLine fenceScannedLine;
        DocumentLine fenceCloserResult;
        bool fenceScanComplete;

        internal BlockCache(TextDocument document) {
            this.document = document;
            FrontMatter = new FrontMatterCache(document);
            Reset();
            tracker = WeakLineTracker.Register(document, this);
        }
        internal bool IsCurrentFor(TextDocument doc) {
            return doc != null && Object.ReferenceEquals(document, doc) &&
                version != null && Object.ReferenceEquals(version, doc.Version) &&
                valid.Count == doc.LineCount + 1;
        }
        internal bool TryGetTableEnd(DocumentLine tableStart, int maxScanLines, out int lastLine, out bool unknown) {
            lastLine = 0;
            unknown = true;
            if (document == null || tableStart == null || tableStart.IsDeleted || !IsCurrentFor(document)) return false;
            int start = tableStart.LineNumber;
            if (start < 1 || start > document.LineCount || document.GetLineByNumber(start) != tableStart) return false;
            int limit = maxScanLines > 0 ? maxScanLines : MarkdownLivePreview.CommandBlockScanLimit;
            if (tableExtentStart == tableStart && tableExtentVersion != null &&
                (tableExtentUnknown ? limit <= tableExtentLimit && ResolvedThrough == tableExtentLast
                    : ResolvedThrough >= Math.Min(document.LineCount, tableExtentLast + 1))) {
                lastLine = tableExtentLast;
                unknown = tableExtentUnknown;
                return true;
            }
            int remaining = limit;
            if (!EnsureWithinBudget(start, ref remaining)) return true;
            if (states[start].TableStart != tableStart) return false;
            int last = start;
            for (;;) {
                int known = ResolvedThrough;
                if (states[known].TableStart != tableStart) {
                    while (known - last > 1) {
                        int mid = last + (known - last) / 2;
                        if (states[mid].TableStart == tableStart) last = mid;
                        else known = mid;
                    }
                    unknown = false;
                    break;
                }
                last = known;
                if (last == document.LineCount) { unknown = false; break; }
                if (!EnsureWithinBudget(last + 1, ref remaining)) break;
            }
            tableExtentVersion = version;
            tableExtentStart = tableStart;
            tableExtentLast = lastLine = last;
            tableExtentLimit = limit;
            tableExtentUnknown = unknown;
            return true;
        }
        internal bool TryGetFenceCloser(DocumentLine opener, char fence, int length, int scanLimit, out DocumentLine closer) {
            closer = null;
            if (document == null || opener == null || opener.IsDeleted || fence == '\0' || length < 3 || !IsCurrentFor(document)) return false;
            int start = opener.LineNumber;
            if (start < 1 || start > document.LineCount || document.GetLineByNumber(start) != opener) return false;
            int limit = start + Math.Min(Math.Max(0, scanLimit), document.LineCount - start);
            int through = start, known = ResolvedThrough;
            if (Object.ReferenceEquals(fenceCloserVersion, version) && fenceCloserOpener == opener &&
                fenceCloserChar == fence && fenceCloserLength == length && !fenceScannedLine.IsDeleted &&
                (fenceCloserResult == null || !fenceCloserResult.IsDeleted)) {
                if (fenceScanComplete) { closer = fenceCloserResult; return true; }
                through = fenceScannedLine.LineNumber;
                if (through >= limit && through >= known) return false;
            }
            char openFence = fence;
            int openLength = length;
            if (known > through && states[start].FenceStart == opener && states[start].Fence == fence && states[start].FenceLength == length) {
                // A resolved fence keeps the same opener up to, but not including, its closer.
                if (states[known].FenceStart == opener) through = known;
                else {
                    while (known - through > 1) {
                        int mid = through + (known - through) / 2;
                        if (states[mid].FenceStart == opener) through = mid;
                        else known = mid;
                    }
                    closer = document.GetLineByNumber(known);
                }
            }
            DocumentLine scanned = closer ?? document.GetLineByNumber(through);
            while (closer == null && through < limit) {
                scanned = scanned.NextLine;
                through++;
                bool closes;
                StepFence(document, scanned, ref openFence, ref openLength, out closes);
                if (closes) closer = scanned;
            }
            fenceCloserVersion = version;
            fenceCloserOpener = opener;
            fenceCloserChar = fence;
            fenceCloserLength = length;
            fenceScannedLine = scanned;
            fenceCloserResult = closer;
            fenceScanComplete = closer != null || through == document.LineCount;
            return fenceScanComplete;
        }
        internal void StampVersion(ITextSourceVersion current) {
            if (fenceCloserVersion != null) fenceCloserVersion = current;
            version = current;
        }
        void ClearTableExtent() {
            tableExtentVersion = null;
            tableExtentStart = null;
        }
        void Reset() {
            FrontMatter.Reset();
            SawHtmlTableOpener = false;
            SawReversedList = false;
            ClearTableExtent();
            fenceCloserVersion = null;
            fenceCloserOpener = null;
            fenceScannedLine = null;
            fenceCloserResult = null;
            states.Clear();
            states.InsertRange(0, document.LineCount + 1, new BlockState());
            valid.Clear();
            valid.Add(true);
            valid.InsertRange(1, document.LineCount, false);
            firstInvalid = 1;
            version = document.Version;
        }
        internal void Invalidate(int number) {
            if (fenceCloserVersion != null && (fenceCloserOpener.IsDeleted || fenceScannedLine.IsDeleted ||
                number >= fenceCloserOpener.LineNumber && number <= fenceScannedLine.LineNumber))
                fenceCloserVersion = null;
            InvalidateState(number);
        }
        internal void InvalidateState(int number) {
            number = Math.Max(1, number);
            if (number >= valid.Count) return;
            valid[number] = false;
            firstInvalid = Math.Min(firstInvalid, number);
            if (SawReversedList && number > 1 && number - 1 < states.Count) {
                BlockState before = states[number - 1];
                int origin = before.HtmlOriginLine();
                if (before.HtmlDepth > 0 && origin > 0 && origin < number) {
                    int start = Math.Max(origin, number - HtmlLineLimit);
                    for (int line = start; line < number; line++) valid[line] = false;
                    firstInvalid = Math.Min(firstInvalid, start);
                }
            }
        }
        internal BlockState Before(int number) {
            TryEnsure(number - 1, int.MaxValue);
            return states[number - 1];
        }
        internal BlockState After(int number) {
            if (number <= 0 || number >= valid.Count) return new BlockState();
            TryEnsure(number, int.MaxValue);
            return states[number];
        }
        internal int ResolvedThrough { get { return Math.Min(valid.Count, firstInvalid) - 1; } }
        internal bool IsKnown(int number) { return number > 0 && number <= ResolvedThrough; }
        internal bool HasResolvedBefore(int number) { return firstInvalid >= number; }
        internal DocumentLine KnownTableStart(int number) {
            return IsKnown(number) ? states[number].TableStart : null;
        }
        internal bool TryEnsure(int target, int maxSteps) {
            return EnsureWithinBudget(target, ref maxSteps);
        }
        bool EnsureWithinBudget(int target, ref int remaining) {
            if (target >= valid.Count) return false;
            while (firstInvalid <= target) {
                if (remaining <= 0) return false;
                remaining--;
                int number = firstInvalid;
                DocumentLine line = document.GetLineByNumber(number);
                BlockState old = states[number];
                #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
                BlockState next = Scan(line, states[number - 1]);
                if (tableExtentStart != null && number <= tableExtentLast + 1 && old.TableStart != next.TableStart)
                    ClearTableExtent();
                states[number] = next;
                valid[number] = true;
                if (!old.Equals(next) && number + 1 < valid.Count) valid[number + 1] = false;
                if (number + 1 >= valid.Count) firstInvalid = int.MaxValue;
                else if (!valid[number + 1]) firstInvalid = number + 1;
                else {
                    int invalid = valid.IndexOf(false);
                    firstInvalid = invalid < 0 ? int.MaxValue : invalid;
                }
#if PROBES
                DiagBlockScans++; DiagBlockTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            }
            return true;
        }
        BlockState Scan(DocumentLine line, BlockState before) {
            bool sawHtmlTable;
            string unusedText;
            BlockState next = StepBlock(document, line, before, FrontMatter.EndLine, out sawHtmlTable, out unusedText);
            if (sawHtmlTable) SawHtmlTableOpener = true;
            if (!SawReversedList && unusedText != null && unusedText.IndexOf("reversed", StringComparison.OrdinalIgnoreCase) >= 0) SawReversedList = true;
            return next;
        }
        public void BeforeRemoveLine(DocumentLine line) {
            int number = line.LineNumber;
            ClearTableExtent();
            states.RemoveAt(number);
            valid.RemoveAt(number);
            firstInvalid = Math.Min(firstInvalid, number);
            Invalidate(number - 1);
            Invalidate(number);
        }
        public void SetLineLength(DocumentLine line, int newTotalLength) {
            InvalidateState(line.LineNumber - 1);
            Invalidate(line.LineNumber);
        }
        public void LineInserted(DocumentLine insertionPos, DocumentLine newLine) {
            int number = newLine.LineNumber;
            ClearTableExtent();
            states.Insert(number, new BlockState());
            valid.Insert(number, false);
            Invalidate(number - 1);
            Invalidate(number);
            Invalidate(number + 1);
        }
        // AvalonEdit can detach DocumentLine instances without setting IsDeleted during a line-tree rebuild.
        internal event Action Rebuilt;
        public void RebuildDocument() { Reset(); if (Rebuilt != null) Rebuilt(); }
        public void ChangeComplete(DocumentChangeEventArgs e) { }
        public void Dispose() { tracker.Deregister(); }
    }

    static string ShortText(TextDocument document, DocumentLine line) {
        int offset = line.Offset;
        int length = Math.Min(line.Length, ParseLimit);
        if (offset < 0) { offset = 0; length = 0; }
        else if (offset > document.TextLength) { offset = document.TextLength; length = 0; }
        if (length > document.TextLength - offset) length = document.TextLength - offset;
        return document.GetText(offset, length);
    }

    internal static bool IsFrontMatterOpener(string text) {
        if (text == null || text.Length < 3) return false;
        if (text[0] != '-' || text[1] != '-' || text[2] != '-') return false;
        return text.Length == 3 || text[3] == '\r' || text[3] == '\n';
    }
    static bool IsFrontMatterOpener(ITextSource source) {
        if (source == null || source.TextLength < 3) return false;
        if (source.GetCharAt(0) != '-' || source.GetCharAt(1) != '-' || source.GetCharAt(2) != '-') return false;
        if (source.TextLength == 3) return true;
        char next = source.GetCharAt(3);
        return next == '\r' || next == '\n';
    }
    internal static int FrontMatterEnd(ITextSource source) {
        int endLine;
        ScanFrontMatter(source, out endLine);
        return endLine;
    }
    internal static int FrontMatterOffset(ITextSource source) {
        int endLine;
        return ScanFrontMatter(source, out endLine);
    }
    sealed class FrontMatterMemo {
        internal WeakReference<string> Text; internal int End, Offset;
    }
    static volatile FrontMatterMemo frontMatterMemo;
    static FrontMatterMemo FrontMatterMemoFor(string text) {
        FrontMatterMemo memo = frontMatterMemo;
        string cached;
        if (memo != null && memo.Text.TryGetTarget(out cached) && Object.ReferenceEquals(text, cached)) return memo;
        int endLine;
        int offset = ScanFrontMatter(new StringTextSource(text), out endLine);
        memo = new FrontMatterMemo { Text = new WeakReference<string>(text), End = endLine, Offset = offset };
        frontMatterMemo = memo;
        return memo;
    }
    internal static int FrontMatterEnd(string text) {
        if (!IsFrontMatterOpener(text)) return 0;
        return FrontMatterMemoFor(text).End;
    }
    internal static int FrontMatterOffset(string text) {
        if (!IsFrontMatterOpener(text)) return 0;
        return FrontMatterMemoFor(text).Offset;
    }
    internal static int FrontMatterEnd(string[] lines) {
        if (lines == null || lines.Length < 2 || !String.Equals(lines[0], "---", StringComparison.Ordinal)) return 0;
        int last = Math.Min(lines.Length, 200);
        for (int i = 1; i < last; i++) if (String.Equals(lines[i], "---", StringComparison.Ordinal) || String.Equals(lines[i], "...", StringComparison.Ordinal)) return i + 1;
        return 0;
    }
    internal static bool TryFrontMatterRange(string text, out int endLine, out int endOffset) {
        endLine = endOffset = 0;
        if (!IsFrontMatterOpener(text)) return false;
        FrontMatterMemo memo = FrontMatterMemoFor(text);
        endLine = memo.End;
        endOffset = memo.Offset;
        return endLine > 0;
    }
    static int ScanFrontMatter(ITextSource source, out int endLine) {
        endLine = 0;
        if (!IsFrontMatterOpener(source)) return 0;
        TextDocument document = source as TextDocument;
        int length = source.TextLength;
        int p = 3, line = 1;
        while (line < 200) {
            if (p >= length) return 0;
            char newline = source.GetCharAt(p);
            if (newline == '\r') { p++; if (p < length && source.GetCharAt(p) == '\n') p++; }
            else if (newline == '\n') p++;
            else return 0;
            if (p >= length) return 0;
            line++;
            if (document != null) {
                DocumentLine row = document.GetLineByNumber(line);
                if (row.Length != 3) { p = row.EndOffset; continue; }
            }
            int count = 0;
            bool dashes = true, dots = true;
            while (p < length) {
                char c = source.GetCharAt(p);
                if (c == '\r' || c == '\n') break;
                count++;
                if (count > 3) { dashes = false; dots = false; }
                else { if (c != '-') dashes = false; if (c != '.') dots = false; }
                p++;
            }
            if (count == 3 && (dashes || dots)) {
                if (p < length) {
                    if (source.GetCharAt(p) == '\r') { p++; if (p < length && source.GetCharAt(p) == '\n') p++; }
                    else p++;
                }
                endLine = line;
                return p;
            }
        }
        return 0;
    }

    static int MathOpen(TextDocument document, DocumentLine line, BlockState before) {
        return MathOpenAt(new DocumentLineSource(document, line), before);
    }
    static string MathBlockSource(TextDocument document, DocumentLine opener, int count) {
        var source = new StringBuilder();
        DocumentLine at = opener.NextLine;
        for (int i = 1; i < count && at != null; i++, at = at.NextLine) {
            string value = ShortText(document, at).Trim();
            if (source.Length > 0) source.Append(' ');
            source.Append(value);
        }
        return source.ToString();
    }
    static void ReadFence(TextDocument document, DocumentLine line, out char fence, out int length, out bool tailBlank) {
        ReadFenceAt(new DocumentLineSource(document, line), 0, out fence, out length, out tailBlank);
    }

    static bool NextIsDelimiter(TextDocument document, DocumentLine line) {
        return NextIsDelimiterAt(new DocumentLineSource(document, line));
    }

    internal enum TableAlignment { Default, Left, Center, Right }
    static bool IsDelimiter(string text, List<TableAlignment> alignments = null) {
        bool seenPipe = false;
        int p = 0, length = text.Length;
        while (p < length && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p < length && text[p] == '|') { seenPipe = true; p++; }
        int cells = 0;
        while (true) {
            while (p < length && (text[p] == ' ' || text[p] == '\t')) p++;
            if (p >= length) break;
            bool left = text[p] == ':';
            if (left) p++;
            int dashes = 0;
            while (p < length && text[p] == '-') { dashes++; p++; }
            if (dashes == 0) return false;
            bool right = p < length && text[p] == ':';
            if (right) p++;
            if (alignments != null) alignments.Add(right ? left ? TableAlignment.Center : TableAlignment.Right : left ? TableAlignment.Left : TableAlignment.Default);
            while (p < length && (text[p] == ' ' || text[p] == '\t')) p++;
            cells++;
            if (p >= length) break;
            if (text[p] != '|') return false;
            seenPipe = true;
            p++;
            if (p >= length) break;
        }
        return seenPipe && cells > 0;
    }

    internal static bool HasTablePipe(string text) { return TablePipes(text, null); }
    static bool TablePipes(string text, List<int> pipes, List<int> escapedPipes = null) {
        bool found = false;
        for (int p = 0; p < text.Length; p++) {
            if (text[p] == '\\') {
                if (escapedPipes != null && p + 1 < text.Length && text[p + 1] == '|') escapedPipes.Add(p + 1);
                p++; continue;
            }
            if (text[p] == '|') {
                if (pipes == null) return true;
                pipes.Add(p);
                found = true;
            }
        }
        return found;
    }
    internal static bool IsInCodeSpan(string text, int index) {
        if (text == null || index < 0 || index >= text.Length || text.IndexOf('`') < 0) return false;
        return ParseInlineCore(null, text, 0, false, null, null, 0, false, false, index);
    }
    internal static bool IsOnlySpaceBeforePipeAfterOddBackslash(string text, int cellEnd, int relative, int innerEnd) {
        if (text == null || relative != innerEnd || relative - 1 != cellEnd || innerEnd < 0 || innerEnd >= text.Length) return false;
        if (text[innerEnd] != '|') return false;
        int count = 0;
        for (int p = cellEnd - 1; p >= 0 && text[p] == '\\'; p--) count++;
        return (count & 1) == 1;
    }
    internal static List<Cell> SplitCells(string text) { return SplitCells(text, new List<int>(), null); }
    internal static List<Cell> SplitCells(string text, List<int> pipes, List<int> escapedPipes) {
        if (pipes == null) pipes = new List<int>();
        else pipes.Clear();
        if (escapedPipes != null) escapedPipes.Clear();
        var cells = new List<Cell>();
        if (text == null) return cells;
        TablePipes(text, pipes, escapedPipes);
        int start = 0;
        for (int i = 0; i <= pipes.Count; i++) {
            int end = i < pipes.Count ? pipes[i] : text.Length;
            int a = start, b = end;
            while (a < b && (text[a] == ' ' || text[a] == '\t')) a++;
            while (b > a && (text[b - 1] == ' ' || text[b - 1] == '\t')) b--;
            if (a != b || (i > 0 && i < pipes.Count)) cells.Add(new Cell { Start=a, End=b, InnerStart=start, InnerEnd=end });
            start = end + 1;
        }
        return cells;
    }
    internal static void CellBounds(List<Cell> cells, int index, out int innerStart, out int innerEnd) {
        Cell cell = cells[index];
        if (cell.InnerEnd >= cell.End && cell.InnerStart <= cell.Start) {
            innerStart = cell.InnerStart;
            innerEnd = cell.InnerEnd;
        } else {
            innerStart = cell.Start;
            innerEnd = cell.End;
        }
    }
    internal static int OwningCellAt(List<Cell> cells, int relative) {
        if (cells == null || cells.Count == 0) return -1;
        for (int c = 0; c < cells.Count; c++) {
            int innerStart, innerEnd;
            CellBounds(cells, c, out innerStart, out innerEnd);
            if (relative < innerStart) return -1;
            if (relative <= innerEnd) return c;
        }
        return -1;
    }
    internal static int CellCaretStart(Cell cell) {
        if (cell.Start < cell.End) return cell.Start;
        int innerStart = cell.InnerEnd >= cell.End && cell.InnerStart <= cell.Start ? cell.InnerStart : cell.Start;
        return cell.End - innerStart >= 2 ? cell.End - 1 : cell.End;
    }
    internal static int CellEdge(Cell cell, bool start) {
        if (cell.Start == cell.End) return CellCaretStart(cell);
        return start ? cell.Start : cell.End;
    }
    static bool HasCellPipe(string text, int from, int to) {
        for (int i = from; i < to && i < text.Length; i++) {
            if (text[i] == '\\') { i++; continue; }
            if (text[i] == '|') return true;
        }
        return false;
    }
    static void AddTableStops(LineInfo info) {
        if (info.Cells.Count == 0) { info.Hide(0, info.Text.Length); return; }
        var stops = new List<Replacement>();
        Cell first = info.Cells[0];
        if (first.Start > 0) stops.Add(new Replacement { Start=0, Length=first.Start, Kind=ReplacementKind.Hidden });
        for (int c = 1; c < info.Cells.Count; c++) {
            int start = info.Cells[c - 1].End;
            stops.Add(new Replacement { Start=start, Length=info.Cells[c].Start - start, Kind=ReplacementKind.Column, Column=c });
        }
        int end = info.Cells[info.Cells.Count - 1].End;
        if (end < info.Text.Length) stops.Add(new Replacement { Start=end, Length=info.Text.Length - end, Kind=ReplacementKind.Hidden });
        SortReplacements(info);
        var filtered = new List<Replacement>(info.Replacements.Count + stops.Count);
        int s = 0;
        for (int i = 0; i < info.Replacements.Count; i++) {
            Replacement old = info.Replacements[i];
            int oldEnd = old.Start + old.Length;
            while (s < stops.Count && (stops[s].Length > 0 ? stops[s].Start + stops[s].Length <= old.Start : stops[s].Start < old.Start)) s++;
            bool overlaps = s < stops.Count && old.Start < stops[s].Start + stops[s].Length && stops[s].Start < oldEnd;
            if (!overlaps) filtered.Add(old);
        }
        filtered.AddRange(stops);
        info.Replacements.Clear();
        info.Replacements.AddRange(filtered);
    }

    [Flags]
    internal enum Style { None=0, Bold=1, Italic=2, Strike=4, Code=8, Link=16, Superscript=32, Muted=64, Small=128, SemiBold=256, Highlight=512, Subscript=1024, Underline=2048, Keyboard=4096, Dotted=8192, HtmlSmall=16384, HtmlSup=32768, HtmlSub=65536 }
    internal struct StyledPart {
        internal int Start, Length;
        internal Style Style;
        internal Brush Color;
        internal double Size;
        internal double SizeEm;
    }
    internal enum ReplacementKind { Hidden, Spacer, Bullet, Number, Task, Column, Image, Glyph, LineBreak, Math, Alert, Toc, Backref }
    internal struct Replacement {
        internal int Start, Length, Level, Column;
        internal double Width, ImageWidth, ImageHeight;
        internal string Label, Source;
        internal ReplacementKind Kind;
        internal bool Prefix;
        internal bool Scaled;
        internal bool Mark;
        internal bool Emoji;
        internal double PadEm;
    }
    internal struct Cell {
        internal int Start, End, InnerStart, InnerEnd;
    }
    internal sealed class LinkPart {
        internal int Start, Length;
        internal string Url;
    }
    internal sealed class TocEntry {
        internal string Title;
        internal int Level;
        internal int Offset;
    }
    internal sealed class TocData {
        internal readonly TocEntry[] Entries;
        internal readonly ITextSourceVersion Version;
        internal readonly TextDocument Document;
        internal TocData(TocEntry[] entries,ITextSourceVersion version,TextDocument document) {
            Entries=entries;Version=version;Document=document;
        }
    }
    internal sealed class HintPart {
        internal int Start, Length;
        internal string Text;
    }
    internal sealed class LineInfo {
        internal bool StateKnown = true;
        internal List<HintPart> Hints;
        internal string Text;
        internal int Heading, QuoteLevels, ListLevel;
        internal bool Setext;
        internal bool SetextCandidate;
        internal int SetextUnderline;
        internal bool RefDefinition;
        internal bool Toc;
        internal DocumentLine TableStart;
        internal double TableIndent;
        internal List<Cell> Cells;
        internal HashSet<string> ReferenceIds;
        internal List<LinkPart> Links;
        internal RowLayout Row;
        internal ListState List;
        internal BlockState Before;
        internal int ListStart, ListEnd, ListBody;
        internal ListState ItemList;
        internal int LeadEnd;
        internal int TabIndentEnd;
        internal bool Quote, Code, FenceLine, Rule, Table, Header, Delimiter;
        internal bool FrontMatter, FrontMatterFence;
        internal int FrontGen;
        internal bool HtmlTagLine, HtmlInPre;
        internal int SummaryStart = -1;
        internal DetailsFold.Block Details;
        internal int HtmlAlign, HtmlQuote, HtmlDetailDepth, HtmlBarMask, HtmlBarCount, HtmlListKind;
        internal long HtmlListNumber;
        internal double HtmlIndentEm;
        internal void PushHtmlBar(bool details) {
            if (details) { HtmlDetailDepth++; HtmlBarMask |= 1 << HtmlBarCount; }
            else HtmlQuote++;
            HtmlBarCount++;
            HtmlIndentEm = 0.9 * HtmlBarCount;
        }
        internal int MathCount, MathRemaining;
        internal string MathLatex;
        internal DocumentLine MathOpener;
        internal bool MathOne;
        internal bool Mermaid;
        internal bool HtmlTable;
        internal bool MathInline;
        internal string MathTouchKey;
        internal string ImeText, ImeKey;
        internal byte[] ImeAttrs;
        internal int ImeCell = -1, ImeAt, ImeLead, LeadCell = -1;
        internal bool LazyQuote;
        internal int LazyLevels;
        internal AlertKind Alert;
        internal int AlertLevel;
        internal bool AlertHead;
        internal readonly List<StyledPart> Styles = new List<StyledPart>();
        internal readonly List<Replacement> Replacements = new List<Replacement>();
        internal void Hide(int start, int length) {
            if (length > 0) Replacements.Add(new Replacement { Start=start, Length=length, Kind=ReplacementKind.Hidden });
        }
        internal void HidePad(int start, int length, double padEm) {
            if (length > 0) Replacements.Add(new Replacement { Start=start, Length=length, Kind=ReplacementKind.Hidden, PadEm=padEm });
        }
        internal void HidePrefix(int start, int length) {
            if (length > 0) Replacements.Add(new Replacement { Start=start, Length=length, Kind=ReplacementKind.Hidden, Prefix=true });
        }
        internal void HideHeadingPrefix(int start, int length) {
            if (length > 0) Replacements.Add(new Replacement { Start=start, Length=length, Kind=ReplacementKind.Hidden, Prefix=true, Mark=true });
        }
        internal void AddStyle(int start, int length, Style style, Brush color) {
            AddStyle(start, length, style, color, 0);
        }
        internal void AddStyle(int start, int length, Style style, Brush color, double size) {
            AddStyle(start, length, style, color, size, 0);
        }
        internal void AddStyle(int start, int length, Style style, Brush color, double size, double sizeEm) {
            if (length > 0 && Styles.Count < MaxSpans) Styles.Add(new StyledPart { Start=start, Length=length, Style=style, Color=color, Size=size, SizeEm=sizeEm });
        }
    }

    internal sealed class Palette {
        internal readonly Brush Background, Foreground, Muted, Link, Code, Rule, InlineCode, Highlight, TableHead, TableCell, QuoteText, QuoteBar;
        internal readonly Brush[] Alert = new Brush[6];
        internal Palette(bool dark, Color? textColor) {
            for (int kind = 1; kind <= 5; kind++) Alert[kind] = BrushOf(AlertArt.Hex((AlertKind)kind, dark));
            Alert[0] = BrushOf(dark ? "#98A2B5" : "#BAC1CA");
            Background = BrushOf(dark ? "#202124" : "#FFFFFF");
            Foreground = textColor.HasValue ? MainWindow.FrozenBrush(textColor.Value) : BrushOf(dark ? "#FFFFFF" : "#202124");
            Muted = BrushOf(dark ? "#ADB4BE" : "#687078");
            Link = BrushOf(dark ? "#8AB4F8" : "#1558B0");
            Code = BrushOf(dark ? "#3D434E" : "#F0F2F5");
            InlineCode = BrushOf(dark ? "#495363" : "#E1E6EE");
            Highlight = BrushOf(dark ? "#6B5A1A" : "#FFF1A8");
            QuoteText = BrushOf(dark ? "#DCE0E6" : "#687078");
            QuoteBar = BrushOf(dark ? "#98A2B5" : "#BAC1CA");
            TableHead = BrushOf(dark ? "#444D5C" : "#E1E7EE");
            TableCell = null;
            Rule = BrushOf(dark ? "#7D8796" : "#BAC1CA");
        }
    }
    static Brush BrushOf(string text) {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromInvariantString(text);
        brush.Freeze();
        return brush;
    }

    internal static BitmapSource DecodeImageStreamWithExif(Stream stream, int maxPixelWidth) {
        return DecodeImage(stream, maxPixelWidth, 0);
    }
    internal static BitmapSource DecodeImageFileWithExif(string path, int maxPixelWidth) {
        int orientation = 1;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count > 0) orientation = ExifOrientation(decoder.Frames[0]);
            if (orientation != 1) {
                stream.Position = 0;
                return DecodeImage(stream, maxPixelWidth, 0);
            }
        }
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.UriSource = new Uri(Path.GetFullPath(path));
        if (maxPixelWidth > 0) bitmap.DecodePixelWidth = maxPixelWidth;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
    static BitmapSource DecodeImage(Stream stream, int maxPixelWidth, long maxPixels) {
        bool seekable = stream.CanSeek;
        long origin = seekable ? stream.Position : 0;
        BitmapDecoder decoder = seekable
            ? BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None)
            : BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) return null;
        BitmapFrame frame = decoder.Frames[0];
        BitmapSource source;
        bool transformed = false;
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if (width <= 0 || height <= 0) return null;
        int orientation = ExifOrientation(frame);
        bool swapped = orientation >= 5;
        double visibleWidth = swapped ? height : width, visibleHeight = swapped ? width : height;
        double scale = 1;
        if (maxPixelWidth > 0) scale = Math.Min(scale, maxPixelWidth / visibleWidth);
        if (maxPixels > 0) scale = Math.Min(scale, Math.Sqrt(maxPixels / (visibleWidth * visibleHeight)));
        if (seekable) {
            stream.Position = origin;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            bitmap.StreamSource = stream;
            if (scale < 1) {
                if (width >= height) bitmap.DecodePixelWidth = Math.Max(1, (int)Math.Floor(width * scale));
                else bitmap.DecodePixelHeight = Math.Max(1, (int)Math.Floor(height * scale));
            }
            bitmap.EndInit();
            bitmap.Freeze();
            source = bitmap;
            long decoded = (long)source.PixelWidth * source.PixelHeight;
            if (maxPixels > 0 && decoded > maxPixels) {
                double extra = Math.Sqrt(maxPixels / (double)decoded);
                source = TransformImage(source, new ScaleTransform(extra, extra));
                transformed = true;
            }
        } else {
            source = frame;
            if (scale < 1) { source = TransformImage(source, new ScaleTransform(scale, scale)); transformed = true; }
        }
        if (orientation >= 2 && orientation <= 8) transformed = true;
        switch (orientation) {
            case 2: source = TransformImage(source, new ScaleTransform(-1, 1)); break;
            case 3: source = TransformImage(source, new RotateTransform(180)); break;
            case 4: source = TransformImage(source, new ScaleTransform(1, -1)); break;
            case 5: source = TransformImage(TransformImage(source, new RotateTransform(90)), new ScaleTransform(-1, 1)); break;
            case 6: source = TransformImage(source, new RotateTransform(90)); break;
            case 7: source = TransformImage(TransformImage(source, new RotateTransform(270)), new ScaleTransform(-1, 1)); break;
            case 8: source = TransformImage(source, new RotateTransform(270)); break;
        }
        if (transformed) source = MaterializeBitmap(source);
        if (!source.IsFrozen) source.Freeze();
        return source;
    }
    static BitmapSource MaterializeBitmap(BitmapSource source) {
        int w = source.PixelWidth, h = source.PixelHeight;
        if (w <= 0 || h <= 0) return source;
        long stride = ((long)w * source.Format.BitsPerPixel + 7) / 8;
        long total = stride * h;
        if (stride <= 0 || stride > Int32.MaxValue || total <= 0 || total > Int32.MaxValue) return source;
        var pixels = new byte[total];
        source.CopyPixels(pixels, (int)stride, 0);
        BitmapSource result = BitmapSource.Create(w, h, source.DpiX, source.DpiY, source.Format, source.Palette, pixels, (int)stride);
        result.Freeze();
        return result;
    }
    static BitmapSource TransformImage(BitmapSource source, Transform transform) {
        var result = new TransformedBitmap(source, transform);
        result.Freeze();
        return result;
    }
    static int ExifOrientation(BitmapFrame frame) {
        try {
            var metadata = frame.Metadata as BitmapMetadata;
            if (metadata != null && metadata.ContainsQuery("/app1/ifd/{ushort=274}")) {
                int value = Convert.ToInt32(metadata.GetQuery("/app1/ifd/{ushort=274}"), CultureInfo.InvariantCulture);
                if (value >= 2 && value <= 8) return value;
            }
        } catch (Exception) { }
        return 1;
    }

    internal static bool FenceBodyEmpty(TextDocument document, int start, int end) {
        if (document == null || start < 0 || end <= start || end > document.TextLength) return true;
        for (int at = start; at < end; at++) {
            char c = document.GetCharAt(at);
            if (c != '\r' && c != '\n') return false;
        }
        return true;
    }
    internal static string FenceBodyText(TextDocument document, int start, int end) {
        if (FenceBodyEmpty(document, start, end)) return null;
        DocumentLine line = document.GetLineByOffset(start);
        DocumentLine opener = line.PreviousLine;
        int indent = 0;
        if (opener != null) while (indent < 3 && indent < opener.Length && document.GetCharAt(opener.Offset + indent) == ' ') indent++;
        var text = new StringBuilder(end - start);
        for (; line != null && line.Offset <= end; line = line.NextLine) {
            int from = line.Offset, to = Math.Min(line.EndOffset, end);
            int strip = 0;
            while (strip < indent && from + strip < to && document.GetCharAt(from + strip) == ' ') strip++;
            text.Append(document.GetText(from + strip, to - from - strip));
            if (line.EndOffset >= end) break;
            text.Append(document.GetText(line.EndOffset, line.DelimiterLength));
        }
        return text.ToString();
    }

    internal sealed class ImageEntry {
        internal Uri Uri;
        internal BitmapSource Bitmap;
        internal bool Loading=true, Started, Deferred;
        internal long Pixels, Length;
        internal DateTime Written;
        internal int Checked;
    }
    internal sealed class ImageCache : IDisposable {
        const long PixelBudget = 40000000;
        const int MaxConcurrentDownloads = 4;
        sealed class DownloadGate {
            internal readonly object Sync = new object();
            internal readonly List<System.Net.HttpWebRequest> Requests = new List<System.Net.HttpWebRequest>();
            internal volatile bool Disposed;
        }
        readonly DownloadGate downloadGate = new DownloadGate();
        readonly Session session;
        readonly Dictionary<string, LinkedListNode<ImageEntry>> entries = new Dictionary<string, LinkedListNode<ImageEntry>>(StringComparer.Ordinal);
        readonly LinkedList<ImageEntry> lru = new LinkedList<ImageEntry>();
        readonly HashSet<string> building = new HashSet<string>(StringComparer.Ordinal);
        DispatcherOperation redraw;
        long pixels;
        int files, downloads;
        bool disposed, retry, deferRetry;
        internal ImageCache(Session session) { this.session = session; }
        Uri Resolve(string source) {
            return MarkdownCommands.ResolveImageUri(source, session.Options.BaseDirectory);
        }
        internal UIElement Object(string source, string alt) {
            ImageEntry entry = Touch(source);
            double width, height;
            BitmapSource bitmap = Pixels(entry, out width, out height);
            if (bitmap != null) {
                return new Image {
                    Source=bitmap, Width=width, Height=height,
                    Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly,
                    ToolTip=alt, Focusable=false
                };
            }
            string label = "[이미지: ";
            Func<string, string> translate = session.Options.Translate;
            if (translate != null) label = translate(label);
            return new TextBlock {
                Text=label + (alt ?? "") + "]", Foreground=session.Colors.Muted,
                FontFamily=session.Editor.FontFamily, FontSize=session.Options.FontSize,
                Focusable=false
            };
        }
        internal BitmapSource CellBitmap(string source, out double width, out double height) {
            return Pixels(Touch(source), out width, out height);
        }
        ImageEntry Touch(string source) {
            Uri uri = Resolve(source);
            ImageEntry entry = null;
            LinkedListNode<ImageEntry> node;
            if (!disposed && uri != null) {
                if (entries.TryGetValue(uri.AbsoluteUri, out node)) {
                    entry = node.Value;
                    lru.Remove(node);
                    lru.AddFirst(node);
                    if (uri.IsFile && !entry.Loading && unchecked(Environment.TickCount - entry.Checked) >= 1000 && Restamp(entry)) Reload(entry);
                    else if (entry.Deferred) deferRetry = true;
                } else {
                    while (entries.Count >= 48 && Evict(null)) { }
                    if (entries.Count < 48) {
                        entry = new ImageEntry { Uri=uri };
                        entries.Add(uri.AbsoluteUri, lru.AddFirst(entry));
                        if (uri.IsFile) { Restamp(entry); StartFiles(); }
                        else StartDownloads();
                    } else retry = true;
                }
            }
            if (entry != null) building.Add(entry.Uri.AbsoluteUri);
            return entry;
        }
        static bool Restamp(ImageEntry entry) {
            long length = -1;
            DateTime written = DateTime.MinValue;
            try {
                var info = new FileInfo(entry.Uri.LocalPath);
                if (info.Exists) { length = info.Length; written = info.LastWriteTimeUtc; }
            } catch (Exception) { }
            bool changed = length != entry.Length || written != entry.Written;
            entry.Length = length;
            entry.Written = written;
            entry.Checked = Environment.TickCount;
            return changed;
        }
        void Reload(ImageEntry entry) {
            pixels -= entry.Pixels;
            entry.Pixels = 0;
            entry.Bitmap = null;
            entry.Loading = true;
            entry.Started = false;
            entry.Deferred = false;
            StartFiles();
        }
        BitmapSource Pixels(ImageEntry entry, out double width, out double height) {
            width = height = 0;
            if (entry == null || entry.Bitmap == null) return null;
            BitmapSource bitmap = entry.Bitmap;
            double w = bitmap.Width, h = bitmap.Height;
            if (w <= 0 || h <= 0) return null;
            double maximum = Math.Max(1, Math.Min(700, session.View.ActualWidth - 24));
            double scale = Math.Min(1, Math.Min(maximum / w, 700 / h));
            width = w * scale;
            height = h * scale;
            return bitmap;
        }
        bool Evict(ImageEntry keep) {
            for (LinkedListNode<ImageEntry> node = lru.Last; node != null; node = node.Previous) {
                ImageEntry entry = node.Value;
                if (entry == keep || entry.Loading || building.Contains(entry.Uri.AbsoluteUri) || session.UsesImage(entry.Uri)) continue;
                pixels -= entry.Pixels;
                entry.Bitmap = null;
                entries.Remove(entry.Uri.AbsoluteUri);
                lru.Remove(node);
                return true;
            }
            return false;
        }
        void StartFiles() {
            if (disposed) return;
            foreach (ImageEntry entry in lru) {
                if (files >= 2) break;
                if (!entry.Uri.IsFile || !entry.Loading || entry.Started) continue;
                entry.Started = true;
                files++;
                StartFile(entry);
            }
        }
        void StartFile(ImageEntry entry) {
            var weak = new WeakReference(this);
            Dispatcher dispatcher = session.View.Dispatcher;
            string path = entry.Uri.LocalPath;
            Task.Factory.StartNew(delegate {
                BitmapSource bitmap = null;
#if PROBES
                int probeDelay = ProbeImageDecodeDelay;
                if (probeDelay > 0) System.Threading.Thread.Sleep(probeDelay);
#endif
                try { bitmap = DecodeFile(path); }
                catch (Exception) { }
                BitmapSource result = bitmap;
                if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                try {
                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                        ImageCache cache = weak.Target as ImageCache;
                        if (cache == null || cache.disposed) return;
                        cache.files--;
                        cache.Finish(entry, result);
                        cache.StartFiles();
                    }));
                } catch (InvalidOperationException) { }
            }, System.Threading.CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }
        static BitmapSource DecodeFile(string path) {
            if (new FileInfo(path).Length > 64L * 1024 * 1024) return null;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return DecodeImage(stream, 1400, PixelBudget);
        }
        static BitmapSource DownloadImage(Uri uri, DownloadGate gate) {
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(uri);
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            lock (gate.Sync) {
                if (gate.Disposed) return null;
                gate.Requests.Add(request);
            }
            try {
                using (System.Net.WebResponse response = request.GetResponse()) {
                    if (response.ContentLength > 64L * 1024 * 1024) return null;
                    using (Stream body = response.GetResponseStream())
                    using (var bytes = new MemoryStream()) {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = body.Read(buffer, 0, buffer.Length)) > 0) {
                            if (gate.Disposed) return null;
                            bytes.Write(buffer, 0, read);
                            if (bytes.Length > 64L * 1024 * 1024) return null;
                        }
                        if (gate.Disposed) return null;
                        bytes.Position = 0;
                        return DecodeImage(bytes, 1400, PixelBudget);
                    }
                }
            } finally {
                lock (gate.Sync) gate.Requests.Remove(request);
            }
        }
        void StartDownloads() {
            if (disposed) return;
            foreach (ImageEntry entry in lru) {
                if (downloads >= MaxConcurrentDownloads) break;
                if (entry.Uri.IsFile || !entry.Loading || entry.Started) continue;
                entry.Started = true;
                downloads++;
                StartDownload(entry);
            }
        }
        void StartDownload(ImageEntry entry) {
            var weak = new WeakReference(this);
            DownloadGate gate = downloadGate;
            Dispatcher dispatcher = session.View.Dispatcher;
            Uri uri = entry.Uri;
            Task.Factory.StartNew(delegate {
                BitmapSource bitmap = null;
                try { bitmap = DownloadImage(uri, gate); }
                catch (Exception) { }
                BitmapSource result = bitmap;
                if (gate.Disposed || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
                try {
                    dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                        ImageCache cache = weak.Target as ImageCache;
                        if (cache == null || cache.disposed) return;
                        cache.downloads--;
                        cache.Finish(entry, result);
                        cache.StartDownloads();
                    }));
                } catch (InvalidOperationException) { }
            }, System.Threading.CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }
        void Finish(ImageEntry entry, BitmapSource bitmap) {
            if (disposed || !entry.Loading) return;
            entry.Loading = false;
            long count = 0;
            if (bitmap != null) {
                try {
                    count = (long)bitmap.PixelWidth * bitmap.PixelHeight;
                    if (count > PixelBudget || count <= 0) bitmap = null;
                    else if (bitmap.CanFreeze) bitmap.Freeze();
                } catch (Exception) { bitmap = null; }
            }
            if (bitmap != null) {
                while (pixels + count > PixelBudget && Evict(entry)) { }
                if (pixels + count <= PixelBudget) {
                    entry.Bitmap = bitmap;
                    entry.Pixels = count;
                    pixels += count;
                } else {
                    entry.Bitmap = null;
                    entry.Pixels = 0;
                    entry.Deferred = true;
                    deferRetry = true;
                    return;
                }
            }
            QueueRedraw();
        }
        internal bool SameUri(string source, Uri uri) {
            Uri resolved = Resolve(source);
            return resolved != null && resolved.AbsoluteUri == uri.AbsoluteUri;
        }
        internal void RefreshVisible() {
            building.Clear();
            if (disposed || !retry && !deferRetry) return;
            bool room = false, freesPixels = false;
            foreach (ImageEntry entry in lru) {
                if (entry.Loading || session.UsesImage(entry.Uri)) continue;
                room = true;
                if (entry.Pixels > 0) { freesPixels = true; break; }
            }
            if (deferRetry && freesPixels) {
                deferRetry = false;
                foreach (ImageEntry entry in lru) {
                    if (!entry.Deferred || !session.UsesImage(entry.Uri)) continue;
                    entry.Deferred = false;
                    entry.Loading = true;
                    entry.Started = false;
                }
                StartFiles();
                StartDownloads();
            }
            if (retry && room) {
                retry = false;
                QueueRedraw();
            }
        }
        void QueueRedraw() {
            if (redraw == null) redraw = session.View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                redraw = null;
                if (!disposed) session.RedrawImages();
            }));
        }
        public void Dispose() {
            if (disposed) return;
            disposed = true;
            downloadGate.Disposed = true;
            System.Net.HttpWebRequest[] pending;
            lock (downloadGate.Sync) {
                pending = downloadGate.Requests.ToArray();
                downloadGate.Requests.Clear();
            }
            foreach (System.Net.HttpWebRequest request in pending) {
                try { request.Abort(); } catch (Exception) { }
            }
            if (redraw != null) { redraw.Abort(); redraw = null; }
            foreach (ImageEntry entry in lru) entry.Bitmap = null;
            entries.Clear();
            lru.Clear();
            building.Clear();
            pixels = 0;
        }
    }

    internal sealed class GlyphMeasure {
        readonly GlyphTypeface normal, bold, codeNormal, codeBold;
        readonly double size;
        readonly Dictionary<char, double> regular = new Dictionary<char, double>();
        readonly Dictionary<char, double> strong = new Dictionary<char, double>();
        readonly Dictionary<char, double> codeRegular = new Dictionary<char, double>();
        readonly Dictionary<char, double> codeStrong = new Dictionary<char, double>();
        internal GlyphMeasure(FontFamily family, double size) {
            this.size = size;
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out normal);
            new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out bold);
            var consolas = new FontFamily("Consolas");
            if (!new Typeface(consolas, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out codeNormal))
                new Typeface(CodeFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out codeNormal);
            if (!new Typeface(consolas, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out codeBold))
                new Typeface(CodeFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal).TryGetGlyphTypeface(out codeBold);
        }
        internal void Clear() { regular.Clear(); strong.Clear(); codeRegular.Clear(); codeStrong.Clear(); }
        double Advance(char c, bool header) { return Advance(c, header, false); }
        double Advance(char c, bool boldFace, bool codeFace) {
            Dictionary<char, double> cache = codeFace ? (boldFace ? codeStrong : codeRegular) : (boldFace ? strong : regular);
            double width;
            if (cache.TryGetValue(c, out width)) return width;
            GlyphTypeface face = codeFace ? (boldFace ? codeBold : codeNormal) : (boldFace ? bold : normal);
            GlyphTypeface fallback = codeFace ? (boldFace ? bold : normal) : null;
            ushort glyph;
            width = c == '\t' ? 2 : char.IsWhiteSpace(c) ? 0.35 : c >= 0x2E80 ? 1 : 0.6;
            if (face != null && face.CharacterToGlyphMap.TryGetValue(c, out glyph)) width = face.AdvanceWidths[glyph];
            else if (fallback != null && fallback.CharacterToGlyphMap.TryGetValue(c, out glyph)) width = fallback.AdvanceWidths[glyph];
            if (cache.Count >= 4096) cache.Clear();
            cache[c] = width;
            return width;
        }
        internal bool TryDigits(string text, int start, int end, bool header, out double width) {
            width=0; GlyphTypeface face=header ? bold : normal;
            if (face==null || start==end) return false;
            for (int p=start;p<end;p++) {
                ushort glyph; char c=text[p];
                if (c<'0' || c>'9' || !face.CharacterToGlyphMap.TryGetValue(c,out glyph)) return false;
                width+=Advance(c,header);
            }
            width*=size; return true;
        }
        internal double Measure(string text, int start, int end, bool header) {
            double width = 0;
            int budget = end - start;
            for (int p = start; p < end; p++) {
                char c = text[p];
                if (c == '[' && budget > 0 && (p == start || !IsImageBang(text, p))) {
                    int middle = -1, close = -1;
                    for (int q = p + 1; q + 1 < end && budget > 0; q++, budget--) {
                        if (text[q] == ']' && text[q + 1] == '(') { middle = q; break; }
                    }
                    if (middle >= 0) for (int q = middle + 2; q < end && budget > 0; q++, budget--) {
                        if (text[q] == ')') { close = q; break; }
                    }
                    if (close >= 0) {
                        for (int i = p + 1; i < middle; i++) width += Advance(text[i], header);
                        p = close;
                        continue;
                    }
                }
                if (c == '*' || c == '_' || c == '~' || c == '=' || c == '`') continue;
                width += Advance(c, header);
            }
            return width * size;
        }
        internal void MeasureCell(MarkdownLivePreview.LineInfo info, MarkdownLivePreview.Cell cell, out double totalWidth, out double minWidth) {
            MeasureCell(info, cell, null, false, out totalWidth, out minWidth);
        }
        internal void MeasureCell(MarkdownLivePreview.LineInfo info, MarkdownLivePreview.Cell cell, MarkdownLivePreview.Session session, bool raw, out double totalWidth, out double minWidth) {
            totalWidth = 0; minWidth = 0;
            int len = cell.End - cell.Start;
            if (len <= 0) return;
            string text = info.Text;
            byte[] styleFlags = null;
            double[] charSizes = null;
            List<MarkdownLivePreview.StyledPart> styles = info.Styles;
            for (int i = 0; i < styles.Count; i++) {
                MarkdownLivePreview.StyledPart part = styles[i];
                int a = Math.Max(cell.Start, part.Start), b = Math.Min(cell.End, part.Start + part.Length);
                if (b <= a) continue;
                bool addBold = (part.Style & MarkdownLivePreview.Style.Bold) != 0;
                bool addCode = (part.Style & MarkdownLivePreview.Style.Code) != 0;
                if (addBold || addCode) {
                    if (styleFlags == null) styleFlags = new byte[len];
                    byte bit = (byte)((addBold ? 1 : 0) | (addCode ? 2 : 0));
                    for (int p = a; p < b; p++) styleFlags[p - cell.Start] |= bit;
                }
                bool sized = part.Size > 0 || part.SizeEm > 0 ||
                    (part.Style & (MarkdownLivePreview.Style.Small | MarkdownLivePreview.Style.HtmlSmall |
                                   MarkdownLivePreview.Style.Superscript | MarkdownLivePreview.Style.Subscript)) != 0;
                if (sized) {
                    if (charSizes == null) {
                        charSizes = new double[len];
                        for (int k = 0; k < len; k++) charSizes[k] = size;
                    }
                    for (int p = a; p < b; p++) {
                        int idx = p - cell.Start;
                        double s = charSizes[idx];
                        if (part.Size > 0) s = part.Size;
                        else if (part.SizeEm > 0) s = Math.Max(6, Math.Min(120, size * part.SizeEm));
                        if ((part.Style & MarkdownLivePreview.Style.Small) != 0) s = size * 0.9;
                        if ((part.Style & MarkdownLivePreview.Style.HtmlSmall) != 0) s *= 0.85;
                        if ((part.Style & (MarkdownLivePreview.Style.Superscript | MarkdownLivePreview.Style.Subscript)) != 0) s *= 0.75;
                        if (s < 0.1) s = 0.1;
                        if (s > 200) s = 200;
                        charSizes[idx] = s;
                    }
                }
            }
            double lineWidth = 0, word = 0;
            bool inKey = false;
            int replacement = 0;
            List<MarkdownLivePreview.Replacement> replacements = info.Replacements;
            string touch = info.MathTouchKey;
            for (int p = cell.Start; p < cell.End; ) {
                int idx = p - cell.Start;
                bool boldChar = info.Header || (styleFlags != null && (styleFlags[idx] & 1) != 0);
                bool codeChar = styleFlags != null && (styleFlags[idx] & 2) != 0;
                double charSize = charSizes != null ? charSizes[idx] : size;
                if (!raw) {
                    while (replacement < replacements.Count && replacements[replacement].Start + replacements[replacement].Length <= p) replacement++;
                    if (replacement < replacements.Count && replacements[replacement].Start == p) {
                        MarkdownLivePreview.Replacement item = replacements[replacement];
                        if (item.Kind == MarkdownLivePreview.ReplacementKind.LineBreak) {
                            if (lineWidth > totalWidth) totalWidth = lineWidth;
                            if (word > minWidth) minWidth = word;
                            lineWidth = 0; word = 0; inKey = false;
                            p = Math.Min(cell.End, p + item.Length); continue;
                        }
                        if (item.Kind == MarkdownLivePreview.ReplacementKind.Hidden) {
                            if (item.PadEm > 0) {
                                bool closing = p + 1 < text.Length && text[p + 1] == '/';
                                double pad = item.PadEm * charSize;
                                if (!closing) {
                                    if (word > minWidth) minWidth = word;
                                    word = 0; inKey = true;
                                }
                                lineWidth += pad; word += pad;
                                if (closing) {
                                    if (word > minWidth) minWidth = word;
                                    word = 0; inKey = false;
                                }
                            }
                            p = Math.Min(cell.End, p + item.Length); continue;
                        }
                        if (item.Kind == MarkdownLivePreview.ReplacementKind.Glyph) {
                            if (!string.IsNullOrEmpty(item.Label)) {
                                for (int i = 0; i < item.Label.Length; i++) {
                                    char gc = item.Label[i];
                                    if (gc == '\u200B') {
                                        if (!inKey) {
                                            if (word > minWidth) minWidth = word;
                                            word = 0;
                                        }
                                        continue;
                                    }
                                    double cw = Advance(gc, boldChar, codeChar) * charSize;
                                    lineWidth += cw; word += cw;
                                }
                            }
                            p = Math.Min(cell.End, p + item.Length); continue;
                        }
                        if (item.Kind == MarkdownLivePreview.ReplacementKind.Image) {
                            double iw = item.ImageWidth > 0 ? Math.Min(item.ImageWidth, 700) : 24;
                            lineWidth += iw;
                            if (!inKey) {
                                if (word > minWidth) minWidth = word;
                                word = 0;
                            } else word += iw;
                            if (iw > minWidth) minWidth = iw;
                            p = Math.Min(cell.End, p + item.Length); continue;
                        }
                        if (item.Kind == MarkdownLivePreview.ReplacementKind.Math && p + item.Length <= cell.End &&
                            (touch == null || touch.IndexOf("," + item.Start.ToString(CultureInfo.InvariantCulture) + ",", StringComparison.Ordinal) < 0)) {
                            double mw = session != null ? session.CellMathWidth(item.Source, charSize) : 0;
                            if (mw > 0) {
                                lineWidth += mw;
                                if (!inKey) {
                                    if (word > minWidth) minWidth = word;
                                    word = 0;
                                } else word += mw;
                                if (mw > minWidth) minWidth = mw;
                                p = Math.Min(cell.End, p + item.Length); continue;
                            }
                        }
                    }
                }
                char c = text[p];
                double advance = Advance(c, boldChar, codeChar) * charSize;
                if (!inKey && char.IsWhiteSpace(c)) {
                    lineWidth += advance;
                    if (word > minWidth) minWidth = word;
                    word = 0;
                } else if (!inKey && IsBreakableCjk(c)) {
                    lineWidth += advance;
                    if (word > minWidth) minWidth = word;
                    if (advance > minWidth) minWidth = advance;
                    word = 0;
                } else {
                    lineWidth += advance;
                    word += advance;
                }
                p++;
            }
            if (lineWidth > totalWidth) totalWidth = lineWidth;
            if (word > minWidth) minWidth = word;
        }
        static bool IsBreakableCjk(char c) {
            return (c >= 0x1100 && c <= 0x11FF) || (c >= 0x2E80 && c <= 0x9FFF) ||
                (c >= 0xAC00 && c <= 0xD7AF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF);
        }
    }
    internal sealed class CellProperties : TextRunProperties {
        readonly Typeface face; readonly double size; readonly Brush ink;
        internal CellProperties(Settings settings, Palette colors, bool header) {
            face=new Typeface(new FontFamily(settings.Family), FontStyles.Normal, header ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            size=settings.FontSize; ink=colors.Foreground;
        }
        public override Typeface Typeface { get { return face; } }
        public override double FontRenderingEmSize { get { return size; } }
        public override double FontHintingEmSize { get { return size; } }
        public override Brush ForegroundBrush { get { return ink; } }
        public override Brush BackgroundBrush { get { return null; } }
        public override TextDecorationCollection TextDecorations { get { return null; } }
        public override TextEffectCollection TextEffects { get { return null; } }
        public override CultureInfo CultureInfo { get { return CultureInfo.CurrentCulture; } }
    }
    internal sealed class CellParagraph : TextParagraphProperties {
        readonly TextRunProperties properties; readonly double height; readonly TextWrapping wrapping;
        internal CellParagraph(TextRunProperties properties, double height) : this(properties, height, TextWrapping.Wrap) { }
        internal CellParagraph(TextRunProperties properties, double height, TextWrapping wrapping) { this.properties=properties; this.height=height; this.wrapping=wrapping; }
        public override FlowDirection FlowDirection { get { return FlowDirection.LeftToRight; } }
        public override TextAlignment TextAlignment { get { return TextAlignment.Left; } }
        public override double LineHeight { get { return height; } }
        public override bool FirstLineInParagraph { get { return true; } }
        public override TextRunProperties DefaultTextRunProperties { get { return properties; } }
        public override TextWrapping TextWrapping { get { return wrapping; } }
        public override TextMarkerProperties TextMarkerProperties { get { return null; } }
        public override double Indent { get { return 0; } }
    }
    internal sealed class CellText : TextSource {
        internal const char BreakCharacter=(char)0x2028;
        internal readonly string Text;
        internal readonly int[] Map;
        internal readonly int[] EndMap;
        internal readonly TextRunProperties[] Properties;
        internal readonly byte[] Shades;
        internal readonly TextRunProperties Default;
        internal readonly TextRunCache RunCache=new TextRunCache();
        internal readonly string Source;
        internal readonly int SourceStart,SourceLength;
        internal readonly bool Plain;
        internal readonly bool[] Breaks;
        internal const char PadCharacter=(char)0xFFF9;
        internal readonly bool[] Pads;
        internal readonly bool[] PadClose;
        internal const char ImageCharacter=(char)0xFFFC;
        internal readonly int[] ImageSlots;
        internal readonly BitmapSource[] ImageBitmaps;
        internal readonly double[] ImageWidths, ImageHeights;
        internal readonly double ContentWidth;
        internal int FormatEnd;
        internal bool IsBreak(int index) { return Breaks!=null && index>=0 && index<Breaks.Length && Breaks[index]; }
        internal bool IsImage(int index) { return ImageSlots!=null && index>=0 && index<ImageSlots.Length && ImageSlots[index]>=0; }
        internal bool HasImage { get { return ImageSlots!=null; } }
        internal const char MathCharacter=(char)0xFFFB;
        internal readonly int[] MathSlots;
        internal readonly MathVisual[] MathVisuals;
        internal bool IsMath(int index) { return MathSlots!=null && index>=0 && index<MathSlots.Length && MathSlots[index]>=0; }
        internal bool HasMath { get { return MathSlots!=null; } }
        internal CellMathRun MathRun(int index,TextRunProperties properties) { return new CellMathRun(properties,MathVisuals[MathSlots[index]]); }
        internal CellImageRun ImageRun(int index,TextRunProperties properties) {
            int slot=ImageSlots[index];
            return new CellImageRun(properties,ImageBitmaps[slot],ImageWidths[slot],ImageHeights[slot],ContentWidth);
        }
        internal int NextBreak(int index) {
            if (Breaks==null) return -1;
            for (int p=Math.Max(0,index);p<Breaks.Length;p++) if (Breaks[p]) return p;
            return -1;
        }
        internal bool IsPad(int index) { return Pads!=null && index>=0 && index<Pads.Length && Pads[index]; }
        internal bool IsClosePad(int index) { return PadClose!=null && index>=0 && index<PadClose.Length && PadClose[index]; }
        internal bool FindKeyRange(int splitIndex, out int keyStart, out int keyEnd) {
            keyStart = keyEnd = -1;
            if (Pads == null || PadClose == null || splitIndex <= 0 || splitIndex >= Text.Length) return false;
            int open = -1;
            for (int p = splitIndex - 1; p >= 0; p--) {
                if (IsBreak(p)) break;
                if (!Pads[p]) continue;
                if (PadClose[p]) return false;
                open = p; break;
            }
            if (open < 0) return false;
            int close = -1;
            int limit = Math.Min(Pads.Length, FormatEnd);
            for (int p = Math.Max(splitIndex, open + 1); p < limit; p++) {
                if (IsBreak(p)) break;
                if (!Pads[p]) continue;
                if (!PadClose[p]) return false;
                close = p; break;
            }
            if (close < 0) return false;
            keyStart = open; keyEnd = close;
            return true;
        }
        internal TextRun PadRun(int index, TextRunProperties properties) { return new CellPadRun(properties, IsClosePad(index)); }
        internal bool SourceRange(string lineText, int from, int to, out int start, out int end) {
            start = end = 0;
            if (Text == null || Map == null || EndMap == null) return false;
            if (from < 0) from = 0;
            if (to > Text.Length) to = Text.Length;
            while (from < to && IsPad(from)) from++;
            while (to > from && IsPad(to - 1)) to--;
            if (from >= to) return false;
            start = Map[from];
            if (Session.ClampEscapedPipe(lineText, start) != start) start--;
            end = start;
            for (int i = from; i < to; i++) if (EndMap[i] > end) end = EndMap[i];
            return end > start;
        }
        internal CellText(CellText previous,LineInfo info,Cell cell) {
            Source=info.Text;SourceStart=cell.Start;SourceLength=cell.End-cell.Start;Plain=previous.Plain;
            Default=previous.Default;Text=previous.Text;Properties=previous.Properties;Shades=previous.Shades;Breaks=previous.Breaks;Pads=previous.Pads;PadClose=previous.PadClose;
            ImageSlots=previous.ImageSlots;ImageBitmaps=previous.ImageBitmaps;ImageWidths=previous.ImageWidths;ImageHeights=previous.ImageHeights;
            MathSlots=previous.MathSlots;MathVisuals=previous.MathVisuals;
            ContentWidth=previous.ContentWidth;
            FormatEnd=Text.Length;
            int delta=cell.Start-previous.SourceStart;Map=new int[previous.Map.Length];EndMap=new int[previous.EndMap.Length];
            for (int p=0;p<Map.Length;p++) Map[p]=previous.Map[p]+delta;
            for (int p=0;p<EndMap.Length;p++) EndMap[p]=previous.EndMap[p]+delta;
        }
        internal CellText(CellText previous,LineInfo info,Cell cell,int appended) {
            Source=info.Text;SourceStart=cell.Start;SourceLength=cell.End-cell.Start;Plain=true;
            Default=previous.Default;Breaks=null;Pads=previous.Pads;PadClose=previous.PadClose;ContentWidth=previous.ContentWidth;
            int from=previous.SourceStart+previous.SourceLength;
            string tail=info.Text.Substring(from,appended);
            if (tail.IndexOf('\t')>=0) tail=tail.Replace('\t',' ');
            Text=String.Concat(previous.Text,tail);
            Map=new int[Text.Length+1];EndMap=new int[Text.Length];
            Array.Copy(previous.Map,Map,previous.Text.Length);
            Array.Copy(previous.EndMap,EndMap,previous.Text.Length);
            for (int p=0;p<appended;p++) { Map[previous.Text.Length+p]=from+p; EndMap[previous.Text.Length+p]=from+p+1; }
            Map[Text.Length]=cell.End;
            Properties=new TextRunProperties[Text.Length];
            Array.Copy(previous.Properties,Properties,previous.Text.Length);
            for (int p=previous.Text.Length;p<Text.Length;p++) Properties[p]=Default;
            FormatEnd=Text.Length;
        }
        internal CellText(LineInfo info, Cell cell, Session session, bool raw, double contentWidth) : this(info,cell,session,raw,contentWidth,info.MathTouchKey) { }
        internal CellText(LineInfo info, Cell cell, Session session, bool raw, double contentWidth, string touch) : this(info,cell,session,raw,contentWidth,touch,false) { }
        internal readonly int ImeStart, ImeLength, ImeLead;
        internal bool IsIme(int index) { return (ImeLength>0 || ImeLead>0) && index>=ImeStart-ImeLead && index<ImeStart+ImeLength; }
        internal CellText(LineInfo info, Cell cell, Session session, bool raw, double contentWidth, string touch, bool withIme) {
            Source=info.Text;SourceStart=cell.Start;SourceLength=cell.End-cell.Start;Plain=!withIme && Session.PlainCell(info,cell);
            string ime=withIme ? info.ImeText : null;bool imeDone=String.IsNullOrEmpty(ime);int imeStart=0;
            Default=session.CellDefaults[info.Header ? 1 : 0];ContentWidth=contentWidth;
            var text=new StringBuilder(); var map=new List<int>(); var endMap=new List<int>(); var properties=new List<TextRunProperties>();
            var breaks=new List<int>();
            var images=new List<int>(); var bitmaps=new List<BitmapSource>(); var widths=new List<double>(); var heights=new List<double>();
            var formulas=new List<int>(); var drawings=new List<MathVisual>();
            var sourceProperties=new TextRunProperties[cell.End-cell.Start];
            for (int i=0;i<sourceProperties.Length;i++) sourceProperties[i]=Default;
            byte[] sourceShades=null;
            bool[] keyChars=null;
            foreach (StyledPart style in info.Styles) {
                int a=Math.Max(cell.Start,style.Start), b=Math.Min(cell.End,style.Start+style.Length);
                if (b<=a) continue;
                if (raw && (style.Style & (Style.HtmlSup | Style.HtmlSub)) != 0) continue;
                bool code=(style.Style & Style.Code)!=0;
                bool keyboard=(style.Style & Style.Keyboard)!=0;
                bool highlight=(style.Style & Style.Highlight)!=0;
                if (keyboard && !raw) {
                    if (keyChars==null) keyChars=new bool[cell.End-cell.Start];
                    for (int p=a;p<b;p++) keyChars[p-cell.Start]=true;
                }
                if (highlight || (code && (sourceShades!=null || !(keyboard && !raw)))) {
                    if (sourceShades==null) sourceShades=new byte[cell.End-cell.Start];
                    for (int p=a;p<b;p++) {
                        int idx=p-cell.Start;
                        if (code) {
                            if (keyboard && !raw) {
                                if (sourceShades[idx]==1) sourceShades[idx]=0;
                            } else sourceShades[idx]=1;
                        }
                        if (highlight) sourceShades[idx]=2;
                    }
                }
                List<TextRunProperties> keys=null;
                List<VisualLineElementTextRunProperties> derived=null;
                TextRunProperties lastKey=null;
                VisualLineElementTextRunProperties lastValue=null;
                for (int p=a;p<b;p++) {
                    TextRunProperties baseProps=sourceProperties[p-cell.Start];
                    VisualLineElementTextRunProperties value=null;
                    if (Object.ReferenceEquals(baseProps,lastKey)) {
                        value=lastValue;
                    } else {
                        if (keys!=null) {
                            for (int k=0;k<keys.Count;k++) {
                                if (Object.ReferenceEquals(keys[k],baseProps)) { value=derived[k]; break; }
                            }
                        }
                        if (value==null) {
                            value=new VisualLineElementTextRunProperties(baseProps); Typeface face=value.Typeface;
                            value.SetTypeface(new Typeface(code ? CodeFamily : face.FontFamily,
                                (style.Style & Style.Italic)!=0 ? FontStyles.Italic : face.Style,
                                (style.Style & Style.Bold)!=0 ? FontWeights.ExtraBold : face.Weight, face.Stretch));
                            if ((style.Style & Style.Link)!=0) value.SetForegroundBrush(session.Colors.Link);
                            if (style.Color!=null) value.SetForegroundBrush(style.Color);
                            if (style.Size>0) SetLiveEmSize(value, style.Size);
                            else if (style.SizeEm>0) SetLiveEmSize(value, Math.Max(6, Math.Min(120, session.Options.FontSize * style.SizeEm)));
                            if ((style.Style & Style.Small)!=0) SetLiveEmSize(value, session.Options.FontSize * 0.9);
                            HtmlProperties(value, style.Style, session.Colors.Muted);
                            if (keys==null) { keys=new List<TextRunProperties>(4); derived=new List<VisualLineElementTextRunProperties>(4); }
                            keys.Add(baseProps); derived.Add(value);
                        }
                        lastKey=baseProps; lastValue=value;
                    }
                    sourceProperties[p-cell.Start]=value;
                }
            }
            if (sourceShades!=null && keyChars!=null) {
                for (int idx=0;idx<sourceShades.Length;idx++) {
                    if (keyChars[idx] && sourceShades[idx]==1) sourceShades[idx]=0;
                }
            }
            byte imeShade=0, imeLeadShade=0;
            int imeStyleAt=!imeDone && session!=null ? session.TableImeStyleAt(info,info.ImeAt) : info.ImeAt;
            if (!imeDone && session!=null) {
                bool imeKey=false;
                for (int i=0;i<info.Styles.Count;i++) {
                    StyledPart style=info.Styles[i];
                    if (imeStyleAt<style.Start || imeStyleAt>style.Start+style.Length) continue;
                    bool code=(style.Style & Style.Code)!=0;
                    bool keyboard=(style.Style & Style.Keyboard)!=0;
                    bool highlight=(style.Style & Style.Highlight)!=0;
                    if (keyboard && !raw) imeKey=true;
                    if (code) imeShade=1;
                    if (highlight) imeShade=2;
                }
                if (imeKey && imeShade==1) imeShade=0;
                if (session.Editor!=null && session.Editor.PendingImeStyle!=null) {
                    ImePendingStyle pending=null;
                    try { pending=session.Editor.PendingImeStyle(); } catch (Exception) { pending=null; }
                    if (pending!=null) {
                        if (pending.Code && !imeKey) imeShade=1;
                        if (pending.Highlight) imeShade=2;
                        if (pending.NoHighlight && imeShade==2) imeShade=0;
                    }
                }
                int csStart, csEnd;
                if (imeShade!=0 && session.TableCloseSpaceShadeRange(info,info.ImeAt,out csStart,out csEnd)) {
                    imeLeadShade=imeShade;
                    int from=Math.Max(cell.Start,csStart), to=Math.Min(cell.End,csEnd);
                    if (to>from) {
                        if (sourceShades==null) sourceShades=new byte[cell.End-cell.Start];
                        for (int p=from;p<to;p++) sourceShades[p-cell.Start]=imeShade;
                    }
                }
            }
            List<byte> shades=(sourceShades!=null || imeShade!=0) ? new List<byte>() : null;
            int replacement=0;
            var pads=new List<int>();var padCloses=new List<bool>();
            for (int p=cell.Start;p<cell.End;) {
                if (!imeDone && p>=info.ImeAt) {
                    imeDone=true;imeStart=text.Length;
                    TextRunProperties midBasis=imeStyleAt!=info.ImeAt && imeStyleAt>cell.Start && imeStyleAt<=cell.End && imeStyleAt-1-cell.Start<sourceProperties.Length
                        ? sourceProperties[imeStyleAt-1-cell.Start]
                        : (properties.Count>0 ? properties[properties.Count-1] : (p<cell.End ? sourceProperties[p-cell.Start] : Default));
                    AppendIme(text,map,endMap,properties,info,midBasis,session);
                    if (shades!=null) for (int i=0;i<ime.Length;i++) shades.Add(imeShade);
                }
                while (replacement<info.Replacements.Count && info.Replacements[replacement].Start+info.Replacements[replacement].Length<=p) replacement++;
                if (!raw && replacement<info.Replacements.Count) {
                    Replacement item=info.Replacements[replacement];
                    if (item.Start==p && item.Kind==ReplacementKind.LineBreak) {
                        int next=Math.Min(cell.End,p+item.Length);
                        breaks.Add(text.Length);
                        text.Append(BreakCharacter); map.Add(p); endMap.Add(next); properties.Add(sourceProperties[p-cell.Start]);
                        if (shades!=null) shades.Add(0);
                        p=next; continue;
                    }
                    if (item.Start==p && (item.Kind==ReplacementKind.Hidden || item.Kind==ReplacementKind.Glyph)) {
                        int next=Math.Min(cell.End,p+item.Length);
                        if (item.Kind==ReplacementKind.Glyph) foreach (char c in item.Label) { text.Append(c); map.Add(p); endMap.Add(next); properties.Add(sourceProperties[p-cell.Start]); if (shades!=null) shades.Add(sourceShades==null ? (byte)0 : sourceShades[p-cell.Start]); }
                        else if (item.PadEm>0) {
                            bool closing = p+1<info.Text.Length && info.Text[p+1]=='/';
                            int padAt = closing ? p : Math.Min(cell.End,item.Start+item.Length);
                            pads.Add(text.Length);padCloses.Add(closing);
                            text.Append(PadCharacter);
                            map.Add(padAt); endMap.Add(padAt);
                            properties.Add(sourceProperties[p-cell.Start]);
                            if (shades!=null) shades.Add(sourceShades==null ? (byte)0 : sourceShades[p-cell.Start]);
                        }
                        p=next; continue;
                    }
                    if (item.Start==p && item.Kind==ReplacementKind.Image) {
                        double width, height;
                        BitmapSource bitmap=session.CellBitmap(item.Source,out width,out height);
                        if (bitmap!=null) {
                            int next=Math.Min(cell.End,p+item.Length);
                            if (item.ImageWidth > 0 || item.ImageHeight > 0) {
                                double sizedWidth, sizedHeight;
                                InlineHtml.ImageSize(bitmap.Width, bitmap.Height, item.ImageWidth, item.ImageHeight,
                                    contentWidth > 0 ? contentWidth : 700, out sizedWidth, out sizedHeight);
                                if (sizedWidth > 0 && sizedHeight > 0) { width = sizedWidth; height = sizedHeight; }
                            }
                            images.Add(text.Length); bitmaps.Add(bitmap); widths.Add(width); heights.Add(height);
                            text.Append(ImageCharacter); map.Add(p); endMap.Add(next); properties.Add(sourceProperties[p-cell.Start]);
                            if (shades!=null) shades.Add(sourceShades==null ? (byte)0 : sourceShades[p-cell.Start]);
                            p=next; continue;
                        }
                    }
                    if (item.Start==p && item.Kind==ReplacementKind.Math && p+item.Length<=cell.End &&
                        (touch==null || touch.IndexOf(","+item.Start.ToString(CultureInfo.InvariantCulture)+",",StringComparison.Ordinal)<0)) {
                        MathVisual visual=session.CellMath(item.Source,sourceProperties[p-cell.Start]);
                        if (visual!=null) {
                            int next=Math.Min(cell.End,p+item.Length);
                            formulas.Add(text.Length); drawings.Add(visual);
                            text.Append(MathCharacter); map.Add(p); endMap.Add(next); properties.Add(sourceProperties[p-cell.Start]);
                            if (shades!=null) shades.Add(sourceShades==null ? (byte)0 : sourceShades[p-cell.Start]);
                            p=next; continue;
                        }
                    }
                }
                char ch=info.Text[p]=='\t' ? ' ' : info.Text[p];
                text.Append(ch); map.Add(p); endMap.Add(p+1); properties.Add(sourceProperties[p-cell.Start]);
                if (shades!=null) shades.Add(sourceShades==null ? (byte)0 : sourceShades[p-cell.Start]);
                p++;
            }
            int imeLead=0;
            if (!imeDone) {
                imeDone=true;
                TextRunProperties imeBasis=imeStyleAt!=info.ImeAt && imeStyleAt>cell.Start && imeStyleAt<=cell.End && imeStyleAt-1-cell.Start<sourceProperties.Length
                    ? sourceProperties[imeStyleAt-1-cell.Start]
                    : (properties.Count>0 ? properties[properties.Count-1] : Default);
                for (;imeLead<info.ImeLead;imeLead++) { text.Append(' '); map.Add(info.ImeAt); endMap.Add(info.ImeAt); properties.Add(Default); if (shades!=null) shades.Add(imeLeadShade); }
                imeStart=text.Length;
                AppendIme(text,map,endMap,properties,info,imeBasis,session);
                if (shades!=null) for (int i=0;i<ime.Length;i++) shades.Add(imeShade);
            } else if (withIme && String.IsNullOrEmpty(ime) && info.LeadCell>=0) {
                for (;imeLead<info.ImeLead;imeLead++) { text.Append(' '); map.Add(info.ImeAt); endMap.Add(info.ImeAt); properties.Add(Default); if (shades!=null) shades.Add(0); }
                imeStart=text.Length;
            }
            if (!String.IsNullOrEmpty(ime)) { ImeStart=imeStart;ImeLength=ime.Length;ImeLead=imeLead; }
            else if (imeLead>0) { ImeStart=imeStart;ImeLead=imeLead; }
            map.Add(cell.End); Text=text.ToString(); Map=map.ToArray(); EndMap=endMap.ToArray(); Properties=properties.ToArray(); FormatEnd=Text.Length;
            if (shades!=null) Shades=shades.ToArray();
            if (breaks.Count>0) {
                var marks=new bool[Text.Length];
                foreach (int at in breaks) marks[at]=true;
                Breaks=marks;
            }
            if (pads.Count>0) {
                var marks=new bool[Text.Length];
                for (int i=0;i<pads.Count;i++) { int at=pads[i]; if (at>=0 && at<marks.Length) marks[at]=true; }
                Pads=marks;
                var closes=new bool[Text.Length];
                for (int i=0;i<pads.Count;i++) { int at=pads[i]; if (at>=0 && at<closes.Length) closes[at]=padCloses[i]; }
                PadClose=closes;
            }
            if (images.Count>0) {
                ImageSlots=new int[Text.Length];
                for (int i=0;i<ImageSlots.Length;i++) ImageSlots[i]=-1;
                for (int i=0;i<images.Count && i<ImageSlots.Length;i++) ImageSlots[images[i]]=i;
                ImageBitmaps=bitmaps.ToArray(); ImageWidths=widths.ToArray(); ImageHeights=heights.ToArray();
            }
            if (formulas.Count>0) {
                MathSlots=new int[Text.Length];
                for (int i=0;i<MathSlots.Length;i++) MathSlots[i]=-1;
                for (int i=0;i<formulas.Count && formulas[i]<MathSlots.Length;i++) MathSlots[formulas[i]]=i;
                MathVisuals=drawings.ToArray();
            }
        }
        static void AppendIme(StringBuilder text,List<int> map,List<int> endMap,List<TextRunProperties> properties,LineInfo info,TextRunProperties basis,Session session) {
            basis=ImeInlineStyle.WithPending(session.Editor,basis);
            if (basis!=null && basis.BackgroundBrush!=null) {
                var stripped=new VisualLineElementTextRunProperties(basis);
                stripped.SetBackgroundBrush(null);
                basis=stripped;
            }
            TextRunProperties normal=new ImeInlineProps(basis,false),target=new ImeInlineProps(basis,true);
            string ime=info.ImeText;byte[] attrs=info.ImeAttrs;
            for (int i=0;i<ime.Length;i++) {
                bool hot=attrs!=null && i<attrs.Length && (attrs[i]==1 || attrs[i]==3);
                text.Append(ime[i]);map.Add(info.ImeAt);endMap.Add(info.ImeAt);properties.Add(hot ? target : normal);
            }
        }
        public override TextRun GetTextRun(int index) {
            if (index>=Text.Length || index>=FormatEnd) return new TextEndOfParagraph(1);
            if (IsBreak(index)) return new TextEndOfLine(1);
            if (IsPad(index)) return PadRun(index,Properties[index]);
            if (IsImage(index)) return ImageRun(index,Properties[index]);
            if (IsMath(index)) return MathRun(index,Properties[index]);
            int end=index+1; while (end<Text.Length && end<FormatEnd && Properties[end]==Properties[index] && !IsBreak(end) && !IsImage(end) && !IsMath(end) && !IsPad(end)) end++;
            return new TextCharacters(Text,index,end-index,Properties[index]);
        }
        public override TextSpan<CultureSpecificCharacterBufferRange> GetPrecedingText(int limit) {
            int length=Math.Min(limit,Text.Length);
            return new TextSpan<CultureSpecificCharacterBufferRange>(length,new CultureSpecificCharacterBufferRange(CultureInfo.CurrentCulture,new CharacterBufferRange(Text,0,length)));
        }
        public override int GetTextEffectCharacterIndexFromTextSourceCharacterIndex(int index) { return index; }
    }
    internal sealed class CellImageRun : TextEmbeddedObject {
        const double MinimumWidth=24;
        readonly TextRunProperties properties;
        readonly BitmapSource bitmap;
        readonly double naturalWidth, naturalHeight, maxWidth;
        double width, height;
        internal CellImageRun(TextRunProperties properties, BitmapSource bitmap, double naturalWidth, double naturalHeight, double maxWidth) {
            this.properties=properties; this.bitmap=bitmap;
            this.naturalWidth=Math.Max(1,naturalWidth); this.naturalHeight=Math.Max(1,naturalHeight);
            this.maxWidth=maxWidth;
            width=this.naturalWidth; height=this.naturalHeight;
        }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakRestrained; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakRestrained; } }
        public override bool HasFixedSize { get { return false; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            double resolved=naturalWidth;
            if (maxWidth>0) { if (maxWidth<resolved) resolved=maxWidth; }
            else if (!double.IsNaN(remainingParagraphWidth) && !double.IsInfinity(remainingParagraphWidth) &&
                remainingParagraphWidth>=MinimumWidth && remainingParagraphWidth<resolved) resolved=remainingParagraphWidth;
            if (resolved<1) resolved=1;
            width=resolved;
            height=naturalHeight*(resolved/naturalWidth);
            double baseline=height;
            if (properties!=null) {
                var metric=LiveCompositionGeometry.Metric(properties.Typeface,properties.FontRenderingEmSize);
                if (height<=metric.Height) baseline=(height+metric.Baseline-(metric.Height-metric.Baseline))/2;
            }
            this.baseline=baseline;
#if PROBES
            if (maxWidth>0) { DiagImageRuns++; DiagImageWidth=width; DiagImageHeight=height; }
#endif
            return new TextEmbeddedObjectMetrics(width,height,baseline);
        }
        double baseline;
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return new Rect(0,-baseline,width,height); }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            if (bitmap==null || width<=0 || height<=0) return;
            context.DrawImage(bitmap,new Rect(origin.X,origin.Y-baseline,width,height));
        }
    }
    internal sealed class CellMathRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly MathVisual visual;
        internal CellMathRun(TextRunProperties properties, MathVisual visual) { this.properties=properties; this.visual=visual; }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakRestrained; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakRestrained; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(visual.Width,visual.Height,visual.Ascent);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return new Rect(0,-visual.Ascent,visual.Width,visual.Height); }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            if (visual.Drawing==null) return;
            context.PushTransform(new TranslateTransform(origin.X+visual.OffsetX,origin.Y-visual.Ascent));
            context.DrawDrawing(visual.Drawing);
            context.Pop();
        }
    }
    internal sealed class CellPadRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly double width;
        readonly bool closing;
        internal CellPadRun(TextRunProperties properties, bool closing) {
            this.properties=properties;
            this.closing=closing;
            width=properties==null ? 0 : properties.FontRenderingEmSize*KeyboardPadEm;
        }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return closing ? LineBreakCondition.BreakRestrained : LineBreakCondition.BreakPossible; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakRestrained; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) { return new TextEmbeddedObjectMetrics(width,0,0); }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return Rect.Empty; }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) { }
    }
    internal struct CellSlice { internal int Start, Length; internal double Width, Height, Baseline; }
    internal struct CellMetric { internal double Preferred, Minimum; }
    internal sealed class CellShape { internal double Width; internal List<CellSlice> Slices; }
    internal sealed class TableLayout {
        internal const int Columns = 128;
        internal readonly DocumentLine Start;
        internal DocumentLine Next, SampleEnd;
        internal int Rows, Characters, MetricCharacters, ShapeCharacters;
        internal bool Dirty, PendingRemeasure;
        internal int Count, Version, PublishedCount;
        internal double Scale=1;
        internal readonly Dictionary<string,CellMetric> Metrics=new Dictionary<string,CellMetric>(StringComparer.Ordinal);
        internal readonly Dictionary<string,CellShape> Shapes=new Dictionary<string,CellShape>(StringComparer.Ordinal);
        internal readonly HashSet<DocumentLine> HotRows=new HashSet<DocumentLine>();
        internal readonly Dictionary<DocumentLine,HashSet<string>> ReferenceRows=new Dictionary<DocumentLine,HashSet<string>>();
        internal double[] Widths = new double[Columns], Work, Minima = new double[Columns], WorkMinima, SampledMinima = new double[Columns];
        internal int[] Align = new int[Columns], WorkAlign;
        internal readonly double[] Grow = new double[Columns];
        internal int GrowColumns;
        internal TableLayout(DocumentLine start) { Start = start; Restart(); }
        internal void Restart() {
            Next = SampleEnd = Start;
            Rows = Characters = 0;
            Count = 0;
            Work = new double[Columns];
            WorkMinima = new double[Columns];
            WorkAlign = new int[Columns];
            Array.Clear(Grow,0,Grow.Length);
            GrowColumns=0;
            Dirty = false;
            PendingRemeasure = false;
        }
    }
    static int RowColumns(LineInfo info, TableLayout table, bool raw) {
        int count = raw ? info.Cells.Count : table.Count;
        if (count < 1) count = info.Cells.Count;
        return Math.Max(1, count);
    }
    internal sealed class RowLayout {
        internal double ParagraphWidth;
        internal readonly double[] Targets, Boundaries, Starts, SeparatorWidths;
        internal readonly double Padding, LeadWidth, Minimum;
        internal readonly bool Raw;
        internal readonly CellText[] Texts;
        internal readonly List<CellSlice>[] Slices;
        internal readonly int[] Align;
        internal readonly double[] Widths;
        internal int PhysicalRows, FirstColumn;
        internal readonly TableLayout Table;
        internal readonly int Version;
        internal readonly double ViewWidth;
        internal readonly TextFormattingMode FormattingMode;
        internal readonly double Indent, BaseWidth;
        internal readonly string Source;
        internal readonly string MathKey;
        internal readonly string ImeKey;
        internal readonly int LeadCell, ImeLead;
        internal TableProjection Projection;
        internal RowLayout(LineInfo info, TableLayout table, Session session, bool raw) {
            Source=info.Text;MathKey=info.MathTouchKey;ImeKey=info.ImeKey;LeadCell=info.LeadCell;ImeLead=info.ImeLead;RowLayout previous=info.Row;
            Table=table; Version=table.Version; ViewWidth=session.View.ActualWidth; FormattingMode=session.FormatterMode;
            Indent=Math.Max(0,info.TableIndent);
            BaseWidth=session.RowBaseWidth(Indent);
            int count=RowColumns(info,table,raw);
            Targets=new double[count]; Boundaries=new double[count+1]; Starts=new double[count+1]; SeparatorWidths=new double[count];
            Texts=new CellText[count]; Slices=new List<CellSlice>[count]; Align=new int[count];
            Widths=TableWidths(table.Widths,table.Minima,count,BaseWidth,session.Options.WordWrap,session.Options.FontScale);
            Padding=CellPadding; Minimum=0; Raw=raw;
            Boundaries[0]=Indent;
            for (int c=0;c<count;c++) {
                Align[c]=c<TableLayout.Columns ? table.Align[c] : 0;
                Boundaries[c+1]=Boundaries[c]+Widths[c]; Starts[c+1]=Boundaries[c+1]; Targets[c]=Boundaries[c]+Padding;
                Slices[c]=new List<CellSlice>();
                if (c>=info.Cells.Count) continue;
                Cell cell=info.Cells[c];CellText oldText=null;List<CellSlice> oldSlices=null;bool appended=false;
                if (previous!=null && previous.Table==table && previous.Raw==raw && c<previous.Texts.Length && c!=info.ImeCell && c!=info.LeadCell) {
                    oldText=previous.Texts[c];oldSlices=previous.Slices[c];
                    if (oldText!=null && oldText.Plain && Session.PlainCell(info,cell) &&
                        oldText.Default==session.CellDefaults[info.Header ? 1 : 0]) {
                        if (oldText.SourceStart==cell.Start && cell.End-cell.Start>oldText.SourceLength &&
                            String.CompareOrdinal(oldText.Source,oldText.SourceStart,info.Text,cell.Start,oldText.SourceLength)==0) {
                            Texts[c]=new CellText(oldText,info,cell,cell.End-cell.Start-oldText.SourceLength);
                            appended=true;
                        } else if (oldText.SourceLength==cell.End-cell.Start &&
                            String.CompareOrdinal(oldText.Source,oldText.SourceStart,info.Text,cell.Start,oldText.SourceLength)==0) {
                            Texts[c]=oldText.SourceStart==cell.Start ? oldText : new CellText(oldText,info,cell);
                            if (previous.FormattingMode==FormattingMode && (previous.Widths[c]==Widths[c] || oldSlices.Count==1 && oldSlices[0].Width<=Widths[c]-Padding*2-1)) {
                                Slices[c]=oldSlices;PhysicalRows=Math.Max(PhysicalRows,oldSlices.Count);continue;
                            }
                        }
                    }
                }
                if (Texts[c]==null) Texts[c]=new CellText(info,cell,session,raw,Math.Max(1,Widths[c]-Padding*2-1),info.MathTouchKey,c==info.ImeCell || c==info.LeadCell);
                bool append=oldText!=null && previous.Widths[c]==Widths[c] && previous.Version==Version &&
                    previous.ViewWidth==ViewWidth &&
                    (appended || oldText.Plain && Texts[c].Plain && oldText.Default==Texts[c].Default &&
                    Texts[c].Text.Length>oldText.Text.Length &&
                    String.CompareOrdinal(Texts[c].Text,0,oldText.Text,0,oldText.Text.Length)==0);
                Slices[c]=session.FormatCell(info,cell,Texts[c],table,Math.Max(1,Widths[c]-Padding*2-1),
                    !raw && !table.Dirty && !table.PendingRemeasure && c!=info.ImeCell && c!=info.LeadCell,append ? oldSlices : null);
                PhysicalRows=Math.Max(PhysicalRows,Slices[c].Count);
            }
            PhysicalRows=Math.Max(1,PhysicalRows);
        }
    }

    internal sealed class TableToken {
        internal int Start, Length, TextStart;
        internal CellText Text;
        internal double Width, Height, Baseline;
        internal bool Break, Hidden;
    }
    internal sealed class TableProjection {
        internal readonly List<TableToken> Tokens=new List<TableToken>();
        internal readonly List<int> Map=new List<int>();
        internal readonly List<bool> Stop=new List<bool>();
        internal readonly int[] Reverse;
        internal List<int>[] SliceColumns;
        internal readonly string Source;
        internal TableProjection(LineInfo info, RowLayout row) {
            Source=info.Text; Reverse=new int[Source.Length+1]; for(int i=0;i<Reverse.Length;i++)Reverse[i]=-1;
            Map.Capacity=Source.Length+row.PhysicalRows*2+8;
            Tokens.Capacity=row.PhysicalRows*4+8;
            SliceColumns=new List<int>[row.Texts.Length];
            int imeSource=-1, imeColumn=-1;
            for (int r=0;r<row.PhysicalRows;r++) {
                double height=0, baseline=0;
                for (int c=0;c<row.Texts.Length;c++) if (r<row.Slices[c].Count) { CellSlice s=row.Slices[c][r]; height=Math.Max(height,s.Height); baseline=Math.Max(baseline,s.Baseline); }
                double top=r==0 ? TableRowPad : 0, bottom=r==row.PhysicalRows-1 ? TableRowPad : 0;
                int lastPresent=-1;
                for (int c=0;c<row.Texts.Length;c++) if (row.Texts[c]!=null && r<row.Slices[c].Count) lastPresent=c;
                bool tailMissing=false;
                for (int c=lastPresent+1;c<row.Texts.Length;c++) if (row.Texts[c]==null) { tailMissing=true; break; }
                double advance=row.Indent;
                int breakAt=-1;
                for (int c=0;c<row.Texts.Length;c++) {
                    CellText text=row.Texts[c]; bool present=text!=null && r<row.Slices[c].Count;
                    if (!present) { advance+=row.Widths[c]; continue; }
                    CellSlice slice=row.Slices[c][r];
                    int at=text.Map[slice.Start];
                    double extra=Math.Max(0,row.Widths[c]-row.Padding*2-slice.Width);
                    double left=row.Padding+(row.Align[c]==1 ? extra : row.Align[c]==2 ? extra/2 : 0);
                    int fillerAt=at;
                    if (r==0 && row.Raw && c<info.Cells.Count) { int ga=c==0 ? 0 : info.Cells[c-1].End; if (info.Cells[c].Start>ga) fillerAt=ga; }
                    Add(new TableToken { Length=1, Width=advance+left, Height=height+top+bottom, Baseline=baseline+top },fillerAt);
                    advance=0;
                    if (r==0 && c<info.Cells.Count) {
                        int a=c==0 ? 0 : info.Cells[c-1].End, b=info.Cells[c].Start;
                        Hidden(a,b,row.Raw);
                    }
                    if (SliceColumns[c]==null) SliceColumns[c]=new List<int>();
                    SliceColumns[c].Add(Map.Count);
                    if (slice.Length==0) {
                        Set(at,Map.Count);
                        Add(new TableToken { Length=1, Width=0 },at);
                    } else {
                        var token=new TableToken { Length=slice.Length,Text=text,TextStart=slice.Start };
                        token.Start=Map.Count; Tokens.Add(token);
                        for (int p=slice.Start;p<slice.Start+slice.Length;p++) {
                            int offset=text.Map[p];
                            if (text.IsPad(p)) { if (text.IsClosePad(p)) Set(offset,Map.Count); }
                            else if (!text.IsIme(p)) Set(offset,Map.Count);
                            if (text.ImeLength>0 && p==text.ImeStart+text.ImeLength-1) { imeSource=offset; imeColumn=Map.Count; }
                            Map.Add(offset);Stop.Add(!text.IsPad(p));
                        }
                        int endOffset=text.Map[slice.Start+slice.Length];
                        if (!text.IsIme(slice.Start+slice.Length) && !text.IsPad(slice.Start+slice.Length)) Set(endOffset,Map.Count);
                        if (c==lastPresent && c<row.Texts.Length-1 && !tailMissing && r+1<row.PhysicalRows) breakAt=endOffset;
                        else {
                            Add(new TableToken { Length=1 },endOffset);
                        }
                    }
                    if (text!=null && r==row.Slices[c].Count-1 && c==info.Cells.Count-1) Hidden(info.Cells[c].End,Source.Length,row.Raw);
                    advance=Math.Max(0,row.Widths[c]-left-slice.Width);
                    if (c==row.Texts.Length-1) {
                        Add(new TableToken { Length=1, Width=advance },text.Map[slice.Start+slice.Length]);
                        advance=0;
                    }
                    if (row.Raw && text!=null && r==row.Slices[c].Count-1 && c==row.Texts.Length-1 && info.Cells.Count>row.Texts.Length) Hidden(info.Cells[c].End,Source.Length,true);
                }
                if (tailMissing && advance>0) { Add(new TableToken { Length=1, Width=advance },Source.Length); advance=0; }
                if (r+1<row.PhysicalRows) Add(new TableToken { Length=1,Break=true },breakAt>=0 ? breakAt : Source.Length);
            }
            // AvalonEdit excludes the terminal visual column from GetRelativeOffset, so rendered rows map it to the last cell's text end.
            int lastStop=Source.Length;
            if (!row.Raw && info.Cells!=null && info.Cells.Count>0 && row.Texts.Length>0) lastStop=info.Cells[Math.Min(info.Cells.Count,row.Texts.Length)-1].End;
            if (!row.Raw && lastStop>=0 && lastStop<Reverse.Length && Reverse[lastStop]<0) {
                Set(lastStop,Map.Count);
                Add(new TableToken { Length=1, Width=0 },lastStop);
            }
            Map.Add(lastStop);Stop.Add(true);
            Set(lastStop,Map.Count-1);
            if (imeSource>=0 && imeSource<Reverse.Length && Reverse[imeSource]<0) Reverse[imeSource]=imeColumn;
            int next=Map.Count-1;
            for (int p=Reverse.Length-1;p>=0;p--) { if (Reverse[p]<0) Reverse[p]=next; else next=Reverse[p]; }
            if (!row.Raw && info.Cells!=null && info.Cells.Count>row.Texts.Length && lastStop>=0 && lastStop<Reverse.Length && Reverse[lastStop]>=0) {
                int clampColumn=Reverse[lastStop];
                for (int p=lastStop+1;p<Reverse.Length;p++) Reverse[p]=clampColumn;
            }
            if (!row.Raw && info.Cells!=null) for (int c=0;c<info.Cells.Count && c<row.Texts.Length;c++) {
                int from=info.Cells[c].End;
                int to=c+1<info.Cells.Count ? info.Cells[c+1].Start : Source.Length;
                if (from<0 || from>=Reverse.Length) continue;
                int column=Reverse[from];
                if (column<0) continue;
                int pipe=from;
                while (pipe<to && pipe<Source.Length && Source[pipe]!='|') pipe++;
                for (int p=from+1;p<=pipe && p<Reverse.Length;p++) Reverse[p]=column;
            }
            for (int c=0;c<row.Texts.Length;c++) {
                if (row.Texts[c]==null || SliceColumns[c]==null || row.Slices[c]==null) continue;
                List<int> columns=SliceColumns[c];List<CellSlice> slices=row.Slices[c];
                for (int r=0;r+1<slices.Count && r+1<columns.Count;r++) {
                    int boundary=slices[r].Start+slices[r].Length;
                    if (boundary!=slices[r+1].Start) continue;
                    if (row.Texts[c].IsIme(boundary)) continue;
                    int offset=row.Texts[c].Map[boundary];
                    if (offset<0 || offset>=Reverse.Length) continue;
                    int column=columns[r+1];
                    for (int p=boundary;p<slices[r+1].Start+slices[r+1].Length && row.Texts[c].IsPad(p);p++) column++;
                    if (column>=Map.Count-1 || Map[column]!=offset) continue;
                    Reverse[offset]=column;
                }
            }
        }
        internal bool IsStop(int column) { return column>=0 && column<Stop.Count && Stop[column]; }
        void Set(int source, int column) { if(source>=0 && source<Reverse.Length && Reverse[source]<0)Reverse[source]=column; }
        void Add(TableToken token,int source) { token.Start=Map.Count; Tokens.Add(token); Map.Add(source); Stop.Add(true); }
        void Hidden(int a,int b,bool raw) {
            if (!raw || b<=a) return;
            var token=new TableToken {Start=Map.Count,Length=b-a,Hidden=true}; Tokens.Add(token);
            for(int p=a;p<b;p++) { Set(p,Map.Count); Map.Add(p); Stop.Add(true); }
        }
    }
    internal sealed class TableRowElement : VisualLineElement {
        readonly TableProjection projection;
        internal readonly RowLayout Row;
        internal readonly LineInfo Info;
        internal TableRowElement(LineInfo info,RowLayout row) : this(info,row,ProjectionOf(info,row)) { row.FirstColumn=projection.Reverse[0]+1; }
        static TableProjection ProjectionOf(LineInfo info,RowLayout row) {
            if (row.Projection==null) row.Projection=new TableProjection(info,row);
            return row.Projection;
        }
        TableRowElement(LineInfo info,RowLayout row,TableProjection projection) : base(projection.Map.Count-1,info.Text.Length) { this.projection=projection;Row=row;Info=info; }
        internal IList<TableToken> Tokens { get { return projection.Tokens; } }
        public override int GetVisualColumn(int offset) { return VisualColumn+projection.Reverse[Math.Max(0,Math.Min(DocumentLength,offset-RelativeTextOffset))]; }
        public override int GetRelativeOffset(int column) { return RelativeTextOffset+projection.Map[Math.Max(0,Math.Min(VisualLength,column-VisualColumn))]; }
        internal int StartColumn(int relative) { return projection.Reverse[Math.Max(0,Math.Min(DocumentLength,relative))]; }
        internal bool HasStop(int source) {
            if (source<0 || source>DocumentLength) return false;
            if (Session.ClampEscapedPipe(projection.Source,source)!=source) return false;
            int at=projection.Reverse[source];
            if (at<0 || at>VisualLength || !projection.IsStop(at)) return false;
            if (projection.Map[at]==source) return StopsAt(projection.Source,source,CaretPositioningMode.Normal);
            if (source+1<=DocumentLength && projection.Map[at]==source+1 && Session.ClampEscapedPipe(projection.Source,source+1)!=source+1)
                return StopsAt(projection.Source,source,CaretPositioningMode.Normal);
            return false;
        }
        static bool StopsAt(string text,int offset,CaretPositioningMode mode) {
            if (offset<=0 || offset>=text.Length) return true;
            char before=text[offset-1], after=text[offset];
            if (char.IsSurrogatePair(before,after)) return false;
            if (mode==CaretPositioningMode.EveryCodepoint) return true;
            return !IsCombiningMark(text,offset);
        }
        internal static bool IsCombiningMark(string text,int index) {
            char c=text[index];
            UnicodeCategory category=char.IsHighSurrogate(c) && index+1<text.Length && char.IsLowSurrogate(text[index+1])
                ? CharUnicodeInfo.GetUnicodeCategory(text,index) : char.GetUnicodeCategory(c);
            return category==UnicodeCategory.NonSpacingMark || category==UnicodeCategory.SpacingCombiningMark || category==UnicodeCategory.EnclosingMark;
        }
        internal static int NextCodePoint(string text,int index) {
            return index+1<text.Length && char.IsSurrogatePair(text[index],text[index+1]) ? index+2 : index+1;
        }
        internal static int PrevCodePoint(string text,int index) {
            int prev=index-1;
            if (prev>0 && char.IsSurrogatePair(text[prev-1],text[prev])) prev--;
            return prev;
        }
        internal int NextStop(int from) {
            for (int source=Math.Max(0,from);source<=DocumentLength;source++)
                if (source>from && HasStop(source)) return source;
            return -1;
        }
        internal int PrevStop(int from) {
            for (int source=Math.Min(DocumentLength,from);source>=0;source--)
                if (source<from && HasStop(source)) return source;
            return -1;
        }
        internal enum WordClass { Space, Word, Symbol }
        internal static WordClass ClassifyAt(string text,int index) {
            char c=text[index];
            if (char.IsHighSurrogate(c) && index+1<text.Length && char.IsLowSurrogate(text[index+1])) {
                UnicodeCategory cat=CharUnicodeInfo.GetUnicodeCategory(text,index);
                if (cat==UnicodeCategory.SpaceSeparator) return WordClass.Space;
                if (cat==UnicodeCategory.UppercaseLetter || cat==UnicodeCategory.LowercaseLetter || cat==UnicodeCategory.TitlecaseLetter ||
                    cat==UnicodeCategory.ModifierLetter || cat==UnicodeCategory.OtherLetter || cat==UnicodeCategory.DecimalDigitNumber)
                    return WordClass.Word;
                return WordClass.Symbol;
            }
            if (char.IsWhiteSpace(c)) return WordClass.Space;
            if (char.IsLetterOrDigit(c) || c == '_') return WordClass.Word;
            return WordClass.Symbol;
        }
        int CellWordStep(int cell, int from, LogicalDirection direction, CaretPositioningMode mode) {
            if (Info.Cells == null || cell < 0 || cell >= Info.Cells.Count) return -1;
            Cell range = Info.Cells[cell];
            if (range.Start >= range.End) return -1;
            CellText ct = Row != null && Row.Texts != null && cell < Row.Texts.Length ? Row.Texts[cell] : null;
            if (ct == null || ct.Text == null || ct.Text.Length == 0 || ct.Map == null || ct.Map.Length <= ct.Text.Length) return -1;
            string text = ct.Text;
            int len = text.Length;
            bool forward = direction == LogicalDirection.Forward;
            if (forward && from >= range.End) return -1;
            if (!forward && from <= ct.Map[0]) return -1;
            int vis;
            if (from > ct.Map[len]) vis = !forward && (mode == CaretPositioningMode.WordBorder || mode == CaretPositioningMode.WordBorderOrSymbol) ? len + 1 : len;
            else {
                vis = 0;
                while (vis < len && ct.Map[vis] < from) vis++;
                if (forward && ct.Map[vis] > from) vis--;
            }
            int step = forward ? 1 : -1;
            for (int pos = vis + step; pos >= 0 && pos <= len; pos += step) {
                if (pos < len && ct.IsPad(pos)) continue;
                if (!StopsAt(text, pos, mode)) continue;
                if (pos == 0 || pos == len) {
                    int edgeOffset = ct.Map[pos];
                    if (Session.ClampEscapedPipe(Info.Text, edgeOffset) != edgeOffset) edgeOffset--;
                    if (forward ? edgeOffset > from : edgeOffset < from) return edgeOffset;
                    continue;
                }
                int left = PrevCodePoint(text, pos);
                while (left > 0 && (ct.IsPad(left) || IsCombiningMark(text, left))) left = PrevCodePoint(text, left);
                if (ct.IsPad(left)) {
                    int edgeOffset = ct.Map[pos];
                    if (Session.ClampEscapedPipe(Info.Text, edgeOffset) != edgeOffset) edgeOffset--;
                    if (forward ? edgeOffset > from : edgeOffset < from) return edgeOffset;
                    continue;
                }
                WordClass before = ClassifyAt(text, left);
                WordClass after = ClassifyAt(text, pos);
                bool stop;
                if (mode == CaretPositioningMode.WordBorder || mode == CaretPositioningMode.WordBorderOrSymbol)
                    stop = before != after;
                else
                    stop = before != after && after != WordClass.Space;
                if (!stop) continue;
                int offset = ct.Map[pos];
                if (Session.ClampEscapedPipe(Info.Text, offset) != offset) offset--;
                if (forward ? offset > from : offset < from) return offset;
            }
            return -1;
        }
        internal int NextWordStop(int from) {
            int cell = OwningCellAt(Info.Cells, from);
            if (cell < 0) return -1;
            return CellWordStep(cell, from, LogicalDirection.Forward, CaretPositioningMode.WordStart);
        }
        internal int PrevWordStop(int from) {
            int cell = OwningCellAt(Info.Cells, from);
            if (cell < 0) return -1;
            return CellWordStep(cell, from, LogicalDirection.Backward, CaretPositioningMode.WordStart);
        }
        internal static int CellAt(LineInfo info,int relative) {
            if (info==null) return -1;
            return OwningCellAt(info.Cells,relative);
        }
        internal bool IsSoftWrapEnd(int relative) {
            int cell=CellAt(Info,relative);
            if (cell<0 || cell>=Row.Slices.Length || Row.Slices[cell]==null) return false;
            int index=TextIndexOf(cell,relative);
            for (int slice=0;slice+1<Row.Slices[cell].Count;slice++)
                if (IsSoftWrapEnd(cell,slice,index)) return true;
            return false;
        }
        internal bool IsSoftWrapEnd(int cell,int slice,int index) {
            List<CellSlice> slices=Row.Slices[cell];
            return slice+1<slices.Count && index==slices[slice].Start+slices[slice].Length && index==slices[slice+1].Start;
        }
        internal int HitCell(VisualLine visual,RowLayout row,int cell,Point point) {
            int glyphIndex;
            return HitCellCore(visual,row,cell,point,out glyphIndex);
        }
        internal int HitCellCore(VisualLine visual,RowLayout row,int cell,Point point,out int glyphIndex) {
            glyphIndex=-1;
            if (row==null || row.Texts==null || row.Slices==null || cell<0 || cell>=row.Texts.Length || cell>=row.Slices.Length) return 0;
            CellText text=row.Texts[cell];
            if (text==null || text.Text.Length==0) return text==null ? 0 : text.Map[0];
            if (!RowAligned(visual,row)) return text.Map[0];
            List<CellSlice> slices=row.Slices[cell];
            if (slices==null || slices.Count==0) return text.Map[0];
            int slice=0;
            for (int r=0;r<visual.TextLines.Count && r<slices.Count;r++) {
                slice=r;
                if (point.Y<visual.GetTextLineVisualYPosition(visual.TextLines[r],VisualYPosition.LineBottom)) break;
            }
            CellSlice part=slices[slice];
            int column=SliceColumn(cell,slice);
            TextLine own=visual.GetTextLine(Math.Max(0,column));
            double x=Math.Max(point.X,0);
            // WPF TextLine hit indices are relative to the paragraph, not the wrapped slice.
            int hit=visual.GetVisualColumn(own,x,false);
            int within=hit-column;
            int at=part.Start+Math.Max(0,Math.Min(part.Length,within));
            if (at>part.Start && text.IsBreak(at-1)) at--;
            int effectiveLen=part.Length>0 && text.IsBreak(part.Start+part.Length-1) ? part.Length-1 : part.Length;
            CharacterHit ch=own.GetCharacterHitFromDistance(x);
            int glyphWithin=ch.FirstCharacterIndex-column;
            if (glyphWithin>=0 && glyphWithin<effectiveLen &&
                !(ch.TrailingLength>0 && x>=visual.GetTextLineVisualXPosition(own,ch.FirstCharacterIndex+ch.TrailingLength))) {
                int candidate=part.Start+glyphWithin;
                if (!text.IsPad(candidate) && !text.IsBreak(candidate)) glyphIndex=candidate;
            }
            return text.Map[Math.Min(at,text.Map.Length-1)];
        }
        internal static bool RowAligned(VisualLine visual,RowLayout row) {
            return visual!=null && row!=null && visual.TextLines!=null && visual.TextLines.Count==row.PhysicalRows;
        }
        internal int TextIndexOf(int cell,int source) {
            if (Row==null || Row.Texts==null || Info==null || Info.Cells==null || cell<0 || cell>=Row.Texts.Length || cell>=Info.Cells.Count) return -1;
            CellText text=Row.Texts[cell];
            if (text==null) return -1;
            Cell range=Info.Cells[cell];
            if (source<range.Start || source>range.End) return -1;
            if (text.ImeLength>0 && source==text.Map[text.ImeStart]) return text.ImeStart+text.ImeLength;
            if (source==range.End) return text.Text.Length;
            int next=-1;
            for (int p=0;p<=text.Text.Length;p++) {
                if (text.Map[p]<source || (text.IsPad(p) && !text.IsClosePad(p))) continue;
                if (next<0) next=p;
                if (text.Map[p]==source && !text.IsBreak(p)) return p;
            }
            return next;
        }
        internal double KeyboardPad(int sourceStart) {
            int cell=CellAt(Info,sourceStart);
            CellText text=Row.Texts!=null && cell>=0 && cell<Row.Texts.Length ? Row.Texts[cell] : null;
            if (text==null) return 0;
            for (int p=0;p<text.Text.Length;p++) {
                if (!text.IsPad(p) || text.Map[p]!=sourceStart) continue;
                return text.Properties[p].FontRenderingEmSize*KeyboardPadEm;
            }
            return 0;
        }
        internal double CellX(VisualLine visual,int cell,int slice,int textIndex) {
            if (Row==null || Row.Slices==null || cell<0 || cell>=Row.Slices.Length) return 0;
            List<CellSlice> slices=Row.Slices[cell];
            if (slices==null || slices.Count==0) return 0;
            slice=Math.Max(0,Math.Min(slices.Count-1,slice));
            int column=SliceColumn(cell,slice);
            int within=Math.Max(0,Math.Min(slices[slice].Length,textIndex-slices[slice].Start));
            TextLine own=visual.GetTextLine(Math.Max(0,column));
            return visual.GetTextLineVisualXPosition(own,column+within);
        }
        internal int CellIndexAt(VisualLine visual,int cell,int slice,double x) {
            if (Row==null || Row.Slices==null || cell<0 || cell>=Row.Slices.Length) return 0;
            List<CellSlice> slices=Row.Slices[cell];
            if (slices==null || slices.Count==0) return 0;
            slice=Math.Max(0,Math.Min(slices.Count-1,slice));
            int column=SliceColumn(cell,slice);
            TextLine own=visual.GetTextLine(Math.Max(0,column));
            int hit=visual.GetVisualColumn(own,Math.Max(x,0),false);
            int within=Math.Max(0,Math.Min(slices[slice].Length,hit-column));
            return slices[slice].Start+within;
        }
        int SliceColumn(int cell,int slice) {
            int column=VisualColumn;
            if (projection.SliceColumns!=null && cell>=0 && cell<projection.SliceColumns.Length && projection.SliceColumns[cell]!=null && slice>=0 && slice<projection.SliceColumns[cell].Count)
                column=VisualColumn+projection.SliceColumns[cell][slice];
            return Math.Min(column,VisualColumn+VisualLength);
        }
        internal int SliceStartColumn(int cell,int slice) {
            if (projection.SliceColumns==null || cell<0 || cell>=projection.SliceColumns.Length) return -1;
            List<int> columns=projection.SliceColumns[cell];
            if (columns==null || slice<0 || slice>=columns.Count) return -1;
            return Math.Min(VisualColumn+columns[slice],VisualColumn+VisualLength);
        }
#if PROBES
        internal string DebugMap() {
            var sb=new System.Text.StringBuilder();
            sb.Append("elemVC=").Append(VisualColumn).Append(" visualLen=").Append(VisualLength).Append(" docLen=").Append(DocumentLength).Append(" map=");
            for(int i=0;i<projection.Map.Count;i++) { int s=projection.Map[i]; sb.Append(i).Append("->").Append(s).Append(s>=0 && s<projection.Reverse.Length && projection.Reverse[s]==i ? "*" : "").Append(' '); }
            sb.Append("tokens=");
            foreach(TableToken t in projection.Tokens) sb.Append('[').Append(t.Start).Append('+').Append(t.Length).Append(t.Break ? "B" : t.Hidden ? "H" : t.Text!=null ? "T" : "S").Append(']');
            return sb.ToString();
        }
        internal bool CellHasImage(int cell) {
            CellText text=Row.Texts!=null && cell>=0 && cell<Row.Texts.Length ? Row.Texts[cell] : null;
            return text!=null && text.HasImage;
        }
        internal int CellFormulas(int cell) {
            CellText text=Row.Texts!=null && cell>=0 && cell<Row.Texts.Length ? Row.Texts[cell] : null;
            return text==null || text.MathVisuals==null ? 0 : text.MathVisuals.Length;
        }
        internal double CellSliceHeight(int cell) {
            List<CellSlice> slices=Row.Slices!=null && cell>=0 && cell<Row.Slices.Length ? Row.Slices[cell] : null;
            return slices==null || slices.Count==0 ? 0 : slices[0].Height;
        }
        internal double CellSliceWidth(int cell) {
            List<CellSlice> slices=Row.Slices!=null && cell>=0 && cell<Row.Slices.Length ? Row.Slices[cell] : null;
            return slices==null || slices.Count==0 ? 0 : slices[0].Width;
        }
#endif
        public override TextRun CreateTextRun(int column,ITextRunConstructionContext context) {
            int at=column-VisualColumn, lo=0, hi=projection.Tokens.Count-1;
            while(lo<hi) { int middle=(lo+hi+1)/2; if(projection.Tokens[middle].Start<=at)lo=middle;else hi=middle-1; }
            TableToken token=projection.Tokens[lo]; int delta=at-token.Start;
            if(token.Break)return new TextEndOfLine(1);
            if(token.Hidden)return new TextHidden(token.Length-delta);
            if(token.Text==null)return new TableSpaceRun(TextRunProperties,token.Width,token.Height,token.Baseline);
            int index=token.TextStart+delta, count=token.Length-delta;
            if(token.Text.IsBreak(index))return new TextEndOfLine(1);
            if(token.Text.IsImage(index))return token.Text.ImageRun(index,token.Text.Properties[index]);
            if(token.Text.IsMath(index))return token.Text.MathRun(index,token.Text.Properties[index]);
            if(token.Text.IsPad(index))return token.Text.PadRun(index,token.Text.Properties[index]);
            TextRunProperties properties=token.Text.Properties[index]; int length=1;
            while(length<count && token.Text.Properties[index+length]==properties && !token.Text.IsBreak(index+length) && !token.Text.IsImage(index+length) && !token.Text.IsMath(index+length) && !token.Text.IsPad(index+length))length++;
            return new TextCharacters(token.Text.Text,index,length,properties);
        }
        public override int GetNextCaretPosition(int column,LogicalDirection direction,CaretPositioningMode mode) {
            // Wrapped cells can interleave visual stops from different cells without changing their source order.
            int rel=column-VisualColumn;
            if (direction==LogicalDirection.Forward && rel>=VisualLength) return -1;
            if (direction==LogicalDirection.Backward && rel<=0) return -1;
            // AvalonEdit caret revalidation can ask for the canonical stop from a filler at the same source offset.
            int from=rel<0 ? 0 : rel>VisualLength ? DocumentLength : projection.Map[rel];
            if (mode!=CaretPositioningMode.Normal && mode!=CaretPositioningMode.EveryCodepoint) {
                if (Info.Cells==null || Info.Cells.Count==0) return -1;
                int cell=OwningCellAt(Info.Cells,from);
                int cellCount=!Row.Raw && Row.Texts!=null && Row.Texts.Length>0 ? Math.Min(Info.Cells.Count,Row.Texts.Length) : Info.Cells.Count;
                if (cell<0 || cell>=cellCount) {
                    int firstStart,firstEnd,lastStart,lastEnd;
                    CellBounds(Info.Cells,0,out firstStart,out firstEnd);
                    CellBounds(Info.Cells,cellCount-1,out lastStart,out lastEnd);
                    if (direction==LogicalDirection.Forward && from<firstStart) cell=0;
                    else if (direction==LogicalDirection.Backward && from>lastEnd) cell=cellCount-1;
                    else return -1;
                }
                int targetSource=CellWordStep(cell,from,direction,mode);
                if (targetSource<0 || targetSource>DocumentLength) return -1;
                int at=projection.Reverse[targetSource];
                if (at<0 || at>VisualLength || !projection.IsStop(at)) return -1;
                bool matches=projection.Map[at]==targetSource ||
                    (targetSource+1<=DocumentLength && projection.Map[at]==targetSource+1 &&
                     Session.ClampEscapedPipe(projection.Source,targetSource+1)!=targetSource+1);
                if (!matches) return -1;
                if (direction==LogicalDirection.Forward ? at>rel : at<rel) return VisualColumn+at;
                return -1;
            }
            int stepOffset=direction==LogicalDirection.Forward ? 1 : -1;
            for(int source=from;source>=0 && source<=DocumentLength;source+=stepOffset) {
                int at=projection.Reverse[source];
                if (at<0 || at>VisualLength || projection.Map[at]!=source || !projection.IsStop(at))continue;
                if (source==from && rel>=0 && rel<=VisualLength && (direction==LogicalDirection.Forward ? at<=rel : at>=rel))continue;
                if (StopsAt(projection.Source,source,mode)) return VisualColumn+at;
            }
            return -1;
        }
    }
    internal sealed class TableSpaceRun : InvisibleRun {
        readonly double width,height,baseline;
        internal TableSpaceRun(TextRunProperties properties,double width,double height,double baseline) : base(properties,height) { this.width=width; this.height=height; this.baseline=baseline; }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) { return new TextEmbeddedObjectMetrics(width,height,baseline); }
    }

    internal enum EditOrigin {
        Backspace,
        Delete,
        WordBackspace,
        WordDelete,
        Cut,
        Typing,
        Paste,
        DateTime,
        ImeStartComposition
    }

    internal enum GuardOutcome {
        PassThrough,
        Applied,
        Refused
    }

    internal sealed partial class Session : IDisposable {
        internal readonly SourceEditor Editor;
        internal readonly TextView View;
        internal Settings Options;
        bool markersWereHidden;
        string imageLabel = "[이미지: ";
        internal Palette Colors;
        internal readonly TextDocument Document;
        internal TextFormatter Formatter;
        internal TextRunProperties[] CellDefaults;
        readonly CellSlice[] numberMetrics=new CellSlice[2];
        bool fastNumbers;
        TextFormattingMode formatterMode;
        readonly BlockCache blocks;
        internal BlockCache BlocksCache { get { return blocks; } }
        readonly Dictionary<DocumentLine, LineInfo> lines = new Dictionary<DocumentLine, LineInfo>();
        DocumentLine previousRowLine;
        RowLayout previousRow;
        readonly LinkedList<TableLayout> tables = new LinkedList<TableLayout>();
        GlyphMeasure glyphs;
        ImageCache images;
        string glyphFamily, imageBase;
        double glyphSize;
        double lastRowParagraphWidth;
        DispatcherOperation widthRedraw,formatterRedraw;
        readonly DispatcherTimer tableIdle;
        DispatcherOperation tableWork;
        BlockState changeState;
        int changeLineNumber, changeOldLineCount;
        bool changeStateKnown, changeMultiline;
        string changeFenceInfo;
        readonly MarkerGenerator markers;
        readonly StrutGenerator struts;
        readonly LazyQuoteGenerator lazyQuotes;
        readonly FillGenerator fill;
        readonly MarkdownTransformer transformer;
        readonly LiveCodeHighlight codeColors;
        readonly BlockRenderer renderer;
        readonly LiveTableSelectionLayer selection;
        readonly KeyboardBoxLayer keyboardLayer;
        readonly double oldHeight;
        readonly bool oldRectangularSelection;
        VisualLine[] visible = new VisualLine[0];
        readonly List<VisualLine> rawVisualLines = new List<VisualLine>();
        int caretLine, selectionStart, selectionEnd;
        int tableVerticalColumn=-1;
        double tableVerticalX;
        bool tableVerticalMove;
        int activeOffset;
        int lastActiveLine;
        bool frozen, pressFromMouse, scrolling;
        DispatcherTimer releaseTimer;
        bool disposed, finishingInput;
        ToolTip linkTip;
        string linkTipText;
        int hoverOffset=-1;
        bool hoverCtrl,hoverReadOnly,hasHoverPoint;
        Point hoverPoint;
        bool linkCursorSet;
        bool linkHand;
        bool tocHand;
        object oldLinkCursor;
#if PROBES
        internal int LinkHoverChecks;
        internal Func<bool> PointerHeldProbe;
#endif
        internal TocData Toc;
        internal bool TocSeen;
        internal sealed class FootnoteEntry {
            internal int LineNumber;
            internal int LinkLineNumber;
            internal string LinkDestination;
            internal int BodyStart, BodyEnd;
            internal int FirstReference=-1;
        }
        Dictionary<string,FootnoteEntry> footnotes;
        object footnotesVersion;
        bool footnotesScanning, referenceIndexRequested;
        string pendingFootnoteId;
        bool pendingFootnoteNote, pendingFootnoteReturn;
        Action<int> pendingFootnoteCompleted;
        object pendingFootnoteVersion;
        int pendingFootnoteCaret, pendingFootnoteSelectionStart, pendingFootnoteSelectionLength;
        internal event Action<int> TocJump;
        internal event Action<DocumentChangeEventArgs> Edited;
        int codeCopyFirst=-1,codeCopyLast=-1,codeCopyOpener=-1;
        bool codeCopyOnIcon;
        int codeCopyFlash=-1,codeCopyRequest;
        DispatcherTimer codeCopyTimer;
        internal int CodeCopyOpener { get { return codeCopyOpener; } }
        internal bool CodeCopyOnIcon { get { return codeCopyOnIcon; } }
        internal bool CodeCopyCheck { get { return codeCopyFlash >= 0 && codeCopyFlash == codeCopyOpener; } }
        Dictionary<string,string> referenceDestinations;
        internal HashSet<string> referenceCapture;
        object referenceDestinationsVersion;
        int referenceIdsGeneration;
        DispatcherOperation referenceScan;
        DispatcherTimer referenceIdle;
        bool referenceLookupSeen, referenceEditMayChange, referenceIndexWasCurrent;
        const int PromptReferenceScanLimit = 4096;
        const int ShortcutReferenceLimit = 1048576;
        bool gapUpdate, gapTrail;
        string gapNewline;
        TextDocument gapDocument;
        bool setextGapUpdate;
        string setextGapNewline;
        TextDocument setextGapDocument;
        TextDocument dashTypingDocument, dashRuleDocument;
        ICSharpCode.AvalonEdit.Document.ITextSourceVersion dashTypingVersion;
        int dashTypingLine, dashTypingCount, dashRuleOffset, dashRuleLine;
        bool dashRuleUpdate, dashRuleInput, dashRuleChanging, dashRuleReplacing, dashUndoRule;
        TextDocument ruleTypingDocument;
        ICSharpCode.AvalonEdit.Document.ITextSourceVersion ruleTypingVersion;
        int ruleTypingLine, ruleTypingOffset;
        string ruleTypingText;
        bool ruleTypingInput, ruleTypingChanging;
        bool closeSpaceArm, closeSpacePending;
        int closeSpaceArmStart, closeSpaceArmEnd, closeSpaceStart, closeSpaceEnd, closeSpaceCaret;
        string closeSpaceArmMarkers, closeSpaceMarkers, closeSpaceSpaces;
        int closeWordCaret = -1;
        TextDocument closeWordDocument;
        ICSharpCode.AvalonEdit.Document.ITextSourceVersion closeWordVersion;
        int closeEndCaret = -1;
        readonly List<string> closeEndMarkers = new List<string>();
        TextDocument closeEndDocument;
        ICSharpCode.AvalonEdit.Document.ITextSourceVersion closeEndVersion;
        string[] closeSpaceArmEnded;
        System.Windows.Interop.HwndSource compositionSource;
        DispatcherOperation compositionWork,layoutWork,compositionReapply;
        bool compositionFrame;
        bool compositionLive;
        int compositionEpoch,layoutGeneration,compositionAppliedGeneration;
#if PROBES
        internal long CompositionCallbacks,InputLayoutPasses;
        internal int PendingCompositionWork { get { return (compositionWork==null ? 0 : 1)+(compositionFrame ? 1 : 0); } }
#endif

        internal event Action<string> LinkActivated;
        internal bool IsDisposed { get { return disposed; } }
#if PROBES
        internal static int LiveHandlerSets;
        internal int[] StabilityCounts() {
            int metrics=0,metricCharacters=0,shapes=0,shapeCharacters=0,hot=0;
            foreach (TableLayout table in tables) {
                metrics+=table.Metrics.Count;metricCharacters+=table.MetricCharacters;
                shapes+=table.Shapes.Count;shapeCharacters+=table.ShapeCharacters;hot+=table.HotRows.Count;
            }
            return new[] {lines.Count,tables.Count,metrics,metricCharacters,shapes,shapeCharacters,hot,
                View.ElementGenerators.Count,View.LineTransformers.Count,View.BackgroundRenderers.Count,
                Document.LineTrackers.Count,PendingCompositionWork,LiveCompositionGeometry.BaselineCacheCount};
        }
#endif

        internal sealed class TaskTag {
            internal DocumentLine Line;
            internal int Column;
        }

        const int TableIdleMilliseconds = 500;

        internal Session(SourceEditor editor, Settings options) {
            Editor = editor;
            View = editor.TextArea.TextView;
            Options = options;
            Toc = options.Toc;
            markersWereHidden = options.HideMarkers;
            imageLabel = ImageLabelOf(options);
            attachedSessions.Add(this);
            oldRectangularSelection = Editor.Options.EnableRectangularSelection;
            Editor.Options.EnableRectangularSelection = !options.HideMarkers;
            Colors = new Palette(options.Dark, options.TextColor);
            CellDefaults=new TextRunProperties[] {new CellProperties(options,Colors,false),new CellProperties(options,Colors,true)};
            Document = editor.Document;
            formatterMode=TextOptions.GetTextFormattingMode(editor);
            Formatter = TextFormatter.Create(formatterMode);
            fastNumbers=formatterMode==TextFormattingMode.Ideal && !CultureInfo.CurrentCulture.TextInfo.IsRightToLeft;
            oldHeight = View.LineHeight;
            View.LineHeight = double.NaN;
            tableIdle = new DispatcherTimer(DispatcherPriority.Background, View.Dispatcher);
            tableIdle.Interval = TimeSpan.FromMilliseconds(TableIdleMilliseconds);
            tableIdle.Tick += TableIdle;
            blocks = new BlockCache(Document);
            blocks.Rebuilt += DocumentRebuilt;
            mathSections = new RenderedFoldIndex(Document);
            glyphs = new GlyphMeasure(new FontFamily(options.Family), options.FontSize);
            glyphFamily = options.Family;
            glyphSize = options.FontSize;
            imageBase = options.BaseDirectory;
            images = new ImageCache(this);
            ReadActive(out caretLine, out selectionStart, out selectionEnd);
            activeOffset = Editor.TextArea.Caret.Offset;
            lastActiveLine = caretLine;
            struts = new StrutGenerator(this);
            markers = new MarkerGenerator(this);
            lazyQuotes = new LazyQuoteGenerator(this);
            transformer = new MarkdownTransformer(this);
            renderer = new BlockRenderer(this);
            View.ElementGenerators.Insert(0, struts);
            View.ElementGenerators.Insert(1, lazyQuotes);
            View.ElementGenerators.Insert(2, markers);
            fill = new FillGenerator(this);
            View.ElementGenerators.Add(fill);
            View.LineTransformers.Add(transformer);
            codeColors = new LiveCodeHighlight(ResolveFenceLanguage, delegate { return Options.Dark; });
            View.LineTransformers.Add(codeColors);
            View.BackgroundRenderers.Add(renderer);
            selection = LiveTableSelectionLayer.Install(Editor.TextArea);
            keyboardLayer = new KeyboardBoxLayer(this, renderer);
            View.InsertLayer(keyboardLayer, KnownLayer.Selection, LayerInsertionPosition.Below);
            Document.Changing += DocumentChanging;
            Document.Changed += DocumentChanged;
            Document.UpdateFinished += DocumentUpdateFinished;
            View.SizeChanged += ViewSizeChanged;
            Editor.TextArea.Caret.PositionChanged += ActiveChanged;
            Editor.TextArea.SelectionChanged += ActiveChanged;
            Editor.TextArea.AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(ResetTableVerticalOnClick),true);
            Editor.TextArea.PreviewMouseLeftButtonDown += CodeCopyMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown += HtmlTableMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown += TextAreaPreviewMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonUp += TextAreaPreviewMouseUp;
            Editor.TextArea.PreviewMouseMove += TableCaretDrag;
            Editor.TextArea.PreviewMouseMove += WordCaretDrag;
            Editor.TextArea.LostMouseCapture += TextAreaLostMouseCapture;
            Editor.TextArea.PreviewKeyDown += TextAreaKeyInput;
            Editor.TextArea.PreviewTextInput += TextAreaKeyInput;
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,DetailsArrowNavigation);
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,HeaderLineEnd);
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,TableCaretNavigation);
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,HiddenRunLeft);
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,DocumentStartHome);
            CommandManager.AddPreviewExecutedHandler(Editor.TextArea,GuardedCommandExecuted);
            Editor.TextArea.TextEntering += GuardedTextEntering;
            Editor.TextArea.TextEntering += HiddenCloseTypingEntering;
            Editor.TextArea.TextEntering += HiddenCloseSpaceEntering;
            Editor.TextArea.TextEntering += GuardedCaretEntering;
            Editor.TextArea.TextEntering += TableGapEntering;
            Editor.TextArea.PreviewMouseLeftButtonDown += MermaidMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown += FenceRowMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown += MathEndMouseDown;
            Editor.TextArea.TextEntering += RuleTypingEntering;
            Editor.TextArea.TextEntering += DashRuleEntering;
            Editor.TextArea.TextEntering += SetextRuleEntering;
            Editor.TextArea.TextEntering += FenceEnterEntering;
            Editor.PreviewKeyDown += GuardedPreviewKeyDown;
            Editor.TextArea.TextEntered += TableGapEntered;
            Editor.TextArea.TextEntered += HiddenCloseSpaceEntered;
            Editor.TextArea.TextEntered += DashRuleEntered;
            Editor.TextArea.TextEntered += SetextRuleEntered;
            Editor.CaretGuardChangedForTable = CaretGuardChanged;
            Editor.CellClamp = ClampCommitOffset;
            Editor.CommitTextInserter = InsertGuardedImeCommit;
            Editor.GuardedSelectionClear = ClearSelectionForImeGuarded;
            Editor.RectangleEditSession = this;
            Editor.PressHandledElsewhere = PressClaimed;
            Editor.TableOffsetAt = TableOffsetAtPoint;
            AttachTableCaret();
            Editor.DocumentChanged += EditorDocumentChanged;
            View.VisualLineConstructionStarting += VisualLineConstructionStarting;
            View.VisualLinesChanged += VisualLinesChanged;
            Editor.TextArea.TextEntered += InputCompleted;
            TextCompositionManager.AddPreviewTextInputStartHandler(Editor.TextArea,CompositionUpdated);
            TextCompositionManager.AddPreviewTextInputUpdateHandler(Editor.TextArea,CompositionUpdated);
            Editor.Loaded += CompositionLoaded;
            Editor.Unloaded += CompositionUnloaded;
            PresentationSource.AddSourceChangedHandler(Editor, CompositionSourceChanged);
            View.LayoutUpdated += ViewLayoutUpdated;
            View.ScrollOffsetChanged += ViewScrollOffsetChanged;
            View.PreviewMouseMove += LinkMouseMove;
            View.PreviewMouseUp += LinkMouseUp;
            View.MouseLeave += LinkMouseLeave;
            Editor.PreviewKeyDown += LinkModifierChanged;
            Editor.PreviewKeyUp += LinkModifierChanged;
            HookComposition();
            Editor.ImeStringChanged = ImeStringChangedInTable;
            Editor.ImeCellSpan = ImeCompositionSpan;
            Editor.ImeSpanBackground = ImeSpanBackgroundAt;
            Editor.ImeStyleOffset = ImeStyleOffsetAt;
#if PROBES
            LiveHandlerSets++;
#endif
        }

        void CompositionLoaded(object sender, RoutedEventArgs e) { HookComposition(); }
        void CompositionUnloaded(object sender, RoutedEventArgs e) { UnhookComposition(); }
        void CompositionSourceChanged(object sender, SourceChangedEventArgs e) { HookComposition(); }
        void HookComposition() {
            var source=PresentationSource.FromVisual(Editor.TextArea) as System.Windows.Interop.HwndSource;
            if (source==compositionSource) return;
            UnhookComposition(); compositionSource=source;
            if (source!=null) source.AddHook(CompositionMessage);
        }
        void UnhookComposition() {
            if (compositionSource!=null) compositionSource.RemoveHook(CompositionMessage);
            compositionSource=null;
        }
        IntPtr CompositionMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled) {
            // The HWND receives WM_IME_* for other focused controls, but IME end must still clear this editor's live state.
            if ((message==0x010D || message==0x010F) && !Editor.TextArea.IsKeyboardFocused && !Editor.ImeBusy) return IntPtr.Zero;
            if (message==0x010D || message==0x010F) {
                if (!compositionLive) { compositionLive=true;BumpLayoutGeneration(); }
                FinishInputLayout();
                // AvalonEdit resets the IME point on each update, and an IME message alone need not trigger another render.
                if ((message==0x010D||message==0x010F) && View.VisualLinesValid && View.IsMeasureValid && View.IsArrangeValid) ApplyComposition();
                QueueComposition();
            } else if (message==0x010E) {
                compositionLive=false;
            }
            return IntPtr.Zero;
        }
        void CompositionUpdated(object sender,TextCompositionEventArgs e) { FinishInputLayout();QueueComposition(); }
        void InputCompleted(object sender,TextCompositionEventArgs e) { compositionLive=false;FinishInputLayout();QueueComposition(); }
        void BumpLayoutGeneration() { layoutGeneration++; }
        void ViewLayoutUpdated(object sender,EventArgs e) { CompositionLayoutUpdated(sender,e); }
        void ViewScrollOffsetChanged(object sender,EventArgs e) {
            ClearHoverVisuals();
            if (keyboardLayer != null) keyboardLayer.InvalidateVisual();
            CompositionScrolled(sender,e);
        }
        void FinishInputLayout() {
            if (disposed || finishingInput || Editor.Document!=Document || Document.IsInUpdate) return;
            finishingInput=true;
            try {
                if (!frozen) ApplyActiveChange();
            } finally { finishingInput=false; }
            if (layoutWork!=null) return;
            layoutWork=View.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate {
                try { if (!disposed) SettleInputLayout(); }
                finally { layoutWork=null; }
            }));
        }
        void SettleInputLayout() {
            if (disposed || View.VisualLinesValid && View.IsMeasureValid && View.IsArrangeValid) return;
            try { View.UpdateLayout(); }
            catch (InvalidOperationException ex) {
                if (ex.Message.IndexOf("collapsed line", StringComparison.Ordinal) < 0 || disposed) throw;
#if PROBES
                DiagFoldRecoveries++;
#endif
                ClearParsedFoldSections();
                View.InvalidateMeasure();
                View.UpdateLayout();
                View.Redraw();
            }
            if (!View.VisualLinesValid || !View.IsArrangeValid) { View.EnsureVisualLines(); View.UpdateLayout(); }
#if PROBES
            InputLayoutPasses++;
#endif
            BumpLayoutGeneration();
        }
        int compositionFrameRetries;
        void QueueComposition() {
            if (disposed || compositionWork!=null) return;
            compositionWork=View.Dispatcher.BeginInvoke(DispatcherPriority.DataBind,new Action(delegate {
                try {
                    if (disposed) return;
#if PROBES
                    CompositionCallbacks++;
#endif
                    FinishInputLayout();
                    if (!compositionFrame) { compositionFrame=true;compositionFrameRetries=0;CompositionTarget.Rendering+=CompositionRendering; }
                } finally { compositionWork=null; }
            }));
        }
        void CompositionRendering(object sender,EventArgs e) {
            CompositionTarget.Rendering-=CompositionRendering;compositionFrame=false;
            if (disposed) return;
            if (!View.VisualLinesValid || !View.IsMeasureValid || !View.IsArrangeValid) {
                compositionFrameRetries++;
                if (compositionFrameRetries<=8) {
                    if (!compositionFrame) { compositionFrame=true;CompositionTarget.Rendering+=CompositionRendering; }
                } else {
                    compositionFrameRetries=0;RequestCompositionReapply();
                }
                return;
            }
            compositionFrameRetries=0;
            ApplyComposition();
        }
        void RequestCompositionReapply() {
            if (disposed || compositionReapply!=null) return;
            if (!compositionLive && !Editor.ImeBusy) return;
            int generation=layoutGeneration;
            compositionReapply=View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                compositionReapply=null;
                if (disposed) return;
                if (!compositionLive && !Editor.ImeBusy) return;
                if (generation!=layoutGeneration) { RequestCompositionReapply();return; }
                if (layoutGeneration==compositionAppliedGeneration) return;
                if (!View.VisualLinesValid || !View.IsMeasureValid || !View.IsArrangeValid) return;
                if (compositionSource!=null && Editor.TextArea.IsKeyboardFocused) SafeBringCaretToView(Editor.TextArea);
                ApplyComposition();
            }));
        }
        void CompositionScrolled(object sender,EventArgs e) {
            if (!compositionLive && !Editor.ImeBusy) return;
            BumpLayoutGeneration();RequestCompositionReapply();
        }
        void CompositionLayoutUpdated(object sender,EventArgs e) {
            if (!compositionLive && !Editor.ImeBusy) return;
            RequestCompositionReapply();
        }
        void ApplyComposition() {
            if (compositionSource==null || !Editor.TextArea.IsKeyboardFocused) return;
            // IMM writes outside a live composition can trigger a self-sustaining WM_IME_NOTIFY correction loop.
            if (!compositionLive && !Editor.ImeBusy) return;
            compositionAppliedGeneration=layoutGeneration;
            LiveCompositionGeometry.Apply(Editor,compositionSource);
        }

        readonly Dictionary<DocumentLine,CollapsedLineSection> delimiterSections=new Dictionary<DocumentLine,CollapsedLineSection>();
        internal double PixelsPerDip() {
            double dip = 1;
            try { dip = VisualTreeHelper.GetDpi(Editor).PixelsPerDip; } catch (Exception) { dip = 1; }
            return dip > 0 ? dip : 1;
        }
        internal double HeadingShift(int level) {
            double dip = PixelsPerDip();
            if (Options.HeadingHash) return HeadingMark.HashShift(level, Options.Family, Options.FontSize * HeadingScale[Math.Max(1, Math.Min(6, level))], dip);
            return HeadingMark.ShiftPixels(level, dip, HeadingBarHeight(level, dip)) / dip;
        }
        internal int HeadingBarHeight(int level, double dip) {
            level = Math.Max(1, Math.Min(6, level));
            return Math.Max(1, (int)Math.Round(Options.FontSize * HeadingScale[level] * HeadingMark.CapRatio(Options.Family) * dip, MidpointRounding.AwayFromZero));
        }
        internal bool HideDelimiter(DocumentLine header){
            if(header.NextLine==null)return false;
            LineInfo info=Info(header);
            return (info.Header||info.Setext)&&!Raw(header.NextLine);
        }
        internal void PrepareDelimiter(DocumentLine header,bool hide){
            CollapsedLineSection section;
            if(hide)ReleaseFoldBelow(header.NextLine,false);
            if(delimiterSections.TryGetValue(header,out section)){
                if(hide&&section.IsCollapsed&&section.Start==header.NextLine&&section.End==header.NextLine)return;
                if(section.IsCollapsed)section.Uncollapse();delimiterSections.Remove(header);
            }
            if(hide)delimiterSections.Add(header,View.CollapseLines(header.NextLine,header.NextLine));
        }
        void ClearParsedFoldSections() {
            ClearDelimiterSections();
            ClearReferenceSections();
            ClearDetailsSections();
        }
        void ClearDelimiterSections(){foreach(var section in delimiterSections.Values)if(section.IsCollapsed)section.Uncollapse();delimiterSections.Clear();}
        bool ReleaseFoldBelow(DocumentLine host,bool guard){
            if(host==null||host.IsDeleted)return false;
            bool released=false;CollapsedLineSection section;
            if(delimiterSections.Count>0&&delimiterSections.TryGetValue(host,out section)){if(section.IsCollapsed){section.Uncollapse();released=true;}delimiterSections.Remove(host);}
            if (ReleaseRenderedFoldBelow(host)) released=true;
            if(referenceSections.Count>0){section=ReferenceBelow(host);if(section!=null){section.Uncollapse();referenceSections.Remove(section);released=true;}}
            if(ReleaseDetailsBelow(host))released=true;
#if PROBES
            if(released&&guard)DiagFoldGuards++;
#endif
            return released;
        }
        internal void GuardFoldBelow(VisualLine visual){
            if(disposed||visual==null||visual.IsDisposed)return;
            ReleaseFoldBelow(visual.LastDocumentLine,true);
        }
        internal bool Raw(DocumentLine line) {
            bool readOnly = Options.ReadOnly || Editor.IsReadOnly;
            if (MathRender.Seen) {
                LineInfo mathInfo = Info(line);
                if (mathInfo.MathCount > 0 || mathInfo.MathRemaining > 0 || mathInfo.MathOne)
                    return MathBroken(mathInfo) || !readOnly && MathBlockActive(mathInfo, line);
            }
            if (readOnly) return false;
            if (Options.HideMarkers) return line.LineNumber == caretLine && (EditableFence(line) || Info(line).HtmlTagLine);
            int number = line.LineNumber;
            return number == caretLine || (HasSelectionLines(selectionStart, selectionEnd) && number >= selectionStart && number <= selectionEnd);
        }
        internal void NoteTocLine() {
            if (disposed) return;
            TocSeen = true;
            Action request = Options == null ? null : Options.TocRequested;
            if (request != null) request();
        }
        internal int FrontMatterEnd { get { return blocks.FrontMatter.EndLine; } }
        internal int FrontGeneration { get { return blocks.FrontMatter.Generation; } }
        internal bool IsFrontMatter(int number) {
            int end = blocks.FrontMatter.EndLine;
            return end > 0 && number >= 1 && number <= end;
        }
        internal void MathRange(LineInfo info, DocumentLine line, out int first, out int last) {
            int number = line.LineNumber;
            first = last = number;
            if (info.MathCount > 0) last = number + info.MathCount;
            else if (info.MathRemaining > 0) {
                last = number + info.MathRemaining - 1;
                if (info.MathOpener != null && !info.MathOpener.IsDeleted) first = info.MathOpener.LineNumber;
            }
        }
        static bool BlockActive(int first, int last, int caret, int start, int end) {
            return (caret >= first && caret <= last) || (HasSelectionLines(start, end) && start <= last && end >= first);
        }
        bool MathBroken(LineInfo info) {
            if (info.MathCount > 0 || info.MathOne) return !MathRender.Check(info.MathLatex);
            return info.MathOpener == null || info.MathOpener.IsDeleted || !MathRender.Check(Info(info.MathOpener).MathLatex);
        }
        bool MathBlockActive(LineInfo info, DocumentLine line) {
            int first, last;
            MathRange(info, line, out first, out last);
            if (!BlockActive(first, last, caretLine, selectionStart, selectionEnd)) return false;
            return !MathEndCaretOutside(info, last);
        }
        bool MathEndCaretOutside(LineInfo info, int last) {
            if (info.MathCount <= 0 && info.MathRemaining <= 0) return false;
            if (caretLine != last) return false;
            if (last < 1 || last > Document.LineCount) return false;
            if (!Editor.TextArea.Selection.IsEmpty) return false;
            if (Editor.TextArea.Caret.Offset != Document.TextLength) return false;
            return Document.GetLineByNumber(last).DelimiterLength == 0;
        }
        int mathTouch = -1, mathTouchLine;
        Func<double> mathAvailable;
        internal Func<double> MathAvailable {
            get {
                if (mathAvailable == null) mathAvailable = delegate { return Math.Max(0, View.ActualWidth - 24); };
                return mathAvailable;
            }
        }
        internal Func<double> ContentAvailable(DocumentLine line, LineInfo info) {
            double htmlIndent = LazyQuoteGenerator.HtmlIndentApplies(this, line, info) ? Options.FontSize * info.HtmlIndentEm : 0;
            return htmlIndent > 0 ? (Func<double>)delegate { return Math.Max(1, MathAvailable() - htmlIndent); } : MathAvailable;
        }
        internal double HtmlAlignPad(DocumentLine line, LineInfo info) {
            if (info.HtmlAlign <= 0 || info.Table) return 0;
            double available = Math.Max(0, MathAvailable() - Options.FontSize * info.HtmlIndentEm);
            double width = HtmlVisibleWidth(line, info);
            if (width > 0 && info.Heading > 0 && Options.HeadingMarks) width += HeadingShift(info.Heading);
            if (info.LazyQuote && info.LazyLevels > 0 && LazyQuoteGenerator.Applies(this, line, info)) width += Options.FontSize * 0.9 * info.LazyLevels;
            if (width <= 0 || width >= available - 2) return 0;
            return info.HtmlAlign == 2 ? available - width : (available - width) / 2;
        }
        double HtmlVisibleWidth(DocumentLine line, LineInfo info) {
            string text = info.Text;
            if (text == null || text.Length == 0) return 0;
            double width = 0;
            double size = Options.FontSize * HeadingScale[Math.Max(0, Math.Min(6, info.Heading))];
            Brush foreground = (info.Quote || info.HtmlQuote > 0) ? Colors.QuoteText : Colors.Foreground;
            var visible = new StringBuilder(text.Length);
            int at = 0;
            foreach (Replacement replacement in info.Replacements) {
                int start = Math.Max(0, Math.Min(replacement.Start, text.Length));
                if (start > at) visible.Append(text, at, start - at);
                int end = Math.Max(start, Math.Min(start + replacement.Length, text.Length));
                if (end > at) at = end;
                if (replacement.Kind == ReplacementKind.Hidden) continue;
                if (replacement.Kind == ReplacementKind.Spacer) {
                    width += replacement.Scaled ? replacement.Width * Options.FontSize : replacement.Width;
                    continue;
                }
                if (replacement.Kind == ReplacementKind.Image) {
                    Image picture = ImageObject(replacement) as Image;
                    if (picture != null && picture.Width > 0) width += picture.Width + 4;
                    continue;
                }
                if (replacement.Kind == ReplacementKind.Math) {
                    if (MathTouched(line, replacement)) { visible.Append(text, start, end - start); continue; }
                    MathVisual math = MathRender.Get(replacement.Source, replacement.Level == 1, size, foreground, Options.Family);
                    if (!math.Error && math.Width > 0) width += math.Width;
                    else visible.Append(text, start, end - start);
                    continue;
                }
                if (replacement.Kind == ReplacementKind.Glyph || replacement.Kind == ReplacementKind.Bullet ||
                    replacement.Kind == ReplacementKind.Number || replacement.Kind == ReplacementKind.Alert) {
                    string label = replacement.Kind == ReplacementKind.Bullet ? "•" : replacement.Label;
                    if (!String.IsNullOrEmpty(label)) visible.Append(label);
                    continue;
                }
                visible.Append(' ');
            }
            if (at < text.Length) visible.Append(text, at, text.Length - at);
            if (visible.Length == 0) return width;
            FontFamily family = info.Code ? CodeFamily : new FontFamily(Options.Family);
            Typeface face = new Typeface(family, FontStyles.Normal, info.Heading > 0 ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(visible.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                face, size, Colors.Foreground);
            return width + formatted.WidthIncludingTrailingWhitespace;
        }
        internal bool MathTouched(DocumentLine line, Replacement formula) {
            if (formula.Kind != ReplacementKind.Math || formula.Level != 0) return false;
            int start = line.Offset + formula.Start, end = start + formula.Length;
            int caret = Editor.TextArea.Caret.Offset;
            if (caret >= start && caret <= end) return true;
            if (Editor.TextArea.Selection.IsEmpty) return false;
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            return segment.Offset < end && segment.EndOffset > start;
        }
        internal string MathTouchKeyOf(DocumentLine line, LineInfo info) {
            if (!info.MathInline) return null;
            System.Text.StringBuilder key = null;
            foreach (Replacement item in info.Replacements) {
                if (item.Kind != ReplacementKind.Math || !MathTouched(line, item)) continue;
                if (key == null) key = new System.Text.StringBuilder(",");
                key.Append(item.Start.ToString(CultureInfo.InvariantCulture)).Append(',');
            }
            return key == null ? null : key.ToString();
        }
        HashSet<DocumentLine> MathInvalidate(DocumentLine edited) {
            if (!MathRender.Seen || edited == null) return null;
            List<DocumentLine> path = new List<DocumentLine>();
            int farthest = InvalidateMathLookback(Document, edited, blocks, null, ref path);
            if (farthest == 0) return null;
            var dirty = new HashSet<DocumentLine>();
            for (int i = 0; i < farthest; i++) { dirty.Add(path[i]); lines.Remove(path[i]); }
            return dirty;
        }
        int MathTouchAt(int caretNumber) {
            if (!MathRender.Seen) return -1;
            if (caretNumber < 1 || caretNumber > Document.LineCount) return -1;
            DocumentLine line = Document.GetLineByNumber(caretNumber);
            LineInfo info = Info(line);
            if (!info.MathInline) return -1;
            foreach (Replacement item in info.Replacements)
                if (item.Kind == ReplacementKind.Math && MathTouched(line, item)) return line.Offset + item.Start;
            return -1;
        }
        internal bool HideReference(LineInfo info, DocumentLine line) {
            return info.RefDefinition && Options.HideMarkers &&
                !Active(line.LineNumber, caretLine, selectionStart, selectionEnd);
        }
        internal struct VisibleProjectionKey {
            internal TextDocument Document;
            internal object Version;
            internal int ReferenceIdsGeneration;
            internal bool HideMarkers;
            internal bool ReadOnly;
            internal bool EditorReadOnly;

            internal bool SameAs(VisibleProjectionKey other) {
                return Object.ReferenceEquals(Document, other.Document) &&
                    Object.ReferenceEquals(Version, other.Version) &&
                    ReferenceIdsGeneration == other.ReferenceIdsGeneration &&
                    HideMarkers == other.HideMarkers &&
                    ReadOnly == other.ReadOnly &&
                    EditorReadOnly == other.EditorReadOnly;
            }
        }
        internal sealed class VisibleProjection {
            internal string Text;
            internal int[] SourceStarts;
            internal int[] SourceEnds;
            internal int SourceEndOffset;
            internal bool[] Protected;
            internal int[] SourceOrder;
            internal List<HtmlTableVisibleMap> HtmlMaps;
        }
        internal event EventHandler SearchProjectionChanged;
        internal bool SearchHiddenMarkup { get { return Options.HideMarkers || Options.ReadOnly || Editor.IsReadOnly; } }
        internal VisibleProjectionKey ProjectionKey() {
            return new VisibleProjectionKey {
                Document = Document,
                Version = Document == null ? null : Document.Version,
                ReferenceIdsGeneration = referenceIdsGeneration,
                HideMarkers = Options.HideMarkers,
                ReadOnly = Options.ReadOnly,
                EditorReadOnly = Editor != null && Editor.IsReadOnly
            };
        }
        VisibleProjectionKey visibleKey;
        VisibleProjection visibleProjection;
        string visibleSource;
        int[] visibleOffsets;
        List<HtmlTableVisibleMap> visibleHtmlMaps;
        internal void ReleaseVisibleSearchCache() {
            visibleKey = new VisibleProjectionKey();
            visibleProjection = null;
            visibleSource = null;
            visibleOffsets = null;
            visibleHtmlMaps = null;
        }
        sealed class ProjectionBuffer<T> {
            const int ChunkSize = 4096;
            readonly List<T[]> chunks = new List<T[]>();
            T[] tail;
            int count, tailUsed;
            internal void Add(T value) {
                if (tail == null || tailUsed == tail.Length) {
                    tail = new T[tail == null ? 64 : Math.Min(ChunkSize, tail.Length * 2)];
                    chunks.Add(tail);tailUsed = 0;
                }
                tail[tailUsed++] = value;
                count++;
            }
            internal void AddRange(T[] values) {
                foreach (T value in values) Add(value);
            }
            internal T[] ToArray(System.Threading.CancellationToken token) {
                var result = new T[count];
                int offset = 0;
                foreach (T[] chunk in chunks) {
                    token.ThrowIfCancellationRequested();
                    int length = Math.Min(chunk.Length, count - offset);
                    Array.Copy(chunk, 0, result, offset, length);
                    offset += length;
                }
                return result;
            }
        }
        sealed class VisibleProjectionBuilder {
            internal readonly StringBuilder Text = new StringBuilder();
            internal readonly ProjectionBuffer<int> Starts = new ProjectionBuffer<int>(), Ends = new ProjectionBuffer<int>();
            internal readonly ProjectionBuffer<bool> Protected = new ProjectionBuffer<bool>();
            internal List<HtmlTableVisibleMap> Maps;
            internal bool HasProtected, OutOfOrder;
            internal int LongLineCopied;
            internal int EndOffset = -1;
        }
        internal VisibleProjection VisibleProjectionNow() {
            VisibleProjectionKey key = ProjectionKey();
            if (visibleProjection != null && visibleKey.SameAs(key)) return visibleProjection;
            var builder = new VisibleProjectionBuilder();
            DocumentLine line = Document.GetLineByNumber(1);
            while (line != null) AppendProjectionSlice(builder, ref line);
            return StoreVisibleProjection(key, FinishVisibleProjection(builder, System.Threading.CancellationToken.None));
        }
#if PROBES
        internal Action BeforeVisibleProjectionSlicesProbe;
#endif
        internal async System.Threading.Tasks.Task<VisibleProjection> VisibleProjectionAsync(VisibleProjectionKey key, System.Threading.CancellationToken token) {
            if (disposed || !key.SameAs(ProjectionKey())) throw new OperationCanceledException();
            if (visibleProjection != null && visibleKey.SameAs(key)) return visibleProjection;
#if PROBES
            if (BeforeVisibleProjectionSlicesProbe != null) BeforeVisibleProjectionSlicesProbe();
#endif
            var builder = new VisibleProjectionBuilder();
            DocumentLine line = Document.GetLineByNumber(1);
            while (line != null) {
                await Dispatcher.Yield(DispatcherPriority.Background);
                token.ThrowIfCancellationRequested();
                if (disposed || !key.SameAs(ProjectionKey())) throw new OperationCanceledException();
                AppendProjectionSlice(builder, ref line);
            }
            var projection = await System.Threading.Tasks.Task.Run(delegate { return FinishVisibleProjection(builder, token); }, token);
            token.ThrowIfCancellationRequested();
            if (disposed || !key.SameAs(ProjectionKey())) throw new OperationCanceledException();
            return StoreVisibleProjection(key, projection);
        }
        void AppendProjectionSlice(VisibleProjectionBuilder builder, ref DocumentLine line) {
            var text = builder.Text;
            var starts = builder.Starts;
            var ends = builder.Ends;
            var prot = builder.Protected;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int rows = 0; line != null && rows < 128 && (rows == 0 || clock.ElapsedMilliseconds < 5); rows++) {
                if (builder.LongLineCopied > 0) {
                    if (!AppendLongProjectionLine(builder, line)) return;
                    AdvanceProjectionLine(builder, ref line, line.EndOffset);
                    continue;
                }
                LineInfo info = Info(line);
                DocumentLine blockOpener = HtmlTableBlockOpener(line, info);
                HtmlTableVisibleMap htmlMap;
                int visibleLineEnd = line.EndOffset;
                if (blockOpener != null && Object.ReferenceEquals(blockOpener, line) &&
                    HtmlTableTryBuildVisibleMap(blockOpener, out htmlMap)) {
                    if (builder.Maps == null) builder.Maps = new List<HtmlTableVisibleMap>();
                    htmlMap.VisibleBase = text.Length;
                    builder.Maps.Add(htmlMap);
                    if (htmlMap.OutOfOrder) builder.OutOfOrder = true;
                    if (htmlMap.Text.Length > 0) {
                        text.Append(htmlMap.Text);
                        starts.AddRange(htmlMap.SourceStarts);
                        ends.AddRange(htmlMap.SourceEnds);
                        prot.AddRange(htmlMap.Protected);
                        if (!builder.HasProtected && htmlMap.Protected != null)
                            builder.HasProtected = Array.IndexOf(htmlMap.Protected, true) >= 0;
                    }
                    line = htmlMap.Closer;
                    visibleLineEnd = line.EndOffset;
                } else if (line.Length > ParseLimit && info.Replacements.Count == 0 && !OmitVisibleLine(info)) {
                    if (!AppendLongProjectionLine(builder, line)) return;
                } else if (OmitVisibleLine(info)) {
                    line = line.NextLine;
                    continue;
                } else {
                    visibleLineEnd = AppendVisibleLine(line, info, text, starts, ends, prot);
                }
                AdvanceProjectionLine(builder, ref line, visibleLineEnd);
            }
        }
        bool AppendLongProjectionLine(VisibleProjectionBuilder builder, DocumentLine line) {
            int offset = line.Offset + builder.LongLineCopied;
            int count = Math.Min(16384, line.Length - builder.LongLineCopied);
            builder.Text.Append(Document.GetText(offset, count));
            for (int i = 0; i < count; i++) {
                builder.Starts.Add(offset + i);builder.Ends.Add(offset + i + 1);builder.Protected.Add(false);
            }
            builder.LongLineCopied += count;
            if (builder.LongLineCopied < line.Length) return false;
            builder.LongLineCopied = 0;
            return true;
        }
        static void AdvanceProjectionLine(VisibleProjectionBuilder builder, ref DocumentLine line, int visibleLineEnd) {
            if (line.NextLine != null) {
                builder.Text.Append('\n');
                builder.Starts.Add(visibleLineEnd);
                builder.Ends.Add(line.EndOffset + line.DelimiterLength);
                builder.Protected.Add(false);
                builder.EndOffset = -1;
            } else {
                builder.EndOffset = visibleLineEnd != line.EndOffset ? visibleLineEnd : -1;
            }
            line = line.NextLine;
        }
        static VisibleProjection FinishVisibleProjection(VisibleProjectionBuilder builder, System.Threading.CancellationToken token) {
            token.ThrowIfCancellationRequested();
            int[] sourceStartsArr = builder.Starts.ToArray(token);
            int[] sourceOrder = null;
            bool hasOutOfOrder = builder.OutOfOrder;
            if (!hasOutOfOrder) {
                for (int i = 1; i < sourceStartsArr.Length; i++) {
                    if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
                    if (sourceStartsArr[i] < sourceStartsArr[i - 1]) { hasOutOfOrder = true; break; }
                }
            }
            if (hasOutOfOrder && sourceStartsArr.Length > 0) {
                sourceOrder = new int[sourceStartsArr.Length];
                for (int i = 0; i < sourceOrder.Length; i++) sourceOrder[i] = i;
                Array.Sort(sourceOrder, delegate(int a, int b) {
                    int cmp = sourceStartsArr[a].CompareTo(sourceStartsArr[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });
            }
            token.ThrowIfCancellationRequested();
            return new VisibleProjection {
                Text = builder.Text.ToString(),
                SourceStarts = sourceStartsArr,
                SourceEnds = builder.Ends.ToArray(token),
                SourceEndOffset = builder.EndOffset,
                Protected = builder.HasProtected ? builder.Protected.ToArray(token) : null,
                SourceOrder = sourceOrder,
                HtmlMaps = builder.Maps
            };
        }
        VisibleProjection StoreVisibleProjection(VisibleProjectionKey key, VisibleProjection projection) {
            visibleKey = key;
            visibleProjection = projection;
            visibleSource = projection.Text;
            visibleOffsets = projection.SourceStarts;
            visibleHtmlMaps = projection.HtmlMaps;
            return projection;
        }
        internal string VisibleText(out int[] sourceOffsets) {
            VisibleProjection projection = VisibleProjectionNow();
            sourceOffsets = projection.SourceStarts;
            return projection.Text;
        }
        internal static HtmlTableVisibleMap FindHtmlMapAt(List<HtmlTableVisibleMap> maps, int offset) {
            if (maps == null || maps.Count == 0) return null;
            int lo = 0, hi = maps.Count - 1, hit = -1;
            while (lo <= hi) {
                int mid = lo + ((hi - lo) >> 1);
                if (maps[mid].OpenerOffset <= offset) { hit = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (hit < 0) return null;
            HtmlTableVisibleMap map = maps[hit];
            return offset < map.CloserEndOffset ? map : null;
        }
        DocumentLine HtmlTableBlockOpener(DocumentLine line, LineInfo info) {
            if (line == null || info == null) return null;
            if (info.HtmlTable) return line;
            if (info.Before.HtmlTable > 0) return info.Before.HtmlTableStart;
            return null;
        }
        bool IsHtmlTableBlockLine(DocumentLine line, LineInfo info) {
            DocumentLine opener = HtmlTableBlockOpener(line, info);
            return opener != null && HtmlTableIsValidBlock(opener);
        }
        bool OmitVisibleLine(LineInfo info) {
            return info.Delimiter || info.SetextUnderline > 0 || (Options.HideMarkers && info.RefDefinition);
        }
        int AppendVisibleLine(DocumentLine line, LineInfo info, StringBuilder text, ProjectionBuffer<int> starts, ProjectionBuffer<int> ends, ProjectionBuffer<bool> prot) {
            string value = info.Text.Length == line.Length ? info.Text : Document.GetText(line);
            int limit = value.Length;
            bool truncated = false;
            if (info.Table && !info.Delimiter && info.Cells != null && info.Cells.Count > 0) {
                int drawn = HeaderCellCount(info);
                if (drawn > 0) {
                    int clamped = Math.Min(limit, info.Cells[Math.Min(drawn, info.Cells.Count) - 1].End);
                    if (clamped < limit) { limit = clamped; truncated = true; }
                }
            }
            int at = 0;
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Start >= limit) break;
                int start = replacement.Start;
                if (start > at) for (int i = at; i < start; i++) { text.Append(value[i]); int off = line.Offset + i; starts.Add(off); ends.Add(off + 1); prot.Add(false); }
                int end = Math.Min(limit, start + replacement.Length);
                if (end > at) at = end;
                if (replacement.Kind == ReplacementKind.Column) { text.Append(' '); starts.Add(line.Offset + start); ends.Add(line.Offset + end); prot.Add(false); }
                else if (replacement.Kind == ReplacementKind.LineBreak) { text.Append('\n'); starts.Add(line.Offset + start); ends.Add(line.Offset + end); prot.Add(false); }
                else if (replacement.Kind == ReplacementKind.Glyph && replacement.Label != null) {
                    for (int i = 0; i < replacement.Label.Length; i++) { text.Append(replacement.Label[i]); starts.Add(line.Offset + start); ends.Add(line.Offset + end); prot.Add(false); }
                }
            }
            for (int i = at; i < limit; i++) { text.Append(value[i]); int off = line.Offset + i; starts.Add(off); ends.Add(off + 1); prot.Add(false); }
            return truncated ? line.Offset + limit : line.EndOffset;
        }
        static bool LineCoveredByReplacements(LineInfo info) {
            if (info == null || info.Replacements == null || info.Replacements.Count == 0) return false;
            string text = info.Text;
            if (text == null || text.Length == 0) return false;
            bool hasInk = false;
            int run = 0, coveredEnd = 0;
            for (int i = 0; i < text.Length; i++) {
                if (text[i] == ' ' || text[i] == '\t') continue;
                hasInk = true;
                while (run < info.Replacements.Count && info.Replacements[run].Start <= i) {
                    Replacement item = info.Replacements[run++];
                    if (item.Kind == ReplacementKind.Hidden || item.Kind == ReplacementKind.Math || item.Kind == ReplacementKind.Image)
                        coveredEnd = Math.Max(coveredEnd, item.Start + item.Length);
                }
                if (i >= coveredEnd) return false;
            }
            return hasInk;
        }
        enum StructuralRow { Text, Table, TableDelimiter, Fence, FrontMatterFence, BlockBoundary, Opaque, HiddenContent }

        bool TryHiddenFenceInsertionTarget(DocumentLine line, LineInfo info, out int target, bool? direction = null) {
            target = line.Offset;
            StructuralRow fence = FenceRow(info);
            if (fence == StructuralRow.Text || Raw(line) || (fence == StructuralRow.Fence && EditableFence(line))) return false;
            bool forward = direction ?? (lastActiveLine <= line.LineNumber);
            bool closer = fence == StructuralRow.FrontMatterFence ? line.LineNumber == blocks.FrontMatter.EndLine : info.Before.Fence != '\0';
            if (direction == null && closer && line.NextLine != null) {
                LineInfo below = Info(line.NextLine);
                if (below.Table || below.Heading > 0) forward = true;
            }
            target = fence == StructuralRow.FrontMatterFence ? FrontMatterCaretTarget(line, forward) : FenceCaretTarget(line, forward);
            target = NormalizeTablePosition(target, target, target, TablePositionOrigin.Insertion).Caret;
            DocumentLine landing = Document.GetLineByOffset(target);
            LineInfo landingInfo = Info(landing);
            if (landingInfo.Delimiter) {
                target = DelimiterCommitOffset(landing);
                landing = Document.GetLineByOffset(target);
                landingInfo = Info(landing);
            }
            int snapped = HiddenSnap(landingInfo, target - landing.Offset);
            if (snapped >= 0) target = landing.Offset + snapped;
            return true;
        }
        static StructuralRow FenceRow(LineInfo info) {
            if (info.FrontMatterFence) return StructuralRow.FrontMatterFence;
            return info.FenceLine ? StructuralRow.Fence : StructuralRow.Text;
        }
        StructuralRow ClassifyRow(DocumentLine line, LineInfo info) {
            if (!info.StateKnown) return StructuralRow.Opaque;
            StructuralRow fence = FenceRow(info);
            if (fence == StructuralRow.FrontMatterFence) return fence;
            if (fence == StructuralRow.Fence)
                return BlockAt(Document, line, true, KeystrokeBlockScanLimit).Closure == BlockClosure.Unclosed ? StructuralRow.Text : fence;
            if (info.Delimiter) return StructuralRow.TableDelimiter;
            if (info.Table) return StructuralRow.Table;
            if (info.SetextUnderline > 0) return StructuralRow.Text;
            if (info.HtmlTagLine || info.HtmlTable)
                return BlockAt(Document, line, true, KeystrokeBlockScanLimit).Closure == BlockClosure.Unclosed ? StructuralRow.Text : StructuralRow.BlockBoundary;
            if (info.MathCount > 0 || info.MathRemaining == 1) return StructuralRow.BlockBoundary;
            if (IsHtmlTableBlockLine(line, info))
                return info.Before.HtmlTable == 1 ? StructuralRow.BlockBoundary : StructuralRow.HiddenContent;
            if (info.Rule || info.MathOne || info.Toc || info.AlertHead || (Options.HideMarkers && info.RefDefinition))
                return StructuralRow.Opaque;
            InlineHtml.Tag single;
            if (info.Text.IndexOf('<') >= 0 && InlineHtml.SingleLineBlock(info.Text, out single) && single.Name == "pre") return StructuralRow.Opaque;
            return info.MathRemaining > 0 || LineCoveredByReplacements(info) ? StructuralRow.HiddenContent : StructuralRow.Text;
        }
        static bool BlocksLineJoin(StructuralRow row) {
            return row == StructuralRow.BlockBoundary || row == StructuralRow.FrontMatterFence || row == StructuralRow.Opaque;
        }
        internal static bool RectangleRowsProtected(ICSharpCode.AvalonEdit.Editing.TextArea area, Session session) {
            if (area == null || area.Document == null) return false;
            var rectangle = area.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            if (!RectangleSelectionHelper.HasMultipleRows(rectangle)) return false;
            if (session != null && (session.disposed || session.Document != area.Document || session.IsReadOnlySurface)) return true;
            int first = Math.Min(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            int last = Math.Max(rectangle.StartPosition.Line, rectangle.EndPosition.Line);
            for (DocumentLine line = area.Document.GetLineByNumber(first); line != null && line.LineNumber <= last; line = line.NextLine) {
                if (session != null ? session.ClassifyRow(line, session.Info(line)) != StructuralRow.Text
                    : RectangleInsertOffsetInSource(area.Document, line, line.Offset) < 0) return true;
            }
            return false;
        }
        internal static int RectangleInsertOffsetInSource(TextDocument document, DocumentLine line, int at) {
            return MarkdownStructuralInput.TableAtCaret(document, line.Offset) ? -1 : at;
        }
        internal int RectangleInsertOffset(DocumentLine line, int at) {
            if (IsReadOnlySurface || ClassifyRow(line, Info(line)) != StructuralRow.Text) return -1;
            int snapped = SnapInsertOffset(at);
            return snapped >= line.Offset && snapped <= line.EndOffset ? snapped : -1;
        }
        bool RefusesRectangleEdit() { return RectangleRowsProtected(Editor.TextArea, this); }
        internal bool CanInsertZeroWidthAt(int at) {
            if (Document == null || at < 0 || at > Document.TextLength) return false;
            DocumentLine line = Document.GetLineByOffset(at);
            if (at > line.EndOffset) return false;
            LineInfo info = Info(line);
            if (Options.HideMarkers && OmitVisibleLine(info)) return false;
            StructuralRow structure = ClassifyRow(line, info);
            if (structure != StructuralRow.Text && structure != StructuralRow.Table) return false;
            int start = at - line.Offset;
            if (info.Table) {
                if (info.Cells == null || info.Cells.Count == 0) return false;
                int first, last, unused;
                int drawnCount = Math.Max(1, DrawnCellCount(line, info, true));
                CellBounds(info.Cells, 0, out first, out unused);
                CellBounds(info.Cells, drawnCount - 1, out unused, out last);
                if (start < first || start > last) return false;
            }
            foreach (Replacement run in info.Replacements) {
                if (run.Length <= 0) continue;
                if (start <= run.Start || start >= run.Start + run.Length) continue;
                return false;
            }
            return true;
        }
        bool InsertVisibleAt(int at, string replacement) {
            if (replacement.Length == 0) return true;
            if (!CanInsertZeroWidthAt(at) || StructureGate(at, 0, replacement)) return false;
            Editor.BeginChange();
            try { Document.Replace(at, 0, replacement); }
            finally { Editor.EndChange(); }
            return true;
        }
        internal int VisibleReplaceStart(int from, int to) {
            if (Document == null || from <= 0 || to < from || to > Document.TextLength) return from;
            DocumentLine line = Document.GetLineByOffset(from);
            if (to > line.EndOffset) return from;
            return VisibleReplaceStart(line, Info(line), from);
        }
        int VisibleReplaceStart(DocumentLine line, LineInfo info, int from) {
            if (line == null || info == null) return from;
            int start = from - line.Offset;
            if (start > 0 && start < line.Length && Document.GetCharAt(from - 1) == '\\') {
                foreach (Replacement run in info.Replacements) {
                    if (run.Kind == ReplacementKind.Hidden && !run.Prefix && run.Length == 1 && run.Start == start - 1)
                        return line.Offset + start - 1;
                }
            }
            return from;
        }
        sealed class HtmlTableUnitEdit {
            internal int Start;
            internal int End;
            internal string RawReplacement;
        }
        sealed class HtmlTableWorkingState {
            internal StringBuilder ProposedSource;
            internal string[] ExpectedUnitTexts;
            internal List<HtmlTableUnitEdit>[] UnitEdits;
            internal int MinAppliedOffset = int.MaxValue;
        }
        bool replaceBatchActive;
        HtmlTableVisibleMap replaceBatchHtmlMap;
        List<HtmlTableVisibleMap> replaceBatchHtmlMaps;
        Dictionary<HtmlTableVisibleMap, HtmlTableWorkingState> replaceBatchStates;
        int replaceBatchMinAppliedOffset = int.MaxValue;
        internal void BeginVisibleReplaceBatch() {
            replaceBatchActive = true;
            replaceBatchHtmlMap = null;
            replaceBatchHtmlMaps = (Document != null && visibleProjection != null && visibleKey.SameAs(ProjectionKey())) ? visibleProjection.HtmlMaps : null;
            replaceBatchStates = null;
            replaceBatchMinAppliedOffset = int.MaxValue;
        }
        internal void EndVisibleReplaceBatch() {
            replaceBatchActive = false;
            replaceBatchHtmlMap = null;
            replaceBatchHtmlMaps = null;
            replaceBatchStates = null;
            replaceBatchMinAppliedOffset = int.MaxValue;
        }
        static string CollapseCellReplacementNewlines(string value) {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (value.IndexOf('\r') < 0 && value.IndexOf('\n') < 0) return value;
            var sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                if (c == '\r' || c == '\n') {
                    sb.Append(' ');
                    if (c == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
                } else sb.Append(c);
            }
            return sb.ToString();
        }
        static string NormalizeExpectedUnitText(string origText, List<HtmlTableUnitEdit> edits) {
            var sb = new StringBuilder(origText ?? string.Empty);
            if (edits != null && edits.Count > 0) {
                var sorted = new List<HtmlTableUnitEdit>(edits);
                sorted.Sort(delegate(HtmlTableUnitEdit x, HtmlTableUnitEdit y) {
                    int cmp = y.Start.CompareTo(x.Start);
                    return cmp != 0 ? cmp : y.End.CompareTo(x.End);
                });
                for (int i = 0; i < sorted.Count; i++) {
                    HtmlTableUnitEdit ed = sorted[i];
                    if (ed.Start < 0 || ed.End < ed.Start || ed.End > sb.Length) return null;
                    string insert = CollapseCellReplacementNewlines(ed.RawReplacement);
                    sb.Remove(ed.Start, ed.End - ed.Start);
                    sb.Insert(ed.Start, insert);
                }
            }
            string raw = sb.ToString();
            var norm = new StringBuilder(raw.Length);
            bool atLineStart = true;
            bool pendingSpace = false;
            for (int i = 0; i < raw.Length; i++) {
                char c = raw[i];
                if (c == '\n') {
                    pendingSpace = false;
                    norm.Append('\n');
                    atLineStart = true;
                    continue;
                }
                if (c == ' ' || c == '\t' || c == '\r') {
                    if (!atLineStart) pendingSpace = true;
                    continue;
                }
                if (pendingSpace) { norm.Append(' '); pendingSpace = false; }
                atLineStart = false;
                norm.Append(c);
            }
            return norm.ToString();
        }
        static int FindUnitIndex(HtmlTableVisibleMap map, int row, int cell) {
            if (map.UnitRows == null) return -1;
            for (int i = 0; i < map.UnitRows.Length; i++) {
                if (map.UnitRows[i] == row && map.UnitCells[i] == cell) return i;
            }
            return -1;
        }
        static bool VerifyProposedHtmlTable(HtmlTableVisibleMap map, HtmlTableWorkingState state,
            HtmlTableModel prop, int targetUnit, string candidateUnitExpected) {
            HtmlTableModel orig = map.Model;
            if (orig == null || prop == null) return false;
            if (prop.ColumnCount != orig.ColumnCount) return false;
            if (orig.Rows == null || prop.Rows == null || prop.Rows.Length != orig.Rows.Length) return false;
            if (orig.Caption == null) {
                if (prop.Caption != null) return false;
            } else {
                int capUnit = FindUnitIndex(map, -1, -1);
                string expCap = capUnit == targetUnit
                    ? candidateUnitExpected
                    : (capUnit >= 0 && state.ExpectedUnitTexts != null && state.ExpectedUnitTexts[capUnit] != null
                        ? state.ExpectedUnitTexts[capUnit]
                        : HtmlTableModel.RunsPlainText(orig.Caption));
                int origBreaks = HtmlTableModel.RunsBreakCount(orig.Caption);
                if (prop.Caption == null) {
                    if (origBreaks != 0 || expCap.Length != 0) return false;
                } else {
                    if (HtmlTableModel.RunsBreakCount(prop.Caption) != origBreaks) return false;
                    if (!string.Equals(HtmlTableModel.RunsPlainText(prop.Caption), expCap, StringComparison.Ordinal)) return false;
                }
            }
            for (int r = 0; r < orig.Rows.Length; r++) {
                HtmlTableRow origRow = orig.Rows[r];
                HtmlTableRow propRow = prop.Rows[r];
                if (propRow.InHead != origRow.InHead) return false;
                if (origRow.Cells == null || propRow.Cells == null || propRow.Cells.Length != origRow.Cells.Length) return false;
                for (int c = 0; c < origRow.Cells.Length; c++) {
                    HtmlTableCell oc = origRow.Cells[c];
                    HtmlTableCell pc = propRow.Cells[c];
                    if (pc.Row != oc.Row || pc.Col != oc.Col ||
                        pc.ColSpan != oc.ColSpan || pc.RowSpan != oc.RowSpan ||
                        pc.IsTh != oc.IsTh || pc.IsHeader != oc.IsHeader || pc.Align != oc.Align)
                        return false;
                    if (HtmlTableModel.RunsBreakCount(pc.Runs) != HtmlTableModel.RunsBreakCount(oc.Runs))
                        return false;
                    int cellUnit = FindUnitIndex(map, r, c);
                    string expectedText = cellUnit == targetUnit
                        ? candidateUnitExpected
                        : (cellUnit >= 0 && state.ExpectedUnitTexts != null && state.ExpectedUnitTexts[cellUnit] != null
                            ? state.ExpectedUnitTexts[cellUnit]
                            : HtmlTableModel.RunsPlainText(oc.Runs));
                    if (!string.Equals(HtmlTableModel.RunsPlainText(pc.Runs), expectedText, StringComparison.Ordinal))
                        return false;
                }
            }
            return true;
        }
        static bool TryPlanHtmlTableReplace(HtmlTableVisibleMap map, int from, int to, string replacement,
            out int finalEnd, out string finalReplacement, out int unitId, out int unitLocalStart, out int unitLocalEnd) {
            finalEnd = to;
            finalReplacement = replacement;
            unitId = -1;
            unitLocalStart = 0;
            unitLocalEnd = 0;
            if (map == null || map.SourceStarts == null || map.SourceStarts.Length == 0) return false;
            if (from < map.OpenerOffset || to <= from || to > map.CloserEndOffset) return false;
            int count = map.SourceStarts.Length;
            int[] order = map.SourceOrder;
            int lo = 0, hi = count - 1, posA = -1;
            while (lo <= hi) {
                int mid = lo + ((hi - lo) >> 1);
                int tok = order != null ? order[mid] : mid;
                if (map.SourceStarts[tok] <= from) { posA = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (posA < 0) return false;
            while (posA > 0 && map.SourceStarts[order != null ? order[posA - 1] : posA - 1] == from) posA--;
            int a = order != null ? order[posA] : posA;
            if (map.SourceStarts[a] != from) return false;
            if (a > 0 && map.SourceStarts[a - 1] < from && map.SourceEnds[a - 1] > from) return false;
            lo = 0; hi = count - 1;
            int posB = -1;
            while (lo <= hi) {
                int mid = lo + ((hi - lo) >> 1);
                int tok = order != null ? order[mid] : mid;
                if (map.SourceStarts[tok] < to) { posB = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            if (posB < 0) return false;
            int b = order != null ? order[posB] : posB;
            if (b < a || to > map.SourceEnds[b] || to < map.MinCoverEnds[b]) return false;
            if (b + 1 < count && map.SourceEnds[b] == map.SourceEnds[b + 1] && map.SourceStarts[b + 1] < map.SourceEnds[b])
                return false;
            unitId = map.UnitIds != null ? map.UnitIds[a] : -1;
            if (unitId < 0) return false;
            for (int i = a; i <= b; i++) {
                if (map.Protected[i]) return false;
                if (map.UnitIds[i] != unitId) return false;
                if (i < b) {
                    bool sameMulti = map.SourceEnds[i] == map.SourceEnds[i + 1] && map.SourceStarts[i + 1] < map.SourceEnds[i];
                    if (!sameMulti && map.SourceEnds[i] != map.SourceStarts[i + 1]) return false;
                }
            }
            if (map.SourceEnds[b] > finalEnd) finalEnd = map.SourceEnds[b];
            finalReplacement = HtmlTableModel.HtmlEscapeCellText(replacement);
            int unitTokenStart = map.UnitTokenStarts[unitId];
            unitLocalStart = a - unitTokenStart;
            unitLocalEnd = (b + 1) - unitTokenStart;
            return true;
        }
        HtmlTableWorkingState GetHtmlTableWorkingState(HtmlTableVisibleMap map) {
            if (replaceBatchActive) {
                if (replaceBatchStates == null) replaceBatchStates = new Dictionary<HtmlTableVisibleMap, HtmlTableWorkingState>();
                HtmlTableWorkingState existing;
                if (replaceBatchStates.TryGetValue(map, out existing)) return existing;
                int unitCount = map.UnitTexts == null ? 0 : map.UnitTexts.Length;
                var created = new HtmlTableWorkingState {
                    ProposedSource = new StringBuilder(map.Source ?? string.Empty),
                    ExpectedUnitTexts = unitCount > 0 ? new string[unitCount] : null,
                    UnitEdits = unitCount > 0 ? new List<HtmlTableUnitEdit>[unitCount] : null,
                    MinAppliedOffset = int.MaxValue
                };
                replaceBatchStates[map] = created;
                return created;
            }
            int uCount = map.UnitTexts == null ? 0 : map.UnitTexts.Length;
            string currentSrc = map.Source ?? Document.GetText(map.OpenerOffset, map.CloserEndOffset - map.OpenerOffset);
            return new HtmlTableWorkingState {
                ProposedSource = new StringBuilder(currentSrc),
                ExpectedUnitTexts = uCount > 0 ? new string[uCount] : null,
                UnitEdits = uCount > 0 ? new List<HtmlTableUnitEdit>[uCount] : null,
                MinAppliedOffset = int.MaxValue
            };
        }
        bool TryApplyHtmlTableReplace(HtmlTableVisibleMap map, int from, int to, string replacement) {
            int finalEnd;
            string finalReplacement;
            int unitId, uStart, uEnd;
            if (!TryPlanHtmlTableReplace(map, from, to, replacement, out finalEnd, out finalReplacement, out unitId, out uStart, out uEnd))
                return false;
            if (replaceBatchActive && finalEnd > replaceBatchMinAppliedOffset)
                return false;
            HtmlTableWorkingState state = GetHtmlTableWorkingState(map);
            int relFrom = from - map.OpenerOffset;
            int relEnd = finalEnd - map.OpenerOffset;
            if (relFrom < 0 || relEnd < relFrom || relEnd > state.ProposedSource.Length) return false;
            if (replaceBatchActive && finalEnd > state.MinAppliedOffset) return false;
            var candidate = new StringBuilder(state.ProposedSource.ToString());
            candidate.Remove(relFrom, relEnd - relFrom);
            candidate.Insert(relFrom, finalReplacement);
            string proposedSrc = candidate.ToString();
            HtmlTableVisibleMap propMap;
            if (!HtmlTableModel.ParseVisible(proposedSrc, 0, out propMap) || propMap == null || propMap.Model == null)
                return false;
            var unitEdits = state.UnitEdits[unitId] != null ? new List<HtmlTableUnitEdit>(state.UnitEdits[unitId]) : new List<HtmlTableUnitEdit>(1);
            unitEdits.Add(new HtmlTableUnitEdit { Start = uStart, End = uEnd, RawReplacement = replacement });
            string candidateExpected = NormalizeExpectedUnitText(map.UnitTexts[unitId], unitEdits);
            if (candidateExpected == null) return false;
            if (!VerifyProposedHtmlTable(map, state, propMap.Model, unitId, candidateExpected) ||
                StructureGate(from, finalEnd - from, finalReplacement)) return false;
            Editor.BeginChange();
            try { Document.Replace(from, finalEnd - from, finalReplacement); }
            finally { Editor.EndChange(); }
            if (replaceBatchActive) {
                state.ProposedSource = candidate;
                state.UnitEdits[unitId] = unitEdits;
                state.ExpectedUnitTexts[unitId] = candidateExpected;
                if (from < state.MinAppliedOffset) state.MinAppliedOffset = from;
                if (from < replaceBatchMinAppliedOffset) replaceBatchMinAppliedOffset = from;
            }
            return true;
        }
        internal bool ReplaceVisible(int from, int to, string replacement) {
            if (from < 0 || to < from || to > Document.TextLength) return false;
            if (to == from) {
                from = VisibleReplaceStart(from, to);
                if (replaceBatchActive && replaceBatchHtmlMap != null &&
                    from >= replaceBatchHtmlMap.OpenerOffset &&
                    from <= Math.Min(replaceBatchMinAppliedOffset, replaceBatchHtmlMap.CloserEndOffset))
                    return false;
                if (!InsertVisibleAt(from, replacement)) return false;
                if (replaceBatchActive && from < replaceBatchMinAppliedOffset) replaceBatchMinAppliedOffset = from;
                return true;
            }
            if (replaceBatchActive) {
                HtmlTableVisibleMap batchMap = replaceBatchHtmlMap;
                if (batchMap == null || from < batchMap.OpenerOffset || to > batchMap.CloserEndOffset) {
                    batchMap = FindHtmlMapAt(replaceBatchHtmlMaps, from);
                    if (batchMap != null) replaceBatchHtmlMap = batchMap;
                }
                if (batchMap != null && from >= batchMap.OpenerOffset &&
                    to <= replaceBatchMinAppliedOffset && to <= batchMap.CloserEndOffset) {
                    return TryApplyHtmlTableReplace(batchMap, from, to, replacement);
                }
            }
            DocumentLine line = Document.GetLineByOffset(from);
            LineInfo info = Info(line);
            DocumentLine htmlOpener = HtmlTableBlockOpener(line, info);
            if (htmlOpener != null) {
                HtmlTableVisibleMap htmlMap = null;
                if (Document != null && visibleProjection != null && visibleKey.SameAs(ProjectionKey()) && visibleProjection.HtmlMaps != null)
                    htmlMap = FindHtmlMapAt(visibleProjection.HtmlMaps, from);
                if (htmlMap != null || HtmlTableTryBuildVisibleMap(htmlOpener, out htmlMap)) {
                    if (replaceBatchActive) replaceBatchHtmlMap = htmlMap;
                    return TryApplyHtmlTableReplace(htmlMap, from, to, replacement);
                }
            }
            if (to > line.EndOffset) return false;
            from = VisibleReplaceStart(line, info, from);
            int start = from - line.Offset, end = to - line.Offset;
            if (replacement.Length==0) {
                for (int pass=0;pass<info.Replacements.Count;pass++) {
                    bool widened=false;
                    foreach (Replacement open in info.Replacements) {
                        if (open.Kind!=ReplacementKind.Hidden || open.Prefix || open.Start+open.Length!=start) continue;
                        Replacement? close=PairOf(info,open,true);
                        if (!close.HasValue || close.Value.Start!=end) continue;
                        start=open.Start;end=close.Value.Start+close.Value.Length;widened=true;break;
                    }
                    if (!widened) break;
                }
                from=line.Offset+start;to=line.Offset+end;
            }
            foreach (Replacement run in info.Replacements) {
                if (run.Length <= 0) continue;
                if (run.Start + run.Length <= start || run.Start >= end) continue;
                if (run.Kind == ReplacementKind.Hidden && !run.Prefix) continue;
                return false;
            }
            var offsets = new List<int>();
            var lengths = new List<int>();
            var texts = new List<string>();
            var kept = new List<Replacement>();
            List<MarkdownInlineSpans.Span> spans = info.Styles.Count == 0 || info.Replacements.Count == 0 ? null : LineSpans(info);
            bool blankReplacement = spans != null && spans.Count > 0 && replacement.Length > 0 && MarkdownInlineSpans.IsEdgeWhitespaceOnly(replacement);
            foreach (StyledPart part in info.Styles) {
                bool holds = part.Start <= start && start < part.Start + part.Length;
                if (!holds && (part.Start < start || part.Start >= end)) continue;
                Replacement open, close;
                bool hasClose = FindMarker(info, part.Start + part.Length, out close);
                if (holds) {
                    if (blankReplacement && hasClose &&
                        FindMarkerEndingAt(info, part.Start, out open) && IsVisibleEmphasisPair(spans, open, close) &&
                        !HasVisibleInRange(info, part.Start, start) && !HasVisibleInRange(info, end, part.Start + part.Length)) {
                        AddVisibleEdit(offsets, lengths, texts, line.Offset + open.Start, open.Length);
                        if (close.Start >= end) AddVisibleEdit(offsets, lengths, texts, line.Offset + close.Start, close.Length);
                        continue;
                    }
                    bool keepClose = replacement.Length > 0 || HasVisibleInRange(info, part.Start, start);
                    if (keepClose) {
                        if (hasClose && close.Start >= start && close.Start + close.Length <= end) {
                            Replacement pad;
                            if (info.Text[close.Start] == '`' && FindMarkerEndingAt(info, close.Start, out pad) && CodePad(info, pad) && pad.Start >= start) {
                                close.Start--; close.Length++;
                            }
                            kept.Add(close);
                        }
                    } else if (!HasVisibleInRange(info, end, part.Start + part.Length)) {
                        if (FindMarkerEndingAt(info, part.Start, out open)) AddVisibleEdit(offsets, lengths, texts, line.Offset + open.Start, open.Length);
                        if (hasClose && close.Start >= end) AddVisibleEdit(offsets, lengths, texts, line.Offset + close.Start, close.Length);
                    }
                } else if (hasClose && HasVisibleInRange(info, end, part.Start + part.Length)) {
                    if (!FindMarkerEndingAt(info, part.Start, out open) || open.Start < start) return false;
                    if (info.Text[open.Start] == '`') {
                        Replacement pad;
                        bool padded = FindMarker(info, part.Start, out pad) && CodePad(info, pad);
                        if (padded && part.Start < end) open.Length++;
                        int bodyEnd = close.Start - (padded ? 1 : 0);
                        if (info.Text[end] == '`' || (!padded && info.Text[end] == ' ' && info.Text[bodyEnd - 1] == ' ')) {
                            string body = info.Text.Substring(end, bodyEnd - end);
                            string encoded = MarkdownWriter.Code(body);
                            int edge = (encoded.Length - body.Length) / 2;
                            texts[AddVisibleEdit(offsets, lengths, texts, line.Offset + open.Start, open.Length)] = encoded.Substring(0, edge);
                            texts[AddVisibleEdit(offsets, lengths, texts, line.Offset + bodyEnd, close.Length + (padded ? 1 : 0))] = encoded.Substring(encoded.Length - edge);
                        }
                    }
                    kept.Add(open);
                } else if (hasClose && close.Start >= end) {
                    AddVisibleEdit(offsets, lengths, texts, line.Offset + close.Start, close.Length);
                }
            }
            kept.Sort(delegate(Replacement a, Replacement b) { return a.Start.CompareTo(b.Start); });
            int piece = start;
            foreach (Replacement run in kept) {
                if (run.Start < piece) continue;
                if (run.Start > piece || piece == start)
                    texts[AddVisibleEdit(offsets, lengths, texts, line.Offset + piece, run.Start - piece)] = piece == start ? replacement : string.Empty;
                piece = run.Start + run.Length;
            }
            if (piece < end)
                texts[AddVisibleEdit(offsets, lengths, texts, line.Offset + piece, end - piece)] = piece == start ? replacement : string.Empty;
            for (int i = 0; i < offsets.Count; i++)
                for (int j = i + 1; j < offsets.Count; j++)
                    if (offsets[j] > offsets[i] || (offsets[j] == offsets[i] && lengths[j] > lengths[i])) {
                        int swapOffset = offsets[i]; offsets[i] = offsets[j]; offsets[j] = swapOffset;
                        int swapLength = lengths[i]; lengths[i] = lengths[j]; lengths[j] = swapLength;
                        string swapText = texts[i]; texts[i] = texts[j]; texts[j] = swapText;
                    }
            for (int i = 0; i < offsets.Count; i++)
                if (offsets[i] < 0 || lengths[i] < 0 || offsets[i] + lengths[i] > (i == 0 ? Document.TextLength : offsets[i - 1])) return false;
            var repairs = new List<SourceEdit>();
            string planned = null;
            bool cellEdit = info.Table && !info.Delimiter && InCellEdges(info, start, end);
            if (spans != null || info.Links != null || cellEdit) {
                var preview = new StringBuilder(info.Text);
                for (int i = 0; i < offsets.Count; i++) {
                    int local = offsets[i] - line.Offset;
                    preview.Remove(local, lengths[i]).Insert(local, texts[i]);
                }
                planned = PlanVisibleEdgeRepair(line, spans, start, end, offsets, lengths, texts, preview.ToString(), repairs);
                if (info.Links != null && !PlanVisibleLinks(line, info, spans, start, end, offsets, lengths, texts, ref planned, repairs)) return false;
                if (cellEdit) {
                    int caret = start + replacement.Length;
                    string normalized = NormalizeEditedCell(info, OwningCellAt(info.Cells, start), planned, ref caret);
                    if (normalized != planned) {
                        repairs.Add(MarkdownInlineSpans.PlanMinimalRepair(planned, planned, planned.Length, normalized, caret).Edits[0]);
                        planned = normalized;
                    }
                }
            }
            if (repairs.Count == 0) {
                var plan = new List<SourceEdit>(offsets.Count);
                for (int i = 0; i < offsets.Count; i++) plan.Add(new SourceEdit(offsets[i], lengths[i], texts[i]));
                if (StructureGate(plan)) return false;
            } else if (StructureGate(line.Offset, line.Length, planned)) return false;
            int baseOffset = line.Offset;
            Editor.BeginChange();
            try {
                for (int i = 0; i < offsets.Count; i++) Document.Replace(offsets[i], lengths[i], texts[i]);
                foreach (SourceEdit edit in repairs) Document.Replace(baseOffset + edit.Offset, edit.Length, edit.Text);
            } finally { Editor.EndChange(); }
            if (replaceBatchActive) {
                for (int i = 0; i < offsets.Count; i++) {
                    if (offsets[i] < replaceBatchMinAppliedOffset) replaceBatchMinAppliedOffset = offsets[i];
                }
            }
            return true;
        }
        static bool IsVisibleEmphasisPair(List<MarkdownInlineSpans.Span> spans, Replacement open, Replacement close) {
            if (spans == null) return false;
            foreach (MarkdownInlineSpans.Span span in spans)
                if (span.Kind == MarkdownInlineSpans.SpanKind.Emphasis && span.OpenStart == open.Start && span.CloseStart == close.Start)
                    return true;
            return false;
        }
        static int VisibleMarkerAfterPlan(int at, int length, List<int> offsets, List<int> lengths, List<string> texts) {
            int delta = 0;
            for (int i = offsets.Count - 1; i >= 0; i--) {
                if (offsets[i] >= at + length) break;
                if (at < offsets[i] + lengths[i] || offsets[i] > at) return -1;
                delta += texts[i].Length - lengths[i];
            }
            return at + delta;
        }
        static int VisibleAfterRepairs(int at, List<SourceEdit> repairs) {
            for (int i = 0; i < repairs.Count; i++) {
                SourceEdit edit = repairs[i];
                if (at < edit.Offset) continue;
                if (at < edit.Offset + edit.Length && edit.Text.Length == 0) at = repairs[++i].Offset + (at - edit.Offset);
                else at += edit.Text.Length - edit.Length;
            }
            return at;
        }
        static string PlanVisibleEdgeRepair(DocumentLine line, List<MarkdownInlineSpans.Span> spans,
            int start, int end, List<int> offsets, List<int> lengths, List<string> texts, string preview, List<SourceEdit> repairs) {
            if (spans == null) return preview;
            var markers = new List<MarkdownInlineSpans.Restored>();
            var underscores = new List<MarkdownInlineSpans.Span>();
            bool touchesEdge = false;
            foreach (MarkdownInlineSpans.Span span in spans) {
                if (span.Kind != MarkdownInlineSpans.SpanKind.Emphasis || end < span.OpenStart + span.OpenLen || start > span.CloseStart)
                    continue;
                int open = VisibleMarkerAfterPlan(line.Offset + span.OpenStart, span.OpenLen, offsets, lengths, texts);
                if (open < 0) continue;
                int close = VisibleMarkerAfterPlan(line.Offset + span.CloseStart, span.CloseLen, offsets, lengths, texts);
                if (close < 0) continue;
                markers.Add(new MarkdownInlineSpans.Restored { Pos = open - line.Offset, Len = span.OpenLen, Opener = true, EdgeFlanking = true });
                markers.Add(new MarkdownInlineSpans.Restored { Pos = close - line.Offset, Len = span.CloseLen, Opener = false, EdgeFlanking = true });
                if (MarkdownInlineSpans.IsUnderscorePair(span)) {
                    var pair = span;
                    pair.OpenStart = open - line.Offset; pair.CloseStart = close - line.Offset;
                    underscores.Add(pair);
                }
                if (start <= span.OpenStart + span.OpenLen || end >= span.CloseStart) touchesEdge = true;
            }
            if (!touchesEdge) return preview;
            markers.Sort(delegate(MarkdownInlineSpans.Restored a, MarkdownInlineSpans.Restored b) { return a.Pos.CompareTo(b.Pos); });
            string result = MarkdownInlineSpans.RepairEdgeWhitespace(preview, markers, delegate(int at, int length, int target) {
                repairs.Add(new SourceEdit(at, length, string.Empty));
                repairs.Add(new SourceEdit(target, 0, preview.Substring(at, length)));
            });
            foreach (var original in underscores) {
                var pair = original;
                pair.OpenStart = VisibleAfterRepairs(pair.OpenStart, repairs);
                pair.CloseStart = VisibleAfterRepairs(pair.CloseStart, repairs);
                var retained = new List<MarkdownInlineSpans.Span> { pair };
                int at = pair.OpenStart;
                var fixes = MarkdownInlineSpans.UnderscoreRepairs(retained, result, at, at, string.Empty);
                if (fixes.Count == 0) {
                    at = pair.CloseStart + pair.CloseLen;
                    fixes = MarkdownInlineSpans.UnderscoreRepairs(retained, result, at, at, string.Empty);
                }
                if (fixes.Count == 0) continue;
                int body = pair.OpenStart + pair.OpenLen, newBody;
                string fixedText = MarkdownInlineSpans.ReplaceWithRepairs(result, body, body, string.Empty, fixes, out newBody);
                int newClose = newBody + pair.CloseStart - body;
                int tail = result.Length - pair.CloseStart - pair.CloseLen;
                repairs.Add(new SourceEdit(pair.CloseStart, pair.CloseLen, fixedText.Substring(newClose, fixedText.Length - tail - newClose)));
                repairs.Add(new SourceEdit(pair.OpenStart, pair.OpenLen, fixedText.Substring(pair.OpenStart, newBody - pair.OpenStart)));
                result = fixedText;
            }
            return result;
        }
        bool PlanVisibleLinks(DocumentLine line, LineInfo info, List<MarkdownInlineSpans.Span> spans, int start, int end,
            List<int> offsets, List<int> lengths, List<string> texts, ref string planned, List<SourceEdit> repairs) {
            foreach (LinkPart link in info.Links) {
                int last = link.Start + link.Length;
                if (link.Length <= 0 || end <= link.Start || start >= last) continue;
                Replacement open, close;
                if (info.Text[link.Start] == '<' && info.Text[last - 1] == '>' &&
                    FindMarker(info, link.Start, out open) && open.Length == 1 &&
                    FindMarkerEndingAt(info, last, out close) && close.Length == 1 && AutolinkEnd(info.Text, link.Start) == last) {
                    if (start <= link.Start && end >= last) continue;
                    if (start < open.Start + open.Length || end > close.Start) return false;
                    continue;
                }
                if (start <= link.Start && end >= last) continue;
                if (!FindMarker(info, link.Start, out open) || !FindMarkerEndingAt(info, last, out close)) return false;
                int body = open.Start + open.Length;
                bool partial = HasVisibleInRange(info, body, start) || HasVisibleInRange(info, end, close.Start);
                bool paired = false;
                if (spans != null) foreach (var span in spans) {
                    if ((span.Kind == MarkdownInlineSpans.SpanKind.Link || span.Kind == MarkdownInlineSpans.SpanKind.Tag) &&
                        span.OpenStart == open.Start && span.CloseStart == close.Start) { paired = true; break; }
                }
                if (!paired) {
                    if (partial) return false;
                    continue;
                }
                int left = VisibleMarkerAfterPlan(line.Offset + open.Start, open.Length, offsets, lengths, texts);
                int right = VisibleMarkerAfterPlan(line.Offset + close.Start, close.Length, offsets, lengths, texts);
                if (left < 0 && right < 0 && !partial) continue;
                if (left < 0 || right < 0) return false;
                left = VisibleAfterRepairs(left - line.Offset, repairs);
                right = VisibleAfterRepairs(right - line.Offset, repairs);
                string label = info.Text.Substring(body, close.Start - body);
                string newLabel = planned.Substring(left + open.Length, right - left - open.Length);
                if (newLabel.IndexOfAny(new[] { '\r', '\n' }) >= 0) return false;
                string closer = info.Text.Substring(close.Start, close.Length);
                if (label != newLabel && link.Url != null && link.Url.StartsWith("ref:", StringComparison.Ordinal) &&
                    (closer == "]" || (closer.StartsWith("][", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(closer.Substring(2, closer.Length - 3))))) {
                    string explicitId = "][" + (info.Table ? ReferenceTable.LinkId(label) : link.Url.Substring(4)) + "]";
                    repairs.Add(new SourceEdit(right, close.Length, explicitId));
                    planned = planned.Remove(right, close.Length).Insert(right, explicitId);
                    closer = explicitId;
                }
                var parsed = new LineInfo { Text = planned, Table = info.Table };
                ParseInline(parsed, 0, this);
                bool preserved = false;
                if (parsed.Links != null) foreach (LinkPart item in parsed.Links)
                    if (item.Start == left && item.Start + item.Length == right + closer.Length && item.Url == link.Url) { preserved = true; break; }
                if (!preserved) return false;
            }
            return true;
        }
        static bool HasVisibleInRange(LineInfo info, int from, int to) {
            if (info == null || info.Text == null) return false;
            int end = Math.Min(to, info.Text.Length);
            for (int p = Math.Max(0, from); p < end; p++) {
                if (IsInlineFlankingWhitespace(info.Text[p])) continue;
                bool hidden = false;
                foreach (Replacement run in info.Replacements) {
                    if (run.Kind == ReplacementKind.Hidden && run.Length > 0 && p >= run.Start && p < run.Start + run.Length) {
                        hidden = true;
                        break;
                    }
                }
                if (!hidden) return true;
            }
            return false;
        }
        static bool FindMarker(LineInfo info, int at, out Replacement run) {
            foreach (Replacement candidate in info.Replacements) {
                if (candidate.Kind != ReplacementKind.Hidden || candidate.Prefix || candidate.Length <= 0) continue;
                if (candidate.Start == at) { run = candidate; return true; }
            }
            run = new Replacement(); return false;
        }
        static bool FindMarkerEndingAt(LineInfo info, int at, out Replacement run) {
            foreach (Replacement candidate in info.Replacements) {
                if (candidate.Kind != ReplacementKind.Hidden || candidate.Prefix || candidate.Length <= 0) continue;
                if (candidate.Start + candidate.Length == at) { run = candidate; return true; }
            }
            run = new Replacement(); return false;
        }
        static int AddVisibleEdit(List<int> offsets, List<int> lengths, List<string> texts, int offset, int length) {
            for (int i = 0; i < offsets.Count; i++) if (offsets[i] == offset && lengths[i] == length) return i;
            offsets.Add(offset); lengths.Add(length); texts.Add("");
            return offsets.Count - 1;
        }
        readonly List<CollapsedLineSection> referenceSections = new List<CollapsedLineSection>();
        CollapsedLineSection SectionAt(DocumentLine line) {
            if (line == null) return null;
            int number = line.LineNumber;
            for (int i = referenceSections.Count - 1; i >= 0; i--) {
                CollapsedLineSection section = referenceSections[i];
                if (!section.IsCollapsed) { referenceSections.RemoveAt(i); continue; }
                if (section.Start.LineNumber <= number && number <= section.End.LineNumber) return section;
            }
            return null;
        }
        bool FoldedReference(DocumentLine line) { return SectionAt(line) != null; }
        internal CollapsedLineSection ReferenceBelow(DocumentLine line) {
            if (line == null || line.NextLine == null) return null;
            foreach (CollapsedLineSection section in referenceSections)
                if (section.IsCollapsed && section.Start == line.NextLine) return section;
            return null;
        }
        bool MergeHost(DocumentLine line) {
            LineInfo info = Info(line);
            if (info.Table || info.Delimiter || info.SetextUnderline > 0 || HtmlTableNoMerge(line, info)) return false;
            if (DetailsCovering(line) != null) return false;
            if ((info.MathRemaining > 0 || info.Before.Fence != '\0') && mathSections.Covering(line) != null) return false;
            return !(info.Setext && HideDelimiter(line));
        }
        sealed class DefinitionRun {
            internal DocumentLine Start, End;
            internal bool Before = true, After = true;
        }
        List<DefinitionRun> refRuns = new List<DefinitionRun>();
        DefinitionRun pendingRun;
        DispatcherOperation refRunWork;
        void InvalidateReferenceRun() {
            if (refRunWork != null) { refRunWork.Abort(); refRunWork = null; }
            pendingRun = null;
            if (refRuns.Count != 0) refRuns = new List<DefinitionRun>();
        }
        int ReferenceRunIndex(int first) {
            int low = 0, high = refRuns.Count;
            while (low < high) {
                int mid = low + (high - low) / 2;
                if (refRuns[mid].End.LineNumber < first) low = mid + 1;
                else high = mid;
            }
            return low;
        }
        bool UncollapseReferenceOverlap(int firstLine, int lastLine) {
            bool any = false;
            for (int i = referenceSections.Count - 1; i >= 0; i--) {
                CollapsedLineSection section = referenceSections[i];
                bool dead = !section.IsCollapsed || section.Start == null || section.End == null || section.Start.IsDeleted || section.End.IsDeleted;
                if (!dead && !(section.Start.LineNumber <= lastLine && section.End.LineNumber >= firstLine)) continue;
                if (section.IsCollapsed) { section.Uncollapse(); any = true; }
                referenceSections.RemoveAt(i);
            }
            return any;
        }
        bool ReferenceExactOnly(DocumentLine start, DocumentLine end) {
            bool exact = false;
            foreach (CollapsedLineSection section in referenceSections) {
                if (!section.IsCollapsed || section.Start == null || section.End == null || section.Start.IsDeleted || section.End.IsDeleted) return false;
                if (section.Start == start && section.End == end) { if (exact) return false; exact = true; }
                else if (section.Start.LineNumber <= end.LineNumber && section.End.LineNumber >= start.LineNumber) return false;
            }
            return exact;
        }
        internal bool SyncReference(DocumentLine line) {
            if (line == null || line.IsDeleted) return false;
            LineInfo info = Info(line);
            if (!info.RefDefinition || DetailsCovering(line) != null) return false;
            if (!HideReference(info, line)) return UncollapseReferenceOverlap(line.LineNumber, line.LineNumber);
            DocumentLine start, end;
            if (!ReferenceRun(line, out start, out end)) return false;
            DocumentLine above = start.PreviousLine;
            bool hide = above != null && !FoldedReference(above) && MergeHost(above);
            if (!hide) return UncollapseReferenceOverlap(start.LineNumber, end.LineNumber);
            if (ReferenceExactOnly(start, end)) return false;
            UncollapseReferenceOverlap(start.LineNumber, end.LineNumber);
            referenceSections.Add(View.CollapseLines(start, end));
            return true;
        }
        bool ReferenceRun(DocumentLine line, out DocumentLine start, out DocumentLine end) {
            start = end = line;
            int number = line.LineNumber;
            int index = ReferenceRunIndex(number);
            DefinitionRun raw;
            if (index < refRuns.Count && refRuns[index].Start.LineNumber <= number) raw = refRuns[index];
            else {
                if (pendingRun != null) return false;
                raw = pendingRun = new DefinitionRun { Start = line, End = line };
                if (!ScanReferenceRun(raw, index)) return false;
            }
            int rawStart = raw.Start.LineNumber, rawEnd = raw.End.LineNumber;
            int from = rawStart, to = rawEnd;
            if (caretLine < number) from = Math.Max(from, caretLine + 1);
            if (caretLine > number) to = Math.Min(to, caretLine - 1);
            if (HasSelectionLines(selectionStart, selectionEnd)) {
                if (selectionEnd < number) from = Math.Max(from, selectionEnd + 1);
                if (selectionStart > number) to = Math.Min(to, selectionStart - 1);
            }
            start = from == rawStart ? raw.Start : Document.GetLineByNumber(from);
            end = to == rawEnd ? raw.End : Document.GetLineByNumber(to);
            return true;
        }
        bool ScanReferenceRun(DefinitionRun run, int index) {
            int remaining = KeystrokeBlockScanLimit;
            while ((run.Before || run.After) && remaining-- > 0) {
                DocumentLine next = run.Before ? run.Start.PreviousLine : run.End.NextLine;
                bool definition = false;
                if (next != null) {
                    bool cached = lines.ContainsKey(next);
                    LineInfo info = Info(next);
                    if (!cached) lines.Remove(next);
                    if (!info.StateKnown) { pendingRun = null; return false; }
                    definition = info.RefDefinition;
#if PROBES
                    DiagReferenceScanLines++;
#endif
                }
                if (run.Before) {
                    if (definition) run.Start = next;
                    else run.Before = false;
                } else if (definition) run.End = next;
                else run.After = false;
            }
            if (!run.Before && !run.After) {
                refRuns.Insert(index, run);
                pendingRun = null;
                return true;
            }
            refRunWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                refRunWork = null;
                if (disposed || pendingRun != run) return;
                if (ScanReferenceRun(run, index)) View.Redraw();
            }));
            return false;
        }
        void ClearReferenceSections() {
            foreach (CollapsedLineSection section in referenceSections) if (section.IsCollapsed) section.Uncollapse();
            referenceSections.Clear();
            InvalidateReferenceRun();
            ClearMathSections();
        }
        sealed class RenderedFoldIndex {
            sealed class Fold : IComparable<Fold> {
                internal TextAnchor Anchor;
                internal DocumentLine Opener;
                internal CollapsedLineSection Section;
                internal int Bound;
                internal bool IncludeOverlap;
                int Start { get { return Anchor == null ? Bound : Anchor.Offset; } }
                int End { get { return Section != null && Section.IsCollapsed && Section.End != null && !Section.End.IsDeleted ? Section.End.EndOffset : Start; } }
                public int CompareTo(Fold other) {
                    // Rendered bodies are disjoint, so a lower-bound probe can also include the covering predecessor.
                    if (IncludeOverlap) return Start.CompareTo(other.End);
                    if (other.IncludeOverlap) return End.CompareTo(other.Start);
                    return Start.CompareTo(other.Start);
                }
            }
            readonly TextDocument document;
            readonly Dictionary<DocumentLine, Fold> byOpener = new Dictionary<DocumentLine, Fold>();
            readonly SortedSet<Fold> sorted = new SortedSet<Fold>();
            internal RenderedFoldIndex(TextDocument document) { this.document = document; }
            internal int Count { get { return byOpener.Count; } }
            internal bool ContainsKey(DocumentLine opener) { return byOpener.ContainsKey(opener); }
            internal bool TryGetValue(DocumentLine opener, out CollapsedLineSection section) {
                Fold fold;
                section = byOpener.TryGetValue(opener, out fold) ? fold.Section : null;
                return section != null;
            }
            internal void Add(DocumentLine opener, CollapsedLineSection section) {
                TextAnchor anchor = document.CreateAnchor(opener.Offset);
                anchor.MovementType = AnchorMovementType.BeforeInsertion;
                var fold = new Fold { Anchor = anchor, Opener = opener, Section = section };
                byOpener.Add(opener, fold);
                sorted.Add(fold);
            }
            internal void Remove(DocumentLine opener) {
                Fold fold;
                if (!byOpener.TryGetValue(opener, out fold)) return;
                sorted.Remove(fold);
                byOpener.Remove(opener);
            }
            internal void Clear() {
                foreach (Fold fold in byOpener.Values) if (fold.Section.IsCollapsed) fold.Section.Uncollapse();
                byOpener.Clear();
                sorted.Clear();
            }
            SortedSet<Fold> Overlapping(int first, int last) {
                return sorted.GetViewBetween(new Fold { Bound = first, IncludeOverlap = true }, new Fold { Bound = last });
            }
            internal DocumentLine Covering(DocumentLine line) {
                if (Count == 0) return null;
                int at = line.Offset;
                Fold fold = Overlapping(at, at).Min;
                return fold != null && fold.Opener != line && fold.Section.IsCollapsed ? fold.Opener : null;
            }
            internal List<DocumentLine> Affected(DocumentLine first, DocumentLine last, bool includePrevious) {
                int from = includePrevious && first.PreviousLine != null ? first.PreviousLine.Offset : first.Offset;
                int to = last.NextLine == null ? last.Offset : last.NextLine.Offset;
                List<DocumentLine> result = null;
                foreach (Fold fold in Overlapping(from, to)) {
                    if (result == null) result = new List<DocumentLine>();
                    result.Add(fold.Opener);
                }
                return result;
            }
        }
        readonly RenderedFoldIndex mathSections;
        bool ReleaseRenderedFoldBelow(DocumentLine opener) {
            CollapsedLineSection section;
            if (!mathSections.TryGetValue(opener, out section)) return false;
            mathSections.Remove(opener);
            if (!section.IsCollapsed) return false;
            section.Uncollapse();
            return true;
        }
        void ReleaseRenderedFoldsCovering(DocumentLine summary, DocumentLine target) {
            DocumentLine host = mathSections.Covering(target);
            if (host != null && host.LineNumber > summary.LineNumber) ReleaseRenderedFoldBelow(host);
        }
        internal void PrepareMath(DocumentLine opener, bool fold) {
            if (!fold || IsDetailsCollapsedLine(opener)) { ReleaseRenderedFoldBelow(opener); return; }
            CollapsedLineSection section;
            LineInfo info = Info(opener);
            int last = opener.LineNumber + info.MathCount;
            if (mathSections.TryGetValue(opener, out section)) {
                if (info.MathCount > 0 && section.IsCollapsed && section.Start == opener.NextLine && section.End.LineNumber == last) return;
                ReleaseRenderedFoldBelow(opener);
            }
            if (info.MathCount <= 0 || opener.NextLine == null || last > Document.LineCount) return;
            FoldRenderedBlock(opener, Document.GetLineByNumber(last));
        }
        void FoldRenderedBlock(DocumentLine opener, DocumentLine closer) {
            mathSections.Add(opener, CollapseBlockBody(opener, closer));
        }
        CollapsedLineSection CollapseBlockBody(DocumentLine host, DocumentLine closer) {
            DocumentLine start = host.NextLine;
            for (DocumentLine line = start; ; line = line.NextLine) {
                ReleaseFoldBelow(line, false);
                if (line == closer) break;
            }
            return View.CollapseLines(start, closer);
        }
        internal CollapsedLineSection MathBelow(DocumentLine line) {
            if (mathSections.Count == 0 || line == null || line.NextLine == null) return null;
            CollapsedLineSection section;
            return mathSections.TryGetValue(line, out section) && section.IsCollapsed && section.Start == line.NextLine ? section : null;
        }
        void ClearMathSections() {
            mathSections.Clear();
            HtmlTableForgetTop();
            MermaidForgetTop();
        }
        void PrepareMathSections(DocumentLine first, DocumentLine last, bool lineBreak) {
            if (mathSections.Count == 0) return;
            List<DocumentLine> release = mathSections.Affected(first, last, lineBreak || first != last);
            if (release == null) return;
            foreach (DocumentLine opener in release) {
                ReleaseRenderedFoldBelow(opener);
                OnRenderedFoldSectionReleased(opener);
            }
        }
        void OnRenderedFoldSectionReleased(DocumentLine opener) {
            HtmlTableOnFoldReleased(opener);
            MermaidOnFoldReleased(opener);
        }
        DispatcherOperation referenceSync;
        void QueueReferenceSync() {
            if (disposed || referenceSync != null) return;
            referenceSync = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                referenceSync = null;
                if (disposed || !View.VisualLinesValid) return;
                if (SyncVisibleReferences()) View.Redraw();
            }));
        }
        bool SyncVisibleReferences() {
            if (!View.VisualLinesValid) { QueueReferenceSync(); return false; }
            bool changed = false;
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                DocumentLine at = line.FirstDocumentLine;
                if (SyncReference(at)) changed = true;
                if (SyncReference(at.NextLine)) changed = true;
                if (SyncReference(at.PreviousLine)) changed = true;
            }
            return changed;
        }
        static string ImageLabelOf(Settings settings) {
            if (settings == null) return "[이미지: ";
            Func<string,string> translate = settings.Translate;
            return translate == null ? "[이미지: " : translate("[이미지: ");
        }
        internal void Update(Settings next) {
            if (next == null) throw new ArgumentNullException("next");
            if (disposed) return;
            if (next.HideMarkers != markersWereHidden || next.ReadOnly != Options.ReadOnly) { ClearDashTyping();ClearRuleTyping(); }
            string nextImageLabel = ImageLabelOf(next);
            if (next.FontSize == Options.FontSize && next.Family == Options.Family && next.LinePercent == Options.LinePercent &&
                next.Dark == Options.Dark && next.TextColor == Options.TextColor && next.WordWrap == Options.WordWrap &&
                string.Equals(next.BaseDirectory, Options.BaseDirectory, StringComparison.Ordinal) &&
                string.Equals(nextImageLabel, imageLabel, StringComparison.Ordinal)) {
                bool markersChanged = next.HideMarkers != markersWereHidden;
                bool readOnlyChanged = next.ReadOnly != Options.ReadOnly;
                bool reveal = readOnlyChanged || markersChanged || next.HeadingMarks != Options.HeadingMarks || next.HeadingHash != Options.HeadingHash;
                bool markersTurnedOn = next.HideMarkers && !markersWereHidden;
                markersWereHidden = next.HideMarkers;
                Options = next;
                ClearCodeCopyHover();
                ApplyHideMarkersInteraction(markersTurnedOn);
                if (markersChanged || readOnlyChanged) {
                    if (!frozen) ReadActive(out caretLine, out selectionStart, out selectionEnd);
                    lines.Clear(); previousRowLine = null; previousRow = null; rawVisualLines.Clear();
                }
                if (reveal) { ClearReferenceSections(); View.Redraw(); }
                if (!Object.ReferenceEquals(next.Toc, Toc)) { Toc = next.Toc; View.Redraw(); }
                QueueCaretGuard();
                return;
            }
            bool font = next.Family != glyphFamily || next.FontSize != glyphSize;
            bool baseDirectory = !string.Equals(next.BaseDirectory, imageBase, StringComparison.Ordinal);
            bool markersSwitched = next.HideMarkers && !markersWereHidden;
            markersWereHidden = next.HideMarkers;
            Options = next;
            Toc = next.Toc;
            ClearCodeCopyHover();
            imageLabel = nextImageLabel;
            ApplyHideMarkersInteraction(markersSwitched);
            QueueCaretGuard();
            Colors = new Palette(next.Dark, next.TextColor);
            CellDefaults=new TextRunProperties[] {new CellProperties(next,Colors,false),new CellProperties(next,Colors,true)};
            Array.Clear(numberMetrics,0,numberMetrics.Length);
            if (font) {
                glyphs = new GlyphMeasure(new FontFamily(next.Family), next.FontSize);
                glyphFamily = next.Family;
                glyphSize = next.FontSize;
            }
            if (tableWork != null) { tableWork.Abort(); tableWork = null; }
            tableIdle.Stop();
            tables.Clear();
            if (!frozen) ReadActive(out caretLine, out selectionStart, out selectionEnd);
            lines.Clear();previousRowLine=null;previousRow=null;rawVisualLines.Clear();
            ClearReferenceSections();
            if (baseDirectory) {
                images.Dispose();
                images = new ImageCache(this);
                imageBase = next.BaseDirectory;
            }
            View.Redraw();
        }
        void ReadActive(out int caret, out int start, out int end) {
            caret = Editor.TextArea.Caret.Line;
            start = end = 0;
            if (!Editor.TextArea.Selection.IsEmpty) {
                ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
                start = Document.GetLineByOffset(Math.Min(segment.Offset, Document.TextLength)).LineNumber;
                end = Document.GetLineByOffset(Math.Min(segment.EndOffset, Document.TextLength)).LineNumber;
            }
        }
        static bool Active(int number, int caret, int start, int end) {
            return number == caret || (HasSelectionLines(start, end) && number >= start && number <= end);
        }
        static bool HasSelectionLines(int start, int end) {
            return start >= 1 && end >= start;
        }
        void ActiveChanged(object sender, EventArgs e) {
            if (disposed || Editor.Document != Document) return;
            if (!tableVerticalMove) tableVerticalColumn=-1;
            if (dashTypingDocument != null && Editor.TextArea.Caret.Line != dashTypingLine) ClearDashTyping();
            if (ruleTypingDocument != null && Editor.TextArea.Caret.Line != ruleTypingLine) ClearRuleTyping();
            if (Document.IsInUpdate) { pendingActiveChange = true; return; }
            RunActiveChangedBody();
        }
        bool pendingActiveChange, activeEditPending;
        DispatcherOperation activeFlushWork;
        void QueueActiveFlush() {
            if (disposed || activeFlushWork != null) return;
            activeFlushWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate {
                activeFlushWork = null;
                if (!pendingActiveChange || disposed || scrolling || Editor.Document != Document || Document.IsInUpdate) return;
                pendingActiveChange = false;
                RunActiveChangedBody();
            }));
        }
        void DocumentUpdateFinished(object sender, EventArgs e) {
            bool pending = pendingActiveChange;
            pendingActiveChange = false;
            if (!pending || disposed || Editor.Document != Document || Document.IsInUpdate) return;
            RunActiveChangedBody();
        }
        void RunActiveChangedBody() {
            EnsureDetailsExpandedAt();
            if (frozen) {
                if (pressFromMouse && Mouse.LeftButton == MouseButtonState.Released) ScheduleRelease();
                return;
            }
            ApplyActiveChange();
            if (compositionLive || Editor.ImeBusy) QueueComposition();
        }
        void ApplyActiveChange() {
            if (disposed || Editor.Document != Document) return;
            if (scrolling) { pendingActiveChange = true; QueueActiveFlush(); return; }
            if (Document.IsInUpdate) { pendingActiveChange = true; return; }
            if (closeSpacePending && (!Editor.TextArea.Selection.IsEmpty || Editor.TextArea.Caret.Offset != closeSpaceCaret)) {
                closeSpacePending = false;
                if (!Editor.TextArea.Selection.IsEmpty) Editor.NotifyToolsChanged();
            }
            if (closeWordCaret >= 0 && (!Editor.TextArea.Selection.IsEmpty || Editor.TextArea.Caret.Offset != closeWordCaret)) closeWordCaret = -1;
            if (closeEndCaret >= 0 && (!Editor.TextArea.Selection.IsEmpty || Editor.TextArea.Caret.Offset != closeEndCaret)) ClearStyleEnded();
            SnapHiddenCaret();
            NormalizeTableCaret();
            int nextCaret, nextStart, nextEnd;
            ReadActive(out nextCaret, out nextStart, out nextEnd);
            lastActiveLine = nextCaret;
            int nextTouch = MathTouchAt(nextCaret);
            bool touchChanged = nextTouch != mathTouch;
            int oldTouchLine = mathTouchLine;
            mathTouch = nextTouch;
            mathTouchLine = nextTouch < 0 ? 0 : nextCaret;
            int nextOffset = Editor.TextArea.Caret.Offset;
            bool endStopMoved = nextOffset != activeOffset && selectionStart == 0 && nextStart == 0 &&
                (nextOffset == Document.TextLength || activeOffset == Document.TextLength);
            bool rawStale = (nextCaret >= 1 && nextCaret <= Document.LineCount && RawMismatch(View.GetVisualLine(nextCaret))) ||
                HasRawVisualLineMismatch();
            bool editPending = activeEditPending;
            activeEditPending = false;
            if (!rawStale && nextCaret == caretLine && nextStart == selectionStart && nextEnd == selectionEnd && !touchChanged && !endStopMoved) {
                activeOffset = nextOffset;
                RefreshActiveTableLead(nextCaret, nextOffset);
                if (!editPending) return;
            }
            int oldCaretLine = caretLine, oldStart = selectionStart, oldEnd = selectionEnd;
            bool activeRangeChanged = nextCaret != oldCaretLine || nextStart != oldStart || nextEnd != oldEnd;
            caretLine = nextCaret;
            selectionStart = nextStart;
            selectionEnd = nextEnd;
            activeOffset = nextOffset;
            DocumentLine caretDocumentLine=Document.GetLineByNumber(nextCaret);
            if(Raw(caretDocumentLine)&&caretDocumentLine.PreviousLine!=null)PrepareDelimiter(caretDocumentLine.PreviousLine,false);
            LineInfo caretMath=Info(caretDocumentLine);
            if((caretMath.MathCount>0||caretMath.MathRemaining>0)&&Raw(caretDocumentLine)){
                DocumentLine mathOpener=caretMath.MathCount>0?caretDocumentLine:caretMath.MathOpener;
                if(mathOpener!=null&&!mathOpener.IsDeleted)PrepareMath(mathOpener,false);
            }
            if (activeRangeChanged || !editPending) {
                if (mermaid != null) MermaidCaretMoved();
                if (htmlTables != null) HtmlTableCaretMoved();
            }
            // An idle typing timer must not rewrap the active row underneath the IME window.
            if (nextCaret!=oldCaretLine) {
                foreach (TableLayout table in tables) if (table.PendingRemeasure) { tableIdle.Stop(); tableIdle.Start(); break; }
            }
            DocumentLine anchor = AnchorLine(nextCaret);
            int anchorNumber = anchor == null ? 0 : anchor.LineNumber;
            bool above = false;
            if (SyncVisibleReferences()) View.Redraw();
            List<VisualLine> redraw = null;
            foreach (VisualLine line in visible) {
                ConsiderActiveVisualLine(line, oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            }
            if (oldCaretLine >= 1 && oldCaretLine <= Document.LineCount) {
                ConsiderActiveVisualLine(View.GetVisualLine(oldCaretLine), oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
                if (oldCaretLine > 1)
                    ConsiderActiveVisualLine(View.GetVisualLine(oldCaretLine - 1), oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                        touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            }
            if (nextCaret >= 1 && nextCaret <= Document.LineCount) {
                ConsiderActiveVisualLine(View.GetVisualLine(nextCaret), oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
                if (nextCaret > 1)
                    ConsiderActiveVisualLine(View.GetVisualLine(nextCaret - 1), oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                        touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            }
            for (int i = rawVisualLines.Count - 1; i >= 0; i--) {
                VisualLine candidate = rawVisualLines[i];
                if (candidate.IsDisposed || candidate.FirstDocumentLine.IsDeleted) {
                    rawVisualLines.RemoveAt(i);
                    continue;
                }
                ConsiderActiveVisualLine(candidate, oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            }
            if (HasSelectionLines(oldStart, oldEnd))
                ConsiderActiveSelectionRange(oldStart, oldEnd, oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            if (HasSelectionLines(nextStart, nextEnd))
                ConsiderActiveSelectionRange(nextStart, nextEnd, oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            if (endStopMoved) {
                LineInfo stopInfo = Info(caretDocumentLine);
                if (stopInfo.MathCount > 0 || stopInfo.MathRemaining > 0) {
                    DocumentLine stopOpener = stopInfo.MathCount > 0 ? caretDocumentLine : stopInfo.MathOpener;
                    if (stopOpener != null && !stopOpener.IsDeleted) {
                        int stopFirst, stopLast;
                        MathRange(stopInfo, caretDocumentLine, out stopFirst, out stopLast);
                        bool listed = false;
                        foreach (VisualLine seen in visible) {
                            if (seen.IsDisposed || seen.FirstDocumentLine.IsDeleted) continue;
                            int seenNumber = seen.FirstDocumentLine.LineNumber;
                            if (seenNumber >= stopFirst && seenNumber <= stopLast) { listed = true; break; }
                        }
                        if (!listed) {
                            PrepareMath(stopOpener, !Raw(stopOpener));
                            VisualLine stopLine = View.GetVisualLine(stopFirst);
                            if (stopLine != null && !stopLine.IsDisposed) {
                                if (redraw == null) redraw = new List<VisualLine>();
                                if (!redraw.Contains(stopLine)) {
                                    redraw.Add(stopLine);
                                    if (anchorNumber > 0 && stopFirst < anchorNumber) above = true;
                                }
                            }
                        }
                    }
                }
            }
            if (redraw == null) return;
            double before = 0;
            if (above) before = View.GetVisualTopByDocumentLine(anchorNumber) - View.VerticalOffset;
            var changedLines = new List<DocumentLine>(redraw.Count);
            for (int i = 0; i < redraw.Count; i++) {
                VisualLine line = redraw[i];
                changedLines.Add(line.FirstDocumentLine);
                View.Redraw(line);
            }
            for (int i = 0; i < changedLines.Count; i++) {
                VisualLine rebuilt = View.GetOrConstructVisualLine(changedLines[i]);
                if (rebuilt != null && !rebuilt.IsDisposed && Object.ReferenceEquals(rebuilt.FirstDocumentLine, changedLines[i]))
                    ReplaceVisibleLine(redraw[i], rebuilt);
            }
            if (!above || mermaidAnchorWork != null || htmlTableAnchorWork != null) return;
            View.EnsureVisualLines();
            double after = View.GetVisualTopByDocumentLine(anchorNumber) - View.VerticalOffset;
            if (Math.Abs(after - before) <= 0.5) return;
            scrolling = true;
            try { Editor.ScrollToVerticalOffset(View.VerticalOffset + (after - before)); }
            finally { scrolling = false; }
        }
        void RefreshActiveTableLead(int nextCaret, int nextOffset) {
            if (nextCaret <= 0 || Document == null || nextCaret > Document.LineCount || !String.IsNullOrEmpty(Editor.ImeCompositionText)) return;
            DocumentLine line = Document.GetLineByNumber(nextCaret);
            LineInfo info = Info(line);
            if (info == null || !info.Table || info.Delimiter || info.Cells == null || info.Cells.Count == 0 || Raw(line)) return;
            int leadCell = -1, imeLead = 0;
            if (Editor.SelectionLength == 0 && nextOffset >= line.Offset && nextOffset <= line.EndOffset) {
                int at;
                int cell = ImeCellOf(info, nextOffset - line.Offset, out at);
                if (cell >= 0) {
                    int spaces = ImeLeadOf(info.Text, at, nextOffset - line.Offset);
                    if (spaces > 0) { leadCell = cell; imeLead = spaces; }
                }
            }
            if (leadCell != info.LeadCell || imeLead != info.ImeLead) {
                VisualLine visual = View.VisualLinesValid ? View.GetVisualLine(nextCaret) : null;
                View.Redraw(line);
                if (visual != null && !visual.IsDisposed) View.GetOrConstructVisualLine(line);
            }
        }
        internal void NoteRawVisualLine(VisualLine line) {
            if (disposed || line == null || line.IsDisposed) return;
            for (int i = rawVisualLines.Count - 1; i >= 0; i--) {
                VisualLine existing = rawVisualLines[i];
                if (existing.IsDisposed || existing.FirstDocumentLine.IsDeleted) {
                    rawVisualLines.RemoveAt(i);
                } else if (Object.ReferenceEquals(existing, line)) {
                    return;
                }
            }
            rawVisualLines.Add(line);
        }
        bool RawMismatch(VisualLine line) {
            if (line == null || line.IsDisposed) return false;
            DocumentLine docLine = line.FirstDocumentLine;
            if (docLine == null || docLine.IsDeleted) return false;
            StrutElement strut = StrutOf(line);
            if (strut == null) return false;
            return strut.Raw != Raw(docLine);
        }
        bool HasRawVisualLineMismatch() {
            for (int i = rawVisualLines.Count - 1; i >= 0; i--) {
                VisualLine candidate = rawVisualLines[i];
                if (candidate.IsDisposed || candidate.FirstDocumentLine.IsDeleted) {
                    rawVisualLines.RemoveAt(i);
                    continue;
                }
                if (RawMismatch(candidate)) return true;
            }
            return false;
        }
        void ReplaceVisibleLine(VisualLine previous, VisualLine current) {
            if (visible == null || visible.Length == 0 || previous == null || current == null) return;
            for (int i = 0; i < visible.Length; i++) {
                if (Object.ReferenceEquals(visible[i], previous)) {
                    visible[i] = current;
                    return;
                }
            }
        }
        int VisibleRangeStart(DocumentLine firstInView, int fallbackStart) {
            if (firstInView != null && !firstInView.IsDeleted) return firstInView.LineNumber;
            if (visible != null) {
                for (int i = 0; i < visible.Length; i++) {
                    VisualLine candidate = visible[i];
                    if (candidate != null && !candidate.IsDisposed && !candidate.FirstDocumentLine.IsDeleted)
                        return candidate.FirstDocumentLine.LineNumber;
                }
            }
            return Math.Max(1, Math.Max(fallbackStart, caretLine - 64));
        }
        int VisibleRangeCount() {
            int maxLines = Math.Max(64, (int)Math.Ceiling(Math.Max(View.ActualHeight, 1000) / Math.Max(8, Options.FontSize)) + 16);
            return maxLines > 256 ? 256 : maxLines;
        }
        void ConsiderActiveVisualLine(VisualLine line, int oldCaretLine, int oldStart, int oldEnd,
            int nextCaret, int nextStart, int nextEnd, bool touchChanged, int oldTouchLine,
            int anchorNumber, ref List<VisualLine> redraw, ref bool above) {
            if (line == null || line.IsDisposed || line.FirstDocumentLine.IsDeleted) return;
            if (redraw != null && redraw.Contains(line)) return;
            int number = line.FirstDocumentLine.LineNumber;
            bool changed = Active(number, oldCaretLine, oldStart, oldEnd) != Active(number, nextCaret, nextStart, nextEnd);
            if (!changed && RawMismatch(line)) changed = true;
            LineInfo first = Info(line.FirstDocumentLine);
            if (!changed && touchChanged && (number == oldTouchLine || number == mathTouchLine)) changed = true;
            if (!changed && mermaid != null && MermaidFlipped(number)) changed = true;
            if (!changed && htmlTables != null && HtmlTableFlipped(number)) changed = true;
            if (!changed && (first.MathCount > 0 || first.MathRemaining > 0 || first.MathOne)) {
                int blockFirst, blockLast;
                MathRange(first, line.FirstDocumentLine, out blockFirst, out blockLast);
                changed = BlockActive(blockFirst, blockLast, oldCaretLine, oldStart, oldEnd) != BlockActive(blockFirst, blockLast, nextCaret, nextStart, nextEnd);
                if (!changed && (first.MathCount > 0 || first.MathRemaining > 0) && (oldCaretLine == blockLast || nextCaret == blockLast)) changed = true;
            }
            if (first.Header || first.Setext) {
                changed |= Active(number + 1, oldCaretLine, oldStart, oldEnd) != Active(number + 1, nextCaret, nextStart, nextEnd);
                if (changed) PrepareDelimiter(line.FirstDocumentLine, HideDelimiter(line.FirstDocumentLine));
            }
            if (changed && first.MathCount > 0) PrepareMath(line.FirstDocumentLine, !Raw(line.FirstDocumentLine));
            if (!changed) return;
            if (redraw == null) redraw = new List<VisualLine>();
            redraw.Add(line);
            if (anchorNumber > 0 && number < anchorNumber) above = true;
        }
        void ConsiderActiveSelectionRange(int rangeStart, int rangeEnd, int oldCaretLine, int oldStart, int oldEnd,
            int nextCaret, int nextStart, int nextEnd, bool touchChanged, int oldTouchLine,
            int anchorNumber, ref List<VisualLine> redraw, ref bool above) {
            int minLine = VisibleRangeStart(null, rangeStart);
            int maxLines = VisibleRangeCount();
            int from = Math.Max(rangeStart, minLine);
            int to = Math.Min(rangeEnd, Math.Min(Document.LineCount, minLine + maxLines));
            for (int n = from; n <= to; n++) {
                ConsiderActiveVisualLine(View.GetVisualLine(n), oldCaretLine, oldStart, oldEnd, nextCaret, nextStart, nextEnd,
                    touchChanged, oldTouchLine, anchorNumber, ref redraw, ref above);
            }
        }
        void VisualLineConstructionStarting(object sender, VisualLineConstructionStartEventArgs e) {
            if (disposed || Document == null || Editor.Document != Document) return;
            RedrawStaleRawVisualLines(e == null ? null : e.FirstLineInView);
        }
        void RedrawStaleRawVisualLines(DocumentLine firstInView) {
            for (int i = rawVisualLines.Count - 1; i >= 0; i--) {
                VisualLine candidate = rawVisualLines[i];
                if (candidate.IsDisposed || candidate.FirstDocumentLine.IsDeleted) {
                    rawVisualLines.RemoveAt(i);
                    continue;
                }
                if (RawMismatch(candidate)) {
                    rawVisualLines.RemoveAt(i);
                    View.Redraw(candidate);
                }
            }
            if (caretLine >= 1 && caretLine <= Document.LineCount) {
                VisualLine caretVisual = View.GetVisualLine(caretLine);
                if (RawMismatch(caretVisual)) View.Redraw(caretVisual);
            }
            if (visible != null) {
                for (int i = 0; i < visible.Length; i++) {
                    VisualLine candidate = visible[i];
                    if (RawMismatch(candidate)) View.Redraw(candidate);
                }
            }
            if (HasSelectionLines(selectionStart, selectionEnd)) {
                int minLine = VisibleRangeStart(firstInView, selectionStart);
                int maxLines = VisibleRangeCount();
                int from = Math.Max(selectionStart, minLine);
                int to = Math.Min(selectionEnd, Math.Min(Document.LineCount, minLine + maxLines));
                for (int n = from; n <= to; n++) {
                    VisualLine selectedVisual = View.GetVisualLine(n);
                    if (RawMismatch(selectedVisual)) View.Redraw(selectedVisual);
                }
            }
        }
        DocumentLine AnchorLine(int caret) {
            DocumentLine first = null;
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                if (line.FirstDocumentLine.LineNumber == caret) return line.FirstDocumentLine;
                if (first == null) first = line.FirstDocumentLine;
            }
            return first;
        }
        void ResetTableVerticalOnClick(object sender, MouseButtonEventArgs e) { tableVerticalColumn=-1; }
        void TextAreaPreviewMouseDown(object sender, MouseButtonEventArgs e) {
            if (disposed || e.Handled) return;
            Point clickPoint = e.GetPosition(View);
            ClearHoverVisuals();
            hasHoverPoint = true; hoverPoint = clickPoint;
            if (ToggleDetailsAt(clickPoint)) {
                e.Handled = true;
                View.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate {
                    if (!disposed && hasHoverPoint && View.IsMouseOver)
                        RefreshHoverAt(hoverPoint, (Keyboard.Modifiers & ModifierKeys.Control) != 0, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                }));
                return;
            }
            if (TryTocPress(e) || TryCheckbox(e) || TryLink(e)) { e.Handled = true; return; }
            if (e.ClickCount >= 2 && TryMultiClick(e.ClickCount)) {
                if (e.ClickCount == 2) {
                    BeginPress();
                    BeginWordPressDrag(Editor.SelectionStart, Editor.SelectionStart + Editor.SelectionLength);
                }
                e.Handled = true; return;
            }
            BeginPress();
            if (e.ClickCount == 1) {
                CacheClick(e);
                int anchor=Editor.CaretOffset==Editor.SelectionStart ? Editor.SelectionStart+Editor.SelectionLength : Editor.SelectionStart;
                if ((Keyboard.Modifiers & ~ModifierKeys.Shift)==0 && PlaceTableCaret(e.GetPosition(View),(Keyboard.Modifiers & ModifierKeys.Shift)!=0)) {
                    BeginTablePressDrag((Keyboard.Modifiers & ModifierKeys.Shift)!=0 ? anchor : Editor.CaretOffset);
                    e.Handled=true;
                } else if ((Keyboard.Modifiers & ~ModifierKeys.Shift)==0 && PlaceFoldHostTailCaret(e.GetPosition(View),(Keyboard.Modifiers & ModifierKeys.Shift)!=0)) {
                    e.Handled=true;
                }
            }
        }
        int tableDragAnchor=-1;
        bool tableDragPointerGuard;
        DispatcherTimer dragScrollTimer;Point dragScrollPoint;
        bool wordDrag;int wordDragAnchorStart,wordDragAnchorEnd;bool wordDragPointerGuard;
        DispatcherTimer wordScrollTimer;Point wordScrollPoint;
        static RowLayout DrawnRow(VisualLine line) {
            foreach (VisualLineElement element in line.Elements) {
                StrutElement strut=element as StrutElement;if (strut!=null) return strut.Layout;
            }
            return null;
        }
        internal Rect TableCellBox(VisualLine line,int column) {
            RowLayout row=DrawnRow(line);
            if (row==null || column<0 || column>=row.Texts.Length || row.Texts[column]==null) return Rect.Empty;
            return new Rect(row.Boundaries[column]-View.HorizontalOffset,line.VisualTop-View.VerticalOffset,row.Widths[column],line.Height);
        }
        internal bool CaretCellHorizontal(out double left,out double right) {
            left=0;right=0;
            if (disposed || !View.VisualLinesValid || Editor.Document != Document) return false;
            var caret=Editor.TextArea.Caret;
            if (caret.Line<1 || caret.Line>Document.LineCount) return false;
            DocumentLine line=Document.GetLineByNumber(caret.Line);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0 || info.Row==null) return false;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            if (visual==null) return false;
            TableRowElement element=null;
            foreach (VisualLineElement candidate in visual.Elements) { element=candidate as TableRowElement;if (element!=null) break; }
            if (element==null || !TableRowElement.RowAligned(visual,info.Row)) return false;
            int cell,textIndex;
            if (!TableCellForOffset(info,element,caret.Offset-line.Offset,out cell,out textIndex)) return false;
            Rect box=TableCellBox(visual,cell);
            if (box.IsEmpty || box.Width<=0) return false;
            left=box.Left;right=box.Right;
            return true;
        }
        internal bool CellGeometry(DocumentLine line,int cell,int textIndex,bool atWrapEnd,out double x,out double rowTop,out double rowBottom) {
            x=Double.NaN;rowTop=Double.NaN;rowBottom=Double.NaN;
            if (disposed || line==null || line.IsDeleted) return false;
            LineInfo info=Info(line);
            if (!info.Table || info.Cells==null || cell<0 || cell>=info.Cells.Count || info.Row==null) return false;
            RowLayout row=info.Row;
            if (row.Texts==null || cell>=row.Texts.Length || row.Texts[cell]==null) return false;
            List<CellSlice> slices=row.Slices[cell];
            if (slices==null || slices.Count==0) return false;
            int slice=-1;
            for (int r=0;r<slices.Count;r++) {
                int start=slices[r].Start, inside=slices[r].Start+slices[r].Length;
                if (textIndex>=start && textIndex<inside) { slice=r;break; }
                if (textIndex==inside) {
                    bool boundary=r+1<slices.Count && slices[r+1].Start==inside;
                    if (!boundary) { slice=r;break; }
                    slice=atWrapEnd ? r : r+1;
                    break;
                }
            }
            if (slice<0) slice=atWrapEnd ? slices.Count-1 : slices.Count-1;
            CellSlice part=slices[slice];
            VisualLine visual=View.GetOrConstructVisualLine(line);
            if (visual==null) return false;
            TableRowElement element=null;
            foreach (VisualLineElement candidate in visual.Elements) { element=candidate as TableRowElement;if (element!=null) break; }
            if (element==null) return false;
            if (!TableRowElement.RowAligned(visual,row)) return false;
            int column=element.SliceStartColumn(cell,slice);
            if (column<0) return false;
            TextLine own=visual.GetTextLine(column);
            int within=Math.Max(0,Math.Min(part.Length,textIndex-part.Start));
            x=visual.GetTextLineVisualXPosition(own,column+within)-View.HorizontalOffset;
            rowTop=visual.GetTextLineVisualYPosition(own,VisualYPosition.LineTop)-View.VerticalOffset;
            rowBottom=visual.GetTextLineVisualYPosition(own,VisualYPosition.LineBottom)-View.VerticalOffset;
            return true;
        }
#if PROBES
        internal bool CaretRoundTrip(DocumentLine line,out string detail) {
            detail=null;
            if (disposed || line==null || line.IsDeleted) return false;
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return false;
            if (Raw(line)) return true;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            if (visual==null) return false;
            TableRowElement element=null;
            foreach (VisualLineElement candidate in visual.Elements) { element=candidate as TableRowElement;if (element!=null) break; }
            if (element==null) return false;
            for (int column=0;column<element.VisualLength;column++) {
                int offset=element.GetRelativeOffset(column);
                if (offset<0 || offset>info.Text.Length) { detail="row="+line.LineNumber+" column "+column+" has no offset";return false; }
                if (element.StartColumn(offset)!=column) continue;
                int back=element.GetRelativeOffset(column);
                if (back!=offset) { detail="row="+line.LineNumber+" stop offset="+offset+" column="+column+" came back as "+back;return false; }
            }
            foreach (Cell cell in info.Cells) {
                foreach (int endpoint in new[]{cell.Start,cell.End}) {
                    int column=element.StartColumn(endpoint);
                    if (column<0 || column>=element.VisualLength) { detail="row="+line.LineNumber+" cell endpoint="+endpoint+" has no stop";return false; }
                }
            }
            return true;
        }
#endif
        internal bool PlaceTableCaret(Point point,bool extend) {
            int offset;
            if (!TableOffsetAtPoint(point,out offset)) return false;
            int anchor=extend ? Editor.CaretOffset==Editor.SelectionStart ? Editor.SelectionStart+Editor.SelectionLength : Editor.SelectionStart : offset;
            MoveCaretAndSelection(offset,anchor,offset,TablePositionOrigin.Pointer);
            RevealTablePointerCaret();
            return true;
        }
        void RevealTablePointerCaret() {
            Editor.TextArea.Focus();
            Rect caretRect=Editor.TextArea.Caret.CalculateCaretRectangle();
            if (!caretRect.IsEmpty) { caretRect.Inflate(5,5); View.MakeVisible(caretRect); }
        }
        internal bool TableOffsetAtPoint(Point point,out int offset) {
            offset=-1;
            if (disposed || Options.Busy) return false;
            View.EnsureVisualLines();
            Point documentPoint=point+View.ScrollOffset;
            VisualLine line=View.GetVisualLineFromVisualTop(documentPoint.Y);
            if (line==null || documentPoint.Y<line.VisualTop || documentPoint.Y>=line.VisualTop+line.Height) return false;
            LineInfo info=Info(line.FirstDocumentLine);RowLayout row=DrawnRow(line);
            if (row==null || info.Cells==null || info.Cells.Count==0 || row.Texts==null || row.Boundaries==null) return false;
            int drawnCells=Math.Min(info.Cells.Count,Math.Min(row.Texts.Length,row.Boundaries.Length-1));
            if (drawnCells<=0) return false;
            if (documentPoint.X<row.Boundaries[0]) return false;
            if (!TableRowElement.RowAligned(line,row)) return false;
            int cell=drawnCells-1;
            for (int c=0;c<drawnCells;c++) if (documentPoint.X<row.Boundaries[c+1]) { cell=c;break; }
            Cell range=info.Cells[cell];TableRowElement projection=null;
            foreach (VisualLineElement element in line.Elements) { projection=element as TableRowElement;if (projection!=null) break; }
            if (projection==null) return false;
            double x=Math.Min(Math.Max(documentPoint.X,row.Boundaries[cell]),Math.Max(row.Boundaries[cell],row.Boundaries[cell+1]-0.5));
            Point cellPoint=new Point(x,documentPoint.Y);
            int relative=documentPoint.X>=row.Boundaries[drawnCells] ? CellEdge(range,false) : projection.HitCell(line,row,cell,cellPoint);
            relative=range.Start==range.End ? CellCaretStart(range) : Math.Max(range.Start,Math.Min(range.End,relative));
            offset=line.FirstDocumentLine.Offset+relative;
            return true;
        }
        void TableCaretDrag(object sender,MouseEventArgs e) {
            if (tableDragAnchor<0 || e.LeftButton!=MouseButtonState.Pressed) return;
            TableDragStep(e.GetPosition(View));
            e.Handled=true;
        }
        internal void TableDragStep(Point point) {
            if (disposed || tableDragAnchor<0) return;
            if (tableDragPointerGuard && (Mouse.LeftButton!=MouseButtonState.Pressed || !Editor.TextArea.IsMouseCaptured)) { EndTableDrag(); return; }
            if (point.Y<0 || point.Y>View.ActualHeight) {
                dragScrollPoint=point;
                StartDragScroll();
                ExtendTableDrag(EdgePoint(point));
            } else {
                StopDragScroll();
                ExtendTableDrag(point);
            }
        }
        internal bool BeginTablePressDrag(int anchor) {
            if (!Editor.TextArea.CaptureMouse()) return false;
            tableDragAnchor=anchor;tableDragPointerGuard=true;return true;
        }
#if PROBES
        internal bool TableDragActive { get { return tableDragAnchor>=0; } }
        internal bool WordDragActive { get { return wordDrag; } }
        internal void BeginTableDrag(int anchor) { tableDragAnchor=anchor;tableDragPointerGuard=false; }
        internal void BeginTableDragWithPointerGuard(int anchor) { tableDragAnchor=anchor;tableDragPointerGuard=true; }
#endif
        internal void EndTableDrag() {
            tableDragAnchor=-1;StopDragScroll();tableDragPointerGuard=false;
            if (Editor.TextArea.IsMouseCaptured) Editor.TextArea.ReleaseMouseCapture();
        }
        bool IsBelowDocumentEnd(Point point) {
            if (disposed || Document == null || point.Y < 0) return false;
            View.EnsureVisualLines();
            double height = View.DocumentHeight;
            return height > 0 && point.Y + View.ScrollOffset.Y >= height;
        }
        void ExtendTableDrag(Point point) {
            int anchor=tableDragAnchor;if (anchor<0) return;
            int offset;
            bool hitCell=TableOffsetAtPoint(point,out offset);
            if (!hitCell) {
                var hit=View.GetPosition(point+View.ScrollOffset);
                if (hit.HasValue) offset=Document.GetOffset(hit.Value.Location);
                else if (IsBelowDocumentEnd(point)) offset=Document.TextLength;
                else return;
            }
            MoveCaretAndSelection(offset,anchor,offset,TablePositionOrigin.Pointer);
            if (hitCell) RevealTablePointerCaret();
        }
        Point EdgePoint(Point point) {
            double x=point.X,y=point.Y;
            if (x<1) x=1; else if (x>View.ActualWidth-1) x=View.ActualWidth-1;
            if (y<1) y=1; else if (y>View.ActualHeight-1) y=View.ActualHeight-1;
            return new Point(x,y);
        }
        void StartDragScroll() {
            if (dragScrollTimer==null) {
                dragScrollTimer=new DispatcherTimer(DispatcherPriority.Input,View.Dispatcher);
                dragScrollTimer.Interval=TimeSpan.FromMilliseconds(50);
                dragScrollTimer.Tick+=DragScrollTick;
            }
            if (!dragScrollTimer.IsEnabled) dragScrollTimer.Start();
        }
        void StopDragScroll() { if (dragScrollTimer!=null) dragScrollTimer.Stop(); }
        void DragScrollTick(object sender,EventArgs e) {
            if (disposed || tableDragAnchor<0) { StopDragScroll(); return; }
            if (tableDragPointerGuard && (Mouse.LeftButton!=MouseButtonState.Pressed || !Editor.TextArea.IsMouseCaptured)) { EndTableDrag(); return; }
            ScrollForDrag();
            ExtendTableDrag(EdgePoint(dragScrollPoint));
        }
        void ScrollForDrag() { ScrollForDrag(dragScrollPoint); }
        void ScrollForDrag(Point point) {
            double height=View.ActualHeight;
            double outside=point.Y<0 ? point.Y : point.Y-height;
            double line=Math.Max(1,View.DefaultLineHeight);
            double step=Math.Min(Math.Max(line*.5,Math.Abs(outside)*.5),line*4);
            Editor.ScrollToVerticalOffset(View.VerticalOffset+(outside<0 ? -step : step));
        }
        internal bool BeginWordPressDrag(int start,int end) {
            if (!Editor.TextArea.CaptureMouse()) return false;
            wordDrag=true;wordDragAnchorStart=start;wordDragAnchorEnd=end;wordDragPointerGuard=true;
            return true;
        }
#if PROBES
        internal void BeginWordDragForProbe(int start,int end) {
            wordDrag=true;wordDragAnchorStart=start;wordDragAnchorEnd=end;wordDragPointerGuard=false;
            Editor.TextArea.Caret.Offset=end;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,start,end);
        }
#endif
        void WordCaretDrag(object sender,MouseEventArgs e) {
            if (!wordDrag || e.LeftButton != MouseButtonState.Pressed) return;
            WordDragStep(e.GetPosition(View));
            e.Handled=true;
        }
        internal void WordDragStep(Point point) {
            if (disposed || !wordDrag) return;
            if (Editor.Document != Document) { EndWordDrag(); return; }
            if (point.Y<0 || point.Y>View.ActualHeight) {
                wordScrollPoint=point;
                StartWordScroll();
                ExtendWordDrag(EdgePoint(point));
            } else {
                StopWordScroll();
                ExtendWordDrag(point);
            }
        }
        internal void EndWordDrag() {
            wordDrag=false;wordDragPointerGuard=false;
            StopWordScroll();
            if (Editor.TextArea.IsMouseCaptured) Editor.TextArea.ReleaseMouseCapture();
        }
        void ExtendWordDrag(Point point) {
            int start,end;
            if (!WordAtPoint(point,out start,out end)) {
                if (!IsBelowDocumentEnd(point)) return;
                start=end=Document.TextLength;
            }
            if (start>end) { int swap=start;start=end;end=swap; }
            int from=Math.Min(start,wordDragAnchorStart);
            int to=Math.Max(end,wordDragAnchorEnd);
            if (from<0) from=0;
            if (to>Document.TextLength) to=Document.TextLength;
            if (from>=to) return;
            bool backward=start<wordDragAnchorStart;
            int anchor=backward ? to : from,active=backward ? from : to;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,anchor,active);
            Editor.TextArea.Caret.Offset=active;
        }
        void StartWordScroll() {
            if (wordScrollTimer==null) {
                wordScrollTimer=new DispatcherTimer(DispatcherPriority.Input,View.Dispatcher);
                wordScrollTimer.Interval=TimeSpan.FromMilliseconds(50);
                wordScrollTimer.Tick+=WordScrollTick;
            }
            if (!wordScrollTimer.IsEnabled) wordScrollTimer.Start();
        }
        void StopWordScroll() { if (wordScrollTimer!=null&&wordScrollTimer.IsEnabled) wordScrollTimer.Stop(); }
        void WordScrollTick(object sender,EventArgs e) {
            if (disposed || !wordDrag) { StopWordScroll(); return; }
            if (wordDragPointerGuard && (Mouse.LeftButton!=MouseButtonState.Pressed || !Editor.TextArea.IsMouseCaptured)) { EndWordDrag(); return; }
            if (wordScrollPoint.Y>=0 && wordScrollPoint.Y<=View.ActualHeight) { StopWordScroll(); return; }
            ScrollForDrag(wordScrollPoint);
            ExtendWordDrag(EdgePoint(wordScrollPoint));
        }
        internal bool IsHiddenCaretRow(DocumentLine line) {
            if (disposed || line == null || line.IsDeleted) return false;
            LineInfo info = Info(line);
            if (info == null) return false;
            if (info.Delimiter || info.SetextUnderline > 0) return true;
            if (Options.HideMarkers && (info.RefDefinition || info.FenceLine || info.FrontMatterFence)) return true;
            return false;
        }
        internal bool IsCollapsedLine(DocumentLine line) {
            if (disposed || line == null || line.IsDeleted || View == null || Editor.Document != Document || View.Document != Document) return false;
            VisualLine visual = View.GetOrConstructVisualLine(line);
            return visual != null && visual.FirstDocumentLine != line;
        }
        internal bool WordAtPoint(Point point,out int start,out int end) {
            start=end=0;
            if (disposed) return false;
            View.EnsureVisualLines();
            Point documentPoint=point+View.ScrollOffset;
            if (documentPoint.Y<0) documentPoint.Y=0;
            double maxY=View.ScrollOffset.Y+View.ActualHeight;
            if (View.ActualHeight>0 && documentPoint.Y>maxY) documentPoint.Y=maxY;
            VisualLine line=View.GetVisualLineFromVisualTop(documentPoint.Y);
            if (line==null) return false;
            TableRowElement projection=null;
            foreach (VisualLineElement element in line.Elements) { projection=element as TableRowElement; if (projection!=null) break; }
            if (projection!=null) {
                LineInfo info=Info(line.FirstDocumentLine);
                RowLayout row=DrawnRow(line);
                if (row==null) row=info.Row;
                if (row!=null && info.Cells!=null && info.Cells.Count>0)
                    return CellWordAt(line,info,row,projection,documentPoint,out start,out end);
            }
            int column=line.GetVisualColumn(documentPoint,false);
            LineInfo markerInfo=Info(line.FirstDocumentLine);
            int baseOffset=line.FirstDocumentLine.Offset;
            int lineEnd=line.LastDocumentLine.EndOffset;
            for (int attempt=0;attempt<3;attempt++) {
                int wordStart=line.GetNextCaretPosition(column+1,LogicalDirection.Backward,CaretPositioningMode.WordStartOrSymbol,false);
                if (wordStart<0) wordStart=0;
                int wordEnd=line.GetNextCaretPosition(wordStart,LogicalDirection.Forward,CaretPositioningMode.WordBorderOrSymbol,false);
                if (wordEnd<0) wordEnd=line.VisualLength;
                if (wordStart>wordEnd) { int swap=wordStart;wordStart=wordEnd;wordEnd=swap; }
                start=baseOffset+line.GetRelativeOffset(wordStart);
                end=baseOffset+line.GetRelativeOffset(wordEnd);
                if (start>lineEnd) start=lineEnd;
                if (end>lineEnd) end=lineEnd;
                if (!Options.HideMarkers || !MarkerOnly(markerInfo,start-baseOffset,end-baseOffset)) return true;
                column = attempt==0 ? column+1 : column-1;
                if (column<0) column=0;
                if (column>line.VisualLength) break;
            }
            return false;
        }
        static bool MarkerOnly(LineInfo info,int start,int end) {
            if (end<=start) return false;
            if (info.LeadEnd>0 && start>=0 && end<=info.LeadEnd) return true;
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length<=0) continue;
                if (start>=replacement.Start && end<=replacement.Start+replacement.Length) return true;
            }
            return false;
        }
        static void ExpandCellClassRun(CellText text,int anchor,TableRowElement.WordClass targetClass,out int from,out int to) {
            from=anchor;
            while (from>0) {
                int previous=TableRowElement.PrevCodePoint(text.Text,from);
                while (previous>=0 && (text.IsPad(previous) || TableRowElement.IsCombiningMark(text.Text,previous))) previous=previous>0 ? TableRowElement.PrevCodePoint(text.Text,previous) : -1;
                if (previous<0 || TableRowElement.ClassifyAt(text.Text,previous)!=targetClass) break;
                from=previous;
            }
            to=TableRowElement.NextCodePoint(text.Text,anchor);
            while (to<text.Text.Length) {
                if (text.IsPad(to) || TableRowElement.IsCombiningMark(text.Text,to)) { to=TableRowElement.NextCodePoint(text.Text,to); continue; }
                if (TableRowElement.ClassifyAt(text.Text,to)!=targetClass) break;
                to=TableRowElement.NextCodePoint(text.Text,to);
            }
        }
        bool CellWordAt(VisualLine line,LineInfo info,RowLayout row,TableRowElement projection,Point documentPoint,out int start,out int end) {
            start=end=0;
            int baseOffset=line.FirstDocumentLine.Offset;
            if (documentPoint.X<row.Boundaries[0]) { start=end=baseOffset+info.Cells[0].Start;return true; }
            int columns=row.Texts.Length;
            int cell=Math.Min(info.Cells.Count,columns)-1;
            for (int c=0;c<columns&&c<info.Cells.Count;c++) if (documentPoint.X<row.Boundaries[c+1]) { cell=c;break; }
            Cell range=info.Cells[cell];
            int glyphIndex=-1;
            int relative=documentPoint.X>=row.Boundaries[columns] ? range.End : projection.HitCellCore(line,row,cell,documentPoint,out glyphIndex);
            relative=Math.Max(range.Start,Math.Min(range.End,relative));
            int emptyCaret=baseOffset+Math.Max(range.Start,Math.Min(range.End,Session.ClampEscapedPipe(info.Text,relative)));
            CellText text=row.Texts[cell];
            if (text==null || text.Text.Length==0) { start=end=baseOffset+range.Start;return true; }
            int from=-1,to=-1;
            if (glyphIndex>=0 && glyphIndex<text.Text.Length) {
                int hitAt=glyphIndex;
                if (hitAt>0 && char.IsSurrogatePair(text.Text[hitAt-1],text.Text[hitAt])) hitAt--;
                while (hitAt>0 && (text.IsPad(hitAt) || TableRowElement.IsCombiningMark(text.Text,hitAt))) hitAt=TableRowElement.PrevCodePoint(text.Text,hitAt);
                if (!text.IsPad(hitAt) && !TableRowElement.IsCombiningMark(text.Text,hitAt)) {
                    TableRowElement.WordClass hitClass=TableRowElement.ClassifyAt(text.Text,hitAt);
                    if (hitClass==TableRowElement.WordClass.Word || hitClass==TableRowElement.WordClass.Symbol)
                        ExpandCellClassRun(text,hitAt,hitClass,out from,out to);
                }
            }
            if (from<0) {
                int lo=0,hi=text.Text.Length;
                while (lo<hi) { int mid=(lo+hi)/2; if (text.Map[mid]<relative) lo=mid+1;else hi=mid; }
                int at=lo;
                if (at>0 && at<text.Text.Length && char.IsSurrogatePair(text.Text[at-1],text.Text[at])) at--;
                while (at<text.Text.Length && (text.IsPad(at) || TableRowElement.IsCombiningMark(text.Text,at))) at=TableRowElement.NextCodePoint(text.Text,at);
                int leftAt=at>0 ? TableRowElement.PrevCodePoint(text.Text,at) : -1;
                while (leftAt>=0 && (text.IsPad(leftAt) || TableRowElement.IsCombiningMark(text.Text,leftAt))) leftAt=leftAt>0 ? TableRowElement.PrevCodePoint(text.Text,leftAt) : -1;
                TableRowElement.WordClass leftClass=leftAt>=0 ? TableRowElement.ClassifyAt(text.Text,leftAt) : TableRowElement.WordClass.Space;
                TableRowElement.WordClass rightClass=at<text.Text.Length ? TableRowElement.ClassifyAt(text.Text,at) : TableRowElement.WordClass.Space;
                if (leftClass==TableRowElement.WordClass.Word || rightClass==TableRowElement.WordClass.Word) {
                    int anchor=rightClass==TableRowElement.WordClass.Word ? at : leftAt;
                    ExpandCellClassRun(text,anchor,TableRowElement.WordClass.Word,out from,out to);
                } else {
                    int anchor=rightClass==TableRowElement.WordClass.Symbol ? at : leftClass==TableRowElement.WordClass.Symbol ? leftAt : -1;
                    if (anchor<0) { start=end=emptyCaret;return true; }
                    ExpandCellClassRun(text,anchor,TableRowElement.WordClass.Symbol,out from,out to);
                }
            }
            int rawStart,rawEnd;
            if (from<0 || !text.SourceRange(info.Text,from,to,out rawStart,out rawEnd)) { start=end=emptyCaret;return true; }
            start=baseOffset+Math.Max(range.Start,rawStart);
            end=baseOffset+Math.Min(range.End,rawEnd);
            if (end<=start) start=end=emptyCaret;
            return true;
        }
        int clickWordStart = -1, clickWordEnd, clickLineStart, clickLineEnd, clickLength, clickTicks;
        void CacheClick(MouseButtonEventArgs e) {
            clickWordStart = -1;
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            Point point = e.GetPosition(View);
            VisualLine line = View.GetVisualLineFromVisualTop(point.Y + View.ScrollOffset.Y);
            if (line == null) return;
            int start, end;
            if (!WordAtPoint(point, out start, out end)) return;
            clickWordStart = start;
            clickWordEnd = end;
            clickLineStart = line.FirstDocumentLine.Offset;
            clickLineEnd = line.LastDocumentLine.EndOffset + line.LastDocumentLine.DelimiterLength;
            clickLength = Document.TextLength;
            clickTicks = Environment.TickCount;
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetDoubleClickTime();
        bool TryMultiClick(int count) {
            if (clickWordStart < 0 || Keyboard.Modifiers != ModifierKeys.None) return false;
            int limit = 2 * (int)GetDoubleClickTime();
            if (Document.TextLength != clickLength || unchecked(Environment.TickCount - clickTicks) > limit) { clickWordStart = -1; return false; }
            int start = count == 2 ? clickWordStart : clickLineStart;
            int end = Math.Min(Document.TextLength, count == 2 ? clickWordEnd : clickLineEnd);
            if (start > end) return false;
            Editor.TextArea.Caret.Offset = end;
            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, start, end);
            clickTicks = Environment.TickCount;
            if (count >= 3) clickWordStart = -1;
            return true;
        }
        internal void SnapHiddenPrefixes() {
            var selection = Editor.TextArea.Selection;
            if (selection.IsEmpty || selection.Segments == null || selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            int start = Editor.SelectionStart, end = start + Editor.SelectionLength;
            bool caretAtEnd = Editor.CaretOffset == end;
            bool multiline = Document.GetLineByOffset(start).LineNumber != Document.GetLineByOffset(end).LineNumber;
            int newStart = HiddenPrefixStart(start, multiline), newEnd = HiddenPrefixStart(end, multiline);
            if (newStart == start && newEnd == end) return;
            int anchor = caretAtEnd ? newStart : newEnd, active = caretAtEnd ? newEnd : newStart;
            Editor.TextArea.Caret.Offset = active;
            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, anchor, active);
        }
        int HiddenPrefixStart(int offset, bool multiline) {
            DocumentLine line = Document.GetLineByOffset(offset);
            if (offset == line.Offset || Raw(line)) return offset;
            VisualLine visual = View.GetOrConstructVisualLine(line);
            if (visual == null || visual.TextLines.Count == 0) return offset;
            int column = visual.GetVisualColumn(offset - visual.FirstDocumentLine.Offset);
            if (visual.GetTextLine(column) != visual.TextLines[0]) return offset;
            double x = visual.GetVisualPosition(column, VisualYPosition.LineTop).X;
            double left = visual.GetVisualPosition(0, VisualYPosition.LineTop).X;
            for (int i = 0; i < visual.Elements.Count && i < 24; i++) {
                InvisibleElement hidden = visual.Elements[i] as InvisibleElement;
                if (hidden == null || hidden.Gap <= 0) continue;
                double start = visual.GetVisualPosition(hidden.VisualColumn, VisualYPosition.LineTop).X;
                if (start - left < 0.5) left = start + hidden.Gap;
                break;
            }
            if (x - left >= 0.5) return offset;
            if (multiline) return line.Offset;
            int lead = Options.HideMarkers ? Info(line).LeadEnd : 0;
            return lead > 0 ? line.Offset + lead : line.Offset;
        }
        void TextAreaPreviewMouseUp(object sender, MouseButtonEventArgs e) {
            if (wordDrag) EndWordDrag();
            if (tableDragAnchor>=0) { tableDragAnchor=-1;tableDragPointerGuard=false;StopDragScroll(); if (Editor.TextArea.IsMouseCaptured) Editor.TextArea.ReleaseMouseCapture(); }
            if (disposed || !frozen) return;
            ScheduleRelease();
        }
        void TextAreaLostMouseCapture(object sender, MouseEventArgs e) {
            tableDragAnchor=-1;tableDragPointerGuard=false;StopDragScroll();
            wordDrag=false;wordDragPointerGuard=false;StopWordScroll();
            if (disposed || !frozen) return;
            ScheduleRelease();
        }
        void ScheduleRelease() {
            pressFromMouse = false;
            if (releaseTimer == null) {
                releaseTimer = new DispatcherTimer(DispatcherPriority.Input, View.Dispatcher);
                releaseTimer.Tick += delegate { releaseTimer.Stop(); if (!disposed && frozen) SnapHiddenPrefixes(); ResumePress(); };
            }
            releaseTimer.Interval = TimeSpan.FromMilliseconds(1);
            releaseTimer.Stop();
            releaseTimer.Start();
        }
        void HeaderLineEnd(object sender,ExecutedRoutedEventArgs e) {
            bool extend=e.Command==EditingCommands.SelectToLineEnd||e.Command==EditingCommands.SelectToLineStart;
            bool home=e.Command==EditingCommands.MoveToLineStart||e.Command==EditingCommands.SelectToLineStart;
            if (disposed || e.Handled || !extend && !home && e.Command!=EditingCommands.MoveToLineEnd) return;
            tableVerticalColumn=-1;
            var caret=Editor.TextArea.Caret;DocumentLine line=Document.GetLineByNumber(caret.Line);
            LineInfo info=Info(line);
            if (info.Cells==null || info.Cells.Count==0 || !info.Table && !info.Header) return;
            if (info.Delimiter) return;
            TableRowElement row=RowElement(View.GetOrConstructVisualLine(line));
            int cellCount=row!=null && row.Row!=null && !row.Row.Raw && row.Row.Texts!=null && row.Row.Texts.Length>0 ? Math.Min(info.Cells.Count,row.Row.Texts.Length) : info.Cells.Count;
            int relative=caret.Offset-line.Offset;
            int cell=TableRowElement.CellAt(info,relative);
            if (cell<0 || cell>=cellCount) {
                int lastInnerStart,lastInnerEnd;
                CellBounds(info.Cells,cellCount-1,out lastInnerStart,out lastInnerEnd);
                cell=relative>lastInnerEnd ? cellCount-1 : (home ? 0 : cellCount-1);
            }
            Cell range=info.Cells[cell];
            int target=line.Offset+CellEdge(range,home);
            int anchor=extend ? caret.Offset==Editor.SelectionStart ? Editor.SelectionStart+Editor.SelectionLength : Editor.SelectionStart : target;
            caret.Offset=target;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,anchor,target);
            SafeBringCaretToView(Editor.TextArea);e.Handled=true;
        }
        void DocumentStartHome(object sender,ExecutedRoutedEventArgs e) {
            if (disposed || e.Handled || e.Parameter!=null) return;
            if (e.Command!=EditingCommands.MoveToDocumentStart) {
                if (e.Command==EditingCommands.MoveToDocumentEnd || e.Command==EditingCommands.SelectToDocumentStart ||
                    e.Command==EditingCommands.SelectToDocumentEnd) tableVerticalColumn=-1;
                return;
            }
            tableVerticalColumn=-1;
            if (Document.LineCount<1) return;
            DocumentLine line=Document.GetLineByNumber(1);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return;
            int target=line.Offset+info.Cells[0].Start;
            Editor.TextArea.Caret.Offset=target;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,target,target);
            SafeBringCaretToView(Editor.TextArea);
            e.Handled=true;
        }
        internal TableRowElement RowElement(VisualLine line) {
            if (line==null || line.IsDisposed) return null;
            foreach (VisualLineElement element in line.Elements) {
                TableRowElement row=element as TableRowElement;
                if (row!=null) return row;
            }
            return null;
        }
        bool CollapseSelectionOnPlainArrow(ICommand command) {
            bool right=command==EditingCommands.MoveRightByCharacter;
            if (!right && command!=EditingCommands.MoveLeftByCharacter) return false;
            var area=Editor.TextArea;
            if (area.Selection.IsEmpty || area.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return false;
            ISegment range=area.Selection.SurroundingSegment;
            int edge=right ? range.EndOffset : range.Offset;
            if (edge>0 && edge<Document.TextLength && char.IsSurrogatePair(Document.GetCharAt(edge-1),Document.GetCharAt(edge)))
                edge=right ? edge+1 : edge-1;
            edge=NormalizeTablePosition(edge,edge,edge,TablePositionOrigin.Editor).Caret;
            tableVerticalColumn=-1;
            ExtendOrMoveTable(area.Caret,edge,command);
            return true;
        }
        void TableCaretNavigation(object sender,ExecutedRoutedEventArgs e) {
            if (disposed || e.Handled || e.Parameter!=null) return;
            if (Options.Busy || Editor.Document!=Document) return;
            ICommand command=e.Command;
            if (CollapseSelectionOnPlainArrow(command)) { e.Handled=true;return; }
            bool left=command==EditingCommands.MoveLeftByCharacter||command==EditingCommands.SelectLeftByCharacter;
            bool right=command==EditingCommands.MoveRightByCharacter||command==EditingCommands.SelectRightByCharacter;
            bool wordLeft=command==EditingCommands.MoveLeftByWord||command==EditingCommands.SelectLeftByWord;
            bool wordRight=command==EditingCommands.MoveRightByWord||command==EditingCommands.SelectRightByWord;
            bool up=command==EditingCommands.MoveUpByLine||command==EditingCommands.SelectUpByLine;
            bool down=command==EditingCommands.MoveDownByLine||command==EditingCommands.SelectDownByLine;
            if (!left && !right && !wordLeft && !wordRight && !up && !down) return;
            if (!up && !down) tableVerticalColumn=-1;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            var caret=Editor.TextArea.Caret;
            if (caret.Line<1 || caret.Line>Document.LineCount) return;
            DocumentLine line=Document.GetLineByNumber(caret.Line);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            TableRowElement row=RowElement(visual);
            if (row==null || row.Info!=info) return;
            int cellCount=row.Row!=null && !row.Row.Raw && row.Row.Texts!=null && row.Row.Texts.Length>0 ? Math.Min(info.Cells.Count,row.Row.Texts.Length) : info.Cells.Count;
            int current=caret.Offset;
            int relative=(Editor.TextArea.Selection.IsEmpty
                ? NormalizeTablePosition(current,current,current,TablePositionOrigin.Editor).Caret : current)-line.Offset;
            if (command==EditingCommands.SelectLeftByCharacter && relative==0 && !info.Header && !Editor.TextArea.Selection.IsEmpty &&
                KeepForwardTableBoundary(info,current,Document.GetOffset(Editor.TextArea.Selection.StartPosition.Location))) {
                DocumentLine previous=line.PreviousLine;
                if (previous!=null && Info(previous).Delimiter) previous=previous.PreviousLine;
                if (previous!=null) {
                    LineInfo above=Info(previous);
                    if (above.TableStart==info.TableStart && above.Cells!=null && above.Cells.Count>0) {
                        int last=Math.Max(1,DrawnCellCount(previous,above,true))-1;
                        ExtendOrMoveTable(caret,previous.Offset+CellEdge(above.Cells[last],false),command);
                        e.Handled=true;
                        return;
                    }
                }
            }
            bool back=left||wordLeft||up;
            int cell=TableRowElement.CellAt(info,relative);
            if (cell>=cellCount) {
                cell=cellCount-1;
                int tailEdge=CellEdge(info.Cells[cell],false);
                if (left||right||wordLeft||wordRight) {
                    ExtendOrMoveTable(caret,line.Offset+tailEdge,command);
                    e.Handled=true;
                    return;
                }
                relative=tailEdge;
            } else if (cell<0) {
                cell=GapCell(info.Cells,cellCount,relative,back);
                int gapEdge=CellEdge(info.Cells[cell],!back);
                if (left||right||wordLeft||wordRight) {
                    ExtendOrMoveTable(caret,line.Offset+gapEdge,command);
                    e.Handled=true;
                    return;
                }
                relative=gapEdge;
            }
            Cell range=info.Cells[cell];
            int innerStart,innerEnd;
            CellBounds(info.Cells,cell,out innerStart,out innerEnd);
            int target=relative;
            if (left||right||wordLeft||wordRight) {
                if (range.Start==range.End) {
                    if (right||wordRight) target=cell+1<cellCount ? CellEdge(info.Cells[cell+1],true) : CellEdge(range,false);
                    else target=cell>0 ? CellEdge(info.Cells[cell-1],false) : CellEdge(range,true);
                } else if ((left||right) && relative>range.End) {
                    if (left) target=relative-1;
                    else if (relative<innerEnd-1) target=relative+1;
                    else target=cell+1<cellCount ? CellEdge(info.Cells[cell+1],true) : relative;
                } else {
                    int probe=relative;
                    if (Options.HideMarkers && row.Row!=null && !row.Row.Raw && (right||wordRight)) {
                        int leadEnd=LeadingHiddenEnd(info,range);
                        if (relative<leadEnd) probe=leadEnd;
                    }
                    int step;
                    if (wordLeft) step=row.PrevWordStop(relative);
                    else if (wordRight) step=row.NextWordStop(probe);
                    else if (left) step=row.PrevStop(relative);
                    else step=row.NextStop(probe);
                    if (step>=range.Start && step<=range.End) target=step;
                    else if (right||wordRight) {
                        if (cell+1<cellCount) target=CellEdge(info.Cells[cell+1],true);
                        else target=CellEdge(range,false);
                    } else {
                        if (cell>0) target=CellEdge(info.Cells[cell-1],false);
                        else target=CellEdge(range,true);
                    }
                }
            } else {
                if (MoveTableVertically(caret,line,visual,row,cell,relative,up,command)) e.Handled=true;
                return;
            }
            ExtendOrMoveTable(caret,line.Offset+target,command);
            e.Handled=true;
        }
        bool MoveTableVertically(ICSharpCode.AvalonEdit.Editing.Caret caret,DocumentLine line,VisualLine visual,TableRowElement row,
            int cell,int relative,bool up,ICommand command) {
            if (!HasCell(row.Row,cell)) return false;
            List<CellSlice> slices=row.Row.Slices[cell];
            if (slices==null || slices.Count==0) return false;
            Cell range=row.Info.Cells[cell];
            int index=row.TextIndexOf(cell,Math.Max(range.Start,Math.Min(range.End,relative)));
            int slice=index<0 ? (up ? 0 : slices.Count-1) : TableCaretSlice(row.Row,cell,index,TableCaretAtWrapEnd(caret));
            int goalColumn=tableVerticalColumn<0 ? cell : tableVerticalColumn;
            double goalX=tableVerticalColumn<0
                ? row.CellX(visual,cell,slice,index<0 ? slices[slice].Start : index)-row.Row.Boundaries[cell]
                : tableVerticalX;
            int next=up ? slice-1 : slice+1;
            if (next<0 || next>=slices.Count) {
                line=up ? line.PreviousLine : line.NextLine;
                if (line==null) return false;
                LineInfo info=Info(line);
                if (info.Delimiter) {
                    line=up ? line.PreviousLine : line.NextLine;
                    if (line==null) return false;
                    info=Info(line);
                }
                if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return false;
                visual=View.GetOrConstructVisualLine(line);
                row=RowElement(visual);
                if (row==null) return false;
                cell=Math.Min(goalColumn,Math.Min(info.Cells.Count,row.Row.Texts.Length)-1);
                if (!HasCell(row.Row,cell)) return false;
                slices=row.Row.Slices[cell];
                if (slices==null || slices.Count==0) return false;
                next=up ? slices.Count-1 : 0;
                range=info.Cells[cell];
            }
            CellText text=row.Row.Texts[cell];
            if (text==null || text.Map==null || text.Map.Length==0) return false;
            index=row.CellIndexAt(visual,cell,next,goalX+row.Row.Boundaries[cell]);
            int target=text.Map[Math.Max(0,Math.Min(text.Map.Length-1,index))];
            target=Math.Max(range.Start,Math.Min(range.End,target));
            bool wrapEnd=row.IsSoftWrapEnd(cell,next,index);
            tableVerticalColumn=goalColumn;
            tableVerticalX=goalX;
            ExtendOrMoveTable(caret,line.Offset+target,command,true,wrapEnd);
            return true;
        }
        static bool HasCell(RowLayout layout,int c) {
            return layout!=null && c>=0 && layout.Boundaries!=null && c<layout.Boundaries.Length && layout.Slices!=null && c<layout.Slices.Length && layout.Texts!=null && c<layout.Texts.Length;
        }
        static int GapCell(List<Cell> cells,int count,int relative,bool back) {
            if (back) {
                int best=-1;
                for (int c=0;c<count;c++) if (cells[c].End<=relative) best=c;
                return best<0 ? 0 : best;
            }
            for (int c=0;c<count;c++) if (cells[c].Start>=relative) return c;
            return count-1;
        }
        void ExtendOrMoveTable(ICSharpCode.AvalonEdit.Editing.Caret caret,int offset,ICommand command,bool vertical=false,bool wrapEnd=false) {
            offset=Math.Max(0,Math.Min(offset,Document.TextLength));
            bool extend=command==EditingCommands.SelectLeftByCharacter||command==EditingCommands.SelectRightByCharacter||
                command==EditingCommands.SelectLeftByWord||command==EditingCommands.SelectRightByWord||
                command==EditingCommands.SelectUpByLine||command==EditingCommands.SelectDownByLine;
            bool moving=tableVerticalMove;
            tableVerticalMove=vertical;
            try {
                ICSharpCode.AvalonEdit.TextViewPosition previous=caret.Position;
                bool emptySelection=Editor.TextArea.Selection.IsEmpty;
                if (vertical) caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(Document.GetLocation(offset)) { IsAtEndOfLine=wrapEnd };
                else caret.Offset=offset;
                if (extend) {
                    Editor.TextArea.Selection=Editor.TextArea.Selection.StartSelectionOrSetEndpoint(previous,caret.Position);
                } else if (!emptySelection) {
                    Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,offset,offset);
                }
                SafeBringCaretToView(Editor.TextArea);
            } finally { tableVerticalMove=moving; }
        }
        void HiddenRunLeft(object sender,ExecutedRoutedEventArgs e) {
            if (disposed || e.Handled || e.Parameter!=null) return;
            if (Options.Busy || Editor.Document!=Document) return;
            if (CollapseSelectionOnPlainArrow(e.Command)) { e.Handled=true;return; }
            bool charLeft=e.Command==EditingCommands.MoveLeftByCharacter || e.Command==EditingCommands.SelectLeftByCharacter;
            bool wordLeft=e.Command==EditingCommands.MoveLeftByWord || e.Command==EditingCommands.SelectLeftByWord;
            if (!charLeft && !wordLeft) return;
            bool extend=e.Command==EditingCommands.SelectLeftByCharacter || e.Command==EditingCommands.SelectLeftByWord;
            var area=Editor.TextArea;
            if (area.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            var caret=area.Caret;
            if (caret.Line<1 || caret.Line>Document.LineCount) return;
            DocumentLine line=Document.GetLineByNumber(caret.Line);
            LineInfo info=Info(line);
            int relative=caret.Offset-line.Offset;
            bool atRunEnd=false;
            if (Options.HideMarkers) {
                foreach (Replacement marker in info.Replacements) {
                    if (marker.Kind!=ReplacementKind.Hidden || marker.Length<=0) continue;
                    if (marker.Start+marker.Length==relative) { atRunEnd=true; break; }
                }
            }
            if (!atRunEnd && relative>0 && SnapEscapedPipeOffset(caret.Offset-1)!=caret.Offset-1) atRunEnd=true;
            if (!atRunEnd) return;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            if (visual==null || visual.IsDisposed) return;
            bool virtualSpace=area.Selection.EnableVirtualSpace;
            int column;
            try { column=caret.VisualColumn; }
            catch (ArgumentOutOfRangeException) { return; }
            catch (InvalidOperationException) { return; }
            CaretPositioningMode mode=wordLeft ? CaretPositioningMode.WordStart : CaretPositioningMode.Normal;
            int target=-1;
            bool dead=false;
            bool crossedPipe=false;
            for (int round=0;round<8;round++) {
                int stop=visual.GetNextCaretPosition(column,LogicalDirection.Backward,mode,virtualSpace);
                if (stop<0) {
                    if (crossedPipe && target>line.Offset && SnapEscapedPipeOffset(target)!=target) target--;
                    break;
                }
                target=Document.GetOffset(visual.GetTextViewPosition(stop).Location);
                if (SnapEscapedPipeOffset(target)!=target) {
                    crossedPipe=true;
                    dead=true;
                    column=stop;
                    continue;
                }
                if (crossedPipe) break;
                if (!Options.HideMarkers || !EndsHiddenRunAt(visual,stop,column)) break;
                dead=true;
                column=stop;
            }
            if (!dead || target<0 || target>=caret.Offset) return;
            ICSharpCode.AvalonEdit.TextViewPosition before=caret.Position;
            bool emptySelection=area.Selection.IsEmpty;
            caret.Offset=target;
            if (extend) area.Selection=area.Selection.StartSelectionOrSetEndpoint(before,caret.Position);
            else if (!emptySelection) area.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(area,target,target);
            SafeBringCaretToView(area);
            e.Handled=true;
        }
        static bool EndsHiddenRunAt(VisualLine visual,int startColumn,int endColumn) {
            if (visual==null || startColumn<0 || endColumn<=startColumn) return false;
            foreach (VisualLineElement element in visual.Elements) {
                if (!(element is InvisibleElement)) continue;
                if (element.VisualColumn!=startColumn) continue;
                if (element.VisualColumn+element.VisualLength==endColumn) return true;
            }
            return false;
        }
        bool tableCaretGuarded;
        DispatcherOperation caretGuardWork;
        void QueueCaretGuard() {
            if (caretGuardWork != null || disposed) return;
            caretGuardWork = Editor.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(delegate {
                caretGuardWork = null;
                if (disposed || Editor.Document != Document) return;
                if (Options.Busy) return;
                SnapHiddenCaret();
                NormalizeTableCaret();
            }));
        }
        bool hiddenCaretGuarded;
        void SnapHiddenCaret() {
            if (disposed || hiddenCaretGuarded || !Options.HideMarkers || Options.Busy) return;
            if (!Editor.TextArea.Selection.IsEmpty) return;
            var caret=Editor.TextArea.Caret;
            if (caret.Line<1 || caret.Line>Document.LineCount) return;
            DocumentLine line=Document.GetLineByNumber(caret.Line);
            LineInfo info=Info(line);
            int target;
            if (TryHiddenFenceInsertionTarget(line, info, out target)) {
                if (mermaid != null && FenceRow(info) == StructuralRow.Fence)
                    target=MermaidCaretTarget(line,lastActiveLine<=line.LineNumber,caret.Offset,target);
                if (target==caret.Offset) return;
                hiddenCaretGuarded=true;
                try {
                    caret.Offset=target;
                    RevalidateCaretColumn(Editor.TextArea);
                } finally { hiddenCaretGuarded=false; }
                return;
            }
            if (Raw(line)) return;
            int relative=caret.Offset-line.Offset;
            int snap=HiddenSnap(info,relative);
            if (snap<0) return;
            hiddenCaretGuarded=true;
            try {
                caret.Offset=line.Offset+snap;
                RevalidateCaretColumn(Editor.TextArea);
            } finally { hiddenCaretGuarded=false; }
        }
        void MathEndMouseDown(object sender, MouseButtonEventArgs e) {
            if (disposed || e.Handled || Options.Busy || e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            if (Document == null || Document.LineCount < 1) return;
            double height = View.DocumentHeight;
            if (height <= 0) return;
            DocumentLine last = Document.GetLineByNumber(Document.LineCount);
            LineInfo info = Info(last);
            if (info.MathOne || (info.MathCount <= 0 && info.MathRemaining <= 0) || MathBroken(info)) return;
            int first, end;
            MathRange(info, last, out first, out end);
            if (end != last.LineNumber) return;
            Point point = e.GetPosition(View);
            point = new Point(point.X + View.HorizontalOffset, point.Y + View.VerticalOffset);
            int target = Document.TextLength;
            if (point.Y < height) {
                VisualLine row = View.GetVisualLineFromVisualTop(point.Y);
                if (row == null || row.LastDocumentLine.LineNumber != last.LineNumber || row.FirstDocumentLine.LineNumber > first) return;
                MathElement picture = null;
                foreach (VisualLineElement element in row.Elements) {
                    MathElement math = element as MathElement;
                    if (math != null && math.Display) { picture = math; break; }
                }
                if (picture == null) return;
                MathVisual drawn = picture.Picture();
                if (drawn == null) return;
                TextLine text = row.GetTextLine(picture.VisualColumn);
                double slotLeft = row.GetTextLineVisualXPosition(text, picture.VisualColumn);
                double slotRight = row.GetTextLineVisualXPosition(text, picture.VisualColumn + picture.VisualLength);
                double left = slotLeft + Math.Max(0, (slotRight - slotLeft - drawn.Width) / 2);
                double top = row.GetTextLineVisualYPosition(text, VisualYPosition.LineTop) + text.Baseline - drawn.Ascent;
                bool onPicture = point.X >= left - 2 && point.X <= left + drawn.Width + 2 && point.Y >= top - 2 && point.Y <= top + drawn.Height + 2;
                if (onPicture) target = Document.GetLineByNumber(first).Offset;
            }
            e.Handled = true;
            Editor.Focus();
            Editor.TextArea.ClearSelection();
            Editor.TextArea.Caret.Offset = target;
            Editor.TextArea.Caret.BringCaretToView();
        }
        void FenceRowMouseDown(object sender, MouseButtonEventArgs e) {
            if (disposed || e.Handled || !Options.HideMarkers || Options.Busy || e.ChangedButton != MouseButton.Left) return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            ICSharpCode.AvalonEdit.TextViewPosition? position = Editor.GetPositionFromPoint(e.GetPosition(Editor));
            if (position == null) return;
            int number = position.Value.Line;
            if (number < 1 || number > Document.LineCount) return;
            DocumentLine line = Document.GetLineByNumber(number);
            if (Raw(line) || EditableFence(line)) return;
            LineInfo rowInfo = Info(line);
            DocumentLine next = line.NextLine;
            bool forward = rowInfo.FrontMatterFence || (next != null && Info(next).Code && !Info(next).FenceLine);
            int target;
            if (!TryHiddenFenceInsertionTarget(line, rowInfo, out target, forward)) return;
            e.Handled = true;
            Editor.Focus();
            Editor.TextArea.ClearSelection();
            Editor.TextArea.Caret.Offset = target;
            Editor.TextArea.Caret.BringCaretToView();
        }
        int FrontMatterCaretTarget(DocumentLine line,bool forward) {
            int end = blocks.FrontMatter.EndLine;
            if (end <= 0) return Document.TextLength;
            if (end > 2 && line.LineNumber <= 1) return Document.GetLineByNumber(2).Offset;
            if (end > 2 && !forward) return Document.GetLineByNumber(end - 1).EndOffset;
            if (end < Document.LineCount) return Document.GetLineByNumber(end + 1).Offset;
            return Document.TextLength;
        }
        int FenceCaretTarget(DocumentLine line,bool forward) {
            int remaining = KeystrokeBlockScanLimit;
            for (int pass = 0; pass < 2; pass++, forward = !forward) {
                DocumentLine next = forward ? line.NextLine : line.PreviousLine;
                while (next != null && remaining-- > 0) {
                    if (!ResolveThrough(next.LineNumber)) return line.Offset;
                    if ((blocks.Before(next.LineNumber).Fence == '\0') == (blocks.After(next.LineNumber).Fence == '\0'))
                        return forward ? next.Offset : next.EndOffset;
                    next = forward ? next.NextLine : next.PreviousLine;
                }
            }
            return line.Offset;
        }
        static int HiddenSnap(LineInfo info,int relative) {
            if (info==null || relative<0 || relative>info.Text.Length) return -1;
            if (info.LeadEnd>0 && relative<info.LeadEnd) return info.LeadEnd;
            bool table=info.Table && info.Cells!=null && info.Cells.Count>0;
            if (table && PaddingCellStop(info,relative+1)==relative) return -1;
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length<=0) continue;
                if (relative<=replacement.Start || relative>=replacement.Start+replacement.Length) continue;
                if (table && !InsideTableCell(info,replacement) && InCellPadding(info,relative)) continue;
                int start=replacement.Start,end=replacement.Start+replacement.Length;
                return relative-start<=end-relative ? start : end;
            }
            return -1;
        }
        static bool InsideTableCell(LineInfo info,Replacement replacement) {
            int end=replacement.Start+replacement.Length;
            foreach (Cell cell in info.Cells) if (replacement.Start>=cell.Start && end<=cell.End) return true;
            return false;
        }
        static bool InCellPadding(LineInfo info,int relative) {
            if (info==null || info.Cells==null) return false;
            int cell=OwningCellAt(info.Cells,relative);
            if (cell<0) return false;
            Cell span=info.Cells[cell];
            int innerStart,innerEnd;
            CellBounds(info.Cells,cell,out innerStart,out innerEnd);
            if (span.Start==span.End) return relative>innerStart && relative<innerEnd;
            if (relative>innerStart && relative<span.Start) return true;
            if (relative <= span.End || relative > innerEnd) return false;
            if (relative < innerEnd) return true;
            if (innerEnd >= info.Text.Length || info.Text[innerEnd] != '|') return false;
            int bs = 0;
            for (int q = span.End - 1; q >= innerStart && info.Text[q] == '\\'; q--) bs++;
            return (bs & 1) == 1;
        }
        static int PaddingCellStop(LineInfo info,int end) {
            if (info.Cells==null) return -1;
            string text=info.Text;
            foreach (Cell cell in info.Cells) {
                if (cell.Start!=cell.End || cell.End!=end) continue;
                int p=cell.End-1;
                while (p>=0 && (text[p]==' ' || text[p]=='\t')) p--;
                if (p<0 || text[p]!='|') continue;
                if (cell.End-p-1<2) continue;
                return cell.End-1;
            }
            return -1;
        }
        int HeaderCellCount(LineInfo info) {
            if (info == null || info.Cells == null || info.Cells.Count == 0) return 0;
            if (!info.Table || info.Delimiter || info.Header || info.TableStart == null || info.TableStart.IsDeleted) return info.Cells.Count;
            LineInfo head = Info(info.TableStart);
            int limit = head != null && head.Cells != null && head.Cells.Count > 0 ? head.Cells.Count : info.Cells.Count;
            return Math.Min(info.Cells.Count, limit);
        }
        internal int DrawnCellCount(DocumentLine line,LineInfo info) {
            return DrawnCellCount(line, info, false);
        }
        internal int DrawnCellCount(DocumentLine line, LineInfo info, bool forTarget) {
            if (info == null || info.Cells == null || info.Cells.Count == 0) return 0;
            if (forTarget && !SearchHiddenMarkup) return info.Cells.Count;
            if (line != null && Raw(line)) return info.Cells.Count;
            if (info.Row != null && info.Row.Texts != null && info.Row.Texts.Length > 0)
                return Math.Min(info.Cells.Count, info.Row.Texts.Length);
            TableLayout table = info.TableStart != null ? FindTable(info.TableStart) : null;
            return table != null && table.Count > 0 ? Math.Min(info.Cells.Count, table.Count) : HeaderCellCount(info);
        }
        internal int EditableTableCellCount(DocumentLine line) {
            if (line == null || line.IsDeleted) return 0;
            LineInfo info = Info(line);
            if (info == null || !info.Table || info.Delimiter || info.Cells == null || info.Cells.Count == 0) return 0;
            if (Raw(line)) return info.Cells.Count;
            return HeaderCellCount(info);
        }
        internal List<Cell> EditableCells(DocumentLine line, LineInfo info) {
            if (info == null || info.Cells == null || info.Cells.Count == 0) return info == null ? null : info.Cells;
            int limit = EditableTableCellCount(line);
            if (limit <= 0 || limit >= info.Cells.Count) return info.Cells;
            return info.Cells.GetRange(0, limit);
        }
        enum TablePositionOrigin { Editor, Pointer, Insertion, GuardedEdit }
        struct TablePosition {
            internal readonly int Caret, Anchor, ActiveEnd;
            internal TablePosition(int caret,int anchor,int activeEnd) { Caret=caret;Anchor=anchor;ActiveEnd=activeEnd; }
        }
        bool CollapsedDelimiterEnd(int offset,int activeEnd,out DocumentLine delimiter) {
            delimiter=null;
            if (activeEnd<=offset || offset<0 || activeEnd>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            if (offset!=line.EndOffset || line.NextLine==null) return false;
            DocumentLine next=line.NextLine;
            if (activeEnd>next.EndOffset) return false;
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || !info.Header) return false;
            if (!Info(next).Delimiter) return false;
            CollapsedLineSection section;
            bool collapsed=delimiterSections.TryGetValue(line,out section) && section.IsCollapsed && section.Start==next;
            if (!collapsed && !HideDelimiter(line)) return false;
            delimiter=next;
            return true;
        }
        bool KeepForwardTableBoundary(LineInfo info,int offset,int anchor) {
            return anchor<offset && (info.Header || (info.TableStart!=null && anchor<info.TableStart.Offset) ||
                anchor==Document.GetLineByOffset(anchor).Offset);
        }
        TablePosition NormalizeTablePosition(int offset,int anchor,int activeEnd,TablePositionOrigin origin) {
            var position=new TablePosition(offset,anchor,activeEnd);
            if (origin==TablePositionOrigin.GuardedEdit) return position;
            bool selected=anchor!=activeEnd;
            DocumentLine collapsedDelimiter=null;
            if (selected && offset!=activeEnd) {
                if (origin!=TablePositionOrigin.Editor || !CollapsedDelimiterEnd(offset,activeEnd,out collapsedDelimiter)) return position;
                activeEnd=offset;
                if (anchor>=offset && anchor<=collapsedDelimiter.EndOffset) {
                    anchor=offset;
                    selected=false;
                }
            }
            if (selected && origin==TablePositionOrigin.Pointer) {
                anchor=SnapEscapedPipeOffset(anchor);
                position=new TablePosition(offset,anchor,activeEnd);
            }
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            int relative=offset-line.Offset;
            bool insertion=origin==TablePositionOrigin.Insertion;
            if (info.Table && !info.Delimiter && info.Cells!=null && info.Cells.Count>0) {
                if (selected && relative==0 && KeepForwardTableBoundary(info,offset,anchor)) return position;
                if (selected && relative==0 && info.TableStart==line) {
                    int coverEnd=Math.Max(anchor,activeEnd);
                    if (offset==line.Offset && coverEnd>offset && MarkdownTableCommands.SelectionCoversWholeTables(Document,offset,coverEnd-offset)) return position;
                }
                if (selected && info.TableStart!=null) {
                    int start=Math.Min(anchor,activeEnd),end=Math.Max(anchor,activeEnd);
                    DocumentLine last=offset==end ? line : relative==0 && info.TableStart==line ? Document.GetLineByOffset(end) : null;
                    if (last!=null && end==last.EndOffset) {
                        DocumentLine tableStart=last==line ? info.TableStart : Info(last).TableStart;
                        if (tableStart!=null && start<=tableStart.Offset &&
                            (last.NextLine==null || Info(last.NextLine).TableStart!=tableStart) &&
                            MarkdownTableCommands.SelectionCoversWholeTables(Document,start,end-start)) return position;
                    }
                }
                int indent=0;
                while (indent<info.Text.Length && (info.Text[indent]==' ' || info.Text[indent]=='\t')) indent++;
                if (relative<=indent && (insertion || indent==0)) relative=CellEdge(info.Cells[0],true);
                int count=Math.Max(1,DrawnCellCount(line,info,true));
                int innerStart,innerEnd;
                CellBounds(info.Cells,count-1,out innerStart,out innerEnd);
                if (relative>innerEnd) relative=CellEdge(info.Cells[count-1],false);
                if (!insertion) {
                    int paddingStop=PaddingCellStop(info,relative);
                    if (paddingStop>=0) relative=paddingStop;
                }
            } else if (insertion || (selected && origin!=TablePositionOrigin.Pointer)) return position;
            int normalized=SnapEscapedPipeOffset(line,info,line.Offset+relative);
            return new TablePosition(normalized,selected ? anchor : normalized,normalized);
        }
        void NormalizeTableCaret() {
            if (disposed || tableCaretGuarded || Options.Busy || Editor.Document != Document) return;
            var area=Editor.TextArea;
            var selection=area.Selection;
            int offset=area.Caret.Offset,anchor=offset,activeEnd=offset;
            if (!selection.IsEmpty) {
                if (selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection || selection.Length==0) return;
                anchor=Document.GetOffset(selection.StartPosition.Location);
                activeEnd=Document.GetOffset(selection.EndPosition.Location);
            }
            MoveCaretAndSelection(offset,anchor,activeEnd,TablePositionOrigin.Editor);
        }
        internal static int ClampEscapedPipe(string text,int relative) {
            if (text==null || relative<=0 || relative>=text.Length) return relative;
            if (text[relative-1]!='\\' || text[relative]!='|') return relative;
            int count=0;
            for (int p=relative-1;p>=0 && text[p]=='\\';p--) count++;
            return (count&1)==1 ? relative+1 : relative;
        }
        int SnapEscapedPipeOffset(int offset) {
            if (offset<0 || offset>Document.TextLength) return offset;
            DocumentLine line=Document.GetLineByOffset(offset);
            return SnapEscapedPipeOffset(line,Info(line),offset);
        }
        static int SnapEscapedPipeOffset(DocumentLine line,LineInfo info,int offset) {
            if (info.Code) return offset;
            int relative=offset-line.Offset;
            int snapped=ClampEscapedPipe(info.Text,relative);
            if (snapped==relative || ((!info.Table || info.Delimiter) && IsInCodeSpan(info.Text,relative))) return offset;
            return line.Offset+snapped;
        }
        void MoveCaretAndSelection(int offset,int anchor,int activeEnd,TablePositionOrigin origin) {
            if (Editor.Document!=Document) return;
            TablePosition position=NormalizeTablePosition(offset,anchor,activeEnd,origin);
            var area=Editor.TextArea;
            bool setSelection=origin!=TablePositionOrigin.Editor || (anchor!=activeEnd && position.ActiveEnd!=activeEnd);
            if (!setSelection && position.Caret==offset) return;
            bool guarded=tableCaretGuarded;
            tableCaretGuarded=true;
            try {
                if (setSelection && position.Anchor!=position.ActiveEnd)
                    area.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(area,position.Anchor,position.ActiveEnd);
                if (area.Caret.Offset!=position.Caret) area.Caret.Offset=position.Caret;
                if (setSelection && position.Anchor==position.ActiveEnd) area.ClearSelection();
                // AvalonEdit can resume CalcCaretRectangle after PositionChanged and pass the nested move's invalid column to GetTextLine.
                RevalidateCaretColumn(area);
            } finally { tableCaretGuarded=guarded; }
        }
        static void RevalidateCaretColumn(ICSharpCode.AvalonEdit.Editing.TextArea area) {
            if (area==null || area.Document==null || area.Caret==null) return;
            for (int attempt=0;attempt<2;attempt++) {
                int column;
                try { column=area.Caret.VisualColumn; }
                catch (ArgumentOutOfRangeException) { column=-1; }
                catch (InvalidOperationException) { return; }
                if (column>=0) return;
                // AvalonEdit marks the column valid before recomputing it, so a nested caret move can leave a valid flag on a stale column.
                try { area.Caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(area.Caret.Line,area.Caret.Column,-2); }
                catch (ArgumentOutOfRangeException error) { if (error.ParamName!="visualColumn") throw; return; }
                catch (InvalidOperationException) { return; }
            }
            try { if (area.Caret.VisualColumn>=0) return; }
            catch (ArgumentOutOfRangeException) { }
            catch (InvalidOperationException) { }
        }
        internal static void SafeBringCaretToView(ICSharpCode.AvalonEdit.Editing.TextArea area) {
            if (area==null || area.Document==null) return;
            try { area.Caret.BringCaretToView(); return; }
            catch (ArgumentOutOfRangeException error) { if (error.ParamName!="visualColumn") throw; }
            catch (InvalidOperationException) { return; }
            RevalidateCaretColumn(area);
            try { area.Caret.BringCaretToView(); }
            catch (ArgumentOutOfRangeException error) { if (error.ParamName!="visualColumn") throw; }
            catch (InvalidOperationException) { }
        }
        internal bool LastTableRow(DocumentLine line) {
            DocumentLine next = line.NextLine;
            if (next == null) return true;
            if (!ResolveThrough(next.LineNumber)) return false;
            BlockState below = blocks.After(next.LineNumber);
            return !below.Table || below.TableStart != blocks.After(line.LineNumber).TableStart;
        }
        void CaretGuardChanged() {
            if (disposed || frozen) return;
            NormalizeTableCaret();
        }
        int ClampCommitOffset(int offset) {
            if (disposed || Options.Busy) return offset;
            if (offset<0 || offset>Document.TextLength) return Math.Max(0,Math.Min(offset,Document.TextLength));
            DocumentLine line=Document.GetLineByOffset(offset);
            if (Info(line).Delimiter) offset=DelimiterCommitOffset(line);
            return NormalizeTablePosition(offset,offset,offset,TablePositionOrigin.Insertion).Caret;
        }
        int DelimiterCommitOffset(DocumentLine row) {
            DocumentLine next=row.NextLine;
            if (next!=null) {
                LineInfo nextInfo=Info(next);
                if (nextInfo.Table && !nextInfo.Delimiter && nextInfo.Cells!=null && nextInfo.Cells.Count>0)
                    return next.Offset+nextInfo.Cells[0].Start;
            }
            DocumentLine header=row.PreviousLine;
            if (header!=null) {
                LineInfo headerInfo=Info(header);
                if (headerInfo.Cells!=null && headerInfo.Cells.Count>0)
                    return header.Offset+headerInfo.Cells[headerInfo.Cells.Count-1].End;
            }
            return row.Offset;
        }
        static int TypingCellAt(LineInfo info,int relative) {
            if (info==null || info.Cells==null || info.Cells.Count==0) return -1;
            return OwningCellAt(info.Cells,relative);
        }
        internal bool MultiCellSelection(out int start,out int end,out string text) {
            return MultiCellSelection(out start,out end,out text,false);
        }
        internal bool MultiCellSelection(out int start,out int end,out string text,bool throughRowNewline) {
            start=end=-1;text=null;
            if (disposed || Options.Busy) return false;
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return false;
            int first=Document.GetLineByOffset(Math.Min(segment.Offset,Document.TextLength)).LineNumber;
            int last=Document.GetLineByOffset(Math.Min(segment.EndOffset,Document.TextLength)).LineNumber;
            if (first!=last) {
                if (!throughRowNewline) return false;
                DocumentLine row=Document.GetLineByNumber(first);
                DocumentLine endLine=Document.GetLineByNumber(last);
                if (segment.EndOffset!=endLine.Offset) return false;
                LineInfo rowInfo=Info(row);
                if (!rowInfo.Table || rowInfo.Delimiter || rowInfo.Cells==null || rowInfo.Cells.Count==0) return false;
                for (int number=first+1;number<last;number++) if (Document.GetLineByNumber(number).Length>0) return false;
                List<Cell> rowCells=EditableCells(row,rowInfo);
                int from=Math.Max(rowCells[0].Start,segment.Offset-row.Offset);
                int to=rowCells[rowCells.Count-1].End;
                if (to<=from) {
                    start=row.Offset+MarkdownTableCommands.ClampIntoCell(rowCells,Math.Max(0,segment.Offset-row.Offset),rowInfo.Text);
                    end=start;text=string.Empty;
                    return true;
                }
                start=row.Offset+from;end=row.Offset+to;text=Document.GetText(start,end-start);
                return true;
            }
            DocumentLine line=Document.GetLineByNumber(first);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return false;
            List<Cell> lineCells=EditableCells(line,info);
            int rawFirstCell=OwningCellAt(lineCells,segment.Offset-line.Offset);
            int rawLastCell=OwningCellAt(lineCells,segment.EndOffset-line.Offset);
            if (rawFirstCell>=0 && rawFirstCell==rawLastCell) return false;
            int a=Math.Max(lineCells[0].Start,segment.Offset-line.Offset);
            int b=Math.Min(lineCells[lineCells.Count-1].End,segment.EndOffset-line.Offset);
            if (b<=a) {
                start=line.Offset+MarkdownTableCommands.ClampIntoCell(lineCells,Math.Max(0,segment.Offset-line.Offset),info.Text);
                end=start;text=string.Empty;
                return true;
            }
            int firstCell=OwningCellAt(lineCells,a);
            int lastCell=OwningCellAt(lineCells,b);
            if (firstCell<0) firstCell=0;
            if (lastCell<0) lastCell=lineCells.Count-1;
            int rawStart=segment.Offset-line.Offset, rawEnd=segment.EndOffset-line.Offset;
            if (firstCell==lastCell && OwningCellAt(lineCells,rawStart)==firstCell && OwningCellAt(lineCells,rawEnd)==lastCell) return false;
            start=line.Offset+a;end=line.Offset+b;text=Document.GetText(start,end-start);
            return true;
        }
        struct CellEdit { internal int Start, Length; internal string Text; }
        void CollectRowCellRebalancedEdits(DocumentLine line,LineInfo info,List<MarkdownInlineSpans.Span> lineSpans,int from,int to,ref string pendingInsert,List<CellEdit> edits,ref int firstCaret,bool serializeInsert) {
            if (info==null || !info.Table || info.Delimiter || info.Cells==null || info.Text==null) return;
            int baseOffset=line.Offset;
            int editable=EditableTableCellCount(line);
            int cellLimit=editable>0 ? Math.Min(editable,info.Cells.Count) : info.Cells.Count;
            for (int c=0;c<cellLimit;c++) {
                Cell cell=info.Cells[c];
                int a=Math.Max(cell.Start,from), b=Math.Min(cell.End,to);
                if (a>=b) continue;
                int wa=Math.Max(cell.Start,CellMarkerEdge(info,a,true));
                int wb=Math.Min(cell.End,CellMarkerEdge(info,b,false));
                if (wa>=wb) continue;
                string cellInsert=string.Empty;
                if (pendingInsert!=null && pendingInsert.Length>0 && (serializeInsert || (pendingInsert.IndexOf('\r')<0 && pendingInsert.IndexOf('\n')<0))) {
                    cellInsert=serializeInsert ? MarkdownTableCommands.CellInsertText(Document,baseOffset+wa,wb-wa,pendingInsert,info.Cells) : pendingInsert;
                    pendingInsert=null;
                }
                string cellText=info.Text.Substring(cell.Start,cell.End-cell.Start);
                var cellSpans=new List<MarkdownInlineSpans.Span>();
                if (lineSpans!=null) {
                    for (int s=0;s<lineSpans.Count;s++) {
                        MarkdownInlineSpans.Span sp=lineSpans[s];
                        int spEnd=sp.CloseLen>0 ? sp.CloseStart+sp.CloseLen : sp.OpenStart+sp.OpenLen;
                        if (sp.OpenStart<cell.Start || spEnd>cell.End) continue;
                        sp.OpenStart-=cell.Start;
                        if (sp.CloseStart>=0) sp.CloseStart-=cell.Start;
                        cellSpans.Add(sp);
                    }
                }
                int caretRel=0;
                string rebalanced=cellSpans.Count>0
                    ? MarkdownInlineSpans.Rebalance(cellSpans,cellText,wa-cell.Start,wb-cell.Start,cellInsert,out caretRel)
                    : cellText.Substring(0,wa-cell.Start)+cellInsert+cellText.Substring(wb-cell.Start);
                if (cellSpans.Count==0) caretRel=(wa-cell.Start)+cellInsert.Length;
                rebalanced=MarkdownTableCommands.NormalizeCellResult(info.Text,cell.Start,cell.End,rebalanced,ref caretRel);
                int head=0, headMax=Math.Min(cellText.Length,rebalanced.Length);
                while (head<headMax && rebalanced[head]==cellText[head]) head++;
                int tail=0, tailMax=Math.Min(cellText.Length,rebalanced.Length)-head;
                while (tail<tailMax && rebalanced[rebalanced.Length-1-tail]==cellText[cellText.Length-1-tail]) tail++;
                int diffLen=cellText.Length-tail-head;
                string diffText=rebalanced.Substring(head,rebalanced.Length-head-tail);
                if (diffLen>0 || diffText.Length>0)
                    edits.Add(new CellEdit { Start=baseOffset+cell.Start+head, Length=diffLen, Text=diffText });
                if (firstCaret<0) firstCaret=baseOffset+cell.Start+caretRel;
            }
        }
        const int CellEditRefused = -2;
        bool CellPlanChangesStructure(List<CellEdit> edits, int caret, string pending) {
            var plan = new List<SourceEdit>(edits.Count + 1);
            foreach (CellEdit edit in edits) plan.Add(new SourceEdit(edit.Start, edit.Length, edit.Text));
            if (!string.IsNullOrEmpty(pending)) {
                int at = caret;
                for (int i = 0; i < plan.Count; i++) {
                    SourceEdit edit = plan[i];
                    if (at < edit.Offset) break;
                    if (at <= edit.Offset + edit.Text.Length) {
                        edit.Text = edit.Text.Insert(at - edit.Offset, pending);
                        plan[i] = edit;
                        return StructureGate(plan);
                    }
                    at += edit.Length - edit.Text.Length;
                }
                plan.Add(new SourceEdit(at, 0, pending));
            }
            return StructureGate(plan);
        }
        internal int ReplaceMultiCell(string insert) {
            return ReplaceMultiCell(insert,false);
        }
        internal int ReplaceMultiCell(string insert,bool throughRowNewline,bool serializeInsert=false,bool copyFirst=false) {
            int start,end;string selected;
            if (!MultiCellSelection(out start,out end,out selected,throughRowNewline)) return -1;
            DocumentLine line=Document.GetLineByOffset(start);
            LineInfo info=Info(line);
            string pendingInsert=insert;
            var edits=new List<CellEdit>();
            int caret=-1;
            CollectRowCellRebalancedEdits(line,info,LineSpans(info),start-line.Offset,end-line.Offset,ref pendingInsert,edits,ref caret,serializeInsert);
            if (edits.Count==0 && caret<0 && !string.IsNullOrEmpty(insert)) return -1;
            if (caret<0) caret=line.Offset+MarkdownTableCommands.ClampIntoCell(EditableCells(line,info),start-line.Offset,info.Text);
            if (CellPlanChangesStructure(edits, caret, pendingInsert) || (copyFirst && edits.Count>0 && !TryCopyForCut())) return CellEditRefused;
            Document.BeginUpdate();
            try {
                for (int r=edits.Count-1;r>=0;r--) Document.Replace(edits[r].Start,edits[r].Length,edits[r].Text);
                if (pendingInsert!=null && pendingInsert.Length>0) { Document.Insert(caret,pendingInsert);caret+=pendingInsert.Length; }
                Editor.TextArea.Caret.Offset=caret;
                if (Editor.TextArea.Selection!=null && !Editor.TextArea.Selection.IsEmpty)
                    Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,caret,caret);
            } finally { Document.EndUpdate(); }
            return caret;
        }
        int InsertTypedAtBlockEdge(string typed,int offset,bool serializeInsert=false) {
            DocumentLine line=Document.GetLineByOffset(Math.Min(offset,Document.TextLength));
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0 || typed==null) return -1;
            List<Cell> cells=EditableCells(line,info);
            int relative=offset-line.Offset;
            int at=line.Offset+MarkdownTableCommands.ClampIntoCell(cells,relative,info.Text);
            if (serializeInsert) typed=MarkdownTableCommands.CellInsertText(Document,at,0,typed,cells);
            if (StructureGate(at, 0, typed)) return CellEditRefused;
            tableCaretGuarded=true;
            try {
                Editor.Select(at,0);
                Document.Insert(at,typed);
            } finally { tableCaretGuarded=false; }
            int caret=at+typed.Length;
            Editor.Select(caret,0);
            return caret;
        }
        int InsertCellTextAtSelection(string typed,int selectionStart,int selectionEnd,bool serializeInsert=false) {
            DocumentLine line=Document.GetLineByOffset(Math.Min(selectionStart,Document.TextLength));
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return -1;
            if (typed==null) return -1;
            List<Cell> cells=EditableCells(line,info);
            int editableMin=line.Offset+cells[0].Start;
            int editableMax=line.Offset+cells[cells.Count-1].End;
            int start=Math.Max(editableMin,Math.Min(selectionStart,editableMax));
            int end=Math.Max(start,Math.Min(selectionEnd,editableMax));
            int relative=start-line.Offset;
            int at=MarkdownTableCommands.ClampIntoCell(cells,relative,info.Text);
            int length=Math.Max(0,Math.Min(end,Document.TextLength)-start);
            bool hasText=false;
            int relEnd=end-line.Offset;
            for (int c=0;c<cells.Count && !hasText;c++)
                hasText=Math.Max(cells[c].Start,relative)<Math.Min(cells[c].End,relEnd);
            int target=line.Offset+at;
            if (serializeInsert) typed=!hasText || length==0 ? MarkdownTableCommands.CellInsertText(Document,target,0,typed,cells)
                : MarkdownTableCommands.CellInsertText(Document,start,length,typed,cells);
            bool changesStructure;
            if (!hasText || length == 0) changesStructure = StructureGate(target, 0, typed);
            else if (target >= start && target <= start + length) changesStructure = StructureGate(start, length, typed);
            else changesStructure = StructureGate(new[] { new SourceEdit(start, length, string.Empty), new SourceEdit(target, 0, typed) });
            if (changesStructure) return CellEditRefused;
            Document.BeginUpdate();
            try {
                if (length>0 && hasText) Document.Remove(start,length);
                if (hasText && target>start) target=Math.Max(start,target-length);
                Document.Insert(target,typed);
            } finally { Document.EndUpdate(); }
            int caret=target+typed.Length;
            Editor.TextArea.Caret.Offset=caret;
            if (Editor.TextArea.Selection!=null && !Editor.TextArea.Selection.IsEmpty)
                Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,caret,caret);
            return caret;
        }
        bool MultiCellSelectionBlock(out int start,out int end,out string text) {
            start=end=-1;text=null;
            if (disposed || Options.Busy || Editor.Document != Document) return false;
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return false;
            if (MarkdownTableCommands.SelectionCoversWholeTables(Document,segment.Offset,segment.Length)) return false;
            DocumentLine first=Document.GetLineByOffset(Math.Min(segment.Offset,Document.TextLength));
            DocumentLine last=Document.GetLineByOffset(Math.Min(segment.EndOffset,Document.TextLength));
            if (first==last) return false;
            LineInfo firstInfo=Info(first),lastInfo=Info(last);
            if (!firstInfo.Table || firstInfo.Delimiter || firstInfo.Cells==null || firstInfo.Cells.Count==0) return false;
            if (!lastInfo.Table || lastInfo.TableStart==null || firstInfo.TableStart==null) return false;
            if (lastInfo.Delimiter) { if (segment.EndOffset!=last.Offset) return false; }
            else if (lastInfo.Cells==null || lastInfo.Cells.Count==0) return false;
            if (firstInfo.TableStart.Offset!=lastInfo.TableStart.Offset) return false;
            for (DocumentLine line=first;line!=null;line=line.NextLine) {
                LineInfo info=Info(line);
                if (!info.Table || info.TableStart==null || info.TableStart.Offset!=firstInfo.TableStart.Offset) return false;
                if (line==last) break;
            }
            start=segment.Offset;end=segment.EndOffset;text=Document.GetText(start,end-start);
            return true;
        }
        int ReplaceMultiCellBlock(string insert,int start,int end,bool serializeInsert=false) {
            bool unusedCopyFailed;
            return ReplaceMultiCellBlock(insert,start,end,false,out unusedCopyFailed,serializeInsert);
        }
        int ReplaceMultiCellBlock(string insert,int start,int end,bool copyFirst,out bool copyFailed,bool serializeInsert=false) {
            copyFailed=false;
            if (MarkdownTableCommands.SelectionCoversWholeTables(Document,start,end-start)) return -1;
            DocumentLine first=Document.GetLineByOffset(Math.Min(start,Document.TextLength));
            DocumentLine last=Document.GetLineByOffset(Math.Min(end,Document.TextLength));
            var edits=new List<CellEdit>();
            string pendingInsert=insert;
            int caret=-1;
            for (DocumentLine line=first;line!=null;line=line.NextLine) {
                LineInfo info=Info(line);
                if (!info.Delimiter && info.Table && info.Cells!=null) {
                    int from=line==first ? Math.Max(0,start-line.Offset) : 0;
                    int to=line==last ? Math.Max(0,end-line.Offset) : line.Length;
                    CollectRowCellRebalancedEdits(line,info,LineSpans(info),from,to,ref pendingInsert,edits,ref caret,serializeInsert);
                }
                if (line==last) break;
            }
            if (edits.Count==0 && caret<0 && !string.IsNullOrEmpty(insert)) return -1;
            if (caret<0) {
                var info=Info(first);
                caret=first.Offset+MarkdownTableCommands.ClampIntoCell(EditableCells(first,info),start-first.Offset,info.Text);
            }
            if (CellPlanChangesStructure(edits, caret, pendingInsert)) return CellEditRefused;
            if (copyFirst && edits.Count>0 && !TryCopyForCut()) { copyFailed=true; return -1; }
            Document.BeginUpdate();
            try {
                for (int r=edits.Count-1;r>=0;r--) Document.Replace(edits[r].Start,edits[r].Length,edits[r].Text);
                if (pendingInsert!=null && pendingInsert.Length>0) { Document.Insert(caret,pendingInsert);caret+=pendingInsert.Length; }
                Editor.TextArea.Caret.Offset=caret;
                if (Editor.TextArea.Selection!=null && !Editor.TextArea.Selection.IsEmpty)
                    Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,caret,caret);
            } finally { Document.EndUpdate(); }
            return caret;
        }
        string NormalizeInputNewline(string value) {
            if (value=="\n"||value=="\r"||value=="\r\n") return DocumentNewline();
            return value;
        }
        string DocumentNewline() {
            return SourceEditor.FirstDocumentDelimiter(Document) ?? SelectedNewline();
        }
        string SelectedNewline() {
            Func<string> selected=Options.Newline;string value=selected!=null?selected():null;
            return value=="\r\n"||value=="\r"||value=="\n"?value:NewlineConverter.DefaultNewline;
        }
        internal bool SelectionTouchesDelimiter() {
            if (disposed || Editor.Document != Document) return false;
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return false;
            int start=Math.Max(0,Math.Min(segment.Offset,Document.TextLength));
            int end=Math.Max(start,Math.Min(segment.EndOffset,Document.TextLength));
            if (MarkdownTableCommands.SelectionCoversWholeTables(Document,start,end-start)) return false;
            return RangeSplitsTableHeader(start,end);
        }
        bool RangeSplitsTableHeader(int start,int end) {
            DocumentLine first=Document.GetLineByOffset(start);
            DocumentLine last=Document.GetLineByOffset(Math.Max(start,end-1));
            DocumentLine endLine=Document.GetLineByOffset(end);
            DocumentLine delimiter=null;
            if (Info(first).Delimiter) delimiter=first;
            else if (Info(last).Delimiter) delimiter=last;
            else if (end==endLine.Offset && !Object.ReferenceEquals(endLine,last) && Info(endLine).Delimiter) delimiter=endLine;
            if (delimiter==null) return false;
            DocumentLine header=delimiter.PreviousLine;
            return header==null || start>header.Offset || end<delimiter.EndOffset;
        }
        internal bool SelectionBreaksFence(bool protectedEnd = false) {
            if (disposed || Options.Busy || !Options.HideMarkers || Editor.Document != Document) return false;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return false;
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return false;
            return PlanProtectedRange(segment.Offset, segment.EndOffset, false, false, protectedEnd).Refusal != SelectionRefusal.None;
        }
        bool IsUnclosedFenceOpener(DocumentLine line, LineInfo info) {
            if (line == null || line.IsDeleted || info == null || !info.FenceLine || info.Before.Fence != '\0') return false;
            if (!ResolveThrough(line.LineNumber)) return false;
            BlockState after = blocks.After(line.LineNumber);
            DocumentLine closer;
            return blocks.TryGetFenceCloser(line, after.Fence, after.FenceLength, KeystrokeBlockScanLimit, out closer) && closer == null;
        }
        bool RangeBreaksFence(int start,int end,bool adjustBoundary,bool bothViews) {
            if (disposed || Document == null) return false;
            if (!bothViews && !Options.HideMarkers) return false;
            if (start<0) start=0;
            if (end>Document.TextLength) end=Document.TextLength;
            if (end<=start) return false;
            if (start==0 && end>=Document.TextLength) return false;
            if (adjustBoundary) FenceSelectionQueryRange(start,end,out start,out end);
            DocumentLine first=Document.GetLineByOffset(start);
            DocumentLine last=Document.GetLineByOffset(Math.Max(start,end-1));
            bool openerInside=false;
            for (DocumentLine line=first;line!=null;line=line.NextLine) {
                bool touched=end>line.Offset && start<line.EndOffset;
                if (touched && line.Length>=3) {
                    string raw=Document.GetText(line.Offset,line.Length);
                    if (raw.IndexOf("```",StringComparison.Ordinal)>=0 || raw.IndexOf("~~~",StringComparison.Ordinal)>=0) {
                        LineInfo info=Info(line);
                        if (info.FenceLine) {
                            bool whole=line.Offset>=start && line.EndOffset<=end;
                            if (info.Before.Fence=='\0') {
                                if (!IsUnclosedFenceOpener(line, info)) {
                                    if (!whole) return true;
                                    openerInside=true;
                                }
                            } else {
                                if (!openerInside || !whole) return true;
                                openerInside=false;
                            }
                        }
                    }
                }
                if (line==last) break;
            }
            return openerInside;
        }
        bool EvaluateDateTimeGuard(int start,int end) {
            if (start==0 && end>=Document.TextLength) return false;
            if (RangeBreaksFence(start, end, false, true)) return true;
            bool tables=MarkdownTableCommands.SelectionCoversWholeTables(Document,start,end-start);
            DocumentLine first=Document.GetLineByOffset(start);
            DocumentLine last=Document.GetLineByOffset(end);
            if (!tables) {
                for (DocumentLine line=first;line!=null;line=line.NextLine) {
                    string raw=Document.GetText(line.Offset,line.Length);
                    if (raw.IndexOf('|')>=0 && raw.IndexOf('-')>=0 && Info(line).Delimiter) return true;
                    if (line==last) break;
                }
            }
            for (int pass=0;pass<2;pass++) {
                DocumentLine line=pass==0 ? first : last;
                if (pass==1 && line==first) break;
                int from=Math.Max(start,line.Offset)-line.Offset;
                int to=Math.Min(end,line.EndOffset)-line.Offset;
                if (to<=from || (from==0 && to==line.Length)) continue;
                LineInfo info=Info(line);
                if (info.Code || info.FenceLine) continue;
                string text=Document.GetText(line.Offset,line.Length);
                if (MainWindow.DateTimeCutsCodeSpan(text,from,to) || LinkPasteRules.CutsInlinePair(text,from,to,info.Table)) return true;
            }
            return false;
        }
        bool IsReadOnlySurface { get { return Options.ReadOnly || Editor.IsReadOnly; } }
        bool TryCopyForCut() {
            if (HostCutCopy != null) return HostCutCopy();
            if (Editor.Document != Document) return false;
            int start, length;
            ReadCurrentEditRange(out start, out length);
            if (length <= 0) {
                if (Editor.Options == null || !Editor.Options.CutCopyWholeLine || Document.TextLength <= 0) return false;
                DocumentLine line = Document.GetLineByOffset(start);
                start = line.Offset;
                length = line.TotalLength;
            }
            if (length <= 0) return false;
            string text = Document.GetText(start, length).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            if (!ClipboardRetry.TrySetText(text)) {
                Action<string> notice = Options == null ? null : Options.Notice;
                Func<string, string> translate = Options == null ? null : Options.Translate;
                if (notice != null) notice(translate == null ? "클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요." : translate("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
                return false;
            }
            return true;
        }
        void SetEditSelection(int origStart, int origEnd, int origCaret) {
            if (origStart < 0 || origEnd < origStart || origEnd > Document.TextLength) return;
            bool caretAtStart=origCaret<=origStart;
            int activeEnd=caretAtStart ? origStart : origEnd;
            MoveCaretAndSelection(activeEnd,caretAtStart ? origEnd : origStart,activeEnd,TablePositionOrigin.GuardedEdit);
        }
        GuardOutcome ClearTableSelectionCells(bool copyFirst) {
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return GuardOutcome.PassThrough;
            int start=Math.Max(0,Math.Min(segment.Offset,Document.TextLength));
            int length=Math.Max(0,Math.Min(segment.Length,Document.TextLength-start));
            if (length<=0) return GuardOutcome.PassThrough;
            DocumentLine line=Document.GetLineByOffset(start);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.Cells==null || info.Cells.Count==0) return GuardOutcome.PassThrough;
            List<Cell> cells=EditableCells(line,info);
            if (!MarkdownTableCommands.SpansCellBoundary(Document,start,length,cells)) return GuardOutcome.PassThrough;
            CommandResult clear=MarkdownTableCommands.ClearCellSelection(Document,start,length,cells,EditableTableCellCount);
            if (clear==null) return GuardOutcome.PassThrough;
            if (StructureGate(clear) || (copyFirst && clear.Edits.Count>0 && !TryCopyForCut())) return GuardOutcome.Refused;
            tableCaretGuarded=true;
            Document.BeginUpdate();
            try {
                foreach (SourceEdit edit in clear.Edits) Document.Replace(edit.Offset,edit.Length,edit.Text);
                int caret=Math.Max(0,Math.Min(clear.SelectionStart,Document.TextLength));
                Editor.TextArea.Caret.Offset=caret;
                if (Editor.TextArea.Selection!=null && !Editor.TextArea.Selection.IsEmpty)
                    Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,caret,caret);
            } finally {
                Document.EndUpdate();
                tableCaretGuarded=false;
            }
            RevalidateCaretColumn(Editor.TextArea);
            return GuardOutcome.Applied;
        }
        GuardOutcome ApplyBoundaryTableSelection(CommandResult plan, bool copyFirst) {
            if (StructureGate(plan)) return GuardOutcome.Refused;
            if (plan == null) return GuardOutcome.PassThrough;
            if (copyFirst && plan.Edits.Count > 0 && !TryCopyForCut()) return GuardOutcome.Refused;
            tableCaretGuarded=true;
            Document.BeginUpdate();
            try {
                foreach (SourceEdit edit in plan.Edits) Document.Replace(edit.Offset,edit.Length,edit.Text);
                int caret=Math.Max(0,Math.Min(plan.SelectionStart,Document.TextLength));
                Editor.TextArea.Caret.Offset=caret;
                if (Editor.TextArea.Selection!=null && !Editor.TextArea.Selection.IsEmpty)
                    Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,caret,caret);
            } finally {
                Document.EndUpdate();
                tableCaretGuarded=false;
            }
            NormalizeTableCaret();
            RevalidateCaretColumn(Editor.TextArea);
            return GuardOutcome.Applied;
        }
        GuardOutcome FenceSelectionDelete(bool copyFirst) {
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return GuardOutcome.PassThrough;
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return GuardOutcome.PassThrough;
            int origStart = segment.Offset, origEnd = segment.EndOffset, origCaret = Editor.CaretOffset;
            int queryStart, queryEnd;
            FenceSelectionQueryRange(segment.Offset, segment.EndOffset, out queryStart, out queryEnd);
            if (MarkdownCommands.RemoveSelectionWithFences(Document, queryStart, queryEnd - queryStart) == null) return GuardOutcome.PassThrough;
            WidenHiddenSelection();
            WidenEmptyPair();
            WidenHiddenPairs();
            segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return GuardOutcome.PassThrough;
            FenceSelectionQueryRange(segment.Offset, segment.EndOffset, out queryStart, out queryEnd);
            CommandResult result = MarkdownCommands.RemoveSelectionWithFences(Document, queryStart, queryEnd - queryStart);
            if (result == null || result.Edits.Count == 0) return GuardOutcome.PassThrough;
            if (StructureGate(result) || (copyFirst && !TryCopyForCut())) {
                SetEditSelection(origStart, origEnd, origCaret);
                return GuardOutcome.Refused;
            }
            return ApplyDeleteResult(result, true);
        }
        GuardOutcome ApplyDeleteResult(CommandResult result, bool validated = false) {
            if (!validated && StructureGate(result)) return GuardOutcome.Refused;
            Editor.EndTypingRun();
            Document.BeginUpdate();
            try {
                foreach (SourceEdit edit in result.Edits) Document.Replace(edit.Offset, edit.Length, edit.Text);
            } finally {
                Document.EndUpdate();
            }
            int caret = Math.Max(0, Math.Min(result.SelectionStart, Document.TextLength));
            Editor.TextArea.Caret.Offset = caret;
            if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty)
                Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, caret, caret);
            RevalidateCaretColumn(Editor.TextArea);
            return GuardOutcome.Applied;
        }
        internal GuardOutcome TryGuardedReplace(int start, int length, string text, EditOrigin origin) {
            if (disposed || Document == null || Editor.Document != Document) return GuardOutcome.PassThrough;
            if (start < 0 || length < 0 || start > Document.TextLength || start + length > Document.TextLength) return GuardOutcome.PassThrough;
            if (!ResolveEditThrough(start + length)) return GuardOutcome.Refused;
            if (origin == EditOrigin.DateTime) {
                if (length <= 0) return GuardOutcome.PassThrough;
                int end = start + length, safeEnd = ProtectedSelectionEnd(start, end);
                if (EvaluateDateTimeGuard(start, safeEnd)) return GuardOutcome.Refused;
                if (safeEnd != end) SetEditSelection(start, safeEnd, Editor.CaretOffset);
                return GuardOutcome.PassThrough;
            }
            if (Options.Busy) return GuardOutcome.PassThrough;
            if (IsReadOnlySurface) return GuardOutcome.Refused;
            var rectangle = Editor.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            if (RectangleSelectionHelper.HasMultipleRows(rectangle)) {
                if (RefusesRectangleEdit()) {
                    if (origin == EditOrigin.Typing) Editor.EndTypingRun();
                    return GuardOutcome.Refused;
                }
                bool backward = origin == EditOrigin.Backspace || origin == EditOrigin.WordBackspace;
                bool word = origin == EditOrigin.WordBackspace || origin == EditOrigin.WordDelete;
                bool imeStart = origin == EditOrigin.ImeStartComposition;
                if (origin != EditOrigin.Typing && origin != EditOrigin.Delete && !backward && !word && !imeStart) return GuardOutcome.PassThrough;
                if (imeStart) {
                    if (RectangleSelectionHelper.ApplyTextEdit(Editor, rectangle, string.Empty, false, false, selectionOnly:true, dryRun:true)) {
                        Editor.DeferImeSelection();
                        return GuardOutcome.Applied;
                    }
                    NotifyStructureRefusal();
                    return GuardOutcome.Refused;
                }
                if (RectangleSelectionHelper.ApplyTextEdit(Editor, rectangle, text ?? string.Empty, backward, word, selectionOnly:false)) return GuardOutcome.Applied;
                NotifyStructureRefusal();
                return GuardOutcome.Refused;
            }
            RectangleSelectionHelper.LinearizeSingleRow(Editor.TextArea);
            {
                int curStart, curLen;
                ReadCurrentEditRange(out curStart, out curLen);
                if (curStart != start || curLen != length) {
                    if (length == 0) {
                        if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty)
                            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, start, start);
                        Editor.TextArea.Caret.Offset = start;
                    } else {
                        SetEditSelection(start, start + length, start + length);
                    }
                }
            }
            return length > 0
                ? GuardSelectionEdit(start, length, text, origin)
                : GuardCaretEdit(start, text, origin);
        }
        internal enum SelectionRefusal { None, TableHeader, Fence, Unresolved }
        internal struct ProtectedRange {
            internal int End;
            internal bool WholeTables;
            internal SelectionRefusal Refusal;
        }
        internal ProtectedRange PlanProtectedRange(int start, int end, bool deleting, bool checkTableHeader, bool trimEnd = true) {
            if (!ResolveEditThrough(end)) return new ProtectedRange { End = end, Refusal = SelectionRefusal.Unresolved };
            var plan = new ProtectedRange { End = trimEnd ? ProtectedSelectionEnd(start, end, deleting) : end };
            if (plan.End <= start) return plan;
            if (checkTableHeader) {
                plan.WholeTables = MarkdownTableCommands.SelectionCoversWholeTables(Document, start, plan.End - start);
                if (!plan.WholeTables && RangeSplitsTableHeader(start, plan.End)) {
                    plan.Refusal = SelectionRefusal.TableHeader;
                    return plan;
                }
            }
            if (RangeBreaksFence(start, plan.End, true, false)) plan.Refusal = SelectionRefusal.Fence;
            return plan;
        }
        GuardOutcome GuardSelectionEdit(int start, int length, string text, EditOrigin origin) {
            if (origin == EditOrigin.Typing && string.IsNullOrEmpty(text)) return GuardOutcome.PassThrough;
            int end = start + length;
            bool deleting = origin == EditOrigin.Backspace || origin == EditOrigin.Delete ||
                origin == EditOrigin.WordBackspace || origin == EditOrigin.WordDelete ||
                origin == EditOrigin.Cut || origin == EditOrigin.ImeStartComposition;
            ProtectedRange plan = PlanProtectedRange(start, end, deleting && origin != EditOrigin.ImeStartComposition, true);
            if (plan.End == start) {
                SetEditSelection(start, start, Editor.CaretOffset);
                return deleting ? GuardOutcome.Applied : GuardCaretEdit(Editor.CaretOffset, text, origin);
            }
            if (plan.Refusal != SelectionRefusal.None && (!deleting || plan.Refusal != SelectionRefusal.Fence)) {
                if (origin == EditOrigin.Typing) Editor.EndTypingRun();
                return GuardOutcome.Refused;
            }
            int originalCaret = Editor.CaretOffset;
            if (plan.End != end) SetEditSelection(start, plan.End, originalCaret);
            GuardOutcome outcome = GuardSelectionEditInRange(start, plan.End - start, text, origin, plan);
            if (outcome == GuardOutcome.Refused && plan.End != end) SetEditSelection(start, end, originalCaret);
            return outcome;
        }
        GuardOutcome GuardSelectionEditInRange(int start, int length, string text, EditOrigin origin, ProtectedRange plan) {
            bool wholeTables = plan.WholeTables;
            bool isCut = origin == EditOrigin.Cut;
            bool isDelete = origin == EditOrigin.Backspace || origin == EditOrigin.Delete ||
                origin == EditOrigin.WordBackspace || origin == EditOrigin.WordDelete ||
                isCut || origin == EditOrigin.ImeStartComposition;
            bool isTyping = origin == EditOrigin.Typing;
            bool isPaste = origin == EditOrigin.Paste;
            bool isNewline = isTyping && (text == "\r" || text == "\n" || text == "\r\n");

            if (!wholeTables && (isDelete || isTyping || isPaste)) {
                var boundary = MarkdownTableCommands.PlanBoundarySelection(Document, start, length, EditableTableCellCount);
                if (boundary != null) {
                    if (boundary.Refused || plan.Refusal != SelectionRefusal.None) {
                        if (isTyping) Editor.EndTypingRun();
                        return GuardOutcome.Refused;
                    }
                    string insert = isDelete ? string.Empty : text;
                    if (isPaste && insert == null) {
                        if (HostPaste != null && !hostPasting) {
                            hostPasting = true;
                            try { HostPaste(); }
                            finally { hostPasting = false; }
                            return GuardOutcome.Applied;
                        }
                        if (!ClipboardRetry.TryGetText(out insert) || insert == null) return GuardOutcome.Refused;
                    }
                    if (!string.IsNullOrEmpty(insert)) insert = NormalizeInputNewline(insert.Replace("\r\n", "\n").Replace('\r', '\n'));
                    CommandResult replacement = boundary.Build(insert ?? string.Empty);
                    if (replacement == null) {
                        if (isTyping) Editor.EndTypingRun();
                        return GuardOutcome.Refused;
                    }
                    return ApplyBoundaryTableSelection(replacement, isCut);
                }
            }

            if (isDelete) {
                GuardOutcome fenceOutcome = FenceSelectionDelete(isCut);
                if (fenceOutcome != GuardOutcome.PassThrough) return fenceOutcome;
                if (plan.Refusal == SelectionRefusal.Fence) return GuardOutcome.Refused;
                if (wholeTables) {
                    CommandResult whole = PlanWholeTableRemoval(start, start + length);
                    if (whole != null) return ApplyBoundaryTableSelection(whole, isCut);
                }
            }

            if (!wholeTables) {
                if (isTyping && !isNewline) {
                    DocumentLine typingLine = Document.GetLineByOffset(Math.Min(Editor.CaretOffset, Document.TextLength));
                    LineInfo typingInfo = Info(typingLine);
                    if (typingInfo.Table && typingInfo.Delimiter) { Editor.EndTypingRun(); return GuardOutcome.Refused; }
                    int blockStart, blockEnd; string blockText;
                    if (MultiCellSelectionBlock(out blockStart, out blockEnd, out blockText)) {
                        int caret = ReplaceMultiCellBlock(text, blockStart, blockEnd, true);
                        if (caret == -1) caret = InsertTypedAtBlockEdge(text, blockStart, true);
                        return caret >= 0 ? GuardOutcome.Applied : GuardOutcome.Refused;
                    }
                    int mStart, mEnd; string mSelected;
                    if (MultiCellSelection(out mStart, out mEnd, out mSelected)) {
                        int placed = ReplaceMultiCell(text, false, true);
                        if (placed == -1) placed = InsertTypedAtBlockEdge(text, mStart, true);
                        return placed >= 0 ? GuardOutcome.Applied : GuardOutcome.Refused;
                    }
                } else if (isDelete) {
                    int mStart, mEnd; string mSelected;
                    if (MultiCellSelection(out mStart, out mEnd, out mSelected, true)) {
                        int result = ReplaceMultiCell(null, true, false, mEnd > mStart && isCut);
                        if (result >= 0) return GuardOutcome.Applied;
                        if (result == CellEditRefused) return GuardOutcome.Refused;
                    }
                    int blockStart, blockEnd; string blockText;
                    if (MultiCellSelectionBlock(out blockStart, out blockEnd, out blockText)) {
                        bool copyFailed;
                        int result = ReplaceMultiCellBlock(null, blockStart, blockEnd, isCut, out copyFailed);
                        if (result >= 0) return GuardOutcome.Applied;
                        if (copyFailed || result == CellEditRefused) return GuardOutcome.Refused;
                    }
                    GuardOutcome clearCells = ClearTableSelectionCells(isCut);
                    if (clearCells != GuardOutcome.PassThrough) return clearCells;
                } else if (isPaste) {
                    if (text == null && HostPaste != null && !hostPasting) {
                        hostPasting = true;
                        try { HostPaste(); }
                        finally { hostPasting = false; }
                        return GuardOutcome.Applied;
                    }
                    int mStart, mEnd; string mSelected;
                    if (MultiCellSelection(out mStart, out mEnd, out mSelected, false)) {
                        string insert = text;
                        if (insert == null && !ClipboardRetry.TryGetText(out insert)) insert = null;
                        if (insert != null) {
                            insert = NormalizeInputNewline(insert.Replace("\r\n", "\n").Replace('\r', '\n'));
                            int result = ReplaceMultiCell(insert, false, true);
                            if (result == -1 && !string.IsNullOrEmpty(insert)) result = InsertCellTextAtSelection(insert, mStart, mEnd, true);
                            return result == CellEditRefused ? GuardOutcome.Refused : GuardOutcome.Applied;
                        }
                    }
                    int blockStart, blockEnd; string blockText;
                    if (MultiCellSelectionBlock(out blockStart, out blockEnd, out blockText)) {
                        string blockInsert = text;
                        if (blockInsert == null && !ClipboardRetry.TryGetText(out blockInsert)) blockInsert = null;
                        if (blockInsert != null) {
                            blockInsert = NormalizeInputNewline(blockInsert.Replace("\r\n", "\n").Replace('\r', '\n'));
                            int result = ReplaceMultiCellBlock(blockInsert, blockStart, blockEnd, true);
                            if (result == -1 && !string.IsNullOrEmpty(blockInsert)) result = InsertTypedAtBlockEdge(blockInsert, blockStart, true);
                            return result == CellEditRefused ? GuardOutcome.Refused : GuardOutcome.Applied;
                        }
                    }
                }
            }

            if (!wholeTables) {
                if (isDelete) {
                    GuardOutcome pipeDel = TableCellSelectionPipeGuard(isCut);
                    if (pipeDel != GuardOutcome.PassThrough) return pipeDel;
                }
                if (isTyping && !isNewline) {
                    GuardOutcome pipeOutcome = GuardTablePipeTyping(start, length, text);
                    if (pipeOutcome != GuardOutcome.PassThrough) return pipeOutcome;
                }
            }

            if (isTyping && Editor.IsImeCommitInput && text.IndexOfAny(new[] { '\r', '\n' }) >= 0) {
                var placement = PlanBlockPlacement(Document, this, start, length, text, LineNewline(Document.GetLineByOffset(start)), false, false, false);
                if (placement != null) {
                    if (placement.Edits.Count == 0) { NotifyStructureRefusal(); return GuardOutcome.Refused; }
                    return ApplyDeleteResult(placement, true);
                }
            }
            {
                if (isDelete) {
                    if (origin == EditOrigin.ImeStartComposition && DeferInlineSelectionForIme(start, start + length))
                        return GuardOutcome.Applied;
                    int origStart = start, origEnd = start + length, origCaret = Editor.CaretOffset;
                    WidenHiddenSelection();
                    WidenEmptyPair();
                    bool copyFailed = false;
                    if (Options.HideMarkers && RebalanceSelection(string.Empty, false, isCut, origin != EditOrigin.ImeStartComposition, out copyFailed)) return GuardOutcome.Applied;
                    if (copyFailed) {
                        SetEditSelection(origStart, origEnd, origCaret);
                        return GuardOutcome.Refused;
                    }
                    WidenHiddenPairs();
                    if (GuardedSelectionPassThrough(string.Empty) == GuardOutcome.Refused) {
                        SetEditSelection(origStart, origEnd, origCaret);
                        return GuardOutcome.Refused;
                    }
                    if (isCut) {
                        if (!TryCopyForCut()) {
                            SetEditSelection(origStart, origEnd, origCaret);
                            return GuardOutcome.Refused;
                        }
                        if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty) {
                            Editor.EndTypingRun();
                            Editor.TextArea.Selection.ReplaceSelectionWithText(string.Empty);
                            SafeBringCaretToView(Editor.TextArea);
                        }
                        return GuardOutcome.Applied;
                    }
                    return GuardOutcome.PassThrough;
                }
                if (isTyping && Options.HideMarkers) {
                    WidenHiddenSelection();
                    bool refused = false;
                    if (text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0 && RebalanceSelection(text, true, false, false, out refused)) return GuardOutcome.Applied;
                    if (refused) return GuardOutcome.Refused;
                    WidenHiddenPairs();
                    return GuardedSelectionPassThrough(text);
                }
                if (isPaste) {
                    if (text == null && HostPaste != null && !hostPasting) {
                        hostPasting = true;
                        try { HostPaste(); }
                        finally { hostPasting = false; }
                        return GuardOutcome.Applied;
                    }
                    if (Options.HideMarkers) {
                        if (text != null && (text.IndexOf('\n') >= 0 || text.IndexOf('\r') >= 0)) {
                            bool refused;
                            if (RebalanceSelection(text, false, false, false, out refused)) return GuardOutcome.Applied;
                            if (refused) return GuardOutcome.Refused;
                            PrepareHiddenPasteSelection();
                        } else PrepareHiddenPaste();
                    }
                    return text == null ? GuardOutcome.PassThrough : GuardedSelectionPassThrough(text);
                }
            }
            return isTyping || (isPaste && text != null) ? GuardedSelectionPassThrough(text) : GuardOutcome.PassThrough;
        }
        CommandResult PlanWholeTableRemoval(int start, int end) {
            DocumentLine first = Document.GetLineByOffset(start), last = Document.GetLineByOffset(end);
            LineInfo firstInfo = Info(first), lastInfo = Info(Document.GetLineByOffset(end - 1));
            bool startIn = firstInfo.Table || firstInfo.Delimiter, endIn = lastInfo.Table || lastInfo.Delimiter;
            if (!startIn && !endIn) return null;
            CommandResult whole = MarkdownTableCommands.DeleteWholeTableSelection(Document, start, end - start);
            if (whole == null || startIn == endIn) return whole;
            int editStart, editLength, caret;
            string editText;
            var result = new CommandResult();
            if (startIn) {
                if (end <= last.Offset || !PlanSelectionReplace(last.Offset, end, string.Empty, out editStart, out editLength, out editText, out caret) ||
                    editStart < last.Offset || editStart + editLength > last.EndOffset) return whole;
                result.Add(start, editStart + editLength - start, Document.GetText(last.Offset, editStart - last.Offset) + editText);
                result.SelectionStart = start + caret - last.Offset;
            } else {
                if (start >= first.EndOffset || !PlanSelectionReplace(start, first.EndOffset, string.Empty, out editStart, out editLength, out editText, out caret) ||
                    editStart < first.Offset || editStart + editLength > first.EndOffset) return whole;
                int kept = editStart + editLength;
                result.Add(editStart, end - editStart, editText + Document.GetText(kept, first.EndOffset - kept));
                result.SelectionStart = caret;
            }
            return result;
        }
        GuardOutcome GuardCaretEdit(int offset, string text, EditOrigin origin) {
            if (origin == EditOrigin.Typing) {
                if (string.IsNullOrEmpty(text)) return GuardOutcome.PassThrough;
                bool isNewline = IsSingleInputNewline(text);
                DocumentLine line = Document.GetLineByOffset(offset);
                LineInfo info = Info(line);
                int target;
                if (Options.HideMarkers && TryHiddenFenceInsertionTarget(line, info, out target)) {
                    if (target == offset) return GuardOutcome.Refused;
                    offset = target;
                    Editor.TextArea.Caret.Offset = offset;
                    RevalidateCaretColumn(Editor.TextArea);
                    line = Document.GetLineByOffset(offset);
                    info = Info(line);
                }
                if (!isNewline && info.Table && info.Delimiter) { Editor.EndTypingRun(); return GuardOutcome.Refused; }
                int tableAt=NormalizeTablePosition(offset,offset,offset,TablePositionOrigin.Insertion).Caret;
                if (tableAt != offset) {
                    offset = tableAt;
                    Editor.TextArea.Caret.Offset = offset;
                }
                if (!isNewline) {
                    GuardOutcome pipeOutcome = GuardTablePipeTyping(offset, 0, text);
                    if (pipeOutcome != GuardOutcome.PassThrough) return pipeOutcome;
                }
                return GuardOutcome.PassThrough;
            }
            if (origin == EditOrigin.Paste) {
                if (text == null && HostPaste != null && !hostPasting) {
                    hostPasting = true;
                    try { HostPaste(); }
                    finally { hostPasting = false; }
                    return GuardOutcome.Applied;
                }
                DocumentLine pasteLine = Document.GetLineByOffset(offset);
                LineInfo pasteInfo = Info(pasteLine);
                if (pasteInfo.Table && pasteInfo.Delimiter) return GuardOutcome.Refused;
                if (Options.HideMarkers) PrepareHiddenPaste();
                return text == null ? GuardOutcome.PassThrough : GuardedSelectionPassThrough(text);
            }
            bool back = origin == EditOrigin.Backspace;
            bool forward = origin == EditOrigin.Delete;
            bool wordBack = origin == EditOrigin.WordBackspace;
            bool wordForward = origin == EditOrigin.WordDelete;
            bool cut = origin == EditOrigin.Cut;
            if (!back && !forward && !wordBack && !wordForward && !cut) return GuardOutcome.PassThrough;
            if (cut) return GuardWholeLineCut(offset);
            bool backKey = back || wordBack;
            bool word = wordBack || wordForward;
            bool basic = Options.HideMarkers;
            DocumentLine row = Document.GetLineByOffset(offset);
            LineInfo rowInfo = Info(row);
            if (rowInfo.Delimiter && row.PreviousLine != null) return GuardOutcome.Refused;
            if (!word) {
                CommandResult structural = PlanCaretStructureDelete(offset, row, rowInfo, back, basic);
                if (structural != null) {
                    if (structural.Edits.Count > 0) {
                        return ApplyDeleteResult(structural);
                    } else Editor.Select(structural.SelectionStart, structural.SelectionLength);
                    return GuardOutcome.Applied;
                }
            }
            if (TableCellWall(backKey, word)) return GuardOutcome.Applied;

            int relative = offset - row.Offset, point = relative;
            bool adjacent = false, hasMarkers = false;
            List<MarkdownInlineSpans.Span> spans = null;
            if (basic)
                point = HiddenDeletePoint(rowInfo, relative, backKey, ref spans, out adjacent, out hasMarkers);
            DocumentLine neighbor = backKey ? row.PreviousLine : row.NextLine;
            if (point == (backKey ? 0 : row.Length)) {
                if (neighbor == null) return relative == point ? GuardOutcome.PassThrough : GuardOutcome.Applied;
                return GuardLineJoinDelete(row, rowInfo, neighbor, backKey, word);
            }
            GuardOutcome pipeDelete = TablePipeDelete(backKey, word);
            if (pipeDelete != GuardOutcome.PassThrough) return pipeDelete;
            if (basic) {
                GuardOutcome fenceDel = TryHiddenFenceDelete(row, rowInfo, null, backKey, offset);
                if (fenceDel != GuardOutcome.PassThrough) return fenceDel;
            }
            if (word && WordDeleteKeepsPair(wordBack)) return GuardOutcome.Applied;
            if (!Options.HideMarkers) {
                if (word && LiveWordEmptyPairDelete(wordBack)) return GuardOutcome.Applied;
                if (Editor.SelectionLength == 0 && LiveTableCellDelete(back, wordBack, wordForward)) return GuardOutcome.Applied;
                if (PassThroughDeleteChangesStructure(row, offset, backKey, word)) return GuardOutcome.Refused;
                return GuardOutcome.PassThrough;
            }
            if (!backKey && HiddenEscapeForwardDelete(wordForward)) return GuardOutcome.Applied;
            if (word) {
                bool clipped;
                int step;
                try { step = WordStepOffset(backKey, row, true, out clipped); }
                catch (Exception) { return GuardOutcome.Refused; }
                bool refused;
                if (WordMarkerDelete(row, rowInfo, offset, step, out refused)) return refused ? GuardOutcome.Refused : GuardOutcome.Applied;
                if (!clipped) return GuardedPassThrough(Math.Min(step, offset), Math.Abs(step - offset), string.Empty);
                if (step == offset) return GuardOutcome.Refused;
                int start = Math.Min(step, offset);
                return RemoveRangeKeepingCaret(start, Math.Abs(step - offset), start);
            }
            if (HiddenTextDelete(back, row, rowInfo, relative, point, spans, adjacent, hasMarkers) || HiddenUnitDelete(back)) return GuardOutcome.Applied;
            if (PassThroughDeleteChangesStructure(row, offset, backKey, false)) return GuardOutcome.Refused;
            return GuardOutcome.PassThrough;
        }
        GuardOutcome GuardTablePipeTyping(int start, int length, string text) {
            if (string.IsNullOrEmpty(text)) return GuardOutcome.PassThrough;
            if (!MarkdownTableCommands.NeedsCellInsertGuard(Document, start, length, text)) return GuardOutcome.PassThrough;
            bool pipe = text.IndexOf('|') >= 0;
            bool hasBreak = text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0;
            if (start < 0 || start > Document.TextLength || start + length > Document.TextLength) return GuardOutcome.PassThrough;
            DocumentLine line = Document.GetLineByOffset(start);
            if (length > 0 && Document.GetLineByOffset(start + length).LineNumber != line.LineNumber) return GuardOutcome.PassThrough;
            LineInfo info = Info(line);
            if (info.Table && info.Delimiter) return pipe ? GuardOutcome.Refused : GuardOutcome.PassThrough;
            if (!info.Table || info.Cells == null || info.Cells.Count == 0) return GuardOutcome.PassThrough;
            int relative = start - line.Offset;
            int cell = TypingCellAt(info, relative);
            if (cell < 0) {
                int firstInnerStart, firstInnerEnd, lastInnerStart, lastInnerEnd;
                CellBounds(info.Cells, 0, out firstInnerStart, out firstInnerEnd);
                CellBounds(info.Cells, info.Cells.Count - 1, out lastInnerStart, out lastInnerEnd);
                if (relative < firstInnerStart || (lastInnerEnd < info.Text.Length && info.Text[lastInnerEnd] == '|' && relative > lastInnerEnd))
                    return GuardOutcome.Refused;
                return GuardOutcome.PassThrough;
            }
            int innerStart, innerEnd;
            CellBounds(info.Cells, cell, out innerStart, out innerEnd);
            if (length > 0 && start + length - line.Offset > innerEnd) return GuardOutcome.PassThrough;
            if (length == 0) {
                start = line.Offset + MarkdownTableCommands.ClampIntoCell(EditableCells(line, info), relative, info.Text);
                relative = start - line.Offset;
            }
            if (!pipe && !hasBreak) {
                if (info.Text == null) return GuardOutcome.PassThrough;
                int relStart = relative, relEnd = relStart + length;
                if (relStart < 0 || relEnd > info.Text.Length) return GuardOutcome.PassThrough;
                int trailing = 0;
                for (int q = text.Length - 1; q >= 0 && text[q] == '\\'; q--) trailing++;
                int newBefore = trailing;
                if (trailing == text.Length) {
                    for (int q = relStart - 1; q >= 0 && info.Text[q] == '\\'; q--) newBefore++;
                }
                if (!MarkdownTableCommands.NeedsTrailingBackslashBeforePipe(Document, line.Offset, line.Offset + line.Length, start + length, newBefore)) return GuardOutcome.PassThrough;
                if (length == 0) {
                    if (StructureGate(start, 0, text + "\\")) return GuardOutcome.Refused;
                    Document.BeginUpdate();
                    try {
                        Document.Replace(start, 0, text + "\\");
                        Editor.Select(start + text.Length + 1, 0);
                    } finally { Document.EndUpdate(); }
                    return GuardOutcome.Applied;
                }
            }
            string insert = MarkdownTableCommands.CellInsertText(Document, start, length, text, info.Cells);
            int planStart, planLength, planCaret;
            string planText;
            if (length > 0 && PlanSelectionReplace(start, start + length, insert, false, out planStart, out planLength, out planText, out planCaret, true)) {
                if (StructureGate(planStart, planLength, planText)) return GuardOutcome.Refused;
                Document.BeginUpdate();
                try {
                    Document.Replace(planStart, planLength, planText);
                    Editor.Select(Math.Max(0, Math.Min(planCaret, Document.TextLength)), 0);
                } finally { Document.EndUpdate(); }
                return GuardOutcome.Applied;
            }
            if (StructureGate(start, length, insert)) return GuardOutcome.Refused;
            Document.BeginUpdate();
            try {
                Document.Replace(start, length, insert);
                Editor.Select(start + insert.Length, 0);
            } finally { Document.EndUpdate(); }
            return GuardOutcome.Applied;
        }
        void ReadCurrentEditRange(out int start, out int length) {
            if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty) {
                ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
                if (segment != null && segment.Length > 0) {
                    start = Math.Max(0, Math.Min(segment.Offset, Document.TextLength));
                    length = Math.Max(0, Math.Min(segment.Length, Document.TextLength - start));
                    return;
                }
            }
            start = Math.Max(0, Math.Min(Editor.CaretOffset, Document.TextLength));
            length = 0;
        }
        bool WritableReplacement(int start, int length) {
            var provider = Editor.TextArea.ReadOnlySectionProvider;
            if (!provider.CanInsert(start)) return false;
            if (length == 0) return true;
            foreach (ISegment writable in provider.GetDeletableSegments(new ICSharpCode.AvalonEdit.Editing.SelectionSegment(start, start + length)))
                if (writable.Offset == start && writable.Length == length) return true;
            return false;
        }
        bool InlineSelectionRange(int start, int end, out int bodyStart) {
            DocumentLine first = Document.GetLineByOffset(start), last = Document.GetLineByOffset(end);
            bodyStart = first.Offset;
            if (Info(first).Replacements.Count == 0 && Info(last).Replacements.Count == 0) return false;
            for (DocumentLine row = first; row != null; row = row.NextLine) {
                LineInfo info = Info(row);
                if (!info.StateKnown || info.Text.Length != row.Length || info.SetextUnderline > 0 || info.HtmlTagLine ||
                    BlockAt(Document, row).BlocksStructuralEditing || ClassifyRow(row, info) != StructuralRow.Text) return false;
                foreach (Replacement run in info.Replacements) {
                    if (!run.Prefix || run.Length <= 0) continue;
                    if (row != first || start < row.Offset + run.Start + run.Length) return false;
                    bodyStart = Math.Max(bodyStart, row.Offset + run.Start + run.Length);
                }
                if (row == last) return true;
            }
            return false;
        }
        internal CommandResult BalanceStructuralSelection(CommandResult plan, int start, int end, bool enter) {
            if (end <= start || !Options.HideMarkers || plan.SelectionLength != 0) return plan;
            for (int i = 0; i < plan.Edits.Count; i++) {
                SourceEdit edit = plan.Edits[i];
                if (edit.Offset != start || edit.Length != end - start) continue;
                int bodyStart;
                if (!InlineSelectionRange(start, end, out bodyStart)) return plan;
                int at, length, caret;
                string text;
                if (!PlanSelectionReplace(start, end, edit.Text, false, out at, out length, out text, out caret, structuralEnter: enter) ||
                    at < bodyStart || at + length > Document.GetLineByOffset(end).EndOffset) return plan;
                if (!WritableReplacement(at, length)) return new CommandResult { SelectionStart = start, SelectionLength = end - start };
                plan.Edits[i] = new SourceEdit(at, length, text);
                plan.SelectionStart += caret - (start + edit.Text.Length);
                plan.SortEdits();
                break;
            }
            return plan;
        }
        internal CommandResult PlanTab(int start, int length, bool shift) {
            var kept = new CommandResult { SelectionStart = start, SelectionLength = length };
            if (!ResolveEditThrough(start + length, length > 0 ? CommandBlockScanLimit : KeystrokeBlockScanLimit)) return kept;
            if (length > 0 && PlanProtectedRange(start, start + length, false, false).Refusal != SelectionRefusal.None)
                return kept;
            bool swallowed;
            var planned = MarkdownStructuralInput.Tab(Document, start, length, shift, out swallowed,
                delegate(DocumentLine row) { return DrawnCellCount(row, Info(row), true); },
                delegate(DocumentLine row) { return !blocks.IsKnown(row.LineNumber) || blocks.After(row.LineNumber).TableHeader; });
            if (planned != null) return planned;
            var first = Document.GetLineByOffset(start);
            var area = Editor.TextArea;
            var last = length == 0 ? first : Document.GetLineByOffset(start + length - 1);
            for (var row = first; length > 0 && row != null; row = row.NextLine) {
                LineInfo rowInfo = Info(row);
                if (!rowInfo.StateKnown) return kept;
                StructuralRow kind = ClassifyRow(row, rowInfo);
                if (kind == StructuralRow.Fence || kind == StructuralRow.FrontMatterFence || kind == StructuralRow.BlockBoundary) {
                    var block = BlockAt(Document, row, true, KeystrokeBlockScanLimit);
                    if (!block.StateKnown || block.IsVerbatim && (block.Closure == BlockClosure.Closed || block.Closure == BlockClosure.Unknown)) {
                        NotifyStructureRefusal();
                        return kept;
                    }
                }
                if (row == last) break;
            }
            if (Document.GetLineByOffset(start + length) == first && !shift) {
                if (!WritableReplacement(start, length)) return kept;
                string indent = Editor.Options.GetIndentationString(start - first.Offset + 1);
                var result = new CommandResult { SelectionStart = start + indent.Length };
                result.Add(start, length, indent);
                return BalanceStructuralSelection(result, start, start + length, false);
            }
            var lines = new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>();
            for (var row = first; row != null; row = row.NextLine) {
                lines.Add(new ICSharpCode.AvalonEdit.Editing.SelectionSegment(row.Offset, row.EndOffset));
                if (row == last) break;
            }
            bool zeroWidth;
            var edits = RectangleSelectionHelper.PlanTabEdits(area, lines, shift, out zeroWidth, true);
            if (edits.Count == 0) return kept;
            int newStart = RectangleSelectionHelper.MapTabCorner(edits, start);
            int newEnd = RectangleSelectionHelper.MapTabCorner(edits, start + length);
            var multiline = new CommandResult { SelectionStart = newStart, SelectionLength = newEnd - newStart };
            multiline.Edits.AddRange(edits);
            multiline.SortEdits();
            return multiline;
        }
        void GuardedCommandExecuted(object sender, ExecutedRoutedEventArgs e) {
            if (disposed || e.Handled || Editor.Document != Document) return;
            EditOrigin origin;
            ICommand command = e.Command;
            if (command == EditingCommands.TabForward || command == EditingCommands.TabBackward) {
                if (IsReadOnlySurface) { e.Handled = true; return; }
                if (Options.Busy || Editor.ImeBusy || RectangleSelectionHelper.HasMultipleRows(Editor.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection)) return;
                RectangleSelectionHelper.LinearizeSingleRow(Editor.TextArea);
                int tabStart, tabLength;
                ReadCurrentEditRange(out tabStart, out tabLength);
                CommandResult tab = PlanTab(tabStart, tabLength, command == EditingCommands.TabBackward);
                if (tab == null) return;
                e.Handled = true;
                if (tab.Edits.Count > 0) {
                    if (StructureGate(tab)) { NotifyStructureRefusal(); return; }
                    Editor.EndTypingRun();
                    using (Document.RunUpdate()) {
                        foreach (SourceEdit edit in tab.Edits) Document.Replace(edit.Offset, edit.Length, edit.Text);
                    }
                } else if (tab.SelectionStart == tabStart && tab.SelectionLength == tabLength) return;
                Editor.Select(tab.SelectionStart, tab.SelectionLength);
                SafeBringCaretToView(Editor.TextArea);
                return;
            }
            if (command == EditingCommands.Backspace) origin = EditOrigin.Backspace;
            else if (command == EditingCommands.Delete || command == ApplicationCommands.Delete) origin = EditOrigin.Delete;
            else if (command == EditingCommands.DeletePreviousWord) origin = EditOrigin.WordBackspace;
            else if (command == EditingCommands.DeleteNextWord) origin = EditOrigin.WordDelete;
            else if (command == ApplicationCommands.Cut) origin = EditOrigin.Cut;
            else if (command == ApplicationCommands.Paste) origin = EditOrigin.Paste;
            else return;
            if (IsReadOnlySurface) { e.Handled = true; return; }
            int start, length;
            ReadCurrentEditRange(out start, out length);
            if (TryGuardedReplace(start, length, null, origin) != GuardOutcome.PassThrough) e.Handled = true;
        }
        void GuardedTextEntering(object sender, TextCompositionEventArgs e) {
            if (disposed || e.Handled || e.Text == null || e.Text.Length == 0 || Editor.Document != Document) return;
            if (IsReadOnlySurface) { e.Handled = true; return; }
            if (Editor.TextArea.Selection.IsEmpty) {
                if (!ResolveEditThrough(Editor.CaretOffset)) { e.Handled = true; return; }
                if (Editor.IsImeCommitInput && (e.Text.IndexOf('|') >= 0 || e.Text.EndsWith("\\", StringComparison.Ordinal) ||
                    e.Text.IndexOf('\r') >= 0 || e.Text.IndexOf('\n') >= 0)) {
                    int at = Editor.CaretOffset;
                    if (Info(Document.GetLineByOffset(at)).Table) {
                        int landed;
                        e.Handled = true;
                        Editor.TryInsertCommittedText(at, e.Text, out landed);
                    }
                }
                return;
            }
            int start, length;
            ReadCurrentEditRange(out start, out length);
            if (length <= 0) return;
            if (TryGuardedReplace(start, length, e.Text, EditOrigin.Typing) != GuardOutcome.PassThrough) e.Handled = true;
        }
        void GuardedCaretEntering(object sender, TextCompositionEventArgs e) {
            if (disposed || e.Handled || e.Text == null || e.Text.Length == 0 || Editor.Document != Document) return;
            if (IsReadOnlySurface) { e.Handled = true; return; }
            if (!Editor.TextArea.Selection.IsEmpty) return;
            int offset = Math.Max(0, Math.Min(Editor.CaretOffset, Document.TextLength));
            if (TryGuardedReplace(offset, 0, e.Text, EditOrigin.Typing) != GuardOutcome.PassThrough) e.Handled = true;
        }
        internal GuardOutcome PrepareGuardedPaste(int start, int length) {
            MarkdownTableCommands.BoundarySelectionPlan boundary;
            return PrepareGuardedPaste(start, length, out boundary);
        }
        internal GuardOutcome PrepareGuardedPaste(int start, int length, out MarkdownTableCommands.BoundarySelectionPlan boundary) {
            boundary = null;
            if (disposed || Document == null || Editor.Document != Document || Options.Busy) return GuardOutcome.PassThrough;
            if (IsReadOnlySurface) return GuardOutcome.Refused;
            if (start < 0 || length < 0 || start > Document.TextLength || start + length > Document.TextLength) return GuardOutcome.PassThrough;
            if (!ResolveEditThrough(start + length)) return GuardOutcome.Refused;
            var rectangle = Editor.TextArea.Selection as ICSharpCode.AvalonEdit.Editing.RectangleSelection;
            if (RectangleSelectionHelper.HasMultipleRows(rectangle)) return RefusesRectangleEdit() ? GuardOutcome.Refused : GuardOutcome.PassThrough;
            RectangleSelectionHelper.LinearizeSingleRow(Editor.TextArea);
            if (length > 0) {
                int end = start + length;
                ProtectedRange plan = PlanProtectedRange(start, end, false, true);
                if (plan.Refusal != SelectionRefusal.None) return GuardOutcome.Refused;
                int safeEnd = plan.End;
                if (!plan.WholeTables) boundary = MarkdownTableCommands.PlanBoundarySelection(Document, start, safeEnd - start, EditableTableCellCount);
                if (boundary != null) return boundary.Refused ? GuardOutcome.Refused : GuardOutcome.PassThrough;
                if (safeEnd != end) SetEditSelection(start, safeEnd, Editor.CaretOffset);
            }
            PrepareHiddenPasteSelection();
            return GuardOutcome.PassThrough;
        }
        internal bool PlanGuardedReplace(int start, int length, string inserted, out int editStart, out int editLength, out string editText, out int caret, bool serializedCell = false) {
            editStart = start; editLength = 0; editText = string.Empty; caret = start;
            if (disposed || Document == null || inserted == null) return false;
            if (start < 0 || length < 0 || start > Document.TextLength || start + length > Document.TextLength) return false;
            if (length == 0) return PlanInsertRepair(start, inserted, out editStart, out editLength, out editText, out caret);
            return PlanSelectionReplace(start, start + length, inserted, false, out editStart, out editLength, out editText, out caret, serializedCell);
        }
        bool DeferInlineSelectionForIme(int start, int end) {
            DocumentLine line = Document.GetLineByOffset(start);
            if (end > line.EndOffset) return false;
            LineInfo info = Info(line);
            if (info.Code || info.FenceLine || info.Delimiter || info.SetextUnderline > 0 || info.Styles.Count == 0) return false;
            int from = start - line.Offset, to = end - line.Offset;
            if (info.Table && !InCellEdges(info, from, to)) return false;
            if (MarkdownInlineSpans.PasteSplitSpans(LineSpans(info), from, to).Count == 0) return false;
            Editor.DeferImeSelection();
            return true;
        }
        internal bool ReplaceDeferredImeSelection(ISegment segment, string text, out int placed) {
            placed = segment.Offset;
            if (disposed || Options.Busy || IsReadOnlySurface || Editor.Document != Document) return false;
            GuardOutcome outcome = TryGuardedReplace(segment.Offset, segment.Length, text, EditOrigin.Typing);
            if (outcome == GuardOutcome.Refused) return false;
            if (outcome == GuardOutcome.PassThrough) Editor.TextArea.Selection.ReplaceSelectionWithText(text);
            placed = Editor.CaretOffset;
            return true;
        }
        GuardOutcome ClearSelectionForImeGuarded(int start, int length) {
            if (disposed || Editor.Document != Document || length <= 0) return GuardOutcome.PassThrough;
            if (Options.Busy) return GuardOutcome.Applied;
            Editor.EndTypingRun();
            GuardOutcome outcome = TryGuardedReplace(start, length, string.Empty, EditOrigin.ImeStartComposition);
            if (outcome == GuardOutcome.PassThrough && !Editor.TextArea.Selection.IsEmpty) {
                Editor.TextArea.Selection.ReplaceSelectionWithText(string.Empty);
                SafeBringCaretToView(Editor.TextArea);
                return GuardOutcome.Applied;
            }
            return outcome == GuardOutcome.PassThrough ? GuardOutcome.Applied : outcome;
        }
        GuardOutcome GuardEmptyCellDelete(DocumentLine line, LineInfo info, int from, int to, bool cut = false) {
            if (!info.Table || info.Delimiter) return GuardOutcome.PassThrough;
            CommandResult edit = MarkdownTableCommands.EmptyCellDelete(line.Offset, info.Text, info.Cells, from, to);
            return edit == null ? GuardOutcome.PassThrough : ApplyBoundaryTableSelection(edit, cut);
        }
        GuardOutcome TableCellSelectionPipeGuard(bool cut) {
            if (disposed || Editor.Document != Document || Editor.TextArea.Selection.IsEmpty) return GuardOutcome.PassThrough;
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return GuardOutcome.PassThrough;
            int start = segment.Offset, end = segment.EndOffset;
            DocumentLine line = Document.GetLineByOffset(start);
            if (end > line.EndOffset) return GuardOutcome.PassThrough;
            LineInfo info = Info(line);
            if (info == null || !info.Table || info.Delimiter || info.Code || info.Cells == null || info.Cells.Count == 0) return GuardOutcome.PassThrough;
            if (info.Text == null || info.Text.Length != line.Length) return GuardOutcome.PassThrough;
            int relStart = start - line.Offset, relEnd = end - line.Offset;
            if (relStart < 0 || relEnd <= relStart || relEnd > info.Text.Length) return GuardOutcome.PassThrough;
            int cell = OwningCellAt(info.Cells, relStart);
            if (cell < 0 || cell != OwningCellAt(info.Cells, relEnd)) return GuardOutcome.PassThrough;
            Cell span = info.Cells[cell];
            int innerStart, innerEnd;
            CellBounds(info.Cells, cell, out innerStart, out innerEnd);
            bool closed = innerEnd < info.Text.Length && info.Text[innerEnd] == '|';
            if (closed && relEnd == innerEnd && relEnd > span.End && relStart >= span.End) {
                if (IsOnlySpaceBeforePipeAfterOddBackslash(info.Text, span.End, innerEnd, innerEnd)) {
                    int caret = Math.Max(0, Math.Min(line.Offset + relStart, Document.TextLength));
                    Editor.TextArea.Caret.Offset = caret;
                    Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, caret, caret);
                    RevalidateCaretColumn(Editor.TextArea);
                    SafeBringCaretToView(Editor.TextArea);
                    return GuardOutcome.Applied;
                }
                if (relStart == span.End && innerEnd > span.End + 1) {
                    int bs = 0;
                    for (int q = span.End - 1; q >= innerStart && info.Text[q] == '\\'; q--) bs++;
                    if ((bs & 1) == 1) {
                        relEnd = innerEnd - 1;
                        if (StructureGate(line.Offset + relStart, relEnd - relStart, string.Empty) || (cut && !TryCopyForCut()))
                            return GuardOutcome.Refused;
                        bool guarded = tableCaretGuarded;
                        tableCaretGuarded = true;
                        try {
                            using (Document.RunUpdate()) {
                                Document.Remove(line.Offset + relStart, relEnd - relStart);
                                int caret = Math.Max(0, Math.Min(line.Offset + relStart, Document.TextLength));
                                Editor.TextArea.Caret.Offset = caret;
                                Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, caret, caret);
                            }
                        } finally {
                            tableCaretGuarded = guarded;
                        }
                        RevalidateCaretColumn(Editor.TextArea);
                        SafeBringCaretToView(Editor.TextArea);
                        return GuardOutcome.Applied;
                    }
                }
            }
            return GuardCellPipeDelete(line, info, relStart, relEnd, cut, null);
        }
        GuardOutcome GuardCellPipeDelete(DocumentLine line, LineInfo info, int relStart, int relEnd, bool cut, bool? caretBack) {
            string text = info.Text;
            int caret = 0;
            string insert = MarkdownTableCommands.EnsureCellReplacementPipeParity(text, relStart, relEnd, string.Empty, ref caret);
            if (insert.Length == 0) return GuardEmptyCellDelete(line, info, relStart, relEnd, cut);
            int pipe = relEnd;
            while (text[pipe] == '\\') pipe++;
            int runStart = pipe;
            while (runStart > 0 && text[runStart - 1] == '\\') runStart--;
            bool inCode = MarkdownTableCommands.CellParityChangesCode(text, relEnd);
            Replacement escape;
            bool trimCopy = false;
            if (pipe - runStart == 1 && relEnd == pipe) {
                relEnd--;
                if (relEnd == relStart) return ApplyBoundaryTableSelection(new CommandResult { SelectionStart = line.Offset + relStart }, false);
                trimCopy = cut;
                insert = string.Empty;
            } else if (!inCode && caretBack.HasValue && relEnd == relStart + 1 && text[relStart] == '\\' && pipe - runStart >= 2) {
                relStart = caretBack.Value ? Math.Max(runStart, relStart - 1) : Math.Min(relStart, pipe - 2);
                relEnd = relStart + 2;
                insert = string.Empty;
            } else if (!Raw(line) && relStart > 0 && text[relStart - 1] == '\\' &&
                FindMarker(info, relStart - 1, out escape) && escape.Length == 1) {
                relStart--;
                insert = string.Empty;
            } else if (inCode) return GuardOutcome.Refused;
            if (insert.Length == 0) {
                GuardOutcome empty = GuardEmptyCellDelete(line, info, relStart, relEnd, cut);
                if (empty != GuardOutcome.PassThrough) return empty;
            }
            var plan = new CommandResult { SelectionStart = line.Offset + relStart + insert.Length };
            plan.Add(line.Offset + relStart, relEnd - relStart, insert);
            int originalCaret = Editor.CaretOffset;
            if (trimCopy) SetEditSelection(line.Offset + relStart, line.Offset + relEnd, originalCaret);
            GuardOutcome outcome = ApplyBoundaryTableSelection(plan, cut);
            if (trimCopy && outcome == GuardOutcome.Refused) SetEditSelection(line.Offset + relStart, line.Offset + relEnd + 1, originalCaret);
            if (outcome == GuardOutcome.Applied) SafeBringCaretToView(Editor.TextArea);
            return outcome;
        }
        bool HiddenEscapeForwardDelete(bool word) {
            if (!Options.HideMarkers || Options.ReadOnly || Editor.IsReadOnly || Editor.Document != Document || !Editor.TextArea.Selection.IsEmpty) return false;
            int offset = Editor.CaretOffset;
            if (offset < 0 || offset > Document.TextLength) return false;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            if (info == null || info.Code || info.Delimiter || info.SetextUnderline > 0 || info.HtmlTagLine) return false;
            if (info.Text == null || info.Text.Length != line.Length) return false;
            int relative = offset - line.Offset;
            int step;
            try { step = word ? WordStepOffset(false, line) : WallStepOffset(false, line); }
            catch (Exception) { return false; }
            if (step <= offset || step > line.EndOffset) return false;
            int stopRel = step - line.Offset;
            int cut = -1;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length != 1 || marker.Prefix) continue;
                if (marker.Start <= relative || marker.Start >= stopRel) continue;
                if (info.Text[marker.Start] != '\\') continue;
                if (cut < 0 || marker.Start < cut) cut = marker.Start;
            }
            if (cut <= relative || cut >= stopRel) return false;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Length > 0 && marker.Start < cut && marker.Start + marker.Length > relative) return false;
            }
            string kept = string.Empty;
            if (info.Table) {
                int keptCaret = 0;
                kept = MarkdownTableCommands.EnsureCellReplacementPipeParity(info.Text, relative, cut, kept, ref keptCaret);
                if (kept.Length != 0 && MarkdownTableCommands.CellParityChangesCode(info.Text, cut)) return true;
            }
            if (StructureGate(offset, (line.Offset + cut) - offset, kept)) return true;
            using (Document.RunUpdate()) {
                Document.Replace(offset, (line.Offset + cut) - offset, kept);
                Editor.TextArea.Caret.Offset = offset;
            }
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        static bool LiveTableProtectedSpan(MarkdownInlineSpans.Span span) {
            return (span.Kind==MarkdownInlineSpans.SpanKind.Emphasis || span.Kind==MarkdownInlineSpans.SpanKind.Code) &&
                span.OpenLen>0 && span.CloseLen>0;
        }
        bool LiveTableCellDelete(bool back,bool wordBack,bool wordForward) {
            if (disposed || Options.HideMarkers || Editor.Document != Document || !Editor.TextArea.Selection.IsEmpty) return false;
            int offset=Editor.CaretOffset;
            if (offset<0 || offset>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            if (info==null || info.Code || info.Delimiter || info.SetextUnderline>0 || !info.Table || info.Cells==null || info.Cells.Count==0) return false;
            if (info.Text==null || info.Text.Length!=line.Length) return false;
            bool word=wordBack || wordForward;
            int step;
            try { step=word ? WordStepOffset(wordBack,line) : WallStepOffset(back,line); }
            catch (Exception) { return false; }
            if (step<0 || step==offset) return false;
            int start=Math.Min(offset,step)-line.Offset, end=Math.Max(offset,step)-line.Offset;
            if (start<0 || end<=start || end>info.Text.Length) return false;
            List<MarkdownInlineSpans.Span> spans=LineSpans(info);
            if (!word) {
                foreach (MarkdownInlineSpans.Span span in spans) {
                    if (!LiveTableProtectedSpan(span)) continue;
                    if ((start<span.OpenStart+span.OpenLen && end>span.OpenStart) ||
                        (start<span.CloseStart+span.CloseLen && end>span.CloseStart))
                        return true;
                }
                return false;
            }
            int cellStart=CellMarkerEdge(info,start,true);
            int cellEnd=CellMarkerEdge(info,end,false);
            if (!InCellEdges(info,cellStart,cellEnd)) return false;
            int owning=OwningCellAt(info.Cells,cellStart);
            if (owning>=0 && wordForward) {
                Cell cellSpan=info.Cells[owning];
                int innerStart,innerEnd;
                CellBounds(info.Cells,owning,out innerStart,out innerEnd);
                bool closed=innerEnd<info.Text.Length && info.Text[innerEnd]=='|';
                if (closed && cellEnd>cellSpan.End && cellEnd==innerEnd && innerEnd>cellSpan.End) {
                    char beforePipe=info.Text[innerEnd-1];
                    if (beforePipe==' ' || beforePipe=='\t') cellEnd=Math.Max(cellSpan.End,innerEnd-1);
                }
            }
            if (cellEnd<=cellStart) return true;
            if (spans.Count==0) return false;
            bool touches=false;
            foreach (MarkdownInlineSpans.Span span in spans) {
                if (!LiveTableProtectedSpan(span)) continue;
                if ((cellStart<span.OpenStart+span.OpenLen && cellEnd>span.OpenStart) ||
                    (cellStart<span.CloseStart+span.CloseLen && cellEnd>span.CloseStart)) { touches=true; break; }
            }
            if (!touches) return false;
            int caretRelative;
            string result=MarkdownInlineSpans.Rebalance(spans,info.Text,cellStart,cellEnd,string.Empty,out caretRelative);
            if (result==null || result==info.Text) return true;
            result=NormalizeEditedCell(info,owning,result,ref caretRelative);
            string text=info.Text;
            int head=0, headMax=Math.Min(text.Length,result.Length);
            while (head<headMax && result[head]==text[head]) head++;
            int tail=0, tailMax=Math.Min(text.Length,result.Length)-head;
            while (tail<tailMax && result[result.Length-1-tail]==text[text.Length-1-tail]) tail++;
            int replaceOffset = line.Offset + head;
            int replaceLength = text.Length - tail - head;
            string replaceText = result.Substring(head, result.Length - head - tail);
            if (StructureGate(replaceOffset, replaceLength, replaceText)) return true;
            using (Document.RunUpdate()) {
                Document.Replace(replaceOffset, replaceLength, replaceText);
                Editor.TextArea.Caret.Offset=Math.Max(0,Math.Min(line.Offset+caretRelative,Document.TextLength));
            }
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        CommandResult PlanCaretStructureDelete(int offset, DocumentLine line, LineInfo info, bool back, bool basic) {
            if (info.Table && !info.Delimiter) {
                CommandResult cell = back ? MarkdownTableCommands.BackspaceInCell(Document, offset, info.Cells)
                    : MarkdownTableCommands.DeleteInCell(Document, offset, info.Cells);
                if (cell != null) return cell;
            }
            if (!back) return null;
            int at = offset;
            if (basic && !info.Table && !info.Code && !info.Delimiter && info.SetextUnderline == 0)
                at = line.Offset + LeadRelative(info, offset - line.Offset);
            return MarkdownStructuralInput.Backspace(Document, at, false);
        }
        internal bool StructureGate(int start, int length, string replacement) {
            if (length == 0 && string.IsNullOrEmpty(replacement)) return false;
            return StructureGate(new[] { new SourceEdit(start, length, replacement) });
        }
        internal bool StructureGate(CommandResult plan) { return plan != null && StructureGate(plan.Edits); }
        internal bool DeferStructureGate { get; set; }
        internal bool StructureGate(IList<SourceEdit> edits) {
            return !DeferStructureGate && StructureGate(Document, blocks, edits);
        }
        internal bool PlainLineReplacePreservesStructure(int start, int length, int delta,
            ref DocumentLine checkedLine, ref bool checkedSafe, ref int checkedMinOffset, ref int checkedLength) {
            if (disposed || Document == null || blocks == null || length <= 0 || start <= 0 || start + length > Document.TextLength) return false;
            DocumentLine line = checkedLine != null && start >= checkedLine.Offset && start <= checkedLine.EndOffset
                ? checkedLine : Document.GetLineByOffset(start);
            if (start + length > line.EndOffset) return false;
            if (!Object.ReferenceEquals(line, checkedLine)) {
                checkedLine = line;
                checkedLength = line.Length;
                checkedSafe = IsPlainParagraphBulkReplaceLine(line, out checkedMinOffset);
            }
            if (!checkedSafe || start < checkedMinOffset) return false;
            checkedLength += delta;
            return checkedLength <= ParseLimit;
        }
        bool IsPlainParagraphBulkReplaceLine(DocumentLine line, out int minEditOffset) {
            minEditOffset = int.MaxValue;
            int len = line.Length;
            if (len == 0 || len > ParseLimit || line.LineNumber <= blocks.FrontMatter.EndLine || !ResolveThrough(line.LineNumber)) return false;
            BlockState before = blocks.Before(line.LineNumber), after = blocks.After(line.LineNumber);
            if (before.Fence != '\0' || after.Fence != '\0' || before.Math > 0 || after.Math > 0 ||
                before.HtmlTable > 0 || after.HtmlTable > 0 || after.HtmlTableOne ||
                before.Table || after.Table || before.HtmlDepth > 0 || after.HtmlDepth > 0) return false;
            int offset = line.Offset, lead = 0;
            while (lead < len) {
                char c = Document.GetCharAt(offset + lead);
                if (c != ' ' && c != '\t') break;
                lead++;
            }
            if (lead >= len) return false;
            char first = Document.GetCharAt(offset + lead);
            if (first == '`' || first == '~' || first == '$' || first == '-' || first == '*' || first == '_' ||
                first == '=' || first == '[' || first == '#' || first == '+' || first == '>' || first == '<' ||
                first == '|' || (first >= '0' && first <= '9')) return false;
            for (int i = lead; i < len; i++) {
                char ch = Document.GetCharAt(offset + i);
                if (ch == '<' || ch == '>' || ch == '|') return false;
            }
            minEditOffset = offset + lead + 1;
            return true;
        }
        internal bool CanCoalesceReplaceGroup(DocumentLine first, DocumentLine last, out bool isTableRow) {
            isTableRow = false;
            if (disposed || Document == null || blocks == null || first == null || last == null ||
                first.IsDeleted || last.IsDeleted || first.LineNumber > last.LineNumber || !ResolveThrough(last.LineNumber)) return false;
            int frontEnd = blocks.FrontMatter.EndLine;
            if (first == last) {
                if (first.LineNumber <= frontEnd) return false;
                BlockState before = blocks.Before(first.LineNumber), after = blocks.After(first.LineNumber);
                if (before.Math != 0 || after.Math != 0 || before.HtmlTable != 0 || after.HtmlTable != 0 || after.HtmlTableOne ||
                    before.HtmlDepth != 0 || after.HtmlDepth != 0) return false;
                if (before.Fence == '\0' && after.Fence == '\0' && after.Table) {
                    if (Info(first).Delimiter) return false;
                    isTableRow = true;
                    return true;
                }
            }
            for (DocumentLine line = first; line != null; line = line.NextLine) {
                if (line.LineNumber <= frontEnd) return false;
                BlockState before = blocks.Before(line.LineNumber), after = blocks.After(line.LineNumber);
                if (before.Fence != after.Fence || before.Math != 0 || after.Math != 0 ||
                    before.HtmlTable != 0 || after.HtmlTable != 0 || after.HtmlTableOne ||
                    before.Table || after.Table || before.HtmlDepth != 0 || after.HtmlDepth != 0) return false;
                if (before.Setext && line.Length <= ParseLimit && ReadSetextUnderlineLevel(ShortText(Document, line)) > 0) return false;
                if (line == last) return true;
            }
            return false;
        }
        struct MovePiece {
            internal int Original, Length;
            internal string Inserted;
            internal MovePiece Slice(int start, int length) {
                return Inserted == null ? new MovePiece { Original = Original + start, Length = length }
                    : new MovePiece { Inserted = Inserted.Substring(start, length), Length = length };
            }
        }
        static int SplitMovePiece(List<MovePiece> pieces, int offset) {
            for (int i = 0; i < pieces.Count; i++) {
                if (offset == 0) return i;
                MovePiece piece = pieces[i];
                if (offset < piece.Length) {
                    pieces[i] = piece.Slice(0, offset);
                    pieces.Insert(i + 1, piece.Slice(offset, piece.Length - offset));
                    return i + 1;
                }
                offset -= piece.Length;
            }
            return pieces.Count;
        }
        internal bool StructureGate(ITextSource original, IList<DocumentHistory.Edit> changes) {
            var pieces = new List<MovePiece>();
            if (original.TextLength > 0) pieces.Add(new MovePiece { Length = original.TextLength });
            foreach (var change in changes) {
                int from = SplitMovePiece(pieces, change.At);
                int to = SplitMovePiece(pieces, change.At + change.Removed.Length);
                if (to > from) pieces.RemoveRange(from, to - from);
                if (change.Inserted.Length > 0) pieces.Insert(from, new MovePiece { Inserted = change.Inserted, Length = change.Inserted.Length });
            }
            var edits = new List<SourceEdit>();
            var inserted = new StringBuilder();
            int at = 0;
            foreach (MovePiece piece in pieces) {
                if (piece.Inserted != null) { inserted.Append(piece.Inserted); continue; }
                if (piece.Original > at || inserted.Length > 0) {
                    edits.Add(new SourceEdit(at, piece.Original - at, inserted.ToString()));
                    inserted.Clear();
                }
                at = piece.Original + piece.Length;
            }
            if (at < original.TextLength || inserted.Length > 0) edits.Add(new SourceEdit(at, original.TextLength - at, inserted.ToString()));
            if (edits.Count == 0) return false;
            var baseline = new TextDocument(original);
            using (var cache = new BlockCache(baseline))
                return StructureGate(baseline, cache, edits);
        }
        internal static CommandResult PlanBlockPlacement(TextDocument document, Session session, int start, int length, string payload, string newline,
            bool keepGap, bool literal, bool linewise, bool atBlockEdge = false) {
            if (start < 0 || length < 0 || start > document.TextLength - length) return null;
            if (session != null && session.Document == document) {
                if (!session.ResolveEditThrough(start + length)) return new CommandResult { SelectionStart = start, SelectionLength = length };
                return MarkdownLivePreview.PlanBlockPlacement(document, session.blocks, start, length, payload, newline, keepGap, literal, linewise, atBlockEdge, session);
            }
            using (var cache = new BlockCache(document)) {
                if (!ResolveEditPrefix(document, cache, start + length)) return new CommandResult { SelectionStart = start, SelectionLength = length };
                return MarkdownLivePreview.PlanBlockPlacement(document, cache, start, length, payload, newline, keepGap, literal, linewise, atBlockEdge, null);
            }
        }
        internal static bool PlacementKeepsShape(TextDocument document, Session session, IList<SourceEdit> edits, SourceEdit primary) {
            if (session != null && session.Document == document)
                return MarkdownLivePreview.PlacementKeepsShape(document, session.blocks, edits, primary);
            using (var cache = new BlockCache(document))
                return MarkdownLivePreview.PlacementKeepsShape(document, cache, edits, primary);
        }
        internal static bool StructureGate(TextDocument document, BlockCache cache, IList<SourceEdit> edits) {
            if (edits.Count == 0) return false;
            var ordered = new List<SourceEdit>(edits);
            ordered.Sort(delegate(SourceEdit a, SourceEdit b) { return a.Offset.CompareTo(b.Offset); });
            SourceEdit last = ordered[ordered.Count - 1];
            if (last.Offset < 0 || last.Length < 0 || last.Offset > document.TextLength - last.Length ||
                !ResolveEditPrefix(document, cache, last.Offset + last.Length)) return true;
            return StructureGateRegions(document, cache, ordered);
        }
        static bool ResolveEditPrefix(TextDocument document, BlockCache cache, int end) {
            Session session = AttachedSession(document);
            if (session != null && session.blocks == cache) return session.ResolveEditThrough(end);
            DocumentLine last = document.GetLineByOffset(end);
            return cache.TryEnsure((last.NextLine ?? last).LineNumber, CommandBlockScanLimit);
        }
        struct GateCluster {
            internal int Begin, Limit, End;
            internal DocumentLine First, Last;
            internal bool TouchesLast;
            internal int TouchedLast { get { return Math.Max(First.LineNumber, TouchesLast ? Last.LineNumber : Last.LineNumber - 1); } }
        }
        static bool EditTouchesEndLine(SourceEdit edit, int end, DocumentLine endLine) {
            if (end > endLine.Offset) return true;
            string text = edit.Text;
            if (string.IsNullOrEmpty(text)) return false;
            char tail = text[text.Length - 1];
            return tail != '\n' && tail != '\r';
        }
        static bool StructureGateRegions(TextDocument document, BlockCache cache, List<SourceEdit> ordered) {
            List<GateCluster> clusters = null;
            GateCluster cluster = new GateCluster();
            for (int i = 0; i < ordered.Count; i++) {
                SourceEdit edit = ordered[i];
                if (edit.Offset < cluster.End || edit.Offset > document.TextLength || edit.Length < 0 || edit.Length > document.TextLength - edit.Offset) return true;
                DocumentLine head = document.GetLineByOffset(edit.Offset);
                if (cluster.Last == null || head.LineNumber > cluster.Last.LineNumber + 1) {
                    if (cluster.Last != null) {
                        if (clusters == null) clusters = new List<GateCluster>();
                        clusters.Add(cluster);
                    }
                    cluster.Begin = i;
                    cluster.First = head;
                }
                cluster.End = edit.Offset + edit.Length;
                if (JoinsSurvivingTableRows(document, cache, edit, cluster.End)) return true;
                cluster.Last = document.GetLineByOffset(cluster.End);
                cluster.TouchesLast = EditTouchesEndLine(edit, cluster.End, cluster.Last);
                cluster.Limit = i + 1;
            }
            if (cluster.Last == null) return false;
            int brokenCloser;
            if (clusters == null) return StructureGateRegion(document, cache, ordered, cluster, cluster, 0, out brokenCloser);
            clusters.Add(cluster);
            int lastClusterLine = cluster.TouchedLast;
            for (int c = 0; c < clusters.Count; c++) {
                int r = c;
                while (StructureGateRegion(document, cache, ordered, clusters[c], clusters[r],
                    r + 1 < clusters.Count ? lastClusterLine : 0, out brokenCloser)) {
                    if (brokenCloser == 0) return true;
                    int next = r + 1;
                    while (next < clusters.Count && clusters[next].TouchedLast < brokenCloser) next++;
                    if (next == clusters.Count || clusters[next].First.LineNumber > brokenCloser ||
                        clusters[next].Last.LineNumber - clusters[c].First.LineNumber > CommandBlockScanLimit) return true;
                    r = next;
                }
                c = r;
            }
            return false;
        }
        static bool HasFencePrefix(TextDocument document, DocumentLine line) {
            int limit = Math.Min(line.Length, 3), p = 0;
            while (p < limit && document.GetCharAt(line.Offset + p) == ' ') p++;
            if (p >= line.Length) return false;
            char c = document.GetCharAt(line.Offset + p);
            return c == '`' || c == '~';
        }
        static bool StructureGateRegion(TextDocument document, BlockCache cache, List<SourceEdit> ordered, GateCluster start, GateCluster finish,
            int lastClusterLine, out int brokenCloser) {
            DocumentLine first = start.First, last = finish.Last;
            bool singleLine = first == last && ordered[finish.Limit - 1].Offset + ordered[finish.Limit - 1].Length <= first.EndOffset;
            long delta = 0;
            if (singleLine) {
                for (int i = start.Begin; i < finish.Limit; i++) {
                    string t = ordered[i].Text;
                    if (t != null && (t.IndexOf('\r') >= 0 || t.IndexOf('\n') >= 0)) { singleLine = false; break; }
                    delta += (t == null ? 0 : t.Length) - ordered[i].Length;
                }
            }
            if (singleLine && first.Length > HtmlTableModel.SourceLimit && (long)first.Length + delta > HtmlTableModel.SourceLimit &&
                ordered[start.Begin].Offset >= first.Offset + HtmlTableModel.SourceLimit &&
                cache.Before(first.LineNumber).HtmlDepth == 0 && cache.After(first.LineNumber).HtmlDepth == 0 &&
                !HasFencePrefix(document, first)) {
                brokenCloser = 0;
                return false;
            }
            var text = new StringBuilder();
            int at = first.Offset;
            for (int i = start.Begin; i < finish.Limit; i++) {
                SourceEdit edit = ordered[i];
                if (edit.Offset > at) text.Append(document.GetText(at, edit.Offset - at));
                if (edit.Text != null) text.Append(edit.Text);
                at = edit.Offset + edit.Length;
            }
            if (at < last.EndOffset) text.Append(document.GetText(at, last.EndOffset - at));
            string[] rows = singleLine ? new[] { text.ToString() } : System.Text.RegularExpressions.Regex.Split(text.ToString(), "\\r\\n|\\r|\\n");
            bool keepsLast = finish.End == last.Offset && rows[rows.Length - 1].Length == last.Length;
            int nextLine = keepsLast ? last.LineNumber : last.LineNumber + 1;
            int closureLimit = lastClusterLine == 0 ? KeystrokeBlockScanLimit : Math.Min(CommandBlockScanLimit, lastClusterLine - nextLine + 1);
            return PlannedBlockStructureChanges(document, cache, first, last, rows, keepsLast, finish.TouchedLast, closureLimit, out brokenCloser);
        }
        static bool JoinsSurvivingTableRows(TextDocument document, BlockCache cache, SourceEdit edit, int end) {
            if (edit.Length == 0) return false;
            DocumentLine first = document.GetLineByOffset(edit.Offset);
            if (edit.Offset <= first.Offset || edit.Offset > first.EndOffset || end < first.EndOffset + first.DelimiterLength) return false;
            DocumentLine last = document.GetLineByOffset(end);
            if (first == last || end >= last.EndOffset || (edit.Text != null && edit.Text.IndexOfAny(new[] { '\r', '\n' }) >= 0)) return false;
            BlockState head = cache.After(first.LineNumber), tail = cache.After(last.LineNumber);
            return head.Table || tail.Table;
        }
        GuardOutcome GuardedPassThrough(int start, int length, string text) {
            return StructureGate(start, length, text) ? GuardOutcome.Refused : GuardOutcome.PassThrough;
        }
        GuardOutcome GuardedSelectionPassThrough(string text) {
            int start, length;
            ReadCurrentEditRange(out start, out length);
            return GuardedPassThrough(start, length, text);
        }
        bool PassThroughDeleteChangesStructure(DocumentLine row, int offset, bool back, bool word) {
            int step;
            try { step = word ? WordStepOffset(back, row) : WallStepOffset(back, row); }
            catch (Exception) { return false; }
            if (step < 0 || step == offset) return false;
            int start = Math.Min(offset, step);
            int length = Math.Abs(step - offset);
            return StructureGate(start, length, string.Empty);
        }
        GuardOutcome GuardLineJoinDelete(DocumentLine line, LineInfo info, DocumentLine neighbor, bool back, bool word) {
            if (!back) {
                DetailsSection fold = DetailsCovering(neighbor);
                if (fold != null) {
                    ExpandDetails(fold);
                    return GuardOutcome.Applied;
                }
            }
            LineInfo other = Info(neighbor);
            DocumentLine upper = back ? neighbor : line;
            bool basic = Options.HideMarkers;
            if (basic) {
                if (info.Table || info.Delimiter || BlocksLineJoin(ClassifyRow(line, info)) || BlocksLineJoin(ClassifyRow(neighbor, other)))
                    return GuardOutcome.Refused;
            }
            int edge = back ? line.Offset : line.EndOffset;
            if (!info.Table && !info.Delimiter) {
                if (basic) {
                    GuardOutcome fence = TryHiddenFenceDelete(line, info, neighbor, back, edge);
                    if (fence != GuardOutcome.PassThrough) return fence;
                }
                CommandResult table = back ? MarkdownTableCommands.BackspaceBeforeTable(Document, edge)
                    : MarkdownTableCommands.DeleteBeforeTable(Document, edge);
                if (table != null) {
                    Editor.Select(table.SelectionStart, table.SelectionLength);
                    return GuardOutcome.Applied;
                }
            }
            CommandResult ordered = !info.Table && !info.Delimiter
                ? MarkdownStructuralInput.JoinOrdered(Document, edge, back, basic)
                : null;
            if (ordered != null) {
                if (ordered.Edits.Count == 0) return GuardOutcome.Refused;
                return ApplyDeleteResult(ordered);
            }
            int delStart = upper.EndOffset;
            int delLength = upper.DelimiterLength;
            if (!basic && word) {
                int step = -1;
                try { step = WordStepOffset(back, line); }
                catch (Exception) { step = -1; }
                if (step >= 0 && step != edge) {
                    delStart = Math.Min(edge, step);
                    delLength = Math.Abs(step - edge);
                }
                return GuardedPassThrough(delStart, delLength, string.Empty);
            }
            return RemoveRangeKeepingCaret(delStart, delLength, delStart);
        }
        GuardOutcome GuardWholeLineCut(int offset) {
            if (Editor.Options == null || !Editor.Options.CutCopyWholeLine || Document.TextLength <= 0) return GuardOutcome.PassThrough;
            DocumentLine line = Document.GetLineByOffset(offset);
            if (line.TotalLength <= 0) return GuardOutcome.PassThrough;
            LineInfo info = Info(line);
            StructuralRow structure = ClassifyRow(line, info);
            if (structure == StructuralRow.Fence || structure == StructuralRow.FrontMatterFence ||
                structure == StructuralRow.Opaque || structure == StructuralRow.HiddenContent || structure == StructuralRow.BlockBoundary) return GuardOutcome.Refused;
            int length = line.TotalLength;
            if (Options.HideMarkers && info.Before.Fence != '\0' && line.PreviousLine != null && line.NextLine != null &&
                FenceRow(Info(line.PreviousLine)) == StructuralRow.Fence && !EditableFence(line.PreviousLine) &&
                FenceRow(Info(line.NextLine)) == StructuralRow.Fence) {
                length = line.Length;
                if (length == 0) return GuardOutcome.Refused;
            }
            if (StructureGate(line.Offset, length, string.Empty) || !TryCopyForCut()) return GuardOutcome.Refused;
            return RemoveRangeKeepingCaret(line.Offset, length, line.Offset, true);
        }
        GuardOutcome TryHiddenFenceDelete(DocumentLine line, LineInfo info, DocumentLine neighbor, bool back, int offset) {
            LineInfo other = neighbor == null ? null : Info(neighbor);
            bool nearFence = other != null && other.FenceLine && !EditableFence(neighbor);
            if (back && nearFence && RangeHasVisible(line.Offset, line.EndOffset)) {
                GuardOutcome previous = ApplyHiddenFenceDelete(neighbor, offset);
                if (previous != GuardOutcome.PassThrough) return previous;
                nearFence = false;
            }
            if (FenceRow(info) == StructuralRow.Fence && !EditableFence(line)) return ApplyHiddenFenceDelete(line, offset);
            if (!nearFence) return GuardOutcome.PassThrough;
            if (back && other.Before.Fence != '\0') {
                int start = line.DelimiterLength > 0 ? line.Offset : neighbor.EndOffset;
                int length = line.DelimiterLength > 0 ? line.TotalLength : line.EndOffset - neighbor.EndOffset;
                return RemoveRangeKeepingCaret(start, length, start);
            }
            if (!back && other.Before.Fence == '\0' && line.Length == 0) {
                return RemoveRangeKeepingCaret(line.Offset, line.TotalLength, line.Offset);
            }
            return ApplyHiddenFenceDelete(neighbor, offset);
        }
        GuardOutcome ApplyHiddenFenceDelete(DocumentLine fence, int originalCaret) {
            CommandResult plan = MarkdownCommands.DeleteFenceBlockAtLine(Document, fence, originalCaret);
            if (plan == null || plan.Edits.Count == 0) return GuardOutcome.PassThrough;
            return ApplyDeleteResult(plan);
        }
        void FenceSelectionQueryRange(int start, int end, out int queryStart, out int queryEnd) {
            queryStart = start;
            queryEnd = end;
            if (!Options.HideMarkers || start < 0 || end <= start || end > Document.TextLength) return;
            DocumentLine firstLine = Document.GetLineByOffset(start);
            DocumentLine endLine = Document.GetLineByOffset(end);
            if (Object.ReferenceEquals(firstLine, endLine)) return;
            if (end == endLine.Offset && endLine.Length > 0) {
                LineInfo endInfo = Info(endLine);
                if (endInfo.FenceLine && !EditableFence(endLine)) {
                    bool emptyBlockBetweenFences = start == firstLine.Offset && endInfo.Before.Fence != '\0' &&
                        firstLine.PreviousLine != null && Info(firstLine.PreviousLine).FenceLine &&
                        Info(firstLine.PreviousLine).Before.Fence == '\0';
                    if (endInfo.Before.Fence != '\0' && (ProtectedSelectionEnd(start, end, true) != end || emptyBlockBetweenFences)) queryEnd = end + 1;
                }
            }
            if (start == firstLine.EndOffset && firstLine.Length > 0) {
                LineInfo firstInfo = Info(firstLine);
                if (firstInfo.FenceLine && !EditableFence(firstLine)) {
                    bool emptyBlockAfterOpener = firstInfo.Before.Fence == '\0' &&
                        endLine.NextLine != null && Info(endLine.NextLine).FenceLine &&
                        Info(endLine.NextLine).Before.Fence != '\0';
                    if (RangeHasVisible(end, endLine.EndOffset) || emptyBlockAfterOpener) queryStart = start - 1;
                }
            }
        }
        bool RangeHasVisible(int start, int end) {
            if (start < 0 || end > Document.TextLength || end <= start) return false;
            for (int i = start; i < end; i++) {
                char c = Document.GetCharAt(i);
                if (c != ' ' && c != '\t') return true;
            }
            return false;
        }
        GuardOutcome RemoveRangeKeepingCaret(int start, int length, int caret, bool validated = false) {
            if (length <= 0 || start < 0 || start + length > Document.TextLength ||
                (!validated && StructureGate(start, length, string.Empty))) return GuardOutcome.Refused;
            Editor.EndTypingRun();
            Document.BeginUpdate();
            try {
                Document.Remove(start, length);
            } finally {
                Document.EndUpdate();
            }
            int clamped = Math.Max(0, Math.Min(caret, Document.TextLength));
            Editor.TextArea.Caret.Offset = clamped;
            if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty)
                Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, clamped, clamped);
            RevalidateCaretColumn(Editor.TextArea);
            SafeBringCaretToView(Editor.TextArea);
            return GuardOutcome.Applied;
        }
        static bool FenceOtherVisible(string text) {
            if (text==null) return false;
            for (int i=0;i<text.Length;i++) if (text[i]!=' ' && text[i]!='\t') return true;
            return false;
        }
        GuardOutcome TablePipeDelete(bool back,bool word) {
            if (Editor.Document != Document) return GuardOutcome.PassThrough;
            int offset=Editor.CaretOffset;
            if (offset<0 || offset>Document.TextLength) return GuardOutcome.PassThrough;
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            if (info.Code) return GuardOutcome.PassThrough;
            string text=info.Text;
            if (text==null || text.Length!=line.Length) return GuardOutcome.PassThrough;
            int relative=offset-line.Offset;
            int probe=relative;
            if (Options.HideMarkers && info.Replacements.Count>0) {
                List<MarkdownInlineSpans.Span> spans=LineSpans(info);
                if (back) {
                    for (int i=info.Replacements.Count-1;i>=0;i--) {
                        Replacement m=info.Replacements[i];
                        if (m.Kind!=ReplacementKind.Hidden || m.Length<=0 || m.Prefix) continue;
                        if (m.Start+m.Length==probe && (PairedMarker(spans,m) || CodePad(info,m))) probe=m.Start;
                    }
                } else {
                    for (int i=0;i<info.Replacements.Count;i++) {
                        Replacement m=info.Replacements[i];
                        if (m.Kind!=ReplacementKind.Hidden || m.Length<=0 || m.Prefix) continue;
                        if (m.Start==probe && (PairedMarker(spans,m) || CodePad(info,m))) probe=m.Start+m.Length;
                    }
                }
            }
            int unit=EscapedPipeUnit(text,probe,back,info.Table && !info.Delimiter);
            if (unit>=0) {
                GuardOutcome empty=GuardEmptyCellDelete(line,info,unit,unit+2);
                if (empty!=GuardOutcome.PassThrough) return empty;
                if (StructureGate(line.Offset+unit,2,string.Empty)) return GuardOutcome.Refused;
                Document.BeginUpdate();
                try {
                    Document.Remove(line.Offset+unit,2);
                    Editor.TextArea.Caret.Offset=line.Offset+unit;
                } finally { Document.EndUpdate(); }
                return GuardOutcome.Applied;
            }
            if (!info.Table || info.Delimiter) return GuardOutcome.PassThrough;
            int next=TextUtilities.GetNextCaretPosition(Document,offset,back ? LogicalDirection.Backward : LogicalDirection.Forward,CaretPositioningMode.Normal);
            if (!word && next>=0 && Math.Abs(next-offset)==1) {
                int pipe=Math.Min(offset,next)-line.Offset;
                if (pipe>=0 && pipe<text.Length && text[pipe]=='|') {
                    var pipes=new List<int>();
                    TablePipes(text,pipes);
                    if (pipes.Contains(pipe)) return GuardOutcome.Applied;
                }
            }
            if (text!=null && text.Length==line.Length && info.Cells!=null && info.Cells.Count>0) {
                int stepOffset=line.Offset+(word ? relative : probe);
                int stepEnd;
                if (word) {
                    try { stepEnd=WordStepOffset(back,line); }
                    catch (Exception) { return GuardOutcome.PassThrough; }
                    if (stepEnd<line.Offset || stepEnd>line.EndOffset || stepEnd==stepOffset) return GuardOutcome.PassThrough;
                } else {
                    if ((back && probe==0) || (!back && probe==text.Length)) return GuardOutcome.PassThrough;
                    stepEnd=TextUtilities.GetNextCaretPosition(Document,stepOffset,back ? LogicalDirection.Backward : LogicalDirection.Forward,CaretPositioningMode.Normal);
                    if (stepEnd<0) return GuardOutcome.PassThrough;
                }
                int delStart=Math.Min(stepOffset,stepEnd)-line.Offset;
                int delEnd=Math.Max(stepOffset,stepEnd)-line.Offset;
                if (delStart>=0 && delEnd>delStart && delEnd<=text.Length && InCellEdges(info,delStart,delEnd))
                    return GuardCellPipeDelete(line,info,delStart,delEnd,false,back);
            }
            return GuardOutcome.PassThrough;
        }
        bool TableCellWall(bool back,bool word) {
            if (Editor.Document != Document) return false;
            int offset=Editor.CaretOffset;
            if (offset<0 || offset>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            if (info.Code || info.Delimiter || info.SetextUnderline>0 || !info.Table || info.Cells==null || info.Cells.Count==0) return false;
            int cell=WallCellAt(info.Cells,offset-line.Offset);
            if (cell<0) {
                if (back) return false;
                cell=0;
            }
            Cell span=info.Cells[cell];
            int innerStart,innerEnd;
            CellBounds(info.Cells,cell,out innerStart,out innerEnd);
            if (span.Start==span.End) {
                if (back && !Editor.ImeComposing) {
                    int target=-1;
                    if (offset-line.Offset>innerEnd) target=line.Offset+CellEdge(span,false);
                    else if (cell>0) target=line.Offset+CellEdge(info.Cells[cell-1],false);
                    if (target>=0) {
                        Editor.TextArea.Caret.Offset=target;
                        RevalidateCaretColumn(Editor.TextArea);
                        SafeBringCaretToView(Editor.TextArea);
                    }
                }
                return true;
            }
            if (!back && offset>=line.Offset+span.End) return true;
            int endOffset;
            try { endOffset=word ? WordStepOffset(back,line) : WallStepOffset(back,line); }
            catch (Exception) { return false; }
            if (endOffset<0) return false;
            int start=Math.Min(offset,endOffset),finish=Math.Max(offset,endOffset);
            if (finish<=start) return false;
            if (back && !word && offset-line.Offset<=span.Start && offset-line.Offset>innerStart+1 &&
                WhitespaceOnly(line.Offset+innerStart,offset)) {
                if (StructureGate(offset-1,1,string.Empty)) return true;
                Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,offset-1,offset);
                Editor.TextArea.Selection.ReplaceSelectionWithText("");
                SafeBringCaretToView(Editor.TextArea);
                return true;
            }
            bool closed=innerEnd<info.Text.Length && info.Text[innerEnd]=='|';
            int tailLimit=closed && innerEnd>span.End ? line.Offset+innerEnd-1 : line.Offset+innerEnd;
            if (start>=line.Offset+span.Start &&
                !(back && !word && start<line.Offset+span.End && finish>line.Offset+span.End) &&
                (finish<=line.Offset+span.End ||
                (finish<=(start<line.Offset+span.End && word ? line.Offset+innerEnd : tailLimit) && WhitespaceOnly(line.Offset+span.End,finish))))
                return false;
            if (start>=line.Offset+span.End && finish<=tailLimit && WhitespaceOnly(start,finish)) return false;
            if (back && !word && offset-1>=line.Offset+span.End && offset<=line.Offset+innerEnd && WhitespaceOnly(line.Offset+span.End,offset)) {
                if (IsOnlySpaceBeforePipeAfterOddBackslash(info.Text,span.End,offset-line.Offset,innerEnd)) return true;
                if (Options.HideMarkers && closed && offset==line.Offset+innerEnd && offset-1==line.Offset+span.End) return true;
                if (StructureGate(offset-1,1,string.Empty)) return true;
                Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,offset-1,offset);
                Editor.TextArea.Selection.ReplaceSelectionWithText("");
                SafeBringCaretToView(Editor.TextArea);
                return true;
            }
            if (back && !word && Options.HideMarkers && start<line.Offset+span.Start && LeadingHiddenRun(info,span,offset-line.Offset)) {
                Editor.TextArea.Caret.Offset=cell>0 ? line.Offset+CellEdge(info.Cells[cell-1],false) : line.Offset+span.Start;
                RevalidateCaretColumn(Editor.TextArea);
            }
            return true;
        }
        bool WhitespaceOnly(int start,int finish) {
            if (start<0 || finish>Document.TextLength) return false;
            for (int i=start;i<finish;i++) { char c=Document.GetCharAt(i); if (c!=' ' && c!='\t') return false; }
            return true;
        }
        int WallStepOffset(bool back,DocumentLine line) {
            var caret=Editor.TextArea.Caret;
            ICSharpCode.AvalonEdit.TextViewPosition position=caret.Position;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            bool virtualSpace=back && Editor.Options!=null && Editor.Options.EnableVirtualSpace;
            CaretPositioningMode mode=back ? CaretPositioningMode.EveryCodepoint : CaretPositioningMode.Normal;
            int pos=visual.GetNextCaretPosition(position.VisualColumn,back ? LogicalDirection.Backward : LogicalDirection.Forward,mode,virtualSpace);
            if (pos>=0) return Document.GetOffset(visual.GetTextViewPosition(pos).Location);
            if (back) {
                DocumentLine previous=visual.FirstDocumentLine.PreviousLine;
                if (previous==null) return 0;
                VisualLine previousLine=View.GetOrConstructVisualLine(previous);
                pos=previousLine.GetNextCaretPosition(previousLine.VisualLength+1,LogicalDirection.Backward,mode,virtualSpace);
                if (pos<0) return -1;
                return Document.GetOffset(previousLine.GetTextViewPosition(pos).Location);
            }
            DocumentLine next=visual.LastDocumentLine.NextLine;
            if (next==null) return Document.TextLength;
            VisualLine nextLine=View.GetOrConstructVisualLine(next);
            pos=nextLine.GetNextCaretPosition(-1,LogicalDirection.Forward,mode,virtualSpace);
            if (pos<0) return -1;
            return Document.GetOffset(nextLine.GetTextViewPosition(pos).Location);
        }
        int WordStepOffset(bool back,DocumentLine line) {
            bool clipped;
            return WordStepOffset(back,line,false,out clipped);
        }
        int WordStepOffset(bool back,DocumentLine line,bool stayOnLine,out bool clipped) {
            clipped=false;
            var caret=Editor.TextArea.Caret;
            ICSharpCode.AvalonEdit.TextViewPosition position=caret.Position;
            VisualLine visual=View.GetOrConstructVisualLine(line);
            bool virtualSpace=back && Editor.Options!=null && Editor.Options.EnableVirtualSpace;
            CaretPositioningMode mode=CaretPositioningMode.WordStart;
            int pos=visual.GetNextCaretPosition(position.VisualColumn,back ? LogicalDirection.Backward : LogicalDirection.Forward,mode,virtualSpace);
            if (pos>=0) {
                int step=Document.GetOffset(visual.GetTextViewPosition(pos).Location);
                if (!stayOnLine || (step>=line.Offset && step<=line.EndOffset)) return step;
            }
            if (stayOnLine) {
                clipped=true;
                return back ? line.Offset : line.EndOffset;
            }
            if (back) {
                DocumentLine previous=visual.FirstDocumentLine.PreviousLine;
                if (previous==null) return 0;
                VisualLine previousLine=View.GetOrConstructVisualLine(previous);
                pos=previousLine.GetNextCaretPosition(previousLine.VisualLength+1,LogicalDirection.Backward,mode,virtualSpace);
                if (pos<0) return -1;
                return Document.GetOffset(previousLine.GetTextViewPosition(pos).Location);
            }
            DocumentLine next=visual.LastDocumentLine.NextLine;
            if (next==null) return Document.TextLength;
            VisualLine nextLine=View.GetOrConstructVisualLine(next);
            pos=nextLine.GetNextCaretPosition(-1,LogicalDirection.Forward,mode,virtualSpace);
            if (pos<0) return -1;
            return Document.GetOffset(nextLine.GetTextViewPosition(pos).Location);
        }
        static int LeadingHiddenEnd(LineInfo info,Cell cell) {
            int at=cell.Start;
            while (at<cell.End) {
                int next=-1;
                foreach (Replacement marker in info.Replacements) {
                    if (marker.Length<=0) continue;
                    if (marker.Kind!=ReplacementKind.Hidden && marker.Kind!=ReplacementKind.Spacer) continue;
                    if (at<marker.Start || at>=marker.Start+marker.Length) continue;
                    next=marker.Start+marker.Length;
                    break;
                }
                if (next<=at) break;
                at=next;
            }
            return at;
        }
        static bool LeadingHiddenRun(LineInfo info,Cell cell,int relative) {
            if (relative<=cell.Start) return true;
            int at=cell.Start;
            while (at<relative) {
                int next=-1;
                foreach (Replacement marker in info.Replacements) {
                    if (marker.Length<=0) continue;
                    if (marker.Kind!=ReplacementKind.Hidden && marker.Kind!=ReplacementKind.Spacer && marker.Kind!=ReplacementKind.Glyph) continue;
                    if (at<marker.Start || at>=marker.Start+marker.Length) continue;
                    next=marker.Start+marker.Length;
                    break;
                }
                if (next<0) return false;
                at=next;
            }
            return true;
        }
        static int WallCellAt(List<Cell> cells,int relative) {
            int cell=OwningCellAt(cells,relative);
            if (cell>=0 || cells==null || cells.Count==0) return cell;
            int innerStart,innerEnd;
            CellBounds(cells,cells.Count-1,out innerStart,out innerEnd);
            return relative>innerEnd ? cells.Count-1 : -1;
        }
        static int EscapedPipeUnit(string text,int relative,bool back,bool inTable) {
            if (text==null || relative<0 || relative>text.Length) return -1;
            int unit=-1;
            if (relative>=1 && relative<text.Length && text[relative-1]=='\\' && text[relative]=='|') unit=relative-1;
            else if (back) {
                if (relative>=2 && text[relative-1]=='|' && text[relative-2]=='\\') unit=relative-2;
            } else {
                if (relative+1<text.Length && text[relative]=='\\' && text[relative+1]=='|') unit=relative;
            }
            if (unit<0) return -1;
            if (!inTable && IsInCodeSpan(text,unit+1)) return -1;
            int count=0;
            for (int p=unit;p>=0 && text[p]=='\\';p--) count++;
            return (count&1)==1 ? unit : -1;
        }
        static int HiddenDeletePoint(LineInfo info, int relative, bool back, ref List<MarkdownInlineSpans.Span> spans, out bool adjacent, out bool hasMarkers) {
            adjacent=hasMarkers=false;
            if (info.Code || info.Delimiter || info.SetextUnderline>0 || EmptyPairAt(info,relative)) return relative;
            int point=relative;
            for (int i=0;i<info.Replacements.Count;i++) {
                Replacement marker=info.Replacements[back ? info.Replacements.Count-1-i : i];
                if (marker.Kind!=ReplacementKind.Hidden || marker.Length<=0 || marker.Prefix) continue;
                int end=marker.Start+marker.Length;
                if (!info.Table && (marker.Start>point || end<point) && (marker.Start>relative || end<relative)) continue;
                if (spans==null) spans=LineSpans(info);
                if (!PairedMarker(spans,marker) && !CodePad(info,marker)) continue;
                hasMarkers=true;
                if (relative>=marker.Start && relative<=end) adjacent=true;
                if (back ? marker.Start<point && end>=point : marker.Start<=point && end>point)
                    point=back ? marker.Start : end;
            }
            return point;
        }
        bool HiddenTextDelete(bool back, DocumentLine line, LineInfo info, int relative, int point, List<MarkdownInlineSpans.Span> spans, bool adjacent, bool hasMarkers) {
            if (info.Code || info.Delimiter || info.SetextUnderline>0 || EmptyPairAt(info,relative)) return false;
            if (spans==null) spans=LineSpans(info);
            bool cellText=false;
            if (!adjacent) {
                if (PlainUnderscoreDelete(back,line,info,spans,relative)) return true;
                if (!info.Table || !hasMarkers || !InCellRange(info,relative,relative)) return false;
                cellText=true;
            }
            if (point==(back ? 0 : line.Length)) return true;
            int at=line.Offset+point;
            int next=TextUtilities.GetNextCaretPosition(Document,at,back ? LogicalDirection.Backward : LogicalDirection.Forward,CaretPositioningMode.Normal);
            if (next<line.Offset || next>line.EndOffset) return true;
            int start=Math.Min(at,next),end=Math.Max(at,next);
            foreach (Replacement marker in info.Replacements) {
                if (marker.Length<=0) continue;
                if (start>=line.Offset+marker.Start+marker.Length || end<=line.Offset+marker.Start) continue;
                return info.Table && !cellText;
            }
            if (HiddenWhitespaceDelete(start,end,back,line,info)) return true;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,start,end);
            WidenEmptyPair();
            ISegment delSegment=Editor.TextArea.Selection.SurroundingSegment;
            if (delSegment!=null && delSegment.Length>0) {
                if (GuardEmptyCellDelete(line,info,delSegment.Offset-line.Offset,delSegment.EndOffset-line.Offset)!=GuardOutcome.PassThrough) return true;
                if (DeleteWithUnderscoreRepairs(spans,info,line,delSegment.Offset,delSegment.EndOffset,relative)) return true;
                if (StructureGate(delSegment.Offset,delSegment.Length,string.Empty)) {
                    Editor.Select(line.Offset+relative,0);
                    return true;
                }
            }
            Editor.TextArea.Selection.ReplaceSelectionWithText("");
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        bool PlainUnderscoreDelete(bool back,DocumentLine line,LineInfo info,List<MarkdownInlineSpans.Span> spans,int relative) {
            if (!Options.HideMarkers || spans==null || spans.Count==0 || info.Text==null || info.Text.Length!=line.Length || info.Text.IndexOf('_')<0) return false;
            if (!Editor.TextArea.Selection.IsEmpty) return false;
            if (back ? relative<=0 : relative>=line.Length) return false;
            int at=line.Offset+relative;
            int next=TextUtilities.GetNextCaretPosition(Document,at,back ? LogicalDirection.Backward : LogicalDirection.Forward,CaretPositioningMode.Normal);
            if (next<0) return false;
            int start=Math.Min(at,next),end=Math.Max(at,next);
            if (start<line.Offset || end>line.EndOffset || end<=start) return false;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Length<=0) continue;
                if (start<line.Offset+marker.Start+marker.Length && end>line.Offset+marker.Start) return false;
            }
            return DeleteWithUnderscoreRepairs(spans,info,line,start,end,relative);
        }
        bool DeleteWithUnderscoreRepairs(List<MarkdownInlineSpans.Span> spans,LineInfo info,DocumentLine line,int start,int end,int relative) {
            if (info.Text==null || info.Text.Length!=line.Length || start<line.Offset || end>line.EndOffset) return false;
            int from=start-line.Offset,to=end-line.Offset,caret;
            var fixes=MarkdownInlineSpans.UnderscoreRepairs(spans,info.Text,from,to,string.Empty);
            if (fixes.Count==0) return false;
            string planned=MarkdownInlineSpans.ReplaceWithRepairs(info.Text,from,to,string.Empty,fixes,out caret);
            if (StructureGate(line.Offset,line.Length,planned)) {
                Editor.Select(line.Offset+relative,0);
                return true;
            }
            SourceEdit edit=MarkdownInlineSpans.PlanMinimalRepair(info.Text,info.Text,line.Length,planned,caret).Edits[0];
            int origin=line.Offset;
            using (Document.RunUpdate()) {
                Document.Replace(origin+edit.Offset,edit.Length,edit.Text);
                Editor.Select(origin+caret,0);
            }
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        static List<MarkdownInlineSpans.Span> LineSpans(LineInfo info) {
            return MarkdownInlineSpans.Build(info,info==null ? null : info.Text);
        }
        static bool PairedMarker(List<MarkdownInlineSpans.Span> spans,Replacement marker) {
            bool opener;
            MarkdownInlineSpans.Span? own=MarkdownInlineSpans.SpanOf(spans,marker,out opener);
            return own.HasValue && own.Value.Kind!=MarkdownInlineSpans.SpanKind.Atomic;
        }
        static bool InCellRange(LineInfo info,int start,int end) {
            if (info==null || info.Cells==null) return false;
            foreach (Cell cell in info.Cells)
                if (start>cell.Start && end<cell.End) return true;
            return false;
        }
        static bool InCellEdges(LineInfo info,int start,int end) {
            if (info==null || info.Cells==null) return false;
            int first=OwningCellAt(info.Cells,start);
            return first>=0 && first==OwningCellAt(info.Cells,end);
        }
        static bool RunPairSpan(MarkdownInlineSpans.Span span) {
            return span.Kind!=MarkdownInlineSpans.SpanKind.Atomic && span.OpenLen>0 && span.CloseLen>0;
        }
        static int CloseRunEnd(List<MarkdownInlineSpans.Span> spans,int at) {
            for (bool more=true;more;) {
                more=false;
                foreach (MarkdownInlineSpans.Span span in spans) {
                    if (!RunPairSpan(span) || span.CloseStart!=at) continue;
                    at=span.CloseStart+span.CloseLen;more=true;
                    break;
                }
            }
            return at;
        }
        static int OpenRunStart(List<MarkdownInlineSpans.Span> spans,int at) {
            for (bool more=true;more;) {
                more=false;
                foreach (MarkdownInlineSpans.Span span in spans) {
                    if (!RunPairSpan(span) || span.OpenStart+span.OpenLen!=at) continue;
                    at=span.OpenStart;more=true;
                    break;
                }
            }
            return at;
        }
        static bool NestedPairEdge(List<MarkdownInlineSpans.Span> spans,int at,bool closer) {
            foreach (MarkdownInlineSpans.Span span in spans)
                if (RunPairSpan(span) && (closer ? span.CloseStart+span.CloseLen==at : span.OpenStart==at)) return true;
            return false;
        }
        bool WordDeleteKeepsPair(bool back) {
            if (!Editor.TextArea.Selection.IsEmpty) return false;
            int offset=Editor.CaretOffset;
            if (offset<0||offset>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            if (info==null || info.Code || info.Delimiter || info.Text==null || info.Text.Length!=line.Length) return false;
            string text=info.Text;
            int step;
            try { step=WordStepOffset(back,line); }
            catch (Exception) { return false; }
            if (step<0 || step==offset) return false;
            int start=Math.Min(offset,step)-line.Offset, end=Math.Max(offset,step)-line.Offset;
            if (start<0 || end>line.Length) return false;
            if (back && WordDeleteBeforeClosers(line,info,start,end)) return true;
            List<MarkdownInlineSpans.Span> pairSpans=LineSpans(info);
            if (back) {
                int far=CloseRunEnd(pairSpans,end);
                if (far!=end && WordDeleteBeforeClosers(line,info,start,far)) return true;
            }
            foreach (MarkdownInlineSpans.Span span in pairSpans) {
                if (span.Kind!=MarkdownInlineSpans.SpanKind.Emphasis) continue;
                if (span.OpenStart<0 || span.CloseStart<0 || span.OpenLen<=0 || span.CloseLen<=0) continue;
                int inner=span.OpenStart+span.OpenLen, close=span.CloseStart;
                if (NestedPairEdge(pairSpans,back ? close : inner,back)) continue;
                if (back) {
                    int outer=CloseRunEnd(pairSpans,close);
                    int to=end==outer || end==close+span.CloseLen ? close : end;
                    if (to!=close || start<=inner || start>=close) continue;
                    int ws=0;
                    while (start-ws-1>=inner && (text[start-ws-1]==' ' || text[start-ws-1]=='\t')) ws++;
                    if (ws==0 || start-ws<=inner) continue;
                    string closer=text.Substring(close,outer-close), blanks=text.Substring(start-ws,ws);
                    if (StructureGate(line.Offset+start-ws,outer-(start-ws),closer+blanks)) return true;
                    Document.Replace(line.Offset+start-ws,outer-(start-ws),closer+blanks);
                    Editor.TextArea.Caret.Offset=line.Offset+start-ws+closer.Length;
                } else {
                    int lead=OpenRunStart(pairSpans,span.OpenStart);
                    int from=start==span.OpenStart || start==lead ? inner : start;
                    if (from!=inner || end>=close || end<=inner) continue;
                    int ws=0;
                    while (end+ws<close && (text[end+ws]==' ' || text[end+ws]=='\t')) ws++;
                    if (ws==0 || end+ws>=close) continue;
                    string opener=text.Substring(lead,inner-lead), blanks=text.Substring(end,ws);
                    if (StructureGate(line.Offset+lead,end+ws-lead,blanks+opener)) return true;
                    Document.Replace(line.Offset+lead,end+ws-lead,blanks+opener);
                    Editor.TextArea.Caret.Offset=line.Offset+lead+blanks.Length;
                }
                SafeBringCaretToView(Editor.TextArea);
                return true;
            }
            return false;
        }
        bool WordDeleteBeforeClosers(DocumentLine line,LineInfo info,int start,int end) {
            if (end<=start) return false;
            string text=info.Text;
            List<MarkdownInlineSpans.Span> spans=LineSpans(info);
            MarkdownInlineSpans.Span innermost=default(MarkdownInlineSpans.Span);
            int chainStart=end, count=0;
            for (bool more=true;more;) {
                more=false;
                foreach (MarkdownInlineSpans.Span span in spans) {
                    if (span.Kind==MarkdownInlineSpans.SpanKind.Atomic || span.CloseLen<=0 || span.OpenLen<=0) continue;
                    if (span.CloseStart+span.CloseLen!=chainStart || span.CloseStart<start) continue;
                    chainStart=span.CloseStart;innermost=span;count++;more=true;
                    break;
                }
            }
            if (count==0) return false;
            int ws=start;
            if (start<chainStart) {
                if (count<2) return false;
                bool letter=false;
                for (int p=start;p<chainStart;p++) {
                    foreach (MarkdownInlineSpans.Span span in spans) {
                        if (span.Kind==MarkdownInlineSpans.SpanKind.Atomic || span.CloseLen<=0) continue;
                        if ((p>=span.OpenStart && p<span.OpenStart+span.OpenLen) || (p>=span.CloseStart && p<span.CloseStart+span.CloseLen)) return false;
                    }
                    if (char.IsLetterOrDigit(text[p])) letter=true;
                }
                if (!letter) return false;
            } else {
                while (ws>0 && (text[ws-1]==' ' || text[ws-1]=='\t')) ws--;
                int wordEnd=ws;
                while (ws>0 && char.IsLetterOrDigit(text[ws-1])) ws--;
                if (ws>=wordEnd) return false;
            }
            int inner=innermost.OpenStart+innermost.OpenLen;
            if (ws<=inner) return false;
            bool content=false;
            for (int p=inner;p<ws && !content;p++) if (char.IsLetterOrDigit(text[p])) content=true;
            if (!content) return false;
            int caretRelative;
            string result=MarkdownInlineSpans.Rebalance(spans,text,ws,end,string.Empty,out caretRelative);
            if (result==null || result==text) return false;
            int head=0, headMax=Math.Min(text.Length,result.Length);
            while (head<headMax && result[head]==text[head]) head++;
            int tailMax=headMax-head, tail=0;
            while (tail<tailMax && result[result.Length-1-tail]==text[text.Length-1-tail]) tail++;
            int replaceOffset = line.Offset + head;
            int replaceLength = text.Length - tail - head;
            string replaceText = result.Substring(head, result.Length - head - tail);
            if (StructureGate(replaceOffset, replaceLength, replaceText)) return true;
            using (Document.RunUpdate()) {
                Document.Replace(replaceOffset, replaceLength, replaceText);
                Editor.TextArea.Caret.Offset=Math.Max(0,Math.Min(line.Offset+caretRelative,Document.TextLength));
            }
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        bool LiveWordEmptyPairDelete(bool back) {
            if (!Editor.TextArea.Selection.IsEmpty) return false;
            int offset=Editor.CaretOffset;
            if (offset<0||offset>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            LineInfo info=Info(line);
            if (info==null || info.Code || info.Delimiter || info.Text==null || info.Text.Length!=line.Length) return false;
            int step;
            try { step=WordStepOffset(back,line); }
            catch (Exception) { return false; }
            if (step<0 || step==offset) return false;
            int start=Math.Min(offset,step)-line.Offset, end=Math.Max(offset,step)-line.Offset;
            if (start<0 || end>line.Length) return false;
            foreach (MarkdownInlineSpans.Span span in LineSpans(info)) {
                if (span.Kind!=MarkdownInlineSpans.SpanKind.Emphasis && span.Kind!=MarkdownInlineSpans.SpanKind.Code) continue;
                if (span.OpenStart<0 || span.CloseStart<0 || span.OpenLen<=0 || span.CloseLen<=0) continue;
                int inner=span.OpenStart+span.OpenLen, outer=span.CloseStart+span.CloseLen;
                if ((start!=inner && start!=span.OpenStart) || (end!=span.CloseStart && end!=outer)) continue;
                int from=span.OpenStart, to=outer;
                for (int pass=0;pass<8;pass++) {
                    int wideFrom,wideTo;
                    if (!EmptiedSpansRange(info,from,to,out wideFrom,out wideTo) || (wideFrom==from && wideTo==to)) break;
                    from=wideFrom;to=wideTo;
                }
                if (GuardEmptyCellDelete(line,info,from,to)!=GuardOutcome.PassThrough) return true;
                if (StructureGate(line.Offset+from,to-from,string.Empty)) return true;
                Document.Remove(line.Offset+from,to-from);
                Editor.TextArea.Caret.Offset=line.Offset+from;
                SafeBringCaretToView(Editor.TextArea);
                return true;
            }
            return false;
        }
        bool WordMarkerDelete(DocumentLine line, LineInfo info, int offset, int step, out bool refused) {
            refused = false;
            if (info.Code || info.Delimiter || info.SetextUnderline>0 || info.HtmlTagLine) return false;
            if (step<line.Offset || step>line.EndOffset || step==offset) return false;
            int start=Math.Min(offset,step), end=Math.Max(offset,step);
            start=Math.Min(start,WidenStart(start));
            if (info.Table && !info.Code && start>line.Offset && Document.GetCharAt(start-1)=='\\') {
                int relStart=start-line.Offset;
                foreach (Replacement run in info.Replacements) {
                    if (run.Kind==ReplacementKind.Hidden && run.Length==1 && !run.Prefix && run.Start==relStart-1) {
                        start--;
                        break;
                    }
                }
            }
            end=Math.Max(end,WidenEnd(end));
            if (start<0) start=0;
            if (end>Document.TextLength) end=Document.TextLength;
            if (end<=start) return false;
            Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,start,end);
            WidenEmptyPair();
            if (SelectionHasDrawnText()) {
                ISegment rebalSeg=Editor.TextArea.Selection.SurroundingSegment;
                int editStart, editLength, caret;
                string editText;
                if (rebalSeg!=null && rebalSeg.Length>0 &&
                    PlanSelectionReplace(rebalSeg.Offset,rebalSeg.EndOffset,string.Empty,false,out editStart,out editLength,out editText,out caret)) {
                    if (StructureGate(editStart,editLength,editText)) {
                        Editor.Select(offset,0);
                        refused = true;
                        return true;
                    }
                    if (RebalanceSelection(string.Empty,false,false)) return true;
                }
            }
            ISegment kept=Editor.TextArea.Selection.SurroundingSegment;
            int from,to;
            if (kept!=null && kept.Length>0 && WidenMarkerPairs(kept.Offset,kept.EndOffset,info.Table,out from,out to)) {
                Editor.TextArea.Selection=ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea,Math.Max(0,from),Math.Min(Document.TextLength,to));
                WidenEmptyPair();
            }
            ISegment finalSeg=Editor.TextArea.Selection.SurroundingSegment;
            if (finalSeg!=null && finalSeg.Length>0 && GuardEmptyCellDelete(line,info,finalSeg.Offset-line.Offset,finalSeg.EndOffset-line.Offset)!=GuardOutcome.PassThrough) return true;
            if (finalSeg!=null && finalSeg.Length>0 && StructureGate(finalSeg.Offset,finalSeg.Length,string.Empty)) {
                Editor.Select(offset,0);
                refused = true;
                return true;
            }
            Editor.TextArea.Selection.ReplaceSelectionWithText("");
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        bool SelectionHasDrawnText() {
            ISegment segment=Editor.TextArea.Selection.SurroundingSegment;
            if (segment==null || segment.Length<=0) return false;
            DocumentLine line=Document.GetLineByOffset(segment.Offset);
            if (segment.EndOffset>line.EndOffset) return true;
            LineInfo info=Info(line);
            int from=segment.Offset-line.Offset, to=segment.EndOffset-line.Offset;
            for (int p=from;p<to;p++) {
                bool hidden=false;
                foreach (Replacement run in info.Replacements) {
                    if (run.Kind!=ReplacementKind.Hidden || run.Length<=0) continue;
                    if (p>=run.Start && p<run.Start+run.Length) { hidden=true;break; }
                }
                if (!hidden) return true;
            }
            return false;
        }
        bool HiddenWhitespaceDelete(int start,int end,bool back,DocumentLine line,LineInfo info) {
            string text=info.Text;
            int relStart=start-line.Offset,relEnd=end-line.Offset;
            if (relStart<0||relEnd>text.Length||relStart>=relEnd) return false;
            if (back) {
                int runStart,runEnd;
                if (!HiddenCloseRun(info,relEnd,out runStart,out runEnd)||runStart!=relEnd) return false;
                Replacement closer=MarkerStarting(info,relEnd);
                if (!IsEmphasisFlankingMarker(info,closer)) return false;
                int opener=PartnerMarker(info,closer,false);
                if (opener<0) return false;
                int chunkEnd=ClosePairEnd(info,relEnd,runEnd);
                if (chunkEnd<=relEnd) return false;
                int contentStart=info.Replacements[opener].Start+info.Replacements[opener].Length;
                int spacesStart=relStart;
                while (spacesStart>contentStart&&IsInlineFlankingWhitespace(text[spacesStart-1])) spacesStart--;
                if (spacesStart==relStart||spacesStart<=contentStart) return false;
                string run=text.Substring(relEnd,chunkEnd-relEnd),spaces=text.Substring(spacesStart,relStart-spacesStart);
                int at=line.Offset+spacesStart;
                if (StructureGate(at,chunkEnd-spacesStart,run+spaces)) return true;
                Document.BeginUpdate();
                try { Document.Replace(at,chunkEnd-spacesStart,run+spaces); }
                finally { Document.EndUpdate(); }
                Editor.TextArea.Caret.Offset=Math.Min(Document.TextLength,at+run.Length+spaces.Length);
                SafeBringCaretToView(Editor.TextArea);
                return true;
            }
            int openStart,openEnd;
            if (!HiddenOpenRun(info,relStart,out openStart,out openEnd)||openEnd!=relStart) return false;
            Replacement openMarker=MarkerEnding(info,relStart);
            if (!IsEmphasisFlankingMarker(info,openMarker)) return false;
            int closeIndex=PartnerMarker(info,openMarker,true);
            if (closeIndex<0) return false;
            int chunkStart=OpenPairStart(info,openStart,relStart);
            if (chunkStart>=relStart) return false;
            int contentEnd=info.Replacements[closeIndex].Start;
            int spacesEnd=relEnd;
            while (spacesEnd<contentEnd&&IsInlineFlankingWhitespace(text[spacesEnd])) spacesEnd++;
            if (spacesEnd==relEnd||spacesEnd>=contentEnd) return false;
            string markers=text.Substring(chunkStart,relStart-chunkStart),leading=text.Substring(relEnd,spacesEnd-relEnd);
            int begin=line.Offset+chunkStart;
            if (StructureGate(begin,spacesEnd-chunkStart,leading+markers)) return true;
            Document.BeginUpdate();
            try { Document.Replace(begin,spacesEnd-chunkStart,leading+markers); }
            finally { Document.EndUpdate(); }
            Editor.TextArea.Caret.Offset=Math.Min(Document.TextLength,begin+leading.Length+markers.Length);
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        void WidenEmptyPair() {
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return;
            DocumentLine line = Document.GetLineByOffset(segment.Offset);
            if (segment.EndOffset > line.EndOffset) return;
            LineInfo info = Info(line);
            if (info.Code || info.Delimiter || info.SetextUnderline > 0) return;
            for (int pass = 0; pass < 8; pass++) if (!WidenOneEmptyPair(info, line)) break;
            WidenEmptiedSpans(info, line);
            if (!info.Table) WidenOnlyVisibleText(info, line);
        }
        void WidenEmptiedSpans(LineInfo info, DocumentLine line) {
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0 || segment.EndOffset > line.EndOffset) return;
            int start = segment.Offset - line.Offset, end = segment.EndOffset - line.Offset;
            if (info.Table && !InCellEdges(info, start, end)) return;
            int from, to;
            if (!EmptiedSpansRange(info, start, end, out from, out to)) return;
            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, line.Offset + from, line.Offset + to);
            Editor.TextArea.Caret.Offset = line.Offset + from;
        }
        static bool EmptiedSpansRange(LineInfo info, int start, int end, out int from, out int to) {
            from = start; to = end;
            string text = info.Text;
            if (text == null || start < 0 || end <= start || end > text.Length) return false;
            List<MarkdownInlineSpans.Span> spans = LineSpans(info);
            if (spans.Count == 0) return false;
            bool[] hidden = new bool[text.Length];
            foreach (Replacement run in info.Replacements) {
                if (run.Kind != ReplacementKind.Hidden || run.Length <= 0) continue;
                int last = Math.Min(text.Length, run.Start + run.Length);
                for (int p = Math.Max(0, run.Start); p < last; p++) hidden[p] = true;
            }
            int[] visible = new int[text.Length + 1];
            for (int p = 0; p < text.Length; p++)
                visible[p + 1] = visible[p] + (hidden[p] || IsInlineFlankingWhitespace(text[p]) ? 0 : 1);
            bool found = false;
            foreach (MarkdownInlineSpans.Span span in spans) {
                if (span.Kind == MarkdownInlineSpans.SpanKind.Atomic || span.CloseLen <= 0) continue;
                int contentStart = span.OpenStart + span.OpenLen;
                if (start < contentStart || end > span.CloseStart || span.CloseStart > text.Length) continue;
                int left = visible[start] - visible[contentStart];
                int right = visible[span.CloseStart] - visible[end];
                if (left > 0 || right > 0) continue;
                from = Math.Min(from, span.OpenStart);
                to = Math.Max(to, span.CloseStart + span.CloseLen);
                found = true;
            }
            return found;
        }
        bool WidenOneEmptyPair(LineInfo info, DocumentLine line) {
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return false;
            int from, to;
            if (!EmptyPairAround(info, line, segment.Offset, segment.EndOffset, out from, out to)) return false;
            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, from, to);
            Editor.TextArea.Caret.Offset = from;
            return true;
        }
        bool EmptyPairAround(LineInfo info, DocumentLine line, int start, int end, out int from, out int to) {
            from = start; to = end;
            if (end > line.EndOffset) return false;
            int innerStart = start - line.Offset, innerEnd = end - line.Offset;
            if (innerEnd <= innerStart) return false;
            if (info.Table) {
                bool inCell=false;
                if (info.Cells!=null) foreach (Cell cell in info.Cells)
                    if (innerStart>=cell.Start && innerEnd<=cell.End) { inCell=true;break; }
                if (!inCell) return false;
            }
            bool styled = false;
            foreach (StyledPart part in info.Styles) {
                if (part.Start != innerStart || part.Length != innerEnd - innerStart) continue;
                styled = true;
                break;
            }
            if (!styled) return false;
            Replacement? open = null, close = null;
            foreach (Replacement candidate in info.Replacements) {
                if (candidate.Kind != ReplacementKind.Hidden || candidate.Length <= 0) continue;
                if (candidate.Start + candidate.Length == innerStart) open = candidate;
                if (candidate.Start == innerEnd) close = candidate;
            }
            if (!open.HasValue || !close.HasValue) return false;
            bool pair = open.Value.Length <= 4 && open.Value.Length == close.Value.Length;
            if (!pair) {
                pair = TagPair(info.Text, open.Value, close.Value);
            }
            if (!pair) return false;
            from = line.Offset + open.Value.Start;
            to = line.Offset + close.Value.Start + close.Value.Length;
            if (from >= start || to <= end) return false;
            return true;
        }
        void WidenOnlyVisibleText(LineInfo info, DocumentLine line) {
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return;
            int from, to;
            if (!OnlyVisibleTextRange(info, line, segment.Offset, segment.EndOffset, out from, out to)) return;
            Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, from, to);
            Editor.TextArea.Caret.Offset = from;
        }
        bool OnlyVisibleTextRange(LineInfo info, DocumentLine line, int start, int end, out int from, out int to) {
            from = start; to = end;
            if (end > line.EndOffset) return false;
            if (Options.HideMarkers && info.HtmlTagLine && Raw(line)) return false;
            int innerStart = start - line.Offset, innerEnd = end - line.Offset;
            if (innerEnd <= innerStart) return false;
            for (int p = 0; p < info.Text.Length; p++) {
                if (p >= innerStart && p < innerEnd) continue;
                if (InsideReplacement(info, p)) continue;
                return false;
            }
            int wideStart = innerStart, wideEnd = innerEnd;
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length <= 0 || replacement.Kind != ReplacementKind.Hidden || replacement.Prefix) continue;
                if (replacement.Start < wideStart) wideStart = replacement.Start;
                if (replacement.Start + replacement.Length > wideEnd) wideEnd = replacement.Start + replacement.Length;
            }
            if (wideStart == innerStart && wideEnd == innerEnd) return false;
            from = line.Offset + wideStart; to = line.Offset + wideEnd;
            return true;
        }
        static bool InsideReplacement(LineInfo info, int relative) {
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length <= 0 || replacement.Kind != ReplacementKind.Hidden && !replacement.Prefix) continue;
                if (relative >= replacement.Start && relative < replacement.Start + replacement.Length) return true;
            }
            return false;
        }
        static bool TagPair(string text, Replacement open, Replacement close) {
            if (open.Start < 0 || open.Start + 1 >= text.Length || text[open.Start] != '<') return false;
            if (open.Start + 1 < text.Length && text[open.Start + 1] == '/') return false;
            if (close.Start < 0 || close.Start + 2 >= text.Length) return false;
            if (text[close.Start] != '<' || text[close.Start + 1] != '/') return false;
            int name = open.Start + 1;
            int nameEnd = name;
            while (nameEnd < text.Length && (char.IsLetterOrDigit(text[nameEnd]) || text[nameEnd] == '-')) nameEnd++;
            int length = nameEnd - name;
            if (length <= 0) return false;
            if (close.Start + 2 + length >= text.Length) return false;
            return String.Compare(text, name, text, close.Start + 2, length, StringComparison.OrdinalIgnoreCase) == 0;
        }
        void HiddenCloseTypingEntering(object sender, TextCompositionEventArgs e) {
            if (disposed || e.Handled || Options.Busy || !CloseSpaceAllowed()) return;
            if (e.Text == null || e.Text.Length == 0) return;
            if (e.Text == "\r" || e.Text == "\n" || e.Text == "\r\n") return;
            if (!Editor.TextArea.Selection.IsEmpty) return;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            int offset = Editor.TextArea.Caret.Offset;
            if (offset < 0 || offset > Document.TextLength) return;
            int wordCaret = closeWordCaret;
            closeWordCaret = -1;
            bool blank = SpaceOnly(e.Text);
            if (closeSpacePending && offset == closeSpaceCaret) return;
            closeSpaceArmEnded = null;
            bool continuingWord = wordCaret >= 0 && offset == wordCaret &&
                Object.ReferenceEquals(Document, closeWordDocument) &&
                Object.ReferenceEquals(Document.Version, closeWordVersion);
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            int relative = offset - line.Offset;
            closeSpaceArm = false;
            int start, end, activeCount, splitPoint;
            string reopen, reclose;
            List<MarkdownInlineSpans.Span> layout;
            if (ClosingRunEditPlan(info, offset, relative, out start, out end, out activeCount, out splitPoint, out reopen, out reclose, out layout)) {
                if (!blank) {
                    if (activeCount == 0) {
                        int landed;
                        if (InsertAfterEndedRun(offset, e.Text, out landed)) {
                            Editor.TextArea.Caret.Offset = landed;
                            Editor.EndTypingRun();
                            SafeBringCaretToView(Editor.TextArea);
                            e.Handled = true;
                        }
                        return;
                    }
                    if (!Options.HideMarkers && (relative <= start || InsideCloserMarker(info, relative))) return;
                    if (activeCount > 0) {
                        int insertAt = line.Offset + splitPoint;
                        string text = e.Text;
                        if (info.Table && !info.Delimiter && MarkdownTableCommands.NeedsCellInsertGuard(Document, insertAt, 0, text)) {
                            text = MarkdownTableCommands.CellInsertText(Document, insertAt, 0, text, info.Cells);
                        }
                        using (Document.RunUpdate()) {
                            int placed = ApplyPartialCloseInsert(info, line, start, end, splitPoint, reopen, text, reclose, layout);
                            Editor.TextArea.Caret.Offset = placed;
                        }
                        Editor.EndTypingRun();
                        SafeBringCaretToView(Editor.TextArea);
                        e.Handled = true;
                        return;
                    }
                    Editor.TextArea.Caret.Offset = line.Offset + TypingInsideTarget(info, start, end, relative, !Options.HideMarkers);
                    return;
                }
                int target = ClosePairEnd(info, start, end);
                int closedAt = ClosedRunTypingEnd(info, start, end);
                if (activeCount < 0 && target < end && IncludesMixedSpaceClosers(info, start, end)) target = closedAt = end;
                bool plainAfterClosed = !continuingWord && closedAt >= 0 && relative >= closedAt;
                if (activeCount >= 0) {
                    target = end;
                    plainAfterClosed = activeCount == 0;
                } else if (plainAfterClosed) target = relative;
                if (target > start && !plainAfterClosed && !Options.ReadOnly && !Editor.IsReadOnly) {
                    if (activeCount > 0) closeSpaceArmEnded = closeEndMarkers.ToArray();
                    closeSpaceArm = true;
                    closeSpaceArmStart = line.Offset + start;
                    closeSpaceArmEnd = line.Offset + target;
                    closeSpaceArmMarkers = info.Text.Substring(start, target - start);
                }
                Editor.TextArea.Caret.Offset = line.Offset + target;
                return;
            }
            if (!blank && Options.HideMarkers && !Raw(line)) {
                int spot = LiteralRunCloserSpot(info, relative, e.Text);
                if (spot >= 0) { Editor.TextArea.Caret.Offset = line.Offset + spot; return; }
            }
            if (blank) {
                Replacement opener = HiddenOpenerMarkerAt(info, relative);
                if (opener.Length > 0) { Editor.TextArea.Caret.Offset = line.Offset + opener.Start; return; }
                int literalStart = LiteralMarkerRunStart(info, relative);
                if (literalStart >= 0) { Editor.TextArea.Caret.Offset = line.Offset + literalStart; return; }
            }
            if (blank && !Raw(line) && HiddenOpenRun(info, relative, out start, out end))
                Editor.TextArea.Caret.Offset = line.Offset + OpenPairStart(info, start, end);
        }
        void HiddenCloseSpaceEntered(object sender, TextCompositionEventArgs e) {
            if (!closeSpaceArm) return;
            closeSpaceArm = false;
            if (disposed || !CloseSpaceAllowed() || Options.Busy) return;
            if (e.Handled || e.Text == null || e.Text.Length == 0 || !SpaceOnly(e.Text)) return;
            int start = closeSpaceArmStart, end = closeSpaceArmEnd;
            int caret = Editor.TextArea.Caret.Offset;
            if (start < 0 || end < start || end > Document.TextLength || caret != end + e.Text.Length) return;
            if (Document.GetText(start, end - start) != closeSpaceArmMarkers) return;
            if (Document.GetText(end, e.Text.Length) != e.Text) return;
            closeSpacePending = true;
            closeSpaceStart = start; closeSpaceEnd = end; closeSpaceCaret = caret;
            closeSpaceMarkers = closeSpaceArmMarkers; closeSpaceSpaces = e.Text;
            closeSpaceArmMarkers = null;
            if (closeSpaceArmEnded != null) {
                closeEndMarkers.Clear();
                closeEndMarkers.AddRange(closeSpaceArmEnded);
                closeEndCaret = caret;
                closeEndDocument = Document;
                closeEndVersion = Document.Version;
                closeSpaceArmEnded = null;
            }
            Editor.NotifyToolsChanged();
        }
        void HiddenCloseSpaceEntering(object sender, TextCompositionEventArgs e) {
            if (!closeSpacePending) return;
            if (disposed || !CloseSpaceAllowed() || Options.Busy) { closeSpacePending = false; return; }
            if (e.Handled) { closeSpacePending = false; return; }
            if (e.Text == null || e.Text.Length == 0) return;
            if (!Editor.TextArea.Selection.IsEmpty) { closeSpacePending = false; return; }
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) { closeSpacePending = false; return; }
            if (Editor.TextArea.Caret.Offset != closeSpaceCaret) { closeSpacePending = false; return; }
            int at = Editor.TextArea.Caret.Offset;
            if (SpaceOnly(e.Text)) return;
            if (!CloseSpaceCommitReady(at, e.Text)) { closeSpacePending = false; return; }
            if (HasArmedTypingStyle != null && HasArmedTypingStyle()) return;
            string text = e.Text;
            if (MarkdownTableCommands.NeedsCellInsertGuard(Document, at, 0, text)) {
                DocumentLine line = Document.GetLineByOffset(at);
                LineInfo info = Info(line);
                if (info != null && info.Table && !info.Delimiter) {
                    text = MarkdownTableCommands.CellInsertText(Document, at, 0, text, info.Cells);
                }
            }
            int placed;
            using (Document.RunUpdate()) {
                if (!CommitCloseSpace(at, string.Empty, text, string.Empty, out placed)) return;
                Editor.TextArea.Caret.Offset = placed;
            }
            Editor.EndTypingRun();
            SafeBringCaretToView(Editor.TextArea);
            e.Handled = true;
        }
        bool CloseSpaceAllowed() {
            return !Options.ReadOnly && !Editor.IsReadOnly;
        }
        bool CloseSpaceCommitReady(int at, string text) {
            if (disposed || !CloseSpaceAllowed() || Options.Busy || Editor.IsReadOnly || Editor.Document != Document ||
                at != closeSpaceCaret || String.IsNullOrEmpty(text) || text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0) return false;
            return PendingCloseSpaceIntact();
        }
        bool PendingCloseSpaceIntact() {
            if (closeSpaceStart < 0 || closeSpaceEnd < closeSpaceStart || closeSpaceCaret < closeSpaceEnd ||
                closeSpaceCaret > Document.TextLength) return false;
            return Document.GetText(closeSpaceStart, closeSpaceEnd - closeSpaceStart) == closeSpaceMarkers &&
                Document.GetText(closeSpaceEnd, closeSpaceCaret - closeSpaceEnd) == closeSpaceSpaces;
        }
        bool EndedCloseStateValid(int offset) {
            if (closeEndCaret < 0 || offset != closeEndCaret || closeEndMarkers.Count == 0) return false;
            if (disposed || Editor.Document != Document || !Object.ReferenceEquals(Document, closeEndDocument) ||
                !Object.ReferenceEquals(Document.Version, closeEndVersion)) {
                ClearStyleEnded();
                return false;
            }
            if (!Editor.TextArea.Selection.IsEmpty || Editor.TextArea.Caret.Offset != closeEndCaret) return false;
            return true;
        }
        void ClearStyleEnded() {
            closeEndCaret = -1;
            closeEndMarkers.Clear();
            closeEndDocument = null;
            closeEndVersion = null;
        }
        static bool UnderlineClosingMarker(string marker) {
            return String.Equals(marker, "</ins>", StringComparison.OrdinalIgnoreCase) || String.Equals(marker, "</u>", StringComparison.OrdinalIgnoreCase);
        }
        static bool SameEndedMarker(string first, string second) {
            return MarkdownInlineSpans.CanonicalEmphasisMarker(first) == MarkdownInlineSpans.CanonicalEmphasisMarker(second)
                || UnderlineClosingMarker(first) && UnderlineClosingMarker(second);
        }
        static bool SpanMatchesEndedMarker(MarkdownInlineSpans.Span span, string ended) {
            if (String.IsNullOrEmpty(ended)) return false;
            if (SameEndedMarker(span.CloseText, ended)) return true;
            if (span.Kind == MarkdownInlineSpans.SpanKind.Tag) {
                if (String.Equals(span.CloseText, ended, StringComparison.OrdinalIgnoreCase)) return true;
                bool size = String.Equals(ended, "font-size", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ended, "size", StringComparison.OrdinalIgnoreCase);
                bool color = String.Equals(ended, "color", StringComparison.OrdinalIgnoreCase);
                if ((size || color) && !String.IsNullOrEmpty(span.OpenText)) {
                    InlineHtml.Tag tag = InlineHtml.Read(span.OpenText, 0);
                    return tag != null && (color && tag.Name == "font" ||
                        InlineHtml.HasStyleProperty(InlineHtml.Attribute(span.OpenText, tag, "style"), size ? "font-size" : "color"));
                }
            }
            return false;
        }
        internal static bool IncludesMixedSpaceClosers(LineInfo info, int start, int end) {
            var closers = ClosingRunSpans(info, start, end);
            return closers.Exists(p => p.Kind == MarkdownInlineSpans.SpanKind.Emphasis) &&
                closers.Exists(p => UnderlineClosingMarker(p.CloseText) ||
                    SpanMatchesEndedMarker(p, "color") || SpanMatchesEndedMarker(p, "font-size") ||
                    SpanMatchesEndedMarker(p, "</sup>") || SpanMatchesEndedMarker(p, "</sub>"));
        }
        static List<MarkdownInlineSpans.Span> ClosingRunSpans(LineInfo info, int start, int end) {
            var closers = new List<MarkdownInlineSpans.Span>();
            foreach (MarkdownInlineSpans.Span span in LineSpans(info)) {
                if (span.Kind == MarkdownInlineSpans.SpanKind.Atomic || span.CloseLen <= 0) continue;
                if (span.CloseStart < start || span.CloseStart + span.CloseLen > end) continue;
                closers.Add(span);
            }
            closers.Sort(delegate(MarkdownInlineSpans.Span a, MarkdownInlineSpans.Span b) {
                return a.CloseStart.CompareTo(b.CloseStart);
            });
            return closers;
        }
        bool AllClosingRunEnded(LineInfo info, int offset, int start, int end) {
            if (!EndedCloseStateValid(offset)) return false;
            List<MarkdownInlineSpans.Span> closers = ClosingRunSpans(info, start, end);
            if (closers.Count == 0) return true;
            for (int i = 0; i < closers.Count; i++) {
                bool ended = false;
                for (int m = 0; m < closeEndMarkers.Count; m++) {
                    if (SpanMatchesEndedMarker(closers[i], closeEndMarkers[m])) { ended = true; break; }
                }
                if (!ended) return false;
            }
            return true;
        }
        bool ClosingRunEditPlan(LineInfo info, int offset, int relative, out int start, out int end, out int activeCount, out int splitPoint, out string reopen, out string reclose, out List<MarkdownInlineSpans.Span> layout) {
            activeCount = -1;
            splitPoint = -1;
            reopen = string.Empty;
            reclose = string.Empty;
            layout = null;
            if (!HiddenCloseRun(info, relative, out start, out end)) return false;
            if (!EndedCloseStateValid(offset)) return true;
            List<MarkdownInlineSpans.Span> closers = ClosingRunSpans(info, start, end);
            layout = closers;
            if (closers.Count == 0) { activeCount = 0; return true; }
            bool[] ended = new bool[closers.Count];
            activeCount = 0;
            for (int i = 0; i < closers.Count; i++) {
                bool isEnded = false;
                for (int m = 0; m < closeEndMarkers.Count; m++) {
                    if (SpanMatchesEndedMarker(closers[i], closeEndMarkers[m])) { isEnded = true; break; }
                }
                if (!isEnded && !Options.HideMarkers && relative == end && closers[i].Kind == MarkdownInlineSpans.SpanKind.Code)
                    isEnded = true;
                ended[i] = isEnded;
                if (!isEnded) activeCount++;
            }
            if (activeCount == 0) return true;
            for (int i = 0; i + 1 < closers.Count; i++) {
                MarkdownInlineSpans.Span first = closers[i];
                MarkdownInlineSpans.Span second = closers[i + 1];
                if (first.Kind != MarkdownInlineSpans.SpanKind.Emphasis || second.Kind != MarkdownInlineSpans.SpanKind.Emphasis) continue;
                if (first.CloseStart + first.CloseLen != second.CloseStart) continue;
                if (second.OpenStart + second.OpenLen != first.OpenStart) continue;
                bool strongThenEm = SameEndedMarker(first.CloseText, "**") && SameEndedMarker(second.CloseText, "*");
                bool emThenStrong = SameEndedMarker(first.CloseText, "*") && SameEndedMarker(second.CloseText, "**");
                if (!strongThenEm && !emThenStrong || first.CloseText[0] != second.CloseText[0]) continue;
                if (!ended[i] && ended[i + 1]) {
                    int starStart = first.CloseStart, openStart = second.OpenStart;
                    second.CloseStart = starStart;
                    first.CloseStart = starStart + second.CloseLen;
                    first.OpenStart = openStart;
                    second.OpenStart = openStart + first.OpenLen;
                    closers[i] = second;
                    closers[i + 1] = first;
                    ended[i] = true;
                    ended[i + 1] = false;
                }
            }
            int firstOuterActive = closers.Count;
            while (firstOuterActive > 0 && !ended[firstOuterActive - 1]) firstOuterActive--;
            splitPoint = firstOuterActive < closers.Count ? closers[firstOuterActive].CloseStart : end;
            var openBuf = new StringBuilder();
            var closeBuf = new StringBuilder();
            for (int j = firstOuterActive - 1; j >= 0; j--) if (!ended[j]) openBuf.Append(closers[j].OpenText);
            for (int j = 0; j < firstOuterActive; j++) if (!ended[j]) closeBuf.Append(closers[j].CloseText);
            reopen = openBuf.ToString();
            reclose = closeBuf.ToString();
            return true;
        }
        int ApplyPartialCloseInsert(LineInfo info, DocumentLine line, int start, int end, int splitPoint, string reopen, string text, string reclose, List<MarkdownInlineSpans.Span> layout) {
            ClearStyleEnded();
            if (reopen.Length > 0 && reopen.Length <= 2 && reopen == reclose && (reopen[0] == '*' || reopen[0] == '_') && AllChar(reopen, reopen[0]) &&
                splitPoint > start && splitPoint <= info.Text.Length && info.Text[splitPoint - 1] == reopen[0] &&
                text.Length > 0 && !char.IsWhiteSpace(text[0]) && !PartialCloseParses(info, splitPoint, reopen, text)) {
                string flipped = new string(reopen[0] == '*' ? '_' : '*', reopen.Length);
                if (PartialCloseParses(info, splitPoint, flipped, text)) { reopen = flipped; reclose = flipped; }
            }
            using (Document.RunUpdate()) InsertPartialCloseText(info, line.Offset, start, end, splitPoint, reopen + text + reclose, layout);
            return line.Offset + splitPoint + reopen.Length + text.Length;
        }
        static bool AllChar(string text, char c) {
            for (int i = 0; i < text.Length; i++) if (text[i] != c) return false;
            return true;
        }
        static int ShiftAfterInsert(int position, int at, int length) {
            return position >= at ? position + length : position;
        }
        static List<MarkdownInlineSpans.Span> ProjectedSpans(LineInfo info, string text) {
            return MarkdownInlineSpans.Build(ParseInlineText(text, info.Table, true), text);
        }
        static bool EmphasisSpanAt(List<MarkdownInlineSpans.Span> spans, int openStart, int openLen, int closeStart, int closeLen) {
            foreach (MarkdownInlineSpans.Span span in spans)
                if (span.Kind == MarkdownInlineSpans.SpanKind.Emphasis && span.OpenStart == openStart && span.OpenLen == openLen &&
                    span.CloseStart == closeStart && span.CloseLen == closeLen) return true;
            return false;
        }
        static bool PartialCloseParses(LineInfo info, int at, string marker, string text) {
            string inserted = marker + text + marker;
            List<MarkdownInlineSpans.Span> after = ProjectedSpans(info, info.Text.Insert(at, inserted));
            if (!EmphasisSpanAt(after, at, marker.Length, at + marker.Length + text.Length, marker.Length)) return false;
            foreach (MarkdownInlineSpans.Span span in ProjectedSpans(info, info.Text)) {
                int open = ShiftAfterInsert(span.OpenStart, at, inserted.Length);
                int close = span.CloseLen > 0 ? ShiftAfterInsert(span.CloseStart, at, inserted.Length) : span.CloseStart;
                bool kept = false;
                foreach (MarkdownInlineSpans.Span other in after)
                    if (other.Kind == span.Kind && other.OpenStart == open && other.OpenLen == span.OpenLen &&
                        other.CloseLen == span.CloseLen && (span.CloseLen <= 0 || other.CloseStart == close)) { kept = true; break; }
                if (!kept) return false;
            }
            return true;
        }
        void InsertPartialCloseText(LineInfo info, int lineOffset, int start, int end, int splitPoint, string text, List<MarkdownInlineSpans.Span> layout) {
            string projected = info.Text.Insert(splitPoint, text);
            bool splitRun = start < splitPoint && splitPoint < end && text.Length > 0 &&
                !char.IsWhiteSpace(text[0]) && !char.IsWhiteSpace(text[text.Length - 1]);
            List<MarkdownInlineSpans.Span> converted = null;
            foreach (MarkdownInlineSpans.Span span in layout ?? ClosingRunSpans(info, start, end)) {
                if (span.Kind != MarkdownInlineSpans.SpanKind.Emphasis || span.OpenLen <= 0 || span.CloseLen <= 0) continue;
                if (!AllChar(info.Text.Substring(span.OpenStart, span.OpenLen), '_') || !AllChar(info.Text.Substring(span.CloseStart, span.CloseLen), '_')) continue;
                int open = ShiftAfterInsert(span.OpenStart, splitPoint, text.Length), close = ShiftAfterInsert(span.CloseStart, splitPoint, text.Length);
                bool trigger = MarkdownInlineSpans.UnderscoreIntraword(projected, open, span.OpenLen, true) ||
                    MarkdownInlineSpans.UnderscoreIntraword(projected, close, span.CloseLen, false) ||
                    splitRun && (span.CloseStart + span.CloseLen == splitPoint || span.CloseStart == splitPoint);
                if (!trigger) continue;
                if (converted == null) converted = new List<MarkdownInlineSpans.Span>();
                converted.Add(span);
            }
            if (converted != null) {
                char[] chars = projected.ToCharArray();
                foreach (MarkdownInlineSpans.Span span in converted) {
                    int open = ShiftAfterInsert(span.OpenStart, splitPoint, text.Length), close = ShiftAfterInsert(span.CloseStart, splitPoint, text.Length);
                    for (int i = 0; i < span.OpenLen; i++) chars[open + i] = '*';
                    for (int i = 0; i < span.CloseLen; i++) chars[close + i] = '*';
                }
                string candidate = new string(chars);
                List<MarkdownInlineSpans.Span> parsed = ProjectedSpans(info, candidate);
                bool accepted = true;
                foreach (MarkdownInlineSpans.Span span in converted) {
                    int open = ShiftAfterInsert(span.OpenStart, splitPoint, text.Length), close = ShiftAfterInsert(span.CloseStart, splitPoint, text.Length);
                    if (!EmphasisSpanAt(parsed, open, span.OpenLen, close, span.CloseLen)) { accepted = false; break; }
                }
                if (accepted) {
                    var edits = new List<SourceEdit>();
                    edits.Add(new SourceEdit(splitPoint, 0, text));
                    foreach (MarkdownInlineSpans.Span span in converted) {
                        edits.Add(new SourceEdit(span.OpenStart, span.OpenLen, new string('*', span.OpenLen)));
                        edits.Add(new SourceEdit(span.CloseStart, span.CloseLen, new string('*', span.CloseLen)));
                    }
                    edits.Sort(delegate(SourceEdit a, SourceEdit b) {
                        int order = b.Offset.CompareTo(a.Offset);
                        return order != 0 ? order : b.Length.CompareTo(a.Length);
                    });
                    using (Document.RunUpdate())
                        foreach (SourceEdit edit in edits) Document.Replace(lineOffset + edit.Offset, edit.Length, edit.Text);
                    return;
                }
            }
            Document.Insert(lineOffset + splitPoint, text);
        }
        internal void NoteStyleEnded(int caret, string marker) {
            if (disposed || String.IsNullOrEmpty(marker) || caret < 0 || caret > Document.TextLength) {
                ClearStyleEnded();
                return;
            }
            if (closeEndCaret == caret &&
                Object.ReferenceEquals(Document, closeEndDocument) &&
                Object.ReferenceEquals(Document.Version, closeEndVersion)) {
                bool exists = false;
                for (int i = 0; i < closeEndMarkers.Count; i++) {
                    if (SameEndedMarker(closeEndMarkers[i], marker)) { exists = true; break; }
                }
                if (!exists) closeEndMarkers.Add(marker);
            } else {
                closeEndCaret = caret;
                closeEndMarkers.Clear();
                closeEndMarkers.Add(marker);
                closeEndDocument = Document;
                closeEndVersion = Document.Version;
            }
            Editor.TextArea.Caret.Refresh();
            Editor.NotifyToolsChanged();
        }
        internal bool StyleEndedAt(int offset, out string marker) {
            marker = null;
            if (!EndedCloseStateValid(offset)) return false;
            marker = closeEndMarkers[0];
            return true;
        }
        internal bool IsStyleEndedAt(int offset, string marker) {
            if (String.IsNullOrEmpty(marker) || !EndedCloseStateValid(offset)) return false;
            for (int i = 0; i < closeEndMarkers.Count; i++) {
                if (SameEndedMarker(closeEndMarkers[i], marker)) return true;
            }
            return false;
        }
        internal void ApplyEndedToImeStyle(int offset, ImePendingStyle style) {
            if (style == null || !EndedCloseStateValid(offset)) return;
            for (int i = 0; i < closeEndMarkers.Count; i++) {
                string m = MarkdownInlineSpans.CanonicalEmphasisMarker(closeEndMarkers[i]);
                if (m == "**" && !style.Bold) style.NoBold = true;
                else if (m == "*" && !style.Italic) style.NoItalic = true;
                else if (m == "~~" && !style.Strike) style.NoStrike = true;
                else if (m == "==" && !style.Highlight) style.NoHighlight = true;
                else if (UnderlineClosingMarker(m) && !style.Underline) style.NoUnderline = true;
            }
        }
        internal bool ResumeEndedStyle(string marker) {
            int caret = Editor.TextArea.Caret.Offset;
            if (String.IsNullOrEmpty(marker) || !EndedCloseStateValid(caret)) return false;
            int found = -1;
            for (int i = 0; i < closeEndMarkers.Count; i++) {
                if (SameEndedMarker(closeEndMarkers[i], marker)) { found = i; break; }
            }
            if (found < 0) return false;
            closeEndMarkers.RemoveAt(found);
            if (closeEndMarkers.Count == 0) {
                ClearStyleEnded();
                if (!closeSpacePending) {
                    DocumentLine line = Document.GetLineByOffset(caret);
                    LineInfo info = Info(line);
                    int inside = HiddenCloseInside(info, caret - line.Offset);
                    int inner = inside >= 0 ? line.Offset + inside : caret - marker.Length;
                    if (inner >= 0 && inner <= Document.TextLength) Editor.TextArea.Caret.Offset = inner;
                }
            }
            Editor.TextArea.Caret.Refresh();
            Editor.NotifyToolsChanged();
            return true;
        }
        internal bool EndPendingCloseStyle(string marker) {
            if (!closeSpacePending || String.IsNullOrEmpty(marker)) return false;
            if (disposed || Options.Busy || Editor.IsReadOnly || Editor.Document != Document) return false;
            if (!Editor.TextArea.Selection.IsEmpty) return false;
            if (Editor.TextArea.Caret.Offset != closeSpaceCaret) return false;
            if (!PendingCloseSpaceIntact()) return false;
            DocumentLine line = Document.GetLineByOffset(closeSpaceStart);
            if (IsStyleEndedAt(closeSpaceCaret, marker)) return false;
            foreach (var span in ClosingRunSpans(Info(line), closeSpaceStart - line.Offset, closeSpaceEnd - line.Offset)) {
                if (!SpanMatchesEndedMarker(span, marker)) continue;
                NoteStyleEnded(closeSpaceCaret, marker);
                return true;
            }
            return false;
        }
        internal static void PendingCloseMarkers(List<MarkdownInlineSpans.Span> closers, List<string> ended, out string opening, out string closing) {
            var active = closers.FindAll(span => !ended.Exists(marker => SpanMatchesEndedMarker(span, marker)));
            MarkdownInlineSpans.SplitMarkers(active, out closing, out opening);
        }
        internal bool CommitArmedWithCloseSpace(int at, string open, string text, string close, out int placedCaret, string trailing = "") {
            placedCaret = at;
            if (!closeSpacePending) return false;
            using (Document.RunUpdate()) {
                if (!CommitCloseSpace(at, open, text, close, out placedCaret, trailing)) return false;
                Editor.TextArea.Caret.Offset = placedCaret;
            }
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        internal bool ImeCommitPreservesTableGap(int at, string text) {
            string newline;
            return !disposed && !Options.Busy && !IsReadOnlySurface && Editor.Document == Document &&
                TableGapMode(at, text, out newline) != 0;
        }
        void NotifyStructureRefusal() {
            var notice = Options.Notice;
            if (notice == null) return;
            const string message = "이 항목은 구조에 걸려 바꿀 수 없습니다";
            notice(Options.Translate == null ? message : Options.Translate(message));
        }
        bool InsertGuardedImeCommit(int at, string text, out int placed) {
            placed = at;
            if (disposed || Options.Busy || IsReadOnlySurface || Editor.Document != Document) return false;
            if (!ResolveEditThrough(Math.Max(0, Math.Min(at, Document.TextLength)))) return false;
            at = ClampCommitOffset(at);
            if (TryRestoreRuleTypingOnInsert(at, text, out placed)) return true;
            DocumentLine line = Document.GetLineByOffset(at);
            LineInfo info = Info(line);
            if (info.Delimiter) return false;
            int target;
            if (Options.HideMarkers && TryHiddenFenceInsertionTarget(line, info, out target)) {
                if (target == at) return false;
                at = target;
                line = Document.GetLineByOffset(at);
                info = Info(line);
                if (info.Delimiter) return false;
            }
            bool tableInsert = info.Table && info.Cells != null && info.Cells.Count > 0;
            if (tableInsert) {
                if (TypingCellAt(info,at-line.Offset)<0) return false;
                text = MarkdownTableCommands.CellInsertText(Document, at, 0, text, info.Cells);
            }
            int gapMode;
            string gapNewline;
            gapMode = TableGapMode(at, text, out gapNewline);
            bool multiline = text.IndexOfAny(new[] { '\r', '\n' }) >= 0;
            if (gapMode != 0 || multiline) {
                var placement = PlanBlockPlacement(Document, this, at, 0, text, gapNewline ?? LineNewline(line), gapMode != 0, false, false);
                if (placement != null) {
                    if (placement.Edits.Count == 0) { NotifyStructureRefusal(); return false; }
                    foreach (SourceEdit edit in placement.Edits) Document.Replace(edit.Offset, edit.Length, edit.Text);
                    placed = placement.SelectionStart;
                    return true;
                }
            }
            if ((tableInsert || gapMode != 0 || multiline) && StructureGate(at, 0, text)) { NotifyStructureRefusal(); return false; }
            if (closeSpacePending ? CommitCloseSpace(at, string.Empty, text, string.Empty, out placed)
                : InsertCommitInsideRun(at, text, out placed)) return true;
            string setextNewline = !BlankText(text) && SetextBlankLine(Document, line) && SetextRuleBelow(line) ? LineNewline(line) : null;
            using (Document.RunUpdate()) {
                Document.Insert(at, text);
                if (setextNewline != null) NeutralizeSetextRuleBelowIfNeeded(at + text.Length, setextNewline);
            }
            placed = at + text.Length;
            return true;
        }
        bool CommitCloseSpace(int at, string open, string text, string close, out int placed, string trailing = "") {
            placed = at;
            if (!closeSpacePending || String.IsNullOrEmpty(text) || BlankText(text)) return false;
            if (!CloseSpaceCommitReady(at, text)) { closeSpacePending = false; return false; }
            int start = closeSpaceStart;
            bool armed = !String.IsNullOrEmpty(open);
            bool partial = EndedCloseStateValid(at);
            string before = closeSpaceSpaces + open, after = close + closeSpaceMarkers;
            if (partial) {
                DocumentLine line = Document.GetLineByOffset(start);
                var closers = ClosingRunSpans(Info(line), start - line.Offset, closeSpaceEnd - line.Offset);
                string reopen, reclose;
                PendingCloseMarkers(closers, closeEndMarkers, out reopen, out reclose);
                if (reopen.Length == 0 && !armed) { closeSpacePending = false; return false; }
                before = closeSpaceMarkers + closeSpaceSpaces + reopen + open;
                after = close + reclose;
            }
            string tail = trailing ?? string.Empty;
            string replacement = before + text + after + tail;
            closeSpacePending = closeSpaceArm = false;
            using (Document.RunUpdate()) Document.Replace(start, at - start, replacement);
            placed = !partial && !armed && Options.HideMarkers ? at + text.Length : start + before.Length + text.Length;
            if (!partial && !armed && Options.HideMarkers) {
                closeWordCaret = start + replacement.Length - tail.Length;
                closeWordDocument = Document;
                closeWordVersion = Document.Version;
            }
            return true;
        }
        bool InsertCommitInsideRun(int at, string text, out int placed) {
            placed = at;
            if (disposed || !CloseSpaceAllowed() || Options.Busy || Editor.IsReadOnly || Editor.Document != Document) return false;
            if (String.IsNullOrEmpty(text) || BlankText(text) || text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0) return false;
            if (at < 0 || at > Document.TextLength) return false;
            DocumentLine line = Document.GetLineByOffset(at);
            LineInfo info = Info(line);
            int relative = at - line.Offset;
            int start, end, activeCount, splitPoint;
            string reopen, reclose;
            List<MarkdownInlineSpans.Span> layout;
            if (!ClosingRunEditPlan(info, at, relative, out start, out end, out activeCount, out splitPoint, out reopen, out reclose, out layout)) return false;
            if (activeCount == 0) return InsertAfterEndedRun(at, text, out placed);
            if (!Options.HideMarkers && (relative <= start || InsideCloserMarker(info, relative))) return false;
            if (activeCount > 0) {
                placed = ApplyPartialCloseInsert(info, line, start, end, splitPoint, reopen, text, reclose, layout);
                return true;
            }
            int target = TypingInsideTarget(info, start, end, relative, !Options.HideMarkers);
            if (target >= relative) return false;
            Document.Insert(line.Offset + target, text);
            placed = line.Offset + target + text.Length;
            return true;
        }
        static bool BlankText(string text) {
            if (String.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++) if (!char.IsWhiteSpace(text[i])) return false;
            return true;
        }
        static bool SpaceOnly(string text) {
            return !String.IsNullOrEmpty(text) && MarkdownInlineSpans.IsEdgeWhitespaceOnly(text);
        }
        void TableGapEntering(object sender,TextCompositionEventArgs e) {
            if (disposed || e.Handled) return;
            if (gapUpdate) CloseTableGap();
            if (Options.Busy || Options.ReadOnly || Editor.IsReadOnly || Editor.Document!=Document) return;
            if (!Editor.TextArea.Selection.IsEmpty) return;
            int offset=Editor.TextArea.Caret.Offset;
            string gapBreak;
            if (TableGapMode(offset,e.Text,out gapBreak)==0) return;
            var plan=PlanBlockPlacement(Document,this,offset,0,e.Text,gapBreak,true,true,false);
            if (plan==null) return;
            if (plan.Edits.Count==0) { NotifyStructureRefusal(); e.Handled=true; return; }
            string inserted=plan.Edits[0].Text;
            int before=plan.SelectionStart-offset-e.Text.Length;
            string lead=inserted.Substring(0,before),trail=inserted.Substring(before+e.Text.Length);
            gapUpdate=true;gapNewline=trail;gapTrail=trail.Length>0;gapDocument=Document;
            Document.BeginUpdate();
            // AvalonEdit does not raise TextEntered if a later TextEntering handler consumes the event or insertion throws.
            Editor.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(CloseTableGap));
            try {
                if (before>0) { Document.Insert(offset,lead); Editor.Select(offset+before,0); }
            } catch (Exception) {
                CloseTableGap();
                throw;
            }
        }
        void TableGapEntered(object sender,TextCompositionEventArgs e) {
            if (!gapUpdate) return;
            bool trail=gapTrail;
            try {
                if (trail && e.Text!=null && e.Text.Length>0 && Editor.Document==Document && Object.ReferenceEquals(Document,gapDocument)) {
                    int at=Editor.TextArea.Caret.Offset;
                    if (at>=0 && at<=Document.TextLength) { Document.Insert(at,gapNewline);Editor.Select(at,0); }
                }
            } finally { CloseTableGap(); }
        }
        void CloseTableGap() {
            if (!gapUpdate) return;
            gapUpdate=false;gapTrail=false;gapNewline=null;
            TextDocument document=gapDocument;gapDocument=null;
            if (document!=null) document.EndUpdate();
        }
        static bool IsSingleInputNewline(string text) {
            return text == "\r" || text == "\n" || text == "\r\n";
        }
        int TableGapMode(int offset,string text,out string newline) {
            newline=null;
            return String.IsNullOrEmpty(text) || IsSingleInputNewline(text) ? 0 : TableGapMode(offset,out newline);
        }
        internal int TableGapMode(int offset,out string newline) {
            newline=null;
            if (disposed || offset<0 || offset>Document.TextLength) return 0;
            DocumentLine line=Document.GetLineByOffset(offset);
            int side=BlockGapSide(Document,blocks,line);
            if (side!=0) newline=LineNewline(line);
            return side;
        }
        string LineNewline(DocumentLine line) {
            return NewlineConverter.ForLine(Document,line,SelectedNewline());
        }
        void RuleTypingEntering(object sender,TextCompositionEventArgs e) {
            if (ruleTypingDocument==null) return;
            ruleTypingInput=false;
            if (e.Handled || Editor.ImeBusy || compositionLive || !Editor.TextArea.Selection.IsEmpty || e.Text==null || e.Text.Length!=1) { ClearRuleTyping();return; }
            int offset=Editor.TextArea.Caret.Offset;
            DocumentLine line=RuleTypingLine(offset);
            if (line==null) { ClearRuleTyping();return; }
            if (e.Text==" " || e.Text=="\t" || e.Text=="-") {
                ruleTypingInput=true;ruleTypingOffset=offset;ruleTypingText=e.Text=="-" ? "*" : e.Text;
                Editor.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate { ruleTypingInput=false; }));
                return;
            }
            if (Char.IsWhiteSpace(e.Text[0])) { ClearRuleTyping();return; }
            RestoreRuleTyping(line,offset,e.Text);
            e.Handled=true;
        }
        DocumentLine RuleTypingLine(int offset) {
            if (disposed || Options.Busy || Options.ReadOnly || Editor.IsReadOnly || Editor.Document!=Document ||
                !Object.ReferenceEquals(ruleTypingDocument,Document) || !Object.ReferenceEquals(ruleTypingVersion,Document.Version) ||
                offset<0 || offset>Document.TextLength) return null;
            DocumentLine line=Document.GetLineByOffset(offset);
            char marker;int count;
            if (line.LineNumber!=ruleTypingLine || !DashRuleShape(line,out marker,out count) || marker!='*' || count<3) return null;
            return line;
        }
        void RestoreRuleTyping(DocumentLine line,int offset,string text) {
            string restored=Document.GetText(line.Offset,line.Length).Replace('*','-').Insert(offset-line.Offset,text);
            ClearRuleTyping();
            Document.BeginUpdate();
            try { Document.Replace(line.Offset,line.Length,restored);Editor.Select(offset+text.Length,0); }
            finally { Document.EndUpdate(); }
        }
        bool TryRestoreRuleTypingOnInsert(int offset,string text,out int placed) {
            placed=offset;
            if (ruleTypingDocument==null) return false;
            DocumentLine line=String.IsNullOrEmpty(text) ? null : RuleTypingLine(offset);
            if (line==null || Char.IsWhiteSpace(text[0]) || text[0]=='-') { ClearRuleTyping();return false; }
            RestoreRuleTyping(line,offset,text);
            placed=offset+text.Length;
            return true;
        }
        void ClearRuleTyping() {
            ruleTypingDocument=null;ruleTypingVersion=null;ruleTypingLine=ruleTypingOffset=0;
            ruleTypingText=null;ruleTypingInput=ruleTypingChanging=false;
        }
        void DashRuleEntering(object sender,TextCompositionEventArgs e) {
            if (e.Text!="-") return;
            if (disposed || e.Handled) return;
            if (dashRuleUpdate) CloseDashRule();
            if (Options.Busy || Options.ReadOnly || Editor.IsReadOnly || Editor.ImeBusy || compositionLive) return;
            if (Editor.Document!=Document || !Editor.TextArea.Selection.IsEmpty) return;
            int offset=Editor.TextArea.Caret.Offset;
            if (offset<0 || offset>Document.TextLength) return;
            DocumentLine line=Document.GetLineByOffset(offset);
            int count;char marker;
            if (!DashRuleShape(line,out marker,out count) || (marker=='-' ? count<1 : count<3)) return;
            if (!DashRuleParagraph(line)) return;
            dashRuleDocument=Document;dashRuleLine=line.LineNumber;dashRuleOffset=offset;
            dashRuleUpdate=true;dashRuleInput=true;
            if (marker=='-') {
                dashTypingDocument=Document;dashTypingLine=line.LineNumber;dashTypingCount=count+1;dashTypingVersion=Document.Version;
                InvalidateDashPair(line.LineNumber);
            }
            Document.BeginUpdate();
            Editor.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(CloseDashRule));
            if (marker=='*') {
                dashRuleInput=false;
                try { Document.Insert(offset,"*");Editor.Select(offset+1,0);e.Handled=true; }
                finally { CloseDashRule(); }
            }
        }
        bool DashRuleShape(DocumentLine line,out char marker,out int count) {
            marker='\0';count=0;
            return line.Length<=ParseLimit && DashRuleShape(Document.GetText(line.Offset,line.Length),out marker,out count);
        }
        static bool DashRuleShape(string text,out char marker,out int count) {
            marker='\0';count=0;
            int lead=0;
            while (lead<text.Length && text[lead]==' ') lead++;
            if (lead>3) return false;
            bool gap=false;
            for (int i=lead;i<text.Length;i++) {
                char c=text[i];
                if (c==' ' || c=='\t') { if (marker=='\0' && c=='\t') return false;gap=count>0;continue; }
                if (c!='-' && c!='*') return false;
                if (marker=='\0') marker=c;
                if (c!=marker || gap && marker=='-') return false;
                count++;
            }
            return count>0;
        }
        bool DashRuleParagraph(DocumentLine line) {
            DocumentLine previous=line.PreviousLine;
            if (previous==null || previous.Length>ParseLimit) return false;
            if (IsFrontMatter(line.LineNumber) || IsFrontMatter(previous.LineNumber)) return false;
            if (FrontMatterEnd==0 && IsFrontMatterOpener(Document)) return false;
            LineInfo current=Info(line),above=Info(previous);
            if (current.Code || current.Before.Fence!='\0' || current.Before.Math>0 || current.MathRemaining>0) return false;
            return above.SetextCandidate && !above.Table && !HasTablePipe(above.Text);
        }
        void DashRuleEntered(object sender,TextCompositionEventArgs e) {
            if (!dashRuleUpdate) return;
            try {
                if (e.Text!="-" || dashRuleInput || !Object.ReferenceEquals(Document,dashRuleDocument) || Editor.Document!=Document) return;
                int at=Editor.TextArea.Caret.Offset;
                if (at<0 || at>Document.TextLength) return;
                DocumentLine line=Document.GetLineByOffset(at);
                int count;char marker;
                if (line.LineNumber!=dashRuleLine || !DashRuleShape(line,out marker,out count) || marker!='-' || !DashRuleParagraph(line)) return;
                if (count<3) return;
                string rule=Document.GetText(line.Offset,line.Length);
                dashRuleReplacing=true;
                try { Document.Replace(line.Offset,line.Length,rule.Replace('-','*')); }
                finally { dashRuleReplacing=false; }
                Editor.Select(at,0);
                ClearDashTyping();
                ruleTypingDocument=Document;ruleTypingLine=line.LineNumber;ruleTypingVersion=Document.Version;
            } finally { CloseDashRule(); }
        }
        void CloseDashRule() {
            if (!dashRuleUpdate) return;
            bool uncommitted=dashRuleInput;
            dashRuleUpdate=false;dashRuleInput=false;dashRuleChanging=false;dashRuleReplacing=false;
            TextDocument document=dashRuleDocument;dashRuleDocument=null;
            dashRuleOffset=dashRuleLine=0;
            if (dashTypingDocument!=null && (uncommitted || document!=Document || Editor.Document!=Document ||
                Editor.TextArea.Caret.Line!=dashTypingLine || !Object.ReferenceEquals(dashTypingVersion,Document.Version))) ClearDashTyping();
            if (document!=null) document.EndUpdate();
        }
        internal bool DashTyping(DocumentLine line) {
            return line!=null && !line.IsDeleted && dashTypingLine==line.LineNumber &&Object.ReferenceEquals(dashTypingDocument,Document) &&
                (dashRuleChanging || Object.ReferenceEquals(dashTypingVersion,Document.Version)) &&
                (dashTypingCount==2 || dashRuleUpdate || DocumentHistory.Applying);
        }
        void InvalidateDashPair(int number) {
            if (disposed || number<1 || number>Document.LineCount) return;
            DocumentLine line=Document.GetLineByNumber(number),previous=line.PreviousLine;
            lines.Remove(line);
            if (previous!=null) { PrepareDelimiter(previous,false);lines.Remove(previous);View.Redraw(previous.Offset,previous.TotalLength+line.Length); }
            else View.Redraw(line.Offset,line.Length);
        }
        void ClearDashTyping() {
            int number=dashTypingLine;
            dashTypingDocument=null;dashTypingVersion=null;dashTypingLine=dashTypingCount=0;dashRuleChanging=dashUndoRule=false;
            if (number>0) InvalidateDashPair(number);
        }
        void SetextRuleEntering(object sender,TextCompositionEventArgs e) {
            if (disposed || e.Handled) return;
            if (setextGapUpdate) CloseSetextRule();
            if (Options.Busy || Options.ReadOnly || Editor.IsReadOnly) return;
            if (Editor.Document!=Document) return;
            if (e.Text==null || e.Text.Length==0) return;
            if (e.Text.IndexOf('\r')>=0 || e.Text.IndexOf('\n')>=0) return;
            if (BlankText(e.Text)) return;
            if (!Editor.TextArea.Selection.IsEmpty) return;
            int offset=Editor.TextArea.Caret.Offset;
            if (offset<0 || offset>Document.TextLength) return;
            DocumentLine line=Document.GetLineByOffset(offset);
            if (!SetextBlankLine(Document,line) || !SetextRuleBelow(line)) return;
            setextGapUpdate=true;setextGapNewline=LineNewline(line);setextGapDocument=Document;
            Document.BeginUpdate();
            Editor.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(CloseSetextRule));
        }
        bool IsVerbatimSetextBlock(DocumentLine line,DocumentLine next) {
            if (!ResolveThrough(next.LineNumber) || Info(line).Code || Info(line).Table) return true;
            BlockState before=blocks.Before(line.LineNumber), nextBefore=blocks.Before(next.LineNumber);
            return before.Fence!='\0' || before.Math>0 || before.HtmlTable>0 || HtmlHas(before,HtmlPre) ||
                nextBefore.Fence!='\0' || nextBefore.Math>0 || nextBefore.HtmlTable>0 || nextBefore.HtmlTableOne || HtmlHas(nextBefore,HtmlPre);
        }
        void SetextRuleEntered(object sender,TextCompositionEventArgs e) {
            if (!setextGapUpdate) return;
            try {
                if (!Object.ReferenceEquals(Document,setextGapDocument)) return;
                int at=Math.Max(0,Math.Min(Editor.TextArea.Caret.Offset,Document.TextLength));
                if (NeutralizeSetextRuleBelowIfNeeded(at,setextGapNewline)) Editor.Select(at,0);
            } finally { CloseSetextRule(); }
        }
        bool SetextRuleBelow(DocumentLine line) {
            DocumentLine next=line.NextLine;
            if (next==null || next.Length>ParseLimit || !SetextUnderlineStart(Document,next)) return false;
            if (SetextUnderlineLevel(ShortText(Document,next))!=2) return false;
            if (IsFrontMatter(line.LineNumber) || IsFrontMatter(next.LineNumber) ||
                (FrontMatterEnd==0 && IsFrontMatterOpener(Document))) return false;
            return !IsVerbatimSetextBlock(line,next);
        }
        bool NeutralizeSetextRuleBelowIfNeeded(int at,string newline) {
            DocumentLine line=Document.GetLineByOffset(at);
            if (SetextBlankLine(Document,line) || !SetextRuleBelow(line)) return false;
            DocumentLine next=line.NextLine;
            string stars=NeutralizeDashRule(Document.GetText(next.Offset,next.Length));
            if (stars!=null) Document.Replace(next.Offset,next.Length,stars);
            else Document.Insert(line.EndOffset,newline);
            return true;
        }
        void CloseSetextRule() {
            if (!setextGapUpdate) return;
            setextGapUpdate=false;setextGapNewline=null;
            TextDocument document=setextGapDocument;setextGapDocument=null;
            if (document!=null) document.EndUpdate();
        }
        // WPF's tunnelling PreviewKeyDown reaches the editor before the TextArea's list and table handlers.
        void GuardedPreviewKeyDown(object sender,KeyEventArgs e) {
            if (disposed || e.Handled || !Object.ReferenceEquals(e.OriginalSource,Editor.TextArea)) return;
            ModifierKeys modifiers=Keyboard.Modifiers;
            if (e.Key==Key.Enter && modifiers==ModifierKeys.None && FenceEnter()) e.Handled=true;
        }
        void FenceEnterEntering(object sender,TextCompositionEventArgs e) {
            if (disposed || e.Handled) return;
            if (e.Text!="\n" && e.Text!="\r" && e.Text!="\r\n") return;
            if ((Keyboard.Modifiers & ModifierKeys.Shift)!=0) return;
            if (FenceEnter()) e.Handled=true;
        }
        bool FenceEnter() {
            if (Options.Busy || Options.ReadOnly || Editor.IsReadOnly || Editor.ImeBusy) return false;
            if (Editor.Document!=Document || !Editor.TextArea.Selection.IsEmpty) return false;
            int offset=Editor.TextArea.Caret.Offset;
            if (offset<0 || offset>Document.TextLength) return false;
            DocumentLine line=Document.GetLineByOffset(offset);
            if (offset!=line.EndOffset || line.Length>ParseLimit) return false;
            string text=Document.GetText(line.Offset,line.Length);
            int lead=0;
            while (lead<text.Length && lead<4 && text[lead]==' ') lead++;
            if (lead>3 || lead>=text.Length) return false;
            char marker=text[lead];
            if (marker!='`' && marker!='~') return false;
            int end=lead;
            while (end<text.Length && text[end]==marker) end++;
            int run=end-lead;
            if (run<3) return false;
            if (marker=='`' && text.IndexOf('`',end)>=0) return false;
            LineInfo info=Info(line);
            if (!info.FenceLine || info.Before.Fence!='\0') return false;
            LineBlockInfo block=BlockAt(Document,line,true,KeystrokeBlockScanLimit);
            if (!block.IsFenceOpener || block.Fence!=FenceStatus.Unclosed) return false;
            string newline=LineNewline(line);
            Editor.EndTypingRun();
            Document.BeginUpdate();
            try {
                Document.Insert(line.EndOffset,newline+newline+text.Substring(0,lead)+new string(marker,run));
                Editor.Select(offset+newline.Length,0);
            } finally { Document.EndUpdate(); }
            Editor.TextArea.Caret.BringCaretToView();
            return true;
        }
        internal bool EditableFence(DocumentLine line) {
            if (line==null || line.IsDeleted || Options.ReadOnly || Editor.IsReadOnly) return false;
            return IsUnclosedFenceOpener(line, Info(line));
        }
        internal Func<bool> HostPaste;
        internal Func<bool> HostCutCopy;
        internal Func<bool> HasArmedTypingStyle;
        bool hostPasting;
        internal void PrepareHiddenPaste() {
            if (disposed || !Options.HideMarkers || Options.Busy) return;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            if (Editor.TextArea.Selection.IsEmpty) { SnapHiddenPasteCaret(); return; }
            WidenHiddenSelection();
            WidenHiddenPairs();
        }
        internal void PrepareHiddenPasteSelection() {
            if (disposed || !Options.HideMarkers || Options.Busy) return;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return;
            if (Editor.TextArea.Selection.IsEmpty) { SnapHiddenPasteCaret(); return; }
            WidenHiddenSelection();
        }
        void SnapHiddenPasteCaret() {
            int offset = Editor.TextArea.Caret.Offset;
            int snapped = SnapInsertOffset(offset);
            if (snapped == offset) return;
            Editor.TextArea.Caret.Offset = snapped;
            RevalidateCaretColumn(Editor.TextArea);
        }
        internal int SnapInsertOffset(int offset) {
            if (disposed || !Options.HideMarkers) return offset;
            if (offset < 0 || offset > Document.TextLength) return offset;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            int target;
            if (TryHiddenFenceInsertionTarget(line, info, out target)) return target;
            if (FenceRow(info) != StructuralRow.Text) return offset;
            if (info.HtmlTagLine && Raw(line)) return offset;
            int inside = HiddenCloseInside(info, offset - line.Offset);
            if (inside >= 0) return line.Offset + inside;
            int snap = HiddenSnap(info, offset - line.Offset);
            return snap < 0 ? offset : line.Offset + snap;
        }
        void ApplyHideMarkersInteraction(bool markersTurnedOn) {
            Editor.Options.EnableRectangularSelection = !Options.HideMarkers;
            if (!markersTurnedOn || !Options.HideMarkers) return;
            var selection = Editor.TextArea.Selection;
            if (selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) {
                ISegment segment = selection.SurroundingSegment;
                int start = segment == null ? Editor.TextArea.Caret.Offset : segment.Offset;
                int end = segment == null ? start : segment.EndOffset;
                if (end < start) { int swap = start; start = end; end = swap; }
                bool caretAtStart = Editor.TextArea.Caret.Offset <= start;
                int anchor = caretAtStart ? end : start;
                int active = caretAtStart ? start : end;
                Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, anchor, active);
                Editor.TextArea.Caret.Offset = active;
                WidenHiddenSelection();
            }
            if (Editor.TextArea.Selection.IsEmpty) SnapHiddenCaret();
            NormalizeTableCaret();
        }
        void WidenHiddenSelection() {
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return;
            int start = segment.Offset, end = segment.EndOffset;
            int newStart = Math.Min(start, WidenStart(start)), newEnd = Math.Max(end, WidenEnd(end));
            if (newStart == start && newEnd == end) return;
            if (newStart < 0) newStart = 0;
            if (newEnd > Document.TextLength) newEnd = Document.TextLength;
            if (newEnd <= newStart) return;
            bool caretAtStart = Editor.CaretOffset <= start;
            Editor.TextArea.Selection = caretAtStart
                ? ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, newEnd, newStart)
                : ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, newStart, newEnd);
            Editor.TextArea.Caret.Offset = caretAtStart ? newStart : newEnd;
            RevalidateCaretColumn(Editor.TextArea);
        }
        void WidenHiddenPairs() {
            if (!Options.HideMarkers) return;
            ISegment segment = Editor.TextArea.Selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return;
            int start = segment.Offset, end = segment.EndOffset;
            int newStart, newEnd;
            if (!WidenMarkerPairs(start, end, out newStart, out newEnd)) return;
            if (newStart < 0) newStart = 0;
            if (newEnd > Document.TextLength) newEnd = Document.TextLength;
            if (newEnd <= newStart) return;
            bool caretAtStart = Editor.CaretOffset <= start;
            Editor.TextArea.Selection = caretAtStart
                ? ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, newEnd, newStart)
                : ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, newStart, newEnd);
            Editor.TextArea.Caret.Offset = caretAtStart ? newStart : newEnd;
            RevalidateCaretColumn(Editor.TextArea);
        }
        internal int ProtectedPasteSelectionEnd(int start, int end) {
            return ProtectedSelectionEnd(start, end);
        }
        internal int ProtectedSelectionEnd(int start, int end) {
            return ProtectedSelectionEnd(start, end, false);
        }
        int ProtectedSelectionEnd(int start, int end, bool deleting) {
            if (disposed || Document == null || start < 0 || end <= start || end > Document.TextLength) return end;
            DocumentLine next = Document.GetLineByOffset(end);
            if (end != next.Offset || next.PreviousLine == null) return end;
            if (deleting && start == Document.GetLineByOffset(start).Offset) return end;
            LineInfo info = Info(next);
            StructuralRow row = ClassifyRow(next, info);
            if (row == StructuralRow.Fence || (row == StructuralRow.Table && info.TableStart == next) || BlocksLineJoin(row))
                return Math.Max(start, next.PreviousLine.EndOffset);
            return end;
        }
        internal bool PlanSelectionReplace(int start, int end, string inserted, out int editStart, out int editLength, out string editText, out int caret) {
            return PlanSelectionReplace(start, end, inserted, false, out editStart, out editLength, out editText, out caret);
        }
        static bool IsInsideCodeSpan(List<MarkdownInlineSpans.Span> spans, int start, int end) {
            if (spans == null) return false;
            for (int i = 0; i < spans.Count; i++) {
                MarkdownInlineSpans.Span span = spans[i];
                if (span.Kind == MarkdownInlineSpans.SpanKind.Code && start >= span.OpenStart + span.OpenLen && end <= span.CloseStart) return true;
            }
            return false;
        }
        bool PlanSelectionReplace(int start, int end, string inserted, bool deleting, out int editStart, out int editLength, out string editText, out int caret, bool serializedCell = false, bool structuralEnter = false) {
            editStart = start; editLength = 0; editText = string.Empty; caret = start;
            if (disposed || !Options.HideMarkers || Options.Busy || Document == null) return false;
            if (start < 0 || end <= start || end > Document.TextLength) return false;
            if (!ResolveEditThrough(end)) return false;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return false;
            if (inserted == null) inserted = string.Empty;
            bool multiline = inserted.IndexOfAny(new[] { '\r', '\n' }) >= 0;
            end = ProtectedSelectionEnd(start, end, deleting);
            if (end == start) return false;
            DocumentLine first = Document.GetLineByOffset(start);
            LineInfo firstInfo = Info(first);
            if (!firstInfo.StateKnown || firstInfo.Code || firstInfo.Delimiter || firstInfo.SetextUnderline > 0 || firstInfo.FenceLine) return false;
            bool sameLine = end <= first.EndOffset;
            DocumentLine last = sameLine ? first : Document.GetLineByOffset(end);
            bool touched = !sameLine && end > last.Offset;
            bool joined = !sameLine && !touched && start > first.Offset;
            LineInfo lastInfo = sameLine ? firstInfo : (touched || joined ? Info(last) : null);
            if (lastInfo != null && !lastInfo.StateKnown) return false;
            if (touched && (lastInfo.Code || lastInfo.Delimiter || lastInfo.SetextUnderline > 0 || lastInfo.FenceLine)) return false;
            joined = joined && lastInfo.Text != null && lastInfo.Text.Length == last.Length &&
                !lastInfo.Code && !lastInfo.Delimiter && lastInfo.SetextUnderline == 0 && !lastInfo.FenceLine && !lastInfo.Table &&
                lastInfo.Heading == 0 && !lastInfo.Quote && lastInfo.List == null && !lastInfo.HtmlTagLine &&
                ClassifyRow(last, lastInfo) == StructuralRow.Text;
            bool table = firstInfo.Table || (touched && lastInfo.Table);
            if (table && multiline) return false;
            int widenedStart, widenedEnd;
            int tableCell = -1;
            if (table) {
                if (!sameLine || !firstInfo.Table || firstInfo.Cells == null) return false;
                if (!serializedCell && (inserted.IndexOf('|') >= 0 || inserted.EndsWith("\\", StringComparison.Ordinal))) return false;
                int cellStart = CellMarkerEdge(firstInfo, start - first.Offset, true);
                int cellEnd = CellMarkerEdge(firstInfo, end - first.Offset, false);
                if (!InCellEdges(firstInfo, cellStart, cellEnd)) return false;
                int owning = OwningCellAt(firstInfo.Cells, cellStart);
                if (owning >= 0) {
                    Cell cellSpan = firstInfo.Cells[owning];
                    int innerStart, innerEnd;
                    CellBounds(firstInfo.Cells, owning, out innerStart, out innerEnd);
                    bool closed = innerEnd < firstInfo.Text.Length && firstInfo.Text[innerEnd] == '|';
                    tableCell = owning;
                    if (closed && cellEnd == innerEnd && (cellEnd > cellSpan.End || (cellSpan.Start == cellSpan.End && innerEnd - innerStart >= 2))) {
                        char beforePipe = firstInfo.Text[innerEnd - 1];
                        if (beforePipe == ' ' || beforePipe == '\t') cellEnd = innerEnd - 1;
                    }
                    if (cellSpan.Start == cellSpan.End && cellStart < cellEnd) {
                        int caretStop = CellCaretStart(cellSpan);
                        if (cellStart < caretStop) cellStart = Math.Min(cellEnd, caretStop);
                    }
                    if (cellEnd <= cellStart) {
                        if (inserted.Length == 0) {
                            editStart = start; editLength = 0; editText = string.Empty; caret = start;
                            return true;
                        }
                        cellEnd = cellStart;
                    }
                }
                widenedStart = first.Offset + cellStart;
                widenedEnd = first.Offset + cellEnd;
            } else {
                widenedStart = Math.Max(0, Math.Min(start, WidenStart(start)));
                widenedEnd = Math.Min(Document.TextLength, Math.Max(end, WidenEnd(end)));
            }
            string firstText = firstInfo.Text;
            if (firstText == null || firstText.Length != first.Length) return false;
            if (touched && (lastInfo.Text == null || lastInfo.Text.Length != last.Length)) return false;
            int firstLength = first.Length;
            List<MarkdownInlineSpans.Span> spans = LineSpans(firstInfo);
            string text = firstText;
            int relativeStart = widenedStart - first.Offset, relativeEnd;
            if (sameLine) relativeEnd = widenedEnd - first.Offset;
            else if (touched || joined) {
                spans = MarkdownInlineSpans.Join(spans, LineSpans(lastInfo), firstLength);
                text = firstText + lastInfo.Text;
                relativeEnd = joined ? firstLength : firstLength + (widenedEnd - last.Offset);
            } else relativeEnd = firstLength;
            int relativeCaret;
            string result;
            if (multiline) {
                int lineBreak = inserted.IndexOfAny(new[] { '\r', '\n' });
                string newline = inserted[lineBreak] == '\r' && lineBreak + 1 < inserted.Length && inserted[lineBreak + 1] == '\n'
                    ? "\r\n" : inserted.Substring(lineBreak, 1);
                bool inCode = IsInsideCodeSpan(spans, relativeStart, relativeEnd);
                // The continuation belongs outside reopened markers, not in a standalone pasted block.
                string inlineText = structuralEnter ? newline : inserted;
                CommandResult plan = MainWindow.PlanSpanBalancedPaste(spans, text, 0, relativeStart, relativeEnd - relativeStart,
                    inlineText, newline, false, inCode, null);
                if (plan == null) {
                    if (!joined) {
                        editStart = widenedStart; editLength = widenedEnd - widenedStart; editText = inserted; caret = widenedStart + inserted.Length;
                        return true;
                    }
                    int tailStart = inlineText.LastIndexOfAny(new[] { '\r', '\n' }) + 1;
                    string prefix = firstText.Substring(0, relativeStart) + inlineText.Substring(0, tailStart);
                    result = prefix + MarkdownInlineSpans.Rebalance(LineSpans(lastInfo), lastInfo.Text, 0, 0, inlineText.Substring(tailStart), out relativeCaret);
                    relativeCaret += prefix.Length;
                } else {
                    SourceEdit edit = plan.Edits[0];
                    result = text.Substring(0, edit.Offset) + edit.Text + text.Substring(edit.Offset + edit.Length);
                    relativeCaret = plan.SelectionStart;
                }
                if (structuralEnter && inserted.Length > newline.Length) {
                    int split = result.IndexOf(newline, StringComparison.Ordinal);
                    if (split < 0) return false;
                    result = result.Insert(split + newline.Length, inserted.Substring(newline.Length));
                    relativeCaret += inserted.Length - newline.Length;
                }
            } else result = MarkdownInlineSpans.Rebalance(spans, text, relativeStart, relativeEnd, inserted, out relativeCaret, joined);
            if (tableCell >= 0) result = NormalizeEditedCell(firstInfo, tableCell, result, ref relativeCaret);
            string tail = touched || joined ? lastInfo.Text : (sameLine ? firstText : null);
            int oldEnd = touched || joined ? last.EndOffset : (sameLine ? first.EndOffset : widenedEnd);
            var planEdit = MarkdownInlineSpans.PlanMinimalRepair(firstText, tail, oldEnd - first.Offset, result, relativeCaret);
            SourceEdit minimal = planEdit.Edits[0];
            editStart = first.Offset + minimal.Offset;
            editLength = minimal.Length;
            editText = minimal.Text;
            caret = first.Offset + planEdit.SelectionStart;
            return true;
        }
        static string NormalizeEditedCell(LineInfo info, int cell, string result, ref int caret) {
            int left, right;
            CellBounds(info.Cells, cell, out left, out right);
            int newRight = right + result.Length - info.Text.Length;
            if (newRight < left || newRight > result.Length) return result;
            string slice = result.Substring(left, newRight - left);
            int local = Math.Max(0, Math.Min(slice.Length, caret - left));
            string normalized = MarkdownTableCommands.NormalizeCellResult(info.Text, left, right, slice, ref local);
            if (slice == normalized) return result;
            if (caret >= left && caret <= newRight) caret = left + local;
            else if (caret > newRight) caret += normalized.Length - slice.Length;
            return result.Substring(0, left) + normalized + result.Substring(newRight);
        }
        static int CellMarkerEdge(LineInfo info, int relative, bool toStart) {
            foreach (Replacement run in info.Replacements) {
                if (run.Kind != ReplacementKind.Hidden || run.Prefix || run.Length <= 0) continue;
                if (!InsideTableCell(info, run)) continue;
                if (relative > run.Start && relative < run.Start + run.Length) return toStart ? run.Start : run.Start + run.Length;
            }
            return relative;
        }
        bool InsertAfterEndedRun(int at, string text, out int caret) {
            caret = at;
            if (at <= 0 || Document.GetCharAt(at - 1) != '_') return false;
            int editStart, editLength;
            string editText;
            if (!PlanInsertRepair(at, text, out editStart, out editLength, out editText, out caret, true)) return false;
            Document.Replace(editStart, editLength, editText);
            return true;
        }
        internal bool PlanInsertRepair(int at, string inserted, out int editStart, out int editLength, out string editText, out int caret, bool endedRun = false) {
            editStart = at; editLength = 0; editText = string.Empty; caret = at;
            if (disposed || (!Options.HideMarkers && !endedRun) || Options.Busy || Document == null) return false;
            if (string.IsNullOrEmpty(inserted) || at < 0 || at > Document.TextLength) return false;
            if (inserted.IndexOf('\n') >= 0 || inserted.IndexOf('\r') >= 0) return false;
            DocumentLine line = Document.GetLineByOffset(at);
            LineInfo info = Info(line);
            if (!info.StateKnown || info.Code || info.Delimiter || info.SetextUnderline > 0 || info.FenceLine) return false;
            string text = info.Text;
            if (text == null || text.Length != line.Length) return false;
            var plan = MarkdownInlineSpans.PlanUnderscoreInsertion(LineSpans(info), text, at - line.Offset, inserted);
            if (plan == null) return false;
            SourceEdit edit = plan.Edits[0];
            editStart = line.Offset + edit.Offset;
            editLength = edit.Length;
            editText = edit.Text;
            caret = line.Offset + plan.SelectionStart;
            return true;
        }
        internal bool RebalanceSelection(string inserted, bool typed, bool copyFirst) {
            bool unusedCopyFailed;
            return RebalanceSelection(inserted, typed, copyFirst, false, out unusedCopyFailed);
        }
        bool RebalanceSelection(string inserted, bool typed, bool copyFirst, bool deleting, out bool copyFailed) {
            copyFailed = false;
            if (disposed || Options.Busy || IsReadOnlySurface || Editor.Document != Document) return false;
            var selection = Editor.TextArea.Selection;
            if (selection == null || selection.IsEmpty || selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return false;
            ISegment segment = selection.SurroundingSegment;
            if (segment == null || segment.Length <= 0) return false;
            int editStart, editLength, caret;
            string editText;
            if (!PlanSelectionReplace(segment.Offset, segment.EndOffset, inserted, deleting, out editStart, out editLength, out editText, out caret)) return false;
            if (StructureGate(editStart, editLength, editText) || (copyFirst && !TryCopyForCut())) { copyFailed = true; return false; }
            bool guarded = false;
            if (!tableCaretGuarded && Info(Document.GetLineByOffset(Math.Min(editStart, Document.TextLength))).Table) {
                tableCaretGuarded = true;
                guarded = true;
            }
            try {
                using (Document.RunUpdate()) {
                    if (editLength > 0 || editText.Length > 0) Document.Replace(editStart, editLength, editText);
                    int placed = Math.Max(0, Math.Min(caret, Document.TextLength));
                    Editor.TextArea.Caret.Offset = placed;
                    if (Editor.TextArea.Selection != null && !Editor.TextArea.Selection.IsEmpty)
                        Editor.TextArea.Selection = ICSharpCode.AvalonEdit.Editing.Selection.Create(Editor.TextArea, placed, placed);
                }
            } finally {
                if (guarded) tableCaretGuarded = false;
            }
            NormalizeTableCaret();
            if (typed) Editor.EndTypingRun();
            SafeBringCaretToView(Editor.TextArea);
            return true;
        }
        internal bool WidenMoveRange(int start,int length,out int from,out int to) {
            from=start; to=start+length;
            if (disposed || !Options.HideMarkers || Options.Busy) return false;
            if (Document==null || start<0 || length<=0 || start+length>Document.TextLength) return false;
            if (Editor.TextArea.Selection is ICSharpCode.AvalonEdit.Editing.RectangleSelection) return false;
            bool grew=false;
            int a,b;
            if (WidenMarkerPairs(from,to,out a,out b)) { from=a; to=b; grew=true; }
            DocumentLine firstLine=Document.GetLineByOffset(from);
            DocumentLine lastLine=Document.GetLineByOffset(Math.Min(to,Document.TextLength));
            if (to>from && to==lastLine.Offset && lastLine.PreviousLine!=null) lastLine=lastLine.PreviousLine;
            if (Object.ReferenceEquals(firstLine,lastLine)) {
                LineInfo info=Info(firstLine);
                for (int pass=0;pass<8;pass++) {
                    if (!EmptyPairAround(info,firstLine,from,to,out a,out b)) break;
                    from=a; to=b; grew=true;
                }
                if (!info.Table && OnlyVisibleTextRange(info,firstLine,from,to,out a,out b)) { from=a; to=b; grew=true; }
            }
            return grew;
        }
        int WidenStart(int offset) {
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            int relative = offset - line.Offset;
            if (Options.HideMarkers && info.HtmlTagLine && Raw(line)) return offset;
            if (info.Table || info.Delimiter) return offset;
            if (info.LeadEnd > 0 && relative > 0 && relative < info.LeadEnd) return line.Offset;
            Replacement? marker = MarkerAt(info, relative);
            return marker.HasValue ? line.Offset + marker.Value.Start : offset;
        }
        int WidenEnd(int offset) {
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            int relative = offset - line.Offset;
            if (Options.HideMarkers && info.HtmlTagLine && Raw(line)) return offset;
            if (info.Table || info.Delimiter) return offset;
            if (info.LeadEnd > 0 && relative > 0 && relative < info.LeadEnd) return line.Offset + info.LeadEnd;
            Replacement? marker = MarkerAt(info, relative);
            return marker.HasValue ? line.Offset + marker.Value.Start + marker.Value.Length : offset;
        }
        static Replacement? MarkerAt(LineInfo info, int relative) {
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length <= 0) continue;
                if (relative > replacement.Start && relative < replacement.Start + replacement.Length) return replacement;
            }
            return null;
        }
        bool WidenMarkerPairs(int start,int end,out int from,out int to) {
            return WidenMarkerPairs(start,end,false,out from,out to);
        }
        bool WidenMarkerPairs(int start,int end,bool allowTable,out int from,out int to) {
            from=start; to=end;
            bool grew=false;
            if (Document==null || start<0 || end<=start || end>Document.TextLength) return false;
            DocumentLine firstLine=Document.GetLineByOffset(from);
            DocumentLine lastLine=Document.GetLineByOffset(Math.Min(to,Document.TextLength));
            if (to>from && to==lastLine.Offset && lastLine.PreviousLine!=null) lastLine=lastLine.PreviousLine;
            for (int pass=0;pass<8;pass++) {
                bool passGrew=WidenPairsOn(Info(firstLine),firstLine,allowTable,ref from,ref to);
                if (!Object.ReferenceEquals(lastLine,firstLine)) passGrew|=WidenPairsOn(Info(lastLine),lastLine,allowTable,ref from,ref to);
                if (!passGrew) break;
                grew=true;
            }
            return grew;
        }
        bool WidenPairsOn(LineInfo info,DocumentLine line,bool allowTable,ref int from,ref int to) {
            if (info.Code || info.Delimiter || info.SetextUnderline>0) return false;
            if (info.Table && !allowTable) return false;
            bool grew=false;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind!=ReplacementKind.Hidden || marker.Length<=0 || marker.Prefix) continue;
                int markerStart=line.Offset+marker.Start, markerEnd=markerStart+marker.Length;
                if (from>=markerEnd || to<=markerStart) continue;
                int pair=PartnerMarkerAny(info,marker);
                if (pair<0) continue;
                Replacement other=info.Replacements[pair];
                int pairStart=line.Offset+other.Start, pairEnd=pairStart+other.Length;
                if (from<=pairStart && to>=pairEnd && from<=markerStart && to>=markerEnd) continue;
                int nextFrom=Math.Min(from,Math.Min(markerStart,pairStart));
                int nextTo=Math.Max(to,Math.Max(markerEnd,pairEnd));
                if (nextFrom<from || nextTo>to) { from=nextFrom;to=nextTo;grew=true; }
            }
            return grew;
        }
        static int PartnerMarkerAny(LineInfo info,Replacement marker) {
            int pair=PartnerMarker(info,marker,true);
            return pair>=0 ? pair : PartnerMarker(info,marker,false);
        }
        internal static int LeadRelative(LineInfo info, int relative) {
            int lead = info.LeadEnd;
            if (lead <= 0 || relative <= lead) return relative;
            int end = lead;
            while (true) {
                int grown = end;
                foreach (Replacement replacement in info.Replacements) {
                    if (replacement.Length <= 0 || replacement.Prefix || replacement.Kind != ReplacementKind.Hidden) continue;
                    if (replacement.Start > end || replacement.Start + replacement.Length <= end) continue;
                    grown = replacement.Start + replacement.Length;
                    break;
                }
                if (grown == end) break;
                end = grown;
            }
            return relative <= end ? lead : relative;
        }
        bool HiddenUnitDelete(bool back) {
            int offset = Editor.CaretOffset;
            if (offset < 0 || offset > Document.TextLength) return false;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            if (info.Code || info.Delimiter || info.SetextUnderline > 0 || info.Toc || info.HtmlTagLine) return false;
            if (info.Table && (info.Cells == null || info.Cells.Count == 0)) return false;
            int relative = offset - line.Offset;
            if (back) relative = LeadRelative(info, relative);
            int at = -1;
            for (int i = 0; i < info.Replacements.Count; i++) {
                Replacement candidate = info.Replacements[i];
                if (candidate.Length <= 0) continue;
                if (back ? candidate.Start + candidate.Length == relative : candidate.Start == relative) {
                    at = i;
                    if (!back) break;
                }
            }
            if (at < 0) return false;
            Replacement marker = info.Replacements[at];
            if (info.Table) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Prefix || marker.Length <= 0) return false;
                if (!InCellEdges(info, marker.Start, marker.Start + marker.Length)) return false;
                if (!PairedMarker(LineSpans(info), marker)) return false;
            }
            var ranges = new List<Cell>();
            if (marker.Start < info.LeadEnd) ranges.Add(new Cell { Start=0, End=info.LeadEnd });
            else {
                LinkPart link = LinkAround(info, marker);
                bool linkUnit = link != null && ((link.Url != null && link.Url.StartsWith("#^", StringComparison.Ordinal)) ||
                    (link.Start >= 0 && link.Start < info.Text.Length && info.Text[link.Start] == '<'));
                if (link != null && !linkUnit && (marker.Start == link.Start || marker.Start + marker.Length == link.Start + link.Length)) return false;
                if (linkUnit) AddLinkRanges(info, link, ranges);
                else {
                    ranges.Add(new Cell { Start=marker.Start, End=marker.Start + marker.Length });
                    int pair = marker.Start < info.Text.Length && info.Text[marker.Start] == '<'
                        ? TagPairPartner(info, marker)
                        : PartnerMarkerAny(info, marker);
                    if (pair >= 0) ranges.Add(new Cell { Start=info.Replacements[pair].Start, End=info.Replacements[pair].Start + info.Replacements[pair].Length });
                    else if (info.Table) return false;
                }
            }
            if (ranges.Count == 0) return false;
            ApplyUnitDelete(line, ranges);
            return true;
        }
        static LinkPart LinkAround(LineInfo info, Replacement marker) {
            if (info.Links == null) return null;
            foreach (LinkPart link in info.Links) {
                if (marker.Start >= link.Start && marker.Start + marker.Length <= link.Start + link.Length) return link;
            }
            return null;
        }
        static void AddLinkRanges(LineInfo info, LinkPart link, List<Cell> ranges) {
            if (link.Url != null && link.Url.StartsWith("#^", StringComparison.Ordinal)) {
                ranges.Add(new Cell { Start=link.Start, End=link.Start + link.Length });
                return;
            }
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Length <= 0 || replacement.Kind != ReplacementKind.Hidden) continue;
                if (replacement.Start < link.Start || replacement.Start + replacement.Length > link.Start + link.Length) continue;
                ranges.Add(new Cell { Start=replacement.Start, End=replacement.Start + replacement.Length });
            }
        }
        static int PartnerMarker(LineInfo info, Replacement marker, bool back) {
            if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0) return -1;
            bool tag = marker.Start >= 0 && marker.Start < info.Text.Length && info.Text[marker.Start] == '<';
            if (tag) return TagPartner(info, marker, back);
            if (marker.Length > 4) return -1;
            int end = marker.Start + marker.Length;
            for (int i = 0; i < info.Styles.Count; i++) {
                StyledPart part = info.Styles[i];
                bool styled = (part.Style & (Style.Bold | Style.Italic | Style.Strike | Style.Code | Style.Highlight)) != 0 ||
                    part.Color != null || part.Size > 0 || part.SizeEm > 0;
                if (!styled) continue;
                if (back) {
                    if (part.Start != end) continue;
                    int close = part.Start + part.Length;
                    for (int k = 0; k < info.Replacements.Count; k++) {
                        Replacement candidate = info.Replacements[k];
                        if (candidate.Kind != ReplacementKind.Hidden || candidate.Start != close) continue;
                        if (candidate.Length != marker.Length) continue;
                        if (tag && !(candidate.Start + 1 < info.Text.Length && info.Text[candidate.Start + 1] == '/')) continue;
                        return k;
                    }
                } else {
                    if (part.Start + part.Length != marker.Start) continue;
                    for (int k = 0; k < info.Replacements.Count; k++) {
                        Replacement candidate = info.Replacements[k];
                        if (candidate.Kind != ReplacementKind.Hidden) continue;
                        if (candidate.Start + candidate.Length != part.Start || candidate.Length != marker.Length) continue;
                        if (tag && !(candidate.Start + 1 < info.Text.Length && info.Text[candidate.Start + 1] == '/')) continue;
                        return k;
                    }
                }
            }
            return -1;
        }
        internal static Replacement? PairOf(LineInfo info, Replacement marker, bool back) {
            int index = PartnerMarker(info, marker, back);
            return index >= 0 && index < info.Replacements.Count ? (Replacement?)info.Replacements[index] : null;
        }
        static bool MatchesTagRun(string text, Replacement run, bool closing, string name) {
            if (closing) {
                return run.Start + 2 + name.Length < text.Length &&
                    text[run.Start + 2 + name.Length] == '>' &&
                    run.Length == name.Length + 3;
            }
            if (run.Start + 1 + name.Length >= text.Length) return false;
            char next = text[run.Start + 1 + name.Length];
            if (next != ' ' && next != '\t' && next != '>') return false;
            if (text[run.Start + run.Length - 1] != '>') return false;
            return next != '>' || run.Length == name.Length + 2;
        }
        static int TagPartner(LineInfo info, Replacement marker, bool back) {
            string text = info.Text;
            if (marker.Start < 0 || marker.Start + 1 >= text.Length || text[marker.Start] != '<') return -1;
            bool closing = text[marker.Start + 1] == '/';
            if (closing == back) return -1;
            string name = TagNameAt(text, marker.Start + (closing ? 2 : 1));
            if (name == null) return -1;
            if (!MatchesTagRun(text, marker, closing, name)) return -1;
            int depth = 0;
            int step = back ? 1 : -1;
            for (int i = back ? 0 : info.Replacements.Count - 1; i >= 0 && i < info.Replacements.Count; i += step) {
                Replacement candidate = info.Replacements[i];
                if (candidate.Kind != ReplacementKind.Hidden || candidate.Length <= 0) continue;
                if (back ? candidate.Start <= marker.Start : candidate.Start >= marker.Start) continue;
                if (candidate.Start + 1 >= text.Length || text[candidate.Start] != '<') continue;
                bool candidateClosing = text[candidate.Start + 1] == '/';
                string candidateName = TagNameAt(text, candidate.Start + (candidateClosing ? 2 : 1));
                if (candidateName == null || String.Compare(candidateName, name, StringComparison.OrdinalIgnoreCase) != 0) continue;
                if (!MatchesTagRun(text, candidate, candidateClosing, candidateName)) continue;
                if (back) {
                    if (!candidateClosing) { depth++; continue; }
                    if (depth == 0) return i;
                    depth--;
                } else {
                    if (candidateClosing) { depth++; continue; }
                    if (depth == 0) return i;
                    depth--;
                }
            }
            return -1;
        }
        static int TagPairPartner(LineInfo info, Replacement marker) {
            int pair = PartnerMarker(info, marker, true);
            return pair >= 0 ? pair : PartnerMarker(info, marker, false);
        }
        static string TagNameAt(string text, int start) {
            int end = start;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '-')) end++;
            return end > start ? text.Substring(start, end - start) : null;
        }
        static bool EmptyPairAt(LineInfo info, int relative) {
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                if (marker.Start + marker.Length != relative) continue;
                int pair = PartnerMarker(info, marker, true);
                if (pair >= 0 && info.Replacements[pair].Start == relative) return true;
                pair = PartnerMarker(info, marker, false);
                if (pair >= 0 && info.Replacements[pair].Start + info.Replacements[pair].Length == marker.Start) return true;
            }
            return false;
        }
        internal static int HiddenCloseInside(LineInfo info, int relative) {
            int start, end;
            return HiddenCloseRun(info, relative, out start, out end) ? start : -1;
        }
        internal static bool HiddenCloseRun(LineInfo info, int relative, out int start, out int end) {
            start = -1; end = -1;
            if (info == null || relative <= 0 || relative > info.Text.Length) return false;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                int markerEnd = marker.Start + marker.Length;
                if (marker.Start > relative || markerEnd < relative) continue;
                if (!HiddenCloser(info, marker)) continue;
                if (start < 0 || marker.Start < start) start = marker.Start;
                if (markerEnd > end) end = markerEnd;
            }
            if (start < 0) return false;
            for (int pass = 0; pass < 8 && end < info.Text.Length; pass++) {
                int next = -1;
                foreach (Replacement marker in info.Replacements) {
                    if (marker.Start != end || !HiddenCloser(info, marker)) continue;
                    if (marker.Start + marker.Length > next) next = marker.Start + marker.Length;
                }
                if (next <= end) break;
                end = next;
            }
            for (int pass = 0; pass < 8; pass++) {
                int next = -1;
                foreach (Replacement marker in info.Replacements) {
                    if (!HiddenCloser(info, marker) || marker.Start + marker.Length != start) continue;
                    if (next < 0 || marker.Start < next) next = marker.Start;
                }
                if (next < 0 || next >= start) break;
                start = next;
            }
            foreach (Replacement marker in info.Replacements)
                if (marker.Start + marker.Length == start && CodePad(info, marker)) { start = marker.Start; break; }
            return true;
        }
        static int ClosedRunTypingEnd(LineInfo info, int start, int end) {
            if (info == null || start < 0 || end <= start || end > info.Text.Length) return -1;
            int emphasis = -1, tag = -1;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                int markerEnd = marker.Start + marker.Length;
                if (marker.Start < start || markerEnd > end) continue;
                if (!HiddenCloser(info, marker)) continue;
                char first = info.Text[marker.Start];
                if (first == '`') continue;
                if (first == '<') { if (markerEnd > tag) tag = markerEnd; }
                else if (markerEnd > emphasis) emphasis = markerEnd;
            }
            return emphasis >= 0 ? emphasis : tag;
        }
        static int TypingInsideTarget(LineInfo info, int start, int end, int relative, bool stepOverCode) {
            int at = start;
            if (!stepOverCode || relative != end) return at;
            while (at < end) {
                Replacement marker = MarkerStarting(info, at);
                if (marker.Length <= 0 || (info.Text[marker.Start] != '`' && !CodePad(info, marker))) break;
                at = marker.Start + marker.Length;
            }
            return at;
        }
        static int LiteralRunCloserSpot(LineInfo info, int relative, string typed) {
            if (info == null || info.Code || info.Rule || info.Delimiter || info.FenceLine || info.SetextUnderline > 0) return -1;
            string text = info.Text;
            if (text == null || relative <= 0 || relative >= text.Length) return -1;
            char c = text[relative];
            if ((c != '*' && c != '_' && c != '~' && c != '=') || text[relative - 1] != c) return -1;
            if (typed != null && typed.IndexOf(c) >= 0) return -1;
            int runStart = relative - 1;
            while (runStart > 0 && text[runStart - 1] == c) runStart--;
            if (runStart > 0 && text[runStart - 1] == '\\') return -1;
            int runEnd = relative + 1;
            while (runEnd < text.Length && text[runEnd] == c) runEnd++;
            int next = -1;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                if (marker.Start < relative || marker.Start + marker.Length > runEnd) continue;
                if (!HiddenCloser(info, marker)) continue;
                if (next < 0 || marker.Start < next) next = marker.Start;
            }
            if (next < 0) return -1;
            int start, end;
            if (!HiddenCloseRun(info, next, out start, out end) || start < relative) return -1;
            return TypingInsideTarget(info, start, end, next, false);
        }
        static bool InsideCloserMarker(LineInfo info, int relative) {
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 1 || marker.Prefix) continue;
                if (relative <= marker.Start || relative >= marker.Start + marker.Length) continue;
                if (HiddenCloser(info, marker)) return true;
            }
            return false;
        }
        internal static bool HiddenOpenRun(LineInfo info, int relative, out int start, out int end) {
            start = -1; end = -1;
            if (info == null || relative < 0 || relative > info.Text.Length) return false;
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                int markerEnd = marker.Start + marker.Length;
                if (marker.Start > relative || markerEnd < relative) continue;
                if (!HiddenOpener(info, marker)) continue;
                if (start < 0 || marker.Start < start) start = marker.Start;
                if (markerEnd > end) end = markerEnd;
            }
            if (start < 0) return false;
            for (int pass = 0; pass < 8 && start > 0; pass++) {
                int next = -1;
                foreach (Replacement marker in info.Replacements) {
                    if (!HiddenOpener(info, marker) || marker.Start + marker.Length != start) continue;
                    if (next < 0 || marker.Start < next) next = marker.Start;
                }
                if (next < 0 || next >= start) break;
                start = next;
            }
            for (int pass = 0; pass < 8 && end < info.Text.Length; pass++) {
                int next = -1;
                foreach (Replacement marker in info.Replacements) {
                    if (marker.Start != end || !HiddenOpener(info, marker)) continue;
                    if (marker.Start + marker.Length > next) next = marker.Start + marker.Length;
                }
                if (next <= end) break;
                end = next;
            }
            return true;
        }
        static int LiteralMarkerRunStart(LineInfo info, int relative) {
            if (info == null || info.Code || info.Rule || info.Delimiter || info.FenceLine || info.SetextUnderline > 0) return -1;
            string text = info.Text;
            if (relative <= 0 || relative >= text.Length) return -1;
            char c = text[relative];
            if ((c != '*' && c != '_' && c != '~' && c != '=') || text[relative - 1] != c) return -1;
            int start = relative - 1;
            while (start > 0 && text[start - 1] == c) start--;
            if (start > 0 && text[start - 1] == '\\') return -1;
            foreach (StyledPart part in info.Styles) {
                if ((part.Style & Style.Code) != 0 && relative > part.Start && relative < part.Start + part.Length) return -1;
            }
            return start;
        }
        static Replacement HiddenOpenerMarkerAt(LineInfo info, int relative) {
            if (info == null || relative <= 0 || relative >= info.Text.Length) return new Replacement();
            foreach (Replacement marker in info.Replacements) {
                if (marker.Kind != ReplacementKind.Hidden || marker.Length <= 0 || marker.Prefix) continue;
                if (relative <= marker.Start || relative >= marker.Start + marker.Length) continue;
                if (!HiddenOpener(info, marker) || IsTagMarker(info, marker)) continue;
                return marker;
            }
            return new Replacement();
        }
        static int ClosePairEnd(LineInfo info, int start, int end) {
            int at = start;
            while (at < end) {
                Replacement marker = MarkerStarting(info, at);
                if (marker.Length <= 0 || IsTagMarker(info, marker)) break;
                at = marker.Start + marker.Length;
            }
            return at;
        }
        static int OpenPairStart(LineInfo info, int start, int end) {
            int at = end;
            while (at > start) {
                Replacement marker = MarkerEnding(info, at);
                if (marker.Length <= 0 || IsTagMarker(info, marker)) break;
                at = marker.Start;
            }
            return at;
        }
        static bool IsTagMarker(LineInfo info, Replacement marker) {
            return marker.Start >= 0 && marker.Start < info.Text.Length && info.Text[marker.Start] == '<';
        }
        static bool IsEmphasisFlankingMarker(LineInfo info, Replacement marker) {
            if (marker.Length <= 0 || marker.Start < 0 || marker.Start >= info.Text.Length) return false;
            char c = info.Text[marker.Start];
            return c == '*' || c == '_' || c == '~' || c == '=';
        }
        static bool CodePad(LineInfo info, Replacement marker) {
            if (marker.Kind != ReplacementKind.Hidden || marker.Length != 1 || marker.Prefix) return false;
            string text = info.Text;
            if (marker.Start < 0 || marker.Start >= text.Length || text[marker.Start] != ' ') return false;
            foreach (Replacement other in info.Replacements) {
                if (other.Kind != ReplacementKind.Hidden || other.Length <= 0 || other.Start < 0 || other.Start >= text.Length || text[other.Start] != '`') continue;
                if (other.Start == marker.Start + 1 || other.Start + other.Length == marker.Start) return true;
            }
            return false;
        }
        static bool HiddenCloser(LineInfo info, Replacement marker) {
            return marker.Kind == ReplacementKind.Hidden && marker.Length > 0 && !marker.Prefix && PartnerMarker(info, marker, false) >= 0;
        }
        static bool HiddenOpener(LineInfo info, Replacement marker) {
            return marker.Kind == ReplacementKind.Hidden && marker.Length > 0 && !marker.Prefix && PartnerMarker(info, marker, true) >= 0;
        }
        static Replacement MarkerStarting(LineInfo info, int relative) {
            foreach (Replacement marker in info.Replacements)
                if (marker.Start == relative && HiddenCloser(info, marker)) return marker;
            return new Replacement();
        }
        static Replacement MarkerEnding(LineInfo info, int relative) {
            Replacement found = new Replacement();
            foreach (Replacement marker in info.Replacements) {
                if (marker.Start + marker.Length != relative || !HiddenOpener(info, marker)) continue;
                if (found.Length <= 0 || marker.Start > found.Start) found = marker;
            }
            return found;
        }
        void ApplyUnitDelete(DocumentLine line, List<Cell> ranges) {
            ranges.Sort(delegate(Cell a, Cell b) { return a.Start.CompareTo(b.Start); });
            var merged = new List<Cell>();
            foreach (Cell range in ranges) {
                if (range.End <= range.Start) continue;
                if (merged.Count > 0 && range.Start <= merged[merged.Count - 1].End) {
                    Cell last = merged[merged.Count - 1];
                    if (range.End > last.End) { last.End = range.End; merged[merged.Count - 1] = last; }
                    continue;
                }
                merged.Add(range);
            }
            if (merged.Count == 0) return;
            if (merged.Count == 1 && GuardEmptyCellDelete(line, Info(line), merged[0].Start, merged[0].End) != GuardOutcome.PassThrough) return;
            int lineOffset = line.Offset;
            var plan = new List<SourceEdit>(merged.Count);
            foreach (Cell range in merged) plan.Add(new SourceEdit(lineOffset + range.Start, range.End - range.Start, string.Empty));
            if (StructureGate(plan)) return;
            int caret = lineOffset + merged[0].Start;
            Document.BeginUpdate();
            try {
                for (int i = merged.Count - 1; i >= 0; i--) Document.Remove(lineOffset + merged[i].Start, merged[i].End - merged[i].Start);
            } finally { Document.EndUpdate(); }
            int limit = Document.GetLineByOffset(Math.Min(caret, Document.TextLength)).EndOffset;
            Editor.TextArea.Caret.Offset = Math.Max(0, Math.Min(caret, limit));
        }
        void TextAreaKeyInput(object sender, EventArgs e) {
            if (disposed) return;
            if (frozen) {
                if (Mouse.LeftButton == MouseButtonState.Pressed) return;
                if (releaseTimer != null) releaseTimer.Stop();
                ResumePress();
            }
            FinishInputLayout();
        }
        void ResumePress() {
            if (disposed || !frozen) return;
            frozen = false;
            pressFromMouse = false;
            ApplyActiveChange();
        }
        internal void BeginPress() {
            if (disposed) return;
            if (releaseTimer != null) releaseTimer.Stop();
            frozen = true;
            pressFromMouse = Mouse.LeftButton == MouseButtonState.Pressed;
        }
        internal void EndPress() {
            if (disposed || !frozen) return;
            frozen = false;
            pressFromMouse = false;
            ApplyActiveChange();
        }
        CheckBox CheckboxAt(MouseButtonEventArgs e) {
            DependencyObject node = (e.OriginalSource != null ? e.OriginalSource : e.Source) as DependencyObject;
            while (node != null && node != View) {
                CheckBox box = node as CheckBox;
                if (box != null) return box;
                node = ParentOf(node);
            }
            return null;
        }
        bool TryCheckbox(MouseButtonEventArgs e) {
            CheckBox box = CheckboxAt(e);
            if (box == null) return false;
            TaskTag tag = box.Tag as TaskTag;
            if (tag != null && !tag.Line.IsDeleted) ToggleTask(tag.Line, tag.Column);
            return true;
        }
        static DependencyObject ParentOf(DependencyObject node) {
            try { return VisualTreeHelper.GetParent(node); }
            catch (InvalidOperationException) { return null; }
        }
        bool LinkPressAt(MouseButtonEventArgs e, out int offset) {
            offset = -1;
            bool readOnly = Options.ReadOnly || Editor.IsReadOnly;
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (!readOnly && !ctrl) return false;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return false;
            if (LinkActivated == null) return false;
            offset = LinkHitOffset(e.GetPosition(View));
            return offset >= 0 && LinkAt(offset) != null;
        }
        internal int LinkHitOffset(Point point) {
            Point documentPoint = point + View.ScrollOffset;
            if (!View.VisualLinesValid) return -1;
            VisualLine visual = View.GetVisualLineFromVisualTop(documentPoint.Y);
            if (visual == null || visual.IsDisposed || documentPoint.Y < visual.VisualTop || documentPoint.Y >= visual.VisualTop + visual.Height) return -1;
            foreach (VisualLineElement element in visual.Elements) {
                if (!(element is BackrefElement)) continue;
                DocumentLine line = Document.GetLineByOffset(visual.FirstDocumentLine.Offset + element.RelativeTextOffset);
                if (Raw(line)) continue;
                TextLine row = visual.GetTextLine(element.VisualColumn);
                double left = visual.GetTextLineVisualXPosition(row, element.VisualColumn);
                double right = visual.GetTextLineVisualXPosition(row, element.VisualColumn + element.VisualLength);
                double top = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineTop);
                double bottom = visual.GetTextLineVisualYPosition(row, VisualYPosition.LineBottom);
                if (documentPoint.X >= Math.Min(left, right) && documentPoint.X < Math.Max(left, right) &&
                    documentPoint.Y >= top && documentPoint.Y < bottom) return line.EndOffset;
            }
            ICSharpCode.AvalonEdit.TextViewPosition? hit = View.GetPositionFloor(documentPoint);
            if (!hit.HasValue) return -1;
            int offset = Document.GetOffset(hit.Value.Location);
            DocumentLine hitLine = Document.GetLineByOffset(offset);
            LineInfo info = Info(hitLine);
            if (info.Links != null) foreach (LinkPart link in info.Links)
                if (link.Length == 0 && hitLine.Offset + link.Start == offset) return -1;
            return offset;
        }
        bool TryLink(MouseButtonEventArgs e) {
            int offset;
            if (!LinkPressAt(e, out offset)) return false;
            return ActivateLinkAt(offset, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        }
        internal bool PressClaimed(MouseButtonEventArgs e) {
            if (disposed || e.Handled) return false;
            if (CheckboxAt(e) != null) return true;
            int entry;
            if (TocEntryAt(e.GetPosition(View), out entry)) return true;
            DetailsFold.Block details;
            if (DetailsHit(e.GetPosition(View), out details)) return true;
            int offset;
            return LinkPressAt(e, out offset);
        }
        internal bool TocEntryAt(Point point, out int entry) {
            entry = -1;
            if (disposed || Options.Busy || !View.VisualLinesValid) return false;
            TocData data = Toc;
            if (data == null || data.Entries == null || !Object.ReferenceEquals(data.Document, Document)) return false;
            Point documentPoint = point + View.ScrollOffset;
            VisualLine line = View.GetVisualLineFromVisualTop(documentPoint.Y);
            if (line == null || line.IsDisposed) return false;
            foreach (VisualLineElement element in line.Elements) {
                TocElement toc = element as TocElement;
                if (toc == null) continue;
                entry = toc.RowAt(line, documentPoint);
                return entry >= 0 && entry < data.Entries.Length;
            }
            return false;
        }
        internal bool TryTocPress(MouseButtonEventArgs e) {
            int entry;
            if (!TocEntryAt(e.GetPosition(View), out entry)) return false;
            TocData data = Toc; Action<int> handler = TocJump;
            if (data == null || handler == null) return false;
            int offset = data.Version.MoveOffsetTo(Document.Version, data.Entries[entry].Offset);
            handler(Math.Max(0, Math.Min(offset, Document.TextLength)));
            return true;
        }
        internal bool ActivateLinkAt(int offset, bool ctrl) {
            if (disposed) return false;
            bool readOnly = Options.ReadOnly || Editor.IsReadOnly;
            if (!readOnly && !ctrl) return false;
            Action<string> handler = LinkActivated;
            if (handler == null) return false;
            string url = LinkAt(offset);
            if (url == null) return false;
            if (url.StartsWith("#ref:", StringComparison.Ordinal)) {
                SelectFootnoteReference(url.Substring(5));
                return true;
            }
            handler(url);
            return true;
        }
        void SelectFootnoteReference(string id) {
            ResolveDefinition(id, true, true, delegate(int offset) {
                int length = Math.Min(Document.TextLength - offset, id.Length + 3);
                Editor.Select(offset, length);
                SafeBringCaretToView(Editor.TextArea);
            });
        }
        internal void ResolveDefinition(string id, bool note, Action<int> completed) {
            ResolveDefinition(id, note, false, completed);
        }
        void ResolveDefinition(string id, bool note, bool back, Action<int> completed) {
            if (!note && id != null) id = ReferenceTable.LinkId(id);
            if (disposed || Editor.Document != Document || String.IsNullOrEmpty(id) || completed == null) return;
            ClearPendingFootnote();
            pendingFootnoteId = id; pendingFootnoteNote = note; pendingFootnoteReturn = back;
            pendingFootnoteCompleted = completed; pendingFootnoteVersion = Document.Version;
            pendingFootnoteCaret = Editor.TextArea.Caret.Offset;
            pendingFootnoteSelectionStart = Editor.SelectionStart; pendingFootnoteSelectionLength = Editor.SelectionLength;
            var map = CurrentFootnotes();
            if (map == null) {
                Editor.TextArea.Caret.PositionChanged += PendingFootnoteNavigation;
                Editor.TextArea.SelectionChanged += PendingFootnoteNavigation;
                return;
            }
            CompletePendingFootnote(map);
        }
        void CompletePendingFootnote(Dictionary<string,FootnoteEntry> map) {
            string id = pendingFootnoteId;
            bool note = pendingFootnoteNote, back = pendingFootnoteReturn;
            Action<int> completed = pendingFootnoteCompleted;
            bool unchanged = !disposed && Editor.Document == Document && Object.ReferenceEquals(pendingFootnoteVersion, Document.Version) &&
                Editor.TextArea.Caret.Offset == pendingFootnoteCaret && Editor.SelectionStart == pendingFootnoteSelectionStart &&
                Editor.SelectionLength == pendingFootnoteSelectionLength;
            ClearPendingFootnote();
            FootnoteEntry entry;
            if (!unchanged || id == null || completed == null || !map.TryGetValue(id, out entry)) return;
            if (back) {
                if (entry.FirstReference >= 0 && entry.FirstReference <= Document.TextLength) completed(entry.FirstReference);
                return;
            }
            int number = note ? entry.LineNumber : entry.LinkLineNumber;
            if (number > 0 && number <= Document.LineCount) completed(Document.GetLineByNumber(number).Offset);
        }
        void PendingFootnoteNavigation(object sender, EventArgs e) {
            ClearPendingFootnote();
        }
        void ClearPendingFootnote() {
            Editor.TextArea.Caret.PositionChanged -= PendingFootnoteNavigation;
            Editor.TextArea.SelectionChanged -= PendingFootnoteNavigation;
            pendingFootnoteId = null; pendingFootnoteVersion = null; pendingFootnoteCompleted = null;
        }
        void ViewSizeChanged(object sender, SizeChangedEventArgs e) {
            if (disposed || !e.WidthChanged) return;
            lastRowParagraphWidth=0;
            foreach (VisualLine line in visible) if (!line.IsDisposed) View.Redraw(line);
        }
        void PrepareReferences(DocumentLine first, DocumentLine last) {
            int from = first.LineNumber, to = last.LineNumber;
            int index = ReferenceRunIndex(from - 1);
            if (index < refRuns.Count && refRuns[index].Start.LineNumber <= to + 1 ||
                pendingRun != null && to >= pendingRun.Start.LineNumber - 1 && from <= pendingRun.End.LineNumber + 1)
                InvalidateReferenceRun();
            for (int i = referenceSections.Count - 1; i >= 0; i--) {
                CollapsedLineSection section = referenceSections[i];
                if (!section.IsCollapsed || section.Start == null || section.End == null) { referenceSections.RemoveAt(i); continue; }
                int start = section.Start.LineNumber, end = section.End.LineNumber;
                if (to >= start - 1 && from <= end + 1) { section.Uncollapse(); referenceSections.RemoveAt(i); }
            }
        }
        bool PossibleDefinition(DocumentLine line) {
            if (line.Length < 4 || line.Length > ParseLimit) return false;
            int first = line.Offset, end = line.EndOffset;
            while (first < end && first - line.Offset < 3) {
                char c = Document.GetCharAt(first);
                if (c != ' ' && c != '\t') break;
                first++;
            }
            if (first == end || first - line.Offset > 3 || Document.GetCharAt(first) != '[') return false;
            return PossibleDefinitionText(Document.GetText(line), true);
        }
        void DocumentChanging(object sender, DocumentChangeEventArgs e) {
            if (disposed) return;
            tableVerticalColumn=-1;
            DocumentLine first = Document.GetLineByOffset(e.Offset);
            DocumentLine last = Document.GetLineByOffset(e.Offset + e.RemovalLength);
            bool withinLine = first == last && e.Offset >= first.Offset && e.Offset + e.RemovalLength <= first.EndOffset;
            referenceIndexWasCurrent = referenceLookupSeen && CurrentReferenceDestinations() != null;
            referenceEditMayChange = referenceLookupSeen && (first != last || PossibleDefinition(first));
            bool undoDash=false;
            if (DocumentHistory.Applying && withinLine && first.Length<=ParseLimit &&
                e.InsertionLength<=ParseLimit && Editor.TextArea.Caret.Line==first.LineNumber && DashRuleParagraph(first)) {
                string insert=e.InsertedText.Text;
                if (insert.IndexOf('\r')<0 && insert.IndexOf('\n')<0) {
                    string text=Document.GetText(first.Offset,first.Length).Remove(e.Offset-first.Offset,e.RemovalLength).Insert(e.Offset-first.Offset,insert);
                    int count;char marker;
                    if (DashRuleShape(text,out marker,out count) && count>=2) {
                        if (marker=='-') {
                            dashTypingDocument=Document;dashTypingLine=first.LineNumber;dashTypingCount=count;
                            dashTypingVersion=Document.Version;dashRuleChanging=true;undoDash=true;
                            InvalidateDashPair(first.LineNumber);
                            Editor.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate {
                                if (dashTypingDocument!=null && dashTypingCount!=2 && !dashRuleUpdate) ClearDashTyping();
                            }));
                        } else if (count>=3 && dashTypingDocument==Document && dashTypingLine==first.LineNumber) {
                            dashRuleChanging=true;dashUndoRule=true;undoDash=true;
                        }
                    }
                }
            }
            if (dashTypingDocument!=null && !undoDash) {
                bool typed=dashRuleUpdate && dashRuleInput && Object.ReferenceEquals(dashRuleDocument,Document) &&
                    e.Offset==dashRuleOffset && e.RemovalLength==0 && e.InsertionLength==1 && e.InsertedText.Text=="-";
                if (typed || dashRuleReplacing) { dashRuleInput=false;dashRuleChanging=true; }
                else ClearDashTyping();
            }
            if (ruleTypingDocument!=null) {
                bool typed=ruleTypingInput && Object.ReferenceEquals(ruleTypingDocument,Document) && e.Offset==ruleTypingOffset &&
                    e.RemovalLength==0 && e.InsertionLength==1 && e.InsertedText.Text==ruleTypingText;
                if (typed) { ruleTypingInput=false;ruleTypingChanging=true; }
                else ClearRuleTyping();
            }
            PrepareReferences(first, last);
            changeMultiline = !withinLine ||
                (e.InsertionLength > 0 && (e.InsertedText.IndexOf('\n', 0, e.InsertionLength) >= 0 || e.InsertedText.IndexOf('\r', 0, e.InsertionLength) >= 0));
            PrepareMathSections(first, last, changeMultiline);
            DetailsBeforeEdit(first, last, changeMultiline, e.Offset == 0 && e.RemovalLength == Document.TextLength);
            if (e.Offset != 0 || e.RemovalLength != Document.TextLength) MermaidEditing();
            if (mermaid != null) MermaidChanging(first, last);
            if (e.Offset != 0 || e.RemovalLength != Document.TextLength) HtmlTableEditing();
            HtmlTablePrepareInvalidate(first, last);
            if (htmlTables != null) HtmlTableChanging(first, last);
            if(first.PreviousLine!=null)PrepareDelimiter(first.PreviousLine,false);
            for(DocumentLine changed=first;changed!=null;changed=changed.NextLine){PrepareDelimiter(changed,false);if(changed==last)break;}
            previousRowLine=null;previousRow=null;
            if (first==last) {
                LineInfo cached;
                if (lines.TryGetValue(first,out cached)) {
                    if (cached.Row!=null) { previousRowLine=first;previousRow=cached.Row; }
                    TableLayout editedTable = FindTable(cached.TableStart);
                    if (editedTable != null) InvalidateTableRowCaches(editedTable, cached);
                }
                lines.Remove(first);
            } else {
                var remove=new List<DocumentLine>();
                foreach (DocumentLine cached in lines.Keys)
                    if (cached.LineNumber>=first.LineNumber && cached.LineNumber<=last.LineNumber) remove.Add(cached);
                foreach (DocumentLine cached in remove) lines.Remove(cached);
            }
            changeStateKnown = false;
            changeFenceInfo = null;
            changeOldLineCount = Document.LineCount;
            if (first.LineNumber == last.LineNumber && blocks.IsKnown(last.LineNumber)) {
                changeLineNumber = last.LineNumber;
                changeState = blocks.After(last.LineNumber);
                changeStateKnown = true;
                if (changeState.Fence != '\0' && changeState.FenceStart == first)
                    changeFenceInfo = FenceInfo(ShortText(Document, first));
            }
            DocumentLine firstTable = blocks.KnownTableStart(first.LineNumber) ?? blocks.KnownTableStart(first.LineNumber - 1);
            DocumentLine lastTable = blocks.KnownTableStart(last.LineNumber) ?? blocks.KnownTableStart(last.LineNumber - 1);
            resetCaretColumn = firstTable != null || lastTable != null;
            foreach (TableLayout table in tables) {
                if (table.Start.IsDeleted || table.Start == firstTable || table.Start == lastTable ||
                    (!table.SampleEnd.IsDeleted && first.LineNumber<=table.SampleEnd.LineNumber && last.LineNumber>=table.Start.LineNumber-1) ||
                    (table.Start.LineNumber >= first.LineNumber - 1 && table.Start.LineNumber <= last.LineNumber + 1)) table.Dirty = true;
            }
        }
        void DocumentRebuilt() {
            CancelBlockWarmup();
            if (referenceLookupSeen) {
                referenceEditMayChange = true;
                ScheduleReferenceScan();
            }
            ClearDashTyping();ClearRuleTyping();
            ClearDelimiterSections();
            ClearReferenceSections();
            ResetDetailsLayout();
            footnotes=null;footnotesVersion=null;publishedDefinitionLines=null;
            TocSeen=false;
            if (tableWork != null) { tableWork.Abort(); tableWork = null; }
            if (!frozen) ReadActive(out caretLine, out selectionStart, out selectionEnd);
            activeEditPending = false;
            lastActiveLine = caretLine;
            tableIdle.Stop();
            tables.Clear();
            if (mermaid != null) MermaidRebuilt();
            if (htmlTables != null) HtmlTableRebuilt();
            lines.Clear();previousRowLine=null;previousRow=null;
            visible = new VisualLine[0];
            rawVisualLines.Clear();
        }
        static int ShiftEditedLine(int line, int number, int removedEnd, int lineDelta, int lineCount) {
            if (line <= 0) return line;
            if (line > removedEnd) line += lineDelta;
            else if (line >= number) line = number;
            return Math.Max(1, Math.Min(line, lineCount));
        }
        bool resetCaretColumn;
        void DocumentChanged(object sender, DocumentChangeEventArgs e) {
            if (disposed) return;
            if (dashRuleChanging) { dashTypingVersion=Document.Version;dashRuleChanging=false; }
            if (dashUndoRule) ClearDashTyping();
            if (ruleTypingChanging) { ruleTypingVersion=Document.Version;ruleTypingChanging=false; }
            ClearHoverVisuals();
            footnotes=null;footnotesVersion=null;
            if (closeSpacePending) {
                string inserted = e.RemovalLength == 0 && e.Offset == closeSpaceCaret && e.InsertionLength > 0
                    ? e.InsertedText.Text : null;
                if (inserted != null && SpaceOnly(inserted)) {
                    if (closeEndCaret == closeSpaceCaret && Object.ReferenceEquals(closeEndDocument, Document)) {
                        closeEndCaret += inserted.Length;
                        closeEndVersion = Document.Version;
                    }
                    closeSpaceCaret += inserted.Length;
                    closeSpaceSpaces += inserted;
                } else closeSpacePending = false;
            }
            if (closeEndCaret >= 0 && !Object.ReferenceEquals(Document.Version, closeEndVersion)) ClearStyleEnded();
            // AvalonEdit preserves the previous visual column across edits even when the table row wraps differently.
            bool resetColumn=resetCaretColumn;
            resetCaretColumn=false;
            int number = Document.GetLineByOffset(Math.Min(e.Offset, Document.TextLength)).LineNumber;
            int lastNumber = Document.GetLineByOffset(Math.Min(e.Offset + e.InsertionLength, Document.TextLength)).LineNumber;
            int lineDelta = Document.LineCount - changeOldLineCount;
            codeColors.NotifyDocumentChanged(Document, number, lastNumber, changeMultiline || lineDelta != 0 || lastNumber != number);
            if (lineDelta != 0 || lastNumber != number) {
                int removedEnd = number + Math.Max(0, (lastNumber - number) - lineDelta);
                if (lastActiveLine > removedEnd) lastActiveLine += lineDelta;
                else if (lastActiveLine >= number) lastActiveLine = number;
                caretLine = ShiftEditedLine(caretLine, number, removedEnd, lineDelta, Document.LineCount);
                selectionStart = ShiftEditedLine(selectionStart, number, removedEnd, lineDelta, Document.LineCount);
                selectionEnd = ShiftEditedLine(selectionEnd, number, removedEnd, lineDelta, Document.LineCount);
            }
            activeEditPending = true;
            pendingActiveChange = true;
            for (LinkedListNode<TableLayout> node = tables.First; node != null; ) {
                LinkedListNode<TableLayout> next = node.Next;
                TableLayout table = node.Value;
                if (table.Start.IsDeleted) tables.Remove(node);
                else if (table.Dirty) {
                    table.Dirty = false;
                    QueueTableRemeasure(table);
                }
                node = next;
            }
            blocks.InvalidateState(number - 1);
            blocks.Invalidate(number);
            int frontBefore = blocks.FrontMatter.Invalidate(e);
            if (frontBefore >= 0) {
                int frontAfter = blocks.FrontMatter.EndLine;
                if (frontAfter != frontBefore) {
                    referenceEditMayChange = true;
                    int frontRange = Math.Min(Math.Max(frontBefore, frontAfter), Document.LineCount);
                    for (int n = 1; n <= frontRange; n++) blocks.Invalidate(n);
                    lines.Clear();previousRowLine=null;previousRow=null;
                    ClearParsedFoldSections();
                    View.Redraw();
                }
            }
            blocks.StampVersion(Document.Version);
            ClearCodeCopyHover();
            DocumentLine edited=Document.GetLineByNumber(number),previous=edited.PreviousLine;LineInfo preceding;
            HashSet<DocumentLine> mathDirty=MathInvalidate(edited);
            HashSet<DocumentLine> htmlTableDirty=HtmlTableInvalidate(edited, lastNumber);
            if (mermaid != null) MermaidChanged(number, lastNumber);
            if (htmlTables != null) HtmlTableChanged(number, lastNumber);
            int editedUnderlineLevel=!DashTyping(edited)&&SetextUnderlineStart(Document,edited)?SetextUnderlineLevel(ShortText(Document,edited)):0;
            bool editedUnderline=editedUnderlineLevel>0;
            if (previous!=null && lines.TryGetValue(previous,out preceding) && !preceding.Code && !preceding.Table &&
                (preceding.Header || preceding.Setext || editedUnderline || HasTablePipe(preceding.Text))) {
                bool header=HasTablePipe(preceding.Text)&&NextIsDelimiter(Document,previous);
                bool setext=!preceding.Table&&editedUnderline&&ResolveThrough(previous.LineNumber)&&blocks.After(previous.LineNumber).Setext;
                if (preceding.Header!=header || preceding.Setext!=setext || (setext && preceding.Heading!=editedUnderlineLevel)) {
                    lines.Remove(previous);View.Redraw(previous.Offset,previous.Length);
                }
            }
            bool structural = true;
            if (changeStateKnown && number == changeLineNumber && lastNumber == changeLineNumber &&
                Document.LineCount == changeOldLineCount && ResolveThrough(lastNumber))
                structural = !blocks.After(lastNumber).Equals(changeState) ||
                    blocks.SawReversedList && (changeState.HtmlDepth > 0 || blocks.After(lastNumber).HtmlDepth > 0);
            if (structural && (pendingRun != null || refRuns.Count > 0 && number <= refRuns[refRuns.Count - 1].End.LineNumber))
                InvalidateReferenceRun();
            if (referenceLookupSeen) {
                if (referenceEditMayChange || structural || PossibleDefinition(edited)) ScheduleReferenceScan();
                else if (referenceIndexWasCurrent) referenceDestinationsVersion = Document.Version;
            }
            DetailsAfterEdit(number, structural);
            if (structural) {
#if PROBES
                DiagStructural++;
#endif
                var keep=new HashSet<DocumentLine>();
                foreach (VisualLine line in visible) {
                    if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                    DocumentLine first=line.FirstDocumentLine;
                    bool changed=line.LastDocumentLine.LineNumber>=number && first.LineNumber<=lastNumber;
                    if (!changed && mathDirty!=null && mathDirty.Contains(first)) changed=true;
                    if (!changed && htmlTableDirty!=null && htmlTableDirty.Contains(first)) changed=true;
                    if (!changed && !ResolveThrough(first.LineNumber)) changed=true;
                    LineInfo cached;
                    if (!changed && line.LastDocumentLine.LineNumber>=number-1) {
                        if (!lines.TryGetValue(first,out cached)) changed=true;
                        else if (first.LineNumber<number) {
                            bool header=!cached.Before.Table&&HasTablePipe(cached.Text)&&NextIsDelimiter(Document,first);
                            bool setext=!cached.Table&&editedUnderline&&blocks.After(first.LineNumber).Setext;
                            changed=!cached.Code&&(cached.Header!=header||cached.Setext!=setext||(setext&&cached.Heading!=editedUnderlineLevel));
                        } else {
                            BlockState before=blocks.Before(first.LineNumber), old=cached.Before;
                            bool underline=SetextUnderlineLevel(cached.Text)>0;
                            changed=before.Fence!=old.Fence || before.FenceLength!=old.FenceLength || before.FenceStart!=old.FenceStart ||
                                (before.Fence!='\0' && before.FenceStart!=null && before.FenceStart.LineNumber>=number && before.FenceStart.LineNumber<=lastNumber) ||
                                before.Math!=old.Math || before.MathStart!=old.MathStart ||
                                before.HtmlTable!=old.HtmlTable || before.HtmlTableStart!=old.HtmlTableStart || before.HtmlTableOne!=old.HtmlTableOne ||
                                before.Table!=old.Table || before.TableHeader!=old.TableHeader || before.TableStart!=old.TableStart ||
                                cached.Table && (before.TableColumns!=old.TableColumns || !before.Equals(old)) ||
                                underline && before.Setext!=old.Setext ||
                                before.Quote!=old.Quote || before.QuoteParagraph!=old.QuoteParagraph ||
                                before.Alert!=old.Alert || before.AlertLevel!=old.AlertLevel ||
                                before.ItemQuote!=old.ItemQuote || before.ItemAlert!=old.ItemAlert || before.ItemAlertLevel!=old.ItemAlertLevel ||
                                before.HtmlDepth!=old.HtmlDepth || before.HtmlKinds!=old.HtmlKinds || !HtmlOlState.Same(before.HtmlOl,old.HtmlOl);
                            if (!changed && cached.List!=null) {
                                ListState list=blocks.After(first.LineNumber).List;
                                changed=list==null || cached.List.Depth!=list.Depth || cached.List.Number!=list.Number;
                                if (!changed) cached.List=list;
                            }
                            if (!changed && cached.QuoteLevels>0 && before.Quote<=0) {
                                ListState itemList=QuoteContinuationList(cached.Text,before.List);
                                changed=(itemList!=null)!=(cached.ItemList!=null) ||
                                    itemList!=null && (cached.ItemList.Depth!=itemList.Depth || cached.ItemList.Number!=itemList.Number || cached.ItemList.Content!=itemList.Content);
                                if (!changed) cached.ItemList=itemList;
                            }
                            if (!changed) cached.Before=before;
                        }
                    }
                    if (!changed && first.LineNumber<number && blocks.SawReversedList && lines.TryGetValue(first,out cached) && cached.HtmlListKind==2) {
                        BlockState now=blocks.Before(first.LineNumber);
                        changed=now.HtmlKinds!=cached.Before.HtmlKinds || !HtmlOlState.Same(now.HtmlOl,cached.Before.HtmlOl);
                    }
                    if (changed) { lines.Remove(first); View.Redraw(line); }
                    else keep.Add(first);
                }
                var remove=new List<DocumentLine>();
                foreach (DocumentLine line in lines.Keys) if (!keep.Contains(line)) remove.Add(line);
                foreach (DocumentLine line in remove) lines.Remove(line);
                PublishTableCount(number, lastNumber);
                MeasureChangedLines(number, lastNumber);
            } else {
                MeasureChangedLines(number, lastNumber);
                if (changeStateKnown && changeState.Fence != '\0' && changeState.FenceStart == edited &&
                    !String.Equals(changeFenceInfo, FenceInfo(ShortText(Document, edited)), StringComparison.Ordinal)) {
                    foreach (VisualLine line in visible) {
                        if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                        if (!ResolveThrough(line.FirstDocumentLine.LineNumber) || blocks.Before(line.FirstDocumentLine.LineNumber).FenceStart == edited) View.Redraw(line);
                    }
                }
                if (mathDirty != null) {
                    foreach (VisualLine line in visible)
                        if (!line.IsDisposed && !line.FirstDocumentLine.IsDeleted && mathDirty.Contains(line.FirstDocumentLine)) View.Redraw(line);
                }
                if (htmlTableDirty != null) {
                    foreach (VisualLine line in visible)
                        if (!line.IsDisposed && !line.FirstDocumentLine.IsDeleted && htmlTableDirty.Contains(line.FirstDocumentLine)) View.Redraw(line);
                }
                RepublishEditedTableGrid(number);
            }
            if (!frozen) {
                int readCaret, readStart, readEnd;
                ReadActive(out readCaret, out readStart, out readEnd);
                if (caretLine != readCaret || selectionStart != readStart || selectionEnd != readEnd) RedrawStaleRawVisualLines(null);
            }
            if (resetColumn) {
                var caret=Editor.TextArea.Caret;
                caret.Position=new ICSharpCode.AvalonEdit.TextViewPosition(caret.Location,-1);
            }
            if (!frozen && !Options.Busy) QueueCaretGuard();
            Action<DocumentChangeEventArgs> editedHandler=Edited;
            if (editedHandler!=null) editedHandler(e);
        }
        void EditorDocumentChanged(object sender, EventArgs e) { Dispose(); }
        readonly HashSet<DocumentLine> visibleKeepScratch = new HashSet<DocumentLine>();
        readonly List<DocumentLine> visibleRemoveScratch = new List<DocumentLine>();
        void VisualLinesChanged(object sender, EventArgs e) {
            if (disposed || !View.VisualLinesValid) return;
            visible = new VisualLine[View.VisualLines.Count];
            var keep = visibleKeepScratch;
            keep.Clear();
            for (int i = 0; i < visible.Length; i++) {
                visible[i] = View.VisualLines[i];
                keep.Add(visible[i].FirstDocumentLine);
            }
            var remove = visibleRemoveScratch;
            remove.Clear();
            foreach (DocumentLine line in lines.Keys) if (!keep.Contains(line)) remove.Add(line);
            foreach (DocumentLine line in remove) lines.Remove(line);
            keep.Clear();
            remove.Clear();
            images.RefreshVisible();
            if (SyncVisibleReferences()) View.Redraw();
            RepairFrontMatter();
            if (compositionLive || Editor.ImeBusy) QueueComposition();
            MermaidSeeTop();
            MermaidPreRender();
            HtmlTableSeeTop();
            DetailsSeeTop();
            if (keyboardLayer != null) keyboardLayer.InvalidateVisual();
            QueueCaretGuard();
        }

        void RepairFrontMatter() {
            if (disposed || visible.Length == 0) return;
            int generation = FrontGeneration;
            bool redraw = false;
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                DocumentLine first = line.FirstDocumentLine;
                LineInfo info;
                if (!lines.TryGetValue(first, out info) || info.FrontGen == generation) continue;
                lines.Remove(first);
                redraw = true;
            }
            if (redraw) View.Redraw();
        }

        const int BlockWarmSlice = 256;
        DispatcherOperation blockWarmWork;
        int blockWarmThrough;
        void CancelBlockWarmup() {
            if (blockWarmWork != null) { blockWarmWork.Abort(); blockWarmWork = null; }
            blockWarmThrough = 0;
        }
        void QueueBlockWarmup(int target) {
            if (disposed) return;
            blockWarmThrough = Math.Max(blockWarmThrough, target);
            if (blockWarmWork != null) return;
            blockWarmWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                blockWarmWork = null;
                if (disposed || Editor.Document != Document) return;
                int through = Math.Min(blockWarmThrough, Document.LineCount);
                blockWarmThrough = 0;
                if (!blocks.TryEnsure(through, BlockWarmSlice)) { QueueBlockWarmup(through); return; }
                View.Redraw();
                QueueCaretGuard();
            }));
        }
        bool ResolveThrough(int number, int maxSteps = KeystrokeBlockScanLimit) {
            if (blocks.IsCurrentFor(Document) && (blocks.IsKnown(number) ||
                (maxSteps > KeystrokeBlockScanLimit || blockWarmWork == null || number - blocks.ResolvedThrough <= BlockWarmSlice) &&
                blocks.TryEnsure(number, maxSteps))) return true;
            QueueBlockWarmup(number);
            return false;
        }
        internal bool ResolveEditThrough(int end, int maxSteps = KeystrokeBlockScanLimit) {
            if (disposed || end < 0 || end > Document.TextLength) return false;
            DocumentLine last = Document.GetLineByOffset(end);
            return ResolveThrough((last.NextLine ?? last).LineNumber, maxSteps);
        }
        internal LineInfo Info(DocumentLine line) {
            LineInfo info;
            if (line != null && lines.TryGetValue(line, out info)) {
                if (info.FrontGen != FrontGeneration) lines.Remove(line);
                else if (!line.IsDeleted && blocks.IsCurrentFor(Document) && blocks.IsKnown(line.LineNumber)) return info;
            }
            // AvalonEdit reuses the first DocumentLine during Rebuild and can detach other lines without marking them IsDeleted.
            line = CurrentDocumentLine(line);
            if (line == null) return new LineInfo { Text = string.Empty, StateKnown = false };
            if (!ResolveThrough(line.LineNumber)) {
                lines.Remove(line);
                return new LineInfo { Text = ShortText(Document, line), StateKnown = false };
            }
            if (lines.TryGetValue(line, out info)) {
                if (info.FrontGen == FrontGeneration) return info;
                lines.Remove(line);
            }
            #if PROBES
            long parseStart = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            LineBlockInfo block = BlockAt(Document, line);
            if (!block.StateKnown) {
                QueueBlockWarmup(line.LineNumber);
                return new LineInfo { Text = ShortText(Document, line), StateKnown = false };
            }
            info = ParseLine(Document, line, block.Before, this);
            info.FrontGen = FrontGeneration;
            if (line==previousRowLine) info.Row=previousRow;
#if PROBES
            DiagParses++; DiagParseTicks += System.Diagnostics.Stopwatch.GetTimestamp() - parseStart;
#endif
            lines.Add(line, info);
            return info;
        }

        internal int ImeStyleOffsetAt(int offset) {
            if (disposed || Document == null) return offset;
            if (!closeSpacePending || offset != closeSpaceCaret) return offset;
            if (closeSpaceStart < 0 || closeSpaceStart > Document.TextLength) return offset;
            return PendingCloseSpaceIntact() ? closeSpaceStart : offset;
        }
        internal int TableImeStyleAt(LineInfo info, int relative) {
            if (closeSpacePending && Document != null && closeSpaceCaret >= 0 && closeSpaceCaret <= Document.TextLength &&
                Editor != null && Editor.CaretOffset == closeSpaceCaret) {
                DocumentLine line = Document.GetLineByOffset(closeSpaceCaret);
                if (line != null && Object.ReferenceEquals(Info(line), info) &&
                    closeSpaceStart >= line.Offset && closeSpaceStart <= line.Offset + info.Text.Length && PendingCloseSpaceIntact())
                    return closeSpaceStart - line.Offset;
            }
            int start, end;
            if (HiddenCloseRun(info, relative, out start, out end)) {
                if ((Editor == null || !AllClosingRunEnded(info, Editor.CaretOffset, start, end)) &&
                    (Options.HideMarkers || (relative > start && !InsideCloserMarker(info, relative)))) {
                    int target = TypingInsideTarget(info, start, end, relative, !Options.HideMarkers);
                    if (target < relative) return target;
                }
            }
            return relative;
        }
        internal bool TableCloseSpaceShadeRange(LineInfo info, int imeAt, out int start, out int end) {
            start = end = 0;
            if (!closeSpacePending || Document == null || closeSpaceCaret < 0 || closeSpaceCaret > Document.TextLength) return false;
            if (Editor == null || Editor.CaretOffset != closeSpaceCaret) return false;
            DocumentLine line = Document.GetLineByOffset(closeSpaceCaret);
            if (line == null || !Object.ReferenceEquals(Info(line), info)) return false;
            if (closeSpaceStart < line.Offset || closeSpaceCaret > line.EndOffset || !PendingCloseSpaceIntact()) return false;
            start = closeSpaceStart - line.Offset;
            end = closeSpaceCaret - line.Offset;
            return end > start;
        }
        // AvalonEdit stores the span background on the line element, not in the copied text run properties.
        internal Brush ImeSpanBackgroundAt(int offset) {
            if (disposed || Document == null) return null;
            if (offset < 0 || offset > Document.TextLength) return null;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            if (info == null || info.Text == null || info.Table) return null;
            int relative = offset - line.Offset;
            Brush found = null; int foundStart = -1;
            foreach (StyledPart part in info.Styles) {
                if ((part.Style & (Style.Highlight | Style.Code)) == 0) continue;
                if (relative < part.Start || relative > part.Start + part.Length) continue;
                if (part.Start < foundStart) continue;
                foundStart = part.Start;
                found = (part.Style & Style.Code) != 0 ? Colors.InlineCode : Colors.Highlight;
            }
            return found;
        }
        internal bool CloseSpaceBoxRange(DocumentLine line, out int start, out int spaceStart, out int end, out Brush brush) {
            start = spaceStart = end = 0; brush = null;
            if (disposed || !closeSpacePending || line == null || Document == null) return false;
            if (closeSpaceStart < line.Offset || closeSpaceCaret > line.EndOffset || closeSpaceCaret <= closeSpaceStart) return false;
            if (!Editor.ImeDrawnAt(closeSpaceCaret)) return false;
            if (ImeStyleOffsetAt(closeSpaceCaret) != closeSpaceStart) return false;
            Brush found = ImeSpanBackgroundAt(closeSpaceStart);
            if (found == null) return false;
            start = closeSpaceStart - line.Offset;
            spaceStart = closeSpaceEnd - line.Offset;
            end = closeSpaceCaret - line.Offset;
            brush = found;
            return true;
        }
        internal Brush InlineShadeAt(LineInfo info, int relative, bool rawLine,
            bool hasCloseBox, int boxFrom, int boxEnd, Brush boxBrush) {
            Brush brush = null;
            List<StyledPart> styles = info.Styles;
            for (int i = 0; i < styles.Count; i++) {
                StyledPart part = styles[i];
                if (relative < part.Start || relative >= part.Start + part.Length) continue;
                if ((part.Style & Style.Code) != 0) brush = Colors.InlineCode;
                if ((part.Style & Style.Highlight) != 0) brush = Colors.Highlight;
            }
            if (!rawLine && Object.ReferenceEquals(brush, Colors.InlineCode)) {
                for (int i = 0; i < styles.Count; i++) {
                    StyledPart part = styles[i];
                    if ((part.Style & Style.Keyboard) == 0) continue;
                    if (relative >= part.Start && relative < part.Start + part.Length) { brush = null; break; }
                }
            }
            if (hasCloseBox && relative >= boxFrom && relative < boxEnd) brush = boxBrush;
            return brush;
        }
        internal Brush InlineShadeAt(int offset) {
            if (disposed || Document == null || offset < 0 || offset >= Document.TextLength) return null;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            if (info == null || info.Row != null) return null;
            bool rawLine = Raw(line);
            int boxStart, boxSpaceStart, boxEnd; Brush boxBrush;
            bool hasCloseBox = CloseSpaceBoxRange(line, out boxStart, out boxSpaceStart, out boxEnd, out boxBrush);
            int boxFrom = rawLine ? boxSpaceStart : boxStart;
            return InlineShadeAt(info, offset - line.Offset, rawLine, hasCloseBox, boxFrom, boxEnd, boxBrush);
        }
        DocumentLine CurrentDocumentLine(DocumentLine line) {
            if (line == null) return null;
            int number;
            try {
                if (line.IsDeleted) return null;
                number = line.LineNumber;
            } catch (InvalidOperationException) { return null; }
            if (number < 1 || number > Document.LineCount) return null;
            DocumentLine current = Document.GetLineByNumber(number);
            if (Object.ReferenceEquals(current, line)) return line;
            return current;
        }

        internal TextFormattingMode FormatterMode { get { return formatterMode; } }
        internal RowLayout LayoutRow(LineInfo info, bool raw) {
            EnsureFormatter();
            TableLayout table = null;
            for (LinkedListNode<TableLayout> node = tables.First; node != null; node = node.Next) {
                if (node.Value.Start != info.TableStart) continue;
                table = node.Value;
                tables.Remove(node);
                tables.AddFirst(node);
                break;
            }
            if (table == null) {
                table = new TableLayout(info.TableStart);
                table.Scale=Options.FontScale;
                tables.AddFirst(table);
                TrimTables();
                int rows=0, chars=0;
                while (table.Next!=null && rows<8 && chars<8192) MeasureTableLine(table,ref rows,ref chars,true);
                table.Widths=(double[])table.Work.Clone(); table.Minima=(double[])table.WorkMinima.Clone(); table.SampledMinima=(double[])table.WorkMinima.Clone(); table.Align=(int[])table.WorkAlign.Clone();
                if (table.PublishedCount==0 && table.Count>0) table.PublishedCount=table.Count;
                ScheduleTables();
            }
            if (info.Header && info.Cells != null) table.Count=info.Cells.Count;
            int columns=RowColumns(info,table,raw);
            RowLayout cached=info.Row;
            double indent=Math.Max(0,info.TableIndent);
            if (cached!=null && Object.ReferenceEquals(cached.Source,info.Text) && cached.Table==table && cached.Version==table.Version && cached.Raw==raw &&
                cached.ViewWidth==View.ActualWidth && cached.Indent==indent && String.Equals(cached.MathKey,info.MathTouchKey,StringComparison.Ordinal) &&
                String.Equals(cached.ImeKey,info.ImeKey,StringComparison.Ordinal) &&
                cached.LeadCell==info.LeadCell && cached.ImeLead==info.ImeLead &&
                cached.BaseWidth==RowBaseWidth(indent) && cached.Widths.Length==columns) {
                if (Object.ReferenceEquals(cached,previousRow)) { previousRow=null;previousRowLine=null; }
                return cached;
            }
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            var row=new RowLayout(info, table, this, raw);
            info.Row=row;
            if (Object.ReferenceEquals(cached,previousRow)) { previousRow=null;previousRowLine=null; }
#if PROBES
            DiagRows++; DiagRowTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            return row;
        }
        internal double RowWidth() {
            double width=View.ActualWidth;
            double paragraph=lastRowParagraphWidth;
            if (paragraph>0 && !Double.IsNaN(paragraph) && !Double.IsInfinity(paragraph) && paragraph<width) width=paragraph;
            return Math.Max(40,width);
        }
        internal double RowBaseWidth(double indent) {
            return Math.Max(1,RowWidth()-Math.Max(0,indent));
        }
        internal void NoteParagraphWidth(double width,RowLayout row) {
            if (width<=0 || Double.IsNaN(width) || Double.IsInfinity(width)) return;
            lastRowParagraphWidth=width;
            if (row==null || RowBaseWidth(row.Indent)>=row.BaseWidth-.5) return;
            if (widthRedraw!=null) return;
            widthRedraw=View.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                widthRedraw=null;
                if (disposed) return;
                foreach (TableLayout table in tables) RedrawTable(table);
            }));
        }
        internal void EnsureFormatter() {
            TextFormattingMode mode=TextOptions.GetTextFormattingMode(View);
            if (mode==formatterMode) return;
            formatterMode=mode;
            if (Formatter!=null) Formatter.Dispose();
            Formatter=TextFormatter.Create(mode);
            fastNumbers=mode==TextFormattingMode.Ideal && !CultureInfo.CurrentCulture.TextInfo.IsRightToLeft;
            numberMetrics[0]=new CellSlice();numberMetrics[1]=new CellSlice();
            glyphs.Clear();
            foreach (TableLayout table in tables) {
                table.Shapes.Clear();table.ShapeCharacters=0;
                table.Metrics.Clear();table.MetricCharacters=0;
                table.Version++;
                if (!table.PendingRemeasure) { table.PendingRemeasure=true; tableIdle.Stop(); tableIdle.Start(); }
            }
            if (disposed || formatterRedraw!=null) return;
            formatterRedraw=View.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                formatterRedraw=null;
                if (!disposed) View.Redraw();
            }));
        }
        void QueueTableRemeasure(TableLayout table) {
            table.PendingRemeasure = true;
            tableIdle.Stop();
            tableIdle.Start();
        }
        void InvalidateTableRowCaches(TableLayout table, LineInfo info) {
            if (info == null || info.Text == null || info.Cells == null) return;
            foreach (Cell cell in info.Cells) {
                string text = info.Text.Substring(cell.Start, cell.End - cell.Start);
                foreach (string prefix in new[] { "H", "B" }) {
                    string key = prefix + text;
                    if (table.Metrics.Remove(key)) table.MetricCharacters -= key.Length;
                    if (table.Shapes.Remove(key)) table.ShapeCharacters -= key.Length;
                }
            }
        }
        void ScheduleTables() {
            if (disposed || tableWork != null) return;
            bool pending = false;
            foreach (TableLayout table in tables) if (table.Next != null && !table.PendingRemeasure) { pending = true; break; }
            if (!pending) return;
            tableWork = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(MeasureTables));
        }
        void TableIdle(object sender, EventArgs e) {
            tableIdle.Stop();
            if (disposed) return;
            bool any = false;
            for (LinkedListNode<TableLayout> node = tables.First; node != null; ) {
                LinkedListNode<TableLayout> next = node.Next;
                TableLayout table = node.Value;
                if (table.Start.IsDeleted) tables.Remove(node);
                else if (table.PendingRemeasure && !EditingTable(table)) {
                    table.Restart();
                    any = true;
                }
                node = next;
            }
            if (any) ScheduleTables();
        }
        bool EditingTable(TableLayout table) {
            if (Options.ReadOnly || Editor.IsReadOnly) return false;
            DocumentLine line=Document.GetLineByNumber(Editor.TextArea.Caret.Line);
            return Info(line).TableStart==table.Start;
        }
        void MeasureTables() {
            tableWork = null;
            if (disposed) return;
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            int rows = 0, chars = 0;
            foreach (TableLayout table in tables) {
                if (table.PendingRemeasure) continue;
                while (table.Next != null && rows < 8 && chars < 8192) MeasureTableLine(table,ref rows,ref chars);
                if (rows >= 8 || chars >= 8192) break;
            }
#if PROBES
            DiagTableTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            ScheduleTables();
        }
        void TrimTables() {
            if (tables.Count <= 16) return;
            int firstLine = 0, lastLine = 0;
            if (View.VisualLinesValid && View.VisualLines.Count > 0) {
                firstLine = View.VisualLines[0].FirstDocumentLine.LineNumber;
                lastLine = View.VisualLines[View.VisualLines.Count - 1].LastDocumentLine.LineNumber;
            } else if (visible != null && visible.Length > 0) {
                for (int i = 0; i < visible.Length; i++) {
                    VisualLine v = visible[i];
                    if (v == null || v.IsDisposed || v.FirstDocumentLine.IsDeleted) continue;
                    int a = v.FirstDocumentLine.LineNumber, b = v.LastDocumentLine.LineNumber;
                    if (firstLine == 0 || a < firstLine) firstLine = a;
                    if (b > lastLine) lastLine = b;
                }
            }
            const int visibleCap = 128;
            LinkedListNode<TableLayout> node = tables.Last;
            while (tables.Count > 16 && node != null) {
                LinkedListNode<TableLayout> prev = node.Previous;
                TableLayout candidate = node.Value;
                bool keep = tables.Count <= visibleCap && candidate.Start != null && !candidate.Start.IsDeleted &&
                    (firstLine == 0 || (candidate.Start.LineNumber <= lastLine &&
                        (candidate.SampleEnd == null || candidate.SampleEnd.IsDeleted
                            ? candidate.Start.LineNumber >= firstLine
                            : candidate.SampleEnd.LineNumber >= firstLine)));
                if (!keep) tables.Remove(node);
                node = prev;
            }
        }
        void MeasureTableLine(TableLayout table, ref int rows, ref int chars, bool suppressRedraw = false) {
            DocumentLine line=table.Next;
            if (line.IsDeleted || table.Start.IsDeleted) { table.Next=null; return; }
            if (!ResolveThrough(line.LineNumber)) { table.Next = null; QueueTableRemeasure(table); return; }
            if (table.Rows>=2000 || table.Characters+line.Length>300000 || line.Length>ParseLimit) { CompleteTable(table, suppressRedraw); return; }
            table.SampleEnd=line;
            string text=ShortText(Document,line);
            BlockState tb=blocks.Before(line.LineNumber);
            long unusedOl;
            int htmlListKind=HtmlListOf(tb,out unusedOl);
            bool inQuote=table.Rows==0 && CanLazyContinueQuote(tb);
            if (!IsTableRowState(Document,line,text,table.Rows>0,table.Rows==1,inQuote,htmlListKind)) { CompleteTable(table, suppressRedraw); return; }
            List<Cell> cells=SplitCells(text);
            if (table.Rows==1 && IsDelimiter(text)) {
                for (int c=0;c<cells.Count && c<TableLayout.Columns;c++) {
                    Cell cell=cells[c];
                    bool left=cell.Start<cell.End && text[cell.Start]==':', right=cell.Start<cell.End && text[cell.End-1]==':';
                    table.WorkAlign[c]=right ? left ? 2 : 1 : 0;
                }
            } else {
                var info=new LineInfo {Text=text,Cells=cells,Header=table.Rows==0,Table=true};
                ParseInline(info,0,this); SortReplacements(info);
                RecordTableReferences(table,line,info);
                MeasureCells(info,table,table.Work,table.WorkMinima);
                if (table.Rows==0) table.Count=cells.Count;
            }
            rows++; chars+=text.Length; table.Rows++; table.Characters+=text.Length; table.Next=line.NextLine;
            if (table.Next==null || table.Rows>=2000 || table.Characters>=300000) CompleteTable(table, suppressRedraw);
        }
        int ActiveTableColumn(TableLayout table) {
            if (Options.ReadOnly || Editor.IsReadOnly) return -1;
            int caretLineNumber=Editor.TextArea.Caret.Line;
            if (caretLineNumber<1 || caretLineNumber>Document.LineCount) return -1;
            DocumentLine line=Document.GetLineByNumber(caretLineNumber);
            LineInfo info=Info(line);
            if (!info.Table || info.Delimiter || info.TableStart != table.Start) return -1;
            List<Cell> cells=info.Cells != null ? info.Cells : SplitCells(info.Text);
            if (cells==null || cells.Count==0) return -1;
            int relative=Editor.CaretOffset-line.Offset;
            if (relative<0 || relative>line.Length) return -1;
            int column=-1;
            for (int c=0;c<cells.Count && c<TableLayout.Columns;c++)
                if (relative>=cells[c].Start && relative<=cells[c].End) { column=c;break; }
            if (column<0) {
                for (int c=0;c<cells.Count&&c<TableLayout.Columns;c++) {
                    if (relative>cells[c].End) continue;
                    column=c;break;
                }
                if (column<0) column=Math.Min(cells.Count,TableLayout.Columns)-1;
            }
            return column<TableLayout.Columns ? column : -1;
        }
        void CompleteTable(TableLayout table, bool suppressRedraw = false) {
            table.Next = null;
            MergeHotRows(table);
            var staleReferences = new List<DocumentLine>();
            foreach (DocumentLine line in table.ReferenceRows.Keys)
                if (line.IsDeleted || !table.HotRows.Contains(line) && (table.SampleEnd == null || table.SampleEnd.IsDeleted ||
                    line.LineNumber < table.Start.LineNumber || line.LineNumber > table.SampleEnd.LineNumber)) staleReferences.Add(line);
            foreach (DocumentLine line in staleReferences) table.ReferenceRows.Remove(line);
            if (table.PublishedCount != table.Count) { table.Shapes.Clear(); table.ShapeCharacters = 0; Array.Clear(table.Grow, 0, table.Grow.Length); Array.Clear(table.SampledMinima, 0, table.SampledMinima.Length); }
            double[] sampledMinima = (double[])table.WorkMinima.Clone();
            if (EditingTable(table)) {
                for (int c = 0; c < TableLayout.Columns; c++)
                    if (table.Work[c] < table.Grow[c]) table.Work[c] = table.Grow[c];
                int caretColumn = ActiveTableColumn(table);
                if (caretColumn >= 0 && caretColumn < TableLayout.Columns && table.WorkMinima[caretColumn] < table.Minima[caretColumn])
                    table.WorkMinima[caretColumn] = table.Minima[caretColumn];
            }
            table.PublishedCount = table.Count;
            bool changed = false;
            for (int c = 0; c < TableLayout.Columns; c++) {
                if (table.Widths[c] != table.Work[c] || table.Minima[c] != table.WorkMinima[c] || table.Align[c] != table.WorkAlign[c]) { changed = true; break; }
            }
            table.Widths = table.Work;
            table.Minima = table.WorkMinima;
            table.SampledMinima = sampledMinima;
            table.Align = table.WorkAlign;
            if (changed) {
                table.Version++;
                if (!suppressRedraw) RedrawTable(table);
            }
        }
        void MergeHotRows(TableLayout table) {
            if (table.HotRows.Count == 0) return;
            List<DocumentLine> stale = null;
            foreach (DocumentLine line in table.HotRows) {
                if (line.IsDeleted) { if (stale == null) stale = new List<DocumentLine>(); stale.Add(line); continue; }
                if (table.SampleEnd != null && line.LineNumber <= table.SampleEnd.LineNumber) continue;
                LineInfo info = Info(line);
                if (!info.Table || info.Delimiter || info.TableStart != table.Start || info.Cells == null || info.Cells.Count == 0) {
                    if (stale==null) stale=new List<DocumentLine>();stale.Add(line);continue;
                }
                MeasureCells(info,table,table.Work,table.WorkMinima);
            }
            if (stale != null) foreach (DocumentLine line in stale) table.HotRows.Remove(line);
        }
        void RedrawTable(TableLayout table) {
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                if (Info(line.FirstDocumentLine).TableStart == table.Start) View.Redraw(line);
            }
        }
        TableLayout FindTable(DocumentLine start) {
            if (start == null) return null;
            for (LinkedListNode<TableLayout> node = tables.First; node != null; node = node.Next)
                if (node.Value.Start == start) return node.Value;
            return null;
        }
        void PublishTableCount(int firstNumber,int lastNumber) {
            int limit=Math.Min(lastNumber,firstNumber+7);
            for (int number=firstNumber;number<=limit;number++) {
                if (number>Document.LineCount) break;
                DocumentLine line=Document.GetLineByNumber(number);
                if (line.IsDeleted) continue;
                LineInfo info=Info(line);
                if (!info.Table || info.TableStart==null || info.Cells==null || info.Cells.Count==0) continue;
                if (!info.Delimiter && !info.Header) continue;
                TableLayout table=FindTable(info.TableStart);
                if (table==null || table.Start.IsDeleted || table.Count==info.Cells.Count) continue;
                if (table.PublishedCount!=info.Cells.Count) { table.Shapes.Clear(); table.ShapeCharacters = 0; Array.Clear(table.Grow, 0, table.Grow.Length); Array.Clear(table.SampledMinima, 0, table.SampledMinima.Length); }
                table.Count=info.Cells.Count;
                table.PublishedCount=info.Cells.Count;
                table.Version++;
                RedrawTable(table);
            }
        }
        void RepublishEditedTableGrid(int number) {
            if (number<1 || number>Document.LineCount) return;
            LineInfo info=Info(Document.GetLineByNumber(number));
            if (!info.Table || info.TableStart==null) return;
            DocumentLine edge=info.Delimiter ? Document.GetLineByNumber(number) : info.TableStart.NextLine;
            if (edge==null || edge.IsDeleted) return;
            LineInfo edgeInfo=Info(edge);
            if (!edgeInfo.Header && !edgeInfo.Delimiter) return;
            List<Cell> edgeCells=edgeInfo.Cells!=null ? edgeInfo.Cells : SplitCells(edgeInfo.Text);
            if (edgeCells.Count==0) return;
            TableLayout table=FindTable(info.TableStart);
            if (table==null || table.Start.IsDeleted || table.Count==edgeCells.Count) return;
            if (table.PublishedCount!=edgeCells.Count) { table.Shapes.Clear(); table.ShapeCharacters = 0; Array.Clear(table.Grow, 0, table.Grow.Length); Array.Clear(table.SampledMinima, 0, table.SampledMinima.Length); }
            table.Count=edgeCells.Count;
            table.PublishedCount=edgeCells.Count;
            table.Version++;
            RedrawTable(table);
        }
        void MeasureChangedLines(int firstNumber, int lastNumber) {
            int limit = Math.Min(lastNumber, firstNumber + 7);
            int chars = 0;
            for (int number = firstNumber; number <= limit && chars < 8192; number++) {
                if (number < 1 || number > Document.LineCount) break;
                DocumentLine line = Document.GetLineByNumber(number);
                if (line.IsDeleted) continue;
                chars += line.Length;
                MeasureRow(line);
            }
        }
        void MeasureRow(DocumentLine line) {
            LineInfo info = Info(line);
            if (!info.Table || info.TableStart == null) return;
            TableLayout table = FindTable(info.TableStart);
            if (table == null || table.Start.IsDeleted) return;
            List<Cell> cells = info.Cells != null ? info.Cells : SplitCells(info.Text);
            bool changed = false;
            if (info.Delimiter) {
                for (int c = 0; c < cells.Count && c < TableLayout.Columns; c++) {
                    Cell cell = cells[c];
                    bool left = cell.Start < cell.End && info.Text[cell.Start] == ':';
                    bool right = cell.Start < cell.End && info.Text[cell.End - 1] == ':';
                    int align = right ? left ? 2 : 1 : 0;
                    if (table.Align[c] == align) continue;
                    table.Align[c] = align;
                    changed = true;
                }
                if (cells.Count > 0 && table.Count != cells.Count) {
                    if (table.PublishedCount != cells.Count) { table.Shapes.Clear(); table.ShapeCharacters = 0; Array.Clear(table.Grow, 0, table.Grow.Length); Array.Clear(table.SampledMinima, 0, table.SampledMinima.Length); }
                    table.Count = cells.Count;
                    table.PublishedCount = cells.Count;
                    changed = true;
                }
            } else {
                if (info.Header && table.Count != cells.Count) {
                    if (table.PublishedCount != cells.Count) { table.Shapes.Clear(); table.ShapeCharacters = 0; Array.Clear(table.Grow, 0, table.Grow.Length); Array.Clear(table.SampledMinima, 0, table.SampledMinima.Length); }
                    table.Count = cells.Count;
                    table.PublishedCount = cells.Count;
                    changed = true;
                }
                RecordHotRow(table,line);
                RecordTableReferences(table,line,info);
                changed |= GrowTypingColumn(info,table,line,cells);
            }
            if (changed) { table.Version++; RedrawTable(table); }
        }
        bool GrowTypingColumn(LineInfo info,TableLayout table,DocumentLine line,List<Cell> cells) {
            if (Options.ReadOnly || Editor.IsReadOnly) return false;
            int relative=Editor.CaretOffset-line.Offset;
            if (relative<0 || relative>line.Length) return false;
            int column=-1;
            for (int c=0;c<cells.Count && c<TableLayout.Columns;c++)
                if (relative>=cells[c].Start && relative<=cells[c].End) { column=c;break; }
            if (column<0) {
                int owning=OwningCellAt(cells,relative);
                if (owning>=TableLayout.Columns) return false;
                if (owning>=0) column=owning;
            }
            if (column<0) {
                for (int c=0;c<cells.Count&&c<TableLayout.Columns;c++) {
                    if (relative>cells[c].End) continue;
                    column=c;break;
                }
                if (column<0) column=Math.Min(cells.Count,TableLayout.Columns)-1;
            }
            if (column<0) return false;
            Cell cell=cells[column];
            bool rawRow = Raw(line);
            double composing=CompositionWidth(info);
            if ((composing>0 || !rawRow) && Editor.SelectionLength==0) { int lead=ImeLeadOf(info.Text,cell.End,relative); if (lead>0) composing+=glyphs.Measure(new string(' ',lead),0,lead,info.Header); }
            if (table.GrowColumns!=cells.Count) { Array.Clear(table.Grow,0,table.Grow.Length); table.GrowColumns=cells.Count; }
            double beforeMin=table.Minima[column];
            double sampled=column<table.SampledMinima.Length ? table.SampledMinima[column] : 0;
            if (cell.End<=cell.Start && composing<=0) {
                if (beforeMin!=sampled) { table.Minima[column]=sampled; return true; }
                return false;
            }
            double rawWidth=0;
            CellMetric metric=cell.End>cell.Start ? MeasureSingleCell(info,cell,PlainCell(info,cell),Raw(line),out rawWidth) : new CellMetric();
            double text=rawWidth+composing;
            if (text<=0 && metric.Preferred<=0) {
                if (beforeMin!=sampled) { table.Minima[column]=sampled; return true; }
                return false;
            }
            double nextMin=Math.Max(sampled,metric.Minimum);
            double allowance=Editor.ImeBusy ? Options.FontSize*1.2 : 0;
            double need=composing>0 || allowance>0 ? Math.Ceiling(text+allowance+1.05) : metric.Preferred;
            if (need>table.Grow[column]) table.Grow[column]=need;
            double before=table.Widths[column];
            if (table.Grow[column]<=before+.5) {
                if (nextMin==beforeMin) return false;
                if (nextMin<beforeMin) { table.Minima[column]=nextMin; return true; }
                table.Minima[column]=nextMin;
                double checkPublished;
                double minGain=AllocatedWidthGain(table,cells,column,info.TableIndent,before,beforeMin,out checkPublished);
                if (minGain<-.5 && !OverLongMinimum(checkPublished+minGain,nextMin)) { table.Minima[column]=beforeMin; return false; }
                return true;
            }
            table.Widths[column]=table.Grow[column];
            table.Minima[column]=nextMin;
            double published;
            double gained=AllocatedWidthGain(table,cells,column,info.TableIndent,before,beforeMin,out published);
            if (gained<-.5 && OverLongMinimum(published+gained,nextMin)) return true;
            if (gained<-.5) {
                table.Widths[column]=before;
                if (nextMin>beforeMin) table.Minima[column]=beforeMin;
                return table.Minima[column]!=beforeMin;
            }
            double textWidth=Math.Max(0,published-CellPadding*2-1);
            double grownWidth=Math.Max(0,published+gained-CellPadding*2-1);
            bool bulkGrow=table.Grow[column]-before>Options.FontSize*2 && gained>.05;
            if (!bulkGrow && gained<Math.Max(1,Options.FontSize*.5) && !(text>textWidth && text<=grownWidth)) {
                table.Widths[column]=before;
                if (Math.Abs(gained)<=.01 && OverLongMinimum(published+gained,nextMin)) return false;
                return table.Minima[column]!=beforeMin;
            }
            return true;
        }
        static bool OverLongMinimum(double allocated,double minimum) {
            return minimum>0 && allocated<minimum+CellPadding*2-.5;
        }
        double CompositionWidth(LineInfo info) {
            string ime=Editor.ImeCompositionText;
            if (String.IsNullOrEmpty(ime)) return 0;
            double width=glyphs.Measure(ime,0,ime.Length,info.Header);
            double size=Editor.PendingImeSize();
            if (size>=6 && Options.FontSize>0) width*=size/Options.FontSize;
            return width;
        }
        double AllocatedWidthGain(TableLayout table,List<Cell> cells,int column,double indent,double before,double beforeMin,out double published) {
            int count=table.Count>0 ? table.Count : cells.Count;
            if (column<0 || column>=count) { published=before; return 0; }
            double viewWidth=RowBaseWidth(indent);
            double grown=table.Widths[column];
            double grownMin=table.Minima[column];
            double withGrown=TableWidths(table.Widths,table.Minima,count,viewWidth,Options.WordWrap,Options.FontScale)[column];
            table.Widths[column]=before;
            table.Minima[column]=beforeMin;
            double withOld=TableWidths(table.Widths,table.Minima,count,viewWidth,Options.WordWrap,Options.FontScale)[column];
            table.Widths[column]=grown;
            table.Minima[column]=grownMin;
            published=withOld;
            return withGrown-withOld;
        }
        static void RecordHotRow(TableLayout table, DocumentLine line) {
            if (table.HotRows.Count>=64 && !table.HotRows.Contains(line)) {
                DocumentLine oldest=null;
                foreach (DocumentLine cached in table.HotRows) { oldest=cached;break; }
                if (oldest!=null) {
                    table.HotRows.Remove(oldest);
                    if (oldest.IsDeleted || table.SampleEnd == null || table.SampleEnd.IsDeleted || oldest.LineNumber > table.SampleEnd.LineNumber)
                        table.ReferenceRows.Remove(oldest);
                }
            }
            table.HotRows.Add(line);
        }
        static void RecordTableReferences(TableLayout table, DocumentLine line, LineInfo info) {
            if (info.ReferenceIds == null || info.ReferenceIds.Count == 0) table.ReferenceRows.Remove(line);
            else table.ReferenceRows[line] = info.ReferenceIds;
        }
        internal static bool PlainCell(LineInfo info, Cell cell) {
            foreach (StyledPart style in info.Styles) if (style.Start<cell.End && style.Start+style.Length>cell.Start) return false;
            foreach (Replacement item in info.Replacements) if (item.Start<cell.End && item.Start+item.Length>cell.Start) return false;
            return true;
        }
        internal List<CellSlice> FormatCell(LineInfo info, Cell cell, CellText text, TableLayout table, double width, bool cacheShape, List<CellSlice> previousSlices) {
            EnsureFormatter();
            bool plain=PlainCell(info,cell), digits=plain && text.Text.Length>0;
            for (int p=0;digits && p<text.Text.Length;p++) digits=text.Text[p]>='0' && text.Text[p]<='9';
            var paragraph=new CellParagraph(text.Default,Options.FontSize*Options.LinePercent/100);
            double advance;
            if (digits && fastNumbers && glyphs.TryDigits(text.Text,0,text.Text.Length,info.Header,out advance)) {
                if (advance<=width) {
                    int index=info.Header ? 1 : 0;
                    if (numberMetrics[index].Height==0) using (TextLine line=Formatter.FormatLine(text,0,Math.Max(width,advance+1),paragraph,null))
                        numberMetrics[index]=new CellSlice {Height=line.Height,Baseline=line.Baseline};
                    CellSlice slice=numberMetrics[index]; slice.Length=text.Text.Length; slice.Width=advance;
                    return new List<CellSlice> {slice};
                }
            }
            string key=cacheShape && plain && !digits ? (info.Header ? "H" : "B")+text.Text : null;
            CellShape cached;
            if (key!=null && table.Shapes.TryGetValue(key,out cached) &&
                (cached.Width==width || cached.Slices.Count==1 && cached.Slices[0].Width<=width)) return cached.Slices;
            var slices=new List<CellSlice>();int position=0;
            if (previousSlices!=null && previousSlices.Count>0) {
                for (int p=0;p<previousSlices.Count-1;p++) slices.Add(previousSlices[p]);
                position=previousSlices[previousSlices.Count-1].Start;
            }
            int breakAt=text.NextBreak(position);
            text.FormatEnd=breakAt<0 ? text.Text.Length : breakAt;
            bool first=true;
            try {
                while (true) {
                    if (position<text.FormatEnd || (first && breakAt<0)) {
                        TextRunCache cache=text.Breaks==null ? text.RunCache : new TextRunCache();
                        do {
                            using (TextLine line=Formatter.FormatLine(text,position,width,paragraph,null,cache)) {
                                int length=Math.Min(text.FormatEnd-position,line.Length);
                                if (position>0 && !text.IsBreak(position-1) && length==1 && text.Text[position]==' ' && position+1<text.FormatEnd && text.Text[position+1]!=' ') {
                                    var noWrap=new CellParagraph(text.Default,paragraph.LineHeight,TextWrapping.NoWrap);
                                    using (TextLine full=Formatter.FormatLine(text,position,300000,noWrap,null,new TextRunCache())) {
                                        int fullLen=Math.Min(text.FormatEnd-position,full.Length);
                                        int fitSpace=FittingCharacters(full,width,position,fullLen);
                                        int keyStart, keyEnd;
                                        if (text.Pads!=null && text.IsPad(position+1) && !text.IsClosePad(position+1) &&
                                            text.FindKeyRange(position+2,out keyStart,out keyEnd) && keyStart==position+1) {
                                            double spaceW=full.GetDistanceFromCharacterHit(new CharacterHit(position+1,0));
                                            double keyEndX=full.GetDistanceFromCharacterHit(new CharacterHit(keyEnd+1,0));
                                            if (keyEndX-spaceW<=width) {
                                                fitSpace=keyEnd+1-position;
                                            } else {
                                                if (fitSpace<=2 && fullLen>3) fitSpace=3;
                                                if (position+fitSpace==keyEnd) fitSpace++;
                                            }
                                        } else if (fitSpace>1 && text.Pads!=null && text.FindKeyRange(position+fitSpace,out keyStart,out keyEnd) &&
                                                   keyStart>position && !OnlySpaces(text.Text,position,keyStart)) {
                                            fitSpace=keyStart-position;
                                        }
                                        if (fitSpace>1) {
                                            int saved=text.FormatEnd;
                                            text.FormatEnd=position+fitSpace;
                                            try {
                                                using (TextLine part=Formatter.FormatLine(text,position,width,noWrap,null,new TextRunCache())) {
                                                    int take=Math.Max(1,Math.Min(fitSpace,part.Length));
                                                    slices.Add(new CellSlice {Start=position,Length=take,Width=part.WidthIncludingTrailingWhitespace,Height=part.Height,Baseline=part.Baseline});
                                                    position+=take;
                                                }
                                            } finally { text.FormatEnd=saved; }
                                            continue;
                                        }
                                    }
                                }
                                if (text.Pads!=null && position+length<text.FormatEnd) {
                                    int keyStart, keyEnd;
                                    if (text.FindKeyRange(position+length,out keyStart,out keyEnd) && keyStart>position) {
                                        if (!OnlySpaces(text.Text,position,keyStart)) {
                                            int saved=text.FormatEnd;
                                            text.FormatEnd=keyStart;
                                            try {
                                                using (TextLine beforeKey=Formatter.FormatLine(text,position,width,paragraph,null,new TextRunCache())) {
                                                    int bLen=Math.Min(keyStart-position,beforeKey.Length);
                                                    if (beforeKey.Width<=width+.5 && beforeKey.WidthIncludingTrailingWhitespace<=width+CellPadding) {
                                                        slices.Add(new CellSlice {Start=position,Length=bLen,Width=beforeKey.WidthIncludingTrailingWhitespace,Height=beforeKey.Height,Baseline=beforeKey.Baseline});
                                                        position+=Math.Max(1,bLen);
                                                        continue;
                                                    }
                                                }
                                            } finally { text.FormatEnd=saved; }
                                        } else {
                                            var noWrap=new CellParagraph(text.Default,paragraph.LineHeight,TextWrapping.NoWrap);
                                            using (TextLine full=Formatter.FormatLine(text,position,300000,noWrap,null,new TextRunCache())) {
                                                double spaceW=full.GetDistanceFromCharacterHit(new CharacterHit(keyStart,0));
                                                double keyEndX=full.GetDistanceFromCharacterHit(new CharacterHit(keyEnd+1,0));
                                                if (keyEndX-spaceW<=width) {
                                                    int saved=text.FormatEnd;
                                                    text.FormatEnd=keyEnd+1;
                                                    try {
                                                        using (TextLine part=Formatter.FormatLine(text,position,width,noWrap,null,new TextRunCache())) {
                                                            int took=Math.Max(1,Math.Min(keyEnd+1-position,part.Length));
                                                            slices.Add(new CellSlice {Start=position,Length=took,Width=part.WidthIncludingTrailingWhitespace,Height=part.Height,Baseline=part.Baseline});
                                                            position+=took;
                                                        }
                                                    } finally { text.FormatEnd=saved; }
                                                    continue;
                                                }
                                            }
                                        }
                                    }
                                }
                                if ((line.Width>width+.5 || line.WidthIncludingTrailingWhitespace>width+CellPadding) && length>1) {
                                    int fit=FittingCharacters(line,width,position,length);
                                    if (text.Pads!=null) {
                                        int keyStart, keyEnd;
                                        if (text.FindKeyRange(position+fit,out keyStart,out keyEnd)) {
                                            if (keyStart>position && !OnlySpaces(text.Text,position,keyStart)) {
                                                fit=keyStart-position;
                                            } else {
                                                int minPadFit=(keyStart-position)+2;
                                                if (text.IsPad(keyStart) && fit<minPadFit && length>minPadFit) fit=minPadFit;
                                                if (position+fit==keyEnd) fit++;
                                            }
                                        }
                                    }
                                    if (fit<length) {
                                        var noWrap=new CellParagraph(text.Default,paragraph.LineHeight,TextWrapping.NoWrap);
                                        int saved=text.FormatEnd;
                                        text.FormatEnd=position+fit;
                                        try {
                                            using (TextLine part=Formatter.FormatLine(text,position,width,noWrap,null,new TextRunCache())) {
                                                int take=Math.Max(1,Math.Min(fit,part.Length));
                                                slices.Add(new CellSlice {Start=position,Length=take,Width=part.WidthIncludingTrailingWhitespace,Height=part.Height,Baseline=part.Baseline});
                                                position+=take;
                                            }
                                        } finally { text.FormatEnd=saved; }
                                        continue;
                                    }
                                }
                                slices.Add(new CellSlice {Start=position,Length=length,Width=line.WidthIncludingTrailingWhitespace,Height=line.Height,Baseline=line.Baseline});
                                position+=Math.Max(1,length);
                            }
                        } while (position<text.FormatEnd);
                    } else {
                        double height=paragraph.LineHeight;
                        slices.Add(new CellSlice {Start=position,Length=0,Width=0,Height=height,Baseline=height*.8});
                    }
                    first=false;
                    if (breakAt<0) break;
                    position=breakAt+1;
                    breakAt=text.NextBreak(position);
                    text.FormatEnd=breakAt<0 ? text.Text.Length : breakAt;
                }
            } finally { text.FormatEnd=text.Text.Length; }
            if (text.HasMath) FitFormulas(text,slices);
            if (key!=null && table.Shapes.Count<512 && table.ShapeCharacters+key.Length<=32768) {
                if (!table.Shapes.ContainsKey(key)) table.ShapeCharacters+=key.Length;
                table.Shapes[key]=new CellShape {Width=width,Slices=slices};
            }
            return slices;
        }
        static void FitFormulas(CellText text, List<CellSlice> slices) {
            for (int s=0;s<slices.Count;s++) {
                CellSlice slice=slices[s];
                double ascent=slice.Baseline, descent=Math.Max(0,slice.Height-slice.Baseline);
                for (int p=slice.Start;p<slice.Start+slice.Length && p<text.Text.Length;p++) {
                    if (!text.IsMath(p)) continue;
                    MathVisual visual=text.MathVisuals[text.MathSlots[p]];
                    if (visual.Ascent>ascent) ascent=visual.Ascent;
                    if (visual.Descent>descent) descent=visual.Descent;
                }
                if (ascent+descent<=slice.Height+.01 && ascent<=slice.Baseline+.01) continue;
                slice.Baseline=ascent; slice.Height=ascent+descent;
                slices[s]=slice;
            }
        }
        static int FittingCharacters(TextLine line,double width,int start,int length) {
            double limit=Math.Max(0,width);
            CharacterHit hit=line.GetCharacterHitFromDistance(limit);
            int at=hit.FirstCharacterIndex-start;
            if (at<length-1 && hit.TrailingLength>0 &&
                line.GetDistanceFromCharacterHit(new CharacterHit(start+at+hit.TrailingLength,0))<=limit+.05) {
                at+=hit.TrailingLength;
            }
            while (at>1 && line.GetDistanceFromCharacterHit(new CharacterHit(start+at,0))>limit+.05) at--;
            if (at<1) at=1;
            if (at>=length) at=length-1;
            return at;
        }
        bool MeasureCells(LineInfo info, TableLayout table, double[] preferred, double[] minima) {
            EnsureFormatter();
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
#if PROBES
            DiagMeasureCells+=Math.Min(info.Cells.Count,TableLayout.Columns);
#endif
            bool changed=false;
            for (int c=0;c<info.Cells.Count && c<TableLayout.Columns;c++) {
                Cell cell=info.Cells[c];
                bool plain=PlainCell(info,cell), digits=cell.End>cell.Start;
                for (int p=cell.Start;digits && p<cell.End;p++) digits=info.Text[p]>='0' && info.Text[p]<='9';
                CellMetric metric;
                double advance;
                if (plain && digits && fastNumbers && glyphs.TryDigits(info.Text,cell.Start,cell.End,info.Header,out advance)) {
                    metric=new CellMetric();
                    metric.Preferred=metric.Minimum=Math.Ceiling(advance+1);
                } else {
                    string key=plain ? (info.Header ? "H" : "B")+info.Text.Substring(cell.Start,cell.End-cell.Start) : null;
                    if (key==null || !table.Metrics.TryGetValue(key,out metric)) {
                        metric=MeasureCellMetric(info,cell,plain);
                        if (key!=null && table.Metrics.Count<512 && table.MetricCharacters+key.Length<=32768) {
                            table.Metrics.Add(key,metric); table.MetricCharacters+=key.Length;
                        }
                    }
                }
                if (metric.Preferred>preferred[c]) { preferred[c]=metric.Preferred; changed=true; }
                if (metric.Minimum>minima[c]) { minima[c]=metric.Minimum; changed=true; }
            }
#if PROBES
            DiagMeasureTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            return changed;
        }
        CellMetric MeasureSingleCell(LineInfo info, Cell cell, bool plain, bool raw, out double rawWidth) {
            EnsureFormatter();
            rawWidth=0;
            bool digits=plain && cell.End>cell.Start;
            for (int p=cell.Start;digits && p<cell.End;p++) digits=info.Text[p]>='0' && info.Text[p]<='9';
            double advance;
            if (digits && fastNumbers && glyphs.TryDigits(info.Text,cell.Start,cell.End,info.Header,out advance)) {
                rawWidth=advance;
                var fast=new CellMetric();
                fast.Preferred=fast.Minimum=Math.Ceiling(advance+1);
                return fast;
            }
            return MeasureCellMetric(info,cell,plain,raw,out rawWidth);
        }
        CellMetric MeasureCellMetric(LineInfo info, Cell cell, bool plain) {
            double rawMax;
            return MeasureCellMetric(info, cell, plain, false, out rawMax);
        }
        CellMetric MeasureCellMetric(LineInfo info, Cell cell, bool plain, bool raw, out double rawMax) {
            var text=new CellText(info,cell,this,raw,0,raw ? info.MathTouchKey : null);
            double lineHeight=Options.FontSize*Options.LinePercent/100;
            var paragraph=new CellParagraph(text.Default,lineHeight);
            var noWrapParagraph=new CellParagraph(text.Default,lineHeight,TextWrapping.NoWrap);
            double maxWidth=0, minWidth=0;
            int position=0;
            int breakAt=text.NextBreak(position);
            text.FormatEnd=breakAt<0 ? text.Text.Length : breakAt;
            try {
                while (true) {
                    if (position<text.FormatEnd) {
                        TextRunCache cache=text.Breaks==null ? text.RunCache : new TextRunCache();
                        MinMaxParagraphWidth measured=Formatter.FormatMinMaxParagraphWidth(text,position,paragraph);
                        if (measured.MaxWidth>maxWidth) maxWidth=measured.MaxWidth;
                        if (measured.MinWidth>minWidth) minWidth=measured.MinWidth;
                        if (!plain) using (TextLine line=Formatter.FormatLine(text,position,300000,noWrapParagraph,null,cache)) {
                            if (line.WidthIncludingTrailingWhitespace>maxWidth) maxWidth=line.WidthIncludingTrailingWhitespace;
                            if (!raw && text.Pads!=null) {
                                for (int p=position;p<text.FormatEnd;p++) {
                                    if (!text.IsPad(p) || text.IsClosePad(p)) continue;
                                    int q=p+1;
                                    while (q<text.FormatEnd && (!text.IsPad(q) || !text.IsClosePad(q))) q++;
                                    if (q<text.FormatEnd) {
                                        double keyW=line.GetDistanceFromCharacterHit(new CharacterHit(q+1,0))-line.GetDistanceFromCharacterHit(new CharacterHit(p,0));
                                        if (keyW>minWidth) minWidth=keyW;
                                    }
                                    p=q;
                                }
                            }
                        }
                    }
                    if (breakAt<0) break;
                    position=breakAt+1;
                    breakAt=text.NextBreak(position);
                    text.FormatEnd=breakAt<0 ? text.Text.Length : breakAt;
                }
            } finally { text.FormatEnd=text.Text.Length; }
            rawMax=maxWidth;
            return new CellMetric {
                Preferred=maxWidth>0 ? Math.Ceiling(maxWidth+1.05) : 0,
                Minimum=minWidth>0 ? Math.Ceiling(minWidth+1.05) : 0
            };
        }
        internal UIElement ImageObject(Replacement replacement) {
            UIElement element = images.Object(replacement.Source, replacement.Label);
            Image image = element as Image;
            BitmapSource bitmap = image == null ? null : image.Source as BitmapSource;
            if (bitmap != null && (replacement.ImageWidth > 0 || replacement.ImageHeight > 0)) {
                double width, height;
                InlineHtml.ImageSize(bitmap.Width, bitmap.Height, replacement.ImageWidth, replacement.ImageHeight,
                    Math.Max(1, View.ActualWidth - 24), out width, out height);
                if (width > 0 && height > 0) { image.Width = width; image.Height = height; }
                image.Stretch = Stretch.Fill; image.StretchDirection = StretchDirection.Both;
            }
            return element;
        }
        internal BitmapSource CellBitmap(string source,out double width,out double height) {
            return images.CellBitmap(source,out width,out height);
        }
        internal MathVisual CellMath(string latex, TextRunProperties properties) {
            if (properties==null || !MathRender.Check(latex)) return null;
            MathVisual visual=MathRender.Get(latex,false,properties.FontRenderingEmSize,properties.ForegroundBrush,Options.Family);
            return visual.Error || visual.Drawing==null || visual.Width<=0 || visual.Height<=0 ? null : visual;
        }
        internal double CellMathWidth(string latex, double fontSize) {
            if (!MathRender.Check(latex)) return 0;
            MathVisual visual=MathRender.Get(latex,false,fontSize,Colors.Foreground,Options.Family);
            return visual.Error || visual.Drawing==null || visual.Width<=0 || visual.Height<=0 ? 0 : visual.Width;
        }
        internal bool UsesImage(Uri uri) {
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                LineInfo info = Info(line.FirstDocumentLine);
                foreach (Replacement replacement in info.Replacements) {
                    if (replacement.Kind == ReplacementKind.Image && images.SameUri(replacement.Source, uri)) return true;
                }
            }
            return false;
        }
        internal void RedrawImages() {
            if (disposed) return;
            foreach (VisualLine line in visible) {
                if (line.IsDisposed || line.FirstDocumentLine.IsDeleted) continue;
                LineInfo info = Info(line.FirstDocumentLine);
                foreach (Replacement replacement in info.Replacements) {
                    if (replacement.Kind != ReplacementKind.Image) continue;
                    if (info.Table) {
                        info.Row = null;
                        TableLayout table = FindTable(info.TableStart);
                        if (table != null && !table.PendingRemeasure) {
                            table.PendingRemeasure = true;
                            tableIdle.Stop();
                            tableIdle.Start();
                        }
                    }
                    View.Redraw(line);
                    break;
                }
            }
        }
        internal void ToggleTask(DocumentLine line, int column) {
            if (disposed || Options.Busy || Editor.Document != Document || line.IsDeleted || column + 2 >= line.Length) return;
            int offset = line.Offset + column;
            if (Document.GetCharAt(offset) != '[' || Document.GetCharAt(offset + 2) != ']') return;
            char value = Document.GetCharAt(offset + 1);
            if (value != ' ' && value != 'x' && value != 'X') return;
            string replacement = value == ' ' ? "x" : " ";
            if (Options.ReadOnly) DocumentHistory.ReplaceReadingCheckbox(Document, offset + 1, replacement);
            else Document.Replace(offset + 1, 1, replacement);
        }
        internal string LinkAt(int offset) {
            if (disposed || offset < 0 || offset > Document.TextLength) return null;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            if (info.Links == null) return null;
            foreach (LinkPart link in info.Links) {
                int start = line.Offset + link.Start;
                if (link.Length == 0 ? offset == start && !Raw(line) : offset >= start && offset < start + link.Length) return link.Url;
            }
            return null;
        }
        internal string LinkTipAt(int offset) {
            if (disposed || offset < 0 || offset > Document.TextLength) return null;
            DocumentLine line = Document.GetLineByOffset(offset);
            if (Raw(line)) return null;
            string url = LinkAt(offset);
            if (url == null) {
                LineInfo info = Info(line);
                if (info.Hints != null) foreach (HintPart hint in info.Hints)
                    if (offset - line.Offset >= hint.Start && offset - line.Offset < hint.Start + hint.Length) return hint.Text;
                return null;
            }
            bool readOnly = Options.ReadOnly || Editor.IsReadOnly;
            string gesture = readOnly ? "클릭" : "Ctrl+클릭";
            Func<string,string> translate = Options.Translate;
            return LinkTipTarget(url) + " | " + (translate == null ? gesture : translate(gesture));
        }
        string LinkTipTarget(string url) {
            if (url.StartsWith("#^",StringComparison.Ordinal)) {
                string note = LinkTipDefinition(url.Substring(2),true);
                return note == null ? url : note;
            }
            if (url.StartsWith("#ref:",StringComparison.Ordinal)) {
                CurrentFootnotes();
                return "[^"+url.Substring(5)+"]";
            }
            if (url.StartsWith("ref:",StringComparison.Ordinal)) {
                string target = LinkTipDefinition(url.Substring(4),false);
                return target == null ? url : target;
            }
            return url;
        }
        async void QueueFootnotes() {
            if (disposed || footnotesScanning) return;
            footnotesScanning = true;
            object version = Document.Version;
            ITextSource snapshot = Document.CreateSnapshot();
            bool retry = false;
            try {
                await Task.Yield();
                if (disposed) return;
                var result = await Task.Run(delegate {
                    var map = ScanFootnotes(snapshot);
                    return Tuple.Create(map, ReferenceDestinations(map));
                });
                if (disposed) return;
                if (!Object.ReferenceEquals(version, Document.Version)) {
                    if (!Object.ReferenceEquals(pendingFootnoteVersion, Document.Version)) {
                        ClearPendingFootnote();
                    }
                    retry = hoverOffset >= 0 || pendingFootnoteId != null || referenceIndexRequested;
                    return;
                }
                footnotes = result.Item1; footnotesVersion = version;
                PublishReferenceDestinations(result.Item2, version);
                if (pendingFootnoteId != null && Object.ReferenceEquals(pendingFootnoteVersion, version))
                    CompletePendingFootnote(footnotes);
                if (hoverOffset >= 0) {
                    int offset = hoverOffset; bool ctrl = hoverCtrl, readOnly = hoverReadOnly;
                    hoverOffset = -1;
                    UpdateLinkHover(offset, ctrl, readOnly);
                }
            } catch (Exception) {
                if (Object.ReferenceEquals(pendingFootnoteVersion, version)) {
                    ClearPendingFootnote();
                } else if (pendingFootnoteId != null && Object.ReferenceEquals(pendingFootnoteVersion, Document.Version)) retry = true;
            }
            finally {
                if (disposed) ClearPendingFootnote();
                footnotesScanning = false;
                if (retry && !disposed) QueueFootnotes();
            }
        }
#if PROBES
        [ThreadStatic] internal static int ReferenceScansProbe;
#endif
        internal static Dictionary<string,FootnoteEntry> ScanFootnotes(ITextSource snapshot, bool linksOnly = false) {
#if PROBES
            ReferenceScansProbe++;
#endif
            var map = new Dictionary<string,FootnoteEntry>(StringComparer.OrdinalIgnoreCase);
            FootnoteEntry bodyEntry = null;
            WalkBlocks(snapshot, System.Threading.CancellationToken.None, delegate(StreamBlockLine line) {
                string text = line.Text;
                if (bodyEntry != null) {
                    if (ReferenceTable.FootnoteContinuationStart(text) >= 0) bodyEntry.BodyEnd = line.Offset + line.Length;
                    else bodyEntry = null;
                }
                if (line.Length < 4 || line.Length > ParseLimit) return;
                string definitionId, body; bool note;
                if (ReferenceTable.CanDefine(line.Block) && MarkdownPlainText.TryDefinition(text, out definitionId, out body, out note)) {
                    if (note && linksOnly) return;
                    FootnoteEntry entry = FootnotesEntry(map, note ? definitionId : ReferenceTable.LinkId(definitionId));
                    if (note) {
                        if (entry.LineNumber == 0) {
                            entry.LineNumber = line.LineNumber;
                            entry.BodyStart = line.Offset + text.Length - body.Length;
                            entry.BodyEnd = line.Offset + line.Length;
                            bodyEntry = entry;
                        }
                    } else {
                        if (entry.LinkLineNumber == 0) {
                            entry.LinkLineNumber = line.LineNumber;
                            entry.LinkDestination = ImageSource(body);
                        }
                        return;
                    }
                }
                if (linksOnly || line.Block.InFence || line.Block.InFrontMatter || line.Block.InHtmlPre ||
                    line.Block.InHtmlTable || line.Block.InMath || text.IndexOf("[^", StringComparison.Ordinal) < 0) return;
                LineInfo inline = ParseInlineText(text, line.Block.InTable);
                if (inline.Links == null) return;
                foreach (LinkPart link in inline.Links) {
                    if (link.Url == null || !link.Url.StartsWith("#^", StringComparison.Ordinal) ||
                        link.Length != link.Url.Length + 1 || text[link.Start] != '[' || text[link.Start + 1] != '^') continue;
                    FootnoteEntry entry = FootnotesEntry(map, link.Url.Substring(2));
                    if (entry.FirstReference < 0) entry.FirstReference = line.Offset + link.Start;
                }
            });
            return map;
        }
        static FootnoteEntry FootnotesEntry(Dictionary<string,FootnoteEntry> map,string id) {
            FootnoteEntry entry;
            if (!map.TryGetValue(id, out entry)) { entry = new FootnoteEntry(); map.Add(id, entry); }
            return entry;
        }
        internal static bool CanScanReferencesSynchronously(TextDocument document) {
            return document.TextLength <= ShortcutReferenceLimit;
        }
#if PROBES
        internal int FenceLanguageBodyChecks;
#endif
        internal string ResolveFenceLanguage(DocumentLine line) {
            int number = line.LineNumber;
            if (!ResolveThrough(number)) return null;
#if PROBES
            FenceLanguageBodyChecks++;
#endif
            BlockState before = blocks.Before(number);
            if (before.Fence == '\0' || before.FenceStart == null) return null;
#if PROBES
            FenceLanguageBodyChecks++;
#endif
            return blocks.After(number).Fence == '\0' ? null : LiveCodeHighlight.FenceLanguage(ShortText(Document, before.FenceStart));
        }
        bool definitionVisualPending;
        Dictionary<string,FootnoteEntry> publishedDefinitionLines;
        internal bool RegisteredDefinition(DocumentLine line, string id, bool note) {
            referenceLookupSeen = true;
            if (!note) id = ReferenceTable.LinkId(id);
            if (footnotes != null && Object.ReferenceEquals(footnotesVersion, Document.Version)) {
                FootnoteEntry current;
                return footnotes.TryGetValue(id, out current) && (note ? current.LineNumber : current.LinkLineNumber) == line.LineNumber;
            }
            definitionVisualPending = true;
            if (referenceIdle == null || !referenceIdle.IsEnabled) ScheduleReferenceScan();
            if (publishedDefinitionLines != null) {
                FootnoteEntry published;
                if (publishedDefinitionLines.TryGetValue(id, out published))
                    return (note ? published.LineNumber : published.LinkLineNumber) == line.LineNumber;
            }
            return false;
        }
        Dictionary<string,FootnoteEntry> CurrentFootnotes() {
            if (footnotes != null && Object.ReferenceEquals(footnotesVersion, Document.Version)) return footnotes;
            if (!CanScanReferencesSynchronously(Document)) { QueueFootnotes(); return null; }
            footnotes = ScanFootnotes(Document.CreateSnapshot()); footnotesVersion = Document.Version;
            return footnotes;
        }
        string LinkTipDefinition(string id,bool note) {
            if (!note && id != null) id = ReferenceTable.LinkId(id);
            if (String.IsNullOrEmpty(id)) return null;
            var map = CurrentFootnotes();
            if (map == null) return null;
            FootnoteEntry entry;
            if (!map.TryGetValue(id, out entry)) return null;
            int number = note ? entry.LineNumber : entry.LinkLineNumber;
            if (number <= 0 || number > Document.LineCount) return null;
            if (!note) return MarkdownPlainText.DefinitionDestination(Document.GetText(Document.GetLineByNumber(number)), id);
            if (entry.BodyStart >= entry.BodyEnd) return null;
            string rest = Document.GetText(entry.BodyStart, entry.BodyEnd - entry.BodyStart).Trim();
            string plain = MarkdownPlainText.Convert(rest).Trim();
            if (plain.Length == 0) return null;
            if (plain.Length > 300) plain = plain.Substring(0,300)+"…";
            return plain;
        }
        internal bool ReferenceLabelDefined(string label) {
            string destination;
            return TryReferenceDestination(label, out destination);
        }
        internal bool TryReferenceDestination(string label, out string destination) {
            label = ReferenceTable.LinkId(label);
            if (referenceCapture != null) referenceCapture.Add(label);
            var destinations = ReferenceDestinationsForParse();
            destination = null;
            return destinations != null && destinations.TryGetValue(label, out destination);
        }
        internal Dictionary<string,string> CurrentReferenceDestinations() {
            return Object.ReferenceEquals(referenceDestinationsVersion, Document.Version) ? referenceDestinations : null;
        }
        internal Dictionary<string,string> ReferenceDestinationsForParse() {
            referenceLookupSeen = true;
            if (CurrentReferenceDestinations() == null && (referenceIdle == null || !referenceIdle.IsEnabled)) ScheduleReferenceScan();
            return referenceDestinations;
        }
        void ScheduleReferenceScan() {
            if (referenceScan != null || disposed) return;
            if (Document.TextLength <= PromptReferenceScanLimit) QueueReferenceScan();
            else StartReferenceIdle();
        }
        void StartReferenceIdle() {
            if (referenceIdle == null) {
                referenceIdle = new DispatcherTimer(DispatcherPriority.Background, View.Dispatcher);
                referenceIdle.Interval = TimeSpan.FromMilliseconds(250);
                referenceIdle.Tick += ReferenceIdle;
            }
            referenceIdle.Stop();
            referenceIdle.Start();
        }
        void ReferenceIdle(object sender, EventArgs e) {
            referenceIdle.Stop();
            if (disposed) return;
            if (referenceDestinations != null && Object.ReferenceEquals(referenceDestinationsVersion, Document.Version) && !definitionVisualPending) return;
            QueueReferenceScan();
        }
        void QueueReferenceScan() {
            if (referenceScan != null || disposed) return;
            referenceScan = View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                referenceScan = null;
                if (disposed) return;
                object version = Document.Version;
                if (footnotes != null && Object.ReferenceEquals(footnotesVersion, version)) {
                    PublishReferenceDestinations(ReferenceDestinations(footnotes), version);
                } else if (Document.TextLength <= PromptReferenceScanLimit) {
                    var map = CurrentFootnotes();
                    if (map != null) PublishReferenceDestinations(ReferenceDestinations(map), version);
                } else {
                    referenceIndexRequested = true;
                    QueueFootnotes();
                }
            }));
        }
        internal static Dictionary<string,string> ReferenceDestinations(Dictionary<string,FootnoteEntry> map) {
            var destinations = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in map) if (entry.Value.LinkLineNumber > 0) destinations.Add(entry.Key, entry.Value.LinkDestination);
            return destinations;
        }
        static bool SameDefinitionLines(Dictionary<string,FootnoteEntry> left, Dictionary<string,FootnoteEntry> right) {
            if (Object.ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount == 0 && rightCount == 0) return true;
            if (left == null || right == null || leftCount != rightCount) return false;
            foreach (var pair in left) {
                FootnoteEntry entry;
                if (!right.TryGetValue(pair.Key, out entry) || pair.Value.LineNumber != entry.LineNumber ||
                    pair.Value.LinkLineNumber != entry.LinkLineNumber) return false;
            }
            return true;
        }
        void PublishReferenceDestinations(Dictionary<string,string> destinations, object version) {
            if (disposed || !Object.ReferenceEquals(version, Document.Version)) return;
            var changedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (referenceDestinations != null) foreach (var entry in referenceDestinations) {
                string next;
                if (!destinations.TryGetValue(entry.Key, out next) || !String.Equals(entry.Value, next, StringComparison.Ordinal))
                    changedIds.Add(entry.Key);
            }
            foreach (var entry in destinations) {
                string previous;
                if (referenceDestinations == null || !referenceDestinations.TryGetValue(entry.Key, out previous) ||
                    !String.Equals(previous, entry.Value, StringComparison.Ordinal)) changedIds.Add(entry.Key);
            }
            bool changed = changedIds.Count > 0 || definitionVisualPending ||
                !SameDefinitionLines(publishedDefinitionLines, footnotes);
            definitionVisualPending = false;
            publishedDefinitionLines = footnotes;
            referenceDestinations = destinations;
            referenceDestinationsVersion = version;
            referenceIndexRequested = false;
            if (changed) {
                referenceIdsGeneration++;
                ReleaseVisibleSearchCache();
                RefreshReferenceLines(changedIds);
                var handler = SearchProjectionChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }
        void RefreshReferenceLines(HashSet<string> changedIds) {
            if (disposed) return;
            InvalidateReferenceRun();
            foreach (TableLayout table in tables) {
                if (table.Start.IsDeleted) continue;
                bool affected = false;
                var stale = new List<DocumentLine>();
                var updates = new List<KeyValuePair<DocumentLine,HashSet<string>>>();
                foreach (var entry in table.ReferenceRows) {
                    DocumentLine line = entry.Key;
                    if (line.IsDeleted) { stale.Add(line); continue; }
                    if (!entry.Value.Overlaps(changedIds)) continue;
                    string text = ShortText(Document, line);
                    var info = new LineInfo { Text = text, Cells = SplitCells(text), Table = true };
                    ParseInline(info, 0, this);
                    if (info.ReferenceIds == null || info.ReferenceIds.Count == 0) stale.Add(line);
                    else updates.Add(new KeyValuePair<DocumentLine,HashSet<string>>(line, info.ReferenceIds));
                    if (info.ReferenceIds == null || !info.ReferenceIds.Overlaps(changedIds)) continue;
                    InvalidateTableRowCaches(table, info);
                    affected = true;
                }
                foreach (DocumentLine line in stale) table.ReferenceRows.Remove(line);
                foreach (var entry in updates) table.ReferenceRows[entry.Key] = entry.Value;
                if (affected) QueueTableRemeasure(table);
            }
            lines.Clear(); previousRowLine = null; previousRow = null;
            View.Redraw();
        }
        internal bool LinkTipShown { get { return linkTip!=null && linkTip.IsOpen; } }
        internal string LinkTipText { get { return LinkTipShown ? linkTipText : null; } }
        internal bool UpdateLinkHover(int offset,bool ctrl,bool readOnly) {
            if (disposed) return false;
            if (offset==hoverOffset && ctrl==hoverCtrl && readOnly==hoverReadOnly) return LinkTipShown;
            hoverOffset = offset; hoverCtrl = ctrl; hoverReadOnly = readOnly;
#if PROBES
            LinkHoverChecks++;
#endif
            string text = offset<0 ? null : LinkTipAt(offset);
            if (text==null) { HideLinkTip(); SetLinkCursor(false); return false; }
            ShowLinkTip(text);
            SetLinkCursor((readOnly || ctrl) && offset >= 0 && LinkAt(offset) != null);
            return true;
        }
        void ShowLinkTip(string text) {
            if (linkTip==null) {
                linkTip=new ToolTip { Placement=System.Windows.Controls.Primitives.PlacementMode.Mouse, PlacementTarget=View, StaysOpen=true, HasDropShadow=false, HorizontalOffset=4, VerticalOffset=2, MaxWidth=560 };
                linkTip.Content=new TextBlock { TextWrapping=TextWrapping.Wrap, MaxWidth=520 };
            }
            TextBlock content = linkTip.Content as TextBlock;
            if (content!=null && content.Text==text && linkTip.IsOpen) return;
            linkTipText = text;
            if (content!=null) content.Text = text; else linkTip.Content = text;
            linkTip.IsOpen = true;
        }
        internal void HideLinkTip() {
            if (linkTip!=null && linkTip.IsOpen) linkTip.IsOpen = false;
        }
        void SetLinkCursor(bool hand) {
            linkHand = hand;
            ApplyHoverCursor();
        }
        void ApplyHoverCursor() {
            bool hand = linkHand || codeCopyOnIcon || detailsHand || tocHand;
            if (hand) {
                if (linkCursorSet) return;
                oldLinkCursor = View.ReadLocalValue(FrameworkElement.CursorProperty);
                linkCursorSet = true;
                View.Cursor = Cursors.Hand;
            } else if (linkCursorSet) {
                linkCursorSet = false;
                if (oldLinkCursor==DependencyProperty.UnsetValue) View.ClearValue(FrameworkElement.CursorProperty);
                else View.Cursor = (Cursor)oldLinkCursor;
            }
        }
        void ClearHoverVisuals() {
            detailsHand=false; tocHand=false; hoverOffset=-1; HideLinkTip(); SetLinkCursor(false); ClearCodeCopyHover();
        }
        void ClearPointerHover() {
            hasHoverPoint=false; ClearHoverVisuals();
        }
        bool IsPointerButtonPressed() {
#if PROBES
            if (PointerHeldProbe != null) return PointerHeldProbe();
#endif
            return Mouse.LeftButton != MouseButtonState.Released ||
                Mouse.RightButton != MouseButtonState.Released ||
                Mouse.MiddleButton != MouseButtonState.Released ||
                Mouse.XButton1 != MouseButtonState.Released ||
                Mouse.XButton2 != MouseButtonState.Released;
        }
        void RefreshHoverAt(Point point,bool ctrl,bool shift) {
            if (disposed || Editor.Document!=Document) return;
            if (IsPointerButtonPressed()) { ClearHoverVisuals(); return; }
            DetailsFold.Block details;
            detailsHand=DetailsHit(point,ctrl,shift,out details);
            int tocEntry;
            tocHand=!detailsHand && TocJump!=null && TocEntryAt(point,out tocEntry);
            ApplyHoverCursor();
            if (detailsHand || tocHand) { hoverOffset=-1; HideLinkTip(); SetLinkCursor(false); ClearCodeCopyHover(); return; }
            int offset = LinkHitOffset(point);
            UpdateLinkHover(offset,ctrl,Options.ReadOnly||Editor.IsReadOnly);
            UpdateCodeCopyHover(point,offset);
        }
        void LinkMouseMove(object sender,MouseEventArgs e) {
            if (disposed || Editor.Document!=Document) return;
            if (IsPointerButtonPressed()) {
                ClearPointerHover(); return;
            }
            Point point=e.GetPosition(View);
            hasHoverPoint=true; hoverPoint=point;
            RefreshHoverAt(point,(Keyboard.Modifiers&ModifierKeys.Control)!=0,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
        }
        void LinkMouseUp(object sender,MouseButtonEventArgs e) {
            if (disposed || Editor.Document!=Document) return;
            if (e.ChangedButton!=MouseButton.Left || IsPointerButtonPressed() || !View.IsMouseOver || !View.VisualLinesValid) return;
            Point point=e.GetPosition(View);
            hasHoverPoint=true; hoverPoint=point;
            RefreshHoverAt(point,(Keyboard.Modifiers&ModifierKeys.Control)!=0,(Keyboard.Modifiers&ModifierKeys.Shift)!=0);
        }
        void LinkMouseLeave(object sender,MouseEventArgs e) {
            ClearPointerHover();
        }
        bool IsFoldedMermaidOpener(DocumentLine opener) {
            if (opener==null||opener.IsDeleted) return false;
            LineInfo info=Info(opener);
            return info!=null&&info.Mermaid&&MermaidFoldedPicture(opener)!=null;
        }
        bool CodeBlockAt(DocumentLine line,out int first,out int last) {
            first=last=0;
            LineInfo info;
            if (!lines.TryGetValue(line,out info)) {
                if (!blocks.HasResolvedBefore(line.LineNumber)) return false;
                info=Info(line);
            }
            if (!info.Code) return false;
            DocumentLine top=info.FenceLine&&info.Before.Fence=='\0' ? line : info.Before.FenceStart;
            if (top==null || top.IsDeleted || IsFoldedMermaidOpener(top)) return false;
            first=top.LineNumber;
            last=line.LineNumber;
            return true;
        }
        internal double CodeOpenerGap(VisualLine row) {
            if (row==null||row.IsDisposed||row.FirstDocumentLine.IsDeleted) return 0;
            LineInfo info=Info(row.FirstDocumentLine);
            if (info==null||!info.Code||!info.FenceLine||info.Before.Fence!='\0') return 0;
            DocumentLine above=row.FirstDocumentLine.PreviousLine;
            LineInfo aboveInfo=above==null?null:Info(above);
            if (aboveInfo!=null&&aboveInfo.Code&&aboveInfo.FenceLine&&aboveInfo.Before.Fence!='\0')
                return Math.Min(6,row.Height/3);
            return 0;
        }
        internal bool CodeCopyGeometry(int openerLine,double width,out Rect iconBox,out Rect square) {
            iconBox=Rect.Empty;
            square=Rect.Empty;
            if (!View.VisualLinesValid||width<=0||openerLine<1||openerLine>Document.LineCount) return false;
            if (IsFoldedMermaidOpener(Document.GetLineByNumber(openerLine))) return false;
            foreach (VisualLine visual in View.VisualLines) {
                if (visual.IsDisposed||visual.FirstDocumentLine.LineNumber!=openerLine) continue;
                double gap=CodeOpenerGap(visual);
                double bandTop=visual.VisualTop-View.VerticalOffset+gap;
                double bandHeight=Math.Max(0,visual.Height-gap);
                double squareSize=Math.Min(22,bandHeight);
                if (squareSize<4) return false;
                double iconSize=Math.Min(16,Math.Max(0,squareSize-2));
                if (iconSize<=0) return false;
                double squareX=Math.Max(0,width-3-squareSize);
                double squareY=bandTop+(bandHeight-squareSize)/2;
                double pad=(squareSize-iconSize)/2;
                square=new Rect(squareX,squareY,squareSize,squareSize);
                iconBox=new Rect(squareX+pad,squareY+pad,iconSize,iconSize);
                return true;
            }
            return false;
        }
        internal bool CodeCopyIconRect(int openerLine,out Rect rect) {
            Rect iconBox;
            return CodeCopyGeometry(openerLine,View.ActualWidth,out iconBox,out rect);
        }
        void SetCodeCopyHover(int opener,bool onIcon) {
            if (codeCopyOpener==opener&&codeCopyOnIcon==onIcon) return;
            if (opener<0) { codeCopyFirst=codeCopyLast=-1;codeCopyFlash=-1; }
            else if (opener!=codeCopyOpener) codeCopyFlash=-1;
            codeCopyOpener=opener;codeCopyOnIcon=onIcon;
            if (!disposed) { View.InvalidateVisual();ApplyHoverCursor(); }
        }
        void ClearCodeCopyHover() {
            if (codeCopyOpener<0&&!codeCopyOnIcon) return;
            codeCopyFirst=codeCopyLast=codeCopyOpener=-1;
            codeCopyOnIcon=false;codeCopyFlash=-1;
            if (!disposed) { View.InvalidateVisual();ApplyHoverCursor(); }
        }
        void UpdateCodeCopyHover(Point point,int offset) {
            if (disposed) return;
            if (offset<0) { SetCodeCopyHover(-1,false);return; }
            DocumentLine line=Document.GetLineByOffset(offset);
            int number=line.LineNumber;
            int opener=codeCopyOpener;
            if (opener<0||number<codeCopyFirst||number>codeCopyLast) {
                int first,last;
                if (!CodeBlockAt(line,out first,out last)) { SetCodeCopyHover(-1,false);return; }
                codeCopyFirst=number;codeCopyLast=last;opener=first;
            } else if (opener<1||opener>Document.LineCount||IsFoldedMermaidOpener(Document.GetLineByNumber(opener))) {
                SetCodeCopyHover(-1,false);return;
            }
            Rect rect;
            bool onIcon=CodeCopyIconRect(opener,out rect)&&rect.Contains(point);
            SetCodeCopyHover(opener,onIcon);
        }
        void CodeCopyMouseDown(object sender,MouseButtonEventArgs e) {
            if (disposed||Options.Busy||e.ChangedButton!=MouseButton.Left) return;
            ICSharpCode.AvalonEdit.TextViewPosition? position=Editor.GetPositionFromPoint(e.GetPosition(Editor));
            if (position==null) { ClearCodeCopyHover();return; }
            UpdateCodeCopyHover(e.GetPosition(View),Document.GetOffset(position.Value.Location));
            if (!codeCopyOnIcon||codeCopyOpener<0) return;
            if ((Keyboard.Modifiers&ModifierKeys.Shift)!=0) return;
            e.Handled=true;
            Editor.Focus();
            CopyCodeBlock(codeCopyOpener);
        }
        async void CopyCodeBlock(int openerNumber) {
            if (openerNumber<1||openerNumber>Document.LineCount) return;
            int request=++codeCopyRequest;
            object version=Document.Version;
            DocumentLine opener=Document.GetLineByNumber(openerNumber);
            char fence='\0';int fenceLength=0;bool fenceLine;
            if (!StepFence(Document,opener,ref fence,ref fenceLength,out fenceLine) || !fenceLine) return;
            int start=-1,end=-1,count=0;
            for (DocumentLine line=opener.NextLine;line!=null;line=line.NextLine) {
                StepFence(Document,line,ref fence,ref fenceLength,out fenceLine);
                if (fenceLine) break;
                if (start<0) start=line.Offset;
                end=line.EndOffset;
                if (++count%128==0) {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    if (disposed || Editor.Document!=Document || !Object.ReferenceEquals(version,Document.Version) || request!=codeCopyRequest) return;
                }
            }
            string content=start<0?null:FenceBodyText(Document,start,end);
            if (content==null) return;
            bool copied;
            copied=ClipboardRetry.TrySetText(content);
            Func<string,string> translate=Options.Translate;
            Action<string> notice=Options.Notice;
            if (!copied) {
                if (notice!=null) notice(translate==null?"클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요.":translate("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
                return;
            }
            string message=translate==null?"코드를 복사했습니다":translate("코드를 복사했습니다");
            if (notice!=null) notice(message);
            codeCopyFlash=openerNumber;
            if (codeCopyTimer==null) {
                codeCopyTimer=new DispatcherTimer(DispatcherPriority.Background,View.Dispatcher);
                codeCopyTimer.Interval=TimeSpan.FromSeconds(1.2);
                codeCopyTimer.Tick+=CodeCopyTick;
            }
            codeCopyTimer.Stop();codeCopyTimer.Start();
            if (!disposed) View.InvalidateVisual();
        }
        void CodeCopyTick(object sender,EventArgs e) {
            codeCopyTimer.Stop();
            if (codeCopyFlash<0) return;
            codeCopyFlash=-1;
            if (!disposed) View.InvalidateVisual();
        }
        void LinkModifierChanged(object sender,KeyEventArgs e) {
            if (e.IsRepeat) return;
            if (e.Key!=Key.LeftCtrl && e.Key!=Key.RightCtrl && e.Key!=Key.LeftShift && e.Key!=Key.RightShift) return;
            if (!hasHoverPoint && hoverOffset<0) return;
            View.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate {
                if (disposed) return;
                if (IsPointerButtonPressed()) { ClearHoverVisuals(); return; }
                bool ctrl = (Keyboard.Modifiers&ModifierKeys.Control)!=0;
                bool shift = (Keyboard.Modifiers&ModifierKeys.Shift)!=0;
                if (hasHoverPoint) { RefreshHoverAt(hoverPoint,ctrl,shift); return; }
                if (hoverOffset<0 || ctrl==hoverCtrl) return;
                hoverCtrl = ctrl;
                SetLinkCursor((hoverReadOnly || ctrl) && LinkAt(hoverOffset) != null);
            }));
        }
        internal bool InCode(int offset) {
            if (disposed || offset < 0 || offset > Document.TextLength) return false;
            return Info(Document.GetLineByOffset(offset)).Code;
        }
        internal void FormatAt(int offset, out bool bold, out bool italic, out bool strike, out bool code, out int heading) {
            bool highlight;
            FormatAt(offset, out bold, out italic, out strike, out code, out highlight, out heading);
        }
        internal int TypingStyleRelative(DocumentLine line, LineInfo info, int offset) {
            if (line == null) return 0;
            int relative = offset - line.Offset;
            if (info == null || info.Text == null) return relative;
            int start, end;
            if (HiddenCloseRun(info, relative, out start, out end)) {
                if (!AllClosingRunEnded(info, offset, start, end)) return start;
                return relative;
            }
            if (closeSpacePending && offset == closeSpaceCaret &&
                closeSpaceStart >= line.Offset && closeSpaceStart <= line.Offset + info.Text.Length &&
                PendingCloseSpaceIntact())
                return closeSpaceStart - line.Offset;
            return relative;
        }
        internal void FormatAt(int offset, out bool bold, out bool italic, out bool strike, out bool code, out bool highlight, out int heading) {
            bool underline;
            FormatAt(offset, out bold, out italic, out strike, out code, out highlight, out underline, out heading);
        }
        internal void FormatAt(int offset, out bool bold, out bool italic, out bool strike, out bool code, out bool highlight, out bool underline, out int heading) {
            bold = italic = strike = code = highlight = underline = false;
            heading = 0;
            if (disposed || offset < 0 || offset > Document.TextLength) return;
            DocumentLine line = Document.GetLineByOffset(offset);
            LineInfo info = Info(line);
            heading = info.Heading;
            int relative = TypingStyleRelative(line, info, offset);
            foreach (StyledPart part in info.Styles) {
                if (relative < part.Start || relative > part.Start + part.Length) continue;
                bold |= (part.Style & Style.Bold) != 0;
                italic |= (part.Style & Style.Italic) != 0;
                strike |= (part.Style & Style.Strike) != 0;
                code |= (part.Style & Style.Code) != 0;
                highlight |= (part.Style & Style.Highlight) != 0;
                underline |= (part.Style & Style.Underline) != 0;
            }
            if (EndedCloseStateValid(offset)) {
                for (int i = 0; i < closeEndMarkers.Count; i++) {
                    string ended = MarkdownInlineSpans.CanonicalEmphasisMarker(closeEndMarkers[i]);
                    if (ended == "**") bold = false;
                    else if (ended == "*") italic = false;
                    else if (ended == "~~") strike = false;
                    else if (ended == "==") highlight = false;
                    else if (ended == "`") code = false;
                    else if (UnderlineClosingMarker(ended)) underline = false;
                }
            }
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            CancelBlockWarmup();
            ClearPendingFootnote();
            ClearDelimiterSections();
            ClearReferenceSections();
            ResetDetailsLayout();
            Document.Changing -= DocumentChanging;
            Document.Changed -= DocumentChanged;
            Document.UpdateFinished -= DocumentUpdateFinished;
            View.SizeChanged -= ViewSizeChanged;
            if (tableWork != null) { tableWork.Abort(); tableWork = null; }
            if (widthRedraw != null) { widthRedraw.Abort(); widthRedraw = null; }
            if (formatterRedraw != null) { formatterRedraw.Abort(); formatterRedraw = null; }
            if (caretGuardWork != null) { caretGuardWork.Abort(); caretGuardWork = null; }
            if (tableIdle != null) { tableIdle.Stop(); tableIdle.Tick -= TableIdle; }
            if (referenceIdle != null) { referenceIdle.Stop(); referenceIdle.Tick -= ReferenceIdle; }
            if (referenceScan != null) { referenceScan.Abort(); referenceScan = null; }
            tables.Clear();
            glyphs.Clear();
            Formatter.Dispose();
            images.Dispose();
            Editor.TextArea.Caret.PositionChanged -= ActiveChanged;
            Editor.TextArea.SelectionChanged -= ActiveChanged;
            Editor.TextArea.RemoveHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler(ResetTableVerticalOnClick));
            View.PreviewMouseMove -= LinkMouseMove;
            View.PreviewMouseUp -= LinkMouseUp;
            View.MouseLeave -= LinkMouseLeave;
            Editor.PreviewKeyDown -= LinkModifierChanged;
            Editor.PreviewKeyUp -= LinkModifierChanged;
            if (codeCopyTimer != null) { codeCopyTimer.Stop(); codeCopyTimer.Tick -= CodeCopyTick; codeCopyTimer = null; }
            codeCopyFirst=codeCopyLast=codeCopyOpener=-1;codeCopyOnIcon=false;codeCopyFlash=-1;
            detailsHand=false; tocHand=false;
            HideLinkTip();
            linkTip=null;
            SetLinkCursor(false);
            Editor.TextArea.PreviewMouseLeftButtonDown -= TextAreaPreviewMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown -= CodeCopyMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonUp -= TextAreaPreviewMouseUp;
            Editor.TextArea.PreviewMouseMove -= TableCaretDrag;
            Editor.TextArea.PreviewMouseMove -= WordCaretDrag;
            if (tableDragAnchor>=0) { tableDragAnchor=-1;tableDragPointerGuard=false; if (Editor.TextArea.IsMouseCaptured) Editor.TextArea.ReleaseMouseCapture(); }
            if (wordDrag) { EndWordDrag(); }
            if (wordScrollTimer != null) { wordScrollTimer.Stop(); wordScrollTimer.Tick -= WordScrollTick; wordScrollTimer=null; }
            if (dragScrollTimer != null) { dragScrollTimer.Stop(); dragScrollTimer.Tick -= DragScrollTick; dragScrollTimer=null; }
            Editor.TextArea.LostMouseCapture -= TextAreaLostMouseCapture;
            Editor.TextArea.PreviewKeyDown -= TextAreaKeyInput;
            Editor.TextArea.PreviewTextInput -= TextAreaKeyInput;
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,DetailsArrowNavigation);
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,HeaderLineEnd);
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,TableCaretNavigation);
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,HiddenRunLeft);
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,DocumentStartHome);
            CommandManager.RemovePreviewExecutedHandler(Editor.TextArea,GuardedCommandExecuted);
            Editor.TextArea.TextEntering -= GuardedTextEntering;
            Editor.TextArea.TextEntering -= HiddenCloseTypingEntering;
            Editor.TextArea.TextEntering -= HiddenCloseSpaceEntering;
            Editor.TextArea.TextEntering -= GuardedCaretEntering;
            Editor.TextArea.TextEntering -= TableGapEntering;
            Editor.TextArea.PreviewMouseLeftButtonDown -= MermaidMouseDown;
            MermaidDispose();
            Editor.TextArea.PreviewMouseLeftButtonDown -= HtmlTableMouseDown;
            HtmlTableDispose();
            Editor.TextArea.PreviewMouseLeftButtonDown -= FenceRowMouseDown;
            Editor.TextArea.PreviewMouseLeftButtonDown -= MathEndMouseDown;
            Editor.TextArea.TextEntering -= RuleTypingEntering;
            Editor.TextArea.TextEntering -= DashRuleEntering;
            Editor.TextArea.TextEntering -= SetextRuleEntering;
            Editor.TextArea.TextEntering -= FenceEnterEntering;
            Editor.PreviewKeyDown -= GuardedPreviewKeyDown;
            Editor.TextArea.TextEntered -= TableGapEntered;
            Editor.TextArea.TextEntered -= HiddenCloseSpaceEntered;
            Editor.TextArea.TextEntered -= DashRuleEntered;
            Editor.TextArea.TextEntered -= SetextRuleEntered;
            CloseDashRule();ClearDashTyping();ClearRuleTyping();
            CloseSetextRule();
            closeSpaceArm = closeSpacePending = false;
            closeSpaceArmEnded = null;
            closeWordCaret = -1;closeWordDocument = null;closeWordVersion = null;
            ClearStyleEnded();
            CloseTableGap();
            Editor.CaretGuardChangedForTable = null;
            Editor.CellClamp = null;
            Editor.CommitTextInserter = null;
            Editor.GuardedSelectionClear = null;
            Editor.RectangleEditSession = null;
            Editor.PressHandledElsewhere = null;
            Editor.TableOffsetAt = null;
            Editor.ImeStringChanged = null;
            Editor.ImeCellSpan = null;
            Editor.ImeSpanBackground = null;
            Editor.ImeStyleOffset = null;
            DetachTableCaret();
            if (releaseTimer != null) releaseTimer.Stop();
            if (referenceSync != null) { referenceSync.Abort(); referenceSync = null; }
            InvalidateReferenceRun();
            frozen = false;
            Editor.DocumentChanged -= EditorDocumentChanged;
            View.VisualLineConstructionStarting -= VisualLineConstructionStarting;
            View.VisualLinesChanged -= VisualLinesChanged;
            Editor.TextArea.TextEntered -= InputCompleted;
            TextCompositionManager.RemovePreviewTextInputStartHandler(Editor.TextArea,CompositionUpdated);
            TextCompositionManager.RemovePreviewTextInputUpdateHandler(Editor.TextArea,CompositionUpdated);
            if (compositionFrame) { CompositionTarget.Rendering-=CompositionRendering;compositionFrame=false; }
            if (compositionReapply!=null) { compositionReapply.Abort();compositionReapply=null; }
            View.LayoutUpdated -= ViewLayoutUpdated;
            View.ScrollOffsetChanged -= ViewScrollOffsetChanged;
            Editor.Loaded -= CompositionLoaded;
            Editor.Unloaded -= CompositionUnloaded;
            PresentationSource.RemoveSourceChangedHandler(Editor, CompositionSourceChanged);
            UnhookComposition();
            if (compositionWork!=null) { compositionWork.Abort(); compositionWork=null; }
            if (layoutWork!=null) { layoutWork.Abort(); layoutWork=null; }
            if (activeFlushWork!=null) { activeFlushWork.Abort(); activeFlushWork=null; }
            blocks.Rebuilt -= DocumentRebuilt;
            blocks.Dispose();
            View.ElementGenerators.Remove(markers);
            View.ElementGenerators.Remove(lazyQuotes);
            View.ElementGenerators.Remove(struts);
            View.ElementGenerators.Remove(fill);
            View.LineTransformers.Remove(transformer);
            View.LineTransformers.Remove(codeColors);
            View.BackgroundRenderers.Remove(renderer);
            if (keyboardLayer != null) View.Layers.Remove(keyboardLayer);
            selection.Dispose();
            Editor.Options.EnableRectangularSelection = oldRectangularSelection;
            View.LineHeight = oldHeight;
            lines.Clear();previousRowLine=null;previousRow=null;
            visible = new VisualLine[0];
            rawVisualLines.Clear();
            HostPaste = null;
            HostCutCopy = null;
            HasArmedTypingStyle = null;
            LinkActivated = null;
            TocJump = null;
            Edited = null;
            Toc = null;
            if (Options != null) { Options.Translate = null; Options.Notice = null; Options.TocRequested = null; Options.Toc = null; }
            attachedSessions.Remove(this);
#if PROBES
            LiveHandlerSets--;
#endif
        }
    }

    static LineInfo ParseLine(TextDocument document, DocumentLine line, BlockState before, Session session) {
        var info = new LineInfo { Text=ShortText(document, line), Before=before };
        if (session.IsFrontMatter(line.LineNumber)) {
            info.FrontMatter = true;
            if (line.LineNumber == 1 || line.LineNumber == session.FrontMatterEnd) {
                info.FrontMatterFence = true;
                info.Hide(0, line.Length);
                return info;
            }
            string front = info.Text;
            int colon = front.IndexOf(':');
            if (colon < 0) info.AddStyle(0, front.Length, Style.Muted | Style.Small, null);
            else {
                info.AddStyle(0, colon + 1, Style.SemiBold | Style.Muted | Style.Small, null);
                if (colon + 1 < front.Length) info.AddStyle(colon + 1, front.Length - colon - 1, Style.Muted | Style.Small, null);
            }
            return info;
        }
        long listNumber;
        info.HtmlAlign = HtmlAlignOf(before);
        FillHtmlBars(before, info);
        info.HtmlInPre = HtmlHas(before, HtmlPre);
        info.HtmlListKind = HtmlListOf(before, out listNumber);
        info.HtmlListNumber = listNumber;
        if (before.Math > 0) {
            info.MathRemaining = before.Math;
            info.MathOpener = before.MathStart;
            info.Hide(0, line.Length);
            return info;
        }
        int mathCount = MathOpen(document, line, before);
        if (mathCount > 0) {
            info.MathCount = mathCount;
            info.MathOpener = line;
            info.MathLatex = MathBlockSource(document, line, mathCount);
            info.Replacements.Add(new Replacement { Start=0, Length=line.Length, Kind=ReplacementKind.Math, Level=1, Source=info.MathLatex });
            return info;
        }
        string mathOne;
        if (TryOneLineMath(before, line.Length, info.Text, out mathOne)) {
            info.MathOne = true;
            MathRender.Seen = true;
            info.MathLatex = mathOne;
            info.Replacements.Add(new Replacement { Start=0, Length=line.Length, Kind=ReplacementKind.Math, Level=1, Source=mathOne });
            return info;
        }
        if (!HtmlHas(before, HtmlPre)) {
            char fence = before.Fence;
            int fenceLength = before.FenceLength;
            bool fenceLine;
            info.Code = StepFence(document, line, ref fence, ref fenceLength, out fenceLine);
            info.FenceLine = fenceLine;
            if (info.Code) {
                if (info.FenceLine) {
                    info.Hide(0, line.Length);
                    if (before.Fence == '\0' && line.Length <= 64 && MermaidRender.IsMermaidFence(info.Text)) info.Mermaid = true;
                }
                return info;
            }
        }
        if (line.Length > ParseLimit && HtmlHas(before, HtmlPre)) { info.Code = true; return info; }
        if (line.Length > ParseLimit) return info;
        string text = info.Text;
        if (before.HtmlTable > 0) return info;
        int blockTagStart;
        InlineHtml.Tag blockTag = InlineHtml.BlockTagLine(text, out blockTagStart);
        bool htmlPreClose = blockTag != null && blockTag.Name == "pre" && blockTag.Closing;
        if (info.HtmlInPre && !htmlPreClose) { info.Code = true; return info; }
        if (!CanLazyContinueQuote(before) && HtmlTableRender.IsTableOpener(text)) { info.HtmlTable = true; return info; }
        if (blockTag != null) {
            if (blockTag.Name == "hr") {
                info.Rule = true;
                info.Hide(0, text.Length);
                return info;
            }
            info.HtmlTagLine = true;
            info.Hide(0, text.Length);
            if (session.Options.HideMarkers) info.AddStyle(0, text.Length, Style.Muted | Style.Small, null);
            return info;
        }
        if (ParseHtmlSingleLine(info, text, session, before)) {
            SortReplacements(info);
            return info;
        }
        int p = 0, columns = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        int leadingColumns = columns;
        int content = p, outerLevel = Math.Min(8, columns / 2);
        QuotePrefix quote = QuoteMarkersAt(text, content);
        for (int q = 0; q < quote.Depth; q++) {
            int marker = quote.MarkerStart(q), end = quote.MarkerEnd(q);
            info.Replacements.Add(new Replacement { Start=marker, Length=end - marker, Kind=ReplacementKind.Spacer, Width=0.9, Prefix=true, Scaled=true });
        }
        info.QuoteLevels = quote.Depth;
        content = quote.BodyStart;
        info.Quote = info.QuoteLevels > 0;
        if (!info.Quote && LazyQuoteLine(text, before, document, line)) {
            info.Quote = true; info.LazyQuote = true;
            info.LazyLevels = Math.Max(1, Math.Min(6, before.Quote));
        }
        int indentStart = content;
        int alertFrom = -1, alertTitle = 0;
        string alertWord = null;
        ListState itemQuoteList = null;
        if (info.QuoteLevels > 0 && p > 0 && before.Quote <= 0) itemQuoteList = QuoteContinuationList(text, before.List);
        bool itemJoin = itemQuoteList != null && Object.ReferenceEquals(itemQuoteList, before.List);
        int quoteAbove = itemQuoteList != null ? (itemJoin ? before.ItemQuote : 0) : before.Quote;
        if (info.QuoteLevels > 0 && info.QuoteLevels > quoteAbove) {
            int alertEnd;
            AlertKind alertKind = MarkdownPlainText.AlertMarker(text, indentStart, out alertEnd, out alertTitle, out alertWord);
            if (alertKind != AlertKind.None) {
                info.Alert = alertKind; info.AlertLevel = info.QuoteLevels; info.AlertHead = true;
                alertFrom = indentStart;
            }
        }
        AlertKind alertAbove = itemQuoteList != null ? (itemJoin ? before.ItemAlert : AlertKind.None) : before.Alert;
        int alertLevelAbove = itemQuoteList != null ? before.ItemAlertLevel : before.AlertLevel;
        if (info.Alert == AlertKind.None && info.Quote && alertAbove != AlertKind.None && (info.LazyQuote || info.QuoteLevels >= alertLevelAbove)) {
            info.Alert = alertAbove; info.AlertLevel = alertLevelAbove;
        }
        while (content < text.Length && (text[content] == ' ' || text[content] == '\t')) {
            columns += text[content] == '\t' ? 4 : 1;
            content++;
        }
        info.ListLevel = Math.Min(8, columns / 2);
        int headingIndent = info.QuoteLevels > 0 ? content - indentStart : p;
        HeadingRange heading;
        if (headingIndent <= 3 && TryAtxHeadingAt(text, content, out heading))
            content = ApplyAtxHeading(info, heading);
        info.Delimiter = IsDelimiter(text) && before.Table && before.TableStart != null && line.PreviousLine == before.TableStart;
        info.Table = IsTableRowState(document, line, text, before.Table, before.TableHeader, CanLazyContinueQuote(before), info.HtmlListKind);
        info.Header = !before.Table && info.Table;
        info.TableStart = info.Table ? before.Table ? before.TableStart : line : null;
        if (info.Table) {
            int tableColumns = before.Table ? before.TableColumns : leadingColumns;
            ListState parent = TableOwnerList(PreviousListForQuote(before.List, before.Quote, info.QuoteLevels, text), tableColumns);
            if (parent != null) info.TableIndent = ListContentWidth(parent, session.Options.FontScale);
            if (info.HtmlIndentEm > 0) info.TableIndent += session.Options.FontSize * info.HtmlIndentEm;
        }
        if (info.Delimiter) {
            info.Replacements.Clear();
            info.Hide(0, text.Length);
            return info;
        }
        if (info.Table) {
            info.Heading = 0;
            info.Quote = false;
            info.Alert = AlertKind.None; info.AlertHead = false;
            info.Replacements.Clear();
            info.Cells = SplitCells(text);
            ParseInline(info, 0, session);
            AddTableStops(info);
            SortReplacements(info);
            return info;
        }
        int setextUnderline = before.Setext && info.QuoteLevels == 0 && !session.DashTyping(line) ? SetextUnderlineLevel(text) : 0;
        if (setextUnderline > 0) {
            info.SetextUnderline = setextUnderline;
            info.Hide(0, text.Length);
            return info;
        }
        if (columns <= 3 && MarkdownPlainText.TocLine(text) &&
            BuildLineBlockInfo(new DocumentLineSource(document, line), ref text, session.FrontMatterEnd, before, session.BlocksCache.After(line.LineNumber)).IsToc) {
            info.Toc = true;
            if (session.Options.HideMarkers) {
                info.AddStyle(0, text.Length, Style.Muted | Style.Small, null);
                info.Replacements.Add(new Replacement { Start=text.Length, Length=0, Kind=ReplacementKind.Toc });
            } else {
                info.Replacements.Add(new Replacement { Start=0, Length=text.Length, Kind=ReplacementKind.Toc });
            }
            session.NoteTocLine();
            SortReplacements(info);
            return info;
        }
        info.SetextCandidate = info.Heading == 0 && session.BlocksCache.After(line.LineNumber).Setext;
        if (info.SetextCandidate) {
            int setext = session.DashTyping(line.NextLine) ? 0 : NextSetextLevel(document, line);
            if (setext > 0) { info.Setext = true; info.Heading = setext; }
        }
        if (itemQuoteList != null) {
            ListState itemList = itemQuoteList;
            {
                info.ItemList = itemList;
                info.ListBody = p;
                info.Replacements.Add(new Replacement { Start=0, Length=p, Kind=ReplacementKind.Spacer, Width=ListContentWidth(itemList, session.Options.FontScale), Prefix=true });
            }
        }
        int ruleStart;
        if (TryThematicBreak(text, before, session.DashTyping(line), out ruleStart)) {
            info.Rule = true;
            info.Hide(ruleStart, text.Length - ruleStart);
            SortReplacements(info);
            return info;
        }
        int definitionNoteStart, definitionNoteEnd, definitionColon, definitionBody;
        bool definitionNote;
        if (columns <= 3 && info.QuoteLevels == 0 && DefinitionLine(text, content, out definitionNote, out definitionNoteStart, out definitionNoteEnd, out definitionColon, out definitionBody) &&
            session.RegisteredDefinition(line, text.Substring(definitionNoteStart, definitionNoteEnd - definitionNoteStart), definitionNote)) {
            if (definitionNote) {
                info.Hide(content, 2);
                info.Hide(definitionNoteEnd, 1);
                info.Hide(definitionColon, 1);
                info.AddStyle(definitionNoteStart, definitionNoteEnd - definitionNoteStart, Style.Link | Style.Superscript | Style.HtmlSup, null);
                info.AddStyle(definitionBody, text.Length - definitionBody, Style.Muted | Style.Small, null);
                if (info.Links == null) info.Links = new List<LinkPart>();
                string noteId = text.Substring(definitionNoteStart, definitionNoteEnd - definitionNoteStart);
                info.Links.Add(new LinkPart { Start=content, Length=definitionNoteEnd + 1 - content, Url="#ref:" + noteId });
                info.Links.Add(new LinkPart { Start=text.Length, Length=0, Url="#ref:" + noteId });
                info.Replacements.Add(new Replacement { Start=text.Length, Length=0, Kind=ReplacementKind.Backref });
                ParseInline(info, definitionBody, session);
            } else {
                info.RefDefinition = true;
                info.AddStyle(content, text.Length - content, Style.Muted | Style.Small, null);
            }
            SortReplacements(info);
            return info;
        }
        ListPrefix prefix;
        int listScan = info.QuoteLevels > 0 ? indentStart : 0;
        if (ReadList(text, listScan, out prefix)) {
            ListState prevList = PreviousListForQuote(before.List, before.Quote, info.QuoteLevels, text);
            info.List = NextList(text, listScan, line, prevList, info.QuoteLevels);
            info.ListLevel = info.List.Depth;
            info.ListStart = prefix.Start; info.ListEnd = prefix.End; info.ListBody = prefix.Body;
            double listScale=session.Options.FontScale;
            if (prefix.Start > listScan) info.Replacements.Add(new Replacement { Start=listScan, Length=prefix.Start - listScan, Kind=ReplacementKind.Spacer, Width=Math.Max(0,ListContentWidth(info.List,listScale)-ListSlotWidth(info.List,listScale)), Prefix=true });
            if (prefix.Task) {
                info.Replacements.Add(new Replacement { Start=prefix.Start, Length=prefix.End - prefix.Start, Kind=ReplacementKind.Spacer, Width=(ListMarkerSlot-TaskBoxWidth)*listScale, Prefix=true });
                info.Replacements.Add(new Replacement { Start=prefix.End, Length=prefix.Body - prefix.End, Kind=ReplacementKind.Task, Prefix=true });
            } else info.Replacements.Add(new Replacement { Start=prefix.Start, Length=prefix.End - prefix.Start,
                Kind=prefix.Ordered ? ReplacementKind.Number : ReplacementKind.Bullet,
                Label=prefix.Ordered ? info.List.Number.ToString(CultureInfo.InvariantCulture) + "." : "•", Prefix=true });
            content = prefix.Body;
            int quotesBefore = info.QuoteLevels;
            QuotePrefix nested = QuoteMarkersAt(text, content, quotesBefore);
            for (int q = 0; q < nested.Depth; q++) {
                int marker = nested.MarkerStart(q), end = nested.MarkerEnd(q);
                info.Replacements.Add(new Replacement { Start=marker, Length=end - marker, Kind=ReplacementKind.Spacer, Width=0.9, Prefix=true, Scaled=true });
            }
            info.QuoteLevels += nested.Depth;
            int listQuote = nested.BodyStart;
            if (info.QuoteLevels > 0) { info.Quote = true; content = listQuote; }
            if (info.QuoteLevels > quotesBefore && info.Alert == AlertKind.None) {
                int alertEnd;
                AlertKind alertKind = MarkdownPlainText.AlertMarker(text, listQuote, out alertEnd, out alertTitle, out alertWord);
                if (alertKind != AlertKind.None) {
                    info.Alert = alertKind; info.AlertLevel = info.QuoteLevels; info.AlertHead = true;
                    alertFrom = listQuote;
                }
            }
            if (TryAtxHeadingAfterQuote(text, content, out heading)) content = ApplyAtxHeading(info, heading);
        }
        if (info.AlertHead && alertFrom >= 0) {
            bool ownTitle = alertTitle < text.Length;
            info.Replacements.Add(new Replacement { Start=alertFrom, Length=alertTitle - alertFrom, Kind=ReplacementKind.Alert, Level=(int)info.Alert,
                Label=ownTitle ? "" : MarkdownPlainText.AlertDefaultTitle(info.Alert, alertWord), Prefix=true });
            if (ownTitle) info.AddStyle(alertTitle, text.Length - alertTitle, Style.SemiBold, session.Colors.Alert[(int)info.Alert]);
            content = alertTitle;
        }
        if (p > 0 && info.List == null && itemQuoteList == null && info.QuoteLevels == 0 && text.IndexOf('\t', 0, p) >= 0) info.TabIndentEnd = p;
        ParseInline(info, content, session);
        SortReplacements(info);
        return info;
    }

    static int ApplyAtxHeading(LineInfo info, HeadingRange heading) {
        int visibleStart = Math.Min(heading.OpenEnd + 1, heading.BodyStart);
        info.Heading = heading.Level;
        info.HideHeadingPrefix(heading.OpenStart, visibleStart - heading.OpenStart);
        if (heading.CloseStart >= 0) {
            int hiddenStart = heading.CloseStart == heading.BodyStart ? visibleStart : heading.CloseStart;
            info.Hide(hiddenStart, info.Text.Length - hiddenStart);
        }
        return visibleStart;
    }

    static bool ParseHtmlSingleLine(LineInfo info, string text, Session session, BlockState before) {
        InlineHtml.Tag open, detailsOpen = null;
        bool hasClose = true;
        if (!InlineHtml.SingleLineBlock(text, out open)) {
            if (!InlineHtml.DetailsSummaryLine(text, out detailsOpen, out open)) {
                int leadStart;
                InlineHtml.Tag lead = InlineHtml.LeadingBlockTag(text, out leadStart);
                if (lead == null || lead.Closing || lead.Name != "li" || info.HtmlListKind == 0) return false;
                open = lead;
                hasClose = false;
            }
        }
        int contentStart = open.End, contentLength = (hasClose ? open.CloseStart : text.Length) - open.End;
        string name = open.Name;
        if (name.Length == 2 && name[0] == 'h' && name[1] >= '1' && name[1] <= '6') {
            info.Heading = name[1] - '0';
            info.HideHeadingPrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "pre") {
            info.Code = true;
            info.HidePrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            return true;
        }
        if (name == "li") {
            if (info.HtmlListKind == 0) return false;
            long itemNumber = info.HtmlListNumber;
            int itemValue;
            if (info.HtmlListKind == 2 && HtmlIntAttribute(text, open, "value", out itemValue)) itemNumber = itemValue;
            string label = info.HtmlListKind == 2 ? itemNumber.ToString(CultureInfo.InvariantCulture) + "." : "•";
            info.Replacements.Add(new Replacement { Start=open.Start, Length=open.End - open.Start,
                Kind=info.HtmlListKind == 2 ? ReplacementKind.Number : ReplacementKind.Bullet, Label=label, Prefix=true });
            if (hasClose) info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "dt") {
            info.AddStyle(contentStart, contentLength, Style.Bold, null);
            info.HidePrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "dd") {
            info.Replacements.Add(new Replacement { Start=open.Start, Length=open.End - open.Start,
                Kind=ReplacementKind.Spacer, Width=1.5, Scaled=true, Prefix=true });
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "summary") {
            int prefixStart = detailsOpen != null ? detailsOpen.Start : open.Start;
            if (detailsOpen != null && before.HtmlDepth < HtmlMaxLevels) info.PushHtmlBar(true);
            info.SummaryStart = prefixStart;
            info.HidePrefix(prefixStart, open.End - prefixStart);
            info.AddStyle(prefixStart, open.End - prefixStart, Style.Muted | Style.Small, null);
            info.AddStyle(contentStart, contentLength, Style.Bold, null);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "figcaption") {
            info.HtmlAlign = 1;
            info.AddStyle(contentStart, contentLength, Style.Muted | Style.Small, null);
            info.HidePrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "blockquote") {
            info.PushHtmlBar(false);
            info.HidePrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        if (name == "p" || name == "div" || name == "center") {
            int align = HtmlAlignTag(open, text);
            if (align == 0) return false;
            info.HtmlAlign = align;
            info.HidePrefix(open.Start, open.End - open.Start);
            info.Hide(open.CloseStart, open.CloseEnd - open.CloseStart);
            ParseInline(info, contentStart, session);
            return true;
        }
        return false;
    }

    static void SortReplacements(LineInfo info) {
        info.Replacements.Sort(delegate(Replacement a, Replacement b) { return a.Start.CompareTo(b.Start); });
        int last = -1;
        for (int i = 0; i < info.Replacements.Count; ) {
            Replacement replacement = info.Replacements[i];
            if (replacement.Start < last) info.Replacements.RemoveAt(i);
            else { last = replacement.Start + replacement.Length; i++; }
        }
        info.LeadEnd = LeadEndOf(info);
    }

    static int LeadEndOf(LineInfo info) {
        if (info.Table) return 0;
        int end = 0;
        for (int i = 0; i < info.Replacements.Count; i++) {
            Replacement replacement = info.Replacements[i];
            if (!replacement.Prefix || replacement.Length <= 0) continue;
            if (replacement.Start > end) break;
            if (replacement.Start + replacement.Length > end) end = replacement.Start + replacement.Length;
        }
        return end < info.Text.Length ? end : 0;
    }

    internal static bool IsRuleLine(TextDocument document, DocumentLine line) {
        return line.Length <= ParseLimit && IsRule(document.GetText(line));
    }
    static bool IsRule(string text, int start, int indent) {
        if (indent > 3) return false;
        char marker = '\0';
        int count = 0;
        for (int i = start; i < text.Length; i++) {
            char c = text[i];
            if (c == ' ' || c == '\t') continue;
            if (marker == '\0') marker = c;
            if ((c != '-' && c != '*' && c != '_') || c != marker) return false;
            count++;
        }
        return count >= 3;
    }

    static int SetextUnderlineLevel(string text) {
        int p = 0;
        while (p < text.Length && p < 4 && (text[p] == ' ' || text[p] == '\t')) p++;
        if (p > 3 || p >= text.Length) return 0;
        char marker = text[p];
        if (marker != '=' && marker != '-') return 0;
        int count = 0;
        for (; p < text.Length && text[p] == marker; p++) count++;
        if (marker == '-' && count < 2) return 0;
        for (; p < text.Length; p++) if (text[p] != ' ' && text[p] != '\t') return 0;
        return marker == '=' ? 1 : 2;
    }

    static bool SetextUnderlineStart(TextDocument document, DocumentLine line) {
        int p = 0;
        while (p < line.Length && p < 4) {
            char c = document.GetCharAt(line.Offset + p);
            if (c != ' ' && c != '\t') break;
            p++;
        }
        if (p > 3 || p >= line.Length) return false;
        char marker = document.GetCharAt(line.Offset + p);
        return marker == '=' || marker == '-';
    }

    static int NextSetextLevel(TextDocument document, DocumentLine line) {
        DocumentLine next = line.NextLine;
        if (next == null || next.Length > ParseLimit) return 0;
        if (!SetextUnderlineStart(document, next)) return 0;
        return SetextUnderlineLevel(ShortText(document, next));
    }

    static bool SetextBlankLine(TextDocument document, DocumentLine line) {
        int p = 0, columns = 0;
        while (p < line.Length) {
            char c = document.GetCharAt(line.Offset + p);
            if (c != ' ' && c != '\t') return false;
            columns += c == '\t' ? 4 : 1;
            if (columns > 3) return false;
            p++;
        }
        return true;
    }

    static bool AtxStart(string text, int p) {
        int h = p;
        while (h < text.Length && text[h] == '#' && h - p < 7) h++;
        return h > p && h - p <= 6 && (h == text.Length || text[h] == ' ' || text[h] == '\t');
    }

    internal static int AtxClosingHashStart(string text, int bodyStart) {
        if (text == null || bodyStart < 0 || bodyStart >= text.Length) return -1;
        int end = text.Length;
        while (end > bodyStart && (text[end - 1] == ' ' || text[end - 1] == '\t')) end--;
        int hashes = end;
        while (hashes > bodyStart && text[hashes - 1] == '#') hashes--;
        if (hashes == end) return -1;
        if (hashes == bodyStart) return bodyStart;
        if (text[hashes - 1] != ' ' && text[hashes - 1] != '\t') return -1;
        return hashes;
    }

    static int AtxClosingStart(string text, int bodyStart) {
        int hashes = AtxClosingHashStart(text, bodyStart);
        if (hashes < 0) return -1;
        while (hashes > bodyStart && (text[hashes - 1] == ' ' || text[hashes - 1] == '\t')) hashes--;
        return hashes;
    }

    static bool SetextText(string text, bool underlinedBefore) {
        if (text.Length == 0) return false;
        if (underlinedBefore && SetextUnderlineLevel(text) > 0) return false;
        int p = 0, columns = 0;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) { columns += text[p] == '\t' ? 4 : 1; p++; }
        if (p >= text.Length) return false;
        if (text[p] == '>') return false;
        if (IsRule(text, p, columns)) return false;
        if (AtxStart(text, p)) return false;
        ListPrefix prefix;
        if (ReadList(text, out prefix)) return false;
        if (columns <= 3) {
            bool note; int idStart, idEnd, colon, body;
            if (DefinitionLine(text, p, out note, out idStart, out idEnd, out colon, out body)) return false;
        }
        return true;
    }

    static bool DefinitionLine(string text, int start, out bool note, out int idStart, out int idEnd, out int colon, out int bodyStart) {
        int end;
        return MarkdownPlainText.DefinitionAt(text, start, out note, out idStart, out idEnd, out colon, out bodyStart, out end);
    }

    static bool Matches(string text, int p, string token) {
        return p >= 0 && p + token.Length <= text.Length && string.CompareOrdinal(text, p, token, 0, token.Length) == 0;
    }
    static int Find(string text, string token, int start, ref int budget) {
        for (int p = start; p + token.Length <= text.Length && budget > 0; p++, budget--) {
            if (text[p] == '\\') { p++; budget--; continue; }
            if (Matches(text, p, token)) return p;
        }
        return -1;
    }
    static int LinkLabelEnd(string text, int open, ref int budget) {
        return LinkLabelEnd(text, open, ref budget, true);
    }
    static int LinkLabelEnd(string text, int open, ref int budget, bool skipImages) {
        int depth = 1, p = open + 1;
        while (p < text.Length && budget > 0) {
            budget--;
            char c = text[p];
            if (c == '\\') { p += Math.Min(2, text.Length - p); continue; }
            if (c == '`') {
                int run, close;
                bool matched = MatchCodeSpan(text, p, text.Length, ref budget, out run, out close);
                if (matched && ((text.IndexOf("](", p + run, close - (p + run), StringComparison.Ordinal) < 0 &&
                        text.IndexOf("][", p + run, close - (p + run), StringComparison.Ordinal) < 0) ||
                        text.IndexOf("](", close + run, StringComparison.Ordinal) >= 0 ||
                        text.IndexOf("][", close + run, StringComparison.Ordinal) >= 0))
                    p = close + run;
                else
                    p += run;
                continue;
            }
            if (skipImages && c == '!' && p + 1 < text.Length && text[p + 1] == '[') {
                int imageLabel = LinkLabelEnd(text, p + 1, ref budget, false);
                if (imageLabel >= 0 && Matches(text, imageLabel, "](")) {
                    int imageClose = ImageEnd(text, imageLabel + 2, ref budget);
                    if (imageClose >= 0) { p = imageClose + 1; continue; }
                }
                p++;
                continue;
            }
            if (c == '[') { depth++; p++; continue; }
            if (c == ']') { depth--; if (depth == 0) return p; }
            p++;
        }
        return -1;
    }

    static int FindCodeEnd(string text, int start, int length, ref int budget) {
        int p = start;
        while (p < text.Length && budget > 0) {
            if (text[p] != '`') { p++; budget--; continue; }
            int first = p;
            while (p < text.Length && text[p] == '`' && budget > 0) { p++; budget--; }
            if (p - first == length) return first;
        }
        return -1;
    }
    static int LineBreakEnd(string text, int start) {
        int p = start + 1;
        if (p + 1 >= text.Length || (text[p] != 'b' && text[p] != 'B') || (text[p + 1] != 'r' && text[p + 1] != 'R')) return -1;
        p += 2;
        while (p < text.Length && text[p] == ' ') p++;
        if (p < text.Length && text[p] == '/') p++;
        while (p < text.Length && text[p] == ' ') p++;
        if (p >= text.Length || text[p] != '>' || p - start > 8) return -1;
        return p + 1;
    }

    static string DecodeEntity(string entity) {
        return MarkdownPlainText.DecodeEntity(entity);
    }
    internal static LineInfo ParseInlineText(string text, bool table, bool conservativeReferences = false) {
        return ParseInlineTextCore(text, table, conservativeReferences, null);
    }
    internal static LineInfo ParseCommandInlineText(TextDocument document, string text, bool table = false) {
        return ParseInlineTextCore(text, table, false, CommandReferenceLookup(document, text));
    }
    static LineInfo ParseInlineTextCore(string text, bool table, bool conservativeReferences, Func<Dictionary<string,string>> referenceLookup) {
        LineInfo info = new LineInfo();
        info.Text = text == null ? string.Empty : text;
        info.Table = table;
        ParseInlineCore(info, info.Text, 0, table, null, null, 0, false, true, -1, null, null, null, conservativeReferences, referenceLookup);
        SortReplacements(info);
        return info;
    }
    static void ParseInline(LineInfo info, int start, Session session) {
        HashSet<string> previous = session == null ? null : session.referenceCapture;
        bool capture = session != null && info.Table && info.Text.IndexOf('[') >= 0;
        if (session != null) session.referenceCapture = capture ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
        try {
            ParseInlineCore(info, info.Text, start, info.Table, session, null, 0, false, true, -1);
            if (capture) info.ReferenceIds = session.referenceCapture;
        } finally { if (session != null) session.referenceCapture = previous; }
    }

    internal static Style HtmlStyle(string name) {
        switch (name) {
            case "b": case "strong": return Style.Bold;
            case "i": case "em": case "cite": return Style.Italic;
            case "s": case "del": case "strike": return Style.Strike;
            case "code": case "tt": case "samp": return Style.Code;
            case "var": return Style.Code | Style.Italic;
            case "mark": return Style.Highlight;
            case "a": return Style.Link;
            case "sup": return Style.Superscript | Style.HtmlSup;
            case "sub": return Style.Subscript | Style.HtmlSub;
            case "u": case "ins": return Style.Underline;
            case "small": return Style.HtmlSmall;
            case "summary": case "dt": return Style.Bold;
            case "figcaption": return Style.Muted | Style.Small;
            case "kbd": return Style.Code | Style.Keyboard;
            case "abbr": case "dfn": return Style.Dotted;
            default: return Style.None;
        }
    }
    internal static void HtmlProperties(VisualLineElementTextRunProperties p, Style style, Brush muted) {
        HtmlProperties(p, style, muted, false);
    }
    internal static void HtmlProperties(VisualLineElementTextRunProperties p, Style style, Brush muted, bool inlineScript) {
        if ((style & (Style.Strike | Style.Underline | Style.Dotted)) != 0) {
            var decorations = new TextDecorationCollection();
            if (p.TextDecorations != null) foreach (TextDecoration item in p.TextDecorations) decorations.Add(item);
            if ((style & Style.Strike) != 0) foreach (TextDecoration item in TextDecorations.Strikethrough) decorations.Add(item);
            if ((style & Style.Underline) != 0) foreach (TextDecoration item in TextDecorations.Underline) decorations.Add(item);
            if ((style & Style.Dotted) != 0) {
                var pen = new Pen(muted, 1) { DashStyle=DashStyles.Dot }; pen.Freeze();
                decorations.Add(new TextDecoration(TextDecorationLocation.Underline, pen, 0,
                    TextDecorationUnit.FontRecommended, TextDecorationUnit.Pixel));
            }
            decorations.Freeze(); p.SetTextDecorations(decorations);
        }
        double size = p.FontRenderingEmSize;
        if ((style & Style.HtmlSmall) != 0) { SetLiveEmSize(p, size * .85); size = p.FontRenderingEmSize; }
        if ((style & (Style.Superscript | Style.Subscript)) != 0) {
            SetLiveEmSize(p, size * .75);
            // WPF positions superscript at two-thirds of the line ascent rather than at a font-relative offset.
            bool htmlScript = (style & (Style.HtmlSup | Style.HtmlSub)) != 0;
            if (!htmlScript || !inlineScript)
                p.SetBaselineAlignment((style & Style.Subscript) != 0 ? BaselineAlignment.Subscript : BaselineAlignment.Superscript);
        }
    }
    static void SetLiveEmSize(VisualLineElementTextRunProperties p, double size) {
        if (size < .1) size = .1;
        if (size > 200) size = 200;
        p.SetFontRenderingEmSize(size);
        p.SetFontHintingEmSize(size);
    }

    static int ImageEnd(string text, int start, ref int budget) {
        int depth = 0;
        bool angle = false;
        char quote = '\0';
        for (int p = start; p < text.Length && budget > 0; p++, budget--) {
            char c = text[p];
            if (c == '\\') { p++; continue; }
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c == '<') angle = true;
            else if (c == '>') angle = false;
            else if (!angle && (c == '"' || c == '\'') && p > start && char.IsWhiteSpace(text[p - 1])) quote = c;
            else if (!angle && c == '(') depth++;
            else if (!angle && c == ')') { if (depth == 0) return p; depth--; }
        }
        return -1;
    }
    internal static void ImageDestinationRange(string text, int regionStart, int regionEnd, out int offset, out int length, out bool angle) {
        offset = regionStart;
        length = 0;
        angle = false;
        int left = regionStart;
        while (left < regionEnd && char.IsWhiteSpace(text[left])) left++;
        int right = regionEnd;
        while (right > left && char.IsWhiteSpace(text[right - 1])) right--;
        if (left >= right) return;
        if (text[left] == '<') {
            int gt = text.IndexOf('>', left + 1, right - left - 1);
            if (gt > left) {
                offset = left;
                length = gt - left + 1;
                angle = true;
                return;
            }
        }
        int title = -1;
        for (int p = left + 1; p < right; p++) {
            if ((text[p] == '"' || text[p] == '\'') && (text[p - 1] == ' ' || text[p - 1] == '\t')) { title = p - 1; break; }
        }
        if (right - left > 1 && text[right - 1] == ')') {
            int depth = 0;
            for (int p = right - 1; p >= left; p--) {
                if (text[p] == ')') depth++;
                else if (text[p] == '(') {
                    depth--;
                    if (depth == 0) {
                        if (p > left && (text[p - 1] == ' ' || text[p - 1] == '\t') && (title < 0 || p - 1 < title)) title = p - 1;
                        break;
                    }
                }
            }
        }
        if (title >= 0) {
            right = title;
            while (right > left && char.IsWhiteSpace(text[right - 1])) right--;
        }
        offset = left;
        length = Math.Max(0, right - left);
    }
    static string ImageSource(string value) {
        int offset, length;
        bool angle;
        ImageDestinationRange(value, 0, value.Length, out offset, out length, out angle);
        return angle ? value.Substring(offset + 1, length - 2) : value.Substring(offset, length);
    }
    static string UnescapeTablePipes(string value) {
        if (String.IsNullOrEmpty(value) || value.IndexOf("\\|", StringComparison.Ordinal) < 0) return value;
        var sb = new StringBuilder(value.Length);
        bool escaped = false;
        for (int i = 0; i < value.Length; i++) {
            char c = value[i];
            if (escaped) {
                if (c != '|') sb.Append('\\');
                sb.Append(c);
                escaped = false;
                continue;
            }
            if (c == '\\') { escaped = true; continue; }
            sb.Append(c);
        }
        if (escaped) sb.Append('\\');
        return sb.ToString();
    }
    static bool OnlySpaces(string text, int start, int end) {
        for (int p = start; p < end; p++) if (text[p] != ' ') return false;
        return true;
    }
    static int AutolinkEnd(string text, int start) {
        int p = start + 1, limit = Math.Min(text.Length, start + 2048);
        while (p < limit && text[p] != '>') {
            char c = text[p];
            if (c == ' ' || c == '\t' || c == '<') return -1;
            p++;
        }
        if (p >= limit || text[p] != '>') return -1;
        string target = text.Substring(start + 1, p - start - 1);
        return IsAutolinkTarget(target) ? p + 1 : -1;
    }
    static bool IsAutolinkTarget(string value) {
        int colon = value.IndexOf(':');
        if (colon > 0) {
            if (colon < 2 || colon > 32 || colon + 1 >= value.Length) return false;
            for (int k = 0; k < colon; k++) {
                char c = value[k];
                bool alpha = c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z';
                if (k == 0 ? !alpha : !(alpha || c >= '0' && c <= '9' || c == '+' || c == '.' || c == '-')) return false;
            }
            return true;
        }
        int at = value.IndexOf('@');
        if (at <= 0 || at != value.LastIndexOf('@') || at + 1 >= value.Length) return false;
        return value.IndexOf('.', at + 1) > at + 1;
    }

    static bool MatchesTag(string text, int p, string name) {
        if (p < 0 || p + name.Length + 1 >= text.Length || text[p] != '<') return false;
        for (int k = 0; k < name.Length; k++)
            if (char.ToLowerInvariant(text[p + 1 + k]) != name[k]) return false;
        char next = text[p + 1 + name.Length];
        return next == ' ' || next == '\t';
    }

    static int FindTagClose(string text, int start, string name, ref int budget) {
        int stop = text.Length - name.Length - 3;
        int depth = 1;
        for (int p = start; p <= stop && budget > 0; p++, budget--) {
            if (text[p] == '\\') { p++; budget--; continue; }
            if (text[p] != '<') continue;
            if (text[p + 1] == '/') {
                int k = 0;
                while (k < name.Length && char.ToLowerInvariant(text[p + 2 + k]) == name[k]) k++;
                if (k == name.Length && text[p + 2 + k] == '>') { depth--; if (depth == 0) return p; }
            } else {
                int k = 0;
                while (k < name.Length && char.ToLowerInvariant(text[p + 1 + k]) == name[k]) k++;
                if (k == name.Length && (text[p + 1 + name.Length] == ' ' || text[p + 1 + name.Length] == '\t')) depth++;
            }
        }
        return -1;
    }

    static Brush SpanColor(string tag) {
        int p = tag.IndexOf("color", StringComparison.OrdinalIgnoreCase);
        if (p < 0) return null;
        p += 5;
        while (p < tag.Length && char.IsWhiteSpace(tag[p])) p++;
        if (p >= tag.Length || (tag[p] != ':' && tag[p] != '=')) return null;
        p++;
        while (p < tag.Length && char.IsWhiteSpace(tag[p])) p++;
        if (p < tag.Length && (tag[p] == '"' || tag[p] == '\'')) p++;
        int end = p;
        while (end < tag.Length && (char.IsLetterOrDigit(tag[end]) || tag[end] == '#')) end++;
        if (end == p || end - p > 64) return null;
        try { return BrushOf(tag.Substring(p, end - p)); }
        catch (FormatException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    static double SpanSize(string tag, out double em) {
        double px;
        if (!InlineHtml.TryFontSize(tag, out px, out em)) { em = 0; return 0; }
        return px;
    }

    internal sealed class FillGenerator : VisualLineElementGenerator {
        readonly Session session;
        internal FillGenerator(Session session) { this.session = session; }
        public override int GetFirstInterestedOffset(int startOffset) {
            if (!session.Options.WordWrap) return -1;
            int end = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
            return startOffset <= end ? end : -1;
        }
        // An inline composition on an empty source line needs a trailing filler to expose a caret stop after the preedit.
        public override VisualLineElement ConstructElement(int offset) {
            DocumentLine line = CurrentContext.VisualLine.LastDocumentLine;
            return new FillElement(line.Length == 0 && session.Editor.ImeDrawnAt(line.Offset));
        }
    }
    internal sealed class FillElement : VisualLineElement {
        readonly bool afterIme;
        internal FillElement() : this(false) { }
        internal FillElement(bool afterIme) : base(1, 0) { this.afterIme = afterIme; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override bool HandlesLineBorders { get { return true; } }
        public override int GetNextCaretPosition(int column, LogicalDirection direction, CaretPositioningMode mode) {
            if (RelativeTextOffset == 0 && !afterIme) return -1;
            if (direction == LogicalDirection.Forward) return column < VisualColumn ? VisualColumn : -1;
            return column > VisualColumn ? VisualColumn : -1;
        }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new FillRun(TextRunProperties); }
    }
    internal sealed class FillRun : InvisibleRun {
        internal FillRun(TextRunProperties properties) : base(properties, 0) { }
        public override bool HasFixedSize { get { return false; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(Math.Max(0, Math.Min(4000, remainingParagraphWidth - 2)), 0, 0);
        }
    }

    internal sealed class StrutGenerator : VisualLineElementGenerator {
        readonly Session session;
        internal StrutGenerator(Session session) { this.session = session; }
        public override int GetFirstInterestedOffset(int startOffset) {
            int offset = CurrentContext.VisualLine.FirstDocumentLine.Offset;
            return startOffset <= offset ? offset : -1;
        }
        public override VisualLineElement ConstructElement(int offset) {
#if PROBES
            DiagLineBuilds++;
#endif
            DocumentLine line = CurrentContext.VisualLine.FirstDocumentLine;
            LineInfo info = session.Info(line);
            session.PrepareDelimiter(line,(info.Header||info.Setext)&&session.HideDelimiter(line));
            double scale = HeadingScale[info.Heading];
            double height = Math.Max(session.Options.FontSize * scale, session.Options.FontSize * scale * session.Options.LinePercent / 100);
            bool raw = session.Raw(line);
            if (info.Table) { info.MathTouchKey = session.MathTouchKeyOf(line, info); session.NoteRowIme(line, info, raw); }
            info.Row = info.Table && !info.Delimiter && info.Cells != null && info.Cells.Count > 0 ? session.LayoutRow(info, raw) : null;
            if (info.MathCount > 0) session.PrepareMath(line, !raw);
            if (info.Mermaid || session.MermaidBlockCount > 0) session.PrepareMermaid(line, info);
            if (info.HtmlTable || session.HtmlTableBlockCount > 0) session.PrepareHtmlTable(line, info);
            session.PrepareDetails(line, info);
            bool hiddenLine = (info.Delimiter || info.SetextUnderline>0) && !raw;
            if (!hiddenLine && info.RefDefinition) hiddenLine = session.HideReference(info, line);
            if (!hiddenLine && info.MathRemaining > 0 && !raw) hiddenLine = true;
            if (info.Row!=null || hiddenLine) height=0;
            else if (info.List!=null || info.ItemList!=null) height+=4;
            if (info.FrontMatter && height < session.Options.FontSize) height = Math.Max(session.Options.FontSize, session.Options.FontSize * session.Options.LinePercent / 100);
            if (raw) session.NoteRawVisualLine(CurrentContext.VisualLine);
            return new StrutElement(height, info.Row, line.Length == 0, session, LazyQuoteGenerator.Lead(session, line, info), raw, session.Options.FontSize * scale);
        }
    }

    internal sealed class LazyQuoteGenerator : VisualLineElementGenerator {
        readonly Session session;
        internal LazyQuoteGenerator(Session session) { this.session = session; }
        internal static bool Applies(Session session, DocumentLine line, LineInfo info) {
            return info.LazyQuote && info.LazyLevels > 0 && !info.Code && !info.Table && !info.Delimiter &&
                info.SetextUnderline == 0 && !info.RefDefinition && info.MathCount == 0 && info.MathRemaining == 0 &&
                line.Length > 0 && !session.Raw(line) || SetextMark(session, line, info);
        }
        internal static bool SetextMark(Session session, DocumentLine line, LineInfo info) {
            return session.Options.HeadingMarks && info.Setext && info.Heading > 0 && !info.LazyQuote && !info.Quote && !info.Code &&
                !info.Table && !info.Delimiter && info.SetextUnderline == 0 && !info.RefDefinition && info.MathCount == 0 &&
                info.MathRemaining == 0 && line.Length > 0 && !session.Raw(line);
        }
        internal static bool HtmlIndentApplies(Session session, DocumentLine line, LineInfo info) {
            return info.HtmlIndentEm > 0 && !info.HtmlTagLine && (!info.Table || info.Delimiter) &&
                (!info.HtmlTable || !session.HtmlTableCanShow(line)) &&
                (info.SummaryStart < 0 || !session.Raw(line)) &&
                ((!info.Delimiter && info.SetextUnderline == 0) || session.Raw(line)) &&
                (!info.RefDefinition || !session.HideReference(info, line));
        }
        internal static bool HtmlAlignApplies(Session session, DocumentLine line, LineInfo info) {
            return info.HtmlAlign > 0 && line.Length <= ParseLimit && !info.HtmlTagLine && !info.Code && !info.Table && !info.Delimiter &&
                (!info.HtmlTable || !session.HtmlTableCanShow(line)) &&
                info.SetextUnderline == 0 && !info.RefDefinition && info.MathCount == 0 && info.MathRemaining == 0 && !info.MathOne &&
                line.Length > 0 && !session.Raw(line);
        }
        internal static bool AlignOrIndent(Session session, DocumentLine line, LineInfo info) {
            return HtmlIndentApplies(session, line, info) || HtmlAlignApplies(session, line, info);
        }
        internal static bool CodeLead(Session session, DocumentLine line, LineInfo info) {
            return info.Code && !info.Table && info.Row == null &&
                (!info.Mermaid || session.MermaidFoldedPicture(line) == null);
        }
        internal static bool Lead(Session session, DocumentLine line, LineInfo info) {
            return Applies(session, line, info) || AlignOrIndent(session, line, info) || CodeLead(session, line, info);
        }
        public override int GetFirstInterestedOffset(int startOffset) {
            DocumentLine line = CurrentContext.VisualLine.FirstDocumentLine;
            if (startOffset > line.Offset) return -1;
            return Lead(session, line, session.Info(line)) ? line.Offset : -1;
        }
        public override VisualLineElement ConstructElement(int offset) {
            DocumentLine docLine = CurrentContext.VisualLine.FirstDocumentLine;
            LineInfo info = session.Info(docLine);
            double width = 0;
            bool mark = false;
            if (info.LazyQuote && Applies(session, docLine, info)) width += session.Options.FontSize * 0.9 * info.LazyLevels;
            else if (SetextMark(session, docLine, info)) {
                width += session.HeadingShift(info.Heading);
                mark = true;
            }
            if (HtmlIndentApplies(session, docLine, info)) width += session.Options.FontSize * info.HtmlIndentEm;
            if (HtmlAlignApplies(session, docLine, info)) width += session.HtmlAlignPad(docLine, info);
            if (CodeLead(session, docLine, info)) width += CodeLeadWidth(session.Options.FontScale);
            return new MarkerElement(0, width, null, false, false, true, mark, docLine.Length == 0);
        }
    }

    internal sealed class MarkerGenerator : VisualLineElementGenerator {
        struct RawStop {
            internal int Offset;
            internal int Column;
            internal Replacement Image, Prefix;
            internal bool ListPrefix, DetailsToggle;
        }
        readonly Session session;
        readonly List<RawStop> rawStops = new List<RawStop>();
        DocumentLine line;
        VisualLine visualLine;
        LineInfo info;
        int index;
        bool raw;
        internal MarkerGenerator(Session session) { this.session = session; }
        public override void StartGeneration(ITextRunConstructionContext context) {
            base.StartGeneration(context);
            visualLine = context.VisualLine;
            line = context.VisualLine.FirstDocumentLine;
            info = session.Info(line);
            index = 0;
            raw = session.Raw(line);
            rawStops.Clear();
            if (info.Table && !info.Delimiter && info.Cells!=null && info.Cells.Count>0) return;
            if (!raw) return;
            if (info.SummaryStart >= 0) rawStops.Add(new RawStop { Offset=line.Offset + info.SummaryStart, DetailsToggle=true });
            foreach (Replacement replacement in info.Replacements) {
                if (replacement.Kind == ReplacementKind.Image)
                    rawStops.Add(new RawStop { Offset=line.Offset + replacement.Start + replacement.Length, Image=replacement });
            }
            if (info.Table && !info.Delimiter && info.Cells != null) {
                for (int c = 1; c < info.Cells.Count; c++)
                    rawStops.Add(new RawStop { Offset=line.Offset + info.Cells[c - 1].End, Column=c });
            }
            if (info.List != null || info.ItemList != null) foreach (Replacement replacement in info.Replacements) {
                if (replacement.Start < info.ListBody && !replacement.Scaled)
                    rawStops.Add(new RawStop { Offset=line.Offset + replacement.Start, Prefix=replacement, ListPrefix=true });
            }
            rawStops.Sort(delegate(RawStop a, RawStop b) { return a.Offset.CompareTo(b.Offset); });
            int kept = 0;
            for (int i = 0; i < rawStops.Count; i++) {
                if (kept > 0 && rawStops[kept - 1].Offset == rawStops[i].Offset) continue;
                rawStops[kept++] = rawStops[i];
            }
            if (kept < rawStops.Count) rawStops.RemoveRange(kept, rawStops.Count - kept);
        }
        bool FoldedBelow() {
            return session.HasFoldedTail(line, info);
        }
        public override int GetFirstInterestedOffset(int startOffset) {
            if (info.TabIndentEnd > 0) {
                int tab = LeadTabAt(startOffset - line.Offset);
                if (tab >= 0) return line.Offset + tab;
            }
            if (info.Table && !info.Delimiter && info.Cells!=null && info.Cells.Count>0) {
                if(startOffset<=line.Offset)return line.Offset;
                return FoldedBelow()&&startOffset<=line.EndOffset ? line.EndOffset : -1;
            }
            if (!raw && info.RefDefinition && session.HideReference(info, line))
                return startOffset <= line.Offset ? line.Offset : -1;
            if (raw) {
                while (index < rawStops.Count && rawStops[index].Offset < startOffset) index++;
                int stop = index < rawStops.Count ? rawStops[index].Offset : -1;
                if ((stop < 0 || stop > line.EndOffset) && startOffset <= line.EndOffset && FoldedBelow())
                    return line.EndOffset;
                return stop;
            }
            if (info.HtmlTable && startOffset <= line.Offset && session.HtmlTableCanShow(line)) return line.Offset;
            while (index < info.Replacements.Count && line.Offset + info.Replacements[index].Start < startOffset) index++;
            int next = index < info.Replacements.Count ? line.Offset + info.Replacements[index].Start : -1;
            if ((next < 0 || next > line.EndOffset) && startOffset <= line.EndOffset && FoldedBelow())
                return line.EndOffset;
            return next;
        }
        bool FoldedSetext() { return info.Setext && session.HideDelimiter(line); }
        int FoldTailLength() {
            if (info.Header && session.HideDelimiter(line)) return line.DelimiterLength + line.NextLine.Length;
            if (FoldedSetext()) return line.DelimiterLength + line.NextLine.Length;
            CollapsedLineSection details = session.DetailsBelow(line);
            if (details != null) return details.End.EndOffset - line.EndOffset;
            CollapsedLineSection reference = session.ReferenceBelow(line);
            if (reference != null) return reference.End.EndOffset - line.EndOffset;
            CollapsedLineSection math = session.MathBelow(line);
            if (math != null) return math.End.EndOffset - line.EndOffset;
            return 0;
        }
        int LeadTabAt(int from) {
            int end = Math.Min(info.TabIndentEnd, info.Text.Length);
            for (int i = Math.Max(0, from); i < end; i++) if (info.Text[i] == '\t') return i;
            return -1;
        }
        public override VisualLineElement ConstructElement(int offset) {
            if (info.TabIndentEnd > 0) {
                int tab = offset - line.Offset;
                if (tab >= 0 && LeadTabAt(tab) == tab) return new TabIndentElement(IndentStepWidth(session.Options.FontScale));
            }
            if (!raw && index < info.Replacements.Count) {
                Replacement special = info.Replacements[index];
                if (special.Kind == ReplacementKind.Toc || special.Kind == ReplacementKind.Backref) {
                    index++;
                    int foldLen = offset == line.EndOffset ? FoldTailLength() : 0;
                    return special.Kind == ReplacementKind.Toc ? (VisualLineElement)new TocElement(special.Length + foldLen, special.Length > 0, session, line) : new BackrefElement(special.Length + foldLen, session);
                }
            }
            if(offset==line.EndOffset) {
                int foldLen=FoldTailLength();
                if(foldLen>0) {
                    if(raw && index<rawStops.Count && rawStops[index].Offset==offset && rawStops[index].Image.Kind==ReplacementKind.Image) {
                        RawStop foldStop=rawStops[index++];
                        return new RawImageElement(session.ImageObject(foldStop.Image),foldLen);
                    }
                    return new InvisibleElement(foldLen,0);
                }
            }
            if(!raw && info.RefDefinition && session.HideReference(info, line))return new InvisibleElement(line.Length,0);
            if (info.Row!=null) return new TableRowElement(info,info.Row);
            if (!raw && info.HtmlTable && offset == line.Offset) {
                HtmlTableElement htmlTable = session.HtmlTableCreateElement(line);
                if (htmlTable != null) return htmlTable;
                if (index >= info.Replacements.Count || line.Offset + info.Replacements[index].Start > offset) return null;
            }
            if (raw) {
                RawStop stop = rawStops[index++];
                if (stop.DetailsToggle) return info.Details.Opener == null ? null : new DetailsToggleElement(info.Details, session.DetailsIsExpanded(info.Details), 0, session.Options.FontSize * HeadingScale[info.Heading], session.Colors.Muted);
                if (stop.ListPrefix) {
                    Replacement prefix = stop.Prefix;
                    if (prefix.Kind == ReplacementKind.Spacer) return new MarkerElement(prefix.Length, prefix.Width, null, false);
                    string label = info.Text.Substring(prefix.Start, prefix.Length).Trim();
                    bool number = prefix.Kind == ReplacementKind.Number;
                    double prefixScale=session.Options.FontScale;
                    return new MarkerElement(prefix.Length, number ? NumberMarkerWidth(prefixScale) : (prefix.Kind == ReplacementKind.Task ? TaskBoxWidth : ListMarkerSlot) * prefixScale, label, number && info.List != null && info.List.Depth == 0, number) { NumberRoom = MarkerElement.NumberRoomFor(info.List, prefixScale) };
                }
                if (stop.Column > 0) {
                    RowLayout row = info.Row;
                    return row == null ? null : (VisualLineElement)new RawSpacerElement(row, stop.Column);
                }
                return new RawImageElement(session.ImageObject(stop.Image));
            }
            if (index >= info.Replacements.Count) return null;
            Replacement replacement = info.Replacements[index++];
            bool lead = session.Options.HideMarkers && replacement.Start < info.LeadEnd;
            if (replacement.Prefix && replacement.Start == info.SummaryStart && info.Details.Opener != null)
                return new DetailsToggleElement(info.Details, session.DetailsIsExpanded(info.Details), replacement.Length, session.Options.FontSize * HeadingScale[info.Heading], session.Colors.Muted);
            if (info.Mermaid && replacement.Kind == ReplacementKind.Hidden && replacement.Start == 0) {
                MermaidPicture diagram = session.MermaidFoldedPicture(line);
                if (diagram != null) return new MermaidElement(replacement.Length, diagram, session.ContentAvailable(line, info));
            }
            if (replacement.Kind == ReplacementKind.Hidden) return new InvisibleElement(replacement.Length, 0, lead, visualLine, replacement.Mark && session.Options.HeadingMarks ? session.HeadingShift(info.Heading) : 0, replacement.PadEm);
            if (replacement.Kind == ReplacementKind.LineBreak) return new BreakElement(replacement.Length);
            if (replacement.Kind == ReplacementKind.Spacer) return new MarkerElement(replacement.Length, replacement.Scaled ? replacement.Width * session.Options.FontSize : replacement.Width, null, false, false, lead);
            if (replacement.Kind == ReplacementKind.Bullet) return new MarkerElement(replacement.Length, ListMarkerSlot * session.Options.FontScale, "•", false, false, lead);
            if (replacement.Kind == ReplacementKind.Number) return new MarkerElement(replacement.Length, NumberMarkerWidth(session.Options.FontScale), replacement.Label, info.List != null && info.List.Depth == 0, true, lead) { NumberRoom = MarkerElement.NumberRoomFor(info.List, session.Options.FontScale) };
            if (replacement.Kind == ReplacementKind.Column) return new ColumnElement(replacement.Length, info.Row, replacement.Column);
            if (replacement.Kind == ReplacementKind.Image) {
                UIElement picture=session.ImageObject(replacement);
                var image=picture as Image;
                return image==null ? (VisualLineElement)new InlineObjectElement(replacement.Length,picture)
                    : new InlineImageElement(replacement.Length,new ImageHost(image));
            }
            if (replacement.Kind == ReplacementKind.Math) {
                if (session.MathTouched(line, replacement) || !MathRender.Check(replacement.Source)) return null;
                return new MathElement(replacement.Length, replacement.Source, replacement.Level == 1, session.Options.Family, session.ContentAvailable(line, info));
            }
            if (replacement.Kind == ReplacementKind.Glyph) {
                if (replacement.Emoji) return new EmojiElement(replacement.Length, replacement.Label);
                return new FormattedTextElement(replacement.Label, replacement.Length);
            }
            if (replacement.Kind == ReplacementKind.Alert) return new AlertElement(replacement.Length, (AlertKind)replacement.Level, replacement.Label, session.Colors.Alert[replacement.Level], lead);
            DocumentLine taskLine = line;
            int column = replacement.Start;
            double boxScale=session.Options.FontScale;
            var box = new CheckBox {
                IsChecked=info.Text[column + 1] != ' ', Focusable=false, IsTabStop=false,
                Foreground=session.Colors.Foreground, Background=session.Colors.Background,
                VerticalAlignment=VerticalAlignment.Center, Width=15, Height=15,
                Margin=new Thickness(0), Cursor=Cursors.Hand
            };
            double boxFactor = boxScale * TaskBoxDrawn / TaskBoxHost.TemplateBox;
            box.LayoutTransform = new ScaleTransform(boxFactor, boxFactor);
            box.Tag = new Session.TaskTag { Line=taskLine, Column=column };
            var host = new TaskBoxHost(boxScale);
            host.Child = box;
            return new TaskBoxElement(replacement.Length, host, lead);
        }
        public override void FinishGeneration() {
            line = null;
            info = null;
            base.FinishGeneration();
        }
    }

    internal sealed class InvisibleElement : VisualLineElement {
        readonly double height;
        readonly bool prefix;
        readonly VisualLine line;
        readonly double gap;
        readonly double gapEm;
        internal InvisibleElement(int documentLength, double height) : this(documentLength, height, false, null) { }
        internal InvisibleElement(int documentLength, double height, bool prefix) : this(documentLength, height, prefix, null) { }
        internal InvisibleElement(int documentLength, double height, bool prefix, VisualLine line) : this(documentLength, height, prefix, line, 0) { }
        internal InvisibleElement(int documentLength, double height, bool prefix, VisualLine line, double gap) : this(documentLength, height, prefix, line, gap, 0) { }
        internal InvisibleElement(int documentLength, double height, bool prefix, VisualLine line, double gap, double gapEm) : base(1, documentLength) { this.height = height; this.prefix = prefix; this.line = line; this.gap = gap; this.gapEm = gapEm; }
        internal double Gap { get { return gap; } }
        internal double PadEm { get { return gapEm; } }
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            double width = gapEm > 0 ? gapEm * TextRunProperties.FontRenderingEmSize : gap;
            return new InvisibleRun(TextRunProperties, height, width);
        }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            if (DocumentLength == 0) return -1;
            if (direction == LogicalDirection.Backward && (mode == CaretPositioningMode.WordStart || mode == CaretPositioningMode.WordStartOrSymbol)) {
                if (prefix || line == null || line.IsDisposed) return -1;
                return line.GetNextCaretPosition(VisualColumn, direction, mode, false);
            }
            if (mode == CaretPositioningMode.Normal && line != null && !line.IsDisposed) {
                if (direction == LogicalDirection.Forward && visualColumn == VisualColumn) {
                    // At the document end there is no following visible stop to replace the hidden run's terminal stop.
                    int next = line.GetNextCaretPosition(VisualColumn + VisualLength, LogicalDirection.Forward, mode, false);
                    if (next >= 0) return next;
                }
            }
            int stop = base.GetNextCaretPosition(visualColumn, direction, mode);
            if (prefix && stop == VisualColumn) return -1;
            return stop;
        }
    }
    internal sealed class BreakElement : VisualLineElement {
        internal BreakElement(int documentLength) : base(1, documentLength) { }
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            return new TextEndOfLine(1);
        }
    }
    internal class InvisibleRun : TextEmbeddedObject {
        readonly TextRunProperties properties;
        readonly double height;
        readonly double width;
        internal InvisibleRun(TextRunProperties properties, double height) : this(properties, height, 0) { }
        internal InvisibleRun(TextRunProperties properties, double height, double width) { this.properties = properties; this.height = height; this.width = width; }
        public override int Length { get { return 1; } }
        public override TextRunProperties Properties { get { return properties; } }
        public override CharacterBufferReference CharacterBufferReference { get { return new CharacterBufferReference(); } }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakRestrained; } }
        public override LineBreakCondition BreakAfter { get { return LineBreakCondition.BreakRestrained; } }
        public override bool HasFixedSize { get { return true; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(width, height, height * 0.8);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) { return Rect.Empty; }
        public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways) { }
    }
    internal static StrutElement StrutOf(VisualLine line) {
        if (line == null || line.IsDisposed || line.Elements == null || line.Elements.Count == 0) return null;
        StrutElement first = line.Elements[0] as StrutElement;
        if (first != null) return first;
        for (int i = 1; i < line.Elements.Count; i++) {
            StrutElement strut = line.Elements[i] as StrutElement;
            if (strut != null) return strut;
        }
        return null;
    }
    // Outside table rows the strut replaces AvalonEdit's implicit line-start stop to avoid two stops at source offset zero.
    internal sealed class StrutElement : VisualLineElement {
        readonly double height, em;
        readonly RowLayout row;
        readonly bool empty;
        readonly Session session;
        readonly bool lazyLead;
        readonly bool raw;
        internal StrutElement(double height, RowLayout row, bool empty, Session session) : this(height, row, empty, session, false, false, 0) { }
        internal StrutElement(double height, RowLayout row, bool empty, Session session, bool lazyLead) : this(height, row, empty, session, lazyLead, false, 0) { }
        internal StrutElement(double height, RowLayout row, bool empty, Session session, bool lazyLead, bool raw, double em) : base(1, 0) { this.height = height; this.row = row; this.empty = empty; this.session = session; this.lazyLead = lazyLead; this.raw = raw; this.em = em; }
        internal RowLayout Layout { get { return row; } }
        internal bool Raw { get { return raw; } }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override bool HandlesLineBorders { get { return row == null; } }
        public override int GetVisualColumn(int relativeTextOffset) {
            if (lazyLead && row==null && relativeTextOffset<=RelativeTextOffset) return VisualColumn+VisualLength+1;
            if (row!=null && relativeTextOffset<=RelativeTextOffset) return VisualColumn+row.FirstColumn;
            return row == null && empty && relativeTextOffset <= RelativeTextOffset ? VisualColumn : base.GetVisualColumn(relativeTextOffset);
        }
        public override int GetNextCaretPosition(int column, LogicalDirection direction, CaretPositioningMode mode) {
            if (row != null || !empty || lazyLead) return -1;
            if (direction == LogicalDirection.Forward) return column < VisualColumn ? VisualColumn : -1;
            return column > VisualColumn ? VisualColumn : -1;
        }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new StrutRun(TextRunProperties, height, row, session, em); }
    }
    internal sealed class StrutRun : InvisibleRun {
        readonly double height, em;
        readonly RowLayout row;
        readonly Session session;
        internal StrutRun(TextRunProperties properties, double height, RowLayout row, Session session, double em) : base(properties, height) { this.height = height; this.row = row; this.session = session; this.em = em; }
        public override bool HasFixedSize { get { return false; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            if (row != null) row.ParagraphWidth = remainingParagraphWidth;
            session.NoteParagraphWidth(remainingParagraphWidth, row);
            double width = 0;
            if (row != null) width=0;
            double baseline = height * 0.8;
            if (height > 0 && row == null && em > 0 && session != null && session.CellDefaults != null && session.CellDefaults.Length > 0) {
                FontFamily family = session.CellDefaults[0].Typeface.FontFamily;
                double natHeight = em * family.LineSpacing;
                if (natHeight > 0) {
                    if (height > natHeight) baseline = em * family.Baseline + (height - natHeight) * 0.5;
                    else baseline = height * (family.Baseline / family.LineSpacing);
                }
            }
            return new TextEmbeddedObjectMetrics(width, height, baseline);
        }
    }
    internal sealed class RawImageElement : InlineObjectElement {
        internal RawImageElement(UIElement element) : base(0, element) { }
        internal RawImageElement(UIElement element, int documentLength) : base(documentLength, element) { }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) { return -1; }
    }
    internal sealed class RawSpacerElement : VisualLineElement {
        readonly RowLayout row;
        readonly int tableColumn;
        internal RawSpacerElement(RowLayout row, int tableColumn) : base(1, 0) { this.row = row; this.tableColumn = tableColumn; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) { return -1; }
        public override TextRun CreateTextRun(int start, ITextRunConstructionContext context) { return new RawSpacerRun(TextRunProperties, row, tableColumn); }
    }
    internal sealed class RawSpacerRun : InvisibleRun {
        readonly RowLayout row;
        readonly int tableColumn;
        internal RawSpacerRun(TextRunProperties properties, RowLayout row, int tableColumn) : base(properties, 0) { this.row = row; this.tableColumn = tableColumn; }
        public override bool HasFixedSize { get { return false; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            if (row == null || tableColumn >= row.Targets.Length) return new TextEmbeddedObjectMetrics(0, 0, 0);
            double current = row.ParagraphWidth - remainingParagraphWidth;
            double separator = tableColumn < row.SeparatorWidths.Length ? row.SeparatorWidths[tableColumn] : 0;
            double width = Math.Max(row.Minimum, row.Targets[tableColumn] - current - separator);
            return new TextEmbeddedObjectMetrics(width, 0, 0);
        }
    }
    internal sealed class ColumnElement : VisualLineElement {
        readonly RowLayout row;
        readonly int column;
        internal ColumnElement(int length, RowLayout row, int column) : base(1, length) { this.row = row; this.column = column; }
        public override TextRun CreateTextRun(int start, ITextRunConstructionContext context) { return new ColumnRun(TextRunProperties, row, column); }
    }
    internal sealed class ColumnRun : InvisibleRun {
        readonly RowLayout row;
        readonly int column;
        internal ColumnRun(TextRunProperties properties, RowLayout row, int column) : base(properties, 0) { this.row = row; this.column = column; }
        public override bool HasFixedSize { get { return false; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            if (row == null || column >= row.Targets.Length) return base.Format(remainingParagraphWidth);
            double current = row.ParagraphWidth - remainingParagraphWidth;
            double width = Math.Max(row.Padding, row.Targets[column] - current);
            return new TextEmbeddedObjectMetrics(width, 0, 0);
        }
    }
    // AvalonEdit arranges inline UI elements at the TextLine top without applying their run baseline.
    internal sealed class TaskBoxElement : InlineObjectElement {
        readonly TaskBoxHost host;
        readonly bool prefix;
        internal TaskBoxElement(int length, TaskBoxHost element) : this(length, element, false) { }
        internal TaskBoxElement(int length, TaskBoxHost element, bool prefix) : base(length, element) { host = element; this.prefix = prefix; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            int stop = base.GetNextCaretPosition(visualColumn, direction, mode);
            if (prefix && stop == VisualColumn) return -1;
            return stop;
        }
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            if (context == null) throw new ArgumentNullException("context");
            return new TaskBoxRun(1, startVisualColumn, TextRunProperties, host);
        }
    }
    internal sealed class TaskBoxRun : InlineObjectRun {
        internal readonly int Column;
        internal TaskBoxRun(int length, int column, TextRunProperties properties, TaskBoxHost element)
            : base(length, properties, element) { Column = column; element.Bind(this); }
    }
    internal sealed class TaskBoxHost : Decorator {
        internal const double TemplateBox = 15;
        internal const double BaseBoxSize = TaskBoxDrawn;
        internal const double BaseGap = TaskBoxWidth - BaseBoxSize;
        internal readonly double BoxSize, Gap;
        internal readonly double BoxLeft;
        internal TaskBoxHost() : this(1) { }
        internal TaskBoxHost(double scale) { if (scale<=0) scale=1; BoxSize=BaseBoxSize*scale; Gap=BaseGap*scale; BoxLeft=TaskBoxLeftBase*scale; }
        internal TaskBoxRun Run;
        TextLine measured;
        double offset;
        internal void Bind(TaskBoxRun run) { Run = run; measured = null; offset = 0; }
        protected override Size MeasureOverride(Size availableSize) {
            if (Child != null) Child.Measure(new Size(BoxSize + Gap, BoxSize));
            return new Size(BoxSize + Gap, 0);
        }
        protected override Size ArrangeOverride(Size finalSize) {
            if (Child != null) Child.Arrange(new Rect(BoxLeft, Offset(), BoxSize, BoxSize));
            return new Size(BoxSize + Gap, 0);
        }
        double Offset() {
            VisualLine line = Run == null ? null : Run.VisualLine;
            if (line == null || line.IsDisposed || line.TextLines == null) { measured = null; return 0; }
            TextLine textLine = null;
            int start = 0;
            foreach (TextLine candidate in line.TextLines) {
                textLine = candidate;
                if (start + candidate.Length > Run.Column) break;
                start += candidate.Length;
            }
            if (Object.ReferenceEquals(textLine, measured)) return offset;
            measured = textLine;
            offset = 0;
            if (textLine == null) return 0;
            TextRunProperties properties = BandProperties(textLine, Run.Column - start);
            if (properties == null) properties = Run.Properties;
            if (properties == null) return 0;
            var metric = LiveCompositionGeometry.Metric(properties.Typeface, properties.FontRenderingEmSize);
            double descent = metric.Height - metric.Baseline;
            offset = textLine.Baseline - (metric.Baseline - descent) / 2 - BoxSize / 2 + TaskBoxDropEm * properties.FontRenderingEmSize;
            return offset;
        }
        TextRunProperties BandProperties(TextLine textLine, int target) {
            TextRunProperties first = null;
            int at = 0;
            foreach (var span in textLine.GetTextRunSpans()) {
                TextRun run = span.Value;
                TextRunProperties properties = run == null ? null : run.Properties;
                if (properties != null && run is TextCharacters) {
                    if (first == null) first = properties;
                    if (at + span.Length > target) return properties;
                }
                at += span.Length;
            }
            return first;
        }
    }
    internal sealed class InlineImageElement : InlineObjectElement {
        readonly ImageHost host;
        internal ImageHost Host { get { return host; } }
        internal InlineImageElement(int length, ImageHost element) : base(length, element) { host = element; }
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) {
            if (context == null) throw new ArgumentNullException("context");
            return new InlineImageRun(1, startVisualColumn, TextRunProperties, host);
        }
    }
    internal sealed class InlineImageRun : InlineObjectRun {
        internal readonly int Column;
        internal InlineImageRun(int length, int column, TextRunProperties properties, ImageHost element)
            : base(length, properties, element) { Column = column; element.Bind(this); }
    }
    internal sealed class ImageHost : Decorator {
        internal InlineImageRun Run;
        TextLine measured;
        double offset;
        bool centred;
        internal ImageHost(UIElement child) { Child = child; }
        internal double ProbeOffset { get { return offset; } }
        internal bool ProbeCentred { get { return centred; } }
        internal double ProbeHeight { get { return Child == null ? 0 : Child.DesiredSize.Height; } }
        internal void Bind(InlineImageRun run) { Run = run; measured = null; offset = 0; centred = false; }
        protected override Size MeasureOverride(Size availableSize) {
            if (Child == null) return new Size(0, 0);
            Child.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            Size size = Child.DesiredSize;
            centred = Child is Image && size.Width > 0 && size.Height > 0 && size.Height <= BandHeight();
            return new Size(size.Width, centred ? 0 : size.Height);
        }
        protected override Size ArrangeOverride(Size finalSize) {
            if (Child == null) return new Size(0, 0);
            Size size = Child.DesiredSize;
            if (centred) Child.Arrange(new Rect(0, Offset(size.Height), size.Width, size.Height));
            else Child.Arrange(new Rect(0, 0, size.Width, Math.Max(size.Height, finalSize.Height)));
            return new Size(size.Width, centred ? 0 : Math.Max(size.Height, finalSize.Height));
        }
        double BandHeight() {
            TextRunProperties properties = Run == null ? null : Run.Properties;
            if (properties == null) return 0;
            return LiveCompositionGeometry.Metric(properties.Typeface, properties.FontRenderingEmSize).Height;
        }
        double Offset(double height) {
            VisualLine line = Run == null ? null : Run.VisualLine;
            if (line == null || line.IsDisposed || line.TextLines == null) { measured = null; return 0; }
            TextLine textLine = null;
            int start = 0;
            foreach (TextLine candidate in line.TextLines) {
                textLine = candidate;
                if (start + candidate.Length > Run.Column) break;
                start += candidate.Length;
            }
            if (Object.ReferenceEquals(textLine, measured)) return offset;
            measured = textLine;
            offset = 0;
            if (textLine == null) return 0;
            TextRunProperties properties = BandProperties(textLine, Run.Column - start);
            if (properties == null) properties = Run.Properties;
            if (properties == null) return 0;
            var metric = LiveCompositionGeometry.Metric(properties.Typeface, properties.FontRenderingEmSize);
            double descent = metric.Height - metric.Baseline;
            offset = textLine.Baseline - (metric.Baseline - descent) / 2 - height / 2;
            return offset;
        }
        TextRunProperties BandProperties(TextLine textLine, int target) {
            TextRunProperties first = null;
            int at = 0;
            foreach (var span in textLine.GetTextRunSpans()) {
                TextRun run = span.Value;
                TextRunProperties properties = run == null ? null : run.Properties;
                if (properties != null && run is TextCharacters) {
                    if (first == null) first = properties;
                    if (at + span.Length > target) return properties;
                }
                at += span.Length;
            }
            return first;
        }
    }
    internal sealed class MarkerElement : VisualLineElement {
        readonly double width;
        readonly string label;
        readonly bool right, number, prefix, mark, emptyStop;
        internal MarkerElement(int length, double width, string label, bool right) : this(length, width, label, right, false, false) { }
        internal MarkerElement(int length, double width, string label, bool right, bool number) : this(length, width, label, right, number, false) { }
        internal MarkerElement(int length, double width, string label, bool right, bool number, bool prefix) : this(length, width, label, right, number, prefix, false, false) { }
        internal MarkerElement(int length, double width, string label, bool right, bool number, bool prefix, bool mark) : this(length, width, label, right, number, prefix, mark, false) { }
        internal MarkerElement(int length, double width, string label, bool right, bool number, bool prefix, bool mark, bool emptyStop) : base(1, length) { this.width = width; this.label = label; this.right = right; this.number = number; this.prefix = prefix; this.mark = mark; this.emptyStop = emptyStop; }
        internal string Label { get { return label; } }
        internal bool IsHeadingMark { get { return mark; } }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            if (emptyStop) {
                int end = VisualColumn + VisualLength;
                if (direction == LogicalDirection.Forward) return visualColumn < end ? end : -1;
                return visualColumn > end ? end : -1;
            }
            int stop = base.GetNextCaretPosition(visualColumn, direction, mode);
            if (prefix && stop == VisualColumn) return -1;
            return stop;
        }
        internal double NumberRoom = double.MaxValue;
        internal static double NumberRoomFor(ListState list, double scale) { return list == null ? 0 : list.Depth * IndentStepWidth(scale); }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new MarkerRun(TextRunProperties, width, label, number ? NumberRoom : double.MaxValue, number); }
    }
    internal sealed class TabIndentElement : VisualLineElement {
        readonly double width;
        internal TabIndentElement(double width) : base(1, 1) { this.width = width; }
        internal double Width { get { return width; } }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            if (mode != CaretPositioningMode.Normal && mode != CaretPositioningMode.EveryCodepoint) return -1;
            return base.GetNextCaretPosition(visualColumn, direction, mode);
        }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new MarkerRun(TextRunProperties, width, null, double.MaxValue, false); }
    }
    internal sealed class MarkerRun : InvisibleRun {
        static readonly Typeface DiscFace = new Typeface("Wingdings");
        static readonly Dictionary<string,Rect> InkBoxes = new Dictionary<string,Rect>();
        static readonly Dictionary<string,double> Bearings = new Dictionary<string,double>();
        static readonly Dictionary<string,double> Advances = new Dictionary<string,double>();
        readonly FormattedText text;
        readonly double width;
        readonly double drawX;
        readonly double drawInkLead;
        static Rect InkBox(string shown, Typeface face, double em, TextRunProperties properties, FormattedText same) {
            string key = shown + "|" + em.ToString("R", CultureInfo.InvariantCulture) + "|" + face.FontFamily.Source + "|" + face.Weight + "|" + face.Style;
            Rect box;
            if (InkBoxes.TryGetValue(key, out box)) return box;
            var one = same != null ? same : new FormattedText(shown, properties.CultureInfo, FlowDirection.LeftToRight, face, em, properties.ForegroundBrush);
            Geometry outline = one.BuildGeometry(new Point(0, 0));
            Rect bounds = outline == null ? Rect.Empty : outline.Bounds;
            box = bounds.IsEmpty ? new Rect(0, 0, one.WidthIncludingTrailingWhitespace, 0) : bounds;
            if (InkBoxes.Count > 256) InkBoxes.Clear();
            InkBoxes[key] = box;
            return box;
        }
        internal static double LeftBearing(char first, Typeface face, double em) {
            string key = "L" + first + "|" + em.ToString("R", CultureInfo.InvariantCulture) + "|" + face.FontFamily.Source + "|" + face.Weight + "|" + face.Style;
            double bearing;
            if (Bearings.TryGetValue(key, out bearing)) return bearing;
            var one = new FormattedText(first.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, em, Brushes.Black);
            Geometry outline = one.BuildGeometry(new Point(0, 0));
            Rect bounds = outline == null ? Rect.Empty : outline.Bounds;
            bearing = bounds.IsEmpty ? 0 : Math.Max(0, bounds.Left);
            if (Bearings.Count > 256) Bearings.Clear();
            Bearings[key] = bearing;
            return bearing;
        }
        internal static double RightBearing(char last, Typeface face, double em) {
            string key = last + "|" + em.ToString("R", CultureInfo.InvariantCulture) + "|" + face.FontFamily.Source + "|" + face.Weight + "|" + face.Style;
            double bearing;
            if (Bearings.TryGetValue(key, out bearing)) return bearing;
            var one = new FormattedText(last.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, em, Brushes.Black);
            Geometry outline = one.BuildGeometry(new Point(0, 0));
            Rect bounds = outline == null ? Rect.Empty : outline.Bounds;
            bearing = bounds.IsEmpty ? 0 : one.WidthIncludingTrailingWhitespace - bounds.Right;
            if (Bearings.Count > 256) Bearings.Clear();
            Bearings[key] = bearing;
            return bearing;
        }
        internal static double Advance(char c, Typeface face, double em) {
            string key = c + "|" + em.ToString("R", CultureInfo.InvariantCulture) + "|" + face.FontFamily.Source + "|" + face.Weight + "|" + face.Style;
            double advance;
            if (Advances.TryGetValue(key, out advance)) return advance;
            advance = new FormattedText(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, em, Brushes.Black).WidthIncludingTrailingWhitespace;
            if (Advances.Count > 256) Advances.Clear();
            Advances[key] = advance;
            return advance;
        }
        internal const double NumberNudgeEm = 0.0625;
        internal static double NumberX(double axis, double labelAdvance, char last, Typeface face, double em) {
            double delimiter = Char.IsDigit(last) ? 0 : Advance(last, face, em);
            return axis + Advance('0', face, em) / 2 - (labelAdvance - delimiter);
        }
        internal MarkerRun(TextRunProperties properties, double width, string label, double room, bool number) : base(properties, 0) {
            this.width = width;
            if (label == null) return;
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            bool disc=label=="•";
            Typeface shownFace = disc ? DiscFace : properties.Typeface;
            double em = properties.FontRenderingEmSize;
            string shown = disc ? "\u009f" : label;
            text = new FormattedText(shown, properties.CultureInfo, FlowDirection.LeftToRight,
                shownFace, em, properties.ForegroundBrush);
#if PROBES
            DiagMarkers++; DiagMarkerTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            #if PROBES
            long placed=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            double axis = this.width - AxisFromText(em);
            double x, inkLead = 0;
            if (number && shown.Length > 0) {
                x = NumberX(axis, text.WidthIncludingTrailingWhitespace, shown[shown.Length - 1], shownFace, em);
                x -= em * NumberNudgeEm;
                inkLead = LeftBearing(shown[0], shownFace, em);
                double delimiterInk = text.WidthIncludingTrailingWhitespace - RightBearing(shown[shown.Length - 1], shownFace, em);
                x = Math.Min(x, this.width - em * 0.2 - delimiterInk);
            } else if (disc || (label.Length == 1 && (label[0] == '-' || label[0] == '*' || label[0] == '+'))) {
                Rect ink = InkBox(shown, shownFace, em, properties, text);
                x = axis - (ink.Left + ink.Right) / 2;
            } else {
                double inkRight = shown.Length == 0 ? text.WidthIncludingTrailingWhitespace : text.WidthIncludingTrailingWhitespace - RightBearing(shown[shown.Length - 1], shownFace, em);
                x = this.width - inkRight - em * MarkerGapEm;
            }
            if (number && x + inkLead < -room) { this.width += Math.Ceiling(-room - x - inkLead); x = -room - inkLead; }
            drawX = x; drawInkLead = inkLead;
#if PROBES
            DiagMarkerTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-placed;
#endif
        }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            var metrics=new TextEmbeddedObjectMetrics(width, text == null ? 0 : text.Height, text == null ? 0 : text.Baseline);
#if PROBES
            DiagMarkerTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
            return metrics;
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            return text == null ? Rect.Empty : new Rect(0, -text.Baseline, width, text.Height);
        }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            if (text == null) return;
            #if PROBES
            long started=System.Diagnostics.Stopwatch.GetTimestamp();
#endif
            context.DrawText(text, new Point(Math.Max(-drawInkLead, origin.X + drawX), origin.Y - text.Baseline));
#if PROBES
            DiagMarkerTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
#endif
        }
    }

    internal sealed class AlertElement : VisualLineElement {
        readonly AlertKind kind;
        readonly string label;
        readonly Brush brush;
        readonly bool prefix;
        internal AlertElement(int length, AlertKind kind, string label, Brush brush, bool prefix) : base(1, length) { this.kind = kind; this.label = label; this.brush = brush; this.prefix = prefix; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) {
            int stop = base.GetNextCaretPosition(visualColumn, direction, mode);
            if (prefix && stop == VisualColumn) return -1;
            return stop;
        }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new AlertRun(TextRunProperties, kind, label, brush); }
    }
    internal sealed class AlertRun : InvisibleRun {
        readonly FormattedText text;
        readonly double em, size, gap, width;
        readonly bool drawLabel;
        readonly Geometry outline, dots;
        readonly Pen pen;
        readonly Brush brush;
        internal AlertRun(TextRunProperties properties, AlertKind kind, string label, Brush brush) : base(properties, 0) {
            this.brush = brush;
            em = properties.FontRenderingEmSize;
            Typeface face = properties.Typeface;
            Typeface semi = new Typeface(face.FontFamily, face.Style, FontWeights.SemiBold, face.Stretch);
            drawLabel = !string.IsNullOrEmpty(label);
            text = new FormattedText(drawLabel ? label : "Ag", properties.CultureInfo, FlowDirection.LeftToRight, semi, em, brush);
            size = Math.Max(8, Math.Round(em * 0.85));
            gap = Math.Round(em * 0.45);
            width = size + gap + (drawLabel ? Math.Ceiling(text.WidthIncludingTrailingWhitespace) : 0);
            outline = AlertIcons.Stroke(kind);
            dots = AlertIcons.Dots(kind);
            pen = new Pen(brush, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze();
        }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(width, text.Height, text.Baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            return new Rect(0, -text.Baseline, width, text.Height);
        }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            double top = origin.Y - em * 0.36 - size / 2;
            context.PushTransform(new TranslateTransform(origin.X, top));
            context.PushTransform(new ScaleTransform(size / 16, size / 16));
            if (outline != null) context.DrawGeometry(null, pen, outline);
            if (dots != null) context.DrawGeometry(brush, null, dots);
            context.Pop();
            context.Pop();
            if (drawLabel) context.DrawText(text, new Point(origin.X + size + gap, origin.Y - text.Baseline));
        }
    }

    internal sealed class TocElement : VisualLineElement {
        readonly Session session;
        internal readonly DocumentLine Line;
        internal TocLayout Layout;
        internal readonly bool WholeLine;
        internal TocElement(int documentLength, bool wholeLine, Session session, DocumentLine line) : base(1, documentLength) { this.session = session; Line = line; WholeLine = wholeLine; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) { return -1; }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new TocRun(TextRunProperties, session, this); }
        internal int RowAt(VisualLine line, Point documentPoint) {
            if (Layout == null || Layout.Count == 0 || line == null || VisualColumn < 0) return -1;
            Point box = Layout.BoxOrigin(line.GetVisualPosition(VisualColumn, VisualYPosition.Baseline));
            if (documentPoint.X < box.X || documentPoint.X > box.X + Layout.BoxWidth) return -1;
            double top = box.Y + Layout.PadY;
            double local = documentPoint.Y - top;
            if (local < 0) return -1;
            int row = (int)(local / Layout.RowHeight);
            return row < Layout.Count ? row : -1;
        }
    }
    internal sealed class TocRun : InvisibleRun {
        readonly TocElement element;
        internal TocRun(TextRunProperties properties, Session session, TocElement element) : base(properties, 0) {
            this.element = element;
            element.Layout = TocLayout.Build(properties, session, element.WholeLine, element.Line);
        }
        public override LineBreakCondition BreakBefore { get { return LineBreakCondition.BreakPossible; } }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            TocLayout layout = element.Layout;
            if (layout == null || layout.Count == 0) return new TextEmbeddedObjectMetrics(0, 0, 0);
            return new TextEmbeddedObjectMetrics(layout.BoxWidth, layout.Height, layout.WholeLine ? layout.BoxHeight : 0);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            TocLayout layout = element.Layout;
            if (layout == null || layout.Count == 0) return Rect.Empty;
            return layout.WholeLine ? new Rect(0, -layout.BoxHeight, layout.BoxWidth, layout.Height)
                : new Rect(-layout.LeftShift, 0, layout.BoxWidth, layout.Height);
        }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            TocLayout layout = element.Layout;
            if (layout == null || layout.Count == 0) return;
            layout.BuildDrawing();
            if (layout.Drawing == null) return;
            Point box = layout.BoxOrigin(origin);
            context.PushTransform(new TranslateTransform(box.X, box.Y));
            context.DrawDrawing(layout.Drawing);
            context.Pop();
        }
    }
    internal sealed class TocLayout {
        internal FormattedText[] Rows;
        internal double[] Indents;
        internal int Count;
        internal double RowHeight, PadX, PadY, TopGap, BoxWidth, BoxHeight, Height;
        internal bool WholeLine;
        internal double LeftShift;
        internal Brush Background;
        internal Pen Border;
        internal DrawingGroup Drawing;
        internal Point BoxOrigin(Point baseline) {
            return new Point(Math.Max(0, baseline.X - LeftShift), WholeLine ? baseline.Y - BoxHeight : baseline.Y + TopGap);
        }
        internal void BuildDrawing() {
            if (Drawing != null || Count == 0) return;
            var group = new DrawingGroup();
            using (DrawingContext dc = group.Open()) {
                Rect box = new Rect(0, 0, BoxWidth, BoxHeight);
                dc.PushOpacity(0.5);
                dc.DrawRoundedRectangle(Background, null, box, 4, 4);
                dc.Pop();
                dc.DrawRoundedRectangle(null, Border, box, 4, 4);
                for (int i = 0; i < Count; i++) {
                    FormattedText text = Rows[i];
                    if (text == null) continue;
                    double y = PadY + i * RowHeight + (RowHeight - text.Height) / 2;
                    dc.DrawText(text, new Point(PadX + Indents[i], y));
                }
            }
            group.Freeze();
            Drawing = group;
        }
        internal static TocLayout Build(TextRunProperties properties, Session session, bool wholeLine, DocumentLine line) {
            var layout = new TocLayout();
            layout.WholeLine = wholeLine;
            TocData data = session.Toc;
            TocEntry[] entries = data != null && data.Entries != null && Object.ReferenceEquals(data.Document, session.Document) ? data.Entries : null;
            layout.Count = entries == null ? 0 : entries.Length;
            layout.TopGap = wholeLine ? 0 : Math.Round(properties.FontRenderingEmSize * 0.4);
            layout.Background = session.Colors.Code;
            layout.Border = new Pen(session.Colors.Rule, 1);
            layout.Border.Freeze();
            if (layout.Count == 0) return layout;
            double em = Math.Max(6, properties.FontRenderingEmSize);
            layout.RowHeight = Math.Ceiling(em * 1.45);
            layout.PadX = Math.Round(em * 0.8);
            layout.PadY = Math.Round(em * 0.5);
            double view = session.View.ActualWidth;
            double width = view > 80 ? Math.Min(view - 24, 600) : view > 0 ? Math.Max(40, view - 8) : 320;
            layout.BoxWidth = Math.Round(width);
            layout.BoxHeight = Math.Ceiling(layout.PadY * 2 + layout.Count * layout.RowHeight);
            layout.Height = layout.BoxHeight + layout.TopGap;
            if (!wholeLine && line != null && !line.IsDeleted && session.Document != null) {
                string source = session.Document.GetText(line);
                var measure = new FormattedText(source, properties.CultureInfo, FlowDirection.LeftToRight,
                    properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
                layout.LeftShift = measure.WidthIncludingTrailingWhitespace;
            }
            layout.Rows = new FormattedText[layout.Count];
            layout.Indents = new double[layout.Count];
            double dip = session.PixelsPerDip();
            Typeface face = properties.Typeface;
            Brush ink = session.Colors.Muted;
            for (int i = 0; i < layout.Count; i++) {
                TocEntry entry = entries[i];
                int level = Math.Max(1, Math.Min(6, entry.Level));
                double indent = (level - 1) * em * 0.9;
                layout.Indents[i] = indent;
                var text = new FormattedText(entry.Title == null ? "" : entry.Title, properties.CultureInfo, FlowDirection.LeftToRight,
                    face, em * 0.92, ink, dip);
                text.MaxTextWidth = Math.Max(20, layout.BoxWidth - layout.PadX * 2 - indent);
                text.MaxLineCount = 1;
                text.Trimming = TextTrimming.CharacterEllipsis;
                layout.Rows[i] = text;
            }
            return layout;
        }
    }
    internal sealed class BackrefElement : VisualLineElement {
        readonly Session session;
        internal BackrefElement(int documentLength, Session session) : base(1, documentLength) { this.session = session; }
        public override bool IsWhitespace(int visualColumn) { return true; }
        public override int GetNextCaretPosition(int visualColumn, LogicalDirection direction, CaretPositioningMode mode) { return -1; }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new BackrefRun(TextRunProperties, session); }
    }
    internal sealed class BackrefRun : InvisibleRun {
        readonly FormattedText text;
        readonly double gap;
        internal BackrefRun(TextRunProperties properties, Session session) : base(properties, 0) {
            gap = Math.Round(properties.FontRenderingEmSize * 0.5);
            text = new FormattedText(((char)0x21A9).ToString(), properties.CultureInfo, FlowDirection.LeftToRight,
                properties.Typeface, properties.FontRenderingEmSize * 0.85, session.Colors.Muted, session.PixelsPerDip());
        }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(gap + text.WidthIncludingTrailingWhitespace, text.Height, text.Baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            return new Rect(0, -text.Baseline, gap + text.WidthIncludingTrailingWhitespace, text.Height);
        }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            context.DrawText(text, new Point(origin.X + gap, origin.Y - text.Baseline));
        }
    }
    internal sealed class EmojiElement : VisualLineElement {
        readonly string glyph;
        internal EmojiElement(int documentLength, string glyph) : base(1, documentLength) { this.glyph = glyph; }
        public override TextRun CreateTextRun(int column, ITextRunConstructionContext context) { return new EmojiRun(TextRunProperties, glyph); }
    }
    internal sealed class EmojiRun : InvisibleRun {
        readonly FormattedText text;
        internal EmojiRun(TextRunProperties properties, string glyph) : base(properties, 0) {
            Typeface face = properties.Typeface;
            string baseName = face.FontFamily.Source;
            var family = new FontFamily(String.IsNullOrEmpty(baseName) ? "Segoe UI Emoji" : "Segoe UI Emoji, " + baseName);
            text = new FormattedText(glyph, properties.CultureInfo, FlowDirection.LeftToRight,
                new Typeface(family, face.Style, face.Weight, face.Stretch), properties.FontRenderingEmSize, properties.ForegroundBrush);
        }
        public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth) {
            return new TextEmbeddedObjectMetrics(text.WidthIncludingTrailingWhitespace, text.Height, text.Baseline);
        }
        public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways) {
            return new Rect(0, -text.Baseline, text.WidthIncludingTrailingWhitespace, text.Height);
        }
        public override void Draw(DrawingContext context, Point origin, bool rightToLeft, bool sideways) {
            context.DrawText(text, new Point(origin.X, origin.Y - text.Baseline));
        }
    }

    internal sealed class MarkdownTransformer : DocumentColorizingTransformer {
        readonly Session session;
        internal MarkdownTransformer(Session session) { this.session = session; }
        protected override void Colorize(ITextRunConstructionContext context) {
            session.GuardFoldBelow(context.VisualLine);
            base.Colorize(context);
        }
        protected override void ColorizeLine(DocumentLine line) {
            LineInfo info = session.Info(line);
            if (line.Length == 0 || info.Row!=null) return;
            if ((info.Delimiter || info.SetextUnderline > 0) && !session.Raw(line)) {
                ChangeLinePart(line.Offset,line.EndOffset,delegate(VisualLineElement element) { SetLiveEmSize(element.TextRunProperties, .1); });
                return;
            }
            if (info.Heading > 0 || info.Quote || info.HtmlQuote > 0 || info.Code || info.Header) {
                int styleStart = info.List != null && (info.Heading > 0 || info.Quote) ? info.ListBody : 0;
                ChangeLinePart(line.Offset + styleStart, line.EndOffset, delegate(VisualLineElement element) {
                    VisualLineElementTextRunProperties p = element.TextRunProperties;
                    Typeface old = p.Typeface;
                    p.SetTypeface(new Typeface(info.Code ? CodeFamily : old.FontFamily, old.Style,
                        info.Heading > 0 || info.Header ? FontWeights.Bold : old.Weight, old.Stretch));
                    if (info.Heading > 0) SetLiveEmSize(p, session.Options.FontSize * HeadingScale[info.Heading]);
                    if ((info.Quote || info.HtmlQuote > 0) && !(info.Code && (info.FenceLine || info.Before.Fence != '\0'))) p.SetForegroundBrush(session.Colors.QuoteText);
                });
            }
            bool rawLine = session.Raw(line);
            foreach (StyledPart part in info.Styles) {
                if (rawLine && (part.Style & (Style.HtmlSup | Style.HtmlSub)) != 0) continue;
                StyledPart captured = part;
                ChangeLinePart(line.Offset + part.Start, line.Offset + part.Start + part.Length, delegate(VisualLineElement element) {
                    VisualLineElementTextRunProperties p = element.TextRunProperties;
                    Typeface old = p.Typeface;
                    Style style = captured.Style;
                    p.SetTypeface(new Typeface((style & Style.Code) != 0 ? CodeFamily : old.FontFamily,
                        (style & Style.Italic) != 0 ? FontStyles.Italic : old.Style,
                        (style & Style.Bold) != 0 ? FontWeights.Bold : (style & Style.SemiBold) != 0 ? FontWeights.SemiBold : old.Weight, old.Stretch));
                    if ((style & Style.Link) != 0) p.SetForegroundBrush(session.Colors.Link);
                    if ((style & Style.Muted) != 0) p.SetForegroundBrush(session.Colors.Muted);
                    if (captured.Color != null) p.SetForegroundBrush(captured.Color);
                    if (captured.Size > 0) SetLiveEmSize(p, captured.Size);
                    else if (captured.SizeEm > 0) {
                        double em = session.Options.FontSize * captured.SizeEm;
                        if (em < 6) em = 6;
                        if (em > 120) em = 120;
                        SetLiveEmSize(p, em);
                    }
                    if ((style & Style.Small) != 0) SetLiveEmSize(p, session.Options.FontSize * 0.9);
                    HtmlProperties(p, style, session.Colors.Muted, true);
                });
            }
            if (!rawLine) {
                foreach (StyledPart part in info.Styles) {
                    if ((part.Style & (Style.HtmlSup | Style.HtmlSub)) == 0) continue;
                    ChangeLinePart(line.Offset + part.Start, line.Offset + part.Start + part.Length, delegate(VisualLineElement element) {
                        if (ClassifyScriptElement(element) == ScriptPiece.Skip) return;
                        element.TextRunProperties.SetForegroundBrush(Brushes.Transparent);
                    });
                }
            }
        }
    }

    internal sealed class KeyboardBoxLayer : FrameworkElement {
        readonly Session session;
        readonly BlockRenderer renderer;
        internal KeyboardBoxLayer(Session session, BlockRenderer renderer) {
            this.session = session;
            this.renderer = renderer;
            IsHitTestVisible = false;
            Focusable = false;
        }
        protected override void OnRender(DrawingContext drawingContext) {
            base.OnRender(drawingContext);
            if (session.IsDisposed) return;
            renderer.DrawKeyboardLayer(session.View, drawingContext);
        }
    }

    internal sealed class BlockRenderer : IBackgroundRenderer {
        readonly Session session;
        Palette colors;
        Pen rule, quote, detailsBar, tableRule;
        Pen copyPen;
        Brush hoverBrush;
        bool hoverLoaded;
        readonly Pen[] alertBars = new Pen[6];
        internal BlockRenderer(Session session) {
            this.session = session;
        }
        Pen BarPen(LineInfo info, int level) {
            return info.Alert != AlertKind.None && level == info.AlertLevel ? alertBars[(int)info.Alert] : quote;
        }
        void EnsurePens() {
            if (ReferenceEquals(colors, session.Colors)) return;
            colors = session.Colors;
            hoverLoaded = false;
            rule = new Pen(colors.Rule, 1);
            rule.Freeze();
            quote = new Pen(colors.QuoteBar, 3);
            quote.Freeze();
            detailsBar = new Pen(colors.QuoteBar, 2);
            detailsBar.Freeze();
            copyPen = new Pen(colors.Muted, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            copyPen.Freeze();
            for (int kind = 1; kind <= 5; kind++) { alertBars[kind] = new Pen(colors.Alert[kind], 4); alertBars[kind].Freeze(); }
            tableRule=new Pen(BrushOf(session.Options.Dark ? "#707C8E" : "#ADB8C6"),.5); tableRule.Freeze();
        }
        Brush HoverBrush() {
            if (!hoverLoaded) { hoverBrush = session.Editor.TryFindResource("Hover") as Brush; hoverLoaded = true; }
            return hoverBrush;
        }
        void DrawCodeCopy(TextView textView, DrawingContext drawingContext, double width) {
            int opener = session.CodeCopyOpener;
            if (opener <= 0) return;
            Rect iconBox, square;
            if (!session.CodeCopyGeometry(opener, width, out iconBox, out square)) return;
            if (session.CodeCopyOnIcon) {
                Brush hover = HoverBrush();
                if (hover != null) drawingContext.DrawRoundedRectangle(hover, null, square, 4, 4);
            }
            Geometry glyph = session.CodeCopyCheck ? CopyCheckGeometry : CopyIconGeometry;
            drawingContext.PushTransform(new TranslateTransform(iconBox.X, iconBox.Y));
            drawingContext.PushTransform(new ScaleTransform(iconBox.Width / 24.0, iconBox.Height / 24.0));
            drawingContext.DrawGeometry(null, copyPen, glyph);
            drawingContext.Pop();
            drawingContext.Pop();
        }
        double HeadingMarkX(TextView textView, VisualLine line, LineInfo info, VisualLineElement at) {
            double x = at is MarkerElement
                ? line.GetTextLineVisualXPosition(line.GetTextLine(at.VisualColumn), at.VisualColumn + at.VisualLength) - session.HeadingShift(info.Heading)
                : line.GetVisualPosition(at.VisualColumn, VisualYPosition.LineTop).X;
            return x - textView.HorizontalOffset;
        }
        void DrawHeadingMark(TextView textView, DrawingContext drawingContext, VisualLine line, LineInfo info) {
            VisualLineElement at = null;
            for (int i = 0; i < line.Elements.Count && i < 24; i++) {
                VisualLineElement element = line.Elements[i];
                InvisibleElement hidden = element as InvisibleElement;
                if (hidden != null) {
                    if (hidden.Gap > 0) { at = element; break; }
                    continue;
                }
                MarkerElement marker = element as MarkerElement;
                if (marker != null && marker.IsHeadingMark) { at = element; break; }
            }
            if (at == null) return;
            double dip = session.PixelsPerDip();
            if (session.Options.HeadingHash) { DrawHeadingHash(textView, drawingContext, line, info, at, dip); return; }
            int slantHeight = session.HeadingBarHeight(info.Heading, dip);
            int width = HeadingMark.MarkWidth(info.Heading, dip, slantHeight);
            double x = HeadingMarkX(textView, line, info, at);
            if (x + width / dip < 0 || x > textView.ActualWidth) return;
            double baseline = line.GetVisualPosition(at.VisualColumn, VisualYPosition.Baseline).Y - textView.VerticalOffset;
            double above, below = 0;
            if (!HeadingMark.Ink(line, info.Text, out above, out below)) {
                above = session.Options.FontSize * HeadingScale[info.Heading] * HeadingMark.CapRatio(session.Options.Family);
                below = 0;
            }
            double bottom = Math.Round((baseline + below) * dip), top = Math.Round((baseline - above) * dip);
            if (bottom - top < 1) top = bottom - 1;
            double left = Math.Round(x * dip);
            Geometry geometry = HeadingMark.MarkGeometry(info.Heading, dip, (int)(bottom - top), slantHeight);
            Brush brush = MarkBrush(info);
            drawingContext.PushOpacity(0.5);
            drawingContext.PushTransform(new MatrixTransform(1 / dip, 0, 0, 1 / dip, left / dip, top / dip));
            drawingContext.DrawGeometry(brush, null, geometry);
            drawingContext.Pop();
            drawingContext.Pop();
        }
        void DrawHeadingHash(TextView textView, DrawingContext drawingContext, VisualLine line, LineInfo info, VisualLineElement at, double dip) {
            double x = HeadingMarkX(textView, line, info, at);
            double shift = session.HeadingShift(info.Heading);
            if (x + shift < 0 || x > textView.ActualWidth) return;
            double baseline = line.GetVisualPosition(at.VisualColumn, VisualYPosition.Baseline).Y - textView.VerticalOffset;
            FormattedText text = HeadingMark.HashText(info.Heading, session.Options.Family, session.Options.FontSize * HeadingScale[info.Heading], dip);
            text.SetForegroundBrush(MarkBrush(info));
            drawingContext.PushOpacity(0.5);
            drawingContext.DrawText(text, new Point(x, baseline - text.Baseline));
            drawingContext.Pop();
        }
        Brush MarkBrush(LineInfo info) {
            Brush brush = (info.Quote || info.HtmlQuote > 0) ? session.Colors.QuoteText : session.Colors.Foreground;
            string text = info.Text;
            List<Replacement> replacements = info.Replacements;
            int pos = 0;
            for (int i = 0; i < replacements.Count; i++) {
                if (replacements[i].Mark) { pos = replacements[i].Start + replacements[i].Length; break; }
            }
            bool moved = true;
            while (moved && pos < text.Length) {
                moved = false;
                if (text[pos] == ' ' || text[pos] == '\t') { pos++; moved = true; continue; }
                for (int i = 0; i < replacements.Count; i++) {
                    Replacement replacement = replacements[i];
                    if (replacement.Start == pos && replacement.Length > 0 && replacement.Kind == ReplacementKind.Hidden) {
                        pos = replacement.Start + replacement.Length;
                        moved = true;
                        break;
                    }
                }
            }
            if (pos >= text.Length) return brush;
            for (int i = 0; i < info.Styles.Count; i++) {
                StyledPart part = info.Styles[i];
                if (pos < part.Start || pos >= part.Start + part.Length) continue;
                if ((part.Style & Style.Link) != 0) brush = session.Colors.Link;
                if ((part.Style & Style.Muted) != 0) brush = session.Colors.Muted;
                if (part.Color != null) brush = part.Color;
            }
            return brush;
        }
        public KnownLayer Layer { get { return KnownLayer.Background; } }
        public void Draw(TextView textView, DrawingContext drawingContext) {
            if (!textView.VisualLinesValid) return;
#if PROBES
            DiagDraws++;
#endif
            EnsurePens();
            double width = Math.Max(0, textView.ActualWidth);
            double headerEnd = -1, headerLeft = 0;
            foreach (VisualLine line in textView.VisualLines) {
                LineInfo info = session.Info(line.FirstDocumentLine);
                double y = line.VisualTop - textView.VerticalOffset;
                if (info.Code) {
                    double gap = session.CodeOpenerGap(line);
                    if (!info.Mermaid || session.MermaidFoldedPicture(line.FirstDocumentLine) == null) drawingContext.DrawRectangle(session.Colors.Code, null, new Rect(0, y + gap, width, Math.Max(0, line.Height - gap)));
                }
                else if (info.FrontMatter) {
                    drawingContext.PushOpacity(0.6);
                    drawingContext.DrawRectangle(session.Colors.Code, null, new Rect(0, y, width, line.Height));
                    drawingContext.Pop();
                }
                StrutElement strut = StrutOf(line);
                bool raw = strut != null ? strut.Raw : session.Raw(line.FirstDocumentLine);
                if (info.Row == null) DrawInlineShades(drawingContext, textView, line, info, raw);
                if (!raw && info.Row == null) DrawScriptText(drawingContext, textView, line, info);
                double barRight = double.NegativeInfinity;
                if (info.Quote && !raw) {
                    int levels = 0;
                    foreach (VisualLineElement element in line.Elements) {
                        int offset = element.RelativeTextOffset;
                        if (!(element is MarkerElement) || element.DocumentLength == 0 || offset >= info.Text.Length || info.Text[offset] != '>') continue;
                        double x = line.GetVisualPosition(element.VisualColumn, VisualYPosition.LineTop).X - textView.HorizontalOffset + ((info.List != null && offset >= info.ListBody) || info.ItemList != null ? 0 : session.Options.FontSize * 0.23);
                        drawingContext.DrawLine(BarPen(info, levels + 1), new Point(x, y), new Point(x, y + line.Height));
                        double elemEnd = line.GetTextLineVisualXPosition(line.GetTextLine(element.VisualColumn), element.VisualColumn + element.VisualLength) - textView.HorizontalOffset;
                        barRight = Math.Max(barRight, Math.Max(elemEnd, x + 4));
                        if (++levels >= info.QuoteLevels) break;
                    }
                    if (levels == 0 && info.LazyQuote) {
                        bool lazyApplies = LazyQuoteGenerator.Applies(session, line.FirstDocumentLine, info);
                        int bars = lazyApplies ? info.LazyLevels : 1;
                        double quoteBase = 0;
                        bool foundLead = false;
                        if (lazyApplies) {
                            foreach (VisualLineElement element in line.Elements) {
                                if (element is MarkerElement && element.RelativeTextOffset == 0 && element.DocumentLength == 0) {
                                    quoteBase = Math.Max(0, line.GetTextLineVisualXPosition(line.GetTextLine(element.VisualColumn), element.VisualColumn + element.VisualLength) - session.Options.FontSize * 0.9 * info.LazyLevels);
                                    foundLead = true;
                                    break;
                                }
                            }
                        }
                        if (!foundLead && LazyQuoteGenerator.HtmlIndentApplies(session, line.FirstDocumentLine, info))
                            quoteBase = session.Options.FontSize * info.HtmlIndentEm;
                        for (int bar = 0; bar < bars; bar++) {
                            double x = quoteBase + session.Options.FontSize * (0.9 * bar + 0.23) - textView.HorizontalOffset;
                            drawingContext.DrawLine(BarPen(info, bar + 1), new Point(x, y), new Point(x, y + line.Height));
                            barRight = Math.Max(barRight, x + session.Options.FontSize * 0.67);
                        }
                    }
                }
                bool keepHtmlBars = !raw || (!info.HtmlTagLine && info.SummaryStart < 0);
                if (info.HtmlBarCount > 0 && keepHtmlBars && (!info.HtmlTable || !session.HtmlTableCanShow(line.FirstDocumentLine))) {
                    for (int bar = 0; bar < info.HtmlBarCount; bar++) {
                        double x = session.Options.FontSize * (0.9 * bar + 0.23) - textView.HorizontalOffset;
                        drawingContext.DrawLine(((info.HtmlBarMask >> bar) & 1) != 0 ? detailsBar : quote, new Point(x, y), new Point(x, y + line.Height));
                        barRight = Math.Max(barRight, x + session.Options.FontSize * 0.67);
                    }
                }
                if (info.Heading > 0 && !raw && !info.Table && session.Options.HeadingMarks) DrawHeadingMark(textView, drawingContext, line, info);
                RowLayout row = strut == null ? null : strut.Layout;
                if (info.Table && !info.Delimiter && row != null) {
                    double end = row.Boundaries[row.Boundaries.Length - 1], left=row.Indent-textView.HorizontalOffset;
                    Brush shade = info.Header ? session.Colors.TableHead : session.Colors.TableCell;
                    if (shade != null) drawingContext.DrawRectangle(shade, null, new Rect(left, y, Math.Max(0, end-row.Indent), line.Height));
                    for (int c = 0; c < row.Boundaries.Length; c++) {
                        double x = row.Boundaries[c] - textView.HorizontalOffset;
                        drawingContext.DrawLine(tableRule, new Point(x, y), new Point(x, y + line.Height));
                    }
                    drawingContext.DrawLine(tableRule,new Point(left,y),new Point(left+end-row.Indent,y));
                    drawingContext.DrawLine(tableRule,new Point(left,y+line.Height),new Point(left+end-row.Indent,y+line.Height));
                    if (info.Header) { headerLeft = left; headerEnd = left + end - row.Indent; }
                }
                if (info.Row != null) DrawCellShades(drawingContext, textView, line);
                if (info.Delimiter && !raw) {
                    if (headerEnd > headerLeft && session.Colors.TableCell != null) drawingContext.DrawRectangle(session.Colors.TableCell, null, new Rect(headerLeft, y, headerEnd - headerLeft, line.Height));
                    if (headerEnd > headerLeft) drawingContext.DrawLine(rule, new Point(headerLeft, y + line.Height / 2), new Point(headerEnd, y + line.Height / 2));
                    headerEnd = -1;
                    continue;
                }
                if (info.Rule && !raw) {
                    double middle = y + line.Height / 2;
                    double ruleLeft = Math.Max(8, 8 + session.Options.FontSize * info.HtmlIndentEm - textView.HorizontalOffset);
                    if (!double.IsNegativeInfinity(barRight)) ruleLeft = Math.Max(ruleLeft, barRight + 8);
                    if (width - 8 > ruleLeft)
                        drawingContext.DrawLine(rule, new Point(ruleLeft, middle), new Point(width - 8, middle));
                }
            }
            DrawCodeCopy(textView, drawingContext, width);
        }
        internal void DrawKeyboardLayer(TextView textView, DrawingContext drawingContext) {
            if (!textView.VisualLinesValid) return;
            EnsurePens();
            foreach (VisualLine line in textView.VisualLines) {
                if (line.IsDisposed) continue;
                DocumentLine docLine = line.FirstDocumentLine;
                if (docLine.IsDeleted) continue;
                LineInfo info = session.Info(docLine);
                StrutElement strut = StrutOf(line);
                if (!(strut != null ? strut.Raw : session.Raw(docLine))) DrawKeyboardBoxes(drawingContext, textView, line, info);
            }
        }
        void DrawKeyboardBoxes(DrawingContext drawingContext, TextView textView, VisualLine line, LineInfo info) {
            if (info.Row != null) {
                DrawTableKeyboardBoxes(drawingContext, textView, line, info);
                return;
            }
            FontFamily bodyFamily = session.CellDefaults[0].Typeface.FontFamily;
            foreach (StyledPart part in info.Styles) {
                if ((part.Style & Style.Keyboard) == 0 || part.Length <= 0) continue;
                int from = part.Start, to = part.Start + part.Length;
                int runStart = -1, runEnd = -1;
                double runAscent = 0, runDescent = 0;
                int leadPadCol = -1, trailPadCol = -1;
                foreach (VisualLineElement candidate in line.Elements) {
                    InvisibleElement hidden = candidate as InvisibleElement;
                    if (hidden == null || hidden.PadEm <= 0) continue;
                    if (hidden.RelativeTextOffset + hidden.DocumentLength == from) leadPadCol = hidden.VisualColumn;
                    if (hidden.RelativeTextOffset == to) trailPadCol = hidden.VisualColumn;
                }
                bool hasLeadPad = leadPadCol >= 0, hasTrailPad = trailPadCol >= 0;
                double leadPad = hasLeadPad ? session.Options.FontSize * KeyboardPadEm : 0;
                double trailPad = hasTrailPad ? session.Options.FontSize * KeyboardPadEm : 0;
                bool firstRun = true;
                foreach (VisualLineElement element in line.Elements) {
                    if (element.DocumentLength <= 0 || element.VisualLength <= 0) continue;
                    int relative = element.RelativeTextOffset;
                    int end = relative + element.DocumentLength;
                    if (end <= from) continue;
                    if (relative >= to) break;
                    InvisibleElement invisible = element as InvisibleElement;
                    if (invisible != null) {
                        if (invisible.PadEm <= 0 && runStart >= 0 && element.VisualColumn == runEnd && relative >= from && end <= to)
                            runEnd = element.VisualColumn + element.VisualLength;
                        continue;
                    }
                    int a = Math.Max(from, relative), b = Math.Min(to, end);
                    if (b <= a) continue;
                    int startColumn, endColumn;
                    if (element.DocumentLength == element.VisualLength) {
                        startColumn = element.GetVisualColumn(a);
                        endColumn = element.GetVisualColumn(b);
                    } else {
                        startColumn = element.VisualColumn;
                        endColumn = element.VisualColumn + element.VisualLength;
                    }
                    if (endColumn <= startColumn) continue;
                    TextRunProperties props = element.TextRunProperties;
                    Typeface elemFace = props == null ? null : props.Typeface;
                    double elemEm = props == null ? 0 : props.FontRenderingEmSize;
                    if (a == from && elemEm > 0) {
                        if (hasLeadPad) leadPad = elemEm * KeyboardPadEm;
                        if (hasTrailPad) trailPad = elemEm * KeyboardPadEm;
                    }
                    if (runStart >= 0 && startColumn == runEnd) {
                        runEnd = endColumn;
                        GrowShadeBand(bodyFamily, elemFace, elemEm, ref runAscent, ref runDescent);
                        continue;
                    }
                    if (runStart >= 0) {
                        DrawKeyboardRange(drawingContext, textView, line, runStart, runEnd, runAscent, runDescent, firstRun ? leadPad : 0, 0, firstRun ? leadPadCol : -1, -1);
                        firstRun = false;
                    }
                    runStart = startColumn; runEnd = endColumn;
                    runAscent = 0; runDescent = 0;
                    GrowShadeBand(bodyFamily, elemFace, elemEm, ref runAscent, ref runDescent);
                }
                if (runStart >= 0) DrawKeyboardRange(drawingContext, textView, line, runStart, runEnd, runAscent, runDescent, firstRun ? leadPad : 0, trailPad, firstRun ? leadPadCol : -1, trailPadCol);
            }
        }
        void DrawTableKeyboardBoxes(DrawingContext drawingContext, TextView textView, VisualLine line, LineInfo info) {
            TableRowElement rowElement = null;
            foreach (VisualLineElement element in line.Elements) {
                rowElement = element as TableRowElement;
                if (rowElement != null) break;
            }
            if (rowElement == null) return;
            FontFamily bodyFamily = session.CellDefaults[0].Typeface.FontFamily;
            IList<TableToken> tokens = rowElement.Tokens;
            foreach (StyledPart part in info.Styles) {
                if ((part.Style & Style.Keyboard) == 0 || part.Length <= 0) continue;
                int from = part.Start, to = part.Start + part.Length;
                double keyPad = rowElement.KeyboardPad(from);
                for (int t = 0; t < tokens.Count; t++) {
                    TableToken token = tokens[t];
                    if (token.Text == null || token.Length <= 0) continue;
                    CellText cellText = token.Text;
                    if (to <= cellText.SourceStart || from >= cellText.SourceStart + cellText.SourceLength) continue;
                    int tStart = token.TextStart, tEnd = Math.Min(cellText.Text.Length, tStart + token.Length);
                    for (int p = tStart; p < tEnd; ) {
                        if (cellText.IsPad(p) || cellText.Map[p] < from || cellText.Map[p] >= to) { p++; continue; }
                        int runStart = p;
                        double runAscent = 0, runDescent = 0;
                        while (p < tEnd && !cellText.IsPad(p) && cellText.Map[p] >= from && cellText.Map[p] < to) {
                            GrowCellBand(bodyFamily, cellText.Properties, p, ref runAscent, ref runDescent);
                            p++;
                        }
                        int runEnd = p;
                        bool hasLead = runStart - 1 >= tStart && cellText.IsPad(runStart - 1) && !cellText.IsClosePad(runStart - 1);
                        bool hasTrail = runEnd < tEnd && cellText.IsPad(runEnd) && cellText.IsClosePad(runEnd);
                        int col0 = rowElement.VisualColumn + token.Start + (runStart - tStart);
                        int col1 = rowElement.VisualColumn + token.Start + (runEnd - tStart);
                        DrawKeyboardRange(drawingContext, textView, line, col0, col1, runAscent, runDescent, hasLead ? keyPad : 0, hasTrail ? keyPad : 0);
                    }
                }
            }
        }
        static int MergeHorizontalIntervals(List<double> mins, List<double> maxs, double tolerance) {
            int count = mins.Count;
            if (count <= 1) return count;
            for (int i = 1; i < count; i++) {
                double min = mins[i], max = maxs[i];
                int j = i - 1;
                while (j >= 0 && mins[j] > min) {
                    mins[j + 1] = mins[j];
                    maxs[j + 1] = maxs[j];
                    j--;
                }
                mins[j + 1] = min;
                maxs[j + 1] = max;
            }
            int write = 0;
            for (int i = 1; i < count; i++) {
                if (mins[i] <= maxs[write] + tolerance) {
                    if (maxs[i] > maxs[write]) maxs[write] = maxs[i];
                } else {
                    write++;
                    mins[write] = mins[i];
                    maxs[write] = maxs[i];
                }
            }
            return write + 1;
        }
        void DrawKeyboardRange(DrawingContext drawingContext, TextView textView, VisualLine line, int startColumn, int endColumn, double ascent, double descent, double leadPad, double trailPad, int leadPadCol = -1, int trailPadCol = -1) {
            if (line.TextLines == null || line.TextLines.Count == 0) return;
            FontFamily bodyFamily = session.CellDefaults[0].Typeface.FontFamily;
            double defaultEm = session.Options.FontSize;
            double py = PixelSnapHelpers.GetPixelSize(textView).Height;
            double hOffset = textView.HorizontalOffset;
            double minLeft = 0.5 - hOffset;
            int first = 0;
            foreach (TextLine textLine in line.TextLines) {
                int lineStart = first, lineEnd = first + textLine.Length;
                first = lineEnd;
                int a = Math.Max(startColumn, lineStart), b = Math.Min(endColumn, lineEnd);
                if (b <= a) continue;
                IList<TextBounds> bounds = textLine.GetTextBounds(a, b - a);
                if (bounds == null || bounds.Count == 0) continue;
                bool leadHere = leadPadCol >= 0 ? leadPadCol >= lineStart && leadPadCol < lineEnd : a == startColumn;
                bool trailHere = trailPadCol >= 0 ? trailPadCol >= lineStart && trailPadCol < lineEnd : b == endColumn;
                double lineLead = leadHere ? leadPad : 0, lineTrail = trailHere ? trailPad : 0;
                double lineTop = line.GetTextLineVisualYPosition(textLine, VisualYPosition.LineTop) - textView.VerticalOffset;
                double lineBottom = line.GetTextLineVisualYPosition(textLine, VisualYPosition.LineBottom) - textView.VerticalOffset;
                double baseline = line.GetTextLineVisualYPosition(textLine, VisualYPosition.Baseline) - textView.VerticalOffset;
                double top, bottom;
                if (!ClampShadeBand(textView, bodyFamily, defaultEm, lineTop, lineBottom, baseline, ascent, descent, out top, out bottom)) continue;
                top = PixelSnapHelpers.Round(top, py);
                bottom = PixelSnapHelpers.Round(bottom, py);
                if (bottom <= top) continue;
                double boxTop = bottom - top > 2 ? top + 0.5 : top;
                double boxHeight = bottom - top > 2 ? (bottom - top) - 1.0 : (bottom - top);
                if (bounds.Count == 1) {
                    Rect rect = bounds[0].Rectangle;
                    double x1 = Math.Min(rect.Left, rect.Right) - hOffset;
                    double x2 = Math.Max(rect.Left, rect.Right) - hOffset;
                    if (x2 - x1 <= 0.01) continue;
                    double left = x1 - lineLead - .5, right = x2 + lineTrail + .5;
                    if (lineLead > 0 && lineTrail > 0 && right - left < boxHeight) {
                        double extra = (boxHeight - (right - left)) / 2;
                        left -= extra; right += extra;
                        if (left < minLeft) { right += minLeft - left; left = minLeft; }
                    }
                    if (left < minLeft) left = minLeft;
                    if (right <= left) continue;
                    drawingContext.DrawRoundedRectangle(session.Colors.InlineCode, rule, new Rect(left, boxTop, right - left, boxHeight), 3, 3);
                    continue;
                }
                var mins = new List<double>(bounds.Count);
                var maxs = new List<double>(bounds.Count);
                for (int r = 0; r < bounds.Count; r++) {
                    Rect rect = bounds[r].Rectangle;
                    double rx0 = Math.Min(rect.Left, rect.Right);
                    double rx1 = Math.Max(rect.Left, rect.Right);
                    if (rx1 - rx0 <= 0.01) continue;
                    mins.Add(rx0 - hOffset);
                    maxs.Add(rx1 - hOffset);
                }
                int merged = MergeHorizontalIntervals(mins, maxs, 0.5);
                for (int m = 0; m < merged; m++) {
                    double lPad = m == 0 ? lineLead : 0;
                    double rPad = m == merged - 1 ? lineTrail : 0;
                    double left = mins[m] - lPad - .5, right = maxs[m] + rPad + .5;
                    if (merged == 1 && lPad > 0 && rPad > 0 && right - left < boxHeight) {
                        double extra = (boxHeight - (right - left)) / 2;
                        left -= extra; right += extra;
                        if (left < minLeft) { right += minLeft - left; left = minLeft; }
                    }
                    if (left < minLeft) left = minLeft;
                    if (right <= left) continue;
                    drawingContext.DrawRoundedRectangle(session.Colors.InlineCode, rule, new Rect(left, boxTop, right - left, boxHeight), 3, 3);
                }
            }
        }
        struct ShadeRow {
            internal int LineIndex;
            internal double LineTop, LineBottom, Top, Bottom, MinX, MaxX;
            internal List<Rect> ExtraRects;
        }
        struct OpenCellShade {
            internal CellText Text;
            internal int NextIndex;
            internal byte Shade;
            internal Brush Brush;
            internal List<ShadeRow> Rows;
        }
        static void PrecomputeCellLineMetrics(TextView textView, VisualLine line, IList<TextLine> textLines,
            out int[] lineStarts, out int[] lineEnds, out double[] lineTops, out double[] lineBottoms, out double[] baselines) {
            int count = textLines.Count;
            lineStarts = new int[count];
            lineEnds = new int[count];
            lineTops = new double[count];
            lineBottoms = new double[count];
            baselines = new double[count];
            double pos = line.VisualTop;
            double vOffset = textView.VerticalOffset;
            int col = 0;
            for (int i = 0; i < count; i++) {
                TextLine tl = textLines[i];
                int len = tl.Length;
                lineStarts[i] = col;
                lineEnds[i] = col + len;
                col += len;
                lineTops[i] = pos - vOffset;
                lineBottoms[i] = pos + tl.Height - vOffset;
                baselines[i] = pos + tl.Baseline - vOffset;
                pos += tl.Height;
            }
        }
        const double ShadeMaxAscentEm = 0.97, ShadeMaxDescentEm = 0.25;
        static void GrowFontFamilyBand(FontFamily family, double em, ref double ascent, ref double descent) {
            if (family == null || em <= 0) return;
            double a = Math.Min(em * family.Baseline, em * ShadeMaxAscentEm);
            double d = Math.Min(em * (family.LineSpacing - family.Baseline), em * ShadeMaxDescentEm);
            if (a > ascent) ascent = a;
            if (d > descent) descent = d;
        }
        static void GrowShadeBand(FontFamily bodyFamily, Typeface face, double em, ref double ascent, ref double descent) {
            if (em <= 0) return;
            if (face != null) GrowFontFamilyBand(face.FontFamily, em, ref ascent, ref descent);
            if (bodyFamily != null) GrowFontFamilyBand(bodyFamily, em, ref ascent, ref descent);
        }
        static void GrowCellBand(FontFamily bodyFamily, TextRunProperties[] props, int index, ref double ascent, ref double descent) {
            if (props == null || index < 0 || index >= props.Length) return;
            TextRunProperties p = props[index];
            if (p != null) GrowShadeBand(bodyFamily, p.Typeface, p.FontRenderingEmSize, ref ascent, ref descent);
        }
        static bool ClampShadeBand(TextView textView, FontFamily bodyFamily, double defaultEm, double lineTop, double lineBottom, double baseline, double ascent, double descent, out double top, out double bottom) {
            double lineHeight = lineBottom - lineTop;
            if (lineHeight <= 0) { top = bottom = 0; return false; }
            if (ascent <= 0 && descent <= 0) {
                GrowFontFamilyBand(bodyFamily, defaultEm, ref ascent, ref descent);
                if (ascent <= 0 && descent <= 0) {
                    ascent = textView.DefaultBaseline;
                    descent = Math.Max(0, textView.DefaultLineHeight - textView.DefaultBaseline);
                }
            }
            double inset = Math.Min(1.0, lineHeight * 0.1);
            double minTop = lineTop + inset, maxBottom = lineBottom - inset;
            top = Math.Max(minTop, baseline - ascent);
            bottom = Math.Min(maxBottom, baseline + descent);
            if (bottom <= top) { top = minTop; bottom = maxBottom; }
            return bottom > top;
        }
        void DrawInlineShades(DrawingContext drawingContext, TextView textView, VisualLine line, LineInfo info, bool raw) {
            IList<TextLine> textLines = line.TextLines;
            if (textLines == null || textLines.Count == 0) return;
            bool hasStyle = false;
            List<StyledPart> styles = info.Styles;
            for (int i = 0; i < styles.Count; i++) {
                if ((styles[i].Style & (Style.Code | Style.Highlight)) != 0) { hasStyle = true; break; }
            }
            int boxStart, boxSpaceStart, boxEnd; Brush boxBrush;
            bool hasCloseBox = session.CloseSpaceBoxRange(line.FirstDocumentLine, out boxStart, out boxSpaceStart, out boxEnd, out boxBrush);
            int boxFrom = raw ? boxSpaceStart : boxStart;
            bool hasIme = false;
            if (!hasStyle && !hasCloseBox) {
                foreach (VisualLineElement elem in line.Elements) {
                    var ime = elem as ImeInlineElement;
                    if (ime != null && ime.ShadeBrush != null) { hasIme = true; break; }
                }
            }
            if (!hasStyle && !hasCloseBox && !hasIme) return;
            int[] shadePts = null;
            byte[] segShades = null;
            int segCount = 0;
            if (hasStyle || hasCloseBox) {
                List<int> shadeIdx = null, kbdIdx = null;
                int pointCap = hasCloseBox && boxEnd > boxFrom ? 2 : 0;
                for (int i = 0; i < styles.Count; i++) {
                    Style st = styles[i].Style;
                    if (styles[i].Length <= 0) continue;
                    if ((st & (Style.Code | Style.Highlight)) != 0) {
                        if (shadeIdx == null) shadeIdx = new List<int>();
                        shadeIdx.Add(i); pointCap += 2;
                    }
                    if (!raw && (st & Style.Keyboard) != 0) {
                        if (kbdIdx == null) kbdIdx = new List<int>();
                        kbdIdx.Add(i); pointCap += 2;
                    }
                }
                if (pointCap > 0) {
                    shadePts = new int[pointCap];
                    int pc = 0;
                    if (shadeIdx != null) {
                        for (int i = 0; i < shadeIdx.Count; i++) {
                            StyledPart part = styles[shadeIdx[i]];
                            shadePts[pc++] = part.Start;
                            shadePts[pc++] = part.Start + part.Length;
                        }
                    }
                    if (kbdIdx != null) {
                        for (int i = 0; i < kbdIdx.Count; i++) {
                            StyledPart part = styles[kbdIdx[i]];
                            shadePts[pc++] = part.Start;
                            shadePts[pc++] = part.Start + part.Length;
                        }
                    }
                    if (hasCloseBox && boxEnd > boxFrom) {
                        shadePts[pc++] = boxFrom;
                        shadePts[pc++] = boxEnd;
                    }
                    Array.Sort(shadePts, 0, pc);
                    int unique = 0;
                    for (int i = 0; i < pc; i++) {
                        if (unique == 0 || shadePts[i] != shadePts[unique - 1]) shadePts[unique++] = shadePts[i];
                    }
                    if (unique > 1) {
                        segCount = unique - 1;
                        segShades = new byte[segCount];
                        if (shadeIdx != null) {
                            for (int i = 0; i < shadeIdx.Count; i++) {
                                StyledPart part = styles[shadeIdx[i]];
                                byte val = (part.Style & Style.Highlight) != 0 ? (byte)2 : (byte)1;
                                int lo = Array.BinarySearch(shadePts, 0, unique, part.Start);
                                int hi = Array.BinarySearch(shadePts, 0, unique, part.Start + part.Length);
                                for (int j = lo; j < hi; j++) segShades[j] = val;
                            }
                        }
                        if (kbdIdx != null) {
                            for (int i = 0; i < kbdIdx.Count; i++) {
                                StyledPart part = styles[kbdIdx[i]];
                                int lo = Array.BinarySearch(shadePts, 0, unique, part.Start);
                                int hi = Array.BinarySearch(shadePts, 0, unique, part.Start + part.Length);
                                for (int j = lo; j < hi; j++) if (segShades[j] == 1) segShades[j] = 0;
                            }
                        }
                        if (hasCloseBox && boxEnd > boxFrom) {
                            int lo = Array.BinarySearch(shadePts, 0, unique, boxFrom);
                            int hi = Array.BinarySearch(shadePts, 0, unique, boxEnd);
                            for (int j = lo; j < hi; j++) segShades[j] = 3;
                        }
                    }
                }
            }
            int[] lineStarts = null, lineEnds = null;
            double[] lineTops = null, lineBottoms = null, baselines = null;
            FontFamily bodyFamily = session.CellDefaults[0].Typeface.FontFamily;
            Brush runBrush = null;
            int runStart = 0, runEnd = 0;
            double runAscent = 0, runDescent = 0;
            bool runPadStart = true;
            Action<bool> flush = delegate(bool abutNext) {
                if (runBrush == null || runEnd <= runStart) { runBrush = null; runStart = runEnd = 0; runAscent = runDescent = 0; runPadStart = true; return; }
                if (lineStarts == null) PrecomputeCellLineMetrics(textView, line, textLines, out lineStarts, out lineEnds, out lineTops, out lineBottoms, out baselines);
                var builder = new BackgroundGeometryBuilder();
                builder.AlignToWholePixels = true;
                builder.CornerRadius = 3;
                DrawCellShadeRange(textView, bodyFamily, session.Options.FontSize, textLines, lineStarts, lineEnds, lineTops, lineBottoms, baselines, runStart, runEnd, runAscent, runDescent, runPadStart, !abutNext, builder);
                Geometry geometry = builder.CreateGeometry();
                if (geometry != null) drawingContext.DrawGeometry(runBrush, null, geometry);
                runBrush = null; runStart = runEnd = 0; runAscent = runDescent = 0; runPadStart = true;
            };
            Action<Brush, int, int, Typeface, double> push = delegate(Brush brush, int col0, int col1, Typeface face, double em) {
                if (brush == null || col1 <= col0) { flush(false); return; }
                if (runBrush != null && (!Object.ReferenceEquals(runBrush, brush) || col0 != runEnd)) {
                    bool abut = col0 == runEnd;
                    flush(abut);
                    runPadStart = !abut;
                }
                if (runBrush == null) { runBrush = brush; runStart = col0; runAscent = runDescent = 0; }
                runEnd = col1;
                GrowShadeBand(bodyFamily, face, em, ref runAscent, ref runDescent);
            };
            int segCursor = 0;
            foreach (VisualLineElement element in line.Elements) {
                if (element.VisualLength <= 0) continue;
                var ime = element as ImeInlineElement;
                if (ime != null) {
                    if (ime.ShadeBrush != null) {
                        Typeface imeFace = ime.DrawnFace ?? (ime.TextRunProperties == null ? null : ime.TextRunProperties.Typeface);
                        double imeEm = ime.DrawnEm > 0 ? ime.DrawnEm : (ime.TextRunProperties == null ? 0 : ime.TextRunProperties.FontRenderingEmSize);
                        push(ime.ShadeBrush, ime.VisualColumn, ime.VisualColumn + ime.VisualLength, imeFace, imeEm);
                    } else flush(false);
                    continue;
                }
                if (element.DocumentLength <= 0) { flush(false); continue; }
                if (segCount == 0) { flush(false); continue; }
                TextRunProperties props = element.TextRunProperties;
                Typeface elemFace = props == null ? null : props.Typeface;
                double elemEm = props == null ? 0 : props.FontRenderingEmSize;
                if (element.DocumentLength != element.VisualLength) {
                    int rel = element.RelativeTextOffset;
                    if (segCursor > 0 && shadePts[segCursor] > rel) segCursor = 0;
                    while (segCursor < segCount && shadePts[segCursor + 1] <= rel) segCursor++;
                    byte s = segCursor < segCount && shadePts[segCursor] <= rel && rel < shadePts[segCursor + 1] ? segShades[segCursor] : (byte)0;
                    Brush elemBrush = s == 1 ? session.Colors.InlineCode : s == 2 ? session.Colors.Highlight : s == 3 ? boxBrush : null;
                    push(elemBrush, element.VisualColumn, element.VisualColumn + element.VisualLength, elemFace, elemEm);
                    continue;
                }
                int segStart = element.RelativeTextOffset, segEnd = segStart + element.DocumentLength;
                if (segEnd <= shadePts[0] || segStart >= shadePts[segCount]) { flush(false); continue; }
                if (segCursor > 0 && shadePts[segCursor] > segStart) segCursor = 0;
                int pos = segStart;
                while (pos < segEnd) {
                    while (segCursor < segCount && shadePts[segCursor + 1] <= pos) segCursor++;
                    if (segCursor >= segCount) { flush(false); break; }
                    int curStart = shadePts[segCursor], curEnd = shadePts[segCursor + 1];
                    if (pos < curStart) { flush(false); pos = Math.Min(segEnd, curStart); continue; }
                    int next = Math.Min(segEnd, curEnd);
                    byte s = segShades[segCursor];
                    Brush segBrush = s == 1 ? session.Colors.InlineCode : s == 2 ? session.Colors.Highlight : s == 3 ? boxBrush : null;
                    int col0 = element.VisualColumn + (pos - segStart);
                    int col1 = element.VisualColumn + (next - segStart);
                    push(segBrush, col0, col1, elemFace, elemEm);
                    pos = next;
                }
            }
            flush(false);
        }
        void DrawCellShades(DrawingContext drawingContext, TextView textView, VisualLine line) {
            IList<TextLine> textLines = line.TextLines;
            if (textLines == null || textLines.Count == 0) return;
            FontFamily bodyFamily = session.CellDefaults[0].Typeface.FontFamily;
            int[] lineStarts = null, lineEnds = null;
            double[] lineTops = null, lineBottoms = null, baselines = null;
            List<OpenCellShade> openRuns = null;
            foreach (VisualLineElement element in line.Elements) {
                TableRowElement rowElement = element as TableRowElement;
                if (rowElement == null) continue;
                IList<TableToken> tokens = rowElement.Tokens;
                for (int t = 0; t < tokens.Count; t++) {
                    TableToken token = tokens[t];
                    if (token.Text == null || token.Text.Shades == null || token.Length <= 0) continue;
                    byte[] shades = token.Text.Shades;
                    int textStart = token.TextStart;
                    if (textStart < 0 || textStart >= shades.Length) continue;
                    int count = Math.Min(token.Length, shades.Length - textStart);
                    int tokenEnd = textStart + count;
                    bool wrappedEnd = tokenEnd < token.Text.Text.Length && !token.Text.IsBreak(tokenEnd);
                    TextRunProperties[] props = token.Text.Properties;
                    int runStart = 0;
                    byte runShade = 0;
                    double runAscent = 0, runDescent = 0;
                    for (int k = 0; k <= count; k++) {
                        byte shade = k < count ? shades[textStart + k] : (byte)0;
                        if (k < count && shade == runShade) {
                            if (shade != 0) GrowCellBand(bodyFamily, props, textStart + k, ref runAscent, ref runDescent);
                            continue;
                        }
                        if (runShade != 0) {
                            Brush brush = runShade == 1 ? session.Colors.InlineCode : session.Colors.Highlight;
                            if (brush != null) {
                                int runAbsStart = textStart + runStart;
                                int runAbsEnd = textStart + k;
                                int paintEnd = runAbsEnd;
                                if (wrappedEnd && runAbsEnd == tokenEnd) {
                                    string cellString = token.Text.Text;
                                    while (paintEnd > runAbsStart && char.IsWhiteSpace(cellString[paintEnd - 1])) paintEnd--;
                                }
                                List<ShadeRow> rows = null;
                                if (runStart == 0 && openRuns != null) {
                                    for (int o = openRuns.Count - 1; o >= 0; o--) {
                                        OpenCellShade entry = openRuns[o];
                                        if (Object.ReferenceEquals(entry.Text, token.Text) && entry.NextIndex == textStart && entry.Shade == runShade) {
                                            rows = entry.Rows;
                                            openRuns.RemoveAt(o);
                                            break;
                                        }
                                    }
                                }
                                bool fromOpen = rows != null;
                                if (rows == null) rows = new List<ShadeRow>(2);
                                bool continues = wrappedEnd && runAbsEnd == tokenEnd && tokenEnd < shades.Length && shades[tokenEnd] == runShade;
                                bool abutPrev = runStart > 0 && shades[textStart + runStart - 1] != 0;
                                bool abutNext = k < count && shade != 0;
                                if (paintEnd > runAbsStart) {
                                    if (lineStarts == null) PrecomputeCellLineMetrics(textView, line, textLines, out lineStarts, out lineEnds, out lineTops, out lineBottoms, out baselines);
                                    CollectCellShadeRows(textView, bodyFamily, session.Options.FontSize, textLines, lineStarts, lineEnds, lineTops, lineBottoms, baselines,
                                        rowElement.VisualColumn + token.Start + runStart,
                                        rowElement.VisualColumn + token.Start + (paintEnd - textStart), runAscent, runDescent, !fromOpen && !abutPrev, !continues && !abutNext, rows);
                                }
                                if (continues) {
                                    if (openRuns == null) openRuns = new List<OpenCellShade>(4);
                                    openRuns.Add(new OpenCellShade { Text = token.Text, NextIndex = tokenEnd, Shade = runShade, Brush = brush, Rows = rows });
                                } else {
                                    var builder = new BackgroundGeometryBuilder();
                                    builder.AlignToWholePixels = true;
                                    builder.CornerRadius = 3;
                                    EmitConnectedShadeRows(textView, rows, builder);
                                    Geometry geometry = builder.CreateGeometry();
                                    if (geometry != null) drawingContext.DrawGeometry(brush, null, geometry);
                                }
                            }
                        }
                        runStart = k;
                        runShade = shade;
                        runAscent = 0; runDescent = 0;
                        if (shade != 0) GrowCellBand(bodyFamily, props, textStart + k, ref runAscent, ref runDescent);
                    }
                }
                if (openRuns != null && openRuns.Count > 0) {
                    for (int o = 0; o < openRuns.Count; o++) {
                        var builder = new BackgroundGeometryBuilder();
                        builder.AlignToWholePixels = true;
                        builder.CornerRadius = 3;
                        EmitConnectedShadeRows(textView, openRuns[o].Rows, builder);
                        Geometry geometry = builder.CreateGeometry();
                        if (geometry != null) drawingContext.DrawGeometry(openRuns[o].Brush, null, geometry);
                    }
                    openRuns.Clear();
                }
            }
        }
        static void DrawCellShadeRange(TextView textView, FontFamily bodyFamily, double defaultEm, IList<TextLine> textLines,
            int[] lineStarts, int[] lineEnds, double[] lineTops, double[] lineBottoms, double[] baselines,
            int startColumn, int endColumn, double ascent, double descent, bool padStart, bool padEnd, BackgroundGeometryBuilder builder) {
            var rows = new List<ShadeRow>(2);
            CollectCellShadeRows(textView, bodyFamily, defaultEm, textLines, lineStarts, lineEnds, lineTops, lineBottoms, baselines,
                startColumn, endColumn, ascent, descent, padStart, padEnd, rows);
            EmitConnectedShadeRows(textView, rows, builder);
        }
        static void CollectCellShadeRows(TextView textView, FontFamily bodyFamily, double defaultEm, IList<TextLine> textLines,
            int[] lineStarts, int[] lineEnds, double[] lineTops, double[] lineBottoms, double[] baselines,
            int startColumn, int endColumn, double ascent, double descent, bool padStart, bool padEnd, List<ShadeRow> rows) {
            int lineCount = textLines.Count;
            if (lineCount == 0 || endColumn <= startColumn) return;
            int lo = 0, hi = lineCount - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo + 1) / 2;
                if (lineStarts[mid] <= startColumn) lo = mid;
                else hi = mid - 1;
            }
            while (lo < lineCount && lineEnds[lo] <= startColumn) lo++;
            int firstLine = -1, lastLine = -1;
            for (int i = lo; i < lineCount && lineStarts[i] < endColumn; i++) {
                int a = Math.Max(startColumn, lineStarts[i]), b = Math.Min(endColumn, lineEnds[i]);
                if (b <= a) continue;
                if (firstLine < 0) firstLine = i;
                lastLine = i;
            }
            if (firstLine < 0) return;
            double hOffset = textView.HorizontalOffset;
            const double hPad = 1.0;
            for (int i = firstLine; i <= lastLine; i++) {
                int a = Math.Max(startColumn, lineStarts[i]), b = Math.Min(endColumn, lineEnds[i]);
                if (b <= a) continue;
                double top, bottom;
                if (!ClampShadeBand(textView, bodyFamily, defaultEm, lineTops[i], lineBottoms[i], baselines[i], ascent, descent, out top, out bottom)) continue;
                IList<TextBounds> bounds = textLines[i].GetTextBounds(a, b - a);
                if (bounds == null || bounds.Count == 0) continue;
                bool applyLeft = padStart && i == firstLine;
                bool applyRight = padEnd && i == lastLine;
                if (bounds.Count == 1) {
                    Rect rect = bounds[0].Rectangle;
                    double docMinX = Math.Min(rect.Left, rect.Right);
                    double docMaxX = Math.Max(rect.Left, rect.Right);
                    if (docMaxX - docMinX <= 0.01) continue;
                    if (applyLeft) docMinX = Math.Min(docMinX, Math.Max(0, docMinX - hPad));
                    if (applyRight) docMaxX += hPad;
                    rows.Add(new ShadeRow {
                        LineIndex = i, LineTop = lineTops[i], LineBottom = lineBottoms[i],
                        Top = top, Bottom = bottom, MinX = docMinX - hOffset, MaxX = docMaxX - hOffset, ExtraRects = null
                    });
                    continue;
                }
                int leftEdgeIdx = -1, rightEdgeIdx = -1;
                double minEdge = double.PositiveInfinity, maxEdge = double.NegativeInfinity;
                if (applyLeft || applyRight) {
                    for (int r = 0; r < bounds.Count; r++) {
                        Rect rect = bounds[r].Rectangle;
                        double x0 = Math.Min(rect.Left, rect.Right);
                        double x1 = Math.Max(rect.Left, rect.Right);
                        if (x1 - x0 <= 0.01) continue;
                        if (applyLeft && x0 < minEdge) { minEdge = x0; leftEdgeIdx = r; }
                        if (applyRight && x1 > maxEdge) { maxEdge = x1; rightEdgeIdx = r; }
                    }
                }
                var mins = new List<double>(bounds.Count);
                var maxs = new List<double>(bounds.Count);
                for (int r = 0; r < bounds.Count; r++) {
                    Rect rect = bounds[r].Rectangle;
                    double docMinX = Math.Min(rect.Left, rect.Right);
                    double docMaxX = Math.Max(rect.Left, rect.Right);
                    if (docMaxX - docMinX <= 0.01) continue;
                    if (r == leftEdgeIdx) docMinX = Math.Min(docMinX, Math.Max(0, docMinX - hPad));
                    if (r == rightEdgeIdx) docMaxX += hPad;
                    mins.Add(docMinX - hOffset);
                    maxs.Add(docMaxX - hOffset);
                }
                if (mins.Count == 0) continue;
                int merged = MergeHorizontalIntervals(mins, maxs, 0.5);
                List<Rect> extras = null;
                if (merged > 1) {
                    extras = new List<Rect>(merged);
                    for (int m = 0; m < merged; m++) extras.Add(new Rect(mins[m], top, maxs[m] - mins[m], bottom - top));
                }
                rows.Add(new ShadeRow {
                    LineIndex = i, LineTop = lineTops[i], LineBottom = lineBottoms[i],
                    Top = top, Bottom = bottom, MinX = mins[0], MaxX = maxs[0], ExtraRects = extras
                });
            }
        }
        static bool ShadeRowsConnect(ShadeRow upper, ShadeRow lower, double minOverlap) {
            if (lower.LineIndex != upper.LineIndex + 1) return false;
            if (Math.Abs(lower.LineTop - upper.LineBottom) > 0.5) return false;
            if (upper.ExtraRects != null || lower.ExtraRects != null) return false;
            return Math.Min(upper.MaxX, lower.MaxX) - Math.Max(upper.MinX, lower.MinX) >= minOverlap;
        }
        static void EmitConnectedShadeRows(TextView textView, List<ShadeRow> rows, BackgroundGeometryBuilder builder) {
            if (rows == null || rows.Count == 0) return;
            double minOverlap = builder.CornerRadius * 2;
            for (int k = 0; k < rows.Count; k++) {
                ShadeRow row = rows[k];
                if (row.ExtraRects != null) {
                    for (int r = 0; r < row.ExtraRects.Count; r++) builder.AddRectangle(textView, row.ExtraRects[r]);
                    continue;
                }
                double top = k > 0 && ShadeRowsConnect(rows[k - 1], row, minOverlap) ? row.LineTop : row.Top;
                double bottom = k + 1 < rows.Count && ShadeRowsConnect(row, rows[k + 1], minOverlap) ? row.LineBottom : row.Bottom;
                if (bottom > top) builder.AddRectangle(textView, new Rect(row.MinX, top, row.MaxX - row.MinX, bottom - top));
            }
            builder.CloseFigure();
        }
        void DrawScriptText(DrawingContext drawingContext, TextView textView, VisualLine line, LineInfo info) {
            bool any = false;
            foreach (StyledPart candidate in info.Styles)
                if ((candidate.Style & (Style.HtmlSup | Style.HtmlSub)) != 0) { any = true; break; }
            if (!any) return;
            var kind = new byte[info.Text.Length];
            foreach (StyledPart part in info.Styles) {
                byte value = (part.Style & Style.HtmlSup) != 0 ? (byte)1 : (part.Style & Style.HtmlSub) != 0 ? (byte)2 : (byte)0;
                if (value == 0) continue;
                int markFrom = Math.Max(0, part.Start), markTo = Math.Min(kind.Length, part.Start + part.Length);
                for (int m = markFrom; m < markTo; m++) kind[m] = value;
            }
            for (int scan = 0; scan < kind.Length; ) {
                if (kind[scan] == 0) { scan++; continue; }
                int from = scan, to = scan;
                while (to < kind.Length && kind[to] == kind[from]) to++;
                scan = to;
                bool sup = kind[from] == 1;
                foreach (VisualLineElement element in line.Elements) {
                    ScriptPiece piece = ClassifyScriptElement(element);
                    if (piece == ScriptPiece.Skip) continue;
                    int relative = element.RelativeTextOffset;
                    if (relative >= to || relative + element.DocumentLength <= from) continue;
                    if (piece == ScriptPiece.Glyph) {
                        if (relative < from || relative + element.DocumentLength > to) continue;
                        string glyph = null;
                        bool emoji = false;
                        foreach (Replacement replacement in info.Replacements) {
                            if (replacement.Kind != ReplacementKind.Glyph || replacement.Start != relative) continue;
                            glyph = replacement.Label;
                            emoji = replacement.Emoji;
                            break;
                        }
                        if (String.IsNullOrEmpty(glyph)) continue;
                        DrawScriptRange(drawingContext, textView, line, info, element, element.VisualColumn, element.VisualColumn + element.VisualLength, sup, glyph, emoji);
                        continue;
                    }
                    int a = Math.Max(from, relative), b = Math.Min(to, relative + element.DocumentLength);
                    if (b <= a) continue;
                    int startColumn = element.GetVisualColumn(a);
                    int endColumn = element.GetVisualColumn(b);
                    if (endColumn <= startColumn) continue;
                    DrawScriptRange(drawingContext, textView, line, info, element, startColumn, endColumn, sup, null, false);
                }
            }
        }
        void DrawScriptRange(DrawingContext drawingContext, TextView textView, VisualLine line, LineInfo info, VisualLineElement element, int startColumn, int endColumn, bool sup, string glyph, bool emoji) {
            if (line.TextLines == null || line.TextLines.Count == 0) return;
            TextRunProperties properties = element.TextRunProperties;
            Typeface face = properties.Typeface;
            double size = properties.FontRenderingEmSize;
            if (face == null || size <= 0) return;
            if (emoji) {
                string baseName = face.FontFamily.Source;
                face = new Typeface(new FontFamily(String.IsNullOrEmpty(baseName) ? "Segoe UI Emoji" : "Segoe UI Emoji, " + baseName), face.Style, face.Weight, face.Stretch);
            }
            Brush brush = ScriptBrush(info, element.RelativeTextOffset + (startColumn - element.VisualColumn));
            if (brush == null) return;
            double normal = size / .75;
            double lift = sup ? normal * ScriptShiftEm : -normal * SubScriptShiftEm;
            CultureInfo culture = properties.CultureInfo ?? CultureInfo.CurrentCulture;
            double dip = session.PixelsPerDip();
            int first = 0;
            foreach (TextLine textLine in line.TextLines) {
                int lineStart = first, lineEnd = first + textLine.Length;
                first = lineEnd;
                int a = Math.Max(startColumn, lineStart), b = Math.Min(endColumn, lineEnd);
                if (b <= a) continue;
                string shown = glyph;
                if (shown == null) {
                    int offset = element.RelativeTextOffset + (a - element.VisualColumn);
                    int count = b - a;
                    if (offset < 0 || count <= 0 || offset + count > info.Text.Length) continue;
                    shown = info.Text.Substring(offset, count);
                }
                double x = line.GetTextLineVisualXPosition(textLine, a) - textView.HorizontalOffset;
                double baseline = line.GetTextLineVisualYPosition(textLine, VisualYPosition.Baseline) - textView.VerticalOffset;
                var text = new FormattedText(shown, culture, FlowDirection.LeftToRight,
                    face, size, brush, null, TextFormattingMode.Display, dip);
                if (properties.TextDecorations != null && properties.TextDecorations.Count > 0) text.SetTextDecorations(properties.TextDecorations);
                drawingContext.DrawText(text, new Point(x, baseline - lift - text.Baseline));
            }
        }
        Brush ScriptBrush(LineInfo info, int pos) {
            Brush brush = info.Quote || info.HtmlQuote > 0 ? session.Colors.QuoteText : session.Colors.Foreground;
            List<StyledPart> parts = info.Styles;
            for (int i = 0; i < parts.Count; i++) {
                StyledPart part = parts[i];
                if (pos < part.Start || pos >= part.Start + part.Length) continue;
                if ((part.Style & Style.Link) != 0) brush = session.Colors.Link;
                if ((part.Style & Style.Muted) != 0) brush = session.Colors.Muted;
                if (part.Color != null) brush = part.Color;
            }
            return brush;
        }
    }
}

internal static class HeadingMark {
    internal const int BaseBar = 3, BaseTextGap = 7;
    internal const double SlantDegrees = 18;
    const double DefaultCapRatio = 0.72;
    static double cachePixels;
    static int cacheBar, cacheGap, cacheTextGap;
    static readonly Dictionary<long, Geometry> geometries = new Dictionary<long, Geometry>();
    static string capFamily;
    static double capRatio = DefaultCapRatio;

    internal static int MinGap(double pixelsPerDip) {
        return Math.Max(1, (int)Math.Round(pixelsPerDip, MidpointRounding.AwayFromZero));
    }
    internal static int SlantOffset(int heightPixels) {
        return Math.Max(0, (int)Math.Round(heightPixels * Math.Tan(SlantDegrees * Math.PI / 180), MidpointRounding.AwayFromZero));
    }
    internal static int MarkWidth(int level, double pixelsPerDip, int heightPixels) {
        Ensure(pixelsPerDip);
        level = Math.Max(1, Math.Min(6, level));
        return level * cacheBar + (level - 1) * cacheGap + SlantOffset(heightPixels);
    }
    internal static int ShiftPixels(int level, double pixelsPerDip, int heightPixels) {
        return MarkWidth(level, pixelsPerDip, heightPixels) + cacheTextGap;
    }
    internal static Geometry MarkGeometry(int level, double pixelsPerDip, int heightPixels, int slantHeight) {
        Ensure(pixelsPerDip);
        level = Math.Max(1, Math.Min(6, level));
        heightPixels = Math.Max(1, heightPixels);
        int offset = Math.Min(SlantOffset(heightPixels), SlantOffset(slantHeight));
        long key = level + 8L * heightPixels + 8L * 65536 * offset;
        Geometry found;
        if (geometries.TryGetValue(key, out found)) return found;
        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open()) {
            for (int i = 0; i < level; i++) {
                double x = i * (cacheBar + cacheGap);
                context.BeginFigure(new Point(x, heightPixels), true, true);
                context.LineTo(new Point(x + cacheBar, heightPixels), true, false);
                context.LineTo(new Point(x + cacheBar + offset, 0), true, false);
                context.LineTo(new Point(x + offset, 0), true, false);
            }
        }
        geometry.Freeze();
        if (geometries.Count > 96) geometries.Clear();
        geometries[key] = geometry;
        return geometry;
    }
    sealed class HashEntry { internal FormattedText Text; internal double Shift; }
    static readonly Dictionary<string, HashEntry> hashEntries = new Dictionary<string, HashEntry>();
    static HashEntry Hash(int level, string family, double emSize, double pixelsPerDip) {
        level = Math.Max(1, Math.Min(6, level));
        if (pixelsPerDip <= 0) pixelsPerDip = 1;
        string key = level + "|" + family + "|" + emSize.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|" + pixelsPerDip.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        HashEntry found;
        if (hashEntries.TryGetValue(key, out found)) return found;
        Typeface face = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        string run = new string('#', level);
        FormattedText text = new FormattedText(run, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, emSize, System.Windows.Media.Brushes.Black, pixelsPerDip);
        FormattedText spaced = new FormattedText(run + " ", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, emSize, System.Windows.Media.Brushes.Black, pixelsPerDip);
        HashEntry entry = new HashEntry();
        entry.Text = text;
        entry.Shift = Math.Ceiling(spaced.WidthIncludingTrailingWhitespace * pixelsPerDip) / pixelsPerDip;
        if (hashEntries.Count > 64) hashEntries.Clear();
        hashEntries[key] = entry;
        return entry;
    }
    internal static FormattedText HashText(int level, string family, double emSize, double pixelsPerDip) {
        return Hash(level, family, emSize, pixelsPerDip).Text;
    }
    internal static double HashShift(int level, string family, double emSize, double pixelsPerDip) {
        return Hash(level, family, emSize, pixelsPerDip).Shift;
    }
    static void Ensure(double pixelsPerDip) {
        if (pixelsPerDip <= 0) pixelsPerDip = 1;
        if (cachePixels == pixelsPerDip) return;
        cacheBar = Math.Max(1, (int)Math.Round(BaseBar * pixelsPerDip, MidpointRounding.AwayFromZero));
        cacheGap = MinGap(pixelsPerDip);
        cacheTextGap = Math.Max(1, (int)Math.Round(BaseTextGap * pixelsPerDip, MidpointRounding.AwayFromZero));
        geometries.Clear();
        cachePixels = pixelsPerDip;
    }
    internal static double CapRatio(string family) {
        if (String.Equals(family, capFamily, StringComparison.Ordinal)) return capRatio;
        double ratio = DefaultCapRatio;
        try {
            Typeface face = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            GlyphTypeface glyphs;
            if (face.TryGetGlyphTypeface(out glyphs) && glyphs.CapsHeight >= 0.55 && glyphs.CapsHeight <= 0.85) ratio = glyphs.CapsHeight;
        } catch (Exception) { ratio = DefaultCapRatio; }
        capFamily = family;
        capRatio = ratio;
        return ratio;
    }

    sealed class InkRange { internal bool Valid; internal double Above, Below; internal string Text; }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VisualLine, InkRange> inks = new System.Runtime.CompilerServices.ConditionalWeakTable<VisualLine, InkRange>();
    static readonly Dictionary<GlyphTypeface, double> hangulDepth = new Dictionary<GlyphTypeface, double>();
    // WPF does not expose an embedded IME run's glyphs as glyph runs of the containing text line.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DocumentLine, InkRange> lastInks = new System.Runtime.CompilerServices.ConditionalWeakTable<DocumentLine, InkRange>();
    internal static bool Ink(VisualLine line, string text, out double above, out double below) {
        InkRange range;
        if (!inks.TryGetValue(line, out range)) {
            range = Measure(line, text);
            DocumentLine owner = line.FirstDocumentLine;
            InkRange last;
            if (range.Valid) { range.Text = text; lastInks.Remove(owner); lastInks.Add(owner, range); }
            else if (lastInks.TryGetValue(owner, out last) && last.Valid && String.Equals(last.Text, text)) range = last;
            inks.Add(line, range);
        }
        above = range.Above;
        below = range.Below;
        return range.Valid;
    }
    static bool IsCjk(char c) {
        return c >= 'ᄀ' && c <= 'ᇿ' || c >= '⺀' && c <= '鿿' || c >= '가' && c <= '힯' || c >= '豈' && c <= '﫿' || c >= '＀' && c <= '￯';
    }
    static double HangulDepth(GlyphTypeface face) {
        double depth;
        if (hangulDepth.TryGetValue(face, out depth)) return depth;
        depth = Double.NaN;
        try {
            ushort index;
            double bottom;
            if (face.CharacterToGlyphMap.TryGetValue(0xAC00, out index) && face.DistancesFromHorizontalBaselineToBlackBoxBottom.TryGetValue(index, out bottom))
                depth = Math.Max(0, bottom);
        } catch (Exception) { depth = Double.NaN; }
        if (hangulDepth.Count > 24) hangulDepth.Clear();
        hangulDepth[face] = depth;
        return depth;
    }
    static readonly Dictionary<GlyphTypeface, double> hangulTop = new Dictionary<GlyphTypeface, double>();
    static double HangulTop(GlyphTypeface face) {
        double top;
        if (hangulTop.TryGetValue(face, out top)) return top;
        top = Double.NaN;
        try {
            ushort index;
            double advance, bearingTop, bearingBottom, low;
            if (face.CharacterToGlyphMap.TryGetValue(0xADF8, out index) && face.AdvanceHeights.TryGetValue(index, out advance) && face.TopSideBearings.TryGetValue(index, out bearingTop) && face.BottomSideBearings.TryGetValue(index, out bearingBottom) && face.DistancesFromHorizontalBaselineToBlackBoxBottom.TryGetValue(index, out low)) {
                double value = advance - bearingTop - bearingBottom - low;
                if (value > 0.3 && value < 1.5) top = value;
            }
        } catch (Exception) { top = Double.NaN; }
        if (hangulTop.Count > 24) hangulTop.Clear();
        hangulTop[face] = top;
        return top;
    }
    static double CapsTop(GlyphTypeface face) {
        try { double caps = face.CapsHeight; return caps >= 0.55 && caps <= 0.85 ? caps : Double.NaN; } catch (Exception) { return Double.NaN; }
    }
    static InkRange Measure(VisualLine line, string text) {
        InkRange range = new InkRange();
        try {
            if (line.TextLines == null || line.TextLines.Count == 0) return range;
            IEnumerable<IndexedGlyphRun> found = line.TextLines[0].GetIndexedGlyphRuns();
            TextLine composing;
            string composingText = Composing(line, out composing);
            List<IndexedGlyphRun> runs = found == null ? new List<IndexedGlyphRun>() : new List<IndexedGlyphRun>(found);
            if (runs.Count == 0 && composingText == null) return range;
            int count = Math.Min(runs.Count, 64);
            bool cjk = false, seen = false;
            double lineAllow = 0;
            for (int r = 0; r < count; r++) {
                GlyphRun run = runs[r].GlyphRun;
                if (run == null) continue;
                IList<char> chars = run.Characters;
                if (chars != null && chars.Count > 0) {
                    seen = true;
                    for (int i = 0; i < chars.Count && !cjk; i++) cjk = IsCjk(chars[i]);
                }
            }
            if (!seen && text != null) for (int i = 0; i < text.Length && i < 400 && !cjk; i++) cjk = IsCjk(text[i]);
            List<GlyphRun> composeRuns = null;
            if (!cjk && composingText != null) {
                bool composeCjk = false;
                for (int i = 0; i < composingText.Length && i < 400 && !composeCjk; i++) composeCjk = IsCjk(composingText[i]);
                if (composeCjk) { cjk = true; composeRuns = ComposingGlyphRuns(composing); }
            }
            if (cjk) {
                for (int r = 0; r < count; r++) {
                    GlyphRun run = runs[r].GlyphRun;
                    if (run == null || run.GlyphTypeface == null) continue;
                    double depth = HangulDepth(run.GlyphTypeface);
                    if (!Double.IsNaN(depth)) lineAllow = Math.Max(lineAllow, depth * run.FontRenderingEmSize);
                }
                if (composeRuns != null) foreach (GlyphRun composeRun in composeRuns) {
                    double composeDepth = HangulDepth(composeRun.GlyphTypeface);
                    if (!Double.IsNaN(composeDepth)) lineAllow = Math.Max(lineAllow, composeDepth * composeRun.FontRenderingEmSize);
                }
            }
            double above = 0, below = 0;
            int glyphs = 0;
            for (int r = 0; r < count && glyphs < 400; r++) {
                GlyphRun run = runs[r].GlyphRun;
                if (run == null || run.GlyphTypeface == null || run.GlyphIndices == null) continue;
                GlyphTypeface face = run.GlyphTypeface;
                double em = run.FontRenderingEmSize, allow = 0;
                if (cjk) {
                    double depth = HangulDepth(face);
                    allow = Double.IsNaN(depth) ? lineAllow : depth * em;
                }
                IDictionary<ushort, double> advances = face.AdvanceHeights, tops = face.TopSideBearings, bottoms = face.BottomSideBearings, lows = face.DistancesFromHorizontalBaselineToBlackBoxBottom;
                IList<ushort> indices = run.GlyphIndices;
                IList<char> runChars = run.Characters;
                bool perChar = cjk && runChars != null && runChars.Count == indices.Count;
                for (int g = 0; g < indices.Count && glyphs < 400; g++) {
                    ushort index = indices[g];
                    double advance, top, bottom, low;
                    if (!advances.TryGetValue(index, out advance) || !tops.TryGetValue(index, out top) || !bottoms.TryGetValue(index, out bottom) || !lows.TryGetValue(index, out low)) continue;
                    double box = advance - top - bottom;
                    if (box <= 0.02) continue;
                    double glyphTop = (box - low) * em;
                    if (glyphTop <= 0 || glyphTop > em * 2) continue;
                    char c = runChars != null && runChars.Count == indices.Count ? runChars[g] : '\0';
                    double body = c >= '가' && c <= '힣' ? HangulTop(face) : CapsTop(face);
                    if (!Double.IsNaN(body) && (c >= '가' && c <= '힣' || !IsCjk(c))) glyphTop = Math.Min(glyphTop, body * em);
                    above = Math.Max(above, glyphTop);
                    double reach = low * em;
                    if (!(perChar && IsCjk(runChars[g]))) reach = Math.Min(reach, allow);
                    below = Math.Max(below, reach);
                    glyphs++;
                }
            }
            if (composeRuns != null) foreach (GlyphRun composeRun in composeRuns) {
                double composeEm = composeRun.FontRenderingEmSize, composeTop = HangulTop(composeRun.GlyphTypeface), composeDepth = HangulDepth(composeRun.GlyphTypeface);
                if (!Double.IsNaN(composeTop)) { above = Math.Max(above, composeTop * composeEm); glyphs++; }
                if (!Double.IsNaN(composeDepth)) below = Math.Max(below, composeDepth * composeEm);
            }
            if (glyphs == 0 || above <= 0) return range;
            range.Above = above;
            range.Below = below;
            range.Valid = true;
        } catch (Exception) { range.Valid = false; }
        return range;
    }
    static string Composing(VisualLine line, out TextLine drawn) {
        drawn = null;
        IList<VisualLineElement> elements = line.Elements;
        if (elements == null) return null;
        for (int i = 0; i < elements.Count; i++) {
            ImeInlineElement ime = elements[i] as ImeInlineElement;
            if (ime == null) continue;
            if (line.TextLines != null && line.TextLines.Count > 0 && ime.VisualColumn >= line.TextLines[0].Length) return null;
            drawn = ime.DrawnLine;
            return drawn == null || String.IsNullOrEmpty(ime.Text) ? null : ime.Text;
        }
        return null;
    }
    static List<GlyphRun> ComposingGlyphRuns(TextLine drawn) {
        List<GlyphRun> found = new List<GlyphRun>();
        try {
            IEnumerable<IndexedGlyphRun> runs = drawn.GetIndexedGlyphRuns();
            if (runs == null) return found;
            foreach (IndexedGlyphRun indexed in runs) {
                GlyphRun run = indexed.GlyphRun;
                if (run == null || run.GlyphTypeface == null || run.Characters == null) continue;
                for (int i = 0; i < run.Characters.Count; i++) if (IsCjk(run.Characters[i])) { found.Add(run); break; }
                if (found.Count >= 8) break;
            }
        } catch (Exception) { }
        return found;
    }
}

internal static class AlertIcons {
    static readonly Geometry[] strokes = new Geometry[6];
    static readonly Geometry[] dots = new Geometry[6];
    internal static Geometry Stroke(AlertKind kind) { return Get(strokes, kind, false); }
    internal static Geometry Dots(AlertKind kind) { return Get(dots, kind, true); }
    static Geometry Get(Geometry[] cache, AlertKind kind, bool dot) {
        int index = (int)kind;
        if (index < 1 || index > 5) index = 1;
        Geometry geometry = cache[index];
        if (geometry != null) return geometry;
        string data = dot ? AlertArt.Dots((AlertKind)index) : AlertArt.Stroke((AlertKind)index);
        if (data.Length == 0) return null;
        geometry = Geometry.Parse(data);
        geometry.Freeze();
        cache[index] = geometry;
        return geometry;
    }
}
}
