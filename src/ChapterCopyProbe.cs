#if PROBES
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
public partial class MainWindow {
    internal void ChapterProbeView(string value,bool edit,bool plain,bool sourceView){
        textMode=plain?(bool?)true:null;SetText(value);SetMode(true);
        loading=true;preview.IsChecked=sourceView;loading=false;SwitchSurface();
        if(!edit)SetMode(false);
        ChapterProbeSettle();
    }
    internal void ChapterProbeSettle(){RefreshOutline();UpdateLayout();}
    internal void ChapterProbeTextDefault(bool value){newDocumentsText=value;}
    internal string ChapterProbeSay(string key){return T(key);}
    internal string ChapterProbeSay(ChapterRefusal refusal){return ChapterRefusalText(refusal);}
    internal string ChapterProbeNotice{get{return statusNotice;}}
    internal void ChapterProbeQuiet(){ClearStatusNotice();}
    internal int ChapterProbeUndoDepth{get{return History.UndoDepth;}}
    internal string ChapterProbeState{get{return (editing?"edit":"read")+(PlainText?" txt":" md")+(HasUnsavedChanges?" dirty":" clean")+(path.Length==0?" unsaved":" saved")+(LivePreviewAttached?" live":" raw");}}
    internal string ChapterProbeTabText(int index){return documents[index].Source.Document.Text;}
    internal void ChapterProbeActivate(int index){SelectTabForSwitch(documents[index]);ChapterProbeSettle();}
    internal bool ChapterProbeRecoverable{get{return activeDocument.RecoveryId.Length!=0&&activeDocument.Dirty;}}
    internal void ChapterProbeGuard(string kind,bool on){
        if(kind=="busy")documentOperationBusy=on;
        else if(kind=="composing"){if(on)source.SimulateImeComposition();else source.ResetCompositionSimulation();}
        else if(kind=="immersion")readingImmersion=on;
        else documentDialogDepth+=on?1:-1;
    }

    internal bool ChapterProbeGrab(int heading){
        CancelOutlineDrag();
        if(!OutlineCopyReady())return false;
        outlinePressCanDrag=OutlineMoveReady();outlinePressCanCopy=true;
        dragHeadings=CaptureChapters(source.Document);outlineDragSourceIndex=heading;
        outlineDragging=true;outlineDragScroller=ScrollViewerIn(outline);
        return true;
    }
    internal int ChapterProbeHover(Point screen,Window over){
        TrackOutlineDrag(outline.PointFromScreen(screen),screen,over,false);
        return chapterDrop==null?-1:chapterDrop.Slot;
    }
    internal void ChapterProbeDrop(){
        var model=dragHeadings;int from=outlineDragSourceIndex;var drop=chapterDrop;
        CancelOutlineDrag();
        if(drop!=null)CommitChapterDrop(model,from,drop);
    }
    internal bool ChapterProbeDragging{get{return outlineDragging;}}
    internal void ChapterProbeCancel(){CancelOutlineDrag();}
    internal string ChapterProbeMarks{get{
        return (outlineDropLine!=null&&outlineDropLine.Visibility==Visibility.Visible?"outline ":"")+(chapterBodyLine!=null?"body ":"")+
            (chapterGhost!=null&&chapterGhost.ProbeShown?"ghost ":"");
    }}
    internal string ChapterProbeMove(Point screen,bool original){
        Point p=outline.PointFromScreen(screen);
        if(original)UpdateOutlineDrop(p);else TrackOutlineDrag(p,screen,this,false);
        return outlineDropIndex+" "+outlineDropAfter+" "+(chapterDrop!=null);
    }
    internal string ChapterProbeTrack(Point screen){
        TrackOutlineDrag(outline.PointFromScreen(screen));
        return outlineDropIndex+" "+ChapterProbeMarks+(chapterDrop!=null);
    }
    internal void ChapterProbeRelease(Point screen){ReleaseOutlineDrag(outline.PointFromScreen(screen),null);}
    internal bool ChapterProbeKnown(int line){return livePreview!=null&&livePreview.Info(source.Document.GetLineByNumber(line)).StateKnown;}
    internal string ChapterProbePlace(ChapterPayload payload,int slot){return PlaceChapter(payload,CaptureChapters(source.Document),slot).ToString();}
    internal string ChapterProbePress(int index){
        CancelOutlineDrag();source.Select(0,0);
        Point at=outline.PointFromScreen(ChapterProbeRow(index,.5));
        var row=ChapterRow(index);PressOutlineRow(row,at);
        at.X+=SystemParameters.MinimumHorizontalDragDistance+1;
        MoveOutlinePress(at);string kind=outlineDragging?"drag ":outlinePressedItem==null?"dropped ":"click ";
        // Capturing re-reads the real mouse, whose button is up here, and that cancels the simulated press.
        ChapterProbeUnpressed=outlineDragging&&outlinePressedItem==null;
        if(ChapterProbeUnpressed){PressOutlineRow(row,at);dragHeadings=CaptureChapters(source.Document);}
        ReleaseOutlinePress(at);
        return kind+CaretLineNumber();
    }
    internal bool ChapterProbeUnpressed;
    internal bool ChapterProbeCapture(){bool captured=outline.CaptureMouse();outline.ReleaseMouseCapture();return captured;}

    static void CollectChapterRows(ItemsControl parent,List<TreeViewItem> rows){
        foreach(object entry in parent.Items){
            var row=entry as TreeViewItem??parent.ItemContainerGenerator.ContainerFromItem(entry) as TreeViewItem;
            if(row==null)continue;
            rows.Add(row);CollectChapterRows(row,rows);
        }
    }
    TreeViewItem ChapterRow(int index){
        outline.UpdateLayout();
        var rows=new List<TreeViewItem>();CollectChapterRows(outline,rows);
        return rows[index];
    }
    internal Point ChapterProbeRow(int index,double part){
        var row=ChapterRow(index);var header=(FrameworkElement)row.Template.FindName("Row",row);
        return header.PointToScreen(new Point(4,header.ActualHeight*part));
    }
    internal Point ChapterProbeLine(int number,double part){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        var line=view.GetOrConstructVisualLine(source.Document.GetLineByNumber(number));
        return view.PointToScreen(new Point(4,line.VisualTop-view.VerticalOffset+line.Height*part));
    }
    internal Point ChapterProbeBelow(){
        var view=source.TextArea.TextView;view.EnsureVisualLines();
        return view.PointToScreen(new Point(4,view.ActualHeight-3));
    }

    internal string ChapterProbeMenu(int heading){
        return PrepareOutlineMenu(CaptureChapters(source.Document).Entries[heading].Offset)==null?"none":
            outlineMenuNew.Header+"|"+outlineMenuCopy.Header+"|"+outlineMenuNew.IsEnabled;
    }
    internal void ChapterProbePick(int heading,bool clipboard){ChapterProbeMenu(heading);ChapterProbeClick(clipboard);}
    internal void ChapterProbeClick(bool clipboard){
        var item=clipboard?outlineMenuCopy:outlineMenuNew;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,item));
    }
    internal void ChapterProbeSearch(string query){
        outlineSearchOpen=query!=null;SetOutlineSearchQuery(query);UpdateLayout();
    }
    internal string ChapterProbeMenuEvent(bool search,int index,bool keyboard){
        UIElement row=search?(UIElement)outlineFilterTree.ItemContainerGenerator.ContainerFromIndex(index):ChapterRow(index);
        var make=typeof(ContextMenuEventArgs).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(object),typeof(bool),typeof(double),typeof(double)},null);
        if(row==null||make==null)return "no row or event";
        outlineMenuTarget=null;
        double at=keyboard?-1:5;
        var args=(ContextMenuEventArgs)make.Invoke(new object[]{row,true,at,at});
        row.RaiseEvent(args);
        string found=outlineMenuTarget==null?"none":source.Document.GetText(source.Document.GetLineByOffset(outlineMenuTarget.Offset));
        if(outlineMenu!=null)outlineMenu.IsOpen=false;
        return (args.Handled?"":"unhandled ")+found;
    }
    internal bool ChapterProbeReady{get{return OutlineCopyReady();}}
    internal void ChapterProbePaste(){PasteClipboard(false);}
    internal void ChapterProbePaste(ChapterPayload payload,bool ordinary){
        PasteCapturedNow(new PasteSnapshot {Value=payload.Body,Markdown=payload.Body,MarkdownKind=MarkdownClipboard.PayloadKind.BlockMarkdown,ChapterSource=ordinary?null:payload.Serialize()},false);
    }
    internal void ChapterProbeFind(bool open){if(open)ShowSearch();else CloseSearch();}
    internal bool ChapterProbeFindOpen{get{return searchHost.Visibility==Visibility.Visible;}}
}

