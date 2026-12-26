using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MDNote {
public static partial class Markdown {
    // Rich copy (RTF) only: WPF's RTF writer drops UI containers, so every picture/control site emits its text instead.
    [ThreadStatic] internal static bool RichCopy;
    [ThreadStatic] static int quoteDepth;
    // WPF's RTF writer serializes a newline inside a Run as a space, not an RTF line break.
    static void RichCopyLineBreaks(Paragraph paragraph){
        var runs=new System.Collections.Generic.List<Run>();CollectRuns(paragraph.Inlines,runs);
        foreach(Run run in runs){
            string text=run.Text;if(text.IndexOf('\n')<0)continue;
            string[] parts=text.Split('\n');run.Text=parts[0];var siblings=run.SiblingInlines;Inline after=run;
            for(int k=1;k<parts.Length;k++){var line=new LineBreak();siblings.InsertAfter(after,line);var next=new Run(parts[k]){Foreground=run.Foreground,FontWeight=run.FontWeight,FontStyle=run.FontStyle};siblings.InsertAfter(line,next);after=next;}
        }
    }
    // Word treats a WPF fallback list as one unknown font name, and WPF's RTF writer emits \b only for FontWeights.Bold (700).
    static void RichCopyFonts(DependencyObject node){
        var element=node as TextElement;
        if(element!=null){
            if(element.ReadLocalValue(TextElement.FontFamilyProperty)!=DependencyProperty.UnsetValue){
                FontFamily font=element.FontFamily;string source=font.Source;int comma=source.IndexOf(',');
                if(comma>0)element.FontFamily=new FontFamily(element is Inline&&IsInlineCodeFont(font)?"Consolas":source.Substring(0,comma).Trim());
            }
            if(element.ReadLocalValue(TextElement.FontWeightProperty)!=DependencyProperty.UnsetValue&&element.FontWeight.ToOpenTypeWeight()>=600&&element.FontWeight!=FontWeights.Bold)element.FontWeight=FontWeights.Bold;
        }
        var document=node as FlowDocument;
        if(document!=null){
            string source=document.FontFamily.Source;int comma=source.IndexOf(',');if(comma>0)document.FontFamily=new FontFamily(source.Substring(0,comma).Trim());
            if(document.ReadLocalValue(FlowDocument.FontWeightProperty)!=DependencyProperty.UnsetValue&&document.FontWeight.ToOpenTypeWeight()>=600&&document.FontWeight!=FontWeights.Bold)document.FontWeight=FontWeights.Bold;
        }
        foreach(object child in LogicalTreeHelper.GetChildren(node)){var next=child as DependencyObject;if(next!=null)RichCopyFonts(next);}
    }
    static void CollectRuns(InlineCollection inlines,System.Collections.Generic.List<Run> runs){foreach(Inline inline in inlines){var run=inline as Run;if(run!=null){runs.Add(run);continue;}var span=inline as Span;if(span!=null)CollectRuns(span.Inlines,runs);}}
    static Paragraph RichCopyRule(bool dark){return new Paragraph {FontSize=2,LineHeight=Double.NaN,BorderBrush=dark?Brush(110,118,130):Brush(220,222,226),BorderThickness=new Thickness(0,0,0,1),Margin=new Thickness(0,10,0,10)};}
#if PROBES
    internal static Action<string,int> DiagnosticStage=null;
#endif
    static void Stage(string name,int count){
#if PROBES
        var observer=DiagnosticStage;if(observer!=null)observer(name,count);
#endif
    }
    internal static bool IsInlineCodeFont(FontFamily font){return font!=null&&(String.Equals(font.Source,"Consolas, Malgun Gothic",StringComparison.OrdinalIgnoreCase)||font.Source.EndsWith(", Consolas, Malgun Gothic",StringComparison.OrdinalIgnoreCase));}
    internal static FontFamily InlineCodeFont(string family){return new FontFamily(family+", Consolas, Malgun Gothic");}
    internal static double HeadingScale(int level){return level==1?2:level==2?1.6:level==3?1.3:level==4?1.15:level==5?1.1:1.06;}
    internal static int HeadingLevel(Paragraph paragraph,double normal){if(paragraph.FontWeight.ToOpenTypeWeight()<600||paragraph.FontSize<=normal*1.05)return 0;double ratio=paragraph.FontSize/normal,best=Double.MaxValue;int found=0;for(int level=1;level<=6;level++){double distance=Math.Abs(ratio-HeadingScale(level));if(distance<best){best=distance;found=level;}}return found;}
    static int ImageDecodeWidth(Uri uri){if(!uri.IsFile)return 0;try{using(var image=System.Drawing.Image.FromFile(uri.LocalPath))return Math.Min(1400,image.Width);}catch{return 0;}}
    static SolidColorBrush Brush(byte r,byte g,byte b){return new SolidColorBrush(Color.FromRgb(r,g,b));}
    static InlineHtml.Tag HtmlTagLine(string line){int start;return InlineHtml.BlockTagLine(line,out start);}
    static InlineHtml.Tag HtmlSingleLine(string line){InlineHtml.Tag open;return MarkdownPlainText.SingleLineHtmlBlock(line,out open)?open:null;}
    static int HtmlAlignValue(InlineHtml.Tag tag,string line){
        if(tag.Name=="center")return 1;
        string align=InlineHtml.Attribute(line,tag,"align");
        if(String.Equals(align,"center",StringComparison.OrdinalIgnoreCase))return 1;
        if(String.Equals(align,"right",StringComparison.OrdinalIgnoreCase))return 2;
        return 0;
    }
    static int HtmlBodyEnd(string[] lines,int opener,string name,int frontMatter,ref MarkdownLivePreview.BlockState state,ref int stepped,Action checkpoint,out int last){
        int depth=state.HtmlDepth,since=state.HtmlOriginLine(),nested=1;bool list=name=="ul"||name=="ol",expired=false;
        for(int next=opener+1;next<lines.Length;next++){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            MarkdownLivePreview.LineBlockInfo block;
            var following=MarkdownLivePreview.StepOutputBlock(lines,next,frontMatter,state,out block);
            InlineHtml.Tag tag=HtmlTagLine(lines[next]);
            if(!expired&&(following.HtmlDepth<depth||following.HtmlOriginLine()!=since)){
                if(tag!=null&&tag.Closing&&next+1-since<=MarkdownLivePreview.HtmlLineLimit&&following.HtmlDepth==depth-1){state=following;stepped=last=next;return next;}
                if(!list||since<=0||next+1-since<=MarkdownLivePreview.HtmlLineLimit){last=next-1;return next;}
                expired=true;
            }
            if(list&&tag!=null&&tag.Name==name&&block.Before.Fence=='\0'&&block.Before.Math==0&&block.Before.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(block.Before)){
                if(!tag.Closing)nested++;
                else if(--nested==0&&expired){state=following;stepped=last=next;return next;}
            }
            state=following;stepped=next;
        }
        last=lines.Length-1;return lines.Length;
    }
    internal static bool TryHtmlLiStart(string line,out InlineHtml.Tag tag,out string inlineBody,out bool closedOnLine){
        tag=HtmlTagLine(line);
        if(tag!=null&&!tag.Closing&&tag.Name=="li"){inlineBody=null;closedOnLine=false;return true;}
        tag=HtmlSingleLine(line);
        if(tag!=null&&tag.Name=="li"){inlineBody=line.Substring(tag.End,tag.CloseStart-tag.End);closedOnLine=true;return true;}
        int start;
        tag=InlineHtml.LeadingBlockTag(line,out start);
        if(tag!=null&&!tag.Closing&&tag.Name=="li"){inlineBody=line.Substring(tag.End).TrimStart(' ','\t');closedOnLine=false;return true;}
        tag=null;inlineBody=null;closedOnLine=false;return false;
    }
    static int HtmlAlignedTagEnd(string[] lines,int opener,string name,int frontMatter,ref MarkdownLivePreview.BlockState state,ref int stepped,Action checkpoint,out int last){
        int depth=state.HtmlDepth,since=state.HtmlOriginLine(),nested=1;
        var savedState=state;int savedStepped=stepped;
        int maxNext=Math.Min(lines.Length,opener+1+MarkdownLivePreview.HtmlLineLimit);
        for(int next=opener+1;next<maxNext;next++){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            MarkdownLivePreview.LineBlockInfo block;
            var following=MarkdownLivePreview.StepOutputBlock(lines,next,frontMatter,state,out block);
            if(depth>0&&(following.HtmlDepth<depth||following.HtmlOriginLine()!=since))break;
            if(block.Before.Fence=='\0'&&block.Before.Math==0&&block.Before.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(block.Before)&&following.HtmlDepth==depth){
                InlineHtml.Tag tag=HtmlTagLine(lines[next]);
                if(tag!=null&&tag.Name==name){
                    if(tag.Closing){if(--nested==0){state=following;stepped=last=next;return next;}}
                    else nested++;
                }
            }
            state=following;stepped=next;
        }
        state=savedState;stepped=savedStepped;last=opener;return -1;
    }
    static int HtmlLiBodyEnd(string[] lines,int opener,int frontMatter,bool inHtmlList,ref MarkdownLivePreview.BlockState state,ref int stepped,Action checkpoint,out int last,out bool foundEnd,out bool trailingClose){
        int depth=state.HtmlDepth,since=state.HtmlOriginLine();
        var savedState=state;int savedStepped=stepped;
        int maxNext=Math.Min(lines.Length,opener+1+MarkdownLivePreview.HtmlLineLimit);
        foundEnd=false;trailingClose=false;
        for(int next=opener+1;next<maxNext;next++){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            MarkdownLivePreview.LineBlockInfo block;
            var following=MarkdownLivePreview.StepOutputBlock(lines,next,frontMatter,state,out block);
            bool plain=block.Before.Fence=='\0'&&block.Before.Math==0&&block.Before.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(block.Before);
            if(depth>0&&(following.HtmlDepth<depth||following.HtmlOriginLine()!=since)){
                last=next-1;foundEnd=true;return next;
            }
            if(plain&&following.HtmlDepth==depth){
                if(HtmlTagLine(lines[next])==null&&MarkdownPlainText.HtmlLiItems(lines[next])==null&&MarkdownPlainText.TrailingLiClose(lines[next])>=0){
                    state=following;stepped=last=next;foundEnd=true;trailingClose=true;return next+1;
                }
                InlineHtml.Tag tag=HtmlTagLine(lines[next]);
                if(tag!=null&&tag.Name=="li"){
                    if(tag.Closing){state=following;stepped=last=next;foundEnd=true;return next;}
                    last=next-1;foundEnd=true;return next;
                }
                InlineHtml.Tag nextLi;string nextBody;bool nextClosed;
                if(TryHtmlLiStart(lines[next],out nextLi,out nextBody,out nextClosed)){last=next-1;foundEnd=true;return next;}
            }
            state=following;stepped=next;
        }
        if(!inHtmlList){state=savedState;stepped=savedStepped;last=opener;return opener;}
        last=maxNext-1;foundEnd=true;return maxNext;
    }
    static string JoinLiBody(string[] lines,int from,int end,bool trailingClose){
        if(end<=from)return "";
        int close=trailingClose?MarkdownPlainText.TrailingLiClose(lines[end-1]):-1;
        if(close<0)return String.Join("\n",lines,from,end-from);
        string head=end-1>from?String.Join("\n",lines,from,end-1-from)+"\n":"";
        return head+lines[end-1].Substring(0,close).TrimEnd(' ','\t');
    }
    static void MoveBlocks(FlowDocument source,BlockCollection target){
        while(source.Blocks.FirstBlock!=null){Block block=source.Blocks.FirstBlock;source.Blocks.Remove(block);target.Add(block);}
    }
    static void StyleHeading(Paragraph paragraph,double size,int level){
        paragraph.FontSize=size*HeadingScale(level);
        paragraph.FontWeight=FontWeights.Bold;
        paragraph.LineHeight=Double.NaN;
        paragraph.Margin=new Thickness(0,level==1?8:18,0,10);
    }
    static void ApplyHtmlAlignment(Block block,TextAlignment align){
        if(block.Resources.Contains("HtmlAligned"))return;
        var paragraph=block as Paragraph;
        if(paragraph!=null){paragraph.TextAlignment=align;return;}
        var section=block as Section;
        if(section!=null){foreach(Block child in section.Blocks)ApplyHtmlAlignment(child,align);return;}
        var list=block as System.Windows.Documents.List;
        if(list!=null){foreach(ListItem item in list.ListItems)foreach(Block child in item.Blocks)ApplyHtmlAlignment(child,align);}
    }
    static void EnumerateUnownedHtmlListItems(BlockCollection blocks,Action<Paragraph> visit){
        foreach(Block block in blocks){
            var paragraph=block as Paragraph;
            if(paragraph!=null){
                if(paragraph.Resources.Contains("HtmlLi")&&!paragraph.Resources.Contains("HtmlListOwned"))visit(paragraph);
                continue;
            }
            var section=block as Section;
            if(section!=null&&section.Resources.Contains("HtmlListContainer"))EnumerateUnownedHtmlListItems(section.Blocks,visit);
        }
    }
    static void MarkHtmlListItemsOwned(FlowDocument document){
        EnumerateUnownedHtmlListItems(document.Blocks,delegate(Paragraph paragraph){paragraph.Resources["HtmlListOwned"]=true;});
    }
    static void NumberHtmlItems(FlowDocument document,string olLine,InlineHtml.Tag olTag){
        var items=new List<Paragraph>();
        EnumerateUnownedHtmlListItems(document.Blocks,delegate(Paragraph paragraph){
            var run=paragraph.Inlines.FirstInline as Run;
            if(run!=null&&run.Text=="•  ")items.Add(paragraph);
        });
        if(items.Count==0)return;
        bool reversed,hasStart;int start;
        MarkdownLivePreview.ReadHtmlOlAttributes(olLine,olTag,out reversed,out start,out hasStart);
        long number=hasStart?(long)start:(reversed?(long)items.Count:1L);
        long step=reversed?-1L:1L;
        for(int i=0;i<items.Count;i++){
            Paragraph paragraph=items[i];
            var run=paragraph.Inlines.FirstInline as Run;
            if(run==null)continue;
            paragraph.Resources["HtmlListOwned"]=true;
            if(paragraph.Resources.Contains("HtmlLiValue")&&paragraph.Resources["HtmlLiValue"] is int)number=(int)paragraph.Resources["HtmlLiValue"];
            run.Text=number.ToString(System.Globalization.CultureInfo.InvariantCulture)+".  ";
            number+=step;
        }
    }
    static Paragraph HtmlCodeParagraph(string code,double size,bool dark){
        return CodeParagraph(code,size,dark,null);
    }
    static Paragraph CodeParagraph(string code,double size,bool dark,string language){
        var p=new Paragraph(new Run(code)){FontFamily=new FontFamily("Consolas, Malgun Gothic"),FontSize=size*.9,Background=dark?Brush(55,61,73):Brush(235,238,242),BorderBrush=dark?Brush(91,103,120):Brush(173,184,198),BorderThickness=new Thickness(1),Padding=new Thickness(14),Margin=new Thickness(0,6,0,12)};
        p.Resources["HtmlCode"]=true;
        if(!String.IsNullOrEmpty(language))DecorateCode(p,language,dark);
        if(RichCopy){RichCopyLineBreaks(p);p.FontFamily=new FontFamily("Consolas");}
        return p;
    }
    const int MaxParseDepth=64;
    [ThreadStatic] static int parseCoreDepth;
    [ThreadStatic] static int parseLineOffset;
    [ThreadStatic] static int htmlListDepth;
    [ThreadStatic] static bool skipFrontMatter;
    static FlowDocument ParseAtLineOffset(string text,int lineOffset,double size,string family,Brush foreground,bool dark,string file,string imageLabel){
        int previous=parseLineOffset;parseLineOffset=lineOffset;
        try{return Parse(text,size,family,foreground,dark,file,imageLabel);}finally{parseLineOffset=previous;}
    }
    [ThreadStatic] static IReadOnlyDictionary<string,string> richCopyDocumentLinks;
    internal static FlowDocument ParseSelectionForRichCopy(ICSharpCode.AvalonEdit.Document.TextDocument sourceDocument,int start,int length,bool extendPrefix,double size,string family,Brush foreground,bool dark,string file,string imageLabel=null){
        List<MarkdownPlainText.SelectionSegment> segments=MarkdownPlainText.ClassifySelection(sourceDocument,start,length,extendPrefix);
        return ParseSegmentsForRichCopy(segments,size,family,foreground,dark,file,imageLabel,MarkdownLivePreview.CopyReferenceDestinations(sourceDocument,segments));
    }
    internal static FlowDocument ParseSegmentsForRichCopy(List<MarkdownPlainText.SelectionSegment> segments,double size,string family,Brush foreground,bool dark,string file,string imageLabel=null,IReadOnlyDictionary<string,string> documentLinks=null){
        var doc=new FlowDocument {FontFamily=new FontFamily(family),FontSize=size,Foreground=foreground,PagePadding=new Thickness(18,24,0,24),ColumnWidth=100000};
        if(segments==null||segments.Count==0)return doc;
        bool previousRichCopy=RichCopy;
        bool previousSkipFrontMatter=skipFrontMatter;
        ReferenceContext previousContext=referenceContext;
        var previousDocumentLinks=richCopyDocumentLinks;
        RichCopy=true;
        skipFrontMatter=true;
        richCopyDocumentLinks=documentLinks;
        try{
            referenceContext=new ReferenceContext {Family=family};
            MarkdownPlainText.ScanSegmentReferences(segments,referenceContext);
            if(richCopyDocumentLinks==null)richCopyDocumentLinks=RichCopySourceReferences(segments);
            ReferenceTable sourceReferences=referenceContext.WithDocumentLinks(richCopyDocumentLinks);
            int lineOffset=0;
            for(int i=0;i<segments.Count;i++){
                MarkdownPlainText.SelectionSegment seg=segments[i];
                string text=RichCopySourceLinks(seg,sourceReferences);
                int segmentOffset=MarkdownPlainText.SegmentLineOffset(seg,lineOffset);lineOffset=segmentOffset+MarkdownPlainText.SegmentLineCount(seg);
                if(seg.Kind==MarkdownPlainText.SelectionSegmentKind.Markdown){
                    FlowDocument part=ParseAtLineOffset(text,segmentOffset,size,family,foreground,dark,file,imageLabel);
                    MoveBlocks(part,doc.Blocks);
                }else if(seg.Kind==MarkdownPlainText.SelectionSegmentKind.InlineMarkdown){
                    Paragraph p=Para(text,size,dark,file,imageLabel??"[이미지: ",!seg.PreserveLineEnd);
                    RichCopyLineBreaks(p);
                    doc.Blocks.Add(p);
                }else{
                    string language=seg.Kind==MarkdownPlainText.SelectionSegmentKind.CodeBlock?seg.Language:null;
                    doc.Blocks.Add(CodeParagraph(seg.Text,size,dark,language));
                }
            }
            RichCopyFonts(doc);
        }finally{
            referenceContext=previousContext;
            RichCopy=previousRichCopy;
            skipFrontMatter=previousSkipFrontMatter;
            richCopyDocumentLinks=previousDocumentLinks;
        }
        return doc;
    }
    static IReadOnlyDictionary<string,string> RichCopySourceReferences(List<MarkdownPlainText.SelectionSegment> segments){
        foreach(var seg in segments){
            if(seg.SourceSlices==null)continue;
            foreach(var slice in seg.SourceSlices){
                if(slice.Document==null||slice.Line.IndexOf('[')<0)continue;
                var probe=new List<MarkdownPlainText.SelectionSegment>();
                probe.Add(new MarkdownPlainText.SelectionSegment {Kind=MarkdownPlainText.SelectionSegmentKind.InlineMarkdown,Text=slice.Line});
                return MarkdownLivePreview.CopyReferenceDestinations(slice.Document,probe);
            }
        }
        return null;
    }
    struct RichCopyLinkEdit {internal int Start,Length;internal string Text;}
    static string RichCopySourceLinks(MarkdownPlainText.SelectionSegment seg,ReferenceTable references){
        if(seg.SourceSlices==null||seg.SourceSlices.Count==0||seg.Text==null)return seg.Text;
        var edits=new List<RichCopyLinkEdit>();
        foreach(var slice in seg.SourceSlices){
            int end=slice.Start+slice.Length;
            if(slice.Start==0&&end==slice.Line.Length)continue;
            foreach(var token in MarkdownLivePreview.InlineTokens(slice.Line,table:slice.Table,references:references)){
                bool angle=token.Kind==MarkdownLivePreview.InlineTokenKind.Autolink;
                if(!angle&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Link&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Reference)continue;
                if(slice.Start<=token.Start&&end>=token.End)continue;
                int a=Math.Max(slice.Start,token.BodyStart),b=Math.Min(end,token.BodyEnd);
                if(a>=b)continue;
                int from=Math.Max(slice.Start,token.Start),to=Math.Min(end,token.End);
                string body=slice.Line.Substring(a,b-a),replacement;
                if(angle){
                    string target=slice.Line.Substring(token.BodyStart,token.BodyEnd-token.BodyStart);
                    if(target.IndexOf(':')<0)target="mailto:"+target;
                    replacement="["+body+"](<"+target+">)";
                }else if(token.Kind==MarkdownLivePreview.InlineTokenKind.Reference&&token.Destination!=null)
                    replacement="["+body+"]("+token.Destination+")";
                else replacement="["+body+slice.Line.Substring(token.BodyEnd,token.End-token.BodyEnd);
                int mappedFrom=slice.OffsetMap==null?from-slice.Start:slice.OffsetMap[from-slice.Start];
                int mappedTo=slice.OffsetMap==null?to-slice.Start:slice.OffsetMap[to-slice.Start];
                edits.Add(new RichCopyLinkEdit {Start=slice.SegmentStart+mappedFrom,Length=mappedTo-mappedFrom,Text=replacement});
            }
        }
        if(edits.Count==0)return seg.Text;
        edits.Sort(delegate(RichCopyLinkEdit a,RichCopyLinkEdit b){return b.Start.CompareTo(a.Start);});
        string result=seg.Text;
        foreach(var edit in edits)result=result.Remove(edit.Start,edit.Length).Insert(edit.Start,edit.Text);
        return result;
    }
    [ThreadStatic] static Action printParseCheckpoint;
    [ThreadStatic] static PrintImageBatch printParseImages;
    internal static FlowDocument ParseForPrint(string text,double size,string family,Brush foreground,string file,string imageLabel,Action checkpoint,PrintImageBatch images=null){
        var previous=printParseCheckpoint;var previousImages=printParseImages;printParseCheckpoint=checkpoint;printParseImages=images;
        try{return Parse(text,size,family,foreground,false,file,imageLabel);}
        finally{printParseCheckpoint=previous;printParseImages=previousImages;}
    }
    static void CheckPrintParse(Action checkpoint){
        var references=referenceContext;var documentLinks=richCopyDocumentLinks;var images=printParseImages;int coreDepth=parseCoreDepth,quotes=quoteDepth,lineOffset=parseLineOffset,htmlLists=htmlListDepth;bool rich=RichCopy,skip=skipFrontMatter;var mermaidScope=MermaidOutput.SuspendDocument();
        referenceContext=null;richCopyDocumentLinks=null;parseCoreDepth=0;parseLineOffset=0;quoteDepth=0;htmlListDepth=0;RichCopy=false;skipFrontMatter=false;printParseCheckpoint=null;printParseImages=null;
        try{checkpoint();}
        finally{MermaidOutput.ResumeDocument(mermaidScope);referenceContext=references;richCopyDocumentLinks=documentLinks;parseCoreDepth=coreDepth;parseLineOffset=lineOffset;quoteDepth=quotes;htmlListDepth=htmlLists;RichCopy=rich;skipFrontMatter=skip;printParseCheckpoint=checkpoint;printParseImages=images;}
    }
    static FlowDocument ParseCore(string text,double size,string family,Brush foreground,bool dark,string file,string imageLabel) {
        MermaidOutput.BeginDocument();bool frontMatterRoot=parseCoreDepth++==0;int previousHtmlListDepth=htmlListDepth;if(frontMatterRoot)htmlListDepth=0;try{
        var doc=new FlowDocument {FontFamily=new FontFamily(family),FontSize=size,Foreground=foreground,PagePadding=new Thickness(18,24,0,24),ColumnWidth=100000};
        string[] lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        List<MarkdownLivePreview.TocEntry> tocEntries=null;
        var checkpoint=printParseCheckpoint;
        int frontMatter=frontMatterRoot&&!skipFrontMatter?MarkdownLivePreview.FrontMatterEnd(lines):0;
        int stepped=frontMatter-1;
        var blockState=new MarkdownLivePreview.BlockState();
        var listItems=new Dictionary<Block,ParsedListItem>();
        var listOwners=new Dictionary<Block,MarkdownLivePreview.ListState>();
        for(int i=frontMatter;i<lines.Length;i++) {
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            if(i%500==0)Stage("parse-lines",i);int start=i;string line=lines[i];
            if(stepped+1<i)blockState=MarkdownLivePreview.AdvanceBlocks(lines,stepped+1,i-1,frontMatter,blockState);
            MarkdownLivePreview.LineBlockInfo blockInfo;
            blockState=MarkdownLivePreview.StepOutputBlock(lines,i,frontMatter,blockState,out blockInfo);
            stepped=i;
            int mathLast;string mathSource;
            mathLast=i+blockInfo.After.Math;
            bool displayMath=MarkdownLivePreview.TryOneLineMath(blockInfo,out mathSource);
            if(!displayMath&&blockInfo.Before.Math==0&&mathLast>i){
                var body=new StringBuilder();
                for(int k=i+1;k<mathLast;k++){if(checkpoint!=null)CheckPrintParse(checkpoint);if(k>i+1)body.Append(' ');body.Append(lines[k].Trim());}
                mathSource=body.ToString();displayMath=true;
            }
            if(displayMath){
                double mathAscent,mathDescent;
                FrameworkElement picture=!RichCopy&&MathRender.Check(mathSource)?MathRender.CreatePicture(mathSource,true,size,MathInk(dark),family,out mathAscent,out mathDescent):null;
                Block mathBlock;
                if(picture!=null){picture.HorizontalAlignment=HorizontalAlignment.Center;mathBlock=new BlockUIContainer(picture){Margin=new Thickness(0,8,0,12)};}
                else{
                    var literal=new Paragraph(new Run(String.Join("\n",lines,start,mathLast-start+1))){TextAlignment=TextAlignment.Center,LineHeight=Double.NaN,Margin=new Thickness(0,8,0,12)};
                    if(RichCopy)RichCopyLineBreaks(literal);
                    mathBlock=literal;
                }
                Add(doc,mathBlock,lines,start,mathLast,"math");if(blockInfo.After.List!=null)listOwners[mathBlock]=blockInfo.After.List;i=mathLast;continue;
            }
            MarkdownLivePreview.OutputCodeRange code;
            MarkdownLivePreview.BlockState afterCode;
            if(MarkdownLivePreview.TryOutputCodeRange(lines,i,frontMatter,blockInfo,out code,out afterCode,checkpoint==null?null:(Action)delegate{CheckPrintParse(checkpoint);})){
                blockState=afterCode;stepped=i=code.Last;
                string body=code.Body(lines);
                if(!code.Start.Fence){Add(doc,HtmlCodeParagraph(body,size,dark),lines,start,i,code.Start.Single?"html:pre":"htmlpre");continue;}
                string language=code.Info??"";
                if(!RichCopy&&MermaidOutput.IsMermaidInfo(language)){FrameworkElement picture=MermaidOutput.CreatePicture(body,family,size,dark);if(picture!=null){picture.HorizontalAlignment=HorizontalAlignment.Center;var diagram=new BlockUIContainer(picture){Margin=new Thickness(0,8,0,12)};Add(doc,diagram,lines,start,i,"mermaid");if(blockInfo.After.List!=null)listOwners[diagram]=blockInfo.After.List;continue;}}
                var codeBlock=CodeParagraph(body,size,dark,language);Add(doc,codeBlock,lines,start,i,"code:"+language);if(blockInfo.After.List!=null)listOwners[codeBlock]=blockInfo.After.List;continue;
            }
            InlineHtml.Tag liTag=null;string liInlineBody=null;bool liClosedOnLine=false,isHtmlLi=false;
            var liItems=htmlListDepth>0?MarkdownPlainText.HtmlLiItems(line):null;
            if(liItems!=null){
                for(int k=0;k<liItems.Count-1;k++){
                    int itemValue;bool hasItemValue=MarkdownLivePreview.TryHtmlLiValue(line,liItems[k].Tag,out itemValue);
                    var itemPara=Para(liItems[k].Body??"",size,dark,file,imageLabel);
                    InsertFirst(itemPara,new Run("•  "){Tag="marker"});
                    itemPara.Resources["HtmlLi"]=true;
                    if(hasItemValue)itemPara.Resources["HtmlLiValue"]=itemValue;
                    itemPara.Margin=new Thickness(18,2,0,4);
                    Add(doc,itemPara,lines,start,i,"html:li");
                }
                var lastItem=liItems[liItems.Count-1];
                liTag=lastItem.Tag;liInlineBody=lastItem.Body;liClosedOnLine=lastItem.Closed;isHtmlLi=true;
                if(liClosedOnLine&&liInlineBody==null)liInlineBody="";
            }else if(htmlListDepth>0)isHtmlLi=TryHtmlLiStart(line,out liTag,out liInlineBody,out liClosedOnLine);
            if(isHtmlLi){
                int liValue;bool hasLiValue=MarkdownLivePreview.TryHtmlLiValue(line,liTag,out liValue);
                if(liClosedOnLine){
                    var liPara=Para(liInlineBody,size,dark,file,imageLabel);
                    InsertFirst(liPara,new Run("•  "){Tag="marker"});
                    liPara.Resources["HtmlLi"]=true;
                    if(hasLiValue)liPara.Resources["HtmlLiValue"]=liValue;
                    liPara.Margin=new Thickness(18,2,0,4);
                    Add(doc,liPara,lines,start,i,"html:li");continue;
                }
                bool inHtmlList=htmlListDepth>0||blockInfo.After.HtmlDepth>0;
                int liClose;bool liFoundEnd,liTrailingClose;
                int liEnd=HtmlLiBodyEnd(lines,i,frontMatter,inHtmlList,ref blockState,ref stepped,checkpoint,out liClose,out liFoundEnd,out liTrailingClose);
                if(liInlineBody!=null){
                    var firstPara=Para(liInlineBody,size,dark,file,imageLabel);
                    InsertFirst(firstPara,new Run("•  "){Tag="marker"});
                    firstPara.Resources["HtmlLi"]=true;
                    if(hasLiValue)firstPara.Resources["HtmlLiValue"]=liValue;
                    firstPara.Margin=new Thickness(18,2,0,4);
                    Add(doc,firstPara,lines,start,liFoundEnd?liClose:i,"html:li");
                    if(liFoundEnd&&liEnd>i+1){
                        string liRest=JoinLiBody(lines,i+1,liEnd,liTrailingClose);
                        FlowDocument liChild=parseCoreDepth>=MaxParseDepth?null:ParseAtLineOffset(liRest,parseLineOffset+start+1,size,family,foreground,dark,file,imageLabel);
                        if(liChild!=null)MoveBlocks(liChild,doc.Blocks);
                        else if(liRest.Length>0)Add(doc,Para(liRest,size,dark,file,imageLabel),lines,start+1,liClose,"html:li");
                    }
                    if(liFoundEnd)i=liClose;
                    continue;
                }
                if(!liFoundEnd){
                    var markerOnly=new Paragraph(new Run("•  "){Tag="marker"}){Margin=new Thickness(18,2,0,4)};
                    markerOnly.Resources["HtmlLi"]=true;
                    if(hasLiValue)markerOnly.Resources["HtmlLiValue"]=liValue;
                    Add(doc,markerOnly,lines,start,i,"html:li");
                    continue;
                }
                string liInner=JoinLiBody(lines,i+1,liEnd,liTrailingClose);
                FlowDocument liBlockChild=parseCoreDepth>=MaxParseDepth?null:ParseAtLineOffset(liInner,parseLineOffset+start+1,size,family,foreground,dark,file,imageLabel);
                Paragraph firstBlockPara=liBlockChild!=null?liBlockChild.Blocks.FirstBlock as Paragraph:null;
                bool canAttach=firstBlockPara!=null&&!firstBlockPara.Resources.Contains("HtmlLi")&&!firstBlockPara.Resources.Contains("HtmlCode");
                if(canAttach){
                    InsertFirst(firstBlockPara,new Run("•  "){Tag="marker"});
                    firstBlockPara.Resources["HtmlLi"]=true;
                    if(hasLiValue)firstBlockPara.Resources["HtmlLiValue"]=liValue;
                    firstBlockPara.Margin=new Thickness(18,2,0,4);
                    MoveBlocks(liBlockChild,doc.Blocks);
                }else{
                    var markerPara=liBlockChild==null&&liInner.Length>0?Para(liInner,size,dark,file,imageLabel):new Paragraph();
                    InsertFirst(markerPara,new Run("•  "){Tag="marker"});
                    markerPara.Resources["HtmlLi"]=true;
                    if(hasLiValue)markerPara.Resources["HtmlLiValue"]=liValue;
                    markerPara.Margin=new Thickness(18,2,0,4);
                    Add(doc,markerPara,lines,start,liClose,"html:li");
                    if(liBlockChild!=null)MoveBlocks(liBlockChild,doc.Blocks);
                }
                i=liClose;continue;
            }
            InlineHtml.Tag htmlSummary=null;
            InlineHtml.Tag htmlTag=HtmlTagLine(line);
            if(htmlTag==null)InlineHtml.DetailsSummaryLine(line,out htmlTag,out htmlSummary);
            if(htmlTag!=null){
                if(htmlTag.Name=="hr"&&!htmlTag.Closing){if(RichCopy){Add(doc,RichCopyRule(dark),lines,start,i,"htmlhr");continue;}Add(doc,new BlockUIContainer(new System.Windows.Controls.Border {Height=1,Background=dark?Brush(110,118,130):Brush(220,222,226),Margin=new Thickness(0,10,0,10)}),lines,start,i,"htmlhr");continue;}
                if(htmlTag.Closing)continue;
                int htmlClose;int htmlEnd;
                int htmlAlign=HtmlAlignValue(htmlTag,line);
                string htmlTagName=htmlTag.Name;
                int htmlHeadingLevel=htmlTagName.Length==2&&htmlTagName[0]=='h'&&htmlTagName[1]>='1'&&htmlTagName[1]<='6'?htmlTagName[1]-'0':0;
                if(blockInfo.After.HtmlDepth<=blockInfo.Before.HtmlDepth){
                    if(htmlAlign==0&&htmlHeadingLevel==0)continue;
                    htmlEnd=HtmlAlignedTagEnd(lines,i,htmlTag.Name,frontMatter,ref blockState,ref stepped,checkpoint,out htmlClose);
                    if(htmlEnd<0)continue;
                }else{
                    htmlEnd=HtmlBodyEnd(lines,i,htmlTag.Name,frontMatter,ref blockState,ref stepped,checkpoint,out htmlClose);
                }
                string htmlInner=String.Join("\n",lines,i+1,htmlEnd-i-1);
                if(htmlTag.Name=="blockquote"){
                    if(quoteDepth<MarkdownLivePreview.MaxQuoteMarkers){var quoteBlock=QuoteSection(htmlInner,size,family,foreground,dark,file,imageLabel,true,true);quoteBlock.Resources["HtmlListContainer"]=true;Add(doc,quoteBlock,lines,start,htmlClose,"htmlquote");}
                    else Add(doc,Para(htmlInner,size,dark,file,imageLabel),lines,start,htmlClose,"htmlquote");
                    i=htmlClose;continue;
                }
                if(parseCoreDepth>=MaxParseDepth){
                    Add(doc,Para(htmlInner,size,dark,file,imageLabel),lines,start,htmlClose,"html");
                    i=htmlClose;continue;
                }
                bool entersHtmlList=htmlTag.Name=="ol"||htmlTag.Name=="ul";
                if(entersHtmlList)htmlListDepth++;
                FlowDocument htmlChild;
                try{htmlChild=ParseAtLineOffset(htmlInner,parseLineOffset+start+1,size,family,foreground,dark,file,imageLabel);}
                finally{if(entersHtmlList)htmlListDepth--;}
                if(htmlTag.Name=="ol")NumberHtmlItems(htmlChild,line,htmlTag);
                else if(htmlTag.Name=="ul")MarkHtmlListItemsOwned(htmlChild);
                if(htmlHeadingLevel>0)foreach(Block headingBlock in htmlChild.Blocks){var headingPara=headingBlock as Paragraph;if(headingPara!=null)StyleHeading(headingPara,size,htmlHeadingLevel);}
                if(htmlAlign!=0||htmlTag.Name=="details"||htmlHeadingLevel>0){
                    var group=new Section();
                    group.Resources["HtmlListContainer"]=true;
                    if(htmlSummary!=null){
                        var summaryPara=Para(line.Substring(htmlSummary.End,htmlSummary.CloseStart-htmlSummary.End),size,dark,file,imageLabel);
                        summaryPara.FontWeight=FontWeights.Bold;
                        InsertFirst(summaryPara,new Run("▸  "){Tag="marker",Foreground=MutedInk(dark)});
                        summaryPara.Margin=new Thickness(0,6,0,4);
                        group.Blocks.Add(summaryPara);
                    }
                    MoveBlocks(htmlChild,group.Blocks);
                    if(htmlAlign!=0){
                        ApplyHtmlAlignment(group,htmlAlign==2?TextAlignment.Right:TextAlignment.Center);
                        group.Resources["HtmlAligned"]=true;
                    }
                    Add(doc,group,lines,start,htmlClose,htmlAlign!=0?"htmlalign":htmlHeadingLevel>0?"htmlheading":"htmldetails");
                }else MoveBlocks(htmlChild,doc.Blocks);
                i=htmlClose;continue;
            }
            InlineHtml.Tag htmlOpen;
            if(!MarkdownPlainText.SingleLineHtmlBlockForOutput(line,out htmlOpen))htmlOpen=null;
            if(htmlOpen!=null){
                string htmlBody=line.Substring(htmlOpen.End,htmlOpen.CloseStart-htmlOpen.End);
                string htmlName=htmlOpen.Name;
                Paragraph htmlParagraph=null;
                MarkdownLivePreview.HeadingRange htmlHeading;
                if(MarkdownLivePreview.TryHtmlHeading(htmlOpen,out htmlHeading)){
                    int htmlLevel=htmlHeading.Level;
                    htmlParagraph=Para(htmlHeading.Body(line),size,dark,file,imageLabel);
                    StyleHeading(htmlParagraph,size,htmlLevel);
                    int headingAlign=HtmlAlignValue(htmlOpen,line);
                    if(headingAlign!=0){ApplyHtmlAlignment(htmlParagraph,headingAlign==2?TextAlignment.Right:TextAlignment.Center);htmlParagraph.Resources["HtmlAligned"]=true;}
                }else if(htmlName=="dt"){
                    htmlParagraph=Para(htmlBody,size,dark,file,imageLabel);
                    htmlParagraph.FontWeight=FontWeights.Bold;
                }else if(htmlName=="dd"){
                    htmlParagraph=Para(htmlBody,size,dark,file,imageLabel);
                    htmlParagraph.Margin=new Thickness(24,0,0,4);
                }else if(htmlName=="summary"){
                    htmlParagraph=Para(htmlBody,size,dark,file,imageLabel);
                    htmlParagraph.FontWeight=FontWeights.Bold;
                    InsertFirst(htmlParagraph,new Run("▸  "){Tag="marker",Foreground=MutedInk(dark)});
                    htmlParagraph.Margin=new Thickness(0,6,0,4);
                }else if(htmlName=="figcaption"){
                    htmlParagraph=Para(htmlBody,size,dark,file,imageLabel);
                    htmlParagraph.FontSize=size*.9;
                    htmlParagraph.Foreground=MutedInk(dark);
                    htmlParagraph.TextAlignment=TextAlignment.Center;
                    htmlParagraph.Margin=new Thickness(0,2,0,8);
                }else{
                    htmlParagraph=Para(htmlBody,size,dark,file,imageLabel);
                    int htmlAlign=HtmlAlignValue(htmlOpen,line);
                    if(htmlAlign==1){htmlParagraph.TextAlignment=TextAlignment.Center;htmlParagraph.Resources["HtmlAligned"]=true;}
                    else if(htmlAlign==2){htmlParagraph.TextAlignment=TextAlignment.Right;htmlParagraph.Resources["HtmlAligned"]=true;}
                }
                Add(doc,htmlParagraph,lines,start,i,"html:"+htmlName);continue;
            }
            if(quoteDepth==0&&blockInfo.InHtmlTable&&blockInfo.Before.HtmlTable==0){
                int htmlTableClose=i+blockInfo.After.HtmlTable;
                string htmlTableSource=HtmlTableModel.JoinSource(lines,i,htmlTableClose);
                HtmlTableModel htmlTable=htmlTableSource!=null?HtmlTableModel.Parse(htmlTableSource):null;
                if(htmlTable!=null){
                    AddHtmlTable(doc,htmlTable,lines,start,htmlTableClose,size,dark);
                    var owner=MarkdownLivePreview.OutputTableOwner(blockInfo);
                    Block table=doc.Blocks.LastBlock;
                    listOwners[table]=owner;
                    if(htmlTable.Caption!=null&&htmlTable.Caption.Length>0)listOwners[table.PreviousBlock]=owner;
                    i=htmlTableClose;continue;
                }
            }
            if(MarkdownPlainText.BlankLine(line)){var blank=Para("",size,dark,file,imageLabel);int indent=line.Replace("\t","    ").Length;if(indent>0)blank.Margin=new Thickness(indent*size*.5,0,0,0);Add(doc,blank,lines,start,i,indent>0?"unlisted-indent:"+indent:"blank");if(blockInfo.After.List!=null)listOwners[blank]=blockInfo.After.List;continue;}
            if(quoteDepth==0&&MarkdownLivePreview.IsTocAt(blockInfo)){
                if(tocEntries==null)tocEntries=MainWindow.ScanTocEntries(text);
                for(int t=0;t<tocEntries.Count;t++){
                    MarkdownLivePreview.TocEntry entry=tocEntries[t];
                    int tocLevel=Math.Max(1,Math.Min(6,entry.Level));
                    var tocParagraph=new Paragraph(new Run(entry.Title??"")){FontSize=size*.95,Margin=new Thickness((tocLevel-1)*18,0,0,2)};
                    Add(doc,tocParagraph,lines,start,i,"toc");
                }
                continue;
            }
            string definitionId,definitionBody;bool note;if(ReferenceTable.CanDefine(blockInfo,quoteDepth)&&TryDefinition(line,out definitionId,out definitionBody,out note)&&referenceContext!=null&&(note?referenceContext.OwnedNoteNumber(definitionId,parseLineOffset+start,quoteDepth)>0:referenceContext.OwnsLink(definitionId,parseLineOffset+start,quoteDepth))){if(note){ReferenceTable.FootnoteBodyRange range;if(ReferenceTable.TryFootnoteBodyRange(lines,i,blockInfo,out range)){var body=new StringBuilder(definitionBody);while(i+1<range.EndLineExclusive){string continuation=lines[++i];body.Append('\n').Append(continuation,ReferenceTable.FootnoteContinuationStart(continuation),continuation.Length-ReferenceTable.FootnoteContinuationStart(continuation));}definitionBody=body.ToString();}string noteId=definitionId;var paragraph=Para(definitionBody,size,dark,file,imageLabel);paragraph.FontSize=size*.9;paragraph.Foreground=MutedInk(dark);int noteNumber=referenceContext==null?0:referenceContext.OwnedNoteNumber(noteId,parseLineOffset+start,quoteDepth);Inline marker;if(noteNumber>0){var markerRun=new Run(noteNumber+"."){Tag="marker",FontSize=size*.75,BaselineAlignment=BaselineAlignment.Superscript,Foreground=AccentInk(dark)};var link=new Hyperlink {Foreground=AccentInk(dark),ToolTip="[^"+noteId+"]"};link.Inlines.Add(markerRun);link.Resources["FootnoteRef"]=noteId;marker=link;}else marker=new Run("[^"+noteId+"]:"){Tag="marker"};if(paragraph.Inlines.FirstInline==null)paragraph.Inlines.Add(marker);else paragraph.Inlines.InsertBefore(paragraph.Inlines.FirstInline,marker);paragraph.Inlines.InsertAfter(marker,new Run(" "){Tag="marker"});Add(doc,paragraph,lines,start,i,"footnote:"+noteId);}else{var label=new TextBlock {Text=line,FontSize=size*.9,Foreground=MutedInk(dark),TextWrapping=TextWrapping.NoWrap};var paragraph=new Paragraph {Margin=new Thickness(0),LineHeight=Double.NaN};if(RichCopy)paragraph.Inlines.Add(new Run(line){FontSize=size*.9,Foreground=MutedInk(dark)});else paragraph.Inlines.Add(new InlineUIContainer(label));Add(doc,paragraph,lines,start,i,"reference");}continue;}
            MarkdownLivePreview.TableShape shape;
            if(i+1<lines.Length&&blockInfo.After.TableHeader&&MarkdownLivePreview.TryTableShape(line,lines[i+1],out shape)) {
                var table=new Table {CellSpacing=0,Margin=new Thickness(0,6,0,12)};var group=new TableRowGroup();table.RowGroups.Add(group);
                string[] headers=Cells(line);for(int c=0;c<headers.Length;c++)table.Columns.Add(new TableColumn());
                AddRow(group,headers,true,size,dark,file,imageLabel,MarkdownPlainText.HasOpenTrailingCell(line)?headers.Length-1:-1);AlignRow(group.Rows[group.Rows.Count-1],shape.Alignments);
                MarkdownLivePreview.LineBlockInfo rowBlock;
                blockState=MarkdownLivePreview.StepOutputBlock(lines,++i,frontMatter,blockState,out rowBlock);stepped=i;
                while(i+1<lines.Length&&!MarkdownPlainText.BlankLine(lines[i+1])){
                    if(checkpoint!=null)CheckPrintParse(checkpoint);
                    var nextState=MarkdownLivePreview.StepOutputBlock(lines,i+1,frontMatter,blockState,out rowBlock);
                    if(!MarkdownLivePreview.IsTableRowStateAt(rowBlock))break;
                    i++;stepped=i;blockState=nextState;
                    string[] rawCells=Cells(lines[i]);
                    AddRow(group,FitCells(rawCells,headers.Length),false,size,dark,file,imageLabel,MarkdownPlainText.HasOpenTrailingCell(lines[i])?rawCells.Length-1:-1);AlignRow(group.Rows[group.Rows.Count-1],shape.Alignments);
                }
                Add(doc,table,lines,start,i,"table");listOwners[table]=MarkdownLivePreview.OutputTableOwner(blockInfo);continue;
            }
            MarkdownLivePreview.HeadingRange heading;
            MarkdownLivePreview.LineBlockInfo underline;
            bool hasHeading=MarkdownLivePreview.TryOutputHeading(lines,i,frontMatter,blockInfo,out heading,out underline);
            MarkdownLivePreview.ListPrefix prefix;
            bool isItem=MarkdownLivePreview.TryOutputListItem(line,blockInfo,out prefix);
            if(hasHeading&&!isItem){
                var p=Para(heading.Body(line),size,dark,file,imageLabel);p.FontSize=size*HeadingScale(heading.Level);p.FontWeight=FontWeights.Bold;p.LineHeight=Double.NaN;
                var headingOwner=MarkdownLivePreview.OutputHeadingOwner(blockInfo,underline);
                if(headingOwner!=null){
                    listOwners[p]=headingOwner;
                    int lead=underline.StateKnown?heading.BodyStart:heading.OpenStart;
                    if(lead>0)InsertFirst(p,new Run(line.Substring(0,lead)));
                }else p.Margin=new Thickness(0,heading.Level==1?8:18,0,10);
                if(underline.StateKnown){blockState=underline.After;stepped=++i;}
                Add(doc,p,lines,start,i,"h:"+heading.Level);continue;
            }
            if(MarkdownLivePreview.IsOutputThematicBreak(line,blockInfo)){if(RichCopy){Add(doc,RichCopyRule(dark),lines,start,i,"rule");continue;}Add(doc,new BlockUIContainer(new System.Windows.Controls.Border {Height=1,Background=dark?Brush(110,118,130):Brush(220,222,226),Margin=new Thickness(0,10,0,10)}),lines,start,i,"rule");continue;}
            var quote=MarkdownLivePreview.QuoteMarkers(line,quoteDepth);
            if(quote.Depth>0){
                var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(blockInfo);
                string body=MarkdownLivePreview.CollectQuoteRun(lines,frontMatter,quoteDepth,itemOwner,line.Substring(quote.FirstBodyStart),false,ref i,ref blockState,
                    checkpoint==null?null:(Action)delegate{CheckPrintParse(checkpoint);});
                stepped=i;
                var section=QuoteSection(body,size,family,foreground,dark,file,imageLabel);
                if(itemOwner!=null)listOwners[section]=itemOwner;
                Add(doc,section,lines,start,i,"quote");continue;
            }
            if(isItem){
                string body=line.Substring(prefix.Body),rawPrefix=line.Substring(0,prefix.Body);
                bool checkedBox=prefix.Checked;
                Block itemBlock;
                if(hasHeading){
                    var p=Para(heading.Body(line),size,dark,file,imageLabel);
                    p.FontSize=size*HeadingScale(heading.Level);p.FontWeight=FontWeights.Bold;p.LineHeight=Double.NaN;
                    p.Margin=new Thickness(0,heading.Level==1?8:18,0,10);
                    if(prefix.Task)InsertFirst(p,TaskBox(p,checkedBox));
                    itemBlock=p;
                }else{
                    var itemQuote=MarkdownLivePreview.QuoteMarkers(body,quoteDepth);
                    if(itemQuote.Depth>0){
                        var section=QuoteSection(body.Substring(itemQuote.FirstBodyStart),size,family,foreground,dark,file,imageLabel);
                        var first=section.Blocks.FirstBlock as Paragraph;
                        if(prefix.Task&&first!=null)InsertFirst(first,TaskBox(first,checkedBox,QuoteTaskBoxWidth));
                        itemBlock=section;
                    }else{
                        var p=Para(body,size,dark,file,imageLabel);
                        Inline marker=prefix.Task?TaskBox(p,checkedBox):new Run(prefix.Ordered?rawPrefix:"•  "){Tag="marker"};
                        InsertFirst(p,marker);p.Margin=new Thickness(12+Math.Min(100,prefix.Start*5),2,0,4);
                        itemBlock=p;
                    }
                }
                listItems.Add(itemBlock,new ParsedListItem {Prefix=prefix,Item=blockInfo.After.List});
                Add(doc,itemBlock,lines,start,i,(itemBlock is Section?"listquote:":"list:")+rawPrefix);continue;
            }
            var continuationPara=Para(line,size,dark,file,imageLabel);
            if(blockInfo.After.List!=null)listOwners[continuationPara]=blockInfo.After.List;
            Add(doc,continuationPara,lines,start,i,"");
        }Stage("nest-start",lines.Length);NestLists(doc,listItems,listOwners,new ParseContext {Size=size,Family=family,Foreground=foreground,Dark=dark,File=file,ImageLabel=imageLabel});Stage("parse-complete",lines.Length);return doc;
        }finally{htmlListDepth=previousHtmlListDepth;parseCoreDepth--;MermaidOutput.EndDocument();}
    }
    internal static void SetListIndent(System.Windows.Documents.List list){
        double ideal,error=0;
        var item=list.Parent as ListItem;
        if(item==null)ideal=ListSlot(list);
        else{
            var parent=item.Parent as System.Windows.Documents.List;
            ideal=18+ListSlot(list)-(parent==null?18:ListSlot(parent));
            error=ListError(parent);
        }
        double left=Math.Max(0,ideal-error);
        var margin=new Thickness(left,list.Margin.Top,list.Margin.Right,list.Margin.Bottom);
        if(list.Margin!=margin)list.Margin=margin;
    }
    static double ListSlot(System.Windows.Documents.List list){return list.MarkerStyle==TextMarkerStyle.Decimal?MarkdownLivePreview.NumberSlot(list.FontFamily,list.FontSize):18;}
    // FlowDocument list margins cannot go negative when a child marker needs less space than its parent's marker.
    static double ListError(System.Windows.Documents.List list){
        if(list==null)return 0;
        var chain=new List<System.Windows.Documents.List>();
        for(var current=list;current!=null;){
            chain.Add(current);
            var item=current.Parent as ListItem;
            current=item==null?null:item.Parent as System.Windows.Documents.List;
        }
        double error=0;
        for(int i=chain.Count-1;i>=0;i--){
            var current=chain[i];var item=current.Parent as ListItem;
            var parent=item==null?null:item.Parent as System.Windows.Documents.List;
            double ideal=parent==null?ListSlot(current):18+ListSlot(current)-ListSlot(parent);
            error=Math.Max(0,error+current.Margin.Left-ideal);
        }
        return error;
    }
    sealed class ListLevel {internal MarkdownLivePreview.ListState Item;internal System.Windows.Documents.List List;internal ListItem Last;}
    struct ParsedListItem {internal MarkdownLivePreview.ListPrefix Prefix;internal MarkdownLivePreview.ListState Item;}
    sealed class ParseContext {internal double Size;internal string Family;internal Brush Foreground;internal bool Dark;internal string File;internal string ImageLabel;}
    static void NestLists(FlowDocument document,Dictionary<Block,ParsedListItem> listItems,Dictionary<Block,MarkdownLivePreview.ListState> owners,ParseContext context){
        if(listItems.Count==0)return;
        var blocks=new List<Block>();foreach(Block block in document.Blocks)blocks.Add(block);
        var levels=new List<ListLevel>();var originals=new Dictionary<System.Windows.Documents.List,List<string>>();
        var pending=new List<Block>();
        var checkpoint=printParseCheckpoint;
        foreach(Block block in blocks){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            var meta=block.Tag as BlockMeta;
            ParsedListItem parsed;
            if(!listItems.TryGetValue(block,out parsed)){
                MarkdownLivePreview.ListState owner;
                owners.TryGetValue(block,out owner);
                int keep=levels.Count-1;
                while(keep>=0&&levels[keep].Item!=owner)keep--;
                if(keep<0){pending.Clear();levels.Clear();continue;}
                if(meta.Kind=="blank"||meta.Kind.StartsWith("unlisted-indent:",StringComparison.Ordinal)){
                    if(keep+1<levels.Count)levels.RemoveRange(keep+1,levels.Count-keep-1);
                    pending.Add(block);continue;
                }
                var original=originals[levels[0].List];
                bool canJoin=pending.Count==0&&keep==levels.Count-1;
                AttachListBlanks(document,pending,levels[levels.Count-1].Last,original);
                if(keep+1<levels.Count)levels.RemoveRange(keep+1,levels.Count-keep-1);
                document.Blocks.Remove(block);
                var target=levels[keep].Last;
                var quote=meta.Kind=="quote"?block as Section:null;
                if(quote!=null)AppendListQuote(target,quote,meta,canJoin,context);
                else{
                    if(meta.Kind=="")block.Margin=new Thickness(0,2,0,4);
                    target.Blocks.Add(block);
                }
                original.Add(meta.Original);
                continue;
            }
            if(levels.Count>0)AttachListBlanks(document,pending,levels[levels.Count-1].Last,originals[levels[0].List]);
            var prefix=parsed.Prefix;var item=parsed.Item;
            while(levels.Count>0&&levels[levels.Count-1].Item!=item.Parent&&
                !MarkdownLivePreview.OutputListSiblings(levels[levels.Count-1].Item,item))levels.RemoveAt(levels.Count-1);
            ListLevel level=levels.Count==0?null:levels[levels.Count-1];
            if(level==null||!MarkdownLivePreview.OutputListSiblings(level.Item,item)){
                var list=new System.Windows.Documents.List {MarkerStyle=prefix.Task?TextMarkerStyle.None:prefix.Ordered?TextMarkerStyle.Decimal:TextMarkerStyle.Disc,Margin=new Thickness(18,2,0,5),Padding=new Thickness(0)};
                MarkHistoryReferences(list);if(prefix.Ordered)list.StartIndex=item.Number;
                if(level==null){document.Blocks.InsertBefore(block,list);originals[list]=new List<string>();}
                else level.Last.Blocks.Add(list);
                SetListIndent(list);level=new ListLevel {List=list};levels.Add(level);
            }
            level.Item=item;
            originals[levels[0].List].Add(meta.Original);document.Blocks.Remove(block);
            var paragraph=block as Paragraph;
            if(!prefix.Task&&paragraph!=null&&paragraph.Inlines.FirstInline!=null&&Object.Equals(paragraph.Inlines.FirstInline.Tag,"marker"))paragraph.Inlines.Remove(paragraph.Inlines.FirstInline);
            block.Margin=new Thickness(0,2,0,4);
            MarkdownWriter.Track(block,paragraph==null?"quote":"",meta.Original.Substring(prefix.Body));
            var listItem=new ListItem();listItem.Blocks.Add(block);if(prefix.Task)listItem.Tag=prefix.Checked?"task:x":"task: ";
            level.List.ListItems.Add(listItem);level.Last=listItem;
        }
        foreach(var original in originals)MarkdownWriter.Track(original.Key,"listblock",String.Join("\n",original.Value));
    }
    static void AttachListBlanks(FlowDocument document,List<Block> pending,ListItem item,List<string> original){
        foreach(Block blank in pending){document.Blocks.Remove(blank);item.Blocks.Add(blank);original.Add(((BlockMeta)blank.Tag).Original);}
        pending.Clear();
    }
    static void AppendListQuote(ListItem target,Section section,BlockMeta meta,bool canJoin,ParseContext context){
        var trimmed=new StringBuilder();bool firstLine=true;
        foreach(string quoteLine in meta.Original.Split('\n')){if(!firstLine)trimmed.Append('\n');firstLine=false;trimmed.Append(quoteLine.TrimStart(' ','\t'));}
        Section joined=canJoin?target.Blocks.LastBlock as Section:null;
        BlockMeta joinedMeta=joined==null?null:joined.Tag as BlockMeta;
        if(joinedMeta==null||joinedMeta.Kind!="quote")joined=null;
        if(joined!=null){
            Section incoming=section;
            var incomingTitle=section.Blocks.FirstBlock as Paragraph;var incomingMeta=incomingTitle==null?null:incomingTitle.Tag as BlockMeta;
            if(incomingMeta!=null&&incomingMeta.Kind.StartsWith("alert:")&&context!=null)incoming=QuoteSection(QuoteBodyOf(trimmed.ToString()),context.Size,context.Family,context.Foreground,context.Dark,context.File,context.ImageLabel,false);
            string taskTag=target.Tag as string;bool task=taskTag!=null&&taskTag.StartsWith("task:");
            while(incoming.Blocks.FirstBlock!=null){Block moved=incoming.Blocks.FirstBlock;incoming.Blocks.Remove(moved);if(task)moved.Margin=new Thickness(moved.Margin.Left+QuoteTaskBoxWidth+QuoteTaskBoxGap,moved.Margin.Top,moved.Margin.Right,moved.Margin.Bottom);joined.Blocks.Add(moved);}
            MarkdownWriter.Track(joined,"quote",joinedMeta.Original+"\n"+trimmed.ToString());
        }else{
            section.Margin=new Thickness(0,2,0,4);
            MarkdownWriter.Track(section,"quote",trimmed.ToString());
            target.Blocks.Add(section);
        }
    }
    static string QuoteBodyOf(string quoteLines){
        var result=new StringBuilder();bool first=true;
        foreach(string line in quoteLines.Split('\n')){
            if(!first)result.Append('\n');first=false;
            var quote=MarkdownLivePreview.QuoteMarkers(line);
            result.Append(quote.Depth>0?line.Substring(quote.FirstBodyStart):line.TrimStart(' ','\t'));
        }
        return result.ToString();
    }
    static void Add(FlowDocument doc,Block block,string[] lines,int from,int to,string kind){MarkHistoryReferences(block);doc.Blocks.Add(block);MarkdownWriter.Track(block,kind,String.Join("\n",lines,from,Math.Min(to,lines.Length-1)-from+1));}
    static readonly DependencyProperty historyGlobalReferencesProperty=DependencyProperty.RegisterAttached("HistoryGlobalReferences",typeof(bool),typeof(Markdown),new PropertyMetadata(false));
    internal static bool HistoryHasGlobalReferences(Block block){return (bool)block.GetValue(historyGlobalReferencesProperty);}
    static void MarkHistoryReferences(FrameworkContentElement element){if(referenceContext!=null&&(referenceContext.Links.Count>0||referenceContext.Notes.Count>0))element.SetValue(historyGlobalReferencesProperty,true);}
    const double QuoteTaskBoxWidth=16;
    const double QuoteTaskBoxGap=6;
    static Inline TaskBox(Paragraph paragraph,bool done){return TaskBox(paragraph,done,0);}
    static Inline TaskBox(Paragraph paragraph,bool done,double width){if(RichCopy)return new Run(done?"☑ ":"☐ "){Tag="marker"};var box=new CheckBox {IsChecked=done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,QuoteTaskBoxGap,0),ToolTip=new ToolTip {Content="체크/해제 | 저장 필요",Padding=new Thickness(6,3,6,3),MinHeight=0,Height=Double.NaN}};if(width>0)box.Width=width;var marker=new InlineUIContainer(box){Tag="marker",BaselineAlignment=BaselineAlignment.Center};box.ToolTipOpening+=delegate{var owner=Window.GetWindow(box) as MainWindow;if(owner!=null)((ToolTip)box.ToolTip).Content=new TextBlock {Text=owner.TaskTooltip(),FontSize=12,LineHeight=Double.NaN,LineStackingStrategy=LineStackingStrategy.MaxHeight,Margin=new Thickness(0)};};return marker;}
    static void InsertFirst(Paragraph paragraph,Inline inline){if(paragraph.Inlines.FirstInline==null)paragraph.Inlines.Add(inline);else paragraph.Inlines.InsertBefore(paragraph.Inlines.FirstInline,inline);}
    static Section QuoteSection(string body,double size,string family,Brush foreground,bool dark,string file,string imageLabel){return QuoteSection(body,size,family,foreground,dark,file,imageLabel,true,false);}
    static Section QuoteSection(string body,double size,string family,Brush foreground,bool dark,string file,string imageLabel,bool alerts,bool keepHtmlList=false){
        int alertEnd=0,alertTitle=0;string alertWord=null;int newline=body.IndexOf('\n');
        string firstLine=newline<0?body:body.Substring(0,newline);
        AlertKind alert=alerts?MarkdownPlainText.AlertMarker(firstLine,0,out alertEnd,out alertTitle,out alertWord):AlertKind.None;
        int previousHtmlListDepth=htmlListDepth;
        if(!keepHtmlList)htmlListDepth=0;
        quoteDepth++;
        FlowDocument child=null;
        try{child=alert==AlertKind.None?Parse(body,size,family,foreground,dark,file,imageLabel):newline<0?null:Parse(body.Substring(newline+1),size,family,foreground,dark,file,imageLabel);}
        finally{quoteDepth--;htmlListDepth=previousHtmlListDepth;}
        var section=new Section {BorderThickness=new Thickness(alert==AlertKind.None?3:4,0,0,0),BorderBrush=alert==AlertKind.None?(dark?Brush(152,162,181):Brush(130,140,160)):AlertBrush(alert,dark),Padding=new Thickness(14,5,8,5),Margin=new Thickness(0,5,0,10),Foreground=dark?Brush(194,200,210):Brush(95,103,116)};
        if(alert!=AlertKind.None)section.Blocks.Add(AlertTitle(alert,alertWord,alertTitle<firstLine.Length?firstLine.Substring(alertTitle).TrimEnd(' ','\t'):null,firstLine,size,dark,file,imageLabel));
        while(child!=null&&child.Blocks.FirstBlock!=null){var block=child.Blocks.FirstBlock;child.Blocks.Remove(block);section.Blocks.Add(block);}return section;}
    static SolidColorBrush AlertBrush(AlertKind kind,bool dark){var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(AlertArt.Hex(kind,dark)));brush.Freeze();return brush;}
    static Paragraph AlertTitle(AlertKind kind,string word,string own,string source,double size,bool dark,string file,string imageLabel){
        var title=own!=null?Para(own,size,dark,file,imageLabel):new Paragraph(new Run(MarkdownPlainText.AlertDefaultTitle(kind,word))){Margin=new Thickness(0),LineHeight=Double.NaN};
        SolidColorBrush color=AlertBrush(kind,dark);
        title.Foreground=color;title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(0,0,0,4);
        var canvas=new Canvas {Width=16,Height=16};
        canvas.Children.Add(new System.Windows.Shapes.Path {Data=AlertIcons.Stroke(kind),Stroke=color,StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round});
        Geometry dots=AlertIcons.Dots(kind);
        if(dots!=null)canvas.Children.Add(new System.Windows.Shapes.Path {Data=dots,Fill=color});
        var box=new Viewbox {Width=Math.Round(size*.85),Height=Math.Round(size*.85),Child=canvas,Margin=new Thickness(0,0,6,0)};
        if(!RichCopy)InsertFirst(title,new InlineUIContainer(box) {Tag="marker",BaselineAlignment=BaselineAlignment.Center});
        MarkdownWriter.Track(title,"alert:"+source,source);
        return title;
    }
    static bool TableDelimiterLine(string line){return MarkdownPlainText.TableDelimiter(line);}
    static string[] Cells(string line){return MarkdownPlainText.Cells(line);}
    static string[] FitCells(string[] cells,int count){if(cells.Length==count)return cells;var fit=new string[count];for(int i=0;i<count;i++)fit[i]=i<cells.Length?cells[i]:"";return fit;}
    static void AlignRow(TableRow row,List<MarkdownLivePreview.TableAlignment> alignment){for(int i=0;i<row.Cells.Count&&i<alignment.Count;i++){var marker=alignment[i];TextAlignment value=marker==MarkdownLivePreview.TableAlignment.Center?TextAlignment.Center:marker==MarkdownLivePreview.TableAlignment.Right?TextAlignment.Right:TextAlignment.Left;row.Cells[i].TextAlignment=value;if(marker!=MarkdownLivePreview.TableAlignment.Default){var paragraph=row.Cells[i].Blocks.FirstBlock as Paragraph;if(paragraph!=null)paragraph.TextAlignment=value;}}}
    static void AddRow(TableRowGroup group,string[] cells,bool header,double size,bool dark,string file,string imageLabel,int openTrailingCell=-1){var row=new TableRow();group.Rows.Add(row);for(int i=0;i<cells.Length;i++){var c=new TableCell(Para(cells[i].Trim(),size,dark,file,imageLabel,i==openTrailingCell)){BorderBrush=dark?Brush(112,124,142):Brush(173,184,198),BorderThickness=new Thickness(.5),Padding=new Thickness(10,6,10,6)};if(header){c.FontWeight=FontWeights.Bold;c.Background=dark?Brush(68,77,92):Brush(225,231,238);}row.Cells.Add(c);}}
    static void AddHtmlTableInlines(InlineCollection dest,HtmlTableRun[] runs,bool dark){
        if(runs==null)return;
        var codeFont=new FontFamily("Consolas, Malgun Gothic");
        Brush codeBg=RichCopy?Brushes.Transparent:(dark?Brush(73,83,99):Brush(225,230,238));
        for(int i=0;i<runs.Length;i++){
            HtmlTableRun r=runs[i];
            if(r.Break){dest.Add(new LineBreak());continue;}
            if(string.IsNullOrEmpty(r.Text))continue;
            var run=new Run(r.Code?r.Text:MarkdownPlainText.EmojiText(r.Text));
            if(r.Bold)run.FontWeight=FontWeights.Bold;
            if(r.Italic)run.FontStyle=FontStyles.Italic;
            if(r.Code){run.FontFamily=codeFont;run.Background=codeBg;}
            if(r.Strike||r.Underline){
                var decorations=new TextDecorationCollection();
                if(r.Strike)decorations.Add(TextDecorations.Strikethrough[0]);
                if(r.Underline)decorations.Add(TextDecorations.Underline[0]);
                run.TextDecorations=decorations;
            }
            dest.Add(run);
        }
    }
    static void AddHtmlTable(FlowDocument doc,HtmlTableModel model,string[] lines,int start,int close,double size,bool dark){
        if(model.Caption!=null&&model.Caption.Length>0){
            var caption=new Paragraph{Margin=new Thickness(0,6,0,2),LineHeight=Double.NaN,TextAlignment=TextAlignment.Center};
            AddHtmlTableInlines(caption.Inlines,model.Caption,dark);
            Add(doc,caption,lines,start,start,"htmltable-caption");
        }
        var table=new Table{CellSpacing=0,Margin=new Thickness(0,6,0,12)};
        var group=new TableRowGroup();table.RowGroups.Add(group);
        for(int c=0;c<model.ColumnCount;c++)table.Columns.Add(new TableColumn());
        var checkpoint=printParseCheckpoint;
        for(int r=0;r<model.Rows.Length;r++){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            HtmlTableRow srcRow=model.Rows[r];var row=new TableRow();group.Rows.Add(row);
            for(int c=0;c<srcRow.Cells.Length;c++){
                HtmlTableCell srcCell=srcRow.Cells[c];
                var p=new Paragraph{Margin=new Thickness(0),LineHeight=Double.NaN};
                AddHtmlTableInlines(p.Inlines,srcCell.Runs,dark);
                TextAlignment align=srcCell.Align==HtmlTableAlign.Center?TextAlignment.Center:srcCell.Align==HtmlTableAlign.Right?TextAlignment.Right:srcCell.Align==HtmlTableAlign.Left?TextAlignment.Left:(srcCell.IsTh?TextAlignment.Center:TextAlignment.Left);
                p.TextAlignment=align;
                var cell=new TableCell(p){BorderBrush=dark?Brush(112,124,142):Brush(173,184,198),BorderThickness=new Thickness(.5),Padding=new Thickness(10,6,10,6),TextAlignment=align};
                if(srcCell.ColSpan>1)cell.ColumnSpan=srcCell.ColSpan;
                if(srcCell.RowSpan>1)cell.RowSpan=srcCell.RowSpan;
                if(srcCell.IsTh)cell.FontWeight=FontWeights.Bold;
                if(srcCell.IsHeader)cell.Background=dark?Brush(68,77,92):Brush(225,231,238);
                row.Cells.Add(cell);
            }
        }
        Add(doc,table,lines,start,close,"htmltable");
    }
    static Paragraph Para(string value,double size,bool dark,string file,string imageLabel,bool stripLineEnd=true){
        var p=new Paragraph{Margin=new Thickness(0),LineHeight=Double.NaN};
        var parts=MarkdownPlainText.PrepareInline(value,referenceContext,richCopyDocumentLinks,stripLineEnd);
        for(int i=0;i<parts.Length;i++){
            if(i>0)p.Inlines.Add(new Run("\n"));
            Inline(p.Inlines,parts[i].Value,size,dark,file,imageLabel,parts.Length>1?1:0,false,parts[i].Limit);
        }
        return p;
    }
    internal const string EscapablePunctuation=MarkdownPlainText.EscapablePunctuation;
    internal static string ProtectEscapes(string value){return MarkdownPlainText.ProtectEscapes(value);}
    internal static string RestoreEscapes(string value){return MarkdownPlainText.RestoreEscapes(value);}
    internal static string RestoreCodeEscapes(string value){return MarkdownPlainText.RestoreCodeEscapes(value);}
    static Brush MathInk(bool dark){return dark?Brush(235,235,235):Brush(32,33,36);}
    static bool AddMathPicture(InlineCollection dest,string value,MarkdownLivePreview.InlineToken token,double size,bool dark){
        string source=RestoreCodeEscapes(value.Substring(token.BodyStart,token.BodyEnd-token.BodyStart));
        if(!MathRender.Check(source))return false;
        if(RichCopy){dest.Add(new Run(RestoreCodeEscapes(value.Substring(token.Start,token.End-token.Start))){Tag="math"});return true;}
        double ascent,descent;
        FrameworkElement picture=MathRender.CreatePicture(source,false,size,MathInk(dark),referenceContext==null?"Malgun Gothic":referenceContext.Family,out ascent,out descent);
        if(picture==null)return false;
        picture.Margin=new Thickness(0,0,0,-descent);
        dest.Add(new InlineUIContainer(picture){BaselineAlignment=BaselineAlignment.Baseline,Tag="math"});
        return true;
    }
    static void Inline(InlineCollection dest,string value,double size,bool dark,string file,string imageLabel,int depth,bool insideLink=false,int limit=MarkdownLivePreview.ParseLimit){
        if(depth>12){dest.Add(new Run(MarkdownPlainText.NormalizeInlineText(value)));return;}
        if(depth==0&&value.IndexOf("\\\n",StringComparison.Ordinal)>=0)value=value.Replace("\\\n","\n");
        string[] lines=MarkdownPlainText.SplitLongInlineLines(value,limit);
        if(lines!=null){
            for(int i=0;i<lines.Length;i++){
                if(i>0)dest.Add(new Run("\n"));
                Inline(dest,lines[i],size,dark,file,imageLabel,depth+1,insideLink,limit);
            }
            return;
        }
        int at=0;Dictionary<int,InlineHtml.Tag> html=null;
        foreach(var m in MarkdownLivePreview.InlineTokens(value,limit:limit)){
            if(m.Start<at)continue;
            if(m.Kind==MarkdownLivePreview.InlineTokenKind.Reference||m.Kind==MarkdownLivePreview.InlineTokenKind.HtmlLiteral||
                m.Kind==MarkdownLivePreview.InlineTokenKind.Footnote&&(insideLink||referenceContext==null||
                !referenceContext.Notes.ContainsKey(RestoreEscapes(value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart)))))continue;
            AddInlineText(dest,value,at,m.Start);
            switch(m.Kind){
                case MarkdownLivePreview.InlineTokenKind.Html:
                    if(m.Tag==null)dest.Add(new LineBreak());
                    else{
                        if(m.Tag.Name=="picture"&&html==null)html=InlineHtml.Parse(value);
                        AddHtml(dest,value,m.Tag,html,size,dark,file,imageLabel,depth,insideLink,limit);
                    }
                    break;
                case MarkdownLivePreview.InlineTokenKind.HtmlComment:break;
                case MarkdownLivePreview.InlineTokenKind.Math:
                    if(!AddMathPicture(dest,value,m,size,dark))dest.Add(new Run(RestoreCodeEscapes(value.Substring(m.Start,m.End-m.Start))));
                    break;
                case MarkdownLivePreview.InlineTokenKind.Code:
                    dest.Add(new Run(RestoreCodeEscapes(value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart))){FontFamily=InlineCodeFont(referenceContext==null?"Malgun Gothic":referenceContext.Family),Background=Brushes.Transparent});
                    break;
                case MarkdownLivePreview.InlineTokenKind.Footnote:{
                    string id=RestoreEscapes(value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart));
                    AddLink(dest,NoteNumber(id).ToString(System.Globalization.CultureInfo.InvariantCulture),"#mdnote-footnote-"+Uri.EscapeDataString(id),size,dark,file,imageLabel,depth,false,limit);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Link:
                case MarkdownLivePreview.InlineTokenKind.Image:{
                    string content=value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart),address,title;
                    MarkdownPlainText.TargetParts(value,m.TargetStart,m.TargetEnd,out address,out title);
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Image)AddImage(dest,value,m.Start,m.End,content,address,file,imageLabel);
                    else AddLink(dest,content,address,size,dark,file,imageLabel,depth,insideLink,limit);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Autolink:{
                    string target=value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart);
                    string url=RestoreCodeEscapes(target.IndexOf(':')<0?"mailto:"+target:target);
                    var run=new Run(RestoreCodeEscapes(target));
                    if(insideLink)dest.Add(run);
                    else{
                        var link=new Hyperlink {Foreground=dark?Brush(120,180,255):Brush(37,99,210),Tag=url,ToolTip=url};
                        SetRichCopyNavigateUri(link,url);link.Inlines.Add(run);dest.Add(link);
                    }
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Strong:
                case MarkdownLivePreview.InlineTokenKind.Emphasis:
                case MarkdownLivePreview.InlineTokenKind.Highlight:
                case MarkdownLivePreview.InlineTokenKind.Strike:{
                    Span span;
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Strong)span=new Bold {FontWeight=FontWeights.ExtraBold};
                    else if(m.Kind==MarkdownLivePreview.InlineTokenKind.Emphasis)span=new Italic();
                    else span=new Span();
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Highlight)span.Background=HighlightBrush(dark);
                    Inline(span.Inlines,value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart),size,dark,file,imageLabel,depth+1,insideLink,limit);
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Strike)StrikeRuns(span.Inlines);
                    dest.Add(span);
                    break;
                }
                default:AddInlineText(dest,value,m.Start,m.End);break;
            }
            at=m.End;
        }
        AddInlineText(dest,value,at,value.Length);
    }
    static void AddInlineText(InlineCollection dest,string value,int start,int end){
        if(end>start)dest.Add(new Run(MarkdownPlainText.NormalizeInlineText(value.Substring(start,end-start))));
    }
    static void AddHtml(InlineCollection dest,string value,InlineHtml.Tag tag,Dictionary<int,InlineHtml.Tag> html,double size,bool dark,string file,string imageLabel,int depth,bool insideLink,int limit){
        string name=tag.Name;
        if(name=="picture"){
            InlineHtml.Tag image=InlineHtml.PictureImage(html,tag);
            if(image!=null)AddHtml(dest,value,image,html,size,dark,file,imageLabel,depth,insideLink,limit);
            else dest.Add(new Run(RestoreEscapes(MarkdownPlainText.EmojiText(value.Substring(tag.Start,tag.CloseEnd-tag.Start)))));
            return;
        }
        if(name=="img"){
            AddImage(dest,value,tag.Start,tag.End,InlineHtml.Attribute(value,tag,"alt"),InlineHtml.Attribute(value,tag,"src"),file,imageLabel,
                InlineHtml.Dimension(value,tag,"width"),InlineHtml.Dimension(value,tag,"height"));return;
        }
        if(name=="br"){dest.Add(new LineBreak());return;}
        if(name=="wbr"){dest.Add(new Run("​"));return;}
        string content=value.Substring(tag.End,tag.CloseStart-tag.End);
        if(name=="a"){AddLink(dest,content,InlineHtml.Attribute(value,tag,"href"),size,dark,file,imageLabel,depth,insideLink,limit);return;}
        var span=new Span{Tag="html:"+name};double childSize=size;
        MarkdownLivePreview.Style style=MarkdownLivePreview.HtmlStyle(name);
        if((style&MarkdownLivePreview.Style.Bold)!=0)span.FontWeight=FontWeights.ExtraBold;
        if((style&MarkdownLivePreview.Style.Italic)!=0)span.FontStyle=FontStyles.Italic;
        if((style&MarkdownLivePreview.Style.Code)!=0){span.FontFamily=InlineCodeFont(referenceContext==null?"Malgun Gothic":referenceContext.Family);span.Background=dark?Brush(73,83,99):Brush(225,230,238);}
        if((style&MarkdownLivePreview.Style.Highlight)!=0)span.Background=HighlightBrush(dark);
        if(name=="sup"||name=="sub"){childSize=size*.75;span.FontSize=childSize;span.BaselineAlignment=name=="sup"?BaselineAlignment.Superscript:BaselineAlignment.Subscript;}
        if(name=="small"){childSize=size*.85;span.FontSize=childSize;}
        if(name=="u"||name=="ins")span.TextDecorations=TextDecorations.Underline;
        if(name=="abbr"||name=="dfn"||name=="time"){
            span.ToolTip=RestoreEscapes(InlineHtml.Attribute(value,tag,name=="time"?"datetime":"title"));
            if(name!="time"){
                var pen=new Pen(MutedInk(dark),1){DashStyle=DashStyles.Dot};pen.Freeze();
                var decorations=new TextDecorationCollection();decorations.Add(new TextDecoration(TextDecorationLocation.Underline,pen,0,TextDecorationUnit.FontRecommended,TextDecorationUnit.Pixel));
                decorations.Freeze();span.TextDecorations=decorations;
            }
        }
        if(name=="span"||name=="font"){
            string attrs=InlineHtml.StyleSource(value,tag);
            var color=Regex.Match(attrs,@"(?:color\s*:\s*|\bcolor\s*=\s*[""']?)(#[a-fA-F0-9]{3,8}\b|[a-zA-Z]+)");
            if(color.Success){try{span.Foreground=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color.Groups[1].Value));}catch{}}
            double px,em;
            if(InlineHtml.TryFontSize(attrs,out px,out em)){childSize=em>0?InlineHtml.SpanFontPixels(em*size):px;span.FontSize=childSize;}
        }
        if(InlineHtml.Code(name)||name=="pre"){
            if(name=="pre")span.FontFamily=InlineCodeFont(referenceContext==null?"Malgun Gothic":referenceContext.Family);
            span.Inlines.Add(new Run(MarkdownPlainText.HtmlCodeText(content,name)));
        }else Inline(span.Inlines,content,childSize,dark,file,imageLabel,depth+1,insideLink,limit);
        if((style&MarkdownLivePreview.Style.Strike)!=0)StrikeRuns(span.Inlines);
        if(name=="q"){if(span.Inlines.FirstInline==null)span.Inlines.Add(new Run("“"));else span.Inlines.InsertBefore(span.Inlines.FirstInline,new Run("“"));span.Inlines.Add(new Run("”"));}
        if(name=="kbd"){
            if(RichCopy){span.FontFamily=new FontFamily("Consolas, Malgun Gothic");dest.Add(span);return;}
            var text=new TextBlock{FontSize=size,Foreground=dark?Brushes.White:Brush(32,33,36)};text.Inlines.Add(span);
            var border=new Border{Child=text,BorderBrush=dark?Brush(125,135,150):Brush(186,193,202),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3),Background=span.Background,Padding=new Thickness(1,0,1,0)};
            dest.Add(new InlineUIContainer(border){Tag="html:kbd"});return;
        }
        dest.Add(span);
    }
    static void SetRichCopyNavigateUri(Hyperlink link,string url){
        Uri uri;if(RichCopy&&Uri.TryCreate(url,UriKind.Absolute,out uri)&&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps||uri.Scheme==Uri.UriSchemeMailto))link.NavigateUri=uri;
    }
    static void AddLink(InlineCollection dest,string label,string address,double size,bool dark,string file,string imageLabel,int depth,bool insideLink,int limit){
        if(insideLink||address.Length==0){Inline(dest,label,size,dark,file,imageLabel,depth+1,insideLink,limit);return;}
        string url=RestoreCodeEscapes(address);bool footnote=url.StartsWith("#mdnote-footnote-");var link=new Hyperlink{Foreground=footnote?AccentInk(dark):(dark?Brush(120,180,255):Brush(37,99,210))};if(footnote)link.Inlines.Add(new Run(label){FontSize=size*.75,BaselineAlignment=BaselineAlignment.Superscript});else Inline(link.Inlines,label,size,dark,file,imageLabel,depth+1,true,limit);link.Tag=url;if(footnote)link.Resources["FootnoteId"]=Uri.UnescapeDataString(url.Substring(17));link.ToolTip=url;
        if(!footnote)SetRichCopyNavigateUri(link,url);
        dest.Add(link);
    }
    internal sealed class PrintImageBatch {
        readonly List<PrintImage> images=new List<PrintImage>();
        internal bool HasPending {get{foreach(var image in images)if(!image.Completion.Task.IsCompleted)return true;return false;}}
        internal System.Threading.Tasks.Task WaitTask(){var tasks=new List<System.Threading.Tasks.Task>();foreach(var image in images)tasks.Add(image.Completion.Task);return System.Threading.Tasks.Task.WhenAll(tasks);}
        internal void Add(InlineCollection dest,InlineUIContainer container,BitmapImage bitmap,string alt,string raw,string label,double width,double height){images.Add(new PrintImage(dest,container,bitmap,alt,raw,label,width,height));}
        internal void Finish(bool apply){foreach(var image in images)image.Finish(apply);images.Clear();}
    }
    sealed class PrintImage {
        readonly InlineCollection dest;readonly InlineUIContainer container;readonly BitmapImage bitmap;
        readonly string alt,raw,label;readonly double width,height;
        internal readonly System.Threading.Tasks.TaskCompletionSource<bool> Completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        bool failed;
        internal PrintImage(InlineCollection dest,InlineUIContainer container,BitmapImage bitmap,string alt,string raw,string label,double width,double height){
            this.dest=dest;this.container=container;this.bitmap=bitmap;this.alt=alt;this.raw=raw;this.label=label;this.width=width;this.height=height;
            if(bitmap.IsDownloading){bitmap.DownloadCompleted+=Downloaded;bitmap.DownloadFailed+=Failed;bitmap.DecodeFailed+=Failed;}
            else Completion.TrySetResult(true);
        }
        void Downloaded(object sender,EventArgs e){Completion.TrySetResult(true);}
        void Failed(object sender,ExceptionEventArgs e){failed=true;Completion.TrySetResult(false);}
        internal void Finish(bool apply){
            bitmap.DownloadCompleted-=Downloaded;bitmap.DownloadFailed-=Failed;bitmap.DecodeFailed-=Failed;
            if(!apply)return;
            try{
                if(failed||!Completion.Task.IsCompleted||bitmap.IsDownloading||bitmap.Width<=0||bitmap.Height<=0)throw new IOException("Image unavailable");
                SizeImage((Image)container.Child,bitmap,width,height);
            }catch{
                dest.InsertBefore(container,MissingImage(alt,raw,label));dest.Remove(container);container.Child=null;
            }
        }
    }
    static Run MissingImage(string alt,string raw,string imageLabel){return new Run(MarkdownPlainText.EmojiText(imageLabel??"[이미지: ")+RestoreEscapes(MarkdownPlainText.EmojiText(alt))+"]"){Foreground=Brush(130,140,155),Tag="image:"+RestoreCodeEscapes(raw)};}
    static void SizeImage(Image image,BitmapSource bitmap,double requestedWidth,double requestedHeight){
        image.Width=bitmap.Width;
        if((requestedWidth>0||requestedHeight>0)&&bitmap.Width>0&&bitmap.Height>0){double w,h;InlineHtml.ImageSize(bitmap.Width,bitmap.Height,requestedWidth,requestedHeight,700,out w,out h);image.Width=w;image.Height=h;image.Stretch=Stretch.Fill;image.StretchDirection=System.Windows.Controls.StretchDirection.Both;}
    }
    static void AddImage(InlineCollection dest,string value,int start,int end,string alt,string address,string file,string imageLabel,double requestedWidth=0,double requestedHeight=0){
        string raw=value.Substring(start,end-start);
        if(RichCopy){dest.Add(MissingImage(alt,raw,imageLabel));return;}
        try{
            Uri uri=ImageUri(RestoreCodeEscapes(address),file);if(uri==null)throw new IOException("Unsupported image URI");
            BitmapSource bitmap;BitmapImage remote=null;
            if(uri.IsFile)bitmap=MarkdownLivePreview.DecodeImageFileWithExif(uri.LocalPath,ImageDecodeWidth(uri));
            else{UpdateChecker.AllowTls12();remote=new BitmapImage();remote.BeginInit();remote.CacheOption=BitmapCacheOption.Default;remote.UriSource=uri;remote.DecodePixelWidth=ImageDecodeWidth(uri);remote.EndInit();bitmap=remote;}
            var image=new Image {Source=bitmap,Stretch=Stretch.Uniform,StretchDirection=System.Windows.Controls.StretchDirection.DownOnly,MaxWidth=700,MaxHeight=700,ToolTip=RestoreEscapes(alt)};
            var container=new InlineUIContainer(image){Tag="image:"+RestoreCodeEscapes(raw)};
            bool pendingPrint=remote!=null&&printParseImages!=null&&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps);
            if(pendingPrint){dest.Add(container);printParseImages.Add(dest,container,remote,alt,raw,imageLabel,requestedWidth,requestedHeight);}
            else{SizeImage(image,bitmap,requestedWidth,requestedHeight);dest.Add(container);}
        }catch{dest.Add(MissingImage(alt,raw,imageLabel));}
    }
    static Uri ImageUri(string location,string file){
        return MarkdownCommands.ResolveImageUri(location,MarkdownLivePreview.DocumentBaseFolder(file));
    }
    internal static string UnpadCode(string value){return value.Length>=2&&value.StartsWith(" ")&&value.EndsWith(" ")&&value.Trim(' ').Length>0?value.Substring(1,value.Length-2):value;}
    static void StrikeRuns(InlineCollection inlines){foreach(Inline inline in inlines){if(inline is Run)inline.TextDecorations=TextDecorations.Strikethrough;else if(inline is Span)StrikeRuns(((Span)inline).Inlines);}}
    static Brush HighlightBrush(bool dark){return dark?Brush(107,90,26):Brush(255,241,168);}
    static Brush MutedInk(bool dark){return dark?Brush(173,180,190):Brush(104,112,120);}
    static Brush AccentInk(bool dark){return dark?Brush(120,180,255):Brush(37,99,210);}
    internal static string LinkedDocumentPath(string url,string file,out string fragment){
        string suffix;bool windowsPath;
        string target=MarkdownCommands.LocalDestinationPath(url,true,out windowsPath,out suffix);
        int hash=suffix.IndexOf('#');
        fragment=hash<0?string.Empty:suffix.Substring(hash);
        if(String.IsNullOrEmpty(target))return null;
        if(!windowsPath){
            if(target.IndexOf(':')>=0)return null;
            string folder=MarkdownLivePreview.DocumentBaseFolder(file);
            if(String.IsNullOrEmpty(folder))return null;
            target=Path.Combine(folder,target);
        }
        string local=Path.GetFullPath(target);
        string ext=Path.GetExtension(local).ToLowerInvariant();
        return ext==".md"||ext==".markdown"||ext==".txt"?local:null;
    }
