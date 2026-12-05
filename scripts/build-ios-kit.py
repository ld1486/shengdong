"""生成 iOS / macOS 学生端独立分发包（Windows 上不需要 Xcode）。

内容：
  声动-学生端.mobileconfig   Web Clip 描述文件（可编辑服务器地址后离线分发）
  安装说明.txt               安装步骤与「为什么本机没有 .ipa」的说明
  ios-src/                   Xcode 工程源码，Mac / GitHub Actions 可编译真正的
                             IPA 与三个 target 的 macOS app

用法： python scripts/build-ios-kit.py [-o dist]
"""

import argparse
import base64
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ICON = ROOT / "src" / "Shengdong.Server" / "wwwroot" / "m" / "icons" / "icon-512.png"
IOS_DIR = ROOT / "ios"
WORKFLOWS = ROOT / ".github" / "workflows"
# 两个 workflow 都随源码包发出去：拿到包的人即使在别的机器上，也能直接出 IPA / macOS app。
WORKFLOW_FILES = (
    ("ios-ipa.yml", "ios-ipa.yml"),
    ("macos-build.yml", "macos-build.yml"),
)

PROFILE = """<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
\t<key>PayloadContent</key>
\t<array>
\t\t<dict>
\t\t\t<key>FullScreen</key>
\t\t\t<true/>
\t\t\t<key>Icon</key>
\t\t\t<data>{icon}</data>
\t\t\t<key>IgnoreManifestScope</key>
\t\t\t<true/>
\t\t\t<key>IsRemovable</key>
\t\t\t<true/>
\t\t\t<key>Label</key>
\t\t\t<string>声动</string>
\t\t\t<key>PayloadDescription</key>
\t\t\t<string>把声动放到主屏幕，像 App 一样全屏使用。</string>
\t\t\t<key>PayloadDisplayName</key>
\t\t\t<string>声动</string>
\t\t\t<key>PayloadIdentifier</key>
\t\t\t<string>cn.shengdong.app.webclip</string>
\t\t\t<key>PayloadType</key>
\t\t\t<string>com.apple.webClip.managed</string>
\t\t\t<key>PayloadUUID</key>
\t\t\t<string>7A4D2C3B-1F5E-4C88-9D2F-2B3C4D5E6F70</string>
\t\t\t<key>PayloadVersion</key>
\t\t\t<integer>1</integer>
\t\t\t<key>URL</key>
\t\t\t<string>http://192.168.1.10:5180/m/</string>
\t\t</dict>
\t</array>
\t<key>PayloadDisplayName</key>
\t<string>声动</string>
\t<key>PayloadIdentifier</key>
\t<string>cn.shengdong.app</string>
\t<key>PayloadOrganization</key>
\t<string>声动</string>
\t<key>PayloadRemovalDisallowed</key>
\t<false/>
\t<key>PayloadType</key>
\t<string>Configuration</string>
\t<key>PayloadUUID</key>
\t<string>6F3C1B2A-9E4D-4B77-8C1E-1A2B3C4D5E6F</string>
\t<key>PayloadVersion</key>
\t<integer>1</integer>
</dict>
</plist>
"""

