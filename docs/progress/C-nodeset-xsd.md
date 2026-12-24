# タスク C: NodeSet2 エクスポートの XSD 検証

状態: ✅ 完了（2026-12-20、Issue #13）

## 方針

「今すぐ OPC Foundation 公式 NodeSet2 XSD を取り込んで検証テストを入れる」で確定。

## 実施内容

1. 公式 `UANodeSet.xsd` を `schemas/official/UANodeSet.xsd` に取り込み
   （MIT SPDX ヘッダー付き、自己完結。取得元: UA-.NETStandard `src/Opc.Ua.Types/Schema/`）
2. `tests/Uaether.AddressSpace.Tests/NodeSet2SchemaValidationTests.cs` を追加。
   エクスポータ出力（デモモデル / 型ノード）を公式 XSD で検証
3. `[Trait("Category","Schema")]` を付与（CI の `schema` ジョブが `--filter "Category=Schema"` で実行）

## 副次効果

XSD 検証によりエクスポータの非準拠を検出して修正した:
`LocalizedText` は `Locale` 属性、列挙は `Definition/Field@Value`、
config の `UAVariable` は `UADataType` の子ではなくルート直下、
`DataTypeField` の `Description` は子要素。ローダも対称に修正済み（往復テスト green）。

## 関連

- エクスポータ: `src/Uaether.AddressSpace/NodeSet2Exporter.cs`
- CI: `.github/workflows/ci.yml` の `schema` ジョブ
