#!/usr/bin/env pwsh
# uaether の一括検証: restore -> build -> test -> license
# 使い方: pwsh -File .github/skills/uaether-dev/scripts/verify.ps1 [-SkipLicense]

param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')),
    [switch]$SkipLicense
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$sln = Join-Path $RepoRoot 'uaether.slnx'
if (-not (Test-Path $sln)) {
    throw "ソリューションが見つかりません: $sln"
}

function Invoke-Step {
    param([string]$Name, [scriptblock]$Body)
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Body
    if ($LASTEXITCODE -ne 0) {
        throw "$Name が失敗しました (exit=$LASTEXITCODE)"
    }
}

Push-Location $RepoRoot
try {
    Invoke-Step 'restore' { dotnet restore $sln }
    Invoke-Step 'build (Release)' { dotnet build $sln -c Release --no-restore }
    Invoke-Step 'test (Release)' { dotnet test $sln -c Release --no-build }
    if (-not $SkipLicense) {
        Invoke-Step 'license' { pwsh -File (Join-Path $RepoRoot 'build/check-licenses.ps1') }
    }
}
finally {
    Pop-Location
}

Write-Host '検証完了: すべて成功' -ForegroundColor Green
