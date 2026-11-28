#!/bin/sh
# Builds dist/Gelass-<version>-x86_64.AppImage — runs on most distributions that have Python 3 with GTK
# (Ubuntu, Linux Mint, Fedora, Debian, Zorin, Pop!_OS…). Needs appimagetool (downloaded if missing).
set -e
cd "$(dirname "$0")"
VERSION=$(sed -n 's/^VERSION = "\(.*\)"/\1/p' gelass.py)
APPDIR=$(mktemp -d)/Gelass.AppDir
install -Dm755 gelass.py "$APPDIR/usr/share/gelass/gelass.py"
install -Dm644 ../assets/icon-256.png "$APPDIR/usr/share/gelass/gelass.png"
for s in 16 32 48 64 128 256; do
  install -Dm644 ../assets/icon-$s.png "$APPDIR/usr/share/icons/hicolor/${s}x${s}/apps/gelass.png"
done
cp ../assets/icon-256.png "$APPDIR/gelass.png"
ln -s gelass.png "$APPDIR/.DirIcon"
cp gelass.desktop "$APPDIR/gelass.desktop"
cat > "$APPDIR/AppRun" <<'RUN'
#!/bin/sh
HERE="$(dirname "$(readlink -f "$0")")"
if ! python3 -c 'import gi; gi.require_version("Gtk", "3.0"); from gi.repository import Gtk; import cairo' 2>/dev/null; then
  MSG="Gelass needs Python 3 with GTK 3. Install it with: sudo apt install python3-gi python3-gi-cairo gir1.2-gtk-3.0 (Fedora: sudo dnf install python3-gobject gtk3)"
  command -v zenity >/dev/null && zenity --error --text="$MSG" 2>/dev/null || echo "$MSG" >&2
  exit 1
fi
# автозапуск должен открывать сам AppImage, а не временную папку
export GELASS_EXEC="${APPIMAGE:-$HERE/AppRun}"
exec python3 "$HERE/usr/share/gelass/gelass.py" "$@"
RUN
chmod 755 "$APPDIR/AppRun"
TOOL=${APPIMAGETOOL:-appimagetool}
if ! command -v "$TOOL" >/dev/null 2>&1; then
  TOOL=$(mktemp -d)/appimagetool
  curl -fsSL -o "$TOOL" https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
  chmod +x "$TOOL"
fi
mkdir -p dist
ARCH=x86_64 "$TOOL" --appimage-extract-and-run --no-appstream "$APPDIR" "dist/Gelass-$VERSION-x86_64.AppImage"
echo "dist/Gelass-$VERSION-x86_64.AppImage"
