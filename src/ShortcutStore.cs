using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Input;
using System.Xml;

namespace MDNote {
    internal struct ShortcutGesture : IEquatable<ShortcutGesture> {
        internal const ModifierKeys SupportedModifiers=ModifierKeys.Control|ModifierKeys.Shift|ModifierKeys.Alt;
        internal readonly ModifierKeys Modifiers;
        internal readonly Key MainKey;
        internal bool IsEmpty {get{return MainKey==Key.None;}}
        internal bool IsBareFunctionKey {get{return Modifiers==ModifierKeys.None&&IsFunctionKey(MainKey);}}

        ShortcutGesture(ModifierKeys modifiers,Key key){Modifiers=modifiers;MainKey=key;}
        public bool Equals(ShortcutGesture other){return Modifiers==other.Modifiers&&MainKey==other.MainKey;}
        public override bool Equals(object obj){return obj is ShortcutGesture&&Equals((ShortcutGesture)obj);}
        public override int GetHashCode(){return ((int)MainKey<<4)|(int)Modifiers;}

        internal static Key EventKey(KeyEventArgs e,bool captureIme){
            if(e.Key==Key.System)return e.SystemKey;
            if(e.Key==Key.ImeProcessed)return captureIme?e.ImeProcessedKey:Key.None;
            return e.Key==Key.DeadCharProcessed?Key.None:e.Key;
        }
        internal static ModifierKeys ModifierOf(Key key){
            switch(key){
                case Key.LeftCtrl:case Key.RightCtrl:return ModifierKeys.Control;
                case Key.LeftShift:case Key.RightShift:return ModifierKeys.Shift;
                case Key.LeftAlt:case Key.RightAlt:return ModifierKeys.Alt;
                case Key.LWin:case Key.RWin:return ModifierKeys.Windows;
                default:return ModifierKeys.None;
            }
        }
        static bool IsFunctionKey(Key key){return key>=Key.F1&&key<=Key.F24;}
        internal static bool TryCreate(ModifierKeys modifiers,Key key,out ShortcutGesture gesture){
            gesture=default(ShortcutGesture);
            if((modifiers&~SupportedModifiers)!=0||ModifierOf(key)!=ModifierKeys.None)return false;
            if(key<Key.Back||key>=Key.OemAttn||key==Key.System||key==Key.ImeProcessed)return false;
            switch(key){
                case Key.KanaMode:case Key.JunjaMode:case Key.FinalMode:case Key.HanjaMode:
                case Key.ImeConvert:case Key.ImeNonConvert:case Key.ImeAccept:case Key.ImeModeChange:return false;
                case Key.Add:key=Key.OemPlus;break;
                case Key.Subtract:key=Key.OemMinus;break;
                case Key.NumPad0:key=Key.D0;break;
            }
            gesture=new ShortcutGesture(modifiers,key);return true;
        }
        internal bool IsAssignable {
            get {
                if(IsEmpty)return false;
                bool ctrl=(Modifiers&ModifierKeys.Control)!=0,alt=(Modifiers&ModifierKeys.Alt)!=0;
                if(!ctrl&&!alt&&!IsFunctionKey(MainKey))return false;
                if(MainKey==Key.Escape||MainKey==Key.PrintScreen)return false;
                if(alt&&(MainKey==Key.F4||MainKey==Key.Space||MainKey==Key.Tab))return false;
                if(Modifiers==ModifierKeys.Alt&&(MainKey==Key.F||MainKey==Key.E||MainKey==Key.V||MainKey==Key.H||MainKey==Key.Back))return false;
                if(ctrl&&alt&&(MainKey==Key.Delete||MainKey==Key.Enter))return false;
                if(alt&&!ctrl&&(MainKey==Key.A||MainKey==Key.R||MainKey==Key.L))return false;
                if(Modifiers==ModifierKeys.Control&&(MainKey==Key.C||MainKey==Key.X||MainKey==Key.V||MainKey==Key.A||
                    MainKey==Key.Z||MainKey==Key.Y||MainKey==Key.Insert||MainKey==Key.Back||MainKey==Key.Delete))return false;
                if(Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&MainKey==Key.Z)return false;
                if(MainKey==Key.Left||MainKey==Key.Right||MainKey==Key.Up||MainKey==Key.Down||
                    MainKey==Key.Home||MainKey==Key.End||MainKey==Key.PageUp||MainKey==Key.PageDown){
                    if(!alt)return false;
                    if((Modifiers&ModifierKeys.Shift)!=0&&(ctrl||MainKey==Key.Left||MainKey==Key.Right||MainKey==Key.Home||MainKey==Key.End))return false;
                }
                return true;
            }
        }
        internal static string ModifierPrefix(ModifierKeys modifiers){
            return ((modifiers&ModifierKeys.Control)!=0?"Ctrl+":"")+((modifiers&ModifierKeys.Shift)!=0?"Shift+":"")+((modifiers&ModifierKeys.Alt)!=0?"Alt+":"");
        }
        internal static bool TryParse(string text,out ShortcutGesture gesture){
            gesture=default(ShortcutGesture);text=(text??"").Trim();
            if(text.Length==0)return true;
            if(text.Length>64)return false;
            if(text.EndsWith("++",StringComparison.Ordinal))text=text.Substring(0,text.Length-1)+"Plus";
            string[] tokens=text.Split('+');if(tokens.Length>4)return false;
            ModifierKeys mods=ModifierKeys.None;
            for(int i=0;i<tokens.Length-1;i++){
                ModifierKeys next;switch(tokens[i].Trim().ToUpperInvariant()){
                    case "CTRL":case "CONTROL":next=ModifierKeys.Control;break;
                    case "SHIFT":next=ModifierKeys.Shift;break;
                    case "ALT":next=ModifierKeys.Alt;break;
                    default:return false;
                }
                if((mods&next)!=0)return false;mods|=next;
            }
            string token=tokens[tokens.Length-1].Trim();Key key;
            if(token.Length==1&&token[0]>='0'&&token[0]<='9')key=(Key)((int)Key.D0+token[0]-'0');
            else switch(token.ToUpperInvariant()){
                case "PLUS":key=Key.OemPlus;break;
                case "MINUS":case "-":key=Key.OemMinus;break;
                case "COMMA":key=Key.OemComma;break;
                case "PERIOD":case ".":key=Key.OemPeriod;break;
                case "[":key=Key.OemOpenBrackets;break;
                case "]":key=Key.OemCloseBrackets;break;
                case "BACKSPACE":key=Key.Back;break;
                default:
                    if(token.Length==0||!Char.IsLetter(token[0])||token.IndexOf(',')>=0||!Enum.TryParse<Key>(token,true,out key))return false;
                    break;
            }
            return TryCreate(mods,key,out gesture);
        }
        static string KeyToken(Key key){
            if(key>=Key.D0&&key<=Key.D9)return ((char)('0'+(int)key-(int)Key.D0)).ToString();
            switch(key){
                case Key.OemPlus:return "Plus";case Key.OemMinus:return "Minus";
                case Key.OemComma:return "Comma";case Key.OemPeriod:return "Period";
                case Key.OemOpenBrackets:return "[";case Key.OemCloseBrackets:return "]";
                case Key.Back:return "Backspace";case Key.Return:return "Enter";
                case Key.Prior:return "PageUp";case Key.Next:return "PageDown";
                case Key.PrintScreen:return "PrintScreen";
                default:return key.ToString();
            }
        }
        internal string ToStorageText(){return IsEmpty?"":ModifierPrefix(Modifiers)+KeyToken(MainKey);}
        [DllImport("user32.dll",ExactSpelling=true)] static extern uint MapVirtualKeyW(uint code,uint mapType);
        internal string ToDisplayText(){
            if(IsEmpty)return "";
            string token=KeyToken(MainKey);
            switch(MainKey){
                case Key.OemPlus:token="+";break;
                case Key.OemMinus:token="-";break;
                default:
                    if(MainKey>=Key.Oem1&&MainKey<=Key.Oem102){
                        uint value=MapVirtualKeyW((uint)KeyInterop.VirtualKeyFromKey(MainKey),2);
                        // MAPVK_VK_TO_CHAR sets the top bit for a dead key. Never show unprintable results.
                        char ch=(char)(value&0xffff);if(ch!='\0'&&!Char.IsControl(ch)&&!Char.IsSurrogate(ch))token=ch.ToString();
                        else if(MainKey==Key.OemComma)token=",";else if(MainKey==Key.OemPeriod)token=".";
                    }
                    break;
            }
            return ModifierPrefix(Modifiers)+token;
        }
    }

