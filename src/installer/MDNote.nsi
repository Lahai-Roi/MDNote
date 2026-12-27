Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "nsDialogs.nsh"
!include "FileFunc.nsh"
!ifndef PAYLOAD
 !error "PAYLOAD is required; run build-setup.ps1"
!endif
!ifndef OUTPUT
 !error "OUTPUT is required"
!endif
!define VERSION "2.9.3"
!ifdef TEST_BUILD
 !define APP_NAME "MDNote (설치 검사)"
 !define APP_KEY "MDNoteInstallerSmokeTest"
 !define APP_ID "MDNoteInstallerSmokeTest.Document"
 !define REG_ROOT HKCU
 !define SHELL_CONTEXT current
 RequestExecutionLevel user
 InstallDir "$LOCALAPPDATA\Programs\MDNoteInstallerSmokeTest"
!else
 !define APP_NAME "MDNote"
 !define APP_KEY "MDNote"
 !define APP_ID "MDNote.Document"
 !define REG_ROOT HKLM
 !define SHELL_CONTEXT all
 RequestExecutionLevel admin
 InstallDir "$PROGRAMFILES64\MDNote"
!endif
!define REG_APP "Software\${APP_KEY}\Installer"
!define REG_UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_KEY}"
Name "${APP_NAME}"
OutFile "${OUTPUT}"
InstallDirRegKey ${REG_ROOT} "${REG_APP}" "InstallDir"
SetCompressor /SOLID lzma
SetOverwrite on
ShowInstDetails show
ShowUninstDetails show
ManifestDPIAware true
VIProductVersion "2.9.3.0"
VIAddVersionKey /LANG=1042 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1042 "FileDescription" "${APP_NAME} 설치 프로그램"
VIAddVersionKey /LANG=1042 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1042 "LegalCopyright" "MDNote"
!define MUI_ICON "${PAYLOAD}\MDNote.ico"
!define MUI_UNICON "${PAYLOAD}\MDNote.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "$(MDNoteText16)"
!define MUI_WELCOMEPAGE_TEXT "$(MDNoteText17)"
!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_HEADER_TEXT "$(MDNoteText0)"
!define MUI_PAGE_HEADER_SUBTEXT "$(MDNoteText1)"
!define MUI_LICENSEPAGE_TEXT_TOP "$(MDNoteText2)"
!define MUI_LICENSEPAGE_TEXT_BOTTOM "$(MDNoteText3)"
!define MUI_LICENSEPAGE_BUTTON "$(MDNoteText4)"
!insertmacro MUI_PAGE_LICENSE "$(InstallNotice)"
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE ValidateDirectory
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TEXT "$(MDNoteText18)"
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION CreateDesktopShortcut
!define MUI_FINISHPAGE_RUN_TEXT "$(MDNoteText5)"
; Start menu shortcuts are checked by default (user 2026-11-08).
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION CreateStartMenuShortcuts
!define MUI_FINISHPAGE_SHOWREADME_TEXT "$(MDNoteText6)"
; Third check box on the finish page (below the two MUI ones, MUI's own layout: 90u and 110u): the app's
; automatic update check, unchecked by default. The choice is stored as HKLM Software\MDNote AutoUpdateCheck.
!define MUI_PAGE_CUSTOMFUNCTION_SHOW FinishPageShow
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE FinishPageLeave
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.SettingsPage un.SettingsLeave
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Korean"
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "TradChinese"
!insertmacro MUI_RESERVEFILE_LANGDLL
!include "languages.nsh"

Var RemoveSettings
Var SettingsCheckbox
Var RemoveDrafts
Var DraftsCheckbox
Var AutoUpdateCheckbox
Var ContextMenuCheckbox

!macro RegisterAssoc EXT PROGID
 WriteRegStr ${REG_ROOT} "Software\Classes\${EXT}\OpenWithProgids" "${PROGID}" ""
 WriteRegStr ${REG_ROOT} "Software\${APP_KEY}\Capabilities\FileAssociations" "${EXT}" "${PROGID}"
!macroend
!macro UnregisterAssoc EXT PROGID
 DeleteRegValue ${REG_ROOT} "Software\Classes\${EXT}\OpenWithProgids" "${PROGID}"
 DeleteRegKey /ifempty ${REG_ROOT} "Software\Classes\${EXT}\OpenWithProgids"
!macroend
!macro WriteEditVerb SUBKEY
 WriteRegStr ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}\shell\EditWith${APP_KEY}" "" "$(MDNoteText26)"
 WriteRegStr ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}\shell\EditWith${APP_KEY}" "Icon" '$\"$INSTDIR\MDNote.exe$\",0'
 WriteRegStr ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}\shell\EditWith${APP_KEY}\command" "" '$\"$INSTDIR\MDNote.exe$\" $\"%1$\"'
