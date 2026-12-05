"""把已构建的 macOS 学生端 / 教师端 .app 打成中文分发包（纯标准库）。

与 build-ios-kit.py 的分工：
  build-ios-kit.py  在 Windows 上也能出 iOS 描述文件包，.app 需要另外在 Mac 上编译；
  本脚本            只负责把 Mac（或 GitHub Actions）编译好的 .app 收进 zip，
                    附一份中文安装说明，方便直接发给老师 / 学生。

默认从 ios/build/Build/Products/Release/ 读取：
  ShengdongMacStudent.app -> dist/声动-macOS学生端-1.0.0.zip
  ShengdongMacTeacher.app -> dist/声动-macOS教师端-1.0.0.zip
每个 zip 内是 <App>.app + 安装说明.txt。

用法：
  python scripts/build-macos-kit.py
  python scripts/build-macos-kit.py -i ios/build/Build/Products/Release -o dist -v 1.0.1
"""

import argparse
import stat
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_INPUT = ROOT / "ios" / "build" / "Build" / "Products" / "Release"

# 两个 app 除了名字与角色，安装说明的步骤完全一致，所以正文用同一份模板。
APPS = (
    {
        "app": "ShengdongMacStudent.app",
        "bundle": "cn.shengdong.mac.student",
        "name": "声动学生端",
        "pack": "声动-macOS学生端",
        "role": "student",
        "purpose": "做作业、专项练习、错题本、学习报告",
    },
    {
        "app": "ShengdongMacTeacher.app",
        "bundle": "cn.shengdong.mac.teacher",
        "name": "声动教师端",
        "pack": "声动-macOS教师端",
        "role": "teacher",
        "purpose": "建班级、布置作业、看学情分析",
    },
)

README = """{name} {version}（macOS）
========================================

本包内容
  {app}/         应用本体，拖进「应用程序」即可
  安装说明.txt   本文件

【用途】
  {purpose}。界面是服务端下发的网页，改网页不用重装本应用。

【系统要求】
  macOS 13.3（Ventura）及以上。
  再低的版本里 WKWebView 还没有 DecompressionStream，打开试卷包会直接报错，别装。

【安装步骤】
  1. 双击 zip 解压，把 {app} 拖到左边的「应用程序」文件夹
  2. 双击打开。如果弹出「无法打开，因为 Apple 无法检查其是否包含恶意软件」，
     这是**未签名应用的正常拦截，不是文件损坏**，按下面任一方式放行：
       a) 在 app 上按住 Control 点（或右键）→ 选择「打开」→ 弹窗里再点一次「打开」
          只需做一次，之后双击就行
       b) 打开「终端」，执行：
            xattr -dr com.apple.quarantine /Applications/{app}
          如果还没拖进应用程序，把路径换成解压出来的位置
       c) 系统设置 → 隐私与安全性 → 拉到底 → 点「仍要打开」
  3. 需要给全班批量部署时，逐台放行太麻烦：让管理员用学校 Apple Developer 证书
     重新签名并公证后再分发。

【第一次启动】
  1. 应用会要求填写服务器地址，填 http://服务器IP:5180
     例如 http://192.168.1.10:5180
     【注意】不要填 localhost 或 127.0.0.1 —— 那指的是学生自己这台 Mac
  2. 用手机号注册 / 登录（教师需要服务端配置的邀请码）
  3. 学生用班级邀请码加入班级；教师登录后即可建班、布置作业
  4. 本应用固定以「{role_zh}」身份进入，登录后不会串角色

【麦克风与语音识别授权】
  做朗读、口语题时系统会弹两次授权：
    · 麦克风：录下你的英语朗读（录音**不上传**，只提交识别文本、时长与音量）
    · 语音识别：把朗读转成文字，用于评分
  第一次一定要点「允许」。误点了「不允许」的话：
    系统设置 → 隐私与安全性 → 麦克风 / 语音识别 → 勾上 {name}
  没麦克风或不想授权也可以，答题页支持纯文本作答（得分口径会注明）。

【网络】
  · 只支持局域网 HTTP（和校园部署一致），不需要也不支持公网直连
  · 先确认这台 Mac 能打开 http://服务器IP:5180/api/health
  · 连不上依次检查：同一网段 → 服务器防火墙放行 TCP 5180 → 校园 Wi-Fi 是否开了 AP 隔离

【常见问题】
  Q: 双击没反应 / 一闪就退
  A: 多半是被 Gatekeeper 拦了，严格按上面第 2 步做一次；仍不行请把
     ~/Library/Logs/DiagnosticReports 里 Shengdong* 的崩溃日志发回来。

  Q: 打开后是白屏
  A: 先点登录页的「修改」确认服务器地址正确，再用浏览器访问
     http://服务器IP:5180/api/health 看服务端是否活着。macOS 外壳是本轮新增的，
     还没在真实 Mac 上验证过运行效果，白屏属于尚未验证的风险点。

  Q: 换服务器 IP 要重装吗
  A: 不用，登录页点「修改」改地址即可。界面是服务端下发的网页，
     服务端更新后重启应用就会用上新界面。

【卸载】
  把 {app} 从「应用程序」拖到废纸篓即可。服务器地址存在
  ~/Library/Preferences/{bundle}.plist，想彻底清干净可以一并删掉。
"""