internal static class ChapterCopyProbe {
    static readonly List<string> report=new List<string>();
    static int failures;
    static void Check(string name,bool ok,string detail){
        report.Add((ok?"PASS ":"FAIL ")+name+(ok||String.IsNullOrEmpty(detail)?"":": "+detail));
        if(!ok)failures++;
    }
    static string Show(string text){return text==null?"(null)":text.Replace("\r","\\r").Replace("\n","\\n");}
    static void Equal(string name,string actual,string expected){Check(name,String.Equals(actual,expected,StringComparison.OrdinalIgnoreCase),Show(actual)+" expected "+Show(expected));}
    static void Same(string name,string actual,string expected){Check(name,String.Equals(actual,expected,StringComparison.Ordinal),Show(actual)+" expected "+Show(expected));}
    static void Pump(){
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{frame.Continue=false;}));
        Dispatcher.PushFrame(frame);
    }

    internal static int Run(string dir,bool clipboard){
        string name=clipboard?"chapter-clipboard-probe":"chapter-copy-probe";
        dir=Path.GetFullPath(dir);Directory.CreateDirectory(dir);
        report.Clear();failures=0;
        foreach(string stale in new[]{name+"-PASS.txt",name+"-FAIL.txt"})File.Delete(Path.Combine(dir,stale));
        try{
            if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            if(!clipboard){
                Names();
                Meanings();
                Slots();
                Layout();
                HeadingLinks();
                Paths(dir);
                Shuffled(dir);
            }
            Windowed(dir,clipboard);
        }catch(Exception error){Check("unhandled exception",false,error.ToString());}
        File.WriteAllLines(Path.Combine(dir,name+".txt"),report.ToArray(),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir,name+(failures==0?"-PASS.txt":"-FAIL.txt")),
            failures==0?"PASS":"FAIL ("+failures+")",new UTF8Encoding(false));
        return failures==0?0:1;
    }

    static ChapterPayload Take(string text,int heading,string folder){
        var document=new TextDocument(text);
        return ChapterPayload.Capture(document,HeadingStructure.Build(document,CancellationToken.None)[heading],folder);
    }
    static string Fit(string name,ChapterPayload payload,string target,string path,out ChapterRefusal refusal){
        var document=new TextDocument(target);
        string value=payload.ForDocument(payload.NamesIn(document),path,false,out refusal);
        ChapterRefusal again;
        var restored=ChapterPayload.Restore(payload.Body,payload.Serialize());
        string carried=restored.ForDocument(restored.NamesIn(document),path,false,out again);
        Check(name+" survives the clipboard format",carried==value&&again==refusal,Show(carried));
        return value;
    }
    static void Names(){
        const string shared="# A\nuse[^1] and [site][ref]\n\n# Z\n\n[^1]: first\n    second\n\n[ref]: https://example.com/a \"T\"\n";
        const string notes="\n\n[^1]: first\n    second\n[ref]: https://example.com/a \"T\"";
        ChapterRefusal refusal;
        var chapter=Take(shared,0,null);
        Equal("outside definitions follow into a new document",Fit("new document",chapter,"","",out refusal),"# A\nuse[^1] and [site][ref]"+notes);
        Equal("identical definitions are not repeated",Fit("identical",chapter,"# T\n\n[^1]: first\n    second\n\n[ref]: https://example.com/a \"T\"\n","",out refusal),"# A\nuse[^1] and [site][ref]");
        Equal("different definitions are renamed only in the copy",Fit("different",chapter,"# T\nt[^1]\n\n[^1]: other\n\n[ref]: https://other.example\n","",out refusal),
            "# A\nuse[^1-2] and [site][ref-2]\n\n[^1-2]: first\n    second\n[ref-2]: https://example.com/a \"T\"");
        Equal("a used suffix is skipped",Fit("used suffix",Take("# A\nuse[^1]\n\n[^1]: own\n",0,null),"[^1]: x\n\n[^1-2]: y\n","",out refusal),"# A\nuse[^1-3]\n\n[^1-3]: own");
        Equal("code and math keep the old name",Fit("code and math",Take("# A\nuse[^1] `[^1]` $[^1]$\n\n```\n[^1]\n```\n\n[^1]: own\n",0,null),"[^1]: other","",out refusal),
            "# A\nuse[^1-2] `[^1]` $[^1]$\n\n```\n[^1]\n```\n\n[^1-2]: own");
        Equal("shortcut and collapsed references keep their text",Fit("shortcut",Take("# A\nsee [Doc] and [Doc][]\n\n[Doc]: https://a.example\n",0,null),"[doc]: https://b.example","",out refusal),
            "# A\nsee [Doc][Doc-2] and [Doc][Doc-2]\n\n[Doc-2]: https://a.example");
        Equal("literal brackets of the target do not become a link",Fit("mention",Take("# A\nsee [Doc]\n\n[Doc]: https://a.example\n",0,null),"plain [Doc] text","",out refusal),
            "# A\nsee [Doc][Doc-2]\n\n[Doc-2]: https://a.example");
        Same("escaped pipes in a table of the target name the same reference",Fit("table mention",Take("# A\nsee [A|B]\n\n[A|B]: https://a.example\n",0,null),"| x | y |\n|---|---|\n| [A\\|B] | z |\n","",out refusal),
            "# A\nsee [A|B][A|B-2]\n\n[A|B-2]: https://a.example");
        Same("escaped pipes in a table of the chapter name the same reference",Fit("table literal",Take("# A\n| x | y |\n|---|---|\n| [A\\|B] | z |\n",0,null),"[A|B]: https://b.example\n","",out refusal),
            "# A\n| x | y |\n|---|---|\n| \\[A\\|B\\] | z |");
        Equal("a chapter that repeats a note of its own document",Fit("own conflict",Take("[^1]: top\n\n# A\nuse[^1]\n\n[^1]: inner\n",0,null),"","",out refusal),
            "# A\nuse[^1-2]\n\n[^1]: inner\n\n[^1-2]: top");
        Equal("a note that uses another note takes both",Fit("chain",Take("# A\nuse[^a]\n\n# Z\n\n[^a]: see[^b]\n[^b]: end\n",0,null),"","",out refusal),"# A\nuse[^a]\n\n[^a]: see[^b]\n[^b]: end");
        string refused=Fit("HTML table",Take("# A\n<table><tr><td>[^1]</td></tr></table>\n\n[^1]: own\n",0,null),"[^1]: other","",out refusal);
        Check("an unreachable use refuses the copy",refused==null&&refusal==ChapterRefusal.Names,Show(refused)+" "+refusal);
        Equal("no reference leaves the text alone",Fit("plain",Take("# A\r\nbody  \r\n\r\n# B\r\n",0,null),"[^1]: x","",out refusal),"# A\nbody  ");
    }
    static void Meanings(){
        ChapterRefusal refusal;
        var chain=Take("[^1]: see[^2]\n[^2]: mine\n\n# A\nuse[^1]\n",0,null);
        Same("equal notes that reach different notes are carried",Fit("different below",chain,"[^1]: see[^2]\n\n[^2]: theirs\n","",out refusal),"# A\nuse[^1-2]\n\n[^1-2]: see[^2-2]\n[^2-2]: mine");
        Same("equal notes that reach equal notes are not",Fit("equal below",chain,"[^2]: mine\n\n[^1]: see[^2]\n","",out refusal),"# A\nuse[^1]");
        Same("a note whose inner note is missing is carried",Fit("missing below",chain,"[^1]: see[^2]\n","",out refusal),"# A\nuse[^1-2]\n\n[^1-2]: see[^2-2]\n[^2-2]: mine");
        var loop=Take("[^1]: see[^2]\n[^2]: back[^1]\n\n# A\nuse[^1]\n",0,null);
        Same("an equal loop of notes is not repeated",Fit("equal loop",loop,"[^1]: see[^2]\n[^2]: back[^1]\n","",out refusal),"# A\nuse[^1]");
        Same("a different loop is carried as a whole",Fit("different loop",loop,"[^1]: see[^2]\n[^2]: away[^1]\n","",out refusal),"# A\nuse[^1-2]\n\n[^1-2]: see[^2-2]\n[^2-2]: back[^1-2]");
        Same("equal notes with different links are carried",Fit("link below",Take("[^1]: see [site][ref]\n\n[ref]: https://a.example\n\n# A\nuse[^1]\n",0,null),"[^1]: see [site][ref]\n\n[ref]: https://b.example\n","",out refusal),
            "# A\nuse[^1-2]\n\n[^1-2]: see [site][ref-2]\n[ref-2]: https://a.example");
        Same("an equal note whose brackets are a link only there is carried",Fit("literal below",Take("[^1]: see [TODO]\n\n# A\nuse[^1]\n",0,null),"[^1]: see [TODO]\n\n[TODO]: https://t.example\n","",out refusal),
            "# A\nuse[^1-2]\n\n[^1-2]: see \\[TODO\\]");

        const string known="[TODO]: https://t.example\n[x]: https://x.example\n[y]: https://y.example\n\n[^n]: note\n";
        const string literal="# A\n[TODO] buy [x][y] and [^n] and ![i][y] or `[TODO]`\n\n- [x] done\n";
        Same("undefined brackets stay text",Fit("literals",Take(literal,0,null),known,"",out refusal),"# A\n\\[TODO\\] buy \\[x\\]\\[y\\] and \\[^n\\] and !\\[i\\]\\[y\\] or `[TODO]`\n\n- [x] done");
        Same("brackets nobody defines are left alone",Fit("free literals",Take(literal,0,null),"[^1]: other\n","",out refusal),literal.TrimEnd('\n'));
        Same("text before a real link stays text",Fit("literal beside a link",Take("# A\n[a][TODO][Doc]\n\n[Doc]: https://d.example\n",0,null),known,"",out refusal),"# A\n\\[a\\][TODO][Doc]\n\n[Doc]: https://d.example");
        Same("one-line math is no reference",Fit("one-line math",Take("# A\n\n$$a[x]$$\n",0,null),known,"",out refusal),"# A\n\n$$a[x]$$");
        string refused=Fit("literal in an HTML table",Take("# A\n<table><tr><td>[TODO]</td></tr></table>\n",0,null),known,"",out refusal);
        Check("brackets that cannot be escaped refuse the copy",refused==null&&refusal==ChapterRefusal.Names,Show(refused)+" "+refusal);
    }

    static readonly string[] Words={"word","[^1]","[^2]","[^3]","[TODO]","[Doc]","[Doc][]","[see][site]","[x][y]","![i](pics/a.png)","[l](faq.md#part)","[g](<faq.md#getting started>)","`[TODO]`","![r][site]","[see][TODO][Doc]"};
    static readonly string[] NoteTexts={"plain","see[^2]","back[^1]","go [s][site]","lit [TODO]","on[^3] [Doc]","[l](faq.md#part)"};
    static readonly string[] LinkTexts={"https://a.example","https://b.example \"T\"","faq.md","<faq.md#getting started>"};
    static readonly string[] LinkNames={"TODO","Doc","site","x","y"};
    static readonly string[] MoreWords={"word","[^1]","[^2]","[TODO]","[Doc]","[see][site]","<a href=\"faq.md#part\">h</a>","<a class='c' href='faq.md#a&amp;b'>h</a>","<a href=faq.md>h</a>","[A\\|B]","[s][A\\|B]","`[A\\|B]`"};
    static readonly string[] MoreLinkNames={"TODO","Doc","site","A|B"};
    static string Pick(Random random,string[] from){return from[random.Next(from.Length)];}
    static string Generated(Random random,string mark,bool more=false){
        var text=new StringBuilder();var words=more?MoreWords:Words;
        for(int chapter=0,chapters=2+random.Next(3);chapter<chapters;chapter++){
            text.Append(chapter>0&&random.Next(3)==0?"## ":"# ").Append(mark).Append(chapter).Append(' ').Append(Pick(random,words)).Append("\n\n");
            for(int blocks=random.Next(4);blocks>0;blocks--){
                int shape=random.Next(4);string a=Pick(random,words),b=Pick(random,words);
                text.Append(shape==0?"- [x] "+a+"\n- "+b:shape==1?"| a | b |\n|---|---|\n| "+a+" | [c](faq.md#a\\|b) |":shape==2?"> "+a+"\n> "+b:a+" and "+b).Append("\n\n");
            }
            if(random.Next(3)==0)Define(random,text,more);
        }
        for(int definitions=2+random.Next(4);definitions>0;definitions--)Define(random,text,more);
        return text.ToString();
    }
    static void Define(Random random,StringBuilder text,bool more){
        if(random.Next(2)==0){
            text.Append("[^").Append(1+random.Next(3)).Append("]: ").Append(Pick(random,NoteTexts)).Append('\n');
            if(random.Next(3)==0)text.Append("    more ").Append(Pick(random,more?MoreWords:Words)).Append('\n');
        }else text.Append('[').Append(Pick(random,more?MoreLinkNames:LinkNames)).Append("]: ").Append(Pick(random,LinkTexts)).Append('\n');
        text.Append('\n');
    }
    sealed class Reader {
        readonly string[] lines;
        readonly bool[] table;
        readonly string folder;
        readonly ReferenceTable references=new ReferenceTable();
        internal Reader(string text,string folder){
            this.folder=folder;lines=text.Split('\n');table=new bool[lines.Length];
            references.Scan(lines,0,null,true);
            MarkdownLivePreview.WalkBlocks(lines,0,delegate(MarkdownLivePreview.ArrayBlockLine row){table[row.Index]=row.Block.InTable;return true;});
        }
        internal int Count{get{return lines.Length;}}
        internal string Row(int index){
            string line=lines[index],id,value;bool note;var open=new List<string>();
            if(!table[index]&&MarkdownPlainText.TryDefinition(line,out id,out value,out note,includeLinkTitle:true))return "define "+(note?Inline(value,0,false,open):Target(value));
            int start=line.StartsWith("- [x] ",StringComparison.Ordinal)?6:0;
            return line.Substring(0,start)+Inline(line,start,table[index],open);
        }
        static string Plain(string text){return text.Replace("\\[","[").Replace("\\]","]");}
        string Inline(string line,int start,bool inTable,List<string> open){
            var text=new StringBuilder();int at=start;
            foreach(var token in MarkdownLivePreview.InlineTokens(line,start,inTable,references,Int32.MaxValue)){
                if(token.Start<at)continue;
                text.Append(Plain(line.Substring(at,token.Start-at)));at=token.End;
                string body=line.Substring(token.BodyStart,token.BodyEnd-token.BodyStart);
                if(token.Kind==MarkdownLivePreview.InlineTokenKind.Footnote&&references.NoteLines.ContainsKey(body))text.Append("{note ").Append(Note(body,open)).Append('}');
                else if(token.Kind==MarkdownLivePreview.InlineTokenKind.Reference||token.Kind==MarkdownLivePreview.InlineTokenKind.Link||token.Kind==MarkdownLivePreview.InlineTokenKind.Image)
                    text.Append('{').Append(Plain(body)).Append(" to ").Append(Target(token.Destination??line.Substring(token.TargetStart,token.TargetEnd-token.TargetStart))).Append('}');
                else if(token.Kind==MarkdownLivePreview.InlineTokenKind.Html&&token.Tag!=null&&token.Tag.Name=="a")
                    text.Append('{').Append(body).Append(" to ").Append(Target(InlineHtml.Attribute(line,token.Tag,"href"))).Append('}');
                else text.Append(line,token.Start,token.End-token.Start);
            }
            return text.Append(Plain(line.Substring(at))).ToString();
        }
        string Note(string id,List<string> open){
            int index=references.NoteLines[id],loop=open.IndexOf(id);
            if(loop>=0)return "loop "+loop;
            open.Add(id);
            string key,value;bool note;
            MarkdownPlainText.TryDefinition(lines[index],out key,out value,out note);
            var text=new StringBuilder(Inline(value,0,false,open));
            for(index++;index<lines.Length&&ReferenceTable.FootnoteContinuationStart(lines[index])>=0;index++)text.Append('\n').Append(Inline(lines[index].Trim(),0,false,open));
            open.RemoveAt(open.Count-1);
            return text.ToString();
        }
        string Target(string value){
            value=value.Trim();
            bool quoted=value.StartsWith("<",StringComparison.Ordinal);
            int end=quoted?value.IndexOf('>'):value.IndexOf(' ');
            string address=quoted?value.Substring(1,end-1):end<0?value:value.Substring(0,end),title=end<0?"":value.Substring(quoted?end+1:end).Trim();
            if(address.IndexOf("://",StringComparison.Ordinal)>=0)return address+" "+title;
            int mark=address.IndexOf('#');
            string file=mark<0?address:address.Substring(0,mark);
            return Path.GetFullPath(Path.Combine(folder,Uri.UnescapeDataString(file))).ToLowerInvariant()+(mark<0?"":address.Substring(mark))+" "+title;
        }
    }
    static void Shuffled(string dir){
        string home=Path.Combine(dir,"chapter-src"),away=Path.Combine(dir,"chapter-dst");
        foreach(string folder in new[]{home,away}){Fixture(folder,"faq.md","# part\n");Fixture(folder,"pics\\a.png","x");}
        int placed=0,refused=0;string wrong="";
        for(int seed=0;seed<800&&wrong.Length<3000;seed++){
            var random=new Random(seed);bool more=seed>=600;
            string from=Generated(random,"S",more),to=Generated(random,"T",more),path=seed%3==0?"":Path.Combine(seed%3==1?away:home,"t.md");
            var source=new TextDocument(from);var headings=Prepared(source);int pick=random.Next(headings.Count);
            if(!OutlineReorder.CanCopy(source,headings,pick))continue;
            var payload=ChapterPayload.Capture(source,headings[pick],home);
            if(seed%2==1)payload=ChapterPayload.Restore(payload.Body,payload.Serialize());
            var target=new TextDocument(to);var slots=Prepared(target);ChapterRefusal refusal;
            string text=payload.ForDocument(payload.NamesIn(target),path,false,out refusal);
            if(text==null){refused++;wrong+="\n"+seed+" refused "+refusal;continue;}
            ChapterInsertion plan=null;int slot=random.Next(target.LineCount+1);
            for(int tried=0;tried<=target.LineCount&&plan==null;tried++,slot++){
                int line=slot%(target.LineCount+1)+1;
                if(OutlineReorder.SlotOpen(target,slots,line))plan=ChapterInsertion.Plan(target,null,line,text,"\n");
            }
            if(plan==null){wrong+="\n"+seed+" has no place";continue;}
            placed++;
            var edit=plan.Command.Edits[0];
            target.Replace(edit.Offset,edit.Length,edit.Text);
            string result=target.Text,against=path.Length==0?away:Path.GetDirectoryName(path);
            if(source.Text!=from||plan.Command.Edits.Count!=1||edit.Length!=0||result.Remove(edit.Offset,edit.Text.Length)!=to)wrong+="\n"+seed+" touched other text";
            var origin=new Reader(from,home);var before=new Reader(to,against);var after=new Reader(result,against);
            int first=headings[pick].LineNumber-1,head=target.GetLineByOffset(plan.HeadingOffset).LineNumber-1;
            for(int row=0,rows=payload.Body.TrimEnd('\n').Split('\n').Length;row<rows;row++)
                if(origin.Row(first+row)!=after.Row(head+row)){wrong+="\n"+seed+" copy: "+Show(origin.Row(first+row))+" became "+Show(after.Row(head+row));break;}
            var added=plan.Remap();
            for(int row=0;row<before.Count;row++)
                if(before.Row(row)!=after.Row(added.MapLine(row+1)-1)){wrong+="\n"+seed+" target: "+Show(before.Row(row))+" became "+Show(after.Row(added.MapLine(row+1)-1));break;}
        }
        Check("random chapters mean the same in every target",wrong.Length==0&&placed>300,"placed="+placed+" refused="+refused+wrong);
    }

    const string Blocks="para1\npara1b\n\n- a\n- b\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n```\ncode\n```\n\n> q\n> r\n\n$$\nx\n$$\n\n<details>\n<summary>s</summary>\n\ninside\n\n</details>\n\n# End\ntext";
    static List<HeadingEntry> Prepared(TextDocument document){
        var headings=HeadingStructure.Build(document,CancellationToken.None);
        OutlineReorder.PrepareBoundaries(document,headings);
        return headings;
    }
    static void Slots(){
        var document=new TextDocument(Blocks);var headings=Prepared(document);
        var closed=new HashSet<int> {2,5,8,9,12,13,16,19,20,23,24,25,26,27};
        string wrong="";
        for(int line=0;line<=document.LineCount+2;line++)
            if(OutlineReorder.SlotOpen(document,headings,line)!=(line>=1&&line<=document.LineCount+1&&!closed.Contains(line)))wrong+=line+" ";
        Check("slots open only between blocks",wrong.Length==0,"wrong "+wrong);
        string text="# New\nbody\n\n## Sub\nend";
        foreach(string newline in new[]{"\n","\r\n"})for(int slot=1;slot<=document.LineCount+1;slot++){
            var target=new TextDocument(Blocks.Replace("\n",newline));string before=target.Text;
            var plan=ChapterInsertion.Plan(target,null,slot,text,newline);
            string name="slot "+slot+(newline=="\n"?" LF":" CRLF");
            if(closed.Contains(slot)){
                if(slot!=2&&slot!=5&&slot!=16)Check(name+" is refused by the plan too",plan==null,"");
                continue;
            }
            if(plan==null){Check(name+" is planned",false,"refused");continue;}
            var edit=plan.Command.Edits[0];
            target.Replace(edit.Offset,edit.Length,edit.Text);
            var heading=target.GetLineByOffset(plan.HeadingOffset);
            var last=target.GetLineByNumber(heading.LineNumber+4);
            bool ok=plan.Command.Edits.Count==1&&edit.Length==0&&target.Text.Remove(edit.Offset,edit.Text.Length)==before&&
                target.GetText(heading)=="# New"&&target.GetText(last)=="end"&&
                (heading.PreviousLine==null||heading.PreviousLine.Length==0)&&(last.NextLine==null||last.NextLine.Length==0)&&
                HeadingStructure.Build(target,CancellationToken.None).Count==headings.Count+2&&
                (newline=="\n"?target.Text.IndexOf('\r')<0:target.Text.Replace("\r\n","").IndexOfAny(new[]{'\r','\n'})<0);
            Check(name+" adds one separated block",ok,Show(edit.Text)+" at "+edit.Offset);
        }
        Check("nearest slot follows the pointer half",OutlineReorder.NearestSlot(document,headings,2,true,number=>false)==3&&
            OutlineReorder.NearestSlot(document,headings,2,false,number=>false)==1&&
            OutlineReorder.NearestSlot(document,headings,2,true,number=>number==3)==1,"");
        var open=new TextDocument("# T\n```\ncode");headings=Prepared(open);
        Check("the end of an open fence is closed to a drop",!OutlineReorder.SlotOpen(open,headings,open.LineCount+1),"");
        Check("a chapter with an open fence is not copied",!OutlineReorder.CanCopy(open,headings,0),"");
        var inside=new TextDocument("<details>\n<summary>s</summary>\n\n# In\nx\n\n</details>\n\nafter");headings=Prepared(inside);
        Check("a chapter that crosses its details end is not copied",headings.Count==0||!OutlineReorder.CanCopy(inside,headings,0),"");
    }
    static void Lay(string name,string target,int slot,string expected){
        var document=new TextDocument(target);
        var plan=ChapterInsertion.Plan(document,null,slot,"# A\nbody","\n");
        if(plan!=null){var edit=plan.Command.Edits[0];document.Replace(edit.Offset,edit.Length,edit.Text);}
        Check(name,plan!=null&&document.Text==expected,plan==null?"refused":Show(document.Text)+" expected "+Show(expected));
        if(plan!=null)Check(name+" points at the heading",document.GetText(document.GetLineByOffset(plan.HeadingOffset))=="# A","at "+plan.HeadingOffset);
    }
    static void Layout(){
        Lay("into an empty document","",2,"# A\nbody\n");
        Lay("before the first line","# T\nx",1,"# A\nbody\n\n# T\nx");
        Lay("after an unterminated last line","# T\nx",3,"# T\nx\n\n# A\nbody");
        Lay("after a terminated last line","# T\nx\n",4,"# T\nx\n\n# A\nbody\n");
        Lay("between chapters","# T\nx\n\n# U",4,"# T\nx\n\n# A\nbody\n\n# U");
        Lay("without a blank line above","# T\nx\n# U",3,"# T\nx\n\n# A\nbody\n\n# U");
        Lay("mixed line ends follow the neighbour","# T\r\nx\n# U\r\n",3,"# T\r\nx\n\r\n# A\r\nbody\r\n\r\n# U\r\n");
        var document=new TextDocument("---\na: b\n---\n# T");
        Check("front matter stays first",ChapterInsertion.Plan(document,null,1,"# A","\n")==null&&ChapterInsertion.Plan(document,null,2,"# A","\n")==null&&
            ChapterInsertion.Plan(document,null,4,"# A","\n")!=null,"");
    }
    static void HeadingLinks(){
        var document=new TextDocument("# Intro\n\n[go](#intro)\n\n# Other\n");
        Check("a taken over heading link is noticed",!ChapterInsertion.Plan(document,null,1,"# Intro\nx","\n").KeepsHeadingLinks(document),"");
        Check("the same title below is fine",ChapterInsertion.Plan(document,null,5,"# Intro\nx","\n").KeepsHeadingLinks(document),"");
        Check("another title above is fine",ChapterInsertion.Plan(document,null,1,"# New\nx","\n").KeepsHeadingLinks(document),"");
        document=new TextDocument("# Intro\n\n```\n[go](#intro)\n```\n");
        Check("a link inside code does not count",ChapterInsertion.Plan(document,null,1,"# Intro\nx","\n").KeepsHeadingLinks(document),"");
        Taken("a definition without a space","[jump]:#intro\n\n[jump]\n",true);
        Taken("a quoted address","[go](<#intro>)\n",true);
        Taken("an HTML link","go <a href=\"#intro\">there</a>\n",true);
        Taken("a link in a table","| a | b |\n|---|---|\n| [go](#intro) | x |\n",true);
        Taken("an example in inline code","write `[go](#intro)` or `[jump]: #intro`\n",false);
        Taken("plain text in brackets","see (#intro)\n",false);
        Taken("an escaped link","\\[go](#intro)\n",false);
    }
    static void Taken(string name,string below,bool link){
        var document=new TextDocument("# Intro\n\n"+below+"\n# Other\n");
        Check("heading links: "+name,ChapterInsertion.Plan(document,null,1,"# Intro\nx","\n").KeepsHeadingLinks(document)!=link,"");
    }

    static string Fixture(string dir,string name,string text){
        string file=Path.Combine(dir,name);
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file,text,new UTF8Encoding(false));
        return file;
    }
    static void Paths(string dir){
        string home=Path.Combine(dir,"chapter-src"),image=Fixture(home,"pics\\a.png","x"),spaced=Fixture(home,"pics\\b c.png","x"),other=Fixture(home,"other.md","# sec\n");
        const string text="# A\n![a](pics/a.png) ![b](<pics/b c.png>) [o](other.md#sec) [gone](none.md) [w](https://e.example/a.png) [h](#A)\n\n![r][p]\n\n<img src=\"pics/a.png\">\n\n`![a](pics/a.png)`\n\n[p]: pics/a.png \"t\"\n";
        string body=text.TrimEnd('\n');ChapterRefusal refusal;
        var chapter=Take(text,0,home);
        Equal("the same folder keeps every address",Fit("same folder",chapter,"",Path.Combine(home,"t.md"),out refusal),body);
        Equal("another folder gets relative addresses",Fit("other folder",chapter,"",Path.Combine(dir,"chapter-dst","t.md"),out refusal),
            "# A\n![a](../chapter-src/pics/a.png) ![b](../chapter-src/pics/b%20c.png) [o](../chapter-src/other.md#sec) [gone](../chapter-src/none.md) [w](https://e.example/a.png) [h](#A)\n\n![r][p]\n\n<img src=\"../chapter-src/pics/a.png\">\n\n`![a](pics/a.png)`\n\n[p]: ../chapter-src/pics/a.png \"t\"");
        string a=MarkdownCommands.ImageReference("",image),b=MarkdownCommands.ImageReference("",spaced),o=MarkdownCommands.ImageReference("",other),gone=MarkdownCommands.ImageReference("",Path.Combine(home,"none.md"));
        Equal("an unsaved document gets full addresses",Fit("unsaved",chapter,"","",out refusal),
            "# A\n![a]("+a+") ![b]("+b+") [o]("+o+"#sec) [gone]("+gone+") [w](https://e.example/a.png) [h](#A)\n\n![r][p]\n\n<img src=\""+a+"\">\n\n`![a](pics/a.png)`\n\n[p]: "+a+" \"t\"");
        Equal("an unsaved source keeps every address",Fit("unsaved source",Take(text,0,null),"","",out refusal),body);
        Check("only a chapter with relative addresses needs its folder",chapter.DependsOnSource&&!Take(text,0,null).DependsOnSource&&Take("# A\n[gone](none.md)\n",0,home).DependsOnSource&&!Take("# A\n[w](https://e.example/a) [h](#A)\n",0,home).DependsOnSource,"");

        Fixture(home,"faq.md","# part\n");
        string away=Path.Combine(dir,"chapter-dst","t.md");
        Same("quoted addresses stay quoted",Fit("quoted",Take("# A\n[FAQ](<faq.md#getting started>) [p](<faq.md#a)b>)\n",0,home),"",away,out refusal),
            "# A\n[FAQ](<../chapter-src/faq.md#getting started>) [p](<../chapter-src/faq.md#a)b>)");
        Same("a quoted definition outside the chapter is carried",Fit("quoted definition",Take("# A\n[go][faq]\n\n# Z\n\n[faq]: <faq.md#getting started>\n",0,home),"",away,out refusal),
            "# A\n[go][faq]\n\n[faq]: <../chapter-src/faq.md#getting started>");
        Same("a pipe in a table address stays escaped",Fit("table address",Take("# A\n| a | b |\n|---|---|\n| [c](faq.md#a\\|b) | x |\n",0,home),"",away,out refusal),
            "# A\n| a | b |\n|---|---|\n| [c](../chapter-src/faq.md#a\\|b) | x |");
        var broken=ChapterPayload.Restore("# A\n[go][faq]\n",home+"\n[faq] no address");
        Check("a definition that cannot be read refuses the copy",broken.ForDocument(ChapterNames.Empty,away,false,out refusal)==null&&refusal==ChapterRefusal.Source,refusal.ToString());

        Fixture(home,"r&d.md","x");Fixture(home,"it's.md","x");Fixture(home,"caf\u00e9.md","x");
        Same("HTML links are rebased with their quotes and entities",Fit("HTML links",Take(
            "# A\nSee <a href=\"other.md\">the appendix</a>, <a class='x' href='r&amp;d.md#a&amp;b'>r</a>, <a href='it&#39;s.md'>i</a>, <a href=\"caf&eacute;.md\">c</a> and <a href=other.md#sec>more</a>\n\n"+
            "| a | b |\n|---|---|\n| <a href=\"other.md#a\\|b\">t</a> | x |\n",0,home),"",away,out refusal),
            "# A\nSee <a href=\"../chapter-src/other.md\">the appendix</a>, <a class='x' href='../chapter-src/r&amp;d.md#a&amp;b'>r</a>, <a href='../chapter-src/it&#39;s.md'>i</a>, <a href=\"../chapter-src/caf&eacute;.md\">c</a> and <a href=../chapter-src/other.md#sec>more</a>\n\n"+
            "| a | b |\n|---|---|\n| <a href=\"../chapter-src/other.md#a\\|b\">t</a> | x |");
        const string kept="# A\n`<a href=\"other.md\">x</a>` <a href=\"https://e.example/\">w</a> <a href=\"#A\">u</a> <a title=\"href=other.md\">t</a> <a href=\"other.md\">open <a href=\"other.md\" href=\"faq.md\">d</a>";
        Same("HTML that is no link to a file stays",Fit("other HTML",Take(kept,0,home),"",away,out refusal),kept);
        Same("an HTML link in a carried note is rebased",Fit("HTML link in a note",Take("# A\nsee[^1]\n\n# Z\n\n[^1]: in <a href=\"other.md\"><img src=\"pics/a.png\"></a>\n",0,home),"",away,out refusal),
            "# A\nsee[^1]\n\n[^1]: in <a href=\"../chapter-src/other.md\"><img src=\"../chapter-src/pics/a.png\"></a>");
        Check("a chapter with an HTML link or picture needs its folder",Take("# A\n<a href=\"other.md\">o</a>\n",0,home).DependsOnSource&&Take("# A\n<img src=\"a.png\">\n",0,home).DependsOnSource,"");
        Addresses(home,away);
        Pictures(home,away);
    }
    static void Moved(string name,string body,string expected,string folder,string path){
        ChapterRefusal refusal;
        Same(name,Fit(name,Take("# A\n"+body+"\n",0,folder),"",path,out refusal),"# A\n"+expected);
    }
    static void Addresses(string home,string away){
        const string offline=@"\\mdnote-offline.invalid\share\book",linked="![a](pics/a.png) [n](notes.md#x) <img src=\"pics/a.png\">";
        var watch=Stopwatch.StartNew();
        Moved("an unreachable folder still gives relative addresses",linked,"![a](../book/pics/a.png) [n](../book/notes.md#x) <img src=\"../book/pics/a.png\">",offline,@"\\mdnote-offline.invalid\share\out\t.md");
        const string full="//mdnote-offline.invalid/share/book/";
        Moved("an unreachable folder gives full addresses elsewhere",linked,"![a]("+full+"pics/a.png) [n]("+full+"notes.md#x) <img src=\""+full+"pics/a.png\">",offline,away);
        Check("copying does not wait for an unreachable folder",watch.ElapsedMilliseconds<1000,watch.ElapsedMilliseconds+" ms");
        Moved("a number sign in a picture name","![a](a#1.png) ![r][p]\n\n[p]: a#1.png","![a](../chapter-src/a#1.png) ![r][p]\n\n[p]: ../chapter-src/a#1.png",home,away);
        Moved("a definition with a heading","[go][faq]\n\n[faq]: faq.md#x","[go][faq]\n\n[faq]: ../chapter-src/faq.md#x",home,away);
        Moved("a picture with a query","![a](pics/a.png?v=2)","![a](../chapter-src/pics/a.png?v=2)",home,away);
        Moved("links to folders","[d](docs/) [up](../) [t](../chapter-dst/)","[d](../chapter-src/docs/) [up](../) [t](./)",home,away);
        Moved("links to files that are missing","[gone](none.md) [deep](../x/./y/../none.md) [bar](a%7Cb.md)","[gone](../chapter-src/none.md) [deep](../x/none.md) [bar](../chapter-src/a%7Cb.md)",home,away);
        const string kept="![a](C:/x/a.png) [w](https://e.example/a) ![d](data:image/png;base64,AAAA) [h](#A) [m](mailto:a@b.example) [s](//e.example/a)";
        Moved("addresses that are not relative stay",kept,kept,home,away);
    }
    static void Pictures(string home,string away){
        Action<string,string,int> moves=delegate(string name,string body,int skipped){HtmlMoved("HTML picture: "+name,body,skipped,home,away);};
        moves("quotes","<img src=\"@pics/a.png\"> <img src='@pics/a.png'> <img src=@pics/a.png> <img alt=\"x\" src=\"@pics/a.png\" width=\"20\"/>",0);
        moves("entity","<img src=\"@pics/r&amp;d.png\">",0);
        moves("table cell","| a | b |\n|---|---|\n| <img src=\"@pics/a.png#x\\|y\" alt=\"p\\|q\"> | x |",0);
        moves("other places","<img src=\"data:image/png;base64,AAAA\"> <img src=\"https://e.example/a.png\">",0);
        moves("addresses without a clear end","<img src=a.png/> <img src=\"a.png\" src=\"b.png\"> <img src=\"@c.png\">",2);
        moves("inside a link","<a href=\"@other.md\"><img src=\"@pics/a.png\"></a> [<img src=\"@pics/a.png\">](@other.md)",0);
        moves("picture on one line","<picture><source srcset=\"@pics/d.png 2x, https://e.example/x.png 3x, @pics/e.png\"><img src=\"@pics/a.png\"></picture>",0);
        moves("picture on several lines","<picture>\n  <source media=\"(prefers-color-scheme: dark)\" srcset=\"@pics/d.png\">\n  <img src=\"@pics/a.png\">\n</picture>",0);
        moves("picture that cannot be read exactly","<picture><source srcset=\"d.png\" srcset=\"e.png\"><img src=\"a.png\"></picture>\n\n<img src=\"@a.png\">",1);
        moves("centred on one line","<p align=\"center\"><img src=\"@pics/a.png\"></p>",0);
        moves("centred on several lines","<p align=\"center\">\n  <img src=\"pics/a.png\"\n       width=\"20\">\n  <a href=\"@other.md\"><img src=\"@pics/a.png\"></a>\n</p>",0);
        moves("HTML table","<table>\n<tr><td><img src=\"@pics/a.png\"></td>\n<td><!-- <img src=\"a.png\">\n<img src=\"a.png\"> --><code><img src=\"@a.png\"></code></td>\n<td><pre>\n<img src=\"@a.png\">\n</pre><img src=\"@b.png\"></td></tr>\n</table>",0);
        const string sample="<img src=\"a.png\">",moved="<img src=\"@a.png\">",unclear="<img src=\"a.png\" src=\"b.png\">";
        moves("comment and script","<!--\n\n"+moved+"\n\n-->\n\n"+moved+"\n\n<script>\nvar a='"+moved+"';\n</script>\n\n"+moved,0);
        moves("code","`"+sample+"` \\"+sample+" <code>"+sample+"</code> <!-- "+sample+" -->\n\n```\n"+sample+"\n```\n\n<pre>\n"+sample+"\n</pre>\n\n"+moved,0);
        moves("sample with a blank line in pre and code","<pre><code>\n"+moved+"\n\n"+moved+"\n</code></pre>\n\n"+moved,0);
        moves("sample with a blank line in pre with text","<pre>text\n"+moved+"\n\n"+moved+"\n</pre>\n\n"+moved,0);
        moves("sample with a blank line in a wrapped pre","<div><pre>\n"+moved+"\n\n"+moved+"\n</pre></div>\n\n"+moved,0);
        moves("pre in a paragraph that never closes","text <pre> "+sample+"\n\n"+moved+"\n\n<pre>\n"+sample+"\n</pre>",0);
        moves("inline code ends at a blank line","text <code> "+sample+"\n\n"+moved+" </code>",0);
        moves("picture with a blank line","<picture>\n<source srcset=\"@d.png\">\n\n"+moved+"\n</picture>",0);
        moves("unclear picture with a blank line","<picture>\n<source srcset=\"d.png\">\n\n"+unclear+"\n\n"+sample+"\n</picture>\n\n"+moved,2);
        moves("picture opened in code","<code><picture></code> "+unclear+" "+moved+" </picture>",1);
        moves("script that mentions a style","<script>\nvar s=1; // <style\n\nvar a='"+moved+"';\n</script>\n\n"+moved,0);
        moves("style that mentions a script","<style>\n/* a <script */\n\n/* "+moved+" */\n</style>\n\n"+moved,0);
        moves("comment that mentions a comment","<!--\nuse <!-- here\n\n"+moved+"\n\n-->\n\n"+moved,0);
        moves("openers inside a paragraph","text <!-- "+moved+"\n\n"+moved+"\n\ntext <script> "+moved+"\n\n"+moved,0);
        moves("links in an HTML table","<table>\n<tr><td><a href=\"@other.md\">o</a> <a class='c' href='@r&amp;d.md#x'>r</a> <a href=@other.md>u</a></td>\n<td><a href=\"https://e.example/\">w</a> <a href=\"#A\">h</a> <a href=\"a.md\" href=\"b.md\">d</a> <code><a href=\"@other.md\">s</a></code></td>\n"+
            "<td><pre><a href=\"@other.md\">p</a></pre></td></tr>\n</table>\n\n<a href=\"@other.md\">after</a> "+moved,1);
        moves("pre in a paragraph and its end in code","text <pre> here\n\n"+moved+"\n\nuse `</pre>` to close\n\n"+moved,0);
        moves("pre end in a string inside a pre","<pre>\nvar a=\"</pre>\";\n"+sample+"\n\n"+sample+"\n</pre>\n\n"+moved,0);
        moves("script name in code","<code><script></code> "+moved+"\n\n"+moved,0);
        moves("unclear tag in a picture that never closes","<picture>\n"+unclear+"\n\n"+moved,1);
        moves("nested code","<code><code>"+sample+"</code> "+moved+"</code>\n\n"+moved,0);
        moves("open pre","<pre>\n"+sample+"\n\n"+sample,0);
        const string rows="<picture>\n<source media=\"(prefers-color-scheme: dark)\" srcset=\"@d.png 1x, @e.png 2x\">\n"+moved+"\n</picture>",spread="<picture>\n\n<source srcset=\"@d.png\">\n\n"+moved+"\n\n</picture>";
        moves("GitHub picture",rows+"\n\n"+moved,0);
        moves("GitHub picture with blank lines",spread+"\n\n"+moved,0);
        moves("GitHub picture in a paragraph","<p align=\"center\">\n"+rows+"\n</p>\n\n<p>\n"+spread+"\n</p>",0);
        moves("GitHub picture in a link","<a href=\"other.md\">\n"+rows+"\n</a>\n\n<a href=\"@other.md\"><picture><source srcset=\"@d.png\">"+moved+"</picture></a>",0);
        moves("unclear GitHub picture in a paragraph","<p>\n"+moved+"\n<picture>\n<source srcset=\"d.png\" srcset=\"e.png\">\n"+sample+"\n</picture>\n"+moved+"\n</p>",1);
        moves("source outside a picture","<video><source src=\"@v.mp4\"></video>\n\n<source srcset=\"@d.png 2x\"> `<source src=\"d.png\">` \\<source src=\"d.png\"> <code><source src=\"d.png\"></code>\n\n| a | b |\n|---|---|\n| <source src=\"d.png\"> | "+moved+" |",0);
        moves("nested HTML table","<table>\n<tr><td><table>\n<tr><td>"+moved+"</td></tr>\n</table>\n</td><td><a href=\"@other.md\">o</a></td></tr>\n</table>\n\n"+moved,0);
        moves("nested HTML table on one line","<table><tr><td><table><tr><td>"+moved+"</td></tr></table></td></tr></table>\n\n"+moved,0);
        moves("picture tag on several lines in an HTML table","<table>\n<tr><td><img\n  src=\"@a.png\"\n  srcset=\"@b.png 1x,\n  @c.png 2x\"></td></tr>\n</table>",0);
        moves("picture in an HTML table","<table>\n<tr><td><picture>\n<source srcset=\"@d.png\">\n"+moved+"\n</picture></td>\n<td><picture><source srcset=\"d.png\" srcset=\"e.png\">"+sample+"</picture>"+moved+"</td></tr>\n</table>",1);
        foreach(string opener in new[]{"text <pre>","<script>","text <picture>"}){
            string many=new StringBuilder().Insert(0,opener+"\n",2000).ToString();
            Bounded("HTML picture: 2,000 lines of "+opener,many+"\n"+moved,0,home,away);
        }
        Bounded("HTML picture: 2,000 pre blocks opened in one",new StringBuilder().Insert(0,"<pre>\n",2000)+"</pre>\n\n"+moved,0,home,away);
        Bounded("HTML picture: 2,000 pictures that never close",new StringBuilder().Insert(0,"<picture>\n",2000)+unclear+"\n\n"+moved,1,home,away);
    }
    static void Bounded(string name,string body,int skipped,string home,string away){
        var watch=Stopwatch.StartNew();
        HtmlMoved(name,body,skipped,home,away);
        Check(name+" stay bounded",watch.ElapsedMilliseconds<5000,watch.ElapsedMilliseconds+" ms");
    }
    static void HtmlMoved(string name,string marked,int skipped,string home,string away){
        string before="# A\n"+marked.Replace("@",""),expected="# A\n"+marked.Replace("@","../chapter-src/");
        foreach(string newline in new[]{"\n","\r\n"}){
            string label=name+(newline.Length==1?" LF":" CRLF");ChapterRefusal refusal;
            string after=(Fit(label,Take((before+"\n").Replace("\n",newline),0,home),"",away,out refusal)??"").TrimEnd('\n');
            Same(label,after,expected);
            List<string> from=ReadTargets(before),to=ReadTargets(after);
            string awayFolder=Path.GetDirectoryName(away);int still=0;bool same=from.Count==to.Count;
            for(int i=0;same&&i<from.Count;i++){
                if(String.Equals(FullTarget(from[i],home),FullTarget(to[i],awayFolder),StringComparison.OrdinalIgnoreCase))continue;
                same=from[i]==to[i];still++;
            }
            Check(label+" shows the same files",same&&still==skipped,from.Count+" "+to.Count+" "+still+" of "+skipped);
            Same(label+" changes nothing but addresses",WithoutAddresses(after),WithoutAddresses(before));
        }
    }
    static string FullTarget(string address,string folder){
        if(address.Length==0||address[0]=='#'||address.IndexOf(':')>=0)return address;
        int end=address.IndexOfAny(new[]{'#','?'});if(end<0)end=address.Length;
        return Path.GetFullPath(Path.Combine(folder,address.Substring(0,end)))+address.Substring(end);
    }
    static List<string> ReadTargets(string text){
        var found=new List<string>();var lines=text.Split('\n');bool shown=false;
        MarkdownLivePreview.WalkBlocks(lines,0,delegate(MarkdownLivePreview.ArrayBlockLine row){
            if(row.Block.InHtmlTable){
                if(row.Before.HtmlTable==0){
                    string source=HtmlTableModel.JoinSource(lines,row.Index,row.Index+row.After.HtmlTable);
                    var model=source==null?null:HtmlTableModel.Parse(source,true);shown=model!=null;
                    if(shown)foreach(var part in model.Rows)foreach(var cell in part.Cells)foreach(var run in cell.Runs){
                        if(!String.IsNullOrEmpty(run.ImageSrc))found.Add(run.ImageSrc);
                        if(!String.IsNullOrEmpty(run.Href))found.Add(run.Href);
                    }
                }
                if(shown)return true;
            }else if(row.Block.Kind!=MarkdownLivePreview.LineBlockKind.None)return true;
            string line=lines[row.Index];
            foreach(var token in MarkdownLivePreview.InlineTokens(line,0,row.Block.InTable)){
                if(token.Kind==MarkdownLivePreview.InlineTokenKind.Link||token.Kind==MarkdownLivePreview.InlineTokenKind.Image)
                    found.Add(line.Substring(token.TargetStart,token.TargetEnd-token.TargetStart));
                if(token.Kind!=MarkdownLivePreview.InlineTokenKind.Html||token.Tag==null)continue;
                var tag=token.Tag.Name=="picture"?InlineHtml.PictureImage(InlineHtml.Parse(line),token.Tag):token.Tag;
                if(tag!=null&&(tag.Name=="img"||tag.Name=="a"))found.Add(InlineHtml.Attribute(line,tag,tag.Name=="a"?"href":"src"));
            }
            return true;
        });
        return found;
    }
    static string WithoutAddresses(string text){
        var lines=text.Split('\n');var scan=MarkdownLivePreview.ScanChapter(lines,new ReferenceTable());
        var ranges=new List<MarkdownLivePreview.ChapterDestination>(scan.Destinations);ranges.AddRange(scan.Tags);
        ranges.Sort(delegate(MarkdownLivePreview.ChapterDestination a,MarkdownLivePreview.ChapterDestination b){return a.Line!=b.Line?b.Line.CompareTo(a.Line):b.Start.CompareTo(a.Start);});
        foreach(var range in ranges)lines[range.Line]=lines[range.Line].Remove(range.Start,range.Length).Insert(range.Start,"@");
        return String.Join("\n",lines);
    }

    const string Doc="# A\ntext[^1] ![a](pics/a.png)\n\n## A2\nsub\n\n# B\nb\n\n[^1]: note\n";
    const string Other="# T\nt[^1]\n\n# U\nu\n\n[^1]: other\n";
    static string image;
    static string Copied(string suffix){return "# A\ntext[^1"+suffix+"] ![a]("+image+")\n\n## A2\nsub\n\n[^1"+suffix+"]: note";}
    static bool Has(string text,string part){return text!=null&&text.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0;}
    static string TextOf(MainWindow window){return window.ProbeSource.Document.Text;}
    static List<MainWindow> Windows(){
        var found=new List<MainWindow>();
        foreach(Window item in Application.Current.Windows){var window=item as MainWindow;if(window!=null)found.Add(window);}
        return found;
    }
    static MainWindow Added(List<MainWindow> known){
        foreach(var window in Windows())if(!known.Contains(window))return window;
        return null;
    }
    static MainWindow Open(double left){
        var window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=left,Top=40,Width=760,Height=600};
        window.Show();window.UpdateLayout();Pump();
        return window;
    }
    static void Close(MainWindow window){
        if(window==null)return;
        window.ProbeSaveQueue.Clear();
        for(int i=0;i<8;i++)window.ProbeSaveQueue.Enqueue(MainWindow.SaveChoice.Discard);
        window.ProbeMarkClean();window.Close();Pump();
    }
    static bool RaiseEscape(MainWindow window){
        var presentation=PresentationSource.FromVisual(window);
        if(presentation==null)return false;
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,presentation,0,Key.Escape) {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        window.RaiseEvent(args);
        return args.Handled;
    }
    static void Show(MainWindow target,string text,bool raw){target.ChapterProbeView(text,true,false,raw);Pump();target.ChapterProbeSettle();}
    static int Drag(MainWindow origin,Point screen,Window over){
        return origin.ChapterProbeGrab(0)?origin.ChapterProbeHover(screen,over):-2;
    }

    static void Windowed(string dir,bool clipboard){
        string home=Path.Combine(dir,"chapter-src"),file=Fixture(home,"doc.md",Doc);
        image=MarkdownCommands.ImageReference("",Fixture(home,"pics\\a.png","x"));
        MainWindow origin=null,target=null;
        try{
            origin=Open(40);target=Open(820);
            origin.LoadFile(file);origin.ProbeSetMode(false);origin.ProbeShowOutline(true);origin.ChapterProbeSettle();
            target.ProbeShowOutline(true);Pump();
            Equal("the source is open for reading",origin.ChapterProbeState,"read md clean saved live");
            Check("the window under the pointer is found",TabTransfer.AppWindowAt(origin,origin.ChapterProbeRow(0,.5))==origin,"");
            Menus(origin);
            NewDocuments(origin);
            foreach(bool raw in new[]{false,true}){OutlineDrop(origin,target,raw);BodyDrop(origin,target,raw);}
            Folds(origin,target);
            FoldedDrops(target);
            LateSlot(target);
            OutlineClicks(target);
            Refusals(origin,target);
            OwnOutline(origin);
            if(clipboard){ClipboardRoute(origin,target);LargeClipboard(origin,home);}
            else{PasteSeams(target);ShuffledPastes(target,dir);Timings(origin,target,home);}
            Same("the source text is identical after every route",origin.ChapterProbeTabText(0),Doc);
            Same("the source file is identical after every route",File.ReadAllText(file),Doc);
        }finally{Close(target);Close(origin);}
    }
    static void Menus(MainWindow origin){
        int caret=origin.ProbeSource.CaretIndex;
        Equal("menu names",origin.ChapterProbeMenu(1),origin.ChapterProbeSay("새 탭으로 복사")+"|"+origin.ChapterProbeSay("챕터 복사")+"|True");
        foreach(bool keyboard in new[]{false,true}){
            string by=keyboard?" by keyboard":" by right click";
            Equal("outline menu"+by,origin.ChapterProbeMenuEvent(false,1,keyboard),"## A2");Pump();
            origin.ChapterProbeSearch("b");
            Equal("search result menu"+by,origin.ChapterProbeMenuEvent(true,0,keyboard),"# B");Pump();
            origin.ChapterProbeSearch(null);
        }
        Check("opening the menu does not move the reader",origin.ProbeSource.CaretIndex==caret,"at "+origin.ProbeSource.CaretIndex);
    }
    static void LateSlot(MainWindow target){
        var text=new StringBuilder("# T\n\n");
        for(int i=0;i<2500;i++)text.Append("p ").Append(i).Append("\n\n");
        string before=text.ToString();
        target.ChapterProbeView(before,true,false,false);
        bool unread=!target.ChapterProbeKnown(4001);
        string placed=target.ChapterProbePlace(Take("# A\nbody\n",0,null),4001);Pump();
        var document=target.ProbeSource.Document;
        Check("a chapter lands late in a long document that was just opened",unread&&placed=="None"&&document.GetText(document.GetLineByNumber(4001))=="# A",
            "unread="+unread+" result="+placed);
        target.ProbeUndo();Pump();
        Check("the late chapter is one undo step",TextOf(target)==before,"");
    }
    static void OutlineClicks(MainWindow target){
        const string text="# Top\n\ntext\n\n> ## Quoted\n> body\n\n# Last\nx\n";
        foreach(bool edit in new[]{true,false}){
            string mode=edit?" in edit mode":" in reading mode";
            target.ChapterProbeView(text,edit,false,false);Pump();target.ChapterProbeSettle();
            Same("a quoted heading is a click although the pointer moved a little"+mode,target.ChapterProbePress(1),"click 5");
            bool capture=target.ChapterProbeCapture();
            Same("a chapter heading is still dragged"+mode+(capture?"":" (no mouse capture on this desktop)"),target.ChapterProbePress(2),capture?edit?"drag 1":"drag 8":"dropped 1");
            report.Add("INFO the simulated press was cancelled by capturing"+mode+": "+target.ChapterProbeUnpressed);
        }
    }
    static void NewDocuments(MainWindow origin){
        int tabs=origin.OpenDocumentCount;
        origin.ChapterProbeTextDefault(true);
        try{origin.ChapterProbePick(0,false);}finally{origin.ChapterProbeTextDefault(false);}
        Pump();
        Check("a new tab opens",origin.OpenDocumentCount==tabs+1,"tabs="+origin.OpenDocumentCount);
        Equal("new tab text",TextOf(origin),Copied(""));
        Equal("new tab is an edited Markdown document",origin.ChapterProbeState,"edit md dirty unsaved live");
        Check("new tab can be recovered",origin.ChapterProbeRecoverable,"");
        origin.ChapterProbeActivate(0);Pump();
        Equal("the source tab stays for reading",origin.ChapterProbeState,"read md clean saved live");

        var known=Windows();
        origin.ApplyOpenInTabs(false);
        try{
            Check("menu names a window without tabs",Has(origin.ChapterProbeMenu(0),origin.ChapterProbeSay("새 창으로 복사")+"|"),origin.ChapterProbeMenu(0));
            origin.ChapterProbePick(0,false);
        }finally{origin.ApplyOpenInTabs(true);}
        Pump();
        var opened=Added(known);
        Check("a new window opens without tabs",opened!=null&&!opened.OpensInTabs&&opened.OpenDocumentCount==1&&TextOf(opened)==Copied(""),"");
        Close(opened);

        known=Windows();
        int slot=Drag(origin,origin.ChapterProbeLine(2,.5),origin);
        Check("the own body takes no drop",slot==-1&&origin.ChapterProbeMarks=="","slot="+slot+" "+origin.ChapterProbeMarks);
        origin.ChapterProbeDrop();Pump();
        Check("released over the own body nothing opens",Windows().Count==known.Count&&!origin.ChapterProbeDragging,"");
        slot=Drag(origin,new Point(10,10),null);
        Check("outside every window the title follows the pointer",slot==0&&origin.ChapterProbeMarks=="ghost ","slot="+slot+" "+origin.ChapterProbeMarks);
        origin.ChapterProbeDrop();Pump();
        opened=Added(known);
        Check("a new window opens",opened!=null&&Windows().Count==known.Count+1&&origin.ChapterProbeMarks=="","");
        if(opened!=null){
            Equal("new window text",TextOf(opened),Copied(""));
            Equal("new window is an edited Markdown document",opened.ChapterProbeState,"edit md dirty unsaved live");
        }
        Close(opened);
    }
    static void Commit(string name,MainWindow origin,MainWindow target,string before,string after,int line){
        int depth=target.ChapterProbeUndoDepth;
        origin.ChapterProbeDrop();Pump();
        Equal(name+" text",TextOf(target),after);
        Check(name+" shows the new heading",line==0||target.CaretLineNumber()==line,"line="+target.CaretLineNumber());
        Check(name+" is one undo step",target.ChapterProbeUndoDepth==depth+1,"depth="+target.ChapterProbeUndoDepth);
        Check(name+" leaves no mark",target.ChapterProbeMarks==""&&origin.ChapterProbeMarks=="",target.ChapterProbeMarks+origin.ChapterProbeMarks);
        target.ProbeUndo();Pump();
        Same(name+" undone",TextOf(target),before);
        target.ChapterProbeSettle();
    }
    static void OutlineDrop(MainWindow origin,MainWindow target,bool raw){
        string name=(raw?"source view":"live view")+" outline drop";
        Show(target,Other,raw);
        int slot=Drag(origin,target.ChapterProbeRow(1,.2),target);
        Check(name+" marks the slot",slot==4&&target.ChapterProbeMarks=="outline "&&origin.ChapterProbeMarks=="ghost ","slot="+slot+" "+target.ChapterProbeMarks+origin.ChapterProbeMarks);
        Commit(name,origin,target,Other,"# T\nt[^1]\n\n"+Copied("-2")+"\n\n# U\nu\n\n[^1]: other\n",4);
        slot=Drag(origin,target.ChapterProbeRow(1,.8),target);
        Check(name+" after the last chapter",slot>=8,"slot="+slot);
        Commit(name+" at the end",origin,target,Other,Other+"\n"+Copied("-2")+"\n",9);
    }
    static void BodyDrop(MainWindow origin,MainWindow target,bool raw){
        const string text="# T\n\np1\np2\n\n```\ncode\n```\n\nend\n";
        string name=(raw?"source view":"live view")+" body drop";
        Show(target,text,raw);
        origin.ChapterProbeGrab(0);
        string slots="";
        foreach(double at in new[]{1.2,3.8,4.2,10.2})slots+=origin.ChapterProbeHover(target.ChapterProbeLine((int)at,at-(int)at),target)+" ";
        slots+=origin.ChapterProbeHover(target.ChapterProbeBelow(),target);
        Check(name+" snaps between paragraphs",slots=="1 5 3 10 12"&&target.ChapterProbeMarks=="body ",slots+" "+target.ChapterProbeMarks);
        int inside=origin.ChapterProbeHover(target.ChapterProbeLine(7,.5),target);
        Check(name+" refuses code",inside==-1&&target.ChapterProbeMarks==""&&origin.ChapterProbeMarks=="","slot="+inside+" "+target.ChapterProbeMarks);
        origin.ChapterProbeDrop();Pump();
        Same(name+" released on code",TextOf(target),text);
        Drag(origin,target.ChapterProbeLine(10,.2),target);
        Commit(name,origin,target,text,"# T\n\np1\np2\n\n```\ncode\n```\n\n"+Copied("")+"\n\nend\n",10);
    }
    static void Folds(MainWindow origin,MainWindow target){
        Show(target,"# T\nbody\n\n# U\nu\n",false);
        bool folded=target.ProbeHeadingFoldClick(1,true,false);Pump();
        folded&=target.ProbeHeadingFoldClick(4,true,false);Pump();
        target.ChapterProbeSettle();
        int slot=Drag(origin,target.ChapterProbeLine(1,.8),target);
        Check("a folded chapter is passed as a whole",folded&&slot==4,"folded="+folded+" slot="+slot);
        origin.ChapterProbeDrop();Pump();
        Equal("text beside a folded chapter",TextOf(target),"# T\nbody\n\n"+Copied("")+"\n\n# U\nu\n");
        Check("folds stay on their own chapters",target.ProbeLineHeadingCollapsed(2)&&!target.ProbeLineHeadingCollapsed(5)&&target.ProbeLineHeadingCollapsed(13)&&target.CaretLineNumber()==4,
            target.ProbeLineHeadingCollapsed(2)+" "+target.ProbeLineHeadingCollapsed(5)+" "+target.ProbeLineHeadingCollapsed(13)+" caret="+target.CaretLineNumber());
    }
    static string Placed(MainWindow target,ChapterPayload payload,string before){
        string placed=target.ChapterProbePlace(payload,target.ProbeLineOf(before));Pump();
        return placed;
    }
    static void Undone(MainWindow target,string name,string text,string folds){
        target.ProbeUndo();Pump();
        Check(name,TextOf(target)==text&&target.ProbeFoldedHeadings==folds,"folds="+target.ProbeFoldedHeadings+" "+(TextOf(target)==text?"":Show(TextOf(target))));
    }
    static void FoldedDrops(MainWindow target){
        string text=V290Probe.Chapters(12);
        var payload=Take("# N\nn1\n\n## N1\nn2\n",0,null);
        Show(target,text,false);
        bool ready=V290Probe.Fold(target,"# C1","# C2","# C3","# C4","# C5","# C6");
        string placed=Placed(target,payload,"# C12");int heading=target.ProbeLineOf("# N");
        Check("a chapter dropped below folded chapters is on screen",ready&&placed=="None"&&target.CaretLineNumber()==heading&&target.ProbeLineOnScreen(heading),
            "folded="+ready+" result="+placed+" caret="+target.CaretLineNumber()+" heading="+heading+" top="+target.ProbeTopLine());
        Check("the drop keeps every fold above",target.ProbeFoldedHeadings=="C1 C2 C3 C4 C5 C6",target.ProbeFoldedHeadings);
        Undone(target,"undoing the drop keeps every fold above",text,"C1 C2 C3 C4 C5 C6");

        Show(target,text,false);
        ready=V290Probe.Fold(target,"# C2","# C3","# C5");
        placed=Placed(target,payload,"# C3");
        Check("a drop beside folded chapters keeps them",ready&&placed=="None"&&target.ProbeFoldedHeadings=="C2 C3 C5","result="+placed+" folds="+target.ProbeFoldedHeadings);
        Undone(target,"undoing the drop returns the fold of the next chapter",text,"C2 C3 C5");
        target.ProbeRedo();Pump();heading=target.ProbeLineOf("# N");
        Check("redoing the drop keeps the folds and shows the chapter",target.ProbeFoldedHeadings=="C2 C3 C5"&&target.ProbeLineOnScreen(heading),
            "folds="+target.ProbeFoldedHeadings+" heading="+heading+" top="+target.ProbeTopLine());
        ready=V290Probe.Fold(target,"## N1");
        Check("a fold inside the dropped chapter",ready&&target.ProbeFoldedHeadings=="C2 N1 C3 C5",target.ProbeFoldedHeadings);
        Undone(target,"undoing the drop drops only the fold inside it",text,"C2 C3 C5");

        const string parent="# P\np\n\n## A\na\n\n## B\nb\n\n# Q\nq\n";
        foreach(string before in new[]{"## B","# Q"}){
            Show(target,parent,false);
            ready=V290Probe.Fold(target,"# P");
            placed=Placed(target,Take("## N\nn\n",0,null),before);
            Check("a drop into a folded parent before "+before+" opens it",ready&&placed=="None"&&target.ProbeFoldedHeadings==""&&target.ProbeLineOnScreen(target.ProbeLineOf("## N")),
                "folded="+ready+" result="+placed+" folds="+target.ProbeFoldedHeadings);
        }
        Show(target,parent,false);
        ready=V290Probe.Fold(target,"# P");
        placed=Placed(target,Take("# N\nn\n",0,null),"# Q");
        Check("a sibling drop below a folded parent keeps it closed",ready&&placed=="None"&&target.ProbeFoldedHeadings=="P"&&target.ProbeLineOnScreen(target.ProbeLineOf("# N")),
            "folded="+ready+" result="+placed+" folds="+target.ProbeFoldedHeadings);
    }
    static void Refused(string name,MainWindow origin,MainWindow target,Point screen,Window over){
        string before=TextOf(target);
        int slot=Drag(origin,screen,over);
        Check(name+" takes no drop",slot==-1&&target.ChapterProbeMarks==""&&origin.ChapterProbeMarks=="","slot="+slot+" "+target.ChapterProbeMarks+origin.ChapterProbeMarks);
        origin.ChapterProbeDrop();
        Same(name+" keeps its text",TextOf(target),before);
    }
    static void Refusals(MainWindow origin,MainWindow target){
        Show(target,Other,false);
        Point row=target.ChapterProbeRow(1,.2);
        foreach(string kind in new[]{"busy","composing","dialog","immersion"}){
            target.ChapterProbeGuard(kind,true);
            try{Refused("a target that is "+kind,origin,target,row,target);}finally{target.ChapterProbeGuard(kind,false);}
        }
        var other=new Window();
        try{Refused("another window of the app",origin,target,row,other);}finally{other.Close();}
        target.ChapterProbeSearch("U");
        Refused("an outline under search results",origin,target,row,target);
        target.ChapterProbeSearch(null);
        target.ChapterProbeView(Other,false,false,false);Pump();
        Refused("a target in reading mode",origin,target,target.ChapterProbeLine(1,.2),target);
        target.ChapterProbeView(Other,true,true,false);Pump();
        Refused("a TXT target",origin,target,target.ChapterProbeLine(1,.2),target);

        Show(target,Other,false);
        int slot=Drag(origin,target.ChapterProbeRow(1,.2),target);
        bool escaped=RaiseEscape(origin);
        Check("Escape cancels in both windows",slot==4&&escaped&&!origin.ChapterProbeDragging&&target.ChapterProbeMarks==""&&origin.ChapterProbeMarks=="","slot="+slot+" handled="+escaped);
        origin.ChapterProbeDrop();Pump();
        Same("nothing lands after Escape",TextOf(target),Other);

        origin.ChapterProbeFind(true);origin.ChapterProbeSettle();
        slot=Drag(origin,target.ChapterProbeRow(1,.2),target);
        escaped=RaiseEscape(origin);
        Check("with the find bar open Escape only cancels the drag",slot==4&&escaped&&!origin.ChapterProbeDragging&&origin.ChapterProbeFindOpen,"slot="+slot+" handled="+escaped+" find="+origin.ChapterProbeFindOpen);
        origin.ChapterProbeDrop();Pump();
        Same("nothing lands after Escape beside the find bar",TextOf(target),Other);
        origin.ChapterProbeFind(false);origin.ChapterProbeSettle();

        target.ChapterProbeQuiet();
        Drag(origin,target.ChapterProbeRow(1,.2),target);
        target.ProbeSource.Document.Insert(0,"x");
        origin.ChapterProbeDrop();Pump();
        Same("a target changed since the hover is left alone",TextOf(target),"x"+Other);
        Equal("the changed target says why",target.ChapterProbeNotice,target.ChapterProbeSay(ChapterRefusal.Target));

        const string linked="# A\n\n[go](#a)\n\n# U\n";
        Show(target,linked,false);target.ChapterProbeQuiet();
        slot=Drag(origin,target.ChapterProbeRow(0,.2),target);
        origin.ChapterProbeDrop();Pump();
        Same("a drop that would steal a heading link changes nothing",TextOf(target),linked);
        Check("the stolen link is explained",slot==1&&target.ChapterProbeNotice==target.ChapterProbeSay(ChapterRefusal.Links),"slot="+slot+" "+target.ChapterProbeNotice);
    }
    static void ForeignWindow(MainWindow origin,Point last){
        string text=TextOf(origin);var known=Windows();MainWindow opened=null;
        bool grabbed=origin.ChapterProbeGrab(0);
        string open=origin.ChapterProbeTrack(last);
        var cover=new HwndSource(new HwndSourceParameters("chapter-copy-cover",400,200) {WindowStyle=unchecked((int)0x90000000),ExtendedWindowStyle=0x08000088,PositionX=(int)last.X-200,PositionY=(int)last.Y-100});
        try{
            cover.RootVisual=new Border {Background=System.Windows.Media.Brushes.Gray};Pump();
            string covered=origin.ChapterProbeTrack(last);
            Check("a foreign window over the outline counts as outside",grabbed&&open=="2 outline False"&&covered=="-1 ghost True",open+" / "+covered);
            origin.ChapterProbeRelease(last);Pump();
            opened=Added(known);
            Same("released over a foreign window the source keeps its order",TextOf(origin),text);
            Check("released over a foreign window the chapter opens in a new window",opened!=null&&TextOf(opened)==Copied(""),opened==null?"none":Show(TextOf(opened)));
        }finally{cover.Dispose();origin.ChapterProbeCancel();Close(opened);}
    }
    static void OwnOutline(MainWindow origin){
        origin.ProbeSetMode(true);origin.ChapterProbeSettle();Pump();origin.ChapterProbeSettle();
        bool grabbed=origin.ChapterProbeGrab(0);
        Point last=origin.ChapterProbeRow(2,.8),body=origin.ChapterProbeLine(2,.5);
        string before=origin.ChapterProbeMove(last,true),now=origin.ChapterProbeMove(last,false);
        Check("dragging inside the own outline is still a move",grabbed&&before=="2 True False"&&now==before&&origin.ChapterProbeMarks=="outline ",before+" / "+now+" "+origin.ChapterProbeMarks);
        now=origin.ChapterProbeMove(body,false);
        Check("the own body is no move target either",now.StartsWith("-1 ",StringComparison.Ordinal)&&now.EndsWith("False",StringComparison.Ordinal),now);
        origin.ChapterProbeCancel();
        ForeignWindow(origin,last);
        origin.ProbeSetMode(false);origin.ChapterProbeSettle();
    }
    static IDataObject Clip(){
        IDataObject data;
        return ClipboardRetry.TryGetDataObject(out data)?data:new DataObject();
    }
    static void ClipboardRoute(MainWindow origin,MainWindow target){
        string chapter=Doc.Substring(0,Doc.IndexOf("# B",StringComparison.Ordinal));
        origin.ChapterProbeQuiet();
        origin.ChapterProbePick(0,true);Pump();
        var data=Clip();
        Equal("other apps get the chapter as it is",data.GetData(DataFormats.UnicodeText) as string,chapter.Replace("\n","\r\n"));
        Equal("the copied Markdown is the same range",MarkdownClipboard.Get(data),chapter);
        Check("the source folder travels along",data.GetDataPresent(ChapterPayload.Format,false),origin.ChapterProbeNotice);
        Show(target,"",false);
        target.ProbeSource.Select(0,0);target.ChapterProbePaste();Pump();
        string pasted=TextOf(target);
        Check("paste into an empty document",Has(pasted,"text[^1] ![a]("+image+")")&&Has(pasted,"\n[^1]: note"),Show(pasted));
        const string noted="t[^1]\n\n[^1]: other\n";
        Show(target,noted,false);
        target.ProbeSource.Select(noted.Length,0);target.ChapterProbePaste();Pump();
        pasted=TextOf(target);
        Check("paste beside another note",pasted.StartsWith(noted,StringComparison.Ordinal)&&Has(pasted,"text[^1-2] ![a]("+image+")")&&Has(pasted,"\n[^1-2]: note"),Show(pasted));
        target.ProbeUndo();Pump();
        Same("paste undone",TextOf(target),noted);
        const string replaced="# A\ntext[^1]\n\n[^1]: note\n";
        Show(target,replaced,false);
        target.ProbeSource.Select(0,replaced.Length);target.ChapterProbePaste();Pump();
        pasted=TextOf(target);
        Check("paste over the only definition brings it along",Has(pasted,"text[^1] ![a]("+image+")")&&Has(pasted,"\n[^1]: note"),Show(pasted));
        target.ChapterProbeView("",true,true,false);Pump();
        target.ProbeSource.Select(0,0);target.ChapterProbePaste();Pump();
        Equal("paste into TXT is the plain chapter",MarkdownClipboard.CanonicalNewlines(TextOf(target)),chapter);
    }
    static string Pasted(MainWindow target,ChapterPayload payload,string text,int caret,bool raw,bool ordinary){
        Show(target,text,raw);target.ChapterProbeQuiet();
        target.ProbeSource.Select(caret,0);target.ChapterProbePaste(payload,ordinary);Pump();
        return TextOf(target);
    }
    static string PastedOver(MainWindow target,ChapterPayload payload,string text,int start,int length,bool raw){
        Show(target,text,raw);target.ChapterProbeQuiet();
        target.ProbeSource.Select(start,length);target.ChapterProbePaste(payload,false);Pump();
        return TextOf(target);
    }
    static void Reused(string name,string pasted,string text,bool placed){
        bool landed=pasted!=text;
        Check("a note the copy shares stays whole "+name,(landed||!placed)&&ChapterNames.Scan(new TextDocument(pasted)).DefinesSame("^1","note")&&
            (!landed||Has(pasted,"see[^1]\n")||pasted.EndsWith("see[^1]",StringComparison.Ordinal)),Show(pasted));
    }
    static void PasteSeams(MainWindow target){
        var payload=Take("[^1]: note\n\n# A\nsee[^1]",0,null);
        var owned=Take("# A\nown[^7] and [r]\n\n[^7]: own\n[r]: https://example.com",0,null);
        var middle=Take("# A\nown[^7] and [r]\n\n[^7]: own\n[r]: https://example.com\n\nend",0,null);
        var plain=Take("# A\nplain\n\n# B\n",0,null);
        foreach(bool raw in new[]{false,true}){
            string view=raw?" in source view":" in live view";
            string pasted=Pasted(target,payload,"Existing paragraph\n",0,raw,false);
            Check("carried notes stay apart from the paragraph below"+view,Has(pasted,"\n[^1]: note\n")&&Has(pasted,"\nExisting paragraph\n"),Show(pasted));
            pasted=Pasted(target,payload,"Existing paragraph\nnext\n",18,raw,false);
            Check("carried notes stay apart from the next line"+view,Has(pasted,"\n[^1]: note\n")&&Has(pasted,"\nnext\n"),Show(pasted));
            foreach(bool own in new[]{false,true})foreach(string marked in new[]{"|Existing paragraph\n","Existing| paragraph\nnext\n","Existing paragraph|\nnext\n","|    indented\n","|\tindented\n",
                "- one\n- t|wo\n- three\n","1. one\n   - deep| item\n2. two\n","> quo|ted\n> more\n","[^9]: ni|ne\n","x[^9]\n\n[^9]: nine|\n    more\n","|[^9]: nine\n","| a | b |\n|---|---|\n| c| | d |\n"}){
                bool table=marked.StartsWith("| a",StringComparison.Ordinal);
                int caret=table?marked.IndexOf("c|",StringComparison.Ordinal)+1:marked.IndexOf('|');
                string text=marked.Remove(caret,1),name=(own?"own definitions pasted at ":"paste at ")+Show(marked)+view;
                pasted=Pasted(target,own?owned:payload,text,caret,raw,false);
                if(pasted==text)Check(name+" is refused with a notice",!String.IsNullOrEmpty(target.ChapterProbeNotice),"");
                else{
                    var after=ChapterNames.Scan(new TextDocument(pasted));
                    bool whole=own?after.DefinesSame("^7","own")&&after.DefinesSame("r","https://example.com"):after.DefinesSame("^1","note");
                    Check(name+" keeps every definition whole",whole&&after.Keeps(ChapterNames.Scan(new TextDocument(text))),Show(pasted));
                    target.ProbeUndo();Pump();
                    Same(name+" is undone at once",TextOf(target),text);
                }
            }
            const string crossed="abc\n\n[^1]: other\n";
            Show(target,crossed,raw);target.ProbeSource.Select(1,4);target.ChapterProbePaste(payload,false);Pump();
            pasted=TextOf(target);
            Check("a definition right after the replaced text still counts"+view,pasted==crossed||ChapterNames.Scan(new TextDocument(pasted)).DefinesSame("^1","other"),Show(pasted));
            const string reused="existing[^1]\n\n[^1]: note",replaced="old text\n[^1]: note\n";
            foreach(int caret in new[]{0,12,14,reused.Length})Reused("at "+caret+view,Pasted(target,payload,reused,caret,raw,false),reused,raw);
            Show(target,replaced,raw);target.ProbeSource.Select(0,9);target.ChapterProbePaste(payload,false);Pump();
            Reused("over the line above"+view,TextOf(target),replaced,raw);
            string between=Pasted(target,Take("# A\nsee[^1]\n\n# B\n\n[^1]: note\n",0,null),"Existing[^1]\n\n[^1]: note\n",0,raw,false);
            Check("a chapter that already ends with a blank line gets no second one"+view,between.StartsWith("# A\nsee[^1]\n\nExisting[^1]\n",StringComparison.Ordinal),Show(between));
            foreach(string text in new[]{"Existing\n\nnext\n","Existing\n\n[^1]: note\n"})foreach(int caret in new[]{0,4,9,10})
                Same("a chapter without definitions is an ordinary paste at "+caret+" of "+Show(text)+view,Pasted(target,plain,text,caret,raw,false),Pasted(target,plain,text,caret,raw,true));
            pasted=Pasted(target,Take("# A\nsee [r]\n\n[r]: https://example.com",0,null),"world\n",0,raw,false);
            Check("a link definition at the end stays apart from the text below"+view,Has(pasted,"\n[r]: https://example.com\n")&&Has(pasted,"\nworld\n"),Show(pasted));
            pasted=Pasted(target,Take("# A\ntext\n\n[u]: https://u.example\n[r]: https://a.example\n[r]: https://b.example",0,null),"Existing\n",9,raw,false);
            Check("unused and repeated definitions do not refuse the paste"+view,Has(pasted,"[u]: https://u.example\n[r]: https://a.example\n[r]: https://b.example"),Show(pasted)+" "+target.ChapterProbeNotice);
            const string same="# A\nsee [r]\n\n[r]: https://example.com\n\n# B\nb\n";
            pasted=Pasted(target,Take(same,0,null),same,same.Length,raw,false);
            Check("a link definition is pasted back into its own document"+view,pasted.StartsWith(same,StringComparison.Ordinal)&&pasted.Length>same.Length&&
                pasted.LastIndexOf("[r]: https://example.com",StringComparison.Ordinal)>same.Length,Show(pasted)+" "+target.ChapterProbeNotice);
            foreach(bool ends in new[]{true,false})foreach(string marked in new[]{"|Reference| [1]: https://a.example\n","|Note| [^1]: text\n","see\n|Note| [^1]: text\n","[^9]: nine\n|word|    rest\n","|     |[1]: https://a.example\n"}){
                int from=marked.IndexOf('|'),to=marked.LastIndexOf('|')-1;string text=marked.Replace("|","");
                pasted=PastedOver(target,ends?owned:middle,text,from,to-from,raw);
                var after=ChapterNames.Scan(new TextDocument(pasted));
                Check("replaced words before a remainder do not refuse "+(ends?"a chapter that ends with definitions: ":"a chapter with definitions inside: ")+Show(marked)+view,pasted!=text?after.DefinesSame("^7","own")&&after.DefinesSame("r","https://example.com")&&
                    (!text.StartsWith("[^9]",StringComparison.Ordinal)||after.DefinesSame("^9","nine")):!raw&&!String.IsNullOrEmpty(target.ChapterProbeNotice),Show(pasted));
            }
            const string lined="abc\n[r]: https://b.example\n[^9]: nine\n    more\nend\n";
            foreach(string part in new[]{"abc","abc\n","abc\n[r]: https://b.example","abc\n[r]: https://b.example\n"}){
                pasted=PastedOver(target,owned,lined,0,part.Length,raw);
                bool gone=part.IndexOf("[r]",StringComparison.Ordinal)>=0;var after=ChapterNames.Scan(new TextDocument(pasted));
                Check("definitions outside whole replaced lines still count: "+Show(part)+view,pasted!=lined?after.DefinesSame("^9","nine\nmore")&&after.DefinesSame("^7","own")&&
                    after.DefinesSame(gone?"r":"r-2","https://example.com")&&(gone||after.DefinesSame("r","https://b.example")):!raw&&!String.IsNullOrEmpty(target.ChapterProbeNotice),Show(pasted));
            }
            const string apart="[^1]: note\n\n    indented\n",joined="[^9]: nine\n    more\n";
            pasted=PastedOver(target,owned,apart,10,2,raw);
            var kept=ChapterNames.Scan(new TextDocument(pasted));
            Check("an indented line after a blank line does not refuse a paste over the breaks"+view,pasted!=apart&&kept.DefinesSame("^1","note")&&kept.DefinesSame("^7","own"),Show(pasted)+" "+target.ChapterProbeNotice);
            bool atCaret=Pasted(target,owned,joined,10,raw,false)==joined,overBreak=PastedOver(target,owned,joined,10,1,raw)==joined;
            Check("a paste over the break inside a note ends like a paste at its caret"+view,atCaret==overBreak,atCaret+" "+overBreak);
        }
    }
    static void ShuffledPastes(MainWindow target,string dir){
        int kept=0;string wrong="";
        for(int seed=1000;seed<1400&&wrong.Length<1500;seed++){
            var random=new Random(seed);
            string from=Generated(random,"S"),to=Generated(random,"T");
            var source=new TextDocument(from);var headings=Prepared(source);int pick=random.Next(headings.Count);
            if(!OutlineReorder.CanCopy(source,headings,pick))continue;
            var payload=ChapterPayload.Capture(source,headings[pick],Path.Combine(dir,"chapter-src"));
            var before=ChapterNames.Scan(new TextDocument(to));ChapterRefusal refusal;
            if(payload.ForDocument(before,"",true,out refusal)==null||payload.Relied==null)continue;
            int caret=random.Next(to.Length+1);bool code,endCode;
            MarkdownLivePreview.ClassifyCodeEndpoints(new TextDocument(to),caret,caret,out code,out endCode);
            if(code)continue;
            string pasted=Pasted(target,payload,to,caret,seed%2==0,false);
            if(pasted==to)continue;
            kept++;
            var after=ChapterNames.Scan(new TextDocument(pasted));
            if(!after.Keeps(before)||!after.Keeps(payload.Relied))wrong+=" "+seed+": "+Show(pasted);
            target.ProbeUndo();Pump();
            if(TextOf(target)!=to)wrong+=" "+seed+": undo";
        }
        report.Add("INFO random pastes placed: "+kept+" of 400 tries");
        Check("random pastes keep the definitions of both sides",wrong.Length==0&&kept>=60,"pasted="+kept+wrong);
    }
    static void LargeClipboard(MainWindow origin,string home){
        var text=new StringBuilder("# Big\n![a](pics/a.png)\n");
        while(text.Length<=MarkdownClipboard.MaxCopyChars)text.Append("긴 줄 ").Append(text.Length).Append('\n');
        string big=text.ToString();
        origin.LoadFile(Fixture(home,"big.md",big));Pump();
        origin.ChapterProbeQuiet();
        origin.ChapterProbePick(0,true);Pump();
        var data=Clip();
        Check("a chapter over the copy limit is copied as text",data.GetData(DataFormats.UnicodeText) as string==big.Replace("\n","\r\n")&&
            !data.GetDataPresent(MarkdownClipboard.Format)&&!data.GetDataPresent(ChapterPayload.Format,false),"");
        Equal("the skipped addresses are announced",origin.ChapterProbeNotice,origin.ChapterProbeSay("챕터가 커서 그림·링크 경로와 바깥 각주는 바꾸지 않고 복사했습니다"));
        origin.ChapterProbeActivate(0);Pump();
    }
    static bool Settled(MainWindow window){
        window.ChapterProbeSettle();
        for(var wait=Stopwatch.StartNew();!window.ChapterProbeReady&&wait.ElapsedMilliseconds<30000;Thread.Sleep(20))Pump();
        return window.ChapterProbeReady;
    }
    static string Kilobytes(string text){return Encoding.UTF8.GetByteCount(text)/1024+" KB";}
    static void Timed(string name,Stopwatch watch,bool placed,string detail,MainWindow target){
        report.Add("INFO time "+name+": "+watch.ElapsedMilliseconds+" ms"+detail+(placed?"":", NOT PLACED: "+target.ChapterProbeNotice));
    }
    static void TimedDrop(string name,MainWindow origin,MainWindow target,string file,string into){
        origin.LoadFile(file);Pump();
        Show(target,into,false);target.ChapterProbeQuiet();
        bool ready=Settled(origin)&&Settled(target);
        var document=target.ProbeSource.Document;int length=document.TextLength;
        Point at=target.ChapterProbeLine(3,.2);
        var watch=Stopwatch.StartNew();
        int slot=Drag(origin,at,target);long hover=watch.ElapsedMilliseconds;
        watch.Restart();origin.ChapterProbeDrop();watch.Stop();Pump();
        Timed(name,watch,document.TextLength>length,", first hover "+hover+" ms"+(ready?"":", outline not ready")+(slot==3?"":", slot "+slot),target);
    }
    static void Timings(MainWindow origin,MainWindow target,string home){
        const int count=2000;
        const string filler="나머지는 길이를 채우려고 이어 쓴 글이며 따로 뜻은 없습니다.";
        var chapter=new StringBuilder("# 큰 챕터\n\n");var notes=new StringBuilder("# 뒤\n\n");var big=new StringBuilder("첫 문단\n\n둘째 문단\n\n");
        for(int i=0;i<count;i++){
            chapter.Append("본문 ").Append(i).Append("번은 각주[^n").Append(i).Append("]와 [링크][r").Append(i).Append("]를 함께 씁니다. ").Append(filler).Append(i%4==3?"\n\n":"\n");
            notes.Append("[^n").Append(i).Append("]: 설명 ").Append(i).Append("\n[r").Append(i).Append("]: https://example.com/").Append(i).Append('\n');
        }
        for(int i=0,bytes=0;bytes<5*1024*1024;i++){
            string part=(i%50==0?"## 장 "+i/50+"\n\n":"")+"문단 "+i+"번. "+filler+" "+filler+" "+filler+"\n\n";
            big.Append(part);bytes+=Encoding.UTF8.GetByteCount(part);
        }
        for(int i=0;i<count;i++)big.Append("[^n").Append(i).Append("]: 다른 설명 ").Append(i).Append('\n');
        string text=chapter.ToString()+notes,into=big.ToString(),small="# 작은 챕터\n\n";
        while(Encoding.UTF8.GetByteCount(small)<2048)small+=filler+"\n\n";
        report.Add("INFO time sizes: chapter "+Kilobytes(chapter.ToString())+" with "+count+" footnotes and "+count+" reference links, target "+Kilobytes(into)+" that defines the same footnotes differently");
        TimedDrop("(d) dropping an ordinary "+Kilobytes(small)+" chapter",origin,target,Fixture(home,"timed-small.md",small+"# 뒤\n"),into);
        TimedDrop("(b) dropping the chapter",origin,target,Fixture(home,"timed-big.md",text),into);

        Show(target,into,false);Settled(target);
        var payload=Take(text,0,home);var document=target.ProbeSource.Document;int length=document.TextLength;
        target.ProbeSource.Select(document.GetLineByNumber(3).Offset,0);target.ChapterProbeQuiet();
        var watch=Stopwatch.StartNew();
        target.ChapterProbePaste(payload,false);watch.Stop();Pump();
        Timed("(c) pasting the chapter with its definitions",watch,document.TextLength>length,", carried "+payload.Definitions.Count,target);

        int tabs=origin.OpenDocumentCount;origin.ChapterProbeMenu(0);
        watch.Restart();origin.ChapterProbeClick(false);watch.Stop();Pump();
        Timed("(a) copying the chapter to a new tab",watch,origin.OpenDocumentCount==tabs+1,", new document "+Kilobytes(TextOf(origin)),origin);
        origin.ChapterProbeActivate(0);Pump();
    }
}
}
#endif
