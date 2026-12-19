# タスク C: NodeSet2 エクスポートの XSD 検証

状態: ⏳ 未着手（方針は確定、2026-12-20）

## 方針

「今すぐ OPC Foundation 公式 NodeSet2 XSD を取り込んで検証テストを入れる」で確定。

## 実施内容

1. 公式 `UANodeSet.xsd` をリポジトリに取り込む（ライセンス確認を先に行うこと）
2. NodeSet2 エクスポータの出力を XSD 検証するテストを追加
3. `[Trait("Category","Schema")]` を付与（CI の `schema` ジョブが `--filter "Category=Schema"` で実行）

## 関連

- エクスポータ: `src/Uaether.AddressSpace`（内部モデル → NodeSet2）
- CI: `.github/workflows` の `schema` ジョブ
