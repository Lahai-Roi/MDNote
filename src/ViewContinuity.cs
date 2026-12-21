using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace MDNote {public partial class MainWindow {
    bool viewTransition;int viewTransitionVersion;Canvas transitionMask;double transitionMaskTop;
    void ClearTransitionMask(){if(transitionMask!=null){transitionMask.Children.Clear();transitionMask.Visibility=Visibility.Collapsed;}}
    void BeginViewTransition(){if((!viewTransition||transitionMask==null||!area.Children.Contains(transitionMask)||transitionMask.Visibility!=Visibility.Visible||Math.Abs(transitionMaskTop-source.VerticalOffset)>1)&&surfacesReady&&area.ActualWidth>0&&area.ActualHeight>0){ClearTransitionMask();double captureTop=source.VerticalOffset;viewTransition=true;DpiScale dpi=VisualTreeHelper.GetDpi(area);int width=Math.Max(1,(int)Math.Ceiling(area.ActualWidth*dpi.DpiScaleX)),height=Math.Max(1,(int)Math.Ceiling(area.ActualHeight*dpi.DpiScaleY));var bitmap=new RenderTargetBitmap(width,height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);var backdrop=new DrawingVisual();using(var drawing=backdrop.RenderOpen())drawing.DrawRectangle(Background,null,new Rect(0,0,width/dpi.DpiScaleX,height/dpi.DpiScaleY));bitmap.Render(backdrop);bitmap.Render(area);bitmap.Freeze();transitionMaskTop=captureTop;if(transitionMask==null){transitionMask=new Canvas {IsHitTestVisible=false,ClipToBounds=true};Panel.SetZIndex(transitionMask,100);}if(!area.Children.Contains(transitionMask))area.Children.Add(transitionMask);transitionMask.Children.Clear();transitionMask.Children.Add(new Image {Source=bitmap,Width=area.ActualWidth,Height=area.ActualHeight,Stretch=Stretch.Fill});transitionMask.Visibility=Visibility.Visible;}viewTransition=true;viewTransitionVersion++;}
    void EndViewTransition(bool firstLayoutOnly=false){EndViewTransitionIfCurrent(viewTransitionVersion,firstLayoutOnly);}
    void EndViewTransitionIfCurrent(int version,bool firstLayoutOnly=false){
        if(version!=viewTransitionVersion)return;
        Dispatcher.BeginInvoke(firstLayoutOnly?DispatcherPriority.Loaded:DispatcherPriority.ContextIdle,new Action(delegate{if(version==viewTransitionVersion){viewTransition=false;ClearTransitionMask();}}));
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
        if(rect.Left<left)source.ScrollToHorizontalOffset(Math.Max(0,source.HorizontalOffset+rect.Left-left));
        else if(rect.Right>right)source.ScrollToHorizontalOffset(Math.Max(0,source.HorizontalOffset+rect.Right-right));
    }
    void QueueSettingsHorizontalClamp(){
        if(wordWrap)return;var tab=activeDocument;var editor=source;int version=viewTransitionVersion;
        Action apply=delegate{if(fileOpenClosed||version!=viewTransitionVersion||!Object.ReferenceEquals(tab,activeDocument)||source!=editor)return;UpdateLayout();ClampSettingsHorizontal();};
        apply();Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,apply);
    }
    void PositionCaretInView(){UpdateLayout();MarkdownLivePreview.Session.SafeBringCaretToView(source.TextArea);UpdateLayout();var rect=source.GetRectFromCharacterIndex(source.CaretIndex);if(!rect.IsEmpty)source.ScrollToVerticalOffset(Math.Max(0,source.VerticalOffset+rect.Top-source.ViewportHeight/3));}
}}
