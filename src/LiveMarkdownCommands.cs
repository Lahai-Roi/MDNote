using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Documents;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
namespace MDNote {
internal static partial class MarkdownLivePreview {
    internal static Func<Dictionary<string,string>> PasteReferenceLookup(TextDocument document,int offset,string payload,int length=0){
        if(payload.IndexOf('[')<0){
            var line=document.GetLineByOffset(offset);
            payload=document.GetText(line.Offset,line.Length);
            if(offset+length>line.EndOffset&&payload.IndexOf('[')<0){
                line=document.GetLineByOffset(offset+length);
                payload=document.GetText(line.Offset,line.Length);
            }
        }
        return CommandReferenceLookup(document,payload,allowStale:false);
    }
    internal static bool HasUnresolvedPasteReference(string text){
        return CollectInlineTokens(text,0,false,null,ParseLimit,false,delegate{return null;},true)
            .Exists(token=>token.Kind==InlineTokenKind.Reference);
    }
}
public partial class MainWindow {
    bool LiveFormat {get{return CodeMode&&!PlainText&&editing&&!documentOperationBusy&&source!=null&&source.Visibility==System.Windows.Visibility.Visible;}}
    bool CanRunFormatCommand {get{return LiveFormat&&!DocumentActionBlocked;}}
    sealed class LivePromptTarget {
        internal DocumentTab Tab;
        internal int SwitchGeneration;
        internal SourceEditor Editor;
        internal TextDocument Document;
        internal object Version;
        internal int SelectionStart;
        internal int SelectionLength;
    }
    LivePromptTarget CaptureLivePromptTarget(){
        if(!CanRunFormatCommand||activeDocument==null||source.Document==null||MultiRowRectangle())return null;
        return new LivePromptTarget {
            Tab=activeDocument,
            SwitchGeneration=tabSwitchGeneration,
            Editor=source,
            Document=source.Document,
            Version=source.Document.Version,
            SelectionStart=source.SelectionStart,
            SelectionLength=source.SelectionLength
        };
    }
    bool IsLivePromptTargetCurrent(LivePromptTarget target,bool requireUnchangedVersion){
        if(target==null||target.Tab==null||target.Editor==null||target.Document==null)return false;
        if(!CanRunFormatCommand)return false;
        if(target.SwitchGeneration!=tabSwitchGeneration)return false;
        if(!documents.Contains(target.Tab)||!Object.ReferenceEquals(target.Tab,activeDocument))return false;
        if(!Object.ReferenceEquals(target.Editor,source)||!Object.ReferenceEquals(target.Document,source.Document))return false;
        if(requireUnchangedVersion&&target.Version!=null&&!Object.ReferenceEquals(target.Version,source.Document.Version))return false;
        return !requireUnchangedVersion||(target.SelectionStart>=0&&target.SelectionLength>=0&&target.SelectionStart+target.SelectionLength<=target.Document.TextLength);
    }
    int livePromptIntent;
    void RunLivePrompt(Action<LivePromptTarget> prompt){
        if(DocumentActionBlocked)return;
        int intent=tabSelectionIntent;
        CommitCompositionForKeyboardCommand();
        var initial=CaptureLivePromptTarget();
        if(initial==null)return;
        int request=++livePromptIntent;
        RunAfterEditorComposition("format dialog",delegate{
            if(request!=livePromptIntent||!IsLivePromptTargetCurrent(initial,false))return;
            var target=CaptureLivePromptTarget();
            if(target!=null)prompt(target);
        },expectedTabIntent:intent);
    }
    bool ExecuteLiveCommandCore(TextDocument document,int selectionStart,int selectionLength,Func<TextDocument,int,int,CommandResult> command,bool explicitCommand=false,bool focusSource=true){
        try{
            FlushDocumentChanges();
            if(source.IsReadOnly)return false;
            if((selectionLength>0||explicitCommand)&&LivePreviewAttached&&livePreview!=null&&
                !livePreview.ResolveEditThrough(Math.Min(selectionStart+selectionLength,document.TextLength),MarkdownLivePreview.CommandBlockScanLimit))return false;
            CommandResult result=command(document,selectionStart,selectionLength);
            bool applied=false;
            if(result!=null){
                if(result.DisarmedProperty!=null){
                    string property=result.DisarmedProperty;
                    if(selectionLength==0&&LivePreviewAttached&&livePreview!=null&&livePreview.TryEndActiveCloseStyle(property)){
                        ApplyPendingImeStyle();UpdateTools();
                    }
                    DisarmSpanProperty(property);applied=true;
                }else applied=ApplyCommandResult(result);
            }
            if(focusSource)source.Focus();
            if(result!=null&&!String.IsNullOrEmpty(result.SteppedPast)&&LivePreviewAttached&&livePreview!=null&&source!=null&&source.SelectionLength==0){
                livePreview.NoteStyleEnded(source.CaretIndex,result.SteppedPast);
                ApplyPendingImeStyle();
                UpdateTools();
                if(ImeTrace.Enabled)ImeTrace.Write("style ended "+result.SteppedPast+" at="+source.CaretIndex);
            }
            return applied;
        }catch(Exception ex){ReportCommandFailure(ex);return false;}
    }
    bool RunLiveCommand(Func<TextDocument,int,int,CommandResult> command,bool explicitCommand=false){
        if(!CanRunFormatCommand)return false;
        if(MultiRowRectangle())return true;
        var owner=source;var document=owner.Document;
        try{RunAfterEditorComposition("format command",delegate{
            if(!CanRunFormatCommand||!Object.ReferenceEquals(owner,source)||!Object.ReferenceEquals(document,source.Document)||MultiRowRectangle())return;
            ExecuteLiveCommandCore(document,source.SelectionStart,source.SelectionLength,command,explicitCommand);
        });}catch(Exception ex){ReportCommandFailure(ex);}
        return true;
    }
    bool RunLiveCommandOnTarget(LivePromptTarget target,Func<TextDocument,int,int,CommandResult> command){
        if(!IsLivePromptTargetCurrent(target,true))return false;
        try{RunAfterEditorComposition("format prompt",delegate{
            if(!IsLivePromptTargetCurrent(target,true))return;
            ExecuteLiveCommandCore(target.Document,target.SelectionStart,target.SelectionLength,command,true);
        });}catch(Exception ex){ReportCommandFailure(ex);}
        return true;
    }
    static void ReportCommandFailure(Exception error){System.Diagnostics.Trace.TraceError("MDNote command rejected: {0}: {1}",error.GetType().Name,error.Message);}
    internal sealed class ArmedPair {
        internal string Open;
        internal string Close;
        internal string Marker;
    }
    List<ArmedPair> typingArmed;
    string typingOpen,typingClose;
    int typingAt=-1;
    int typingArmCaret=-1;
    int? parkedTypingArmSession;
    TextDocument typingDocument;
    ICSharpCode.AvalonEdit.Document.ITextSourceVersion typingVersion;
    ICSharpCode.AvalonEdit.Editing.TextArea typingCaretArea;
    EventHandler typingCaretHandler,typingTextHandler;
    SourceEditor typingTextSource;
    bool TypingStyleArmed{
        get{
            if(typingOpen==null||!LiveFormat||source==null||typingDocument==null||parkedTypingArmSession.HasValue)return false;
            if(!Object.ReferenceEquals(source.Document,typingDocument))return false;
            if(!Object.ReferenceEquals(source.Document.Version,typingVersion))return false;
            if(source.SelectionLength!=0)return false;
            return source.SelectionStart==typingAt||ClosingEdgeArmSpot();
        }
    }
    bool ClosingEdgeArmSpot(){
        if(typingOpen==null||typingArmed==null||source==null||typingDocument==null)return false;
        if(!Object.ReferenceEquals(source.Document,typingDocument))return false;
        if(!Object.ReferenceEquals(source.Document.Version,typingVersion))return false;
        if(source.SelectionLength!=0||source.CaretIndex==typingAt)return false;
        bool codeArmed=false;
        for(int i=0;i<typingArmed.Count;i++)if(typingArmed[i].Marker=="`"){codeArmed=true;break;}
        if(!codeArmed||!LivePreviewAttached||livePreview==null)return false;
        var document=source.Document;
        DocumentLine line=document.GetLineByOffset(typingAt);
        int start,end;
        if(!MarkdownLivePreview.Session.HiddenCloseRun(livePreview.Info(line),typingAt-line.Offset,out start,out end))return false;
        if(source.CaretIndex!=line.Offset+start)return false;
        return MarkdownCommands.CaretAfterClosedHighlight(document,typingAt);
    }
    void ClearTypingStyle(){typingArmed=null;typingOpen=null;typingClose=null;typingAt=-1;typingArmCaret=-1;parkedTypingArmSession=null;typingDocument=null;typingVersion=null;UnhookTypingStyleCaret();if(source!=null)source.TextArea.Caret.Refresh();}
    static string ArmedSpanProperty(string open){
        const string prefix="<span style=\"";
        if(open==null||!open.StartsWith(prefix,StringComparison.Ordinal))return null;
        int colon=open.IndexOf(':',prefix.Length);
        if(colon<0)return null;
        string name=open.Substring(prefix.Length,colon-prefix.Length).Trim();
        if(name.Equals("font-size",StringComparison.OrdinalIgnoreCase))return "font-size";
        if(name.Equals("color",StringComparison.OrdinalIgnoreCase))return "color";
        return null;
    }
    static string ArmedSpanValue(string open,string property){
        const string prefix="<span style=\"";
        if(open==null||!open.StartsWith(prefix,StringComparison.Ordinal))return null;
        int colon=open.IndexOf(':',prefix.Length);
        if(colon<0)return null;
        if(!String.Equals(open.Substring(prefix.Length,colon-prefix.Length).Trim(),property,StringComparison.OrdinalIgnoreCase))return null;
        int end=colon+1;
        while(end<open.Length&&open[end]!=';'&&open[end]!='"'&&open[end]!='\'')end++;
        return open.Substring(colon+1,end-colon-1).Trim();
    }
    static ArmedPair NewArmedPair(CommandResult result){return new ArmedPair {Open=result.TypingOpen,Close=result.TypingClose,Marker=result.TypingMarker};}
    string CombinedTypingOpen(){return CombineArmed(typingArmed,true);}
    string CombinedTypingClose(){return CombineArmed(typingArmed,false);}
    internal static string CombineArmed(List<ArmedPair> armed,bool open){
        string value="",code="";
        if(open){
            for(int i=0;i<armed.Count;i++)if(armed[i].Marker=="`")code+=armed[i].Open;else value+=armed[i].Open;
            return value+code;
        }
        for(int i=armed.Count-1;i>=0;i--)if(armed[i].Marker=="`")code+=armed[i].Close;else value+=armed[i].Close;
        return code+value;
    }
    void ArmTypingStyle(CommandResult result){
        if(result==null||result.TypingOpen==null)return;
        if(!TypingStyleArmed)ClearTypingStyle();
        if(typingArmed==null)typingArmed=new List<ArmedPair>();
        string property=ArmedSpanProperty(result.TypingOpen);
        string opposite=MarkdownLivePreview.Session.ExcludedTypingMarker(result.TypingMarker);
        if(opposite!=null)typingArmed.RemoveAll(delegate(ArmedPair pair){return pair.Marker==opposite;});
        int index=-1;
        for(int i=0;i<typingArmed.Count;i++){
            ArmedPair pair=typingArmed[i];
            if(property!=null){if(String.Equals(ArmedSpanProperty(pair.Open),property,StringComparison.Ordinal)){index=i;break;}}
            else if(String.Equals(pair.Open,result.TypingOpen,StringComparison.Ordinal)&&String.Equals(pair.Close,result.TypingClose,StringComparison.Ordinal)){index=i;break;}
        }
        if(index<0)typingArmed.Add(NewArmedPair(result));
        else if(property!=null)typingArmed[index]=NewArmedPair(result);
        else typingArmed.RemoveAt(index);
        if(typingArmed.Count==0){ClearTypingStyle();return;}
        typingOpen=CombinedTypingOpen();typingClose=CombinedTypingClose();
        typingAt=Math.Max(0,Math.Min(result.SelectionStart,source.Document.TextLength));
        typingDocument=source.Document;typingVersion=source.Document.Version;
        typingArmCaret=source.CaretIndex;parkedTypingArmSession=null;
        if(ImeTrace.Enabled)ImeTrace.Write("arm open="+typingOpen+" at="+typingAt+" caret="+source.CaretIndex);
        HookTypingStyleCaret();
        ApplyPendingImeStyle();
    }
    void ApplyPendingImeStyle(){
        if(source==null)return;
        source.PendingImeStyle=PendingImeStyleNow;
        source.TextArea.Caret.PendingEmSize=PendingTypingSize;source.TextArea.Caret.Refresh();
    }
    ImePendingStyle PendingImeStyleNow(){
        bool armed=TypingStyleArmed&&typingArmed!=null;
        string unusedEnded;
        bool hasEnded=LivePreviewAttached&&livePreview!=null&&source!=null&&livePreview.StyleEndedAt(source.CaretIndex,out unusedEnded);
        if(!armed&&!hasEnded)return null;
        var style=new ImePendingStyle();
        if(armed)for(int i=0;i<typingArmed.Count;i++){
            ArmedPair pair=typingArmed[i];
            if(pair.Marker=="**")style.Bold=true;
            else if(pair.Marker=="*")style.Italic=true;
            else if(pair.Marker=="~~")style.Strike=true;
            else if(pair.Marker=="<ins>")style.Underline=true;
            else if(pair.Marker=="==")style.Highlight=true;
            else if(pair.Marker=="`")style.Code=true;
            string color=ArmedSpanValue(pair.Open,"color");
            if(color!=null&&style.Color==null){
                try{var brush=new BrushConverter().ConvertFromString(color) as Brush;if(brush!=null){brush.Freeze();style.Color=brush;}}catch(FormatException){}catch(NotSupportedException){}
            }
        }
        style.Size=PendingTypingSize();
        if(style.Code){style.CodeFamily=MarkdownLivePreview.InlineCodeFamily;if(LivePreviewAttached)style.CodeBackground=livePreview.Colors.InlineCode;}
        if(style.Highlight&&LivePreviewAttached)style.HighlightBackground=livePreview.Colors.Highlight;
        if(hasEnded)livePreview.ApplyEndedToImeStyle(source.CaretIndex,style);
        if(!style.Bold&&!style.Italic&&!style.Strike&&!style.Underline&&!style.Highlight&&!style.Code&&style.Color==null&&style.Size<=0&&
            !style.NoBold&&!style.NoItalic&&!style.NoStrike&&!style.NoUnderline&&!style.NoHighlight&&!style.NoCode&&!style.NoColor&&!style.NoSize)return null;
        return style;
    }
    void HookTypingStyleCaret(){
        if(typingCaretHandler!=null||source==null)return;
        typingCaretArea=source.TextArea;
        typingCaretHandler=new EventHandler(TypingStyleCaretMoved);
        typingCaretArea.Caret.PositionChanged+=typingCaretHandler;
        typingTextHandler=new EventHandler(TypingStyleTextChanged);
        typingTextSource=source;
        typingTextSource.TextChanged+=typingTextHandler;
        typingTextSource.CompositionSettled+=TypingStyleCompositionSettled;
    }
    void UnhookTypingStyleCaret(){
        if(typingCaretHandler==null)return;
        if(typingCaretArea!=null)typingCaretArea.Caret.PositionChanged-=typingCaretHandler;
        if(typingTextHandler!=null&&typingTextSource!=null)typingTextSource.TextChanged-=typingTextHandler;
        if(typingTextSource!=null)typingTextSource.CompositionSettled-=TypingStyleCompositionSettled;
        typingTextSource=null;typingCaretArea=null;typingCaretHandler=null;typingTextHandler=null;
    }
    void TypingStyleCaretMoved(object sender,EventArgs e){
        if(typingOpen==null){UnhookTypingStyleCaret();return;}
        if(TypingStyleArmed){typingArmCaret=source.CaretIndex;return;}
        if(source!=null&&Object.ReferenceEquals(source,typingTextSource)&&Object.ReferenceEquals(source.Document,typingDocument)&&
           Object.ReferenceEquals(source.Document.Version,typingVersion)&&source.OwnsActiveComposition&&
           (!parkedTypingArmSession.HasValue||parkedTypingArmSession.Value==source.ImeSessionId)){
            parkedTypingArmSession=source.ImeSessionId;
        }else{
            if(ImeTrace.Enabled)ImeTrace.Write("arm cleared by caret "+typingAt+"->"+(source==null?-1:source.CaretIndex));
            ClearTypingStyle();UpdateTools();
        }
    }
    void TypingStyleTextChanged(object sender,EventArgs e){
        if(typingOpen==null){UnhookTypingStyleCaret();return;}
        if(!TypingStyleArmed){ClearTypingStyle();if(LiveFormat)UpdateTools();}
    }
    void TypingStyleCompositionSettled(){
        if(!parkedTypingArmSession.HasValue)return;
        var owner=typingTextSource;var session=parkedTypingArmSession;var version=typingVersion;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(delegate{
            if(Object.ReferenceEquals(typingTextSource,owner)&&parkedTypingArmSession==session&&
               Object.ReferenceEquals(typingVersion,version)&&owner.CanReleaseParkedComposition()){
                ClearTypingStyle();UpdateTools();
            }
        }));
    }
    double PendingTypingSize(){
        if(!TypingStyleArmed||typingArmed==null)return 0;
        for(int i=0;i<typingArmed.Count;i++){
            string size=ArmedSpanValue(typingArmed[i].Open,"font-size");
            if(size==null)continue;
            int end=0;
            while(end<size.Length&&(Char.IsDigit(size[end])||size[end]=='.'))end++;
            double value;
            if(end>0&&Double.TryParse(size.Substring(0,end),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out value))return value;
        }
        return 0;
    }
    static bool EndsTypingStyle(string text){return String.IsNullOrEmpty(text)||Char.IsWhiteSpace(text[0]);}
    internal static string ArmedCellTypingText(TextDocument document,int at,string open,string text,string close,List<MarkdownLivePreview.Cell> cells,out string tail){
        string armed;
        return TryArmedCellTypingText(document,at,open,text,close,cells,out armed,out tail)?armed:text;
    }
    internal static bool TryArmedCellTypingText(TextDocument document,int at,string open,string text,string close,List<MarkdownLivePreview.Cell> cells,out string armed,out string tail){
        tail=string.Empty;armed=text;
        if(cells==null||cells.Count==0||!MarkdownTableCommands.NeedsCellInsertGuard(document,at,0,open+text+close))return true;
        string safe;
        if(!MarkdownTableCommands.TryCellInsertText(document,at,0,open+text+close,out safe))return false;
        if(close.Length>0&&safe.EndsWith(close+"\\",StringComparison.Ordinal)&&safe.Length>=open.Length+close.Length+1){
            tail="\\";
            armed=safe.Substring(open.Length,safe.Length-open.Length-close.Length-1);
            return true;
        }
        if(safe.Length>=open.Length+close.Length&&safe.StartsWith(open,StringComparison.Ordinal)&&safe.EndsWith(close,StringComparison.Ordinal)){
            armed=safe.Substring(open.Length,safe.Length-open.Length-close.Length);
            return true;
        }
        armed=safe;
        return true;
    }
    bool WrapTypingStyle(string text){
        int placed;
        return TypingStyleArmed&&TryApplyArmedTypingStyleAt(source.SelectionStart,text,out placed)!=MarkdownLivePreview.GuardOutcome.PassThrough;
    }
    MarkdownLivePreview.GuardOutcome TryApplyArmedTypingStyleAt(int at,string text,out int placed){
        placed=at;
        if(!LiveFormat||typingOpen==null||!Object.ReferenceEquals(typingTextSource,source)||
           !Object.ReferenceEquals(typingDocument,source.Document)||!Object.ReferenceEquals(typingVersion,source.Document.Version))
            return MarkdownLivePreview.GuardOutcome.PassThrough;
        bool armed=TypingStyleArmed&&(at==typingAt||(at==source.CaretIndex&&ClosingEdgeArmSpot()));
        bool parked=parkedTypingArmSession.HasValue&&parkedTypingArmSession.Value==source.ImeSessionId&&(at==typingAt||at==typingArmCaret);
        if(!armed&&!parked)return MarkdownLivePreview.GuardOutcome.PassThrough;
        if(EndsTypingStyle(text)){ClearTypingStyle();return MarkdownLivePreview.GuardOutcome.PassThrough;}
        if(source.IsReadOnly)return MarkdownLivePreview.GuardOutcome.Refused;
        at=typingAt;
        string cellTail=string.Empty;
        if(LivePreviewAttached&&livePreview!=null){
            string lead;
            if(livePreview.BelowDrawnBlock(typingAt,text,out lead)){
                CommandResult typed=MarkdownCommands.WrapTyped(new TextDocument(),0,typingOpen,typingClose,text);
                var below=new CommandResult {SelectionStart=typingAt+lead.Length+typed.SelectionStart};
                below.Add(typingAt,0,lead+typed.Edits[0].Text);
                ClearTypingStyle();
                return ApplyArmedTypingResult(below,out placed);
            }
            string gapNewline;
            if(livePreview.TableGapMode(typingAt,out gapNewline)!=0){
                CommandResult typed=MarkdownCommands.WrapTyped(new TextDocument(),0,typingOpen,typingClose,text);
                string payload=typed.Edits[0].Text;
                int closeLength=payload.Length-typed.SelectionStart;
                if(payload!=text&&MarkdownLivePreview.PlannedLineReadsAsBlock(source.Document,source.Document.GetLineByOffset(typingAt),payload,MarkdownLivePreview.KeystrokeBlockScanLimit)){payload=text;closeLength=0;}
                var placement=MarkdownLivePreview.Session.PlanBlockPlacement(source.Document,livePreview,typingAt,0,payload,gapNewline,true,payload!=text,false);
                ClearTypingStyle();
                if(placement==null||placement.Edits.Count==0){ShowPasteStructureRefusal();source.EndTypingRun();return MarkdownLivePreview.GuardOutcome.Refused;}
                placement.SelectionStart-=closeLength;
                livePreview.KeepRuleBelow(placement,at);
                return ApplyArmedTypingResult(placement,out placed);
            }
            var cells=SourceRowCells(typingAt);
            if(cells==null&&DelimiterLineAt(at))return MarkdownLivePreview.GuardOutcome.PassThrough;
            var partial=livePreview.CommitArmedAtClosingRun(at,typingOpen,text,typingClose,out placed);
            if(partial!=MarkdownLivePreview.GuardOutcome.PassThrough){
                ClearTypingStyle();source.EndTypingRun();
                if(partial==MarkdownLivePreview.GuardOutcome.Refused)ShowPasteStructureRefusal();
                else{ApplyPendingImeStyle();UpdateTools();MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);}
                return partial;
            }
            if(!TryArmedCellTypingText(source.Document,typingAt,typingOpen,text,typingClose,cells,out text,out cellTail)){
                ClearTypingStyle();ShowPasteStructureRefusal();source.EndTypingRun();return MarkdownLivePreview.GuardOutcome.Refused;
            }
            int placedCaret;
            var version=source.Document.Version;
            var armedMarkers=new List<string>();
            if(typingArmed!=null)foreach(ArmedPair pair in typingArmed){
                string id=MarkdownLivePreview.Session.CanonicalFormatIdentity(pair.Marker);
                if(id.Length>0&&!armedMarkers.Contains(id))armedMarkers.Add(id);
            }
            string carryOpen,carryClose;
            List<string> carriedMarkers;
            bool enclosingExcluded;
            if(livePreview.CommitArmedWithCloseSpace(typingAt,typingOpen,text,typingClose,out placedCaret,out carryOpen,out carryClose,out carriedMarkers,out enclosingExcluded,cellTail,armedMarkers)){
                ClearTypingStyle();
                source.EndTypingRun();
                if(Object.ReferenceEquals(version,source.Document.Version))return MarkdownLivePreview.GuardOutcome.Refused;
                ApplyPendingImeStyle();
                UpdateTools();
                MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);
                placed=placedCaret;
                return MarkdownLivePreview.GuardOutcome.Applied;
            }
            if(enclosingExcluded){
                if(!String.IsNullOrEmpty(carryOpen))typingOpen=carryOpen+typingOpen;
                if(!String.IsNullOrEmpty(carryClose))typingClose=typingClose+carryClose;
                if(carriedMarkers!=null)foreach(string marker in carriedMarkers)if(!armedMarkers.Contains(marker))armedMarkers.Add(marker);
            }
            string exclusive=null;
            if(typingArmed!=null)foreach(ArmedPair pair in typingArmed)if(pair.Marker=="=="||pair.Marker=="`")exclusive=pair.Marker;
            CommandResult wrapped=MarkdownCommands.WrapTyped(source.Document,typingAt,typingOpen,typingClose+cellTail,text,exclusive,enclosingExcluded,enclosingExcluded?armedMarkers:null);
            ClearTypingStyle();
            if(wrapped==null)return MarkdownLivePreview.GuardOutcome.Refused;
            livePreview.KeepRuleBelow(wrapped,at);
            return ApplyArmedTypingResult(wrapped,out placed);
        }
        string exclusiveRaw=null;
        if(typingArmed!=null)foreach(ArmedPair pair in typingArmed)if(pair.Marker=="=="||pair.Marker=="`")exclusiveRaw=pair.Marker;
        CommandResult wrappedRaw=MarkdownCommands.WrapTyped(source.Document,typingAt,typingOpen,typingClose+cellTail,text,exclusiveRaw);
        ClearTypingStyle();
        if(wrappedRaw==null)return MarkdownLivePreview.GuardOutcome.Refused;
        return ApplyArmedTypingResult(wrappedRaw,out placed);
    }
    MarkdownLivePreview.GuardOutcome ApplyArmedTypingResult(CommandResult result,out int placed){
        bool applied;
        applyingTypedRun=true;
        try{applied=ApplyCommandResultCore(result,-1,0,caretTyping:source.TextArea.Selection.IsEmpty);}finally{applyingTypedRun=false;}
        source.EndTypingRun();
        placed=source.CaretIndex;
        return applied?MarkdownLivePreview.GuardOutcome.Applied:MarkdownLivePreview.GuardOutcome.Refused;
    }
    internal static List<DocumentHistory.Edit> PrepareCommandParts(TextDocument document,CommandResult result){
        var edits=result.RowEdits??result.Edits;
        var parts=new List<DocumentHistory.Edit>(edits.Count);long total=document.TextLength;
        foreach(var edit in edits){
            if(edit.Offset<0||edit.Length<0||edit.Offset>document.TextLength-edit.Length)throw new ArgumentException("Command edit outside document");
            string inserted=edit.Text??"";DocumentHistory.Edit previous=parts.Count==0?null:parts[parts.Count-1];
            if(previous!=null&&edit.Offset>previous.At)throw new ArgumentException("Command edits are not descending");
            if(previous!=null&&edit.Offset==previous.At){
                if(edit.Length!=0)throw new ArgumentException("Command replacements overlap");
                previous.Inserted=inserted+previous.Inserted;
            }else{
                if(previous!=null&&(long)edit.Offset+edit.Length>previous.At)throw new ArgumentException("Command replacements overlap");
                string original=result.Splice==null?null:result.Splice.Original(document);
                parts.Add(new DocumentHistory.Edit {At=edit.Offset,Removed=original??(edit.Length==0?"":document.GetText(edit.Offset,edit.Length)),Inserted=inserted});
            }
            total+=(long)inserted.Length-edit.Length;
            if(total<0||total>Int32.MaxValue)throw new ArgumentException("Command exceeds document limit");
        }
        parts.RemoveAll(delegate(DocumentHistory.Edit part){return part.Removed==part.Inserted;});
        if(result.RowEdits!=null)return parts;
        SeparateJoinedNewlines(document,parts);
        for(int i=1;i<parts.Count;i++)
            if(parts[i].At==parts[i-1].At||(long)parts[i].At+parts[i].Removed.Length>parts[i-1].At)throw new ArgumentException("Compound history parts overlap");
        return parts;
    }
    static void SeparateJoinedNewlines(TextDocument document,List<DocumentHistory.Edit> parts){
        var ordered=new List<DocumentHistory.Edit>(parts);ordered.Reverse();
        for(int k=ordered.Count-1;k>=0;k--){
            var part=ordered[k];
            bool adjacentBefore=k>0&&ordered[k-1].At+ordered[k-1].Removed.Length==part.At;
            if(!adjacentBefore&&part.At>0&&document.GetCharAt(part.At-1)=='\r'&&(part.At>=document.TextLength||document.GetCharAt(part.At)!='\n')){
                bool direct;
                char right=part.Inserted.Length>0?part.Inserted[0]:CharAfterPart(document,ordered,k,out direct);
                if(right=='\n'){part.At--;part.Removed="\r"+part.Removed;part.Inserted="\n"+part.Inserted;}
            }
            int last=part.Inserted.Length-1;
            if(last>=0&&part.Inserted[last]=='\r'){
                bool direct;
                char after=CharAfterPart(document,ordered,k,out direct);
                bool kept=direct&&part.Removed.Length>0&&part.Removed[part.Removed.Length-1]=='\r';
                if(after=='\n'&&!kept)part.Inserted=part.Inserted.Substring(0,last)+"\n";
            }
        }
    }
    static char CharAfterPart(TextDocument document,List<DocumentHistory.Edit> ordered,int index,out bool direct){
        int at=ordered[index].At+ordered[index].Removed.Length;
        direct=true;
        for(int j=index+1;j<ordered.Count&&ordered[j].At==at;j++){
            direct=false;
            if(ordered[j].Inserted.Length>0)return ordered[j].Inserted[0];
            at=ordered[j].At+ordered[j].Removed.Length;
        }
        return at<document.TextLength?document.GetCharAt(at):'\0';
    }
    bool applyingTypedRun;
    bool ApplyCommandResult(CommandResult result,int beforeSelectionStart=-1,int beforeSelectionLength=0){
        return ApplyCommandResultCore(result,beforeSelectionStart,beforeSelectionLength);
    }
    static bool ContainsDetailsOpener(TextDocument document,int start,int end){
        ITextSource text=document;
        while(start<end){
            int at=text.IndexOf('<',start,end-start);
            if(at<0)return false;
            DocumentLine line=document.GetLineByOffset(at);
            if(at-line.Offset<=3&&line.Length<=MarkdownLivePreview.ParseLimit){
                int tagStart;
                var tag=InlineHtml.LeadingBlockTag(document.GetText(line.Offset,line.Length),out tagStart);
                if(tag!=null&&!tag.Closing&&tag.Name=="details")return true;
            }
            start=line.EndOffset;
        }
        return false;
    }
    bool ReplaceCommandRows(TextDocument document,CommandResult result,List<DocumentHistory.Edit> parts,List<DocumentHistory.Edit> historyParts){
        SourceEdit batch=result.Edits[0];
        if(result.Splice!=null&&(searchScopeDocument!=null||(searchBuilt&&searchHost!=null&&searchHost.Visibility==System.Windows.Visibility.Visible)))
            batch=result.Splice.Clip(batch);
        DocumentLine firstLine=document.GetLineByOffset(batch.Offset);
        DocumentLine lastLine=document.GetLineByOffset(batch.Offset+batch.Length);
        bool multiLine=lastLine.LineNumber>firstLine.LineNumber;
        int foldFrom=batch.Offset==0&&batch.Length==document.TextLength?firstLine.LineNumber:firstLine.LineNumber+1;
        if(multiLine&&(HeadingFold.HasAnyInRange(document,foldFrom,lastLine.LineNumber)||
            ContainsDetailsOpener(document,batch.Offset,lastLine.EndOffset))){
            foreach(var part in result.Splice!=null?historyParts:parts)document.Replace(part.At,part.Removed.Length,part.Inserted);
            return false;
        }
        OffsetChangeMap map;
        if(result.Splice!=null)map=result.Splice.OffsetMap();
        else{
            map=new OffsetChangeMap();
            foreach(var part in parts)map.Add(new OffsetChangeMapEntry(part.At,part.Removed.Length,part.Inserted.Length));
            map.Freeze();
        }
        var marks=LineMarks.Capture(document);
        document.Replace(batch.Offset,batch.Length,new StringTextSource(batch.Text),map);
        LineMarks.Restore(document,marks);
        return multiLine;
    }
    bool ApplyCommandResultCore(CommandResult result,int beforeSelectionStart,int beforeSelectionLength,bool caretTyping=false,bool allowPastePlacement=false,DocumentHistory.ChapterMoveDescriptor chapterMove=null){
        bool typedRun=applyingTypedRun;applyingTypedRun=false;
        if(result==null||source.IsReadOnly)return false;
        if(result.Splice!=null&&!result.Splice.IsCurrent(source.Document))return false;
        if(result.TypingOpen!=null){
            if(source.SelectionLength!=0||source.SelectionStart!=result.SelectionStart)source.Select(result.SelectionStart,0);
            ArmTypingStyle(result);UpdateTools();return false;
        }
        bool keepArmed=result.Edits.Count==0&&result.SelectionLength==0&&!String.IsNullOrEmpty(result.SteppedPast)&&TypingStyleArmed&&typingArmed!=null;
        if(typingOpen!=null&&!keepArmed)ClearTypingStyle();
        var document=source.Document;int beforeCaret=source.CaretIndex,beforeStart=source.SelectionStart,beforeLength=source.SelectionLength;
        if(beforeSelectionStart<0){beforeSelectionStart=beforeStart;beforeSelectionLength=beforeLength;}
        var snapshot=document.CreateSnapshot();bool wasLoading=loading,changed=false;
        try{
            if(result.PrefixRows&&result.RowEdits==null)result.CompactRows(document);
            var parts=PrepareCommandParts(document,result);
            var historyParts=result.Splice==null||parts.Count==0?parts:result.Splice.HistoryParts(parts[0]);
            if(!caretTyping&&parts.Count>0&&LivePreviewAttached&&livePreview!=null){
                bool closed=result.Splice!=null&&result.Splice.Closed;
                var plan=closed||result.ClosedRotation?null:new List<SourceEdit>(historyParts.Count);
                int maxEnd=historyParts[0].At+historyParts[0].Removed.Length;
                if(plan!=null)foreach(var part in historyParts)plan.Add(new SourceEdit(part.At,part.Removed.Length,part.Inserted));
                if(!livePreview.ResolveEditThrough(Math.Min(maxEnd,document.TextLength),MarkdownLivePreview.CommandBlockScanLimit)){ShowPasteStructureRefusal();return false;}
                if(result.RotatedNeighbour&&!result.ClosedRotation){
                    var left=plan[1];var right=plan[0];
                    int middle=left.Offset+left.Length;
                    string moved=left.Text+document.GetText(middle,right.Offset-middle)+right.Text;
                    plan.Clear();
                    plan.Add(new SourceEdit(left.Offset,maxEnd-left.Offset,moved));
                }
                if(plan!=null&&livePreview.StructureGate(plan)){
                    CommandResult placement=null;
                    if(allowPastePlacement&&plan.Count==1&&plan[0].Text.Length>0){
                        SourceEdit edit=plan[0];
                        var row=document.GetLineByOffset(edit.Offset);
                        string newline=NewlineConverter.ForLine(document,row,documentNewline);
                        placement=MarkdownLivePreview.Session.PlanBlockPlacement(document,livePreview,edit.Offset,edit.Length,edit.Text,newline,true,false,false);
                    }
                    if(placement==null||placement.Edits.Count==0){ShowPasteStructureRefusal();return false;}
                    result=placement;
                    parts=PrepareCommandParts(document,result);
                    historyParts=parts;
                }
            }
            if(chapterPasteNames!=null&&!ChapterPasteHolds(delegate(TextDocument copy){foreach(var part in parts)copy.Replace(part.At,part.Removed.Length,part.Inserted);})){ShowPasteStructureRefusal();return false;}
            if(!typedRun)loading=true;
            int start=0,length=0;
            bool batchedRows=false;
            ReplaceViewAnchor keepView=!typedRun&&(result.RowEdits!=null||result.Splice!=null)?CaptureReplaceView(beforeCaret):null;
            if(parts.Count>0){
                changed=true;source.RunBulkUpdate(delegate{
                    if(result.KeepMarks)LineMarks.NoteRewrite(document);
                    if(result.RowEdits!=null||result.Splice!=null)batchedRows=ReplaceCommandRows(document,result,parts,historyParts);
                    else foreach(var part in parts)document.Replace(part.At,part.Removed.Length,part.Inserted);
                    start=Math.Max(0,Math.Min(result.SelectionStart,document.TextLength));
                    length=Math.Max(0,Math.Min(result.SelectionLength,document.TextLength-start));
                    if(typedRun)source.Select(start,length);
                });
            }else{
                start=Math.Max(0,Math.Min(result.SelectionStart,document.TextLength));
                length=Math.Max(0,Math.Min(result.SelectionLength,document.TextLength-start));
            }
            if(keepArmed){
                string ended=MarkdownLivePreview.Session.CanonicalFormatIdentity(result.SteppedPast);
                typingArmed.RemoveAll(pair=>MarkdownLivePreview.Session.CanonicalFormatIdentity(pair.Open,pair.Close)==ended);
                if(typingArmed.Count==0)ClearTypingStyle();
                else{
                    typingOpen=CombinedTypingOpen();typingClose=CombinedTypingClose();
                    typingAt=typingArmCaret=start;
                }
            }
            if(!typedRun)source.Select(start,length);
            if(batchedRows&&keepView!=null){
                var focusKeep=FocusSurfaceOf(source);
                if(focusKeep!=null)focusKeep.KeepViewAfterBulkEdit();
                keepView.Caret=source.CaretIndex;keepView.SelectionStart=source.SelectionStart;keepView.SelectionLength=source.SelectionLength;keepView.Version=document.Version;
                RestoreReplaceView(keepView);
            }
            if(!typedRun)History.RecordChanges(historyParts,beforeCaret,source.CaretIndex,beforeSelectionStart,beforeSelectionLength,source.SelectionStart,source.SelectionLength,chapterMove,document,result.KeepMarks);
            if(parts.Count>0){sourceSnapshotDirty=true;sourceOutlineDirty=true;}
        }catch(Exception ex){
            loading=true;
            try{if(changed)document.Text=snapshot.Text;source.Select(beforeStart,beforeLength);source.CaretIndex=beforeCaret;}catch(Exception restore){ReportCommandFailure(restore);}
            ReportCommandFailure(ex);return false;
        }finally{loading=wasLoading;}
        UpdateTitle();if(!PlainText)sourceOutlineDirty=true;RefreshOutlineAfterEdit(true);UpdateTools();
        return changed;
    }
    void ApplyPasteResult(CommandResult result,int start=-1,int length=0){
        ApplyCommandResultCore(result,start,length,allowPastePlacement:true);
    }
    void ShowPasteStructureRefusal(){ShowStatusNotice(T("이 항목은 구조에 걸려 바꿀 수 없습니다"));}
    bool LivePaste(System.Windows.IDataObject data,bool plain,string value){return LivePasteCore(data,plain,value,false);}
    bool LivePasteCore(System.Windows.IDataObject data,bool plain,string value,bool literalInsert,bool droppedBelow=false){
        int start=0,length=0,caret=0;ITextSourceVersion version=null;
        if(LivePreviewAttached&&livePreview!=null&&source!=null&&source.Document!=null){
            start=source.SelectionStart;length=source.SelectionLength;caret=source.CaretOffset;version=source.Document.Version;
        }
        try{return LivePasteAtCaret(data,plain,value,literalInsert,droppedBelow);}
        finally{
            chapterPasteNames=null;
            if(length>0&&LivePreviewAttached&&livePreview!=null&&source.SelectionLength>0&&!MultiRowRectangle()&&Object.ReferenceEquals(source.Document.Version,version)){
                string notice=statusNotice;
                livePreview.RestoreRefusedSelection(start,start+length,caret);
                if(notice!=null)KeepRefusalNotice(notice);
            }
        }
    }
    void KeepRefusalNotice(string notice){
        // A selection change clears the notice, at Background priority when it spans many rows.
        if(caretStatusQueued)Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate{if(statusNotice==null)ShowStatusNotice(notice);}));
        else if(statusNotice==null)ShowStatusNotice(notice);
    }
    bool LivePasteAtCaret(System.Windows.IDataObject data,bool plain,string value,bool literalInsert,bool droppedBelow){
        bool below=source!=null&&source.SelectionLength==0&&BelowDrawnBlock(source.SelectionStart,droppedBelow);
        if(!below&&!literalInsert&&editing&&!documentOperationBusy&&source!=null&&!source.IsReadOnly&&source.SelectionLength==0&&
            data!=null&&data.GetDataPresent("MSDEVLineSelect",false)&&PasteWholeLine(data,plain,value))return true;
        if(!LiveFormat)return false;
        int pasteStart=source.SelectionStart,pasteLength=source.SelectionLength;
        MarkdownTableCommands.BoundarySelectionPlan boundary=null;
        if(LivePreviewAttached&&livePreview!=null&&livePreview.PrepareGuardedPaste(pasteStart,pasteLength,out boundary)==MarkdownLivePreview.GuardOutcome.Refused){ShowPasteStructureRefusal();return true;}
        if(below)boundary=new MarkdownTableCommands.BoundarySelectionPlan {TargetStart=pasteStart,ReplacesLeadingTable=true,Build=delegate(string insert){
            return PlanPasteInsertion(pasteStart,livePreview.BelowBlockLead(pasteStart,insert)+insert);
        }};
        bool snappedInCell=false;
        if(pasteLength==0&&source.SelectionLength==0&&source.SelectionStart!=pasteStart){
            snappedInCell=CaretInCellText(source.Document,pasteStart);
            int at=snappedInCell?pasteStart:livePreview.InsideBlockFrame(pasteStart);
            PasteCloser closer=PasteCloserAt(at);
            if(snappedInCell?closer!=PasteCloser.Other:closer==PasteCloser.Backtick)source.Select(at,0);
        }
        if(!below&&pasteLength==0&&source.SelectionLength==0&&LivePreviewAttached&&livePreview!=null&&!String.IsNullOrEmpty(value)&&(value[0]=='\n'||value[0]=='\r')){
            int outside=livePreview.LeaveBlockFrame(source.SelectionStart,false);
            if(outside!=source.SelectionStart)source.Select(outside,0);
        }
        var document=source.Document;
        bool freshTarget=boundary!=null&&boundary.ReplacesLeadingTable;
        var context=freshTarget?new TextDocument():document;
        int start=boundary==null?source.SelectionStart:freshTarget?0:boundary.TargetStart;
        int length=boundary==null?source.SelectionLength:boundary.TargetLength;
        string ownMarkdown=MarkdownClipboard.Get(data);
        bool ownPayload=ownMarkdown!=null;
        string markdown=plain?null:ownMarkdown;
        if(markdown!=null)markdown=NormalizeLineEndings(markdown,documentNewline);
        MarkdownClipboard.PayloadKind payloadKind=MarkdownClipboard.GetKind(data);
        bool code,selectionInCode;
        bool literal=ClassifyPasteTarget(context,start,length,out code,out selectionInCode);
        if(markdown!=null&&!literal&&data.GetDataPresent(ChapterPayload.Format,false)){
            markdown=PastedChapter(data,markdown,boundary==null?start:pasteStart,boundary==null?length:pasteLength,out chapterPasteNames);
            if(markdown==null){source.Focus();return true;}
        }
        if(boundary==null&&data!=null&&!plain&&!literal&&(markdown==null||(value!=null&&String.Equals(markdown.Trim(),value.Trim(),StringComparison.Ordinal)))&&TryPasteUrlAsLinkCore(data,value,markdown!=null,selectionInCode)){source.Focus();return true;}
        if(markdown==null&&!plain&&!literal&&data!=null)markdown=ResolveRichPaste(data,value,document);
        bool structuredPayload=!plain&&markdown!=null;
        if(markdown==null&&!plain&&!literal)markdown=MarkdownClipboard.NormalizeExternal(value);
        string payload=plain?PlainPasteVisible(ownMarkdown,payloadKind,value):(markdown??value);
        if(!code&&payload!=null){
            try{
                var referenceLookup=plain?MarkdownLivePreview.PasteReferenceLookup(document,pasteStart,payload,pasteLength):null;
                if(boundary==null){
                    int planStart=start;
                    if(pasteLength==0&&length==0&&EndsWithPasteNewline(payload)&&
                        document.GetLineByOffset(start).Offset==pasteStart)planStart=pasteStart;
                    CommandResult structural=PlanClipboardContainerPaste(document,LivePreviewAttached?livePreview:null,
                        planStart,length,payload,documentNewline,plain,structuredPayload,ownPayload,payloadKind,literalInsert,referenceLookup);
                    if(structural!=null){
                        if(structural.Edits.Count!=0)ApplyPasteResult(structural,planStart,length);else ShowPasteStructureRefusal();
                        source.Focus();return true;
                    }
                }
                if(plain&&!literal)markdown=PlainPasteWithContext(context,start,length,payload,
                    ownPayload&&payloadKind==MarkdownClipboard.PayloadKind.InlineMarkdown,referenceLookup);
                else if(!literal&&!literalInsert&&IsLiteralPastePayload(ownPayload,payloadKind)&&payloadKind==MarkdownClipboard.PayloadKind.InlineMarkdown){
                    markdown=GuardLiteralPaste(context,LivePreviewAttached&&!freshTarget?livePreview:null,start,payload);
                }
            }catch(InvalidOperationException error){ReportCommandFailure(error);ShowPasteStructureRefusal();return true;}
        }
        if(boundary!=null){
            if(payload!=null){
                string insert=NormalizeLineEndings(markdown??payload,documentNewline);
                if(!plain&&!literal&&!freshTarget)insert=PlanInlinePastePayload(document,start,length,insert,structuredPayload);
                CommandResult replacement=boundary.Build(insert);
                if(replacement!=null){ApplyPasteResult(replacement,pasteStart,pasteLength);source.Focus();}
                else ShowPasteStructureRefusal();
            }
            return true;
        }
        return ApplyFinalPaste(markdown??payload,plain,literal,structuredPayload,snappedInCell,pasteStart,literalInsert);
    }
    string ResolveRichPaste(System.Windows.IDataObject data,string value,TextDocument destination=null){
        string markdown=null;
        if(data.GetDataPresent(System.Windows.DataFormats.Html)){
            string html=data.GetData(System.Windows.DataFormats.Html) as string;
            if(!String.IsNullOrEmpty(html)&&html.Length<8*1024*1024){
                softPasteLiteral=true;
                try{
                    markdown=ClipboardMarkdown(html);
                    var lookup=destination!=null&&markdown!=null&&markdown.IndexOf('[')>=0?MarkdownLivePreview.PasteReferenceLookup(destination,0,markdown):null;
                    markdown=RelaxPasteBrackets(markdown,lookup);
                }finally{softPasteLiteral=false;}
            }
        }
        if(String.IsNullOrEmpty(markdown)&&data.GetDataPresent(PasteSpreadsheetFormat,false))markdown=PasteTextTable(value);
        if(String.IsNullOrEmpty(markdown)&&data.GetDataPresent(System.Windows.DataFormats.Rtf)){
            string rtf=data.GetData(System.Windows.DataFormats.Rtf) as string;
            if(!String.IsNullOrEmpty(rtf)&&rtf.Length<8*1024*1024){
                try{
                    var imported=new System.Windows.Documents.FlowDocument {FontSize=fontSize,FontFamily=new FontFamily(family)};
                    using(var stream=new MemoryStream(System.Text.Encoding.ASCII.GetBytes(NormalizeRtfUnicode(rtf))))new System.Windows.Documents.TextRange(imported.ContentStart,imported.ContentEnd).Load(stream,System.Windows.DataFormats.Rtf);
                    NormalizePasteDocument(imported);markdown=MarkdownClipboard.NormalizeExternal(MarkdownWriter.Write(imported));
                }catch(ArgumentException){}catch(System.Windows.Markup.XamlParseException){}catch(IOException){}catch(FormatException){}
            }
        }
        return String.IsNullOrEmpty(markdown)?null:markdown;
    }
    bool ApplyFinalPaste(string markdown,bool plain,bool code,bool structuredPayload,bool snappedInCell,int pasteStart,bool literalInsert){
        if(markdown!=null)markdown=NormalizeLineEndings(markdown,documentNewline);
        if(markdown==null)return true;
        if(snappedInCell&&!code&&source.SelectionLength==0&&source.SelectionStart!=pasteStart&&PasteIsOwnSpan(markdown))source.Select(pasteStart,0);
        int start=source.SelectionStart,length=source.SelectionLength;
        int cellStart=start;
        List<MarkdownLivePreview.Cell> cells=null;
        bool cellTarget=LivePreviewAttached&&(length==0?TableDropCells(start,out cellStart,out cells):
            (cells=PasteRowCells(source.Document,start))!=null);
        if(cellTarget&&(cells==null||cells.Count==0)){ShowPasteStructureRefusal();return true;}
        if(cellStart!=start){source.Select(cellStart,0);start=cellStart;}
        bool multiline=markdown.IndexOf('\n')>=0||markdown.IndexOf('\r')>=0;
        if(!plain&&!code&&!multiline)markdown=PlanInlinePastePayload(source.Document,start,length,markdown,structuredPayload);
        if(cellTarget){
            bool cellRefused;
            CommandResult cell=PlanCellPaste(start,length,markdown,cells,out cellRefused);
            if(cell!=null){ApplyPasteResult(cell,start,length);source.Focus();return true;}
            if(cellRefused){ShowPasteStructureRefusal();source.Focus();return true;}
        }
        if(LivePreviewAttached&&!code){
            var target=source.Document.GetLineByOffset(start);
            string newline=NewlineConverter.ForLine(source.Document,target,documentNewline);
            CommandResult placement=MarkdownLivePreview.Session.PlanBlockPlacement(source.Document,livePreview,start,length,markdown,newline,true,plain||literalInsert,false);
            if(placement!=null){
                if(placement.Edits.Count==0)ShowPasteStructureRefusal();
                else ApplyPasteResult(placement,start,length);
                source.Focus();return true;
            }
        }
        int balancedSelectionStart=source.SelectionStart,balancedSelectionLength=source.SelectionLength;
        if(multiline&&LivePreviewAttached){
            var line=source.Document.GetLineByOffset(balancedSelectionStart);
            int firstRow,lastRow;
            if(balancedSelectionStart+balancedSelectionLength<=line.EndOffset&&
                !MarkdownTableCommands.LineAfterTable(source.Document,balancedSelectionStart,out firstRow,out lastRow)){
                CommandResult split=PlanInlineMultilinePaste(livePreview.Info(line),line.Offset,line.Length,
                    balancedSelectionStart-line.Offset,balancedSelectionLength,markdown,documentNewline,plain,code,null,0,
                    MarkdownLivePreview.PasteReferenceLookup(source.Document,balancedSelectionStart,markdown,balancedSelectionLength));
                if(split!=null){ApplyPasteResult(split,balancedSelectionStart,balancedSelectionLength);source.Focus();return true;}
            }
        }
        CommandResult balanced=RebalancedReplace(LivePreviewAttached?livePreview:null,balancedSelectionStart,balancedSelectionLength,markdown);
        if(balanced!=null){ApplyPasteResult(balanced,balancedSelectionStart,balancedSelectionLength);source.Focus();return true;}
        int at=source.SelectionStart;
        if(RectangleSelectionHelper.JoinsNewline(source.Document,at,source.SelectionLength,markdown)||
            LivePreviewAttached&&livePreview!=null&&livePreview.StructureGate(at,source.SelectionLength,markdown)||
            chapterPasteNames!=null&&!ChapterPasteHolds(delegate(TextDocument copy){copy.Replace(at,source.SelectionLength,markdown);}))ShowPasteStructureRefusal();
        else{source.SelectedText=markdown;source.Select(at+markdown.Length,0);}
        source.Focus();
        return true;
    }
    bool PasteWholeLine(System.Windows.IDataObject data,bool plain,string value){
        var document=source.Document;
        int caret=source.SelectionStart;
        if(!PlainText&&LivePreviewAttached&&livePreview!=null&&
            livePreview.PrepareGuardedPaste(caret,0)==MarkdownLivePreview.GuardOutcome.Refused){ShowPasteStructureRefusal();return true;}
        var target=WholeLinePasteTarget(document,caret,!PlainText);
        if(target==null){ShowPasteStructureRefusal();return true;}
        string own=PlainText?null:MarkdownClipboard.Get(data);
        var kind=MarkdownClipboard.GetKind(data);
        string rich=null;
        if(!PlainText&&!plain&&own==null&&!ClassifyPasteTarget(document,target).InsideVerbatim)
            rich=ResolveRichPaste(data,value,document);
        string text=plain?PlainPasteVisible(MarkdownClipboard.Get(data),kind,value):own??rich??value;
        if(String.IsNullOrEmpty(text))return false;
        var result=PlanWholeLinePaste(document,LivePreviewAttached?livePreview:null,caret,target,text,!PlainText,plain,own!=null,rich!=null,kind,documentNewline);
        if(result!=null){ApplyPasteResult(result,caret,0);source.Focus();}
        else if(!PlainText)ShowPasteStructureRefusal();
        return true;
    }
    internal static CommandResult PlanWholeLinePaste(TextDocument document,MarkdownLivePreview.Session session,int caret,
        string text,bool markdown,bool plain,bool ownPayload,MarkdownClipboard.PayloadKind kind,string documentNewline){
        return PlanWholeLinePaste(document,session,caret,WholeLinePasteTarget(document,caret,markdown),text,markdown,plain,ownPayload,false,kind,documentNewline);
    }
    static DocumentLine WholeLinePasteTarget(TextDocument document,int caret,bool markdown){
        var target=document.GetLineByOffset(caret);
        if(!markdown)return target;
        int first,last;
        bool truncated;
        if(MarkdownTableCommands.FindTable(document,target.Offset,out first,out last,out truncated))target=document.GetLineByNumber(first);
        return truncated?null:target;
    }
    static CommandResult PlanWholeLinePaste(TextDocument document,MarkdownLivePreview.Session session,int caret,DocumentLine target,
        string text,bool markdown,bool plain,bool ownPayload,bool richPayload,MarkdownClipboard.PayloadKind kind,string documentNewline){
        if(target==null||String.IsNullOrEmpty(text))return null;
        if(!EndsWithPasteNewline(text))text+="\n";
        string lineNewline=NewlineConverter.ForLine(document,target,documentNewline);
        CommandResult result=markdown?PlanLineStartPaste(document,session,target,text,lineNewline,plain,false,false,false,caret):null;
        if(result==null)result=markdown?PlanClipboardContainerPaste(document,session,target.Offset,0,text,documentNewline,plain,!plain&&(ownPayload||richPayload),ownPayload,kind,false)
            :PlanPasteInsertion(target.Offset,NormalizeLineEndings(text,lineNewline));
        if(result==null||result.Edits.Count==0)return null;
        if(caret!=target.Offset)MarkdownCommands.FinishSelection(result,caret,caret);
        return result;
    }
    static bool EndsWithPasteNewline(string payload){
        return payload.Length>0&&(payload[payload.Length-1]=='\n'||payload[payload.Length-1]=='\r');
    }
    static CommandResult PlanPasteInsertion(int start,string payload){
        var result=new CommandResult {SelectionStart=start+payload.Length};
        result.Add(start,0,payload);
        return result;
    }
    internal static string GuardLiteralPaste(TextDocument document,MarkdownLivePreview.Session session,int start,string payload){
        var row=document.GetLineByOffset(start);
        string before=document.GetText(row.Offset,start-row.Offset);
        return GuardContainerPasteMarkers(before,before.Length,payload,true,PasteTargetIsTable(document,session,row));
    }
    internal static string PlainPasteWithContext(TextDocument document,int offset,int length,string value,bool inlineSource=false,Func<Dictionary<string,string>> referenceLookup=null){
        if(String.IsNullOrEmpty(value))return value;
        if(referenceLookup==null)referenceLookup=MarkdownLivePreview.PasteReferenceLookup(document,offset,value,length);
        var first=document.GetLineByOffset(offset);
        int end=offset+length;
        var last=document.GetLineByOffset(end);
        string prefix=document.GetText(first.Offset,offset-first.Offset);
        string suffix=document.GetText(end,last.EndOffset-end);
        var body=AnalyzePasteBody(document,first,document.GetText(first.Offset,first.Length),offset-first.Offset);
        var block=body.Block;
        string minimal=PlainPasteLiteralAt(body,value);
        string removed=first==last?document.GetText(offset,length):"";
        if(block.InTable){
            var cells=MarkdownLivePreview.SplitCells(document.GetText(first.Offset,first.Length));
            int relStart=offset-first.Offset,relEnd=end-first.Offset,owner=MarkdownLivePreview.OwningCellAt(cells,relStart);
            string cellPrefix="",cellSuffix="";
            if(owner>=0){
                int cellStart,cellEnd;
                MarkdownLivePreview.CellBounds(cells,owner,out cellStart,out cellEnd);
                cellPrefix=document.GetText(first.Offset+cellStart,relStart-cellStart);
                if(first==last&&MarkdownLivePreview.OwningCellAt(cells,relEnd)==owner)cellSuffix=document.GetText(end,cellEnd-relEnd);
            }
            return CheckedPlainPasteLiteral(value,minimal,cellPrefix,cellSuffix,true,false,removed,referenceLookup);
        }
        string literal=CheckedPlainPasteLiteral(value,minimal,prefix,suffix,block.InTable,!block.InTable,removed,referenceLookup);
        return GuardContainerPasteMarkers(prefix,prefix.Length,literal,false,block.InTable,
            inlineSource&&block.StateKnown&&block.Before.List==null);
    }
    string PlainPasteVisible(string own,MarkdownClipboard.PayloadKind payloadKind,string value){
        if(own==null)return value;
        if(payloadKind.HasPlainText)return MarkdownClipboard.CanonicalNewlines(payloadKind.PlainText);
        if(payloadKind==MarkdownClipboard.PayloadKind.Literal)return MarkdownClipboard.CanonicalNewlines(own);
        if(payloadKind==MarkdownClipboard.PayloadKind.InlineMarkdown)return MarkdownPlainText.ConvertInline(MarkdownClipboard.CanonicalNewlines(own),T("[이미지: "));
        return MarkdownPlainText.Convert(MarkdownClipboard.CanonicalNewlines(own),T("[이미지: "));
    }
    bool TryPasteUrlAsLink(System.Windows.IDataObject data,string value,bool ownCopy){
        return TryPasteUrlAsLinkCore(data,value,ownCopy,null);
    }
    bool TryPasteUrlAsLinkCore(System.Windows.IDataObject data,string value,bool ownCopy,bool? precomputedRawCode){
        if(value==null||source==null)return false;
        if(ownCopy&&value.Trim()!=value)return false;
        int start=source.SelectionStart,length=source.SelectionLength;
        if(length<0||length>2000||!LinkPasteRules.IsSingleWebAddress(value))return false;
        string url=value.Trim();
        if(!ownCopy){
            if(data.GetDataPresent(System.Windows.DataFormats.Bitmap)||data.GetDataPresent(System.Windows.DataFormats.FileDrop)||data.GetDataPresent(System.Windows.DataFormats.Rtf))return false;
            if(data.GetDataPresent(System.Windows.DataFormats.Html)&&!LinkPasteRules.HtmlIsOnlyAddress(data.GetData(System.Windows.DataFormats.Html) as string,url))return false;
            if(length==0&&data.GetDataPresent(System.Windows.DataFormats.Html))return false;
        }
        var document=source.Document;
        var line=document.GetLineByOffset(start);
        if(start+length>line.EndOffset)return false;
        string selected=document.GetText(start,length);
        if(length>0&&(selected.Trim().Length==0||SelectionTouchesDelimiter()))return false;
        int tableFirst,tableLast;
        bool inTable=MarkdownTableCommands.FindTable(document,line.Offset,out tableFirst,out tableLast);
        if(inTable&&line.LineNumber==tableFirst+1)return false;
        if(inTable&&(url.IndexOf('|')>=0||MarkdownTableCommands.HasTablePipe(selected)))return false;
        if(line.Length>20000)return false;
        string lineText=document.GetText(line.Offset,line.Length);
        int column=start-line.Offset;
        if(!LivePreviewAttached&&(precomputedRawCode.HasValue?precomputedRawCode.Value:RawViewCodeSelection(document,start,length)))return false;
        if(length>0&&LinkPasteRules.TouchesLinkOrReference(lineText,column,column+length,inTable))return false;
        if(length==0&&LinkPasteRules.TouchesLinkOrReference(lineText,column-1,column,inTable)&&LinkPasteRules.TouchesLinkOrReference(lineText,column,column+1,inTable))return false;
        if(LinkPasteRules.CutsInlinePair(lineText,column,column+length,inTable))return false;
        if(LivePreviewAttached&&livePreview!=null){
            for(int offset=start;offset<start+length;offset++)if(livePreview.LinkAt(offset)!=null)return false;
            if(length==0&&start>0&&livePreview.LinkAt(start-1)!=null&&livePreview.LinkAt(start)!=null)return false;
        }
        CommandResult link=MarkdownCommands.InsertLink(document,start,length,url);
        if(link==null||link.Edits.Count==0)return false;
        int linkIndex=-1;
        for(int i=0;i<link.Edits.Count;i++){
            SourceEdit candidate=link.Edits[i];
            if(candidate.Offset<=line.EndOffset){linkIndex=i;break;}
        }
        if(linkIndex<0)return false;
        SourceEdit edit=link.Edits[linkIndex];
        bool clamped=length==0&&edit.Length==0&&edit.Offset>start&&edit.Offset<=line.EndOffset;
        if(!clamped&&(edit.Offset!=start||edit.Length!=length))return false;
        int after=edit.Offset+edit.Text.Length;
        for(int i=0;i<link.Edits.Count;i++){
            if(i==linkIndex)continue;
            SourceEdit other=link.Edits[i];
            if(other.Offset>=line.EndOffset)continue;
            if(other.Offset+other.Length>edit.Offset)return false;
            after+=other.Text.Length-other.Length;
        }
        link.SelectionStart=after;link.SelectionLength=0;
        ApplyPasteResult(link,start,length);
        return true;
    }
    string PlanInlinePastePayload(TextDocument document,int at,int length,string markdown,bool structured){
        if(String.IsNullOrEmpty(markdown)||markdown.IndexOfAny(new[]{'\r','\n'})>=0)return markdown;
        var row=document.GetLineByOffset(at);
        if(at+length>row.EndOffset||row.Length>MarkdownLivePreview.ParseLimit)return markdown;
        var info=LivePreviewAttached&&livePreview!=null?livePreview.Info(row):null;
        if(info==null){
            var block=MarkdownLivePreview.BlockAt(document,row,false,MarkdownLivePreview.CommandBlockScanLimit);
            if(block.BlocksStructuralEditing)return markdown;
            info=MarkdownLivePreview.ParseInlineText(document.GetText(row.Offset,row.Length),block.InTable);
        }
        return PlanInlinePastePayload(info.Text,at-row.Offset,length,info,markdown,structured,info.Table,MarkdownLivePreview.PasteReferenceLookup(document,at,markdown,length));
    }
    static string PlanInlinePastePayload(string line,int at,int length,MarkdownLivePreview.LineInfo info,string markdown,bool structured,bool table,Func<Dictionary<string,string>> referenceLookup){
        if(line==null)return markdown;
        markdown=StripEnclosingPasteStyles(markdown,info,line.Length,at,length,referenceLookup);
        return structured?MarkdownInlineSpans.RepairPastedEmphasis(line,at,at+length,markdown,table):markdown;
    }
    static string StripEnclosingPasteStyles(string head,MarkdownLivePreview.LineInfo info,int lineLength,int relative,int length,Func<Dictionary<string,string>> referenceLookup=null){
        if(head.IndexOfAny(new char[]{'*','_','~','=','<'})<0||!CanBalancePaste(info,lineLength,true))return head;
        var spans=MarkdownInlineSpans.Build(info,info.Text);
        var enclosing=MarkdownInlineSpans.PasteSplitSpans(spans,relative,relative+length);
        return MarkdownInlineSpans.NormalizePastedInlineLine(StripPastedPairs(head,PasteStyleKeys(enclosing),referenceLookup),enclosing);
    }
    internal static bool IsLiteralPastePayload(bool ownPayload,MarkdownClipboard.PayloadKind payloadKind,bool unstructuredExternalText=false){
        return ownPayload?(payloadKind==MarkdownClipboard.PayloadKind.Literal||payloadKind==MarkdownClipboard.PayloadKind.InlineMarkdown):unstructuredExternalText;
    }
    internal static bool ListPasteAllowed(string payload,bool structuredPayload,bool ownPayload,MarkdownClipboard.PayloadKind payloadKind,bool literalInsert){
        if(literalInsert||String.IsNullOrEmpty(payload))return false;
        if(ownPayload)return payloadKind.StartsWithList;
        if(structuredPayload)return true;
        int end=payload.Length;
        while(end>0&&(payload[end-1]=='\r'||payload[end-1]=='\n'))end--;
        int firstBreak=payload.IndexOfAny(new[]{'\r','\n'});
        if(firstBreak<0||firstBreak>=end)return false;
        string first=payload.Substring(0,firstBreak);
        var body=AnalyzePasteBody(first,-1);
        MarkdownLivePreview.ListPrefix nested;
        return !body.Listed||!body.List.Ordered||!MarkdownLivePreview.ReadList(first,body.List.Body,out nested)||!nested.Ordered;
    }
    internal static CommandResult PlanClipboardContainerPaste(TextDocument document,MarkdownLivePreview.Session session,
        int start,int length,string payload,string newline,bool plain,bool structuredPayload,bool ownPayload,MarkdownClipboard.PayloadKind kind,bool literalInsert,Func<Dictionary<string,string>> referenceLookup=null){
        bool listAllowed=ListPasteAllowed(payload,structuredPayload,ownPayload,kind,literalInsert);
        bool literalBody=!literalInsert&&IsLiteralPastePayload(ownPayload,kind,!structuredPayload&&!listAllowed);
        bool rawPayload=literalInsert||(ownPayload?kind==MarkdownClipboard.PayloadKind.Literal:!structuredPayload&&!listAllowed);
        return PlanContainerPaste(document,session,start,length,payload,newline,plain,listAllowed,literalBody,structuredPayload,rawPayload,referenceLookup);
    }
    static CommandResult PlanLineStartPaste(TextDocument document,MarkdownLivePreview.Session session,DocumentLine row,
        string payload,string newline,bool plain,bool listAllowed,bool literalPayload,bool rawPayload,int wholeLineCaret=-1,Func<Dictionary<string,string>> referenceLookup=null){
        var block=ClassifyPasteTarget(document,row);
        bool opens=block.OpensVerbatim;
        if(wholeLineCaret>=0){
            if(block.StateKnown&&block.IsFenceCloser&&wholeLineCaret==row.Offset)
                return PlanPasteInsertion(row.Offset,NormalizeLineEndings(payload,newline));
            if(opens&&wholeLineCaret!=row.Offset&&(block.IsFenceLine||session!=null&&block.InHtmlTable))
                return new CommandResult {SelectionStart=row.Offset};
            return null;
        }
        if(!block.StateKnown||block.IsFenceCloser||row.LineNumber==1&&block.InFrontMatter||session!=null&&block.InHtmlTable&&!opens)
            return new CommandResult {SelectionStart=row.Offset};
        if(block.InTable&&block.TableFirstLine!=row.LineNumber)return null;
        if(block.InsideVerbatim||block.Before.HtmlDepth>0)
            return PlanPasteInsertion(row.Offset,NormalizeLineEndings(payload,newline));
        if(plain)payload=GuardContainerPasteMarkers("",0,CheckedPlainPasteLiteral(payload,SoftLiteral(payload),"","",false,true,null,referenceLookup),true);
        else if(literalPayload&&!rawPayload)payload=GuardContainerPasteMarkers("",0,payload,true);
        payload=NormalizeLineEndings(payload,newline);
        var result=MarkdownLivePreview.Session.PlanBlockPlacement(document,session,row.Offset,0,payload,newline,false,false,true);
        if(result==null||result.Edits.Count==0)return result;
        if(listAllowed&&!literalPayload&&!rawPayload&&!MarkdownStructuralInput.IsListRunBoundary(block)){
            string text=document.GetText(row.Offset,row.Length);
            var quote=MarkdownLivePreview.QuoteMarkers(text);
            MarkdownLivePreview.ListPrefix list;
            if(MarkdownLivePreview.ReadList(text,quote.BodyStart,out list)&&list.Ordered)
                MarkdownStructuralInput.RenumberAfterPaste(document,result,text.Substring(0,list.Body),-1,-1,true);
        }
        return result;
    }
    static void SelectPastedTextEnd(CommandResult result,int start){
        foreach(SourceEdit edit in result.Edits)if(edit.Offset==start&&edit.Length==0){
            int end=edit.Text.Length;
            while(end>0&&(edit.Text[end-1]=='\r'||edit.Text[end-1]=='\n'))end--;
            result.SelectionStart=start+end;
            return;
        }
    }
    internal static CommandResult PlanContainerPaste(TextDocument document,MarkdownLivePreview.Session session,
        int start,int length,string payload,string newline,bool plain,bool listPasteAllowed,bool literalPayload,bool structuredPayload=false,bool rawPayload=false,Func<Dictionary<string,string>> referenceLookup=null){
        if(document==null||start<0||length<0||start>document.TextLength-length||String.IsNullOrEmpty(payload))return null;
        if(session!=null&&(session.Options==null||session.Options.Busy))return null;
        if(referenceLookup==null&&(plain||payload.IndexOf('[')>=0))referenceLookup=MarkdownLivePreview.PasteReferenceLookup(document,start,payload,length);
        string breakText=String.IsNullOrEmpty(newline)?"\n":newline;
        bool multiline=payload.IndexOfAny(new[]{'\r','\n'})>=0;
        var first=document.GetLineByOffset(start);
        bool completePayload=EndsWithPasteNewline(payload);
        if(start==first.Offset&&length==0&&(completePayload||ClassifyPasteTarget(document,first).OpensVerbatim)){
            string lineNewline=NewlineConverter.ForLine(document,first,breakText);
            CommandResult completeLines=PlanLineStartPaste(document,session,first,completePayload?payload:payload+lineNewline,lineNewline,plain,listPasteAllowed,literalPayload,rawPayload,referenceLookup:referenceLookup);
            if(completeLines!=null&&!completePayload)SelectPastedTextEnd(completeLines,start);
            if(completeLines!=null)return completeLines;
        }
        int end=start+length;
        bool across=end>first.EndOffset;
        int protectedEnd=across&&session!=null?session.ProtectedPasteSelectionEnd(start,end):end;
        var last=document.GetLineByOffset(protectedEnd);
        string firstText=document.GetText(first.Offset,first.Length);
        string lastText=first==last?firstText:document.GetText(last.Offset,last.Length);
        var firstBody=AnalyzePasteBody(document,first,firstText);
        var lastBody=first==last?firstBody:AnalyzePasteBody(document,last,lastText);
        if(!plain&&!rawPayload&&!firstBody.Container&&!lastBody.Container){
            string placementNewline=NewlineConverter.ForLine(document,first,breakText);
            var placement=MarkdownLivePreview.Session.PlanBlockPlacement(document,session,start,protectedEnd-start,
                NormalizeLineEndings(payload,placementNewline),placementNewline,false,false,false);
            if(placement!=null)return placement;
        }
        if(!firstBody.Container&&!lastBody.Container&&!(across&&multiline&&(plain||protectedEnd!=end)))return null;
        if(firstBody.Block.BlocksStructuralEditing||firstBody.Block.InTable||PasteTargetIsTable(document,session,first))return null;
        DocumentLine boundary=null;
        if(multiline&&last!=first&&end==last.Offset&&lastBody.Container){
            boundary=last;
            last=last.PreviousLine;
            lastText=first==last?firstText:document.GetText(last.Offset,last.Length);
            lastBody=first==last?firstBody:AnalyzePasteBody(document,last,lastText);
            protectedEnd=last.EndOffset;
        }
        if(last!=first&&(lastBody.Block.BlocksStructuralEditing||lastBody.Block.InTable||PasteTargetIsTable(document,session,last)))return null;
        if(protectedEnd<start||start>first.EndOffset||protectedEnd>last.EndOffset)return null;
        int left=start-first.Offset,right=protectedEnd-last.Offset;
        string line=length==0?firstText:firstText.Substring(0,left)+lastText.Substring(right);
        bool guarded=protectedEnd>start&&session!=null&&session.Options.HideMarkers;
        var info=session==null?null:length==0||guarded?session.Info(first):MarkdownLivePreview.ParseCommandInlineText(document,line);
        string orderedPrefix;
        CommandResult paste=PlanPasteAtCaret(line,left,info,NormalizeLineEndings(payload,breakText),breakText,
            plain,listPasteAllowed,literalPayload,structuredPayload,session,referenceLookup,out orderedPrefix,
            first,last,guarded?protectedEnd-start:0);
        if(paste==null)return null;
        SourceEdit edit=paste.Edits[0];
        var result=new CommandResult {SelectionStart=first.Offset+paste.SelectionStart};
        bool replaceBoundaryDelimiter=false;
        if(length==0)result.Add(first.Offset+edit.Offset,edit.Length,edit.Text);
        else{
            string updated=line.Remove(edit.Offset,edit.Length).Insert(edit.Offset,edit.Text);
            if(boundary!=null&&updated.EndsWith(breakText,StringComparison.Ordinal)){
                int stop=updated.Length-breakText.Length;
                if(paste.SelectionStart>stop)result.SelectionStart=first.Offset+stop+breakText.Length;
                replaceBoundaryDelimiter=document.GetText(last.EndOffset,last.DelimiterLength)!=breakText;
                updated=updated.Substring(0,stop);
            }
            int head=0,tail=0;
            int headMax=Math.Min(left,edit.Offset);
            while(head<headMax&&head<updated.Length&&firstText[head]==updated[head])head++;
            int tailMax=lastText.Length-right;
            while(tail<tailMax&&tail<updated.Length-head&&lastText[lastText.Length-1-tail]==updated[updated.Length-1-tail])tail++;
            result.Add(first.Offset+head,last.EndOffset-first.Offset-head-tail,updated.Substring(head,updated.Length-head-tail));
        }
        SourceEdit primary=result.Edits[0];
        if(orderedPrefix!=null)MarkdownStructuralInput.RenumberAfterPaste(document,result,orderedPrefix,start,protectedEnd);
        if(replaceBoundaryDelimiter){
            result.Add(last.EndOffset,last.DelimiterLength,breakText);
            result.SortEdits();
        }
        if(!MarkdownLivePreview.Session.PlacementKeepsShape(document,session,result.Edits,primary)){
            string placementNewline=NewlineConverter.ForLine(document,document.GetLineByOffset(primary.Offset),breakText);
            var placement=MarkdownLivePreview.Session.PlanBlockPlacement(document,session,primary.Offset,primary.Length,
                primary.Text,placementNewline,false,plain||rawPayload,false);
            return placement??new CommandResult {SelectionStart=start,SelectionLength=length};
        }
        return result;
    }
    static bool PasteTargetIsTable(TextDocument document,MarkdownLivePreview.Session session,DocumentLine line){
        var info=session==null?null:session.Info(line);
        if(info!=null)return info.Table;
        int first,last;
        return MarkdownTableCommands.FindTable(document,line.Offset,out first,out last);
    }
    static CommandResult PlanPasteAtCaret(string line,int column,MarkdownLivePreview.LineInfo info,
        string payload,string newline,bool plain,bool listPasteAllowed,bool literalPayload,bool structuredPayload,MarkdownLivePreview.Session session,
        Func<Dictionary<string,string>> referenceLookup,out string orderedPrefix,DocumentLine first,DocumentLine last,int selectionLength){
        CommandResult block=PlanListBlockAtCaret(line,column,payload,newline,plain,listPasteAllowed,referenceLookup,out orderedPrefix);
        if(block!=null)return block;
        int nextNumber;
        string prefix=MarkdownStructuralInput.PasteContinuationPrefix(line,column,out nextNumber);
        orderedPrefix=nextNumber>0?prefix:null;
        if(plain)payload=LiteralizeContainerPaste(line,column,payload,newline,prefix,listPasteAllowed,referenceLookup);
        else if(literalPayload)payload=GuardContainerPasteMarkers(line,column,payload,true);
        if(selectionLength>0&&!CanBalancePaste(info,first.Length,false))return null;
        if(payload.IndexOfAny(new[]{'\r','\n'})>=0){
            if(CanBalancePaste(info,selectionLength>0?first.Length:line.Length,false)){
                var spans=MarkdownInlineSpans.Build(info,info.Text);
                string original=info.Text;
                int to=column+selectionLength;
                if(selectionLength>0&&last!=first){
                    var tail=session.Info(last);
                    if(!CanBalancePaste(tail,last.Length,false))return null;
                    spans=MarkdownInlineSpans.Join(spans,MarkdownInlineSpans.Build(tail,tail.Text),first.Length);
                    original+=tail.Text;
                    to-=last.Offset-first.EndOffset;
                }
                var split=PlanSpanBalancedPaste(spans,original,0,column,to-column,payload,newline,plain,false,prefix,nextNumber,referenceLookup);
                if(split!=null){
                    if(selectionLength==0)return split;
                    var change=split.Edits[0];
                    string updated=original.Remove(change.Offset,change.Length).Insert(change.Offset,change.Text);
                    return MarkdownInlineSpans.PlanMinimalRepair(line,line,line.Length,updated,split.SelectionStart);
                }
            }
            payload=ContinuePastedLines(payload,prefix,newline,column<line.Length,nextNumber,PastedListContent(line),false,line.Substring(0,column));
        }else if(!plain&&(selectionLength==0||first==last))
            payload=PlanInlinePastePayload(selectionLength>0?info.Text:line,column,selectionLength,info,payload,structuredPayload,false,referenceLookup);
        if(selectionLength>0){
            int at,count,caret;string replacement;
            if(!session.PlanGuardedReplace(first.Offset+column,selectionLength,payload,out at,out count,out replacement,out caret)||
                at<first.Offset||at+count>last.EndOffset)return null;
            string changed=session.Document.GetText(first.Offset,at-first.Offset)+replacement+
                session.Document.GetText(at+count,last.EndOffset-at-count);
            return MarkdownInlineSpans.PlanMinimalRepair(line,line,line.Length,changed,caret-first.Offset);
        }
        if(session!=null&&session.Options.HideMarkers&&CanBalancePaste(info,line.Length,false)&&payload.IndexOfAny(new[]{'\r','\n'})<0){
            var repair=MarkdownInlineSpans.PlanUnderscoreInsertion(MarkdownInlineSpans.Build(info,line),line,column,payload);
            if(repair!=null)return repair;
        }
        return PlanPasteInsertion(column,payload);
    }
    struct PasteBody {
        internal MarkdownLivePreview.LineBlockInfo Block;
        internal MarkdownLivePreview.QuotePrefix Quote;
        internal MarkdownLivePreview.ListPrefix List;
        internal bool Listed,AtStart;
        internal bool Container {get{return !Block.BlocksStructuralEditing&&!Block.InTable&&(Listed||Quote.Depth>0);}}
    }
    static PasteBody AnalyzePasteBody(string line,int column){
        var result=new PasteBody();
        result.Quote=MarkdownLivePreview.QuoteMarkers(line);
        result.Listed=MarkdownLivePreview.ReadList(line,result.Quote.BodyStart,out result.List);
        if(column>=0&&column<=line.Length){
            int body=result.Listed?result.List.Body:result.Quote.BodyStart;
            if(column<body){
                string prefix=line.Substring(0,column);
                var quote=MarkdownLivePreview.QuoteMarkers(prefix);
                MarkdownLivePreview.ListPrefix list;
                body=MarkdownLivePreview.ReadList(prefix,quote.BodyStart,out list)?list.Body:quote.BodyStart;
            }
            result.AtStart=true;
            for(int i=body;i<column;i++)if(line[i]!=' '&&line[i]!='\t'){result.AtStart=false;break;}
        }
        return result;
    }
    static PasteBody AnalyzePasteBody(TextDocument document,DocumentLine row,string text,int column=-1){
        var result=AnalyzePasteBody(text,column);
        result.Block=ClassifyPasteTarget(document,row);
        return result;
    }
    static CommandResult PlanListBlockAtCaret(string text,int column,string markdown,string newline,bool plain,bool listPasteAllowed,Func<Dictionary<string,string>> referenceLookup,out string orderedPrefix){
        orderedPrefix=null;
        if(!listPasteAllowed||column!=text.Length)return null;
        var quote=MarkdownLivePreview.QuoteMarkers(text);
        MarkdownLivePreview.ListPrefix target,first;
        if(!MarkdownLivePreview.ReadList(text,quote.BodyStart,out target)||target.Body!=text.Length)return null;
        int firstBreak=markdown.IndexOfAny(new[]{'\r','\n'});
        string firstText=firstBreak<0?markdown:markdown.Substring(0,firstBreak);
        var sourceQuote=MarkdownLivePreview.QuoteMarkers(firstText);
        int sourceBody=sourceQuote.Depth==0?0:sourceQuote.BodyStart;
        if(!MarkdownLivePreview.ReadList(firstText,sourceBody,out first))return null;
        string head=text.Substring(0,target.Start),baseIndent=firstText.Substring(sourceBody,first.Start-sourceBody);
        string breakText=String.IsNullOrEmpty(newline)?"\n":newline;
        string[] lines=MarkdownInlineSpans.PasteLines(markdown);
        var built=new System.Text.StringBuilder(markdown.Length+head.Length*lines.Length);
        bool sameList=MarkdownLivePreview.SameListKind(target.Ordered,target.Task,target.Delimiter,first.Ordered,first.Task,first.Delimiter);
        int number=target.Ordered&&first.Ordered&&sameList?Int32.Parse(target.RawNumber,System.Globalization.CultureInfo.InvariantCulture):first.Ordered?Int32.Parse(first.RawNumber,System.Globalization.CultureInfo.InvariantCulture):0;
        int childDelta=0,childColumn=0;
        int targetOrigin=quote.Depth==0?0:quote.BodyStart;
        int headColumns=quote.Depth==0?MarkdownStructuralInput.IndentColumns(head,0,head.Length):0;
        string[] strippedLines=!plain?BuildPastedVerbatimLines(lines,sourceQuote):null;
        string[] rawVerbatimLines=strippedLines;
        var state=new MarkdownLivePreview.BlockState();
        int verbatimShift=0,verbatimProtectAbove=3,mathMarkerLength=0;
        char mathMarker='\0';
        bool verbatimUseNormalStrip=false,verbatimListOwned=false;
        for(int i=0;i<lines.Length;i++){
            if(i>0)built.Append(breakText);
            int lineStart=built.Length;
            bool unusedOpened;
            if(!plain&&MarkdownLivePreview.IsVerbatimOpen(state)){
                string rawLine=TransformVerbatimLine(lines,rawVerbatimLines,i,sourceQuote,baseIndent,head,quote,verbatimShift,verbatimProtectAbove,verbatimUseNormalStrip,verbatimListOwned,state,mathMarker,mathMarkerLength);
                built.Append(rawLine);
                state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,i,rawLine,-1,state,out unusedOpened);
                continue;
            }
            string part=StripPastedListLine(lines[i],sourceQuote,baseIndent);
            if(part.Length==0){
                if(i+1<lines.Length||sourceQuote.Depth>0&&lines[i].Length>0)AppendPasteQuoteBlank(built,head,quote);
                if(!plain)state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,i,built.ToString(lineStart,built.Length-lineStart),-1,state,out unusedOpened);
                continue;
            }
            if(!plain){
                string candidate=head+part;
                bool openedVerbatim,candUseNormal,candListOwned;
                int candShift,candProtect,candMathLen;
                char candMathMarker;
                var nextState=StepPastedCandidate(lines,strippedLines,i,baseIndent,head,quote,candidate,state,out rawVerbatimLines,
                    out openedVerbatim,out candShift,out candProtect,out candUseNormal,out candListOwned,out candMathMarker,out candMathLen);
                if(openedVerbatim){
                    bool owned=quote.Depth==0&&childColumn>0&&MarkdownLivePreview.HasListAtIndent(nextState.List,headColumns);
                    built.Append(candidate);
                    state=nextState;
                    verbatimShift=candShift;
                    verbatimProtectAbove=candProtect;
                    verbatimUseNormalStrip=candUseNormal;
                    verbatimListOwned=candListOwned;
                    mathMarker=candMathMarker;
                    mathMarkerLength=candMathLen;
                    if(!owned){
                        number=0;childColumn=0;childDelta=0;orderedPrefix=null;
                    }
                    continue;
                }
            }
            MarkdownLivePreview.ListPrefix item;
            bool isList;
            bool child=ReadPastedListLine(part,0,childColumn,out item,out isList,!plain);
            if(child){
                if(!plain&&childDelta>0&&MarkdownStructuralInput.ChildShiftCrosses(head+part,targetOrigin,head.Length+item.Start,childDelta)){
                    childDelta=0;
                    number=0;childColumn=0;orderedPrefix=null;
                }
                built.Append(head).Append(MarkdownStructuralInput.ShiftIndent(part.Substring(0,item.Start),childDelta));
                if(plain)AppendLiteralPastedBody(built,part,item,isList,referenceLookup);
                else{
                    built.Append(part,item.Start,part.Length-item.Start);
                    state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,i,built.ToString(lineStart,built.Length-lineStart),-1,state,out unusedOpened);
                }
                continue;
            }
            bool ruleBreak=!plain&&!isList&&MarkdownLivePreview.IsRule(part);
            if(ruleBreak||item.Start==0&&(!isList||!MarkdownLivePreview.SameListKind(first.Ordered,first.Task,first.Delimiter,
                item.Ordered,item.Task,item.Delimiter)))number=0;
            orderedPrefix=isList&&item.Start==0&&item.Ordered?head+part.Substring(0,item.Body):null;
            childDelta=0;
            childColumn=isList?item.Content:0;
            built.Append(head);
            if(number>0&&isList&&item.Ordered&&item.Start==0){
                string digits=number.ToString(System.Globalization.CultureInfo.InvariantCulture);
                childDelta=digits.Length-item.RawNumber.Length;
                childColumn=item.Content;
                built.Append(digits);
                int bodyAt=item.Body-(item.MarkerEnd-1);
                part=part.Substring(item.MarkerEnd-1);
                number=MarkdownStructuralInput.NextListNumber(number);
                isList=MarkdownLivePreview.ReadList(part,0,out item);
                if(plain&&bodyAt>0&&bodyAt<=part.Length){built.Append(part.Substring(0,bodyAt));built.Append(LiteralPasteBlockBody(part.Substring(bodyAt),referenceLookup));continue;}
                if(!plain){
                    built.Append(part);
                    state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,i,built.ToString(lineStart,built.Length-lineStart),-1,state,out unusedOpened);
                    if(childDelta<0&&PastedItemChildrenCross(lines,strippedLines,i+1,sourceQuote,baseIndent,head,quote,headColumns,targetOrigin,childColumn,childDelta,state,true))childDelta=0;
                    continue;
                }
            }
            if(plain){built.Append(part,0,item.Start);AppendLiteralPastedBody(built,part,item,isList,referenceLookup);}
            else{
                built.Append(part);
                state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,i,built.ToString(lineStart,built.Length-lineStart),-1,state,out unusedOpened);
            }
        }
        if(!plain&&MarkdownLivePreview.IsVerbatimOpen(state))orderedPrefix=null;
        string inserted=built.ToString();
        var result=new CommandResult {SelectionStart=inserted.Length};
        result.Add(0,text.Length,inserted);
        return result;
    }
    static string[] BuildPastedVerbatimLines(string[] lines,MarkdownLivePreview.QuotePrefix sourceQuote){
        if(sourceQuote.Depth==0)return lines;
        var result=new string[lines.Length];
        for(int i=0;i<lines.Length;i++){
            result[i]=StripPastedQuote(lines[i],sourceQuote);
        }
        return result;
    }
    static int LeadingIndentColumns(string line){
        int ws=0;
        while(ws<line.Length&&(line[ws]==' '||line[ws]=='\t'))ws++;
        return MarkdownStructuralInput.IndentColumns(line,0,ws);
    }
    static string StripLeadingCols(string line,int excess){
        if(excess<=0)return line;
        int ws=0;
        while(ws<line.Length&&(line[ws]==' '||line[ws]=='\t'))ws++;
        if(ws==0)return line;
        int strip=Math.Min(MarkdownStructuralInput.IndentColumns(line,0,ws),excess);
        return strip>0?MarkdownStructuralInput.ShiftIndent(line.Substring(0,ws),-strip)+line.Substring(ws):line;
    }
    static int QuoteContainerEnd(MarkdownLivePreview.QuotePrefix quote){
        return quote.Depth>0?quote.MarkerEnd(quote.Depth-1):0;
    }
    static string QuoteVerbatimLine(string container,MarkdownLivePreview.QuotePrefix quote,string body,bool keepBlank){
        if(quote.Depth==0)return body;
        if(body.Trim(' ','\t').Length==0)return keepBlank?container.Substring(0,quote.MarkerStart(quote.Depth-1)+1):"";
        return container.Substring(0,QuoteContainerEnd(quote))+body;
    }
    static bool IsMathCandidate(string candidate,MarkdownLivePreview.QuotePrefix targetQuote){
        int start=Math.Min(candidate.Length,QuoteContainerEnd(targetQuote));
        int p=start;
        while(p<candidate.Length&&p-start<4&&candidate[p]==' ')p++;
        if(p-start>3||p>=candidate.Length)return false;
        char ch=candidate[p];
        if(ch!='$'&&ch!='`'&&ch!='~')return false;
        int run=0;
        while(p+run<candidate.Length&&candidate[p+run]==ch)run++;
        return run>=(ch=='$'?2:3);
    }
    static string[] BuildMathLookahead(string[] rawLines,int index,int excess,int protectAbove,bool useBaseIndent,
        string baseIndent,string head){
        int end=Math.Min(rawLines.Length,index+1+MathRender.BlockLines+1);
        var lookahead=new string[end-index];
        lookahead[0]=rawLines[index];
        for(int k=index+1;k<end;k++){
            if(useBaseIndent){
                string p=StripPastedIndent(rawLines[k],baseIndent);
                lookahead[k-index]=p.Length==0?"":head+p;
            }else{
                string s=rawLines[k];
                int cols=LeadingIndentColumns(s);
                lookahead[k-index]=cols>0&&cols<=protectAbove?StripLeadingCols(s,excess):s;
            }
        }
        return lookahead;
    }
    static bool VerbatimOwnedByList(MarkdownLivePreview.ListState list,int quoteDepth,int openerColumns){
        for(var item=list;item!=null;item=item.Parent)
            if(item.QuoteDepth==quoteDepth&&openerColumns>=item.Content)return true;
        return false;
    }
    static MarkdownLivePreview.BlockState StepPastedCandidate(string[] lines,string[] strippedLines,int index,
        string baseIndent,string head,MarkdownLivePreview.QuotePrefix targetQuote,
        string candidate,MarkdownLivePreview.BlockState state,out string[] rawVerbatimLines,out bool openedVerbatim,out int shiftCols,out int protectAbove,
        out bool useNormalStrip,out bool listOwned,out char mathMarker,out int mathMarkerLength){
        rawVerbatimLines=strippedLines[index].Length<lines[index].Length?strippedLines:lines;
        int rawCols=LeadingIndentColumns(rawVerbatimLines[index]);
        int quoteEnd=Math.Min(candidate.Length,QuoteContainerEnd(targetQuote));
        int candCols=LeadingIndentColumns(quoteEnd>0?candidate.Substring(quoteEnd):candidate);
        shiftCols=candCols-rawCols;
        protectAbove=Math.Max(3,rawCols);
        useNormalStrip=false;
        listOwned=false;
        mathMarker='\0';
        mathMarkerLength=0;
        bool mathCandidate=IsMathCandidate(candidate,targetQuote);
        MarkdownLivePreview.BlockState nextState;
        if(shiftCols<0&&rawCols>3&&mathCandidate){
            var slice=BuildMathLookahead(rawVerbatimLines,index,-shiftCols,protectAbove,false,null,null);
            nextState=MarkdownLivePreview.StepPastedBlock(slice,0,candidate,-1,state,out openedVerbatim,baseLineNumber:index+1);
        }else nextState=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,index,candidate,-1,state,out openedVerbatim);
        if(!openedVerbatim&&targetQuote.Depth==0&&mathCandidate){
            var fbLookahead=BuildMathLookahead(rawVerbatimLines,index,0,Int32.MaxValue,true,baseIndent,head);
            var fbState=MarkdownLivePreview.StepPastedBlock(fbLookahead,0,candidate,-1,state,out openedVerbatim,baseLineNumber:index+1);
            if(openedVerbatim){
                nextState=fbState;
                protectAbove=Int32.MaxValue;
                useNormalStrip=true;
            }
        }
        if(openedVerbatim){
            listOwned=VerbatimOwnedByList(nextState.List,targetQuote.Depth,candCols);
            if(nextState.Math>0)MathRender.IsMathFence(candidate,out mathMarker,out mathMarkerLength);
        }
        return nextState;
    }
    static string TransformVerbatimLine(string[] lines,string[] rawVerbatimLines,int index,MarkdownLivePreview.QuotePrefix sourceQuote,
        string baseIndent,string head,MarkdownLivePreview.QuotePrefix targetQuote,int shiftCols,int protectAbove,bool useNormalStrip,bool listOwned,
        MarkdownLivePreview.BlockState openState,char mathMarker,int mathMarkerLength){
        string body;
        if(useNormalStrip){
            string p=StripPastedIndent(rawVerbatimLines[index],baseIndent);
            if(p.Length>0)return head+p;
            body="";
        }else body=ShiftVerbatimLine(rawVerbatimLines,index,shiftCols,protectAbove,listOwned,openState,mathMarker,mathMarkerLength);
        return QuoteVerbatimLine(head,targetQuote,body,index+1<lines.Length||sourceQuote.Depth>0&&lines[index].Length>0);
    }
    static string ShiftVerbatimLine(string[] rawVerbatimLines,int index,int shiftCols,int protectAbove,bool listOwned,MarkdownLivePreview.BlockState openState,
        char mathMarker,int mathMarkerLength){
        string rawLine=rawVerbatimLines[index];
        if(shiftCols==0||rawLine.Trim(' ','\t').Length==0)return rawLine;
        if(shiftCols>0){
            int add=shiftCols;
            if(!listOwned&&MarkdownLivePreview.IsVerbatimCloserLine(rawVerbatimLines,index,rawLine,openState,mathMarker,mathMarkerLength))
                add=Math.Min(shiftCols,Math.Max(0,3-LeadingIndentColumns(rawLine)));
            return add>0?new string(' ',add)+rawLine:rawLine;
        }
        int excess=-shiftCols;
        int cols=LeadingIndentColumns(rawLine);
        string shifted=StripLeadingCols(rawLine,excess);
        if(cols>protectAbove&&MarkdownLivePreview.IsVerbatimCloserLine(rawVerbatimLines,index,shifted,openState,mathMarker,mathMarkerLength)){
            int safeStrip=Math.Min(Math.Min(cols,excess),Math.Max(0,cols-4));
            shifted=StripLeadingCols(rawLine,safeStrip);
        }
        return shifted;
    }
    static string StripPastedListLine(string raw,MarkdownLivePreview.QuotePrefix sourceQuote,string baseIndent){
        return StripPastedIndent(StripPastedQuote(raw,sourceQuote),baseIndent);
    }
    static string StripPastedQuote(string part,MarkdownLivePreview.QuotePrefix sourceQuote){
        if(sourceQuote.Depth>0){
            var partQuote=MarkdownLivePreview.QuoteMarkers(part);
            if(partQuote.Depth>=sourceQuote.Depth)part=part.Substring(partQuote.MarkerEnd(sourceQuote.Depth-1));
        }
        return part;
    }
    static string StripPastedIndent(string part,string baseIndent){
        if(part.Trim(' ','\t').Length==0)return "";
        if(part.StartsWith(baseIndent,StringComparison.Ordinal))part=part.Substring(baseIndent.Length);
        return part;
    }
    static bool PastedItemChildrenCross(string[] lines,string[] strippedLines,int nextIndex,MarkdownLivePreview.QuotePrefix sourceQuote,
        string baseIndent,string head,MarkdownLivePreview.QuotePrefix targetQuote,int headColumns,int targetOrigin,int childColumn,int childDelta,
        MarkdownLivePreview.BlockState state,bool live){
        if(childDelta>=0||childColumn<=0)return false;
        string[] rawVerbatimLines=strippedLines;
        string blankQuote=targetQuote.Depth>0?head.Substring(0,targetQuote.MarkerStart(targetQuote.Depth-1)+1):"";
        int verbatimShift=0,verbatimProtectAbove=3,mathMarkerLength=0;
        char mathMarker='\0';
        bool verbatimUseNormalStrip=false,verbatimListOwned=false;
        for(int j=nextIndex;j<lines.Length;j++){
            bool unusedOpened;
            if(live&&MarkdownLivePreview.IsVerbatimOpen(state)){
                string rawLine=TransformVerbatimLine(lines,rawVerbatimLines,j,sourceQuote,baseIndent,head,targetQuote,verbatimShift,verbatimProtectAbove,verbatimUseNormalStrip,verbatimListOwned,state,mathMarker,mathMarkerLength);
                state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,j,rawLine,-1,state,out unusedOpened);
                continue;
            }
            string next=StripPastedListLine(lines[j],sourceQuote,baseIndent);
            if(next.Length==0){
                if(live){
                    string emittedBlank=j+1<lines.Length||sourceQuote.Depth>0&&lines[j].Length>0?blankQuote:"";
                    state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,j,emittedBlank,-1,state,out unusedOpened);
                }
                continue;
            }
            if(live){
                bool openedVerbatim,candUseNormal,candListOwned;
                int candShift,candProtect,candMathLen;
                char candMathMarker;
                var nextState=StepPastedCandidate(lines,strippedLines,j,baseIndent,head,targetQuote,head+next,state,out rawVerbatimLines,
                    out openedVerbatim,out candShift,out candProtect,out candUseNormal,out candListOwned,out candMathMarker,out candMathLen);
                if(openedVerbatim){
                    if(!(targetQuote.Depth==0&&MarkdownLivePreview.HasListAtIndent(nextState.List,headColumns)))break;
                    state=nextState;
                    verbatimShift=candShift;
                    verbatimProtectAbove=candProtect;
                    verbatimUseNormalStrip=candUseNormal;
                    verbatimListOwned=candListOwned;
                    mathMarker=candMathMarker;
                    mathMarkerLength=candMathLen;
                    continue;
                }
            }
            MarkdownLivePreview.ListPrefix nextItem;
            bool nextIsList;
            if(!ReadPastedListLine(next,0,childColumn,out nextItem,out nextIsList,live))break;
            if(MarkdownStructuralInput.ChildShiftCrosses(head+next,targetOrigin,head.Length+nextItem.Start,childDelta))return true;
            if(live){
                string shifted=head+MarkdownStructuralInput.ShiftIndent(next.Substring(0,nextItem.Start),childDelta)+next.Substring(nextItem.Start);
                state=MarkdownLivePreview.StepPastedBlock(rawVerbatimLines,j,shifted,-1,state,out unusedOpened);
            }
        }
        return false;
    }
    static int PastedListOrigin(string line,MarkdownLivePreview.QuotePrefix lineQuote,int targetQuoteDepth){
        if(targetQuoteDepth<=0||lineQuote.Depth<targetQuoteDepth||lineQuote.IndentEnd>0)return 0;
        return lineQuote.MarkerEnd(targetQuoteDepth-1);
    }
    static void AppendPasteQuoteBlank(System.Text.StringBuilder built,string prefix,MarkdownLivePreview.QuotePrefix quote){
        if(quote.Depth>0)built.Append(prefix,0,quote.MarkerStart(quote.Depth-1)+1);
    }
    static bool ReadPastedListLine(string line,int at,int parentColumn,out MarkdownLivePreview.ListPrefix item,out bool isList,bool live=false){
        isList=MarkdownLivePreview.ReadList(line,at,out item);
        if(live&&!isList&&item.Indent<=3&&MarkdownLivePreview.IsRule(at>0?line.Substring(at):line))return false;
        return parentColumn>0&&item.Indent>=parentColumn;
    }
    static int PastedListContent(string text){
        var quote=MarkdownLivePreview.QuoteMarkers(text);
        MarkdownLivePreview.ListPrefix list;
        return MarkdownLivePreview.ReadList(text,quote.Depth==0?0:quote.BodyStart,out list)?list.Content:0;
    }
    static string LiteralizeContainerPaste(string line,int column,string payload,string newline,string prefix,bool listPasteAllowed,Func<Dictionary<string,string>> referenceLookup){
        if(String.IsNullOrEmpty(prefix)||payload.IndexOfAny(new[]{'\r','\n'})<0)
            return NormalizeLineEndings(PlainPasteWithContext(new TextDocument(line),column,0,payload,false,referenceLookup),newline);
        string[] lines=MarkdownInlineSpans.PasteLines(payload);
        lines[0]=PlainPasteWithContext(new TextDocument(line),column,0,lines[0],false,referenceLookup);
        int content=PastedListContent(line);
        int targetQuoteDepth=MarkdownLivePreview.QuoteMarkers(prefix).Depth;
        for(int i=1;i<lines.Length;i++){
            if(lines[i].Trim(' ','\t').Length==0)continue;
            var quote=MarkdownLivePreview.QuoteMarkers(lines[i]);
            int origin=PastedListOrigin(lines[i],quote,targetQuoteDepth);
            MarkdownLivePreview.ListPrefix item;
            bool isList;
            bool child=ReadPastedListLine(lines[i],origin,content,out item,out isList);
            if(child||(content>0&&listPasteAllowed&&isList)){
                if(!child)content=item.Content;
                var literal=new System.Text.StringBuilder(lines[i].Length);
                literal.Append(lines[i],0,item.Start);
                AppendLiteralPastedBody(literal,lines[i],item,isList,referenceLookup);
                lines[i]=literal.ToString();
            }else lines[i]=LiteralPasteBlockBody(lines[i],referenceLookup);
        }
        return String.Join(newline,lines);
    }
    static void AppendLiteralPastedBody(System.Text.StringBuilder built,string line,MarkdownLivePreview.ListPrefix item,bool isList,Func<Dictionary<string,string>> referenceLookup){
        int body=isList?item.Body:item.Start;
        if(isList)built.Append(line,item.Start,body-item.Start);
        built.Append(LiteralPasteBlockBody(line.Substring(body),referenceLookup));
    }
    static string LiteralPasteBlockBody(string body,Func<Dictionary<string,string>> referenceLookup){
        return GuardContainerPasteMarkers("",0,CheckedPlainPasteLiteral(body,SoftLiteral(body),"","",false,true,null,referenceLookup),false);
    }
    static string GuardContainerPasteMarkers(string line,int column,string markdown,bool laterLines,bool table=false,bool inlineSource=false){
        if(table)return markdown;
        var body=AnalyzePasteBody(line,column);
        bool listed=body.Listed&&column>=body.List.Body;
        bool startsBody=body.AtStart;
        System.Text.StringBuilder escaped=null;
        int start=0,copied=0;
        while(start<markdown.Length){
            int end=start;
            while(end<markdown.Length&&markdown[end]!='\r'&&markdown[end]!='\n')end++;
            if(end>start&&(start==0?startsBody:laterLines)){
                string part=markdown.Substring(start,end-start);
                int marker=LiteralBlockMarker(part);
                if(marker>=0&&!(start==0&&inlineSource&&!listed&&body.Quote.Depth==0&&part[marker]=='.')){
                    if(escaped==null)escaped=new System.Text.StringBuilder(markdown.Length);
                    int offset=start+marker;
                    escaped.Append(markdown,copied,offset-copied).Append('\\');
                    copied=offset;
                }
            }
            start=end+1;
        }
        return escaped==null?markdown:escaped.Append(markdown,copied,markdown.Length-copied).ToString();
    }
    static bool CanBalancePaste(MarkdownLivePreview.LineInfo info,int lineLength,bool allowTable){
        return info!=null&&info.StateKnown&&info.Text!=null&&info.Text.Length==lineLength&&!info.Code&&(allowTable||!info.Table)&&
            !info.Delimiter&&info.SetextUnderline==0&&!info.FenceLine;
    }
    static CommandResult PlanInlineMultilinePaste(MarkdownLivePreview.LineInfo info,int lineOffset,int lineLength,int column,int length,
        string markdown,string newline,bool plain,bool code,string prefix,int nextNumber,Func<Dictionary<string,string>> referenceLookup){
        return CanBalancePaste(info,lineLength,false)?PlanSpanBalancedPaste(info,lineOffset,column,length,
            markdown,newline,plain,code,prefix,nextNumber,referenceLookup):null;
    }
    internal static CommandResult PlanSpanBalancedPaste(MarkdownLivePreview.LineInfo info,int lineOffset,int from,int length,
        string markdown,string newline,bool plain,bool code,string prefix,int nextNumber=0,Func<Dictionary<string,string>> referenceLookup=null){
        return PlanSpanBalancedPaste(MarkdownInlineSpans.Build(info,info.Text),info.Text,lineOffset,from,length,markdown,newline,plain,code,prefix,nextNumber,referenceLookup);
    }
    internal static CommandResult PlanSpanBalancedPaste(List<MarkdownInlineSpans.Span> spans,string text,int lineOffset,int from,int length,
        string markdown,string newline,bool plain,bool code,string prefix,int nextNumber=0,Func<Dictionary<string,string>> referenceLookup=null){
        int to=from+length;
        string original=text;
        bool project=length>0&&spans.Exists(p=>MarkdownInlineSpans.CrossesPasteMarker(p,from,to));
        if(project)MarkdownInlineSpans.ProjectPasteSelection(ref spans,ref text,ref from,ref to);
        var enclosing=MarkdownInlineSpans.PasteSplitSpans(spans,from,to);
        if(!project&&enclosing.Count==0)return null;
        if(String.IsNullOrEmpty(newline))newline="\n";
        if(!code&&plain)markdown=EscapeSpanPasteDelimiters(markdown,enclosing);
        string[] lines=MarkdownInlineSpans.PasteLines(markdown);
        bool[] blocks=!code&&!plain?MarkdownInlineSpans.PastedBlockLines(lines):null;
        if(blocks!=null)StripMatchingPastePairs(lines,blocks,enclosing,referenceLookup);
        int editStart,editEnd,trailingSuffixLen;string before,after;bool trailingEmptyLine;
        string balanced=MarkdownInlineSpans.BalancePastedLines(spans,enclosing,text,from,to,lines,blocks,newline,code,
            out editStart,out editEnd,out before,out after,out trailingEmptyLine,out trailingSuffixLen);
        bool hasSuffix=after.Length>0||editEnd<text.Length;
        if(prefix!=null)balanced=ContinuePastedLines(balanced,prefix,newline,hasSuffix,nextNumber,PastedListContent(original),hasSuffix&&trailingEmptyLine,text.Substring(0,editStart)+before);
        var result=new CommandResult {SelectionStart=lineOffset+editStart+before.Length+balanced.Length-trailingSuffixLen};
        string replacement=before+balanced+after;
        if(project){
            string updated=text.Substring(0,editStart)+replacement+text.Substring(editEnd);
            int head=0,tail=0;
            while(head<original.Length&&head<updated.Length&&original[head]==updated[head])head++;
            while(tail<original.Length-head&&tail<updated.Length-head&&original[original.Length-1-tail]==updated[updated.Length-1-tail])tail++;
            result.Add(lineOffset+head,original.Length-head-tail,updated.Substring(head,updated.Length-head-tail));
        }else result.Add(lineOffset+editStart,editEnd-editStart,replacement);
        return result;
    }
    internal static string EscapeSpanPasteDelimiters(string value,List<MarkdownInlineSpans.Span> enclosing){
        const string markers="=*_~<]";
        int mask=1;
        foreach(var span in enclosing){
            if(String.IsNullOrEmpty(span.CloseText))continue;
            int index=span.Kind==MarkdownInlineSpans.SpanKind.Tag?markers.IndexOf('<'):markers.IndexOf(span.CloseText[0]);
            if(index>=0)mask|=1<<index;
        }
        if(mask==1)return MarkdownInlineSpans.EscapeEquals(value);
        var built=new System.Text.StringBuilder(value.Length);
        bool escaped=false;
        foreach(char c in value){
            int index=markers.IndexOf(c);
            if(!escaped&&index>=0&&(mask&(1<<index))!=0)built.Append('\\');
            built.Append(c);
            escaped=!escaped&&c=='\\';
        }
        return built.ToString();
    }
    static string PasteStyleKey(MarkdownInlineSpans.Span span){
        if(span.Kind==MarkdownInlineSpans.SpanKind.Emphasis)return MarkdownInlineSpans.CanonicalEmphasisMarker(span.OpenText);
        if(span.Kind!=MarkdownInlineSpans.SpanKind.Tag)return null;
        switch(span.CloseText.ToLowerInvariant()){
            case "</ins>":case "</u>":return "underline";
            case "</b>":case "</strong>":return "**";
            case "</i>":case "</em>":return "*";
            case "</s>":case "</del>":case "</strike>":return "~~";
            case "</mark>":return "==";
            default:return null;
        }
    }
    static HashSet<string> PasteStyleKeys(List<MarkdownInlineSpans.Span> enclosing){
        var styles=new HashSet<string>();
        foreach(var span in enclosing){string style=PasteStyleKey(span);if(style!=null)styles.Add(style);}
        return styles;
    }
    static void StripMatchingPastePairs(string[] lines,bool[] blocks,List<MarkdownInlineSpans.Span> enclosing,Func<Dictionary<string,string>> referenceLookup){
        var styles=PasteStyleKeys(enclosing);
        if(styles.Count==0)return;
        for(int i=0;i<lines.Length;i++)if(!blocks[i])lines[i]=StripPastedPairs(lines[i],styles,referenceLookup);
    }
    static string StripPastedPairs(string pasted,HashSet<string> styles,Func<Dictionary<string,string>> referenceLookup=null){
        if(styles.Count==0||pasted.Length>MarkdownLivePreview.ParseLimit||pasted.IndexOfAny(new[]{'*','_','~','=','<'})<0)return pasted;
        if(pasted.IndexOf('[')>=0&&(referenceLookup==null||referenceLookup()==null)&&MarkdownLivePreview.HasUnresolvedPasteReference(pasted))return pasted;
        var parsed=MarkdownLivePreview.ParseInlineTextCore(pasted,false,false,referenceLookup);
        var spans=MarkdownInlineSpans.Build(parsed,pasted);
        var labels=spans.FindAll(s=>s.ReferenceLabel!=null);
        var drop=new bool[pasted.Length];
        var kept=new List<MarkdownInlineSpans.Span>();
        int removed=0;
        foreach(MarkdownInlineSpans.Span span in spans){
            if(span.Kind==MarkdownInlineSpans.SpanKind.Atomic)continue;
            string style=PasteStyleKey(span);
            bool same=style!=null&&styles.Contains(style)&&!labels.Exists(s=>s.OpenStart<span.OpenStart&&span.CloseStart<s.CloseStart);
            if(!same||span.OpenStart<0||span.CloseStart<0||span.OpenStart+span.OpenLen>pasted.Length||span.CloseStart+span.CloseLen>pasted.Length){kept.Add(span);continue;}
            for(int i=0;i<span.OpenLen;i++)drop[span.OpenStart+i]=true;
            for(int i=0;i<span.CloseLen;i++)drop[span.CloseStart+i]=true;
            removed++;
        }
        if(removed==0)return pasted;
        var result=new System.Text.StringBuilder(pasted.Length);
        var shift=new int[pasted.Length+1];
        for(int i=0;i<pasted.Length;i++){shift[i]=result.Length;if(!drop[i])result.Append(pasted[i]);}
        shift[pasted.Length]=result.Length;
        string text=result.ToString();
        var after=new List<MarkdownInlineSpans.Span>();
        foreach(MarkdownInlineSpans.Span span in MarkdownInlineSpans.Build(MarkdownLivePreview.ParseInlineTextCore(text,false,false,referenceLookup),text))if(span.Kind!=MarkdownInlineSpans.SpanKind.Atomic)after.Add(span);
        if(after.Count!=kept.Count)return pasted;
        foreach(MarkdownInlineSpans.Span span in kept){
            if(span.OpenStart<0||span.CloseStart<0||span.OpenStart>pasted.Length||span.CloseStart>pasted.Length)return pasted;
            bool found=false;
            foreach(MarkdownInlineSpans.Span now in after)if(now.OpenText==span.OpenText&&now.OpenStart==shift[span.OpenStart]&&now.CloseStart==shift[span.CloseStart]){found=true;break;}
            if(!found)return pasted;
        }
        return text;
    }
    static bool PasteIsOwnSpan(string markdown){
        if(String.IsNullOrEmpty(markdown)||markdown.Length>4096||markdown.IndexOfAny(new char[]{'\r','\n'})>=0)return false;
        char first=markdown[0];
        if(first!='*'&&first!='_'&&first!='~'&&first!='='&&first!='`')return false;
        MarkdownLivePreview.LineInfo parsed=MarkdownLivePreview.ParseInlineText(markdown,false);
        foreach(MarkdownInlineSpans.Span span in MarkdownInlineSpans.Build(parsed,markdown)){
            if(span.Kind!=MarkdownInlineSpans.SpanKind.Emphasis&&span.Kind!=MarkdownInlineSpans.SpanKind.Code)continue;
            if(span.OpenStart==0&&span.CloseStart>0&&span.CloseStart+span.CloseLen==markdown.Length)return true;
        }
        return false;
    }
    enum PasteCloser { None, Backtick, Other }
    PasteCloser PasteCloserAt(int offset){
        if(!LivePreviewAttached||livePreview==null||source==null||source.Document==null)return PasteCloser.None;
        var document=source.Document;
        offset=Math.Max(0,Math.Min(offset,document.TextLength));
        var line=document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null||info.Text==null)return PasteCloser.None;
        int inside=MarkdownLivePreview.Session.HiddenCloseInside(info,offset-line.Offset);
        if(inside<0)return PasteCloser.None;
        return inside<info.Text.Length&&info.Text[inside]=='`'?PasteCloser.Backtick:PasteCloser.Other;
    }
    static CommandResult RebalancedReplace(MarkdownLivePreview.Session session,int start,int length,string markdown){
        if(session==null||markdown==null)return null;
        int editStart,editLength,caret;string editText;
        if(!session.PlanGuardedReplace(start,length,markdown,out editStart,out editLength,out editText,out caret))return null;
        CommandResult result=new CommandResult();
        if(editLength>0||editText.Length>0)result.Add(editStart,editLength,editText);
        result.SelectionStart=caret;
        result.SelectionLength=0;
        return result;
    }
    CommandResult PlanCellPaste(int start,int length,string markdown,List<MarkdownLivePreview.Cell> cells,out bool refused){
        return MarkdownTableCommands.PasteInCell(source.Document,start,length,markdown,cells,out refused,livePreview);
    }
    internal static string ContinuePastedLines(string markdown,string prefix,string newline,bool hasSuffix=false,int nextNumber=0,int initialContent=-1,bool trailingSuffixLine=false,string firstLineLead=null){
        if(String.IsNullOrEmpty(markdown)||String.IsNullOrEmpty(prefix))return markdown;
        string breakText=String.IsNullOrEmpty(newline)?"\n":newline;
        if(markdown.IndexOf(breakText,StringComparison.Ordinal)<0)return markdown;
        string originalPrefix=prefix;
        string trimmedPrefix=prefix.TrimStart();
        var quote=MarkdownLivePreview.QuoteMarkers(prefix);
        MarkdownLivePreview.ListPrefix list;
        int origin=quote.Depth==0?0:quote.BodyStart;
        bool continuingList=MarkdownLivePreview.ReadList(prefix,origin,out list);
        bool originalOrdered=continuingList&&nextNumber>0;
        int content=continuingList?(initialContent>=0?initialContent:list.Content):0;
        var built=new System.Text.StringBuilder(markdown.Length+prefix.Length*4);
        string listHead=continuingList?prefix.Substring(0,list.Start):null;
        var activeList=list;
        bool endedByRule=false;
        int resumeNumber=1;
        int resumeContent=0;
        string[] segments=markdown.Split(new string[]{breakText},StringSplitOptions.None);
        int verbatimCount=hasSuffix?segments.Length-1:segments.Length;
        int listIndent=continuingList&&quote.Depth==0?list.Indent:-1;
        var state=new MarkdownLivePreview.BlockState();
        for(int i=0;i<segments.Length;i++){
            if(i>0)built.Append(breakText);
            string segment=segments[i];
            bool isLast=i==segments.Length-1;
            int lineStart=built.Length;
            bool unusedOpened;
            if(i==0){
                built.Append(segment);
                string line0;
                if(firstLineLead!=null&&firstLineLead.Length+segment.Length<=MarkdownLivePreview.ParseLimit){
                    line0=firstLineLead+segment;
                }else if(continuingList){
                    string pad=quote.Depth==0&&content>list.Content?new string(' ',content-list.Content):"";
                    line0=prefix+pad+"x";
                }else if(quote.Depth>0){
                    line0=prefix+"x";
                }else line0=segment;
                state=MarkdownLivePreview.StepPastedBlock(segments,0,line0,verbatimCount,state,out unusedOpened);
                continue;
            }
            bool quoted=quote.Depth==0||PastedListOrigin(segment,MarkdownLivePreview.QuoteMarkers(segment),quote.Depth)>0;
            if(MarkdownLivePreview.IsVerbatimOpen(state)){
                built.Append(quoted?segment:hasSuffix&&isLast?originalPrefix.Substring(0,QuoteContainerEnd(quote))+segment
                    :QuoteVerbatimLine(originalPrefix,quote,segment,!isLast));
                state=MarkdownLivePreview.StepPastedBlock(segments,i,built.ToString(lineStart,built.Length-lineStart),verbatimCount,state,out unusedOpened);
                continue;
            }
            if(segment.Trim(' ','\t').Length==0&&!isLast){
                AppendPasteQuoteBlank(built,prefix,quote);
                state=MarkdownLivePreview.StepPastedBlock(segments,i,built.ToString(lineStart,built.Length-lineStart),verbatimCount,state,out unusedOpened);
                continue;
            }
            if(!(hasSuffix&&isLast)){
                bool openedVerbatim;
                string opener=quoted?segment:originalPrefix.Substring(0,QuoteContainerEnd(quote))+segment;
                var nextState=MarkdownLivePreview.StepPastedBlock(segments,i,opener,verbatimCount,state,out openedVerbatim);
                if(openedVerbatim){
                    if(continuingList){
                        bool owned=MarkdownLivePreview.HasListAtIndent(nextState.List,listIndent);
                        MarkdownLivePreview.ListPrefix openerList;
                        var openerQuote=MarkdownLivePreview.QuoteMarkers(opener);
                        if(owned||!MarkdownLivePreview.ReadList(opener,openerQuote.Depth>0?openerQuote.BodyStart:0,out openerList)){
                            built.Append(opener);
                            state=nextState;
                            if(!owned){
                                continuingList=false;
                                nextNumber=0;
                                content=0;
                                listIndent=-1;
                                endedByRule=true;
                                resumeNumber=1;
                                resumeContent=0;
                                prefix=quote.Depth>0?originalPrefix.Substring(0,quote.BodyStart):"";
                                trimmedPrefix=prefix.TrimStart();
                            }
                            continue;
                        }
                    }else{
                        built.Append(opener);
                        state=nextState;
                        bool ownedResumed=endedByRule&&resumeContent>0&&MarkdownLivePreview.HasListAtIndent(nextState.List,list.Indent);
                        if(!ownedResumed){
                            resumeNumber=1;
                            resumeContent=0;
                        }
                        continue;
                    }
                }
            }
            if(segment.Length>0||hasSuffix&&isLast){
                if(endedByRule&&hasSuffix&&isLast&&(segment.Length==0||trailingSuffixLine)){
                    prefix=originalOrdered?MarkdownStructuralInput.OrderedListPrefix(listHead,resumeNumber,list.Delimiter):originalPrefix;
                    trimmedPrefix=prefix.TrimStart();
                    continuingList=true;
                    nextNumber=originalOrdered?resumeNumber:0;
                    activeList=list;
                    listIndent=quote.Depth==0?list.Indent:-1;
                    endedByRule=false;
                }
                bool prefixed=prefix.Length>0&&(segment.StartsWith(prefix,StringComparison.Ordinal)||segment.StartsWith(trimmedPrefix,StringComparison.Ordinal));
                var segmentQuote=MarkdownLivePreview.QuoteMarkers(segment);
                int segmentOrigin=PastedListOrigin(segment,segmentQuote,quote.Depth);
                MarkdownLivePreview.ListPrefix pastedList;
                bool isList;
                bool child=ReadPastedListLine(segment,segmentOrigin,content,out pastedList,out isList,true);
                bool isRule=continuingList&&!child&&!isList&&!(hasSuffix&&isLast)&&
                    (segmentQuote.Depth==0||segmentOrigin>0&&segmentQuote.Depth==quote.Depth)&&
                    MarkdownLivePreview.IsRule(segmentOrigin>0?segment.Substring(segmentOrigin):segment);
                if(continuingList&&(child||isList)){
                    int quoteLength=!prefixed&&segmentOrigin==0&&quote.Depth>0?quote.BodyStart:0;
                    if(quoteLength>0)built.Append(prefix,0,quoteLength);
                    if(!child){
                        content=pastedList.Content;
                        if(quote.Depth==0)listIndent=pastedList.Indent;
                        if(pastedList.Start+quoteLength==listHead.Length&&
                            String.CompareOrdinal(segment,0,listHead,quoteLength,pastedList.Start)==0){
                            bool changed=!MarkdownLivePreview.SameListKind(activeList.Ordered,activeList.Task,activeList.Delimiter,
                                pastedList.Ordered,pastedList.Task,pastedList.Delimiter);
                            activeList=pastedList;
                            if(!activeList.Ordered){
                                prefix=listHead+segment[activeList.Start]+(activeList.Task?" [ ] ":" ");
                                trimmedPrefix=prefix.TrimStart();
                            }
                            nextNumber=pastedList.Ordered&&(nextNumber>0||changed)
                                ?MarkdownStructuralInput.NextListNumber(Int32.Parse(pastedList.RawNumber,System.Globalization.CultureInfo.InvariantCulture)):0;
                        }
                    }
                }else if(isRule){
                    if(segmentOrigin==0&&quote.Depth>0)built.Append(prefix,0,quote.BodyStart);
                    continuingList=false;
                    nextNumber=0;
                    content=0;
                    listIndent=-1;
                    endedByRule=true;
                    resumeNumber=1;
                    resumeContent=0;
                    prefix=quote.Depth>0?prefix.Substring(0,quote.BodyStart):"";
                    trimmedPrefix=prefix.TrimStart();
                }else{
                    if(endedByRule&&originalOrdered){
                        int quoteLength=!prefixed&&segmentOrigin==0&&quote.Depth>0?quote.BodyStart:0;
                        MarkdownLivePreview.ListPrefix resumedChild;
                        bool resumedChildList;
                        bool isResumedChild=resumeContent>0&&ReadPastedListLine(segment,segmentOrigin,resumeContent,out resumedChild,out resumedChildList,true);
                        if(isResumedChild){
                        }else if(isList&&pastedList.Start+quoteLength==listHead.Length&&
                            String.CompareOrdinal(segment,0,listHead,quoteLength,pastedList.Start)==0&&
                            MarkdownLivePreview.SameListKind(list.Ordered,list.Task,list.Delimiter,
                                pastedList.Ordered,pastedList.Task,pastedList.Delimiter)){
                            resumeNumber=MarkdownStructuralInput.NextListNumber(Int32.Parse(pastedList.RawNumber,System.Globalization.CultureInfo.InvariantCulture));
                            resumeContent=pastedList.Content;
                        }else{
                            resumeNumber=1;
                            resumeContent=0;
                        }
                    }
                    if(!prefixed&&prefix.Length>0){
                        if(nextNumber>0){
                            string generated=MarkdownStructuralInput.OrderedListPrefix(listHead,nextNumber,activeList.Delimiter);
                            built.Append(generated);
                            content=PastedListContent(generated);
                            nextNumber=MarkdownStructuralInput.NextListNumber(nextNumber);
                        }else{
                            built.Append(prefix);
                            content=continuingList?PastedListContent(prefix):0;
                        }
                        if(continuingList&&quote.Depth==0)listIndent=list.Indent;
                    }
                }
            }
            built.Append(segment);
            if(!(hasSuffix&&isLast)){
                string emitted=built.ToString(lineStart,built.Length-lineStart);
                state=MarkdownLivePreview.StepPastedBlock(segments,i,emitted,verbatimCount,state,out unusedOpened);
            }
        }
        return built.ToString();
    }
    internal string ReadableSelectionText(){
        if(source==null||source.Document==null||source.SelectionLength<=0)return "";
        if(MultiRowRectangle())return ReadableRectangleText();
        int start=source.SelectionStart,length=source.SelectionLength;
        if(PlainText||!LivePreviewAttached||length>MarkdownClipboard.MaxCopyChars)return source.Document.GetText(start,length);
        return ReadableRangeText(start,length,!MarkdownPlainText.IsBlockCodeAt(source.Document,start));
    }
    string ReadableRangeText(int start,int length,bool extendPrefix){
        return MarkdownPlainText.ConvertSelection(source.Document,start,length,extendPrefix,T("[이미지: "));
    }
    static bool CompleteCopyLines(TextDocument document,int start,int length){
        if(document.GetLineByOffset(start).Offset!=start)return false;
        int end=start+length;
        var last=document.GetLineByOffset(end);
        return end==last.Offset||end==last.EndOffset;
    }
    internal static string CanonicalClipboardBuffer(string text){
        return NormalizeBufferNewlines(text,"\n",System.Threading.CancellationToken.None);
    }
    internal bool MultiRowRectangle(){
        if(source==null||source.Document==null)return false;
        return RectangleSelectionHelper.HasMultipleRows(source.TextArea.Selection as RectangleSelection);
    }
    string ReadableRectangleText(){
        var document=source.Document;
        var segments=new List<ICSharpCode.AvalonEdit.Editing.SelectionSegment>();
        int total=0;
        foreach(ICSharpCode.AvalonEdit.Editing.SelectionSegment segment in source.TextArea.Selection.Segments){segments.Add(segment);total+=segment.Length;}
        if(total<=0)return "";
        bool raw=PlainText||!LivePreviewAttached||total>MarkdownClipboard.MaxCopyChars;
        var rows=new System.Text.StringBuilder();
        for(int i=0;i<segments.Count;i++){
            if(i>0)rows.Append(documentNewline);
            var segment=segments[i];
            if(segment.Length<=0)continue;
            rows.Append(raw?document.GetText(segment.StartOffset,segment.Length):MarkdownPlainText.ConvertSelection(document,segment.StartOffset,segment.Length,false,T("[이미지: ")));
        }
        return rows.ToString();
    }
    internal bool CopyReadable(){
        if(System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox)return false;
        if(source==null)return true;
        string text=ReadableSelectionText();
        if(String.IsNullOrEmpty(text))return true;
        if(ClipboardRetry.TrySetText(text))return true;
        ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
        return false;
    }
    void SourceStructuralKeys(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        var key=ShortcutGesture.EventKey(e,captureIme:false);
        if(key==Key.None||source.ImeComposing||source.NativeEditorCompositionActive())return;
        var modifiers=CommandModifiers();
        if(source.PendingCommitOnly||source.HasQueuedCompositionActions){
            if(StructuralFallback(key,modifiers)==null&&!IsStructuralTab(key,modifiers))return;
            e.Handled=true;
            RunAfterEditorComposition("structural key",delegate{ReplayDeferredStructuralKey(key,modifiers);},captureCommitTarget:false);
            return;
        }
        e.Handled=RunSourceStructuralKey(key,modifiers);
    }
    static bool IsStructuralTab(Key key,ModifierKeys modifiers){
        return key==Key.Tab&&(modifiers==ModifierKeys.None||modifiers==ModifierKeys.Shift);
    }
    static RoutedCommand StructuralFallback(Key key,ModifierKeys modifiers){
        if(modifiers==ModifierKeys.None||modifiers==ModifierKeys.Shift){
            if(key==Key.Enter)return modifiers==ModifierKeys.Shift?EditingCommands.EnterLineBreak:EditingCommands.EnterParagraphBreak;
            if(key==Key.Tab)return modifiers==ModifierKeys.Shift?EditingCommands.TabBackward:EditingCommands.TabForward;
            if(key==Key.Back)return EditingCommands.Backspace;
            if(key==Key.Delete&&modifiers==ModifierKeys.None)return EditingCommands.Delete;
        }else if(modifiers==ModifierKeys.Control){
            if(key==Key.Back)return EditingCommands.DeletePreviousWord;
            if(key==Key.Delete)return EditingCommands.DeleteNextWord;
        }
        return null;
    }
    void ReplayDeferredStructuralKey(Key key,ModifierKeys modifiers){
        if(source==null||source.IsReadOnly||DocumentActionBlocked||EditorOwnsComposition()||RunSourceStructuralKey(key,modifiers))return;
        var command=StructuralFallback(key,modifiers);
        if(command!=null)command.Execute(null,source.TextArea);
    }
    bool RunSourceStructuralKey(Key key,ModifierKeys modifiers){
        CommandResult result=null;
        bool tabKey=IsStructuralTab(key,modifiers);
        if(tabKey){
            source.BreakTypingRun();
            if(TabRectangle(modifiers==ModifierKeys.Shift))return true;
        }
        if(!LiveFormat)return false;
        var command=StructuralFallback(key,modifiers);
        bool back=command==EditingCommands.Backspace,delete=command==EditingCommands.Delete;
        bool enter=command==EditingCommands.EnterParagraphBreak;
        bool wordBack=command==EditingCommands.DeletePreviousWord,wordDelete=command==EditingCommands.DeleteNextWord;
        if((enter||back||delete||wordBack||wordDelete)&&MultiRowRectangle()){
            if(source.RefusesRectangleEdit()){source.BreakTypingRun();return true;}
            if(enter||!LivePreviewAttached)return false;
        }
        if((back||delete||wordBack||wordDelete)&&RectangleSelectionHelper.CollapseEmptySpace(source.TextArea))return true;
        if(enter||back||delete||wordBack||wordDelete)RectangleSelectionHelper.LinearizeSingleRow(source.TextArea);
        if(LivePreviewAttached&&(back||delete||wordBack||wordDelete)){
            command.Execute(null,source.TextArea);
            return true;
        }
        if(enter)result=SourceEnter();
        else if(tabKey)result=SourceTab(modifiers==System.Windows.Input.ModifierKeys.Shift);
        else if(back&&source.SelectionLength==0)result=SourceBackspace();
        else if(delete&&source.SelectionLength==0)result=PlanSourceDelete(source.Document,source.CaretIndex,null);
        if(result==null)return false;
        CommitKeyResult(result,enter&&source.TextArea.Selection.IsEmpty);
        return true;
    }
    void ApplyKeyResult(CommandResult result){CommitKeyResult(result,false);}
    // AvalonEdit Select flattens rectangles and moves a backward selection's caret to its end.
    void CommitKeyResult(CommandResult result,bool caretTyping){
        if(result.Edits.Count>0){ApplyCommandResultCore(result,-1,0,caretTyping:caretTyping);return;}
        source.BreakTypingRun();
        if(result.SelectionStart==source.SelectionStart&&result.SelectionLength==source.SelectionLength)return;
        source.Select(result.SelectionStart,result.SelectionLength);
    }
    CommandResult SourceEnter(){
        return SourceEnterPath(true);
    }
    CommandResult SourceEnterText(){
        return SourceEnterPath(false);
    }
    CommandResult SourceEnterPath(bool keyEnter){
        CommandResult result=PlanSourceEnter(keyEnter);
        return result!=null&&result.Edits.Count==0&&result.SelectionLength>0&&source.SelectionLength>0?KeepSelection():result;
    }
    CommandResult PlanSourceEnter(bool keyEnter){
        var document=source.Document;
        int start=source.SelectionStart,end=start+source.SelectionLength;
        if(LivePreviewAttached){
            if(!livePreview.ResolveEditThrough(end))return KeepSelection();
            CommandResult delimiter=DelimiterRowSelectionEnter();
            if(delimiter!=null)return delimiter;
            if(end>start){
                livePreview.AlignEditRange(ref start,ref end);
                var range=livePreview.PlanProtectedRange(start,end,false,true);
                if(range.Refusal!=MarkdownLivePreview.Session.SelectionRefusal.None)return KeepSelection();
                end=range.End;
                if(end==start)return EnterAtProtectedBoundary(document,start,keyEnter,documentNewline);
                CommandResult boundary=MarkdownTableCommands.ReplaceBoundarySelection(document,start,end-start,
                    NewlineConverter.ForLine(document,document.GetLineByOffset(start),documentNewline),livePreview.EditableTableCellCount);
                if(boundary!=null)return boundary;
            }
            if(end==start){
                int below=livePreview.LeaveBlockFrame(start);
                if(below!=start)return EnterAtProtectedBoundary(document,below,keyEnter,documentNewline);
            }
            int drawnCells=-1;
            if(livePreview.Options.HideMarkers){
                var caretLine=document.GetLineByOffset(start);
                var caretInfo=livePreview.Info(caretLine);
                if(caretInfo!=null&&caretInfo.Table&&!caretInfo.Delimiter)drawnCells=livePreview.EditableTableCellCount(caretLine);
            }
            CommandResult table=MarkdownTableCommands.EnterOutsideTable(document,start,end-start,keyEnter,drawnCells);
            if(table!=null)return table;
            CommandResult cell=MarkdownTableCommands.EnterInCell(document,start,end-start,SourceRowCells(start),InlineEnterCellColumn(),livePreview.EditableTableCellCount);
            if(cell!=null)return cell;
            if(end==start&&!source.ImeBusy){
                CommandResult inline=InlineEnter(keyEnter);
                if(inline!=null)return inline;
            }
        }
        CommandResult structural=MarkdownStructuralInput.Enter(document,start,end-start,keyEnter,true,documentNewline);
        if(!LivePreviewAttached||end<=start||structural==null)return structural;
        return livePreview.BalanceStructuralSelection(structural,start,end,true);
    }
    internal static CommandResult EnterAtProtectedBoundary(TextDocument document,int start,bool keyEnter,string selectedNewline){
        CommandResult result=MarkdownStructuralInput.Enter(document,start,0,keyEnter,true,selectedNewline);
        if(result!=null)return result;
        string newline=NewlineConverter.ForLine(document,document.GetLineByOffset(start),selectedNewline);
        result=new CommandResult {SelectionStart=start+newline.Length};
        result.Add(start,0,newline);
        return result;
    }
    CommandResult DelimiterRowSelectionEnter(){
        if(source.SelectionLength<=0)return null;
        var document=source.Document;
        int start=Math.Max(0,Math.Min(source.SelectionStart,document.TextLength));
        int end=Math.Min(start+source.SelectionLength,document.TextLength);
        if(end<=start)return null;
        var first=document.GetLineByOffset(start);
        var last=document.GetLineByOffset(end-1);
        if(first.LineNumber!=last.LineNumber)return null;
        var info=livePreview==null?null:livePreview.Info(first);
        if(info==null||!info.Delimiter)return null;
        CommandResult result=new CommandResult();
        result.SelectionStart=source.SelectionStart;
        result.SelectionLength=source.SelectionLength;
        return result;
    }
    CommandResult InlineEnter(bool keyEnter){
        var document=source.Document;
        int offset=Math.Max(0,Math.Min(source.CaretIndex,document.TextLength));
        var line=document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null||!info.StateKnown||info.Code||info.Table||info.Delimiter||info.SetextUnderline>0)return null;
        if(info.Text==null||info.Text.Length!=line.Length)return null;
        int relative=offset-line.Offset;
        if(livePreview.Options!=null&&!livePreview.Options.HideMarkers&&InsideMarkerRun(info,relative))return null;
        var spans=MarkdownInlineSpans.Build(info,info.Text);
        int settled=MarkdownInlineSpans.StepOut(spans,info.Text,relative);
        bool moved=settled!=relative;
        if(moved){
            offset=line.Offset+settled;
            relative=settled;
        }
        string closing,opening;
        int left,right,openingSuffixLen=0;
        bool splitPairs=MarkdownInlineSpans.Split(spans,info.Text,relative,out left,out right,out closing,out opening,out openingSuffixLen);
        if(!splitPairs){
            if(!moved&&!MarkdownInlineSpans.TouchesMarker(spans,relative))return null;
            closing="";opening="";left=relative;right=relative;openingSuffixLen=0;
            while(right<info.Text.Length&&(info.Text[right]==' '||info.Text[right]=='\t'))right++;
        }
        int spaceStart=relative;
        while(spaceStart>left&&MarkdownLivePreview.IsInlineFlankingWhitespace(info.Text[spaceStart-1]))spaceStart--;
        string leftSpace=info.Text.Substring(spaceStart,relative-spaceStart),rightSpace="";
        int tail=right;
        string codeLeft="",codeRight="";int codeLead=0;
        if(splitPairs)SplitInlineCode(spans,info.Text,relative,ref left,ref right,ref closing,ref opening,out codeLeft,out codeRight,out codeLead);
        if(codeRight.Length==0&&opening.Length>0&&right<info.Text.Length&&info.Text[right]=='~'&&AllChar(opening,'~')){
            int tildes=opening.Length;
            while(right+tildes-opening.Length<info.Text.Length&&info.Text[right+tildes-opening.Length]=='~')tildes++;
            if(tildes>=3)codeRight="\\";
        }
        int editOffset=line.Offset+left,editLength=right-left;
        CommandResult inherited=MarkdownStructuralInput.Enter(document,offset,0,keyEnter,false,documentNewline,line.Offset+tail);
        if(!splitPairs&&inherited!=null){
            bool insertion=false;
            for(int i=0;i<inherited.Edits.Count;i++)if(inherited.Edits[i].Offset==offset&&inherited.Edits[i].Length==0)insertion=true;
            if(!insertion)return inherited;
        }
        if(inherited!=null){
            for(int i=0;i<inherited.Edits.Count;i++){
                SourceEdit edit=inherited.Edits[i];
                if(edit.Offset!=offset||edit.Length!=0)continue;
                if(codeLeft.Length>0)for(int j=0;j<inherited.Edits.Count;j++)if(j!=i&&inherited.Edits[j].Offset<editOffset+editLength&&inherited.Edits[j].Offset+inherited.Edits[j].Length>editOffset)return null;
                string inserted=codeLeft+closing+leftSpace+(edit.Text==null?"":edit.Text)+rightSpace+opening+codeRight;
                inherited.Edits[i]=new SourceEdit(editOffset,editLength,inserted);
                inherited.SelectionStart=editOffset+inserted.Length-codeRight.Length-openingSuffixLen+codeLead;
                inherited.SelectionLength=0;
                inherited.SortEdits();
                return inherited;
            }
        }
        var result=new CommandResult();
        string newline=NewlineConverter.ForLine(document,line,documentNewline);
        string split=codeLeft+closing+leftSpace+newline+rightSpace+opening+codeRight;
        result.Add(editOffset,editLength,split);
        result.SelectionStart=editOffset+split.Length-codeRight.Length-openingSuffixLen+codeLead;
        result.SelectionLength=0;
        result.SortEdits();
        return result;
    }
    internal static void SplitInlineCode(List<MarkdownInlineSpans.Span> spans,string text,int relative,ref int left,ref int right,ref string closing,ref string opening,out string codeLeft,out string codeRight,out int codeLead){
        codeLeft="";codeRight="";codeLead=0;
        foreach(var span in spans){
            if(span.Kind!=MarkdownInlineSpans.SpanKind.Code||span.CloseLen<=0||!(span.OpenStart<relative&&span.CloseStart>relative))continue;
            int inner=span.OpenStart+span.OpenLen,pad=MarkdownInlineSpans.CodePadding(text,inner,span.CloseStart);
            if(left<inner+pad||right>span.CloseStart-pad||!closing.StartsWith(span.CloseText,StringComparison.Ordinal)||!opening.EndsWith(span.OpenText,StringComparison.Ordinal))return;
            string leftBody=text.Substring(inner+pad,left-inner-pad),rightBody=text.Substring(right,span.CloseStart-pad-right);
            if(leftBody.Trim().Length==0||rightBody.Trim().Length==0)return;
            codeLeft=MarkdownWriter.Code(leftBody);codeRight=MarkdownWriter.Code(rightBody);codeLead=(codeRight.Length-rightBody.Length)/2;
            closing=closing.Substring(span.CloseLen);opening=opening.Substring(0,opening.Length-span.OpenLen);
            left=span.OpenStart;right=span.CloseStart+span.CloseLen;
            return;
        }
    }
    int InlineEnterCellColumn(){
        if(!LivePreviewAttached||livePreview==null||source==null||source.SelectionLength>0||source.ImeBusy)return -1;
        var document=source.Document;
        int offset=Math.Max(0,Math.Min(source.CaretIndex,document.TextLength));
        var line=document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null||!info.Table||info.Delimiter||info.Code||info.Text==null)return -1;
        int relative=offset-line.Offset;
        if(livePreview.Options!=null&&!livePreview.Options.HideMarkers&&InsideMarkerRun(info,relative))return -1;
        var spans=MarkdownInlineSpans.Build(info,info.Text);
        int settled=MarkdownInlineSpans.StepOut(spans,info.Text,relative);
        if(settled!=relative||MarkdownInlineSpans.TouchesMarker(spans,relative))return settled;
        return -1;
    }
    static bool AllChar(string text,char ch){
        for(int i=0;i<text.Length;i++)if(text[i]!=ch)return false;
        return text.Length>0;
    }
    static bool InsideMarkerRun(MarkdownLivePreview.LineInfo info,int relative){
        foreach(MarkdownLivePreview.Replacement marker in info.Replacements){
            if(marker.Kind!=MarkdownLivePreview.ReplacementKind.Hidden||marker.Length<=0||marker.Prefix)continue;
            if(marker.Start<relative&&relative<marker.Start+marker.Length)return true;
        }
        return false;
    }
    List<MarkdownLivePreview.Cell> SourceRowCells(int offset){
        if(!LivePreviewAttached||source==null)return null;
        var document=source.Document;
        offset=Math.Max(0,Math.Min(offset,document.TextLength));
        var line=document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null||!info.Table||info.Delimiter||info.Cells==null||info.Cells.Count==0)return null;
        return livePreview.EditableCells(line,info);
    }
    List<MarkdownLivePreview.Cell> PasteRowCells(TextDocument document,int offset){
        if(document==null||!LivePreviewAttached||livePreview==null)return null;
        offset=Math.Max(0,Math.Min(offset,document.TextLength));
        var line=document.GetLineByOffset(offset);
        var info=livePreview.Info(line);
        if(info==null||!info.Table||info.Delimiter)return null;
        string text=document.GetText(line.Offset,line.Length);
        if(info.Cells!=null&&info.Cells.Count>0&&String.Equals(info.Text,text,StringComparison.Ordinal))return livePreview.EditableCells(line,info);
        List<MarkdownLivePreview.Cell> raw=MarkdownTableCommands.CellsAt(document,offset);
        if(raw==null||raw.Count==0)return raw;
        int limit=livePreview.EditableTableCellCount(line);
        return limit>0&&limit<raw.Count?raw.GetRange(0,limit):raw;
    }
    bool CaretInCellText(TextDocument document,int offset){
        if(document==null||offset<0||offset>document.TextLength)return false;
        var line=document.GetLineByOffset(offset);
        int relative=offset-line.Offset;
        var cells=MarkdownTableCommands.CellsAt(document,offset);
        if(cells==null||cells.Count==0)return false;
        if(MarkdownTableCommands.CellIndexAtPadding(document.GetText(line.Offset,line.Length),cells,relative)<0)return false;
        if(LivePreviewAttached&&livePreview!=null){
            var info=livePreview.Info(line);
            if(info!=null&&info.Replacements!=null){
                foreach(MarkdownLivePreview.Replacement marker in info.Replacements){
                    if(marker.Kind!=MarkdownLivePreview.ReplacementKind.Hidden||marker.Length<=0)continue;
                    if(marker.Start<relative&&relative<marker.Start+marker.Length)return false;
                }
            }
        }
        return true;
    }
    bool SelectionTouchesDelimiter(){
        return LivePreviewAttached&&livePreview!=null&&source!=null&&source.SelectionLength>0&&livePreview.SelectionTouchesDelimiter();
    }
    bool DelimiterLineAt(int offset){
        if(!LivePreviewAttached||source==null)return false;
        var document=source.Document;
        var line=document.GetLineByOffset(Math.Max(0,Math.Min(offset,document.TextLength)));
        var info=livePreview.Info(line);
        return info!=null&&info.Delimiter;
    }
    CommandResult SourceTab(bool shift){
        if(TabRectangle(shift))return KeepSelection();
        RectangleSelectionHelper.LinearizeSingleRow(source.TextArea);
        int length=source.SelectionLength;
        int start=length>0?source.SelectionStart:source.CaretIndex;
        return LivePreviewAttached?livePreview.PlanTab(start,length,shift):MarkdownStructuralInput.Tab(source.Document,start,length,shift);
    }
    bool TabRectangle(bool shift){
        if(!MultiRowRectangle())return false;
        if(!editing||source.IsReadOnly||documentOperationBusy||source.ImeBusy)return true;
        if(!PlainText&&source.RefusesRectangleEdit())return true;
        if(!RectangleSelectionHelper.ApplyTabEdit(source,(RectangleSelection)source.TextArea.Selection,shift,LivePreviewAttached))ShowRectangleRefusalNotice();
        return true;
    }
    void SourceTabExecuted(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        bool shift=e.Command==System.Windows.Documents.EditingCommands.TabBackward;
        if((shift||e.Command==System.Windows.Documents.EditingCommands.TabForward)&&TabRectangle(shift))e.Handled=true;
    }
