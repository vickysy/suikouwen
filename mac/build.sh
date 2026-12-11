#!/bin/bash
# 编译「随口问」，生成 build/随口问.app
set -euo pipefail
cd "$(dirname "$0")"
APP="build/随口问.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS"
cp Info.plist "$APP/Contents/Info.plist"
swiftc -O -swift-version 5 main.swift -o "$APP/Contents/MacOS/SuiKouWen"
codesign --force --sign - "$APP"
echo "编译好了：$APP"
