using System;using System.Collections.Generic;using System.Text;using System.Threading;using System.Threading.Tasks;using System.Windows;using System.Windows.Controls;using System.Windows.Documents;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
internal static partial class MarkdownLivePreview {
    internal static List<InlineToken> InlineTokens(string line,Func<Dictionary<string,string>> referenceLookup,bool table){
        return CollectInlineTokens(line,0,table,null,ParseLimit,false,referenceLookup);
    }
}
public partial class MainWindow {
bool? textMode;static bool newDocumentsText,alwaysEditing;MenuItem textModeMenu,newTextMenu,alwaysEditMenu;Button quickText;FrameworkElement quickTextLabel;FrameworkElement quickTextIcon;bool quickTextCompact;
static string LiteralMarkdown(string value){return LiteralMarkdownCore(value,CancellationToken.None);}
static readonly Func<string,string> ModeLiteralWriter=FullLiteralMarkdown;
static string LiteralMarkdownCore(string value,CancellationToken cancellation,LiteralOutput output=null){return MinimalLiteral(value,ModeLiteralWriter,true,cancellation:cancellation,output:output);}
static int LiteralBlockMarker(string line,bool escapeVerbatim=true){
    MarkdownLivePreview.QuotePrefix quote=MarkdownLivePreview.QuoteMarkers(line);
    int at=quote.IndentEnd;
    if(at==line.Length)return -1;
    char c=line[at],marker;int count;bool tailBlank;
    MarkdownLivePreview.HeadingRange heading;
    if(c=='#'&&MarkdownLivePreview.TryAtxHeadingAt(line,at,out heading))return heading.OpenStart;
    if(quote.Depth>0)return quote.MarkerStart(0);
    if((c=='-'||c=='=')&&MarkdownLivePreview.ReadSetextUnderlineLevel(line)>0)return at;
    if((c=='-'||c=='*'||c=='_')&&MarkdownLivePreview.IsRule(line))return at;
    if(escapeVerbatim){
        if((c=='`'||c=='~')&&MarkdownLivePreview.TryReadFence(line,out marker,out count,out tailBlank))return at;
        if((c=='|'||c=='-'||c==':')&&MarkdownLivePreview.IsTableDelimiter(line))return line.IndexOf('-',at);
        int htmlStart;
        if(c=='<'&&(InlineHtml.LeadingBlockTag(line,out htmlStart)!=null||HtmlTableModel.IsTableOpener(line)))return at;
        string id,body;bool note;
        if(c=='['&&MarkdownPlainText.TryDefinition(line,out id,out body,out note))return at;
    }
    MarkdownLivePreview.ListPrefix list;
    return MarkdownLivePreview.ReadList(line,at,out list)?(list.Ordered?list.MarkerEnd-1:list.Start):-1;
}
static bool LiteralRoundTrips(string markdown,string original){
    return ModeLines.SameCanonical(original,0,original.Length,MarkdownPlainText.Convert(markdown));
}
static string CheckedPlainPasteLiteral(string value,string minimal,string prefix,string suffix,bool table,bool canStartBlock,string removed=null,Func<Dictionary<string,string>> referenceLookup=null){
    if(value==null)return minimal;
    prefix=prefix??"";suffix=suffix??"";removed=removed??"";
    if(PlainPasteRoundTrips(value,minimal,prefix,suffix,table,removed,referenceLookup)&&
        (!canStartBlock||prefix.Length>0||suffix.Length>0||LiteralRoundTrips(minimal,value)))return minimal;
    string escaped=FullSoftLiteral(value,canStartBlock,true,true,true);
    if(PlainPasteRoundTrips(value,escaped,prefix,suffix,table,removed,referenceLookup)&&
        (!canStartBlock||prefix.Length>0||suffix.Length>0||LiteralRoundTrips(escaped,value)))return escaped;
    string raw=Canonical(value);
    if((prefix.Length>0||suffix.Length>0)&&PlainPasteRoundTrips(value,raw,prefix,suffix,table,removed,referenceLookup))return raw;
    return minimal;
}
static bool PlainPasteRoundTrips(string value,string escaped,string prefix,string suffix,bool table,string removed,Func<Dictionary<string,string>> referenceLookup){
    if(escaped==null)return false;
    int at=0,part=0;
    while(true){
        int next,end=ModeLines.End(value,at,out next);
        int partNext,partEnd=ModeLines.End(escaped,part,out partNext);
        bool last=end==value.Length;
        if(last!=(partEnd==escaped.Length))return false;
        string before=at==0?prefix:"",after=last?suffix:"";
        string replaced=at==0&&last&&removed.IndexOf('\r')<0&&removed.IndexOf('\n')<0?removed:"";
        if(!PlainPasteLineRoundTrips(value.Substring(at,end-at),escaped.Substring(part,partEnd-part),before,after,table,replaced,referenceLookup))return false;
        if(last)return true;
        at=next;part=partNext;
    }
}
const string PlainPasteMarker="MDNOTELITERALPASTE";
static int PasteMarkerSuffix(string text){
    int needed=0,at=0;
    while((at=text.IndexOf(PlainPasteMarker,at,StringComparison.Ordinal))>=0){
        at+=PlainPasteMarker.Length;
        int start=at;
        while(at<text.Length&&text[at]=='X')at++;
        needed=Math.Max(needed,at-start+1);
    }
    return needed;
}
static bool PlainPasteLineRoundTrips(string value,string escaped,string prefix,string suffix,bool table,string removed,Func<Dictionary<string,string>> referenceLookup=null){
    int xs=Math.Max(PasteMarkerSuffix(prefix),PasteMarkerSuffix(suffix));
    string marker=xs==0?PlainPasteMarker:PlainPasteMarker+new string('X',xs);
    string probe=prefix+marker+suffix,line=prefix+escaped+suffix;
    string rendered=MarkdownPlainText.ConvertInline(probe);
    int markerAt=rendered.IndexOf(marker,StringComparison.Ordinal);
    if(markerAt<0||rendered.IndexOf(marker,markerAt+marker.Length,StringComparison.Ordinal)>=0)return false;
    string actual=MarkdownPlainText.ConvertInline(line);
    int tail=markerAt+marker.Length;
    if(actual.Length!=rendered.Length-marker.Length+value.Length||
        String.CompareOrdinal(actual,0,rendered,0,markerAt)!=0||
        String.CompareOrdinal(actual,markerAt,value,0,value.Length)!=0||
        String.CompareOrdinal(actual,markerAt+value.Length,rendered,tail,rendered.Length-tail)!=0)return false;
    var previous=MarkdownLivePreview.InlineTokens(prefix+removed+suffix,referenceLookup,table);
    foreach(var token in MarkdownLivePreview.InlineTokens(line,referenceLookup,table)){
        if(token.Kind==MarkdownLivePreview.InlineTokenKind.HtmlLiteral||token.End<=prefix.Length||token.Start>=prefix.Length+escaped.Length)continue;
        bool found=false;
        if(token.Start<prefix.Length&&token.End>prefix.Length+escaped.Length){
            foreach(var old in previous)if(old.Kind==token.Kind&&old.Start==token.Start&&old.End-removed.Length==token.End-escaped.Length&&
                old.BodyStart==token.BodyStart&&old.BodyEnd-removed.Length==token.BodyEnd-escaped.Length){found=true;break;}
        }
        if(!found)return false;
    }
    return true;
}
static bool LiteralMath(string line){
    if(line.IndexOf('$')<0)return false;
    string formula;
    if(MathRender.IsDollarLine(line)||MathRender.OneLineDisplay(line,out formula))return true;
    foreach(var token in MarkdownLivePreview.InlineTokens(line))if(token.Kind==MarkdownLivePreview.InlineTokenKind.Math)return true;
    return false;
}
struct LiteralLine {internal int Start,End,Next;internal string Markdown;}
static string MinimalLiteral(string value,Func<string,string> full,bool protectMath=false,bool allowEquivalentOrderedMarker=false,CancellationToken cancellation=default(CancellationToken),LiteralOutput output=null){
    if(String.IsNullOrEmpty(value))return value??"";
    try{
        bool verified;
        string minimal=StreamLiteral(value,full,protectMath,allowEquivalentOrderedMarker,cancellation,out verified,output);
        cancellation.ThrowIfCancellationRequested();
        if(verified||LiteralRoundTrips(minimal,value))return minimal;
        var lines=new List<LiteralLine>();
        for(int at=0,part=0;at<value.Length;){
            cancellation.ThrowIfCancellationRequested();
            int next,end=ModeLines.End(value,at,out next);
            int partNext,partEnd=ModeLines.End(minimal,part,out partNext);
            lines.Add(new LiteralLine {Start=at,End=end,Next=next,Markdown=minimal.Substring(part,partEnd-part)});
            at=next;part=partNext;
        }
        return RefineLiteral(value,full,lines,0,lines.Count,cancellation,true);
    }catch(OperationCanceledException){throw;}
    catch(Exception){cancellation.ThrowIfCancellationRequested();return full(value);}
}
static readonly bool[] LiteralChecks=BuildLiteralChecks();
static bool[] BuildLiteralChecks(){
    var checks=new bool[Char.MaxValue+1];
    for(int i=0;i<128;i++)checks[i]=LiteralEntity((char)i,false,false)!=null;
    checks[':']=checks['^']=checks['\r']=checks['\n']=checks[MarkdownPlainText.EscapeLead]=true;
    return checks;
}
static bool QuickLiteralLine(string value,int start,out int next,out int marker,out int marks,out int extra){
    next=start;marker=extra=-1;marks=0;
    int i=start,limit=value.Length;
    while(i<limit&&value[i]==' ')i++;
    if(i-start>3||i==limit)return false;
    char lead=value[i];
    if(lead=='\r'||lead=='\n'){
        if(i!=start)return false;
    }else if(lead=='#'){
        marker=i;
        do{i++;}while(i<limit&&value[i]=='#');
        if(i-marker>6||i<limit&&value[i]!=' '&&value[i]!='\t'&&value[i]!='\r'&&value[i]!='\n')return false;
    }else if(lead=='>'||lead=='-'||lead=='+'||lead=='*'){
        if(lead!='>'&&(i+1==limit||value[i+1]!=' '&&value[i+1]!='\t'))return false;
        marker=i++;
    }else if(lead>='0'&&lead<='9'){
        int digits=i;
        do{i++;}while(i<limit&&value[i]>='0'&&value[i]<='9');
        if(i-digits<=9&&i+1<limit&&(value[i]=='.'||value[i]==')')&&(value[i+1]==' '||value[i+1]=='\t')){
            marker=i++;
        }
    }else if(lead=='\t'||lead=='_'||lead=='='||lead==':'||lead=='['||lead=='`'||lead=='~')return false;
    if(marker>=0)marks=i-marker;
    bool colon=false,underscore=false,star=false;
    bool[] checks=LiteralChecks;
    for(;;i++){
        while(i<limit&&!checks[value[i]])i++;
        if(i==limit)break;
        char c=value[i];
        if(c=='\r'||c=='\n')break;
        if(c==':'){
            if(colon)return false;
            colon=i+1<limit&&EmojiShortcodes.IsNameChar(value[i+1]);
            continue;
        }
        if(marker>=0){
            if(c==MarkdownPlainText.EscapeLead||c=='^')return false;
            if(extra<0)extra=i;
            continue;
        }
        if(c=='_'){if(underscore)return false;underscore=true;}
        else if(c=='*'){if(star)return false;star=true;}
        else if(c=='='){if(i+1<limit&&value[i+1]=='=')return false;}
        else if(c!='-'&&c!='+'&&c!='#'&&c!='>'&&c!=']'&&(c!='|'||lead=='|'))return false;
    }
    if(lead=='#'&&i-start>MarkdownLivePreview.ParseLimit)return false;
    next=i==limit?i:i+(value[i]=='\r'&&i+1<limit&&value[i+1]=='\n'?2:1);
    return true;
}
sealed class LiteralOutput {
    struct Change {internal int At,Count;internal string Text;}
    readonly string value;
    List<Change> changes;
    StringBuilder dense;
    int copied,length;
    long planBytes;
    string rendered;
    internal LiteralOutput(string value,bool sparse){
        this.value=value;length=value.Length;
        if(sparse)changes=new List<Change>();
    }
    void Append(int at,int count,string text){
        if(dense==null)dense=new StringBuilder(value.Length+16);
        dense.Append(value,copied,at-copied).Append(text);
        copied=at+count;
    }
    internal void Replace(int at,int count,string text){
        if(changes!=null){
            planBytes+=2*sizeof(int)+IntPtr.Size+text.Length*2L;
            if(planBytes<=value.Length*2L){
                changes.Add(new Change {At=at,Count=count,Text=text});
                length=checked(length-count+text.Length);
                return;
            }
            foreach(var change in changes)Append(change.At,change.Count,change.Text);
            changes=null;
        }
        Append(at,count,text);
    }
    internal string Finish(CancellationToken cancellation){
        if(dense!=null)return dense.Append(value,copied,value.Length-copied).ToString();
        if(changes==null||changes.Count==0)return value;
        var result=new ExactTextBuffer(length);
        foreach(var change in changes){
            cancellation.ThrowIfCancellationRequested();
            result.Append(value,copied,change.At-copied);
            result.Append(change.Text,0,change.Text.Length);
            copied=change.At+change.Count;
        }
        result.Append(value,copied,value.Length-copied);
        return rendered=result.Finish();
    }
    internal object Version;
    internal RopeTextSource Replacement;
    bool TryGroup(int lines,CancellationToken cancellation){
        int height=0;
        for(int n=lines;n>0;n>>=1)height++;
        int shift=0;
        long touched=0;
        var runs=new List<Change>();
        for(int i=0;i<changes.Count;){
            cancellation.ThrowIfCancellationRequested();
            int at=changes[i].At,from=at+shift,end;
            do{
                var change=changes[i++];
                end=change.At+change.Count;
                shift+=change.Text.Length-change.Count;
                if(i==changes.Count||changes[i].At-at>=TranscodeChars)break;
                int next,limit=changes[i].At;
                ModeLines.End(value,end,out next,limit);
                if(next<limit&&ModeLines.End(value,next,out next,limit)<limit)break;
            }while(true);
            int take=end+shift-from;
            touched+=(long)(end-at)+take;
            if(touched>=length||(long)(runs.Count+1)*height>lines)return false;
            runs.Add(new Change {At=at,Count=end-at,Text=rendered.Substring(from,take)});
        }
        changes=runs;
        return true;
    }
    internal void Apply(SourceEditor editor){
        editor.RunBulkUpdate(delegate{
            for(int i=changes.Count-1;i>=0;i--){
                var change=changes[i];
                editor.Document.Replace(change.At,change.Count,change.Text);
            }
        });
    }
    internal LiteralOutput Prepare(ITextSource snapshot,string after,int lines,object version,CancellationToken cancellation){
        var tree=snapshot as RopeTextSource;
        if(tree==null||rendered==null||!Object.ReferenceEquals(rendered,after))return null;
        Version=version;
        if(lines>0)return TryGroup(lines,cancellation)?this:null;
        var rope=tree.GetRope();
        char[] buffer=new char[TranscodeChars];
        for(int i=changes.Count-1;i>=0;i--){
            cancellation.ThrowIfCancellationRequested();
            var change=changes[i];
            rope.RemoveRange(change.At,change.Count);
            for(int at=0;at<change.Text.Length;){
                int n=Math.Min(buffer.Length,change.Text.Length-at);
                change.Text.CopyTo(at,buffer,0,n);
                rope.InsertRange(change.At+at,buffer,0,n);at+=n;
            }
        }
        changes=null;
        Replacement=new RopeTextSource(rope);
        return this;
    }
}
static string StreamLiteral(string value,Func<string,string> full,bool protectMath,bool allowEquivalentOrderedMarker,CancellationToken cancellation,out bool verified,LiteralOutput output=null){
    bool mode=full!=null&&full==ModeLiteralWriter,independent=mode,literal=full==null||mode;
    verified=literal;
    string replacement=null;
    int previous=0,previousLength=-1;
    for(int at=0;at<value.Length;){
        cancellation.ThrowIfCancellationRequested();
        int next,escapeAt,marks,extra;
        if(mode&&!allowEquivalentOrderedMarker&&QuickLiteralLine(value,at,out next,out escapeAt,out marks,out extra)){
            if(escapeAt>=0){
                if(output==null)output=new LiteralOutput(value,value.Length>=SavedBaseline.LargeThresholdChars);
                char c=value[escapeAt];
                string entity=LiteralEntity(c,false,c=='.'||c==')');
                for(int n=0;n<marks;n++)output.Replace(escapeAt+n,1,entity);
                if(extra>=0){
                    for(int p=extra;p<next;p++){
                        if(!LiteralChecks[value[p]])continue;
                        string escape=LiteralEntity(value[p],false,false);
                        if(escape==null)continue;
                        output.Replace(p,1,escape);
                    }
                }
            }
            at=next;continue;
        }
        int end=ModeLines.End(value,at,out next);
        int length=end-at;
        if(!literal||previousLength!=length||String.CompareOrdinal(value,at,value,previous,length)!=0){
            replacement=null;
            if(!literal||!MarkdownPlainText.BareLine(value,at,end)){
                verified=false;
                string body=value.Substring(at,length);
                if(full==null)replacement=FullLiteralMarkdownLine(body);
                else{
                    string escaped=literal?null:full(body);
                    if(body!=escaped){
                        int marker=LiteralBlockMarker(body);
                        if((marker>=0&&(!allowEquivalentOrderedMarker||body[marker]!='.'))||
                            (protectMath&&LiteralMath(body))||!LiteralRoundTrips(body,body))
                            replacement=literal?FullLiteralMarkdownLine(body):escaped;
                    }
                }
                if(independent){
                    string lineOutput=replacement??body;
                    if(lineOutput.Length>0&&lineOutput[0]=='#')independent=false;
                    else if(replacement!=null){
                        bool plain;
                        independent=MarkdownPlainText.InlineSource(lineOutput,out plain).Prefix==0&&LiteralRoundTrips(lineOutput,body);
                    }
                }
                if(replacement==body)replacement=null;
            }
            previous=at;previousLength=length;
        }
        if(replacement!=null){
            if(output==null)output=new LiteralOutput(value,mode&&value.Length>=SavedBaseline.LargeThresholdChars);
            output.Replace(at,length,replacement);
        }
        at=next;
    }
    string minimal=output==null?value:output.Finish(cancellation);
    if(!verified&&independent)verified=MarkdownPlainText.IsProse(minimal);
    return minimal;
}
static string AssembleLiteral(string value,List<LiteralLine> lines,int first,int last){
    var result=new StringBuilder(lines[last-1].Next-lines[first].Start);
    for(int i=first;i<last;i++){var line=lines[i];result.Append(line.Markdown).Append(value,line.End,line.Next-line.End);}
    return result.ToString();
}
static void EscapeLiteralLines(string value,Func<string,string> full,List<LiteralLine> lines,int first,int last,CancellationToken cancellation){
    for(int i=first;i<last;i++){
        cancellation.ThrowIfCancellationRequested();
        var line=lines[i];line.Markdown=full(value.Substring(line.Start,line.End-line.Start));lines[i]=line;
    }
}
static string RefineLiteral(string value,Func<string,string> full,List<LiteralLine> lines,int first,int last,CancellationToken cancellation,bool root=false){
    cancellation.ThrowIfCancellationRequested();
    int start=lines[first].Start,count=last-first;
    int end=lines[last-1].Next;
    if(!root&&ModeLines.SameCanonical(value,start,end,MarkdownPlainText.Convert(AssembleLiteral(value,lines,first,last))))return null;
    if(count>1){
        int middle=first+count/2;
        for(int distance=0;distance<=count/4;distance++){
            int left=middle-distance,right=middle+distance;
            if(left>first&&lines[left-1].Markdown.Length==0){middle=left;break;}
            if(right<last&&lines[right-1].Markdown.Length==0){middle=right;break;}
        }
        RefineLiteral(value,full,lines,first,middle,cancellation);
        RefineLiteral(value,full,lines,middle,last,cancellation);
        string refined=AssembleLiteral(value,lines,first,last);
        cancellation.ThrowIfCancellationRequested();
        if(ModeLines.SameCanonical(value,start,end,MarkdownPlainText.Convert(refined)))return refined;
        EscapeLiteralLines(value,full,lines,middle-1,middle+1,cancellation);
        refined=AssembleLiteral(value,lines,first,last);
        if(ModeLines.SameCanonical(value,start,end,MarkdownPlainText.Convert(refined)))return refined;
    }
    if(!root){EscapeLiteralLines(value,full,lines,first,last,cancellation);return null;}
    cancellation.ThrowIfCancellationRequested();
    return full(value);
}
static string FullLiteralMarkdown(string value){
    if(String.IsNullOrEmpty(value))return value??"";
    bool bare;
    return StreamLiteral(value,null,false,false,CancellationToken.None,out bare);
}
static string FullLiteralMarkdownLine(string line){
    StringBuilder result=null;
    WriteLiteralLine(line,line.Length,ref result,true);
    return result==null?line:result.ToString();
}
static int FullLiteralMarkdownPrefixLength(string line,int prefixLength){
    StringBuilder result=null;
    return String.IsNullOrEmpty(line)||prefixLength<=0?0:WriteLiteralLine(line,Math.Min(line.Length,prefixLength),ref result,false);
}
static int WriteLiteralLine(string line,int count,ref StringBuilder result,bool write){
    MarkdownLivePreview.ListPrefix list;
    int punct=MarkdownLivePreview.ReadList(line,out list)&&list.Ordered?list.MarkerEnd-1:-1;
    bool blank=MarkdownPlainText.BlankLine(line);
    int length=count,copied=0;
    for(int i=0;i<count;i++){
        char c=line[i];string escape=LiteralEntity(c,blank,i==punct);
        if(escape==null&&c==':'&&MarkdownPlainText.NeedsEmojiColonEscape(line,i))escape="\\:";
        if(escape==null)continue;
        length+=escape.Length-1;
        if(!write)continue;
        if(result==null)result=new StringBuilder(line.Length+16);
        result.Append(line,copied,i-copied).Append(escape);
        copied=i+1;
    }
    if(result!=null)result.Append(line,copied,count-copied);
    return length;
}
static string LiteralEntity(char c,bool blank,bool orderedPunctuation){
    if(blank)return c==' '?"&#32;":"&#9;";
    if(orderedPunctuation)return c=='.'?"&#46;":"&#41;";
    switch(c){
        case '&':return "&amp;";case '#':return "&#35;";case '<':return "&lt;";case '>':return "&gt;";
        case '*':return "&#42;";case '_':return "&#95;";case '~':return "&#126;";
        case '[':return "&#91;";case ']':return "&#93;";case '`':return "&#96;";
        case '-':return "&#45;";case '+':return "&#43;";case '=':return "&#61;";
        case '$':return "&#36;";case '|':return "&#124;";case '\\':return "&#92;";
        default:return null;
    }
}
static string ReadableText(FlowDocument document){var result=new StringBuilder();PlainBlocks(document.Blocks,result);if(result.Length>0)result.Length--;return Canonical(result.ToString());}
static void PlainBlocks(BlockCollection blocks,StringBuilder result){PlainBlocks(blocks,result,0);}
static void PlainBlocks(BlockCollection blocks,StringBuilder result,int depth){foreach(Block block in blocks){if(MarkdownWriter.IsAutoTableGap(block))continue;var paragraph=block as Paragraph;if(paragraph!=null){result.Append(ParagraphBody(paragraph.Inlines)).Append('\n');}else if(block is Section)PlainBlocks(((Section)block).Blocks,result,depth);else if(block is System.Windows.Documents.List){var list=(System.Windows.Documents.List)block;int number=list.StartIndex;foreach(ListItem item in list.ListItems){var content=new StringBuilder();PlainBlocks(item.Blocks,content,depth+1);string task=item.Tag as string;bool isTask=MarkdownWriter.TaskItem(item);string marker=isTask?(task=="task:x"?"☑ ":"☐ "):list.MarkerStyle==TextMarkerStyle.Decimal?(number+". "):list.MarkerStyle==TextMarkerStyle.None?"":"- ";result.Append(new string(' ',depth*2)).Append(marker).Append(content);number++;}}else if(block is Table){foreach(TableRowGroup group in ((Table)block).RowGroups)foreach(TableRow row in group.Rows){bool first=true;foreach(TableCell cell in row.Cells){if(!first)result.Append('\t');first=false;var content=new StringBuilder();PlainBlocks(cell.Blocks,content,depth);result.Append(content.ToString().TrimEnd('\n').Replace("\n"," "));}result.Append('\n');}}}}

void BuildTextQuickButton(){
    var row=statusBar==null?null:statusBar.Child as DockPanel;if(row==null)return;
    var txtGlyph=Ui.CenteredInkIcon("txtDoc",16,0.5);txtGlyph.Margin=new Thickness(0,0,4,0);txtGlyph.VerticalAlignment=VerticalAlignment.Center;
    var txtRow=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};txtRow.Children.Add(txtGlyph);txtRow.Children.Add(new TextBlock {Text="TXT",VerticalAlignment=VerticalAlignment.Center,RenderTransform=new System.Windows.Media.TranslateTransform(0,1)});txtRow.RenderTransform=new System.Windows.Media.TranslateTransform(-0.5,0);quickTextLabel=txtRow;
    quickText=new Button {Content=quickTextLabel,Focusable=false,UseLayoutRounding=true,SnapsToDevicePixels=true,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
    quickText.Style=(Style)Resources["FormatViewButton"];quickText.Margin=new Thickness(0);
    quickText.ToolTip=TextToggleTip();
    System.Windows.Automation.AutomationProperties.SetName(quickText,T("TXT 모드"));
    quickText.Click+=delegate{ToggleTextMode();};
    DockPanel.SetDock(quickText,Dock.Right);
    row.Children.Insert(Math.Max(0,row.Children.Count-1),quickText);
    statusBar.SizeChanged+=delegate{UpdateTextModeButtonLayout();};
    UpdateTextModeButtonLayout();UpdateTextModeMenu();PolishToolbar();
}
void UpdateTextModeButtonLayout(){
    if(quickText==null)return;
    FrameworkElement host=topBarHost!=null&&topBarHost.ActualWidth>0?topBarHost:statusBar;
    double width=host==null?0:host.ActualWidth;
    if(width<=0)return;
    bool compact=width<Ui.CompactToggleHostWidth;
    if(compact==quickTextCompact)return;
    quickTextCompact=compact;
    if(compact){
        if(quickTextIcon==null){quickTextIcon=Ui.CenteredInkIcon("txtT",14,0.5);quickTextIcon.HorizontalAlignment=HorizontalAlignment.Center;}
        quickText.Padding=new Thickness(0);quickText.MinWidth=Ui.CompactToggleBox;quickText.Content=quickTextIcon;
    }else{
        quickText.ClearValue(Control.PaddingProperty);quickText.ClearValue(FrameworkElement.MinWidthProperty);quickText.Content=quickTextLabel;SyncViewButtonWidths();
    }
}
void ToggleTextMode(){
    if(!MustQueueEditorAction()){ToggleTextModeNow();return;}
    UpdateTextModeMenu();
    RunAfterEditorComposition("toggle text mode",delegate{if(!StoreGuardLive())ToggleTextModeNow();},onDropped:UpdateTextModeMenu);
}
void ToggleTextModeNow(){if(documentOperationBusy||(SaveAlreadyPending&&!saveConversionDeferred)||source==null||source.Document==null){UpdateTextModeMenu();return;}bool beforeEditing=editing,beforePreview=preview.IsChecked==true;FinishComposition();if(source.Document.TextLength>=256*1024){QueueModeConversion(beforeEditing,beforePreview);UpdateTextModeMenu();return;}if(!editing)SetMode(true);bool beforeMode=PlainText;string before=text;int caret;string after=ConvertModeText(before,beforeMode,source.CaretIndex,T("[이미지: "),CancellationToken.None,out caret);CommitTextMode(beforeMode,before,after,caret,beforeEditing,beforePreview);}
static string ConvertModeText(string before,bool beforeMode,int rawCaret,string imageLabel,CancellationToken cancellation,out int caret,LiteralOutput output=null){
    if(beforeMode){
        caret=Math.Min(rawCaret,before.Length);
        return LiteralMarkdownCore(before,cancellation,output);
    }
    var input=new MarkdownPlainText.ModeSource(before);
    string after=input.Bare?before:input.Plain(imageLabel);
    cancellation.ThrowIfCancellationRequested();
    caret=MapPlainCaret(input,rawCaret,imageLabel,input.Bare?null:after);
    return after;
}

sealed class SaveConversionSnapshot {
    internal readonly object RecoveryVersion=new object();
    internal DocumentTab Document;
    internal string Before,After,Newline,Path;
    internal bool BeforeMode,BeforeEditing,BeforePreview,Dirty;
    internal int Caret;
    internal NewlineConverter.SelectionState Selection;
    internal object Marks;
}
bool saveConversionDeferred;
SaveConversionSnapshot heldSaveConversion,heldImageRewrite;
SaveConversionSnapshot HeldConversion(DocumentTab state){
    var held=heldSaveConversion;
    return held!=null&&held.Document==state?held:null;
}
SaveConversionSnapshot RecoverySnapshotUntilSaveCommit(DocumentTab state){
    if(!saveRewriteLocked)heldImageRewrite=null;
    return heldImageRewrite!=null&&heldImageRewrite.Document==state?heldImageRewrite:HeldConversion(state);
}
void CommitTextMode(bool beforeMode,string before,string after,int caret,bool beforeEditing,bool beforePreview,bool forSave=false,string normalizedNewline=null,LiteralOutput prepared=null,bool queued=false){
    if(normalizedNewline==null||normalizedNewline!=documentNewline){
        after=NormalizeBufferNewlines(after,documentNewline,CancellationToken.None);
        prepared=null;
    }
    BeginViewTransition();CancelEditorRefresh();
    var doc=source==null?null:source.Document;
    object beforeMarks=LineMarks.Capture(doc);
    DocumentHistory.Edit modeEdit=null;
    if(forSave||saveConversionDeferred){
        heldSaveConversion=new SaveConversionSnapshot {Document=activeDocument,Before=before,After=after,Newline=documentNewline,Path=path,
            BeforeMode=beforeMode,BeforeEditing=beforeEditing,BeforePreview=beforePreview,Dirty=TabHasUnsavedChanges(activeDocument),
            Caret=source.CaretIndex,Selection=NewlineConverter.SelectionState.Capture(source),Marks=beforeMarks};
    }else modeEdit=History.Record(before,after,beforeMode,!beforeMode);
    bool changed=modeEdit==null?!String.Equals(before,after,StringComparison.Ordinal):modeEdit.Removed.Length!=0||modeEdit.Inserted.Length!=0;
    textMode=!beforeMode;if(changed)text=after;SetPreviewSilently(false);RenderSurface(changed,prepared);
    bool layoutOnUnlock=queued&&!forSave&&!saveConversionDeferred&&documentOperationBusy&&caret==0&&source.VerticalOffset==0&&source.HorizontalOffset==0;
    if(!layoutOnUnlock)LayoutMode();
    LineMarks.KeepSnapshot(doc,modeEdit,beforeMarks);
    RunWithoutNavigationHistory(delegate{if(PlainText)source.CaretIndex=ActualSourceOffset(after,caret);else PlaceLiveLiteralCaret(before,caret);});
    source.Focus();PositionCaretAfterTextModeChange(layoutOnUnlock);UpdateTextModeMenu();CaptureTab();
    if(!forSave&&!saveConversionDeferred)LargeHeapTrim.Released((long)(before==null?0:before.Length)+(after==null?0:after.Length));
}
void PositionCaretAfterTextModeChange(bool layoutOnUnlock=false){
    if(!layoutOnUnlock)PositionCaretInView();
    var token=CaptureModeConversionToken();int transition=viewTransitionVersion;
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
        try{if(ModeConversionIdentityCurrent(token))PositionCaretInView();}
        finally{EndViewTransitionIfCurrent(transition);}
    }));
}
sealed class ModeConversionToken {
    internal DocumentTab Tab;
    internal int TabSwitch;
    internal int View;
    internal SourceEditor Editor;
    internal object Document;
    internal object Version;
}
ModeConversionToken CaptureModeConversionToken(){
    var document=source==null?null:source.Document;
    return new ModeConversionToken {
        Tab=activeDocument,
        TabSwitch=tabSwitchGeneration,
        View=viewGeneration,
        Editor=source,
        Document=document,
        Version=document==null?null:document.Version
    };
}
bool ModeConversionIdentityCurrent(ModeConversionToken token){
    return token!=null&&!fileOpenClosed&&token.Tab!=null&&documents.Contains(token.Tab)&&Object.ReferenceEquals(token.Tab,activeDocument)&&token.TabSwitch==tabSwitchGeneration&&token.Editor!=null&&Object.ReferenceEquals(token.Editor,source)&&token.Document!=null&&source!=null&&Object.ReferenceEquals(token.Document,source.Document);
}
bool ModeConversionTokenCurrent(ModeConversionToken token){
    return ModeConversionIdentityCurrent(token)&&token.View==viewGeneration&&token.Version!=null&&Object.ReferenceEquals(token.Version,source.Document.Version);
}
sealed class ModeConversionResult {internal string Before,After;internal int Caret;internal LiteralOutput Prepared;}
#if PROBES
Func<Task<ModeConversionResult>,Task<ModeConversionResult>> SaveConversionWorkProbe;
#endif
static void ObserveAbandonedSaveConversion(Task work){
    work.ContinueWith(delegate(Task abandoned){GC.KeepAlive(abandoned.Exception);},
        CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
}
static async Task<ModeConversionResult> AwaitSaveConversionAsync(Task<ModeConversionResult> work,CancellationToken cancellation){
    var cancelled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    using(cancellation.Register(delegate{cancelled.TrySetResult(true);})){
        if(await Task.WhenAny(work,cancelled.Task)!=work){
            ObserveAbandonedSaveConversion(work);
            throw new OperationCanceledException(cancellation);
        }
    }
    return await work;
}
Task ConvertTextModeAsync(CancellationToken cancellation,bool? queuedBeforeEditing=null,bool? queuedBeforePreview=null){
    return ConvertTextModeCoreAsync(cancellation,queuedBeforeEditing,queuedBeforePreview,null);
}
async Task ConvertTextModeCoreAsync(CancellationToken cancellation,bool? queuedBeforeEditing=null,bool? queuedBeforePreview=null,ModeConversionToken ownership=null,bool forSave=false){
    try{
    bool beforeEditing=queuedBeforeEditing.HasValue?queuedBeforeEditing.Value:editing,beforePreview=queuedBeforePreview.HasValue?queuedBeforePreview.Value:preview.IsChecked==true;
    FinishComposition();
    ModeConversionToken token=ownership??CaptureModeConversionToken();
    var document=token.Document as ICSharpCode.AvalonEdit.Document.TextDocument;
    if(!ModeConversionTokenCurrent(token)||document==null){ReportAbortedTextConversion();return;}
    bool beforeMode=PlainText;int rawCaret=source.CaretIndex;
    int patchLines=beforeMode&&!forSave&&!saveConversionDeferred&&CanPatchLiteral()?document.LineCount:0;
    object version=token.Version;
    var snapshot=document.CreateSnapshot();
    var previous=History.Next(false);
    string retained=previous!=null&&previous.At==0&&previous.Inserted!=null&&previous.Inserted.Length==snapshot.TextLength
        ?previous.Inserted:documentText;
    EnsureFileOpenOverlay();fileOpenLabel.Text=T("형식 변환 중…");
    string imageLabel=T("[이미지: "),targetNewline=documentNewline;
    if(targetNewline!="\n"&&targetNewline!="\r"&&targetNewline!="\r\n")targetNewline=null;
    var work=Task.Run(delegate{
        string before;
        if(SavedBaseline.SourceMatchesString(snapshot,retained))before=retained;
        else if(snapshot.TextLength>=SavedBaseline.LargeThresholdChars){
            var buffer=new ExactTextBuffer(snapshot.TextLength);
            buffer.Append(snapshot,0,snapshot.TextLength);
            before=buffer.Finish();
        }else before=snapshot.Text;
        cancellation.ThrowIfCancellationRequested();
        int caret;
        var output=beforeMode&&before.Length>=SavedBaseline.LargeThresholdChars?new LiteralOutput(before,true):null;
        string after=ConvertModeText(before,beforeMode,rawCaret,imageLabel,cancellation,out caret,output);
        cancellation.ThrowIfCancellationRequested();
        if(targetNewline!=null&&(targetNewline!="\n"||beforeMode||Object.ReferenceEquals(before,after)))
            after=NormalizeBufferNewlines(after,targetNewline,cancellation);
        cancellation.ThrowIfCancellationRequested();
        return new ModeConversionResult {Before=before,After=after,Caret=caret,Prepared=output==null?null:output.Prepare(snapshot,after,patchLines,version,cancellation)};
    },cancellation);
#if PROBES
    if(forSave&&SaveConversionWorkProbe!=null)work=SaveConversionWorkProbe(work);
#endif
    var result=forSave?await AwaitSaveConversionAsync(work,cancellation):await work;
    cancellation.ThrowIfCancellationRequested();
    if(!ModeConversionTokenCurrent(token)){ReportAbortedTextConversion();return;}
    if(!editing)SetMode(true);
    CommitTextMode(beforeMode,result.Before,result.After,result.Caret,beforeEditing,beforePreview,forSave,targetNewline,result.Prepared,ownership!=null);
    }finally{UpdateTextModeMenu();}
}
void RestoreTextModeView(bool beforeEditing,bool beforePreview){
    if(editing!=beforeEditing)SetMode(beforeEditing);
    SetPreviewSilently(beforePreview);
    LayoutMode();UpdateTitle();
}

void FinishSaveConversion(DocumentTab state){
    var held=HeldConversion(state);
    if(held==null)return;
    heldSaveConversion=null;
    var edit=state.History.Record(held.Before,held.After,held.BeforeMode,!held.BeforeMode);
    var doc=state==activeDocument?(source==null?null:source.Document):(state.Source==null?null:state.Source.Document);
    LineMarks.KeepSnapshot(doc,edit,held.Marks);
    state.History.SealTypingRun();
    if(state==activeDocument)UpdateUndoRedoTools();
    LargeHeapTrim.Released((long)(held.Before==null?0:held.Before.Length)+(held.After==null?0:held.After.Length));
}
void RollbackSaveConversion(DocumentTab state){
    var held=HeldConversion(state);
    if(held==null)return;
    try{
        if(state==null||state!=activeDocument||!String.Equals(text,held.After,StringComparison.Ordinal))return;
        RestoreSaveConversion(held);
    }finally{heldSaveConversion=null;LargeHeapTrim.Released((long)(held.Before==null?0:held.Before.Length)+(held.After==null?0:held.After.Length));}
}
void RestoreSaveConversion(SaveConversionSnapshot held){
    BeginViewTransition();text=held.Before;textMode=held.BeforeMode;RestoreTextModeView(held.BeforeEditing,held.BeforePreview);Render();LayoutMode();
    LineMarks.Restore(source==null?null:source.Document,held.Marks);
    if(textGutter!=null)textGutter.InvalidateIfChanged();
    RunWithoutNavigationHistory(delegate{held.Selection.Restore(source);});
    source.Focus();PositionCaretAfterTextModeChange();UpdateTextModeMenu();CaptureTab();
}
void RollbackSaveConversionView(bool beforeEditing,bool beforePreview){
    bool held=HeldConversion(activeDocument)!=null;
    RollbackSaveConversion(activeDocument);
    if(!held)RestoreTextModeView(beforeEditing,beforePreview);
}

void ReportAbortedTextConversion(){if(!saveInProgress||Program.IsSelfTest)return;EnsureVisibleForeground();ShowDocumentNotice(T("저장할 수 없습니다.\n")+T("변환 중에 보기나 문서가 바뀌어 저장하지 못했습니다. 다시 저장해 주세요."),"MDNote");}

Border textBadge,statusBar;
void UpdateTextModeMenu(){if(textModeMenu!=null)textModeMenu.IsChecked=PlainText;if(quickText!=null){quickText.Tag=PlainText?"Active":null;quickText.ToolTip=TextToggleTip();}if(textBadge!=null)textBadge.Visibility=PlainText?Visibility.Visible:Visibility.Collapsed;if(statusBar!=null){if(PlainText)statusBar.SetResourceReference(Border.BackgroundProperty,"AccentSoft");else statusBar.ClearValue(Border.BackgroundProperty);}}
void SetAlwaysEditing(bool enabled){
    alwaysEditing=enabled;
    SyncOtherWindowPreferences(delegate(MainWindow window){
        if(window.savedPreferences!=null){window.savedPreferences.AlwaysEditing=alwaysEditing;window.lastPreferences=null;}
        if(window.alwaysEditMenu!=null)window.alwaysEditMenu.IsChecked=alwaysEditing;
    });
    if(alwaysEditMenu!=null)alwaysEditMenu.IsChecked=alwaysEditing;
    SavePreferences();
}
void SetNewDocumentsText(bool enabled){
    newDocumentsText=enabled;
    SyncOtherWindowPreferences(delegate(MainWindow window){
        if(window.savedPreferences!=null){window.savedPreferences.NewDocumentsText=newDocumentsText;window.lastPreferences=null;}
        if(window.newTextMenu!=null)window.newTextMenu.IsChecked=newDocumentsText;
    });
    if(newTextMenu!=null)newTextMenu.IsChecked=newDocumentsText;
    SavePreferences();
}
void BuildTextModeMenu(MenuItem menu){alwaysEditMenu=new MenuItem {Header="항상 수정 기능 활성화",IsCheckable=true,IsChecked=alwaysEditing};alwaysEditMenu.Click+=delegate{SetAlwaysEditing(alwaysEditMenu.IsChecked);};menu.Items.Insert(1,alwaysEditMenu);textModeMenu=new MenuItem {Header="TXT 모드",IsCheckable=true};textModeMenu.Click+=delegate{ToggleTextMode();UpdateTextModeMenu();};menu.Items.Insert(2,textModeMenu);newTextMenu=new MenuItem {Header="새 문서는 항상 TXT 모드 활성화",IsCheckable=true,IsChecked=newDocumentsText};newTextMenu.Click+=delegate{SetNewDocumentsText(newTextMenu.IsChecked);};menu.Items.Insert(3,newTextMenu);}
}}
