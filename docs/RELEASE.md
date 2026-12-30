# uaether リリース / 配布

タグ 1 本から Windows MSI・Linux AppImage・Docker イメージを自動生成し、チェックサムと
Ed25519 署名付き配信マニフェストを添付する。設計上の位置づけは
[DESIGN.md](DESIGN.md) Phase 7「自動配信・アップデート（OTA）」。

## 配布形態

| 形態 | ファイル | 対象 | 備考 |
| --- | --- | --- | --- |
| Windows インストーラー | `uaether-<version>-win-x64.msi` | Windows 10/11 x64 | per-machine。Windows サービス `uaether` を登録 |
| Linux 単一ファイル | `uaether-<version>-linux-x86_64.AppImage` | Linux x86_64 | FUSE が無い環境は `--appimage-extract-and-run` |
| コンテナイメージ | `ghcr.io/n-arc-studio/uaether:<version>` | linux/amd64 | `latest` は安定版タグのみ |
| 検証用 | `SHA256SUMS.txt` | 全成果物 | `sha256sum -c` 互換 |
| 自動更新 | `update-manifest.json` / `.sig` / `uaether-update-public.pem` | → [schemas/update-manifest.schema.json](../schemas/update-manifest.schema.json) | Ed25519 署名 |

サポートする CPU アーキテクチャは **amd64 のみ**。ARM は未検証のため配布しない。

## タグ運用

`v<major>.<minor>.<patch>[-<prerelease>]` を push すると `Release` ワークフローが走る。
バージョン番号はすべてタグから自動付与し、リポジトリにバージョン定数は置かない。

| タグ | MSI ProductVersion | チャネル | GitHub Release | Docker タグ |
| --- | --- | --- | --- | --- |
| `v1.2.3` | `1.2.3` | `stable` | 通常 | `1.2.3` / `1.2` / `1` / `latest` |
| `v1.2.3-beta.1` | `1.2.3` | `beta` | prerelease | `1.2.3-beta.1` / `1.2` / `1` |
| `v1.2.3-alpha.1` | `1.2.3` | `canary` | prerelease | `1.2.3-alpha.1` / `1.2` / `1` |

- MSI の `ProductVersion` は 3 部分・各 65535 まで。超えるタグはビルドで失敗する。
- `build/version.ps1` がタグを解析して `version` / `msi_version` / `channel` / `is_prerelease` を出す。
- `workflow_dispatch` でも同じパイプラインを走らせられる（その場合、ghcr へは push せず
  ドラフトリリースまでを生成する）。

### ワークフロー

- [.github/workflows/release.yml](../.github/workflows/release.yml) … `version` → `test` / `msi` / `appimage` / `docker` → `release`
- `test` ジョブは [CI](../.github/workflows/ci.yml) を `uses:` で再利用する（ビルド・テスト・ライセンス・スキーマ検証）
- Docker は **ビルド → コンテナ起動スモークテスト → push** の順。スモークテストに失敗したら push しない
- `release` ジョブが `build/sign-release.ps1` でチェックサムと署名付きマニフェストを作り、`gh release create` する

## 初回セットアップ（1 回だけ）

### 1. 更新署名鍵を作る

```powershell
openssl genpkey -algorithm ed25519 -out uaether-update-private.pem
openssl pkey -in uaether-update-private.pem -pubout -out uaether-update-public.pem
```

秘密鍵（PEM 本体）をリポジトリシークレット **`UAETHER_UPDATE_SIGNING_KEY`** に登録する。
公開鍵はリリース成果物として配布される。この鍵は**更新しない限り永久に使い回す**
（作り直すと既存ゲートウェイの検証が通らなくなる）。

鍵が未設定でもパイプラインは走る（署名付きマニフェストは作らず警告のみ）。

### 2. ghcr.io への push

リポジトリの Packages に書き込めればよい。ワークフローは `GITHUB_TOKEN` を使うので
追加のシークレットは不要。公開リポジトリなら `latest` も匿名で pull できる。

## インストール

### Windows

MSI を実行してインストールすると、次のものが配置される。

| 配置先 | 内容 |
| --- | --- |
| `C:\Program Files\uaether\` | 実行ファイル（.NET 10 自己完結） |
| `C:\ProgramData\uaether\` | 監査ログ・秘密情報・NodeId マップ・PKI・データ保護キー |
| Windows サービス `uaether` | 自動開始。失敗時は 10 秒間隔で 3 回再起動 |

- 管理者権限で実行する（per-machine インストール）。
- インストール後、Web UI は `http://localhost:5000`、OPC UA は `opc.tcp://localhost:4840/uaether`。
- バージョンアップは新しい MSI を当てるだけで旧版がアンインストールされる
  （`UpgradeCode` は固定。変更すると旧版が外せなくなる）。
