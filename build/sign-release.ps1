# リリース成果物のチェックサムと配信マニフェスト（Ed25519 署名）を作る（→ docs/RELEASE.md）
#
#   pwsh -File build/sign-release.ps1 -AssetsDir artifacts/release -Version 1.2.3 -Channel stable `
#        -Tag v1.2.3 -PrivateKeyPath $env:UAETHER_UPDATE_SIGNING_KEY_FILE
#
# 生成物（AssetsDir 内）:
#   SHA256SUMS.txt                 … 全成果物の SHA-256（sha256sum -c 互換）
#   update-manifest.json           … schemas/update-manifest.schema.json 準拠。RFC 8785 (JCS) 正規化済みバイト列を署名対象とする
#   update-manifest.sig            … update-manifest.json の Ed25519 署名（バイナリ）
#   uaether-update-public.pem      … 検証用公開鍵（秘密鍵が指定されたときだけ出力）
#
# 秘密鍵の作り方（1 回だけ）:
#   openssl genpkey -algorithm ed25519 -out uaether-update-private.pem
#   openssl pkey -in uaether-update-private.pem -pubout -out uaether-update-public.pem
#   → 秘密鍵はリポジトリシークレット UAETHER_UPDATE_SIGNING_KEY（PEM 本体）に登録する
param(
    [Parameter(Mandatory = $true)][string]$AssetsDir,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$Channel = 'stable',
    [string]$Repo = 'n-arc-studio/uaether',
    [string]$PrivateKeyPath = '',
    [string]$NotesFile = ''
)

$ErrorActionPreference = "Stop"

