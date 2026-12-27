using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
namespace MDNote {
internal static class InlineCodeBackground {
    static readonly DependencyProperty printTargets=DependencyProperty.RegisterAttached("PrintTargets",typeof(List<TextElement>),typeof(InlineCodeBackground));
    static readonly System.Windows.Media.Brush codeBrush=Ui.PrintInlineCodeBrush();
    internal static void TrackPrintTargets(FlowDocument document,List<TextElement> targets){document.SetValue(printTargets,targets);}
    internal static void RestorePrintBackground(FlowDocument document){
        var targets=(List<TextElement>)document.GetValue(printTargets);
        if(targets==null){RestorePrintBackground(document.Blocks,document);return;}
        document.ClearValue(printTargets);
        foreach(var target in targets){
            var parent=target.Parent;
            if(target is Inline){
                while(parent is Span)parent=((Span)parent).Parent;
                var paragraph=parent as Paragraph;
                if(paragraph==null||Markdown.IsInlineCodeFont(paragraph.FontFamily))continue;
            }
            while(parent is TextElement)parent=((TextElement)parent).Parent;
            if(parent!=document)continue;
            var run=target as Run;
            if(run!=null){if(Markdown.IsInlineCodeFont(run.FontFamily))run.Background=codeBrush;}
            else if(target is InlineUIContainer)ConstrainPrintWidth(((InlineUIContainer)target).Child as Image,document);
            else ConstrainPrintWidth(((BlockUIContainer)target).Child as Image,document);
        }
    }
    static void RestorePrintBackground(BlockCollection blocks,FlowDocument document){foreach(Block block in blocks){var paragraph=block as Paragraph;if(paragraph!=null){if(!Markdown.IsInlineCodeFont(paragraph.FontFamily))RestoreInline(paragraph.Inlines,document);}else if(block is BlockUIContainer)ConstrainPrintWidth(((BlockUIContainer)block).Child as Image,document);else if(block is Section)RestorePrintBackground(((Section)block).Blocks,document);else if(block is System.Windows.Documents.List)foreach(ListItem item in ((System.Windows.Documents.List)block).ListItems)RestorePrintBackground(item.Blocks,document);else if(block is Table)foreach(TableRowGroup group in ((Table)block).RowGroups)foreach(TableRow row in group.Rows)foreach(TableCell cell in row.Cells)RestorePrintBackground(cell.Blocks,document);}}
    static void RestoreInline(InlineCollection items,FlowDocument document){foreach(Inline inline in items){if(inline is Run&&Markdown.IsInlineCodeFont(inline.FontFamily))inline.Background=codeBrush;else if(inline is Span)RestoreInline(((Span)inline).Inlines,document);else{var container=inline as InlineUIContainer;if(container!=null)ConstrainPrintWidth(container.Child as Image,document);}}}
    static void ConstrainPrintWidth(Image image,FlowDocument document){
        if(image==null)return;
        image.SetBinding(FrameworkElement.MaxWidthProperty,PageExtentBinding(document,"PageWidth",PrintPageExtentConverter.Width));
        image.SetBinding(FrameworkElement.MaxHeightProperty,PageExtentBinding(document,"PageHeight",PrintPageExtentConverter.Height));
        if(!(image.Width>0)||!(image.Height>0))return;
        var scale=new PrintPictureScale(image.Width,image.Height,image.Margin);
        BindPictureScale(image,FrameworkElement.WidthProperty,scale);
        BindPictureScale(image,FrameworkElement.HeightProperty,scale);
        if(image.Margin.Bottom<0)BindPictureScale(image,FrameworkElement.MarginProperty,scale);
    }
    static System.Windows.Data.MultiBinding PageExtentBinding(FlowDocument document,string extent,System.Windows.Data.IMultiValueConverter converter){
        var binding=new System.Windows.Data.MultiBinding();
        binding.Bindings.Add(new System.Windows.Data.Binding(extent){Source=document});
        binding.Bindings.Add(new System.Windows.Data.Binding("PagePadding"){Source=document});
        binding.Converter=converter;
        return binding;
    }
    static void BindPictureScale(Image image,DependencyProperty property,PrintPictureScale scale){
        var binding=new System.Windows.Data.MultiBinding{Mode=System.Windows.Data.BindingMode.OneWay,Converter=scale,ConverterParameter=property};
        binding.Bindings.Add(new System.Windows.Data.Binding("MaxWidth"){Source=image,Mode=System.Windows.Data.BindingMode.OneWay});
        binding.Bindings.Add(new System.Windows.Data.Binding("MaxHeight"){Source=image,Mode=System.Windows.Data.BindingMode.OneWay});
        image.SetBinding(property,binding);
    }
    sealed class PrintPictureScale:System.Windows.Data.IMultiValueConverter {
        readonly double width,height;readonly Thickness margin;
        internal PrintPictureScale(double width,double height,Thickness margin){this.width=width;this.height=height;this.margin=margin;}
        static double Limit(object[] values,int index){
            double limit=values!=null&&values.Length>index&&values[index] is double?(double)values[index]:Double.PositiveInfinity;
            return Double.IsNaN(limit)?Double.PositiveInfinity:limit;
        }
        public object Convert(object[] values,Type type,object parameter,System.Globalization.CultureInfo culture){
            double factor=Math.Min(1.0,Math.Min(Limit(values,0)/width,Limit(values,1)/height));
            if(parameter==FrameworkElement.WidthProperty)return width*factor;
            if(parameter==FrameworkElement.HeightProperty)return height*factor;
            return new Thickness(margin.Left,margin.Top,margin.Right,margin.Bottom*factor);
        }
        public object[] ConvertBack(object value,Type[] types,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
    }
    sealed class PrintPageExtentConverter:System.Windows.Data.IMultiValueConverter {
        internal static readonly PrintPageExtentConverter Width=new PrintPageExtentConverter(false);
        internal static readonly PrintPageExtentConverter Height=new PrintPageExtentConverter(true);
        readonly bool vertical;
        PrintPageExtentConverter(bool vertical){this.vertical=vertical;}
        public object Convert(object[] values,Type type,object parameter,System.Globalization.CultureInfo culture){
            double extent=values!=null&&values.Length>0&&values[0] is double?(double)values[0]:Double.NaN;
            if(Double.IsNaN(extent)||Double.IsInfinity(extent)||extent<160)return vertical?Double.PositiveInfinity:700.0;
            Thickness padding=values.Length>1&&values[1] is Thickness?(Thickness)values[1]:new Thickness(0);
            double column=extent-(vertical?padding.Top+padding.Bottom:padding.Left+padding.Right);
            return column<40?40:column;
        }
        public object[] ConvertBack(object value,Type[] types,object parameter,System.Globalization.CultureInfo culture){throw new NotSupportedException();}
    }
}
}
