using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using Live = MDNote.MarkdownLivePreview;
namespace MDNote {
internal static class MarkdownOwnerProbe {
    static bool InlineRange(Live.InlineToken token,Live.InlineTokenKind kind,int start,int end,int bodyStart,int bodyEnd){
        return token.Kind==kind&&token.Start==start&&token.End==end&&token.BodyStart==bodyStart&&token.BodyEnd==bodyEnd;
    }
    static void CheckReferenceFallback(Action<string,bool> check,ReferenceTable references){
        const string plain="a[i][j]", bold="[TODO][**urgent**]", inline="[NEW][Docs](https://example.com/docs)";
        const string full="[x][ ID ]", collapsed="[id][]", chain="[tag][missing][id]";
        const string definition="\n\n[id]: https://example.com";
        check("r18-01.no-reference-without-context",Live.InlineTokens(full).Count==0&&Live.InlineTokens(collapsed).Count==0);
        foreach(string source in new[]{full,collapsed,"[a][missing]"}){
            var guarded=Live.InlineTokens(source,conservativeReferences:true);
            check("r18-02.conservative-"+source,guarded.Count==1&&guarded[0].Kind==Live.InlineTokenKind.Reference&&guarded[0].End==source.Length);
        }
        check("r18-02.paste-link-guard",LinkPasteRules.TouchesLinkOrReference("[a][id]",1,2)&&
            LinkPasteRules.TouchesLinkOrReference("[a][missing]",4,6)&&!LinkPasteRules.TouchesLinkOrReference("\\[a][id]",1,3));
        var guardDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("[a][id]\n\n[id]: https://example.com");
        var guardBold=MarkdownCommands.ToggleInline(guardDoc,1,1,"**");
        if(guardBold!=null)foreach(SourceEdit edit in guardBold.Edits)guardDoc.Replace(edit.Offset,edit.Length,edit.Text);
        check("r18-02.bold-preserves-reference",guardBold!=null&&guardDoc.GetText(0,11)=="**[a][id]**");
        var linkDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("[abc][id] [other][id]"+definition);
        var linkEdit=MarkdownCommands.InsertLink(linkDoc,2,0,"new");
        if(linkEdit!=null)foreach(SourceEdit edit in linkEdit.Edits)linkDoc.Replace(edit.Offset,edit.Length,edit.Text);
        check("r18-02.edit-reference-occurrence",linkEdit!=null&&linkDoc.Text=="[abc](new) [other][id]"+definition);
        check("r18-01.undefined-indexes",Live.InlineTokens(plain,references:references).Count==0&&
            Live.ParseInlineText(plain,false).Replacements.Count==0);
        var tokens=Live.InlineTokens(bold,references:references);
        check("r18-01.undefined-before-bold",tokens.Count==1&&InlineRange(tokens[0],Live.InlineTokenKind.Strong,7,17,9,15));
        tokens=Live.InlineTokens(inline,references:references);
        check("r18-01.undefined-before-link",tokens.Count==1&&InlineRange(tokens[0],Live.InlineTokenKind.Link,5,inline.Length,6,10)&&
            inline.Substring(tokens[0].TargetStart,tokens[0].TargetEnd-tokens[0].TargetStart)=="https://example.com/docs");
        foreach(string source in new[]{full,collapsed}){
            tokens=Live.InlineTokens(source,references:references);
            check("r18-01.defined-"+source,tokens.Count==1&&InlineRange(tokens[0],Live.InlineTokenKind.Reference,0,source.Length,1,source.IndexOf(']')));
        }
        check("r18-01.expand-following-reference",MarkdownPlainText.ExpandReferences(chain,references)=="[tag][missing](https://example.com)");
        string[,] cases={
            {plain,"a[i][j]",plain},
            {bold,"[TODO][<strong>urgent</strong>]","[TODO][urgent]"},
            {inline,"[NEW]<a href=\"https://example.com/docs\">Docs</a>","[NEW]Docs"},
            {full,"<a href=\"https://example.com\">x</a>","x"},
            {collapsed,"<a href=\"https://example.com\">id</a>","id"},
            {chain,"[tag]<a href=\"https://example.com\">missing</a>","[tag]missing"}
        };
        for(int i=0;i<cases.GetLength(0);i++){
            string source=cases[i,0]+definition;
            check("r18-01.html-"+i,HtmlExporter.Convert(source,null,null).Contains("<p>"+cases[i,1]+"</p>"));
            check("r18-01.txt-"+i,MarkdownPlainText.Convert(source)==cases[i,2]+"\n");
        }
        const string specials="[tag][^1] ![a][img]\n\n[^1]: note\n[img]: photo.png";
        string html=HtmlExporter.Convert(specials,null,null);
        check("r18-01.footnote-and-reference-image",html.Contains("[tag]<sup><a href=\"#fn-1\"")&&
            html.Contains("<img src=\"photo.png\" alt=\"a\">")&&
            MarkdownPlainText.Convert(specials,"[image: ")=="[tag]1 [image: a]\n\n1. note");
    }
    static void CheckReferenceImages(Action<string,bool> check){
        const string definitions="\n\n[logo]: <logo space.png> \"Logo title\"\n[id]: https://example.com/ref\n[foo]: https://example.com/foo\n[icon]: icon.png";
        const string target="(<logo space.png>)";
        const string url="(https://example.com/)";
        var references=new ReferenceTable();references.Scan(definitions.Split('\n'),0);
        string[,] cases={
            {"full","![alt][ logo ]","![alt]"+target,"[이미지: alt]"},
            {"collapsed","![logo][]","![logo]"+target,"[이미지: logo]"},
            {"shortcut","![logo]","![logo]"+target,"[이미지: logo]"},
            {"missing-shortcut","![*draft*]","![*draft*]","![draft]"},
            {"missing-full","![*draft*][missing]","![*draft*][missing]","![draft][missing]"},
            {"missing-before-inline-link","![icon][click]"+url,"![icon][click]"+url,"![icon]click"},
            {"missing-image-bracket-is-not-a-link","![icon][missing]","![icon][missing]","![icon][missing]"},
            {"full-in-link","[![alt][logo]]"+url,"[![alt]"+target+"]"+url,"[이미지: alt]"},
            {"shortcut-in-link","[![logo]]"+url,"[![logo]"+target+"]"+url,"[이미지: logo]"},
            {"shortcut-in-reference-link","[![logo]][id]","[![logo]"+target+"](https://example.com/ref)","[이미지: logo]"},
            {"nested-link-suppressed","[![logo] [read][id]]"+url,"[![logo]"+target+" [read][id]]"+url,"[이미지: logo] [read][id]"},
            {"unfinished-link","[foo][bar","[foo][bar","[foo][bar"},
            {"unfinished-image","![logo][bar","![logo][bar","![logo][bar"}
        };
        for(int i=0;i<cases.GetLength(0);i++){
            string name="r21-reference-image."+cases[i,0],source=cases[i,1],expanded=cases[i,2];
            var prepared=MarkdownPlainText.PrepareInline(source,references);
            string actualExpanded=MarkdownPlainText.ExpandReferences(source,references);
            check(name+".expand"+(actualExpanded==expanded?"":" got=["+actualExpanded+"] prepared=["+(prepared.Length==1?prepared[0].Value:"#"+prepared.Length)+"]"),actualExpanded==expanded&&
                prepared.Length==1&&prepared[0].Value==expanded);
            check(name+".txt",MarkdownPlainText.Convert(source+definitions)==cases[i,3]+"\n");
        }
    }
    static void CheckRound24Owners(Action<string,bool> check){
        var pendingBracket = Live.InlineTokens("[note][draft [docs](https://example.com)", conservativeReferences: true);
        check("R22-18 does not swallow the inline link", pendingBracket.Count == 1 && pendingBracket[0].Kind == Live.InlineTokenKind.Link);
        const string refsFixture = "[`foo_bar`] [docs][a\\_b] [![logo]](https://example.com)\n\n"
            + "[`foo_bar`]: https://example.com/a(b\n"
            + "[a\\_b]: https://example.com/a)b \"Title\"\n"
            + "[logo]: logo.png";
        string refsHtml = HtmlExporter.Convert(refsFixture, null, null);
        check("R22-03/R22-06 code and escaped labels keep their full targets",
            refsHtml.Contains("<a href=\"https://example.com/a(b\"><code>foo_bar</code></a>") &&
            refsHtml.Contains("<a href=\"https://example.com/a)b\" title=\"Title\">docs</a>"));
        check("R20-03 shortcut image inside a link", refsHtml.Contains("<a href=\"https://example.com\"><img src=\"logo.png\" alt=\"logo\"></a>"));
        check("R22-06 trailing backslash keeps the link", MarkdownPlainText.Convert("[folder]\n[folder]: C:\\Docs\\") == "folder");
        check("R19-07 undefined suffix preserves code backslash", HtmlExporter.Convert("[Win][`C:\\`]", null, null).Contains("[Win][<code>C:\\</code>]"));
        check("R18-10 definitions do not leave a row", MarkdownPlainText.Convert("before\n[id]: https://example.com\nafter") == "before\nafter");
        const string saveImage = "![Screenshot][shot] ![shot]\n\n[shot]: <Notes/shot one.png> \"Title\"";
        var imageDoc = new ICSharpCode.AvalonEdit.Document.TextDocument(saveImage);
        var imageSpans = Live.ImageSpans(imageDoc);
        check("S22-02 only the used definition address is editable",
            imageSpans.Count == 1 && imageSpans[0].Angle && imageDoc.GetText(imageSpans[0].Offset, imageSpans[0].Length) == "<Notes/shot one.png>");
        var toc = MainWindow.ScanTocEntries("# See [Docs][ref]\n\n[ref]: https://example.com");
        check("outline resolves a forward reference", toc.Count == 1 && toc[0].Title == "See Docs");
        const string splitList = "1. a\n2. b\n\n1) c\n2) d";
        string listHtml = HtmlExporter.Convert(splitList, null, null);
        check("list delimiter restarts HTML and TXT numbering",
            MarkdownPlainText.Convert(splitList) == "1. a\n2. b\n\n1. c\n2. d" &&
            listHtml.IndexOf("<ol>", StringComparison.Ordinal) != listHtml.LastIndexOf("<ol>", StringComparison.Ordinal));
        var spanInfo = Live.ParseInlineText("<span style=\"background-color:#ff0\">word</span>", false);
        check("S15-03 background-only span stays hidden", spanInfo.Replacements.Exists(r => r.Start == 0 && r.Kind == Live.ReplacementKind.Hidden));
        check("R22-13 URL paste does not claim math selections", LinkPasteRules.CutsInlinePair("Formula $a + b$ here", 9, 10));
    }
    static bool Round25Link(string source,string selected,string target,bool extendPrefix){
        var document=new ICSharpCode.AvalonEdit.Document.TextDocument(source);
        int start=source.IndexOf(selected,StringComparison.Ordinal);
        if(start<0)return false;
        var rich=Markdown.ParseSelectionForRichCopy(document,start,selected.Length,extendPrefix,16,"Malgun Gothic",Brushes.Black,false,"");
        var paragraph=rich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        if(paragraph==null)return false;
        var link=paragraph.Inlines.FirstInline as System.Windows.Documents.Hyperlink;
        if(link==null||!Object.Equals(link.Tag,target)||new System.Windows.Documents.TextRange(link.ContentStart,link.ContentEnd).Text!=selected)return false;
        if(target.IndexOf(' ')>=0)return true;
        using(var stream=new MemoryStream()){
            new System.Windows.Documents.TextRange(rich.ContentStart,rich.ContentEnd).Save(stream,System.Windows.DataFormats.Rtf);
            string rtf=Encoding.ASCII.GetString(stream.ToArray());
            return rtf.Contains("HYPERLINK")&&rtf.Contains(target);
        }
    }
    static void CheckRound25Owners(Action<string,bool> check){
        const string defs="\n\n[Release notes]: https://example.com/releases\n[Hello World]: <https://example.com/a b>\n[notes]: https://wrong.example";
        foreach(bool extend in new[]{false,true}){
            check("r25.reference-collapsed-"+extend,Round25Link("[Release notes][]"+defs,"notes","https://example.com/releases",extend));
            check("r25.reference-shortcut-space-"+extend,Round25Link("[Hello World]"+defs,"World","https://example.com/a b",extend));
            check("r25.reference-explicit-"+extend,Round25Link("[Release notes][Hello World]"+defs,"notes","https://example.com/a b",extend));
            string table="| h | other |\n| --- | --- |\n| [Release notes](https://example.com/releases) | x |";
            check("r25.table-partial-link-"+extend,Round25Link(table,"notes","https://example.com/releases",extend));
            string tableRef="| h | other |\n| --- | --- |\n| [Hello World] | x |"+defs;
            check("r25.table-partial-reference-"+extend,Round25Link(tableRef,"World","https://example.com/a b",extend));
            var codeDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("| h | x |\n| --- | --- |\n| `*foo*` | z |");
            int codeStart=codeDoc.Text.IndexOf("*foo*",StringComparison.Ordinal);
            var codeSegments=MarkdownPlainText.ClassifySelection(codeDoc,codeStart,5,extend);
            string codeCopy=MarkdownClipboard.LiveSelection(codeDoc,codeStart,5,extend);
            var codeRich=Markdown.ParseSelectionForRichCopy(codeDoc,codeStart,5,extend,16,"Malgun Gothic",Brushes.Black,false,"");
            var codeParagraph=codeRich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
            var codeRun=codeParagraph==null?null:codeParagraph.Inlines.FirstInline as System.Windows.Documents.Run;
            check("r25.table-code-kind-"+extend,codeSegments.Count==1&&codeSegments[0].PureInlineCode&&
                MarkdownPlainText.SelectionPayloadKind(codeSegments,false,codeCopy)==MarkdownClipboard.PayloadKind.Literal&&
                MarkdownPlainText.ConvertSegments(codeSegments)=="*foo*"&&(!extend||codeCopy=="`*foo*`")&&
                codeRun!=null&&codeRun.Text=="*foo*"&&codeRun.FontFamily.Source=="Consolas");
            var listDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("  - alpha");
            bool startsWithList;
            string listCopy=MarkdownClipboard.LiveSelection(listDoc,2,7,extend,out startsWithList);
            var listSegments=MarkdownPlainText.ClassifySelection(listDoc,2,7,extend);
            var kind=MarkdownPlainText.SelectionPayloadKind(listSegments,false,listCopy).WithStartsWithList(startsWithList);
            check("r25.indented-list-"+extend,kind==MarkdownClipboard.PayloadKind.BlockMarkdown&&kind.StartsWithList&&
                MainWindow.ListPasteAllowed(listCopy,true,true,kind,false));
            var headingDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("  ## Summary");
            var heading=MarkdownPlainText.ClassifySelection(headingDoc,2,10,extend);
            var rich=Markdown.ParseSelectionForRichCopy(headingDoc,2,10,extend,16,"Malgun Gothic",Brushes.Black,false,"");
            var paragraph=rich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
            check("r25.indented-heading-"+extend,heading.Count==1&&heading[0].Kind==MarkdownPlainText.SelectionSegmentKind.Markdown&&
                paragraph!=null&&paragraph.FontWeight.ToOpenTypeWeight()>=600&&new System.Windows.Documents.TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text=="Summary");
        }
        var pipes=new ICSharpCode.AvalonEdit.Document.TextDocument("| h | x |\n| --- | --- |\n| a \\| b | z |");
        int pipeStart=pipes.Text.IndexOf("a \\| b",StringComparison.Ordinal);
        var pipeSegments=MarkdownPlainText.ClassifySelection(pipes,pipeStart,6,true);
        check("r25.table-escaped-pipe-owner",pipeSegments.Count==1&&pipeSegments[0].Text=="a | b"&&
            MarkdownClipboard.LiveSelection(pipes,pipeStart,6,true)==pipeSegments[0].Text);
        const string mappedSelection="a \\| b [Release notes";
        var mappedDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("| h | x |\n| --- | --- |\n| "+mappedSelection+"](https://example.com/releases) | z |");
        int mappedStart=mappedDoc.Text.IndexOf(mappedSelection,StringComparison.Ordinal);
        var mappedRich=Markdown.ParseSelectionForRichCopy(mappedDoc,mappedStart,mappedSelection.Length,true,16,"Malgun Gothic",Brushes.Black,false,"");
        var mappedParagraph=mappedRich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        var mappedLink=mappedParagraph==null?null:mappedParagraph.Inlines.LastInline as System.Windows.Documents.Hyperlink;
        check("r25.table-link-after-escaped-pipe",mappedLink!=null&&Object.Equals(mappedLink.Tag,"https://example.com/releases")&&
            new System.Windows.Documents.TextRange(mappedLink.ContentStart,mappedLink.ContentEnd).Text=="Release notes");
        var middle=new ICSharpCode.AvalonEdit.Document.TextDocument("prefix ## Summary");
        var fragment=MarkdownPlainText.ClassifySelection(middle,7,10,false);
        check("r25.nonwhitespace-prefix-remains-inline",fragment.Count==1&&fragment[0].Kind==MarkdownPlainText.SelectionSegmentKind.InlineMarkdown);
    }
    internal static void Run(Action<string,bool> check){
        CheckRound24Owners(check);
        CheckRound25Owners(check);
        Live.ListPrefix list;
        check("owners.list.raw-and-display",Live.ReadList("000000000) item",out list)&&list.RawNumber=="000000000"&&list.Number==1&&list.Delimiter==')'&&list.Content==11&&list.Body==11);
        check("owners.list.ascii-and-width",!Live.ReadList("1234567890. item",out list)&&!Live.ReadList("١. item",out list));
        check("owners.list.task-only-unordered",Live.ReadList("- [X]item",out list)&&list.Task&&list.Checked&&list.Body==5&&
            Live.ReadList("- [ ] item",out list)&&list.Task&&!list.Checked&&Live.ReadList("1. [x] item",out list)&&!list.Task&&list.Body==3);
        Live.QuotePrefix quote=Live.QuoteMarkers(">>>>>>> text");
        check("owners.quote.marker-depth",quote.Depth==6&&quote.BodyStart==6&&quote.FirstBodyStart==1);
        quote=Live.QuoteMarkers("> > > text",4);
        check("owners.quote.remaining-depth",quote.Depth==2&&quote.BodyStart==4&&quote.FirstBodyStart==2&&Live.QuoteMarkers("> text",6).Depth==0);
        string[] quoteLines={"> paragraph","[TOC]","","[TOC]","> # heading","plain"};
        var state=new Live.BlockState();Live.LineBlockInfo block;
        state=Live.StepBlock(quoteLines,0,0,state,out block);
        state=Live.StepBlock(quoteLines,1,0,state,out block);
        check("owners.quote.lazy-toc",Live.QuoteDepthAt(block)==1&&!Live.IsTocAt(block));
        state=Live.StepBlock(quoteLines,2,0,state,out block);
        state=Live.StepBlock(quoteLines,3,0,state,out block);
        check("owners.quote.top-toc",Live.QuoteDepthAt(block)==0&&Live.IsTocAt(block));
        state=Live.StepBlock(quoteLines,4,0,state,out block);
        Live.StepBlock(quoteLines,5,0,state,out block);
        check("owners.quote.heading-is-not-lazy",Live.QuoteDepthAt(block)==0);
        string oversized="> "+new string('x',Live.ParseLimit);
        string[] oversizedLines={"> paragraph",oversized,"plain","```",oversized,"```"};
        state=Live.StepBlock(oversizedLines,0,0,new Live.BlockState(),out block);
        state=Live.StepBlock(oversizedLines,1,0,state,out block);
        bool raw=Live.QuoteDepthAt(block)==0&&!state.QuoteParagraph;
        state=Live.StepBlock(oversizedLines,2,0,state,out block);
        check("owners.quote.oversized-breaks-lazy-state",raw&&Live.QuoteDepthAt(block)==0);
        state=Live.StepBlock(oversizedLines,3,0,state,out block);
        Live.StepBlock(oversizedLines,4,0,state,out block);
        check("owners.block.oversized-fence-body",block.InFence&&block.Kind==Live.LineBlockKind.Code);
        Live.TableShape shape;
        check("owners.table.shape",Live.TryTableShape("a\\|b | c | d","|:---|:---:|---:|",out shape)&&shape.HeaderCells.Count==3&&
            shape.HeaderCells[0].End==4&&shape.HeaderEscapedPipes.Count==1&&shape.HeaderEscapedPipes[0]==2&&shape.HeaderPipes[0]==5&&
            shape.Alignments[0]==Live.TableAlignment.Left&&shape.Alignments[1]==Live.TableAlignment.Center&&shape.Alignments[2]==Live.TableAlignment.Right);
        var emptyCells=Live.SplitCells("| |");
        check("owners.table.limits-and-empty-edge",!Live.TryTableShape(new string('a',Live.CodeLineLimit)+" | b","--- | ---",out shape)&&
            emptyCells.Count==1&&emptyCells[0].Start==emptyCells[0].End&&emptyCells[0].InnerStart==1&&emptyCells[0].InnerEnd==2);
        string[] tableLines={"a | b","--- | ---","1 | 2","~~~x|y","raw","~~~"};
        state=Live.StepBlock(tableLines,0,0,new Live.BlockState(),out block);
        check("owners.table.header-not-body",block.InTable&&!Live.IsTableRowStateAt(block));
        state=Live.StepBlock(tableLines,1,0,state,out block);
        check("owners.table.delimiter-not-body",block.InTable&&!Live.IsTableRowStateAt(block));
        state=Live.StepBlock(tableLines,2,0,state,out block);
        check("owners.table.body",Live.IsTableRowStateAt(block));
        Live.StepBlock(tableLines,3,0,state,out block);
        check("owners.table.fence-priority",block.IsFenceOpener&&!Live.IsTableRowStateAt(block));
        check("owners.inline.flanking",Live.InlineTokens("** x** a__b__c ~~ y~~").Count==0);
        check("owners.inline.CommonMark punctuation, whitespace and intraword underscore",
            MarkdownPlainText.Convert("a*\"b\"* a_é_b") == "a*\"b\"* a_é_b" &&
            Live.InlineTokens("* x* a*“b”*").Count==0 && Live.InlineTokens("(“*x*”)").Count==1);
        var tokens=Live.InlineTokens("==` a==b `==");
        check("owners.inline.highlight-and-code",tokens.Count==2&&tokens[0].Kind==Live.InlineTokenKind.Highlight&&tokens[0].End==12&&
            tokens[1].Kind==Live.InlineTokenKind.Code&&tokens[1].BodyStart==4&&tokens[1].BodyEnd==8);
        const string link="[label](a(b)*c*d)";
        tokens=Live.InlineTokens(link);
        check("owners.inline.link-skips-target",tokens.Count==1&&tokens[0].Kind==Live.InlineTokenKind.Link&&
            link.Substring(tokens[0].TargetStart,tokens[0].TargetEnd-tokens[0].TargetStart)=="a(b)*c*d");
        tokens=Live.InlineTokens("<span title=\">*x*\">y</span> <u@host.example> $x$");
        check("owners.inline.html-autolink-math",tokens.Count==3&&tokens[0].Kind==Live.InlineTokenKind.Html&&
            tokens[1].Kind==Live.InlineTokenKind.Autolink&&tokens[2].Kind==Live.InlineTokenKind.Math);
        foreach(string triple in new[]{"***hello***","___hello___"}){
            tokens=Live.InlineTokens(triple);
            check("owners.inline.triple-"+triple,tokens.Count==2&&
                InlineRange(tokens[0],Live.InlineTokenKind.Emphasis,0,11,1,10)&&
                InlineRange(tokens[1],Live.InlineTokenKind.Strong,1,10,3,8)&&MarkdownPlainText.ConvertInline(triple)=="hello"&&
                HtmlExporter.Convert(triple,null,null).Contains("<em><strong>hello</strong></em>"));
            var preview=Live.ParseInlineText(triple,false);
            check("owners.inline.triple-preview-"+triple,preview.Styles.Count==2&&
                preview.Styles[0].Style==Live.Style.Bold&&preview.Styles[0].Start==3&&preview.Styles[0].Length==5&&
                preview.Styles[1].Style==Live.Style.Italic&&preview.Styles[1].Start==1&&preview.Styles[1].Length==9&&
                preview.Replacements.Count==4&&preview.Replacements[0].Start==0&&preview.Replacements[0].Length==1&&
                preview.Replacements[1].Start==1&&preview.Replacements[1].Length==2&&
                preview.Replacements[2].Start==8&&preview.Replacements[2].Length==2&&
                preview.Replacements[3].Start==10&&preview.Replacements[3].Length==1);
        }
        tokens=Live.InlineTokens("**foo *bar***");
        check("owners.inline.triple-shared-close",tokens.Count==2&&
            InlineRange(tokens[0],Live.InlineTokenKind.Strong,0,13,2,11)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Emphasis,6,11,7,10));
        tokens=Live.InlineTokens("***foo* bar**");
        check("owners.inline.triple-shared-open",tokens.Count==2&&
            InlineRange(tokens[0],Live.InlineTokenKind.Strong,0,13,2,11)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Emphasis,2,7,3,6));
        check("owners.inline.no-pair-across-table-cell",Live.InlineTokens("***a | b***",table:true).Count==0);
        check("owners.inline.ambidextrous-run",MarkdownPlainText.ConvertInline("*a**b*")=="a**b");