#if PROBES
    internal bool SourceTabPathProbe(bool shift){
        if(TabRectangle(shift))return true;
        if(!LiveFormat||source==null)return false;
        CommandResult result=SourceTab(shift);
        if(result==null)return false;
        ApplyKeyResult(result);
        source.Focus();
        return true;
    }
#endif
    CommandResult SourceBackspace(){
        return MarkdownStructuralInput.Backspace(source.Document,source.CaretIndex,false)
            ?? MarkdownStructuralInput.JoinOrdered(source.Document,source.CaretIndex,true,LivePreviewAttached&&hideMarkers);
    }
    internal static CommandResult PlanSourceDelete(TextDocument document,int caret,MarkdownLivePreview.Session session){
        return MarkdownStructuralInput.JoinOrdered(document,caret,false,session!=null&&session.Options.HideMarkers);
    }
    CommandResult KeepSelection(){
        CommandResult kept=new CommandResult();
        kept.SelectionStart=source.SelectionStart;
        kept.SelectionLength=source.SelectionLength;
        return kept;
    }
    void SourceSettingData(object sender,System.Windows.DataObjectSettingDataEventArgs e){
        // AvalonEdit can omit the first rectangle row from HTML and builds it before exposing drag status.
        if(e.Format==System.Windows.DataFormats.Html&&(!PlainText||MultiRowRectangle()))e.CancelCommand();
    }
    bool CopyRectanglePayload(System.Windows.IDataObject data,RectangleSelection rectangle,bool drag,int length){
        string markdown=RectangleSelectionHelper.BuildRectangleText(rectangle,source.Document);
        RectangleSelectionHelper.WriteRectangleDataObject(data,markdown,true);
        if(drag||length>MarkdownClipboard.MaxCopyChars)return true;
        string readable=MarkdownClipboard.CanonicalNewlines(ReadableRectangleText());
        MarkdownClipboard.PayloadKind kind=PlainText?MarkdownClipboard.PayloadKind.Literal:MarkdownClipboard.PayloadKind.InlineMarkdown;
        return MarkdownClipboard.Set(data,markdown,kind.WithPlainText(readable));
    }
    void SourceCopyToClipboard(object sender,System.Windows.DataObjectCopyingEventArgs e){
        if(e.CommandCancelled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        SourceCopying(sender,e);
        if(e.CommandCancelled||e.IsDragDrop&&!LivePreviewAttached)return;
        e.CancelCommand();
        if(e.IsDragDrop){DragKeepingSource(source.TextArea,e.DataObject);return;}
        var data=e.DataObject as System.Windows.DataObject;
        if(data==null||!ClipboardRetry.TrySetDataObject(data))ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
    }
#if PROBES
    internal static Func<System.Windows.IDataObject,System.Windows.DragDropEffects,System.Windows.DragDropEffects> DragLoopHook;
#endif
    static void DragKeepingSource(TextArea area,System.Windows.IDataObject data){
        var document=area.Document;var version=document.Version;var caret=area.Caret.Position;
        var allowed=System.Windows.DragDropEffects.All;
        foreach(var segment in area.Selection.Segments){
            var deletable=new List<ISegment>(area.ReadOnlySectionProvider.GetDeletableSegments(segment));
            if(deletable.Count!=1||deletable[0].Offset!=segment.StartOffset||deletable[0].EndOffset!=segment.EndOffset)allowed&=~System.Windows.DragDropEffects.Move;
        }
        using(area.AllowCaretOutsideSelection()){
            System.Windows.DragDropEffects effect;
            try{
#if PROBES
                if(DragLoopHook!=null)effect=DragLoopHook(data,allowed);
                else
#endif
                effect=System.Windows.DragDrop.DoDragDrop(area,data,allowed);
            }catch(System.Runtime.InteropServices.COMException){return;}
            if(effect==System.Windows.DragDropEffects.None&&Object.ReferenceEquals(area.Document,document)&&Object.ReferenceEquals(document.Version,version))area.Caret.Position=caret;
        }
    }
    void SourceCopying(object sender,System.Windows.DataObjectCopyingEventArgs e){
        if(source==null||source.Document==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        bool rectangle=MultiRowRectangle();
        if(rectangle){
            var box=(RectangleSelection)source.TextArea.Selection;
            int size=box.Length;
            if(size>0){if(!CopyRectanglePayload(e.DataObject,box,e.IsDragDrop,size))e.CancelCommand();return;}
        }
        if(e.IsDragDrop)return;
        int start=source.SelectionStart,length=rectangle?0:source.SelectionLength;
        if(length==0&&source.Options.CutCopyWholeLine&&source.Document.TextLength>0){
            DocumentLine line=source.Document.GetLineByOffset(Math.Min(source.CaretIndex,source.Document.TextLength));
            start=line.Offset;length=line.TotalLength;
        }
        if(length<=0||length>MarkdownClipboard.MaxCopyChars)return;
        if(!WriteCopyFormats(e.DataObject,start,length))e.CancelCommand();
    }
    bool WriteCopyFormats(System.Windows.IDataObject data,int start,int length){
        var sourceDocument=source.Document;
        bool live=LivePreviewAttached&&!PlainText;
        var first=live?sourceDocument.GetLineByOffset(start):null;
        var firstBlock=live?MarkdownPlainText.BlockAtKnown(sourceDocument,first):new MarkdownLivePreview.LineBlockInfo();
        bool extendPrefix=live&&(!firstBlock.StateKnown||firstBlock.Kind!=MarkdownLivePreview.LineBlockKind.Code);
        bool startsWithList=false;
        string original=PlainText?sourceDocument.GetText(start,length):MarkdownClipboard.LiveSelection(sourceDocument,start,length,extendPrefix,out startsWithList);
        if(original==null||original.Length>MarkdownClipboard.MaxCopyChars)return true;
        if(original.Length==0)return false;
        string markdown=MarkdownClipboard.CanonicalNewlines(original);
        bool wholeLines=live&&CompleteCopyLines(sourceDocument,start,length);
        var segments=wholeLines&&original.Length==length
            ?MarkdownClipboard.WholeLineSegments(markdown,first.LineNumber,firstBlock,length==sourceDocument.TextLength):null;
        if(!PlainText&&segments==null)segments=MarkdownPlainText.ClassifySelection(sourceDocument,start,length,extendPrefix);
        string imageLabel=T("[이미지: ");
        MarkdownClipboard.PayloadKind payloadKind=MarkdownPlainText.SelectionPayloadKind(segments,PlainText,markdown);
        bool pureInlineCode=segments!=null&&segments.Count==1&&segments[0].PureInlineCode;
        var documentLinks=live?MarkdownLivePreview.CopyReferenceDestinations(sourceDocument,segments):null;
        string[] lines=null;
        string plainRendered=markdown;
        if(live&&(payloadKind!=MarkdownClipboard.PayloadKind.Literal||pureInlineCode)){
            if(!wholeLines)plainRendered=ReadableRangeText(start,length,extendPrefix);
            else if(segments.Count==1&&segments[0].Kind==MarkdownPlainText.SelectionSegmentKind.Markdown&&
                (documentLinks==null||documentLinks.Count==0&&!(documentLinks is MarkdownLivePreview.CopyReferences))&&
                segments[0].Text.IndexOf("]:",StringComparison.Ordinal)<0){
                string text=segments[0].Text;
                lines=MarkdownPlainText.ExportLines(text,text.Length);
                plainRendered=new MarkdownPlainText.ModeSource(text,lines).Plain(imageLabel,false,new ReferenceTable(),MarkdownPlainText.SegmentLineOffset(segments[0],0));
            }else plainRendered=MarkdownPlainText.ConvertSegments(segments,imageLabel,documentLinks);
        }
        if(copyingForCut&&OmitsHiddenCells(segments)){
            original=source.Document.GetText(start,length);
            markdown=MarkdownClipboard.CanonicalNewlines(original);
            payloadKind=MarkdownClipboard.PayloadKind.BlockMarkdown;
            startsWithList=false;
        }
        if(!MarkdownClipboard.Set(data,markdown,payloadKind.WithStartsWithList(startsWithList).WithPlainText(plainRendered)))return false;
        MarkdownClipboard.SetTextFormats(data,MarkdownClipboard.UnicodeText(original,markdown));
        if(!LivePreviewAttached)return true;
        try{
            string rtf=Markdown.ClipboardRtf(segments,fontSize,family,imageLabel,documentLinks,lines);
            if(rtf!=null){data.SetData(System.Windows.DataFormats.Rtf,rtf);return true;}
            System.Windows.Documents.FlowDocument document=Markdown.ParseSegmentsForRichCopy(
                segments,fontSize,family,Brushes.Black,false,DocumentAssetBasePath(),imageLabel,documentLinks);
            using(var stream=new MemoryStream()){
                new System.Windows.Documents.TextRange(document.ContentStart,document.ContentEnd).Save(stream,System.Windows.DataFormats.Rtf);
                data.SetData(System.Windows.DataFormats.Rtf,System.Text.Encoding.ASCII.GetString(stream.GetBuffer(),0,checked((int)stream.Length)));
            }
        }catch(ArgumentException){}catch(IOException){}catch(InvalidOperationException){}
        return true;
    }
    System.Windows.DataObject MovePayload(TextDocument document,int start,int length){
        if(length<=0||start<0||start>document.TextLength-length||length>MarkdownClipboard.MaxCopyChars)return null;
        string raw=MarkdownClipboard.CanonicalNewlines(document.GetText(start,length));
        bool startsWithList=false;
        List<MarkdownPlainText.SelectionSegment> segments=null;
        if(!PlainText){
            if(MarkdownClipboard.LiveSelection(document,start,length,false,out startsWithList)==null)return null;
            segments=MarkdownPlainText.ClassifySelection(document,start,length,false);
        }
        MarkdownClipboard.PayloadKind kind=MarkdownPlainText.SelectionPayloadKind(segments,PlainText,raw);
        if(OmitsHiddenCells(segments)){kind=MarkdownClipboard.PayloadKind.BlockMarkdown;startsWithList=false;}
        var data=new System.Windows.DataObject();
        if(!MarkdownClipboard.Set(data,raw,kind.WithStartsWithList(startsWithList).WithPlainText(raw)))return null;
        MarkdownClipboard.SetTextFormats(data,raw.Replace("\n","\r\n"));
        return data;
    }
    void SourceTextEntering(object sender,System.Windows.Input.TextCompositionEventArgs e){
        if(e.Handled||!LiveFormat||source==null)return;
        if(MultiRowRectangle()){
            if(LivePreviewAttached&&livePreview!=null&&!String.IsNullOrEmpty(e.Text)){
                var range=source.TextArea.Selection.SurroundingSegment;
                if(range!=null)e.Handled=livePreview.TryGuardedReplace(range.Offset,range.Length,e.Text,MarkdownLivePreview.EditOrigin.Typing)!=MarkdownLivePreview.GuardOutcome.PassThrough;
            }else if(source.RefusesRectangleEdit()){e.Handled=true;source.EndTypingRun();}
            return;
        }
        RectangleSelectionHelper.LinearizeSingleRow(source.TextArea);
        if(LivePreviewAttached&&!livePreview.ResolveEditThrough(source.SelectionStart+source.SelectionLength)){
            e.Handled=true;source.EndTypingRun();return;
        }
        if(WrapTypingStyle(e.Text)){e.Handled=true;return;}
        if(e.Text==" "){
            if(source.ImeBusy||!LivePreviewAttached)return;
            CommandResult marker=MarkdownStructuralInput.AutoFormatListMarker(source.Document,source.SelectionStart,source.SelectionLength);
            if(marker==null)return;
            e.Handled=true;
            source.EndTypingRun();
            ApplyCommandResultCore(marker,-1,0,caretTyping:source.TextArea.Selection.IsEmpty);
            return;
        }
        if(e.Text!="\r"&&e.Text!="\n"&&e.Text!="\r\n")return;
        CommandResult result=SourceEnterText();
        if(result==null)return;
        e.Handled=true;
        CommitKeyResult(result,source.TextArea.Selection.IsEmpty);
    }
    void SourcePreviewDrop(object sender,System.Windows.DragEventArgs e){
        if(source!=null)source.NoteInactiveImeFocus();try{SourcePreviewDropCore(sender,e);}catch(System.Runtime.InteropServices.ExternalException){e.Effects=System.Windows.DragDropEffects.None;e.Handled=true;}catch(System.Runtime.InteropServices.InvalidComObjectException){e.Effects=System.Windows.DragDropEffects.None;e.Handled=true;}
    }
    void SourcePreviewDropCore(object sender,System.Windows.DragEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        System.Windows.IDataObject dropped=e.Data;
        if(dropped!=null&&dropped.GetDataPresent(System.Windows.DataFormats.FileDrop)){
            var droppedFiles=dropped.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if(droppedFiles!=null&&droppedFiles.Length>0&&AcceptSourceImageDrop(droppedFiles,e.GetPosition(source.TextArea.TextView))){
                e.Effects=System.Windows.DragDropEffects.Copy;e.Handled=true;return;
            }
        }
        int moveAt;
        bool boxDrop=dropped!=null&&dropped.GetDataPresent(RectangleSelection.RectangularSelectionDataType,false);
        if(InternalMoveTarget(e,out moveAt)){
            e.Effects=System.Windows.DragDropEffects.None;e.Handled=true;
            try{
                if(moveAt<0)return;
                RectangleSelectionHelper.LinearizeSingleRow(source.TextArea);
                var box=source.TextArea.Selection as RectangleSelection;
                bool moved;
                if(box!=null)moved=boxDrop&&MoveRectangleTo(box,moveAt);
                else{
                    if(LivePreviewAttached&&livePreview!=null)moveAt=livePreview.SnapInsertOffset(moveAt);
                    moved=MoveSelectionTo(moveAt);
                }
                if(moved)e.Effects=System.Windows.DragDropEffects.Copy;
            }finally{
                source.ClearDragSource();
            }
            return;
        }
        if(!LiveFormat||!LivePreviewAttached)return;
        var data=e.Data;
        if(data==null)return;
        bool rich=data.GetDataPresent(System.Windows.DataFormats.Html)||data.GetDataPresent(System.Windows.DataFormats.Rtf)||
            data.GetDataPresent(MarkdownClipboard.Format)||PasteSpreadsheetRange(data);
        bool textPresent=data.GetDataPresent(System.Windows.DataFormats.UnicodeText)||data.GetDataPresent(System.Windows.DataFormats.Text);
        if(!rich&&!textPresent)return;
        if(DocumentActionBlocked){e.Effects=System.Windows.DragDropEffects.None;e.Handled=true;return;}
        int at=DropOffset(e.GetPosition(source.TextArea.TextView));
        if(boxDrop&&textPresent&&!rich){
            string value=(data.GetDataPresent(System.Windows.DataFormats.UnicodeText)?data.GetData(System.Windows.DataFormats.UnicodeText):data.GetData(System.Windows.DataFormats.Text)) as string;
            bool copied=editing&&!documentOperationBusy&&!source.ImeBusy&&
                (e.AllowedEffects&System.Windows.DragDropEffects.Copy)!=0&&!String.IsNullOrEmpty(value)&&
                TryPasteRowsAtOffset(RectangleSelectionHelper.SplitRows(value),at,false);
            e.Effects=copied?System.Windows.DragDropEffects.Copy:System.Windows.DragDropEffects.None;e.Handled=true;return;
        }
        if((e.AllowedEffects&System.Windows.DragDropEffects.Copy)==0)return;
        if(!PasteDropAt(data,false,at))return;
        e.Effects=System.Windows.DragDropEffects.Copy;e.Handled=true;
    }
    bool PasteDropAt(System.Windows.IDataObject data,bool plain,int at){
        if(!CanRunFormatCommand||source.IsReadOnly)return false;
        var snapshot=CapturePaste(data,plain);
        if(snapshot==null)return false;
        if(snapshot.Value==null&&data.GetDataPresent(System.Windows.DataFormats.Text))
            snapshot.Value=data.GetData(System.Windows.DataFormats.Text) as string;
        if(snapshot.Value==null&&!snapshot.HasHtml&&!snapshot.HasRtf&&snapshot.Markdown==null)return false;
        var target=source.Document.CreateAnchor(at);
        target.MovementType=AnchorMovementType.AfterInsertion;
        RunAfterEditorComposition("paste drop",delegate{
            if(!CanRunFormatCommand||source.IsReadOnly||target.IsDeleted)return;
            snapshot.DroppedBelow=BelowDrawnBlock(target.Offset);
            source.Select(target.Offset,0);
            PasteCaptured(snapshot,plain);
        });
        return true;
    }
    bool InternalMoveTarget(System.Windows.DragEventArgs e,out int at){
        at=-1;
        if(source==null||String.IsNullOrEmpty(source.DragSourceToken))return false;
        System.Windows.IDataObject data=e.Data;
        if(data==null)return false;
        if((e.AllowedEffects&System.Windows.DragDropEffects.Move)!=System.Windows.DragDropEffects.Move)return false;
        if((e.KeyStates&System.Windows.DragDropKeyStates.ControlKey)!=0)return false;
        string token=data.GetData(SourceEditor.DragTokenFormat) as string;
        if(String.IsNullOrEmpty(token)||!String.Equals(token,source.DragSourceToken,StringComparison.Ordinal))return false;
        if(!CodeMode||!editing||documentOperationBusy||!source.DragSourceActive()||
            !data.GetDataPresent(System.Windows.DataFormats.UnicodeText)||!DragTextMatches(data))return true;
        at=DropOffset(e.GetPosition(source.TextArea.TextView));
        return true;
    }
    int DropOffset(System.Windows.Point point){
        var view=source.TextArea.TextView;
        if(view.VisualLinesValid){
            var hit=view.GetPositionFloor(point+view.ScrollOffset);
            if(hit.HasValue)return source.Document.GetOffset(hit.Value.Location);
        }
        return point.Y<0?0:source.Document.TextLength;
    }
    bool DragTextMatches(System.Windows.IDataObject data){
        string offered=data.GetData(System.Windows.DataFormats.UnicodeText) as string;
        if(offered==null)return false;
        var box=source.TextArea.Selection as RectangleSelection;
        if(box!=null&&MultiRowRectangle())return MarkdownClipboard.CanonicalNewlines(offered)==RectangleSelectionHelper.BuildRectangleText(box,source.Document);
        return Canonical(offered)==Canonical(source.Document.GetText(source.DragSourceStart,source.DragSourceLength));
    }
    bool MoveRectangleTo(RectangleSelection box,int at){
        if(source.IsReadOnly||source.ImeBusy)return false;
        var document=source.Document;
        var rows=RectangleSelectionHelper.SplitRows(RectangleSelectionHelper.BuildRectangleText(box,document));
        if(source.RefusesRectangleEdit())return false;
        int caret;
        var edits=PlanRowsAt(rows,at,false,BelowDrawnBlock(at),null,out caret);
        if(edits==null||edits.Count==0)return false;
        int destination=0;
        foreach(var slice in box.Segments){
            if(slice.Length==0)continue;
            if(at>=slice.StartOffset&&at<=slice.EndOffset)return false;
            while(destination<edits.Count&&edits[destination].Offset<slice.StartOffset)destination++;
            if(destination<edits.Count&&edits[destination].Offset<slice.EndOffset)return false;
        }
        foreach(var slice in box.Segments){
            if(slice.Length==0)continue;
            if(slice.EndOffset<=at)caret-=slice.Length;
            edits.Add(new SourceEdit(slice.StartOffset,slice.Length,""));
        }
        edits.Sort(delegate(SourceEdit a,SourceEdit b){return a.Offset.CompareTo(b.Offset);});
        return RectangleSelectionHelper.ApplyEdits(source,edits,delegate{source.Select(caret,0);});
    }
    internal bool MoveSelectionTo(int at){
        if(source==null||!CodeMode||!editing||documentOperationBusy)return false;
        if(!source.DragSourceActive())return false;
        var document=source.Document;
        int start=source.DragSourceStart,length=source.DragSourceLength;
        if(start<0||length<=0||start+length>document.TextLength)return false;
        if(at<0||at>document.TextLength)return false;
        RectangleSelectionHelper.LinearizeSingleRow(source.TextArea);
        if(source.TextArea.Selection is RectangleSelection)return false;
        if(LivePreviewAttached&&livePreview!=null){
            if(!livePreview.ResolveEditThrough(Math.Max(at,start+length)))return false;
            int widenedStart,widenedEnd;
            if(livePreview.WidenMoveRange(start,length,out widenedStart,out widenedEnd)){start=widenedStart;length=widenedEnd-widenedStart;}
            if(at>=start&&at<=start+length)return false;
            int cellDrop;List<MarkdownLivePreview.Cell> destinationCells;
            if(TableDropCells(at,out cellDrop,out destinationCells)){
                if(destinationCells==null||destinationCells.Count==0){source.ClearDragSource();return true;}
                at=cellDrop;
            }
            return MoveSelectionThroughOwners(start,length,at);
        }
        if(at>=start&&at<=start+length)return false;
        string dragged=document.GetText(start,length);
        SourceEdit insert=new SourceEdit(at,0,dragged);
        var result=new CommandResult();
        int removedBeforeInsert=start<insert.Offset?length:0;
        result.Add(start,length,string.Empty);
        result.Add(insert.Offset,insert.Length,insert.Text);
        result.SortEdits();
        int target=insert.Offset-removedBeforeInsert;
        result.SelectionStart=target;
        result.SelectionLength=insert.Text.Length;
        source.ClearDragSource();
        int lengthBefore=document.TextLength,lengthExpected=lengthBefore;
        foreach(SourceEdit part in result.Edits)lengthExpected+=part.Text.Length-part.Length;
        ApplyCommandResult(result,start,length);
        var check=source.Document;
        if(lengthExpected!=lengthBefore&&check.TextLength==lengthExpected)return true;
        if(target<0||target>check.TextLength||insert.Text.Length>check.TextLength-target)return false;
        return source.SelectionStart==target&&source.SelectionLength==insert.Text.Length&&check.GetText(target,insert.Text.Length)==insert.Text;
    }
    bool MoveSelectionThroughOwners(int start,int length,int at){
        if(at>=start&&at<=start+length)return false;
        if(source.IsReadOnly||source.ImeBusy){source.ClearDragSource();return true;}
        var document=source.Document;var session=livePreview;var area=source.TextArea;
        int beforeStart=source.SelectionStart,beforeLength=source.SelectionLength,beforeCaret=source.CaretIndex;
        string lead;
        bool below=session.BelowDrawnBlock(at,document.GetText(start,length),out lead);
        var target=document.CreateAnchor(at);
        var beforeMove=document.CreateSnapshot();
        var changes=new List<DocumentHistory.Edit>();
        EventHandler<DocumentChangeEventArgs> record=delegate(object sender,DocumentChangeEventArgs change){
            changes.Add(new DocumentHistory.Edit {At=change.Offset,Removed=change.RemovedText.Text,Inserted=change.InsertedText.Text});
        };
        System.Windows.DataObject payload=null;
        Func<bool> copy=delegate{
            if(payload!=null)return true;
            int from=source.SelectionStart,count=source.SelectionLength;
            if(count<=0)return false;
            payload=MovePayload(document,from,count);
            return payload!=null;
        };
        Func<bool> previousCopy=session.HostCutCopy;
        bool previousTyped=applyingTypedRun,previousDefer=session.DeferStructureGate,committed=false;int movedStart=0,movedEnd=0;
        source.Select(start,length);source.BreakTypingRun();
        document.BeginUpdate();
        document.Changed+=record;
        try{
            session.DeferStructureGate=true;
            session.HostCutCopy=copy;
            var cut=session.TryGuardedReplace(start,length,string.Empty,MarkdownLivePreview.EditOrigin.Cut);
            if(cut==MarkdownLivePreview.GuardOutcome.PassThrough&&copy())area.Selection.ReplaceSelectionWithText(string.Empty);
            session.HostCutCopy=previousCopy;
            if(cut!=MarkdownLivePreview.GuardOutcome.Refused&&payload!=null&&changes.Count>0&&!target.IsDeleted&&CutStaysInside(changes,start,length)){
                int drop=target.Offset;string newline=string.Empty;
                if(below){
                    newline=NewlineConverter.ForLine(document,document.GetLineByOffset(drop),documentNewline);
                    document.Insert(drop,newline);drop+=newline.Length;
                }
                source.Select(drop,0);
                string value=payload.GetData(System.Windows.DataFormats.UnicodeText) as string;
                var beforePaste=document.CreateSnapshot();int firstPasteChange=changes.Count;
                applyingTypedRun=true;
                try{LivePasteCore(payload,false,value,false);}finally{applyingTypedRun=previousTyped;}
                committed=MovePasteChanged(beforePaste,document,changes,firstPasteChange,out movedStart,out movedEnd);
                int pasteEnd=source.SelectionStart+source.SelectionLength;
                if(committed&&pasteEnd>movedStart&&pasteEnd<movedEnd)movedEnd=pasteEnd;
                if(committed&&below&&lead.Length==0&&drop<document.TextLength&&(document.GetCharAt(drop)=='\r'||document.GetCharAt(drop)=='\n')){
                    document.Remove(drop-newline.Length,newline.Length);
                    movedStart-=newline.Length;movedEnd-=newline.Length;
                }
                if(committed&&session.StructureGate(beforeMove,changes)){committed=false;ShowPasteStructureRefusal();}
            }
        }catch(Exception error){ReportCommandFailure(error);}
        finally{
            document.Changed-=record;
            session.HostCutCopy=previousCopy;session.DeferStructureGate=previousDefer;applyingTypedRun=previousTyped;
            try{
                if(!committed){
                    for(int i=changes.Count-1;i>=0;i--){var edit=changes[i];document.Replace(edit.At,edit.Inserted.Length,edit.Removed);}
                    source.Select(beforeStart,beforeLength);source.CaretIndex=beforeCaret;
                }
                else if(movedEnd>movedStart&&movedEnd<=document.TextLength)source.Select(movedStart,movedEnd-movedStart);
            }finally{
                document.EndUpdate();source.ClearDragSource();
                if(!committed){SyncCleanFromSource();UpdateUndoRedoTools();}
            }
        }
        return true;
    }
    static bool CutStaysInside(List<DocumentHistory.Edit> changes,int start,int length){
        int end=start+length;
        foreach(var edit in changes){
            if(edit.At<start||edit.At+edit.Removed.Length>end)return false;
            end+=edit.Inserted.Length-edit.Removed.Length;
        }
        return true;
    }
    static bool MovePasteChanged(ITextSource before,TextDocument document,List<DocumentHistory.Edit> changes,int first,out int movedStart,out int movedEnd){
        movedStart=movedEnd=0;
        if(first>=changes.Count)return false;
        var initial=changes[first];int start=initial.At,end=initial.At+initial.Inserted.Length;
        long delta=(long)initial.Inserted.Length-initial.Removed.Length;
        for(int i=first+1;i<changes.Count;i++){
            var edit=changes[i];int at=edit.At,removed=edit.Removed.Length,inserted=edit.Inserted.Length;
            if(at>=end)end=at+inserted;
            else if(at+removed<=start){start=at;end+=inserted-removed;}
            else{if(at<start)start=at;end=end<=at+removed?at+inserted:end+inserted-removed;}
            delta+=(long)inserted-removed;
        }
        long oldLength=(long)end-start-delta;
        if(start<0||end<start||end>document.TextLength||oldLength<0||oldLength>before.TextLength-start)return false;
        movedStart=start;movedEnd=end;
        return !String.Equals(before.GetText(start,(int)oldLength),document.GetText(start,end-start),StringComparison.Ordinal);
    }
    bool TableDropCells(int at,out int drop,out List<MarkdownLivePreview.Cell> cells){
        drop=at;cells=null;
        if(!LivePreviewAttached||livePreview==null||source==null||source.Document==null)return false;
        var document=source.Document;
        at=Math.Max(0,Math.Min(at,document.TextLength));
        var line=document.GetLineByOffset(at);
        var info=livePreview.Info(line);
        if(info==null||!info.Table)return false;
        if(!info.Delimiter){cells=livePreview.EditableCells(line,info);return true;}
        var header=line.PreviousLine;
        var headerInfo=header==null?null:livePreview.Info(header);
        if(headerInfo==null||!headerInfo.Table||headerInfo.Cells==null||headerInfo.Cells.Count==0)return true;
        List<MarkdownLivePreview.Cell> headerCells=livePreview.EditableCells(header,headerInfo);
        drop=header.Offset+headerCells[headerCells.Count-1].End;
        cells=headerCells;
        return true;
    }
    bool headingCaptionQueued;
    void SetLiveHeading(int heading){
        if(liveHeadingLevel==heading&&Object.Equals(headingButton.Tag,heading>0?"Active":null))return;
        liveHeadingLevel=heading;
        Active(headingButton,heading>0);
        if(!headingButton.IsLoaded){UpdateHeadingCaption();return;}
        if(headingCaptionQueued)return;
        headingCaptionQueued=true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.DataBind,new Action(delegate{
            headingCaptionQueued=false;
            if(!fileOpenClosed)UpdateHeadingCaption();
        }));
    }
    struct LiveToolStyle {
        internal int Caret,Start,Length;
        internal double Pixels,BaseSize;
        internal bool Bold,Italic,Strike,Underline,Highlight,Code;
    }
    WeakReference toolStyleRow;
    LiveToolStyle toolStyle;
    LiveToolStyle ReadToolStyle(DocumentLine line,MarkdownLivePreview.LineInfo info,int caret,int start,int length,int lineOffset,bool onLine,bool showSize){
        bool stable=livePreview.StableToolStyle;
        bool reusable=stable&&onLine&&info.StateKnown&&info.FrameClose<0&&typingOpen==null&&showSize;
        double baseSize=livePreview.Options.FontSize>0?livePreview.Options.FontSize:fontSize;
        if(reusable&&toolStyleRow!=null&&toolStyle.Caret==caret-lineOffset&&toolStyle.Start==start-lineOffset&&toolStyle.Length==length&&
           toolStyle.BaseSize==baseSize&&Object.ReferenceEquals(toolStyleRow.Target,info))return toolStyle;
        var value=new LiveToolStyle {Caret=caret-lineOffset,Start=start-lineOffset,Length=length,BaseSize=baseSize};
        int relative=stable&&info.Styles.Count==0&&info.Heading==0?0:livePreview.TypingStyleRelative(line,info,caret);
        if(showSize){
            double pending=typingOpen==null?0:PendingTypingSize();
            value.Pixels=pending>0?pending:DrawnSizeOnLine(caret,info,relative);
        }
        if(!stable||info.Styles.Count!=0){
            int heading;
            livePreview.FormatAt(caret,info,relative,out value.Bold,out value.Italic,out value.Strike,out value.Code,out value.Highlight,out value.Underline,out heading);
        }
        if(length==0)value.Code=(!stable||(info.StyleMask&MarkdownLivePreview.Style.Code)!=0)&&livePreview.InlineCodeOnLine(caret,line,info);
        else{
            var first=onLine?line:source.Document.GetLineByOffset(start);
            var selected=first==line?info:livePreview.Info(first);
            int from=start-first.Offset,to=from+length;
            var mask=to<=first.Length&&selected!=null?selected.StyleMask:MarkdownLivePreview.Style.None;
            value.Highlight=(mask&MarkdownLivePreview.Style.Highlight)!=0&&MarkdownCommands.SelectionHasInlineStyle(selected,from,to,MarkdownLivePreview.Style.Highlight);
            value.Code=(mask&MarkdownLivePreview.Style.Code)!=0&&MarkdownCommands.SelectionHasInlineStyle(selected,from,to,MarkdownLivePreview.Style.Code);
        }
        if(value.Code)value.Highlight=false;
        if(reusable){
            toolStyle=value;
            if(toolStyleRow==null)toolStyleRow=new WeakReference(info);else toolStyleRow.Target=info;
        }
        return value;
    }
    void SyncLiveSize(double pixels,int level){
        var choice=displayedSize;
        if(choice!=null&&choice==sizeChoices[level]&&pixels==choice.Pixels&&sizeText==choice.Caption&&
           sizes.SelectedIndex==choice.Index&&sizes.Text==choice.Caption&&captionTemplate==sizes.Template&&
           choice.Face!=null&&choice.Dpi==VisualTreeHelper.GetDpi(this).PixelsPerDip)return;
        DisplaySizeCaption(pixels,level);
    }
    bool LiveUpdateTools(){
        if(!LiveFormat||updatingTools){
            UpdateTableCommandAvailability();UpdateUnderlineTool();return LiveFormat;
        }
        int caret=source.CaretIndex,length=source.SelectionLength;
        var ruleLine=source.Document.GetLineByOffset(caret);
        var ruleInfo=LivePreviewAttached?livePreview.Info(ruleLine):null;
        int start=source.SelectionStart;
        int lineOffset=ruleLine.Offset,column=start-lineOffset;
        bool onLine=column>=0&&column+length<=ruleLine.Length;
        if(ruleInfo!=null&&onLine)SetTableCommandAvailability(ruleInfo.Table,false);
        else UpdateTableCommandAvailability();
        bool showSize=!committingSize&&!sizes.IsDropDownOpen&&!sizes.IsKeyboardFocusWithin;
        var style=ruleInfo==null?new LiveToolStyle():ReadToolStyle(ruleLine,ruleInfo,caret,start,length,lineOffset,onLine,showSize);
        if(showSize&&ruleInfo!=null)SyncLiveSize(style.Pixels,ruleInfo.Heading);
        else if(showSize){double pending=PendingTypingSize();SyncLiveSize(pending>0?pending:fontSize,0);}
        Active(ruleButton,ruleInfo!=null?ruleInfo.Rule:MarkdownCommands.IsDrawnRuleLine(source.Document,ruleLine,MarkdownLivePreview.KeystrokeBlockScanLimit));
        if(ruleInfo==null){
            Active(listButton,false);Active(taskButton,false);Active(quoteButton,false);Active(blockButton,false);
            Active(boldButton,false);Active(italicButton,false);Active(strikeButton,false);Active(markButton,false);
            Active(codeButton,false);SetLiveHeading(0);Active(underlineButton,LiveUnderlineArmed());
            SyncTableToolsForRow(false);return true;
        }
        bool listed=ruleInfo.ListEnd>ruleInfo.ListStart;
        bool tasked=listed&&ruleInfo.List!=null&&ruleInfo.List.Task;
        Active(listButton,listed&&!tasked);
        Active(taskButton,tasked);
        Active(quoteButton,ruleInfo.Quote||ruleInfo.QuoteLevels>0);
        Active(blockButton,ruleInfo.Code||ruleInfo.FenceLine);
        bool bold=style.Bold,italic=style.Italic,strike=style.Strike,code=style.Code,highlight=style.Highlight,underline=style.Underline;
        if(typingArmed!=null&&TypingStyleArmed){
            for(int i=0;i<typingArmed.Count;i++){
                string armedMarker=typingArmed[i].Marker;
                if(armedMarker=="**")bold=true;
                else if(armedMarker=="*")italic=true;
                else if(armedMarker=="~~")strike=true;
                else if(armedMarker=="<ins>")underline=true;
                else if(armedMarker=="=="){highlight=true;code=false;}
                else if(armedMarker=="`"){code=true;highlight=false;}
            }
        }
        Active(boldButton,bold);Active(italicButton,italic);Active(strikeButton,strike);Active(underlineButton,underline);
        Active(markButton,highlight);Active(codeButton,code);SetLiveHeading(ruleInfo.Heading);
        SyncTableToolsForRow(ruleInfo.Table);
        return true;
    }
    void SyncTableToolsForRow(bool table){
        if(!table){
            if(!tableToolsBuilt)return;
            if(tableLevelSource==source&&tableToolsHost.Visibility==System.Windows.Visibility.Collapsed&&
               tableActions.Count>=11&&tableActions[6].Tag==null&&tableActions[7].Tag==null&&tableActions[8].Tag==null&&
               !tableActions[9].IsEnabled&&!tableActions[10].IsEnabled&&
               Object.Equals(tableActions[9].ToolTip,T("표 내어쓰기"))&&Object.Equals(tableActions[10].ToolTip,T("표 들여쓰기")))return;
        }
        UpdateTableTools();
    }
    readonly WeakReference tableGateDocument=new WeakReference(null),tableGateVersion=new WeakReference(null);
    int tableGateFirst,tableGateLast;
    bool tableGateTouches;
    bool LineInfoIsTable(DocumentLine line,ref bool known){
        var info=livePreview.Info(line);
        if(info==null)return false;
        if(!info.StateKnown)known=false;
        return info.Table;
    }
    bool SelectionTouchesTable(){
        if(!LivePreviewAttached||livePreview==null||source==null||source.Document==null)return false;
        var document=source.Document;
        int start=Math.Max(0,Math.Min(source.SelectionStart,document.TextLength));
        int end=Math.Max(start,Math.Min(start+Math.Max(0,source.SelectionLength),document.TextLength));
        DocumentLine first=document.GetLineByOffset(start);
        if(end<=first.EndOffset)return livePreview.Info(first).Table;
        DocumentLine last=document.GetLineByOffset(end);
        if(end>start&&end==last.Offset&&!Object.ReferenceEquals(last,first))last=last.PreviousLine;
        bool known=true;
        if(LineInfoIsTable(first,ref known))return true;
        if(Object.ReferenceEquals(last,first))return false;
        if(LineInfoIsTable(last,ref known))return true;
        ITextSourceVersion version=document.Version;
        if(Object.ReferenceEquals(tableGateDocument.Target,document)&&Object.ReferenceEquals(tableGateVersion.Target,version)&&tableGateFirst==first.LineNumber&&tableGateLast==last.LineNumber)return tableGateTouches;
        bool touches=false;
        int budget=MarkdownLivePreview.KeystrokeBlockScanLimit;
        DocumentLine line=first.NextLine;
        for(;line!=null&&!Object.ReferenceEquals(line,last)&&budget>0&&!touches;line=line.NextLine,budget--)
            touches=LineInfoIsTable(line,ref known);
        bool exhausted=!touches&&line!=null&&!Object.ReferenceEquals(line,last);
        if(known&&!exhausted){tableGateDocument.Target=document;tableGateVersion.Target=version;tableGateFirst=first.LineNumber;tableGateLast=last.LineNumber;tableGateTouches=touches;}
        return touches;
    }
    bool tableBlockGated;
    Button[] tableBlockButtons;
    Button[] TableBlockButtons(){
        if(tableBlockButtons==null)tableBlockButtons=new Button[]{headingButton,headingChevron,listButton,listChevron,taskButton,quoteButton,ruleButton,blockButton};
        return tableBlockButtons;
    }
    void UpdateTableCommandAvailability(bool force=false){
        bool blocked=LiveFormat&&LivePreviewAttached&&source!=null&&source.Document!=null&&SelectionTouchesTable();
        SetTableCommandAvailability(blocked,force);
    }
    void SetTableCommandAvailability(bool blocked,bool force){
        if(blocked==tableBlockGated&&!force)return;
        Button[] buttons=TableBlockButtons();
        if(blocked){
            tableBlockGated=true;
            for(int i=0;i<buttons.Length;i++)if(buttons[i]!=null)SetLocalEnabled(buttons[i],false);
            return;
        }
        tableBlockGated=false;
        bool editable=LiveFormat&&source!=null&&source.Document!=null;
        for(int i=0;i<buttons.Length;i++)if(buttons[i]!=null)SetLocalEnabled(buttons[i],editable);
    }
    static MarkdownLivePreview.LineBlockInfo ClassifyPasteTarget(TextDocument document,DocumentLine row){
        return MarkdownLivePreview.BlockAt(document,row,false,MarkdownLivePreview.CommandBlockScanLimit);
    }
    static bool ClassifyPasteTarget(TextDocument document,int start,int length,out bool startCode,out bool anyCode){
        var row=document.GetLineByOffset(start);
        var block=ClassifyPasteTarget(document,row);
        startCode=anyCode=false;
        if(length==0&&start==row.Offset&&block.OpensVerbatim)return false;
        bool endCode;
        MarkdownLivePreview.ClassifyCodeEndpoints(document,start,start+Math.Max(0,length-1),out startCode,out endCode);
        anyCode=startCode||endCode;
        if(startCode)return true;
        int column=start-row.Offset;
        if(!block.IsVerbatim){
            if(!block.StateKnown||!InsideInlineMath(document,row,start,start,block.InTable))return false;
            return startCode=anyCode=true;
        }
        bool closes=block.After.Math==0&&block.After.HtmlTable==0&&!MarkdownLivePreview.IsHtmlPre(block.After);
        if(closes&&String.IsNullOrWhiteSpace(document.GetText(start,row.EndOffset-start)))return false;
        if(block.InsideVerbatim)return true;
        string text=document.GetText(row);
        int lead=text.Length-text.TrimStart(' ').Length;
        if(block.InHtmlTable)return column>lead;
        if(!block.InMath)return false;
        char fence;int marker;
        if(!MathRender.IsMathFence(text,out fence,out marker))marker=2;
        return column>=lead+marker;
    }
    static bool RawViewCodeSelection(TextDocument document,int start,int length){
        if(document==null)return false;
        int end=length>0?start+length-1:start;
        bool startCode,endCode;
        MarkdownLivePreview.ClassifyCodeEndpoints(document,start,end,out startCode,out endCode);
        return startCode||endCode;
    }
    bool LiveInlineCodeAt(int offset){
        return LivePreviewAttached&&livePreview!=null&&livePreview.IsInlineCodeActiveAt(offset);
    }
    bool CommandTouchesTable(TextDocument document,int selectionStart,int selectionLength){
        if(document==null)return false;
        int start=Math.Max(0,Math.Min(selectionStart,document.TextLength));
        int end=Math.Max(start,Math.Min(selectionStart+Math.Max(0,selectionLength),document.TextLength));
        if(LineIsTable(document,start))return true;
        return end>start&&LineIsTable(document,end-1);
    }
    bool LineIsTable(TextDocument document,int offset){
        if(LivePreviewAttached&&source!=null&&Object.ReferenceEquals(document,source.Document)){
            var info=livePreview.Info(document.GetLineByOffset(offset));
            if(info!=null&&info.Table)return true;
        }
        int first,last;
        return MarkdownTableCommands.FindTable(document,offset,out first,out last);
    }
    static bool CaretInCodeSpan(string text,int caret){
        return MarkdownLivePreview.IsInCodeSpan(text,caret)||(caret>0&&MarkdownLivePreview.IsInCodeSpan(text,caret-1));
    }
    CommandResult InlineCodeInCell(TextDocument document,int selectionStart,int selectionLength){
        List<MarkdownLivePreview.Cell> cells=SourceRowCells(selectionStart);
        if(cells==null||cells.Count==0)return null;
        DocumentLine line=document.GetLineByOffset(selectionStart);
        int from=selectionStart-line.Offset;
        if(selectionLength==0){
            foreach(MarkdownLivePreview.Cell cell in cells)if(from>=cell.Start&&from<=cell.End){
                if(CaretInCodeSpan(document.GetText(line.Offset+cell.Start,cell.End-cell.Start),from-cell.Start))
                    return MarkdownCommands.ToggleInline(document,selectionStart,0,"`");
                return new CommandResult {TypingOpen="`",TypingClose="`",TypingMarker="`",SelectionStart=selectionStart,SelectionLength=0};
            }
            return null;
        }
        int end=selectionStart+selectionLength;
        if(document.GetLineByOffset(Math.Max(selectionStart,end-1)).LineNumber!=line.LineNumber)return null;
        int to=end-line.Offset;
        foreach(MarkdownLivePreview.Cell cell in cells)if(from>=cell.Start&&to<=cell.End)
            return MarkdownCommands.ToggleInline(document,selectionStart,selectionLength,"`");
        return null;
    }
    bool RunInlineToggle(string marker,Func<TextDocument,int,int,CommandResult> command){
        return RunLiveCommand(delegate(TextDocument d,int s,int l){
            if(l==0&&LivePreviewAttached&&livePreview!=null&&
                (livePreview.TryEndActiveCloseStyle(marker)||livePreview.ResumeEndedStyle(marker))){
                ApplyPendingImeStyle();UpdateTools();return null;
            }
            return command(d,InlineCaret(s,l),l);
        });
    }
    bool LiveScript(bool superscript){
        return RunInlineToggle(superscript?"</sup>":"</sub>",(d,s,l)=>MarkdownCommands.ToggleScript(d,s,l,superscript,LivePreviewAttached));
    }
    internal bool LiveUnderline(){
        return RunInlineToggle("</ins>",(d,s,l)=>MarkdownCommands.ToggleUnderline(d,s,l));
    }
    internal bool LiveUnderlineArmed(){
        if(!TypingStyleArmed||typingArmed==null)return false;
        foreach(var pair in typingArmed)if(pair.Marker=="<ins>")return true;
        return false;
    }
    int InlineCaret(int start,int length){return length==0&&LivePreviewAttached&&livePreview!=null?livePreview.InsideBlockFrame(start):start;}
    bool LiveInline(string kind){
        string marker=kind=="bold"?"**":kind=="italic"?"*":kind=="strike"?"~~":kind=="highlight"?"==":"`";
        return RunInlineToggle(marker,(d,s,l)=>MarkdownCommands.ToggleInline(d,s,l,marker));
    }
    bool LiveHeading(int level){return RunLiveCommand(delegate(TextDocument d,int s,int l){
        return MarkdownCommands.SetHeading(d,s,l,level);},true);}
    bool LiveList(ListKind kind){return RunLiveCommand(delegate(TextDocument d,int s,int l){
        return MarkdownCommands.ToggleList(d,s,l,kind);},true);}
    bool LiveQuote(){return RunLiveCommand(MarkdownCommands.ToggleQuote,true);}
    bool LiveCheck(){return RunLiveCommand(delegate(TextDocument d,int s,int l){
        if(CommandTouchesTable(d,s,l))return null;
        return MarkdownCommands.ToggleTaskCheck(d,s);},true);}
    bool LiveCodeBlock(){return RunLiveCommand(delegate(TextDocument d,int s,int l){
        if(!CommandTouchesTable(d,s,l))return MarkdownCommands.InsertCodeBlock(d,s,l,"",documentNewline);
        return InlineCodeInCell(d,s,l);},true);}
    bool LiveRule(){return RunLiveCommand(delegate(TextDocument d,int s,int l){
        if(CommandTouchesTable(d,s,l))return null;
        var line=d.GetLineByOffset(source.CaretIndex);
        var info=LivePreviewAttached&&livePreview!=null?livePreview.Info(line):null;
        bool on=info!=null?info.Rule:MarkdownCommands.IsDrawnRuleLine(d,line);
        return MarkdownCommands.ToggleRule(d,line,s+l,on,documentNewline);
    },true);}
    CommandResult ApplyLiveTableCommand(int columns,int rows,TextDocument d,int s,int l){
        int body=Math.Max(0,rows-1);int at=Math.Min(s+l,d.TextLength);
        return MarkdownTableCommands.InsertTableSafely(d,at,body,columns,T("제목"),documentNewline);
    }
    bool LiveTable(int columns,int rows){return RunLiveCommand(delegate(TextDocument d,int s,int l){return ApplyLiveTableCommand(columns,rows,d,s,l);},true);}
    bool LiveTableOnTarget(LivePromptTarget target,int columns,int rows){return RunLiveCommandOnTarget(target,delegate(TextDocument d,int s,int l){return ApplyLiveTableCommand(columns,rows,d,s,l);});}
    CommandResult ApplyLiveColorCommand(Color? color,TextDocument d,int s,int l){
        string css=color.HasValue?String.Format("#{0:X2}{1:X2}{2:X2}",color.Value.R,color.Value.G,color.Value.B):null;
        CommandResult result=MarkdownCommands.SetSpanColor(d,InlineCaret(s,l),l,css);
        if(result==null&&!color.HasValue)return new CommandResult {SelectionStart=s,DisarmedProperty="color"};
        return result;
    }
    void DisarmSpanProperty(string property){
        if(!TypingStyleArmed||typingArmed==null)return;
        if(typingArmed.RemoveAll(pair=>ArmedSpanProperty(pair.Open)==property)==0)return;
        if(typingArmed.Count==0)ClearTypingStyle();
        else{typingOpen=CombinedTypingOpen();typingClose=CombinedTypingClose();}
        ApplyPendingImeStyle();UpdateTools();
    }
    bool LiveColor(Color? color){return RunLiveCommand(delegate(TextDocument d,int s,int l){return ApplyLiveColorCommand(color,d,s,l);});}
    bool LiveColorOnTarget(LivePromptTarget target,Color? color){return RunLiveCommandOnTarget(target,delegate(TextDocument d,int s,int l){return ApplyLiveColorCommand(color,d,s,l);});}
    bool LiveLink(){
        if(!LiveFormat)return false;
        if(LinkRejectsSelection())return true;
        RunLivePrompt(delegate(LivePromptTarget target){
            string url=Input(T("링크 주소"),"https://");
            if(String.IsNullOrWhiteSpace(url)){if(IsLivePromptTargetCurrent(target,false))source.Focus();return;}
            RunLiveCommandOnTarget(target,delegate(TextDocument d,int s,int l){
                CommandResult result=MarkdownCommands.InsertLink(d,InlineCaret(s,l),l,url.Trim());
                if(result==null)ShowStatusNotice(T("코드나 구조 안에는 링크를 넣을 수 없습니다"));
                return result;
            });
        });
        return true;
    }
    internal bool LinkRejectsSelection(){
        return MultiRowRectangle();
    }
    bool LiveImage(){
        if(!LiveFormat)return false;
        RunLivePrompt(delegate(LivePromptTarget target){
            var dialog=new Microsoft.Win32.OpenFileDialog {Filter=MarkdownCommands.ImageFileFilter};
            bool? chosen=RunModalDialog(delegate{return dialog.ShowDialog(this);});
            if(chosen!=true){if(IsLivePromptTargetCurrent(target,false))source.Focus();return;}
            InsertLiveImageFileOnTarget(dialog.FileName,target);
        });
        return true;
    }
    internal bool InsertLiveImageFile(string file){return InsertLiveImageFileOnTarget(file,null);}
    bool InsertLiveImageFileOnTarget(string file,LivePromptTarget target){
        if(target!=null){if(!IsLivePromptTargetCurrent(target,true))return false;}
        else if(!LiveFormat)return false;
        file=ImageFileForInsert(file);
        if(file==null)return false;
        string reference=ImageLinkReference(file);
        string alt=Path.GetFileNameWithoutExtension(file);
        Func<TextDocument,int,int,CommandResult> command=delegate(TextDocument d,int s,int l){return MarkdownCommands.InsertImage(d,s+l,reference,alt,documentNewline);};
        return target!=null?RunLiveCommandOnTarget(target,command):RunLiveCommand(command,true);
    }
    internal bool AcceptSourceImageDrop(string[] files,System.Windows.Point point){
        try{
            if(!MarkdownCommands.AllImageFiles(files))return false;
            string[] present=MarkdownCommands.ExistingImageFiles(files);
            if(present.Length==0)return false;
            if(PlainText){ShowImageTxtNotice();return true;}
            if(DocumentActionBlocked){ShowImageBusyNotice();return true;}
            if(source==null||source.Visibility!=System.Windows.Visibility.Visible){ShowImageTxtNotice();return true;}
            TextAnchor anchor=source.Document.CreateAnchor(DropOffset(point));
            anchor.MovementType=AnchorMovementType.AfterInsertion;
            anchor.SurviveDeletion=true;
            AcceptDroppedImageFiles(present,anchor);
            return true;
        }catch(Exception ex){ReportCommandFailure(ex);return false;}
    }
    void HookLiveCodeMenu(ICSharpCode.AvalonEdit.Editing.TextArea area){
        if(area==null)return;
        HookSourceCut(area);
        if(livePreview!=null&&Object.ReferenceEquals(source==null?null:source.TextArea,area)){
            livePreview.HostPaste=delegate{return PasteClipboard(false);};
            livePreview.HostCutCopy=TryCopySelectionForCut;
            livePreview.HasArmedTypingStyle=delegate{return TypingStyleArmed;};
        }
    }
    void UnhookLiveCodeMenu(SourceEditor owner){
        if(owner==null||owner.TextArea==null)return;
        if(livePreview!=null){livePreview.HostCutCopy=null;livePreview.HasArmedTypingStyle=null;}
    }
#if PROBES
    internal static Action<System.Windows.DataObject> LiveTableCutHook;
    internal static Func<System.Windows.DataObject,bool> CutClipboardWriterHook;
#endif
    bool copyingForCut;
    static bool OmitsHiddenCells(List<MarkdownPlainText.SelectionSegment> segments){
        if(segments==null)return false;
        for(int i=0;i<segments.Count;i++)if(segments[i].OmittedHiddenCells)return true;
        return false;
    }
    internal bool TryCopySelectionForCut(){
        bool previous=copyingForCut;
        copyingForCut=true;
        try{return CopySelectionForCut();}
        finally{copyingForCut=previous;}
    }
    bool CopySelectionForCut(){
        if(source==null||source.Document==null)return false;
        var area=source.TextArea;
        int start=source.SelectionStart,length=source.SelectionLength;
        bool wholeLine=length<=0;
        if(wholeLine){
            if(source.Options==null||!source.Options.CutCopyWholeLine||source.Document.TextLength<=0)return false;
            DocumentLine line=source.Document.GetLineByOffset(Math.Min(source.CaretIndex,source.Document.TextLength));
            start=line.Offset;length=line.TotalLength;
        }
        if(length<=0)return false;
        var data=new System.Windows.DataObject();
        if(!wholeLine&&!MultiRowRectangle()&&area.Selection is RectangleSelection)RectangleSelectionHelper.WriteRectangleMarker(data);
        if(wholeLine){
            var lineSelected=new MemoryStream(1);lineSelected.WriteByte(1);
            data.SetData("MSDEVLineSelect",lineSelected,false);
        }
        var copyArgs=new System.Windows.DataObjectCopyingEventArgs(data,false);
        SourceCopying(area,copyArgs);
        if(copyArgs.CommandCancelled)return false;
        if(!data.GetDataPresent(System.Windows.DataFormats.UnicodeText,false)){
            string whole=MarkdownClipboard.CanonicalNewlines(source.Document.GetText(start,length)).Replace("\n","\r\n");
            MarkdownClipboard.SetTextFormats(data,whole);
        }
#if PROBES
        Func<System.Windows.DataObject,bool> writer=CutClipboardWriterHook;
        if(writer!=null){
            if(!writer(data)){ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));return false;}
            return true;
        }
        Action<System.Windows.DataObject> hook=LiveTableCutHook;
        if(hook!=null){hook(data);return true;}
