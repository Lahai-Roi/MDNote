using System;using System.Text;using System.Collections.Generic;using System.Text.RegularExpressions;using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
sealed class PasteNode {internal string Tag="",Text="",Raw="";internal List<PasteNode> Children=new List<PasteNode>();}
sealed class PasteStyle {internal bool Bold,ExplicitBold,Italic,Strike,Highlight,Underline,PreserveNewlines,PreserveSpaces;internal string Color="",Link="",Tags="";internal PasteStyle Copy(){return (PasteStyle)MemberwiseClone();}}
sealed class PasteChunk {internal string Text;internal PasteStyle Style;internal bool Break,Code,Dropped;}
static bool TryHtmlAttribute(string raw,string name,out string value){
    value=null;if(String.IsNullOrEmpty(raw))return false;
    int i=0,n=raw.Length;
    while(i<n&&raw[i]!='<')i++;
    if(i<n)i++;
    while(i<n&&char.IsWhiteSpace(raw[i]))i++;
    if(i<n&&raw[i]=='/')i++;
    while(i<n&&!char.IsWhiteSpace(raw[i])&&raw[i]!='>'&&raw[i]!='/')i++;
    while(i<n&&raw[i]!='>'){
        while(i<n&&(char.IsWhiteSpace(raw[i])||raw[i]=='/'))i++;
        if(i>=n||raw[i]=='>')break;
        int start=i;
        while(i<n&&!char.IsWhiteSpace(raw[i])&&raw[i]!='='&&raw[i]!='>'&&raw[i]!='/')i++;
        string attr=raw.Substring(start,i-start);
        while(i<n&&char.IsWhiteSpace(raw[i]))i++;
        string rawValue=null;
        if(i<n&&raw[i]=='='){
            i++;
            while(i<n&&char.IsWhiteSpace(raw[i]))i++;
            if(i<n&&(raw[i]=='"'||raw[i]=='\'')){
                char quote=raw[i++];int vStart=i;
                while(i<n&&raw[i]!=quote)i++;
                rawValue=raw.Substring(vStart,i-vStart);
                if(i<n)i++;
            }else{
                int vStart=i;
                while(i<n&&!char.IsWhiteSpace(raw[i])&&raw[i]!='>')i++;
                rawValue=raw.Substring(vStart,i-vStart);
            }
        }
        if(attr.Equals(name,StringComparison.OrdinalIgnoreCase)){
            value=rawValue==null?null:System.Net.WebUtility.HtmlDecode(rawValue);
            return true;
        }
    }
    return false;
}
static bool HtmlBoolAttribute(string raw,string name){string value;return TryHtmlAttribute(raw,name,out value);}
static string HtmlAttribute(string raw,string name){string value;return TryHtmlAttribute(raw,name,out value)&&value!=null?value:"";}
static bool PasteRowGroup(string tag){return tag=="tbody"||tag=="thead"||tag=="tfoot";}
static bool PasteOpenTag(List<PasteNode> path,string part,out string tag){
    var match=Regex.Match(part,@"^<\s*(/?)\s*([a-zA-Z0-9]+)");
    if(!match.Success){tag="";return false;}
    tag=match.Groups[2].Value.ToLowerInvariant();
    if(match.Groups[1].Length>0){
        for(int i=path.Count-1;i>=0;i--)if(path[i].Tag==tag){path.RemoveRange(i,path.Count-i);break;}
        return false;
    }
    if((tag=="li"||tag=="p")&&path.Count>0&&path[path.Count-1].Tag==tag)path.RemoveAt(path.Count-1);
    bool cell=tag=="td"||tag=="th",group=PasteRowGroup(tag);
    if(cell||tag=="tr"||group){
        int from=path.Count;
        for(int i=path.Count-1;i>=0;i--){
            string open=path[i].Tag;
            if(open=="table")break;
            if(PasteRowGroup(open)){if(group)from=i;break;}
            if(open=="tr"){if(!cell)from=i;if(!group)break;}
            if(open=="td"||open=="th"){from=i;if(cell)break;}
        }
        if(from<path.Count)path.RemoveRange(from,path.Count-from);
    }
    return true;
}
static bool PasteHasChildren(string part,string tag){return !part.EndsWith("/>")&&tag!="br"&&tag!="hr"&&tag!="img"&&tag!="meta"&&tag!="link"&&tag!="input"&&tag!="wbr"&&tag!="col"&&tag!="colgroup";}
static PasteNode ReadPasteHtml(string html){
    var root=new PasteNode();var path=new List<PasteNode>{root};
    foreach(Match token in Regex.Matches(html,@"<!--[\s\S]*?-->|<(?:[^'"">]|""[^""]*""|'[^']*')*>|[^<]+")){
        string part=token.Value;if(part.StartsWith("<!--"))continue;
        if(!part.StartsWith("<")){path[path.Count-1].Children.Add(new PasteNode {Text=System.Net.WebUtility.HtmlDecode(part)});continue;}
        string tag;if(!PasteOpenTag(path,part,out tag))continue;
        var node=new PasteNode {Tag=tag,Raw=part};var parent=path[path.Count-1];
        if((tag=="ul"||tag=="ol")&&(parent.Tag=="ul"||parent.Tag=="ol")){
            PasteNode owner=null;
            for(int k=parent.Children.Count-1;k>=0;k--)if(parent.Children[k].Tag=="li"){owner=parent.Children[k];break;}
            if(owner==null){owner=new PasteNode {Tag="li"};parent.Children.Add(owner);}
            owner.Children.Add(node);
        }else parent.Children.Add(node);
        if(PasteHasChildren(part,tag))path.Add(node);
    }
    return root;
}
static bool PasteHasButton(PasteNode n,int depth){if(n.Tag=="button")return true;if(depth>64)return false;foreach(var child in n.Children)if(PasteHasButton(child,depth+1))return true;return false;}
static bool PasteHoldsBlock(PasteNode n,int depth){if(depth>64)return false;foreach(var c in n.Children){if(PasteHidden(c))continue;if(PasteBlock(c)||PasteHoldsBlock(c,depth+1))return true;}return false;}
static bool PasteHidden(PasteNode n){return n.Tag=="script"||n.Tag=="style"||n.Tag=="head";}
static bool PasteBlock(PasteNode n){string tag=n.Tag;return tag=="html"||tag=="body"||tag=="p"||tag=="div"||tag=="section"||tag=="article"||tag=="header"||tag=="footer"||tag=="ul"||tag=="ol"||tag=="li"||tag=="blockquote"||tag=="pre"||tag=="table"||tag=="hr"||(tag.Length==2&&tag[0]=='h'&&tag[1]>='1'&&tag[1]<='6')||PasteHeadingLevel(n)>0;}
static int PasteHeadingLevel(PasteNode n){
    if(!HtmlAttribute(n.Raw,"role").Trim().Equals("heading",StringComparison.OrdinalIgnoreCase))return 0;
    int level;
    if(!Int32.TryParse(HtmlAttribute(n.Raw,"aria-level").Trim(),out level)||level<1||level>6)level=2;
    return level;
}
static bool PasteStyled(PasteStyle s){return s.Link.Length>0||s.Color.Length>0||s.Bold||s.Italic||s.Strike||s.Highlight||s.Underline||s.Tags.Length>0;}
static List<PasteChunk> PasteDropButtons(List<PasteChunk> chunks){
    var kept=new List<PasteChunk>(chunks.Count);bool pending=false,trimmed=false;
    for(int i=0;i<chunks.Count;i++){
        var chunk=chunks[i];
        if(chunk.Dropped){
            pending=true;
            if(kept.Count>0){
                var before=kept[kept.Count-1];
                if(!before.Break&&!before.Code&&before.Text.Length>0&&before.Text[before.Text.Length-1]==' '){
                    int j=i+1;while(j<chunks.Count&&chunks[j].Dropped)j++;
                    var next=j<chunks.Count?chunks[j]:null;
                    if(next==null||next.Break||(PasteStyled(before.Style)&&!next.Code&&!SamePasteStyle(before.Style,next.Style))){before.Text=before.Text.TrimEnd(' ');trimmed=true;}
                }
            }
            continue;
        }
        if(pending&&!chunk.Break&&!chunk.Code){
            if(kept.Count==0||kept[kept.Count-1].Break)chunk.Text=chunk.Text.TrimStart(' ');
            else{
                var prev=kept[kept.Count-1];
                if(!prev.Code&&prev.Text.Length>0&&prev.Text[prev.Text.Length-1]==' '&&chunk.Text.Length>0&&chunk.Text[0]==' ')chunk.Text=chunk.Text.TrimStart(' ');
                else if(!prev.Code&&chunk.Text.Length>0&&chunk.Text[0]==' '&&PasteStyled(chunk.Style)&&!SamePasteStyle(prev.Style,chunk.Style)){
                    chunk.Text=chunk.Text.TrimStart(' ');trimmed=true;
                    if(prev.Text.Length>0&&!PasteStyled(prev.Style))prev.Text+=" ";
                }
                if(trimmed&&!prev.Code&&prev.Text.Length>0&&prev.Text[prev.Text.Length-1]!=' '&&chunk.Text.Length>0&&chunk.Text[0]!=' '&&".,;:!?)]}、。，！？）".IndexOf(chunk.Text[0])<0)
                    kept.Add(new PasteChunk {Text=" ",Style=new PasteStyle()});
            }
        }
        pending=false;trimmed=false;kept.Add(chunk);
    }
    return kept;
}
[ThreadStatic] static bool softPasteLiteral;
static string PasteLiteral(string value){return PasteLiteral(value,true);}
static string PasteLiteral(string value,bool canStartBlock,bool escapeDollar=false,bool escapeEquals=false){if(softPasteLiteral)return FullSoftLiteral(value,canStartBlock&&!pasteInTableCell,true,false,false,true,escapeDollar,escapeEquals);string literal=FullLiteralMarkdown(value);return pasteInTableCell?literal.Replace("&#124;","|"):literal;}
static string RelaxPasteBrackets(string markdown){
    if(markdown==null||markdown.IndexOf("\\[",StringComparison.Ordinal)<0&&markdown.IndexOf("\\]",StringComparison.Ordinal)<0||markdown.Length>256*1024)return markdown;
    try{
        string[] lines=markdown.Split('\n');
        string[] trimmed=new string[lines.Length];
        for(int i=0;i<lines.Length;i++)trimmed[i]=lines[i].TrimEnd('\r');
        bool[] verbatim=new bool[lines.Length],skipNested=new bool[lines.Length];
        MarkdownLivePreview.WalkBlocks(trimmed,0,delegate(MarkdownLivePreview.ArrayBlockLine entry){
            if(entry.Block.InFence||entry.Block.InMath||entry.Block.InHtmlPre||entry.Block.InFrontMatter)verbatim[entry.Index]=true;
            if(!entry.Block.InFence&&(entry.Block.InMath||entry.Block.InHtmlPre||entry.Block.InFrontMatter))skipNested[entry.Index]=true;
            return true;
        });
        char nestedFenceChar='\0';
        int nestedFence=0,nestedQuotes=0;
        for(int i=0;i<lines.Length;i++){
            if(skipNested[i])continue;
            bool nested=PasteStepNestedFence(trimmed[i],ref nestedFenceChar,ref nestedFence,ref nestedQuotes);
            if(nested||verbatim[i])continue;
            string line=lines[i];if(line.IndexOf('\\')<0)continue;
            string relaxed=Regex.Replace(line,@"\\([\[\]])",m=>MarkdownPlainText.PipeEscaped(line,m.Index)?m.Value:m.Groups[1].Value);
            if(relaxed!=line&&Canonical(MarkdownPlainText.Convert(relaxed.TrimEnd('\r')))==Canonical(MarkdownPlainText.Convert(line.TrimEnd('\r'))))lines[i]=relaxed;
        }
        return String.Join("\n",lines);
    }catch(Exception){return markdown;}
}
internal static string SoftLiteral(string value,bool canStartBlock=true){
    string minimal=MinimalLiteral(value,text=>FullSoftLiteral(text,canStartBlock,true,true),true,true);
    return CheckedPlainPasteLiteral(value,minimal,"","",false,canStartBlock);
}
static string FullSoftLiteral(string value){return FullSoftLiteral(value,false,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,literalInline,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline,bool allDelimiters){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,literalInline,allDelimiters,false,false);}
static bool LineHasHighlightPair(string value,int start,int end){
    int first=-1;
    for(int p=start;p+1<end;p++){
        if(value[p]=='='&&value[p+1]=='='){
            int run=p;
            while(p+1<end&&value[p+1]=='=')p++;
            if(p-run+1>=5)return true;
            if(first<0)first=p+1;
            else if(p>first)return true;
        }
    }
    return false;
}
static readonly Regex SoftLiteralEntity=new Regex(@"\G&#?[A-Za-z0-9]+;");
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline,bool allDelimiters,bool pasteInline,bool escapeDollar,bool forceEscapeEquals=false){
    var escaped=new StringBuilder(value.Length+8);
    Dictionary<int,int> spans=pasteInline?PasteBacktickSpans(value):null;
    int blockMarker=-1;
    bool escapeEquals=false;
    for(int i=0;i<value.Length;i++){
        if((i==0||value[i-1]=='\r'||value[i-1]=='\n')&&value[i]!='\r'&&value[i]!='\n'){
            int end=i+1;while(end<value.Length&&value[end]!='\r'&&value[end]!='\n')end++;
            if(canStartBlock){
                int marker=LiteralBlockMarker(i==0&&end==value.Length?value:value.Substring(i,end-i),escapeVerbatim);
                blockMarker=marker<0?-1:i+marker;
            }
            escapeEquals=forceEscapeEquals||(pasteInline&&LineHasHighlightPair(value,i,end));
        }
        char c=value[i];
        int close;
        if(c=='`'&&spans!=null&&spans.TryGetValue(i,out close)){
            escaped.Append(value,i,close-i);i=close-1;continue;
        }
        if(i==blockMarker||c=='\\'||c=='*'||c=='_'||c=='['||c==']'||c=='<'||c=='~'||(c=='&'&&SoftLiteralEntity.IsMatch(value,i))||(c==':'&&MarkdownPlainText.NeedsEmojiColonEscape(value,i))||(literalInline&&(c=='`'||c=='='||c=='$')&&(allDelimiters||i==0||value[i-1]!=c))||(pasteInline&&((escapeEquals&&c=='='&&i+1<value.Length&&value[i+1]=='=')||(c=='$'&&escapeDollar)||c=='`')))escaped.Append('\\');
        escaped.Append(c);
    }
    return escaped.ToString();
}
const string WhiteSpacePattern=@"^(?:normal|nowrap|pre|pre-wrap|pre-line|break-spaces)$";
static List<KeyValuePair<string,string>> CssDeclarations(string css){
    var result=new List<KeyValuePair<string,string>>();
    if(String.IsNullOrEmpty(css))return result;
    foreach(string declaration in css.Split(';')){
        int colon=declaration.IndexOf(':');
        if(colon<=0)continue;
        string name=declaration.Substring(0,colon).Trim().ToLowerInvariant();
        if(name.Length>0)result.Add(new KeyValuePair<string,string>(name,StripCssImportant(declaration.Substring(colon+1))));
    }
    return result;
}
static string CssValue(List<KeyValuePair<string,string>> declarations,string name,string valid){
    for(int i=declarations.Count-1;i>=0;i--)
        if(declarations[i].Key==name&&Regex.IsMatch(declarations[i].Value,valid,RegexOptions.IgnoreCase))return declarations[i].Value;
    return null;
}
static void ParseTextDecoration(List<KeyValuePair<string,string>> declarations,ref bool underline,ref bool strike){
    foreach(KeyValuePair<string,string> declaration in declarations){
        if(declaration.Key!="text-decoration"&&declaration.Key!="text-decoration-line")continue;
        var tokens=Regex.Matches(declaration.Value,@"(?<!\S)(?:none|underline|line-through|overline|blink)(?=\s|$)",RegexOptions.IgnoreCase);
        if(tokens.Count==0)continue;
        underline=false;strike=false;
        foreach(Match token in tokens){
            if(token.Value.Equals("underline",StringComparison.OrdinalIgnoreCase))underline=true;
            if(token.Value.Equals("line-through",StringComparison.OrdinalIgnoreCase))strike=true;
        }
    }
}
static string StripCssImportant(string value){return Regex.Replace(value,@"\s*!\s*important\s*$","",RegexOptions.IgnoreCase).Trim();}
static bool TryParseCssColor(string value,out Color parsed){
    parsed=default(Color);
    var hex=Regex.Match(value,@"^#(?:([0-9a-f])([0-9a-f])([0-9a-f])([0-9a-f])|([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2}))$",RegexOptions.IgnoreCase);
    if(hex.Success){
        byte[] part=new byte[4];
        for(int k=0;k<4;k++){
            string digits=hex.Groups[k+1].Success?hex.Groups[k+1].Value+hex.Groups[k+1].Value:hex.Groups[k+5].Value;
            part[k]=Byte.Parse(digits,System.Globalization.NumberStyles.AllowHexSpecifier);
        }
        if(part[3]==0)return false;
        parsed=new Color{A=part[3],R=part[0],G=part[1],B=part[2]};
        return true;
    }
    var rgb=Regex.Match(value,@"^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)(?:\s*,\s*((?:\d+(?:\.\d*)?|\.\d+)%?))?\s*\)$",RegexOptions.IgnoreCase);
    if(rgb.Success){
        double alpha;
        if(rgb.Groups[4].Success&&Double.TryParse(rgb.Groups[4].Value.TrimEnd('%'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out alpha)&&alpha==0)return false;
        parsed=new Color{A=255,R=Byte.Parse(rgb.Groups[1].Value),G=Byte.Parse(rgb.Groups[2].Value),B=Byte.Parse(rgb.Groups[3].Value)};
        return true;
    }
    parsed=(Color)ColorConverter.ConvertFromString(value);
    return parsed.A!=0;
}
static PasteStyle HtmlStyle(PasteNode node,PasteStyle parent){var style=parent.Copy();string tag=node.Tag,css=HtmlAttribute(node.Raw,"style");if(tag=="b"||tag=="strong"){style.Bold=true;style.ExplicitBold=true;}if(tag=="i"||tag=="em")style.Italic=true;if(tag=="mark")style.Highlight=true;if(tag=="sup"||tag=="sub"||tag=="kbd")style.Tags+=tag+",";var declarations=CssDeclarations(css);string w=CssValue(declarations,"font-weight",@"^(?:normal|bold|bolder|lighter|\d{1,4})$");if(w!=null){int number;bool cssBold=w.Equals("bold",StringComparison.OrdinalIgnoreCase)||w.Equals("bolder",StringComparison.OrdinalIgnoreCase)||(Int32.TryParse(w,out number)&&number>=600);style.Bold=cssBold;if(!cssBold)style.ExplicitBold=false;}string fontStyle=CssValue(declarations,"font-style",@"^(?:normal|italic|oblique(?:\s+\S.*)?)$");if(fontStyle!=null)style.Italic=fontStyle.Equals("italic",StringComparison.OrdinalIgnoreCase)||fontStyle.StartsWith("oblique",StringComparison.OrdinalIgnoreCase);
    bool ownUnderline=tag=="u"||tag=="ins",ownStrike=tag=="s"||tag=="del"||tag=="strike";
    ParseTextDecoration(declarations,ref ownUnderline,ref ownStrike);
    style.Underline=parent.Underline||ownUnderline;style.Strike=parent.Strike||ownStrike;
    string wv=CssValue(declarations,"white-space",WhiteSpacePattern);
    if(wv!=null){
        if(wv.Equals("pre",StringComparison.OrdinalIgnoreCase)||wv.Equals("pre-wrap",StringComparison.OrdinalIgnoreCase)||wv.Equals("break-spaces",StringComparison.OrdinalIgnoreCase)){
            style.PreserveNewlines=true;style.PreserveSpaces=true;
        }else if(wv.Equals("pre-line",StringComparison.OrdinalIgnoreCase)){
            style.PreserveNewlines=true;style.PreserveSpaces=false;
        }else if(wv.Equals("normal",StringComparison.OrdinalIgnoreCase)||wv.Equals("nowrap",StringComparison.OrdinalIgnoreCase)){
            style.PreserveNewlines=false;style.PreserveSpaces=false;
        }
    }
    string colorValue=CssValue(declarations,"color",@"^(?:#[0-9a-f]{3,8}|rgba?\([^)]*\)|[a-z]+)$");
    if(colorValue!=null){try{
        Color parsed;
        if(TryParseCssColor(colorValue,out parsed))style.Color=NeutralPasteColor(parsed)?"":"#"+parsed.R.ToString("X2")+parsed.G.ToString("X2")+parsed.B.ToString("X2");
    }catch(FormatException){}catch(ArgumentException){}catch(OverflowException){}}
    if(tag=="a"){Uri uri;string href=HtmlAttribute(node.Raw,"href");if(Uri.TryCreate(href,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https"||uri.Scheme=="mailto"))style.Link=uri.AbsoluteUri;}return style;
}
static string PastePlain(PasteNode root){var result=new StringBuilder();var nodes=new Stack<PasteNode>();nodes.Push(root);while(nodes.Count>0){var n=nodes.Pop();if(PasteHidden(n)||n.Tag=="button")continue;if(n.Tag=="br")result.Append('\n');else result.Append(n.Text);for(int i=n.Children.Count-1;i>=0;i--)nodes.Push(n.Children[i]);}return result.ToString();}
static void HtmlChunks(PasteNode node,PasteStyle parent,List<PasteChunk> chunks,int depth){if(node.Tag=="button"){chunks.Add(new PasteChunk {Text="",Style=parent,Dropped=true});return;}if(PasteHidden(node)||PasteMsoIgnore(node))return;if(depth>64){chunks.Add(new PasteChunk {Text=PastePlain(node),Style=parent});return;}var style=HtmlStyle(node,parent);if(node.Tag=="br"){chunks.Add(new PasteChunk {Break=true,Text="",Style=style});return;}if(node.Tag=="img"){chunks.Add(new PasteChunk {Text=HtmlAttribute(node.Raw,"alt"),Style=style});return;}if(node.Tag=="code"){chunks.Add(new PasteChunk {Text=Regex.Replace(PastePlain(node),@"\r\n?|\n"," "),Style=style,Code=true});return;}if(node.Tag==""){if(style.PreserveNewlines&&(node.Text.IndexOf('\n')>=0||node.Text.IndexOf('\r')>=0)){string[] parts=Regex.Split(node.Text,@"\r\n|\r|\n");for(int pi=0;pi<parts.Length;pi++){if(pi>0)chunks.Add(new PasteChunk {Break=true,Text="",Style=style});string piece=style.PreserveSpaces?parts[pi]:Regex.Replace(parts[pi],@"[\t ]+"," ");if(piece.Length>0)chunks.Add(new PasteChunk {Text=piece,Style=style});}}else{string value=style.PreserveSpaces?node.Text:Regex.Replace(node.Text,@"[\t\r\n ]+"," ");chunks.Add(new PasteChunk {Text=value,Style=style});}}foreach(var child in node.Children)HtmlChunks(child,style,chunks,depth+1);}
static bool SamePasteStyle(PasteStyle a,PasteStyle b){return a.Bold==b.Bold&&a.Italic==b.Italic&&SamePasteEnvelope(a,b);}
static bool SamePasteEnvelope(PasteStyle a,PasteStyle b){return a.Strike==b.Strike&&a.Highlight==b.Highlight&&a.Underline==b.Underline&&a.Tags==b.Tags&&a.Color==b.Color&&a.Link==b.Link;}
static void FoldPasteHeadingBreaks(List<PasteChunk> chunks){
    int count=0;bool pending=false;
    for(int i=0;i<chunks.Count;i++){
        var chunk=chunks[i];
        if(chunk.Break){
            while(count>0&&!chunks[count-1].Code){var prev=chunks[count-1];prev.Text=prev.Text.TrimEnd();if(prev.Text.Length>0)break;count--;}
            pending=true;continue;
        }
        if(pending){
            if(!chunk.Code){chunk.Text=chunk.Text.TrimStart();if(chunk.Text.Length==0)continue;}
            if(count>0){
                var prev=chunks[count-1];
                if(!prev.Code&&!chunk.Code&&SamePasteStyle(prev.Style,chunk.Style))chunk.Text=" "+chunk.Text;
                else chunks[count++]=new PasteChunk {Text=" ",Style=SamePasteEnvelope(prev.Style,chunk.Style)?prev.Style:new PasteStyle()};
            }
            pending=false;
        }
        chunks[count++]=chunk;
    }
    chunks.RemoveRange(count,chunks.Count-count);
}
static void CollapsePasteSpaces(List<PasteChunk> chunks){
    bool endsWithSpace=false;
    for(int i=0;i<chunks.Count;i++){
        var chunk=chunks[i];
        if(chunk.Break){endsWithSpace=false;continue;}
        if(chunk.Code||chunk.Style.PreserveSpaces){endsWithSpace=false;continue;}
        string text=chunk.Text;
        if(text.Length==0)continue;
        if(endsWithSpace&&text[0]==' '){
            text=text.Substring(1);
            chunk.Text=text;
            if(text.Length==0)continue;
        }
        endsWithSpace=text[text.Length-1]==' ';
    }
}
static void StripUniformCssBold(List<PasteChunk> chunks){
    bool any=false;
    for(int i=0;i<chunks.Count;i++){
        var c=chunks[i];
        if(c.Break||c.Code||String.IsNullOrWhiteSpace(c.Text))continue;
        any=true;
        if(!c.Style.Bold||c.Style.ExplicitBold)return;
    }
    if(!any)return;
    for(int i=0;i<chunks.Count;i++)if(!chunks[i].Break&&!chunks[i].Code)chunks[i].Style.Bold=false;
}
static string HtmlInline(List<PasteNode> nodes,PasteStyle style,bool heading){var chunks=new List<PasteChunk>();foreach(var node in nodes)HtmlChunks(node,style,chunks,0);bool dropped=false;foreach(var probe in chunks)if(probe.Dropped){dropped=true;break;}if(dropped)chunks=PasteDropButtons(chunks);if(heading)FoldPasteHeadingBreaks(chunks);CollapsePasteSpaces(chunks);if(heading||pasteInTableHeaderCell)StripUniformCssBold(chunks);
    var result=new StringBuilder();bool lineStart=!heading;bool escapeDollar=PasteLineHasDollarPair(chunks,0),escapeEquals=PasteLineHasHighlightPair(chunks,0);
    for(int i=0;i<chunks.Count;){
        var first=chunks[i];string link=first.Break?"":first.Style.Link;int end=i+1;
        while(end<chunks.Count&&!chunks[end].Break&&chunks[end].Style.Link==link)end++;
        if(first.Break){escapeDollar=PasteLineHasDollarPair(chunks,i+1);escapeEquals=PasteLineHasHighlightPair(chunks,i+1);}
        if(link.Length==0){
            bool nextSpace=NextChunkStartsWithSpace(chunks,end-1,false);
            result.Append(RenderPasteChunks(chunks.GetRange(i,end-i),ref lineStart,nextSpace,escapeDollar,escapeEquals));i=end;continue;
        }
        bool underline=true;
        for(int j=i;j<end;j++)if(chunks[j].Text.Length>0&&!chunks[j].Style.Underline){underline=false;break;}
        var inner=new List<PasteChunk>(end-i);
        for(int j=i;j<end;j++){
            var chunk=chunks[j];var copy=chunk.Style.Copy();copy.Link="";if(underline)copy.Underline=false;
            inner.Add(new PasteChunk {Text=chunk.Text,Style=copy,Code=chunk.Code});
        }
        bool innerLineStart=false;
        string label=RenderPasteChunks(inner,ref innerLineStart,false,escapeDollar,escapeEquals);int a=0,b=label.Length;
        while(a<b&&Char.IsWhiteSpace(label[a]))a++;
        while(b>a&&Char.IsWhiteSpace(label[b-1]))b--;
        result.Append(label.Substring(0,a));
        if(a<b){if(underline)result.Append("<ins>");result.Append('[').Append(label.Substring(a,b-a)).Append("](").Append(MarkdownCommands.SerializeLinkDestination(link)).Append(')');if(underline)result.Append("</ins>");lineStart=false;}
        result.Append(label.Substring(b));i=end;
    }
    return dropped?result.ToString().Trim(' '):result.ToString();
}
static Dictionary<int,int> PasteBacktickSpans(string value){
    if(value.IndexOf('`')<0)return null;
    var spans=new Dictionary<int,int>();
    var line=new List<KeyValuePair<int,int>>();
    int open=-1,length=0;
    for(int i=0;i<=value.Length;){
        if(i==value.Length||value[i]=='\r'||value[i]=='\n'){
            if(open<0)foreach(var span in line)spans.Add(span.Key,span.Value);
            line.Clear();open=-1;i++;continue;
        }
        if(value[i]!='`'){i++;continue;}
        int start=i;while(i<value.Length&&value[i]=='`')i++;
        if(open<0){open=start;length=i-start;}
        else if(i-start==length){line.Add(new KeyValuePair<int,int>(open,i));open=-1;}
    }
    return spans;
}
static bool PasteLineHasDollarPair(List<PasteChunk> chunks,int index){
    int count=0;
    for(int i=index;i<chunks.Count&&!chunks[i].Break;i++){
        if(chunks[i].Code)continue;
        string text=chunks[i].Text;
        for(int k=0;k<text.Length;k++)if(text[k]=='$')count++;
    }
    return count>=2;
}
static bool PasteLineHasHighlightPair(List<PasteChunk> chunks,int index){
    var line=new StringBuilder();
    for(int i=index;i<chunks.Count&&!chunks[i].Break;i++){
        if(chunks[i].Code){if(chunks[i].Text.Length>0)line.Append(' ');continue;}
        line.Append(chunks[i].Text);
    }
    return LineHasHighlightPair(line.ToString(),0,line.Length);
}
static bool NextChunkStartsWithSpace(List<PasteChunk> chunks,int index,bool followingStartsWithSpace){
    for(int j=index+1;j<chunks.Count;j++){
        var next=chunks[j];
        if(next.Break||next.Code)return false;
        if(next.Text.Length==0)continue;
        char c=next.Text[0];
        return char.IsWhiteSpace(c)||c=='\u00A0';
    }
    return followingStartsWithSpace;
}
static string RenderPasteChunks(List<PasteChunk> chunks,ref bool lineStart,bool followingStartsWithSpace=false,bool escapeDollar=false,bool escapeEquals=false){
    var result=new StringBuilder();MarkdownWriter.InlineEmphasis run=null;PasteStyle envelope=null;bool afterBreak=false;
    for(int i=0;i<chunks.Count;i++){
        var chunk=chunks[i];
        if(chunk.Break){if(run!=null)AppendPasteEnvelope(result,run,envelope);run=null;result.Append('\n');afterBreak=true;lineStart=true;continue;}
        string text=chunk.Text;if(i+1<chunks.Count&&!chunks[i+1].Break&&chunks[i+1].Code==chunk.Code&&SamePasteStyle(chunk.Style,chunks[i+1].Style)){var merged=new StringBuilder(text);while(i+1<chunks.Count&&!chunks[i+1].Break&&chunks[i+1].Code==chunk.Code&&SamePasteStyle(chunk.Style,chunks[i+1].Style))merged.Append(chunks[++i].Text);text=merged.ToString();}if(text.Length==0)continue;
        if(run==null||!SamePasteEnvelope(envelope,chunk.Style)){
            if(run!=null)AppendPasteEnvelope(result,run,envelope);
            run=new MarkdownWriter.InlineEmphasis();envelope=chunk.Style;
        }
        string lead="",trail="",rendered;
        if(chunk.Code){rendered=MarkdownWriter.InlineCode(text,pasteInTableCell);lineStart=false;}
        else{
            int first=0,last=text.Length;
            while(first<last&&char.IsWhiteSpace(text[first]))first++;
            while(last>first&&char.IsWhiteSpace(text[last-1]))last--;
            lead=text.Substring(0,first);trail=text.Substring(last);
            if(afterBreak&&!chunk.Style.PreserveSpaces&&lead.Trim(' ','\t','\r','\n').Length==0)lead="";
            string core=text.Substring(first,last-first);bool blockProbe=lineStart&&!PasteStyled(chunk.Style);
            if(blockProbe&&first<last){
                core=core.Replace('\u00A0',' ');
                bool hasSpaceAfter=trail.Length>0||NextChunkStartsWithSpace(chunks,i,followingStartsWithSpace);
                if(hasSpaceAfter){rendered=PasteLiteral(core+" ",true,escapeDollar,escapeEquals);if(rendered.EndsWith(" "))rendered=rendered.Substring(0,rendered.Length-1);}
                else rendered=PasteLiteral(core,true,escapeDollar,escapeEquals);
            }else rendered=PasteLiteral(core,blockProbe,escapeDollar,escapeEquals);
            if(first<last)lineStart=false;
        }
        afterBreak=false;
        run.Append(rendered,lead,trail,chunk.Style.Bold,chunk.Style.Italic);
    }
    if(run!=null)AppendPasteEnvelope(result,run,envelope);
    return result.ToString();
}
static void AppendPasteEnvelope(StringBuilder result,MarkdownWriter.InlineEmphasis run,PasteStyle s){
    string outerOpen="",outerClose="",innerOpen="",innerClose="";
    bool underline=run.HasContent&&s.Underline;
    if(s.Strike)innerOpen=innerClose="~~";
    if(s.Highlight){innerOpen="=="+innerOpen;innerClose+="==";}
    if(s.Tags.Length>0){
        string[] tags=s.Tags.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
        for(int t=tags.Length-1;t>=0;t--){innerOpen="<"+tags[t]+">"+innerOpen;innerClose+="</"+tags[t]+">";}
    }
    if(underline){innerOpen="<ins>"+innerOpen;innerClose+="</ins>";}
    if(s.Color!=""){outerOpen="<span style=\"color:"+s.Color+"\">";outerClose="</span>";}
    result.Append(run.Finish(outerOpen,outerClose,innerOpen,innerClose));
}
static string JoinPasteBlocks(List<string> blocks){var result=new StringBuilder();for(int i=0;i<blocks.Count;i++){if(i>0)result.Append(!String.IsNullOrWhiteSpace(blocks[i-1])&&!String.IsNullOrWhiteSpace(blocks[i])?"\n\n":"\n");result.Append(blocks[i]);}return result.ToString();}
static bool PasteIsListWrapper(PasteNode node,int depth){
    if(node==null||depth>16||PasteHidden(node))return false;
    if(node.Tag=="ul"||node.Tag=="ol")return true;
    if(node.Tag==""||node.Tag=="p"||node.Tag=="blockquote"||node.Tag=="pre"||node.Tag=="table"||node.Tag=="hr"||node.Tag=="button"||PasteHeadingLevel(node)>0)return false;
    for(int i=0;i<node.Children.Count;i++){
        var child=node.Children[i];
        if(PasteHidden(child)||PasteMsoIgnore(child))continue;
        if(child.Tag==""&&String.IsNullOrWhiteSpace(child.Text))continue;
        return PasteIsListWrapper(child,depth+1);
    }
    return false;
}
struct PasteOrderedState {internal char Delimiter;internal string MsoKey;}
static int PasteLeadingCheckbox(PasteNode node,int depth){
    if(node==null||depth>16||PasteHidden(node)||PasteMsoIgnore(node))return -1;
    if(node.Tag=="input")return HtmlAttribute(node.Raw,"type").Trim().Equals("checkbox",StringComparison.OrdinalIgnoreCase)?(PasteCheckboxChecked(node.Raw)?2:1):0;
    if(node.Tag=="")return String.IsNullOrWhiteSpace(node.Text)?-1:0;
    if(node.Tag=="button")return -1;
    if(depth>0&&node.Tag!="p"&&node.Tag!="div"&&node.Tag!="label"&&node.Tag!="span"&&node.Tag!="section"&&node.Tag!="article")return 0;
    foreach(var child in node.Children){int state=PasteLeadingCheckbox(child,depth+1);if(state>=0)return state;}
    return -1;
}
static bool PasteStartsWithRule(string block){
    if(String.IsNullOrEmpty(block))return false;
    int nl=block.IndexOf('\n');
    return MarkdownLivePreview.IsRule(nl<0?block:block.Substring(0,nl));
}
static int PasteLineIndentColumns(string line){
    int cols=0;
    for(int i=0;i<line.Length;i++){if(line[i]==' ')cols++;else if(line[i]=='\t')cols+=4;else break;}
    return cols;
}
static bool PasteStepNestedFence(string line,ref char fenceChar,ref int fenceLen,ref int fenceQuotes){
    int p=0,quotes=0;
    while(p<line.Length){
        while(p<line.Length&&(line[p]==' '||line[p]=='\t'))p++;
        if(p<line.Length&&line[p]=='>'){quotes++;p++;continue;}
        break;
    }
    if(fenceLen>0&&quotes<fenceQuotes){fenceLen=0;fenceChar='\0';fenceQuotes=0;}
    if(fenceLen==0){
        while(p<line.Length){
            while(p<line.Length&&(line[p]==' '||line[p]=='\t'))p++;
            if(p<line.Length&&line[p]=='>'){quotes++;p++;continue;}
            MarkdownLivePreview.ListPrefix item;
            if(MarkdownLivePreview.ReadList(line,p,out item)){p=item.Body;continue;}
            break;
        }
    }
    while(p<line.Length&&(line[p]==' '||line[p]=='\t'))p++;
    string rest=p>0?line.Substring(p):line;
    char ch;int len;bool tailBlank;
    if(MarkdownLivePreview.TryReadFence(rest,out ch,out len,out tailBlank)){
        if(fenceLen==0){fenceChar=ch;fenceLen=len;fenceQuotes=quotes;return true;}
        if(tailBlank&&ch==fenceChar&&len>=fenceLen){fenceLen=0;fenceChar='\0';fenceQuotes=0;return true;}
    }
    return fenceLen>0;
}
static string IndentPasteListContent(string content,int indentWidth){
    if(indentWidth<=0||content.IndexOf('\n')<0)return content;
    string pad=new string(' ',indentWidth);
    string[] lines=content.Split('\n');
    char fenceChar='\0';int fenceLen=0,fenceQuotes=0;
    var sb=new StringBuilder(content.Length+lines.Length*indentWidth);
    for(int i=0;i<lines.Length;i++){
        string line=lines[i];
        bool inFence=PasteStepNestedFence(line,ref fenceChar,ref fenceLen,ref fenceQuotes);
        if(i>0){
            sb.Append('\n');
            bool keepRule=!inFence&&MarkdownLivePreview.IsRule(line)&&PasteLineIndentColumns(line)+indentWidth>3;
            if(!keepRule)sb.Append(pad);
        }
        sb.Append(line);
    }
    return sb.ToString();
}
static bool PasteCheckboxChecked(string raw){return HtmlBoolAttribute(raw,"checked");}
static string HtmlChildren(PasteNode node,PasteStyle style,int depth,bool heading=false,bool inListItem=false){PasteOrderedState ignored;return HtmlChildren(node,style,depth,heading,inListItem,new PasteOrderedState(),out ignored);}
static string HtmlChildren(PasteNode node,PasteStyle style,int depth,bool heading,bool inListItem,PasteOrderedState initialOrdered,out PasteOrderedState trailingOrdered){trailingOrdered=new PasteOrderedState();if(depth>64)return PasteLiteral(PastePlain(node));var result=new List<StringBuilder>();var inline=new List<PasteNode>();bool previousMso=false;PasteOrderedState ordered=initialOrdered;foreach(var child in node.Children){if(PasteHidden(child))continue;if(PasteBlock(child)||PasteHoldsBlock(child,0)){if(inline.Count>0){string segment=HtmlInline(inline,style,heading);if(!String.IsNullOrWhiteSpace(segment)){result.Add(new StringBuilder(segment));previousMso=false;ordered=new PasteOrderedState();}inline.Clear();}bool mso=PasteMsoList(child);string msoKey=mso?MsoListSequence(HtmlAttribute(child.Raw,"style")):"";bool newOrderedRun=child.Tag=="ol"||(mso&&ordered.Delimiter!='\0'&&(String.IsNullOrEmpty(ordered.MsoKey)||!String.Equals(ordered.MsoKey,msoKey,StringComparison.OrdinalIgnoreCase)));char firstOrdered=newOrderedRun?MarkdownWriter.NextOrderedDelimiter(ordered.Delimiter):'.';PasteOrderedState blockOrdered;string block=HtmlBlock(child,style,depth+1,firstOrdered,out blockOrdered,inListItem,ordered);if((mso&&previousMso||inListItem&&PasteIsListWrapper(child,0)&&block.Length>0&&!PasteStartsWithRule(block))&&result.Count>0)result[result.Count-1].Append('\n').Append(block);else if(block.Length>0||((child.Tag=="p"||child.Tag=="div")&&PasteHeadingLevel(child)==0&&!PasteHasButton(child,0)))result.Add(new StringBuilder(block));previousMso=mso;if(block.Length>0){if(mso){if(blockOrdered.Delimiter!='\0')ordered=new PasteOrderedState {Delimiter=blockOrdered.Delimiter,MsoKey=msoKey};else if(String.IsNullOrEmpty(ordered.MsoKey)||!String.Equals(ordered.MsoKey,msoKey,StringComparison.OrdinalIgnoreCase))ordered=new PasteOrderedState();}else ordered=blockOrdered;}}else inline.Add(child);}if(inline.Count>0){string segment=HtmlInline(inline,style,heading);if(!String.IsNullOrWhiteSpace(segment)){result.Add(new StringBuilder(segment));ordered=new PasteOrderedState();}}trailingOrdered=ordered;var joined=new List<string>(result.Count);for(int i=0;i<result.Count;i++)joined.Add(result[i].ToString());return JoinPasteBlocks(joined);}
// Excel clipboard HTML can place <col> directly before <tr> without a row-group wrapper.
static void HtmlRows(PasteNode node,List<PasteNode> rows){var pending=new Stack<PasteNode>();pending.Push(node);while(pending.Count>0){var current=pending.Pop();if(current.Tag=="tr"){rows.Add(current);continue;}for(int i=current.Children.Count-1;i>=0;i--){var child=current.Children[i];if(child.Tag!=""&&child.Tag!="table")pending.Push(child);}}}
static string PasteOrderedMarker(int number,char delimiter){return MarkdownWriter.OrderedMarker(MarkdownLivePreview.ListDisplayNumber(number),delimiter);}
static bool PasteHasNonCodeStructure(PasteNode node,int depth){
    if(depth>32)return false;
    for(int i=0;i<node.Children.Count;i++){
        var c=node.Children[i];
        if(PasteHidden(c)||c.Tag=="button")continue;
        string t=c.Tag;
        if(t=="p"||t=="table"||t=="ul"||t=="ol"||t=="li"||t=="blockquote"||t=="hr"||t=="a"||t=="img"||(t.Length==2&&t[0]=='h'&&t[1]>='1'&&t[1]<='6')||PasteHeadingLevel(c)>0)return true;
        if(PasteHasNonCodeStructure(c,depth+1))return true;
    }
    return false;
}
static bool PasteIsPreBlock(PasteNode node){
    if(node.Tag=="pre")return true;
    if(node.Tag!="div")return false;
    string whiteSpace=CssValue(CssDeclarations(HtmlAttribute(node.Raw,"style")),"white-space",WhiteSpacePattern);
    if(whiteSpace==null||!whiteSpace.Equals("pre",StringComparison.OrdinalIgnoreCase))return false;
    return !PasteHasNonCodeStructure(node,0);
}
static bool PastePreHasLineDiv(PasteNode node){return PastePreHasLineDiv(node,0);}
static bool PastePreHasLineDiv(PasteNode node,int depth){
    if(depth>32)return false;
    for(int i=0;i<node.Children.Count;i++){
        var c=node.Children[i];
        if(PasteHidden(c)||c.Tag=="button")continue;
        if(c.Tag=="div")return true;
        if((c.Tag=="code"||c.Tag=="span")&&PastePreHasLineDiv(c,depth+1))return true;
    }
    return false;
}
static bool PastePreIsEmptyLineDiv(PasteNode node){
    int breaks=0;
    for(int i=0;i<node.Children.Count;i++){
        var c=node.Children[i];
        if(PasteHidden(c)||c.Tag=="button")continue;
        if(c.Tag=="br"){breaks++;continue;}
        if(c.Tag==""&&c.Text.Length==0)continue;
        return false;
    }
    return breaks<=1;
}
static bool PastePreIsLineSeparatorText(PasteNode node){
    if(node.Tag!=""||node.Text.Length==0)return false;
    bool hasBreak=false;
    for(int i=0;i<node.Text.Length;i++){
        char ch=node.Text[i];
        if(ch=='\r'||ch=='\n'){hasBreak=true;continue;}
        if(ch!=' '&&ch!='\t')return false;
    }
    return hasBreak;
}
static void AppendPastePrePlain(PasteNode node,StringBuilder result,ref bool hasLine,int depth){
    if(depth>64||!PastePreHasLineDiv(node)){
        string plain=PastePlain(node);
        if(plain.Length>0){result.Append(plain);hasLine=true;}
        return;
    }
    for(int i=0;i<node.Children.Count;i++){
        var child=node.Children[i];
        if(PasteHidden(child)||child.Tag=="button")continue;
        if(child.Tag=="div"){
            if(hasLine)result.Append('\n');
            if(!PastePreIsEmptyLineDiv(child)){
                if(PastePreHasLineDiv(child)){bool inner=false;AppendPastePrePlain(child,result,ref inner,depth+1);}
                else result.Append(PastePlain(child));
            }
            hasLine=true;
        }else if((child.Tag=="code"||child.Tag=="span")&&PastePreHasLineDiv(child)){
            AppendPastePrePlain(child,result,ref hasLine,depth+1);
        }else{
            if(PastePreIsLineSeparatorText(child))continue;
            string piece=child.Tag=="br"?"\n":PastePlain(child);
            if(piece.Length>0){result.Append(piece);hasLine=true;}
        }
    }
}
static string PastePrePlain(PasteNode node,out bool lineDivs){lineDivs=PastePreHasLineDiv(node);var result=new StringBuilder();bool hasLine=false;AppendPastePrePlain(node,result,ref hasLine,0);return result.ToString();}
static string FormatPasteHeading(int level,string body){string heading=Regex.Replace(body,@"(?<![ \t])(?:[ \t]*(?:\r\n?|\n))+[ \t]*"," ").Trim();return heading.Length==0||level==0?heading:new string('#',level)+" "+heading;}
static string HtmlBlock(PasteNode node,PasteStyle parent,int depth,char delimiter,out PasteOrderedState lastOrdered,bool inListItem=false,PasteOrderedState previousOrdered=default(PasteOrderedState)){
    lastOrdered=new PasteOrderedState();if(PasteHidden(node)||node.Tag=="button")return "";
    var style=HtmlStyle(node,parent);if(depth>64)return PasteLiteral(PastePlain(node));string tag=node.Tag;
    if(PasteIsPreBlock(node)){
        bool lineDivs;string raw=Canonical(PastePrePlain(node,out lineDivs));
        if(tag!="pre"&&raw.Length==0)return "";
        if(!lineDivs&&raw.EndsWith("\n",StringComparison.Ordinal))raw=raw.Substring(0,raw.Length-1);
        if(pasteInTableCell)return MarkdownWriter.TableCellCodeLines(raw);
        if(tag!="pre"&&raw.IndexOf('\n')<0)return PasteLiteral(raw,true,raw.IndexOf('$')!=raw.LastIndexOf('$'));
        int longest=2;foreach(Match tick in Regex.Matches(raw,"`+"))longest=Math.Max(longest,tick.Length);
        string fence=new string('`',longest+1);return fence+"\n"+raw+"\n"+fence;
    }
    if(tag=="hr")return pasteInTableCell?"":"---";
    if(tag=="p"&&PasteMsoList(node)){
        if(pasteInTableCell)return HtmlChildren(node,style,depth+1);
        char msoDelim;string msoBody=HtmlMsoList(node,style,depth+1,delimiter,out msoDelim);
        if(msoDelim!='\0')lastOrdered=new PasteOrderedState {Delimiter=msoDelim,MsoKey=MsoListSequence(HtmlAttribute(node.Raw,"style"))};
        return msoBody;
    }
    if(tag=="ul"||tag=="ol"){
        bool reversed=tag=="ol"&&HtmlBoolAttribute(node.Raw,"reversed");int itemCount=0;
        if(reversed)foreach(var item in node.Children)if(item.Tag=="li")itemCount++;
        int number=1;bool hasStart=tag=="ol"&&Int32.TryParse(HtmlAttribute(node.Raw,"start").Trim(),out number);
        if(!hasStart)number=reversed?Math.Max(1,itemCount):1;else if(!reversed&&number<1)number=1;
        var items=new StringBuilder();bool hasOrdered=false,prevLiteral=false,endedOrdered=false;int prevNumber=0;
        foreach(var item in node.Children){
            if(item.Tag!="li")continue;
            int explicitNumber;if(tag=="ol"&&Int32.TryParse(HtmlAttribute(item.Raw,"value").Trim(),out explicitNumber)&&(reversed||explicitNumber>0))number=explicitNumber;
            int checkbox=tag=="ul"?PasteLeadingCheckbox(item,0):0;
            bool isLiteral=reversed&&number<=0;
            string content=HtmlChildren(item,HtmlStyle(item,style),depth+1,false,!isLiteral);
            if(checkbox>0)content=content.TrimStart(' ','\t');
            bool sawLeadingRule=false;
            if(!pasteInTableCell){
                while(content.Length>0){
                    int firstBreak=content.IndexOf('\n');
                    string firstLine=firstBreak<0?content:content.Substring(0,firstBreak);
                    if(!MarkdownLivePreview.IsRule(firstLine))break;
                    if(items.Length>0)items.Append("\n\n");
                    items.Append(firstLine);
                    hasOrdered=false;endedOrdered=false;prevLiteral=true;sawLeadingRule=true;
                    content=firstBreak<0?"":content.Substring(firstBreak+1).TrimStart('\n');
                }
            }
            if(sawLeadingRule&&content.Length==0){
                if(reversed){if(number>Int32.MinValue)number--;}else if(number<Int32.MaxValue)number++;
                continue;
            }
            string marker;int indentWidth;
            if(pasteInTableCell){
                marker=MarkdownWriter.TableCellListMarker(tag=="ol"?(int?)number:null,checkbox>0?(bool?)(checkbox==2):null);
                indentWidth=0;
            }else if(tag=="ol"){
                if(isLiteral){marker=number.ToString(System.Globalization.CultureInfo.InvariantCulture)+"\\. ";indentWidth=0;hasOrdered=false;endedOrdered=false;}
                else{
                    if(hasOrdered)delimiter=MarkdownWriter.OrderedRunDelimiter(delimiter,prevNumber<Int32.MaxValue?prevNumber+1:Int32.MaxValue,number,true);
                    marker=PasteOrderedMarker(number,delimiter);indentWidth=marker.Length;hasOrdered=true;prevNumber=number;endedOrdered=true;
                }
            }else{marker=checkbox==2?"- [x] ":checkbox==1?"- [ ] ":"- ";indentWidth=2;}
            if(items.Length>0)items.Append(!pasteInTableCell&&(isLiteral||prevLiteral)?"\n\n":"\n");
            items.Append(marker).Append(IndentPasteListContent(content,indentWidth));
            prevLiteral=isLiteral;if(reversed){if(number>Int32.MinValue)number--;}else if(number<Int32.MaxValue)number++;
        }
        if(tag=="ol"&&endedOrdered)lastOrdered=new PasteOrderedState {Delimiter=delimiter,MsoKey=""};
        return items.ToString();
    }
    if(tag=="table"){
        string table=HtmlTable(node,style,depth+1);
        if(table==null)throw new FormatException();
        return table;
    }
    int level=tag.Length==2&&tag[0]=='h'&&tag[1]>='1'&&tag[1]<='6'?tag[1]-'0':PasteHeadingLevel(node);
    if(level>0){style.Bold=false;style.ExplicitBold=false;}
    bool transparent=level==0&&tag!="p"&&tag!="blockquote";PasteOrderedState childOrdered;
    string body=HtmlChildren(node,style,depth+1,level>0,inListItem&&transparent,transparent?previousOrdered:new PasteOrderedState(),out childOrdered);
    if(transparent)lastOrdered=childOrdered;
    if(tag=="blockquote"&&!pasteInTableCell)return "> "+body.Replace("\n","\n> ");
    return level>0?FormatPasteHeading(pasteInTableCell?0:level,body):body;
}
[ThreadStatic] static bool pasteInTableCell;
[ThreadStatic] static bool pasteInTableHeaderCell;
static string HtmlTable(PasteNode node,PasteStyle style,int depth){
    var captions=new List<string>();
    foreach(var child in node.Children)if(child.Tag=="caption"){
        string caption=HtmlChildren(child,HtmlStyle(child,style),depth);
        if(!String.IsNullOrWhiteSpace(caption))captions.Add(caption);
    }
    string body=HtmlTableBody(node,style,depth);
    if(body==null||captions.Count==0)return body;
    if(body.Length>0)captions.Add(body);
    return JoinPasteBlocks(captions);
}
static string HtmlTableBody(PasteNode node,PasteStyle style,int depth){
    var rows=new List<PasteNode>();HtmlRows(node,rows);
    if(!MarkdownWriter.PasteTableFits(rows.Count,1))return null;
    if(rows.Count==1){
        PasteNode singleCell=null;int cellCount=0;
        foreach(var cell in rows[0].Children){if(cell.Tag=="td"||cell.Tag=="th"){singleCell=cell;cellCount++;}}
        if(cellCount==1&&PasteSpan(singleCell,"colspan")==1&&PasteSpan(singleCell,"rowspan")==1)
            return HtmlChildren(singleCell,HtmlStyle(singleCell,style),depth);
    }
    var grids=new List<Dictionary<int,string>>(rows.Count);var carry=new List<int>();int columns=0;
    foreach(var row in rows){
        var placed=new Dictionary<int,string>();int column=0;
        foreach(var cell in row.Children){
            if(cell.Tag!="td"&&cell.Tag!="th")continue;
            while(column<carry.Count&&carry[column]>0){carry[column]--;column++;}
            int colspan=PasteSpan(cell,"colspan"),rowspan=PasteSpan(cell,"rowspan");
            if(!MarkdownWriter.PasteTableFits(rows.Count,column+colspan))return null;
            bool prevInCell=pasteInTableCell,prevInHeader=pasteInTableHeaderCell;
            pasteInTableCell=true;
            bool isHeaderCell=grids.Count==0;
            pasteInTableHeaderCell=isHeaderCell;
            var cellStyle=HtmlStyle(cell,style);
            if(isHeaderCell&&!cellStyle.ExplicitBold)cellStyle.Bold=false;
            string cellMarkdown;
            try{cellMarkdown=HtmlChildren(cell,cellStyle,depth);}
            finally{pasteInTableCell=prevInCell;pasteInTableHeaderCell=prevInHeader;}
            if(cellMarkdown.Length>0)placed[column]=cellMarkdown;
            if(rowspan>1){
                while(carry.Count<column+colspan)carry.Add(0);
                for(int k=0;k<colspan;k++)carry[column+k]=rowspan-1;
            }
            column+=colspan;
        }
        for(int next=column;next<carry.Count;next++)if(carry[next]>0){carry[next]--;column=next+1;}
        grids.Add(placed);if(column>columns)columns=column;
    }
    var cellsByRow=PasteGridRows(grids,columns);
    if(pasteInTableCell){var flattened=new List<string>(grids.Count);foreach(var cells in cellsByRow)flattened.Add(String.Join(" · ",cells));return String.Join("\n",flattened);}
    return MarkdownTableCommands.SerializeTableRows(cellsByRow,columns);
}
static IEnumerable<string[]> PasteGridRows(List<Dictionary<int,string>> grids,int columns){
    foreach(var placed in grids){
        var cells=new string[columns];
        foreach(var entry in placed)cells[entry.Key]=entry.Value;
        yield return cells;
    }
}
static int PasteSpan(PasteNode node,string name){int value;return Int32.TryParse(HtmlAttribute(node.Raw,name),out value)&&value>1?Math.Min(64,value):1;}
static string HtmlMsoList(PasteNode node,PasteStyle style,int depth,char initialDelimiter,out char lastOrdered){
    lastOrdered='\0';
    string raw=HtmlAttribute(node.Raw,"style");
    int level=1;Match marker=Regex.Match(raw,@"mso-list\s*:[^;]*?\blevel(\d+)",RegexOptions.IgnoreCase);
    if(marker.Success)Int32.TryParse(marker.Groups[1].Value,out level);
    if(level<1)level=1;if(level>9)level=9;
    string label=MsoListLabel(node).Trim();Match number=Regex.Match(label,@"^(\d+)[.)]");
    string bullet,levelText;
    string list=MsoListId(raw),sequence=MsoListSequence(raw);
    if(PasteListOrdered(list,level,number.Success,out levelText)){
        int shown=PasteMsoOwnNumber(label,levelText,level);
        char delimiter;int value=PasteListNumber(sequence+":"+level,shown,level==1?initialDelimiter:'.',out delimiter);
        bullet=PasteOrderedMarker(value,delimiter);if(level==1)lastOrdered=delimiter;
    }else bullet="- ";
    if(pasteListWidths==null)pasteListWidths=new Dictionary<string,int[]>(StringComparer.OrdinalIgnoreCase);
    int[] widths;if(!pasteListWidths.TryGetValue(sequence,out widths)){widths=new int[9];pasteListWidths[sequence]=widths;}
    int spaces=0;for(int i=0;i<level-1;i++)spaces+=widths[i]>0?widths[i]:2;
    widths[level-1]=bullet.Length;
    for(int i=level;i<widths.Length;i++){
        if(widths[i]==0)continue;
        widths[i]=0;if(pasteListCount!=null)pasteListCount.Remove(sequence+":"+(i+1));if(pasteListDelimiters!=null)pasteListDelimiters.Remove(sequence+":"+(i+1));
    }
    string indent=new string(' ',spaces);
    string body=HtmlChildren(node,style,depth+1).TrimStart(' ','\t',(char)0x00A0);
    return indent+bullet+body.Replace("\n","\n"+indent+new string(' ',bullet.Length));
}
static string MsoListId(string raw){Match id=Regex.Match(raw,@"mso-list\s*:\s*([a-z]+\d+)",RegexOptions.IgnoreCase);return id.Success?id.Groups[1].Value.ToLowerInvariant():"";}
static string MsoListSequence(string raw){Match id=Regex.Match(raw,@"mso-list\s*:[^;]*\blfo(\d+)",RegexOptions.IgnoreCase);return MsoListId(raw)+":"+(id.Success?id.Groups[1].Value:"");}
[ThreadStatic] static Dictionary<string,string> pasteListLevels;
[ThreadStatic] static Dictionary<string,string> pasteListTypes;
[ThreadStatic] static Dictionary<string,int> pasteListCount;
[ThreadStatic] static Dictionary<string,char> pasteListDelimiters;
[ThreadStatic] static Dictionary<string,int[]> pasteListWidths;
static string PasteCssValue(string body,string name){Match value=Regex.Match(body,@"(?:^|;)\s*"+Regex.Escape(name)+@"\s*:\s*([^;}]*)",RegexOptions.IgnoreCase);return value.Success?value.Groups[1].Value.Trim():"";}
static void ReadPasteListLevels(string html){
    pasteListLevels=null;pasteListTypes=null;pasteListCount=null;pasteListDelimiters=null;pasteListWidths=null;
    if(String.IsNullOrEmpty(html)||html.IndexOf("@list",StringComparison.OrdinalIgnoreCase)<0)return;
    var levels=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    var types=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    foreach(Match block in Regex.Matches(html,@"@list\s+(l\d+)\s*\{([^}]*)\}",RegexOptions.IgnoreCase))types[block.Groups[1].Value]=PasteCssValue(block.Groups[2].Value,"mso-list-type");
    foreach(Match block in Regex.Matches(html,@"@list\s+(l\d+)\s*:\s*level(\d+)\s*\{([^}]*)\}",RegexOptions.IgnoreCase))levels[block.Groups[1].Value+":"+block.Groups[2].Value]=PasteCssValue(block.Groups[3].Value,"mso-level-number-format")+"|"+PasteCssValue(block.Groups[3].Value,"mso-level-text");
    pasteListLevels=levels;pasteListTypes=types;
}
static bool PasteListOrdered(string list,int level,bool labelNumber,out string levelText){
    string definition,format="";levelText="";
    if(list.Length>0&&pasteListLevels!=null&&pasteListLevels.TryGetValue(list+":"+level,out definition)){
        int bar=definition.IndexOf('|');format=definition.Substring(0,bar).Trim().ToLowerInvariant();levelText=definition.Substring(bar+1).Trim();
    }
    if(format.Length>0)return format!="bullet"&&format!="none"&&format!="image";
    if(levelText.Length>0)return Regex.IsMatch(levelText,@"%\d");
    string type;
    if(list.Length>0&&pasteListTypes!=null&&pasteListTypes.TryGetValue(list,out type)&&Regex.IsMatch(type,@"num",RegexOptions.IgnoreCase))return true;
    return labelNumber;
}
static int PasteMsoOwnNumber(string label,string levelText,int level){
    var numbers=Regex.Matches(label,@"\d+");int index=-1;
    if(levelText.Length==0){if(numbers.Count==1)index=0;else if(numbers.Count==level)index=level-1;}
    else{
        var placeholders=Regex.Matches(levelText,@"%([1-9])(?![0-9])");
        if(placeholders.Count==numbers.Count)for(int i=0;i<placeholders.Count;i++)if(placeholders[i].Groups[1].Value[0]=='0'+level){if(index>=0)return 0;index=i;}
    }
    int value;
    return index>=0&&Int32.TryParse(numbers[index].Value,out value)&&value>0?value:0;
}
static int PasteListNumber(string key,int shown,char initialDelimiter,out char delimiter){
    if(pasteListCount==null)pasteListCount=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    if(pasteListDelimiters==null)pasteListDelimiters=new Dictionary<string,char>(StringComparer.OrdinalIgnoreCase);
    int last;bool hasLast=pasteListCount.TryGetValue(key,out last);
    if(!pasteListDelimiters.TryGetValue(key,out delimiter))delimiter=initialDelimiter;
    int value=shown;
    if(value<=0)value=hasLast&&last>0&&last<Int32.MaxValue?last+1:1;
    else if(hasLast&&last<Int32.MaxValue)delimiter=MarkdownWriter.OrderedRunDelimiter(delimiter,last+1,value,true);
    pasteListCount[key]=value;pasteListDelimiters[key]=delimiter;return value;
}
static string MsoListLabel(PasteNode node){return MsoListLabel(node,0);}
static string MsoListLabel(PasteNode node,int depth){
    if(depth>64)return "";
    if(PasteMsoIgnore(node))return PastePlain(node);
    foreach(var child in node.Children){string label=MsoListLabel(child,depth+1);if(label.Length>0)return label;}
    return "";
}
static bool PasteMsoList(PasteNode node){return node.Tag=="p"&&(Regex.IsMatch(HtmlAttribute(node.Raw,"style"),@"(?:^|;)\s*mso-list\s*:",RegexOptions.IgnoreCase)||PasteMsoIgnoreInside(node));}
static bool PasteMsoIgnore(PasteNode node){return Regex.IsMatch(HtmlAttribute(node.Raw,"style"),@"mso-list\s*:\s*Ignore",RegexOptions.IgnoreCase);}
static bool PasteMsoIgnoreInside(PasteNode node){var pending=new Stack<PasteNode>();pending.Push(node);while(pending.Count>0){var current=pending.Pop();foreach(var child in current.Children){if(PasteMsoIgnore(child))return true;pending.Push(child);}}return false;}
// CF_HTML fragment context may carry inherited styles outside the selected markup: https://learn.microsoft.com/en-us/windows/win32/dataxchg/html-clipboard-format
static string WrapClipboardFragment(string prefix,string fragment){
    var path=new List<PasteNode>();
    foreach(Match token in Regex.Matches(prefix,@"<!--[\s\S]*?-->|<(?:[^'"">]|""[^""]*""|'[^']*')*>")){
        string part=token.Value,tag;
        if(!part.StartsWith("<!--")&&PasteOpenTag(path,part,out tag)&&PasteHasChildren(part,tag))path.Add(new PasteNode {Tag=tag,Raw=part});
    }
    var result=new StringBuilder();foreach(var node in path)result.Append(node.Raw);result.Append(fragment);
    for(int i=path.Count-1;i>=0;i--)result.Append("</").Append(path[i].Tag).Append('>');
    return result.ToString();
}
static string ClipboardFragment(string html,bool preserveContext=false){int from=html.IndexOf("<!--StartFragment-->",StringComparison.OrdinalIgnoreCase),to=html.IndexOf("<!--EndFragment-->",StringComparison.OrdinalIgnoreCase);if(from>=0&&to>=from+20){string selected=html.Substring(from+20,to-from-20);return preserveContext?WrapClipboardFragment(html.Substring(0,from),selected):selected;}if(html.StartsWith("Version:",StringComparison.OrdinalIgnoreCase)){string header=html.Substring(0,Math.Min(html.Length,4096));byte[] bytes=null;foreach(string scope in new[]{"Fragment","HTML"}){Match start=Regex.Match(header,@"(?im)^Start"+scope+@":\s*(\d+)"),end=Regex.Match(header,@"(?im)^End"+scope+@":\s*(\d+)");int first,last;if(start.Success&&end.Success&&Int32.TryParse(start.Groups[1].Value,out first)&&Int32.TryParse(end.Groups[1].Value,out last)&&first>=0&&last>=first){if(bytes==null)bytes=Encoding.UTF8.GetBytes(html);if(last<=bytes.Length)try{var utf8=new UTF8Encoding(false,true);string selected=utf8.GetString(bytes,first,last-first);return preserveContext?WrapClipboardFragment(utf8.GetString(bytes,0,first),selected):selected;}catch(DecoderFallbackException){}}}}return html;}
static string ClipboardMarkdown(string html){
    string markdown;
    try{
        ReadPasteListLevels(html);
        markdown=MarkdownClipboard.NormalizeExternal(HtmlChildren(ReadPasteHtml(ClipboardFragment(html,true)),new PasteStyle(),0));
    }catch(Exception){return null;}
    return String.IsNullOrWhiteSpace(markdown)?null:markdown;
}
}}

