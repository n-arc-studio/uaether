# タスク D6: appsettings の設定スキーマ

状態: ✅ 完了（2026-12-20、Issue #12）

## 実施内容

- `schemas/uaether-config.schema.json` — `Uaether` セクションの JSON Schema
  （Server / AddressSpace / Devices。`Protocol` は `Virtual` / `ModbusTCP` の enum）
- `src/Uaether.Host/UaetherConfigOptions.cs` — `UaetherHostOptions` /
  `UaetherAddressSpaceOptions` / `UaetherDeviceOptions` + DataAnnotations。
  `ValidateObjectAttribute` でネスト / リスト要素へ検証を再帰させる。
  `UaetherConfigValidator.Validate(IConfiguration)` が共通検証ゲート
  （DataAnnotations + `UaetherServerOptions.Validate()` の相関チェック）
- `Program.cs` — 起動直後に検証し、不正設定は全エラーを列挙して
  `InvalidOperationException` で起動を中止する
- `UaetherServerOptions` に DataAnnotations（Required / MinLength / Range）を追加
- `appsettings.json` — 未使用の `AddressSpacePath` を削除、
  `AddressSpace.NodeIdMapPath` を追加（→ Issue #5）
- テスト: `tests/Uaether.Host.Tests/ConfigValidationTests.cs`
  （同梱 appsettings が妥当 / 不正設定で明確なエラー / appsettings のキーが
  スキーマに全て存在する一致テスト）

## 関連

- [D4-ua-server.md](D4-ua-server.md) のサーバー実装時に併せて定義した
- シリアルバス共有（→ DESIGN.md §6.5）は `BusId` / `StationPriority` で表現（未実装、Phase 2）