#endif
        if(!ClipboardRetry.TrySetDataObject(data)){
            ShowStatusNotice(T("클립보드를 열 수 없습니다. 잠시 후 다시 복사하세요."));
            return false;
        }
        return true;
    }
    System.Windows.Input.ExecutedRoutedEventHandler sourceCutHandler,sourceTabHandler;
    void HookSourceCut(ICSharpCode.AvalonEdit.Editing.TextArea area){
        if(area==null)return;
        if(sourceCutHandler==null)sourceCutHandler=new System.Windows.Input.ExecutedRoutedEventHandler(SourceCut);
        System.Windows.Input.CommandManager.RemovePreviewExecutedHandler(area,sourceCutHandler);
        System.Windows.Input.CommandManager.AddPreviewExecutedHandler(area,sourceCutHandler);
        HookSourceTab(area);
    }
    void HookSourceTab(TextArea area){
        if(sourceTabHandler==null)sourceTabHandler=new System.Windows.Input.ExecutedRoutedEventHandler(SourceTabExecuted);
        System.Windows.Input.CommandManager.RemovePreviewExecutedHandler(area,sourceTabHandler);
        System.Windows.Input.CommandManager.AddPreviewExecutedHandler(area,sourceTabHandler);
    }
    // AvalonEdit's CopySelectedText can report success even when the clipboard write fails.
    void SourceCut(object sender,System.Windows.Input.ExecutedRoutedEventArgs e){
        if(e.Handled||source==null||!Object.ReferenceEquals(sender,source.TextArea))return;
        if(e.Command!=System.Windows.Input.ApplicationCommands.Cut)return;
        e.Handled=true;
        if(source.IsReadOnly||source.Document==null)return;
        if(MultiRowRectangle()){CutRectangle();return;}
        if(LivePreviewAttached){
            int length=source.SelectionLength;
            int start=length>0?source.SelectionStart:source.CaretIndex;
            if(livePreview.TryGuardedReplace(start,length,null,MarkdownLivePreview.EditOrigin.Cut)!=MarkdownLivePreview.GuardOutcome.PassThrough)return;
        }
        CutSelectionText();
    }
    void CutRectangle(){
        var box=source.TextArea.Selection as RectangleSelection;
        if(box==null||box.Length<=0)return;
        if(LiveFormat&&source.RefusesRectangleEdit())return;
        if(!RectangleSelectionHelper.ApplyTextEdit(source,box,string.Empty,false,false,selectionOnly:true,dryRun:true)){ShowRectangleRefusalNotice();return;}
        if(!TryCopySelectionForCut())return;
        if(!RectangleSelectionHelper.ApplyTextEdit(source,box,string.Empty,false,false,selectionOnly:true))ShowRectangleRefusalNotice();
    }
    void CutSelectionText(){
        var area=source.TextArea;
        var document=source.Document;
        int lineStart=-1,lineLength=0;
        if(source.SelectionLength<=0){
            if(source.Options==null||!source.Options.CutCopyWholeLine||document.TextLength<=0)return;
            DocumentLine line=document.GetLineByOffset(Math.Min(source.CaretIndex,document.TextLength));
            lineStart=line.Offset;lineLength=line.TotalLength;
            if(lineLength<=0)return;
        }
        if(RectangleSelectionHelper.JoinsNewline(document,lineStart>=0?lineStart:source.SelectionStart,lineStart>=0?lineLength:source.SelectionLength,string.Empty)){ShowPasteStructureRefusal();return;}
        if(!TryCopySelectionForCut())return;
        source.EndTypingRun();
        if(lineStart>=0)document.Remove(lineStart,lineLength);
        else area.Selection.ReplaceSelectionWithText(string.Empty);
        area.Caret.BringCaretToView();
    }
}
}
