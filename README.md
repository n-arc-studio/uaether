# uaether

**OPC UA を中心軸に、工場設備を「情報モデル」として抽象化するソース公開型のデバイスサーバー ＋ 3D デジタルツイン基盤。**

`ua`（OPC UA）と `aether`（エーテル：万物を繋ぐ媒質）を掛けた造語です。
PLC・CNC・計測器のデータを OPC UA 情報モデルとして集約し、Godot 上の 3D オブジェクトとして
表現・編集・操作すると同時に、外部 SCADA / MES へ OPC UA サーバーとして提供します。

> **ステータス:** Phase 1 実装中（設計確定済み）。OPC UA サーバーホストと gRPC API を実装中です。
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

## ライセンス（先に読むこと）

uaether は **[Business Source License 1.1（BUSL-1.1）](LICENSE)** で提供します。

| 用途 | 可否 |
|---|---|
| 閲覧・学習・研究・評価・PoC・開発／テスト環境での使用 | **自由（無償）** |
| 改変・フォーク・派生品の作成 | **自由（無償）** |
| 非生産環境での**無償**再配布 | **自由（無償）** |
| **本番環境での稼働（正式運用）** | **要ライセンス契約** |
| 顧客への納品・製品への組み込み | **要ライセンス契約** |
| **uaether およびその改変品・派生品を有償で販売すること** | **禁止** |

2 つの柱があります。

1. **正式運用は法人経由。** 個人が業務として本番運用する場合は、所属法人（Another Ware Co., Ltd.）を経由してライセンスを締結してください。手続は [docs/LICENSING.md](docs/LICENSING.md)。
2. **販売は禁止。** フォークして作り替えることは自由ですが、uaether（またはその派生品）を**それ自体に値をつけて売ることはできません**。有償で提供できるのは導入作業・教育・サポート等の付随役務、および MIT の SDK で作る独自ドライバです。詳細は [LICENSE の「付記：販売の禁止」](LICENSE)。

各バージョンは **Change Date（最初の一般配布日から 4 周年）経過後に Apache License 2.0 に切り替わります。**
その時点でそのバージョンの販売制限は消滅します。テキストは [LICENSE-APACHE-2.0](LICENSE-APACHE-2.0)。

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
│   ├── Uaether.Host/              　 Worker Service（gRPC / 設定永続化）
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
```

ライセンス検査（禁止ライセンス混入でビルド失敗）:

```bash
dotnet tool restore
pwsh -File build/check-licenses.ps1
```

### 検証状態（2026-12-20）

- ビルド: 警告 0・エラー 0
- テスト: 全 67 件成功（Drivers 47 / AddressSpace 15 / Transforms 5）
- ライセンス: 29 依存すべて合格

## ドライバ対応状況

| ドライバ | 状態 | ライセンス |
|---|---|---|
| Virtual（シミュレータ） | ✅ 実装済み | uaether 本体 |
| Modbus TCP | ✅ 実装済み | NModbus（MIT） |
| OPC UA Client | 🟡 実装中 | OPC Foundation MIT |
| Siemens S7comm | ⏳ 計画 | S7NetPlus（MIT） |
| EtherNet/IP CIP | ⏳ 計画 | libplctag（MPL 2.0） |
| MQTT | ⏳ 計画 | MQTTnet（Apache 2.0） |

**同梱しないプロトコル**（CC-Link / PROFINET / EtherCAT / FOCAS など）は、
ライセンス制約のため**外部プラグイン**として製品外で提供する。
理由は [LICENSE_POLICY.md](LICENSE_POLICY.md) の対象外プロトコル表を参照。

## フォーク・再配布

フォークして改変・再配布することは自由だが、BUSL-1.1 の条件（ライセンス表示の保持、
派生品も本ライセンスに従うこと、生産環境での使用には契約が必要）を満たすこと。
詳細は [docs/FORKS.md](docs/FORKS.md)。

## 文書

| 文書 | 内容 |
|---|---|
| [docs/DESIGN.md](docs/DESIGN.md) | 設計書（全体像・アーキテクチャ・設計判断） |
| [docs/PROGRESS.md](docs/PROGRESS.md) | 実装進捗（Phase 1 タスク一覧） |
| [docs/ADDRESSSPACE.md](docs/ADDRESSSPACE.md) | アドレス空間モデルと `uaether-sugar` XSD |
| [docs/PROTOCOLS.md](docs/PROTOCOLS.md) | プロトコル別実装メモ |
| [docs/FORKS.md](docs/FORKS.md) | フォーク・再配布ガイドライン |
| [docs/LICENSING.md](docs/LICENSING.md) | ライセンス契約の手続 |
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

uaether is licensed under the **Business Source License 1.1** ([LICENSE](LICENSE)).

- **Free:** viewing, learning, research, evaluation, PoC, development and test environments,
  forking, creating derivative works, and redistributing them **at no charge**.
- **Requires a commercial agreement:** production use (running it against real equipment or
  in a live process), shipping to customers, or embedding in a product.
- **Selling is prohibited:** you may fork and modify uaether freely, but you may **not** sell
  uaether or any derivative of it for a price. Paid work is limited to accompanying services
  (implementation, training, support) and your own assets/modules — including drivers built
  against the MIT-licensed plugin SDK.
- **Individuals using uaether for work must license it through their employer**
  (Another Ware Co., Ltd.). See [docs/LICENSING.md](docs/LICENSING.md).
- Each version converts to the **Apache License 2.0** ([LICENSE-APACHE-2.0](LICENSE-APACHE-2.0))
  four years after its first public distribution, at which point the selling restriction lapses
  for that version.

Third-party dependencies keep their own licenses (MIT / Apache 2.0 / MPL 2.0 / LGPL / SIL OFL),
listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Documentation and schemas are CC BY 4.0.

## 免責

本ソフトウェアは「現状有姿」で提供され、適用法が許容する限度で一切の保証をしません。
設備の制御に使用する場合のリスクと責任は使用者に帰します。
書き込み機能は初期状態で無効であり、権限・監査ログ・確認操作を必須とすることを前提に設計しています。
