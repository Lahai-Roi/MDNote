using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
    internal int CaretLineNumber(){
        textGutter.Editor=source;int line,column;textGutter.LineColumn(source.CaretIndex,out line,out column);return line;
    }
    internal int ParseGoToLine(string text,int lineCount,out string error){
        error=null;
        string value=text==null?"":text.Trim();
        bool digits=value.Length>0;
        for(int i=0;i<value.Length;i++)if(value[i]<'0'||value[i]>'9'){digits=false;break;}
        if(!digits){error=T("1 이상의 줄 번호를 입력해 주세요.");return 0;}
        int line;
        if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out line)){error=T("줄 번호가 전체 줄 수를 넘습니다.");return 0;}
        if(line<1){error=T("1 이상의 줄 번호를 입력해 주세요.");return 0;}
        if(line>lineCount){error=T("줄 번호가 전체 줄 수를 넘습니다.");return 0;}
        return line;
    }
    internal bool GoToLineNumber(int line){
        return RunNavigationJump(delegate{return GoToLineNumberCore(line);});
    }
    bool GoToLineNumberCore(int line){
        if(source==null||source.Document==null)return false;
        var document=source.Document;
        if(line<1||line>document.LineCount)return false;
        var target=document.GetLineByNumber(line);
        if(!PlainText&&livePreview!=null){
            livePreview.ResolveEditThrough(target.EndOffset,MarkdownLivePreview.CommandBlockScanLimit);
            if(livePreview.IsHiddenCaretRow(target))return false;
        }
        int oldStart=source.SelectionStart,oldLength=source.SelectionLength;
        double oldScroll=source.VerticalOffset;
        int offset=target.Offset;
        JumpLiveAnchor(source,offset);
        if(CaretLineNumber()!=line||(!PlainText&&livePreview!=null&&livePreview.IsCollapsedLine(target))){
            source.Select(Math.Min(oldStart,document.TextLength),Math.Min(oldLength,Math.Max(0,document.TextLength-oldStart)));
            source.ScrollToVerticalOffset(oldScroll);
            return false;
        }
        if(target.Length>0)LongLineWindow.Reveal(source,offset,1);
        return true;
    }
    bool GoToLineMarkNumber(int line,bool forward){
        return RunNavigationJump(delegate{return GoToLineMarkNumberCore(line,forward);});
    }
    bool GoToLineMarkNumberCore(int line,bool forward){
        if(source==null||source.Document==null)return false;
        var document=source.Document;
        if(line<1||line>document.LineCount)return false;
        var target=document.GetLineByNumber(line);
        int offset=target.Offset;
        bool hiddenFence=false;
        if(!PlainText&&livePreview!=null){
            livePreview.ResolveEditThrough(target.EndOffset,MarkdownLivePreview.CommandBlockScanLimit);
            if(livePreview.IsHiddenCaretRow(target)){
                int hiddenState=livePreview.TryHiddenMarkCaretTargetState(target,out offset,forward);
                if(hiddenState<0)return false;
                if(hiddenState>0)hiddenFence=true;
                else{hiddenFence=false;offset=target.Offset;}
            }
        }
        int oldStart=source.SelectionStart,oldLength=source.SelectionLength;
        double oldScroll=source.VerticalOffset;
        JumpLiveAnchor(source,offset);
        if(!hiddenFence&&(CaretLineNumber()!=line||(!PlainText&&livePreview!=null&&livePreview.IsCollapsedLine(target)))){
            source.Select(Math.Min(oldStart,document.TextLength),Math.Min(oldLength,Math.Max(0,document.TextLength-oldStart)));
            source.ScrollToVerticalOffset(oldScroll);
            return false;
        }
        if(hiddenFence){
            source.ScrollToLine(line-1);
            lastMarkDocument=new WeakReference(document);
            lastMarkVersion=new WeakReference(document.Version);
            lastMarkLine=line;
            lastMarkCaret=source.CaretIndex;
        }else{
            lastMarkDocument=null;
            lastMarkVersion=null;
            if(target.Length>0)LongLineWindow.Reveal(source,offset,1);
        }
        return true;
    }
    internal bool GoToLineHidden(int line){
        if(PlainText||livePreview==null||source==null||source.Document==null)return false;
        if(line<1||line>source.Document.LineCount)return false;
        var target=source.Document.GetLineByNumber(line);
        livePreview.ResolveEditThrough(target.EndOffset,MarkdownLivePreview.CommandBlockScanLimit);
        return livePreview.IsHiddenCaretRow(target)||(!livePreview.IsUserCollapsedLine(target)&&livePreview.IsCollapsedLine(target));
    }
    static bool OnlyDigits(string value){
        if(String.IsNullOrEmpty(value))return false;
        for(int i=0;i<value.Length;i++)if(value[i]<'0'||value[i]>'9')return false;
        return true;
    }
    internal static bool PasteGoToDigits(TextBox box,string pasted){
        if(box==null||pasted==null)return false;
        pasted=pasted.Trim();
        if(!OnlyDigits(pasted)||pasted.Length>10)return false;
        if(box.MaxLength>0&&box.Text.Length-box.SelectionLength+pasted.Length>box.MaxLength)return false;
        box.SelectedText=pasted;
        box.Select(box.SelectionStart+box.SelectionLength,0);
        return true;
    }
