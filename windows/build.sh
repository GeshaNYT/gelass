#!/bin/sh
# Builds dist/Gelass-<version>.exe — the Windows installer (needs mono-devel and nsis; runs on Linux).
set -e
cd "$(dirname "$0")"
mcs -sdk:4.8 -target:winexe -optimize+ -out:installer/Gelass.exe -win32icon:app.ico \
  -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Xml.dll -r:System.Core.dll src/*.cs
cp app.ico installer/app.ico
mkdir -p installer/dist dist
(cd installer && makensis -V2 Gelass.nsi)
VERSION=$(sed -n 's/.*AssemblyFileVersion("\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' src/App.cs)
cp installer/dist/Gelass.exe "dist/Gelass-$VERSION.exe"
echo "dist/Gelass-$VERSION.exe"
