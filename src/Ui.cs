using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Shapes;

namespace MDNote {
internal static class Ui {
    internal const string ChevronGeometry="M 2.5,3.3 L 6,8.3 L 9.5,3.3";
    internal const string CopyIconData="M10 8 H20 A2 2 0 0 1 22 10 V20 A2 2 0 0 1 20 22 H10 A2 2 0 0 1 8 20 V10 A2 2 0 0 1 10 8 Z M4 16 A2 2 0 0 1 2 14 V4 A2 2 0 0 1 4 2 H14 A2 2 0 0 1 16 4";
    internal const string CopyCheckData="M20 6 L9 17 L4 12";
    [ThreadStatic] static ResourceDictionary styleDefinitions;
    internal static ResourceDictionary Styles() {
        return styleDefinitions??(styleDefinitions=ParseStyles());
    }
    static ResourceDictionary ParseStyles(){
        string xaml=@"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
 <!-- b51: every thumb radius is exactly half its painted thickness (4 on the 8 px bar, 5.5 on the 11 px hover bar, 5 on the 10 px horizontal hover bar), so both ends of the capsule are truly round. A radius larger than half the thickness is clipped by the border box, which made one end read flattened (user: one rounded end looks clipped). The bar is also thicker (axis 6 -> 8 px) and longer (min 24 -> 28 px) so it stops collapsing to a dot on a very long line. -->
 <ControlTemplate x:Key='ScrollThumb' TargetType='Thumb'><Grid Background='Transparent'><Border x:Name='T' Width='7' HorizontalAlignment='Right' CornerRadius='3.5' Margin='0,0,3,0' Background='{DynamicResource ScrollThumb}'/></Grid><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/></Trigger><Trigger Property='IsDragging' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/><Setter TargetName='T' Property='Width' Value='13'/><Setter TargetName='T' Property='CornerRadius' Value='6.5'/></Trigger><DataTrigger Binding='{Binding IsMouseOver,RelativeSource={RelativeSource AncestorType=ScrollBar}}' Value='True'><Setter TargetName='T' Property='Width' Value='13'/><Setter TargetName='T' Property='CornerRadius' Value='6.5'/></DataTrigger></ControlTemplate.Triggers></ControlTemplate>
 <ControlTemplate x:Key='ScrollThumbHorizontal' TargetType='Thumb'><Border x:Name='T' CornerRadius='3.5' Margin='1,6,1,1' Background='{DynamicResource ScrollThumb}'/><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/></Trigger><Trigger Property='IsDragging' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/><Setter TargetName='T' Property='Margin' Value='0'/><Setter TargetName='T' Property='CornerRadius' Value='5'/></Trigger><DataTrigger Binding='{Binding IsMouseOver,RelativeSource={RelativeSource AncestorType=ScrollBar}}' Value='True'><Setter TargetName='T' Property='Margin' Value='0'/><Setter TargetName='T' Property='CornerRadius' Value='5'/></DataTrigger></ControlTemplate.Triggers></ControlTemplate>
 <ControlTemplate x:Key='ScrollPage' TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>
 <Style TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/>
  <Style.Triggers>
   <Trigger Property='Orientation' Value='Vertical'>
    <Setter Property='Width' Value='17'/><Setter Property='MinWidth' Value='17'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'><Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.DecreaseRepeatButton><Track.Thumb><Thumb MinHeight='28' Template='{StaticResource ScrollThumb}'/></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate></Setter.Value></Setter>
   </Trigger>
   <Trigger Property='Orientation' Value='Horizontal'>
    <Setter Property='Height' Value='14'/><Setter Property='MinHeight' Value='14'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Grid Background='Transparent'><Track x:Name='PART_Track'><Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.DecreaseRepeatButton><Track.Thumb><Thumb MinWidth='28' Template='{StaticResource ScrollThumbHorizontal}'/></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate></Setter.Value></Setter>
   </Trigger>
  </Style.Triggers>
 </Style>
 <!-- b51: overlay strip for the command row and format ribbon. It stays invisible at rest and shows only while the row is hovered, so a narrow window no longer draws a stray grey line under the buttons. -->
 <ControlTemplate x:Key='ScrollThumbSlim' TargetType='Thumb'><Border x:Name='T' CornerRadius='2' Background='{DynamicResource ScrollThumb}'/><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/></Trigger><Trigger Property='IsDragging' Value='True'><Setter TargetName='T' Property='Background' Value='{DynamicResource SearchMuted}'/></Trigger></ControlTemplate.Triggers></ControlTemplate>
 <Style x:Key='SlimBar' TargetType='ScrollBar'>
  <Setter Property='Background' Value='Transparent'/><Setter Property='Height' Value='4'/><Setter Property='MinHeight' Value='4'/><Setter Property='Opacity' Value='0'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Grid Background='Transparent'><Track x:Name='PART_Track'><Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.DecreaseRepeatButton><Track.Thumb><Thumb MinWidth='24' Template='{StaticResource ScrollThumbSlim}'/></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Focusable='False' Template='{StaticResource ScrollPage}'/></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate></Setter.Value></Setter>
  <!-- b51: the reveal (0 at rest, 1 while the row is hovered or a thumb is dragged) is driven from SlimHorizontal; only the thickness change lives here. Opacity (not Visibility) keeps the strip laid out, so the pointer can still reach it when it is shown. -->
  <Style.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter Property='Height' Value='6'/><Setter Property='MinHeight' Value='6'/></Trigger></Style.Triggers>
 </Style>
 <Style TargetType='TabControl'>
  <Setter Property='Background' Value='{DynamicResource Ribbon}'/><Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
  <Setter Property='ItemsPanel'><Setter.Value><ItemsPanelTemplate><StackPanel Orientation='Horizontal'/></ItemsPanelTemplate></Setter.Value></Setter>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TabControl'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='0,0,0,1' Padding='6,0'><ScrollViewer HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Disabled' Focusable='False'><ItemsPresenter/></ScrollViewer></Border></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='TabItem'>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Background' Value='{DynamicResource Ribbon}'/><Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TabItem'>
   <Border x:Name='TabSurface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='7,2' Margin='0,3,3,3'><ContentPresenter ContentSource='Header' VerticalAlignment='Center'/></Border>
   <ControlTemplate.Triggers><Trigger Property='IsSelected' Value='True'><Setter TargetName='TabSurface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='TabSurface' Property='BorderBrush' Value='{DynamicResource ButtonLine}'/></Trigger><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='TabSurface' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='MenuItem'><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Style>
 <Style TargetType='Button'>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Background' Value='Transparent'/>
  <Setter Property='BorderBrush' Value='Transparent'/><Setter Property='BorderThickness' Value='1'/>
  <Setter Property='Padding' Value='9,3'/><Setter Property='Margin' Value='2,0'/><Setter Property='Cursor' Value='Hand'/>
  <Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='HorizontalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
   <Border x:Name='Surface' RenderTransformOrigin='0.5,0.5' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6' Padding='{TemplateBinding Padding}'>
    <ContentPresenter x:Name='ButtonContent' RenderTransformOrigin='0.5,0.5' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='True'/>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
    <Trigger Property='Tag' Value='Active'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsMouseOver' Value='True'/><Condition Property='Tag' Value='Active'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></MultiTrigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ButtonContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.96' ScaleY='0.96'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='ButtonContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.92' ScaleY='0.92'/></Setter.Value></Setter></Trigger>
    <!-- Primary is a semantic default, not a persistent hover. Focus changes only the border. -->
    <Trigger Property='IsDefault' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource PrimaryInk}'/></Trigger>
    <Trigger Property='IsDefaulted' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Accent}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/><Setter Property='Foreground' Value='{DynamicResource PrimaryInk}'/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsDefault' Value='True'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryHover}'/></MultiTrigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsDefaulted' Value='True'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryHover}'/></MultiTrigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsDefault' Value='True'/><Condition Property='IsPressed' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryPressed}'/></MultiTrigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsDefaulted' Value='True'/><Condition Property='IsPressed' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource PrimaryPressed}'/></MultiTrigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <!-- All split controls share one hover surface; Tag is semantic, never an active fill. -->
 <Style x:Key='ToolbarSplit' TargetType='ContentControl'>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Height' Value='28'/><Setter Property='Padding' Value='__SPLITPAD__,0,0,0'/><Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContentControl'><Border x:Name='Surface' Background='Transparent' CornerRadius='6' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style x:Key='ToolbarSplitPart' TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'>
  <Setter Property='BorderThickness' Value='0'/><Setter Property='Padding' Value='0'/><Setter Property='Margin' Value='0'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='Surface' Background='Transparent' CornerRadius='5' Padding='{TemplateBinding Padding}'><ContentPresenter x:Name='ButtonContent' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='True'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='TextBox'>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Background' Value='{DynamicResource Paper}'/><Setter Property='BorderBrush' Value='{DynamicResource Line}'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Padding' Value='7,0'/><Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
   <Border x:Name='Frame' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='6'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/></Border>
   <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='Frame' Property='Opacity' Value='0.5'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ComboBox'>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Background' Value='{DynamicResource Paper}'/><Setter Property='BorderBrush' Value='{DynamicResource Line}'/>
  <Setter Property='Padding' Value='8,3'/><Setter Property='MinHeight' Value='26'/><Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
   <Grid>
    <ToggleButton x:Name='Toggle' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' Focusable='False' IsChecked='{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}' ClickMode='Press'>
     <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='6'><Path Data='__CHEVRON__' Stroke='{DynamicResource Ink}' StrokeThickness='__CHEVRONSTROKE__' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Width='12' Height='12' RenderTransformOrigin='0.5,0.5' RenderTransform='__CHEVRONSCALE__,0,0,__CHEVRONSCALE__,0,0' HorizontalAlignment='Right' Margin='0,0,2,0' VerticalAlignment='Center'/></Border></ControlTemplate></ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter x:Name='SelectedValue' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='8,0,14,0' VerticalAlignment='Center' IsHitTestVisible='False'/>
    <!-- b52 (user 2026-10-28): the size word sat ~2 px above the other toolbar labels and its right inset left a 7 px hole before the
         chevron. One TextBox keeps the number and the unit on one baseline (no per-run offsets); padding 1,0,1,3 drops the old 5 px
         bottom lift to 3, which centres the ink band level with 본문 / 목록. The 14 px right margin clears the 12 px chevron and the
         left margin is 2 px because the text is right-aligned, so the spare width sits on the left and is not worth keeping. -->
    <TextBox x:Name='PART_EditableTextBox' InputMethod.IsInputMethodEnabled='False' MaxLength='16' Visibility='Collapsed' Margin='0,0,14,0' Padding='0,0,0,3' VerticalContentAlignment='Center' TextAlignment='Right' Background='Transparent' BorderThickness='0' Foreground='{TemplateBinding Foreground}' IsReadOnly='{TemplateBinding IsReadOnly}'/>
    <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' Placement='Bottom' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
     <Border Background='{DynamicResource Paper}' BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='5' MinWidth='{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='320' Padding='4'>
      <ScrollViewer CanContentScroll='True'><ItemsPresenter/></ScrollViewer>
     </Border>
    </Popup>
   </Grid>
   <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Toggle' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsKeyboardFocusWithin' Value='True'><Setter TargetName='Toggle' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger><Trigger Property='IsEditable' Value='True'><Setter TargetName='SelectedValue' Property='Visibility' Value='Collapsed'/><Setter TargetName='PART_EditableTextBox' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ComboBoxItem'><Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Padding' Value='8,5'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'><Border x:Name='Row' Padding='{TemplateBinding Padding}' CornerRadius='3'><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource Hover}'/></Trigger><Trigger Property='IsSelected' Value='True'><Setter TargetName='Row' Property='Background' Value='{DynamicResource AccentSoft}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType='CheckBox'><Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='VerticalContentAlignment' Value='Center'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
   <Grid Background='Transparent'><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
    <Border x:Name='Box' Width='15' Height='15' CornerRadius='3' BorderThickness='1.5' BorderBrush='{DynamicResource SearchMuted}' Background='Transparent' VerticalAlignment='Center'><Path x:Name='Mark' Data='M2.08,5.56 L4.58,8.06 L9.28,2.86' Stroke='{DynamicResource CheckMark}' StrokeThickness='1.9' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/></Border>
    <ContentPresenter x:Name='Label' Grid.Column='1' Margin='6,0,0,0' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='True'/>
   </Grid>
   <ControlTemplate.Triggers>
    <Trigger Property='HasContent' Value='False'><Setter TargetName='Label' Property='Visibility' Value='Collapsed'/></Trigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
    <!-- 12-03 user test (no light ring when checked): the checked box is one fill with no stroke; a separate border and fill
         left a light seam between them once the box is scaled to 13-14 px. Padding keeps the mark where the 1.5 px border had it. -->
    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Box' Property='Background' Value='{DynamicResource CheckOn}'/><Setter TargetName='Box' Property='BorderThickness' Value='0'/><Setter TargetName='Box' Property='Padding' Value='1.5'/><Setter TargetName='Mark' Property='Visibility' Value='Visible'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <!-- Quiet outlined toggle (source edit): same chrome as the top bar toggles; the Markdown mark lives in the template so Content stays the plain label. -->
 <Style x:Key='FormatViewToggle' TargetType='CheckBox'><Setter Property='FontFamily' Value='Segoe UI, Malgun Gothic'/><Setter Property='FontSize' Value='13'/><Setter Property='FontWeight' Value='Normal'/>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Height' Value='22'/><Setter Property='MinHeight' Value='22'/><Setter Property='MinWidth' Value='__SQUARE__'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Padding' Value='9,0,9,0'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
   <Border x:Name='Surface' RenderTransformOrigin='0.5,0.5' Background='Transparent' BorderBrush='{DynamicResource ButtonLine}' BorderThickness='1' CornerRadius='6' Padding='{TemplateBinding Padding}'><StackPanel x:Name='ToggleContent' HorizontalAlignment='Center' Margin='0,0,0,1' RenderTransformOrigin='0.5,0.5' Orientation='Horizontal' VerticalAlignment='Center'><ContentControl x:Name='SourceGlyph' Content='{DynamicResource SourceToggleGlyph}' Margin='0,0,4,0' VerticalAlignment='Center' Focusable='False'/><ContentPresenter x:Name='TextLabel' VerticalAlignment='Center' RecognizesAccessKey='True'/></StackPanel></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsMouseOver' Value='True'/><Condition Property='IsChecked' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></MultiTrigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ToggleContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.96' ScaleY='0.96'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='ToggleContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.92' ScaleY='0.92'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <!-- Outline toggle (View > 목차 and its toolbar button): the same quiet outlined chrome as FormatViewToggle, but a plain Button whose checked look comes from Tag=Active (the app's existing active-tag convention). -->
 <Style x:Key='FormatViewButton' TargetType='Button'><Setter Property='FontFamily' Value='Segoe UI, Malgun Gothic'/><Setter Property='FontSize' Value='13'/><Setter Property='FontWeight' Value='Normal'/>
  <Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Height' Value='22'/><Setter Property='MinHeight' Value='22'/><Setter Property='MinWidth' Value='__SQUARE__'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Padding' Value='9,0,9,0'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
   <Border x:Name='Surface' RenderTransformOrigin='0.5,0.5' Background='Transparent' BorderBrush='{DynamicResource ButtonLine}' BorderThickness='1' CornerRadius='6' Padding='{TemplateBinding Padding}'><StackPanel x:Name='ToggleContent' HorizontalAlignment='Center' Margin='0,0,0,1' RenderTransformOrigin='0.5,0.5' Orientation='Horizontal' VerticalAlignment='Center'><ContentPresenter VerticalAlignment='Center' RecognizesAccessKey='True'/></StackPanel></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
    <Trigger Property='Tag' Value='Active'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsMouseOver' Value='True'/><Condition Property='Tag' Value='Active'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></MultiTrigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ToggleContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.96' ScaleY='0.96'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter TargetName='ToggleContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.92' ScaleY='0.92'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <!-- __SQUARE__x__SQUARE__ borderless icon toggle (find bar Aa): hover fill, ActiveFill/ActiveInk when on. -->
 <Style x:Key='SquareToggle' TargetType='CheckBox'><Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Width' Value='__SQUARE__'/><Setter Property='Height' Value='__SQUARE__'/><Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
   <Border x:Name='Surface' RenderTransformOrigin='0.5,0.5' Background='Transparent' CornerRadius='6'><ContentPresenter x:Name='ToggleContent' RenderTransformOrigin='0.5,0.5' VerticalAlignment='Center' HorizontalAlignment='Center'/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>
    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property='IsMouseOver' Value='True'/><Condition Property='IsChecked' Value='True'/></MultiTrigger.Conditions><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></MultiTrigger>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='ToggleContent' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.96' ScaleY='0.96'/></Setter.Value></Setter></Trigger>
    <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType='ToolTip'><Setter Property='Background' Value='{DynamicResource Paper}'/><Setter Property='Foreground' Value='{DynamicResource Ink}'/><Setter Property='Padding' Value='9,6'/></Style>
</ResourceDictionary>";
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        var markup=new System.Text.StringBuilder(xaml);
        markup.Replace("__CHEVRON__",ChevronGeometry).Replace("__CHEVRONSCALE__",SplitChevronScale.ToString(culture)).Replace("__CHEVRONSTROKE__",SplitChevronStroke.ToString(culture)).Replace("__SQUARE__",SquareSize.ToString(culture)).Replace("__SPLITPAD__",SplitSurfacePadding.ToString(culture));
        var resources=(ResourceDictionary)XamlReader.Parse(markup.ToString());
        ((Style)resources[typeof(TextBox)]).Setters.Add(new Setter(UIElement.RenderTransformProperty,CaptionBinding(true)));
        return resources;
    }
    // WPF cannot share formatted runs with mutable brushes, causing whole-paragraph reformatting.
    static readonly Dictionary<string,SolidColorBrush> paletteBrushes=new Dictionary<string,SolidColorBrush>(StringComparer.Ordinal);
    internal static SolidColorBrush Brush(string hex) {
        lock(paletteBrushes){
            SolidColorBrush brush;
            if(!paletteBrushes.TryGetValue(hex,out brush)){
                brush=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);brush.Freeze();paletteBrushes.Add(hex,brush);
            }
            return brush;
        }
    }
    internal static SolidColorBrush OutlineCurrentBrush(bool dark){return Brush(dark?"#2F4868":"#D6E6FF");}
    internal static SolidColorBrush PrintInlineCodeBrush(){return Brush("#D9E3F0");}
    internal static void ApplyDiffBrushes(ResourceDictionary resources,bool dark){
        resources["DiffAddBg"]=Brush(dark?"#274730":"#E6F7EC");
        resources["DiffDelBg"]=Brush(dark?"#55302E":"#FDECEC");
        resources["DiffAddWordBg"]=Brush(dark?"#2E6A3D":"#BCEAC9");
        resources["DiffDelWordBg"]=Brush(dark?"#853A36":"#F7C0C0");
        resources["DiffPadBg"]=Brush(dark?"#34373C":"#ECEEF1");
        resources["DiffFoldBg"]=Brush(dark?"#383838":"#ECEEF1");
        resources["DiffMarkAdd"]=Brush(dark?"#46A758":"#9AD8AC");
        resources["DiffMarkDel"]=Brush(dark?"#E5534B":"#EAA3A3");
        resources["DiffStatAdd"]=Brush(dark?"#7CE38B":"#2B6E43");
        resources["DiffStatDel"]=Brush(dark?"#FF817A":"#B53D3D");
    }
    internal static SolidColorBrush SolidBrush(byte a,byte r,byte g,byte b,bool freeze){var brush=new SolidColorBrush(Color.FromArgb(a,r,g,b));if(freeze)brush.Freeze();return brush;}
    internal static void ApplyThemeChromeBrushes(ResourceDictionary Resources,bool dark){
        Resources["PrimaryHover"]=Ui.Brush(dark?"#619ADE":"#1D4ED8");Resources["PrimaryPressed"]=Ui.Brush(dark?"#427FC5":"#1E40AF");Resources["PrimaryInk"]=Ui.Brush(dark?"#0F172A":"#FFFFFF");Resources["Danger"]=Ui.Brush(dark?"#FF6454":"#CC1111");Resources["CloseHover"]=Ui.Brush("#C42B1C");
        Resources["CommandStroke"]=1.25;Resources["OpenIconFill"]=dark?Brushes.Transparent:Ui.Brush("#FFF4D4");Resources["MoonIconFill"]=dark?Ui.Brush("#E8E8E8"):Brushes.Transparent;
        Resources["ActiveFill"]=Ui.Brush(dark?"#555555":"#CACCD0");Resources["ActiveHover"]=Resources["ActiveFill"];Resources["Pressed"]=Resources["ActiveFill"];
        Resources["SearchInk"]=Resources["Ink"];Resources["SearchMuted"]=Ui.Brush(dark?"#8F8F8F":"#6B7686");Resources["ActiveInk"]=Resources["Ink"];Resources["ButtonLine"]=Ui.Brush(dark?"#717171":"#A2ACBA");Resources["SearchLine"]=Resources["ButtonLine"];
        Resources["ScrollThumb"]=Ui.Brush(dark?"#7A8290":"#8F99A6");Resources["ScrollThumbHover"]=Resources["SearchMuted"];Resources["TableAddMark"]=Ui.Brush(dark?"#6CCB8F":"#1E8E3E");Resources["TableRemoveMark"]=Resources["Danger"];
        Resources["CheckLine"]=Resources["SearchMuted"];Resources["CheckOn"]=Ui.Brush(dark?"#4C8DFF":"#2563EB");Resources["CheckMark"]=Brushes.White;Resources[SystemColors.MenuBrushKey]=Resources["Paper"];Resources[SystemColors.MenuTextBrushKey]=Resources["Ink"];
    }
    internal static FrameworkElement HistoryIcon(bool redo){var canvas=new Canvas {Width=20,Height=20};var path=new Path {Data=Geometry.Parse("M6 5 L2.5 8.5 L6 12 M3 8.5 H11 Q17 8.5 17 14 V16"),StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};path.SetBinding(Shape.StrokeProperty,new Binding("Foreground"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(Button),1)});canvas.Children.Add(path);if(redo){canvas.RenderTransform=new ScaleTransform(-1,1);canvas.RenderTransformOrigin=new Point(.5,.5);}return new Viewbox {Width=20,Height=20,Child=canvas};}
    internal const string GridTag="G20";
    internal const double LabelSize=13;
    internal const double SquareSize=28;
    internal const double ButtonGap=0;
    internal const double RibbonIconWidth=24;
    internal const double RibbonLabelPadding=0;
    internal const double RibbonDividerGap=6;
    internal const double SplitSurfacePadding=2;
    internal const double RibbonIconLabelGap=3;
    internal static readonly FontFamily LabelFamily=new FontFamily("Segoe UI, Malgun Gothic");
    static readonly FontFamily japaneseFamily=new FontFamily("Yu Gothic UI, Meiryo UI, Segoe UI, Malgun Gothic"),simplifiedFamily=new FontFamily("Microsoft YaHei UI, Segoe UI, Malgun Gothic"),traditionalFamily=new FontFamily("Microsoft JhengHei UI, Segoe UI, Malgun Gothic");
    internal static FontFamily ChromeFamily(string language){switch(language){case "ja":return japaneseFamily;case "zh-CN":return simplifiedFamily;case "zh-TW":return traditionalFamily;default:return LabelFamily;}}
    internal const string KeepFontTag="KeepFont";
    internal static void ToolbarText(DependencyObject root){var element=root as FrameworkElement;ToolbarText(root,element==null?LabelFamily:element.TryFindResource("ChromeFont") as FontFamily??LabelFamily);}
    internal static readonly DependencyProperty ChromeTextChangedProperty=DependencyProperty.RegisterAttached("ChromeTextChanged",typeof(Action),typeof(Ui),new PropertyMetadata(null));
    internal static void SetChromeTextChanged(DependencyObject element,Action callback){element.SetValue(ChromeTextChangedProperty,callback);}
    internal static void ToolbarText(DependencyObject root,FontFamily font){ToolbarTextExcept(root,font,null);}
    [ThreadStatic] static Style toolbarLabel;
    internal static void ToolbarTextExcept(DependencyObject root,FontFamily font,DependencyObject styled){
        var scope=root as FrameworkElement;
        if(scope!=null&&!scope.Resources.Contains(typeof(TextBlock))){
            if(toolbarLabel==null){toolbarLabel=new Style(typeof(TextBlock));toolbarLabel.Setters.Add(new Setter(UIElement.RenderTransformProperty,CaptionBinding(false)));}
            scope.Resources[typeof(TextBlock)]=toolbarLabel;
        }
        ToolbarTextCore(root,font,styled);
        var hook=scope==null?null:scope.GetValue(ChromeTextChangedProperty) as Action;if(hook!=null)hook();
    }
    [ThreadStatic] static DataTemplate menuHeaderTemplate;
    static void ToolbarTextCore(DependencyObject root,FontFamily font,DependencyObject styled){
        if(root is Shape||IsGrid(root))return;
        TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);TextOptions.SetTextRenderingMode(root,TextRenderingMode.ClearType);RenderOptions.SetClearTypeHint(root,ClearTypeHint.Enabled);
        var menu=root as MenuItem;
        if(menu!=null&&menu.Parent is Menu&&menu.Header is string){
            if(menuHeaderTemplate==null){
                var header=new FrameworkElementFactory(typeof(AccessText));header.SetBinding(AccessText.TextProperty,new Binding());header.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);header.SetBinding(UIElement.RenderTransformProperty,CaptionBinding(false));
                menuHeaderTemplate=new DataTemplate {VisualTree=header};
            }
            if(menu.HeaderTemplate!=menuHeaderTemplate)menu.HeaderTemplate=menuHeaderTemplate;
        }
        var block=root as TextBlock;
        if(block!=null){
            var caption=CaptionBinding(false);
            if(BindingOperations.GetMultiBinding(block,UIElement.RenderTransformProperty)!=caption)BindingOperations.SetBinding(block,UIElement.RenderTransformProperty,caption);
        }
        System.Windows.Documents.TextElement.SetFontFamily(root,font);
        System.Windows.Documents.TextElement.SetFontSize(root,LabelSize);System.Windows.Documents.TextElement.SetFontWeight(root,FontWeights.Normal);
        foreach(object child in LogicalTreeHelper.GetChildren(root)){var node=child as DependencyObject;if(node==null||node==styled)continue;var nested=node as FrameworkElement;if(nested!=null&&(Object.Equals(nested.Tag,"HeadingText")||Object.Equals(nested.Tag,KeepFontTag)))continue;ToolbarTextCore(node,font,styled);}
    }
    [ThreadStatic] static MultiBinding fieldCaptionBinding,textCaptionBinding;
    internal static MultiBinding CaptionBinding(bool field){
        var cached=field?fieldCaptionBinding:textCaptionBinding;if(cached!=null)return cached;
        var binding=new MultiBinding {Converter=new ChromeInkConverter(),ConverterParameter=field?"field":null};
        binding.Bindings.Add(new Binding {RelativeSource=RelativeSource.Self});
        foreach(string property in new[]{"ActualHeight","Text","FontFamily","FontSize","FontWeight","FontStyle","FontStretch"})binding.Bindings.Add(new Binding(property){RelativeSource=RelativeSource.Self});
        if(field)fieldCaptionBinding=binding;else textCaptionBinding=binding;
        return binding;
    }
    internal static bool IsGrid(object content){var element=content as FrameworkElement;return element!=null&&Object.Equals(element.Tag,GridTag);}
    [ThreadStatic] static Binding inkBinding;
    static Binding InkBinding(){return inkBinding??(inkBinding=new Binding("Foreground"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ButtonBase),1)});}
    static readonly Dictionary<string,Geometry> iconGeometries=new Dictionary<string,Geometry>(StringComparer.Ordinal);
    static Geometry IconGeometry(string data){
        lock(iconGeometries){
            Geometry geometry;
            if(iconGeometries.TryGetValue(data,out geometry))return geometry;
            if(data.StartsWith("@24:",StringComparison.Ordinal)){
                var group=new GeometryGroup();group.Children.Add(Geometry.Parse(data.Substring(4)));group.Transform=new ScaleTransform(20/24.0,20/24.0);geometry=group;
            }else geometry=Geometry.Parse(data);
            geometry.Freeze();iconGeometries.Add(data,geometry);return geometry;
        }
    }
    static Path GridStroke(string data,double thickness,string resource){
        Geometry geometry=IconGeometry(data);
        var path=new Path {Data=geometry,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};Weight(path,thickness);TrackInkPath(path);
        if(resource==null)path.SetBinding(Shape.StrokeProperty,InkBinding());else path.SetResourceReference(Shape.StrokeProperty,resource);return path;
    }
    static readonly System.Collections.Generic.List<WeakReference> inkPaths=new System.Collections.Generic.List<WeakReference>();static double inkWeight=1;static bool inkDark;
    static int inkPathCollection;
    static void PruneInkPaths(int collection){inkPaths.RemoveAll(reference=>!reference.IsAlive);inkPathCollection=collection;}
    static void TrackInkPath(Path path){
        int collection=GC.CollectionCount(0);
        if(collection!=inkPathCollection)PruneInkPaths(collection);
        inkPaths.Add(new WeakReference(path));
    }
    static void Weight(Path path,double width){path.Tag=width;path.StrokeThickness=width*inkWeight;}
    internal static readonly DependencyProperty IconThemeAppliedProperty=DependencyProperty.RegisterAttached("IconThemeApplied",typeof(bool),typeof(Ui),new PropertyMetadata(false));
    static int inkEpoch;
    internal static readonly DependencyProperty IconThemeEpochProperty=DependencyProperty.RegisterAttached("IconThemeEpoch",typeof(int),typeof(Ui),new PropertyMetadata(0));
    internal static void SetIconTheme(bool dark,Window owner){
        bool applied=owner!=null&&(bool)owner.GetValue(IconThemeAppliedProperty);
        if(owner!=null&&applied==dark&&inkDark==dark&&(int)owner.GetValue(IconThemeEpochProperty)==inkEpoch)return;
        if(inkDark!=dark)inkEpoch++;
        inkWeight=dark?1.2:1;inkDark=dark;if(owner!=null){owner.SetValue(IconThemeAppliedProperty,dark);owner.SetValue(IconThemeEpochProperty,inkEpoch);}
        PruneInkPaths(GC.CollectionCount(0));
        for(int i=inkPaths.Count-1;i>=0;i--){
            var path=inkPaths[i].Target as Path;if(path==null)continue;
            if(owner!=null){var host=Window.GetWindow(path);if(host!=null&&!Object.ReferenceEquals(host,owner))continue;}
            if(path.Tag is double){double width=(double)path.Tag*inkWeight;if(path.StrokeThickness!=width)path.StrokeThickness=width;}
        }
    }
    internal static void ReapplyIconTheme(bool dark,Window owner){SetIconTheme(dark,owner);}
    internal const double IconScale=0.85,IconLine=1.25;
    static ScaleTransform FrozenScale(double scale){var result=new ScaleTransform(scale,scale);result.Freeze();return result;}
    static readonly ScaleTransform gridScale=FrozenScale(IconScale),topScale=FrozenScale(TopIconScale),toggleScale=FrozenScale(ToggleIconScale);
    static Canvas GridCanvas(params UIElement[] parts){var canvas=new Canvas {Width=20,Height=20,Tag=GridTag,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,LayoutTransform=gridScale};foreach(var part in parts)canvas.Children.Add(part);return canvas;}
    static Path GridFill(Geometry geometry){var path=new Path {Data=geometry};path.SetBinding(Shape.FillProperty,InkBinding());return path;}
    internal static FrameworkElement GridGlyph(string text,string face,FontStyle style,FontWeight weight,double size,double centerY,bool strike){
        string key=String.Format(System.Globalization.CultureInfo.InvariantCulture,"glyph:{0}|{1}|{2}|{3}|{4:R}|{5:R}",text,face,style,weight,size,centerY);
        Geometry geometry;
        lock(iconGeometries){
            if(!iconGeometries.TryGetValue(key,out geometry)){
                var typeface=new Typeface(new FontFamily(face),style,weight,FontStretches.Normal);var formatted=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,typeface,size,Brushes.Black,1.0);
                geometry=formatted.BuildGeometry(new Point(0,0));Rect bounds=geometry.Bounds;geometry.Transform=new TranslateTransform(10-bounds.Left-bounds.Width/2,centerY-bounds.Top-bounds.Height/2);
                geometry.Freeze();iconGeometries.Add(key,geometry);
            }
        }
        var canvas=GridCanvas(GridFill(geometry));if(strike)canvas.Children.Add(GridStroke("M3.5 10 H16.5",IconLine,null));return canvas;
    }
    internal static FrameworkElement ColorGlyph(Border swatch){
        var glyph=GridCanvas(GridStroke("M6.25 15 L11.5 3.5 L16.75 15 M8.3 10.5 H14.7",1.4,null));swatch.Width=11.5;swatch.Height=2.3;swatch.CornerRadius=new CornerRadius(.5);Canvas.SetLeft(swatch,5.75);Canvas.SetTop(swatch,17);glyph.Children.Add(swatch);return glyph;
    }
    /* Icon keylines: Lucide (ISC licence). */
    static string GridData(string key){switch(key){
        case "new":return "M3.5 2 H12 L16.5 6.5 V18 H3.5 Z M12 2 V6.5 H16.5";
        case "open":return "M2 17 V3.5 H7.5 L9.5 5.5 H16.5 V8 M2 17 H15.5 L18.5 8 H5 Z";
        case "save":return "M2.5 2.5 H13.5 L17.5 6.5 V17.5 H2.5 Z M6 2.5 V7 H12.5 V2.5 M5.5 17.5 V11.5 H14.5 V17.5";
        case "type":return "@24:M5 7.5 V5 H19 V7.5 M12 5 V19 M9 19 H15";
        case "listNumber":return "@24:M3.5 5.5 L5.5 4 V10.5 M3.5 14.5 C3.5 13 7.5 12.5 7.5 15 C7.5 16.5 3.5 18 3.5 20 H7.5 M11 6.5 H21 M11 12 H21 M11 17.5 H21";
        case "find":return "M13.5 8 A5.5 5.5 0 1 1 2.5 8 A5.5 5.5 0 1 1 13.5 8 M12 12 L18 18";
        case "replace":return "M2.5 6 H17 L13 2 M17 6 V9 M17.5 14 H3 L7 18 M3 14 V11";
        case "selection":return "M2.65 8.00 V3.88 H6.76 M13.24 3.88 H17.35 V8.00 M17.35 14.47 V18.58 H13.24 M6.76 18.58 H2.65 V14.47 M6.47 9.17 H13.53 M6.47 13.29 H11.18";
        case "edit":return "M4 13.5 L12.5 5 L16 8.5 L7.5 17 L3 18 Z M11.5 6 L15 9.5 M14 3.5 L15 2.5 Q16 1.5 17 2.5 L18 3.5 Q19 4.5 18 5.5 L17 6.5";
        case "dark":return "M17.45 10.84 A7.5 7.5 0 1 1 9.16 2.55 A5.1 5.1 0 0 0 17.45 10.84 Z";
        case "close":return "@24:M17.5 6.5 L6.5 17.5 M6.5 6.5 L17.5 17.5";
        case "print":return "M6 6.5 V2.5 H14 V6.5 M5 15 H2.5 V8 Q2.5 6.5 4 6.5 H16 Q17.5 6.5 17.5 8 V15 H15 M5.5 12 H14.5 V18 H5.5 Z M14.5 9 H15.5";
        case "undo":return "@24:M9 14 L4 9 L9 4 M4 9 H14.5 A5.5 5.5 0 0 1 20 14.5 A5.5 5.5 0 0 1 14.5 20 H11";
        case "redo":return "@24:M15 14 L20 9 L15 4 M20 9 H9.5 A5.5 5.5 0 0 0 4 14.5 A5.5 5.5 0 0 0 9.5 20 H13";
        case "check":return "@24:M5 3 H19 A2 2 0 0 1 21 5 V19 A2 2 0 0 1 19 21 H5 A2 2 0 0 1 3 19 V5 A2 2 0 0 1 5 3 Z M7.5 12 L10.5 15 L16.5 9";
        case "quote":return "@24:M4 5 V19 M8.5 6 H20 M8.5 12 H20 M8.5 18 H16";
        case "rule":return "@24:M3 5 H16 M3 12 H6 M10.5 12 H13.5 M18 12 H21 M3 19 H16";
        case "code":return "@24:M18 16 L22 12 L18 8 M6 8 L2 12 L6 16 M14.5 4 L9.5 20";
        case "copy":return "@24:"+CopyIconData;
        case "copied":return "@24:"+CopyCheckData;
        case "inlineCode":return "@24:M16 18 L22 12 L16 6 M8 6 L2 12 L8 18";
        case "link":return "@24:M10 13 A5 5 0 0 0 17.54 13.54 L20.54 10.54 A5 5 0 0 0 13.47 3.47 L11.75 5.18 M14 11 A5 5 0 0 0 6.46 10.46 L3.46 13.46 A5 5 0 0 0 10.53 20.53 L12.24 18.82";
        case "inline":return "M5.5 4 H14.5 Q17 4 17 6.5 V13.5 Q17 16 14.5 16 H5.5 Q3 16 3 13.5 V6.5 Q3 4 5.5 4 Z M7.25 7.5 L8.75 10.5 M11.25 7.5 L12.75 10.5";
        case "highlight":return "@24:M15 3.6 L20.4 9 L11.4 18 L6 12.6 Z M6.3 12.9 L4.5 19.2 L11.1 17.7 M13.8 20.4 H20.7";
        case "image":return "@24:M5 3 H19 A2 2 0 0 1 21 5 V19 A2 2 0 0 1 19 21 H5 A2 2 0 0 1 3 19 V5 A2 2 0 0 1 5 3 Z M11 9 A2 2 0 1 1 7 9 A2 2 0 1 1 11 9 Z M21 15 L17.914 11.914 A2 2 0 0 0 15.086 11.914 L6 21";
        case "table":return "@24:M5 3 H19 A2 2 0 0 1 21 5 V19 A2 2 0 0 1 19 21 H5 A2 2 0 0 1 3 19 V5 A2 2 0 0 1 5 3 Z M3 9 H21 M3 15 H21 M9 3 V21 M15 3 V21";
        case "menu":return "@24:M4 12 H20 M4 6 H20 M4 18 H20";
        case "alignL":return "@24:M21 6 H3 M15 12 H3 M17 18 H3";
        case "alignC":return "@24:M21 6 H3 M17 12 H7 M19 18 H5";
        case "alignR":return "@24:M21 6 H3 M21 12 H9 M21 18 H7";
        case "up":return "@24:M5 12 L12 5 L19 12 M12 19 V5";
        case "down":return "@24:M12 5 V19 M19 12 L12 19 L5 12";
        case "source":return "@24:M8 3 H7 A2 2 0 0 0 5 5 V10 A2 2 0 0 1 3 12 A2 2 0 0 1 5 14 V19 A2 2 0 0 0 7 21 H8 M16 21 H17 A2 2 0 0 0 19 19 V14 A2 2 0 0 1 21 12 A2 2 0 0 1 19 10 V5 A2 2 0 0 0 17 3 H16";
        case "sourceMark":return "M1.6 2 H10.4 A1 1 0 0 1 11.4 3 V9 A1 1 0 0 1 10.4 10 H1.6 A1 1 0 0 1 0.6 9 V3 A1 1 0 0 1 1.6 2 Z M2.7 8 V4 L4.35 5.9 L6 4 V8 M8.6 4 V7.8 M7.3 6.5 L8.6 7.9 L9.9 6.5";
        case "sourceBraceA":return "M2.57 1.5 H1.57 C1.07 1.5 0.57 2 0.57 3 V4.5 C0.57 5.2 0.07 5.7 -0.43 6 C0.07 6.3 0.57 6.8 0.57 7.5 V9 C0.57 10 1.07 10.5 1.57 10.5 H2.57 M9.35 1.5 H10.35 C10.85 1.5 11.35 2 11.35 3 V4.5 C11.35 5.2 11.85 5.7 12.35 6 C11.85 6.3 11.35 6.8 11.35 7.5 V9 C11.35 10 10.85 10.5 10.35 10.5 H9.35 M3.12 6 A0.3 0.3 0 1 0 3.72 6 A0.3 0.3 0 1 0 3.12 6 M5.52 6 A0.3 0.3 0 1 0 6.12 6 A0.3 0.3 0 1 0 5.52 6 M7.92 6 A0.3 0.3 0 1 0 8.52 6 A0.3 0.3 0 1 0 7.92 6";
        case "sourceBraceB":return "M4.2 4.7 A1.8 1.8 0 0 1 7.8 4.7 V7.3 A1.8 1.8 0 0 1 4.2 7.3 Z M6.4 2.95 V2.2 C6.4 1.7 6.7 1.5 7.2 1.5 H8.6 C9.6 1.5 10.4 2.3 10.4 3.3 V4.6 C10.4 5.3 10.9 5.8 11.6 6 C10.9 6.2 10.4 6.7 10.4 7.4 V8.7 C10.4 9.7 9.6 10.5 8.6 10.5 H6.6 M5.6 9.05 V9.8 C5.6 10.3 5.3 10.5 4.8 10.5 H3.4 C2.4 10.5 1.6 9.7 1.6 8.7 V7.4 C1.6 6.7 1.1 6.2 0.4 6 C1.1 5.8 1.6 5.3 1.6 4.6 V3.3 C1.6 2.3 2.4 1.5 3.4 1.5 H5.4";
        case "sourceDoc":return "M2.2 1 H9.8 A1 1 0 0 1 10.8 2 V10 A1 1 0 0 1 9.8 11 H2.2 A1 1 0 0 1 1.2 10 V2 A1 1 0 0 1 2.2 1 Z M5.2 2.8 H4.7 A0.9 0.9 0 0 0 3.8 3.7 V5.3 A0.7 0.7 0 0 1 3.1 6 A0.7 0.7 0 0 1 3.8 6.7 V8.3 A0.9 0.9 0 0 0 4.7 9.2 H5.2 M6.8 2.8 H7.3 A0.9 0.9 0 0 1 8.2 3.7 V5.3 A0.7 0.7 0 0 0 8.9 6 A0.7 0.7 0 0 0 8.2 6.7 V8.3 A0.9 0.9 0 0 1 7.3 9.2 H6.8";
        case "txtDoc":return "M7.4 1 H3 A1 1 0 0 0 2 2 V10 A1 1 0 0 0 3 11 H9 A1 1 0 0 0 10 10 V3.6 Z M7.4 1 V3.6 H10 M4 5.6 H8 M4 7.4 H8 M4 9.2 H6.6";
        case "txtT":return "M1.5 3 V1.5 H10.5 V3 M6 1.5 V10.5 M4 10.5 H8";
        case "sourcePage":return "M8.4 1.2 H3.6 A1.2 1.2 0 0 0 2.4 2.4 V12 A1.2 1.2 0 0 0 3.6 13.2 H10.8 A1.2 1.2 0 0 0 12 12 V4.8 Z M8.4 1.2 V4.8 H12 M6 6 H5.6 A0.8 0.8 0 0 0 4.8 6.8 V8.2 A0.8 0.8 0 0 1 4 9 A0.8 0.8 0 0 1 4.8 9.8 V11.2 A0.8 0.8 0 0 0 5.6 12 H6 M8.4 6 H8.8 A0.8 0.8 0 0 1 9.6 6.8 V8.2 A0.8 0.8 0 0 0 10.4 9 A0.8 0.8 0 0 0 9.6 9.8 V11.2 A0.8 0.8 0 0 1 8.8 12 H8.4";
        case "sourceCode":return "M4.8 3 L1.2 6.6 L4.8 10.2 M11.2 3 L14.8 6.6 L11.2 10.2 M9.2 0.6 L6.8 12.6";
        case "markdown":return "M3.5 4 H16.5 A1.5 1.5 0 0 1 18 5.5 V14.5 A1.5 1.5 0 0 1 16.5 16 H3.5 A1.5 1.5 0 0 1 2 14.5 V5.5 A1.5 1.5 0 0 1 3.5 4 Z M5 13 V7 L7.5 10 L10 7 V13 M14 7 V13 M12 11 L14 13 L16 11";
        case "paragraph":return "@24:M5 3 H19 A2 2 0 0 1 21 5 V10 H3 V5 A2 2 0 0 1 5 3 Z M9 3 V10 M15 3 V10 M3 15.5 H21 M3 20.5 H14";
        case "chevron":return "M7.2 8 L10 12 L12.8 8";
        case "more":return "M3.5 3.5 L9 10 L3.5 16.5 M9.5 3.5 L15 10 L9.5 16.5";
    }return null;}
    internal const string RowTableBase="@24:M5 3 H19 A2 2 0 0 1 21 5 V11 H3 V5 A2 2 0 0 1 5 3 Z M3 7 H21 M12 3 V11";
    internal const string ColumnTableBase="@24:M5 3 H11 V21 H5 A2 2 0 0 1 3 19 V5 A2 2 0 0 1 5 3 Z M3 12 H11 M7 3 V21";
    internal const string MoveTableBase="@24:M19 3 H13 V21 H19 A2 2 0 0 0 21 19 V5 A2 2 0 0 0 19 3 Z M13 12 H21 M17 3 V21";
    static string[] GridTableData(string key){switch(key){
        case "rowAdd":return new string[]{RowTableBase,"@24:M12 14.5 V21.5 M8.5 18 H15.5","TableAddMark"};
        case "rowRemove":return new string[]{RowTableBase,"@24:M8.5 18 H15.5","Danger"};
        case "colAdd":return new string[]{ColumnTableBase,"@24:M14.5 12 H21.5 M18 8.5 V15.5","TableAddMark"};
        case "colRemove":return new string[]{ColumnTableBase,"@24:M14.5 12 H21.5","Danger"};
        case "tableDelete":return new string[]{RowTableBase,"@24:M14.5 14.5 L21.5 21.5 M21.5 14.5 L14.5 21.5","Danger"};
        case "tableOutdent":return new string[]{MoveTableBase,"@24:M9.5 12 H2.5 M6 8.5 L2.5 12 L6 15.5",null};
        case "tableIndent":return new string[]{MoveTableBase,"@24:M2.5 12 H9.5 M6 8.5 L9.5 12 L6 15.5",null};
    }return null;}
    internal static FrameworkElement TableMoveIcon(bool indent){return GridIcon(indent?"tableIndent":"tableOutdent");}
    internal static FrameworkElement PinIcon(double scale,out Path body){
        body=GridStroke("M8.125 2.5 H11.875 V8.125 L15 11.875 H5 L8.125 8.125 Z",1.1/scale,null);
        body.Fill=Brushes.Transparent;
        var lines=GridStroke("M6.25 2.5 H13.75 M10 11.875 V18.75",1.1/scale,null);
        var rotation=new RotateTransform(45,10,10);
        var boundsGroup=new GeometryGroup();boundsGroup.Children.Add(body.Data);boundsGroup.Children.Add(lines.Data);boundsGroup.Transform=rotation;
        Rect bounds=boundsGroup.Bounds;
        var transform=new TransformGroup();transform.Children.Add(rotation);
        if(!bounds.IsEmpty)transform.Children.Add(new TranslateTransform(10-(bounds.Left+bounds.Width/2),10-(bounds.Top+bounds.Height/2)));
        body.RenderTransform=transform;lines.RenderTransform=transform;
        var icon=GridCanvas(body,lines);icon.LayoutTransform=new ScaleTransform(scale,scale);return icon;
    }
    internal static FrameworkElement GridIcon(string key){
        if(key=="pin"){Path body;return PinIcon(IconScale,out body);}
        if(key=="underline")return GridCanvas(GridStroke("M5.45 4.6 V11.8 A4.55 4.5 0 0 0 14.55 11.8 V4.6",1.65,null),GridStroke("M4.1 19.4 H15.9",1.5,null));
        if(key=="bold")return GridGlyph("B","Segoe UI",FontStyles.Normal,FontWeights.Bold,19,10,false);
        if(key=="italic")return GridGlyph("I","Georgia",FontStyles.Italic,FontWeights.Normal,19.5,10,false);
        if(key=="strike")return GridGlyph("S","Segoe UI",FontStyles.Normal,FontWeights.Normal,19,10,true);
        if(key=="case")return GridGlyph("Aa","Segoe UI",FontStyles.Normal,FontWeights.Normal,19.5,10.8,false);
        string[] pair=GridTableData(key);if(pair!=null)return GridCanvas(GridStroke(pair[0],IconLine,null),GridStroke(pair[1],1.75,pair[2]));
        if(key=="listBullet")return GridCanvas(GridStroke("@24:M9.5 6 H20.5 M9.5 12 H20.5 M9.5 18 H20.5",IconLine,null),GridStroke("@24:M4.5 6 H4.51 M4.5 12 H4.51 M4.5 18 H4.51",2.6,null));
        if(key=="regex")return GridCanvas(GridStroke("@24:M7 19.8 H7.01",3.8,null),GridStroke("@24:M15.99 5.43 V16.18 M11.34 8.11 L20.64 13.49 M11.34 13.49 L20.64 8.11",IconLine,null));
        if(key=="selection")return GridCanvas(GridStroke(GridData("selection"),1.35,null));
        string data=GridData(key);if(data==null){key="chevron";data=GridData("chevron");}
        var line=GridStroke(data,IconLine,null);if(key=="open")line.SetResourceReference(Shape.FillProperty,"OpenIconFill");if(key=="dark")line.SetResourceReference(Shape.FillProperty,"MoonIconFill");return GridCanvas(line);
    }
    internal const double CloseInk=9;
    internal const double RightEdge=8;
    internal static double FitTarget(string key){switch(key){case "find":case "replace":case "up":case "down":case "table":case "image":case "check":case "save":case "highlight":case "inline":return 15;}return 16;}
    static Path FittedStroke(string data,string key){
        var path=GridStroke(data,1.5,null);if(key=="close"||key=="chevron")return path;
        double angle=key=="link"?-45:0;var group=new GeometryGroup();group.Children.Add(path.Data);group.Transform=new RotateTransform(angle,10,10);Rect box=group.Bounds;double extent=System.Math.Max(box.Width,box.Height);if(box.IsEmpty||extent<=0)return path;
        double scale=(FitTarget(key)-1.5)/extent,cx=box.X+box.Width/2,cy=box.Y+box.Height/2;var fit=new TransformGroup();fit.Children.Add(new RotateTransform(angle,10,10));fit.Children.Add(new ScaleTransform(scale,scale,cx,cy));fit.Children.Add(new TranslateTransform(10-cx,10-cy));group.Transform=fit;path.Data=group;return path;
    }
    internal const double TopIconScale=0.75;
    internal static FrameworkElement Icon(string name){if(name=="down")return Chevron();var icon=GridIcon(name) as Canvas;if(icon==null)return GridIcon(name);icon.LayoutTransform=topScale;foreach(UIElement part in icon.Children){var path=part as Path;if(path!=null&&path.Tag is double)Weight(path,(double)path.Tag*IconScale/TopIconScale);}return icon;}
    internal const double ToggleIconScale=0.65;
    internal static FrameworkElement ToggleIcon(string name){var icon=GridIcon(name) as Canvas;if(icon==null)return GridIcon(name);icon.LayoutTransform=toggleScale;foreach(UIElement part in icon.Children){var path=part as Path;if(path!=null&&path.Tag is double)Weight(path,(double)path.Tag*IconScale/ToggleIconScale);}return icon;}
    internal static FrameworkElement SizedIcon(string name,double scale){var icon=GridIcon(name) as Canvas;if(icon==null)return GridIcon(name);icon.LayoutTransform=new ScaleTransform(scale,scale);foreach(UIElement part in icon.Children){var path=part as Path;if(path!=null&&path.Tag is double)Weight(path,(double)path.Tag*IconScale/scale);}return icon;}
    internal static FrameworkElement InkSizedIcon(string name,double height){
        double scale=(height-IconLine*IconScale)/12;var icon=(Canvas)SizedIcon(name,scale);
        Rect bounds=Rect.Empty;foreach(UIElement part in icon.Children){var path=part as Path;if(path!=null)bounds.Union(path.Data.GetRenderBounds(new Pen(Brushes.Black,IconLine*IconScale/scale){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round}));}
        var slot=new Canvas {Width=bounds.Width*scale,Height=height,VerticalAlignment=VerticalAlignment.Center};Canvas.SetLeft(icon,-bounds.Left*scale);Canvas.SetTop(icon,-bounds.Top*scale);slot.Children.Add(icon);return slot;
    }
    internal static FrameworkElement MenuSourceIcon(){
        var geometry=IconGeometry(GridData("sourceBraceA")).Clone();double fit=15/10.78;
        var place=new TransformGroup();place.Children.Add(new ScaleTransform(fit,fit));place.Children.Add(new TranslateTransform(2.5-0.57*fit,10-6*fit));geometry.Transform=place;
        var line=GridStroke("M0 0",IconLine,null);line.Data=geometry;return GridCanvas(line);
    }
    internal static FrameworkElement CenteredInkIcon(string name,double height,double nudge){
        var slot=(Canvas)InkSizedIcon(name,height);var icon=(Canvas)slot.Children[0];
        double scale=(height-IconLine*IconScale)/12;Rect bounds=Rect.Empty;foreach(UIElement part in icon.Children){var path=part as Path;if(path!=null)bounds.Union(path.Data.GetRenderBounds(new Pen(Brushes.Black,IconLine*IconScale/scale){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round}));}
        Canvas.SetTop(icon,-bounds.Top*scale+(height-bounds.Height*scale)/2+nudge);return slot;
    }
    internal static ContentControl SplitButton(Button main,Button arrow,double height){
        foreach(var part in new[]{main,arrow}){part.SetResourceReference(FrameworkElement.StyleProperty,"ToolbarSplitPart");part.BorderThickness=new Thickness(0);part.Margin=new Thickness(0);part.Height=part.MinHeight=height;part.MinWidth=0;}
        main.Padding=new Thickness(0);arrow.Content=TightChevron();arrow.Padding=new Thickness(0);arrow.HorizontalContentAlignment=HorizontalAlignment.Center;arrow.VerticalContentAlignment=VerticalAlignment.Center;
        arrow.Width=SplitArrowWidth;arrow.MinWidth=SplitArrowWidth;
        var divider=new Border {Width=1,Height=System.Math.Max(10,height-10),VerticalAlignment=VerticalAlignment.Center,Opacity=0,IsHitTestVisible=false};divider.SetResourceReference(Border.BackgroundProperty,"Line");
        var row=new StackPanel {Orientation=Orientation.Horizontal};row.Children.Add(main);row.Children.Add(divider);row.Children.Add(arrow);
        var pair=new ContentControl {Content=row,Height=height,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(ButtonGap,0,ButtonGap,0),Tag="ToolbarSplit"};pair.SetResourceReference(FrameworkElement.StyleProperty,"ToolbarSplit");
        pair.MouseEnter+=delegate{divider.Opacity=1;};pair.MouseLeave+=delegate{divider.Opacity=0;};return pair;
    }
    internal const double SplitArrowWidth=12;
    static CustomPopupPlacement[] DropdownPoint(Size popup,Size target,Point offset){return new CustomPopupPlacement[]{new CustomPopupPlacement(new Point(0,target.Height),PopupPrimaryAxis.Horizontal),new CustomPopupPlacement(new Point(0,-popup.Height),PopupPrimaryAxis.Horizontal)};}
    internal static void Dropdown(FrameworkElement target,ContextMenu menu){menu.PlacementTarget=target;menu.Placement=PlacementMode.Custom;menu.HorizontalOffset=0;menu.VerticalOffset=0;menu.PlacementRectangle=Rect.Empty;menu.CustomPopupPlacementCallback=DropdownPoint;}
    internal static void Dropdown(FrameworkElement target,Popup popup){popup.PlacementTarget=target;popup.Placement=PlacementMode.Custom;popup.HorizontalOffset=0;popup.VerticalOffset=0;popup.PlacementRectangle=Rect.Empty;popup.CustomPopupPlacementCallback=DropdownPoint;}
