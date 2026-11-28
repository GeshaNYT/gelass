#!/bin/sh
# Builds dist/Gelass-<version>.dmg — one universal app for Apple Silicon and Intel Macs (macOS 11+).
set -e
cd "$(dirname "$0")"
VERSION=$(sed -n 's/^let appVersion = "\(.*\)"/\1/p' Gelass.swift)
rm -rf build dist && mkdir -p build dist
for arch in arm64 x86_64; do
  swiftc -O -swift-version 5 -target $arch-apple-macos11 Gelass.swift -o build/Gelass-$arch \
    -framework Cocoa -framework QuickLookThumbnailing -framework ServiceManagement
done
APP=build/Gelass.app
mkdir -p $APP/Contents/MacOS $APP/Contents/Resources
lipo -create build/Gelass-arm64 build/Gelass-x86_64 -output $APP/Contents/MacOS/Gelass
sed "s/__VERSION__/$VERSION/g" Info.plist > $APP/Contents/Info.plist
printf 'APPL????' > $APP/Contents/PkgInfo
ICONSET=build/Gelass.iconset && mkdir -p $ICONSET
for s in 16 32 128 256 512; do
  sips -z $s $s ../assets/icon-1024.png --out $ICONSET/icon_${s}x${s}.png >/dev/null
  d=$((s*2)); sips -z $d $d ../assets/icon-1024.png --out $ICONSET/icon_${s}x${s}@2x.png >/dev/null
done
iconutil -c icns $ICONSET -o $APP/Contents/Resources/Gelass.icns
# без платного сертификата Apple — «ad-hoc» подпись, как у GeCards
codesign --force --deep --sign - $APP
mkdir -p build/dmg && cp -R $APP build/dmg/ && ln -s /Applications build/dmg/Applications
hdiutil create -volname "Gelass $VERSION" -srcfolder build/dmg -ov -format UDZO dist/Gelass-$VERSION.dmg
echo dist/Gelass-$VERSION.dmg
