# Issue #18: NodeSet2 を内部表現にする

状態: ✅ 完了（2026-12-21）

## 実装内容

- `NodeSet2Exporter`（`src/Uaether.AddressSpace/NodeSet2Exporter.cs`）
  `AddressSpaceModel` → NodeSet2 XML。ノードは `UAObject` / `UAVariable` / `UAMethod` 等、
  構造体型・列挙型は `UADataType`（`Definition` / `Value`）として出力。
- `NodeSet2Loader`（`src/Uaether.AddressSpace/NodeSet2Loader.cs`）
  NodeSet2 XML → `AddressSpaceModel`。エクスポータの出力を可逆的に読み戻す。
- `NodeSet2Constants`（`src/Uaether.AddressSpace/NodeSet2Constants.cs`）
  NodeSet2 / ua / ux の名前空間 URI と、UA 標準スカラー型名 ⇄ ns=0 数値 NodeId の対応表。
- `urn:uaether:config` の型宣言（`schemas/uaether-config.nodeset2.xml`）
  `ux:ConfigJsonType` / `ux:ConfigPropertyType` / `ux:ConfigType` を NodeSet2 で宣言。
- `NamespaceTable.Uris`（登録順 URI 列挙）を追加。
- `NodeIdMap.EnforceReservedRanges`（既定 true）を追加。予約 NodeId を扱う
  ツール・テストで迂回可能にした。

## uaether 固有設定の表現（→ §4.1.1）

ドライバ割当・変換パイプライン・外部配信・3D シーン等は、各ノードに `ux:Config`
Property 変数（`HasProperty`、値は JSON 文字列）として添付する。Property 変数は
ルート直下に出力し、ローダは設定として復元してノード自体は作らない。
抽象型・未マップ型名は `ux:DataTypeName` に原文字列を保持して往復させる。

## 検証結果

- ビルド: `dotnet build uaether.slnx -c Release` 警告 0・エラー 0
- テスト: `dotnet test uaether.slnx -c Release` 101 件成功（新規 4 件、`Trait("Category","NodeSet2")`）
  - `Export_ProducesValidNodeSet2Root`
  - `RoundTrip_SugarToNodeSet2ToModel_NoInformationLoss`（糖衣→NodeSet2→モデルで全ノード等価）
  - `RoundTrip_Types_NoInformationLoss`（構造体型・列挙型）
  - `RoundTrip_SecondPass_StillEquivalent`（二度目の往復でも安定）
- ライセンス: `pwsh build/check-licenses.ps1` 30 依存で合格（新規依存なし）

## 設計判断（ユーザー確認済み）

- 「情報欠落なし」は **モデル等価**（糖衣→モデル→NodeSet2→モデル）で担保。
  DESIGN.md §4.1.2「糖衣へのエクスポートはしない」方針を維持。
- uaether 固有設定は **Property ノード（完全準拠）** 方式。

## 関連 / 残課題

- Issue #13 / タスク C: 公式 `UANodeSet.xsd` による出力の XSD 妥当性検証は未実施（別タスク）。
- Issue #11: `ImportXml` の外部 NodeSet2（他社モデル）対応は本 Issue の可逆往復とは別経路。
