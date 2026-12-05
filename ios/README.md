# 声动 iOS / macOS 端

App 是 arm64 / x86_64 的 Mach-O 二进制，只能用 Apple 的 SDK 编译，而 Apple SDK 只随 Xcode 发布在 macOS 上。
所以**在 Windows 上无法直接产出 .ipa 或 .app**。这里给出四条能真正落地的路径，按上手难度排序。

> **iOS 系统要求：iOS 16.4 及以上。**
> 整套练习要用 `DecompressionStream` 解压试卷包，这个 API 从 iOS 16.4 才有。
> 低于这个版本的设备装不上；如果只是想在老设备上看页面，走方案 A 的描述文件即可。

> **macOS 系统要求：macOS 13.3 及以上。**
> 同样的原因：macOS 侧 WKWebView 要 Safari 16.4+ 才带 `DecompressionStream`，
> 而 macOS 13.3（Ventura）才把 Safari 16.4 带进来。

> **状态说明（请如实对待）**：iOS 外壳已在模拟器上跑通过；macOS 外壳是这一轮新增的，
> 仅在 `xcodebuild` 层面做过构建，**还没有在真实 Mac 上验证过运行效果**。
> 如果拿到 Mac 后发现窗口空白、录音授权异常，属于尚未验证的范围，不算已交付。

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

工程里有三个 target（`project.yml` 定义，XcodeGen 会为每个 target 自动生成同名 scheme）：

| scheme / target | 平台 | Bundle ID | 中文显示名 |
| --- | --- | --- | --- |
| `Shengdong` | iOS | `cn.shengdong.app` | 声动 |
| `ShengdongMacStudent` | macOS | `cn.shengdong.mac.student` | 声动学生端 |
| `ShengdongMacTeacher` | macOS | `cn.shengdong.mac.teacher` | 声动教师端 |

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

## 方案 D：macOS 客户端（学生端 + 教师端）

这一轮新增了一整套 macOS 客户端。它是和 iOS 同源的 WKWebView 外壳，
界面仍然是服务端下发的 `/m/` 网页，所以**改网页不需要重新装 app**。

### 两个 app 的区别

| | 声动学生端 | 声动教师端 |
| --- | --- | --- |
| target / scheme | `ShengdongMacStudent` | `ShengdongMacTeacher` |
| Bundle ID | `cn.shengdong.mac.student` | `cn.shengdong.mac.teacher` |
| 加载的页面 | `/m/?role=student` | `/m/?role=teacher` |
| 用途 | 学生做作业、专项练习、错题本、学习报告 | 教师建班、布置作业、看学情 |

- 角色由 app 内 `Info.plist` 的 `SDRole` 键（`student` / `teacher`）决定，
  外壳读它来决定加载哪个 `?role=`，登录后不会串角色。
- 两个 app 的 Bundle ID 不同，**可以同时装在同一台 Mac 上**，图标一致、名字不同。
- 和 iOS 版共用同一份 Swift 源码与图标（`Shared/` + `MacApp/`），
  行为差异只有窗口尺寸、菜单栏与 `SDRole`。

### 构建（需要一台 Mac）

```bash
# 一条命令：编译两个 app 并打成两个未签名 zip
./build-mac.sh
# 产物：ios/dist/ShengdongMacStudent-1.0.0-unsigned.zip
#       ios/dist/ShengdongMacTeacher-1.0.0-unsigned.zip
```

> 仓库里两个 `.sh` 已用 `git update-index --chmod=+x` 记成 100755，
> 并且 `.gitattributes` 对 `*.sh` 强制 LF，在 Mac 上 clone 下来可以直接 `./build-mac.sh`。
> 只有在 Windows 上 clone 时（NTFS 不认 Unix 权限位）才需要改用 `bash build-mac.sh`。

脚本内部做的事就是（也可以手敲）：

```bash
xcodegen generate
xcodebuild -project Shengdong.xcodeproj \
    -scheme ShengdongMacStudent \
    -configuration Release \
    -destination 'platform=macOS' \
    -derivedDataPath build \
    CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO CODE_SIGN_IDENTITY="" \
    build
```

把 `ShengdongMacStudent` 换成 `ShengdongMacTeacher` 就得到教师端。
产物分别在 `build/Build/Products/Release/ShengdongMacStudent.app` 与 `.../ShengdongMacTeacher.app`。

### 构建（没有 Mac）

用仓库里的 `.github/workflows/macos-build.yml`（Actions 里叫 **Build macOS**）：

1. Actions → Build macOS → Run workflow
2. 跑完在 Artifacts 里下载 `shengdong-macos`，解压出两个 zip
3. 同一 workflow 里还有个 `smoke` job：起服务端 → 打开学生端 → 截图，
   产物在 `macos-smoke`。**这个 job 允许失败**（CI 里的图形会话不稳），
   截图只是留个证据，失败不代表 app 坏了

### 装到 Mac 上（未签名 app 会被 Gatekeeper 拦一次）

未签名的 app 首次打开会提示「无法打开，因为 Apple 无法检查其是否包含恶意软件」。
这是 macOS 的正常拦截，不是文件损坏。三种处理方式，选一种：

1. **右键 → 打开**：按住 Control 点 app（或右键），选「打开」，弹窗里再点一次「打开」。
   只需做一次，之后双击即可。
2. **命令行去隔离**：

   ```bash
   xattr -dr com.apple.quarantine /Applications/ShengdongMacStudent.app
   ```

   如果还没拖进「应用程序」，把路径换成解压出来的位置即可。
