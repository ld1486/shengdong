# 构建声动安卓 APK（不依赖 Gradle，直接使用 Android SDK 命令行工具）
#
# 默认一次产出两个独立安装包，包名、名称、入口各不相同：
#   dist\声动-学生端-1.0.0.apk   cn.shengdong.app        → /m/?role=student
#   dist\声动-教师端-1.0.0.apk   cn.shengdong.teacher    → /m/?role=teacher
#
# 用法：
#   .\scripts\build-apk.ps1                      # 两个都构建
#   .\scripts\build-apk.ps1 -Flavor student      # 只构建学生端
#   .\scripts\build-apk.ps1 -Flavor teacher -VersionName 1.0.1 -VersionCode 2
#
# 首次运行会自动生成签名证书（android\keystore\shengdong.jks）。
# 注意：aapt2 / zipalign 是原生程序，无法处理中文路径，因此先拷贝到临时目录再构建。

param(
    [string]$SdkRoot = "$env:LOCALAPPDATA\Android\sdk",
    [string]$Output = "",
    [string]$VersionName = "1.0.0",
    [int]$VersionCode = 1,
    [ValidateSet("student", "teacher")]
    [string[]]$Flavor = @("student", "teacher")
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$appDir = Join-Path $root "android\app\src\main"
$keystoreDir = Join-Path $root "android\keystore"
$keystore = Join-Path $keystoreDir "shengdong.jks"
$storePass = "shengdong2026"
$keyAlias = "shengdong"

$buildTools = Join-Path $SdkRoot "build-tools\35.0.0"
$aapt2 = Join-Path $buildTools "aapt2.exe"
$zipalign = Join-Path $buildTools "zipalign.exe"
$apksigner = Join-Path $buildTools "apksigner.bat"
$d8 = Join-Path $buildTools "d8.bat"
$androidJar = Join-Path $SdkRoot "platforms\android-34\android.jar"

foreach ($tool in @($aapt2, $zipalign, $apksigner, $d8, $androidJar)) {
    if (-not (Test-Path $tool)) {
        throw "缺少 Android SDK 组件：$tool`n请先安装 platforms;android-34 与 build-tools;35.0.0"
    }
}

# 离线语音识别的第三方文件（由 fetch-asr.ps1 拉取，不入库）。
$vendorDir = Join-Path $root "android\vendor"
$assetsDir = Join-Path $appDir "assets"
$asrJars = @(
    (Join-Path $vendorDir "vosk\classes.jar"),
    (Join-Path $vendorDir "jna\classes.jar")
)
$asrModel = Join-Path $assetsDir "model-en-us.zip"
$asrMissing = @()
foreach ($item in $asrJars + $asrModel) {
    if (-not (Test-Path $item)) { $asrMissing += $item }
}
if ($asrMissing.Count -gt 0) {
    throw ("缺少离线识别文件：`n  " + ($asrMissing -join "`n  ") + "`n请先运行 scripts\fetch-asr.ps1")
}
$asrClasspath = ($androidJar, $asrJars[0], $asrJars[1]) -join ";"
$abis = @("arm64-v8a", "armeabi-v7a", "x86_64")

# 原生命令的 stderr 提示不应中断构建，统一按退出码判断。
function Invoke-Native {
    param(
        [string]$Command,
        [string[]]$Arguments,
        [string]$FailMessage
    )
    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    & $Command @Arguments
    $code = $LASTEXITCODE
    $ErrorActionPreference = $previous
    if ($code -ne 0) {
        throw "$FailMessage（退出码 $code）"
    }
}

if (-not $Output) {
    $Output = Join-Path $root "dist"
}
New-Item -ItemType Directory -Force $Output | Out-Null

# 签名证书只生成一次，两端 APK 共用（不同包名允许同证书并存）。
$workKeystore = Join-Path $env:TEMP "shengdong-sign.jks"
if (Test-Path $keystore) {
    Copy-Item $keystore $workKeystore -Force
} else {
    if (Test-Path $workKeystore) { Remove-Item $workKeystore -Force }
    Invoke-Native "keytool" @(
        "-genkeypair", "-keystore", $workKeystore, "-alias", $keyAlias,
        "-keyalg", "RSA", "-keysize", "2048", "-validity", "10950",
        "-storepass", $storePass, "-keypass", $storePass,
        "-dname", "CN=Shengdong, OU=Mobile, O=Shengdong, L=Beijing, ST=Beijing, C=CN"
    ) "生成签名证书失败"
    New-Item -ItemType Directory -Force $keystoreDir | Out-Null
    Copy-Item $workKeystore $keystore -Force
    Write-Host "  已生成签名证书：$keystore" -ForegroundColor Yellow
}

function Build-Flavor {
    param([string]$Name)

    $isTeacher = $Name -eq "teacher"
    $label = if ($isTeacher) { "教师端" } else { "学生端" }
    $apkName = "声动-$label-$VersionName.apk"
    $apkPath = Join-Path $Output $apkName
    $package = if ($isTeacher) { "cn.shengdong.teacher" } else { "cn.shengdong.app" }

    Write-Host "===== 构建 $label（$package）=====" -ForegroundColor Cyan

    $work = Join-Path $env:TEMP "shengdong-apk-$Name"
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    $stage = Join-Path $work "src"
    $gen = Join-Path $work "gen"
    $classes = Join-Path $work "classes"
    $dexDir = Join-Path $work "dex"
    foreach ($dir in @($stage, $gen, $classes, $dexDir)) {
        New-Item -ItemType Directory -Force $dir | Out-Null
    }
    Copy-Item (Join-Path $appDir "*") $stage -Recurse -Force

    # aapt2 是原生程序，不认中文路径：assets 也必须落到临时目录再打包。
    $stageAssets = Join-Path $work "assets"
    New-Item -ItemType Directory -Force $stageAssets | Out-Null
    Copy-Item (Join-Path $assetsDir "*") $stageAssets -Recurse -Force

    # 写入本端的 Flavor.java：决定网页入口和桥接角色。
    $flavorRole = if ($isTeacher) { "teacher" } else { "student" }
    $flavorJava = @"
package cn.shengdong.app;

/** 由 build-apk.ps1 注入，不要手写：本 APK 固定为 $flavorRole 端。 */
public final class Flavor {

    public static final String ROLE = "$flavorRole";
    public static final String WEB_PATH = "/m/?role=$flavorRole";

    private Flavor() {
    }
}
"@
    [System.IO.File]::WriteAllText(
        (Join-Path $stage "java\cn\shengdong\app\Flavor.java"),
        $flavorJava, (New-Object System.Text.UTF8Encoding($false)))

    if ($isTeacher) {
        # 教师端：换应用名与引导文案；图标与学生端一致。
        $strings = @"
<?xml version="1.0" encoding="utf-8"?>
<resources>
    <string name="app_name">声动教师</string>
    <string name="app_subtitle">班级 · 作业 · 学情</string>
    <string name="setup_title">连接学校服务器</string>
    <string name="setup_label">服务器地址</string>
    <string name="setup_hint">http://192.168.1.10:5180</string>
    <string name="setup_tip">填学校服务端地址，和电脑连接同一个 Wi-Fi。</string>
    <string name="setup_connect">连接并进入</string>
    <string name="setup_checking">正在连接服务器…</string>
    <string name="setup_steps">使用步骤\n1. 在电脑上双击“启动服务器”，记下控制台显示的局域网地址\n2. 在本应用里输入该地址并连接\n3. 用教师账号登录：手机号 + 密码，注册时需要邀请码\n4. 进入后可管理班级、布置作业、查看学情</string>
    <string name="setup_change">修改服务器地址</string>
    <string name="setup_cancel">取消</string>
</resources>
"@
        [System.IO.File]::WriteAllText(
            (Join-Path $stage "res\values\strings.xml"),
            $strings, (New-Object System.Text.UTF8Encoding($false)))
    }

    Write-Host "[1/6] 编译资源..." -ForegroundColor Cyan
    $resZip = Join-Path $work "res.zip"
    Invoke-Native $aapt2 @("compile", "--dir", (Join-Path $stage "res"), "-o", $resZip) "aapt2 compile 失败"

    $unsigned = Join-Path $work "unsigned.apk"
    $linkArgs = @(
        "link", "-o", $unsigned, "-I", $androidJar,
        "--manifest", (Join-Path $stage "AndroidManifest.xml"),
        "--java", $gen,
        "-A", $stageAssets,
        "--min-sdk-version", "24", "--target-sdk-version", "34",
        "--version-code", "$VersionCode", "--version-name", $VersionName,
        "--auto-add-overlay", $resZip
    )
    if ($isTeacher) {
        # 只改 manifest 里的包名；R.java 仍在 cn.shengdong.app，Activity 用全限定类名。
        $linkArgs += @("--rename-manifest-package", $package)
    }
    Invoke-Native $aapt2 $linkArgs "aapt2 link 失败"

    Write-Host "[2/6] 编译 Java..." -ForegroundColor Cyan
    $sources = @()
    $sources += Get-ChildItem (Join-Path $stage "java") -Recurse -Filter *.java | ForEach-Object { $_.FullName }
    $sources += Get-ChildItem $gen -Recurse -Filter *.java | ForEach-Object { $_.FullName }
    Invoke-Native "javac" (@("-encoding", "UTF-8", "-nowarn", "-source", "8", "-target", "8",
        "-classpath", $asrClasspath, "-d", $classes) + $sources) "javac 失败"

    Write-Host "[3/6] 生成 dex..." -ForegroundColor Cyan
    $classFiles = Get-ChildItem $classes -Recurse -Filter *.class | ForEach-Object { $_.FullName }
    Invoke-Native $d8 (@("--lib", $androidJar, "--min-api", "24", "--output", $dexDir) + $asrJars + $classFiles) "d8 失败"

    Write-Host "[4/6] 打包 classes.dex 与原生库..." -ForegroundColor Cyan
    $addDex = @"
import sys, os, zipfile
apk, dexdir, jniroot, abis = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4].split(',')
with zipfile.ZipFile(apk, 'a', zipfile.ZIP_DEFLATED) as z:
    for name in sorted(os.listdir(dexdir)):
        if name.endswith('.dex'):
            z.write(os.path.join(dexdir, name), name)
            print('  dex:', name)
    for abi in abis:
        folder = os.path.join(jniroot, abi)
        if not os.path.isdir(folder):
            continue
        for so in sorted(os.listdir(folder)):
            if so.endswith('.so'):
                z.write(os.path.join(folder, so), 'lib/%s/%s' % (abi, so))
                print('  so:', abi, so)
"@
    $tmpPy = Join-Path $work "add-payload.py"
    Set-Content -Path $tmpPy -Value $addDex -Encoding ASCII
    Invoke-Native "python" @($tmpPy, $unsigned, $dexDir, (Join-Path $vendorDir "jni"), ($abis -join ",")) "写入 dex/so 失败"

    Write-Host "[5/6] 对齐与签名..." -ForegroundColor Cyan
    $aligned = Join-Path $work "aligned.apk"
    Invoke-Native $zipalign @("-f", "-p", "4", $unsigned, $aligned) "zipalign 失败"

    $signed = Join-Path $work "signed.apk"
    Invoke-Native $apksigner @(
        "sign", "--ks", $workKeystore, "--ks-key-alias", $keyAlias,
        "--ks-pass", "pass:$storePass", "--key-pass", "pass:$storePass",
        "--v1-signing-enabled", "true", "--v2-signing-enabled", "true",
        "--out", $signed, $aligned
    ) "apksigner 签名失败"

    Write-Host "[6/6] 校验..." -ForegroundColor Cyan
    Invoke-Native $apksigner @("verify", "--print-certs", $signed) "APK 签名校验失败"

    if (Test-Path $apkPath) { Remove-Item $apkPath -Force }
    Copy-Item $signed $apkPath -Force

    # 同步到服务端下载页（文件名固定，方便网页直接引用）。
    $serverDir = Join-Path $root "src\Shengdong.Server\wwwroot\app"
    if (Test-Path $serverDir) {
        Copy-Item $apkPath (Join-Path $serverDir "shengdong-$Name.apk") -Force
        if (-not $isTeacher) {
            Copy-Item $apkPath (Join-Path $serverDir "shengdong.apk") -Force
        }
    }

    $size = (Get-Item $apkPath).Length / 1MB
    Write-Host ("完成：{0}（{1:N2} MB）" -f $apkPath, $size) -ForegroundColor Green
    return $apkPath
}

foreach ($item in $Flavor) {
    Build-Flavor $item | Out-Null
}

Write-Host "已同步到 src\Shengdong.Server\wwwroot\app：shengdong-student.apk / shengdong-teacher.apk" -ForegroundColor DarkGray
