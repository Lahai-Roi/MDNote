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
internal sealed class PrintParagraph : Paragraph {
    static PrintParagraph(){MarginProperty.OverrideMetadata(typeof(PrintParagraph),new FrameworkPropertyMetadata(new Thickness(0)));}
}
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
    internal static FontFamily InlineCodeFont(string family){
        if(!PrintMode||family!=printState.Family)return new FontFamily(family+", Consolas, Malgun Gothic");
        return printState.InlineFont??(printState.InlineFont=new FontFamily(family+", Consolas, Malgun Gothic"));
    }
    internal static double HeadingScale(int level){return level==1?2:level==2?1.6:level==3?1.3:level==4?1.15:level==5?1.1:1.06;}
    internal static int HeadingLevel(Paragraph paragraph,double normal){if(paragraph.FontWeight.ToOpenTypeWeight()<600||paragraph.FontSize<=normal*1.05)return 0;double ratio=paragraph.FontSize/normal,best=Double.MaxValue;int found=0;for(int level=1;level<=6;level++){double distance=Math.Abs(ratio-HeadingScale(level));if(distance<best){best=distance;found=level;}}return found;}
    static int ImageDecodeWidth(Uri uri){if(!uri.IsFile)return 0;try{using(var image=System.Drawing.Image.FromFile(uri.LocalPath))return Math.Min(1400,image.Width);}catch{return 0;}}
    static SolidColorBrush Brush(byte r,byte g,byte b){
        return PrintMode?printState.Ink(255,r,g,b):Ui.SolidBrush(255,r,g,b,false);
    }
    static FontFamily CodeFont(){
        if(!PrintMode)return new FontFamily("Consolas, Malgun Gothic");
        return printState.CodeFont??(printState.CodeFont=new FontFamily("Consolas, Malgun Gothic"));
    }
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
        if(PrintMode){
            printState.Heading(paragraph,size,level);
            paragraph.SetValue(Block.MarginProperty,level==1?PrintParseState.FirstHeadingMargin:PrintParseState.HeadingMargin);
        }else{
            paragraph.FontSize=size*HeadingScale(level);
            paragraph.FontWeight=FontWeights.Bold;
            paragraph.LineHeight=Double.NaN;
            paragraph.Margin=new Thickness(0,level==1?8:18,0,10);
        }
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
    sealed class PrintCodeParagraph : Paragraph {
        static PrintCodeParagraph(){
            var type=typeof(PrintCodeParagraph);
            BorderThicknessProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.CodeBorder));
            PaddingProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.CodePadding));
            MarginProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.BlockMargin));
            BorderBrushProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.LightBorder));
            BackgroundProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(Ui.SolidBrush(255,235,238,242,true)));
        }
        protected override void OnContextMenuOpening(ContextMenuEventArgs e){
            if(ContextMenu!=null&&ContextMenu.Items.Count==0)DecorateCode(this,null,false);
            base.OnContextMenuOpening(e);
        }
    }
    static Paragraph CodeParagraph(string code,double size,bool dark,string language,BlockCollection printTarget=null,string[] lines=null,int first=0,int end=0){
        bool print=PrintMode;
        var p=print?new PrintCodeParagraph():new Paragraph(new Run(code));
        p.FontFamily=CodeFont();
        if(print){
            p.SetValue(TextElement.FontSizeProperty,printState.CodeSize(size));
            if(dark){p.Background=Brush(55,61,73);p.BorderBrush=Brush(91,103,120);}
            if(!String.IsNullOrEmpty(language))p.ContextMenu=printState.CodeMenu;
            if(printTarget!=null)printTarget.Add(p);
            PrintCodeRuns(p,code,language,dark,lines,first,end);
        }else{
            p.FontSize=size*.9;p.Background=dark?Brush(55,61,73):Brush(235,238,242);p.BorderBrush=dark?Brush(91,103,120):Brush(173,184,198);
            p.BorderThickness=new Thickness(1);p.Padding=new Thickness(14);p.Margin=new Thickness(0,6,0,12);
            p.Resources["HtmlCode"]=true;
            if(!String.IsNullOrEmpty(language))DecorateCode(p,language,dark);
        }
        if(RichCopy){RichCopyLineBreaks(p);p.FontFamily=new FontFamily("Consolas");}
        return p;
    }
    static TextPointer PrintAppend(TextElement element){
        var end=element.ContentEnd;
        return end.LogicalDirection==LogicalDirection.Forward?end:end.GetPositionAtOffset(0,LogicalDirection.Forward);
    }
    static void PrintCodeRuns(Paragraph paragraph,string code,string language,bool dark,string[] lines,int first,int end){
        int at=0,offset=0,commentDepth=0;
        var append=PrintAppend(paragraph);
        CodeCommentStyle style;
        if(lines!=null&&codeLanguages.TryGetValue(FirstLanguageWord(language),out style)){
            var checkpoint=printParseCheckpoint;
            for(int i=first;i<end&&offset<code.Length;i++){
                if(checkpoint!=null)CheckPrintParse(checkpoint);
                string line=lines[i];
                if(CanColorizeCode(line.Length)){
                    bool complete=true;
                    var tokens=style==CodeCommentStyle.Slash&&commentDepth==0?PrintSlashTokens(line,checkpoint,out complete):null;
                    if(tokens==null)tokens=printState.CodeTokens(line,language,style,checkpoint,ref commentDepth,out complete);
                    if(complete)for(int k=0;k<tokens.Count;){
                        var token=tokens[k++];
                        if(token.Length==0)continue;
                        var ink=LiveCodeHighlight.TokenBrush(token.Kind,dark);
                        int stop=token.Start+token.Length;
                        while(k<tokens.Count&&Object.ReferenceEquals(ink,LiveCodeHighlight.TokenBrush(tokens[k].Kind,dark))){
                            int next=stop;
                            while(next<tokens[k].Start&&line[next]==' ')next++;
                            if(next!=tokens[k].Start)break;
                            stop=next+tokens[k++].Length;
                        }
                        int start=offset+token.Start;
                        if(start>at)new Run(printState.Slice(code,at,start),append);
                        new Run(printState.Slice(line,token.Start,stop),append){Foreground=ink};
                        at=offset+stop;
                    }
                }else if(commentDepth>0)commentDepth=BlockCommentExit(line,language,commentDepth);
                offset+=line.Length+1;
            }
        }
        if(at==0||at<code.Length)new Run(at==0?code:printState.Slice(code,at,code.Length),append);
    }
    static class PrintCodeWords {
        static readonly Dictionary<int,List<string>> words=new Dictionary<int,List<string>>();
        static PrintCodeWords(){
            foreach(string word in codeKeywords){
                int key=(word.Length<<8)|word[0];
                List<string> group;
                if(!words.TryGetValue(key,out group))words.Add(key,group=new List<string>());
                group.Add(word);
            }
        }
        internal static bool Contains(string line,int start,int length){
            List<string> group;
            if(!words.TryGetValue((length<<8)|line[start],out group))return false;
            foreach(string word in group)if(String.CompareOrdinal(line,start,word,0,length)==0)return true;
            return false;
        }
    }
    static bool PrintWordChar(char c){
        return c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='_';
    }
    static List<LiveCodeHighlight.Token> PrintSlashTokens(string line,Action checkpoint,out bool complete){
        complete=true;
        int end=line.Length;
        for(int i=0;i<end;i++){
            char c=line[i];
            if(c>127||c=='\''||c=='"'||c=='`')return null;
            if(c!='/'||i+1==end)continue;
            if(line[i+1]=='*')return null;
            if(line[i+1]=='/'){end=i;break;}
        }
        var tokens=printState.Tokens;
        if(tokens==null)printState.Tokens=tokens=new List<LiveCodeHighlight.Token>();
        tokens.Clear();
        int at=0,matches=0;
        if(checkpoint!=null)CheckPrintParse(checkpoint);
        while(at<line.Length){
            while(at<end&&!PrintWordChar(line[at]))at++;
            int start=at;
            LiveCodeHighlight.TokenKind kind;
            if(at==end){
                if(end==line.Length)break;
                kind=LiveCodeHighlight.TokenKind.Comment;at=line.Length;
            }else if(line[at]>='0'&&line[at]<='9'){
                while(at<end&&line[at]>='0'&&line[at]<='9')at++;
                if(at<end&&PrintWordChar(line[at])){
                    while(at<end&&PrintWordChar(line[at]))at++;
                    continue;
                }
                if(at+1<end&&line[at]=='.'&&line[at+1]>='0'&&line[at+1]<='9'){
                    int stop=at+2;
                    while(stop<end&&line[stop]>='0'&&line[stop]<='9')stop++;
                    if(stop==end||!PrintWordChar(line[stop]))at=stop;
                }
                kind=LiveCodeHighlight.TokenKind.Number;
            }else{
                while(at<end&&PrintWordChar(line[at]))at++;
                kind=PrintCodeWords.Contains(line,start,at-start)?LiveCodeHighlight.TokenKind.Keyword:LiveCodeHighlight.TokenKind.None;
            }
            if(kind!=LiveCodeHighlight.TokenKind.None){
                if(tokens.Count<MaxColoredTokens)tokens.Add(new LiveCodeHighlight.Token {Start=start,Length=at-start,Kind=kind});
                else complete=false;
            }
            if(checkpoint!=null&&++matches%32==0&&at<line.Length)CheckPrintParse(checkpoint);
        }
        return tokens;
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
    static int RichCopySliceOffset(MarkdownPlainText.SelectionSourceSlice slice,int position){
        int index=position-slice.Start;
        return slice.SegmentStart+(slice.OffsetMap==null?index:slice.OffsetMap[index]);
    }
    static void AppendRichCopyLabelText(StringBuilder label,string text,int start,int end){
        for(int i=start;i<end;i++){
            char c=text[i];
            if(c=='['||c==']')label.Append('\\');
            label.Append(c);
            if(c=='\\')label.Append(i+1<end?text[++i]:'\\');
        }
    }
    static string RichCopyLinkLabel(string text,MarkdownPlainText.SelectionSourceSlice slice,List<MarkdownLivePreview.InlineToken> tokens,int index,int a,int b){
        var label=new StringBuilder(b-a);
        int at=RichCopySliceOffset(slice,a);
        var parts=new List<RichCopyLinkEdit>();
        for(int i=index+1;i<tokens.Count&&tokens[i].Start<b;i++){
            var child=tokens[i];
            if(child.End<=a)continue;
            if(PrintStyle(child.Kind)!=MarkdownLivePreview.Style.None&&(child.Start<a||child.End>b)){
                if(child.BodyStart>a){
                    int left=RichCopySliceOffset(slice,Math.Max(a,child.Start));
                    parts.Add(new RichCopyLinkEdit {Start=left,Length=RichCopySliceOffset(slice,Math.Min(b,child.BodyStart))-left,Text=""});
                }
                if(child.BodyEnd<b){
                    int right=RichCopySliceOffset(slice,Math.Max(a,child.BodyEnd));
                    parts.Add(new RichCopyLinkEdit {Start=right,Length=RichCopySliceOffset(slice,Math.Min(b,child.End))-right,Text=""});
                }
                continue;
            }
            bool repairedCode=child.Kind==MarkdownLivePreview.InlineTokenKind.Code||
                (child.Kind==MarkdownLivePreview.InlineTokenKind.Html&&child.Tag!=null&&InlineHtml.Code(child.Tag.Name));
            if(repairedCode){
                if((child.Start<a||child.End>b)&&slice.OffsetMap==null)continue;
            }else if(child.Kind==MarkdownLivePreview.InlineTokenKind.Image||child.Kind==MarkdownLivePreview.InlineTokenKind.Math||
                (child.Kind==MarkdownLivePreview.InlineTokenKind.Html&&child.Tag!=null&&child.Tag.Name=="pre")){
                if(child.Start<a||child.End>b)continue;
            }else continue;
            int start=RichCopySliceOffset(slice,Math.Max(a,child.Start));
            int end=RichCopySliceOffset(slice,Math.Min(b,child.End));
            parts.Add(new RichCopyLinkEdit {Start=start,Length=end-start});
        }
        parts.Sort(delegate(RichCopyLinkEdit x,RichCopyLinkEdit y){return x.Start.CompareTo(y.Start);});
        foreach(var part in parts){
            if(part.Start<at)continue;
            AppendRichCopyLabelText(label,text,at,part.Start);
            if(part.Text==null)label.Append(text,part.Start,part.Length);
            at=part.Start+part.Length;
        }
        AppendRichCopyLabelText(label,text,at,RichCopySliceOffset(slice,b));
        return label.ToString();
    }
    static string RichCopySourceLinks(MarkdownPlainText.SelectionSegment seg,ReferenceTable references){
        if(seg.SourceSlices==null||seg.SourceSlices.Count==0||seg.Text==null)return seg.Text;
        var edits=new List<RichCopyLinkEdit>();
        foreach(var slice in seg.SourceSlices){
            int end=slice.Start+slice.Length;
            if(slice.Start==0&&end==slice.Line.Length)continue;
            var tokens=MarkdownLivePreview.InlineTokens(slice.Line,table:slice.Table,references:references);
            for(int i=0;i<tokens.Count;i++){
                var token=tokens[i];
                bool angle=token.Kind==MarkdownLivePreview.InlineTokenKind.Autolink;
                if(!angle&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Link&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Reference)continue;
                if(slice.Start<=token.Start&&end>=token.End)continue;
                int a=Math.Max(slice.Start,token.BodyStart),b=Math.Min(end,token.BodyEnd);
                if(a>=b)continue;
                int from=Math.Max(slice.Start,token.Start),to=Math.Min(end,token.End);
                string body=a!=token.BodyStart||b!=token.BodyEnd?RichCopyLinkLabel(seg.Text,slice,tokens,i,a,b):slice.Line.Substring(a,b-a),replacement;
                if(angle){
                    string target=slice.Line.Substring(token.BodyStart,token.BodyEnd-token.BodyStart);
                    if(target.IndexOf(':')<0)target="mailto:"+target;
                    replacement="["+body+"](<"+target+">)";
                }else if(token.Kind==MarkdownLivePreview.InlineTokenKind.Reference&&token.Destination!=null)
                    replacement="["+body+"]("+MarkdownPlainText.SerializeReferenceTarget(token.Destination)+")";
                else replacement="["+body+slice.Line.Substring(token.BodyEnd,token.End-token.BodyEnd);
                int mappedFrom=RichCopySliceOffset(slice,from),mappedTo=RichCopySliceOffset(slice,to);
                edits.Add(new RichCopyLinkEdit {Start=mappedFrom,Length=mappedTo-mappedFrom,Text=replacement});
            }
        }
        if(edits.Count==0)return seg.Text;
        edits.Sort(delegate(RichCopyLinkEdit a,RichCopyLinkEdit b){return b.Start.CompareTo(a.Start);});
        string result=seg.Text;
        foreach(var edit in edits)result=result.Remove(edit.Start,edit.Length).Insert(edit.Start,edit.Text);
        return result;
    }
    sealed class PrintParseState {
        internal static readonly object ZeroMargin=new Thickness(0),ItemMargin=new Thickness(0,2,0,4);
        internal static readonly object ListMargin=new Thickness(18,2,0,5),FirstHeadingMargin=new Thickness(0,8,0,10),HeadingMargin=new Thickness(0,18,0,10);
        internal static readonly object CellBorder=new Thickness(.5),CellPadding=new Thickness(10,6,10,6);
        internal static readonly object CodeBorder=new Thickness(1),CodePadding=new Thickness(14),BlockMargin=new Thickness(0,6,0,12);
        internal static readonly SolidColorBrush LightBorder=Ui.SolidBrush(255,173,184,198,true);
        internal static readonly object BoldWeight=FontWeights.Bold,StrongWeight=FontWeights.ExtraBold,ItalicStyle=FontStyles.Italic;
        internal static readonly object Left=TextAlignment.Left,Center=TextAlignment.Center,Right=TextAlignment.Right;
        internal readonly PrintStrings Strings;
        internal readonly List<TextElement> RestoreTargets=new List<TextElement>();
        internal bool CodeBackground,PageDefaults;
        internal string Family;
        internal FontFamily BodyFont,InlineFont,CodeFont;
        internal List<LiveCodeHighlight.Token> Tokens;
        internal Func<bool> ShouldYield;
        PrintTaskFaces tasks,quoteTasks;
        internal PrintTaskFaces TaskFaces(bool quoted){
            if(quoted)return quoteTasks??(quoteTasks=new PrintTaskFaces());
            return tasks??(tasks=new PrintTaskFaces());
        }
        internal PrintParseState(int length){Strings=new PrintStrings(length);}
        internal string Slice(string source,int start,int end){return Strings.Slice(source,start,end);}
        ContextMenu codeMenu;
        internal ContextMenu CodeMenu {get{return codeMenu??(codeMenu=new ContextMenu());}}
        object codeSize;
        double codeBase;
        internal object CodeSize(double size){
            if(codeSize==null||codeBase!=size){codeBase=size;codeSize=size*.9;}
            return codeSize;
        }
        List<LiveCodeHighlight.Token> codeTokens;
        string codeLine;
        CodeCommentStyle codeStyle;
        int codeBefore,codeAfter;
        internal List<LiveCodeHighlight.Token> CodeTokens(string line,string language,CodeCommentStyle style,Action checkpoint,ref int depth,out bool complete){
            if(checkpoint!=null)return ScanCodeTokens(line,language,checkpoint,true,ref depth,out complete);
            if(codeLine==line&&codeStyle==style&&codeBefore==depth){
                depth=codeAfter;complete=true;return codeTokens;
            }
            int before=depth;
            var tokens=ScanCodeTokens(line,language,null,true,ref depth,out complete);
            if(complete){codeLine=line;codeStyle=style;codeBefore=before;codeAfter=depth;codeTokens=tokens;}
            return tokens;
        }
        struct InlineInput {
            internal string Source;
            internal bool Strip;
            internal MarkdownPlainText.PreparedInline Part;
        }
        InlineInput[] inputs;
        internal MarkdownPlainText.PreparedInline Prepare(string value,bool strip){
            if(value.Length>MarkdownLivePreview.ParseLimit)
                return MarkdownPlainText.PrepareInlinePart(value,referenceContext,richCopyDocumentLinks,strip);
            if(inputs==null)inputs=new InlineInput[Strings.Capacity];
            int slot=(value.GetHashCode()&Int32.MaxValue)%inputs.Length;
            if(inputs[slot].Strip==strip&&inputs[slot].Source==value)return inputs[slot].Part;
            var part=MarkdownPlainText.PrepareInlinePart(value,referenceContext,richCopyDocumentLinks,strip);
            if(part.Value.Length<=MarkdownLivePreview.ParseLimit)inputs[slot]=new InlineInput {Source=value,Strip=strip,Part=part};
            return part;
        }
        struct InlinePlan {
            internal MarkdownPlainText.InlineKey Key;
            internal List<MarkdownLivePreview.InlineToken> Tokens;
            internal bool SameTargetLayout(string source){
                string old=Key.Source;
                if(old==null||old.Length!=source.Length||source.IndexOf('<')>=0||source.IndexOf('$')>=0)return false;
                int at=0;
                foreach(var token in Tokens){
                    if(token.TargetStart<at||token.Kind!=MarkdownLivePreview.InlineTokenKind.Link&&token.Kind!=MarkdownLivePreview.InlineTokenKind.Image)continue;
                    if(String.CompareOrdinal(source,at,old,at,token.TargetStart-at)!=0)return false;
                    for(int i=token.TargetStart;i<token.TargetEnd;i++){
                        char a=source[i],b=old[i];
                        if(a!=b&&(a>127||b>127||!Char.IsLetterOrDigit(a)||!Char.IsLetterOrDigit(b)))return false;
                    }
                    at=token.TargetEnd;
                }
                return at>0&&String.CompareOrdinal(source,at,old,at,source.Length-at)==0;
            }
        }
        static readonly List<MarkdownLivePreview.InlineToken> noTokens=new List<MarkdownLivePreview.InlineToken>();
        InlinePlan[] plans;
        internal List<MarkdownLivePreview.InlineToken> InlineTokens(string source,int limit){
            if(source.Length>limit)return noTokens;
            if(source.Length>MarkdownLivePreview.ParseLimit)return MarkdownLivePreview.InlineTokens(source,limit:limit);
            bool literal;
            var key=MarkdownPlainText.InlineSource(source,out literal);
            if(literal)return noTokens;
            if(plans==null)plans=new InlinePlan[Strings.Capacity];
            bool linked=source.IndexOf("](",StringComparison.Ordinal)>=0;
            int slot=linked?source.Length%plans.Length:key.Slot(plans.Length);
            if(key.Matches(plans[slot].Key)||linked&&plans[slot].SameTargetLayout(source))return plans[slot].Tokens;
            var tokens=MarkdownLivePreview.InlineTokens(source,limit:limit);
            plans[slot]=new InlinePlan {Key=key,Tokens=tokens};
            return tokens;
        }
        string tableHeader,tableDelimiter;
        MarkdownLivePreview.TableShape tableShape;
        List<int> pipes;
        struct RowPlan {
            internal string Source;
            internal List<MarkdownLivePreview.Cell> Cells;
            internal bool Matches(string line){
                if(Object.ReferenceEquals(Source,line))return true;
                if(Source==null||Source.Length!=line.Length)return false;
                for(int i=0;i<line.Length;i++)
                    if(Source[i]!=line[i]&&(!Char.IsLetterOrDigit(Source[i])||!Char.IsLetterOrDigit(line[i])))return false;
                return true;
            }
        }
        RowPlan[] rows;
        internal bool TableShape(string header,string delimiter,out MarkdownLivePreview.TableShape shape){
            if(header==tableHeader&&delimiter==tableDelimiter){shape=tableShape;return shape!=null;}
            tableHeader=header;tableDelimiter=delimiter;
            bool valid=MarkdownLivePreview.TryTableShape(header,delimiter,out shape);
            tableShape=shape;return valid;
        }
        internal List<MarkdownLivePreview.Cell> Cells(string line){
            if(rows==null)rows=new RowPlan[Strings.Capacity];
            int slot=line.Length%rows.Length;
            if(rows[slot].Matches(line))return rows[slot].Cells;
            if(pipes==null)pipes=new List<int>();
            var cells=MarkdownLivePreview.SplitCells(line,pipes,null);
            rows[slot]=new RowPlan {Source=line,Cells=cells};
            return cells;
        }
        object[] headingSizes;
        double headingBase;
        internal void Heading(Paragraph paragraph,double size,int level){
            if(headingSizes==null||headingBase!=size){headingSizes=new object[6];headingBase=size;}
            object scaled=headingSizes[level-1];
            if(scaled==null)headingSizes[level-1]=scaled=size*HeadingScale(level);
            paragraph.SetValue(TextElement.FontSizeProperty,scaled);
            paragraph.SetValue(TextElement.FontWeightProperty,BoldWeight);
        }
        readonly Dictionary<int,SolidColorBrush> inks=new Dictionary<int,SolidColorBrush>();
        internal SolidColorBrush Ink(Color color){return Ink(color.A,color.R,color.G,color.B);}
        internal SolidColorBrush Ink(byte a,byte r,byte g,byte b){
            int key=(a<<24)|(r<<16)|(g<<8)|b;
            SolidColorBrush ink;
            if(!inks.TryGetValue(key,out ink)){
                ink=Ui.SolidBrush(a,r,g,b,true);inks.Add(key,ink);
            }
            return ink;
        }
        FontFamily numberFamily;
        double numberSize,numberSlot;
        System.Globalization.CultureInfo numberCulture;
        internal double NumberSlot(FontFamily family,double size){
            var culture=System.Globalization.CultureInfo.CurrentCulture;
            if(!Object.ReferenceEquals(numberFamily,family)||numberSize!=size||numberCulture!=culture){
                numberSlot=MarkdownLivePreview.NumberSlot(family,size);
                numberFamily=family;numberSize=size;numberCulture=culture;
            }
            return numberSlot;
        }
    }
    [ThreadStatic] static PrintParseState printState;
    static bool PrintMode {get{return printState!=null&&!RichCopy;}}
    [ThreadStatic] static Action printParseCheckpoint;
    [ThreadStatic] static PrintImageBatch printParseImages;
    internal sealed class PrintStrings {
        internal readonly int Capacity;
        string[] entries;
        internal PrintStrings(int length){Capacity=Math.Max(1,(int)Math.Sqrt(length));}
        internal string Slice(string source,int start,int end){
            int length=end-start;
            if(length==0)return "";
            if(length==source.Length)return source;
            if(entries==null)entries=new string[Capacity];
            int slot=new MarkdownPlainText.InlineKey(source,start,end,start).Slot(entries.Length);
            string cached=entries[slot];
            if(cached!=null&&cached.Length==length&&String.CompareOrdinal(source,start,cached,0,length)==0)return cached;
            return entries[slot]=source.Substring(start,length);
        }
    }
    internal static int PrintLineEnd(string text,int start,out int next){
        int end=start;
        while(end<text.Length&&text[end]!='\r'&&text[end]!='\n')end++;
        next=end+1;
        if(next<text.Length&&text[end]=='\r'&&text[next]=='\n')next++;
        return end;
    }
    internal static string[] SplitPrintLines(string text){
        bool definitions;
        return SplitPrintLines(text,out definitions);
    }
    static string[] SplitPrintLines(string text,out bool definitions,Action checkpoint=null){
        var strings=PrintMode?printState.Strings:new PrintStrings(text.Length);
        int count=0,next;
        definitions=false;
        if(checkpoint==null){
            for(int start=0;start<=text.Length;start=next){PrintLineEnd(text,start,out next);count++;}
        }
        var lines=new string[checkpoint==null?count:strings.Capacity];
        List<string[]> chunks=null;
        int index=0;
        for(int start=0;start<=text.Length;start=next){
            int end=PrintLineEnd(text,start,out next);
            string line=strings.Slice(text,start,end);
            if(!definitions&&line.IndexOf("]:",StringComparison.Ordinal)>=0)definitions=true;
            if(index==lines.Length){
                if(chunks==null)chunks=new List<string[]>();
                chunks.Add(lines);lines=new string[lines.Length];index=0;
            }
            lines[index++]=line;
            if(checkpoint!=null)CheckPrintParse(checkpoint);
        }
        if(chunks==null&&index==lines.Length)return lines;
        int filled=chunks==null?0:chunks.Count*lines.Length;
        var result=new string[filled+index];
        if(chunks!=null)for(int i=0;i<chunks.Count;i++)Array.Copy(chunks[i],0,result,i*lines.Length,lines.Length);
        Array.Copy(lines,0,result,filled,index);
        return result;
    }
    internal static FlowDocument ParseForPrint(string text,double size,string family,Brush foreground,string file,string imageLabel,Action checkpoint,PrintImageBatch images=null,Func<bool> shouldYield=null){
        bool restore;
        return ParsePrintPage(text,size,family,foreground,file,imageLabel,checkpoint,images,shouldYield,out restore,false);
    }
    internal static FlowDocument ParsePrintPage(string text,double size,string family,Brush foreground,string file,string imageLabel,Action checkpoint,PrintImageBatch images,Func<bool> shouldYield,out bool restore,bool finish=true){
        var previous=printParseCheckpoint;var previousImages=printParseImages;var previousState=printState;var references=referenceContext;
        printParseCheckpoint=checkpoint;printParseImages=images;
        try{
            restore=true;
            if(RichCopy){
                var richDocument=Parse(text,size,family,foreground,false,file,imageLabel);
                if(finish)MainWindow.SetPrintDefaults(richDocument);
                return richDocument;
            }
            printState=new PrintParseState(text.Length) {Family=family,BodyFont=new FontFamily(family),ShouldYield=shouldYield,PageDefaults=finish};
            printState.CodeBackground=!IsInlineCodeFont(printState.BodyFont);
            bool definitions;
            string[] lines=SplitPrintLines(text,out definitions,shouldYield!=null&&references==null?checkpoint:null);
            if(references==null){
                referenceContext=new ReferenceContext {Family=family};
                if(definitions){
                    int frontMatter=skipFrontMatter?0:MarkdownLivePreview.FrontMatterEnd(lines);
                    referenceContext.Scan(lines,frontMatter,checkpoint==null?(Action)null:delegate{CheckPrintParse(checkpoint);});
                }else if(checkpoint!=null&&shouldYield==null){
                    for(int i=0;i<lines.Length;i++)CheckPrintParse(checkpoint);
                }
            }
            var document=ParseCore(text,size,family,foreground,false,file,imageLabel,lines);
            restore=printState.RestoreTargets.Count!=0;
            if(restore||!finish)InlineCodeBackground.TrackPrintTargets(document,printState.RestoreTargets);
            return document;
        }finally{referenceContext=references;printState=previousState;printParseCheckpoint=previous;printParseImages=previousImages;}
    }
    static void CheckPrintParse(Action checkpoint){
        var state=printState;
        if(PrintMode&&state.ShouldYield!=null&&!state.ShouldYield())return;
        var references=referenceContext;var documentLinks=richCopyDocumentLinks;var images=printParseImages;int coreDepth=parseCoreDepth,quotes=quoteDepth,lineOffset=parseLineOffset,htmlLists=htmlListDepth;bool rich=RichCopy,skip=skipFrontMatter;var mermaidScope=MermaidOutput.SuspendDocument();
        referenceContext=null;richCopyDocumentLinks=null;parseCoreDepth=0;parseLineOffset=0;quoteDepth=0;htmlListDepth=0;RichCopy=false;skipFrontMatter=false;printParseCheckpoint=null;printParseImages=null;printState=null;
        try{checkpoint();}
        finally{MermaidOutput.ResumeDocument(mermaidScope);referenceContext=references;richCopyDocumentLinks=documentLinks;parseCoreDepth=coreDepth;parseLineOffset=lineOffset;quoteDepth=quotes;htmlListDepth=htmlLists;RichCopy=rich;skipFrontMatter=skip;printParseCheckpoint=checkpoint;printParseImages=images;printState=state;}
    }
    static FlowDocument ParseCore(string text,double size,string family,Brush foreground,bool dark,string file,string imageLabel,string[] printLines=null) {
        MermaidOutput.BeginDocument();bool frontMatterRoot=parseCoreDepth++==0;int previousHtmlListDepth=htmlListDepth;if(frontMatterRoot)htmlListDepth=0;try{
        bool print=PrintMode;
        var doc=new FlowDocument {FontFamily=print&&family==printState.Family?printState.BodyFont:new FontFamily(family),FontSize=size,Foreground=foreground,ColumnWidth=100000};
        if(print&&printLines!=null&&printState.PageDefaults)MainWindow.SetPrintDefaults(doc);
        else doc.PagePadding=new Thickness(18,24,0,24);
        if(print)doc.LineHeight=Double.NaN;
        string[] lines=print?(printLines??SplitPrintLines(text)):text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var roots=ParseBlocks(doc,text,lines,size,family,foreground,dark,file,imageLabel,print,frontMatterRoot);
        var blocks=doc.Blocks;
        if(print&&printParseCheckpoint==null)blocks.AddRange(roots);
        else foreach(Block block in roots)blocks.Add(block);
        return doc;
        }finally{htmlListDepth=previousHtmlListDepth;parseCoreDepth--;MermaidOutput.EndDocument();}
    }
    static IEnumerable<Block> ParseBlocks(FlowDocument doc,string text,string[] lines,double size,string family,Brush foreground,bool dark,string file,string imageLabel,bool print,bool frontMatterRoot){
        List<MarkdownLivePreview.TocEntry> tocEntries=null;
        var checkpoint=printParseCheckpoint;
        Action checkRange=checkpoint==null?null:(Action)delegate{CheckPrintParse(checkpoint);};
        int frontMatter=frontMatterRoot&&!skipFrontMatter?MarkdownLivePreview.FrontMatterEnd(lines):0;
        int stepped=frontMatter-1;
        var blockState=new MarkdownLivePreview.BlockState();
        var printLists=print?new PrintLists(doc):null;
        var listItems=print?null:new Dictionary<Block,ParsedListItem>();
        var listOwners=print?null:new Dictionary<Block,MarkdownLivePreview.ListState>();
        Action<Block,MarkdownLivePreview.ListState,int,int,string> addHtml=delegate(Block block,MarkdownLivePreview.ListState owner,int first,int last,string kind){
            if(print){printLists.Target(owner).Add(block);return;}
            if(kind==null)doc.Blocks.Add(block);
            else Add(doc,block,lines,first,last,kind);
            if(owner!=null)listOwners[block]=owner;
        };
        for(int i=frontMatter;i<lines.Length;i++) {
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            if(i%500==0)Stage("parse-lines",i);int start=i;string line=lines[i];
            if(stepped+1<i)blockState=MarkdownLivePreview.AdvanceBlocks(lines,stepped+1,i-1,frontMatter,blockState);
            if(print&&htmlListDepth==0&&line.Length<=MarkdownLivePreview.ParseLimit&&(line.Length==0||Char.IsLetter(line[0]))&&
                blockState.Equals(new MarkdownLivePreview.BlockState {Setext=blockState.Setext})&&
                (line.Length==0||line.IndexOf('|')<0&&
                (i+1==lines.Length||MarkdownLivePreview.ReadSetextUnderlineLevel(lines[i+1])==0))){
                blockState.Setext=line.Length!=0;stepped=i;
                var paragraph=printLists.RootParagraph();
                yield return paragraph;
                if(line.Length!=0)FillParagraph(paragraph,line,size,dark,file,imageLabel,true);
                continue;
            }
            MarkdownLivePreview.LineBlockInfo blockInfo;
            blockState=MarkdownLivePreview.StepOutputBlock(lines,i,frontMatter,blockState,out blockInfo);
            stepped=i;
            if(print&&htmlListDepth==0&&!blockInfo.IsVerbatim&&!blockInfo.InTable&&blockInfo.Kind==MarkdownLivePreview.LineBlockKind.None){
                if(line.Length==0){
                    yield return printLists.RootParagraph(null,blockInfo.After.List);
                    continue;
                }
                if(Char.IsLetter(line[0])&&(!blockInfo.After.Setext||i+1==lines.Length||MarkdownLivePreview.ReadSetextUnderlineLevel(lines[i+1])==0)){
                    printLists.Text(line,blockInfo.After.List,size,dark,file,imageLabel);
                    continue;
                }
            }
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
                if(picture!=null){picture.HorizontalAlignment=HorizontalAlignment.Center;mathBlock=new BlockUIContainer(picture){Margin=new Thickness(0,8,0,12)};if(print)printState.RestoreTargets.Add(mathBlock);}
                else{
                    var literal=new Paragraph(new Run(String.Join("\n",lines,start,mathLast-start+1))){TextAlignment=TextAlignment.Center,LineHeight=Double.NaN,Margin=new Thickness(0,8,0,12)};
                    if(RichCopy)RichCopyLineBreaks(literal);
                    mathBlock=literal;
                }
                if(print)printLists.Target(blockInfo.After.List).Add(mathBlock);
                else{Add(doc,mathBlock,lines,start,mathLast,"math");if(blockInfo.After.List!=null)listOwners[mathBlock]=blockInfo.After.List;}
                i=mathLast;continue;
            }
            MarkdownLivePreview.OutputCodeRange code;
            MarkdownLivePreview.BlockState afterCode;
            if(MarkdownLivePreview.TryOutputCodeRange(lines,i,frontMatter,blockInfo,out code,out afterCode,checkRange)){
                blockState=afterCode;stepped=i=code.Last;
                string body=print&&!code.Start.Single&&code.BodyEnd==code.BodyFirst+1?lines[code.BodyFirst]:code.Body(lines);
                if(!code.Start.Fence){addHtml(HtmlCodeParagraph(body,size,dark),blockInfo.After.List,start,i,code.Start.Single?"html:pre":"htmlpre");continue;}
                string language=code.Info??"";
                if(!RichCopy&&MermaidOutput.IsMermaidInfo(language)){
                    FrameworkElement picture=MermaidOutput.CreatePicture(body,family,size,dark);
                    if(picture!=null){
                        picture.HorizontalAlignment=HorizontalAlignment.Center;var diagram=new BlockUIContainer(picture){Margin=new Thickness(0,8,0,12)};
                        if(print){printState.RestoreTargets.Add(diagram);printLists.Target(blockInfo.After.List).Add(diagram);}
                        else{Add(doc,diagram,lines,start,i,"mermaid");if(blockInfo.After.List!=null)listOwners[diagram]=blockInfo.After.List;}
                        continue;
                    }
                }
                if(print)CodeParagraph(body,size,dark,language,printLists.Target(blockInfo.After.List),lines,code.BodyFirst,code.BodyEnd);
                else{
                    var codeBlock=CodeParagraph(body,size,dark,language);Add(doc,codeBlock,lines,start,i,"code:"+language);
                    if(blockInfo.After.List!=null)listOwners[codeBlock]=blockInfo.After.List;
                }
                continue;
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
                bool canAttach=firstBlockPara!=null&&!(firstBlockPara is PrintCodeParagraph)&&!firstBlockPara.Resources.Contains("HtmlLi")&&!firstBlockPara.Resources.Contains("HtmlCode");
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
                    if(quoteDepth<MarkdownLivePreview.MaxQuoteMarkers){var quoteBlock=QuoteSection(htmlInner,size,family,foreground,dark,file,imageLabel,true,true);quoteBlock.Resources["HtmlListContainer"]=true;addHtml(quoteBlock,blockInfo.After.List,start,htmlClose,"htmlquote");}
                    else addHtml(Para(htmlInner,size,dark,file,imageLabel),blockInfo.After.List,start,htmlClose,"htmlquote");
                    i=htmlClose;continue;
                }
                if(parseCoreDepth>=MaxParseDepth){
                    addHtml(Para(htmlInner,size,dark,file,imageLabel),blockInfo.After.List,start,htmlClose,"html");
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
                    addHtml(group,blockInfo.After.List,start,htmlClose,htmlAlign!=0?"htmlalign":htmlHeadingLevel>0?"htmlheading":"htmldetails");
                }else while(htmlChild.Blocks.FirstBlock!=null){
                    Block moved=htmlChild.Blocks.FirstBlock;
                    htmlChild.Blocks.Remove(moved);
                    addHtml(moved,blockInfo.After.List,start,htmlClose,null);
                }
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
                addHtml(htmlParagraph,blockInfo.After.List,start,i,"html:"+htmlName);
                continue;
            }
            if(quoteDepth==0&&blockInfo.InHtmlTable&&blockInfo.Before.HtmlTable==0){
                int htmlTableClose=i+blockInfo.After.HtmlTable;
                string htmlTableSource=HtmlTableModel.JoinSource(lines,i,htmlTableClose);
                HtmlTableModel htmlTable=htmlTableSource!=null?HtmlTableModel.Parse(htmlTableSource):null;
                if(htmlTable!=null){
                    var owner=MarkdownLivePreview.OutputTableOwner(blockInfo);
                    AddHtmlTable(doc,htmlTable,lines,start,htmlTableClose,size,dark,print?printLists.Target(owner):null);
                    if(!print){
                        Block table=doc.Blocks.LastBlock;
                        listOwners[table]=owner;
                        if(htmlTable.Caption!=null&&htmlTable.Caption.Length>0)listOwners[table.PreviousBlock]=owner;
                    }
                    i=htmlTableClose;continue;
                }
            }
            if(MarkdownPlainText.BlankLine(line)){
                if(print){
                    int columns=0;
                    foreach(char c in line)columns+=c=='\t'?4:1;
                    yield return printLists.RootParagraph(columns==0?PrintParseState.ZeroMargin:new Thickness(columns*size*.5,0,0,0),blockInfo.After.List);
                    continue;
                }
                var blank=Para("",size,dark,file,imageLabel);int indent=line.Replace("\t","    ").Length;
                if(indent>0)blank.Margin=new Thickness(indent*size*.5,0,0,0);
                Add(doc,blank,lines,start,i,indent>0?"unlisted-indent:"+indent:"blank");
                if(blockInfo.After.List!=null)listOwners[blank]=blockInfo.After.List;continue;
            }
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
            if(i+1<lines.Length&&blockInfo.After.TableHeader&&(print?printState.TableShape(line,lines[i+1],out shape):MarkdownLivePreview.TryTableShape(line,lines[i+1],out shape))) {
                var table=NewTable(print?printLists.Target(MarkdownLivePreview.OutputTableOwner(blockInfo)):null);
                var group=new TableRowGroup();table.RowGroups.Add(group);
                int columns=TableRowFromSource(table,group,line,0,true,shape.Alignments,size,dark,file,imageLabel,shape.HeaderCells);
                MarkdownLivePreview.LineBlockInfo rowBlock;
                blockState=MarkdownLivePreview.StepOutputBlock(lines,++i,frontMatter,blockState,out rowBlock);stepped=i;
                while(i+1<lines.Length&&!MarkdownPlainText.BlankLine(lines[i+1])){
                    if(checkpoint!=null)CheckPrintParse(checkpoint);
                    var nextState=MarkdownLivePreview.StepOutputBlock(lines,i+1,frontMatter,blockState,out rowBlock);
                    if(!MarkdownLivePreview.IsTableRowStateAt(rowBlock))break;
                    i++;stepped=i;blockState=nextState;
                    TableRowFromSource(table,group,lines[i],columns,false,shape.Alignments,size,dark,file,imageLabel);
                }
                if(print)table.EndInit();
                else{Add(doc,table,lines,start,i,"table");listOwners[table]=MarkdownLivePreview.OutputTableOwner(blockInfo);}
                continue;
            }
            MarkdownLivePreview.HeadingRange heading;
            MarkdownLivePreview.LineBlockInfo underline;
            bool hasHeading=MarkdownLivePreview.TryOutputHeading(lines,i,frontMatter,blockInfo,out heading,out underline);
            MarkdownLivePreview.ListPrefix prefix;
            bool isItem=MarkdownLivePreview.TryOutputListItem(line,blockInfo,out prefix);
            if(hasHeading&&!isItem){
                var headingOwner=MarkdownLivePreview.OutputHeadingOwner(blockInfo,underline);
                string headingBody=print?printState.Slice(line,heading.BodyStart,heading.BodyEnd):heading.Body(line);
                Paragraph p;
                if(print&&headingOwner==null){
                    p=printLists.RootParagraph(heading.Level==1?PrintParseState.FirstHeadingMargin:PrintParseState.HeadingMargin);
                    printState.Heading(p,size,heading.Level);
                    yield return p;
                    FillParagraph(p,headingBody,size,dark,file,imageLabel,heading.BodyEnd==line.Length);
                }else p=Para(headingBody,size,dark,file,imageLabel,heading.BodyEnd==line.Length,printTarget:print?printLists.Target(headingOwner):null,printHeading:heading.Level);
                if(!print){p.FontSize=size*HeadingScale(heading.Level);p.FontWeight=FontWeights.Bold;p.LineHeight=Double.NaN;}
                if(headingOwner!=null){
                    if(!print)listOwners[p]=headingOwner;
                    int lead=underline.StateKnown?heading.BodyStart:heading.OpenStart;
                    if(lead>0)InsertFirst(p,new Run(line.Substring(0,lead)));
                }else if(!print)p.Margin=new Thickness(0,heading.Level==1?8:18,0,10);
                if(underline.StateKnown){blockState=underline.After;stepped=++i;}
                if(!print)Add(doc,p,lines,start,i,"h:"+heading.Level);
                continue;
            }
            if(MarkdownLivePreview.IsOutputThematicBreak(line,blockInfo)){if(RichCopy){Add(doc,RichCopyRule(dark),lines,start,i,"rule");continue;}Add(doc,new BlockUIContainer(new System.Windows.Controls.Border {Height=1,Background=dark?Brush(110,118,130):Brush(220,222,226),Margin=new Thickness(0,10,0,10)}),lines,start,i,"rule");continue;}
            var quote=MarkdownLivePreview.QuoteMarkers(line,quoteDepth);
            if(quote.Depth>0){
                var itemOwner=MarkdownLivePreview.ItemQuoteOwnerAt(blockInfo);
                string body=MarkdownLivePreview.CollectQuoteRun(lines,frontMatter,quoteDepth,itemOwner,line.Substring(quote.FirstBodyStart),false,ref i,ref blockState,
                    checkRange);
                stepped=i;
                bool alert;
                var section=QuoteSection(body,size,family,foreground,dark,file,imageLabel,true,false,out alert);
                if(print)printLists.Quote(section,itemOwner,alert,start,i);
                else{
                    if(itemOwner!=null)listOwners[section]=itemOwner;
                    Add(doc,section,lines,start,i,"quote");
                }
                continue;
            }
            if(isItem){
                string rawPrefix=print?null:line.Substring(0,prefix.Body);
                bool checkedBox=prefix.Checked;
                bool? printTask=print&&prefix.Task?(bool?)checkedBox:null;
                var itemTarget=print?printLists.StartItem(prefix,blockInfo.After.List):null;
                Block itemBlock;
                if(hasHeading){
                    var p=Para(print?printState.Slice(line,heading.BodyStart,heading.BodyEnd):heading.Body(line),size,dark,file,imageLabel,heading.BodyEnd==line.Length,printTarget:itemTarget,printMargin:print?PrintParseState.ItemMargin:null,printHeading:heading.Level,printTask:printTask);
                    if(!print)StyleHeading(p,size,heading.Level);
                    if(!print&&prefix.Task)AddTaskBox(p,checkedBox);
                    itemBlock=p;
                }else{
                    string body=print?printState.Slice(line,prefix.Body,line.Length):line.Substring(prefix.Body);
                    var itemQuote=MarkdownLivePreview.QuoteMarkers(body,quoteDepth);
                    if(itemQuote.Depth>0){
                        string quoted=MarkdownLivePreview.CollectQuoteRun(lines,frontMatter,quoteDepth,MarkdownLivePreview.ItemQuoteOwnerAt(blockInfo),
                            body.Substring(itemQuote.FirstBodyStart),true,ref i,ref blockState,checkRange);
                        stepped=i;
                        var section=QuoteSection(quoted,size,family,foreground,dark,file,imageLabel);
                        if(prefix.Task){
                            Block first=section.Blocks.FirstBlock;
                            while(first is Section)first=((Section)first).Blocks.FirstBlock;
                            var paragraph=first as Paragraph;
                            if(paragraph==null){
                                paragraph=new Paragraph();
                                if(section.Blocks.FirstBlock==null)section.Blocks.Add(paragraph);
                                else section.Blocks.InsertBefore(section.Blocks.FirstBlock,paragraph);
                            }
                            AddTaskBox(paragraph,checkedBox,QuoteTaskBoxWidth);
                        }
                        if(print){section.SetValue(Block.MarginProperty,PrintParseState.ItemMargin);itemTarget.Add(section);}
                        itemBlock=section;
                    }else{
                        var p=Para(body,size,dark,file,imageLabel,printTarget:itemTarget,printMargin:print?PrintParseState.ItemMargin:null,printTask:printTask);
                        if(!print){
                            if(prefix.Task)AddTaskBox(p,checkedBox);
                            else InsertFirst(p,new Run(prefix.Ordered?rawPrefix:"•  "){Tag="marker"});
                            p.Margin=new Thickness(12+Math.Min(100,prefix.Start*5),2,0,4);
                        }
                        itemBlock=p;
                    }
                }
                if(print)continue;
                listItems.Add(itemBlock,new ParsedListItem {Prefix=prefix,Item=blockInfo.After.List});
                Add(doc,itemBlock,lines,start,i,(itemBlock is Section?"listquote:":"list:")+rawPrefix);continue;
            }
            if(print){printLists.Text(line,blockInfo.After.List,size,dark,file,imageLabel);continue;}
            var continuationPara=Para(line,size,dark,file,imageLabel);
            if(blockInfo.After.List!=null)listOwners[continuationPara]=blockInfo.After.List;
            Add(doc,continuationPara,lines,start,i,"");
        }
        Stage("nest-start",lines.Length);
        if(print)printLists.FinishQuotes(lines,size,family,foreground,dark,file,imageLabel);
        else NestLists(doc,listItems,listOwners,new ParseContext {Size=size,Family=family,Foreground=foreground,Dark=dark,File=file,ImageLabel=imageLabel});
        Stage("parse-complete",lines.Length);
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
    static double ListSlot(System.Windows.Documents.List list){
        if(list.MarkerStyle!=TextMarkerStyle.Decimal)return 18;
        return PrintMode?printState.NumberSlot(list.FontFamily,list.FontSize):MarkdownLivePreview.NumberSlot(list.FontFamily,list.FontSize);
    }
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
    sealed class PrintList : System.Windows.Documents.List {
        static PrintList(){
            var type=typeof(PrintList);
            MarginProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.ListMargin));
            PaddingProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.ZeroMargin));
            MarkerStyleProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(TextMarkerStyle.None));
        }
    }
    sealed class ListLevel {internal MarkdownLivePreview.ListState Item;internal System.Windows.Documents.List List;internal ListItem Last;internal ListItemCollection Entries;}
    sealed class PrintLists {
        readonly FlowDocument document;
        readonly BlockCollection root;
        readonly List<ListLevel> levels=new List<ListLevel>();
        readonly List<Block> pending=new List<Block>();
        struct Join {
            internal ListItem Item;
            internal Section Previous,Incoming;
            internal int First,Last;
            internal bool Alert;
        }
        List<Join> joins;
        HashSet<Section> quotes;
        internal PrintLists(FlowDocument document){this.document=document;root=document.Blocks;}
        void CheckTail(){
            if(levels.Count==0)return;
            Block tail=pending.Count==0?levels[0].List:pending[pending.Count-1];
            if(root.LastBlock!=tail){levels.Clear();pending.Clear();}
        }
        void FlushBlanks(){
            if(pending.Count>0)AttachListBlanks(document,pending,levels[levels.Count-1].Last,null);
        }
        internal BlockCollection StartItem(MarkdownLivePreview.ListPrefix prefix,MarkdownLivePreview.ListState item){
            CheckTail();FlushBlanks();
            while(levels.Count>0&&levels[levels.Count-1].Item!=item.Parent&&
                !MarkdownLivePreview.OutputListSiblings(levels[levels.Count-1].Item,item))levels.RemoveAt(levels.Count-1);
            ListLevel level=levels.Count==0?null:levels[levels.Count-1];
            if(level==null||!MarkdownLivePreview.OutputListSiblings(level.Item,item)){
                var list=new PrintList();
                if(!prefix.Task)list.MarkerStyle=prefix.Ordered?TextMarkerStyle.Decimal:TextMarkerStyle.Disc;
                if(prefix.Ordered&&item.Number!=list.StartIndex)list.StartIndex=item.Number;
                if(level==null)root.Add(list);else level.Last.Blocks.Add(list);
                if(level!=null||prefix.Ordered)SetListIndent(list);
                level=new ListLevel {List=list,Entries=list.ListItems};levels.Add(level);
            }
            level.Item=item;
            var entry=new ListItem();
            if(prefix.Task)entry.Tag=prefix.Checked?"task:x":"task: ";
            level.Entries.Add(entry);level.Last=entry;
            return entry.Blocks;
        }
        ListItem Parent(MarkdownLivePreview.ListState owner,bool blank=false){
            if(owner==null){
                if(levels.Count!=0){levels.Clear();pending.Clear();}
                return null;
            }
            CheckTail();
            int keep=levels.Count-1;
            while(keep>=0&&levels[keep].Item!=owner)keep--;
            if(keep<0){levels.Clear();pending.Clear();return null;}
            if(!blank)FlushBlanks();
            if(keep+1<levels.Count)levels.RemoveRange(keep+1,levels.Count-keep-1);
            return levels[keep].Last;
        }
        internal BlockCollection Target(MarkdownLivePreview.ListState owner){
            var item=Parent(owner);
            return item==null?root:item.Blocks;
        }
        internal void Text(string line,MarkdownLivePreview.ListState owner,double size,bool dark,string file,string imageLabel){
            var item=Parent(owner);
            Para(line,size,dark,file,imageLabel,printTarget:item==null?root:item.Blocks,printMargin:item==null?null:PrintParseState.ItemMargin);
        }
        internal Paragraph RootParagraph(object margin=null,MarkdownLivePreview.ListState blankOwner=null){
            var paragraph=NewParagraph(margin);
            if(Parent(blankOwner,true)!=null)pending.Add(paragraph);
            return paragraph;
        }
        internal void Quote(Section section,MarkdownLivePreview.ListState owner,bool alert,int first,int last){
            bool canJoin=pending.Count==0&&levels.Count>0&&levels[levels.Count-1].Item==owner;
            var item=Parent(owner);
            if(item==null){root.Add(section);return;}
            var previous=canJoin?item.Blocks.LastBlock as Section:null;
            if(previous==null||quotes==null||!quotes.Contains(previous)){
                section.SetValue(Block.MarginProperty,PrintParseState.ItemMargin);
                item.Blocks.Add(section);
                if(quotes==null)quotes=new HashSet<Section>();
                quotes.Add(section);
                return;
            }
            if(joins==null)joins=new List<Join>();
            joins.Add(new Join {Item=item,Previous=previous,Incoming=section,First=first,Last=last,Alert=alert});
        }
        internal void FinishQuotes(string[] lines,double size,string family,Brush foreground,bool dark,string file,string imageLabel){
            if(joins==null)return;
            foreach(var join in joins){
                if(printParseCheckpoint!=null)CheckPrintParse(printParseCheckpoint);
                var incoming=join.Incoming;
                if(join.Alert){
                    string raw=String.Join("\n",lines,join.First,join.Last-join.First+1);
                    incoming=QuoteSection(QuoteBodyOf(TrimListQuote(raw)),size,family,foreground,dark,file,imageLabel,false);
                }
                JoinQuoteBlocks(join.Item,join.Previous,incoming);
            }
        }
    }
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
            originals[levels[0].List].Add(meta.Original);
            document.Blocks.Remove(block);
            var paragraph=block as Paragraph;
            if(!prefix.Task&&paragraph!=null&&paragraph.Inlines.FirstInline!=null&&Object.Equals(paragraph.Inlines.FirstInline.Tag,"marker"))paragraph.Inlines.Remove(paragraph.Inlines.FirstInline);
            block.Margin=new Thickness(0,2,0,4);
            string itemOriginal=meta.Original.Substring(prefix.Body);
            MarkdownWriter.Track(block,paragraph==null?"quote":"",paragraph==null?TrimListQuote(itemOriginal):itemOriginal);
            var listItem=new ListItem();listItem.Blocks.Add(block);if(prefix.Task)listItem.Tag=prefix.Checked?"task:x":"task: ";
            level.List.ListItems.Add(listItem);level.Last=listItem;
        }
        foreach(var original in originals)MarkdownWriter.Track(original.Key,"listblock",String.Join("\n",original.Value));
    }
    static void AttachListBlanks(FlowDocument document,List<Block> pending,ListItem item,List<string> original){
        foreach(Block blank in pending){document.Blocks.Remove(blank);item.Blocks.Add(blank);if(original!=null)original.Add(((BlockMeta)blank.Tag).Original);}
        pending.Clear();
    }
    static string TrimListQuote(string original){
        var trimmed=new StringBuilder();bool firstLine=true;
        foreach(string quoteLine in original.Split('\n')){if(!firstLine)trimmed.Append('\n');firstLine=false;trimmed.Append(quoteLine.TrimStart(' ','\t'));}
        return trimmed.ToString();
    }
    static void JoinQuoteBlocks(ListItem target,Section joined,Section incoming){
        string taskTag=target.Tag as string;bool task=taskTag!=null&&taskTag.StartsWith("task:");
        while(incoming.Blocks.FirstBlock!=null){Block moved=incoming.Blocks.FirstBlock;incoming.Blocks.Remove(moved);if(task)moved.Margin=new Thickness(moved.Margin.Left+QuoteTaskBoxWidth+QuoteTaskBoxGap,moved.Margin.Top,moved.Margin.Right,moved.Margin.Bottom);joined.Blocks.Add(moved);}
    }
    static void AppendListQuote(ListItem target,Section section,BlockMeta meta,bool canJoin,ParseContext context){
        string trimmed=TrimListQuote(meta.Original);
        Section joined=canJoin?target.Blocks.LastBlock as Section:null;
        BlockMeta joinedMeta=joined==null?null:joined.Tag as BlockMeta;
        if(joinedMeta==null||joinedMeta.Kind!="quote")joined=null;
        if(joined!=null){
            Section incoming=section;
            var incomingTitle=section.Blocks.FirstBlock as Paragraph;var incomingMeta=incomingTitle==null?null:incomingTitle.Tag as BlockMeta;
            if(incomingMeta!=null&&incomingMeta.Kind.StartsWith("alert:")&&context!=null)incoming=QuoteSection(QuoteBodyOf(trimmed),context.Size,context.Family,context.Foreground,context.Dark,context.File,context.ImageLabel,false);
            JoinQuoteBlocks(target,joined,incoming);
            MarkdownWriter.Track(joined,"quote",joinedMeta.Original+"\n"+trimmed);
        }else{
            section.Margin=new Thickness(0,2,0,4);
            MarkdownWriter.Track(section,"quote",trimmed);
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
    static void Add(FlowDocument doc,Block block,string[] lines,int from,int to,string kind){
        if(PrintMode){doc.Blocks.Add(block);return;}
        MarkHistoryReferences(block);doc.Blocks.Add(block);MarkdownWriter.Track(block,kind,String.Join("\n",lines,from,Math.Min(to,lines.Length-1)-from+1));
    }
    static readonly DependencyProperty historyGlobalReferencesProperty=DependencyProperty.RegisterAttached("HistoryGlobalReferences",typeof(bool),typeof(Markdown),new PropertyMetadata(false));
    internal static bool HistoryHasGlobalReferences(Block block){return (bool)block.GetValue(historyGlobalReferencesProperty);}
    static void MarkHistoryReferences(FrameworkContentElement element){if(referenceContext!=null&&(referenceContext.Links.Count>0||referenceContext.Notes.Count>0))element.SetValue(historyGlobalReferencesProperty,true);}
    const double QuoteTaskBoxWidth=16;
    const double QuoteTaskBoxGap=6;
    const string TaskTipText="체크/해제 | 저장 필요";
    sealed class PrintTaskFaces {
        VisualBrush marked,empty;
        internal VisualBrush Get(CheckBox task){
            bool done=task.IsChecked==true;
            var face=done?marked:empty;
            if(face!=null)return face;
            var model=new CheckBox {Style=null,IsChecked=done,IsHitTestVisible=false,Focusable=false,Width=task.Width,VerticalAlignment=VerticalAlignment.Center};
            model.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            var bounds=new Rect(model.DesiredSize);
            model.Arrange(bounds);
            face=new VisualBrush {AutoLayoutContent=false,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds,Visual=model};
            if(done)marked=face;else empty=face;
            return face;
        }
    }
    sealed class PrintTaskCheckBox : CheckBox {
        readonly PrintTaskFaces faces;
        static PrintTaskCheckBox(){
            var type=typeof(PrintTaskCheckBox);
            OverridesDefaultStyleProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(true));
            IsHitTestVisibleProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(false));
            FocusableProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(false));
            VerticalAlignmentProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(VerticalAlignment.Center));
            MarginProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(new Thickness(0,0,QuoteTaskBoxGap,0)));
            ToolTipProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(TaskTipText));
        }
        internal PrintTaskCheckBox(PrintTaskFaces faces){this.faces=faces;}
        protected override Size MeasureOverride(Size availableSize){return faces.Get(this).Viewbox.Size;}
        protected override void OnRender(DrawingContext context){
            var face=faces.Get(this);
            context.DrawRectangle(face,null,face.Viewbox);
        }
        protected override void OnToolTipOpening(ToolTipEventArgs e){
            UpdateTaskTip(this,e);
            base.OnToolTipOpening(e);
        }
    }
    static ToolTip NewTaskTip(){return new ToolTip {Content=TaskTipText,Padding=new Thickness(6,3,6,3),MinHeight=0,Height=Double.NaN};}
    static void UpdateTaskTip(object sender,ToolTipEventArgs e){
        var box=(CheckBox)sender;
        var tip=box.ToolTip as ToolTip;
        if(tip==null)box.ToolTip=tip=NewTaskTip();
        var owner=Window.GetWindow(box) as MainWindow;
        if(owner!=null)tip.Content=new TextBlock {Text=owner.TaskTooltip(),FontSize=12,LineHeight=Double.NaN,LineStackingStrategy=LineStackingStrategy.MaxHeight,Margin=new Thickness(0)};
    }
    static void AddTaskBox(Paragraph paragraph,bool done,double width=0){
        if(RichCopy){InsertFirst(paragraph,new Run(done?"☑ ":"☐ "){Tag="marker"});return;}
        if(PrintMode){
            var task=new PrintTaskCheckBox(printState.TaskFaces(width>0));
            if(done)task.IsChecked=true;
            if(width>0)task.Width=width;
            new InlineUIContainer(task,paragraph.ContentStart){Tag="marker",BaselineAlignment=BaselineAlignment.Center};
            return;
        }
        var box=new CheckBox {IsChecked=done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,QuoteTaskBoxGap,0),ToolTip=NewTaskTip()};
        if(width>0)box.Width=width;
        box.ToolTipOpening+=UpdateTaskTip;
        InsertFirst(paragraph,new InlineUIContainer(box){Tag="marker",BaselineAlignment=BaselineAlignment.Center});
    }
    static void InsertFirst(Paragraph paragraph,Inline inline){var items=paragraph.Inlines;var first=items.FirstInline;if(first==null)items.Add(inline);else items.InsertBefore(first,inline);}
    static Section QuoteSection(string body,double size,string family,Brush foreground,bool dark,string file,string imageLabel){return QuoteSection(body,size,family,foreground,dark,file,imageLabel,true,false);}
    static Section QuoteSection(string body,double size,string family,Brush foreground,bool dark,string file,string imageLabel,bool alerts,bool keepHtmlList=false){
        bool hasAlert;
        return QuoteSection(body,size,family,foreground,dark,file,imageLabel,alerts,keepHtmlList,out hasAlert);
    }
    static Section QuoteSection(string body,double size,string family,Brush foreground,bool dark,string file,string imageLabel,bool alerts,bool keepHtmlList,out bool hasAlert){
        int alertEnd=0,alertTitle=0;string alertWord=null;int newline=body.IndexOf('\n');
        string firstLine=newline<0?body:body.Substring(0,newline);
        AlertKind alert=alerts?MarkdownPlainText.AlertMarker(firstLine,0,out alertEnd,out alertTitle,out alertWord):AlertKind.None;
        hasAlert=alert!=AlertKind.None;
        int previousHtmlListDepth=htmlListDepth;
        if(!keepHtmlList)htmlListDepth=0;
        quoteDepth++;
        FlowDocument child=null;
        try{child=alert==AlertKind.None?Parse(body,size,family,foreground,dark,file,imageLabel):newline<0?null:Parse(body.Substring(newline+1),size,family,foreground,dark,file,imageLabel);}
        finally{quoteDepth--;htmlListDepth=previousHtmlListDepth;}
        var section=new Section {BorderThickness=new Thickness(alert==AlertKind.None?3:4,0,0,0),BorderBrush=alert==AlertKind.None?(dark?Brush(152,162,181):Brush(130,140,160)):AlertBrush(alert,dark),Padding=new Thickness(14,5,8,5),Margin=new Thickness(0,5,0,10),Foreground=dark?Brush(194,200,210):Brush(95,103,116)};
        if(alert!=AlertKind.None)section.Blocks.Add(AlertTitle(alert,alertWord,alertTitle<firstLine.Length?firstLine.Substring(alertTitle).TrimEnd(' ','\t'):null,firstLine,size,dark,file,imageLabel));
        while(child!=null&&child.Blocks.FirstBlock!=null){var block=child.Blocks.FirstBlock;child.Blocks.Remove(block);section.Blocks.Add(block);}return section;}
    static SolidColorBrush AlertBrush(AlertKind kind,bool dark){
        Color color=(Color)ColorConverter.ConvertFromString(AlertArt.Hex(kind,dark));
        if(PrintMode)return printState.Ink(color);
        var brush=new SolidColorBrush(color);brush.Freeze();return brush;
    }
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
        if(!PrintMode)MarkdownWriter.Track(title,"alert:"+source,source);
        return title;
    }
    static bool TableDelimiterLine(string line){return MarkdownPlainText.TableDelimiter(line);}
    static int TableRowFromSource(Table table,TableRowGroup group,string line,int columns,bool header,List<MarkdownLivePreview.TableAlignment> alignment,double size,bool dark,string file,string imageLabel,List<MarkdownLivePreview.Cell> headerCells=null){
        if(!PrintMode){
            string[] raw=MarkdownPlainText.Cells(line);
            if(header){columns=raw.Length;for(int i=0;i<columns;i++)table.Columns.Add(new TableColumn());}
            AddRow(group,header?raw:FitCells(raw,columns),header,size,dark,file,imageLabel,MarkdownPlainText.HasOpenTrailingCell(line)?raw.Length-1:-1);
            AlignRow(group.Rows[group.Rows.Count-1],alignment);
            return columns;
        }
        var escaped=line.IndexOf("\\|",StringComparison.Ordinal)>=0?MarkdownPlainText.Cells(line):null;
        var spans=escaped==null?headerCells??printState.Cells(line):null;
        int count=escaped==null?spans.Count:escaped.Length;
        bool open=escaped==null?count>0&&spans[count-1].End==line.Length:MarkdownPlainText.HasOpenTrailingCell(line);
        if(header){columns=count;for(int i=0;i<columns;i++)table.Columns.Add(new TableColumn());}
        var row=new TableRow();
        if(header)row.SetValue(TextElement.FontWeightProperty,PrintParseState.BoldWeight);
        group.Rows.Add(row);
        var rowCells=row.Cells;
        for(int i=0;i<columns;i++){
            string text="";
            if(i<count){
                if(escaped!=null)text=escaped[i].Trim();
                else{
                    var span=spans[i];int a=span.Start,b=span.End;
                    while(a<b&&Char.IsWhiteSpace(line[a]))a++;
                    while(b>a&&Char.IsWhiteSpace(line[b-1]))b--;
                    text=printState.Slice(line,a,b);
                }
            }
            var marker=i<alignment.Count?alignment[i]:MarkdownLivePreview.TableAlignment.Default;
            TextAlignment value=marker==MarkdownLivePreview.TableAlignment.Center?TextAlignment.Center:marker==MarkdownLivePreview.TableAlignment.Right?TextAlignment.Right:TextAlignment.Left;
            var cell=NewPrintCell(header,dark,value);rowCells.Add(cell);
            if(i<alignment.Count&&value==TextAlignment.Left&&cell.TextAlignment!=value)SetPrintAlignment(cell,value);
            Para(text,size,dark,file,imageLabel,open&&i==count-1,cell.Blocks,printAlignment:marker==MarkdownLivePreview.TableAlignment.Default?(TextAlignment?)null:value);
        }
        return columns;
    }
    static void SetPrintAlignment(TextElement element,TextAlignment alignment){
        element.SetValue(Block.TextAlignmentProperty,alignment==TextAlignment.Center?PrintParseState.Center:alignment==TextAlignment.Right?PrintParseState.Right:PrintParseState.Left);
    }
    static string[] FitCells(string[] cells,int count){if(cells.Length==count)return cells;var fit=new string[count];for(int i=0;i<count;i++)fit[i]=i<cells.Length?cells[i]:"";return fit;}
    static void AlignRow(TableRow row,List<MarkdownLivePreview.TableAlignment> alignment){for(int i=0;i<row.Cells.Count&&i<alignment.Count;i++){var marker=alignment[i];TextAlignment value=marker==MarkdownLivePreview.TableAlignment.Center?TextAlignment.Center:marker==MarkdownLivePreview.TableAlignment.Right?TextAlignment.Right:TextAlignment.Left;row.Cells[i].TextAlignment=value;if(marker!=MarkdownLivePreview.TableAlignment.Default){var paragraph=row.Cells[i].Blocks.FirstBlock as Paragraph;if(paragraph!=null)paragraph.TextAlignment=value;}}}
    class PrintTableCell : TableCell {
        static PrintTableCell(){
            var type=typeof(PrintTableCell);
            BorderBrushProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.LightBorder));
            BorderThicknessProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.CellBorder));
            PaddingProperty.OverrideMetadata(type,new FrameworkPropertyMetadata(PrintParseState.CellPadding));
        }
    }
    sealed class PrintHeaderCell : PrintTableCell {
        static PrintHeaderCell(){
            BackgroundProperty.OverrideMetadata(typeof(PrintHeaderCell),new FrameworkPropertyMetadata(Ui.SolidBrush(255,225,231,238,true)));
        }
    }
    static TableCell NewPrintCell(bool header,bool dark,TextAlignment alignment){
        var cell=header?new PrintHeaderCell():new PrintTableCell();
        if(alignment!=TextAlignment.Left)SetPrintAlignment(cell,alignment);
        if(dark){cell.BorderBrush=Brush(112,124,142);if(header)cell.Background=Brush(68,77,92);}
        return cell;
    }
    sealed class PrintTable : Table {
        static PrintTable(){
            CellSpacingProperty.OverrideMetadata(typeof(PrintTable),new FrameworkPropertyMetadata(0.0));
            MarginProperty.OverrideMetadata(typeof(PrintTable),new FrameworkPropertyMetadata(PrintParseState.BlockMargin));
        }
    }
    static Table NewTable(BlockCollection printTarget){
        if(printTarget==null)return new Table {CellSpacing=0,Margin=new Thickness(0,6,0,12)};
        var table=new PrintTable();
        table.BeginInit();
        SetPrintAlignment(table,TextAlignment.Left);
        printTarget.Add(table);
        return table;
    }
    static TableCell NewCell(Paragraph paragraph,bool dark){
        var cell=new TableCell(paragraph);
        cell.BorderBrush=dark?Brush(112,124,142):Brush(173,184,198);
        cell.BorderThickness=new Thickness(.5);cell.Padding=new Thickness(10,6,10,6);
        return cell;
    }
    static void AddRow(TableRowGroup group,string[] cells,bool header,double size,bool dark,string file,string imageLabel,int openTrailingCell=-1){
        var row=new TableRow();group.Rows.Add(row);
        for(int i=0;i<cells.Length;i++){
            var c=NewCell(Para(cells[i].Trim(),size,dark,file,imageLabel,i==openTrailingCell),dark);
            if(header){c.FontWeight=FontWeights.Bold;c.Background=dark?Brush(68,77,92):Brush(225,231,238);}
            row.Cells.Add(c);
        }
    }
    static void AddHtmlTableInlines(Paragraph paragraph,HtmlTableRun[] runs,bool dark){
        if(runs==null)return;
        bool print=PrintMode;
        var dest=print?null:paragraph.Inlines;
        var append=print&&runs.Length>1?PrintAppend(paragraph):null;
        var codeFont=CodeFont();
        Brush codeBg=RichCopy?Brushes.Transparent:(dark?Brush(73,83,99):Brush(225,230,238));
        for(int i=0;i<runs.Length;i++){
            HtmlTableRun r=runs[i];
            if(r.Break){(dest??paragraph.Inlines).Add(new LineBreak());continue;}
            if(string.IsNullOrEmpty(r.Text))continue;
            string text=r.Code?r.Text:MarkdownPlainText.EmojiText(r.Text);
            var run=print?new Run(text,append??paragraph.ContentEnd):new Run(text);
            if(r.Bold){if(print)run.SetValue(TextElement.FontWeightProperty,PrintParseState.BoldWeight);else run.FontWeight=FontWeights.Bold;}
            if(r.Italic){if(print)run.SetValue(TextElement.FontStyleProperty,PrintParseState.ItalicStyle);else run.FontStyle=FontStyles.Italic;}
            if(r.Code){if(print)printState.RestoreTargets.Add(run);run.FontFamily=codeFont;run.Background=codeBg;}
            if(r.Strike||r.Underline){
                var decorations=new TextDecorationCollection();
                if(r.Strike)decorations.Add(TextDecorations.Strikethrough[0]);
                if(r.Underline)decorations.Add(TextDecorations.Underline[0]);
                run.TextDecorations=decorations;
            }
            if(!print)dest.Add(run);
        }
    }
    static void AddHtmlTable(FlowDocument doc,HtmlTableModel model,string[] lines,int start,int close,double size,bool dark,BlockCollection printTarget){
        bool print=PrintMode;
        if(model.Caption!=null&&model.Caption.Length>0){
            var caption=new Paragraph{Margin=new Thickness(0,6,0,2),LineHeight=Double.NaN,TextAlignment=TextAlignment.Center};
            if(print)printTarget.Add(caption);
            AddHtmlTableInlines(caption,model.Caption,dark);
            if(!print)Add(doc,caption,lines,start,start,"htmltable-caption");
        }
        var table=NewTable(printTarget);
        var group=new TableRowGroup();table.RowGroups.Add(group);
        for(int c=0;c<model.ColumnCount;c++)table.Columns.Add(new TableColumn());
        var checkpoint=printParseCheckpoint;
        for(int r=0;r<model.Rows.Length;r++){
            if(checkpoint!=null)CheckPrintParse(checkpoint);
            HtmlTableRow srcRow=model.Rows[r];var row=new TableRow();group.Rows.Add(row);
            for(int c=0;c<srcRow.Cells.Length;c++){
                HtmlTableCell srcCell=srcRow.Cells[c];
                var p=NewParagraph();
                if(!print)AddHtmlTableInlines(p,srcCell.Runs,dark);
                TextAlignment align=srcCell.Align==HtmlTableAlign.Center?TextAlignment.Center:srcCell.Align==HtmlTableAlign.Right?TextAlignment.Right:srcCell.Align==HtmlTableAlign.Left?TextAlignment.Left:(srcCell.IsTh?TextAlignment.Center:TextAlignment.Left);
                if(!print)p.TextAlignment=align;
                var cell=print?NewPrintCell(srcCell.IsHeader,dark,align):NewCell(p,dark);
                if(!print)cell.TextAlignment=align;
                if(srcCell.ColSpan>1)cell.ColumnSpan=srcCell.ColSpan;
                if(srcCell.RowSpan>1)cell.RowSpan=srcCell.RowSpan;
                if(srcCell.IsTh)cell.FontWeight=FontWeights.Bold;
                if(!print&&srcCell.IsHeader)cell.Background=dark?Brush(68,77,92):Brush(225,231,238);
                row.Cells.Add(cell);
                if(print){if(align==TextAlignment.Left&&cell.TextAlignment!=align)SetPrintAlignment(cell,align);cell.Blocks.Add(p);if(p.TextAlignment!=align)SetPrintAlignment(p,align);AddHtmlTableInlines(p,srcCell.Runs,dark);}
            }
        }
        if(print)table.EndInit();
        else Add(doc,table,lines,start,close,"htmltable");
    }
    sealed class PrintItemParagraph : Paragraph {
        static PrintItemParagraph(){MarginProperty.OverrideMetadata(typeof(PrintItemParagraph),new FrameworkPropertyMetadata(PrintParseState.ItemMargin));}
    }
    sealed class PrintFirstHeading : Paragraph {
        static PrintFirstHeading(){MarginProperty.OverrideMetadata(typeof(PrintFirstHeading),new FrameworkPropertyMetadata(PrintParseState.FirstHeadingMargin));}
    }
    sealed class PrintHeading : Paragraph {
        static PrintHeading(){MarginProperty.OverrideMetadata(typeof(PrintHeading),new FrameworkPropertyMetadata(PrintParseState.HeadingMargin));}
    }
    static Paragraph NewParagraph(object printMargin=null){
        if(!PrintMode)return new Paragraph{Margin=new Thickness(0),LineHeight=Double.NaN};
        if(printMargin==null||Object.ReferenceEquals(printMargin,PrintParseState.ZeroMargin))return new PrintParagraph();
        if(Object.ReferenceEquals(printMargin,PrintParseState.ItemMargin))return new PrintItemParagraph();
        if(Object.ReferenceEquals(printMargin,PrintParseState.FirstHeadingMargin))return new PrintFirstHeading();
        if(Object.ReferenceEquals(printMargin,PrintParseState.HeadingMargin))return new PrintHeading();
        var p=new Paragraph();
        p.SetValue(Block.MarginProperty,printMargin);
        return p;
    }
    static Paragraph Para(string value,double size,bool dark,string file,string imageLabel,bool stripLineEnd=true,BlockCollection printTarget=null,object printMargin=null,int printHeading=0,bool? printTask=null,TextAlignment? printAlignment=null){
        var p=NewParagraph(printMargin);
        if(PrintMode){
            if(printHeading!=0)printState.Heading(p,size,printHeading);
            if(printTarget!=null)printTarget.Add(p);
            if(printAlignment.HasValue&&p.TextAlignment!=printAlignment.Value)SetPrintAlignment(p,printAlignment.Value);
            if(printTask.HasValue)AddTaskBox(p,printTask.Value);
        }
        return FillParagraph(p,value,size,dark,file,imageLabel,stripLineEnd);
    }
    static Paragraph FillParagraph(Paragraph p,string value,double size,bool dark,string file,string imageLabel,bool stripLineEnd){
        if(PrintMode){
            if(value.Length==0)return p;
            if(MarkdownPlainText.LiteralSpan(value,0,value.Length)){
                new Run(value,p.ContentEnd);
                return p;
            }
            if(value.Length<=MarkdownLivePreview.ParseLimit||value.IndexOf('\n')<0){
                var part=printState.Prepare(value,stripLineEnd);
                Inline(p.Inlines,part.Value,size,dark,file,imageLabel,0,false,part.Limit,p);
                return p;
            }
        }
        var parts=MarkdownPlainText.PrepareInline(value,referenceContext,richCopyDocumentLinks,stripLineEnd);
        if(PrintMode){
            var plain=new StringBuilder();
            for(int i=0;i<parts.Length;i++){
                if(i>0)plain.Append('\n');
                string part=parts[i].Value;
                if(MarkdownPlainText.LiteralSpan(part,0,part.Length)){plain.Append(part);continue;}
                if(plain.Length>0){new Run(plain.ToString(),p.ContentEnd);plain.Clear();}
                Inline(p.Inlines,part,size,dark,file,imageLabel,parts.Length>1?1:0,false,parts[i].Limit,p);
            }
            if(plain.Length>0)new Run(plain.ToString(),p.ContentEnd);
            return p;
        }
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
        var container=new InlineUIContainer(picture){BaselineAlignment=BaselineAlignment.Baseline,Tag="math"};
        dest.Add(container);
        if(PrintMode)printState.RestoreTargets.Add(container);
        return true;
    }
    sealed class PrintInlineCodeRun : Run {
        static PrintInlineCodeRun(){BackgroundProperty.OverrideMetadata(typeof(PrintInlineCodeRun),new FrameworkPropertyMetadata(Ui.PrintInlineCodeBrush()));}
        internal PrintInlineCodeRun(string text,TextPointer append):base(text,append){}
    }
    static MarkdownLivePreview.Style PrintStyle(MarkdownLivePreview.InlineTokenKind kind){
        switch(kind){
            case MarkdownLivePreview.InlineTokenKind.Strong:return MarkdownLivePreview.Style.Bold;
            case MarkdownLivePreview.InlineTokenKind.Emphasis:return MarkdownLivePreview.Style.Italic;
            case MarkdownLivePreview.InlineTokenKind.Strike:return MarkdownLivePreview.Style.Strike;
            case MarkdownLivePreview.InlineTokenKind.Highlight:return MarkdownLivePreview.Style.Highlight;
            default:return MarkdownLivePreview.Style.None;
        }
    }
    static bool FlatPrintRun(TextPointer append,string text,MarkdownLivePreview.InlineTokenKind kind,int depth,int limit,bool dark){
        var style=PrintStyle(kind);
        while(!MarkdownPlainText.LiteralSpan(text,0,text.Length)){
            if(depth>12||text.Length>limit)return false;
            var tokens=printState.InlineTokens(text,limit);
            if(tokens.Count==0){text=MarkdownPlainText.NormalizeInlineText(text);break;}
            var first=tokens[0];
            var inner=PrintStyle(first.Kind);
            if(inner==MarkdownLivePreview.Style.None||first.Start!=0||first.End!=text.Length||first.BodyEnd<=first.BodyStart)return false;
            style|=inner;
            text=printState.Slice(text,first.BodyStart,first.BodyEnd);
            depth++;
        }
        var run=new Run(text,append);
        if((style&MarkdownLivePreview.Style.Bold)!=0)run.SetValue(TextElement.FontWeightProperty,PrintParseState.StrongWeight);
        if((style&MarkdownLivePreview.Style.Italic)!=0)run.SetValue(TextElement.FontStyleProperty,PrintParseState.ItalicStyle);
        if((style&MarkdownLivePreview.Style.Strike)!=0)run.TextDecorations=TextDecorations.Strikethrough;
        if((style&MarkdownLivePreview.Style.Highlight)!=0)run.Background=HighlightBrush(dark);
        return true;
    }
    static void Inline(InlineCollection dest,string value,double size,bool dark,string file,string imageLabel,int depth,bool insideLink=false,int limit=MarkdownLivePreview.ParseLimit,TextElement printOwner=null){
        if(depth>12){dest.Add(new Run(MarkdownPlainText.NormalizeInlineText(value)));return;}
        bool print=PrintMode;
        if(print&&depth>0&&MarkdownPlainText.LiteralSpan(value,0,value.Length)){
            if(value.Length>0){if(printOwner!=null)new Run(value,printOwner.ContentEnd);else dest.Add(value);}
            return;
        }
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
        StringBuilder joined=null;
        var tokens=print?printState.InlineTokens(value,limit):MarkdownLivePreview.InlineTokens(value,limit:limit);
        var append=printOwner==null?null:tokens.Count==0?printOwner.ContentEnd:PrintAppend(printOwner);
        foreach(var m in tokens){
            if(m.Start<at)continue;
            if(m.Kind==MarkdownLivePreview.InlineTokenKind.Reference||m.Kind==MarkdownLivePreview.InlineTokenKind.HtmlLiteral||
                m.Kind==MarkdownLivePreview.InlineTokenKind.Footnote&&(insideLink||referenceContext==null||
                !referenceContext.Notes.ContainsKey(RestoreEscapes(value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart)))))continue;
            if(print&&(m.Kind==MarkdownLivePreview.InlineTokenKind.HtmlComment||
                m.Kind==MarkdownLivePreview.InlineTokenKind.Html&&m.Tag!=null&&m.Tag.Name=="wbr"||
                insideLink&&m.Kind==MarkdownLivePreview.InlineTokenKind.Autolink)){
                if(joined==null)joined=new StringBuilder();
                if(at<m.Start)joined.Append(PrintText(value,at,m.Start));
                if(m.Kind==MarkdownLivePreview.InlineTokenKind.Html)joined.Append('\u200b');
                if(m.Kind==MarkdownLivePreview.InlineTokenKind.Autolink)joined.Append(RestoreCodeEscapes(printState.Slice(value,m.BodyStart,m.BodyEnd)));
                at=m.End;continue;
            }
            AddInlineText(dest,value,at,m.Start,append,ref joined);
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
                case MarkdownLivePreview.InlineTokenKind.Code:{
                    string text=RestoreCodeEscapes(print?printState.Slice(value,m.BodyStart,m.BodyEnd):value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart));
                    bool painted=print&&depth==0&&printState.PageDefaults&&printState.CodeBackground;
                    var run=painted?new PrintInlineCodeRun(text,append):new Run(text,append);
                    run.FontFamily=InlineCodeFont(referenceContext==null?"Malgun Gothic":referenceContext.Family);
                    if(!painted){
                        if(print&&(depth>0||printState.CodeBackground))printState.RestoreTargets.Add(run);
                        run.Background=Brushes.Transparent;
                    }
                    if(append==null)dest.Add(run);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Footnote:{
                    string id=RestoreEscapes(value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart));
                    AddLink(dest,NoteNumber(id).ToString(System.Globalization.CultureInfo.InvariantCulture),"#mdnote-footnote-"+Uri.EscapeDataString(id),size,dark,file,imageLabel,depth,false,limit);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Link:
                case MarkdownLivePreview.InlineTokenKind.Image:{
                    string content=print?printState.Slice(value,m.BodyStart,m.BodyEnd):value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart),address,title;
                    if(print){
                        var target=MarkdownPlainText.TargetRangeAt(value,m.TargetStart,m.TargetEnd);
                        address=printState.Slice(value,target.DestinationStart,target.DestinationEnd);
                    }else MarkdownPlainText.TargetParts(value,m.TargetStart,m.TargetEnd,out address,out title);
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Image)AddImage(dest,value,m.Start,m.End,content,address,file,imageLabel);
                    else AddLink(dest,content,address,size,dark,file,imageLabel,depth,insideLink,limit);
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Autolink:{
                    string target=print?printState.Slice(value,m.BodyStart,m.BodyEnd):value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart);
                    string url=RestoreCodeEscapes(target.IndexOf(':')<0?"mailto:"+target:target);
                    string label=RestoreCodeEscapes(target);
                    if(insideLink)dest.Add(new Run(label));
                    else{
                        var link=new Hyperlink {Foreground=dark?Brush(120,180,255):Brush(37,99,210),Tag=url,ToolTip=url};
                        if(print){dest.Add(link);new Run(label,link.ContentEnd);}
                        else{SetRichCopyNavigateUri(link,url);link.Inlines.Add(new Run(label));dest.Add(link);}
                    }
                    break;
                }
                case MarkdownLivePreview.InlineTokenKind.Strong:
                case MarkdownLivePreview.InlineTokenKind.Emphasis:
                case MarkdownLivePreview.InlineTokenKind.Highlight:
                case MarkdownLivePreview.InlineTokenKind.Strike:{
                    string content=print?printState.Slice(value,m.BodyStart,m.BodyEnd):value.Substring(m.BodyStart,m.BodyEnd-m.BodyStart);
                    if(append!=null&&content.Length!=0&&FlatPrintRun(append,content,m.Kind,depth+1,limit,dark))break;
                    Span span;
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Strong)span=new Bold {FontWeight=FontWeights.ExtraBold};
                    else if(m.Kind==MarkdownLivePreview.InlineTokenKind.Emphasis)span=new Italic();
                    else span=new Span();
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Highlight)span.Background=HighlightBrush(dark);
                    if(print)dest.Add(span);
                    Inline(span.Inlines,content,size,dark,file,imageLabel,depth+1,insideLink,limit,print?span:null);
                    if(m.Kind==MarkdownLivePreview.InlineTokenKind.Strike)StrikeRuns(span.Inlines);
                    if(!print)dest.Add(span);
                    break;
                }
                default:AddInlineText(dest,value,m.Start,m.End,append,ref joined);break;
            }
            at=m.End;
        }
        AddInlineText(dest,value,at,value.Length,append,ref joined);
    }
    static string PrintText(string value,int start,int end){
        string text=printState.Slice(value,start,end);
        return MarkdownPlainText.LiteralSpan(value,start,end)?text:MarkdownPlainText.NormalizeInlineText(text);
    }
    static void AddInlineText(InlineCollection dest,string value,int start,int end,TextPointer append,ref StringBuilder joined){
        if(end<=start&&joined==null)return;
        if(!PrintMode){dest.Add(new Run(MarkdownPlainText.NormalizeInlineText(value.Substring(start,end-start))));return;}
        string text=PrintText(value,start,end);
        if(joined!=null){
            text=joined.Append(text).ToString();joined=null;
            if(text.Length==0)return;
        }
        if(append==null)dest.Add(text);else new Run(text,append);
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
        bool print=PrintMode;
        string content=print?printState.Slice(value,tag.End,tag.CloseStart):value.Substring(tag.End,tag.CloseStart-tag.End);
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
            if(color.Success){try{var ink=(Color)ColorConverter.ConvertFromString(color.Groups[1].Value);span.Foreground=PrintMode?printState.Ink(ink):new SolidColorBrush(ink);}catch{}}
            double px,em;
            if(InlineHtml.TryFontSize(attrs,out px,out em)){childSize=em>0?InlineHtml.SpanFontPixels(em*size):px;span.FontSize=childSize;}
        }
        bool attached=print&&name!="kbd";
        if(attached)dest.Add(span);
        if(InlineHtml.Code(name)||name=="pre"){
            if(name=="pre")span.FontFamily=InlineCodeFont(referenceContext==null?"Malgun Gothic":referenceContext.Family);
            string code=MarkdownPlainText.HtmlCodeText(content,name);
            if(attached)printState.RestoreTargets.Add(new Run(code,span.ContentEnd));else span.Inlines.Add(new Run(code));
        }else Inline(span.Inlines,content,childSize,dark,file,imageLabel,depth+1,insideLink,limit,attached?span:null);
        if((style&MarkdownLivePreview.Style.Strike)!=0)StrikeRuns(span.Inlines);
        if(name=="q"){if(span.Inlines.FirstInline==null)span.Inlines.Add(new Run("“"));else span.Inlines.InsertBefore(span.Inlines.FirstInline,new Run("“"));span.Inlines.Add(new Run("”"));}
        if(name=="kbd"){
            if(RichCopy){span.FontFamily=new FontFamily("Consolas, Malgun Gothic");dest.Add(span);return;}
            var text=new TextBlock{FontSize=size,Foreground=dark?Brushes.White:Brush(32,33,36)};text.Inlines.Add(span);
            var border=new Border{Child=text,BorderBrush=dark?Brush(125,135,150):Brush(186,193,202),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(3),Background=span.Background,Padding=new Thickness(1,0,1,0)};
            dest.Add(new InlineUIContainer(border){Tag="html:kbd"});return;
        }
        if(!attached)dest.Add(span);
    }
    static void SetRichCopyNavigateUri(Hyperlink link,string url){
        Uri uri;if(RichCopy&&Uri.TryCreate(url,UriKind.Absolute,out uri)&&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps||uri.Scheme==Uri.UriSchemeMailto))link.NavigateUri=uri;
    }
    static void AddLink(InlineCollection dest,string label,string address,double size,bool dark,string file,string imageLabel,int depth,bool insideLink,int limit){
        if(insideLink||address.Length==0){Inline(dest,label,size,dark,file,imageLabel,depth+1,insideLink,limit);return;}
        string url=RestoreCodeEscapes(address);bool footnote=url.StartsWith("#mdnote-footnote-");var link=new Hyperlink{Foreground=footnote?AccentInk(dark):(dark?Brush(120,180,255):Brush(37,99,210)),Tag=url,ToolTip=url};
        bool print=PrintMode;
        if(print)dest.Add(link);
        if(footnote){
            var marker=print?new Run(label,link.ContentEnd):new Run(label);
            marker.FontSize=size*.75;marker.BaselineAlignment=BaselineAlignment.Superscript;
            if(!print)link.Inlines.Add(marker);
        }else if(print&&label.Length>0&&MarkdownPlainText.LiteralSpan(label,0,label.Length))new Run(label,link.ContentEnd);
        else Inline(link.Inlines,label,size,dark,file,imageLabel,depth+1,true,limit,print?link:null);
        if(footnote)link.Resources["FootnoteId"]=Uri.UnescapeDataString(url.Substring(17));
        if(!footnote)SetRichCopyNavigateUri(link,url);
        if(!print)dest.Add(link);
    }
    internal sealed class PrintImageBatch {
        internal bool NeedsRestore;
        readonly List<PrintImage> images=new List<PrintImage>();
        internal bool HasPending {get{foreach(var image in images)if(!image.Completion.Task.IsCompleted)return true;return false;}}
        internal System.Threading.Tasks.Task WaitTask(){var tasks=new List<System.Threading.Tasks.Task>();foreach(var image in images)tasks.Add(image.Completion.Task);return System.Threading.Tasks.Task.WhenAll(tasks);}
        internal void Add(InlineCollection dest,InlineUIContainer container,BitmapImage bitmap,string alt,string raw,string label,double width,double height,Uri network){images.Add(new PrintImage(dest,container,bitmap,alt,raw,label,width,height,network));}
        internal void Finish(bool apply){foreach(var image in images)image.Finish(apply);images.Clear();}
    }
    sealed class PrintImage {
        readonly InlineCollection dest;readonly InlineUIContainer container;readonly BitmapImage bitmap;
        readonly string alt,raw,label;readonly double width,height;
        internal readonly System.Threading.Tasks.TaskCompletionSource<bool> Completion=new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        readonly System.Threading.Tasks.Task<BitmapSource> fileLoad;
        bool failed;
        internal PrintImage(InlineCollection dest,InlineUIContainer container,BitmapImage bitmap,string alt,string raw,string label,double width,double height,Uri network){
            this.dest=dest;this.container=container;this.bitmap=bitmap;this.alt=alt;this.raw=raw;this.label=label;this.width=width;this.height=height;
            if(network!=null){
                fileLoad=System.Threading.Tasks.Task.Run<BitmapSource>(delegate{
                    try{return MarkdownLivePreview.DecodeImageFileWithExif(network.LocalPath,ImageDecodeWidth(network));}
                    catch{return null;}
                });
                fileLoad.ContinueWith(t=>Completion.TrySetResult(t.Result!=null),System.Threading.Tasks.TaskScheduler.Default);
            }
            else if(bitmap.IsDownloading){bitmap.DownloadCompleted+=Downloaded;bitmap.DownloadFailed+=Failed;bitmap.DecodeFailed+=Failed;}
            else Completion.TrySetResult(true);
        }
        void Downloaded(object sender,EventArgs e){Completion.TrySetResult(true);}
        void Failed(object sender,ExceptionEventArgs e){failed=true;Completion.TrySetResult(false);}
        internal void Finish(bool apply){
            if(bitmap!=null){bitmap.DownloadCompleted-=Downloaded;bitmap.DownloadFailed-=Failed;bitmap.DecodeFailed-=Failed;}
            if(!apply)return;
            try{
                if(failed||!Completion.Task.IsCompleted||!Completion.Task.Result)throw new IOException("Image unavailable");
                BitmapSource source=fileLoad==null?bitmap:fileLoad.Result;
                if(source.IsDownloading||source.Width<=0||source.Height<=0)throw new IOException("Image unavailable");
                var image=(Image)container.Child;
                if(fileLoad!=null)image.Source=source;
                SizeImage(image,source,width,height);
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
            bool network=PrintMode&&uri.IsFile&&FolderTree.MayUseNetwork(uri.LocalPath);
            if(network){
                if(printParseImages==null)throw new IOException("Image batch unavailable");
                bitmap=null;
            }
            else if(uri.IsFile)bitmap=MarkdownLivePreview.DecodeImageFileWithExif(uri.LocalPath,ImageDecodeWidth(uri));
            else{UpdateChecker.AllowTls12();remote=new BitmapImage();remote.BeginInit();remote.CacheOption=BitmapCacheOption.Default;remote.UriSource=uri;remote.DecodePixelWidth=ImageDecodeWidth(uri);remote.EndInit();bitmap=remote;}
            var image=new Image {Source=bitmap,Stretch=Stretch.Uniform,StretchDirection=System.Windows.Controls.StretchDirection.DownOnly,MaxWidth=700,MaxHeight=700,ToolTip=RestoreEscapes(alt)};
            var container=new InlineUIContainer(image){Tag="image:"+RestoreCodeEscapes(raw)};
            bool pendingPrint=remote!=null&&printParseImages!=null&&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps);
            if(network||pendingPrint){dest.Add(container);printParseImages.Add(dest,container,remote,alt,raw,imageLabel,requestedWidth,requestedHeight,network?uri:null);}
            else{SizeImage(image,bitmap,requestedWidth,requestedHeight);dest.Add(container);}
            if(PrintMode)printState.RestoreTargets.Add(container);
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
