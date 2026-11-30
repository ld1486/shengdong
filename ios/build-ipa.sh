#!/usr/bin/env bash
# 在 macOS + Xcode 上生成未签名 IPA。
# 未签名 IPA 可用 Sideloadly / 爱思助手 / AltStore 以个人 Apple ID 自签安装。
set -euo pipefail
cd "$(dirname "$0")"

if [[ "$(uname -s)" != "Darwin" ]]; then
    echo "IPA 只能在 macOS + Xcode 上编译，这台机器不是 macOS。"
    echo "可以改用 GitHub Actions（.github/workflows/ios-ipa.yml）或借一台 Mac。"
    exit 1
fi

if ! command -v xcodegen >/dev/null 2>&1; then
    echo "缺少 xcodegen，请先执行：brew install xcodegen"
    exit 1
fi

echo "[1/3] 生成 Xcode 工程..."
xcodegen generate

echo "[2/3] 编译（关闭签名）..."
xcodebuild \
    -project Shengdong.xcodeproj \
    -scheme Shengdong \
    -configuration Release \
    -sdk iphoneos \
    -destination 'generic/platform=iOS' \
    -derivedDataPath build \
    CODE_SIGNING_ALLOWED=NO \
    CODE_SIGNING_REQUIRED=NO \
    CODE_SIGN_IDENTITY="" \
    build

APP="build/Build/Products/Release-iphoneos/Shengdong.app"
if [[ ! -d "$APP" ]]; then
    echo "没有找到编译产物：$APP"
    exit 1
fi

echo "[3/3] 打包 IPA..."
rm -rf Payload dist
mkdir -p Payload dist
cp -R "$APP" Payload/
zip -qry "dist/Shengdong-1.0.0-unsigned.ipa" Payload

echo "完成：$(pwd)/dist/Shengdong-1.0.0-unsigned.ipa"
du -h "dist/Shengdong-1.0.0-unsigned.ipa"