- 設定は `C:\Program Files\uaether\appsettings.json`。サービスは
  `sc start uaether` / `sc stop uaether` で操作する。

### Linux

```bash
chmod +x uaether-<version>-linux-x86_64.AppImage
./uaether-<version>-linux-x86_64.AppImage
```

データは `${XDG_DATA_HOME:-~/.local/share}/uaether` に置かれる。置き場を変えたいときは
`UAETHER_DATA_HOME` を指定する。

```bash
UAETHER_DATA_HOME=/var/lib/uaether ./uaether-<version>-linux-x86_64.AppImage
```

FUSE が無いコンテナや CI では `--appimage-extract-and-run` を付ける。

systemd で動かす例:

```ini
[Service]
ExecStart=/opt/uaether/uaether-1.2.3-linux-x86_64.AppImage --appimage-extract-and-run
Environment=UAETHER_DATA_HOME=/var/lib/uaether
Restart=on-failure
```

### Docker

```bash
docker run -d --name uaether \
  -p 5000:5000 -p 4840:4840 \
  -v uaether-data:/app/data \
  ghcr.io/n-arc-studio/uaether:1.2.3
```

- データは `/app/data` に集約される（ボリュームかバインドマウントで永続化する）
- コンテナ内は非 root（`app` ユーザー）。`HEALTHCHECK` は `/healthz` を見る
- OPC UA の待ち受けは `opc.tcp://0.0.0.0:4840/uaether`。クライアント表示用の URI を
  変えたいときは `Uaether__Server__BaseAddresses__0` を上書きする

## 設定ファイルとデータの探索規則

Windows サービスはカレントディレクトリが `C:\Windows\System32`、AppImage は起動時の任意
ディレクトリになる。そのため既定値はカレントディレクトリ基準ではなく、次の規則で解決する。

| 項目 | 解決先 |
| --- | --- |
| `appsettings.json`（コンテンツルート） | カレントに無いときは実行ファイルのディレクトリ |
| データルート | `Uaether:DataRoot`（環境変数 `Uaether__DataRoot`）＞<br>Windows サービス: `C:\ProgramData\uaether` ＞ `{実行ファイルのディレクトリ}/data` |
| 相対パスで書かれたデータ設定 | データルートからの相対 |
| 絶対パスで書かれたデータ設定 | そのまま |

データルート配下に置かれるのは、監査ログ（`audit.db`）、NodeId マップ（`nodeidmap.json`）、
秘密情報の鍵とストア（`uaether.key` / `secrets.json`）、証明書信頼ストア
（`cert-trustlist.json`）、PKI（`pki/`）、ASP.NET Core データ保護キー（`dp-keys/`）、
イベント履歴（`Uaether:Server:EventHistoryPath` を設定した場合）である。

対象キーは `Uaether:Audit:Path` / `Uaether:AddressSpace:NodeIdMapPath` /
`Uaether:Security:KeyFilePath` / `Uaether:Security:SecretStorePath` /
`Uaether:Security:CertificateTrustListPath` / `Uaether:Server:PkiRootPath` /
`Uaether:Server:EventHistoryPath`。

AppImage では `AppRun` が `Uaether__DataRoot` を `UAETHER_DATA_HOME`
（未指定なら `${XDG_DATA_HOME:-~/.local/share}/uaether`）に設定して起動する。Docker イメージは
`Uaether__DataRoot=/app/data` を設定している。データ保護キーはユーザープロファイル配下の
既定位置ではなくデータルートに置くため、コンテナの再作成・サービス再起動でも
Antiforgery トークンや認証クッキーが無効化されない。

> Linux ではデータ保護キーは平文で保存される（`No XML encryptor configured` の警告）。
> ファイルパーミッションは 0600 になるが、ホストのファイル読み取り権限を信頼する前提になる。
> 厳格化する場合は HSM / KMS を使うデータ保護プロバイダを検討する。

## 成果物の検証

```bash
sha256sum -c SHA256SUMS.txt
```

配信マニフェストの署名検証（`update-manifest.json` の改ざん検知）:

```bash
# 署名対象は RFC 8785 (JCS) で正規化した JSON のバイト列そのもの（ファイル末尾の改行は署名対象外）
head -c -1 update-manifest.json > payload
openssl pkeyutl -verify -pubin -inkey uaether-update-public.pem -rawin -in payload -sigfile update-manifest.sig
```

`keyId` は公開鍵 DER の SHA-256 先頭 16 桁。`update-manifest.json` は正規化済みのバイト列で
そのまま書き出されているため、再シリアライズせずに検証できる。

## ローカルでビルドする

```powershell
pwsh -File build/version.ps1      -Ref v1.2.3
pwsh -File build/publish.ps1      -Rid win-x64 -Version 1.2.3
pwsh -File build/build-msi.ps1    -PublishDir artifacts/publish/win-x64 -Version 1.2.3 `
     -Output artifacts/release/uaether-1.2.3-win-x64.msi
