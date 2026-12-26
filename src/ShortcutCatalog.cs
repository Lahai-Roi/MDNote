using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace MDNote {
    internal enum ShortcutGroup { File, Edit, View, Format, Table, Tabs }
    internal enum ShortcutScope { Window, Editor, Editing, Markdown, Table, Native }

    internal sealed class ShortcutCommand {
        internal readonly int Index;
        internal readonly string Id, LabelKey, LegacyId;
        internal readonly ShortcutGroup Group;
        internal readonly ShortcutScope Scope;
        internal readonly bool Fixed;
        internal readonly ShortcutBinding Defaults;

        internal ShortcutCommand(int index,string id,string label,string legacy,ShortcutGroup group,
            ShortcutScope scope,bool fixedKeys,ShortcutBinding defaults){
            Index=index;Id=id;LabelKey=label;LegacyId=legacy;Group=group;Scope=scope;Fixed=fixedKeys;Defaults=defaults;
        }
    }

    internal static class ShortcutCatalog {
        internal static readonly ReadOnlyCollection<ShortcutCommand> Commands=Build().AsReadOnly();
        static readonly Dictionary<string,ShortcutCommand> byId=ById(false), byLegacyId=ById(true);

        internal static ShortcutCommand Find(string id){ShortcutCommand command;return id!=null&&byId.TryGetValue(id,out command)?command:null;}
        internal static ShortcutCommand FindLegacy(string id){ShortcutCommand command;return id!=null&&byLegacyId.TryGetValue(id,out command)?command:null;}
        internal static string GroupLabel(ShortcutGroup group){
            switch(group){
                case ShortcutGroup.File:return "파일";
                case ShortcutGroup.Edit:return "편집";
                case ShortcutGroup.View:return "보기";
                case ShortcutGroup.Format:return "문단과 서식";
                case ShortcutGroup.Table:return "표";
                default:return "탭";
            }
        }
        static Dictionary<string,ShortcutCommand> ById(bool legacy){
            var result=new Dictionary<string,ShortcutCommand>(StringComparer.Ordinal);
            foreach(var command in Commands){string id=legacy?command.LegacyId:command.Id;if(id!=null)result.Add(id,command);}
            return result;
        }
        static void Add(List<ShortcutCommand> list,ShortcutGroup group,string id,string label,
            string primary="",string secondary="",string legacy=null,ShortcutScope scope=ShortcutScope.Window,bool fixedKeys=false){
            ShortcutGesture first,second;
            if(!ShortcutGesture.TryParse(primary,out first)||!ShortcutGesture.TryParse(secondary,out second))throw new InvalidOperationException(id);
            list.Add(new ShortcutCommand(list.Count,id,label,legacy,group,scope,fixedKeys,new ShortcutBinding(first,second)));
        }
        static List<ShortcutCommand> Build(){
            var list=new List<ShortcutCommand>();
            const ShortcutScope editor=ShortcutScope.Editor, editing=ShortcutScope.Editing, markdown=ShortcutScope.Markdown, table=ShortcutScope.Table;

            var group=ShortcutGroup.File;
            Add(list,group,"file.new","새로 만들기","Ctrl+N","Ctrl+T");
            Add(list,group,"file.open","열기…","Ctrl+O");
            Add(list,group,"file.openEncoding","인코딩을 지정하여 열기…");
            Add(list,group,"file.save","저장","Ctrl+S");
            Add(list,group,"file.saveAs","다른 이름으로 저장…","Ctrl+Shift+S");
            Add(list,group,"file.compare","문서 비교…");
            Add(list,group,"file.print","인쇄…","Ctrl+P");
            Add(list,group,"file.exit","끝내기","Alt+F4",scope:ShortcutScope.Native,fixedKeys:true);

            group=ShortcutGroup.Edit;
            Add(list,group,"edit.toggleEdit","수정 시작/종료","Ctrl+E","F1","edit");
            Add(list,group,"edit.undo","실행 취소","Ctrl+Z",scope:editor,fixedKeys:true);
            Add(list,group,"edit.redo","다시 실행","Ctrl+Y","Ctrl+Shift+Z",scope:editor,fixedKeys:true);
            Add(list,group,"edit.selectAll","모두 선택","Ctrl+A",scope:editor,fixedKeys:true);
            Add(list,group,"edit.copy","복사","Ctrl+C",scope:editor,fixedKeys:true);
            Add(list,group,"edit.copyPlain","서식 없이 복사","Ctrl+Shift+C",scope:editor);
            Add(list,group,"edit.cut","잘라내기","Ctrl+X",scope:editing,fixedKeys:true);
            Add(list,group,"edit.paste","붙여넣기","Ctrl+V",scope:editing,fixedKeys:true);
            Add(list,group,"edit.pastePlain","서식 없이 붙여넣기","Ctrl+Shift+V",scope:editing);
            Add(list,group,"edit.find","찾기…","Ctrl+F");
            Add(list,group,"edit.replace","바꾸기…","Ctrl+H");
            Add(list,group,"edit.goToLine","줄 번호로 이동…","Ctrl+G");
            Add(list,group,"edit.toggleLineMark","이 줄 표시 켜기/끄기","Ctrl+F2",scope:editing);
            Add(list,group,"edit.nextLineMark","다음 표시로 이동","Alt+F2",scope:editing);
            Add(list,group,"edit.previousLineMark","이전 표시로 이동","Shift+F2",scope:editing);
            Add(list,group,"edit.clearLineMarks","모든 표시 지우기",scope:editing);
            Add(list,group,"edit.navigateBack","이전 위치로 이동","Alt+Left",scope:editor);
            Add(list,group,"edit.navigateForward","다음 위치로 이동","Alt+Right",scope:editor);
            Add(list,group,"edit.moveLineUp","줄 위로 이동","Alt+Up",scope:editing);
            Add(list,group,"edit.moveLineDown","줄 아래로 이동","Alt+Down",scope:editing);
            Add(list,group,"edit.duplicateLineUp","줄 위로 복제","Shift+Alt+Up",scope:editing);
            Add(list,group,"edit.duplicateLineDown","줄 아래로 복제","Shift+Alt+Down",scope:editing);
            Add(list,group,"edit.sortLinesAscending","줄 오름차순 정렬",scope:editing);
            Add(list,group,"edit.sortLinesDescending","줄 내림차순 정렬",scope:editing);
            Add(list,group,"edit.removeDuplicateLines","중복된 줄 지우기",scope:editing);
            Add(list,group,"edit.dateTime","날짜·시간 넣기",legacy:"dateTime",scope:editing);
            Add(list,group,"edit.toggleTxtMode","TXT 모드");

            group=ShortcutGroup.View;
            Add(list,group,"view.wordWrap","자동 줄바꿈",legacy:"wrap");
            Add(list,group,"view.headingMarks","제목 단계 표시");
            Add(list,group,"view.outline","목차","F10",legacy:"outline");
            Add(list,group,"view.toggleHeadingFold","현재 제목 접기/펼치기",scope:editor);
            Add(list,group,"view.foldAllHeadings","모든 제목 접기",scope:editor);
            Add(list,group,"view.unfoldAllHeadings","모든 제목 펼치기",scope:editor);
            Add(list,group,"view.sidebarSearch","사이드바 검색");
            Add(list,group,"view.zoomIn","글자 확대","Ctrl+Plus",legacy:"zoomIn");
            Add(list,group,"view.zoomOut","글자 축소","Ctrl+Minus",legacy:"zoomOut");
            Add(list,group,"view.zoomReset","기본 글자 크기","Ctrl+0",legacy:"zoomReset");
            Add(list,group,"view.chooseFont","글꼴 및 크기…");
            Add(list,group,"view.chooseDefaultColor","기본 글자색…");
            Add(list,group,"view.resetDefaultColor","기본 글자색 초기화");
            Add(list,group,"view.liveMode","Markdown 라이브 미리보기");
            Add(list,group,"view.darkMode","다크 모드",legacy:"dark");
            Add(list,group,"view.focusMode","집중 모드");
            Add(list,group,"view.typewriterMode","타자기 모드");
            Add(list,group,"view.readingImmersion","몰입형 읽기 모드");
            Add(list,group,"view.alwaysOnTop","항상 위");

            group=ShortcutGroup.Format;
            Add(list,group,"format.heading","마지막 선택 제목","F3",legacy:"heading",scope:markdown);
            for(int i=1;i<=6;i++)Add(list,group,"format.h"+i,"제목 "+i,legacy:"h"+i,scope:markdown);
            Add(list,group,"format.paragraph","일반 문단",legacy:"paragraph",scope:markdown);
            Add(list,group,"format.fontSize","글자 크기 선택",legacy:"size",scope:markdown);
            Add(list,group,"format.bold","굵게","Ctrl+B",scope:markdown);
            Add(list,group,"format.italic","기울임","Ctrl+I",scope:markdown);
            Add(list,group,"format.strike","취소선",legacy:"strike",scope:markdown);
            Add(list,group,"format.underline","밑줄","Ctrl+U",scope:markdown);
            Add(list,group,"format.highlight","형광펜","Ctrl+Shift+H",legacy:"mark",scope:markdown);
            Add(list,group,"format.inlineCode","인라인 코드","F7",legacy:"inline",scope:markdown);
            Add(list,group,"format.superscript","위 첨자",legacy:"superscript",scope:markdown);
            Add(list,group,"format.subscript","아래 첨자",legacy:"subscript",scope:markdown);
            Add(list,group,"format.textColor","글자색 선택",legacy:"color",scope:markdown);
            Add(list,group,"format.clearTextColor","글자색 초기화",legacy:"clearColor",scope:markdown);
            Add(list,group,"format.list","마지막 선택 목록","F4",legacy:"list",scope:markdown);
            Add(list,group,"format.bulletList","글머리 기호 목록",legacy:"bullet",scope:markdown);
            Add(list,group,"format.numberList","번호 목록",legacy:"number",scope:markdown);
            Add(list,group,"format.taskList","체크리스트 삽입/해제","F5",legacy:"task",scope:markdown);
            Add(list,group,"format.toggleCheck","완료/미완료 전환",legacy:"check",scope:editing);
            Add(list,group,"format.quote","인용","F6",legacy:"quote",scope:markdown);
            Add(list,group,"format.codeBlock","코드 블록","F8",legacy:"block",scope:markdown);
            Add(list,group,"format.rule","구분선",legacy:"rule",scope:markdown);
            Add(list,group,"format.link","링크","Ctrl+K",legacy:"link",scope:markdown);
            Add(list,group,"format.image","이미지 삽입…","Ctrl+Shift+I",legacy:"image",scope:markdown);
            Add(list,group,"format.sourceView","원문 편집","F2",legacy:"source",scope:editing);

            group=ShortcutGroup.Table;
            Add(list,group,"table.insert","표 삽입","F9",legacy:"table",scope:markdown);
            Add(list,group,"table.alignLeft","왼쪽 정렬",scope:table);
            Add(list,group,"table.alignCenter","가운데 정렬",scope:table);
            Add(list,group,"table.alignRight","오른쪽 정렬",scope:table);
            Add(list,group,"table.rowAdd","행 추가",legacy:"rowAdd",scope:table);
            Add(list,group,"table.rowRemove","행 제거",legacy:"rowRemove",scope:table);
            Add(list,group,"table.columnAdd","열 추가",legacy:"columnAdd",scope:table);
            Add(list,group,"table.columnRemove","열 제거",legacy:"columnRemove",scope:table);
            Add(list,group,"table.moveColumnLeft","열 왼쪽으로 이동",scope:table);
            Add(list,group,"table.moveColumnRight","열 오른쪽으로 이동",scope:table);
            Add(list,group,"table.moveRowUp","행 위로 이동",scope:table);
            Add(list,group,"table.moveRowDown","행 아래로 이동",scope:table);
            Add(list,group,"table.delete","표 삭제",legacy:"tableDelete",scope:table);
            Add(list,group,"table.paragraphAfter","아래 문단 추가",legacy:"tableParagraph",scope:table);
            Add(list,group,"table.outdent","표 내어쓰기","Ctrl+[",scope:table);
            Add(list,group,"table.indent","표 들여쓰기","Ctrl+]",scope:table);

            group=ShortcutGroup.Tabs;
            Add(list,group,"tabs.previous","이전 탭","Ctrl+Shift+Tab","F11","previousTab");
            Add(list,group,"tabs.next","다음 탭","Ctrl+Tab","F12","nextTab");
            Add(list,group,"tabs.close","탭 닫기","Ctrl+W");
            Add(list,group,"tabs.reopenClosed","닫은 탭 다시 열기","Ctrl+Shift+T");
            Add(list,group,"tabs.closeOthers","다른 탭 모두 닫기");
            Add(list,group,"tabs.closeRight","오른쪽 탭 닫기");
            Add(list,group,"tabs.revealInExplorer","탐색기에서 보기");
            Add(list,group,"tabs.copyPath","경로 복사");
            Add(list,group,"tabs.moveToNewWindow","새 창으로 옮기기");
            return list;
        }
    }
}
