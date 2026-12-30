# uaether

**OPC UA を中心軸に、工場設備を「情報モデル」として抽象化するデバイスサーバー ＋ 3D デジタルツイン基盤。ソースコードは閲覧用に公開しています。**

`ua`（OPC UA）と `aether`（エーテル：万物を繋ぐ媒質）を掛けた造語です。
PLC・CNC・計測器のデータを OPC UA 情報モデルとして集約し、3D オブジェクトとして表現・編集・操作すると同時に、
外部 SCADA / MES へ OPC UA サーバーとして提供します。

> **ステータス:** Phase 1 実装中（設計確定済み）。OPC UA サーバーホスト・gRPC API・Web 管理コンソール（Blazor）が動作しています。

## 何ができるか

- **監視** — 設備状態・プロセス値をリアルタイムに可視化（Bad 品質をそのまま伝播）
- **操作** — 実設備・仮想設備への書き込み・メソッド呼び出し（初期状態で書き込みは無効）
- **デジタルツイン** — 3D 空間に glTF 設備を配置し、状態を連動表示
- **情報モデル編集** — アドレス空間をクライアント画面上で編集（NodeSet2 準拠＋コンパニオンモデル）
- **外部公開** — OPC UA サーバーとして提供。Reverse Connect 対応で工場 LAN のインバウンドを増やさない
- **拡張** — ドライバ・ノースバウンドをプラグインで追加可能

## アーキテクチャの概要

.NET 10 のバックエンド（アドレス空間マネージャ・OPC UA サーバー・gRPC API・ドライバ抽象層）に、
Modbus TCP / 仮想設備などのドライバが接続し、Godot 4 クライアントと Blazor Web コンソールが
gRPC / WebSocket でつながります。

```
Godot 4 クライアント / Blazor Web コンソール
        | gRPC・WebSocket
        v
uaether-core (.NET 10) -- ドライバ層 --> 実設備 / 仮想設備
        +--> OPC UA サーバーとして外部 SCADA / MES に提供
```

## 利用条件

ソースコードは**閲覧用**の公開であり、利用・複製・改変・配布・二次的著作物の作成は許可していません。
著作権は n-arc studio（個人著作権者）に留保されます。
`docs/` と `schemas/` の文書・スキーマは CC BY 4.0、第三者ソフトウェアは各ライセンスに従います。

Git 履歴には Apache License 2.0 / BSL 1.1 で公開された版があり、その条件で取得された過去版の許諾は
遡って取り消されません。取得時点のライセンス条件に従ってください。

## 文書

| 文書 | 内容 |
|---|---|
| [docs/DESIGN.md](docs/DESIGN.md) | 設計書（アーキテクチャ・設計判断） |
| [docs/PROGRESS.md](docs/PROGRESS.md) | 実装進捗とビルド・実行手順 |
| [docs/RELEASE.md](docs/RELEASE.md) | リリース / 配布（MSI・AppImage・Docker、タグ運用、署名） |
| [docs/ADDRESSSPACE.md](docs/ADDRESSSPACE.md) | アドレス空間モデル |
| [docs/PROTOCOLS.md](docs/PROTOCOLS.md) | プロトコル別実装メモとドライバ対応状況 |
| [docs/LICENSING.md](docs/LICENSING.md) | 利用条件と権利関係 |
| [docs/FORKS.md](docs/FORKS.md) | フォーク・再配布ガイドライン |
| [LICENSE_POLICY.md](LICENSE_POLICY.md) | 依存ライセンスの許容／禁止ポリシー |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | サードパーティライセンス一覧 |

## 免責

本ソフトウェアは「現状有姿」で提供され、適用法が許容する限度で一切の保証をしません。
設備の制御に使用する場合のリスクと責任は使用者に帰します。
