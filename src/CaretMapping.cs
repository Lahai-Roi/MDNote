using System;
namespace MDNote {
internal static class ModeLines {
    internal static string Canonical(string value){
        return value.IndexOf('\r')<0?value:value.Replace("\r\n","\n").Replace('\r','\n');
    }
    static int After(string value,int at,int limit){
        return at+(value[at]=='\r'&&at+1<limit&&value[at+1]=='\n'?2:1);
    }
    internal static int End(string value,int start,out int next,int limit=Int32.MaxValue){
        limit=Math.Min(limit,value.Length);
        int end=start;
        while(end<limit&&value[end]!='\r'&&value[end]!='\n')end++;
        next=end<limit?After(value,end,limit):end;
        return end;
    }
    internal static int Locate(string value,int rawOffset,out int lineStart){
        int line=1,end=Math.Min(rawOffset,value.Length);
        lineStart=0;
        for(int i=0;i<end;i++){
            if(value[i]!='\r'&&value[i]!='\n')continue;
            lineStart=After(value,i,value.Length);
            i=lineStart-1;
            line++;
        }
        return line;
    }
    internal static int CanonicalLength(string value,int end){
        int length=end;
        for(int i=0;i+1<end;){
            int cr=value.IndexOf('\r',i,end-i-1);
            if(cr<0)break;
            i=After(value,cr,end);
            if(i==cr+2)length--;
        }
        return length;
    }
    internal static bool SameCanonical(string raw,int start,int end,string rendered,int marker=-1){
        int length=end-start;
        if(raw.IndexOf('\r',start,length)<0){
            if(marker<0)return length==rendered.Length&&String.CompareOrdinal(raw,start,rendered,0,length)==0;
            return length==rendered.Length-1&&String.CompareOrdinal(raw,start,rendered,0,marker)==0&&
                String.CompareOrdinal(raw,start+marker,rendered,marker+1,length-marker)==0;
        }
        int at=0;
        while(start<end){
            if(at==marker)at++;
            char c=raw[start];
            start=c=='\r'?After(raw,start,end):start+1;
            if(at==rendered.Length||rendered[at++]!=(c=='\r'?'\n':c))return false;
        }
        if(at==marker)at++;
        return at==rendered.Length;
    }
    internal static string[] Split(string value,int length){
        int unused;
        var lines=new string[Locate(value,length,out unused)];
        int start=0;
        for(int i=0;i<lines.Length;i++){
            int next,end=End(value,start,out next,length);
            string previous=i==0?null:lines[i-1];
            lines[i]=previous!=null&&previous.Length==end-start&&String.CompareOrdinal(value,start,previous,0,previous.Length)==0
                ?previous:value.Substring(start,end-start);
            start=next;
        }
        return lines;
    }
}
public partial class MainWindow {
static string Canonical(string value){return ModeLines.Canonical(value);}
static int ActualSourceOffset(string value,int canonical){
    int end=Math.Max(0,Math.Min(canonical,value.Length));
    for(int at=0;at<end&&end<value.Length;){
        int cr=value.IndexOf('\r',at,end-at);
        if(cr<0)break;
        at=cr+1;
        if(value[at]=='\n'){at++;end++;}
    }
    return end;
}
}}
