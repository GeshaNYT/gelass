#!/bin/sh
# Builds dist/Gelass-<version>-amd64.deb (Debian, Ubuntu, Linux Mint and their relatives)
set -e
cd "$(dirname "$0")"
VERSION=$(sed -n 's/^VERSION = "\(.*\)"/\1/p' gelass.py)
ROOT=$(mktemp -d)
install -Dm755 gelass.py "$ROOT/usr/share/gelass/gelass.py"
install -Dm644 ../assets/icon-256.png "$ROOT/usr/share/gelass/gelass.png"
install -Dm644 gelass.desktop "$ROOT/usr/share/applications/gelass.desktop"
for s in 16 24 32 48 64 128 256 512; do
  install -Dm644 ../assets/icon-$s.png "$ROOT/usr/share/icons/hicolor/${s}x${s}/apps/gelass.png"
done
mkdir -p "$ROOT/usr/bin"
printf '#!/bin/sh\nexec /usr/bin/python3 /usr/share/gelass/gelass.py "$@"\n' > "$ROOT/usr/bin/gelass"
chmod 755 "$ROOT/usr/bin/gelass"
mkdir -p "$ROOT/DEBIAN"
SIZE=$(du -sk "$ROOT/usr" | cut -f1)
cat > "$ROOT/DEBIAN/control" <<CTRL
Package: gelass
Version: $VERSION
Section: utils
Priority: optional
Architecture: amd64
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, gir1.2-gtk-3.0
Recommends: gir1.2-ayatanaappindicator3-0.1
Installed-Size: $SIZE
Maintainer: Geshan Corporation <noreply@github.com>
Homepage: https://github.com/GeshaNYT/gelass
Description: Glass folders on your desktop, just like on a phone
 Drag icons from the desktop onto a translucent glass folder to tidy them
 away, click the folder to open it and drag icons back out when you need them.
CTRL
cat > "$ROOT/DEBIAN/postinst" <<'POST'
#!/bin/sh
set -e
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t /usr/share/icons/hicolor || true
command -v update-desktop-database >/dev/null && update-desktop-database -q /usr/share/applications || true
exit 0
POST
chmod 755 "$ROOT/DEBIAN/postinst"
mkdir -p dist
dpkg-deb --root-owner-group --build "$ROOT" "dist/Gelass-$VERSION-amd64.deb"
rm -rf "$ROOT"
echo "dist/Gelass-$VERSION-amd64.deb"
