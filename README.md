# uaether

**OPC UA を中心軸に、工場設備を「情報モデル」として抽象化するデバイスサーバー ＋ 3D デジタルツイン基盤。ソースコードは閲覧用に公開しています。**

`ua`（OPC UA）と `aether`（エーテル：万物を繋ぐ媒質）を掛けた造語です。
PLC・CNC・計測器のデータを OPC UA 情報モデルとして集約し、Godot 上の 3D オブジェクトとして
表現・編集・操作すると同時に、外部 SCADA / MES へ OPC UA サーバーとして提供します。

> **ステータス:** Phase 1 実装中（設計確定済み）。OPC UA サーバーホスト・gRPC API・Web 管理コンソール
> （Blazor）が動作し、ブラウザ上でライブ値監視・デバイス接続・アドレス空間編集を確認できます。
> 詳細は [docs/PROGRESS.md](docs/PROGRESS.md)。

---

## 特徴

| 機能 | 内容 |
|---|---|
| **監視** | 設備状態・プロセス値をリアルタイムに可視化。Bad 品質をそのまま伝播 |
| **設備操作** | 実設備・仮想設備の両方へ書き込み・メソッド呼び出し。書き込みは初期状態で無効 |
| **デジタルツイン** | 3D 空間に glTF 設備を配置し、状態を連動表示（Godot 4 / Babylon.js） |
| **情報モデル編集** | アドレス空間をクライアント画面上で直感的に編集。NodeSet2 準拠＋コンパニオンモデル対応 |
| **外部公開** | 集約した情報を OPC UA サーバーとして提供。Reverse Connect 対応で工場 LAN のインバウンドを増やさない |
| **ノースバウンド** | MQTT / Kafka / HTTP / SQL などへ宣言的に配信。WAL バッファ・再送・at-least-once |
| **ドライバ拡張** | `IDriver` インターフェースでプラグイン可能。独自プロトコルを後付けできる |
| **多言語** | ICU グローバリゼーション必須。全言語・多通貨・RTL 対応を設計段階から前提 |

## 利用条件・著作権

ソースコードは**閲覧用**に公開していますが、オープンソースとしての利用許諾はありません。
著作権は n-arc studio（個人著作権者）に留保されます。

- ソフトウェアの利用、複製、改変、配布、二次的著作物の作成は許可していません。
- GitHub 上で閲覧やフォークができる場合も、GitHub 利用規約上の範囲を超えてコードを利用する許諾ではありません。
- 会社による製品化・運用などの権利関係は、現在提案前であり、本リポジトリの公開によって許諾されるものではありません。
- `docs/` と `schemas/` の文書・スキーマはソフトウェアとは別に CC BY 4.0 で提供します。第三者ソフトウェアは各ライセンスに従います。

> **過去の公開版について:** Git 履歴には Apache License 2.0 および Business Source License 1.1
> で公開された版があります。その条件で取得された過去版の利用許諾を、現在の表記によって
> 遡って取り消すことはできません。過去版は取得時点のライセンス条件に従います。

詳細は [LICENSE](LICENSE) と [docs/LICENSING.md](docs/LICENSING.md) を参照してください。

---

## アーキテクチャ

```
┌─────────────────────────────────────────────────────────────┐
│        Godot 4 Client (MIT) — Windows / Linux                │
│  AddressSpace Editor ・ 3D Scene (Digital Twin) ・ Config UI │
└───────────┬─────────────────────────────────────────────────┘
            │ gRPC (ストリーム) / WebSocket
            ├───────▶ Web UI（Blazor + Babylon.js）管理コンソール・2D HMI
            ▼
┌─────────────────────────────────────────────────────────────┐
│                  uaether-core (.NET 9)                       │
│  AddressSpace Manager ・ UaServer ・ ConfigStore              │
│  ────────────────────────────────────────────────────────   │
│  Driver Abstraction Layer (DAL)                             │
│    IDriver / IReadableDriver / IWritableDriver / ICallable  │
│      ▼     ▼      ▼      ▼                                  │
│   OPC UA  Modbus TCP  Virtual  …（プラグインで拡張）         │
│  ────────────────────────────────────────────────────────   │
│  Security & Audit ・ Diagnostics ・ Northbound               │
└─────────────────────────────────────────────────────────────┘
     ▼              ▼                    ▼
 実設備           仮想設備          外部 OPC UA クライアント
 （PLC/CNC）    （シミュレータ）    （SCADA / MES）
```

設計の全体像は [docs/DESIGN.md](docs/DESIGN.md)、プロトコル実装メモは [docs/PROTOCOLS.md](docs/PROTOCOLS.md)。

## プロジェクト構成

```
uaether/
├── src/
│   ├── Uaether.Core/                 NodeId / StatusCode / DataValue 等の共通型
│   ├── Uaether.AddressSpace/         NodeSet2・独自 XML（uaether-sugar）パーサと意味検証
│   ├── Uaether.Transforms/           値変換・スケーリング
│   ├── Uaether.Drivers.Abstractions/ IDriver / IDriverFactory（DAL）
│   ├── Uaether.Drivers.Modbus/       Modbus TCP ドライバ
│   ├── Uaether.Drivers.Virtual/      仮想設備ドライバ
│   ├── Uaether.Server/               OPC UA サーバーホスト
│   ├── Uaether.Scripting/            メソッド内装スクリプト
│   ├── Uaether.Host/             　 ASP.NET Core（Web UI / gRPC / OPC UA ホスト）
│   └── Uaether.Cli/                  CLI
├── tests/                            xUnit（Method_Condition_Result 命名）
├── uaether/api.proto                 クライアント契約
├── schemas/                          JSON Schema / XSD とサンプル
├── build/                            ライセンス検査・Godot ビルド
└── docs/                             設計書・進捗・ライセンス
```

