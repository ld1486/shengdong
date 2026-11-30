# 生成 Windows 安装包。默认按端各出一个安装程序：
#   声动-完整安装包  （服务端 + 教师端 + 学生端 + 安卓 APK）
#   声动-服务端
#   声动-教师端
#   声动-学生端
#
# 用法：
#   .\scripts\build-installer.ps1                     # 四个都出
#   .\scripts\build-installer.ps1 -Role teacher       # 只出教师端
#   .\scripts\build-installer.ps1 -Role server,student
#   .\scripts\build-installer.ps1 -VersionName 1.0.1 -InviteCode SD-ABC123
#
# 邀请码首次生成后保存在根目录 .installer-invite，后续构建沿用。

param(
    [string]$Output = "",
    [string]$VersionName = "1.0.0",
    [string]$InviteCode = "",
    [ValidateSet("all", "server", "teacher", "student")]
    [string[]]$Role = @("all", "server", "teacher", "student"),
    [string]$RepoRoot = ""
)

$ErrorActionPreference = "Stop"
$root = if ($RepoRoot) {
    $RepoRoot
} elseif ($PSScriptRoot) {
    Split-Path -Parent $PSScriptRoot
} else {
    (Get-Location).Path
}
if (-not $Output) {
    $Output = Join-Path $root "dist"
}
New-Item -ItemType Directory -Force $Output | Out-Null

# ---------------------------------------------------------------- 邀请码
$inviteFile = Join-Path $root ".installer-invite"
if ($InviteCode) {
    $code = $InviteCode
} elseif (Test-Path $inviteFile) {
    $code = (Get-Content $inviteFile -Raw).Trim()
} else {
    $alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"
    $suffix = -join (1..6 | ForEach-Object { $alphabet[(Get-Random -Maximum $alphabet.Length)] })
    $code = "SD-$suffix"
}
Set-Content -Path $inviteFile -Value $code -Encoding ASCII

# ---------------------------------------------------------------- APK
$apkStudent = Join-Path $Output "声动-学生端-$VersionName.apk"
$apkTeacher = Join-Path $Output "声动-教师端-$VersionName.apk"
if ($Role -contains "all" -and (-not (Test-Path $apkStudent) -or -not (Test-Path $apkTeacher))) {
    Write-Host "未找到 APK，先构建安卓学生端与教师端..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "build-apk.ps1") -VersionName $VersionName -Output $Output
    if ($LASTEXITCODE -ne 0) { throw "APK 构建失败" }
}

# ---------------------------------------------------------------- 发布三个程序
$baseStage = Join-Path $env:TEMP "shengdong-stage-base"
if (Test-Path $baseStage) {
    Remove-Item $baseStage -Recurse -Force
}
New-Item -ItemType Directory -Force $baseStage | Out-Null

