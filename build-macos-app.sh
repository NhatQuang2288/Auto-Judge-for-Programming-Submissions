#!/bin/bash
# Đóng gói NQJudge thành ứng dụng macOS: dist/NQJudge.app (tự chứa .NET runtime, không cần cài .NET).
# Cách dùng:  ./build-macos-app.sh            (mặc định theo kiến trúc máy: arm64 hoặc x64)
#             ./build-macos-app.sh osx-x64    (build cho Mac Intel)
set -euo pipefail

cd "$(dirname "$0")"
ROOT="$(pwd)"
RID="${1:-}"
if [ -z "$RID" ]; then
  if [ "$(uname -m)" = "arm64" ]; then RID="osx-arm64"; else RID="osx-x64"; fi
fi
ARCH="${RID#osx-}"; [ "$ARCH" = "x64" ] && ARCH="x86_64"

DOTNET="dotnet"
command -v dotnet >/dev/null 2>&1 || DOTNET="$HOME/.dotnet/dotnet"

APP="$ROOT/dist/NQJudge.app"
PUBLISH="$ROOT/dist/publish-$RID"
VERSION="1.0.0"

echo "==> Publish ($RID)"
rm -rf "$PUBLISH" "$APP"
"$DOTNET" publish src/AutoJudge.Desktop -c Release -r "$RID" --self-contained true \
  -p:UseAppHost=true -p:DebugType=None -o "$PUBLISH"

echo "==> Tạo cấu trúc .app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "$PUBLISH/." "$APP/Contents/MacOS/"

echo "==> Biên dịch helper nqrun (giới hạn tài nguyên + sandbox)"
cc -O2 -arch "$ARCH" -o "$APP/Contents/MacOS/nqrun" src/AutoJudge.Core/Native/nqrun.c

if [ -f src/AutoJudge.Desktop/Assets/NQJudge.icns ]; then
  cp src/AutoJudge.Desktop/Assets/NQJudge.icns "$APP/Contents/Resources/NQJudge.icns"
fi

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>NQJudge</string>
  <key>CFBundleDisplayName</key><string>NQJudge</string>
  <key>CFBundleIdentifier</key><string>vn.nqjudge.app</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>NQJudge</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>NQJudge</string>
  <key>CFBundleDevelopmentRegion</key><string>vi</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.education</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
PLIST

echo "==> Ký ad-hoc (để chạy được trên máy này)"
codesign --force --deep --sign - "$APP" >/dev/null 2>&1 || echo "   (bỏ qua: không ký được)"

rm -rf "$PUBLISH"
echo "==> Xong: $APP"
echo "   Mở bằng:  open \"$APP\"   (hoặc kéo vào thư mục Applications)"