## ビルドと実行

### 前提

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- PowerShell 7（`pwsh`）。ライセンス検査スクリプト用
- Godot クライアントをビルドする場合は [Godot 4](https://godotengine.org/)

### コマンド

```bash
dotnet restore uaether.slnx
dotnet build uaether.slnx -c Release
dotnet test uaether.slnx -c Release

# 実行（Web UI + OPC UA サーバー）
dotnet run --project src/Uaether.Host
# → http://localhost:5000（Web UI） / opc.tcp://localhost:4840/uaether（OPC UA）
```

ライセンス検査（禁止ライセンス混入でビルド失敗）:

```bash
dotnet tool restore
pwsh -File build/check-licenses.ps1
```

### 検証状態（2026-12-20）

- ビルド: 警告 0・エラー 0
- テスト: 全 85 件成功（Core / Drivers / AddressSpace / Transforms / Server）
- ライセンス: 29 依存すべて合格
- GUI: ダッシュボードのライブ値更新・デバイス接続切替・XML 適用後の
  ノードツリー反映を確認（[docs/progress/D8-web-ui.md](docs/progress/D8-web-ui.md)）

## ドライバ対応状況

| ドライバ | 状態 | ライセンス |
|---|---|---|
| Virtual（シミュレータ） | ✅ 実装済み | uaether 本体（利用許諾なし） |
| Modbus TCP | ✅ 実装済み | NModbus（MIT） |
| OPC UA Client | 🟡 実装中 | OPC Foundation MIT |
| Siemens S7comm | ⏳ 計画 | S7NetPlus（MIT） |
| EtherNet/IP CIP | ⏳ 計画 | libplctag（MPL 2.0） |
| MQTT | ⏳ 計画 | MQTTnet（Apache 2.0） |

**同梱しないプロトコル**（CC-Link / PROFINET / EtherCAT / FOCAS など）は、
ライセンス制約のため**外部プラグイン**として製品外で提供する。
理由は [LICENSE_POLICY.md](LICENSE_POLICY.md) の対象外プロトコル表を参照。

## フォーク・再配布

ソースコードの閲覧用公開であり、フォーク・改変・再配布・二次利用の許諾はありません。
詳細は [docs/FORKS.md](docs/FORKS.md)。

## 文書

| 文書 | 内容 |
|---|---|
| [docs/DESIGN.md](docs/DESIGN.md) | 設計書（全体像・アーキテクチャ・設計判断） |
| [docs/PROGRESS.md](docs/PROGRESS.md) | 実装進捗（Phase 1 タスク一覧） |
| [docs/ADDRESSSPACE.md](docs/ADDRESSSPACE.md) | アドレス空間モデルと `uaether-sugar` XSD |
| [docs/PROTOCOLS.md](docs/PROTOCOLS.md) | プロトコル別実装メモ |
| [docs/FORKS.md](docs/FORKS.md) | フォーク・再配布ガイドライン |
| [docs/LICENSING.md](docs/LICENSING.md) | 利用条件と権利関係 |
| [LICENSE_POLICY.md](LICENSE_POLICY.md) | 依存ライセンスの許容／禁止ポリシー |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | サードパーティライセンス一覧 |

---

## English (summary)

**uaether** is an OPC UA-centric device server and 3D digital-twin platform for factory
equipment. It aggregates PLC / CNC / instrument data into an OPC UA information model,
renders that model as 3D objects in Godot 4, and serves it to external SCADA / MES systems
as an OPC UA server — including Reverse Connect, so no inbound ports are opened on the
plant LAN.

- **Backend:** .NET 9 worker service. Driver abstraction layer (`IDriver`), address-space
  manager, OPC UA server, gRPC API, northbound connectors (MQTT / Kafka / HTTP / SQL).
- **Clients:** Godot 4 (3D digital twin) and Blazor + Babylon.js (management console, 2D HMI).
- **Extensible:** write your own driver against `IDriver` / the plugin SDK and keep it closed-source.

### License

The current source is publicly available for inspection only. It is **not licensed for reuse**.
No permission is granted to use, copy, modify, distribute, or create derivative works of the
software. Public visibility or a GitHub-hosted fork does not grant rights beyond those provided
by applicable law and GitHub's Terms of Service.

Earlier revisions were published under different license terms, including Apache License 2.0
and Business Source License 1.1.
Those terms are not retroactively withdrawn for copies received under them; see the license
attached to the specific revision.

Documentation and schemas under `docs/` and `schemas/` are separately licensed under CC BY 4.0.
Third-party dependencies retain their respective licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## 免責

本ソフトウェアは「現状有姿」で提供され、適用法が許容する限度で一切の保証をしません。
設備の制御に使用する場合のリスクと責任は使用者に帰します。
書き込み機能は初期状態で無効であり、権限・監査ログ・確認操作を必須とすることを前提に設計しています。
