#!/bin/bash
# 测试版：带测试钩子，只用来自查，不安装。
set -euo pipefail
cd "$(dirname "$0")"
APP="build-debug/SKWDebug.app"
rm -rf "$APP"; mkdir -p "$APP/Contents/MacOS"
sed -e 's/local.suikouwen.app/local.suikouwen.debug/' -e 's#<key>LSUIElement</key>#<key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict><key>LSUIElement</key>#' Info.plist > "$APP/Contents/Info.plist"
swiftc -O -swift-version 5 -D DEBUG main.swift -o "$APP/Contents/MacOS/SuiKouWen"
codesign --force --sign - "$APP" 2>/dev/null
echo ok