!macroend
!macro DeleteEditVerb SUBKEY
 DeleteRegKey ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}\shell\EditWith${APP_KEY}"
 DeleteRegKey /ifempty ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}\shell"
 DeleteRegKey /ifempty ${REG_ROOT} "Software\Classes\SystemFileAssociations\${SUBKEY}"
!macroend
!macro ForEachAssocExt MACRO
 !insertmacro ${MACRO} ".md" "${APP_ID}"
 !insertmacro ${MACRO} ".markdown" "${APP_ID}"
 !insertmacro ${MACRO} ".txt" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".log" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".ini" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".cfg" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".conf" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".json" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".jsonc" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".yaml" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".yml" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".toml" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".xml" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".csv" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".tsv" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".env" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".properties" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".html" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".htm" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".css" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".scss" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".less" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".js" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".mjs" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".cjs" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".ts" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".tsx" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".jsx" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".vue" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".svg" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".py" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".cs" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".c" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".h" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".cpp" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".hpp" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".java" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".kt" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".go" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".rs" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".rb" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".php" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".sql" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".sh" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".ps1" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".bat" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".cmd" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".lua" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".r" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".swift" "${APP_ID}.Text"
 !insertmacro ${MACRO} ".dart" "${APP_ID}.Text"
!macroend
!macro ForEachContextVerb MACRO
 !insertmacro ${MACRO} "text"
 !insertmacro ${MACRO} ".md"
 !insertmacro ${MACRO} ".markdown"
 !insertmacro ${MACRO} ".txt"
 !insertmacro ${MACRO} ".log"
 !insertmacro ${MACRO} ".ini"
 !insertmacro ${MACRO} ".cfg"
 !insertmacro ${MACRO} ".conf"
 !insertmacro ${MACRO} ".json"
 !insertmacro ${MACRO} ".jsonc"
 !insertmacro ${MACRO} ".yaml"
 !insertmacro ${MACRO} ".yml"
 !insertmacro ${MACRO} ".toml"
 !insertmacro ${MACRO} ".xml"
 !insertmacro ${MACRO} ".csv"
 !insertmacro ${MACRO} ".tsv"
 !insertmacro ${MACRO} ".env"
 !insertmacro ${MACRO} ".properties"
 !insertmacro ${MACRO} ".html"
 !insertmacro ${MACRO} ".htm"
 !insertmacro ${MACRO} ".css"
 !insertmacro ${MACRO} ".scss"
 !insertmacro ${MACRO} ".less"
 !insertmacro ${MACRO} ".js"
 !insertmacro ${MACRO} ".mjs"
 !insertmacro ${MACRO} ".cjs"
 !insertmacro ${MACRO} ".ts"
 !insertmacro ${MACRO} ".tsx"
 !insertmacro ${MACRO} ".jsx"
 !insertmacro ${MACRO} ".vue"
 !insertmacro ${MACRO} ".svg"
 !insertmacro ${MACRO} ".py"
 !insertmacro ${MACRO} ".cs"
 !insertmacro ${MACRO} ".c"
 !insertmacro ${MACRO} ".h"
 !insertmacro ${MACRO} ".cpp"
 !insertmacro ${MACRO} ".hpp"
 !insertmacro ${MACRO} ".java"
 !insertmacro ${MACRO} ".kt"
 !insertmacro ${MACRO} ".go"
 !insertmacro ${MACRO} ".rs"
 !insertmacro ${MACRO} ".rb"
 !insertmacro ${MACRO} ".php"
 !insertmacro ${MACRO} ".sql"
 !insertmacro ${MACRO} ".sh"
 !insertmacro ${MACRO} ".ps1"
 !insertmacro ${MACRO} ".bat"
 !insertmacro ${MACRO} ".cmd"
 !insertmacro ${MACRO} ".lua"
 !insertmacro ${MACRO} ".r"
 !insertmacro ${MACRO} ".swift"
 !insertmacro ${MACRO} ".dart"
