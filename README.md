# 声动 · 初中英语听说训练系统

一套可以在**校园局域网内私有部署**的英语听说训练系统：教师在电脑或手机上建班、布置作业，学生在电脑或手机上完成听力、朗读与口语作答，服务端自动评分并生成学情分析。全程不依赖公网，也不上传学生录音。

- **7 个可分发端**：Windows 服务端 / 教师端 / 学生端、安卓学生端 / 教师端、macOS 学生端 / 教师端，另有 iOS 主屏幕版
- **11 种听说题型**、7 套内置试卷、175 道题，开箱即用
- **服务端统一评分**：关键词覆盖、文本相似度、流利度、完整度、发音多维度打分
- **学情闭环**：作业进度、逐题得分率、选择题正确率、成绩分布、学习报告与趋势
- 技术栈：.NET 10 + WPF + MaterialDesignInXaml + ASP.NET Core Minimal API + SQLite + 原生 WebView 外壳
- 界面支持**深色 / 浅色**一键切换，统一间距、圆角与柔和阴影，无渐变装饰

---

## 目录

- [分发矩阵](#分发矩阵)
- [功能](#功能)
- [题库与题型](#题库与题型)
- [快速开始](#快速开始)
- [手机端安装](#手机端安装)
- [macOS 安装](#macos-安装)
- [配置](#配置)
- [数据与备份](#数据与备份)
- [安全说明](#安全说明)
- [构建与发布](#构建与发布)
- [项目结构](#项目结构)
- [API 摘要](#api-摘要)
- [性能设计](#性能设计)
- [常见问题](#常见问题)
- [已知限制](#已知限制)
- [开发说明](#开发说明)

---

## 分发矩阵

| 使用方 | 平台 | 产物 | 入口 |
| --- | --- | --- | --- |
| 管理员 | Windows 10/11 x64 | `声动-服务端-1.0.0.exe` | 控制台 + `http://<IP>:5180` |
| 教师 | Windows 10/11 x64 | `声动-教师端-1.0.0.exe` | 桌面客户端 |
| 教师 | Android 7.0+ | `声动-教师端-1.0.0.apk` | `cn.shengdong.teacher` |
| 教师 | macOS 13.3+ | `声动-macOS教师端-1.0.0.zip` | `cn.shengdong.mac.teacher` |
| 学生 | Windows 10/11 x64 | `声动-学生端-1.0.0.exe` | 桌面客户端 |
| 学生 | Android 7.0+ | `声动-学生端-1.0.0.apk` | `cn.shengdong.app` |
| 学生 | iPhone / iPad | `声动-iOS学生端-1.0.0.zip` | Web Clip 描述文件 |
| 学生 | macOS 13.3+ | `声动-macOS学生端-1.0.0.zip` | `cn.shengdong.mac.student` |
| 全量 | Windows | `声动-完整安装包-1.0.0.exe` | 三端程序 + 两个 APK + iOS 包 |

> 学生端与教师端图标一致、名称不同，可以装在同一部手机 / 同一台 Mac 上互不覆盖；macOS 两端 Bundle ID 不同，同样是两个独立 app。
>
> iOS 的 `.zip` 里是描述文件与 Xcode 工程，**不是 IPA**；原因见[手机端安装](#手机端安装)。
>
> macOS 的两个 `.zip` 里是**未签名**的 `.app`，需要在 Mac（或 GitHub Actions）上编译；首次打开会被 Gatekeeper 拦一次，见[macOS 安装](#macos-安装)。

---

## 功能

### 教师端（Windows / 安卓 / macOS）

| 模块 | 能力 |
| --- | --- |
| 账号 | 手机号 + 密码登录；注册必须填写服务端配置的**教师邀请码** |
| 工作台 | 班级数、学生数、作业数、提交数，最近作业与班级一览 |
| 班级 | 创建班级、查看邀请码、学生名单、加入时间 |
| 题库 | 7 套试卷 / 175 题 / 11 题型，按试卷、题型、关键词筛选，右侧实时预览题干、选项、听力材料、参考答案；支持导入 JSON 题库 |
| 作业 | 按单题勾选组卷、设置截止时间；查看提交进度、逐题得分、完整答卷与参考答案 |
| 学情 | 每道题平均得分率、选择题正确率、班级成绩分布（0-59 / 60-69 / … / 90-100）与讲评建议 |
| 手机端 | 班级管理、学生名单、**整卷布置作业**、按题目查看学情 |

### 学生端（Windows / 安卓 / iOS / macOS）

| 模块 | 能力 |
| --- | --- |
| 账号 | 手机号 + 密码注册/登录；用班级邀请码加入班级 |
| 作业 | 待完成 / 已完成，截止时间提醒，在线作答并提交 |
| 专项练习 | 整套模拟卷、按题型突破、课文同步，自主练习并计入学习报告 |
| 错题本 | 自动收集作业与练习中的失分题，按题型筛选，查看参考答案与反馈 |
| 学习报告 | 总分、能力雷达图（听力/准确/流利/完整/发音）、最近 12 次得分率趋势、提交记录 |
| 作答体验 | 听力材料本地 TTS 播放，0.8× / 1.0× / 1.2× 三档语速；录音 + 语音识别，识别文本可修改；**断点续做**自动保存；无麦克风时可纯文本作答 |
| 反馈 | 提交后立即显示总分、逐题得分与评语 |

### 服务端

- ASP.NET Core Minimal API + SQLite（WAL），单文件部署，无外部依赖
- 班级、作业、提交、专项练习、题库、成绩全部落库
- **评分只在服务端进行**；学生端在提交前拿不到答案、关键词或范文
- PBKDF2-SHA256 密码哈希、32 字节随机会话令牌、Bearer 鉴权
- 登录节流：同一手机号 10 分钟内失败 5 次锁定 5 分钟；同一来源 IP 10 分钟内失败 30 次锁定 5 分钟（返回 `429`）
- 响应 Brotli / Gzip 压缩，可选直接绑定 PFX 证书启用 HTTPS
- 默认监听 `0.0.0.0:5180`，控制台自动打印本机与局域网地址

---

## 界面与主题

桌面端使用 **WPF + MaterialDesignInXaml 5.4**，自建一套语义化设计令牌：

| 项 | 取值 |
| --- | --- |
| 主色 | `#4A61EE`（浅色）/ `#7C8CFF`（深色，同色相提高明度） |
| 间距 | 4 / 8 / 12 / 16 / 20 / 24 / 28 |
| 圆角 | 卡片 12、输入与按钮 10、徽标 999 |
| 阴影 | 仅卡片与浮层，低透明度、无渐变 |
| 字体 | Microsoft YaHei UI |

- 所有窗口、对话框、答题页共用 `Theme.xaml` 中的组件样式；颜色只通过 `DynamicResource` 引用语义画刷，换肤时整页即时生效。
- 右上角月亮 / 太阳按钮切换明暗，系统标题栏同步切换；选择写入 `client-settings.json`，下次启动沿用。
- `Theme.Light.xaml` / `Theme.Dark.xaml` 只定义调色板，替换字典即可整体换肤；`ThemeService` 负责切换与持久化。
- 图标统一使用 MaterialDesign `PackIcon`（侧栏 20px、描边一套，开启 Ideal/Grayscale 渲染避免小尺寸发虚），不再混用系统字形。
- 手机底栏改用内联 SVG 描边图标（`stroke="currentColor"`），不再用 `▤ ▶ ✎ ◔` 这类字符。
- 顶部「服务器已连接」只保留状态点与文字，不再使用胶囊底色。

### 手机端与安卓

手机端网页与桌面端共用同一套语义令牌，深色取值为 `#0F1117` 底 / `#171B24` 卡片 / `#7C8CFF` 主色。

- 默认跟随系统（`prefers-color-scheme`），也可以在「我的 → 外观」里选 **跟随系统 / 浅色 / 深色**，选择存在 `localStorage`。
- 首屏在样式加载前用内联脚本定好明暗，深色下不会先闪一下白屏。
- 安卓原生外壳新增 `values-night`：启动背景、状态栏、导航栏与栏内图标随系统反色；同时关闭系统的强制深色，避免和网页的深色叠成两层。
- WebView 的 `prefers-color-scheme` 不跟随系统，所以外壳会把当前明暗通过 `?night=1|0` 带进页面；页面里再切换时通过 JS 桥 `applyTheme()` 反过来同步状态栏与导航栏。
- APK 只是 WebView 外壳，改配色**不需要重新安装 APK**，服务端更新后刷新即可。
- 手机端支持 `?tab=` 直达，例如 `/m/?tab=me`；`/m`、`/app`、`/ios` 的 302 会保留原始查询串，`?role=teacher` 不会丢。

## 试卷包与本地作答

题目不再随接口下发：服务端只给**试卷名称、题数、分值、大小和 SHA-256**，
学生点“开始作业”时才下载 zip，校验通过后解压到
`%LOCALAPPDATA%\Shengdong\papers\{试卷ID}\`，界面完全从本地 `paper.json` 渲染。

- `GET /api/papers` 只返回名称与统计；`GET /api/papers/{id}/package` 返回 zip。
- 包里是 `paper.json` + `assets/`（图片），**已剔除标准答案与解析**，本地拿不到答案。
- 校验和不匹配会拒绝解压；zip 条目做路径穿越检查。
- 识别结果改为**只读**：去掉文本编辑与“修改文本”入口，读错只能重录。
- 答题页左侧按分节导航，底部有播放/暂停、准备/作答倒计时、上一步/下一步/设置。

内置新卷 **长春中考考前冲刺1**（`CC 01`）：7 节 25 题 30 分，
情景反应 / 听句子选择图片 / 对话理解 / 短文理解 / 模仿朗读 / 篇章朗读 / 看图说话，
图片素材随包下发。

## 题库与题型

内置 **7 套试卷 / 175 道题**，每套都是完整的 7 个部分、25 道题、30 分：

| 试卷 | 题数 | 分值 | 题型数 |
| --- | --- | --- | --- |
| CC 01 · 长春中考考前冲刺 1 | 25 | 30 | 7 |
| MOCK 01 · 2026 中考英语听说全真模拟（一） | 25 | 30 | 7 |
| MOCK 02 · 2026 中考英语听说全真模拟（二） | 25 | 30 | 7 |
| MOCK 03 · 2026 中考英语听说全真模拟（三） | 25 | 30 | 7 |
| MOCK 04 · 中考英语听说新题型综合卷 | 25 | 30 | 7 |
| SYNC 7A U3 · 七年级上册 Unit 3 My Family | 25 | 30 | 7 |
| SYNC 8A U5 · 八年级上册 Unit 5 School Life | 25 | 30 | 7 |

每套试卷的 7 个部分（与中考听说机考一致）：

| 部分 | 题型 | 题数 | 分值 |
| --- | --- | --- | --- |
| 一 | 情景反应（reaction） | 5 | 5 |
| 二 | 听句子选择图片（picture） | 5 | 5 |
| 三 | 对话理解（dialogue） | 5 | 5 |
| 四 | 短文理解（passage） | 5 | 5 |
| 五 | 模仿朗读（imitate） | 3 | 3 |
| 六 | 篇章朗读（read） | 1 | 3 |
| 七 | 看图说话（describe） | 1 | 4 |

11 种题型：

| 代码 | 名称 | 作答方式 | 评分侧重 |
| --- | --- | --- | --- |
| `choice` | 听后选择 | 选选项 | 答案正确性 |
| `short` | 听后回答 | 录音/文本 | 关键词、句法完整 |
| `read` | 篇章朗读 | 朗读 | 文本覆盖、流利度、发音 |
| `situational` | 情景问答 | 录音/文本 | 关键词、情景契合 |
| `topic` | 话题表达 | 录音/文本 | 要点覆盖、篇幅、连贯 |
| `reaction` | 情景反应 | 选选项 | 答案正确性 |
| `picture` | 听句子选择图片 | 选图片 | 答案正确性 |
| `dialogue` | 对话理解 | 选选项 | 答案正确性 |
| `passage` | 短文理解 | 选选项 | 答案正确性 |
| `imitate` | 模仿朗读 | 朗读 | 文本覆盖、流利度、发音 |
| `describe` | 看图说话 | 录音/文本 | 要点覆盖、篇幅、连贯 |

扩展题库：编辑 `src/Shengdong.Server/Data/extra-papers.json` 后重新编译，或在教师端「题库 → 导入」上传同结构 JSON。服务端会用内容指纹判断是否需要重写数据库，重启不会重复导入。

---

## 快速开始

### 方式一：安装包部署（推荐）

1. 在服务器电脑上安装并启动 **声动-服务端**，控制台会显示：
   - 本机访问：`http://localhost:5180`
   - 局域网访问：`http://192.168.x.x:5180`
   - 教师注册邀请码（构建时写入，保存在安装目录 `Server\appsettings.json`）
2. 在教师电脑上安装 **声动-教师端**，服务器地址填 `http://localhost:5180`（或服务器局域网 IP），用邀请码注册教师账号。
3. 教师登录后创建班级，把**班级邀请码**发给学生。
4. 学生安装 **声动-学生端**（Windows 或安卓），注册后输入班级邀请码加入。
5. 教师在「作业管理」勾选题目、设置截止时间并发布；学生在「我的作业」里完成并提交。
6. 教师在「学情分析」查看逐题得分率与成绩分布。

安装包默认目录：

| 安装包 | 默认路径 |
| --- | --- |
| 服务端 | `%LOCALAPPDATA%\Programs\声动-服务端` |
| 教师端 | `%LOCALAPPDATA%\Programs\声动-教师端` |
| 学生端 | `%LOCALAPPDATA%\Programs\声动-学生端` |
| 完整包 | `%LOCALAPPDATA%\Programs\声动` |

支持静默安装：

```powershell
.\dist\声动-教师端-1.0.0.exe /S /D=C:\Schools\Shengdong\Teacher
```

### 方式二：源码运行

环境要求：Windows 10/11 x64、.NET SDK 10.0+。

```powershell
cd <项目目录>
dotnet build .\Shengdong.slnx
```

启动服务端（不配置邀请码时教师注册会被禁用）：

```powershell
$env:TeacherInviteCode = "SD-你的邀请码"
dotnet run --project .\src\Shengdong.Server
```

另开两个终端：

```powershell
dotnet run --project .\src\Shengdong.Teacher
dotnet run --project .\src\Shengdong.Student
```

健康检查：

```powershell
Invoke-RestMethod http://localhost:5180/api/health
# status ok  questions 50  users N
```

### 局域网使用

1. 服务器电脑放行入站 TCP `5180`（管理员 PowerShell）：

   ```powershell
   New-NetFirewallRule -DisplayName "声动服务端" -Direction Inbound -Protocol TCP -LocalPort 5180 -Action Allow
   ```

2. 其他设备把服务器地址改成 `http://<服务器IP>:5180`，不要用 `localhost`。
3. 确认所有设备在同一网段；部分学校 Wi-Fi 开启了「AP 隔离」，会导致设备间无法互访，需要网络管理员放行。

---

## 手机端安装

### 安卓（学生端 / 教师端）

- 手机浏览器打开 `http://<服务器IP>:5180/app`，下载对应 APK；或直接把 `dist` 里的 APK 发给用户。
- 首次安装需允许「安装未知应用」；两个 App 包名不同，可同时安装。
- 首次打开填写服务器地址（如 `http://192.168.1.10:5180`），测通后进入登录页。
- APK 是原生 WebView 外壳，界面由服务端下发：**改手机端网页不需要重新装 APK**。
- 朗读与语音识别走系统 TTS / SpeechRecognizer，比浏览器内更稳定。

批量预置服务器地址：

```powershell
adb shell am start -n cn.shengdong.app/cn.shengdong.app.MainActivity -e server http://192.168.1.10:5180
adb shell am start -n cn.shengdong.teacher/cn.shengdong.app.MainActivity -e server http://192.168.1.10:5180
```

> 教师端的 manifest 包名是 `cn.shengdong.teacher`，但 Activity 类仍在 `cn.shengdong.app` 下，所以组件名必须写成 `cn.shengdong.teacher/cn.shengdong.app.MainActivity`，不能用 `.MainActivity` 简写。

### iPhone / iPad（Web Clip，推荐）

用 Safari 打开 `http://<服务器IP>:5180/ios`：

1. 点「安装到主屏幕」→ 允许下载描述文件；
2. 设置 → 已下载描述文件 → 安装；
3. 主屏幕出现「声动」图标，点开即全屏运行，没有 Safari 地址栏。

说明：

- 描述文件由服务端按当前访问地址实时生成，图标 512px 内嵌，**换 IP 不用重新出文件**。
- 提示「未签名」属正常，不修改系统设置，随时可删除。
- 微信内置浏览器会拦截描述文件，需点右上角「在浏览器打开」。
- **系统要求 iOS 16.4 及以上**：练习要靠 `DecompressionStream` 解压试卷包，iOS 16.4 才引入这个 API，更低的版本打不开。
- 离线分发包 `dist/声动-iOS学生端-1.0.0.zip` 内含可编辑地址的 `.mobileconfig`、安装说明和完整 Xcode 工程。

### 原生 IPA（需要 macOS）

Windows 无法编译或签名 iOS 二进制。工程已备好，二选一：

```bash
# 本机 Mac
cd ios
brew install xcodegen
xcodegen generate
open Shengdong.xcodeproj     # 配好 Team 后 Archive
```

或推送到 GitHub，用 `.github/workflows/ios-ipa.yml` 产出**未签名 IPA**，再用 Sideloadly / 爱思助手自签安装。细节见 `ios/README.md`。

---

## macOS 安装

macOS 端分**学生端**与**教师端**两个独立 app，和 iOS 共用同一份 Swift 外壳源码（`ios/Shared/` + `ios/MacApp/`），
角色由各自 `Info.plist` 的 `SDRole` 决定：学生端固定加载 `/m/?role=student`，教师端固定加载 `/m/?role=teacher`。
两个 Bundle ID 不同（`cn.shengdong.mac.student` / `cn.shengdong.mac.teacher`），可以同时装在同一台 Mac 上。

> **系统要求：macOS 13.3（Ventura）及以上。**
> 和 iOS 16.4 同源：WKWebView 要 Safari 16.4+ 才有 `DecompressionStream`，macOS 侧这个版本随 13.3 提供。

构建（需要一台 Mac，或走 GitHub Actions）：

```bash
# 一条命令：编译两个 app 并打成两个未签名 zip
cd ios
./build-mac.sh
# ios/dist/ShengdongMacStudent-1.0.0-unsigned.zip
# ios/dist/ShengdongMacTeacher-1.0.0-unsigned.zip
```

> 两个 `.sh` 在仓库里已记为 100755，且 `.gitattributes` 对 `*.sh` 强制 LF，
> Mac 上 clone 后可直接 `./build-mac.sh`；只有 Windows 上 clone 时才需要用 `bash build-mac.sh`。

没有 Mac 就用 `.github/workflows/macos-build.yml`（Actions 里叫 **Build macOS**）：
Run workflow → 下载 Artifacts 里的 `shengdong-macos`。该 workflow 里还有个允许失败的 `smoke` job，
会起服务端、打开学生端并截图留档（`macos-smoke`），失败不代表 app 坏了。

再把 `.app` 打成带中文安装说明的分发包（`dist/声动-macOS学生端-1.0.0.zip` / `dist/声动-macOS教师端-1.0.0.zip`）：

```powershell
python .\scripts\build-macos-kit.py
```

装到 Mac 上：

1. 解压 zip，把 `ShengdongMacStudent.app` / `ShengdongMacTeacher.app` 拖进「应用程序」。
2. **首次打开会被 Gatekeeper 拦一次**（提示「Apple 无法检查…」），这是未签名应用的正常现象，不是文件损坏：
   - 最简单：在 app 上**右键 → 打开**，弹窗里再点一次「打开」，只需做一次；
   - 或命令行去掉隔离标记：

     ```bash
     xattr -dr com.apple.quarantine /Applications/ShengdongMacStudent.app
     ```

   - 或「系统设置 → 隐私与安全性 → 仍要打开」。
3. 启动后填服务器地址（如 `http://192.168.1.10:5180`，不要填 `localhost`）。
4. 做朗读题时按提示允许**麦克风**与**语音识别**；不允许也能纯文本作答。

> 要给全班批量部署，请先用学校的 Apple Developer 证书签名并公证，否则每台机器都得手动放行一次。
>
> macOS 端是这一轮新增的，目前**只在构建层面验证过，还没有在真实 Mac 上验证运行效果**；如遇白屏请按
> `ios/README.md` 的排查步骤带上崩溃日志反馈。细节见 `ios/README.md` 的「方案 D」。

---

## 配置

服务端配置：`src/Shengdong.Server/appsettings.json`（发布后位于程序目录）。

```json
{
  "Urls": "http://0.0.0.0:5180",
  "TeacherInviteCode": "",
  "HttpsCertificate": "",
  "HttpsCertificatePassword": "",
  "DatabasePath": "data/shengdong.db"
}
```

| 配置项 | 说明 |
| --- | --- |
| `Urls` | 监听地址；改成 `https://0.0.0.0:5443` 并配置证书即可启用 HTTPS |
| `TeacherInviteCode` | 教师注册邀请码；**为空时教师注册直接 403** |
| `HttpsCertificate` | PFX 证书路径，相对路径基于程序目录 |
| `HttpsCertificatePassword` | PFX 密码 |
| `DatabasePath` | SQLite 路径，相对路径基于程序目录 |

也可以用环境变量覆盖，适合容器或临时调试：

```powershell
$env:TeacherInviteCode = "SD-你的邀请码"
$env:Urls = "https://0.0.0.0:5443"
$env:HttpsCertificate = "certs/school.pfx"
$env:HttpsCertificatePassword = "证书密码"
dotnet run --project .\src\Shengdong.Server
```

客户端配置（服务器地址、登录令牌、语速）保存在 `%LOCALAPPDATA%\Shengdong\client-settings.json`，令牌经 DPAPI 加密，换机复制无效。

---

## 数据与备份

| 数据 | 位置 | 说明 |
| --- | --- | --- |
| 主数据库 | `Server\data\shengdong.db`（+ `-wal` / `-shm`） | 账号、班级、作业、提交、练习记录 |
| 题库 | 编译进服务端程序集 | 首次启动自动写入，之后按指纹跳过 |
| 答题草稿 | `%LOCALAPPDATA%\Shengdong\drafts` | 本机，提交后自动清理 |
| 录音 | 客户端临时目录 | **不上传**，只提交识别文本、时长与音量 |
| 教师邀请码 | 安装包构建时写入 `.installer-invite` 与 `appsettings.json` | 重装前请记录 |

备份建议：

```powershell
# 1. 停止服务端（Ctrl+C）
# 2. 复制整个 data 目录（包含 -wal / -shm）
Copy-Item .\Server\data .\backup\data-20261130 -Recurse
```

删除数据库后重启会重建空库并写入 175 道内置题；已有账号与作业会丢失，操作前务必备份。

---

## 安全说明

- **教师注册**必须提供服务端配置的邀请码，客户端不预填、不内置默认值；邀请码在控制台日志里只显示首尾各 2 位（如 `SD*****WY`）。
- **登录节流**：同一手机号 10 分钟内失败 5 次 → 锁定 5 分钟；同一来源 IP 10 分钟内失败 30 次 → 锁定 5 分钟，均返回 `429`。IP 阈值放得宽一些，是因为校园里整班学生往往共用一个出口 IP。
- **密码**：PBKDF2-SHA256，随机 salt，迭代次数写在哈希串里，便于以后升级。
- **会话**：32 字节随机令牌，存库并设过期时间；退出登录即删除。
- **本机令牌**：Windows 客户端用 DPAPI（当前用户）加密，复制配置文件到其他电脑不可用。
- **答案隔离**：学生端拿到的题目 DTO 不含 `AnswerIndex`、`Keywords`、`SampleAnswer`。
- **试卷包**：试卷 ID 走白名单校验（只允许字母、数字、点、下划线、短横线），打包路径统一归一化后比对根目录，防止以试卷 ID 构造 `..` 写出到数据目录之外。
- **响应头**：统一回 `X-Content-Type-Options: nosniff`、`X-Frame-Options: SAMEORIGIN`、`Referrer-Policy: no-referrer`，以及只放行麦克风的 `Permissions-Policy`；内容安全策略限制脚本与连接只走同源。局域网 HTTP 部署，因此**不发 HSTS**。
- **健康探针**：`/api/health` 只回 `status` 与服务器时间，不再暴露题库规模与用户数量。
- **传输**：默认 HTTP，适合可信局域网；公网或跨网段部署请启用 HTTPS 或在前置反向代理终止 TLS。
- **角色隔离**：学生 / 教师接口分别鉴权，越权访问返回 `403`。

---

## 构建与发布

### 编译

```powershell
dotnet build .\Shengdong.slnx -c Release
```

### 发布 Windows 三端

```powershell
.\scripts\publish.ps1                    # 框架依赖，体积小
.\scripts\publish.ps1 -SelfContained     # 自包含，目标机免装运行时
```

脚本会发布到 `publish\Server|Teacher|Student`，并生成三个 `启动*.cmd`。发布启用 **ReadyToRun**，冷启动更快；只保留 `win-x64` 原生库，目录体积约为全平台的三分之一。

手动发布示例：

```powershell
dotnet publish .\src\Shengdong.Server -c Release -r win-x64 --self-contained false `
    -p:PublishReadyToRun=true -o .\publish\Server
```

### 生成 Windows 安装包

```powershell
.\scripts\build-installer.ps1                       # 四个都出
.\scripts\build-installer.ps1 -Role teacher          # 只出教师端
.\scripts\build-installer.ps1 -Role server,student
.\scripts\build-installer.ps1 -VersionName 1.0.1 -InviteCode SD-ABC123
```

产物在 `dist\`：服务端 / 教师端 / 学生端 / 完整包。安装器是单文件自解压程序，内置 payload、写 `role.txt`、按端创建快捷方式；完整包额外带两个 APK 与 iOS 包。邀请码首次生成后保存在根目录 `.installer-invite`，后续构建沿用。

> 安装后的程序是框架依赖版本：目标电脑需要 **.NET 10 Desktop Runtime**（客户端）与 **ASP.NET Core Runtime 10**（服务端）。要完全离线，先 `publish.ps1 -SelfContained` 再打包 payload。

### 构建安卓 APK

不依赖 Gradle，直接调用 Android SDK 的 `aapt2 / javac / d8 / zipalign / apksigner`。

一次性准备（约 1 GB 磁盘）：

```powershell
$sdk = "$env:LOCALAPPDATA\Android\sdk"
sdkmanager --sdk_root=$sdk "platforms;android-34" "build-tools;35.0.0"
```

构建：

```powershell
.\scripts\build-apk.ps1                        # 学生端 + 教师端
.\scripts\build-apk.ps1 -Flavor student        # 只出学生端
.\scripts\build-apk.ps1 -Flavor teacher        # 只出教师端
.\scripts\build-apk.ps1 -VersionName 1.0.1 -VersionCode 2
```

| 项 | 学生端 | 教师端 |
| --- | --- | --- |
| 包名 | `cn.shengdong.app` | `cn.shengdong.teacher` |
| 名称 | 声动学生 | 声动教师 |
| 网页入口 | `/m/?role=student` | `/m/?role=teacher` |
| 输出 | `dist\声动-学生端-<版本>.apk` | `dist\声动-教师端-<版本>.apk` |

- 构建后自动同步到 `wwwroot/app/shengdong-student.apk` 与 `shengdong-teacher.apk`，供下载页使用。
- 签名证书在 `android/keystore/shengdong.jks`（storepass / keypass：`shengdong2026`，仅用于校内测试分发，正式发布请替换为自己的证书）。**升级必须沿用同一证书**，否则无法覆盖安装。
- minSdk 24（Android 7.0），targetSdk 34，单包约 50 KB。
- `aapt2` 无法处理中文路径，脚本会自动在 ASCII 临时目录构建后再复制回来。

### 生成 iOS 分发包

```powershell
python .\scripts\build-ios-kit.py
# dist\声动-iOS学生端-1.0.0.zip
```

内含 `声动-学生端.mobileconfig`、`安装说明.txt`、`ios-src/`（完整 Xcode 工程 + GitHub Actions 工作流）。

`ios-src/` 会带上整个 `ios/` 目录：iOS 的 `Shengdong/`、两端共用的 `Shared/`、macOS 的 `MacApp/`，
以及 `build-ipa.sh` / `build-mac.sh` 与两个 workflow，拿到包的人在 Mac 上（或 GitHub Actions 里）可以直接出 IPA 和 macOS app。

### 生成 macOS 分发包

```powershell
python .\scripts\build-macos-kit.py
# dist\声动-macOS学生端-1.0.0.zip
# dist\声动-macOS教师端-1.0.0.zip
```

**前提**：`ios/build/Build/Products/Release/` 里已经有编译好的 `ShengdongMacStudent.app` / `ShengdongMacTeacher.app`。
Windows 上编不出来，需要先在 Mac 上跑 `ios/build-mac.sh`，或从 GitHub Actions 的 `shengdong-macos` 产物里解压出来。
`.app` 不存在时脚本会打印中文提示并退出（非 0 返回码），不会产出空包。

每个 zip 内含 `<App>.app` 与 `安装说明.txt`（Gatekeeper 放行步骤、服务器地址填法、麦克风授权、需要 macOS 13.3+）。

### 图标

```powershell
python .\scripts\make-icons.py
```

从 `assets/app-1024.png` 一次生成：Windows `.ico`（16/24/32/48/64/128/256）、登录页 256px 图、安卓 mdpi~xxxhdpi、PWA 192/256/512/1024、iOS AppIcon、macOS AppIcon（`ios/MacApp/Assets.xcassets/AppIcon.appiconset/` 下 10 个尺寸，两个 target 共用）。
所有端共用同一张源图，换图标只需替换 `assets/app-1024.png` 后重跑，并重新构建 APK 与安装包。
macOS 那部分只在 `ios/MacApp/` 已存在时生成，目录还没建时会跳过并打印提示。

### 一次完整发布

```powershell
dotnet build .\Shengdong.slnx -c Release
python .\scripts\make-icons.py
.\scripts\build-apk.ps1
python .\scripts\build-ios-kit.py
.\scripts\build-installer.ps1
```

macOS 两个 app 只能在 Mac 或 GitHub Actions 上编译，之后回到 Windows 再跑：

```powershell
python .\scripts\build-macos-kit.py
```

---

## 项目结构

```text
Shengdong.slnx                    解决方案
Directory.Build.props             共享编译属性（可空引用、隐式 using）
README.md
assets/
  app-1024.png                    图标源图
  app-256.png / app.ico           窗口 Logo / Windows 图标
android/
  app/src/main/                   安卓 WebView 外壳（Java，无 Gradle）
  keystore/shengdong.jks          APK 签名证书（不入库）
ios/
  project.yml                     XcodeGen 工程描述（iOS + macOS 共 3 个 target）
  Shengdong/                      iOS 外壳：WKWebView + 语音桥
  Shared/                         iOS 与 macOS 共用的外壳逻辑与 JS 桥
  MacApp/                         macOS 外壳（学生端 / 教师端，SDRole 区分）
  build-ipa.sh                    在 macOS 上产出未签名 IPA
  build-mac.sh                    在 macOS 上产出两个未签名 macOS zip
.github/workflows/ios-ipa.yml     云端构建未签名 IPA
.github/workflows/macos-build.yml 云端构建两个 macOS app（含可失败的 GUI 冒烟）
scripts/
  publish.ps1                     发布 Windows 三端
  build-installer.ps1             生成四个安装包
  build-apk.ps1                   构建两个 APK
  build-ios-kit.py                生成 iOS 离线包
  build-macos-kit.py              打包 macOS 学生端 / 教师端 zip
  make-icons.py                   生成全端图标
src/
  Shengdong.Server/               ASP.NET Core 服务端
    Data/papers.json              内置模拟卷（嵌入资源）
    Data/extra-papers.json        新题型与课文同步题库
    wwwroot/m/                    手机端 PWA（学生 / 教师模式）
    wwwroot/app/                  下载页与 APK
    wwwroot/media/                图片题与看图说话插图
  Shengdong.Teacher/              WPF 教师端
  Shengdong.Student/              WPF 学生端
  Shengdong.Setup/                Windows 自解压安装器
  Shengdong.Shared/               DTO、题目模型、评分引擎
  Shengdong.Client/               共享 API、音频、主题、图表控件
    Ui/Theme.xaml                 设计系统与控件样式
    Ui/Theme.Light.xaml           浅色调色板
    Ui/Theme.Dark.xaml            深色调色板
    Ui/ThemeService.cs            换肤与持久化
    Ui/WindowTheme.cs             系统标题栏深色适配
dist/                             发布产物（安装包 / APK / iOS 包 / macOS 包）
```

> 两个 WPF 客户端通过链接源码的方式，把 `Shengdong.Shared` 与 `Shengdong.Client` 编译进自身程序集，发布后每个客户端只有一个自定义 DLL。

---

## API 摘要

除 `/api/health` 外，其余接口都需要 `Authorization: Bearer <token>`。角色不符返回 `403`。

| 方法 | 路径 | 角色 | 说明 |
| --- | --- | --- | --- |
| GET | `/api/health` | 公开 | 健康检查（题目数、用户数） |
| POST | `/api/auth/register` | 公开 | 注册学生/教师（教师需邀请码） |
| POST | `/api/auth/login` | 公开 | 登录 |
| POST | `/api/auth/logout` | 登录 | 退出并销毁会话 |
| GET | `/api/me` | 登录 | 当前用户 |
| GET | `/api/questions` | 教师 | 题库全量 |
| POST | `/api/questions/import` | 教师 | 导入 JSON 题库 |
| GET / POST | `/api/classes` | 登录 / 教师 | 班级列表（教师看自己创建的、学生看已加入的）/ 创建班级 |
| POST | `/api/classes/join` | 学生 | 用班级邀请码加入 |
| GET | `/api/classes/{id}/students` | 教师 | 班级学生名单 |
| GET / POST | `/api/homework` | 登录 | 作业列表 / 布置作业 |
| GET | `/api/homework/{id}` | 登录 | 作业详情与题目（学生版不含答案） |
| POST | `/api/homework/{id}/submit` | 学生 | 提交作业并评分 |
| GET | `/api/homework/{id}/submissions` | 教师 | 提交列表 |
| GET | `/api/homework/{id}/analysis` | 教师 | 学情分析 |
| GET | `/api/submissions/{id}` | 登录 | 提交详情 |
| GET | `/api/student/report` | 学生 | 学习报告（作业 + 练习） |
| GET | `/api/student/mistakes` | 学生 | 错题本 |
| GET | `/api/practice/catalog` | 学生 | 专项练习目录 |
| POST | `/api/practice/start` | 学生 | 开始练习（整卷 / 按题型） |
| POST | `/api/practice/submit` | 学生 | 提交练习并评分 |

---

## 性能设计

针对「打开慢、等太久」做过一轮实测与优化，结论和措施都记录在这里：

- **SQLite 不是瓶颈**：同一 keep-alive 连接下核心接口中位 **0.4–0.5 ms**；新建 TCP 连接的 ~15 ms 是 Windows 回环握手开销，与查询无关。
- **题库指纹**：`app_meta` 表记录题库内容 SHA-256，内容未变时跳过 50 次 upsert，服务端启动从 ~1.3 s 降到 **267 ms**。
- **写入调优**：WAL + `synchronous=NORMAL` + `cache_size=16MB` + `temp_store=MEMORY`，启动执行 `PRAGMA optimize`。
- **索引**：`homework(teacher_id)`、`submissions(student_id, submitted_at)`、`practice_records(student_id, submitted_at)`、`questions(paper_id)`。
- **发布优化**：三端启用 `PublishReadyToRun`，教师端冷启动中位从 658 ms 降到 **562 ms**。
- **客户端**：启动后台预热连接；连接超时 5 s、请求超时 12 s，服务器未启动时快速报错而不是干等 30 s。
- **传输**：Brotli/Gzip 压缩题库与学情 JSON。

---

## 常见问题

**Q：教师注册提示「教师邀请码不正确」/ 403**
服务端没配置邀请码。安装包会写入邀请码，可在 `Server\appsettings.json` 查看；源码运行需设置 `$env:TeacherInviteCode`。

**Q：教师端登录提示「该手机号不是教师账号」**
账号角色不符。学生、教师账号不能混用，学生请用学生端登录。

**Q：手机连不上服务器**
① 确认手机与电脑同一 Wi-Fi；② 地址填电脑的**局域网 IP**，不是 `localhost`；③ 放行防火墙 TCP 5180；④ 部分校园 Wi-Fi 开启 AP 隔离，需要管理员放行。

**Q：APK 安装提示「解析包出现问题」**
确认系统为 Android 7.0 以上，且下载完整（约 50 KB）。部分手机需在「设置 → 安全 → 安装未知应用」中允许浏览器安装。

**Q：iPhone 提示描述文件「未签名」**
Web Clip 描述文件本来就不走 App Store 签名，属正常提示，安装后即可用，随时可删。

**Q：Mac 提示「Apple 无法检查 App 是否包含恶意软件」**
macOS 两个 app 是未签名分发包。在 app 上**右键 → 打开**，弹窗里再点「打开」即可，只需一次；也可执行 `xattr -dr com.apple.quarantine /Applications/ShengdongMacStudent.app`。要批量部署请先自行签名并公证。

**Q：Mac 上打开是白屏**
先确认系统为 macOS 13.3+；再检查登录页填的是**局域网 IP**（不要 `localhost`）；服务端是否已放行 5180。仍不行请附上 `~/Library/Logs/DiagnosticReports` 里以 `Shengdong` 开头的崩溃日志反馈。

**Q：Windows 提示「应用程序控制策略已阻止此文件」**
Windows 11 智能应用控制拦截了未签名程序。开发机可在「Windows 安全中心 → 应用和浏览器控制 → 智能应用控制」关闭后重启；正式分发建议使用代码签名证书。

**Q：5180 端口被占用**
`netstat -ano | findstr :5180` 找到 PID，结束进程，或改 `appsettings.json` 的 `Urls` 后重启。

**Q：忘记教师邀请码**
安装版看 `Server\appsettings.json` 或根目录 `.installer-invite`；源码版看启动时的环境变量。

**Q：换服务器 IP 后手机端要重装吗**
不用。桌面端与 APK 都可在登录页修改服务器地址；iOS 描述文件重新访问 `/ios` 安装即可。

---

## 已知限制

- 家长端已下线，当前只保留学生端与教师端。
- 手机号仅作为账号标识，未接入短信验证码。
- 语音识别依赖 Windows 已安装的英语识别组件；不可用时使用文本兜底。
- 专项练习暂不支持自定义组卷与错题一键重练，题目来自内置题库。
- 课文同步目前内置两个示例单元，可继续扩展 `extra-papers.json`。
- 安卓是 WebView 外壳，界面由服务端下发，**离线不可用**；首次使用需填写服务器地址。
- iOS 默认用 Web Clip（无离线能力）；原生 IPA 需 macOS + Xcode 编译签名。
- APK 使用本地自签名证书，部分手机管家会提示「未知来源应用」。
- macOS 端两个 app 是**未签名**分发包，首次打开会被 Gatekeeper 拦一次；且**尚未在真实 Mac 上验证运行效果**。
- **Windows 桌面端（WPF）仅支持 Windows 10/11 x64，暂不支持 Linux。**
  macOS 平台请用独立的 `声动-macOS学生端` / `声动-macOS教师端`（WKWebView 外壳），它不是 Windows 版的移植。
- 服务端默认 HTTP，正式环境请配置 HTTPS 或反向代理。

---

## 开发说明

| 关注点 | 位置 |
| --- | --- |
| 接口与鉴权 | `Shengdong.Server/ApiEndpoints.cs`、`AuthFilters.cs` |
| 数据访问 | `Shengdong.Server/DataStore.*.cs`（练习与学情在 `DataStore.Practice.cs`） |
| 登录节流 | `Shengdong.Server/LoginThrottle.cs` |
| 评分引擎 | `Shengdong.Shared/ScoringEngine.cs` |
| 题型定义 | `Shengdong.Shared/Question.cs`（`QuestionTypes`） |
| 客户端 API | `Shengdong.Client/ApiClient.cs` |
| 主题与控件 | `Shengdong.Client/Ui/`（`Theme.xaml`、`Theme.Light/Dark.xaml`、`ThemeService`、`RadarChart`、`TrendChart`、`ResultView`） |
| 令牌加密 / 草稿 | `Shengdong.Client/Security/DpapiProtector.cs`、`AnswerDraftStore.cs` |
| 安卓外壳 | `android/app/src/main/java/cn/shengdong/app/`（`MainActivity`、`SetupActivity`、`Flavor`） |
| iOS 外壳 | `ios/Shengdong/`（`MainViewController`、`SpeechBridge`） |
| macOS 外壳 | `ios/Shared/`（`AppRole`、`JSBridge`、`ServerStore`）+ `ios/MacApp/`（两个 target 共用的窗口与 WKWebView） |
| 手机网页 | `Shengdong.Server/wwwroot/m/`（`app.js` 内 `IS_TEACHER` 分支） |

调试技巧：

```powershell
# 只跑服务端并指定端口与数据库
$env:Urls = "http://127.0.0.1:5181"
$env:DatabasePath = "$env:TEMP\sd-dev.db"
dotnet run --project .\src\Shengdong.Server
```

手机网页在浏览器里可直接用 `?role=teacher` / `?role=student` 切换模式，便于不装 APK 调试。

---

## 许可

本项目为学校内部教学使用而开发，未附开源许可证，默认保留所有权利。如需对外分发或二次开发，请先联系作者。
