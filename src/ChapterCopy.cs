using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Utils;

namespace MDNote {
internal enum ChapterRefusal { None, Target, Place, Links, Names, OpenEnd, Source }

internal sealed class ChapterNames {
    readonly Dictionary<string,string> defined=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> mentioned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly char[] ScanMarkers={'[','$','`','~'};
    internal static readonly ChapterNames Empty=new ChapterNames();
    internal static bool IsNote(string key){return key.StartsWith("^",StringComparison.Ordinal);}
    internal static bool Resolves(ReferenceTable references,string key){return IsNote(key)?references.Notes.ContainsKey(key.Substring(1)):references.Links.ContainsKey(ReferenceTable.LinkId(key));}
    internal void Define(string key,string content){if(!defined.ContainsKey(key))defined.Add(key,content);}
    internal void AddTo(ReferenceTable references){
        foreach(var entry in defined)if(IsNote(entry.Key))references.AddNote(entry.Key.Substring(1),-1);else references.AddLink(entry.Key,entry.Value);
    }
    internal bool Keeps(ChapterNames other){
        foreach(var entry in other.defined)if(!DefinesSame(entry.Key,entry.Value))return false;
        return true;
    }
    internal bool EndsInDefinition;
    internal bool DefinesAny{get{return defined.Count!=0;}}
    internal bool Defines(string key){return defined.ContainsKey(key);}
    internal bool DefinesSame(string key,string content){string found;return defined.TryGetValue(key,out found)&&String.Equals(found,content,StringComparison.Ordinal);}
    internal bool Uses(string key){return mentioned.Contains(key)||defined.ContainsKey(key);}
    internal static ChapterNames Scan(TextDocument document){
        return ScanSource(document.CreateSnapshot());
    }
    internal static ChapterNames ScanSource(ITextSource document){
        var names=new ChapterNames();
        if(document.TextLength==0)return names;
        string open=null;StringBuilder body=null;
        Action close=delegate{
            if(open!=null)names.Define(open,body.ToString());
            open=null;body=null;
        };
        Action<string,bool,bool,bool> visit=delegate(string text,bool mayMention,bool table,bool canDefine){
            bool continued=false;
            if(open!=null){
                continued=ReferenceTable.FootnoteContinuationStart(text)>=0;
                if(continued)body.Append('\n').Append(text.Trim());
                else close();
            }
            if(!MarkdownPlainText.BlankLine(text))names.EndsInDefinition=continued;
            if(!mayMention)return;
            int first=text.IndexOf('[');
            if(first<0)return;
            for(int at=first;at>=0;at=text.IndexOf('[',at+1)){
                string found=MentionAt(text,at,table);
                if(found!=null)names.mentioned.Add(found);
            }
            string id,value;bool note;
            if(!canDefine||!MarkdownPlainText.TryDefinition(text,out id,out value,out note,includeLinkTitle:true))return;
            close();
            names.EndsInDefinition=true;
            string key=note?"^"+id:ReferenceTable.LinkId(id);
            if(note){open=key;body=new StringBuilder(value.Trim());}
            else names.Define(key,value.Trim());
        };
        var chunks=new MarkdownChunks(document,document.TextLength);
        bool simple=BracketRows.TryWalk(document,document.TextLength,chunks,delegate(int start,int length,bool candidate,bool blank,char[] buffer,int index){
            if(open!=null&&(length==0||buffer[index]!=' '&&buffer[index]!='\t'))close();
            if(open==null){
                if(!blank)names.EndsInDefinition=false;
                if(!candidate)return;
                if(length>MarkdownLivePreview.ParseLimit){names.LongMentions(document,start,length,false);return;}
                if(names.PlainMentions(buffer,index,index+length))return;
            }
            bool shortLine=length<=MarkdownLivePreview.ParseLimit;
            visit(shortLine?new string(buffer,index,length):document.GetText(start,length),candidate,false,shortLine);
        });
        if(!simple){
            names=new ChapterNames();open=null;body=null;
            if(document.IndexOfAny(ScanMarkers,0,document.TextLength)<0)return names;
            MarkdownLivePreview.WalkBlocks(document,CancellationToken.None,delegate(MarkdownLivePreview.StreamBlockLine row){
                bool mayMention=MarkdownLivePreview.ChapterMayMention(row.Block);
                if(row.Length>MarkdownLivePreview.ParseLimit&&open==null&&!names.EndsInDefinition){
                    if(mayMention)names.LongMentions(document,row.Offset,row.Length,row.Block.InTable);
                    return;
                }
                string text=row.Length>MarkdownLivePreview.ParseLimit?document.GetText(row.Offset,row.Length):row.Text??String.Empty;
                visit(text,mayMention,row.Block.InTable,ReferenceTable.CanDefine(row.Block));
            });
        }
        close();
        return names;
    }
    internal bool DefinesUnresolved(HashSet<string> mentions,ReferenceTable references){
        foreach(string key in mentions)if(defined.ContainsKey(key)&&!Resolves(references,key))return true;
        return false;
    }
    const int ReferenceBudget=129;
    bool PlainMentions(char[] buffer,int from,int stop){
        for(int at=from;at<stop;at++){
            if(buffer[at]!='[')continue;
            bool note=at+1<stop&&buffer[at+1]=='^';
            int first=at+(note?2:1),end=first;
            while(end<stop&&end-first<ReferenceBudget){
                char c=buffer[end];
                if(c=='\\')return false;
                if(c=='['||c==']')break;
                end++;
            }
            if(end>=stop||end-first>=ReferenceBudget||buffer[end]!=']'||end==first)continue;
            if(end+1<stop&&buffer[end+1]==':')return false;
            string label=MarkdownLivePreview.ChapterLabel(new string(buffer,first,end-first),false,note);
            mentioned.Add(note?"^"+label:label);
            at=end;
        }
        return true;
    }
    void LongMentions(ITextSource source,int start,int length,bool table){
        int end=start+length;
        for(int at=start;at<end;){
            at=source.IndexOf('[',at,end-at);
            if(at<0)break;
            int count=Math.Min(end-at,MarkdownLivePreview.ParseLimit);
            string text=source.GetText(at,Math.Min(end-at,count+ReferenceBudget+1));
            for(int i=0;i>=0&&i<count;i=text.IndexOf('[',i+1)){
                string key=MentionAt(text,i,table);
                if(key!=null)mentioned.Add(key);
            }
            at+=count;
        }
    }
    static string MentionAt(string text,int at,bool table){
        bool note=at+1<text.Length&&text[at+1]=='^';
        int start=at+(note?2:1),budget=ReferenceBudget;
        int end=MarkdownLivePreview.ReferenceIdEnd(text,start,ref budget);
        return end>start?(note?"^":"")+MarkdownLivePreview.ChapterLabel(text.Substring(start,end-start),table,note):null;
    }
    internal static List<string> Mentions(string text,bool table){
        var keys=new List<string>();
        for(int at=text.IndexOf('[');at>=0;at=text.IndexOf('[',at+1)){
            string key=MentionAt(text,at,table);
            if(key!=null)keys.Add(key);
        }
        return keys;
    }
}

internal sealed class ChapterPayload {
    internal const string Format="MDNote.ChapterSource";
    internal string Title,Body,SourceFolder;
    internal readonly List<string> Definitions=new List<string>();
    internal ChapterNames Relied;
    internal bool EndsApart;
    struct LineEdit { internal int Line,Start,Length;internal string Text; }
    sealed class Block {
        internal string[] Lines;
        internal int First,Last;
        internal string Key,Suffix;
        internal MarkdownLivePreview.ChapterScan Scan;
        internal string Content{get{return DefinitionContent(Lines,First);}}
        internal List<string> Uses{get{return Scan.Uses(Lines,First,Last);}}
    }

    internal static ChapterPayload Capture(TextDocument document,HeadingEntry entry,string sourceFolder){
        var payload=new ChapterPayload {Title=entry.RawTitle,SourceFolder=sourceFolder,
            Body=MarkdownClipboard.CanonicalNewlines(document.GetText(entry.Offset,entry.SectionEndOffset-entry.Offset))};
        if(payload.Body.IndexOf('[')>=0)payload.CaptureDefinitions(document,entry.LineNumber,entry.SectionEndLine);
        return payload;
    }
    void CaptureDefinitions(TextDocument document,int first,int last){
        var references=new ReferenceTable();
        MarkdownLivePreview.WalkBlocks(document.CreateSnapshot(),CancellationToken.None,delegate(MarkdownLivePreview.StreamBlockLine row){
            references.CollectDefinition(row.Text,row.Block,row.LineNumber);
        });
        var outside=new SortedDictionary<int,string>();
        var pending=new Stack<string>();pending.Push(Body);
        while(pending.Count!=0){
            var lines=pending.Pop().Split('\n');
            foreach(string key in MarkdownLivePreview.ScanChapter(lines,references).Uses(lines,0,lines.Length-1)){
                int at;bool note=ChapterNames.IsNote(key);
                if(!(note?references.NoteLines:references.LinkLines).TryGetValue(note?key.Substring(1):key,out at)||
                    at>=first&&at<=last||outside.ContainsKey(at))continue;
                string block=DefinitionText(document,at,note);
                outside.Add(at,block);pending.Push(block);
            }
        }
        Definitions.AddRange(outside.Values);
    }
    static string DefinitionText(TextDocument document,int number,bool note){
        var line=document.GetLineByNumber(number);
        string text=document.GetText(line.Offset,line.Length).TrimStart(' ','\t');
        if(!note)return text;
        var block=new StringBuilder(text);
        for(line=line.NextLine;line!=null;line=line.NextLine){
            text=document.GetText(line.Offset,line.Length);
            if(ReferenceTable.FootnoteContinuationStart(text)<0)break;
            block.Append('\n').Append(text);
        }
        return block.ToString().TrimEnd('\n',' ','\t');
    }

    internal string Serialize(){
        var value=new StringBuilder(SourceFolder??String.Empty);
        foreach(string block in Definitions)value.Append('\n').Append(block);
        return value.ToString();
    }
    internal static ChapterPayload Restore(string markdown,string serialized){
        int split=serialized.IndexOf('\n');
        var payload=new ChapterPayload {Body=MarkdownClipboard.CanonicalNewlines(markdown),SourceFolder=split<0?serialized:serialized.Substring(0,split)};
        if(split<0)return payload;
        var block=new StringBuilder();
        foreach(string line in serialized.Substring(split+1).Split('\n')){
            if(block.Length!=0&&ReferenceTable.FootnoteContinuationStart(line)<0){payload.Definitions.Add(block.ToString());block.Length=0;}
            if(block.Length!=0)block.Append('\n');
            block.Append(line);
        }
        if(block.Length!=0)payload.Definitions.Add(block.ToString());
        return payload;
    }

