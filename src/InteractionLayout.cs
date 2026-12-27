using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace MDNote {public partial class MainWindow {
    void SetupInteractionLayout(){SetupGutterInput();Resources[SystemParameters.VerticalScrollBarWidthKey]=17.0;Resources[SystemParameters.HorizontalScrollBarHeightKey]=14.0;Closed+=delegate{fileOpenClosed=true;CancelFileOpen();FailQueuedFileOpens();searchWindowClosed=true;CancelParallelSearch();CancelEditorRefresh();CancelLiveLinkSearch();EndLiveLinkWait();ClearTypingStyle();if(caretRowCheck!=null){caretRowCheck.Abort();caretRowCheck=null;}if(caretClearanceCheck!=null){caretClearanceCheck.Abort();caretClearanceCheck=null;}if(livePreview!=null)DetachLivePreview(false);UpdateLongLines(false);if(documents.Count>0)foreach(var state in documents)ReleaseTabSurfaces(state);else ReleaseTabSurfaces(null);ClearBodyMenuReferences(null);ClearTabMenuReferences(null);textGutter.Editor=null;tocData=null;outlineStateDocument=null;insetSurface=null;insetDocument=null;focusEditor=null;documentText="";saved="";savedBaseline=null;bufferTextElided=false;LargeHeapTrim.WindowClosed();};}
    void FastScroll(object sender,MouseWheelEventArgs args){
        if((Keyboard.Modifiers&ModifierKeys.Control)!=0||args.Delta==0)return;
        if(source==null||source.Visibility!=Visibility.Visible)return;
        double pixels=fontSize*linePercent/100*4*args.Delta/120.0;
        source.ScrollToVerticalOffset(Math.Max(0,source.VerticalOffset-pixels));
        FocusSurface.NoteMouseScroll(source);
        args.Handled=true;
    }
#if PROBES
    internal static Point? GutterPointProbe;
#endif
    void SetupGutterInput(){
        textGutter.HoverChanged=ApplyGutterCursor;
        area.PreviewMouseLeftButtonDown+=GutterPress;area.PreviewMouseMove+=GutterMove;
        area.MouseLeave+=delegate{SetGutterHover(null);};area.MouseWheel+=GutterWheel;
    }
    Point GutterPoint(MouseEventArgs e){
#if PROBES
        if(GutterPointProbe.HasValue)return GutterPointProbe.Value;
#endif
        return e.GetPosition(textGutter);
    }
    void GutterPress(object sender,MouseButtonEventArgs e){
        Point point=GutterPoint(e);
        if(!textGutter.Covers(point)||!CanUseLineMarks)return;
        source.TextArea.TextView.EnsureVisualLines();
        var row=textGutter.RowAt(point);
        if(row==null)return;
        e.Handled=true;ToggleLineMark(row.FirstDocumentLine);
    }
    void GutterMove(object sender,MouseEventArgs e){
        Point point=GutterPoint(e);
        SetGutterHover(textGutter.Covers(point)&&Mouse.Captured==null&&CanUseLineMarks?(Point?)point:null);
    }
    void SetGutterHover(Point? point){ApplyGutterCursor(textGutter.SetPointer(point));}
    void ApplyGutterCursor(bool row){
        if(row==area.ForceCursor)return;
        area.ForceCursor=row;
        if(row)area.Cursor=Cursors.Hand;else area.ClearValue(CursorProperty);
    }
    void GutterWheel(object sender,MouseWheelEventArgs e){if(!e.Handled&&textGutter.Covers(GutterPoint(e))){FastScroll(sender,e);if(e.Handled)FocusSurface.NoteMouseScroll(source);}}
    MenuItem wrapToggle;
    bool wrapQueued,wrapWanted;
    void SetWrapNow(bool value){
        if(wrapQueued||StoreGuardLive()){wrapWanted=value;if(wrapQueued)return;wrapQueued=true;DeferViewAction(delegate(bool ready){wrapQueued=false;if(ready)ApplyWrapNow(wrapWanted);});return;}
        ApplyWrapNow(value);
    }
    void ApplyWrapNow(bool value){wordWrap=value;bool keepCaret=CaretLineOnScreen();var anchor=keepCaret?null:CaptureReadingAnchor();ApplyWrap();UpdateLivePreview();if(wrapToggle!=null)wrapToggle.IsChecked=value;SavePreferences();if(keepCaret)PositionCaretInView();else RestoreReadingAnchor(anchor);QueueSettingsHorizontalClamp();}
}
internal static class WordBoundary {
    internal static bool IsWordChar(char value){return char.IsLetter(value)||char.IsDigit(value)||value=='_';}
}
}