README = """声动 · iOS 学生端 1.0.0
========================================

本包内容
  声动-学生端.mobileconfig   Web Clip 描述文件，装完主屏幕出现“声动”图标
  ios-src/                   Xcode 工程源码（用于编译真正的 .ipa）
  安装说明.txt               本文件

【方式一：推荐，不需要 Mac，也不用 App Store】
  1. 在 iPhone 的 Safari 打开  http://服务器IP:5180/ios
  2. 点“安装到主屏幕”，允许下载描述文件
  3. 打开“设置 → 已下载描述文件 → 安装”
  4. 回到主屏幕，出现“声动”图标，点开就是全屏应用
  服务端会按学生实际访问的 IP 自动生成描述文件，地址不用手改。

【方式二：离线分发本包里的描述文件】
  1. 用文本编辑器打开 声动-学生端.mobileconfig
  2. 把 http://192.168.1.10:5180/m/ 改成学校实际的服务器地址（结尾保留 /m/）
  3. 把改好的文件通过 AirDrop / 邮件 / 企业微信发给学生
  4. 学生在 iPhone 上打开该文件 → 设置 → 已下载描述文件 → 安装
  安装时提示“未签名”属于正常现象，直接点“安装”；
  随时可在“设置 → 通用 → VPN 与设备管理”里删除，不影响系统其他设置。

【关于 .ipa】
  Windows 没有 Xcode，也没有 Apple 签名环境，本机无法编译或签名 iOS 原生应用，
  因此本包不含 .ipa 二进制文件，请勿把任何自制的 .ipa 发给学生（装不上）。
  Web Clip 与原生 App 打开的是同一套 /m/ 网页，作业、听说朗读、错题本功能一致。
  如果学校确实需要可 MDM 分发的原生 IPA：
    1. 把 ios-src/ 与 ios-src/workflows/ios-ipa.yml 放进一个 GitHub 仓库
    2. 在 Actions 手动运行 “Build iOS IPA”，下载 shengdong-ipa 产物
       （或在 Mac 上执行 ios-src/build-ipa.sh）
    3. 用学校自己的 Apple Developer 证书签名后再分发
  详见 ios-src/README.md。

【macOS 用户看这里】
  macOS 用户请改用 声动-macOS学生端 压缩包（dist/声动-macOS学生端-1.0.0.zip），
  不要用本包里的描述文件——描述文件只在 iOS 上生效。
  macOS 包由 scripts/build-macos-kit.py 打包，app 本体必须在 Mac 上构建，
  或在 GitHub Actions 跑 “Build macOS”；系统要求 macOS 13.3 及以上。
  未签名的 app 首次打开会被 Gatekeeper 拦一次，右键“打开”或
  xattr -dr com.apple.quarantine <app 路径> 放行即可。

【版本与兼容】
  iOS 16.4 及以上（Safari 与原生 App 同一套 /m/ 页面，都要求 DecompressionStream）。
  需用 Safari；需要语音识别 / 麦克风时按系统提示允许。
  iPhone 也可以不装描述文件：Safari 打开 http://服务器IP:5180/m/ → 分享 → 添加到主屏幕。
"""


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("-o", "--output", default=str(ROOT / "dist"))
    parser.add_argument("-v", "--version", default="1.0.0")
    args = parser.parse_args()

    out_dir = Path(args.output)
    out_dir.mkdir(parents=True, exist_ok=True)
    target = out_dir / f"声动-iOS学生端-{args.version}.zip"

    icon = base64.b64encode(ICON.read_bytes()).decode("ascii") if ICON.exists() else ""
    profile = PROFILE.format(icon=icon)

    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        z.writestr("声动-学生端.mobileconfig", profile)
        z.writestr("安装说明.txt", README)
        # ios/ 整棵树都进包：Shengdong/（iOS）、Shared/（两端共用）、MacApp/（macOS）
        # 与两个 .sh 构建脚本都会自动带上，不用逐个列。
        for path in sorted(IOS_DIR.rglob("*")):
            if path.is_dir() or not path.is_file():
                continue
            rel = path.relative_to(IOS_DIR)
            # 本机构建残留不进源码包：xcodegen 生成的工程、编译产物、安装包。
            if rel.parts[0] in ("build", "dist", "Payload") or rel.name == ".DS_Store":
                continue
            if rel.name in ("Info.plist", "Info-Student.plist", "Info-Teacher.plist"):
                # 由 project.yml 的 info: 段在 xcodegen generate 时生成，不该入库。
                continue
            if str(rel).startswith("Shengdong.xcodeproj"):
                continue
            z.write(path, "ios-src/" + rel.as_posix())
        for source, name in WORKFLOW_FILES:
            path = WORKFLOWS / source
            if path.exists():
                z.write(path, f"ios-src/workflows/{name}")
            else:
                print(f"提醒：缺少 {path.relative_to(ROOT)}，本包不含它")

    with zipfile.ZipFile(target) as z:
        names = z.namelist()
        bad = z.testzip()
    if bad:
        raise SystemExit(f"压缩包损坏：{bad}")
    print(f"完成：{target}")
    print(f"文件数：{len(names)}，大小：{target.stat().st_size / 1024:.0f} KB")
    for name in names:
        print("  " + name)


if __name__ == "__main__":
    main()
