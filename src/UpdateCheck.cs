using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
namespace MDNote {
#if PROBES
internal delegate bool UpdateOfferDialog(string version,string url);
#endif
public partial class MainWindow {
    void CheckForUpdates(){if(!CanHostUpdateDialog())return;RunAfterUpdateComposition(delegate{if(CanHostUpdateDialog())UpdateChecker.Run(this);});}
    internal bool CanHostUpdateDialog(){return IsLoaded&&!closeApproved&&!placementClosed&&!DocumentActionBlocked&&!IsDocumentDialogOpen&&!MainWindow.HasOpenDocumentDialog(Application.Current);}
    internal bool CanShowUpdateDialog(){return CanHostUpdateDialog()&&!IsUpdateComposing();}
    internal bool CanShowUpdateStrip(){return IsLoaded&&!closeApproved&&!placementClosed;}
    internal bool WindowOwnsComposition(){
        return EditorOwnsComposition()||!string.IsNullOrEmpty(searchComposing)||!string.IsNullOrEmpty(replaceComposing)||!string.IsNullOrEmpty(sidebarSearchComposing)||SourceEditor.WindowCompositionActive(this);
    }
    internal static bool HasActiveComposition(Application app){
        if(app==null)return false;
        foreach(Window candidate in app.Windows){
            var w=candidate as MainWindow;
            if(w!=null&&w.IsLoaded&&w.WindowOwnsComposition())return true;
        }
        return false;
    }
    internal bool IsUpdateComposing(){
        var app=Application.Current;
        return app!=null&&IsLoaded?HasActiveComposition(app):WindowOwnsComposition();
    }
    internal void RunAfterUpdateComposition(Action action){RunAfterEditorComposition("update check",action);}
    internal void UpdateDialogOpening(){try{FocusActiveSource();}catch(Exception){}}
    internal void UpdateDialogClosed(){try{if(IsLoaded)FocusActiveSource();}catch(Exception){}}
    internal static bool? autoUpdateChoice;
    internal static bool autoUpdateCheck{get{return autoUpdateChoice.HasValue?autoUpdateChoice.Value:UpdateChecker.InstallerAutoUpdate();}set{autoUpdateChoice=value;}}
    internal static string updateCheckedDate="",skippedUpdateVersion="";
    MenuItem autoUpdateToggle;
    void SetupAutoUpdateCheck(){Loaded+=delegate{UpdateChecker.ScheduleAuto(this);};}
    void SetAutoUpdateCheck(bool value){
        autoUpdateCheck=value;if(autoUpdateToggle!=null)autoUpdateToggle.IsChecked=value;
        SyncOtherWindowPreferences(delegate(MainWindow other){
            if(other.autoUpdateToggle!=null)other.autoUpdateToggle.IsChecked=value;
            if(other.savedPreferences!=null){other.savedPreferences.AutoUpdateChoice=autoUpdateChoice;other.lastPreferences=null;}
        });
        SavePreferences();
    }
    internal void SaveUpdatePreferences(){SavePreferences();}
    Border updateStrip;TextBlock updateStripText;CheckBox updateStripSkipBox;
    Version updateStripCurrent,updateStripLatest;string updateStripUrl;bool updateStripSyncing;
    static ControlTemplate updateSkipBoxTemplate;
    static ControlTemplate UpdateSkipBoxTemplate(){
        if(updateSkipBoxTemplate==null)updateSkipBoxTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>"
            +"<StackPanel Orientation='Horizontal' Background='Transparent' SnapsToDevicePixels='True'>"
            +"<Border x:Name='Box' Width='14' Height='14' BorderThickness='1' CornerRadius='3' VerticalAlignment='Center' BorderBrush='{DynamicResource Muted}' Background='{DynamicResource Paper}'>"
            +"<Path x:Name='Mark' Data='M2,6 L4.8,8.8 L10,3' Stroke='{DynamicResource Accent}' StrokeThickness='1.7' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/></Border>"
            +"<ContentPresenter Margin='6,0,0,0' VerticalAlignment='Center'/></StackPanel>"
            +"<ControlTemplate.Triggers>"
            +"<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource Ink}'/></Trigger>"
            +"<Trigger Property='IsChecked' Value='True'><Setter TargetName='Mark' Property='Visibility' Value='Visible'/><Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource Accent}'/></Trigger>"
            +"</ControlTemplate.Triggers></ControlTemplate>");
        return updateSkipBoxTemplate;
    }
#if PROBES
    internal bool UpdateStripVisible{get{return updateStrip!=null&&updateStrip.Visibility==Visibility.Visible;}}
    internal string UpdateStripVersion{get{return UpdateStripVisible&&updateStripLatest!=null?updateStripLatest.ToString():null;}}
    internal string UpdateStripText{get{return UpdateStripVisible&&updateStripText!=null?TextOf(updateStripText):null;}}
    static string TextOf(TextBlock block){var builder=new StringBuilder();foreach(var inline in block.Inlines){var run=inline as System.Windows.Documents.Run;if(run!=null)builder.Append(run.Text);else{var link=inline as System.Windows.Documents.Hyperlink;if(link!=null)foreach(var part in link.Inlines){var linkRun=part as System.Windows.Documents.Run;if(linkRun!=null)builder.Append(linkRun.Text);}}}return builder.ToString();}
#endif
    Style UpdateStripCloseStyle(){
        var style=new Style(typeof(Button),TryFindResource(typeof(Button)) as Style);
        style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Muted")));
        var hover=new Trigger {Property=UIElement.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension("Ink")));
        style.Triggers.Add(hover);
        return style;
    }
    void BuildUpdateStrip(){
        var text=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        text.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        var close=new Button {Focusable=false,Width=26,Height=24,Padding=new Thickness(0),Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center,Style=UpdateStripCloseStyle()};
        var cross=new System.Windows.Shapes.Path {Data=System.Windows.Media.Geometry.Parse("M0.65,0.65 L7.35,7.35 M7.35,0.65 L0.65,7.35"),Width=8,Height=8,Stretch=System.Windows.Media.Stretch.None,StrokeThickness=1.3,StrokeStartLineCap=System.Windows.Media.PenLineCap.Round,StrokeEndLineCap=System.Windows.Media.PenLineCap.Round,IsHitTestVisible=false};
        cross.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground") {Source=close});
        close.Content=cross;
        close.Click+=delegate{HideUpdateStrip();};
        DockPanel.SetDock(close,Dock.Right);
        var skipBox=new CheckBox {Content=TranslateLabel("이 버전은 다시 알리지 않음"),Focusable=false,IsTabStop=false,Template=UpdateSkipBoxTemplate(),Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center,Cursor=System.Windows.Input.Cursors.Hand};
        skipBox.SetResourceReference(Control.ForegroundProperty,"Ink");
        skipBox.Checked+=delegate{UpdateStripSkipChanged(true);};
        skipBox.Unchecked+=delegate{UpdateStripSkipChanged(false);};
        DockPanel.SetDock(skipBox,Dock.Right);
        var row=new DockPanel {LastChildFill=true};row.Children.Add(close);row.Children.Add(skipBox);row.Children.Add(text);
        var strip=new Border {Child=row,Padding=new Thickness(14,3,10,3),BorderThickness=new Thickness(0,1,0,0),Visibility=Visibility.Collapsed,Focusable=false};
        strip.SetResourceReference(Border.BackgroundProperty,"Ribbon");strip.SetResourceReference(Border.BorderBrushProperty,"Line");
        DockPanel.SetDock(strip,Dock.Bottom);
        int at=statusBar!=null?root.Children.IndexOf(statusBar):-1;
        if(at<0)return;
        root.Children.Insert(at+1,strip);
        updateStrip=strip;updateStripText=text;updateStripSkipBox=skipBox;
    }
    internal void ShowUpdateStrip(Version current,Version latest,string url){
        if(updateStrip==null)BuildUpdateStrip();
        if(updateStrip==null)return;
        updateStripCurrent=current;updateStripLatest=latest;updateStripUrl=url;
        RefreshUpdateStripLanguage();
        SetUpdateStripSkipBox(skippedUpdateVersion==latest.ToString());
        updateStrip.Visibility=Visibility.Visible;
        NoteImmersionUpdateStrip(true);
    }
    void RefreshUpdateStripLanguage(){
        if(updateStripSkipBox!=null)updateStripSkipBox.Content=TranslateLabel("이 버전은 다시 알리지 않음");
        if(updateStripLatest==null)return;
        updateStripText.Inlines.Clear();
        updateStripText.Inlines.Add(new System.Windows.Documents.Run(String.Format(T("새 버전({0})이 나왔습니다."),updateStripLatest)+"  "));
        var details=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(T("자세히"))) {Focusable=false};
        details.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"Accent");
        details.Click+=delegate{ClickUpdateStripDetails(updateStripCurrent,updateStripLatest,updateStripUrl);};
        updateStripText.Inlines.Add(details);
    }
    internal void HideUpdateStrip(){if(updateStrip!=null)updateStrip.Visibility=Visibility.Collapsed;NoteImmersionUpdateStrip(false);}
    void SetUpdateStripSkipBox(bool on){
        if(updateStripSkipBox==null)return;
        updateStripSyncing=true;
        try{updateStripSkipBox.IsChecked=on;}finally{updateStripSyncing=false;}
    }
    void UpdateStripSkipChanged(bool on){
        if(updateStripSyncing||updateStripLatest==null)return;
        Version latest=updateStripLatest;
        string version=latest.ToString();
        if(on)skippedUpdateVersion=version;
        else if(skippedUpdateVersion==version)skippedUpdateVersion="";
        try{SaveUpdatePreferences();}catch(Exception){}
        SyncOtherWindowPreferences(delegate(MainWindow other){
            if(other.updateStripLatest==latest)other.SetUpdateStripSkipBox(on);
            if(other.savedPreferences!=null){other.savedPreferences.SkippedUpdateVersion=skippedUpdateVersion;other.lastPreferences=null;}
        });
    }
    void ClickUpdateStripDetails(Version current,Version latest,string url){if(!CanHostUpdateDialog())return;RunAfterUpdateComposition(delegate{if(CanHostUpdateDialog())UpdateChecker.ShowDetails(this,current,latest,url);});}
