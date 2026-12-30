#!/bin/bash
# Makes Linked.app and a disk image (.dmg) for one kind of Mac. Run on a Mac from the repository root.
# usage: installer/mac/build-dmg.sh <version> <osx-arm64|osx-x64> <arm64|intel>
set -euo pipefail
VERSION="$1"; RID="$2"; LABEL="$3"
OUT="dist/mac-$LABEL"
rm -rf "$OUT"; mkdir -p "$OUT"
APP="$OUT/Linked.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

dotnet publish src/Linked.Mac -c Release -r "$RID" --self-contained true -p:DebugType=none -p:PublishReadyToRun=false -o "$OUT/publish"
cp -R "$OUT/publish/." "$APP/Contents/MacOS/"
chmod +x "$APP/Contents/MacOS/Linked"

# app icon from the png in the repository
ICONSET="$OUT/Linked.iconset"; mkdir -p "$ICONSET"
for s in 16 32 128 256; do
  sips -z $s $s src/Linked.Mac/linked.png --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) src/Linked.Mac/linked.png --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/Linked.icns"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Linked</string>
  <key>CFBundleDisplayName</key><string>Linked</string>
  <key>CFBundleIdentifier</key><string>app.linked.Linked</string>
  <key>CFBundleExecutable</key><string>Linked</string>
  <key>CFBundleIconFile</key><string>Linked</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.productivity</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSHumanReadableCopyright</key><string>Linked</string>
</dict></plist>
PLIST

# Apple silicon refuses programs with no signature at all, so sign with the free "ad hoc" signature (not an Apple developer id)
codesign --force --deep --sign - "$APP"

DMG="dist/Linked-$VERSION-mac-$LABEL.dmg"
STAGE="$OUT/dmgroot"; mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
rm -f "$DMG"
hdiutil create -volname "Linked" -srcfolder "$STAGE" -ov -format UDZO "$DMG"
echo "made $DMG"
