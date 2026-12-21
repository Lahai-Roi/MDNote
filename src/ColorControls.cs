using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;
namespace MDNote {
public partial class MainWindow {
    Button colorMain,colorArrow;
    Color lastTextColor=Colors.Red;
    bool lastColorNone;
    readonly List<Border> colorSwatchFaces=new List<Border>();
    bool colorKeyboardMode;int colorKeyboardIndex;
    readonly Border colorSwatch=new Border {Height=2,VerticalAlignment=VerticalAlignment.Bottom,Background=Brushes.Red};
    internal static readonly string[] TextColorValues={"#000000","#4B5563","#9CA3AF","#FFFFFF","#FF0000","#F97316","#FACC15","#22C55E","#14B8A6","#06B6D4","#3B82F6","#2563EB","#7C3AED","#C026D3","#EC4899","#92400E","#7F1D1D","#9A3412","#854D0E","#14532D","#134E4A","#164E63","#1E3A8A","#581C87","#FECACA","#FED7AA","#FEF08A","#BBF7D0","#99F6E4","#A5F3FC","#BFDBFE","#DDD6FE"};
    readonly Popup colorPopup=new Popup {StaysOpen=false,AllowsTransparency=true,Placement=PlacementMode.Bottom};
    int? colorPopupClosedTick;
    void BuildColorControl(Panel group){
        var main=colorMain=new Button {Width=16,Focusable=false,ToolTip=T("마지막 글자색 적용")};
        main.Content=Ui.ColorGlyph(colorSwatch);main.Click+=delegate{if(lastColorNone)ClearTextColor();else SetTextColor(lastTextColor);};
        var arrow=colorArrow=new Button {Focusable=false,ToolTip=T("글자색 선택")};var split=colorHover=Ui.SplitButton(main,arrow,28);Ui.Dropdown(split,colorPopup);
        arrow.Click+=delegate{
            if(!CanRunFormatCommand)return;
            if(colorPopup.IsOpen){colorPopup.IsOpen=false;return;}
            if(SourceEditor.RecentTick(colorPopupClosedTick.HasValue,colorPopupClosedTick.GetValueOrDefault(),Environment.TickCount,200)){
                colorPopupClosedTick=null;return;
            }
            EnsureColorPopupBuilt();colorKeyboardMode=false;colorPopup.IsOpen=true;
        };
        colorPopup.Opened+=delegate{EnsureColorPopupBuilt();};
        colorPopup.Closed+=delegate{
            Point pointer=Mouse.GetPosition(arrow);
            colorPopupClosedTick=Mouse.LeftButton==MouseButtonState.Pressed&&new Rect(arrow.RenderSize).Contains(pointer)?(int?)Environment.TickCount:null;
            colorKeyboardMode=false;ClearColorKeyboardSelection();
        };
        group.Children.Add(split);
        PreviewKeyDown+=ColorPopupEscape;
    }
    void EnsureColorPopupBuilt(){
        if(colorPopup.Child!=null)return;
        var panel=new StackPanel {Margin=new Thickness(8)};panel.Children.Add(new TextBlock {Text=T("글자색"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(3,0,0,7)});
        var none=new Button {Content=T("색 없음 (기본색)"),HorizontalContentAlignment=HorizontalAlignment.Left,Focusable=false,Margin=new Thickness(0,0,0,5)};none.Click+=delegate{ChooseNoColor();};panel.Children.Add(none);
        var colors=new UniformGrid {Columns=8};panel.Children.Add(colors);
        foreach(string value in TextColorValues){var button=TextColorSwatchButton(value,null);colors.Children.Add(button);colorSwatchFaces.Add((Border)button.Content);}
        var custom=new Button {Content=T("다른 색…"),Margin=new Thickness(0,7,0,0),HorizontalContentAlignment=HorizontalAlignment.Left,Focusable=false};custom.Click+=delegate{colorPopup.IsOpen=false;ChooseCustomTextColor();};panel.Children.Add(custom);
        var surface=new Border {Child=panel,CornerRadius=new CornerRadius(5),BorderThickness=new Thickness(1)};surface.Resources.MergedDictionaries.Add(Resources);surface.SetResourceReference(Border.BackgroundProperty,"Paper");surface.SetResourceReference(Border.BorderBrushProperty,"Line");surface.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        Ui.ToolbarText(surface,FontFamily);TranslateTree(surface);
        colorPopup.Child=surface;
    }
    void ColorPopupEscape(object sender,KeyEventArgs e){
        if(e.Handled||!colorPopup.IsOpen)return;
        if(!LiveFormat){colorPopup.IsOpen=false;return;}
        Key key=SearchKey(e.Key,e.ImeProcessedKey);
        if(key==Key.Escape){bool keyboard=colorKeyboardMode;colorPopup.IsOpen=false;e.Handled=true;if(keyboard&&searchHost.Visibility!=Visibility.Visible&&source!=null)source.Focus();return;}
        if(!colorKeyboardMode||FieldOwnsFunctionKey(Keyboard.FocusedElement))return;
        int count=colorSwatchFaces.Count;
        if(count==0)return;
        int next=colorKeyboardIndex;
        if(key==Key.Left)next--;else if(key==Key.Right)next++;else if(key==Key.Up)next-=8;else if(key==Key.Down)next+=8;else if(key==Key.Home)next=0;else if(key==Key.End)next=count-1;else if(key==Key.Enter){ApplyColorKeyboardChoice();e.Handled=true;return;}else return;
        next=Math.Max(0,Math.Min(count-1,next));
        if(next!=colorKeyboardIndex){colorKeyboardIndex=next;ShowColorKeyboardSelection();}
        e.Handled=true;
    }
    void OpenColorPaletteFromKeyboard(){
        if(!CanRunFormatCommand)return;
        if(colorPopup.IsOpen){colorPopup.IsOpen=false;return;}
        EnsureColorPopupBuilt();
        colorKeyboardMode=true;colorKeyboardIndex=TextColorIndex(lastTextColor);colorPopup.IsOpen=true;ShowColorKeyboardSelection();
    }
    int TextColorIndex(Color color){
        for(int i=0;i<TextColorValues.Length;i++)if((Color)ColorConverter.ConvertFromString(TextColorValues[i])==color)return i;
        return 0;
    }
    Button TextColorSwatchButton(string value,Action afterPick){
        Color selected=(Color)ColorConverter.ConvertFromString(value);
        var face=new Border {Width=17,Height=17,Background=new SolidColorBrush(selected)};
        SetTextColorSwatchBorder(face,false);
        var button=new Button {Width=25,Height=25,Padding=new Thickness(3),Margin=new Thickness(0),Focusable=false,ToolTip=value,Content=face};
        button.Click+=delegate{ChooseTextColor(selected);if(afterPick!=null)afterPick();};
        return button;
    }
    static void SetTextColorSwatchBorder(Border face,bool selected){
        face.SetResourceReference(Border.BorderBrushProperty,selected?"Ink":"ButtonLine");
        face.BorderThickness=new Thickness(selected?2:0.5);
    }
    void ShowColorKeyboardSelection(){for(int i=0;i<colorSwatchFaces.Count;i++)SetTextColorSwatchBorder(colorSwatchFaces[i],i==colorKeyboardIndex);}
    void ClearColorKeyboardSelection(){foreach(Border face in colorSwatchFaces)SetTextColorSwatchBorder(face,false);}
    void ApplyColorKeyboardChoice(){
        if(colorKeyboardIndex<0||colorKeyboardIndex>=TextColorValues.Length)return;
        ChooseTextColor((Color)ColorConverter.ConvertFromString(TextColorValues[colorKeyboardIndex]));
        if(source!=null)source.Focus();
    }
    void RecordTextColorChoice(Color color){lastTextColor=color;lastColorNone=false;colorSwatch.Background=new SolidColorBrush(color);colorPopup.IsOpen=false;}
    void ChooseTextColor(Color color){if(!CanRunFormatCommand){colorPopup.IsOpen=false;return;}RecordTextColorChoice(color);SetTextColor(color);}
    void ChooseNoColor(){if(!CanRunFormatCommand){colorPopup.IsOpen=false;return;}lastColorNone=true;lastTextColor=Colors.Black;colorSwatch.SetResourceReference(Border.BackgroundProperty,"Ink");colorPopup.IsOpen=false;ClearTextColor();}
    internal void ChooseCustomTextColor(){
        if(DocumentActionBlocked)return;
        CommitCompositionForKeyboardCommand();
        if(!CanRunFormatCommand)return;
        LivePromptTarget initial=CaptureLivePromptTarget();
        RunAfterCompositionOrNow(delegate{
            if(!IsLivePromptTargetCurrent(initial,false))return;
            LivePromptTarget target=CaptureLivePromptTarget();
            if(target==null)return;
            using(var dialog=new Forms.ColorDialog()){
                dialog.Color=System.Drawing.Color.FromArgb(lastTextColor.R,lastTextColor.G,lastTextColor.B);
                Forms.DialogResult picked=RunModalDialog(delegate{return dialog.ShowDialog(new FormsDialogOwner(this));});
                if(fileOpenClosed||placementClosed)return;
                if(picked!=Forms.DialogResult.OK){
                    if(IsLivePromptTargetCurrent(target,false))source.Focus();
                    return;
                }
                if(!IsLivePromptTargetCurrent(target,true))return;
                Color chosen=Color.FromRgb(dialog.Color.R,dialog.Color.G,dialog.Color.B);
                RecordTextColorChoice(chosen);
                LiveColorOnTarget(target,chosen);
            }
        });
    }
    void UpdateEditCaption(){UpdateEditCaption(editButton);}
    void UpdateEditCaption(Button button){
        string caption=editing?T("수정 중"):T("수정");double widest=0;
        System.Windows.Automation.AutomationProperties.SetName(button,editing?T("수정 종료"):T("수정 시작"));
        button.MinWidth=0;
        foreach(string text in new[]{T("수정"),T("수정 중")}){
            button.Content=EditCaptionRow(text);
            button.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
            widest=Math.Max(widest,button.DesiredSize.Width);
        }
        button.Content=EditCaptionRow(caption);
        button.MinWidth=Math.Max(78,widest);
    }
    static StackPanel EditCaptionRow(string caption){
        var row=new StackPanel {Orientation=Orientation.Horizontal};
        row.Children.Add(Ui.GridIcon("edit"));
        TextOptions.SetTextFormattingMode(row,TextFormattingMode.Display);
        row.Children.Add(new TextBlock {Text=caption,Margin=new Thickness(4,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        return row;
    }
}
}
