# タスク D2: Modbus TCP ドライバ

状態: ✅ 完了（2026-12-20）

## 内容

`src/Uaether.Drivers.Modbus`（NModbus 3.0.83）

- `ModbusAddress` — 1 始まり伝統記法を 0 ベースへ正規化。エリアベースオフセット除去
  （`HR40001` → Holding 0、`Coil6` → Coil 5）
- `ModbusDataDecoder` — Int16/UInt16/Int32/UInt32/Int64/UInt64/Float32/Float64/Bool、
  BigEndian / LittleEndian、`RegisterCount`
- `ModbusTcpDriver` — `SemaphoreSlim` で NModbus 呼び出しを直列化。
  プッシュ非対応のため `Subscribe` は内部ポーリング（`PollingSubscription`、`MinSamplingInterval` 50 ms）
- `ModbusDriverFactory` / `DriverConnectionException` / `ModbusTcpDriverLog`（LoggerMessage ソース生成）

## テスト

`tests/Uaether.Drivers.Tests` にローカル NModbus TCP スレーブ（`TcpListener` + `DefaultSlaveDataStore`）
を使う実接続統合テストを含む。

## 残作業

なし