# ---------- JCS (RFC 8785) 正規化 JSON ----------
# 署名対象が再シリアライズ差で壊れないよう、キーを序数順・空白なし・非 ASCII は UTF-8 のまま出力する。
function ConvertTo-CanonicalJsonString {
    param([string]$Value)

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    foreach ($ch in $Value.ToCharArray()) {
        $code = [int]$ch
        if ($ch -eq '"') { [void]$sb.Append('\"') }
        elseif ($ch -eq '\') { [void]$sb.Append('\\') }
        elseif ($code -eq 8) { [void]$sb.Append('\b') }
        elseif ($code -eq 12) { [void]$sb.Append('\f') }
        elseif ($code -eq 10) { [void]$sb.Append('\n') }
        elseif ($code -eq 13) { [void]$sb.Append('\r') }
        elseif ($code -eq 9) { [void]$sb.Append('\t') }
        elseif ($code -lt 32) { [void]$sb.Append('\u' + $code.ToString('x4')) }
        else { [void]$sb.Append($ch) }
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function ConvertTo-CanonicalJson {
    param($Value)

    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { return $(if ($Value) { 'true' } else { 'false' }) }
    if ($Value -is [byte] -or $Value -is [int] -or $Value -is [int64] -or $Value -is [long]) { return [string]$Value }
    if ($Value -is [string]) { return ConvertTo-CanonicalJsonString $Value }

    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys | ForEach-Object { [string]$_ })
        [Array]::Sort($keys, [System.StringComparer]::Ordinal)
        $parts = foreach ($k in $keys) {
            if ($null -eq $Value[$k]) { continue }
            (ConvertTo-CanonicalJsonString $k) + ':' + (ConvertTo-CanonicalJson $Value[$k])
        }
        return '{' + ($parts -join ',') + '}'
    }

    if ($Value -is [System.Collections.IEnumerable]) {
        return '[' + ((@($Value) | ForEach-Object { ConvertTo-CanonicalJson $_ }) -join ',') + ']'
    }

    # PSCustomObject（[pscustomobject]@{...}）
    $names = @($Value.PSObject.Properties | Where-Object { $null -ne $_.Value } | ForEach-Object { $_.Name })
    [Array]::Sort($names, [System.StringComparer]::Ordinal)
    $parts = foreach ($n in $names) {
        (ConvertTo-CanonicalJsonString $n) + ':' + (ConvertTo-CanonicalJson $Value.$n)
    }
    return '{' + ($parts -join ',') + '}'
}

# ---------- 成果物スキャン ----------
$skipNames = @('SHA256SUMS.txt', 'update-manifest.json', 'update-manifest.sig', 'uaether-update-public.pem')
$assets = Get-ChildItem $AssetsDir -File | Where-Object { $skipNames -notcontains $_.Name } |
    Sort-Object -Property Name

if (-not $assets) {
    Write-Error "成果物がありません: $AssetsDir"
    exit 1
}

Write-Host "成果物 $($assets.Count) 件の SHA-256 を計算します ..."
$records = foreach ($f in $assets) {
    $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    [pscustomobject]@{
        Name   = $f.Name
        Size   = $f.Length
        Sha256 = $hash
    }
}

# sha256sum -c 互換の書式（ハッシュ 2 ブランク 相対パス）
$utf8NoBom = New-Object System.Text.UTF8Encoding $false
$sums = ($records | ForEach-Object { "{0}  {1}" -f $_.Sha256, $_.Name }) -join "`n"
[System.IO.File]::WriteAllText((Join-Path $AssetsDir 'SHA256SUMS.txt'), $sums + "`n", $utf8NoBom)
Write-Host "  -> SHA256SUMS.txt"

# ---------- 配信マニフェスト ----------
function Get-ComponentId {
    param([string]$FileName)

    if ($FileName -like '*.msi') { return 'uaether-gateway-win-x64-msi' }
    if ($FileName -like '*.AppImage') { return 'uaether-gateway-linux-x64-appimage' }
    # それ以外はファイル名から作れる範囲で ID にする（スキーマは ^[a-z0-9.-]+$）
    $id = ($FileName -replace '[^A-Za-z0-9.-]', '-').ToLowerInvariant()
    return "uaether-$id"
}

$baseDownloadUrl = "https://github.com/$Repo/releases/download/$Tag"
$components = foreach ($r in $records) {
    if ($r.Name -notlike '*.msi' -and $r.Name -notlike '*.AppImage') { continue }
    [pscustomobject]@{
        id              = Get-ComponentId $r.Name
        version         = $Version
        description     = "uaether gateway $Version"
        requiresRestart = $true
        rollbackPolicy  = 'automatic'
        files           = @([pscustomobject]@{
                path        = $r.Name
                size        = $r.Size
                sha256      = $r.Sha256
                downloadUrl = "$baseDownloadUrl/$($r.Name)"
                executable  = $true
            })
    }
}

if (-not $components) {
    Write-Warning "マニフェストに載せる成果物（.msi / .AppImage）がありません"
    exit 0
}

$notes = [ordered]@{
    en = "uaether $Version ($Channel). Docker image: ghcr.io/$Repo" + ":" + $Version
    ja = "uaether $Version（$Channel）。Docker イメージ: ghcr.io/$Repo" + ":" + $Version
}
if ($NotesFile -and (Test-Path $NotesFile)) {
    $notes = (Get-Content $NotesFile -Raw | ConvertFrom-Json)
}

$manifest = [ordered]@{
    schemaVersion = '1.0'
    channel       = $Channel
    releaseId     = $Version
    publishedAt   = ([DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"))
    notes         = $notes
    components    = @($components)
    selfCheck     = [ordered]@{
        requiredEndpoints = @('/healthz', '/readyz', '/metrics')
        maxStartupSeconds = 120
        bootLoopThreshold = 3
    }
}

# ---------- 署名 ----------
if (-not $PrivateKeyPath -or -not (Test-Path $PrivateKeyPath)) {
    Write-Warning "秘密鍵が未指定のため署名付きマニフェストは生成しません（UAETHER_UPDATE_SIGNING_KEY を設定してください）"
    exit 0
}

$pubDer = Join-Path $AssetsDir 'uaether-update-public.der'
& openssl pkey -in $PrivateKeyPath -pubout -outform DER -out $pubDer
if ($LASTEXITCODE -ne 0) { Write-Error "公開鍵の導出に失敗しました"; exit 1 }
& openssl pkey -in $PrivateKeyPath -pubout -out (Join-Path $AssetsDir 'uaether-update-public.pem')
if ($LASTEXITCODE -ne 0) { Write-Error "公開鍵の導出に失敗しました"; exit 1 }

$sha256 = [System.Security.Cryptography.SHA256]::Create()
$keyId = (([System.BitConverter]::ToString($sha256.ComputeHash([System.IO.File]::ReadAllBytes($pubDer)))) -replace '-', '').Substring(0, 16).ToLowerInvariant()
Remove-Item $pubDer -Force

$manifest.signature = [ordered]@{
    algorithm     = 'Ed25519'
    keyId         = $keyId
    signatureFile = 'update-manifest.sig'
    signedPayload = 'canonical-json'
}

$manifestPath = Join-Path $AssetsDir 'update-manifest.json'
$canonical = ConvertTo-CanonicalJson $manifest
[System.IO.File]::WriteAllText($manifestPath, $canonical + "`n", $utf8NoBom)
Write-Host "  -> update-manifest.json (keyId=$keyId)"

# 署名対象は改行を含まない正規化 JSON のバイト列（検証時も同じバイト列を作る）
$payloadPath = Join-Path $AssetsDir 'update-manifest.payload'
[System.IO.File]::WriteAllText($payloadPath, $canonical, $utf8NoBom)

$sigPath = Join-Path $AssetsDir 'update-manifest.sig'
& openssl pkeyutl -sign -inkey $PrivateKeyPath -rawin -in $payloadPath -out $sigPath
if ($LASTEXITCODE -ne 0) { Write-Error "署名に失敗しました（OpenSSL 3 系が必要）"; exit 1 }

# 生成した署名をその場で検証する（CI で壊れた鍵を検出する）
& openssl pkeyutl -verify -pubin -inkey (Join-Path $AssetsDir 'uaether-update-public.pem') -rawin -in $payloadPath -sigfile $sigPath |
    ForEach-Object { Write-Host "  verify: $_" }
$verifyCode = $LASTEXITCODE
Remove-Item $payloadPath -Force
if ($verifyCode -ne 0) { Write-Error "署名の検証に失敗しました"; exit 1 }

Write-Host "署名完了（公開鍵: uaether-update-public.pem）"