    internal struct ShortcutBinding : IEquatable<ShortcutBinding> {
        internal readonly ShortcutGesture Primary,Secondary;
        internal ShortcutBinding(ShortcutGesture primary,ShortcutGesture secondary){Primary=primary;Secondary=secondary;}
        internal ShortcutGesture Get(int slot){return slot==0?Primary:Secondary;}
        internal ShortcutBinding With(int slot,ShortcutGesture gesture){return slot==0?new ShortcutBinding(gesture,Secondary):new ShortcutBinding(Primary,gesture);}
        public bool Equals(ShortcutBinding other){return Primary.Equals(other.Primary)&&Secondary.Equals(other.Secondary);}
        public override bool Equals(object obj){return obj is ShortcutBinding&&Equals((ShortcutBinding)obj);}
        public override int GetHashCode(){return Primary.GetHashCode()*397^Secondary.GetHashCode();}
    }

    internal sealed class UnknownShortcut {
        internal readonly string Id,Primary,Secondary;
        internal UnknownShortcut(string id,string primary,string secondary){Id=id;Primary=primary;Secondary=secondary;}
    }

    internal sealed class ShortcutProfile {
        readonly ShortcutBinding[] bindings;
        readonly Dictionary<ShortcutGesture,int> slots;
        readonly UnknownShortcut[] unknown;
        internal ShortcutProfile(ShortcutBinding[] bindings,UnknownShortcut[] unknown=null){
            this.bindings=bindings;this.unknown=unknown;slots=new Dictionary<ShortcutGesture,int>();
            for(int i=0;i<bindings.Length;i++)for(int slot=0;slot<2;slot++){
                ShortcutGesture gesture=bindings[i].Get(slot);if(!gesture.IsEmpty)slots.Add(gesture,i*2+slot);
            }
        }
        internal ShortcutBinding GetBinding(string id){var command=ShortcutCatalog.Find(id);return command==null?default(ShortcutBinding):bindings[command.Index];}
        internal ShortcutBinding GetBinding(ShortcutCommand command){return bindings[command.Index];}
        internal bool TryGetCommand(ModifierKeys modifiers,Key key,out string commandId){
            ShortcutGesture gesture;int found;commandId=null;
            if(!ShortcutGesture.TryCreate(modifiers,key,out gesture))return false;
            if(!slots.TryGetValue(gesture,out found)){
                if(key!=Key.OemPlus||modifiers!=(ModifierKeys.Control|ModifierKeys.Shift)||
                   !ShortcutGesture.TryCreate(ModifierKeys.Control,key,out gesture)||!slots.TryGetValue(gesture,out found)||
                   ShortcutCatalog.Commands[found/2].Id!="view.zoomIn")return false;
            }
            commandId=ShortcutCatalog.Commands[found/2].Id;return true;
        }
        internal string DisplayText(string id,bool includeSecondary=false){
            var binding=GetBinding(id);string text=binding.Primary.ToDisplayText();if(binding.Secondary.IsEmpty)return text;
            if(text.Length>0&&!includeSecondary)return text;
            string secondary=binding.Secondary.ToDisplayText();return text.Length==0?secondary:text+" / "+secondary;
        }
        internal bool TrySetBinding(string id,int slot,ShortcutGesture gesture,bool replaceExisting,out ShortcutProfile result,out string conflictId){
            result=this;conflictId=null;var command=ShortcutCatalog.Find(id);
            if(command==null||command.Fixed||(slot!=0&&slot!=1)||(!gesture.IsEmpty&&!gesture.IsAssignable))return false;
            int target=command.Index*2+slot;
            if(bindings[command.Index].Get(slot).Equals(gesture))return true;
            int occupied;
            if(!gesture.IsEmpty&&slots.TryGetValue(gesture,out occupied)){
                var other=ShortcutCatalog.Commands[occupied/2];
                if(other!=command){conflictId=other.Id;if(other.Fixed||!replaceExisting)return false;}
            }else occupied=-1;
            var copy=(ShortcutBinding[])bindings.Clone();
            if(occupied>=0)copy[occupied/2]=copy[occupied/2].With(occupied%2,default(ShortcutGesture));
            copy[command.Index]=copy[command.Index].With(slot,gesture);
            result=new ShortcutProfile(copy,unknown);return true;
        }
        internal ShortcutProfile WithKnownBindings(ShortcutProfile profile){return Object.ReferenceEquals(unknown,profile.unknown)?profile:new ShortcutProfile(profile.bindings,unknown);}
        internal bool ContentEquals(ShortcutProfile other){
            if(Object.ReferenceEquals(this,other))return true;
            if(other==null)return false;
            for(int i=0;i<bindings.Length;i++)if(!bindings[i].Equals(other.bindings[i]))return false;
            if(Object.ReferenceEquals(unknown,other.unknown))return true;
            if(unknown==null||other.unknown==null||unknown.Length!=other.unknown.Length)return false;
            for(int i=0;i<unknown.Length;i++)if(unknown[i].Id!=other.unknown[i].Id||unknown[i].Primary!=other.unknown[i].Primary||unknown[i].Secondary!=other.unknown[i].Secondary)return false;
            return true;
        }
        internal void AppendUnknown(XmlElement parent){
            if(unknown!=null)foreach(var item in unknown)ShortcutStore.AppendBinding(parent,item.Id,item.Primary,item.Secondary);
        }
    }

