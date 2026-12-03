Unicode true
RequestExecutionLevel user
SetCompressor /SOLID lzma
CRCCheck force
ManifestDPIAware true
!include MUI2.nsh
!include LogicLib.nsh
!include x64.nsh
!include Sections.nsh

!ifdef TEST_INSTANCE
  !define ID "${TEST_INSTANCE}"
  !define RUN_KEY "Software\${ID}\Run"
  !define APP_MUTEX "Local\${ID}.Desktop"
  !define EXIT_EVENT "Local\${ID}.Exit"
!else
  !define ID "CtrlDesk"
  !define RUN_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
  !define APP_MUTEX "Local\WorkCalendar.Desktop"
  !define EXIT_EVENT "Local\WorkCalendar.Exit"
!endif
!define ARP_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${ID}"
!define RELEASES "https://github.com/oderyn-dev/CtrlDesk/releases/latest"
!define MUI_ICON "${__FILEDIR__}\..\Source\Calendar.ico"
!define MUI_UNICON "${MUI_ICON}"
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_COMPONENTSPAGE_TEXT_TOP "이 Windows 계정에 설치할 항목을 선택하세요."
!define MUI_WELCOMEPAGE_TITLE "CtrlDesk 설치"
!define MUI_WELCOMEPAGE_TEXT "바탕화면 업무 달력과 전장 계산기를 설치합니다.$\r$\n$\r$\n설치 위치$\r$\n$LOCALAPPDATA\Programs\${ID}"
!define MUI_FINISHPAGE_RUN "$INSTDIR\CtrlDesk.exe"
!define MUI_FINISHPAGE_RUN_TEXT "CtrlDesk 달력 열기"
!define MUI_UNCONFIRMPAGE_TEXT_TOP "이 PC에서 CtrlDesk를 제거합니다. 일정과 할 일, 설정, 이력 폴더의 자료는 보관됩니다."

Name "CtrlDesk ${VERSION}"
OutFile "${SETUP_OUT}"
InstallDir "$LOCALAPPDATA\Programs\${ID}"
VIProductVersion "${VERSION4}"
VIAddVersionKey /LANG=1042 "ProductName" "CtrlDesk"
VIAddVersionKey /LANG=1042 "FileDescription" "CtrlDesk 설치"
VIAddVersionKey /LANG=1042 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1042 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1042 "LegalCopyright" "CtrlDesk contributors"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Korean"

Var AppLock
Var DesktopLink
Var StartLink

!macro SetupPaths
  SetShellVarContext current
  SetRegView 64
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\${ID}"
  !ifdef TEST_INSTANCE
    StrCpy $DesktopLink "$TEMP\${ID}\Desktop.lnk"
    StrCpy $StartLink "$TEMP\${ID}\Start.lnk"
  !else
    StrCpy $DesktopLink "$DESKTOP\CtrlDesk.lnk"
    StrCpy $StartLink "$SMPROGRAMS\CtrlDesk.lnk"
  !endif
!macroend

; Use the running app's own graceful exit event, then hold its single-instance mutex during replacement.
!macro LockCalendar
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${APP_MUTEX}") p.r0'
  StrCpy $AppLock $0
  System::Call 'kernel32::WaitForSingleObject(p r0, i 0) i.r1'
  ${If} $1 == 258
    System::Call 'kernel32::OpenEventW(i 2, i 0, w "${EXIT_EVENT}") p.r0'
    ${If} $0 != 0
      System::Call 'kernel32::SetEvent(p r0)'
      System::Call 'kernel32::CloseHandle(p r0)'
    ${EndIf}
    System::Call 'kernel32::WaitForSingleObject(p $AppLock, i 10000) i.r1'
  ${EndIf}
  ${If} $1 != 0
  ${AndIf} $1 != 128
    MessageBox MB_OK|MB_ICONSTOP "실행 중인 CtrlDesk를 닫은 후 다시 시도하세요." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
!macroend

!macro UnlockCalendar
  System::Call 'kernel32::ReleaseMutex(p $AppLock)'
  System::Call 'kernel32::CloseHandle(p $AppLock)'
!macroend

; Stage on the destination volume and replace atomically. Windows can retain the old image briefly after exit.
Function ReplaceStaged
  Exch $0
  StrCpy $1 40
  retry_move:
    System::Call 'kernel32::MoveFileExW(w "$INSTDIR\$0.new", w "$INSTDIR\$0", i 9) i.r2'
    ${If} $2 == 0
      IntOp $1 $1 - 1
      ${If} $1 > 0
        Sleep 150
        Goto retry_move
      ${EndIf}
      Delete "$INSTDIR\CtrlDesk.exe.new"
      Delete "$INSTDIR\Uninstall.exe.new"
      MessageBox MB_OK|MB_ICONSTOP "설치 파일을 교체하지 못했습니다. 사용 중인 CtrlDesk를 닫고 다시 시도하세요." /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
  Pop $0
