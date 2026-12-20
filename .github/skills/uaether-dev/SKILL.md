---
name: uaether-dev
description: "uaether のビルド・テスト・起動・検証手順と、過去に実際にハマった落とし穴（OPC UA SDK の API 罠、ライセンス検査スクリプト、CI、PowerShell/Windows、ドキュメント規約）をまとめる。実装作業の開始時、ビルド・テストが通らない時、GitHub Actions が赤くなった時に使用する。"
---

# uaether 開発手順と落とし穴

作業前にこのファイルを読み、該当する領域の `references/` を開く。
設計の根拠は [docs/DESIGN.md](../../../docs/DESIGN.md)、現在の状態は [docs/PROGRESS.md](../../../docs/PROGRESS.md)。

## 決まりごと（毎回守る）

| 項目 | 正 | 誤りやすい点 |
| --- | --- | --- |
| ソリューション | `uaether.slnx` | `.sln` ではない（.NET 9 SDK の実挙動に合わせ slnx） |
| TFM | `net10.0`（`Directory.Build.props` で一元化） | csproj 個別に書かない |
| 警告 | `TreatWarningsAsErrors=true`・`AnalysisLevel=latest-recommended` | 警告 1 件でビルド失敗 |
| グロバリゼーション | `InvariantGlobalization=false` 必須 | `true` にすると全言語・多通貨が壊れる（§12.7） |
| テスト命名 | `Method_Condition_Result` | CA1707 はテストプロジェクトのみ無効化済み |
| 検証順序 | restore → build → test → Host 起動 → ブラウザ確認 | ビルドが通っても GUI 挙動は別で確認する |

## 標準コマンド

```powershell
dotnet restore uaether.slnx
dotnet build uaether.slnx -c Release --no-restore
dotnet test uaether.slnx -c Release --no-build
pwsh -File build/check-licenses.ps1        # ライセンス検査（禁止ライセンス混入で失敗）
dotnet run --project src/Uaether.Host      # → http://localhost:5000 / opc.tcp://localhost:4840/uaether
```

一括検証: `pwsh -File .github/skills/uaether-dev/scripts/verify.ps1`

## 領域別の落とし穴（references）

| 状況 | 参照 |
| --- | --- |
| OPC UA サーバー／ノード公開／Method 実装、SDK の API が分からない | [references/opcua-sdk.md](references/opcua-sdk.md) |
| NuGet 追加、`check-licenses.ps1`、CI の license ジョブ | [references/license-check.md](references/license-check.md) |
| PowerShell / Windows / git / GitHub Actions の挙動 | [references/powershell-windows.md](references/powershell-windows.md) |
| README・docs の書き方、markdownlint | [references/docs-style.md](references/docs-style.md) |

## 検証状態の記録場所

- タスク単位の詳細と検証結果: `docs/progress/<タスクID>-*.md` の「検証結果」節
- 全体の状態: `docs/PROGRESS.md` の「検証状態」（ビルド・テスト件数・ライセンス・GUI）
- 実装を変えたら上記の**数値と確認項目を書き換える**。古い件数が残ると次の人が誤判断する

## 関連スキル

- Issue の棚卸し・一括起票: [uaether-issue-audit](../uaether-issue-audit/SKILL.md)