    internal enum ShortcutImportError { None, TooLarge, InvalidEncoding, InvalidHeader, NewerVersion, NoValidBindings }
    internal struct ShortcutImportReport {
        internal ShortcutImportError Error;
        internal int Applied,Skipped,DisplacedDefaults;
    }

    internal static class ShortcutStore {
        internal const string ExportFileName="MDNote-shortcuts.txt";
        internal const int MaxImportBytes=256*1024;
        const string Version="1";
        static readonly UTF8Encoding utf8=new UTF8Encoding(false,true);
        internal static readonly ShortcutProfile Defaults=new ShortcutProfile(DefaultBindings());
        internal static ShortcutProfile Current {get;private set;}
        internal static event EventHandler Changed;
        static ShortcutStore(){Current=Defaults;}

        internal static bool Apply(ShortcutProfile profile){
            if(profile==null||Current.ContentEquals(profile))return false;
            Current=profile;var changed=Changed;if(changed!=null)changed(null,EventArgs.Empty);return true;
        }
        internal static bool TryGetCommand(ModifierKeys modifiers,Key key,out string commandId){return Current.TryGetCommand(modifiers,key,out commandId);}
        internal static string DisplayText(string id,bool includeSecondary=false){return Current.DisplayText(id,includeSecondary);}
        static ShortcutBinding[] DefaultBindings(){
            var result=new ShortcutBinding[ShortcutCatalog.Commands.Count];
            foreach(var command in ShortcutCatalog.Commands)result[command.Index]=command.Defaults;
            return result;
        }
        static bool Allowed(ShortcutGesture gesture){return gesture.IsEmpty||gesture.IsAssignable;}
        static bool TryReadBinding(string primary,string secondary,out ShortcutBinding binding){
            binding=default(ShortcutBinding);ShortcutGesture first,second;
            if(!ShortcutGesture.TryParse(primary,out first)||!ShortcutGesture.TryParse(secondary,out second))return false;
            bool firstAllowed=Allowed(first),secondAllowed=Allowed(second);
            if(!firstAllowed)first=default(ShortcutGesture);
            if(!secondAllowed)second=default(ShortcutGesture);
            if((!firstAllowed||!secondAllowed)&&first.IsEmpty&&second.IsEmpty)return false;
            if(!first.IsEmpty&&first.Equals(second))return false;
            binding=new ShortcutBinding(first,second);return true;
        }

