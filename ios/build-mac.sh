#!/usr/bin/env bash
# 在 macOS + Xcode 上一条命令构建学生端与教师端两个 macOS app，并打成未签名 zip。
# 未签名的 app 在别人机器上首次打开会被 Gatekeeper 拦一次，右键「打开」即可放行。
set -euo pipefail
cd "$(dirname "$0")"

if [[ "$(uname -s)" != "Darwin" ]]; then
    echo "macOS 客户端只能在 macOS + Xcode 上编译，这台机器不是 macOS。"
    echo "可以改用 GitHub Actions（.github/workflows/macos-build.yml）或借一台 Mac。"
    exit 1
fi

if ! command -v xcodegen >/dev/null 2>&1; then
    echo "缺少 xcodegen，请先执行：brew install xcodegen"
    exit 1
fi

if ! command -v xcodebuild >/dev/null 2>&1; then
    echo "缺少 xcodebuild，请先安装 Xcode 并在终端执行："
    echo "  xcode-select --install   # 命令行工具"
    echo "  或从 App Store 安装完整 Xcode 后 sudo xcodebuild -license accept"
    exit 1
fi

VERSION="1.0.0"
SCHEMES=(ShengdongMacStudent ShengdongMacTeacher)

echo "[1/3] 生成 Xcode 工程..."
xcodegen generate

echo "[2/3] 编译（关闭签名，arm64 + x86_64 通用二进制）..."
for scheme in "${SCHEMES[@]}"; do
    echo "  -> $scheme"
    xcodebuild \
        -project Shengdong.xcodeproj \
        -scheme "$scheme" \
        -configuration Release \
        -destination 'platform=macOS' \
        -derivedDataPath build \
        ONLY_ACTIVE_ARCH=NO \
        ARCHS="arm64 x86_64" \
        CODE_SIGNING_ALLOWED=NO \
        CODE_SIGNING_REQUIRED=NO \
        CODE_SIGN_IDENTITY="" \
        build
done

echo "[3/3] 打包 zip..."
mkdir -p dist
for scheme in "${SCHEMES[@]}"; do
    APP="build/Build/Products/Release/$scheme.app"
    if [[ ! -d "$APP" ]]; then
        echo "没有找到编译产物：$APP"
        exit 1
    fi
    # ditto 保留符号链接与扩展属性；用 zip 命令打 .app 容易打出结构坏掉的包。
    ZIP="dist/$scheme-$VERSION-unsigned.zip"
    rm -f "$ZIP"
    ditto -c -k --sequesterRsrc --keepParent "$APP" "$ZIP"
    echo "  -> $(pwd)/$ZIP"
done

echo ""
echo "完成，产物在 $(pwd)/dist："
du -h dist/*.zip
echo ""
echo "未签名的 app 在别的 Mac 上首次打开会被拦，右键「打开」，或执行："
echo "  xattr -dr com.apple.quarantine /Applications/${SCHEMES[0]}.app"
