using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
namespace MDNote {
public static partial class Markdown {
    enum CodeCommentStyle { Slash=0, Hash=1, Shell=2, PowerShell=3, Css=4, Sql=5, Markup=6, None=7, Rust=8 }
    static readonly Dictionary<string,CodeCommentStyle> codeLanguages=new Dictionary<string,CodeCommentStyle>(StringComparer.OrdinalIgnoreCase){
        {"javascript",CodeCommentStyle.Slash},{"js",CodeCommentStyle.Slash},{"typescript",CodeCommentStyle.Slash},{"ts",CodeCommentStyle.Slash},
        {"csharp",CodeCommentStyle.Slash},{"cs",CodeCommentStyle.Slash},{"c",CodeCommentStyle.Slash},{"cpp",CodeCommentStyle.Slash},
        {"java",CodeCommentStyle.Slash},{"go",CodeCommentStyle.Slash},{"rust",CodeCommentStyle.Rust},{"rs",CodeCommentStyle.Rust},
        {"python",CodeCommentStyle.Hash},{"py",CodeCommentStyle.Hash},
        {"bash",CodeCommentStyle.Shell},{"sh",CodeCommentStyle.Shell},
        {"powershell",CodeCommentStyle.PowerShell},{"ps1",CodeCommentStyle.PowerShell},
        {"css",CodeCommentStyle.Css},{"sql",CodeCommentStyle.Sql},
        {"html",CodeCommentStyle.Markup},{"xml",CodeCommentStyle.Markup},
        {"json",CodeCommentStyle.None}
    };
    static readonly HashSet<string> codeKeywords=new HashSet<string>("if else elif for foreach while do switch case break continue return function def class public private protected static void new const let var using import from as try catch except finally throw raise async await yield true false null None True False int string bool double float char namespace interface enum struct package func fn impl use pub mut match select insert update delete where and or not in is with pass lambda print export default this self extends implements typeof instanceof".Split(' '));
    static readonly HashSet<string> sqlKeywords=new HashSet<string>("select from where and or is null as in not insert update delete join inner left right outer full cross on group by order having limit offset create table values set into alter drop index view distinct union all like between exists case when then else end primary key foreign references default constraint unique true false asc desc top with begin commit rollback database schema add column if".Split(' '),StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> jsonKeywords=new HashSet<string>(new string[]{"true","false","null"});
    static readonly HashSet<string> noKeywords=new HashSet<string>();
    static HashSet<string> CodeKeywordsFor(CodeCommentStyle style){
        if(style==CodeCommentStyle.Sql)return sqlKeywords;
        if(style==CodeCommentStyle.None)return jsonKeywords;
        if(style==CodeCommentStyle.Css||style==CodeCommentStyle.Markup)return noKeywords;
        return codeKeywords;
    }
    static class CodeTokenRegex {
        const string NumWord=@"|(?<num>\b\d+(?:\.\d+)?\b)|(?<word>\b[A-Za-z_][A-Za-z_0-9]*\b)";
        const string QuotesAll=@"""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`";
        const string QuotesPowerShell=@"""(?:`[^\r\n]|[^""`\r\n])*""|'(?:''|[^'\r\n])*'";
        const string QuotesCss=@"""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'";
        const string QuotesMarkup=@"""[^""]*""|'(?<=<[^<>]*=\s*')[^'<>]*'";
        const string QuotesJson=@"""(?:\\.|[^""\\])*""";
        const string QuotesRust=@"""(?:\\.|[^""\\])*""|'(?:\\(?:u\{[0-9A-Fa-f_]{1,6}\}|x[0-9A-Fa-f]{2}|.)|[^'\\])'";
        static readonly Regex[] ByStyle;
        static CodeTokenRegex(){
            ByStyle=new Regex[]{
                Build(@"//[^\r\n]*|/\*[\s\S]*?\*/",QuotesAll),
                Build(@"\#[^\r\n]*",QuotesAll),
                Build(@"(?<=^|[\s;|&(])\#[^\r\n]*",QuotesAll),
                Build(@"(?<=^|[\s;|&(])\#[^\r\n]*|<\#[\s\S]*?\#>",QuotesPowerShell),
                Build(@"/\*[\s\S]*?\*/",QuotesCss),
                Build(@"--[^\r\n]*|/\*[\s\S]*?\*/",QuotesAll),
                Build(@"<!--[\s\S]*?-->",QuotesMarkup),
                Build(null,QuotesJson),
                Build(@"//[^\r\n]*",QuotesRust)
            };
#if PROBES
            CodeTokensBuilt=true;
#endif
        }
        static Regex Build(string comment,string quotes){
            string tail=@"(?<str>"+quotes+@")"+NumWord;
            string pattern=comment==null?tail:@"(?<comment>"+comment+@")|"+tail;
            return new Regex(pattern,RegexOptions.Compiled,TimeSpan.FromMilliseconds(25));
        }
        internal static Regex ForStyle(CodeCommentStyle style){return ByStyle[(int)style];}
    }
#if PROBES
    internal static bool CodeTokensBuilt;
#endif
    const int MaxColoredTokens = 256;
    internal static bool CanColorizeCode(int length){
        return length>0&&length<=MarkdownLivePreview.ParseLimit&&length<=LongLineWindow.Threshold;
    }
    internal static string FirstLanguageWord(string info){
        if(info==null)return string.Empty;
        int start=0;
        while(start<info.Length&&char.IsWhiteSpace(info[start]))start++;
        int end=start;
        while(end<info.Length&&!char.IsWhiteSpace(info[end]))end++;
        return info.Substring(start,end-start);
    }
    internal static bool IsCodeTokenLanguage(string language){return codeLanguages.ContainsKey(FirstLanguageWord(language));}
    static LiveCodeHighlight.TokenKind CodeTokenKind(Match match,CodeCommentStyle style){
        if(match.Groups["comment"].Success)return LiveCodeHighlight.TokenKind.Comment;
        if(match.Groups["str"].Success)return LiveCodeHighlight.TokenKind.String;
        if(match.Groups["num"].Success)return LiveCodeHighlight.TokenKind.Number;
        if(CodeKeywordsFor(style).Contains(match.Value))return LiveCodeHighlight.TokenKind.Keyword;
        return LiveCodeHighlight.TokenKind.None;
    }
    static void BlockCommentDelimiters(CodeCommentStyle style,out string open,out string close){
        if(style==CodeCommentStyle.Slash||style==CodeCommentStyle.Rust||style==CodeCommentStyle.Css||style==CodeCommentStyle.Sql){open="/*";close="*/";return;}
        if(style==CodeCommentStyle.PowerShell){open="<#";close="#>";return;}
        if(style==CodeCommentStyle.Markup){open="<!--";close="-->";return;}
        open=null;close=null;
    }
    internal static bool HasBlockComment(string language){
        CodeCommentStyle style;string open,close;
        if(!codeLanguages.TryGetValue(FirstLanguageWord(language),out style))return false;
        BlockCommentDelimiters(style,out open,out close);
        return open!=null;
    }
    static bool IsNestedBlockComment(CodeCommentStyle style){return style==CodeCommentStyle.Rust;}
    static int ScanNestedBlockComment(string text,int start,string open,string close,ref int depth){
        int i=start,end=text.Length,openLen=open.Length,closeLen=close.Length;
        while(i<end&&depth>0){
            if(i+openLen<=end&&string.CompareOrdinal(text,i,open,0,openLen)==0){depth++;i+=openLen;}
            else if(i+closeLen<=end&&string.CompareOrdinal(text,i,close,0,closeLen)==0){depth--;i+=closeLen;}
            else i++;
        }
        return i;
    }
    internal static int BlockCommentExit(string text,string language,int entering){
        int state=entering;
        CodeCommentStyle style;string open,close;
        if(text.Length==0||!codeLanguages.TryGetValue(FirstLanguageWord(language),out style))return entering;
        BlockCommentDelimiters(style,out open,out close);
        if(close==null)return entering;
        if(CanColorizeCode(text.Length)){
            if(entering==0&&text.IndexOf(open,StringComparison.Ordinal)<0)return 0;
            if(entering>0&&!IsNestedBlockComment(style)&&text.IndexOf(close,StringComparison.Ordinal)<0)return entering;
            bool complete;ScanCodeTokens(text,language,null,true,ref state,out complete);return state;
        }
        if(entering<=0)return entering;
        if(IsNestedBlockComment(style)&&open!=null){ScanNestedBlockComment(text,0,open,close,ref state);return state;}
        return text.IndexOf(close,StringComparison.Ordinal)>=0?0:entering;
    }
    internal static List<LiveCodeHighlight.Token> ScanCodeTokens(string text,string language,Action checkpoint,out bool complete){
        int ignored=0;
        return ScanCodeTokens(text,language,checkpoint,false,ref ignored,out complete);
    }
    internal static List<LiveCodeHighlight.Token> ScanCodeTokens(string text,string language,Action checkpoint,bool trackBlockComment,ref int blockCommentDepth,out bool complete){
        var tokens=new List<LiveCodeHighlight.Token>();
        complete=true;
        CodeCommentStyle style;
        if(text==null||!CanColorizeCode(text.Length)||!codeLanguages.TryGetValue(FirstLanguageWord(language),out style))return tokens;
        string blockOpen=null,blockClose=null;
        bool nested=IsNestedBlockComment(style);
        if(trackBlockComment||nested)BlockCommentDelimiters(style,out blockOpen,out blockClose);
        int at=0;
        if(trackBlockComment&&blockCommentDepth>0&&blockClose!=null){
            if(nested&&blockOpen!=null){
                int end=ScanNestedBlockComment(text,0,blockOpen,blockClose,ref blockCommentDepth);
                tokens.Add(new LiveCodeHighlight.Token {Start=0,Length=end,Kind=LiveCodeHighlight.TokenKind.Comment});
                if(blockCommentDepth>0)return tokens;
                at=end;
            }else{
                int closeAt=text.IndexOf(blockClose,0,StringComparison.Ordinal);
                if(closeAt<0){
                    tokens.Add(new LiveCodeHighlight.Token {Start=0,Length=text.Length,Kind=LiveCodeHighlight.TokenKind.Comment});
                    return tokens;
                }
                int closeEnd=closeAt+blockClose.Length;
                tokens.Add(new LiveCodeHighlight.Token {Start=0,Length=closeEnd,Kind=LiveCodeHighlight.TokenKind.Comment});
                blockCommentDepth=0;
                at=closeEnd;
            }
        }
        Regex regex=CodeTokenRegex.ForStyle(style);
        for(int steps=0;at<text.Length;steps++){
            if(checkpoint!=null&&(steps&31)==0)CheckPrintParse(checkpoint);
            Match match;
            try{match=regex.Match(text,at);}
            catch(RegexMatchTimeoutException){complete=false;break;}
            int gapEnd=match.Success&&match.Length>0?match.Index:text.Length;
            if((trackBlockComment||nested)&&blockOpen!=null&&gapEnd>at){
                int openAt=text.IndexOf(blockOpen,at,gapEnd-at,StringComparison.Ordinal);
                if(openAt>=0){
                    if(nested&&blockClose!=null){
                        int depth=1;
                        int end=ScanNestedBlockComment(text,openAt+blockOpen.Length,blockOpen,blockClose,ref depth);
                        if(tokens.Count<MaxColoredTokens)tokens.Add(new LiveCodeHighlight.Token {Start=openAt,Length=end-openAt,Kind=LiveCodeHighlight.TokenKind.Comment});
                        else complete=false;
                        if(depth>0){if(trackBlockComment)blockCommentDepth=depth;break;}
                        at=end;
                        continue;
                    }
                    if(trackBlockComment){
                        blockCommentDepth=1;
                        if(tokens.Count<MaxColoredTokens)tokens.Add(new LiveCodeHighlight.Token {Start=openAt,Length=text.Length-openAt,Kind=LiveCodeHighlight.TokenKind.Comment});
                        else complete=false;
                        break;
                    }
                }
            }
            if(!match.Success||match.Length<=0)break;
            var kind=CodeTokenKind(match,style);
            if(kind!=LiveCodeHighlight.TokenKind.None){
                if(tokens.Count<MaxColoredTokens)tokens.Add(new LiveCodeHighlight.Token {Start=match.Index,Length=match.Length,Kind=kind});
                else{
                    complete=false;
                    if(!trackBlockComment||blockOpen==null)break;
                }
            }
            at=match.Index+match.Length;
        }
        return tokens;
    }
    static void DecorateCode(Paragraph paragraph,string language,bool dark){
        var menu=new ContextMenu();var copy=new MenuItem {Header="코드 복사"};copy.Click+=delegate{ClipboardRetry.TrySetText(new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text.TrimEnd('\r','\n'));};menu.Items.Add(copy);menu.Opened+=delegate{var owner=Window.GetWindow(paragraph) as MainWindow;if(owner!=null)copy.Header=owner.TranslateLabel("코드 복사");};paragraph.ContextMenu=menu;
        var original=paragraph.Inlines.FirstInline as Run;
        if(original==null||original.NextInline!=null)return;
        string code=original.Text;
        CodeCommentStyle style;
        if(!codeLanguages.TryGetValue(FirstLanguageWord(language),out style))return;
        string blockOpen,blockClose;
        BlockCommentDelimiters(style,out blockOpen,out blockClose);
        int at=0,blockCommentDepth=0;bool decorated=false;
        for(int start=0;start<code.Length;){
            if(printParseCheckpoint!=null)CheckPrintParse(printParseCheckpoint);
            int stop=start;
            while(stop<code.Length&&code[stop]!='\r'&&code[stop]!='\n')stop++;
            if(CanColorizeCode(stop-start)){
                bool complete;
                var tokens=ScanCodeTokens(code.Substring(start,stop-start),language,printParseCheckpoint,true,ref blockCommentDepth,out complete);
                if(complete&&tokens.Count>0){
                    if(!decorated){paragraph.Inlines.Clear();decorated=true;}
                    foreach(var token in tokens){
                        int tokenStart=start+token.Start;
                        if(tokenStart>at)paragraph.Inlines.Add(new Run(code.Substring(at,tokenStart-at)));
                        paragraph.Inlines.Add(new Run(code.Substring(tokenStart,token.Length)){Foreground=LiveCodeHighlight.TokenBrush(token.Kind,dark)});
                        at=tokenStart+token.Length;
                    }
                }
            }else if(blockCommentDepth>0&&blockClose!=null&&stop>start){
                if(IsNestedBlockComment(style)&&blockOpen!=null)ScanNestedBlockComment(code.Substring(start,stop-start),0,blockOpen,blockClose,ref blockCommentDepth);
                else if(code.IndexOf(blockClose,start,stop-start,StringComparison.Ordinal)>=0)blockCommentDepth=0;
            }
            start=stop+1;
            if(stop<code.Length&&code[stop]=='\r'&&start<code.Length&&code[start]=='\n')start++;
        }
        if(decorated&&at<code.Length)paragraph.Inlines.Add(new Run(code.Substring(at)));
    }
}
}
