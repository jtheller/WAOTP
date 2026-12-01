Unicode true
RequestExecutionLevel user
ManifestDPIAware true
ManifestSupportedOS Win10
SetCompressor /SOLID lzma
Name "WAOTP"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\WAOTP"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\WAOTP"
InstallDirRegKey HKCU "${ARP}" "InstallLocation"

!include MUI2.nsh
!include LogicLib.nsh
!include WinVer.nsh
!include FileFunc.nsh
!include WordFunc.nsh
Var OtaMode
Var OtaTemp
Var OtaOutput
Var OtaClosed
!define MUI_ICON "${BUNDLE}\Assets\WAOTP.ico"
!define MUI_UNICON "${BUNDLE}\Assets\WAOTP.ico"
!define MUI_LANGDLL_REGISTRY_ROOT HKCU
!define MUI_LANGDLL_REGISTRY_KEY "${ARP}"
!define MUI_LANGDLL_REGISTRY_VALUENAME "InstallerLanguage"
!define MUI_LANGDLL_ALWAYSSHOW
!define MUI_LANGDLL_ALLLANGUAGES
!define MUI_LANGDLL_WINDOWTITLE "WAOTP"
!define MUI_LANGDLL_INFO "请选择安装语言 / Select the setup language:"
!define MUI_WELCOMEPAGE_TEXT "$(WelcomeBody)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TEXT "$(FinishBody)"
!define MUI_FINISHPAGE_RUN "$INSTDIR\WAOTP.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"

LangString WelcomeBody ${LANG_ENGLISH} "WAOTP runs in your notification area. Click a strip to copy a verification code and, if possible, fill it into the field you are typing in. Shift+click to copy only.$\r$\n$\r$\nAllow notification access if Windows asks. Choose Exit in the tray menu to stop listening."
LangString WelcomeBody ${LANG_SIMPCHINESE} "WAOTP 位于任务栏通知区域。点击右上角的小条即可复制验证码；若光标在可编辑的输入框中，还会尝试填入。按住 Shift 点击可只复制。$\r$\n$\r$\n若 Windows 询问，请允许通知访问。要停止监听，右键托盘图标选择「退出」。"
LangString FinishBody ${LANG_ENGLISH} "Right-click the WAOTP tray icon (it may be under the ^ arrow) to try a sample, open notification access settings, or exit. “Start with Windows” is on by default. You can turn it off in the same menu."
LangString FinishBody ${LANG_SIMPCHINESE} "右键点击 WAOTP 托盘图标（可能在 ^ 展开菜单里），可以试用小条、打开系统通知访问设置或退出。「开机自启」默认开启，可在同一菜单关闭。"
LangString StartupSkipped ${LANG_ENGLISH} "Could not register login startup. Check “Start with Windows” in the tray menu."
LangString StartupSkipped ${LANG_SIMPCHINESE} "未能登记开机自启，可在托盘菜单查看「开机自启」。"
LangString OldWindows ${LANG_ENGLISH} "WAOTP requires Windows 10 version 1607 or later, or Windows 11."
LangString OldWindows ${LANG_SIMPCHINESE} "WAOTP 需要 Windows 10 1607 或更高版本，也支持 Windows 11。"
LangString CloseApp ${LANG_ENGLISH} "Please exit WAOTP from its tray menu, then run Setup again."
LangString CloseApp ${LANG_SIMPCHINESE} "请从托盘菜单退出 WAOTP，然后重新运行安装程序。"
LangString un.CloseApp ${LANG_ENGLISH} "Please exit WAOTP from its tray menu, then uninstall again."
LangString un.CloseApp ${LANG_SIMPCHINESE} "请从托盘菜单退出 WAOTP，然后重新卸载。"

VIProductVersion "${VERSION}.0"
!macro VersionInfo lang description
  VIAddVersionKey /LANG=${lang} "ProductName" "WAOTP"
  VIAddVersionKey /LANG=${lang} "FileDescription" "${description}"
  VIAddVersionKey /LANG=${lang} "CompanyName" "JT Works"
  VIAddVersionKey /LANG=${lang} "LegalCopyright" "WAOTP contributors"
  VIAddVersionKey /LANG=${lang} "FileVersion" "${VERSION}"
  VIAddVersionKey /LANG=${lang} "ProductVersion" "${VERSION}"
!macroend
!insertmacro VersionInfo 1033 "WAOTP Setup"
!insertmacro VersionInfo 2052 "WAOTP 安装程序"

