using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MDNote {
public partial class MainWindow {
    const string LinkProbeText = "# 제목\n\n본문 `[^1]`와 \\[^1] 예제, [인라인](https://example.invalid/inline) 링크와 각주[^1] 및 [문서][docs] 참조.\n\n[^1]: 각주 정의 텍스트\n\n[docs]: <https://example.invalid/my docs> \"title\"\n[DOCS]: https://example.invalid/second\n";
    const string LinkProbeInline = "https://example.invalid/inline";
    const string LinkProbeDocs = "https://example.invalid/my docs";
    // #anchor fixture: Korean and spaced headings, a duplicate pair (the first must win), one
    // fenced block for the copy menu, and a link to a heading that does not exist.
    const string LinkProbeAnchorText =
        "# 맨 위 제목\n"+
        "\n"+
        "본문 문단.\n"+
        "\n"+
        "## 한글 제목\n"+
        "\n"+
        "## Hello World\n"+
        "\n"+
        "# :tada: Release\n"+
        "\n"+
        "## 같은 이름\n"+
        "\n"+
        "## 같은 이름\n"+
        "\n"+
        "[위로](#맨-위-제목) [한글](#한글-제목) [대소문자](#HELLO-WORLD) [go](#tada-release) [중복](#같은-이름) [중복2](#같은-이름-1) [없음](#없는-제목)\n"+
        "\n"+
        "```text\n"+
        "alpha\n"+
        "beta\n"+
        "```\n"+
        "\n"+
        "펜스 밖 문단.\n";

    // --link-probe <outDir>: generated text only. Markdown.LinkOpener captures a simulated
    // click, so neither the edit nor the read surface can launch a browser.
    internal static int VerifyLinks(string outDir) {
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var report=new StringBuilder("# LinkProbe\n\n");bool all=true;int exit=0;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name);if(detail!=null)report.Append(": ").Append(detail);report.Append('\n');};
        string file=Path.Combine(outDir,"link-probe.md");
        File.WriteAllText(file,LinkProbeText,new UTF8Encoding(false));
        bool oldDefault=ProbeDefaults.Live;string opened=null;
        Markdown.LinkOpener=delegate(string url,string document){opened=url;};
        MainWindow live=null;
        try {
            LinkProbeOfflinePaths(check);
            // The live view is the only surface left: read mode is the live read surface at any
            // size, and edit mode is the AvalonEdit source with the same transformer runs.
            ProbeDefaults.Live=true;
            live=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            live.Show();live.Left=-20000;live.LoadFileCore(file);LinkProbePump(live);
            var session=live.livePreview;
            check("live view attaches",live.CodeMode&&session!=null&&live.LivePreviewAttached,"code="+live.CodeMode+", attached="+live.LivePreviewAttached);
            live.SetMode(true);live.source.TextArea.Caret.Line=1;LinkProbePump(live);
            DocumentLine bodyLine=live.source.Document.GetLineByNumber(3);
            DocumentLine noteLine=live.source.Document.GetLineByNumber(5);
            DocumentLine refLine=live.source.Document.GetLineByNumber(7);
            string bodyText=live.source.Document.GetText(bodyLine),noteText=live.source.Document.GetText(noteLine),refText=live.source.Document.GetText(refLine);
            int noteStart=bodyText.LastIndexOf("[^1]",StringComparison.Ordinal),inlineAt=bodyText.IndexOf("[인라인]",StringComparison.Ordinal),referenceAt=bodyText.IndexOf("[문서]",StringComparison.Ordinal);
            int noteIdAt=noteText.IndexOf('^')+1,noteBodyAt=noteText.IndexOf(':')+2,refBodyAt=0;
            MarkdownLivePreview.LineInfo bodyInfo=session.Info(bodyLine),noteInfo=session.Info(noteLine),refInfo=session.Info(refLine);
            bool refStyle=noteStart>=0&&LinkProbeHasStyle(bodyInfo,noteStart+2,MarkdownLivePreview.Style.Link|MarkdownLivePreview.Style.Superscript);
            bool markerStyle=noteIdAt>0&&LinkProbeHasStyle(noteInfo,noteIdAt,MarkdownLivePreview.Style.Link|MarkdownLivePreview.Style.Superscript);
            bool noteTextStyle=noteBodyAt<noteText.Length&&LinkProbeHasStyle(noteInfo,noteBodyAt,MarkdownLivePreview.Style.Muted|MarkdownLivePreview.Style.Small);
            bool refDefinitionStyle=refText.Length>0&&LinkProbeHasStyle(refInfo,refBodyAt,MarkdownLivePreview.Style.Muted|MarkdownLivePreview.Style.Small);
            VisualLine bodyVisual=live.source.TextArea.TextView.GetVisualLine(3),noteVisual=live.source.TextArea.TextView.GetVisualLine(5),refVisual=live.source.TextArea.TextView.GetVisualLine(7);
            VisualLineElement refElement=LinkProbeElement(bodyVisual,noteStart+2);
            /* 2.5.0: footnote numbers are drawn like <sup> (HtmlSup: baseline run, ink drawn by the block renderer in the link colour) */
            bool refVisualOk=refElement!=null&&refElement.TextRunProperties.BaselineAlignment==BaselineAlignment.Baseline&&LinkProbeNear(refElement.TextRunProperties.FontRenderingEmSize,live.fontSize*0.75)&&LinkProbeHasStyle(bodyInfo,noteStart+2,MarkdownLivePreview.Style.Link|MarkdownLivePreview.Style.HtmlSup);
            VisualLineElement markerElement=LinkProbeElement(noteVisual,noteIdAt);
            bool markerVisualOk=markerElement!=null&&markerElement.TextRunProperties.BaselineAlignment==BaselineAlignment.Baseline&&LinkProbeHasStyle(noteInfo,noteIdAt,MarkdownLivePreview.Style.HtmlSup)&&LinkProbeNear(markerElement.TextRunProperties.FontRenderingEmSize,live.fontSize*0.75);
            VisualLineElement noteBodyElement=LinkProbeElement(noteVisual,noteBodyAt);
            VisualLineElement refBodyElement=LinkProbeElement(refVisual,refBodyAt);
            bool mutedVisualOk=noteBodyElement!=null&&LinkProbeColor(noteBodyElement.TextRunProperties.ForegroundBrush)==LinkProbeColor(session.Colors.Muted)&&LinkProbeNear(noteBodyElement.TextRunProperties.FontRenderingEmSize,live.fontSize*0.9)&&refBodyElement!=null&&LinkProbeColor(refBodyElement.TextRunProperties.ForegroundBrush)==LinkProbeColor(session.Colors.Muted);
            check("live footnote reference is a superscript link",refStyle&&refVisualOk,"style="+refStyle+", visual="+refVisualOk);
            check("live definition marker is a superscript link",markerStyle&&markerVisualOk,"style="+markerStyle+", visual="+markerVisualOk);
            check("live definition text is muted",noteTextStyle&&refDefinitionStyle&&mutedVisualOk,"note="+noteTextStyle+", reference="+refDefinitionStyle+", visual="+mutedVisualOk);
            var urls=new List<string>();
            Action<string> capture=delegate(string url){urls.Add(url);};
            session.LinkActivated+=capture;
            urls.Clear();bool plainLive=session.ActivateLinkAt(bodyLine.Offset+noteStart+1,false);
            check("live edit plain click does not navigate",!plainLive&&urls.Count==0,"returned="+plainLive+", urls="+urls.Count);
            urls.Clear();bool ctrlLive=session.ActivateLinkAt(bodyLine.Offset+noteStart+1,true);
            check("live Ctrl+click calls the host with the footnote url",ctrlLive&&urls.Count==1&&urls[0]=="#^1","urls="+LinkProbeJoin(urls));
            live.OpenLiveLink("#^1");LinkProbePump(live);
            var atCaret=live.source.Document.GetLineByOffset(Math.Min(live.source.CaretIndex,live.source.Document.TextLength));
            check("live footnote target moves the caret to the definition",live.source.Document.GetText(atCaret).StartsWith("[^1]:",StringComparison.Ordinal),"line="+atCaret.LineNumber);
            urls.Clear();bool ctrlInlineLive=session.ActivateLinkAt(bodyLine.Offset+inlineAt+1,true);
            check("live Ctrl+click opens an inline link",ctrlInlineLive&&urls.Count==1&&urls[0]==LinkProbeInline,"urls="+LinkProbeJoin(urls));
            urls.Clear();bool ctrlReferenceLive=session.ActivateLinkAt(bodyLine.Offset+referenceAt+1,true);
            opened=null;if(urls.Count==1)live.OpenLiveLink(urls[0]);
            check("live reference link resolves its definition",ctrlReferenceLive&&urls.Count==1&&urls[0]=="ref:docs"&&opened==LinkProbeDocs,"urls="+LinkProbeJoin(urls)+", opened="+(opened==null?"-":opened));
            urls.Clear();bool markerLive=session.ActivateLinkAt(noteLine.Offset+1,true);
            int selectedLine=live.source.Document.GetLineByOffset(Math.Min(live.source.SelectionStart,live.source.Document.TextLength)).LineNumber;
            check("live definition marker selects the first reference",markerLive&&urls.Count==0&&live.source.SelectedText=="[^1]"&&selectedLine==3&&live.source.SelectionStart==bodyLine.Offset+noteStart,"urls="+urls.Count+", selected='"+live.source.SelectedText+"', line="+selectedLine);
            // Link hover tooltip: the definition check above left the caret on the body line, and
            // a revealed line draws Markdown source, so park the caret on the blank line 2 first.
            live.source.Select(live.source.Document.GetLineByNumber(2).Offset,0);LinkProbePump(live);
            var view=live.source.TextArea.TextView;
            bool editTip=session.UpdateLinkHover(bodyLine.Offset+inlineAt+1,false,false);
            check("hover tooltip shows Ctrl+click and the url in edit mode",editTip&&session.LinkTipText==LinkProbeInline+" | Ctrl+클릭","tip="+LinkProbeShow(session.LinkTipText));
            bool plainCursor=view.Cursor!=System.Windows.Input.Cursors.Hand;
            session.UpdateLinkHover(bodyLine.Offset+inlineAt+1,true,false);
            bool handCursor=view.Cursor==System.Windows.Input.Cursors.Hand;
            check("hover cursor is a hand only while Ctrl is held",plainCursor&&handCursor,"plain="+plainCursor+", ctrl="+handCursor);
            int hoverChecks=session.LinkHoverChecks;
            session.UpdateLinkHover(bodyLine.Offset+inlineAt+1,true,false);
            check("hover on the same offset does no hit-test work",session.LinkHoverChecks==hoverChecks,"checks="+session.LinkHoverChecks+"/"+hoverChecks);
            session.UpdateLinkHover(bodyLine.Offset+noteStart+1,true,false);
            string noteTip=session.LinkTipText;
            check("footnote reference hover shows its definition text",noteTip!=null&&noteTip.Contains("각주 정의 텍스트"),"tip="+LinkProbeShow(noteTip));
            session.UpdateLinkHover(noteLine.Offset+1,true,false);
            string markerTip=session.LinkTipText;
            check("definition marker hover shows its reference",markerTip=="[^1] | Ctrl+클릭","tip="+LinkProbeShow(markerTip));
            session.UpdateLinkHover(bodyLine.Offset+referenceAt+1,true,false);
            string referenceTip=session.LinkTipText;
            check("reference link hover shows its definition url",referenceTip!=null&&referenceTip.Contains(LinkProbeDocs),"tip="+LinkProbeShow(referenceTip));
            session.UpdateLinkHover(bodyLine.Offset,true,false);
            check("leaving the link closes the tooltip",!session.LinkTipShown&&view.Cursor!=System.Windows.Input.Cursors.Hand,"shown="+session.LinkTipShown);
            live.source.Select(bodyLine.Offset,0);LinkProbePump(live);
            VisualLine rawVisual=live.source.TextArea.TextView.GetVisualLine(bodyLine.LineNumber);
            VisualLineElement rawElement=LinkProbeElement(rawVisual,0);
            string rawElementFace=rawElement==null?"(no element)":rawElement.TextRunProperties.Typeface.FontFamily.Source;
            check("revealed source line keeps the document face",String.Equals(rawElementFace,live.family,StringComparison.Ordinal),
                "face="+rawElementFace+"/"+live.family);
            bool rawHover=session.UpdateLinkHover(bodyLine.Offset+inlineAt+1,true,false);
            check("revealed source line shows no link tooltip",!rawHover&&!session.LinkTipShown,"shown="+session.LinkTipShown);
            live.source.Select(live.source.Document.GetLineByNumber(2).Offset,0);LinkProbePump(live);
            live.SetMode(false);LinkProbePump(live);
            check("live read mode is read-only",!live.editing&&session.Options.ReadOnly,"readOnly="+session.Options.ReadOnly);
            urls.Clear();bool readLive=session.ActivateLinkAt(bodyLine.Offset+inlineAt+1,false);
            check("live read plain click opens an inline link",readLive&&urls.Count==1&&urls[0]==LinkProbeInline,"urls="+LinkProbeJoin(urls));
            urls.Clear();bool readNote=session.ActivateLinkAt(bodyLine.Offset+noteStart+1,false);
            check("live read plain click follows a footnote",readNote&&urls.Count==1&&urls[0]=="#^1","urls="+LinkProbeJoin(urls));
            // Read mode: plain click wording and the hand cursor with no modifier.
            bool readTip=session.UpdateLinkHover(bodyLine.Offset+inlineAt+1,false,true);
            check("hover tooltip shows click-to-open and the url in read mode",readTip&&session.LinkTipText==LinkProbeInline+" | 클릭","tip="+LinkProbeShow(session.LinkTipText));
            check("read mode shows the hand cursor over a link",live.source.TextArea.TextView.Cursor==System.Windows.Input.Cursors.Hand,"cursor="+live.source.TextArea.TextView.Cursor);
            session.UpdateLinkHover(noteLine.Offset+1,false,true);
            string readMarkerTip=session.LinkTipText;
            check("read mode hover keeps the footnote target",readMarkerTip!=null&&readMarkerTip.Contains("[^1]"),"tip="+LinkProbeShow(readMarkerTip));
            session.UpdateLinkHover(-1,false,true);
            check("pointer off the text closes the tooltip",!session.LinkTipShown,"shown="+session.LinkTipShown);
            session.LinkActivated-=capture;
            // The 원문 toggle detaches the preview; the whole editor then uses the Latin-first
            // source face, and switching back restores the document face.
            live.SetMode(true);LinkProbePump(live);
            live.loading=true;live.preview.IsChecked=true;live.loading=false;live.SwitchSurface();LinkProbePump(live);
            string rawFace=live.source.FontFamily.Source;bool rawDetached=live.livePreview==null;
            string rawAsciiFace=LinkProbeGlyphFamily(live.source.TextArea.TextView.GetVisualLine(1),'#');
            live.loading=true;live.preview.IsChecked=false;live.loading=false;live.SwitchSurface();LinkProbePump(live);
            string liveFace=live.source.FontFamily.Source;
            check("raw view uses the Latin-first source face",rawDetached&&rawFace=="Consolas, Malgun Gothic","detached="+rawDetached+", face="+rawFace);
            check("raw view draws ASCII with the code face",rawDetached&&rawAsciiFace=="Consolas","detached="+rawDetached+", ascii="+rawAsciiFace);
            check("live view restores the document face",liveFace==live.family,"face="+liveFace+"/"+live.family);

            // #anchor and fenced-code copy use their own fixture, so the footnote line numbers above
            // stay valid. It holds Korean and spaced headings, a duplicate pair, one fence and a
            // link to a heading that does not exist.
            string anchorFile=Path.Combine(outDir,"link-probe-anchor.md");
            File.WriteAllText(anchorFile,LinkProbeAnchorText,new UTF8Encoding(false));
            live.LoadFileCore(anchorFile);LinkProbePump(live);
            var anchorSession=live.livePreview;
            if(anchorSession==null)throw new InvalidOperationException("the anchor fixture did not attach");
            anchorSession.LinkActivated+=capture;
            live.SetMode(true);LinkProbePump(live);
            TextDocument anchorDocument=live.source.Document;
            DocumentLine topLine=LinkProbeLineWith(anchorDocument,"# 맨 위 제목");
            DocumentLine koreanLine=LinkProbeLineWith(anchorDocument,"## 한글 제목");
            DocumentLine caseLine=LinkProbeLineWith(anchorDocument,"## Hello World");
            DocumentLine emojiLine=LinkProbeLineWith(anchorDocument,"# :tada: Release");
            DocumentLine duplicateLine=LinkProbeLineWith(anchorDocument,"## 같은 이름");
            DocumentLine duplicateLine2=null;
            for(int ln=duplicateLine==null?1:duplicateLine.LineNumber+1;ln<=anchorDocument.LineCount;ln++){var cand=anchorDocument.GetLineByNumber(ln);if(anchorDocument.GetText(cand)=="## 같은 이름"){duplicateLine2=cand;break;}}
            DocumentLine anchorBody=LinkProbeLineWith(anchorDocument,"본문 문단.");
            DocumentLine alphaLine=LinkProbeLineWith(anchorDocument,"alpha");
            DocumentLine anchorAfter=LinkProbeLineWith(anchorDocument,"펜스 밖 문단.");
            int topAt=LinkProbeOffsetOf(anchorDocument,"[위로](#맨-위-제목)");
            int koreanAt=LinkProbeOffsetOf(anchorDocument,"[한글](#한글-제목)");
            int caseAt=LinkProbeOffsetOf(anchorDocument,"[대소문자](#HELLO-WORLD)");
            int emojiAt=LinkProbeOffsetOf(anchorDocument,"[go](#tada-release)");
            int duplicateAt=LinkProbeOffsetOf(anchorDocument,"[중복](#같은-이름)");
            int duplicate2At=LinkProbeOffsetOf(anchorDocument,"[중복2](#같은-이름-1)");
            int missingAt=LinkProbeOffsetOf(anchorDocument,"[없음](#없는-제목)");
            bool anchorFixture=topLine!=null&&koreanLine!=null&&caseLine!=null&&emojiLine!=null&&duplicateLine!=null&&anchorBody!=null&&alphaLine!=null&&anchorAfter!=null&&
                topAt>=0&&koreanAt>=0&&caseAt>=0&&emojiAt>=0&&duplicateAt>=0&&missingAt>=0;
            check("anchor fixture keeps its headings, links and fence",anchorFixture,"korean line="+(koreanLine==null?0:koreanLine.LineNumber)+", offsets="+koreanAt+"/"+missingAt);
            if(!anchorFixture)throw new InvalidOperationException("the anchor fixture lost a heading or a link");

            live.source.Select(anchorAfter.Offset,0);urls.Clear();opened=null;
            bool koreanJump=anchorSession.ActivateLinkAt(koreanAt+1,true);
            int koreanCaret=anchorDocument.GetLineByOffset(Math.Min(live.source.CaretIndex,anchorDocument.TextLength)).LineNumber;
            check("live Ctrl+click on an #anchor link jumps to the Korean heading",
                koreanJump&&koreanCaret==koreanLine.LineNumber&&urls.Count==1&&urls[0]=="#한글-제목"&&opened==null,
                "line="+koreanCaret+"/"+koreanLine.LineNumber+", urls="+LinkProbeJoin(urls)+", opened="+(opened==null?"-":opened));
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool spaceJump=anchorSession.ActivateLinkAt(topAt+1,true);
            int spaceCaret=anchorDocument.GetLineByOffset(Math.Min(live.source.CaretIndex,anchorDocument.TextLength)).LineNumber;
            check("live #anchor maps heading spaces to hyphens",spaceJump&&spaceCaret==topLine.LineNumber,"line="+spaceCaret+"/"+topLine.LineNumber);
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool caseJump=anchorSession.ActivateLinkAt(caseAt+1,true);
            int caseCaret=anchorDocument.GetLineByOffset(Math.Min(live.source.CaretIndex,anchorDocument.TextLength)).LineNumber;
            check("live #anchor matches case-insensitively",caseJump&&caseCaret==caseLine.LineNumber,"line="+caseCaret+"/"+caseLine.LineNumber);
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool emojiJump=anchorSession.ActivateLinkAt(emojiAt+1,true);
            check("live #anchor keeps emoji shortcode in heading id",emojiJump&&live.source.CaretIndex==emojiLine.Offset&&urls.Count==1&&urls[0]=="#tada-release",
                "caret="+live.source.CaretIndex+"/"+emojiLine.Offset+", urls="+LinkProbeJoin(urls));
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool duplicateJump=anchorSession.ActivateLinkAt(duplicateAt+1,true);
            check("live #anchor takes the first duplicate heading",duplicateJump&&live.source.CaretIndex==duplicateLine.Offset,
                "caret="+live.source.CaretIndex+"/"+duplicateLine.Offset);
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool duplicate2Jump=duplicate2At>=0&&duplicateLine2!=null&&anchorSession.ActivateLinkAt(duplicate2At+1,true);
            check("R40-04 live #anchor-1 jumps to the second duplicate heading",duplicate2Jump&&live.source.CaretIndex==duplicateLine2.Offset,
                "caret="+live.source.CaretIndex+"/"+(duplicateLine2==null?-1:duplicateLine2.Offset));
            live.source.Select(anchorAfter.Offset,0);int beforeMissing=live.source.CaretIndex;urls.Clear();opened=null;
            bool missingJump=anchorSession.ActivateLinkAt(missingAt+1,true);
            check("live #anchor with no matching heading moves nothing",
                missingJump&&live.source.CaretIndex==beforeMissing&&opened==null&&urls.Count==1&&urls[0]=="#없는-제목",
                "caret="+live.source.CaretIndex+"/"+beforeMissing+", urls="+LinkProbeJoin(urls)+", opened="+(opened==null?"-":opened));

            // The fence copy item is the first entry of the body menu (BodyContextMenu.cs, found through
            // MarkdownLivePreview.FencedBlockContent); outside a fence it is hidden.
            var codeMenu=live.PrepareBodyMenu(alphaLine.Offset);
            var codeItem=codeMenu==null||codeMenu.Items.Count==0?null:codeMenu.Items[0] as System.Windows.Controls.MenuItem;
            string codeHeader=codeItem==null?null:codeItem.Header as string;
            check("live fence menu leads with the copy item",codeItem!=null&&codeItem.Visibility==Visibility.Visible&&codeItem.IsEnabled&&codeHeader==live.T("코드 복사"),
                "items="+(codeMenu==null?0:codeMenu.Items.Count)+", header="+(codeHeader==null?"-":codeHeader));
            string codeBody=live.LiveCodeBodyAt(alphaLine.Offset);
            string copiedBody=null;
            try{
                LiveCodeCopyHook=delegate(string text){copiedBody=text;};
                if(codeItem!=null)codeItem.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            }finally{LiveCodeCopyHook=null;}
            check("live code copy copies the body without the fences",
                codeBody!=null&&LinkProbeNewlines(codeBody)=="alpha\nbeta"&&copiedBody==codeBody,
                "body="+LinkProbeShow(codeBody)+", copied="+LinkProbeShow(copiedBody));
            bool outsideCode=true;string outsideDetail="";
            foreach(int outsideOffset in new[]{anchorBody.Offset,anchorAfter.Offset,topLine.Offset}){
                var outsideMenu=live.PrepareBodyMenu(outsideOffset);
                var outsideItem=outsideMenu.Items[0] as System.Windows.Controls.MenuItem;
                bool hidden=outsideItem!=null&&outsideItem.Visibility!=Visibility.Visible&&live.LiveCodeBodyAt(outsideOffset)==null;
                outsideCode&=hidden;outsideDetail+=(outsideDetail.Length==0?"":", ")+hidden;
            }
            check("live code item shows only inside a fence",outsideCode,"hidden at body/after/heading="+outsideDetail);

            live.SetMode(false);LinkProbePump(live);
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool readAnchor=anchorSession.ActivateLinkAt(koreanAt+1,false);
            int readCaret=anchorDocument.GetLineByOffset(Math.Min(live.source.CaretIndex,anchorDocument.TextLength)).LineNumber;
            check("live read plain click follows #anchor",readAnchor&&readCaret==koreanLine.LineNumber&&urls.Count==1&&urls[0]=="#한글-제목",
                "line="+readCaret+"/"+koreanLine.LineNumber+", urls="+LinkProbeJoin(urls));
            live.source.Select(anchorAfter.Offset,0);urls.Clear();
            bool readEmoji=anchorSession.ActivateLinkAt(emojiAt+1,false);
            check("live read follows emoji shortcode anchor",readEmoji&&live.source.CaretIndex==emojiLine.Offset&&urls.Count==1&&urls[0]=="#tada-release",
                "caret="+live.source.CaretIndex+"/"+emojiLine.Offset+", urls="+LinkProbeJoin(urls));
            var readCodeItem=live.PrepareBodyMenu(alphaLine.Offset).Items[0] as System.Windows.Controls.MenuItem;
            check("live read mode keeps the fence copy menu",readCodeItem!=null&&readCodeItem.Visibility==Visibility.Visible&&readCodeItem.IsEnabled,"readOnly="+anchorSession.Options.ReadOnly);
            anchorSession.LinkActivated-=capture;

            // 2.6.0 R11 (#12): ScanSourceOutline / ScanTocEntries and OutlineFenceStart match MarkdownCodeMap block rules.
            var preToc=ScanTocEntries("<pre>\n# Not Pre\n```\n</pre>\n\n# Real Pre\n");
            check("r11 outline skips # and ``` inside <pre>",preToc.Count==1&&preToc[0].Title=="Real Pre","count="+preToc.Count+(preToc.Count>0?", first="+preToc[0].Title:""));
            var tableToc=ScanTocEntries("<table>\n<tr><td>\n# Not Table\n```\nNot Setext\n===\n</td></tr>\n</table>\n\n# Real Table\n");
            check("r11 outline skips #/setext/``` inside <table>",tableToc.Count==1&&tableToc[0].Title=="Real Table","count="+tableToc.Count+(tableToc.Count>0?", first="+tableToc[0].Title:""));
            var mathToc=ScanTocEntries("$$\n# Not Math\n```\nNot Setext\n===\n$$\n\n# Real Math\n");
            check("r11 outline skips #/setext/``` inside $$ math",mathToc.Count==1&&mathToc[0].Title=="Real Math","count="+mathToc.Count+(mathToc.Count>0?", first="+mathToc[0].Title:""));
            var fmToc=ScanTocEntries("---\nnote: |\n  ```\n# Not FM\n---\n\n# Real FM\n");
            check("r11 outline skips # and ``` inside front matter",fmToc.Count==1&&fmToc[0].Title=="Real FM","count="+fmToc.Count+(fmToc.Count>0?", first="+fmToc[0].Title:""));
            string emojiAnchorHtml=HtmlExporter.Convert("[TOC]\n\n# :tada: Release\n\n[go](#tada-release)","","");
            check("emoji heading HTML toc target matches source shortcode id",
                emojiAnchorHtml.Contains("<a href=\"#tada-release\">\U0001F389 Release</a>")&&
                emojiAnchorHtml.Contains("<h1 id=\"tada-release\">\U0001F389 Release</h1>")&&emojiAnchorHtml.Contains("<a href=\"#tada-release\">go</a>"),null);
            check("emoji anchor label keeps shortcodes inside formatting and decodes entities",
                AnchorLabel("**:tada:** &amp; \\:smile:")==":tada: & :smile:",null);
            string emojiHeadings="[TOC]\n\n# `:smile:`\n# \\:smile:\n# :smile:\n## **:smile:**\n# <code>:smile:</code>\n# $:smile:$";
            var emojiToc=ScanTocEntries(emojiHeadings);
            string smile=EmojiShortcodes.Lookup("smile");
            check("r9 toc preserves code and escaped shortcodes while converting plain shortcodes",
                !String.IsNullOrEmpty(smile)&&emojiToc.Count==6&&emojiToc[0].Title==":smile:"&&emojiToc[1].Title==":smile:"&&
                emojiToc[2].Title==smile&&emojiToc[3].Title==smile&&emojiToc[4].Title==":smile:"&&emojiToc[5].Title=="$:smile:$",
                "count="+emojiToc.Count);
            var emojiOutline=ScanSourceOutline(new StringTextSource(emojiHeadings),System.Threading.CancellationToken.None);
            check("r9 outline labels remain unchanged",emojiOutline.Count==5&&emojiOutline[0].Title==":smile:"&&
                emojiOutline[1].Title==":smile:"&&emojiOutline[2].Title==":smile:"&&emojiOutline[2].Children.Count==1&&
                emojiOutline[2].Children[0].Title==":smile:","count="+emojiOutline.Count);
            var inlineToc=ScanTocEntries("paragraph\n```foo```\n\n# Real Inline\n");
            char fc;int fl;bool ftb;
            check("r11 outline does not open fence on ```foo```",inlineToc.Count==1&&inlineToc[0].Title=="Real Inline"&&!MarkdownLivePreview.TryReadFence("```foo```".ToCharArray(),9,out fc,out fl,out ftb)&&MarkdownLivePreview.TryReadFence("```js".ToCharArray(),5,out fc,out fl,out ftb),"count="+inlineToc.Count);

            // 2.6.0 R11 (#12): ScanAnchorOffsets / ScanDefinitionOffsets skip front matter, <pre>, <table> and $$ math.
            string blocksFixture=
                "---\n"+
                "note: |\n"+
                "  # Same Heading\n"+
                "  # fm-only\n"+
                "  [^f1]: fake-fm\n"+
                "  ```\n"+
                "---\n\n"+
                "<pre>\n"+
                "# Same Heading\n"+
                "# pre-only\n"+
                "[^f2]: fake-pre\n"+
                "[^onlyfm]: fake\n"+
                "```\n"+
                "</pre>\n\n"+
                "$$\n"+
                "# Same Heading\n"+
                "# math-only\n"+
                "[^f3]: fake-math\n"+
                "$$\n\n"+
                "# Same Heading\n\n"+
                "Body[^f1] [^f2] [^f3] [go](#same-heading)\n\n"+
                "[^f1]: real-fm\n"+
                "[^f2]: real-pre\n"+
                "[^f3]: real-math\n";
            string blocksFile=Path.Combine(outDir,"link-probe-blocks.md");
            File.WriteAllText(blocksFile,blocksFixture,new UTF8Encoding(false));
            live.LoadFileCore(blocksFile);LinkProbePump(live);
            live.SetMode(true);LinkProbePump(live);
            TextDocument blocksDoc=live.source.Document;
            DocumentLine blocksBody=LinkProbeLineWith(blocksDoc,"Body[^f1]");
            DocumentLine realHeading=null;
            foreach(DocumentLine line in blocksDoc.Lines){
                if(line.LineNumber>=20&&blocksDoc.GetText(line)=="# Same Heading"){realHeading=line;break;}
            }
            DocumentLine realF1=LinkProbeLineWith(blocksDoc,"[^f1]: real-fm");
            DocumentLine realF2=LinkProbeLineWith(blocksDoc,"[^f2]: real-pre");
            DocumentLine realF3=LinkProbeLineWith(blocksDoc,"[^f3]: real-math");
            bool blocksReady=blocksBody!=null&&realHeading!=null&&realF1!=null&&realF2!=null&&realF3!=null;
            check("r11 blocks link fixture ready",blocksReady,"heading="+(realHeading==null?0:realHeading.LineNumber));
            if(blocksReady){
                live.source.Select(blocksBody.Offset,0);
                live.OpenLiveLink("#same-heading");LinkProbePump(live);
                int anchorCaretLine=blocksDoc.GetLineByOffset(Math.Min(live.source.CaretIndex,blocksDoc.TextLength)).LineNumber;
                check("r11 #anchor skips front matter/<pre>/$$ and hits real heading",anchorCaretLine==realHeading.LineNumber,"line="+anchorCaretLine+"/"+realHeading.LineNumber);

                live.source.Select(blocksBody.Offset,0);
                live.OpenLiveLink("#fm-only");live.OpenLiveLink("#pre-only");live.OpenLiveLink("#math-only");LinkProbePump(live);
                int stayedAnchorLine=blocksDoc.GetLineByOffset(Math.Min(live.source.CaretIndex,blocksDoc.TextLength)).LineNumber;
                check("r11 #anchor ignores headings inside front matter/<pre>/$$",stayedAnchorLine==blocksBody.LineNumber,"line="+stayedAnchorLine+"/"+blocksBody.LineNumber);

                live.source.Select(blocksBody.Offset,0);
                live.OpenLiveLink("#^f1");LinkProbePump(live);
                int f1Line=blocksDoc.GetLineByOffset(Math.Min(live.source.CaretIndex,blocksDoc.TextLength)).LineNumber;
                check("r11 footnote lookup skips [^f1]: inside front matter",f1Line==realF1.LineNumber,"line="+f1Line+"/"+realF1.LineNumber);

                live.source.Select(blocksBody.Offset,0);
                live.OpenLiveLink("#^f2");LinkProbePump(live);
                int f2Line=blocksDoc.GetLineByOffset(Math.Min(live.source.CaretIndex,blocksDoc.TextLength)).LineNumber;
                check("r11 footnote lookup skips [^f2]: inside <pre>",f2Line==realF2.LineNumber,"line="+f2Line+"/"+realF2.LineNumber);

                live.source.Select(blocksBody.Offset,0);
                live.OpenLiveLink("#^f3");LinkProbePump(live);
                int f3Line=blocksDoc.GetLineByOffset(Math.Min(live.source.CaretIndex,blocksDoc.TextLength)).LineNumber;
                check("r11 footnote lookup skips [^f3]: inside $$ math",f3Line==realF3.LineNumber,"line="+f3Line+"/"+realF3.LineNumber);
            }

            // 2.6.0 R12 (#8): editing a container boundary (<pre> -> <xpre> or $$ -> x$$) refreshes both [TOC] and Outline.
            string preTocFixture="<pre>\n# Inside Pre Heading\n</pre>\n\n[TOC]\n";
            string preTocFile=Path.Combine(outDir,"link-probe-outline-pre.md");
            File.WriteAllText(preTocFile,preTocFixture,new UTF8Encoding(false));
            live.LoadFileCore(preTocFile);LinkProbePump(live);
            live.SetMode(true);LinkProbePump(live);
            live.SetOutlinePanel(false);
            LinkProbeWaitFor(live,delegate{return live.tocData!=null&&Object.ReferenceEquals(live.tocData.Document,live.source.Document);},1200);
            int tocBefore=live.tocData==null? -1 : live.tocData.Entries.Length;
            live.source.Document.Insert(1,"x");
            LinkProbePump(live);
            LinkProbeWaitFor(live,delegate{return live.tocData!=null&&Object.ReferenceEquals(live.tocData.Version,live.source.Document.Version)&&live.tocData.Entries.Length==1;},1500);
            bool tocUpdatedAfterBreak=live.tocData!=null&&live.tocData.Entries.Length==1&&live.tocData.Entries[0].Title=="Inside Pre Heading";
            check("r12 breaking <pre> refreshes [TOC] with outline panel closed",tocBefore==0&&tocUpdatedAfterBreak,
                "before="+tocBefore+", after="+(live.tocData==null?-1:live.tocData.Entries.Length));

            live.source.Document.Remove(1,1);
            LinkProbePump(live);
            live.SetOutlinePanel(true);LinkProbePump(live);
            int outlineBefore=live.outline.Items.Count;
            live.source.Document.Insert(1,"x");
            LinkProbeWaitForOutline(live);
            bool outlineUpdatedAfterBreak=live.outline.Items.Count==1;
            live.source.Document.Remove(1,1);
            LinkProbeWaitForOutline(live);
            bool outlineUpdatedAfterRestore=live.outline.Items.Count==0;
            check("r12 breaking and restoring <pre> refreshes open Outline panel",outlineBefore==0&&outlineUpdatedAfterBreak&&outlineUpdatedAfterRestore,
                "before="+outlineBefore+", broken="+outlineUpdatedAfterBreak+", restored="+outlineUpdatedAfterRestore);
            VerifyR15OutlineAndShortcut(check);
            VerifyR16OutlineFreshness(live,check);
            VerifyLateAnchors(live,check);
            live.saved=live.text;live.savedTextMode=live.PlainText;live.Close();live=null;
            Verify271ForegroundOwnership(outDir,check);
            VerifyWrappedLinkEmptySpace(check);
        }catch(Exception ex){all=false;exit=2;report.Append("EXCEPTION ").Append(ex).Append('\n');}
        finally {
            Markdown.LinkOpener=null;ProbeDefaults.Live=oldDefault;
            if(live!=null){live.saved=live.text;live.savedTextMode=live.PlainText;live.Close();}
        }
        if(all)exit=0;else if(exit==0)exit=1;
        report.Append(all?"\nResult: PASS\n":"\nResult: FAIL\n");
        try {
            File.WriteAllText(Path.Combine(outDir,"link-probe.txt"),report.ToString(),new UTF8Encoding(false));
            string pass=Path.Combine(outDir,"link-probe-PASS.txt"),fail=Path.Combine(outDir,"link-probe-FAIL.txt");
            if(all){File.WriteAllText(pass,"PASS\n",new UTF8Encoding(false));if(File.Exists(fail))File.Delete(fail);}
            else{File.WriteAllText(fail,"FAIL\n",new UTF8Encoding(false));if(File.Exists(pass))File.Delete(pass);}
        }catch(IOException){exit=2;}
        return exit;
    }

    static void VerifyR15OutlineAndShortcut(Action<string,bool,string> check){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        var previous=ShortcutStore.Current;
        try{
            window.Show();window.Left=-20000;LinkProbePump(window);
            var first=window.activeDocument;
            window.CreateTab();LinkProbePump(window);
            window.textMode=false;window.activeDocument.TextMode=false;window.SetMode(true);window.SetLiveMode(true);
            window.SetOutlinePanel(true);window.ShowOutlineTab(false);LinkProbePump(window);
            for(int phase=0;phase<2;phase++){
                if(phase==1){
                    bool closed=window.CloseTab(first);LinkProbePump(window);
                    check("r15-06 close first tab",closed&&window.documents.Count==1,"closed="+closed);
                }
                string[] openers={"```","~~~","<pre>","<table>","$$"};
                string[] closers={"```","~~~","</pre>","</table>","$$"};
                for(int i=0;i<openers.Length;i++){
                    string fixture="[TOC]\n\n"+openers[i]+"\n# Hidden\n"+closers[i]+"\n\n# Outside\n";
                    window.SetText(fixture);LinkProbePump(window);window.RefreshOutline();LinkProbePump(window);
                    bool tracked=Object.ReferenceEquals(window.outlineTrackedDocument,window.source.Document)&&Object.ReferenceEquals(window.outlineDocChangedSource,window.source);
                    int at=fixture.IndexOf(openers[i],StringComparison.Ordinal);
                    if(i<2)window.source.Document.Remove(at,1);else window.source.Document.Insert(at,"x");
                    LinkProbePump(window);
                    LinkProbeWaitFor(window,delegate{return window.tocData!=null&&Object.ReferenceEquals(window.tocData.Version,window.source.Document.Version)&&window.tocData.Entries.Length>=1;},1500);
                    bool outline=window.outline.Items.Count>=1&&OutlineText((System.Windows.DependencyObject)window.outline.Items[0]).Contains("Hidden");
                    bool toc=window.tocData!=null&&Object.ReferenceEquals(window.tocData.Version,window.source.Document.Version)&&window.tocData.Entries.Length>=1&&window.tocData.Entries[0].Title=="Hidden";
                    check("r15-06 delimiter "+openers[i]+" phase "+phase,tracked&&outline&&toc,"tracked="+tracked+" outline="+outline+" toc="+toc);
                }
                window.SetText("```\ncode\n```\n\n# Outside\n");LinkProbePump(window);window.RefreshOutline();LinkProbePump(window);
                object row=window.outline.Items.Count==0?null:window.outline.Items[0];
                foreach(string marker in new[]{"#","=","-",">"}){
                    int at=window.source.Document.GetLineByNumber(2).EndOffset;
                    window.source.Document.Insert(at,marker);LinkProbePump(window);
                }
                check("r15-06 code edits keep outline phase "+phase,row!=null&&window.outline.Items.Count>0&&Object.ReferenceEquals(row,window.outline.Items[0]),"same="+(window.outline.Items.Count>0&&Object.ReferenceEquals(row,window.outline.Items[0])));
            }
            window.SetText("[TOC]\n\nbody\n\n# Parent\n## Child\n");LinkProbePump(window);
            var root=window.outline.Items.Count==1?window.outline.Items[0] as TreeViewItem:null;
            var child=root!=null&&root.Items.Count==1?root.Items[0] as TreeViewItem:null;
            var doc=window.source.Document;
            int bodyEnd=doc.GetLineByNumber(3).EndOffset;
            doc.Insert(bodyEnd,">");doc.Insert(bodyEnd+1,"-");
            bool pendingSmall=!Object.ReferenceEquals(window.displayedOutlineVersion,doc.Version);
            LinkProbeWaitForOutline(window);
            bool reused=root!=null&&child!=null&&window.outline.Items.Count==1&&Object.ReferenceEquals(window.outline.Items[0],root)&&
                root.Items.Count==1&&Object.ReferenceEquals(root.Items[0],child);
            int childOffset=doc.GetLineByNumber(6).Offset;
            var jump=child==null?null:child.Tag as OutlineJump;
            bool currentJump=jump!=null&&jump.Document==doc&&Object.ReferenceEquals(jump.Version,doc.Version)&&jump.Offset==childOffset;
            bool currentToc=window.tocData!=null&&Object.ReferenceEquals(window.tocData.Version,doc.Version)&&window.tocData.Entries.Length==2&&window.tocData.Entries[1].Offset==childOffset;
            check("r22-11 deferred outline keeps rows and updates jump and [TOC] offsets",pendingSmall&&reused&&currentJump&&currentToc,
                "pending="+pendingSmall+", reused="+reused+", jump="+currentJump+", toc="+currentToc);

            window.SetText("[TOC]\n\n# Before\n");LinkProbePump(window);window.RefreshOutline();LinkProbePump(window);
            object oldRow=window.outline.Items.Count==0?null:window.outline.Items[0];
            window.ShowOutlineTab(true);LinkProbePump(window);
            int heading=window.source.Document.GetLineByNumber(3).EndOffset;
            window.source.Document.Insert(heading,"X");LinkProbePump(window);
            LinkProbeWaitFor(window,delegate{return window.tocData!=null&&Object.ReferenceEquals(window.tocData.Version,window.source.Document.Version)&&window.tocData.Entries.Length==1&&window.tocData.Entries[0].Title=="BeforeX";},1500);
            bool deferred=window.sourceOutlineDirty&&window.outline.Items.Count>0&&Object.ReferenceEquals(oldRow,window.outline.Items[0]);
            bool hiddenToc=window.tocData!=null&&Object.ReferenceEquals(window.tocData.Version,window.source.Document.Version)&&window.tocData.Entries.Length==1&&window.tocData.Entries[0].Title=="BeforeX";
            window.ShowOutlineTab(false);LinkProbePump(window);
            check("r15-08 files tab defers tree while toc updates",deferred&&hiddenToc&&!window.sourceOutlineDirty&&window.outline.Items.Count>0&&OutlineText((System.Windows.DependencyObject)window.outline.Items[0]).Contains("BeforeX"),"deferred="+deferred+" toc="+hiddenToc);
            var large=new StringBuilder("# Large\n");for(int line=0;line<2100;line++)large.Append("body line\n");
            window.SetText(large.ToString());window.RefreshOutline();
            var pending=window.sourceOutlineTask;var largeVersion=window.source.Document.Version;
            window.ShowOutlineTab(true);
            LinkProbeWaitFor(window,delegate{return pending!=null&&pending.IsCompleted;},2000);
            bool unpublished=pending!=null&&pending.IsCompleted&&!Object.ReferenceEquals(window.displayedOutlineVersion,largeVersion);
            window.ShowOutlineTab(false);
            LinkProbeWaitFor(window,delegate{return Object.ReferenceEquals(window.displayedOutlineVersion,largeVersion);},2000);
            check("r15-08 pending large outline publishes only after opening outline",unpublished&&Object.ReferenceEquals(window.displayedOutlineVersion,largeVersion),"hidden="+unpublished+" largeIsCurrent="+Object.ReferenceEquals(largeVersion,window.source.Document.Version)+" shownIsCurrent="+Object.ReferenceEquals(window.displayedOutlineVersion,window.source.Document.Version)+" dirty="+window.sourceOutlineDirty+" filesTab="+window.outlineFilesTab+" visible="+window.outline.Visibility+" panel="+window.outlinePanelOpen+" task="+(window.sourceOutlineTask==null?"null":window.sourceOutlineTask.Status.ToString())+" pendingNodes="+(window.pendingSourceOutlineNodes!=null));

            ShortcutGesture key;ShortcutProfile secondaryOnly,both;string conflict;
            if(!ShortcutGesture.TryCreate(System.Windows.Input.ModifierKeys.None,System.Windows.Input.Key.F13,out key)||
               !ShortcutStore.Defaults.TrySetBinding("edit.copyPlain",1,key,true,out both,out conflict)||
               !both.TrySetBinding("edit.copyPlain",0,default(ShortcutGesture),false,out secondaryOnly,out conflict))throw new InvalidOperationException("Cannot prepare shortcut profile");
            bool primaryKept=both.DisplayText("edit.copyPlain") == both.GetBinding("edit.copyPlain").Primary.ToDisplayText();
            bool bothShown=both.DisplayText("edit.copyPlain",true).Contains(" / F13");
            ShortcutStore.Apply(secondaryOnly);LinkProbePump(window);
            MenuItem top=null;foreach(var pair in window.shortcutMenus)if(pair.Value=="edit.copyPlain"){top=pair.Key;break;}
            var menu=window.PrepareBodyMenu(0);MenuItem body=null;
            foreach(object entry in menu.Items){var item=entry as MenuItem;string id;if(item!=null&&window.shortcutMenus.TryGetValue(item,out id)&&id=="edit.copyPlain"){body=item;break;}}
            check("r15-15 secondary-only labels in menu and context menu",primaryKept&&bothShown&&secondaryOnly.DisplayText("edit.copyPlain")=="F13"&&secondaryOnly.DisplayText("edit.copyPlain",true)=="F13"&&top!=null&&top.InputGestureText=="F13"&&body!=null&&body.InputGestureText=="F13","top="+(top==null?"null":top.InputGestureText)+" body="+(body==null?"null":body.InputGestureText));

            window.editing=true;window.preview.IsChecked=true;window.UpdateLivePreview();LinkProbePump(window);
            string srcDoc="# Intro\n\nline\n\n## 목표 제목\n\n> ## 인용 제목\n\n세텍스트 제목\n---\n\n| # a | b |\n| - | - |\n";
            window.source.Document.Text=srcDoc;window.source.Select(0,0);LinkProbePump(window);
            bool sourceDetached=!window.LivePreviewAttached&&!window.PlainText;
            int expectedGoal=srcDoc.IndexOf("## 목표 제목",StringComparison.Ordinal);
            window.OpenLiveAnchor("#목표-제목");LinkProbePump(window);
            int landedGoal=window.source.CaretOffset;
            int expectedQuote=srcDoc.IndexOf("> ## 인용 제목",StringComparison.Ordinal);
            window.OpenLiveAnchor("#인용-제목");LinkProbePump(window);
            int landedQuote=window.source.CaretOffset;
            int expectedSetext=srcDoc.IndexOf("세텍스트 제목",StringComparison.Ordinal);
            window.OpenLiveAnchor("#세텍스트-제목");LinkProbePump(window);
            int landedSetext=window.source.CaretOffset;
            bool skQuote,skSetext,skTable;
            string hbQuote=MarkdownLivePreview.HeadingBodyAt(window.source.Document,window.source.Document.GetLineByOffset(expectedQuote),20000,out skQuote);
            string hbSetext=MarkdownLivePreview.HeadingBodyAt(window.source.Document,window.source.Document.GetLineByOffset(expectedSetext),20000,out skSetext);
            int tableRowOff=srcDoc.IndexOf("| # a | b |",StringComparison.Ordinal);
            string hbTable=MarkdownLivePreview.HeadingBodyAt(window.source.Document,window.source.Document.GetLineByOffset(tableRowOff),20000,out skTable);
            check("fb18r18-issue9 source view anchor jumps and HeadingBodyAt match WalkHeadings",
                sourceDetached&&landedGoal==expectedGoal&&landedQuote==expectedQuote&&landedSetext==expectedSetext&&
                skQuote&&hbQuote=="인용 제목"&&skSetext&&hbSetext=="세텍스트 제목"&&skTable&&hbTable==null,
                "detached="+sourceDetached+" goal="+landedGoal+"/"+expectedGoal+" quote="+landedQuote+"/"+expectedQuote+" setext="+landedSetext+"/"+expectedSetext+" hb="+hbQuote+"|"+hbSetext+"|"+(hbTable??"null"));

            var huge=new StringBuilder(22000*8);
            for(int i=0;i<20050;i++)huge.Append("line ").Append(i).Append('\n');
            huge.Append("## 끝 목표 제목\n");
            string hugeText=huge.ToString();
            int hugeExpected=hugeText.IndexOf("## 끝 목표 제목",StringComparison.Ordinal);
            window.source.Document.Text=hugeText;window.source.Select(0,0);LinkProbePump(window);
            window.OpenLiveAnchor("#끝-목표-제목");
            window.source.Document.Insert(0,"x");
            LinkProbeWaitFor(window,delegate{return window.source.CaretOffset==hugeExpected+1;},4000);
            check("fb18r18-issue9 source view async >20k lines anchor jump survives edit during scan",
                window.source.CaretOffset==hugeExpected+1,
                "caret="+window.source.CaretOffset+" expected="+(hugeExpected+1));

            var dupHuge=new StringBuilder(22000*8);
            for(int i=0;i<20050;i++)dupHuge.Append("line ").Append(i).Append('\n');
            dupHuge.Append("## Dup Heading\n\n");
            for(int i=0;i<50;i++)dupHuge.Append("mid ").Append(i).Append('\n');
            dupHuge.Append("## Dup Heading\n");
            string dupText=dupHuge.ToString();
            int firstDupOffset=dupText.IndexOf("## Dup Heading",StringComparison.Ordinal);
            window.LastLiveLinkError=null;
            window.source.Document.Text=dupText;window.source.Select(0,0);LinkProbePump(window);
            window.OpenLiveAnchor("#dup-heading-1");
            const string insertedHeading="## Dup Heading\n";
            window.source.Document.Insert(0,insertedHeading);
            int expectedShiftedDup=firstDupOffset+insertedHeading.Length;
            LinkProbeWaitFor(window,delegate{return window.source.CaretOffset==expectedShiftedDup;},4000);
            check("2.7.1 fix5 >20k duplicate heading edit-during-scan retries to accurate heading without CTS error",
                window.source.CaretOffset==expectedShiftedDup&&window.LastLiveLinkError==null,
                "caret="+window.source.CaretOffset+" expected="+expectedShiftedDup+" err="+(window.LastLiveLinkError==null?"none":window.LastLiveLinkError.GetType().Name));
            window.preview.IsChecked=false;window.UpdateLivePreview();LinkProbePump(window);
        }finally{
            ShortcutStore.Apply(previous);
            window.saved=window.text;window.savedBaseline=null;window.recoveredDocument=false;window.savedTextMode=window.PlainText;window.Close();
        }
    }

    static void Verify271ForegroundOwnership(string outDir,Action<string,bool,string> check){
        var app=Application.Current;
        string fileA=Path.Combine(outDir,"fg-a.md");
        string fileB=Path.Combine(outDir,"fg-b.md");
        string fileC=Path.Combine(outDir,"fg-c.md");
        string fileD=Path.Combine(outDir,"fg-d.md");
        string fileE=Path.Combine(outDir,"fg-e.md");
        File.WriteAllText(fileA,"# A\n",new UTF8Encoding(false));
        File.WriteAllText(fileB,"# B\n",new UTF8Encoding(false));
        File.WriteAllText(fileC,"# C\n",new UTF8Encoding(false));
        File.WriteAllText(fileD,"# D\n",new UTF8Encoding(false));
        File.WriteAllText(fileE,"# E\n",new UTF8Encoding(false));
        var created=new List<MainWindow>();
        var raised=new List<MainWindow>();
        var prevActive=DocumentActivation.ActiveWindow;
        MainWindow.ForegroundRequested=delegate(MainWindow w){raised.Add(w);};
        try{
            var w1=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=700,Height=500};
            w1.Show();w1.Left=-20000;w1.SetOpenInTabs(false);w1.LoadFile(fileA);LinkProbePump(w1);
            created.Add(w1);
            DocumentActivation.ActiveWindow=w1;

            raised.Clear();
            DocumentActivation.DispatchFiles(app,new[]{fileB});LinkProbePump(w1);
            MainWindow w2=MainWindow.WindowWithFile(app,fileB);
            if(w2!=null&&w2!=w1){w2.Left=-20000;created.Add(w2);}
            check("2.7.1 fix1 window-mode forward raises only new window, not previous window",
                w2!=null&&w2!=w1&&raised.Contains(w2)&&!raised.Contains(w1),
                "w2="+(w2!=null&&w2!=w1)+", raisedW1="+raised.Contains(w1)+", raisedW2="+raised.Contains(w2));

            raised.Clear();
            DocumentActivation.ActiveWindow=w1;
            DocumentActivation.DispatchFiles(app,new[]{fileB});LinkProbePump(w1);
            check("2.7.1 fix1 forward already-open file raises owning window only",
                w2!=null&&raised.Contains(w2)&&!raised.Contains(w1),
                "raisedW1="+raised.Contains(w1)+", raisedW2="+raised.Contains(w2));

            raised.Clear();
            var asyncDone=new System.Threading.Tasks.TaskCompletionSource<bool>();
            var asyncOp=new FileOperation {Name=fileE,BringToForeground=true,Completion=asyncDone};
            w1.EnqueueFileOperation(asyncOp);
            LinkProbeWaitFor(w1,delegate{return asyncDone.Task.IsCompleted;},3000);
            MainWindow wAsync=MainWindow.WindowWithFile(app,fileE);
            if(wAsync!=null&&wAsync!=w1){wAsync.Left=-20000;created.Add(wAsync);}
            check("2.7.1 fix1 async window-mode forward raises only new window, not previous window",
                wAsync!=null&&wAsync!=w1&&raised.Contains(wAsync)&&!raised.Contains(w1),
                "wAsync="+(wAsync!=null&&wAsync!=w1)+", raisedW1="+raised.Contains(w1)+", raisedAsync="+raised.Contains(wAsync));

            raised.Clear();
            w1.SetOpenInTabs(true);
            DocumentActivation.ActiveWindow=w1;
            int beforeTabCount=w1.OpenDocumentCount;
            DocumentActivation.DispatchFiles(app,new[]{fileC});LinkProbePump(w1);
            check("2.7.1 fix1 tab-mode forward reuses and raises target window",
                w1.OpenDocumentCount==beforeTabCount+1&&raised.Contains(w1),
                "tabs="+w1.OpenDocumentCount+"/"+(beforeTabCount+1)+", raisedW1="+raised.Contains(w1));

            var wBlank=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=700,Height=500};
            wBlank.Show();wBlank.Left=-20000;wBlank.SetOpenInTabs(false);LinkProbePump(wBlank);
            created.Add(wBlank);
            raised.Clear();
            DocumentActivation.ActiveWindow=wBlank;
            DocumentActivation.DispatchFiles(app,new[]{fileD});LinkProbePump(wBlank);
            check("2.7.1 fix1 window-mode untouched blank tab reuses and raises window",
                MainWindow.WindowWithFile(app,fileD)==wBlank&&raised.Contains(wBlank),
                "sameWindow="+(MainWindow.WindowWithFile(app,fileD)==wBlank)+", raisedBlank="+raised.Contains(wBlank));

            raised.Clear();
            int winBefore=app.Windows.Count;
            DocumentActivation.DispatchFiles(app,new string[0]);LinkProbePump(w1);
            MainWindow fresh=null;
            foreach(Window win in app.Windows){var mw=win as MainWindow;if(mw!=null&&!created.Contains(mw)){fresh=mw;mw.Left=-20000;created.Add(mw);break;}}
            check("2.7.1 fix1 empty forward creates and raises fresh window",
                app.Windows.Count>winBefore&&fresh!=null&&raised.Contains(fresh)&&!raised.Contains(w1),
                "created="+(fresh!=null)+", raisedFresh="+(fresh!=null&&raised.Contains(fresh))+", raisedW1="+raised.Contains(w1));
        }finally{
            MainWindow.ForegroundRequested=null;
            DocumentActivation.ActiveWindow=prevActive;
            foreach(var win in created){try{win.saved=win.text;win.savedBaseline=null;win.recoveredDocument=false;win.savedTextMode=win.PlainText;win.Close();}catch(Exception){}}
            foreach(Window win in new List<Window>(app.Windows.Count>0?System.Linq.Enumerable.Cast<Window>(app.Windows):new Window[0])){var mw=win as MainWindow;if(mw!=null){try{mw.saved=mw.text;mw.savedBaseline=null;mw.recoveredDocument=false;mw.savedTextMode=mw.PlainText;mw.Close();}catch(Exception){}}}
        }
    }

    static void VerifyR16OutlineFreshness(MainWindow window,Action<string,bool,string> check){
        window.SetOutlinePanel(false);window.ShowOutlineTab(false);window.SetMode(true);
        window.loading=true;window.preview.IsChecked=true;window.loading=false;window.SwitchSurface();LinkProbePump(window);
        bool raw=window.livePreview==null;
        var large=new StringBuilder("body line\n");for(int i=0;i<2100;i++)large.Append("body line\n");large.Append("\n# Large Heading\n");
        window.SetText(large.ToString());LinkProbePump(window);
        window.SetOutlinePanel(true);
        var initial=window.sourceOutlineTask;
        bool pending=initial!=null&&!initial.IsCompleted&&window.outline.Items.Count==0;
        window.source.Document.Insert(4,"x");
        var editedVersion=window.source.Document.Version;
        LinkProbeWaitFor(window,delegate{return Object.ReferenceEquals(window.displayedOutlineVersion,editedVersion);},3000);
        var largeRow=window.outline.Items.Count==1?window.outline.Items[0] as SourceOutlineNode:null;
        bool current=Object.ReferenceEquals(window.displayedOutlineVersion,editedVersion);
        check("s16-01 first large outline retries after body typing",pending&&current&&largeRow!=null&&largeRow.Title=="Large Heading"&&largeRow.Offset==window.source.Document.GetLineByNumber(2103).Offset,"initial pending="+pending+", current="+current);

        VerifyR16RawOutlineEdit(window,check,"s16-02 heading space","# 제목\n\nbody\n",1,1," ","",1,0,"제목",raw);
        VerifyR16RawOutlineEdit(window,check,"r16-07 fence close","```\ncode\n```\n\n# Outside\n",3,3,"","js",1,0,"Outside",raw);
        VerifyR16RawOutlineEdit(window,check,"r16-07 math close","$$\n# Revealed\n$$\n\n# Outside\n",3,2,"","x$$",1,2,"Outside",raw);
        VerifyR16RawOutlineEdit(window,check,"s17-02 quote paragraph","> \nTitle\n===\n",1,2,"","x",1,0,"Title",raw);
        VerifyR16RawOutlineEdit(window,check,"s17-02 nested quote paragraph","> > \nTitle\n===\n",1,4,"","x",1,0,"Title",raw);

        window.SetOutlinePanel(false);
        window.loading=true;window.preview.IsChecked=false;window.loading=false;window.SwitchSurface();
        foreach(bool files in new[]{false,true}){
            window.ShowOutlineTab(files);window.SetOutlinePanel(files);
            window.SetText("[TOC]\n\n# Existing\n\nNew heading\n");
            window.source.Select(window.source.Document.GetLineByNumber(5).Offset,0);LinkProbePump(window);
            string step=files?"files tab":"panel closed";
            bool baseline=LinkProbeRenderedToc(window,1,"Existing");
            window.headingButtons[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            bool applied=LinkProbeRenderedToc(window,2,"New heading");
            window.Undo();bool undone=LinkProbeRenderedToc(window,1,"Existing");
            window.Redo();bool redone=LinkProbeRenderedToc(window,2,"New heading");
            bool hidden=files?window.outlinePanelOpen&&window.outlineFilesTab:!window.outlinePanelOpen;
            check("r16-04 toolbar heading/undo/redo refresh rendered [TOC] on "+step,baseline&&applied&&undone&&redone&&hidden,
                "initial="+baseline+", applied="+applied+", undone="+undone+", redone="+redone+", tree hidden="+hidden);
        }
        window.SetOutlinePanel(false);
    }
    static void VerifyLateAnchors(MainWindow window,Action<string,bool,string> check){
        var text=new StringBuilder();
        for(int i=0;i<4500;i++)text.Append("line ").Append(i).Append('\n');
        text.Append("\n## Late Target\n");
        for(int i=0;i<500;i++)text.Append("tail ").Append(i).Append('\n');
        string late=text.ToString();int expected=late.IndexOf("## Late Target",StringComparison.Ordinal);
        window.ShowOutlineTab(false);
        foreach(string route in new[]{"sync","outline","async"}){
            window.SetOutlinePanel(route=="outline");
            window.SetText(late+route);window.SetMode(true);window.UpdateLayout();
            if(route=="outline")LinkProbeWaitFor(window,delegate{return Object.ReferenceEquals(window.displayedOutlineVersion,window.source.Document.Version);},4000);
            window.source.Select(0,0);
            var document=window.source.Document;var session=window.livePreview;
            bool unread=session!=null&&!session.Info(document.GetLineByOffset(expected)).StateKnown;
            int listed=route=="outline"?window.TryOutlineAnchor("late-target"):-1;
            if(route=="async")window.StartLiveAnchorSearch(document,"late-target");else window.OpenLiveAnchor("#late-target");
            LinkProbeWaitFor(window,delegate{return window.source.CaretOffset==expected;},4000);
            check("a heading past the first 2,000 lines is reached by the "+route+" route",(unread||route=="outline")&&window.source.CaretOffset==expected&&(route!="outline"||listed==expected),
                "unread="+unread+", caret="+window.source.CaretOffset+"/"+expected+", listed="+listed);
        }
        window.SetOutlinePanel(false);
        window.SetText("```\n# Code\n```\n\n# Real\n");LinkProbePump(window);
        var shown=window.source.Document;var known=window.livePreview;
        var code=shown.GetLineByNumber(2);var real=shown.GetLineByNumber(5);
        check("a known code line that looks like a heading is no anchor",known!=null&&known.Info(code).StateKnown&&!LiveAnchorAt(shown,known,code,"code")&&LiveAnchorAt(shown,known,real,"real"),null);
    }
    static void VerifyR16RawOutlineEdit(MainWindow window,Action<string,bool,string> check,string name,string fixture,int line,int column,string oldText,string newText,int beforeCount,int afterCount,string restoredTitle,bool raw){
        window.SetText(fixture);LinkProbePump(window);LinkProbeWaitForOutline(window);
        int before=window.outline.Items.Count;
        var document=window.source.Document;
        int at=document.GetLineByNumber(line).Offset+column;
        document.Replace(at,oldText.Length,newText);LinkProbeWaitForOutline(window);
        int after=window.outline.Items.Count;
        document.Replace(at,newText.Length,oldText);LinkProbeWaitForOutline(window);
        int restored=window.outline.Items.Count;
        bool title=restored>0&&OutlineText((DependencyObject)window.outline.Items[0]).Contains(restoredTitle);
        check(name+" with raw outline",raw&&before==beforeCount&&after==afterCount&&restored==beforeCount&&title,
            "raw="+raw+", before="+before+", edited="+after+", restored="+restored);
    }
    static bool LinkProbeRenderedToc(MainWindow window,int count,string lastTitle){
        bool rendered=false;
        LinkProbeWaitFor(window,delegate{
            var session=window.livePreview;
            if(session==null||session.Toc==null||!Object.ReferenceEquals(session.Toc.Version,window.source.Document.Version)||
                session.Toc.Entries.Length!=count||session.Toc.Entries[count-1].Title!=lastTitle)return false;
            var line=window.source.TextArea.TextView.GetVisualLine(1);
            if(line==null)return false;
            foreach(var element in line.Elements){
                var toc=element as MarkdownLivePreview.TocElement;
                if(toc!=null&&toc.Layout!=null&&toc.Layout.Count==count){rendered=true;return true;}
            }
            return false;
        },2000);
        return rendered;
    }

    static void LinkProbeOfflinePaths(Action<string,bool,string> check){
        const string drive=@"C:\docs\a (b).md", share=@"\\server\share\notes.txt";
        string encodedDrive=MarkdownCommands.SerializeLinkDestination(drive),encodedShare=MarkdownCommands.SerializeLinkDestination(share);
        string fragment;
        string localDrive=Markdown.LinkedDocumentPath(encodedDrive+"?q=test#part","",out fragment);
        bool driveOk=localDrive==drive&&fragment=="#part";
        string localShare=Markdown.LinkedDocumentPath(encodedShare,"",out fragment);
        string percentName=Markdown.LinkedDocumentPath(@"C:%5Cdocs%5C50%2520.md","",out fragment);
        check("r4 encoded drive and UNC resolve without a saved base",driveOk&&localShare==share&&percentName==@"C:\docs\50%20.md",localDrive+" | "+localShare+" | "+percentName);
        foreach(string rawPath in new[]{@"C:\docs\50%20off#1.md",@"\\server\share\50%20off#1.txt"}){
            var body=new TextDocument("file");
            CommandResult inserted=MarkdownCommands.InsertLink(body,0,4,rawPath);
            string markdown=inserted==null||inserted.Edits.Count!=1?"":inserted.Edits[0].Text;
            int destination=markdown.IndexOf("](",StringComparison.Ordinal);
            int end=markdown.LastIndexOf(')');
            string target=destination>=0&&end>destination+2?markdown.Substring(destination+2,end-destination-2):"";
            string actual=Markdown.LinkedDocumentPath(target+"?view=1#jump","",out fragment);
            check("r5 Insert Link preserves literal percent and hash in "+rawPath,actual==rawPath&&fragment=="#jump",markdown);
        }
        string html=HtmlExporter.Convert("[drive]("+encodedDrive+") [share]("+encodedShare+") [web](https://example.invalid/a%2Fb)","","");
        check("r4 HTML exports rooted file paths without rewriting escaped web URLs",
            html.Contains("href=\""+new Uri(drive,UriKind.Absolute).AbsoluteUri+"\"")&&html.Contains("href=\"file://server/share/notes.txt\"")&&html.Contains("href=\"https://example.invalid/a%2Fb\""),null);
        var rich=new FlowDocument();var paragraph=new Paragraph();var richLink=new Hyperlink(new Run("rich"));
        richLink.Tag=@"C:\docs\some (file)<name>.txt";paragraph.Inlines.Add(richLink);rich.Blocks.Add(paragraph);
        check("r4 rich-text writer uses shared destination serialization",MarkdownWriter.Write(rich).Contains("](C:%5Cdocs%5Csome%20%28file%29%3Cname%3E.txt)"),null);

        const string badge="[![Build](missing.png)](https://example.invalid/ci)";
        const string nested="[see [1]](https://example.invalid/nested)";
        string links=badge+"\n\n"+nested+"\n\n[1]: https://example.invalid/not-the-nested-link";
        string linksHtml=HtmlExporter.Convert(links,"","");
        var print=Markdown.Parse(links,16,"Malgun Gothic",Brushes.Black,false,"");
        var first=print.Blocks.FirstBlock as Paragraph;
        var badgeLink=first==null?null:first.Inlines.FirstInline as Hyperlink;
        string linksTxt=MarkdownPlainText.Convert(links);
        check("r4 linked images and balanced labels agree in print, HTML and TXT",
            badgeLink!=null&&Object.Equals(badgeLink.Tag,"https://example.invalid/ci")&&badgeLink.Inlines.FirstInline is Run&&
            ((Run)badgeLink.Inlines.FirstInline).Text=="[이미지: Build]"&&
            linksHtml.Contains("<a href=\"https://example.invalid/ci\"><img src=\"missing.png\" alt=\"Build\"></a>")&&
            linksHtml.Contains("<a href=\"https://example.invalid/nested\">see [1]</a>")&&
            linksTxt.StartsWith("[이미지: Build]\n\nsee [1]\n",StringComparison.Ordinal),LinkProbeShow(linksTxt));

        const string formula=@"\{x\} a \\ b \ dx *raw*";
        string references="<pre>\n[a]: https://example.invalid/pre\n[^pre]: fake\n</pre>\n\n$$\n"+formula+"\n- minus\n# hash\n[^math]: fake\n$$\n\n"+
            "[ref][a] foot[^real]\n\n[a]: https://example.invalid/first\n[A]: https://example.invalid/second\n[^real]: real";
        string refsHtml=HtmlExporter.Convert(references,"","");
        string refsTxt=MarkdownPlainText.Convert(references);
        var table=new ReferenceTable();table.Scan(references.Split('\n'),0);
        check("r4 definitions are first-wins and literal containers do not consume note numbers",
            table.Links.Count==1&&table.Links["A"]=="https://example.invalid/first"&&table.Notes.Count==1&&table.Number("real")==1&&
            refsHtml.Contains("href=\"https://example.invalid/first\"")&&refsTxt.Contains("ref foot1"),LinkProbeShow(refsTxt));
        check("r4 TXT preserves display math literally without the delimiters",
            refsTxt.Contains(formula+"\n- minus\n# hash\n[^math]: fake\n")&&!refsTxt.Contains("$$")&&MarkdownPlainText.Convert("$$ "+formula+" $$")==formula,null);
    }

    static void VerifyWrappedLinkEmptySpace(Action<string,bool,string> check){
        const string url="https://example.invalid/long";
        const string text="[alpha beta gamma delta epsilon zeta eta theta iota]("+url+")";
        var editor=new SourceEditor {FontFamily=new FontFamily("Malgun Gothic"),FontSize=16,WordWrap=true};
        var settings=new MarkdownLivePreview.Settings {FontSize=16,Family="Malgun Gothic",LinePercent=150,WordWrap=true,HideMarkers=true};
        var session=MarkdownLivePreview.Attach(editor,settings);
        var window=new Window {Left=-20000,Top=0,Width=220,Height=300,ShowInTaskbar=false,ShowActivated=false,WindowStyle=WindowStyle.None,Content=editor};
        try{
            editor.Text=text+"\n\nafter";
            editor.Select(editor.Document.GetLineByNumber(3).Offset,0);
            window.Show();
            LinkProbePump(window);
            var view=editor.TextArea.TextView;
            VisualLine visual=view.GetVisualLine(1);
            if(visual==null||visual.TextLines.Count<2){
                check("F16 wrapped link empty space returns no link hit",false,"lines="+(visual==null?0:visual.TextLines.Count));
                return;
            }
            System.Windows.Media.TextFormatting.TextLine upper=visual.TextLines[0];
            double midY=visual.VisualTop+upper.Height*0.5-view.VerticalOffset;
            Point emptyPoint=new Point(upper.WidthIncludingTrailingWhitespace+25-view.HorizontalOffset,midY);
            Point lastGlyphPoint=new Point(Math.Max(2,upper.Width-3)-view.HorizontalOffset,midY);
            int emptyHit=session.LinkHitOffset(emptyPoint);
            int lastHit=session.LinkHitOffset(lastGlyphPoint);
            string lastUrl=lastHit>=0?session.LinkAt(lastHit):null;
            check("F16 wrapped link empty space returns no link hit",emptyHit==-1&&lastUrl==url,
                "emptyHit="+emptyHit+" lastHit="+lastHit+" lastUrl="+(lastUrl??"null")+" lines="+visual.TextLines.Count+" w="+upper.Width.ToString("0.#",CultureInfo.InvariantCulture));
        }finally{
            try{session.Dispose();}catch(Exception){}
            try{window.Close();}catch(Exception){}
        }
    }
    static void LinkProbePump(Window window) {
        window.UpdateLayout();
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
        window.UpdateLayout();
        var main=window as MainWindow;
        if(main!=null&&main.source!=null)main.source.TextArea.TextView.EnsureVisualLines();
    }
    static void LinkProbeWaitForOutline(MainWindow window){
        LinkProbeWaitFor(window,delegate{return Object.ReferenceEquals(window.displayedOutlineVersion,window.source.Document.Version);},1500);
    }
    static void LinkProbeWaitFor(Window window,Func<bool> done,int timeoutMs){
        var deadline=DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while(DateTime.UtcNow<deadline){
            LinkProbePump(window);
            if(done())return;
            System.Threading.Thread.Sleep(15);
        }
    }
    static bool LinkProbeNear(double value,double expected){return Math.Abs(value-expected)<0.01;}
    static Color LinkProbeColor(Brush brush){var solid=brush as SolidColorBrush;return solid==null?Colors.Transparent:solid.Color;}
    static bool LinkProbeHasStyle(MarkdownLivePreview.LineInfo info,int relative,MarkdownLivePreview.Style style){foreach(MarkdownLivePreview.StyledPart part in info.Styles)if(relative>=part.Start&&relative<part.Start+part.Length&&(part.Style&style)==style)return true;return false;}
    static VisualLineElement LinkProbeElement(VisualLine line,int relative){
        if(line==null)return null;
        foreach(VisualLineElement element in line.Elements){
            int start=element.RelativeTextOffset;
            if(relative>=start&&relative<start+element.DocumentLength&&element.VisualLength>0)return element;
        }
        return null;
    }
    static string LinkProbeGlyphFamily(VisualLine visual,char target){
        if(visual==null)return "(no visual line)";
        foreach(System.Windows.Media.TextFormatting.TextLine text in visual.TextLines)
            foreach(System.Windows.Media.TextFormatting.IndexedGlyphRun run in text.GetIndexedGlyphRuns()){
                GlyphRun glyphs=run.GlyphRun;
                if(glyphs.Characters==null||glyphs.GlyphTypeface==null)continue;
                foreach(char c in glyphs.Characters)if(c==target)return LinkProbePrimaryFamily(glyphs.GlyphTypeface);
            }
        return "(glyph not drawn)";
    }
    static string LinkProbePrimaryFamily(GlyphTypeface face){
        string name;
        if(face.FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-US"),out name))return name;
        foreach(KeyValuePair<CultureInfo,string> pair in face.FamilyNames)return pair.Value;
        return "(unnamed)";
    }
    static string LinkProbeJoin(List<string> values){var text=new StringBuilder();for(int i=0;i<values.Count;i++){if(i>0)text.Append(',');text.Append(values[i]);}return text.ToString();}
    static DocumentLine LinkProbeLineWith(TextDocument document,string needle){
        foreach(DocumentLine line in document.Lines)if(document.GetText(line).Contains(needle))return line;
        return null;
    }
    static int LinkProbeOffsetOf(TextDocument document,string needle){
        DocumentLine line=LinkProbeLineWith(document,needle);
        return line==null?-1:line.Offset+document.GetText(line).IndexOf(needle,StringComparison.Ordinal);
    }
    static string LinkProbeNewlines(string value){return value==null?null:value.Replace("\r\n","\n").Replace('\r','\n');}
    static string LinkProbeShow(string value){
        if(value==null)return "null";
        string single=LinkProbeNewlines(value).Replace("\n","\\n");
        return single.Length>40?single.Substring(0,40)+"...":single;
    }
}
}
