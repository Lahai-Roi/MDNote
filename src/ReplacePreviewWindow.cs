using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace MDNote {
    internal sealed class ReplacePreviewRow {
        internal int Line;
        internal string Lead, Before, After, Tail;
    }
    internal interface IReplacePreviewSource {
        int Count {get;}
        bool IsBlocked(int index);
        ReplacePreviewRow Row(int index);
    }

    internal sealed class ReplacePreviewWindow : Window {
        const double RowHeight=28, HeaderHeight=24, BarHeight=38, SidePad=16, RowInset=8, CellPad=8, CheckColumn=27, NumberWidth=46, TextSize=13, CaptionSize=12, ControlHeight=28;
        const string DefaultCodeFont="Consolas, Malgun Gothic";
        const string Dots="…";
        const string XamlNs=" xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

        readonly IReplacePreviewSource source;
        readonly Func<string,string> translate;
        readonly int count, selectable;
        readonly BitArray selected, available;
        readonly FontFamily codeFont;
        readonly Typeface codeFace;
        readonly ControlTemplate checkTemplate, rowTemplate;
        readonly string countFormat, replaceFormat, rowFormat, checkedText, uncheckedText, blockedText, deletedText;
        readonly HashSet<RowItem> rows=new HashSet<RowItem>();
        [ThreadStatic] static Dictionary<string,ControlTemplate> templates;
        readonly PageCache<string,double> codeWidths=new PageCache<string,double>();
        readonly PageCache<FitKey,FitValue> fits=new PageCache<FitKey,FitValue>();
        double measuredDpi;
        CultureInfo measuredCulture;
        bool summaryPending;
        RowList list;
        ToggleBox selectAll;
        TextBlock countText;
        Button cancel, primary;
        ColumnDefinition scrollSpacer,numberHeader;
        int selectedCount, numberDigits;
        bool selectionExposed;

        internal ReplacePreviewWindow(MainWindow owner,IReplacePreviewSource source,Func<string,string> translate,string editorFamily,bool dark,bool allAvailable=false){
            if(owner==null)throw new ArgumentNullException("owner");
            if(source==null)throw new ArgumentNullException("source");
            this.source=source;this.translate=translate;
            count=source.Count;
            selected=new BitArray(count,true);
            selectable=count;
            if(!allAvailable)for(int i=0;i<count;i++)if(source.IsBlocked(i)){selected[i]=false;selectable--;}
            if(selectable!=count)available=new BitArray(selected);
            selectedCount=selectable;
            countFormat=T("{0}개 중 {1}개 선택");replaceFormat=T("{0}개 바꾸기");
            rowFormat=T("{0}번째 줄, 바꾸기 전 {1}, 바꾼 뒤 {2}");checkedText=T("선택함");uncheckedText=T("선택 안 함");
            blockedText=T("이 항목은 구조에 걸려 바꿀 수 없습니다");deletedText=T("(삭제)");

            Rect ownerBounds;
            Rect workArea=owner.DiffWorkArea(out ownerBounds);
            Owner=owner;Title=T("모두 바꾸기 미리보기");ShowInTaskbar=false;ShowActivated=!Program.IsSelfTest;WindowStartupLocation=WindowStartupLocation.Manual;
            Width=Math.Min(960,Math.Max(1,workArea.Width-48));Height=Math.Min(630,Math.Max(1,workArea.Height-48));
            MinWidth=Math.Min(640,Width);MinHeight=Math.Min(360,Height);
            double cx=ownerBounds.IsEmpty?workArea.Left+workArea.Width/2:ownerBounds.Left+ownerBounds.Width/2;
            double cy=ownerBounds.IsEmpty?workArea.Top+workArea.Height/2:ownerBounds.Top+ownerBounds.Height/2;
            Left=Math.Max(workArea.Left,Math.Min(workArea.Right-Width,cx-Width/2));
            Top=Math.Max(workArea.Top,Math.Min(workArea.Bottom-Height,cy-Height/2));
            Resources.MergedDictionaries.Add(owner.Resources);
            SetResourceReference(BackgroundProperty,"Paper");
            SetResourceReference(ForegroundProperty,"Ink");
            SetResourceReference(FontFamilyProperty,"ChromeFont");
            FontSize=Ui.LabelSize;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this,TextRenderingMode.ClearType);
            RenderOptions.SetClearTypeHint(this,ClearTypeHint.Enabled);
            var tipStyle=new Style(typeof(ToolTip),TryFindResource(typeof(ToolTip)) as Style);
            tipStyle.Setters.Add(new Setter(Control.FontFamilyProperty,new DynamicResourceExtension("ChromeFont")));
            Resources[typeof(ToolTip)]=tipStyle;
            codeFont=ResolveCodeFont(editorFamily);
            codeFace=new Typeface(codeFont,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
            checkTemplate=BuildCheckTemplate();
            rowTemplate=BuildRowTemplate();
            Content=BuildLayout();
            UpdateSummary();
            SourceInitialized+=delegate{MainWindow.ApplyDiffTitleTheme(this,dark);};
            Loaded+=delegate{if(!Program.IsSelfTest)FocusRow(0);};
            Closed+=delegate{summaryPending=false;};
        }

        internal BitArray Selected {get{selectionExposed=true;return selected;}}
        internal int SelectedCount {get{return selectedCount;}}
        internal BitArray SelectionForApply(out int total){
            total=selectedCount;
            if(selectionExposed){
                total=0;
                for(int i=0;i<count;i++)if(selected[i])total++;
            }
            return Selected;
        }
#if PROBES
        internal ListBox ProbeList {get{return list;}}
        internal CheckBox ProbeSelectAllBox {get{return selectAll;}}
        internal Button ProbePrimary {get{FlushSummary();return primary;}}
        internal Button ProbeCancel {get{return cancel;}}
        internal string ProbeCountText {get{FlushSummary();return countText.Text;}}
        internal void ProbeToggle(int index){ToggleRow(index);}
        internal void ProbeToggleAll(){ToggleAll();}
        internal void ProbeConfirm(){Confirm();}
        internal string ProbeShownText(int index,bool after){
            var row=list.ItemContainerGenerator.ContainerFromIndex(index) as RowItem;
            return row==null?null:row.ShownText(after);
        }
#endif

        string T(string key){var text=translate==null?null:translate(key);return string.IsNullOrEmpty(text)?key:text;}
        static FontFamily ResolveCodeFont(string family){
            if(string.IsNullOrWhiteSpace(family))return new FontFamily(DefaultCodeFont);
            try{return new FontFamily(family);}catch(ArgumentException){return new FontFamily(DefaultCodeFont);}
        }

        bool Blocked(int index){return available!=null&&!available[index];}
        void ToggleRow(int index){
            if(index<0||index>=count||Blocked(index))return;
            bool on=!selected[index];
            selected[index]=on;selectedCount+=on?1:-1;
            if(selectedCount<=1||selectedCount>=selectable-1)UpdateSummaryState();
            if(summaryPending)return;
            summaryPending=true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render,new Action(FlushSummary));
        }
        void ToggleAll(){
            bool on=selectedCount<selectable;
            selected.SetAll(on&&available==null);
            if(on&&available!=null)selected.Or(available);
            selectedCount=on?selectable:0;
            UpdateSummary();
        }
        void UpdateSummaryState(){
            bool? all=selectedCount==0?false:selectedCount==selectable?true:(bool?)null;
            if(primary.IsEnabled!=(selectedCount>0))primary.IsEnabled=selectedCount>0;
            if(selectAll.IsEnabled!=(selectable>0))selectAll.IsEnabled=selectable>0;
            if(selectAll.IsChecked!=all)selectAll.IsChecked=all;
        }
        void FlushSummary(){
            if(!summaryPending)return;
            summaryPending=false;
            foreach(var row in rows)row.SyncChecked(false);
            countText.Text=string.Format(CultureInfo.CurrentCulture,countFormat,count,selectedCount);
            primary.Content=string.Format(CultureInfo.CurrentCulture,replaceFormat,selectedCount);
        }
        void UpdateSummary(){
            UpdateSummaryState();
            summaryPending=true;
            FlushSummary();
        }
        void Confirm(){if(selectedCount>0)DialogResult=true;}
        void FocusRow(int index){
            if(index<0||index>=count){list.Focus();return;}
            list.SelectedIndex=index;
            var row=list.ItemContainerGenerator.ContainerFromIndex(index) as RowItem;
            if(row!=null)row.Focus();else list.Focus();
        }

        FrameworkElement BuildLayout(){
            var root=new Grid();
            root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
            root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            PlaceRow(root,BuildBar(),0);PlaceRow(root,BuildBody(),1);PlaceRow(root,BuildFooter(),2);
            return root;
        }
        static void PlaceRow(Grid grid,UIElement element,int row){Grid.SetRow(element,row);grid.Children.Add(element);}
        static void Place(Grid grid,UIElement element,int column){Grid.SetColumn(element,column);grid.Children.Add(element);}
        static ColumnDefinition AddColumn(Grid grid,double width){
            var column=new ColumnDefinition {Width=new GridLength(width)};
            grid.ColumnDefinitions.Add(column);
            return column;
        }
        ColumnDefinition AddTableColumns(Grid grid,double checkWidth){
            AddColumn(grid,checkWidth);
            var number=AddColumn(grid,numberHeader==null?NumberWidth:numberHeader.Width.Value);
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            AddColumn(grid,1);
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
            return number;
        }
        static Border Bar(FrameworkElement child,double minHeight,Thickness padding,string background,Thickness border){
            var bar=new Border {Child=child,MinHeight=minHeight,Padding=padding,BorderThickness=border};
            bar.SetResourceReference(Border.BackgroundProperty,background);
            bar.SetResourceReference(Border.BorderBrushProperty,"Line");
            return bar;
        }
        static TextBlock Caption(string value,double size,string brush,Thickness margin){
            var text=new TextBlock {Text=value,FontSize=size,Margin=margin,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            text.SetResourceReference(TextBlock.ForegroundProperty,brush);
            return text;
        }

        Border BuildBar(){
            var bar=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            string caption=T("모두 선택");
            selectAll=new ToggleBox {Template=checkTemplate,Content=caption,FontSize=Ui.LabelSize,Height=ControlHeight,Padding=new Thickness(4,0,6,0),Margin=new Thickness(-5,0,0,0),
                FocusVisualStyle=null,Cursor=Cursors.Hand,VerticalAlignment=VerticalAlignment.Center};
            selectAll.SetResourceReference(ForegroundProperty,"Ink");
            selectAll.Toggled=ToggleAll;
            InputMethod.SetIsInputMethodEnabled(selectAll,false);
            AutomationProperties.SetName(selectAll,caption);
            bar.Children.Add(selectAll);
            countText=Caption("",Ui.LabelSize,"Ink",new Thickness(12,0,0,0));
            bar.Children.Add(countText);
            return Bar(bar,BarHeight,new Thickness(SidePad,4,SidePad,4),"Ribbon",new Thickness(0,0,0,1));
        }
        Border BuildFooter(){
            var actions=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            cancel=FooterButton(T("취소"),"Ink",BuildButtonTemplate("Paper","ButtonLine","Hover","ButtonLine","ActiveFill","ButtonLine","Accent"));
            cancel.Margin=new Thickness(0,0,8,0);cancel.IsCancel=true;
            primary=FooterButton("","PrimaryInk",BuildButtonTemplate("Accent","Accent","PrimaryHover","PrimaryHover","PrimaryPressed","PrimaryPressed","Ink"));
            primary.Margin=new Thickness(0);primary.IsDefault=true;primary.Click+=delegate{Confirm();};
            string widest=string.Format(CultureInfo.CurrentCulture,replaceFormat,Eights(count));
            var chrome=new Typeface(TryFindResource("ChromeFont") as FontFamily??Ui.LabelFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
            primary.MinWidth=Math.Max(primary.MinWidth,TextWidth(widest,chrome,Ui.LabelSize)+primary.Padding.Left+primary.Padding.Right+2);
            actions.Children.Add(cancel);actions.Children.Add(primary);
            return Bar(actions,0,new Thickness(SidePad),"Paper",new Thickness(0,1,0,0));
        }
        static Button FooterButton(string caption,string ink,ControlTemplate template){
            var button=new Button {Template=template,Content=caption,Height=ControlHeight,MinWidth=72,Padding=new Thickness(12,0,12,0),FontSize=Ui.LabelSize,FontWeight=FontWeights.Normal,
                FocusVisualStyle=null,Cursor=Cursors.Hand,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            button.SetResourceReference(ForegroundProperty,ink);
            return button;
        }
        FrameworkElement BuildBody(){
            var body=new Grid();
            body.SetResourceReference(Panel.BackgroundProperty,"Paper");
            body.RowDefinitions.Add(new RowDefinition {Height=new GridLength(HeaderHeight)});
            body.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1)});
            body.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
            AddColumn(body,SidePad);
            numberHeader=AddTableColumns(body,CheckColumn);
            AddColumn(body,SidePad);
            scrollSpacer=AddColumn(body,0);
            Place(body,Caption(T("바꾸기 전"),CaptionSize,"Muted",new Thickness(CellPad,0,CellPad,0)),3);
            Place(body,Caption(T("바꾼 뒤"),CaptionSize,"Muted",new Thickness(CellPad,0,CellPad,0)),5);
            var rule=new Border();
            rule.SetResourceReference(Border.BackgroundProperty,"Line");
            Grid.SetColumnSpan(rule,body.ColumnDefinitions.Count);PlaceRow(body,rule,1);

            list=new RowList(this) {Template=BuildListTemplate(),Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),FocusVisualStyle=null,
                SelectionMode=SelectionMode.Single,HorizontalContentAlignment=HorizontalAlignment.Stretch,IsTextSearchEnabled=false};
            list.SetResourceReference(ForegroundProperty,"Ink");
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
            VirtualizingPanel.SetCacheLength(list,new VirtualizationCacheLength(0));
            VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Item);
            AutomationProperties.SetName(list,Title);
            list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(ListScrollChanged));
            list.ItemsSource=new IndexList(count);
            if(count>0)list.SelectedIndex=0;
            Grid.SetColumnSpan(list,body.ColumnDefinitions.Count);PlaceRow(body,list,2);
            var divider=new Border {IsHitTestVisible=false};
            divider.SetResourceReference(Border.BackgroundProperty,"Line");
            Grid.SetRowSpan(divider,3);Place(body,divider,4);
            return body;
        }
        void ListScrollChanged(object sender,ScrollChangedEventArgs e){
            if(e.VerticalChange!=0||e.ViewportWidthChange!=0){codeWidths.Advance();fits.Advance();}
            if(e.ViewportWidthChange!=0)scrollSpacer.Width=new GridLength(Math.Max(0,list.ActualWidth-e.ViewportWidth));
        }

        static ControlTemplate ParseTemplate(string xaml){
            if(templates==null)templates=new Dictionary<string,ControlTemplate>(StringComparer.Ordinal);
            ControlTemplate result;
            if(!templates.TryGetValue(xaml,out result))templates.Add(xaml,result=(ControlTemplate)XamlReader.Parse(xaml));
            return result;
        }
        static ControlTemplate BuildListTemplate(){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='ListBox'><ScrollViewer Focusable='False' CanContentScroll='True' HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer></ControlTemplate>");
        }
        static ControlTemplate BuildRowTemplate(){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='ListBoxItem'>
 <StackPanel Background='Transparent'>
  <Border x:Name='Surface' Height='"+RowHeight.ToString(CultureInfo.InvariantCulture)+@"' Margin='"+RowInset.ToString(CultureInfo.InvariantCulture)+@",0' CornerRadius='4' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' Padding='6,0,7,0'><ContentPresenter/></Border>
  <Border x:Name='Rule' Height='1' Margin='"+SidePad.ToString(CultureInfo.InvariantCulture)+@",0' Background='{DynamicResource Ribbon}'/>
 </StackPanel>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource Ribbon}'/></Trigger>
  <Trigger Property='Tag' Value='Blocked'><Setter TargetName='Surface' Property='Background' Value='Transparent'/></Trigger>
  <Trigger Property='IsSelected' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource OutlineCurrent}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildCheckTemplate(){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='CheckBox'>
 <Border x:Name='Ring' CornerRadius='4' Background='Transparent' BorderBrush='Transparent' BorderThickness='1' Padding='{TemplateBinding Padding}'>
  <Grid><Grid.ColumnDefinitions><ColumnDefinition Width='Auto'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
   <Border x:Name='Box' Width='15' Height='15' CornerRadius='3' BorderThickness='1.5' BorderBrush='{DynamicResource SearchMuted}' Background='Transparent' VerticalAlignment='Center'><Path x:Name='Mark' Data='M2.08,5.56 L4.58,8.06 L9.28,2.86' Stroke='{DynamicResource CheckMark}' StrokeThickness='1.9' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/></Border>
   <ContentPresenter x:Name='Label' Grid.Column='1' Margin='6,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='False'/>
  </Grid>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='HasContent' Value='False'><Setter TargetName='Label' Property='Visibility' Value='Collapsed'/></Trigger>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Ring' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>
  <Trigger Property='IsChecked' Value='True'><Setter TargetName='Box' Property='Background' Value='{DynamicResource CheckOn}'/><Setter TargetName='Box' Property='BorderThickness' Value='0'/><Setter TargetName='Box' Property='Padding' Value='1.5'/><Setter TargetName='Mark' Property='Visibility' Value='Visible'/></Trigger>
  <Trigger Property='IsChecked' Value='{x:Null}'><Setter TargetName='Box' Property='Background' Value='{DynamicResource CheckOn}'/><Setter TargetName='Box' Property='BorderThickness' Value='0'/><Setter TargetName='Box' Property='Padding' Value='1.5'/><Setter TargetName='Mark' Property='Data' Value='M3,6 L9,6'/><Setter TargetName='Mark' Property='Visibility' Value='Visible'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }
        static ControlTemplate BuildButtonTemplate(string fill,string line,string hoverFill,string hoverLine,string pressedFill,string pressedLine,string focusLine){
            return ParseTemplate(@"<ControlTemplate"+XamlNs+@" TargetType='Button'>
 <Border x:Name='Surface' CornerRadius='6' Background='{DynamicResource "+fill+@"}' BorderBrush='{DynamicResource "+line+@"}' BorderThickness='1' Padding='{TemplateBinding Padding}'>
  <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='False'/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource "+hoverFill+@"}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+hoverLine+@"}'/></Trigger>
  <Trigger Property='IsPressed' Value='True'><Setter TargetName='Surface' Property='Background' Value='{DynamicResource "+pressedFill+@"}'/><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+pressedLine+@"}'/></Trigger>
  <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Surface' Property='BorderBrush' Value='{DynamicResource "+focusLine+@"}'/></Trigger>
  <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Surface' Property='Opacity' Value='0.4'/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>");
        }

        sealed class PageCache<TKey,TValue> {
            Dictionary<TKey,TValue> current=new Dictionary<TKey,TValue>(),previous=new Dictionary<TKey,TValue>();
            internal void Advance(){
                if(current.Count==0)return;
                previous.Clear();
                var spare=previous;previous=current;current=spare;
            }
            internal void Clear(){current.Clear();previous.Clear();}
            internal bool TryGetValue(TKey key,out TValue value){
                if(current.TryGetValue(key,out value))return true;
                if(!previous.TryGetValue(key,out value))return false;
                current.Add(key,value);
                return true;
            }
            internal void Add(TKey key,TValue value){current.Add(key,value);}
        }
        struct FitKey : IEquatable<FitKey> {
            internal string Text;
            internal double Room;
            internal bool FromEnd;
            public bool Equals(FitKey other){return Room==other.Room&&FromEnd==other.FromEnd&&Text==other.Text;}
            public override bool Equals(object value){return value is FitKey&&Equals((FitKey)value);}
            public override int GetHashCode(){return Text.GetHashCode()^Room.GetHashCode()^(FromEnd?int.MinValue:0);}
        }
        struct FitValue {internal string Text;internal double Width;}
        void EnsureMeasurements(){
            double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
            CultureInfo culture=CultureInfo.CurrentUICulture;
            if(dpi==measuredDpi&&culture==measuredCulture)return;
            codeWidths.Clear();fits.Clear();
            measuredDpi=dpi;measuredCulture=culture;
        }
        double TextWidth(string text,Typeface face,double size){
            double dpi=1.0;
            try{var scale=VisualTreeHelper.GetDpi(this);if(scale.PixelsPerDip>0)dpi=scale.PixelsPerDip;}catch(InvalidOperationException){}
            CultureInfo culture=CultureInfo.CurrentUICulture;
            bool cache=face==codeFace&&size==TextSize;
            double width;
            if(cache&&codeWidths.TryGetValue(text,out width))return width;
            var formatted=new FormattedText(text,culture,FlowDirection.LeftToRight,face,size,Brushes.Transparent,null,TextFormattingMode.Display,dpi);
            width=Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
            if(cache)codeWidths.Add(text,width);
            return width;
        }
        double CodeWidth(string text){return TextWidth(Visible(text),codeFace,TextSize);}
        static string Eights(int number){return new string('8',number.ToString(CultureInfo.InvariantCulture).Length);}
        void NoteLine(int digits){
            if(digits<=numberDigits)return;
            numberDigits=digits;
            double width=Math.Max(NumberWidth,TextWidth(new string('8',digits),codeFace,CaptionSize)+14);
            if(numberHeader.Width.Value==width)return;
            numberHeader.Width=new GridLength(width);
            foreach(var row in rows)row.SyncNumberWidth();
        }

        static string Visible(string text){return text.Replace('\n','↵').Replace('\t','→');}
        static bool IsBreak(char c){return c=='\n'||c=='\r'||c=='\v'||c=='\f'||c=='\u0085'||c=='\u2028'||c=='\u2029';}
        static string Clean(string text,bool context){
            if(string.IsNullOrEmpty(text))return "";
            int first=0;
            while(first<text.Length&&!IsBreak(text[first])&&(!context||text[first]!='\t'))first++;
            if(first==text.Length)return text;
            var clean=new StringBuilder(text.Length);
            clean.Append(text,0,first);
            for(int i=first;i<text.Length;i++){
                char c=text[i];
                if(c=='\r'&&i+1<text.Length&&text[i+1]=='\n')continue;
                if(IsBreak(c))c='\n';
                clean.Append(context&&(c=='\n'||c=='\t')?' ':c);
            }
            return clean.ToString();
        }
        static string Slice(string text,int length,bool fromEnd){
            if(length>=text.Length)return text;
            if(length<=0)return "";
            if(!fromEnd)return text.Substring(0,char.IsHighSurrogate(text[length-1])?length-1:length);
            int start=text.Length-length;
            return text.Substring(char.IsLowSurrogate(text[start])?start+1:start);
        }
        string Fitted(string text,double room,bool fromEnd,out double width){
            width=0;
            if(text.Length==0)return "";
            var key=new FitKey {Text=text,Room=room,FromEnd=fromEnd};
            FitValue cached;
            if(fits.TryGetValue(key,out cached)){width=cached.Width;return cached.Text;}
            string shown=FitText(text,room,fromEnd,out width);
            fits.Add(key,new FitValue {Text=shown,Width=width});
            return shown;
        }
        string FitText(string text,double room,bool fromEnd,out double width){
            width=0;
            int high=Math.Min(text.Length,32);
            while(true){
                double measured=CodeWidth(Slice(text,high,fromEnd));
                if(measured>room)break;
                if(high==text.Length){width=measured;return text;}
                high=Math.Min(text.Length,high*2);
            }
            double limit=room-CodeWidth(Dots);
            if(limit<0)return "";
            int low=0;
            while(high-low>1){
                int middle=(low+high)/2;
                if(CodeWidth(Slice(text,middle,fromEnd))<=limit)low=middle;else high=middle;
            }
            string kept=Slice(text,low,fromEnd);
            string shown=fromEnd?Dots+kept:kept+Dots;
            width=CodeWidth(shown);
            return shown;
        }

        sealed class IndexList : IList {
            readonly int count;
            internal IndexList(int count){this.count=count;}
            public int Count{get{return count;}}
            public bool IsReadOnly{get{return true;}}
            public bool IsFixedSize{get{return true;}}
            public bool IsSynchronized{get{return false;}}
            public object SyncRoot{get{return this;}}
            public object this[int index]{
                get{if(index<0||index>=count)throw new ArgumentOutOfRangeException("index");return index;}
                set{throw new NotSupportedException();}
            }
            public int IndexOf(object value){
                if(!(value is int))return -1;
                int index=(int)value;
                return index>=0&&index<count?index:-1;
            }
            public bool Contains(object value){return IndexOf(value)>=0;}
            public void CopyTo(Array array,int index){for(int i=0;i<count;i++)array.SetValue(i,index+i);}
            public IEnumerator GetEnumerator(){for(int i=0;i<count;i++)yield return i;}
            public int Add(object value){throw new NotSupportedException();}
            public void Insert(int index,object value){throw new NotSupportedException();}
            public void Remove(object value){throw new NotSupportedException();}
            public void RemoveAt(int index){throw new NotSupportedException();}
            public void Clear(){throw new NotSupportedException();}
        }

        sealed class ToggleBox : CheckBox {
            internal Action Toggled;
            internal ToggleBox(){IsThreeState=true;}
            protected override void OnToggle(){if(Toggled!=null)Toggled();}
        }

        sealed class RowList : ListBox {
            readonly ReplacePreviewWindow window;
            internal RowList(ReplacePreviewWindow window){this.window=window;}
            protected override DependencyObject GetContainerForItemOverride(){return new RowItem(window);}
            protected override bool IsItemItsOwnContainerOverride(object item){return item is RowItem;}
            protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
                base.PrepareContainerForItemOverride(element,item);
                var row=element as RowItem;
                if(row!=null&&item is int){window.rows.Add(row);row.Bind((int)item);}
            }
            protected override void ClearContainerForItemOverride(DependencyObject element,object item){
                var row=element as RowItem;
                if(row!=null){window.rows.Remove(row);row.Index=-1;}
                base.ClearContainerForItemOverride(element,item);
            }
            protected override void OnKeyDown(KeyEventArgs e){
                if(e.Key==Key.Space&&Keyboard.Modifiers==ModifierKeys.None){
                    var origin=e.OriginalSource as DependencyObject;
                    var row=origin==null?null:ItemsControl.ContainerFromElement(this,origin) as RowItem;
                    if(!e.IsRepeat)window.ToggleRow(row==null?SelectedIndex:row.Index);
                    e.Handled=true;
                    return;
                }
                base.OnKeyDown(e);
            }
        }

        sealed class RowItem : ListBoxItem {
            readonly ReplacePreviewWindow window;
            readonly Grid grid;
            readonly ColumnDefinition numberColumn;
            readonly ToggleBox check;
            readonly TextBlock number;
            readonly ChangeCell before, after;
            Border rule;
            string name="";
            internal int Index=-1;
            internal RowItem(ReplacePreviewWindow window){
                this.window=window;
                Template=window.rowTemplate;FocusVisualStyle=null;Padding=new Thickness(0);Margin=new Thickness(0);BorderThickness=new Thickness(0);
                HorizontalContentAlignment=HorizontalAlignment.Stretch;VerticalContentAlignment=VerticalAlignment.Stretch;
                SetResourceReference(ForegroundProperty,"Ink");
                InputMethod.SetIsInputMethodEnabled(this,false);
                grid=new Grid();
                numberColumn=window.AddTableColumns(grid,CheckColumn+1);
                check=new ToggleBox {Template=window.checkTemplate,Focusable=false,Cursor=Cursors.Hand,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
                check.Toggled=delegate{window.ToggleRow(Index);if(IsMouseOver)window.FocusRow(Index);};
                Place(grid,check,0);
                number=new TextBlock {FontFamily=window.codeFont,FontSize=CaptionSize,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,CellPad,0)};
                Place(grid,number,1);
                before=new ChangeCell(window,false);Place(grid,before,2);
                after=new ChangeCell(window,true);Place(grid,after,4);
                Content=grid;
            }
            internal void SyncNumberWidth(){
                if(numberColumn.Width!=window.numberHeader.Width)numberColumn.Width=window.numberHeader.Width;
            }
            internal void Bind(int index){
                Index=index;
                var data=window.source.Row(index)??new ReplacePreviewRow();
                bool blocked=window.Blocked(index);
                string lead=Clean(data.Lead,true),old=Clean(data.Before,false),fresh=Clean(data.After,false),tail=Clean(data.Tail,true);
                number.Text=data.Line.ToString(CultureInfo.InvariantCulture);
                window.NoteLine(number.Text.Length);
                SyncNumberWidth();
                number.SetResourceReference(TextBlock.ForegroundProperty,blocked?"SearchMuted":"Muted");
                before.Show(lead,old,fresh,tail,blocked);after.Show(lead,old,fresh,tail,blocked);
                name=string.Format(CultureInfo.CurrentCulture,window.rowFormat,data.Line,Visible(old),fresh.Length==0&&old.Length>0?window.deletedText:Visible(fresh));
                Tag=blocked?"Blocked":null;
                ToolTip=blocked?window.blockedText:null;
                check.IsEnabled=!blocked;
                AutomationProperties.SetName(check,name);
                SyncChecked(true);SyncRule();
            }
            internal void SyncChecked(bool binding){
                if(Index<0)return;
                bool on=window.selected[Index];
                if(!binding&&check.IsChecked==on)return;
                check.IsChecked=on;
                AutomationProperties.SetName(this,name+", "+(window.Blocked(Index)?window.blockedText:on?window.checkedText:window.uncheckedText));
            }
            void SyncRule(){if(rule!=null)rule.Visibility=Index==window.count-1?Visibility.Hidden:Visibility.Visible;}
            public override void OnApplyTemplate(){
                base.OnApplyTemplate();
                rule=GetTemplateChild("Rule") as Border;
                SyncRule();
            }
#if PROBES
            internal string ShownText(bool isAfter){return (isAfter?after:before).ShownText;}
#endif
        }

        sealed class ChangeCell : Decorator {
            readonly ReplacePreviewWindow window;
            readonly bool isAfter;
            readonly TextBlock text;
            string lead="", before="", after="", tail="";
            string shownLead,shownValue,shownTail;
            bool blocked,shownBlocked,shownDelete;
            double fittedWidth=double.NaN;
            double fittedDpi;
            CultureInfo fittedCulture;
            internal ChangeCell(ReplacePreviewWindow window,bool isAfter){
                this.window=window;this.isAfter=isAfter;
                text=new TextBlock {FontFamily=window.codeFont,FontSize=TextSize,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
                Margin=new Thickness(CellPad,0,CellPad,0);
                Child=text;
            }
            internal void Show(string lead,string before,string after,string tail,bool blocked){
                if(shownLead!=null&&this.lead==lead&&this.before==before&&this.after==after&&this.tail==tail&&this.blocked==blocked)return;
                if(shownLead==null||this.blocked!=blocked)text.SetResourceReference(TextBlock.ForegroundProperty,blocked?"SearchMuted":"Ink");
                this.lead=lead;this.before=before;this.after=after;this.tail=tail;this.blocked=blocked;
                fittedWidth=double.NaN;
                InvalidateMeasure();
            }
            protected override Size MeasureOverride(Size constraint){
                window.EnsureMeasurements();
                double room=Math.Floor(constraint.Width)-1;
                if(room!=fittedWidth||fittedDpi!=window.measuredDpi||fittedCulture!=window.measuredCulture){
                    fittedWidth=room;fittedDpi=window.measuredDpi;fittedCulture=window.measuredCulture;
                    Fit(room);
                }
                text.Measure(constraint);
                return new Size(Math.Min(constraint.Width,text.DesiredSize.Width),text.DesiredSize.Height);
            }
            void Fit(double room){
                bool deletes=before.Length>0&&after.Length==0;
                double beforeWidth,afterWidth,leadWidth,tailWidth;
                string beforeText=window.Fitted(before,room,false,out beforeWidth);
                string afterText=window.Fitted(deletes?window.deletedText:after,room,false,out afterWidth);
                double rest=Math.Max(0,room-Math.Max(beforeWidth,afterWidth));
                string fittedTail=window.Fitted(tail,rest,false,out tailWidth);
                string leadText=window.Fitted(lead,Math.Max(rest/2,rest-tailWidth),true,out leadWidth);
                double tailRoom=Math.Max(0,room-leadWidth-(isAfter?afterWidth:beforeWidth));
                string tailText=tailRoom==rest||tailRoom>rest&&ReferenceEquals(fittedTail,tail)?fittedTail:window.Fitted(tail,tailRoom,false,out tailWidth);
                string value=isAfter?afterText:beforeText;
                bool mark=deletes&&isAfter;
                if(shownLead==leadText&&shownTail==tailText&&shownValue==value&&shownBlocked==blocked&&shownDelete==mark)return;
                if(shownLead!=null)text.Inlines.Clear();
                shownLead=leadText;shownTail=tailText;shownValue=value;shownBlocked=blocked;shownDelete=mark;
                if(leadText.Length>0)text.Inlines.Add(new Run(leadText));
                if(mark)AddChanged(value,true);else AddChangedText(value);
                if(tailText.Length>0)text.Inlines.Add(new Run(tailText));
            }
            void AddChangedText(string value){
                int start=0;
                for(int i=0;i<value.Length;i++){
                    if(value[i]!='\n'&&value[i]!='\t')continue;
                    if(i>start)AddChanged(value.Substring(start,i-start),false);
                    AddChanged(Visible(value.Substring(i,1)),true);
                    start=i+1;
                }
                if(start<value.Length)AddChanged(value.Substring(start),false);
            }
            void AddChanged(string value,bool mark){
                var run=new Run(value);
                run.SetResourceReference(TextElement.BackgroundProperty,isAfter?(blocked?"DiffAddBg":"DiffAddWordBg"):(blocked?"DiffDelBg":"DiffDelWordBg"));
                if(mark&&!blocked)run.SetResourceReference(TextElement.ForegroundProperty,"Muted");
                text.Inlines.Add(run);
            }
#if PROBES
            internal string ShownText {
                get{
                    var shown=new StringBuilder();
                    foreach(Inline inline in text.Inlines){var run=inline as Run;if(run!=null)shown.Append(run.Text);}
                    return shown.ToString();
                }
            }
#endif
        }
    }
}
