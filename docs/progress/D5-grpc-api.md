# タスク D5: gRPC API

状態: 🟡 主要 5 サービス実装済み（ApplyEdit / Method.Call 追加、Fleet は未着手、2026-12-20）

## 済み

- `Grpc.AspNetCore` 2.85.0 / `Grpc.Tools` 2.86.0、`api.proto` から `Uaether.Api.V1` を生成
- `Uaether.Host` を ASP.NET Core Web（`Microsoft.NET.Sdk.Web`）へ変更し gRPC をホスト
- `UaetherBackend`（モデル / ドライバ / 変換 / ライブ値 / リビジョン）を DI シングルトン化し、
  gRPC と Web UI の共通状態源とした（→ DESIGN.md §2.1「設定の正本はバックエンド」）
- 実装サービス（`src/Uaether.Host/GrpcServices.cs`）:
  1. `AddressSpaceService` — GetAddressSpace / WatchChanges / Validate / ImportXml / ApplyEdit
  2. `TelemetryService` — Subscribe / Read / Write（Outbound 変換経由、→ §4.6.4）
  3. `DeviceService` — ListDevices / ConnectDevice / DisconnectDevice
  4. `MethodService` — Call（`Backend.CallMethodAsync` を呼んで status / elapsed_ms を返す。`WatchProgress` は未実装）
  5. `DiagnosticsService` — GetSnapshot

## 残課題

- `MethodService.WatchProgress`（長時間メソッドの進捗配信）と `FleetService` は未実装（Phase 1 後半）
- `CallMethodRequest.arguments_json` の入力引数変換は未実施（方式 A の `WriteValue` のみ対応）
- `AddressSpaceService.ApplyEdit`（Add / Modify / Remove / Move + 楽観的ロック）を実装。
  `Backend.ApplyEditAsync` が糖衣 XML を DOM 操作で編集し、XSD + セマンティック検証通過後に再読み込みする。
  リビジョン不一致は `REVISION_CONFLICT` を返す。Undo/Redo は未実装
- `ImportXml` の `FORMAT_NODESET2` / `FORMAT_CSV` と `column_mapping` は未対応（XML のみ）
- `UaetherError`（google.rpc.Status details）へのマッピングは未実装。現状は gRPC 標準エラー
- `WatchChanges` は `RELOAD_REQUIRED` のみ送信（ノード単位の ADD/MODIFY/REMOVE は未区別）
- gRPC の TLS（→ §5.3.2）は未設定。Development では平文 HTTP/2

## 検証結果

- `dotnet build uaether.slnx`: 警告 0・エラー 0
- `dotnet test uaether.slnx`: 全 89 件成功
- Host 起動時に gRPC 5 サービスがマップされることを確認（`MapGrpcService`）