!macroend

Function InstallContextMenu
 !insertmacro ForEachContextVerb WriteEditVerb
FunctionEnd
Function RemoveContextMenu
 !insertmacro ForEachContextVerb DeleteEditVerb
FunctionEnd
Function un.RemoveContextMenu
 !insertmacro ForEachContextVerb DeleteEditVerb
FunctionEnd

Function FinishPageShow
 ${NSD_CreateCheckbox} 120u 130u 195u 10u "$(MDNoteText23)"
 Pop $AutoUpdateCheckbox
 SetCtlColors $AutoUpdateCheckbox "000000" "FFFFFF"
 ; Unchecked unless the user ticks it.
 ${NSD_CreateCheckbox} 120u 148u 195u 10u "$(MDNoteText25)"
 Pop $ContextMenuCheckbox
 SetCtlColors $ContextMenuCheckbox "000000" "FFFFFF"
 ClearErrors
 ReadRegDWORD $0 ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu"
 ${If} ${Errors}
 ${OrIf} $0 <> 0
  ${NSD_Check} $ContextMenuCheckbox
 ${EndIf}
FunctionEnd
Function FinishPageLeave
 ${NSD_GetState} $AutoUpdateCheckbox $0
 ${If} $0 == ${BST_CHECKED}
  WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "AutoUpdateCheck" 1
 ${Else}
  WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "AutoUpdateCheck" 0
 ${EndIf}
 ${NSD_GetState} $ContextMenuCheckbox $0
 ${If} $0 == ${BST_CHECKED}
  WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu" 1
  Call InstallContextMenu
 ${Else}
  WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu" 0
  Call RemoveContextMenu
 ${EndIf}
 System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
FunctionEnd

Function .onInit
 ; Preselect the Windows display language when it is one of the five; any other language starts on
 ; English (NSIS would fall back to the first inserted language, Korean). 11-01 user.
 System::Call 'kernel32::GetUserDefaultUILanguage() i .r0'
 IntOp $0 $0 & 0x3FF
 ; LogicLib != is a string compare ("18" vs "0x12" always differs); <> compares numbers.
 ${If} $0 <> 0x12
 ${AndIf} $0 <> 0x11
 ${AndIf} $0 <> 0x04
  StrCpy $LANGUAGE ${LANG_ENGLISH}
 ${EndIf}
 !insertmacro MUI_LANGDLL_DISPLAY
 SetShellVarContext ${SHELL_CONTEXT}
 SetRegView 64
 ReadRegStr $0 ${REG_ROOT} "${REG_APP}" "InstallDir"
 StrCmp $0 "" init_dir_done
 IfFileExists "$0\Uninstall.exe" 0 init_dir_done
 StrCpy $INSTDIR $0
 init_dir_done:
 ${IfNot} ${RunningX64}
  MessageBox MB_ICONSTOP "$(MDNoteText7)" /SD IDOK
  Abort
 ${EndIf}
 ${IfNot} ${AtLeastWin10}
  MessageBox MB_ICONSTOP "$(MDNoteText8)" /SD IDOK
  Abort
 ${EndIf}
 ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
 ${If} $0 < 528040
  MessageBox MB_ICONSTOP "$(MDNoteText9)" /SD IDOK
  Abort
 ${EndIf}
