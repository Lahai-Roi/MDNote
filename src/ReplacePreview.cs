using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
namespace MDNote {
public partial class MainWindow {
    bool replacePreview;
    int replacePreviewRequest;
    CheckBox replacePreviewBox;
#if PROBES
    internal Func<ReplacePreviewWindow,bool> ReplacePreviewDialog;
    internal bool ReplacePreviewOwnerAway;
#endif
    bool ReplacePreviewOwnerActive(){
#if PROBES
        if(Program.IsSelfTest)return !ReplacePreviewOwnerAway;
#endif
        return IsActive;
    }
    void AddReplacePreviewOption(Panel panel){
        replacePreviewBox=new CheckBox {Content="미리보기",IsChecked=replacePreview,Focusable=false,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0),ToolTip=T("모두 바꾸기 전에 목록에서 바꿀 항목을 고릅니다")};
        replacePreviewBox.Checked+=delegate{SetReplacePreview(true);};
        replacePreviewBox.Unchecked+=delegate{SetReplacePreview(false);};
        panel.Children.Add(replacePreviewBox);
    }
    void SetReplacePreview(bool value){
        if(replacePreview==value)return;
        ShowReplacePreviewState(value);
        SyncOtherWindowPreferences(delegate(MainWindow other){
            other.ShowReplacePreviewState(value);
            if(other.savedPreferences!=null){other.savedPreferences.ReplacePreview=value;other.lastPreferences=null;}
        });
        SavePreferences();
    }
    void ShowReplacePreviewState(bool value){
        replacePreview=value;
        if(replacePreviewBox!=null)replacePreviewBox.IsChecked=value;
    }
    void PreviewReplaceAll(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values){
        var editor=source;var document=editor.Document;var version=document.Version;
        Func<bool> current=delegate{
            SearchMap now;List<int> nowMatches;
            return Object.ReferenceEquals(source,editor)&&Object.ReferenceEquals(editor.Document,document)&&Object.ReferenceEquals(document.Version,version)&&
                !searchBusy&&ReplacementText()==replaceWith&&TryGetReplaceResult(false,out now,out nowMatches)&&
                Object.ReferenceEquals(now,map)&&Object.ReferenceEquals(nowMatches,matches);
        };
        int request=++replacePreviewRequest;
        Action open=null;
        open=delegate{
            if(request!=replacePreviewRequest||!current()||EditorOwnsComposition())return;
            if(!ReplacePreviewOwnerActive()){
                EventHandler back=null;
                back=delegate{Activated-=back;Dispatcher.BeginInvoke(DispatcherPriority.Input,open);};
                Activated+=back;
                return;
            }
            SearchHighlight.PrepareMatches(map,matches,queryLength,document.TextLength);
            var window=new ReplacePreviewWindow(this,new ReplacePreviewSource(map,matches,queryLength,replaceWith,values,document),T,family,dark);
            if(!RunModalDialog(delegate{return ShowReplacePreview(window);}))return;
            if(!current()){ShowStatusNotice(T("그사이 문서나 검색 결과가 바뀌어 바꾸지 않았습니다."));return;}
            ReplaceSelectedMatches(map,matches,queryLength,replaceWith,values,window.Selected);
        };
        Dispatcher.BeginInvoke(DispatcherPriority.Input,open);
    }
    bool ShowReplacePreview(ReplacePreviewWindow window){
#if PROBES
        if(ReplacePreviewDialog!=null)return ReplacePreviewDialog(window);
#endif
        return window.ShowDialog()==true;
    }
    void ReplaceSelectedMatches(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,System.Collections.BitArray selected){
        int count=0;
        for(int i=0;i<matches.Count;i++)if(selected[i])count++;
        if(count==0)return;
        if(count==matches.Count){ApplyReplaceAll(map,matches,queryLength,replaceWith,values);return;}
        var chosen=new List<int>(count);
        var lengths=map.Lengths==null?null:new List<int>(count);
        var chosenValues=values==null?null:new string[count];
        for(int i=0;i<matches.Count;i++){
            if(!selected[i])continue;
            if(chosenValues!=null)chosenValues[chosen.Count]=values[i];
            chosen.Add(matches[i]);
            if(lengths!=null)lengths.Add(map.Lengths[i]);
        }
        var subset=map.ForSubset(lengths);
        SearchHighlight.PrepareMatches(subset,chosen,queryLength,source.Document.TextLength);
        ApplyReplaceAll(subset,chosen,queryLength,replaceWith,chosenValues);
    }
    sealed class ReplacePreviewSource : IReplacePreviewSource {
        const int ContextCharacters=160,ValueCharacters=400;
        readonly SearchMap map;
        readonly List<int> matches;
        readonly int queryLength;
        readonly string replaceWith;
        readonly string[] values;
        readonly TextDocument document;
        readonly ITextSource view;
        internal ReplacePreviewSource(SearchMap map,List<int> matches,int queryLength,string replaceWith,string[] values,TextDocument document){
            this.map=map;this.matches=matches;this.queryLength=queryLength;this.replaceWith=replaceWith;this.values=values;this.document=document;
            view=map.Snapshot??new StringTextSource(map.Text);
        }
        public int Count {get{return matches.Count;}}
        public bool IsBlocked(int index){int at,length;bool blocked;SourceRange(index,out at,out length,out blocked);return blocked;}
        public ReplacePreviewRow Row(int index){
            int at,length;bool blocked;SourceRange(index,out at,out length,out blocked);
            int start=matches[index]-map.LiteralBase,end=start+LenAt(map,index,queryLength);
            int first=start,last=end;
            while(first>0&&start-first<ContextCharacters&&!LineBreakAt(first-1))first--;
            while(last<view.TextLength&&last-end<ContextCharacters&&!LineBreakAt(last))last++;
            bool cutLeft=first>0&&!LineBreakAt(first-1),cutRight=last<view.TextLength&&!LineBreakAt(last);
            if(cutLeft&&SplitsSourcePair(view,first))first++;
            if(cutRight&&SplitsSourcePair(view,last))last--;
            return new ReplacePreviewRow {
                Line=document.GetLineByOffset(Math.Min(at,document.TextLength)).LineNumber,
                Lead=(cutLeft?"…":"")+view.GetText(first,Math.Max(0,start-first)),
                Before=Shorten(view.GetText(start,Math.Min(end-start,ValueCharacters+1))),
                After=Shorten(values==null?replaceWith:values[index]),
                Tail=view.GetText(end,Math.Max(0,last-end))+(cutRight?"…":"")
            };
        }
        void SourceRange(int index,out int at,out int length,out bool blocked){
            MapMatchSourceRange(map,matches[index],LenAt(map,index,queryLength),document.TextLength,out at,out length,out blocked,index);
        }
        bool LineBreakAt(int offset){char c=view.GetCharAt(offset);return c=='\n'||c=='\r';}
        static string Shorten(string text){
            if(text.Length<=ValueCharacters)return text;
            int end=ValueCharacters;if(Char.IsHighSurrogate(text[end-1]))end--;
            return text.Substring(0,end)+"…";
        }
    }
}
}
