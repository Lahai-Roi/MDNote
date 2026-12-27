using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
namespace MDNote {
public partial class MainWindow {
    int focusMode;
    int focusLastLevel=1;
    bool typewriterMode;
    MenuItem focusToggle, typewriterToggle;
    readonly MenuItem[] focusChoices=new MenuItem[3];
    sealed class FocusChoice {internal readonly int Level;internal FocusChoice(int level){Level=level;}}
    static readonly string[] FocusChoiceNames={"끄기","문단","줄"};
    static readonly string[] FocusChoiceKeys={"집중 모드: 끄기","집중 모드: 문단","집중 모드: 줄"};
    void BuildFocusMenu(MenuItem view){
        focusToggle=new MenuItem {Header="집중 모드",IsChecked=focusMode!=0};
        foreach(int level in new[]{1,2,0}){
            int chosen=level;var item=new MenuItem {Header=FocusChoiceNames[level],IsCheckable=true,IsChecked=focusMode==level,Tag=new FocusChoice(level)};
            item.Click+=delegate{SetFocusLevel(chosen);};
            focusChoices[level]=item;focusToggle.Items.Add(item);
        }
        focusToggle.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(!Object.ReferenceEquals(ClickedMenuItem(e.OriginalSource as DependencyObject),focusToggle))return;
            e.Handled=true;ToggleFocusFromHeader();
            MenuItem top=TopMenuItem(focusToggle);if(top!=null)top.IsSubmenuOpen=false;
        };
        view.Items.Add(focusToggle);
        typewriterToggle=new MenuItem {Header="타자기 모드",IsCheckable=true,IsChecked=typewriterMode};typewriterToggle.Click+=delegate{SetTypewriterMode(typewriterToggle.IsChecked);};view.Items.Add(typewriterToggle);
    }
    string FocusChoiceText(int level){return language=="ko"?FocusChoiceNames[level]:T(FocusChoiceKeys[level]);}
    bool TranslateFocusChoice(DependencyObject element){
        var item=element as MenuItem;if(item==null)return false;
        if(TranslateHeadingStyleChoice(element))return true;
        var choice=item.Tag as FocusChoice;if(choice==null)return false;
        item.Header=FocusChoiceText(choice.Level);return true;
    }
    SourceEditor focusEditor;
    bool focusLayoutHooked,focusCloseHooked;
    void SetFocusLevel(int level){SetFocusModes(level,typewriterMode,true);}
    void SetTypewriterMode(bool value){SetFocusModes(focusMode,value,true);}
    void ToggleFocusFromHeader(){SetFocusLevel(focusMode!=0?0:focusLastLevel);}
    static MenuItem ClickedMenuItem(DependencyObject node){
        while(node!=null){
            var item=node as MenuItem;if(item!=null)return item;
            DependencyObject parent=null;
            try{
                var visual=node as Visual;parent=visual==null?null:VisualTreeHelper.GetParent(visual);
                if(parent==null&&(node is FrameworkElement||node is FrameworkContentElement))parent=LogicalTreeHelper.GetParent(node);
            }catch(InvalidOperationException){parent=null;}
            node=parent;
        }
        return null;
    }
    static MenuItem TopMenuItem(MenuItem item){
        MenuItem top=item;DependencyObject parent=item.Parent;
        while(parent!=null){
            var menu=parent as MenuItem;
            if(menu!=null){top=menu;parent=menu.Parent;continue;}
            var element=parent as FrameworkElement;parent=element==null?null:element.Parent;
        }
        return top;
    }
    void SetFocusModes(int focus,bool typewriter,bool save){
        if(focus<0||focus>2)focus=0;
        bool changed=focusMode!=focus||typewriterMode!=typewriter;
        focusMode=focus;typewriterMode=typewriter;if(focus!=0)focusLastLevel=focus;
        if(focusToggle!=null&&focusToggle.IsChecked!=(focus!=0))focusToggle.IsChecked=focus!=0;
        for(int i=0;i<focusChoices.Length;i++)if(focusChoices[i]!=null&&focusChoices[i].IsChecked!=(i==focus))focusChoices[i].IsChecked=i==focus;
        if(typewriterToggle!=null&&typewriterToggle.IsChecked!=typewriter)typewriterToggle.IsChecked=typewriter;
        SyncFocusModes();
        if(!save||!changed)return;
        SavePreferences();
        SyncOtherWindowPreferences(delegate(MainWindow window){
            window.SetFocusModes(focus,typewriter,false);
            if(window.savedPreferences!=null){
                window.savedPreferences.FocusMode=window.focusMode;
                window.savedPreferences.FocusLastLevel=window.focusLastLevel;
                window.savedPreferences.TypewriterMode=window.typewriterMode;
                window.lastPreferences=null;
            }
        });
    }
    void SyncFocusModes(){
        if(!focusLayoutHooked&&!focusCloseHooked&&(focusMode!=0||typewriterMode)){focusLayoutHooked=true;focusCloseHooked=true;LayoutUpdated+=FocusLayoutUpdated;Closed+=FocusWindowClosed;}
        var editor=source;focusEditor=editor;if(editor==null)return;
        FocusSurface surface=FocusSurface.Of(editor);
        if(surface==null){if(focusMode==0&&!typewriterMode)return;surface=FocusSurface.Create(editor,this);}
        surface.Sync(focusMode,typewriterMode);
    }
    void FocusWindowClosed(object sender,EventArgs e){Closed-=FocusWindowClosed;if(focusLayoutHooked){focusLayoutHooked=false;LayoutUpdated-=FocusLayoutUpdated;}}
    void FocusLayoutUpdated(object sender,EventArgs e){if(!Object.ReferenceEquals(source,focusEditor))SyncFocusModes();}
#if PROBES
    internal SourceEditor FocusProbeEditor{get{return source;}}
    internal bool FocusModeOn{get{return focusMode!=0;}}
    internal int FocusModeLevel{get{return focusMode;}}
    internal bool TypewriterModeOn{get{return typewriterMode;}}
    internal void FocusProbeSet(bool focus,bool typewriter,bool save){SetFocusModes(focus?1:0,typewriter,save);}
    internal void FocusProbeSetLevel(int focus,bool typewriter,bool save){SetFocusModes(focus,typewriter,save);}
    internal void FocusProbeToggleHeader(){ToggleFocusFromHeader();}
    internal int FocusProbeLastLevel{get{return focusLastLevel;}}
    internal MenuItem FocusProbeParent{get{return focusToggle;}}
    internal MenuItem[] FocusProbeChoices{get{return focusChoices;}}
    internal string FocusProbeChoiceText(int level){return FocusChoiceText(level);}
    internal void FocusProbeApplyPreferences(ViewPreferences value){SetFocusModes(value.FocusMode,value.TypewriterMode,false);}
#endif
    internal static FocusSurface FocusSurfaceOf(SourceEditor editor){return FocusSurface.Of(editor);}

