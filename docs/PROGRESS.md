# uaether 実装進捗

最終更新: 2026-12-20

Phase 1 の実施状況と、残タスク・判断記録をまとめる。
設計の根拠は [DESIGN.md](DESIGN.md)、ライセンス方針は [LICENSE_POLICY.md](../LICENSE_POLICY.md)。

## 全体の状況

| セクション | 状態 | 備考 |
|---|---|---|
| A. 新規 NuGet 依存のライセンス宣言 | ✅ 完了 | 5 件すべて承認済み。ライセンスチェックも新依存で緑 |
| B. 設計書 §16 の未決事項 | ✅ 判断済み | DESIGN.md への反映が未完（下記「残タスク」） |
| C. NodeSet2 エクスポートの XSD 検証 | ⏳ 未着手 | 公式 XSD を取り込んで検証テストを入れる方針で確定 |
| D. 残 Phase 1 タスク | 🟡 進行中 | ドライバ 2 種完了。UA サーバー実装が本線の残作業 |
| E. 軽微な技術的残課題 | ✅ 完了 | `check-licenses.ps1` を file ライセンス対応し再検証済み |

ビルド: `dotnet build uaether.slnx` 警告 0・エラー 0
テスト: `tests/Uaether.Drivers.Tests` 47 件成功

## A. ライセンス宣言（完了）

`build/check-licenses.ps1` を拡張し、`<license type="file">` 形式の NuGet パッケージについて
NuGet キャッシュ内のライセンス本文を読み取って SPDX に解決するようにした。
これにより NModbus / OPC UA が正しく判定され、ライセンスチェックは 29 依存で合格。

| パッケージ | バージョン | ライセンス | 状態 |
|---|---|---|---|
| OPCFoundation.NetStandard.Opc.Ua(.Server) | 1.5.378.210 | OPC Foundation MIT License 1.00（MIT 相当） | 承認・追加済み |
| NModbus | 3.0.83 | MIT（file ライセンス） | 承認・追加済み |
| Grpc.AspNetCore | 2.85.0 | Apache-2.0 | 承認・追加済み |
| Microsoft.Data.Sqlite | 9.0.23 | MIT | 承認・追加済み |
| Serilog.* | 9.0.0 / 6.1.2 | Apache-2.0 | 承認・追加済み |

**重要**: OPC UA パッケージは 1.4.x 系が「OPC REDISTRIBUTABLES Agreement of Use v1.3」で
許容リスト外のため **1.5.x 以上を下限として固定**（[LICENSE_POLICY.md](../LICENSE_POLICY.md) の
「既確認の重要依存」に記載済み。ダウングレード禁止）。

## B. §16 の判断記録（判断済み・ドキュメント反映待ち）

ユーザー承認済みの決定:

| 論点 | 決定 | 影響 |
|---|---|---|
| 構造体デフォルト公開モード | **モード C**（子フィールドを個別 Variable として公開、親構造体は集約ビュー） | Transforms の `Publish` 実装 |
| Property 書き込みポリシー | **読み取り専用**（`urn:uaether:config` の Property は UA 書き込み不可。変更は gRPC/API 経由のみ） | ノードマネージャの WriteMask |
| `urn:uaether:config` の外部公開範囲 | **閲覧のみ可**（Browse/Read 可能、Write 不可） | セキュリティポリシー |
| UnitConvert 拡張単位 | **Register() のみ**（XSD 既定外の単位は実行時登録で許容、XSD には追加しない） | 既存 `UnitConverter.Register()` で対応済み・コード変更不要 |

→ これらを DESIGN.md §16 / §4.5.3 / §4.1.1 に反映する作業が残っている（docs-decisions）。

## C. NodeSet2 XSD 検証（未着手）

方針は「今すぐ公式 XSD を取り込んで検証テストを入れる」で確定。
CI の `schema` ジョブ（`--filter "Category=Schema"`）に `[Trait("Category","Schema")]` を付けたテストを追加する。

## D. Phase 1 タスク

### 完了

- **ドライバ抽象層** `src/Uaether.Drivers.Abstractions`
  `IDriver` / `IReadableDriver` / `IWritableDriver` / `ICallableDriver`、`NodeMapping`、
  `DeviceConnectionConfig`、`DriverCapabilities`、`DriverConnectionState`、`IDriverFactory`（→ DESIGN.md §6.1/§6.2）
- **Modbus TCP ドライバ** `src/Uaether.Drivers.Modbus`
  `ModbusAddress`（1 始まり伝統記法の正規化）、`ModbusDataDecoder`（Int16〜Float64/Bool、Big/Little Endian）、
  `ModbusTcpDriver`（NModbus、`SemaphoreSlim` で直列化、プッシュ非対応のため内部ポーリング購読）、
  `ModbusDriverFactory`
- **Virtual ドライバ** `src/Uaether.Drivers.Virtual`
  `Waveform`、`VirtualDriver`（`PeriodicTimer` ループ、変化検知購読）、`VirtualDriverFactory`
- テスト: `tests/Uaether.Drivers.Tests`（ローカル NModbus スレーブを使った実接続統合テストを含む）47 件成功

### 進行中

- **OPC UA サーバーホスト** `src/Uaether.Server`
  SDK 1.5.378.210 の API 調査は完了（`StandardServer` / `CustomNodeManager2` /
  `ApplicationInstance` + `ApplicationConfigurationBuilder` / `BaseDataVariableState` の
  シグネチャ確認済み）。実装はこれから:
  1. `ApplicationConfiguration` 構築（ApplicationUri、ベースアドレス、セキュリティポリシー）
  2. `CustomNodeManager2` 派生で `AddressSpaceModel` のノードを公開
  3. ドライバ ⇄ ノードの値バインド（`OnReadValue` / 購読回调）
  4. `UaetherServerHost` として `Uaether.Host` に組み込み

### 未着手

- gRPC API（`uaether/api.proto` のサービス実装。コード生成は `Uaether.Host.csproj` で設定済み）
- `Uaether.Host/appsettings.json` の OPC UA / Modbus 設定スキーマ
- 統合テスト: Modbus TCP シミュレータ → 外部 UA クライアント購読で値変化受信（Phase 1 完了条件）

## E. 軽微な残課題（完了）

- `check-licenses.ps1`: file ベースライセンスの SPDX 解決を追加し再検証済み（29 依存で合格）
- `Uaether.Scripting`: csproj のみ（Phase 2 想定、ブロッカーなし）

## 残タスク一覧（優先順）

1. `src/Uaether.Server` の OPC UA サーバー実装（→ Subscription / MonitoredItem 公開）
2. DESIGN.md への §16 判断反映、NModbus バージョン表記修正（v4 → 3.0.83）、THIRD-PARTY-NOTICES 更新
3. gRPC API 実装（AddressSpaceService / TelemetryService / DeviceService / DiagnosticsService）
4. `appsettings.json` の設定スキーマ定義
5. NodeSet2 公式 XSD 検証テスト（`Category=Schema`）
6. Modbus → UA クライアント購読のエンドツーエンド統合テスト
