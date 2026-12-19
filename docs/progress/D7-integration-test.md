# タスク D7: エンドツーエンド統合テスト

状態: ⏳ 未着手（Phase 1 完了条件、2026-12-20）

## 内容

**Modbus TCP シミュレータ → uaether UA サーバー → 外部 UA クライアント購読で値変化受信**

1. NModbus スレーブでレジスタ値を変化させる
2. uaether サーバーを起動し、Modbus ドライバ経由でノードに反映
3. OPC UA クライアント（`OPCFoundation.NetStandard.Opc.Ua.Client`）で
   Subscription / MonitoredItem を作成し、値変化と品質・タイムスタンプを検証

## 依存

- [D4-ua-server.md](D4-ua-server.md) 完了が前提
- [D2-modbus-driver.md](D2-modbus-driver.md) のスレーブ起動パターンを流用可能