#if PROBES
    internal static Action<string,string> LinkOpener=null;
#endif
    internal static void OpenLink(string url,string file,Func<string,string> translate,Action<string> showNotice,MainWindow origin=null){
        try{
#if PROBES
            Action<string,string> opener=LinkOpener;if(opener!=null){opener(url,file);return;}
#endif
            if(Program.IsSelfTest)return;Uri uri;if(Uri.TryCreate(url,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https"||uri.Scheme=="mailto")){Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});return;}
            string fragment,local=LinkedDocumentPath(url,file,out fragment);
            if(local!=null)MainWindow.OpenLinkedDocument(local,fragment,origin);
        }catch(Exception ex){string message=translate==null?"링크를 열 수 없습니다.\n":translate("링크를 열 수 없습니다.\n");if(showNotice!=null)showNotice(message+ex.Message);else MessageBox.Show(message+ex.Message,"MDNote");}
    }
}
public partial class MainWindow {
    static Window saveConfirmationDialog;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    static void ForegroundSaveWindow(Window window){
        if(window==null)return;
        var owner=window as MainWindow;
        if(window.WindowState==WindowState.Minimized)window.WindowState=owner!=null&&owner.lastRestorableState==WindowState.Maximized?WindowState.Maximized:WindowState.Normal;
        if(!window.IsVisible){if(owner==null)return;window.Show();}window.Activate();
        IntPtr handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if(handle==IntPtr.Zero)return;
        if(!window.Topmost){SetWindowPos(handle,new IntPtr(-1),0,0,0,0,0x43);SetWindowPos(handle,new IntPtr(-2),0,0,0,0,0x43);}
        BringWindowToTop(handle);SetForegroundWindow(handle);window.Activate();
    }
    void PrepareSaveOwner(){ForegroundSaveWindow(this);}
    void SetupSaveDialogActivation(){SourceInitialized+=delegate{var hwnd=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);if(hwnd!=null)hwnd.AddHook(SaveCloseMessage);};}
    IntPtr SaveCloseMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        if(!closeApproved&&!sessionEnding&&(message==0x10||message==0x112&&(wParam.ToInt64()&0xFFF0)==0xF060)){
            var dialog=saveConfirmationDialog;
            if(dialog!=null){ForegroundSaveWindow(dialog.Owner);ForegroundSaveWindow(dialog);}
            else{bool dirty=HasUnsavedChanges;foreach(var tab in documents)if(tab!=activeDocument&&TabHasUnsavedChanges(tab))dirty=true;if(dirty)PrepareSaveOwner();}
        }
        return IntPtr.Zero;
    }
    void ShowSaveConfirmation(Window dialog){
        var previous=saveConfirmationDialog;saveConfirmationDialog=dialog;
        EventHandler ready=delegate{ForegroundSaveWindow(dialog);};dialog.ContentRendered+=ready;
        try{PrepareSaveOwner();dialog.ShowDialog();}finally{dialog.ContentRendered-=ready;saveConfirmationDialog=previous;if(saveConfirmationDialog==null)NotifyDocumentDialogClosed();}
    }