        sealed class StagedBindings {
            readonly ShortcutBinding[] bindings=new ShortcutBinding[ShortcutCatalog.Commands.Count];
            readonly bool[] accepted=new bool[ShortcutCatalog.Commands.Count];
            readonly HashSet<ShortcutGesture> claimed=new HashSet<ShortcutGesture>();
            internal StagedBindings(){
                foreach(var command in ShortcutCatalog.Commands)if(command.Fixed)TryAdd(command,command.Defaults);
            }
            internal bool TryAdd(ShortcutCommand command,ShortcutBinding binding){
                if(accepted[command.Index]||claimed.Contains(binding.Primary)||claimed.Contains(binding.Secondary))return false;
                accepted[command.Index]=true;bindings[command.Index]=binding;
                if(!binding.Primary.IsEmpty)claimed.Add(binding.Primary);
                if(!binding.Secondary.IsEmpty)claimed.Add(binding.Secondary);
                return true;
            }
            internal ShortcutProfile Finish(out int displaced,UnknownShortcut[] unknown=null){
                displaced=0;
                foreach(var command in ShortcutCatalog.Commands)if(!accepted[command.Index]){
                    var binding=command.Defaults;
                    for(int slot=0;slot<2;slot++)if(claimed.Contains(binding.Get(slot))){binding=binding.With(slot,default(ShortcutGesture));displaced++;}
                    bindings[command.Index]=binding;
                }
                return new ShortcutProfile(bindings,unknown);
            }
        }

