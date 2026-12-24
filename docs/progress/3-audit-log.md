# Issue #3: 監査ログ基盤

状態: ✅ 完了（監査ログ永続化 / Method・Write・設定変更の監査 / OPC UA AuditUpdateMethodEvent 発行 / Web 閲覧最小、2026-12-24）

## 完了条件との対応

| 完了条件 | 実装 |
| --- | --- |
| Method 実行時に監査イベントが発行される | `UaetherNodeManager.Call` → `Server.ReportAuditUpdateMethodEvent`（UA 標準 AuditUpdateMethodEvent, ns=0;i=2127）+ uaether 監査ログへ `AuditAction.Call` 記録 |
| Backend 側の監査ログ出力（誰が / いつ / どの Method を / 結果） | `UaetherBackend` の Call / Write / ConfigChange / Connect / Disconnect / Undo / Redo で `IAuditLogService` に記録。actor は gRPC="grpc" / Blazor="ui" / UA=セッション UserId |
| UI 監査ログ閲覧（最小） | `Components/Pages/Audit.razor`（`/audit`）。操作種別・対象で絞り込み、新しい順 200 件表示 |

## SDK 1.5.378.210 の監査アーキテクチャ（リフレクション + タグソースで実証）

- `ServerInternalData : IServerInternal, IAuditEventServer` が実際の監査イベント発行元。
  `StandardServer` / `ServerBase` は `IAuditEventServer` を**実装していない**（`ServerInternal` は非公開プロパティ）。
- `ServerInternalData.ReportAuditEvent(context, e)` は `Auditing` が true のときだけ address space（EventManager + ServerObject）へ公開する。
  **このバージョンに sink フックは無い**（`IAuditEventSink` / `SetAuditEventSink` は master のみ）。
- 設定キーは `ApplicationConfiguration.ServerConfiguration.AuditingEnabled`（`ServerConfiguration.Auditing` は存在しない）。
- Write 監査は SDK が `CustomNodeManager` 内部で `ReportAuditWriteUpdateEvent` を呼ぶため address space には自動発行されるが、uaether DB には入らない。
- Method 監査は `ReportAuditUpdateMethodEvent` を呼ぶ箇所が 1.5.378.210 に**存在しない**ため、`Call` override で手動発行する必要がある。

## アーキテクチャ決定

`UaetherServer` は素の `StandardServer` のまま。DB 監査は次の 3 経路で直接行う（address space 公開とは独立）:

1. `UaetherNodeManager.Call` → uaether DB に `AuditAction.Call` + `Server.ReportAuditUpdateMethodEvent`（`AuditingEnabled` で UA 標準イベントの ON/OFF）
2. `UaetherNodeManager.WriteValue` → uaether DB に `AuditAction.Write`（UA クライアント経由の書き込み）
3. `UaetherBackend` の各操作 → uaether DB に actor "grpc"/"ui" で記録（gRPC / Blazor 経由）

`UaetherServerHost` は `auditLog != null` のとき `AuditingEnabled = true` を設定する。
Backend の書き込みはドライバへ直接行うためノードマネージャーを経由せず、DB の二重記録は発生しない。

## 実装済み

1. `Uaether.Audit` ライブラリ新規作成
   - `IAuditStore` / `SqliteAuditStore`（追記のみ、`Microsoft.Data.Sqlite`。任意で SHA-256 ハッシュチェーン → §9.7 改ざん防止）
   - `AuditRecord` / `AuditEntry` / `AuditQuery` / `AuditAction` / `AuditChainResult`
   - `AuditMasking`（password/secret/token 等の秘匿値を `****` に。JSON 再帰マスキング）
   - `IAuditLogService` / `AuditLogService`（UTC タイムスタンプ付与 + マスキング、SDK 同期コールバック用 `Log`）
2. `UaetherNodeManager` に `Call` / `WriteValue` の監査フック（`CallCore` / `WriteValueCore` に元ロジックを分離）
3. `UaetherBackend` に `Audit` / `AuditWrite` / `AuditTarget` ヘルパーと各操作の監査記録、actor 引数
4. gRPC / Blazor 呼び出しに actor（"grpc" / "ui"）を渡すよう配線
5. `Program.cs` DI 登録（`Uaether:Audit:Path` 既定 `data/audit.db`、`EnableHashChain`）
6. `appsettings.json` / `uaether-config.schema.json` に `Audit` セクション追加
7. `Audit.razor` 閲覧ページ + ナビ + `app.css` ツールバー/フォームスタイル

## テスト（新規 19 件）

- `Uaether.Audit.Tests`（14 件）: Append 採番 / Query（Action・時間範囲・Target 部分一致・新しい順）/
  ハッシュチェーン検証（正常・改ざん検知）/ Purge（保護種別 Write/ConfigChange/Call/Login/Logout/LoginFailed は保持）/
  マスキング（秘匿 Target・Details JSON・非秘匿・解析不能 JSON・同期 Log）
- `Uaether.Host.Tests` `BackendAuditTests`（4 件）: CallMethod 成功/失敗、ApplyEdit 成功/競合で監査レコード
- `Uaether.Server.Tests` `AuditIntegrationTests`（1 件）: 本物 UA クライアントの Method 呼び出し → DB に Call レコード

## 4 目承認（RequiresSecondApproval）について

糖衣 XML の `Operation`（`RequiresConfirmation` / `Permission` / `RequiresSecondApproval`）はパース済みで未使用。
Issue #3 のスコープは「権限チェックの**土台**」であり、監査ログの記録と閲覧は上記で満たす。
実際の 4 目承認フローと権限チェックは Issue #32（権限 / SecretRef / 証明書）で実装する（フックポイントは `UaetherBackend.CallMethodAsync`）。

## 既知の制約 / 残課題

- セッション監査（CreateSession/ActivateSession/CloseSession）は SDK が address space にのみ発行し uaether DB には記録しない
  （1.5.378.210 に sink フックが無い制約）。#21（イベント）/#28（自己診断）で必要になれば別途対応。
- ハッシュチェーンは既定無効（`EnableHashChain: false`）。有効化すると追記ごとに SHA-256 計算。