    internal bool DependsOnSource{get{
        if(Definitions.Count!=0)return true;
        if(String.IsNullOrEmpty(SourceFolder))return false;
        var body=Body.Split('\n');bool angle;
        var scan=MarkdownLivePreview.ScanChapter(body,References(new List<Block>(),body));
        foreach(var targets in new[]{scan.Destinations,scan.Tags})foreach(var target in targets)
            if(RebasedAddress(target,SourceFolder,null,out angle)!=null)return true;
        return false;
    }}
    internal ChapterNames NamesIn(TextDocument document){return Body.IndexOf('[')<0?ChapterNames.Empty:ChapterNames.Scan(document);}

    static ReferenceTable References(List<Block> outside,string[] body){
        var references=new ReferenceTable();
        foreach(var block in outside)references.Scan(block.Lines,0);
        references.Scan(body,0);
        return references;
    }
    internal string ForDocument(ChapterNames names,string documentPath,bool exactEnd,out ChapterRefusal refusal){
        refusal=ChapterRefusal.Source;Relied=null;EndsApart=false;
        var body=Body.Split('\n');var chapter=new Block {Lines=body,Last=body.Length-1};
        var outside=new List<Block>();
        foreach(string text in Definitions){var lines=text.Split('\n');outside.Add(new Block {Lines=lines,Last=lines.Length-1});}
        var parts=new List<Block>(outside);parts.Add(chapter);
        var references=References(outside,body);
        foreach(var part in parts)if(!Rebase(part,references,documentPath))return null;
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in parts)foreach(string line in part.Lines){
            used.UnionWith(ChapterNames.Mentions(line,false));
            if(line.IndexOf("\\|",StringComparison.Ordinal)>=0)used.UnionWith(ChapterNames.Mentions(line,true));
        }
        refusal=ChapterRefusal.Names;
        bool changed=false;
        if(names.DefinesUnresolved(used,references)){
            var combined=Combined(references,names);
            foreach(var part in parts)if(!KeepLiterals(part,references,combined,names,ref changed))return null;
        }
        var scan=chapter.Scan;
        var own=new Dictionary<string,Block>(StringComparer.OrdinalIgnoreCase);
        foreach(var mark in scan.Marks)if(mark.IsDefinition&&!own.ContainsKey(mark.Key))
            own.Add(mark.Key,new Block {Key=mark.Key,Lines=body,First=mark.Line,Last=mark.IsNote?DefinitionEnd(body,mark.Line):mark.Line,Scan=scan});
        var effective=new Dictionary<string,Block>(StringComparer.OrdinalIgnoreCase);
        foreach(var block in outside){
            if(block.Scan.Marks.Count==0||!block.Scan.Marks[0].IsDefinition){refusal=ChapterRefusal.Source;return null;}
            block.Key=block.Scan.Marks[0].Key;
            if(!effective.ContainsKey(block.Key))effective.Add(block.Key,block);
        }
        var relied=new List<Block>();
        var needed=NeededDefinitions(chapter,effective,SharedDefinitions(own,effective,names),relied);
        foreach(var block in own.Values)
            if(names.Defines(block.Key)?ChapterNames.IsNote(block.Key)||!names.DefinesSame(block.Key,block.Content):names.Uses(block.Key)){
                if(!AssignSuffix(block,names,used))return null;
                changed=true;
            }
        foreach(var block in needed)
            if((names.Uses(block.Key)||own.ContainsKey(block.Key))&&!AssignSuffix(block,names,used))return null;
        if(!Rename(body,scan,own,effective,true))return null;
        foreach(var block in needed)if(!Rename(block.Lines,block.Scan,own,effective,false))return null;
        if(needed.Count!=0&&scan.Open){refusal=ChapterRefusal.OpenEnd;return null;}
        string value=String.Join("\n",body);
        bool ended=exactEnd&&value.EndsWith("\n",StringComparison.Ordinal);
        if(needed.Count!=0||!exactEnd&&!scan.Open)value=TrimBlankTail(value);
        if(needed.Count!=0){
            var result=new StringBuilder(value).Append('\n');
            foreach(var block in needed)result.Append('\n').Append(String.Join("\n",block.Lines));
            if(ended)result.Append('\n');
            value=result.ToString();
        }
        if((changed||needed.Count!=0)&&!MeaningHolds(value,names,references,scan,needed,own,effective))return null;
        if(exactEnd&&value.IndexOf('[')>=0){
            var final=ChapterNames.ScanSource(new StringTextSource(value));
            foreach(var block in relied)final.Define(block.Key+block.Suffix,block.Content);
            if(final.DefinesAny)Relied=final;
            EndsApart=relied.Count!=0||final.EndsInDefinition;
        }
        refusal=ChapterRefusal.None;
        return value;
    }
    static string TrimBlankTail(string value){
        int end=value.Length;
        while(end>0&&(value[end-1]=='\n'||value[end-1]==' '||value[end-1]=='\t'))end--;
        int line=value.IndexOf('\n',end);
        return line<0?value:value.Substring(0,line);
    }
    static HashSet<string> SharedDefinitions(Dictionary<string,Block> own,Dictionary<string,Block> effective,ChapterNames names){
        var blocks=new Dictionary<string,Block>(own,StringComparer.OrdinalIgnoreCase);
        foreach(var block in effective.Values)blocks[block.Key]=block;
        var shared=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var users=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        var different=new Queue<string>();List<string> reaching;
        foreach(var block in blocks.Values){
            if(!names.Defines(block.Key)||!names.DefinesSame(block.Key,block.Content)){different.Enqueue(block.Key);continue;}
            shared.Add(block.Key);
            foreach(string key in block.Uses){
                if(!users.TryGetValue(key,out reaching))users.Add(key,reaching=new List<string>());
                reaching.Add(block.Key);
            }
        }
        while(different.Count!=0)
            if(users.TryGetValue(different.Dequeue(),out reaching))foreach(string key in reaching)if(shared.Remove(key))different.Enqueue(key);
        return shared;
    }
    static List<Block> NeededDefinitions(Block chapter,Dictionary<string,Block> effective,HashSet<string> shared,List<Block> relied){
        var needed=new List<Block>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Queue<Block>();pending.Enqueue(chapter);
        while(pending.Count!=0)foreach(string key in pending.Dequeue().Uses){
            Block block;
            if(!effective.TryGetValue(key,out block)||!seen.Add(key))continue;
            relied.Add(block);
            if(shared.Contains(key))continue;
            needed.Add(block);pending.Enqueue(block);
        }
        return needed;
    }
    static int DefinitionEnd(string[] lines,int index){
        while(index+1<lines.Length&&ReferenceTable.FootnoteContinuationStart(lines[index+1])>=0)index++;
        return index;
    }
    static string DefinitionContent(string[] lines,int index){
        string id,value;bool note;
        if(!MarkdownPlainText.TryDefinition(lines[index],out id,out value,out note,includeLinkTitle:true))return String.Empty;
        var content=new StringBuilder(value.Trim());
        if(note)for(int i=index+1,end=DefinitionEnd(lines,index);i<=end;i++)content.Append('\n').Append(lines[i].Trim());
        return content.ToString();
    }
    static bool AssignSuffix(Block block,ChapterNames names,HashSet<string> used){
        for(int number=2;;number++){
            string suffix="-"+number.ToString(System.Globalization.CultureInfo.InvariantCulture),key=block.Key+suffix;
            if(key.Length>128)return false;
            if(names.Uses(key)||!used.Add(key))continue;
            block.Suffix=suffix;return true;
        }
    }
    static string SuffixFor(MarkdownLivePreview.ChapterMark mark,Dictionary<string,Block> own,Dictionary<string,Block> effective,bool body){
        Block block;
        if(effective.TryGetValue(mark.Key,out block)&&!(body&&mark.IsDefinition))return block.Suffix;
        return own.TryGetValue(mark.Key,out block)?block.Suffix:null;
    }
    static bool Rename(string[] lines,MarkdownLivePreview.ChapterScan scan,Dictionary<string,Block> own,Dictionary<string,Block> effective,bool body){
        var edits=new List<LineEdit>();
        foreach(var mark in scan.Marks){
            string suffix=SuffixFor(mark,own,effective,body);
            if(suffix==null)continue;
            string line=lines[mark.Line],label=line.Substring(mark.LabelStart,mark.LabelEnd-mark.LabelStart);
            edits.Add(new LineEdit {Line=mark.Line,Start=mark.At,Text=mark.Kind==MarkdownLivePreview.ChapterMarkKind.Shortcut?"["+label+suffix+"]":
                mark.Kind==MarkdownLivePreview.ChapterMarkKind.Collapsed?label+suffix:suffix});
        }
        foreach(int index in scan.Opaque)foreach(string key in ChapterNames.Mentions(lines[index],false)){
            Block block;
            if(own.TryGetValue(key,out block)&&block.Suffix!=null||effective.TryGetValue(key,out block)&&block.Suffix!=null)return false;
        }
        Apply(lines,edits);
        return true;
    }
    static void Apply(string[] lines,List<LineEdit> edits){
        edits.Sort(delegate(LineEdit a,LineEdit b){return a.Line!=b.Line?a.Line.CompareTo(b.Line):a.Start.CompareTo(b.Start);});
        for(int i=0;i<edits.Count;){
            int index=edits[i].Line,at=0;string line=lines[index];var text=new StringBuilder();
            for(;i<edits.Count&&edits[i].Line==index;i++){
                text.Append(line,at,edits[i].Start-at).Append(edits[i].Text);
                at=edits[i].Start+edits[i].Length;
            }
            lines[index]=text.Append(line,at,line.Length-at).ToString();
        }
    }
    static bool MeaningHolds(string value,ChapterNames names,ReferenceTable references,MarkdownLivePreview.ChapterScan scan,List<Block> needed,Dictionary<string,Block> own,Dictionary<string,Block> effective){
        var lines=value.Split('\n');
        var placed=new ReferenceTable();placed.Scan(lines,0);names.AddTo(placed);
        var after=MarkdownLivePreview.ScanChapter(lines,placed);
        int at=0,links=scan.Destinations.Count;
        if(!SameMarks(after.Marks,ref at,placed,scan,references,own,effective,true))return false;
        foreach(var block in needed){
            if(!SameMarks(after.Marks,ref at,placed,block.Scan,references,own,effective,false))return false;
            links+=block.Scan.Destinations.Count;
        }
        return at==after.Marks.Count&&links==after.Destinations.Count;
    }
    static bool SameMarks(List<MarkdownLivePreview.ChapterMark> after,ref int at,ReferenceTable placed,MarkdownLivePreview.ChapterScan before,ReferenceTable references,Dictionary<string,Block> own,Dictionary<string,Block> effective,bool body){
        foreach(var mark in before.Marks){
            if(at==after.Count||after[at].IsDefinition!=mark.IsDefinition||
                !String.Equals(after[at].Key,mark.Key+SuffixFor(mark,own,effective,body),StringComparison.OrdinalIgnoreCase)||
                ChapterNames.Resolves(placed,after[at].Key)!=ChapterNames.Resolves(references,mark.Key))return false;
            at++;
        }
        return true;
    }

