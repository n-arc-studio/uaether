# タスク D6: appsettings の設定スキーマ

状態: ⏳ 未着手（2026-12-20）

## 実施内容

`src/Uaether.Host/appsettings.json` に以下を追加する。

- `Uaether:OpcUa` — ApplicationUri、ベースアドレス、セキュリティポリシー、
  証明書ストアパス、セッション/サブスクリプション上限
- `Uaether:Devices` — デバイス接続設定（`DeviceConnectionConfig` に対応。
  Protocol / Host / Port / SerialPort / タイムアウト / `Extra`）
- `Uaether:AddressSpace` — 糖衣ドキュメントのパス、NodeIdMap の永続化先

## 関連

- [D4-ua-server.md](D4-ua-server.md) のサーバー実装時に併せて定義する
- シリアルバス共有（→ DESIGN.md §6.5）は `BusId` / `StationPriority` で表現