FunctionEnd

Function ValidateDirectory
 !ifdef TEST_BUILD
  FileOpen $9 "$EXEDIR\installer-debug.txt" a
  FileSeek $9 0 END
  FileWrite $9 "Validate: [$INSTDIR]$\r$\n"
  FileClose $9
 !endif
 ; Never install into a nonempty unrelated folder, or split an existing install.
 StrCmp $INSTDIR "" bad_dir
 GetFullPathName $2 "$INSTDIR"
 StrCmp $2 "" no_normalize
 StrCpy $INSTDIR $2
 no_normalize:
 !ifdef TEST_BUILD
  FileOpen $9 "$EXEDIR\installer-debug.txt" a
  FileSeek $9 0 END
  FileWrite $9 "FullPath: [$INSTDIR]$\r$\n"
  FileClose $9
 !endif
 ReadRegStr $0 ${REG_ROOT} "${REG_APP}" "InstallDir"
 ${If} $0 != ""
 ${AndIf} $0 != $INSTDIR
  MessageBox MB_ICONEXCLAMATION "$(MDNoteText19)" /SD IDOK
  Abort
 ${EndIf}
 ReadINIStr $0 "$INSTDIR\install-info.ini" "MDNote" "AppId"
 StrCmp $0 "${APP_KEY}" directory_ok
 IfFileExists "$INSTDIR\*.*" 0 directory_ok
 ClearErrors
 FindFirst $0 $1 "$INSTDIR\*.*"
 IfErrors directory_ok
 loop_dir:
  StrCmp $1 "" empty_dir
  StrCmp $1 "." next_dir
  StrCmp $1 ".." next_dir
  FindClose $0
  Goto bad_dir
 next_dir:
  FindNext $0 $1
  IfErrors empty_dir
  Goto loop_dir
 empty_dir:
 FindClose $0
 directory_ok:
 Return
 bad_dir:
 MessageBox MB_ICONEXCLAMATION "$(MDNoteText20)" /SD IDOK
 Abort
FunctionEnd

!macro CheckClosed UN
Function ${UN}CheckClosed
 IfFileExists "$INSTDIR\MDNote.exe" 0 done_closed
 System::Call 'kernel32::CreateFileW(w "$INSTDIR\MDNote.exe", i 0x40000000, i 1, p 0, i 3, i 0, p 0) p.r0'
 IntCmp $0 -1 locked_closed
 System::Call 'kernel32::CloseHandle(p r0)'
 Goto done_closed
 locked_closed:
 IfSilent silent_closed
 MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(MDNoteText10)" IDRETRY retry_closed
 Abort
 retry_closed:
 Call ${UN}CheckClosed
 Return
 silent_closed:
 SetErrorLevel 2
 Abort
 done_closed:
FunctionEnd
!macroend
!insertmacro CheckClosed ""
!insertmacro CheckClosed "un."

