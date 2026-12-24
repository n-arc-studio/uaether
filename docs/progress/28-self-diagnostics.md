# Issue #28: サーバー自己診断（ServerStatus / SelfDiagnostics / /healthz / /metrics / Backpressure）

状態: ✅ 完了（ServerStatus 等は SDK 提供、SelfDiagnostics は /metrics + gRPC で公開、Backpressure 実装・テスト済み、2026-12-24）

DESIGN.md §12.1 / Phase 8。

## 調査結果（OPC UA SDK 1.5.378.210）

- `ServerStatus` / `ServerDiagnostics` / `ServerCapabilities` ノードは
  `Opc.Ua.Server.StandardServer` が `ServerType` インスタンスとして**標準で生成・更新**する。
  uaether 側で追加実装は不要（`ServerStatus.StartTime/CurrentTime/BuildInfo/ServerState`、
  `ServerDiagnostics.Sessions/Subscriptions/MonitoredItems/...` は SDK が管理）。
  → 外部監視システムは UA 標準ノードとして直接参照可能。
- `SelfDiagnostics`（uaether 拡張ノード）は **UA ノードとしては未生成**。
  メトリクスは `/metrics`（Prometheus）と gRPC `DiagnosticsGrpcService.GetSnapshot` 経由で公開する
  （§12.3 の運用・診断ビューが消費する形に寄せる。UA ノード化は残課題）。
- **MonitoredItem 拒否の正しい経路**（重要・D4 の記載を修正）:
  - バッチ `CreateMonitoredItems` override で `errors[i]` に `Bad_ServerTooBusy` を代入しても、
    項目を生成しない場合 SDK の `Subscription` 側が `Bad_NodeIdUnknown` で**上書き**する
    （`monitoredItems[i] == null` のとき errors を無視して Unknown にする）。
  - 正しくは**項目単位の virtual `CreateMonitoredItem`**（`protected`）を override し、
    `filterResult = null; monitoredItem = null; return Bad_ServerTooBusy;` と返す。
    base の `CreateMonitoredItems` がこの virtual を項目ごとに呼んでおり、SDK 自身の拒否経路なので
    errors がそのままクライアントへ伝播する。
    ※ D4 の「単数形 `CreateMonitoredItem` は SDK 1.5.378 では呼ばれない」は
    ドライバ購読バインドの文脈での観察で、**拒否（null 返却）経路としては呼ばれる**。テストで検証済み。
- `StatusCodes.BadServerLimitExceeded` は SDK 1.5.378 に**既定定数がない**。
  DESIGN §12.1 は `Bad_ServerLimitExceeded` だが、同意味の `StatusCodes.BadServerTooBusy`
  （`0x80EE0000`）を使う。
- `IServerInternal.SessionManager.GetSessions()`（`IList`）でセッション数、
  `MonitoredItemStatus.Created` / `.Error!.StatusCode` で項目作成成否とエラーを確認できる。

## 実装済み

1. **ResourceMonitor**（`src/Uaether.Host/ResourceMonitor.cs`）
   - `IProcessSampler` / `SystemProcessSampler`: `Process.WorkingSet64`、CPU%（`TotalProcessorTime`
     と `Stopwatch` 差分 / `Environment.ProcessorCount`）、`DriveInfo.AvailableFreeSpace`。
   - `ResourceMonitor : IResourceGuard, IHostedService`: 既定 5 秒間隔でサンプリングし、
     `MemoryLimitMb` に対する使用率で `BackpressureLevel`（Normal / Warning / Critical）を判定。
     水位遷移をログ（`LevelChangedLog`）でイベント化（回復もイベント化、→ §12.1）。
   - `MemoryLimitMb = 0` で無効（既定。既定値のままでは運用環境のメモリ上限が不明なため）。
2. **IResourceGuard**（`src/Uaether.Server/IResourceGuard.cs`）
   - `BackpressureLevel` enum + `SamplingIntervalMultiplier`（Warning 以上で 1.5）+
     `RejectNewMonitoredItems`（Critical で true）。Server 層は Host 層に依存しない抽象。
3. **Backpressure 適用**（`UaetherNodeManager`）
   - 警告: `CreateMonitoredItems` で SDK のネゴシエーション前に要求 `SamplingInterval` と
     `publishingInterval` を 1.5 倍に間引く。
   - 危険: 項目単位 `CreateMonitoredItem` override で `Bad_ServerTooBusy` を返し新規購読を拒否。
4. **MetricsRenderer**（`src/Uaether.Host/MetricsRenderer.cs`）
   - Prometheus text format 0.0.4。`uaether_up` / `uaether_uptime_seconds` /
     `uaether_device_online` / `uaether_device_total` / `uaether_node_count` / `uaether_sessions` /
     `uaether_monitored_items` / `uaether_working_set_bytes` / `uaether_cpu_usage_ratio` /
     `uaether_thread_count` / `uaether_disk_free_bytes` / `uaether_memory_usage_ratio` /
     `uaether_backpressure_level`。
5. **HTTP エンドポイント**（`Program.cs`）
   - `GET /healthz`（liveness、常に 200）、`GET /readyz`（readiness、接続済み設備が 1 つ以上で 200
     否则 503）、`GET /metrics`（`text/plain; version=0.0.4; charset=utf-8`）。
6. **gRPC 拡張**（`DiagnosticsGrpcService.GetSnapshot`）: `CpuPercent` / `SessionCount` /
   `MonitoredItemCount` / `BackpressureLevel` を追加。
7. **Backend 診断**（`UaetherBackend`）: `SessionCount` / `MonitoredItemCount` / `IsReady` /
   `BackendDiagnostics` 拡張。`ActiveSessionCount`（`SessionManager.GetSessions().Count`）と
   `ActiveMonitoredItemCount` を NodeManagerFactory 経由で取得。
8. **設定**（`appsettings.json` / `schemas/uaether-config.schema.json`）:
   `Uaether:Diagnostics`（`MemoryLimitMb` / `WarningPercent` / `CriticalPercent` / `SampleIntervalMs`）。

## テスト

- `ResourceMonitorTests`（Host、6 件）: Normal/Warning/Critical 判定と倍率・拒否フラグ、回復、
  `MemoryLimitMb=0` で常に Normal、`MemoryUsagePercent`。
- `MetricsRendererTests`（Host、2 件）: HELP/TYPE と主要ゲージ、Backpressure 水位とメモリ比の反映。
- `BackpressureIntegrationTests`（Server、2 件）:
  - Critical → 新規 MonitoredItem が `Created=false` かつ `Bad_ServerTooBusy`、ドライバ購読なし。
  - Warning → 拒否されず Sampling 間隔が 1.5 倍以上に間引かれる。

## 残課題（本 Issue の完了条件外 / 将来 Issue）

- `SelfDiagnostics` の UA ノード化（現状は /metrics + gRPC で公開）。
  `HistoryStoreSize` / `AuditStoreSize` / `BusThroughput`（バス使用率・エラー率）ゲージは
  対応する基盤（#22 履歴 / #3 監査 / §8.5 ノースバウンド）の実装に併せて追加。
- `/metrics` を管理 VLAN の別ポート（既定 9090）でバインドする運用設定はデプロイ側の課題
  （本実装は既存 HTTP リスナー 5000 に同居）。
- `PublishDiagnostics`（LastPublishLatency / SlowPublishCount）は SDK 内部統計で、
  `/metrics` への露出は SDK の公開 API 確認後に追加。