    internal sealed class FocusSurface {
        static readonly DependencyProperty SurfaceProperty=DependencyProperty.RegisterAttached("MDNoteFocusSurface",typeof(FocusSurface),typeof(FocusSurface),new PropertyMetadata(null));
        internal static FocusSurface Of(SourceEditor editor){return editor==null?null:editor.GetValue(SurfaceProperty) as FocusSurface;}
        internal static FocusSurface Create(SourceEditor editor,MainWindow owner){var surface=new FocusSurface(editor,owner);editor.SetValue(SurfaceProperty,surface);return surface;}
        internal const double DimOpacity=0.6;
        readonly SourceEditor editor;readonly MainWindow owner;readonly TextView view;
        FocusDimLayer layer;TextDocument document;
        bool focusOn,typeOn;int level;
        int blockStart,blockEnd,selectionStart,selectionEnd;
        int caretLine;int caretKind=-1;
        DispatcherOperation blockWork,centreWork;
        bool centrePending,centreFast;int centrePasses;double centredRowTop=Double.NaN;int centredLine;
        bool marginHooked,applyingMargin,loadedOnce;
        Size lastWindowSize;
        DependencyPropertyDescriptor marginDescriptor;
#if PROBES
        internal int BlockComputes,Centres,Redraws;
        internal int BlockStart{get{return blockStart;}}
        internal int BlockEnd{get{return blockEnd;}}
        internal int Level{get{return level;}}
        internal bool LayerAttached{get{return layer!=null&&view.Layers.IndexOf(layer)>=0;}}
        internal int DimmedRectangles{get{return layer==null?0:layer.LastRectangles;}}
#endif
        FocusSurface(SourceEditor editor,MainWindow owner){
            this.editor=editor;this.owner=owner;view=editor.TextArea.TextView;
            lastWindowSize=new Size(owner.ActualWidth,owner.ActualHeight);
            editor.TextArea.Caret.PositionChanged+=CaretChanged;
            editor.TextArea.SelectionChanged+=SelectionChanged;
            editor.DocumentChanged+=EditorDocumentChanged;HookDocument();
            view.VisualLinesChanged+=ViewChanged;view.ScrollOffsetChanged+=ViewChanged;
            editor.TextArea.PreviewKeyDown+=KeyPressed;
            editor.PreviewMouseDown+=MouseUsed;editor.PreviewMouseWheel+=MouseUsed;
            editor.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(ScrollChanged));
            editor.Unloaded+=delegate{UnhookMargin();};
            editor.Loaded+=EditorLoaded;
            editor.TextArea.SizeChanged+=AreaSizeChanged;
        }
        void AreaSizeChanged(object sender,SizeChangedEventArgs e){
            if(!typeOn||applyingMargin)return;
            if(Math.Abs(e.NewSize.Height-e.PreviousSize.Height)<=0.5&&Math.Abs(e.NewSize.Width-e.PreviousSize.Width)<=0.5)return;
            Size winSize=new Size(owner.ActualWidth,owner.ActualHeight);
            bool winResized=Math.Abs(winSize.Width-lastWindowSize.Width)>0.5||Math.Abs(winSize.Height-lastWindowSize.Height)>0.5;
            lastWindowSize=winSize;
            ApplyBottomSpace();if(!ViewHeld(editor)||winResized)ArmCentre();
        }
        void ArmCentre(){centredRowTop=Double.NaN;centrePending=true;centrePasses=0;QueueCentre();}
        internal void CentreAfterJump(){
            if(!typeOn)return;
            editor.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{if(typeOn)ArmCentre();}));
        }
        internal void KeepViewAfterBulkEdit(){if(!typeOn)return;CancelCentre();centredRowTop=Double.NaN;}
        void EditorLoaded(object sender,RoutedEventArgs e){
            if(!typeOn)return;
            lastWindowSize=new Size(owner.ActualWidth,owner.ActualHeight);
            HookMargin();ApplyBottomSpace();
            bool shouldCentre=!loadedOnce||!Double.IsNaN(centredRowTop)||centrePending;
            loadedOnce=true;
            if(shouldCentre)ArmCentre();
        }
        internal void Sync(int focus,bool typewriter){
            bool focusWas=focusOn,typeWas=typeOn;int levelWas=level;focusOn=focus!=0;level=focus;typeOn=typewriter;
            if(focusOn){
                if(layer==null)layer=new FocusDimLayer(this);
                if(view.Layers.IndexOf(layer)<0)view.InsertLayer(layer,KnownLayer.Caret,LayerInsertionPosition.Below);
                if(!focusWas||levelWas!=level){caretLine=0;QueueBlock();}
                layer.InvalidateVisual();
            }else if(layer!=null){
                int index=view.Layers.IndexOf(layer);if(index>=0)view.Layers.RemoveAt(index);
                blockStart=blockEnd=0;selectionStart=selectionEnd=0;
            }
            if(typewriter){
                lastWindowSize=new Size(owner.ActualWidth,owner.ActualHeight);
                if(editor.IsLoaded){HookMargin();loadedOnce=true;}
                ApplyBottomSpace();
                if(!typeWas){centredRowTop=Double.NaN;centrePending=true;QueueCentre();}
            }else{
                UnhookMargin();CancelCentre();
                if(typeWas)ApplySourceInset(editor);
            }
        }
        void EditorDocumentChanged(object sender,EventArgs e){HookDocument();caretLine=0;centredRowTop=Double.NaN;if(focusOn)QueueBlock();}
        void HookDocument(){
            if(document!=null)document.Changed-=DocumentChanged;
            document=editor.Document;if(document!=null)document.Changed+=DocumentChanged;
        }
        static readonly char[] LineBreaks={'\r','\n'};
        void DocumentChanged(object sender,DocumentChangeEventArgs e){
            if(focusOn){
                bool lines=(e.InsertionLength>0&&e.InsertedText.IndexOfAny(LineBreaks,0,e.InsertionLength)>=0)||(e.RemovalLength>0&&e.RemovedText.IndexOfAny(LineBreaks,0,e.RemovalLength)>=0);
                if(lines)QueueBlock();
                else{
                    DocumentLine line=document.GetLineByOffset(Math.Min(e.Offset,document.TextLength));
                    if(line.LineNumber!=caretLine||(level==1&&FocusBlocks.Kind(document,line)!=caretKind))QueueBlock();
                }
            }
            if(typeOn&&!owner.loading){centrePending=true;centrePasses=0;QueueCentre(true);}
        }
        void CaretChanged(object sender,EventArgs e){if(focusOn&&editor.TextArea.Caret.Line!=caretLine)QueueBlock();}
        void SelectionChanged(object sender,EventArgs e){
            if(!focusOn||layer==null)return;
            int start,end;SelectionLines(out start,out end);
            if(start!=selectionStart||end!=selectionEnd){selectionStart=start;selectionEnd=end;Redraw();}
        }
        void SelectionLines(out int start,out int end){
            start=end=0;var selection=editor.TextArea.Selection;if(selection==null||selection.IsEmpty||document==null)return;
            ISegment span=selection.SurroundingSegment;if(span==null)return;
            int from=Math.Max(0,Math.Min(span.Offset,document.TextLength)),to=Math.Max(from,Math.Min(span.EndOffset,document.TextLength));
            start=document.GetLineByOffset(from).LineNumber;end=document.GetLineByOffset(to).LineNumber;
        }
        void ViewChanged(object sender,EventArgs e){if(focusOn&&layer!=null)layer.InvalidateVisual();}
        internal void RefreshTheme(){if(focusOn)Redraw();}
        void Redraw(){if(layer!=null){
#if PROBES
            Redraws++;
#endif
            layer.InvalidateVisual();}}
        void QueueBlock(){
            if(blockWork!=null)return;
            blockWork=editor.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(ComputeBlock));
        }
        void ComputeBlock(){
            blockWork=null;if(!focusOn||document==null)return;
#if PROBES
            BlockComputes++;
#endif
            int line=Math.Max(1,Math.Min(document.LineCount,editor.TextArea.Caret.Line)),start,end;
            if(level==2){start=end=line;caretKind=0;}
            else caretKind=FocusBlocks.Find(document,line,owner.PlainText,out start,out end);
            caretLine=line;
            int selStart,selEnd;SelectionLines(out selStart,out selEnd);
            if(start!=blockStart||end!=blockEnd||selStart!=selectionStart||selEnd!=selectionEnd){blockStart=start;blockEnd=end;selectionStart=selStart;selectionEnd=selEnd;Redraw();}
        }
        internal bool Keeps(int first,int last){
            if(blockStart<=0)return true;
            if(last>=blockStart&&first<=blockEnd)return true;
            return selectionStart>0&&last>=selectionStart&&first<=selectionEnd;
        }
        internal bool FocusOn{get{return focusOn;}}
        internal TextView View{get{return view;}}
        internal SourceEditor Editor{get{return editor;}}
        internal Color PageColor(){
            var brush=editor.Background as SolidColorBrush;if(brush!=null&&brush.Color.A==255)return brush.Color;
            var paper=owner.Background as SolidColorBrush;return paper!=null?paper.Color:(owner.dark?Color.FromRgb(0x27,0x27,0x27):Colors.White);
        }

        void KeyPressed(object sender,KeyEventArgs e){
            if(!typeOn)return;
            Key key=ShortcutGesture.EventKey(e,false);
            ModifierKeys modifiers=CommandModifiers();
            if((modifiers&(ModifierKeys.Alt|ModifierKeys.Windows))!=0)return;
            switch(key){
                case Key.Up:case Key.Down:case Key.Left:case Key.Right:
                case Key.Home:case Key.End:case Key.PageUp:case Key.PageDown:break;
                default:
                    if(!owner.editing)return;
                    if((modifiers&ModifierKeys.Control)!=0){
                        if(key!=Key.V&&key!=Key.Z&&key!=Key.Y&&key!=Key.X&&key!=Key.Back&&key!=Key.Delete)return;
                    }else if(key!=Key.Back&&key!=Key.Delete&&key!=Key.Enter&&key!=Key.Tab&&key!=Key.Space&&
                             !(key>=Key.D0&&key<=Key.D9)&&!(key>=Key.A&&key<=Key.Z)&&
                             !(key>=Key.NumPad0&&key<=Key.Divide)&&!(key>=Key.Oem1&&key<=Key.OemBackslash))return;
                    break;
            }
            centrePending=true;centrePasses=0;QueueCentre(true);
        }
        internal void NoteMouseScroll(){if(!typeOn)return;CancelCentre();centredRowTop=Double.NaN;}
        internal static void NoteMouseScroll(SourceEditor editor){var surface=Of(editor);if(surface!=null)surface.NoteMouseScroll();}
        void MouseUsed(object sender,EventArgs e){NoteMouseScroll();}
        void QueueCentre(bool fast=false){
            if(centreWork!=null){
                if(!fast||centreFast)return;
                centreWork.Abort();centreWork=null;
            }
            centreFast=fast;
            centreWork=editor.Dispatcher.BeginInvoke(fast?DispatcherPriority.DataBind:DispatcherPriority.Loaded,new Action(Centre));
        }
        void CancelCentre(){if(centreWork!=null){centreWork.Abort();centreWork=null;}centrePending=false;centreFast=false;centrePasses=0;}
        void Centre(){
            centreWork=null;centreFast=false;if(!typeOn||!centrePending)return;
            if(document==null||!editor.IsLoaded||editor.ViewportHeight<=0||editor.TextArea.ActualHeight<=0){CancelCentre();return;}
            var caret=editor.TextArea.Caret;int line=caret.Line;bool verify=centrePasses>0;
            if(!verify&&line==centredLine&&!Double.IsNaN(centredRowTop)&&editor.OwnsActiveComposition){CancelCentre();return;}
            view.EnsureVisualLines();
            double top=view.GetVisualPosition(caret.Position,VisualYPosition.LineTop).Y,bottom=view.GetVisualPosition(caret.Position,VisualYPosition.LineBottom).Y;
            if(!verify&&line==centredLine&&!Double.IsNaN(centredRowTop)&&Math.Abs(top-centredRowTop)<0.5){CancelCentre();return;}
            centredRowTop=top;centredLine=line;
            double target=CentreOffset((top+bottom)/2);
            if(Math.Abs(target-editor.VerticalOffset)>1){
                Reserve(target);ViewHold.ScrollVertical(editor,target);ViewHold.Rebase(editor);
#if PROBES
                Centres++;
#endif
                if(centrePasses<2){centrePasses++;QueueCentre();return;}
            }
            CancelCentre();
        }
        internal double CentreOffset(double rowCentre){
            double half=editor.TextArea.ActualHeight/2,target=rowCentre-half;
            if(target<24)target=(rowCentre+24-half)/2;
            return Math.Max(0,target);
        }
        double BottomLimit(){return Math.Max(24,editor.TextArea.ActualHeight/2);}
        double BottomFor(double remaining){return Math.Max(Math.Max(0,Math.Min(24,24-remaining)),Math.Min(BottomLimit(),-remaining));}
        double Remaining(double offset){return editor.ExtentHeight-(editor.TextArea.ActualHeight-Math.Max(0,24-offset))-offset;}
        void ApplyBottomSpace(){
            if(!typeOn||applyingMargin||!editor.IsLoaded)return;
            double remaining=Remaining(editor.VerticalOffset);
            if(editor.VerticalOffset<=0&&remaining+editor.VerticalOffset<=0)return;
            SetBottom(BottomFor(remaining));
        }
        internal double EndSpace{get{return typeOn?BottomLimit():24;}}
        internal void Reserve(double target){
            if(!typeOn||applyingMargin||!editor.IsLoaded)return;
            double bottom=BottomFor(Remaining(target));if(bottom>view.Margin.Bottom+0.1)SetBottom(bottom);
        }
        void SetBottom(double bottom){
            Thickness margin=view.Margin;if(Math.Abs(margin.Bottom-bottom)<=0.1)return;
            applyingMargin=true;try{view.Margin=new Thickness(margin.Left,margin.Top,margin.Right,bottom);}finally{applyingMargin=false;}
        }
        void ScrollChanged(object sender,ScrollChangedEventArgs e){if(typeOn&&Object.ReferenceEquals(sender,editor))ApplyBottomSpace();}
        void MarginChanged(object sender,EventArgs e){if(typeOn&&!applyingMargin)ApplyBottomSpace();}
        void HookMargin(){
            if(marginHooked)return;
            if(marginDescriptor==null)marginDescriptor=DependencyPropertyDescriptor.FromProperty(FrameworkElement.MarginProperty,typeof(FrameworkElement));
            if(marginDescriptor==null)return;
            marginDescriptor.AddValueChanged(view,MarginChanged);marginHooked=true;
        }
        void UnhookMargin(){if(!marginHooked)return;marginDescriptor.RemoveValueChanged(view,MarginChanged);marginHooked=false;}
        internal void Release(){
            UnhookMargin();CancelCentre();
            if(blockWork!=null){blockWork.Abort();blockWork=null;}
            focusOn=false;typeOn=false;
            editor.TextArea.Caret.PositionChanged-=CaretChanged;
            editor.TextArea.SelectionChanged-=SelectionChanged;
            editor.DocumentChanged-=EditorDocumentChanged;
            view.VisualLinesChanged-=ViewChanged;view.ScrollOffsetChanged-=ViewChanged;
            editor.TextArea.PreviewKeyDown-=KeyPressed;
            editor.PreviewMouseDown-=MouseUsed;editor.PreviewMouseWheel-=MouseUsed;
            editor.Loaded-=EditorLoaded;
            editor.TextArea.SizeChanged-=AreaSizeChanged;
            if(document!=null){document.Changed-=DocumentChanged;document=null;}
            editor.ClearValue(SurfaceProperty);
        }
    }

    internal sealed class FocusDimLayer:UIElement {
        readonly FocusSurface owner;Color brushColor;SolidColorBrush brush;
#if PROBES
        internal int LastRectangles;
#endif
        internal FocusDimLayer(FocusSurface owner){this.owner=owner;IsHitTestVisible=false;Focusable=false;}
        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters){return null;}
        protected override GeometryHitTestResult HitTestCore(GeometryHitTestParameters hitTestParameters){return null;}
        protected override void OnRender(DrawingContext drawingContext){
#if PROBES
            LastRectangles=0;
#endif
            TextView view=owner.View;
            if(!owner.FocusOn||view==null||!view.VisualLinesValid)return;
            Color page=owner.PageColor();
            if(brush==null||page!=brushColor){brushColor=page;brush=new SolidColorBrush(Color.FromArgb((byte)Math.Round(255*FocusSurface.DimOpacity),page.R,page.G,page.B));brush.Freeze();}
            double left=0,right=view.ActualWidth;
            SourceEditor editor=owner.Editor;
            if(editor!=null&&editor.IsAncestorOf(view)){Point origin=view.TranslatePoint(new Point(0,0),editor);left=-Math.Max(0,origin.X);right=view.ActualWidth+editor.Padding.Right;}
            double scroll=view.ScrollOffset.Y,runTop=0,runBottom=0;bool open=false;
            foreach(VisualLine line in view.VisualLines){
                if(line.FirstDocumentLine.IsDeleted||line.LastDocumentLine.IsDeleted)continue;
                double top=line.VisualTop-scroll,bottom=top+line.Height;
                if(owner.Keeps(line.FirstDocumentLine.LineNumber,line.LastDocumentLine.LineNumber)){if(open){Fill(drawingContext,left,right,runTop,runBottom);open=false;}continue;}
                if(open&&top<=runBottom+0.5){runBottom=bottom;continue;}
                if(open)Fill(drawingContext,left,right,runTop,runBottom);
                runTop=top;runBottom=bottom;open=true;
            }
            if(open)Fill(drawingContext,left,right,runTop,runBottom);
        }
        void Fill(DrawingContext drawingContext,double left,double right,double top,double bottom){
            if(bottom<=top||right<=left)return;
            drawingContext.DrawRectangle(brush,null,new Rect(left,top,right-left,bottom-top));
#if PROBES
            LastRectangles++;
#endif
        }
    }
}

