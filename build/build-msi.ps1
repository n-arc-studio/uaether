# WiX Toolset で Windows インストーラー（MSI）をビルドする（→ docs/RELEASE.md）
#
#   pwsh -File build/build-msi.ps1 -PublishDir artifacts/publish/win-x64 -Version 1.2.3 -Output artifacts/release/uaether-1.2.3-win-x64.msi
#
# -Version には MSI の ProductVersion（major.minor.patch のみ）を渡す。build/version.ps1 の msi_version。
param(
    [Parameter(Mandatory = $true)][string]$PublishDir,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Output,
    [string]$WixVersion = '7.0.1'
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path (Join-Path $PublishDir 'Uaether.Host.exe'))) {
    Write-Error "publish 出力が見つかりません: $PublishDir（先に build/publish.ps1 -Rid win-x64 を実行する）"
    exit 1
}

# --- wix CLI を解決（無ければ dotnet tool でインストール） ---
$wixExe = (Get-Command wix -ErrorAction SilentlyContinue).Source
if (-not $wixExe) {
    $candidate = Join-Path $env:USERPROFILE '.dotnet\tools\wix.exe'
    if (-not (Test-Path $candidate)) {
        Write-Host "wix CLI をインストールします (--version $WixVersion)"
        dotnet tool install --global wix --version $WixVersion
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    if (-not (Test-Path $candidate)) {
        Write-Error "wix.exe が見つかりません: $candidate"
        exit 1
    }
    $wixExe = $candidate
}
Write-Host "wix: & $wixExe"

# WiX v4 以降は Open Source Maintenance Fee (OSMF) EULA の同意が必須。
# OSS・小規模組織は無料だが、同意しないとビルドが WIX7015 で落ちる（https://wixtoolset.org/osmf/）。
# 同意したくない場合は WiX v3 系（candle/light）に差し替える。
$eulaId = "wix$($WixVersion.Split('.')[0])"
& $wixExe eula accept $eulaId
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# UI ダイアログ（インストール先選択）用の拡張。既にインストール済みなら非ゼロを返すので成り行きに任せる。
& $wixExe extension add -g "WixToolset.UI.wixext/$WixVersion" 2>&1 | ForEach-Object { Write-Host $_ }

New-Item -ItemType Directory -Force -Path (Split-Path $Output -Parent) | Out-Null

# bindpath は .wxs の配置ディレクトリ基準で解決されるため、必ず絶対パスで渡す
$publishAbs = (Resolve-Path $PublishDir).Path
$repoAbs = (Resolve-Path '.').Path

& $wixExe build packaging/windows/uaether.wxs `
    -arch x64 `
    -bindpath "publish=$publishAbs" `
    -bindpath "repo=$repoAbs" `
    -d "Version=$Version" `
    -ext WixToolset.UI.wixext `
    -loc packaging/windows/Package.ja-jp.wxl `
    -intermediateFolder "artifacts/msi/obj" `
    -pdbtype none `
    -dcl high `
    -o $Output

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# ICE で MSI を検証する。ICE38 は per-machine 構成で ProgramMenuFolder を
# ユーザープロファイル配置と誤検知するため抑制する（→ packaging/windows/uaether.wxs）
& $wixExe msi validate $Output -sice ICE38
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$mb = [math]::Round(((Get-Item $Output).Length / 1MB), 1)
Write-Host "MSI 完成: $Output ($mb MB)"
