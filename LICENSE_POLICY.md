# uaether ライセンスポリシー

本書は `docs/DESIGN.md` §7.0 を運用ルールに落としたものである。
**依存の追加・更新はすべて本書に照らして承認される。** 疑問がある場合は PR で先に相談すること。

## 大原則

**uaether は「フリーに配布可能」を設計上の必須条件とする。**
有償 SDK・再配布不可なライブラリ・仕様非公開プロトコルは製品に同梱しない。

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
| 自社コード | ○ | — |

## 禁止ライセンス

| ライセンス | 理由 |
|---|---|
| **GPL / AGPL** | 静的リンクでアプリ全体のソース公開義務。AGPL はネットワーク提供でも義務が発生する |
| LGPL の**静的リンク** | 差し替え可能性を担保できないため |
| 有償 SDK（メーカー製） | 再配布不可・ロイヤルティ・ベンダーロックイン |
| 仕様非公開プロトコル | 実装自体がメーカー許諾を要する |
| Dual-licensed で「商用のみ有償」の一方を選択したもの | 実質有償と同義 |
| BSL / SSPL / FairSource / Commons Clause | 非 OSI。自社が BUSL を使う以上、同梱すると帰属関係が混乱する |

## uaether 本体のライセンス

**uaether 本体は Business Source License 1.1（BUSL-1.1）。** 各バージョンは Change Date
（最初の一般配布日から 4 周年）経過後に Apache 2.0 へ切り替わる。
非生産環境での使用・改変・フォーク・無償再配布は自由、
**本番環境での稼働・第三者への提供はライセンス契約を要し、
uaether 本体・派生品の有償販売は契約でも原則認めない。**
契約手続は `docs/LICENSING.md`、本文は `LICENSE`。

| 配布物 | ライセンス |
|---|---|
| `uaether-core`（サーバー） | **BUSL-1.1**（`LICENSE` 参照。Change Date 後は **Apache 2.0**） |
| `Uaether.Drivers.Plugin.Sdk` | **MIT** |
| Godot クライアント（自社コード） | **BUSL-1.1** + Godot ランタイム MIT |
| ドキュメント・スキーマ | **CC BY 4.0** |
| Apache 2.0 テキスト（Change License 用） | `LICENSE-APACHE-2.0` |

> **注意:** 「フリーに配布可能」という大原則は **uaether 同梱のサードパーティ依存**に対する
> 制約であり、uaether 本体の配布条件（BUSL-1.1）とは別問題である。
> 本体を BUSL にしたことで、依存側に BSL / SSPL / FairSource 等の
> ソース公開型だが非 OSI ライセンスを導入する口は**さらに狭まる**（上記禁止一覧）。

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

uaether をフォークして配布する場合の条件は `docs/FORKS.md` を参照すること。
BUSL-1.1 の条件（ライセンス表示の conspicuous display、派生品も本ライセンスに従う、
生産環境での使用には契約が必要）を満たす限り自由である。
