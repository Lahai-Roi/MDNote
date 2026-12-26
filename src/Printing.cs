using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace MDNote {
public partial class MainWindow {
    internal FlowDocument CreatePrintDocument(double width,double height){return CreatePrintDocument(width,height,text,PlainText,DocumentAssetBasePath());}
    internal FlowDocument CreatePrintDocument(double width,double height,string snapshotText,bool snapshotPlain,string snapshotBase){
        return BuildPrintDocument(width,height,snapshotText,snapshotPlain,snapshotBase,family,null,null);
    }
    FlowDocument BuildPrintDocument(double width,double height,string snapshotText,bool snapshotPlain,string snapshotBase,string snapshotFamily,Action checkpoint,Markdown.PrintImageBatch images){
        var document=snapshotPlain?PlainPrintDocument(snapshotText,snapshotFamily,checkpoint):checkpoint==null&&images==null
            ?Markdown.Parse(snapshotText,16,snapshotFamily,Brushes.Black,false,snapshotBase,T("[이미지: "))
            :Markdown.ParseForPrint(snapshotText,16,snapshotFamily,Brushes.Black,snapshotBase,T("[이미지: "),checkpoint,images);
        if(checkpoint!=null)checkpoint();
        if(images==null)InlineCodeBackground.RestorePrintBackground(document);document.Background=Brushes.White;document.PagePadding=new Thickness(32);document.ColumnGap=0;
        SetPrintPageSize(document,width,height);
        return document;
    }
    static DocumentPaginator SetPrintPageSize(FlowDocument document,double width,double height){
        if(Double.IsNaN(width)||Double.IsInfinity(width)||width<160)width=793.7;
        if(Double.IsNaN(height)||Double.IsInfinity(height)||height<160)height=1122.5;
        var paginator=((IDocumentPaginatorSource)document).DocumentPaginator;
        if(document.PageWidth!=width||document.PageHeight!=height){
            document.PageWidth=width;document.PageHeight=height;document.ColumnWidth=width;
            paginator.PageSize=new Size(width,height);
        }
        return paginator;
    }
    static FlowDocument PlainPrintDocument(string value,string printFamily,Action checkpoint){
        var document=new FlowDocument {FontFamily=new FontFamily(printFamily),FontSize=16,Foreground=Brushes.Black};
        string normalized=value.Replace("\r\n","\n").Replace('\r','\n');
        string[] lines=normalized.Split('\n');
        bool split=false;
        foreach(string line in lines){
            if(checkpoint!=null)checkpoint();
            if(line.Length>0&&line[0]!=' '&&Char.GetUnicodeCategory(line[0])==System.Globalization.UnicodeCategory.SpaceSeparator){split=true;break;}
        }
        if(!split){document.Blocks.Add(new Paragraph(new Run(value)));return document;}
        foreach(string line in lines){
            if(checkpoint!=null)checkpoint();
            document.Blocks.Add(new Paragraph(new Run(line)){Margin=new Thickness(0),LineHeight=Double.NaN});
        }
        return document;
    }
    static Size DefaultPrintPageSize(){
        try{var probe=new PrintDialog();double width=probe.PrintableAreaWidth,height=probe.PrintableAreaHeight;if(width>=160&&height>=160)return new Size(width,height);}catch(Exception){}
        return new Size(793.7,1122.5);
    }
    Window CreatePrintPreview(FlowDocumentPageViewer viewer){
        viewer.SetResourceReference(Control.BackgroundProperty,SystemColors.ControlBrushKey);
        viewer.SetResourceReference(Control.ForegroundProperty,SystemColors.ControlTextBrushKey);
        var preview=new Window {Title=T("인쇄 미리 보기"),Owner=this,Width=Math.Max(640,ActualWidth*0.8),Height=Math.Max(520,ActualHeight*0.85),MinWidth=420,MinHeight=360,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=Background,Foreground=Foreground};
        var panel=new DockPanel();
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(12,8,12,12)};
        buttons.Resources.MergedDictionaries.Add(Resources);
        DockPanel.SetDock(buttons,Dock.Bottom);
        var printButton=new Button {Content=T("인쇄…"),MinWidth=90,IsDefault=true,Margin=new Thickness(0,0,8,0)};
        printButton.Click+=delegate{preview.DialogResult=true;};
        var close=new Button {Content=T("닫기"),MinWidth=90,IsCancel=true};
        buttons.Children.Add(printButton);buttons.Children.Add(close);
        panel.Children.Add(buttons);panel.Children.Add(viewer);
        preview.Content=panel;
        preview.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.P&&(System.Windows.Input.Keyboard.Modifiers&(System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Alt))==System.Windows.Input.ModifierKeys.Control){e.Handled=true;preview.DialogResult=true;}};
        preview.ContentRendered+=delegate{viewer.Focus();};
        return preview;
    }
    bool ShowPrintPreview(FlowDocument document){
        var viewer=new FlowDocumentPageViewer {Document=document};
        try{return CreatePrintPreview(viewer).ShowDialog()==true;}
        finally{viewer.Document=null;}
    }
    bool PrintReady(){
        if(!documentOperationBusy&&!fileOpenRunning&&fileOpenCancellation==null)return true;
        ShowDocumentNotice(T("인쇄할 수 없습니다.\n"),"MDNote",MessageBoxButton.OK,MessageBoxImage.Information);
        return false;
    }
    const int PrintProgressTextLength=64*1024;
    bool PrintInterrupted(CancellationTokenSource cancel){
        return fileOpenClosed||(cancel==null?documentOperationBusy:cancel.IsCancellationRequested||!Object.ReferenceEquals(fileOpenCancellation,cancel));
    }
    async Task<bool> PrintSnapshot(string snapshotText,bool snapshotPlain,string snapshotBase,string snapshotFamily,Size previewSize,
        Func<FlowDocument,bool> preview,Func<Size?> selectPrinter,Action<DocumentPaginator> print){
        CancellationTokenSource cancel=null;
        var images=new Markdown.PrintImageBatch();
        try{
            Action checkpoint=null;
            if(snapshotText.Length>=PrintProgressTextLength){
                cancel=new CancellationTokenSource();fileOpenCancellation=cancel;
                EnsureFileOpenOverlay();fileOpenLabel.Text=T("인쇄 준비 중…");SetFileOpenProgress(5);
                fileOpenOverlay.Visibility=Visibility.Visible;
                await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
                if(PrintInterrupted(cancel))return false;
                var slice=Stopwatch.StartNew();int units=0;
                checkpoint=delegate{
                    if(PrintInterrupted(cancel))throw new OperationCanceledException();
                    if(++units<128&&slice.ElapsedMilliseconds<12)return;
                    Dispatcher.Invoke(new Action(delegate{}),DispatcherPriority.Background);
                    if(PrintInterrupted(cancel))throw new OperationCanceledException();
                    units=0;slice.Restart();
                };
            }
            FlowDocument document;
            if(cancel!=null){
                document=BuildPrintDocument(previewSize.Width,previewSize.Height,snapshotText,snapshotPlain,snapshotBase,snapshotFamily,checkpoint,images);
                await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
            }else{
                var waitCursor=WaitCursorScope.Enter();
                try{document=BuildPrintDocument(previewSize.Width,previewSize.Height,snapshotText,snapshotPlain,snapshotBase,snapshotFamily,null,images);}
                finally{waitCursor.Dispose();}
            }
            if(PrintInterrupted(cancel))return false;
            if(images.HasPending){
                if(cancel==null){
                    cancel=new CancellationTokenSource();fileOpenCancellation=cancel;
                    EnsureFileOpenOverlay();fileOpenLabel.Text=T("인쇄 준비 중…");SetFileOpenProgress(5);
                    fileOpenOverlay.Visibility=Visibility.Visible;
                }
                await Task.WhenAny(images.WaitTask(),Task.Delay(TimeSpan.FromSeconds(5),cancel.Token));
                if(PrintInterrupted(cancel))return false;
            }
            images.Finish(true);
            if(PrintInterrupted(cancel))return false;
            InlineCodeBackground.RestorePrintBackground(document);
            if(cancel!=null&&fileOpenOverlay!=null){if(fileOpenOverlayDelay!=null)fileOpenOverlayDelay.Stop();fileOpenOverlay.Visibility=Visibility.Collapsed;}
            if(!preview(document)||PrintInterrupted(cancel))return false;
            Size? printerSize=selectPrinter();
            if(!printerSize.HasValue||PrintInterrupted(cancel))return false;
            if(cancel!=null){
                fileOpenLabel.Text=T("페이지 계산 중…");SetFileOpenProgress(70);fileOpenOverlay.Visibility=Visibility.Visible;
                await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
                if(PrintInterrupted(cancel))return false;
            }
            var paginator=SetPrintPageSize(document,printerSize.Value.Width,printerSize.Value.Height);
            if(PrintInterrupted(cancel))return false;
            if(cancel!=null){
                for(int pageNumber=0;;pageNumber++){
                    if(PrintInterrupted(cancel))return false;
                    var page=paginator.GetPage(pageNumber);
                    if(PrintInterrupted(cancel))return false;
                    await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
                    if(PrintInterrupted(cancel))return false;
                    if(Object.ReferenceEquals(page,DocumentPage.Missing))break;
                }
                fileOpenCancel.IsEnabled=false;
                await Dispatcher.InvokeAsync(new Action(delegate{}),DispatcherPriority.Background);
            }
            if(PrintInterrupted(cancel))return false;
            print(paginator);
            return true;
        }catch(OperationCanceledException){
            if(cancel!=null&&PrintInterrupted(cancel))return false;
            throw;
        }finally{
            images.Finish(false);
            if(cancel!=null){
                bool owns=Object.ReferenceEquals(fileOpenCancellation,cancel);
                if(owns)fileOpenCancellation=null;
                cancel.Dispose();
                if(owns){
                    if(fileOpenCancel!=null)fileOpenCancel.IsEnabled=!fileOpenSaveCommitting;
                    documentOperationBusy=false;SchedulePendingTabActivation();
                    if(!fileOpenClosed){LayoutMode();UpdateTools();UpdateLayout();}
                    HideFileOpenOverlay();
                    StartFileOpenDrain();
                }
            }
        }
    }
    void Print(){
        if(DocumentActionBlocked||!PrintReady())return;
        RunAfterEditorComposition("print",delegate{PrintAfterCompositionAsync();});
    }
    async void PrintAfterCompositionAsync(){
        try{
            if(DocumentActionBlocked||!PrintReady())return;
            FinishComposition();FlushDocumentChanges();
            if(!PrintReady())return;
            string snapshotText=text;bool snapshotPlain=PlainText;string snapshotBase=DocumentAssetBasePath();string snapshotFamily=family;
            string title=path==""?T("MDNote 문서"):System.IO.Path.GetFileName(path);
            PrintDialog dialog=null;
            await RunModalDialogAsync(delegate{
                return PrintSnapshot(snapshotText,snapshotPlain,snapshotBase,snapshotFamily,DefaultPrintPageSize(),ShowPrintPreview,delegate{
                    dialog=new PrintDialog {UserPageRangeEnabled=false,SelectedPagesEnabled=false,CurrentPageEnabled=false};
                    if(dialog.ShowDialog()!=true)return null;
                    return new Size(dialog.PrintableAreaWidth,dialog.PrintableAreaHeight);
                },delegate(DocumentPaginator paginator){dialog.PrintDocument(paginator,title);});
            });
        }catch(Exception ex){if(!fileOpenClosed)ShowDocumentNotice(T("인쇄할 수 없습니다.\n")+ex.Message,"MDNote",MessageBoxButton.OK,MessageBoxImage.Information);}
    }
}
}
