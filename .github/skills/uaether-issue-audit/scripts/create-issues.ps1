#!/usr/bin/env pwsh
# GitHub Issues を JSON 定義ファイルから一括起票するスクリプト。
# 使い方:
#   pwsh -File .github/skills/uaether-issue-audit/scripts/create-issues.ps1 `
#        -DefinitionsFile $env:TEMP\uaether-issues.json
#
# 定義ファイルの形式(配列):
#   [ { "title": "...", "labels": ["uaether:grpc"], "body": "..." } ]

param(
    [Parameter(Mandatory = $true)]
    [string]$DefinitionsFile,

    [string]$Repo = "n-arc-studio/uaether"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not (Test-Path $DefinitionsFile)) {
    throw "定義ファイルが見つかりません: $DefinitionsFile"
}

$definitions = Get-Content -Path $DefinitionsFile -Raw -Encoding utf8 | ConvertFrom-Json
if (-not $definitions -or $definitions.Count -eq 0) {
    throw "定義ファイルに Issue が含まれていません: $DefinitionsFile"
}

foreach ($def in $definitions) {
    if (-not $def.title) {
        throw "title が未設定の定義があります: $($def | ConvertTo-Json -Compress)"
    }

    # 本文を一時ファイルに UTF-8 で書き出す(インライン --body は日本語・改行で壊れやすい)
    $bodyFile = Join-Path $env:TEMP "uaether-issue-body.md"
    $body = if ($def.body) { $def.body } else { "" }
    Set-Content -Path $bodyFile -Value $body -Encoding utf8NoBOM

    $argList = @(
        "issue", "create",
        "--repo", $Repo,
        "--title", $def.title,
        "--body-file", $bodyFile
    )
    if ($def.labels) {
        $argList += @("--label", ($def.labels -join ","))
    }

    Write-Host "Creating: $($def.title)"
    & gh @argList
    if ($LASTEXITCODE -ne 0) {
        throw "Issue 作成に失敗しました: $($def.title) (exit=$LASTEXITCODE)"
    }
}

Write-Host "完了: $($definitions.Count) 件を作成しました。"