#if PROBES
    static Brush menuSurface,menuLine,menuInk;
    internal static Brush MenuSurface {get{return menuSurface??(menuSurface=MainWindow.ThemeToken("Paper",true));}}
    internal static Brush MenuLine {get{return menuLine??(menuLine=MainWindow.ThemeToken("Line",true));}}
    internal static Brush MenuInk {get{return menuInk??(menuInk=MainWindow.ThemeToken("Ink",true));}}
#endif
    static ControlTemplate darkMenuTemplate,darkTopMenuItemTemplate,darkSubMenuItemTemplate;
    static Style darkSubMenuItemStyle,darkTopMenuItemStyle,darkSeparatorStyle;
    const string MenuPopupXaml="<Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsSubmenuOpen}' Placement='Right' HorizontalOffset='-4' VerticalOffset='-3' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>"
        +"<Border x:Name='SubmenuBorder' Background='{DynamicResource Paper}' BorderBrush='{DynamicResource Line}' BorderThickness='1' CornerRadius='5' Padding='3'>"
        +"<ScrollViewer x:Name='SubmenuScrollViewer' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'>"
        +"<StackPanel IsItemsHost='True' Grid.IsSharedSizeScope='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer></Border></Popup>";
    const string MenuXamlHead="<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>";
    internal static ControlTemplate DarkMenuTemplate(){
        if(darkMenuTemplate==null){
            string xaml="<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ContextMenu'>"
                +"<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='5' Padding='{TemplateBinding Padding}'>"
                +"<ScrollViewer x:Name='ContextMenuScrollViewer' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled' Focusable='False'>"
                +"<StackPanel IsItemsHost='True' Grid.IsSharedSizeScope='True' KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer></Border></ControlTemplate>";
            darkMenuTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }
        return darkMenuTemplate;
    }
    internal static ControlTemplate DarkSubMenuItemTemplate(){
        if(darkSubMenuItemTemplate==null){
            string xaml=MenuXamlHead
                +"<Grid><Border x:Name='ItemSurface' Background='{TemplateBinding Background}' CornerRadius='4'/>"
                +"<Grid Margin='0,2,0,2'><Grid.ColumnDefinitions><ColumnDefinition Width='Auto' MinWidth='22' SharedSizeGroup='MenuItemIconColumnGroup'/><ColumnDefinition Width='13'/><ColumnDefinition Width='Auto' SharedSizeGroup='MenuTextColumnGroup'/><ColumnDefinition Width='30'/><ColumnDefinition Width='Auto' SharedSizeGroup='MenuItemIGTColumnGroup'/><ColumnDefinition Width='20'/></Grid.ColumnDefinitions>"
                +"<Grid Grid.Column='0' Width='18' Height='18' HorizontalAlignment='Center' VerticalAlignment='Center'>"
                +"<ContentPresenter x:Name='ItemIcon' ContentSource='Icon' HorizontalAlignment='Center' VerticalAlignment='Center'/>"
                +"<Path x:Name='ItemCheck' Data='M 2,7 L 6,11 L 14,3' Stroke='{DynamicResource Accent}' StrokeThickness='1.7' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>"
                +"<ContentPresenter x:Name='HeaderHost' Grid.Column='2' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center' HorizontalAlignment='Stretch'/>"
                +"<TextBlock x:Name='InputGestureText' Grid.Column='4' Text='{TemplateBinding InputGestureText}' Foreground='{DynamicResource Muted}' VerticalAlignment='Center'/>"
                +"<Path x:Name='Arrow' Grid.Column='5' Data='M 0,0 L 4,4 L 0,8' Stroke='{DynamicResource Ink}' StrokeThickness='1.3' Visibility='Collapsed' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,6,0'/></Grid>"
                +MenuPopupXaml+"</Grid>"
                +"<ControlTemplate.Triggers>"
                +"<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='ItemSurface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>"
                +"<Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='ItemSurface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>"
                +"<Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='{DynamicResource SearchMuted}'/><Setter TargetName='InputGestureText' Property='Foreground' Value='{DynamicResource SearchMuted}'/><Setter TargetName='Arrow' Property='Stroke' Value='{DynamicResource SearchMuted}'/></Trigger>"
                +"<Trigger Property='IsChecked' Value='True'><Setter TargetName='ItemCheck' Property='Visibility' Value='Visible'/><Setter TargetName='ItemIcon' Property='Visibility' Value='Collapsed'/></Trigger>"
                +"<Trigger Property='Role' Value='SubmenuHeader'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>"
                +"</ControlTemplate.Triggers></ControlTemplate>";
            darkSubMenuItemTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }
        return darkSubMenuItemTemplate;
    }
    internal static ControlTemplate DarkTopMenuItemTemplate(){
        if(darkTopMenuItemTemplate==null){
            string xaml=MenuXamlHead
                +"<Grid><Border x:Name='ItemSurface' Background='{TemplateBinding Background}' CornerRadius='6'/>"
                +"<Grid Margin='1'><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>"
                +"<ContentPresenter x:Name='ItemIcon' ContentSource='Icon' Margin='3' VerticalAlignment='Center'/>"
                +"<ContentPresenter x:Name='HeaderHost' Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' Margin='{TemplateBinding Padding}' VerticalAlignment='Center' HorizontalAlignment='Center'/></Grid>"
                +MenuPopupXaml+"</Grid>"
                +"<ControlTemplate.Triggers>"
                +"<Trigger Property='Icon' Value='{x:Null}'><Setter TargetName='ItemIcon' Property='Visibility' Value='Collapsed'/></Trigger>"
                +"<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='ItemSurface' Property='Background' Value='{DynamicResource Hover}'/></Trigger>"
                +"<Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='ItemSurface' Property='Background' Value='{DynamicResource ActiveFill}'/></Trigger>"
                +"<Trigger Property='IsEnabled' Value='False'><Setter Property='Foreground' Value='{DynamicResource SearchMuted}'/></Trigger>"
                +"<Trigger Property='Role' Value='TopLevelHeader'><Setter TargetName='PART_Popup' Property='Placement' Value='Bottom'/><Setter TargetName='PART_Popup' Property='HorizontalOffset' Value='0'/><Setter TargetName='PART_Popup' Property='VerticalOffset' Value='0'/></Trigger>"
                +"</ControlTemplate.Triggers></ControlTemplate>";
            darkTopMenuItemTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }
        return darkTopMenuItemTemplate;
    }
    internal static Style DarkTopMenuItemStyle(){
        if(darkTopMenuItemStyle==null){
            var style=new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
            style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty,28.0));
            style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,0,8,0)));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.TemplateProperty,DarkTopMenuItemTemplate()));
            darkTopMenuItemStyle=style;
        }
        return darkTopMenuItemStyle;
    }
    internal static Style DarkSubMenuItemStyle(){
        if(darkSubMenuItemStyle==null){
            var style=new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
            style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
            style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(0)));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.TemplateProperty,DarkSubMenuItemTemplate()));
            darkSubMenuItemStyle=style;
        }
        return darkSubMenuItemStyle;
    }
    internal static Style DarkSeparatorStyle(){
        if(darkSeparatorStyle==null){
            var style=new Style(typeof(Separator));
            var template=new ControlTemplate(typeof(Separator));var border=new FrameworkElementFactory(typeof(Border));
            border.SetValue(FrameworkElement.HeightProperty,1.0);border.SetValue(FrameworkElement.MarginProperty,new Thickness(8,4,8,4));border.SetResourceReference(Border.BackgroundProperty,"Line");border.SetValue(UIElement.SnapsToDevicePixelsProperty,true);
            template.VisualTree=border;
            style.Setters.Add(new Setter(Control.TemplateProperty,template));
            darkSeparatorStyle=style;
        }
        return darkSeparatorStyle;
    }
    internal static void Square(Button button){button.Width=SquareSize;button.Height=SquareSize;button.MinWidth=SquareSize;button.MinHeight=SquareSize;button.Padding=new Thickness(0);button.Margin=new Thickness(ButtonGap,0,ButtonGap,0);button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;button.VerticalAlignment=VerticalAlignment.Center;}
    internal static void NarrowRibbonSquare(Button button){Square(button);button.Width=button.MinWidth=RibbonIconWidth;}
    internal static void TopSquare(Button button){Square(button);button.Width=button.MinWidth=22;button.Height=button.MinHeight=22;button.Margin=new Thickness(1,0,7,0);}
    internal static void ToggleChrome(Button button,bool square){Square(button);button.FontSize=LabelSize;button.FontWeight=FontWeights.Normal;button.BorderThickness=new Thickness(1);button.SetResourceReference(Control.BorderBrushProperty,"ButtonLine");button.Focusable=false;button.Height=22;button.MinHeight=22;if(square){button.Width=22;button.MinWidth=22;button.Padding=new Thickness(2);button.Margin=new Thickness(3,0,3,0);}else{button.Width=Double.NaN;button.MinWidth=SquareSize;button.Padding=new Thickness(7,0,10,0);}}
    internal const double CompactToggleHostWidth=520;
    internal const double CompactToggleBox=23;
    internal static void CompactToggleLabel(Control toggle,bool compact){
        if(toggle==null)return;
        if(compact){toggle.Padding=new Thickness(0);toggle.MinWidth=CompactToggleBox;}
        else{toggle.ClearValue(Control.PaddingProperty);toggle.ClearValue(FrameworkElement.MinWidthProperty);}
        var check=toggle as CheckBox;
        if(check!=null){
            check.ApplyTemplate();var template=check.Template;
            var label=template==null?null:template.FindName("TextLabel",check) as UIElement;
            if(label!=null)label.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            var glyph=template==null?null:template.FindName("SourceGlyph",check) as FrameworkElement;
            if(glyph!=null)glyph.Margin=compact?new Thickness(0):new Thickness(0,0,4,0);
            return;
        }
        var content=toggle as ContentControl;var row=content==null?null:content.Content as Panel;
        if(row==null)return;
        for(int i=0;i<row.Children.Count;i++){
            var block=row.Children[i] as TextBlock;
            if(block!=null){block.Visibility=compact?Visibility.Collapsed:Visibility.Visible;continue;}
            var glyph=row.Children[i] as FrameworkElement;
            if(glyph!=null)glyph.Margin=compact?new Thickness(0):(glyph.Tag is Thickness?(Thickness)glyph.Tag:new Thickness(0,0,4,0));
        }
    }
    internal static FrameworkElement QuoteIcon(){var icon=new Grid {Width=16,Height=16};var path=new Path {Data=Geometry.Parse("M 2,2 V 14 M 6.5,4.5 H 14 M 6.5,8 H 14 M 6.5,11.5 H 11"),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};path.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static FrameworkElement CodeIcon(){var icon=new Grid {Width=16,Height=16};var path=new Path {Data=Geometry.Parse("M 5,3.5 L 1,8 L 5,12.5 M 11,3.5 L 15,8 L 11,12.5 M 9.3,2.5 L 6.7,13.5"),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};path.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static FrameworkElement InlineCodeIcon(){return GridIcon("inlineCode");}
    internal static FrameworkElement CloseIcon(){var path=new Path {Data=Geometry.Parse("M 0.75,0.75 L 11.25,11.25 M 11.25,0.75 L 0.75,11.25"),Width=12,Height=12,Margin=new Thickness(0,0,-1.2,0),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};path.SetBinding(Shape.StrokeProperty,new Binding("Foreground"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(Button),1)});return path;}
    internal static FrameworkElement StrikeIcon(){var icon=new Grid {Width=18,Height=18};icon.Children.Add(new TextBlock {Text="S",FontFamily=new FontFamily("Segoe UI"),FontSize=14,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});var line=new Border {Height=1,Margin=new Thickness(1,0,1,0),VerticalAlignment=VerticalAlignment.Center};line.SetResourceReference(Border.BackgroundProperty,"Ink");icon.Children.Add(line);return icon;}
    internal static FrameworkElement CheckboxIcon(){var icon=new Grid {Width=15,Height=15};var path=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 2,2 L 13,2 L 13,13 L 2,13 Z M 4,7 L 6.5,10 L 11,5"),StrokeThickness=1.25,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Fill=Brushes.Transparent};path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static FrameworkElement RuleIcon(){var icon=new Grid {Width=18,Height=18};var path=new Path {Data=Geometry.Parse("M 2,9 L 16,9"),StrokeThickness=1.5};path.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static FrameworkElement OutlineIcon(){
        var icon=new Canvas {Width=16,Height=16};
        var lines=new Path {Data=IconGeometry("M 5.5,4.5 L 15,4.5 M 5.5,8.5 L 15,8.5 M 5.5,12.5 L 15,12.5"),StrokeThickness=1.1,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
        lines.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(lines);
        for(int i=0;i<3;i++){
            var dot=new Ellipse {Width=2,Height=2};
            Canvas.SetLeft(dot,1.25);Canvas.SetTop(dot,3.5+i*4);
            dot.SetResourceReference(Shape.FillProperty,"Ink");icon.Children.Add(dot);
        }
        return icon;
    }
    internal static FrameworkElement ImageIcon(){var icon=new Grid {Width=18,Height=18};var path=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 1,2 L 17,2 L 17,16 L 1,16 Z M 2,14 L 7,8 L 11,12 L 14,9 L 17,13 M 12,5 A 1,1 0 1 0 14,5 A 1,1 0 1 0 12,5"),StrokeThickness=1.3};path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static Image GlyphImage(string glyph,int weight,bool dark,int width){var brush=MainWindow.ThemeToken("Ink",dark);var text=new FormattedText(glyph,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeight.FromOpenTypeWeight(weight),FontStretches.Normal),14,brush,1);var geometry=text.BuildGeometry(new Point());Rect bounds=geometry.Bounds;geometry.Transform=new TranslateTransform((width-bounds.Width)/2-bounds.Left,(18-bounds.Height)/2-bounds.Top);var group=new DrawingGroup();group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,width,18))));group.Children.Add(new GeometryDrawing(brush,weight>=800?new Pen(brush,(weight-700)/500.0):null,geometry));var source=new DrawingImage(group);source.Freeze();var image=new Image {Source=source,Width=width,Height=18,Tag=glyph};System.Windows.Automation.AutomationProperties.SetName(image,glyph);return image;}
    internal static Image HeadingIcon(int level,bool dark){int[] weights={600,600,600,600,600,600};return GlyphImage("H"+level,weights[System.Math.Max(0,System.Math.Min(5,level-1))],dark,20);}
    internal static Image ListIcon(bool number,bool dark){if(number){return GlyphImage("1",600,dark,14);}var group=new DrawingGroup();group.Children.Add(new GeometryDrawing(Brushes.Transparent,null,new RectangleGeometry(new Rect(0,0,14,18))));group.Children.Add(new GeometryDrawing(MainWindow.ThemeToken("Ink",dark),null,new EllipseGeometry(new Point(7,9),2.4,2.4)));var source=new DrawingImage(group);source.Freeze();return new Image {Source=source,Width=14,Height=18,Tag="bullet"};}
    internal static FrameworkElement TxtIcon(){return ToggleIcon("type");}
    internal const double BarIconSize=16;
    internal static void NormalizeBarIcons(DependencyObject root){foreach(object child in LogicalTreeHelper.GetChildren(root)){var node=child as DependencyObject;if(node==null)continue;var button=child as Button;if(button!=null){if(!Double.IsNaN(button.Width)&&button.Width<=14)continue;var icon=button.Content as FrameworkElement;var label=icon as StackPanel;if(label!=null&&label.Children.Count>0){var lead=label.Children[0] as FrameworkElement;var normal=lead==null?null:NormalizeIcon(lead);if(normal!=null){normal.Margin=new Thickness(0,0,4,0);if(normal!=lead){label.Children.RemoveAt(0);label.Children.Insert(0,normal);}}}else if(icon!=null&&!(icon is TextBlock)){var normal=NormalizeIcon(icon);if(normal!=null&&normal!=icon){button.Content=null;button.Content=normal;}}continue;}NormalizeBarIcons(node);}}
    internal static FrameworkElement NormalizeIcon(FrameworkElement icon){if(IsGrid(icon))return icon;var strokes=new GeometryGroup();var fills=new GeometryGroup();if(!CollectIconGeometry(icon,new Vector(),strokes,fills))return null;if(strokes.Children.Count>0&&fills.Children.Count>0)return null;bool fill=fills.Children.Count>0;var group=fill?fills:strokes;if(group.Children.Count==0)return null;var path=new Path {Data=group,Stretch=Stretch.Uniform,Width=BarIconSize,Height=BarIconSize,StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,SnapsToDevicePixels=false};var ink=new Binding("Foreground"){RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(Button),1)};if(fill){path.Height=BarIconSize/2;path.SetBinding(Shape.FillProperty,ink);}else path.SetBinding(Shape.StrokeProperty,ink);return path;}
    static bool CollectIconGeometry(DependencyObject node,Vector offset,GeometryGroup strokes,GeometryGroup fills){var element=node as FrameworkElement;if(element!=null&&element.RenderTransform!=null&&!element.RenderTransform.Value.IsIdentity)return false;if(element is TextBlock||element is Image||element is Control)return false;var viewbox=node as Viewbox;if(viewbox!=null)return viewbox.Child==null||CollectIconGeometry(viewbox.Child,offset,strokes,fills);var path=node as Path;if(path!=null){if(path.Data==null)return true;var geometry=path.Data.Clone();if(offset.X!=0||offset.Y!=0){var moved=new GeometryGroup();moved.Children.Add(geometry);moved.Transform=new TranslateTransform(offset.X,offset.Y);geometry=moved;}bool hasStroke=path.ReadLocalValue(Shape.StrokeProperty)!=DependencyProperty.UnsetValue,hasFill=path.ReadLocalValue(Shape.FillProperty)!=DependencyProperty.UnsetValue&&!(path.Fill is SolidColorBrush&&((SolidColorBrush)path.Fill).Color.A==0);bool filled=hasFill&&!hasStroke;if(filled)fills.Children.Add(geometry);else strokes.Children.Add(geometry);return true;}var shape=node as Shape;if(shape!=null)return false;var panel=node as Panel;if(panel!=null){foreach(UIElement child in panel.Children){var item=child as FrameworkElement;if(item==null)continue;if(item.Visibility!=Visibility.Visible)continue;double left=panel is Canvas?Canvas.GetLeft(item):0,top=panel is Canvas?Canvas.GetTop(item):0;if(Double.IsNaN(left))left=0;if(Double.IsNaN(top))top=0;if(!CollectIconGeometry(item,offset+new Vector(left+item.Margin.Left,top+item.Margin.Top),strokes,fills))return false;}return true;}var decorator=node as Decorator;if(decorator!=null)return decorator.Child==null||CollectIconGeometry(decorator.Child,offset,strokes,fills);return false;}
    internal static FrameworkElement FitToolbarIcon(FrameworkElement icon){icon.Margin=new Thickness(0);return new Viewbox {Width=20,Height=20,Child=icon,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};}
    internal const double SplitChevronScale=1.0625;
    internal const double SplitChevronStroke=0.9375/SplitChevronScale;
    internal static FrameworkElement TightChevron(){var box=new Grid {Width=(10+SplitChevronStroke)*SplitChevronScale,Height=15,VerticalAlignment=VerticalAlignment.Center};var icon=Chevron(SplitChevronScale,SplitChevronStroke);icon.HorizontalAlignment=HorizontalAlignment.Center;box.Children.Add(icon);return box;}
    internal static FrameworkElement Chevron(){return Chevron(SplitChevronScale,SplitChevronStroke);}
    internal static FrameworkElement Chevron(double scale,double stroke){var box=new Canvas {Width=12,Height=12,RenderTransformOrigin=new Point(0.5,0.5),RenderTransform=new ScaleTransform(scale,scale)};var path=new Path {Data=IconGeometry(ChevronGeometry),StrokeThickness=stroke,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};path.SetResourceReference(Shape.StrokeProperty,"Ink");box.Children.Add(path);return box;}
    internal static void ApplyQuickCommandStyle(Button button,FrameworkElement glyph){button.Width=SquareSize;button.Height=SquareSize;button.MinWidth=SquareSize;button.MinHeight=SquareSize;button.Padding=new Thickness(4);button.Margin=new Thickness(1,0,1,0);button.Focusable=false;button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;if(glyph!=null){glyph.Width=20;glyph.Height=20;glyph.HorizontalAlignment=HorizontalAlignment.Center;glyph.VerticalAlignment=VerticalAlignment.Center;}}
    internal static ScrollViewer SlimHorizontal(FrameworkElement content,Panel host){
        var scroll=new ScrollViewer {Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Background=Brushes.Transparent,Focusable=false};
        var bar=new ScrollBar {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(6,0,6,0),Visibility=Visibility.Collapsed,Focusable=false,Opacity=0,IsHitTestVisible=false};
        bar.SetResourceReference(FrameworkElement.StyleProperty,"SlimBar");
        host.Children.Add(scroll);host.Children.Add(bar);
        bool syncing=false,rowHover=false,thumbHeld=false;
        Action reveal=delegate{
            bool over=scroll.ScrollableWidth>0.5;
            bool show=over&&(rowHover||thumbHeld);
            bar.Visibility=over?Visibility.Visible:Visibility.Collapsed;
            bar.Opacity=show?1:0;
            bar.IsHitTestVisible=show;
        };        Action sync=delegate{
            if(!(scroll.ScrollableWidth>0.5)){reveal();return;}
            syncing=true;
            try{bar.Minimum=0;bar.Maximum=scroll.ScrollableWidth;bar.ViewportSize=scroll.ViewportWidth;bar.LargeChange=System.Math.Max(1,scroll.ViewportWidth);bar.SmallChange=16;bar.Value=scroll.HorizontalOffset;}finally{syncing=false;}
            reveal();
        };
        scroll.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs e){sync();};
        scroll.Loaded+=delegate(object sender,RoutedEventArgs e){sync();};
        bar.ValueChanged+=delegate(object sender,RoutedPropertyChangedEventArgs<double> e){if(!syncing)scroll.ScrollToHorizontalOffset(bar.Value);};
        scroll.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){if((Keyboard.Modifiers&ModifierKeys.Control)!=0||scroll.ScrollableWidth<=0.5)return;scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset-e.Delta);e.Handled=true;};
        host.MouseEnter+=delegate{rowHover=true;reveal();};
        host.MouseLeave+=delegate{rowHover=false;reveal();};
        host.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler(delegate(object sender,DragStartedEventArgs e){thumbHeld=true;reveal();}),true);
        host.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler(delegate(object sender,DragCompletedEventArgs e){thumbHeld=false;reveal();}),true);
        return scroll;
    }
    internal static FrameworkElement ParagraphAfterTableIcon(){var icon=new Grid {Width=22,Height=18};var shape=new Path {Data=Geometry.Parse("M 1,1 H 17 V 7 H 1 Z M 6,1 V 7 M 12,1 V 7 M 3,11 V 16 H 10 M 7,13 L 10,16 L 7,18 M 14,13 H 21 M 14,17 H 21"),StrokeThickness=1.3,StrokeLineJoin=PenLineJoin.Round};shape.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(shape);return icon;}
    internal static FrameworkElement TableActionIcon(int action){var icon=new Grid {Width=22,Height=18};string shape=action<2?"M 1,2 H 17 V 9 H 1 Z M 6.3,2 V 9 M 11.6,2 V 9":action<4?"M 1,1 H 9 V 17 H 1 Z M 1,6.3 H 9 M 1,11.6 H 9":"M 1,1 H 17 V 17 H 1 Z M 1,6 H 17 M 1,12 H 17 M 6,1 V 17 M 12,1 V 17";var grid=new Path {Data=Geometry.Parse(shape),StrokeThickness=1.2};grid.SetResourceReference(Shape.StrokeProperty,"Ink");icon.Children.Add(grid);string mark=action==4?"M 5,5 L 14,14 M 14,5 L 5,14":action==0||action==2?"M 12,13 H 21 M 16.5,8.5 V 17.5":"M 12,13 H 21";var badge=new Path {Data=Geometry.Parse(mark),StrokeThickness=2.3,StrokeStartLineCap=PenLineCap.Square,StrokeEndLineCap=PenLineCap.Square};badge.SetResourceReference(Shape.StrokeProperty,action==0||action==2?"TableAddMark":"Danger");icon.Children.Add(badge);return icon;}
    internal static FrameworkElement TableIcon(){var icon=new Grid {Width=18,Height=18};var path=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 1,2 L 17,2 L 17,16 L 1,16 Z M 1,7 L 17,7 M 1,11 L 17,11 M 6,2 L 6,16 M 11,2 L 11,16"),StrokeThickness=1.3};path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");icon.Children.Add(path);return icon;}
    internal static FrameworkElement LinkIcon(){var icon=new Grid {Width=18,Height=18};var chain=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 7,6 L 10,3 C 13,-0.5 18,4 14.5,7.5 L 11,11 C 9,13 6,13 5,11 M 11,11 L 8,14 C 4.5,17.5 0,13 3.5,9.5 L 7,6 C 9,4 12,4 13,6 M 6,11 L 12,5"),StrokeThickness=1.3,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};chain.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");icon.Children.Add(chain);return icon;}
    internal static FrameworkElement HighlighterIcon(){var icon=new Grid {Width=18,Height=18};var body=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 4,2 L 14,2 L 13,9 L 5,9 Z M 5,9 L 7,12 L 11,12 L 13,9 M 7,12 L 7,15 L 11,13 L 11,12"),StrokeThickness=1.35,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Fill=Brushes.Transparent};body.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");icon.Children.Add(body);var nib=new System.Windows.Shapes.Path {Data=Geometry.Parse("M 7,12 L 7,15 L 11,13 L 11,12 Z")};nib.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Ink");icon.Children.Add(nib);return icon;}
    internal const double DividerGap=6;
    internal static Border Divider(){return Divider(DividerGap);}
    internal static Border Divider(double gap){var line=new Border {Width=1,Height=16,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(gap,0,gap,0)};line.SetResourceReference(Border.BackgroundProperty,"Line");return line;}
    internal static void BalanceDivider(Border divider,FrameworkElement before,FrameworkElement after,FrameworkElement ancestor){BalanceDivider(divider,before,after,ancestor,DividerGap);}
    internal static void BalanceDivider(Border divider,FrameworkElement before,FrameworkElement after,FrameworkElement ancestor,double gap){double previousBefore=-1,previousAfter=-1,previousAncestor=-1,previousStart=double.NaN;bool hooked=false;System.Windows.Window owner=null;System.EventHandler onLayout=null,onClosed=null;System.Action unhook=null;onLayout=delegate{if(!Shown(divider)||!Shown(before)||!Shown(after))return;double start;try{start=before.TransformToAncestor(ancestor).Transform(new Point()).X;}catch(InvalidOperationException){return;}catch(ArgumentException){return;}if(previousBefore==before.ActualWidth&&previousAfter==after.ActualWidth&&previousAncestor==ancestor.ActualWidth&&previousStart==start)return;Rect left=VisibleEdges(before,ancestor,false),right=VisibleEdges(after,ancestor,true);if(left.IsEmpty||right.IsEmpty)return;previousBefore=before.ActualWidth;previousAfter=after.ActualWidth;previousAncestor=ancestor.ActualWidth;previousStart=start;double x;try{x=divider.TransformToAncestor(ancestor).Transform(new Point()).X;}catch(InvalidOperationException){return;}catch(ArgumentException){return;}double baseLeft=(x-left.Right)-divider.Margin.Left,baseRight=(right.Left-x-divider.ActualWidth)-divider.Margin.Right,target=System.Math.Max(gap,System.Math.Max(baseLeft,baseRight));double marginLeft=target-baseLeft,marginRight=target-baseRight;if(System.Math.Abs(marginLeft-divider.Margin.Left)>.4||System.Math.Abs(marginRight-divider.Margin.Right)>.4){divider.Margin=new Thickness(marginLeft,divider.Margin.Top,marginRight,divider.Margin.Bottom);previousBefore=-1;}};
        unhook=delegate{if(!hooked)return;hooked=false;divider.LayoutUpdated-=onLayout;if(owner!=null){owner.Closed-=onClosed;owner=null;}};
        onClosed=delegate{unhook();};
        System.Action hook=delegate{if(hooked)return;hooked=true;divider.LayoutUpdated+=onLayout;owner=System.Windows.Window.GetWindow(divider);if(owner!=null)owner.Closed+=onClosed;onLayout(divider,System.EventArgs.Empty);};
        divider.Loaded+=delegate{hook();};
        divider.Unloaded+=delegate{unhook();};
        if(divider.IsLoaded)hook();
    }
    static bool Shown(FrameworkElement element){return element.Visibility==Visibility.Visible&&element.ActualWidth>0&&element.ActualHeight>0;}
    internal static Rect VisibleEdges(FrameworkElement element,Visual ancestor,bool leading){var panel=element as Panel;if(panel!=null){int count=panel.Children.Count;for(int k=0;k<count;k++){var child=panel.Children[leading?k:count-1-k] as FrameworkElement;if(child==null||!Shown(child))continue;var rect=VisibleEdges(child,ancestor,leading);if(!rect.IsEmpty)return rect;}return Rect.Empty;}if(element is Control&&VisualTreeHelper.GetChildrenCount(element)==0)return Rect.Empty;Rect box;try{box=element.TransformToAncestor(ancestor).TransformBounds(new Rect(0,0,element.ActualWidth,element.ActualHeight));}catch(InvalidOperationException){return Rect.Empty;}catch(ArgumentException){return Rect.Empty;}var comboBox=element as ComboBox;if(comboBox!=null)return ComboInk(comboBox,ancestor);var control=element as Control;if(control!=null&&!(element is MenuItem)){var brush=control.BorderBrush as SolidColorBrush;if(control.BorderThickness.Left>0&&brush!=null&&brush.Color.A>0)return box;}var menuItem=element as MenuItem;Visual source=menuItem!=null?(Visual)FindHeaderPresenter(menuItem,menuItem.Header):FindPresenter(element);if(source==null)source=element;Rect ink=VisualTreeHelper.GetDescendantBounds(source);if(ink.IsEmpty)return Rect.Empty;return source.TransformToAncestor(ancestor).TransformBounds(ink);}
    internal static Rect ComboInk(ComboBox combo,Visual ancestor){var chevron=FindDescendant<Path>(combo);if(chevron==null)return Rect.Empty;Rect arrow=chevron.TransformToAncestor(ancestor).TransformBounds(VisualTreeHelper.GetDescendantBounds(chevron));Rect box=combo.TransformToAncestor(ancestor).TransformBounds(new Rect(0,0,combo.ActualWidth,combo.ActualHeight));double left=arrow.Left;var edit=FindDescendant<TextBox>(combo);if(edit!=null&&edit.Visibility==Visibility.Visible&&edit.ActualWidth>0&&ChromeInkConverter.CanMeasureCaption(combo.Text)){Rect field=edit.TransformToAncestor(ancestor).TransformBounds(new Rect(0,0,edit.ActualWidth,edit.ActualHeight));var text=new FormattedText(combo.Text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface(combo.FontFamily,combo.FontStyle,combo.FontWeight,combo.FontStretch),combo.FontSize,Brushes.Black,1.0);left=System.Math.Min(left,field.Right-edit.Padding.Right-text.WidthIncludingTrailingWhitespace);}return new Rect(left,box.Top,System.Math.Max(0,arrow.Right-left),box.Height);}
    static T FindDescendant<T>(DependencyObject element) where T:DependencyObject{for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){var child=VisualTreeHelper.GetChild(element,i);var hit=child as T;if(hit!=null)return hit;var nested=FindDescendant<T>(child);if(nested!=null)return nested;}return null;}
    static void BalanceGroup(Border border,StackPanel body){if(!border.IsVisible||border.ActualWidth<=0||body.Children.Count==0)return;Rect bounds=Rect.Empty;foreach(UIElement child in body.Children){var element=child as FrameworkElement;if(element==null||!element.IsVisible)continue;FrameworkElement visible=element;if(element is Button){var presenter=FindPresenter(element);if(presenter!=null)visible=presenter;}if(visible.ActualWidth<=0)continue;var position=visible.TransformToAncestor(border).Transform(new Point());bounds.Union(new Rect(position,new Size(visible.ActualWidth,visible.ActualHeight)));}if(bounds.IsEmpty)return;double left=System.Math.Max(0,border.Padding.Left+1-bounds.Left),right=System.Math.Max(0,border.Padding.Right+1-(border.ActualWidth-bounds.Right));if(System.Math.Abs(left-border.Padding.Left)>.6||System.Math.Abs(right-border.Padding.Right)>.6)border.Padding=new Thickness(left,2,right,2);}
    static ContentPresenter FindHeaderPresenter(DependencyObject element,object header){for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){var child=VisualTreeHelper.GetChild(element,i);var presenter=child as ContentPresenter;if(presenter!=null&&presenter.ActualWidth>0&&Object.Equals(presenter.Content,header))return presenter;var nested=FindHeaderPresenter(child,header);if(nested!=null)return nested;}return null;}
    static ContentPresenter FindPresenter(DependencyObject element){for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++){var child=VisualTreeHelper.GetChild(element,i);var presenter=child as ContentPresenter;if(presenter!=null)return presenter;var nested=FindPresenter(child);if(nested!=null)return nested;}return null;}
    internal static Border Group(WrapPanel ribbon,string title,out StackPanel body) {
        return Group(ribbon,title,DividerGap,out body);
    }
    internal static Border Group(WrapPanel ribbon,string title,double gap,out StackPanel body) {
        body=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Height=28,Tag="GroupBody"};
        StackPanel previous=null;if(ribbon.Children.Count>0){var last=ribbon.Children[ribbon.Children.Count-1] as Border;if(last!=null)previous=last.Child as StackPanel;}
        if(previous!=null){var line=Divider(gap);ribbon.Children.Add(line);BalanceDivider(line,previous,body,ribbon,gap);}
        var border=new Border {Child=body,Padding=new Thickness(0,4,0,4)};ribbon.Children.Add(border);return border;
    }
