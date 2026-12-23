using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;

namespace MDNote {
internal sealed class TabTransferPayload {
    internal MainWindow.DocumentTab Tab;
    internal TextDocument Document;
    internal List<string> PastedImages;
    internal HashSet<string> StagedUndoImages;
    internal int Caret,SelectionAnchor=-1,SelectionEnd=-1;
    internal double Left,Top;
    internal bool SelectionRectangle;
    internal ICSharpCode.AvalonEdit.TextViewPosition RectangleStart,RectangleEnd,RectangleCaret;
}

internal static class TabTransfer {
    internal static MainWindow MoveToNewWindow(MainWindow origin,TabItem item,Point? screenPixels,bool openInTabs){
        if(origin.OpenDocumentCount<2||!origin.CanTransferTab(item))return null;
        var target=new MainWindow();
        target.ApplyOpenInTabs(openInTabs);
        if(screenPixels.HasValue)target.PlaceTornOutWindow(screenPixels.Value,new Size(target.Width,target.Height));
        if(!Move(origin,item,target,0,true)){target.CloseAfterLastTabTransfer();return null;}
        target.Show();
        if(screenPixels.HasValue)target.EnsureVisibleForeground();
        if(!Program.IsSelfTest)target.FocusActiveSource();
        return target;
    }
    internal static bool Move(MainWindow origin,TabItem item,MainWindow target,int index,bool replaceInitialTab=false){
        if(target==null||origin==target||target.Dispatcher!=origin.Dispatcher||!target.CanTransferTabs())return false;
        var payload=origin.DetachTabForTransfer(item);
        if(payload==null)return false;
        target.AttachTransferredTab(payload,index,replaceInitialTab);
        if(origin.OpenDocumentCount==0)origin.CloseAfterLastTabTransfer();
        return true;
    }