        internal static ShortcutProfile ReadSettings(XmlElement root){bool migratedLegacy;return ReadSettings(root,out migratedLegacy);}
        internal static ShortcutProfile ReadSettings(XmlElement root,out bool migratedLegacy){
            migratedLegacy=false;
            if(root==null)return Defaults;
            XmlElement section=Child(root,"Shortcuts");
            if(section==null)return MigrateLegacy(root,out migratedLegacy);
            if(section.GetAttribute("version")!=Version||!section.HasChildNodes)return Defaults;
            var staging=new StagedBindings();List<UnknownShortcut> unknown=null;
            foreach(XmlNode node in section.ChildNodes){
                var item=node as XmlElement;if(!Named(item,"Bind"))continue;
                string id=item.GetAttribute("id"),first=item.GetAttribute("primary"),second=item.GetAttribute("secondary");
                var command=ShortcutCatalog.Find(id);ShortcutBinding binding;
                if(command==null){
                    if(id.Length==0)continue;
                    if(unknown==null)unknown=new List<UnknownShortcut>();
                    unknown.Add(new UnknownShortcut(id,first,second));
                }else if(!command.Fixed&&TryReadBinding(first,second,out binding))staging.TryAdd(command,binding);
            }
            int unused;return staging.Finish(out unused,unknown==null?null:unknown.ToArray());
        }
        static bool Named(XmlElement element,string name){return element!=null&&element.NamespaceURI.Length==0&&element.LocalName==name;}
        static XmlElement Child(XmlElement root,string name){
            foreach(XmlNode node in root.ChildNodes){var e=node as XmlElement;if(Named(e,name))return e;}return null;
        }
        internal static string[] LegacyFunctionKeys(ShortcutProfile profile){
            profile=profile??Defaults;
            var keys=new string[12];
            for(int i=0;i<keys.Length;i++){
                string id;ShortcutCommand command=profile.TryGetCommand(ModifierKeys.None,(Key)((int)Key.F1+i),out id)?ShortcutCatalog.Find(id):null;
                keys[i]=command==null?"none":command.LegacyId??"none";
            }
            return keys;
        }
        internal static void WriteSettings(XmlElement root,ShortcutProfile profile){
            if(root==null)throw new ArgumentNullException("root");
            profile=profile??Defaults;var section=root.OwnerDocument.CreateElement("Shortcuts");section.SetAttribute("version",Version);
            if(!Object.ReferenceEquals(profile,Defaults)){
                foreach(var command in ShortcutCatalog.Commands){
                    var binding=profile.GetBinding(command);
                    if(!command.Fixed&&!binding.Equals(command.Defaults))AppendBinding(section,command.Id,binding.Primary.ToStorageText(),binding.Secondary.ToStorageText());
                }
                profile.AppendUnknown(section);
            }
            var previous=Child(root,"Shortcuts");if(previous==null)root.AppendChild(section);else root.ReplaceChild(section,previous);
            var oldKeys=new List<XmlNode>();
            foreach(XmlNode node in root.ChildNodes)if(Named(node as XmlElement,"FunctionKey"))oldKeys.Add(node);
            foreach(XmlNode old in oldKeys)root.RemoveChild(old);
            string[] legacy=LegacyFunctionKeys(profile);
            for(int i=0;i<legacy.Length;i++){
                var item=root.OwnerDocument.CreateElement("FunctionKey");
                item.SetAttribute("key",(i+1).ToString(CultureInfo.InvariantCulture));
                item.SetAttribute("command",legacy[i]);
                root.AppendChild(item);
            }
        }
        internal static void AppendBinding(XmlElement section,string id,string primary,string secondary){
            var item=section.OwnerDocument.CreateElement("Bind");item.SetAttribute("id",id);item.SetAttribute("primary",primary);item.SetAttribute("secondary",secondary);section.AppendChild(item);
        }
        static ShortcutProfile MigrateLegacy(XmlElement root,out bool hasLegacy){
            var configured=new string[12];hasLegacy=false;
            foreach(XmlNode node in root.ChildNodes){
                var item=node as XmlElement;int key;
                if(!Named(item,"FunctionKey")||!Int32.TryParse(item.GetAttribute("key"),NumberStyles.None,CultureInfo.InvariantCulture,out key)||key<1||key>12)continue;
                string id=item.GetAttribute("command");if(id!="none"&&ShortcutCatalog.FindLegacy(id)==null)continue;
                configured[key-1]=id;hasLegacy=true;
            }
            return hasLegacy?MigrateFunctionKeys(configured):Defaults;
        }
        internal static ShortcutProfile MigrateFunctionKeys(string[] legacy){
            if(legacy==null||legacy.Length!=12)return Defaults;
            var defaults=new ShortcutCommand[12];var values=new ShortcutCommand[12];bool changed=false;
            for(int i=0;i<12;i++){
                string id;Defaults.TryGetCommand(ModifierKeys.None,(Key)((int)Key.F1+i),out id);defaults[i]=ShortcutCatalog.Find(id);
                var command=ShortcutCatalog.FindLegacy(legacy[i]);
                values[i]=legacy[i]=="none"?null:command??defaults[i];
                changed|=values[i]!=defaults[i];
            }
            if(!changed)return Defaults;
            var bindings=DefaultBindings();
            foreach(var command in ShortcutCatalog.Commands)for(int slot=0;slot<2;slot++){
                var key=bindings[command.Index].Get(slot);
                if(key.IsBareFunctionKey&&key.MainKey<=Key.F12)bindings[command.Index]=bindings[command.Index].With(slot,default(ShortcutGesture));
            }
            for(int pass=0;pass<2;pass++)for(int i=0;i<12;i++){
                var command=values[i];if(command==null||(values[i]==defaults[i])!=(pass==1))continue;
                var binding=bindings[command.Index];int slot=binding.Primary.IsEmpty?0:binding.Secondary.IsEmpty?1:-1;
                if(slot<0)continue;
                ShortcutGesture key;ShortcutGesture.TryCreate(ModifierKeys.None,(Key)((int)Key.F1+i),out key);
                bindings[command.Index]=binding.With(slot,key);
            }
            return new ShortcutProfile(bindings);
        }