Function .onInit
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/OTA=" $OtaMode
  ${If} ${Errors}
    StrCpy $OtaMode ""
  ${Else}
    ${IfNot} ${Silent}
      SetErrorLevel 43
      Quit
    ${EndIf}
    ${If} $OtaMode != "installed"
    ${AndIf} $OtaMode != "portable"
    ${AndIf} $OtaMode != "bundle"
      SetErrorLevel 43
      Quit
    ${EndIf}
  ${EndIf}
  ClearErrors
  ${GetOptions} $0 "/LANG=" $1
  ${If} $1 == "zh-CN"
    StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
  ${ElseIf} $1 == "en"
    StrCpy $LANGUAGE ${LANG_ENGLISH}
  ${Else}
    !insertmacro MUI_LANGDLL_DISPLAY
  ${EndIf}
  ${Unless} ${AtLeastBuild} 14393
    MessageBox MB_OK|MB_ICONSTOP "$(OldWindows)" /SD IDOK
    SetErrorLevel 2
    Abort
  ${EndUnless}
FunctionEnd

Function un.onInit
  !insertmacro MUI_UNGETLANGUAGE
FunctionEnd

; The tray has no visible main window. Address the hidden window *for this
; executable path*, then wait for its process to release the file. Never kill
; a process by name or stop a portable instance in another directory.
!macro CloseInstalledCopy message
  FindWindow $0 "" "WAOTP | $INSTDIR\WAOTP.exe"
  ${If} $0 != 0
    System::Call 'user32::GetWindowThreadProcessId(p r0, *i .r1)'
    System::Call 'kernel32::OpenProcess(i 0x100000, i 0, i r1) p.r2'
    ${If} $2 != 0
      System::Call 'user32::PostMessageW(p r0, i 0x0010, p 0, p 0)'
      System::Call 'kernel32::WaitForSingleObject(p r2, i 6000) i.r3'
      System::Call 'kernel32::CloseHandle(p r2)'
    ${EndIf}
    ${If} $2 == 0
    ${OrIf} $3 != 0
      MessageBox MB_OK|MB_ICONSTOP "${message}" /SD IDOK
      SetErrorLevel 3
      Abort
    ${EndIf}
  ${EndIf}
!macroend

Function OtaCleanup
  ${If} $OtaTemp != ""
    Delete "$OtaTemp"
    StrCpy $OtaTemp ""
  ${EndIf}
  ${If} $OtaClosed == 1
    StrCpy $OtaClosed 0
    Exec '"$INSTDIR\WAOTP.exe"'
  ${EndIf}
FunctionEnd

!macro OtaStop code
  Call OtaCleanup
  SetErrorLevel ${code}
  Quit
!macroend

Function .onInstFailed
  Call OtaCleanup
FunctionEnd
Function .onInstSuccess
  Call OtaCleanup
FunctionEnd

; For OTA the running tray alone can grant admission. Use a separate message
; from interactive Setup's WM_CLOSE, and wait on the actual process handle.
Function OtaHandoff
  FindWindow $0 "" "WAOTP | $INSTDIR\WAOTP.exe"
  ${If} $0 == 0
    !insertmacro OtaStop 43
  ${EndIf}
  System::Call 'user32::GetWindowThreadProcessId(p r0, *i .r1)'
  System::Call 'kernel32::OpenProcess(i 0x100000, i 0, i r1) p.r2'
  ${If} $2 == 0
    !insertmacro OtaStop 43
  ${EndIf}
  System::Call 'user32::RegisterWindowMessageW(w "JTWorks.WAOTP.PrepareUpdate.1") i.r3'
  System::Call 'kernel32::GetCurrentProcessId() i.r4'
  StrCpy $5 0
  System::Call 'user32::SendMessageTimeoutW(p r0, i r3, p r4, p 0, i 3, i 5000, *p .r5) p.r6'
  ${If} $6 == 0
  ${OrIf} $5 != 1
    System::Call 'kernel32::CloseHandle(p r2)'
    ${If} $6 != 0
    ${AndIf} $5 == 2
      !insertmacro OtaStop 42
    ${EndIf}
    !insertmacro OtaStop 43
  ${EndIf}
  System::Call 'kernel32::WaitForSingleObject(p r2, i 10000) i.r3'
  System::Call 'kernel32::CloseHandle(p r2)'
  ${If} $3 != 0
    !insertmacro OtaStop 43
  ${EndIf}
  StrCpy $OtaClosed 1
FunctionEnd

