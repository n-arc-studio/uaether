# Uaether.Host をリリース用に publish する（→ docs/RELEASE.md）
#
#   pwsh -File build/publish.ps1 -Rid win-x64   -Version 1.2.3
#   pwsh -File build/publish.ps1 -Rid linux-x64 -Version 1.2.3
#
# バージョンはタグから自動付与する（build/version.ps1）。-p:Version を渡すと
# AssemblyVersion / FileVersion / InformationalVersion に反映される。
param(
    [Parameter(Mandatory = $true)][string]$Rid,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Configuration = 'Release',
    [string]$Output = '',
    [bool]$SelfContained = $true
)

$ErrorActionPreference = "Stop"

if (-not $Output) { $Output = "artifacts/publish/$Rid" }

Write-Host "publish: Uaether.Host ($Rid, v$Version, self-contained=$SelfContained) -> $Output"

dotnet publish src/Uaether.Host/Uaether.Host.csproj `
    -c $Configuration `
    -r $Rid `
    --self-contained $SelfContained `
    -p:PublishSingleFile=false `
    -p:Version=$Version `
    -p:UseAppHost=true `
    -o $Output `
    --nologo

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = if ($Rid -like 'win-*') { 'Uaether.Host.exe' } else { 'Uaether.Host' }
if (-not (Test-Path (Join-Path $Output $exe))) {
    Write-Error "publish 出力に $exe がありません: $Output"
    exit 1
}

$count = (Get-ChildItem $Output -Recurse -File | Measure-Object).Count
$sizeMb = [math]::Round(((Get-ChildItem $Output -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB), 1)
Write-Host "publish 完了: $count ファイル / $sizeMb MB"
