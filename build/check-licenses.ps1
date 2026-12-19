# uaether ライセンスチェック（→ LICENSE_POLICY.md / docs/DESIGN.md §7.0）
#
# 禁止ライセンスが混入したらビルドを失敗させる。
# 使用ツール：dotnet-project-licenses（MIT）。CI とローカルの両で実行できる。
#
#   dotnet tool restore
#   pwsh -File build/check-licenses.ps1
param(
    [string]$Output = "artifacts/licenses.json"
)

$ErrorActionPreference = "Stop"

# 許容ライセンス識別子（LICENSE_POLICY.md と一致させること）
$Allowed = @(
    "MIT", "BSD-2", "BSD-3", "BSD", "ISC",
    "Apache-2.0", "Apache 2.0",
    "MPL-2.0",
    "LGPL-2.1", "LGPL-3.0",
    "OFL-1.1", "SIL OFL 1.1",
    "Unicode-DFS", "Unicode",
    "PostgreSQL",   # BSD 系パーミッシブ（Npgsql 等、→ §8.5.2）
    "CC-BY-4.0",
    "Public Domain", "Unlicense"
)

# 禁止ライセンス識別子
$Forbidden = @(
    "GPL-2.0", "GPL-3.0", "GPL", "AGPL",
    "SSPL", "BSL-1.0", "BUSL", "FairSource", "Commons-Clause"
)

New-Item -ItemType Directory -Path (Split-Path $Output -Parent) -Force | Out-Null

Write-Host "Resolving package licenses ..."
dotnet tool restore | Out-Null
dotnet project-licenses --input . --json --outfile $Output | Out-Null

if (-not (Test-Path $Output)) {
    Write-Error "license 出力が生成されませんでした: $Output"
    exit 1
}

$packages = Get-Content $Output -Raw | ConvertFrom-Json
$violations = [System.Collections.Generic.List[object]]::new()
$unknown = [System.Collections.Generic.List[object]]::new()

foreach ($pkg in $packages) {
    $name = $pkg.PackageName
    $lic = [string]$pkg.LicenseType
    if ([string]::IsNullOrWhiteSpace($lic)) { $lic = [string]$pkg.LicenseUrl }

    $forbiddenHit = $null
    foreach ($f in $Forbidden) {
        # LGPL は動的リンク条件下で許容するため GPL にマッチしても除外する
        if ($lic -like "*LGPL*") { continue }
        if ($lic -like "*$f*") { $forbiddenHit = $f; break }
    }
    if ($forbiddenHit) {
        $violations.Add([pscustomobject]@{ Package = $name; License = $lic; Matched = $forbiddenHit })
        continue
    }

    $allowedHit = $false
    foreach ($a in $Allowed) {
        if ($lic -like "*$a*") { $allowedHit = $true; break }
    }
    if (-not $allowedHit) {
        $unknown.Add([pscustomobject]@{ Package = $name; License = $lic })
    }
}

# InvariantGlobalization=true は多言語対応を壊すため禁止（→ §12.7 / LICENSE_POLICY.md ルール 7）
$badGlobalization = Get-ChildItem -Recurse -Include *.csproj, Directory.Build.props |
    Where-Object { (Get-Content $_.FullName -Raw) -match '<InvariantGlobalization>\s*true\s*</InvariantGlobalization>' }
foreach ($f in $badGlobalization) {
    $violations.Add([pscustomobject]@{ Package = $f.FullName; License = "InvariantGlobalization=true"; Matched = "policy" })
}

if ($unknown.Count -gt 0) {
    Write-Host "`n=== 要確認（許容一覧にないライセンス）===" -ForegroundColor Yellow
    $unknown | Format-Table -AutoSize | Out-String | Write-Host
    Write-Host "LICENSE_POLICY.md の許容一覧に追記するか、依存を外してください。"
}

if ($violations.Count -gt 0) {
    Write-Host "`n=== 禁止ライセンス混入 ===" -ForegroundColor Red
    $violations | Format-Table -AutoSize | Out-String | Write-Host
    Write-Error "ライセンスポリシー違反: $($violations.Count) 件（→ LICENSE_POLICY.md）"
    exit 1
}

Write-Host "`nライセンスチェック合格（$($packages.Count) 依存）" -ForegroundColor Green
