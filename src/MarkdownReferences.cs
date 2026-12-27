using System;
using System.Collections.Generic;
using System.Windows.Documents;
using System.Windows.Media;
namespace MDNote {
internal class ReferenceTable {
    internal readonly Dictionary<string,string> Links=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string,int> Notes=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string,int> NoteLines=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    internal readonly Dictionary<string,int> LinkLines=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    internal static string LinkId(string id){
        id=id.Trim();
        System.Text.StringBuilder result=null;
        int start=0;
        for(int i=0;i<id.Length;i++){
            if(!LabelSpace(id[i]))continue;
            int first=i;
            while(i+1<id.Length&&LabelSpace(id[i+1]))i++;
            if(i==first&&id[i]==' ')continue;
            if(result==null)result=new System.Text.StringBuilder(id.Length);
            result.Append(id,start,first-start).Append(' ');
            start=i+1;
        }
        return result==null?id:result.Append(id,start,id.Length-start).ToString();
    }
    static bool LabelSpace(char c){return c==' '||c=='\t'||c=='\r'||c=='\n';}
    internal int Number(string id){int number;return Notes.TryGetValue(id,out number)?number:0;}
    internal void AddNote(string id,int line){if(!Notes.ContainsKey(id)){Notes.Add(id,Notes.Count+1);NoteLines.Add(id,line);}}
    internal bool OwnsNote(string id,int line){int registered;return NoteLines.TryGetValue(id,out registered)&&registered==line;}
    internal int OwnedNoteNumber(string id,int line,int quoteDepth){return quoteDepth==0&&OwnsNote(id,line)?Number(id):0;}
    internal void AddLink(string id,string body,int line=-1){id=LinkId(id);if(!Links.ContainsKey(id)){Links.Add(id,body);if(line>=0)LinkLines.Add(id,line);}}
    internal bool OwnsLink(string id,int line,int quoteDepth){int registered;return quoteDepth==0&&LinkLines.TryGetValue(LinkId(id),out registered)&&registered==line;}
    internal virtual bool FindLink(string id,out string body){
        if(!Links.TryGetValue(LinkId(id),out body))return false;
        body=MarkdownPlainText.SerializeReferenceTarget(body);return true;
    }

    sealed class DocumentLinks : ReferenceTable {
        readonly ReferenceTable local;
        readonly IReadOnlyDictionary<string,string> document;
        internal DocumentLinks(ReferenceTable local,IReadOnlyDictionary<string,string> document){this.local=local;this.document=document;}
        internal override bool FindLink(string id,out string body){
            string address;
            if(document.TryGetValue(LinkId(id),out address)){
                body=MarkdownPlainText.SerializeReferenceAddress(address,false);return true;
            }
            return local.FindLink(id,out body);
        }
    }
    internal ReferenceTable WithDocumentLinks(IReadOnlyDictionary<string,string> document){
        return document==null||document.Count==0?this:new DocumentLinks(this,document);
    }

    internal static bool CanDefine(MarkdownLivePreview.LineBlockInfo block,int quoteDepth=0){
        return quoteDepth==0&&block.Kind==MarkdownLivePreview.LineBlockKind.None&&!block.InFrontMatter&&!block.InFence&&
            !block.InHtmlPre&&!block.InHtmlTable&&!block.InMath&&!block.InTable;
    }

    internal struct FootnoteBodyRange {
        internal int FirstLine, FirstStart, EndLineExclusive;
    }

    internal static int FootnoteContinuationStart(string line){
        if(line==null||(!line.StartsWith("    ",StringComparison.Ordinal)&&!line.StartsWith("\t",StringComparison.Ordinal)))return -1;
        int p=0;
        while(p<line.Length&&Char.IsWhiteSpace(line[p]))p++;
        return p;
    }

    internal static bool TryFootnoteBodyRange(string[] lines,int index,MarkdownLivePreview.LineBlockInfo block,out FootnoteBodyRange range){
        range=new FootnoteBodyRange();
        if(lines==null||index<0||index>=lines.Length||!block.StateKnown||!CanDefine(block))return false;
        string line=lines[index];
        if(line==null)return false;
        int at=MarkdownPlainText.DefinitionStart(line);
        bool note;int idStart,idEnd,colon,start,end;
        if(!MarkdownPlainText.DefinitionAt(line,at,out note,out idStart,out idEnd,out colon,out start,out end)||!note)return false;
        while(start<end&&(line[start]==' '||line[start]=='\t'))start++;
        int last=index+1;
        while(last<lines.Length&&FootnoteContinuationStart(lines[last])>=0)last++;
        range=new FootnoteBodyRange {FirstLine=index,FirstStart=start,EndLineExclusive=last};
        return true;
    }

    internal void Scan(string[] lines,int frontMatter,Action checkpoint=null,bool includeLinkTitles=false,int lineOffset=0){
        MarkdownLivePreview.WalkBlocks(lines,frontMatter,delegate(MarkdownLivePreview.ArrayBlockLine entry){
            if(checkpoint!=null)checkpoint();
            CollectDefinition(lines[entry.Index],entry.Block,lineOffset+entry.Index,includeLinkTitles);
            return true;
        });
    }
    internal void CollectDefinition(string line,MarkdownLivePreview.LineBlockInfo block,int lineIndex,bool includeLinkTitles=false){
        if(line==null||!CanDefine(block))return;
        string id,body;bool note;
        if(!MarkdownPlainText.TryDefinition(line,out id,out body,out note,includeLinkTitle:includeLinkTitles))return;
        if(note)AddNote(id,lineIndex);
        else AddLink(id,body,lineIndex);
    }
}
public static partial class Markdown {
    sealed class ReferenceContext : ReferenceTable {internal string Family;}
    [ThreadStatic] static ReferenceContext referenceContext;
    public static FlowDocument Parse(string text,double size,string family,Brush foreground,bool dark,string file,string imageLabel=null){bool root=referenceContext==null;try{if(root){referenceContext=new ReferenceContext {Family=family};string[] lines=text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');int frontMatter=!skipFrontMatter?MarkdownLivePreview.FrontMatterEnd(lines):0;var checkpoint=printParseCheckpoint;referenceContext.Scan(lines,frontMatter,checkpoint==null?(Action)null:delegate{CheckPrintParse(checkpoint);});}var parsed=ParseCore(text,size,family,foreground,dark,file,imageLabel);if(root&&RichCopy)RichCopyFonts(parsed);return parsed;}finally{if(root)referenceContext=null;}}
    static bool TryDefinition(string line,out string id,out string body,out bool note){return MarkdownPlainText.TryDefinition(line,out id,out body,out note);}
    static int NoteNumber(string id){return referenceContext==null?0:referenceContext.Number(id);}
    static string ExpandReferences(string value){return referenceContext==null?value:MarkdownPlainText.ExpandReferences(value,referenceContext);}
}
}
