using System;
using System.IO;
namespace MDNote {
public partial class MainWindow {
    MarkdownLivePreview.Session livePreview;
    int SurfaceLength {get{return source==null||source.Document==null?0:source.Document.TextLength;}}
    bool LivePreviewWanted {get{return !PlainText&&!(editing&&preview.IsChecked==true);}}
    bool LivePreviewAttached {get{return livePreview!=null&&!livePreview.IsDisposed&&source!=null&&livePreview.Editor==source&&livePreview.Document==source.Document;}}
    internal bool LivePreviewCaretGuardActive(){return livePreview!=null&&!livePreview.IsDisposed&&livePreview.CaretGuardActive;}
    string DocumentBasePath(){
        if(path.Length==0&&recoveredDocument&&activeDocument!=null){
            string original=activeDocument.RecoveryOriginalPath;
            if(!String.IsNullOrEmpty(original))return original;
        }
        return path;
    }
    string DocumentAssetBasePath(DiskFile.Target resolved=null){
        string opened=DocumentBasePath();
        if(String.IsNullOrEmpty(opened))return opened;
        if(documentStamp!=null&&documentStamp.Target!=null&&SameFullPath(opened,documentStamp.FullPath))return documentStamp.Target.AssetBase;
        if(resolved!=null&&SameFullPath(opened,resolved.Name))return resolved.AssetBase;
        return opened;
    }
    Func<string,string> liveTranslate;
    Func<string> liveNewline;
    Action<string> liveNotice;
    Action liveTocRequested;
    SourceEditor.ArmedTypingStyleHandler liveTypingStyle;
    SourceEditor.ArmedTypingStyleHandler LiveTypingStyle {
        get{if(liveTypingStyle==null)liveTypingStyle=TryApplyArmedTypingStyleAt;return liveTypingStyle;}
    }
    MarkdownLivePreview.Settings LiveSettings(){
        if(liveTranslate==null){
            liveTranslate=T;liveNotice=ShowStatusNotice;liveNewline=delegate{return documentNewline;};
            liveTocRequested=delegate{if(source!=null)EnsureTocHeadingsSoon();};
        }
        string directory=MarkdownLivePreview.DocumentBaseFolder(DocumentAssetBasePath());
        var settings=new MarkdownLivePreview.Settings {FontSize=fontSize,Family=family,LinePercent=linePercent,Dark=dark,TextColor=customColor,WordWrap=wordWrap,BaseDirectory=directory,ReadOnly=!editing||documentOperationBusy,Busy=documentOperationBusy,HeadingMarks=headingMarkStyle!=2,HeadingHash=headingMarkStyle==1,Translate=liveTranslate,Notice=liveNotice,
            Newline=liveNewline,ApplyArmedTypingStyle=LiveTypingStyle,Toc=tocData,TocRequested=liveTocRequested};
        settings.HideMarkers|=hideMarkers;
        return settings;
    }
    void ApplySourceFace(){
        if(source==null)return;
        var wanted=!PlainText&&editing&&preview.IsChecked==true?MarkdownLivePreview.SourceFace(family):EditorFamily();
        if(!String.Equals(source.FontFamily.Source,wanted.Source,StringComparison.Ordinal))source.FontFamily=wanted;
    }
    int viewGeneration;
    string lastViewStateKey;
    string CurrentViewStateKey(){return (editing?"1":"0")+"|"+(PlainText?"1":"0")+"|"+(preview!=null&&preview.IsChecked==true?"1":"0")+"|"+(hideMarkers?"1":"0")+"|"+(wordWrap?"1":"0")+"|"+headingMarkStyle+"|"+ViewSignature;}
    void UpdateLivePreview(){
        if(source==null||source.Document==null||fileOpenClosed||activeDocument==null){
            if(livePreview!=null)DetachLivePreview(false);
            if(source!=null)source.TryApplyArmedTypingStyle=null;
            UpdateLongLines(false);
            return;
        }
        string viewKey=CurrentViewStateKey();
        if(!String.Equals(viewKey,lastViewStateKey,StringComparison.Ordinal)){lastViewStateKey=viewKey;viewGeneration++;}
        if(tocData!=null&&source.Document!=null&&!Object.ReferenceEquals(tocData.Document,source.Document))tocData=null;
        ApplySourceFace();
        if(livePreview!=null&&!LivePreviewAttached)DetachLivePreview(false);
        if(!LivePreviewWanted){
            if(livePreview!=null)DetachLivePreview(true);
            source.TryApplyArmedTypingStyle=PlainText?null:LiveTypingStyle;
            UpdateLongLines(true);RefreshSearchForView();return;
        }
        source.TryApplyArmedTypingStyle=LiveTypingStyle;
        if(livePreview==null){
            bool previous=LongLinesAttached;
            livePreview=MarkdownLivePreview.Attach(source,LiveSettings());livePreview.LinkActivated+=OpenLiveLink;livePreview.TocJump+=LiveTocJump;livePreview.Edited+=LivePreviewEdited;HookLiveCodeMenu(source.TextArea);HookSourceNewlineEntering(source.TextArea);
            source.PendingImeStyle=PendingImeStyleNow;
            UpdateLongLines(true);
            var session=longLines as LongLineWindow.Session;
            if(session!=null){session.PreviewActivated();if(previous)session.BringToFront();}
        }else{livePreview.Update(LiveSettings());UpdateLongLines(true);}
        RefreshSearchForView();
    }
    void RefreshLiveDocumentPath(){
        if(livePreview==null||livePreview.IsDisposed||!LivePreviewAttached)return;
        livePreview.Update(LiveSettings());
    }
    internal void ToggleCurrentHeadingFold(){
        if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
        RunAfterCompositionOrNow(delegate{
            if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
            livePreview.ToggleHeadingFoldAtCaret();
        });
    }
    internal void FoldAllDocumentHeadings(){
        if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
        RunAfterCompositionOrNow(delegate{
            if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
            livePreview.FoldAllHeadings();
        });
    }
    internal void UnfoldAllDocumentHeadings(){
        if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
        RunAfterCompositionOrNow(delegate{
            if(!LivePreviewAttached||livePreview==null||DocumentActionBlocked)return;
            livePreview.UnfoldAllHeadings();
        });
    }
    void LiveTocJump(int offset){
        if(source==null||source.Document==null)return;
        JumpLiveAnchor(offset);
    }
    void LivePreviewEdited(ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        if(PlainText||!LivePreviewAttached||!OutlineEditMayChange(source.Document,change,livePreview.BlocksCache))return;
        sourceOutlineDirty=true;
        if(livePreview.TocSeen)EnsureTocHeadingsSoon();
    }
    void OpenLiveLink(string url){
        CancelLiveLinkSearch();
        if(url.StartsWith("#mdnote-footnote-",StringComparison.Ordinal))url="#^"+Uri.UnescapeDataString(url.Substring(17));
        if(url.StartsWith("#^",StringComparison.Ordinal)){OpenLiveFootnote(url.Substring(2));return;}
        if(url.StartsWith("ref:",StringComparison.Ordinal)){OpenLiveReference(url.Substring(4));return;}
        if(url.StartsWith("#",StringComparison.Ordinal)){OpenLiveAnchor(url);return;}
        Markdown.OpenLink(url,DocumentAssetBasePath(),T,delegate(string message){ShowDocumentNotice(message,"MDNote");},this);
    }
    void OpenLiveFootnote(string id){
        string marker="[^"+id+"]:";
        if(!LivePreviewAttached)return;
        int search=liveLinkSearch;
        livePreview.ResolveDefinition(id,true,delegate(int offset){
            if(search!=liveLinkSearch||offset<0||source==null||source.Document==null)return;
            var document=source.Document;
            if(offset>document.TextLength)return;
            var line=document.GetLineByOffset(offset);
            if(!document.GetText(line).TrimStart().StartsWith(marker,StringComparison.OrdinalIgnoreCase))return;
            JumpLiveAnchor(line.Offset);
        });
    }
    void OpenLiveReference(string id){
        if(!LivePreviewAttached)return;
        int search=liveLinkSearch;
        livePreview.ResolveDefinition(id,false,delegate(int offset){
            if(search!=liveLinkSearch||offset<0||source==null||source.Document==null)return;
            var document=source.Document;
            if(offset>document.TextLength)return;
            var line=document.GetLineByOffset(offset);
            string target=MarkdownPlainText.DefinitionDestination(document.GetText(line),id);
            if(target!=null&&!target.StartsWith("ref:",StringComparison.Ordinal))OpenLiveLink(target);
        });
    }
    void OpenLiveAnchor(string url){
        if(PlainText||source==null||source.Document==null)return;
        string target=AnchorRule.Target(url);
        int listed=TryOutlineAnchor(target);
        if(listed>=0){JumpLiveAnchor(listed);return;}
        var document=source.Document;
        if(document.TextLength>LiveLinkSyncLength||document.LineCount>LiveLinkSyncLines){StartLiveAnchorSearch(document,target);return;}
        var session=LivePreviewAttached?livePreview:null;
        int offset=FindLiveAnchorOffset(document,session,target);
        if(offset>=0)JumpLiveAnchor(offset);
    }
    internal static int FindLiveAnchorOffset(ICSharpCode.AvalonEdit.Document.TextDocument document,MarkdownLivePreview.Session session,string target){
        if(document==null||target==null)return -1;
        var found=ScanAnchorOffsets(document.CreateSnapshot(),target,System.Threading.CancellationToken.None);
        foreach(var hit in found){
            var line=document.GetLineByOffset(Math.Max(0,Math.Min(hit.Key,document.TextLength)));
            if(session==null||LiveAnchorAt(document,session,line,hit.Value))return line.Offset;
        }
        return -1;
    }
    int TryOutlineAnchor(string target){
        if(outline==null||outline.ItemsSource==null||source==null||source.Document==null||displayedOutlineDocument!=source.Document||displayedOutlineVersion==null)return -1;
        if(!Object.ReferenceEquals(displayedOutlineVersion,source.Document.Version))return -1;
        var session=LivePreviewAttached?livePreview:null;
        var used=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach(object entry in outline.Items){var node=entry as SourceOutlineNode;if(node==null)continue;int found=OutlineAnchorNode(node,session,target,used);if(found>=0)return found;}
        return -1;
    }
    int OutlineAnchorNode(SourceOutlineNode node,MarkdownLivePreview.Session session,string target,System.Collections.Generic.HashSet<string> used){
        if(node==null)return -1;
        string id=node.AnchorTitle==null?null:AnchorRule.NextId(used,node.AnchorTitle);
        if(id!=null&&String.Equals(target,id,StringComparison.Ordinal)){
            int offset=displayedOutlineVersion.MoveOffsetTo(source.Document.Version,node.Offset);
            offset=Math.Max(0,Math.Min(offset,source.Document.TextLength));
            var line=source.Document.GetLineByOffset(offset);
            if(session==null||LiveAnchorAt(source.Document,session,line,AnchorRule.Slug(node.AnchorTitle)))return line.Offset;
        }
        foreach(var child in node.Children){int found=OutlineAnchorNode(child,session,target,used);if(found>=0)return found;}
        return -1;
    }
    static bool LiveAnchorAt(ICSharpCode.AvalonEdit.Document.TextDocument document,MarkdownLivePreview.Session session,ICSharpCode.AvalonEdit.Document.DocumentLine line,string expectedSlug){
        if(session!=null&&line!=null&&Object.ReferenceEquals(document,session.Document)&&!session.Info(line).StateKnown)return true;
        string text=LiveHeadingText(document,session,line);
        return text!=null&&String.Equals(expectedSlug,AnchorRule.Slug(AnchorLabel(text)),StringComparison.Ordinal);
    }
    internal void JumpLiveAnchor(int offset){
        if(source==null||source.Document==null)return;
        CancelLiveLinkSearch();
        int search=liveLinkSearch;
        var doc=source.Document;var version=doc.Version;
        int target=Math.Max(0,Math.Min(offset,doc.TextLength));
        RunAfterEditorComposition("anchor jump",delegate{
            if(search!=liveLinkSearch||source==null||source.Document!=doc)return;
            RunNavigationJump(delegate{JumpLiveAnchor(source,version.MoveOffsetTo(doc.Version,target));return true;});
        });
    }
    internal static void JumpLiveAnchor(SourceEditor editor,int offset){
        if(editor==null||editor.Document==null)return;
        ViewHold.End(editor);
        offset=Math.Max(0,Math.Min(offset,editor.Document.TextLength));
        editor.Select(offset,0);MarkdownLivePreview.Session.SafeBringCaretToView(editor.TextArea);editor.Focus();
        var surface=FocusSurfaceOf(editor);if(surface!=null)surface.CentreAfterJump();
    }
    static string LiveHeadingText(ICSharpCode.AvalonEdit.Document.TextDocument document,MarkdownLivePreview.Session session,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        if(document==null||session==null||line==null||!Object.ReferenceEquals(document,session.Document))return null;
        var info=session.Info(line);
        if(info.Code||info.Heading==0)return null;
        if(line.Length>MarkdownLivePreview.CodeLineLimit)return null;
        return MarkdownLivePreview.HeadingLineBody(info.Text,info.Setext);
    }
    static System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int,string>> ScanAnchorOffsets(ICSharpCode.AvalonEdit.Document.ITextSource snapshot,string target,System.Threading.CancellationToken cancellation){
        var found=new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int,string>>();
        if(snapshot==null||target==null)return found;
        var used=new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        MarkdownLivePreview.WalkHeadings(snapshot,cancellation,delegate(int offset,int level,string raw){
            string title=AnchorLabel(raw);
            string id=AnchorRule.NextId(used,title);
            if(id!=null&&String.Equals(target,id,StringComparison.Ordinal))found.Add(new System.Collections.Generic.KeyValuePair<int,string>(offset,AnchorRule.Slug(title)));
        });
        return found;
    }
    const int LiveLinkSyncLength=2*1024*1024;
    const int LiveLinkSyncLines=20000;
    int liveLinkSearch;
    System.Threading.CancellationTokenSource liveLinkSearchPending;
    WaitCursorScope.Token liveLinkWait;
#if PROBES
    internal Exception LastLiveLinkError;
#endif
    void CancelLiveLinkSearch(){
        liveLinkSearch++;
        var pending=liveLinkSearchPending;liveLinkSearchPending=null;
        if(pending!=null){try{pending.Cancel();}catch(ObjectDisposedException){}}
        EndLiveLinkWait();
    }
    void BeginLiveLinkWait(){
        if(liveLinkWait!=null)return;
        liveLinkWait=WaitCursorScope.Enter();
    }
    void EndLiveLinkWait(){
        var wait=liveLinkWait;liveLinkWait=null;
        if(wait!=null)wait.Dispose();
    }
    void StartLiveAnchorSearch(ICSharpCode.AvalonEdit.Document.TextDocument document,string target,bool retried=false){
        CancelLiveLinkSearch();
        var pending=new System.Threading.CancellationTokenSource();liveLinkSearchPending=pending;int search=liveLinkSearch;
        BeginLiveLinkWait();
        var snapshot=document.CreateSnapshot();
        var previous=System.Threading.SynchronizationContext.Current;
        bool installContext=!(previous is System.Windows.Threading.DispatcherSynchronizationContext);
        if(installContext)System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
        try{ResolveLiveAnchorAsync(search,pending,document,snapshot,target,retried);}
        finally{if(installContext)System.Threading.SynchronizationContext.SetSynchronizationContext(previous);}
    }
    async void ResolveLiveAnchorAsync(int search,System.Threading.CancellationTokenSource pending,ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.ITextSource snapshot,string target,bool retried){
        int generation=tabSwitchGeneration;
        try{
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int,string>> found=null;
            try{found=await System.Threading.Tasks.Task.Run(delegate{return ScanAnchorOffsets(snapshot,target,pending.Token);},pending.Token);}
            catch(OperationCanceledException){}catch(Exception error){
#if PROBES
                LastLiveLinkError=error;
#endif
            }
            if(search==liveLinkSearch){liveLinkSearchPending=null;EndLiveLinkWait();}
            if(found==null||search!=liveLinkSearch||generation!=tabSwitchGeneration||pending.IsCancellationRequested)return;
            if(PlainText||source==null||fileOpenClosed||!Object.ReferenceEquals(source.Document,document))return;
            if(!Object.ReferenceEquals(snapshot.Version,document.Version)){
                if(!retried)StartLiveAnchorSearch(document,target,true);
                return;
            }
            var session=LivePreviewAttached?livePreview:null;
            try{
                foreach(var hit in found){
                    int at=Math.Max(0,Math.Min(hit.Key,document.TextLength));
                    var line=document.GetLineByOffset(at);
                    if(session!=null){
                        if(LiveAnchorAt(document,session,line,hit.Value)){JumpLiveAnchor(line.Offset);return;}
                    }else{
                        JumpLiveAnchor(line.Offset);return;
                    }
                }
            }catch(Exception error){
#if PROBES
                LastLiveLinkError=error;
#endif
            }
        }finally{
            pending.Dispose();
        }
    }
    IDisposable longLines;
    bool LongLinesAttached {
        get{
            var session=longLines as LongLineWindow.Session;
            return session!=null&&Object.ReferenceEquals(session.Editor,source)&&session.IsAttached;
        }
    }
    void UpdateLongLines(bool wanted){
        bool allow=wanted&&!fileOpenClosed&&activeDocument!=null&&source!=null&&source.Document!=null;
        if(longLines!=null&&(!allow||!LongLinesAttached)){longLines.Dispose();longLines=null;}
        if(allow&&longLines==null)longLines=LongLineWindow.Attach(source);
    }
    void DetachLivePreview(bool restoreLines){
        CancelLiveLinkSearch();
        var session=livePreview;
        if(session==null)return;
        SourceEditor owner=session.Editor;
        owner.TryApplyArmedTypingStyle=null;
        UnhookLiveCodeMenu(owner);
        livePreview=null;
        session.LinkActivated-=OpenLiveLink;session.TocJump-=LiveTocJump;session.Edited-=LivePreviewEdited;
        session.HostPaste=null;session.HostCutCopy=null;session.HasArmedTypingStyle=null;session.Toc=null;
        if(session.Options!=null){session.Options.Translate=null;session.Options.Notice=null;session.Options.ApplyArmedTypingStyle=null;session.Options.Newline=null;session.Options.TocRequested=null;session.Options.Toc=null;}
        session.Dispose();
        if(restoreLines&&owner==source&&!fileOpenClosed&&activeDocument!=null)ApplySourceLines();
        var window=longLines as LongLineWindow.Session;
        if(window!=null&&Object.ReferenceEquals(window.Editor,owner)){
            if(Object.ReferenceEquals(owner,source)||Double.IsNaN(window.View.LineHeight))window.PreviewDeactivated();
            else UpdateLongLines(false);
        }
    }
    struct OutlineBlockStamp {
        internal bool Known;
        internal int Flags;
        internal char FenceChar;
        internal int FenceLength;
        internal bool Matches(OutlineBlockStamp other){
            return Known&&other.Known&&Flags==other.Flags&&FenceChar==other.FenceChar&&FenceLength==other.FenceLength;
        }
    }
    bool sourceOutlineDirty=true;
    ICSharpCode.AvalonEdit.Document.TextDocument outlineTrackedDocument;
    bool outlinePreBlockValid,outlinePreRawValid,outlinePreHeading,outlinePreQuoteValid;
    int outlinePreFirstLine,outlinePreLastLine,outlinePreFrontMatterEnd,outlinePreRawLine,outlinePreRawMarker,outlinePreQuoteState;
    OutlineBlockStamp outlinePreFirstStamp,outlinePreLastStamp;
    void HookOutlineDocument(){
        if(fileOpenClosed||releasingSurface||activeDocument==null||source==null){UnhookOutlineDocument();return;}
        ICSharpCode.AvalonEdit.Document.TextDocument next=source.Document;
        if(Object.ReferenceEquals(outlineTrackedDocument,next))return;
        UnhookOutlineDocument();
        outlineTrackedDocument=next;
        if(outlineTrackedDocument!=null)outlineTrackedDocument.Changing+=OutlineDocumentChanging;
    }
    void UnhookOutlineDocument(){
        if(outlineTrackedDocument!=null){outlineTrackedDocument.Changing-=OutlineDocumentChanging;outlineTrackedDocument=null;}
        outlinePreBlockValid=false;outlinePreRawValid=false;outlinePreHeading=false;outlinePreQuoteValid=false;
    }
    static bool OutlineContainerActive(MarkdownLivePreview.LineBlockInfo info){
        return info.InFrontMatter||info.InFence||info.InHtmlPre||MarkdownLivePreview.IsHtmlPre(info.After)||info.InHtmlTable||info.InMath;
    }
    static OutlineBlockStamp OutlineBlockStampOf(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line,out MarkdownLivePreview.LineBlockInfo info){
        info=MarkdownLivePreview.ContainerBlockAt(document,line,MarkdownLivePreview.KeystrokeBlockScanLimit);
        var stamp=new OutlineBlockStamp();
        if(!info.StateKnown)return stamp;
        stamp.Known=true;
        stamp.FenceChar=info.FenceChar;
        stamp.FenceLength=info.FenceLength;
        stamp.Flags=
            (info.InFrontMatter?1:0)|
            (info.InFence?2:0)|
            (info.IsFenceOpener?4:0)|
            (info.IsFenceCloser?8:0)|
            (info.InHtmlPre?16:0)|
            (MarkdownLivePreview.IsHtmlPre(info.Before)?32:0)|
            (MarkdownLivePreview.IsHtmlPre(info.After)?64:0)|
            (info.InHtmlTable?128:0)|
            (info.Before.HtmlTable>0?256:0)|
            (info.After.HtmlTable>0?512:0)|
            (info.InMath?1024:0)|
            (info.Before.Math>0?2048:0)|
            (info.After.Math>0?4096:0)|
            (((int)info.Kind&3)<<13)|
            (info.Before.Quote>0?32768:0)|
            (info.After.Quote>0?65536:0)|
            (info.After.QuoteParagraph?131072:0)|
            (info.InTable?262144:0)|
            (info.After.Setext?524288:0);
        return stamp;
    }
    static int OutlineRawLineMarker(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        if(document==null||line==null||line.Length==0||line.Length>MarkdownLivePreview.CodeLineLimit)return 0;
        string text=document.GetText(line);
        char fc;int fl;bool ftb;
        if(MarkdownLivePreview.TryReadFence(text,out fc,out fl,out ftb))return 1000+fl*8+(fc=='~'?2:0)+(ftb?1:0);
        int tagStart;
        InlineHtml.Tag tag=InlineHtml.BlockTagLine(text,out tagStart);
        if(tag!=null&&tag.Name=="pre")return tag.Closing?2:1;
        bool openTable=HtmlTableRender.IsTableOpener(text),closeTable=HtmlTableModel.ContainsTableClose(text);
        if(openTable||closeTable)return openTable&&closeTable?8:openTable?3:4;
        string unusedMath;
        if(MathRender.IsDollarLine(text))return 5;
        if(MathRender.OneLineDisplay(text,out unusedMath))return 7;
        if(line.LineNumber<=200&&(String.Equals(text,"---",StringComparison.Ordinal)||String.Equals(text,"...",StringComparison.Ordinal)))return 6;
        if(MarkdownLivePreview.IsTableDelimiter(text))return 9;
        return 0;
    }
    void OutlineDocumentChanging(object sender,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        outlinePreBlockValid=false;outlinePreRawValid=false;outlinePreHeading=false;outlinePreQuoteValid=false;
        var document=sender as ICSharpCode.AvalonEdit.Document.TextDocument;
        if(document==null||change==null||PlainText||loading&&!LivePreviewAttached)return;
        var first=document.GetLineByOffset(Math.Min(change.Offset,document.TextLength));
        var last=change.RemovalLength==0?first:document.GetLineByOffset(Math.Min(change.Offset+change.RemovalLength,document.TextLength));
        int firstNum=first.LineNumber,lastNum=last.LineNumber;
        if(firstNum==lastNum){outlinePreQuoteState=MarkdownLivePreview.OutlineQuoteState(OutlineLineText(document,first));outlinePreQuoteValid=true;}
        var session=livePreview;
        MarkdownLivePreview.BlockCache cache=session==null||session.IsDisposed||!Object.ReferenceEquals(session.Document,document)?null:session.BlocksCache;
        if(cache!=null&&cache.IsCurrentFor(document)&&cache.IsKnown(firstNum)&&(lastNum==firstNum||cache.IsKnown(lastNum))){
            MarkdownLivePreview.LineBlockInfo preFirstInfo,preLastInfo;
            outlinePreFirstStamp=OutlineBlockStampOf(document,first,out preFirstInfo);
            outlinePreLastStamp=lastNum==firstNum?outlinePreFirstStamp:OutlineBlockStampOf(document,last,out preLastInfo);
            outlinePreFirstLine=firstNum;
            outlinePreLastLine=lastNum;
            outlinePreFrontMatterEnd=cache.FrontMatter.EndLine;
            outlinePreBlockValid=outlinePreFirstStamp.Known&&outlinePreLastStamp.Known;
        }
        if(!outlinePreBlockValid&&firstNum==lastNum){
            outlinePreRawLine=firstNum;
            outlinePreRawMarker=OutlineRawLineMarker(document,first);
            outlinePreRawValid=true;
        }
        outlinePreHeading=OutlineStructuralLine(document,first)||OutlineSetextPair(document,first)||
            lastNum!=firstNum&&(OutlineStructuralLine(document,last)||OutlineSetextPair(document,last));
    }
    bool OutlineEditMayChange(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change,MarkdownLivePreview.BlockCache cache){
        bool hadPre=outlinePreBlockValid,hadQuote=outlinePreQuoteValid;
        outlinePreBlockValid=false;outlinePreQuoteValid=false;
        if(document==null||change==null||PlainText)return false;
        var editedLine=document.GetLineByOffset(Math.Min(change.Offset,document.TextLength));
        if(hadQuote){
            int quote=MarkdownLivePreview.OutlineQuoteState(OutlineLineText(document,editedLine));
            if(outlinePreQuoteState!=quote&&(outlinePreQuoteState>0||quote>0||
                !hadPre||cache==null||!cache.IsCurrentFor(document)||
                OutlineSetextPair(document,editedLine.NextLine)))return true;
        }
        if(cache==null||!cache.IsCurrentFor(document))return OutlineRawContainerChanged(document,change)||OutlineHeadingMayChange(document,change);
        int newFirst=document.GetLineByOffset(Math.Min(change.Offset,document.TextLength)).LineNumber;
        int newLast=change.InsertionLength==0?newFirst:document.GetLineByOffset(Math.Min(change.Offset+change.InsertionLength,document.TextLength)).LineNumber;
        if(!hadPre||outlinePreFirstLine!=newFirst)return OutlineRawContainerChanged(document,change)||OutlineHeadingMayChange(document,change);
        if(cache.FrontMatter.EndLine!=outlinePreFrontMatterEnd)return true;
        MarkdownLivePreview.LineBlockInfo postFirstInfo;
        OutlineBlockStamp postFirst=OutlineBlockStampOf(document,document.GetLineByNumber(newFirst),out postFirstInfo);
        if(!outlinePreFirstStamp.Matches(postFirst))return true;
        if(newLast!=newFirst){
            if(newLast>outlinePreLastLine+1||OutlineMultilineChange(change))return true;
            MarkdownLivePreview.LineBlockInfo postLastInfo;
            OutlineBlockStamp postLast=OutlineBlockStampOf(document,document.GetLineByNumber(newLast),out postLastInfo);
            if(!outlinePreLastStamp.Matches(postLast))return true;
            if(OutlineContainerActive(postFirstInfo)&&OutlineContainerActive(postLastInfo))return false;
            return OutlineHeadingMayChange(document,change);
        }else if(outlinePreLastLine!=outlinePreFirstLine&&!outlinePreLastStamp.Matches(postFirst)){
            return true;
        }
        if(OutlineMultilineChange(change))return true;
        if(OutlineContainerActive(postFirstInfo))return false;
        return OutlineHeadingMayChange(document,change);
    }
    bool OutlineRawContainerChanged(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        bool hadRaw=outlinePreRawValid;
        outlinePreRawValid=false;
        if(OutlineMultilineChange(change))return true;
        int firstNum=document.GetLineByOffset(Math.Min(change.Offset,document.TextLength)).LineNumber;
        int lastNum=change.InsertionLength==0?firstNum:document.GetLineByOffset(Math.Min(change.Offset+change.InsertionLength,document.TextLength)).LineNumber;
        int firstMarker=OutlineRawLineMarker(document,document.GetLineByNumber(firstNum));
        if(lastNum!=firstNum){
            if(lastNum>firstNum+1)return true;
            int lastMarker=OutlineRawLineMarker(document,document.GetLineByNumber(lastNum));
            if(hadRaw&&outlinePreRawLine==firstNum)return outlinePreRawMarker!=firstMarker||outlinePreRawMarker!=lastMarker;
            return firstMarker!=0||lastMarker!=0;
        }
        if(hadRaw&&outlinePreRawLine==firstNum)return outlinePreRawMarker!=firstMarker;
        return firstMarker!=0;
    }
    bool OutlineMayChange(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        if(document==null||change==null)return false;
        if(LivePreviewAttached&&Object.ReferenceEquals(livePreview.Document,document))return false;
        return OutlineEditMayChange(document,change,null);
    }
    bool OutlineHeadingMayChange(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        if(outlinePreHeading||OutlineSensitive(change.InsertedText)||OutlineSensitive(change.RemovedText))return true;
        if(OutlineMultilineChange(change))return true;
        bool breaks=HasLineBreak(change.InsertedText)||HasLineBreak(change.RemovedText);
        int at=Math.Min(change.Offset,document.TextLength);
        var line=document.GetLineByOffset(at);
        if(OutlineStructuralLine(document,line)||OutlineSetextPair(document,line))return true;
        if(!breaks)return false;
        var next=line.NextLine;
        if(next!=null){
            if(OutlineStructuralLine(document,next)||OutlineSetextPair(document,next))return true;
            if(OutlineStructuralLine(document,next.NextLine)&&OutlineParagraphLine(document,line))return true;
        }
        return change.InsertionLength==0&&OutlineJoinedLine(document,line,at);
    }
    static bool OutlineSensitive(ICSharpCode.AvalonEdit.Document.ITextSource text){
        if(text.TextLength>256)return true;
        for(int i=0;i<text.TextLength;i++){char c=text.GetCharAt(i);if(c=='#'||c=='='||c=='-'||c=='>'||c=='|')return true;}
        return false;
    }
    static bool OutlineMultilineChange(ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs change){
        return OutlineMultilineText(change.InsertedText)||OutlineMultilineText(change.RemovedText);
    }
    static bool OutlineMultilineText(ICSharpCode.AvalonEdit.Document.ITextSource text){
        if(!HasLineBreak(text))return false;
        if(text.TextLength>2)return true;
        char first=text.GetCharAt(0);
        if(text.TextLength==1)return first!='\n'&&first!='\r';
        return !(first=='\r'&&text.GetCharAt(1)=='\n');
    }
    static string OutlineLineText(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        return line!=null&&line.Length<=MarkdownLivePreview.CodeLineLimit?document.GetText(line):null;
    }
    static bool OutlineStructuralText(string text){
        if(String.IsNullOrEmpty(text))return false;
        if(MarkdownLivePreview.IsHeadingLine(text)||MarkdownLivePreview.ReadSetextUnderlineLevel(text)>0||MarkdownLivePreview.PossibleLinkDefinitionText(text))return true;
        char marker='\0';
        for(int i=0;i<text.Length;i++){
            char c=text[i];if(c==' '||c=='\t')continue;
            if(c!='='&&c!='-'||marker!='\0'&&marker!=c)return false;
            marker=c;
        }
        return marker!='\0';
    }
    bool OutlineStructuralLine(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        return OutlineStructuralText(OutlineLineText(document,line));
    }
    bool OutlineParagraphLine(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        return MarkdownLivePreview.CanStartSetext(OutlineLineText(document,line));
    }
    bool OutlineSetextPair(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line){
        if(line==null||MarkdownLivePreview.ReadSetextUnderlineLevel(OutlineLineText(document,line.NextLine))==0)return false;
        return OutlineParagraphLine(document,line);
    }
    bool OutlineJoinedLine(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Document.DocumentLine line,int at){
        if(line==null||at<=line.Offset||at>=line.EndOffset)return false;
        int left=at-line.Offset,right=line.EndOffset-at;
        if(left<=MarkdownLivePreview.CodeLineLimit&&OutlineStructuralText(document.GetText(line.Offset,left)))return true;
        if(right>MarkdownLivePreview.CodeLineLimit)return false;
        string tail=document.GetText(at,right);
        return OutlineStructuralText(tail)||MarkdownLivePreview.SetextPairLevel(tail,OutlineLineText(document,line.NextLine))>0;
    }
    static char LiveCaretSentinel(string markdown){
        const int first=0xE100,count=0xF900-first;
        int[] used=null;
        for(int i=0;i<markdown.Length;i++){
            int n=markdown[i]-first;
            if(n<0||n>=count)continue;
            if(used==null)used=new int[count/32];
            used[n>>5]|=1<<(n&31);
        }
        if(used==null)return (char)first;
        for(int i=0;i<used.Length;i++){
            if(used[i]==-1)continue;
            int bit=0;
            while((used[i]&(1<<bit))!=0)bit++;
            return (char)(first+(i<<5)+bit);
        }
        return '\0';
    }
    internal static int LivePlainCaret(string markdown,int rawOffset,string imageLabel=null,string plainFull=null){
        if(rawOffset<=0||String.IsNullOrEmpty(markdown))return 0;
        return MapPlainCaret(new MarkdownPlainText.ModeSource(markdown),rawOffset,imageLabel,plainFull);
    }
    static int MapPlainCaret(MarkdownPlainText.ModeSource input,int rawOffset,string imageLabel,string plainFull){
        string markdown=input.Text;
        rawOffset=Math.Max(0,Math.Min(rawOffset,markdown.Length));
        if(rawOffset==0)return 0;
        if(rawOffset>0&&rawOffset<markdown.Length&&markdown[rawOffset-1]=='\r'&&markdown[rawOffset]=='\n')rawOffset++;
        else if(rawOffset>0&&rawOffset<markdown.Length&&Char.IsHighSurrogate(markdown[rawOffset-1])&&Char.IsLowSurrogate(markdown[rawOffset]))rawOffset--;
        int lineStart;
        ModeLines.Locate(markdown,rawOffset,out lineStart);
        if(input.Bare&&rawOffset==lineStart)
            return lineStart==0?0:ModeLines.CanonicalLength(markdown,lineStart);
        char sentinel=LiveCaretSentinel(markdown);
        if(sentinel!='\0'){
            if(input.Bare&&(plainFull==null||Object.ReferenceEquals(plainFull,markdown)||ModeLines.SameCanonical(markdown,0,markdown.Length,plainFull)))
                return ModeLines.CanonicalLength(markdown,rawOffset);
            string full=plainFull??input.Plain(imageLabel);
            string marked=input.Marked(rawOffset,sentinel,imageLabel);
            int at=marked.IndexOf(sentinel);
            if(at>=0&&ModeLines.SameCanonical(full,0,full.Length,marked,at))return at;
        }
        int plainLineStart=lineStart==0?0:MarkdownPlainText.ConvertedPrefixLength(markdown,lineStart,imageLabel);
        if(rawOffset==lineStart)return plainLineStart;
        return Math.Max(plainLineStart,MarkdownPlainText.ConvertedPrefixLength(markdown,rawOffset,imageLabel));
    }
    void PlaceLiveLiteralCaret(string plain,int rawOffset){
        int lineStart;
        int line=ModeLines.Locate(plain,rawOffset,out lineStart);
        var document=source.Document;var target=document.GetLineByNumber(Math.Min(document.LineCount,line));
        int column=Math.Max(0,rawOffset-lineStart);
        if(column>0){
            int next,end=ModeLines.End(plain,lineStart,out next);
            if(target.Length!=end-lineStart)column=FullLiteralMarkdownPrefixLength(plain.Substring(lineStart,end-lineStart),column);
        }
        source.CaretIndex=target.Offset+Math.Min(column,target.Length);
    }
    void MenuKeyCommitComposition(object sender,System.Windows.Input.KeyEventArgs e){
        if(e.Handled)return;
        var key=ShortcutGesture.EventKey(e,captureIme:false);
        if(key==System.Windows.Input.Key.LeftAlt||key==System.Windows.Input.Key.RightAlt)return;
        bool activation=key==System.Windows.Input.Key.F10||(e.Key==System.Windows.Input.Key.System&&(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Alt)!=0&&(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)==0);
        if(!activation)return;
        if(ImeTrace.Enabled)ImeTrace.Write("menu key activation key="+e.Key+" systemKey="+(e.Key==System.Windows.Input.Key.System?e.SystemKey.ToString():"-")+" focus="+FocusName());
        CommitCompositionForMenu("key");
    }
    void CommitCompositionForMenu(string reason){
        if(!IsActive)return;
        if(MenuOwnsFocus()){
            if(ImeTrace.Enabled)ImeTrace.Write("menu commit skipped menu focus reason="+reason+" focus="+FocusName());
            return;
        }
        BeginEditorCommit("menu "+reason);
    }
    internal static string FocusName(){
        var focused=System.Windows.Input.Keyboard.FocusedElement;
        return focused==null?"null":focused.GetType().Name;
    }
    sealed class ReadingAnchor {internal int Offset,SideOffset;internal double Top,Height,Left,SideX;internal bool Caret,HasSideAnchor;}
    ReadingAnchor BeginSurfaceChange(){
        if(!ReadingSurfaceReady())return null;
        var anchor=CaptureReadingAnchor();BeginViewTransition();return anchor;
    }
    // A new preview session restores heading folds at Background, after the anchor has settled.
    void RestoreSurfaceAnchor(ReadingAnchor anchor){
        if(LivePreviewAttached&&livePreview!=null&&HeadingFold.HasAny(source.Document))livePreview.ReapplyHeadingFolds();
        var focus=FocusSurface.Of(source);if(focus!=null)focus.KeepViewAfterBulkEdit();
        ViewHold.Start(this,anchor);
    }
    ReadingAnchor CaptureReadingAnchor(){
        var anchor=new ReadingAnchor {Offset=source.CaretIndex,Left=source.HorizontalOffset};
        var row=source.GetRectFromCharacterIndex(anchor.Offset);anchor.Caret=RowShown(row);
        if(!anchor.Caret){anchor.Offset=FirstVisibleSourceOffset();row=source.GetRectFromCharacterIndex(anchor.Offset);}
        if(!row.IsEmpty){anchor.Top=row.Top;anchor.Height=row.Height;}
        CaptureSideAnchor(anchor);
        return anchor;
    }
    void CaptureSideAnchor(ReadingAnchor anchor){
        anchor.HasSideAnchor=false;anchor.SideOffset=0;anchor.SideX=0;
        if(source==null||source.WordWrap||source.Document==null)return;
        int offset=Math.Max(0,Math.Min(anchor.Offset,source.Document.TextLength));
        var line=source.Document.GetLineByOffset(offset);
        if(line.Length<=LongLineWindow.Threshold)return;
        var view=source.TextArea.TextView;
        if(view==null||!view.VisualLinesValid)return;
        if(anchor.Caret){
            double x;
            if(TryVisualXOnScreen(source.Document,view,offset,out x)&&x>=0&&x<=view.ActualWidth){
                anchor.HasSideAnchor=true;anchor.SideOffset=offset;anchor.SideX=x;return;
            }
        }
        var visual=view.GetVisualLine(line.LineNumber);
        int leftOffset=line.Offset;
        if(visual!=null&&!visual.IsDisposed&&visual.TextLines.Count>0){
            var lineRow=visual.TextLines[0];
            var hit=lineRow.GetCharacterHitFromDistance(Math.Max(0,Math.Min(lineRow.WidthIncludingTrailingWhitespace,view.HorizontalOffset)));
            int column=Math.Max(0,Math.Min(visual.VisualLength,hit.FirstCharacterIndex));
            leftOffset=line.Offset+visual.GetRelativeOffset(column);
        }
        leftOffset=Math.Max(line.Offset,Math.Min(line.EndOffset,leftOffset));
        anchor.HasSideAnchor=true;anchor.SideOffset=leftOffset;anchor.SideX=0;
    }
    static bool TryVisualXOnScreen(ICSharpCode.AvalonEdit.Document.TextDocument document,ICSharpCode.AvalonEdit.Rendering.TextView view,int offset,out double x){
        x=double.NaN;
        if(document==null||view==null)return false;
        var pos=new ICSharpCode.AvalonEdit.TextViewPosition(document.GetLocation(Math.Max(0,Math.Min(offset,document.TextLength))));
        double docX=view.GetVisualPosition(pos,ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle).X;
        double screenX=docX-view.HorizontalOffset;
        if(double.IsNaN(screenX)||double.IsInfinity(screenX))return false;
        x=screenX;return true;
    }
    double HorizontalAnchorOffset(ReadingAnchor anchor){
        if(!anchor.HasSideAnchor||source==null||source.Document==null)return double.NaN;
        var view=source.TextArea.TextView;if(view==null)return double.NaN;
        int offset=Math.Max(0,Math.Min(anchor.SideOffset,source.Document.TextLength));
        var line=source.Document.GetLineByOffset(offset);
        var visual=view.GetOrConstructVisualLine(line);
        if(visual==null||visual.IsDisposed)return double.NaN;
        double liveX;
        if(!TryVisualXOnScreen(source.Document,view,offset,out liveX))return double.NaN;
        return Math.Max(0,view.HorizontalOffset+liveX-anchor.SideX);
    }
    int FirstVisibleSourceOffset(){
        var view=source.TextArea.TextView;if(view==null)return 0;
        view.EnsureVisualLines();
        var position=view.GetPositionFloor(new System.Windows.Point(view.ScrollOffset.X,view.ScrollOffset.Y));
        if(position.HasValue)return Math.Max(0,Math.Min(source.Document.TextLength,source.Document.GetOffset(position.Value.Location)));
        int line=source.GetFirstVisibleLineIndex();
        return line<0?0:source.GetCharacterIndexFromLineIndex(line);
    }
    int TextLineAt(int offset){
        string value=documentText;
        return TextLineAt(value,ActualSourceOffset(value,offset));
    }
    static int TextLineAt(string value,int offset){
        int start;
        return ModeLines.Locate(value,offset,out start);
    }
    void RestoreReadingAnchor(ReadingAnchor anchor){
        if(anchor==null)return;
        ViewHold.End(source);
        DocumentTab document=activeDocument;int version=viewTransitionVersion;
        Action apply=delegate{
            if(fileOpenClosed||version!=viewTransitionVersion||!Object.ReferenceEquals(activeDocument,document))return;
            var targetDocument=source.Document;if(targetDocument==null||targetDocument.LineCount==0)return;
            int number=targetDocument.GetLineByOffset(Math.Max(0,Math.Min(anchor.Offset,targetDocument.TextLength))).LineNumber;
            UpdateLayout();source.ScrollToLine(number-1);UpdateLayout();
            var view=source.TextArea.TextView;
            view.EnsureVisualLines();
            if(wordWrap)LongLineWindow.PrepareAnchor(source,anchor.Offset,anchor.Top-SourceChromeTop(source));
            else if(anchor.HasSideAnchor)LongLineWindow.PrepareHorizontalAnchor(source,anchor.SideOffset);
            view.EnsureVisualLines();
            ScrollToReadingAnchor(ReadingAnchorTarget(anchor,false));
            if(!wordWrap&&anchor.HasSideAnchor){
                double left=HorizontalAnchorOffset(anchor);
                if(!double.IsNaN(left))source.ScrollToHorizontalOffset(Math.Min(left,Math.Max(0,source.ExtentWidth-source.ViewportWidth)));
            }
        };
        apply();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(delegate{apply();}));
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{if(version==viewTransitionVersion){apply();EndViewTransition();}}));
    }
    void SetLiveMode(bool live){
        if(ImeTrace.Enabled)ImeTrace.Write("SetLiveMode live="+live+" hideMarkers="+hideMarkers+" focus="+FocusName());
        if(HasQueuedEditorActions()){
            RunAfterEditorComposition("live mode",delegate{SetLiveMode(live);},onDropped:UpdateLiveModeMenu);
            return;
        }
        CommitCompositionBeforeViewChange();
        var anchor=BeginSurfaceChange();
        hideMarkers=!live;
        UpdateLivePreview();if(anchor!=null)RestoreSurfaceAnchor(anchor);
        SyncOtherWindowPreferences(delegate(MainWindow window){
            if(window.savedPreferences!=null){window.savedPreferences.HideMarkers=hideMarkers;window.lastPreferences=null;}
            var otherAnchor=window.BeginSurfaceChange();
            window.UpdateLivePreview();if(otherAnchor!=null)window.RestoreSurfaceAnchor(otherAnchor);
        });
        UpdateLiveModeMenu();SavePreferences();
    }
    void UpdateLiveModeMenu(){
        bool live=!hideMarkers;bool self=false;
        var app=System.Windows.Application.Current;
        if(app!=null)foreach(System.Windows.Window candidate in app.Windows){
            var window=candidate as MainWindow;if(window==null)continue;
            if(Object.ReferenceEquals(window,this))self=true;
            if(window.liveModeMenu!=null)window.liveModeMenu.IsChecked=live;
        }
        if(!self&&liveModeMenu!=null)liveModeMenu.IsChecked=live;
    }
    void SetHeadingMarkStyle(int style){
        if(style<0||style>2)style=0;
        if(HasQueuedEditorActions()){
            RunAfterEditorComposition("heading marks",delegate{SetHeadingMarkStyle(style);},onDropped:UpdateHeadingMarksMenu);
            return;
        }
        CommitCompositionBeforeViewChange();
        var anchor=BeginSurfaceChange();
        headingMarkStyle=style;if(style!=2)headingMarkLast=style;
        UpdateLivePreview();if(anchor!=null)RestoreSurfaceAnchor(anchor);
        SyncOtherWindowPreferences(delegate(MainWindow window){
            if(window.savedPreferences!=null){window.savedPreferences.HeadingMarkStyle=headingMarkStyle;window.savedPreferences.HeadingMarkLast=headingMarkLast;window.lastPreferences=null;}
            var otherAnchor=window.BeginSurfaceChange();
            window.UpdateLivePreview();if(otherAnchor!=null)window.RestoreSurfaceAnchor(otherAnchor);
        });
        UpdateHeadingMarksMenu();SavePreferences();
    }
    void ToggleHeadingMarksFromHeader(){SetHeadingMarkStyle(headingMarkStyle!=2?2:headingMarkLast);}
    void UpdateHeadingMarksMenu(){
        bool self=false;
        var app=System.Windows.Application.Current;
        if(app!=null)foreach(System.Windows.Window candidate in app.Windows){
            var window=candidate as MainWindow;if(window==null)continue;
            if(Object.ReferenceEquals(window,this))self=true;
            window.ShowHeadingMarksMenu();
        }
        if(!self)ShowHeadingMarksMenu();
    }
    void ShowHeadingMarksMenu(){
        if(headingMarksMenu!=null&&headingMarksMenu.IsChecked!=(headingMarkStyle!=2))headingMarksMenu.IsChecked=headingMarkStyle!=2;
        for(int i=0;i<headingMarkChoices.Length;i++)if(headingMarkChoices[i]!=null&&headingMarkChoices[i].IsChecked!=(i==headingMarkStyle))headingMarkChoices[i].IsChecked=i==headingMarkStyle;
    }

    static string OutlineText(System.Windows.DependencyObject node){
        var block=node as System.Windows.Controls.TextBlock;if(block!=null)return block.Text+" ";
        var item=node as System.Windows.Controls.TreeViewItem;if(item!=null&&item.Header is System.Windows.DependencyObject)return OutlineText((System.Windows.DependencyObject)item.Header);
        var text=new System.Text.StringBuilder();
        foreach(object child in System.Windows.LogicalTreeHelper.GetChildren(node)){var element=child as System.Windows.DependencyObject;if(element!=null&&!(element is System.Windows.Controls.TreeViewItem))text.Append(OutlineText(element));}
        return text.ToString();
    }
