param(
    [switch]$SelfContained,
    [string]$Output = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
if ([string]::IsNullOrWhiteSpace($Output)) {
    $Output = Join-Path $root "publish"
}

# 固定 win-x64 后只会保留本机可用的 SQLite 原生库，发布目录从 50MB+ 降到十几 MB。
$selfContainedValue = if ($SelfContained) { "true" } else { "false" }
$publishArgs = @(
    "-c", "Release",
    "-v", "minimal",
    "-r", "win-x64",
    "--self-contained", $selfContainedValue,
    # ReadyToRun：把 IL 预编译成本机代码，客户端冷启动和首屏渲染明显更快。
    "-p:PublishReadyToRun=true"
)

$projects = @(
    @{ Name = "Server";  Project = "Shengdong.Server";  Exe = "Shengdong.Server.exe" },
    @{ Name = "Teacher"; Project = "Shengdong.Teacher"; Exe = "Shengdong.Teacher.exe" },
    @{ Name = "Student"; Project = "Shengdong.Student"; Exe = "Shengdong.Student.exe" }
)

foreach ($item in $projects) {
    $target = Join-Path $Output $item.Name
    New-Item -ItemType Directory -Force $target | Out-Null

    # 清掉旧版本遗留的全平台原生库（只删生成目录，保留 Data、配置和数据库）。
    $runtimeDir = Join-Path $target "runtimes"
    if (Test-Path $runtimeDir) {
        Remove-Item -Recurse -Force $runtimeDir
    }

    $projectPath = Join-Path $root ("src\" + $item.Project)
    Write-Host ("发布 " + $item.Name + " ...")
    & dotnet publish $projectPath @publishArgs -o $target
    if ($LASTEXITCODE -ne 0) {
        throw ("发布失败：" + $item.Name)
    }
}

$serverCmd = @'
@echo off
cd /d "%~dp0"
"Shengdong.Server.exe"
if errorlevel 1 pause
'@

$clientCmd = @'
@echo off
cd /d "%~dp0"
start "" "{0}"
'@

[System.IO.File]::WriteAllText(
    (Join-Path $Output "Server\启动服务器.cmd"),
    $serverCmd,
    (New-Object System.Text.UTF8Encoding($false))
)
[System.IO.File]::WriteAllText(
    (Join-Path $Output "Teacher\启动教师端.cmd"),
    ($clientCmd -f "Shengdong.Teacher.exe"),
    (New-Object System.Text.UTF8Encoding($false))
)
[System.IO.File]::WriteAllText(
    (Join-Path $Output "Student\启动学生端.cmd"),
    ($clientCmd -f "Shengdong.Student.exe"),
    (New-Object System.Text.UTF8Encoding($false))
)

Write-Host ""
Write-Host ("发布完成：" + $Output)
Write-Host "先启动 Server\启动服务器.cmd，再启动教师端或学生端。"
