using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MDNote {
    internal sealed class ShortcutDialog : Window {
        sealed class Row {
            internal ShortcutDialog Owner;
            internal ShortcutCommand Command;
            internal string Label;
            internal ShortcutBinding Binding;
            internal bool Initialized;
            internal string Primary,Secondary,PrimaryId,SecondaryId;
            internal Grid Panel;
            internal Border Host, Separator;
            internal TextBlock Name;
            internal Button Reset;
            internal Border[] Fields,FixedLocks;
            internal Button[] KeyButtons,Clear;
            internal TextBlock[] FixedKeys;
            internal Button[] Keys {get{if(Panel==null)Owner.BuildRow(this);return KeyButtons;}}
        }
        sealed class RowHost : Border {
            internal Row Row;
            protected override Size MeasureOverride(Size constraint){
                if(Row.Panel==null)Row.Owner.BuildRow(Row);
                return base.MeasureOverride(constraint);
            }
        }
        sealed class GroupRows {
            internal ShortcutGroup Group;
            internal StackPanel Panel, RowsPanel;
            internal Button HeaderButton;
            internal TextBlock Summary;
            internal Border HeaderSeparator, Separator;
            internal System.Windows.Shapes.Path Chevron;
            internal string Label;
            internal int ModifiedCount;
            internal int SummaryCount=-1;
            internal bool SummarySearch;
            internal bool UserExpanded;
            internal bool? SearchExpanded;
            internal readonly List<Row> Rows=new List<Row>();
        }

        const double SlotGap=8, LockIconSize=12, ChevronSize=16, ResetButtonSize=22, ActionColumn=ResetButtonSize, RowSidePad=8, KeyInset=8, CategorySize=15, CaptionSize=12;
        const string EmptySlotMark="—";
        static readonly Geometry LockShackleGlyph=Geometry.Parse("M 3.25,6 L 3.25,3.375 A 2.75,2.75 0 0 1 8.75,3.375 L 8.75,6");
        static readonly Geometry LockBodyGlyph=Geometry.Parse("M 2.5,6 L 9.5,6 Q 11,6 11,7.5 L 11,10.5 Q 11,12 9.5,12 L 2.5,12 Q 1,12 1,10.5 L 1,7.5 Q 1,6 2.5,6 Z");
        static readonly Geometry ChevronCollapsedGlyph=Geometry.Parse("M 5.25,2.5 L 10.75,8 L 5.25,13.5");
        static readonly Geometry ChevronExpandedGlyph=Geometry.Parse("M 2.5,5.25 L 8,10.75 L 13.5,5.25");

        readonly Func<string,string> translate;
        readonly Func<Func<bool?>,bool?> runModal;
        readonly List<GroupRows> groups=new List<GroupRows>();
        readonly HashSet<Key> systemKeyUps=new HashSet<Key>();
        readonly bool dark;
        readonly double keyIconOffset, categoryIconOffset;
        [ThreadStatic] static FontFamily measuredFont;
        [ThreadStatic] static string measuredCategory;
        [ThreadStatic] static double measuredKeyOffset,measuredCategoryOffset;
        [ThreadStatic] static ControlTemplate dialogButtonTemplate,primaryButtonTemplate,keyAreaTemplate,resetButtonTemplate,categoryHeaderTemplate,scrollTemplate;
        [ThreadStatic] static Dictionary<double,ControlTemplate> clearTemplates;
        readonly ControlTemplate clearButtonTemplate;
        ContextMenu slotMenu;
        GroupRows lastVisibleGroup;
        readonly TextBox search;
        readonly TextBlock status, emptySearch;
        readonly Border statusPanel;
        readonly Button cancel,ok;
        ShortcutProfile working;
        Row recording,hotRow,selectedRow;
        string translateNone="—";
        int recordingSlot;
        ChordCapture capture;

        internal struct ChordCapture {
            Key mainKey;
            internal ModifierKeys Modifiers {get;private set;}
            internal bool Rejected {get;private set;}
            bool canExtend, producesText;

            internal void KeyDown(Key key,ModifierKeys held,Func<Key,ModifierKeys,bool> ctrlAltProducesText=null){
                ModifierKeys single=ShortcutGesture.ModifierOf(key),physical=held|single;
                if((physical&ModifierKeys.Windows)!=0){Rejected=true;canExtend=false;return;}
                physical&=ShortcutGesture.SupportedModifiers;
                if(single!=ModifierKeys.None){
                    if(mainKey==Key.None||canExtend&&(physical&Modifiers)==Modifiers){
                        if(mainKey!=Key.None&&physical!=Modifiers)producesText=ctrlAltProducesText!=null&&ctrlAltProducesText(mainKey,physical);
                        Modifiers=physical;
                    }
                    return;
                }
                Modifiers=physical;
                ShortcutGesture gesture;
                Rejected=!ShortcutGesture.TryCreate(Modifiers,key,out gesture);
                mainKey=Rejected?Key.None:key;
                producesText=!Rejected&&ctrlAltProducesText!=null&&ctrlAltProducesText(key,Modifiers);
                canExtend=!Rejected;
            }
            internal void ModifierUp(ModifierKeys held){
                if(mainKey==Key.None)Modifiers=held&ShortcutGesture.SupportedModifiers;
                else if((held&Modifiers)!=Modifiers)canExtend=false;
            }
            internal bool HasInput {get{return mainKey!=Key.None||Modifiers!=ModifierKeys.None||Rejected;}}
            internal bool TryGetGesture(out ShortcutGesture gesture){return ShortcutGesture.TryCreate(Modifiers,mainKey,out gesture);}
            internal bool TryGetAssignable(out ShortcutGesture gesture){return TryGetGesture(out gesture)&&!Rejected&&!producesText&&gesture.IsAssignable;}
            internal bool Confirms(Key key,ModifierKeys held){
                ShortcutGesture gesture;return key==Key.Return&&held==ModifierKeys.None&&TryGetAssignable(out gesture);
            }
        }

        internal static ShortcutProfile Show(Window owner,Rect workArea,Func<string,string> translate,
            Func<Func<bool?>,bool?> runModal,ShortcutProfile initial,bool dark){
            if(owner==null)throw new ArgumentNullException("owner");
            if(runModal==null)throw new ArgumentNullException("runModal");
            var dialog=new ShortcutDialog(owner,workArea,translate,runModal,initial??ShortcutStore.Defaults,dark);
            return runModal(delegate{return dialog.ShowDialog();})==true?dialog.working:null;
        }
        ShortcutDialog(Window owner,Rect workArea,Func<string,string> translate,Func<Func<bool?>,bool?> runModal,ShortcutProfile initial,bool dark){
            this.translate=translate;this.runModal=runModal;working=initial;this.dark=dark;translateNone=T("없음");
            if(workArea.IsEmpty||workArea.Width<=0||workArea.Height<=0)workArea=SystemParameters.WorkArea;
            Owner=owner;Title=T("단축키");ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.CenterOwner;
            Width=Math.Min(760,Math.Max(1,workArea.Width-24));Height=Math.Min(630,Math.Max(1,workArea.Height-36));
            MinWidth=Math.Min(640,Width);MinHeight=Math.Min(360,Height);MaxWidth=workArea.Width;MaxHeight=workArea.Height;
            Resources.MergedDictionaries.Add(owner.Resources);
            SetResourceReference(BackgroundProperty,"Paper");
            SetResourceReference(ForegroundProperty,"Ink");
            SetResourceReference(FontFamilyProperty,"ChromeFont");
            ApplyChromeFontStyles();
            FontSize=Ui.LabelSize;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this,ClearTypeHint.Enabled);
            var chromeFont=TryFindResource("ChromeFont") as FontFamily??Ui.LabelFamily;
            string sample=T("파일")+T("편집");
            bool fontChanged=!Object.Equals(chromeFont,measuredFont);
            if(fontChanged)measuredKeyOffset=OpticalTextCenterOffset(chromeFont,Ui.LabelSize,FontWeights.Normal,"AF");
            if(fontChanged||measuredCategory!=sample){
                measuredCategoryOffset=OpticalTextCenterOffset(chromeFont,CategorySize,FontWeights.Bold,sample);
                measuredFont=chromeFont;measuredCategory=sample;
            }
            keyIconOffset=measuredKeyOffset;categoryIconOffset=measuredCategoryOffset;
            if(dialogButtonTemplate==null)dialogButtonTemplate=BuildDialogButtonTemplate();
            if(primaryButtonTemplate==null)primaryButtonTemplate=BuildPrimaryButtonTemplate();
            if(keyAreaTemplate==null)keyAreaTemplate=BuildKeyAreaTemplate();
            if(clearTemplates==null)clearTemplates=new Dictionary<double,ControlTemplate>();
            ControlTemplate clear;
            if(!clearTemplates.TryGetValue(keyIconOffset,out clear))clearTemplates[keyIconOffset]=clear=BuildClearButtonTemplate(keyIconOffset);
            clearButtonTemplate=clear;
            if(resetButtonTemplate==null)resetButtonTemplate=BuildResetButtonTemplate();
            if(categoryHeaderTemplate==null)categoryHeaderTemplate=BuildCategoryHeaderTemplate();
            if(scrollTemplate==null)scrollTemplate=BuildOverlayScrollViewerTemplate();

            var panel=new DockPanel {Margin=new Thickness(16,16,0,16)};
            panel.SetResourceReference(TextElement.FontFamilyProperty,"ChromeFont");
            Content=panel;
            var searchRow=new DockPanel {Margin=new Thickness(0,0,16,12)};
            var searchLabel=new Label {Content=T("단축키 찾기"),FontSize=Ui.LabelSize,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(0,0,8,0)};
            searchLabel.SetResourceReference(Control.ForegroundProperty,"Ink");
            search=new TextBox {Height=28,FontSize=Ui.LabelSize,VerticalContentAlignment=VerticalAlignment.Center};
            search.SetResourceReference(Control.BorderBrushProperty,"ButtonLine");
            searchLabel.Target=search;
            AutomationProperties.SetName(search,T("단축키 찾기"));
            var placeholder=new TextBlock {Text=T("기능 이름 또는 단축키 검색…"),Margin=new Thickness(12,0,8,0),FontSize=Ui.LabelSize,VerticalAlignment=VerticalAlignment.Center,
                TextTrimming=TextTrimming.CharacterEllipsis,IsHitTestVisible=false};
            placeholder.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");
            var searchBox=new Grid();searchBox.Children.Add(search);searchBox.Children.Add(placeholder);
            searchRow.Children.Add(searchLabel);searchRow.Children.Add(searchBox);
            DockPanel.SetDock(searchRow,Dock.Top);panel.Children.Add(searchRow);

            var footer=new Grid {Margin=new Thickness(0,16,16,0)};
            footer.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            footer.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            var transfer=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};footer.Children.Add(transfer);
            AddFooterButton(transfer,T("내보내기…"),Export,new Thickness(0,0,8,0));
            AddFooterButton(transfer,T("불러오기…"),Import,new Thickness(0,0,8,0));
            AddFooterButton(transfer,T("기본값으로"),delegate{working=working.WithKnownBindings(ShortcutStore.Defaults);SetStatus("");UpdateRows();},new Thickness(0));
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
            Grid.SetColumn(actions,1);footer.Children.Add(actions);
            cancel=AddFooterButton(actions,T("취소"),null,new Thickness(0,0,8,0));cancel.IsCancel=true;
            ok=AddPrimaryButton(actions,T("확인"),Accept,new Thickness(0));
            ok.IsDefault=true;
            DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);

            status=new TextBlock {TextWrapping=TextWrapping.Wrap,FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal};
            status.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
            statusPanel=new Border {Child=status,Visibility=Visibility.Collapsed,CornerRadius=new CornerRadius(4),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,8,16,0)};
            statusPanel.SetResourceReference(Border.BackgroundProperty,"Ribbon");
            DockPanel.SetDock(statusPanel,Dock.Bottom);panel.Children.Add(statusPanel);

            var listLine=new Border {Height=1,Margin=new Thickness(0,0,16,0),IsHitTestVisible=false};
            listLine.SetResourceReference(Border.BackgroundProperty,"Line");
            DockPanel.SetDock(listLine,Dock.Bottom);panel.Children.Add(listLine);

            var header=BuildHeader();header.Margin=new Thickness(0,0,16,0);DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
            var rows=new StackPanel();
            emptySearch=new TextBlock {Text=T("일치하는 단축키가 없습니다."),FontSize=CaptionSize,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,24,0,0),Visibility=Visibility.Collapsed};
            emptySearch.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            var scroll=new ScrollViewer {Content=rows,Padding=new Thickness(0,0,16,0),Template=scrollTemplate,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            panel.Children.Add(scroll);
            BuildRows(rows);rows.Children.Add(emptySearch);UpdateRows();
            search.TextChanged+=delegate{
                placeholder.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
                foreach(var group in groups)group.SearchExpanded=null;
                FilterRows();
            };
            AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler(CaptureDown),true);
            AddHandler(Keyboard.PreviewKeyUpEvent,new KeyEventHandler(CaptureUp),true);
            PreviewTextInput+=delegate(object sender,TextCompositionEventArgs e){if(recording!=null)e.Handled=true;};
            PreviewMouseDown+=delegate{
                if(recording!=null&&!ok.IsMouseOver&&!recording.Fields[recordingSlot].IsMouseOver)FinishRecording(!cancel.IsMouseOver);
            };
            Loaded+=delegate{
                Left=Math.Max(workArea.Left,Math.Min(Left,workArea.Right-ActualWidth));
                Top=Math.Max(workArea.Top,Math.Min(Top,workArea.Bottom-ActualHeight));search.Focus();
            };
        }
        string T(string key){return translate==null?key:translate(key);}
        void ApplyChromeFontStyles(){
            var textBlockStyle=new Style(typeof(TextBlock));
            textBlockStyle.Setters.Add(new Setter(TextBlock.FontFamilyProperty,new DynamicResourceExtension("ChromeFont")));
            Resources[typeof(TextBlock)]=textBlockStyle;
            foreach(Type type in new Type[]{typeof(Button),typeof(Label),typeof(TextBox),typeof(ToolTip),typeof(ContextMenu)}){
                var style=new Style(type,TryFindResource(type) as Style);
                style.Setters.Add(new Setter(Control.FontFamilyProperty,new DynamicResourceExtension("ChromeFont")));
                Resources[type]=style;
            }
        }
        static double OpticalTextCenterOffset(FontFamily font,double fontSize,FontWeight weight,string sample){
            if(font==null)font=Ui.LabelFamily;
            var typeface=new Typeface(font,FontStyles.Normal,weight,FontStretches.Normal);
            var formatted=new FormattedText(sample,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,typeface,fontSize,Brushes.Black,null,TextFormattingMode.Display,1.0);
            Rect ink=formatted.BuildGeometry(new Point(0,0)).Bounds;
            if(ink.IsEmpty||formatted.Height<=0)return 0;
            return (ink.Top+ink.Height/2.0)-(formatted.Height/2.0);
        }
        static ControlTemplate ParseTemplate(string xaml){return (ControlTemplate)XamlReader.Parse(xaml);}
        static ControlTemplate BuildDialogButtonTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='6' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='True'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildPrimaryButtonTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='6' Background='{DynamicResource Accent}' BorderBrush='{DynamicResource Accent}' BorderThickness='1' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='True'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryHover}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource PrimaryHover}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryPressed}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource PrimaryPressed}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Ink}'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildKeyAreaTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border Background='Transparent' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
 </Border>