3. **系统设置**：系统设置 → 隐私与安全性 → 拉到底，点「仍要打开」。

> 要给学生批量部署，请在 `build-mac.sh` 之前用学校的 Apple Developer 证书签名并公证
> （`codesign --deep --options runtime` + `notarytool submit`），否则每台机器都要手动放行一次。

### 第一次启动

1. 启动后会要求填服务器地址，例如 `http://192.168.1.10:5180`（不要填 `localhost`）
2. 学生端用手机号注册 / 登录，再用班级邀请码加入班级
3. 要做听说题时，系统会弹**麦克风**与**语音识别**授权，必须允许，否则只能纯文本作答

### 已知限制（macOS）

- **没有在真实 Mac 上验证过运行**（只有构建层面的校验），见本文开头的状态说明。
- 未签名 + 未公证，Gatekeeper 会拦一次；且没有自动更新。
- 只支持**局域网 HTTP**，与校园部署一致；要跨网段请先给服务端配 HTTPS。
- 不是 App Store 分发包，没有沙盒限制也没有 App Store 审核；反过来说也拿不到商店的自动更新。

---

## 工程说明

```text
ios/
  project.yml                 XcodeGen 工程描述（3 个 target、Bundle ID、Info.plist、图标）
  Shengdong/                  iOS 外壳
    AppDelegate.swift         应用入口
    SceneDelegate.swift       窗口
    MainViewController.swift  WKWebView 外壳 + JS 桥 + 服务器配置
    SpeechBridge.swift        系统朗读（AVSpeechSynthesizer）与语音识别（SFSpeechRecognizer）
    ServerStore.swift         服务器地址校验与保存
    Assets.xcassets/          AppIcon（1024，由 scripts/make-icons.py 生成）与启动背景色
  Shared/                     iOS 与 macOS 共用的 Swift 外壳逻辑（WebView、JS 桥、语音、服务器设置）
  MacApp/                     macOS 外壳
    Assets.xcassets/          AppIcon（10 个尺寸，由 scripts/make-icons.py 生成）
    Info-Student.plist        学生端 Info.plist（SDRole=student，构建时生成/不入库）
    Info-Teacher.plist        教师端 Info.plist（SDRole=teacher，构建时生成/不入库）
  build-ipa.sh                在 macOS 上一条命令产出未签名 IPA
  build-mac.sh                在 macOS 上一条命令产出两个未签名 macOS zip
  README.md                   本文件
```

- JS 桥沿用安卓同一套接口：`window.webkit.messageHandlers.shengdong.postMessage({action, ...})`，
  网页侧在 `wwwroot/m/app.js` 的 `nativeBridge()` 里已经做好适配，语音与朗读都走原生
- `NSAppTransportSecurity.NSAllowsArbitraryLoads` 已打开，局域网 HTTP 地址可以直接访问
- 首次启动会弹窗要求填服务器地址，之后可在登录页点“修改”更换
- **启动参数**（`NSArgumentDomain`，iOS 与 macOS 通用，调试/预置用）：

  ```bash
  open -n build/Build/Products/Release/ShengdongMacStudent.app --args \
      -server_url http://127.0.0.1:5180 -sd_tab homework
  ```

  | 参数 | 作用 |
  | --- | --- |
  | `-server_url <url>` | 预置服务器地址，跳过首次配置 |
  | `-sd_token <token>` | 预置登录令牌（调试免登录） |
  | `-sd_tab <tab>` | 打开后直接进某个 tab，如 `homework` |
  | `-sd_script <base64 js>` | 注入一段 base64 编码的 JS，用于自动化验证 |

- 换 Bundle ID / 显示名：改 `project.yml` 里对应 target 的 `PRODUCT_BUNDLE_IDENTIFIER` / `PRODUCT_NAME`，
  重新 `xcodegen generate`
- 换图标：替换 `assets/app-1024.png` 后跑 `python scripts/make-icons.py`，
  它同时生成 iOS 的 `AppIcon-1024.png` 与 macOS 的 10 个 `icon_*.png`，
  文件名与 `MacApp/Assets.xcassets/AppIcon.appiconset/Contents.json` 严格对应，不要手改文件名

## 常见问题

**Q：能不能直接给一个 .ipa / .app？**
A：不能凭空给。iOS / macOS 二进制必须用 macOS 上的 Xcode 编译；即使别人给你一个空白壳的 IPA，签名也和你账号不匹配，装不上。
本仓库的 `.github/workflows/` 里已经备好云端构建，推到 GitHub 点一下就能出未签名包。

**Q：学生没有电脑怎么装 iOS 版？**
A：用方案 A（描述文件），完全不需要电脑和签名，缺点是没有离线能力。

**Q：macOS 版打不开，提示「Apple 无法检查」？**
A：未签名应用的正常拦截。右键 → 打开，或 `xattr -dr com.apple.quarantine <app 路径>`。
详见方案 D 的「装到 Mac 上」。

**Q：macOS 版打开是白屏？**
A：先确认服务器地址填对了（登录页可点「修改」），再确认这台 Mac 能 `curl` 到 `http://<服务器IP>:5180/api/health`。
仍不行请带上 `~/Library/Logs/DiagnosticReports` 里 `Shengdong*` 的崩溃日志提 issue——macOS 外壳尚未在真机验证过，白屏属于已知风险。

**Q：要上架 App Store 吗？**
A：需要付费开发者账号 + 审核，且本项目是学校内网服务，通常不走商店，TestFlight（iOS）或直接分发未签名包（macOS）就够了。