        var inlineReferences=new ReferenceTable();
        inlineReferences.Links.Add("a *b","https://example.com");
        inlineReferences.Links.Add("a **b","https://example.com");
        inlineReferences.Links.Add("a *b*","https://example.com");
        inlineReferences.Links.Add("id","https://example.com");
        CheckReferenceFallback(check,inlineReferences);
        CheckReferenceImages(check);
        foreach(string label in new[]{"[a *b] c*","[a *b][id] c*","[a *b](url) c*","*a [b*](url)"}){
            tokens=Live.InlineTokens(label,references:inlineReferences);
            check("owners.inline.link-delimiter-isolation-"+label,tokens.Count==1&&
                (tokens[0].Kind==Live.InlineTokenKind.Reference||tokens[0].Kind==Live.InlineTokenKind.Link));
        }
        tokens=Live.InlineTokens("**outer [a **b] c**",references:inlineReferences);
        check("owners.inline.shortcut-restores-outer",tokens.Count==2&&
            InlineRange(tokens[0],Live.InlineTokenKind.Strong,0,19,2,17)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Reference,8,15,9,14));
        tokens=Live.InlineTokens("[a *b*]",references:inlineReferences);
        check("owners.inline.shortcut-keeps-label-emphasis",tokens.Count==2&&
            InlineRange(tokens[0],Live.InlineTokenKind.Reference,0,7,1,6)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Emphasis,3,6,4,5));

        const string nestedImage="![Report [draft]](chart.png)";
        tokens=Live.InlineTokens(nestedImage);
        var nestedImagePreview=Live.ParseInlineText(nestedImage,false);
        check("s8-06.balanced-image-label",tokens.Count==1&&
            InlineRange(tokens[0],Live.InlineTokenKind.Image,0,nestedImage.Length,2,16)&&
            nestedImagePreview.Replacements.Count==1&&nestedImagePreview.Replacements[0].Kind==Live.ReplacementKind.Image&&
            nestedImagePreview.Replacements[0].Label=="Report [draft]"&&nestedImagePreview.Replacements[0].Source=="chart.png");
        tokens=Live.InlineTokens("[![Report [draft]](chart.png)](url)");
        check("s8-06.nested-image-in-link",tokens.Count==2&&tokens[0].Kind==Live.InlineTokenKind.Link&&tokens[1].Kind==Live.InlineTokenKind.Image);
        tokens=Live.InlineTokens("![a \\[b\\]](x.png)");
        check("s8-06.escaped-image-brackets",tokens.Count==1&&tokens[0].Kind==Live.InlineTokenKind.Image);
        tokens=Live.InlineTokens("![a [b](x.png)");
        check("s8-06.unbalanced-image-brackets",tokens.Count==0||tokens[0].Kind!=Live.InlineTokenKind.Image);
        const string pictureFallback="<picture>*fallback*</picture>";
        tokens=Live.InlineTokens(pictureFallback);
        check("owners.inline.picture-fallback",tokens.Count==3&&
            InlineRange(tokens[0],Live.InlineTokenKind.HtmlLiteral,0,9,9,9)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Emphasis,9,19,10,18)&&
            InlineRange(tokens[2],Live.InlineTokenKind.HtmlLiteral,19,pictureFallback.Length,pictureFallback.Length,pictureFallback.Length));
        const string picture="<picture><img src=photo.png></picture>";
        tokens=Live.InlineTokens(picture);
        var picturePreview=Live.ParseInlineText(picture,false);
        check("owners.inline.picture-with-image",tokens.Count==1&&tokens[0].Kind==Live.InlineTokenKind.Html&&tokens[0].End==picture.Length&&
            picturePreview.Replacements.Count==1&&picturePreview.Replacements[0].Kind==Live.ReplacementKind.Image&&picturePreview.Replacements[0].Length==picture.Length);
        tokens=Live.InlineTokens("<b>*a</b> b* *c*");
        check("owners.inline.crossing-html-is-not-returned",tokens.Count==2&&
            InlineRange(tokens[0],Live.InlineTokenKind.Html,0,9,3,5)&&
            InlineRange(tokens[1],Live.InlineTokenKind.Emphasis,13,16,14,15));
        Live.StepBlock(new[]{"$$x+1$$"},0,0,new Live.BlockState(),out block);
        string math;
        check("owners.block.display-math",Live.TryOneLineMath(block,out math)&&math=="x+1");
        foreach(string prior in new[]{"[TOC]","<div>hello</div>","<hr>","$$x+1$$"}){
            string[] lines={prior,"---"};
            state=Live.StepBlock(lines,0,0,new Live.BlockState(),out block);
            bool notHeading=!state.Setext;
            Live.StepBlock(lines,1,0,state,out block);
            check("r8-05.block-rule-after-"+prior,notHeading&&block.IsThematicBreak);
        }
        string[] lazyRule={"> quoted","lazy line","---"};
        state=Live.StepBlock(lazyRule,0,0,new Live.BlockState(),out block);
        state=Live.StepBlock(lazyRule,1,0,state,out block);
        bool lazyNotHeading=state.Quote>0&&!state.Setext;
        Live.StepBlock(lazyRule,2,0,state,out block);
        check("r8-05.lazy-quote-rule",lazyNotHeading&&block.IsThematicBreak);
        string[] tocList={"- Plan","  [TOC]"};
        state=Live.StepBlock(tocList,0,0,new Live.BlockState(),out block);
        Live.StepBlock(tocList,1,0,state,out block);
        check("s8-08.item-toc-is-literal",block.After.List!=null&&!block.IsToc);
        Live.HeadingRange nestedTitle;
        foreach(string headingText in new[]{"- >  # Heading","- >   # Heading","- >    # Heading"})
            check("r8-20.item-quote-heading-"+headingText,Live.TryHeadingLine(headingText,out nestedTitle)&&nestedTitle.Level==1&&nestedTitle.Body(headingText)=="Heading");
        check("r8-20.item-quote-heading-too-indented",!Live.TryHeadingLine("- >     # Heading",out nestedTitle));
        InlineHtml.Tag pre;
        check("owners.block.raw-pre",InlineHtml.SingleLineBlock("<pre>\\</pre>",out pre)&&pre.End==5&&pre.CloseStart==6&&pre.CloseEnd==12);
        string[,] rawPreCases={
            {"<pre><b>raw</b></pre>","<b>raw</b>"},
            {"<pre>C:\\</pre>","C:\\"},
            {"<pre>a < b</pre>","a < b"},
            {"  <PRE class=code>raw <x>\\</PrE> \t","raw <x>\\"}
        };
        for(int i=0;i<rawPreCases.GetLength(0);i++){
            string source=rawPreCases[i,0],body=rawPreCases[i,1];
            bool parsed=InlineHtml.SingleLineBlock(source,out pre);
            check("r26-07.raw-pre-owner-"+i,parsed&&pre.Name=="pre"&&source.Substring(pre.End,pre.CloseStart-pre.End)==body);
            var document=new ICSharpCode.AvalonEdit.Document.TextDocument(source);
            check("r26-07.raw-pre-text-"+i,MarkdownPlainText.Convert(source)==body&&
                MarkdownPlainText.ConvertSelection(document,source.IndexOf(body,StringComparison.Ordinal),body.Length,false)==body);
            check("r26-07.raw-pre-code-"+i,MarkdownPlainText.IsBlockCodeAt(document,source.IndexOf(body,StringComparison.Ordinal)));
        }
        check("r26-07.raw-pre-boundaries",!InlineHtml.SingleLineBlock("<pre>x</pre> tail",out pre)&&
            !InlineHtml.SingleLineBlock("<pre>x</pre> </pre>",out pre)&&!InlineHtml.SingleLineBlock("<pre>x\ny</pre>",out pre)&&
            !InlineHtml.SingleLineBlock("<pre>x</prex>",out pre)&&InlineHtml.SingleLineBlock("<div><b>x</b></div>",out pre)&&pre.Name=="div");
        int fmLine,fmOffset;
        check("owners.block.front-matter",Live.TryFrontMatterRange("---\r\n```\r\n...\r\nbody",out fmLine,out fmOffset)&&fmLine==3&&fmOffset==15);
        string[] notes={"[^n]: first","    next","\tagain","   stop","    outside"};
        Live.StepBlock(notes,0,0,new Live.BlockState(),out block);
        ReferenceTable.FootnoteBodyRange range;
        check("owners.block.footnote-range",ReferenceTable.TryFootnoteBodyRange(notes,0,block,out range)&&range.FirstStart==6&&range.EndLineExclusive==3&&
            ReferenceTable.FootnoteContinuationStart(notes[1])==4&&ReferenceTable.FootnoteContinuationStart(notes[2])==1);
        const string definition="[id]: <a b> (title)";
        MarkdownPlainText.TargetRange target;
        bool note;int idStart,idEnd,colon,bodyStart,end;
        bool valid=MarkdownPlainText.DefinitionAt(definition,0,out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target);
        string address,title;
        MarkdownPlainText.TargetParts(definition,target,out address,out title);
        check("owners.definition.angle-and-paren-title",valid&&!note&&target.Angle&&address=="a b"&&title=="title"&&end==11);
        MarkdownPlainText.TargetParts("target (title)",0,14,out address,out title);
        check("owners.definition.target-parts-paren-title",address=="target"&&title=="title");
        check("owners.path.drive-root",Live.DocumentBaseFolder(@"C:\note.md")==@"C:\"&&Live.DocumentBaseFolder(@"C:\a\..\note.md")==@"C:\");
    }
}
public partial class MainWindow {
    // --md2txt-probe <outDir>: compares MarkdownPlainText.Convert with the FlowDocument oracle
    // ReadableText(Markdown.Parse(...)). Generated text only; no external files are read.
    internal static int VerifyMarkdownPlainText(string outDir){
        string reportPath=null;var report=new StringBuilder();
        try{
            outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
            reportPath=Path.Combine(outDir,"md2txt-probe.txt");
            if(System.Windows.Application.Current==null)new System.Windows.Application {ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
            report.Append("# md2txt-probe\n\n");
            int passed=0,failed=0;
            Action<string,string> check=delegate(string name,string markdown){
                string expected,actual;
                try{expected=ReadableText(Markdown.Parse(markdown,16,"Malgun Gothic",Brushes.Black,false,""));}
                catch(Exception ex){failed++;report.Append("FAIL ").Append(name).Append(" [oracle threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append("]\n");return;}
                try{actual=MarkdownPlainText.Convert(markdown);}
                catch(Exception ex){failed++;report.Append("FAIL ").Append(name).Append(" [converter threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append("]\n");return;}
                if(String.Equals(expected,actual,StringComparison.Ordinal)){passed++;report.Append("PASS ").Append(name).Append('\n');return;}
                failed++;int at=0;
                while(at<expected.Length&&at<actual.Length&&expected[at]==actual[at])at++;
                report.Append("FAIL ").Append(name).Append(" [first difference at ").Append(at).Append(", lengths ").Append(expected.Length).Append('/').Append(actual.Length).Append("]\n");
                report.Append("  oracle: ").Append(Md2TxtEscape(Md2TxtSnippet(expected,at))).Append('\n');
                report.Append("  actual: ").Append(Md2TxtEscape(Md2TxtSnippet(actual,at))).Append('\n');
            };
            MarkdownOwnerProbe.Run(delegate(string name,bool ok){
                if(ok)passed++;else failed++;
                report.Append(ok?"PASS ":"FAIL ").Append(name).Append('\n');
            });
            Action<string,bool> assertTxt=delegate(string name,bool ok){
                if(ok)passed++;else failed++;
                report.Append(ok?"PASS ":"FAIL ").Append(name).Append('\n');
            };
            string[] literals={"$$x$$","$$\r\nx\r\n$$","$x$", "```math\nx\n```", "&amp; &#36; \\$$x$$", " \t",new string('a',256*1024)+"\n$$x$$"};
            for(int l=0;l<literals.Length;l++){
                string original=Canonical(literals[l]);
                assertTxt("s7-02.literal-round-trip-"+l,MarkdownPlainText.Convert(LiteralMarkdown(literals[l]))==original&&
                    MarkdownPlainText.Convert(FullLiteralMarkdown(literals[l]))==original);
            }
            assertTxt("s7-02.inline-math-protected",LiteralMarkdown("$x$")=="&#36;x&#36;");
            const string literalMath="$\\{a\\} \\|x\\| 100\\% &amp; :smile:$";
            assertTxt("r8-inline-math-literal",MarkdownPlainText.ConvertInline(literalMath)==literalMath);
            assertTxt("s8-escaped-punctuation-flanking",MarkdownPlainText.ConvertInline("word*\\!*")=="word*!*");
            string longFootnote="[^n]: "+new string('a',9000)+" **first**\n    "+new string('b',9000)+" **second**";
            string longFootnoteText=MarkdownPlainText.Convert(longFootnote);
            assertTxt("r8-long-footnote-inline",longFootnoteText.Contains(" first\n")&&longFootnoteText.EndsWith(" second",StringComparison.Ordinal));
            string longRefTarget="https://example.com/"+new string('a',16300);
            string longRefLine=new string('x',100)+" **bold** [link][r]";
            string longRefText=MarkdownPlainText.Convert(longRefLine+"\n\n[r]: "+longRefTarget);
            assertTxt("r8-long-reference-inline",longRefText.StartsWith(new string('x',100)+" bold link",StringComparison.Ordinal)&&!longRefText.Contains("**"));
            string longRefNote="[^n]: "+new string('x',9000)+" **bold** [link][r]\n    "+new string('z',9000)+" **second**\n\n[r]: "+longRefTarget;
            string longRefNoteText=MarkdownPlainText.Convert(longRefNote);
            assertTxt("r8-long-reference-multiline",longRefNoteText.Contains(" bold link\n")&&longRefNoteText.Contains(" second")&&!longRefNoteText.Contains("**"));
            var limitRefs=new ReferenceTable();limitRefs.Links.Add("r",longRefTarget);
            var limitParts=MarkdownPlainText.PrepareInline(longRefLine+"\n"+new string('z',MarkdownLivePreview.ParseLimit)+" **literal**",limitRefs);
            assertTxt("r8-long-reference-source-line-limit",limitParts.Length==2&&limitParts[0].Value.Length<=limitParts[0].Limit&&limitParts[1].Value.Length>limitParts[1].Limit);
            assertTxt("s7-02.literal-caret",FullLiteralMarkdownPrefixLength("$$x$$",2)==10&&FullLiteralMarkdownPrefixLength(" \t",2)==9);
            foreach(string nonList in new[]{"1234567890. x","١. x","1."}){
                assertTxt("txt.non-list-literal-"+nonList,FullLiteralMarkdownLine(nonList)==nonList);
            }
            assertTxt("txt.ordered-literal",FullLiteralMarkdownLine("1. x")=="1&#46; x");
            assertTxt("txt.lazy-quote-toc",MarkdownPlainText.Convert("# title\n\n> body\n[TOC]")=="title\n\nbody\n[TOC]");
            assertTxt("n29-09.indented-lazy-quote",MarkdownPlainText.Convert("> a\n    b")=="a\nb");
            assertTxt("txt.quote-depth",MarkdownPlainText.Convert(">>>>>>> text")=="> text");
            assertTxt("txt.table-fence-priority",MarkdownPlainText.Convert("a | b\n--- | ---\n~~~x|y\nraw\n~~~")=="a\tb\nraw");
            assertTxt("txt.table-empty-edge",MarkdownPlainText.Cells("| |").Length==1&&MarkdownPlainText.Cells("|").Length==0);
            assertTxt("txt.html-table",MarkdownPlainText.Convert("<table>\n<tr>\n<td>a</td><td>b</td>\n</tr>\n</table>")=="a\tb");
            const string htmlTable="<table><tr><td>a</td><td>b</td></tr></table>";
            assertTxt("txt.quoted-html-table-literal",MarkdownPlainText.Convert("> "+htmlTable)==htmlTable);
            assertTxt("txt.item-quoted-html-table-literal",MarkdownPlainText.Convert("- > "+htmlTable)=="- "+htmlTable);
            string preLiteral="<pre>\\</pre>";
            var preSelection=new ICSharpCode.AvalonEdit.Document.TextDocument(preLiteral);
            assertTxt("txt.raw-pre-close",MarkdownPlainText.Convert(preLiteral)=="\\"&&MarkdownPlainText.ConvertSelection(preSelection,5,1,false)=="\\");
            foreach(string notStyled in new[]{"* x*","**x **","~~ x~~","a__b__c","==x ===","<span bad<x>body</span>"})
                assertTxt("txt.literal-inline-"+notStyled,MarkdownPlainText.ConvertInline(notStyled)==notStyled);
            var references=new ReferenceTable();references.Links.Add("id","target");
            const string referenceCode="``[id]` [id]``";
            assertTxt("txt.reference-matching-backticks",MarkdownPlainText.ExpandReferences(referenceCode+" [id]",references)==referenceCode+" [id](target)");
            var nestedReferences=new ReferenceTable();nestedReferences.Links.Add("1","https://example.com");
            assertTxt("r10-10.nested-reference-expand",MarkdownPlainText.ExpandReferences("See [[1]]",nestedReferences)=="See [[1](https://example.com)]"&&
                MarkdownPlainText.Convert("See [[1]]\n\n[1]: https://example.com").StartsWith("See [1]",StringComparison.Ordinal));
            assertTxt("r21-reference-image.missing-with-inner-link",MarkdownPlainText.ExpandReferences("![a [1]][missing]",nestedReferences)=="![a [1](https://example.com)][missing]"&&
                MarkdownPlainText.Convert("![a [1]][missing]\n\n[1]: https://example.com")=="![a 1][missing]\n");
            foreach(string prefix in new[]{"1234567890. ","[x] "}){
                var selection=new ICSharpCode.AvalonEdit.Document.TextDocument(prefix+"body");
                assertTxt("txt.selection-non-prefix-"+prefix,MarkdownPlainText.ConvertSelection(selection,prefix.Length,4,true)=="body");
            }
            const string nestedHeading="- > # Heading";
            var nestedHeadingDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(nestedHeading);
            var headingAtStart=MarkdownPlainText.ClassifySelection(nestedHeadingDoc,6,7,true);
            var headingInside=MarkdownPlainText.ClassifySelection(nestedHeadingDoc,7,6,true);
            assertTxt("txt.selection-item-quote-heading-prefix",headingAtStart.Count==1&&headingAtStart[0].Text==nestedHeading&&
                MarkdownClipboard.LiveSelection(nestedHeadingDoc,6,7,true)==nestedHeading&&
                MarkdownPlainText.ConvertSelection(nestedHeadingDoc,6,7,true)=="- Heading");
            var partialBoldDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("**bold** tail");
            assertTxt("r48.partial-emphasis-readable-copy",MarkdownPlainText.ConvertSelection(partialBoldDoc,3,10,true)=="old tail");
            var raggedTableDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("| Name |\n| --- |\n| Ada | Internal note |");
            string raggedCopied=MarkdownPlainText.ConvertSelection(raggedTableDoc,0,raggedTableDoc.TextLength,true);
            assertTxt("r48.table-copy-excludes-extra-body-columns",raggedCopied.Contains("Ada")&&!raggedCopied.Contains("Internal note"));
            var bigPlain=new StringBuilder(300*1024);
            for(int b=0;b<4500;b++)bigPlain.Append("Plain prose line [note ").Append(b).Append("] without markdown\n");
            bigPlain.Append("# heading line\n");
            string bigPlainText=bigPlain.ToString();
            string bigMinimal=LiteralMarkdown(bigPlainText);
            assertTxt("r48.minimal-literal-over-256kb-keeps-plain-lines",bigMinimal.Contains("[note 0]")&&!bigMinimal.Contains("&#91;note 0&#93;")&&
                Canonical(MarkdownPlainText.Convert(bigMinimal))==Canonical(bigPlainText));
            string crossLine="Plain [note]\n\nTitle line\n===\n\nTail [keep]";
            string crossMinimal=LiteralMarkdown(crossLine);
            assertTxt("r48.minimal-literal-cross-line-refines-locally",crossMinimal.Contains("Plain [note]")&&crossMinimal.Contains("Tail [keep]")&&
                Canonical(MarkdownPlainText.Convert(crossMinimal))==Canonical(crossLine));
            assertTxt("txt.selection-item-quote-heading-interior",headingInside.Count==1&&headingInside[0].Text=="eading"&&
                MarkdownClipboard.LiveSelection(nestedHeadingDoc,7,6,true)=="eading");
            var pipeDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("a | b\n--- | ---\na\\|b | c");
            int pipeStart=pipeDoc.GetLineByNumber(3).Offset+2;
            var pipeSelection=MarkdownPlainText.ClassifySelection(pipeDoc,pipeStart,2,false);
            assertTxt("txt.selection-escaped-pipe",pipeSelection.Count==1&&pipeSelection[0].Kind==MarkdownPlainText.SelectionSegmentKind.InlineMarkdown&&pipeSelection[0].Text=="|b");

            string n5Text="Intro\n\n```js\nconst a = 1;\nconst b = 2;\n```";
            var n5Editor=new SourceEditor {Text=n5Text};
            using(var n5Session=Live.Attach(n5Editor,new Live.Settings {Family="Malgun Gothic",FontSize=16,LinePercent=150})){
                int n5PartialLen="Intro\n\n```js\nconst a = 1;".Length;
                string n5CopyExt=MarkdownClipboard.LiveSelection(n5Editor.Document,0,n5PartialLen,true);
                string n5CopyNoExt=MarkdownClipboard.LiveSelection(n5Editor.Document,0,n5PartialLen,false);
                string n5Expected="Intro\n\n```js\nconst a = 1;\n```";
                string n5Full=MarkdownClipboard.LiveSelection(n5Editor.Document,0,n5Text.Length,true);
                int n5BodyStart=n5Text.IndexOf("const a = 1;",StringComparison.Ordinal);
                int n5BodyLen="const a = 1;\nconst b = 2;".Length;
                string n5Body=MarkdownClipboard.LiveSelection(n5Editor.Document,n5BodyStart,n5BodyLen,false);
                assertTxt("n5.para-to-mid-code-closes-fence",
                    n5CopyExt==n5Expected&&n5CopyNoExt==n5Expected&&n5Full==n5Text&&n5Body=="const a = 1;\nconst b = 2;");
            }
            string n5ListText="- item\n\n```js\nconst a = 1;\n```";
            var n5ListEditor=new SourceEditor {Text=n5ListText};
            using(var n5ListSession=Live.Attach(n5ListEditor,new Live.Settings {Family="Malgun Gothic",FontSize=16,LinePercent=150})){
                bool n5ListFlag;
                int n5ListStart=n5ListText.IndexOf("item",StringComparison.Ordinal);
                int n5ListEnd=n5ListText.IndexOf("const a = 1;",StringComparison.Ordinal)+"const a = 1;".Length;
                string n5ListCopy=MarkdownClipboard.LiveSelection(n5ListEditor.Document,n5ListStart,n5ListEnd-n5ListStart,true,out n5ListFlag);
                assertTxt("n5.list-to-mid-code-preserves-startsWithList",
                    n5ListFlag&&n5ListCopy=="- item\n\n```js\nconst a = 1;\n```");
            }

            string n123Id,n123Body;bool n123Note;
            assertTxt("n123.leading-tab-not-ref-definition",
                MarkdownPlainText.DefinitionStart("\t[TODO]: done")==0&&
                !MarkdownPlainText.TryDefinition("\t[TODO]: https://example.com",out n123Id,out n123Body,out n123Note)&&
                MarkdownPlainText.Convert("\t[TODO]: https://example.com").Contains("[TODO]: https://example.com"));

            var n124PathDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("C:\\Users\\Hasu\\notes.md");
            string n124PathCopy=MarkdownPlainText.ConvertSelection(n124PathDoc,0,"C:\\Users\\".Length,true);
            var n124TagDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("Hello\n**# Tag** and more");
            string n124TagPartial=MarkdownPlainText.ConvertSelection(n124TagDoc,0,"Hello\n**# Tag".Length,true);
            string n124TagWhole=MarkdownPlainText.ConvertSelection(n124TagDoc,0,"Hello\n**# Tag**".Length,true);
            assertTxt("n124.partial-trailing-backslash-and-repaired-last-line",
                n124PathCopy=="C:\\Users\\"&&n124TagPartial=="Hello\n# Tag"&&n124TagWhole=="Hello\n# Tag");
            string[,] exportBlocks={
                {"r6-reference-prose","[Note]: this is important\n\n[Note]","[Note]: this is important\n\n[Note]"},
                {"r6-quoted-toc","> [TOC]","[TOC]"},
                {"n29-08-list-fence-carry","1. First\n\n   ```js\n   x = 1;\n   ```\n\n1. Second","1. First\n\n   x = 1;\n\n2. Second"},
                {"n29-08-list-fence-outside","1. First\n\n```js\nx = 1;\n```\n\n1. Second","1. First\n\nx = 1;\n\n1. Second"},
                {"n29-08-list-math-carry","1. First\n\n   $$\n   x\n   $$\n\n1. Second","1. First\n\n   x\n\n2. Second"},
                {"r6-list-table-carry","1. a\n| h |\n| --- |\n1. b","1. a\nh\n2. b"},
                {"r6-list-table-gap","1. a\n\n| h |\n| --- |\n1. b","1. a\n\nh\n1. b"},
                {"list-html-table-carry","1. a\n<table><tr><td>x</td></tr></table>\n1. b","1. a\nx\n2. b"},
                {"list-html-table-gap","1. a\n\n<table><tr><td>x</td></tr></table>\n1. b","1. a\n\nx\n1. b"},
                {"r6-list-table-nested-carry","1. a\n   1. b\n   | h |\n   | --- |\n   | v |\n   1. c\n1. d","1. a\n  1. b\nh\nv\n  2. c\n2. d"},
                {"r28-list-source-number-after-blank","1. 첫째\n2. 둘째\n\n9. 셋째","1. 첫째\n2. 둘째\n\n3. 셋째"},
                {"r28-nested-list-owns-table-and-quote","1. a\n   1. b\n\n      | h |\n      | --- |\n      > note\n   9. c\n9. d","1. a\n  1. b\n\nh\nnote\n  2. c\n2. d"},
                {"r28-numbering-does-not-cross-quote"," > 5. in quote\n9. outside","5. in quote\n9. outside"},
                {"r28-pre-expiry-resumes-heading","<pre>\n"+String.Concat(System.Linq.Enumerable.Repeat("raw\n",MarkdownLivePreview.HtmlLineLimit))+"after\n===",String.Concat(System.Linq.Enumerable.Repeat("raw\n",MarkdownLivePreview.HtmlLineLimit))+"after"}
            };
            for(int f=0;f<exportBlocks.GetLength(0);f++){
                string actual=MarkdownPlainText.Convert(exportBlocks[f,1]);
                bool ok=actual==exportBlocks[f,2];
                if(ok)passed++;else failed++;
                report.Append(ok?"PASS ":"FAIL ").Append(exportBlocks[f,0]).Append("-output [").Append(Md2TxtEscape(actual)).Append("]\n");
            }
            // Headings.
            check("atx-h1","# 제목");
            check("atx-h6","###### 여섯");
            check("atx-trailing-hashes","### 제목 ###");
            check("atx-seven-hashes","####### seven");
            check("atx-no-space","#nospace");
            check("atx-tab","##\t탭 제목");
            check("atx-empty","## ");
            check("setext-h1","제목\n===");
            check("setext-h2","제목\n---");
            check("setext-guard-list","- 항목\n---");
            check("setext-vs-rule","본문\n---\n본문");
            string[,] blockForms={
                {"r4-rule-indentation","\t---\n\n　---\n\n- - -","\t---\n\n　---\n"},
                {"r4-setext-long-number","1234567890. a\n===","1234567890. a"},
                {"r4-setext-unicode-number","١. a\n===","١. a"},
                {"r4-setext-trim-indentation","   Indented\n===","Indented"},
                {"r4-setext-consecutive","a\n===\n--\n===","a\n--"}
            };
            for(int f=0;f<blockForms.GetLength(0);f++){
                check(blockForms[f,0],blockForms[f,1]);
                string actual=MarkdownPlainText.Convert(blockForms[f,1]);
                bool ok=actual==blockForms[f,2];
                if(ok)passed++;else failed++;
                report.Append(ok?"PASS ":"FAIL ").Append(blockForms[f,0]).Append("-output [").Append(Md2TxtEscape(actual)).Append("]\n");
            }
            var setextToc=ScanTocEntries("a\r\n===\r\n--\r\n===");
            bool tocOk=setextToc.Count==2&&setextToc[0].Title=="a"&&setextToc[0].Offset==0&&setextToc[0].Level==1&&
                setextToc[1].Title=="--"&&setextToc[1].Offset==8&&setextToc[1].Level==1;
            if(tocOk)passed++;else failed++;
            report.Append(tocOk?"PASS ":"FAIL ").Append("r4-consecutive-setext-toc (count ").Append(setextToc.Count).Append(")\n");
            string adjacentRules=MarkdownPlainText.Convert("> quote text\n---\n---\n***\n---");
            if(adjacentRules=="quote text"){passed++;report.Append("PASS setext-guard-quote-and-rules-output\n");}
            else{failed++;report.Append("FAIL setext-guard-quote-and-rules-output [").Append(Md2TxtEscape(adjacentRules)).Append("]\n");}
            check("heading-entity","# A &amp; B");
            // Emphasis and strike.
            check("bold","**굵게**");
            check("bold-underscore","__굵게__");
            check("italic","*기울임*");
            check("italic-underscore","_기울임_");
            check("strike","~~취소~~");
            check("snake-case","snake_case_name");
            check("star-in-word","foo*bar*baz");
            check("unclosed-bold","**닫히지 않음");
            check("unclosed-italic","a *b");
            check("triple-star","***둘 다***");
            check("four-stars","****");
            check("nested-bold-italic","**굵게 *기울임* 끝**");
            check("emphasis-entity","*&amp;*");
            check("bold-across-lines-footnote","[^1]: **강조\n    계속**");
            assertTxt("bold-across-lines-footnote-output",MarkdownPlainText.Convert("[^1]: **강조\n    계속**")=="1. 강조\n계속");
            // Inline code.
            check("code","`코드`");
            check("code-double","`` a ` b ``");
            check("code-space","` a `");
            check("code-tick-only","`` ` ``");
            check("code-entity","`&amp;`");
            check("code-unclosed","`코드");
            string[,] codeEscapes={
                {"Use `C:\\Users\\` and \\*text\\*", "Use C:\\Users\\ and *text*"},
                {"Use `` a\\`b\\ `` here", "Use a\\`b\\ here"},
                {"Keep \\`literal and `unclosed\\*", "Keep `literal and `unclosed*"},
                {"**`a\\*b\\`**", "a\\*b\\"},
                {"`\uFDD0\uE020 \\`", "\uFDD0\uE020 \\"},
                {"<code>C:\\</code> <tt>\\*</tt> <samp>\\&amp;</samp> <var>\\_</var>", "C:\\ \\* \\& \\_"},
                {"<pre>C:\\</pre>", "C:\\"},
                {"Before <pre>\\* &amp; C:\\</pre> after", "Before \\* &amp; C:\\ after"},
                {"[link `a](https://example.com) `b\\*c`", "link `a b\\*c"}
            };
            for(int c=0;c<codeEscapes.GetLength(0);c++){
                string input=codeEscapes[c,0],expected=codeEscapes[c,1];
                check("inline-code-escape-print-parity-"+c,input);
                string actual=MarkdownPlainText.Convert(input);
                if(actual==expected){passed++;report.Append("PASS inline-code-escape-output-").Append(c).Append('\n');}
                else{failed++;report.Append("FAIL inline-code-escape-output-").Append(c).Append(" [").Append(Md2TxtEscape(actual)).Append("]\n");}
            }
            // Links and images.
            check("link","[텍스트](https://example.com/a)");
            check("link-empty-url","[a]()");
            assertTxt("link-empty-url-output",MarkdownPlainText.Convert("[a]()")=="a");
            check("link-in-heading","## [링크](https://example.com)");
            check("image-relative","![대체](img.png)");
            check("image-empty-alt","![](img.png)");
            check("image-marked-alt","![*a* _b_](x.png)");
            // Inline HTML.
            check("span","<span style=\"color:red\">빨강</span>");
            check("span-nested","<span a><span b>x</span></span>");
            check("span-unclosed","<span a>닫히지 않음");
            check("font","<font color=red>글자</font>");
            // R2-21 / G05-N1: HTML attributes keep literal backslashes while decoding entities without leaking escape sentinels.
            foreach(string tipTag in new[]{"abbr","dfn","time"}){
                string key=tipTag=="time"?"datetime":"title";
                var tipDoc=Markdown.Parse("<"+tipTag+" "+key+"=\"a\\*b &amp; c\">x</"+tipTag+">",16,"Malgun Gothic",Brushes.Black,false,"");
                var tipParagraph=tipDoc.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
                var tip=tipParagraph==null?null:tipParagraph.Inlines.FirstInline as System.Windows.Documents.Span;
                bool tipOk=tip!=null&&Object.Equals(tip.ToolTip,"a\\*b & c");
                if(tipOk)passed++;else failed++;
                report.Append(tipOk?"PASS ":"FAIL ").Append("html-tooltip-").Append(tipTag).Append('\n');
            }
            check("br","위<br>아래");
            check("br-space","위<br />아래");
            check("entities","&amp; &lt; &gt; &quot; &#65; &nbsp;");
            check("unknown-entity","&bogus; &copy;");
            check("lone-angle","a < b");
            // Backslashes stay literal.
            check("escaped-emphasis","\\*x\\*");
            check("backslash","a\\b");
            // Lists.
            check("list-bullets","- a\n- b");
            check("list-markers","- a\n+ b\n* c");
            check("list-ordered","1. a\n2. b");
            check("list-ordered-restart","3. a\n7. b");
            check("list-paren","1) a\n2) b");
            check("list-nested","- a\n  - b\n    1. c\n- d");
            check("list-task","- [ ] 할 일\n- [x] 끝난 일");
            check("list-task-ordered","1. [X] 확인");
            check("list-tab","- a\n\t- b");
            check("list-continuation","- a\n계속 줄\n- b");
            check("list-indented-continuation","- a\n   계속 줄");
            check("list-after-blank","- a\n\n- b");
            // An indented body line is the item's continuation: the list stays open, so the next deeper
            // marker nests under it (the print path, the live view and this converter read one rule).
            // The document with no heading marks and the one with them ("- ## ...") are both compared with the
            // oracle, and their output is pinned: an item's heading marks drop like a top-level heading's.
            string continuationPlain="본문 첫 줄입니다.\n\n- 목록 첫째 항목\n- 목록 안 2단계 제목\n  목록 안 본문 한 줄.\n  - 한 단계 들어간 목록 안 3단계 제목\n    더 들어간 목록 본문.\n    - 두 단계 들어간 4단계 제목\n      가장 깊은 목록 본문.\n1. 번호 목록 안 3단계 제목\n   번호 목록 본문.\n- [ ] 할 일 안 2단계 제목";
            check("list-continuation-nested",continuationPlain);
            string continuationShown=continuationPlain.Replace("- [ ] ","☐ ");
            if(String.Equals(MarkdownPlainText.Convert(continuationPlain),continuationShown,StringComparison.Ordinal)){passed++;report.Append("PASS list-continuation-nested-output\n");}
            else{failed++;report.Append("FAIL list-continuation-nested-output [").Append(Md2TxtEscape(MarkdownPlainText.Convert(continuationPlain))).Append("]\n");}
            string continuationHeadings="본문 첫 줄입니다.\n\n- 목록 첫째 항목\n- ## 목록 안 2단계 제목\n  목록 안 본문 한 줄.\n  - ### 한 단계 들어간 목록 안 3단계 제목\n    더 들어간 목록 본문.\n    - #### 두 단계 들어간 4단계 제목\n      가장 깊은 목록 본문.\n1. ### 번호 목록 안 3단계 제목\n   번호 목록 본문.\n- [ ] ## 할 일 안 2단계 제목";
            check("list-continuation-nested-headings",continuationHeadings);
            if(String.Equals(MarkdownPlainText.Convert(continuationHeadings),continuationShown,StringComparison.Ordinal)){passed++;report.Append("PASS list-continuation-nested-headings-output\n");}
            else{failed++;report.Append("FAIL list-continuation-nested-headings-output [").Append(Md2TxtEscape(MarkdownPlainText.Convert(continuationHeadings))).Append("]\n");}
            // A heading inside a list item or quote, each form on its own: oracle comparison plus the pinned text.
            string[,] headingForms={
                {"heading-in-list","- ## 목록 안 2단계 제목","- 목록 안 2단계 제목"},
                {"heading-in-list-closing-hashes","- ## 제목 ##","- 제목"},
                {"heading-in-list-keeps-text-hash","- ### C#","- C#"},
                {"heading-in-list-star-marker","* # 제목\n+ ###### 여섯","- 제목\n- 여섯"},
                {"heading-in-ordered","1. ### x","1. x"},
                {"heading-in-ordered-paren","1) ## a\n2) ## b","1. a\n2. b"},
                {"heading-in-task","- [ ] ## x\n- [x] ### y","☐ x\n☑ y"},
                {"heading-in-quote","> ## 인용 안 제목","인용 안 제목"},
                {"heading-in-quote-closing-hashes","> ### 제목 ###","제목"},
                {"heading-in-item-quote","- > ### x","- x"},
                {"heading-in-nested-list","- a\n  - #### x","- a\n  - x"},
                {"heading-in-nested-list-deeper","- a\n  - b\n    - ## x\n    - y","- a\n  - b\n    - x\n    - y"},
                {"heading-in-quote-list","> - ## x\n> - y","- x\n- y"},
                {"heading-in-list-with-body","- ## x\n  본문\n- y","- x\n  본문\n- y"},
                {"heading-in-list-not-heading-no-space","- ##x","- ##x"},
                {"heading-in-list-not-heading-seven","- ####### x","- ####### x"},
                {"heading-in-list-empty-bare","- ##","- "}
            };
            for(int f=0;f<headingForms.GetLength(0);f++){
                check(headingForms[f,0],headingForms[f,1]);
                string headingForm=MarkdownPlainText.Convert(headingForms[f,1]);
                if(String.Equals(headingForm,headingForms[f,2],StringComparison.Ordinal)){passed++;report.Append("PASS ").Append(headingForms[f,0]).Append("-output\n");}
                else{failed++;report.Append("FAIL ").Append(headingForms[f,0]).Append("-output [").Append(Md2TxtEscape(headingForm)).Append("]\n");}
            }
            check("heading-in-list-empty","- ## \n- b");
            check("list-continuation-deeper-marker","- a\n  b\n  - c\n    d\n  e\n  - f");
            check("list-continuation-ordered","1. a\n   b\n   - c\n2. d");
            check("list-continuation-after-blank","- a\n\n  b\n  - c");
            check("list-continuation-lazy-ends","- a\n b\n- c");
            // The writer's round trip keeps every line, indentation included, of the document with headings.
            string continuationDocument="본문 첫 줄입니다.\n\n- 목록 첫째 항목\n- ## 목록 안 2단계 제목\n  목록 안 본문 한 줄.\n  - ### 한 단계 들어간 목록 안 3단계 제목\n    더 들어간 목록 본문.\n    - #### 두 단계 들어간 4단계 제목\n      가장 깊은 목록 본문.\n1. ### 번호 목록 안 3단계 제목\n   번호 목록 본문.\n- [ ] ## 할 일 안 2단계 제목";
            try{
                string written=MarkdownWriter.Write(Markdown.Parse(continuationDocument,16,"Malgun Gothic",Brushes.Black,false,""));
                if(String.Equals(written,continuationDocument,StringComparison.Ordinal)){passed++;report.Append("PASS list-continuation-roundtrip\n");}
                else{failed++;report.Append("FAIL list-continuation-roundtrip [").Append(Md2TxtEscape(written)).Append("]\n");}
            }catch(Exception ex){failed++;report.Append("FAIL list-continuation-roundtrip [threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append("]\n");}
            // A quote line indented to an open item's content column is a quote inside that item: one quote
            // with the item's own "- > text" line, and the list stays open (the print path, the live view, the
            // HTML export and this converter read one rule). The reported document with its headings is compared
            // with the oracle below, and its print model, pinned text and the writer's round trip are checked too.
            check("list-quote-continuation","- > 목록 안 인용 3단계 제목\n  > 목록 안 인용 본문.\n\n> - 인용 안 목록 5단계 제목\n>   인용 안 목록 본문.");
            check("list-quote-continuation-ordered","1. > a\n   > b\n1. c");
            check("list-quote-continuation-plain-item","- a\n  > b\n- c");
            check("list-quote-continuation-nested","- x\n  - > a\n    > b\n  - c");
            check("list-quote-continuation-after-blank","- > a\n\n  > b");
            check("list-quote-column-zero-ends-list","- a\n> b\n- c");
            assertTxt("txt.item-to-document-quote-restarts-list",
                MarkdownPlainText.Convert("1. first\n   > item quote\n> outer quote\n1. second")=="1. first\nitem quote\nouter quote\n1. second");
            assertTxt("txt.item-quote-stops-at-next-quoted-item",
                MarkdownPlainText.Convert("1. first\n   > item quote\n1. > next quote\n   > same quote\n1. third")=="1. first\nitem quote\n2. next quote\nsame quote\n3. third");
            check("list-quote-under-content-column","1. a\n  > b");
            check("list-quote-holding-list-stays-quote","- a\n  > - b");
            // A setext heading ("b" over "===") indented to an open item's content column is a heading inside that item and the
            // list stays open: the numbers go on past it. Its underline at column 0 ends the list, as it always did.
            string[,] setextForms={
                {"list-setext-continuation-keeps-numbers","1. a\n   b\n   ===\n1. c","1. a\n   b\n2. c"},
                {"list-setext-h2-keeps-list","- a\n  b\n  ---\n- c","- a\n  b\n- c"},
                {"list-setext-underline-column-zero-ends-list","1. a\n   b\n===\n1. c","1. a\nb\n1. c"},
                {"list-setext-unindented-text-ends-list","1. a\nb\n===\n1. c","1. a\nb\n1. c"},
                // A nested item's underline sits at column 5, past the three columns a setext underline may be indented, so it is no
                // underline in any view: "===" stays text, the nested list goes on and the outer numbers go on past it (the oracle agrees).
                {"list-setext-nested-keeps-outer-numbers","1. a\n   - b\n     c\n     ===\n   - d\n1. e","1. a\n  - b\n     c\n     ===\n  - d\n2. e"},
                {"list-setext-after-blank","1. a\n\n   b\n   ===\n1. c","1. a\n\n   b\n2. c"}
            };
            for(int f=0;f<setextForms.GetLength(0);f++){
                check(setextForms[f,0],setextForms[f,1]);
                string setextForm=MarkdownPlainText.Convert(setextForms[f,1]);
                if(String.Equals(setextForm,setextForms[f,2],StringComparison.Ordinal)){passed++;report.Append("PASS ").Append(setextForms[f,0]).Append("-output\n");}
                else{failed++;report.Append("FAIL ").Append(setextForms[f,0]).Append("-output [").Append(Md2TxtEscape(setextForm)).Append("]\n");}
            }
            // A GitHub alert as the first quote line inside an item ("- > [!NOTE]" and "  > [!NOTE]" under a plain item) is an alert in the
            // item; the same marker on a line joined to an item's open quote is plain text of that quote.
            check("list-quote-alert-first-line","- > [!NOTE]\n  > 본문\n- c");
            check("list-quote-alert-continuation","- a\n  > [!NOTE]\n  > 본문\n- c");
            check("list-quote-alert-task","- [ ] > [!TIP]\n      > 본문\n- c");
            string alertJoined=MarkdownPlainText.Convert("- > x\n  > [!NOTE]\n  > y");
            check("list-quote-alert-joined-is-text","- > x\n  > [!NOTE]\n  > y");
            if(String.Equals(alertJoined,"- x\n[!NOTE]\ny",StringComparison.Ordinal)){passed++;report.Append("PASS list-quote-alert-joined-is-text-output\n");}
            else{failed++;report.Append("FAIL list-quote-alert-joined-is-text-output [").Append(Md2TxtEscape(alertJoined)).Append("]\n");}
            // A task item whose text is a quote: the second quote line joins the first.
            check("list-quote-task-second-line","- [ ] > a\n      > b\n- [x] c");
            // A backslash that ends a table cell is a literal backslash (the live view draws it); only a backslash at the end of the
            // source line is a hard break that drops, so the last cell of a row with no closing pipe loses it.
            check("table-cell-trailing-backslash","| 경로 | 설명 |\n| --- | --- |\n| C:\\Users\\ | 폴더 |");
            check("table-cell-trailing-backslash-open-row","| 경로 | 설명 |\n| --- | --- |\n| C:\\Users\\ | 폴더\\");
            string cellBackslash=MarkdownPlainText.Convert("| 경로 | 설명 |\n| --- | --- |\n| C:\\Users\\ | 폴더 |");
            if(cellBackslash.EndsWith("C:\\Users\\\t폴더",StringComparison.Ordinal)){passed++;report.Append("PASS table-cell-trailing-backslash-output\n");}
            else{failed++;report.Append("FAIL table-cell-trailing-backslash-output [").Append(Md2TxtEscape(cellBackslash)).Append("]\n");}
            string openRowBackslash=MarkdownPlainText.Convert("| 경로 | 설명 |\n| --- | --- |\n| C:\\Users\\ | 폴더\\");
            if(openRowBackslash.EndsWith("C:\\Users\\\t폴더",StringComparison.Ordinal)){passed++;report.Append("PASS table-cell-trailing-backslash-open-row-output\n");}
            else{failed++;report.Append("FAIL table-cell-trailing-backslash-open-row-output [").Append(Md2TxtEscape(openRowBackslash)).Append("]\n");}
            // The paragraph rule the cells follow: a backslash at the end of a line is a hard break and drops in every view.
            check("backslash-line-end-paragraph","끝 역슬래시 C:\\path\\\n다음 줄");
            string lineEndBackslash=MarkdownPlainText.Convert("끝 역슬래시 C:\\path\\\n다음 줄");
            if(String.Equals(lineEndBackslash,"끝 역슬래시 C:\\path\n다음 줄",StringComparison.Ordinal)){passed++;report.Append("PASS backslash-line-end-paragraph-output\n");}
            else{failed++;report.Append("FAIL backslash-line-end-paragraph-output [").Append(Md2TxtEscape(lineEndBackslash)).Append("]\n");}
            string listQuoteDocument="- > ### 목록 안 인용 3단계 제목\n  > 목록 안 인용 본문.\n\n> - ##### 인용 안 목록 5단계 제목\n>   인용 안 목록 본문.";
            check("list-quote-continuation-headings",listQuoteDocument);
            try{
                System.Windows.Documents.FlowDocument listQuoteParsed=Markdown.Parse(listQuoteDocument,16,"Malgun Gothic",Brushes.Black,false,"");
                System.Windows.Documents.List listQuoteList=listQuoteParsed.Blocks.FirstBlock as System.Windows.Documents.List;
                System.Windows.Documents.ListItem listQuoteItem=null;
                System.Windows.Documents.Section listQuoteSection=null;
                if(listQuoteList!=null&&listQuoteList.ListItems.Count==1)listQuoteItem=listQuoteList.ListItems.FirstListItem;
                if(listQuoteItem!=null&&listQuoteItem.Blocks.Count==1)listQuoteSection=listQuoteItem.Blocks.FirstBlock as System.Windows.Documents.Section;
                // One list, one item, one quote Section holding both lines (the heading and the body): a single bar.
                if(listQuoteSection!=null&&listQuoteSection.Blocks.Count==2){passed++;report.Append("PASS list-quote-continuation-one-quote\n");}
                else{failed++;report.Append("FAIL list-quote-continuation-one-quote [list=").Append(listQuoteList!=null).Append(" item=").Append(listQuoteItem!=null).Append(" section blocks=").Append(listQuoteSection==null?-1:listQuoteSection.Blocks.Count).Append("]\n");}
                string listQuotePinned="- 목록 안 인용 3단계 제목\n목록 안 인용 본문.\n\n- 인용 안 목록 5단계 제목\n  인용 안 목록 본문.";
                string listQuotePrinted=ReadableText(listQuoteParsed);
                if(String.Equals(listQuotePrinted,listQuotePinned,StringComparison.Ordinal)){passed++;report.Append("PASS list-quote-continuation-print-text\n");}
                else{failed++;report.Append("FAIL list-quote-continuation-print-text [").Append(Md2TxtEscape(listQuotePrinted)).Append("]\n");}
            }catch(Exception ex){failed++;report.Append("FAIL list-quote-continuation-print [threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append("]\n");}
            // MD -> rich -> MD: an unedited list is written back byte for byte, the quote line's own indentation included.
            string[] listQuoteRoundTrips={listQuoteDocument,"1. > a\n   > b\n1. c","- a\n  > b\n- c","- x\n  - > a\n    > b\n  - c","- > a\n\n  > b","- > a\n    > b"};
            for(int r=0;r<listQuoteRoundTrips.Length;r++){
                try{
                    string written=MarkdownWriter.Write(Markdown.Parse(listQuoteRoundTrips[r],16,"Malgun Gothic",Brushes.Black,false,""));
                    if(String.Equals(written,listQuoteRoundTrips[r],StringComparison.Ordinal)){passed++;report.Append("PASS list-quote-continuation-roundtrip-").Append(r).Append('\n');}
                    else{failed++;report.Append("FAIL list-quote-continuation-roundtrip-").Append(r).Append(" [").Append(Md2TxtEscape(written)).Append("]\n");}
                }catch(Exception ex){failed++;report.Append("FAIL list-quote-continuation-roundtrip-").Append(r).Append(" [threw ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append("]\n");}
            }
            check("list-empty-item","- \n- b");
            // Quotes.
            check("quote","> 인용");
            check("quote-nested",">> 중첩");
            check("quote-list","> - a\n> - b");
            check("quote-blank","> a\n>\n> b");
            check("quote-code","> ```\n> a\n> ```");
            // Tab-indented fences: 0-3 ASCII spaces only (matching MarkdownLivePreview.TryReadFence).
            check("fence-tab-indented","\t```\n*a*\n\t```");
            check("fence-tab-closer","```\n\t```\n*a*\n```");
            assertTxt("fence-tab-ref",MarkdownPlainText.Convert("\t```\n[x]: https://example.com\n\t```\n[x]")=="\t```\n\t```\nx");
            // [TOC] directive parity with Markdown.Parse oracle (empty when no headings, expands headings otherwise).
            check("toc-alone","[TOC]");
            check("toc-with-heading","# 제목\n\n[TOC]");
            // #4: real PUA U+E000..U+E01F and noncharacter U+FDD0 survive backslash-escape protection.
            check("pua-e000-literal","\uE000 \uE01F \\*esc\\* `\uE000 \\*` \uFDD0\uE000");
            // #9: literal ``` inside YAML front matter does not hide reference definitions below.
            // MD->TXT keeps YAML front matter as source lines (the renderer oracle hides it), so this case is checked directly: the ``` inside it must not hide the [ref] definition below.
            {string fmActual=MarkdownPlainText.Convert("---\nnote: |\n  ```\n---\n\nSee [ref].\n\n[ref]: https://example.com");bool fmOk=String.Equals(fmActual,"---\nnote: |\n  ```\n---\n\nSee ref.\n",StringComparison.Ordinal);if(fmOk)passed++;else failed++;report.Append(fmOk?"PASS ":"FAIL ").Append("frontmatter-fence-ref").Append(fmOk?"":" actual="+Md2TxtEscape(fmActual)).Append('\n');}
            // GitHub alerts / Obsidian callouts: a title line (the text after the marker, else the default
            // English title), then the body.
            check("alert-note","> [!NOTE]\n> 본문");
            check("alert-tip","> [!TIP]\n> 본문");
            check("alert-important","> [!IMPORTANT]\n> 본문");
            check("alert-warning","> [!WARNING]\n> 본문");
            check("alert-caution","> [!CAUTION]\n> 본문");
            check("alert-lowercase","> [!tip]\n> 본문");
            check("alert-custom-title","> [!tip] good **job**\n> 본문");
            check("alert-alias","> [!info]\n> 본문");
            check("alert-unknown","> [!foo]\n> 본문");
            check("alert-fold-sign","> [!tip]-\n> 본문");
            check("alert-fold-sign-title","> [!warning]+ 주의\n> 본문");
            check("alert-title-only","> [!NOTE]");
            check("alert-nested","> 바깥\n> > [!NOTE]\n> > 안쪽");
            check("alert-lazy","> [!NOTE]\n> 본문\n게으른 줄");
            check("alert-list-body","> [!NOTE]\n> - a\n> - b");
            check("alert-not-first-line","> 가\n> [!NOTE]");
            check("alert-glued-text","> [!NOTE]글자");
            // Tables.
            check("table-basic","| a | b |\n|---|---|\n| 1 | 2 |");
            check("table-pipe-code","| a | `x|y` | c |\n|---|---|---|\n| 1 | 2 | 3 |");
            check("table-escaped-pipe","| a\\|b | c |\n|---|---|\n| 1 | 2 |");
            check("table-br","| a<br>b | c |\n|---|---|\n| 1 | 2 |");
            check("table-no-edges","a | b\n---|---\n1 | 2");
            check("table-entity","| &amp; | b |\n|---|---|\n| 1 | 2 |");
            check("table-align","| a | b |\n|:---|---:|\n| 1 | 2 |");
            // Fenced code.
            check("fence-plain","```\na **b** &amp;\n```");
            check("fence-js","```js\nlet a = 1;\n```");
            check("r5-26-fence-mixed-case-alias-with-info","```JS\ttitle\nlet a = 1;\n```");
            check("r5-26-fence-unknown-language-with-info","```unknown title\nlet a = 1;\n```");
            check("fence-js-trailing","```js\na\n\n```");
            check("fence-text-trailing","```text\na\n\n```");
            check("fence-unclosed","```js\nlet a = 1;");
            check("fence-tilde","~~~\nx\n~~~");
            check("fence-bad-info","```a`b\ncode\n```");
            // Rules.
            check("hr","***");
            check("hr-spaced"," - - - ");
            check("hr-two","- -");
            // Blank lines and line endings.
            check("empty","");
            check("newlines","\n\n");
            check("spaces","   ");
            check("tab-blank","a\n\t\nb");
            check("crlf","a\r\nb\r\n\r\nc");
            check("cr-only","a\rb");
            check("trailing-blank","a\n\n\n");
            // Reference links and footnotes.
            const string n29Quote="> [source]: https://example.com/a";
            var n29QuoteDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(n29Quote);
            assertTxt("n29-02.quoted-reference",MarkdownPlainText.Convert(n29Quote)=="[source]: https://example.com/a"&&
                MarkdownPlainText.ConvertSelection(n29QuoteDoc,0,n29Quote.Length,true)=="[source]: https://example.com/a");
            const string n29Notes="> [^a]: quoted\n\n[^a]: first\n\n[^a]: second";
            assertTxt("n29-02.quoted-and-duplicate-notes",MarkdownPlainText.Convert(n29Notes)=="[^a]: quoted\n\n1. first\n\n[^a]: second");
            const string n29Links="[id]: https://example.com/a\n\n[id]: https://example.com/b";
            assertTxt("n29-02.duplicate-link-definition",MarkdownPlainText.Convert(n29Links)=="\nid: https://example.com/b");
            var n29Segments=new System.Collections.Generic.List<MarkdownPlainText.SelectionSegment>{
                new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text="[^a]: first"},
                new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.CodeBlock,Text="code"},
                new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text="[^a]: second"}};
            assertTxt("n29-02.segment-note-owner",MarkdownPlainText.ConvertSegments(n29Segments)=="1. first\ncode\n[^a]: second");
            const string n29CopySource="prefix\n\n[^a]: first\n```\ncode\n```\n[^a]: second";
            var n29CopyDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(n29CopySource);
            string n29Copied=MarkdownPlainText.ConvertSelection(n29CopyDoc,0,n29CopyDoc.TextLength,true);
            assertTxt("n29-02.selection-note-owner",n29Copied.Contains("1. first")&&n29Copied.Contains("[^a]: second"));
            assertTxt("reference-link",MarkdownPlainText.Convert("문장 [텍스트][a]\n\n[a]: https://example.com")=="문장 텍스트\n");
            assertTxt("reference-shortcut",MarkdownPlainText.Convert("[a]\n\n[a]: x")=="a\n");
            check("reference-undefined","[없음]");
            assertTxt("reference-empty-id",MarkdownPlainText.Convert("[텍스트][]\n\n[텍스트]: x")=="텍스트\n");
            string angleReferences=MarkdownPlainText.Convert("[doc][r]\n![pic][img]\n\n[r]: <my notes).md>\n[img]: <my photo.png>");
            if(angleReferences=="doc\n[이미지: pic]\n"){passed++;report.Append("PASS reference-angle-destinations-output\n");}
            else{failed++;report.Append("FAIL reference-angle-destinations-output [").Append(Md2TxtEscape(angleReferences)).Append("]\n");}
            check("footnote","본문[^1]\n\n[^1]: 각주");
            check("footnote-multiline","[^1]: 첫 줄\n    둘째 줄");
            const string missingNotes="Text [^missing] **and** [^a_b_] end";
            const string missingNotesText="Text [^missing] and [^a_b_] end";
            assertTxt("txt.undefined-footnotes-literal",MarkdownPlainText.Convert(missingNotes)==missingNotesText&&
                MarkdownPlainText.ConvertInline(missingNotes)==missingNotesText);
            assertTxt("txt.defined-and-undefined-footnotes",MarkdownPlainText.Convert("[^known] [^missing]\n\n[^known]: body")=="1 [^missing]\n\n1. body");
            // Unicode.
            const string emojiRuns=":smile: \\:smile: `:smile:` &#58;smile:";
            const string emojiRunsText="\U0001F604 :smile: :smile: \U0001F604";
            assertTxt("n29-07.emoji-text-runs",MarkdownPlainText.Convert(emojiRuns)==emojiRunsText&&
                MarkdownPlainText.ConvertSelection(new ICSharpCode.AvalonEdit.Document.TextDocument(emojiRuns),0,emojiRuns.Length,true)==emojiRunsText);
            check("emoji","😀 이모지 *😀*");
            check("mixed-korean","한국어 문장입니다. **굵게** 그리고 `코드`.");
            var longLine=new StringBuilder();
            while(longLine.Length<20000)longLine.Append("가나다 ABC 123 ");
            check("generated-line-20000",longLine.ToString());
            // ~200 KB document, compared and timed once each.
            string large=Md2TxtLargeDocument();
            var watch=Stopwatch.StartNew();
            string largeExpected=ReadableText(Markdown.Parse(large,16,"Malgun Gothic",Brushes.Black,false,""));
            watch.Stop();long oracleMs=watch.ElapsedMilliseconds;
            watch=Stopwatch.StartNew();
            string largeActual=MarkdownPlainText.Convert(large);
            watch.Stop();long directMs=watch.ElapsedMilliseconds;
            if(String.Equals(largeExpected,largeActual,StringComparison.Ordinal)){passed++;report.Append("PASS large-document-200kb\n");}
            else{
                failed++;int at=0;
                while(at<largeExpected.Length&&at<largeActual.Length&&largeExpected[at]==largeActual[at])at++;
                report.Append("FAIL large-document-200kb [first difference at ").Append(at).Append(", lengths ").Append(largeExpected.Length).Append('/').Append(largeActual.Length).Append("]\n");
                report.Append("  oracle: ").Append(Md2TxtEscape(Md2TxtSnippet(largeExpected,at))).Append('\n');
                report.Append("  actual: ").Append(Md2TxtEscape(Md2TxtSnippet(largeActual,at))).Append('\n');
            }
            report.Append("200KB oracle-ms: ").Append(oracleMs).Append('\n');
            report.Append("200KB direct-ms: ").Append(directMs).Append('\n');
            VerifySelectionCopy(report,ref passed,ref failed);
            report.Append("\ncases: ").Append(passed+failed).Append(", passed: ").Append(passed).Append(", failed: ").Append(failed).Append('\n');
            report.Append(failed==0?"Result: PASS\n":"Result: FAIL\n");
            File.WriteAllText(reportPath,report.ToString(),new UTF8Encoding(false));
            if(failed==0)File.WriteAllText(Path.Combine(outDir,"md2txt-probe-PASS.txt"),"PASS\n",new UTF8Encoding(false));
            return failed==0?0:1;
        }catch(Exception ex){
            try{if(!String.IsNullOrEmpty(reportPath))File.WriteAllText(reportPath,report.ToString()+"EXCEPTION\n"+ex+"\n",new UTF8Encoding(false));}catch{}
            return 2;
        }
    }
    // Non-clipboard context-aware copy probe (no Clipboard.SetText, no Copy()): exercises
    // MarkdownPlainText.ConvertSelection, Markdown.ParseSelectionForRichCopy, and MainWindow's
    // SourceCopying(new DataObject()) / ReadableSelectionText() in both Basic (hideMarkers=true)
    // and Live (hideMarkers=false) views.
    static void VerifySelectionCopy(StringBuilder report,ref int passed,ref int failed){
        int passCount=passed,failCount=failed;
        Action<string,bool,string> assertCase=delegate(string name,bool ok,string detail){
            if(ok){passCount++;report.Append("PASS ").Append(name).Append('\n');}
            else{failCount++;report.Append("FAIL ").Append(name).Append(" [").Append(detail).Append("]\n");}
        };
        string[] separators={"```\n[hidden]: https://bad.example\n```","<pre>\n[hidden]: https://bad.example\n</pre>","$$\n[hidden]: https://bad.example\n$$"};
        for(int split=0;split<separators.Length;split++){
            string sample="First[^a] [link][r] [hidden]\n\n[^a]: first note\n\n"+separators[split]+"\n\nSecond[^b]\n\n[^b]: second note\n[r]: https://example.com";
            var selected=new ICSharpCode.AvalonEdit.Document.TextDocument(sample);
            string plain=MarkdownPlainText.ConvertSelection(selected,0,selected.TextLength,true);
            var rich=Markdown.ParseSelectionForRichCopy(selected,0,selected.TextLength,true,16,"Malgun Gothic",Brushes.Black,false,"");
            var first=rich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
            bool link=false,note=false;
            if(first!=null)foreach(System.Windows.Documents.Inline item in first.Inlines){
                var hyperlink=item as System.Windows.Documents.Hyperlink;
                if(hyperlink!=null&&Object.Equals(hyperlink.Tag,"https://example.com"))link=true;
                if(hyperlink!=null&&Object.Equals(hyperlink.Resources["FootnoteId"],"a"))note=true;
            }
            string richText=new System.Windows.Documents.TextRange(rich.ContentStart,rich.ContentEnd).Text;
            assertCase("r10-07.shared-selection-"+split,plain.StartsWith("First1 link [hidden]",StringComparison.Ordinal)&&plain.Contains("Second2")&&
                richText.Contains("First1 link [hidden]")&&richText.Contains("Second2")&&link&&note,"plain="+Md2TxtEscape(plain)+" rich="+Md2TxtEscape(richText));
        }
        const string referenceLine="Read [Docs][guide] before installing. See [guide] and ![logo][id]; keep [missing].";
        const string referencePlain="Read Docs before installing. See guide and [image: logo]; keep [missing].";
        const string referenceDefinitions="\n\n[GUIDE]: https://example.com/guide\n[id]: <logo image.png> \"Logo\"";
        var referenceDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(referenceLine+referenceDefinitions);
        string referenceResult=MarkdownPlainText.ConvertSelection(referenceDoc,0,referenceLine.Length,false,"[image: ");
        assertCase("s22-03.selection-resolves-document-links-and-image",referenceResult==referencePlain,"got="+Md2TxtEscape(referenceResult));
        const string localReference="Open [local].\n[local]: https://example.com/local";
        var localSegments=new System.Collections.Generic.List<MarkdownPlainText.SelectionSegment>{new MarkdownPlainText.SelectionSegment{
            Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text=localReference}};
        string localResult=MarkdownPlainText.ConvertSegments(localSegments,documentLinks:Live.CopyReferenceDestinations(referenceDoc,
            MarkdownPlainText.ClassifySelection(referenceDoc,0,referenceLine.Length,false)));
        assertCase("s22-03.selection-only-definition-is-added",localResult.TrimEnd('\n')=="Open local.","got="+Md2TxtEscape(localResult));
        var largeReferenceDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(referenceLine+referenceDefinitions+"\n\n"+new string('x',1048576));
        int copyScans=Live.Session.ReferenceScansProbe;
        string largeReferenceResult=MarkdownPlainText.ConvertSelection(largeReferenceDoc,0,referenceLine.Length,false);
        assertCase("s22-03.large-detached-copy-falls-back-without-scan",largeReferenceResult==referenceLine&&Live.Session.ReferenceScansProbe==copyScans,
            "got="+Md2TxtEscape(largeReferenceResult));

        // 1. Direct context-aware conversion checks (no MainWindow, no clipboard).
        string userLine="먼저 배당성장률(g) = 내부유보율(b) * ROE = 0.8 * 15% = 12%(0.12)이다.";
        string tokenLine="*a* **b** _c_ `d` [e](f) <b>g</b>";
        var fenceDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("```text\n"+userLine+"\n"+tokenLine+"\n```\n"+tokenLine);
        var uLine=fenceDoc.GetLineByNumber(2);
        var tLine=fenceDoc.GetLineByNumber(3);
        var outLine=fenceDoc.GetLineByNumber(5);

        string plainUser=MarkdownPlainText.ConvertSelection(fenceDoc,uLine.Offset,uLine.Length,false);
        assertCase("selcopy.direct.fence-user-plain",String.Equals(plainUser,userLine,StringComparison.Ordinal),"got="+Md2TxtEscape(plainUser));
        string plainTokens=MarkdownPlainText.ConvertSelection(fenceDoc,tLine.Offset,tLine.Length,false);
        assertCase("selcopy.direct.fence-tokens-plain",String.Equals(plainTokens,tokenLine,StringComparison.Ordinal),"got="+Md2TxtEscape(plainTokens));
        string plainOutside=MarkdownPlainText.ConvertSelection(fenceDoc,outLine.Offset,outLine.Length,true);
        assertCase("selcopy.direct.outside-tokens-plain",String.Equals(plainOutside,"a b c d e g",StringComparison.Ordinal),"got="+Md2TxtEscape(plainOutside));

        // Spanning inside fence -> past closer -> outside Markdown.
        string spanOutPlain=MarkdownPlainText.ConvertSelection(fenceDoc,tLine.Offset,outLine.EndOffset-tLine.Offset,false);
        assertCase("selcopy.direct.span-fence-to-outside-plain",String.Equals(spanOutPlain,tokenLine+"\na b c d e g",StringComparison.Ordinal),"got="+Md2TxtEscape(spanOutPlain));

        // Spanning outside -> past opener -> inside fence.
        var openSpanDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("outside *x*\n```text\n"+tokenLine+"\n```");
        var osFirst=openSpanDoc.GetLineByNumber(1);
        var osCode=openSpanDoc.GetLineByNumber(3);
        string spanInPlain=MarkdownPlainText.ConvertSelection(openSpanDoc,osFirst.Offset,osCode.EndOffset-osFirst.Offset,true);
        assertCase("selcopy.direct.span-outside-to-fence-plain",String.Equals(spanInPlain,"outside x\n"+tokenLine,StringComparison.Ordinal),"got="+Md2TxtEscape(spanInPlain));

        // YAML front matter line with Markdown tokens.
        string fmLine="title: *a* **b** _c_ `d` [e](f) <b>g</b>";
        var fmDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("---\n"+fmLine+"\n---\n\n*outside*");
        var fmTarget=fmDoc.GetLineByNumber(2);
        string fmPlain=MarkdownPlainText.ConvertSelection(fmDoc,fmTarget.Offset,fmTarget.Length,false);
        assertCase("selcopy.direct.frontmatter-plain",String.Equals(fmPlain,fmLine,StringComparison.Ordinal),"got="+Md2TxtEscape(fmPlain));

        // HTML <pre> multiline and single-line partial selections.
        var preDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("<pre>\n"+tokenLine+"\n</pre>\n<pre>"+tokenLine+"</pre>");
        var preMulti=preDoc.GetLineByNumber(2);
        string preMultiPlain=MarkdownPlainText.ConvertSelection(preDoc,preMulti.Offset,preMulti.Length,false);
        assertCase("selcopy.direct.htmlpre-multiline-plain",String.Equals(preMultiPlain,tokenLine,StringComparison.Ordinal),"got="+Md2TxtEscape(preMultiPlain));
        var preSingle=preDoc.GetLineByNumber(4);
        int preInnerStart=preSingle.Offset+5;
        string preSinglePlain=MarkdownPlainText.ConvertSelection(preDoc,preInnerStart,tokenLine.Length,false);
        assertCase("selcopy.direct.htmlpre-singleline-plain",String.Equals(preSinglePlain,tokenLine,StringComparison.Ordinal),"got="+Md2TxtEscape(preSinglePlain));

        // Inline code span cut in half (backtick and <code> tag) plus half-code + outside.
        var inlineDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("앞 `foo *bar* _baz_` 뒤 *out*\n<code>*x* &amp; y</code>");
        var inLine1=inlineDoc.GetLineByNumber(1);
        int innerCodeStart=inLine1.Offset+3;
        string innerCodeTarget="foo *bar* _baz_";
        string innerCodePlain=MarkdownPlainText.ConvertSelection(inlineDoc,innerCodeStart,innerCodeTarget.Length,true);
        assertCase("selcopy.direct.inline-code-inner-plain",String.Equals(innerCodePlain,innerCodeTarget,StringComparison.Ordinal),"got="+Md2TxtEscape(innerCodePlain));
        int halfStart=innerCodeStart+4; // "*bar* _baz_` 뒤 *out*"
        string halfPlain=MarkdownPlainText.ConvertSelection(inlineDoc,halfStart,inLine1.EndOffset-halfStart,true);
        assertCase("selcopy.direct.inline-code-half-to-outside-plain",String.Equals(halfPlain,"*bar* _baz_ 뒤 out",StringComparison.Ordinal),"got="+Md2TxtEscape(halfPlain));
        var inLine2=inlineDoc.GetLineByNumber(2);
        string htmlCodePlain=MarkdownPlainText.ConvertSelection(inlineDoc,inLine2.Offset+6,11,true); // "*x* &amp; y"
        assertCase("selcopy.direct.html-code-inner-plain",String.Equals(htmlCodePlain,"*x* & y",StringComparison.Ordinal),"got="+Md2TxtEscape(htmlCodePlain));

        // Table cell context: cut inline code with escaped pipe, trailing backslash, and multi-cell body row.
        var tableDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("| h1 | h2 |\n| --- | --- |\n| `a \\| *b*` | C:\\Users\\ |");
        var tableRow=tableDoc.GetLineByNumber(3);
        string tableRowText=tableDoc.GetText(tableRow.Offset,tableRow.Length);
        int cellCodeStart=tableRow.Offset+tableRowText.IndexOf("a \\| *b*",StringComparison.Ordinal);
        string cellCodePlain=MarkdownPlainText.ConvertSelection(tableDoc,cellCodeStart,8,true);
        assertCase("selcopy.direct.table-cell-cut-code-pipe",String.Equals(cellCodePlain,"a | *b*",StringComparison.Ordinal),"got="+Md2TxtEscape(cellCodePlain));
        int cellBsStart=tableRow.Offset+tableRowText.IndexOf("C:\\Users\\",StringComparison.Ordinal);
        string cellBsPlain=MarkdownPlainText.ConvertSelection(tableDoc,cellBsStart,9,true);
        assertCase("selcopy.direct.table-cell-trailing-backslash",String.Equals(cellBsPlain,"C:\\Users\\",StringComparison.Ordinal),"got="+Md2TxtEscape(cellBsPlain));
        string multiCellPlain=MarkdownPlainText.ConvertSelection(tableDoc,tableRow.Offset+2,tableRow.Length-4,true);
        assertCase("selcopy.direct.table-multicell-plain",String.Equals(multiCellPlain,"a | *b*\tC:\\Users\\",StringComparison.Ordinal),"got="+Md2TxtEscape(multiCellPlain));

        // List item prefix extension & lazy blockquote continuation context.
        var listQuoteDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("- **항목**\n\n> 첫 줄\nlazy *둘째* 줄");
        var listLine=listQuoteDoc.GetLineByNumber(1);
        string listPlain=MarkdownPlainText.ConvertSelection(listQuoteDoc,listLine.Offset+2,listLine.Length-2,true);
        assertCase("selcopy.direct.list-prefix-plain",String.Equals(listPlain,"- 항목",StringComparison.Ordinal),"got="+Md2TxtEscape(listPlain));
        var lazyLine=listQuoteDoc.GetLineByNumber(4);
        var lazyFlow=Markdown.ParseSelectionForRichCopy(listQuoteDoc,lazyLine.Offset,lazyLine.Length,true,16,"Malgun Gothic",Brushes.Black,false,"");
        assertCase("selcopy.direct.lazy-quote-rtf-section",lazyFlow.Blocks.FirstBlock is System.Windows.Documents.Section,"first="+(lazyFlow.Blocks.FirstBlock==null?"null":lazyFlow.Blocks.FirstBlock.GetType().Name));

        // 2. Both Basic (hideMarkers=true) and Live (hideMarkers=false) views through MainWindow's
        //    real SourceCopying(new DataObject()) and ReadableSelectionText() (never touches clipboard).
        bool oldLive=ProbeDefaults.Live;
        MainWindow window=null;
        try{
            ProbeDefaults.Live=true;
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();window.Left=-20000;window.SetMode(true);LongLineBench.Idle();
            window.SetText("[a][id]\n\n[id]: https://example.com");
            var publish=typeof(Live.Session).GetMethod("PublishReferenceDestinations",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            var emptyIds=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var definedIds=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);definedIds.Add("id","https://example.com");
            object refVersion=window.source.Document.Version;
            publish.Invoke(window.livePreview,new object[]{emptyIds,refVersion});
            var beforeKey=window.livePreview.ProjectionKey();
            var beforeProjection=window.livePreview.VisibleProjectionNow();
            publish.Invoke(window.livePreview,new object[]{definedIds,refVersion});
            var definedKey=window.livePreview.ProjectionKey();
            var definedProjection=window.livePreview.VisibleProjectionNow();
            publish.Invoke(window.livePreview,new object[]{emptyIds,refVersion});
            var removedKey=window.livePreview.ProjectionKey();
            var removedProjection=window.livePreview.VisibleProjectionNow();
            assertCase("r18-02.reference-index-invalidates-search",!beforeKey.SameAs(definedKey)&&!definedKey.SameAs(removedKey)&&
                beforeProjection.Text.StartsWith("[a][id]",StringComparison.Ordinal)&&definedProjection.Text.StartsWith("a\n",StringComparison.Ordinal)&&
                removedProjection.Text.StartsWith("[a][id]",StringComparison.Ordinal),"before="+Md2TxtEscape(beforeProjection.Text)+" defined="+Md2TxtEscape(definedProjection.Text)+" removed="+Md2TxtEscape(removedProjection.Text));
            VerifyRound20AttachedReferenceLookup(publish,definedIds,assertCase);
            VerifyRound20ReferenceSearch(window,publish,emptyIds,definedIds,assertCase);
            VerifyProjectionScanBudget(window,assertCase);
            string[] viewNames={"basic","live"};
            bool[] viewHide={true,false};
            for(int v=0;v<2;v++){
                string tag="selcopy."+viewNames[v];
                MainWindow.hideMarkers=viewHide[v];
                window.UpdateLivePreview();LongLineBench.Idle();
                bool hideOk=viewHide[v]?window.livePreview.Options.HideMarkers:(MarkdownLivePreview.Settings.HideMarkersFromEnvironment()||!window.livePreview.Options.HideMarkers);
                assertCase(tag+".attached",window.LivePreviewAttached&&hideOk,"attached="+window.LivePreviewAttached);

                const string copiedLine="Read [Docs][guide] before installing.";
                window.SetText(copiedLine+"\n\n[guide]: https://example.com/guide");
                window.source.Select(0,copiedLine.Length);
                var copyData=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(copyData,false));
                string copyRtf=copyData.GetData(System.Windows.DataFormats.Rtf) as string;
                const string copiedPlain="Read Docs before installing.";
                assertCase(tag+".s22-03-partial-reference-copy",window.ReadableSelectionText()==copiedPlain&&
                    MarkdownClipboard.GetPlainText(copyData)==copiedPlain&&MarkdownClipboard.Get(copyData)==copiedLine&&
                    copyRtf!=null&&copyRtf.Contains("HYPERLINK")&&copyRtf.Contains("https://example.com/guide"),"rtf="+(copyRtf!=null));

                window.SetText("See [Guide][g]\n![Logo][g]\n\nplaceholder");
                var refDoc=window.source.Document;
                var refSession=window.livePreview;
                var definitionLine=refDoc.GetLineByNumber(4);
                window.source.Select(definitionLine.Offset,0);
                LongLineBench.Idle();
                refSession.Info(refDoc.GetLineByNumber(1));
                LongLineBench.Idle();
                bool undefined=refSession.LinkAt(6)==null &&
                    !refSession.Info(refDoc.GetLineByNumber(2)).Replacements.Exists(r=>r.Kind==Live.ReplacementKind.Image);
                refDoc.Replace(definitionLine.Offset,definitionLine.Length,"[g]: first.png");
                LongLineBench.Idle();
                var added=refSession.CurrentReferenceDestinations();
                bool defined=added!=null && added.ContainsKey("g") && refSession.LinkAt(6)=="ref:g" &&
                    refSession.Info(refDoc.GetLineByNumber(2)).Replacements.Exists(r=>r.Kind==Live.ReplacementKind.Image&&r.Source=="first.png");
                refDoc.Replace(definitionLine.Offset,definitionLine.Length,"[g]: second.png");
                LongLineBench.Idle();
                var changed=refSession.CurrentReferenceDestinations();
                bool retargeted=changed!=null && changed.ContainsKey("g") && changed["g"]=="second.png" &&
                    refSession.Info(refDoc.GetLineByNumber(2)).Replacements.Exists(r=>r.Kind==Live.ReplacementKind.Image&&r.Source=="second.png");
                refDoc.Replace(definitionLine.Offset,definitionLine.Length,"placeholder");
                LongLineBench.Idle();
                var removed=refSession.CurrentReferenceDestinations();
                bool literal=removed!=null && !removed.ContainsKey("g") && refSession.LinkAt(6)==null &&
                    !refSession.Info(refDoc.GetLineByNumber(2)).Replacements.Exists(r=>r.Kind==Live.ReplacementKind.Image);
                assertCase(tag+".r19-02.reference-definition-edits",undefined&&defined&&retargeted&&literal,
                    "initial="+undefined+" added="+defined+" changed="+retargeted+" removed="+literal);

                window.SetText("a\n===\n--\n===");LongLineBench.Idle();
                var headingDoc=window.source.Document;
                int dashHeading=FindLiveAnchorOffset(headingDoc,window.livePreview,"--");
                assertCase(tag+".r4-setext-anchor",dashHeading==headingDoc.GetLineByNumber(3).Offset,"offset="+dashHeading);

                // Fenced block + outside Markdown in one document.
                string docText="---\n"+fmLine+"\n---\n\n```text\n"+userLine+"\n"+tokenLine+"\n```\n\n"+tokenLine;
                window.SetText(docText);LongLineBench.Idle();
                var doc=window.source.Document;

                // a) Reported Korean formula line inside fence.
                var dUser=doc.GetLineByNumber(6);
                window.source.Select(dUser.Offset,dUser.Length);
                var dataUser=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataUser,false));
                string rtfUser=dataUser.GetData(System.Windows.DataFormats.Rtf) as string;
                string rtfUserText;bool rtfUserItalic,rtfUserBold,rtfUserMono;
                InspectRtf(rtfUser,out rtfUserText,out rtfUserItalic,out rtfUserBold,out rtfUserMono);
                assertCase(tag+".fence-user-rtf",rtfUser!=null&&String.Equals(rtfUserText,userLine,StringComparison.Ordinal)&&!rtfUserItalic&&rtfUserMono,"text="+Md2TxtEscape(rtfUserText)+" italic="+rtfUserItalic+" mono="+rtfUserMono);
                assertCase(tag+".fence-user-md",String.Equals(MarkdownClipboard.Get(dataUser),userLine,StringComparison.Ordinal),"md="+Md2TxtEscape(MarkdownClipboard.Get(dataUser)??""));
                assertCase(tag+".fence-user-readable",String.Equals(window.ReadableSelectionText(),userLine,StringComparison.Ordinal),"readable="+Md2TxtEscape(window.ReadableSelectionText()));

                // b) Fence line with *a* **b** _c_ `d` [e](f) <b>g</b>.
                var dTok=doc.GetLineByNumber(7);
                window.source.Select(dTok.Offset,dTok.Length);
                var dataTok=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataTok,false));
                string rtfTok=dataTok.GetData(System.Windows.DataFormats.Rtf) as string;
                string rtfTokText;bool rtfTokItalic,rtfTokBold,rtfTokMono;
                InspectRtf(rtfTok,out rtfTokText,out rtfTokItalic,out rtfTokBold,out rtfTokMono);
                assertCase(tag+".fence-tokens-rtf",rtfTok!=null&&String.Equals(rtfTokText,tokenLine,StringComparison.Ordinal)&&!rtfTokItalic&&!rtfTokBold&&rtfTokMono,"text="+Md2TxtEscape(rtfTokText)+" italic="+rtfTokItalic+" bold="+rtfTokBold+" mono="+rtfTokMono);
                assertCase(tag+".fence-tokens-readable",String.Equals(window.ReadableSelectionText(),tokenLine,StringComparison.Ordinal),"readable="+Md2TxtEscape(window.ReadableSelectionText()));

                // c) Same text OUTSIDE fence (unchanged: formatted in RTF, stripped in plain).
                var dOut=doc.GetLineByNumber(10);
                window.source.Select(dOut.Offset,dOut.Length);
                var dataOut=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataOut,false));
                string rtfOut=dataOut.GetData(System.Windows.DataFormats.Rtf) as string;
                string rtfOutText;bool rtfOutItalic,rtfOutBold,rtfOutMono;
                InspectRtf(rtfOut,out rtfOutText,out rtfOutItalic,out rtfOutBold,out rtfOutMono);
                assertCase(tag+".outside-tokens-rtf",rtfOut!=null&&String.Equals(rtfOutText,"a b c d e g",StringComparison.Ordinal)&&rtfOutItalic&&rtfOutBold,"text="+Md2TxtEscape(rtfOutText)+" italic="+rtfOutItalic+" bold="+rtfOutBold);
                assertCase(tag+".outside-tokens-readable",String.Equals(window.ReadableSelectionText(),"a b c d e g",StringComparison.Ordinal),"readable="+Md2TxtEscape(window.ReadableSelectionText()));

                // d) Selection spanning fence + outside.
                window.source.Select(dTok.Offset,dOut.EndOffset-dTok.Offset);
                var dataSpan=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataSpan,false));
                string rtfSpan=dataSpan.GetData(System.Windows.DataFormats.Rtf) as string;
                string rtfSpanText;bool rtfSpanItalic,rtfSpanBold,rtfSpanMono;
                InspectRtf(rtfSpan,out rtfSpanText,out rtfSpanItalic,out rtfSpanBold,out rtfSpanMono);
                assertCase(tag+".span-fence-outside-rtf",rtfSpan!=null&&rtfSpanText.Contains(tokenLine)&&rtfSpanText.Contains("a b c d e g")&&rtfSpanItalic&&rtfSpanMono,"text="+Md2TxtEscape(rtfSpanText));
                assertCase(tag+".span-fence-outside-readable",String.Equals(window.ReadableSelectionText(),tokenLine+"\n\na b c d e g",StringComparison.Ordinal),"readable="+Md2TxtEscape(window.ReadableSelectionText()));

                // e) Front matter line.
                var dFm=doc.GetLineByNumber(2);
                window.source.Select(dFm.Offset,dFm.Length);
                var dataFm=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataFm,false));
                string rtfFm=dataFm.GetData(System.Windows.DataFormats.Rtf) as string;
                string rtfFmText;bool rtfFmItalic,rtfFmBold,rtfFmMono;
                InspectRtf(rtfFm,out rtfFmText,out rtfFmItalic,out rtfFmBold,out rtfFmMono);
                assertCase(tag+".frontmatter-rtf",rtfFm!=null&&String.Equals(rtfFmText,fmLine,StringComparison.Ordinal)&&!rtfFmItalic&&!rtfFmBold,"text="+Md2TxtEscape(rtfFmText)+" italic="+rtfFmItalic+" bold="+rtfFmBold);
                assertCase(tag+".frontmatter-readable",String.Equals(window.ReadableSelectionText(),fmLine,StringComparison.Ordinal),"readable="+Md2TxtEscape(window.ReadableSelectionText()));

                // f) Finding #7: single table cell copied via Ctrl+Shift+C, Ctrl+C (RTF), and Ctrl+Shift+V
                //    must render as InlineMarkdown (never block Markdown).
                string tbl="| c1 | c2 | c3 | c4 | c5 | c6 | c7 |\n| --- | --- | --- | --- | --- | --- | --- |\n| --- | ``` | [TOC] | # Title | > quote | 3. item | **bold** |";
                string[] cellTexts={"---","```","[TOC]","# Title","> quote","3. item","**bold**"};
                string[] cellExpectedPlain={"---","```","[TOC]","# Title","> quote","3. item","bold"};
                bool[] cellExpectBold={false,false,false,false,false,false,true};
                // "3. item": plain paste shares TXT→MD's minimal-escape rule (TextMode MinimalLiteral, 2.5.4 behaviour):
                // a line whose plain reading is unchanged stays unescaped, so an ordered-list-looking line is not escaped.
                string[] cellExpectedPaste={"\\---","\\```","\\[TOC\\]","\\# Title","\\> quote","3. item","bold"};
                for(int c=0;c<cellTexts.Length;c++){
                    window.SetText(tbl);LongLineBench.Idle();
                    var row3=window.source.Document.GetLineByNumber(3);
                    string row3Text=window.source.Document.GetText(row3.Offset,row3.Length);
                    int cellPos=row3.Offset+row3Text.IndexOf(cellTexts[c],StringComparison.Ordinal);
                    window.source.Select(cellPos,cellTexts[c].Length);
                    string readableCell=window.ReadableSelectionText();
                    assertCase(tag+".cell-inline-readable-"+c,String.Equals(readableCell,cellExpectedPlain[c],StringComparison.Ordinal),"cell="+cellTexts[c]+" readable="+Md2TxtEscape(readableCell));
                    var dataCell=new System.Windows.DataObject();
                    window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataCell,false));
                    assertCase(tag+".cell-inline-kind-"+c,MarkdownClipboard.GetKind(dataCell)==MarkdownClipboard.PayloadKind.InlineMarkdown,"kind="+MarkdownClipboard.GetKind(dataCell));
                    string rtfCell=dataCell.GetData(System.Windows.DataFormats.Rtf) as string;
                    string rtfCellText;bool cItalic,cBold,cMono;
                    InspectRtf(rtfCell,out rtfCellText,out cItalic,out cBold,out cMono);
                    assertCase(tag+".cell-inline-rtf-"+c,rtfCell!=null&&String.Equals(rtfCellText,cellExpectedPlain[c],StringComparison.Ordinal)&&cBold==cellExpectBold[c],"cell="+cellTexts[c]+" rtf="+Md2TxtEscape(rtfCellText)+" bold="+cBold);
                    window.SetText("");LongLineBench.Idle();
                    window.source.Select(0,0);
                    window.PasteData(dataCell,true);LongLineBench.Idle();
                    string pastedCell=window.source.Document.Text.Replace("\r\n","\n");
                    assertCase(tag+".cell-inline-plainpaste-"+c,String.Equals(pastedCell,cellExpectedPaste[c],StringComparison.Ordinal),"cell="+cellTexts[c]+" pasted="+Md2TxtEscape(pastedCell));
                }

                // g) Finding #9: literal text copied from TXT mode, fenced code, YAML front matter, <pre>,
                //    and inline code interior carries PayloadKind.Literal so Ctrl+Shift+V preserves syntax
                //    and "---" lines while Ctrl+V still pastes verbatim.
                string literalSample="# header\n---\n**stars**\n> text";
                string literalExpectedPlain="\\# header\n\\---\n\\*\\*stars\\*\\*\n\\> text";
                // YAML front matter uses a non-delimiter body (a bare "---" line closes front matter by grammar).
                string fmSample="# header\nkey: **stars**\n> text";
                string fmExpectedPlain="\\# header\nkey: \\*\\*stars\\*\\*\n\\> text";
                string[] literalKinds={"fence","frontmatter","pre"};
                string[] literalSamples={literalSample,fmSample,literalSample};
                string[] literalExpected={literalExpectedPlain,fmExpectedPlain,literalExpectedPlain};
                string[] literalDocs={
                    "```text\n"+literalSample+"\n```",
                    "---\n"+fmSample+"\n---\nbody",
                    "<pre>\n"+literalSample+"\n</pre>"
                };
                for(int k=0;k<literalKinds.Length;k++){
                    window.SetText(literalDocs[k]);LongLineBench.Idle();
                    string buf=window.source.Document.Text;
                    string sample=literalSamples[k];
                    int litPos=buf.IndexOf(sample,StringComparison.Ordinal);
                    if(litPos<0){sample=sample.Replace("\n","\r\n");litPos=buf.IndexOf(sample,StringComparison.Ordinal);}
                    window.source.Select(Math.Max(0,litPos),sample.Length);
                    var dataLit=new System.Windows.DataObject();
                    window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataLit,false));
                    assertCase(tag+".literal-"+literalKinds[k]+"-kind",MarkdownClipboard.GetKind(dataLit)==MarkdownClipboard.PayloadKind.Literal,"kind="+MarkdownClipboard.GetKind(dataLit));
                    window.SetText("");LongLineBench.Idle();
                    window.source.Select(0,0);
                    window.PasteData(dataLit,true);LongLineBench.Idle();
                    string plainGot=window.source.Document.Text.Replace("\r\n","\n");
                    assertCase(tag+".literal-"+literalKinds[k]+"-plainpaste",String.Equals(plainGot,literalExpected[k],StringComparison.Ordinal),"got="+Md2TxtEscape(plainGot));
                    window.SetText("");LongLineBench.Idle();
                    window.source.Select(0,0);
                    window.PasteData(dataLit,false);LongLineBench.Idle();
                    string normalGot=window.source.Document.Text.Replace("\r\n","\n");
                    assertCase(tag+".literal-"+literalKinds[k]+"-normalpaste",String.Equals(normalGot,literalSamples[k],StringComparison.Ordinal),"got="+Md2TxtEscape(normalGot));
                }

                // Inline code interior copy -> Ctrl+Shift+V keeps "**stars**" literal.
                window.SetText("a `**stars**` b");LongLineBench.Idle();
                window.source.Select(3,9);
                var dataInCode=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataInCode,false));
                assertCase(tag+".literal-inlinecode-kind",MarkdownClipboard.GetKind(dataInCode)==MarkdownClipboard.PayloadKind.Literal,"kind="+MarkdownClipboard.GetKind(dataInCode));
                window.SetText("");LongLineBench.Idle();
                window.source.Select(0,0);
                window.PasteData(dataInCode,true);LongLineBench.Idle();
                string inlineGot=window.source.Document.Text.Replace("\r\n","\n");
                assertCase(tag+".literal-inlinecode-plainpaste",String.Equals(inlineGot,"\\*\\*stars\\*\\*",StringComparison.Ordinal),"got="+Md2TxtEscape(inlineGot));

                // TXT mode copy -> switch back to Markdown -> Ctrl+Shift+V preserves literal syntax and "---".
                window.textMode=true;window.UpdateLivePreview();LongLineBench.Idle();
                window.SetText(literalSample);LongLineBench.Idle();
                window.source.Select(0,window.source.Document.TextLength);
                var dataTxt=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataTxt,false));
                assertCase(tag+".literal-txt-kind",MarkdownClipboard.GetKind(dataTxt)==MarkdownClipboard.PayloadKind.Literal,"kind="+MarkdownClipboard.GetKind(dataTxt));
                window.textMode=false;window.UpdateLivePreview();LongLineBench.Idle();
                window.SetText("");LongLineBench.Idle();
                window.source.Select(0,0);
                window.PasteData(dataTxt,true);LongLineBench.Idle();
                string txtGot=window.source.Document.Text.Replace("\r\n","\n");
                assertCase(tag+".literal-txt-plainpaste",String.Equals(txtGot,literalExpectedPlain,StringComparison.Ordinal),"got="+Md2TxtEscape(txtGot));

                // h) Sol r5 #6: mixed selection from inside a fence past its closer into prose carries
                //    context-rendered plain text so Ctrl+Shift+V keeps literal asterisks inside the fence
                //    and renders prose formatting outside.
                string mixedDoc="```text\n*lit* **stars**\n```\n*prose* **bold**";
                window.SetText(mixedDoc);LongLineBench.Idle();
                string mixedBuf=window.source.Document.Text;
                int mixedFrom=mixedBuf.IndexOf("*lit*",StringComparison.Ordinal);
                window.source.Select(mixedFrom,mixedBuf.Length-mixedFrom);
                var dataMix=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataMix,false));
                assertCase(tag+".mixed-fence-prose-stored-plain",String.Equals(MarkdownClipboard.GetPlainText(dataMix),"*lit* **stars**\nprose bold",StringComparison.Ordinal),"plain="+Md2TxtEscape(MarkdownClipboard.GetPlainText(dataMix)??"<null>"));
                window.SetText("");LongLineBench.Idle();
                window.source.Select(0,0);
                window.PasteData(dataMix,true);LongLineBench.Idle();
                string mixGot=window.source.Document.Text.Replace("\r\n","\n");
                assertCase(tag+".mixed-fence-prose-plainpaste",String.Equals(mixGot,"\\*lit\\* \\*\\*stars\\*\\*\nprose bold",StringComparison.Ordinal),"got="+Md2TxtEscape(mixGot));

                string codePathSource="Use `C:\\Users\\` here",codePathPlain="Use C:\\Users\\ here";
                window.SetText(codePathSource);LongLineBench.Idle();
                window.source.Select(0,window.source.Document.TextLength);
                string readablePath=window.ReadableSelectionText();
                assertCase(tag+".inline-code-backslash-readable",readablePath==codePathPlain,"got="+Md2TxtEscape(readablePath));
                var dataPath=new System.Windows.DataObject();
                window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(dataPath,false));
                string pathRtfText;bool pathItalic,pathBold,pathMono;
                InspectRtf(dataPath.GetData(System.Windows.DataFormats.Rtf) as string,out pathRtfText,out pathItalic,out pathBold,out pathMono);
                assertCase(tag+".inline-code-backslash-rtf",pathRtfText==codePathPlain&&pathMono,"got="+Md2TxtEscape(pathRtfText));
                window.SetText("");LongLineBench.Idle();
                window.source.Select(0,0);
                window.PasteData(dataPath,true);LongLineBench.Idle();
                string pastedPath=MarkdownPlainText.Convert(window.source.Document.Text);
                assertCase(tag+".inline-code-backslash-plainpaste",pastedPath==codePathPlain,"got="+Md2TxtEscape(pastedPath));
            }

            // #4: real PUA U+E000..U+E01F and U+FDD0 survive MD->TXT verbatim (not decoded to '!'/'~').
            string puaInput="\uE000 \uE01F \\*esc\\* `\uE000 \\*` \uFDD0\uE000";
            string puaPlain=MarkdownPlainText.Convert(puaInput);
            assertCase("selcopy.direct.pua-e000-preserved",String.Equals(puaPlain,"\uE000 \uE01F *esc* \uE000 \\* \uFDD0\uE000",StringComparison.Ordinal),"got="+Md2TxtEscape(puaPlain));

            // #9: YAML front matter containing literal ``` does not disable print reference scanning below.
            var fmRefDoc=Markdown.Parse("---\nnote: |\n  ```\n---\n\nSee [ref].\n\n[ref]: https://example.com",16,"Malgun Gothic",Brushes.Black,false,"");
            assertCase("selcopy.direct.frontmatter-fence-ref-link",HasHyperlink(fmRefDoc),"no hyperlink found");

            // #11: linear StringBuilder accumulation for large multi-line selections and 256 KiB cap on ReadableSelectionText.
            var manyLines=new StringBuilder(4000*32);
            manyLines.Append("```text\n");
            for(int ln=0;ln<3000;ln++)manyLines.Append("*line ").Append(ln).Append("* **k**\n");
            manyLines.Append("```\n");
            for(int ln=0;ln<1000;ln++)manyLines.Append("*p").Append(ln).Append("*\n");
            var bigDoc=new ICSharpCode.AvalonEdit.Document.TextDocument(manyLines.ToString());
            int bigFrom=8; // start inside fence
            string bigPlain=MarkdownPlainText.ConvertSelection(bigDoc,bigFrom,bigDoc.TextLength-bigFrom,false);
            assertCase("selcopy.direct.large-selection-linear",bigPlain.StartsWith("*line 0* **k**\n",StringComparison.Ordinal)&&bigPlain.EndsWith("\np999\n",StringComparison.Ordinal),"len="+bigPlain.Length);

            var overCap=new StringBuilder(MarkdownClipboard.MaxCopyChars+4096);
            while(overCap.Length<=MarkdownClipboard.MaxCopyChars+1024)overCap.Append("*a* ");
            string overCapText=overCap.ToString();
            window.SetText(overCapText);LongLineBench.Idle();
            window.source.Select(0,window.source.Document.TextLength);
            string overCapReadable=window.ReadableSelectionText();
            assertCase("selcopy.direct.readable-over-cap-raw",overCapReadable.Length==window.source.Document.TextLength&&overCapReadable.StartsWith("*a* ",StringComparison.Ordinal),"len="+overCapReadable.Length+"/"+window.source.Document.TextLength);

            // Tab-indented fence rules: Markdown.Parse, ScanReferences and MarkdownPlainText all reject leading tabs.
            string tabFencePlain=MarkdownPlainText.Convert("\t```\n*a*\n\t```");
            assertCase("selcopy.direct.tab-fence-not-code",String.Equals(tabFencePlain,"\t```\na\n\t```",StringComparison.Ordinal),"got="+Md2TxtEscape(tabFencePlain));
            string tabClosePlain=MarkdownPlainText.Convert("```\n\t```\n*a*\n```");
            assertCase("selcopy.direct.tab-fence-not-closer",String.Equals(tabClosePlain,"\t```\n*a*",StringComparison.Ordinal),"got="+Md2TxtEscape(tabClosePlain));
            var tabRefDoc=Markdown.Parse("\t```\n[x]: https://example.com\n\t```\n[x]",16,"Malgun Gothic",Brushes.Black,false,"");
            assertCase("selcopy.direct.tab-fence-ref-link",HasHyperlink(tabRefDoc),"no hyperlink found");

            // Opus r6 #4: IsBlockCodeAt and ClassifySelection seed first-line state via BlockAt
            // (reusing attached live BlockCache or DetachedBlockCache) and step only the selected lines.
            var tailBuf=new StringBuilder(5200*24);
            for(int ln=1;ln<=4980;ln++)tailBuf.Append("line ").Append(ln).Append(" *prose*\n");
            tailBuf.Append("```text\n");          // line 4981
            tailBuf.Append("*code* **lit**\n");   // line 4982
            tailBuf.Append("```\n");              // line 4983
            tailBuf.Append("<pre>\n");            // line 4984
            tailBuf.Append("*pre* **lit**\n");    // line 4985
            tailBuf.Append("</pre>\n");           // line 4986
            tailBuf.Append("| c1 | c2 |\n");      // line 4987
            tailBuf.Append("| --- | --- |\n");    // line 4988
            tailBuf.Append("| *t1* | *t2* |\n");  // line 4989
            tailBuf.Append("| *t3* | *t4* |\n");  // line 4990
            tailBuf.Append("*end* **bold**");     // line 4991
            string tailText=tailBuf.ToString();
            var detachedTail=new ICSharpCode.AvalonEdit.Document.TextDocument(tailText);
            var dFence=detachedTail.GetLineByNumber(4982);
            var dPre=detachedTail.GetLineByNumber(4985);
            var dTbl1=detachedTail.GetLineByNumber(4989);
            var dTbl2=detachedTail.GetLineByNumber(4990);
            var dEnd=detachedTail.GetLineByNumber(4991);

            long scans0=MarkdownLivePreview.DiagDetachedBlockScans;
            bool dFenceCode1=MarkdownPlainText.IsBlockCodeAt(detachedTail,dFence.Offset);
            string dFenceCopy1=MarkdownPlainText.ConvertSelection(detachedTail,dFence.Offset,dFence.Length,false);
            long scans1=MarkdownLivePreview.DiagDetachedBlockScans;
            bool dFenceCode2=MarkdownPlainText.IsBlockCodeAt(detachedTail,dFence.Offset);
            string dFenceCopy2=MarkdownPlainText.ConvertSelection(detachedTail,dFence.Offset,dFence.Length,false);
            long scans2=MarkdownLivePreview.DiagDetachedBlockScans;
            bool dPreCode=MarkdownPlainText.IsBlockCodeAt(detachedTail,dPre.Offset);
            string dPreCopy=MarkdownPlainText.ConvertSelection(detachedTail,dPre.Offset,dPre.Length,false);
            bool dEndCode=MarkdownPlainText.IsBlockCodeAt(detachedTail,dEnd.Offset);
            string dEndCopy=MarkdownPlainText.ConvertSelection(detachedTail,dEnd.Offset,dEnd.Length,true);
            long scans3=MarkdownLivePreview.DiagDetachedBlockScans;
            string dTblCopy=MarkdownPlainText.ConvertSelection(detachedTail,dTbl1.Offset,dTbl2.EndOffset-dTbl1.Offset,true);
            string dFenceCopy3=MarkdownPlainText.ConvertSelection(detachedTail,dFence.Offset,dFence.Length,false);
            string dPreCopy2=MarkdownPlainText.ConvertSelection(detachedTail,dPre.Offset,dPre.Length,false);
            string dEndCopy2=MarkdownPlainText.ConvertSelection(detachedTail,dEnd.Offset,dEnd.Length,true);
            long scans4=MarkdownLivePreview.DiagDetachedBlockScans;

            assertCase("selcopy.direct.blockat-detached-results",
                dFenceCode1&&dFenceCode2&&dPreCode&&!dEndCode&&
                String.Equals(dFenceCopy1,"*code* **lit**",StringComparison.Ordinal)&&
                String.Equals(dFenceCopy2,"*code* **lit**",StringComparison.Ordinal)&&
                String.Equals(dFenceCopy3,"*code* **lit**",StringComparison.Ordinal)&&
                String.Equals(dPreCopy,"*pre* **lit**",StringComparison.Ordinal)&&
                String.Equals(dPreCopy2,"*pre* **lit**",StringComparison.Ordinal)&&
                String.Equals(dEndCopy,"end bold",StringComparison.Ordinal)&&
                String.Equals(dEndCopy2,"end bold",StringComparison.Ordinal)&&
                String.Equals(dTblCopy,"t1\tt2\nt3\tt4",StringComparison.Ordinal),
                "fence="+Md2TxtEscape(dFenceCopy1)+" pre="+Md2TxtEscape(dPreCopy)+" end="+Md2TxtEscape(dEndCopy)+" tbl="+Md2TxtEscape(dTblCopy));
            assertCase("selcopy.direct.blockat-detached-scans",
                (scans1-scans0)==dFence.LineNumber&&
                (scans2-scans1)==0&&
                (scans3-scans2)==(dEnd.LineNumber-dFence.LineNumber)&&
                (scans4-scans3)==0,
                "s1="+(scans1-scans0)+" s2="+(scans2-scans1)+" s3="+(scans3-scans2)+" s4="+(scans4-scans3));

            var fmSpanDoc=new ICSharpCode.AvalonEdit.Document.TextDocument("---\ntitle: *x*\n---\n\n*body*");
            var fmL2=fmSpanDoc.GetLineByNumber(2);
            var fmL5=fmSpanDoc.GetLineByNumber(5);
            string fmSpanPlain=MarkdownPlainText.ConvertSelection(fmSpanDoc,fmL2.Offset,fmL5.EndOffset-fmL2.Offset,true);
            assertCase("selcopy.direct.blockat-frontmatter-span",String.Equals(fmSpanPlain,"title: *x*\n---\n\nbody",StringComparison.Ordinal),"got="+Md2TxtEscape(fmSpanPlain));

            window.SetText(tailText);LongLineBench.Idle();
            var aDoc=window.source.Document;
            var aFence=aDoc.GetLineByNumber(4982);
            var aPre=aDoc.GetLineByNumber(4985);
            var aEnd=aDoc.GetLineByNumber(4991);
            long attScans0=MarkdownLivePreview.DiagDetachedBlockScans;
            window.source.Select(aFence.Offset,aFence.Length);
            var attFenceData=new System.Windows.DataObject();
            window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(attFenceData,false));
            string attFenceReadable=window.ReadableSelectionText();
            window.source.Select(aPre.Offset,aPre.Length);
            var attPreData=new System.Windows.DataObject();
            window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(attPreData,false));
            string attPreReadable=window.ReadableSelectionText();
            window.source.Select(aEnd.Offset,aEnd.Length);
            var attEndData=new System.Windows.DataObject();
            window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(attEndData,false));
            string attEndReadable=window.ReadableSelectionText();
            long attScans1=MarkdownLivePreview.DiagDetachedBlockScans;
            assertCase("selcopy.attached.blockat-large-results",
                window.LivePreviewAttached&&
                String.Equals(attFenceReadable,"*code* **lit**",StringComparison.Ordinal)&&
                String.Equals(attPreReadable,"*pre* **lit**",StringComparison.Ordinal)&&
                String.Equals(attEndReadable,"end bold",StringComparison.Ordinal)&&
                MarkdownClipboard.GetKind(attFenceData)==MarkdownClipboard.PayloadKind.Literal&&
                MarkdownClipboard.GetKind(attPreData)==MarkdownClipboard.PayloadKind.Literal,
                "attached="+window.LivePreviewAttached+" fence="+Md2TxtEscape(attFenceReadable)+" pre="+Md2TxtEscape(attPreReadable)+" end="+Md2TxtEscape(attEndReadable));
            assertCase("selcopy.attached.blockat-large-zero-detached-scans",attScans1==attScans0,"delta="+(attScans1-attScans0));
        }finally{
            if(window!=null){
                try{window.saved=window.text;window.savedTextMode=window.PlainText;window.Close();}catch(Exception){}
            }
            ProbeDefaults.Live=oldLive;
        }
        passed=passCount;failed=failCount;
    }
    static void VerifyRound20AttachedReferenceLookup(System.Reflection.MethodInfo publish,
        System.Collections.Generic.Dictionary<string,string> definedIds,Action<string,bool,string> assertCase){
        const string line="[id]";
        var editor=new SourceEditor {Text=line+"\n\n[id]: https://example.com\n\n"+new string('x',1048576)};
        var doc=editor.Document;
        using(var session=Live.Attach(editor,new Live.Settings {Family="Malgun Gothic",FontSize=16,LinePercent=150})){
            int scans=Live.Session.ReferenceScansProbe;
            var cold=Live.CommandInlineTokens(doc,line);
            bool skipped=cold.Count==0&&Live.Session.ReferenceScansProbe==scans;
            publish.Invoke(session,new object[]{definedIds,doc.Version});
            bool warmCopy=MarkdownPlainText.ConvertSelection(doc,0,line.Length,false)=="id";
            doc.Insert(0,"placeholder\n\n");
            bool stale=session.CurrentReferenceDestinations()==null;
            bool staleCopy=MarkdownPlainText.ConvertSelection(doc,"placeholder\n\n".Length,line.Length,false)==line;
            assertCase("s22-03.large-attached-copy-uses-only-current-index",skipped&&warmCopy&&stale&&staleCopy&&
                Live.Session.ReferenceScansProbe==scans,"warm="+warmCopy+" stale="+staleCopy);
            scans=Live.Session.ReferenceScansProbe;
            var tokens=Live.CommandInlineTokens(doc,line);
            assertCase("r20-02.large-attached-command-reuses-stale-index-without-scanning",
                skipped&&stale&&tokens.Count==1&&tokens[0].Kind==Live.InlineTokenKind.Reference&&Live.Session.ReferenceScansProbe==scans,
                "coldSkipped="+skipped+" stale="+stale+" tokens="+tokens.Count+" scans="+(Live.Session.ReferenceScansProbe-scans));
        }
    }
    static void VerifyRound20ReferenceSearch(MainWindow window,System.Reflection.MethodInfo publish,
        System.Collections.Generic.Dictionary<string,string> emptyIds,System.Collections.Generic.Dictionary<string,string> definedIds,
        Action<string,bool,string> assertCase){
        bool oldHide=hideMarkers;
        Live.Session largeSession=null;
        try{
            hideMarkers=true;
            window.UpdateLivePreview();
            window.SetText("![**WIP**] x\n![fig][docs](https://e.com)\n[body][id]");
            LongLineBench.Idle();
            var session=window.livePreview;
            var doc=window.source.Document;
            publish.Invoke(session,new object[]{emptyIds,doc.Version});
            var bold=session.Info(doc.GetLineByNumber(1));
            assertCase("r20-05.unresolved-image-preserves-bold",
                bold.Styles.Exists(s=>s.Start==4&&s.Length==3&&(s.Style&Live.Style.Bold)!=0)&&
                !bold.Replacements.Exists(r=>r.Kind==Live.ReplacementKind.Image),"expected bold WIP, not an image");
            int linkOffset=doc.GetLineByNumber(2).Offset+7;
            assertCase("r20-05.unresolved-image-preserves-following-inline-link",
                session.LinkAt(linkOffset)=="https://e.com","link="+session.LinkAt(linkOffset));

            window.OpenSearch(false);
            window.query.Text="[id]";
            string initial=window.matchCount.Text;
            publish.Invoke(session,new object[]{definedIds,doc.Version});
            bool refreshed=WaitForRound20Search(window,delegate{return window.matchCount.Text=="0 / 0";});
            assertCase("r20-01.small-search-restarts-on-reference-publication",initial=="0 / 1"&&refreshed,
                "before="+initial+" after="+window.matchCount.Text);
            window.CloseSearch();

            const string largeHead="first [tag][id]\nsecond [tag][id]\n";
            var fixture=new StringBuilder(largeHead);
            string filler=new string('x',96)+"\n";
            for(int i=0;i<350;i++)fixture.Append(filler);
            window.SetText(fixture.ToString());
            LongLineBench.Idle();
            largeSession=window.livePreview;
            doc=window.source.Document;
            largeSession.Info(doc.GetLineByNumber(1));
            bool seeded=WaitForRound20Search(window,delegate{return largeSession.CurrentReferenceDestinations()!=null;});
            publish.Invoke(largeSession,new object[]{emptyIds,doc.Version});
            largeSession.ReleaseVisibleSearchCache();
            bool changedInProjection=false;
            largeSession.BeforeVisibleProjectionSlicesProbe=delegate{
                largeSession.BeforeVisibleProjectionSlicesProbe=null;
                changedInProjection=true;
                window.Dispatcher.BeginInvoke(new Action(delegate{publish.Invoke(largeSession,new object[]{definedIds,doc.Version});}));
            };
            window.OpenSearch(false);
            window.source.Select(0,0);
            window.query.Text="tag";
            window.FindNext(true);
            bool queued=window.pendingSearchDirection==-1;
            bool finished=WaitForRound20Search(window,delegate{
                return window.LargeSearchCurrent()&&window.pendingSearchDirection==0&&window.matchCount.Text=="2 / 2";
            });
            assertCase("r20-01.large-search-restarts-after-generation-cancel-with-previous",
                seeded&&queued&&changedInProjection&&finished&&window.source.SelectionStart==largeHead.LastIndexOf("tag",StringComparison.Ordinal)&&
                window.source.SelectionLength==3,"seeded="+seeded+" queued="+queued+" changed="+changedInProjection+" count="+window.matchCount.Text+" start="+window.source.SelectionStart);
        }finally{
            if(largeSession!=null)largeSession.BeforeVisibleProjectionSlicesProbe=null;
            if(window.searchHost.Visibility==System.Windows.Visibility.Visible)window.CloseSearch();
            hideMarkers=oldHide;
            window.UpdateLivePreview();
        }
    }
    static void VerifyProjectionScanBudget(MainWindow window,Action<string,bool,string> assertCase){
        bool oldHide=hideMarkers;
        try{
            hideMarkers=true;
            window.UpdateLivePreview();
            var head=new StringBuilder("intro\n\n<table>\n");
            for(int i=0;i<300;i++)head.Append("<tr><td>r</td></tr>\n");
            head.Append("</table>\n\n");
            string start=head.ToString();
            const string tail="**x** and [x][id]\n\n[id]: https://example.com/x\n";
            const string replaced="**y** and [y][id]\n\n[id]: https://example.com/x\n";
            const string warm="x and x\n\n";
            for(int pass=0;pass<2;pass++){
                bool scoped=pass==1;
                string tag="projection.html-table-warmup."+(scoped?"selection":"document");
                window.OpenSearch(false);
                window.ShowReplace();
                window.query.Text="";
                window.SetText(start+tail);
                var session=window.livePreview;
                var doc=window.source.Document;
                int bodyLine=doc.GetLineByOffset(start.Length).LineNumber;
                session.QueueBlockWarmup(doc.LineCount);
                if(scoped){
                    window.source.Select(start.Length,doc.TextLength-start.Length);
                    window.matchSelection.IsChecked=true;
                }
                bool armed=session.AwaitsBlockWarmupProbe(bodyLine);
                var part=session.VisibleProjectionRange(start.Length,doc.TextLength);
                assertCase(tag+".range-hides-markup",armed&&part!=null&&part.Text==warm,"armed="+armed+" text="+(part==null?"null":Md2TxtEscape(part.Text)));
                window.query.Text="x";
                window.replacement.Text="y";
                string count=window.matchCount.Text;
                assertCase(tag+".find",count.EndsWith(" / 2",StringComparison.Ordinal),"count="+count);
                window.StartReplaceAll(false,false);
                LongLineBench.Idle();
                string after=window.source.Text;
                assertCase(tag+".replace-all",after==start+replaced,"got="+Md2TxtEscape(after.Length>start.Length?after.Substring(start.Length):after));
                window.CloseSearch();
            }
            window.SetText(start+tail);LongLineBench.Idle();
            var warmSession=window.livePreview;
            var warmDoc=window.source.Document;
            int definitionLine=warmDoc.GetLineByOffset(start.Length+tail.IndexOf("[id]:",StringComparison.Ordinal)).LineNumber;
            bool registered=WaitForRound20Search(window,delegate{return warmSession.Info(warmDoc.GetLineByNumber(definitionLine)).RefDefinition;});
            var warmPart=warmSession.VisibleProjectionRange(start.Length,warmDoc.TextLength);
            assertCase("projection.reference-warmup.definition-is-hidden",registered&&warmPart!=null&&warmPart.Text==warm,"registered="+registered+" text="+(warmPart==null?"null":Md2TxtEscape(warmPart.Text)));
            const string inserted="first\n";
            warmDoc.Insert(0,inserted);
            var shifted=warmSession.VisibleProjectionRange(start.Length+inserted.Length,warmDoc.TextLength);
            assertCase("projection.reference-warmup.line-added-above",shifted!=null&&shifted.Text==warm,"text="+(shifted==null?"null":Md2TxtEscape(shifted.Text)));
            var large=new StringBuilder();
            for(int i=0;i<ParallelSearchThreshold/2;i++)large.Append("a\n");
            window.SetText(large.Append('\n').Append(tail).ToString());
            window.OpenSearch(false);
            window.query.Text="";
            window.query.Text="x";
            bool found=WaitForRound20Search(window,delegate{return window.LargeSearchCurrent();});
            string largeCount=window.matchCount.Text;
            assertCase("projection.reference-warmup.large-search",found&&largeCount.EndsWith(" / 2",StringComparison.Ordinal),"found="+found+" count="+largeCount);
            window.CloseSearch();
        }finally{
            if(window.searchHost.Visibility==System.Windows.Visibility.Visible)window.CloseSearch();
            hideMarkers=oldHide;
            window.UpdateLivePreview();
        }
        var lines=new StringBuilder();
        for(int i=0;i<Live.CommandBlockScanLimit+300;i++)lines.Append("a\n");
        int at=lines.Length;
        lines.Append("**x**\n");
        var editor=new SourceEditor {Text=lines.ToString()};
        using(var session=Live.Attach(editor,new Live.Settings {Family="Malgun Gothic",FontSize=16,LinePercent=150,HideMarkers=true})){
            var first=session.VisibleProjectionRange(at,at+5);
            var second=session.VisibleProjectionRange(at,at+5);
            assertCase("projection.incomplete-is-withheld-and-not-cached",first==null&&second!=null&&second.Text.StartsWith("x",StringComparison.Ordinal)&&
                second.Text.IndexOf('*')<0,"first="+(first==null?"null":Md2TxtEscape(first.Text))+" second="+(second==null?"null":Md2TxtEscape(second.Text)));
        }
    }
    static bool WaitForRound20Search(MainWindow window,Func<bool> done){
        if(done())return true;
        var frame=new System.Windows.Threading.DispatcherFrame();
        var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background,window.Dispatcher){Interval=TimeSpan.FromMilliseconds(25)};
        var clock=System.Diagnostics.Stopwatch.StartNew();
        timer.Tick+=delegate{if(done()||clock.ElapsedMilliseconds>=5000)frame.Continue=false;};
        timer.Start();
        try{System.Windows.Threading.Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        return done();
    }
    static bool HasHyperlink(System.Windows.Documents.FlowDocument doc){
        if(doc==null)return false;
        return HasHyperlinkBlocks(doc.Blocks);
    }
    static bool HasHyperlinkBlocks(System.Windows.Documents.BlockCollection blocks){
        foreach(System.Windows.Documents.Block block in blocks){
            var p=block as System.Windows.Documents.Paragraph;
            if(p!=null&&HasHyperlinkInlines(p.Inlines))return true;
            var sec=block as System.Windows.Documents.Section;
            if(sec!=null&&HasHyperlinkBlocks(sec.Blocks))return true;
        }
        return false;
    }
    static bool HasHyperlinkInlines(System.Windows.Documents.InlineCollection inlines){
        foreach(System.Windows.Documents.Inline inline in inlines){
            if(inline is System.Windows.Documents.Hyperlink)return true;
            var span=inline as System.Windows.Documents.Span;
            if(span!=null&&HasHyperlinkInlines(span.Inlines))return true;
        }
        return false;
    }
    static void InspectRtf(string rtf,out string plainText,out bool hasItalic,out bool hasBold,out bool hasConsolas){
        plainText="";hasItalic=false;hasBold=false;hasConsolas=false;
        if(String.IsNullOrEmpty(rtf))return;
        var doc=new System.Windows.Documents.FlowDocument();
        using(var stream=new MemoryStream(Encoding.ASCII.GetBytes(rtf))){
            new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd).Load(stream,System.Windows.DataFormats.Rtf);
        }
        plainText=new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd).Text.Replace("\r\n","\n").Replace('\r','\n').TrimEnd('\n');
        InspectRtfBlocks(doc.Blocks,ref hasItalic,ref hasBold,ref hasConsolas);
    }
    static void InspectRtfBlocks(System.Windows.Documents.BlockCollection blocks,ref bool hasItalic,ref bool hasBold,ref bool hasConsolas){
        foreach(System.Windows.Documents.Block block in blocks){
            var p=block as System.Windows.Documents.Paragraph;
            if(p!=null){
                if(p.FontStyle==System.Windows.FontStyles.Italic)hasItalic=true;
                if(p.FontWeight.ToOpenTypeWeight()>=600)hasBold=true;
                if(p.FontFamily!=null&&p.FontFamily.Source.IndexOf("Consolas",StringComparison.OrdinalIgnoreCase)>=0)hasConsolas=true;
                InspectRtfInlines(p.Inlines,ref hasItalic,ref hasBold,ref hasConsolas);
            }else if(block is System.Windows.Documents.Section){
                InspectRtfBlocks(((System.Windows.Documents.Section)block).Blocks,ref hasItalic,ref hasBold,ref hasConsolas);
            }
        }
    }
    static void InspectRtfInlines(System.Windows.Documents.InlineCollection inlines,ref bool hasItalic,ref bool hasBold,ref bool hasConsolas){
        foreach(System.Windows.Documents.Inline inline in inlines){
            var run=inline as System.Windows.Documents.Run;
            if(run!=null){
                if(run.FontStyle==System.Windows.FontStyles.Italic)hasItalic=true;
                if(run.FontWeight.ToOpenTypeWeight()>=600)hasBold=true;
                if(run.FontFamily!=null&&run.FontFamily.Source.IndexOf("Consolas",StringComparison.OrdinalIgnoreCase)>=0)hasConsolas=true;
            }else if(inline is System.Windows.Documents.Span){
                var span=(System.Windows.Documents.Span)inline;
                if(span.FontStyle==System.Windows.FontStyles.Italic)hasItalic=true;
                if(span.FontWeight.ToOpenTypeWeight()>=600)hasBold=true;
                if(span.FontFamily!=null&&span.FontFamily.Source.IndexOf("Consolas",StringComparison.OrdinalIgnoreCase)>=0)hasConsolas=true;
                InspectRtfInlines(span.Inlines,ref hasItalic,ref hasBold,ref hasConsolas);
            }
        }
    }
    static string Md2TxtSnippet(string value,int at){
        int start=at-40;if(start<0)start=0;
        int end=at+40;if(end>value.Length)end=value.Length;
        return value.Substring(start,end-start);
    }
    static string Md2TxtEscape(string value){
        return value.Replace("\r","\\r").Replace("\n","\\n").Replace("\t","\\t");
    }
    static string Md2TxtLargeDocument(){
        var text=new StringBuilder(210000);
        int section=0;
        while(text.Length<200000){
            section++;
            text.Append("# 제목 ").Append(section).Append("\n\n");
            text.Append("본문 **굵게** *기울임* ~~취소~~ `코드` [링크](https://example.com/").Append(section).Append(") 그리고 &amp; 엔티티.\n\n");
            text.Append("- 첫 항목\n  - 둘째 항목\n    1. 셋째 항목\n\n");
            text.Append("> 인용문 **강조**\n> 둘째 줄\n\n");
            text.Append("| a | b | c |\n|---|---|---|\n| 1 | 2 | 3 |\n| x | y | z |\n\n");
            text.Append("```\n코드 ").Append(section).Append("\n```\n\n");
            text.Append("---\n\n");
            text.Append("1. 번호\n2. 번호\n\n");
            text.Append("- [ ] 할 일\n- [x] 끝난 일\n\n");
        }
        return text.ToString();
    }
}}