    internal struct DropSpot {
        internal MainWindow Window;
        internal int Index;
        internal double MarkerX;
    }
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(MonitorArea.ScreenPoint point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    const uint RootWindow=2;
    const double StripSlop=16;

    internal static Window AppWindowAt(MainWindow origin,Point screenPixels){bool foreign;return AppWindowAt(origin,screenPixels,null,out foreign);}
    internal static Window AppWindowAt(MainWindow origin,Point screenPixels,DragFeedback own,out bool foreign){
        foreign=false;
        var app=Application.Current;
        if(app==null)return null;
        var pixel=new MonitorArea.ScreenPoint {X=(int)Math.Round(screenPixels.X),Y=(int)Math.Round(screenPixels.Y)};
        IntPtr hit=WindowFromPoint(pixel);if(hit==IntPtr.Zero)return null;
        IntPtr root=GetAncestor(hit,RootWindow);if(root==IntPtr.Zero)root=hit;
        foreach(Window candidate in app.Windows)
            if(candidate.Dispatcher==origin.Dispatcher&&new WindowInteropHelper(candidate).Handle==root)return candidate;
        foreign=own==null||!own.Owns(root);
        return null;
    }
    static DropSpot FindTargetWindowAt(MainWindow origin,Point screenPixels){
        var window=AppWindowAt(origin,screenPixels) as MainWindow;
        if(window==null||window==origin||!window.CanReceiveTabDrop)return new DropSpot();
        var strip=window.TransferStrip;var point=strip.PointFromScreen(screenPixels);
        if(point.X<0||point.X>strip.ActualWidth||point.Y < -StripSlop||point.Y>strip.ActualHeight+StripSlop)return new DropSpot();
        window.StopTransferStripGlides();
        return InsertionAt(window,point.X);
    }
    internal static DropSpot InsertionAt(MainWindow window,double x){
        var strip=window.TransferStrip;int index=strip.Items.Count;double edge=x,lastRight=x;
        for(int i=0;i<strip.Items.Count;i++){
            var item=strip.Items[i] as TabItem;
            if(item==null||item.ActualWidth<=0||VisualTreeHelper.GetParent(item)==null)continue;
            double left=item.TranslatePoint(new Point(),strip).X;
            lastRight=left+item.ActualWidth;
            if(x<left+item.ActualWidth/2){index=i;edge=left;break;}
        }
        if(index==strip.Items.Count)edge=lastRight;
        return new DropSpot {Window=window,Index=index,MarkerX=Math.Max(1,Math.Min(Math.Max(1,strip.ActualWidth-1),edge))};
    }

    internal sealed class DragFeedback {
        Popup popup;
        Border visual;
        TextBlock label;
        DropSpot drop;
        Point screen;
        bool tear;
        internal bool Update(MainWindow origin,TabItem item,Point local,bool far,bool show){
            drop=new DropSpot();tear=false;
            if(!origin.CanTransferTab(item)){Hide();return false;}
            var strip=origin.TransferStrip;
            if(PresentationSource.FromVisual(strip)==null){Hide();return false;}
            if(!show)Hide();
            screen=strip.PointToScreen(local);drop=FindTargetWindowAt(origin,screen);
            tear=drop.Window==null&&far&&origin.OpenDocumentCount>1;
            if(show){
                if(drop.Window!=null)ShowMarker();
                else if(tear)ShowGhost(origin,item,local);
                else Hide();
            }
            return drop.Window!=null||far;
        }
        internal bool Commit(MainWindow origin,TabItem item){
            if(drop.Window!=null){
                var target=drop.Window;
                if(!target.CanReceiveTabDrop||!Move(origin,item,target,drop.Index))return false;
                target.ForegroundAfterDrop();return true;
            }
            if(!tear)return false;
            var created=MoveToNewWindow(origin,item,screen,origin.OpensInTabs);
            return created!=null;
        }
        [DllImport("user32.dll")]static extern int GetWindowLongW(IntPtr window,int index);
        [DllImport("user32.dll")]static extern int SetWindowLongW(IntPtr window,int index,int value);
        void PopupOpened(object sender,EventArgs e){
            var source=PresentationSource.FromVisual(visual) as HwndSource;
            if(source==null||source.Handle==IntPtr.Zero)return;
            SetWindowLongW(source.Handle,-20,GetWindowLongW(source.Handle,-20)|0x20);
        }
        internal bool Owns(IntPtr window){
            var source=visual==null?null:PresentationSource.FromVisual(visual) as HwndSource;
            return source!=null&&source.Handle==window;
        }
        void Prepare(FrameworkElement anchor){
            if(popup==null){
                label=new TextBlock {MaxWidth=200,TextTrimming=TextTrimming.CharacterEllipsis};
                visual=new Border {IsHitTestVisible=false,Focusable=false};
                popup=new Popup {AllowsTransparency=true,IsHitTestVisible=false,Focusable=false,StaysOpen=true,Placement=PlacementMode.Relative,Child=visual};
                popup.Opened+=PopupOpened;
            }
            if(popup.PlacementTarget!=anchor){Hide();popup.PlacementTarget=anchor;}
        }
        void ShowMarker(){
            var strip=drop.Window.TransferStrip;Prepare(strip);
            visual.Width=2;visual.Height=Math.Max(1,strip.ActualHeight-4);visual.Padding=new Thickness(0);
            visual.Opacity=1;visual.CornerRadius=new CornerRadius(1);visual.Child=null;
            visual.Background=(Brush)drop.Window.Resources["Accent"];
            popup.HorizontalOffset=drop.MarkerX-1;popup.VerticalOffset=2;popup.IsOpen=true;
        }
        void ShowGhost(MainWindow origin,TabItem item,Point local){
            var header=item.Header as StackPanel;var text=header==null||header.Children.Count==0?null:header.Children[0] as TextBlock;
            ShowLabel(origin,origin.TransferStrip,text==null?"":text.Text,local);
        }
        internal void ShowLabel(MainWindow origin,FrameworkElement anchor,string text,Point local){
            Prepare(anchor);
            label.Text=text;label.Foreground=(Brush)origin.Resources["Ink"];
            visual.Width=Double.NaN;visual.Height=Double.NaN;visual.Padding=new Thickness(10,5,10,5);
            visual.Opacity=0.8;visual.CornerRadius=new CornerRadius(4);visual.Child=label;visual.Background=(Brush)origin.Resources["Ribbon"];
            popup.HorizontalOffset=local.X+14;popup.VerticalOffset=local.Y+12;popup.IsOpen=true;
        }
#if PROBES
        internal bool ProbeShown{get{return popup!=null&&popup.IsOpen;}}
#endif
        internal void Hide(){if(popup!=null){popup.IsOpen=false;popup.PlacementTarget=null;}}
    }
}
}