internal sealed class ChromeInkConverter : IMultiValueConverter {
    struct InkMetrics {internal double Centre,Height;}
    static readonly Dictionary<string,InkMetrics> centres=new Dictionary<string,InkMetrics>();
    internal static bool CanMeasureCaption(string text){return !String.IsNullOrEmpty(text)&&text.Length<=256;}
    internal static double InkCentre(FormattedText formatted,string key){
        InkMetrics metrics;if(centres.TryGetValue(key,out metrics))return metrics.Centre;
        double w=Math.Ceiling(formatted.WidthIncludingTrailingWhitespace)+8,h=Math.Ceiling(formatted.Height)+8;
        if(!(w>=1&&w<=2048&&h>=1&&h<=256))return Double.NaN;
        double extent=formatted.Extent,bottom=formatted.Height+formatted.OverhangAfter;
        if(!(extent>0)||Double.IsInfinity(extent)||Double.IsInfinity(bottom))return Double.NaN;
        metrics.Height=formatted.Height;metrics.Centre=(Math.Round(bottom-extent)+Math.Round(bottom))/2;
        if(centres.Count>=256)centres.Clear();centres[key]=metrics;return metrics.Centre;
    }
    public object Convert(object[] values,Type targetType,object parameter,System.Globalization.CultureInfo culture){
        if(values.Length<2||!(values[1] is double))return Transform.Identity;
        var element=values[0] as FrameworkElement;var block=element as TextBlock;var field=element as TextBox;var access=element as AccessText;
        if(block==null&&access==null&&(field==null||!(field.TemplatedParent is ComboBox)))return Transform.Identity;
        if(block!=null){if(Object.Equals(block.Tag,Ui.KeepFontTag)||VisualTreeHelper.GetParent(block) is AccessText)return Transform.Identity;DependencyObject owner=block;while(owner!=null&&!(owner is ButtonBase)&&!(owner is MenuItem))owner=VisualTreeHelper.GetParent(owner);if(owner==null)return Transform.Identity;}
        string text=block!=null?block.Text:access!=null?access.Text:field.Text;
        if(!CanMeasureCaption(text))return Transform.Identity;
        if(access!=null){text=text.Replace("_","");if(text.Length==0)return Transform.Identity;}
        FontFamily family=System.Windows.Documents.TextElement.GetFontFamily(element);double size=System.Windows.Documents.TextElement.GetFontSize(element);if(family==null||size<=0)return Transform.Identity;
        var face=new Typeface(family,System.Windows.Documents.TextElement.GetFontStyle(element),System.Windows.Documents.TextElement.GetFontWeight(element),System.Windows.Documents.TextElement.GetFontStretch(element));
        string key=family.Source+"|"+size+"|"+face.Style+"|"+face.Weight+"|"+face.Stretch+"|"+text;
        if(block!=null)foreach(var inline in block.Inlines){var run=inline as System.Windows.Documents.Run;if(run!=null&&run.Text.Length>0)key+="|"+run.Text.Length+":"+run.FontWeight;}
        double centre,height=(double)values[1];InkMetrics metrics;
        if(centres.TryGetValue(key,out metrics)){
            centre=metrics.Centre;if(field!=null)height=metrics.Height;
        }else{
            var formatted=new FormattedText(text,System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,size,Brushes.Black,null,TextFormattingMode.Display,1.0);
            if(block!=null){int at=0;foreach(var inline in block.Inlines){var run=inline as System.Windows.Documents.Run;if(run==null||run.Text.Length==0)continue;if(at+run.Text.Length<=text.Length)formatted.SetFontWeight(run.FontWeight,at,run.Text.Length);at+=run.Text.Length;}}
            centre=InkCentre(formatted,key);if(Double.IsNaN(centre))return Transform.Identity;
            if(field!=null)height=formatted.Height;
        }
        double offset=height/2-centre;if(field!=null)offset+=(field.Padding.Bottom-field.Padding.Top)/2;
        var transform=new TranslateTransform(0,offset);transform.Freeze();return transform;
    }
    public object[] ConvertBack(object value,Type[] targetTypes,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
}
}
internal static class ScrollThumbFloor {
    static bool installed;
    internal static void Install(){
        if(installed)return;installed=true;
        EventManager.RegisterClassHandler(typeof(ScrollBar),FrameworkElement.SizeChangedEvent,new SizeChangedEventHandler(BarSized));
    }
    static void BarSized(object sender,SizeChangedEventArgs e){
        var bar=sender as ScrollBar;if(bar==null)return;
        bar.ApplyTemplate();var track=bar.Track;
        if(track==null||BindingOperations.GetMultiBinding(track,Track.ViewportSizeProperty)!=null)return;
        bool vertical=bar.Orientation==Orientation.Vertical;
        var binding=new MultiBinding();binding.Converter=new FloorConverter(track,vertical);
        binding.Bindings.Add(new Binding("ViewportSize") {Source=bar});
        binding.Bindings.Add(new Binding("Minimum") {Source=bar});
        binding.Bindings.Add(new Binding("Maximum") {Source=bar});
        binding.Bindings.Add(new Binding(vertical?"ActualHeight":"ActualWidth") {Source=track});
        track.SetBinding(Track.ViewportSizeProperty,binding);
    }
    sealed class FloorConverter : IMultiValueConverter {
        readonly Track track;readonly bool vertical;
        internal FloorConverter(Track track,bool vertical){this.track=track;this.vertical=vertical;}
        public object Convert(object[] values,Type targetType,object parameter,System.Globalization.CultureInfo culture){
            if(values==null||values.Length<4||!(values[0] is double))return double.NaN;
            double viewport=(double)values[0];
            if(!(values[1] is double)||!(values[2] is double)||!(values[3] is double))return viewport;
            double range=(double)values[2]-(double)values[1],length=(double)values[3];
            if(double.IsNaN(viewport)||viewport<0||range<=0||length<=0)return viewport;
            var thumb=track.Thumb;if(thumb==null)return viewport;
            double floor=vertical?thumb.MinHeight:thumb.MinWidth;
            if(floor<=0||length<=floor*1.5)return viewport;
            double need=floor*range/(length-floor);
            return viewport<need?need:viewport;
        }
        public object[] ConvertBack(object value,Type[] targetTypes,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
    }
}
}
