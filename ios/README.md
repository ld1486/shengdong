# 声动 iOS 端

iOS 的 App 必须是 arm64 的 Mach-O 二进制，只能用 Apple 的 iOS SDK 编译，而 iOS SDK 只随 Xcode 发布在 macOS 上。
所以**在 Windows 上无法直接产出 .ipa**。这里给出三条能真正落地的路径，按上手难度排序。

> **系统要求：iOS 16.4 及以上。**
> 整套练习要用 `DecompressionStream` 解压试卷包，这个 API 从 iOS 16.4 才有。
> 低于这个版本的设备装不上；如果只是想在老设备上看页面，走方案 A 的描述文件即可。

---

## 方案 A：描述文件（今天就能用，零成本）

服务端已经内置生成器，学生用 iPhone 打开：

```text
http://<服务器IP>:5180/ios
```

点“安装到主屏幕”→ 允许下载 → 设置 → 已下载描述文件 → 安装。
主屏幕会出现“声动”图标，点开是全屏、没有 Safari 地址栏，和 App 的观感一致。

- 原理：`com.apple.webClip.managed` 描述文件，不修改系统设置，随时可删
- 图标由服务端内嵌（`Icon` 字段），地址按访问时的 Host 自动生成，换 IP 不用改文件
- 限制：仍是网页，离线打不开；不过作业、评分本来就依赖服务端

> 微信里打开会拦截，需要点右上角“在浏览器打开”，必须用 Safari。

## 方案 B：Mac + Xcode（推荐，可长期使用）

工程就在本目录，用 [XcodeGen](https://github.com/yonaskolb/XcodeGen) 生成，不提交 `.xcodeproj` 以免冲突。

```bash
brew install xcodegen
cd ios
xcodegen generate
open Shengdong.xcodeproj
```

1. 在 Xcode 的 Signing & Capabilities 里选自己的 Team（免费 Apple ID 也可以）
2. 连上 iPhone，选中设备后 Run
3. 要分发给学生：Product → Archive → Distribute App
   - **Ad Hoc / Development**：需要付费开发者账号（￥688/年），最多 100 台设备
   - **App Store Connect / TestFlight**：学生用 TestFlight 安装，适合班级规模

> 免费 Apple ID 签的应用 7 天后失效，需要重新连电脑签一次；付费账号签的有效期 1 年。

## 方案 C：GitHub Actions（没有 Mac 也能出 IPA）

仓库里已经放好 `.github/workflows/ios-ipa.yml`：

1. 把项目推到 GitHub
2. Actions → Build iOS IPA → Run workflow
3. 跑完在 Artifacts 里下载 `shengdong-ipa`

得到的是**未签名 IPA**，用 [Sideloadly](https://sideloadly.io/)、爱思助手或 AltStore，
配合学生自己的 Apple ID 自签后安装（同样是 7 天有效）。

---

## 工程说明

```text
ios/
  project.yml                 XcodeGen 工程描述（Bundle ID、Info.plist、图标）
  Shengdong/
    AppDelegate.swift         应用入口
    SceneDelegate.swift       窗口
    MainViewController.swift  WKWebView 外壳 + JS 桥 + 服务器配置
    SpeechBridge.swift        系统朗读（AVSpeechSynthesizer）与语音识别（SFSpeechRecognizer）
    ServerStore.swift         服务器地址校验与保存
    Assets.xcassets/          AppIcon（1024，由 scripts/make-icons.py 生成）与启动背景色
  build-ipa.sh                在 macOS 上一条命令产出未签名 IPA
```

- JS 桥沿用安卓同一套接口：`window.webkit.messageHandlers.shengdong.postMessage({action, ...})`，
  网页侧在 `wwwroot/m/app.js` 的 `nativeBridge()` 里已经做好适配，语音与朗读都走原生
- `NSAppTransportSecurity.NSAllowsArbitraryLoads` 已打开，局域网 HTTP 地址可以直接访问
- 首次启动会弹窗要求填服务器地址，之后可在登录页点“修改”更换
- 换 Bundle ID：改 `project.yml` 里的 `PRODUCT_BUNDLE_IDENTIFIER`，重新 `xcodegen generate`

## 常见问题

**Q：能不能直接给一个 .ipa？**
A：不能。iOS 二进制必须用 macOS 上的 Xcode 编译；即使别人给你一个空白壳的 IPA，签名也和你账号不匹配，装不上。

**Q：学生没有电脑怎么装？**
A：用方案 A（描述文件），完全不需要电脑和签名，缺点是没有离线能力。

**Q：要上架 App Store 吗？**
A：需要付费开发者账号 + 审核，且本项目是学校内网服务，通常不走商店，TestFlight 就够了。
