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

LangString WelcomeBody ${LANG_ENGLISH} "Install WAOTP for your Windows account. It runs in the notification area and lets you click a strip to copy a verification code.$\r$\n$\r$\nNotification access is optional. You can try a sample before enabling the listener."
LangString WelcomeBody ${LANG_SIMPCHINESE} "为当前 Windows 用户安装 WAOTP。程序位于任务栏通知区域，点击右上角的小条即可复制验证码。$\r$\n$\r$\n通知访问权限由你决定。开启监听前，也可以先试用小条。"
LangString FinishBody ${LANG_ENGLISH} "Right-click the WAOTP tray icon (it may be under the ^ arrow). Choose “Try a sample strip” or “Enable listener”."
LangString FinishBody ${LANG_SIMPCHINESE} "右键点击 WAOTP 托盘图标（可能在 ^ 展开菜单里），选择「试用小条」或「开启监听」。"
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

Section "WAOTP"
  SetShellVarContext current
  !insertmacro CloseInstalledCopy "$(CloseApp)"
  SetOutPath "$INSTDIR"
  File "/oname=WAOTP.exe" "${APP_EXE}"
  WriteUninstaller "$INSTDIR\Uninstall-WAOTP.exe"
  CreateShortcut "$SMPROGRAMS\WAOTP.lnk" "$INSTDIR\WAOTP.exe"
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
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  !insertmacro CloseInstalledCopy "$(un.CloseApp)"
  Delete "$INSTDIR\WAOTP.exe"
  Delete "$INSTDIR\Uninstall-WAOTP.exe"
  Delete "$SMPROGRAMS\WAOTP.lnk"
  DeleteRegKey HKCU "${ARP}"
  RMDir "$INSTDIR" ; only if empty; leave user files and portable preferences alone
SectionEnd
