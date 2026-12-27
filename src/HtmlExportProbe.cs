using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace MDNote {
// --htmlexport-probe <dir>: File > Save As > HTML 파일 (*.html). Runs HtmlExporter.Convert (Save As's own converter) on a
// sample that holds every Markdown form the app draws and checks the key fragments, the title rule, the image
// path rewrite for every folder relation, the file encoding and a 4,000,000 character timing. No window, no
// dialog, no clipboard. The sample page is saved as <dir>\sample.html for a later look in a browser. The last
// section drives Save As in a hidden window (SaveTargetPicker stands in for the file type list).
static class HtmlExportProbe {
    static readonly StringBuilder Report=new StringBuilder();
    static bool All=true;static int Passes,Fails;

    static void Check(string name,bool ok,string detail){
        if(ok)Passes++;else Fails++;
        All&=ok;
        Report.Append(ok?"PASS ":"FAIL ").Append(name);
        if(!ok&&detail!=null&&detail.Length>0)Report.Append(" | ").Append(detail.Replace("\r","").Replace("\n","\\n"));
        Report.Append('\n');
    }
    static string Norm(string html){return html.Replace("\r\n","\n");}
    static bool MakeJunction(string link,string target){
        try{
            var info=new ProcessStartInfo("cmd.exe","/c mklink /J \""+link+"\" \""+target+"\""){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,WindowStyle=ProcessWindowStyle.Hidden};
            using(var process=Process.Start(info)){
                process.StandardOutput.ReadToEnd();process.StandardError.ReadToEnd();
                process.WaitForExit(10000);
            }
            return Directory.Exists(link);
        }catch(Exception){return false;}
    }
    // One check per fragment; the first missing one names itself in the report.
    static void Has(string name,string html,params string[] fragments){
        string page=Norm(html);
        foreach(string fragment in fragments){
            if(page.IndexOf(fragment,StringComparison.Ordinal)<0){Check(name,false,"missing: "+fragment);return;}
        }
        Check(name,true,null);
    }
    static void Lacks(string name,string html,params string[] fragments){
        string page=Norm(html);
        foreach(string fragment in fragments){
            if(page.IndexOf(fragment,StringComparison.Ordinal)>=0){Check(name,false,"present: "+fragment);return;}
        }
        Check(name,true,null);
    }

    const string Sample=
        "# 제목 *강조* 첫 제목\n"+
        "## 둘째 <제목>\n"+
        "Setext 제목\n"+
        "===\n"+
        "\n"+
        "일반 **굵게** *기울임* ~~취소~~ `인라인 코드` `&amp;` <span style=\"color:#ff0000;font-size:24px\">빨강</span> <font color=\"blue\">파랑</font>\n"+
        "같은 문단 둘째 줄<br>줄바꿈 &copy; &amp; \\*이스케이프\\* a<b <u>밑줄</u> <!-- 숨김 -->\n"+
        "[링크](https://example.com/a_(b) \"제목\") <https://auto.example.com> <me@x.org> [참조][r1] [x](javascript:alert(1))\n"+
        "![그림](img/a%20b.png) ![svg](data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSI0MCIgaGVpZ2h0PSI0MCI+PHJlY3Qgd2lkdGg9IjQwIiBoZWlnaHQ9IjQwIiBmaWxsPSIjMjU2M2QyIi8+PC9zdmc+) ![원격](https://example.com/p.png)\n"+
        "수식은 그대로 $a<b$ 와 $$x^2$$ 와 $x_1 + y_2$ 입니다. <script>alert(1)</script>\n"+
        "\n"+
        "[r1]: https://ref.example.com\n"+
        "\n"+
        "---\n"+
        "\n"+
        "- 항목 1\n"+
        "  - 중첩 a\n"+
        "  - 중첩 b\n"+
        "- 항목 2\n"+
        "\n"+
        "5. 다섯째\n"+
        "6. 여섯째\n"+
        "   - 순서 안 불릿\n"+
        "\n"+
        "- [x] 완료\n"+
        "- [ ] 미완\n"+
        "\n"+
        "> 인용 첫 줄\n"+
        "> > 중첩 인용\n"+
        "> - 인용 안 목록\n"+
        "\n"+
        "```python\n"+
        "print('x < y')\n"+
        "```\n"+
        "~~~\n"+
        "틸데 `코드` & <tag>\n"+
        "~~~\n"+
        "\n"+
        "| 이름 | 값 | 가운데 |\n"+
        "|:---|---:|:---:|\n"+
        "| a | 1 | x |\n"+
        "| b \\| c | 2 |\n"+
        "\n"+
        "각주 문장[^1] 끝.\n"+
        "\n"+
        "[^1]: 각주 본문 **굵게**\n";

    internal static int Run(string outDir){
        string dir=Path.GetFullPath(outDir);Directory.CreateDirectory(dir);
        Report.Append("# htmlexport-probe\n");
        try{RunAll(dir);}
        catch(Exception ex){All=false;Report.Append("EXCEPTION: ").Append(ex.ToString()).Append('\n');}
        Report.Append('\n').Append("SUMMARY: ").Append(All?"PASS":"FAIL").Append(" passes=").Append(Passes).Append(" fails=").Append(Fails).Append('\n');
        string body=Report.ToString();
        string stale=Path.Combine(dir,All?"htmlexport-probe-FAIL.txt":"htmlexport-probe-PASS.txt");
        try{if(File.Exists(stale))File.Delete(stale);}catch(Exception){}
        try{File.WriteAllText(Path.Combine(dir,"htmlexport-probe.txt"),body,new UTF8Encoding(false));}catch(Exception){}
        try{File.WriteAllText(Path.Combine(dir,All?"htmlexport-probe-PASS.txt":"htmlexport-probe-FAIL.txt"),body,new UTF8Encoding(false));}catch(Exception){}
        return All?0:1;
    }

    static void RunAll(string dir){
        string docDir=Path.Combine(dir,"doc"),imgDir=Path.Combine(docDir,"img");
        Directory.CreateDirectory(imgDir);
        File.WriteAllText(Path.Combine(imgDir,"a b.png"),"x");   // the sample page links this name; the file only has to exist for a browser
        string documentPath=Path.Combine(docDir,"sample.md");
        string samplePath=Path.Combine(dir,"sample.html");
        string html=HtmlExporter.Convert(Sample,documentPath,samplePath,"ko");
        HtmlExporter.WriteFile(samplePath,html);
        string page=Norm(html);

        // ---- page frame ----
        Has("frame",html,"<!DOCTYPE html>\n","<html lang=\"ko\">","<meta charset=\"utf-8\">","<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">","<style>","</style>","</html>\n");
        Lacks("frame-no-script",html,"<script","javascript:","<link ","http-equiv");
        Has("lang-en",HtmlExporter.Convert("x","","","en"),"<html lang=\"en\">");
        Has("lang-zh",HtmlExporter.Convert("x","","","zh-TW"),"<html lang=\"zh-TW\">");

        // ---- inline ----
        Has("n29-07-emoji-text-runs",HtmlExporter.Convert(":smile: \\:smile: `:smile:` &#58;smile:","",""),
            "<p>\U0001F604 :smile: <code>:smile:</code> \U0001F604</p>");
        Has("heading-1",html,"<h1 id=\"제목-강조-첫-제목\">제목 <em>강조</em> 첫 제목</h1>");
        Has("heading-2-escaped",html,"<h2 id=\"둘째-제목\">둘째 &lt;제목&gt;</h2>");
        Has("heading-setext",html,"<h1 id=\"setext-제목\">Setext 제목</h1>");
        Has("bold-italic-strike",html,"<strong>굵게</strong>","<em>기울임</em>","<del>취소</del>");
        Has("inline-code",html,"<code>인라인 코드</code>","<code>&amp;amp;</code>");
        Has("span-style",html,"<span style=\"color:#ff0000;font-size:24px;\">빨강</span>");
        Has("font-color",html,"<span style=\"color:blue;\">파랑</span>");
        Has("entities-escapes",html,"©"," &amp; ","*이스케이프*");
        Lacks("escapes-not-italic",html,"<em>이스케이프</em>");
        // Sol r5 #4: real PUA U+E000..U+E01F and U+FDD0 survive HTML export instead of decoding to '!'/'~'.
        string puaHtml=Norm(HtmlExporter.Convert("\uE000 \uE01F \\*esc\\* `\uE000 \\*` \uFDD0\uE000","","",null));
        Has("pua-e000-preserved",puaHtml,"<p>\uE000 \uE01F *esc* <code>\uE000 \\*</code> \uFDD0\uE000</p>");
        Lacks("pua-e000-not-bang",puaHtml,"<p>!");
        string codeBackslashHtml=Norm(HtmlExporter.Convert("Use `C:\\Users\\` and **`` a\\`b\\ ``** with \\*text\\*.","","",null));
        Has("inline-code-backslashes-literal",codeBackslashHtml,"<p>Use <code>C:\\Users\\</code> and <strong><code>a\\`b\\</code></strong> with *text*.</p>");
        // Opus r6 #5: inline <pre>...</pre> inside a paragraph restores protected escapes (keeping backslashes
        // verbatim like line-only <pre> and never leaking U+FDD0 sentinels into HTML output).
        string inlinePreHtml=Norm(HtmlExporter.Convert("foo <pre>a\\*b &amp; <x> \uE000 \uFDD0</pre> bar","","",null));
        Has("inline-pre-escapes",inlinePreHtml,"<p>foo <pre>a\\*b &amp;amp; &lt;x&gt; \uE000 \uFDD0</pre> bar</p>");
        Lacks("inline-pre-no-sentinel",inlinePreHtml,"\uFDD0\uE009");
        string inlinePreAttrHtml=Norm(HtmlExporter.Convert("foo <pre title=\"a\\*b\">x\\*y</pre> bar","","",null));
        Has("inline-pre-attr-escapes",inlinePreAttrHtml,"<p>foo <pre title=\"a\\*b\">x\\*y</pre> bar</p>");
        Lacks("inline-pre-attr-no-sentinel",inlinePreAttrHtml,"\uFDD0");
        string singlePreHtml=Norm(HtmlExporter.Convert("<pre>a\\*b &amp; <x> \uE000 \uFDD0</pre>","","",null));
        Has("singleline-pre-escapes",singlePreHtml,"<pre>a\\*b &amp;amp; &lt;x&gt; \uE000 \uFDD0</pre>\n");
        Lacks("singleline-pre-no-sentinel",singlePreHtml,"\uFDD0\uE009");
        string rawCodeHtml=HtmlExporter.Convert("<code>C:\\</code> <tt>\\*</tt> <samp>\\&amp;</samp> <var>\\_</var>\n\n<pre>C:\\</pre>\n\nBefore <pre>\\* C:\\</pre> after","","",null);
        Has("raw-html-code-backslashes",rawCodeHtml,"<code>C:\\</code> <tt>\\*</tt> <samp>\\&amp;</samp> <var>\\_</var>","<pre>C:\\</pre>\n","Before <pre>\\* C:\\</pre> after");
        string labelTickHtml=HtmlExporter.Convert("[link `a](https://example.com) `b\\*c`\n\n[ref `d][id] `e\\*f`\n\n[id]: https://example.com/ref","","",null);
        Has("link-label-backtick-bounds",labelTickHtml,"<a href=\"https://example.com\">link `a</a> <code>b\\*c</code>","<a href=\"https://example.com/ref\">ref `d</a> <code>e\\*f</code>");
        Has("link-label-matched-code-and-escaped-bracket",HtmlExporter.Convert("[a\\] `b\\*c`](https://example.com) `d\\*e`","","",null),"<a href=\"https://example.com\">a] <code>b\\*c</code></a> <code>d\\*e</code>");
        Has("highlight-past-noncloser",HtmlExporter.Convert("==a == b== and == x ==","","",null),"<p><mark>a == b</mark> and == x ==</p>");
        Has("br-token",html,"둘째 줄<br>줄바꿈");
        /* 2.4.0: GitHub-allowed inline tags (<u>, <sup>, <kbd>…) pass through; anything else stays escaped */
        Has("raw-html-escaped",html,"a&lt;b","<u>밑줄</u>","&lt;script&gt;alert(1)&lt;/script&gt;");
        Lacks("comment-hidden",html,"숨김","<!--");
        Has("link-title",html,"<a href=\"https://example.com/a_(b)\" title=\"제목\">링크</a>");
        Has("autolink",html,"<a href=\"https://auto.example.com\">https://auto.example.com</a>","<a href=\"mailto:me@x.org\">me@x.org</a>");
        Has("reference-link",html,"<a href=\"https://ref.example.com\">참조</a>");
        string referenceProse=HtmlExporter.Convert("[Note]: this is important\n\n[Note]\n\n[ok]: target.md (valid title)\n\n[ok]","","");
        Has("r6-reference-prose-and-title",referenceProse,"<p>[Note]: this is important</p>","<p>[Note]</p>","<a href=\"target.md\" title=\"valid title\">ok</a>");
        Has("inline-flanking-whitespace",HtmlExporter.Convert("** x ** and ~~ y ~~","",""),"<p>** x ** and ~~ y ~~</p>");
        Has("literal-footnote-like-fragment",HtmlExporter.Convert("[7](#mdnote-footnote-example)","",""),"<a href=\"#mdnote-footnote-example\">7</a>");
        string referenceHeadingId=AnchorRule.Slug(MainWindow.OutlineLabel("[Label][r]"));
        Has("resolved-reference-heading-id",HtmlExporter.Convert("[TOC]\n\n# [Label][r]\n\n[r]: /a","",""),"<a href=\"#"+referenceHeadingId+"\">Label</a>","<h1 id=\""+referenceHeadingId+"\"><a href=\"/a\">Label</a></h1>");
        string nestedRef=HtmlExporter.Convert("See [[1]]\n\n[1]: https://example.com","","");
        Has("r10-10-nested-shortcut-reference",nestedRef,"See [<a href=\"https://example.com\">1</a>]");
        string emojiHeading=HtmlExporter.Convert("[TOC]\n\n# :tada: Release\n\n[go](#tada-release)","","");
        Has("r10-14-emoji-heading-anchor",emojiHeading,"<h1 id=\"tada-release\">\U0001F389 Release</h1>","<a href=\"#tada-release\">go</a>");
        string htmlHeadings=HtmlExporter.Convert("[TOC]\n\n<h2 align=\"center\">Intro</h2>\n# Next\n#","","");
        Has("r10-14-html-heading-toc",htmlHeadings,"<h2 id=\"intro\" align=\"center\">Intro</h2>","<a href=\"#intro\">Intro</a>","<a href=\"#next\">Next</a>");
        Lacks("r10-14-empty-heading-not-in-toc",htmlHeadings,"<li></li>");
        Lacks("r6-reference-no-false-link",referenceProse,"href=\"this\"");
        string quoteToc=HtmlExporter.Convert("> [TOC]\n\n[TOC]\n\n# Heading","","");
        Has("r6-quote-toc-literal",quoteToc,"<blockquote>\n<p>[TOC]</p>\n</blockquote>","<nav class=\"toc\"><ul>\n<li><a href=\"#heading\">Heading</a></li>");
        string n29Fence=HtmlExporter.Convert("1. First\n\n   ```js\n   x = 1;\n   ```\n\n1. Second","","");
        Has("n29-08-list-fence-carry",n29Fence,"<li>First<pre><code class=\"language-js\">   x = 1;</code></pre>\n</li>\n<li>Second</li>");
        Check("n29-08-list-fence-single-list",Count(n29Fence,"<ol>")==1&&Count(n29Fence,"<ol start=")==0,n29Fence);
        string n29Outside=HtmlExporter.Convert("1. First\n\n```js\nx = 1;\n```\n\n1. Second","","");
        Check("n29-08-unindented-fence-restarts",Count(n29Outside,"<ol>")==2,n29Outside);
        string n29Math=HtmlExporter.Convert("1. First\n\n   $$\n   x\n   $$\n\n1. Second","","");
        Has("n29-08-list-math-carry",n29Math,"<li>First<pre><code class=\"language-math\">   x</code></pre>\n</li>\n<li>Second</li>");
        Check("n29-08-list-math-single-list",Count(n29Math,"<ol>")==1&&Count(n29Math,"<ol start=")==0,n29Math);
        string r44OneLineMath=HtmlExporter.Convert("1. First\n\n   $$x^2$$\n\n2. Second","","");
        Check("r44-02-list-oneline-math-single-list",Count(r44OneLineMath,"<ol>")==1&&Count(r44OneLineMath,"<ol start=")==0&&r44OneLineMath.Contains("<code class=\"language-math\">x^2</code>"),r44OneLineMath);
        string r44BulletXLink=HtmlExporter.Convert("- [X](https://x.com)","","");
        Check("r44-01-bullet-x-link-not-task",r44BulletXLink.Contains("<li><a href=\"https://x.com\">X</a></li>")&&!r44BulletXLink.Contains("checkbox"),r44BulletXLink);
        string r44DetailsOneLine=HtmlExporter.Convert("<details><summary>제목</summary>\n\n내용\n</details>","","");
        Has("r44-03-details-summary-same-line",r44DetailsOneLine,"<details><summary>제목</summary>","<p>내용</p>","</details>");
        string r56Li=Norm(HtmlExporter.Convert("<ul>\n<li>one\n<li>two\n</ul>","",""));
        Has("r56-html-omitted-li-close",r56Li,"<ul>\n<li>one\n</li>\n<li>two\n</li>\n</ul>");
        string r56Ol=Norm(HtmlExporter.Convert("<ol reversed start=\"5\">\n<li value=\"3\">three\n<li>two\n</ol>","",""));
        Has("r56-html-omitted-li-ol-attributes",r56Ol,"<ol reversed start=\"5\">\n<li value=\"3\">three\n</li>\n<li>two\n</li>\n</ol>");
        string r56Nested=Norm(HtmlExporter.Convert("<ul>\n<li>outer\n<ul>\n<li>inner\n</ul>\n<li>next\n</ul>","",""));
        Has("r56-html-omitted-li-nested",r56Nested,"<li>outer\n<ul>\n<li>inner\n</li>\n</ul>\n</li>\n<li>next\n</li>\n</ul>");
        string w290LongUl=Norm(HtmlExporter.Convert("<ul>\n"+String.Concat(System.Linq.Enumerable.Repeat("<li>x\n",MarkdownLivePreview.HtmlLineLimit+50))+"</ul>\nafter","",""));
        Check("w290-html-long-ul",Count(w290LongUl,"<li>")==MarkdownLivePreview.HtmlLineLimit+50&&Count(w290LongUl,"</li>")==MarkdownLivePreview.HtmlLineLimit+50&&w290LongUl.Contains("</li>\n</ul>\n<p>after</p>"),w290LongUl.Length>400?w290LongUl.Substring(w290LongUl.Length-400):w290LongUl);
        string w290LongOl=Norm(HtmlExporter.Convert("<ol>\n"+String.Concat(System.Linq.Enumerable.Repeat("<li>x\n",MarkdownLivePreview.HtmlLineLimit+50))+"</ol>","",""));
        Check("w290-html-long-ol",Count(w290LongOl,"</li>")==MarkdownLivePreview.HtmlLineLimit+50&&w290LongOl.Contains("</li>\n</ol>"),w290LongOl.Length>400?w290LongOl.Substring(w290LongOl.Length-400):w290LongOl);
        Has("w290-html-div-closes-list",Norm(HtmlExporter.Convert("<div>\n<ul>\n<li>a\n</div>\nafter","","")),"<li>a\n</li>\n</ul>\n</div>");
        string w290Adjacent=Norm(HtmlExporter.Convert("<ul>\n<li>one</li><li>two</li><!-- c -->\n</ul>","",""));
        Has("w290-html-adjacent-li",w290Adjacent,"<li>one</li>\n<li>two</li>\n</ul>");
        Lacks("w290-html-adjacent-li-no-literal",w290Adjacent,"&lt;/li&gt;","&lt;li&gt;");
        string w290MultiLi=Norm(HtmlExporter.Convert("<ul>\n<li>First\n second</li>\n<li>Next</li>\n</ul>","",""));
        Has("w290-html-multiline-li",w290MultiLi,"second</p>\n</li>\n<li>Next</li>\n</ul>");
        Lacks("w290-html-multiline-li-no-literal",w290MultiLi,"&lt;/li&gt;");
        string w290Heading=Norm(HtmlExporter.Convert("[TOC]\n\n<h1 align=\"center\">\nTitle\n</h1>","",""));
        Has("w290-html-multiline-heading",w290Heading,"<h1 id=\"title\" align=\"center\">Title</h1>","<a href=\"#title\">Title</a>","<title>Title</title>");
        Lacks("w290-html-multiline-heading-no-p",w290Heading,"<p>Title</p>");
        Has("w290-quote-then-details",Norm(HtmlExporter.Convert("> quote\n<details>\n<summary>S</summary>\n\nbody\n</details>","","")),"</blockquote>\n<details>");
        Has("w290-quote-then-h1",Norm(HtmlExporter.Convert("> quote\n<h1>T</h1>","","")),"</blockquote>\n<h1");
        string w290Table=Norm(HtmlExporter.Convert("| a | b |\n| --- | --- |\n| <code>x | <b>b</b> |","",""));
        Has("w290-table-cell-html-isolated",w290Table,"<b>b</b>");
        string w290Math=Norm(HtmlExporter.Convert("<b>$x<i + 1$ and $j>0$</b>","",""));
        Check("w290-inline-math-hides-tags",w290Math.Contains("<b>")&&w290Math.Contains("</b>")&&!w290Math.Contains("<i>"),w290Math);
        string w290Txt=MarkdownPlainText.Convert("<ul>\n<li>First item\ncontinued</li>\n<li>one</li><li>two</li>\n</ul>");
        Check("w290-txt-unclosed-li",!w290Txt.Contains("<li")&&!w290Txt.Contains("</li>")&&w290Txt.Contains("First item\ncontinued\none\ntwo"),w290Txt);
        string w290LiHeading=Norm(HtmlExporter.Convert("<ul>\n<li>\n## Setup</li>\n</ul>","",""));
        Check("w290-li-heading-close",w290LiHeading.Contains("<h2 id=\"setup\">Setup</h2>")&&!w290LiHeading.Contains("&lt;/li&gt;"),w290LiHeading);
        string w290TxtLiHeading=MarkdownPlainText.Convert("<ul>\n<li>\n## Setup</li>\n</ul>");
        Check("w290-txt-li-heading-close",w290TxtLiHeading.Trim()=="Setup"&&!w290TxtLiHeading.Contains("</li>"),w290TxtLiHeading);
        string w290QuoteLiSrc="<ul>\n<li>\n> First\n> Second</li>\n</ul>";
        string w290QuoteLiHtml=Norm(HtmlExporter.Convert(w290QuoteLiSrc,"",""));
        string w290QuoteLiTxt=MarkdownPlainText.Convert(w290QuoteLiSrc);
        Check("w290-html-txt-li-multiline-quote-close",
            w290QuoteLiHtml.Contains("<blockquote>")&&w290QuoteLiHtml.Contains("Second")&&!w290QuoteLiHtml.Contains("&lt;/li&gt;")&&
            w290QuoteLiTxt.Contains("First")&&w290QuoteLiTxt.Contains("Second")&&!w290QuoteLiTxt.Contains("</li>"),
            "html=["+w290QuoteLiHtml+"] txt=["+w290QuoteLiTxt+"]");
        string w290QuoteCodeSrc="<ul>\n<li>\n> ```html\n> <li>Example</li>\n> ```\n</li>\n</ul>";
        string w290QuoteCodeHtml=Norm(HtmlExporter.Convert(w290QuoteCodeSrc,"",""));
        string w290QuoteCodeTxt=MarkdownPlainText.Convert(w290QuoteCodeSrc);
        Check("w290-html-txt-li-quoted-code-keeps-li",
            w290QuoteCodeHtml.Contains("&lt;li&gt;Example&lt;/li&gt;")&&w290QuoteCodeTxt.Contains("<li>Example</li>"),
            "html=["+w290QuoteCodeHtml+"] txt=["+w290QuoteCodeTxt+"]");
        string w290DetList=Norm(HtmlExporter.Convert("<details><summary>Items</summary>\n<ul>\n<li>One\n<li>Two\n</details>","",""));
        Check("w290-details-summary-closes-list",w290DetList.Contains("</ul>\n</details>")&&!w290DetList.EndsWith("</li>\n",StringComparison.Ordinal),w290DetList);
        foreach(string newline in new[]{"\n","\r\n"}){
            string name=newline=="\n"?"-lf":"-crlf";
            Has("s48-p-align-multiline"+name,HtmlExporter.Convert("<p align=\"center\">\n내용\n</p>".Replace("\n",newline),"",""),
                "<article>\n<div align=\"center\">\n<p>내용</p>\n</div>\n</article>");
            Has("s48-p-align-blocks"+name,HtmlExporter.Convert("<p align=\"right\">\n\na\n\n- b\n\n</p>\n\nafter".Replace("\n",newline),"",""),
                "<article>\n<div align=\"right\">\n<p>a</p>\n<ul>\n<li>b</li>\n</ul>\n</div>\n<p>after</p>\n</article>");
            Has("s48-p-closed-by-parent"+name,HtmlExporter.Convert("<div>\n<p align=\"center\">\na\n</div>\n\nafter".Replace("\n",newline),"",""),
                "<article>\n<div>\n<div align=\"center\">\n<p>a</p>\n</div>\n</div>\n<p>after</p>\n</article>");
        }
        const string s48Open="<p align=\"center\">\n",s48Div="<article>\n<div align=\"center\">\n",s48Plain="<article>\n<p align=\"center\">\n",s48Body="<p>Body</p>\n</article>";
        foreach(var row in new[]{
            new[]{"nested","<p align=\"right\">\na\n</p>\nb\n</p>\n\nBody","<div align=\"right\">\n<p>a</p>\n</div>\n<p>b</p>\n</div>\n"+s48Body},
            new[]{"html-list","<ul>\n<li>a</li>\n</ul>\n</p>\n\nBody","<ul>\n<li>a</li>\n</ul>\n</div>\n"+s48Body},
            new[]{"picture","a <picture><b>b</b></picture>\n</p>\n\nBody",""},
            new[]{"fence","```\n</p>\n```\n\n</p>\n\nBody","<pre><code>&lt;/p&gt;</code></pre>\n</div>\n"+s48Body},
            new[]{"math","$$\n</p>\n$$\n\n</p>\n\nBody","<pre><code class=\"language-math\">&lt;/p&gt;</code></pre>\n</div>\n"+s48Body},
            new[]{"pre","<pre>\n</p>\n</pre>\n\n</p>\n\nBody","<pre>\n&lt;/p&gt;\n</pre>\n</div>\n"+s48Body}})
            Has("s48-p-closed-"+row[0],HtmlExporter.Convert(s48Open+row[1],"",""),s48Div+row[2],"</div>\n"+s48Body);
        Has("s48-p-closed-html-table",HtmlExporter.Convert(s48Open+"<table>\n<tr><td>a\n</p>\n</td></tr>\n</table>\n\n</p>\n\nBody","",""),s48Div,"</table></div>\n</div>\n"+s48Body);
        foreach(var row in new[]{
            new[]{"trailing","Title</p>\n\nBody","<p>Title&lt;/p&gt;</p>\n"+s48Body},
            new[]{"trailing-second-row","a\nTitle</p>\n\nBody","<p>a<br>\nTitle&lt;/p&gt;</p>\n"+s48Body},
            new[]{"trailing-item","- Title</p>\n\nBody","<ul>\n<li>Title&lt;/p&gt;</li>\n</ul>\n"+s48Body},
            new[]{"trailing-quote","> Title</p>\n\nBody","<blockquote>\n<p>Title&lt;/p&gt;</p>\n</blockquote>\n"+s48Body},
            new[]{"trailing-text-after","Title</p> Body","<p>Title&lt;/p&gt; Body</p>\n</article>"},
            new[]{"trailing-then-closed","Title</p>\n\nBody\n\n<p align=\"right\">\nx\n</p>","<p>Title&lt;/p&gt;</p>\n<p>Body</p>\n<div align=\"right\">\n<p>x</p>\n</div>\n</article>"},
            new[]{"container-left-open","<div>\na\n</p>\n\nBody","<div>\n<p>a</p>\n</p>\n"+s48Body},
            new[]{"unclosed","a\n\nBody","<p>a</p>\n"+s48Body},
            new[]{"past-line-limit",String.Concat(System.Linq.Enumerable.Repeat("\n",MarkdownLivePreview.HtmlLineLimit))+"</p>\n\nBody","</p>\n"+s48Body}})
            Has("s48-p-plain-"+row[0],HtmlExporter.Convert(s48Open+row[1],"",""),s48Plain+row[2]);
        string s48InDiv=HtmlExporter.Convert("<div>\n"+s48Open+"Title</p>\n\nBody\n</div>","","");
        Has("s48-p-plain-trailing-in-div",s48InDiv,"<article>\n<div>\n<p align=\"center\">\n<p>Title&lt;/p&gt;</p>\n<p>Body</p>\n</div>\n</article>");
        Check("s48-p-trailing-body-not-aligned",!s48InDiv.Contains("<div align"),s48InDiv);
        Has("s48-p-trailing-close-unmatched",HtmlExporter.Convert("Title</p>\n\nBody","",""),"<article>\n<p>Title&lt;/p&gt;</p>\n"+s48Body);
        Has("s48-p-one-line",HtmlExporter.Convert("<p align=\"center\">a</p>","",""),"<article>\n<p align=\"center\">a</p>\n</article>");
        var w290Unicode=new ICSharpCode.AvalonEdit.Document.TextDocument("a\u2028![p](x.png)");
        var w290UnicodeImages=MarkdownLivePreview.ImageSpans(w290Unicode);
        Check("w290-unicode-line-separator-image",w290UnicodeImages.Count==1,"count="+w290UnicodeImages.Count);
        string w290LongLine=new String('a',MarkdownLivePreview.ParseLimit+10)+" ![p](x.png)";
        var w290LongImages=MarkdownLivePreview.ImageSpans(new ICSharpCode.AvalonEdit.Document.TextDocument(w290LongLine),w290LongLine);
        Check("w290-long-line-image-span",w290LongImages.Count==1,"count="+w290LongImages.Count);
        Has("r6-list-carries-over-table",HtmlExporter.Convert("1. a\n| h |\n| --- |\n1. b","",""),"</table></div>\n<ol start=\"2\">\n<li>b</li>");
        Has("r6-list-gap-before-table-resets",HtmlExporter.Convert("1. a\n\n| h |\n| --- |\n1. b","",""),"</table></div>\n<ol>\n<li>b</li>");
        string looseOrdered=Norm(HtmlExporter.Convert("1. 첫째\n2. 둘째\n\n9. 셋째","",""));
        Has("r28-list-source-number-after-blank",looseOrdered,"<ol>\n<li>첫째</li>\n<li>둘째</li>\n<li>셋째</li>\n</ol>");
        string ownedTable=Norm(HtmlExporter.Convert("1. a\n   1. b\n\n      | h |\n      | --- |\n      > note\n   9. c\n9. d","",""));
        Has("r28-nested-list-owns-table-and-quote",ownedTable,"<li>a\n<ol>\n<li>b<div class=\"table-wrap\">","</table></div>\n<blockquote>\n<p>note</p>\n</blockquote>\n</li>\n<li>c</li>\n</ol></li>\n<li>d</li>");
        Has("r28-numbering-does-not-cross-quote",Norm(HtmlExporter.Convert("> 5. in quote\n9. outside","","")),"</blockquote>\n<ol start=\"9\">\n<li>outside</li>");
        string boundedPre=Norm(HtmlExporter.Convert("<pre>\n"+String.Concat(System.Linq.Enumerable.Repeat("raw\n",MarkdownLivePreview.HtmlLineLimit))+"after\n===","",""));
        Has("r28-pre-expiry-resumes-heading",boundedPre,"raw\n</pre>\n<h1 id=\"after\">after</h1>");
        string angleRefHtml=HtmlExporter.Convert("[doc][r]\n![pic][img]\n\n[r]: <my notes).md>\n[img]: <my photo.png>","C:\\docs\\notes.md","C:\\docs\\notes.html",null);
        Has("reference-angle-destinations",angleRefHtml,"<a href=\"my notes).md\">doc</a>","<img src=\"my%20photo.png\" alt=\"pic\">");
        string refImageHtml=HtmlExporter.Convert("![alt][logo] ![logo][] ![logo]\n\n[![logo]](https://example.com/)\n\n![*draft*][missing] ![icon][click](https://example.com/)\n\n[foo][bar\n\n[logo]: logo.png \"Logo title\"\n[foo]: /foo","","");
        const string logoImage="<img src=\"logo.png\" alt=\"logo\" title=\"Logo title\">";
        Has("r21-reference-image-resolved",refImageHtml,"<p><img src=\"logo.png\" alt=\"alt\" title=\"Logo title\"> "+logoImage+" "+logoImage+"</p>",
            "<p><a href=\"https://example.com/\">"+logoImage+"</a></p>");
        Has("r21-reference-image-fallback",refImageHtml,"<p>![<em>draft</em>][missing] ![icon]<a href=\"https://example.com/\">click</a></p>","<p>[foo][bar</p>");
        Has("javascript-link-dropped",html,"</a> x<br>\n<img");   // the label stays as plain text
        Lacks("javascript-link-no-href",html,"href=\"javascript");
        Has("math-plain",html,"$a&lt;b$","$$x^2$$","$x_1 + y_2$");
        Has("r8-math-literal",HtmlExporter.Convert("$\\{a\\} \\|x\\| 100\\% &amp; :smile:$","",""),"$\\{a\\} \\|x\\| 100\\% &amp;amp; :smile:$");
        Has("r8-reference-escaped-title",HtmlExporter.Convert("[docs][r]\n\n[r]: https://example.com \"Say \\\"hi\\\"\"","",""),"<a href=\"https://example.com\" title=\"Say &quot;hi&quot;\">docs</a>");
        string noteSource="First[^n] again[^n] and [link][r].\n\n[^n]: Note body\n\n[r]: https://example.org";
        string noteHtml=HtmlExporter.Convert(noteSource,"","");
        Has("s9-footnote-targets",noteHtml,"<sup><a href=\"#fn-1\" id=\"fnref-1\">1</a></sup>","<p class=\"footnote\" id=\"fn-1\"><a href=\"#fnref-1\">1.</a> Note body</p>","<a href=\"https://example.org\">link</a>");
        Check("s9-footnote-first-reference-id-unique",Count(noteHtml,"id=\"fnref-1\"")==1&&Count(noteHtml,"href=\"#fn-1\"")==2,null);
        Has("n29-02-quoted-reference",HtmlExporter.Convert("> [source]: https://example.com/a","",""),
            "<blockquote>\n<p>[source]: https://example.com/a</p>\n</blockquote>");
        string n29Links=HtmlExporter.Convert("[id]: https://example.com/a\n\n[id]: https://example.com/b","","");
        Has("n29-02-duplicate-link-definition",n29Links,"<p><a href=\"https://example.com/a\">id</a>: https://example.com/b</p>");
        string n29Notes=HtmlExporter.Convert("> [^a]: quoted\n\n[^a]: first\n\n[^a]: second","","");
        Has("n29-02-quoted-and-duplicate-notes",n29Notes,"<blockquote>\n<p>[^a]: quoted</p>\n</blockquote>",
            "id=\"fn-1\"><a href=\"#fnref-1\">1.</a> first</p>","[^a]: second</p>");
        string quotedNote=HtmlExporter.Convert("> [^quoted]: Wrong note\n\n[^n]: Right note\n\nText[^n].","","");
        Has("s10-quoted-note-correct-target",quotedNote,"<p class=\"footnote\" id=\"fn-1\"><a href=\"#fnref-1\">1.</a> Right note</p>","Text<sup><a href=\"#fn-1\" id=\"fnref-1\">1</a></sup>.");
        var quotedIds=new HashSet<string>(StringComparer.Ordinal);bool quotedIdsUnique=true;
        foreach(System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(quotedNote,"\\bid=\"([^\"]*)\""))if(!quotedIds.Add(match.Groups[1].Value))quotedIdsUnique=false;
        Check("s10-quoted-note-unique-id",quotedIdsUnique&&Count(quotedNote,"id=\"fn-1\"")==1&&Count(quotedNote,"id=\"fnref-1\"")==1&&quotedNote.Contains("Wrong note"),quotedNote);
        string duplicateNote=HtmlExporter.Convert("> [^n]: Quoted duplicate\n\n[^n]: First note\n\n[^n]: Later duplicate\n\nText[^n].","","");
        Has("s10-note-registered-location",duplicateNote,"id=\"fn-1\"><a href=\"#fnref-1\">1.</a> First note</p>","Quoted duplicate","Later duplicate");
        Check("s10-note-duplicate-id",Count(duplicateNote,"id=\"fn-1\"")==1&&Count(duplicateNote,"id=\"fnref-1\"")==1,duplicateNote);
        string spacedRef="[Read more][ docs ]\n\n[docs]: https://example.com/";
        Has("s10-spaced-reference-html",HtmlExporter.Convert(spacedRef,"",""),"<a href=\"https://example.com/\">Read more</a>");
        string spacedText=MarkdownPlainText.Convert(spacedRef);
        Check("s10-spaced-reference-txt",spacedText.Contains("Read more")&&!spacedText.Contains("[ docs ]"),spacedText);
        Has("s10-spaced-reference-case-and-fallback",HtmlExporter.Convert("[Docs][   ] [label][ dOcS ]\n\n[ docs ]: https://example.com/","",""),"<a href=\"https://example.com/\">Docs</a>","<a href=\"https://example.com/\">label</a>");
        var spacedPrint=Markdown.ParseForPrint(spacedRef,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,"",null,null);
        var spacedParagraph=spacedPrint.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        bool spacedPrintLink=false;
        if(spacedParagraph!=null)foreach(System.Windows.Documents.Inline item in spacedParagraph.Inlines){
            var link=item as System.Windows.Documents.Hyperlink;
            if(link!=null&&Object.Equals(link.Tag,"https://example.com/"))spacedPrintLink=true;
        }
        Check("s10-spaced-reference-print",spacedPrintLink,null);
        var spacedSegments=new List<MarkdownPlainText.SelectionSegment>();
        spacedSegments.Add(new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text=spacedRef});
        var spacedRich=Markdown.ParseSegmentsForRichCopy(spacedSegments,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,"",null);
        var spacedRichParagraph=spacedRich.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        bool spacedRichLink=false;
        if(spacedRichParagraph!=null)foreach(System.Windows.Documents.Inline item in spacedRichParagraph.Inlines){
            var link=item as System.Windows.Documents.Hyperlink;
            if(link!=null&&Object.Equals(link.Tag,"https://example.com/"))spacedRichLink=true;
        }
        Check("s10-spaced-reference-rich-copy",spacedRichLink,null);
        string noteText=MarkdownPlainText.Convert(noteSource);
        Check("s9-footnote-txt-number",noteText.Contains("First1 again1")&&noteText.Contains("1. Note body"),noteText);
        var notePrint=Markdown.ParseForPrint(noteSource,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,"",null,null);
        string notePrintText=new System.Windows.Documents.TextRange(notePrint.ContentStart,notePrint.ContentEnd).Text;
        var noteParagraph=notePrint.Blocks.FirstBlock as System.Windows.Documents.Paragraph;
        bool notePrintLink=false;
        if(noteParagraph!=null)foreach(System.Windows.Documents.Inline item in noteParagraph.Inlines){
            var link=item as System.Windows.Documents.Hyperlink;
            if(link!=null&&Object.Equals(link.Resources["FootnoteId"],"n"))notePrintLink=true;
        }
        Check("s9-footnote-print-number",notePrintLink&&notePrintText.Contains("First1 again1")&&notePrintText.Contains("1. Note body"),notePrintText);
        string mathSource="Value: $a[0]$ and [0] and `$a[0]$` and <!-- [0] --> <code>[0]</code>\n\n[0]: https://example.org";
        string mathHtml=HtmlExporter.Convert(mathSource,"","");
        Has("s9-reference-opaque-spans",mathHtml,"Value: $a[0]$ and <a href=\"https://example.org\">0</a> and <code>$a[0]$</code> and  <code>[0]</code>");
        Check("s9-reference-math-txt",MarkdownPlainText.Convert(mathSource).Contains("Value: $a[0]$ and 0"),null);
        var mathSegments=new List<MarkdownPlainText.SelectionSegment>();
        mathSegments.Add(new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.Markdown,Text=mathSource});
        var mathPrint=Markdown.ParseSegmentsForRichCopy(mathSegments,16,"Malgun Gothic",System.Windows.Media.Brushes.Black,false,"",null);
        string mathPrintText=new System.Windows.Documents.TextRange(mathPrint.ContentStart,mathPrint.ContentEnd).Text;
        Check("s9-reference-math-rich-copy",mathPrintText.Contains("$a[0]$")&&!mathPrintText.Contains("$a0$"),mathPrintText);
        string longCode=new string('-',9000);
        string encodedLine="\\* **label** `"+longCode+"`";
        string encodedHtml=HtmlExporter.Convert(encodedLine,"","");
        Has("s9-original-length-code-and-bold",encodedHtml,"<p>* <strong>label</strong> <code>"+longCode+"</code></p>");
        string overLine="\\* **label** `"+new string('-',MarkdownLivePreview.ParseLimit)+"`";
        Lacks("s9-oversized-source-not-tokenized",HtmlExporter.Convert(overLine,"",""),"<strong>label</strong>");
        string multilineNote="[^n]: "+encodedLine+"\n    "+new string('x',9000)+" **second**\n\n[r]: https://example.org";
        Has("s9-multiline-original-length",HtmlExporter.Convert(multilineNote,"",""),"<strong>label</strong>","<code>"+longCode+"</code>","<strong>second</strong>");
        Has("s8-escaped-punctuation-flanking",HtmlExporter.Convert("word*\\!*","",""),"<p>word*!*</p>");
        string longNote="[^n]: "+new string('a',9000)+" **first**\n    "+new string('b',9000)+" **second**";
        Has("r8-long-footnote-inline",HtmlExporter.Convert(longNote,"",""),"<strong>first</strong>","<strong>second</strong>");
        string longRefTarget="https://example.com/"+new string('a',16300);
        string longRefLine=new string('x',100)+" **bold** [link][r]";
        string longRefHtml=HtmlExporter.Convert(longRefLine+"\n\n[r]: "+longRefTarget,"","");
        Has("r39-06-txt-leading-blank-preserved",HtmlExporter.Convert("\nFirst paragraph","","",plainText:true),"<pre class=\"plain\">\n\nFirst paragraph</pre>");
        Has("r39-06-txt-no-leading-blank-unchanged",HtmlExporter.Convert("First paragraph","","",plainText:true),"<pre class=\"plain\">First paragraph</pre>");
        Has("r8-long-reference-inline",longRefHtml,"<strong>bold</strong>","<a href=\""+longRefTarget+"\">link</a>");
        Lacks("r8-long-reference-no-raw-bold",longRefHtml,"**bold**");
        string longRefNote="[^n]: "+new string('x',9000)+" **bold** [link][r]\n    "+new string('z',9000)+" **second**\n\n[r]: "+longRefTarget;
        Has("r8-long-reference-multiline",HtmlExporter.Convert(longRefNote,"",""),"<strong>bold</strong>","<strong>second</strong>");
        Has("two-lines-one-paragraph",HtmlExporter.Convert("첫 줄\n둘째 줄","","",null),"<p>첫 줄<br>\n둘째 줄</p>");

        // ---- blocks ----
        Has("hr",html,"<hr>");
        Has("ordered-item-is-not-a-task",HtmlExporter.Convert("1. [x] 완료","",""),"<ol>\n<li>[x] 완료</li>");
        Has("long-number-is-lazy-quote-text",HtmlExporter.Convert("> 문단\n1234567890. 항목","",""),"<blockquote>\n<p>문단<br>\n1234567890. 항목</p>\n</blockquote>");
        Has("non-ascii-number-is-not-a-list",HtmlExporter.Convert("١. 항목","",""),"<p>١. 항목</p>");
        Has("single-line-display-math",HtmlExporter.Convert("$$x+1$$","",""),"<pre><code class=\"language-math\">x+1</code></pre>");
        Has("html-table-list-continuation",HtmlExporter.Convert("1. a\n<table><tr><td>x</td></tr></table>\n1. b","",""),"</table></div>\n<ol start=\"2\">\n<li>b</li>");
        Has("html-table-multiline-list-continuation",HtmlExporter.Convert("4. a\n<table>\n<tr><td>x</td></tr>\n</table>\n\n1. b","",""),"</table></div>\n<ol start=\"5\">\n<li>b</li>");
        Has("html-table-list-gap-before-table-resets",HtmlExporter.Convert("1. a\n\n<table><tr><td>x</td></tr></table>\n1. b","",""),"</table></div>\n<ol>\n<li>b</li>");
        Lacks("oversized-pipe-header-is-not-a-table",HtmlExporter.Convert(new string('a',MarkdownLivePreview.CodeLineLimit)+" | b\n--- | ---","",""),"<div class=\"table-wrap\">");
        Lacks("lazy-quote-toc-is-not-a-directive",HtmlExporter.Convert("> 문단\n[TOC]\n\n# 제목","",""),"<nav class=\"toc\">");
        Has("footnote-indented-body",HtmlExporter.Convert("앞[^a]\n\n[^a]: 첫 줄\n    둘째 줄","",""),"id=\"fnref-1\">1</a>","첫 줄<br>\n둘째 줄</p>");
        Has("ul-nested",html,"<ul>\n<li>항목 1\n<ul>\n<li>중첩 a</li>\n<li>중첩 b</li>\n</ul></li>\n<li>항목 2</li>\n</ul>");
        Has("ol-nested-start",html,"<ol start=\"5\">\n<li>다섯째</li>\n<li>여섯째\n<ul>\n<li>순서 안 불릿</li>\n</ul></li>\n</ol>");
        Has("task-list",html,"<ul class=\"task\">\n<li class=\"task\"><input type=\"checkbox\" disabled checked> 완료</li>\n<li class=\"task\"><input type=\"checkbox\" disabled> 미완</li>\n</ul>");
        Has("quote-nested-list",html,"<blockquote>\n<p>인용 첫 줄</p>\n<blockquote>\n<p>중첩 인용</p>\n</blockquote>\n<ul>\n<li>인용 안 목록</li>\n</ul>\n</blockquote>");
        // Lazy continuation: a line without ">" right after a quote's paragraph line joins that paragraph
        // (the live editor draws it inside the quote); a blank line, a block start, or a blank/heading/list
        // line inside the quote ends it.
        string lazyHtml=Norm(HtmlExporter.Convert("> 인용 하나\n> 인용 둘\n게으른 줄","","",null));
        Has("quote-lazy-continuation",lazyHtml,"<blockquote>\n<p>인용 하나<br>\n인용 둘<br>\n게으른 줄</p>\n</blockquote>");
        Has("n29-09-indented-lazy-quote",Norm(HtmlExporter.Convert("> a\n    b","","")),"<blockquote>\n<p>a<br>\nb</p>\n</blockquote>");
        // A plain line indented to an open item's content column continues that item, and the items
        // deeper than it close (MarkdownPlainText.ContinuationLevel): headings and body lines nest by indent,
        // and the ordered list after them is its own top-level <ol>.
        string contHtml=Norm(HtmlExporter.Convert("- 목록 첫째 항목\n- ## 목록 안 2단계 제목\n  목록 안 본문 한 줄.\n  - ### 한 단계 들어간 목록 안 3단계 제목\n    더 들어간 목록 본문.\n    - #### 두 단계 들어간 4단계 제목\n      가장 깊은 목록 본문.\n1. ### 번호 목록 안 3단계 제목\n   번호 목록 본문.","","",null));
        string[] contTexts={"목록 첫째 항목","목록 안 2단계 제목","목록 안 본문 한 줄.","한 단계 들어간 목록 안 3단계 제목","더 들어간 목록 본문.","두 단계 들어간 4단계 제목","가장 깊은 목록 본문."};
        int[] contDepths={1,1,1,2,2,3,3};
        string contDetail="";bool contOk=true;
        for(int i=0;i<contTexts.Length;i++){
            int body=contHtml.IndexOf("<article>",StringComparison.Ordinal);
            int at=contHtml.IndexOf(contTexts[i],Math.Max(0,body),StringComparison.Ordinal);
            int depth=-1;
            if(at>=0){string before=contHtml.Substring(0,at);depth=Count(before,"<ul")+Count(before,"<ol")-Count(before,"</ul>")-Count(before,"</ol>");}
            if(depth!=contDepths[i]){contOk=false;contDetail+=contTexts[i]+" depth="+depth+" want "+contDepths[i]+"; ";}
        }
        Check("list-continuation-nesting",contOk,contDetail+contHtml);
        int orderedAt=contHtml.IndexOf("<ol",StringComparison.Ordinal);
        string beforeOrdered=orderedAt<0?"":contHtml.Substring(0,orderedAt);
        int orderedBody=contHtml.IndexOf("번호 목록 본문.",StringComparison.Ordinal);
        Check("list-continuation-ordered-separate",orderedAt>0&&Count(contHtml,"<ol")==1&&Count(beforeOrdered,"<ul")==Count(beforeOrdered,"</ul>")&&orderedBody>orderedAt&&orderedBody<contHtml.IndexOf("</ol>",StringComparison.Ordinal),contHtml);
        Check("list-continuation-balance",Count(contHtml,"<ul>")==Count(contHtml,"</ul>")&&Count(contHtml,"<ol")==Count(contHtml,"</ol>")&&Count(contHtml,"<li")==Count(contHtml,"</li>")&&Count(contHtml,"<p>")==Count(contHtml,"</p>"),contHtml);
        Check("quote-lazy-one-blockquote",Count(lazyHtml,"<blockquote>")==1&&Count(lazyHtml,"<p>")==1,"blockquote="+Count(lazyHtml,"<blockquote>")+" p="+Count(lazyHtml,"<p>"));
        Has("quote-lazy-nested",Norm(HtmlExporter.Convert("> > 안쪽\n게으른 줄","","",null)),"<blockquote>\n<blockquote>\n<p>안쪽<br>\n게으른 줄</p>\n</blockquote>\n</blockquote>");
        Has("quote-lazy-ends-at-blank",Norm(HtmlExporter.Convert("> 인용\n\n바깥 문단","","",null)),"<blockquote>\n<p>인용</p>\n</blockquote>\n<p>바깥 문단</p>");
        Has("quote-lazy-not-after-blank-quote-line",Norm(HtmlExporter.Convert("> 인용\n>\n바깥 문단","","",null)),"<blockquote>\n<p>인용</p>\n</blockquote>\n<p>바깥 문단</p>");
        Has("quote-lazy-not-heading",Norm(HtmlExporter.Convert("> a\n# h","","",null)),"<blockquote>\n<p>a</p>\n</blockquote>\n<h1");
        Has("quote-lazy-not-list",Norm(HtmlExporter.Convert("> a\n- b","","",null)),"<blockquote>\n<p>a</p>\n</blockquote>\n<ul>");
        Has("s8-document-quote-before-quoted-list",HtmlExporter.Convert("> Intro\n- > Item quote\n- Next","",""),"<blockquote>\n<p>Intro</p>\n</blockquote>\n<ul>\n<li><blockquote>\n<p>Item quote</p>\n</blockquote></li>\n<li>Next</li>");
        Has("quote-lazy-not-rule",Norm(HtmlExporter.Convert("> a\n***","","",null)),"<blockquote>\n<p>a</p>\n</blockquote>\n<hr>");
        string adjacentRules=Norm(HtmlExporter.Convert("> quote text\n---\n---\n***\n---","","",null));
        Has("setext-guard-quote-and-rules",adjacentRules,"<blockquote>\n<p>quote text</p>\n</blockquote>\n<hr>\n<hr>\n<hr>\n<hr>");
        Lacks("setext-guard-no-false-heading",adjacentRules,"<h2");
        Has("r4-rule-indentation",HtmlExporter.Convert("\t---\n\n　---\n\n- - -","","",null),"<p>\t---</p>\n<p>　---</p>\n<hr>");
        string sharedHeadings=HtmlExporter.Convert("1234567890. a\n===\n١. b\n===\n   Indented\n===\n--\n===","","",null);
        Has("r4-setext-headings",sharedHeadings,"<h1 id=\"1234567890-a\">1234567890. a</h1>","<h1 id=\"١-b\">١. b</h1>","<h1 id=\"indented\">Indented</h1>","<h1 id=\"--\">--</h1>");
        Lacks("r4-setext-not-list",sharedHeadings,"<ol>","<li>");
        Has("quote-lazy-not-fence",Norm(HtmlExporter.Convert("> a\n```\nx\n```","","",null)),"<blockquote>\n<p>a</p>\n</blockquote>\n<pre><code>x</code></pre>");
        Has("quote-lazy-not-after-heading-in-quote",Norm(HtmlExporter.Convert("> # h\n바깥 문단","","",null)),"</blockquote>\n<p>바깥 문단</p>");
        Has("quote-lazy-not-table",Norm(HtmlExporter.Convert("> a\n| x | y |\n|---|---|\n| 1 | 2 |","","",null)),"<blockquote>\n<p>a</p>\n</blockquote>\n<div class=\"table-wrap\">");
        // A quote line indented to an open item's content column is a quote inside that item
        // (MarkdownPlainText.ItemQuoteLine): one <blockquote> in the <li>, not a second quote after the list.
        // Searched after <article> so the page's own style rules cannot match.
        string itemQuoteHtml=Norm(HtmlExporter.Convert("- > ### 목록 안 인용 3단계 제목\n  > 목록 안 인용 본문.","","",null));
        int itemArticle=itemQuoteHtml.IndexOf("<article>",StringComparison.Ordinal);
        string itemQuoteBody=itemArticle<0?itemQuoteHtml:itemQuoteHtml.Substring(itemArticle);
        int itemHeading=itemQuoteBody.IndexOf("목록 안 인용 3단계 제목",StringComparison.Ordinal);
        int itemText=itemQuoteBody.IndexOf("<p>목록 안 인용 본문.</p>",StringComparison.Ordinal);
        int itemClose=itemQuoteBody.IndexOf("</blockquote></li>",StringComparison.Ordinal);
        int itemListEnd=itemQuoteBody.IndexOf("</ul>",StringComparison.Ordinal);
        Check("list-quote-one-blockquote-in-li",Count(itemQuoteBody,"<blockquote>")==1&&Count(itemQuoteBody,"</blockquote>")==1&&Count(itemQuoteBody,"<li>")==1&&itemQuoteBody.IndexOf("<li><blockquote>",StringComparison.Ordinal)>=0&&itemHeading>0&&itemText>itemHeading&&itemClose>itemText&&itemListEnd>itemClose,itemQuoteBody);
        string orderedQuoteBody=Norm(HtmlExporter.Convert("1. > a\n   > b\n1. c","","",null));
        orderedQuoteBody=orderedQuoteBody.Substring(Math.Max(0,orderedQuoteBody.IndexOf("<article>",StringComparison.Ordinal)));
        Check("list-quote-ordered-one-blockquote",Count(orderedQuoteBody,"<blockquote>")==1&&Count(orderedQuoteBody,"<li>")==2&&Count(orderedQuoteBody,"<ol")==1&&orderedQuoteBody.IndexOf("<li><blockquote>\n<p>a<br>\nb</p>\n</blockquote></li>\n<li>c</li>",StringComparison.Ordinal)>=0,orderedQuoteBody);
        string plainItemQuoteBody=Norm(HtmlExporter.Convert("- a\n  > b","","",null));
        plainItemQuoteBody=plainItemQuoteBody.Substring(Math.Max(0,plainItemQuoteBody.IndexOf("<article>",StringComparison.Ordinal)));
        Check("list-quote-after-plain-item",Count(plainItemQuoteBody,"<blockquote>")==1&&plainItemQuoteBody.IndexOf("<li>a<blockquote>\n<p>b</p>\n</blockquote>\n</li>",StringComparison.Ordinal)>=0&&plainItemQuoteBody.IndexOf("<blockquote>",StringComparison.Ordinal)<plainItemQuoteBody.IndexOf("</ul>",StringComparison.Ordinal),plainItemQuoteBody);
        string outsideQuoteBody=Norm(HtmlExporter.Convert("- a\n> b","","",null));
        outsideQuoteBody=outsideQuoteBody.Substring(Math.Max(0,outsideQuoteBody.IndexOf("<article>",StringComparison.Ordinal)));
        Check("list-quote-column-zero-is-own-quote",outsideQuoteBody.IndexOf("<blockquote>",StringComparison.Ordinal)>outsideQuoteBody.IndexOf("</ul>",StringComparison.Ordinal)&&outsideQuoteBody.IndexOf("</ul>",StringComparison.Ordinal)>0,outsideQuoteBody);
        string blankQuoteBody=Norm(HtmlExporter.Convert("- > a\n\n  > b","","",null));
        blankQuoteBody=blankQuoteBody.Substring(Math.Max(0,blankQuoteBody.IndexOf("<article>",StringComparison.Ordinal)));
        Check("list-quote-blank-line-starts-second-quote",Count(blankQuoteBody,"<blockquote>")==2&&Count(blankQuoteBody,"<li>")==1&&Count(blankQuoteBody,"<ul>")==1,blankQuoteBody);
        Has("list-quote-quote-holding-list-unchanged",Norm(HtmlExporter.Convert("> - ##### 인용 안 목록 5단계 제목\n>   인용 안 목록 본문.","","",null)),"<blockquote>\n<ul>\n<li>");
        // A setext heading indented to an open item's content column is an <h1>/<h2> inside that item's <li> and the list goes on
        // (MarkdownPlainText.SetextInItem; the live view keeps the list open on both lines too). Its underline at column 0 ends the list.
        string setextItemHtml=Norm(HtmlExporter.Convert("1. a\n   b\n   ===\n1. c","","",null));
        Has("list-setext-heading-in-item",setextItemHtml,"<li>a\n<h1 id=\"b\">b</h1>\n</li>\n<li>c</li>");
        Check("list-setext-one-ordered-list",Count(setextItemHtml,"<ol")==1&&Count(setextItemHtml,"</ol>")==1,setextItemHtml);
        Has("list-setext-h2-in-item",Norm(HtmlExporter.Convert("- a\n  b\n  ---\n- c","","",null)),"<li>a\n<h2 id=\"b\">b</h2>\n</li>\n<li>c</li>");
        string setextOutHtml=Norm(HtmlExporter.Convert("1. a\n   b\n===\n1. c","","",null));
        Has("list-setext-underline-column-zero-ends-list",setextOutHtml,"</li>\n</ol>\n<h1 id=\"b\">b</h1>");
        Check("list-setext-underline-column-zero-two-lists",Count(setextOutHtml,"<ol")==2,setextOutHtml);
        string atxItemHtml=Norm(HtmlExporter.Convert("- Setup\n\n  ## Windows\n\n  Install the package.\n\n- Verify","","",null));
        Has("list-atx-heading-in-item",atxItemHtml,"<li>Setup\n<h2 id=\"windows\">Windows</h2>\n<p>Install the package.</p>\n</li>\n<li>Verify</li>");
        Check("list-atx-heading-one-list",Count(atxItemHtml,"<ul")==1&&Count(atxItemHtml,"</ul>")==1,atxItemHtml);
        string atxOrderedHtml=Norm(HtmlExporter.Convert("1. Setup\n\n   ## Windows\n\n   Install.\n\n1. Verify","","",null));
        Check("list-atx-heading-ordered-one-list",Count(atxOrderedHtml,"<ol")==1&&Count(atxOrderedHtml,"</ol>")==1&&atxOrderedHtml.IndexOf("<h2 id=\"windows\">Windows</h2>",StringComparison.Ordinal)>0,atxOrderedHtml);
        string atxOutHtml=Norm(HtmlExporter.Convert("- Setup\n\n## Outside\n\n- Verify","","",null));
        Check("list-atx-column-zero-ends-list",Count(atxOutHtml,"<ul")==2&&atxOutHtml.IndexOf("</ul>\n<h2 id=\"outside\">Outside</h2>",StringComparison.Ordinal)>0,atxOutHtml);
        // A GitHub alert as the first quote line inside an item is the alert <div> in the <li>; the same marker on a line joined
        // to the item's open quote is plain text of that blockquote.
        string itemAlertHtml=Norm(HtmlExporter.Convert("- > [!NOTE]\n  > 본문\n- c","","",null));
        Has("list-quote-alert-first-line",itemAlertHtml,"<li><div class=\"markdown-alert markdown-alert-note\">");
        Check("list-quote-alert-first-line-one-box",Count(itemAlertHtml,"markdown-alert-note\">")==1&&Count(itemAlertHtml,"<blockquote>")==0&&Count(itemAlertHtml,"<li")==2,itemAlertHtml);
        string contAlertHtml=Norm(HtmlExporter.Convert("- a\n  > [!NOTE]\n  > 본문\n- c","","",null));
        Has("list-quote-alert-continuation",contAlertHtml,"<li>a<div class=\"markdown-alert markdown-alert-note\">");
        Check("list-quote-alert-continuation-inside-li",Count(contAlertHtml,"markdown-alert-note\">")==1&&Count(contAlertHtml,"<ul>")==1&&contAlertHtml.IndexOf("</div>\n</li>",StringComparison.Ordinal)>contAlertHtml.IndexOf("markdown-alert-note",StringComparison.Ordinal),contAlertHtml);
        string joinedAlertHtml=Norm(HtmlExporter.Convert("- > x\n  > [!NOTE]\n  > y","","",null));
        Check("list-quote-alert-joined-is-text",Count(joinedAlertHtml,"<div class=\"markdown-alert")==0&&Count(joinedAlertHtml,"<blockquote>")==1&&joinedAlertHtml.IndexOf("[!NOTE]",joinedAlertHtml.IndexOf("<article>",StringComparison.Ordinal),StringComparison.Ordinal)>0,joinedAlertHtml);
        string taskAlertHtml=Norm(HtmlExporter.Convert("- [ ] > [!TIP]\n      > 본문\n- c","","",null));
        Check("list-quote-alert-task",taskAlertHtml.IndexOf("<li class=\"task\"><input type=\"checkbox\" disabled> <div class=\"markdown-alert markdown-alert-tip\">",StringComparison.Ordinal)>=0&&Count(taskAlertHtml,"markdown-alert-tip\">")==1,taskAlertHtml);
        string taskQuoteHtml=Norm(HtmlExporter.Convert("- [ ] > a\n      > b\n- [x] c","","",null));
        Check("list-quote-task-second-line-one-blockquote",Count(taskQuoteHtml,"<blockquote>")==1&&taskQuoteHtml.IndexOf("<li class=\"task\"><input type=\"checkbox\" disabled> <blockquote>\n<p>a<br>\nb</p>\n</blockquote></li>",StringComparison.Ordinal)>=0,taskQuoteHtml);
        // A backslash that ends a table cell is a literal backslash (the live view draws it); only the last cell of a row with no
        // closing pipe ends at the source line's end, where a backslash is a hard break that drops.
        string cellBackslashHtml=Norm(HtmlExporter.Convert("| x | y |\n| --- | --- |\n| C:\\p\\ | 폴더 |","","",null));
        Has("table-cell-trailing-backslash",cellBackslashHtml,"<td>C:\\p\\</td>","<td>폴더</td>");
        string openRowBackslashHtml=Norm(HtmlExporter.Convert("| x | y |\n| --- | --- |\n| C:\\p\\ | 폴더\\","","",null));
        Has("table-cell-trailing-backslash-open-row",openRowBackslashHtml,"<td>C:\\p\\</td>","<td>폴더</td>");
        // GitHub alerts / Obsidian callouts: a quote whose first line is "[!TYPE]" becomes the alert <div>.
        string[] alertTypes={"NOTE","TIP","IMPORTANT","WARNING","CAUTION"};
        string[] alertTitles={"Note","Tip","Important","Warning","Caution"};
        for(int a=0;a<alertTypes.Length;a++){
            string alertHtml=Norm(HtmlExporter.Convert("> [!"+alertTypes[a]+"]\n> 본문","","",null));
            Has("alert-"+alertTypes[a].ToLowerInvariant(),alertHtml,"<div class=\"markdown-alert markdown-alert-"+alertTypes[a].ToLowerInvariant()+"\">\n<p class=\"markdown-alert-title\"><svg viewBox=\"0 0 16 16\"","</svg>"+alertTitles[a]+"</p>\n<p>본문</p>\n</div>");
            Lacks("alert-"+alertTypes[a].ToLowerInvariant()+"-not-blockquote",alertHtml,"<blockquote>");
        }
        Has("alert-lowercase",Norm(HtmlExporter.Convert("> [!tip]\n> a","","",null)),"markdown-alert-tip\">","</svg>Tip</p>");
        Has("alert-custom-title",Norm(HtmlExporter.Convert("> [!tip] good *job*\n> a","","",null)),"markdown-alert-tip\">","</svg>good <em>job</em></p>\n<p>a</p>");
        Has("alert-alias-info",Norm(HtmlExporter.Convert("> [!info]\n> a","","",null)),"markdown-alert-note\">","</svg>Info</p>");
        Has("alert-alias-danger",Norm(HtmlExporter.Convert("> [!danger]\n> a","","",null)),"markdown-alert-caution\">","</svg>Danger</p>");
        Has("alert-unknown-type",Norm(HtmlExporter.Convert("> [!foo]\n> a","","",null)),"markdown-alert-note\">","</svg>Foo</p>");
        Has("alert-fold-sign-hidden",Norm(HtmlExporter.Convert("> [!tip]-\n> a","","",null)),"markdown-alert-tip\">","</svg>Tip</p>");
        Has("alert-fold-plus-title",Norm(HtmlExporter.Convert("> [!warning]+ 주의 사항\n> a","","",null)),"markdown-alert-warning\">","</svg>주의 사항</p>");
        Lacks("alert-marker-text-hidden",HtmlExporter.Convert("> [!NOTE]\n> a","","",null),"[!NOTE]");
        Has("alert-lazy-continuation",Norm(HtmlExporter.Convert("> [!NOTE]\n> a\n게으른 줄","","",null)),"</svg>Note</p>\n<p>a<br>\n게으른 줄</p>\n</div>");
        string nestedAlert=Norm(HtmlExporter.Convert("> 바깥\n> > [!NOTE]\n> > 안쪽","","",null));
        Has("alert-nested-inner-only",nestedAlert,"<blockquote>\n<p>바깥</p>\n<div class=\"markdown-alert markdown-alert-note\">","<p>안쪽</p>\n</div>\n</blockquote>");
        Check("alert-nested-one-div",Count(nestedAlert,"<div class=\"markdown-alert")==1&&Count(nestedAlert,"<blockquote>")==1,"div="+Count(nestedAlert,"<div class=\"markdown-alert")+" blockquote="+Count(nestedAlert,"<blockquote>"));
        Has("alert-in-list-item",Norm(HtmlExporter.Convert("- > [!NOTE]","","",null)),"<li><div class=\"markdown-alert markdown-alert-note\">","</svg>Note</p>\n</div></li>");
        Has("quote-plain-unchanged",Norm(HtmlExporter.Convert("> 보통 인용","","",null)),"<blockquote>\n<p>보통 인용</p>\n</blockquote>");
        Lacks("quote-plain-no-alert",Norm(HtmlExporter.Convert("> 보통 인용","","",null)),"<div class=\"markdown-alert");
        string notFirst=Norm(HtmlExporter.Convert("> 가\n> [!NOTE]","","",null));
        Has("alert-marker-not-first-line",notFirst,"<blockquote>\n<p>가<br>\n[!NOTE]</p>\n</blockquote>");
        Lacks("alert-marker-not-first-no-div",notFirst,"<div class=\"markdown-alert");
        Lacks("alert-marker-glued-text-stays-quote",Norm(HtmlExporter.Convert("> [!NOTE]글자","","",null)),"<div class=\"markdown-alert");
        Has("fenced-code-language",html,"<pre><code class=\"language-python\">print('x &lt; y')</code></pre>");
        Has("fenced-code-tilde",html,"<pre><code>틸데 `코드` &amp; &lt;tag&gt;</code></pre>");
        Has("table",html,"<table>","<thead>","<th style=\"text-align:left\">이름</th>","<th style=\"text-align:right\">값</th>","<th style=\"text-align:center\">가운데</th>","<td style=\"text-align:left\">a</td>","<td style=\"text-align:right\">1</td>","<td style=\"text-align:center\">x</td>");
        Has("table-escaped-pipe-and-padding",html,"<td style=\"text-align:left\">b | c</td>","<td style=\"text-align:right\">2</td><td style=\"text-align:center\"></td>");
        Has("footnote",html,"<sup><a href=\"#fn-1\" id=\"fnref-1\">1</a></sup>","<p class=\"footnote\" id=\"fn-1\"><a href=\"#fnref-1\">1.</a> 각주 본문 <strong>굵게</strong></p>");
        Lacks("definition-silent",html,"ref.example.com</p>","[r1]:");
        Has("text-mode",HtmlExporter.Convert("a<b\r\n  c & d","","","ko",null,true),"<pre class=\"plain\">a&lt;b\n  c &amp; d</pre>");
        Has("empty-document",HtmlExporter.Convert("","","",null),"<article>\n</article>");
        string preFenceHtml=Norm(HtmlExporter.Convert("<pre>\n```js\nalert(1)\n</pre>\n\nNormal paragraph\n\n```python\nx = 1\n```","","",null));
        Has("r11-pre-fence-stays-literal",preFenceHtml,"<pre>\n```js\nalert(1)\n</pre>\n","<p>Normal paragraph</p>","<pre><code class=\"language-python\">x = 1</code></pre>");
        Lacks("r11-pre-fence-no-code-tag",preFenceHtml,"<code class=\"language-js\">");
        string mathFenceHtml=Norm(HtmlExporter.Convert("$$\n```\n$$\n\n# Heading After Math","","",null));
        Has("r11-math-fence-stays-literal",mathFenceHtml,"<pre><code class=\"language-math\">```</code></pre>","<h1 id=\"heading-after-math\">Heading After Math</h1>");
        Has("dollar-math-body-is-literal",HtmlExporter.Convert("$$\n# a *b*\n- c <b>x</b> &\n$$\n\nAfter","","",null),"<pre><code class=\"language-math\"># a *b*\n- c &lt;b&gt;x&lt;/b&gt; &amp;</code></pre>\n<p>After</p>");
        Lacks("unclosed-dollar-math-is-not-a-block",HtmlExporter.Convert("$$\n# Heading","","",null),"<pre><code class=\"language-math\">");
        Has("r11-math-backtick-fence-still-code",Norm(HtmlExporter.Convert("```math\nx^2\n```","","",null)),"<pre><code class=\"language-math\">x^2</code></pre>");
        string preRefTocHtml=Norm(HtmlExporter.Convert("<pre>\n[TOC]\n[secret]: https://hidden.invalid\n</pre>\n\n[secret]\n\n[visible]: https://visible.invalid\n\n[visible]","","",null));
        Has("r11-pre-ignores-def-and-toc",preRefTocHtml,"<p>[secret]</p>","<a href=\"https://visible.invalid\">visible</a>");
        Lacks("r11-pre-hides-toc-and-def",preRefTocHtml,"<nav class=\"toc\"","href=\"https://hidden.invalid\"");

        // ---- heading ids: the slug rule of the app's own "#heading" jump (AnchorRule.Slug on the heading's
        // visible text), first of equal headings keeps the plain slug, later ones get -1, -2, ... ----
        string idMd=
            "# Hello World, Again!\n"+
            "## C# & .NET: 100% (v2.0)\n"+
            "### 한글 제목\n"+
            "## 반복\n"+
            "## 반복\n"+
            "## 반복\n"+
            "## 반복 1\n"+
            "## `코드` **굵은** [링크](https://x.test) 끝\n"+
            "## !!!\n"+
            "Dash Title\n"+
            "---\n"+
            "- # 목록 제목\n"+
            "> ## 인용 제목\n"+
            "\n"+
            "[한글](#한글-제목) [대문자](#Hello-World-Again) [인코딩](#%ED%95%9C%EA%B8%80-%EC%A0%9C%EB%AA%A9) [코드](#코드-굵은-링크-끝) [없음](#top) [점](#a.b)\n";
        string idHtml=Norm(HtmlExporter.Convert(idMd,"","",null));
        Has("id-english",idHtml,"<h1 id=\"hello-world-again\">Hello World, Again!</h1>");
        Has("id-punctuation",idHtml,"<h2 id=\"c--net-100-v20\">C# &amp; .NET: 100% (v2.0)</h2>");
        Has("id-korean",idHtml,"<h3 id=\"한글-제목\">한글 제목</h3>");
        Has("id-duplicates",idHtml,"<h2 id=\"반복\">반복</h2>","<h2 id=\"반복-1\">반복</h2>","<h2 id=\"반복-2\">반복</h2>");
        Has("id-duplicate-never-reused",idHtml,"<h2 id=\"반복-1-1\">반복 1</h2>");
        Has("id-inline-formatting-plain-text",idHtml,"<h2 id=\"코드-굵은-링크-끝\"><code>코드</code> <strong>굵은</strong> <a href=\"https://x.test\">링크</a> 끝</h2>");
        Has("id-empty-slug-has-none",idHtml,"<h2>!!!</h2>");
        Has("id-setext-dash",idHtml,"<h2 id=\"dash-title\">Dash Title</h2>");
        Has("id-list-and-quote",idHtml,"<h1 id=\"목록-제목\">목록 제목</h1>","<h2 id=\"인용-제목\">인용 제목</h2>");
        var idSet=new HashSet<string>();bool idUnique=true;
        foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(idHtml,"<h[1-6] id=\"([^\"]*)\"")){if(!idSet.Add(m.Groups[1].Value))idUnique=false;}
        Check("id-all-unique",idUnique&&idSet.Count==11,"ids "+idSet.Count);
        Has("id-link-equals-id",idHtml,"<a href=\"#한글-제목\">한글</a>");
        Has("id-link-lowercased-like-app",idHtml,"<a href=\"#hello-world-again\">대문자</a>");
        Has("id-link-percent-decoded-like-app",idHtml,"<a href=\"#한글-제목\">인코딩</a>");
        Has("id-link-to-formatted-heading",idHtml,"<a href=\"#코드-굵은-링크-끝\">코드</a>");
        Has("id-link-other-kept",idHtml,"<a href=\"#top\">없음</a>","<a href=\"#a.b\">점</a>");
        bool linksResolve=true;string unresolved="";
        foreach(string wanted in new[]{"#한글-제목","#hello-world-again","#코드-굵은-링크-끝"}){
            if(idHtml.IndexOf("id=\""+wanted.Substring(1)+"\"",StringComparison.Ordinal)<0){linksResolve=false;unresolved+=wanted+" ";}
        }
        Check("id-every-slug-link-has-a-heading",linksResolve,unresolved);

        // ---- title rule ----
        Has("title-heading",html,"<title>제목 강조 첫 제목</title>");
        Has("title-escaped",HtmlExporter.Convert("## A & B <c>\n","","",null),"<title>A &amp; B &lt;c&gt;</title>");
        Has("title-file-name",HtmlExporter.Convert("본문만 있다","C:\\docs\\메모 노트.md","C:\\docs\\x.html"),"<title>메모 노트</title>");
        Has("title-fallback",HtmlExporter.Convert("본문만 있다","","C:\\docs\\x.html"),"<title>MDNote</title>");
        Has("title-skips-empty-heading",HtmlExporter.Convert("# \n## 진짜\n","C:\\docs\\메모.md",""),"<title>진짜</title>");
        Has("title-not-from-code",HtmlExporter.Convert("```\n# 코드 안\n```\n","C:\\docs\\메모.md",""),"<title>메모</title>");

        // ---- image paths ----
        string md="![x](pics/a.png)";
        Has("img-same-folder",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md","C:\\docs\\notes\\a.html"),"<img src=\"pics/a.png\" alt=\"x\">");
        Has("img-same-folder-no-html-path",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md",""),"<img src=\"pics/a.png\" alt=\"x\">");
        Has("img-same-folder-keeps-dotdot",HtmlExporter.Convert("![x](../up/a.png)","C:\\docs\\notes\\a.md","C:\\docs\\notes\\b.html"),"src=\"../up/a.png\"");
        Has("img-html-in-subfolder",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md","C:\\docs\\notes\\out\\a.html"),"src=\"../pics/a.png\"");
        Has("img-html-in-sibling-folder",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md","C:\\docs\\site\\a.html"),"src=\"../notes/pics/a.png\"");
        Has("img-html-in-parent-folder",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md","C:\\docs\\a.html"),"src=\"notes/pics/a.png\"");
        Has("img-other-drive",HtmlExporter.Convert(md,"C:\\docs\\notes\\a.md","Z:\\web\\a.html"),"src=\"file:///C:/docs/notes/pics/a.png\"");
        Has("img-absolute-same-drive",HtmlExporter.Convert("![x](C:\\docs\\pics\\z.png)","C:\\docs\\notes\\a.md","C:\\docs\\notes\\out\\a.html"),"src=\"../../pics/z.png\"");
        Has("img-absolute-other-drive",HtmlExporter.Convert("![x](Z:\\pics\\z%20q.png)","C:\\docs\\notes\\a.md","C:\\docs\\notes\\a.html"),"src=\"file:///Z:/pics/z%20q.png\"");
        Has("img-file-uri-input",HtmlExporter.Convert("![x](file:///C:/docs/pics/y.png)","C:\\docs\\notes\\a.md","C:\\docs\\notes\\a.html"),"src=\"../pics/y.png\"");
        Has("img-staged-untitled",HtmlExporter.Convert("![x](C:\\Users\\u\\Documents\\MDNote\\images\\i.png)","","C:\\Users\\u\\Desktop\\p.html"),"src=\"../Documents/MDNote/images/i.png\"");
        Has("img-untitled-relative-unchanged",HtmlExporter.Convert(md,"","C:\\Users\\u\\Desktop\\p.html"),"src=\"pics/a.png\"");
        Has("img-http-unchanged",HtmlExporter.Convert("![x](<https://example.com/a b.png>)","C:\\d\\a.md","Z:\\w\\a.html"),"src=\"https://example.com/a b.png\"");
        Has("img-http-query-escaped",HtmlExporter.Convert("![x](https://example.com/a.png?x=1&y=2)","C:\\d\\a.md","Z:\\w\\a.html"),"src=\"https://example.com/a.png?x=1&amp;y=2\"");
        Has("windows-destination-separators",HtmlExporter.Convert(
            @"![a](C:\_assets\pic.png) ![b](docs\..\img.png) ![c](assets\_cover.png) [d](\\server\_share\a.md) ![e](logo\(dark\).png) [f](https://example.com/a\_b)","",""),
            "src=\"file:///C:/_assets/pic.png\"","src=\"docs/../img.png\"","src=\"assets/_cover.png\"",
            "href=\"file://server/_share/a.md\"","src=\"logo%28dark%29.png\"","href=\"https://example.com/a_b\"");
        string localHash=MarkdownCommands.ImageReference("",@"C:\pics\50%20off#1.png");
        Has("img-absolute-hash-and-percent",HtmlExporter.Convert("![x]("+localHash+")","",@"C:\site\a.html"),"src=\"../pics/50%2520off%231.png\"");
        const string signedImage="https://example.invalid/a%23b.png?sig=x%2By%2Fz%3D&q=1%262";
        Has("img-signed-https-preserves-escapes",HtmlExporter.Convert("![x]("+signedImage+")","",""),"src=\""+signedImage.Replace("&","&amp;")+"\"");
        foreach(string imagePath in new[]{@"C:\pics\50%20off#1.png",@"\\server\share\50%20off#1.png"}){
            Uri imageUri=MarkdownCommands.ResolveImageUri(MarkdownCommands.ImageReference("",imagePath),null);
            bool correct=imageUri!=null&&imageUri.IsFile&&imageUri.LocalPath==imagePath;
            Has("img-file-uri-round-trip "+imagePath,correct?"correct":"wrong","correct");
        }
        Uri explicitFile=MarkdownCommands.ResolveImageUri("file:///C:/pics/50%2520off%231.png",null);
        Has("img-explicit-file-keeps-escaped-name",explicitFile!=null&&explicitFile.LocalPath==@"C:\pics\50%20off#1.png"?"correct":"wrong","correct");
        Uri signedUri=MarkdownCommands.ResolveImageUri(signedImage,null);
        Has("img-renderer-preserves-signed-https",signedUri!=null&&signedUri.AbsoluteUri==signedImage?"correct":"wrong","correct");
        Has("img-data-unchanged",HtmlExporter.Convert("![x](data:image/png;base64,iVBORw0KGgo=)","C:\\d\\a.md","Z:\\w\\a.html"),"src=\"data:image/png;base64,iVBORw0KGgo=\"");
        Has("img-korean-name",HtmlExporter.Convert("![그림](사진/그림.png)","C:\\d\\a.md","C:\\d\\a.html"),"src=\"%EC%82%AC%EC%A7%84/%EA%B7%B8%EB%A6%BC.png\" alt=\"그림\"");
        Has("img-percent-name",HtmlExporter.Convert("![x](a%2350%25.png)","C:\\d\\a.md","C:\\d\\a.html"),"src=\"a%2350%25.png\"");
        Has("img-title-attribute",HtmlExporter.Convert("![x](a.png \"설명\")","C:\\d\\a.md","C:\\d\\a.html"),"src=\"a.png\" alt=\"x\" title=\"설명\"");
        Has("img-space-in-address",HtmlExporter.Convert("![x](my photo.png) ![y](my photo.png \"설명\") ![z](my (1) photo.png)","C:\\d\\a.md","C:\\d\\a.html"),
            "src=\"my%20photo.png\" alt=\"x\"","src=\"my%20photo.png\" alt=\"y\" title=\"설명\"","src=\"my%20%281%29%20photo.png\" alt=\"z\"");
        string spaceAddress,spaceTitle;
        MarkdownPlainText.TargetParts("new file.md",0,11,out spaceAddress,out spaceTitle);
        Check("link-space-in-address",spaceAddress=="new file.md"&&spaceTitle.Length==0,spaceAddress+"|"+spaceTitle);
        MarkdownPlainText.TargetParts("new file.md (title)",0,19,out spaceAddress,out spaceTitle);
        Check("link-space-in-address-title",spaceAddress=="new file.md"&&spaceTitle=="title",spaceAddress+"|"+spaceTitle);
        string fmUnicode="---\ntitle: a\u2028b\u2029c\n---\nBodyLine1\nBodyLine2";
        string fmUnicodeHtml=HtmlExporter.Convert(fmUnicode,"","");
        Has("frontmatter-unicode-linesep-keeps-body",fmUnicodeHtml,"BodyLine1","BodyLine2");
        string fmUnicodeShort="---\ntitle: a\u2028b\u2029c\n---\nOnlyBody";
        Has("frontmatter-unicode-linesep-no-index-oob",HtmlExporter.Convert(fmUnicodeShort,"",""),"OnlyBody");
        string nestedTableToc="[TOC]\n\n<table>\n<tr><td><table><tr><td>x</td></tr></table></td></tr>\n<h2>Summary</h2>\n</table>\n\n## Summary\n";
        string nestedTableTocHtml=HtmlExporter.Convert(nestedTableToc,"","");
        Check("toc-rejected-html-table-id-match",nestedTableTocHtml.Contains("href=\"#summary-1\"")&&nestedTableTocHtml.Contains("id=\"summary-1\""),nestedTableTocHtml);
        Has("img-unsupported-scheme",HtmlExporter.Convert("![x](ftp://h/a.png)","C:\\d\\a.md","C:\\d\\a.html","ko","[이미지: "),"<span class=\"missing-image\">[이미지: x]</span>");
        string fallbackHtml=HtmlExporter.Convert("![a\\*b &amp; :smile: \\:smile:](ftp://example.com/p.png)","","","ko","[이미지 & < :smile:: ");
        Has("img-fallback-text-formatting",fallbackHtml,"<span class=\"missing-image\">[이미지 &amp; &lt; :smile:: a*b &amp; \U0001F604 :smile:]</span>");
        Has("img-sample-page",html,"src=\"doc/img/a%20b.png\" alt=\"그림\"","<img src=\"data:image/svg+xml;base64,","src=\"https://example.com/p.png\" alt=\"원격\"");
        Has("link-relative-cross-drive",HtmlExporter.Convert("[a](other.md#h) [b](#top)","C:\\d\\a.md","Z:\\w\\a.html"),"href=\"file:///C:/d/other.md#h\"","href=\"#top\"");
        Has("link-relative-sibling",HtmlExporter.Convert("[a](other.md?a=1&b=2#h) <a href=\"b.md#h\">b</a>","C:\\docs\\src\\a.md","C:\\docs\\out\\a.html"),"href=\"../src/other.md?a=1&amp;b=2#h\"","href=\"../src/b.md#h\"");

        // ---- file encoding ----
        byte[] bytes=File.ReadAllBytes(samplePath);
        Check("file-no-bom",!(bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF),"first bytes "+(bytes.Length>=3?bytes[0].ToString("X2")+bytes[1].ToString("X2")+bytes[2].ToString("X2"):"?"));
        string decoded=new UTF8Encoding(false,true).GetString(bytes);
        Check("file-utf8-roundtrip",decoded==html&&decoded.Contains("제목"),"decoded length "+decoded.Length+" html length "+html.Length);
        int lf=0,crlf=0;
        for(int i=0;i<decoded.Length;i++){if(decoded[i]=='\n'){lf++;if(i>0&&decoded[i-1]=='\r')crlf++;}}
        Check("file-crlf-only",lf>0&&lf==crlf,"lf="+lf+" crlf="+crlf);

        // ---- guards ----
        var deep=new StringBuilder();
        for(int i=0;i<5000;i++)deep.Append('>');
        deep.Append(" 깊다");
        string deepHtml=null;Exception deepError=null;
        try{deepHtml=HtmlExporter.Convert(deep.ToString(),"","");}catch(Exception ex){deepError=ex;}
        Check("deep-quote-bounded",deepError==null&&deepHtml!=null&&deepHtml.Contains("깊다"),deepError==null?"":deepError.GetType().Name);
        var nested=new StringBuilder();
        for(int i=0;i<200;i++)nested.Append(' ',i*2).Append("- 단계 ").Append(i).Append('\n');
        string nestedHtml=null;deepError=null;
        try{nestedHtml=HtmlExporter.Convert(nested.ToString(),"","");}catch(Exception ex){deepError=ex;}
        Check("deep-list-closes",deepError==null&&nestedHtml!=null&&Count(Norm(nestedHtml),"<ul>")==Count(Norm(nestedHtml),"</ul>")&&Count(Norm(nestedHtml),"<li>")==Count(Norm(nestedHtml),"</li>"),deepError==null?"":deepError.GetType().Name);
        Check("tag-balance-sample",Count(page,"<ul>")+Count(page,"<ul class=\"task\">")==Count(page,"</ul>")&&Count(page,"<ol")==Count(page,"</ol>")&&Count(page,"<li")==Count(page,"</li>")&&Count(page,"<blockquote>")==Count(page,"</blockquote>")&&Count(page,"<table>")==Count(page,"</table>")&&Count(page,"<p>")+Count(page,"<p class")==Count(page,"</p>"),"ul "+Count(page,"<ul")+"/"+Count(page,"</ul>")+" li "+Count(page,"<li")+"/"+Count(page,"</li>")+" p "+Count(page,"<p")+"/"+Count(page,"</p>"));

        // ---- timing: a generated 4,000,000 character document (three runs, milliseconds only) ----
        var big=new StringBuilder(4100000);
        int block=0;
        while(big.Length<4000000){
            block++;
            big.Append("## 제목 ").Append(block).Append("\n\n");
            big.Append("본문 **굵게** *기울임* `코드` [링크](https://example.com/").Append(block).Append(") 와 ![그림](img/p").Append(block).Append(".png) 그리고 <span style=\"color:#2563d2\">색</span> 문장입니다 & < >.\n");
            big.Append("둘째 줄 ~~취소~~ 각주[^").Append(block).Append("] 끝.\n\n");
            big.Append("- 항목 가\n  - 하위 나\n- [x] 완료\n\n> 인용 문장\n\n");
            big.Append("| 이름 | 값 |\n|:--|--:|\n| a | ").Append(block).Append(" |\n\n");
            big.Append("```cs\nint x = ").Append(block).Append(" < 3;\n```\n\n");
            big.Append("[^").Append(block).Append("]: 각주 ").Append(block).Append("\n\n");
        }
        string bigText=big.ToString();
        long[] times=new long[3];int bigLength=0;bool bigOk=true;
        for(int run=0;run<3;run++){
            var clock=Stopwatch.StartNew();
            string bigHtml=HtmlExporter.Convert(bigText,Path.Combine(docDir,"big.md"),Path.Combine(dir,"big.html"),"ko");
            byte[] bigBytes=HtmlExporter.Encode(bigHtml);
            clock.Stop();
            times[run]=clock.ElapsedMilliseconds;bigLength=bigHtml.Length;
            bigOk&=bigHtml.EndsWith("</html>\r\n",StringComparison.Ordinal)&&bigBytes.Length>=bigHtml.Length&&bigHtml.IndexOf("<h2 id=\"제목-"+block+"\">제목 "+block+"</h2>",StringComparison.Ordinal)>0;
        }
        Check("timing-4m-output",bigOk,"html length "+bigLength);
        Report.Append("INFO timing-4m-chars input="+bigText.Length+" blocks="+block+" html="+bigLength+" ms(run1,run2,run3)="+times[0]+","+times[1]+","+times[2]+" (convert + UTF-8 encode, no file write, 3 runs)\n");

        try{SaveAsChecks(dir);}
        catch(Exception ex){Exception inner=ex is TargetInvocationException&&ex.InnerException!=null?ex.InnerException:ex;Check("saveas-no-exception",false,inner.GetType().Name+": "+inner.Message+" "+inner.StackTrace);}
    }
    static int Count(string value,string needle){
        int count=0,at=0;
        while((at=value.IndexOf(needle,at,StringComparison.Ordinal))>=0){count++;at+=needle.Length;}
        return count;
    }

    // ---- Save As > "HTML 파일 (*.html)" (window checks; the file type list is stood in for by SaveTargetPicker: a .html name = the HTML type) ----
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static void Pump(){LongLineBench.Idle();Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));LongLineBench.Idle();}
    static object Peek(MainWindow window,string name){
        FieldInfo field=typeof(MainWindow).GetField(name,Members);
        if(field==null)throw new MissingMemberException("probe: MainWindow has no field '"+name+"'");
        return field.GetValue(window);
    }
    static object Call(MainWindow window,string name,params object[] args){
        MethodInfo method=typeof(MainWindow).GetMethod(name,Members);
        if(method==null)throw new MissingMemberException("probe: MainWindow has no method '"+name+"'");
        return method.Invoke(window,args);
    }
    static bool Dirty(MainWindow window){
        Call(window,"FlushDocumentChanges");
        return (bool)typeof(MainWindow).GetProperty("HasUnsavedChanges",Members).GetValue(window,null);
    }
    static MainWindow NewWindow(){
        var window=new MainWindow {ShowInTaskbar=false,Width=900,Height=700};
        window.Show();window.Left=-20000;Pump();
        DispatcherTimer timer=Peek(window,"recoveryTimer") as DispatcherTimer;if(timer!=null)timer.Stop();
        return window;
    }
    static MainWindow OpenDocument(string file){
        MainWindow window=NewWindow();
        Call(window,"LoadFileCore",file);Call(window,"CaptureTab");Pump();
        window.SetMode(true);Pump();
        return window;
    }
    static void TypeAtEnd(MainWindow window,string text){
        SourceEditor editor=(SourceEditor)Peek(window,"source");editor.Select(editor.Document.TextLength,0);editor.TextArea.PerformTextInput(text);Pump();
    }
    static void CloseDocument(MainWindow window){
        if(window==null)return;
        try{
            Call(window,"FlushDocumentChanges");
            string current=((SourceEditor)Peek(window,"source")).Document.Text;
            typeof(MainWindow).GetField("text",Members).SetValue(window,current);
            typeof(MainWindow).GetField("saved",Members).SetValue(window,current);typeof(MainWindow).GetField("savedTextMode",Members).SetValue(window,typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null));
            typeof(MainWindow).GetField("recoveredDocument",Members).SetValue(window,false);
            typeof(MainWindow).GetField("sourceSnapshotDirty",Members).SetValue(window,false);
            var tabs=(System.Collections.IList)typeof(MainWindow).GetField("documents",Members).GetValue(window);
            foreach(object tab in tabs){tab.GetType().GetField("Saved",Members).SetValue(tab,tab.GetType().GetField("Text",Members).GetValue(tab));tab.GetType().GetField("Recovered",Members).SetValue(tab,false);}
            window.Close();
        }catch(Exception){}
    }
    // Everything the export must leave alone, as one comparable line.
    static string DocumentState(MainWindow window){
        var recent=(List<string>)Peek(window,"recentFiles");
        var tabs=(System.Collections.IList)Peek(window,"documents");
        var encoding=(Encoding)Peek(window,"documentEncoding");
        return "path="+Peek(window,"path")+"|title="+window.Title+"|plain="+Peek(window,"textMode")+"|encoding="+encoding.CodePage+"/"+encoding.GetPreamble().Length
            +"|dirty="+Dirty(window)+"|recent="+String.Join(";",recent.ToArray())+"|tabs="+tabs.Count
            +"|stamp="+Peek(window,"documentFingerprint")+"@"+Peek(window,"documentFingerprintPath")+"|recovered="+Peek(window,"recoveredDocument");
    }
    static bool MenuHasHtml(Menu menu){
        var pending=new Queue<MenuItem>();
        foreach(object entry in menu.Items){var top=entry as MenuItem;if(top!=null)pending.Enqueue(top);}
        while(pending.Count>0){
            MenuItem item=pending.Dequeue();
            string header=Convert.ToString(item.Header)??"";
            if(header.IndexOf("HTML",StringComparison.OrdinalIgnoreCase)>=0||header.IndexOf("내보내기",StringComparison.Ordinal)>=0)return true;
            foreach(object child in item.Items){var sub=child as MenuItem;if(sub!=null)pending.Enqueue(sub);}
        }
        return false;
    }
    static string Read(string file){return File.ReadAllText(file,new UTF8Encoding(false));}
    static void SaveAsChecks(string dir){
        string root=Path.Combine(dir,"saveas");Directory.CreateDirectory(root);
        string exportDir=Path.Combine(root,"exp");Directory.CreateDirectory(exportDir);
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string md=Path.Combine(root,"doc.md"),html=Path.Combine(exportDir,"out.html"),copy=Path.Combine(root,"copy.md");
        File.WriteAllText(md,"# 제목\n\n본문 **굵게** ![그림](img/p.png)\n",new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenDocument(md);
            Check("saveas-file-menu-no-html",!MenuHasHtml((Menu)Peek(window,"topMenu")),"a menu item mentions HTML/내보내기");
            TypeAtEnd(window," 추가");
            string before=DocumentState(window);
            string typed=((SourceEditor)Peek(window,"source")).Document.Text;
            MainWindow.SaveTargetPicker=delegate(string name){return html;};
            bool result;
            try{result=(bool)Call(window,"Save",true);}finally{MainWindow.SaveTargetPicker=null;}
            Pump();
            Check("saveas-html-not-a-save",!result&&(bool)Peek(window,"LastSaveCancelled")&&!(bool)Peek(window,"LastSaveReported"),"Save returned "+result);
            string page=File.Exists(html)?Read(html):"";
            byte[] bytes=File.Exists(html)?File.ReadAllBytes(html):new byte[0];
            Has("saveas-html-written",page,"<!DOCTYPE html>","<h1 id=\"제목\">제목</h1>","<strong>굵게</strong>","추가","<img src=\"../img/p.png\"");
            Check("saveas-html-encoding",bytes.Length>3&&!(bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF)&&page.IndexOf("\r\n",StringComparison.Ordinal)>0&&page.Replace("\r\n","").IndexOf('\n')<0,"bytes="+bytes.Length);
            Check("saveas-html-doc-unchanged",DocumentState(window)==before,"before="+before+" after="+DocumentState(window));
            Check("saveas-html-text-unchanged",((SourceEditor)Peek(window,"source")).Document.Text==typed&&Read(md).IndexOf("추가",StringComparison.Ordinal)<0,"the .md was rewritten or the text changed");
            Check("saveas-html-no-picture-folder",!Directory.Exists(Path.Combine(exportDir,"out")),"a picture folder was made next to the html");

            // The same dialog still saves Markdown: path moves to the copy, the document is clean.
            MainWindow.SaveTargetPicker=delegate(string name){return copy;};
            try{result=(bool)Call(window,"Save",true);}finally{MainWindow.SaveTargetPicker=null;}
            Pump();
            Check("saveas-md-still-saves",result&&File.Exists(copy)&&Read(copy).Replace("\r\n","\n")==typed.Replace("\r\n","\n"),"saved="+result);
            Check("saveas-md-state",String.Equals(Convert.ToString(Peek(window,"path")),Path.GetFullPath(copy),StringComparison.OrdinalIgnoreCase)&&!Dirty(window),"path="+Peek(window,"path"));
        }finally{MainWindow.SaveTargetPicker=null;CloseDocument(window);}

        // A TXT document: HTML is allowed and the page is the plain-text one.
        string txt=Path.Combine(root,"note.txt"),txtHtml=Path.Combine(root,"note.html");
        File.WriteAllText(txt,"첫 줄 <b>\n  둘째 줄\n",new UTF8Encoding(false));
        window=null;
        try{
            window=OpenDocument(txt);
            string before=DocumentState(window);
            MainWindow.SaveTargetPicker=delegate(string name){return txtHtml;};
            bool result;
            try{result=(bool)Call(window,"Save",true);}finally{MainWindow.SaveTargetPicker=null;}
            Pump();
            string page=File.Exists(txtHtml)?Read(txtHtml):"";
            Has("saveas-txt-html",page,"<pre class=\"plain\">첫 줄 &lt;b&gt;\n  둘째 줄\n</pre>");
            Check("saveas-txt-unchanged",!result&&DocumentState(window)==before&&Read(txt).Replace("\r\n","\n")=="첫 줄 <b>\n  둘째 줄\n","before="+before);
        }finally{MainWindow.SaveTargetPicker=null;CloseDocument(window);}

        // The document's own file is never replaced by its page.
        string own=Path.Combine(root,"own.html");
        File.WriteAllText(own,"<p>원본</p>\n",new UTF8Encoding(false));
        window=null;string notice=null;
        try{
            window=OpenDocument(own);
            MainWindow.SaveTargetPicker=delegate(string name){return own;};
            MainWindow.SaveTargetInUseNotice=delegate(string message){notice=message;};
            bool result;
            try{result=(bool)Call(window,"Save",true);}finally{MainWindow.SaveTargetPicker=null;MainWindow.SaveTargetInUseNotice=null;}
            Pump();
            Check("saveas-html-own-file-refused",!result&&notice!=null&&Read(own)=="<p>원본</p>\n","result="+result+" notice="+notice);
        }finally{MainWindow.SaveTargetPicker=null;MainWindow.SaveTargetInUseNotice=null;CloseDocument(window);}

        SaveAsLinkChecks(root,exportDir,md);
        SaveAsConflictChecks(root,exportDir,md);
        SaveAsStagedPictureChecks(root);
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.U1)]
    static extern bool CreateSymbolicLinkW(string link,string target,uint flags);
    static void SaveAsLinkChecks(string root,string exportDir,string md){
        string id=Guid.NewGuid().ToString("N");
        string ownAlias=Path.Combine(exportDir,"own-alias-"+id+".html");
        string real=Path.Combine(root,"real-"+id+".html"),link=Path.Combine(exportDir,"link-"+id+".html");
        if(!FileAbuseProbe.CreateHardLinkW(ownAlias,md,IntPtr.Zero))throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        string original=Read(md),notice=null;
        MainWindow window=null;
        try{
            window=OpenDocument(md);
            MainWindow.SaveTargetInUseNotice=delegate(string message){notice=message;};
            MainWindow.SaveTargetPicker=delegate(string name){return ownAlias;};
            bool result=(bool)Call(window,"Save",true);
            Check("saveas-html-own-alias-refused",!result&&notice!=null&&Read(md)==original&&Read(ownAlias)==original,"export was not refused or the source changed");
            File.WriteAllText(real,"original target",new UTF8Encoding(false));
            if(!CreateSymbolicLinkW(link,real,2)&&!CreateSymbolicLinkW(link,real,0)){
                int error=System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if(error!=1314)throw new System.ComponentModel.Win32Exception(error);
                Report.AppendLine("SKIP saveas-html-symlink: creating a symbolic link requires Windows Developer Mode or elevation");
                return;
            }
            MainWindow.SaveTargetPicker=delegate(string name){return link;};
            result=(bool)Call(window,"Save",true);
            Check("saveas-html-symlink",!result&&Read(real).StartsWith("<!DOCTYPE html>",StringComparison.Ordinal)&&Read(link)==Read(real)&&(File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0,"the link or its destination did not survive export correctly");
        }finally{MainWindow.SaveTargetPicker=null;MainWindow.SaveTargetInUseNotice=null;CloseDocument(window);}
    }
    static void SaveAsConflictChecks(string root,string exportDir,string md){
        string stamp=DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string appeared=Path.Combine(exportDir,"appeared-"+stamp+".html");
        string moveRace=Path.Combine(exportDir,"moverace-"+stamp+".html");
        string changed=Path.Combine(exportDir,"changed-"+stamp+".html");
        File.WriteAllText(changed,"V1_HTML\r\n",new UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=OpenDocument(md);

            // Destination absent at dialog, created before commit -> blocked by conflict prompt, not overwritten.
            HtmlExporter.WriteObserver=delegate(string phase){
                if(phase=="durable-temp"&&!File.Exists(appeared))File.WriteAllText(appeared,"EXTERNAL_APPEARED\r\n",new UTF8Encoding(false));
            };
            MainWindow.SaveTargetPicker=delegate(string name){return appeared;};
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.No;
            bool res1=(bool)Call(window,"Save",true);
            Pump();
            Check("saveas-html-absent-appeared-conflict",!res1&&MainWindow.ConflictPrompts==1&&(bool)Peek(window,"LastSaveReported")&&Read(appeared)=="EXTERNAL_APPEARED\r\n"&&Directory.GetFiles(exportDir,".mdnote-*.tmp").Length==0,
                "res="+res1+" prompts="+MainWindow.ConflictPrompts+" disk="+Read(appeared));

            // Destination absent until right before File.Move -> move fails and triggers conflict prompt.
            HtmlExporter.WriteObserver=delegate(string phase){
                if(phase=="before-move"&&!File.Exists(moveRace))File.WriteAllText(moveRace,"MOVE_RACE\r\n",new UTF8Encoding(false));
            };
            MainWindow.SaveTargetPicker=delegate(string name){return moveRace;};
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.No;
            bool res2=(bool)Call(window,"Save",true);
            Pump();
            Check("saveas-html-before-move-conflict",!res2&&MainWindow.ConflictPrompts==1&&(bool)Peek(window,"LastSaveReported")&&Read(moveRace)=="MOVE_RACE\r\n"&&Directory.GetFiles(exportDir,".mdnote-*.tmp").Length==0,
                "res="+res2+" prompts="+MainWindow.ConflictPrompts+" disk="+Read(moveRace));

            string sameBytes=Path.Combine(exportDir,"same-bytes-"+stamp+".html");
            string replacement=Path.Combine(exportDir,"replacement-"+stamp+".html");
            byte[] identical=HtmlExporter.Encode("same bytes, different file");
            File.WriteAllBytes(sameBytes,identical);File.WriteAllBytes(replacement,identical);
            HtmlExporter.WriteObserver=delegate(string phase){if(phase=="durable-temp")File.Replace(replacement,sameBytes,null);};
            MainWindow.SaveTargetPicker=delegate(string name){return sameBytes;};
            MainWindow.ConflictPrompts=0;
            bool replaced=(bool)Call(window,"Save",true);
            Check("saveas-html-same-bytes-different-file",!replaced&&MainWindow.ConflictPrompts==1&&Read(sameBytes)=="same bytes, different file","identity change did not trigger conflict or replacement was overwritten");

            // Destination existed at dialog (V1), changed to V2 before commit -> No leaves V2;
            // next Save As starts from V2, changes to V3 before commit -> Yes retries and writes HTML.
            bool racedOnce=false;
            string racePayload="V2_EXTERNAL\r\n";
            HtmlExporter.WriteObserver=delegate(string phase){
                if(phase=="durable-temp"&&!racedOnce){racedOnce=true;File.WriteAllText(changed,racePayload,new UTF8Encoding(false));}
            };
            MainWindow.SaveTargetPicker=delegate(string name){return changed;};
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.No;
            bool res3=(bool)Call(window,"Save",true);
            Pump();
            Check("saveas-html-existing-changed-no",!res3&&MainWindow.ConflictPrompts==1&&Read(changed)=="V2_EXTERNAL\r\n",
                "res="+res3+" prompts="+MainWindow.ConflictPrompts+" disk="+Read(changed));

            racePayload="V3_EXTERNAL\r\n";
            racedOnce=false;
            MainWindow.ConflictPrompts=0;
            MainWindow.ConflictAnswer=MessageBoxResult.Yes;
            bool res4=(bool)Call(window,"Save",true);
            Pump();
            string written=File.Exists(changed)?Read(changed):"";
            Check("saveas-html-existing-changed-retry-yes",!res4&&(bool)Peek(window,"LastSaveCancelled")&&!(bool)Peek(window,"LastSaveReported")&&MainWindow.ConflictPrompts==1&&written.IndexOf("<h1 id=\"제목\">제목</h1>",StringComparison.Ordinal)>=0,
                "res="+res4+" prompts="+MainWindow.ConflictPrompts+" hasTitle="+(written.IndexOf("<h1 id=\"제목\">제목</h1>",StringComparison.Ordinal)>=0));

            // F7: Embedded single-file HTML export tests.
            string f7Dir=Path.Combine(exportDir,"f7-embed-"+stamp);
            string f7ImgDir=Path.Combine(f7Dir,"assets");
            Directory.CreateDirectory(f7ImgDir);
            byte[] pngBytes=new byte[]{0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,0,0,0,0};
            byte[] svgBytes=new UTF8Encoding(false).GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"8\" height=\"8\"></svg>");
            string pngPath=Path.Combine(f7ImgDir,"sample pic.png");
            string svgPath=Path.Combine(f7ImgDir,"icon.svg");
            string bigPath=Path.Combine(f7ImgDir,"big.png");
            string txtPath=Path.Combine(f7ImgDir,"note.txt");
            File.WriteAllBytes(pngPath,pngBytes);
            File.WriteAllBytes(svgPath,svgBytes);
            File.WriteAllBytes(bigPath,new byte[2048]);
            File.WriteAllText(txtPath,"not an image",new UTF8Encoding(false));
            string docPath=Path.Combine(f7Dir,"doc.md");
            string htmlOut=Path.Combine(f7Dir,"out.html");
            string f7Md="[TOC]\n\n# ![hdr](assets/sample%20pic.png) Title\n\n"
                +"![png](assets/sample%20pic.png)\n\n"
                +"<img src=\"assets/icon.svg\" alt=\"svg\">\n\n"
                +"![miss](assets/missing.png)\n\n"
                +"![txt](assets/note.txt)\n\n"
                +"![unc](\\\\server\\share\\x.png)\n";
            var linkedRes=HtmlExporter.ConvertWithReport(f7Md,docPath,htmlOut,"ko","[이미지: ",false,false);
            Check("f7-linked-keeps-paths",linkedRes.EmbeddedCount==0&&linkedRes.SkippedCount==0&&linkedRes.Html.IndexOf("data:image/",StringComparison.Ordinal)<0,
                "emb="+linkedRes.EmbeddedCount+" skip="+linkedRes.SkippedCount);
            var embRes=HtmlExporter.ConvertWithReport(f7Md,docPath,htmlOut,"ko","[이미지: ",false,true);
            string pngB64="data:image/png;base64,"+Convert.ToBase64String(pngBytes);
            string svgB64="data:image/svg+xml;base64,"+Convert.ToBase64String(svgBytes);
            Check("f7-embed-png-and-svg-base64",
                embRes.EmbeddedCount==3&&embRes.SkippedCount==3&&
                embRes.Html.IndexOf(pngB64,StringComparison.Ordinal)>=0&&
                embRes.Html.IndexOf(svgB64,StringComparison.Ordinal)>=0&&
                embRes.Html.IndexOf("<svg xmlns",StringComparison.Ordinal)<0&&
                embRes.Html.IndexOf("assets/missing.png",StringComparison.Ordinal)>=0&&
                File.Exists(pngPath),
                "emb="+embRes.EmbeddedCount+" skip="+embRes.SkippedCount);
            int oldFileCap=HtmlExporter.ProbeMaxImageBytes;
            long oldTotalCap=HtmlExporter.ProbeMaxTotalBytes;
            try{
                HtmlExporter.ProbeMaxImageBytes=1024;
                HtmlExporter.ProbeMaxTotalBytes=25;
                string capMd="![a](assets/sample%20pic.png) ![b](assets/sample%20pic.png) ![c](assets/sample%20pic.png) ![big](assets/big.png)";
                var capRes=HtmlExporter.ConvertWithReport(capMd,docPath,htmlOut,"ko","[이미지: ",false,true);
                Check("f7-per-file-and-total-budget-caps",capRes.EmbeddedCount==2&&capRes.SkippedCount==2,
                    "emb="+capRes.EmbeddedCount+" skip="+capRes.SkippedCount);
            }finally{
                HtmlExporter.ProbeMaxImageBytes=oldFileCap;
                HtmlExporter.ProbeMaxTotalBytes=oldTotalCap;
            }
            string saveAsEmbOut=Path.Combine(f7Dir,"saveas-emb.html");
            File.WriteAllText(docPath,"![p](assets/sample%20pic.png)\n![m](assets/missing.png)\n",new UTF8Encoding(false));
            Call(window,"LoadFileCore",docPath);Pump();
            MainWindow.SaveTargetPicker=delegate(string name){return saveAsEmbOut;};
            MainWindow.SaveTargetHtmlMode=NativeSaveDialog.HtmlExportMode.Embedded;
            try{
                bool embSaveRet=(bool)Call(window,"Save",true);Pump();
                string embWritten=File.Exists(saveAsEmbOut)?Read(saveAsEmbOut):"";
                int skipped=(int)Peek(window,"LastHtmlExportSkipped");
                Check("f7-saveas-embedded-mode-roundtrip",!embSaveRet&&skipped==1&&embWritten.IndexOf(pngB64,StringComparison.Ordinal)>=0&&embWritten.IndexOf("assets/missing.png",StringComparison.Ordinal)>=0,
                    "ret="+embSaveRet+" skipped="+skipped+" hasPng="+(embWritten.IndexOf(pngB64,StringComparison.Ordinal)>=0));
            }finally{
                MainWindow.SaveTargetHtmlMode=NativeSaveDialog.HtmlExportMode.None;
            }

            File.WriteAllBytes(Path.Combine(f7ImgDir,"pic.jfif"),pngBytes);
            File.WriteAllBytes(Path.Combine(f7ImgDir,"copy.png"),pngBytes);
            var jfifRes=HtmlExporter.ConvertWithReport("![j](assets/pic.jfif)",docPath,htmlOut,"ko","[이미지: ",false,true);
            Check("f7-jfif-embeds-as-jpeg",jfifRes.EmbeddedCount==1&&jfifRes.Html.IndexOf("data:image/jpeg;base64,"+Convert.ToBase64String(pngBytes),StringComparison.Ordinal)>=0,
                "emb="+jfifRes.EmbeddedCount);
            var rootRes=HtmlExporter.ConvertWithReport("![r](/assets/x.png)",docPath,htmlOut,"ko","[이미지: ",false,true);
            Check("f7-root-relative-not-embedded",rootRes.EmbeddedCount==0&&rootRes.Html.IndexOf("data:image/",StringComparison.Ordinal)<0&&rootRes.Html.IndexOf("\"/assets/x.png\"",StringComparison.Ordinal)>=0,
                "emb="+rootRes.EmbeddedCount);
            var rootRebase=HtmlExporter.ConvertWithReport("![r](/assets/x.png)",docPath,Path.Combine(f7Dir,"sub","out.html"),"ko","[이미지: ",false,false);
            Check("f7-root-relative-kept-on-rebase",rootRebase.Html.IndexOf("\"/assets/x.png\"",StringComparison.Ordinal)>=0&&rootRebase.Html.IndexOf("../assets/x.png",StringComparison.Ordinal)<0&&rootRebase.Html.IndexOf("file:///",StringComparison.Ordinal)<0,
                "html lacks preserved root path");
            var wildRes=HtmlExporter.ConvertWithReport("![w](assets/s*.png)",docPath,htmlOut,"ko","[이미지: ",false,true);
            Check("f7-wildcard-image-name-rejected",wildRes.EmbeddedCount==0&&wildRes.Html.IndexOf("data:image/",StringComparison.Ordinal)<0&&!HtmlExporter.HasReparsePoint(pngPath,f7Dir)&&HtmlExporter.HasReparsePoint(Path.Combine(f7ImgDir,"*.png"),f7Dir),
                "emb="+wildRes.EmbeddedCount);
            int oldEncodes=HtmlExporter.ProbeEncodeCount;
            int oldCapFile=HtmlExporter.ProbeMaxImageBytes;
            long oldCapTotal=HtmlExporter.ProbeMaxTotalBytes;
            try{
                HtmlExporter.ProbeMaxImageBytes=1024;
                HtmlExporter.ProbeMaxTotalBytes=13;
                HtmlExporter.ProbeEncodeCount=0;
                var budgetRes=HtmlExporter.ConvertWithReport("![a](assets/sample%20pic.png) ![b](assets/copy.png) ![c](assets/pic.jfif)",docPath,htmlOut,"ko","[이미지: ",false,true);
                Check("f7-budget-rejected-image-never-encoded",budgetRes.EmbeddedCount==1&&budgetRes.SkippedCount==2&&HtmlExporter.ProbeEncodeCount==1,
                    "emb="+budgetRes.EmbeddedCount+" skip="+budgetRes.SkippedCount+" encodes="+HtmlExporter.ProbeEncodeCount);
            }finally{
                HtmlExporter.ProbeMaxImageBytes=oldCapFile;
                HtmlExporter.ProbeMaxTotalBytes=oldCapTotal;
                HtmlExporter.ProbeEncodeCount=oldEncodes;
            }
            Check("f7-reparse-name-surrogate-tags-only",
                HtmlExporter.IsNameSurrogateReparse(0x400u,0xA000000Cu)&&HtmlExporter.IsNameSurrogateReparse(0x400u,0xA0000003u)&&
                !HtmlExporter.IsNameSurrogateReparse(0x400u,0x9000001Au)&&!HtmlExporter.IsNameSurrogateReparse(0x400u,0x80000013u)&&
                !HtmlExporter.IsNameSurrogateReparse(0u,0xA000000Cu),"tag classification");
            string junctionInside=Path.Combine(f7Dir,"jlink-"+stamp);
            if(MakeJunction(junctionInside,f7ImgDir)){
                var jInside=HtmlExporter.ConvertWithReport("![j](jlink-"+stamp+"/sample%20pic.png)",docPath,htmlOut,"ko","[이미지: ",false,true);
                Check("f7-junction-under-docdir-skipped",jInside.EmbeddedCount==0&&jInside.SkippedCount==1&&jInside.Html.IndexOf("data:image/",StringComparison.Ordinal)<0,
                    "emb="+jInside.EmbeddedCount+" skip="+jInside.SkippedCount);
            }
            string junctionDocDir=Path.Combine(exportDir,"f7-jdoc-"+stamp);
            if(MakeJunction(junctionDocDir,f7Dir)){
                var jDoc=HtmlExporter.ConvertWithReport("![p](assets/sample%20pic.png)",Path.Combine(junctionDocDir,"doc.md"),Path.Combine(junctionDocDir,"out.html"),"ko","[이미지: ",false,true);
                Check("f7-junctioned-docdir-itself-embeds",jDoc.EmbeddedCount==1&&jDoc.SkippedCount==0,
                    "emb="+jDoc.EmbeddedCount+" skip="+jDoc.SkippedCount);
            }
            // HTML table <img> export + default-parse invariance
            var m1=HtmlTableModel.Parse("<table><tr><td><p>a</p><img src=\"x.png\"></td></tr></table>");
            var m2=HtmlTableModel.Parse("<table><tr><td>foo <img src=\"x.png\"></td></tr></table>");
            var m3=HtmlTableModel.Parse("<table><tr><td>foo <img src=x> bar</td></tr></table>");
            var m4=HtmlTableModel.Parse("<table><caption><img src=\"x.png\"></caption><tr><td>c</td></tr></table>");
            var m5=HtmlTableModel.Parse("<table><tr><td>a<img src=x alt=\" \"></td></tr></table>");
            Check("html-table-img-default-parse-unchanged",
                m1!=null&&m1.Rows[0].Cells[0].Runs.Length==1&&m1.Rows[0].Cells[0].Runs[0].Text=="a"&&
                m2!=null&&m2.Rows[0].Cells[0].Runs.Length==1&&m2.Rows[0].Cells[0].Runs[0].Text=="foo"&&
                m3!=null&&m3.Rows[0].Cells[0].Runs.Length==1&&m3.Rows[0].Cells[0].Runs[0].Text=="foo bar"&&
                m4!=null&&m4.Caption==null&&
                m5!=null&&m5.Rows[0].Cells[0].Runs.Length==1&&m5.Rows[0].Cells[0].Runs[0].Text=="a",
                "default parse changed");
            string noImgTbl="<table><caption>Title</caption><tr><td><b>plain</b> text</td></tr></table>";
            var pDef=HtmlTableModel.Parse(noImgTbl);var pExp=HtmlTableModel.Parse(noImgTbl,true);
            Check("html-table-img-no-img-same-runs",
                pDef!=null&&pExp!=null&&pDef.Caption.Length==pExp.Caption.Length&&pDef.Rows[0].Cells[0].Runs.Length==pExp.Rows[0].Cells[0].Runs.Length&&
                pDef.Rows[0].Cells[0].Runs[0].Text==pExp.Rows[0].Cells[0].Runs[0].Text&&pDef.Rows[0].Cells[0].Runs[1].Text==pExp.Rows[0].Cells[0].Runs[1].Text,
                "image-free table runs diverged");
            string tblMd="<table><caption><img src=\"assets/sample%20pic.png\" alt=\"cap\"></caption><tr><td><img src=\"assets/sample%20pic.png\" alt=\"A &amp; B\" width=\"120\" height=\"60\"></td><td><img src=\"javascript:alert(1)\" alt=\"A &amp; :smile:\"></td></tr></table>\n";
            string tblLinked=HtmlExporter.Convert(tblMd,docPath,htmlOut,"ko","[이미지: ",false);
            Check("html-table-img-linked-export",
                tblLinked.IndexOf("<caption><img src=\"assets/sample%20pic.png\" alt=\"cap\"></caption>",StringComparison.Ordinal)>=0&&
                tblLinked.IndexOf("<img src=\"assets/sample%20pic.png\" alt=\"A &amp; B\" width=\"120\" height=\"60\">",StringComparison.Ordinal)>=0&&
                tblLinked.IndexOf("javascript:",StringComparison.OrdinalIgnoreCase)<0&&
                tblLinked.IndexOf("[이미지: A &amp; :smile:]",StringComparison.Ordinal)>=0,
                "linked html table img mismatch");
            var tblEmb=HtmlExporter.ConvertWithReport(tblMd,docPath,htmlOut,"ko","[이미지: ",false,true);
            Check("html-table-img-embedded-export",
                tblEmb.EmbeddedCount==2&&tblEmb.SkippedCount==0&&
                tblEmb.Html.IndexOf("<caption><img src=\""+pngB64+"\" alt=\"cap\"></caption>",StringComparison.Ordinal)>=0&&
                tblEmb.Html.IndexOf("<img src=\""+pngB64+"\" alt=\"A &amp; B\" width=\"120\" height=\"60\">",StringComparison.Ordinal)>=0,
                "emb="+tblEmb.EmbeddedCount+" skip="+tblEmb.SkippedCount);
        }finally{
            HtmlExporter.WriteObserver=null;
            MainWindow.SaveTargetPicker=null;
            MainWindow.ConflictAnswer=null;
            MainWindow.ConflictPrompts=0;
            CloseDocument(window);
        }
    }
    static string FolderFiles(string folder){
        if(!Directory.Exists(folder))return "(none)";
        var names=new List<string>();
        foreach(string file in Directory.GetFiles(folder))names.Add(Path.GetFileName(file));
        names.Sort(StringComparer.Ordinal);
        return String.Join(";",names.ToArray());
    }
    static void SaveTo(MainWindow window,string target,NativeSaveDialog.HtmlExportMode mode){
        MainWindow.SaveTargetPicker=delegate(string name){return target;};
        MainWindow.SaveTargetHtmlMode=mode;
        try{Call(window,"Save",true);}
        finally{MainWindow.SaveTargetPicker=null;MainWindow.SaveTargetHtmlMode=NativeSaveDialog.HtmlExportMode.None;}
        Pump();
    }
    static void SaveAsStagedPictureChecks(string root){
        const NativeSaveDialog.HtmlExportMode Linked=NativeSaveDialog.HtmlExportMode.Linked,Embedded=NativeSaveDialog.HtmlExportMode.Embedded;
        string baseDir=Path.Combine(root,"staged-"+DateTime.Now.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        string staging=Path.Combine(baseDir,"staging"),outDir=Path.Combine(baseDir,"out");
        Directory.CreateDirectory(staging);Directory.CreateDirectory(outDir);
        string picture=Path.Combine(staging,"pic.png"),tablePicture=Path.Combine(staging,"table pic.png");
        File.WriteAllBytes(picture,new byte[]{0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,1,2,3,4});
        File.WriteAllBytes(tablePicture,new byte[]{0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,5,6,7,8});
        const string both="pic.png;table pic.png";
        string reference=MarkdownCommands.ImageReference("",picture);
        string body="[TOC]\n\n# ![h]("+reference+") T\n\n![p]("+reference+")\n\n<table><tr><td><img src=\""+tablePicture+"\" alt=\"t\"></td></tr></table>\n\n![gone]("
            +MarkdownCommands.ImageReference("",Path.Combine(staging,"missing.png"))+")\n";
        string oldStaging=MainWindow.ImageTempFolderOverride;
        int oldFileCap=HtmlExporter.ProbeMaxImageBytes;
        MainWindow window=null;
        try{
            MainWindow.ImageTempFolderOverride=staging;
            MainWindow.ConflictAnswer=MessageBoxResult.No;
            window=NewWindow();window.SetMode(true);window.SetText(body);Pump();
            string before=DocumentState(window),typed=((SourceEditor)Peek(window,"source")).Document.Text;

            string page=Path.Combine(outDir,"page.html"),pageFolder=Path.Combine(outDir,"page");
            SaveTo(window,page,Linked);
            string written=File.Exists(page)?Read(page):"";
            Has("staged-export-links-copies",written,"<img src=\"page/pic.png\" alt=\"h\">","<img src=\"page/pic.png\" alt=\"p\">","<td><img src=\"page/table%20pic.png\" alt=\"t\"></td>");
            Has("staged-export-missing-file-link-unchanged",written,"src=\"../staging/missing.png\"");
            Lacks("staged-export-no-staging-link",written,"staging/pic.png","staging/table");
            Check("staged-export-copies-once",FolderFiles(pageFolder)==both&&File.Exists(picture)&&File.Exists(tablePicture),FolderFiles(pageFolder));
            Check("staged-export-document-unchanged",DocumentState(window)==before&&((SourceEditor)Peek(window,"source")).Document.Text==typed,"before="+before+" after="+DocumentState(window));
            SaveTo(window,page,Linked);
            Check("staged-export-again-reuses-copies",FolderFiles(pageFolder)==both&&Read(page)==written,FolderFiles(pageFolder));

            string pure=Path.Combine(outDir,"pure.html");
            Has("staged-convert-keeps-staging-link",HtmlExporter.Convert(body,"",pure),"src=\"../staging/pic.png\"");
            Check("staged-convert-writes-nothing",!Directory.Exists(Path.Combine(outDir,"pure")),"a picture folder was made by Convert");

            string clashFolder=Path.Combine(outDir,"clash"),clash=Path.Combine(outDir,"clash.html");
            Directory.CreateDirectory(clashFolder);File.WriteAllText(Path.Combine(clashFolder,"pic.png"),"other picture");
            SaveTo(window,clash,Linked);
            Has("staged-export-name-clash-link",File.Exists(clash)?Read(clash):"","src=\"clash/pic-2.png\"");
            Check("staged-export-name-clash-keeps-existing",FolderFiles(clashFolder)=="pic-2.png;pic.png;table pic.png"&&File.ReadAllText(Path.Combine(clashFolder,"pic.png"))=="other picture",FolderFiles(clashFolder));

            foreach(bool existing in new[]{false,true}){
                string name=existing?"race-existing":"race-new";
                string race=Path.Combine(outDir,name+".html"),raceFolder=Path.Combine(outDir,name),during=null;
                if(existing){Directory.CreateDirectory(raceFolder);File.WriteAllText(Path.Combine(raceFolder,"keep.txt"),"mine");}
                HtmlExporter.WriteObserver=delegate(string phase){
                    if(phase!="durable-temp")return;
                    during=FolderFiles(raceFolder);File.WriteAllText(race,"EXTERNAL");
                };
                MainWindow.ConflictPrompts=0;
                SaveTo(window,race,Linked);
                HtmlExporter.WriteObserver=null;
                Check("staged-export-conflict-removes-copies-"+name,MainWindow.ConflictPrompts==1&&Read(race)=="EXTERNAL"&&during==(existing?"keep.txt;":"")+both
                    &&FolderFiles(raceFolder)==(existing?"keep.txt":"(none)")&&File.Exists(picture)&&File.Exists(tablePicture),"prompts="+MainWindow.ConflictPrompts+" during="+during+" after="+FolderFiles(raceFolder));
            }

            string published=Path.Combine(outDir,"published.html");
            File.WriteAllText(published,"OLD");
            DiskFile.ReplaceOverride=delegate(string temp,string destination,string displaced){File.Replace(temp,destination,displaced);File.WriteAllText(destination,"EXTERNAL");};
            MainWindow.ConflictPrompts=0;
            try{SaveTo(window,published,Linked);}finally{DiskFile.ReplaceOverride=null;}
            Check("staged-export-published-conflict-keeps-copies",MainWindow.ConflictPrompts==1&&FolderFiles(Path.Combine(outDir,"published"))==both,"prompts="+MainWindow.ConflictPrompts+" files="+FolderFiles(Path.Combine(outDir,"published")));

            string failed=Path.Combine(outDir,"failed.html");
            HtmlExporter.WriteObserver=delegate(string phase){if(phase=="writing-temp")throw new IOException("simulated disk error");};
            SaveTo(window,failed,Linked);
            HtmlExporter.WriteObserver=null;
            Check("staged-export-write-failure-removes-copies",(bool)Peek(window,"LastSaveReported")&&!File.Exists(failed)&&!Directory.Exists(Path.Combine(outDir,"failed")),FolderFiles(Path.Combine(outDir,"failed")));

            string blocked=Path.Combine(outDir,"blocked.html");
            File.WriteAllText(Path.Combine(outDir,"blocked"),"a file in the way");
            SaveTo(window,blocked,Linked);
            Check("staged-export-copy-failure-fails-export",(bool)Peek(window,"LastSaveReported")&&!File.Exists(blocked)&&File.ReadAllText(Path.Combine(outDir,"blocked"))=="a file in the way","failure="+Peek(window,"LastSaveFailure"));

            string embedded=Path.Combine(outDir,"embedded.html");
            SaveTo(window,embedded,Embedded);
            Check("staged-export-embedded-needs-no-folder",File.Exists(embedded)&&Read(embedded).IndexOf("data:image/png;base64,",StringComparison.Ordinal)>=0&&!Directory.Exists(Path.Combine(outDir,"embedded")),FolderFiles(Path.Combine(outDir,"embedded")));
            string overLimit=Path.Combine(outDir,"over.html");
            HtmlExporter.ProbeMaxImageBytes=4;
            SaveTo(window,overLimit,Embedded);
            HtmlExporter.ProbeMaxImageBytes=oldFileCap;
            written=File.Exists(overLimit)?Read(overLimit):"";
            Has("staged-export-embedded-over-limit-links-copy",written,"src=\"over/pic.png\"","src=\"over/table%20pic.png\"");
            Check("staged-export-embedded-over-limit-copies",FolderFiles(Path.Combine(outDir,"over"))==both&&written.IndexOf("data:image/",StringComparison.Ordinal)<0,FolderFiles(Path.Combine(outDir,"over")));

            string document=Path.Combine(outDir,"page.md");
            SaveTo(window,document,NativeSaveDialog.HtmlExportMode.None);
            Check("staged-export-then-document-save-shares-copies",File.Exists(document)&&Read(document).IndexOf("![p](page/pic.png)",StringComparison.Ordinal)>=0&&FolderFiles(pageFolder)==both,"files="+FolderFiles(pageFolder));
        }finally{
            HtmlExporter.WriteObserver=null;
            HtmlExporter.ProbeMaxImageBytes=oldFileCap;
            MainWindow.ImageTempFolderOverride=oldStaging;
            MainWindow.ConflictAnswer=null;
            MainWindow.ConflictPrompts=0;
            CloseDocument(window);
        }
    }
}
}