Section "MDNote" Main
 Call ValidateDirectory
 Call CheckClosed
 SetOutPath "$INSTDIR"
 ClearErrors
 File /r "${PAYLOAD}\app\*.*"
 ${If} ${Errors}
  MessageBox MB_ICONSTOP "$(MDNoteText11)" /SD IDOK
  SetErrorLevel 2
  Abort
 ${EndIf}
 !include "legacy-cleanup.nsh"
 WriteINIStr "$INSTDIR\install-info.ini" "MDNote" "AppId" "${APP_KEY}"
 ; The language picked on the first wizard page becomes the app's first-run language and font
 ; (Preferences.InstallerLanguage reads it when no per-user settings file exists yet).
 StrCpy $R9 "ko"
 ${If} $LANGUAGE == ${LANG_ENGLISH}
  StrCpy $R9 "en"
 ${ElseIf} $LANGUAGE == ${LANG_JAPANESE}
  StrCpy $R9 "ja"
 ${ElseIf} $LANGUAGE == ${LANG_SIMPCHINESE}
  StrCpy $R9 "zh-CN"
 ${ElseIf} $LANGUAGE == ${LANG_TRADCHINESE}
  StrCpy $R9 "zh-TW"
 ${EndIf}
 WriteINIStr "$INSTDIR\install-info.ini" "MDNote" "Language" "$R9"
 !ifndef TEST_BUILD
  ; 2.4.0 memory work: precompile MDNote.exe (and its DLLs) so start-up skips the JIT. Hidden
  ; process (nsExec, no console), result ignored: a failed NGEN only means the app JITs as before.
  IfFileExists "$WINDIR\Microsoft.NET\Framework64\v4.0.30319\ngen.exe" 0 +2
   nsExec::Exec '"$WINDIR\Microsoft.NET\Framework64\v4.0.30319\ngen.exe" install "$INSTDIR\MDNote.exe" /nologo /silent'
 !endif
 WriteUninstaller "$INSTDIR\Uninstall.exe"
 WriteRegStr ${REG_ROOT} "${REG_APP}" "InstallDir" "$INSTDIR"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "DisplayName" "${APP_NAME}"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "DisplayVersion" "${VERSION}"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "Publisher" "MDNote"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "InstallLocation" "$INSTDIR"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "DisplayIcon" "$INSTDIR\MDNote.exe,0"
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
 WriteRegStr ${REG_ROOT} "${REG_UNINSTALL}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
 WriteRegDWORD ${REG_ROOT} "${REG_UNINSTALL}" "NoModify" 1
 WriteRegDWORD ${REG_ROOT} "${REG_UNINSTALL}" "NoRepair" 1
 ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
 WriteRegDWORD ${REG_ROOT} "${REG_UNINSTALL}" "EstimatedSize" $0
 !ifndef TEST_BUILD
  ; Upgrade from the earlier Korean display name; keep the same AppId and path.
  Delete "$SMPROGRAMS\MD 메모장\MD 메모장.lnk"
  Delete "$SMPROGRAMS\MD 메모장\제거.lnk"
  RMDir "$SMPROGRAMS\MD 메모장"
  DeleteRegValue ${REG_ROOT} "Software\RegisteredApplications" "MD 메모장"
  ; Interactive installation creates only the shortcuts selected on the finish page.
  IfSilent 0 +2
  Call CreateStartMenuShortcuts
 !endif
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}" "" "$(MDNoteText28)"
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}\Application" "ApplicationName" "${APP_NAME}"
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}\DefaultIcon" "" '$\"$INSTDIR\MDNote.exe$\",0'
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}\shell\open\command" "" '$\"$INSTDIR\MDNote.exe$\" $\"%1$\"'
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}.Text" "" "$(MDNoteText27)"
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}.Text\Application" "ApplicationName" "${APP_NAME}"
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}.Text\DefaultIcon" "" '$\"$INSTDIR\MDNote.exe$\",0'
 WriteRegStr ${REG_ROOT} "Software\Classes\${APP_ID}.Text\shell\open\command" "" '$\"$INSTDIR\MDNote.exe$\" $\"%1$\"'
 DeleteRegValue ${REG_ROOT} "Software\Classes\.txt\OpenWithProgids" "${APP_ID}"
 !ifndef TEST_BUILD
  WriteRegStr ${REG_ROOT} "Software\Classes\Applications\MDNote.exe" "FriendlyAppName" "${APP_NAME}"
  WriteRegStr ${REG_ROOT} "Software\Classes\Applications\MDNote.exe\DefaultIcon" "" '$\"$INSTDIR\MDNote.exe$\",0'
  WriteRegStr ${REG_ROOT} "Software\Classes\Applications\MDNote.exe\shell\open\command" "" '$\"$INSTDIR\MDNote.exe$\" $\"%1$\"'
 !endif
 WriteRegStr ${REG_ROOT} "Software\${APP_KEY}\Capabilities" "ApplicationName" "${APP_NAME}"
 WriteRegStr ${REG_ROOT} "Software\${APP_KEY}\Capabilities" "ApplicationDescription" "$(MDNoteDescription)"
 !insertmacro ForEachAssocExt RegisterAssoc
 WriteRegStr ${REG_ROOT} "Software\RegisteredApplications" "${APP_NAME}" "Software\${APP_KEY}\Capabilities"
 System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
 StrCpy $0 "en"
 ${Switch} $LANGUAGE
  ${Case} 1042
   StrCpy $0 "ko"
   ${Break}
  ${Case} 1041
   StrCpy $0 "ja"
   ${Break}
  ${Case} 2052
   StrCpy $0 "zh-CN"
   ${Break}
  ${Case} 1028
   StrCpy $0 "zh-TW"
   ${Break}
 ${EndSwitch}
 WriteRegStr ${REG_ROOT} "Software\${APP_KEY}" "DefaultLanguage" $0
 ; The finish page's checkboxes write the real choices; a silent install has no such page: a first
 ; silent install starts with AutoUpdateCheck off and ContextMenu on, a silent upgrade keeps earlier choices.
 ${If} ${Silent}
  ClearErrors
  ReadRegDWORD $0 ${REG_ROOT} "Software\${APP_KEY}" "AutoUpdateCheck"
  ${If} ${Errors}
   WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "AutoUpdateCheck" 0
  ${EndIf}
  ClearErrors
  ReadRegDWORD $0 ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu"
  ${If} ${Errors}
   WriteRegDWORD ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu" 1
   Call InstallContextMenu
  ${ElseIf} $0 <> 0
   Call InstallContextMenu
  ${Else}
   Call RemoveContextMenu
  ${EndIf}
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
 ${EndIf}