MISSING = """没有找到编译产物：{path}

macOS 的 .app 只能用 Xcode 编译，本机是 Windows，没法直接产出。
请先在 Mac 上构建，或让 GitHub Actions 代劳，二选一：

  方式一（有 Mac）：
      cd ios && ./build-mac.sh
      两个 app 会出现在 ios/build/Build/Products/Release/

  方式二（没有 Mac）：
      1. 把仓库推到 GitHub
      2. Actions → Build macOS → Run workflow
      3. 下载产物 shengdong-macos，解压出两个 zip
      4. 把它们放进 dist/ 直接用，或者解压后把 .app 拷到
         ios/build/Build/Products/Release/ 再跑本脚本

构建命令就是 ios/build-mac.sh / .github/workflows/macos-build.yml 里那一套，
关闭签名的 xcodebuild build。详见 ios/README.md 的「方案 D」。
"""


def _zipinfo(name, mode, is_dir=False, is_link=False):
    """造一条「Unix 风格」的 zip 条目。

    这里必须显式设 create_system = 3（Unix）。Python 在 Windows 上默认写 0（MS-DOS），
    而 macOS 的 unzip / ditto 看到 MS-DOS 条目时会忽略权限位，统一给 644——
    那样 app 的主可执行文件就没有 x 位，双击直接「已损坏」，等于打了个废包。
    """
    info = zipfile.ZipInfo(name)
    info.create_system = 3
    if is_dir:
        info.external_attr = ((stat.S_IFDIR | mode) << 16) | 0x10
        info.compress_type = zipfile.ZIP_STORED
    elif is_link:
        info.external_attr = (stat.S_IFLNK | mode) << 16
        info.compress_type = zipfile.ZIP_STORED
    else:
        info.external_attr = (stat.S_IFREG | mode) << 16
        info.compress_type = zipfile.ZIP_DEFLATED
        # 走 zf.open() 流式写时，压缩级别取自 ZipInfo 自己的 _compresslevel
        # （ZipFile 构造函数上的那个只对 writestr 生效），不设就是 zlib 默认档。
        if hasattr(info, "_compresslevel"):
            info._compresslevel = 9
    return info


def _write_file(zf, path, arcname, mode):
    info = _zipinfo(arcname, mode)
    # 用 zf.open 流式写入，避免把几十 MB 的二进制整个读进内存。
    with zf.open(info, "w") as dst, open(path, "rb") as src:
        while True:
            chunk = src.read(1 << 20)
            if not chunk:
                break
            dst.write(chunk)