</ControlTemplate>");
        }
        static ControlTemplate BuildClearButtonTemplate(double offsetY){
            string stroke=Ui.IconLine.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string shift=offsetY.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='3' Background='Transparent' BorderBrush='Transparent' BorderThickness='1'>
  <Path x:Name='Glyph' Data='M 1,1 L 7,7 M 7,1 L 1,7' Width='8' Height='8' Stroke='{DynamicResource SearchMuted}' StrokeThickness='"+stroke+@"' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' HorizontalAlignment='Center' VerticalAlignment='Center' RenderTransformOrigin='0.5,0.5' SnapsToDevicePixels='False'>
   <Path.RenderTransform><TranslateTransform Y='"+shift+@"'/></Path.RenderTransform>
  </Path>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/><Setter TargetName='Glyph' Property='RenderTransform'><Setter.Value><TransformGroup><ScaleTransform ScaleX='1.15' ScaleY='1.15'/><TranslateTransform Y='"+shift+@"'/></TransformGroup></Setter.Value></Setter></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/><Setter TargetName='Glyph' Property='RenderTransform'><Setter.Value><TranslateTransform Y='"+shift+@"'/></Setter.Value></Setter></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildResetButtonTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='4' Background='Transparent' BorderBrush='Transparent' BorderThickness='1'>
  <Path x:Name='Glyph' Data='M 1.75,7 A 5.25,5.25 0 1 0 3.5,3.1 L 1.75,4.67 M 1.75,1.75 V 4.67 H 4.67' Width='14' Height='14' Stroke='{DynamicResource Muted}' StrokeThickness='1.25' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' HorizontalAlignment='Center' VerticalAlignment='Center' RenderTransformOrigin='0.5,0.5' SnapsToDevicePixels='False'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/><Setter TargetName='Glyph' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='1.12' ScaleY='1.12'/></Setter.Value></Setter></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/><Setter TargetName='Glyph' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='1' ScaleY='1'/></Setter.Value></Setter></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter TargetName='Glyph' Property='Stroke' Value='{DynamicResource Ink}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildOverlayScrollViewerTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollViewer'>
 <Grid Background='Transparent'>
  <ScrollContentPresenter x:Name='PART_ScrollContentPresenter' CanContentScroll='{TemplateBinding CanContentScroll}' Content='{TemplateBinding Content}' ContentTemplate='{TemplateBinding ContentTemplate}' Margin='{TemplateBinding Padding}'/>
  <ScrollBar x:Name='PART_VerticalScrollBar' Orientation='Vertical' HorizontalAlignment='Right' Value='{Binding VerticalOffset, Mode=OneWay, RelativeSource={RelativeSource TemplatedParent}}' Maximum='{TemplateBinding ScrollableHeight}' ViewportSize='{TemplateBinding ViewportHeight}' Visibility='{TemplateBinding ComputedVerticalScrollBarVisibility}'/>
 </Grid>
</ControlTemplate>");
        }
        static ControlTemplate BuildCategoryHeaderTemplate(){
            return ParseTemplate(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='0' Background='{DynamicResource Ribbon}' BorderBrush='{DynamicResource Ribbon}' BorderThickness='1' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Hover}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource ActiveFill}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        Button AddFooterButton(Panel parent,string caption,Action action,Thickness margin){
            var button=new Button {Content=caption,Height=28,MinWidth=72,FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,Padding=new Thickness(12,0,12,0),Margin=margin,
                Template=dialogButtonTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand,BorderThickness=new Thickness(1)};
            button.SetResourceReference(Control.BackgroundProperty,"Paper");
            button.SetResourceReference(Control.BorderBrushProperty,"ButtonLine");
            button.SetResourceReference(Control.ForegroundProperty,"Ink");
            parent.Children.Add(button);if(action!=null)button.Click+=delegate{action();};return button;
        }
        Button AddPrimaryButton(Panel parent,string caption,Action action,Thickness margin){
            var button=new Button {Content=caption,Height=28,MinWidth=72,FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,Padding=new Thickness(12,0,12,0),Margin=margin,
                Template=primaryButtonTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand};
            button.SetResourceReference(Control.ForegroundProperty,"PrimaryInk");
            parent.Children.Add(button);if(action!=null)button.Click+=delegate{action();};return button;
        }
        static Grid Columns(){
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1.4,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(ActionColumn)});
            return grid;
        }
        void FillKeyRuns(TextBlock target,string display,bool fixedKey){
            target.Inlines.Clear();
            if(String.IsNullOrEmpty(display))return;
            bool trailing=display=="+"||display.EndsWith("++",StringComparison.Ordinal),first=true;
            for(int start=0;start<display.Length;){
                int end=display.IndexOf('+',start);
                if(end<0||trailing&&start==display.Length-1)end=display.Length;
                if(end==start){start++;continue;}
                if(!first){
                    var plus=new Run(" + ") {FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal};
                    plus.SetResourceReference(Run.ForegroundProperty,fixedKey?"SearchMuted":"Muted");
                    target.Inlines.Add(plus);
                }
                var token=new Run(display.Substring(start,end-start)) {FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal};
                token.SetResourceReference(Run.ForegroundProperty,fixedKey?"SearchMuted":"Ink");
                target.Inlines.Add(token);
                first=false;start=end+1;
            }
        }
        TextBlock KeyText(string display){
            var text=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            if(String.IsNullOrEmpty(display)||display=="+"||display.IndexOf('+')<0){
                bool empty=String.IsNullOrEmpty(display);
                text.Text=empty?EmptySlotMark:display;
                text.FontSize=Ui.LabelSize;text.FontWeight=FontWeights.Normal;
                text.SetResourceReference(TextBlock.ForegroundProperty,empty?"SearchMuted":"Ink");
                return text;
            }
            FillKeyRuns(text,display,false);
            return text;
        }
        static TextBlock RecordingText(string caption){
            var text=new TextBlock {Text=caption,FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            text.SetResourceReference(TextBlock.ForegroundProperty,"SearchMuted");
            return text;
        }
        static TextBlock ColumnText(Grid grid,int column,string label){
            var text=new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,8,0)};
            Grid.SetColumn(text,column);grid.Children.Add(text);return text;
        }
        Border BuildHeader(){
            var header=Columns();
            ColumnText(header,0,T("기능"));
            ColumnText(header,1,T("주 단축키")).Margin=new Thickness(KeyInset,0,SlotGap,0);
            ColumnText(header,2,T("보조 단축키")).Margin=new Thickness(KeyInset,0,SlotGap,0);
            foreach(TextBlock text in header.Children){text.FontSize=CaptionSize;text.FontWeight=FontWeights.Normal;text.SetResourceReference(TextBlock.ForegroundProperty,"Muted");}
            var headerLine=new Border {Child=header,Height=24,Padding=new Thickness(RowSidePad,0,RowSidePad,0),BorderThickness=new Thickness(0,0,0,1)};
            headerLine.SetResourceReference(Border.BorderBrushProperty,"Line");return headerLine;
        }
        UIElement BuildLockIcon(){
            var canvas=new Canvas {Width=LockIconSize,Height=LockIconSize,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                RenderTransform=new TranslateTransform(0,keyIconOffset),Opacity=0.89};
            var shackle=new System.Windows.Shapes.Path {Data=LockShackleGlyph,StrokeThickness=Ui.IconLine,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,SnapsToDevicePixels=false};
            shackle.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"SearchMuted");
            var body=new System.Windows.Shapes.Path {Data=LockBodyGlyph,SnapsToDevicePixels=false};
            body.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"SearchMuted");
            canvas.Children.Add(shackle);canvas.Children.Add(body);
            return canvas;
        }
        void BuildRows(Panel parent){
            GroupRows group=null;ShortcutGroup? last=null;
            foreach(var command in ShortcutCatalog.Commands){
                if(last!=command.Group){
                    last=command.Group;string label=T(ShortcutCatalog.GroupLabel(command.Group));
                    var headerGrid=Columns();
                    var heading=new TextBlock {Text=label,FontSize=CategorySize,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center,
                        TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,SlotGap,0)};
                    heading.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
                    Grid.SetColumn(heading,0);headerGrid.Children.Add(heading);
                    var summary=new TextBlock {FontSize=CaptionSize,FontWeight=FontWeights.Normal,HorizontalAlignment=HorizontalAlignment.Right,
                        VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,SlotGap,0)};
                    summary.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                    Grid.SetColumn(summary,1);Grid.SetColumnSpan(summary,2);headerGrid.Children.Add(summary);
                    var chevron=new System.Windows.Shapes.Path {Data=ChevronCollapsedGlyph,Width=ChevronSize,Height=ChevronSize,StrokeThickness=Ui.IconLine,
                        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                        RenderTransform=new TranslateTransform(0,categoryIconOffset),SnapsToDevicePixels=false};
                    chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Muted");
                    Grid.SetColumn(chevron,3);headerGrid.Children.Add(chevron);
                    var headerButton=new Button {Content=headerGrid,Height=32,Padding=new Thickness(RowSidePad-1,0,RowSidePad-1,0),
                        HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                        VerticalContentAlignment=VerticalAlignment.Stretch,Template=categoryHeaderTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand};
                    AutomationProperties.SetName(headerButton,label);
                    var headerSeparator=new Border {Height=1,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
                    headerSeparator.SetResourceReference(Border.BackgroundProperty,"ButtonLine");
                    var rowsPanel=new StackPanel {Visibility=Visibility.Collapsed};
                    var groupSeparator=new Border {Height=1,IsHitTestVisible=false};
                    groupSeparator.SetResourceReference(Border.BackgroundProperty,"Line");
                    var currentGroup=new GroupRows {Group=command.Group,Panel=new StackPanel(),RowsPanel=rowsPanel,HeaderButton=headerButton,HeaderSeparator=headerSeparator,Summary=summary,Separator=groupSeparator,Chevron=chevron,Label=label};
                    headerButton.Click+=delegate{ToggleGroup(currentGroup);};
                    group=currentGroup;groups.Add(group);parent.Children.Add(group.Panel);
                    group.Panel.Children.Add(headerButton);group.Panel.Children.Add(headerSeparator);group.Panel.Children.Add(rowsPanel);group.Panel.Children.Add(groupSeparator);
                }
                var row=new Row {Owner=this,Command=command,Label=T(command.LabelKey)};
                row.Host=new RowHost {Row=row,Height=32,CornerRadius=new CornerRadius(4),Padding=new Thickness(RowSidePad,0,RowSidePad,0),Background=Brushes.Transparent};
                row.Separator=new Border {Height=1,IsHitTestVisible=false};
                row.Separator.SetResourceReference(Border.BackgroundProperty,"Ribbon");
                group.Rows.Add(row);group.RowsPanel.Children.Add(row.Host);group.RowsPanel.Children.Add(row.Separator);
            }
        }
        void BuildRow(Row row){
            row.Panel=Columns();
            var name=ColumnText(row.Panel,0,row.Label);name.FontSize=Ui.LabelSize;name.FontWeight=FontWeights.Normal;name.ToolTip=row.Label;
            name.SetResourceReference(TextBlock.ForegroundProperty,row.Command.Fixed?"SearchMuted":"Ink");
            row.Name=name;
            if(row.Command.Fixed){row.FixedKeys=new TextBlock[2];row.FixedLocks=new Border[2];}
            else{row.Fields=new Border[2];row.KeyButtons=new Button[2];row.Clear=new Button[2];}
            for(int slot=0;slot<2;slot++)BuildCell(row,slot);
            if(!row.Command.Fixed){
                var reset=new Button {Width=ResetButtonSize,Height=ResetButtonSize,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                    Template=resetButtonTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand,ToolTip=T("이 기능을 기본값으로"),Visibility=Visibility.Collapsed};
                AutomationProperties.SetName(reset,row.Label+" — "+T("이 기능을 기본값으로"));row.Reset=reset;
                reset.Click+=delegate{ResetRow(row);};Grid.SetColumn(reset,3);row.Panel.Children.Add(reset);
                row.Host.MouseEnter+=delegate{var old=hotRow;hotRow=row;if(old!=null&&old!=row)RefreshRowChrome(old);RefreshRowChrome(row);};
                row.Host.MouseLeave+=delegate{if(hotRow==row)hotRow=null;RefreshRowChrome(row);};
                row.Host.IsKeyboardFocusWithinChanged+=delegate{RefreshRowChrome(row);};
            }
            ShowBinding(row);
            row.Host.Child=row.Panel;
        }
        void BuildCell(Row row,int slot){
            if(row.Command.Fixed){
                var fixedInner=new DockPanel {Height=24,LastChildFill=true,Margin=new Thickness(0,0,SlotGap,0),VerticalAlignment=VerticalAlignment.Center};
                var lockHost=new Border {Width=22,Height=22,Margin=new Thickness(0,0,2,0),Background=Brushes.Transparent,Child=BuildLockIcon(),
                    VerticalAlignment=VerticalAlignment.Center,ToolTip=T("고정 단축키로 변경할 수 없습니다."),Visibility=Visibility.Collapsed};
                ToolTipService.SetShowOnDisabled(lockHost,true);
                AutomationProperties.SetName(lockHost,SlotName(row,slot)+" — "+T("고정 단축키"));
                DockPanel.SetDock(lockHost,Dock.Right);fixedInner.Children.Add(lockHost);row.FixedLocks[slot]=lockHost;
                var fixedText=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(KeyInset,0,4,0),
                    ToolTip=T("고정 단축키로 변경할 수 없습니다.")};
                ToolTipService.SetShowOnDisabled(fixedText,true);
                fixedInner.Children.Add(fixedText);row.FixedKeys[slot]=fixedText;
                Grid.SetColumn(fixedInner,slot+1);row.Panel.Children.Add(fixedInner);
                return;
            }
            var slotInner=new DockPanel {LastChildFill=true};
            var field=new Border {Child=slotInner,Height=24,CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1),Margin=new Thickness(0,0,SlotGap,0),VerticalAlignment=VerticalAlignment.Center};
            row.Fields[slot]=field;Grid.SetColumn(field,slot+1);row.Panel.Children.Add(field);

            var clear=new Button {Width=22,Height=22,Margin=new Thickness(0,0,1,0),Template=clearButtonTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand,
                VerticalAlignment=VerticalAlignment.Center,ToolTip=SlotName(row,slot)+" — "+T("단축키 지우기")+" (Del)"};
            AutomationProperties.SetName(clear,SlotName(row,slot)+" — "+T("단축키 지우기"));
            row.Clear[slot]=clear;DockPanel.SetDock(clear,Dock.Right);slotInner.Children.Add(clear);
            clear.Click+=delegate{Assign(row,slot,default(ShortcutGesture));};

            var button=new Button {HorizontalContentAlignment=HorizontalAlignment.Left,VerticalContentAlignment=VerticalAlignment.Center,
                Template=keyAreaTemplate,FocusVisualStyle=null,Cursor=Cursors.Hand};
            row.Keys[slot]=button;slotInner.Children.Add(button);

            InputMethod.SetIsInputMethodEnabled(button,false);InputMethod.SetPreferredImeState(button,InputMethodState.Off);
            button.Click+=delegate{StartRecording(row,slot);};
            field.MouseEnter+=delegate{RefreshSlotChrome(row,slot);};
            field.MouseLeave+=delegate{RefreshSlotChrome(row,slot);};
            button.MouseEnter+=delegate{RefreshSlotChrome(row,slot);};
            button.MouseLeave+=delegate{RefreshSlotChrome(row,slot);};
            button.GotKeyboardFocus+=delegate{RefreshSlotChrome(row,slot);};
            if(slotMenu==null)slotMenu=BuildSlotMenu();
            button.Tag=row;button.ContextMenu=slotMenu;
            button.LostKeyboardFocus+=delegate(object sender,KeyboardFocusChangedEventArgs e){
                if(recording==row&&recordingSlot==slot&&e.NewFocus!=null&&e.NewFocus!=ok&&!button.IsKeyboardFocusWithin)FinishRecording(true);
                RefreshSlotChrome(row,slot);
            };
        }
        ContextMenu BuildSlotMenu(){
            Row row=null;int slot=0;
            var clearItem=new MenuItem {Header=T("단축키 지우기"),InputGestureText="Del"};clearItem.Click+=delegate{if(row!=null)Assign(row,slot,default(ShortcutGesture));};
            var resetItem=new MenuItem {Header=T("이 기능을 기본값으로")};resetItem.Click+=delegate{if(row!=null)ResetRow(row);};
            var menu=new ContextMenu();
            if(dark){
                menu.SetResourceReference(Control.BackgroundProperty,"Paper");
                menu.SetResourceReference(Control.BorderBrushProperty,"Line");
                menu.BorderThickness=new Thickness(1);menu.Padding=new Thickness(3);
                menu.Template=Ui.DarkMenuTemplate();menu.ItemContainerStyle=Ui.DarkSubMenuItemStyle();
            }
            menu.Items.Add(clearItem);menu.Items.Add(resetItem);
            menu.Opened+=delegate{
                var target=menu.PlacementTarget as Button;
                row=target==null?null:target.Tag as Row;
                slot=row!=null&&row.Keys[1]==target?1:0;
                clearItem.IsEnabled=row!=null&&!working.GetBinding(row.Command).Get(slot).IsEmpty;
                resetItem.IsEnabled=row!=null&&IsModified(row);
            };
            return menu;
        }
        string SlotName(Row row,int slot){return row.Label+" — "+T(slot==0?"주 단축키":"보조 단축키");}
        void SetStatus(string text,bool isError=false){
            status.Text=text;
            status.SetResourceReference(TextBlock.ForegroundProperty,isError?"Danger":"Ink");
            statusPanel.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
        }
        void UpdateRows(){
            foreach(var group in groups){
                group.ModifiedCount=0;
                foreach(var row in group.Rows){
                    var binding=working.GetBinding(row.Command);
                    if(!row.Command.Fixed&&!binding.Equals(row.Command.Defaults))group.ModifiedCount++;
                    if(row.Initialized&&row.Binding.Equals(binding)&&!LayoutKey(binding.Primary)&&!LayoutKey(binding.Secondary))continue;
                    row.Binding=binding;row.Initialized=true;
                    row.Primary=row.Secondary=row.PrimaryId=row.SecondaryId=null;
                    if(row.Panel!=null)ShowBinding(row);
                }
            }
            FilterRows();
        }
        static bool LayoutKey(ShortcutGesture gesture){return gesture.MainKey>=Key.Oem1&&gesture.MainKey<=Key.Oem102;}
        void ShowBinding(Row row){
            if(row.Primary==null||LayoutKey(row.Binding.Primary))row.Primary=row.Binding.Primary.ToDisplayText();
            if(row.Secondary==null||LayoutKey(row.Binding.Secondary))row.Secondary=row.Binding.Secondary.ToDisplayText();
            for(int slot=0;slot<2;slot++){
                var gesture=row.Binding.Get(slot);
                string display=slot==0?row.Primary:row.Secondary;
                if(row.Command.Fixed){
                    var fixedText=row.FixedKeys[slot];
                    FillKeyRuns(fixedText,display,true);
                    row.FixedLocks[slot].Visibility=gesture.IsEmpty?Visibility.Collapsed:Visibility.Visible;
                    AutomationProperties.SetName(fixedText,SlotName(row,slot)+" — "+(gesture.IsEmpty?translateNone+" ("+T("고정")+")":display));
                }else{
                    var button=row.Keys[slot];
                    button.Content=KeyText(display);
                    button.ToolTip=gesture.IsEmpty?T("클릭하여 단축키 지정"):display;
                    AutomationProperties.SetName(button,SlotName(row,slot)+" — "+(gesture.IsEmpty?EmptySlotMark:display));
                }
            }
            RefreshRowChrome(row);
        }
        bool IsModified(Row row){return !row.Command.Fixed&&!working.GetBinding(row.Command).Equals(row.Command.Defaults);}
        void RefreshRowChrome(Row row){
            if(row.Panel==null)return;
            if(row.Command.Fixed){
                row.Host.Background=Brushes.Transparent;
                return;
            }
            bool current=row.Host.IsKeyboardFocusWithin||recording==row||selectedRow==row;
            if(current)row.Host.SetResourceReference(Border.BackgroundProperty,"Hover");
            else if(hotRow==row)row.Host.SetResourceReference(Border.BackgroundProperty,"Hover");
            else row.Host.Background=Brushes.Transparent;
            bool modified=IsModified(row);
            if(row.Name!=null)row.Name.FontWeight=modified?FontWeights.Bold:FontWeights.Normal;
            if(row.Reset!=null)row.Reset.Visibility=modified?Visibility.Visible:Visibility.Collapsed;
            for(int slot=0;slot<2;slot++)RefreshSlotChrome(row,slot);
        }
        void RefreshSlotChrome(Row row,int slot){
            var field=row.Fields[slot];var button=row.Keys[slot];
            if(field==null||button==null)return;
            bool isRecording=recording==row&&recordingSlot==slot;
            bool empty=working.GetBinding(row.Command).Get(slot).IsEmpty;
            bool focused=button.IsKeyboardFocused;
            bool keyHovered=button.IsMouseOver;
            bool pillHovered=field.IsMouseOver;
            bool rowHasBg=hotRow==row||row.Host.IsKeyboardFocusWithin||recording==row||selectedRow==row;
            string filledBg=rowHasBg?"Paper":"Ribbon";
            if(isRecording){
                field.BorderThickness=new Thickness(1.5);button.Padding=new Thickness(KeyInset-1.5,0,4,0);
                field.SetResourceReference(Border.BorderBrushProperty,"SearchMuted");
                field.SetResourceReference(Border.BackgroundProperty,"Paper");
            }else if(focused){
                field.BorderThickness=new Thickness(1);button.Padding=new Thickness(KeyInset-1,0,4,0);
                field.SetResourceReference(Border.BorderBrushProperty,"SearchMuted");
                if(empty)field.Background=Brushes.Transparent;
                else field.SetResourceReference(Border.BackgroundProperty,filledBg);
            }else if(keyHovered||pillHovered){
                field.BorderThickness=new Thickness(1);button.Padding=new Thickness(KeyInset-1,0,4,0);
                field.SetResourceReference(Border.BorderBrushProperty,"ButtonLine");
                if(empty)field.Background=Brushes.Transparent;
                else field.SetResourceReference(Border.BackgroundProperty,filledBg);
            }else{
                field.BorderThickness=new Thickness(1);button.Padding=new Thickness(KeyInset-1,0,4,0);
                if(empty){
                    field.BorderBrush=Brushes.Transparent;
                    field.Background=Brushes.Transparent;
                }else{
                    field.SetResourceReference(Border.BorderBrushProperty,"Line");
                    field.SetResourceReference(Border.BackgroundProperty,filledBg);
                }
            }
            bool showClear=pillHovered||keyHovered||focused||selectedRow==row||row.Host.IsKeyboardFocusWithin;
            if(row.Clear[slot]!=null)row.Clear[slot].Visibility=(isRecording||empty)?Visibility.Collapsed:(showClear?Visibility.Visible:Visibility.Hidden);
        }
        static bool Matches(string text,string query){return text.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0;}
        static bool IsGroupExpanded(GroupRows group,bool hasQuery){
            return hasQuery?(group.SearchExpanded.HasValue?group.SearchExpanded.Value:true):group.UserExpanded;
        }
        bool ToggleGroup(GroupRows group){
            bool hasQuery=search.Text.Trim().Length>0;
            bool next=!IsGroupExpanded(group,hasQuery);
            if(!next){
                if(recording!=null&&group.Rows.Contains(recording))FinishRecording(true);
                if(hotRow!=null&&group.Rows.Contains(hotRow)){var old=hotRow;hotRow=null;RefreshRowChrome(old);}
            }
            if(hasQuery)group.SearchExpanded=next;
            else group.UserExpanded=next;
            if(group.Panel.Visibility==Visibility.Visible)ShowGroup(group,next);
            return next;
        }
        internal bool ToggleGroup(ShortcutGroup target){
            foreach(var group in groups)if(group.Group==target)return ToggleGroup(group);
            return false;
        }
