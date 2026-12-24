# タスク D5: gRPC API

状態: ✅ 完了（WatchProgress / FleetService 最小実装 / UaetherError マッピング / Import NodeSet2・CSV 追加、2026-12-24）

## 済み

- `Grpc.AspNetCore` 2.85.0 / `Grpc.Tools` 2.86.0、`api.proto` から `Uaether.Api.V1` を生成
- `Uaether.Host` を ASP.NET Core Web（`Microsoft.NET.Sdk.Web`）へ変更し gRPC をホスト
- `UaetherBackend`（モデル / ドライバ / 変換 / ライブ値 / リビジョン）を DI シングルトン化し、
  gRPC と Web UI の共通状態源とした（→ DESIGN.md §2.1「設定の正本はバックエンド」）
- 実装サービス（`src/Uaether.Host/GrpcServices.cs`）:
  1. `AddressSpaceService` — GetAddressSpace / WatchChanges / Validate / ImportXml / ApplyEdit
  2. `TelemetryService` — Subscribe / Read / Write（Outbound 変換経由、→ §4.6.4）
  3. `DeviceService` — ListDevices / ConnectDevice / DisconnectDevice
  4. `MethodService` — Call / WatchProgress（→ Issue #9）
  5. `DiagnosticsService` — GetSnapshot
  6. `FleetService` — ListGateways / WatchGateways（自ゲートウェイのみ）＋ PlanRollout 系は `FLEET_NOT_SUPPORTED`（→ Issue #9、本格的な Fleet Manager は Phase 9 / #36）

## 追加実装（2026-12-24、→ Issue #9 / #10 / #11）

- **`MethodService.WatchProgress`（#9）**: `CallProgressTracker`（`ConcurrentDictionary<string, Channel<CallProgressInfo>>`）で
  `request_id` ごとの進捗をバッファし、`Call` 中に `Begin` → `Report` → `Complete`、`WatchProgress` は `WatchAsync` で
  バッファ済み進捗をストリーム配信。未知の `request_id` は `REQUEST_NOT_FOUND`（NotFound）。既完了リクエストも再生可能。
- **`FleetService`（#9）**: `ListGateways` は設定 `Uaether:GatewayId`（既定 `local`）の自ゲートウェイ 1 台を `Online` で返す。
  `WatchGateways` は現在状態 + `AddressSpaceChanged` でプッシュ。`PlanRollout` / `StartRollout` / `PauseRollout` /
  `AbortRollout` / `RollbackGateway` は `FLEET_NOT_SUPPORTED`（FailedPrecondition）。本格的な Fleet Manager は Phase 9（#36）。
- **`UaetherError` マッピング（#10）**: `GrpcErrorMapper` が業務エラーを `google.rpc.Status` details の `UaetherError`（Any.Pack）へ変換。
  `Grpc.StatusProto` 2.85.0 で `grpc-status-details-bin` trailer へ変換（richer error model）。§5.3.1 の対応表
  （REVISION_CONFLICT→Aborted、NOT_FOUND→NotFound、PARSE/EDIT/VALIDATION/CSV→InvalidArgument、NOT_SUPPORTED→FailedPrecondition、
  UNAVAILABLE→Unavailable、既定→Internal）。クライアント側は `TryGetUaetherError` で復元。
- **`ImportXml` NodeSet2 / CSV（#11）**: `FORMAT_NODESET2` は `NodeSet2Loader` で読み込み（NodeSet2 由来 XML への ApplyEdit は
  `EDIT_NOT_SUPPORTED` 相当の `EDIT_ERROR`）。`FORMAT_CSV` は `CsvTagListImporter`（RFC4180 パーサ + `column_mapping` による
  正規列名解決 + `NodeIdMap` で冪等採番）で糖衣 XML へ変換後インポート。NodeSet2 現行モデルへの CSV は `CSV_REQUIRES_SUGAR`。
  `ImportResult` に `nodes_added` / `nodes_modified` / `nodes_skipped` を追加（dry_run でも件数返却）。
- **`NodeIdMap.AllocateAuto` のバグ修正**: 自動採番が既定 ns=0 で作られており XSD パターン（`ns=N;i=...`）に不合格だった。
  ns=1（ユーザー定義領域）で採番するよう修正（→ §4.1.1）。CSV インポートの browsePath も `SugarNormalizer` と同一規則
  「{ParentNodeId ?? "/"}|{BrowseName}」に統一し、親が後続行に現れるケースをトポロジカル解決。

## 残課題

- `CallMethodRequest.arguments_json` の入力引数変換は未実施（方式 A の `WriteValue` のみ対応）
- `WatchChanges` は `RELOAD_REQUIRED` のみ送信（ノード単位の ADD/MODIFY/REMOVE は未区別）
- `FleetService` のローラウ系はスタブ（Phase 9 / #36 で実装）
- gRPC の TLS（→ §5.3.2）は未設定。Development では平文 HTTP/2

## 検証結果

- `dotnet build uaether.slnx`: 警告 0・エラー 0
- `dotnet test uaether.slnx`: 全 272 件成功（Host.Tests 28 件）
- Host 起動時に gRPC 6 サービスがマップされることを確認（`MapGrpcService`、`FleetGrpcService` 追加）
- `GrpcErrorMapperTests`（コード→gRPC status 対応表 + UaetherError round-trip）、
  `CallProgressTrackerTests`（開始〜完了の配信 / 失敗キー / 未知 request_id）、
  `ImportTests`（CSV 追加 / dry_run / column_mapping / name 列欠落 / NodeSet2 ロード / NodeSet2 後の ApplyEdit 拒否）が green
