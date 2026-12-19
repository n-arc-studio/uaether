# アドレス空間 XML スキーマ仕様

スキーマ本体：`schemas/uaether-addressspace.xsd`
サンプル：`schemas/samples/factory-basic.xml`（CI で XSD 検証される）

## 読む順序

1. `DESIGN.md` §4.1 基準と NodeId 割当範囲（**NodeId は永久不変**）
2. `DESIGN.md` §4.2 XML 全体像
3. `DESIGN.md` §4.5 構造体・配列ノード
4. `DESIGN.md` §4.6 データ変換パイプライン

## XSD では表現できない制約（検証器が強制する）

XSD 1.0 の表現力の限界のため、以下は `Uaether.AddressSpace` のセマンティック検証で強制する。
違反はインポートエラーとし、**暗黙に補わない**。

| 制約 | エラーコード | 根拠 |
|---|---|---|
| `Transform` は `NodeClass="Variable"` のみ | `TRANSFORM_ON_NON_VARIABLE` | §4.6.1 |
| `DriverMapping.Scale` と `<Transform><Scale>` の併記 | `DUPLICATE_SCALE` | §4.6.8 |
| 構造体の循環参照 | `CYCLIC_STRUCTURE_TYPE` | §4.5.2 |
| ガードレール超過（深さ 8 / 256 フィールド / 10 万要素 / 1 MB） | `STRUCTURE_LIMIT_EXCEEDED` | §4.5.2 |
| Variable の `DataType` とパイプライン最終出力型の不一致 | `TRANSFORM_TYPE_MISMATCH` | §4.6.9 |
| `BrowsePath` の重複 | `DUPLICATE_BROWSE_PATH` | §4.1.1 |
| ユーザーが予約 NodeId 範囲（ns=1;i=1..4999）を使用 | `RESERVED_NODE_ID` | §4.1.1 |
| `Map.To` に翻訳文字列（非 ASCII の表示語彙） | `TRANSLATION_IN_TRANSFORM`（警告） | §4.6.9 |
| `Publish` は `NodeClass="Variable"` のみ | `PUBLISH_ON_NON_VARIABLE` | §8.5.4 |
| `Publish/@Connector` が未定義のコネクタ ID | `CONNECTOR_NOT_FOUND` | §8.5.4 |
| `Trigger="Periodic"` に `IntervalMs` 未指定 | `PUBLISH_INTERVAL_MISSING` | §8.5.4 |
| `Publish` の `BatchMaxMs` が `IntervalMs` より大きい | `PUBLISH_BATCH_EXCEEDS_INTERVAL`（警告） | §8.5.4 |

## 記述規則の要点

- 変換ステージ要素は **prefix なし**（unqualified）で書く（→ §4.6.2）
- `ValueRank` は数値のほか `Scalar`（= 0 の別名）を許容する
- 配列次元は `ArrayDimensions="3,4"` のカンマ区切り。`0` は可変長
- `KeepRaw` は Variable 属性（履歴に生値も保存するか、→ §4.6.7）

## バージョン規則

`AddressSpace/@SchemaVersion` は **major のみ破壊的変更**。
マイナーバージョンの追加属性は、未知の属性を `##other` + `processContents="lax"` で受け付けるため旧サーバーでも無視されて動く。
