using System;using System.IO;
namespace MDNote {
internal static class AppDataPaths {
    internal const string MarkerName="portable-data.ini";
    static string root;static readonly object gate=new object();
    internal static string LocalRoot {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MDNote");}}
    internal static string Root {get{lock(gate){if(root==null)root=Resolve();return root;}}}
    internal static bool Portable {get{return !String.Equals(Root,LocalRoot,StringComparison.OrdinalIgnoreCase);}}
    static string Resolve(){
        try{
            string exeDir=AppDomain.CurrentDomain.BaseDirectory;
            if(String.IsNullOrEmpty(exeDir)||!File.Exists(Path.Combine(exeDir,MarkerName)))return LocalRoot;
            string data=Path.Combine(exeDir,"data");
            Directory.CreateDirectory(data);
            using(new FileStream(Path.Combine(data,"write-test-"+Guid.NewGuid().ToString("N")+".tmp"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
            CopyOldSettings(data);
            return data;
        }catch(Exception){return LocalRoot;}
    }
    static void CopyOldSettings(string data){
        string temp=null;
        try{string target=Path.Combine(data,"settings.xml");string source=Path.Combine(LocalRoot,"settings.xml");
            if(File.Exists(target)||!File.Exists(source))return;
            temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.Copy(source,temp,false);File.Move(temp,target);temp=null;}
        catch(Exception){}
        finally{if(temp!=null)try{File.Delete(temp);}catch(Exception){}}
    }
}
}