SectionEnd

Function CreateDesktopShortcut
 !ifndef TEST_BUILD
  CreateShortCut "$DESKTOP\MDNote.lnk" "$INSTDIR\MDNote.exe"
  WriteRegDWORD ${REG_ROOT} "${REG_APP}" "DesktopShortcut" 1
 !endif
FunctionEnd
Function CreateStartMenuShortcuts
 !ifndef TEST_BUILD
  CreateDirectory "$SMPROGRAMS\MDNote"
  CreateShortCut "$SMPROGRAMS\MDNote\MDNote.lnk" "$INSTDIR\MDNote.exe"
  CreateShortCut "$SMPROGRAMS\MDNote\제거.lnk" "$INSTDIR\Uninstall.exe"
 !endif
FunctionEnd

Function un.onInit
 SetShellVarContext ${SHELL_CONTEXT}
 SetRegView 64
 StrCpy $RemoveSettings 0
 StrCpy $RemoveDrafts 0
 ReadINIStr $0 "$INSTDIR\install-info.ini" "MDNote" "AppId"
 ${If} $0 != "${APP_KEY}"
  MessageBox MB_ICONSTOP "$(MDNoteText12)" /SD IDOK
  Abort
 ${EndIf}
FunctionEnd

Function un.SettingsPage
 nsDialogs::Create 1018
 Pop $0
 ${If} $0 == error
  Abort
 ${EndIf}
 !insertmacro MUI_HEADER_TEXT "$(MDNoteText13)" "$(MDNoteText14)"
 ${NSD_CreateLabel} 0 0 100% 32u "$(MDNoteText21)"
 Pop $0
 ${NSD_CreateCheckbox} 0 48u 100% 14u "$(MDNoteText15)"
 Pop $SettingsCheckbox
 ; 2.5.4 (user 11-26): unsaved drafts are removed only on request, off by default.
 ${NSD_CreateCheckbox} 0 64u 100% 14u "$(MDNoteText24)"
 Pop $DraftsCheckbox
 ${NSD_CreateLabel} 0 86u 100% 36u "$(MDNoteText22)"
 Pop $0
 nsDialogs::Show
