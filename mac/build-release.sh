#!/bin/bash
# 发布版：英特尔和苹果芯片通用，用 Developer ID 签名，打成 zip。
# 公证（notarize）要另外做，见脚本末尾的提示。
set -euo pipefail
cd "$(dirname "$0")"
APP="dist/随口问.app"
rm -rf dist; mkdir -p "$APP/Contents/MacOS" dist/tmp
cp Info.plist "$APP/Contents/Info.plist"
for ARCH in arm64 x86_64; do
  swiftc -O -swift-version 5 -target "$ARCH-apple-macos13.0" main.swift -o "dist/tmp/SuiKouWen-$ARCH"
done
lipo -create dist/tmp/SuiKouWen-arm64 dist/tmp/SuiKouWen-x86_64 -output "$APP/Contents/MacOS/SuiKouWen"
rm -rf dist/tmp
IDENTITY=$(security find-identity -v -p codesigning | awk '/Developer ID Application/{print $2; exit}')
[ -n "$IDENTITY" ] || { echo "没找到 Developer ID Application 证书"; exit 1; }
codesign --force --options runtime --timestamp --sign "$IDENTITY" "$APP"
codesign --verify --strict --verbose=2 "$APP"
ditto -c -k --keepParent "$APP" "dist/SuiKouWen-mac-1.0.0.zip"
echo "做好了：dist/SuiKouWen-mac-1.0.0.zip"
