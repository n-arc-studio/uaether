# タスク D7: エンドツーエンド統合テスト

状態: ✅ 完了（2026-12-24、Issue #14 / #47 / #49 / #52）

## 内容

**Modbus TCP シミュレータ → uaether UA サーバー → 外部 UA クライアント購読で値変化受信**

1. NModbus スレーブでレジスタ値を変化させる
2. uaether サーバーを起動し、Modbus ドライバ経由でノードに反映
3. OPC UA クライアント（`OPCFoundation.NetStandard.Opc.Ua.Client`）で
   Subscription / MonitoredItem を作成し、値変化と品質・タイムスタンプを検証

## 依存

- [D4-ua-server.md](D4-ua-server.md) 完了が前提
- [D2-modbus-driver.md](D2-modbus-driver.md) のスレーブ起動パターンを流用可能

## 実装

### テストプロジェクト `tests/Uaether.IntegrationTests`（→ Issue #47）

- `Fixtures.cs`
  - `ModbusSlaveFixture`: NModbus TCP スレーブ（動的ポート、`DefaultSlaveDataStore`）。
    `SetHoldingRegister` / `GetHoldingRegister`（1 始まり伝統記法）と `StopAsync`（切断シナリオ用）
  - `BackendHostFixture`: スレーブ + `UaetherBackend`（動的 UA ポート・一時 PKI・
    `Uaether:AddressSpaceXml` 注入）を起動する足場
- `CoreScenarioHelpers.cs`: UA セッション作成（一時 PKI）と条件待ちヘルパー

### コアシナリオ（→ Issue #49、Phase 1 出口条件）

`ModbusToUaCoreScenarioTests.ModbusRegisterChange_UaClientReceivesValue`

1. スレーブ保持レジスタ 40001 を 1234 に変化
2. 外部 UA クライアントが Subscription(100ms) / MonitoredItem(50ms) で
   `ns=1;i=5000`（Int16、DriverMapping 付き）を購読
3. 値 1234 が Good 品質で届くことを検証

### 横断シナリオ（→ Issue #52）

`CrossCuttingScenarioTests`（同一足場に Object / Variable×2 / Method を配置）

| テスト | 検証内容 |
| --- | --- |
| `MethodCall_WayA_WritesWriteValueToRegister` | OPC UA Call（方式 A）→ `WriteValue` が `WriteTarget` レジスタへ到達（§8.4.11.2） |
| `ApplyEdit_AddThenUndo_NodeAppearsAndDisappearsInUa` | `ApplyEditAsync` Add → XML / UA 読み取り可能 → `UndoAsync` → UA で `BadNodeIdUnknown`（Issue #6 との統合） |
| `OutboundClampReject_WritesInRangeOnly` | Outbound `Clamp OnViolation=Reject`: 範囲外書き込みは Bad でレジスタ不変、範囲内は到達（§4.6.4） |
| `DeviceDisconnect_MonitoredItemReceivesBadQuality` | スレーブ停止 → ドライバ読み取り失敗 → MonitoredItem に Bad 品質が伝播（§8.4.2） |

### 修正（テスト実装中に発見した不具合）

- `UaetherNodeManager.EnsureDriverSubscription`: `Capabilities.SupportsSubscribe=false` の
  ドライバ（Modbus）でドライバ購読（内部ポーリング）を開始せず、MonitoredItem に
  値変化が伝わっていなかった。`SupportsSubscribe` に関係なく `Subscribe` を使うよう修正
  （コアシナリオフック: `2c663a1`）
- `UaetherBackend`: `Uaether:AddressSpaceXml` 設定でアドレス空間 XML を注入可能に
  （テスト用。未指定時は従来どおり `DemoModel.Xml`）

## CI

`dotnet test uaether.slnx`（build ジョブ、Win/Linux マトリクス）が
`Uaether.IntegrationTests` を含むため、`Category=Integration` の専用工夫は追加しない。
統合テストは動的ポート（Modbus / UA）とループバックのみを使用するため CI ランナーで追加設定不要。

### ubuntu ランナーでの flaky（DeviceDisconnect_MonitoredItemReceivesBadQuality）

スレーブ停止を「`TcpListener` の停止」で行っていたため、Linux では accept 済みコネクションが
残ってスレーブが返答を続け、ドライバー側の読み取り失敗（→ Bad 品質）が発生しなかった
（Windows はリスナー停止で RST が出るため通過）。`ModbusSlaveFixture` はドライバとスレーブの
間にループバック TCP プロキシを挟み、切断は中継ソケットを SO_LINGER=0 で閉じて RST を送る
方式に変更。プラットフォーム差異がなく、待ち時間も 15 秒 → 30 秒に余裕を持たせた。

## 検証結果（2026-12-24）

- `dotnet test uaether.slnx -c Release`: **254 件すべて成功**
  （Core 66 / Transforms 5 / Drivers 47 / AddressSpace 63 / Host 10 / Integration 5 / Server 58）
- IntegrationTests 5 件: コア 1 + 横断 4、すべて `Trait("Category","Integration")`

## 残課題（Phase 2 以降）

- gRPC API 経由の E2E（WatchProgress / 値ストリーム）→ #9〜#11 と併せて実施
- 負荷・長時間安定性（→ #40）
