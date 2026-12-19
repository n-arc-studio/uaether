# タスク D1: ドライバ抽象層

状態: ✅ 完了（2026-12-20）

## 内容

`src/Uaether.Drivers.Abstractions` に DESIGN.md §6.1 / §6.2 の DAL インターフェースを実装。

- `IDriver` / `IReadableDriver` / `IWritableDriver` / `ICallableDriver`
  - 通信失敗は例外ではなく Bad 品質の `DataValue` を返す契約（→ §4.6.6 品質伝播）
- `NodeMapping`（NodeId ⇄ 設備アドレス。アドレスはプロトコル依存文字列のまま）
- `DeviceConnectionConfig`（メーカー固有キーは `Extra` に格納）
- `DriverCapabilities` / `DriverConnectionState` / `IDriverFactory`

## 残作業

なし
