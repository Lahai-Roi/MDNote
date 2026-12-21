using System;using System.IO;using System.Text;using System.Windows;using System.Windows.Controls;
namespace MDNote {public partial class MainWindow {
sealed class OpenEncodingChoice {internal string Name;internal int? CodePage;public override string ToString(){return Name;}}
void BuildOpenEncodingMenu(MenuItem file){var item=new MenuItem {Header=T("인코딩을 지정하여 열기…")};item.Click+=delegate{OpenWithEncoding();};int at=Math.Min(2,file.Items.Count);for(int i=0;i<file.Items.Count;i++){var open=file.Items[i] as MenuItem;if(open!=null&&Object.Equals(open.Tag,"file.open")){at=i+1;break;}}file.Items.Insert(at,item);BindShortcutMenu(item,"file.openEncoding");}
void OpenWithEncoding(){RunAfterCompositionOrNow(OpenWithEncodingNow);}
void OpenWithEncodingNow(){
    if(fileOpenClosed||placementClosed||DocumentActionBlocked)return;
    var files=new Microsoft.Win32.OpenFileDialog {Multiselect=true,Filter=T("Markdown / 텍스트|*.md;*.markdown;*.txt|모든 파일|*.*")};
    var chosen=RunModalDialog<OpenEncodingChoice>(delegate{
        if(files.ShowDialog(this)!=true||fileOpenClosed||placementClosed)return null;
        return ChooseOpenEncoding();
    });
    if(chosen!=null&&!fileOpenClosed&&!placementClosed&&!DocumentActionBlocked)
        foreach(string file in files.FileNames)EnqueueFileOperation(new FileOperation {Name=file,CodePage=chosen.CodePage,Reopen=true});
}
OpenEncodingChoice ChooseOpenEncoding(){
    var choices=new[]{new OpenEncodingChoice {Name=T("자동 감지")},new OpenEncodingChoice {Name="UTF-8",CodePage=65001},new OpenEncodingChoice {Name="UTF-16 LE",CodePage=1200},new OpenEncodingChoice {Name="UTF-16 BE",CodePage=1201},new OpenEncodingChoice {Name=T("한국어 (CP949)"),CodePage=949},new OpenEncodingChoice {Name=T("일본어 (Shift JIS)"),CodePage=932},new OpenEncodingChoice {Name=T("중국어 간체 (GBK)"),CodePage=936},new OpenEncodingChoice {Name=T("중국어 번체 (Big5)"),CodePage=950},new OpenEncodingChoice {Name=T("서유럽 (Windows-1252)"),CodePage=1252},new OpenEncodingChoice {Name="UTF-32 LE",CodePage=12000},new OpenEncodingChoice {Name="UTF-32 BE",CodePage=12001}};
    var dialog=new Window {Title=T("인코딩 지정"),Owner=this,Width=390,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,ShowInTaskbar=false};
    dialog.Resources.MergedDictionaries.Add(Resources);
    var panel=new StackPanel {Margin=new Thickness(20)};dialog.Content=panel;
    panel.Children.Add(new TextBlock {Text=T("파일을 읽을 인코딩을 선택하세요."),Margin=new Thickness(0,0,0,10)});
    var combo=new ComboBox {ItemsSource=choices,SelectedIndex=0,MinWidth=260,Margin=new Thickness(0,0,0,16)};panel.Children.Add(combo);
    var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};panel.Children.Add(buttons);
    var cancel=new Button {Content=T("취소"),IsCancel=true,MinWidth=70};buttons.Children.Add(cancel);
    var open=new Button {Content=T("열기"),IsDefault=true,MinWidth=70,Margin=new Thickness(6,0,0,0)};open.Click+=delegate{dialog.DialogResult=true;};buttons.Children.Add(open);
    return dialog.ShowDialog()==true?(OpenEncodingChoice)combo.SelectedItem:null;
}
static string ReadTextFileEncodingVersion(string name,int codePage,out Encoding encoding,out string fingerprint){byte[] bytes;string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,codePage,false,out encoding,out fingerprint,out bytes,out newline,out alreadyNormalized);}
static string ReadTextFileEncodingVersion(string name,int codePage,out Encoding encoding,out string fingerprint,out byte[] bytes){string newline;bool alreadyNormalized;return ReadTextStreamVersion(name,codePage,true,out encoding,out fingerprint,out bytes,out newline,out alreadyNormalized);}
}}
