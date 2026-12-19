# アドレス空間スキーマ仕様

## 大前提：アドレス空間は OPC UA 仕様に準拠し、独自の拡張を行わない

- **アドレス空間の内部表現・永続化・転送・エクスポートは OPC UA NodeSet2 のみ**
- uaether 固有の設定（ドライバ割当・変換・配信・3D）は、UA の正規の拡張機構である
  **ObjectType / VariableType / ReferenceType の宣言 + Property 変数**で表す
  （名前空間 `urn:uaether:config`）。仕様にない属性を発明しない
- コンパニオンモデルの NodeId・型・参照は**そのまま**使う（→ `DESIGN.md` §4.7）

| ファイル | 役割 |
|---|---|
| `schemas/uaether-sugar.xsd` | **糖衣記法**スキーマ。人間編集・UI・CLI 用の入力の受け口。NodeSet2 へ正規化される |
| `schemas/samples/factory-basic.xml` | 糖衣記法のサンプル（CI で XSD 検証される） |
| OPC UA NodeSet2 | アドレス空間の正本。uaether は同梱しない（UA 仕様の一部） |

> **糖衣記法はアドレス空間の表現ではない。** 糖衣を内部状態にすることは禁止。
> エクスポートは NodeSet2 のみで行う（二重表現による漂移を防ぐ）。

## 読む順序

1. `DESIGN.md` §4.1 基準（**拡張しない**）／ §4.1.1 uaether 固有設定の標準的な表現／ §4.1.2 糖衣記法
2. `DESIGN.md` §4.1.3 NodeId 割当範囲（**NodeId は永久不変**）
3. `DESIGN.md` §4.2 糖衣記法の例
4. `DESIGN.md` §4.5 構造体・配列ノード
5. `DESIGN.md` §4.6 データ変換パイプライン
6. `DESIGN.md` §4.7 コンパニオンモデル対応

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
| コンパニオン名前空間 URI の衝突（別バージョンとの混在） | `COMPANION_NAMESPACE_CONFLICT` | §4.7.5 |
| コンパニオン NodeId が既存ノードと衝突 | `COMPANION_NODE_ID_CONFLICT` | §4.7.5 |
| 未定義の型参照（依存モデル未読み込み） | `COMPANION_DEPENDENCY_MISSING` | §4.7.5 |
| インスタンス化時の必須 Property 未設定 | `COMPANION_INSTANCE_INCOMPLETE` | §4.7.5 |
| コンパニオンノードへの書き込み試行 | `COMPANION_READ_ONLY` | §4.7.5 |
| アドレス空間に `urn:uaether:extensions` の型が現れる | `EXTENSION_TYPE_LEAK` | §4.1 |

## 記述規則の要点

- 変換ステージ要素は **prefix なし**（unqualified）で書く（→ §4.6.2）
- `ValueRank` は数値のほか `Scalar`（= 0 の別名）を許容する
- 配列次元は `ArrayDimensions="3,4"` のカンマ区切り。`0` は可変長
- `KeepRaw` は Variable 属性（履歴に生値も保存するか、→ §4.6.7）

## バージョン規則

`AddressSpace/@SchemaVersion` は **major のみ破壊的変更**。
マイナーバージョンの追加属性は、未知の属性を `##other` + `processContents="lax"` で受け付けるため旧サーバーでも無視されて動く。
