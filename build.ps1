# 一键编译并打包，可选 -Install 直接放进游戏 Mods 目录
# 用法： pwsh -File build.ps1            （只打包到 dist）
#        pwsh -File build.ps1 -Install   （打包并复制到存档数据目录的 Mods）

param(
    [string]$GameDir = "E:\复古物语\1.23.bata-pre.3",
    [string]$DataDir = "E:\复古物语\1.23",
    [switch]$Install
)

$ErrorActionPreference = "Stop"
$proj = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $proj "dist"

Write-Host "== 编译 =="
& dotnet build (Join-Path $proj "Freeforge.csproj") -c Release -p:GameDir=$GameDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "编译失败" }

$dll = Join-Path $proj "bin\Release\Freeforge.dll"
if (-not (Test-Path -LiteralPath $dll)) { throw "找不到编译产物：$dll" }

$version = (Get-Content -LiteralPath (Join-Path $proj "modinfo.json") -Raw | ConvertFrom-Json).version
if (-not (Test-Path -LiteralPath $dist)) { New-Item -ItemType Directory -Force -Path $dist | Out-Null }
$zipPath = Join-Path $dist "freeforge-$version.zip"
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

Write-Host "== 打包 =="
$stage = Join-Path $env:TEMP ("freeforge_stage_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $stage | Out-Null
Copy-Item -LiteralPath (Join-Path $proj "modinfo.json") -Destination $stage
Copy-Item -LiteralPath $dll -Destination $stage
Copy-Item -LiteralPath (Join-Path $proj "assets") -Destination $stage -Recurse
foreach ($extra in @("modicon.png", "LICENSE")) {
    $p = Join-Path $proj $extra
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $stage }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zipPath)
Remove-Item -LiteralPath $stage -Recurse -Force
Write-Host "包已生成：$zipPath"

if ($Install) {
    # 注意：mod 要放进数据目录的 Mods，而不是安装目录（安装目录里写明了 do_not_add_mods_here）
    $modsDir = Join-Path $DataDir "Mods"
    if (-not (Test-Path -LiteralPath $modsDir)) { throw "找不到数据目录的 Mods：$modsDir" }
    $target = Join-Path $modsDir (Split-Path -Leaf $zipPath)
    Get-ChildItem -LiteralPath $modsDir -Filter "freeforge*.zip" -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -ne $target } | Remove-Item -Force
    Copy-Item -LiteralPath $zipPath -Destination $target -Force
    Write-Host "已安装到：$target"
}