#if PROBES
    internal void ClickUpdateStripDetails(){ClickUpdateStripLink(0);}
    internal void ClickUpdateStripSkip(){if(updateStripSkipBox!=null)updateStripSkipBox.IsChecked=updateStripSkipBox.IsChecked!=true;}
    internal bool UpdateStripSkipChecked{get{return updateStripSkipBox!=null&&updateStripSkipBox.IsChecked==true;}}
    internal string UpdateStripSkipText{get{return updateStripSkipBox==null?null:updateStripSkipBox.Content as string;}}
    void ClickUpdateStripLink(int index){if(updateStripText==null)return;int seen=0;foreach(var inline in updateStripText.Inlines){var link=inline as System.Windows.Documents.Hyperlink;if(link!=null){if(seen==index){link.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent,link));return;}seen++;}}}
    internal int UpdateStripLinkCount{get{int count=0;if(updateStripText!=null)foreach(var inline in updateStripText.Inlines)if(inline is System.Windows.Documents.Hyperlink)count++;return count;}}
    internal void ClickUpdateStripClose(){HideUpdateStrip();}
#endif
}
static class UpdateChecker {
    const string RepoPrefix="https://github.com/Lahai-Roi/MDNote/";
    const string ReleasesPage="https://github.com/Lahai-Roi/MDNote/releases/latest";
    const string LatestApi="https://api.github.com/repos/Lahai-Roi/MDNote/releases/latest";
#if PROBES
    internal static Func<string> ReleaseJsonHook;
    internal static UpdateOfferDialog OfferHook;
    internal static Action<string> NoticeHook,OpenPageHook;
    internal static Func<DateTime> NowHook;
    internal static bool ProbeDrive;
    internal static Action<Window> DialogShownHook;
    internal static Func<int?> InstallerValueHook;
    internal static Func<bool?> PortableHook;
#endif
    static bool installerRead;static bool installerOn;
    internal static bool InstallerAutoUpdate(){
#if PROBES
        Func<bool?> portableHook=PortableHook;
        bool portable=portableHook!=null?(portableHook()??false):AppDataPaths.Portable;
        if(portable)return false;
        Func<int?> hook=InstallerValueHook;
        if(hook!=null){int? probed=hook();return probed.HasValue&&probed.Value==1;}
#else
        if(AppDataPaths.Portable)return false;
#endif
        if(!ViewPreferences.IsInstalledBuild())return false;
        if(!installerRead){
            installerRead=true;
            try{
                using(var baseKey=Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,Microsoft.Win32.RegistryView.Registry64))
                using(var key=baseKey.OpenSubKey("Software\\MDNote")){
                    object value=key==null?null:key.GetValue("AutoUpdateCheck");
                    installerOn=value is int&&(int)value==1;
                }
            }catch(Exception){installerOn=false;}
        }
        return installerOn;
    }