Write-Host "[1/3] 发布服务端、教师端、学生端..." -ForegroundColor Cyan
$projects = @(
    @{ Project = "src\Shengdong.Server"; Name = "Server" },
    @{ Project = "src\Shengdong.Teacher"; Name = "Teacher" },
    @{ Project = "src\Shengdong.Student"; Name = "Student" }
)
foreach ($item in $projects) {
    $target = Join-Path $baseStage $item.Name
    New-Item -ItemType Directory -Force $target | Out-Null
    & dotnet publish (Join-Path $root $item.Project) -c Release -r win-x64 --self-contained false `
        -p:PublishReadyToRun=true -o $target -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "发布 $($item.Name) 失败" }
}

# ---------------------------------------------------------------- 各端定义
$packages = @{
    all = @{
        Key = "完整包"
        Exe = "声动-完整安装包-$VersionName.exe"
        Folders = @("Server", "Teacher", "Student")
        Mobile = $true
    }
    server = @{
        Key = "服务端"
        Exe = "声动-服务端-$VersionName.exe"
        Folders = @("Server")
        Mobile = $false
    }
    teacher = @{
        Key = "教师端"
        Exe = "声动-教师端-$VersionName.exe"
        Folders = @("Teacher")
        Mobile = $false
    }
    student = @{
        Key = "学生端"
        Exe = "声动-学生端-$VersionName.exe"
        Folders = @("Student")
        Mobile = $false
    }
}

function Write-CmdFile {
    param([string]$Path, [string]$Content)
    [System.IO.File]::WriteAllBytes($Path, [System.Text.Encoding]::ASCII.GetBytes($Content))
}

function Get-Readme {
    param([string]$Key)

    $common = @"

局域网与防火墙
  - 服务端电脑防火墙放行 TCP 5180（HTTPS 为 5443）
  - 其他电脑/手机填写 http://服务器IP:5180

版本：$VersionName
"@

    switch ($Key) {
        "服务端" {
            return @"
声动 · 服务端（Windows x64）
========================================

安装内容
  Server\   服务端，本机运行

第一次使用
  1. 双击桌面的“声动 · 服务端”，或 Server\启动服务器.cmd
  2. 控制台会显示本机地址、局域网地址和教师注册邀请码
     本包预置邀请码：$code
     可在 Server\appsettings.json 中修改，重启服务端生效

手机端
  - 安卓：手机浏览器打开 http://服务器IP:5180/app
    学生装「声动学生」，老师装「声动教师」，两个 App 可同时安装
  - iPhone：Safari 打开 http://服务器IP:5180/ios 安装到主屏幕

数据与备份
  - 数据库：Server\data\shengdong.db，停止服务端后复制即可备份

运行环境
  Windows 10/11 x64，需要 ASP.NET Core Runtime 10。
$common
"@
        }
        "教师端" {
            return @"
声动 · 教师端（Windows x64）
========================================

安装内容
  Teacher\   教师端

第一次使用
  1. 双击桌面的“声动 · 教师端”
  2. 服务器地址填老师所在学校服务端地址，例如 http://192.168.1.10:5180
  3. 注册教师账号需要学校管理员提供的邀请码
  4. 登录后创建班级，把班级邀请码发给学生

运行环境
  Windows 10/11 x64，需要 .NET 10 Desktop Runtime。
$common
"@
        }
        "学生端" {
            return @"
声动 · 学生端（Windows x64）
========================================

安装内容
  Student\   学生端

第一次使用
  1. 双击桌面的“声动 · 学生端”
  2. 服务器地址填老师给的地址，例如 http://192.168.1.10:5180
  3. 注册学生账号，再用班级邀请码加入班级

手机也可以做作业
  - 安卓：http://服务器IP:5180/app 下载「声动学生」APK
  - 老师手机装「声动教师」APK，可随时查看班级与学情
  - iPhone：Safari 打开 http://服务器IP:5180/ios 安装到主屏幕

运行环境
  Windows 10/11 x64，需要 .NET 10 Desktop Runtime。
$common
"@
        }
        default {
            return @"
声动 · 英语听说练习（Windows + 安卓）
========================================

安装内容
  Server\   服务端（先启动）
  Teacher\  教师端
  Student\  学生端
  Mobile\   安卓学生端 声动-学生端-$VersionName.apk
            安卓教师端 声动-教师端-$VersionName.apk
            iOS 学生端 声动-iOS学生端-$VersionName.zip

第一次使用
  1. 双击 Server\启动服务器.cmd
     控制台会显示本机地址、局域网地址和教师注册邀请码。
     本包预置邀请码：$code
     可在 Server\appsettings.json 中修改，重启服务端生效。
  2. 双击 Teacher\启动教师端.cmd，服务器地址填 http://localhost:5180（本机）
     注册教师账号需要上面的邀请码。
  3. 登录后创建班级，把班级邀请码发给学生。
  4. 双击 Student\启动学生端.cmd 可让学生用电脑作答。

手机端（安卓，学生和老师各一个 App，可同时安装）
  方式一：把 Mobile 里的两个 APK 用微信/QQ/数据线发到手机安装
          学生装「声动学生」，老师装「声动教师」，图标一致、名称不同
  方式二：手机浏览器打开 http://服务器IP:5180/app 直接下载安装
  安装后首次打开，输入服务器地址（形如 http://192.168.1.10:5180）
  教师端：登录后可创建班级、整卷布置作业、按题目查看学情。

手机端（iPhone）
  用 Safari 打开 http://服务器IP:5180/ios
  点“安装到主屏幕”，允许下载描述文件，再到“设置 → 已下载描述文件”里安装。
  装完主屏幕出现“声动”图标，点开是全屏应用，不需要 App Store。
  也可以直接用 Safari 打开 http://服务器IP:5180/m，再“分享 → 添加到主屏幕”。
  Mobile\声动-iOS学生端-$VersionName.zip 是 iOS 离线分发包（描述文件 + Xcode 工程）。
  原生 IPA 必须用 macOS + Xcode 编译，工程在 ios 目录，见 ios\README.md。

数据与备份
  - 数据库：Server\data\shengdong.db，停止服务端后复制即可备份
  - 录音只保存在手机本机，不上传服务器

卸载
  删除安装目录，以及桌面/开始菜单中的“声动”快捷方式即可。

运行环境
  Windows 10/11 x64
  客户端需要 .NET 10 Desktop Runtime，服务端需要 ASP.NET Core Runtime 10。
$common
"@
        }
    }
}

# ---------------------------------------------------------------- 逐个打包
Write-Host "[2/3] 打包各端安装程序..." -ForegroundColor Cyan
$buildIndex = 0
foreach ($roleKey in $Role) {
    $buildIndex++
    $package = $packages[$roleKey]
    $key = $package.Key
    $stage = Join-Path $env:TEMP "shengdong-stage-$roleKey"
    if (Test-Path $stage) {
        Remove-Item $stage -Recurse -Force
    }
    New-Item -ItemType Directory -Force $stage | Out-Null

    Copy-Item (Join-Path $root "assets\app.ico") (Join-Path $stage "app.ico") -Force
    foreach ($folder in $package.Folders) {
        Copy-Item (Join-Path $baseStage $folder) $stage -Recurse -Force
    }

    if ($package.Mobile) {
        $mobile = Join-Path $stage "Mobile"
        New-Item -ItemType Directory -Force $mobile | Out-Null
        Copy-Item $apkStudent (Join-Path $mobile "声动-学生端-$VersionName.apk") -Force
        Copy-Item $apkTeacher (Join-Path $mobile "声动-教师端-$VersionName.apk") -Force
        Copy-Item (Join-Path $root "dist\声动-iOS学生端-$VersionName.zip") $mobile -Force -ErrorAction SilentlyContinue
    }

    if ($package.Folders -contains "Server") {
        $serverConfig = Join-Path $stage "Server\appsettings.json"
        $config = Get-Content $serverConfig -Raw | ConvertFrom-Json
        $config.TeacherInviteCode = $code
        $json = $config | ConvertTo-Json -Depth 6
        [System.IO.File]::WriteAllText($serverConfig, $json, (New-Object System.Text.UTF8Encoding($false)))

        Write-CmdFile (Join-Path $stage "Server\启动服务器.cmd") "@echo off`r`ncd /d `"%~dp0`"`r`n`"Shengdong.Server.exe`"`r`nif errorlevel 1 pause`r`n"
    }

    if ($package.Folders -contains "Teacher") {
        Write-CmdFile (Join-Path $stage "Teacher\启动教师端.cmd") "@echo off`r`ncd /d `"%~dp0`"`r`nstart `"`" `"Shengdong.Teacher.exe`"`r`n"
    }

    if ($package.Folders -contains "Student") {
        Write-CmdFile (Join-Path $stage "Student\启动学生端.cmd") "@echo off`r`ncd /d `"%~dp0`"`r`nstart `"`" `"Shengdong.Student.exe`"`r`n"
    }

    # 端标记：安装器据此显示标题、决定默认安装目录。
    [System.IO.File]::WriteAllText(
        (Join-Path $stage "role.txt"), $key, (New-Object System.Text.UTF8Encoding($false)))

    $readmePath = Join-Path $stage "使用说明.txt"
    [System.IO.File]::WriteAllText(
        $readmePath, (Get-Readme $key).Replace("`n", "`r`n"), (New-Object System.Text.UTF8Encoding($true)))

    $payload = Join-Path $root "src\Shengdong.Setup\payload.zip"
    if (Test-Path $payload) { Remove-Item $payload -Force }
    $zipPy = @"
