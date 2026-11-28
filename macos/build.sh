#!/bin/sh
# Builds dist/Gelass-<version>-arm64.dmg (Apple Silicon) and dist/Gelass-<version>-x64.dmg (Intel), macOS 11+.
set -e
cd "$(dirname "$0")"
VERSION=$(sed -n 's/^let appVersion = "\(.*\)"/\1/p' Gelass.swift)
rm -rf build dist && mkdir -p build dist
ICONSET=build/Gelass.iconset && mkdir -p $ICONSET
for s in 16 32 128 256 512; do
  sips -z $s $s ../assets/icon-1024.png --out $ICONSET/icon_${s}x${s}.png >/dev/null
  d=$((s*2)); sips -z $d $d ../assets/icon-1024.png --out $ICONSET/icon_${s}x${s}@2x.png >/dev/null
done
iconutil -c icns $ICONSET -o build/Gelass.icns

# отдельный файл для Apple Silicon (arm64) и для Intel (x64), как у GeCards
for pair in arm64:arm64 x86_64:x64; do
  arch=${pair%%:*}; name=${pair##*:}
  APP=build/$name/Gelass.app
  mkdir -p $APP/Contents/MacOS $APP/Contents/Resources
  swiftc -O -swift-version 5 -target $arch-apple-macos11 Gelass.swift -o $APP/Contents/MacOS/Gelass \
    -framework Cocoa -framework QuickLookThumbnailing -framework ServiceManagement
  sed "s/__VERSION__/$VERSION/g" Info.plist > $APP/Contents/Info.plist
  printf 'APPL????' > $APP/Contents/PkgInfo
  cp build/Gelass.icns $APP/Contents/Resources/Gelass.icns
  # без платного сертификата Apple — «ad-hoc» подпись, как у GeCards
  codesign --force --deep --sign - $APP
  DMG=build/dmg-$name && mkdir -p $DMG && cp -R $APP $DMG/ && ln -s /Applications $DMG/Applications
  hdiutil create -volname "Gelass $VERSION" -srcfolder $DMG -ov -format UDZO dist/Gelass-$VERSION-$name.dmg
done
ls dist
