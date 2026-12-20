# ライセンス検査と CI の落とし穴

方針の本体は [LICENSE_POLICY.md](../../../../LICENSE_POLICY.md)。検査スクリプトは `build/check-licenses.ps1`。

## NuGet 依存を追加するとき

1. `LICENSE_POLICY.md` の許容／禁止表を確認する（禁止: GPL/AGPL/LGPL 動的以外、SSPL、商用制限付き）
2. **ユーザーに明示的に承認を取る**（勝手に追加しない。過去に ask_user で全依存を承認してもらった経緯がある）
3. `THIRD-PARTY-NOTICES.md` に追記する
4. `pwsh -File build/check-licenses.ps1` をローカルで実行して通してからコミットする

## check-licenses.ps1 で実際に踏んだ点

- `<license type="file">` 形式のパッケージは nuspec の **inner text** がライセンスファイルパス。
  `file` **属性ではない**（属性を読んで解決失敗した）
- OPC の MIT 本文は**改行で折られる**ため、正規表現は
  `Permission is hereby granted,\s*free of charge` のように `\s*` を入れる
  （1 行一致の正規表現だと落ちる）
- Linux（CI）対応: NuGet キャッシュは `$env:USERPROFILE` がないので **`$env:HOME` にフォールバック**
- Windows/Linux 両対応でパスは `Path.Combine(dir, (rel -split '/'))` で組む（`/` 区切り前提）

## GitHub Actions の license ジョブ

`dotnet-project-licenses` は **net7.0 で配布**されている。`setup-dotnet` で `10.0.x` だけ入れると
**ランタイム不在で license ジョブが失敗**する（実際に初回 CI が赤くなった）。

修正済み: [.github/workflows/ci.yml](../../../../.github/workflows/ci.yml) の license ジョブに
`DOTNET_ROLL_FORWARD: Major` を設定し、9.0 ランタイムで前方互換実行させている。
同種の失敗（ツールが古い TFM で配布されている）は `DOTNET_ROLL_FORWARD` で解決できる。

## ライセンス表記の注意（コードではなく文章）

- BUSL-1.1 の Additional Use Grant には**追加の制限を課せない**（Covenants of Licensor 第 2 項）。
  「販売禁止」を Grant 内に書くと不整合なので、**Licensor が配布に付す独立条件**として分離した
- Git 履歴に残る Apache 2.0 / BSL 1.1 版の許諾は**遡って取り消せない**。
  README / LICENSING に過去版への注記を必ず残すこと（削除すると誤解を招く）

## 参照

- 検査結果の記録: [docs/progress/A-licenses.md](../../../../docs/progress/A-licenses.md)、[docs/progress/E-misc.md](../../../../docs/progress/E-misc.md)
