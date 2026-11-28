# Gelass

**Glass folders on your desktop — just like on a phone.** Windows · macOS · Linux

**Стеклянные папки на рабочем столе — как на телефоне.** Windows · macOS · Linux

⬇️ **[Download / Скачать](../../releases/latest)**

---

## English

Drag an icon from the desktop onto a glass folder and it moves inside. Click the folder to open it, drag an icon back out to put it on the desktop again. Nothing is ever deleted: removing a folder or the app returns everything to the desktop.

| System | File | How to install |
|---|---|---|
| Windows 10 / 11 | `Gelass-<version>.exe` | Run the installer |
| macOS 11+ (Apple Silicon and Intel) | `Gelass-<version>.dmg` | Open it and drag Gelass to Applications |
| Ubuntu, Linux Mint, Debian | `Gelass-<version>.deb` | `sudo apt install ./Gelass-<version>.deb` |

**The app isn't signed with a paid certificate**, so on first launch:

- **Windows:** "Windows protected your PC" → More info → Run anyway.
- **macOS:** System Settings → Privacy & Security → Open Anyway. If it says the app is "damaged": `xattr -cr /Applications/Gelass.app` in Terminal.

**Linux notes:** folders sit on the desktop under X11 (Linux Mint, XFCE, Ubuntu on Xorg). In a pure Wayland session the system doesn't let apps place windows on the desktop, so folders behave like normal windows.

## Русский

Перетащите значок с рабочего стола на стеклянную папку — он уберётся внутрь. Нажмите на папку, чтобы открыть её, и вытащите значок обратно, чтобы вернуть его на рабочий стол. Ничего не удаляется: при удалении папки или программы всё возвращается на рабочий стол.

| Система | Файл | Как поставить |
|---|---|---|
| Windows 10 / 11 | `Gelass-<версия>.exe` | Запустить установщик |
| macOS 11+ (Apple Silicon и Intel) | `Gelass-<версия>.dmg` | Открыть и перетащить Gelass в «Программы» |
| Ubuntu, Linux Mint, Debian | `Gelass-<версия>.deb` | `sudo apt install ./Gelass-<версия>.deb` |

**Программа не подписана платным сертификатом**, поэтому при первом запуске:

- **Windows:** «Windows защитила ваш компьютер» → «Подробнее» → «Выполнить в любом случае».
- **macOS:** «Системные настройки → Конфиденциальность и безопасность» → «Всё равно открыть». Если пишет, что приложение «повреждено»: `xattr -cr /Applications/Gelass.app` в Терминале.

**Про Linux:** папки стоят на рабочем столе в X11 (Linux Mint, XFCE, Ubuntu с Xorg). В чистом сеансе Wayland система не даёт программам ставить окна на рабочий стол, и папки ведут себя как обычные окна.

## Building / Сборка

GitHub Actions builds everything: **Actions → Build → Run workflow**, or push a tag `v1.0.0` to publish a release.

| Folder | What | Built with |
|---|---|---|
| `windows/` | C# / WinForms (.NET Framework 4.8) + NSIS installer | `windows/build.sh` (Mono + NSIS) |
| `macos/` | Swift / AppKit, universal app in a .dmg | `macos/build.sh` (Xcode tools) |
| `linux/` | Python 3 + GTK 3, .deb package | `linux/build-deb.sh` |

© 2026 Geshan Corporation
