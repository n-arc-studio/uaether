# Godot クライアントのビルド（→ docs/DESIGN.md §5.4.1）
# Windows / Linux 共通のビルドスクリプト。CI から呼ぶ。
#
#   ./build/godot-build.ps1 -Target windows -Config release
param(
    [ValidateSet("windows", "linux")]
    [string]$Target = "windows",
    [ValidateSet("debug", "release")]
    [string]$Config = "release",
    [string]$GodotPath = "godot",
    [string]$Project = "client/UaetherGodot/project.godot"
)

$ErrorActionPreference = "Stop"

if (-not (Get-Command $GodotPath -ErrorAction SilentlyContinue)) {
    Write-Error "Godot が見つかりません: $GodotPath。GODOT_PATH 環境変数か -GodotPath で指定してください。"
    exit 1
}

if (-not (Test-Path $Project)) {
    Write-Error "Godot プロジェクトがありません: $Project（Phase 2 で作成）"
    exit 1
}

$exporter = if ($Target -eq "windows") { "Windows" } else { "Linux" }
$outDir = "export/$Target"
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

$exe = if ($Config -eq "release") { "export-release" } else { "export-debug" }

Write-Host "Exporting $Target ($Config) ..."
& $GodotPath --headless --path $Project --$exe $exporter "$outDir/uaether-$Target"
if ($LASTEXITCODE -ne 0) { Write-Error "export 失敗 (exit $LASTEXITCODE)"; exit 1 }

Write-Host "OK: $outDir"