```

AppImage は Linux 上で作る（Windows からは作れない）。

```bash
pwsh -File build/publish.ps1 -Rid linux-x64 -Version 1.2.3
pwsh -File build/build-appimage.ps1 -PublishDir artifacts/publish/linux-x64 -Version 1.2.3 \
     -Output artifacts/release/uaether-1.2.3-linux-x86_64.AppImage
```

MSI の検証はインストールしなくてもできる。

```powershell
wix msi validate artifacts/release/uaether-1.2.3-win-x64.msi -sice ICE38
```

## つまずきポイント

| 現象 | 対処 |
| --- | --- |
| WiX が `WIX7015` で止まる | WiX v4 以降は Open Source Maintenance Fee の同意が必要。`build/build-msi.ps1` が `wix eula accept wix7` を自動実行する（CI も同じ）。`--acceptEula` は使えない |
| MSI が 0.2 MB しかない | `<MediaTemplate EmbedCab="yes" />` がないと cab が分離する |
| `!(bindpath.x)` が展開されない | `-bindpath` には**絶対パス**を渡す（相対は .wxs の配置先基準に解決される）。`File/@Source` 内はバックスラッシュ区切りのみ展開 |
| ICE38 が per-machine で失敗する | per-machine では `ProgramMenuFolder` を使えないという誤検知。`-sice ICE38` で抑える |
| AppImage のビルドが `file command is missing` で止まる | `appimagetool` が `file` を要求する。ubuntu ランナー向けにワークフローで保険インストールしている |
| AppImage の desktop ファイルが CRLF で弾かれる | `AppRun` と `*.desktop` は LF 必須。`.gitattributes` と `build/build-appimage.ps1` の両方で正規化する |
| AppImage 起動時に `Uaether:Devices にありません` | コンテンツルートがカレントディレクトリになり `appsettings.json` が読めていない。`Program.cs` が実行ファイルのディレクトリへ切り替える |
| サービスだけデータが別場所にできる | 上記「設定ファイルとデータの探索規則」参照。`ProgramData\uaether` が正 |

## 検証状態

| 項目 | 結果 |
| --- | --- |
| `build/version.ps1` | `v1.2.3` / `v1.2.3-beta.1` / `v2.0.0-alpha.2` / 不正タグで動作確認 |
| MSI | 41.6 MB・単一ファイル。`wix msi validate -sice ICE38` 合格。`ALLUSERS=1` / `ProductVersion` / サービス登録（StartType=2、Event=0xA3）を Windows Installer COM で確認 |
| AppImage | 47.2 MB。Linux コンテナでビルドし、`--appimage-extract-and-run` で起動して `/healthz`・`/readyz`・4840 リッスン・`UAETHER_DATA_HOME` への `audit.db` / `dp-keys` / `pki` 作成を確認 |
| Docker | `uaether:0.2.0-local` をビルド・起動。`/healthz`・`/readyz`・4840 リッスン・非 root・HEALTHCHECK=healthy・データが `/app/data` に集約（`audit.db` / `dp-keys` / `pki`）されることを確認 |
| 署名 | Ed25519 署名と自己検証に成功。生成した `update-manifest.json` は `ajv`（draft 2020-12）でスキーマ検証済み |
| テスト | `dotnet test uaether.slnx -c Release` 402 件成功（`DataPathsTests` 6 件を含む） |

タグ push による本番パイプラインは **v0.2.0-canary.4 で実走済み**（run 52745789504・全ジョブ成功）。

- GitHub Release: `uaether-0.2.0-canary.4-win-x64.msi`（41.6 MB）/
  `uaether-0.2.0-canary.4-linux-x86_64.AppImage`（47.2 MB）/ `SHA256SUMS.txt`
- Docker: `ghcr.io/n-arc-studio/uaether:0.2.0-canary.4`（linux/amd64）
- `UAETHER_UPDATE_SIGNING_KEY` 未設定のため `update-manifest.json` / `.sig` は未生成
  （警告を出してスキップする仕様。自動更新チャネルを使う場合はシークレットを設定する）

### 実走で判明した修正（v0.2.0-canary.2 / .3 で失敗）

- `release` ジョブに `GH_TOKEN`（`secrets.GITHUB_TOKEN`）が必要。未設定だと `gh` が exit 4 で失敗する
- `gh release create "${args[@]}"` の `args` に `create` を含めていたため位置引数が 1 つずれ、
  タグ名がアセット glob として解釈され `no matches found for \`v...\`` で失敗していた
  （`args` はタグ始まりにし、サブコマンドは呼び出し側で与える）
- ubuntu ランナーでの Modbus 切断シナリオ（`DeviceDisconnect_MonitoredItemReceivesBadQuality`）の
  flaky を修正（→ [progress/D7-integration-test.md](progress/D7-integration-test.md)）