Section "WAOTP"
  SetShellVarContext current
  ${If} $OtaMode == ""
    !insertmacro CloseInstalledCopy "$(CloseApp)"
    StrCpy $OtaOutput "$INSTDIR\WAOTP.exe"
  ${Else}
    ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
    ${If} $OtaMode == "installed"
    ${AndIf} $0 != $INSTDIR
      !insertmacro OtaStop 43
    ${EndIf}
    ${If} $OtaMode != "installed"
    ${AndIf} $0 == $INSTDIR
      !insertmacro OtaStop 43
    ${EndIf}
    ${GetFileVersion} "$INSTDIR\WAOTP.exe" $0
    ${If} $0 == ""
      !insertmacro OtaStop 43
    ${EndIf}
    ${VersionCompare} "$0" "${VERSION}.0" $1
    ${If} $1 != 2
      !insertmacro OtaStop 43
    ${EndIf}
    ClearErrors
    GetTempFileName $OtaTemp "$INSTDIR"
    ${If} ${Errors}
      !insertmacro OtaStop 44
    ${EndIf}
    StrCpy $OtaOutput $OtaTemp
  ${EndIf}
  SetOutPath "$INSTDIR"
  ClearErrors
  File "/oname=$OtaOutput" "${APP_EXE}"
  ${If} $OtaMode != ""
    ${If} ${Errors}
      !insertmacro OtaStop 44
    ${EndIf}
    ${GetFileVersion} "$OtaTemp" $0
    ${If} $0 != "${VERSION}.0"
      !insertmacro OtaStop 44
    ${EndIf}
    Call OtaHandoff
    ${If} $OtaMode == "bundle"
      ClearErrors
      SetOutPath "$INSTDIR\Assets"
      File "${BUNDLE}\Assets\Small.png"
      File "${BUNDLE}\Assets\Store.png"
      File "${BUNDLE}\Assets\Tile.png"
      SetOutPath "$INSTDIR"
      File "${BUNDLE}\AppxManifest.xml"
      ${If} ${Errors}
        !insertmacro OtaStop 44
      ${EndIf}
    ${EndIf}
    System::Call 'kernel32::MoveFileExW(w "$OtaTemp", w "$INSTDIR\WAOTP.exe", i 9) i.r0'
    ${If} $0 == 0
      !insertmacro OtaStop 44
    ${EndIf}
    StrCpy $OtaTemp ""
    ${GetFileVersion} "$INSTDIR\WAOTP.exe" $0
    ${If} $0 != "${VERSION}.0"
      !insertmacro OtaStop 44
    ${EndIf}
    ${If} $OtaMode != "installed"
      Goto finished
    ${EndIf}
  ${EndIf}
  WriteUninstaller "$INSTDIR\Uninstall-WAOTP.exe"
  CreateShortcut "$SMPROGRAMS\WAOTP.lnk" "$INSTDIR\WAOTP.exe"
  ; Refresh only our shortcut and executable when an upgrade changes their icon.
  System::Call 'shell32::SHChangeNotify(i 0x2000, i 5, w "$SMPROGRAMS\WAOTP.lnk", p 0)'
  WriteRegStr HKCU "${ARP}" "DisplayName" "WAOTP"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "Publisher" "JT Works"
  WriteRegStr HKCU "${ARP}" "InstallerLanguage" $LANGUAGE
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\WAOTP.exe,0"
  WriteRegStr HKCU "${ARP}" "URLInfoAbout" "https://github.com/jtHeller/WAOTP"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall-WAOTP.exe"'
  WriteRegStr HKCU "${ARP}" "QuietUninstallString" '"$INSTDIR\Uninstall-WAOTP.exe" /S'
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
  ; Initialize even for a silent installation that never launches the tray.
  ; The helper checks this installation's location and remembers earlier opt-outs.
  ClearErrors
  ExecWait '"$INSTDIR\WAOTP.exe" --initialize-installed-startup' $0
  ${If} ${Errors}
  ${OrIf} $0 != 0
    DetailPrint "$(StartupSkipped)"
  ${EndIf}
  finished:
  System::Call 'shell32::SHChangeNotify(i 0x2000, i 5, w "$INSTDIR\WAOTP.exe", p 0)'
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  !insertmacro CloseInstalledCopy "$(un.CloseApp)"
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "WAOTP"
  ${If} $0 == '"$INSTDIR\WAOTP.exe"'
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "WAOTP"
  ${EndIf}
  Delete "$INSTDIR\WAOTP.exe"
  Delete "$INSTDIR\Uninstall-WAOTP.exe"
  Delete "$SMPROGRAMS\WAOTP.lnk"
  DeleteRegKey HKCU "${ARP}"
  RMDir "$INSTDIR" ; only if empty; leave user files and portable preferences alone
SectionEnd
