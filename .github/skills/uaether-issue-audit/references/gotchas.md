# Issue 棚卸し・一括起票でハマった点

## ツール選択

- **GitHub の Issue 作成ツール（MCP 等）は対話フォームが出て停止する。バッチ起票には必ず `gh issue create --body-file` を使う。**
- 本文は一時ファイルに **UTF-8（BOM なし）** で書き出し `--body-file` で渡す。
  インライン `--body` は日本語・改行で壊れる（PowerShell のエスケープ地獄になる）

## gh CLI

```powershell
gh auth status                       # 未ログインだと全工程が止まる
gh issue list --repo n-arc-studio/uaether --state all --limit 100 --json number,title,labels
```

- `gh label create` は **`--force`** で冪等に実行できる（既存でも失敗しない）。
  ラベルを増やすときはこの一覧にも追加する
- リポジトリを省略すると現在のリポジトリ以外に飛ぶことがある。**`--repo` を明示する**

## 分割粒度

- 1 Issue = 1 作業。大きすぎるものは Phase 単位で切る
- DESIGN.md §15 の Phase 完了条件を 1 行ずつ Issue に写すのが最も漏れが少ない
- 既存 Issue との突合は**タイトル文字列一致ではなく作業単位**で行う（同じ内容で二重起票しやすい）

## markdownlint（docs 配下に適用）

| 規則 | 要求 |
| --- | --- |
| MD034 | 裸の URL は `[url](url)` にする |
| MD004 | リストの記号は `-`（`+` 不可） |
| MD060 | 表の区切りは `| --- |`（スペース必須） |

## 起票済み（参考）

- #1〜#17: 初回棚卸し
- #18〜#40: DESIGN.md §15 Phase 1〜10 のギャップ（2026-12 時点）

対応表は [docs/PROGRESS.md](../../../../docs/PROGRESS.md) の「Issue と DESIGN.md の対応表」。
Issue を追加・統合したら**必ず対応表と「当面の着手順」も直す**。