internal static partial class MarkdownLivePreview {
    internal static object FocusCacheOwner(TextDocument document){return (object)AttachedSession(document)??document;}
    [ThreadStatic] static List<int> focusPipes;
    [ThreadStatic] static List<Cell> focusCells;
    internal static int FocusColumnCount(string text){
        if(text.IndexOf('|')<0)return 0;
        if(focusPipes==null){focusPipes=new List<int>();focusCells=new List<Cell>();}
        SplitCells(text,focusPipes,null,focusCells);
        return focusPipes.Count==0?0:focusCells.Count;
    }
}

internal static class FocusBlocks {
    internal const int Window=200;
    internal const int Blank=0,Plain=1,Heading=2,Rule=3,Quote=4,ListItem=5,EqualsLine=6,DashLine=7,Fence=8;
    internal static int Kind(TextDocument document,DocumentLine line){
        int length=line.Length;
        if(length>MarkdownLivePreview.CodeLineLimit)return Plain;
        if(length==0)return Blank;
        int offset=line.Offset,i=0,indent=0;
        char c=document.GetCharAt(offset);
        while(c==' '||c=='\t'){
            indent+=c=='\t'?4-(indent%4):1;
            if(++i==length)return Blank;
            c=document.GetCharAt(offset+i);
        }
        if(Char.IsLetter(c)&&document.IndexOf('|',offset+i,length-i)<0)
            return Plain|(Math.Min(indent,1023)<<4)|(1<<15);
        string text=document.GetText(offset,length);
        int columns=MarkdownLivePreview.FocusColumnCount(text),kind=Plain;
        int underline=MarkdownLivePreview.ReadSetextUnderlineLevel(text);
        char fc;int fl;bool ftb;
        if(c=='>'&&MarkdownLivePreview.QuoteMarkers(text).Depth>0)kind=Quote;
        else if(indent<=3&&(c=='`'||c=='~')&&MarkdownLivePreview.TryReadFence(text,out fc,out fl,out ftb))kind=Fence;
        if(kind==Plain){
            MarkdownLivePreview.ListPrefix list;
            if(underline!=0)kind=underline==1?EqualsLine:DashLine;
            else if(MarkdownLivePreview.IsRule(text))kind=Rule;
            else if(MarkdownLivePreview.ReadList(text,out list)){kind=ListItem;if(columns==0)indent=list.Content;}
            else if(MarkdownLivePreview.IsHeadingLine(text))kind=Heading;
        }
        return kind|(Math.Min(indent,1023)<<4)|(Math.Min(columns,32767)<<16)
            |(columns>0&&MarkdownLivePreview.IsTableDelimiter(text)?1<<14:0)
            |(MarkdownLivePreview.CanStartSetext(text)?1<<15:0);
    }
    internal static int KindOf(int signature){return signature&15;}
    internal static int IndentOf(int signature){return (signature>>4)&1023;}
    internal static bool HasPipe(int signature){return (signature>>16)!=0;}
    internal static int Find(TextDocument document,int line,bool plainText,out int start,out int end){
        var scan=new Scan(document,line);int signature=scan.Sig(line);
        Find(ref scan,line,signature,plainText,out start,out end);
        return signature;
    }
    static void Find(ref Scan scan,int line,int signature,bool plainText,out int start,out int end){
        start=end=line;
        int kind=KindOf(signature);
        if(plainText){
            if(kind==Blank)return;
            while(start>scan.Lo&&!scan.Blank(start-1))start--;
            while(end<scan.Hi&&!scan.Blank(end+1))end++;
            return;
        }
        var block=scan.Block(line);
        if(block.Code!=Verbatim.None){
            while(start>scan.Lo&&block.SameVerbatim(scan.Block(start-1)))start--;
            while(end<scan.Hi&&block.SameVerbatim(scan.Block(end+1)))end++;
            return;
        }
        if(kind==Blank||kind==Heading||kind==Rule)return;
        if(kind==DashLine||kind==EqualsLine){
            if(scan.SetextAt(line)){start--;while(start>scan.Lo&&scan.ParagraphLine(start-1))start--;return;}
            return;
        }
        if(HasPipe(signature)&&(!block.Known||block.InTable)&&scan.TableRange(line,out start,out end))return;
        start=end=line;
        if(block.Quote){
            while(start>scan.Lo&&scan.Block(start-1).Quote)start--;
            while(end<scan.Hi&&scan.Block(end+1).Quote)end++;
            return;
        }
        var item=block.List;
        if(item!=null&&item.Start!=null){
            while(start>scan.Lo&&!scan.IsItemMarker(start,item)&&scan.BelongsToItem(start-1,item))start--;
            while(end<scan.Hi&&scan.BelongsToItem(end+1,item)){
                if(KindOf(scan.Sig(end+1))==ListItem&&scan.Block(end+1).List.Depth<=item.Depth)break;
                end++;
            }
            while(end>line&&scan.Blank(end))end--;
            return;
        }
        while(start>scan.Lo&&scan.ParagraphLine(start-1))start--;
        while(end<scan.Hi&&scan.ParagraphLine(end+1))end++;
        if(end<scan.Hi&&scan.SetextAt(end+1))end++;
    }
    enum Verbatim : byte {None,Front,Fence,Math,Table,Html}
    struct BlockFacts {
        internal MarkdownLivePreview.ListState List;
        internal int Origin;
        internal Verbatim Code;
        internal bool Known,Quote,Paragraph,InTable;
        internal static BlockFacts From(MarkdownLivePreview.LineBlockInfo block){
            var facts=new BlockFacts {Known=true,InTable=block.InTable};
            if(!block.IsVerbatim){
                facts.List=block.After.List;
                bool quoted=MarkdownLivePreview.QuoteDepthAt(block)>0;
                facts.Quote=quoted&&block.After.Quote>0;
                facts.Paragraph=!quoted&&!block.InTable&&facts.List==null;
            }else if(block.InFrontMatter){facts.Code=Verbatim.Front;facts.Origin=1;}
            else if(block.InFence){
                facts.Code=Verbatim.Fence;
                if(block.FenceOpener!=null)facts.Origin=block.FenceOpener.LineNumber;
            }else if(block.InMath){
                facts.Code=Verbatim.Math;
                var start=block.Before.MathStart??block.After.MathStart;
                if(block.OneLineMath==null&&start!=null)facts.Origin=start.LineNumber;
            }else if(block.InHtmlTable){
                facts.Code=Verbatim.Table;
                var start=block.Before.HtmlTableStart??block.After.HtmlTableStart;
                if(start!=null)facts.Origin=start.LineNumber;
            }else{
                facts.Code=Verbatim.Html;
                facts.Origin=block.After.HtmlOriginLine();
                if(facts.Origin<=0)facts.Origin=block.Before.HtmlOriginLine();
            }
            return facts;
        }
        internal bool SameVerbatim(BlockFacts other){return Origin>0&&Code==other.Code&&Origin==other.Origin;}
    }
    struct Entry {
        internal int Number,Signature;
        internal BlockFacts Block;
        internal int TableFirst,TableLast;
    }
    sealed class LinePage {
        internal readonly Entry[] Entries=new Entry[Window];
        internal long Generation;
    }
    sealed class LineWindow {
        internal readonly LinePage[] Pages=new LinePage[1+2*MarkdownLivePreview.KeystrokeBlockScanLimit/Window];
        internal readonly WeakReference Version=new WeakReference(null);
        internal long Generation;
        internal int TableFirst,TableLast;
    }
    static readonly ConditionalWeakTable<object,LineWindow> windows=new ConditionalWeakTable<object,LineWindow>();
    struct Scan {
        readonly TextDocument document;
        internal readonly int Lo,Hi;
        readonly LineWindow cache;
        DocumentLine current;
        Entry[] entries;
        int number,pageFirst;
        bool blockBudgetExhausted;
        internal Scan(TextDocument document,int line){
            this.document=document;
            Lo=Math.Max(1,line-Window);Hi=Math.Min(document.LineCount,line+Window);
            current=null;number=0;blockBudgetExhausted=false;entries=null;pageFirst=0;
            object owner=MarkdownLivePreview.FocusCacheOwner(document);
            LineWindow data;
            if(!windows.TryGetValue(owner,out data)){
                data=new LineWindow();windows.Add(owner,data);
            }
            cache=data;
            var version=document.Version;
            if(version==null||!Object.ReferenceEquals(version,data.Version.Target)){
                data.Version.Target=version;data.Generation++;data.TableFirst=data.TableLast=0;
            }
        }
        DocumentLine Line(int n){
            if(current!=null&&n==number)return current;
            if(current!=null&&n==number+1)current=current.NextLine;
            else if(current!=null&&n==number-1)current=current.PreviousLine;
            else current=document.GetLineByNumber(n);
            number=n;return current;
        }
        int Index(int n){
            int i=n-pageFirst;
            if(entries==null||i<0||i>=Window){
                int page=(n-1)/Window;
                pageFirst=page*Window+1;i=n-pageFirst;
                int slot=page%cache.Pages.Length;
                var buffer=cache.Pages[slot];
                if(buffer==null)cache.Pages[slot]=buffer=new LinePage {Generation=cache.Generation};
                entries=buffer.Entries;
                if(buffer.Generation!=cache.Generation){
                    Array.Clear(entries,0,entries.Length);
                    buffer.Generation=cache.Generation;
                }
            }
            if(entries[i].Number!=n)entries[i]=new Entry {Number=n,Signature=-1};
            return i;
        }
        internal int Sig(int n){
            int i=Index(n);
            int signature=entries[i].Signature;
            if(signature<0)entries[i].Signature=signature=Kind(document,Line(n));
            return signature;
        }
        internal bool Blank(int n){return KindOf(Sig(n))==FocusBlocks.Blank;}
        internal bool SetextAt(int n){
            if(n<=Lo)return false;
            int kind=KindOf(Sig(n));
            return (kind==DashLine||kind==EqualsLine)&&Block(n).Code==Verbatim.None&&Block(n-1).Code==Verbatim.None&&
                MarkdownLivePreview.IsSetextUnderline(document,Line(n),MarkdownLivePreview.KeystrokeBlockScanLimit);
        }
        internal BlockFacts Block(int n){
            if(blockBudgetExhausted)return new BlockFacts();
            int i=Index(n);
            if(entries[i].Block.Known)return entries[i].Block;
            var block=MarkdownLivePreview.BlockAt(document,Line(n));
            if(!block.StateKnown){blockBudgetExhausted=true;return new BlockFacts();}
            return entries[i].Block=BlockFacts.From(block);
        }
        internal bool ParagraphLine(int n){
            if(KindOf(Sig(n))!=Plain)return false;
            var block=Block(n);
            return !block.Known||block.Paragraph;
        }
        internal bool TableRange(int n,out int start,out int end){
            int i=Index(n);
            start=entries[i].TableFirst;end=entries[i].TableLast;
            if(start==0){
                if(n>=cache.TableFirst&&n<=cache.TableLast){start=cache.TableFirst;end=cache.TableLast;}
                else{
                    if(MarkdownLivePreview.TryTableExtent(document,Line(n),MarkdownLivePreview.KeystrokeBlockScanLimit,out start,out end)!=MarkdownLivePreview.TableExtentStatus.Found)return false;
                    cache.TableFirst=start;cache.TableLast=end;
                }
                entries[i].TableFirst=start;entries[i].TableLast=end;
            }
            start=Math.Max(start,Lo);end=Math.Min(end,Hi);return true;
        }
        internal bool IsItemMarker(int n,MarkdownLivePreview.ListState item){
            if(KindOf(Sig(n))!=ListItem)return false;
            var list=Block(n).List;
            return list!=null&&list.Start==item.Start&&list.Depth==item.Depth;
        }
        internal bool BelongsToItem(int n,MarkdownLivePreview.ListState item){
            for(var owner=Block(n).List;owner!=null;owner=owner.Parent)if(owner.Start==item.Start)return true;
            return false;
        }
    }
}
}