    static ReferenceTable Combined(ReferenceTable references,ChapterNames names){
        var combined=new ReferenceTable();
        foreach(string id in references.Notes.Keys)combined.AddNote(id,-1);
        foreach(var link in references.Links)combined.AddLink(link.Key,link.Value);
        names.AddTo(combined);
        return combined;
    }
    static bool KeepLiterals(Block part,ReferenceTable references,ReferenceTable combined,ChapterNames names,ref bool escaped){
        string before=null;
        for(;;){
            var scan=MarkdownLivePreview.ScanChapter(part.Lines,combined);
            foreach(int index in scan.Opaque)foreach(string key in ChapterNames.Mentions(part.Lines[index],false))
                if(names.Defines(key)&&!ChapterNames.Resolves(references,key))return false;
            var edits=new List<LineEdit>();
            foreach(var mark in scan.Marks)if(!mark.IsDefinition&&names.Defines(mark.Key)&&!ChapterNames.Resolves(references,mark.Key)){
                edits.Add(new LineEdit {Line=mark.Line,Start=mark.Open,Text="\\"});
                edits.Add(new LineEdit {Line=mark.Line,Start=mark.Close,Text="\\"});
            }
            if(edits.Count==0){
                part.Scan=scan;
                return before==null||String.Equals(before,ResolvedMarks(scan,references),StringComparison.Ordinal);
            }
            if(before==null)before=ResolvedMarks(part.Scan,references);
            Apply(part.Lines,edits);escaped=true;
        }
    }
    static string ResolvedMarks(MarkdownLivePreview.ChapterScan scan,ReferenceTable references){
        var marks=new StringBuilder();
        foreach(var mark in scan.Marks)
            if(mark.IsDefinition||ChapterNames.Resolves(references,mark.Key))marks.Append((int)mark.Kind).Append(mark.Key).Append('\n');
        return marks.ToString();
    }

    bool Rebase(Block part,ReferenceTable references,string documentPath){
        part.Scan=MarkdownLivePreview.ScanChapter(part.Lines,references);
        string away=MarkdownLivePreview.DocumentBaseFolder(documentPath);
        if(String.IsNullOrEmpty(SourceFolder)||String.Equals(TrimmedFolder(SourceFolder),TrimmedFolder(away),StringComparison.OrdinalIgnoreCase))return true;
        var edits=new List<LineEdit>();var expected=new List<string>();bool angle;
        foreach(var target in part.Scan.Destinations){
            string moved=RebasedAddress(target,SourceFolder,away,out angle);
            expected.Add(moved??target.Raw);
            if(moved!=null)edits.Add(new LineEdit {Line=target.Line,Start=target.Start,Length=target.Length,Text=angle?"<"+moved+">":moved});
        }
        foreach(var target in part.Scan.Tags){
            string moved=RebasedAddress(target,SourceFolder,away,out angle);
            if(moved!=null)edits.Add(new LineEdit {Line=target.Line,Start=target.Start,Length=target.Length,Text=moved});
        }
        if(edits.Count==0)return true;
        Apply(part.Lines,edits);
        part.Scan=MarkdownLivePreview.ScanChapter(part.Lines,references);
        var after=part.Scan.Destinations;
        if(after.Count!=expected.Count)return false;
        for(int i=0;i<after.Count;i++)if(!String.Equals(after[i].Raw,expected[i],StringComparison.Ordinal))return false;
        return true;
    }
    static string TrimmedFolder(string folder){return folder==null?null:folder.TrimEnd('\\','/');}
    static string RebasedAddress(MarkdownLivePreview.ChapterDestination target,string folder,string documentFolder,out bool angle){
        angle=false;
        bool rooted;string suffix,path;
        try{path=MarkdownCommands.LocalDestinationPath(target.Address.Trim(),true,out rooted,out suffix);}
        catch(UriFormatException){return null;}
        if(rooted||String.IsNullOrWhiteSpace(path)||path[0]=='/'||path[0]=='\\'||path.IndexOf(':')>=0)return null;
        string moved=MovedPath(path,folder,documentFolder);
        if(moved==null)return null;
        moved=MarkdownCommands.SerializeLinkDestination(moved.Replace("%","%25").Replace("#","%23").Replace("?","%3F").Replace("|","%7C"),false);
        int end=suffix.Length==0?target.Raw.Length:SuffixStart(target.Raw,target.Html);
        if(target.Html)moved=WithEntities(moved,target.Raw.Substring(0,end),target.DoubleQuoted);
        if(suffix.Length==0)return moved;
        angle=target.Angle;
        return moved+target.Raw.Substring(end).TrimEnd();
    }
    static string WithEntities(string path,string written,bool doubleQuoted){
        var entities=new Dictionary<char,string>();
        for(int p=written.IndexOf('&');p>=0;p=written.IndexOf('&',p+1)){
            int end=MarkdownPlainText.FindEntityEnd(written,p,written.Length);
            string entity=end>p+1?written.Substring(p,end+1-p):null,decoded=entity==null?null:MarkdownPlainText.DecodeEntity(entity);
            if(decoded!=null&&decoded.Length==1)entities[decoded[0]]=entity;
        }
        if(!entities.ContainsKey('&'))entities.Add('&',"&amp;");
        if(!doubleQuoted&&!entities.ContainsKey('\''))entities.Add('\'',"&#39;");
        var result=new StringBuilder();
        foreach(char c in path){
            string entity;
            if(entities.TryGetValue(c,out entity))result.Append(entity);else result.Append(c);
        }
        return result.ToString();
    }
    static readonly char[] SuffixMarks={'#','?'};
    static int SuffixStart(string raw,bool html){
        for(int p=0;p<raw.Length;p++){
            if(raw[p]=='#'||raw[p]=='?')return p;
            if(!html||raw[p]!='&')continue;
            int end=MarkdownPlainText.FindEntityEnd(raw,p,raw.Length);
            string decoded=end>p+1?MarkdownPlainText.DecodeEntity(raw.Substring(p,end+1-p)):null;
            if(decoded==null)continue;
            if(decoded.IndexOfAny(SuffixMarks)>=0)return p;
            p=end;
        }
        return raw.Length;
    }
    static int RootLength(string folder){
        if(folder.Length>1&&folder[1]==':')return 2;
        int share=folder.StartsWith("\\\\",StringComparison.Ordinal)?folder.IndexOf('\\',2):-1;
        if(share<0)return 0;
        int end=folder.IndexOf('\\',share+1);
        return end<0?folder.Length:end;
    }
    static readonly char[] Separators={'\\','/'};
    static List<string> Segments(string folder,int root){
        return new List<string>(folder.Substring(root).Split(Separators,StringSplitOptions.RemoveEmptyEntries));
    }
    // Path.GetFullPath and Path.GetPathRoot look up names that contain '~' on the disk.
    static string MovedPath(string path,string folder,string documentFolder){
        int root=RootLength(folder);
        if(root==0)return null;
        var to=Segments(folder,root);
        foreach(string part in path.Split(Separators)){
            if(part==".."){if(to.Count!=0)to.RemoveAt(to.Count-1);}
            else if(part.Length!=0&&part!=".")to.Add(part);
        }
        string moved;int other=documentFolder==null?0:RootLength(documentFolder);
        if(other==root&&String.Compare(folder,0,documentFolder,0,root,StringComparison.OrdinalIgnoreCase)==0){
            var from=Segments(documentFolder,root);int common=0;
            while(common<from.Count&&common<to.Count&&String.Equals(from[common],to[common],StringComparison.OrdinalIgnoreCase))common++;
            to.RemoveRange(0,common);
            for(int i=common;i<from.Count;i++)to.Insert(0,"..");
            moved=to.Count==0?".":String.Join("/",to.ToArray());
        }else moved=folder.Substring(0,root).Replace('\\','/')+"/"+String.Join("/",to.ToArray());
        char last=path[path.Length-1];
        return (last=='/'||last=='\\')&&!moved.EndsWith("/",StringComparison.Ordinal)?moved+"/":moved;
    }
}

internal sealed class ChapterInsertion {
    internal CommandResult Command;
    internal int HeadingOffset,Slot,Lines;
    bool append;
    internal DocumentHistory.ChapterMoveDescriptor Remap(){return DocumentHistory.ChapterMoveDescriptor.Insert(Slot,Lines);}
    internal int MapOffset(int offset){var edit=Command.Edits[0];return offset>edit.Offset||offset==edit.Offset&&!append?offset+edit.Text.Length:offset;}
    static bool Blank(TextDocument document,DocumentLine line){return Blank(document,line.Offset,line.EndOffset);}
    internal static bool Blank(TextDocument document,int start,int end){
        while(start<end){
            int length=Math.Min(MarkdownLivePreview.ParseLimit,end-start);
            if(!MarkdownPlainText.BlankLine(document.GetText(start,length)))return false;
            start+=length;
        }
        return true;
    }
    internal static ChapterInsertion Plan(TextDocument document,MarkdownLivePreview.Session session,int slot,string text,string documentNewline){
        if(String.IsNullOrEmpty(text)||slot<1||slot>document.LineCount+1)return null;
        if(slot==document.LineCount+1&&document.GetLineByNumber(document.LineCount).Length==0)slot--;
        var line=slot<=document.LineCount?document.GetLineByNumber(slot):null;
        var previous=slot>1?document.GetLineByNumber(slot-1):null;
        string newline=NewlineConverter.ForLine(document,line??previous,documentNewline);
        string body=newline=="\n"?text:text.Replace("\n",newline);
        string lead=previous!=null&&!Blank(document,previous)?newline:String.Empty;
        if(line==null)lead+=newline;
        else body+=Blank(document,line)?newline:newline+newline;
        int start=line==null?document.TextLength:line.Offset;
        var placement=MarkdownLivePreview.Session.PlanBlockPlacement(document,session,start,0,body,newline,false,false,true,true);
        if(placement!=null&&placement.Edits.Count==0)return null;
        string insert=lead+body;
        if(RectangleSelectionHelper.JoinsNewline(document,start,0,insert))return null;
        string[] rows=(line==null?insert.Substring(newline.Length):insert.Substring(0,insert.Length-newline.Length)).Replace(newline,"\n").Split('\n');
        if(!MarkdownLivePreview.ChapterInsertKeepsStructure(document,session,new SourceEdit(start,0,insert),slot,rows))return null;
        var plan=new ChapterInsertion {Slot=slot,Lines=new TextDocument(insert).LineCount-1,append=line==null,HeadingOffset=start+lead.Length,Command=new CommandResult {SelectionStart=start+lead.Length}};
        plan.Command.Add(start,0,insert);
        return plan;
    }