#if PROBES
    internal static bool ForceAsyncLinkOpenInProbe;
#endif
    static readonly List<long> pendingLinkedReadStarts=new List<long>();
    static bool HasActivePendingLinkedRead(double maxMs){
        for(int i=0;i<pendingLinkedReadStarts.Count;i++)if(CloseWaitMilliseconds(pendingLinkedReadStarts[i])<maxMs)return true;
        return false;
    }
    internal static void OpenLinkedDocument(string file,string fragment){OpenLinkedDocument(file,fragment,null);}
    internal static void OpenLinkedDocument(string file,string fragment,MainWindow origin){
        var app=Application.Current;
        string full=DiskFile.FullNameOrNull(file);
        if(app==null||full==null||ActivateLinkedFile(full,fragment,null))return;
        bool tabOwned=origin!=null&&origin.openInTabs;
        string folderError=TranslatedText(SavedLanguage(),"폴더는 열 수 없습니다. MDNote는 파일만 열 수 있습니다.");
#if PROBES
        if(Program.IsSelfTest&&!ForceAsyncLinkOpenInProbe){CompleteLinkedOpen(full,fragment,ReadOpenCandidate(full,null,folderError,System.Threading.CancellationToken.None),origin,tabOwned);return;}
#endif
        long readStarted=0;
        if(!tabOwned){readStarted=Stopwatch.GetTimestamp();pendingLinkedReadStarts.Add(readStarted);}
        System.Threading.Tasks.Task.Run(delegate{return ReadOpenCandidate(full,null,folderError,System.Threading.CancellationToken.None);}).ContinueWith(delegate(System.Threading.Tasks.Task<OpenedFile> read){
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                try{
                    if(app.Dispatcher.HasShutdownStarted||read.Status!=System.Threading.Tasks.TaskStatus.RanToCompletion)return;
                    CompleteLinkedOpen(full,fragment,read.Result,origin,tabOwned);
                }finally{
                    if(!tabOwned){pendingLinkedReadStarts.Remove(readStarted);ResumeDeferredCloses();}
                }
            }));
        },System.Threading.Tasks.TaskScheduler.Default);
    }
    sealed class DeferredLinkedOpen {internal string Full,Fragment;internal OpenedFile Loaded;internal MainWindow Origin;internal bool TabOwned;}
    static readonly Queue<DeferredLinkedOpen> deferredLinkedOpens=new Queue<DeferredLinkedOpen>();
    static bool flushingDeferredLinkedOpens;
    internal static void FlushDeferredLinkedOpens(){
        if(flushingDeferredLinkedOpens||deferredLinkedOpens.Count==0)return;
        var app=Application.Current;
        if(HasOpenDocumentDialog(app))return;
        flushingDeferredLinkedOpens=true;
        try{
            while(deferredLinkedOpens.Count>0&&!HasOpenDocumentDialog(app)){
                var item=deferredLinkedOpens.Dequeue();
                CompleteLinkedOpen(item.Full,item.Fragment,item.Loaded,item.Origin,item.TabOwned);
            }
        }finally{flushingDeferredLinkedOpens=false;}
    }
    static void CompleteLinkedOpen(string full,string fragment,OpenedFile loaded,MainWindow origin,bool tabOwned){
        if(ActivateLinkedFile(full,fragment,loaded.Target))return;
        if(tabOwned){
            if(origin==null||origin.placementClosed||!origin.IsLoaded)return;
            if(origin.IsClosePending()){
                if(HasOpenDocumentDialog(Application.Current))
                    deferredLinkedOpens.Enqueue(new DeferredLinkedOpen {Full=full,Fragment=fragment,Loaded=loaded,Origin=origin,TabOwned=true});
                return;
            }
            origin.OpenFileWithAnchor(full,fragment,false,loaded);
            return;
        }
        if(HasOpenDocumentDialog(Application.Current)){
            deferredLinkedOpens.Enqueue(new DeferredLinkedOpen {Full=full,Fragment=fragment,Loaded=loaded,Origin=origin,TabOwned=false});
            return;
        }
        var window=new MainWindow();
        window.OpenFileWithAnchor(full,fragment,true,loaded);
        window.Show();
        window.EnsureVisibleForeground();
    }
    static bool ActivateLinkedFile(string full,string fragment,DiskFile.Target target){
        var owner=FindFileWindow(Application.Current,full,target);
        if(owner==null||!owner.ActivateMatchedFile(full,target))return false;
        owner.GoToLinkAnchor(full,fragment,target);
        return true;
    }
    void OpenFileWithAnchor(string file,string fragment,bool closeOnFailure,OpenedFile loaded){
        var operation=new FileOperation {Name=file,Prepared=loaded,SuppressPositionRestore=!String.IsNullOrEmpty(fragment)};
        operation.Completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        EnqueueFileOperation(operation);
        MainWindow target=this;
        operation.Completion.Task.ContinueWith(delegate(System.Threading.Tasks.Task<bool> task){
            bool opened=false;
            try{opened=task.Result;}catch(Exception){opened=false;}
            var app=Application.Current;
            var dispatcher=app!=null?app.Dispatcher:target.Dispatcher;
            if(dispatcher==null||dispatcher.HasShutdownStarted)return;
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
                var currentApp=Application.Current;
                if(currentApp==null||currentApp.Dispatcher.HasShutdownStarted)return;
                var owner=opened?FindFileWindow(currentApp,file,loaded.Target):null;
                if(owner!=null)owner.GoToLinkAnchor(file,fragment,loaded.Target);
                MainWindow blankCandidate=operation.HandoffWindow??(closeOnFailure?target:null);
                bool closeCandidate=operation.HandoffWindow!=null?(!opened||owner!=blankCandidate):(!opened||owner!=target&&operation.Document==null);
                if(blankCandidate!=null&&closeCandidate&&!blankCandidate.fileOpenClosed&&!blankCandidate.placementClosed&&blankCandidate.documents.Count==1&&blankCandidate.path==""&&blankCandidate.IsActiveTextEmpty&&!blankCandidate.HasSavedBaseline&&!blankCandidate.recoveredDocument&&!blankCandidate.HasUnsavedChanges){
                    blankCandidate.suppressClosePlacement=true;
                    blankCandidate.closeApproved=true;
                    blankCandidate.Close();
                }
            }));
        },System.Threading.Tasks.TaskScheduler.Default);
    }
    void GoToLinkAnchor(string file,string fragment,DiskFile.Target target){
        if(String.IsNullOrEmpty(fragment))return;
        if(DeferExternalTabActivation||EditorOwnsComposition()||pendingActivateTab!=null){
            if(pendingActivateTab!=null&&!TabMatchesFile(pendingActivateTab,file,target))return;
            pendingActivateAnchorFile=file;pendingActivateAnchorFragment=fragment;pendingActivateAnchorTarget=target;
            SchedulePendingTabActivation();
            return;
        }
        TryGoToLinkAnchor(file,fragment,target,true);
    }
    void TryGoToLinkAnchor(string file,string fragment,DiskFile.Target target,bool retry){
        if(activeDocument==null||!TabMatchesFile(activeDocument,file,target))return;
        if(PlainText||source==null||source.Document==null)return;
        if(LivePreviewAttached||!LivePreviewWanted||!retry){OpenLiveAnchor(fragment);return;}
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{TryGoToLinkAnchor(file,fragment,target,false);}));
    }
}
public static class Program {
    [STAThread] public static int Main(string[] args) {
        System.Windows.Media.RenderOptions.ProcessRenderMode=ViewPreferences.StartupRenderMode(args);
#if PROBES
        if(args.Length==2&&args[0]=="--livepreview-spike"){IsSelfTest=false;return LivePreviewSpike.RunWindow(args[1]);}
        if(args.Length==2&&args[0]=="--livepreview-bench"){IsSelfTest=true;return LivePreviewBench.Run(args[1]);}
        if(args.Length==2&&args[0]=="--longline-bench"){IsSelfTest=true;return LongLineBench.Run(args[1]);}
        if(args.Length==4&&args[0]=="--livepreview-shot"){IsSelfTest=true;return MainWindow.CaptureLivePreview(args[1],args[2],int.Parse(args[3]));}
        if(args.Length==2&&args[0]=="--livepreview-probe"){IsSelfTest=true;return LivePreviewProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--inline-spans-probe"){IsSelfTest=true;return MarkdownInlineSpansTests.Run(args[1]);}
        if(args.Length==2&&args[0]=="--noreveal-probe"){IsSelfTest=true;return NoRevealProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--livelayout-probe"){IsSelfTest=true;return MainWindow.VerifyLiveLayout(args[1]);}
        if(args.Length==2&&args[0]=="--live-host-probe"){IsSelfTest=true;return MainWindow.VerifyLiveHost(args[1]);}
        if(args.Length==2&&args[0]=="--link-probe"){IsSelfTest=true;return MainWindow.VerifyLinks(args[1]);}
        if(args.Length==2&&args[0]=="--coverage-probe"){IsSelfTest=true;return MainWindow.VerifyCoverage(args[1]);}
        if(args.Length==2&&args[0]=="--livesync-probe"){IsSelfTest=true;return MainWindow.VerifyLiveSync(args[1]);}
        if(args.Length==2&&args[0]=="--scenario-probe"){IsSelfTest=true;return ScenarioProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--monkey-probe"){IsSelfTest=true;return MonkeyProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--renderfix-probe"){IsSelfTest=true;return RenderFixProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--uifix-probe"){IsSelfTest=true;return UiFixProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--syntaxcombo-probe"){IsSelfTest=true;return SyntaxComboProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--format-matrix-probe"){IsSelfTest=true;return FormatMatrixProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--noreveal-window-probe"){IsSelfTest=true;return NoRevealWindowProbe.RunNoRevealWindowProbe(args[1]);}
        if(args.Length==2&&args[0]=="--recovery-probe"){IsSelfTest=true;return MainWindow.VerifyRecoveryCleanup(args[1]);}
        if(args.Length==2&&args[0]=="--ui-shot"){IsSelfTest=true;return MainWindow.CaptureUiShots(args[1]);}
        if(args.Length==2&&args[0]=="--userfix-probe"){IsSelfTest=true;return MainWindow.VerifyUserFixes(args[1]);}
        if(args.Length==2&&args[0]=="--clipboard-probe"){IsSelfTest=true;return MainWindow.VerifyClipboard(args[1]);}
        if(args.Length==2&&args[0]=="--history-cap-probe"){IsSelfTest=true;return MainWindow.VerifyHistoryCap(args[1]);}
        if(args.Length==2&&args[0]=="--undo-walk-probe"){IsSelfTest=true;return MainWindow.VerifyUndoWalk(args[1]);}
        if(args.Length==2&&args[0]=="--memory-probe"){IsSelfTest=true;return MainWindow.VerifyMemory(args[1]);}
        if(args.Length==2&&args[0]=="--saved-state-probe"){IsSelfTest=true;return MainWindow.SavedStateProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--live-typing-probe"){IsSelfTest=true;return MainWindow.VerifyLiveTypingStability(args[1]);}
        if(args.Length==2&&args[0]=="--table-caret-probe"){IsSelfTest=true;return MainWindow.VerifyTableCaret(args[1]);}
        if(args.Length==2&&args[0]=="--table-edge-probe"){IsSelfTest=true;return MainWindow.VerifyTableEdge(args[1]);}
        if(args.Length==2&&args[0]=="--settings-probe"){IsSelfTest=true;return MainWindow.RunSettingsMatrixProbe(args[1]);}
        if(args.Length==2&&args[0]=="--table-commands-probe"){IsSelfTest=true;return MainWindow.VerifyTableCommands(args[1]);}
        if(args.Length==2&&args[0]=="--live-table-review-probe"){IsSelfTest=true;return LiveTableReviewProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--table-abuse-probe"){IsSelfTest=true;return TableAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--format-abuse-probe"){IsSelfTest=true;return FormatAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--visual-shot-probe"){IsSelfTest=true;return VisualShotProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--paste-abuse-probe"){IsSelfTest=true;return PasteAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--history-stress-probe"){IsSelfTest=true;return HistoryStressProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--find-abuse-probe"){IsSelfTest=true;return FindAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--file-abuse-probe"){IsSelfTest=true;return FileAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--window-abuse-probe"){IsSelfTest=true;return WindowAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--mode-switch-abuse-probe"){IsSelfTest=true;return ModeSwitchAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--ime-abuse-probe"){IsSelfTest=true;return ImeAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--large-doc-abuse-probe"){IsSelfTest=true;return LargeDocAbuseProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--print-probe"){IsSelfTest=true;return PrintProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--drop-probe"){IsSelfTest=true;return DropProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--image-save-probe"){IsSelfTest=true;return ImageSaveProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--filechange-probe"){IsSelfTest=true;return FileChangeProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--htmlexport-probe"){IsSelfTest=true;return HtmlExportProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--update-probe"){IsSelfTest=true;return UpdateCheckProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--focusmode-probe"){IsSelfTest=true;return FocusModeProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--search-regex-probe"){IsSelfTest=true;return SearchRegexProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--math-probe"){IsSelfTest=true;return MathProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--mermaid-engine-probe"){IsSelfTest=true;return MermaidEngineProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--svg-wpf-probe"){IsSelfTest=true;return SvgToWpfProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--mermaid-output-probe"){IsSelfTest=true;return MermaidOutputProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--mermaid-live-probe"){IsSelfTest=true;return MermaidLiveProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--html-table-probe"){IsSelfTest=true;return HtmlTableProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--html-paste-probe"){IsSelfTest=true;return MainWindow.VerifyHtmlPaste(args[1]);}
        if(args.Length==2&&args[0]=="--tab-drag-probe"){IsSelfTest=true;return MainWindow.VerifyTabDrag(args[1]);}
        if(args.Length==2&&args[0]=="--reading-immersion-probe"){IsSelfTest=true;return MainWindow.RunReadingImmersionProbe(args[1]);}
        if(args.Length==2&&args[0]=="--indent-width-probe"){IsSelfTest=true;return MainWindow.VerifyIndentWidth(args[1]);}
        if(args.Length==2&&args[0]=="--body-menu-probe"){IsSelfTest=true;return MainWindow.VerifyBodyMenu(args[1]);}
        if(args.Length==2&&args[0]=="--edit-extras-probe"){IsSelfTest=true;return EditExtrasProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--document-stats-probe"){IsSelfTest=true;return MainWindow.VerifyDocumentStats(args[1]);}
        if(args.Length==2&&args[0]=="--line-move-probe"){IsSelfTest=true;return MainWindow.VerifyLineMove(args[1]);}
        if(args.Length==2&&args[0]=="--chapter-copy-probe"){IsSelfTest=true;return ChapterCopyProbe.Run(args[1],false);}
        if(args.Length==2&&args[0]=="--chapter-clipboard-probe"){IsSelfTest=true;return ChapterCopyProbe.Run(args[1],true);}
        if(args.Length==2&&args[0]=="--compare-probe"){IsSelfTest=true;return CompareProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--line-sort-probe"){IsSelfTest=true;return LineSortProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--line-mark-probe"){IsSelfTest=true;return LineMarkProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--input-rule-probe"){IsSelfTest=true;return InputRuleProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--v290-probe"){IsSelfTest=true;return MainWindow.VerifyV290(args[1]);}
        if(args.Length==2&&args[0]=="--mermaid-undo-probe"){IsSelfTest=true;return MainWindow.VerifyMermaidUndo(args[1]);}
        if(args.Length==2&&args[0]=="--md2txt-probe"){IsSelfTest=true;return MainWindow.VerifyMarkdownPlainText(args[1]);}
        if(args.Length==2&&args[0]=="--commands-probe"){IsSelfTest=true;return MainWindow.VerifyMarkdownCommands(args[1]);}
        if(args.Length==2&&args[0]=="--structural-probe"){IsSelfTest=true;return MainWindow.VerifyStructuralInput(args[1]);}
        if(args.Length==2&&args[0]=="--longline-window-probe"){IsSelfTest=true;return MainWindow.VerifyLongLineWindow(args[1]);}
        if(args.Length==2&&args[0]=="--ime-probe"){IsSelfTest=true;return MainWindow.VerifyIme(args[1]);}
        if(args.Length==2&&args[0]=="--ime-click-hang-probe"){IsSelfTest=true;return ImeClickHangProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--ime-geometry-probe"){IsSelfTest=true;return ImeGeometryProbe.Run(args[1]);}
        if(args.Length==2&&args[0]=="--inputformat-probe"){IsSelfTest=true;return MainWindow.VerifyInputFormat(args[1]);}
        if(args.Length==3&&args[0]=="--file-bench"){IsSelfTest=true;return MainWindow.RunFileBench(args[1],args[2]);}
        if(args.Length>=2&&args[0]=="--file-bench-interact"){IsSelfTest=true;return MainWindow.RunInteractionBench(args.Length>2?args[1]:"--generated-4m",args[args.Length-1]);}
        if(args.Length==2&&args[0]=="--mainwindow-bench"){IsSelfTest=true;return MainWindow.RunMainWindowBench(args[1]);}
        if(args.Length==2&&args[0]=="--undo-bench"){IsSelfTest=true;return MainWindow.RunUndoBench(args[1]);}
        if(args.Length==2&&args[0]=="--feature-bench"){IsSelfTest=true;return FeatureBench.Run(args[1]);}
        if(args.Length==2&&args[0]=="--gate-bench"){IsSelfTest=true;return MainWindow.RunGateBench(args[1]);}
        if(args.Length==2&&args[0]=="--ui-probe"){IsSelfTest=true;var app=new Application();var window=new MainWindow();window.LoadFile(args[1]);app.Run(window);return 0;}
        if(args.Length==2&&args[0]=="--docfuzz-probe"){IsSelfTest=true;return MainWindow.VerifyFuzz(args[1]);}
        if(args.Length==2&&args[0]=="--toolbar-shot"){IsSelfTest=true;return MainWindow.RunToolbarShot(args[1]);}
        if(args.Length==2&&args[0]=="--rc9-probe"){IsSelfTest=true;var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};var window=new MainWindow {ShowInTaskbar=false};try{window.Show();window.VerifyRC9(args[1]);window.CaptureProbe();window.Close();app.Shutdown();return 0;}catch(Exception ex){File.WriteAllText(Directory.Exists(args[1])?Path.Combine(args[1],"probe-error.txt"):args[1],ex.ToString());app.Shutdown();return 1;}}
        if(args.Length>=3&&(args[0]=="--activation-server"||args[0]=="--activation-client"))return DocumentActivation.ActivationTest(args);
        if(args.Length>1&&args[0]=="--benchmark"){IsSelfTest=true;var timer=Stopwatch.StartNew();var benchmarkApp=new Application();var benchmarkWindow=new MainWindow();benchmarkWindow.Show();benchmarkWindow.UpdateLayout();timer.Stop();File.WriteAllText(args[1],"Main-to-first-layout milliseconds: "+timer.ElapsedMilliseconds+"\r\nWorking set bytes: "+Process.GetCurrentProcess().WorkingSet64+"\r\nManaged heap bytes: "+GC.GetTotalMemory(false)+"\r\nPreference writes disabled; blank document; excludes time before managed Main.\r\n");benchmarkWindow.Close();benchmarkApp.Shutdown();return 0;}
#endif
#if PROBES
        if(args.Length==2&&args[0]=="--selftest"){Directory.CreateDirectory(args[1]);return SelfTest(new[]{"--selftest",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"마크다운 작성 예제.md"),Path.Combine(args[1],"selftest.png")});}
        if(args.Length>0&&args[0]=="--selftest")return SelfTest(args);
#endif
        return DocumentActivation.Run(args);
    }
    internal static bool IsSelfTest;
#if PROBES
    static int SelfTest(string[] args){
        IsSelfTest=true;if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            string sample=File.ReadAllText(args[1]);
            var doc=Markdown.Parse(sample,16,"Malgun Gothic",Brushes.Black,false,args[1]);
            bool table=false,code=false;foreach(Block b in doc.Blocks){if(b is Table)table=true;if(b.Background!=null)code=true;}if(!table||!code)throw new Exception("Block rendering failed");
            var inline=Markdown.Parse("**굵게** 그리고 <span style=\"color:#B91C1C\">색</span>",16,"Malgun Gothic",Brushes.Black,false,"");
            string plain=new TextRange(inline.ContentStart,inline.ContentEnd).Text;
            if(!plain.Contains("굵게")||!plain.Contains("색")||plain.Contains("**")||plain.Contains("<span style="))throw new Exception("Inline rendering failed");
            Markdown.Parse("# 빈 문서\n\n```\n끝나지 않은 코드",16,"Malgun Gothic",Brushes.White,true,"");
            Markdown.Parse("<span style=\"color:invalid;font-size:999999px\">text</span>\n\n[link](javascript:alert)",16,"Malgun Gothic",Brushes.Black,false,"");
            var window=new MainWindow();window.Width=940;window.Height=900;window.Show();window.UpdateLayout();window.ExportGuideAssets();window.VerifyWorkflow(System.IO.Path.GetDirectoryName(args[2]));window.SamplePath(args[1]);window.SetText(sample);window.UpdateLayout();
            Snapshot(window,args[2]);window.SetMode(true);window.UpdateLayout();Snapshot(window,args[2]+"-edit.png");window.CaptureCode(args[2]+"-code.png");
            window.SetText("");window.Close();File.WriteAllText(args[2]+".result.txt","PASS: live read/edit surface, typing, toolbar bold with undo/redo, save and reopen, live find, MD/TXT conversion roundtrip, multi-page print layout without changing editor state, guide documents, taskbar icon",Encoding.UTF8);return 0;
        }catch(Exception ex){File.WriteAllText(args[2]+".result.txt",ex.ToString());return 1;}
    }
#endif
    internal static void Snapshot(Window window,string path){window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{}));window.UpdateLayout();var content=window.Content as FrameworkElement;double captureWidth=content.ActualWidth+content.Margin.Left+content.Margin.Right,captureHeight=content.ActualHeight+content.Margin.Top+content.Margin.Bottom;var drawing=new DrawingVisual();using(var context=drawing.RenderOpen()){var bounds=new Rect(0,0,captureWidth,captureHeight);context.DrawRectangle(window.Background??Brushes.White,null,bounds);}var image=new RenderTargetBitmap((int)Math.Ceiling(captureWidth),(int)Math.Ceiling(captureHeight),96,96,PixelFormats.Pbgra32);image.Render(drawing);image.Render(content);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var stream=File.Create(path))encoder.Save(stream);}

}
}
