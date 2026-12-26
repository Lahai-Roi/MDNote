using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {public partial class MainWindow {
    bool viewTransition;int viewTransitionVersion;Canvas transitionMask;double transitionMaskTop;
    void ClearTransitionMask(){if(transitionMask!=null){transitionMask.Children.Clear();transitionMask.Visibility=Visibility.Collapsed;}}
    void BeginViewTransition(){ViewHold.End(source);if((!viewTransition||transitionMask==null||!area.Children.Contains(transitionMask)||transitionMask.Visibility!=Visibility.Visible||Math.Abs(transitionMaskTop-source.VerticalOffset)>1)&&surfacesReady&&area.ActualWidth>0&&area.ActualHeight>0){ClearTransitionMask();double captureTop=source.VerticalOffset;viewTransition=true;DpiScale dpi=VisualTreeHelper.GetDpi(area);int width=Math.Max(1,(int)Math.Ceiling(area.ActualWidth*dpi.DpiScaleX)),height=Math.Max(1,(int)Math.Ceiling(area.ActualHeight*dpi.DpiScaleY));var bitmap=new RenderTargetBitmap(width,height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);var backdrop=new DrawingVisual();using(var drawing=backdrop.RenderOpen())drawing.DrawRectangle(Background,null,new Rect(0,0,width/dpi.DpiScaleX,height/dpi.DpiScaleY));bitmap.Render(backdrop);bitmap.Render(area);bitmap.Freeze();transitionMaskTop=captureTop;if(transitionMask==null){transitionMask=new Canvas {IsHitTestVisible=false,ClipToBounds=true};Panel.SetZIndex(transitionMask,100);}if(!area.Children.Contains(transitionMask))area.Children.Add(transitionMask);transitionMask.Children.Clear();transitionMask.Children.Add(new Image {Source=bitmap,Width=area.ActualWidth,Height=area.ActualHeight,Stretch=Stretch.Fill});transitionMask.Visibility=Visibility.Visible;}viewTransition=true;viewTransitionVersion++;}
    void EndViewTransition(bool firstLayoutOnly=false){EndViewTransitionIfCurrent(viewTransitionVersion,firstLayoutOnly);}
    void EndViewTransitionIfCurrent(int version,bool firstLayoutOnly=false){
        if(version!=viewTransitionVersion)return;
        Dispatcher.BeginInvoke(firstLayoutOnly?DispatcherPriority.Loaded:DispatcherPriority.ContextIdle,new Action(delegate{if(version==viewTransitionVersion){viewTransition=false;ClearTransitionMask();}}));
    }
    static double SourceChromeTop(SourceEditor editor){var view=editor.TextArea.TextView;return editor.IsAncestorOf(view)?view.TranslatePoint(new Point(0,0),editor).Y-view.Margin.Top:editor.Padding.Top;}
    bool RowShown(Rect row){
        if(row.IsEmpty)return false;
        double top=source.TextArea.TextView.TranslatePoint(new Point(0,0),source).Y;
        return row.Bottom>top+.5&&row.Top<top+source.ViewportHeight-.5;
    }
    bool ReadingSurfaceReady(){
        if(source==null||source.Document==null||!IsLoaded)return false;
        UpdateLayout();
        if(source.ViewportHeight<=0)return false;
        var view=source.TextArea.TextView;
        try{view.EnsureVisualLines();}catch(InvalidOperationException){return false;}catch(VisualLinesInvalidException){return false;}
        return view.VisualLinesValid&&source.ViewportHeight>0;
    }
    double ReadingAnchorTarget(ReadingAnchor anchor,bool fitRow){
        var view=source.TextArea.TextView;var document=source.Document;
        var position=new ICSharpCode.AvalonEdit.TextViewPosition(document.GetLocation(Math.Max(0,Math.Min(anchor.Offset,document.TextLength))));
        double chromeTop=SourceChromeTop(source),wanted=anchor.Top,rowTop=view.GetVisualPosition(position,VisualYPosition.LineTop).Y;
        if(fitRow){
            double rowHeight=view.GetVisualPosition(position,VisualYPosition.LineBottom).Y-rowTop;
            if(wanted<0&&anchor.Height>0)wanted*=rowHeight/anchor.Height;
            else if(anchor.Caret){
                double endSpace=rowTop+rowHeight>view.DocumentHeight-24?24:0;
                double clip=wanted+rowHeight+endSpace-chromeTop-source.TextArea.ActualHeight;
                if(clip>0)wanted-=Math.Min(clip,Math.Max(0,wanted-chromeTop));
            }
        }
        double top=rowTop+chromeTop,target=top-wanted;
        if(target<24){double inset=(top+24-wanted)/2;target=inset<0?0:inset;}
        return target;
    }
    void ScrollToReadingAnchor(double target){var focus=FocusSurface.Of(source);if(focus!=null)focus.Reserve(target);source.ScrollToVerticalOffset(target);}
    internal static bool ViewHeld(SourceEditor editor){return ViewHold.Of(editor)!=null;}
    internal static bool NotifyExternalScroll(SourceEditor editor){return ViewHold.NotifyExternalScroll(editor);}
    internal static void ScrollVerticalPreservingHold(SourceEditor editor,double target){ViewHold.ScrollVertical(editor,target);}
    void HoldRestoredCaretRow(){
        if(source==null||source.Document==null)return;
        if(!ReadingSurfaceReady()){
            if(!IsLoaded||!source.IsLoaded){
                var tab=activeDocument;var editor=source;int caret=source.CaretIndex;RoutedEventHandler loaded=null;
                loaded=delegate{Loaded-=loaded;editor.Loaded-=loaded;if(!fileOpenClosed&&Object.ReferenceEquals(tab,activeDocument)&&Object.ReferenceEquals(source,editor)&&source.CaretIndex==caret)HoldRestoredCaretRow();};
                if(!IsLoaded)Loaded+=loaded;else editor.Loaded+=loaded;
            }
            MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);return;
        }
        if(activeDocument!=null)activeDocument.NeedsCaretReveal=false;
        for(int round=0;round<3;round++){MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);UpdateLayout();if(CaretRowOnScreenNow())break;}
        var anchor=CaptureReadingAnchor();if(anchor.Caret)ViewHold.Start(this,anchor);
    }
    sealed class ViewHold {
        enum Step {Still,Moved,Over}
        const int MaxRounds=3;
        static readonly DependencyProperty HoldProperty=DependencyProperty.RegisterAttached("MDNoteViewHold",typeof(ViewHold),typeof(ViewHold),new PropertyMetadata(null));
        readonly MainWindow owner;readonly SourceEditor editor;readonly TextView view;readonly TextDocument document;readonly DocumentTab tab;readonly int version;
        readonly RoutedEventHandler acted;readonly ScrollChangedEventHandler scrolled;
        ReadingAnchor anchor;DispatcherOperation work;int caret,rounds;bool rebase,settled,ended,scrollingSelf;double lastTargetY,lastTargetX;
        ViewHold(MainWindow owner,ReadingAnchor anchor){
            this.owner=owner;this.anchor=anchor;editor=owner.source;view=editor.TextArea.TextView;document=editor.Document;
            tab=owner.activeDocument;version=owner.viewTransitionVersion;caret=editor.CaretOffset;settled=!owner.viewTransition;acted=delegate{End();};
            lastTargetY=editor.VerticalOffset;lastTargetX=editor.HorizontalOffset;
            scrolled=delegate(object sender,ScrollChangedEventArgs e){
                if(scrollingSelf||e.ExtentHeightChange!=0||e.ViewportHeightChange!=0||e.ExtentWidthChange!=0||e.ViewportWidthChange!=0)return;
                double maxY=Math.Max(0,e.ExtentHeight-e.ViewportHeight);
                bool atBottom=lastTargetY>=maxY-1.5&&e.VerticalOffset>=maxY-1.5;
                bool movedY=!atBottom&&Math.Abs(e.VerticalChange)>0.5&&Math.Abs(e.VerticalOffset-lastTargetY)>1.5;
                bool movedX=Math.Abs(e.HorizontalChange)>0.5&&Math.Abs(e.HorizontalOffset-lastTargetX)>1.5;
                if(movedY||movedX)End();
            };
        }
        static ViewHold Attached(SourceEditor editor){return editor==null?null:editor.GetValue(HoldProperty) as ViewHold;}
        internal static ViewHold Of(SourceEditor editor){var hold=Attached(editor);return hold!=null&&hold.Current?hold:null;}
        internal static void Start(MainWindow owner,ReadingAnchor anchor){
            End(owner.source);
            var hold=new ViewHold(owner,anchor);hold.Hook();
            if(hold.Correct()==Step.Over)hold.End();else hold.Queue();
        }
        internal static void End(SourceEditor editor){var hold=Attached(editor);if(hold!=null)hold.End();}
        internal static bool NotifyExternalScroll(SourceEditor editor){var hold=Attached(editor);if(hold==null)return true;if(hold.scrollingSelf)return false;hold.End();return true;}
        internal static void ScrollVertical(SourceEditor editor,double target){
            if(editor==null)return;
            var hold=Attached(editor);
            if(hold==null){editor.ScrollToVerticalOffsetInternal(target);return;}
            bool prev=hold.scrollingSelf;hold.scrollingSelf=true;
            try{
                double maxY=Math.Max(0,editor.ExtentHeight-editor.ViewportHeight);
                hold.lastTargetY=Math.Max(0,Math.Min(target,Math.Max(maxY,editor.VerticalOffset)));
                editor.ScrollToVerticalOffsetInternal(target);
            }finally{hold.scrollingSelf=prev;}
        }
        internal static void ScrollHorizontal(SourceEditor editor,double left){
            if(editor==null)return;
            var hold=Attached(editor);
            if(hold==null){editor.ScrollToHorizontalOffsetInternal(left);return;}
            bool prev=hold.scrollingSelf;hold.scrollingSelf=true;
            try{hold.lastTargetX=left;editor.ScrollToHorizontalOffsetInternal(left);}
            finally{hold.scrollingSelf=prev;}
        }
        internal static void Rebase(SourceEditor editor){var hold=Of(editor);if(hold==null)return;hold.rebase=true;hold.Queue();}
        bool Current {get{return !ended&&!owner.fileOpenClosed&&version==owner.viewTransitionVersion&&Object.ReferenceEquals(owner.source,editor)&&Object.ReferenceEquals(owner.activeDocument,tab)&&Object.ReferenceEquals(editor.Document,document);}}
        void Hook(){
            editor.SetValue(HoldProperty,this);
            view.VisualLinesChanged+=LinesChanged;editor.TextArea.Caret.PositionChanged+=CaretMoved;
            document.Changing+=TextChanging;editor.DocumentChanged+=DocumentSwapped;editor.CompositionStateUpdated+=CompositionUpdated;
            owner.AddHandler(Keyboard.PreviewKeyDownEvent,acted,true);owner.AddHandler(Mouse.PreviewMouseDownEvent,acted,true);owner.AddHandler(Mouse.PreviewMouseWheelEvent,acted,true);
            editor.AddHandler(ScrollBar.ScrollEvent,acted,true);
            editor.AddHandler(ScrollViewer.ScrollChangedEvent,scrolled,true);
            editor.TextArea.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,acted,true);editor.TextArea.AddHandler(TextCompositionManager.PreviewTextInputEvent,acted,true);
        }
        void End(){
            if(ended)return;ended=true;
            if(work!=null){work.Abort();work=null;}
            view.VisualLinesChanged-=LinesChanged;editor.TextArea.Caret.PositionChanged-=CaretMoved;
            document.Changing-=TextChanging;editor.DocumentChanged-=DocumentSwapped;editor.CompositionStateUpdated-=CompositionUpdated;
            owner.RemoveHandler(Keyboard.PreviewKeyDownEvent,acted);owner.RemoveHandler(Mouse.PreviewMouseDownEvent,acted);owner.RemoveHandler(Mouse.PreviewMouseWheelEvent,acted);
            editor.RemoveHandler(ScrollBar.ScrollEvent,acted);
            editor.RemoveHandler(ScrollViewer.ScrollChangedEvent,scrolled);
            editor.TextArea.RemoveHandler(TextCompositionManager.PreviewTextInputStartEvent,acted);editor.TextArea.RemoveHandler(TextCompositionManager.PreviewTextInputEvent,acted);
            editor.ClearValue(HoldProperty);
            Settle();
        }
        void Settle(){if(settled)return;settled=true;owner.EndViewTransitionIfCurrent(version,true);}
        void TextChanging(object sender,DocumentChangeEventArgs e){End();}
        void DocumentSwapped(object sender,EventArgs e){End();}
        void CompositionUpdated(bool composing){if(composing)End();}
        void LinesChanged(object sender,EventArgs e){Queue();}
        void Queue(){if(!ended&&work==null)work=editor.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Round));}
        void Round(){
            work=null;
            Step step=Current&&(editor.PendingCommitOnly||!editor.OwnsActiveComposition)?Correct():Step.Over;
            if(step==Step.Over)End();
            else if(step==Step.Moved)Queue();
            else{rounds=0;Settle();}
        }
        Step Correct(){
            owner.UpdateLayout();
            if(!Current)return Step.Over;
            if(!editor.IsLoaded||editor.ViewportHeight<=0)return Step.Still;
            try{
                view.EnsureVisualLines();
                if(editor.CaretOffset!=caret&&!FollowCaret()||!Current)return Step.Over;
                if(rebase){rebase=false;Recapture();return Step.Still;}
                if(owner.wordWrap)LongLineWindow.PrepareAnchor(editor,anchor.Offset,anchor.Top-SourceChromeTop(editor));
                else if(anchor.HasSideAnchor)LongLineWindow.PrepareHorizontalAnchor(editor,anchor.SideOffset);
                MeasureRowsAbove();
                double target=Reachable(owner.ReadingAnchorTarget(anchor,true));
                double left=editor.HorizontalOffset;
                if(!owner.wordWrap){
                    double maxLeft=Math.Max(0,editor.ExtentWidth-editor.ViewportWidth);
                    if(anchor.HasSideAnchor){
                        double liveLeft=owner.HorizontalAnchorOffset(anchor);
                        left=double.IsNaN(liveLeft)?editor.HorizontalOffset:Math.Min(liveLeft,maxLeft);
                    }else left=Math.Min(anchor.Left,maxLeft);
                }
                bool down=Math.Abs(target-editor.VerticalOffset)>.5,side=Math.Abs(left-editor.HorizontalOffset)>.5;
                if(!down&&!side)return Step.Still;
                if(++rounds>MaxRounds)return Step.Over;
                scrollingSelf=true;
                try{
                    if(down){lastTargetY=target;owner.ScrollToReadingAnchor(target);}
                    if(side){lastTargetX=left;editor.ScrollToHorizontalOffset(left);}
                }finally{scrollingSelf=false;}
                return Step.Moved;
            }catch(InvalidOperationException){return Step.Still;}
            catch(VisualLinesInvalidException){return Step.Still;}
        }
        void CaretMoved(object sender,EventArgs e){
            if(editor.CaretOffset==caret)return;
            if(!Current){End();return;}
            if(owner.LivePreviewCaretGuardActive()){
                int now=editor.CaretOffset;
                caret=now;
                if(anchor.Caret){anchor.Offset=now;rebase=true;Queue();}
                return;
            }
            if(!view.VisualLinesValid||document.IsInUpdate){Queue();return;}
            try{if(!FollowCaret())End();}
            catch(InvalidOperationException){Queue();}
            catch(VisualLinesInvalidException){Queue();}
        }
        bool FollowCaret(){
            int now=editor.CaretOffset;
            if(Math.Abs(RowTop(now)-RowTop(caret))>.5)return false;
            if(anchor.Caret)anchor.Offset=now;
            caret=now;return true;
        }
        double RowTop(int offset){return view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(document.GetLocation(Math.Max(0,Math.Min(offset,document.TextLength)))),VisualYPosition.LineTop).Y;}
        void Recapture(){
            Rect row=editor.GetRectFromCharacterIndex(anchor.Offset);
            if(owner.RowShown(row)){anchor.Top=row.Top;anchor.Height=row.Height;anchor.Left=editor.HorizontalOffset;owner.CaptureSideAnchor(anchor);}
            else anchor=owner.CaptureReadingAnchor();
        }
        void MeasureRowsAbove(){
            int offset=Math.Max(0,Math.Min(anchor.Offset,document.TextLength));
            VisualLine row=view.GetOrConstructVisualLine(document.GetLineByOffset(offset));
            double left=anchor.Top-SourceChromeTop(editor)-(RowTop(offset)-row.VisualTop);
            while(left>.5){
                DocumentLine previous=row.FirstDocumentLine.PreviousLine;if(previous==null)return;
                row=view.GetOrConstructVisualLine(previous);left-=row.Height;
            }
        }
        double Reachable(double target){
            var focus=FocusSurface.Of(editor);
            double space=focus==null?24:focus.EndSpace,area=editor.TextArea.ActualHeight,height=view.DocumentHeight;
            if(space<=24&&height<=area-24)return 0;
            double end=height-area+space;if(end<24)end=(end+24)/2;
            return Math.Min(target,Math.Max(0,end));
        }
    }
    sealed class ViewBookmark {internal double Top,Left;internal int SourceOffset;}
    ViewBookmark CaptureView(){var mark=new ViewBookmark {Top=source.VerticalOffset,Left=source.HorizontalOffset};if(source.LineCount>0){int line=source.GetFirstVisibleLineIndex();if(line>=0)mark.SourceOffset=source.GetCharacterIndexFromLineIndex(line);}return mark;}
    void RestoreView(ViewBookmark mark){UpdateLayout();DocumentTab document=activeDocument;int version=viewTransitionVersion;Action restore=delegate{if(fileOpenClosed||version!=viewTransitionVersion||!Object.ReferenceEquals(activeDocument,document))return;source.ScrollToVerticalOffset(mark.Top);source.ScrollToHorizontalOffset(mark.Left);};restore();Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{if(version==viewTransitionVersion){restore();EndViewTransition();}}));}
    sealed class PendingViewSettings {
        internal SourceEditor Editor;internal ICSharpCode.AvalonEdit.Document.TextDocument Document;
        internal string Family;internal double Size;internal bool Dark,Font,Render,Queued;
    }
    PendingViewSettings pendingViewSettings;
    void DeferViewAction(Action<bool> finished){
        Action<bool> finish=delegate(bool ready){
            finished(ready);
            if(ready){if(PreferencesDirty())SavePreferences();}
            else{if(wrapToggle!=null)wrapToggle.IsChecked=wordWrap;UpdateLineMenu();if(darkToggle!=null)darkToggle.IsChecked=dark;}
        };
        var editor=source;var document=editor==null?null:editor.Document;
        if(editor==null){finish(false);return;}
        bool done=false;EventHandler changed=null;RoutedEventHandler unloaded=null;
        Action<bool> complete=delegate(bool ready){
            if(done)return;done=true;editor.DocumentChanged-=changed;editor.Unloaded-=unloaded;
            finish(ready&&!fileOpenClosed&&Object.ReferenceEquals(source,editor)&&Object.ReferenceEquals(editor.Document,document)&&!StoreGuardLive());
        };
        changed=delegate{complete(false);};unloaded=delegate{complete(false);};
        editor.DocumentChanged+=changed;editor.Unloaded+=unloaded;
        if(editor.OwnsActiveComposition)RunAfterEditorComposition("view settings",delegate{complete(true);});
        else{
            SourceEditor.CompleteWindowComposition(editor.TextArea);
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{complete(true);}));
        }
    }
    void QueueViewSettings(Action<PendingViewSettings> change){
        var pending=pendingViewSettings;
        if(pending==null||pending.Editor!=source||pending.Document!=source.Document){
            pending=new PendingViewSettings {Editor=source,Document=source.Document,Family=family,Size=fontSize,Dark=dark};
            pendingViewSettings=pending;
        }
        change(pending);
        if(pending.Queued)return;
        pending.Queued=true;
        DeferViewAction(delegate(bool ready){
            pending.Queued=false;
            if(!Object.ReferenceEquals(pendingViewSettings,pending))return;
            pendingViewSettings=null;
            if(!ready)return;
            if(pending.Font||pending.Render){
                if(dark!=pending.Dark){dark=pending.Dark;Theme();LayoutMode();}
                SetBaseFontNow(pending.Family,pending.Size,pending.Render);
            }else SetDarkNow(pending.Dark);
        });
    }
    bool DeferViewSettings {get{return StoreGuardLive()||pendingViewSettings!=null&&pendingViewSettings.Editor==source&&pendingViewSettings.Document==source.Document;}}
    void RenderPreservingView(){if(DeferViewSettings){QueueViewSettings(delegate(PendingViewSettings pending){pending.Render=true;});return;}RenderPreservingViewNow();}
    // AvalonEdit's Text setter clears the selection and resets the caret.
    struct ViewSelection{internal int Start,Length,Caret;}
    ViewSelection CaptureViewSelection(){var selection=new ViewSelection {Caret=source.CaretIndex};if(source.SelectionLength>0){selection.Start=source.SelectionStart;selection.Length=source.SelectionLength;}return selection;}
    void RestoreViewSelection(ViewSelection selection){
        var document=source.Document;if(document==null)return;
        int caret=ClampCaretOffset(document,selection.Caret);
        int start=ClampCaretOffset(document,selection.Start),end=ClampCaretOffset(document,selection.Start+selection.Length);
        RunWithoutNavigationHistory(delegate{
            if(end>start){source.Select(start,end-start);source.CaretIndex=Math.Max(start,Math.Min(caret,end));}
            else source.CaretIndex=caret;
        });
    }
    void RenderPreservingViewNow(){FinishComposition();FlushDocumentChanges();var anchor=CaptureReadingAnchor();var selection=CaptureViewSelection();var doc=source.Document;var version=doc==null?null:doc.Version;BeginViewTransition();RenderSurface(false);if(!Object.ReferenceEquals(doc,source.Document)||(doc!=null&&!Object.ReferenceEquals(version,doc.Version)))RestoreViewSelection(selection);RestoreReadingAnchor(anchor);RefreshCaretStatus();}
    void SetBaseFont(string name,double size){if(DeferViewSettings){QueueViewSettings(delegate(PendingViewSettings pending){pending.Family=name;pending.Size=Math.Max(8,Math.Min(48,size));pending.Font=true;});return;}SetBaseFontNow(name,size,false);}
    void SetBaseFontNow(string name,double size,bool force){double clamped=Math.Max(8,Math.Min(48,size));if(!force&&String.Equals(name,family,StringComparison.Ordinal)&&Math.Abs(clamped-fontSize)<.001&&(source==null||Math.Abs(source.FontSize-clamped)<.001))return;FinishComposition();FlushDocumentChanges();var anchor=CaptureReadingAnchor();var selection=CaptureViewSelection();var doc=source.Document;var version=doc==null?null:doc.Version;BeginViewTransition();family=name;fontSize=clamped;RenderSurface(false);if(!Object.ReferenceEquals(doc,source.Document)||(doc!=null&&!Object.ReferenceEquals(version,doc.Version)))RestoreViewSelection(selection);RestoreReadingAnchor(anchor);QueueSettingsHorizontalClamp();RefreshSizeBox();RefreshCaretStatus();if(diffWindow!=null&&diffWindow.IsLoaded)diffWindow.RefreshChrome(false,true);}
    // BringIntoView can undo the horizontal clamp and move the vertical reading anchor.
    void ClampSettingsHorizontal(){
        if(wordWrap)return;
        var view=source.TextArea.TextView;view.EnsureVisualLines();Rect rect=source.GetRectFromCharacterIndex(source.CaretIndex);if(rect.IsEmpty)return;
        double left=view.TranslatePoint(new Point(0,0),source).X;
        double right=view.TranslatePoint(new Point(view.ActualWidth,0),source).X;
        if(rect.Left<left)ViewHold.ScrollHorizontal(source,Math.Max(0,source.HorizontalOffset+rect.Left-left));
        else if(rect.Right>right)ViewHold.ScrollHorizontal(source,Math.Max(0,source.HorizontalOffset+rect.Right-right));
    }
    void QueueSettingsHorizontalClamp(){
        if(wordWrap)return;var tab=activeDocument;var editor=source;int version=viewTransitionVersion;
        Action apply=delegate{if(fileOpenClosed||version!=viewTransitionVersion||!Object.ReferenceEquals(tab,activeDocument)||source!=editor)return;UpdateLayout();ClampSettingsHorizontal();};
        apply();Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,apply);
    }
    void PositionCaretInView(){ViewHold.End(source);UpdateLayout();MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);UpdateLayout();var rect=source.GetRectFromCharacterIndex(source.CaretIndex);if(!rect.IsEmpty)source.ScrollToVerticalOffset(Math.Max(0,source.VerticalOffset+rect.Top-source.ViewportHeight/3));}
}}
