# PowerShell / Windows / CI の落とし穴

## PowerShell 7（`pwsh`）前提

スクリプト類（`build/*.ps1`、スキル内スクリプト）は PowerShell 7 で書く。
`Set-Content -Encoding utf8` は Windows PowerShell 5 では **BOM 付き UTF-16/UTF-8** になり、
後段の `ConvertFrom-Json` や `gh` が壊れる。**`utf8NoBOM` を明示する**。

```powershell
Set-Content -Path $f -Value $body -Encoding utf8NoBOM
```

## 文字列・改行

- here-string は `@''`（単一引用）で書き、閉じ `'@` は**行頭**に置く（インデントすると文字列の一部になる）
- heredoc（`<<EOF`）は PowerShell に存在しない
- `&&` は外部コマンドのみ連結できる。`if` / `$var =` などの PowerShell キーワード前では使えない → `;` を使う
- 日本語 + 改行を含む文字列を CLI のインライン引数に渡すと壊れやすい。
  **必ず一時ファイルに UTF-8 で書き出し `--body-file` のようなファイル引数で渡す**

## git

- Windows では `LF will be replaced by CRLF` 警告が常に出る。内容の問題ではないが無視しない（`.gitattributes` で揃える予定）
- 出力は必ず `git --no-pager`（または `| cat`）。pager が止まるとセッションが詰まる
- プロセス終了は `Stop-Process -Id <PID>`。名前指定（`Stop-Process -Name`）は使えない

## dotnet

- ソリューションは **`uaether.slnx`**。`.sln` と書くと失敗する（DESIGN.md §3 も slnx に修正済み）
- 復元済みなら `--no-restore` / `--no-build` で速くする。ただし依存を変えた直後は付けない
- スキーマ検証だけ回す: `dotnet test uaether.slnx --filter "Category=Schema" -c Release`

## GitHub Actions

- ジョブマトリクスは `windows-latest` と `ubuntu-22.04`。**パス区切りは `/` で書く**（Windows でも MSBuild/Git Bash は `/` を受け付ける）
- ツールが古い TFM で配布されていてランタイム不在 → `DOTNET_ROLL_FORWARD: Major`（詳細は [license-check.md](license-check.md)）
- `actions/checkout@v4` 等に Node.js 20 非推奨警告が出るが動作には影響ない（`@v5`/`@v6` で解消）

## Godot

- Godot クライアントはビルド対象外。触る場合のみ [Godot 4](https://godotengine.org/) が必要
- `build/` に Godot ビルド用スクリプトの置き場所があるが、Phase 2（Issue #34）まで未実装

## Web UI の手動確認

`dotnet run --project src/Uaether.Host` で起動し、ブラウザで `http://localhost:5000` を確認する。
確認項目（毎回これを見る）:

1. ダッシュボードのライブ値が 250ms 周期で更新される
2. 「メソッド」表で 停止 / 起動 → 結果 Good、`稼働状態` が STOPPED / RUNNING に変わる
3. デバイスページで 切断 → Disconnected、再接続 → Connected
4. アドレス空間ページで XML 追加 / Remove / Modify → ツリー・XML・revision が反映され、OPC UA サーバーが再起動される

Development は平文（TLS は Issue #16）。ポート 5000 / 4840 が使用中なら先に空ける。
