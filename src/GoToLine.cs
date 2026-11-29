using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
    /* Ctrl+G / 편집 > 줄 번호로 이동…: the Notepad prompt. It works on the one SourceEditor every mode
       shares (basic, live, 원문, TXT and the read-only reading mode), so a line number means the
       same line the status line prints: the document line of the caret (TextGutter.LineColumn). */
    internal int CaretLineNumber(){
        textGutter.Editor=source;int line,column;textGutter.LineColumn(source.CaretIndex,out line,out column);return line;
    }
    /* The prompt's answer for one typed text: the line number (1..lineCount), or 0 with the message the
       dialog shows. An empty box, a zero and an overflowing number are all "no such line". */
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
    /* Puts the caret at the start of the line and clears the selection. The reveal is the one the
       outline and anchor jumps use (JumpLiveAnchor: caret to view, focus, typewriter centring), plus the
       long-line window reveal the search uses, so a line inside a folded >16K line still lands on real
       text. A caret that lands in a folded math or mermaid block is the caret logic's own business. */
    internal bool GoToLineNumber(int line){
        if(source==null||source.Document==null)return false;
        var document=source.Document;
        if(line<1||line>document.LineCount)return false;
        var target=document.GetLineByNumber(line);
        if(!PlainText&&livePreview!=null&&livePreview.IsHiddenCaretRow(target))return false;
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
    /* A line the basic view keeps hidden (a closed fence opener, a YAML delimiter, a folded block)
       cannot take the caret; the prompt says so instead of closing as if the jump worked (Sol N6). */
    internal bool GoToLineHidden(int line){
        if(PlainText||livePreview==null||source==null||source.Document==null)return false;
        if(line<1||line>source.Document.LineCount)return false;
        var target=source.Document.GetLineByNumber(line);
        return livePreview.IsHiddenCaretRow(target)||livePreview.IsCollapsedLine(target);
    }
    static bool OnlyDigits(string value){
        if(String.IsNullOrEmpty(value))return false;
        for(int i=0;i<value.Length;i++)if(value[i]<'0'||value[i]>'9')return false;
        return true;
    }
    /* The prompt's paste: the text trimmed, and only when it is all digits and still fits MaxLength after it replaces the selection, written over the selection with the caret after it. Anything else is dropped. Returns whether the box took it. */
    internal static bool PasteGoToDigits(TextBox box,string pasted){
        if(box==null||pasted==null)return false;
        pasted=pasted.Trim();
        if(!OnlyDigits(pasted)||pasted.Length>10)return false;
        if(box.MaxLength>0&&box.Text.Length-box.SelectionLength+pasted.Length>box.MaxLength)return false;
        box.SelectedText=pasted;
        box.Select(box.SelectionStart+box.SelectionLength,0);
        return true;
    }
    internal static Action<Window,TextBox,Button,TextBlock> GoToLineDialogHook=null;
    bool GoToLineDocumentMatches(DocumentTab expectedTab,SourceEditor expectedEditor,ICSharpCode.AvalonEdit.Document.TextDocument expectedDoc){
        return Object.ReferenceEquals(expectedTab,activeDocument)&&Object.ReferenceEquals(expectedEditor,source)&&source!=null&&Object.ReferenceEquals(expectedDoc,source.Document);
    }
    void ShowGoToLine(){
        if(source==null||source.Document==null||documentOperationBusy)return;
        DocumentTab expectedTab=activeDocument;
        SourceEditor expectedEditor=source;
        ICSharpCode.AvalonEdit.Document.TextDocument expectedDoc=source.Document;
        int lineCount=expectedDoc.LineCount;
        var window=new Window {Title=T("줄 번호로 이동"),Owner=this,Width=290,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,ShowInTaskbar=false};
        /* Esc and 취소 close the prompt like the table prompt and leave the caret where it was. */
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
            /* The box never takes the raw clipboard text: spaces around the number would be pasted as typed or eat the 10-character limit, so the paste is always cancelled and the validated, trimmed digits are written over the selection instead. */
            e.CancelCommand();
            PasteGoToDigits(box,pasted);
        });
        panel.Children.Add(box);
        var message=new TextBlock {Foreground=new SolidColorBrush(Color.FromRgb(0xE0,0x5A,0x5A)),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),Visibility=Visibility.Collapsed};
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
        if(Program.IsSelfTest&&GoToLineDialogHook!=null){
            window.ShowActivated=false;
            window.ShowInTaskbar=false;
            Action<Window,TextBox,Button,TextBlock> hook=GoToLineDialogHook;
            window.Loaded+=delegate{
                box.Focus();box.SelectAll();
                try{hook(window,box,go,message);}
                finally{if(window.IsVisible&&window.DialogResult==null)window.Close();}
            };
        }else{
            window.Loaded+=delegate{box.Focus();box.SelectAll();};
        }
        bool? result=RunModalDialog(delegate{return window.ShowDialog();},true);
        if(result==true){
            if(GoToLineDocumentMatches(expectedTab,expectedEditor,expectedDoc))GoToLineNumber(chosen);
        }else if(source!=null){
            source.Focus();
        }
    }
}}
