using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Xml;
namespace MDNote {
internal sealed class ViewPreferences {
    internal string WindowPlacement="";
    internal string Family="Malgun Gothic";
    internal double Size=16;
    internal double LinePercent=150;
    internal double CustomLinePercent=175;
    internal Color? Color;
    internal bool Dark;internal bool NewDocumentsText,AlwaysEditing;
    internal bool OpenInTabs=true;internal bool NumberedList;internal int HeadingLevel=2;
    internal bool WordWrap=true;
    internal bool GpuAcceleration;
    internal bool HideMarkers;
    internal bool ContinueSession;
    internal bool RememberFilePosition;
    internal bool ReplacePreview;
    internal bool CompareMineLeft;
    internal int FocusMode;
    internal bool TypewriterMode;
    static int ReadingWidthOf(string text){int value;return Int32.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out value)?ClampReadingWidth(value):ReadingWidthDefault;}
    internal int ReadingWidth=ReadingWidthDefault;
    internal const int ReadingWidthDefault=46,ReadingWidthMin=28,ReadingWidthMax=400;
    internal bool ImmersionBarPinned;
    internal static int ClampReadingWidth(int value){return value<ReadingWidthMin?ReadingWidthMin:value>ReadingWidthMax?ReadingWidthMax:value;}
    internal int HeadingMarkStyle;
    internal int HeadingMarkLast;
    internal static string HeadingMarkName(int style){return style==2?"off":style==1?"hash":"";}
    internal static int HeadingMarkStyleOf(string value){return value=="off"||value=="false"?2:value=="hash"?1:0;}
    internal static int HeadingMarkLastOf(string value,int style){return value=="hash"?1:value=="slash"?0:style==1?1:0;}
    internal int FocusLastLevel=1;
    internal static string FocusModeName(int level){return level==2?"line":level==1?"paragraph":"";}
    internal static int FocusModeLevel(string value){return value=="line"?2:(value=="paragraph"||value=="true")?1:0;}
    internal static int FocusLastLevelOf(string value,int focusMode){
        if(value=="paragraph")return 1;
        if(value=="line")return 2;
        if(String.IsNullOrEmpty(value)&&(focusMode==1||focusMode==2))return focusMode;
        return 1;
    }
    internal bool? AutoUpdateChoice;internal string UpdateCheckedDate="",SkippedUpdateVersion="";
    internal static bool? ParseChoice(string value){if(value=="true")return true;if(value=="false")return false;return null;}
    internal static string ValidDate(string value){DateTime parsed;return value!=null&&DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed)?value:"";}
    internal static string ValidVersion(string value){return value!=null&&System.Text.RegularExpressions.Regex.IsMatch(value,"^\\d{1,5}\\.\\d{1,5}\\.\\d{1,5}$")?value:"";}
    internal ShortcutProfile Shortcuts=ShortcutStore.Defaults;
    internal bool ShortcutsMigrated;
#if PROBES
    internal string[] FunctionKeys=MainWindow.DefaultFunctionKeys();
