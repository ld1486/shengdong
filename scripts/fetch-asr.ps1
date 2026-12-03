# 拉取安卓离线语音识别所需的第三方文件（不入库，构建前自动补齐）
#
# 产出：
#   android\vendor\vosk\classes.jar        Vosk Java API
#   android\vendor\jna\classes.jar         JNA（Vosk 依赖它做 JNI 绑定）
#   android\vendor\jni\<abi>\*.so          libvosk.so / libjnidispatch.so
#   android\app\src\main\assets\model-en-us.zip   英文小模型（约 41MB）
#
# 用法：
#   .\scripts\fetch-asr.ps1           # 缺什么补什么
#   .\scripts\fetch-asr.ps1 -Force    # 全部重新下载

param(
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$vendor = Join-Path $root "android\vendor"
$assets = Join-Path $root "android\app\src\main\assets"

$voskVer = "0.3.47"
$jnaVer = "5.13.0"
$modelName = "vosk-model-small-en-us-0.15"

$voskAarUrl = "https://repo1.maven.org/maven2/com/alphacephei/vosk-android/$voskVer/vosk-android-$voskVer.aar"
$jnaAarUrl = "https://repo1.maven.org/maven2/net/java/dev/jna/jna/$jnaVer/jna-$jnaVer.aar"
$modelUrl = "https://alphacephei.com/vosk/models/$modelName.zip"

$abis = @("arm64-v8a", "armeabi-v7a", "x86_64")

$tmp = Join-Path $env:TEMP "shengdong-asr"
New-Item -ItemType Directory -Force $tmp | Out-Null

function Get-File {
    param([string]$Url, [string]$Dest, [string]$Label)
    if ((Test-Path $Dest) -and -not $Force) {
        Write-Host "  已有 $Label，跳过" -ForegroundColor DarkGray
        return
    }
    Write-Host "  下载 $Label ..." -ForegroundColor Cyan
    $destDir = Split-Path -Parent $Dest
    if ($destDir) { New-Item -ItemType Directory -Force $destDir | Out-Null }
    # 42MB 的模型在慢网络上要几分钟，用 Continue 支持中断续传。
    & curl.exe -sS -L --retry 3 --retry-delay 2 --continue-at - -o $Dest $Url
    if ($LASTEXITCODE -ne 0) {
        throw "下载失败：$Label（curl 退出码 $LASTEXITCODE）"
    }
}

function Expand-Aar {
    param([string]$Aar, [string]$DestDir, [string]$SoName)
    if (Test-Path $DestDir) { Remove-Item $DestDir -Recurse -Force }
    New-Item -ItemType Directory -Force $DestDir | Out-Null
    # AAR 就是 zip：classes.jar 在根，原生库在 jni/<abi>/
    [System.IO.Compression.ZipFile]::ExtractToDirectory($Aar, $DestDir)
    foreach ($abi in $abis) {
        $from = Join-Path $DestDir "jni\$abi\$SoName"
        if (-not (Test-Path $from)) { continue }
        $to = Join-Path $vendor "jni\$abi"
        New-Item -ItemType Directory -Force $to | Out-Null
        Copy-Item $from (Join-Path $to $SoName) -Force
    }
}

if (-not ("System.IO.Compression.ZipFile" -as [type])) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
}

# 1. Vosk
$voskDone = (Test-Path (Join-Path $vendor "vosk\classes.jar"))
if (-not $voskDone -or $Force) {
    Write-Host "[1/3] Vosk 语音识别库 $voskVer" -ForegroundColor Cyan
    $aar = Join-Path $tmp "vosk-android.aar"
    Get-File $voskAarUrl $aar "vosk-android.aar"
    $expanded = Join-Path $tmp "vosk"
    Expand-Aar $aar $expanded "libvosk.so"
    New-Item -ItemType Directory -Force (Join-Path $vendor "vosk") | Out-Null
    Copy-Item (Join-Path $expanded "classes.jar") (Join-Path $vendor "vosk\classes.jar") -Force
} else {
    Write-Host "[1/3] Vosk 已就绪" -ForegroundColor DarkGray
}

# 2. JNA
$jnaDone = (Test-Path (Join-Path $vendor "jna\classes.jar"))
if (-not $jnaDone -or $Force) {
    Write-Host "[2/3] JNA $jnaVer" -ForegroundColor Cyan
    $aar = Join-Path $tmp "jna.aar"
    Get-File $jnaAarUrl $aar "jna.aar"
    $expanded = Join-Path $tmp "jna"
    Expand-Aar $aar $expanded "libjnidispatch.so"
    New-Item -ItemType Directory -Force (Join-Path $vendor "jna") | Out-Null
    Copy-Item (Join-Path $expanded "classes.jar") (Join-Path $vendor "jna\classes.jar") -Force
} else {
    Write-Host "[2/3] JNA 已就绪" -ForegroundColor DarkGray
}

# 3. 英文模型
$modelZip = Join-Path $assets "model-en-us.zip"
Write-Host "[3/3] 英文离线模型" -ForegroundColor Cyan
Get-File $modelUrl $modelZip "model-en-us.zip（约 41MB，首次较慢）"

# 汇总
$missing = @()
foreach ($abi in $abis) {
    foreach ($so in @("libvosk.so", "libjnidispatch.so")) {
        if (-not (Test-Path (Join-Path $vendor "jni\$abi\$so"))) { $missing += "$abi/$so" }
    }
}
foreach ($f in @("vosk\classes.jar", "jna\classes.jar")) {
    if (-not (Test-Path (Join-Path $vendor $f))) { $missing += $f }
}
if (-not (Test-Path $modelZip)) { $missing += "model-en-us.zip" }
if ($missing.Count -gt 0) {
    throw ("离线识别依赖不完整：" + ($missing -join ", "))
}

$size = "{0:N1} MB" -f ((Get-Item $modelZip).Length / 1MB)
Write-Host "离线识别依赖已就绪（模型 $size）" -ForegroundColor Green
