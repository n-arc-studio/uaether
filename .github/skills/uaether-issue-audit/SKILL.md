---
name: uaether-issue-audit
description: "DESIGN.md の記載内容と既存 GitHub Issue を突合し、未起票の作業を Phase ごとに分割して GitHub Issues に起票する。Issue 棚卸し / 残課題の起票 / DESIGN.md ギャップ監査 / ロードマップ整理で使用する。"
---

# uaether Issue 棚卸し手順

`docs/DESIGN.md` に書かれているが既存 Issue に表れていない作業を洗い出し、Phase ごとに分割して
GitHub Issues に起票し、`docs/PROGRESS.md` の対応表を更新する。

## 前提

- リポジトリ: `n-arc-studio/uaether`（ブランチ `main`）
- `gh` CLI がログイン済みであること（`gh auth status` で確認）

## 手順

### 1. 既存 Issue の棚卸し

```powershell
gh issue list --repo n-arc-studio/uaether --state all --limit 100 --json number,title,labels
```

### 2. DESIGN.md のギャップ抽出

```powershell
Select-String -Path docs/DESIGN.md -Pattern '^#{1,3} ' | ForEach-Object { "$($_.LineNumber): $($_.Line)" }
```

- 見出しごとに「Phase 1〜10 のロードマップ」「§15 の完了条件」「設計に明記された機能」を
  既存 Issue タイトルと突き合わせ、未カバーの作業を列挙する
- 1 Issue = 1 作業に分割する（大きすぎるものは Phase 単位で切る）

### 3. ラベルの確保（冪等）

```powershell
gh label create "uaether:ua-server" --color 5319e7 --force
gh label create "uaether:web-ui" --color 0e8a16 --force
gh label create "uaether:grpc" --color c5def5 --force
gh label create "uaether:test" --color fbca04 --force
gh label create "uaether:config" --color d4c5f9 --force
gh label create "uaether:docs" --color ffffff --force
gh label create "uaether:security" --color e11d48 --force
gh label create "priority:high" --color b60205 --force
gh label create "priority:medium" --color fbca04 --force
gh label create "priority:low" --color cccccc --force
```

### 4. Issue の一括作成

`scripts/create-issues.ps1` に JSON 定義ファイルを渡して実行する。

```powershell
pwsh -File .github/skills/uaether-issue-audit/scripts/create-issues.ps1 -DefinitionsFile $env:TEMP\uaether-issues.json
```

定義ファイルの形式:

```json
[
  {
    "title": "Subscription / MonitoredItem の実装",
    "labels": ["uaether:ua-server", "priority:high"],
    "body": "## 背景\n...\n## 完了条件\n..."
  }
]
```

### 5. `docs/PROGRESS.md` の更新

- 「Issue と DESIGN.md の対応表」に Phase → Issue 番号を追加する
- 「当面の着手順」を Issue 番号基準で更新する

### 6. コミット & push

```powershell
git add docs/PROGRESS.md
git commit -m "docs: DESIGN.md 棚卸しで Issue #NN-#MM を起票し対応表を追加"
git push origin main
```

## 落とし穴

起票作業で実際にハマった点（ツール選択、本文のエンコーディング、分割粒度、markdownlint）は
[references/gotchas.md](references/gotchas.md) にまとめた。**バッチ起票を始める前に読む。**

## 関連スキル

- 開発・ビルド・検証手順: [uaether-dev](../uaether-dev/SKILL.md)