#endif
    internal ShortcutProfile EffectiveShortcuts(){return Shortcuts;}
    internal string Language="ko";
    internal bool RecentOff;
    internal List<string> Recent=new List<string>();
    internal string Serialize(){var doc=new XmlDocument();var root=doc.CreateElement("MDNote");doc.AppendChild(root);root.SetAttribute("newDocumentsText",NewDocumentsText?"true":"false");root.SetAttribute("alwaysEditing",AlwaysEditing?"true":"false");if(HideMarkers)root.SetAttribute("liveHideMarkers","true");else root.SetAttribute("liveMode","true");root.SetAttribute("windowPlacement",WindowPlacement);root.SetAttribute("language",Language);root.SetAttribute("headingLevel",HeadingLevel.ToString(CultureInfo.InvariantCulture));root.SetAttribute("numberedList",NumberedList?"true":"false");root.SetAttribute("openInTabs",OpenInTabs?"true":"false");root.SetAttribute("wordWrap",WordWrap?"true":"false");root.SetAttribute("gpuAcceleration",GpuAcceleration?"true":"false");if(ContinueSession)root.SetAttribute("continueSession","true");if(RememberFilePosition)root.SetAttribute("rememberFilePosition","true");if(ReplacePreview)root.SetAttribute("replacePreview","true");if(CompareMineLeft)root.SetAttribute("compareMineLeft","true");if(RecentOff)root.SetAttribute("recentOff","true");if(FocusMode==1||FocusMode==2)root.SetAttribute("focusMode",FocusModeName(FocusMode));if(FocusLastLevel==2)root.SetAttribute("focusLast",FocusModeName(FocusLastLevel));if(TypewriterMode)root.SetAttribute("typewriterMode","true");if(ReadingWidth!=ReadingWidthDefault)root.SetAttribute("readingWidth",ReadingWidth.ToString(CultureInfo.InvariantCulture));if(ImmersionBarPinned)root.SetAttribute("immersionBarPinned","true");if(HeadingMarkStyle==1||HeadingMarkStyle==2)root.SetAttribute("headingMarks",HeadingMarkName(HeadingMarkStyle));if(HeadingMarkLast==1)root.SetAttribute("headingLast","hash");if(AutoUpdateChoice.HasValue)root.SetAttribute("autoUpdateCheck",AutoUpdateChoice.Value?"true":"false");if(UpdateCheckedDate.Length>0)root.SetAttribute("updateCheckedDate",UpdateCheckedDate);if(SkippedUpdateVersion.Length>0)root.SetAttribute("skippedUpdateVersion",SkippedUpdateVersion);root.SetAttribute("font",Family);root.SetAttribute("size",Size.ToString("R",CultureInfo.InvariantCulture));root.SetAttribute("color",Color.HasValue?Color.Value.ToString():"");root.SetAttribute("dark",Dark?"true":"false");root.SetAttribute("linePercent",LinePercent.ToString("R",CultureInfo.InvariantCulture));root.SetAttribute("customLinePercent",CustomLinePercent.ToString("R",CultureInfo.InvariantCulture));ShortcutStore.WriteSettings(root,EffectiveShortcuts());if(!RecentOff)foreach(string path in Recent){if(path==null||path.Length>520)continue;var item=doc.CreateElement("Recent");item.InnerText=path;root.AppendChild(item);}return doc.OuterXml;}
    internal ViewPreferences Copy(){return new ViewPreferences {WindowPlacement=WindowPlacement,Family=Family,Size=Size,LinePercent=LinePercent,CustomLinePercent=CustomLinePercent,Color=Color,Dark=Dark,NewDocumentsText=NewDocumentsText,AlwaysEditing=AlwaysEditing,HideMarkers=HideMarkers,ContinueSession=ContinueSession,RememberFilePosition=RememberFilePosition,ReplacePreview=ReplacePreview,CompareMineLeft=CompareMineLeft,FocusMode=FocusMode,FocusLastLevel=FocusLastLevel,TypewriterMode=TypewriterMode,ReadingWidth=ReadingWidth,ImmersionBarPinned=ImmersionBarPinned,HeadingMarkStyle=HeadingMarkStyle,HeadingMarkLast=HeadingMarkLast,AutoUpdateChoice=AutoUpdateChoice,UpdateCheckedDate=UpdateCheckedDate,SkippedUpdateVersion=SkippedUpdateVersion,OpenInTabs=OpenInTabs,NumberedList=NumberedList,HeadingLevel=HeadingLevel,WordWrap=WordWrap,Shortcuts=EffectiveShortcuts(),ShortcutsMigrated=ShortcutsMigrated,Language=Language,RecentOff=RecentOff,Recent=new List<string>(Recent),GpuAcceleration=GpuAcceleration};}
    static bool UsableFamily(string family){try{new System.Windows.Media.FontFamily(family);return true;}catch(Exception){return false;}}
    internal static string DefaultFamily(string language){string tag=String.IsNullOrEmpty(language)?System.Globalization.CultureInfo.CurrentUICulture.Name:language;tag=(tag??"").ToLowerInvariant();if(tag.StartsWith("ko"))return "Malgun Gothic";if(tag.StartsWith("ja"))return "Yu Gothic UI";if(tag=="zh-tw"||tag=="zh-hk"||tag=="zh-mo"||tag.StartsWith("zh-hant"))return "Microsoft JhengHei UI";if(tag.StartsWith("zh"))return "Microsoft YaHei UI";return "Segoe UI";}
    internal static string SystemLanguage(){
        string tag=(System.Globalization.CultureInfo.CurrentUICulture.Name??"").ToLowerInvariant();
        if(tag.StartsWith("ko"))return "ko";if(tag.StartsWith("ja"))return "ja";
        if(tag=="zh-tw"||tag=="zh-hk"||tag=="zh-mo"||tag.StartsWith("zh-hant"))return "zh-TW";if(tag.StartsWith("zh"))return "zh-CN";
        return "en";
    }
#if PROBES
    internal static bool? ProbeInstalledOverride;