import sys, zipfile, os
src, dst = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(dst, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for root, dirs, files in os.walk(src):
        for name in sorted(files):
            full = os.path.join(root, name)
            z.write(full, os.path.relpath(full, src).replace(os.sep, '/'))
print('  entries', len(zipfile.ZipFile(dst).namelist()))
"@
    $zipScript = Join-Path $env:TEMP "shengdong-zip.py"
    Set-Content -Path $zipScript -Value $zipPy -Encoding ASCII
    & python $zipScript $stage $payload
    if ($LASTEXITCODE -ne 0) { throw "打包 payload 失败（$key）" }

    $setupOut = Join-Path $env:TEMP "shengdong-setup-$roleKey"
    if (Test-Path $setupOut) { Remove-Item $setupOut -Recurse -Force }

    $previous = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    & dotnet publish (Join-Path $root "src\Shengdong.Setup") -c Release -o $setupOut -v q --nologo
    $publishCode = $LASTEXITCODE
    $ErrorActionPreference = $previous
    if ($publishCode -ne 0) { throw "安装程序构建失败（$key）" }

    $exePath = Join-Path $Output $package.Exe
    if (Test-Path $exePath) { Remove-Item $exePath -Force }
    Copy-Item (Join-Path $setupOut "Shengdong.Setup.exe") $exePath -Force
    $size = (Get-Item $exePath).Length / 1MB
    Write-Host ("  [{0}/{1}] {2}  {3:N1} MB" -f $buildIndex, $Role.Count, $package.Exe, $size) -ForegroundColor Green
}

Write-Host "[3/3] 完成" -ForegroundColor Cyan
Write-Host "输出目录：$Output" -ForegroundColor Green
Write-Host "教师邀请码：$code" -ForegroundColor Yellow