#if PROBES
    static void VerifyLiveToolbarRegression(MainWindow window,Action<string,bool,string> check,string loadFile){
        string[] samples={"body","# title","first\nsecond","head\nlast","- ## item","> - ## item"};
        string[] expected={"### body","### title","### first\n### second","head\n### last","### item","> ### item"};
        string[] names={"body line","heading line","selection","end of document","list heading","quoted list heading"};
        for(int i=0;i<samples.Length;i++){
            window.SetText(samples[i]);window.SetMode(true);LongLineBench.Idle();
            int at=i==3?samples[i].Length:i==2?0:Math.Min(2,samples[i].Length);window.source.Select(at,i==2?samples[i].Length:0);
            window.headingButtons[2].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));LongLineBench.Idle();
            bool applied=window.source.Document.Text==expected[i];
            check("live heading menu click on "+names[i],applied,"source/expected match="+applied);
            window.Undo();LongLineBench.Idle();
            check("live heading menu undo on "+names[i],window.source.Document.Text==samples[i],"one step="+(window.source.Document.Text==samples[i]));
            window.Redo();LongLineBench.Idle();check("live heading menu redo on "+names[i],window.source.Document.Text==expected[i],"restored="+(window.source.Document.Text==expected[i]));
        }
        window.SetText("# title");window.source.Select(3,0);
        window.headingButtons[0].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));LongLineBench.Idle();
        check("live heading menu same level toggles off",window.source.Document.Text=="title","same-level click");window.Undo();LongLineBench.Idle();
        string before=window.source.Document.Text;bool undo=window.History.CanUndo,redo=window.History.CanRedo;int start=window.source.SelectionStart,length=window.source.SelectionLength;
        window.RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){var invalid=new CommandResult();invalid.Add(2,3,"bad");invalid.Add(1,3,"overlap");return invalid;});
        check("invalid toolbar command is atomic",window.source.Document.Text==before&&window.History.CanUndo==undo&&window.History.CanRedo==redo&&window.source.SelectionStart==start&&window.source.SelectionLength==length,"buffer/selection/history unchanged");
        window.RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){throw new ArgumentException("probe command failure");});
        check("toolbar exception does not escape",window.source.Document.Text==before,"source unchanged");
        bool failOnce=true;EventHandler<ICSharpCode.AvalonEdit.Document.DocumentChangeEventArgs> failure=delegate{if(failOnce){failOnce=false;throw new ArgumentException("probe apply failure");}};
        window.source.Document.Changed+=failure;
        try{window.RunLiveCommand(delegate(ICSharpCode.AvalonEdit.Document.TextDocument d,int s,int l){var edits=new CommandResult();edits.Add(d.TextLength-1,1,"X");edits.Add(0,1,"Y");return edits;});}
        finally{window.source.Document.Changed-=failure;}
        check("partially applied toolbar command rolls back",window.source.Document.Text==before&&window.History.CanUndo==undo&&window.History.CanRedo==redo,"buffer/history unchanged");
        foreach(bool live in new[]{false,true,false,true}){
            window.SetLiveMode(live);LongLineBench.Idle();VerifyToolbarSizeInk(window,check,"after mode switch "+live);
            window.LoadFileCore(loadFile);window.SetMode(true);LongLineBench.Idle();VerifyToolbarSizeInk(window,check,"after file load "+live);
            window.SetText("font number");window.SetMode(true);LongLineBench.Idle();
            foreach(bool darkMode in new[]{false,true}){
                window.SetDark(darkMode);window.ApplyLanguage();LongLineBench.Idle();window.sizes.ApplyTemplate();
                var field=window.sizes.Template.FindName("PART_EditableTextBox",window.sizes) as System.Windows.Controls.TextBox;
                check("size number survives language/theme "+live+"/"+darkMode,field!=null&&field.Visibility==System.Windows.Visibility.Visible&&field.Text==window.sizes.Text&&field.Text.Contains("px")&&field.ActualWidth>20,"number="+window.sizes.Text);
                VerifyToolbarSizeInk(window,check,"theme/language "+live+"/"+darkMode);
            }
            var sizeField=window.SizeCaptionField();
            check("font size editor disables IME "+live,sizeField!=null&&!System.Windows.Input.InputMethod.GetIsInputMethodEnabled(sizeField),"editable textbox");
            window.source.Select(0,4);string priorSize=window.sizes.Text;
            window.sizes.IsDropDownOpen=true;LongLineBench.Idle();bool opened=window.sizes.IsDropDownOpen;
            window.sizes.SelectedItem="24 px";window.sizes.IsDropDownOpen=false;LongLineBench.Idle();
            check("passive size dismiss preserves caption and document "+live,opened&&window.sizes.Text==priorSize&&window.source.Document.Text=="font number","caption="+window.sizes.Text);
            window.sizes.IsDropDownOpen=true;LongLineBench.Idle();window.sizes.SelectedItem="24 px";window.sizes.Text="22";
            window.FontSizeKeyDown(window.sizes,new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});LongLineBench.Idle();
            check("size dropdown Enter commits typed value "+live,window.source.Document.Text.Contains("font-size:22px"),"Enter=22, preset=24");
            window.sizes.Text="28";window.FontSizeKeyDown(window.sizes,new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});LongLineBench.Idle();
            check("size keyboard entry applies "+live,window.source.Document.Text.Contains("font-size:28px"),"Enter=28");
            window.FlushDocumentChanges();string unchanged=window.text;window.sizes.Text="99";window.FontSizeKeyDown(window.sizes,new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window),0,System.Windows.Input.Key.Escape){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent});LongLineBench.Idle();
            check("size Escape leaves document unchanged "+live,window.text==unchanged,"unchanged="+(window.text==unchanged));
            window.SetText("<span style=\"font-size:150%\">relative</span> <span style=\"font-size:100em\">large</span>");
            LongLineBench.Idle();
            window.source.Select(window.source.Document.Text.IndexOf("relative",StringComparison.Ordinal)+2,0);
            double baseSize=window.livePreview.Options.FontSize;
            double relativeSize=window.LiveDrawnSize();
            window.source.Select(window.source.Document.Text.IndexOf("large",StringComparison.Ordinal)+2,0);
            check("size caption uses relative scale and drawn bounds "+live,Math.Abs(relativeSize-Math.Min(120,baseSize*1.5))<0.01&&Math.Abs(window.LiveDrawnSize()-120)<0.01,"percent="+relativeSize+", em="+window.LiveDrawnSize());
        }
        window.SetDark(false);
        var fixture=new System.Text.StringBuilder();for(int i=0;i<50;i++)fixture.Append("body ").Append(i).Append('\n');fixture.Append("| a | b |\n|---|---|\n| x | y |\n\nafter table\n");for(int i=0;i<50;i++)fixture.Append("tail ").Append(i).Append('\n');
        window.SetText(fixture.ToString());LongLineBench.Idle();var tableLine=window.source.Document.GetLineByNumber(53);var after=window.source.Document.GetLineByNumber(55);
        window.source.Select(tableLine.Offset+2,0);window.source.ScrollToLine(49);LongLineBench.Idle();window.UpdateTableTools();LongLineBench.Idle();
        check("table toolbar appears in table",window.tableToolsHost.Visibility==System.Windows.Visibility.Visible,"shown="+window.tableToolsHost.Visibility);
        window.source.Select(after.Offset+2,0);window.source.ScrollToVerticalOffset(window.source.VerticalOffset+100);LongLineBench.Idle();
        check("table toolbar leaves table once",window.tableToolsHost.Visibility==System.Windows.Visibility.Collapsed,"hidden="+window.tableToolsHost.Visibility);
        int toggles=0;var descriptor=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.UIElement.VisibilityProperty,typeof(System.Windows.Controls.Border));EventHandler changed=delegate{toggles++;};descriptor.AddValueChanged(window.tableToolsHost,changed);
        try{
            window.source.Select(tableLine.Offset+2,0);LongLineBench.Idle();window.source.Select(after.Offset+2,0);LongLineBench.Idle();
            double offset=window.source.VerticalOffset;for(int i=0;i<8;i++){window.UpdateTools();window.UpdateLayout();LongLineBench.Idle();}
            check("table toolbar has no layout feedback",toggles==2&&window.tableToolsHost.Visibility==System.Windows.Visibility.Collapsed&&Math.Abs(window.source.VerticalOffset-offset)<1,"visibility changes="+toggles+", scroll drift="+Math.Abs(window.source.VerticalOffset-offset));
        }finally{descriptor.RemoveValueChanged(window.tableToolsHost,changed);}
    }
    static void VerifyToolbarSizeInk(MainWindow window,Action<string,bool,string> check,string step){
        window.UpdateLayout();var combo=window.sizes;combo.ApplyTemplate();var field=combo.Template.FindName("PART_EditableTextBox",combo) as System.Windows.Controls.TextBox;int count=0;
        if(field!=null&&field.ActualWidth>0&&field.ActualHeight>0){
            int width=(int)Math.Ceiling(combo.ActualWidth),height=(int)Math.Ceiling(combo.ActualHeight);var visual=new System.Windows.Media.DrawingVisual();
            using(var drawing=visual.RenderOpen()){drawing.DrawRectangle((System.Windows.Media.Brush)window.Resources["Ribbon"],null,new System.Windows.Rect(0,0,width,height));drawing.DrawRectangle(new System.Windows.Media.VisualBrush(combo),null,new System.Windows.Rect(0,0,width,height));}
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(width,height,96,96,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(visual);var pixels=new byte[width*height*4];bitmap.CopyPixels(pixels,width*4,0);
            var rect=field.TransformToAncestor(combo).TransformBounds(new System.Windows.Rect(0,0,field.ActualWidth,field.ActualHeight));
            for(int y=Math.Max(1,(int)Math.Ceiling(rect.Top)+2);y<Math.Min(height-1,(int)Math.Floor(rect.Bottom)-2);y++)for(int x=Math.Max(1,(int)Math.Ceiling(rect.Left)+2);x<Math.Min(width-1,(int)Math.Floor(rect.Right)-2);x++){int at=(y*width+x)*4;if(window.dark?pixels[at]>140&&pixels[at+1]>140&&pixels[at+2]>140:pixels[at]<160&&pixels[at+1]<160&&pixels[at+2]<160)count++;}
        }
        double number;bool numeric=Double.TryParse((combo.Text??"").Replace("px","").Trim(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out number);
        check("size displayed ink "+step,numeric&&field!=null&&field.IsVisible&&field.Text==combo.Text&&count>=10,"text=["+combo.Text+"], contrasting text pixels="+count+", dark="+window.dark);
    }
    static void WaitToolbarRegression(int milliseconds){
        var frame=new System.Windows.Threading.DispatcherFrame();var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(milliseconds)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);LongLineBench.Idle();
    }
    static void VerifyUnderscoreSpaceDelete(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            hideMarkers=true;window.UpdateLivePreview();LongLineBench.Idle();
            string[] fixtures={"_ab_ c","x _ab_ c","a b"};
            string[] expected={"*ab*c","x *ab*c","ab"};
            bool[] backs={true,false,true};
            for(int i=0;i<fixtures.Length;i++){
                window.SetText(fixtures[i]);window.SetMode(true);LongLineBench.Idle();
                int space=fixtures[i].LastIndexOf(' ');
                window.source.Select(backs[i]?space+1:space,0);LongLineBench.Idle();
                var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,backs[i]?System.Windows.Input.Key.Back:System.Windows.Input.Key.Delete){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                window.source.TextArea.RaiseEvent(args);
                if(!args.Handled){var down=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,backs[i]?System.Windows.Input.Key.Back:System.Windows.Input.Key.Delete){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};window.source.TextArea.RaiseEvent(down);}
                LongLineBench.Idle();
                string text=window.source.Document.Text;
                window.Undo();LongLineBench.Idle();
                bool restored=window.source.Document.Text==fixtures[i];
                check("underscore pair after a space delete: "+fixtures[i]+(backs[i]?" Backspace":" Delete"),text==expected[i]&&restored,"got=["+text+"] want=["+expected[i]+"] undo="+restored);
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void VerifyEnterUndoEnter(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            for(int round=0;round<4;round++){
                bool hide=round%2==0;
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string fixture=round<2?"a **굵게글자** b":"a **굵게글자** b\n\na **굵Z자** b\n\n- 목록 **굵게** 끝\n";
                window.SetText(fixture);window.SetMode(true);LongLineBench.Idle();
                int at=fixture.IndexOf("글",StringComparison.Ordinal);
                int firstAt=round<2?at:fixture.IndexOf("게",StringComparison.Ordinal);
                Action enter=delegate{
                    var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                    window.source.TextArea.RaiseEvent(args);
                    if(!args.Handled){var down=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};window.source.TextArea.RaiseEvent(down);}
                    LongLineBench.Idle();
                };
                window.source.Select(firstAt,0);LongLineBench.Idle();
                enter();
                string first=window.source.Document.Text;
                window.Undo();LongLineBench.Idle();
                string undone=window.source.Document.Text;int caret=window.source.CaretOffset;
                window.source.Select(at,0);LongLineBench.Idle();
                enter();
                string second=window.source.Document.Text;
                string view=(hide?"basic":"live")+(round<2?"":" long doc, first Enter elsewhere");
                string wantSecond=fixture.Substring(0,at)+"**\n**"+fixture.Substring(at);
                var doc=window.source.Document;var second2=doc.LineCount>=2?doc.GetLineByNumber(2):null;
                string onCaret=second2==null?"?":DrawnWeight(window,second2,second2.Offset+2);
                window.source.Select(1,0);LongLineBench.Idle();
                string offCaret=second2==null?"?":DrawnWeight(window,second2,second2.Offset+2);
                string parsed=second2==null?"?":StackedDrawnFlags(window.livePreview.Info(second2),2);
                check(view+" Enter, Undo, Enter draws the second line bold",offCaret=="Bold"&&parsed.StartsWith("B",StringComparison.Ordinal)&&(hide?onCaret=="Bold":true),
                    "onCaret="+onCaret+" offCaret="+offCaret+" parsed="+parsed);
                check(view+" Enter, Undo, Enter splits the pair again",undone==fixture&&second==wantSecond&&(round>=2||first==wantSecond),
                    "first=["+first.Replace("\n","|")+"] undone=["+undone+"] caretAfterUndo="+caret+"/"+at+" second=["+second.Replace("\n","|")+"]");
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void VerifyWordDeleteEmptiesPair(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            foreach(bool hide in new[]{true,false}){
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string view=hide?"basic":"live";
                string[] fixtures={"a **굵게글자** b","a **굵게 글자** b","a `코드` b","a **글자 굵게** b"};
                string[] anchors={"** b","** b","` b","글자"};
                string[] expected={"a  b","a **굵게**  b","a  b","a **굵게** b"};
                bool[] forward={false,false,false,true};
                for(int i=0;i<fixtures.Length;i++){
                    window.SetText(fixtures[i]);window.SetMode(true);LongLineBench.Idle();
                    window.source.Select(forward[i]?fixtures[i].IndexOf(anchors[i],StringComparison.Ordinal):fixtures[i].LastIndexOf(anchors[i],StringComparison.Ordinal),0);LongLineBench.Idle();
                    (forward[i]?System.Windows.Documents.EditingCommands.DeleteNextWord:System.Windows.Documents.EditingCommands.DeletePreviousWord).Execute(null,window.source.TextArea);LongLineBench.Idle();
                    string text=window.source.Document.Text;
                    window.Undo();LongLineBench.Idle();
                    bool restored=window.source.Document.Text==fixtures[i];
                    check(view+" Ctrl+Backspace word delete: "+fixtures[i],text==expected[i]&&restored,"got=["+text+"] want=["+expected[i]+"] undo="+restored);
                }
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void SelectionPrepare(MainWindow window,string fixture,int start,int length){
        window.SetText(fixture);window.SetMode(true);LongLineBench.Idle();window.source.Select(start,length);LongLineBench.Idle();
    }
    static string selectionKeyTrace="";
    static void SelectionKey(MainWindow window,System.Windows.Input.Key key){
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        window.source.TextArea.RaiseEvent(args);
        selectionKeyTrace="handled="+args.Handled+" selectionAfterPreview="+window.source.SelectionStart+"+"+window.source.SelectionLength+" text=["+window.source.Document.Text+"]";
        if(!args.Handled)(key==System.Windows.Input.Key.Back?System.Windows.Documents.EditingCommands.Backspace:System.Windows.Documents.EditingCommands.Delete).Execute(null,window.source.TextArea);
        LongLineBench.Idle();
    }
    static void SelectionType(MainWindow window,string text){
        window.source.TextArea.PerformTextInput(text);LongLineBench.Idle();
    }
    static bool SelectionBalanced(string text){
        foreach(string marker in new[]{"**","~~","`"}){int count=0,at=0;while((at=text.IndexOf(marker,at,StringComparison.Ordinal))>=0){count++;at+=marker.Length;}if(count%2!=0)return false;}
        return true;
    }
    static void VerifySelectionMarkerEdits(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            foreach(bool hide in new[]{true,false}){
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string view=hide?"basic":"live";
                const string bold="**a b**";
                string got;
                string wantLast=hide?"**a** ":"**a **",wantFirst=hide?" **b**":"** b**";
                SelectionPrepare(window,bold,bold.IndexOf('b'),1);SelectionKey(window,System.Windows.Input.Key.Delete);got=window.source.Document.Text;
                check(view+" selection Delete of the last word: "+bold,got==wantLast,"got=["+got+"] want=["+wantLast+"] key: "+selectionKeyTrace);
                SelectionPrepare(window,bold,bold.IndexOf('b'),1);SelectionKey(window,System.Windows.Input.Key.Back);got=window.source.Document.Text;
                check(view+" selection Backspace of the last word: "+bold,got==wantLast,"got=["+got+"] want=["+wantLast+"] key: "+selectionKeyTrace);
                SelectionPrepare(window,bold,bold.IndexOf('a'),1);SelectionKey(window,System.Windows.Input.Key.Delete);got=window.source.Document.Text;
                check(view+" selection Delete of the first word: "+bold,got==wantFirst,"got=["+got+"] want=["+wantFirst+"] key: "+selectionKeyTrace);
                string wantC=hide?"**a** ":"**a **",wantCc=hide?"**a** c":"**a c**";int wantCaret=hide?6:4;
                SelectionPrepare(window,"**ab**",3,1);SelectionType(window," ");got=window.source.Document.Text;int caret=window.source.CaretOffset;
                check(view+" space typed over the last character: **ab**",got==wantC&&caret==wantCaret,"got=["+got+"] caret="+caret+" want=["+wantC+"] caret="+wantCaret);
                SelectionType(window,"c");got=window.source.Document.Text;
                check(view+" letter after that space: **ab**",got==wantCc,"got=["+got+"] want=["+wantCc+"]");
                string wantD=hide?"**a** ":"**a ",wantDc=hide?"**a** c":"**a c";int wantDCaret=hide?6:4;
                SelectionPrepare(window,"**ab**",3,3);SelectionType(window," ");got=window.source.Document.Text;caret=window.source.CaretOffset;
                check(view+" space typed over the last character and the closer: **ab**",got==wantD&&caret==wantDCaret,"got=["+got+"] caret="+caret+" want=["+wantD+"] caret="+wantDCaret);
                SelectionType(window,"c");got=window.source.Document.Text;
                check(view+" letter after that space (closer selected): **ab**",got==wantDc,"got=["+got+"] want=["+wantDc+"]");
                const string nested="**a ~~b c~~**";
                SelectionPrepare(window,nested,nested.Length,0);
                System.Windows.Documents.EditingCommands.DeletePreviousWord.Execute(null,window.source.TextArea);LongLineBench.Idle();
                got=window.source.Document.Text;
                check(view+" Ctrl+Backspace through nested pairs: "+nested,got=="**a ~~b~~** "&&SelectionBalanced(got),"got=["+got+"] balanced="+SelectionBalanced(got)+" want=[**a ~~b~~** ]");
                SelectionPrepare(window,nested,nested.Length-2,0);
                System.Windows.Documents.EditingCommands.DeletePreviousWord.Execute(null,window.source.TextArea);LongLineBench.Idle();
                got=window.source.Document.Text;
                check(view+" Ctrl+Backspace between stacked closers: "+nested,got=="**a ~~b~~** ","got=["+got+"] want=[**a ~~b~~** ]");
                SelectionPrepare(window,"`a`",3,0);
                var data=new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,"X");
                MarkdownClipboard.Set(data,"X");window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
                got=window.source.Document.Text;
                check(view+" paste after a closing backtick in a paragraph",got=="`a`X","got=["+got+"] want=[`a`X]");
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void TableEnterKey(MainWindow window){
        var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
        window.source.TextArea.RaiseEvent(args);
        if(!args.Handled){var down=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,System.Windows.Input.Key.Enter){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};window.source.TextArea.RaiseEvent(down);}
        window.FlushDocumentChanges();LongLineBench.Idle();
    }
    static string DrawnCodeRuns(MainWindow window,int lineNumber){
        var line=window.source.Document.GetLineByNumber(lineNumber);
        string row=window.source.Document.GetText(line);
        var info=window.livePreview==null?null:window.livePreview.Info(line);
        if(info==null)return "(no parse)";
        var runs=new System.Text.StringBuilder();var current=new System.Text.StringBuilder();bool open=false;
        for(int i=0;i<row.Length;i++){
            bool hidden=false;
            foreach(var run in info.Replacements)if(run.Kind==MarkdownLivePreview.ReplacementKind.Hidden&&run.Length>0&&i>=run.Start&&i<run.Start+run.Length){hidden=true;break;}
            bool code=StackedDrawnFlags(info,i)[3]=='C';
            if(code){if(!hidden){current.Append(row[i]);open=true;}}
            else if(open){runs.Append('[').Append(current).Append(']');current.Length=0;open=false;}
        }
        if(open)runs.Append('[').Append(current).Append(']');
        return runs.ToString();
    }
    static void TableCodeCase(MainWindow window,Action<string,bool,string> check,string name,string row,string anchor,int anchorShift,int selectLength,string pasted,string wantRuns){
        const string head="| h | i |\n| --- | --- |\n";
        string fixture=head+row+"\n";
        window.SetText(fixture);window.SetMode(true);LongLineBench.Idle();
        window.source.Select(head.Length+row.IndexOf(anchor,StringComparison.Ordinal)+anchorShift,selectLength);LongLineBench.Idle();
        if(pasted==null)TableEnterKey(window);
        else{
            var data=new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,pasted);
            MarkdownClipboard.Set(data,pasted);window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
        }
        string text=window.source.Document.Text;
        var line=window.source.Document.GetLineByNumber(3);
        string got=window.source.Document.GetText(line);
        string runs=DrawnCodeRuns(window,3);
        int breaks=0,at=0;while((at=got.IndexOf("<br>",at,StringComparison.Ordinal))>=0){breaks++;at+=4;}
        bool cellsKept=window.source.Document.LineCount==fixture.Split('\n').Length&&got.StartsWith("| ",StringComparison.Ordinal)&&got.EndsWith(" | e |",StringComparison.Ordinal);
        check(name,runs==wantRuns&&breaks==1&&cellsKept,"row=["+got+"] drawnCode="+runs+" want="+wantRuns+" breaks="+breaks+" cellsKept="+cellsKept);
    }
    static void VerifyTableEdgeEdits(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            foreach(bool hide in new[]{true,false}){
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string view=hide?"basic":"live";
                TableCodeCase(window,check,view+" cell Enter before an inner backtick keeps both code spans","| ``a`b`` | e |","a`b",1,0,null,"[a][`b]");
                TableCodeCase(window,check,view+" cell Enter after an inner backtick keeps both code spans","| ``a`b`` | e |","a`b",2,0,null,"[a`][b]");
                TableCodeCase(window,check,view+" cell Enter in the middle of a plain code span (control)","| `ab` | e |","ab",1,0,null,"[a][b]");
                TableCodeCase(window,check,view+" cell Enter over a selection inside a code span","| `a b c` | e |","b",0,1,null,"[a ][ c]");
                TableCodeCase(window,check,view+" cell multi-line paste into a code span","| `ab` | e |","ab",1,0,"x\ny","[ax][yb]");
                TableCodeCase(window,check,view+" cell multi-line paste over a selection inside a code span","| `a b c` | e |","b",0,1,"x\ny","[a x][y c]");
                bool balancedTail=true;
                {
                    const string tail="| a | b |\n| --- | --- |\n| c | d |\n\n**a b**";
                    int cut=tail.IndexOf("b**",StringComparison.Ordinal);
                    SelectionPrepare(window,tail,0,cut);SelectionKey(window,System.Windows.Input.Key.Delete);
                    string got=window.source.Document.Text;
                    balancedTail=SelectionBalanced(got);
                    bool ok=hide?(balancedTail&&got.Trim()=="**b**"):got==tail.Substring(cut);
                    check(view+" Delete from a table into a paragraph pair keeps the pair balanced",ok,"got=["+got+"] balanced="+balancedTail+" key: "+selectionKeyTrace);
                    SelectionPrepare(window,tail,0,cut);SelectionKey(window,System.Windows.Input.Key.Back);
                    got=window.source.Document.Text;
                    ok=hide?(SelectionBalanced(got)&&got.Trim()=="**b**"):got==tail.Substring(cut);
                    check(view+" Backspace from a table into a paragraph pair keeps the pair balanced",ok,"got=["+got+"] key: "+selectionKeyTrace);
                    const string front="**a b**\n\n| a | b |\n| --- | --- |\n| c | d |";
                    int from=front.IndexOf("b**",StringComparison.Ordinal);
                    SelectionPrepare(window,front,from,front.Length-from);SelectionKey(window,System.Windows.Input.Key.Delete);
                    got=window.source.Document.Text;
                    ok=hide?got=="**a** ":got==front.Substring(0,from);
                    check(view+" Delete from a paragraph pair through a table end keeps the pair balanced",ok,"got=["+got+"] key: "+selectionKeyTrace);
                }
                {
                    const string mixed="para text\n\n| a | b |\n| --- | --- |\n| c | d |\n";
                    window.SetText(mixed);window.SetMode(true);LongLineBench.Idle();
                    int to=mixed.IndexOf("| c",StringComparison.Ordinal)+3;
                    window.source.Select(2,to-2);LongLineBench.Idle();
                    var data=new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,"X");
                    MarkdownClipboard.Set(data,"X");window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
                    check(view+" plain paste over a paragraph-to-row selection (log only)",true,"text=["+window.source.Document.Text.Replace("\n","\\n")+"]");
                }
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void VerifyStackedCloserTyping(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            hideMarkers=true;window.UpdateLivePreview();LongLineBench.Idle();
            string[] lines={"> 번****굵은 붙여넣기** 와 *기울임***","> 번****굵은 붙여넣기** 와 *기울임***","**a *b***","**a *b***","> 번****굵은 붙여넣기** 와 *기울임***","> 번****굵은 붙여넣기** 와 *기울임***"};int[] back={0,0,0,0,2,2};
            string[] typed={"`","a","c","`","`","a"};
            string[] names={"abuse line backtick","abuse line letter","stacked closer letter","stacked closer backtick","abuse line backtick after paste","abuse line letter after paste"};
            for(int i=0;i<lines.Length;i++){
                window.SetText(lines[i]);window.SetMode(true);LongLineBench.Idle();
                var session=window.livePreview;
                window.source.CaretIndex=window.source.Document.TextLength-back[i];LongLineBench.Idle();
                var lineBefore=window.source.Document.GetLineByNumber(1);
                var before=session.Info(lineBefore);
                int relative=window.source.CaretIndex-lineBefore.Offset;
                int inside=MarkdownLivePreview.Session.HiddenCloseInside(before,relative+back[i]);
                bool fb,fi,fs,fc;int fh;session.FormatAt(window.source.CaretIndex,out fb,out fi,out fs,out fc,out fh);string flags=(fb?"B":"-")+(fi?"I":"-")+(fs?"S":"-")+(fc?"C":"-");
                int emphasisBefore=StackedEmphasisCount(before),hiddenBefore=StackedHiddenLength(before);
                string source=window.source.Document.Text;
                window.source.TextArea.PerformTextInput(typed[i]);LongLineBench.Idle();
                string result=window.source.Document.Text;
                int at=0;while(at<source.Length&&at<result.Length&&source[at]==result[at])at++;
                bool oneChar=result.Length==source.Length+1&&result.Remove(at,1)==source;
                var after=window.livePreview.Info(window.source.Document.GetLineByNumber(1));
                int emphasisAfter=StackedEmphasisCount(after),hiddenAfter=StackedHiddenLength(after);
                string drawn=oneChar?StackedDrawnFlags(after,at):"?";
                check("stacked closer typing keeps every pair: "+names[i],oneChar&&(inside<0||at==inside)&&emphasisAfter==emphasisBefore&&hiddenAfter==hiddenBefore,"result="+result+", spot="+at+", inside="+inside+", emphasis="+emphasisBefore+"/"+emphasisAfter+", hidden="+hiddenBefore+"/"+hiddenAfter+", markers="+StackedMarkerList(before));
                check("stacked closer typing takes the toolbar style: "+names[i],oneChar&&drawn==flags,"toolbar="+flags+", drawn="+drawn);
                window.Undo();LongLineBench.Idle();
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static int StackedEmphasisCount(MarkdownLivePreview.LineInfo info){
        int count=0;foreach(var span in MarkdownInlineSpans.Build(info,info.Text))if(span.Kind==MarkdownInlineSpans.SpanKind.Emphasis)count++;
        return count;
    }
    static string StackedMarkerList(MarkdownLivePreview.LineInfo info){
        var list=new System.Text.StringBuilder();foreach(var run in info.Replacements)if(run.Kind==MarkdownLivePreview.ReplacementKind.Hidden&&!run.Prefix&&run.Length>0)list.Append(run.Start).Append('+').Append(run.Length).Append(' ');
        return list.ToString();
    }
    static int StackedHiddenLength(MarkdownLivePreview.LineInfo info){
        int total=0;foreach(var run in info.Replacements)if(run.Kind==MarkdownLivePreview.ReplacementKind.Hidden&&!run.Prefix&&run.Length>0)total+=run.Length;
        return total;
    }
    static string DrawnWeight(MainWindow window,ICSharpCode.AvalonEdit.Document.DocumentLine line,int offset){
        var view=window.source.TextArea.TextView;
        var visual=view.GetVisualLine(line.LineNumber);
        if(visual==null)return "none";
        int relative=offset-visual.FirstDocumentLine.Offset;
        foreach(var element in visual.Elements){
            if(relative<element.RelativeTextOffset||relative>=element.RelativeTextOffset+element.DocumentLength)continue;
            if(element.TextRunProperties==null||element.DocumentLength==0)continue;
            return element.TextRunProperties.Typeface.Weight==System.Windows.FontWeights.Bold?"Bold":element.TextRunProperties.Typeface.Weight.ToString();
        }
        return "?";
    }
    static string StackedDrawnFlags(MarkdownLivePreview.LineInfo info,int relative){
        bool bold=false,italic=false,strike=false,code=false;
        foreach(var part in info.Styles){
            if(relative<part.Start||relative+1>part.Start+part.Length)continue;
            bold|=(part.Style&MarkdownLivePreview.Style.Bold)!=0;italic|=(part.Style&MarkdownLivePreview.Style.Italic)!=0;
            strike|=(part.Style&MarkdownLivePreview.Style.Strike)!=0;code|=(part.Style&MarkdownLivePreview.Style.Code)!=0;
        }
        return (bold?"B":"-")+(italic?"I":"-")+(strike?"S":"-")+(code?"C":"-");
    }
    static void VerifyPasteInsideSameStyle(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        const string table="| h | i |\n| --- | --- |\n| **번글자** | 끝 |\n";
        try{
            foreach(bool hide in new[]{true,false}){
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string view=hide?"basic":"live";
                PasteSameStyleCase(window,check,view+" bold into bold","**번글자**","번",false,"**굵은 붙여넣기**","**번굵은 붙여넣기글자**",1,new[]{"번","굵","글"},new[]{"B---","B---","B---"});
                PasteSameStyleCase(window,check,view+" bold with italic inside into bold","**번글자**","번",false,"**a *b* c**","**번a *b* c글자**",2,new[]{"a","b","글"},new[]{"B---","BI--","B---"});
                PasteSameStyleCase(window,check,view+" italic into bold stays","**번글자**","번",false,"*x*","**번*x*글자**",2,new[]{"x","글"},new[]{"BI--","B---"});
                PasteSameStyleCase(window,check,view+" bold into plain text unchanged","번글자","번",false,"**굵은 붙여넣기**","번**굵은 붙여넣기**글자",1,new[]{"번","굵","글"},new[]{"----","B---","----"});
                PasteSameStyleCase(window,check,view+" bold into bold table cell",table,"번",false,"**굵은 붙여넣기**","| **번굵은 붙여넣기글자** | 끝 |",1,new[]{"번","굵","글"},new[]{"B---","B---","B---"});
                PasteSameStyleCase(window,check,view+" bold over a selection inside bold","**번글자**","글",true,"**굵**","**번굵자**",1,new[]{"번","굵","자"},new[]{"B---","B---","B---"});
                PasteSameStyleCase(window,check,view+" strike into strike","~~번글자~~","번",false,"~~굵~~","~~번굵글자~~",1,new[]{"번","굵","글"},new[]{"--S-","--S-","--S-"});
                PasteSameStyleCase(window,check,view+" italic into italic","*번글자*","번",false,"*x*","*번x글자*",1,new[]{"번","x","글"},new[]{"-I--","-I--","-I--"});
                PasteSameStyleCase(window,check,view+" bold into italic stays","*번글자*","번",false,"**x**","*번**x**글자*",2,new[]{"번","x","글"},new[]{"-I--","BI--","-I--"});
                PasteSameStyleCase(window,check,view+" literal star in the paste untouched","**번글자**","번",false,"a * b","**번a * b글자**",1,new[]{"a","글"},new[]{"B---","B---"});
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
        string kept=StripPastedPairs("**_a** *b_c*",new System.Collections.Generic.HashSet<string>{"**"});
        check("strip keeps the other pair at its shifted place",kept=="_a *b_c*","got=["+kept+"]");
        string repaired=StripPastedPairs("**a** b*",new System.Collections.Generic.HashSet<string>{"**"});
        check("strip with a literal star left over",repaired=="a b*","got=["+repaired+"]");
        string plain=StripPastedPairs("**x** *y*",new System.Collections.Generic.HashSet<string>{"**"});
        check("strip drops the same-kind pair and keeps the other",plain=="x *y*","got=["+plain+"]");
    }
    static void VerifyCellSpanPaste(MainWindow window,Action<string,bool,string> check){
        bool oldHide=hideMarkers;
        try{
            foreach(bool hide in new[]{true,false}){
                hideMarkers=hide;window.UpdateLivePreview();LongLineBench.Idle();
                string view=hide?"basic":"live";
                PasteSameStyleCase(window,check,view+" bold code into a cell after bold","| h | i |\n| --- | --- |\n| **x** | 끝 |\n","**x**",false,"**`a`**","| **x****`a`** | 끝 |",2,new[]{"x","a"},new[]{"B---","B--C"});
                PasteSameStyleCase(window,check,view+" bold code into a cell after code","| h | i |\n| --- | --- |\n| `x` | 끝 |\n","`x`",false,"**`a`**","| `x`**`a`** | 끝 |",1,new[]{"x","a"},new[]{"---C","B--C"});
                PasteSameStyleCase(window,check,view+" bold code into a cell after plain text","| h | i |\n| --- | --- |\n| x | 끝 |\n","x",false,"**`a`**","| x**`a`** | 끝 |",1,new[]{"x","a"},new[]{"----","B--C"});
            }
        }finally{hideMarkers=oldHide;window.UpdateLivePreview();LongLineBench.Idle();}
    }
    static void PasteSameStyleCase(MainWindow window,Action<string,bool,string> check,string name,string fixture,string anchor,bool select,string pasted,string expected,int pairs,string[] probes,string[] flags){
        window.SetText(fixture);window.SetMode(true);LongLineBench.Idle();
        int index=fixture.IndexOf(anchor,StringComparison.Ordinal);
        if(select)window.source.Select(index,anchor.Length);else window.source.Select(index+anchor.Length,0);
        LongLineBench.Idle();
        int lineNumber=window.source.Document.GetLineByOffset(index).LineNumber;
        var data=new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,pasted);
        MarkdownClipboard.Set(data,pasted);
        window.PasteData(data,false);window.FlushDocumentChanges();LongLineBench.Idle();
        var line=window.source.Document.GetLineByNumber(lineNumber);
        string row=window.source.Document.GetText(line);
        var info=window.livePreview==null?null:window.livePreview.Info(line);
        int found=info==null?-1:StackedEmphasisCount(info);
        var drawn=new System.Text.StringBuilder();bool flagsOk=info!=null;
        for(int i=0;i<probes.Length;i++){
            int at=row.IndexOf(probes[i],StringComparison.Ordinal);
            string got=info==null||at<0?"?":StackedDrawnFlags(info,at);
            drawn.Append(probes[i]).Append('=').Append(got).Append(' ');
            if(got!=flags[i])flagsOk=false;
        }
        check("paste inside same style "+name,row==expected&&found==pairs&&flagsOk,"row=["+row+"] want=["+expected+"], pairs="+found+"/"+pairs+", drawn "+drawn);
        window.Undo();LongLineBench.Idle();
        check("paste inside same style undoes in one step "+name,window.source.Document.Text==fixture,"text=["+window.source.Document.Text.Replace("\n","\\n")+"]");
    }
    static void VerifyTableToolbarExitRegression(MainWindow window,Action<string,bool,string> check){
        const string fixture="before table\n\n| a | b |\n|---|---|\n| x | y |\n\nafter table\n\ntail\n";
        foreach(string input in new[]{"caret API","keyboard","click hit-test"}){
            window.SetText(fixture);window.SetMode(true);LongLineBench.Idle();
            var line=window.source.Document.GetLineByNumber(5);window.source.Select(line.Offset+2,0);window.source.ScrollToHome();
            window.UpdateTools();WaitToolbarRegression(100);bool started=window.tableToolsHost.Visibility==System.Windows.Visibility.Visible;
            int changes=0;var descriptor=System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.UIElement.VisibilityProperty,typeof(System.Windows.Controls.Border));EventHandler changed=delegate{changes++;};descriptor.AddValueChanged(window.tableToolsHost,changed);
            try{
                if(input=="keyboard"){
                    for(int i=0;i<6&&window.LiveTableCaret;i++){
                        var key=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,System.Windows.Input.Key.Down){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};window.source.TextArea.RaiseEvent(key);
                    }
                }else{
                    int offset=window.source.Document.GetLineByNumber(7).Offset+2;
                    if(input=="click hit-test"){window.UpdateLayout();var rect=window.source.GetRectFromCharacterIndex(offset);offset=window.source.GetCharacterIndexFromPoint(new System.Windows.Point(rect.Left+1,rect.Top+rect.Height/2),true);}
                    if(offset>=0)window.source.Select(offset,0);
                }
                if(input=="click hit-test")window.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Input.Mouse.PreviewMouseUpEvent});
                window.UpdateTools();WaitToolbarRegression(500);double offsetAfter=window.source.VerticalOffset;window.UpdateTools();window.UpdateLayout();WaitToolbarRegression(100);
                double drift=Math.Abs(window.source.VerticalOffset-offsetAfter);
                check("table toolbar exit once "+input,started&&changes==1&&window.tableToolsHost.Visibility==System.Windows.Visibility.Collapsed&&drift<1,"started="+started+", visibility changes="+changes+", final="+window.tableToolsHost.Visibility+", post-settle drift="+drift);
            }finally{descriptor.RemoveValueChanged(window.tableToolsHost,changed);}
        }
    }
    internal static int VerifyLiveHost(string outDir){
        outDir=Path.GetFullPath(outDir);Directory.CreateDirectory(outDir);
        if(System.Windows.Application.Current==null)new System.Windows.Application {ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown};
        var report=new System.Text.StringBuilder("# LiveHostProbe\n\n");bool all=true;
        Action<string,bool,string> check=delegate(string name,bool ok,string detail){all&=ok;report.Append(ok?"PASS ":"FAIL ").Append(name).Append(": ").Append(detail).Append('\n');};
        string file=Path.Combine(outDir,"live-host.md");
        File.WriteAllText(file,"# 제목\n\n본문 **굵게** 문단.\n\n- 항목\n\n| a | b |\n|---|---|\n| 1 | 2 |\n",new System.Text.UTF8Encoding(false));
        MainWindow window=null;
        try{
            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};window.Show();window.Left=-20000;
            window.LoadFileCore(file);LongLineBench.Idle();
            check("open uses source surface",window.CodeMode&&window.source.Visibility==System.Windows.Visibility.Visible,"code="+window.CodeMode);
            Program.Snapshot(window,Path.Combine(outDir,"live-host-open.png"));
            check("preview attached",window.LivePreviewAttached&&double.IsNaN(window.source.TextArea.TextView.LineHeight),"attached="+window.LivePreviewAttached);
            check("read-only state follows editing",window.livePreview!=null&&window.livePreview.Options.ReadOnly==(!window.editing),"editing="+window.editing+", readOnly="+(window.livePreview==null?"-":window.livePreview.Options.ReadOnly.ToString()));
            if(window.editing)window.SetMode(false);LongLineBench.Idle();
            check("status shows reading mode",window.status.Text.StartsWith(window.T("읽기"),StringComparison.Ordinal),"status="+window.status.Text.Split(' ')[0]);
            window.SetMode(true);LongLineBench.Idle();
            check("status shows body editing",window.status.Text.StartsWith(window.T("수정"),StringComparison.Ordinal),"status="+window.status.Text.Split(' ')[0]);
            var session=window.livePreview;
            check("edit mode keeps session",session!=null&&window.LivePreviewAttached&&!session.Options.ReadOnly,"readOnly="+(session==null?"-":session.Options.ReadOnly.ToString()));
            window.source.CaretIndex=window.source.Document.GetLineByNumber(3).EndOffset;window.source.TextArea.PerformTextInput("추가");LongLineBench.Idle();
            check("text authority is the buffer",window.text.Contains("문단.추가")&&window.HasUnsavedChanges,"dirty="+window.HasUnsavedChanges);
            window.Undo();LongLineBench.Idle();
            check("undo through app history",!window.text.Contains("추가")&&window.text.Contains("문단."),"len="+window.text.Length);
            window.outline.Visibility=System.Windows.Visibility.Visible;window.sourceOutlineDirty=true;window.RefreshOutline();LongLineBench.Idle();
            var firstItem=window.outline.Items.Count==0?null:window.outline.Items[0] as System.Windows.Controls.TreeViewItem;
            check("outline lists heading",firstItem!=null&&OutlineText(firstItem).Contains("제목"),"items="+window.outline.Items.Count);
            window.source.CaretIndex=window.source.Document.GetLineByNumber(3).EndOffset;window.source.TextArea.PerformTextInput("본");LongLineBench.Idle();
            var afterBody=window.outline.Items.Count==0?null:window.outline.Items[0];
            check("body typing keeps outline",object.ReferenceEquals(firstItem,afterBody),"same="+object.ReferenceEquals(firstItem,afterBody));
            window.source.CaretIndex=window.source.Document.GetLineByNumber(1).EndOffset;window.source.TextArea.PerformTextInput("X");LongLineBench.Idle();
            for(var outlineDeadline=DateTime.UtcNow.AddSeconds(3);DateTime.UtcNow<outlineDeadline&&!Object.ReferenceEquals(window.displayedOutlineVersion,window.source.Document.Version);){System.Threading.Thread.Sleep(20);LongLineBench.Idle();}
            var renamed=window.outline.Items.Count==0?null:window.outline.Items[0] as System.Windows.Controls.TreeViewItem;
            check("heading typing refreshes outline",renamed!=null&&OutlineText(renamed).Contains("제목X"),"text="+(renamed==null?"-":OutlineText(renamed)));
            window.Undo();window.Undo();window.outline.Visibility=System.Windows.Visibility.Collapsed;LongLineBench.Idle();
            string original=window.text;
            int enabled=0;foreach(System.Windows.UIElement control in window.formatControls)if(control.IsEnabled)enabled++;
            check("format buttons enabled",window.LiveFormat&&window.boldButton.IsEnabled&&window.quoteButton.IsEnabled,"live="+window.LiveFormat+", enabled "+enabled+"/"+window.formatControls.Count+", bold="+window.boldButton.IsEnabled);
            int word=window.source.Document.GetLineByNumber(3).Offset+window.source.Document.GetText(window.source.Document.GetLineByNumber(3)).IndexOf("문단",StringComparison.Ordinal);
            window.source.Select(word,2);window.ToggleFormat("bold");LongLineBench.Idle();
            window.source.Select(word+3,0);window.UpdateTools();
            check("toolbar shows bold at caret",Object.Equals(window.boldButton.Tag,"Active")&&window.italicButton.Tag==null,"bold="+window.boldButton.Tag+", italic="+window.italicButton.Tag);
            check("bold edits the source",window.text.Contains("**문단**."),"line="+window.source.Document.GetText(window.source.Document.GetLineByNumber(3)));
            window.source.Select(word,0);window.SetHeading(3);LongLineBench.Idle();
            check("heading edits the source",window.source.Document.GetText(window.source.Document.GetLineByNumber(3)).StartsWith("### ",StringComparison.Ordinal),"line="+window.source.Document.GetText(window.source.Document.GetLineByNumber(3)));
            window.Undo();LongLineBench.Idle();window.Undo();LongLineBench.Idle();
            check("each command is one undo step",window.text==original,"len="+window.text.Length+"/"+original.Length);
            window.source.Select(window.source.Document.GetLineByNumber(3).EndOffset,0);
            window.ruleButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));LongLineBench.Idle();window.UpdateTools();
            string withRule=window.text;int ruleLines=window.source.Document.LineCount;
            var ruleCaretLine=window.source.Document.GetLineByOffset(window.source.CaretIndex);
            check("rule inserts and leaves the caret below",withRule!=original&&ruleCaretLine.Length==0&&ruleCaretLine.PreviousLine!=null&&MarkdownLivePreview.IsRuleLine(window.source.Document,ruleCaretLine.PreviousLine)&&window.ruleButton.Tag==null,"active="+window.ruleButton.Tag+", line="+ruleCaretLine.LineNumber);
            System.Windows.Documents.EditingCommands.MoveUpByLine.Execute(null,window.source.TextArea);LongLineBench.Idle();window.UpdateTools();
            var ruleLine=window.source.Document.GetLineByOffset(window.source.CaretIndex);
            bool backOnRule=MarkdownLivePreview.IsRuleLine(window.source.Document,ruleLine)&&Object.Equals(window.ruleButton.Tag,"Active");
            window.ruleButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));LongLineBench.Idle();window.UpdateTools();
            check("rule button removes the caret rule",backOnRule&&window.source.Document.LineCount<ruleLines&&!MarkdownLivePreview.IsRuleLine(window.source.Document,window.source.Document.GetLineByOffset(window.source.CaretIndex))&&window.ruleButton.Tag==null,"lines="+window.source.Document.LineCount+"/"+ruleLines+", onRule="+backOnRule);
            window.Undo();LongLineBench.Idle();
            check("rule removal undoes in one step",window.text==withRule,"restored="+(window.text==withRule));
            window.Undo();LongLineBench.Idle();
            check("rule insertion undoes in one step",window.text==original,"restored="+(window.text==original));
            foreach(string sample in new[]{"---","  * * *  ","   _ _ _ _","    _ _ _ _","- -","    ---","--*","--- text"}){
                var ruleDocument=new ICSharpCode.AvalonEdit.Document.TextDocument(sample);bool ruleExpected=sample=="---"||sample=="  * * *  "||sample=="   _ _ _ _";
                check("rule line grammar "+sample,MarkdownLivePreview.IsRuleLine(ruleDocument,ruleDocument.GetLineByNumber(1))==ruleExpected,"expected="+ruleExpected);
            }
            string markdownBefore=window.text;
            var bodyLine=window.source.Document.GetLineByNumber(3);
            window.source.CaretIndex=bodyLine.Offset+window.source.Document.GetText(bodyLine).IndexOf("문단",StringComparison.Ordinal);
            window.ToggleTextMode();LongLineBench.Idle();
            string plainNow=window.source.Document.Text;int plainCaret=window.source.CaretIndex;
            check("MD to TXT keeps the caret inside the line",plainCaret+2<=plainNow.Length&&plainNow.Substring(plainCaret,2)=="문단","at="+plainCaret+", text="+(plainCaret+6<=plainNow.Length?plainNow.Substring(plainCaret,6):"-"));
            check("MD to TXT uses the string converter",window.PlainText&&window.text==MarkdownPlainText.Convert(markdownBefore)&&window.livePreview==null,"plain="+window.PlainText+", len="+window.text.Length);
            string plainText=window.text;
            var plainLine=window.source.Document.GetLineByNumber(3);
            window.source.CaretIndex=plainLine.Offset+window.source.Document.GetText(plainLine).IndexOf("문단",StringComparison.Ordinal);
            window.ToggleTextMode();LongLineBench.Idle();
            var mdLine=window.source.Document.GetLineByNumber(3);
            string mdAfter=window.source.Document.GetText(mdLine);int mdColumn=window.source.CaretIndex-mdLine.Offset;
            check("TXT to MD keeps the caret inside the line",mdColumn+2<=mdAfter.Length&&mdAfter.Substring(mdColumn,2)=="문단","column="+mdColumn+", line="+mdAfter);
            check("TXT to MD stays on the live surface",!window.PlainText&&window.LivePreviewAttached&&window.text==LiteralMarkdown(plainText),"attached="+window.LivePreviewAttached);
            window.Undo();LongLineBench.Idle();window.Undo();LongLineBench.Idle();
            check("mode changes undo back to the original",!window.PlainText&&window.text==markdownBefore&&window.LivePreviewAttached,"plain="+window.PlainText+", same="+(window.text==markdownBefore));
            string beforeTyping=window.text;
            window.source.CaretIndex=window.source.Document.GetLineByNumber(3).EndOffset;
            foreach(string ch in new[]{"가","나","다"," ","라"}){window.source.TextArea.PerformTextInput(ch);LongLineBench.Idle();}
            bool typedRun=window.text.Contains("문단.가나다 라");
            window.Undo();LongLineBench.Idle();
            check("typing run undoes in one step",typedRun&&window.text==beforeTyping,"typed="+typedRun+", restored="+(window.text==beforeTyping));
            window.source.CaretIndex=window.source.Document.GetLineByNumber(3).EndOffset;
            Action<System.Windows.Input.Key> hit=delegate(System.Windows.Input.Key key){
                var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,key){RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent};
                window.source.TextArea.RaiseEvent(args);LongLineBench.Idle();
            };
            hit(System.Windows.Input.Key.Back);hit(System.Windows.Input.Key.Back);hit(System.Windows.Input.Key.Back);
            bool deleted=window.text.Length==beforeTyping.Length-3;
            window.Undo();LongLineBench.Idle();
            check("Backspace run undoes in one step",deleted&&window.text==beforeTyping,"deleted="+deleted+", restored="+(window.text==beforeTyping));
            string beforeKeys=window.text;
            var listLine=window.source.Document.GetLineByNumber(5);
            window.source.CaretIndex=listLine.EndOffset;
            Action<System.Windows.Input.Key> press=delegate(System.Windows.Input.Key key){
                var args=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,System.Windows.PresentationSource.FromVisual(window.source),0,key){RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
                window.source.TextArea.RaiseEvent(args);LongLineBench.Idle();
            };
            press(System.Windows.Input.Key.Enter);
            string next=window.source.Document.GetText(window.source.Document.GetLineByNumber(6));
            check("Enter continues the list",next=="- "&&window.source.TextArea.Caret.Line==6,"line6='"+next+"'");
            press(System.Windows.Input.Key.Tab);
            next=window.source.Document.GetText(window.source.Document.GetLineByNumber(6));
            check("Tab indents the list item",next=="  - ","line6='"+next+"'");
            press(System.Windows.Input.Key.Back);
            next=window.source.Document.GetText(window.source.Document.GetLineByNumber(6));
            check("Backspace removes the marker first",next=="  ","line6='"+next+"'");
            press(System.Windows.Input.Key.Back);
            next=window.source.Document.GetText(window.source.Document.GetLineByNumber(6));
            check("second Backspace removes the indentation",next=="","line6='"+next+"'");
            for(int i=0;i<4;i++){window.Undo();LongLineBench.Idle();}
            check("structural keys undo step by step",window.text==beforeKeys,"same="+(window.text==beforeKeys));
            window.source.CaretIndex=window.source.Document.GetLineByNumber(5).EndOffset;
            window.source.TextArea.PerformTextInput("\n");LongLineBench.Idle();
            next=window.source.Document.GetText(window.source.Document.GetLineByNumber(6));
            check("newline text input continues the list",next=="- ","line6='"+next+"'");
            window.Undo();LongLineBench.Idle();
            check("newline text input undoes in one step",window.text==beforeKeys,"same="+(window.text==beforeKeys));
            var line3=window.source.Document.GetLineByNumber(3);
            window.source.Select(line3.Offset,line3.Length);
            var copied=new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,window.source.SelectedText);
            window.SourceCopying(window.source.TextArea,new System.Windows.DataObjectCopyingEventArgs(copied,false));
            string rtf=copied.GetData(System.Windows.DataFormats.Rtf) as string;
            check("copy keeps Markdown text and adds rendered RTF",(copied.GetData(System.Windows.DataFormats.UnicodeText) as string).Contains("**굵게**")&&rtf!=null&&rtf.StartsWith("{\\rtf",StringComparison.Ordinal)&&!rtf.Contains("**"),"rtf="+(rtf==null?"null":rtf.Length.ToString()));
            window.source.Select(line3.EndOffset,0);
            string beforePaste=window.text;
            window.source.CaretIndex=window.source.Document.GetLineByNumber(3).EndOffset;
            window.PasteData(new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText,"*그대로*"),false);LongLineBench.Idle();
            check("plain paste is inserted verbatim",window.text.Contains("문단.*그대로*"),"line="+window.source.Document.GetText(window.source.Document.GetLineByNumber(3)));
            var rich=new System.Windows.DataObject();
            string fragment="<html><body><!--StartFragment--><b>굵은</b> 글<!--EndFragment--></body></html>";
            string header="Version:0.9\r\nStartHTML:0000000000\r\nEndHTML:0000000000\r\nStartFragment:0000000000\r\nEndFragment:0000000000\r\n";
            int startHtml=header.Length,startFragment=startHtml+fragment.IndexOf("<!--StartFragment-->",StringComparison.Ordinal)+20,endFragment=startHtml+fragment.IndexOf("<!--EndFragment-->",StringComparison.Ordinal);
            string cfHtml=header.Replace("StartHTML:0000000000","StartHTML:"+startHtml.ToString("D10")).Replace("EndHTML:0000000000","EndHTML:"+(startHtml+fragment.Length).ToString("D10")).Replace("StartFragment:0000000000","StartFragment:"+startFragment.ToString("D10")).Replace("EndFragment:0000000000","EndFragment:"+endFragment.ToString("D10"))+fragment;
            rich.SetData(System.Windows.DataFormats.Html,cfHtml);rich.SetData(System.Windows.DataFormats.UnicodeText,"굵은 글");
            window.PasteData(rich,false);LongLineBench.Idle();
            check("HTML paste becomes Markdown",window.text.Contains("**굵은**"),"line="+window.source.Document.GetText(window.source.Document.GetLineByNumber(3)));
            window.Undo();LongLineBench.Idle();window.Undo();LongLineBench.Idle();
            check("pastes undo",window.text==beforePaste,"same="+(window.text==beforePaste));
            session=window.livePreview;
            window.SetDark(true);LongLineBench.Idle();Program.Snapshot(window,Path.Combine(outDir,"live-host-dark.png"));
            check("theme change updates without reattach",object.ReferenceEquals(session,window.livePreview)&&window.livePreview.Options.Dark,"same="+object.ReferenceEquals(session,window.livePreview));
            window.loading=true;window.preview.IsChecked=true;window.loading=false;window.SwitchSurface();LongLineBench.Idle();
            check("raw edit toggle detaches",window.livePreview==null&&!double.IsNaN(window.source.TextArea.TextView.LineHeight)&&window.CodeMode,"lineHeight="+window.source.TextArea.TextView.LineHeight);
            window.loading=true;window.preview.IsChecked=false;window.loading=false;window.SwitchSurface();LongLineBench.Idle();
            check("raw edit toggle reattaches",window.LivePreviewAttached,"attached="+window.LivePreviewAttached);
            window.source.TextArea.PerformTextInput("끝");LongLineBench.Idle();
            Program.Snapshot(window,Path.Combine(outDir,"live-host.png"));
            for(int i=0;i<10;i++){System.Threading.Thread.Sleep(50);LongLineBench.Idle();}
            Program.Snapshot(window,Path.Combine(outDir,"live-host-settled.png"));
            window.source.Document.Insert(window.source.Document.TextLength,"\n본문 각주[^n]와 [문서][Docs].\n\n[^n]: 각주 정의\n[docs]: https://example.invalid/d\n");LongLineBench.Idle();
            var noteLine=window.source.Document.GetLineByNumber(window.source.Document.LineCount-4);
            string noteUrl=window.livePreview==null?null:window.livePreview.LinkAt(noteLine.Offset+window.source.Document.GetText(noteLine).IndexOf("[^n]",StringComparison.Ordinal)+1);
            string refUrl=window.livePreview==null?null:window.livePreview.LinkAt(noteLine.Offset+window.source.Document.GetText(noteLine).IndexOf("[문서]",StringComparison.Ordinal)+1);
            if(noteUrl!=null)window.OpenLiveLink(noteUrl);LongLineBench.Idle();
            int definition=-1;window.livePreview.ResolveDefinition("docs",false,delegate(int offset){definition=offset;});
            check("footnote and reference links resolve",noteUrl=="#^n"&&refUrl=="ref:Docs"&&window.source.Document.GetText(window.source.Document.GetLineByOffset(window.source.CaretIndex)).StartsWith("[^n]:",StringComparison.Ordinal)&&definition>=0,"note="+noteUrl+", ref="+refUrl+", definition="+(definition>=0));
            VerifyLiveToolbarRegression(window,check,file);
            VerifyTableToolbarExitRegression(window,check);
            VerifyStackedCloserTyping(window,check);
            VerifyPasteInsideSameStyle(window,check);
            VerifyCellSpanPaste(window,check);
            VerifyUnderscoreSpaceDelete(window,check);
            VerifyEnterUndoEnter(window,check);
            VerifyWordDeleteEmptiesPair(window,check);
            VerifySelectionMarkerEdits(window,check);
            VerifyTableEdgeEdits(window,check);
            VerifyDetailsSeeTopRegression(window,check);
            var lines=new System.Text.StringBuilder();for(int i=0;i<120;i++)lines.Append("\n스크롤 확인 줄 ").Append(i);
            window.source.Document.Insert(window.source.Document.TextLength,lines.ToString());window.source.ScrollToVerticalOffset(300);LongLineBench.Idle();
            Program.Snapshot(window,Path.Combine(outDir,"live-host-scroll-dark.png"));
            window.SetDark(false);LongLineBench.Idle();
            Program.Snapshot(window,Path.Combine(outDir,"live-host-scroll-light.png"));
        }catch(Exception ex){all=false;report.Append("EXCEPTION ").Append(ex).Append('\n');}
        finally{if(window!=null){window.saved=window.text;window.Close();}try{File.Delete(file);}catch(IOException){}}
        report.Append(all?"\nResult: PASS\n":"\nResult: FAIL\n");
        File.WriteAllText(Path.Combine(outDir,"live-host-probe.txt"),report.ToString(),new System.Text.UTF8Encoding(false));
        if(all)File.WriteAllText(Path.Combine(outDir,"live-host-probe-PASS.txt"),"PASS\n");
        return all?0:1;
    }
    static void VerifyDetailsSeeTopRegression(MainWindow window,Action<string,bool,string> check){
        var text=new System.Text.StringBuilder();
        for(int i=1;i<=60;i++)text.Append("before ").Append(i).Append('\n');
        text.Append("<details>\n<summary>Folded</summary>\n");
        for(int i=1;i<=35;i++)text.Append("hidden body ").Append(i).Append('\n');
        text.Append("</details>\n");
        for(int i=1;i<=60;i++)text.Append("after ").Append(i).Append('\n');
        window.SetText(text.ToString());
        window.source.Select(window.source.Document.TextLength,0);
        window.source.ScrollToEnd();
        LongLineBench.Idle();
        var doc=window.source.Document;
        var summaryLine=doc.GetLineByNumber(62);
        var bodyLine=doc.GetLineByNumber(80);
        var afterCloser=doc.GetLineByNumber(99);
        double bodyTop=window.source.TextArea.TextView.GetVisualTopByDocumentLine(bodyLine.LineNumber);
        window.source.ScrollToVerticalOffset(Math.Max(0,bodyTop-20));
        LongLineBench.Idle();
        LongLineBench.Idle();
        bool collapsedFromBelow=window.livePreview!=null&&window.livePreview.IsDetailsCollapsedLine(bodyLine);
        window.source.ScrollToEnd();
        LongLineBench.Idle();
        doc.Insert(afterCloser.Offset,"\n");
        LongLineBench.Idle();
        bool stillCollapsedAfterEdit=window.livePreview!=null&&window.livePreview.IsDetailsCollapsedLine(doc.GetLineByNumber(80));
        check("R40-01 closed details collapses when scrolled into from below and stays collapsed after off-screen edit",
            collapsedFromBelow&&stillCollapsedAfterEdit,
            "fromBelow="+collapsedFromBelow+", afterEdit="+stillCollapsedAfterEdit+", summary="+summaryLine.LineNumber);
    }
