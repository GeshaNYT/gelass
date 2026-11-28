; Gelass — установщик
; © 2026 Geshan Corporation

Unicode true
SetCompressor /SOLID lzma

!define APPNAME   "Gelass"
!define COMPANY   "Geshan Corporation"
!define COPYRIGHT "© 2026 Geshan Corporation"
!define VERSION   "1.0.0.0"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Gelass"

!include "MUI2.nsh"
!include "FileFunc.nsh"

Var WasRunning

Name "${APPNAME}"
OutFile "dist/Gelass.exe"
Caption "Gelass"
UninstallCaption "Gelass"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\Gelass"
InstallDirRegKey HKCU "Software\Gelass" "InstallDir"
BrandingText "${COPYRIGHT}"
ShowInstDetails nevershow
ShowUninstDetails nevershow

!define MUI_ICON "app.ico"
!define MUI_UNICON "app.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEFINISHPAGE_BITMAP "wizard.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "wizard.bmp"
!define MUI_COMPONENTSPAGE_NODESC

!define MUI_WELCOMEPAGE_TITLE "$(WelcomeTitle)"
!define MUI_WELCOMEPAGE_TEXT "$(WelcomeText)"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "$(FinishTitle)"
!define MUI_FINISHPAGE_TEXT "$(FinishText)"
!define MUI_FINISHPAGE_RUN "$INSTDIR\Gelass.exe"
!define MUI_FINISHPAGE_RUN_TEXT "$(RunText)"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; английский первым — он используется для всех языков, кроме русского
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Russian"

LangString WelcomeTitle ${LANG_ENGLISH} "Welcome to Gelass"
LangString WelcomeTitle ${LANG_RUSSIAN} "Установка Gelass"
LangString WelcomeText  ${LANG_ENGLISH} "Gelass adds translucent glass folders to your desktop, just like on a phone.$\r$\n$\r$\nPut your favourite programs into folders, rename them and keep your desktop tidy.$\r$\n$\r$\nClick Next to continue."
LangString WelcomeText  ${LANG_RUSSIAN} "Gelass добавляет на рабочий стол полупрозрачные стеклянные папки — как на телефоне.$\r$\n$\r$\nСкладывайте в них любимые программы, переименовывайте папки и держите рабочий стол в порядке.$\r$\n$\r$\nНажмите «Далее», чтобы продолжить."
LangString FinishTitle  ${LANG_ENGLISH} "Gelass is installed"
LangString FinishTitle  ${LANG_RUSSIAN} "Gelass установлен"
LangString FinishText   ${LANG_ENGLISH} "To create a folder, right-click the desktop and choose ‘New Gelass folder’ (on Windows 11 it’s under ‘Show more options’).$\r$\n$\r$\nDrag anything from the desktop onto a folder to move it inside."
LangString FinishText   ${LANG_RUSSIAN} "Чтобы создать папку, нажмите правой кнопкой по рабочему столу и выберите «Создать папку Gelass» (в Windows 11 — в «Показать дополнительные параметры»).$\r$\n$\r$\nПеретаскивайте значки с рабочего стола на папку — они переедут внутрь."
LangString RunText      ${LANG_ENGLISH} "Launch Gelass"
LangString RunText      ${LANG_RUSSIAN} "Запустить Gelass"
LangString SecMain      ${LANG_ENGLISH} "Gelass (required)"
LangString SecMain      ${LANG_RUSSIAN} "Gelass (обязательно)"
LangString SecDesktop   ${LANG_ENGLISH} "Desktop shortcut"
LangString SecDesktop   ${LANG_RUSSIAN} "Ярлык на рабочем столе"
LangString SecStart     ${LANG_ENGLISH} "Start menu shortcut"
LangString SecStart     ${LANG_RUSSIAN} "Ярлык в меню «Пуск»"
LangString ShortcutDesc ${LANG_ENGLISH} "Glass folders for your desktop"
LangString ShortcutDesc ${LANG_RUSSIAN} "Стеклянные папки на рабочем столе"

VIProductVersion "1.0.0.0"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductName"     "${APPNAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "CompanyName"     "${COMPANY}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "LegalCopyright"  "${COPYRIGHT}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileDescription" "Gelass"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileVersion"     "1.0.0.0"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductVersion"  "${VERSION}"

Section "$(SecMain)" SecMainId
  SectionIn RO
  ; работает ли Gelass сейчас (обновление поверх) — запомним, чтобы потом запустить снова
  StrCpy $WasRunning 0
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Gelass.SingleInstance.v1") p .r0'
  StrCmp $0 0 +3
    StrCpy $WasRunning 1
    System::Call 'kernel32::CloseHandle(p r0)'
  ; закрываем работающий Gelass и ждём, пока он освободит файл
  IfFileExists "$INSTDIR\Gelass.exe" 0 +3
    ExecWait '"$INSTDIR\Gelass.exe" --quit'
    Sleep 800

  SetOutPath "$INSTDIR"
  File "Gelass.exe"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  WriteRegStr HKCU "Software\Gelass" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${COMPANY}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\Gelass.exe"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" "$0"

  ; Gelass работал до обновления — сразу запускаем снова, чтобы папки не пропали с рабочего стола
  StrCmp $WasRunning 1 0 +2
    Exec '"$INSTDIR\Gelass.exe" --autostart'
SectionEnd

Section "$(SecDesktop)" SecDesktopId
  CreateShortcut "$DESKTOP\Gelass.lnk" "$INSTDIR\Gelass.exe" "" "$INSTDIR\Gelass.exe" 0 SW_SHOWNORMAL "" "$(ShortcutDesc)"
SectionEnd

Section "$(SecStart)" SecStartId
  CreateShortcut "$SMPROGRAMS\Gelass.lnk" "$INSTDIR\Gelass.exe" "" "$INSTDIR\Gelass.exe" 0 SW_SHOWNORMAL "" "$(ShortcutDesc)"
SectionEnd

Section "Uninstall"
  ; Gelass сам закроется, вернёт ярлыки из папок на рабочий стол и уберёт свои записи
  IfFileExists "$INSTDIR\Gelass.exe" 0 +2
    ExecWait '"$INSTDIR\Gelass.exe" --cleanup'
  Sleep 500
  Delete "$INSTDIR\Gelass.exe"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$DESKTOP\Gelass.lnk"
  Delete "$SMPROGRAMS\Gelass.lnk"
  DeleteRegKey HKCU "${UNINSTKEY}"
  DeleteRegKey HKCU "Software\Gelass"
SectionEnd

