using System;using System.Text;using System.Collections.Generic;using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
class PasteNode {
    internal string Tag="",Text="";
    internal PasteAttributes Raw;
    internal PasteCss Css;
    internal PasteWordStyle Word {get{return Css==null?null:Css.Word;}}
    internal bool HasWordLabel;
    internal PasteNode First,Last,Previous,Next;
    internal void Clear(){
        Tag=Text="";Raw=new PasteAttributes();Css=null;HasWordLabel=false;
        First=Last=Previous=Next=null;
    }
    internal void AddText(string value){
        if(Tag!=""&&First==null&&Text.Length==0)Text=value;
        else Add(Raw.Store.Node("",value));
    }
    internal PasteNode FirstChild {
        get{
            if(Tag!=""&&Text.Length>0){First=Last=Raw.Store.Node("",Text);Text="";}
            return First;
        }
    }
    internal void Add(PasteNode child){
        if(FirstChild==null)First=child;else Last.Next=child;
        child.Previous=Last;Last=child;
    }
    internal PasteChildren Children {get{return new PasteChildren(FirstChild);}}
}
sealed class PasteLoose:PasteNode {internal PasteStyle Style;}
struct PasteListItem {internal PasteNode Node;internal PasteStyle Style;}
sealed class PasteListFrame {
    internal readonly List<PasteListItem> Entries=new List<PasteListItem>();
    internal readonly StringBuilder Items=new StringBuilder();
}
struct PasteChildren {
    PasteNode next,current;
    internal PasteChildren(PasteNode first){next=first;current=null;}
    public PasteChildren GetEnumerator(){return this;}
    public PasteNode Current {get{return current;}}
    public bool MoveNext(){current=next;if(current==null)return false;next=current.Next;return true;}
}
struct PasteStyle {
    internal bool Bold,ExplicitBold,Italic,Strike,Highlight,Underline,PreserveNewlines,PreserveSpaces,KeepWordLabel;
    internal string Color,Link,Tags;
    internal PasteChunks Work;
    internal static readonly PasteStyle Empty=new PasteStyle {Color="",Link="",Tags=""};
}
sealed class PasteChunk {internal string Text;internal PasteStyle Style;internal bool Break,Code,Dropped,SpaceAfter;}
sealed class PasteChunks:List<PasteChunk> {
    readonly List<PasteChunk> storage=new List<PasteChunk>();
    int used;
    internal readonly StringBuilder Result=new StringBuilder(),Label=new StringBuilder(),Merged=new StringBuilder();
    internal StringBuilder Literal;
    internal readonly MarkdownWriter.InlineEmphasis Run=new MarkdownWriter.InlineEmphasis();
    internal readonly Stack<PasteListFrame> Lists=new Stack<PasteListFrame>();
    Dictionary<string,string> links;
    internal string ResolveLink(string href){
        if(href.Length==0)return null;
        if(links==null)links=new Dictionary<string,string>(StringComparer.Ordinal);
        string link;
        if(!links.TryGetValue(href,out link)){
            Uri uri;
            if(Uri.TryCreate(href,UriKind.Absolute,out uri)&&(uri.Scheme=="http"||uri.Scheme=="https"||uri.Scheme=="mailto"))link=uri.AbsoluteUri;
            links.Add(href,link);
        }
        return link;
    }
    internal void Reset(){Clear();used=0;Result.Length=0;}
    internal PasteChunk Take(string text,PasteStyle style,bool br=false,bool code=false,bool dropped=false){
        if(used==storage.Count)storage.Add(new PasteChunk());
        var chunk=storage[used++];
        chunk.Text=text;chunk.Style=style;chunk.Break=br;chunk.Code=code;chunk.Dropped=dropped;chunk.SpaceAfter=false;
        return chunk;
    }
}
struct PasteAttribute {
    internal string Name,Value;
    internal int Start,Length;
}
sealed class PasteStorage {
    [ThreadStatic] static WeakReference<PasteStorage> spare;
    readonly List<PasteNode> slots=new List<PasteNode>();
    internal readonly List<PasteAttribute> Attributes=new List<PasteAttribute>();
    int used;
    string source,lastValue;
    PasteSlice last;
    internal static PasteStorage Rent(string html){
        PasteStorage store;
        if(spare!=null&&spare.TryGetTarget(out store))spare.SetTarget(null);
        else store=new PasteStorage();
        store.source=html;return store;
    }
    internal PasteNode Node(string tag,string text=""){
        if(used==slots.Count)slots.Add(new PasteNode());
        var node=slots[used++];node.Raw.Store=this;node.Tag=tag;node.Text=text;
        return node;
    }
    internal string Decode(PasteAttribute attr){
        if(attr.Length==0)return "";
        var key=new PasteSlice(source,attr.Start,attr.Length);
        if(lastValue!=null&&key.Equals(last))return lastValue;
        last=key;lastValue=System.Net.WebUtility.HtmlDecode(key.ToString());return lastValue;
    }
    internal void Reset(string html){
        while(used>0)slots[--used].Clear();
        Attributes.Clear();source=html;lastValue=null;last=new PasteSlice();
    }
    internal void Release(){
        Reset(null);
        if(spare==null)spare=new WeakReference<PasteStorage>(this);else spare.SetTarget(this);
    }
}
struct PasteAttributes {
    internal PasteStorage Store;
    internal int First,End;
    internal int Find(string name){
        for(int i=First;i<End;i++)if(Store.Attributes[i].Name==name)return i;
        return -1;
    }
}
static bool HtmlBoolAttribute(PasteAttributes raw,string name){return raw.Find(name)>=0;}
static string HtmlAttribute(PasteAttributes raw,string name){
    int index=raw.Find(name);
    if(index<0)return "";
    var attr=raw.Store.Attributes[index];
    if(attr.Value==null){
        attr.Value=raw.Store.Decode(attr);
        raw.Store.Attributes[index]=attr;
    }
    return attr.Value;
}
static bool PasteEquals(string text,int start,int end,string word){
    return end-start==word.Length&&String.Compare(text,start,word,0,word.Length,StringComparison.OrdinalIgnoreCase)==0;
}
static int PasteSkipSpace(string text,int start,int end){while(start<end&&Char.IsWhiteSpace(text[start]))start++;return start;}
static int PasteTrimEnd(string text,int start,int end){while(end>start&&Char.IsWhiteSpace(text[end-1]))end--;return end;}
static int PasteDigits(string text,int start,int end){while(start<end&&Char.IsDigit(text[start]))start++;return start;}
static bool PasteLetter(char c){return c>='a'&&c<='z'||c>='A'&&c<='Z';}
struct PasteToken {
    internal int Start,End,Name,NameEnd;
    internal bool Closing;
}
sealed class PasteTag {
    internal string Name;
    internal int Depth;
    int length;
    PasteTag child,next;
    PasteSlice lastText;
    string decoded;
    internal string Text(PasteSlice raw){
        if(decoded!=null&&raw.Equals(lastText))return decoded;
        string text=System.Net.WebUtility.HtmlDecode(raw.ToString());
        if(text.IndexOf('\u200B')>=0||text.IndexOf('\uFEFF')>=0)text=text.Replace("\u200B","").Replace("\uFEFF","");
        lastText=raw;decoded=text;return text;
    }
    static char Fold(char c){return c>='A'&&c<='Z'?(char)(c+32):c;}
    internal PasteTag Lookup(string source,PasteToken token){
        int start=token.Name,size=token.NameEnd-start;
        var parent=this;
        while(parent.length<size){
            int at=parent.length;
            char first=Fold(source[start+at]);
            PasteTag edge=parent.child,previous=null;
            while(edge!=null&&edge.Name[at]!=first){previous=edge;edge=edge.next;}
            if(edge==null){
                if(token.Closing)return null;
                parent.child=new PasteTag {Name=source.Substring(start,size).ToLowerInvariant(),length=size,next=parent.child};
                return parent.child;
            }
            at++;
            while(at<size&&at<edge.length&&edge.Name[at]==Fold(source[start+at]))at++;
            if(at==edge.length){parent=edge;continue;}
            if(token.Closing)return null;
            var branch=new PasteTag {Name=edge.Name,length=at,child=edge,next=edge.next};
            if(previous==null)parent.child=branch;else previous.next=branch;
            edge.next=null;parent=branch;
        }
        if(parent.Name.Length!=size){
            if(token.Closing)return null;
            parent.Name=parent.Name.Substring(0,size);
        }
        return parent;
    }
}
struct PasteOpen {
    internal PasteTag Type;
    internal PasteNode Node;
    internal PasteToken Token;
    internal int PreviousDepth,PreviousBoundary;
}
sealed class PasteReader {
    static readonly string[] attributeNames={"style","role","aria-level","href","alt","type","checked","reversed","start","value","rowspan","colspan"};
    readonly string html;
    readonly PasteStorage store;
    Dictionary<PasteSlice,PasteCss> styles;
    readonly PasteTag names=new PasteTag();
    readonly List<PasteOpen> path=new List<PasteOpen>();
    List<PasteOpen> ancestors;
    int position,boundary,limit,ancestor;
    bool crossesEnd;
    bool noComments,noEnd;
    bool[] canEnd;
    int suffix;
    internal PasteReader(string source,PasteStorage storage=null){html=source;store=storage;limit=html.Length;}
    int TagEnd(int start){
        if(noEnd||canEnd!=null&&!canEnd[start-suffix])return -1;
        char quote='\0';bool quotedEnd=false;
        for(int i=start+1;i<limit;i++){
            char c=html[i];
            if(quote!='\0'){
                if(c==quote)quote='\0';
                else if(c=='>')quotedEnd=true;
            }else if(c=='>')return i+1;
            else if(c=='\''||c=='"')quote=c;
        }
        if(ancestors!=null)return -1;
        if(!quotedEnd){noEnd=true;return -1;}
        // A failed outer tag may conceal complete tags inside its quotes.
        suffix=start;canEnd=new bool[html.Length-start];
        bool outside=false,single=false,dbl=false;
        for(int i=html.Length-1;i>=start;i--){
            char c=html[i];bool saved=outside;
            if(c=='>')outside=true;
            else if(c=='\''){outside=single;single=saved;}
            else if(c=='"'){outside=dbl;dbl=saved;}
            else if(c=='<')canEnd[i-start]=outside;
        }
        return -1;
    }
    bool Next(out PasteToken token){
        if(ancestors!=null&&ancestor<ancestors.Count){token=ancestors[ancestor++].Token;return true;}
        token=new PasteToken();
        while(position<limit){
            int start=position;
            if(html[start]!='<'){
                int next=html.IndexOf('<',start,limit-start);
                position=next<0?limit:next;
                token.Start=start;token.End=position;return true;
            }
            if(!noComments&&start+4<=limit&&html[start+1]=='!'&&html[start+2]=='-'&&html[start+3]=='-'){
                int close=html.IndexOf("-->",start+4,limit-start-4,StringComparison.Ordinal);
                if(ancestors!=null&&close<0){crossesEnd=true;return false;}
                if(close>=0){position=close+3;continue;}
                noComments=true;
            }
            int end=TagEnd(start);
            if(ancestors!=null&&end<0){crossesEnd=true;return false;}
            if(end<0){position++;continue;}
            position=end;
            int p=PasteSkipSpace(html,start+1,end);
            bool closing=html[p]=='/';
            if(closing)p=PasteSkipSpace(html,p+1,end);
            int name=p;
            if(p<end&&PasteLetter(html[p])){
                p++;
                while(p<end){
                    char c=html[p];
                    if(c==' '||c=='\t'||c=='\r'||c=='\n'||c=='\f'||c=='/'||c=='>')break;
                    p++;
                }
            }
            if(p==name)continue;
            token.Start=start;token.End=end;token.Name=name;token.NameEnd=p;token.Closing=closing;return true;
        }
        return false;
    }
    PasteCss ReadStyle(int start,int length){
        if(length==0)return null;
        if(styles==null)styles=new Dictionary<PasteSlice,PasteCss>();
        var raw=new PasteSlice(html,start,length);
        PasteCss css;
        if(!styles.TryGetValue(raw,out css)){
            string decoded=System.Net.WebUtility.HtmlDecode(raw.ToString());
            css=new PasteCss {Source=decoded,Word=ReadPasteWordStyle(decoded)};
            styles.Add(raw,css);
        }
        return css;
    }
    PasteAttributes ReadAttributes(PasteToken token,PasteNode node,out bool selfClosing){
        int p=token.NameEnd,end=token.End,first=node==null?0:store.Attributes.Count,seen=0;
        selfClosing=false;
        while(p<end&&html[p]!='>'){
            while(p<end&&Char.IsWhiteSpace(html[p]))p++;
            if(p>=end||html[p]=='>')break;
            if(html[p]=='/'){selfClosing=true;p++;continue;}
            selfClosing=false;
            int name=p;
            while(p<end&&!Char.IsWhiteSpace(html[p])&&html[p]!='='&&html[p]!='>'&&html[p]!='/')p++;
            int nameEnd=p;
            p=PasteSkipSpace(html,p,end);
            int start=p,length=0;
            if(p<end&&html[p]=='='){
                p=PasteSkipSpace(html,p+1,end);
                if(p<end&&(html[p]=='"'||html[p]=='\'')){
                    char quote=html[p++];start=p;
                    while(p<end&&html[p]!=quote)p++;
                    length=p-start;if(p<end)p++;
                }else{
                    start=p;
                    while(p<end&&!Char.IsWhiteSpace(html[p])&&html[p]!='>')p++;
                    length=p-start;
                }
            }
            if(node==null)continue;
            for(int k=0;k<attributeNames.Length;k++){
                if((seen&(1<<k))!=0||!PasteEquals(html,name,nameEnd,attributeNames[k]))continue;
                seen|=1<<k;
                if(attributeNames[k]=="style")node.Css=ReadStyle(start,length);
                else store.Attributes.Add(new PasteAttribute {Name=attributeNames[k],Start=start,Length=length});
                break;
            }
        }
        return node==null?new PasteAttributes():new PasteAttributes {Store=store,First=first,End=store.Attributes.Count};
    }
    void SkipRawText(string tag){
        int len=tag.Length;
        while(position<limit){
            int found=html.IndexOf("</",position,limit-position,StringComparison.Ordinal);
            if(found<0){position=limit;return;}
            int after=found+2+len;
            if(after<limit&&PasteEquals(html,found+2,after,tag)){
                char c=html[after];
                if(c=='>'||c=='/'||Char.IsWhiteSpace(c)){
                    int gt=html.IndexOf('>',after,limit-after);
                    position=gt<0?limit:gt+1;
                    return;
                }
            }
            position=found+2;
        }
    }
    void Close(int depth){
        while(path.Count>depth){
            int top=path.Count-1;var open=path[top];
            open.Type.Depth=open.PreviousDepth;boundary=open.PreviousBoundary;
            path.RemoveAt(top);
        }
    }
    static bool Group(string tag){return tag=="tbody"||tag=="thead"||tag=="tfoot";}
    static bool Void(string tag){return tag=="br"||tag=="hr"||tag=="img"||tag=="meta"||tag=="link"||tag=="input"||tag=="wbr"||tag=="col"||tag=="colgroup";}
    internal PasteNode Read(bool context){
        var root=context?null:store.Node("");
        path.Add(new PasteOpen {Node=root});
        PasteToken token;
        while(Next(out token)){
            if(token.Name==0){
                var current=path[path.Count-1];var owner=current.Node;
                if(!context&&owner.Tag!="button"&&!PasteHidden(owner)){
                    string text=(current.Type??names).Text(new PasteSlice(html,token.Start,token.End-token.Start));
                    if(text.Length>0)owner.AddText(text);
                }
                continue;
            }
            var type=names.Lookup(html,token);
            if(token.Closing){if(type!=null&&type.Depth!=0)Close(type.Depth);continue;}
            string tag=type.Name;
            if((tag=="li"||tag=="p")&&path[path.Count-1].Type==type)Close(path.Count-1);
            else if((tag=="dt"||tag=="dd")&&path[path.Count-1].Type!=null&&(path[path.Count-1].Type.Name=="dt"||path[path.Count-1].Type.Name=="dd"))Close(path.Count-1);
            bool cell=tag=="td"||tag=="th",group=Group(tag),structural=cell||tag=="tr"||group;
            if(structural)while(boundary>0){
                string open=path[boundary].Type.Name;
                if(open=="table"||open=="tr"&&cell||Group(open)&&!group)break;
                Close(boundary);
            }
            PasteNode node=null;
            bool selfClosing=false;
            if(!context){
                node=store.Node(tag);
                if(token.NameEnd<token.End-1){
                    node.Raw=ReadAttributes(token,node,out selfClosing);
                    if(PasteMsoIgnore(node)){
                        for(int k=path.Count-1;k>0&&!path[k].Node.HasWordLabel;k--)path[k].Node.HasWordLabel=true;
                    }
                }
                path[path.Count-1].Node.Add(node);
            }else if(html[token.End-2]=='/'){
                ReadAttributes(token,null,out selfClosing);
            }
            if(selfClosing||Void(tag))continue;
            if(tag=="script"||tag=="style"){SkipRawText(tag);continue;}
            path.Add(new PasteOpen {Type=type,Node=node,Token=token,PreviousDepth=type.Depth,PreviousBoundary=boundary});
            type.Depth=path.Count-1;
            if(structural||tag=="table")boundary=type.Depth;
        }
        return root;
    }
    internal PasteNode ReadSelection(int from,int to){
        var prefix=new PasteReader(html.Substring(0,from));
        prefix.Read(true);
        ancestors=prefix.path;ancestor=1;position=from+20;limit=to;
        for(int i=1;i<ancestors.Count;i++){
            string tag=ancestors[i].Type.Name;
            if(tag.IndexOf('\'')>=0||tag.IndexOf('"')>=0||tag.IndexOf('<')>=0){crossesEnd=true;break;}
        }
        if(!crossesEnd){
            var root=Read(false);
            if(!crossesEnd)return root;
        }
        string joined=prefix.Wrap(html,from+20,to-from-20);
        store.Reset(joined);
        return new PasteReader(joined,store).Read(false);
    }
    internal string Wrap(string fragment,int start,int count){
        if(path.Count==0)Read(true);
        if(path.Count==1)return fragment.Substring(start,count);
        int length=count;
        for(int i=1;i<path.Count;i++)length+=path[i].Token.End-path[i].Token.Start+path[i].Type.Name.Length+3;
        var result=new StringBuilder(length);
        for(int i=1;i<path.Count;i++)result.Append(html,path[i].Token.Start,path[i].Token.End-path[i].Token.Start);
        result.Append(fragment,start,count);
        for(int i=path.Count-1;i>0;i--)result.Append("</").Append(path[i].Type.Name).Append('>');
        return result.ToString();
    }
}
static bool PasteHasButton(PasteNode n,int depth){if(n.Tag=="button")return true;if(depth>64||n.First==null)return false;foreach(var child in n.Children)if(PasteHasButton(child,depth+1))return true;return false;}
static bool PasteHoldsBlock(PasteNode n,int depth){if(depth>64||n.First==null)return false;foreach(var c in n.Children){if(PasteHidden(c))continue;if(PasteBlock(c)||PasteHoldsBlock(c,depth+1))return true;}return false;}
static bool PasteHidden(PasteNode n){return n.Tag=="script"||n.Tag=="style"||n.Tag=="head";}
static bool PasteBlock(PasteNode n){
    string tag=n.Tag;
    switch(tag){
        case "":return false;
        case "html":case "body":case "p":case "div":case "section":case "article":case "header":case "footer":
        case "details":case "summary":
        case "ul":case "ol":case "li":case "blockquote":case "dl":case "dt":case "dd":case "pre":case "table":case "hr":return true;
    }
    return tag.Length==2&&tag[0]=='h'&&tag[1]>='1'&&tag[1]<='6'||PasteHeadingLevel(n)>0;
}
static int PasteHeadingLevel(PasteNode n){
    if(n.Raw.First==n.Raw.End)return 0;
    if(!HtmlAttribute(n.Raw,"role").Trim().Equals("heading",StringComparison.OrdinalIgnoreCase))return 0;
    int level;
    if(!Int32.TryParse(HtmlAttribute(n.Raw,"aria-level").Trim(),out level)||level<1||level>6)level=2;
    return level;
}
static bool PasteStyled(PasteStyle s){return s.Link.Length>0||s.Color.Length>0||s.Bold||s.Italic||s.Strike||s.Highlight||s.Underline||s.Tags.Length>0;}
static void PasteDropButtons(PasteChunks chunks){
    int count=0;bool pending=false,trimmed=false;
    for(int i=0;i<chunks.Count;i++){
        var chunk=chunks[i];
        if(chunk.Dropped){
            pending=true;
            if(count>0){
                var before=chunks[count-1];
                if(!before.Break&&!before.Code&&before.Text.Length>0&&before.Text[before.Text.Length-1]==' '){
                    var next=i+1<chunks.Count?chunks[i+1]:null;
                    if(next==null||next.Break||(PasteStyled(before.Style)&&!next.Code&&!SamePasteStyle(before.Style,next.Style))){before.Text=before.Text.TrimEnd(' ');trimmed=true;}
                }
            }
            continue;
        }
        if(pending&&!chunk.Break&&!chunk.Code){
            if(count==0||chunks[count-1].Break)chunk.Text=chunk.Text.TrimStart(' ');
            else{
                var prev=chunks[count-1];
                if(!prev.Code&&prev.Text.Length>0&&prev.Text[prev.Text.Length-1]==' '&&chunk.Text.Length>0&&chunk.Text[0]==' ')chunk.Text=chunk.Text.TrimStart(' ');
                else if(!prev.Code&&chunk.Text.Length>0&&chunk.Text[0]==' '&&PasteStyled(chunk.Style)&&!SamePasteStyle(prev.Style,chunk.Style)){
                    chunk.Text=chunk.Text.TrimStart(' ');trimmed=true;
                    if(prev.Text.Length>0&&!PasteStyled(prev.Style))prev.Text+=" ";
                }
                if(trimmed&&!prev.Code&&prev.Text.Length>0&&prev.Text[prev.Text.Length-1]!=' '&&chunk.Text.Length>0&&chunk.Text[0]!=' '&&".,;:!?)]}、。，！？）".IndexOf(chunk.Text[0])<0)
                    chunks[count++]=chunks.Take(" ",PasteStyle.Empty);
            }
        }
        pending=false;trimmed=false;chunks[count++]=chunk;
    }
    chunks.RemoveRange(count,chunks.Count-count);
}
[ThreadStatic] static bool softPasteLiteral;
static string PasteLiteral(PasteChunks work,string value,bool canStartBlock,bool escapeDollar=false,bool escapeEquals=false){
    if(value.Length==0)return value;
    if(softPasteLiteral)return FullSoftLiteral(value,canStartBlock&&!pasteInTableCell,true,false,false,true,escapeDollar,escapeEquals);
    string literal;
    if(value.IndexOfAny(PasteNewlines)>=0)literal=FullLiteralMarkdown(value);
    else{
        if(MarkdownPlainText.BareLine(value,0,value.Length))return value;
        if(work.Literal!=null)work.Literal.Length=0;
        if(WriteLiteralLine(value,value.Length,ref work.Literal,true)==value.Length)literal=value;
        else literal=work.Literal.ToString();
    }
    return pasteInTableCell?literal.Replace("&#124;","|"):literal;
}
static string RelaxPasteBrackets(string markdown,Func<Dictionary<string,string>> referenceLookup=null){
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
            StringBuilder builder=null;int copied=0;
            for(int p=0;p+1<line.Length;p++){
                if(line[p]!='\\'||line[p+1]!='['&&line[p+1]!=']'||MarkdownPlainText.PipeEscaped(line,p))continue;
                if(builder==null)builder=new StringBuilder(line.Length);
                builder.Append(line,copied,p-copied);copied=p+1;
            }
            if(builder==null)continue;
            string relaxed=builder.Append(line,copied,line.Length-copied).ToString();
            if(referenceLookup!=null&&relaxed.IndexOf('[')>=0){
                if(referenceLookup()==null||relaxed.Length>MarkdownLivePreview.ParseLimit)continue;
                if(MarkdownLivePreview.InlineTokens(relaxed,referenceLookup,false).Exists(token=>
                    token.Kind==MarkdownLivePreview.InlineTokenKind.Reference||
                    token.Kind==MarkdownLivePreview.InlineTokenKind.Image&&token.TargetStart<0))continue;
            }
            if(relaxed!=line&&Canonical(MarkdownPlainText.Convert(relaxed.TrimEnd('\r')))==Canonical(MarkdownPlainText.Convert(line.TrimEnd('\r'))))lines[i]=relaxed;
        }
        return String.Join("\n",lines);
    }catch(Exception){return markdown;}
}
internal static string SoftLiteral(string value,bool canStartBlock=true){
    if(String.IsNullOrEmpty(value))return value??"";
    if(canStartBlock?BarePasteText(value):value.IndexOfAny(PasteTableLiteralChars)<0)return value;
    return InlinePasteProse(value,false)??SoftLiteralWithContext(value,canStartBlock);
}
static string SoftLiteralWithContext(string value,bool canStartBlock){
    string single=null;
    if(value.IndexOfAny(PasteNewlines)<0){
        single=FullSoftLiteral(value,canStartBlock,true,true);
        if(Object.ReferenceEquals(single,value))return value;
    }else{
        string simple=SimplePasteLines(value);
        if(simple!=null)return simple;
    }
    string minimal=MinimalLiteral(value,text=>single!=null&&Object.ReferenceEquals(text,value)?single:FullSoftLiteral(text,canStartBlock,true,true),true,true);
    if(single==minimal&&single!=null&&!value.Contains("``")&&!value.Contains("==")&&!value.Contains("$$"))return minimal;
    return CheckedPlainPasteLiteral(value,minimal,"","",false,canStartBlock);
}
static string SimplePasteLines(string value){
    StringBuilder output=null;
    int copied=0;
    for(int start=0;start<value.Length;){
        int open=-1,close=-1,end=start;
        bool bracket=false;
        for(;end<value.Length;end++){
            char c=value[end];
            if(c=='\r'||c=='\n')break;
            if(Char.IsLetterOrDigit(c)||c==' ')continue;
            if(c=='*'){
                if(bracket)return null;
                if(open<0)open=end;
                else if(close<0)close=end;
                else return null;
            }else if(c=='='){
                if(end==start||value[end-1]=='=')return null;
            }else if(c=='['&&!bracket&&open<0)bracket=true;
            else if(c==']'&&bracket)bracket=false;
            else return null;
            if(output==null)output=new StringBuilder(value.Length);
            output.Append(value,copied,end-copied).Append('\\');copied=end;
        }
        if(end>start){
            if(bracket||value[start]==' '||value[end-1]==' '||end-start>MarkdownLivePreview.ParseLimit)return null;
            if(open>=0&&(open==start||close<=open+1||!MarkdownLivePreview.StarCanFlank(value,open,1,close,1)))return null;
            if(open<0&&copied>=start&&output!=null)return null;
        }
        start=end+1;
    }
    return output==null?value:output.Append(value,copied,value.Length-copied).ToString();
}
static string FullSoftLiteral(string value){return FullSoftLiteral(value,false,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,literalInline,false);}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline,bool allDelimiters){return FullSoftLiteral(value,canStartBlock,escapeVerbatim,literalInline,allDelimiters,false,false);}
struct PasteHighlights {
    int run;
    bool pair;
    internal bool Add(char c){
        if(c!='='){run=0;return false;}
        run++;
        if(run==2){if(pair)return true;pair=true;}
        return run>=5;
    }
}
static bool LineHasHighlightPair(string value,int start,int end){
    var marks=new PasteHighlights();
    for(int p=start;p<end;p++)if(marks.Add(value[p]))return true;
    return false;
}
static bool SoftLiteralEntity(string text,int at){
    at++;
    if(at<text.Length&&text[at]=='#')at++;
    int start=at;
    while(at<text.Length&&(PasteLetter(text[at])||text[at]>='0'&&text[at]<='9'))at++;
    return at>start&&at<text.Length&&text[at]==';';
}
static string FullSoftLiteral(string value,bool canStartBlock,bool escapeVerbatim,bool literalInline,bool allDelimiters,bool pasteInline,bool escapeDollar,bool forceEscapeEquals=false){
    StringBuilder escaped=null;int copied=0;
    Dictionary<int,int> spans=pasteInline?PasteBacktickSpans(value):null;
    int blockMarker=-1;
    bool escapeEquals=false;
    for(int i=0;i<value.Length;i++){
        if((canStartBlock||pasteInline)&&(i==0||value[i-1]=='\r'||value[i-1]=='\n')&&value[i]!='\r'&&value[i]!='\n'){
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
            i=close-1;continue;
        }
        if(i==blockMarker||c=='\\'||c=='*'||c=='_'||c=='['||c==']'||c=='<'||c=='~'||(c=='&'&&SoftLiteralEntity(value,i))||(c==':'&&MarkdownPlainText.NeedsEmojiColonEscape(value,i))||(literalInline&&(c=='`'||c=='='||c=='$')&&(allDelimiters||i==0||value[i-1]!=c))||(pasteInline&&((escapeEquals&&c=='='&&i+1<value.Length&&value[i+1]=='=')||(c=='$'&&escapeDollar)||c=='`'))){
            if(escaped==null)escaped=new StringBuilder(value.Length+8);
            escaped.Append(value,copied,i-copied).Append('\\');copied=i;
        }
    }
    return escaped==null?value:escaped.Append(value,copied,value.Length-copied).ToString();
}
static int StripCssImportant(string css,int start,int end){
    end=PasteTrimEnd(css,start,end);
    if(end-start<10||!PasteEquals(css,end-9,end,"important"))return end;
    int bang=PasteTrimEnd(css,start,end-9)-1;
    return bang>=start&&css[bang]=='!'?PasteTrimEnd(css,start,bang):end;
}
static void ParseTextDecoration(string css,int start,int end,PasteCss parsed){
    bool valid=false,u=false,s=false;
    while(start<end){
        int p=start;
        while(p<end&&!Char.IsWhiteSpace(css[p]))p++;
        if(PasteEquals(css,start,p,"underline"))u=valid=true;
        else if(PasteEquals(css,start,p,"line-through"))s=valid=true;
        else if(PasteEquals(css,start,p,"none")||PasteEquals(css,start,p,"overline")||PasteEquals(css,start,p,"blink"))valid=true;
        start=PasteSkipSpace(css,p,end);
    }
    if(valid){parsed.Underline=u;parsed.Strike=s;}
}
static int PasteHex(char c){
    if(c>='0'&&c<='9')return c-'0';
    if(c>='a'&&c<='f')return c-'a'+10;
    if(c>='A'&&c<='F')return c-'A'+10;
    return -1;
}
static bool CssColorToken(string css,int start,int end){
    if(css[start]=='#'){
        if(end-start<4||end-start>9)return false;
        for(int i=start+1;i<end;i++)if(PasteHex(css[i])<0)return false;
        return true;
    }
    if(css[end-1]==')'){
        int p=start+4;
        if(p>=end)return false;
        if(!PasteEquals(css,start,p,"rgb(")){
            p++;
            if(p>=end||!PasteEquals(css,start,p,"rgba("))return false;
        }
        return css.IndexOf(')',p,end-p)==end-1;
    }
    for(int i=start;i<end;i++)if(!PasteLetter(css[i]))return false;
    return true;
}
static bool TryParseCssColor(string css,int start,int end,out Color parsed){
    parsed=default(Color);
    if(css[start]=='#'){
        int size=end-start-1;
        if(size!=3&&size!=4&&size!=6&&size!=8)return false;
        uint rgba=0;
        for(int i=start+1;i<end;i++){
            uint digit=(uint)PasteHex(css[i]);
            rgba=size<5?(rgba<<8)|digit*17u:(rgba<<4)|digit;
        }
        if(size==3||size==6)rgba=(rgba<<8)|255u;
        parsed=new Color{A=(byte)(rgba&255u),R=(byte)(rgba>>24),G=(byte)((rgba>>16)&255u),B=(byte)((rgba>>8)&255u)};
        return parsed.A!=0;
    }
    if(css[end-1]!=')'){
        parsed=(Color)ColorConverter.ConvertFromString(css.Substring(start,end-start));
        return parsed.A!=0;
    }
    int at=css[start+3]=='('?start+4:start+5,rgb=0;
    end--;
    for(int k=0;k<3;k++){
        if(k>0&&(at>=end||css[at++]!=','))return false;
        at=PasteSkipSpace(css,at,end);
        int number=0,begin=at;
        while(at<end&&css[at]>='0'&&css[at]<='9'){
            number=number*10+(css[at++]-'0');
            if(number>255)return false;
        }
        if(begin==at)return false;
        rgb=(rgb<<8)|number;
        at=PasteSkipSpace(css,at,end);
    }
    if(at<end){
        if(css[at++]!=',')return false;
        at=PasteSkipSpace(css,at,end);end=PasteTrimEnd(css,at,end);
        if(at<end&&css[end-1]=='%')end--;
        bool dot=false,digit=false;
        for(int i=at;i<end;i++){
            if(css[i]=='.'&&!dot)dot=true;
            else if(Char.IsDigit(css[i]))digit=true;
            else return false;
        }
        double alpha;
        if(!digit||Double.TryParse(css.Substring(at,end-at),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out alpha)&&alpha==0)return false;
    }
    parsed=new Color{A=255,R=(byte)(rgb>>16),G=(byte)((rgb>>8)&255),B=(byte)(rgb&255)};
    return true;
}
sealed class PasteCss {
    internal string Source,Color;
    internal PasteWordStyle Word;
    internal bool? Bold,Italic,Underline,Strike,PreserveNewlines,PreserveSpaces;
    internal bool Pre;
}
static void ParsePasteCss(PasteCss style){
    string css=style.Source;
    style.Source=null;
    int colorStart=0,colorEnd=0;
    for(int pos=0;pos<css.Length;){
        int part=pos,end=css.IndexOf(';',pos);
        if(end<0)end=css.Length;
        pos=end+1;
        int colon=css.IndexOf(':',part,end-part);
        if(colon<0)continue;
        int name=PasteSkipSpace(css,part,colon),keyEnd=PasteTrimEnd(css,name,colon);
        int start=PasteSkipSpace(css,colon+1,end);
        end=StripCssImportant(css,start,end);
        if(start>=end)continue;
        if(PasteEquals(css,name,keyEnd,"font-weight")){
            bool bold=PasteEquals(css,start,end,"bold")||PasteEquals(css,start,end,"bolder");
            if(!bold&&!PasteEquals(css,start,end,"normal")&&!PasteEquals(css,start,end,"lighter")){
                if(end-start>4)continue;
                int number=0,i=start;
                while(i<end&&Char.IsDigit(css[i])){
                    if(css[i]>'9'||number<0)number=-1;else number=number*10+css[i]-'0';
                    i++;
                }
                if(i!=end)continue;
                bold=number>=600;
            }
            style.Bold=bold;
        }else if(PasteEquals(css,name,keyEnd,"font-style")){
            if(PasteEquals(css,start,end,"normal"))style.Italic=false;
            else if(PasteEquals(css,start,end,"italic")||PasteEquals(css,start,end,"oblique"))style.Italic=true;
            else if(end-start>7&&PasteEquals(css,start,start+7,"oblique")&&Char.IsWhiteSpace(css[start+7])){
                int angle=PasteSkipSpace(css,start+7,end);
                if(angle<end&&css.IndexOf('\n',angle,end-angle)<0)style.Italic=true;
            }
        }else if(PasteEquals(css,name,keyEnd,"text-decoration")||PasteEquals(css,name,keyEnd,"text-decoration-line")){
            ParseTextDecoration(css,start,end,style);
        }else if(PasteEquals(css,name,keyEnd,"white-space")){
            bool exact=PasteEquals(css,start,end,"pre");
            bool spaces=exact||PasteEquals(css,start,end,"pre-wrap")||PasteEquals(css,start,end,"break-spaces");
            bool lines=spaces||PasteEquals(css,start,end,"pre-line");
            if(!lines&&!PasteEquals(css,start,end,"normal")&&!PasteEquals(css,start,end,"nowrap"))continue;
            style.Pre=exact;style.PreserveNewlines=lines;style.PreserveSpaces=spaces;
        }else if(PasteEquals(css,name,keyEnd,"color")&&CssColorToken(css,start,end)){
            colorStart=start;colorEnd=end;
        }
    }
    if(colorEnd>0)try{
        Color parsed;
        if(TryParseCssColor(css,colorStart,colorEnd,out parsed))style.Color=NeutralPasteColor(parsed)?"":"#"+parsed.R.ToString("X2")+parsed.G.ToString("X2")+parsed.B.ToString("X2");
    }catch(FormatException){}catch(ArgumentException){}catch(OverflowException){}
}
static PasteStyle HtmlStyle(PasteNode node,PasteStyle parent){bool pre;return HtmlStyle(node,parent,out pre);}
static PasteStyle HtmlStyle(PasteNode node,PasteStyle parent,out bool pre){
    var loose=node as PasteLoose;if(loose!=null){pre=false;return loose.Style;}
    var style=parent;string tag=node.Tag;
    if(tag=="b"||tag=="strong"){style.Bold=true;style.ExplicitBold=true;}
    if(tag=="i"||tag=="em")style.Italic=true;
    if(tag=="mark")style.Highlight=true;
    if(tag=="sup"||tag=="sub"||tag=="kbd")style.Tags+=tag+",";
    bool ownUnderline=tag=="u"||tag=="ins",ownStrike=tag=="s"||tag=="del"||tag=="strike";
    var css=node.Css;
    pre=false;
    if(css!=null){
        if(css.Source!=null)ParsePasteCss(css);
        style.Bold=css.Bold??style.Bold;style.Italic=css.Italic??style.Italic;
        ownUnderline=css.Underline??ownUnderline;ownStrike=css.Strike??ownStrike;
        style.PreserveNewlines=css.PreserveNewlines??style.PreserveNewlines;
        style.PreserveSpaces=css.PreserveSpaces??style.PreserveSpaces;
        style.Color=css.Color??style.Color;pre=css.Pre;
    }
    if(!style.Bold)style.ExplicitBold=false;
    style.Underline=parent.Underline||ownUnderline;style.Strike=parent.Strike||ownStrike;
    if(tag=="a")style.Link=style.Work.ResolveLink(HtmlAttribute(node.Raw,"href"))??style.Link;
    return style;
}
static string PastePlain(PasteNode root){
    while(root.First!=null&&root.First==root.Last){
        if(PasteHidden(root)||root.Tag=="button")return "";
        root=root.First;
    }
    if(PasteHidden(root)||root.Tag=="button")return "";
    if(root.First==null)return root.Tag=="br"?"\n":root.Text;
    var result=new StringBuilder();var nodes=new Stack<PasteNode>();nodes.Push(root);
    while(nodes.Count>0){
        var n=nodes.Pop();
        if(PasteHidden(n)||n.Tag=="button")continue;
        if(n.Tag=="br")result.Append('\n');else result.Append(n.Text);
        for(var child=n.Last;child!=null;child=child.Previous)nodes.Push(child);
    }
    return result.ToString();
}
static bool PasteSpace(char c){return c==' '||c=='\t'||c=='\r'||c=='\n';}
static string PasteCollapse(string value,bool code){
    StringBuilder result=null;int copied=0;
    for(int i=0;i<value.Length;){
        char c=value[i++];
        if(!PasteSpace(c)||code&&c!='\r'&&c!='\n')continue;
        int start=i-1;
        if(code){if(c=='\r'&&i<value.Length&&value[i]=='\n')i++;}
        else while(i<value.Length&&PasteSpace(value[i]))i++;
        if(c==' '&&i==start+1)continue;
        if(result==null)result=new StringBuilder(value.Length);
        result.Append(value,copied,start-copied).Append(' ');copied=i;
    }
    return result==null?value:result.Append(value,copied,value.Length-copied).ToString();
}
static void HtmlChunks(PasteNode node,PasteStyle parent,PasteChunks chunks,int depth){
    if(node.Tag=="button"){
        if(chunks.Count==0||!chunks[chunks.Count-1].Dropped)chunks.Add(chunks.Take("",parent,dropped:true));
        return;
    }
    if(PasteHidden(node))return;
    if(PasteMsoIgnore(node)){
        string label=parent.KeepWordLabel?PasteCollapse(PastePlain(node).Trim(),false):"";
        if(label.Length==0)return;
        var labelStyle=HtmlStyle(node,parent);labelStyle.PreserveNewlines=false;labelStyle.PreserveSpaces=false;
        chunks.Add(chunks.Take(label+" ",labelStyle));return;
    }
    if(depth>64){chunks.Add(chunks.Take(PastePlain(node),parent));return;}
    if(node.Tag==""){PasteTextChunks(node.Text,parent,chunks);return;}
    var style=HtmlStyle(node,parent);
    if(node.Tag=="br"){chunks.Add(chunks.Take("",style,br:true));return;}
    if(node.Tag=="img"){chunks.Add(chunks.Take(HtmlAttribute(node.Raw,"alt"),style));return;}
    if(node.Tag=="code"){
        var nodes=new Stack<PasteNode>();nodes.Push(node);
        while(nodes.Count>0){
            var part=nodes.Pop();
            if(PasteHidden(part)||part.Tag=="button")continue;
            if(part.Tag=="br")chunks.Add(chunks.Take("",style,br:true));
            else if(part.Text.Length>0)PasteTextChunks(part.Text,style,chunks,true);
            for(var child=part.Last;child!=null;child=child.Previous)nodes.Push(child);
        }
        return;
    }
    if(node.Text.Length>0&&depth<64){PasteTextChunks(node.Text,style,chunks);return;}
    foreach(var child in node.Children)HtmlChunks(child,style,chunks,depth+1);
}
static void PasteTextChunks(string text,PasteStyle parent,PasteChunks chunks,bool code=false){
    int start=0;
    if(parent.PreserveNewlines)for(int i=0;i<text.Length;i++){
        if(text[i]!='\n'&&text[i]!='\r')continue;
        if(i>start){
            string part=text.Substring(start,i-start);
            chunks.Add(chunks.Take(code||parent.PreserveSpaces?part:PasteCollapse(part,false),parent,code:code));
        }
        chunks.Add(chunks.Take("",parent,br:true));
        if(text[i]=='\r'&&i+1<text.Length&&text[i+1]=='\n')i++;
        start=i+1;
    }
    if(start==0||start<text.Length){
        string part=start==0?text:text.Substring(start);
        chunks.Add(chunks.Take(parent.PreserveSpaces?part:PasteCollapse(part,code),parent,code:code));
    }
}
static bool SamePasteStyle(PasteStyle a,PasteStyle b){return a.Bold==b.Bold&&a.Italic==b.Italic&&SamePasteEnvelope(a,b);}
static bool SamePasteEnvelope(PasteStyle a,PasteStyle b){return a.Strike==b.Strike&&a.Highlight==b.Highlight&&a.Underline==b.Underline&&a.Tags==b.Tags&&a.Color==b.Color&&a.Link==b.Link;}
static void FoldPasteHeadingBreaks(PasteChunks chunks){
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
                else chunks[count++]=chunks.Take(" ",SamePasteEnvelope(prev.Style,chunk.Style)?prev.Style:PasteStyle.Empty);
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
    TrimPasteEdgeSpaces(chunks,true);
    TrimPasteEdgeSpaces(chunks,false);
}
static void TrimPasteEdgeSpaces(List<PasteChunk> chunks,bool leading){
    bool edge=true;
    for(int n=0;n<chunks.Count;n++){
        var chunk=chunks[leading?n:chunks.Count-1-n];
        if(chunk.Break){edge=true;continue;}
        if(chunk.Text.Length==0)continue;
        if(chunk.Code||chunk.Style.PreserveSpaces){edge=false;continue;}
        if(edge){
            if(leading?chunk.Text[0]==' ':chunk.Text[chunk.Text.Length-1]==' ')chunk.Text=leading?chunk.Text.TrimStart(' '):chunk.Text.TrimEnd(' ');
            if(chunk.Text.Length==0)continue;
        }
        edge=false;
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
static string HtmlInline(PasteNode firstNode,PasteNode stop,PasteStyle style,bool heading,string onlyText=null){
    if(onlyText!=null&&!style.PreserveSpaces&&!style.PreserveNewlines&&!PasteStyled(style)){
        string text=PasteCollapse(onlyText,false);
        if(text.Length>0&&(text[0]==' '||text[text.Length-1]==' '))text=text.Trim(' ');
        if(text.Length==0)return "";
        if(!Char.IsWhiteSpace(text[0])&&!Char.IsWhiteSpace(text[text.Length-1])){
            if(!heading&&text.IndexOf('\u00A0')>=0)text=text.Replace('\u00A0',' ');
            return PasteLiteral(style.Work,text,!heading,softPasteLiteral&&text.IndexOf('$')!=text.LastIndexOf('$'));
        }
    }
    var chunks=style.Work;chunks.Reset();
    if(onlyText!=null)PasteTextChunks(onlyText,style,chunks);
    else for(var node=firstNode;node!=stop;node=node.Next)HtmlChunks(node,style,chunks,0);
    bool dropped=false;
    foreach(var probe in chunks)if(probe.Dropped){dropped=true;break;}
    if(dropped)PasteDropButtons(chunks);
    if(heading)FoldPasteHeadingBreaks(chunks);
    CollapsePasteSpaces(chunks);
    if(heading||pasteInTableHeaderCell)StripUniformCssBold(chunks);
    bool space=false;
    for(int i=chunks.Count-1;i>=0;i--){
        var chunk=chunks[i];chunk.SpaceAfter=space;
        if(chunk.Break||chunk.Code)space=false;
        else if(chunk.Text.Length>0)space=Char.IsWhiteSpace(chunk.Text[0]);
    }
    var result=chunks.Result;bool lineStart=!heading;bool escapeDollar=softPasteLiteral&&PasteLineHasDollarPair(chunks,0),escapeEquals=softPasteLiteral&&PasteLineHasHighlightPair(chunks,0);
    for(int i=0;i<chunks.Count;){
        var first=chunks[i];string link=first.Break?"":first.Style.Link;int end=i+1;
        while(end<chunks.Count&&!chunks[end].Break&&chunks[end].Style.Link==link)end++;
        if(first.Break&&softPasteLiteral){escapeDollar=PasteLineHasDollarPair(chunks,i+1);escapeEquals=PasteLineHasHighlightPair(chunks,i+1);}
        if(link.Length==0){
            RenderPasteChunks(result,chunks,i,end,ref lineStart,escapeDollar,escapeEquals);i=end;continue;
        }
        bool underline=true;
        for(int j=i;j<end;j++)if(chunks[j].Text.Length>0&&!chunks[j].Style.Underline){underline=false;break;}
        var inner=chunks.Label;inner.Length=0;
        for(int j=i;j<end;j++){
            var chunk=chunks[j];chunk.Style.Link="";if(underline)chunk.Style.Underline=false;
        }
        bool innerLineStart=false;
        RenderPasteChunks(inner,chunks,i,end,ref innerLineStart,escapeDollar,escapeEquals);
        string label=inner.ToString();int a=0,b=label.Length;
        while(a<b&&Char.IsWhiteSpace(label[a]))a++;
        while(b>a&&Char.IsWhiteSpace(label[b-1]))b--;
        result.Append(label,0,a);
        if(a<b){if(underline)result.Append("<ins>");else MarkdownWriter.EscapeImageBang(result);result.Append('[').Append(label,a,b-a).Append("](").Append(MarkdownCommands.SerializeLinkDestination(link)).Append(')');if(underline)result.Append("</ins>");lineStart=false;}
        result.Append(label,b,label.Length-b);i=end;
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
    string prevLink="";
    for(int i=index;i<chunks.Count&&!chunks[i].Break;i++){
        string text=chunks[i].Text;
        for(int k=0;k<text.Length;k++)if(text[k]=='$')count++;
        string link=chunks[i].Style.Link;
        if(link.Length>0&&link!=prevLink){
            for(int k=0;k<link.Length;k++)if(link[k]=='$')count++;
        }
        prevLink=link;
        if(count>=2)return true;
    }
    return count>=2;
}
static bool PasteLineHasHighlightPair(List<PasteChunk> chunks,int index){
    var marks=new PasteHighlights();
    bool inHighlight=false;
    for(int i=index;i<chunks.Count&&!chunks[i].Break;i++){
        bool hl=chunks[i].Style.Highlight&&!chunks[i].Code;
        if(hl!=inHighlight){
            if(hl){if(marks.Add('=')||marks.Add('='))return true;marks.Add(' ');}
            else marks.Add(' ');
            inHighlight=hl;
        }
        string text=chunks[i].Text;
        if(chunks[i].Code){if(text.Length>0)marks.Add(' ');continue;}
        for(int j=0;j<text.Length;j++)if(marks.Add(text[j]))return true;
    }
    return false;
}
static void RenderPasteChunks(StringBuilder result,PasteChunks chunks,int start,int end,ref bool lineStart,bool escapeDollar,bool escapeEquals){
    MarkdownWriter.InlineEmphasis run=null;PasteStyle envelope=PasteStyle.Empty;bool afterBreak=false;
    for(int i=start;i<end;i++){
        var chunk=chunks[i];
        if(chunk.Break){if(run!=null)AppendPasteEnvelope(result,run,envelope);run=null;result.Append('\n');afterBreak=true;lineStart=true;continue;}
        string text=chunk.Text;StringBuilder merged=null;
        while(i+1<end&&!chunks[i+1].Break&&chunks[i+1].Code==chunk.Code&&SamePasteStyle(chunk.Style,chunks[i+1].Style)){
            if(merged==null){merged=chunks.Merged;merged.Length=0;merged.Append(text);}
            merged.Append(chunks[++i].Text);
        }
        if(merged!=null)text=merged.ToString();
        if(text.Length==0)continue;
        if(run==null||!SamePasteEnvelope(envelope,chunk.Style)){
            if(run!=null)AppendPasteEnvelope(result,run,envelope);
            run=chunks.Run;run.Reset();envelope=chunk.Style;
        }
        string lead="",trail="",rendered;
        if(chunk.Code){rendered=MarkdownWriter.InlineCode(text,pasteInTableCell);lineStart=false;}
        else{
            int first=0,last=text.Length;
            while(first<last&&char.IsWhiteSpace(text[first]))first++;
            while(last>first&&char.IsWhiteSpace(text[last-1]))last--;
            lead=first==1&&text[0]==' '?" ":text.Substring(0,first);
            trail=last==text.Length-1&&text[last]==' '?" ":text.Substring(last);
            if(afterBreak&&!chunk.Style.PreserveSpaces&&lead.Trim(' ','\t','\r','\n').Length==0)lead="";
            string core=text.Substring(first,last-first);bool blockProbe=lineStart&&!PasteStyled(chunk.Style);
            if(blockProbe&&first<last){
                core=core.Replace('\u00A0',' ');
                bool hasSpaceAfter=trail.Length>0||chunks[i].SpaceAfter;
                if(hasSpaceAfter&&(softPasteLiteral||core[core.Length-1]=='.'||core[core.Length-1]==')')){
                    rendered=PasteLiteral(chunks,core+" ",true,escapeDollar,escapeEquals);
                    if(rendered.EndsWith(" "))rendered=rendered.Substring(0,rendered.Length-1);
                }else rendered=PasteLiteral(chunks,core,true,escapeDollar,escapeEquals);
            }else rendered=PasteLiteral(chunks,core,blockProbe,escapeDollar,escapeEquals);
            if(first<last)lineStart=false;
        }
        afterBreak=false;
        run.Append(rendered,lead,trail,chunk.Style.Bold,chunk.Style.Italic);
    }
    if(run!=null)AppendPasteEnvelope(result,run,envelope);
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
    run.Finish(result,outerOpen,outerClose,innerOpen,innerClose);
}
struct PasteBlocks {
    string first;
    StringBuilder output;
    bool blank,pendingSeparator;
    int start;
    internal bool HasBlock {get{return first!=null;}}
    internal void Add(string block){
        bool previousBlank=blank;
        blank=String.IsNullOrWhiteSpace(block);
        if(first==null){first=block;return;}
        if(output==null)output=new StringBuilder(first);
        output.Append(previousBlank||blank?"\n":"\n\n");
        pendingSeparator=!previousBlank&&blank;
        start=output.Length;output.Append(block);
    }
    internal void Continue(string block){
        if(output==null)output=new StringBuilder(first);
        if(blank&&!String.IsNullOrWhiteSpace(block)){
            if(pendingSeparator)output.Insert(start,'\n');
            blank=false;
        }
        output.Append('\n').Append(block);
    }
    internal string Finish(){return output==null?first??"":output.ToString();}
}
static bool PasteIsListWrapper(PasteNode node,int depth){
    if(node==null||depth>16||PasteHidden(node))return false;
    if(node.Tag=="ul"||node.Tag=="ol")return true;
    if(node.First==null||node.Tag==""||node.Tag=="p"||node.Tag=="blockquote"||node.Tag=="pre"||node.Tag=="table"||node.Tag=="hr"||node.Tag=="button"||PasteHeadingLevel(node)>0)return false;
    foreach(var child in node.Children){
        if(PasteHidden(child)||PasteMsoIgnore(child))continue;
        if(child.Tag==""&&String.IsNullOrWhiteSpace(child.Text))continue;
        return PasteIsListWrapper(child,depth+1);
    }
    return false;
}
static bool PasteHoldsList(PasteNode node,int depth){
    if(depth>64||PasteHidden(node)||node.Tag=="button"||node.Tag=="table"||node.Tag=="pre")return false;
    if(node.Tag=="li"||node.Tag=="ul"||node.Tag=="ol")return true;
    if(node.First==null)return false;
    foreach(var child in node.Children)if(PasteHoldsList(child,depth+1))return true;
    return false;
}
static bool PasteHasContent(PasteNode node,int depth){
    if(PasteHidden(node)||node.Tag=="button")return false;
    if(node.Tag=="hr"||!String.IsNullOrWhiteSpace(node.Text))return true;
    if(node.Tag=="img")return !String.IsNullOrWhiteSpace(HtmlAttribute(node.Raw,"alt"));
    if(depth>64)return !String.IsNullOrWhiteSpace(PastePlain(node));
    foreach(var child in node.Children)if(PasteHasContent(child,depth+1))return true;
    return false;
}
static void AddPasteLoose(PasteLoose run,List<PasteListItem> items,PasteNode last){
    if(run==null||!PasteHasContent(run,0))return;
    if(last==null)items.Add(new PasteListItem {Node=run,Style=run.Style});else last.Add(run);
}
static void CollectPasteItems(PasteNode owner,PasteStyle style,List<PasteListItem> items,ref PasteNode last,int depth){
    PasteLoose run=null;
    foreach(var child in owner.Children){
        bool list=child.Tag=="ul"||child.Tag=="ol";
        if(depth>64||!PasteHoldsList(child,0)){
            if(run==null)run=new PasteLoose {Tag="section",Style=style};
            child.Next=null;run.Add(child);continue;
        }
        AddPasteLoose(run,items,last);run=null;
        if(child.Tag=="li"){last=child;items.Add(new PasteListItem {Node=child,Style=style});}
        else if(list){
            if(last==null){last=new PasteNode {Tag="li"};items.Add(new PasteListItem {Node=last,Style=style});}
            child.Next=null;
            if(depth==0)last.Add(child);
            else{var holder=new PasteLoose {Tag="section",Style=style};holder.Add(child);last.Add(holder);}
        }else CollectPasteItems(child,HtmlStyle(child,style),items,ref last,depth+1);
    }
    AddPasteLoose(run,items,last);
}
struct PasteOrderedState {internal char Delimiter;internal string MsoKey;}
static int PasteLeadingCheckbox(PasteNode node,int depth){
    if(node==null||depth>16||PasteHidden(node)||PasteMsoIgnore(node))return -1;
    if(node.Tag=="input")return HtmlAttribute(node.Raw,"type").Trim().Equals("checkbox",StringComparison.OrdinalIgnoreCase)?(HtmlBoolAttribute(node.Raw,"checked")?2:1):0;
    if(node.Tag=="")return String.IsNullOrWhiteSpace(node.Text)?-1:0;
    if(node.Tag=="button")return -1;
    if(depth>0&&node.Tag!="p"&&node.Tag!="div"&&node.Tag!="label"&&node.Tag!="span"&&node.Tag!="section"&&node.Tag!="article")return 0;
    if(node.First==null)return depth<16&&!String.IsNullOrWhiteSpace(node.Text)?0:-1;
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
static readonly char[] PasteRuleOrFence={'*','-','_','`','~'};
static void AppendPasteListContent(StringBuilder output,string content,int indentWidth){
    if(indentWidth<=0||content.IndexOf('\n')<0){output.Append(content);return;}
    bool structural=content.IndexOfAny(PasteRuleOrFence)>=0;
    char fenceChar='\0';int fenceLen=0,fenceQuotes=0;
    for(int start=0;;){
        int end=content.IndexOf('\n',start);
        if(end<0)end=content.Length;
        bool keepRule=false;
        if(structural){
            string line=content.Substring(start,end-start);
            bool inFence=PasteStepNestedFence(line,ref fenceChar,ref fenceLen,ref fenceQuotes);
            keepRule=start>0&&!inFence&&MarkdownLivePreview.IsRule(line)&&PasteLineIndentColumns(line)+indentWidth>3;
        }
        if(start>0&&!keepRule)output.Append(' ',indentWidth);
        output.Append(content,start,end-start);
        if(end==content.Length)break;
        output.Append('\n');start=end+1;
    }
}
const int PasteDepthLimit=64;
sealed class PasteDeepFrame {internal PasteNode Node,Next;internal PasteStyle Style;internal int Start;}
static bool PasteDeepBoundary(PasteNode n){string tag=n.Tag;return PasteBlock(n)||tag=="caption"||tag=="thead"||tag=="tbody"||tag=="tfoot"||tag=="tr"||tag=="td"||tag=="th";}
static bool PasteKeepsBlankBlock(PasteNode n){return (n.Tag=="p"||n.Tag=="div")&&PasteHeadingLevel(n)==0&&!PasteHasButton(n,0);}
static bool PastePreformatted(PasteNode n,bool pre){return n.Tag=="pre"||n.Tag=="div"&&pre&&!PasteHasNonCodeStructure(n,0);}
static string HtmlDeepChildren(PasteNode node,PasteStyle style){
    style.KeepWordLabel=true;
    var blocks=new PasteBlocks();int blockCount=0;PasteNode inline=null;var open=new Stack<PasteDeepFrame>();
    open.Push(new PasteDeepFrame {Node=node,Next=node.FirstChild,Style=style});
    while(open.Count>0){
        var frame=open.Peek();var child=frame.Next;
        if(child!=null){
            frame.Next=child.Next;
            if(PasteHidden(child))continue;
            if(child.Tag=="button"||!PasteDeepBoundary(child)&&!PasteHoldsBlock(child,0)){if(inline==null)inline=child;continue;}
        }
        if(inline!=null){
            string segment=HtmlInline(inline,child,frame.Style,false);
            if(!String.IsNullOrWhiteSpace(segment)){blocks.Add(segment);blockCount++;}
            inline=null;
        }
        if(child==null){
            open.Pop();var done=frame.Node;
            if(open.Count>0&&blockCount==frame.Start&&PasteKeepsBlankBlock(done)){blocks.Add("");blockCount++;}
            continue;
        }
        bool pre;var childStyle=HtmlStyle(child,frame.Style,out pre);childStyle.KeepWordLabel=true;
        if(child.Tag=="hr"||PastePreformatted(child,pre)){
            PasteOrderedState ignored;string leaf=HtmlBlock(child,frame.Style,PasteDepthLimit+1,'.',out ignored);
            if(leaf.Length>0||PasteKeepsBlankBlock(child)){blocks.Add(leaf);blockCount++;}
            continue;
        }
        open.Push(new PasteDeepFrame {Node=child,Next=child.FirstChild,Style=childStyle,Start=blockCount});
    }
    return blocks.Finish();
}
static string HtmlChildren(PasteNode node,PasteStyle style,int depth,bool heading=false,bool inListItem=false){PasteOrderedState ignored;return HtmlChildren(node,style,depth,heading,inListItem,new PasteOrderedState(),out ignored);}
static string HtmlChildren(PasteNode node,PasteStyle style,int depth,bool heading,bool inListItem,PasteOrderedState initialOrdered,out PasteOrderedState trailingOrdered){
    trailingOrdered=new PasteOrderedState();
    if(depth>PasteDepthLimit)return HtmlDeepChildren(node,style);
    if(node.Text.Length>0){
        string text=HtmlInline(null,null,style,heading,node.Text);
        if(!String.IsNullOrWhiteSpace(text))return text;
        trailingOrdered=initialOrdered;return "";
    }
    var result=new PasteBlocks();PasteNode inline=null;
    bool previousMso=false;PasteOrderedState ordered=initialOrdered;
    for(PasteNode child=node.First,next=null;;child=next){
        if(child!=null){
            next=child.Next;
            if(PasteHidden(child))continue;
            if(!PasteBlock(child)&&!PasteHoldsBlock(child,0)){if(inline==null)inline=child;continue;}
        }
        if(inline!=null){
            string segment=HtmlInline(inline,child,style,heading);
            if(!String.IsNullOrWhiteSpace(segment)){result.Add(segment);previousMso=false;ordered=new PasteOrderedState();}
            inline=null;
        }
        if(child==null)break;
        bool mso=PasteMsoList(child);
        string msoKey=mso?(child.Word==null?":":child.Word.Sequence):"";
        bool different=mso&&(String.IsNullOrEmpty(ordered.MsoKey)||!String.Equals(ordered.MsoKey,msoKey,StringComparison.OrdinalIgnoreCase));
        bool newOrderedRun=child.Tag=="ol"||mso&&ordered.Delimiter!='\0'&&different;
        char firstOrdered=newOrderedRun?MarkdownWriter.NextOrderedDelimiter(ordered.Delimiter):'.';
        PasteOrderedState blockOrdered;
        string block=HtmlBlock(child,style,depth+1,firstOrdered,out blockOrdered,inListItem,ordered);
        if(result.HasBlock&&(mso&&previousMso||inListItem&&block.Length>0&&PasteIsListWrapper(child,0)&&!PasteStartsWithRule(block)))result.Continue(block);
        else if(block.Length>0||PasteKeepsBlankBlock(child))result.Add(block);
        previousMso=mso;
        if(block.Length>0){
            if(!mso)ordered=blockOrdered;
            else if(blockOrdered.Delimiter!='\0')ordered=new PasteOrderedState {Delimiter=blockOrdered.Delimiter,MsoKey=msoKey};
            else if(different)ordered=new PasteOrderedState();
        }
    }
    trailingOrdered=ordered;
    return result.Finish();
}
struct PasteRowFrame {internal PasteNode Next;internal int Group,Run;}
// Excel clipboard HTML can place <col> directly before <tr> without a row-group wrapper.
static void HtmlRows(PasteNode node,List<PasteNode> rows,List<int> groups){
    var pending=new Stack<PasteRowFrame>();int nextGroup=0;
    var frame=new PasteRowFrame {Next=node.First};
    while(true){
        var child=frame.Next;
        if(child==null){if(pending.Count==0)break;frame=pending.Pop();continue;}
        frame.Next=child.Next;
        if(child.Tag==""||child.Tag=="table")continue;
        if(child.Tag=="tr"){
            if(frame.Group==0&&frame.Run==0)frame.Run=++nextGroup;
            rows.Add(child);groups.Add(frame.Group==0?frame.Run:frame.Group);continue;
        }
        int group=frame.Group;
        if(child.Tag=="tbody"||child.Tag=="thead"||child.Tag=="tfoot"){group=++nextGroup;frame.Run=0;}
        if(child.First==null)continue;
        pending.Push(frame);frame=new PasteRowFrame {Next=child.First,Group=group};
    }
}
static string PasteOrderedMarker(int number,char delimiter){return MarkdownWriter.OrderedMarker(MarkdownLivePreview.ListDisplayNumber(number),delimiter);}
static bool PasteHasNonCodeStructure(PasteNode node,int depth){
    if(depth>32||node.First==null)return false;
    foreach(var c in node.Children){
        if(PasteHidden(c)||c.Tag=="button")continue;
        string t=c.Tag;
        if(t=="p"||t=="table"||t=="ul"||t=="ol"||t=="li"||t=="blockquote"||t=="hr"||t=="a"||t=="img"||(t.Length==2&&t[0]=='h'&&t[1]>='1'&&t[1]<='6')||PasteHeadingLevel(c)>0)return true;
        if(PasteHasNonCodeStructure(c,depth+1))return true;
    }
    return false;
}
static bool PastePreHasLineDiv(PasteNode node){return PastePreHasLineDiv(node,0);}
static bool PastePreHasLineDiv(PasteNode node,int depth){
    if(depth>32||node.First==null)return false;
    foreach(var c in node.Children){
        if(PasteHidden(c)||c.Tag=="button")continue;
        if(c.Tag=="div")return true;
        if((c.Tag=="code"||c.Tag=="span")&&PastePreHasLineDiv(c,depth+1))return true;
    }
    return false;
}
static bool PastePreIsEmptyLineDiv(PasteNode node){
    int breaks=0;
    foreach(var c in node.Children){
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
static bool PastePreLineOpen(string text){return text.Length==0||text[text.Length-1]!='\n'&&text[text.Length-1]!='\r';}
static void AppendPastePrePlain(PasteNode node,StringBuilder result,ref bool openLine,ref bool afterDiv,int depth){
    if(depth>64||!PastePreHasLineDiv(node)){
        string plain=PastePlain(node);
        if(plain.Length>0){result.Append(plain);openLine=PastePreLineOpen(plain);}
        return;
    }
    foreach(var child in node.Children){
        if(PasteHidden(child)||child.Tag=="button")continue;
        if(child.Tag=="div"){
            if(openLine)result.Append('\n');
            if(PastePreIsEmptyLineDiv(child))openLine=true;
            else if(PastePreHasLineDiv(child)){
                bool innerDiv=false;openLine=false;
                AppendPastePrePlain(child,result,ref openLine,ref innerDiv,depth+1);
            }else{
                string plain=PastePlain(child);
                result.Append(plain);openLine=PastePreLineOpen(plain);
            }
            afterDiv=true;
        }else if((child.Tag=="code"||child.Tag=="span")&&PastePreHasLineDiv(child)){
            AppendPastePrePlain(child,result,ref openLine,ref afterDiv,depth+1);
        }else{
            if(PastePreIsLineSeparatorText(child)&&(afterDiv||child.Next!=null&&child.Next.Tag=="div"))continue;
            string piece=child.Tag=="br"?"\n":PastePlain(child);
            if(piece.Length>0){
                if(afterDiv&&openLine)result.Append('\n');
                result.Append(piece);openLine=PastePreLineOpen(piece);afterDiv=false;
            }
        }
    }
}
static string PastePrePlain(PasteNode node,out bool openLine){
    openLine=false;
    if(!PastePreHasLineDiv(node))return PastePlain(node);
    var result=new StringBuilder();bool afterDiv=false;
    AppendPastePrePlain(node,result,ref openLine,ref afterDiv,0);
    return result.ToString();
}
static string FormatPasteHeading(int level,string body){
    StringBuilder result=null;int copied=0;
    for(int i=0;i<body.Length;i++){
        if(body[i]!='\n'&&body[i]!='\r')continue;
        int start=i;
        while(start>copied&&(body[start-1]==' '||body[start-1]=='\t'))start--;
        if(result==null)result=new StringBuilder(body.Length);
        result.Append(body,copied,start-copied).Append(' ');
        while(i+1<body.Length&&PasteSpace(body[i+1]))i++;
        copied=i+1;
    }
    string heading=(result==null?body:result.Append(body,copied,body.Length-copied).ToString()).Trim();
    return heading.Length==0||level==0?heading:new string('#',level)+" "+heading;
}
static string HtmlBlock(PasteNode node,PasteStyle parent,int depth,char delimiter,out PasteOrderedState lastOrdered,bool inListItem=false,PasteOrderedState previousOrdered=default(PasteOrderedState)){
    lastOrdered=new PasteOrderedState();if(PasteHidden(node)||node.Tag=="button")return "";
    bool pre;var style=HtmlStyle(node,parent,out pre);string tag=node.Tag;
    if(PastePreformatted(node,pre)){
        bool openLine;string raw=Canonical(PastePrePlain(node,out openLine));
        if(tag!="pre"&&raw.Length==0)return "";
        if(!openLine&&raw.EndsWith("\n",StringComparison.Ordinal))raw=raw.Substring(0,raw.Length-1);
        if(pasteInTableCell)return MarkdownWriter.TableCellCodeLines(raw);
        if(tag!="pre"&&raw.IndexOf('\n')<0)return PasteLiteral(style.Work,raw,true,raw.IndexOf('$')!=raw.LastIndexOf('$'));
        string fence=MarkdownWriter.BacktickFence(raw,2);
        return fence.Length==3?"```\n"+raw+"\n```":fence+"\n"+raw+"\n"+fence;
    }
    if(tag=="hr")return pasteInTableCell?"":"---";
    if(depth>PasteDepthLimit)return HtmlDeepChildren(node,style);
    if(tag=="p"&&PasteMsoList(node)){
        if(pasteInTableCell)return HtmlChildren(node,style,depth+1);
        char msoDelim;string msoBody=HtmlMsoList(node,style,depth+1,delimiter,out msoDelim);
        if(msoDelim!='\0')lastOrdered=new PasteOrderedState {Delimiter=msoDelim,MsoKey=node.Word==null?":":node.Word.Sequence};
        return msoBody;
    }
    if(tag=="ul"||tag=="ol"){
        bool reversed=tag=="ol"&&HtmlBoolAttribute(node.Raw,"reversed");int itemCount=0;
        var frames=style.Work.Lists;
        var frame=frames.Count==0?new PasteListFrame():frames.Pop();
        var entries=frame.Entries;PasteNode lastItem=null;CollectPasteItems(node,style,entries,ref lastItem,0);
        if(reversed)foreach(var entry in entries)if(!(entry.Node is PasteLoose))itemCount++;
        int number=1;bool hasStart=tag=="ol"&&Int32.TryParse(HtmlAttribute(node.Raw,"start").Trim(),out number);
        if(!hasStart)number=reversed?Math.Max(1,itemCount):1;
        var items=frame.Items;bool hasOrdered=false,prevLiteral=false,endedOrdered=false;int prevNumber=0;
        foreach(var entry in entries){
            var item=entry.Node;
            if(item is PasteLoose){
                string loose=HtmlChildren(item,entry.Style,depth+1);
                if(loose.Length==0)continue;
                if(items.Length>0)items.Append(pasteInTableCell?"\n":"\n\n");
                items.Append(loose);prevLiteral=true;continue;
            }
            int explicitNumber;if(tag=="ol"&&Int32.TryParse(HtmlAttribute(item.Raw,"value").Trim(),out explicitNumber))number=explicitNumber;
            int checkbox=tag=="ul"?PasteLeadingCheckbox(item,0):0;
            bool isLiteral=tag=="ol"&&number<=0;
            var itemStyle=HtmlStyle(item,entry.Style);itemStyle.KeepWordLabel=false;
            string content=HtmlChildren(item,itemStyle,depth+1,false,!isLiteral);
            if(checkbox>0)content=content.TrimStart(' ','\t');
            bool sawLeadingRule=false;
            if(!pasteInTableCell){
                int consumed=0;
                while(consumed<content.Length){
                    int firstBreak=content.IndexOf('\n',consumed);
                    string firstLine=firstBreak<0?content.Substring(consumed):content.Substring(consumed,firstBreak-consumed);
                    if(!MarkdownLivePreview.IsRule(firstLine))break;
                    if(items.Length>0)items.Append("\n\n");
                    items.Append(firstLine);
                    hasOrdered=false;endedOrdered=false;prevLiteral=true;sawLeadingRule=true;
                    consumed=firstBreak<0?content.Length:firstBreak+1;
                    while(consumed<content.Length&&content[consumed]=='\n')consumed++;
                }
                if(consumed>0)content=content.Substring(consumed);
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
            items.Append(marker);AppendPasteListContent(items,content,indentWidth);
            prevLiteral=isLiteral;if(reversed){if(number>Int32.MinValue)number--;}else if(number<Int32.MaxValue)number++;
        }
        if(tag=="ol"&&endedOrdered)lastOrdered=new PasteOrderedState {Delimiter=delimiter,MsoKey=""};
        string rendered=items.ToString();
        items.Length=0;entries.Clear();frames.Push(frame);
        return rendered;
    }
    if(tag=="table"){
        string table=HtmlTable(node,style,depth+1);
        if(table==null)throw new FormatException();
        return table;
    }
    int level=tag.Length==2&&tag[0]=='h'&&tag[1]>='1'&&tag[1]<='6'?tag[1]-'0':PasteHeadingLevel(node);
    if(level>0){style.Bold=false;style.ExplicitBold=false;if(!inListItem)style.KeepWordLabel=true;}
    bool transparent=level==0&&tag!="p"&&tag!="blockquote";PasteOrderedState childOrdered;
    string body=HtmlChildren(node,style,depth+1,level>0,inListItem&&transparent,transparent?previousOrdered:new PasteOrderedState(),out childOrdered);
    if(transparent)lastOrdered=childOrdered;
    if(tag=="blockquote"&&!pasteInTableCell)return "> "+body.Replace("\n","\n> ");
    return level>0?FormatPasteHeading(pasteInTableCell?0:level,body):body;
}
[ThreadStatic] static bool pasteInTableCell;
[ThreadStatic] static bool pasteInTableHeaderCell;
static string HtmlTable(PasteNode node,PasteStyle style,int depth){
    var captions=new PasteBlocks();
    foreach(var child in node.Children)if(child.Tag=="caption"){
        string caption=HtmlChildren(child,HtmlStyle(child,style),depth);
        if(!String.IsNullOrWhiteSpace(caption))captions.Add(caption);
    }
    string body=HtmlTableBody(node,style,depth);
    if(body==null||!captions.HasBlock)return body;
    if(body.Length>0)captions.Add(body);
    return captions.Finish();
}
static string HtmlTableBody(PasteNode node,PasteStyle style,int depth){
    var rows=new List<PasteNode>();var rowGroups=new List<int>();HtmlRows(node,rows,rowGroups);
    if(!MarkdownWriter.PasteTableFits(rows.Count,1))return null;
    if(rows.Count==1){
        PasteNode singleCell=null;int cellCount=0;
        foreach(var cell in rows[0].Children){if(cell.Tag=="td"||cell.Tag=="th"){singleCell=cell;cellCount++;}}
        if(cellCount==1&&PasteSpan(singleCell,"colspan")==1&&PasteSpan(singleCell,"rowspan")==1){
            var singleStyle=HtmlStyle(singleCell,HtmlStyle(rows[0],style));singleStyle.KeepWordLabel=true;
            return HtmlChildren(singleCell,singleStyle,depth);
        }
    }
    var grids=new List<string[]>(rows.Count);var placed=new List<string>();var carry=new List<int>();int columns=0,groupEnd=0,gridColumns=0;
    var widths=new int[rows.Count];
    for(int i=0;i<rows.Count;i++)gridColumns=Math.Max(gridColumns,widths[i]=PasteRowColumns(rows[i]));
    for(int rowIndex=0;rowIndex<rows.Count;rowIndex++){
        var row=rows[rowIndex];
        var rowStyle=HtmlStyle(row,style);
        if(rowIndex==groupEnd){
            groupEnd=rowIndex+1;
            while(groupEnd<rows.Count&&rowGroups[groupEnd]==rowGroups[rowIndex])groupEnd++;
        }
        placed.Clear();int column=0,widthAfter=widths[rowIndex];
        foreach(var cell in row.Children){
            if(cell.Tag!="td"&&cell.Tag!="th")continue;
            int span=PasteSpan(cell,"colspan");widthAfter-=MarkdownWriter.PasteColumns(span);
            while(column<carry.Count&&carry[column]>0){carry[column]--;column++;}
            int colspan=MarkdownWriter.PasteColumnSpan(span,column,widthAfter,gridColumns);
            int rawRowSpan=PasteExplicitZero(cell,"rowspan")?0:PasteSpan(cell,"rowspan");
            int rowspan=HtmlTableModel.ClampRowSpan(rawRowSpan,rowIndex,groupEnd,rows.Count);
            for(int k=1;k<colspan&&column+k<carry.Count;k++)if(carry[column+k]>0){colspan=k;break;}
            if(!MarkdownWriter.PasteTableFits(rows.Count,column+colspan))return null;
            bool prevInCell=pasteInTableCell,prevInHeader=pasteInTableHeaderCell;
            pasteInTableCell=true;
            bool isHeaderCell=grids.Count==0;
            pasteInTableHeaderCell=isHeaderCell;
            var cellStyle=HtmlStyle(cell,rowStyle);cellStyle.KeepWordLabel=true;
            if(isHeaderCell&&!cellStyle.ExplicitBold)cellStyle.Bold=false;
            string cellMarkdown;
            try{cellMarkdown=HtmlChildren(cell,cellStyle,depth);}
            finally{pasteInTableCell=prevInCell;pasteInTableHeaderCell=prevInHeader;}
            while(placed.Count<column)placed.Add(null);
            placed.Add(cellMarkdown);
            if(rowspan>1){
                while(carry.Count<column+colspan)carry.Add(0);
                for(int k=0;k<colspan;k++)carry[column+k]=rowspan-1;
            }
            column+=colspan;
        }
        for(int next=column;next<carry.Count;next++)if(carry[next]>0){carry[next]--;column=next+1;}
        if(!MarkdownWriter.PasteTableFits(rows.Count,column))return null;
        while(placed.Count<column)placed.Add(null);
        grids.Add(placed.ToArray());if(column>columns)columns=column;
    }
    var result=new StringBuilder();
    for(int i=0;i<grids.Count;i++){
        var cells=grids[i];
        if(i>0)result.Append('\n');
        if(!pasteInTableCell)result.Append("| ");
        for(int col=0;col<columns;col++){
            if(col>0)result.Append(pasteInTableCell?" · ":" | ");
            if(col<cells.Length)result.Append(pasteInTableCell?cells[col]:SerializePasteCell(cells[col]));
        }
        if(!pasteInTableCell)EndPasteRow(result,columns,i==0);
    }
    return result.ToString();
}
static int PasteRowColumns(PasteNode row){int width=0;foreach(var cell in row.Children)if(cell.Tag=="td"||cell.Tag=="th")width+=MarkdownWriter.PasteColumns(PasteSpan(cell,"colspan"));return width;}
static int PasteSpan(PasteNode node,string name){int value;string raw=HtmlAttribute(node.Raw,name);return raw.Length>0&&Int32.TryParse(raw,out value)&&value>1?value:1;}
static bool PasteExplicitZero(PasteNode node,string name){string value=HtmlAttribute(node.Raw,name);if(value==null)return false;value=value.Trim();if(value.Length==0)return false;foreach(char c in value)if(c!='0')return false;return true;}
static string HtmlMsoList(PasteNode node,PasteStyle style,int depth,char initialDelimiter,out char lastOrdered){
    lastOrdered='\0';style.KeepWordLabel=false;
    int level=node.Word==null?1:node.Word.Level;
    string label=MsoListLabel(node).Trim();
    int end=PasteDigits(label,0,label.Length);
    bool numbered=end>0&&end<label.Length&&(label[end]=='.'||label[end]==')');
    string bullet,list=node.Word==null?"":node.Word.Id,sequence=node.Word==null?":":node.Word.Sequence;
    PasteWordLevel definition;
    bool ordered=PasteListOrdered(list,level,numbered,out definition);
    bool alphabetic;
    int shown=PasteMsoOwnNumber(label,definition,level,out alphabetic);
    if(!definition.Specified&&shown>=0&&Char.IsLetter(label[0])&&label.IndexOf('.')>=0)ordered=true;
    if(alphabetic&&(!definition.Specified&&(label.IndexOf('.')>=0||label.IndexOf(')')>=0)||ordered&&definition.Count>1)){
        style.KeepWordLabel=true;bullet="";
    }else if(ordered){
        char delimiter;int value=PasteListNumber(sequence+":"+level,shown,level==1?initialDelimiter:'.',out delimiter);
        bullet=value==0?"0\\. ":PasteOrderedMarker(value,delimiter);if(level==1&&value>0)lastOrdered=delimiter;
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
    if(body.IndexOf('\n')<0)return indent+bullet+body;
    return indent+bullet+body.Replace("\n","\n"+indent+new string(' ',bullet.Length));
}
sealed class PasteWordStyle {
    internal string Id="",Sequence;
    internal int Level=1;
    internal bool Ignore,List;
}
static bool PasteWordChar(char c){
    if(Char.IsLetterOrDigit(c)||c=='\u200c'||c=='\u200d')return true;
    var kind=Char.GetUnicodeCategory(c);
    return kind==System.Globalization.UnicodeCategory.NonSpacingMark||kind==System.Globalization.UnicodeCategory.ConnectorPunctuation;
}
static string PasteWordField(string css,int start,int end,string name,bool last){
    int first=-1,stop=0;
    while(start<end){
        int at=css.IndexOf(name,start,end-start,StringComparison.OrdinalIgnoreCase);
        if(at<0)break;
        start=at+name.Length;
        if(PasteWordChar(css[at-1])||start==end||!Char.IsDigit(css[start]))continue;
        first=start;stop=PasteDigits(css,first,end);
        if(!last)break;
        start=stop;
    }
    return first<0?null:css.Substring(first,stop-first);
}
static PasteWordStyle ReadPasteWordStyle(string css){
    PasteWordStyle style=null;string level=null,lfo=null;
    int fieldsEnd=0;
    for(int start=0;start+8<=css.Length;){
        int found=css.IndexOf("mso-list",start,StringComparison.OrdinalIgnoreCase);
        if(found<0)break;
        start=PasteSkipSpace(css,found+8,css.Length);
        if(start>=css.Length||css[start]!=':')continue;
        start=PasteSkipSpace(css,start+1,css.Length);
        if(style==null)style=new PasteWordStyle();
        int before=PasteTrimEnd(css,0,found);
        if(before==0||css[before-1]==';')style.List=true;
        if(start+6<=css.Length&&PasteEquals(css,start,start+6,"ignore"))style.Ignore=true;
        if(style.Id.Length==0){
            int p=start;
            while(p<css.Length&&PasteLetter(css[p]))p++;
            if(p>start&&p<css.Length&&Char.IsDigit(css[p]))style.Id=css.Substring(start,PasteDigits(css,p,css.Length)-start).ToLowerInvariant();
        }
        if(start<fieldsEnd)continue;
        fieldsEnd=css.IndexOf(';',start);
        if(fieldsEnd<0)fieldsEnd=css.Length;
        if(level==null)level=PasteWordField(css,start,fieldsEnd,"level",false);
        if(lfo==null)lfo=PasteWordField(css,start,fieldsEnd,"lfo",true);
    }
    if(style!=null){
        int number;
        if(level!=null&&Int32.TryParse(level,out number))style.Level=Math.Max(1,Math.Min(9,number));
        style.Sequence=style.Id+":"+lfo;
    }
    return style;
}
struct PasteWordLevel {
    internal bool Specified,Ordered,HasText;
    internal int Count,Own;
}
[ThreadStatic] static Dictionary<string,PasteWordLevel> pasteListLevels;
[ThreadStatic] static Dictionary<string,bool> pasteListTypes;
[ThreadStatic] static Dictionary<string,int> pasteListCount;
[ThreadStatic] static Dictionary<string,char> pasteListDelimiters;
[ThreadStatic] static Dictionary<string,int[]> pasteListWidths;
static string PasteCssValue(string css,int start,int end,string name){
    while(start<end){
        int p=PasteSkipSpace(css,start,end);
        if(p+name.Length<=end&&PasteEquals(css,p,p+name.Length,name)){
            p=PasteSkipSpace(css,p+name.Length,end);
            if(p<end&&css[p]==':'){
                p=PasteSkipSpace(css,p+1,end);
                int stop=css.IndexOf(';',p,end-p);
                return css.Substring(p,PasteTrimEnd(css,p,stop<0?end:stop)-p);
            }
        }
        int next=css.IndexOf(';',start,end-start);
        if(next<0)break;
        start=next+1;
    }
    return "";
}
static PasteWordLevel ParsePasteWordLevel(string format,string text,char level){
    int bar=format.IndexOf('|');
    if(bar>=0){text=(format.Substring(bar+1)+"|"+text).Trim();format=format.Substring(0,bar).Trim();}
    format=format.ToLowerInvariant();
    var result=new PasteWordLevel {Specified=format.Length>0||text.Length>0,HasText=text.Length>0};
    if(format.Length>0)result.Ordered=format!="bullet"&&format!="none"&&format!="image";
    for(int i=0;i+1<text.Length;i++){
        if(text[i]!='%'||!Char.IsDigit(text[i+1]))continue;
        if(format.Length==0)result.Ordered=true;
        char digit=text[i+1];
        if(digit<'1'||digit>'9'||i+2<text.Length&&text[i+2]>='0'&&text[i+2]<='9')continue;
        result.Count++;
        if(digit==level)result.Own=result.Own==0?result.Count:-1;
    }
    return result;
}
static void ReadPasteListBlocks(string html,int start,bool levels){
    while(start>=0&&start<html.Length){
        int at=html.IndexOf("@list",start,StringComparison.OrdinalIgnoreCase);
        if(at<0)break;
        start=at+5;
        int name=PasteSkipSpace(html,start,html.Length);
        if(name==start||name>=html.Length||html[name]!='l'&&html[name]!='L')continue;
        int nameEnd=PasteDigits(html,name+1,html.Length);
        if(nameEnd==name+1)continue;
        int p=PasteSkipSpace(html,nameEnd,html.Length),level=0,levelEnd=0;
        if(levels){
            if(p==html.Length||html[p]!=':')continue;
            p=PasteSkipSpace(html,p+1,html.Length);
            if(p+5>html.Length||!PasteEquals(html,p,p+5,"level"))continue;
            level=p+5;levelEnd=PasteDigits(html,level,html.Length);
            if(level==levelEnd)continue;
            p=PasteSkipSpace(html,levelEnd,html.Length);
        }
        if(p==html.Length||html[p]!='{')continue;
        int close=html.IndexOf('}',p+1);
        if(close<0)break;
        string id=html.Substring(name,nameEnd-name);
        if(levels){
            string format=PasteCssValue(html,p+1,close,"mso-level-number-format");
            string text=PasteCssValue(html,p+1,close,"mso-level-text");
            pasteListLevels[id+":"+html.Substring(level,levelEnd-level)]=ParsePasteWordLevel(format,text,html[level]);
        }else pasteListTypes[id]=PasteCssValue(html,p+1,close,"mso-list-type").IndexOf("num",StringComparison.OrdinalIgnoreCase)>=0;
        start=close+1;
    }
}
static void ReadPasteListLevels(string html){
    pasteListLevels=null;pasteListTypes=null;pasteListCount=null;pasteListDelimiters=null;pasteListWidths=null;
    if(String.IsNullOrEmpty(html))return;
    int first=html.IndexOf("@list",StringComparison.OrdinalIgnoreCase);
    if(first<0)return;
    pasteListLevels=new Dictionary<string,PasteWordLevel>(StringComparer.OrdinalIgnoreCase);
    pasteListTypes=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
    ReadPasteListBlocks(html,first,false);ReadPasteListBlocks(html,first,true);
}
static bool PasteListOrdered(string list,int level,bool labelNumber,out PasteWordLevel definition){
    definition=new PasteWordLevel();
    if(list.Length>0&&pasteListLevels!=null&&pasteListLevels.TryGetValue(list+":"+level,out definition)&&definition.Specified)return definition.Ordered;
    bool numbered;
    return labelNumber||list.Length>0&&pasteListTypes!=null&&pasteListTypes.TryGetValue(list,out numbered)&&numbered;
}
static int PasteMsoOwnNumber(string label,PasteWordLevel definition,int level,out bool alphabetic){
    alphabetic=false;
    int count=0,first=0,end=0;
    for(int at=0;at<label.Length;){
        if(Char.IsLetter(label[at])){
            while(at<label.Length&&Char.IsLetter(label[at]))at++;
            count++;
            if(!definition.HasText||count==definition.Own){first=end=0;alphabetic=true;}
            continue;
        }
        if(!Char.IsDigit(label[at])){at++;continue;}
        int start=at;at=PasteDigits(label,at,label.Length);count++;
        if(!definition.HasText||count==definition.Own){first=start;end=at;alphabetic=false;}
    }
    if(definition.HasText?count!=definition.Count:count!=1&&count!=level)return -1;
    int value;
    return first<end&&Int32.TryParse(label.Substring(first,end-first),out value)?value:-1;
}
static int PasteListNumber(string key,int shown,char initialDelimiter,out char delimiter){
    if(pasteListCount==null)pasteListCount=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    if(pasteListDelimiters==null)pasteListDelimiters=new Dictionary<string,char>(StringComparer.OrdinalIgnoreCase);
    int last;bool hasLast=pasteListCount.TryGetValue(key,out last);
    if(!pasteListDelimiters.TryGetValue(key,out delimiter))delimiter=initialDelimiter;
    int value=shown;
    if(value<0)value=hasLast&&last>0&&last<Int32.MaxValue?last+1:1;
    else if(hasLast&&last<Int32.MaxValue)delimiter=MarkdownWriter.OrderedRunDelimiter(delimiter,last+1,value,true);
    pasteListCount[key]=value;pasteListDelimiters[key]=delimiter;return value;
}
static string MsoListLabel(PasteNode node){return MsoListLabel(node,0);}
static string MsoListLabel(PasteNode node,int depth){
    if(depth>64)return "";
    if(PasteMsoIgnore(node))return PastePlain(node);
    if(node.First==null)return "";
    foreach(var child in node.Children){string label=MsoListLabel(child,depth+1);if(label.Length>0)return label;}
    return "";
}
static bool PasteMsoList(PasteNode node){return node.Tag=="p"&&(node.HasWordLabel||node.Word!=null&&node.Word.List);}
static bool PasteMsoIgnore(PasteNode node){return node.Word!=null&&node.Word.Ignore;}
// CF_HTML fragment context may carry inherited styles outside the selected markup: https://learn.microsoft.com/en-us/windows/win32/dataxchg/html-clipboard-format
static string WrapClipboardFragment(string prefix,string fragment,int start,int count){return new PasteReader(prefix).Wrap(fragment,start,count);}
static int PasteHeaderOffset(string html,string field){
    int end=Math.Min(html.Length,4096);
    for(int at=0;at+field.Length<=end;){
        if(PasteEquals(html,at,at+field.Length,field)){
            int first=PasteSkipSpace(html,at+field.Length,end),last=PasteDigits(html,first,end),value;
            if(first<last)return Int32.TryParse(html.Substring(first,last-first),out value)?value:-1;
        }
        int next=html.IndexOf('\n',at,end-at);
        if(next<0)break;
        at=next+1;
    }
    return -1;
}
static bool ClipboardSelection(string html,out int from,out int to){
    from=html.IndexOf("<!--StartFragment-->",StringComparison.OrdinalIgnoreCase);
    to=from<0?-1:html.IndexOf("<!--EndFragment-->",StringComparison.OrdinalIgnoreCase);
    return from>=0&&to>=from+20;
}
static string ClipboardFragment(string html,bool preserveContext=false){
    int from,to;
    if(ClipboardSelection(html,out from,out to))
        return preserveContext?WrapClipboardFragment(html.Substring(0,from),html,from+20,to-from-20):html.Substring(from+20,to-from-20);
    return ClipboardOffsetFragment(html,preserveContext);
}
static string ClipboardOffsetFragment(string html,bool preserveContext){
    if(html.StartsWith("Version:",StringComparison.OrdinalIgnoreCase)){
        byte[] bytes=null;
        foreach(string scope in new[]{"Fragment","HTML"}){
            int first=PasteHeaderOffset(html,"Start"+scope+":"),last=PasteHeaderOffset(html,"End"+scope+":");
            if(first<0||last<first)continue;
            if(bytes==null)bytes=Encoding.UTF8.GetBytes(html);
            if(last<=bytes.Length)try{
                var utf8=new UTF8Encoding(false,true);
                string selected=utf8.GetString(bytes,first,last-first);
                return preserveContext?WrapClipboardFragment(utf8.GetString(bytes,0,first),selected,0,selected.Length):selected;
            }catch(DecoderFallbackException){}
        }
    }
    return html;
}
static readonly char[] ExternalPasteSpaces={'\u00a0','\u200b','\ufeff'};
static string ClipboardMarkdown(string html){
    string markdown;
    try{
        ReadPasteListLevels(html);
        var style=PasteStyle.Empty;style.Work=new PasteChunks();
        int from,to;
        bool selection=ClipboardSelection(html,out from,out to);
        string fragment=selection?html:ClipboardOffsetFragment(html,true);
        var store=PasteStorage.Rent(fragment);
        try{
            var reader=new PasteReader(fragment,store);
            markdown=HtmlChildren(selection?reader.ReadSelection(from,to):reader.Read(false),style,0);
        }
        finally{store.Release();}
        if(markdown.IndexOfAny(ExternalPasteSpaces)>=0)markdown=MarkdownClipboard.NormalizeExternal(markdown);
    }catch(Exception){return null;}
    return String.IsNullOrWhiteSpace(markdown)?null:markdown;
}
}}