#endif
    internal static bool IsInstalledBuild(){
#if PROBES
        if(ProbeInstalledOverride.HasValue)return ProbeInstalledOverride.Value;
#endif
        try{string ini=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"install-info.ini");if(!File.Exists(ini))return false;
            foreach(string raw in File.ReadAllLines(ini)){string line=raw.Trim();if(line.StartsWith("AppId=",StringComparison.OrdinalIgnoreCase)&&line.Substring(6).Trim().Length>0)return true;}
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
    internal static string InstallerLanguage(){
        try {string ini=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"install-info.ini");if(!File.Exists(ini))return null;
            foreach(string raw in File.ReadAllLines(ini)){string line=raw.Trim();if(!line.StartsWith("Language=",StringComparison.OrdinalIgnoreCase))continue;string value=line.Substring(9).Trim();
                return MainWindow.KnownLanguage(value);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return null;
    }
    static string LegacyInstallerLanguage(){
        try{using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey("Software\\MDNote"))return key==null?null:key.GetValue("DefaultLanguage") as string;}
        catch(Exception){return null;}
    }
    internal void ApplyDefaultFirstRunLanguage(){ApplyFirstRunLanguage(InstallerLanguage(),LegacyInstallerLanguage);}
    internal void ApplyFirstRunLanguage(string installer,Func<string> readLegacy){
        string chosen=installer??readLegacy();
        Language=String.IsNullOrEmpty(chosen)?SystemLanguage():MainWindow.KnownLanguage(chosen)??"ko";
        Family=DefaultFamily(Language);
    }
    static bool IsChildNamed(XmlNode node,string name){return node.NodeType==XmlNodeType.Element&&node.NamespaceURI.Length==0&&node.LocalName==name;}
    internal static ViewPreferences Load(string path){bool unreadable;return Load(path,out unreadable);}
    static bool RootedRecentPath(string value){try{return System.IO.Path.IsPathRooted(value);}catch(ArgumentException){return false;}}
    internal static ViewPreferences Load(string path,out bool unreadable){bool ioFailure;return Load(path,out unreadable,out ioFailure);}
    internal static ViewPreferences Load(string path,out bool unreadable,out bool ioFailure){
        MainWindow.FlushZoomBeforeRead(path);
        unreadable=false;ioFailure=false;
        var result=new ViewPreferences();result.HideMarkers=true;result.AlwaysEditing=true;
        if(!File.Exists(path)){result.ApplyDefaultFirstRunLanguage();return result;}
        bool loaded=false;
        try {var doc=new XmlDocument {XmlResolver=null};using(var reader=XmlReader.Create(path,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536}))doc.Load(reader);loaded=true;var root=doc.DocumentElement;if(root==null||root.Name!="MDNote"){unreadable=true;result.ApplyDefaultFirstRunLanguage();return result;}
            string language=MainWindow.KnownLanguage(root.GetAttribute("language"))??"ko";
            string family=root.GetAttribute("font"),color=root.GetAttribute("color");if(family.Trim().Length==0||family.Length>256||!UsableFamily(family))family=DefaultFamily(language);
            double size;if(!Double.TryParse(root.GetAttribute("size"),NumberStyles.Float,CultureInfo.InvariantCulture,out size)||Double.IsNaN(size)||size<8||size>48)size=16;
            bool dark;if(!Boolean.TryParse(root.GetAttribute("dark"),out dark))dark=false;
            double line; if(!Double.TryParse(root.GetAttribute("linePercent"),NumberStyles.Float,CultureInfo.InvariantCulture,out line)||Double.IsNaN(line)||line<50||line>400)line=150;
            double customLine;if(!Double.TryParse(root.GetAttribute("customLinePercent"),NumberStyles.Float,CultureInfo.InvariantCulture,out customLine)||Double.IsNaN(customLine)||customLine<50||customLine>400)customLine=175;
            bool recentOff=root.GetAttribute("recentOff")=="true";var recent=new List<string>();if(!recentOff)foreach(XmlNode item in root.ChildNodes){if(!IsChildNamed(item,"Recent"))continue;if(recent.Count==10)break;if(item.InnerText.Length<=520&&RootedRecentPath(item.InnerText))recent.Add(item.InnerText);}
            bool migrated;var shortcuts=ShortcutStore.ReadSettings(root,out migrated);
#if PROBES
            result.FunctionKeys=MainWindow.LegacyFunctionKeys(shortcuts);
#endif
            int headingLevel;if(!Int32.TryParse(root.GetAttribute("headingLevel"),out headingLevel)||headingLevel<1||headingLevel>6)headingLevel=2; Color? selected=null;if(color.Length>0){try{selected=(Color)ColorConverter.ConvertFromString(color);}catch(FormatException){selected=null;}catch(NotSupportedException){selected=null;}catch(ArgumentException){selected=null;}}int focusLevel=FocusModeLevel(root.GetAttribute("focusMode"));var loadedPreferences=new ViewPreferences {WindowPlacement=root.GetAttribute("windowPlacement"),NewDocumentsText=root.GetAttribute("newDocumentsText")=="true",AlwaysEditing=root.GetAttribute("alwaysEditing")!="false",HideMarkers=root.GetAttribute("liveMode")!="true",ContinueSession=root.GetAttribute("continueSession")=="true",RememberFilePosition=root.GetAttribute("rememberFilePosition")=="true",ReplacePreview=root.GetAttribute("replacePreview")=="true",CompareMineLeft=root.GetAttribute("compareMineLeft")=="true",FocusMode=focusLevel,FocusLastLevel=FocusLastLevelOf(root.GetAttribute("focusLast"),focusLevel),TypewriterMode=root.GetAttribute("typewriterMode")=="true",ReadingWidth=ReadingWidthOf(root.GetAttribute("readingWidth")),ImmersionBarPinned=root.GetAttribute("immersionBarPinned")=="true",HeadingMarkStyle=HeadingMarkStyleOf(root.GetAttribute("headingMarks")),HeadingMarkLast=HeadingMarkLastOf(root.GetAttribute("headingLast"),HeadingMarkStyleOf(root.GetAttribute("headingMarks"))),AutoUpdateChoice=ParseChoice(root.GetAttribute("autoUpdateCheck")),UpdateCheckedDate=ValidDate(root.GetAttribute("updateCheckedDate")),SkippedUpdateVersion=ValidVersion(root.GetAttribute("skippedUpdateVersion")),Shortcuts=shortcuts,ShortcutsMigrated=migrated,HeadingLevel=headingLevel,NumberedList=root.GetAttribute("numberedList")=="true",RecentOff=recentOff,Recent=recent,Family=family,Size=size,Color=selected,Dark=dark,LinePercent=line,CustomLinePercent=customLine,OpenInTabs=root.GetAttribute("openInTabs")!="false",WordWrap=root.GetAttribute("wordWrap")!="false",GpuAcceleration=root.GetAttribute("gpuAcceleration")=="true",Language=language};
#if PROBES
            loadedPreferences.FunctionKeys=result.FunctionKeys;
#endif
            return loadedPreferences;
        }
        catch(Exception ex){
            if(!loaded&&(ex is XmlException||ex is FormatException||ex is ArgumentException||ex is NotSupportedException)){unreadable=true;result.ApplyDefaultFirstRunLanguage();return result;}
            if(ex is IOException||ex is UnauthorizedAccessException){ioFailure=true;result.ApplyDefaultFirstRunLanguage();return result;}
            if(ex is FormatException||ex is ArgumentException||ex is NotSupportedException){result.ApplyDefaultFirstRunLanguage();return result;}
            throw;
        }
    }
    internal static System.Windows.Interop.RenderMode StartupRenderMode(string[] args){
        string forced=Environment.GetEnvironmentVariable("MDNOTE_SOFTWARE_RENDER");
        if(forced=="1")return System.Windows.Interop.RenderMode.SoftwareOnly;
        if(forced=="0")return System.Windows.Interop.RenderMode.Default;
#if PROBES
        if(args!=null&&args.Length>0&&args[0]!=null&&args[0].StartsWith("--",StringComparison.Ordinal))return System.Windows.Interop.RenderMode.Default;
#endif
        return LoadGpuAcceleration(MainWindow.PreferencesPath)?System.Windows.Interop.RenderMode.Default:System.Windows.Interop.RenderMode.SoftwareOnly;
    }
    internal static bool LoadGpuAcceleration(string path){
        for(int attempt=0;attempt<2;attempt++){
            try{
                if(!File.Exists(path))return false;
                bool isRoot=false;string gpu=null;
                using(var reader=XmlReader.Create(path,new XmlReaderSettings {DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536}))
                    while(reader.Read())if(reader.NodeType==XmlNodeType.Element&&reader.Depth==0){isRoot=reader.Name=="MDNote";gpu=reader.GetAttribute("gpuAcceleration");}
                return isRoot&&gpu=="true";
            }catch(IOException){if(attempt>0)return false;System.Threading.Thread.Sleep(10);}
            catch(Exception){return false;}
        }
        return false;
    }
    internal static ViewPreferences MergePreferences(ViewPreferences mine,ViewPreferences baseline,ViewPreferences disk){
        if(disk==null||baseline==null)return mine;
        if(!String.Equals(mine.WindowPlacement,baseline.WindowPlacement,StringComparison.Ordinal))disk.WindowPlacement=mine.WindowPlacement;
        if(!String.Equals(mine.Family,baseline.Family,StringComparison.Ordinal))disk.Family=mine.Family;
        if(mine.Size!=baseline.Size)disk.Size=mine.Size;
        if(mine.LinePercent!=baseline.LinePercent)disk.LinePercent=mine.LinePercent;
        if(mine.CustomLinePercent!=baseline.CustomLinePercent)disk.CustomLinePercent=mine.CustomLinePercent;
        if(mine.Color!=baseline.Color)disk.Color=mine.Color;
        if(mine.Dark!=baseline.Dark)disk.Dark=mine.Dark;
        if(mine.NewDocumentsText!=baseline.NewDocumentsText)disk.NewDocumentsText=mine.NewDocumentsText;
        if(mine.AlwaysEditing!=baseline.AlwaysEditing)disk.AlwaysEditing=mine.AlwaysEditing;
        if(mine.HideMarkers!=baseline.HideMarkers)disk.HideMarkers=mine.HideMarkers;
        if(mine.ContinueSession!=baseline.ContinueSession)disk.ContinueSession=mine.ContinueSession;
        if(mine.RememberFilePosition!=baseline.RememberFilePosition)disk.RememberFilePosition=mine.RememberFilePosition;
        if(mine.ReplacePreview!=baseline.ReplacePreview)disk.ReplacePreview=mine.ReplacePreview;
        if(mine.CompareMineLeft!=baseline.CompareMineLeft)disk.CompareMineLeft=mine.CompareMineLeft;
        if(mine.FocusMode!=baseline.FocusMode)disk.FocusMode=mine.FocusMode;
        if(mine.FocusLastLevel!=baseline.FocusLastLevel)disk.FocusLastLevel=mine.FocusLastLevel;
        if(mine.TypewriterMode!=baseline.TypewriterMode)disk.TypewriterMode=mine.TypewriterMode;
        if(mine.ReadingWidth!=baseline.ReadingWidth)disk.ReadingWidth=mine.ReadingWidth;if(mine.ImmersionBarPinned!=baseline.ImmersionBarPinned)disk.ImmersionBarPinned=mine.ImmersionBarPinned;
        if(mine.HeadingMarkStyle!=baseline.HeadingMarkStyle)disk.HeadingMarkStyle=mine.HeadingMarkStyle;
        if(mine.HeadingMarkLast!=baseline.HeadingMarkLast)disk.HeadingMarkLast=mine.HeadingMarkLast;
        if(mine.AutoUpdateChoice!=baseline.AutoUpdateChoice)disk.AutoUpdateChoice=mine.AutoUpdateChoice;
        if(!String.Equals(mine.UpdateCheckedDate,baseline.UpdateCheckedDate,StringComparison.Ordinal))disk.UpdateCheckedDate=mine.UpdateCheckedDate;
        if(!String.Equals(mine.SkippedUpdateVersion,baseline.SkippedUpdateVersion,StringComparison.Ordinal))disk.SkippedUpdateVersion=mine.SkippedUpdateVersion;
        if(mine.OpenInTabs!=baseline.OpenInTabs)disk.OpenInTabs=mine.OpenInTabs;
        if(mine.NumberedList!=baseline.NumberedList)disk.NumberedList=mine.NumberedList;
        if(mine.WordWrap!=baseline.WordWrap)disk.WordWrap=mine.WordWrap;
        if(mine.GpuAcceleration!=baseline.GpuAcceleration)disk.GpuAcceleration=mine.GpuAcceleration;
        if(mine.HeadingLevel!=baseline.HeadingLevel)disk.HeadingLevel=mine.HeadingLevel;
        if(!String.Equals(mine.Language,baseline.Language,StringComparison.Ordinal))disk.Language=mine.Language;
        var mineShortcuts=mine.EffectiveShortcuts();
        if(!mineShortcuts.ContentEquals(baseline.EffectiveShortcuts()))disk.Shortcuts=mineShortcuts;
        if(mine.RecentOff!=baseline.RecentOff)disk.RecentOff=mine.RecentOff;
        if(mine.Recent.Count==0&&baseline.Recent.Count>0)disk.Recent.Clear();
        else disk.Recent=MergeRecents(mine.Recent,baseline.Recent,disk.Recent);
        if(disk.RecentOff)disk.Recent.Clear();
        return disk;
    }
    internal static List<string> MergeRecents(List<string> mine,List<string> baseline,List<string> disk){
        var merged=new List<string>();
        if(mine!=null)for(int i=0;i<mine.Count;i++){string path=mine[i];int before=IndexRecent(baseline,path);if(before<0||i<before)AddRecentPath(merged,path);}
        if(disk!=null)foreach(string path in disk)AddRecentPath(merged,path);
        if(mine!=null)foreach(string path in mine){if(IndexRecent(baseline,path)>=0&&IndexRecent(disk,path)<0)continue;AddRecentPath(merged,path);}
        return merged;
    }
    static int IndexRecent(List<string> paths,string path){if(paths==null)return -1;for(int i=0;i<paths.Count;i++)if(String.Equals(paths[i],path,StringComparison.OrdinalIgnoreCase))return i;return -1;}
    static void AddRecentPath(List<string> paths,string path){if(String.IsNullOrEmpty(path)||paths.Count>=10)return;if(IndexRecent(paths,path)>=0)return;paths.Add(path);}
    internal static void Save(string path,string xml){
        DiskFile.WriteTextAtomic(path,xml,new UTF8Encoding(false));
    }
}
public partial class MainWindow {
    string lastPreferences;
    string LastPreferences(){if(lastPreferences==null&&savedPreferences!=null)lastPreferences=savedPreferences.Serialize();return lastPreferences;}
    ViewPreferences savedPreferences;
    bool preferencesUnreadable;
    static bool hideMarkers;
    static bool gpuAcceleration;
    static int headingMarkStyle,headingMarkLast;
#if PROBES
    internal static string TestPreferencesPath=null;
#endif
    internal static string PreferencesPath {get{
#if PROBES
        if(TestPreferencesPath!=null)return TestPreferencesPath;
#endif
        return Path.Combine(AppDataPaths.Root,"settings.xml");
    }}
    static bool SkipSelfTestPreferences(){
#if PROBES
        return Program.IsSelfTest&&TestPreferencesPath==null;
#else
        return Program.IsSelfTest;
#endif
    }
    static System.Threading.Mutex preferencesFileMutex;
    static System.Threading.Mutex PreferencesFileMutex(){
        if(preferencesFileMutex==null){
            try{preferencesFileMutex=new System.Threading.Mutex(false,"Local\\MDNote-settings");}
            catch(Exception){return null;}
        }
        return preferencesFileMutex;
    }
    static bool LockPreferencesFile(){
        var mutex=PreferencesFileMutex();if(mutex==null)return false;
        try{return mutex.WaitOne(500);}
        catch(System.Threading.AbandonedMutexException){return true;}
        catch(UnauthorizedAccessException){return false;}
    }
    static void UnlockPreferencesFile(bool held){
        var mutex=preferencesFileMutex;if(!held||mutex==null)return;
        try{mutex.ReleaseMutex();}catch(ApplicationException){}
    }
    bool preferencesLoadFailed;
    void LoadPreferences(){
        if(SkipSelfTestPreferences())return;
        FlushZoomBeforeRead(PreferencesPath);
        recentFiles.Clear();
        bool unreadable=false;ViewPreferences value=null;bool held=LockPreferencesFile();
        try{
            // A concurrent settings-file replacement can make reads fail transiently.
            for(int attempt=0;attempt<3&&value==null;attempt++){
                if(!File.Exists(PreferencesPath)){value=ViewPreferences.Load(PreferencesPath);break;}
                bool ioFailure;value=ViewPreferences.Load(PreferencesPath,out unreadable,out ioFailure);
                if(ioFailure){value=null;if(attempt<2)System.Threading.Thread.Sleep(10);}
            }
            preferencesLoadFailed=value==null||unreadable;
            if(value==null){value=new ViewPreferences();value.HideMarkers=true;value.AlwaysEditing=true;value.ApplyDefaultFirstRunLanguage();}
            if(unreadable){
                if(!held)preferencesUnreadable=true;
                else try{string backup=PreferencesPath+".bak";if(File.Exists(backup))File.Delete(backup);File.Move(PreferencesPath,backup);}
                catch(IOException){preferencesUnreadable=true;}catch(UnauthorizedAccessException){preferencesUnreadable=true;}
            }
        }finally{UnlockPreferencesFile(held);}
        if(!preferencesLoadFailed)LoadShortcutProfile(value);
        recentFiles.AddRange(value.Recent);recentOff=value.RecentOff;language=value.Language;rememberedWindow=value.WindowPlacement;newDocumentsText=value.NewDocumentsText;alwaysEditing=value.AlwaysEditing;hideMarkers=value.HideMarkers;lastHeadingLevel=value.HeadingLevel;numberedList=value.NumberedList;openInTabs=value.OpenInTabs;family=value.Family;fontSize=value.Size;customColor=value.Color;dark=value.Dark;linePercent=value.LinePercent;customLinePercent=value.CustomLinePercent;wordWrap=value.WordWrap;gpuAcceleration=value.GpuAcceleration;continueSession=value.ContinueSession;rememberFilePosition=value.RememberFilePosition;replacePreview=value.ReplacePreview;compareMineLeft=value.CompareMineLeft;focusMode=value.FocusMode;focusLastLevel=value.FocusLastLevel;typewriterMode=value.TypewriterMode;readingWidth=value.ReadingWidth;immersionBarPinned=value.ImmersionBarPinned;headingMarkStyle=value.HeadingMarkStyle;headingMarkLast=value.HeadingMarkLast;autoUpdateChoice=value.AutoUpdateChoice;updateCheckedDate=value.UpdateCheckedDate;skippedUpdateVersion=value.SkippedUpdateVersion;savedPreferences=value.Copy();lastPreferences=null;Loaded+=delegate{if(wrapToggle!=null){wrapToggle.IsChecked=wordWrap;}if(focusMode!=0||typewriterMode)SyncFocusModes();};
    }
    ViewPreferences WindowPreferences(){return new ViewPreferences {WindowPlacement=rememberedWindow,NewDocumentsText=newDocumentsText,AlwaysEditing=alwaysEditing,HideMarkers=hideMarkers,ContinueSession=continueSession,RememberFilePosition=rememberFilePosition,ReplacePreview=replacePreview,CompareMineLeft=compareMineLeft,FocusMode=focusMode,FocusLastLevel=focusLastLevel,TypewriterMode=typewriterMode,ReadingWidth=readingWidth,ImmersionBarPinned=immersionBarPinned,HeadingMarkStyle=headingMarkStyle,HeadingMarkLast=headingMarkLast,AutoUpdateChoice=autoUpdateChoice,UpdateCheckedDate=updateCheckedDate,SkippedUpdateVersion=skippedUpdateVersion,Shortcuts=ShortcutStore.Current,HeadingLevel=lastHeadingLevel,NumberedList=numberedList,Recent=new List<string>(recentFiles),RecentOff=recentOff,Language=language,OpenInTabs=openInTabs,Family=family,Size=fontSize,Color=customColor,Dark=dark,LinePercent=linePercent,CustomLinePercent=customLinePercent,WordWrap=wordWrap,GpuAcceleration=gpuAcceleration};}
    bool PreferencesDirty(){if(savedPreferences==null)return true;ViewPreferences mine=WindowPreferences();mine.WindowPlacement=savedPreferences.WindowPlacement;return mine.Serialize()!=savedPreferences.Serialize();}
    ViewPreferences ReadPreferencesFromDisk(){
        if(!File.Exists(PreferencesPath))return null;
        try{if(File.ReadAllText(PreferencesPath).Length==0)return null;}catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
        bool unreadable,ioFailure;var disk=ViewPreferences.Load(PreferencesPath,out unreadable,out ioFailure);
        return unreadable||ioFailure?null:disk;
    }
    static bool shortcutSavePending;
    void LoadShortcutProfile(ViewPreferences value){
        if(shortcutSavePending)return;
        if(ShortcutStore.Apply(value.Shortcuts))SyncOtherWindowBaselines(delegate(ViewPreferences other){
            other.Shortcuts=value.Shortcuts;other.ShortcutsMigrated=value.ShortcutsMigrated;
        });
    }
    internal void ApplyShortcutProfile(ShortcutProfile profile){
        if(profile==null)return;
        shortcutSavePending=ShortcutStore.Apply(profile)||shortcutSavePending;
        SavePreferences();
    }
    void AdoptSavedShortcuts(ShortcutProfile profile){
        shortcutSavePending=false;
        savedPreferences.Shortcuts=profile;savedPreferences.ShortcutsMigrated=false;
        SyncOtherWindowBaselines(delegate(ViewPreferences value){value.Shortcuts=profile;value.ShortcutsMigrated=false;});
        ShortcutStore.Apply(profile);
    }
    [ThreadStatic] static MainWindow pendingZoomOwner;
    System.Windows.Threading.DispatcherTimer zoomSaveTimer;
    System.Windows.Application zoomSaveApplication;
    string zoomSavePath;
    void QueueZoomPreferences(){
        if(SkipSelfTestPreferences()||preferencesUnreadable)return;
        if(pendingZoomOwner!=null&&pendingZoomOwner!=this)pendingZoomOwner.FlushZoomPreferences();
        if(savedPreferences.Size==fontSize){CancelZoomPreferences();return;}
        if(fileOpenClosed||Dispatcher.HasShutdownStarted){SavePreferences();return;}
        if(zoomSaveTimer==null){
            zoomSaveTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background,Dispatcher){Interval=EditorIdleDelay};
            zoomSaveTimer.Tick+=ZoomSaveDue;
            Closed+=ZoomSaveDue;
        }
        if(pendingZoomOwner!=this){
            pendingZoomOwner=this;zoomSavePath=PreferencesPath;
            Dispatcher.ShutdownStarted+=ZoomSaveDue;
            zoomSaveApplication=System.Windows.Application.Current;
            if(zoomSaveApplication!=null)zoomSaveApplication.SessionEnding+=ZoomSaveDue;
        }
        zoomSaveTimer.Stop();zoomSaveTimer.Start();
    }
    void CancelZoomPreferences(){
        if(pendingZoomOwner!=this)return;
        pendingZoomOwner=null;zoomSaveTimer.Stop();zoomSavePath=null;
        Dispatcher.ShutdownStarted-=ZoomSaveDue;
        if(zoomSaveApplication!=null){zoomSaveApplication.SessionEnding-=ZoomSaveDue;zoomSaveApplication=null;}
    }
    void ZoomSaveDue(object sender,EventArgs args){FlushZoomPreferences();}
    void FlushZoomPreferences(){
        if(pendingZoomOwner!=this)return;
        if(String.Equals(zoomSavePath,PreferencesPath,StringComparison.OrdinalIgnoreCase))SavePreferences();
        else CancelZoomPreferences();
    }
    internal static void FlushZoomBeforeRead(string path){
        var owner=pendingZoomOwner;
        if(owner!=null&&String.Equals(owner.zoomSavePath,path,StringComparison.OrdinalIgnoreCase))owner.FlushZoomPreferences();
    }
    void SavePreferences(){
        CancelZoomPreferences();
        if((SkipSelfTestPreferences())||preferencesUnreadable)return;
        FlushZoomBeforeRead(PreferencesPath);
        bool held=LockPreferencesFile();string broadcastLanguage=null,writtenXml=null;ShortcutProfile persistedShortcuts=null;ViewPreferences persistedRecent=null;
        if(!held)return;
        try{
            ViewPreferences mine=WindowPreferences(),disk=ReadPreferencesFromDisk();if(disk==null&&File.Exists(PreferencesPath))return;
            string diskXml=disk==null?null:disk.Serialize();
            bool migrate=disk!=null&&disk.ShortcutsMigrated;
            ShortcutProfile diskShortcuts=disk==null?null:disk.Shortcuts;
            ViewPreferences merged=disk==null?mine:ViewPreferences.MergePreferences(mine,savedPreferences,disk);
            if(shortcutSavePending)merged.Shortcuts=mine.Shortcuts;
            string xml=merged.Serialize();
            if(!migrate&&!shortcutSavePending&&xml==diskXml){
                savedPreferences=mine.Copy();savedPreferences.Shortcuts=merged.Shortcuts;
                persistedRecent=merged;
                if(!merged.Shortcuts.ContentEquals(mine.Shortcuts))persistedShortcuts=merged.Shortcuts;
            }else{
                string previousLanguage=savedPreferences==null?null:savedPreferences.Language;
                try{ViewPreferences.Save(PreferencesPath,xml);writtenXml=xml;savedPreferences=mine.Copy();savedPreferences.Shortcuts=merged.Shortcuts;persistedRecent=merged;if(migrate||shortcutSavePending||!merged.Shortcuts.ContentEquals(diskShortcuts)||!merged.Shortcuts.ContentEquals(mine.Shortcuts))persistedShortcuts=merged.Shortcuts;if(previousLanguage!=null&&!String.Equals(mine.Language,previousLanguage,StringComparison.Ordinal))broadcastLanguage=mine.Language;}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }finally{UnlockPreferencesFile(held);}
        if(persistedRecent!=null){
            AdoptRecent(persistedRecent,false);
            lastPreferences=writtenXml;
            SyncOtherWindowPreferences(delegate(MainWindow other){other.AdoptRecent(persistedRecent,true);});
        }
        if(persistedShortcuts!=null)AdoptSavedShortcuts(persistedShortcuts);
        if(broadcastLanguage!=null)ApplyLanguageToOtherWindows(broadcastLanguage);
    }
    void SyncOtherWindowPreferences(Action<MainWindow> update){
        var app=System.Windows.Application.Current;if(app==null||update==null)return;
        foreach(System.Windows.Window candidate in app.Windows){
            var other=candidate as MainWindow;
            if(other==null||Object.ReferenceEquals(other,this))continue;
            update(other);
        }
    }
    internal void SyncOtherWindowBaselines(Action<ViewPreferences> update){
        if(update==null)return;
        SyncOtherWindowPreferences(delegate(MainWindow other){
            if(other.savedPreferences!=null){update(other.savedPreferences);other.lastPreferences=null;}
        });
    }
    void ApplyLanguageToOtherWindows(string code){
        SyncOtherWindowPreferences(delegate(MainWindow window){
            if(window.savedPreferences!=null){window.savedPreferences.Language=code;window.lastPreferences=null;}
            if(String.Equals(window.language,code,StringComparison.Ordinal))return;
            window.language=code;window.ApplyLanguage();window.RefreshShortcutLabels();
        });
    }
    void SaveWindowPlacement(){
        if((SkipSelfTestPreferences())||preferencesUnreadable)return;
        if(pendingZoomOwner==this){SavePreferences();return;}
        FlushZoomBeforeRead(PreferencesPath);
        if(shortcutSavePending||savedPreferences!=null&&savedPreferences.ShortcutsMigrated||PreferencesDirty()){SavePreferences();return;}
        bool defaultsOnly=false;bool held=LockPreferencesFile();
        if(!held)return;
        try{
            ViewPreferences disk=ReadPreferencesFromDisk();
            if(disk==null)defaultsOnly=!File.Exists(PreferencesPath);
            else{
                string diskXml=disk.Serialize();
                if(rememberedWindow.Length>0||disk.WindowPlacement.Length==0)disk.WindowPlacement=rememberedWindow;
                string xml=disk.Serialize();
                if(xml==diskXml){lastPreferences=xml;savedPreferences=WindowPreferences().Copy();return;}
                try{ViewPreferences.Save(PreferencesPath,xml);lastPreferences=xml;savedPreferences=WindowPreferences().Copy();}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }finally{UnlockPreferencesFile(held);}
        if(defaultsOnly)SavePreferences();
    }
}
}
