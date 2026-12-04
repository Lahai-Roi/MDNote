using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
namespace MDNote {
internal static class InlineCodeBackground {
    internal static void RestorePrintBackground(FlowDocument document){RestorePrintBackground(document.Blocks,document);}
    static void RestorePrintBackground(BlockCollection blocks,FlowDocument document){foreach(Block block in blocks){var paragraph=block as Paragraph;if(paragraph!=null){if(!Markdown.IsInlineCodeFont(paragraph.FontFamily))RestoreInline(paragraph.Inlines,document);}else if(block is BlockUIContainer)ConstrainPrintWidth(((BlockUIContainer)block).Child as Image,document);else if(block is Section)RestorePrintBackground(((Section)block).Blocks,document);else if(block is System.Windows.Documents.List)foreach(ListItem item in ((System.Windows.Documents.List)block).ListItems)RestorePrintBackground(item.Blocks,document);else if(block is Table)foreach(TableRowGroup group in ((Table)block).RowGroups)foreach(TableRow row in group.Rows)foreach(TableCell cell in row.Cells)RestorePrintBackground(cell.Blocks,document);}}
    static void RestoreInline(InlineCollection items,FlowDocument document){foreach(Inline inline in items){if(inline is Run&&Markdown.IsInlineCodeFont(inline.FontFamily))inline.Background=Ui.Brush("#D9E3F0");else if(inline is Span)RestoreInline(((Span)inline).Inlines,document);else{var container=inline as InlineUIContainer;if(container!=null)ConstrainPrintWidth(container.Child as Image,document);}}}
    static void ConstrainPrintWidth(Image image,FlowDocument document){
        if(image==null)return;
        var binding=new System.Windows.Data.MultiBinding();
        binding.Bindings.Add(new System.Windows.Data.Binding("PageWidth"){Source=document});
        binding.Bindings.Add(new System.Windows.Data.Binding("PagePadding"){Source=document});
        binding.Converter=PrintPageWidthConverter.Instance;
        image.SetBinding(FrameworkElement.MaxWidthProperty,binding);
        if(!(image.Width>0)||!(image.Height>0))return;
        var scale=new PrintPictureScale(image.Width,image.Height,image.Margin);
        BindPictureScale(image,FrameworkElement.WidthProperty,scale);
        BindPictureScale(image,FrameworkElement.HeightProperty,scale);
        if(image.Margin.Bottom<0)BindPictureScale(image,FrameworkElement.MarginProperty,scale);
    }
    static void BindPictureScale(Image image,DependencyProperty property,PrintPictureScale scale){
        image.SetBinding(property,new System.Windows.Data.Binding("MaxWidth"){Source=image,Mode=System.Windows.Data.BindingMode.OneWay,Converter=scale,ConverterParameter=property});
    }
    sealed class PrintPictureScale:System.Windows.Data.IValueConverter {
        readonly double width,height;readonly Thickness margin;
        internal PrintPictureScale(double width,double height,Thickness margin){this.width=width;this.height=height;this.margin=margin;}
        public object Convert(object value,Type type,object parameter,System.Globalization.CultureInfo culture){
            double factor=Math.Min(1.0,(double)value/width);
            if(parameter==FrameworkElement.WidthProperty)return width*factor;
            if(parameter==FrameworkElement.HeightProperty)return height*factor;
            return new Thickness(margin.Left,margin.Top,margin.Right,margin.Bottom*factor);
        }
        public object ConvertBack(object value,Type type,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
    }
    sealed class PrintPageWidthConverter:System.Windows.Data.IMultiValueConverter {
        internal static readonly PrintPageWidthConverter Instance=new PrintPageWidthConverter();
        public object Convert(object[] values,Type type,object parameter,System.Globalization.CultureInfo culture){
            double width=values!=null&&values.Length>0&&values[0] is double?(double)values[0]:Double.NaN;
            if(Double.IsNaN(width)||Double.IsInfinity(width)||width<160)return 700.0;
            Thickness padding=values!=null&&values.Length>1&&values[1] is Thickness?(Thickness)values[1]:new Thickness(0);
            double column=width-padding.Left-padding.Right;
            return column<40?40:column;
        }
        public object[] ConvertBack(object value,Type[] types,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
    }
}
}