FunctionEnd
Function un.SettingsLeave
 ${NSD_GetState} $SettingsCheckbox $RemoveSettings
 ${NSD_GetState} $DraftsCheckbox $RemoveDrafts
FunctionEnd

Section "Uninstall"
 Call un.CheckClosed
 !ifndef TEST_BUILD
  IfFileExists "$WINDIR\Microsoft.NET\Framework64\v4.0.30319\ngen.exe" 0 +2
   nsExec::Exec '"$WINDIR\Microsoft.NET\Framework64\v4.0.30319\ngen.exe" uninstall "$INSTDIR\MDNote.exe" /nologo /silent'
 !endif
 ; Explicit compile-time manifest; never recursively remove a user-selected folder.
 !include "legacy-cleanup.nsh"
 !include "uninstall-files.nsh"
 Delete "$INSTDIR\install-info.ini"
 Delete "$INSTDIR\Uninstall.exe"
 RMDir "$INSTDIR"
 !ifndef TEST_BUILD
  ReadRegDWORD $0 ${REG_ROOT} "${REG_APP}" "DesktopShortcut"
  ${If} $0 == 1
   Delete "$DESKTOP\MDNote.lnk"
  ${EndIf}
  Delete "$SMPROGRAMS\MDNote\MDNote.lnk"
  Delete "$SMPROGRAMS\MDNote\제거.lnk"
  RMDir "$SMPROGRAMS\MDNote"
  SetShellVarContext current
  ${If} $LOCALAPPDATA == ""
   ; no profile folder: never let the paths below become "\MDNote\..." on the current drive
   StrCpy $RemoveSettings 0
   StrCpy $RemoveDrafts 0
  ${EndIf}
  ${If} $RemoveSettings == ${BST_CHECKED}
   Delete "$LOCALAPPDATA\MDNote\settings.xml"
   Delete "$LOCALAPPDATA\MDNote\settings.xml.bak"
   Delete "$LOCALAPPDATA\MDNote\crash-log.txt"
   RMDir "$LOCALAPPDATA\MDNote"
  ${EndIf}
  ; Recovery\ holds unsaved text: only its own checkbox (off by default) removes it.
  ${If} $RemoveDrafts == ${BST_CHECKED}
   RMDir /r "$LOCALAPPDATA\MDNote\Recovery"
   RMDir "$LOCALAPPDATA\MDNote"
  ${EndIf}
  SetShellVarContext ${SHELL_CONTEXT}
 !endif
 Call un.RemoveContextMenu
 DeleteRegKey ${REG_ROOT} "${REG_UNINSTALL}"
 DeleteRegKey ${REG_ROOT} "${REG_APP}"
 DeleteRegKey ${REG_ROOT} "Software\${APP_KEY}\Capabilities"
 DeleteRegValue ${REG_ROOT} "Software\${APP_KEY}" "DefaultLanguage"
 DeleteRegValue ${REG_ROOT} "Software\${APP_KEY}" "AutoUpdateCheck"
 DeleteRegValue ${REG_ROOT} "Software\${APP_KEY}" "ContextMenu"
 DeleteRegKey /ifempty ${REG_ROOT} "Software\${APP_KEY}"
 DeleteRegKey ${REG_ROOT} "Software\Classes\${APP_ID}"
 DeleteRegKey ${REG_ROOT} "Software\Classes\${APP_ID}.Text"
 DeleteRegValue ${REG_ROOT} "Software\Classes\.txt\OpenWithProgids" "${APP_ID}"
 !ifndef TEST_BUILD
  DeleteRegKey ${REG_ROOT} "Software\Classes\Applications\MDNote.exe"
 !endif
 !insertmacro ForEachAssocExt UnregisterAssoc
 DeleteRegKey /ifempty ${REG_ROOT} "Software\Classes\.md"
 DeleteRegKey /ifempty ${REG_ROOT} "Software\Classes\.markdown"
 DeleteRegValue ${REG_ROOT} "Software\RegisteredApplications" "${APP_NAME}"
 System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd
