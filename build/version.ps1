# タグ / バージョン文字列からリリース情報を算出する（→ docs/RELEASE.md）
#
#   pwsh -File build/version.ps1 -Ref v1.2.3-beta.1
#
# GitHub Actions では $env:GITHUB_OUTPUT に outputs を書き出す。
#   version      … SemVer（v 除去）。dotnet publish の -p:Version に渡す
#   msi_version  … MSI の ProductVersion（major.minor.patch のみ可）
#   major / minor … Docker タグ用
#   channel      … stable / beta（配信マニフェストのチャネル、→ schemas/update-manifest.schema.json）
#   prerelease   … true / false（GitHub Release の prerelease フラグ）
#   tag          … GitHub Release に使うタグ名
param(
    [Parameter(Mandatory = $true)][string]$Ref
)

$ErrorActionPreference = "Stop"

$tag = $Ref.Trim()
if ($tag -notlike 'v*') { $tag = "v$tag" }

$semVer = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-([0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*))?(\+([0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*))?$'
if ($tag.Substring(1) -notmatch $semVer) {
    Write-Error "タグ '$Ref' は v<major>.<minor>.<patch>[-<prerelease>] 形式ではありません（例: v1.2.3 / v1.2.3-beta.1）"
    exit 1
}

$version = $tag.Substring(1)
# ビルドメタデータ（+...）とプレリリース（-...）を取り除いた本体が MSI の ProductVersion
$msiVersion = ((($version -split '\+')[0]) -split '-')[0]
$prerelease = ''
if (($version -split '\+')[0] -match '-([0-9A-Za-z.-]+)$') { $prerelease = $Matches[1] }

$parts = $msiVersion -split '\.'
foreach ($p in $parts) {
    # MSI の ProductVersion は 1-65535。超えるメジャー/マイナーは MSI で表現できない
    if ([int]$p -gt 65535) {
        Write-Error "MSI の ProductVersion は 65535 までです: $msiVersion"
        exit 1
    }
}

$channel = 'stable'
$isPrerelease = 'false'
if ($prerelease) {
    $channel = 'beta'
    if ($prerelease -like 'alpha*' -or $prerelease -like 'canary*' -or $prerelease -like 'dev*') { $channel = 'canary' }
    $isPrerelease = 'true'
}

$out = [ordered]@{
    version    = $version
    msi_version = $msiVersion
    major      = $parts[0]
    minor      = $parts[1]
    prerelease = $prerelease
    channel    = $channel
    is_prerelease = $isPrerelease
    tag        = $tag
}

foreach ($k in $out.Keys) {
    Write-Host ("{0} = {1}" -f $k, $out[$k])
    if ($env:GITHUB_OUTPUT) {
        # BOM なしで追記する（Windows PowerShell 5.1 の -Encoding UTF8 は BOM を付けるため）
        [System.IO.File]::AppendAllText($env:GITHUB_OUTPUT, ("{0}={1}`n" -f $k, $out[$k]), (New-Object System.Text.UTF8Encoding $false))
    }
}
