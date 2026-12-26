![MDNote](screenshots/banner.png)

[English](README.md) · **한국어** · [日本語](README.ja.md) · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md)

메모장처럼 가볍고 빠른 Windows용 Markdown·TXT 편집기입니다.

## MDNote의 장점

- **기호를 몰라도 괜찮은 Markdown**: 워드처럼 작성하면 표준 Markdown으로 저장됩니다(WYSIWYG).
- **가볍고 빠름**: 수백만 자의 대용량 문서도 버벅임 없이 열립니다.
- **MD와 TXT를 한 프로그램에서**: MD↔TXT 상호 변환을 지원하고, 다양한 인코딩 방식으로 저장합니다.
- **무료 오픈 소스**(GPL v3)

![MDNote](screenshots/ko.png)

![입력하는 모습](screenshots/demo.webp)

## 내려받기

[최신 버전 내려받기(Releases)](https://github.com/Lahai-Roi/MDNote/releases/latest)

- 설치 버전: `MDNote-Setup-<버전>.exe`
- 포터블 버전: `MDNote-<버전>-portable.zip`
- 포터블 USB 버전: `MDNote-<버전>-portable-usb.zip` (설정을 실행폴더에 저장합니다)
- **winget**: 설치는 `winget install LahaiRoi.MDNote`, 업데이트는 `winget upgrade LahaiRoi.MDNote`
- Windows 10/11 64비트. 서명이 없어 경고가 뜨면 **추가 정보 → 실행**

## 주요 기능

- **보이는 대로 편집(WYSIWYG)**: `#`·`**` 같은 기호를 숨깁니다. 기호는 **라이브 모드**나 **원문**에서 봅니다.
- **도구 줄과 표 편집**: 워드 프로세서 처럼 서식·목록·코드·링크·그림·표를 버튼으로 넣고, 표는 칸 안에서 고칩니다.
- **다양한 서식 지원**: GitHub 스타일 서식, 수식, 순서도(Mermaid), 각주, `[TOC]`, 이모지, HTML 내보내기 등을 지원합니다.
- **목차·파일트리·검색**: 제목별 섹션 접기·펼치기, 목차 드래그로 챕터 이동, 파일트리 탐색과 검색을 지원합니다.
- **문서 비교(Diff)**: 열린 탭이나 외부 파일 두 개를 별도 창에서 바로 비교할 수 있습니다.
- **다양한 화면 모드**(**다크·집중·타자기·몰입형 읽기 모드**) 지원

![다크 모드](screenshots/ko-dark.png)

## 화면으로 보는 기능

| | |
|---|---|
| ![라이브 모드](screenshots/features/ko-live.png)<br>**라이브 모드**: 편집 중인 줄만 MD 서식이 보이게 표시할 수 있습니다. | ![표 편집](screenshots/features/ko-table.png)<br>**표 편집**: 상단 도구 버튼을 통해 손쉬운 표편집이 가능합니다. |
| ![TXT 모드](screenshots/features/ko-txt.png)<br>**TXT 모드**: TXT 파일을 읽기·수정하는 모드입니다. `CRLF`·`LF` 전환도 지원합니다. | ![알림 상자와 접기](screenshots/features/ko-github.png)<br>**알림 상자**: GitHub·Obsidian 스타일의 알림 상자, `<details>` 서식 등을 지원합니다. |
| ![순서도](screenshots/features/ko-mermaid.png)<br>**순서도(Mermaid)**: Mermaid 서식을 지원합니다. | ![수식](screenshots/features/ko-math.png)<br>**수식**: 각종 수식(`$…$`와 `$$…$$`)을 그려 줍니다. |
| ![몰입형 읽기 모드](screenshots/features/ko-immersive.png)<br>**몰입형 읽기 모드**: 화면에 방해되는 메뉴를 모두 가리고 읽는 행위에만 집중할 수 있습니다. | ![목차](screenshots/features/ko-outline.png)<br>**목차 및 파일**: 현재 제목(H1~6) 위치를 표시하고, 클릭 이동·드래그 챕터 이동과 파일트리 탐색·검색을 지원합니다. |
| ![집중 모드](screenshots/features/ko-focus.png)<br>**집중 모드**: 입력중인 문단 혹은 줄만 강조해 현재 편집중인 부분에만 집중할 수 있습니다. | ![단축키 지정](screenshots/features/ko-shortcuts.png)<br>**단축키 지정**: 여러 기능들에 단축키를 자유롭게 설정하실 수 있습니다. |

## 사용법

**도움말** 메뉴의 **MD파일 작성방법**과 **MDNote 사용법**을 참고해주세요.

## 한계

- Windows 10/11 64비트 전용입니다.
- 순서도는 Windows 내장 엔진으로 그립니다. 2만 자가 넘거나 엔진이 모르는 문법은 원문으로 보입니다.
- PDF는 인쇄에서 'Microsoft Print to PDF'를 고르세요.

## 자주 묻는 질문

**저장한 파일이 다른 프로그램에서도 열리나요?**<br>
네. 표준 Markdown·TXT로 저장합니다. 글자색처럼 Markdown에 없는 서식은 HTML 태그로 저장됩니다.

**Markdown 기호를 보면서 쓰고 싶어요**<br>
**보기 → Markdown 라이브 미리보기**를 켜거나 오른쪽 위 **원문** 버튼을 누르세요.

**프로그램을 삭제하고 싶어요**<br>
설치 버전은 Windows 설정의 앱 목록에서 제거합니다. 포터블 버전은 폴더를 지우면 됩니다.

## 개인정보

- 데이터를 수집하지 않습니다. **업데이트 확인**을 누르거나 **업데이트 자동 확인**을 켰을 때(기본 꺼짐), 그리고 문서의 원격 이미지를 표시할 때 외에는 인터넷에 연결하지 않습니다.
- 복구용 사본과 설정은 내 PC(포터블 USB 버전은 실행 폴더)에만 둡니다.

## 버그 신고

[Issues](https://github.com/Lahai-Roi/MDNote/issues)에 버그가 발생했을 때의 상황과 Windows 버전, 입력 언어를 적어 주시면 최대한 빠르게 조치하겠습니다.

## 소스에서 빌드하기

```powershell
.\src\build.ps1
```

.NET Framework 4.8 컴파일러로 `src\MDNote.exe`를 만듭니다. 설치 파일은 [NSIS 3](https://nsis.sourceforge.io/)로 만듭니다([src/installer/README.md](src/installer/README.md)).

## 라이선스

[GNU General Public License v3.0](LICENSE). 수정한 [AvalonEdit](https://github.com/icsharpcode/AvalonEdit)(MIT)을 포함합니다([THIRD_PARTY_NOTICES.txt](src/THIRD_PARTY_NOTICES.txt)).

Copyright (c) 2026 Lahai-Roi
