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

# nuspec が `<license type="file">` のパッケージは LicenseType にファイル名が入るだけなので、
# NuGet キャッシュの実ライセンス文書を読んで SPDX 識別子に解決する。
function Resolve-FileLicense {
    param([string]$PackageName, [string]$PackageVersion)

    # Windows: %USERPROFILE%\.nuget\packages / Linux・macOS: $HOME/.nuget/packages
    $home2 = if ($IsWindows -or $env:USERPROFILE) { $env:USERPROFILE } else { $env:HOME }
    $pkgRoot = [System.IO.Path]::Combine($home2, ".nuget", "packages")
    if (-not (Test-Path $pkgRoot)) { return $null }

    $idDir = Join-Path $pkgRoot $PackageName.ToLowerInvariant()
    if (-not (Test-Path $idDir)) { return $null }

    $verDir = Get-ChildItem $idDir -Directory |
        Where-Object { $_.Name -eq $PackageVersion.ToLowerInvariant() } |
        Select-Object -First 1
    if (-not $verDir) { return $null }

    $nuspec = Get-ChildItem $verDir.FullName -Filter *.nuspec | Select-Object -First 1
    if (-not $nuspec) { return $null }

    $xml = [xml](Get-Content $nuspec.FullName -Raw)
    $ns = New-Object Xml.XmlNamespaceManager $xml.NameTable
    $ns.AddNamespace("p", "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd")
    $licNode = $xml.SelectSingleNode("//p:metadata/p:license", $ns)
    if (-not $licNode) { return $null }

    $type = $licNode.GetAttribute("type")
    if ($type -eq "expression") { return $licNode.InnerText.Trim() }
    if ($type -ne "file") { return $null }

    # `<license type="file">path/LICENSE.txt</license>` のように要素内容がパス
    $rel = $licNode.InnerText
    if ([string]::IsNullOrWhiteSpace($rel)) { $rel = $licNode.GetAttribute("file") }
    if ([string]::IsNullOrWhiteSpace($rel)) { return $null }
    $rel = $rel.Trim()

    $licFile = [System.IO.Path]::Combine($verDir.FullName, ($rel -split '/'))
    if (-not (Test-Path $licFile)) { return $null }

    $text = Get-Content $licFile -Raw

    # LGPL は GPL の本文を附属文書として含むため、必ず GPL より先に判定する
    if ($text -match "GNU LESSER GENERAL PUBLIC LICENSE") {
        if ($text -match "version\s*2\.1") { return "LGPL-2.1" }
        return "LGPL-3.0"
    }
    if ($text -match "GNU AFFERO GENERAL PUBLIC LICENSE") { return "AGPL-3.0" }
    if ($text -match "GNU GENERAL PUBLIC LICENSE") {
        if ($text -match "version\s*3") { return "GPL-3.0" }
        return "GPL-2.0"
    }
    if ($text -match "Mozilla Public License") { return "MPL-2.0" }
    if ($text -match "Apache License[\s\S]*Version 2\.0") { return "Apache-2.0" }
    # OPC Foundation MIT 等は改行・空白で区切られるため \s+ にする
    if ($text -match "Permission is hereby granted,\s*free of charge") { return "MIT" }
    if ($text -match "ISC License") { return "ISC" }
    if ($text -match "Redistribution and use in source and binary forms") {
        if ($text -match "Neither the name") { return "BSD-3-Clause" }
        return "BSD-2-Clause"
    }
    if ($text -match "UNLICENSE" -or $text -match "CC0-1\.0") { return "Public Domain" }
    return $null
}

New-Item -ItemType Directory -Path (Split-Path $Output -Parent) -Force | Out-Null

# 前回の実行で残った出力を消す。残しているとツールが失敗しても成功と誤判定する
Remove-Item $Output -Force -ErrorAction SilentlyContinue

Write-Host "Resolving package licenses ..."
dotnet tool restore | Out-Null
dotnet project-licenses --input . --json --outfile $Output

if (-not (Test-Path $Output)) {
    Write-Error "license 出力が生成されませんでした: $Output（dotnet project-licenses が失敗しています。csproj の XML / エンコーディングを確認してください）"
    exit 1
}

$packages = Get-Content $Output -Raw | ConvertFrom-Json
$violations = [System.Collections.Generic.List[object]]::new()
$unknown = [System.Collections.Generic.List[object]]::new()

foreach ($pkg in $packages) {
    $name = $pkg.PackageName
    $lic = [string]$pkg.LicenseType
    if ([string]::IsNullOrWhiteSpace($lic)) { $lic = [string]$pkg.LicenseUrl }

    # "LICENSE.txt" のようなファイル名しか返らない場合は実文書から解決する
    if ($lic -notmatch '[A-Za-z]{3}' -or $lic -like "*.txt" -or $lic -like "*.md") {
        $resolved = Resolve-FileLicense -PackageName $name -PackageVersion ([string]$pkg.PackageVersion)
        if ($resolved) { $lic = $resolved }
    }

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

# npm 依存（React SPA、→ Issue #53 / B3）。package-lock.json の packages エントリの
# license フィールド（SPDX 識別子）を同じ許容 / 禁止一覧で検証する。
$npmLock = Join-Path $PSScriptRoot ".." web spa package-lock.json
if (Test-Path $npmLock) {
    # package-lock はキループが大きい上、名前空間付きパッケージでキー名が衝突しうるためハッシュテーブルで読む
    $lock = Get-Content $npmLock -Raw | ConvertFrom-Json -AsHashtable
    foreach ($path in $lock['packages'].Keys) {
        if ([string]::IsNullOrEmpty($path)) { continue }   # ルートエントリ（アプリ自体）は除外
        $name = Split-Path ($path -replace '/', [IO.Path]::DirectorySeparatorChar) -Leaf
        $lic = [string]$lock['packages'][$path]['license']
        if ([string]::IsNullOrWhiteSpace($lic)) {
            $unknown.Add([pscustomobject]@{ Package = "npm:$name"; License = "(不明)" })
            continue
        }

        $forbiddenHit = $null
        foreach ($f in $Forbidden) {
            if ($lic -like "*LGPL*") { continue }
            if ($lic -like "*$f*") { $forbiddenHit = $f; break }
        }
        if ($forbiddenHit) {
            $violations.Add([pscustomobject]@{ Package = "npm:$name"; License = $lic; Matched = $forbiddenHit })
            continue
        }

        $allowedHit = $false
        foreach ($a in $Allowed) {
            if ($lic -like "*$a*") { $allowedHit = $true; break }
        }
        if (-not $allowedHit) {
            $unknown.Add([pscustomobject]@{ Package = "npm:$name"; License = $lic })
        }
    }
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

Write-Host "`nライセンスチェック合格（$($packages.Count) 依存 + npm）" -ForegroundColor Green