#endif
}
internal static partial class MarkdownLivePreview {
    internal static int OutlineQuoteState(string text){
        if(text==null)return 0;
        if(BlankLine(text))return -1;
        QuotePrefix quote=QuoteMarkers(text);
        return quote.Depth==0?0:(quote.Depth<<1)|(QuoteBodyParagraph(text,quote.BodyStart)?1:0);
    }
}
internal static class WaitCursorScope {
    static int count;
    static System.Windows.Input.Cursor saved;
    internal sealed class Token : IDisposable {
        bool released;
        public void Dispose() {
            if (released) return;
            released = true;
            if (--count == 0) { System.Windows.Input.Mouse.OverrideCursor = saved; saved = null; }
        }
    }
    internal static Token Enter() {
        if (count++ == 0) { saved = System.Windows.Input.Mouse.OverrideCursor; System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait; }
        return new Token();
    }
}
internal static class AnchorRule {
    static readonly System.Text.RegularExpressions.Regex Invalid=new System.Text.RegularExpressions.Regex(@"[^\p{L}\p{N}_ -]",System.Text.RegularExpressions.RegexOptions.Compiled);
    internal static string Target(string url){return Uri.UnescapeDataString(url.Substring(1)).ToLowerInvariant();}
    internal static string Slug(string title){return title==null?"":Invalid.Replace(title.Trim().ToLowerInvariant(),"").Replace(' ','-');}
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Collections.Generic.HashSet<string>,System.Collections.Generic.Dictionary<string,int>> nextSuffix=new System.Runtime.CompilerServices.ConditionalWeakTable<System.Collections.Generic.HashSet<string>,System.Collections.Generic.Dictionary<string,int>>();
    internal static string NextId(System.Collections.Generic.HashSet<string> used,string title){
        string slug=Slug(title);
        if(slug.Length==0)return null;
        var next=nextSuffix.GetValue(used,delegate(System.Collections.Generic.HashSet<string> key){return new System.Collections.Generic.Dictionary<string,int>(StringComparer.Ordinal);});
        if(used.Count==0)next.Clear();
        if(used.Add(slug))return slug;
        int n;
        if(!next.TryGetValue(slug,out n))n=1;
        string id=slug+"-"+n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        while(!used.Add(id)){n++;id=slug+"-"+n.ToString(System.Globalization.CultureInfo.InvariantCulture);}
        next[slug]=n+1;
        return id;
    }
}
}