        internal static string ExportText(ShortcutProfile profile,Func<string,string> translate=null){
            profile=profile??Defaults;var text=new StringBuilder();text.AppendLine("version="+Version);
            ShortcutGroup? group=null;
            foreach(var command in ShortcutCatalog.Commands){
                if(command.Fixed)continue;
                if(group!=command.Group){
                    group=command.Group;string label=ShortcutCatalog.GroupLabel(command.Group);
                    text.AppendLine();text.Append("# [").Append(translate==null?label:translate(label)).AppendLine("]");
                }
                var binding=profile.GetBinding(command);
                text.Append(command.Id).Append(" = ").Append(binding.Primary.ToStorageText());
                if(!binding.Secondary.IsEmpty)text.Append(", ").Append(binding.Secondary.ToStorageText());
                text.AppendLine();
            }
            return text.ToString();
        }
        internal static void ExportFile(string path,ShortcutProfile profile,Func<string,string> translate=null){
            string target=Path.GetFullPath(path);
            string temp=Path.Combine(Path.GetDirectoryName(target),".mdnote-"+Guid.NewGuid().ToString("N")+".tmp");
            byte[] bytes=utf8.GetBytes(ExportText(profile,translate));
            bool staged=false;
            try{
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    staged=true;
                    stream.Write(bytes,0,bytes.Length);stream.Flush(true);
                }
                if(File.Exists(target))File.Replace(temp,target,null);
                else File.Move(temp,target);
                staged=false;
            }finally{if(staged)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
        internal static bool TryImportFile(string path,out ShortcutProfile profile,out ShortcutImportReport report){
            profile=null;report=new ShortcutImportReport();string text;
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(file.Length>MaxImportBytes){report.Error=ShortcutImportError.TooLarge;return false;}
                using(var bytes=new MemoryStream()){
                    byte[] buffer=new byte[4096];int read;
                    while((read=file.Read(buffer,0,buffer.Length))!=0){
                        if(bytes.Length+read>MaxImportBytes){report.Error=ShortcutImportError.TooLarge;return false;}
                        bytes.Write(buffer,0,read);
                    }
                    try{text=utf8.GetString(bytes.GetBuffer(),0,(int)bytes.Length);}
                    catch(DecoderFallbackException){report.Error=ShortcutImportError.InvalidEncoding;return false;}
                }
            }
            return TryImportText(text,out profile,out report);
        }
        internal static bool TryImportText(string text,out ShortcutProfile profile,out ShortcutImportReport report){
            profile=null;report=new ShortcutImportReport();text=text??"";
            try{
                if(text.Length>MaxImportBytes||utf8.GetByteCount(text)>MaxImportBytes){report.Error=ShortcutImportError.TooLarge;return false;}
            }catch(EncoderFallbackException){report.Error=ShortcutImportError.InvalidEncoding;return false;}
            var staging=new StagedBindings();bool hasVersion=false;
            if(text.Length!=0&&text[0]=='﻿')text=text.Substring(1);
            using(var lines=new StringReader(text)){
                string line;
                while((line=lines.ReadLine())!=null){
                    line=line.Trim();if(line.Length==0||line[0]=='#'||line[0]==';')continue;
                    int equal=line.IndexOf('=');
                    string id=equal<0?"":line.Substring(0,equal).Trim(), value=equal<0?"":line.Substring(equal+1).Trim();
                    if(!hasVersion){
                        int version;
                        if(id!="version"||!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out version)||version<1){report.Error=ShortcutImportError.InvalidHeader;return false;}
                        if(version>1){report.Error=ShortcutImportError.NewerVersion;return false;}
                        hasVersion=true;continue;
                    }
                    var command=ShortcutCatalog.Find(id);int comma=value.IndexOf(',');ShortcutBinding binding;
                    if(command==null||command.Fixed||!TryReadBinding(comma<0?value:value.Substring(0,comma),comma<0?"":value.Substring(comma+1),out binding)||!staging.TryAdd(command,binding))report.Skipped++;
                    else report.Applied++;
                }
            }
            if(!hasVersion){report.Error=ShortcutImportError.InvalidHeader;return false;}
            if(report.Applied==0){report.Error=ShortcutImportError.NoValidBindings;return false;}
            profile=staging.Finish(out report.DisplacedDefaults);return true;
        }
    }
}
