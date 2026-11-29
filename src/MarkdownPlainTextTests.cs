using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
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
            // Inline code.
            check("code","`코드`");
            check("code-double","`` a ` b ``");
            check("code-space","` a `");
            check("code-tick-only","`` ` ``");
            check("code-entity","`&amp;`");
            check("code-unclosed","`코드");
            // Links and images.
            check("link","[텍스트](https://example.com/a)");
            check("link-empty-url","[a]()");
            check("link-in-heading","## [링크](https://example.com)");
            check("image-relative","![대체](img.png)");
            check("image-empty-alt","![](img.png)");
            check("image-marked-alt","![*a* _b_](x.png)");
            // Inline HTML.
            check("span","<span style=\"color:red\">빨강</span>");
            check("span-nested","<span a><span b>x</span></span>");
            check("span-unclosed","<span a>닫히지 않음");
            check("font","<font color=red>글자</font>");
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
                {"heading-in-list-not-heading-bare","- ##","- ##"}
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
            check("list-quote-under-content-column","1. a\n  > b");
            check("list-quote-holding-list-stays-quote","- a\n  > - b");
            // A setext heading ("b" over "===") indented to an open item's content column is a heading inside that item and the
            // list stays open: the numbers go on past it. Its underline at column 0 ends the list, as it always did.
            string[,] setextForms={
                {"list-setext-continuation-keeps-numbers","1. a\n   b\n   ===\n1. c","1. a\n   b\n2. c"},
                {"list-setext-h2-keeps-list","- a\n  b\n  ---\n- c","- a\n  b\n- c"},
                {"list-setext-underline-column-zero-ends-list","1. a\n   b\n===\n1. c","1. a\n   b\n1. c"},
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
            check("fence-tab-ref","\t```\n[x]: https://example.com\n\t```\n[x]");
            // [TOC] directive parity with Markdown.Parse oracle (empty when no headings, expands headings otherwise).
            check("toc-alone","[TOC]");
            check("toc-with-heading","# 제목\n\n[TOC]");
            // #4: real PUA U+E000..U+E01F and noncharacter U+FDD0 survive backslash-escape protection.
            check("pua-e000-literal","\uE000 \uE01F \\*esc\\* `\uE000 \\*` \uFDD0\uE000");
            // #9: literal ``` inside YAML front matter does not hide reference definitions below.
            // MD->TXT keeps YAML front matter as source lines (the renderer oracle hides it), so this case is checked directly: the ``` inside it must not hide the [ref] definition below.
            {string fmActual=MarkdownPlainText.Convert("---\nnote: |\n  ```\n---\n\nSee [ref].\n\n[ref]: https://example.com");bool fmOk=String.Equals(fmActual,"---\nnote: |\n  ```\n---\n\nSee ref.\n\n",StringComparison.Ordinal);if(fmOk)passed++;else failed++;report.Append(fmOk?"PASS ":"FAIL ").Append("frontmatter-fence-ref").Append(fmOk?"":" actual="+Md2TxtEscape(fmActual)).Append('\n');}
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
            check("reference-link","문장 [텍스트][a]\n\n[a]: https://example.com");
            check("reference-shortcut","[a]\n\n[a]: x");
            check("reference-undefined","[없음]");
            check("reference-empty-id","[텍스트][]\n\n[텍스트]: x");
            check("footnote","본문[^1]\n\n[^1]: 각주");
            check("footnote-multiline","[^1]: 첫 줄\n    둘째 줄");
            // Unicode.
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
            string[] viewNames={"basic","live"};
            bool[] viewHide={true,false};
            for(int v=0;v<2;v++){
                string tag="selcopy."+viewNames[v];
                MainWindow.hideMarkers=viewHide[v];
                window.UpdateLivePreview();LongLineBench.Idle();
                bool hideOk=viewHide[v]?window.livePreview.Options.HideMarkers:(MarkdownLivePreview.Settings.HideMarkersFromEnvironment()||!window.livePreview.Options.HideMarkers);
                assertCase(tag+".attached",window.LivePreviewAttached&&hideOk,"attached="+window.LivePreviewAttached);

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
                string[] cellExpectedPaste={"---","```","\\[TOC\\]","\\# Title","\\> quote","3. item","bold"};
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
                string literalExpectedPlain="\\# header\n---\n\\*\\*stars\\*\\*\n\\> text";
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