#if PROBES
    internal static Action<Window,TextBox,Button,TextBlock> GoToLineDialogHook=null;
#endif
    bool GoToLineDocumentMatches(DocumentTab expectedTab,SourceEditor expectedEditor,ICSharpCode.AvalonEdit.Document.TextDocument expectedDoc){
        return Object.ReferenceEquals(expectedTab,activeDocument)&&Object.ReferenceEquals(expectedEditor,source)&&source!=null&&Object.ReferenceEquals(expectedDoc,source.Document);
    }
    void ShowGoToLine(){
        if(source==null||source.Document==null||DocumentActionBlocked)return;
        DocumentTab expectedTab=activeDocument;
        SourceEditor expectedEditor=source;
        ICSharpCode.AvalonEdit.Document.TextDocument expectedDoc=source.Document;
        int lineCount=expectedDoc.LineCount;
        var window=new Window {Title=T("줄 번호로 이동"),Owner=this,Width=290,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,ShowInTaskbar=false};
        window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){window.Close();e.Handled=true;}};
        var panel=new StackPanel {Margin=new Thickness(18)};
        window.Resources.MergedDictionaries.Add(Resources);window.Content=panel;
        panel.Children.Add(new TextBlock {Text=T("줄 번호")+" (1–"+lineCount.ToString(CultureInfo.InvariantCulture)+")"});
        var box=new TextBox {Text=CaretLineNumber().ToString(CultureInfo.InvariantCulture),Margin=new Thickness(0,4,0,8),MaxLength=10};
        InputMethod.SetIsInputMethodEnabled(box,false);
        box.PreviewTextInput+=delegate(object sender,TextCompositionEventArgs e){if(!OnlyDigits(e.Text))e.Handled=true;};
        DataObject.AddPastingHandler(box,delegate(object sender,DataObjectPastingEventArgs e){
            string pasted=null;
            try{if(e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText))pasted=e.SourceDataObject.GetData(DataFormats.UnicodeText) as string;}catch(Exception){pasted=null;}
            e.CancelCommand();
            PasteGoToDigits(box,pasted);
        });
        panel.Children.Add(box);
        var message=new TextBlock {FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),Visibility=Visibility.Collapsed};
        message.SetResourceReference(TextBlock.ForegroundProperty,"Danger");
        panel.Children.Add(message);
        box.TextChanged+=delegate{message.Visibility=Visibility.Collapsed;};
        var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=new Button {Content=T("취소"),IsCancel=true,Padding=new Thickness(10,4,10,4),Margin=new Thickness(4,0,4,0)};
        cancel.Click+=delegate{window.Close();};actions.Children.Add(cancel);
        var go=new Button {Content=T("이동"),IsDefault=true,Padding=new Thickness(10,4,10,4),Margin=new Thickness(4,0,4,0)};
        actions.Children.Add(go);panel.Children.Add(actions);
        int chosen=0;
        go.Click+=delegate{
            string error;int value=ParseGoToLine(box.Text,expectedDoc.LineCount,out error);
            if(error==null&&GoToLineDocumentMatches(expectedTab,expectedEditor,expectedDoc)&&GoToLineHidden(value))error=T("이 줄은 지금 보기에서 숨겨져 있어 이동할 수 없습니다.");
            if(error!=null){message.Text=error;message.Visibility=Visibility.Visible;box.Focus();box.SelectAll();return;}
            chosen=value;window.DialogResult=true;
        };
#if PROBES
        if(Program.IsSelfTest&&GoToLineDialogHook!=null){
            window.ShowActivated=false;
            window.ShowInTaskbar=false;
            Action<Window,TextBox,Button,TextBlock> hook=GoToLineDialogHook;
            window.Loaded+=delegate{
                box.Focus();box.SelectAll();
                try{hook(window,box,go,message);}
                finally{if(window.IsVisible&&window.DialogResult==null)window.Close();}
            };
        }else
#endif
        {
            window.Loaded+=delegate{box.Focus();box.SelectAll();};
        }
        bool? result=RunModalDialog(delegate{return window.ShowDialog();},true);
        if(result==true){
            if(!DocumentActionBlocked&&GoToLineDocumentMatches(expectedTab,expectedEditor,expectedDoc))GoToLineNumber(chosen);
        }else if(source!=null){
            source.Focus();
        }
    }
}}
