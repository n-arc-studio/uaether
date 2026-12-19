# uaether ライセンスポリシー

本書は `docs/DESIGN.md` §7.0 を運用ルールに落としたものである。
**依存の追加・更新はすべて本書に照らして承認される。** 疑問がある場合は PR で先に相談すること。

## 大原則

**uaether 本体のソースコードは閲覧用に公開し、利用・改変・再配布を許諾しない。**
本書の許容／禁止ライセンス表は、将来の配布物に含める第三者依存の審査に適用する。

## 許容ライセンス

| ライセンス | 許容 | 条件 |
|---|---|---|
| MIT / BSD / ISC | ○ | 著作権表示の保持のみ |
| Apache 2.0 | ○ | NOTICE ファイル同梱、特許条項を確認 |
| MPL 2.0 | ○ | **変更したファイルのみ**ソース公開義務。アプリ全体はクローズ可 |
| LGPL 2.1 / 3 | ○ | **動的リンク必須**。`plugins/native/` に配置しユーザーが差し替え可能にする。変更時はソース公開 |
| SIL OFL 1.1 | ○ | フォント同梱・再配布自由。フォント単体の再販売のみ不可 |
| Unicode License / MIT | ○ | ICU データ・整形ライブラリ |
| PostgreSQL License | ○ | BSD 系パーミッシブ。著作権表示の保持のみ（Npgsql 等、→ §8.5.2） |
| CC BY 4.0 | ○ | ドキュメント・スキーマの配布に限り |

## 禁止ライセンス

| ライセンス | 理由 |
|---|---|
| **GPL / AGPL** | 静的リンクでアプリ全体のソース公開義務。AGPL はネットワーク提供でも義務が発生する |
| LGPL の**静的リンク** | 差し替え可能性を担保できないため |
| 有償 SDK（メーカー製） | 再配布不可・ロイヤルティ・ベンダーロックイン |
| 仕様非公開プロトコル | 実装自体がメーカー許諾を要する |
| Dual-licensed で「商用のみ有償」の一方を選択したもの | 実質有償と同義 |
| BSL / SSPL / FairSource / Commons Clause | 非 OSI。依存として採用する場合は個別の法務確認が必要 |

## uaether 本体のライセンス

**uaether のソフトウェアコードは All Rights Reserved（利用許諾なし）。**
公開目的は閲覧に限り、利用・複製・改変・配布・二次的著作物の作成を許諾しない。
著作権者の表示と条件は `LICENSE`、補足は `docs/LICENSING.md` を参照する。
`docs/` と `schemas/` の文書・スキーマは別途 CC BY 4.0 で提供する。

| 配布物 | ライセンス |
|---|---|
| `uaether-core`（サーバー） | **All Rights Reserved**（`LICENSE` 参照。利用許諾なし） |
| `Uaether.Drivers.Plugin.Sdk` | **All Rights Reserved**（利用許諾なし） |
| Godot クライアント（自社コード） | **All Rights Reserved** + Godot ランタイム MIT |
| ドキュメント・スキーマ | **CC BY 4.0** |

> 本表はリポジトリ内のコードの再利用許可を意味しない。
> NuGet 等の第三者依存は各ライセンスに従い、一覧は `THIRD-PARTY-NOTICES.md` を参照する。

## 既確認の重要依存（バージョン下限を固定する）

| 依存 | ライセンス | 注意 |
|---|---|---|
| `OPCFoundation.NetStandard.Opc.Ua.*` | **MIT**（"OPC Foundation MIT License 1.00"） | **1.5.x 以上を下限とする。** 1.4.x 系は同梱文書が *OPC REDISTRIBUTABLES Agreement of Use v1.3* であり、本ポリシーの許容一覧にない。**1.4.x へのダウングレードを禁止する** |
| `NModbus` | **MIT** | nuspec が `<license type="file">` のため SPDX 識別子を持たない。`check-licenses.ps1` がキャッシュ内の実文書から解決する |

## 運用ルール

1. **依存追加は PR でライセンス申告を必須とする**。PR 本文に「ライブラリ名 / バージョン / ライセンス / 同梱形式」を記載する
2. **CI の `license-checker` が禁止ライセンスを検知したらビルド失敗する**。ローカルでも `dotnet tool restore && dotnet licensecheck` を実行できること
3. **LGPL 依存は動的リンク**し、`plugins/native/` に配置してユーザーが差し替え可能にする
4. **禁止対象プロトコルは「外部プラグイン」として製品外**で提供する。`IDriver` インターフェースは製品に含めるが、実装は同梱しない
5. **`THIRD-PARTY-NOTICES.md` は CI で自動生成**し、インストーラと Web UI に表示する。手編集は禁止
6. **フォントは SIL OFL 1.1 であることを確認**してから同梱する（→ §12.7.6）
7. **`InvariantGlobalization=true` はビルドで禁止**（多言語対応が壊れるため。→ §12.7）。CI で検査する

## 対象外プロトコル（製品に同梱しない）

| プロトコル | 理由 | 対応 |
|---|---|---|
| CC-Link IE Field / CC-Link | CLPA ライセンス必須、仕様非公開 | 外部プラグイン提供可（製品外） |
| PROFINET IO | PI ライセンス必須 | 同上 |
| EtherCAT | SOEM が GPL | 同上。または Beckhoff TwinCAT の OPC UA サーバー経由 |
| Fanuc FOCAS | Fanuc 有償 SDK・再配布不可 | 同上。または Fanuc の OPC UA オプション経由 |
| Yaskawa MP3000/700 | メーカー有償 | 同上 |
| MELSOFT Connection | Mitsubishi 有償 | MC Protocol（SLMP）で代替 |

## 派生・フォーク

ソースコードの閲覧用公開であり、利用・フォークしたコードの利用・改変・配布は許諾しない。
GitHub 上で閲覧／フォークできる場合も GitHub 利用規約の範囲に限る（→ `docs/FORKS.md`）。