#if PROBES
    internal static int Completed;
#endif
    static bool inFlight,autoScheduled,manualPending;
    static MainWindow manualOwner;
#if PROBES
    internal static void ResetForProbe(){ClearPendingRetry();inFlight=false;autoScheduled=false;manualPending=false;manualOwner=null;}
#endif
    internal static Version CurrentVersion(){return Normalize(Assembly.GetExecutingAssembly().GetName().Version);}
    internal static void Run(MainWindow window){Start(window,false);}
    static void Start(MainWindow window,bool auto){
        if(!auto)ClearPendingRetry();
        if(inFlight){
            if(!auto){manualPending=true;manualOwner=window;}
#if PROBES
            else Completed++;
#endif
            return;
        }
        inFlight=true;manualPending=!auto;manualOwner=auto?null:window;
        try{
            Version current=CurrentVersion();
            Task.Run(new Action(delegate{
                Version latest=null;string url=null;bool ok=false;
                try{ok=Fetch(out latest,out url);}catch(Exception){ok=false;}
                try{
                    window.Dispatcher.BeginInvoke(new Action(delegate{
                        bool deliverManual=manualPending;
                        MainWindow deliverOwner=deliverManual?(manualOwner??window):window;
                        try{Deliver(deliverOwner,!deliverManual,ok,current,latest,url);}catch(Exception){}
                        finally{inFlight=false;manualPending=false;manualOwner=null;
#if PROBES
                            Completed++;
#endif
                        }
                    }));
                }catch(Exception){inFlight=false;manualPending=false;manualOwner=null;
#if PROBES
                    Completed++;
#endif
                }
            }));
        }catch(Exception){inFlight=false;manualPending=false;manualOwner=null;
#if PROBES
            Completed++;
#endif
        }
    }
    static MainWindow PickOwner(MainWindow window,bool requireDialog){
        MainWindow owner=UsableOwner(window,requireDialog);
        if(owner==null&&requireDialog&&UsableOwner(window,false)!=null)return null;
        if(owner==null&&Application.Current!=null){
            foreach(Window other in Application.Current.Windows){
                MainWindow candidate=other as MainWindow;
                if(candidate!=null&&UsableOwner(candidate,requireDialog)!=null){owner=candidate;break;}
            }
        }
        return owner;
    }
    static DispatcherTimer retryTimer;
    static void ClearPendingRetry(){if(retryTimer!=null){retryTimer.Stop();retryTimer=null;}}
    static void QueueManualRetry(MainWindow window,bool ok,Version current,Version latest,string url){
        ClearPendingRetry();
        retryTimer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        retryTimer.Tick+=delegate{
            if(PickOwner(window,false)==null){ClearPendingRetry();return;}
            MainWindow ready=PickOwner(window,true);
            if(ready!=null){ClearPendingRetry();Present(ready,ok,current,latest,url);}
        };
        retryTimer.Start();
    }
    static void Deliver(MainWindow window,bool auto,bool ok,Version current,Version latest,string url){
        if(auto){
            if(!ok||latest==null||latest.CompareTo(current)<=0)return;
            if(IsSkipped(MainWindow.skippedUpdateVersion,latest))return;
            MainWindow stripOwner=PickOwner(window,false);
            if(stripOwner!=null)stripOwner.ShowUpdateStrip(current,latest,url);
            return;
        }
        ClearPendingRetry();
        MainWindow owner=PickOwner(window,true);
        if(owner!=null){Present(owner,ok,current,latest,url);return;}
        if(PickOwner(window,false)!=null)QueueManualRetry(window,ok,current,latest,url);
    }
    static MainWindow UsableOwner(MainWindow window,bool requireDialog){
        try{
            if(window==null||!window.IsLoaded)return null;
            if(PresentationSource.FromVisual(window)==null)return null;
            if(requireDialog?!window.CanShowUpdateDialog():!window.CanShowUpdateStrip())return null;
            return window;
        }catch(Exception){return null;}
    }

    internal static bool AutoDue(bool enabled,string lastDate,string today){return enabled;}
    internal static string Today(){
#if PROBES
        Func<DateTime> hook=NowHook;DateTime now=hook!=null?hook():DateTime.Now;
#else
        DateTime now=DateTime.Now;
#endif
        return now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    internal static bool IsSkipped(string skipped,Version latest){
        Version known=ParseTag(skipped);
        return known!=null&&latest!=null&&latest.CompareTo(known)<=0;
    }
    internal static void ScheduleAuto(MainWindow window){
#if PROBES
        if(Program.IsSelfTest&&!ProbeDrive)return;
#endif
        if(autoScheduled)return;
        autoScheduled=true;
        try{window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{RunAuto(window);}));}
        catch(Exception){autoScheduled=false;}
    }
    static void RunAuto(MainWindow window){
        try{
            string today=Today();
            if(!AutoDue(MainWindow.autoUpdateCheck,MainWindow.updateCheckedDate,today)){
#if PROBES
                Completed++;
#endif
                return;
            }
            MainWindow.updateCheckedDate=today;
            try{window.SaveUpdatePreferences();}catch(Exception){}
            window.SyncOtherWindowBaselines(delegate(ViewPreferences baseline){baseline.UpdateCheckedDate=today;});
            Start(window,true);
        }catch(Exception){
#if PROBES
            Completed++;
#endif
        }
    }
    internal static void ShowDetails(MainWindow window,Version current,Version latest,string url){
        Deliver(window,false,true,current,latest,url);
    }

    static bool Fetch(out Version latest,out string url){
        latest=null;url=null;
#if PROBES
        Func<string> hook=ReleaseJsonHook;
        string text=hook!=null?hook():Download();
#else
        string text=Download();
#endif
        return ParseRelease(text,out latest,out url);
    }
    internal static void AllowTls12(){
        if(ServicePointManager.SecurityProtocol!=0)ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
    }
    static string Download(){
        AllowTls12();
        var request=(HttpWebRequest)WebRequest.Create(LatestApi);
        request.Method="GET";request.UserAgent="MDNote";request.Accept="application/vnd.github+json";
        request.Timeout=10000;request.ReadWriteTimeout=10000;
        var body=new StringBuilder();
        using(var response=(HttpWebResponse)request.GetResponse())
        using(var stream=response.GetResponseStream())
        using(var reader=new StreamReader(stream,Encoding.UTF8)){
            char[] buffer=new char[4096];int count;
            while(body.Length<1000000&&(count=reader.Read(buffer,0,buffer.Length))>0)body.Append(buffer,0,count);
        }
        return body.ToString();
    }
    internal static bool ParseRelease(string text,out Version latest,out string url){
        latest=null;url=null;
        if(text==null)return false;
        Match tag=Regex.Match(text,"\"tag_name\"\\s*:\\s*\"([^\"\\\\]*)\"");
        if(!tag.Success)return false;
        latest=ParseTag(tag.Groups[1].Value);
        if(latest==null)return false;
        Match link=Regex.Match(text,"\"html_url\"\\s*:\\s*\"([^\"\\\\]*)\"");
        if(link.Success)url=link.Groups[1].Value;
        return true;
    }
    internal static Version ParseTag(string tag){
        if(tag==null)return null;
        tag=tag.Trim();
        if(tag.Length>0&&(tag[0]=='v'||tag[0]=='V'))tag=tag.Substring(1);
        Match number=Regex.Match(tag,"^(\\d+)(?:\\.(\\d+))?(?:\\.(\\d+))?(?:\\.\\d+)?");
        if(!number.Success)return null;
        int major,minor=0,build=0;
        if(!Int32.TryParse(number.Groups[1].Value,out major))return null;
        if(number.Groups[2].Success&&!Int32.TryParse(number.Groups[2].Value,out minor))return null;
        if(number.Groups[3].Success&&!Int32.TryParse(number.Groups[3].Value,out build))return null;
        return new Version(major,minor,build);
    }
    static Version Normalize(Version version){return new Version(version.Major,Math.Max(version.Minor,0),Math.Max(version.Build,0));}
    static void Present(MainWindow window,bool ok,Version current,Version latest,string url){
        if(!ok||latest==null){Notice(window,window.TranslateLabel("업데이트를 확인하지 못했습니다.\n인터넷 연결을 확인한 뒤 다시 시도해 주세요."));return;}
        if(latest.CompareTo(current)<=0){Notice(window,String.Format(window.TranslateLabel("최신 버전입니다. ({0})"),current));return;}
        Offer(window,current,latest,url);
    }
    static void Offer(MainWindow window,Version current,Version latest,string url){
        string target=ReleaseTarget(url);bool open;
#if PROBES
        UpdateOfferDialog hook=OfferHook;
        if(hook!=null)open=hook(latest.ToString(),target);
        else
#endif
        {
            string message=String.Format(window.TranslateLabel("새 버전이 있습니다: {0}\n현재 버전: {1}"),latest,current);
            open=Dialog(window,message,window.TranslateLabel("릴리스 페이지 열기"),window.TranslateLabel("닫기"),target);
        }
        if(open)OpenReleasePage(target);
    }
    internal static string ReleaseTarget(string url){
        return url!=null&&url.StartsWith(RepoPrefix,StringComparison.Ordinal)&&Uri.IsWellFormedUriString(url,UriKind.Absolute)?url:ReleasesPage;
    }
    static void OpenReleasePage(string url){
        string target=ReleaseTarget(url);
#if PROBES
        Action<string> hook=OpenPageHook;
        if(hook!=null){hook(target);return;}
#endif
        try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}catch(Exception){}
    }
    static void Notice(MainWindow window,string message){
#if PROBES
        Action<string> hook=NoticeHook;
        if(hook!=null){hook(message);return;}
#endif
        Dialog(window,message,window.TranslateLabel("확인"),null,null);
    }
    static bool Dialog(MainWindow window,string message,string firstLabel,string secondLabel,string linkUrl){
        bool first=false;
        var dialog=new Window {Owner=window,Title=window.TranslateLabel("업데이트 확인"),Width=430,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Background=(System.Windows.Media.Brush)window.Resources["Paper"],Foreground=(System.Windows.Media.Brush)window.Resources["Ink"],FontFamily=window.FontFamily,FontSize=13};
        dialog.Resources.MergedDictionaries.Add(window.Resources);
        var panel=new StackPanel {Margin=new Thickness(24)};dialog.Content=panel;
        panel.Children.Add(new TextBlock {Text=message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,linkUrl!=null?10:18)});
        if(linkUrl!=null){
            var linkBlock=new TextBlock {TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,16)};
            var link=new Hyperlink(new Run(linkUrl));
            link.SetResourceReference(TextElement.ForegroundProperty,"Accent");
            string opened=linkUrl;link.Click+=delegate{OpenReleasePage(opened);};
            linkBlock.Inlines.Add(link);panel.Children.Add(linkBlock);
        }
        var buttons=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right};panel.Children.Add(buttons);
        var primary=new Button {Content=firstLabel,IsDefault=true,IsCancel=secondLabel==null,MinWidth=64};
        primary.Click+=delegate{first=true;dialog.Close();};buttons.Children.Add(primary);
        if(secondLabel!=null){var other=new Button {Content=secondLabel,IsCancel=true,MinWidth=64,Margin=new Thickness(8,0,0,0)};other.Click+=delegate{dialog.Close();};buttons.Children.Add(other);}
        dialog.Loaded+=delegate{try{dialog.Activate();primary.Focus();System.Windows.Input.Keyboard.Focus(primary);}catch(Exception){}};
#if PROBES
        Action<Window> shownHook=DialogShownHook;
        if(shownHook!=null)dialog.ContentRendered+=delegate{try{shownHook(dialog);}catch(Exception){}};
#endif
        window.EnsureVisibleForeground();
        window.UpdateDialogOpening();
        try{window.RunModalDialog(delegate{dialog.ShowDialog();});}finally{window.UpdateDialogClosed();}
        return first;
    }
}
}