    internal bool KeepsHeadingLinks(TextDocument document){
        var links=new HashSet<string>(StringComparer.Ordinal);
        var before=new Dictionary<string,int>(StringComparer.Ordinal);var after=new Dictionary<string,int>(StringComparer.Ordinal);
        var usedBefore=new HashSet<string>(StringComparer.Ordinal);var usedAfter=new HashSet<string>(StringComparer.Ordinal);
        var edit=Command.Edits[0];bool placed=false;
        Action place=delegate{
            placed=true;
            MarkdownLivePreview.WalkHeadings(new StringTextSource(edit.Text),CancellationToken.None,delegate(int offset,int level,string raw){
                string id=AnchorRule.NextId(usedAfter,MainWindow.AnchorLabel(raw));
                if(id!=null)after[id]=-1;
            });
        };
        MarkdownLivePreview.WalkHeadings(document.CreateSnapshot(),CancellationToken.None,delegate(int offset,int level,string raw){
            if(!placed&&MapOffset(offset)!=offset)place();
            string title=MainWindow.AnchorLabel(raw),id=AnchorRule.NextId(usedBefore,title);
            if(id!=null)before[id]=offset;
            id=AnchorRule.NextId(usedAfter,title);
            if(id!=null)after[id]=offset;
        },delegate(MarkdownLivePreview.StreamBlockLine row){
            if(row.Block.InHtmlTable&&row.Block.Before.HtmlTable==0&&row.Block.After.HtmlTable>0){
                var lines=new string[row.Block.After.HtmlTable+1];
                for(int i=0;i<lines.Length;i++)lines[i]=document.GetText(document.GetLineByNumber(row.LineNumber+i));
                MarkdownLivePreview.CollectTableHeadingLinks(lines,links);
            }
            MarkdownLivePreview.CollectHeadingLinks(row.Length>MarkdownLivePreview.ParseLimit?document.GetText(row.Offset,row.Length):row.Text??String.Empty,row.Block,links);
        });
        foreach(string link in links){
            int from,to;
            if(before.TryGetValue(link,out from)&&(!after.TryGetValue(link,out to)||to!=from))return false;
        }
        return true;
    }
}

internal static partial class MarkdownLivePreview {
    internal sealed class ChapterSlotScan {
        readonly BitArray blocked,solid;
        int lastText;
        string previousText;
        LineBlockInfo previousBlock;
        ListState previousList;
        bool previousUnderline,noteOpen;
        internal ChapterSlotScan(int lineCount){blocked=new BitArray(lineCount+2);solid=new BitArray(lineCount+2);}
        internal bool Blocked(int line){return line<1||line>=blocked.Length||blocked[line];}
        internal bool Solid(int line){return line>=1&&line<solid.Length&&solid[line];}
        internal void Visit(StreamBlockLine row){
            var block=row.Block;int number=row.LineNumber;
            string text=row.Length<=ParseLimit?row.Text:null;
            bool blank=row.Length==0||text!=null&&BlankLine(text);
            bool underline=!blank&&text!=null&&block.Before.Setext&&ReadSetextUnderlineLevel(text)>0;
            bool continuation=text!=null&&ReferenceTable.FootnoteContinuationStart(text)>=0;
            if(block.IsVerbatim||block.InTable||block.InFrontMatter||block.Before.HtmlDepth>0||block.After.HtmlDepth>0)solid[number]=true;
            if(underline||block.InTable&&!block.After.TableHeader||block.Before.Quote>0&&block.After.Quote>0||noteOpen&&continuation)blocked[number]=true;
            noteOpen=noteOpen&&continuation||NoteDefinitionRow(block,text);
            if(blank)return;
            bool adjacent=lastText!=0&&number==lastText+1;
            if(adjacent&&!underline&&!previousUnderline&&ParagraphRow(previousBlock,previousText)&&ParagraphRow(block,text))blocked[number]=true;
            if(previousList!=null&&block.After.List!=null&&(adjacent||SameListRun(previousList,block.After.List)))
                for(int i=lastText+1;i<=number;i++)blocked[i]=true;
            lastText=number;previousText=text;previousBlock=block;previousList=block.After.List;previousUnderline=underline;
        }
        static bool NoteDefinitionRow(LineBlockInfo block,string text){
            if(text==null||text.IndexOf("[^",StringComparison.Ordinal)<0||!ReferenceTable.CanDefine(block))return false;
            bool note;int idStart,idEnd,colon,bodyStart,end;
            return MarkdownPlainText.DefinitionAt(text,MarkdownPlainText.DefinitionStart(text),out note,out idStart,out idEnd,out colon,out bodyStart,out end)&&note;
        }
        static bool ParagraphRow(LineBlockInfo block,string text){
            if(block.IsVerbatim||block.InTable||block.IsThematicBreak||block.IsToc)return false;
            if(text==null)return true;
            HeadingRange heading;ListPrefix list;int start;InlineHtml.Tag details,summary;
            return !TryHeadingLine(text,out heading)&&QuoteMarkers(text).Depth==0&&!ReadList(text,out list)&&
                InlineHtml.BlockTagLine(text,out start)==null&&!InlineHtml.DetailsSummaryLine(text,out details,out summary);
        }
        static bool SameListRun(ListState a,ListState b){
            while(a.Parent!=null)a=a.Parent;
            while(b.Parent!=null)b=b.Parent;
            return a==b||SameListKind(a.Ordered,a.Task,a.Delimiter,b.Ordered,b.Task,b.Delimiter);
        }
    }

