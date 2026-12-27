using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps;
using System.Windows.Xps.Packaging;
using System.Xml;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MDNote {
// B6 release test: drive the app's own print-document builder in both print modes (Markdown and
// plain TXT), paginate it as the print path does, write the pages to XPS files (no printer is ever
// involved), and check page count, every source text run, content bounds, the light print theme
// while the app is in dark mode, long code lines and missing/present images. The first two pages of
// every document/mode are rendered to PNG for human review.
internal static class PrintProbe {
    const double PageWidth=793.7,PageHeight=1122.5,PageMargin=32.0;
    // The ideographic space a Japanese/Chinese IME types: content at the start of a TXT line, and
    // the character WPF's text layout may keep out of the glyph run a page draws (see the TXT
    // text check below).
    const char WideSpaceChar='　';
    static readonly char[] WideSpaceArray=new char[]{WideSpaceChar};
    static StringBuilder report;
    static bool all;
    static string outDir;
    sealed class DocCase { internal string Name; internal string Text; internal string[] MdSentinels; internal string[] TxtSentinels; internal int MinPages; internal bool Images; internal bool MissingImage; internal bool WideImage; }
    sealed class XpsContent {
        internal int Pages; internal int ImageBrushes;
        internal readonly StringBuilder Text=new StringBuilder();
    }
    // The paginator's own page visuals carry the in-memory GlyphRuns: their characters keep what
    // the XPS serializer rewrites to spaces for emoji fallback fonts, and their ink boxes are the
    // element bounds after the page transforms.
    sealed class PageScan {
        internal int Pages,GlyphRuns;
        internal readonly StringBuilder Text=new StringBuilder();
        internal double MaxRight=Double.MinValue,MinLeft=Double.MaxValue;internal int MaxRightPage;internal bool HasBounds;
        // The right edge of the image drawings alone, so a picture wider than the paper is named
        // as such instead of hiding among the text bounds.
        internal double ImageMaxRight=Double.MinValue,ImageMaxBottom=Double.MinValue;
        // Every glyph run of the pages, in page coordinates: a leading full-width space can be
        // laid out as an advance that its run does not carry as a character, so the TXT check
        // reads where each line starts as well as what it carries.
        internal readonly List<PageRun> Runs=new List<PageRun>();
    }
    // One glyph run of a page visual: the text it carries and where it starts, in the page's own
    // coordinates. A run may carry no text at all, and a laid-out leading space can be one.
    sealed class PageRun {
        internal int Page;internal double X,Y;internal string Text;internal double InkLeft=Double.MaxValue;
    }
    // The runs of one baseline, in the order the page holds them: where the line starts (any run,
    // a space-only run included), where its first character starts, and where its first painted
    // glyph starts.
    sealed class ScanLine {
        internal int Page;internal double Baseline;internal double MinX=Double.MaxValue,ContentX=Double.MaxValue,InkLeft=Double.MaxValue;
        internal readonly StringBuilder Text=new StringBuilder();
    }
    internal static int Run(string dir){
        outDir=Path.GetFullPath(dir);Directory.CreateDirectory(outDir);
        report=new StringBuilder("# print-probe\n");all=true;
        try{
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            RunAll();
        }catch(Exception ex){all=false;report.Append("EXCEPTION: ").Append(ex.ToString()).Append('\n');}
        report.Append('\n').Append("SUMMARY: ").Append(all?"PASS":"FAIL").Append('\n');
        string body=report.ToString();
        string stale=Path.Combine(outDir,all?"print-probe-FAIL.txt":"print-probe-PASS.txt");
        try{if(File.Exists(stale))File.Delete(stale);}catch(Exception){}
        try{File.WriteAllText(Path.Combine(outDir,"print-probe.txt"),body,new UTF8Encoding(false));}catch(Exception){}
        try{File.WriteAllText(Path.Combine(outDir,all?"print-probe-PASS.txt":"print-probe-FAIL.txt"),body,new UTF8Encoding(false));}catch(Exception){}
        return all?0:1;
    }
    static void Check(string area,string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(area).Append(' ').Append(name).Append(detail.Length>0?"  "+detail:"").Append('\n');}
    static void RunAll(){
        List<DocCase> cases=Cases();
        MainWindow window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        window.Show();LongLineBench.Idle();
        bool darkActive=ActivateDark(window);
        bool darkPaper=window.Background is SolidColorBrush&&Lum(window.Background)<0.45;
        Check("app","dark-active",darkActive&&darkPaper,"field="+darkActive+" windowBackground="+Describe(window.Background));
        string fixtures=Path.Combine(outDir,"fixtures");Directory.CreateDirectory(fixtures);
        WriteSampleImage(Path.Combine(fixtures,"sample-image.png"));
        WriteWideImage(Path.Combine(fixtures,"wide-image.png"));
        RunRenderingRuleChecks(fixtures);
        RunHtmlContainerChecks();
        RunSharedParserChecks();
        foreach(DocCase c in cases){
            File.WriteAllText(Path.Combine(fixtures,c.Name+".md"),c.Text,new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(fixtures,c.Name+".txt"),c.Text,new UTF8Encoding(false));
            RunOne(window,c,fixtures,false);
            RunOne(window,c,fixtures,true);
        }
        // The image bound has to come from the page, not from a fixed number: the same picture on
        // a narrow page must shrink to that page's printable column.
        RunNarrowPageImage(window,fixtures);
        RunPreviewChromeCheck(window);
        RunPrintPictureChecks(window);
        RunSnapshotCheck(window);
        RunPrintBusyStateCheck(window);
        window.Dispatcher.Invoke(new Action(delegate{RunPrintPreparationCheck(window);RunRemotePrintChecks(window,fixtures);}),DispatcherPriority.Background);
        // The probe window is left open: closing it would raise the unsaved-document prompt,
        // which would block the hidden desktop, and the process exit tears the window down.
    }
    static FlowDocument ParseSharedFixture(string text){return Markdown.Parse(text,14,"Segoe UI",Brushes.Black,false,null);}
    static void RunSharedParserChecks(){
        const string emojiRuns=":smile: \\:smile: `:smile:` &#58;smile:";
        foreach(bool rich in new[]{false,true}){
            bool previous=Markdown.RichCopy;
            try{
                Markdown.RichCopy=rich;
                Check("shared-parser","n29-07-emoji-text-runs-"+rich,
                    RunsText(FirstParagraph(ParseSharedFixture(emojiRuns)))=="\U0001F604 :smile: :smile: \U0001F604","");
            }finally{Markdown.RichCopy=previous;}
        }
        foreach(string literal in new[]{"** 굵게**","*기울임 *","~~ 취소~~","a__b__c"})
            Check("shared-parser","literal: "+literal,RunsText(FirstParagraph(ParseSharedFixture(literal)))==literal,"");
        foreach(bool rich in new[]{false,true}){
            bool previous=Markdown.RichCopy;
            try{
                Markdown.RichCopy=rich;
                var tocEmoji=ParseSharedFixture("[TOC]\n\n# \\:smile:\n# `:smile:`\n# :smile:");
                var tocFirst=tocEmoji.Blocks.FirstBlock as Paragraph;
                var tocSecond=tocFirst==null?null:tocFirst.NextBlock as Paragraph;
                var tocThird=tocSecond==null?null:tocSecond.NextBlock as Paragraph;
                Check("shared-parser","toc-emoji-literals-"+rich,RunsText(tocFirst)==":smile:"&&RunsText(tocSecond)==":smile:"&&RunsText(tocThird)=="\U0001F604","");
                var emoji=FirstParagraph(ParseSharedFixture("\\:smile: :smile: $x :smile: y$"));
                string emojiText=RunsText(emoji);
                Check("shared-parser","escaped-emoji-and-math-"+rich,emojiText.Contains(":smile:")&&emojiText.Contains("\U0001F604")&&!emojiText.Contains("\\:smile:")&&(!rich||emojiText.Contains("$x :smile: y$")),"");
                var punctuation=FirstParagraph(ParseSharedFixture("word*\\!*"));
                Check("shared-parser","escaped-punctuation-flanking-"+rich,RunsText(punctuation)=="word*!*"&&!(punctuation.Inlines.LastInline is Italic),"");
                string note="[^n]: "+new string('a',9000)+" **first**\n    "+new string('b',9000)+" **second**";
                var noteParagraph=FirstParagraph(ParseSharedFixture(note));
                string noteText=RunsText(noteParagraph);
                Check("shared-parser","long-footnote-inline-"+rich,noteText.Contains("first")&&noteText.Contains("second")&&!noteText.Contains("**"),"");
                string longRefTarget="https://example.com/"+new string('a',16300);
                string longRefLine=new string('x',100)+" **bold** [link][r]";
                var longRefParagraph=FirstParagraph(ParseSharedFixture(longRefLine+"\n\n[r]: "+longRefTarget));
                bool hasBold=false,hasLink=false;
                if(longRefParagraph!=null)foreach(Inline item in longRefParagraph.Inlines){
                    if(item is Bold)hasBold=true;
                    var longLink=item as Hyperlink;
                    if(longLink!=null&&Object.Equals(longLink.Tag,longRefTarget))hasLink=true;
                }
                string longRefText=RunsText(longRefParagraph);
                Check("shared-parser","long-reference-inline-"+rich,hasBold&&hasLink&&longRefText.EndsWith(" bold link",StringComparison.Ordinal)&&!longRefText.Contains("**"),"");
                string longRefNote="[^n]: "+new string('x',9000)+" **bold** [link][r]\n    "+new string('z',9000)+" **second**\n\n[r]: "+longRefTarget;
                string longRefNoteText=RunsText(FirstParagraph(ParseSharedFixture(longRefNote)));
                Check("shared-parser","long-reference-multiline-"+rich,longRefNoteText.Contains(" bold link\n")&&longRefNoteText.EndsWith(" second",StringComparison.Ordinal)&&!longRefNoteText.Contains("**"),"");
            }finally{Markdown.RichCopy=previous;}
        }
        var code=FirstParagraph(ParseSharedFixture("*`a*`"));
        Check("shared-parser","code-shields-emphasis",RunsText(code)=="*a*"&&code.Inlines.LastInline is Run&&Markdown.IsInlineCodeFont(code.Inlines.LastInline.FontFamily),"");
        var highlight=FirstParagraph(ParseSharedFixture("==`a==b`=="));
        var span=highlight==null?null:highlight.Inlines.FirstInline as Span;
        Check("shared-parser","code-shields-highlight",span!=null&&span.Background!=null&&RunsText(highlight)=="a==b"&&span.Inlines.FirstInline is Run&&Markdown.IsInlineCodeFont(span.Inlines.FirstInline.FontFamily),"");
        Check("shared-parser","pre-leading-blank",RunsText(FirstParagraph(ParseSharedFixture("<pre>\n\n**literal**\n</pre>")))=="\n**literal**","");
        Check("shared-parser","unclosed-pre-literal",RunsText(FirstParagraph(ParseSharedFixture("<pre>\n**literal**")))=="**literal**","");
        Check("shared-parser","table-followed-by-nbsp",RunsText(ParseSharedFixture("a | b\n--- | ---\n ").Blocks.LastBlock as Paragraph)==" ","");
        string fragment;
        Check("shared-parser","linked-document-without-base-folder",Markdown.LinkedDocumentPath("next.md#heading",@"C:\",out fragment)==null&&fragment=="#heading","");
        Check("shared-parser","linked-document-with-base-folder",Markdown.LinkedDocumentPath("next.md#heading",@"C:\docs\current.md",out fragment)==@"C:\docs\next.md"&&fragment=="#heading","");
        var n29Reference=ParseSharedFixture("> [source]: https://example.com/a");
        var n29Section=n29Reference.Blocks.FirstBlock as Section;
        Check("shared-parser","n29-02-quoted-reference",n29Section!=null&&RunsText(n29Section.Blocks.FirstBlock as Paragraph)=="[source]: https://example.com/a","");
        var n29Notes=ParseSharedFixture("> [^a]: quoted\n\n[^a]: first\n\n[^a]: second");
        string n29Text=new TextRange(n29Notes.ContentStart,n29Notes.ContentEnd).Text;
        Check("shared-parser","n29-02-quoted-and-duplicate-notes",n29Text.Contains("[^a]: quoted")&&n29Text.Contains("1. first")&&n29Text.Contains("[^a]: second"),n29Text);
        var n29Nested=ParseSharedFixture("<div>\n[^a]: first\n</div>\n\n[^a]: second");
        string n29NestedText=new TextRange(n29Nested.ContentStart,n29Nested.ContentEnd).Text;
        Check("shared-parser","n29-02-nested-note-owner",n29NestedText.Contains("1. first")&&n29NestedText.Contains("[^a]: second"),n29NestedText);
        var n29Segments=new List<MarkdownPlainText.SelectionSegment>{
            new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text="[^a]: first"},
            new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.CodeBlock,Text="code"},
            new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text="[^a]: second"}};
        var n29Rich=Markdown.ParseSegmentsForRichCopy(n29Segments,14,"Segoe UI",Brushes.Black,false,null);
        string n29RichText=new TextRange(n29Rich.ContentStart,n29Rich.ContentEnd).Text;
        Check("shared-parser","n29-02-segment-note-owner",n29RichText.Contains("1. first")&&n29RichText.Contains("[^a]: second"),n29RichText);
        const string n29CopySource="prefix\n\n[^a]: first\n```\ncode\n```\n[^a]: second";
        var n29CopyDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(n29CopySource);
        var n29Copy=Markdown.ParseSelectionForRichCopy(n29CopyDoc,0,n29CopyDoc.TextLength,true,14,"Segoe UI",Brushes.Black,false,null);
        string n29CopyText=new TextRange(n29Copy.ContentStart,n29Copy.ContentEnd).Text;
        Check("shared-parser","n29-02-selection-note-owner",n29CopyText.Contains("1. first")&&n29CopyText.Contains("[^a]: second"),n29CopyText);
        var n29Links=ParseSharedFixture("[id]: https://example.com/a\n\n[id]: https://example.com/b");
        var n29DuplicateLink=n29Links.Blocks.LastBlock as Paragraph;
        Check("shared-parser","n29-02-duplicate-link-definition",RunsText(n29DuplicateLink)=="id: https://example.com/b",RunsText(n29DuplicateLink));
        var lazyToc=ParseSharedFixture("# title\n\n> quote\n[TOC]");
        var lazyTocQuote=lazyToc.Blocks.LastBlock as Section;
        Check("shared-parser","toc-in-shared-lazy-quote",lazyTocQuote!=null&&lazyTocQuote.Blocks.Count==2&&RunsText(lazyTocQuote.Blocks.LastBlock as Paragraph)=="[TOC]","");
        int rustDepth=0;bool rustComplete;
        var rustTokens=Markdown.ScanCodeTokens("/* outer /* inner */ still */ let x = 1;","rust",null,true,ref rustDepth,out rustComplete);
        Check("shared-parser","r52-rust-nested-block-comment",
            rustComplete&&rustDepth==0&&rustTokens.Count>=2&&rustTokens[0].Kind==LiveCodeHighlight.TokenKind.Comment&&rustTokens[0].Length==29&&rustTokens[1].Kind==LiveCodeHighlight.TokenKind.Keyword,
            "depth="+rustDepth+" count="+rustTokens.Count+(rustTokens.Count>0?" len0="+rustTokens[0].Length:""));
        var r52Ol=ParseSharedFixture("<ol start=\"5\">\n<li>a</li>\n<li value=\"10\">b</li>\n<li>c</li>\n</ol>");
        string r52OlText=new TextRange(r52Ol.ContentStart,r52Ol.ContentEnd).Text;
        Check("shared-parser","r52-html-ol-start-and-li-value",
            r52OlText.Contains("5.  a")&&r52OlText.Contains("10.  b")&&r52OlText.Contains("11.  c"),r52OlText);
        var r52Rev=ParseSharedFixture("<ol reversed>\n<li>a</li>\n\n```\n<li>fake</li>\n```\n\n<li>b</li>\n</ol>");
        string r52RevText=new TextRange(r52Rev.ContentStart,r52Rev.ContentEnd).Text;
        Check("shared-parser","r52-html-ol-reversed-skips-fence",
            r52RevText.Contains("2.  a")&&r52RevText.Contains("1.  b")&&!r52RevText.Contains("3.  a"),r52RevText);
        var r53NestedUl=ParseSharedFixture("<ol>\n<li>first</li>\n<ul>\n<li>nested bullet</li>\n</ul>\n<li>second</li>\n</ol>");
        string r53NestedUlText=new TextRange(r53NestedUl.ContentStart,r53NestedUl.ContentEnd).Text;
        Check("shared-parser","r53-html-ol-preserves-nested-ul",
            r53NestedUlText.Contains("1.  first")&&r53NestedUlText.Contains("•  nested bullet")&&r53NestedUlText.Contains("2.  second")&&!r53NestedUlText.Contains("3.  "),r53NestedUlText);
        var w290NestedLi=ParseSharedFixture("<ul>\n<li>outer\n<ul>\n<li>inner\ncontinued</li>\n</ul>\n</li>\n</ul>");
        string w290NestedLiText=new TextRange(w290NestedLi.ContentStart,w290NestedLi.ContentEnd).Text;
        Check("shared-parser","w290-html-nested-li-depth-guard",
            w290NestedLiText.Contains("outer")&&w290NestedLiText.Contains("inner")&&w290NestedLiText.Contains("continued")&&!w290NestedLiText.Contains("</li>"),w290NestedLiText);
        var r53MdBullet=ParseSharedFixture("<ol>\n<li>first</li>\n\n- md bullet\n\n<li>second</li>\n</ol>");
        string r53MdBulletText=new TextRange(r53MdBullet.ContentStart,r53MdBullet.ContentEnd).Text;
        Check("shared-parser","r53-html-ol-ignores-markdown-bullet",
            r53MdBulletText.Contains("1.  first")&&r53MdBulletText.Contains("•\tmd bullet")&&!r53MdBulletText.Contains("2.  md bullet")&&r53MdBulletText.Contains("2.  second")&&!r53MdBulletText.Contains("3.  "),r53MdBulletText);
        var r53AlignOl=ParseSharedFixture("<ol align=\"center\">\n<li>centered one</li>\n<li>centered two</li>\n</ol>");
        string r53AlignOlText=new TextRange(r53AlignOl.ContentStart,r53AlignOl.ContentEnd).Text;
        Check("shared-parser","r53-html-aligned-ol-numbered",
            r53AlignOlText.Contains("1.  centered one")&&r53AlignOlText.Contains("2.  centered two"),r53AlignOlText);
        var r54MultilineLi=ParseSharedFixture("<ol>\n<li>\nfirst\n</li>\n<li>second</li>\n</ol>");
        string r54MultilineText=new TextRange(r54MultilineLi.ContentStart,r54MultilineLi.ContentEnd).Text;
        Check("shared-parser","r54-html-multiline-li-numbered",
            r54MultilineText.Contains("1.  first")&&r54MultilineText.Contains("2.  second")&&!r54MultilineText.Contains("1.  second"),r54MultilineText);
        var r54DivInOl=ParseSharedFixture("<ol>\n<div align=\"center\">\n<li>inside div</li>\n</div>\n<li>after div</li>\n</ol>");
        string r54DivInOlText=new TextRange(r54DivInOl.ContentStart,r54DivInOl.ContentEnd).Text;
        Check("shared-parser","r54-html-ol-numbers-inside-html-section",
            r54DivInOlText.Contains("1.  inside div")&&r54DivInOlText.Contains("2.  after div"),r54DivInOlText);
        var r54QuoteLi=ParseSharedFixture("<ol>\n> <li>quoted</li>\n\n<li>real</li>\n</ol>");
        string r54QuoteLiText=new TextRange(r54QuoteLi.ContentStart,r54QuoteLi.ContentEnd).Text;
        Check("shared-parser","r54-html-ol-ignores-markdown-quote-li",
            r54QuoteLiText.Contains("1.  real")&&!r54QuoteLiText.Contains("1.  quoted")&&!r54QuoteLiText.Contains("2.  real"),r54QuoteLiText);
        var r55HeadingAlign=ParseSharedFixture("<h2 align=\"center\">\nCentered Title\n</h2>");
        Paragraph r55AlignP=null;
        foreach(Block b in r55HeadingAlign.Blocks){var sec=b as Section;if(sec!=null)r55AlignP=sec.Blocks.FirstBlock as Paragraph;else if(b is Paragraph)r55AlignP=(Paragraph)b;if(r55AlignP!=null)break;}
        Check("shared-parser","r55-html-multiline-h2-align-center",
            r55AlignP!=null&&r55AlignP.TextAlignment==TextAlignment.Center&&new TextRange(r55AlignP.ContentStart,r55AlignP.ContentEnd).Text.Contains("Centered Title"),
            r55AlignP==null?"null":r55AlignP.TextAlignment.ToString());
        foreach(bool rich in new[]{false,true}){
            foreach(string headingSource in new[]{"<h2 align=\"center\">\nTitle **bold**\n</h2>","<h2>\nTitle **bold**\n</h2>"}){
                bool aligned=headingSource.Contains("align");
                var headingDoc=rich?Markdown.ParseSelectionForRichCopy(new ICSharpCode.AvalonEdit.Document.TextDocument(headingSource),0,headingSource.Length,true,14,"Segoe UI",Brushes.Black,false,null):ParseSharedFixture(headingSource);
                Paragraph headingP=null;
                foreach(Block b in headingDoc.Blocks){var sec=b as Section;if(sec!=null)headingP=sec.Blocks.FirstBlock as Paragraph;else if(b is Paragraph)headingP=(Paragraph)b;if(headingP!=null)break;}
                string written=MarkdownWriter.Write(headingDoc);
                Check("shared-parser","r56-html-multiline-heading-styled-"+(aligned?"aligned-":"plain-")+rich,
                    headingP!=null&&headingP.FontSize>14&&headingP.FontWeight==FontWeights.Bold&&(!aligned||headingP.TextAlignment==TextAlignment.Center)&&
                    new TextRange(headingP.ContentStart,headingP.ContentEnd).Text.Contains("Title bold")&&written==headingSource,
                    (headingP==null?"null":headingP.FontSize+" "+headingP.FontWeight+" "+headingP.TextAlignment)+" | "+written);
            }
        }
        var r55NestedAlign=ParseSharedFixture("<div align=\"right\">\n<h2 align=\"center\">\nInner Center\n</h2>\nOuter Right\n</div>");
        TextAlignment innerAlign=TextAlignment.Left,outerAlign=TextAlignment.Left;
        var alignWalk=new Stack<Block>();
        foreach(Block b in r55NestedAlign.Blocks)alignWalk.Push(b);
        while(alignWalk.Count>0){
            Block cur=alignWalk.Pop();
            var sec=cur as Section;if(sec!=null){foreach(Block child in sec.Blocks)alignWalk.Push(child);continue;}
            var para=cur as Paragraph;if(para==null)continue;
            string t=new TextRange(para.ContentStart,para.ContentEnd).Text;
            if(t.Contains("Inner Center"))innerAlign=para.TextAlignment;
            if(t.Contains("Outer Right"))outerAlign=para.TextAlignment;
        }
        Check("shared-parser","r55-html-nested-align-preserves-inner",
            innerAlign==TextAlignment.Center&&outerAlign==TextAlignment.Right,
            "inner="+innerAlign+" outer="+outerAlign);
        var r55UnclosedLastLi=ParseSharedFixture("<ol>\n<li>\nFirst item\n<li>\nSecond item\n</ol>");
        string r55UnclosedText=new TextRange(r55UnclosedLastLi.ContentStart,r55UnclosedLastLi.ContentEnd).Text;
        Check("shared-parser","r55-html-unclosed-final-multiline-li",
            r55UnclosedText.Contains("1.  First item")&&r55UnclosedText.Contains("2.  Second item"),r55UnclosedText);
        var r55LeadingLi=ParseSharedFixture("<ol reversed>\n<li>First\n<li>Second\n</ol>");
        string r55LeadingLiText=new TextRange(r55LeadingLi.ContentStart,r55LeadingLi.ContentEnd).Text;
        Check("shared-parser","r55-html-leading-unclosed-li-reversed",
            r55LeadingLiText.Contains("2.  First")&&r55LeadingLiText.Contains("1.  Second"),r55LeadingLiText);
        const string quoteBoundary="1. first\n   > item quote\n> outer quote\n1. second";
        var quoteSource=new ICSharpCode.AvalonEdit.Document.TextDocument(quoteBoundary);
        foreach(bool rich in new[]{false,true}){
            var doc=rich?Markdown.ParseSelectionForRichCopy(quoteSource,0,quoteBoundary.Length,true,14,"Segoe UI",Brushes.Black,false,null):ParseSharedFixture(quoteBoundary);
            var lists=TopLists(doc);
            var firstItem=lists.Count==2?lists[0].ListItems.FirstListItem:null;
            var itemQuote=firstItem==null?null:firstItem.Blocks.LastBlock as Section;
            var outerQuote=doc.Blocks.FirstBlock==null?null:doc.Blocks.FirstBlock.NextBlock as Section;
            Check("shared-parser","item-to-document-quote-restarts-list-"+rich,
                doc.Blocks.Count==3&&lists.Count==2&&lists[0].ListItems.Count==1&&lists[1].ListItems.Count==1&&
                lists[0].StartIndex==1&&lists[1].StartIndex==1&&itemQuote!=null&&outerQuote!=null&&
                FlowLines(itemQuote.Blocks)=="item quote"&&FlowLines(outerQuote.Blocks)=="outer quote",DescribeLists(lists));
        }
        var beyondMathLimit=ParseSharedFixture("$$"+new string(' ',63)+"\nx\n$$");
        Check("shared-parser","display-math-opener-limit",beyondMathLimit.Blocks.Count==3&&RunsText(beyondMathLimit.Blocks.FirstBlock.NextBlock as Paragraph)=="x","");
        const string invalidSource="$$\n\\mdnoteUnknownCommand{**x**}\n[key]: https://example.com\n$$";
        foreach(bool rich in new[]{false,true}){
            bool previous=Markdown.RichCopy;
            try{
                Markdown.RichCopy=rich;
                var invalid=ParseSharedFixture(invalidSource+"\n[key]");
                var math=invalid.Blocks.FirstBlock as Paragraph;
                string contents=ParagraphText(math).Replace("\r\n","\n");
                Check("shared-parser","invalid-math-and-reference-literal-"+rich,math!=null&&invalid.Blocks.Count==2&&contents==invalidSource&&RunsText(invalid.Blocks.LastBlock as Paragraph)=="[key]","");
                var nested=FirstParagraph(ParseSharedFixture("***nested***"));
                var outer=nested==null?null:nested.Inlines.FirstInline as Span;
                var inner=outer==null?null:outer.Inlines.FirstInline as Span;
                Check("shared-parser","nested-emphasis-"+rich,RunsText(nested)=="nested"&&
                    (outer is Bold&&inner is Italic||outer is Italic&&inner is Bold),"");
                var literalTokens=FirstParagraph(ParseSharedFixture("x [^missing] <span title='*literal*'> y"));
                Check("shared-parser","literal-tokens-"+rich,RunsText(literalTokens)=="x [^missing] <span title='*literal*'> y","");
                var tasks=TopLists(ParseSharedFixture("- [X] done\n- [ ] open"));
                Check("shared-parser","task-cases-"+rich,tasks.Count==1&&tasks[0].ListItems.Count==2&&
                    Object.Equals(tasks[0].ListItems.FirstListItem.Tag,"task:x")&&Object.Equals(tasks[0].ListItems.LastListItem.Tag,"task: "),"");
            }finally{Markdown.RichCopy=previous;}
        }
    }
    static void RunHtmlContainerChecks(){
        foreach(string tag in new[]{"details","div"}){
            string text="<"+tag+">\n```html\n</"+tag+">\n```\n</"+tag+">\n# after-container";
            FlowDocument doc=Markdown.Parse(text,14,"Segoe UI",Brushes.Black,false,null);
            var heading=doc.Blocks.LastBlock as Paragraph;
            string plain=new TextRange(doc.ContentStart,doc.ContentEnd).Text;
            Check("html",tag+" ignores fenced close",heading!=null&&Markdown.HeadingLevel(heading,14)==1&&plain.Contains("</"+tag+">"),plain.Trim());
        }
        bool oldRichCopy=Markdown.RichCopy;
        try{
            Markdown.RichCopy=true;
            FlowDocument doc=Markdown.Parse("<details>\n<pre>\na\nb\n</pre>\n</details>",14,"Segoe UI",Brushes.Black,false,null);
            var group=doc.Blocks.FirstBlock as Section;
            var code=group==null?null:group.Blocks.FirstBlock as Paragraph;
            Check("html","rich-copy pre has an explicit line break",code!=null&&code.Inlines.FirstInline!=null&&code.Inlines.FirstInline.NextInline is LineBreak,"");
        }finally{Markdown.RichCopy=oldRichCopy;}
    }
    // Neon r5 K8: Print() builds the preview and the printed pages from the text, mode and image base it took before the
    // dialogs, so the document built from a snapshot must not read the active tab (the last case loaded above).
    static void RunSnapshotCheck(MainWindow window){
        string label="print-snapshot";
        try{
            FlowDocument markdown=window.CreatePrintDocument(PageWidth,PageHeight,"# 스냅샷 PRTSNAP",false,"");
            string markdownText=new TextRange(markdown.ContentStart,markdown.ContentEnd).Text;
            Check(label,"markdown-snapshot",markdownText.Contains("PRTSNAP")&&!markdownText.Contains("#"),"text=["+markdownText.Replace("\n","\\n").Replace("\r","")+"]");
            FlowDocument plain=window.CreatePrintDocument(PageWidth,PageHeight,"# 스냅샷 PRTSNAP",true,"");
            string plainText=new TextRange(plain.ContentStart,plain.ContentEnd).Text;
            Check(label,"plain-snapshot",plainText.Contains("# 스냅샷 PRTSNAP"),"text=["+plainText.Replace("\n","\\n").Replace("\r","")+"]");
        }catch(Exception ex){Check(label,"build",false,ex.GetType().Name+": "+ex.Message);}
    }
    // Neon r8 #15 rebuttal verification: Print() calls EnsureFileOpenOverlay(), which sets documentOperationBusy=true
    // before any Background yield, so SaveAsync refuses to start during those yields.
    const BindingFlags PrintMembers=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static T ProbeField<T>(object target,string name){
        FieldInfo field=target.GetType().GetField(name,PrintMembers);
        if(field==null)throw new MissingFieldException(target.GetType().FullName,name);
        return (T)field.GetValue(target);
    }
    static void SetProbeField(object target,string name,object value){
        FieldInfo field=target.GetType().GetField(name,PrintMembers);
        if(field==null)throw new MissingFieldException(target.GetType().FullName,name);
        field.SetValue(target,value);
    }
    static object InvokeProbe(object target,string name,params object[] args){
        MethodInfo method=target.GetType().GetMethod(name,PrintMembers);
        if(method==null)throw new MissingMethodException(target.GetType().FullName,name);
        return method.Invoke(target,args);
    }
    static void RunPrintBusyStateCheck(MainWindow window){
        string label="print-busy-guard";
        var cts=new System.Threading.CancellationTokenSource();
        try{
            SetProbeField(window,"fileOpenCancellation",cts);
            InvokeProbe(window,"EnsureFileOpenOverlay");
            bool busySet=ProbeField<bool>(window,"documentOperationBusy");
            var saveTask=(System.Threading.Tasks.Task<bool>)InvokeProbe(window,"SaveTaskOnDispatcher",false);
            LongLineBench.Idle();
            bool saveRefused=saveTask.IsCompleted&&!saveTask.IsFaulted&&!saveTask.Result&&!String.IsNullOrEmpty(window.LastSaveFailure);
            Check(label,"blocks-save-during-overlay",busySet&&saveRefused,"busy="+busySet+" saveRefused="+saveRefused+" completed="+saveTask.IsCompleted);
        }catch(Exception ex){
            Check(label,"exception",false,ex.GetType().Name+": "+ex.Message);
        }finally{
            if(Object.ReferenceEquals(ProbeField<object>(window,"fileOpenCancellation"),cts))SetProbeField(window,"fileOpenCancellation",null);
            cts.Dispose();
            window.LastSaveFailure=null;
            SetProbeField(window,"documentOperationBusy",false);
            InvokeProbe(window,"LayoutMode");
            InvokeProbe(window,"UpdateTools");
            window.UpdateLayout();
            InvokeProbe(window,"HideFileOpenOverlay");
        }
    }
    static void RunPrintPreparationCheck(MainWindow window){
        const string label="print-preparation";
        var size=new Size(PageWidth,PageHeight);
        var selectedSize=new Size(500,800);
        var source=new StringBuilder();
        while(source.Length<64*1024)source.Append("# A print heading with enough text to fill the generated fixture\n");
        string markdown=source.ToString();
        var oldObserver=Markdown.DiagnosticStage;
        try{
            int previewCalls=0,selectCalls=0,printCalls=0;
            bool shownBeforeBuild=false,canceledMidBuild=false,buildComplete=false;
            Markdown.DiagnosticStage=delegate(string stage,int count){
                if(stage=="parse-complete")buildComplete=true;
                if(stage!="parse-lines")return;
                var overlay=ProbeField<Border>(window,"fileOpenOverlay");
                if(count==0)shownBeforeBuild=overlay!=null&&overlay.IsVisible&&overlay.IsArrangeValid;
                if(count!=500||overlay==null)return;
                var panel=overlay.Child as StackPanel;
                if(panel==null||panel.Children.Count==0)return;
                var cancel=panel.Children[panel.Children.Count-1] as Button;
                if(cancel==null)return;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                    if(!buildComplete)canceledMidBuild=true;
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
            };
            var canceled=(Task<bool>)InvokeProbe(window,"PrintSnapshot",markdown,false,"","Malgun Gothic",size,
                new Func<FlowDocument,bool>(delegate{previewCalls++;return true;}),new Func<Size?>(delegate{selectCalls++;return selectedSize;}),
                new Action<DocumentPaginator>(delegate{printCalls++;}));
            bool cancelResult=WaitForPrintPreparation(window,canceled);
            Check(label,"overlay-before-build",shownBeforeBuild,"real overlay arranged at first rendered block");
            Check(label,"cancel-mid-build-no-preview",canceledMidBuild&&!buildComplete&&!cancelResult&&previewCalls==0&&selectCalls==0&&printCalls==0,"preview="+previewCalls+" picker="+selectCalls+" print="+printCalls);
            Check(label,"cancel-releases-overlay",PrintOverlayHidden(window)&&!ProbeField<bool>(window,"documentOperationBusy")&&ProbeField<object>(window,"fileOpenCancellation")==null,"");

            int builds=0;
            Markdown.DiagnosticStage=delegate(string stage,int count){if(stage=="parse-complete")builds++;};
            FlowDocument previewDocument=null;
            DocumentPaginator printedPaginator=null;
            bool originalSize=false;
            var confirmed=(Task<bool>)InvokeProbe(window,"PrintSnapshot",markdown,false,"","Malgun Gothic",size,
                new Func<FlowDocument,bool>(delegate(FlowDocument document){previewDocument=document;originalSize=document.PageWidth==size.Width&&document.PageHeight==size.Height;return true;}),
                new Func<Size?>(delegate{return selectedSize;}),new Action<DocumentPaginator>(delegate(DocumentPaginator paginator){printedPaginator=paginator;}));
            bool confirmResult=WaitForPrintPreparation(window,confirmed);
            Check(label,"confirmed-reuses-prepared-document",confirmResult&&builds==1&&previewDocument!=null&&printedPaginator!=null&&
                Object.ReferenceEquals(printedPaginator.Source,previewDocument)&&originalSize&&printedPaginator.PageSize==selectedSize&&
                previewDocument.PageWidth==selectedSize.Width&&previewDocument.PageHeight==selectedSize.Height,"builds="+builds);

            bool smallOverlayHidden=false;
            var small=(Task<bool>)InvokeProbe(window,"PrintSnapshot",new string('x',64*1024-1),true,"","Malgun Gothic",size,
                new Func<FlowDocument,bool>(delegate{smallOverlayHidden=PrintOverlayHidden(window);return false;}),
                new Func<Size?>(delegate{throw new InvalidOperationException("Printer picker called after closing preview");}),new Action<DocumentPaginator>(delegate{}));
            Check(label,"below-threshold-synchronous",small.IsCompleted&&!small.GetAwaiter().GetResult()&&smallOverlayHidden,"");
        }catch(Exception ex){Check(label,"exception",false,ex.ToString());}
        finally{Markdown.DiagnosticStage=oldObserver;}
    }
    sealed class PrintImageServer : IDisposable {
        readonly System.Net.Sockets.TcpListener listener;
        readonly System.Threading.CancellationTokenSource stop=new System.Threading.CancellationTokenSource();
        readonly byte[] bytes;readonly bool stall;
        internal readonly string Url;
        internal PrintImageServer(byte[] bytes,bool stall){
            this.bytes=bytes;this.stall=stall;
            listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();
            int port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            Url="http://127.0.0.1:"+port.ToString(CultureInfo.InvariantCulture)+"/"+Guid.NewGuid().ToString("N")+".png";
            Task.Run((Func<Task>)Serve);
        }
        async Task Serve(){
            try{
                while(!stop.IsCancellationRequested){
                    var client=await listener.AcceptTcpClientAsync();
                    Task.Run((Func<Task>)(delegate{return Reply(client);}));
                }
            }catch(ObjectDisposedException){}catch(System.Net.Sockets.SocketException){}
        }
        async Task Reply(System.Net.Sockets.TcpClient client){
            try{
                using(client)using(var stream=client.GetStream()){
                    var one=new byte[1];int matched=0;
                    while(matched<4){int count=await stream.ReadAsync(one,0,1,stop.Token);if(count==0)return;byte expected=matched%2==0?(byte)13:(byte)10;matched=one[0]==expected?matched+1:(one[0]==13?1:0);}
                    await Task.Delay(stall?10000:300,stop.Token);
                    byte[] header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: "+bytes.Length.ToString(CultureInfo.InvariantCulture)+"\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header,0,header.Length,stop.Token);await stream.WriteAsync(bytes,0,bytes.Length,stop.Token);
                }
            }catch(Exception){}
        }
        public void Dispose(){stop.Cancel();listener.Stop();}
    }
    static void RunRemotePrintChecks(MainWindow window,string fixtures){
        const string label="print-remote-image";
        byte[] png=File.ReadAllBytes(Path.Combine(fixtures,"sample-image.png"));
        var size=new Size(PageWidth,PageHeight);
        try{
            using(var server=new PrintImageServer(png,false)){
                FlowDocument previewDoc=null;DocumentPaginator printed=null;
                string markdown="![remote]("+server.Url+")\n\n<img src=\""+server.Url+"\" width=\"160\">";
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot",markdown,false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate(FlowDocument doc){previewDoc=doc;return true;}),
                    new Func<Size?>(delegate{return size;}),new Action<DocumentPaginator>(delegate(DocumentPaginator p){printed=p;}));
                bool asynchronous=!task.IsCompleted;bool result=WaitForPrintPreparation(window,task);
                var html=previewDoc==null?null:previewDoc.Blocks.LastBlock as Paragraph;
                var container=html==null?null:html.Inlines.FirstInline as InlineUIContainer;
                var picture=container==null?null:container.Child as Image;
                var scan=printed==null?null:ScanPages(printed);
                Check(label,"waits-and-draws-in-preview-and-print",asynchronous&&result&&previewDoc!=null&&CountImages(previewDoc)==2&&printed!=null&&Object.ReferenceEquals(printed.Source,previewDoc)&&scan.ImageMaxRight>PageMargin,"");
                Check(label,"html-requested-width",picture!=null&&Math.Abs(picture.Width-160)<0.1&&picture.Height>0,"");
            }
            using(var server=new PrintImageServer(png,false)){
                Image picture=null;double printedWidth=0,printedHeight=0;
                string html="<img src=\""+server.Url+"\" width=\"600\" height=\"300\">";
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot",html,false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate(FlowDocument doc){
                        var paragraph=FirstParagraph(doc);
                        var container=paragraph==null?null:paragraph.Inlines.FirstInline as InlineUIContainer;
                        picture=container==null?null:container.Child as Image;
                        return picture!=null;
                    }),new Func<Size?>(delegate{return new Size(300,800);}),
                    new Action<DocumentPaginator>(delegate(DocumentPaginator paginator){printedWidth=picture.Width;printedHeight=picture.Height;}));
                bool result=WaitForPrintPreparation(window,task);
                Check("s17-03","remote-size-follows-narrow-paper",result&&picture!=null&&Math.Abs(printedWidth-236)<0.1&&Math.Abs(printedHeight-118)<0.1,
                    "size="+F(printedWidth)+"x"+F(printedHeight));
            }
            using(var server=new PrintImageServer(png,true)){
                InvokeProbe(window,"ResetCloseDeferral");
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot","![slow]("+server.Url+")",false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate{return false;}),new Func<Size?>(delegate{return null;}),new Action<DocumentPaginator>(delegate{}));
                var owner=ProbeField<System.Threading.CancellationTokenSource>(window,"fileOpenCancellation");
                bool deferred=(bool)InvokeProbe(window,"PrepareCloseDeferral");
                bool cancelled=owner!=null&&owner.IsCancellationRequested;
                bool result=WaitForPrintPreparation(window,task);
                bool ready=!(bool)InvokeProbe(window,"PrepareCloseDeferral");
                InvokeProbe(window,"ResetCloseDeferral");
                Check("r22-01","close-waits-for-print-cancellation",deferred&&cancelled&&!result&&ready&&ProbeField<object>(window,"fileOpenCancellation")==null,
                    "deferred="+deferred+" cancelled="+cancelled+" ready="+ready);
            }
            using(var server=new PrintImageServer(png,true)){
                int previews=0;
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot","![slow]("+server.Url+")",false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate{previews++;return false;}),new Func<Size?>(delegate{return null;}),new Action<DocumentPaginator>(delegate{}));
                var owner=ProbeField<System.Threading.CancellationTokenSource>(window,"fileOpenCancellation");
                string next=Path.Combine(fixtures,"doc-korean.md");
                InvokeProbe(window,"QueueFileOpen",next);
                bool held=owner!=null&&Object.ReferenceEquals(owner,ProbeField<object>(window,"fileOpenCancellation"))&&!ProbeField<bool>(window,"fileOpenRunning");
                if(owner!=null)owner.Cancel();
                bool result=WaitForPrintPreparation(window,task);
                var watch=System.Diagnostics.Stopwatch.StartNew();
                while(watch.ElapsedMilliseconds<5000&&(ProbeField<bool>(window,"fileOpenRunning")||
                    !String.Equals(ProbeField<string>(window,"path"),next,StringComparison.OrdinalIgnoreCase)))LongLineBench.Idle();
                Check("r22-02","open-waits-for-print-owner",held&&!result&&previews==0&&
                    String.Equals(ProbeField<string>(window,"path"),next,StringComparison.OrdinalIgnoreCase),"held="+held+" previews="+previews);
            }
            using(var server=new PrintImageServer(Encoding.ASCII.GetBytes("not an image"),false)){
                FlowDocument previewDoc=null;
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot","![broken]("+server.Url+")",false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate(FlowDocument doc){previewDoc=doc;return false;}),
                    new Func<Size?>(delegate{return null;}),new Action<DocumentPaginator>(delegate{}));
                WaitForPrintPreparation(window,task);
                Check(label,"invalid-image-fallback",previewDoc!=null&&CountImages(previewDoc)==0&&new TextRange(previewDoc.ContentStart,previewDoc.ContentEnd).Text.Contains("broken]"),"");
            }
            using(var server=new PrintImageServer(png,true)){
                FlowDocument previewDoc=null;var timer=System.Diagnostics.Stopwatch.StartNew();
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot","![slow]("+server.Url+")",false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate(FlowDocument doc){previewDoc=doc;return false;}),
                    new Func<Size?>(delegate{return null;}),new Action<DocumentPaginator>(delegate{}));
                WaitForPrintPreparation(window,task);timer.Stop();
                Check(label,"timeout-fallback",previewDoc!=null&&CountImages(previewDoc)==0&&new TextRange(previewDoc.ContentStart,previewDoc.ContentEnd).Text.Contains("slow]")&&timer.ElapsedMilliseconds<12000,"milliseconds="+timer.ElapsedMilliseconds);
            }
            using(var server=new PrintImageServer(png,true)){
                int previews=0;
                var task=(Task<bool>)InvokeProbe(window,"PrintSnapshot","![cancel]("+server.Url+")",false,"","Malgun Gothic",size,
                    new Func<FlowDocument,bool>(delegate{previews++;return false;}),
                    new Func<Size?>(delegate{return null;}),new Action<DocumentPaginator>(delegate{}));
                bool overlay=!task.IsCompleted&&!PrintOverlayHidden(window);
                var cancel=ProbeField<System.Threading.CancellationTokenSource>(window,"fileOpenCancellation");
                if(cancel!=null)cancel.Cancel();
                bool result=WaitForPrintPreparation(window,task);
                Check(label,"cancel-wait-no-preview",overlay&&!result&&previews==0&&PrintOverlayHidden(window)&&!ProbeField<bool>(window,"documentOperationBusy"),"");
            }
        }catch(Exception ex){Check(label,"exception",false,ex.ToString());}
    }
    static bool PrintOverlayHidden(MainWindow window){
        var overlay=ProbeField<Border>(window,"fileOpenOverlay");
        return overlay==null||overlay.Visibility!=Visibility.Visible;
    }
    static bool WaitForPrintPreparation(MainWindow window,Task<bool> task){
        if(!task.IsCompleted){
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background,window.Dispatcher){Interval=TimeSpan.FromSeconds(15)};
            timer.Tick+=delegate{frame.Continue=false;};
            task.ContinueWith(delegate{window.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate{frame.Continue=false;}));},TaskScheduler.Default);
            timer.Start();
            try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        }
        if(!task.IsCompleted)throw new TimeoutException("Print preparation did not finish");
        return task.GetAwaiter().GetResult();
    }
    static void RunNarrowPageImage(MainWindow window,string fixtures){
        const double narrowWidth=500.0,narrowHeight=800.0;
        string label="doc-wide-image-narrow";
        FlowDocument document;
        try{
            window.LoadFile(Path.Combine(fixtures,"doc-wide-image.md"));LongLineBench.Idle();
            document=window.CreatePrintDocument(narrowWidth,narrowHeight);
        }catch(Exception ex){Check(label,"build",false,ex.GetType().Name+": "+ex.Message);return;}
        PageScan scan;
        try{
            DocumentPaginator paginator=((IDocumentPaginatorSource)document).DocumentPaginator;
            paginator.ComputePageCount();scan=ScanPages(paginator);
        }catch(Exception ex){Check(label,"paginate",false,ex.GetType().Name+": "+ex.Message);return;}
        double contentRight=narrowWidth-PageMargin;
        int imageElements=CountImages(document);
        // The lower bound proves the picture was drawn: a missing image leaves ImageMaxRight at
        // its initial value and must not pass this check by accident. The element count tells the
        // two failures apart: 0 means the document holds no Image element (the parser or the
        // file), 1 with no bound means the page walk found no laid-out picture.
        Check(label,"image-fits-narrow-page",scan.ImageMaxRight>PageMargin&&scan.ImageMaxRight<=contentRight+3.0,"imageRight="+F(scan.ImageMaxRight)+" contentRight="+F(contentRight));
        Check(label,"image-element",imageElements>0,"imageElements="+imageElements);
    }
    static void RunPreviewChromeCheck(MainWindow window){
        var viewer=new FlowDocumentPageViewer();
        var preview=(Window)InvokeProbe(window,"CreatePrintPreview",viewer);
        try{
            var footer=(StackPanel)((DockPanel)preview.Content).Children[0];
            object appButtonStyle=window.FindResource(typeof(Button));
            object appTextBoxStyle=window.FindResource(typeof(TextBox));
            Check("preview-chrome","stock-viewer-separate-from-app-footer",
                !Object.ReferenceEquals(viewer.TryFindResource(typeof(Button)),appButtonStyle)&&
                !Object.ReferenceEquals(viewer.TryFindResource(typeof(TextBox)),appTextBoxStyle)&&
                Object.ReferenceEquals(footer.TryFindResource(typeof(Button)),appButtonStyle),"");
            Check("preview-chrome","stock-system-ink-and-surface",
                Describe(viewer.Foreground)==Describe(SystemColors.ControlTextBrush)&&Describe(viewer.Background)==Describe(SystemColors.ControlBrush),
                "foreground="+Describe(viewer.Foreground)+" background="+Describe(viewer.Background));
        }finally{preview.Close();}
    }
    static void RunPrintPictureChecks(MainWindow window){
        CheckRepeatedInlineResize();
        var formula=new StringBuilder("x_g");
        for(int i=0;i<80;i++)formula.Append("+x_g");
        var diagram=new StringBuilder("```mermaid\nflowchart LR\n");
        for(int i=0;i<10;i++){
            if(i>0)diagram.Append(" --> ");
            diagram.Append('N').Append(i).Append("[Wide node ").Append(i).Append(']');
        }
        diagram.Append("\n```");
        CheckPrintPicture(window,"display-math","$$\n"+formula+"\n$$",false);
        CheckPrintPicture(window,"inline-math","$"+formula+"$",true);
        CheckPrintPicture(window,"mermaid",diagram.ToString(),false);
        var tower=new StringBuilder("```mermaid\nflowchart TD\n");
        for(int i=0;i<40;i++)tower.Append("N").Append(i).Append(" --> N").Append(i+1).Append('\n');
        tower.Append("```");
        CheckTallPicture(window,"mermaid-tall",tower.ToString());
        CheckTableEmoji(window);
    }
    static void CheckRepeatedInlineResize(){
        var picture=new Image{Width=800,Height=400,Margin=new Thickness(0,0,0,-24)};
        var document=new FlowDocument(new Paragraph(new InlineUIContainer(picture))){PagePadding=new Thickness(20),PageWidth=1000,PageHeight=800};
        InlineCodeBackground.RestorePrintBackground(document);
        foreach(var size in new[]{
            new[]{240.0,600,200,100,-6},
            new[]{640.0,800,600,300,-18},
            new[]{640.0,240,400,200,-12},
            new[]{240.0,800,200,100,-6},
            new[]{1040.0,800,800,400,-24}
        }){
            document.PageWidth=size[0];document.PageHeight=size[1];
            Check("inline-math","resize-"+F(size[0])+"x"+F(size[1]),
                picture.Width==size[2]&&picture.Height==size[3]&&picture.Margin.Bottom==size[4],
                "size="+F(picture.Width)+"x"+F(picture.Height)+" descent="+F(picture.Margin.Bottom));
        }
    }
    static void CheckTallPicture(MainWindow window,string label,string markdown){
        var document=window.CreatePrintDocument(PageWidth,PageHeight,"above\n\n"+markdown+"\n\nbelow",false,"");
        Image picture=null;
        foreach(Block block in document.Blocks){var container=block as BlockUIContainer;if(container!=null&&picture==null)picture=container.Child as Image;}
        Check(label,"tall-vector-fixture",picture!=null&&picture.Source is DrawingImage&&picture.Source.Height>PageHeight,picture==null?"no Image":F(picture.Source.Width)+"x"+F(picture.Source.Height));
        if(picture==null)return;
        var resize=typeof(MainWindow).GetMethod("SetPrintPageSize",BindingFlags.Static|BindingFlags.NonPublic);
        foreach(double pageHeight in new[]{PageHeight,600.0}){
            resize.Invoke(null,new object[]{document,PageWidth,pageHeight});
            var paginator=((IDocumentPaginatorSource)document).DocumentPaginator;
            var scan=ScanPages(paginator);
            Check(label,"whole-picture-on-page-"+F(pageHeight),scan.ImageMaxBottom>PageMargin&&scan.ImageMaxBottom<=pageHeight-PageMargin+1&&scan.Text.ToString().Contains("below"),
                "bottom="+F(scan.ImageMaxBottom)+" limit="+F(pageHeight-PageMargin)+" size="+F(picture.Width)+"x"+F(picture.Height)+" pages="+scan.Pages);
        }
    }
    static void CheckTableEmoji(MainWindow window){
        const string table="<table>\n<caption>cap :smile:</caption>\n<tr><td>a :smile: b</td><td><code>:smile:</code></td></tr>\n</table>";
        string smile=MarkdownPlainText.EmojiText(":smile:");
        foreach(bool rich in new[]{false,true}){
            bool previous=Markdown.RichCopy;
            try{
                Markdown.RichCopy=rich;
                string text;
                try{var document=ParseSharedFixture(table);text=new TextRange(document.ContentStart,document.ContentEnd).Text;}
                catch(InvalidOperationException error){text=error.Message;}
                Check("html-table-emoji","rich="+rich,smile!=":smile:"&&text.Contains("cap "+smile)&&text.Contains("a "+smile+" b")&&text.Contains(":smile:"),text.Replace("\r"," ").Replace("\n"," "));
            }finally{Markdown.RichCopy=previous;}
        }
    }
    static void CheckPrintPicture(MainWindow window,string label,string markdown,bool inline){
        const double narrowWidth=360;
        const double column=narrowWidth-2*PageMargin;
        var document=window.CreatePrintDocument(PageWidth,PageHeight,markdown,false,"");
        Image picture=null;
        if(inline){
            Paragraph paragraph=FirstParagraph(document);
            if(paragraph!=null)foreach(Inline item in paragraph.Inlines){
                var container=item as InlineUIContainer;
                if(container!=null)picture=container.Child as Image;
                if(picture!=null)break;
            }
        }else{
            var container=document.Blocks.FirstBlock as BlockUIContainer;
            if(container!=null)picture=container.Child as Image;
        }
        bool wide=picture!=null&&picture.Width>column&&picture.Height>0;
        Check(label,"wide-vector-fixture",wide&&picture.Source is DrawingImage,picture==null?"no Image":F(picture.Width)+"x"+F(picture.Height));
        if(!wide)return;
        double width=picture.Width,height=picture.Height,descent=picture.Margin.Bottom;
        var resize=typeof(MainWindow).GetMethod("SetPrintPageSize",BindingFlags.Static|BindingFlags.NonPublic);
        var paginator=(DocumentPaginator)resize.Invoke(null,new object[]{document,narrowWidth,PageHeight});
        var scan=ScanPages(paginator);
        double factor=column/width;
        Check(label,"scales-to-new-print-column",Math.Abs(picture.Width-column)<0.1&&Math.Abs(picture.Height-height*factor)<0.1&&picture.Stretch==Stretch.Uniform,
            "size="+F(picture.Width)+"x"+F(picture.Height)+" expected="+F(column)+"x"+F(height*factor));
        Check(label,"picture-drawn-within-page",scan.ImageMaxRight>PageMargin&&scan.ImageMaxRight<=narrowWidth-PageMargin+3.0,"imageRight="+F(scan.ImageMaxRight));
        if(inline)Check(label,"inline-descent-scales",descent<0&&Math.Abs(picture.Margin.Bottom-descent*factor)<0.1,"margin="+F(picture.Margin.Bottom));
        resize.Invoke(null,new object[]{document,PageWidth,PageHeight});
        Check(label,"restores-wide-preview-size",Math.Abs(picture.Width-width)<0.1&&Math.Abs(picture.Height-height)<0.1,"size="+F(picture.Width)+"x"+F(picture.Height));
    }
    static void RunOne(MainWindow window,DocCase c,string fixtures,bool plain){
        string mode=plain?"txt":"md",label=c.Name+"-"+mode;
        string fixture=Path.Combine(fixtures,c.Name+(plain?".txt":".md"));
        report.Append("\n== ").Append(label).Append("  fixture=").Append(Path.GetFileName(fixture)).Append('\n');
        FlowDocument document;
        try{
            window.LoadFile(fixture);LongLineBench.Idle();
            document=window.CreatePrintDocument(PageWidth,PageHeight);
            Check(label,"build",true,"background="+Describe(document.Background)+" foreground="+Describe(document.Foreground));
        }catch(Exception ex){Check(label,"build",false,ex.GetType().Name+": "+ex.Message);return;}
        Check(label,"page-size",Math.Abs(document.PageWidth-PageWidth)<0.1&&Math.Abs(document.PageHeight-PageHeight)<0.1,"width="+F(document.PageWidth)+" height="+F(document.PageHeight));
        CheckLight(label,document);
        DocumentPaginator paginator;
        int pages;
        try{
            paginator=((IDocumentPaginatorSource)document).DocumentPaginator;paginator.ComputePageCount();pages=paginator.PageCount;
        }catch(Exception ex){Check(label,"paginate",false,ex.GetType().Name+": "+ex.Message);return;}
        Check(label,"pages",pages>0,"count="+pages);
        Check(label,"pages-reasonable",pages>=c.MinPages&&pages<=40,"count="+pages+" min="+c.MinPages+" max=40");
        string xps=Path.Combine(outDir,label+".xps");
        bool wrote=false;
        try{WriteXps(paginator,xps);wrote=File.Exists(xps)&&new FileInfo(xps).Length>0;Check(label,"xps-write",wrote,"file="+Path.GetFileName(xps)+" bytes="+(wrote?new FileInfo(xps).Length:0));}
        catch(Exception ex){Check(label,"xps-write",false,ex.GetType().Name+": "+ex.Message);}
        PageScan scan=null;
        try{scan=ScanPages(paginator);Check(label,"page-scan",scan.Pages==pages,"pages="+scan.Pages+" glyphRuns="+scan.GlyphRuns+" glyphChars="+scan.Text.Length);}
        catch(Exception ex){Check(label,"page-scan",false,ex.GetType().Name+": "+ex.Message);}
        if(wrote){
            XpsContent content=null;
            try{content=ReadXps(xps);Check(label,"xps-pages",content.Pages==pages,"xps="+content.Pages+" paginator="+pages);}
            catch(Exception ex){Check(label,"xps-pages",false,ex.GetType().Name+": "+ex.Message);}
            if(content!=null){
                string text=content.Text.ToString()+(scan==null?"":scan.Text.ToString());
                string flat=Flatten(text);
                string[] sentinels=plain?c.TxtSentinels:c.MdSentinels;
                foreach(string sentinel in sentinels)Check(label,"text:"+sentinel,flat.Contains(Flatten(sentinel)),"len="+flat.Length);
                if(!plain&&c.Images){
                    Check(label,"image-present-drawn",content.ImageBrushes>0,"imageBrushElements="+content.ImageBrushes);
                    if(c.MissingImage)Check(label,"image-missing-placeholder",flat.Contains(Flatten("[이미지: 없는 그림]")),"placeholder-text");
                    Check(label,"image-present-not-placeholder",!flat.Contains(Flatten("[이미지: 샘플 그림]")),"no-fallback-run");
                }
            }
        }
        if(scan!=null){
            double contentRight=PageWidth-PageMargin;
            Check(label,"content-bounds",scan.HasBounds&&scan.MaxRight<=contentRight+3.0&&scan.MinLeft>=PageMargin-6.0,"maxRight="+F(scan.MaxRight)+" minLeft="+F(scan.MinLeft)+" contentRight="+F(contentRight)+" worstPage="+scan.MaxRightPage);
            // bughunt3 output-scale item 2: a picture wider than the printable column has to be
            // scaled to it, not drawn at its file width and cut off by the page edge.
            if(!plain&&c.WideImage)Check(label,"wide-image-fits-print-column",scan.ImageMaxRight<=contentRight+3.0,"imageRight="+F(scan.ImageMaxRight)+" contentRight="+F(contentRight));
            if(plain){
                // TXT printing draws the source literally: every character that has a glyph must
                // come back in reading order, so this is a whole-document text-loss check. The
                // built document is read first: a failure there is the builder, a failure only in
                // the page scan is the text layout (a leading ideographic space after a line
                // break is what dropped before). A line-initial U+3000 whose character the layout
                // keeps out of the glyph run is judged by that line's indent below; the count
                // stays strict for every other character.
                string source=Flatten(c.Text),extracted=Flatten(scan.Text.ToString());
                string strict=Flatten(WithoutLineStartWideSpaces(c.Text));
                string built=Flatten(new TextRange(document.ContentStart,document.ContentEnd).Text);
                Check(label,"document-carries-source",built.Contains(source),"sourceChars="+source.Length+" documentChars="+built.Length);
                Check(label,"all-source-text",extracted.Contains(strict),"sourceChars="+source.Length+" strictChars="+strict.Length+" extractedChars="+extracted.Length+" wideSpaces="+(source.Length-strict.Length));
                CheckWideSpaceIndent(label,c.Text,scan,document.FontSize);
            }
        }
        try{
            List<KeyValuePair<string,int>> pngs=RenderPages(paginator,label,2);
            for(int i=0;i<pngs.Count;i++){
                string name=Path.GetFileName(pngs[i].Key);
                report.Append("   PNG ").Append(name).Append(" nonWhite=").Append(pngs[i].Value).Append('\n');
                Check(label,"png-"+(i+1)+"-nonblank",pngs[i].Value>60,"file="+name);
            }
            Check(label,"png-count",pngs.Count==Math.Min(2,pages),"rendered="+pngs.Count+" pages="+pages);
        }catch(Exception ex){Check(label,"png-render",false,ex.GetType().Name+": "+ex.Message);}
    }
    // The print/rich-copy renderer now reads MarkdownPlainText's CommonMark/GFM helpers, so these
    // read the FlowDocument Markdown.Parse builds: the ATX closing "#", a decoded entity, a link
    // target with balanced parentheses and a title, an image target whose title is not in its path,
    // a pipe-less "---" under "a | b" that is a setext heading, and a data row's extra cells.
    static void RunRenderingRuleChecks(string fixtures){
        double size=16;
        RunCodeColorChecks(size);
        const string home="https://example.com";
        const string copyTarget="https://example.com/guide";
        const string selection="Read [Docs][guide] before installing. ![logo][img]";
        var source=new ICSharpCode.AvalonEdit.Document.TextDocument("[guide]: "+copyTarget+"\n\n"+selection+
            "\n\n[GUIDE]: https://example.invalid/wrong\n\n[img]: sample-image.png");
        int selectionStart=source.GetLineByNumber(3).Offset;
        int selectionEnd=source.GetLineByNumber(5).EndOffset;
        var rich=Markdown.ParseSelectionForRichCopy(source,selectionStart,selectionEnd-selectionStart,false,size,
            "Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
        var richLink=FindHyperlink(rich);
        using(var rtf=new MemoryStream()){
            new TextRange(rich.ContentStart,rich.ContentEnd).Save(rtf,DataFormats.Rtf);
            string serialized=Encoding.ASCII.GetString(rtf.ToArray());
            string richText=new TextRange(rich.ContentStart,rich.ContentEnd).Text;
            Check("rules","s22-03-rich-copy-reference-link-and-image",richLink!=null&&richLink.NavigateUri!=null&&
                richLink.NavigateUri.AbsoluteUri==copyTarget&&CountImages(rich)==0&&richText.Contains("[이미지: logo]")&&
                serialized.Contains("HYPERLINK")&&serialized.Contains(copyTarget),
                "target="+(richLink==null?null:richLink.NavigateUri)+" images="+CountImages(rich)+" text=["+richText.Trim()+"]");
        }
        string linkedLogo="[![logo][img]][home]\n\n[img]: sample-image.png\n[home]: "+home;
        var linkedLogoDoc=Markdown.Parse(linkedLogo,size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
        var linkedLogoLink=FindHyperlink(linkedLogoDoc);
        string linkedLogoText=MarkdownPlainText.Convert(linkedLogo);
        Check("rules","r5-linked-reference-image",linkedLogoLink!=null&&Object.Equals(linkedLogoLink.Tag,home)&&CountImages(linkedLogoLink.Inlines)==1&&
            linkedLogoText.TrimEnd('\n')=="[이미지: logo]","txt=["+linkedLogoText+"]");
        foreach(string suffix in new[]{"[missing]","[]",""}){
            string unresolved="[![logo][img]]"+suffix+"\n\n[img]: sample-image.png";
            var unresolvedDoc=Markdown.Parse(unresolved,size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
            string unresolvedText=MarkdownPlainText.Convert(unresolved).TrimEnd('\n');
            Check("rules","r5-unresolved-outer-reference-"+suffix,FindHyperlink(unresolvedDoc)==null&&CountImages(unresolvedDoc)==1&&
                unresolvedText=="[[이미지: logo]]"+suffix,"txt=["+unresolvedText+"]");
        }
        const string missingImage="![**lo\\*go**][missing]";
        var missingImageDoc=Markdown.Parse(missingImage,size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
        string missingImageText=new TextRange(missingImageDoc.ContentStart,missingImageDoc.ContentEnd).Text.TrimEnd('\r','\n');
        Check("rules","r5-unresolved-image-literal",CountImages(missingImageDoc)==0&&missingImageText=="![lo*go][missing]"&&
            MarkdownPlainText.Convert(missingImage)=="![lo*go][missing]","print=["+missingImageText+"] txt=["+MarkdownPlainText.Convert(missingImage)+"]");
        const string tickTarget="https://example.com/`y";
        string nestedTicks="[![logo](sample-image.png) `x]("+tickTarget+")";
        var nestedTicksDoc=Markdown.Parse(nestedTicks,size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
        var nestedTicksLink=FindHyperlink(nestedTicksDoc);
        string nestedTicksText=MarkdownPlainText.Convert(nestedTicks);
        Check("rules","r5-nested-link-tick-boundary",nestedTicksLink!=null&&Object.Equals(nestedTicksLink.Tag,tickTarget)&&CountImages(nestedTicksLink.Inlines)==1&&
            nestedTicksText=="[이미지: logo] `x","txt=["+nestedTicksText+"]");
        Paragraph heading=FirstParagraph(Markdown.Parse("### C#",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","heading-c-hash",heading!=null&&ParagraphText(heading)=="C#"&&Math.Abs(heading.FontSize-size*Markdown.HeadingScale(3))<0.01,"text=["+ParagraphText(heading)+"] size="+F(heading==null?0:heading.FontSize));
        Paragraph closing=FirstParagraph(Markdown.Parse("## 제목 ##",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","heading-closing-run",ParagraphText(closing)=="제목","text=["+ParagraphText(closing)+"]");
        Paragraph alignedHeading=FirstParagraph(Markdown.Parse("<h1 align=\"center\">Title</h1>",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","w290-html-heading-align",alignedHeading!=null&&ParagraphText(alignedHeading)=="Title"&&alignedHeading.TextAlignment==TextAlignment.Center,"text=["+ParagraphText(alignedHeading)+"]");
        Paragraph entity=FirstParagraph(Markdown.Parse("&copy; 2026",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","entity-decode",ParagraphText(entity)=="© 2026","text=["+ParagraphText(entity)+"]");
        Paragraph link=FirstParagraph(Markdown.Parse("[w](https://x/A_(b))",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink hyperlink=link==null?null:link.Inlines.FirstInline as Hyperlink;
        Check("rules","link-balanced-parens",hyperlink!=null&&ParagraphText(link)=="w"&&String.Equals(hyperlink.Tag as string,"https://x/A_(b)",StringComparison.Ordinal),"tag=["+(hyperlink==null?"":hyperlink.Tag as string)+"] text=["+ParagraphText(link)+"]");
        Paragraph titled=FirstParagraph(Markdown.Parse("[w](/x \"ti)tle\")",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink titleLink=titled==null?null:titled.Inlines.FirstInline as Hyperlink;
        Check("rules","link-title-hidden",titleLink!=null&&String.Equals(titleLink.Tag as string,"/x",StringComparison.Ordinal)&&ParagraphText(titled)=="w","tag=["+(titleLink==null?"":titleLink.Tag as string)+"] text=["+ParagraphText(titled)+"]");
        string imageFile=Path.Combine(fixtures,"img_(1).png");WriteSampleImage(imageFile);
        Paragraph imageParagraph=FirstParagraph(Markdown.Parse("![a](img_(1).png \"t\")",size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md")));
        InlineUIContainer container=imageParagraph==null?null:imageParagraph.Inlines.FirstInline as InlineUIContainer;
        System.Windows.Controls.Image image=container==null?null:container.Child as System.Windows.Controls.Image;
        BitmapImage bitmap=image==null?null:image.Source as BitmapImage;
        string imagePath=bitmap==null||bitmap.UriSource==null?"":bitmap.UriSource.LocalPath;
        Check("rules","image-parens-title",image!=null&&imagePath.EndsWith("img_(1).png",StringComparison.OrdinalIgnoreCase)&&String.Equals(container.Tag as string,"image:![a](img_(1).png \"t\")",StringComparison.Ordinal),"path=["+imagePath+"] tag=["+(container==null?"":container.Tag as string)+"]");
        string angleImageFile=Path.Combine(fixtures,"my photo.png");WriteSampleImage(angleImageFile);
        FlowDocument angleRefs=Markdown.Parse("[doc][r]\n![pic][img]\n\n[r]: <my notes).md>\n[img]: <my photo.png>",size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md"));
        Hyperlink angleRefLink=FindHyperlink(angleRefs);
        Check("rules","reference-angle-link-destination",angleRefLink!=null&&Object.Equals(angleRefLink.Tag,"my notes).md")&&ParagraphText(angleRefs.Blocks.FirstBlock as Paragraph)=="doc","tag=["+(angleRefLink==null?"":angleRefLink.Tag as string)+"]");
        var angleImageParagraph=angleRefs.Blocks.FirstBlock.NextBlock as Paragraph;
        var angleImageContainer=angleImageParagraph==null?null:angleImageParagraph.Inlines.FirstInline as InlineUIContainer;
        var angleImage=angleImageContainer==null?null:angleImageContainer.Child as Image;
        var angleBitmap=angleImage==null?null:angleImage.Source as BitmapImage;
        string angleImagePath=angleBitmap==null||angleBitmap.UriSource==null?"":angleBitmap.UriSource.LocalPath;
        Check("rules","reference-angle-image-destination",String.Equals(angleImagePath,angleImageFile,StringComparison.OrdinalIgnoreCase),"path=["+angleImagePath+"]");
        FlowDocument setext=Markdown.Parse("이름 | 나이\n---",size,"Malgun Gothic",Brushes.Black,false,"");
        Paragraph setextParagraph=FirstParagraph(setext);
        Check("rules","setext-not-table",CountTables(setext)==0&&ParagraphText(setextParagraph)=="이름 | 나이"&&setextParagraph!=null&&Math.Abs(setextParagraph.FontSize-size*Markdown.HeadingScale(2))<0.01,"tables="+CountTables(setext)+" text=["+ParagraphText(setextParagraph)+"]");
        FlowDocument adjacentRules=Markdown.Parse("> quote text\n---\n---\n***\n---",size,"Malgun Gothic",Brushes.Black,false,"");
        Section adjacentQuote=adjacentRules.Blocks.FirstBlock as Section;
        int adjacentRuleCount=0;
        foreach(Block block in adjacentRules.Blocks)if(block is BlockUIContainer)adjacentRuleCount++;
        Check("rules","setext-guard-quote-and-rules",adjacentRules.Blocks.Count==5&&adjacentRuleCount==4&&adjacentQuote!=null&&ParagraphText(adjacentQuote.Blocks.FirstBlock as Paragraph)=="quote text",DescribeQuote(adjacentRules));
        FlowDocument indentedRules=Markdown.Parse("\t---\n\n　---\n\n- - -",size,"Malgun Gothic",Brushes.Black,false,"");
        int ruleCount=0;
        foreach(Block block in indentedRules.Blocks)if(block is BlockUIContainer)ruleCount++;
        Check("rules","r4-hr-indentation",ruleCount==1&&FlowLines(indentedRules.Blocks).Contains("\t---\n\n　---"),"rule count="+ruleCount);
        FlowDocument numeralHeadings=Markdown.Parse("1234567890. a\n===\n١. b\n===\n   Indented\n===\n--\n===",size,"Malgun Gothic",Brushes.Black,false,"");
        bool allH1=numeralHeadings.Blocks.Count==4;
        foreach(Block block in numeralHeadings.Blocks){var p=block as Paragraph;allH1&=p!=null&&Math.Abs(p.FontSize-size*Markdown.HeadingScale(1))<0.01;}
        Check("rules","r4-setext-numerals-indent-and-unconsumed-dashes",allH1&&FlowLines(numeralHeadings.Blocks)=="1234567890. a\n١. b\nIndented\n--","block count="+numeralHeadings.Blocks.Count);
        FlowDocument nestedAtxList=Markdown.Parse("- Setup\n\n  ## Windows\n\n  Install the package.\n\n- Verify",size,"Malgun Gothic",Brushes.Black,false,"");
        System.Windows.Documents.List nestedAtxRoot=nestedAtxList.Blocks.FirstBlock as System.Windows.Documents.List;
        Paragraph nestedAtxHeading=null;
        if(nestedAtxRoot!=null&&nestedAtxRoot.ListItems.Count==2){
            foreach(Block b in nestedAtxRoot.ListItems.FirstListItem.Blocks){
                Paragraph p=b as Paragraph;
                if(p!=null&&Math.Abs(p.FontSize-size*Markdown.HeadingScale(2))<0.01){nestedAtxHeading=p;break;}
            }
        }
        Check("rules","list-atx-heading-in-item",nestedAtxList.Blocks.Count==1&&nestedAtxRoot!=null&&nestedAtxRoot.ListItems.Count==2&&nestedAtxHeading!=null&&ParagraphText(nestedAtxHeading)=="  Windows",FlowLines(nestedAtxList.Blocks));
        FlowDocument extra=Markdown.Parse("| a | b |\n| --- | --- |\n| 1 | 2 | 3 |",size,"Malgun Gothic",Brushes.Black,false,"");
        Table extraTable=FirstTable(extra);
        TableRow extraRow=null;
        if(extraTable!=null&&extraTable.RowGroups.Count>0&&extraTable.RowGroups[0].Rows.Count>1)extraRow=extraTable.RowGroups[0].Rows[1];
        string firstCell=extraRow==null||extraRow.Cells.Count<1?"":ParagraphText(extraRow.Cells[0].Blocks.FirstBlock as Paragraph);
        string secondCell=extraRow==null||extraRow.Cells.Count<2?"":ParagraphText(extraRow.Cells[1].Blocks.FirstBlock as Paragraph);
        Check("rules","table-extra-cells",extraTable!=null&&extraTable.Columns.Count==2&&extraRow!=null&&extraRow.Cells.Count==2&&firstCell=="1"&&secondCell=="2","cols="+(extraTable==null?0:extraTable.Columns.Count)+" cells="+(extraRow==null?0:extraRow.Cells.Count)+" text=["+firstCell+"|"+secondCell+"]");
        // The inline rules the live view applies, now read by this renderer too: code-span
        // padding, a line-end backslash as a hard break, angle autolinks, a same-line HTML comment
        // and a parenthesized link title.
        Paragraph padded=FirstParagraph(Markdown.Parse("x ` code ` y",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","code-span-padding",ParagraphText(padded)=="x code y","text=["+ParagraphText(padded)+"]");
        Paragraph spaces=FirstParagraph(Markdown.Parse("a`  `b",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","code-span-all-spaces",ParagraphText(spaces)=="a  b","text=["+ParagraphText(spaces)+"]");
        Paragraph lineEnd=FirstParagraph(Markdown.Parse("줄 끝\\",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","line-end-backslash-hidden",ParagraphText(lineEnd)=="줄 끝","text=["+ParagraphText(lineEnd)+"]");
        foreach(string sourceCase in new[]{"[ ]: 미완료",@"## C:\ ###"}){
            string expectedCase=sourceCase[0]=='#'?@"C:\":sourceCase;
            string caseName=sourceCase[0]=='#'?"heading-backslash":"blank-reference-label";
            string txtCase=MarkdownPlainText.Convert(sourceCase);
            string printCase=FlowLines(Markdown.ParseForPrint(sourceCase,size,"Malgun Gothic",Brushes.Black,"","[이미지: ",null).Blocks);
            Check("rules","txt-"+caseName,txtCase==expectedCase,"text=["+txtCase+"]");
            Check("rules","print-"+caseName,printCase==expectedCase,"text=["+printCase+"]");
        }
        Paragraph pair=FirstParagraph(Markdown.Parse("a\\\\",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","line-end-backslash-pair-kept",ParagraphText(pair)=="a\\","text=["+ParagraphText(pair)+"]");
        Paragraph angle=FirstParagraph(Markdown.Parse("<https://example.com/a>",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink angleLink=angle==null?null:angle.Inlines.FirstInline as Hyperlink;
        Check("rules","autolink-url",angleLink!=null&&ParagraphText(angle)=="https://example.com/a"&&String.Equals(angleLink.Tag as string,"https://example.com/a",StringComparison.Ordinal),"tag=["+(angleLink==null?"":angleLink.Tag as string)+"] text=["+ParagraphText(angle)+"]");
        Paragraph angleText=FirstParagraph(Markdown.Parse("see <https://example.com/a> now",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","autolink-in-text",ParagraphText(angleText)=="see https://example.com/a now","text=["+ParagraphText(angleText)+"]");
        Paragraph mail=FirstParagraph(Markdown.Parse("<a@b.c>",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink mailLink=mail==null?null:mail.Inlines.FirstInline as Hyperlink;
        Check("rules","autolink-mail",mailLink!=null&&ParagraphText(mail)=="a@b.c"&&String.Equals(mailLink.Tag as string,"mailto:a@b.c",StringComparison.Ordinal),"tag=["+(mailLink==null?"":mailLink.Tag as string)+"] text=["+ParagraphText(mail)+"]");
        Paragraph mailto=FirstParagraph(Markdown.Parse("<mailto:a@b.c>",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink mailtoLink=mailto==null?null:mailto.Inlines.FirstInline as Hyperlink;
        Check("rules","autolink-mailto",mailtoLink!=null&&ParagraphText(mailto)=="mailto:a@b.c"&&String.Equals(mailtoLink.Tag as string,"mailto:a@b.c",StringComparison.Ordinal),"tag=["+(mailtoLink==null?"":mailtoLink.Tag as string)+"] text=["+ParagraphText(mailto)+"]");
        Paragraph comment=FirstParagraph(Markdown.Parse("a <!-- 숨김 --> b",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","comment-same-line-hidden",ParagraphText(comment)=="a  b","text=["+ParagraphText(comment)+"]");
        Paragraph multiComment=FirstParagraph(Markdown.Parse("a <!-- x\n--> b",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","comment-multiline-literal",ParagraphText(multiComment)=="a <!-- x","text=["+ParagraphText(multiComment)+"]");
        Paragraph parenTitle=FirstParagraph(Markdown.Parse("[t](url (title))",size,"Malgun Gothic",Brushes.Black,false,""));
        Hyperlink parenLink=parenTitle==null?null:parenTitle.Inlines.FirstInline as Hyperlink;
        Check("rules","link-paren-title",parenLink!=null&&String.Equals(parenLink.Tag as string,"url",StringComparison.Ordinal)&&ParagraphText(parenTitle)=="t","tag=["+(parenLink==null?"":parenLink.Tag as string)+"] text=["+ParagraphText(parenTitle)+"]");
        Paragraph parenImage=FirstParagraph(Markdown.Parse("![a](img_(1).png (title))",size,"Malgun Gothic",Brushes.Black,false,Path.Combine(fixtures,"rules.md")));
        InlineUIContainer parenContainer=parenImage==null?null:parenImage.Inlines.FirstInline as InlineUIContainer;
        System.Windows.Controls.Image parenBitmap=parenContainer==null?null:parenContainer.Child as System.Windows.Controls.Image;
        BitmapImage parenSource=parenBitmap==null?null:parenBitmap.Source as BitmapImage;
        string parenPath=parenSource==null||parenSource.UriSource==null?"":parenSource.UriSource.LocalPath;
        Check("rules","image-paren-title",parenPath.EndsWith("img_(1).png",StringComparison.OrdinalIgnoreCase),"path=["+parenPath+"]");
        // The TXT converter (MarkdownPlainText.Convert, the live mode's MD-to-TXT) renders the same
        // sources to the same plain text; the md2txt probe compares it with the oracle above.
        string txtPadded=MarkdownPlainText.Convert("x ` code ` y");
        string txtSpaces=MarkdownPlainText.Convert("a`  `b");
        string txtLineEnd=MarkdownPlainText.Convert("줄 끝\\");
        string txtPair=MarkdownPlainText.Convert("a\\\\");
        string txtAngle=MarkdownPlainText.Convert("see <https://example.com/a> now");
        string txtMail=MarkdownPlainText.Convert("<a@b.c>");
        string txtMailto=MarkdownPlainText.Convert("<mailto:a@b.c>");
        string txtComment=MarkdownPlainText.Convert("a <!-- 숨김 --> b");
        string txtMultiComment=MarkdownPlainText.Convert("a <!-- x\n--> b");
        string txtTitle=MarkdownPlainText.Convert("[t](url (title))");
        Check("rules","txt-code-span-padding",txtPadded=="x code y","text=["+txtPadded+"]");
        Check("rules","txt-code-span-all-spaces",txtSpaces=="a  b","text=["+txtSpaces+"]");
        Check("rules","txt-line-end-backslash",txtLineEnd=="줄 끝","text=["+txtLineEnd+"]");
        Check("rules","txt-line-end-backslash-pair",txtPair=="a\\","text=["+txtPair+"]");
        Check("rules","txt-autolink-url",txtAngle=="see https://example.com/a now","text=["+txtAngle+"]");
        Check("rules","txt-autolink-mail",txtMail=="a@b.c","text=["+txtMail+"]");
        Check("rules","txt-autolink-mailto",txtMailto=="mailto:a@b.c","text=["+txtMailto+"]");
        Check("rules","txt-comment-same-line",txtComment=="a  b","text=["+txtComment+"]");
        Check("rules","txt-comment-multiline-literal",txtMultiComment=="a <!-- x\n--> b","text=["+txtMultiComment+"]");
        Check("rules","txt-link-paren-title",txtTitle=="t","text=["+txtTitle+"]");
        // Sol r5 #4: real PUA U+E000..U+E01F and U+FDD0 survive Markdown.Parse without turning into '!'/'~'.
        Paragraph puaPara=FirstParagraph(Markdown.Parse("\uE000 \uE01F \\*esc\\* `\uE000 \\*` \uFDD0\uE000",size,"Malgun Gothic",Brushes.Black,false,""));
        Check("rules","pua-e000-preserved",ParagraphText(puaPara)=="\uE000 \uE01F *esc* \uE000 \\* \uFDD0\uE000","text=["+ParagraphText(puaPara)+"]");
        // Sol r5 #9: literal ``` inside YAML front matter or <pre> does not hide print reference definitions below.
        FlowDocument fmRefDoc=Markdown.Parse("---\nnote: |\n  ```\n---\n\nSee [ref].\n\n[ref]: https://example.com",size,"Malgun Gothic",Brushes.Black,false,"");
        Hyperlink fmRefLink=FindHyperlink(fmRefDoc);
        Check("rules","frontmatter-fence-ref",fmRefLink!=null&&String.Equals(fmRefLink.Tag as string,"https://example.com",StringComparison.Ordinal),"tag=["+(fmRefLink==null?"":fmRefLink.Tag as string)+"]");
        FlowDocument preRefDoc=Markdown.Parse("<pre>\n```\n</pre>\n\nSee [ref2].\n\n[ref2]: https://example.org",size,"Malgun Gothic",Brushes.Black,false,"");
        Hyperlink preRefLink=FindHyperlink(preRefDoc);
        Check("rules","pre-fence-ref",preRefLink!=null&&String.Equals(preRefLink.Tag as string,"https://example.org",StringComparison.Ordinal),"tag=["+(preRefLink==null?"":preRefLink.Tag as string)+"]");
        // A quote's lazy continuation line (no ">", directly after a paragraph line of the quote) is drawn
        // inside the quote: it becomes a paragraph of the quote's Section, so it shares the bar and the
        // quote text indent. The probe reads that structure, not pixels. A blank line, a heading, a list
        // item, or a line after a blank ">" line is outside the quote.
        FlowDocument indentedLazy=Markdown.Parse("> a\n    b",size,"Malgun Gothic",Brushes.Black,false,"");
        Section indentedLazyQuote=indentedLazy.Blocks.FirstBlock as Section;
        Check("quote","n29-09-indented-lazy-quote",indentedLazy.Blocks.Count==1&&indentedLazyQuote!=null&&FlowLines(indentedLazyQuote.Blocks)=="a\nb","");
        FlowDocument lazyDoc=Markdown.Parse("> 인용 하나\n> 인용 둘\n게으른 줄",size,"Malgun Gothic",Brushes.Black,false,"");
        Section lazySection=lazyDoc.Blocks.FirstBlock as Section;
        Paragraph lazyLast=lazySection==null?null:lazySection.Blocks.LastBlock as Paragraph;
        Check("quote","print-lazy-line-inside-quote",lazyDoc.Blocks.Count==1&&lazySection!=null&&lazySection.Blocks.Count==3&&lazySection.BorderThickness.Left>0&&ParagraphText(lazyLast)=="게으른 줄",DescribeQuote(lazyDoc));
        FlowDocument lazyBlank=Markdown.Parse("> 인용\n\n바깥 문단",size,"Malgun Gothic",Brushes.Black,false,"");
        Section lazyBlankSection=lazyBlank.Blocks.FirstBlock as Section;
        Check("quote","print-lazy-ends-at-blank",lazyBlankSection!=null&&lazyBlankSection.Blocks.Count==1&&lazyBlank.Blocks.Count==3&&ParagraphText(lazyBlank.Blocks.LastBlock as Paragraph)=="바깥 문단",DescribeQuote(lazyBlank));
        FlowDocument lazyEmptyQuote=Markdown.Parse("> 인용\n>\n바깥 문단",size,"Malgun Gothic",Brushes.Black,false,"");
        Section lazyEmptySection=lazyEmptyQuote.Blocks.FirstBlock as Section;
        Check("quote","print-lazy-not-after-blank-quote-line",lazyEmptySection!=null&&lazyEmptyQuote.Blocks.Count==2&&ParagraphText(lazyEmptyQuote.Blocks.LastBlock as Paragraph)=="바깥 문단",DescribeQuote(lazyEmptyQuote));
        FlowDocument lazyHeading=Markdown.Parse("> a\n# h",size,"Malgun Gothic",Brushes.Black,false,"");
        Section lazyHeadingSection=lazyHeading.Blocks.FirstBlock as Section;
        Check("quote","print-lazy-not-heading",lazyHeadingSection!=null&&lazyHeadingSection.Blocks.Count==1&&lazyHeading.Blocks.Count==2&&ParagraphText(lazyHeading.Blocks.LastBlock as Paragraph)=="h",DescribeQuote(lazyHeading));
        FlowDocument lazyList=Markdown.Parse("> a\n- b",size,"Malgun Gothic",Brushes.Black,false,"");
        Section lazyListSection=lazyList.Blocks.FirstBlock as Section;
        Check("quote","print-lazy-not-list",lazyListSection!=null&&lazyListSection.Blocks.Count==1&&lazyList.Blocks.Count>=2,DescribeQuote(lazyList));
        // GitHub alerts / Obsidian callouts: the quote Section gets a 4 px bar in the type's colour and a
        // title paragraph (icon + title) before the body. A quote without the marker stays a 3 px grey bar.
        string[] alertTypes={"NOTE","TIP","IMPORTANT","WARNING","CAUTION"};
        string[] alertTitles={"Note","Tip","Important","Warning","Caution"};
        for(int a=0;a<alertTypes.Length;a++){
            FlowDocument alertDoc=Markdown.Parse("> [!"+alertTypes[a]+"]\n> 본문",size,"Malgun Gothic",Brushes.Black,false,"");
            Section alertSection=alertDoc.Blocks.FirstBlock as Section;
            Paragraph alertHead=alertSection==null?null:alertSection.Blocks.FirstBlock as Paragraph;
            Paragraph alertBody=alertSection==null?null:alertSection.Blocks.LastBlock as Paragraph;
            Check("quote","print-alert-"+alertTypes[a].ToLowerInvariant(),alertDoc.Blocks.Count==1&&alertSection!=null&&alertSection.Blocks.Count==2&&alertSection.BorderThickness.Left==4&&
                AlertColorIs(alertSection.BorderBrush,AlertArt.Hex((AlertKind)(a+1),false))&&RunsText(alertHead)==alertTitles[a]&&AlertHasIcon(alertHead)&&ParagraphText(alertBody)=="본문",DescribeQuote(alertDoc));
        }
        FlowDocument alertCustom=Markdown.Parse("> [!tip]- good job\n> 본문",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertCustomSection=alertCustom.Blocks.FirstBlock as Section;
        Paragraph alertCustomHead=alertCustomSection==null?null:alertCustomSection.Blocks.FirstBlock as Paragraph;
        Check("quote","print-alert-custom-title-fold-sign",alertCustomSection!=null&&alertCustomSection.Blocks.Count==2&&RunsText(alertCustomHead)=="good job"&&AlertColorIs(alertCustomSection.BorderBrush,AlertArt.Hex(AlertKind.Tip,false)),DescribeQuote(alertCustom));
        Check("quote","print-alert-writer-keeps-marker",alertCustomSection!=null&&MarkdownWriter.Block(alertCustomSection,false)=="> [!tip]- good job\n> 본문",alertCustomSection==null?"":MarkdownWriter.Block(alertCustomSection,false).Replace("\n","\\n"));
        FlowDocument alertAlias=Markdown.Parse("> [!info]\n> a",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertAliasSection=alertAlias.Blocks.FirstBlock as Section;
        Check("quote","print-alert-alias-info",alertAliasSection!=null&&RunsText(alertAliasSection.Blocks.FirstBlock as Paragraph)=="Info"&&AlertColorIs(alertAliasSection.BorderBrush,AlertArt.Hex(AlertKind.Note,false)),DescribeQuote(alertAlias));
        FlowDocument alertUnknown=Markdown.Parse("> [!foo]\n> a",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertUnknownSection=alertUnknown.Blocks.FirstBlock as Section;
        Check("quote","print-alert-unknown-is-note",alertUnknownSection!=null&&RunsText(alertUnknownSection.Blocks.FirstBlock as Paragraph)=="Foo"&&AlertColorIs(alertUnknownSection.BorderBrush,AlertArt.Hex(AlertKind.Note,false)),DescribeQuote(alertUnknown));
        FlowDocument alertDark=Markdown.Parse("> [!WARNING]\n> a",size,"Malgun Gothic",Brushes.White,true,"");
        Section alertDarkSection=alertDark.Blocks.FirstBlock as Section;
        Check("quote","print-alert-dark-colour",alertDarkSection!=null&&AlertColorIs(alertDarkSection.BorderBrush,AlertArt.Hex(AlertKind.Warning,true)),DescribeQuote(alertDark));
        FlowDocument alertLazy=Markdown.Parse("> [!NOTE]\n> 본문\n게으른 줄",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertLazySection=alertLazy.Blocks.FirstBlock as Section;
        Check("quote","print-alert-lazy-line-inside",alertLazy.Blocks.Count==1&&alertLazySection!=null&&alertLazySection.Blocks.Count==3&&alertLazySection.BorderThickness.Left==4,DescribeQuote(alertLazy));
        FlowDocument alertNested=Markdown.Parse("> 바깥\n> > [!NOTE]\n> > 안쪽",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertOuter=alertNested.Blocks.FirstBlock as Section;
        Section alertInner=alertOuter==null?null:alertOuter.Blocks.LastBlock as Section;
        Check("quote","print-alert-nested-inner-only",alertOuter!=null&&alertOuter.BorderThickness.Left==3&&alertInner!=null&&alertInner.BorderThickness.Left==4&&alertInner.Blocks.Count==2,DescribeQuote(alertNested));
        FlowDocument alertPlain=Markdown.Parse("> 보통 인용",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertPlainSection=alertPlain.Blocks.FirstBlock as Section;
        Check("quote","print-alert-plain-quote-unchanged",alertPlainSection!=null&&alertPlainSection.BorderThickness.Left==3&&alertPlainSection.Blocks.Count==1&&ParagraphText(alertPlainSection.Blocks.FirstBlock as Paragraph)=="보통 인용",DescribeQuote(alertPlain));
        FlowDocument alertLate=Markdown.Parse("> 가\n> [!NOTE]",size,"Malgun Gothic",Brushes.Black,false,"");
        Section alertLateSection=alertLate.Blocks.FirstBlock as Section;
        Check("quote","print-alert-marker-not-first-line-stays-text",alertLateSection!=null&&alertLateSection.BorderThickness.Left==3&&alertLateSection.Blocks.Count==2,DescribeQuote(alertLate));
        FlowDocument alertItem=Markdown.Parse("- > [!NOTE]",size,"Malgun Gothic",Brushes.Black,false,"");
        string alertItemText=FlowLines(alertItem.Blocks);
        Check("quote","print-alert-in-list-item",alertItemText=="Note","text=["+alertItemText.Replace("\n","\\n")+"]");
        string alertTxt=MarkdownPlainText.Convert("> [!NOTE]\n> 본문");
        string alertPrinted=FlowLines(Markdown.Parse("> [!NOTE]\n> 본문",size,"Malgun Gothic",Brushes.Black,false,"").Blocks);
        Check("quote","txt-alert-matches-print",alertTxt==alertPrinted&&alertTxt=="Note\n본문","txt=["+alertTxt.Replace("\n","\\n")+"] print=["+alertPrinted.Replace("\n","\\n")+"]");
        // bughunt3 rendering items 10 and 11, the list rule the live preview draws read from
        // the FlowDocument this renderer builds. A blank line between items keeps one list
        // (CommonMark), so three "1." items print 1, 2, 3 from one List: the blank paragraph
        // moves into the item above it, which keeps the print text at the source's line order
        // (the same text the TXT conversion below emits) and lets WPF number the items in a row.
        foreach(string content in new[]{"   ```js\n   x = 1;\n   ```","   $$\n   x\n   $$"}){
            string n29List="1. First\n\n"+content+"\n\n1. Second";
            var n29Lists=TopLists(ParseSharedFixture(n29List));
            Check("lists","n29-08-owned-block-"+(content.IndexOf("$$",StringComparison.Ordinal)>=0?"math":"fence"),
                n29Lists.Count==1&&n29Lists[0].StartIndex==1&&n29Lists[0].ListItems.Count==2,DescribeLists(n29Lists));
        }
        foreach(string html in new[]{"  <details><summary>more</summary>\n  note\n  </details>","  <pre>code</pre>"}){
            string fixture="- parent\n"+html+"\n  - child";
            foreach(bool printing in new[]{false,true}){
                var output=printing?Markdown.ParseForPrint(fixture,size,"Malgun Gothic",Brushes.Black,"","[이미지: ",null):ParseSharedFixture(fixture);
                var rootList=output.Blocks.FirstBlock as System.Windows.Documents.List;
                var parentItem=rootList!=null&&rootList.ListItems.Count==1?rootList.ListItems.FirstListItem:null;
                var childList=parentItem==null?null:parentItem.Blocks.LastBlock as System.Windows.Documents.List;
                Check("lists","owned-html-"+(html.Contains("<pre>")?"pre":"details")+"-"+printing,
                    output.Blocks.Count==1&&childList!=null&&parentItem.Blocks.Count==3&&childList.ListItems.Count==1,FlowLines(output.Blocks));
            }
        }
        foreach(bool alertCase in new[]{false,true}){
            string fixture="- parent\n  <details><summary>more</summary>\n  note\n  </details>\n"+(alertCase?"  > [!NOTE]\n  > body":"  > quoted");
            foreach(bool printing in new[]{false,true}){
                var output=printing?Markdown.ParseForPrint(fixture,size,"Malgun Gothic",Brushes.Black,"","[이미지: ",null):ParseSharedFixture(fixture);
                var rootList=output.Blocks.FirstBlock as System.Windows.Documents.List;
                var parentItem=rootList!=null&&rootList.ListItems.Count==1?rootList.ListItems.FirstListItem:null;
                var quoteSection=parentItem==null?null:parentItem.Blocks.LastBlock as Section;
                bool okQuote=output.Blocks.Count==1&&parentItem!=null&&parentItem.Blocks.Count==3&&quoteSection!=null&&
                    (alertCase?(quoteSection.BorderThickness.Left==4&&quoteSection.Blocks.Count==2&&ParagraphText(quoteSection.Blocks.FirstBlock as Paragraph)!="[!NOTE]"&&ParagraphText(quoteSection.Blocks.LastBlock as Paragraph)=="body"):
                    (quoteSection.BorderThickness.Left==3&&quoteSection.Blocks.Count==1&&ParagraphText(quoteSection.Blocks.FirstBlock as Paragraph)=="quoted"));
                Check("lists","owned-html-details-"+(alertCase?"alert":"quote")+"-"+printing,okQuote,FlowLines(output.Blocks));
            }
        }
        var n29Outside=TopLists(ParseSharedFixture("1. First\n\n```js\nx = 1;\n```\n\n1. Second"));
        Check("lists","n29-08-unindented-fence-restarts",n29Outside.Count==2&&n29Outside[1].StartIndex==1,DescribeLists(n29Outside));
        string looseMarkdown="1. 하나\n\n1. 둘\n\n1. 셋";
        FlowDocument loose=Markdown.Parse(looseMarkdown,size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> looseLists=TopLists(loose);
        bool looseNumbers=looseLists.Count==1&&looseLists[0].ListItems.Count==3&&looseLists[0].StartIndex==1;
        bool looseBlanks=looseNumbers&&System.Linq.Enumerable.ElementAt(looseLists[0].ListItems,0).Blocks.Count==2&&System.Linq.Enumerable.ElementAt(looseLists[0].ListItems,1).Blocks.Count==2&&
            System.Linq.Enumerable.ElementAt(looseLists[0].ListItems,2).Blocks.Count==1;
        Check("lists","print-blank-line-keeps-numbering",looseNumbers&&looseBlanks,DescribeLists(looseLists));
        string looseText=MarkdownPlainText.Convert(looseMarkdown);
        Check("lists","txt-blank-line-keeps-numbering",looseText=="1. 하나\n\n2. 둘\n\n3. 셋","text=["+looseText.Replace("\n","\\n")+"]");
        // A two-space marker sits left of the parent item's content column (3 for "1. "), so it
        // opens a sibling top-level list; a three-space marker reaches that column and nests.
        FlowDocument shallow=Markdown.Parse("1. 첫 항목\n  - 얕은 항목",size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> shallowLists=TopLists(shallow);
        bool shallowSibling=shallowLists.Count==2&&shallowLists[0].ListItems.Count==1&&System.Linq.Enumerable.ElementAt(shallowLists[0].ListItems,0).Blocks.Count==1&&
            shallowLists[1].MarkerStyle==TextMarkerStyle.Disc&&shallowLists[1].ListItems.Count==1;
        Check("lists","print-shallow-marker-is-sibling",shallowSibling,DescribeLists(shallowLists));
        string shallowText=MarkdownPlainText.Convert("1. 첫 항목\n  - 얕은 항목");
        Check("lists","txt-shallow-marker-is-sibling",shallowText=="1. 첫 항목\n- 얕은 항목","text=["+shallowText.Replace("\n","\\n")+"]");
        FlowDocument deep=Markdown.Parse("1. 첫 항목\n   - 깊은 항목",size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> deepLists=TopLists(deep);
        bool deepNested=deepLists.Count==1&&deepLists[0].ListItems.Count==1&&System.Linq.Enumerable.ElementAt(deepLists[0].ListItems,0).Blocks.Count==2&&
            System.Linq.Enumerable.ElementAt(deepLists[0].ListItems,0).Blocks.LastBlock is System.Windows.Documents.List;
        string deepText=MarkdownPlainText.Convert("1. 첫 항목\n   - 깊은 항목");
        Check("lists","nested-marker-still-nests",deepNested&&deepText=="1. 첫 항목\n  - 깊은 항목","print="+DescribeLists(deepLists)+" txt=["+deepText.Replace("\n","\\n")+"]");
        // Neon r5 K8/K12 and Sol r2 N8 (G3 of fix-round-r5). The live view keeps a list open across a table that
        // directly follows an item, so "1. a / table / 1. b" counts 1, 2; the print parser closes the list at the table
        // and must carry the number on (one list of two items, or a second list that starts at 2).
        FlowDocument carryDoc=Markdown.Parse("1. 가\n   | x | y |\n   | --- | --- |\n   | 1 | 2 |\n1. 나",size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> carryLists=TopLists(carryDoc);
        bool carryOne=carryLists.Count==1&&carryLists[0].ListItems.Count==2;
        bool carryTwo=carryLists.Count==2&&carryLists[0].ListItems.Count==1&&carryLists[1].ListItems.Count==1&&carryLists[1].StartIndex==2;
        Check("lists","print-number-carries-across-table",carryOne||carryTwo,DescribeLists(carryLists));
        foreach(string gap in new[]{"","\n"}){
            var htmlCarryDoc=Markdown.Parse("1. a\n"+gap+"<table>\n<tr><td>x</td></tr>\n</table>\n1. b",size,"Malgun Gothic",Brushes.Black,false,"");
            var htmlCarryLists=TopLists(htmlCarryDoc);
            Check("lists","print-html-table-number-"+(gap.Length==0?"carries":"resets"),CountTables(htmlCarryDoc)==1&&
                htmlCarryLists.Count==2&&htmlCarryLists[0].ListItems.Count==1&&htmlCarryLists[1].ListItems.Count==1&&
                htmlCarryLists[1].StartIndex==(gap.Length==0?2:1),DescribeLists(htmlCarryLists));
        }
        // Neon r6 #7: a table inside a nested ordered list must keep outer levels when Inner two resumes.
        FlowDocument nestedCarryDoc=Markdown.Parse("1. Outer one\n   1. Inner one\n   | A | B |\n   | - | - |\n   | 1 | 2 |\n   1. Inner two\n1. Outer two",size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> nestedCarryLists=TopLists(nestedCarryDoc);
        var outerFirst=nestedCarryLists.Count==1?nestedCarryLists[0].ListItems.FirstListItem:null;
        var innerResumed=outerFirst==null?null:outerFirst.Blocks.LastBlock as System.Windows.Documents.List;
        Check("lists","print-nested-table-keeps-outer-number",outerFirst!=null&&nestedCarryLists[0].StartIndex==1&&nestedCarryLists[0].ListItems.Count==2&&
            innerResumed!=null&&innerResumed.StartIndex==2&&innerResumed.PreviousBlock is Table,DescribeLists(nestedCarryLists));
        var ownedTableDoc=ParseSharedFixture("1. a\n   1. b\n\n      | h |\n      | --- |\n      > note\n   9. c\n9. d");
        var ownedOuter=ownedTableDoc.Blocks.FirstBlock as System.Windows.Documents.List;
        var ownedInner=ownedOuter==null?null:ownedOuter.ListItems.FirstListItem.Blocks.LastBlock as System.Windows.Documents.List;
        var ownedFirst=ownedInner==null?null:ownedInner.ListItems.FirstListItem;
        Check("lists","r28-nested-list-owns-table-and-quote",ownedFirst!=null&&ownedOuter.ListItems.Count==2&&ownedInner.ListItems.Count==2&&
            ownedInner.StartIndex==1&&ownedFirst.Blocks.Count==4&&ownedFirst.Blocks.LastBlock is Section&&ownedFirst.Blocks.LastBlock.PreviousBlock is Table,"");
        var afterQuote=ParseSharedFixture("> 5. in quote\n9. outside").Blocks.LastBlock as System.Windows.Documents.List;
        Check("lists","r28-numbering-does-not-cross-quote",afterQuote!=null&&afterQuote.StartIndex==9,"");
        var afterPre=ParseSharedFixture("<pre>\n"+String.Concat(System.Linq.Enumerable.Repeat("raw\n",MarkdownLivePreview.HtmlLineLimit))+"after\n===").Blocks.LastBlock as Paragraph;
        Check("rules","r28-pre-expiry-resumes-heading",afterPre!=null&&Markdown.HeadingLevel(afterPre,14)==1&&RunsText(afterPre)=="after","");
        const string bracketList="1. [ ] first\n2. second";
        var bracketLists=TopLists(Markdown.Parse(bracketList,size,"Malgun Gothic",Brushes.Black,false,""));
        Check("lists","ordered-brackets-remain-text",bracketLists.Count==1&&bracketLists[0].MarkerStyle==TextMarkerStyle.Decimal&&
            bracketLists[0].ListItems.Count==2&&new TextRange(bracketLists[0].ContentStart,bracketLists[0].ContentEnd).Text.Contains("[ ] first"),DescribeLists(bracketLists));
        var quotedToc=Markdown.Parse("# Heading\n\n> [TOC]",size,"Malgun Gothic",Brushes.Black,false,"");
        var quotedTocSection=quotedToc.Blocks.LastBlock as Section;
        Check("lists","quoted-toc-remains-text",quotedTocSection!=null&&new TextRange(quotedTocSection.ContentStart,quotedTocSection.ContentEnd).Text.Contains("[TOC]"),"quoted marker remains literal");
        // A "1." list whose items are not interrupted still counts 1, 2 from the one List.
        FlowDocument plainCarry=Markdown.Parse("1. 가\n1. 나\n1. 다",size,"Malgun Gothic",Brushes.Black,false,"");
        List<System.Windows.Documents.List> plainCarryLists=TopLists(plainCarry);
        Check("lists","print-same-number-items-count-on",plainCarryLists.Count==1&&plainCarryLists[0].ListItems.Count==3&&plainCarryLists[0].StartIndex==1,DescribeLists(plainCarryLists));
        // Blank quoted lines keep the closing "---" a rule (right under a text line it would be a setext underline).
        // A "---" ... "---" pair inside a quote (or an HTML container) is two rules around text, not front matter; only
        // the document's own first lines are front matter.
        FlowDocument quoteRules=Markdown.Parse("> ---\n>\n> 중요한 메모\n>\n> ---",size,"Malgun Gothic",Brushes.Black,false,"");
        Section quoteRuleSection=quoteRules.Blocks.FirstBlock as Section;
        int quoteRuleCount=0;
        if(quoteRuleSection!=null)foreach(Block inner in quoteRuleSection.Blocks)if(inner is BlockUIContainer)quoteRuleCount++;
        string quoteRuleText=quoteRuleSection==null?"":new TextRange(quoteRuleSection.ContentStart,quoteRuleSection.ContentEnd).Text;
        Check("quote","print-quote-dashes-are-not-front-matter",quoteRuleSection!=null&&quoteRuleCount==2&&quoteRuleText.Contains("중요한 메모"),"rules="+quoteRuleCount+" text=["+quoteRuleText.Replace("\n","\\n").Replace("\r","")+"]");
        FlowDocument rootFront=Markdown.Parse("---\ntitle: 제목\n---\n본문",size,"Malgun Gothic",Brushes.Black,false,"");
        string rootFrontText=new TextRange(rootFront.ContentStart,rootFront.ContentEnd).Text;
        Check("quote","print-root-front-matter-still-dropped",rootFrontText.Contains("본문")&&!rootFrontText.Contains("title"),"text=["+rootFrontText.Replace("\n","\\n").Replace("\r","")+"]");

        // R7-#6: inside HTML <pre>, literal ``` lines stay content until </pre>, not Markdown fences.
        string preFenceTxt=MarkdownPlainText.Convert("<pre>\n```\ncode\n```\n</pre>");
        Check("rules","txt-pre-keeps-literal-fence",preFenceTxt=="```\ncode\n```","text=["+preFenceTxt.Replace("\n","\\n")+"]");

        var deepBuilder=new StringBuilder();
        for(int d=0;d<80;d++)deepBuilder.Append("> ");
        deepBuilder.Append("deep");
        string deepQuoteMd=deepBuilder.ToString();
        var tailBuilder=new StringBuilder();
        for(int d=0;d<80-6;d++)tailBuilder.Append("> ");
        tailBuilder.Append("deep");
        string deepExpectedLiteral=tailBuilder.ToString();
        string deepTxt=MarkdownPlainText.Convert(deepQuoteMd);
        Check("quote","txt-deep-quote-capped",deepTxt==deepExpectedLiteral,"len="+deepTxt.Length+" text=["+deepTxt+"]");
        FlowDocument deepPrint=Markdown.Parse(deepQuoteMd,size,"Malgun Gothic",Brushes.Black,false,"");
        string deepPrintText=new TextRange(deepPrint.ContentStart,deepPrint.ContentEnd).Text.Replace("\r","").Trim();
        int nestedSections=0;
        Section curSection=deepPrint.Blocks.FirstBlock as Section;
        while(curSection!=null){nestedSections++;curSection=curSection.Blocks.FirstBlock as Section;}
        Check("quote","print-deep-quote-capped",nestedSections==6&&deepPrintText==deepExpectedLiteral,"sections="+nestedSections+" text=["+deepPrintText+"]");
    }
    static void RunCodeColorChecks(double size){
        var body=new StringBuilder();
        for(int i=0;i<280;i++)body.Append("return; // ").Append('x',64).Append('\n');
        for(int i=0;i<300;i++)body.Append("int ");
        body.Append('\n').Append('x',20000).Append("\nreturn;");
        string code=body.ToString(),fenced="```cs\n"+code+"\n```";
        var printed=Markdown.Parse(fenced,size,"Malgun Gothic",Brushes.Black,false,"");
        var source=new ICSharpCode.AvalonEdit.Document.TextDocument(fenced);
        var rich=Markdown.ParseSelectionForRichCopy(source,6,code.Length,false,size,"Malgun Gothic",Brushes.Black,false,"");
        CheckCodeColorBlock("print",FirstParagraph(printed),code);
        CheckCodeColorBlock("rich-copy-document",FirstParagraph(rich),code);
    }
    static void CheckCodeColorBlock(string name,Paragraph paragraph,string code){
        int returns=0,ints=0;
        if(paragraph!=null)foreach(Inline inline in paragraph.Inlines){
            var run=inline as Run;
            if(run==null||run.ReadLocalValue(TextElement.ForegroundProperty)==DependencyProperty.UnsetValue)continue;
            if(run.Text=="return")returns++;
            if(run.Text=="int")ints++;
        }
        string rendered=ParagraphText(paragraph).Replace("\r\n","\n").Replace('\r','\n').TrimEnd('\n');
        Check("r5-code-line-budget",name,rendered==code&&returns==281&&ints==0,"colored return="+returns+" colored int="+ints);
    }
    // Every top-level list of a print document in block order; nested lists are read through
    // their item's blocks by the checks above.
    static List<System.Windows.Documents.List> TopLists(FlowDocument document){
        var lists=new List<System.Windows.Documents.List>();
        foreach(Block block in document.Blocks){var list=block as System.Windows.Documents.List;if(list!=null)lists.Add(list);}
        return lists;
    }
    static string DescribeLists(List<System.Windows.Documents.List> lists){
        var text=new StringBuilder();
        text.Append("count=").Append(lists.Count);
        foreach(System.Windows.Documents.List list in lists)text.Append(" [").Append(list.MarkerStyle).Append(" start=").Append(list.StartIndex).Append(" items=").Append(list.ListItems.Count).Append(']');
        return text.ToString();
    }
    // Top-level blocks of a parsed document, with the paragraph count inside each quote Section.
    static string DescribeQuote(FlowDocument document){
        var text=new StringBuilder("top=").Append(document.Blocks.Count);
        foreach(Block block in document.Blocks){
            var section=block as Section;
            if(section!=null)text.Append(" [quote paragraphs=").Append(section.Blocks.Count).Append(" text=").Append(new TextRange(section.ContentStart,section.ContentEnd).Text.Replace("\r","").Replace("\n","\\n")).Append(']');
            else text.Append(" [").Append(block.GetType().Name).Append(']');
        }
        return text.ToString();
    }
    static Paragraph FirstParagraph(FlowDocument document){foreach(Block block in document.Blocks){var paragraph=block as Paragraph;if(paragraph!=null)return paragraph;}return null;}
    // Pictures the built print document holds, whatever block nests them.
    static int CountImages(FlowDocument document){int count=0;foreach(Block block in document.Blocks)count+=CountImages(block);return count;}
    static int CountImages(Block block){
        var paragraph=block as Paragraph;
        if(paragraph!=null)return CountImages(paragraph.Inlines);
        var section=block as Section;
        if(section!=null){int count=0;foreach(Block child in section.Blocks)count+=CountImages(child);return count;}
        var list=block as System.Windows.Documents.List;
        if(list!=null){int count=0;foreach(ListItem item in list.ListItems)foreach(Block child in item.Blocks)count+=CountImages(child);return count;}
        var table=block as Table;
        if(table!=null){int count=0;foreach(TableRowGroup group in table.RowGroups)foreach(TableRow row in group.Rows)foreach(TableCell cell in row.Cells)foreach(Block child in cell.Blocks)count+=CountImages(child);return count;}
        return 0;
    }
    static int CountImages(InlineCollection inlines){
        int count=0;
        foreach(Inline inline in inlines){
            var container=inline as InlineUIContainer;
            if(container!=null){if(container.Child is System.Windows.Controls.Image)count++;continue;}
            var span=inline as Span;
            if(span!=null)count+=CountImages(span.Inlines);
        }
        return count;
    }
    static string ParagraphText(Paragraph paragraph){return paragraph==null?"":new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text;}
    // The Run text of a paragraph (nested spans included), without any inline object such as the alert icon.
    static string RunsText(Paragraph paragraph){return paragraph==null?"":RunsText(paragraph.Inlines);}
    static string RunsText(InlineCollection inlines){
        var text=new StringBuilder();
        foreach(Inline inline in inlines){
            var run=inline as Run;
            if(run!=null)text.Append(run.Text);
            else if(inline is Span)text.Append(RunsText(((Span)inline).Inlines));
        }
        return text.ToString();
    }
    // The paragraphs of a print document as lines (quotes and list items read through), the plain text the
    // TXT conversion is held to.
    static string FlowLines(BlockCollection blocks){
        var lines=new List<string>();
        foreach(Block block in blocks){
            var paragraph=block as Paragraph;
            if(paragraph!=null){lines.Add(RunsText(paragraph));continue;}
            var section=block as Section;
            if(section!=null){lines.Add(FlowLines(section.Blocks));continue;}
            var list=block as System.Windows.Documents.List;
            if(list!=null)foreach(ListItem item in list.ListItems)lines.Add(FlowLines(item.Blocks));
        }
        return String.Join("\n",lines.ToArray());
    }
    static bool AlertColorIs(Brush brush,string hex){
        var solid=brush as SolidColorBrush;
        return solid!=null&&solid.Color==(Color)ColorConverter.ConvertFromString(hex);
    }
    // The alert title paragraph starts with the icon: a tagged "marker" inline holding a drawing.
    static bool AlertHasIcon(Paragraph paragraph){
        if(paragraph==null)return false;
        var first=paragraph.Inlines.FirstInline as InlineUIContainer;
        return first!=null&&Object.Equals(first.Tag,"marker")&&first.Child is System.Windows.Controls.Viewbox;
    }
    static int CountTables(FlowDocument document){int count=0;foreach(Block block in document.Blocks)if(block is Table)count++;return count;}
    static Table FirstTable(FlowDocument document){foreach(Block block in document.Blocks){var table=block as Table;if(table!=null)return table;}return null;}
    static List<DocCase> Cases(){
        var cases=new List<DocCase>();
        var b=new StringBuilder();
        b.Append("# 인쇄 검사 한국어 PRTKOREA001\n\n");
        b.Append("인쇄검사한국어 표식이 있는 첫 문단입니다. 한글 English 123 혼합.\n\n");
        b.Append("## 두 번째 제목\n\n");
        for(int i=0;i<120;i++)b.Append("인쇄할 때 긴 한국어 문단이 페이지를 넘어가며 자연스럽게 줄바꿈되는지 확인하는 문장입니다 ").Append(i).Append("번째. 다음 문장도 이어집니다.\n\n");
        b.Append("- 첫째 목록 PRTKOREA002\n- 둘째 목록\n  - 중첩항목표식\n\n");
        b.Append("1. 순서 항목 하나\n2. 순서 항목 둘\n\n");
        b.Append("> 인용문입니다. 인쇄 검사 인용.\n\n");
        b.Append("이모지 😀 확인 그리고 마지막 문장 PRTKOREA003 입니다.\n");
        string korean=b.ToString();string[] koreanS=new[]{"PRTKOREA001","PRTKOREA002","PRTKOREA003","인쇄검사한국어","중첩항목표식","😀"};
        cases.Add(new DocCase{Name="doc-korean",Text=korean,MdSentinels=koreanS,TxtSentinels=koreanS,MinPages=2});

        b.Clear();
        b.Append("# 日本語の見出し PRTJAPAN001\n\n");
        for(int i=0;i<100;i++)b.Append("日本語の印刷検査では、長い文章がページをまたいで正しく折り返されるかを確認します。").Append(i).Append("行目です。\n\n");
        b.Append("- 箇条書き PRTJAPAN002\n- 二番目\n\n");
        b.Append("最後の行の目印 PRTJAPAN003 です。\n");
        string japanese=b.ToString();string[] japaneseS=new[]{"PRTJAPAN001","PRTJAPAN002","PRTJAPAN003","日本語の印刷検査","最後の行の目印"};
        cases.Add(new DocCase{Name="doc-japanese",Text=japanese,MdSentinels=japaneseS,TxtSentinels=japaneseS,MinPages=1});

        b.Clear();
        b.Append("# 혼합 검사 PRTMIXED001\n\n");
        for(int i=0;i<40;i++)b.Append("한국어와日本語 문장이 섞인 문단입니다. Emoji 😀 🚀 and ASCII mixed ").Append(i).Append(".\n\n");
        for(int i=0;i<40;i++)b.Append("한국어と日本語の混在した段落です。絵文字 😄 も含みます ").Append(i).Append("行目。\n\n");
        b.Append("- 혼합 목록 PRTMIXED002\n- 두 번째\n\n");
        b.Append("마지막 혼합 문장 PRTMIXED003 😀 🚀 끝.\n");
        string mixed=b.ToString();string[] mixedS=new[]{"PRTMIXED001","PRTMIXED002","PRTMIXED003","한국어와日本語","😀","🚀"};
        cases.Add(new DocCase{Name="doc-mixed",Text=mixed,MdSentinels=mixedS,TxtSentinels=mixedS,MinPages=1});

        b.Clear();
        b.Append("# 표 검사 PRTTABLE001\n\n");
        b.Append("| 항목 | 값 | 설명 |\n| --- | ---: | --- |\n");
        for(int i=0;i<30;i++)b.Append("| 항목").Append(i).Append(" | ").Append(i).Append(" | 표의 일반 행입니다 ").Append(i).Append(" |\n");
        b.Append("\n| 번호 | 항목이름 | 설명내용 | 수량 | 단가 | 합계 | 비고 | 담당자 | 상태 | 날짜 |\n");
        b.Append("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |\n");
        for(int i=0;i<12;i++)b.Append("| ").Append(i).Append(" | PRTWIDECELL").Append(i).Append(" | 아주 넓은 표의 설명 열 | ").Append(i).Append(" | 1000 | 1000 | 비고 | 담당 | 완료 | 2026-10-31 |\n");
        b.Append("\n| 구분 | 긴 내용 |\n| --- | --- |\n| 긴 셀 | PRTLONGCELL").Append(new string('가',240)).Append(" |\n");
        b.Append("| 마지막 | 표의마지막행 |\n");
        string tables=b.ToString();string[] tablesS=new[]{"PRTTABLE001","PRTWIDECELL","PRTLONGCELL","표의마지막행","아주 넓은 표의"};
        cases.Add(new DocCase{Name="doc-tables",Text=tables,MdSentinels=tablesS,TxtSentinels=tablesS,MinPages=2});

        b.Clear();
        b.Append("# 목록과 코드 PRTCODE001\n\n");
        b.Append("- 항목 A\n- 항목 B\n  - 중첩 B1\n    1. 깊은 C1\n- [ ] 미완료 작업\n- [x] 완료 작업 PRTLIST001\n\n");
        b.Append("1. 첫째 항목\n2. 둘째 항목\n\n");
        b.Append("> 코드 앞 인용문\n\n");
        string token="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        b.Append("```\npublic void Example() {\n");
        b.Append("    Console.WriteLine(\"코드 첫 줄 PRTCODE001\");\n");
        for(int i=0;i<50;i++)b.Append("    Console.WriteLine(\"코드 줄 ").Append(i).Append("\");\n");
        b.Append("    string longLine = \"");
        for(int i=0;i<40;i++)b.Append("word ");
        b.Append("PRTCODE002\";\n");
        b.Append("    string token = \"").Append(token).Append("\";\n");
        b.Append("}\n```\n\n");
        b.Append("인라인 코드 `인라인코드표식` 와 마지막 문장 PRTCODE003.\n");
        string code=b.ToString();string[] codeS=new[]{"PRTCODE001","PRTCODE002","PRTCODE003","PRTLIST001","인라인코드표식",token};
        cases.Add(new DocCase{Name="doc-lists-code",Text=code,MdSentinels=codeS,TxtSentinels=codeS,MinPages=2});

        b.Clear();
        b.Append("# U+3000 검사 PRTU3000A\n\n");
        // A full-width space is text, not block-structure indentation: these three lines must
        // print as ordinary paragraphs, with their marker characters still on the page.
        b.Append("　# 이 줄은 제목이 아니다 PRTU3000B\n\n");
        b.Append("　- 이 줄은 목록이 아니다 PRTU3000C\n\n");
        b.Append("　> 이 줄은 인용이 아니다 PRTU3000D\n");
        string u3000=b.ToString();
        string[] u3000S=new[]{"PRTU3000A","#이 줄은 제목이 아니다","-이 줄은 목록이 아니다",">이 줄은 인용이 아니다"};
        cases.Add(new DocCase{Name="doc-u3000",Text=u3000,MdSentinels=u3000S,TxtSentinels=u3000S,MinPages=1});

        b.Clear();
        b.Append("# 이미지 검사 PRTIMAGE001\n\n");
        b.Append("![샘플 그림](sample-image.png)\n\n");
        b.Append("![없는 그림](missing-image.png)\n\n");
        b.Append("마지막 문장 PRTIMAGE002.\n");
        string images=b.ToString();
        cases.Add(new DocCase{Name="doc-images",Text=images,Images=true,MissingImage=true,
            MdSentinels=new[]{"PRTIMAGE001","PRTIMAGE002","[이미지: 없는 그림]"},
            TxtSentinels=new[]{"PRTIMAGE001","PRTIMAGE002","missing-image.png","sample-image.png"},MinPages=1});

        b.Clear();
        b.Append("# 넓은 그림 검사 PRTWIDEIMG001\n\n");
        b.Append("![넓은 그림](wide-image.png)\n\n");
        b.Append("마지막 문장 PRTWIDEIMG002.\n");
        string wideImage=b.ToString();
        cases.Add(new DocCase{Name="doc-wide-image",Text=wideImage,Images=true,WideImage=true,
            MdSentinels=new[]{"PRTWIDEIMG001","PRTWIDEIMG002"},
            TxtSentinels=new[]{"PRTWIDEIMG001","PRTWIDEIMG002","wide-image.png"},MinPages=1});
        return cases;
    }
    static bool ActivateDark(MainWindow window){
        try{
            MethodInfo method=typeof(MainWindow).GetMethod("SetDarkNow",BindingFlags.Instance|BindingFlags.NonPublic);
            if(method!=null)method.Invoke(window,new object[]{true});
        }catch(Exception ex){report.Append("NOTE dark-invoke ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append('\n');}
        try{
            FieldInfo field=typeof(MainWindow).GetField("dark",BindingFlags.Instance|BindingFlags.NonPublic);
            if(field==null)return false;
            if(!(bool)field.GetValue(window))field.SetValue(window,true);
            return (bool)field.GetValue(window);
        }catch(Exception){return false;}
    }
    static void WriteSampleImage(string file){
        if(File.Exists(file))File.Delete(file);
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen()){
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(46,110,180)),null,new Rect(0,0,640,360));
            context.DrawRectangle(Brushes.White,null,new Rect(30,30,580,300));
            var text=new FormattedText("샘플 이미지 IMG",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Malgun Gothic"),30,Brushes.Black,1.0);
            context.DrawText(text,new Point(60,150));
        }
        var bitmap=new RenderTargetBitmap(640,360,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }
    // A picture far wider than any page: 2000 px against the 729.7 px printable column of the
    // probe page, so the print walk has to scale it down (the file width alone would be cut off).
    static void WriteWideImage(string file){
        if(File.Exists(file))File.Delete(file);
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen()){
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(180,80,40)),null,new Rect(0,0,2000,240));
            var text=new FormattedText("넓은 이미지 IMG",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Malgun Gothic"),40,Brushes.White,1.0);
            context.DrawText(text,new Point(40,80));
        }
        var bitmap=new RenderTargetBitmap(2000,240,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }
    static void WriteXps(DocumentPaginator paginator,string file){
        if(File.Exists(file))File.Delete(file);
        using(var xps=new XpsDocument(file,FileAccess.ReadWrite,CompressionOption.Normal)){
            XpsDocumentWriter writer=XpsDocument.CreateXpsDocumentWriter(xps);
            writer.Write(paginator);
        }
    }
    static XpsContent ReadXps(string file){
        var content=new XpsContent();
        using(var xps=new XpsDocument(file,FileAccess.Read)){
            IXpsFixedDocumentSequenceReader sequence=xps.FixedDocumentSequenceReader;
            if(sequence==null)throw new InvalidOperationException("FixedDocumentSequenceReader is null");
            foreach(IXpsFixedDocumentReader document in sequence.FixedDocuments){
                foreach(IXpsFixedPageReader page in document.FixedPages){
                    content.Pages++;
                    XmlReader reader=page.XmlReader;
                    if(reader.ReadState==ReadState.Initial)reader.MoveToContent();
                    string markup=reader.ReadOuterXml();
                    if(String.IsNullOrEmpty(markup))throw new InvalidOperationException("empty page markup on page "+content.Pages);
                    var xml=new XmlDocument();xml.LoadXml(markup);
                    content.Text.Append('\n');
                    XmlNodeList glyphs=xml.SelectNodes("//*[local-name()='Glyphs']");
                    foreach(XmlNode node in glyphs){
                        XmlElement glyph=node as XmlElement;if(glyph==null)continue;
                        string unicode=glyph.GetAttribute("UnicodeString");
                        if(!String.IsNullOrEmpty(unicode))content.Text.Append(unicode);
                    }
                    content.ImageBrushes+=xml.SelectNodes("//*[local-name()='ImageBrush']").Count;
                }
            }
        }
        return content;
    }
    static PageScan ScanPages(DocumentPaginator paginator){
        var scan=new PageScan();
        paginator.ComputePageCount();
        for(int i=0;i<paginator.PageCount;i++){
            DocumentPage page=paginator.GetPage(i);
            if(page==null||page==DocumentPage.Missing||page.Visual==null)continue;
            scan.Pages++;
            ScanVisual(page.Visual,Matrix.Identity,scan,i+1);
        }
        return scan;
    }
    static void ScanVisual(Visual visual,Matrix parent,PageScan scan,int page){
        ContainerVisual container=visual as ContainerVisual;
        if(container==null){
            // A picture in an InlineUIContainer is a live Image control, not a DrawingVisual: the
            // element draws its own pixels, so the walk sees no ImageDrawing for it. Its laid-out
            // box is the rectangle the paginator placed, in the same page coordinates.
            System.Windows.Controls.Image image=visual as System.Windows.Controls.Image;
            if(image!=null&&image.RenderSize.Width>0&&image.RenderSize.Height>0){
                Vector offset=VisualTreeHelper.GetOffset(image);
                Matrix placed=Matrix.Identity;placed.Translate(offset.X,offset.Y);
                AddImageBounds(scan,new Rect(0,0,image.RenderSize.Width,image.RenderSize.Height),placed*parent);
            }
            return;
        }
        Matrix local=container.Transform==null?Matrix.Identity:container.Transform.Value;
        local.Translate(container.Offset.X,container.Offset.Y);
        Matrix total=local*parent;
        DrawingVisual drawing=visual as DrawingVisual;
        if(drawing!=null&&drawing.Drawing!=null)ScanDrawing(drawing.Drawing,total,scan,page);
        foreach(Visual child in container.Children)ScanVisual(child,total,scan,page);
    }
    static void ScanDrawing(Drawing drawing,Matrix matrix,PageScan scan,int page){
        DrawingGroup group=drawing as DrawingGroup;
        if(group!=null){
            Matrix childMatrix=group.Transform==null?matrix:group.Transform.Value*matrix;
            foreach(Drawing child in group.Children)ScanDrawing(child,childMatrix,scan,page);
            return;
        }
        GlyphRunDrawing glyph=drawing as GlyphRunDrawing;
        if(glyph!=null&&glyph.GlyphRun!=null){
            scan.GlyphRuns++;
            GlyphRun run=glyph.GlyphRun;
            var text=new StringBuilder();
            if(run.Characters!=null)for(int i=0;i<run.Characters.Count;i++){scan.Text.Append(run.Characters[i]);text.Append(run.Characters[i]);}
            Rect box=run.ComputeInkBoundingBox();
            // The run's own start is where its pen sits: a space laid out without a character
            // still moves the run after it by its advance, which is how the TXT check sees it.
            Point origin=matrix.Transform(new Point(run.BaselineOrigin.X,run.BaselineOrigin.Y));
            double inkLeft=Double.MaxValue;
            if(!box.IsEmpty){
                box.Offset(run.BaselineOrigin.X,run.BaselineOrigin.Y);
                AddBounds(scan,box,matrix,page,false);
                // Ink of a run that begins with a space starts at the first painted glyph, so this
                // left edge is the other way to see a space that only has an advance.
                inkLeft=matrix.Transform(new Point(box.Left,box.Top)).X;
                Point far=matrix.Transform(new Point(box.Right,box.Bottom));
                if(far.X<inkLeft)inkLeft=far.X;
            }
            scan.Runs.Add(new PageRun{Page=page,X=origin.X,Y=origin.Y,Text=text.ToString(),InkLeft=inkLeft});
            return;
        }
        ImageDrawing imageDrawing=drawing as ImageDrawing;
        if(imageDrawing!=null){AddBounds(scan,imageDrawing.Rect,matrix,page,false);AddImageBounds(scan,imageDrawing.Rect,matrix);return;}
        GeometryDrawing geometryDrawing=drawing as GeometryDrawing;
        if(geometryDrawing!=null&&geometryDrawing.Geometry!=null){
            Rect bounds=geometryDrawing.Geometry.Bounds;
            if(!bounds.IsEmpty)AddBounds(scan,bounds,matrix,page,true);
        }
    }
    static void AddBounds(PageScan scan,Rect box,Matrix matrix,int page,bool skipPageBackground){
        Point first=matrix.Transform(new Point(box.Left,box.Top));
        Point second=matrix.Transform(new Point(box.Right,box.Bottom));
        double left=Math.Min(first.X,second.X),right=Math.Max(first.X,second.X),top=Math.Min(first.Y,second.Y),bottom=Math.Max(first.Y,second.Y);
        if(skipPageBackground&&left<=0.5&&top<=0.5&&right>=PageWidth-1&&bottom>=PageHeight-1)return;
        scan.HasBounds=true;
        if(left<scan.MinLeft)scan.MinLeft=left;
        if(right>scan.MaxRight){scan.MaxRight=right;scan.MaxRightPage=page;}
    }
    static void AddImageBounds(PageScan scan,Rect box,Matrix matrix){
        Point first=matrix.Transform(new Point(box.Left,box.Top));
        Point second=matrix.Transform(new Point(box.Right,box.Bottom));
        double right=Math.Max(first.X,second.X);
        if(right>scan.ImageMaxRight)scan.ImageMaxRight=right;
        scan.ImageMaxBottom=Math.Max(scan.ImageMaxBottom,Math.Max(first.Y,second.Y));
    }
    // The page runs grouped into lines: same page and baseline, in the order the page holds them,
    // with the left edge of the line and the left edge of its first run that carries a character.
    static List<ScanLine> ScanLines(PageScan scan){
        var lines=new List<ScanLine>();
        foreach(PageRun run in scan.Runs){
            ScanLine line=null;
            for(int i=lines.Count-1;i>=0;i--){
                if(lines[i].Page!=run.Page)break;
                if(Math.Abs(lines[i].Baseline-run.Y)<=3.0){line=lines[i];break;}
            }
            if(line==null){line=new ScanLine{Page=run.Page,Baseline=run.Y};lines.Add(line);}
            line.Text.Append(run.Text);
            if(run.X<line.MinX)line.MinX=run.X;
            if(run.Text.Length>0&&run.X<line.ContentX)line.ContentX=run.X;
            if(run.InkLeft<line.InkLeft)line.InkLeft=run.InkLeft;
        }
        return lines;
    }
    static int LeadingWideSpaces(string line){
        int count=0;
        while(count<line.Length&&line[count]==WideSpaceChar)count++;
        return count;
    }
    // The line-initial ideographic spaces are left to the indent check below: WPF's text layout
    // may keep such a space out of the glyph run's characters even though the page shows it.
    // Every other character, an ideographic space inside a line included, stays a strict count.
    static string WithoutLineStartWideSpaces(string value){
        var text=new StringBuilder(value.Length);
        bool atLineStart=true;
        foreach(char c in value){
            if(atLineStart&&c==WideSpaceChar)continue;
            text.Append(c);
            atLineStart=c=='\n'||c=='\r';
        }
        return text.ToString();
    }
    // bughunt print item: a TXT line that begins with an ideographic space is content, not
    // indentation, and the printed page has to show it. When the page scan does not carry the
    // character, the line's first glyph is where that space has to show up: one full-width space
    // is one em of advance, so the first character stands one em right of the page margin per
    // space. That is case "advance-only" (the layout has the space, its run has no character),
    // which this check accepts; "missing" (no character and no indent) is a real loss.
    static void CheckWideSpaceIndent(string label,string text,PageScan scan,double fontSize){
        if(Double.IsNaN(fontSize)||Double.IsInfinity(fontSize)||fontSize<=0)fontSize=16;
        List<ScanLine> lines=ScanLines(scan);
        string[] source=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        int index=0;
        foreach(string sourceLine in source){
            int wide=LeadingWideSpaces(sourceLine);
            if(wide==0)continue;
            string key=Flatten(sourceLine.Substring(wide));
            if(key.Length==0)continue;
            index++;
            string name="u3000-indent-"+index.ToString(CultureInfo.InvariantCulture);
            ScanLine match=null;
            foreach(ScanLine candidate in lines){
                if(Flatten(candidate.Text.ToString().TrimStart(WideSpaceArray)).StartsWith(key,StringComparison.Ordinal)){match=candidate;break;}
            }
            if(match==null){Check(label,name,false,"wide="+wide+" line=["+key+"] not found on a page");continue;}
            string carried=new string(WideSpaceChar,wide);
            bool characters=match.Text.ToString().StartsWith(carried,StringComparison.Ordinal);
            bool positioned=match.ContentX!=Double.MaxValue;
            double indent=positioned?match.ContentX-PageMargin:0.0;
            double inkIndent=match.InkLeft==Double.MaxValue?0.0:match.InkLeft-PageMargin;
            double needed=wide*fontSize*0.5;
            // Either the character's run starts one em in per space, or the run carries the space
            // inside it and its first painted glyph starts that far right. Both mean the page
            // shows the space; neither means the layout dropped it.
            bool indented=(positioned&&indent>=needed)||(match.InkLeft!=Double.MaxValue&&inkIndent>=needed);
            string verdict=characters?"carried":(indented?"advance-only":"missing");
            Check(label,name,characters||indented,"wide="+wide+" case="+verdict+" indent="+F(indent)+" inkIndent="+F(inkIndent)+" contentX="+(positioned?F(match.ContentX):"none")+" minX="+F(match.MinX)+" need="+F(needed));
        }
    }
    static List<KeyValuePair<string,int>> RenderPages(DocumentPaginator paginator,string label,int limit){
        var list=new List<KeyValuePair<string,int>>();
        paginator.ComputePageCount();
        int count=Math.Min(limit,paginator.PageCount);
        for(int i=0;i<count;i++){
            DocumentPage page=paginator.GetPage(i);
            if(page==null||page==DocumentPage.Missing||page.Visual==null)continue;
            string file=Path.Combine(outDir,label+"-p"+(i+1)+".png");
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(PageWidth),(int)Math.Ceiling(PageHeight),96,96,PixelFormats.Pbgra32);
            var background=new DrawingVisual();
            using(var context=background.RenderOpen())context.DrawRectangle(Brushes.White,null,new Rect(0,0,PageWidth,PageHeight));
            bitmap.Render(background);bitmap.Render(page.Visual);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(file))encoder.Save(stream);
            list.Add(new KeyValuePair<string,int>(file,NonWhitePixels(bitmap)));
        }
        return list;
    }
    static int NonWhitePixels(RenderTargetBitmap bitmap){
        int width=bitmap.PixelWidth,height=bitmap.PixelHeight,stride=width*4;
        var pixels=new byte[stride*height];bitmap.CopyPixels(pixels,stride,0);
        int count=0;
        for(int i=0;i+2<pixels.Length;i+=20)if(pixels[i]<245||pixels[i+1]<245||pixels[i+2]<245)count++;
        return count;
    }
    static void CheckLight(string label,FlowDocument document){
        Check(label,"print-background-white",IsColor(document.Background,255,255,255),Describe(document.Background));
        Check(label,"print-foreground-black",IsColor(document.Foreground,0,0,0),Describe(document.Foreground));
        var darkBackgrounds=new List<string>();var whiteTexts=new List<string>();
        foreach(Block block in document.Blocks)ScanBlock(block,darkBackgrounds,whiteTexts);
        Check(label,"print-no-dark-background",darkBackgrounds.Count==0,First(darkBackgrounds));
        Check(label,"print-no-white-text",whiteTexts.Count==0,First(whiteTexts));
    }
    static string First(List<string> values){return values.Count==0?"":values[0]+" ("+values.Count+" total)";}
    static void ScanBlock(Block block,List<string> darkBackgrounds,List<string> whiteTexts){
        if(block.Background!=null&&Lum(block.Background)<0.6)darkBackgrounds.Add(block.GetType().Name+" background="+Describe(block.Background));
        Paragraph paragraph=block as Paragraph;
        if(paragraph!=null)ScanInlines(paragraph.Inlines,darkBackgrounds,whiteTexts);
        Section section=block as Section;
        if(section!=null)foreach(Block child in section.Blocks)ScanBlock(child,darkBackgrounds,whiteTexts);
        System.Windows.Documents.List list=block as System.Windows.Documents.List;
        if(list!=null)foreach(ListItem item in list.ListItems)foreach(Block child in item.Blocks)ScanBlock(child,darkBackgrounds,whiteTexts);
        Table table=block as Table;
        if(table!=null)foreach(TableRowGroup group in table.RowGroups)foreach(TableRow row in group.Rows)foreach(TableCell cell in row.Cells){
            if(cell.Background!=null&&Lum(cell.Background)<0.6)darkBackgrounds.Add("TableCell background="+Describe(cell.Background));
            foreach(Block child in cell.Blocks)ScanBlock(child,darkBackgrounds,whiteTexts);
        }
        BlockUIContainer ui=block as BlockUIContainer;
        if(ui!=null){var border=ui.Child as System.Windows.Controls.Border;if(border!=null&&border.Background!=null&&Lum(border.Background)<0.6)darkBackgrounds.Add("rule background="+Describe(border.Background));}
    }
    static void ScanInlines(InlineCollection inlines,List<string> darkBackgrounds,List<string> whiteTexts){
        foreach(Inline inline in inlines){
            if(inline.Background!=null&&Lum(inline.Background)<0.6)darkBackgrounds.Add(inline.GetType().Name+" background="+Describe(inline.Background));
            if(inline.Foreground!=null&&Lum(inline.Foreground)>0.85)whiteTexts.Add(inline.GetType().Name+" foreground="+Describe(inline.Foreground));
            Span span=inline as Span;
            if(span!=null)ScanInlines(span.Inlines,darkBackgrounds,whiteTexts);
        }
    }
    static Hyperlink FindHyperlink(FlowDocument document){
        if(document==null)return null;
        return FindHyperlinkInBlocks(document.Blocks);
    }
    static Hyperlink FindHyperlinkInBlocks(BlockCollection blocks){
        foreach(Block block in blocks){
            Paragraph paragraph=block as Paragraph;
            if(paragraph!=null){Hyperlink found=FindHyperlinkInInlines(paragraph.Inlines);if(found!=null)return found;}
            Section section=block as Section;
            if(section!=null){Hyperlink found=FindHyperlinkInBlocks(section.Blocks);if(found!=null)return found;}
        }
        return null;
    }
    static Hyperlink FindHyperlinkInInlines(InlineCollection inlines){
        foreach(Inline inline in inlines){
            Hyperlink link=inline as Hyperlink;
            if(link!=null)return link;
            Span span=inline as Span;
            if(span!=null){Hyperlink found=FindHyperlinkInInlines(span.Inlines);if(found!=null)return found;}
        }
        return null;
    }
    static bool IsColor(Brush brush,byte r,byte g,byte b){SolidColorBrush solid=brush as SolidColorBrush;return solid!=null&&solid.Color.R==r&&solid.Color.G==g&&solid.Color.B==b;}
    static double Lum(Brush brush){SolidColorBrush solid=brush as SolidColorBrush;if(solid==null)return 1;Color c=solid.Color;return (0.299*c.R+0.587*c.G+0.114*c.B)/255.0;}
    static string Describe(Brush brush){SolidColorBrush solid=brush as SolidColorBrush;if(solid==null)return brush==null?"null":"non-solid";Color c=solid.Color;return "#"+c.R.ToString("X2")+c.G.ToString("X2")+c.B.ToString("X2");}
    static string Flatten(string value){
        if(value==null)return "";
        var b=new StringBuilder(value.Length);
        foreach(char c in value)if(c!=' '&&c!='\t'&&c!='\r'&&c!='\n'&&c!=' '&&c!='​'&&c!='﻿')b.Append(c);
        return b.ToString();
    }
    static double ParseD(string value){double result;return Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out result)?result:0;}
    static string F(double value){return value.ToString("0.0",CultureInfo.InvariantCulture);}
}
}
