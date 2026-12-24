# タスク B: 設計書 §16 の未決事項

状態: ✅ 完了（2026-12-20、Issue #17）

## 承認済みの決定

| 論点 | 決定 | 影響 |
|---|---|---|
| 構造体デフォルト公開モード | **モード C**（子フィールドを個別 Variable として公開、親構造体は集約ビュー） | Transforms の `Publish` 実装 |
| Property 書き込みポリシー | **読み取り専用**（`urn:uaether:config` の Property は UA 書き込み不可。変更は gRPC/API 経由のみ） | ノードマネージャの WriteMask |
| `urn:uaether:config` の外部公開範囲 | **閲覧のみ可**（Browse/Read 可能、Write 不可） | セキュリティポリシー |
| UnitConvert 拡張単位 | **Register() のみ**（XSD 既定外の単位は実行時登録で許容、XSD には追加しない） | 既存 `UnitConverter.Register()` で対応済み・コード変更不要 |

## 実施内容

- DESIGN.md §16 の 4 項目（構造体既定公開モード / UnitConvert 拡張単位 /
  `urn:uaether:config` 公開方針 / Property 書き可否）を「決定済み」に更新
- DESIGN.md §7.1 / §7.2 / §7.5 / §17 の「NModbus (v4)」表記を「NModbus 3.0.83」に修正
- THIRD-PARTY-NOTICES.md を更新（.NET 9 → 10、NModbus 3.0.83、
  Phase 1 実装済み依存の表を追加 → [A-licenses.md](A-licenses.md)）
