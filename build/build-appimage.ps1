# Linux 上で AppImage をビルドする（→ docs/RELEASE.md）
#
#   pwsh -File build/build-appimage.ps1 -PublishDir artifacts/publish/linux-x64 -Version 1.2.3 `
#        -Output artifacts/release/uaether-1.2.3-linux-x86_64.AppImage
#
# appimagetool（AppImage 形式）を APPIMAGE_EXTRACT_AND_RUN=1 で実行するため FUSE 不要。
# 生成した AppImage の実行には FUSE（または --appimage-extract）が必要。
param(
    [Parameter(Mandatory = $true)][string]$PublishDir,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Output,
    [string]$Arch = 'x86_64',
    [string]$AppImageToolUrl = ''
)

$ErrorActionPreference = "Stop"

if ($IsWindows) {
    Write-Error "AppImage は Linux 上でビルドします（GitHub Actions: ubuntu-22.04）"
    exit 1
}

$exeName = 'Uaether.Host'
if (-not (Test-Path (Join-Path $PublishDir $exeName))) {
    Write-Error "publish 出力が見つかりません: $PublishDir（先に build/publish.ps1 -Rid linux-x64 を実行する）"
    exit 1
}

$appDir = "artifacts/appimage/uaether.AppDir"
Remove-Item -Recurse -Force $appDir -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "$appDir/usr/bin" | Out-Null
New-Item -ItemType Directory -Force -Path "$appDir/usr/share/applications" | Out-Null
New-Item -ItemType Directory -Force -Path "$appDir/usr/share/icons/hicolor/256x256/apps" | Out-Null

Copy-Item -Recurse -Force (Join-Path $PublishDir '*') "$appDir/usr/bin/"
Copy-Item -Force packaging/linux/AppRun "$appDir/AppRun"
Copy-Item -Force packaging/linux/uaether.desktop "$appDir/uaether.desktop"
Copy-Item -Force packaging/linux/uaether.desktop "$appDir/usr/share/applications/uaether.desktop"
Copy-Item -Force packaging/uaether.png "$appDir/usr/share/icons/hicolor/256x256/apps/uaether.png"
# appimagetool は AppDir 直下の <Icon>.png を見て .DirIcon を作る
Copy-Item -Force packaging/uaether.png "$appDir/uaether.png"

# Windows 側で CRLF 化していても AppRun（shebang）と desktop ファイルは LF でないと動作しない。
# .gitattributes で守られるが、作業ディレクトリを直接マウントしてビルドする場合に備えて正規化する。
$utf8NoBom = New-Object System.Text.UTF8Encoding $false
foreach ($textFile in @("$appDir/AppRun", "$appDir/uaether.desktop", "$appDir/usr/share/applications/uaether.desktop")) {
    $raw = [System.IO.File]::ReadAllText($textFile)
    [System.IO.File]::WriteAllText($textFile, ($raw -replace "`r`n", "`n"), $utf8NoBom)
}

# appimagetool は group/other 実行権限が無いファイルをエラーにする
chmod a+rx "$appDir/AppRun"
chmod a+rx "$appDir/usr/bin/$exeName"
chmod -R a+rX $appDir

if (-not $AppImageToolUrl) {
    $AppImageToolUrl = "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-$Arch.AppImage"
}
$tool = "artifacts/appimage/appimagetool-$Arch.AppImage"
if (-not (Test-Path $tool)) {
    Write-Host "appimagetool を取得します: $AppImageToolUrl"
    Invoke-WebRequest -Uri $AppImageToolUrl -OutFile $tool
}
chmod a+rx $tool

$env:ARCH = $Arch
$env:VERSION = $Version
$env:APPIMAGE_EXTRACT_AND_RUN = '1'

New-Item -ItemType Directory -Force -Path (Split-Path $Output -Parent) | Out-Null
& $tool $appDir $Output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$mb = [math]::Round(((Get-Item $Output).Length / 1MB), 1)
Write-Host "AppImage 完成: $Output ($mb MB)"