#if PROBES
        internal bool ProbeSelectRow(string label){
            var previous=selectedRow;
            selectedRow=null;
            if(label!=null){
                foreach(var group in groups)foreach(var row in group.Rows)if(row.Label==label||row.Command.LabelKey==label){selectedRow=row;break;}
            }
            if(previous!=null)RefreshRowChrome(previous);
            if(selectedRow!=null)RefreshRowChrome(selectedRow);
            return label==null||selectedRow!=null;
        }
#endif
        static void Visible(UIElement element,bool show){
            var wanted=show?Visibility.Visible:Visibility.Collapsed;
            if(element.Visibility!=wanted)element.Visibility=wanted;
        }
        static bool MatchesGesture(ShortcutGesture gesture,ref string id,ref string display,string query){
            if(gesture.IsEmpty)return false;
            if(id==null)id=gesture.ToStorageText();
            if(Matches(id,query))return true;
            if(display==null||LayoutKey(gesture))display=gesture.ToDisplayText();
            return id!=display&&Matches(display,query);
        }
        void ShowGroup(GroupRows group,bool expanded){
            Visible(group.HeaderSeparator,expanded);
            if((group.RowsPanel.Visibility==Visibility.Visible)!=expanded){
                group.RowsPanel.Margin=expanded?new Thickness(0,4,0,4):new Thickness(0);
                group.Chevron.Data=expanded?ChevronExpandedGlyph:ChevronCollapsedGlyph;
                Visible(group.RowsPanel,expanded);
            }
            Visible(group.Separator,!expanded||group!=lastVisibleGroup);
        }
        void FilterRows(){
            string query=search.Text.Trim();
            bool hasQuery=query.Length>0;
            lastVisibleGroup=null;
            foreach(var group in groups){
                bool groupMatch=!hasQuery||Matches(group.Label,query);
                int visibleCount=0;
                Row lastVisible=null;
                foreach(var row in group.Rows){
                    bool visible=groupMatch||Matches(row.Label,query)||Matches(row.Command.Id,query)||
                        MatchesGesture(row.Binding.Primary,ref row.PrimaryId,ref row.Primary,query)||
                        MatchesGesture(row.Binding.Secondary,ref row.SecondaryId,ref row.Secondary,query);
                    Visible(row.Host,visible);
                    if(!visible){Visible(row.Separator,false);continue;}
                    if(lastVisible!=null)Visible(lastVisible.Separator,true);
                    lastVisible=row;visibleCount++;
                }
                Visible(group.Panel,lastVisible!=null);
                if(lastVisible==null){Visible(group.Separator,false);continue;}
                Visible(lastVisible.Separator,false);
                lastVisibleGroup=group;
                int count=hasQuery?visibleCount:group.ModifiedCount;
                if(group.SummaryCount==count&&group.SummarySearch==hasQuery)continue;
                group.SummaryCount=count;group.SummarySearch=hasQuery;
                group.Summary.Text=hasQuery||count>0?String.Format(T(hasQuery?"일치 {0}/{1}":"변경 {0}/{1}"),count,group.Rows.Count):
                    group.Rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            foreach(var group in groups)if(group.Panel.Visibility==Visibility.Visible)ShowGroup(group,IsGroupExpanded(group,hasQuery));
            Visible(emptySearch,lastVisibleGroup==null);
        }
        void StartRecording(Row row,int slot){
            if(recording==row&&recordingSlot==slot)return;
            if(recording!=null)FinishRecording(true);
            recording=row;recordingSlot=slot;capture=default(ChordCapture);
            var button=row.Keys[slot];
            button.Content=RecordingText(T("키 입력 대기…"));button.ToolTip=T("Esc로 기록 취소");
            SetStatus("");RefreshRowChrome(row);button.Focus();
        }
        static bool SystemGesture(KeyEventArgs e,Key key){return e.Key==Key.System||key==Key.LeftAlt||key==Key.RightAlt||key==Key.F10;}
        void CaptureDown(object sender,KeyEventArgs e){
            Key key=ShortcutGesture.EventKey(e,true);
            if(recording==null){systemKeyUps.Remove(key);if((key==Key.Delete||key==Key.Back)&&Keyboard.Modifiers==ModifierKeys.None&&ClearFocusedKey())e.Handled=true;return;}
            e.Handled=true;
            if(SystemGesture(e,key))systemKeyUps.Add(key);
            if(key==Key.Escape){FinishRecording(false);return;}
            if(e.IsRepeat)return;
            ModifierKeys held=Keyboard.Modifiers;
            if(capture.Confirms(key,held)){FinishRecording(true);return;}
            capture.KeyDown(key,held,MainWindow.CtrlAltProducesText);ShowRecordedKey();
        }
        bool ClearFocusedKey(){
            foreach(var group in groups)foreach(var row in group.Rows)for(int slot=0;slot<2;slot++){
                if(row.KeyButtons==null||!row.KeyButtons[slot].IsKeyboardFocused)continue;
                if(row.Command.Fixed||working.GetBinding(row.Command).Get(slot).IsEmpty)return false;
                Assign(row,slot,default(ShortcutGesture));row.Keys[slot].Focus();return true;
            }
            return false;
        }
        void CaptureUp(object sender,KeyEventArgs e){
            var key=ShortcutGesture.EventKey(e,true);
            bool eatSystemKey=systemKeyUps.Remove(key);
            if(recording!=null||eatSystemKey)e.Handled=true;
            if(recording==null||ShortcutGesture.ModifierOf(key)==ModifierKeys.None)return;
            ModifierKeys before=capture.Modifiers;
            capture.ModifierUp(Keyboard.Modifiers);
            if(before!=capture.Modifiers)ShowRecordedKey();
        }
        void ShowRecordedKey(){
            ShortcutGesture gesture;bool hasMain=capture.TryGetGesture(out gesture);
            string text=hasMain?gesture.ToDisplayText():ShortcutGesture.ModifierPrefix(capture.Modifiers).Replace("+"," + ")+"…";
            var button=recording.Keys[recordingSlot];button.Content=hasMain?(object)KeyText(text):RecordingText(text);
            AutomationProperties.SetName(button,SlotName(recording,recordingSlot)+" — "+text);
            bool bad=capture.Rejected||hasMain&&!capture.TryGetAssignable(out gesture);
            SetStatus(bad?T("지정할 수 없는 단축키입니다."):"",bad);
        }
        void Accept(){if(FinishRecording(true))DialogResult=true;}
#if PROBES
        internal static bool ProbeSlotMenuTheme(Window owner,bool dark){
            bool matches=false;
            Show(owner,new Rect(0,0,800,700),null,delegate{
                foreach(Window child in owner.OwnedWindows){
                    var dialog=child as ShortcutDialog;
                    if(dialog==null)continue;
                    try{
                        foreach(var group in dialog.groups)foreach(var row in group.Rows){
                            if(row.Command.Fixed)continue;
                            var menu=row.Keys[0].ContextMenu;
                            matches=menu!=null&&Object.ReferenceEquals(menu.Template,Ui.DarkMenuTemplate())==dark;
                            return false;
                        }
                    }finally{dialog.Close();}
                }
                return false;
            },ShortcutStore.Defaults,dark);
            return matches;
        }
        internal static bool ProbeInvalidOk(Window owner){
            var dialog=new ShortcutDialog(owner,new Rect(0,0,800,700),null,delegate(Func<bool?> action){return action();},ShortcutStore.Defaults,false);
            try{
                foreach(var group in dialog.groups)foreach(var row in group.Rows){
                    if(row.Command.Fixed)continue;
                    dialog.recording=row;dialog.recordingSlot=0;
                    dialog.capture.KeyDown(Key.C,ModifierKeys.Control);
                    dialog.ok.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    return dialog.DialogResult!=true&&dialog.statusPanel.Visibility==Visibility.Visible&&dialog.status.Text=="지정할 수 없는 단축키입니다.";
                }
                return false;
            }finally{dialog.Close();}
        }
#endif
        bool FinishRecording(bool commit){
            if(recording==null)return true;
            Row row=recording;int slot=recordingSlot;recording=null;row.Initialized=false;
            SetStatus("");
            bool accepted=true;
            if(commit&&capture.HasInput){
                ShortcutGesture gesture;
                if(capture.TryGetAssignable(out gesture))return Assign(row,slot,gesture);
                SetStatus(T("지정할 수 없는 단축키입니다."),true);accepted=false;
            }
            UpdateRows();return accepted;
        }
        bool ConfirmReplacement(string conflict){
            var other=ShortcutCatalog.Find(conflict);if(other==null||other.Fixed)return false;
            string message=String.Format(T("{0}에 쓰고 있음 — 바꿀까요?"),T(other.LabelKey));
            return runModal(delegate{return MessageBox.Show(this,message,Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;})==true;
        }
        bool TryAssign(ShortcutProfile profile,Row row,int slot,ShortcutGesture gesture,out ShortcutProfile next){
            string conflict;
            if(profile.TrySetBinding(row.Command.Id,slot,gesture,false,out next,out conflict))return true;
            return conflict!=null&&ConfirmReplacement(conflict)&&profile.TrySetBinding(row.Command.Id,slot,gesture,true,out next,out conflict);
        }
        bool Assign(Row row,int slot,ShortcutGesture gesture){
            ShortcutProfile next;bool assigned=TryAssign(working,row,slot,gesture,out next);
            if(assigned){working=next;SetStatus("");}UpdateRows();return assigned;
        }
        void ResetRow(Row row){
            ShortcutProfile next;string unused;var empty=default(ShortcutGesture);
            if(!working.TrySetBinding(row.Command.Id,0,empty,false,out next,out unused)||
                !next.TrySetBinding(row.Command.Id,1,empty,false,out next,out unused))return;
            for(int slot=0;slot<2;slot++)if(!TryAssign(next,row,slot,row.Command.Defaults.Get(slot),out next))return;
            working=next;SetStatus("");UpdateRows();
        }

        void Alert(string message){
            runModal(delegate{MessageBox.Show(this,message,Title,MessageBoxButton.OK,MessageBoxImage.Warning);return true;});
        }
        string FileFilter(){return T("단축키 파일 (*.txt)")+"|*.txt|"+T("모든 파일")+"|*.*";}
        void Export(){
            var file=new SaveFileDialog {Title=T("내보내기…"),Filter=FileFilter(),DefaultExt=".txt",FileName=ShortcutStore.ExportFileName,
                InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)};
            if(runModal(delegate{return file.ShowDialog(this);})!=true)return;
            try{ShortcutStore.ExportFile(file.FileName,working,T);SetStatus(T("단축키를 내보냈습니다."));}
            catch(Exception ex){if(!FileError(ex))throw;Alert(T("단축키 파일을 저장할 수 없습니다."));}
        }
        void Import(){
            var file=new OpenFileDialog {Title=T("불러오기…"),Filter=FileFilter(),DefaultExt=".txt",CheckFileExists=true,
                InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)};
            if(runModal(delegate{return file.ShowDialog(this);})!=true)return;
            ShortcutProfile imported;ShortcutImportReport report;
            try{if(!ShortcutStore.TryImportFile(file.FileName,out imported,out report)){Alert(ImportError(report.Error));return;}}
            catch(Exception ex){if(!FileError(ex))throw;Alert(T("단축키 파일을 열 수 없습니다."));return;}
            working=working.WithKnownBindings(imported);UpdateRows();
            string message=String.Format(T("단축키 {0}개를 불러왔습니다. 확인을 누르면 적용됩니다."),report.Applied);
            if(report.Skipped!=0)message+=" "+String.Format(T("{0}줄을 건너뛰었습니다."),report.Skipped);
            if(report.DisplacedDefaults!=0)message+=" "+String.Format(T("겹친 기본 단축키 {0}개를 비웠습니다."),report.DisplacedDefaults);
            SetStatus(message);
        }
        static bool FileError(Exception ex){return ex is IOException||ex is UnauthorizedAccessException||ex is System.Security.SecurityException||ex is ArgumentException||ex is NotSupportedException;}
        string ImportError(ShortcutImportError error){
            switch(error){
                case ShortcutImportError.TooLarge:return T("단축키 파일은 256KB를 넘을 수 없습니다.");
                case ShortcutImportError.InvalidEncoding:return T("UTF-8 단축키 파일이 아닙니다.");
                case ShortcutImportError.NewerVersion:return T("이 파일은 더 새 버전의 MDNote에서 만들어졌습니다.");
                case ShortcutImportError.NoValidBindings:return T("불러올 수 있는 단축키가 없습니다.");
                default:return T("MDNote 단축키 파일이 아닙니다.");
            }
        }
    }
}