FunctionEnd

Section "CtrlDesk 달력과 계산기" SEC_APP
  SectionIn RO
  !insertmacro LockCalendar
  SetOutPath "$INSTDIR"
  ClearErrors
  File /oname=CtrlDesk.exe.new "${PAYLOAD}"
  WriteUninstaller "$INSTDIR\Uninstall.exe.new"
  ${If} ${Errors}
    MessageBox MB_OK|MB_ICONSTOP "설치 폴더에 쓸 수 없습니다. 사용 가능한 디스크 공간과 권한을 확인하세요." /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndIf}
  Push "Uninstall.exe"
  Call ReplaceStaged
  Push "CtrlDesk.exe"
  Call ReplaceStaged
  CreateShortcut "$StartLink" "$INSTDIR\CtrlDesk.exe" "" "$INSTDIR\CtrlDesk.exe" 0
  WriteRegStr HKCU "${ARP_KEY}" "DisplayName" "CtrlDesk"
  WriteRegStr HKCU "${ARP_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP_KEY}" "Publisher" "CtrlDesk"
  WriteRegStr HKCU "${ARP_KEY}" "DisplayIcon" "$INSTDIR\CtrlDesk.exe,0"
  WriteRegStr HKCU "${ARP_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${ARP_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKCU "${ARP_KEY}" "URLInfoAbout" "${RELEASES}"
  WriteRegDWORD HKCU "${ARP_KEY}" "EstimatedSize" ${SIZE_KIB}
  WriteRegDWORD HKCU "${ARP_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP_KEY}" "NoRepair" 1
SectionEnd

Section "바탕화면 바로가기" SEC_DESKTOP
  CreateShortcut "$DesktopLink" "$INSTDIR\CtrlDesk.exe" "" "$INSTDIR\CtrlDesk.exe" 0
SectionEnd
Section "Windows 로그인 시 자동 실행" SEC_START
  WriteRegStr HKCU "${RUN_KEY}" "${ID}" '"$INSTDIR\CtrlDesk.exe" --desktop-only'
SectionEnd
Section -Finish
  ${IfNot} ${SectionIsSelected} ${SEC_DESKTOP}
    Delete "$DesktopLink"
  ${EndIf}
  ${IfNot} ${SectionIsSelected} ${SEC_START}
    DeleteRegValue HKCU "${RUN_KEY}" "${ID}"
  ${EndIf}
  !insertmacro UnlockCalendar
SectionEnd

Function .onInit
  !insertmacro SetupPaths
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "CtrlDesk는 64비트 Windows에서 실행됩니다." /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_OK|MB_ICONSTOP "Windows에 .NET Framework 4.8 이상을 설치한 뒤 다시 실행하세요." /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
  IfFileExists "$INSTDIR\CtrlDesk.exe" 0 ready
    ${IfNot} ${FileExists} "$DesktopLink"
      !insertmacro UnselectSection ${SEC_DESKTOP}
    ${EndIf}
    ReadRegStr $0 HKCU "${RUN_KEY}" "${ID}"
    ${If} $0 == ""
      !insertmacro UnselectSection ${SEC_START}
    ${EndIf}
  ready:
FunctionEnd

Function un.onInit
  !insertmacro SetupPaths
FunctionEnd
Section "Uninstall"
  !insertmacro LockCalendar
  SetOutPath "$TEMP"
  StrCpy $1 40
  retry_delete:
    ClearErrors
    Delete "$INSTDIR\CtrlDesk.exe"
    ${If} ${FileExists} "$INSTDIR\CtrlDesk.exe"
      IntOp $1 $1 - 1
      ${If} $1 > 0
        Sleep 150
        Goto retry_delete
      ${EndIf}
      MessageBox MB_OK|MB_ICONSTOP "실행 파일을 지울 수 없습니다. CtrlDesk를 닫고 다시 시도하세요." /SD IDOK
      SetErrorLevel 2
      Abort
    ${EndIf}
  Delete "$DesktopLink"
  Delete "$StartLink"
  DeleteRegValue HKCU "${RUN_KEY}" "${ID}"
  DeleteRegKey HKCU "${ARP_KEY}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  !insertmacro UnlockCalendar
SectionEnd