    internal enum ChapterMarkKind { Note, NoteDefinition, Explicit, Collapsed, Shortcut, LinkDefinition }
    internal struct ChapterMark {
        internal ChapterMarkKind Kind;
        internal int Line,LabelStart,LabelEnd,At,Open,Close;
        internal string Id;
        internal bool IsNote{get{return Kind==ChapterMarkKind.Note||Kind==ChapterMarkKind.NoteDefinition;}}
        internal bool IsDefinition{get{return Kind==ChapterMarkKind.NoteDefinition||Kind==ChapterMarkKind.LinkDefinition;}}
        internal string Key{get{return IsNote?"^"+Id:Id;}}
    }
    internal struct ChapterDestination {
        internal int Line,Start,Length;
        internal string Raw,Address;
        internal bool Angle,Html,DoubleQuoted;
    }
    internal struct ChapterTagText {
        internal string Text;
        internal int Row;
        internal int[] Starts;
        internal bool Table;
    }
    internal sealed class ChapterScan {
        internal readonly List<ChapterMark> Marks=new List<ChapterMark>();
        internal readonly List<ChapterDestination> Destinations=new List<ChapterDestination>(),Tags=new List<ChapterDestination>();
        internal readonly List<int> Opaque=new List<int>();
        internal bool Open;
        internal void AddMark(ChapterMarkKind kind,int index,string line,int start,int end,int at,bool table,int open=0,int close=0){
            while(start<end&&Char.IsWhiteSpace(line[start]))start++;
            while(end>start&&Char.IsWhiteSpace(line[end-1]))end--;
            bool note=kind==ChapterMarkKind.Note||kind==ChapterMarkKind.NoteDefinition;
            Marks.Add(new ChapterMark {Kind=kind,Line=index,LabelStart=start,LabelEnd=end,At=at<0?end:at,Open=open,Close=close,Id=ChapterLabel(line.Substring(start,end-start),table,note)});
        }
        internal void AddReference(int index,string line,InlineToken token,bool table){
            int from=token.BodyEnd+2,to=token.End-1,open=token.BodyStart-1;
            if(token.End<=token.BodyEnd+1)AddMark(ChapterMarkKind.Shortcut,index,line,token.BodyStart,token.BodyEnd,token.End,table,open,token.BodyEnd);
            else if(String.IsNullOrWhiteSpace(line.Substring(from,to-from)))AddMark(ChapterMarkKind.Collapsed,index,line,token.BodyStart,token.BodyEnd,from,table,open,token.BodyEnd);
            else AddMark(ChapterMarkKind.Explicit,index,line,from,to,-1,table,open,token.BodyEnd);
        }
        internal void AddDestination(int index,string line,InlineToken token,bool table){
            int start,length;bool angle;
            ImageDestinationRange(line,token.TargetStart,token.TargetEnd,out start,out length,out angle);
            int quote=angle?1:0;
            if(length<=2*quote)return;
            string raw=line.Substring(start+quote,length-2*quote);
            Destinations.Add(new ChapterDestination {Line=index,Start=start,Length=length,Raw=raw,Address=table?UnescapeTablePipes(raw):raw,Angle=angle});
        }
        internal void AddHref(int index,string line,InlineHtml.Tag tag,bool table){
            int start,length;string address=InlineHtml.Attribute(line,tag,"href");
            if(address.Length==0||!AttributeRange(line,tag,"href",out start,out length)||MarkdownPlainText.DecodeEntities(line.Substring(start,length))!=address)return;
            Destinations.Add(new ChapterDestination {Line=index,Start=start,Length=length,Raw=line.Substring(start,length),
                Address=table?UnescapeTablePipes(address):address,Html=true,DoubleQuoted=line[start-1]=='"'});
        }
        internal List<string> Uses(string[] lines,int first,int last){
            var keys=new List<string>();
            int at=0,high=Marks.Count;
            while(at<high){int middle=(at+high)/2;if(Marks[middle].Line<first)at=middle+1;else high=middle;}
            for(;at<Marks.Count&&Marks[at].Line<=last;at++)if(!Marks[at].IsDefinition)keys.Add(Marks[at].Key);
            at=Opaque.BinarySearch(first);
            for(at=at<0?~at:at;at<Opaque.Count&&Opaque[at]<=last;at++)keys.AddRange(ChapterNames.Mentions(lines[Opaque[at]],false));
            return keys;
        }
        int picture=-1;
        bool exact;
        internal void StepPicture(string line,ArrayBlockLine row){
            int start,before=row.Before.HtmlDepth,after=row.After.HtmlDepth;
            var tag=row.Block.Kind==LineBlockKind.NonInline&&!row.Block.InHtmlTable?InlineHtml.BlockTagLine(line,out start):null;
            if(tag!=null&&tag.Name=="picture"){
                if(!tag.Closing&&(after>before||after>0&&row.After.HtmlOriginLine()==row.LineNumber)){picture=Tags.Count;exact=true;}
                else if(tag.Closing&&after<before){
                    if(picture>=0&&!exact)DropTags(picture);
                    picture=-1;
                }
            }
            if(after==0)picture=-1;
        }
        void DropTags(int from){Tags.RemoveRange(from,Tags.Count-from);}
        internal void AddPicture(ChapterTagText at,InlineHtml.Tag tag,HashSet<int> sources){
            int count=Tags.Count;bool whole=true;
            foreach(var part in InlineHtml.Parse(at.Text.Substring(tag.End,tag.CloseStart-tag.End),null,true).Values){
                if(part.Name!="img"&&part.Name!="source")continue;
                part.Start+=tag.End;part.End+=tag.End;
                if(part.Name=="source")sources.Add(part.Start);
                whole&=AddTag(at,part,"src","srcset");
            }
            if(!whole)DropTags(count);
        }
        internal void AddTableTags(ChapterTagText at,List<InlineHtml.Tag> used){
            int from=-1;bool whole=true;
            foreach(var tag in used){
                if(tag.Name=="a")AddTag(at,tag,"href");
                else if(tag.Name!="picture")whole&=AddTag(at,tag,"src","srcset");
                else if(!tag.Closing){from=Tags.Count;whole=true;}
                else{
                    if(from>=0&&!whole)DropTags(from);
                    from=-1;
                }
            }
        }
        internal bool AddTag(ChapterTagText at,InlineHtml.Tag tag,params string[] names){
            int count=Tags.Count;
            foreach(string name in names)if(!AddAttribute(at,tag,name)){
                DropTags(count);
                if(tag.Name!="a")exact=false;
                return false;
            }
            return true;
        }
        bool AddAttribute(ChapterTagText at,InlineHtml.Tag tag,string name){
            int start,length;string text=at.Text,value=InlineHtml.Attribute(text,tag,name);
            if(value.Length==0)return true;
            if(!AttributeRange(text,tag,name,out start,out length)||MarkdownPlainText.DecodeEntities(text.Substring(start,length))!=value)return false;
            bool quoted=text[start-1]=='"';
            if(name=="srcset")return AddSet(at,start,start+length,quoted);
            if(text.IndexOf('\n',start,length)>=0)return false;
            AddAddress(at,start,length,quoted);
            return true;
        }
        bool AddSet(ChapterTagText at,int p,int end,bool quoted){
            string text=at.Text;
            for(;;){
                while(p<end&&(Char.IsWhiteSpace(text[p])||text[p]==','))p++;
                if(p>=end)return true;
                int from=p;while(p<end&&!Char.IsWhiteSpace(text[p]))p++;
                int to=p;while(text[to-1]==',')to--;
                string address=MarkdownPlainText.DecodeEntities(text.Substring(from,to-from));
                if(address.EndsWith(",",StringComparison.Ordinal))return false;
                foreach(char c in address)if(Char.IsWhiteSpace(c))return false;
                AddAddress(at,from,to-from,quoted);
                if(to==p)while(p<end&&text[p]!=',')p++;
            }
        }
        void AddAddress(ChapterTagText at,int start,int length,bool quoted){
            int row=0;
            if(at.Starts!=null){row=Array.BinarySearch(at.Starts,start);if(row<0)row=~row-1;}
            string raw=at.Text.Substring(start,length),address=MarkdownPlainText.DecodeEntities(raw);
            Tags.Add(new ChapterDestination {Line=at.Row+row,Start=at.Starts==null?start:start-at.Starts[row],Length=length,Raw=raw,
                Address=at.Table?UnescapeTablePipes(address):address,Html=true,DoubleQuoted=quoted});
        }
    }
    static bool AttributeRange(string text,InlineHtml.Tag tag,string name,out int start,out int length){
        int p=tag.Start+1+tag.Name.Length,limit=tag.End-1;bool found=false;start=length=0;
        while(p<limit){
            while(p<limit&&Char.IsWhiteSpace(text[p]))p++;
            int first=p;
            while(p<limit&&(Char.IsLetterOrDigit(text[p])||text[p]=='-'||text[p]=='_'||text[p]==':'))p++;
            if(p==first){p++;continue;}
            bool wanted=String.Equals(text.Substring(first,p-first),name,StringComparison.OrdinalIgnoreCase);
            while(p<limit&&Char.IsWhiteSpace(text[p]))p++;
            if(p>=limit||text[p]!='=')continue;
            p++;while(p<limit&&Char.IsWhiteSpace(text[p]))p++;
            if(p>=limit)break;
            char quote=text[p]=='\''||text[p]=='"'?text[p++]:'\0';
            int from=p;while(p<limit&&(quote!='\0'?text[p]!=quote:!Char.IsWhiteSpace(text[p])))p++;
            if(wanted){
                if(found||quote=='\0'&&p==limit&&text[p-1]=='/')return false;
                found=true;start=from;length=p-from;
            }
            if(quote!='\0'&&p<limit)p++;
        }
        return found;
    }
    internal static string ChapterLabel(string label,bool table,bool note=false){
        if(table)label=UnescapeTablePipes(label);
        return note?label.Trim():ReferenceTable.LinkId(label);
    }
    internal static bool ChapterMayMention(LineBlockInfo block){return block.Kind!=LineBlockKind.Code&&!block.InMath&&block.OneLineMath==null;}
    static int ChapterInlineStart(LineBlockInfo block,string line){
        ListPrefix list;
        return !block.InTable&&ReadList(line,ListScanStart(line),out list)&&list.Task?list.Body:0;
    }
    internal static void CollectTableHeadingLinks(string[] lines,HashSet<string> links){
        string source=HtmlTableModel.JoinSource(lines,0,lines.Length-1);
        if(source==null||source.IndexOf('#')<0)return;
        var used=new List<InlineHtml.Tag>();
        if(HtmlTableModel.Parse(source,true,used)==null)return;
        foreach(var tag in used)if(tag.Name=="a")AddHeadingLink(InlineHtml.Attribute(source,tag,"href"),false,links);
    }
    internal static void CollectHeadingLinks(string line,LineBlockInfo block,HashSet<string> links){
        if(line.IndexOf('#')<0||!ChapterMayMention(block))return;
        if(ReferenceTable.CanDefine(block)){
            bool note;int idStart,idEnd,colon,bodyStart,end;MarkdownPlainText.TargetRange target;
            if(MarkdownPlainText.DefinitionAt(line,MarkdownPlainText.DefinitionStart(line),out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target)&&!note){
                AddHeadingLink(line.Substring(target.DestinationStart,target.DestinationEnd-target.DestinationStart),false,links);
                return;
            }
        }
        foreach(InlineToken token in InlineTokens(line,0,block.InTable,null,Int32.MaxValue)){
            if(token.Kind==InlineTokenKind.Link)AddHeadingLink(ImageSource(line.Substring(token.TargetStart,token.TargetEnd-token.TargetStart)),block.InTable,links);
            else if(token.Tag!=null&&token.Tag.Name=="a"&&(token.Kind==InlineTokenKind.Html||block.Kind!=LineBlockKind.None))
                AddHeadingLink(InlineHtml.Attribute(line,token.Tag,"href"),block.InTable,links);
        }
    }
    static void AddHeadingLink(string address,bool table,HashSet<string> links){
        if(table)address=UnescapeTablePipes(address);
        if(!String.IsNullOrEmpty(address)&&address[0]=='#')links.Add(AnchorRule.Target(address));
    }
    static bool ChapterInlineRow(LineBlockInfo block,string line){
        if(block.Kind==LineBlockKind.None)return true;
        if(line.Length<=ParseLimit||block.Kind!=LineBlockKind.NonInline||block.InMath||block.InHtmlTable)return false;
        string math;int start;InlineHtml.Tag tag;
        return !TryOneLineMath(block.Before,line.Length,line,out math)&&InlineHtml.BlockTagLine(line,out start)==null&&!TrySingleLineCodeBlock(line,out tag);
    }
    static void ScanChapterRow(ChapterScan scan,int index,string line,LineBlockInfo block,ReferenceTable references,bool tags){
        bool labels=line.IndexOf('[')>=0,marked=tags&&HasChapterTag(line);
        if(!labels&&!marked&&(line.IndexOf('<')<0||line.IndexOf("href",StringComparison.OrdinalIgnoreCase)<0)||block.IsToc)return;
        if(!ChapterInlineRow(block,line)){
            if(labels&&ChapterMayMention(block))scan.Opaque.Add(index);
            return;
        }
        int inline=ChapterInlineStart(block,line);
        if(ReferenceTable.CanDefine(block)){
            bool note;int idStart,idEnd,colon,bodyStart,end;MarkdownPlainText.TargetRange target;
            if(MarkdownPlainText.DefinitionAt(line,MarkdownPlainText.DefinitionStart(line),out note,out idStart,out idEnd,out colon,out bodyStart,out end,out target)){
                scan.AddMark(note?ChapterMarkKind.NoteDefinition:ChapterMarkKind.LinkDefinition,index,line,idStart,idEnd,-1,false);
                if(!note){
                    int angle=target.Angle?1:0,length=target.DestinationEnd-target.DestinationStart;
                    string raw=line.Substring(target.DestinationStart,length);
                    if(length>0)scan.Destinations.Add(new ChapterDestination {Line=index,Start=target.DestinationStart-angle,Length=length+2*angle,
                        Raw=raw,Address=raw,Angle=target.Angle});
                    return;
                }
                inline=bodyStart;
            }
        }
        var tokens=InlineTokens(line,inline,block.InTable,references,Int32.MaxValue);
        foreach(InlineToken token in tokens){
            if(token.Kind==InlineTokenKind.Footnote)scan.AddMark(ChapterMarkKind.Note,index,line,token.BodyStart,token.BodyEnd,-1,block.InTable,token.Start,token.BodyEnd);
            else if(token.Kind==InlineTokenKind.Reference||token.Kind==InlineTokenKind.Image&&token.TargetStart<0)scan.AddReference(index,line,token,block.InTable);
            else if(token.Kind==InlineTokenKind.Link||token.Kind==InlineTokenKind.Image)scan.AddDestination(index,line,token,block.InTable);
            else if(token.Kind==InlineTokenKind.Html&&token.Tag!=null&&token.Tag.Name=="a")scan.AddHref(index,line,token.Tag,block.InTable);
        }
        if(marked)ScanRowTags(scan,index,line,tokens,block.InTable,false);
    }
    static void ScanRowTags(ChapterScan scan,int index,string line,List<InlineToken> tokens,bool table,bool links){
        var at=new ChapterTagText {Text=line,Row=index,Table=table};
        var inside=line.IndexOf("<source",StringComparison.OrdinalIgnoreCase)>=0?new HashSet<int>():null;
        foreach(InlineToken token in tokens){
            if(token.Kind!=InlineTokenKind.Html||token.Tag==null)continue;
            if(token.Tag.Name=="img")scan.AddTag(at,token.Tag,"src","srcset");
            else if(token.Tag.Name=="picture")scan.AddPicture(at,token.Tag,inside);
            else if(links&&token.Tag.Name=="a")scan.AddTag(at,token.Tag,"href");
        }
        if(table||inside==null)return;
        foreach(var tag in InlineHtml.Parse(line,null,true).Values)
            if(tag.Name=="source"&&!inside.Contains(tag.Start))scan.AddTag(at,tag,"src","srcset");
    }
    static void ScanHtmlTable(ChapterScan scan,string[] lines,int first,int last,ReferenceTable references){
        string source=HtmlTableModel.JoinSource(lines,first,last);
        var used=new List<InlineHtml.Tag>();
        if(source!=null&&HtmlTableModel.Parse(source,true,used)!=null){
            var starts=new int[last-first+1];
            for(int i=1;i<starts.Length;i++)starts[i]=starts[i-1]+lines[first+i-1].Length+1;
            scan.AddTableTags(new ChapterTagText {Text=source,Row=first,Starts=starts},used);
            return;
        }
        for(int i=first;i<=last;i++)
            if(lines[i].IndexOf('<')>=0)ScanRowTags(scan,i,lines[i],InlineTokens(lines[i],0,false,references,Int32.MaxValue),false,true);
    }
    static bool HasChapterTag(string line){
        return line.IndexOf('<')>=0&&(line.IndexOf("<img",StringComparison.OrdinalIgnoreCase)>=0||line.IndexOf("<source",StringComparison.OrdinalIgnoreCase)>=0);
    }
    internal static ChapterScan ScanChapter(string[] lines,ReferenceTable references){
        var scan=new ChapterScan();bool tags=false;
        foreach(string text in lines)if(HasChapterTag(text)||text.IndexOf("<table",StringComparison.OrdinalIgnoreCase)>=0){tags=true;break;}
        WalkBlocks(lines,0,delegate(ArrayBlockLine row){
            scan.Open=IsVerbatimOpen(row.After)||row.After.HtmlDepth>0;
            string line=lines[row.Index];
            ScanChapterRow(scan,row.Index,line,row.Block,references,tags);
            if(!tags)return true;
            scan.StepPicture(line,row);
            if(row.Block.InHtmlTable&&row.Before.HtmlTable==0)ScanHtmlTable(scan,lines,row.Index,row.Index+row.After.HtmlTable,references);
            return true;
        });
        return scan;
    }

    struct ChapterInsertSource : IBlockLineSource {
        readonly TextDocument document;
        readonly string[] rows;
        readonly int slot,number;
        internal ChapterInsertSource(TextDocument document,int slot,string[] rows,int number){this.document=document;this.slot=slot;this.rows=rows;this.number=number;}
        bool Inserted(int ahead){int n=number+ahead;return n>=slot&&n<slot+rows.Length;}
        LinesBlockSource Row(int ahead){return new LinesBlockSource(rows,number+ahead-slot);}
        DocumentLineSource Line(int ahead){return new DocumentLineSource(document,DocumentLineAt(ahead));}
        public bool HasLine(int ahead){int n=number+ahead;return n>=1&&n<=document.LineCount+rows.Length;}
        public int LineNumber(int ahead){return HasLine(ahead)?number+ahead:0;}
        public DocumentLine DocumentLineAt(int ahead){
            int n=number+ahead;
            return !HasLine(ahead)||Inserted(ahead)?null:document.GetLineByNumber(n<slot?n:n-rows.Length);
        }
        public int LineLength(int ahead){return Inserted(ahead)?Row(ahead).LineLength(0):Line(ahead).LineLength(0);}
        public int CharScanLimit(int ahead){return LineLength(ahead);}
        public char CharAt(int ahead,int column){return Inserted(ahead)?Row(ahead).CharAt(0,column):Line(ahead).CharAt(0,column);}
        public string ShortText(int ahead){return Inserted(ahead)?Row(ahead).ShortText(0):Line(ahead).ShortText(0);}
        public string Text(int ahead,int maxChars){return Inserted(ahead)?Row(ahead).Text(0,maxChars):Line(ahead).Text(0,maxChars);}
        public TextDocument DocumentAt(){return document;}
    }
    internal static bool ChapterInsertKeepsStructure(TextDocument document,Session session,SourceEdit edit,int slot,string[] rows){
        if(session!=null&&session.Document==document)return ChapterInsertKeepsStructure(document,session.BlocksCache,edit,slot,rows);
        using(var cache=new BlockCache(document))return ChapterInsertKeepsStructure(document,cache,edit,slot,rows);
    }
    static bool ChapterInsertKeepsStructure(TextDocument document,BlockCache cache,SourceEdit edit,int slot,string[] rows){
        if(cache==null||PlacementStructureGate(document,cache,new[]{edit}))return false;
        int front=cache.FrontMatter.EndLine;
        if(slot<=front)return false;
        BlockState state=slot==1?new BlockState():ChapterOriginalBlock(document,document.GetLineByNumber(slot-1),cache,front).After,alone=new BlockState();
        for(int i=0;i<rows.Length;i++){
            var copied=GateBlock(new LinesBlockSource(rows,i),0,alone);
            var placed=GateBlock(new ChapterInsertSource(document,slot,rows,slot+i),front,state);
            if(!SameChapterRow(copied,placed,BlankLine(rows[i])))return false;
            alone=copied.After;state=placed.After;
        }
        for(var line=slot<=document.LineCount?document.GetLineByNumber(slot):null;line!=null;line=line.NextLine){
            var original=ChapterOriginalBlock(document,line,cache,front);
            var placed=GateBlock(new ChapterInsertSource(document,slot,rows,line.LineNumber+rows.Length),front,state);
            if(!SameChapterRow(original,placed,line.Length==0||BlankLine(ShortText(document,line))))return false;
            if(SameGuardState(original.After,placed.After))return true;
            state=placed.After;
        }
        return true;
    }
    static bool SameChapterRow(LineBlockInfo expected,LineBlockInfo placed,bool blank){
        return SamePlannedRow(expected,placed)&&expected.After.Quote==placed.After.Quote&&expected.After.ItemQuote==placed.After.ItemQuote&&
            expected.After.HtmlDepth==placed.After.HtmlDepth&&(blank||SameGuardList(expected.After.List,placed.After.List));
    }
}

public partial class MainWindow {
    sealed class ChapterDrop {
        internal MainWindow Target;
        internal Point Screen;
        internal HeadingStructure Headings;
        internal int Slot;
    }
    sealed class ChapterMenuTarget {internal TextDocument Document;internal ITextSourceVersion Version;internal int Offset;}
    ChapterDrop chapterDrop;
    Dictionary<TextDocument,HeadingStructure> chapterTargets;
    MainWindow chapterShown;
    TabTransfer.DragFeedback chapterGhost;
    OutlineDropLine chapterBodyLine;
    AdornerLayer chapterBodyLayer;
    ContextMenu outlineMenu;
    MenuItem outlineMenuNew,outlineMenuCopy;
    ChapterMenuTarget outlineMenuTarget;
    int outlineMenuOpens;

    bool OutlineCopyAllowed(){
        return !PlainText&&!documentOperationBusy&&!IsDocumentDialogOpen&&!outlineFilesTab&&source!=null&&source.Document!=null;
    }
    bool OutlineCopyReady(){return OutlineCopyAllowed()&&OutlineStructureCurrent();}
    bool CanReceiveChapter {get{
        return CanTransferTabs()&&IsVisible&&IsEnabled&&!readingImmersion&&WindowState!=WindowState.Minimized&&
            editing&&!PlainText&&source!=null&&source.Document!=null&&!source.IsReadOnly&&source.IsVisible;
    }}
    static HeadingStructure CaptureChapters(TextDocument document){return OutlineReorder.Capture(document);}
    static bool PointInside(FrameworkElement element,Point p){return p.X>=0&&p.X<element.ActualWidth&&p.Y>=0&&p.Y<element.ActualHeight;}

    void TrackOutlineDrag(Point p){
        Point screen=outline.PointToScreen(p);bool foreign;
        var over=TabTransfer.AppWindowAt(this,screen,chapterGhost,out foreign);
        TrackOutlineDrag(p,screen,over,foreign);
    }
    void TrackOutlineDrag(Point p,Point screen,Window over,bool foreign){
        chapterDrop=null;
        if(over==this||over==null&&!foreign&&PointInside(outline,p)){
            HideChapterDrop();
            if(outlinePressCanDrag)UpdateOutlineDrop(p);
            else outline.Cursor=Cursors.No;
            return;
        }
        outlineDropIndex=-1;
        if(outlineDragScrollTimer!=null)outlineDragScrollTimer.Stop();
        if(outlineDropLine!=null)outlineDropLine.Visibility=Visibility.Hidden;
        if(OutlineCopyReady()&&ReferenceEquals(dragHeadings.Version,source.Document.Version)&&
            OutlineReorder.CanCopy(source.Document,dragHeadings.Entries,outlineDragSourceIndex))
            chapterDrop=over==null?(CanRunTabAction()?new ChapterDrop {Screen=screen}:null):ChapterDropOn(over as MainWindow,screen);
        if(chapterShown!=null&&(chapterDrop==null||chapterDrop.Target!=chapterShown)){chapterShown.RemoveChapterLines();chapterShown=null;}
        if(chapterDrop==null){
            if(chapterGhost!=null)chapterGhost.Hide();
            outline.Cursor=Cursors.No;return;
        }
        chapterShown=chapterDrop.Target;
        if(chapterGhost==null)chapterGhost=new TabTransfer.DragFeedback();
        chapterGhost.ShowLabel(this,outline,OutlineLabel(dragHeadings.Entries[outlineDragSourceIndex].RawTitle),p);
        outline.Cursor=Cursors.Arrow;
    }
    ChapterDrop ChapterDropOn(MainWindow target,Point screen){
        if(target==null||!target.CanReceiveChapter)return null;
        var document=target.source.Document;
        HeadingStructure headings;
        if(chapterTargets==null)chapterTargets=new Dictionary<TextDocument,HeadingStructure>();
        if(!chapterTargets.TryGetValue(document,out headings)||!ReferenceEquals(headings.Version,document.Version))
            chapterTargets[document]=headings=CaptureChapters(document);
        int slot;
        return target.ShowChapterSlot(screen,headings.Entries,out slot)?new ChapterDrop {Target=target,Screen=screen,Headings=headings,Slot=slot}:null;
    }
    void HideChapterDrop(){
        if(chapterShown!=null){chapterShown.RemoveChapterLines();chapterShown=null;}
        if(chapterGhost!=null)chapterGhost.Hide();
    }
    void ClearChapterDrop(){HideChapterDrop();chapterDrop=null;chapterTargets=null;chapterGhost=null;}

    bool ShowChapterSlot(Point screen,List<HeadingEntry> headings,out int slot){
        double edge;slot=0;
        if(outline.IsVisible&&outline.IsEnabled&&!outlineFilesTab){
            Point row=outline.PointFromScreen(screen);
            if(PointInside(outline,row)){
                if(!OutlineChapterSlot(row,headings,out slot,out edge))return false;
                RemoveChapterBodyLine();ShowOutlineDropLine(edge,ScrollViewerIn(outline));
                return true;
            }
        }
        if(!PointInside(source,source.PointFromScreen(screen)))return false;
        var view=source.TextArea.TextView;
        if(!BodyChapterSlot(view,view.PointFromScreen(screen).Y,headings,out slot,out edge))return false;
        RemoveOutlineDropLine();ShowChapterBodyLine(view,edge);
        return true;
    }
    bool OutlineChapterSlot(Point p,List<HeadingEntry> headings,out int slot,out double edge){
        slot=0;edge=0;
        if(!OutlineStructureCurrent())return false;
        TreeViewItem row;bool bottom,firstChild;
        if(OutlineSlotAt(p,out row,out bottom,out firstChild,out edge)){
            int index=OutlineReorder.FindHeadingIndexByOffset(headings,OutlineRowCurrentOffset(firstChild?row.Items[0]:row));
            if(index<0)return false;
            slot=bottom&&!firstChild?headings[index].SectionEndLine+1:headings[index].LineNumber;
        }else{
            if(outline.HasItems)return false;
            slot=source.Document.LineCount+1;
        }
        return OutlineReorder.SlotOpen(source.Document,headings,slot);
    }
    bool ChapterLineHidden(int number){
        return LivePreviewAttached&&number<=source.Document.LineCount&&livePreview.IsUserCollapsedLine(source.Document.GetLineByNumber(number));
    }
    bool BodyChapterSlot(TextView view,double y,List<HeadingEntry> headings,out int slot,out double edge){
        slot=0;edge=0;
        var document=source.Document;
        if(!view.VisualLinesValid||view.Document!=document)return false;
        double top=Math.Max(0,y)+view.VerticalOffset;
        VisualLine at=view.GetVisualLineFromVisualTop(top);
        bool after=at==null||top>=at.VisualTop+at.Height/2;
        int wanted=at==null?document.LineCount+1:after?at.LastDocumentLine.LineNumber+1:at.FirstDocumentLine.LineNumber;
        while(ChapterLineHidden(wanted))wanted++;
        if(!OutlineReorder.SlotOpen(document,headings,wanted)){
            if(at==null||OutlineReorder.InsideObject(document,headings,at.FirstDocumentLine.LineNumber)||
                OutlineReorder.InsideObject(document,headings,at.LastDocumentLine.LineNumber))return false;
            wanted=OutlineReorder.NearestSlot(document,headings,wanted,after,ChapterLineHidden);
            if(wanted==0)return false;
        }
        slot=wanted;
        edge=(slot>document.LineCount?view.DocumentHeight:view.GetVisualTopByDocumentLine(slot))-view.VerticalOffset;
        return true;
    }
    void ShowChapterBodyLine(TextView view,double edge){
        if(chapterBodyLine!=null&&chapterBodyLine.AdornedElement!=view)RemoveChapterBodyLine();
        if(chapterBodyLine==null){
            chapterBodyLayer=AdornerLayer.GetAdornerLayer(view);
            if(chapterBodyLayer==null)return;
            chapterBodyLine=new OutlineDropLine(view);chapterBodyLayer.Add(chapterBodyLine);
        }
        chapterBodyLine.Edge=new Rect(0,Math.Max(0,Math.Min(Math.Round(edge)-1,view.ActualHeight-2)),view.ActualWidth,2);
        chapterBodyLine.InvalidateVisual();
    }
    void RemoveChapterBodyLine(){
        if(chapterBodyLine!=null){chapterBodyLayer.Remove(chapterBodyLine);chapterBodyLine=null;chapterBodyLayer=null;}
    }
    void RemoveChapterLines(){RemoveOutlineDropLine();RemoveChapterBodyLine();}

    void CommitChapterDrop(HeadingStructure model,int from,ChapterDrop drop){
        CopyChapter(source.Document,model.Version,model.Entries[from].Offset,model,delegate(HeadingEntry entry,ChapterPayload payload){
            if(drop.Target==null)CopyChapterToNewWindow(payload,drop.Screen);
            else drop.Target.InsertChapter(payload,drop.Headings,drop.Slot);
        });
    }
    void CopyChapter(TextDocument document,ITextSourceVersion version,int offset,HeadingStructure model,Action<HeadingEntry,ChapterPayload> use){
        RunAfterEditorComposition("chapter copy",delegate{
            if(!OutlineCopyAllowed()||!ReferenceEquals(document,source.Document))return;
            try{
                if(model==null||!ReferenceEquals(model.Version,document.Version))model=CaptureChapters(document);
                int index=OutlineReorder.FindHeadingIndexByOffset(model.Entries,version.MoveOffsetTo(document.Version,offset));
                if(!OutlineReorder.CanCopy(document,model.Entries,index)){ShowStatusNotice(T("이 챕터는 구조에 걸려 복사할 수 없습니다"));RefreshOutline();return;}
                use(model.Entries[index],ChapterPayload.Capture(document,model.Entries[index],MarkdownLivePreview.DocumentBaseFolder(DocumentAssetBasePath())));
            }catch(Exception error){ReportCommandFailure(error);ShowStatusNotice(T("이 챕터는 구조에 걸려 복사할 수 없습니다"));}
        });
    }
    void InsertChapter(ChapterPayload payload,HeadingStructure headings,int slot){
        if(placementClosed||fileOpenClosed)return;
        RunAfterEditorComposition("chapter drop",delegate{
            ChapterRefusal refusal=PlaceChapter(payload,headings,slot);
            if(refusal!=ChapterRefusal.None)ShowStatusNotice(ChapterRefusalText(refusal));
        });
    }
    ChapterRefusal PlaceChapter(ChapterPayload payload,HeadingStructure headings,int slot){
        if(!CanReceiveChapter||!ReferenceEquals(headings.Version,source.Document.Version))return ChapterRefusal.Target;
        var owner=source;var document=owner.Document;
        if(!OutlineReorder.SlotOpen(document,headings.Entries,slot))return ChapterRefusal.Place;
        ChapterRefusal refusal;
        string text=payload.ForDocument(payload.NamesIn(document),DocumentAssetBasePath(),false,out refusal);
        if(text==null)return refusal;
        int at=slot>document.LineCount?document.TextLength:document.GetLineByNumber(slot).Offset;
        if(LivePreviewAttached&&!livePreview.ResolveEditThrough(at,MarkdownLivePreview.CommandBlockScanLimit))return ChapterRefusal.Target;
        var plan=ChapterInsertion.Plan(document,LivePreviewAttached?livePreview:null,slot,text,documentNewline);
        if(plan==null)return ChapterRefusal.Place;
        if(!plan.KeepsHeadingLinks(document))return ChapterRefusal.Links;
        int origin=CaptureNavOriginOffset();bool previous=navigatingHistory;
        navigatingHistory=true;
        try{
            int selectionStart=owner.SelectionStart,selectionLength=owner.SelectionLength;
            var added=plan.Remap();
            if(!ApplyLineRemap(document,added,delegate{return ApplyCommandResultCore(plan.Command,selectionStart,selectionLength,chapterMove:added);},plan.MapOffset,plan.HeadingOffset))return ChapterRefusal.Place;
        }finally{navigatingHistory=previous;SyncNavigationCaret();}
        RecordNavigationJump(plan.MapOffset(origin),plan.HeadingOffset);RefreshOutline();
        ForegroundAfterDrop();
        return ChapterRefusal.None;
    }
    string ChapterRefusalText(ChapterRefusal refusal){
        return T(refusal==ChapterRefusal.Target?"지금은 이 문서에 챕터를 넣을 수 없습니다":
            refusal==ChapterRefusal.Place?"이 자리는 구조에 걸려 챕터를 놓을 수 없습니다":
            refusal==ChapterRefusal.Links?"기존 제목 링크가 다른 곳을 가리키게 되어 이 자리에는 챕터를 놓을 수 없습니다":
            refusal==ChapterRefusal.Source?"이 챕터는 구조에 걸려 복사할 수 없습니다":
            "겹치는 각주나 참조 이름을 바꿀 수 없어 챕터를 넣지 않았습니다. 목차를 우클릭해 새 문서로 복사하세요.");
    }

    string NewChapterText(ChapterPayload payload){
        ChapterRefusal refusal;
        string body=payload.ForDocument(ChapterNames.Empty,String.Empty,false,out refusal);
        if(body==null)ShowStatusNotice(T("이 챕터는 구조에 걸려 복사할 수 없습니다"));
        return body;
    }
    void CopyChapterToNewTab(ChapterPayload payload){
        if(!openInTabs){CopyChapterToNewWindow(payload,null);return;}
        string body=CanRunTabAction()?NewChapterText(payload):null;
        if(body==null)return;
        CreateTab();FillCopiedChapter(body);
    }
    void CopyChapterToNewWindow(ChapterPayload payload,Point? screen){
        string body=CanRunTabAction()?NewChapterText(payload):null;
        if(body==null)return;
        var window=new MainWindow();
        window.ApplyOpenInTabs(openInTabs);
        if(screen.HasValue)window.PlaceTornOutWindow(screen.Value,new Size(window.Width,window.Height));
        window.Show();window.FillCopiedChapter(body);window.EnsureVisibleForeground();
        if(!Program.IsSelfTest)window.FocusActiveSource();
    }
    void FillCopiedChapter(string body){
        textMode=null;SetText(body);SetMode(true);
        CaptureTab();RefreshTabCaption();
    }

    void CopyChapterToClipboard(HeadingEntry entry,ChapterPayload payload){
        int start=entry.Offset,length=entry.SectionEndOffset-start;
        var data=ICSharpCode.AvalonEdit.Editing.Selection.Create(source.TextArea,start,start+length).CreateDataObject(source.TextArea);
        bool ready=length>MarkdownClipboard.MaxCopyChars||WriteCopyFormats(data,start,length);
        bool carried=ready&&data.GetDataPresent(MarkdownClipboard.Format,false);
        if(carried)data.SetData(ChapterPayload.Format,payload.Serialize(),false);
        if(!ready||!ClipboardRetry.TrySetDataObject(data))ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
        else if(!carried&&payload.DependsOnSource)ShowStatusNotice(T("챕터가 커서 그림·링크 경로와 바깥 각주는 바꾸지 않고 복사했습니다"));
    }
    ChapterNames[] chapterPasteNames;
    string PastedChapter(IDataObject data,string markdown,int start,int length,out ChapterNames[] kept){
        kept=null;
        string serialized=data.GetData(ChapterPayload.Format,false) as string;
        if(serialized==null)return markdown;
        var payload=ChapterPayload.Restore(markdown,serialized);
        var document=source.Document;int end=start+length;
        ChapterNames names=ChapterNames.Empty;
        if(payload.Body.IndexOf('[')>=0){
            if(length==0)names=ChapterNames.Scan(document);
            else{
                var remaining=((RopeTextSource)document.CreateSnapshot()).GetRope();
                remaining.RemoveRange(start,length);
                remaining.InsertRange(start,CharRope.Create(SeamBreak(document,start,end)+RestPrefix(document,end)));
                names=ChapterNames.ScanSource(new RopeTextSource(remaining));
            }
        }
        ChapterRefusal refusal;
        string text=payload.ForDocument(names,DocumentAssetBasePath(),true,out refusal);
        if(text==null){ShowStatusNotice(ChapterRefusalText(refusal));return null;}
        if(payload.Relied!=null)kept=new[]{names,payload.Relied};
        if(payload.EndsApart){
            int breaks=BreaksBefore(document,end);
            for(int at=text.Length-1;breaks>0&&at>=0&&text[at]=='\n';at--)breaks--;
            text+=new string('\n',breaks);
        }
        return NormalizeLineEndings(text,documentNewline);
    }
    static string SeamBreak(TextDocument document,int start,int end){
        var last=document.GetLineByOffset(end);
        for(var line=document.GetLineByOffset(start);line!=last;){
            line=line.NextLine;
            if(ReferenceTable.FootnoteContinuationStart(document.GetText(line.Offset,Math.Min(4,line.Length)))<0)return "\n\n";
        }
        return "\n";
    }
    static string RestPrefix(TextDocument document,int end){
        var line=document.GetLineByOffset(end);
        if(end==line.Offset||ChapterInsertion.Blank(document,end,line.EndOffset))return "";
        if(!ChapterInsertion.Blank(document,line.Offset,end))return "x";
        string head=document.GetText(end,Math.Min(line.EndOffset-end,MarkdownLivePreview.ParseLimit));
        int at=MarkdownPlainText.DefinitionStart(head);
        if(at==head.Length||head[at]!='[')return "";
        string original=document.GetText(line.Offset,Math.Min(line.Length,MarkdownLivePreview.ParseLimit));
        if(MarkdownPlainText.DefinitionStart(original)==end-line.Offset+at)return "";
        string id,value;bool note;
        string rest=head.Length==line.EndOffset-end?head:document.GetText(end,line.EndOffset-end);
        return MarkdownPlainText.TryDefinition(rest,out id,out value,out note)?"x":"";
    }
    static int BreaksBefore(TextDocument document,int offset){
        var line=document.GetLineByOffset(offset);
        if(!ChapterInsertion.Blank(document,offset,line.EndOffset))return 2;
        line=line.NextLine;
        return line==null||ChapterInsertion.Blank(document,line.Offset,line.EndOffset)?0:1;
    }
    static TextDocument ChapterEditOffsets(int length){
        var offsets=new TextDocument();
        offsets.UndoStack.SizeLimit=0;
        if(length>0){
            var padding=CharRope.Create("\0");
            while(padding.Length<length)padding.InsertRange(padding.Length,padding.GetRange(0,Math.Min(padding.Length,length-padding.Length)));
            offsets.Replace(0,0,new RopeTextSource(padding));
        }
        return offsets;
    }
    bool ChapterPasteHolds(Action<TextDocument> apply){
        var pasted=((RopeTextSource)source.Document.CreateSnapshot()).GetRope();
        var offsets=ChapterEditOffsets(pasted.Length);
        offsets.Changed+=delegate(object sender,DocumentChangeEventArgs change){
            if(change.RemovalLength!=0)pasted.RemoveRange(change.Offset,change.RemovalLength);
            if(change.InsertionLength!=0)pasted.InsertRange(change.Offset,CharRope.Create(change.InsertedText.Text));
        };
        apply(offsets);
        var names=ChapterNames.ScanSource(new RopeTextSource(pasted));
        return names.Keeps(chapterPasteNames[0])&&names.Keeps(chapterPasteNames[1]);
    }

    void BuildOutlineMenu(){
        if(outlineMenu!=null)return;
        outlineMenu=new ContextMenu();
        outlineMenuNew=OutlineMenuItem(delegate(HeadingEntry entry,ChapterPayload payload){CopyChapterToNewTab(payload);});
        outlineMenuCopy=OutlineMenuItem(CopyChapterToClipboard);
        outlineMenu.Closed+=delegate{
            int open=outlineMenuOpens;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{
                if(outlineMenu.IsOpen||open!=outlineMenuOpens)return;
                outlineMenuTarget=null;outlineMenu.PlacementTarget=null;
            }));
        };
    }
    MenuItem OutlineMenuItem(Action<HeadingEntry,ChapterPayload> use){
        var item=new MenuItem();
        item.Click+=delegate{
            var target=outlineMenuTarget;outlineMenuTarget=null;
            if(target!=null)CopyChapter(target.Document,target.Version,target.Offset,null,use);
        };
        outlineMenu.Items.Add(item);return item;
    }
    ContextMenu PrepareOutlineMenu(int offset){
        if(offset<0||!OutlineCopyAllowed())return null;
        BuildOutlineMenu();outlineMenuOpens++;
        outlineMenuTarget=new ChapterMenuTarget {Document=source.Document,Version=source.Document.Version,Offset=offset};
        outlineMenuNew.Header=T(openInTabs?"새 탭으로 복사":"새 창으로 복사");outlineMenuCopy.Header=T("챕터 복사");
        outlineMenuNew.IsEnabled=CanRunTabAction();
        ApplyMenuSkin(outlineMenu);
        return outlineMenu;
    }
    void ShowOutlineMenu(FrameworkElement owner,FrameworkElement row,int offset,bool keyboard){
        var menu=PrepareOutlineMenu(offset);
        if(menu==null)return;
        CommitCompositionForMenu("outline menu");
        menu.FontFamily=FontFamily;menu.PlacementTarget=owner;
        menu.PlacementRectangle=keyboard?new Rect(row.TranslatePoint(new Point(),owner),row.RenderSize):Rect.Empty;
        menu.Placement=keyboard?PlacementMode.Bottom:PlacementMode.MousePoint;
        menu.IsOpen=true;
    }
    static bool KeyboardMenu(ContextMenuEventArgs e){return e.CursorLeft==-1&&e.CursorTop==-1;}
    void OutlineMenuOpening(object sender,ContextMenuEventArgs e){
        e.Handled=true;
        if(outlineDragging)return;
        bool keyboard=KeyboardMenu(e);
        var row=OutlineRowUnder(e.OriginalSource as DependencyObject);
        if(row==null&&keyboard){
            var node=outline.SelectedItem as SourceOutlineNode;
            row=node==null?outline.SelectedItem as TreeViewItem:OutlineItemForKey(node.Key);
        }
        if(row==null||source==null||source.Document==null)return;
        var header=row.Template==null?null:row.Template.FindName("Row",row) as FrameworkElement;
        ShowOutlineMenu(outline,header??row,OutlineRowCurrentOffset(row),keyboard);
    }
    void OutlineFilterMenuOpening(object sender,ContextMenuEventArgs e){
        e.Handled=true;
        bool keyboard=KeyboardMenu(e);
        var item=FolderSearchRowUnder(e.OriginalSource as DependencyObject);
        if(item==null&&keyboard&&outlineFilterTree.SelectedItem!=null)item=outlineFilterTree.ItemContainerGenerator.ContainerFromItem(outlineFilterTree.SelectedItem) as ListBoxItem;
        if(item!=null)ShowOutlineMenu(outlineFilterTree,item,OutlineFilterRowOffset(item.DataContext as OutlineFilterRow),keyboard);
    }
    int OutlineFilterRowOffset(OutlineFilterRow row){
        return row==null||source==null||source.Document==null||publishedOutlineDocument!=source.Document||publishedOutlineVersion==null?-1:
            publishedOutlineVersion.MoveOffsetTo(source.Document.Version,row.Offset);
    }
}
}
