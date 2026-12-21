using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
namespace MDNote {public partial class MainWindow {
    internal string TaskTooltip(){return T("체크/해제 | 저장 필요");}
    internal bool SelectAllUsesCodeBlocks{get{return !PlainText;}}
    void UpdateCodeAvailability(){bool enabled=LiveFormat;foreach(Control c in new Control[]{boldButton,italicButton,strikeButton,underlineButton,codeButton,headingButton,headingChevron,listButton,listChevron,taskButton,sizes,colorMain,colorArrow,blockButton,quoteButton,ruleButton,tableButton})c.IsEnabled=enabled;Active(blockButton,false);UpdateTableCommandAvailability(true);}
    void ToggleCodeBlock(){LiveCodeBlock();}
    void ToggleTaskList(){LiveList(ListKind.Task);}
    void ToggleCurrentCheck(){LiveCheck();}
    void ShowCustomTable(){
        if(DocumentActionBlocked)return;
        CommitCompositionForKeyboardCommand();
        if(!CanRunFormatCommand)return;
        LivePromptTarget initial=CaptureLivePromptTarget();
        RunAfterCompositionOrNow(delegate{
            if(!IsLivePromptTargetCurrent(initial,false))return;
            var window=new Window {Title=T("표 삽입"),Owner=this,Width=290,Height=255,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,ShowInTaskbar=false};window.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape){window.Close();e.Handled=true;}};var panel=new StackPanel {Margin=new Thickness(18)};window.Resources.MergedDictionaries.Add(Resources);window.Content=panel;panel.Children.Add(new TextBlock {Text=T("열")+" (1–50)"});var columns=new TextBox {Text="3",Margin=new Thickness(0,4,0,10)};InputMethod.SetIsInputMethodEnabled(columns,false);panel.Children.Add(columns);panel.Children.Add(new TextBlock {Text=T("행")+" (1–200)"});var rows=new TextBox {Text="3",Margin=new Thickness(0,4,0,12)};InputMethod.SetIsInputMethodEnabled(rows,false);panel.Children.Add(rows);var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var cancel=new Button {Content=T("취소"),IsCancel=true,Padding=new Thickness(10,4,10,4),Margin=new Thickness(4,0,4,0)};cancel.Click+=delegate{window.Close();};actions.Children.Add(cancel);var button=new Button {Content=T("삽입"),IsDefault=true,Padding=new Thickness(10,4,10,4),Margin=new Thickness(4,0,4,0)};actions.Children.Add(button);panel.Children.Add(actions);int c=0,r=0;button.Click+=delegate{if(!Int32.TryParse(columns.Text,out c)||!Int32.TryParse(rows.Text,out r)||c<1||c>50||r<1||r>200){MessageBox.Show(window,T("열은 1~50, 행은 1~200 사이로 입력해 주세요."),"MDNote");return;}window.DialogResult=true;};window.Loaded+=delegate{columns.Focus();columns.SelectAll();};
            LivePromptTarget target=CaptureLivePromptTarget();
            if(target==null)return;
            bool picked=RunModalDialog(delegate{return window.ShowDialog()==true;});
            if(!picked){if(IsLivePromptTargetCurrent(target,false))source.Focus();return;}
            if(c<1||c>50||r<1||r>200)return;
            LiveTableOnTarget(target,c,r);
        });
    }
    void SetupTableLevelKeys(){SetupTableKeys(source);}
    void SetupTableKeys(SourceEditor live){
        if(live==null)return;
        var bindings=live.TextArea.CommandBindings;
        for(int i=bindings.Count-1;i>=0;i--){
            var command=bindings[i].Command as RoutedCommand;
            if(command!=null&&command.OwnerType.Name=="AvalonEditCommands"&&
               (command.Name=="DeleteLine"||command.Name=="IndentSelection"||command.Name=="ToggleOverstrike"))bindings.RemoveAt(i);
        }
    }
    internal void ForgetTableKeySource(SourceEditor editor){
        if(editor==null)return;
        if(Object.ReferenceEquals(tableLevelSource,editor))UnhookTableLevelEdits();
        var document=editor.Document;
        if(document!=null){
            if(Object.ReferenceEquals(tableLevelDocument,document)){tableLevelDocument=null;tableLevelValid=false;tableLevelFirstText=null;}
            if(Object.ReferenceEquals(liveAlignDocument,document)){liveAlignDocument=null;liveAlignColumns=null;liveAlignDirty=false;liveTableFirst=0;}
        }
    }
    void RunTableLevelShortcut(bool indent){TableLevel(indent);source.Focus();}
#if PROBES
    internal void TableLevelKeyProbe(bool indent){if(LiveFormat)TableLevel(indent);}
    internal bool TableKeysHooked {get{return source!=null&&area.Children.Contains(source);}}
    internal bool RaiseTableLevelKeyProbe(bool indent){
        if(!TableKeysHooked)return false;
        Key key=indent?Key.OemCloseBrackets:Key.OemOpenBrackets;
        ModifierKeys? previous=ShortcutModifiersProbe;
        try{
            ShortcutModifiersProbe=ModifierKeys.Control;
            KeyEventArgs args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),0,key);
            args.RoutedEvent=Keyboard.PreviewKeyDownEvent;
            source.TextArea.RaiseEvent(args);
            return args.Handled;
        }finally{ShortcutModifiersProbe=previous;}
    }
#endif
    bool StoreGuardLive(){return RichCompositionLive||CompositionOwnsStore();}
    static string ParagraphBody(InlineCollection inlines){var value=new System.Text.StringBuilder();foreach(Inline inline in inlines){var run=inline as Run;if(run!=null)value.Append(run.Text);else if(inline is Span)value.Append(ParagraphBody(((Span)inline).Inlines));else if(inline is LineBreak)value.Append("\n");}return value.ToString();}
}}