def add_tree(zf, base, prefix):
    """把 base 目录整个写进 zip，保留可执行位与符号链接。

    Python 的 ZipFile.write 默认会跟符号链接走（把目标内容复制一份），
    而 .app 里可能带 Frameworks 的相对链接，那样解压后结构就坏了；
    所以这里自己判断 is_symlink，链接就写成 S_IFLNK 条目（unzip / ditto 都认）。
    """
    base = Path(base)
    # 顶层 <App>.app/ 自己也要有一条目，否则有的解压工具不会建这个目录。
    zf.writestr(_zipinfo(f"{prefix}/", 0o755, is_dir=True), b"")
    for path in sorted(base.rglob("*")):
        rel = path.relative_to(base).as_posix()
        arcname = f"{prefix}/{rel}"
        if path.is_symlink():
            zf.writestr(_zipinfo(arcname, 0o755, is_link=True), path.readlink().as_posix())
        elif path.is_dir():
            zf.writestr(_zipinfo(f"{arcname}/", 0o755, is_dir=True), b"")
        else:
            # 常规文件：沿用源文件的权限位。
            # Windows 文件系统只有「只读 / 可写」两态，读出来是 666 / 444，
            # 既没有 x 位也带个奇怪的 group/other 可写；统一归一到 644 / 755。
            mode = stat.S_IMODE(path.stat().st_mode)
            # Contents/MacOS/ 与 Contents/Frameworks/ 下放的是主程序、dylib 与
            # 嵌套 framework 的二进制，都必须是可执行的。CI 产物在 Windows 上解压后
            # x 位已经丢了，这里按目录补回来，否则打出的 .app 双击报「已损坏」。
            needs_exec = (
                rel.startswith("Contents/MacOS/")
                or rel.startswith("Contents/Frameworks/")
                or rel.startswith("Contents/Helpers/")
            )
            mode = 0o755 if (mode & 0o111 or needs_exec) else 0o644
            _write_file(zf, path, arcname, mode)


def build(meta, src_root, out_dir, version):
    app_path = src_root / meta["app"]
    if not app_path.is_dir():
        return None, MISSING.format(path=app_path)

    readme = README.format(
        name=meta["name"],
        app=meta["app"],
        bundle=meta["bundle"],
        role=meta["role"],
        role_zh="学生" if meta["role"] == "student" else "教师",
        purpose=meta["purpose"],
        version=version,
    )

    target = out_dir / f"{meta['pack']}-{version}.zip"
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        # zip 根下就是 <App>.app/ 与 安装说明.txt，和契约一致。
        add_tree(z, app_path, meta["app"])
        # 说明文本也按 Unix + 644 写，否则在 Mac 上解出来是 600（仅属主可读）。
        z.writestr(_zipinfo("安装说明.txt", 0o644), readme.encode("utf-8"))

    with zipfile.ZipFile(target) as z:
        names = z.namelist()
        bad = z.testzip()
    if bad:
        raise SystemExit(f"压缩包损坏：{bad}（{target}）")
    return target, names


def main():
    parser = argparse.ArgumentParser(description="打包 macOS 学生端 / 教师端分发包")
    parser.add_argument("-i", "--input", default=str(DEFAULT_INPUT), help="含 .app 的目录")
    parser.add_argument("-o", "--output", default=str(ROOT / "dist"))
    parser.add_argument("-v", "--version", default="1.0.0")
    args = parser.parse_args()

    src_root = Path(args.input)
    out_dir = Path(args.output)
    out_dir.mkdir(parents=True, exist_ok=True)

    print(f"源目录：{src_root}")
    print(f"输出目录：{out_dir}")
    print("")

    missing = []
    for meta in APPS:
        target, info = build(meta, src_root, out_dir, args.version)
        if target is None:
            missing.append((meta, info))
            continue
        print(f"完成：{target}")
        print(f"  app 条目 {len(info)} 个，大小 {target.stat().st_size / 1024 / 1024:.1f} MB")

    if missing:
        print("")
        for meta, message in missing:
            print(f"[缺 {meta['name']}] {message}")
        raise SystemExit(1)

    print("")
    print("两个包都好了，直接发给老师 / 学生即可。")
    print("提醒：这是未签名包，对方首次打开会被 Gatekeeper 拦一次，")
    print("      右键「打开」或 xattr -dr com.apple.quarantine <app> 放行，安装说明.txt 里写了。")


if __name__ == "__main__":
    main()
