# タスク E: 軽微な技術的残課題

状態: ✅ 完了（2026-12-20）

## 内容

`build/check-licenses.ps1` を拡張し、`<license type="file">` 形式の NuGet パッケージについて
NuGet キャッシュ内のライセンス本文を読み取って SPDX に解決するようにした。

- `Resolve-FileLicense` 関数（nuspec の license ノード → file/expression 解決 → テストスニペットで SPDX 判定）
- 注意点: license のパスは要素の **inner text**（`file` 属性ではない）、
  OPC MIT 本文は改行されるため正規表現は `Permission is hereby granted,\s*free of charge` で照合、
  Linux 対応は `$env:HOME` フォールバックと `Path.Combine(dir, (rel -split '/'))`

## 検証結果

新依存込みで **29 依存すべて合格**。CI のライセンスチェックは `dotnet test` と併走。

## その他

- `Uaether.Scripting`: csproj のみ（Phase 2 想定、ブロッカーなし）
