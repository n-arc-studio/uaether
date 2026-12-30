# uaether 設計書

**バージョン:** 0.1（初版）
**日付:** 2026-12-19
**ステータス:** Phase 1 完了（2026-12-24、出口条件達成。進捗は [PROGRESS.md](PROGRESS.md)）

---

## 1. 概要

### 1.1 プロジェクト名

**uaether** — "ua"（OPC UA）と "aether"（エーテル：万物を繋ぐ媒質）を掛けた造語。
工場設備を OPC UA 情報モデルとして抽象化し、**Godot（MIT）**上の 3D オブジェクトとして
表現・編集・操作するシステム。

### 1.2 目的

| 目的 | 内容 |
|---|---|
| 監視 | 設備状態・プロセス値をリアルタイムに可視化 |
| 設備操作 | 実設備・仮想設備の両方へ書き込み・メソッド呼び出し |
| デジタルツイン | 3D 空間に設備を配置し、状態を連動表示 |
| 情報モデル編集 | アドレス空間 XML をクライアント画面上で直感的に編集 |
| 外部公開 | 集約した情報を OPC UA サーバーとして外部システムへ提供 |

### 1.3 実行環境

| 要素 | OS |
|---|---|
| uaether-core（バックエンド） | Windows / Linux |
| **Godot クライアント**（3D デジタルツイン） | Windows / Linux |
| **Web UI**（管理コンソール・2D HMI） | ブラウザ |
| 外部 OPC UA クライアント | 任意 |

### 1.4 規模要件

- 接続設備数：実質無制限（固定上限なし。リソースと設備側の制約に依存）
- アドレス空間：XML インポート対応（NodeSet2 + メーカー独自 XML）
- 設定：すべてフロントエンド（Godot クライアント / Web UI）から編集可能

---

## 2. 全体アーキテクチャ

```
┌─────────────────────────────────────────────────────────────┐
│        Godot 4 Client (MIT) — Windows / Linux                │
│                                                              │
│  ┌────────────────┐  ┌────────────────┐  ┌────────────────┐  │
│  │ AddressSpace   │  │  3D Scene      │  │  Config UI     │  │
│  │ Editor         │  │  (Digital Twin)│  │  (設定管理)     │  │
│  │ ・ツリー編集    │  │ ・glTF 設備配置 │  │ ・接続設定      │  │
│  │ ・ノード属性    │  │ ・状態連動     │  │ ・ドライバ設定  │  │
│  │ ・ドライバ割当  │  │ ・選択連動     │  │ ・XML インポート│  │
│  │ ・ライブプレビュー│ └────────────────┘  └────────────────┘  │
│  └────────┬───────┘                                          │
│           │ gRPC (ストリーム) / WebSocket                     │
└───────────┼──────────────────────────────────────────────────┘
            │        ┌───────────────────────────────────────┐
            ├───────▶│ Web UI（Blazor + Babylon.js）          │
            │        │  管理コンソール・2D HMI・ブラウザ表示   │
            │        └───────────────────────────────────────┘
            ▼
┌─────────────────────────────────────────────────────────────┐
│                  uaether-core (.NET 10)                      │
│                                                              │
│  ┌──────────────┐  ┌──────────────┐  ┌──────────────────┐   │
│  │ AddressSpace │  │  UaServer    │  │  ConfigStore     │   │
│  │ Manager      │  │  (OPC UA     │  │  (設定永続化・    │   │
│  │ (モデル管理)  │  │   Server)    │  │   バージョン管理) │   │
│  └──────┬───────┘  └──────┬───────┘  └────────┬─────────┘   │
│         │                 │                   │              │
│  ┌──────┴─────────────────┴───────────────────┴─────────┐    │
│  │           Driver Abstraction Layer (DAL)             │    │
│  │   IDriver / IReadable / IWritable / ICallable        │    │
│  └───┬────┬────┬────┬────┬────┬────┬────┬────┬────┬────┬─┘    │
│      │    │    │    │    │    │    │    │    │    │    │      │
│      ▼    ▼    ▼    ▼    ▼    ▼    ▼    ▼    ▼    ▼    ▼      │
│   OPCUA Modbus S7   MC   FINS EIP  BACnet MQTT HTTP 仮想 独自 │
│   Client TCP/RTU comm 协议 协议  CIP  /IP            設備 系  │
│                                                              │
│  ┌──────────────────────────────────────────────────────┐    │
│  │  Security & Audit（認証・権限・監査ログ・4 目承認）    │    │
│  └──────────────────────────────────────────────────────┘    │
│  ┌──────────────────────────────────────────────────────┐    │
│  │  運用基盤                                            │    │
│  │  Diagnostics（/healthz /metrics）/ Backup / Web UI   │    │
│  │  UpdateAgent（別プロセス）/ CLI                      │    │
│  └──────────────────────────────────────────────────────┘    │
│  ┌──────────────────────────────────────────────────────┐    │
│  │  Northbound（外部連携：MQTT/Kafka/HTTP/SQL/…、→ §8.5）│    │
│  │  WAL  buffered・再送・at-least-once                   │    │
│  └──────────────────────────────────────────────────────┘    │
└─────────────────────────────────────────────────────────────┘
     │              │                    │              │        │
     ▼              ▼                    ▼              ▼        ▼
 実設備（PLC/   仮想設備          外部 OPC UA      Prometheus /  MQTT / Kafka /
 CNC/計測器）   （シミュレータ）  クライアント      Zabbix /      HTTP / SQL /
                                 （SCADA/MES）     Web 管理      OpenTelemetry
                                 ↑ Reverse Connect で
                                   サーバー側から接続（→ §8.4.13）
```

### 2.1 設計原則

1. **バックエンドが設備連携の中心**。クライアント（Godot / Web）は描画・編集 UI に専念し、通信・状態管理の責務を持たない。
2. **実設備と仮想設備を同一インターフェースで扱う**。ドライバ層で抽象化し、上層は区別しない（ただしメタデータで明示）。
3. **設定の正本はバックエンド**。クライアントは API 経由で読み書きし、クライアントを閉じても設定・接続は継続する。
4. **書き込みは初期状態で無効**。権限・監査・確認を必須とする。
5. **ドライバはプラグイン可能**。メーカー独自プロトコルを後付けできる。
6. **接続は「守る側が要求を出す方向」に張る**。工場 LAN の境界でインバウンドを増やす選択肢は常に最後にする。外部 OPC UA クライアントへは OPC UA 標準の **Reverse Connect**、Fleet 経路は **Pull** で対応する（→ §8.4.13 / §5.6.6）。
7. **収集した値は外部へ出せる**。UA を残したまま、MQTT / Kafka / HTTP / SQL などへ宣言的に配信する（→ §8.5）。
8. **フリーに配布できないものは製品に入れない**。有償 SDK・GPL 系・仕様非公開プロトコルは
   製品外（外部プラグイン）とし、代替経路（OPC UA 集約）を優先する（→ §7.0）。

---

## 3. プロジェクト構成

```
uaether/
├── uaether.slnx                       # .NET 9 SDK は XML 形式（.slnx）を生成
├── src/
│   ├── Uaether.Core/                  # ドメインモデル、共通型
│   ├── Uaether.AddressSpace/          # アドレス空間モデル・XML パース
│   ├── Uaether.Drivers/               # DAL + 各ドライバ
│   │   ├── Uaether.Drivers.Abstractions/
│   │   ├── Uaether.Drivers.Modbus/
│   │   ├── Uaether.Drivers.OpcUaClient/
│   │   ├── Uaether.Drivers.S7/
│   │   ├── Uaether.Drivers.McProtocol/
│   │   ├── Uaether.Drivers.Fins/
│   │   ├── Uaether.Drivers.EthernetIp/
│   │   ├── Uaether.Drivers.Virtual/
│   │   └── Uaether.Drivers.Serial.Generic/
│   ├── Uaether.Server/                # OPC UA サーバー + gRPC/WebSocket API
│   ├── Uaether.Config/                # 設定永続化・検証・バージョン管理
│   ├── Uaether.Security/              # 認証・権限・監査
│   ├── Uaether.FileTransfer/          # FileNode / IFileTransferDriver
│   ├── Uaether.Update/                # UpdateAgent（OTA・A/B スイッチオーバー）
│   ├── Uaether.Diagnostics/           # ServerDiagnostics / /healthz / /metrics
│   ├── Uaether.Scripting/             # Jint/Lua エンジン + ua.* API + サンドボックス（→ §8.4.12）
│   ├── Uaether.L10n/                  # リソース読込、ICU、フォールバック鎖、LocalizedText 解決（→ §12.7）
│   ├── Uaether.Transforms/            # データ変換パイプライン（→ §4.6）
│   ├── Uaether.Northbound/            # 外部システム連携（MQTT/Kafka/HTTP/…、→ §8.5）
│   ├── Uaether.Fleet/                 # 統合管理：台帳・死活・ロールアウト（→ §5.6）
│   ├── Uaether.Fleet.Relay/           # ゲートウェイ集約・中継（大規模用）
│   ├── Uaether.Backup/                # IBackupService（整合スナップショット・DR）
│   ├── Uaether.Web/                   # 組み込み Web 管理コンソール + REST
│   ├── Uaether.Cli/                   # uaether-cli
│   └── Uaether.Drivers.Plugin.Sdk/    # ドライバ開発用 SDK（インターフェースのみ）
├── plugins/                           # 外部ドライバ（動的ロード・製品外配布）
│   ├── drivers/                       # スクリプトドライバ（→ §6.6）
│   │   ├── heat_treater.js
│   │   └── heat-treater.yaml          # 宣言 + ConfigSchema
│   └── native/                        # ネイティブ依存（win-x64 / linux-x64）
├── client/
│   └── UaetherGodot/                  # Godot 4 (.NET / C#) プロジェクト
│       ├── project.godot
│       ├── scenes/                    # .tscn（テキスト形式・差分管理可）
│       ├── scripts/                   # GDScript は使わず C# に統一
│       │   ├── Network/               # gRPC/WebSocket クライアント
│       │   ├── AddressSpaceEditor/
│       │   ├── DigitalTwin/           # glTF ロード、状態連動
│       │   ├── Fleet/                 # 統合管理（→ §5.6）
│       │   ├── ConfigUI/
│       │   └── Platform/              # IPlatformServices 実装
│       │       ├── Windows/
│       │       └── Linux/
│       ├── assets/models/             # glTF 2.0 設備モデル
│       └── addons/                    # アドオン（ライセンス確認済みのみ）
├── web/
│   └── UaetherWeb/                    # Blazor + Babylon.js（管理・2D HMI）
├── uaether/
│   └── api.proto                      # gRPC API 定義（→ §5.3）
├── schemas/
│   ├── uaether-sugar.xsd              # 糖衣記法スキーマ（NodeSet2 へ変換、→ §4.1.2）
│   ├── uaether-scene.schema.json      # シーン記述（エンジン非依存）
│   ├── update-manifest.schema.json    # 配信マニフェスト（→ §8.4.9）
│   ├── uaether-config.nodeset2.xml    # uaether 固有の型宣言（urn:uaether:config、→ §4.1.1）
│   └── samples/                       # XSD 検証用フィクスチャ（CI で検証）
├── companions/                        # コンパニオンモデルの NodeSet2（→ §4.7.6）
│   ├── _manifest.json                 # 取得元・版・SHA-256・再配布条件
│   ├── plcopen/
│   ├── cnc/
│   └── pa-dim/
├── fleet/                             # FleetManager 側台帳（Git 管理可、→ §5.6）
│   ├── registry.json                  # ゲートウェイ台帳（→ §5.6.2）
│   ├── devices.json                   # 設備 ↔ ゲートウェイ紐づけ台帳（→ §5.6.4）
│   ├── templates/                     # アドレス空間編集テンプレート（→ §5.6.3）
│   │   └── <template>.xml
│   └── drafts/                        # 未適用の編集ドラフト（監査対象）
├── build/
│   ├── godot-build.ps1                # Windows ビルド
│   ├── godot-build.sh                 # Linux ビルド
│   └── check-licenses.ps1             # ライセンス検査（→ §7.0）
├── resources/
│   ├── l10n/                          # 多言語リソース（→ §12.7.3）
│   │   ├── uaether.<culture>.json
│   │   ├── errors.<culture>.json
│   │   ├── nodes.<culture>.json
│   │   ├── units.<culture>.json
│   │   └── _meta.json
│   ├── fonts/                         # Noto Sans / CJK / Arabic / Thai / Devanagari（OFL）
│   └── glossary.csv                   # 翻訳用語集（→ §12.7.8）
├── scripts/                           # ユーザー追加のメソッド内装スクリプト（→ §8.4.12）
│   └── <line>/<method>.js | .lua
├── README.md                          # プロジェクト概要
├── LICENSE                            # ソフトウェアの利用条件（閲覧のみ、利用許諾なし）
├── THIRD-PARTY-NOTICES.md             # 依存ライセンス一覧（CI で自動生成）
├── LICENSE_POLICY.md                  # §7.0 の運用ルール
├── tests/
│   ├── Uaether.Core.Tests/
│   ├── Uaether.AddressSpace.Tests/
│   └── Uaether.Drivers.Tests/
└── docs/
    ├── DESIGN.md                      # 本書
    ├── PROTOCOLS.md                   # プロトコル対応詳細
    ├── ADDRESSSPACE.md                # XML スキーマ仕様
    ├── FORKS.md                       # フォーク・再配布ガイドライン
    └── LICENSING.md                   # 利用条件と権利関係
```

---

## 4. アドレス空間モデル

### 4.1 基準：**仕様に準拠し、独自の拡張を行わない**

**uaether のアドレス空間は OPC UA 仕様の範囲内で構成する。** 仕様に存在しない
属性・参照・XML 要素をアドレス空間に発明しない。これは方針ではなく**制約**である。

| 規則 | 内容 |
|---|---|
| **内部表現は NodeSet2 のみ** | アドレス空間のオンメモリ・オンディスク・転送形式は **OPC UA NodeSet2**（`http://opcfoundation.org/UA/2008/02/Types.xsd`）のみ。uaether 固有の XML 形式を**内部に持たない** |
| **拡張属性を作らない** | UA のノード属性は仕様が定義するものだけを使う。`uaether:Scale` のような**属性の発明は禁止** |
| **メタデータはノードで表す** | uaether 固有の設定（ドライバ割当・変換・配信）は **Property 変数**（`HasProperty`）と、uaether 名前空間の **ObjectType / VariableType / ReferenceType 宣言**で表す。これは UA の正規の拡張機構であり、コンパニオン仕様と同じ書き方 |
| **コンパニオン仕様を汚さない** | 他社が定義したコンパニオンモデルの型・NodeId・参照を**改変しない**。uaether 固有の設定は**別名前空間の参照**で隣にぶら下げる |
| **名前空間 URI の厳格管理** | 全名前空間 URI を台帳で管理（→ §8.4.10）。衝突・変更・削除禁止 |

#### 4.1.1 uaether 固有設定の標準的な表現

「拡張しない」ことは「設定を持てない」ことではない。UA には**型を宣言してメタデータを
ノードとして公開する**正規の手段があり、コンパニオン仕様は例外なくこの仕組みで書かれている。

| uaether 機能 | 標準的な表現 | 備考 |
|---|---|---|
| ドライバ割当 | `uaether:DriverMappingType`（ObjectType）のインスタンスを `uaether:hasDriverMapping` で対象 Variable に接続。子 Property に `DeviceId` / `Address` / `DataType` … | 参照型は uaether 名前空間で宣言 |
| データ変換 | `uaether:TransformPipelineType`（ObjectType）＋ 子として `uaether:TransformStageType` のインスタンス列。各段は `Index` / `Kind` / `Params` Property | 段順は `Index` Property で表現（参照の並び順に依存しない） |
| 外部配信 | `uaether:PublishType`（ObjectType）＋ `Connector` / `Topic` / `Format` … Property | → §8.5.4 |
| 3D シーン参照 | `uaether:SceneObjectType` ＋ `Model` / `Position` / `Rotation` / `Scale` Property | → §5.5.2 |
| 状態マッピング | `uaether:StateMappingType` ＋ 子 `uaether:StateMappingEntryType` | 3D 表示用 |
| 操作ポリシー | `uaether:OperationType` ＋ `RequiresConfirmation` / `Permission` Property | → §8.4.11 |
| 単位・範囲 | **標準属性のまま**（`EngineeringUnits` / `EURange` / `InstrumentRange` / `ValuePrecision`） | 元から標準にある。拡張不要 |
| アラーム限界 | **標準の Alarm & Condition 機構**（`ExcludedChildren`、Limit Properties） | 独自 `AlarmLimits` は使わない |
| 多言語表示名 | **標準の `DisplayName` / `Description`（`LocalizedText`）** ＋ `SupportedLocales` | → §12.7.4 |

**型宣言の置き場所**：uaether 固有の ObjectType / VariableType / ReferenceType / DataType は
`urn:uaether:config`（Version 付き）で宣言し、**NodeSet2 ファイルとして同梱**する。
外部 UA クライアントはこれらの型を `Browse` / `GetNodes` で辿れるため、
uaether 専用クライアントを作らなくても設定を**読み出せる**。

> **書き込みについて**：Property は UA 標準の `Write` サービスで変更できる。
> ただし設定変更は Property 書き込みではなく **uaether の `ApplyEdit` / gRPC API** を
> 経由させる（検証・楽観ロック・監査・承認を通すため）。Property 書き込みは既定で
> `CurrentRead` のみ（読み取り専用）とし、API 経由のみ変更可能にする。

#### 4.1.2 糖衣記法（UI・CLI・人間編集用）

NodeSet2 は冗長で人間が編集しにくい（1 ノードに数十行）。そのため**読み書き専用の
糖衣記法**を用意するが、これは**アドレス空間の表現ではない**。

```
糖衣記法（uaether-sugar）
   │ インポート：正規化 → NodeSet2 → セマンティック検証 → アドレス空間
   ▼
NodeSet2（内部表現・永続化・転送・エクスポート）
```

| 項目 | 規則 |
|---|---|
| 糖衣の位置づけ | **入力の受け口**。糖衣を内部状態にしない。常に対象ゲートウェイの NodeSet2 が正本 |
| エクスポート | **NodeSet2 のみ**。糖衣へのエクスポートはしない（二重表現による漂移を防ぐ） |
| 糖衣スキーマ | `schemas/uaether-sugar.xsd`（旧 `uaether-addressspace.xsd` を改名・役割限定） |
| 本書の XML 例 | §4.2 / §4.5 / §4.6 / §8.5.4 の例は**すべて糖衣記法**。NodeSet2 への変換規則は §4.1.1 の表に従う |
| 双方向性 | 糖衣 → NodeSet2 は単方向。**NodeSet2 に糖衣情報で失われるものはない**（Property へ完全展開するため） |

#### 4.1.3 NodeId 割当範囲（安定性の担保）

#### 4.1.1 NodeId 割当範囲（安定性の担保）

NodeId は**一度払い出したら永久に変わらない**。履歴・監査・クライアントのブックマークが
NodeId をキーにしているため、再インポートや並び替えで再採番してはならない。

| 範囲 | 用途 | 割当主体 |
|---|---|---|
| `ns=0;i=*` | UA 標準ノード | OPC Foundation（読み取り専用） |
| `ns=1;i=1..999` | uaether システムノード（`ServerStatus`、`SelfDiagnostics`、`FileTransfer` 等） | 製品が固定定義（リソースファイル） |
| `ns=1;i=1000..4999` | 予約（将来の拡張） | 製品のみ。ユーザーは使用不可 |
| `ns=1;i=5000..9_999_999` | ユーザー定義ノード | インポート時に自動採番。**一度払い出したら不変** |
| `ns=1;s=*` | シンボリック NodeId | ユーザー定義可。`BrowsePath` と一意性検証必須 |
| `ns≥2` | メーカー／ドライバ名前空間 | インポート時に `urn:` 単位で採番。URI → Index 対応表を永続化 |

**永続化規則**

- インポート時に `SymbolicName`（または `BrowsePath`）→ NodeId の対応表（`NodeIdMap`）を
  ConfigStore に保存する
- 再インポート時は**まず対応表で照合**し、既存ノードには新しい NodeId を払い出さない
- 対応表にない新規ノードのみ採番する。削除されたノードの NodeId は**再利用しない**
- 対応表が壊れた場合、NodeId の復元は不可能であるため、バックアップに必ず含める（→ §10.4）
- 衝突（同一 `BrowsePath` に複数 NodeId）はインポートエラー。暗黙に解決しない

### 4.2 糖衣記法の例（NodeSet2 へ変換される）

> **注意**：以下は §4.1.2 の糖衣記法であり、**アドレス空間の内部表現ではない**。
> 変換規則は §4.1.1 の表に従う。`urn:uaether:extensions` は糖衣スキーマの名前空間で、
> アドレス空間に露出する uaether 型は `urn:uaether:config` に置く（→ §4.1.1）。

```xml
<?xml version="1.0" encoding="utf-8"?>
<uaether:AddressSpace
    xmlns:ua="http://opcfoundation.org/UA/2008/02/Types.xsd"
    xmlns:uaether="urn:uaether:extensions"
    SchemaVersion="1.0">

  <uaether:Namespaces>
    <uaether:Namespace Index="1" Uri="urn:uaether:factory" />
    <uaether:Namespace Index="2" Uri="urn:mitsubishi:fx5u" />
  </uaether:Namespaces>

  <!-- ノード定義 -->
  <uaether:Nodes>
    <uaether:Node NodeId="ns=1;i=1001"
                  BrowseName="1:Line01"
                  DisplayName="ライン01"
                  NodeClass="Object"
                  ParentNodeId="ns=1;i=5001">

      <!-- ドライバ割当 -->
      <uaether:DeviceRef DeviceId="plc-s7-001" />

      <!-- 表示設定（エンジン非依存。glTF シーン参照） -->
      <uaether:SceneObject Model="models/factory/conveyor_line.gltf"
                           NodeName="Line01"
                           Position="0,0,0"
                           Rotation="0,0,0"
                           Scale="1,1,1" />

      <!-- 状態マッピング（3D 表示用） -->
      <uaether:StateMapping Variable="ns=1;i=1010">
        <uaether:State Value="0" Label="停止"  Color="#808080" Animation="idle" />
        <uaether:State Value="1" Label="稼働"  Color="#00FF00" Animation="run"  />
        <uaether:State Value="2" Label="異常"  Color="#FF0000" Animation="alarm"/>
      </uaether:StateMapping>
    </uaether:Node>

    <uaether:Node NodeId="ns=1;i=1002"
                  BrowseName="1:Temp"
                  DisplayName="温度"
                  NodeClass="Variable"
                  ParentNodeId="ns=1;i=1001"
                  DataType="Double"
                  AccessLevel="CurrentRead|CurrentWrite"
                  ValueRank="Scalar">

      <uaether:DriverMapping DeviceId="plc-modbus-001"
                             RegisterType="Holding"
                             Address="40001"
                             DataType="Int16"
                             Scale="0.1"
                             Offset="0"
                             Unit="°C"
                             Deadband="0.05" />

      <!-- アナログ項目の標準属性（UA 準拠） -->
      <uaether:EngineeringUnits Symbol="°C" NamespaceIndex="0" UnitId="20"/>
      <uaether:EURange Low="0" High="150" />
      <uaether:InstrumentRange Low="-5" High="120" />
      <uaether:ValuePrecision>0.1</uaether:ValuePrecision>
      <uaether:AlarmLimits Low="0" High="80" CriticalLow="-10" CriticalHigh="100" />
    </uaether:Node>

    <!-- 状態機械（デジタルツインのアニメーションと直結） -->
    <uaether:Node NodeId="ns=1;i=1010"
                  BrowseName="1:RunState"
                  DisplayName="稼働状態"
                  NodeClass="Variable"
                  ParentNodeId="ns=1;i=1001"
                  DataType="uaether:MachineStateType">
      <uaether:StateMachine>
        <uaether:State Id="0" Name="Stopped"  Transition="Start"  />
        <uaether:State Id="1" Name="Running"  Transition="Stop"   />
        <uaether:State Id="2" Name="Faulted"  Transition="Reset"  />
      </uaether:StateMachine>
    </uaether:Node>

    <!-- メソッド（操作） -->
    <uaether:Node NodeId="ns=1;i=1100"
                  BrowseName="1:Start"
                  DisplayName="起動"
                  NodeClass="Method"
                  ParentNodeId="ns=1;i=1001">
      <uaether:DriverMapping DeviceId="plc-s7-001"
                             WriteTarget="DB100.DBX0.0"
                             WriteValue="true" />
      <uaether:Operation RequiresConfirmation="true"
                         Permission="operator.line01.start" />
    </uaether:Node>
  </uaether:Nodes>

  <!-- 型定義（NodeSet2 互換） -->
  <uaether:Types>
    <!-- DataType / ObjectType / VariableType の定義 -->
  </uaether:Types>
</uaether:AddressSpace>
```

#### 4.2.1 ノード単位の配信宣言（`uaether:Publish`）

Variable に `<uaether:Publish>` をぶら下げることで、そのノードの値を
**外部システムへ配信する**設定をアドレス空間内に宣言する。

```xml
<uaether:Publish Connector="mqtt-plant" Topic="plant1/line01/temp"
                 Format="Json" Content="Full" Trigger="OnChange"
                 Batch="true" BatchMaxMs="500">
  <Field Source="BrowseName" Name="tag" />
  <Field Source="Value"      Name="value" Format="F1" />
  <Field Source="Quality"    Name="quality" />
</uaether:Publish>
```

- **`Variable` のみ有効**（`PUBLISH_ON_NON_VARIABLE`）
- `<Field>` は変換ステージと同じく **prefix なし**（unqualified）で書く（→ §4.6.2 の記述規則）
- 配信する**値は変換後の値**（→ §4.6）。生値が必要なら `<Field Source="Raw">` を入れる
- コネクタの定義（接続先・認証・再送方針）はノードではなく**サーバー設定**に置く
- 詳細・属性一覧・コネクタ種別は → **§8.5**

### 4.3 C# モデル（抜粋）

```csharp
namespace Uaether.AddressSpace;

public sealed class AddressSpaceModel
{
    public int SchemaVersion { get; init; }
    public IReadOnlyList<NamespaceEntry> Namespaces { get; init; }
    public IReadOnlyDictionary<NodeId, NodeEntry> Nodes { get; init; }

    public NodeEntry? Get(NodeId id);
    public IEnumerable<NodeEntry> ChildrenOf(NodeId parentId);
    public AddressSpaceModel Clone();
}

public sealed class NodeEntry
{
    public NodeId NodeId { get; init; }
    public QualifiedName BrowseName { get; init; }
    public LocalizedText DisplayName { get; init; }
    public NodeClass NodeClass { get; init; }
    public NodeId? ParentNodeId { get; init; }

    public DriverMapping? DriverMapping { get; init; }
    public SceneObjectConfig? SceneObject { get; init; }   // エンジン非依存
    public StateMappingConfig? StateMapping { get; init; }
    public OperationConfig? Operation { get; init; }

    public ImmutableDictionary<string, string> Attributes { get; init; }
}

public sealed record DriverMapping
{
    public string DeviceId { get; init; }
    public string? RegisterType { get; init; }   // Holding / Coil / Input ...
    public string? Address { get; init; }        // "40001", "DB100.DBW4", "D100"
    public string? DataType { get; init; }       // ドライバ側の型
    public double Scale { get; init; } = 1.0;
    public double Offset { get; init; } = 0.0;
    public string? Unit { get; init; }
    public double? Deadband { get; init; }
}
```

### 4.4 インポート・エクスポート

| 機能 | 説明 |
|---|---|
| **NodeSet2 インポート（正）** | 標準 NodeSet2 を読み、そのままアドレス空間へロードする。**変換しない** |
| **コンパニオンモデル インポート（正）** | OPC Foundation 公開のコンパニオン NodeSet2 を読み込む（→ §4.7） |
| 糖衣記法インポート | `uaether-sugar.xsd` を検証 → **NodeSet2 へ正規化** → 上記と同じ経路 |
| メーカー独自 XML インポート | 変換器（`IAddressSpaceImporter`）で**標準 NodeSet2 + uaether 設定ノード**へ変換 |
| **CSV / Excel インポート** | 現場のタグリスト（Excel）を取り込み。列マッピング UI、単位・スケール・アドレス列を標準属性＋設定ノードへ変換 |
| **既存 SCADA タグ移行** | Keyence / Omron / Wonderware 等のタグ DB からの移行ツール（`IAddressSpaceImporter` として実装） |
| エクスポート | **NodeSet2 のみ**。糖衣形式へのエクスポートはしない（二重表現による漂移を防ぐ、→ §4.1.2） |
| 検証 | スキーマ検証 + 参照整合性チェック（循環参照、欠落 ParentNodeId など） |
| 差分プレビュー | 既存モデルとの差分をクライアント表示 → 承認後に適用 |
| Undo/Redo | 編集操作はすべてコマンドパターンで記録 |

```csharp
public interface IAddressSpaceImporter
{
    string FormatName { get; }                    // "NodeSet2", "Keyence-X", "Omron-NJ"
    bool CanHandle(Stream stream);
    ImportResult Import(Stream stream, ImportOptions options);
}

public sealed record ImportResult
{
    public AddressSpaceModel Model { get; init; }
    public IReadOnlyList<ImportDiagnostic> Diagnostics { get; init; }
    public AddressSpaceDiff Diff { get; init; }
}
```

**XML セキュリティ:**
- `XmlReaderSettings.DtdProcessing = DtdProcessing.Prohibit`（外部エンティティ無効化）
- インポートサイズ上限（既定 50 MB、設定可能）
- 読み取り専用ストリームで受け取り、適用は明示的な承認操作を要求

### 4.5 構造体・配列ノード

現場のデータは「温度 1 点」ではなく **レシピ構造体・アラーム配列・多軸座標** の形で
出てくる。OPC UA の構造体型を第一級で扱い、**ネスト（構造体の構造体、構造体配列、
配列の配列）**を可能な限りサポートする。

#### 4.5.1 型定義

NodeSet2 の `DataType` + `DataTypeEncoding` に準拠し、uaether は XML で宣言的に書ける。

```xml
<uaether:Types>

  <!-- 基本構造体 -->
  <uaether:StructureType Name="RecipeType"
                         DefaultEncoding="Binary"
                         Version="1.2">
    <uaether:Field Name="RecipeId"   DataType="String"  />
    <uaether:Field Name="TargetTemp" DataType="Double"  />
    <uaether:Field Name="Speed"      DataType="Double"  />
    <uaether:Field Name="Limits"     DataType="uaether:LimitType" />   <!-- 構造体の構造体 -->
    <uaether:Field Name="Zones"      DataType="Double"  ValueRank="1" ArrayDimensions="4" />
  </uaether:StructureType>

  <uaether:StructureType Name="LimitType">
    <uaether:Field Name="Low"  DataType="Double" />
    <uaether:Field Name="High" DataType="Double" />
  </uaether:StructureType>

  <!-- 構造体配列の要素型にもなる -->
  <uaether:StructureType Name="AlarmEntryType">
    <uaether:Field Name="AlarmId"   DataType="UInt32" />
    <uaether:Field Name="Message"   DataType="String" />
    <uaether:Field Name="Severity"  DataType="UInt16" />
    <uaether:Field Name="Timestamp" DataType="DateTime" />
  </uaether:StructureType>

  <!-- 構造体配列そのものを型として宣言（ValueRank を型に持たせる） -->
  <uaether:StructureType Name="AlarmListType"
                         BaseType="uaether:AlarmEntryType"
                         ValueRank="1" ArrayDimensions="0" />   <!-- 0 = 可変長 -->

</uaether:Types>
```

| 属性 | 意味 |
|---|---|
| `ValueRank` | `-1`=不明、`-2`=Variant、`0`=配列でない、`1..n`=次元数 |
| `ArrayDimensions` | 各次元の長さ。`0` は可変長（実行時に解決） |
| `DefaultEncoding` | `Binary` / `Xml` / `Json`。**既定 Binary**（UA クライアント互換）。`Json` は Web UI・履歴保存用に併存生成 |
| `Version` | `NodeVersion` に反映。構造体定義の変更を追跡し、クライアントの再読込を促す |
| `BaseType` | 継承ではなく**要素型参照**（配列型を型として名前付けする用途） |

#### 4.5.2 対応するネストの範囲

| ケース | 対応 | 備考 |
|---|---|---|
| 構造体 | ○ | 任意のフィールド数 |
| 固定長配列（1 次元） | ○ | `ArrayDimensions="4"` |
| 可変長配列 | ○ | `ArrayDimensions="0"`。実行時に長さを解決し、`ArrayDimensions` 変数で公開 |
| 多次元配列 | ○ | `ValueRank="2" ArrayDimensions="3,4"`。UA の行優先（row-major） |
| **構造体の構造体** | ○ | 深さ制限まで（下記） |
| **構造体配列** | ○ | `AlarmEntryType[]`。要素ごとに部分参照可 |
| **構造体の構造体配列** | ○ | `Recipe.Limits[]` のように中間をたどる |
| **配列の配列** | ○ | `ValueRank="2"` として平坦化。ジャグ配列は**非対応**（UA は矩形配列のみ） |
| Variant（型不明） | △ | `ValueRank="-2"` を受け取るが、**スクリプト・メソッド引数専用**。ノードの通常値には非推奨 |
| Union / Enum | ○ | Enum は `EnumType`（`EnumField` 一覧）で表現。Union は構造体 + `UnionField` で表現 |
| 循環参照 | **×** | 検知してインポート拒否（型解決不能になるため） |

**深さ・サイズのガードレール**（設定で変更可）

| 項目 | 既定 | 理由 |
|---|---|---|
| 構造体ネストの深さ | 8 | 循環に近い定義・誤設定の暴走防止 |
| 1 構造体のフィールド数 | 256 | ノード爆発防止 |
| 配列の 1 次元の長さ | 10,000 | 展開モード時のノード数 |
| 1 ノードの総要素数（次元積） | 100,000 | メモリ・購読負荷 |
| 構造体バイナリサイズ | 1 MB | UA メッセージサイズ制限と整合 |

超過はインポート時にエラー（`ImportDiagnostic`）とし、**暗黙に切り詰めない**。

#### 4.5.3 公開モード：単一ノード / フィールド展開

構造体を「1 ノードでまとめて」出すか「フィールドを個別ノードに展開」するか、
**両方を同一サーバー内で混在**できる。用途が明確に違うため、排他選択にしない。

| モード | 用途 | 実装 |
|---|---|---|
| **A. 単一ノード（Variant）** | 高速・低負荷。UA クライアントが 1 読み取りで全体を得る。履歴保存・スクリプト処理に適する | `DataType=uaether:RecipeType` の Variable 1 個。値は `Variant`（エンコード済みバイナリ） |
| **B. フィールド展開** | クライアント UI でツリー表示・個別購読・個別書き込み・個別アラーム限界が必要 | 各フィールドを子 Variable ノードとして生成。`HasComponent` で接続 |
| **C. ハイブリッド** | 親は Variant で高速取得、子は個別購読用（既定） | 親ノード + 子ノード群。**値は 1 箇所で更新し、親 Variant と子ノードの両方に伝播** |

**モード C の一貫性規則**

- 更新は**常に親の構造体値を原典**とし、子ノードへ差分伝播する（子から親へ再組み立てしない）
- 子ノードへの書き込みは「親の該当フィールドを変更して親ごと書き込み」に変換し、
  **アトミックに 1 回で設備へ送出**（部分書き込みで設備側が不整合状態にならない）
- 配列要素の子ノードは `ns=1;i=2001[0]` のように**添字付き BrowseName** を持つ
- **ノード ID の安定性**：配列長が変わると子ノードが増減するが、既存要素の NodeId は
  変わらない（`NodeIdMap` に `SymbolicName + index` で永続化、→ §4.1.3）

#### 4.5.4 ドライバとの対応

構造体を「1 ブロック連続読み」で取れるか「フィールドごとに別アドレス」かは設備依存。

```xml
<!-- ケース 1: 連続メモリを 1 回で読み、構造体へデコード -->
<uaether:Node NodeId="ns=1;i=3001" BrowseName="1:CurrentRecipe" NodeClass="Variable"
              DataType="uaether:RecipeType" ValueRank="-2">
  <uaether:DriverMapping DeviceId="plc-s7-001"
                         Address="DB200.DBX0.0"
                         Layout="s7:DB200"          <!-- 構造体レイアウト参照 -->
                         ByteOrder="BigEndian"
                         Decode="uaether:RecipeType" />
</uaether:Node>

<!-- ケース 2: フィールドごとに別アドレス（展開モード B） -->
<uaether:Node NodeId="ns=1;i=3002" BrowseName="1:AlarmList" NodeClass="Variable"
              DataType="uaether:AlarmEntryType" ValueRank="1" ArrayDimensions="0">
  <uaether:DriverMapping DeviceId="plc-modbus-001"
                         RegisterType="Holding" Address="40100"
                         ElementStride="10"          <!-- 1 要素あたり 10 レジスタ -->
                         CountAddress="40099"        <!-- 要素数の実体 -->
                         Decode="uaether:AlarmEntryType" />
</uaether:Node>
```

| 属性 | 意味 |
|---|---|
| `Layout` | ドライバ側の構造体レイアウト識別子（S7 の DB 定義、MC のデバイスブロック等） |
| `Decode` | uaether 構造体型へのデコード規則。`uaether:StructureType` を参照 |
| `ByteOrder` | `BigEndian` / `LittleEndian` / `Mixed`（三菱 MC の 16bit 対等など） |
| `ElementStride` | 配列の 1 要素あたりのサイズ（レジスタ数 / バイト数） |
| `CountAddress` | 配列長の実体アドレス（可変長配列） |
| `Packing` | メンバアライメント（`None` / `Natural` / `Packed`）。C 構造体由来の設備に必須 |

**デコードの原則**：構造体のバイト列 ⇔ 型変換は **`Uaether.Core` の共通
`IBinaryLayout`** で 1 箇所に実装する。ドライバごとに手書きしない
（エンディアン・アライメントのバグを構造的に防ぐ）。スクリプトの `ua.unpack` も
**同じレイアウト定義**を使う（→ §8.4.12.3）。

#### 4.5.5 クライアント・履歴・スクリプトへの影響

| 対象 | 方針 |
|---|---|
| Godot / Web UI | ツリーで展開表示。構造体ノードは**折り畳み + 検索**。配列は仮想化スクロール（10 万要素でも UI を壊さない）。編集は JSON エディタとフォームの両対応 |
| 書き込み UI | 構造体全体を**検証してから 1 回で送信**。途中フィールドの誤りで部分適用にならない |
| 履歴（§8.4.4） | 構造体値は **JSON + バイナリの併存**で保存（JSON は検索・可読、バイナリは容量）。`ReadRaw` は JSON、内部処理はバイナリ |
| 履歴の ReadProcessed | 構造体の**数値フィールドを指定して集約**（`Recipe.Speed` の平均等）。文字列フィールドは集約不可 |
| スクリプト | `ua.read` は **JS オブジェクトへデコード済み**で返す（`v.Limits.High`）。`ua.write` もオブジェクトを受け取りエンコード |
| メソッド引数 | 構造体・構造体配列を引数にできる（`Arguments` の `DataType` に型参照）。クライアントは JSON で渡す |
| イベント | イベントフィールドに構造体を置ける（`SelectClauses` でフィールド指定） |
| 3D 連動 | 構造体の特定フィールドを `uaether:StateMapping` にマップ可（`Recipe.Speed` 等） |

#### 4.5.6 制約と落とし穴（明示的に決める）

| 論点 | 決定 |
|---|---|
| 配列の**要素追加** | 可変長配列の長さは**設備側が決定**。uaether は追従し、UI からの要素追加は「設備が受け付ける場合のみ」許可 |
| 空配列 | 長さ 0 を正当な値として扱う。品質は `Good`（欠測ではない） |
| 構造体の一部が読めない | **全体を `Bad` にせず**、読めたフィールドは保持、読めないフィールドは `BadDataUnavailable` + 部分品質を伝播 |
| 型定義の変更 | `NodeVersion` を上げ、**既存 NodeId は維持**。互換性のない変更（フィールド削除）はマイナーバージョンで警告 + 監査 |
| 巨大配列の購読 | 要素ごとの MonitoredItem 展開を**禁止**（1000 要素超は親 Variant のみ購読可） |
| 文字列長 | `String` は既定 1024 文字上限（設定可）。設備側の固定長文字列は NUL 除去 + トリム |

### 4.6 データ変換パイプライン（Value Transform）

設備から取り出した値は、**そのままでは使えない**のが現場の常态である。
「10 進で返るが実際は 1/100」「`"R"` が運転、`"S"` が停止」「先頭に NUL が付く」
「BCD」「符号ビットが逆」「単位が mm ですが表示は m」。

**ノード単位でユーザーが自由にデータ加工を定義できる**仕組みを、アドレス空間の
第一級機能として持つ。

#### 4.6.1 適用対象と原則

| 項目 | 規則 |
|---|---|
| **対象** | **`NodeClass="Variable"` のみ**。Object / Method / Type / Reference には適用不可。XSD と検証器で**強制**し、違反はインポートエラー（`TRANSFORM_ON_NON_VARIABLE`） |
| 位置 | **ドライバ ⇔ アドレス空間の間**。ドライバは生の値を返すだけ、UA クライアントには変換後の値が見える |
| 順序 | **宣言順に直列実行**（パイプライン）。上書きではなく各段が次の段へ渡す |
| 方向 | `Inbound`（設備→UA）/ `Outbound`（UA→設備）/ `Both`。**Outbound は暗黙の逆変換を作らない**（下記 4.6.4） |
| 反映 | 設定変更は**ホット反映**（サーバー再起動・設備再接続不要）。監査対象 |
| 失敗 | 1 段で失敗したら**その読み取りを `Bad` にして品質を伝播**し、**直前の有効値を保持**（暴値を流さない） |
| 空パイプライン | 何もしない（恒等変換）。**既定は変換なし** — 隠れた加工をしないことが安全 |

#### 4.6.2 XML 定義

> **記述規則**：変換ステージ要素（`Scale` / `Replace` / `Map` …）は
> `urn:uaether:extensions` の **unqualified**（prefix なし）で書く。
> `uaether:` を付けてもよいが、XSD 上は unqualified のみ受け付ける。
> パイプラインの可読性（段が並んでいるだけに見える）を優先したため。

```xml
<uaether:Node NodeId="ns=1;i=1002" BrowseName="1:Temp" NodeClass="Variable"
              DataType="Double" AccessLevel="CurrentRead|CurrentWrite">

  <uaether:DriverMapping DeviceId="plc-modbus-001"
                         RegisterType="Holding" Address="40001"
                         DataType="Int16" />

  <!-- 変換パイプライン（宣言順に実行） -->
  <uaether:Transform Direction="Inbound">
    <Scale        Factor="0.1" />                       <!-- 小数点 1 桁 -->
    <Round        Decimals="1" Mode="HalfUp" />
    <Clamp        Low="-50" High="150" OnViolation="Quality" />
    <EngineeringUnits Symbol="°C" NamespaceIndex="0" UnitId="20" />
  </uaether:Transform>

  <uaether:Transform Direction="Outbound">
    <Scale        Factor="10" />
    <Round        Decimals="0" Mode="Truncate" />
    <Clamp        Low="-500" High="1500" OnViolation="Reject" />
  </uaether:Transform>
</uaether:Node>

<!-- 文字列変換 -->
<uaether:Node NodeId="ns=1;i=1020" BrowseName="1:RunStateText" NodeClass="Variable"
              DataType="String">
  <uaether:DriverMapping DeviceId="plc-mc-001" Address="D100" DataType="String" />
  <uaether:Transform Direction="Inbound">
    <Trim />
    <Replace      Pattern="&#x00;" With="" />           <!-- NUL 除去 -->
    <Replace      Pattern="\s+" With=" " Regex="true" />
    <Case         Mode="Upper" />
    <Map          Default="不明">
      <Entry From="R" To="稼働" />
      <Entry From="S" To="停止" />
      <Entry From="F" To="故障" />
    </Map>
  </uaether:Transform>
</uaether:Node>
```

#### 4.6.3 変換ステージ一覧

**数値系**

| ステージ | 属性 | 用途 |
|---|---|---|
| `Scale` | `Factor` | **小数点移動**・スケール（`0.1`, `1000`） |
| `Offset` | `Value` | ゼロ点調整 |
| `Linear` | `InLow/InHigh/OutLow/OutHigh` | 計装の線形変換（4-20mA → 0-100%） |
| `Round` | `Decimals`, `Mode`（`HalfUp`/`HalfDown`/`HalfToEven`/`Truncate`/`Ceiling`/`Floor`） | 丸め |
| `Clamp` | `Low`, `High`, `OnViolation`（`Clamp`/`Quality`/`Reject`） | 範囲制限。**`Quality` は値は保持し品質を `BadOutOfRange` に**（計装の標準挙動） |
| `Deadband` | `Abs` / `Percent` | 変化検出（→ §8.4.2 と同一機構） |
| `BitUnpack` | `Bit`, `Mask`, `Shift` | ビット抽出（`W100.03` のような個別ビット） |
| `BcdDecode` / `BcdEncode` | `Digits` | BCD 値 |
| `Swap` | `Words` / `Bytes` / `Nibbles` | **エンディアン・語順の修正**（設備側の癖への最終手段） |
| `Abs` / `Negate` / `Sqrt` / `Log` | — | 簡易演算（流量の差圧補正等） |
| `UnitConvert` | `From`, `To` | 単位換算（**UA `EngineeringUnits` と連動**。温度・圧力・長さ・流量の既定表 + 拡張） |
| `EnumMap` | `Default` + `Entry From/To` | 数値 ⇔ 数値/文字列の対応表 |

**文字列系**

| ステージ | 属性 | 用途 |
|---|---|---|
| `Trim` | `Chars`（既定空白） | 前後除去 |
| `Replace` | `Pattern`, `With`, `Regex`, `IgnoreCase`, `Count` | **文字置換**（`Regex="true"` で正規表現） |
| `RegexExtract` | `Pattern`, `Group`, `OnNoMatch` | 正規表現で抽出（`"TMP=23.5;HUM=60"` から `23.5`） |
| `Case` | `Upper` / `Lower` / `Title` | 大中小 |
| `Pad` | `Length`, `Char`, `Side`（`Left`/`Right`） | パディング |
| `Substring` | `Start`, `Length` | 部分取得 |
| `Split` / `Join` | `Separator`, `Index` | 分割・結合（`Split` は配列ノードへ） |
| `Map` | `Default` + `Entry From/To` | **文字列対応表**（`"R"`→`"稼働"`）。`Default` 未指定時は原値 |
| `Normalize` | `Form`（NFC/NFD） | Unicode 正規化（全角/半角は `FullWidthToHalf`） |
| `Unescape` | `Format`（`Hex`/`Base64`） | エスケープ解除 |
| `Truncate` | `MaxLength`, `Ellipsis` | 長さ制限 |

**型・品質・時刻系**

| ステージ | 用途 |
|---|---|
| `Cast` | 型変換（`Int16`→`Double`）。**丸め規則を明示**。失敗は `BadInvalidArgument` |
| `QualityOverride` | 特定条件で品質を上書き（例：値が `0xFFFF` のとき `BadSubstituted`） |
| `TimestampShift` | `SourceTimestamp` のオフセット補正（設備時計がズレる場合の暫定対策。**恒久対策は §12.2**） |
| `Filter` | 条件で**更新を破棄**（`When="value == 0"` で無効値を流さない） |
| `Hold` | 条件まで前回値を保持（`Until="quality == Good"`） |
| `Aggregate` | 窓平均・最大・最小・カウント（→ §8.4.4 の ReadProcessed と同一実装を共有） |
| `Script` | **スクリプトステージ**（→ 4.6.5） |

#### 4.6.4 双方向変換の原則

**Outbound は Inbound の自動逆変換にしない。** 理由：

- `Map`（`"R"`→`"稼働"`）の逆は自明だが、`Clamp`・`Round`・`Aggregate` は**不可逆**
- `Round(Decimals=1)` の逆を自動やると、`23.44` → `23.4` → `234` と**情報損失が二重に**なる
- 設備への書き込みは**実機動作に直結**するため、暗黙変換は事故源

**規則**

| 規則 | 内容 |
|---|---|
| Outbound は**明示宣言必須** | `Direction="Outbound"` が無い Variable は**書き込み不可**（`BadWriteNotPermitted`）。安全側 |
| 逆変換の整合チェック | 保存時に `read → transform_in → transform_out → read` の往復テストを**自動実行**し、許容誤差（既定 `1e-6`）超過を警告 |
| 不可逆ステージ | `Round` / `Clamp` / `Aggregate` / `Map`（多対一）を Outbound に置くと**警告 + 承認必須** |
| 型 | Inbound の出力型と Outbound の入力型が一致しない場合は検証エラー |

#### 4.6.5 スクリプトステージ

宣言ステージで足りない場合のみ、§8.4.12 のエンジンを**同じサンドボックス制約下**で使う。

```xml
<uaether:Transform Direction="Inbound">
  <Script Source="transforms/flow_compensation.js" Timeout="5ms" LimitStatements="10000" />
</uaether:Transform>
```

```javascript
// transforms/flow_compensation.js
// value: 入力値, ctx: { nodeId, device, raw, quality, config, log }
const dp = value;                       // 差圧 (Pa)
const rho = ctx.config('fluid_density');
return Math.sqrt(2 * dp / rho) * 3600;  // 補正流量 (m3/h)
```

| 項目 | 内容 |
|---|---|
| API | `value`（入力）、`ctx.raw`（生値）、`ctx.quality`、`ctx.config(k)`、`ctx.log`、`ua.now()`。**設備通信 API は不提供**（変換は純関数。副作用を持たせない） |
| サンドボックス | `LimitStatements` 既定 10,000、`Timeout` 既定 5 ms、`LimitMemory` 1 MB。**宣言ステージより厳しい**（全ノードの全更新で通るため） |
| 禁止 | 設備読み書き、ファイル、ネットワーク、`ua.write`。**純関数でなければならない** |
| 使わない方がよい場合 | 宣言ステージで表現できるものは**必ず宣言で**（可読性・性能・監査性）。スクリプトは例外用 |

#### 4.6.6 実行時設計

| 項目 | 方針 |
|---|---|
| **性能** | パイプラインは**設定時にコンパイル**し、実行時は**デリゲートチェーン**（XML を毎回読まない）。宣言ステージ 1 段あたり **< 100 ns**、スクリプトステージは 5 µs 以内 |
| **予算** | ノードあたり変換予算（既定 1 ms/更新）。超過は警告イベント + メトリクス（→ §12.1）。スクリプト多用で全体が遅くなるのを防ぐ |
| **順序の一意性** | 同一ノードに複数 `<Transform>` ブロックを置くと**宣言順**。UI はドラッグで並び替え可能 |
| **キャッシュ** | 変換後の値を MonitoredItem 用にキャッシュ。**Deadband はパイプライン後に適用**（生値で判定すると暴値が通るため） |
| **品質伝播** | 各段は品質を変えられる。最終品質は「各段の最悪値」 |
| **失敗時の保持** | 変換失敗は**前回有効値 + `BadOutOfRange`/`BadInvalidArgument`**。`0` や空文字を流さない |
| **ヒートマップ** | どの段で失敗したかを診断に表示（`transform.stage.3.failed`） |

#### 4.6.7 履歴・監査・可視化

| 対象 | 方針 |
|---|---|
| **履歴保存** | **変換後を既定で保存**。生値も保存するかはノード設定 `KeepRaw="true"`（既定 `false`）。生値は別列（`RawValue`）に保存し、`ReadRaw` の属性で選択可能 |
| 変換変更の履歴 | **変換定義の変更を監査**（OldConfig / NewConfig / 変更者 / 変更時刻）。変換が変わると過去データの意味が変わるため、**変換バージョンを履歴レコードに記録**し、遡って「いつの変換で表示したか」を再現可能にする |
| クライアント UI | ノード選択 → **変換エディタ**（ステージ一覧から追加、ドラッグ並び替え、各段のフォーム）。**ライブプレビュー**：現在の生値 → 各段の出力を段階表示（`40001: 235 → Scale → 23.5 → Round → 23.5 → Clamp → 23.5`） |
| テスト機能 | 「この値を通すとどうなるか」を**任意入力で試せる**（生値入力 → 全段出力）。実設備不要 |
| 3D 連動 | `uaether:StateMapping` は**変換後の値**を参照する |
| メトリクス | ノード別変換時間、失敗回数、スクリプト使用数 |

#### 4.6.8 `DriverMapping` の `Scale` / `Offset` との関係

`DriverMapping` に既に `Scale` / `Offset` がある（→ §4.2）。**二重機構を避ける**。

| 決定 | 内容 |
|---|---|
| `Scale` / `Offset` は**糖衣** | 内部では先頭に `<Scale>` / `<Offset>` を持つパイプラインとして正規化 |
| 併記禁止 | `DriverMapping.Scale` と `<Transform><Scale>` を同一ノードで併記すると**検証エラー**（二重適用の事故を防ぐ） |
| 移行 | 新規は `<Transform>` を推奨。既存設定は自動的に正規化されて動く |

#### 4.6.9 制約と落とし穴

| 論点 | 決定 |
|---|---|
| 配列・構造体 | ステージは**要素ごとに適用**。`Split` は配列を生成し、後段は配列全体か要素かを属性で選択 |
| 型変更 | パイプライン途中で型が変わってよいが、**Variable の `DataType` は最終出力型と一致必須**（不一致は検証エラー） |
| 正規表現 | **ReDoS 対策**：パターンは保存時に検証（複雑さスコア）、実行は `Timeout` + 入力長上限（既定 4 KB） |
| 大文字小文字 | `Map` / `EnumMap` は既定**大文字小文字を区別**。`IgnoreCase="true"` で切替 |
| 文化依存 | 数値パースは**カルチャ非依存**（`InvariantCulture` 固定）。`"1,234.5"` の読みの事故を防ぐ。表示のみ §12.7 のカルチャを使う |
| 局所語義 | `Map` の `To` に**翻訳文字列を入れない**。表示名は §12.7 の `nodes.<culture>.json`。変換は**意味変換**、翻訳は**表示変換**で分離 |
| 空変換 | 0 段は正当（恒等）。ただし「変換なし」を明示するため UI には「変換なし」と表示 |
| 削除 | 変換削除は**書き込み権限 + 承認**を要求（制御ループに効くため） |

---

### 4.7 コンパニオンモデル対応

コンパニオン仕様（Companion Specification）は、業界ごとに「この NodeId はこの意味」と
決めた**標準的な情報モデル**である。uaether はこれを読み込み、**そのままの NodeId・
BrowseName・型で**公開する。メーカー独自の変換を挟まない。

#### 4.7.1 なぜ対応するのか

| 理由 | 内容 |
|---|---|
| **接続先の期待に応える** | MES / SCADA / 分析基盤は「コンパニオン準拠で出せ」と要求する。独自モデルだと对接のために毎回変換表が必要 |
| **変換表は腐る** | 独自マッピングは運用が始まると誰も維持できなくなる。標準名で出せば維持コストがゼロ |
| **設備側の標準化が進んでいる** | 近年の PLC / CNC / ロボットはコンパニオン準拠の UA サーバーを内蔵している。集約時に型をそのまま通せる |

#### 4.7.2 対応対象

| コンパニオン仕様 | 対象領域 | 優先度 | 備考 |
|---|---|---|---|
| **PLCopen** | モーション制御（軸、 cam、電子カム、状態機械） | **P1** | 運動制御設備 |
| **Robotic Arms** | 産業ロボット（接合、可動域、状態） | **P2** | FANUC / ABB / KUKA / Yaskawa 集約 |
| **CNC** | 工作機械（主軸、送り、ツール、アラーム） | **P1** | FOCAS 集約時の受け皿 |
| **MTConnect** | 工作機械の標準データモデル | **P2** | MTConnect Agent 連携 |
| **PackML / Weihenstephan** | パッケージング機械 | **P3** | 食品・医薬ライン |
| **PA-DIM** | プロセス計測器（温度計、圧力計、流量計） | **P1** | プロセスプラント |
| **Glass** | ガラス製造 | **P3** | — |
| **Commercial Building Analytics** | ビル管理（空調・照明） | **P3** | BACnet 集約時 |
| **OPC UA for Robotics / Machinery** | 機械設備の汎用モデル | **P2** | Machinery は基盤として優先度高 |
| **ISA-95 / IWA-10** | 企業〜生産の階層（ライン、製品、ロット） | **P2** | §15 の ProductContext と接続 |
| **DIAT** | 診断情報 | **P3** | — |
| **AutoID** | バーコード・RFID | **P3** | — |

> **優先度は顧客の業界で確定する**（→ §16）。表は初期案。

#### 4.7.3 読み込みの仕組み

```
コンパニオン NodeSet2（OPC Foundation 公開 / 設備ベンダー提供）
        │
        ├─ 検証：NodeSet2 スキーマ + 名前空間台帳との衝突チェック
        │
        ├─ 登録：NamespaceTable に URI → Index を採番（永続化）
        │
        ├─ ロード：NodeId / BrowseName / 型を**一切変更せず**アドレス空間へ
        │
        └─ バインド：uaether の DriverMapping 設定ノードを
                     uaether:hasDriverMapping で結ぶ（コンパニオンノードは触らない）
```

| 規則 | 内容 |
|---|---|
| **NodeId を変えない** | コンパニオンが定義した NodeId を**そのまま使う**。uaether が再採番しない |
| **型を改変しない** | コンパニオンの ObjectType / VariableType を**継承して拡張しない**。必要な追加情報は別名前の参照で隣に置く |
| **名前空間 URI は原文** | `http://opcfoundation.org/UA/PLCopen/` のまま。略称や別 URI に正規化しない |
| **Index はローカル** | URI → Index の対応はサーバーごとに異なる（他モデルとの並び順）。台帳で永続化する（→ §8.4.10） |
| **バージョン管理** | コンパニオンのバージョン（`NodeVersion` / URI の版）を台帳に記録。同一モデルの複数版を**併存**できる |
| **部分適用** | 全ノードを有効化しない。使う Object 型だけインスタンス化する（10 万ノードのモデルでメモリを爆発させない） |
| **インスタンス生成** | 「モデル（ObjectType）」から「実設備インスタンス」を作る操作は UI / CLI から。`uaether-cli companion instantiate` |

#### 4.7.4 ドライバとの接続

コンパニオンノードは**意味の名前**しか持たない。実設備のアドレス（`DB100.DBW4`）は
uaether 側の設定ノードが持つ。

```
uaether:hasDriverMapping
  ns=3;i=1001 (PLCopen: Axis1.ActualVelocity)  ──────▶  ns=1;i=90001 (DriverMappingType)
                                                          ├─ DeviceId  = "plc-s7-001"
                                                          ├─ Address   = "DB100.DBW4"
                                                          └─ Scale     = 0.1
```

- **コンパニオンノード側には何も書き込まない**（`CurrentRead` のみ）
- 設定ノードは `urn:uaether:config` 名前空間。コンパニオン名前空間を汚さない
- 変換パイプライン（→ §4.6）も同じ設定ノードで結ぶ

#### 4.7.5 インポート時の検証とエラー

| 制約 | エラーコード |
|---|---|
| 同名前空間 URI の衝突（別バージョンとの混在） | `COMPANION_NAMESPACE_CONFLICT` |
| コンパニオン NodeId が既存ノードと衝突 | `COMPANION_NODE_ID_CONFLICT` |
| 未定義の型参照（依存モデルが読み込まれていない） | `COMPANION_DEPENDENCY_MISSING` |
| インスタンス化時に必須 Property 未設定 | `COMPANION_INSTANCE_INCOMPLETE` |
| コンパニオンノードへの書き込み試行 | `COMPANION_READ_ONLY` |

#### 4.7.6 同梱とライセンス

| 項目 | 方針 |
|---|---|
| **NodeSet2 ファイルの同梱** | OPC Foundation 公開の NodeSet2 は**再配布条件を確認して同梱**する。確認できないものはユーザーがダウンロードする形にする（`uaether-cli companion fetch`） |
| **ライセンス** | コンパニオン仕様の NodeSet2 は OPC Foundation の仕様利用条件に従う。`THIRD-PARTY-NOTICES.md` に登録 |
| **取得元** | `https://reference.opcfoundation.org/` を既定の取得元とし、ハッシュを検証 |
| **オフライン** | 工場 LAN 遮断環境用に、同梱または社内ミラーから取得可能にする |

---

## 5. クライアント上のアドレス空間編集（Godot）

### 5.1 UI レイアウト

```
┌──────────────────────────────────────────────────────────────────────┐
│ [インポート] [エクスポート] [検証] [適用] [Undo] [Redo]  [検索 🔍]  │
├──────────────────┬───────────────────────────────────────────────────┤
│                  │  ノード詳細 / 編集パネル                          │
│  アドレス空間    │  ┌─────────────────────────────────────────────┐ │
│  ツリー          │  │ BrowseName : [Temp              ]           │ │
│                  │  │ DisplayName: [温度                ]           │ │
│  📁 Line01      │  │ NodeClass  : [Variable ▼         ]           │ │
│  ├─ 📁 Motor    │  │ DataType   : [Double ▼           ]           │ │
│  │  ├─ 🟢 RPM   │  │ AccessLevel: [☑ Read  ☐ Write    ]           │ │
│  │  └─ 🔴 Temp  │  │ ValueRank  : [Scalar ▼           ]           │ │
│  ├─ 📁 Pump     │  ├─────────────────────────────────────────────┤ │
│  │  └─ 🟢 Flow  │  │ ── ドライバ割当 ──                          │ │
│  └─ 📁 Valve    │  │ Device : [plc-modbus-001 ▼]  状態: 🟢 接続  │ │
│    └─ 🟢 Pos    │  │ RegType: [Holding ▼]  Addr : [40001]       │ │
│                  │  │ SrcType: [Int16 ▼]  Scale : [0.1] Unit:[°C]│ │
│  ＋ ノード作成   │  ├─────────────────────────────────────────────┤ │
│  ＋ 削除 / 複製  │  │ ── 表示（glTF）──                           │ │
│                  │  │ Model : [models/gauge.gltf ▼] Color: [🟢]  │ │
│                  │  │ Position: [0, 0, 0]  Scale: [1,1,1]        │ │
│                  │  ├─────────────────────────────────────────────┤ │
│                  │  │ ── ライブプレビュー ──                      │ │
│                  │  │  値: 42.3 °C   品質: Good   時刻: 12:34:56 │ │
│                  │  │  履歴: ▁▂▃▅▇▆▅▃▂▁  (直近60秒)              │ │
│                  │  └─────────────────────────────────────────────┘ │
├──────────────────┴───────────────────────────────────────────────────┤
│ ▽ 下部タブ: [XML ソース] [差分] [エラー/警告] [監査ログ]            │
└──────────────────────────────────────────────────────────────────────┘
```

### 5.2 編集操作

> **編集のエントリポイントは Fleet Manager に一元化した（→ §5.6.3）**。
> 以下の操作は Fleet Manager のアドレス空間編集ビューで行う。
> 単独ゲートウェイにしか接続できない環境でも、同じ編集コンポーネントを
> ゲートウェイ内蔵画面から起動できる（セッション・競合管理だけ簡略化される）。

| 操作 | 方法 |
|---|---|
| ノード作成 | ツリー右クリック「ノード作成」→ NodeClass 選択 |
| ノード削除 | 右クリック「削除」（子ノードの扱いをダイアログで確認） |
| ノード移動 | ツリー内ドラッグ＆ドロップ（循環参照は検証で拒否） |
| ノード複製 | 右クリック「複製」（BrowseName 自動連番） |
| 属性編集 | 詳細パネルのフィールド編集 |
| ドライバ割当 | ドロップダウンで接続済みデバイスを選択 → 型・アドレス入力 |
| 3D 連動 | ノード選択で 3D 上の設備がハイライト／逆選択も可能 |
| XML 直接編集 | ソースビューで編集 → バックエンドで検証 → 双向同期 |
| Undo/Redo | Ctrl+Z / Ctrl+Y（全編集操作が対象） |

### 5.3 クライアント ↔ バックエンド通信

| 用途 | プロトコル |
|---|---|
| 設定 CRUD・検証・適用 | gRPC（Unary / Server streaming） |
| リアルタイム値更新 | gRPC Server Streaming または WebSocket |
| アドレス空間変更通知 | gRPC Server Streaming |

```proto
// uaether/api.proto（抜粋）
service AddressSpaceService {
  rpc GetAddressSpace(Empty) returns (AddressSpaceSnapshot);
  rpc WatchChanges(Empty) returns (stream AddressSpaceChange);
  rpc ApplyEdit(EditRequest) returns (EditResponse);
  rpc ImportXml(ImportRequest) returns (ImportResponse);
  rpc Validate(ValidateRequest) returns (ValidateResponse);
}

service TelemetryService {
  rpc Subscribe(SubscribeRequest) returns (stream DataUpdate);
}

service DeviceService {
  rpc ListDevices(Empty) returns (DeviceList);
  rpc ConnectDevice(ConnectRequest) returns (ConnectResponse);
  rpc DisconnectDevice(DisconnectRequest) returns (Empty);
}
```

#### 5.3.1 エラーモデル

gRPC の status code だけでは uaether 固有の検証結果を表現できない。
**全 RPC は業務エラーを `status` の detail に構造化して載せる**。

```proto
// uaether/api.proto ── 共通型
message UaetherError {           // google.protobuf.Any で detail に載せる
  string code = 1;               // 安定した文字列コード（例 "TRANSFORM_ON_NON_VARIABLE"）
  string message_key = 2;        // i18n キー（→ §12.7.2）。message は en のフォールバック
  map<string, string> args = 3;  // メッセージ引数（ローカライズ済み表示に使用）
  repeated Diagnostic diagnostics = 4;
}

message Diagnostic {
  Severity severity = 1;          // INFO / WARNING / ERROR
  string code = 2;
  string path = 3;                // XML XPath または JSON Pointer（編集画面で該当箇所へ飛べる）
  string message = 4;
  string remediation = 5;         // 対処の示唆（ユーザー向け）
}
```

| gRPC status | 使い分け |
|---|---|
| `InvalidArgument` | 検証エラー（`Validate` / `ApplyEdit` / `ImportXml`）。**detail に Diagnostic 一覧** |
| `NotFound` | NodeId / DeviceId 不明 |
| `FailedPrecondition` | 状態不整合（例：Outbound 変換未宣言での書き込み、保守ウィンドウ外の更新） |
| `PermissionDenied` | RBAC 拒否（→ §9.2）。**どの権限が必要かは返さない**（情報漏洩防止） |
| `Aborted` | 楽観的ロック失敗（`revision` 不一致）。クライアントは再読込後リトライ |
| `Unavailable` | ドライバ切断・サーバー過負荷。**リトライ可能**（Retry-After を trailer で返す） |
| `Internal` | 想定外。`traceId` を返し、サポート問い合わせに使う |

- **検証は `Validate` で先に受け、`ApplyEdit` は `revision`（楽観的ロック）を必須とする**
- `message_key` を返すことで、クライアント側言語で表示できる（→ §12.7.2）
- リトライ可能かどうかは status code で判定可能にする（`Unavailable` / `DeadlineExceeded` のみ）

#### 5.3.2 ポートと TLS

| 用途 | 既定ポート | TLS | 備考 |
|---|---|---|---|
| OPC UA Server | **4840** | セキュリティポリシー（→ §8.4.2） | UA 標準ポート |
| gRPC（クライアント・CLI） | **50551** | **必須**（自己署名 CA + 証明書ピンニング） | 開発時は `--insecure` で無効化可（起動時警告表示） |
| REST / Web 管理コンソール | **8443** | 必須（HTTP/3 は無効） | HTTP 8080 はリダイレクトのみ。`None` は設定で明示的に有効化 |
| `/healthz` `/readyz` `/metrics` | **9090** | なし | **管理 VLAN のみへバインド**。認証なし。外部公開禁止 |
| Update Server（配信） | **443** | 必須 | Ed25519 署名が本体。TLS は補助 |
| Fleet Relay | **50552** | 必須（相互認証） | ゲートウェイは外向きこのポートのみ |

- **バインドアドレスは既定 `127.0.0.1` + 明示設定でのみ外部開放**（工場ネットワークの原則）
- 全ポートは設定ファイルで変更可能。競合時は起動失敗し、黙って別ポートに落ちない
- 自己署名 CA の生成は `uaether-cli cert init`。有効期限と更新時期を Web UI に表示（→ §9.5）
- `/metrics` は Prometheus スクレープのみ。認証を付ける場合は `--metrics-auth` で Bearer

### 5.4 クロスプラットフォーム対応（Windows / Linux）

Godot クライアントは Windows と Linux の両方をサポートする。

#### 5.4.1 ビルドターゲット

| ターゲット | 形式 | 備考 |
|---|---|---|
| Windows x86_64 | Standalone (.exe) | 開発・検証の基準 |
| Linux x86_64 | Standalone (ELF) | Ubuntu 22.04 LTS / RHEL 系を基準 |

- 共通のビルドスクリプト（`build/godot-build.ps1` / `.sh`）で両ターゲットを生成
  （`godot --headless --export-release` を CI から呼ぶ）
- CI で両ターゲットのビルドを必須化し、プラットフォーム間の乖離を検知
- Godot Editor は開発時のみ。**ランタイムアセット（Godot Runtime）は MIT で
  再配布自由**のため、クライアント配布に追加ライセンス費用が発生しない

#### 5.4.2 グラフィックス API

Godot 4 は Forward+ / Mobile / Compatibility の 3 レンダラーを持つ。

| レンダラー | 後端 | 用途 |
|---|---|---|
| **Forward+** | Vulkan | 既定。実工場の 3D デジタルツイン向け |
| Mobile | Vulkan / Metal / OpenGL ES 3.1 | タブレット・省電力 |
| **Compatibility** | OpenGL 3.3 / WebGL 2 | Vulkan 非対応環境（旧 GPU、仮想マシン、工場 PC） |

- **既定は Forward+（Vulkan）**。起動失敗時に Compatibility（OpenGL 3.3）へ
  自動フォールバックする起動オプションを実装
- シェーダは Godot Shader Language で統一し、Vulkan / OpenGL 後端の差異を吸収
- **Web 版（WebGL 2）は作らない**。Web 側は Babylon.js（§5.5）で実装する

#### 5.4.3 OS 依存コードの分離

プラットフォーム依存箇所はラッパーで隠蔽し、ゲームロジックに OS 分岐を持ち込まない。

```csharp
// Runtime/Platform/  ── プラットフォーム抽象
public interface IPlatformServices
{
    string ConfigDirectory { get; }        // %APPDATA% / ~/.config
    string CacheDirectory { get; }
    void OpenInExternalEditor(string path);
    string[] ListSerialPorts();            // シリアル接続用（RTU 等）
    IKeyringProvider Keyring { get; }      // 秘密情報保存
}

// Runtime/Platform/Windows/WindowsPlatformServices.cs
// Runtime/Platform/Linux/LinuxPlatformServices.cs
```

| 機能 | Windows | Linux |
|---|---|---|
| 設定・キャッシュ | `%APPDATA%\uaether` | `~/.config/uaether` |
| 秘密情報 | DPAPI | libsecret（GNOME Keyring）/ kwallet。利用不可時は暗号化ファイル |
| シリアルポート | `COM1..n` | `/dev/ttyUSB*`, `/dev/ttyACM*`（`SerialPort.GetPortNames()`） |
| シリアル権限 | — | `dialout` グループ membership が必要。起動時に検知して警告表示 |
| ファイル監視 | `FileSystemWatcher` | `FileSystemWatcher`（inotify）。シンボリックリンク・NFS 制限に注意 |
| ロケール・フォント | 標準 | Noto Sans CJK / JP の同梱を推奨（日本語表示崩れ防止） |
| ウィンドウ管理 | 標準 | X11 / Wayland 両対応。Wayland では一部入力・スクリーンショット機能に制限 |

#### 5.4.4 入力の差異

- ショートカット：Windows `Ctrl` / Linux 同 `Ctrl`（`Cmd` 相当は使わない）
- マウス中ボタンスクロール・IME 入力は両環境で動作確認をテスト項目に含める
- 入力は **Godot Input Map / InputEvent** で統一（OS 依存を回避）。
  アクション名で定義し、キーボード・タッチ・ゲームパッドを同じ API で受ける

#### 5.4.5 検証マトリクス

| 環境 | GPU | 優先度 |
|---|---|---|
| Windows 11 | NVIDIA / Intel Iris | 高 |
| Ubuntu 22.04 LTS | NVIDIA（ proprietary driver） | 高 |
| Ubuntu 22.04 LTS | Intel UHD（Vulkan） | 中 |
| Ubuntu 24.04 LTS | AMD RX（Mesa RADV） | 中 |
| RHEL 9 / Rocky 9 | — | 低（工場サーバー想定） |
| Wayland セッション | — | 低（Godot 4.3+ は Wayland 対応。既知制限をドキュメント化） |

### 5.5 描画エンジンの選定とシーン抽象

#### 5.5.1 採用：Godot 4（.NET / C#）

| 観点 | Godot 4 |
|---|---|
| ライセンス | **MIT**。エンジン・エディタ・ランタイムすべて再配布自由。§7.0 に完全準拠 |
| 言語 | C#（GodotSharp / .NET 9）。バックエンドと同じ言語・型を共有できる |
| 3D | Vulkan（Forward+）/ OpenGL（Compatibility）。glTF 2.0 ネイティブ対応 |
| Win/Linux | 両対応。Linux ネイティブが強い |
| シーン形式 | `.tscn`（テキスト）→ **差分管理しやすい** |
| 追加費用 | **ゼロ**（Unity の Industry / Distribution License 不要） |

**採用理由**：§7.0 のライセンスポリシー（フリーに配布可能）を満たす唯一の実用的な
3D エンジン。Unity の Industry 分類・Distribution License という不確実性を構造的に排除する。

**受け入れるトレードオフ**（→ §16 未決事項）
- C# サポートは GDScript より更新が遅れる。ただし uaether はロジックを
  バックエンドに置くため、Godot 側は薄いビューのみで影響を最小化できる
- アセットエコシステムが Unity より小さい。工場モデルは自作前提のため実害は小さい
- 日本語資料が少ない

#### 5.5.2 シーン記述のエンジン非依存化

3D 表現をエンジンに固定しない。共通の 2 層で定義する。

```
glTF 2.0（モデル本体）
  └── 3D メッシュ、マテリアル、ノード階層、アニメーションクリップ
      ※ Blender 等で制作。uaether は読み取りのみ

uaether:scene.json（シーン記述・エンジン非依存）
  ├── 設備ノード ↔ glTF ノード名 の対応
  ├── 位置・回転・スケール
  ├── 状態マッピング（Color / Animation / Material パラメータ）
  └── カメラ・ライト・レイヤー構成
```

```json
{
  "schemaVersion": 1,
  "models": [
    { "path": "models/factory/conveyor_line.gltf", "id": "conveyor_line" }
  ],
  "objects": [
    {
      "nodeId": "ns=1;i=1001",
      "model": "conveyor_line",
      "nodeName": "Line01",
      "transform": { "position": [0, 0, 0], "rotation": [0, 0, 0, 1], "scale": [1, 1, 1] },
      "stateMapping": {
        "variable": "ns=1;i=1010",
        "states": [
          { "value": 0, "label": "停止", "color": "#808080", "animation": "idle" },
          { "value": 1, "label": "稼働", "color": "#00FF00", "animation": "run"  },
          { "value": 2, "label": "異常", "color": "#FF0000", "animation": "alarm" }
        ]
      }
    }
  ]
}
```

**抽象インターフェース**（クライアント実装差し替え可能）

```csharp
public interface ISceneHost
{
    Task LoadSceneAsync(SceneManifest manifest, CancellationToken ct);
    void BindNode(NodeId nodeId, Action<DataValue> onValue);
    void Highlight(NodeId nodeId, bool on);
    NodeId? PickNode(Vector2 screenPos);
    void SetState(NodeId nodeId, int stateId);
}
```

| 実装 | 用途 |
|---|---|
| `GodotSceneHost` | Godot 4 クライアント（3D デジタルツイン） |
| `BabylonSceneHost` | Web UI（Blazor + Babylon.js）の 2D/簡易 3D |
| `NullSceneHost` | テスト・ヘッドレス |

→ **アドレス空間編集・設定・監査・履歴という中核価値は、どのクライアントでも同一 API で提供される。**

#### 5.5.3 クライアントの 3 層構成

| レイヤー | 実装 | 用途 |
|---|---|---|
| **Godot 4** | `UaetherGodot` | 高品質 3D デジタルツイン、アドレス空間編集 UI |
| **Web UI** | `UaetherWeb`（Blazor + Babylon.js） | 管理コンソール、2D HMI、headless 運用（§12.3） |
| **共通** | gRPC / REST + `ISceneHost` | 機能の正本を分けない |

**納品形態の原則**
- 3D デジタルツインが不要な顧客 → **Web UI のみ**（Godot 不要）
- 3D が必要な顧客 → Godot クライアントを追加
- どちらでも設定・監査・履歴の結果は一致する

#### 5.5.4 Godot PoC（Phase 2 着手前のゲート）

採用を確定する前に、最小ケースで検証する。

| 検証項目 | 合格条件 |
|---|---|
| glTF ロード | 実工場モデル（10 万ポリゴン級）を 60 fps で表示 |
| 値連動 | gRPC ストリームの値で色・アニメーションが変わる遅延 < 100 ms |
| Win/Linux ビルド | 両ターゲットで `--headless --export-release` が CI で成功 |
| Vulkan フォールバック | Compatibility レンダラーで同一シーンが表示できる |
| C# 安定性 | .NET 9 エクスポートでメモリリークなし（1 時間稼働） |
| 日本語表示 | Noto Sans CJK/JP でフォント崩れなし |

### 5.6 統合管理（Fleet Manager）

工場は**複数ゲートウェイ（uaether サーバーインスタンス）の集合**で構成される
（ライン別、棟別、工場別、エッジ + センター）。1 台ずつ SSH に入って確認・更新する
運用はスケールしないため、**クライアント側に複数ゲートウェイを横断管理する統合管理機能**を持つ。

#### 5.6.1 配置と役割分担

```
                    ┌─────────────────────────────────────────┐
                    │  uaether クライアント（Godot / Web）      │
                    │  ┌───────────────────────────────────┐  │
                    │  │ FleetManager                      │  │
                    │  │  ・ゲートウェイ台帳               │  │
                    │  │  ・設備 ↔ GW 紐づけ台帳          │  │
                    │  │  ・アドレス空間編集（§5.6.3）    │  │
                    │  │  ・死活・健全性の集約             │  │
                    │  │  ・更新配信のオーケストレーション │  │
                    │  │  ・設定配布 / 比較                │  │
                    │  └───────────────────────────────────┘  │
                    └───────┬───────────────┬─────────────────┘
                            │ UA / gRPC     │
        ┌───────────────────┼───────────────┼──────────────────────┐
        │                   ▼               ▼                      │
        │   ┌──────────┐  ┌──────────┐  ┌──────────┐               │
        │   │ GW-01    │  │ GW-02    │  │ GW-03    │  …            │
        │   │ ラインA  │  │ ラインB  │  │ 棟2      │               │
        │   │ UpdateAgt│  │ UpdateAgt│  │ UpdateAgt│               │
        │   └──────────┘  └──────────┘  └──────────┘               │
        │        （各 GW は §8.4.9 の UpdateAgent を常駐）          │
        └──────────────────────────────────────────────────────────┘
                            ▲
                            │ マニフェスト + パッケージ（Ed25519 署名）
                    ┌───────┴────────┐
                    │ Update Server  │  ← 自社 / 社内ミラー（§8.4.9）
                    └────────────────┘
```

**原則：FleetManager はオーケストレーターであり、データの正本を持たない。**
各ゲートウェイの設定・監査・履歴の正本は**そのゲートウェイ自身**（→ §2.1 設計原則 1）。
FleetManager は「誰に・何を・どの順で適用するか」だけを管理する。

#### 5.6.2 ゲートウェイ台帳

```json
// fleet/registry.json（FleetManager 側に保存。Git 管理可）
{
  "schemaVersion": 1,
  "groups": [
    { "id": "factory-a", "displayName": "第1工場", "channel": "lts",
      "maintenanceWindow": { "day": "Sun", "start": "02:00", "end": "04:00", "tz": "Asia/Tokyo" } }
  ],
  "gateways": [
    {
      "id": "gw-line-a01",
      "displayName": "ラインA 制御盤",
      "group": "factory-a",
      "endpoint": "opc.tcp://10.20.1.11:4840",
      "managementEndpoint": "https://10.20.1.11:5080",
      "securityPolicy": "Basic256Sha256",
      "certificateRef": { "thumbprint": "AA..BB", "pin": true },
      "auth": { "mode": "Certificate", "identityRef": "secret://dpapi/fleet/gw-a01" },
      "expectedVersion": "1.4.2",
      "channel": "lts",
      "tags": ["line-a", "safety-related", "no-remote-write"],
      "criticality": "High",
      "connectivity": { "mode": "Pull", "pollInterval": "30s" },
      "backup": { "enabled": true, "schedule": "daily", "retention": 14 }
    }
  ]
}
```

| 項目 | 説明 |
|---|---|
| `id` | 不変の安定識別子。**表示名変更でも変わらない** |
| `group` | グループ階層（工場 → 棟 → ライン）。**更新の段階ロールアウト単位** |
| `expectedVersion` | 期待バージョン。実バージョンとの差分が「未更新」判定 |
| `channel` | `stable` / `beta` / `lts`（→ §8.4.9）。グループ既定を上書き可 |
| `criticality` | `High` は更新時に追加承認、`Low` は自動適用の対象 |
| `connectivity.mode` | **`Pull`（既定）/ `Push`**。下記 5.6.4 |
| `certificateRef.pin` | **証明書ピンning**。不一致は接続拒否 + 高重要度イベント（MITM 対策） |
| `tags` | 自由タグ。**検索・一括操作の単位**（`safety-related` は自動更新除外等） |

台帳は **Git で管理**し、`uaether-cli fleet apply -f fleet/` で適用（IaC、→ §12.4）。
変更は監査対象。

#### 5.6.3 アドレス空間編集の一元化

**アドレス空間編集 UI の入口は Fleet Manager に一本化する。** ゲートウェイごとに
クライアントを立ち上げて「今どのサーバーを触っているか」を都度確認する運用は、
誤ったゲートウェイへ適用する事故源になるため、**編集は常に Fleet Manager 経由**とする。

```
Fleet Manager
  └── AddressSpaceEditor（§5.1 / §5.2 の編集コンポーネントをそのまま再利用）
        ├── 対象ゲートウェイ選択（ヘッダに常時表示：GW-01 / ラインA / v1.4.2）
        ├── 編集セッション（draft）
        ├── 検証（FleetManager 内蔵の XSD + セマンティック検証器）
        └── 適用（対象ゲートウェイの gRPC ApplyEdit を呼ぶ）
```

**§5.6.1 の原則（データの正本は各ゲートウェイ）は変わらない。**
FleetManager は編集の**入口と仲介**であり、アドレス空間の正本は書き込み先ゲートウェイ自身。
FleetManager 側に「もう一つの設定」を作らない。

##### 編集セッションモデル

| 状態 | 意味 |
|---|---|
| `Draft` | FleetManager 側に作業コピー。まだ何も適用されていない |
| `Validated` | XSD + セマンティック検証を通過。適用可能 |
| `PendingApproval` | 承認待ち（`criticality=High` のゲートウェイ、または変換削除など高影響操作） |
| `Applied` | 対象ゲートウェイへ適用済み。`revision` を記録 |
| `Conflict` | 適用中に他者が変更した（楽観的ロック失敗）。再読込必須 |

| 規則 | 内容 |
|---|---|
| **楽観的ロック** | `ApplyEdit` は `expected_revision` 必須（→ §5.3.1）。不一致は `Aborted` + 差分提示 |
| **同時編集** | 同一ゲートウェイの同一ノードを 2 人が編集したら**後着は Conflict**。マージ UI で「自分の変更 / 相手の変更 / 結果」を 3 列で提示 |
| **ゲートウェイ間ロックはしない** | 別ゲートウェイの編集は独立。ロック範囲を狭くして運用負荷を下げる |
| **検証は FleetManager 内蔵** | 適用前に FleetManager 側で XSD + セマンティック検証（→ §4.6.1 の `TRANSFORM_ON_NON_VARIABLE` 等）。**サーバーを汚さずにエラーを出せる** |
| **プレビュー検証** | 変換パイプラインのライブプレビュー（→ §4.6.7）は、対象ゲートウェイの**現在の生値**をストリーム取得して FleetManager 内で実行 |
| **オフライン編集** | ゲートウェイが Offline でも Draft は作成可。**適用のみ不可**（再接続後適用）。ドラフトは FleetManager 側に永続化し、監査対象 |
| **Undo/Redo** | セッション内はクライアント側。適用済みの巻き戻しは「逆操作を新規適用」（監査が積もるため上書きしない） |

##### ゲートウェイ横断の再利用

| 機能 | 内容 |
|---|---|
| **テンプレート化** | 1 ゲートウェイのノード部分木を**テンプレートとして保存**（`fleet/templates/*.xml`）。他ゲートウェイへ適用 |
| **部分適用** | テンプレート適用時、`DeviceId`・`Address`・`NodeId` を**除外**して構造だけコピー。設備依存の値は適用先で入力 |
| **一括変換定義** | 同一機種の変換定義を 1 箇所で編集し、N ゲートウェイへ配布（→ §5.6.8） |
| **差分提示** | テンプレートと適用先の差分を**構造化 diff** で提示してから適用。無条件上書きはしない |

##### 編集権限

| 権限 | 範囲 |
|---|---|
| `AddressSpaceEdit` | **そのゲートウェイのアドレス空間編集**（→ §9.2）。`Admin` とは別。現場技術者に付与できる |
| `FleetAdmin` | 全ゲートウェイへの編集指示。**グループ単位で委譲**（「工場 A のみ編集可」） |
| `criticality=High` | 編集適用に**追加承認**（4 目原則、→ §9.6） |

> **適用は書き込み先ゲートウェイの RBAC でも再判定する。** FleetManager 経由であっても、
> ゲートウェイ側が `AddressSpaceEdit` を持たないユーザーの書き込みを拒否する（二重検証）。
> FleetManager が信頼を失っても被害が広がらないため。

#### 5.6.4 設備 ↔ ゲートウェイ紐づけ台帳（Device Registry）

「この温度センサーは**どのゲートウェイのどのノード**か」を 1 画面で答えられるようにする。
設備（PLC、計測器、ロボット）は物理資産であり、ゲートウェイの増設・移設で接続関係が変わる。
この対応関係を Fleet 側に**索引として**持つ。

```json
// fleet/devices.json（FleetManager 側に保存。Git 管理可）
{
  "schemaVersion": 1,
  "devices": [
    {
      "id": "dev-plc-line-a01",
      "displayName": "ラインA 主PLC",
      "manufacturer": "Siemens",
      "model": "S7-1515",
      "serial": "SN-20231104-778",
      "assetTag": "FA-PLC-0001",
      "location": { "factory": "factory-a", "building": "bldg-1", "line": "line-a", "panel": "CP-03" },
      "protocol": "S7comm",
      "address": "10.20.1.50",
      "gatewayId": "gw-line-a01",
      "driverDeviceId": "plc-s7-001",
      "nodeCount": 1842,
      "criticality": "High",
      "responsible": { "team": "保全A", "contact": "ext-1234" },
      "maintenance": { "lastInspection": "2026-10-01", "cycleDays": 180 },
      "tags": ["safety-related", "no-remote-write"]
    }
  ]
}
```

##### 台帳の性質：自動収集 + 手動属性の分離

| 出所 | 項目 | 更新方法 |
|---|---|---|
| **自動収集** | `gatewayId`、`driverDeviceId`、`nodeCount`、`protocol`、`address`、接続状態 | 各ゲートウェイの `DeviceService.ListDevices`（→ §5.3）から**定期同期**（既定 5 分） |
| **手動属性** | `displayName`、`location`、`assetTag`、`responsible`、`criticality`、`maintenance` | 人が編集。**自動同期で上書きしない** |

> **衝突規則**：自動収集項目と手動属性が食い違ったら**自動収集が正**（設備は実際にそこにいる）。
> ただし `gatewayId` が変わった場合は**設備移設として履歴に残し、警告**する（意図しない移設の検知）。

##### 台帳が提供する機能

| 機能 | 内容 |
|---|---|
| **横断検索** | 設備名 / アセットタグ / 型番 / IP / ノード BrowseName で検索 → **ゲートウェイ → ノード**へドリルダウン。全工場を 1 本の検索窓で |
| **影響解析** | 「このゲートウェイを保守停止すると**何台の設備・何点のノードが観測不能になるか**」を事前に計算。`criticality=High` 設備を含む場合は追加承認 |
| **衝突検知** | 同一 `serial` / `assetTag` が複数ゲートウェイに現れたら**設定コピーの事故**として警告 |
| **未紐づけ検知** | ゲートウェイに存在するが台帳にない設備を「未登録」として提示。**運用の抜けを放置しない** |
| **移設履歴** | 設備の `gatewayId` 変遷を時系列保存。「いつ、どこからどこへ」を監査できる |
| **工場マップ表示** | `location` に基づき 2D 工場レイアウト上に設備を配置し、**死活・通信状態を色分け**（→ §5.6.11） |
| **3D シーン統合** | `uaether:scene.json` の設備ノードと `devices.json` を `assetTag` で突合。**3D 上の設備をクリック → 台帳 → ノード**へ一直線 |
| **保守計画** | `maintenance.cycleDays` から期限超過を警告。保守ウィンドウ（→ §5.6.7）と連動 |

##### ノード索引（検索用インデックス）

全ゲートウェイの全ノードを FleetManager に**複製しない**（正本は各ゲートウェイ）。
検索のためだけに**薄い索引**を持つ。

| 項目 | 内容 |
|---|---|
| 保存項目 | `gatewayId`、`nodeId`、`browsePath`、`displayName`、`nodeClass`、`dataType`、`deviceId` |
| 更新 | ゲートウェイの `WatchChanges`（→ §5.3）で増分更新。既定で**数秒以内**に反映 |
| 容量目安 | ノード 10 万点 × 100 ゲートウェイ = 1000 万行 → **SQLite FTS5 で検索応答 100 ms 以内**（→ §13） |
| 値は保存しない | **現在の値は索引に含めない**（鮮度問題と容量）。検索後は対象ゲートウェイから読む |
| 索引破損時 | 各ゲートウェイから再構築（自動）。索引は**キャッシュであり失っても機能は失わない** |

#### 5.6.5 死活・健全性監視

**3 層で確認する。** 1 層だけでは「プロセスは生きているが通信できない」を検知できない。

| 層 | 手段 | 周期 | 検知できること |
|---|---|---|---|
| **L1 生存** | TCP 到達性 / `/healthz` | 10 秒 | プロセスが生きているか |
| **L2 セッション** | UA `CreateSession` + `ServerStatus/StartTime` 読取 | 30 秒 | UA サーバーが応答するか、**再起動したか**（`StartTime` 変化） |
| **L3 業務健全性** | `ServerDiagnostics` / `SelfDiagnostics`（→ §12.1）+ `/metrics` | 60 秒 | ドライバ切断数、監視項目数、メモリ、バス使用率、**時刻同期ズレ**、監査書庫の增长異常 |

**状態モデル**

```
Unknown ──→ Online ──→ Degraded ──→ Offline
              ▲            │            │
              └────────────┴────────────┘
                        （復旧）
```

| 状態 | 条件 |
|---|---|
| `Online` | L1〜L3 すべて正常 |
| `Degraded` | 応答するが警告あり（設備切断あり、メモリ 75% 超、時刻ズレ、バス使用率 80% 超） |
| `Offline` | L1 または L2 が連続 N 回失敗（既定 3 回） |
| `Unknown` | 監視対象だが未検証（追加直後、監視ウィンドウ外） |
| `Maintenance` | 保守ウィンドウ内または保守モード中。**アラーム抑制**（→ §16 検討中） |

**誤検知対策**

| 対策 | 内容 |
|---|---|
| **マルチチェック** | L1 失敗だけでは `Offline` にしない。L2/L3 も確認してから判定 |
| **ヒステリシス** | `Offline` 判定は連続 3 回、`Online` 復帰は 1 回成功で即復帰（現場の不安を減らす） |
| **タイムアウト段階** | LAN 内 3 秒 / WAN 10 秒 / 衛星・LTE 30 秒。ネットワーク属性で切替 |
| **再起動と障害の区別** | `StartTime` が変わっていれば「再起動」、変わらなければ「通信断」。運用判断が違う |
| **原因の提示** | DNS 失敗 / TCP 拒否 / TLS 失敗 / セッション失敗 / 認証失敗 を**明示**（「Offline」だけでは使えない） |
| **抑制** | 保守ウィンドウ・既知の計画停止は自動でアラーム抑制。手動抑制は**必ず理由入力 + 期限**（無期限抑制を禁止） |

**集約と表示**

- **サマリビュー**：グループ別の Online/Degraded/Offline 数、バージョン分布、未更新台数
- **マップ/ツリー**：工場 → 棟 → ラインの構造で色分け表示
- **ドリルダウン**：1 台 → 設備一覧 → ドライバ状態 → 直近イベント・監査
- **履歴**：死活履歴を FleetManager 側に時系列保存（既定 90 日）。**可用性 % を算出**
- **通知**：メール / Webhook / **LINE・Teams・Slack**（Webhook で対応）。`criticality=High` は即時、`Low` はまとめ

#### 5.6.6 接続モデル（Pull / Push）

工場ゲートウェイは**ファイアウォール内・NAT 後**に置かれることが多く、
クライアントが能動接続できないのが実務の制約。

| モード | 内容 | 用途 |
|---|---|---|
| **Pull（既定）** | ゲートウェイが FleetManager / Update Server を**自発的にポーリング**（マニフェスト取得、死活報告、メトリクス送信） | セグメント分離された工場 LAN。ゲートウェイ側は**外向き 1 本だけ**開ける |
| **Push** | FleetManager がゲートウェイへ能動接続（UA / gRPC / `/healthz`） | 同一 LAN、管理ネットワークが開通している場合 |
| **Hybrid** | 死活は Pull、設定適用は Push | 両方の条件が揃う環境 |

- **Pull の実装**：UpdateAgent（§8.4.9）が既に外向き HTTP を持つ。**同じ経路で死活報告と
  メトリクスも上げる**（追加の穴を開けない）
- **中継リレー**：大規模時は **Fleet Relay** を置き、ゲートウェイ群を集約して
  クライアントへ提示（スケールアウト可能）
- **オフライン耐性**：FleetManager と切断されたゲートウェイは**ローカルで自律運用**
  （設定・収集・監査を継続）。再接続時に**差分をまとめて報告**（報告の順序と重複排除）
- **UA クライアント向けの同等機構**：外部 MES / SCADA を接続する場合は
  OPC UA 標準の **Reverse Connect** を使う（→ §8.4.13）。
  Fleet 経路と異なり、対向側が Listen Endpoint を登録する形になる

#### 5.6.7 更新配信のオーケストレーション

§8.4.9 の OTA は**単一ゲートウェイの適用機構**。本節は**複数ゲートウェイへの配布戦略**を担う。

```
FleetManager
  1. マニフェスト取得（Update Server）→ 署名検証（Ed25519）→ ローカルキャッシュ
  2. 対象選定（グループ / タグ / 現在バージョン / 互換性）
  3. ロールアウト計画生成（段階、ウィンドウ、承認）
  4. 各ゲートウェイへ適用指示（Pull 型は次ポーリングで取得）
  5. 進捗収集 → 失敗検知 → 自動停止 → ロールバック
```

**ロールアウト戦略**

| 戦略 | 内容 |
|---|---|
| **Canary（既定）** | 最初に 1 台（`criticality=Low`）→ 健全性確認（既定 30 分）→ グループ 10% → 50% → 全台 |
| **段階（Staged）** | グループ単位（工場 → 棟 → ライン）で順次 |
| **一括（All）** | 全台同時。**`criticality=High` を含む場合は追加承認必須** |
| **手動** | 1 台ずつ承認。保守作業向け |

**自動停止条件（Canary / Staged で既定有効）**

| 条件 | 動作 |
|---|---|
| 適用失敗 | その台でロールバック + **ロールアウトを即時停止** |
| self-check 失敗 | 無条件ロールバック（→ §8.4.9）+ 停止 |
| 適用後に `Degraded` | 停止して承認要求 |
| 適用後に設備切断数増加 | 停止（**更新が通信を壊した兆候**） |
| 適用後に `StartTime` が複数回変化 | 起動ループ → 停止 |
| 失敗率 > 10% | 停止 |

**配信機能**

| 機能 | 内容 |
|---|---|
| **パッケージキャッシュ / ミラー** | FleetManager を**社内ミラー**として機能させられる（→ §8.4.9）。工場 LAN 内で N 台に配る帯域を削減 |
| **差分更新** | 完全パッケージ + 差分（bsdiff）の両対応。エッジ回線に優しい |
| **Resume / Range** | 中断からの再開（→ §8.4.9） |
| **バンドル** | サーバー + ドライバプラグイン + スクリプト + 変換定義を**1 単位**で配布。部分適用で不整合を作らない |
| **依存解決** | ドライバが新しすぎる / クライアントが古い等の互換マトリクス（→ §12.5）を検証してから配布 |
| **保守ウィンドウ** | グループ単位で設定。**ウィンドウ外は適用しない**（既定）。ライン停止許容時間と連動 |
| **適用前バックアップ** | 更新直前に**自動バックアップ**（→ §10.4）。失敗時の復元点を保証 |
| **ロールバック** | 1 クリックで「前回バージョン」へ。A/B スイッチオーバー（→ §8.4.9） |
| **進捗表示** | 台別・段階別の進捗、ダウンロード速度、検証状態、適用結果。**ライブ** |
| **計画の一時停止 / 再開 / 破棄** | 現場の緊急停止に対応 |

#### 5.6.8 設定の横断配布と比較

| 機能 | 内容 |
|---|---|
| **設定テンプレート** | 「共通の Modbus 設備定義」「監査設定の基準」をテンプレート化し複数台へ配布 |
| **設定比較（diff）** | 2 台間、または「期待値 vs 実値」を**構造化 diff** で表示（設備数、変換定義、権限、ポート） |
| **ドリフト検知** | 同一テンプレート適用台の設定が**勝手にズレていないか**定期検知 → 警告 |
| **一括適用** | `uaether-cli fleet apply --group factory-a -f config/`。**段階 + 承認**（更新と同じ安全機構） |
| **設定のエクスポート** | 全ゲートウェイの設定を 1 箇所に集めて Git 管理（復旧時の参照） |
| **秘密情報は対象外** | 設定配布に `SecretRef` の**値は含まれない**（→ §9.4）。参照のみ。実体は各ゲートウェイの保護領域 |

#### 5.6.9 セキュリティ

統合管理は**全工場への到達権**を握るため、単体機能より厳格に扱う。

| 項目 | 方針 |
|---|---|
| **権限** | 新設 `FleetAdmin`（→ §9.2）。`Admin` とは別。**全ゲートウェイへの管理権限**であり、1 台の `Admin` より高権限 |
| **段階的委譲** | 「工場 A のみ Fleet 管理」を表現できる（グループ単位の RBAC） |
| **4 目原則** | `criticality=High` の更新・一括設定適用は**提案者 ≠ 承認者**（→ §9.6） |
| **証明書ピンning** | ゲートウェイ証明書をピンning。不一致は接続拒否 + 高重要度イベント。**更新しない** |
| **FleetManager 自体の認証** | ゲートウェイ側は FleetManager の証明書をピンning。**相互認証**（どちらか片方では駄目） |
| **署名必須** | 配信パッケージは Ed25519 署名必須（→ §8.4.9）。**FleetManager が改変されても署名が通らなければ適用されない** |
| **監査** | 全 Fleet 操作（登録・削除・更新指示・設定配布・抑制）を監査。**どのゲートウェイに何をしたか**を追える |
| **読み取り専用モード** | FleetManager を「監視のみ」で運用可（更新・設定変更ボタン無効）。**保守前の状況確認**に使う |
| **ネットワーク** | FleetManager は**管理 VLAN** に置き、制御ネットワークへは直接ルーティングしない |

#### 5.6.10 スケールと性能

| 規模 | 構成 |
|---|---|
| 〜 20 台 | クライアント内 FleetManager のみ。全 Push でも成立 |
| 20〜200 台 | Pull 必須。死活は 60 秒に緩和。FleetManager にキャッシュ導入 |
| 200〜1000 台 | **Fleet Relay** を配置（1 リレー 100 台目安）。メトリクスは集約して上げる |
| 1000 台超 | リレー階層化 + 時系列 DB（→ §8.4.4 の `IHistoryStore` を再利用） |

- **死活監視の負荷**：1000 台 × 30 秒 = 33 req/s。1 接続あたり 1 KB なら 33 KB/s — 問題にならない
- **メトリクス**：全ノードではなく**集約値**（設備切断数、メモリ、スループット）だけを上げる
- **UI**：1000 台をツリーで開くと壊れる → **仮想化 + 絞り込み + グループ集約既定表示**

#### 5.6.11 クライアント UI

| ビュー | 内容 |
|---|---|
| **Fleet ダッシュボード** | Online/Degraded/Offline 集計、可用性 %、バージョン分布ヒストグラム、未更新台数、直近の更新履歴、**要対応リスト** |
| **ゲートウェイ一覧** | 検索・タグ絞り込み・並び替え・一括選択。列：状態、バージョン、期待バージョン、設備切断数、最終応答、時刻ズレ |
| **設備台帳** | 全ゲートウェイの設備を 1 覧。検索（設備名 / アセットタグ / 型番 / IP / ノード名）、**未紐づけ・移設・保守期限超過**の一覧、影響解析 |
| **工場マップ** | 2D レイアウト上に設備を配置し死活を色分け。クリックで詳細へ（→ §5.6.4） |
| **1 台の詳細** | 死活履歴グラフ、設備一覧（→ そのゲートウェイの UA を直接購読）、診断、イベント、監査、設定、バックアップ、**Web コンソールへのリンク**（→ §12.3） |
| **アドレス空間編集** | **編集の入口はここ**（→ §5.6.3）。対象ゲートウェイをヘッダに常時表示。§5.1 / §5.2 の編集コンポーネントをそのまま使う |
| **更新管理** | ロールアウト計画の作成・可視化・一時停止、台別進捗、失敗理由、ロールバック |
| **設定比較** | 2 台 / 期待値との構造化 diff |
| **アラーム** | 未確認イベントの一覧、既知問題の登録、抑制管理（期限必須） |

**1 台の詳細画面は「そのゲートウェイに接続した通常クライアント」と同一**である
（→ §5.5.3 の 3 層構成）。Fleet 用に別のデータモデルを作らない。

#### 5.6.12 実装

| コンポーネント | 配置 | 内容 |
|---|---|---|
| `Uaether.Fleet` | サーバー側ライブラリ | ゲートウェイ台帳、**設備台帳（Device Registry）**、ノード索引、死活監視、ロールアウト状態機械、リレー |
| `Uaether.Fleet.AddressSpace` | `Uaether.Fleet` 内 | 編集セッション（Draft / Validated / Conflict）、検証、テンプレート、差分提示（→ §5.6.3） |
| `Uaether.Fleet.Relay` | 任意の独立プロセス | ゲートウェイ集約・中継（大規模用） |
| `FleetManager`（Godot） | `client/UaetherGodot/scripts/Fleet/` | ダッシュボード、設備台帳、**アドレス空間編集**、更新管理、設定比較 |
| `FleetWeb` | `web/UaetherWeb/` | 同一機能を Web でも（headless 環境の運用） |
| `uaether-cli fleet` | `Uaether.Cli` | `list` / `status` / `apply` / `diff` / `update plan` / `update start` / `rollback` |
| `uaether-cli device` | `Uaether.Cli` | `list` / `find` / `link` / `impact` / `sync`（→ §5.6.4） |

**ノード索引のスキーマ（FleetManager 側 SQLite）**

```sql
-- 検索用キャッシュ。正本は各ゲートウェイ（→ §5.6.4）
CREATE TABLE node_index (
  gateway_id   TEXT NOT NULL,
  node_id      TEXT NOT NULL,
  browse_path  TEXT NOT NULL,
  display_name TEXT,
  node_class   TEXT NOT NULL,
  data_type    TEXT,
  device_id    TEXT,
  updated_at   TEXT NOT NULL,
  PRIMARY KEY (gateway_id, node_id)
);
CREATE VIRTUAL TABLE node_index_fts USING fts5(
  browse_path, display_name, device_id,
  content='node_index', content_rowid='rowid'
);
```

**状態機械（ロールアウト）**

```
Draft → Approved → Running ──→ Completed
              │         ├──→ Paused → Running
              │         └──→ Aborted（自動停止含む）
              └──→ Rejected
```

---

## 6. ドライバ抽象層（DAL）

### 6.1 インターフェース

```csharp
namespace Uaether.Drivers.Abstractions;

public interface IDriver : IAsyncDisposable
{
    string DriverId { get; }
    string ProtocolName { get; }
    DriverCapabilities Capabilities { get; }
    DriverConnectionState State { get; }

    Task ConnectAsync(CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
    Task ReconnectAsync(CancellationToken ct);
}

public interface IReadableDriver
{
    Task<DataValue> ReadAsync(NodeMapping mapping, CancellationToken ct);
    Task<IReadOnlyList<DataValue>> ReadBatchAsync(
        IReadOnlyList<NodeMapping> mappings, CancellationToken ct);
    IDisposable Subscribe(
        IReadOnlyList<NodeMapping> mappings,
        TimeSpan samplingInterval,
        Action<DataValue> callback);
}

public interface IWritableDriver
{
    Task<StatusCode> WriteAsync(NodeMapping mapping, object value, CancellationToken ct);
    Task<IReadOnlyList<StatusCode>> WriteBatchAsync(
        IReadOnlyList<(NodeMapping, object)> items, CancellationToken ct);
}

public interface ICallableDriver
{
    Task<DataValue> CallAsync(NodeMapping mapping, object?[] args, CancellationToken ct);
}

public sealed record DriverCapabilities
{
    public bool SupportsRead { get; init; }
    public bool SupportsWrite { get; init; }
    public bool SupportsSubscribe { get; init; }
    public bool SupportsBatchRead { get; init; }
    public bool SupportsBatchWrite { get; init; }
    public bool SupportsCall { get; init; }
    public int MaxBatchSize { get; init; }
    public TimeSpan MinSamplingInterval { get; init; }
}
```

### 6.2 ドライバ登録・プラグイン機構

```csharp
public interface IDriverFactory
{
    string ProtocolName { get; }
    string DisplayName { get; }
    string[] SupportedModels { get; }   // "S7-1500", "FX5U", "CJ2M", "PLC-RS" ...
    IDriver Create(string deviceId, DriverConfig config, ILogger logger);
}
```

- 組み込みドライバ：アセンブリ内登録
- 外部ドライバ：`plugins/*.dll` を動的ロード（`AssemblyLoadContext`）
- クライアントの接続設定 UI は `IDriverFactory` 一覧からプロトコルを選択し、
  各ドライバが提供する設定スキーマ（JSON Schema）に応じてフォームを動的生成する

```csharp
public interface IDriverConfigSchemaProvider
{
    JsonSchema GetConfigSchema();   // クライアント側で動的フォーム生成に使用
}
```

### 6.3 接続設定モデル

```csharp
public sealed class DeviceConnectionConfig
{
    public string DeviceId { get; set; }
    public string Protocol { get; set; }          // "ModbusTCP", "S7comm", "MC", "FINS", ...
    public string DisplayName { get; set; }
    public bool Enabled { get; set; }

    public string? Host { get; set; }             // IP / hostname
    public int? Port { get; set; }
    public string? SerialPort { get; set; }       // RTU / シリアル
    public int? BaudRate { get; set; }
    public int? DataBits { get; set; }
    public Parity Parity { get; set; }
    public int? StopBits { get; set; }

    // メーカー固有
    public int? Rack { get; set; }                // S7
    public int? Slot { get; set; }                // S7
    public string? CpuType { get; set; }          // "S71500", "FX5U", "CJ2M"
    public byte? StationNumber { get; set; }      // MC
    public byte? NetworkNumber { get; set; }      // MC
    public byte? PcNumber { get; set; }           // MC
    public ushort? UdpPort { get; set; }          // FINS
    public byte[]? IcmpAddress { get; set; }      // FINS
    public string? CpuModel { get; set; }         // FINS

    public Dictionary<string, string> Extra { get; set; }   // 拡張キー値

    // 認証・セキュリティ
    public string? Username { get; set; }
    public SecretRef? Password { get; set; }
    public CertificateRef? ClientCertificate { get; set; }

    // シリアルバス共有（→ §6.5）
    public string? BusId { get; set; }            // 同一 BusId の設備は回線を共有
    public int? StationPriority { get; set; }     // バス上の割当重み
}

/// <summary>
/// 秘密情報の参照。値は保持せず、保護領域へのポインタのみを持つ。
/// 実体は DPAPI（Windows）/ libsecret・KWallet（Linux）/ TPM・HSM（オプション）。
/// 復号不可時はドライバ接続を Fail-fast し、平文フォールバックは行わない。
/// </summary>
public sealed record SecretRef
{
    public string Id { get; init; }               // "secret://dpapi/uaether/plc-s7-001/password"
    public SecretProvider Provider { get; init; } // Dpapi / Libsecret / Kwallet / File / Tpm / Hsm
    public string? Label { get; init; }
    public DateTimeOffset? LastRotatedAt { get; init; }
}

/// <summary>証明書および秘密キーの参照。秘密キーは SecretRef で指す。</summary>
public sealed record CertificateRef
{
    public string Thumbprint { get; init; }       // SHA-1 拇印（識別子）
    public string CertificatePath { get; init; }  // 公開鍵証明書（PEM / DER）
    public SecretRef? PrivateKey { get; init; }   // null の場合は HSM 内保管
    public string? PasswordId { get; init; }      // PFX 保護用
}
```

### 6.4 接続管理

```csharp
public interface IDeviceManager
{
    Task ConnectAsync(string deviceId, CancellationToken ct);
    Task DisconnectAsync(string deviceId, CancellationToken ct);
    Task<IReadOnlyList<DeviceStatus>> GetAllStatusAsync();
    event EventHandler<DeviceStatusChangedEventArgs> StatusChanged;
}
```

- 自動再接続：指数バックオフ（1s → 2s → 4s → … → 上限 60s）
- 接続断時は該当ノードの品質を `BadNoCommunication` にして保持値を公開
- 設備ごとのスレッド/タスク分離。1 設備の障害が他設備に波及しない

### 6.5 シリアルバスの共有（Modbus RTU / 独自シリアル）

RS-485 や RS-232 は 1 回線に複数設備がぶら下がるため、**設備単位ではなくバス単位で
回線を所有**する。

```
IBus（1 つのシリアルポート = 1 インスタンス）
 ├─ Device A（Station 1）
 ├─ Device B（Station 2）
 └─ Device C（Station 3）
      ↑ スケジューラがラウンドロビンでトランザクションを直列化
```

```csharp
public interface IBus : IAsyncDisposable
{
    string BusId { get; }
    BusState State { get; }
    Task<T> TransactAsync<T>(string stationId, Func<CancellationToken, Task<T>> op,
                             TimeSpan timeout, CancellationToken ct);
    BusThroughputStats GetStats();
}
```

| 項目 | 方針 |
|---|---|
| 直列化 | バスごとに 1 トランザクション。応答待ちで他設備をブロックしないようタイムアウト厳守 |
| スケジューリング | ラウンドロビン + `StationPriority` 重み。要求頻度の高いノードを優遇 |
| タイムバジェット | 1 設備の応答遅延がバス全体を止めないよう、per-device タイムアウトを厳守 |
| バックオフ | タイムアウト続出の局所を自動で「スキャン除外」し、定期再試行 |
| 監視 | バス使用率・エラー率をメトリクス化（→ §12.1）。使用率 80% 超で警告 |
| 容量設計 | Modbus RTU 9600bps で実効 約 30 読み/秒。ノード数 × 周期の事前計算をツールで提供 |

### 6.6 カスタムプロトコルドライバ（スクリプト実装）

**標準プロトコルに該当しない設備**（旧設備、独自プロトコル、メーカー非公開仕様、
ワンオフ機器、自作 PLC 代替）に、**サーバーを再ビルドせずにスクリプトで対応する**。
§8.4.12 のスクリプト基盤（エンジン・サンドボックス・ログ）をドライバでも共有する。

#### 6.6.1 位置づけと優先順位

| 順 | 経路 | 使う条件 |
|---|---|---|
| 1 | **既存ドライバ**（Modbus / S7 / MC / FINS / EIP / OPC UA Client） | まず疑う。大半はこれで済む |
| 2 | **OPC UA 集約** | 設備が OPC UA サーバーを内蔵していればそれを使う（→ §7.1.1） |
| 3 | **スクリプトドライバ（本節）** | プロトコルが単純〜中程度、読み書き周期が 100 ms 以上、開発速度が欲しい |
| 4 | **C# プラグイン**（`Uaether.Drivers.Plugin.Sdk`） | 高頻度サンプリング、高度なパース、大量データ、ライセンス上製品外にしたい |

> **境界の原則**：スクリプトドライバは「**プロトコル仕様が公開・逆解析済みで、
> 1 フレームが数十字以内**」の用途に向く。高頻度・大容量・複雑な状態機械は
> C# プラグインへ移行する。両者は同じ `IDriver` 契約なので**移行は書き直しではなく移植**。

#### 6.6.2 ドライバの宣言

```xml
<!-- plugins/drivers/heat-treater.yaml -->
<uaether:ScriptDriver
    ProtocolName="HeatTreaterV2"
    DisplayName="熱処理炉 V2（独自）"
    Engine="jint"
    Source="plugins/drivers/heat_treater.js"
    SupportedModels="HT-2000, HT-3000"
    Version="1.0.0">

  <!-- 接続設定スキーマ → クライアントの動的フォーム生成（§6.2 と同一機構） -->
  <uaether:ConfigSchema>
    { "type":"object",
      "properties": {
        "host":     { "type":"string",  "title":"ホスト" },
        "port":     { "type":"integer", "default": 9020 },
        "unitId":   { "type":"integer", "default": 1 },
        "password": { "type":"string",  "format":"secret" }
      },
      "required": ["host"] }
  </uaether:ConfigSchema>

  <uaether:Capabilities Read="true" Write="true" Call="true"
                        BatchRead="true" MaxBatchSize="16"
                        MinSamplingInterval="200ms" />
  <uaether:Sandbox Timeout="5s" LimitStatements="2000000" LimitMemory="32MB" />
</uaether:ScriptDriver>
```

`ProtocolName` が `DeviceConnectionConfig.Protocol` に現れ、クライアントの接続設定 UI
のドロップダウンに**自動で出てくる**（→ §6.2 の動的フォーム生成）。

#### 6.6.3 ライフサイクルフック

スクリプトは**関数を定義するだけ**。呼ばれるのは uaether 側。

```javascript
// plugins/drivers/heat_treater.js

// ── 接続 ───────────────────────────────────────────────────────
async function onConnect(config, ctx) {
  ctx.log.info(`接続開始 ${config.host}:${config.port}`);
  ctx.sock = await net.tcp.connect(config.host, config.port, { timeout: '3s' });
  const challenge = await ctx.sock.readUntil(0x0A);          // 改行まで
  await ctx.sock.write(bytes.pack('>HH', 0x01, crc16(challenge)));
  const reply = await ctx.sock.read(4);
  if (reply[0] !== 0x02) throw new Error('ハンドシェイク失敗');
  ctx.seq = 0;
}

function onDisconnect(ctx) { ctx.sock?.close(); }
function onHealth(ctx) { return ctx.sock?.isOpen ? 'Good' : 'BadNoCommunication'; }

// ── 読み取り ───────────────────────────────────────────────────
async function onRead(mapping, ctx) {
  const req = bytes.pack('>HHHB', 0x03, ctx.seq++, mapping.unitId, mapping.address);
  await ctx.sock.write(req);
  const res = await ctx.sock.read(8);
  const value = res.readInt16BE(4);
  return {
    value: value * (mapping.scale ?? 1) + (mapping.offset ?? 0),
    statusCode: 'Good',
    sourceTimestamp: ua.now()
  };
}

// 一括読み（設備が 1 フレームで複数返す場合）
async function onReadBatch(mappings, ctx) { /* ... */ }

// ── 書き込み ───────────────────────────────────────────────────
async function onWrite(mapping, value, ctx) {
  const raw = Math.round((value - (mapping.offset ?? 0)) / (mapping.scale ?? 1));
  await ctx.sock.write(bytes.pack('>HHHBh', 0x06, ctx.seq++, mapping.unitId, mapping.address, raw));
  const ack = await ctx.sock.read(4);
  return ack[0] === 0x06 ? 'Good' : 'BadInvalidArgument';
}

// ── メソッド（§8.4.11 の方式 D）────────────────────────────────
async function onCall(mapping, args, ctx) {
  switch (mapping.command) {
    case 'Start': await ctx.sock.write(bytes.pack('>HH', 0x10, 1)); return { value: true };
    case 'Stop':  await ctx.sock.write(bytes.pack('>HH', 0x10, 0)); return { value: true };
    default:      throw new Error(`不明なコマンド: ${mapping.command}`);
  }
}

// ── 能動プッシュ（設備が自発的に送ってくる場合）──────────────
function onMessage(buf, ctx) {
  // TCP サーバーモードや UDP で、設備側から届くフレームを処理する
  const parsed = parseFrame(buf);
  if (parsed) ctx.push(parsed.nodeId, parsed.value, 'Good');
}
```

**フック一覧**

| フック | 必須 | 説明 |
|---|---|---|
| `onConnect(config, ctx)` | ○ | 接続・認証・ハンドシェイク。失敗時は例外 → 自動再接続（指数バックオフ、→ §6.4） |
| `onDisconnect(ctx)` | ○ | クリーンアップ |
| `onHealth(ctx)` | ○ | 接続状態の自己申告（`Good` / `BadNoCommunication`） |
| `onRead(mapping, ctx)` | R | 1 点読み |
| `onReadBatch(mappings, ctx)` | ○ | 1 フレーム複数読み。実装するとバッチ最適化が有効になる |
| `onWrite(mapping, value, ctx)` | W | 1 点書き込み。`StatusCode` を返す |
| `onWriteBatch(items, ctx)` | ○ | 同上（一括） |
| `onCall(mapping, args, ctx)` | ○ | メソッド呼び出し（→ §8.4.11 の方式 D） |
| `onMessage(buf, ctx)` | ○ | **設備からの自発送信**（UDP、TCP サーバーモード、ブロードキャスト） |
| `onPoll(ctx)` | ○ | サンプリング周期ごとの定期処理（複数読みまとめ、ウォッチドッグ） |
| `onConfigChanged(config, ctx)` | ○ | 設定変更のホット反映（再接続不要で変更可な項目） |

#### 6.6.4 スクリプトから使える通信 API

**`ua.*`（§8.4.12.3）に加えて、ドライバ専用 API が追加される。**

| API | 説明 |
|---|---|
| `net.tcp.connect(host, port, opts)` | TCP クライアント。`opts`: `timeout`, `tls`, `noDelay`, `reconnect` |
| `net.tcp.listen(port, opts)` | TCP サーバー（設備側が接続してくるタイプ） |
| `net.udp.open(port, opts)` | UDP。マルチキャストグループ参加可 |
| `net.serial.open(port, opts)` | シリアル。**同一 `BusId` の設備は §6.5 の `IBus` を共有**し、自動で直列化 |
| `net.tls.wrap(sock, opts)` | TLS 化（`CertificateRef` を指定） |
| `sock.write(buf)` / `sock.read(n)` | バイナリ I/O。**read は必ずタイムアウト付き** |
| `sock.readUntil(byte)` / `sock.readLine()` | 区切りまで |
| `sock.onData(fn)` | イベント駆動（§6.6.3 の `onMessage` へ流す） |
| `bytes.pack(fmt, ...)` / `bytes.unpack(fmt, buf)` | struct 形式。**`>` `>` `!` `<` `=` でエンディアン指定**（Big/Little/Native） |
| `bytes.fromHex(s)` / `bytes.toHex(buf)` | 16 進変換 |
| `bytes.readInt16BE(i)` 等 | 直接アクセス |
| `crc16(buf)` / `crc32(buf)` / `checksum(buf)` | 校验。Modbus CRC16 含む |
| `ua.unpack(buf, 'uaether:RecipeType')` | **§4.5.4 の `IBinaryLayout` を共有**して構造体デコード |
| `ua.pack(obj, 'uaether:RecipeType')` | 同上、エンコード |
| `ctx.push(nodeId, value, statusCode)` | **プッシュ型**（設備自発送信）で値を投入 |
| `ctx.log` / `ctx.frameLog` | 構造化ログ / **フレームダンプ**（送受信を 16 進で記録、デバッグ用） |
| `ctx.config` / `ctx.deviceId` / `ctx.now()` | 実行コンテキスト |

**禁止されること**

- `fs` へのアクセス（設定ファイル読み込みは `ctx.config` 経由のみ）
- 任意の outbound HTTP（`net.http` は既定で無効。設定でホワイトリスト開放）
- .NET 型へのアクセス（`AllowClr=false`、→ §8.4.12.2）
- 長時間の同期ブロック（全 API は非同期。同期 API を用意しない）

#### 6.6.5 信頼性・性能・セキュリティ

| 項目 | 方針 |
|---|---|
| サンドボックス | §8.4.12.2 と同一。ドライバは**常駐**するため `Timeout` は 1 呼び出し単位で判定 |
| 例外処理 | フックの例外は「その読み取り失敗」に留め、**ドライバを落とさない**。連続 N 回で再接続、さらに失敗で設備を `BadNoCommunication` にし他設備へ影響を遮断（→ §6.4） |
| メモリ | ドライバ単位の上限（`LimitMemory`）。リーク検知で自動再起動 + 警告イベント |
| 性能 | Jint はインタプリタ。**1 読み取りあたり 0.1〜0.5 ms 程度**のオーバーヘッド。100 ms 以上のサンプリングなら実用的。それより速い要求は C# プラグインへ |
| バッファ | フレームバッファは uaether が管理（読み取り専用 `Uint8Array`）。スクリプト側で保持するとコピーコスト |
| 監査 | ドライバの**登録・更新・削除・設定変更**を監査（→ §9.3）。スクリプト内容のハッシュを監査に記録 |
| 署名 | 本番では Ed25519 署名を要求可能（→ §8.4.12.4）。無署名は開発環境のみ |
| ライセンス | **スクリプトはユーザー作成物**。uaether 本体に同梱せず、§7.0 の影響を受けない。メーカー非公開仕様の逆解析実装は**ユーザーの責任**（→ §7.1.2 と同じ免責） |
| 配布 | 配信マニフェスト（§8.4.9）に含めて OTA 配布可。ドライバの熱交換は**その設備のみ再接続**で他設備に無影響 |

#### 6.6.6 開発・デバッグ支援

現場でプロトコルを解析しながら作れることが、この機能の価値。

| ツール | 内容 |
|---|---|
| `uaether-cli driver new <protocol>` | スケルトン生成（フック雛形 + ConfigSchema + テスト） |
| `uaether-cli driver run --device <id>` | 単発実行。`onRead` の結果を表示 |
| `uaether-cli driver debug --device <id>` | **対話 REPL**。`ctx` に接続したまま手動で読み書きできる |
| `uaether-cli driver frames --device <id>` | 送受信フレームの 16 進ダンプ（`ctx.frameLog`）。**キャプチャして解析に使用** |
| `uaether-cli driver test <file>` | モック `net.*` に対する単体テスト（実設備不要で CI 実行可） |
| Web コンソール | ドライバ編集 UI（Monaco エディタ）、即時反映、ログ・フレームビューア（→ §12.3） |
| モック設備 | `uaether-cli mock --protocol <name>` で**疑似設備を起動**し、実機なしで検証 |

#### 6.6.7 C# プラグインへの移行パス

スクリプトで実証 → 性能が必要なら C# へ。契約が同じなので段階的に移行できる。

| スクリプト | C# |
|---|---|
| `onConnect` | `IDriver.ConnectAsync` |
| `onRead` / `onReadBatch` | `IReadableDriver.ReadAsync` / `ReadBatchAsync` |
| `onWrite` | `IWritableDriver.WriteAsync` |
| `onCall` | `ICallableDriver.CallAsync` |
| `ctx.push` | `Action<DataValue>` コールバック（`Subscribe`） |
| `ConfigSchema` | `IDriverConfigSchemaProvider.GetConfigSchema()` |
| `SupportedModels` | `IDriverFactory.SupportedModels` |

**アドレス空間（XML）は移行後も一切変更不要**。`ProtocolName` だけ
`HeatTreaterV2`（スクリプト）→ `HeatTreaterV2`（C#）に差し替わり、
`NodeId`・`DriverMapping` はそのまま。

---

## 7. プロトコル対応計画

### 7.0 ライセンスポリシー（設計制約）

**uaether は「フリーに配布可能」を設計上の必須条件とする。**
有償 SDK・再配布不可なライブラリは製品に同梱しない。

#### 許容ライセンス

| ライセンス | 許容 | 条件 |
|---|---|---|
| MIT / BSD / ISC | ○ | 著作権表示の保持のみ |
| Apache 2.0 | ○ | NOTICE ファイル同梱、特許条項 |
| **MPL 2.0** | ○ | 変更したファイルのソース公開のみ。アプリ全体はクローズ可 |
| **LGPL 2.1 / 3** | ○ | **動的リンク必須**。ライブラリ差し替え可能性を提供。変更時はソース公開 |
| **SIL OFL 1.1** | ○ | フォント同梱・再配布自由。フォント単体の再販売のみ不可（→ §12.7.6） |
| Unicode License / MIT | ○ | ICU データ・整形ライブラリ |
| 自社コード | ○ | — |

#### 禁止ライセンス

| ライセンス | 理由 |
|---|---|
| **GPL / AGPL** | 静的リンクでアプリ全体のソース公開義務。AGPL はネットワーク提供でも義務 |
| 有償 SDK（メーカー製） | 再配布不可・ロイヤルティ・ベンダーロックイン |
| 仕様非公開プロトコル | 実装自体がメーカー許諾を要する |

#### uaether 本体のライセンス

uaether のソフトウェアコードは **All Rights Reserved（利用許諾なし）**。
ソースコードは閲覧用に公開し、利用・複製・改変・配布・二次的著作物の作成は許諾しない。
`docs/` と `schemas/` の文書・スキーマはソフトウェアとは別に CC BY 4.0 で提供する。

| 配布物 | ライセンス | 理由 |
|---|---|---|
| `uaether-core`（サーバー） | **利用許諾なし**（`LICENSE` 参照） | 公開目的は閲覧のみ |
| `Uaether.Drivers.Plugin.Sdk` | **利用許諾なし** | 本リポジトリ内のコードを再利用できない |
| Godot クライアント | **利用許諾なし** + Godot ランタイム MIT | ソフトウェアコードは閲覧のみ |
| ドキュメント・スキーマ | **CC BY 4.0** | 情報モデルの普及が製品価値を高める |

著作権者は個人であり、趣味として開発している。会社での製品化・運用などは提案前であり、
本リポジトリの公開によって会社または第三者に利用権を付与しない（→ `docs/LICENSING.md`）。

#### 適用ルール

1. **依存追加は PR でライセンス申告必須**。CI で `license-checker` を走らせ、
   禁止ライセンスの混入を検知してビルド失敗させる
2. **LGPL 依存は動的リンク**し、`plugins/native/` に配置してユーザーが差し替え可能にする
3. **禁止対象プロトコルは「外部プラグイン」として製品外**で提供する。
   インターフェース（`IDriver`）は製品に含めるが、実装は同梱しない
4. **サードパーティライセンス一覧**（`THIRD-PARTY-NOTICES.md`）を自動生成し、
   インストーラと Web UI に表示

### 7.1 対応方針

| 優先度 | プロトコル | 対象メーカー | 実装方針 | ライセンス |
|---|---|---|---|---|
| **P0** | Modbus TCP | 全メーカー | **NModbus**（3.0.83、純 C#）/ 自作 | MIT |
| **P0** | Modbus RTU | 全メーカー | 同上（`System.IO.Ports`） | MIT |
| **P0** | OPC UA Client | 全メーカー | OPCFoundation.NetStandard | MIT |
| **P0** | 仮想設備 | — | 自社実装 | 自社 |
| **P1** | S7comm / S7 over TCP | Siemens S7-300/400/1200/1500 | **S7NetPlus（S7.Net、純 C#）** | MIT |
| **P1** | MC Protocol (SLMP) | Mitsubishi FX/Q/iQ-R/iQ-F | 自社実装（仕様公開済み） | 自社 |
| **P1** | FINS (UDP/TCP) | Omron CS/CJ/CP/NJ/NX | 自社実装（仕様公開済み） | 自社 |
| **P1** | EtherNet/IP (CIP) | Rockwell/AB, Omron NJ/NX | **libplctag（MPL 2.0 選択、動的リンク）** | MPL 2.0 / LGPL 2+ |
| **P2** | BACnet/IP | 空調・ビル管理 | **BACsharp**（bacnet-stack） | MIT |
| **P2** | MQTT | IoT 機器全般 | MQTTnet | Apache 2.0 |
| **P2** | HTTP/REST | 各種 IoT・計測器 | HttpClient | 標準 |
| **P2** | 汎用シリアル | 旧設備・独自プロトコル | フレームワーク提供（Lua/C# スクリプト） | 自社 |
| **P2** | **独自プロトコル全般** | 標準非対応の旧設備・ワンオフ機器 | **スクリプトドライバ**（→ §6.6）。高頻度は C# プラグイン | ユーザー作成物 |

> 優先度（P0〜P2）は**必須度**、実装時期は §15 のロードマップが正。
> OPC UA Client はサーバーと同じ SDK を使うため、Phase 1 で接続基盤を、
> Phase 3 で集約・FileNode 中継などの実運用機能を実装する。

### 7.1.1 対象外（ライセンス制約により製品に同梱しない）

| プロトコル | 理由 | 対応 |
|---|---|---|
| CC-Link IE Field / CC-Link | CLPA ライセンス必須。仕様も非公開 | `IDriver` 実装として**外部プラグイン**提供可（製品外） |
| PROFINET IO | PI ライセンス必須 | 同上 |
| EtherCAT | SOEM が GPL。再配布に支障 | 同上。または Beckhoff TwinCAT の **OPC UA サーバー**経由で接続（P1 の OPC UA Client で代替） |
| Fanuc FOCAS | Fanuc 有償 SDK・再配布不可 | 同上。または Fanuc の OPC UA オプション経由 |
| Yaskawa MP3000/700 | メーカー有償 | 同上 |
| MELSOFT Connection | Mitsubishi 有償 | **MC Protocol（SLMP）で代替**（iQ-R/iQ-F は SLMP 対応） |

**代替経路の原則**：メーカープロトコルは、その設備が OPC UA サーバーを内蔵していれば
**OPC UA Client ドライバで集約**する。内蔵していない場合は外部プラグインとし、
uaether 本体の配布物には含めない。

### 7.1.2 外部プラグインの境界

`IDriver` / `IDriverFactory` は **`Uaether.Drivers.Plugin.Sdk`** として NuGet で公開する。
これにより、ライセンス取得済みのパートナーや顧客が自社でメーカープロトコルを実装できる。

```
uaether 本体（利用許諾なし。依存は各第三者ライセンスに従う）
  └── Uaether.Drivers.Plugin.Sdk        ← インターフェースのみ。MIT
plugins/                                ← 顧客・パートナーが配置
  ├── Uaether.Drivers.CcLink.dll        ← 製品に同梱しない
  └── native/*.dll|*.so                 ← 有償 SDK のネイティブ部
```

- SDK は**安定化 API**とし、major バージョンでしか破壊的変更しない
- プラグインの読み込みは署名検証（Ed25519）を必須としないが、
  **無署名プラグインは既定で拒否**し、設定で明示的に許可する
- プラグイン由来のライセンスはプラグイン提供者が保証する（uaether は免責）

### 7.2 依存ライブラリ台帳

製品に同梱する全依存とライセンス。CI で自動生成する `THIRD-PARTY-NOTICES.md` と一致させる。

| 依存 | 用途 | ライセンス | 同梱形式 |
|---|---|---|---|
| .NET 10 Runtime | 実行基盤 | MIT / Apache 2.0 | 自己包含 or 共有 |
| OPCFoundation.NetStandard | UA サーバー / クライアント | MIT | NuGet |
| NModbus 3.0.83 | Modbus TCP / RTU | MIT | NuGet |
| S7NetPlus (S7.Net) | Siemens S7comm | MIT | NuGet |
| libplctag | EtherNet/IP CIP | **MPL 2.0**（選択） | ネイティブ動的リンク |
| BACsharp | BACnet/IP | MIT | NuGet |
| MQTTnet | MQTT | Apache 2.0 | NuGet |
| Grpc.AspNetCore / Grpc.Net.Client | gRPC | Apache 2.0 | NuGet |
| Microsoft.Data.Sqlite | 設定・監査・履歴 | MIT | NuGet |
| Serilog | ロギング | Apache 2.0 | NuGet |
| YamlDotNet / JsonSchema.Net | 設定検証 | MIT | NuGet |
| **Jint** | メソッドスクリプト（既定エンジン、→ §8.4.12） | **MIT** | NuGet（純 C#・ネイティブ依存なし） |
| NLua / KeraLua（Lua 5.4） | スクリプトオプション、仮想設備 | MIT | NuGet + ネイティブ |
| **ICU（.NET globalization data）** | 多言語・多通貨フォーマット（→ §12.7） | MIT / Unicode | ランタイム同梱（`InvariantGlobalization` 禁止） |
| **Noto Sans / CJK / Arabic / Thai / Devanagari** | 全言語表示（→ §12.7.6） | **SIL OFL 1.1** | フォント同梱 |
| HarfBuzz | RTL・連結文字整形 | MIT / OFL | Godot 内蔵 / NuGet |
| **Godot Engine 4** | クライアント描画（3D） | **MIT** | ランタイム同梱（再配布自由） |
| **Blazor / Babylon.js** | Web UI・2D HMI | Apache 2.0 / MIT | NuGet / npm |

### 7.3 クライアント描画エンジンのライセンス（Godot 採用）

**Unity は不採用とした。** 理由は §7.0 のライセンスポリシーに構造的に抵触するため。

| 論点 | Unity | Godot 4 |
|---|---|---|
| エンジンライセンス | 有償（Editor シート契約） | **MIT** |
| ランタイム再配布 | Industry 用途は **Distribution License**（概ね売上 4%）の可能性 | **無条件・無ロイヤルティ** |
| 産業用途の分類 | Industry Customer 該当リスク。书面確認が必要 | 分類概念なし |
| 従属条件 | 売上・資金調達額で判定が変わる | 従属条件なし |

→ Godot は §7.0 の「フリーに配布可能」を**完全に満たす**。ライセンス起因の
不確実性・追加費用・ベンダーロックインが構造的に発生しない。

**Godot 側の確認事項**

| 項目 | 内容 |
|---|---|
| Godot Engine | MIT（SFC によるガバナンス）。ランタイム同梱自由 |
| Mono / .NET 9 ビルド | Godot の .NET サポートは Mono。Mono は MIT。再配布可 |
| アドオン | `addons/` に入れるものは**個別にライセンス確認**。CI で検査 |
| 同梱アセット | CC0 / CC-BY のみ使用。CC-BY は表示クレジット必須 |
| 商標 | "Godot" 名称・ロゴの使用は Godot 商標ポリシーに従う（「Godot を使用」表記） |

**設計で担保する多層構成**（§5.5.3）：3D 不要な顧客には **Web UI のみ**を納品し、
Godot を使わない構成も同一製品ラインで提供できる。

### 7.4 各プロトコルのアドレス表記

ドライバごとに異なるアドレス表記を統一するため、`NodeMapping.Address` は
**文字列のまま保持し、ドライバ側でパース**する。

| プロトコル | アドレス例 | 意味 |
|---|---|---|
| Modbus TCP/RTU | `40001`, `HR40001`, `Coil100` | レジスタ番号 |
| S7comm | `DB100.DBW4`, `M20.0`, `I0.0` | DB/M/I/Q + オフセット |
| MC Protocol | `D100`, `X1A`, `W100` | デバイスコード + 番号 |
| FINS | `D100`, `W100.00`, `CIO100.00` | メモリ領域 + ビット |
| EtherNet/IP | `Tag:TempSensor`, `F4:0.IN` | タグ名 |
| OPC UA Client | `ns=2;s=Line1.Temp` | NodeId |

### 7.5 注意点

- **S7comm は純 C# の S7NetPlus を採用**し、libsnap7（LGPL ネイティブ）は使わない。
  依存が 1 アセンブリで、Windows / Linux ともにネイティブバイナリ管理が不要。
  ただし Siemens 公式サポート外のため、検証済み CPU 機種・ファームウェア範囲を
  ドキュメントに明示する
- **EtherNet/IP の libplctag は MPL 2.0 側を選択**し、**動的リンク**で同梱する。
  ネイティブバイナリは `plugins/native/{win-x64,linux-x64}/` に置き、
  ユーザーが差し替え可能にする（LGPL 互換の要件を満たすため）
- **MC Protocol / FINS** はメーカーが仕様書を公開しているため、自社実装が現実的。
  実装は純 C# で完結し、依存を増やさない
- **Modbus は NModbus 3.0.83**。旧 NModbus4 は 2022 年にアーカイブ済みのため不使用

---

## 8. OPC UA サーバー（Uaether.Server）

### 8.1 ライブラリ選定

| ライブラリ | ライセンス | 判断 |
|---|---|---|
| **OPCFoundation.NetStandard** | MIT | **採用**。公式参考実装でサーバー機能あり。MIT で商用・再配布可 |
| Prosys OPC UA SDK | 有償 | **不採用**（§7.0 のライセンスポリシーに抵触） |
| Unified Automation SDK | 有償 | **不採用**（同上） |

→ **OPCFoundation.NetStandard のみ**を基盤とする。有償 SDK への移行は設計上想定しない。
参考実装のままでは性能・機能が不足する部分は**自社で fork して改善し、上流寄与する**方針。
fork の変更点は `docs/FORKS.md` に台帳を置き、上流バージョンとの差分と再適用手順を
管理する（OPC UA 仕様改版への追随を可能にするため）。

### 8.2 機能

- アドレス空間 XML からノードを動的構築
- 実行時にノード追加・削除・変更（クライアント編集を即時反映）
- ドライバの値をノードへバインドし、品質・タイムスタンプを伝播
- 名前空間 URI の安定性（再起動・再接続後も NodeId が変わらない）
- セキュリティポリシー：None / Basic256RsaPss / Basic256Sha256
- ユーザー認証：匿名 / ユーザー名・パスワード / 証明書
- アクセス権：ノード単位で Read / Write / Call を制御
- **Subscription / MonitoredItem / Event / History / Audit を第一級機能として実装**（→ §8.4）

### 8.3 アドレス空間構築 API

```csharp
public class UaServerAddressSpaceBuilder
{
    public void BuildFromXml(string xmlPath);
    public void BuildFromModel(AddressSpaceModel model);

    public void AddNode(NodeEntry node);
    public void RemoveNode(NodeId nodeId);
    public void UpdateNode(NodeEntry node);

    public void BindVariable(NodeId nodeId, NodeMapping mapping);
    public void UnbindVariable(NodeId nodeId);

    public event Action<AddressSpaceChange> OnChanged;
}
```

### 8.4 OPC UA 標準機能の実装方針

OPC UA クライアントとして接続する外部システム（SCADA / MES / 履歴 DB）が
標準的な UA セマンティクスを利用できるよう、以下を第一級機能として実装する。

#### 8.4.1 対応マトリクス

| プロファイル / サービス | 対応 | 実装 |
|---|---|---|
| Micro Server | — | 対象外 |
| **Embedded Server** | ○ | 目標プロファイル |
| **Standard Server** | ○ | Event / History 含む |
| Subscription Service | ○ | `CreateSubscription` / `ModifySubscription` / `SetPublishingMode` / `Transfer` / `Delete` |
| MonitoredItem Service | ○ | `CreateMonitoredItems` / `ModifyMonitoredItems` / `SetMonitoringMode` / `DeleteMonitoredItems` |
| Event Subscription | ○ | `EventFilter` / `SelectClauses` / `WhereClause` |
| History Read Service | ○ | `Read` / `ReadRaw` / `ReadProcessed` / `ReadAtTime` / `ReadModified` |
| History Write Service | ○ | `UpdateDataValues` / `InsertDataValues` / `ReplaceDataValues` |
| History Delete Service | ○ | `DeleteRawModifications` / `DeleteAtTime` / `DeleteValues` |
| History Read Modify Service | ○ | `ReadModify` / `ReadAtTimeModified` / `ReadProcessedModified` |
| Audit | ○ | AuditServer / AuditClient / AuditMethodCall / AuditSessionEvent |
| **Method Call Service** | ○ | `Call` / `CallMulti`、`Arguments` 宣言、`UserExecutable`、スクリプト内装 → §8.4.11 / §8.4.12 |
| **SupportedLocales / AcceptLanguageList** | ○ | 多言語 `LocalizedText` 解決 → §12.7.4 |
| Alarm & Condition | △ | Phase 6（Event で先行実装） |
| Server / ServerDiagnostics | ○ | → §12.1 |
| Discovery Service | ○ | `FindServers` / `GetEndpoints` / LDS 登録 → §8.4.10 |

#### 8.4.2 Subscription / MonitoredItem

```
外部 UA クライアント
   │ CreateSubscription (publishingInterval, lifetime, sampling)
   ▼
uaether Server ── Subscription Manager
   │ CreateMonitoredItems (NodeId, MonitoringMode, Deadband, Queue)
   ▼
NodeManager ──→ ドライバ購読（IReadableDriver.Subscribe）
   │ 値変更・品質変更を検知
   ▼
MonitoredItem Queue ── Sampling Queue / Delivery Queue
   │ Publish（keep-alive、available sequence numbers）
   ▼
外部 UA クライアント
```

**設計ポイント**

| 項目 | 方針 |
|---|---|
| サンプリング | ドライバの `MinSamplingInterval` と要求間隔の大きい方を実効値とし、`RevisedSamplingInterval` で返す |
| Deadband | Abs / Percent をノード単位で適用（XML の `Deadband` 属性） |
| Queue | Sampling Queue（RingBuffer）+ Notification Queue。溢れは `Overflow` フラグ |
| Mode | `Disabled` / `Sampling` / `Report` の 3 mode をサポート |
| Keep-alive | 無変更時でも PublishingInterval で KeepAlive 送信 |
| Transfer | セッション再接続時に `TransferSubscriptions` をサポート |
| 無制限接続 | Subscription / MonitoredItem 数に固定上限なし。リソース監視と設定によるソフトリミット |
| ドライバ連携 | 同一 NodeMapping を共有 Subscription に集約し、設備への読み取りをバッチ化 |

#### 8.4.3 イベント（Event）

設備異常・状態遷移を UA Event として配信する。

```
ベース型: BaseEventType
 ├── uaether:DeviceAlarmType        （Severity / Message / SourceTimestamp）
 ├── uaether:CommunicationErrorType （DeviceId / LastSuccessTime）
 ├── uaether:StateChangeType        （OldState / NewState）
 └── uaether:ConfigurationChangeType（Editor / DiffSummary）
```

- **生成元**: ドライバ（品質悪化、接続断）、閾値監視（AlarmLimits）、設定変更、監査
- **EventFilter**: `WhereClause`（`ofType`、比較演算子、`Or/And/Not`）、`SelectClauses`
- **Retain**: `EventServer` の保持キャッシュ（既定 1000 件、設定可能）で
  遅れて接続した購読者にも直近イベントを配信
- **EventId**: 一意 ID を採番し、履歴イベントとの突合を可能にする

#### 8.4.4 ヒストリカルデータ

| 項目 | 方針 |
|---|---|
| 保存先 | **時系列 DB を抽象化**（`IHistoryStore`）。既定は内蔵 SQLite、運用は TimescaleDB / InfluxDB を想定 |
| 保存粒度 | ノード単位で設定（`HistoryEnabled`、`SamplingInterval`、`MaxValueAge`） |
| 保存方式 | 変化検出（Deadband 超え）+ 定期スナップショットの併用 |
| ReadRaw | `StartTime` / `EndTime` / `MaxValue` / `ContinuationPoint` 対応 |
| ReadProcessed | 平均・最小・最大・標準偏差・補間（OPC UA 標準演算子） |
| ReadAtTime | 指定時刻の直前値（`UseRawValues` / `UseInitialValue`） |
| ReadModified | 手動変更の履歴（`ModificationDescription`） |
| 書き込み | `InsertDataValues` / `UpdateDataValues` / `ReplaceDataValues`（バックフィル対応） |
| 削除 | `DeleteRawModifications` / `DeleteAtTime` / `DeleteValues` |
| Continuation | カーソルをサーバー側で保持。有効期限（既定 15 分）と破棄処理 |
| 圧縮 | 保持期間超過は集約（1 分 → 1 時間 → 1 日）し、生データはローテーション |

```csharp
public interface IHistoryStore
{
    Task WriteAsync(IEnumerable<HistoryRecord> records, CancellationToken ct);
    Task<HistoryReadResult> ReadRawAsync(HistoryReadRequest req, CancellationToken ct);
    Task<HistoryReadResult> ReadProcessedAsync(HistoryReadRequest req, CancellationToken ct);
    Task<HistoryReadResult> ReadAtTimeAsync(HistoryReadRequest req, CancellationToken ct);
    Task WriteValuesAsync(IEnumerable<HistoryRecord> records, WriteMode mode, CancellationToken ct);
    Task DeleteAsync(DeleteRequest req, CancellationToken ct);
}
```

#### 8.4.5 ヒストリカルイベント

- イベント発生時に `IEventHistoryStore` へ永続化（EventId / Time / Type / Severity / Message / Source / User）
- `Read`（`Events = true`）で `EventFilter` を適用した時間範囲クエリに対応
- ContinuationPoint 対応（大量イベントのページング）
- クライアントの「イベント履歴」ビューは同じ API を利用し、UA クライアントと同一結果を得る
- 保持期間は設定（既定 1 年）。監査イベントは法定要件に応じて長期保持

#### 8.4.6 認証・セキュリティ

| 層 | 内容 |
|---|---|
| トランスポート | セキュリティポリシー `None` / `Basic256Sha256` / `Aes128Sha256RsaOaep` / `Basic256RsaPss`。既定は `Basic256Sha256`、`None` は設定で明示的に有効化 |
| 証明書 | サーバー証明書・クライアント証明書の検証（有効期限、鍵長、トラストリスト、`ApplicationUri`） |
| 証明書管理 | 不明証明書の承認ワークフロー（クライアントの「証明書承認」キュー）。`TrustList` 更新は監査対象 |
| ユーザー認証 | 匿名 / ユーザー名・パスワード（bcrypt） / X.509 証明書マッピング |
| セッション | `CreateSession` / `ActivateSession` / `CloseSession`。セッションタイムアウト、同時セッション数制限 |
| 認可 | ノード単位 + 操作単位の RBAC（→ §9.2）。`AccessLevel` と `Executable` を UA 属性として公開 |
| ドライバ側認証 | 設備接続のユーザー名・パスワード・証明書は `SecretRef` で保護保存（→ §9.4） |

#### 8.4.7 Audit

OPC UA の Audit イベントを標準形式で生成し、`AuditServer`（`AuditHistory`）経由で
UA クライアントからクエリ可能にする。

| Audit イベント | トリガ |
|---|---|
| `AuditSessionEvent` | CreateSession / ActivateSession / CloseSession |
| `AuditSecurityEvent` | 証明書検証失敗、ポリシー不一致 |
| `AuditOpenSecureChannelEvent` | Open / Close / Renew |
| `AuditClientWriteEvent` | ノード書き込み（OldValue / NewValue） |
| `AuditMethodCallEvent` | メソッド呼び出し（Input / Output） |
| `AuditClientSubscribeEvent` | Subscription / MonitoredItem の作成・削除 |
| `AuditHistoryUpdateEvent` | 履歴書き込み・削除 |
| `uaether:AuditConfigChangeEvent` | 設定変更（差分サマリ、適用者） |
| `uaether:AuditCertificateTrustEvent` | 証明書承認・拒否 |

**実装**
- `IAuditStore` に書き込み、SQLite に永続化（ローテーション・アーカイブ）
- UA の `AuditServer` ノードで `QueryHistory` を提供
- クライアントの監査ログビューは同じストアを参照（UA とクライアントで結果が一致）
- 秘匿値はマスキング（`****`）。マスキング設定はロール別
- 改ざん検知：監査レコードにハッシュチェーンを付与（設定で有効化）

#### 8.4.8 ファイル転送（FileNode）

OPC UA の **File Transfer Set（File / FileSystem / FileTransferSet）** を
サーバー側・クライアント側の両方で実装する。

**サーバー側（uaether が公開する FileNode）**

```
Folder (FileSystem)
 └── AddressSpace/
     ├── addressspace.xml          （現在の設定スナップショット）
     ├── addressspace-2026-12-19.xml（履歴）
     ├── nodeset2-import.xml
     └── audit-2026-12.csv          （監査ログアーカイブ）
 └── DeviceConfig/
     └── plc-s7-001.gsd.xml
```

| メソッド | 実装 |
|---|---|
| `Open` / `Close` | セッション単位でハンドル採番。`Read` / `Write` / `ReadWrite` モード |
| `Read` | `FileHandle` + `Length` でチャンク返却（既定 64 KB、上限設定可） |
| `Write` | `FileHandle` + `Position` + `Contents`。シーケンシャル必須 |
| `GetFileProperties` | Length / UserWrite / ReadOnly / Hidden / Delete / LastModified |
| `Delete` / `Rename` | 権限必須。監査対象 |
| `CreateFile` / `CreateDirectory` / `DeleteDirectory` | FileSystem ノードで提供 |

**クライアント側（下位設備からのファイル取得）**

- 一部の PLC / CNC は OPC UA FileNode でプログラム・パラメータ・ログを公開する
  （Fanuc、Beckhoff TwinCAT、Siemens TIA の一部構成など）
- `Uaether.Drivers.OpcUaClient` に `IFileTransferDriver` を追加し、
  下位サーバーの FileNode を uaether の FileSystem に中継できる

```csharp
public interface IFileTransferDriver
{
    Task<IReadOnlyList<FileEntry>> ListAsync(string remotePath, CancellationToken ct);
    Task DownloadAsync(string remotePath, string localPath,
                       IProgress<double> progress, CancellationToken ct);
    Task UploadAsync(string localPath, string remotePath,
                     IProgress<double> progress, CancellationToken ct);
    Task<FileProperties> GetPropertiesAsync(string remotePath, CancellationToken ct);
}
```

**セキュリティ**
- ファイル操作は `PermissionType.FileRead` / `FileWrite` を新設し、既定で拒否
- 許容パスをホワイトリスト（`FileRoots` 設定）。`..` による脱出を防止し、
  canonical path 解決後にチェック
- 上限サイズ・拡張子制限を設定可能。アップロード内容は MIME / マジックナンバー検証
- すべての操作を `uaether:AuditFileTransferEvent` として監査

#### 8.4.9 配信・自動アップデート（OTA）

uaether 自身と設定・モデルをインターネットから自動配信・更新する。

```
┌─────────────────────────────┐
│  配信サーバー（Release CDN） │  ← CI でビルド・署名
│  manifest.json + 成果物      │
└──────────────┬──────────────┘
               │ HTTPS（証明書ピンニング）
               ▼
        uaether UpdateAgent（常駐サービス）
        ① manifest 取得・比較
        ② ダウンロード（Resume 対応）
        ③ ハッシュ + 署名検証
        ④ ステージングへ展開
        ⑤ 自己テスト（self-check）
        ⑥ スイッチオーバー / ロールバック
```

**対象物と更新方式**

| 対象 | 方式 | 再起動 |
|---|---|---|
| uaether-core（サーバー本体） | A/B パーティション + サービス再起動 | 必要（短時間） |
| Godot クライアント | A/B パーティション | 必要 |
| ドライバプラグイン（`plugins/*.dll`） | 熱交換（接続断を伴う該当設備のみ） | 不要 |
| アドレス空間 XML / モデル | 検証 → スナップショット → 適用 | 不要 |
| 時系列モデル（NodeSet2） | 追加のみ即時、既存型変更は再起動時 | 条件付き |
| 設定（devices.json など） | 検証 → 適用（§10.2） | 不要 |
| 証明書・信頼リスト | 承認ワークフロー経由 | 不要 |

**マニフェスト形式**

```json
{
  "schemaVersion": 1,
  "channel": "stable",
  "publishedAt": "2026-12-19T00:00:00Z",
  "components": [
    {
      "id": "uaether-server",
      "version": "1.4.0",
      "minUpgradeFrom": ">=1.2.0",
      "files": [
        { "path": "uaether-server-1.4.0-win-x64.zip",
          "size": 48211340,
          "sha256": "…",
          "signature": "…" }
      ]
    }
  ],
  "breakingChanges": ["AddressSpace schema 1.0 → 1.1（変換器同梱）"],
  "releaseNotesUrl": "https://…/1.4.0"
}
```

**安全性**

| 項目 | 方針 |
|---|---|
| 署名 | Ed25519 で全成果物に署名。公開鍵はビルド同梱。署名検証失敗時は一切展開しない |
| 完全性 | SHA-256 でダウンロード検証。部分破損は Range で再取得 |
| 配信経路 | HTTPS + 証明書ピンニング。ミラー（社内キャッシュ）利用可 |
| チャネル | `stable` / `beta` / `lts` を設定で選択。設備ごとに異なるチャネル可 |
| 自動適用 | 既定は **ダウンロードのみ**。適用は手動承認。保守ウィンドウ設定で自動適用可 |
| ロールバック | A/B パーティション。self-check 失敗または起動失敗が 2 回で自動戻し |
| 設定互換 | `minUpgradeFrom` でスキーマ変換器を同梱。変換不可なら更新を保留 |
| 監査 | `uaether:AuditUpdateEvent`（取得・検証・適用・ロールバック） |
| オフライン | 工場 LAN 内に社内配信ミラーを置き、インターネット遮断環境でも更新可能 |

**UpdateAgent の責務分離**

- `uaether-server` 本体とは**別プロセス**で常駐（更新中に本体を停止できる）
- Windows: サービス / Linux: systemd unit（`uaether-update.service`）
- Godot クライアントの更新も UpdateAgent が担い、次回起動時に適用

---

#### 8.4.10 Discovery と名前空間管理

- `FindServers` / `GetEndpoints` / `RegisterServer` を実装
- **Local Discovery Server (LDS)** への登録を既定で有効化（外部 UA クライアントが探索可能）
- マルチ NIC 環境向けに `ServerEndpoints` の URL 列挙を設定で制御
- **名前空間割当台帳**：URI の割当・衝突検知・削除禁止を ConfigStore で管理
  （再起動・再接続後も NodeId が安定することを保証する仕組み）
- **コンパニオンモデルの名前空間**：URI は**原文のまま**登録（略称・正規化禁止）。
  同一モデルの複数版を併存でき、`NodeVersion` と版を台帳に記録する（→ §4.7.3）
- **ServerCapabilities の `NamespaceUris` / `ServerProfileArray`** に読み込み済みの
  コンパニオン URI を漏れなく列挙する。外部クライアントが「このサーバーは何を語れるか」を
  探索できることが準拠の要件
- **`urn:uaether:config`**（uaether 固有の型宣言）も同様に台帳へ登録し、Version を付ける

---

#### 8.4.11 メソッド呼び出し（Method Call）

OPC UA の `Call` サービスを第一級機能として実装する。**設備操作（起動・停止・
リセット・レシピ切替）はすべてメソッド経由**とし、クライアントが生の書き込みを
行わない設計を原則とする（→ §9.1）。

##### 8.4.11.1 準拠範囲

| 項目 | 方針 |
|---|---|
| `CallService` | 単一 / 複数（`CallMultiRequest`）両対応 |
| `MethodsNode` | 各 Object 型ノードに `HasComponent` で接続。`Executable` / `UserExecutable` を RBAC で制御 |
| 引数型 | `Arguments`（`Argument[]`）を NodeSet2 に正確に宣言。クライアントが引数型を静的に解決できる |
| 戻り値 | `OutputArguments` + `StatusCode`。失敗時は `CallMethodResult` に per-method の StatusCode を返す |
| `MethodVersion` | メソッド定義のバージョンを保持。旧クライアントとの互換判定に使用（→ §12.5） |
| `Resumable` | **Phase 6**。長時間操作（モーター暖機等）は resumable call で中断・再開可能に |
| 監査 | 全呼び出しを `AuditMethodCallEvent` に Input / Output / 実行時間 / 呼び出し元を記録（→ §8.4.7） |

##### 8.4.11.2 メソッド実装の 3 方式

| 方式 | 用途 | 実装 |
|---|---|---|
| **A. ドライバ直写し** | 単一の書き込みで済む単純操作（`Start` → `DB100.DBX0.0 = true`） | XML の `uaether:DriverMapping` + `WriteValue`。宣言のみで完結 |
| **B. 組込みハンドラ** | サーバー標準機能（設定適用、バックアップ、診断収集） | C# で `IMethodHandler` を実装し登録 |
| **C. スクリプト** | **ユーザーが後から追加できる業務ロジック**（手順制御、条件分岐、複数設備の連動） | → §8.4.12 |
| **D. ドライバメソッド** | 独自プロトコル設備が持つコマンド（`Start` / `Reset` / パラメータ設定）をドライバ側で実装 | → §6.6.3 の `onCall` |

方式 A / B / C / D は**同じ NodeSet2 定義・同じ `Call` インターフェース**で公開されるため、
外部 OPC UA クライアントから見分けはつかない。これが「操作の統一」の要点。

```xml
<!-- 方式 A：宣言のみ -->
<uaether:Node NodeId="ns=1;i=1100" BrowseName="1:Start" NodeClass="Method"
              ParentNodeId="ns=1;i=1001">
  <uaether:DriverMapping DeviceId="plc-s7-001" WriteTarget="DB100.DBX0.0" WriteValue="true"/>
  <uaether:Operation RequiresConfirmation="true" Permission="operator.line01.start"/>
</uaether:Node>

<!-- 方式 C：スクリプト -->
<uaether:Node NodeId="ns=1;i=1101" BrowseName="1:ChangeRecipe" NodeClass="Method"
              ParentNodeId="ns=1;i=1001">
  <uaether:Arguments>
    <Argument Name="RecipeId"  DataType="String"  Direction="Input"/>
    <Argument Name="Result"    DataType="Boolean" Direction="Output"/>
    <Argument Name="Message"   DataType="String"  Direction="Output"/>
  </uaether:Arguments>
  <uaether:Script Source="scripts/line01/change_recipe.js" Timeout="15s"/>
  <uaether:Operation RequiresConfirmation="true"
                     RequiresApproval="true"
                     Permission="operator.line01.recipe"/>
</uaether:Node>
```

##### 8.4.11.3 実行時契約

- **権限**：`UserExecutable` は RBAC の `Call` 権限で判定。不足時は `BadUserAccessDenied`
  を返し、**監査には失敗も記録**する
- **確認 / 承認**：`RequiresConfirmation` はクライアントが `uaether:Confirmation` を
  引数に含めないと実行しない。`RequiresApproval` は 4 目原則で承認待ち（→ §9.6）
- **同時実行**：メソッドは既定で**同一 Object 内で排他**（`MethodLock`）。
  起動と停止が同時に走らないことを保証。設定で `Reentrant` に変更可
- **タイムアウト**：メソッド単位（既定 10 秒、スクリプトは §8.4.12 の上限内）。
  超過は `BadTimeout` + 監査 + `MethodTimeoutEvent`
- **可逆性**：メソッドは `uaether:Undoable="true"` を宣言でき、Undo 用の逆操作を
  登録する（→ §5.2 Undo/Redo）。設備操作の Undo は「もう一方の操作を行う」ではなく
  **状態の再確認付き**で実行する
- **品質連動**：メソッド実行中に設備が切断したら即 `BadNoCommunication` で中断

#### 8.4.12 メソッド実装：スクリプトエンジン

**目的**：サーバーを再ビルド・再配布せずに、ユーザー（現場エンジニア / SIer）が
メソッドの内部処理を後から追加できること。

##### 8.4.12.1 エンジンの選定

§7.0 のライセンスポリシー（フリーに配布可能）を満たすもののみ採用する。

| エンジン | ライセンス | 判定 |
|---|---|---|
| **Jint**（純 C# の JavaScript インタプリタ、ECMA-262） | **MIT** | **採用（既定）**。ネイティブ依存なしで Win/Linux 同一、サンドボックス制御が成熟 |
| NLua / KeraLua（Lua 5.4） | MIT | **オプション**。組込み機器・既存 Lua 資産向け。Lua はネイティブバイナリ同梱が必要 |
| Roslyn C# Scripting | MIT | **不採用**。ホスト API への到達性が強くサンドボックスが困難、コンパイル負荷大 |
| QuickJS ラッパー | MIT / LGPL 3 dual | 不採用。Jint で十分。LGPL 選択時は差し替え可能性の追加コスト |

> **JavaScript を既定とする理由**：現場の技術者が最も多く、Web 管理コンソール
> （§12.3）と同じ言語でツールが共有できる。Lua は「軽量・組込み」用途の
> オプションとして併存させ、**同一の `ua.*` API を両エンジンに提供する**。

##### 8.4.12.2 サンドボックス

スクリプトは**信頼されていないコード**として扱う。

| 制御 | Jint 設定 |
|---|---|
| 実行時間 | `TimeoutInterval`（既定 10 秒、ノード設定で最大 60 秒） |
| 命令数 | `LimitStatements`（既定 1,000,000）で無限ループを遮断 |
| メモリ | `LimitMemory`（既定 16 MB）で OOM を防ぐ |
| ホストアクセス | `AllowClr(false)` / `AllowClrTypeAccess(false)`。**.NET 型へはアクセス不可** |
| 組み込みオブジェクト | `Object` / `Array` / `JSON` / `Math` / `Date` のみ。`RegExp` は無効化可 |
| ファイル / ネットワーク | **既定で全面禁止**。`ua.fs` / `ua.http` は設定で明示的に有効化し、その場合もホワイトリスト制 |
| 例外 | タイムアウト・上限超過は `BadTimeout` / `BadInternalError` に変換して UA に返す |
| 監査 | スクリプトの**変更・削除・適用**も監査対象（→ §9.7 21 CFR Part 11 のソフトウェア検証） |

##### 8.4.12.3 スクリプトから使える API

スクリプトに公開するのは **`ua` オブジェクトのみ**。これ以外に外部世界への経路はない。

```javascript
// scripts/line01/change_recipe.js
// 引数は arguments 配列、戻り値は return 値（OutputArguments に順序で対応）

const recipeId = arguments[0];

// ── 設備通信（読み書き）────────────────────────────────────────
// ノード ID 経由（uaether アドレス空間の任意のノード）
const current = await ua.read('ns=1;i=1010');                 // → { value, statusCode, sourceTimestamp }
await ua.write('ns=1;i=1010', 0);                             // 停止コマンド
const batch = await ua.readAll(['ns=1;i=1002', 'ns=1;i=1003']);

// 生アドレス経由（ドライバの NodeMapping を直接指定）
const raw = await ua.readDevice('plc-modbus-001', { registerType: 'Holding', address: '40001' });
await ua.writeDevice('plc-s7-001', { registerType: 'DB', address: 'DB100.DBW4', value: 1234 });

// 下位設備のメソッドを呼ぶ（設備間の連動）
const ok = await ua.callDevice('plc-s7-001', 'ns=2;i=5001', [recipeId]);

// ── 条件待ち（ポーリング）──────────────────────────────────────
const reached = await ua.waitFor('ns=1;i=1010', v => v === 1, {
  timeout: '10s', interval: '100ms'
});
if (!reached) {
  ua.log.warn(`Recipe ${recipeId}: 稼働状態への遷移がタイムアウト`);
  return [false, '状態遷移タイムアウト'];
}

// ── ログ ───────────────────────────────────────────────────────
ua.log.info('...')   // Debug / Info / Warn / Error
ua.log.tag('recipe');            // 出力にタグを付与（フィルタ・検索用）
ua.audit('RecipeChanged', { recipeId, user: ua.user.name });  // 監査ログへ直接書く

// ── 環境 ───────────────────────────────────────────────────────
ua.user            // { name, roles, sessionId }   呼び出し元
ua.nodeId          // 実行中のメソッドの NodeId
ua.parentId        // 所属 Object の NodeId
ua.now()           // サーバー時刻（UTC。ローカル時計に依存しない）
ua.config('line01.max_speed')   // 設定の読み取り（書き込み不可）
ua.raiseEvent('uaether:StateChangeEvent', { NewState: 1 });    // イベント配信
ua.sleep(100);     // 非同期スリープ（サーバーのスレッドを止めない）
ua.abort();        // 明示的な中断（CancellationToken と連動）

return [true, `Recipe ${recipeId} 適用完了`];
```

**API 一覧**

| API | 種別 | 説明 |
|---|---|---|
| `ua.read(nodeId)` | async | アドレス空間のノードを読む。`{ value, statusCode, sourceTimestamp }` |
| `ua.readAll(nodeIds[])` | async | 一括読み（ドライバのバッチ読みを利く） |
| `ua.write(nodeId, value)` | async | ノード書き込み。**`Write` 権限が必要**。書き込み無効時は `BadWriteNotPermitted` |
| `ua.readDevice(deviceId, mapping)` | async | 生アドレス読み。`mapping` は `DriverMapping` と同形 |
| `ua.writeDevice(deviceId, mapping, value)` | async | 生アドレス書き込み。同上の権限チェック |
| `ua.callDevice(deviceId, methodNodeId, args)` | async | 下位設備のメソッド呼び出し（設備間連動） |
| `ua.waitFor(nodeId, predicate, opts)` | async | 条件成立までポーリング。タイムアウトで `false` |
| `ua.sleep(ms)` | async | 非同期待機。サーバーをブロックしない |
| `ua.abort()` | sync | 実行中断。呼び出し元の `CancellationToken` と連動 |
| `ua.log.debug/info/warn/error(msg)` | sync | 構造化ログ（Serilog へ）。レベル・タグ・相関 ID 付き |
| `ua.log.tag(name)` | sync | 以降の出力にタグ付与 |
| `ua.audit(eventType, data)` | sync | 監査ログへ直接追記。**消去不可**（→ §9.3） |
| `ua.raiseEvent(type, data)` | sync | uaether イベントを配信（→ §8.4.3） |
| `ua.user` / `ua.nodeId` / `ua.parentId` | prop | 実行コンテキスト |
| `ua.now()` | sync | サーバー UTC 時刻（→ §12.2） |
| `ua.config(key)` | sync | 設定読み取りのみ |
| `ua.unpack(buf, typeName)` | sync | **§4.5.4 の `IBinaryLayout` 共有**で構造体デコード → JS オブジェクト |
| `ua.pack(obj, typeName)` | sync | 同上、エンコード |
| `ua.fs` / `ua.http` | — | **既定で未定義**。設定で有効化し、ホワイトリスト制 |

**設計上の約束**

- **すべての設備通信 API は非同期**。同期 API を提供するとサーバーのスレッドを
  枯渇させるため、意図的に用意しない
- **書き込み系 API は RBAC を必ず通過する**。スクリプトが権限を越える経路を作らない
  （スクリプト実行権限 `Call` と、スクリプト内の書き込み権限 `Write` は**別々に**判定）
- **品質・タイムスタンプを保持**。`ua.read` の戻り値に `statusCode` を含め、
  スクリプトが「読めたが品質 Bad」を見落とさない
- **テスト可能にする**。`ua` API をモックできるテストハーネス（`uaether-cli script test`）を用意

##### 8.4.12.4 スクリプトの保存・配布・検証

| 項目 | 方針 |
|---|---|
| 保存 | ConfigStore（SQLite）に保存し、`scripts/` にエクスポート。NodeId と紐付け |
| バージョン | 全変更を履歴化（→ §10.2）。旧バージョンへロールバック可能 |
| 検証 | 保存時に**静的解析**（構文、未定義 API 参照、禁止 API 使用）+ **dry-run**（モック `ua` で実行） |
| 署名 | 本番適用時は Ed25519 署名を要求可能（→ §8.4.9 と同じ鍵基盤）。無署名は開発環境のみ |
| ホットリロード | ノードの再読み込みで反映。**サーバー再起動不要** |
| 配布 | 配信マニフェスト（§8.4.9）にスクリプトを含めれば、OTA で一括配布可能 |
| 実行ログ | 呼び出しごとにスクリプト出力を監査ログに紐付けて保存（トレーサビリティ） |
| 言語 | JS / Lua で**同一の `ua` API**。エンジン差は `ua.engine` で参照可能 |

##### 8.4.12.5 仮想設備との関係

§11 の仮想設備シミュレータも**同じスクリプトエンジン**を使う（挙動定義スクリプト）。
スクリプト実行基盤・サンドボックス・ログを共有することで、
「仮想設備で動作確認した手順を、実設備のメソッドにそのまま移植できる」ことを保証する。

---

#### 8.4.13 リバース接続（Reverse Connect）

**前提となる実務制約**：uaether サーバーは工場 LAN のファイアウォール内・NAT 後に置かれる。
外部の OPC UA クライアント（MES / SCADA / FleetManager / 遠隔サポート）が
**サーバーへ能動接続できない**のが普通である。このとき接続方向を反転させ、
**サーバー側からクライアントへつなぎに行く**。

OPC UA は仕様として **Reverse Connect**（UA Part 6 / Part 12）を定義している。
これを**外部 UA クライアント向けの正解**とする。gRPC / Fleet 経路は
双方向ストリームによる自発接続で同等を実現する（→ §5.6.6）。

##### 8.4.13.1 UA Reverse Connect の仕組み

```
 通常（フォワード）        Reverse Connect
 ────────────────          ─────────────────────
 Client ──connect──▶ Srv    Srv ──connect──▶ Client の ListenEndpoint
   Session / Publish 同一方向            以降の Session / Publish は
                                        **折り返したソケット上**でやり取り
```

| 項目 | 方針 |
|---|---|
| `ReverseConnectServer` | uaether 側は **`ReverseConnectServer`（UA 標準ノード）** をアドレス空間に公開。クライアントはここに Listen Endpoint を登録する |
| `ServerReverseConnectEndpoint` | クライアントが登録する `Uri`（`opc.tcp://client-host:4843`）。**複数登録可**（MES と FleetManager を同時に） |
| 接続確立 | サーバーが `ReverseConnect` サービスでクライアントへ TCP を張る。以降の SecureChannel / Session は**折り返しソケット**上で通常どおり |
| セキュリティ | **Reverse でもセキュリティポリシーは同一**（Basic256Sha256 以上を推奨）。サーバーがクライアントの証明書を検証し、`TrustList` 承認を要求する（→ §9.5）。`None` は Reverse では**禁止** |
| 認証 | クライアント側ユーザーの証明書 / ユーザー名認証を通常どおり適用。**「つなぎに行っている」ことを権限の根拠にしない** |
| 再接続 | エンドポイントごとに指数バックオフ（既定 1s → 2s → 4s … 上限 60s、ジッター付き）。永続障害は `uaether_reverse_connect_retries_total` で監視 |
| 多重接続 | 1 つの Listen Endpoint に複数セッションを載せてよい。クライアント側が 1 本しか張らない場合はサーバーが 1 本に絞る |
| 追加インバウンドポート | サーバー側 **0**。クライアント側が 1 本開ける（開ける側は接続要求元を限定できる） |

##### 8.4.13.2 uaether 独自拡張（仕様が踏み込んでいない部分）

| 論点 | 決定 |
|---|---|
| **エンドポイント台帳** | Listen Endpoint の登録・有効/無効・期限を ConfigStore で管理。`uaether-cli reverse add/remove/list`。監査対象 |
| **二重認証** | ① 接続元ホストの許可リスト（`allowedHosts`）② クライアント証明書。**両方必要**。片方だけでは登録しない |
| **read-only 強制** | Listen Endpoint 単位で `readOnly="true"` を設定できる（遠隔サポート用）。この経路からの `Write` / `Call` は `BadUserAccessDenied` |
| **レート制限** | Endpoint 単位の Publish 頻度・MonitoredItem 数上限。外部システムが暴れても工場 LAN を守る |
| **可視性** | Web UI / `/metrics` に「確立中の Reverse セッション一覧（対向ホスト・確立時刻・状態）」を表示。**見えない inbound なし** |
| **監査** | `AuditOpenSecureChannelEvent` に `connectionDirection=Reverse` を付与（→ §8.4.7）。フォワードと区別できる |
| **タイムアウト** | 折り返し後の Ping / KeepAlive は通常と同じ。クライアント応答なしで SecureChannel を閉じ、再接続待ち |

##### 8.4.13.3 使い分けマトリクス

| 相手 | 接続方式 | 根拠 |
|---|---|---|
| 同一 LAN の SCADA / HMI | **フォワード**（通常接続） | 開通している。単純な方が障害点が減る |
| 別セグメントの MES / 工場情報系 | **Reverse Connect** | サーバー側は穴を開けない |
| FleetManager ↔ ゲートウェイ | **Pull / gRPC 双方向ストリーム**（→ §5.6.6）。UA Reverse は使わない | UpdateAgent の既存アウトバウンド経路を再利用でき、追加の穴が 0 |
| 遠隔サポート（ベンダー） | **Reverse Connect + `readOnly` + 期限付き** | 穴を開けず、書込みもさせず、期限で自動失効 |
| インターネット越しの外部 UA クライアント | **Reverse Connect**（ゲートウェイが外向き 443 を使う） | 上記と同趣旨 |

> **原則：接続は「守る側が要求を出す方向」に張る。**
> 工場 LAN の境界でインバウンドを増やす選択肢は、設計上常に最後にする。

---

### 8.5 外部システム連携（ノースバウンド）

§7 のドライバ層は設備から値を上げる**サウスバウンド**。本章は逆に、
uaether が収集した値を**外部システムへ下げる**経路を定義する。

#### 8.5.1 設計原則

1. **UA を常に残す**。ノースバウンドは UA の**補完**であり代替ではない。
   どのコネクタを切っても OPC UA クライアントは同等の値に到達できる
2. **宣言的設定**。ノード単位で「どこへ・どの形式で・いつ」を送るかを XML / UI で決める
   （→ §4.2.6）。コードを書かない
3. **at-least-once を既定**。工場データは「落とさない」ことを「重複しない」より優先する。
   受信側で冪等に扱えるよう `messageId` を必ず付ける
4. **バッファ優先**。外部システム停止時もローカル WAL に溜め、復旧後に流す。
   **溜めきれないときは新値優先で古い順に捨てる**（破棄件数を必ずメトリクス化）
5. **品質とタイムスタンプを失わない**。`Bad` 品質の値もそのまま送る
   （「読めなかった」こと自体が情報）。タイムスタンプは `SourceTimestamp` を保持
6. **秘密情報は設定ファイルに平文で置かない**（→ §9.4 の `SecretRef`）
7. **ライセンス制約を守る**（→ §7.0）。クライアントライブラリは MIT / Apache 2.0 / MPL 2.0 のみ

#### 8.5.2 コネクタ一覧

| コネクタ | 用途 | クライアントライブラリ | ライセンス | 優先度 |
|---|---|---|---|---|
| **OPC UA Client** | 上位 MES / SCADA への UA クライアント（二重公開） | OPCFoundation.NetStandard | MIT | **P1** |
| **MQTT** | IoT プラットフォーム、Edge → Cloud | MQTTnet | Apache 2.0 | **P1** |
| **HTTP / Webhook** | 汎用 REST、既存ワークフロー | `HttpClient`（標準） | 標準 | **P1** |
| **Kafka** | 大量ストリーム、データレイク | Confluent.Kafka | Apache 2.0 | **P2** |
| **AMQP / RabbitMQ** | 企業内 ESB | AMQPNetLite | MIT | **P2** |
| **NATS** | ライトウェイトなメッセージ基盤 | NATS.Net | Apache 2.0 | **P3** |
| **SignalR** | ブラウザ・Web ダッシュボードへの push | ASP.NET Core（標準） | MIT | **P1** |
| **InfluxDB Line Protocol** | 時系列 DB 直接書き込み | HTTP（標準） | — | **P2** |
| **PostgreSQL / TimescaleDB** | SQL・Timescale hypertable | Npgsql | PostgreSQL License（BSD 系） | **P2** |
| **OpenTelemetry** | トレーシング・メトリクスの外部収集 | OpenTelemetry .NET | Apache 2.0 | **P2** |
| **Syslog / LEEF** | SIEM・ログ集約 | 自社実装（RFC 5424） | 自社 | **P2** |
| **CSV / JSON ファイル出力** | USB メディア・共有フォルダ・バッチ | 自社実装 | 自社 | **P1** |
| **スクリプト** | 独自プロトコル・レガシー連携 | `Uaether.Scripting`（→ §8.4.12） | 自社 | **P2** |

> **PostgreSQL License** は BSD 系パーミッシブ。§7.0 の許容ライセンスに追加する
> （→ `LICENSE_POLICY.md` / `build/check-licenses.ps1` の `$Allowed`）。

#### 8.5.3 共通契約（`INorthboundConnector`）

```csharp
public interface INorthboundConnector
{
    string Id { get; }                                  // "mqtt-plant"
    Task ConnectAsync(CancellationToken ct);
    Task<PublishResult> PublishAsync(NorthboundMessage message, CancellationToken ct);
    Task FlushAsync(CancellationToken ct);              // WAL のフラッシュ
    ConnectorState State { get; }                       // Disconnected / Connecting / Ready / Degraded
    event Action<ConnectorState> StateChanged;
}

public sealed record NorthboundMessage
{
    public required string MessageId { get; init; }     // ULID。受信側の冪等処理に使う
    public required string ConnectorId { get; init; }
    public required string Topic { get; init; }
    public required NodeId NodeId { get; init; }
    public required object? Value { get; init; }
    public required StatusCode StatusCode { get; init; }
    public required DateTimeOffset SourceTimestamp { get; init; }
    public DateTimeOffset ServerTimestamp { get; init; }
    public string? RawValue { get; init; }              // KeepRaw="true" のとき生値
    public string? Unit { get; init; }
    public string? DeviceId { get; init; }
    public string? GatewayId { get; init; }
    public string? TransformVersion { get; init; }      // §4.6.7。遡って同一表示を再現可能に
}
```

**全コネクタ共通の挙動**

| 項目 | 内容 |
|---|---|
| **WAL** | 送信前にローカル SQLite WAL へ書き込む。プロセスクラッシュ後も未送信を復元 |
| **再送** | 指数バックオフ。上限回数は設定。超過分は**破棄**し `northbound_dropped_total` に計上 |
| **順序** | 同一 NodeId は順序保証。ノード間は保証しない（Kafka はキー = NodeId でパーティション固定） |
| **圧縮** | gzip を設定で有効化（HTTP / Kafka） |
| **バックプレッシャ** | 外部応答が遅い場合、送信キューが上限に達したら**収集は止めず**配信のみ捨てる |
| **可視性** | Web UI に「コネクタ状態・送信件数・滞留件数・破棄件数・最後の成功時刻」 |
| **テスト** | `uaether-cli northbound test <id> --node <id>` で 1 件送って応答を確認 |

#### 8.5.4 ノード単位の配信宣言

Variable に `<uaether:Publish>` を宣言する（→ §4.2.1）。
**Variable のみ有効**（`PUBLISH_ON_NON_VARIABLE`）。

```xml
<uaether:Node NodeId="ns=1;i=1002" BrowseName="1:Temp" NodeClass="Variable" ...>
  <uaether:Transform Direction="Inbound"> ... </uaether:Transform>

  <!-- 変換後の「意味の通る値」を送る。生値を送りたい場合は Raw を Field に入れる -->
  <uaether:Publish Connector="mqtt-plant" Topic="plant1/line01/temp"
                   Format="Json" Content="Full" Trigger="OnChange"
                   Batch="true" BatchMaxMs="500">
    <Field Source="BrowseName"      Name="tag" />
    <Field Source="Value"           Name="value" Format="F1" />
    <Field Source="Quality"         Name="quality" />
    <Field Source="SourceTimestamp" Name="ts" Format="yyyy-MM-ddTHH:mm:ss.fffZ" />
    <Field Source="Constant"        Name="unit" Value="°C" />
  </uaether:Publish>

  <!-- InfluxDB へは Line Protocol でそのまま -->
  <uaether:Publish Connector="influx-main" Format="LineProtocol" Trigger="OnChange" />
</uaether:Node>
```

| 属性 | 既定 | 意味 |
|---|---|---|
| `Connector` | （必須） | 配信先コネクタ ID。未定義 ID は検証エラー `CONNECTOR_NOT_FOUND` |
| `Topic` | ノードパス | MQTT topic / Kafka key / HTTP path。`{gateway}` `{line}` プレースホルダ可 |
| `Format` | `Json` | `Json` / `LineProtocol` / `Csv` / `Avro` / `Protobuf` / `Raw` |
| `Content` | `ValueQuality` | `Value` のみ / 品質込み / NodeId・単位込み |
| `Trigger` | `OnChange` | `OnChange`（Deadband 適用後）/ `Periodic` / `OnEvent` |
| `IntervalMs` | — | `Periodic` の周期 |
| `Batch` | `false` | 複数ノードを 1 メッセージにまとめる |
| `BatchMaxCount` / `BatchMaxMs` | 100 / 1000 | バッチの上限 |
| `Enabled` | `true` | 無効化しても宣言は残す（設定比較で差分が見える） |

**`<Field>` によるペイロード組み立て**：未宣言時は `Content` の既定形。
宣言すると**宣言順・宣言名のみ**で出力する。外部スキーマが厳しい相手にも合わせられる。
`Source` は `Value` / `Quality` / `SourceTimestamp` / `ServerTimestamp` / `NodeId` /
`BrowseName` / `DisplayName` / `DataType` / `Unit` / `DeviceId` / `GatewayId` / `Raw` / `Constant`。

#### 8.5.5 クライアント側が収集したデータの連携

Godot / Web クライアントが**ローカルで収集・加工したデータ**（手入力、検査結果、
カメラ撮影、携帯端末からの入力）も外部へ出せる。

| 経路 | 内容 |
|---|---|
| **サーバー経由（推奨）** | クライアントは gRPC で uaether に書き込み、**配信はサーバーが担う**。WAL・再送・監査が自動的に効く |
| **クライアント直配信** | オフライン作業（点検アプリ）用に、クライアント自身が `INorthboundConnector` を持てる。復旧後に**サーバーへ突き上げ**、重複は `MessageId` で吸収 |
| **エクスポート** | CSV / JSON / Excel のダウンロード。選択範囲・期間・言語（→ §12.7）を指定 |
| **印刷 / PDF** | 検査報告書を PDF で出力（フォント埋め込み、→ §12.7.6） |

> **原則：制御に関わる値は必ずサーバー経由。** クライアント直配信は
> 「記録の追加」に限定し、設備への書き込み経路にはしない。

#### 8.5.6 セキュリティと監査

| 項目 | 方針 |
|---|---|
| **権限** | 配信設定の変更は `NorthboundEdit` 権限（→ §9.2）。配信自体は設定済みで自動実行 |
| **TLS** | 全コネクタ TLS 必須（`mqtt://` `http://` は開発環境のみ、起動時警告） |
| **認証** | トークン・ユーザー名は `SecretRef`（→ §9.4）。設定エクスポートからは除外 |
| **マスキング** | ノード単位で `sensitive="true"` を設定すると配信ペイロードをマスク（個人情報・製品処方の扱い） |
| **監査** | 配信設定変更、コネクタの有効/無効、手動再送を監査ログへ（→ §9.3） |
| **ネットワーク** | 配信先は**アウトバウンドホワイトリスト**。未登録ホストへの接続を起動時設定で拒否 |
| **データ最小化** | 宣言されていないノードは配信しない。**既定で閉じる** |

---

## 9. セキュリティ・権限・監査

### 9.1 原則

- **書き込みは初期状態で無効**。設定で明示的に有効化する
- 実設備と仮想設備は UI・監査ログで明示的に区別する
- 画面表示中の古い値を根拠に無条件で操作しない（タイムアウト時は状態不明）
- uaether は安全装置・PLC インターロックの代替ではない。最終的な安全判定は設備側

### 9.2 権限モデル

```csharp
public sealed class Permission
{
    public string Id { get; init; }              // "operator.line01.start"
    public string DisplayName { get; init; }
    public PermissionType Type { get; init; }    // Read / Write / Call / ScriptEdit / DriverEdit /
                                                 // AddressSpaceEdit / NorthboundEdit /
                                                 // FileRead / FileWrite / Update / FleetAdmin / Admin
}
```

**権限型の意味**

| 型 | 意味 |
|---|---|
| `Read` | ノード値の読み取り |
| `Write` | ノード値の書き込み（→ §9.1 で既定無効） |
| `Call` | メソッド呼び出し（`Executable` / `UserExecutable` に反映） |
| `ScriptEdit` | **スクリプトの新規作成・変更・削除・適用**（→ §8.4.12）。`Call` とは別。現場の業務ロジック変更は実質的なプログラム変更であり、操作権限より厳格に管理する |
| `DriverEdit` | **スクリプトドライバの登録・更新・削除・設定変更**（→ §6.6）。`ScriptEdit` より高権限。任意のソケット通信を伴うため、設備ネットワークへの到達権を実質的に与える |
| `NorthboundEdit` | **外部システム連携設定（コネクタ・配信宣言）の作成・変更・削除**（→ §8.5）。配信自体は設定済みで自動実行されるため、`Write` とは別。外部へデータを出す経路を開く行為なので `Admin` に準ずる扱い |
| `AddressSpaceEdit` | **そのゲートウェイのアドレス空間編集**（→ §5.6.3）。`Admin` とは別で、現場技術者に付与できる。Fleet Manager 経由でも直接でも同じ権限で判定し、**ゲートウェイ側で再検証**する（Fleet Manager 側の RBAC だけ当てにしない） |
| `FleetAdmin` | **複数ゲートウェイの登録・更新指示・一括設定配布・死活抑制**（→ §5.6.9）。単台の `Admin` より高権限（全工場への到達権）。**グループ単位の委譲**を表現できる |
| `FileRead` / `FileWrite` | FileNode 転送（→ §8.4.8） |
| `Update` | OTA 適用（→ §8.4.9） |
| `Admin` | ユーザー・権限・設定の管理 |

> **重要**：スクリプト実行時、`ua.write` は**呼び出し元の `Write` 権限**で判定する。
> `Call` 権限だけではスクリプト内の書き込みは許可されない（権限昇格を防ぐ、→ §8.4.12.3）。
> 同様に `ua.callDevice` は下位ノードの `Call` 権限が必要。

public interface IAuthorizationService
{
    Task<bool> CheckAsync(ClaimsPrincipal user, string permissionId, CancellationToken ct);
    Task<IReadOnlyList<string>> GetPermissionsAsync(ClaimsPrincipal user);
}
```

### 9.3 監査ログ

監査ログは **OPC UA Audit イベントとして生成**し、UA クライアントとクライアント UI の
両方から同一のストアをクエリできる（→ §8.4.7）。

| 項目 | 内容 |
|---|---|
| 日時 | UTC タイムスタンプ |
| ユーザー | 認証 ID |
| 操作種別 | Read / Write / Call / ConfigChange / Connect / Disconnect / Subscribe / FileTransfer / Update |
| 対象 | NodeId / DeviceId |
| 値 | 書き込み値（OldValue / NewValue、マスキング可） |
| 結果 | Success / Failure + StatusCode |
| 実設備/仮想 | 区別フラグ |
| 元情報 | IP / セッション ID / SecurityPolicy |
| 完全性 | ハッシュチェーン（設定で有効化） |

### 9.4 秘密情報の扱い

- 接続パスワード、証明書秘密キーは `SecretRef` を経由し、OS の保護領域
  （DPAPI / libsecret / KWallet）または TPM・HSM に保存。画面には再表示しない
- 復号不可時はドライバ接続を Fail-fast し、**平文フォールバックは行わない**
- 設定エクスポート時は秘密情報を除外するか、パスフレーズで暗号化する
- 鍵ローテーション：有効期限・更新日をクライアント / Web UI に表示し、期限前に警告イベント生成

### 9.5 証明書ライフサイクル

| 項目 | 方針 |
|---|---|
| 検証 | 有効期限、鍵長（RSA 2048 以上）、署名チェーン、`ApplicationUri`、用途 SID |
| 失効 | **CRL ダウンロード / OCSP 検証**。取得不可時の挙動（厳格 / 猶予）を設定で選択 |
| 信頼リスト | `TrustList` の追加・削除は監査対象。承認キューで管理 |
| 自己署名 | 開発環境限定。運用では CA 発行または内部 CA を推奨 |
| ローテーション | サーバー証明書の更新手順と、接続中クライアントへの影響を定義 |
| 保管 | 秘密キーは TPM / HSM オプション（`SecretProvider.Tpm` / `.Hsm`） |

### 9.6 4 目原則（二重承認）

危険な操作は設定で二重承認を必須にできる。

| 対象 | 例 |
|---|---|
| 実設備への書き込み・メソッド呼び出し | `operator.line01.start` |
| 設定の適用・ロールバック | アドレス空間、接続設定 |
| 証明書の信頼追加 | 未知のクライアント証明書 |
| 更新の適用 | OTA の本番適用 |

実装：承認待ちキュー（`IPendingApprovalStore`）。提案者と承認者は**同一ユーザー不可**。
両者の ID・時刻・コメントを監査に残す。Godot クライアントと Web UI の両方に承認キューを表示。

### 9.7 規制対応（21 CFR Part 11 / IWA-10）

食品・医薬・医療機器の工場では、監査の非改ざん性と電子記録要件が**契約上の必須要件**
になり得るため、設計要件として組み込む。

| 要求 | uaether の対応 |
|---|---|
| 電子署名（Part 11 §11.50） | 監査レコードにユーザー認証済み署名を付与。ハッシュチェーンで改ざん検知 |
| 記録の改ざん防止（§11.10(e)） | 監査 DB は追記のみ。削除・更新は禁止し、アーカイブ時のみ署名付き封印 |
| 監査証跡の完全性（§11.10(e)） | 全書き込み・設定変更・ログインを記録。OldValue / NewValue を必須 |
| 一意なユーザー ID（§11.10(c)） | 匿名アクセスを書き込み系で禁止。共有アカウントを警告 |
| アクセス制御（§11.10(a)） | RBAC + セッションタイムアウト + 失敗ロックアウト |
| 操作訓練・手順（§11.10） | 操作時に手順 ID を記録（任意フィールド） |
| データの可読性・永続性（§11.10(b)(d)） | CSV / PDF エクスポート、保持期間ポリシー、バックアップ |
| IWA-10（ISA-95 / ISA-88 監査） | 監査に `ProductContext`（ロット・製品 ID）を添える拡張 |

**設定で無効化できない項目**：書き込み監査、設定変更監査、ログイン監査。
これらを無効にする設定は存在しない（監査の自己破壊を防ぐ）。

### 9.8 Web UI 認証とセッション管理

Web 管理コンソール（§12.3）は gRPC/REST クライアントと**ユーザーストア・RBAC（§9.2）を共有**するが、
トランスポートが HTTP のためセッション機構を独自に持つ。

| 項目 | 方針 |
| --- | --- |
| パスワード保存 | bcrypt（§8.4.6 のユーザー認証と同一ストア）。共有アカウントは警告（§9.7） |
| ログイン | ユーザー名 / パスワード。失敗時は原因を曖昧にする（ユーザー存在有無を漏らさない）。失敗 N 回でロックアウト（§9.7 アクセス制御） |
| セッション | Cookie ベース（`HttpOnly` / `Secure` / `SameSite`）。SignalR ハブも同一 Cookie。タイムアウト + 同時セッション数制限（§8.4.6 と同一方針） |
| トランスポート | HTTP→HTTPS リダイレクト + HSTS。自己署名証明書の初回アクセスはトラストリスト承認に導く（§9.5） |
| ログアウト | UI の明示ボタン。セッション破棄を監査に記録 |
| ログイン系証跡 | Login / Logout / LoginFailed / SessionTimeout を必ず記録（無効化不可、§9.7） |
| 初期セットアップ | ユーザー 0 名の起動時は初回管理者作成画面へリダイレクト、または CLI `uaether-cli user add` |
| 認可 | UI はロール別に表示制御するが**ゲートウェイ側で再検証**（多層防御、§5.6.3）。REST / SignalR ハンドラごとに `IAuthorizationService` を適用 |

> UI 要求の全量は `docs/UIUX.md` §3（AU1〜AU7）。

---

## 10. 設定管理（ConfigStore）

### 10.1 永続化

| 設定 | 保存形式 |
|---|---|
| 設備接続設定 | JSON（`config/devices.json`） |
| アドレス空間 | XML（`config/addressspace.xml`） |
| ユーザー・権限 | SQLite |
| 監査ログ | SQLite（ローテーション・ハッシュチェーン） |
| ヒストリカルデータ | `IHistoryStore`：内蔵 SQLite（既定）/ TimescaleDB / InfluxDB |
| ヒストリカルイベント | SQLite（既定保持期間 1 年） |
| ドライバ設定スキーマ | JSON Schema（ドライバ同梱） |

### 10.2 バージョン管理

- 設定変更ごとにスナップショットを作成（`config/history/`）
- 変更履歴の閲覧・比較・ロールバックをクライアントから実行可能
- 適用前に検証（スキーマ + 参照整合性 + ドライバ設定互換）

### 10.3 クライアントからの設定編集

すべての設定はクライアント（Godot / Web UI）の Config UI から編集可能。

```
設定 UI
├── 接続管理
│   ├── デバイス一覧（状態表示・接続/切断）
│   ├── デバイス追加（プロトコル選択 → 動的フォーム）
│   └── 証明書・認証情報管理
├── アドレス空間
│   ├── ツリー編集（§5）
│   ├── XML インポート / エクスポート
│   └── ドライバ割当
├── OPC UA サーバー設定
│   ├── エンドポイント（ポート、ホスト名）
│   ├── セキュリティポリシー
│   ├── 公開ノード・アクセス権
│   └── 証明書承認キュー
├── ユーザー・権限
├── イベント履歴（EventFilter 条件で検索）
├── トレンド／履歴（ReadRaw / ReadProcessed）
├── 監査ログ閲覧（UA AuditServer と同一結果）
├── 承認キュー（4 目原則）
├── バックアップ／リストア
└── 更新管理（チャネル・適用履歴・ロールバック）
```

### 10.4 バックアップ / リストア / 災害復旧

設定・監査・履歴を**整合性の取れた形で 1 ファイルに固める**。

```csharp
public interface IBackupService
{
    Task<BackupManifest> CreateAsync(BackupScope scope, string target, CancellationToken ct);
    Task<BackupManifest[]> ListAsync(CancellationToken ct);
    Task RestoreAsync(string backupId, RestoreOptions options, CancellationToken ct);
    Task<ValidationResult> VerifyAsync(string backupId, CancellationToken ct);
}
```

| 項目 | 方針 |
|---|---|
| 内容 | 設定一式 + アドレス空間 + ユーザー/権限 + 監査 + 履歴 + 証明書公開鍵（秘密鍵は別保管） |
| 整合性 | SQLite の `BEGIN BACKUP` / Online Backup API でスナップショット。書き込み途中でも破損しない |
| 形式 | 圧縮 tar + マニフェスト（SHA-256、Ed25519 署名） |
| 保存先 | ローカル + ネットワーク先（SMB / S3 / MinIO）。二重化 |
| スケジューラ | 設定変更時（自動）+ 定期（既定 1 日）。保持世代数設定 |
| リストア | 検証 → ストップ → リストア → self-check → 起動。部分リストア（設定のみ）対応 |
| 検証 | 定期リストアテスト（DR リハーサル）をジョブとして実行し、結果をイベント化 |
| 秘密情報 | 既定で除外。含める場合はパスフレーズ暗号化 + 4 目承認 |

---

## 11. 仮想設備シミュレータ

- `Uaether.Drivers.Virtual` として実装（`IReadableDriver` / `IWritableDriver` / `ICallableDriver`）
- 設定で挙動を定義：定数、ランダム、正弦波、シグナルジェネレータ、スクリプト
- **スクリプトは §8.4.12 のエンジン・`ua` API・サンドボックスを共有する**。
  仮想設備で検証した手順を、実設備のメソッド内装へそのまま移植できる
- 実設備と同じインターフェースのため、上層コードは区別不要
- デジタルツインの動作検証・UI 開発・デモに使用

```json
{
  "deviceId": "virtual-pump-001",
  "protocol": "Virtual",
  "signals": [
    { "name": "Flow", "type": "Sine", "amplitude": 50, "period": 10, "unit": "L/min" },
    { "name": "Temp", "type": "RandomWalk", "min": 20, "max": 80, "step": 0.5 }
  ]
}
```

---

## 12. 運用・診断基盤

uaether は工場サーバーとして常駐するため、「動いているが値が古い」を検知する手段と、
Godot クライアント（デスクトップ）が届かない環境での管理手段を持つ。

### 12.1 サーバー診断（ServerStatus / Diagnostics）

**OPC UA 標準ノードとして公開**（外部監視システムから直接参照可能）

```
Server（ServerType）
 ├── ServerStatus   （StartTime / CurrentTime / Status / BuildInfo / ServerState）
 ├── ServerDiagnostics
 │    ├── Sessions（CurrentCount / MaxCount / SecurityDiagnostics）
 │    ├── Subscriptions（CurrentCount / DisabledCount）
 │    ├── MonitoredItems（CurrentCount / SamplingInterval）
 │    ├── PublishDiagnostics（LastPublishLatency / SlowPublishCount）
 │    └── ServerDiagnosticsSummary（ClientConnectionCount / RejectedConnectionCount）
 ├── SelfDiagnostics（uaether 拡張）
 │    ├── MemoryWorkingSet / CpuUsage / ThreadCount
 │    ├── HistoryStoreSize / AuditStoreSize / DiskFreeBytes
 │    ├── DeviceConnectionSummary（Online / Offline / Degraded）
 │    └── BusThroughput（バス使用率・エラー率）
 └── ServerCapabilities（Discovery / History / FileTransfer の対応フラグ）
```

**HTTP エンドポイント**（Kubernetes / Prometheus / Zabbix 連携用）

| パス | 内容 |
|---|---|
| `GET /healthz` | liveness。プロセス生存のみ |
| `GET /readyz` | readiness。設定読み込み完了 + 少なくとも 1 設備接続 |
| `GET /metrics` | Prometheus 形式（`uaether_device_online`、`uaether_publish_latency_seconds`、`uaether_monitored_items` 等） |

**リソース保護（Backpressure）**

| 水位 | 挙動 |
|---|---|
| 警告（既定 75%） | イベント生成。Sampling 間隔を 1.5 倍に間引き |
| 危険（既定 90%） | 新規 Subscription / MonitoredItem を `Bad_ServerLimitExceeded` で拒否 |
| 回復 | 水位低下で自動解除。解除もイベント化 |

### 12.2 時刻同期とタイムスタンプ

履歴・監査・イベントの正しさは時刻に依存する。

- **保存はすべて UTC**。表示はローカルタイムゾーン（Godot / Web で変換）
- NTP 同期を推奨し、**ズレ検知**：閾値（既定 500 ms）超過で `uaether:TimeSyncErrorType` イベント
- PTP（IEEE 1588）対応はオプション（設備と厳密な同期が必要な場合）
- ドライバ側の**デバイス時刻とサーバー時刻の差分**を保持し、履歴に `SourceTimestamp` と
  `ServerTimestamp` の両方を記録（設備側の時計ズレを追跡可能にする）
- 夏時間・閏秒の扱いをドキュメント化

### 12.3 Web 管理コンソール（headless 対応）

Linux サーバー単体で起動・障害対応できるようにする。

- **組み込み Web UI**（REST + 簡易 SPA）：状態ダッシュボード、ログ、設定編集、
  証明書承認、4 目承認キュー、更新適用、バックアップ
- **運用・診断ビュー**（→ §12.1 / §12.2）：Sessions / Subscriptions / MonitoredItems、
  Publish レイテンシ、CPU・メモリ・ディスク、Backpressure 水位、デバイス Online/Offline/Degraded、
  バス使用率、時刻同期オフセット
- **イベント履歴・トレンド**（→ §8.4.3〜§8.4.5）：UA Event タイムラインとフィルタ、
  EventId ドリルダウン、履歴トレンド（ReadRaw / ReadProcessed）
- **ノースバウンド / 接続**（→ §8.5 / §8.4.13）：コネクタ状態（送信・滞留・破棄）、
  テスト送信・WAL リプレイ、Reverse Connect の Listen Endpoint 管理
- **スクリプト編集**（→ §8.4.12 / §6.6）：メソッド内装・スクリプトドライバ
  （編集は `ScriptEdit` 権限、§9.2）
- **HTTPS 強制**（HTTP→HTTPS + HSTS。セッション Cookie 方針は §9.8）
- Godot クライアントと**同一の gRPC/REST API** を使用し、機能の正本を分けない
- 監査ログの閲覧も可能（Godot が無い環境での一次対応）
- **REST / gRPC による IaC 対応**：Ansible / Terraform で設定を配れる
  （`uaether-cli apply -f config/` と同じ経路）

> UI 機能要求の全量・優先度・Phase 分割は `docs/UIUX.md`（ID: B/G/AU/AC/D/V/A/O/N/S/AI）。

### 12.4 CLI（`uaether-cli`）

| コマンド | 内容 |
|---|---|
| `status` | サーバー状態、設備一覧、診断サマリ |
| `apply -f <dir>` | 設定適用（検証 → スナップショット → 適用） |
| `validate` | 設定・XML の検証のみ |
| `backup` / `restore` | §10.4 |
| `diagnostics dump` | 診断情報・ログの収集（サポート用 1 ファイル） |
| `update check` / `apply` | OTA の確認と適用 |
| `cert trust <thumbprint>` | 証明書承認 |
| `driver new / run / debug / frames / test` | スクリプトドライバの開発支援（→ §6.6.6） |
| `mock --protocol <name>` | 疑似設備の起動（実機なし検証） |
| `bus stats --bus <id>` | シリアルバス使用率・エラー率（→ §6.5） |
| `bench ...` | 非機能目標の測定（→ §13.1） |
| `fleet list` / `status` | ゲートウェイ台帳と死活一覧（→ §5.6） |
| `fleet apply -f <dir>` | 台帳・設定テンプレートの適用（IaC） |
| `fleet diff --a <gw> --b <gw>` | 2 台間の構造化設定比較 |
| `fleet update plan / start / pause / abort` | ロールアウト計画の作成と制御 |
| `fleet rollback <gw>` | 1 台を前回バージョンへ戻す |
| `device list` / `find <query>` | 設備台帳の一覧・横断検索（→ §5.6.4）。`--gateway`、`--serial`、`--tag` で絞込 |
| `device link --id <d> --gateway <gw>` | 設備とゲートウェイの紐づけ（移動は移管として記録） |
| `device impact <nodeId>` | その NodeId に影響する設備・ゲートウェイ・下流購読者の逆引き |
| `device sync [--dry-run]` | ドライバから自動収集属性の再収集と差分表示 |
| `space edit --gateway <gw> -f <xml>` | アドレス空間のドラフト作成 → 検証 → 適用（→ §5.6.3）。`--draft-only` で適用しない |
| `space conflicts` | 未解決の編集競合一覧 |
| `space merge --base --ours --theirs` | 3 カラムマージの非対話実行（CI・スクリプト用） |
| `space export --format nodeset2` | **NodeSet2 のみ**にエクスポート（→ §4.1.2。糖衣への書き出しはしない） |
| `companion list` | 同梱・読み込み済みのコンパニオンモデルと版（→ §4.7） |
| `companion fetch <spec> [--version <v>]` | 取得元から NodeSet2 をダウンロードし SHA-256 検証 |
| `companion load <spec>` | NodeSet2 を**NodeId を変えずに**読み込み、名前空間台帳へ登録 |
| `companion instantiate <spec> --object <type> --name <n>` | モデル（ObjectType）から実設備インスタンスを生成 |
| `companion diff <spec> --a <v1> --b <v2>` | コンパニオン版間のノード差分 |
| `northbound list` / `status` | コネクタ一覧と状態（送信件数・滞留・破棄・最後の成功時刻） |
| `northbound test <id> --node <id>` | 1 件実際に送って応答を確認（本番配信経路の疎通確認） |
| `northbound replay --since <t> [--node <id>]` | WAL から未送信／期間指定データを再送 |
| `northbound drop <id>` | 滞留メッセージの破棄（破棄件数を監査） |
| `reverse add / remove / list` | Reverse Connect の Listen Endpoint 台帳管理（→ §8.4.13）。`--read-only`、`--expires` 対応 |
| `reverse sessions` | 確立中の Reverse セッション一覧（対向ホスト・確立時刻） |

SSH のみの環境でも運用可能にする。

### 12.5 HMI / クライアント運用要件

| 項目 | 内容 |
|---|---|
| ローカライズ | 多言語対応（→ §12.7）。UA の `LocalizedText` と連動し、ノード名も多言語 |
| フォント | Noto Sans CJK/JP 同梱。スケーリング、高 DPI |
| 入力 | マウス / タッチ / キーボードレス（工場 HMI）。Godot Input Map で統一 |
| 表示モード | kiosk / フルスクリーン / マルチモニター / 大屏 HMI |
| バージョン互換 | クライアント ↔ サーバーの互換マトリクス。旧クライアントは拒否または警告 |
| レポート | PDF / CSV 出力、定期レポートのスケジューラ（日次・週次） |
| ライセンス認証 | オフライン環境向けライセンスファイル。機能制限モード（読取のみ等） |

### 12.6 冗長構成（オプション）

- OPC UA **Redundant Server**（`ServerRedundancyType`）：マスター / スタンバイ
- クライアント側フェイルオーバー（`RedundantServerSet`）
- 設定・監査のレプリケーション（SQLite の WAL レプリケーションまたは外部 DB）
- 設備接続の二重化はプロトコル依存（Modbus は二重 NIC、EtherNet/IP は CIP シンクロナイザ）

### 12.7 多言語対応（i18n / l10n）

工場システムは**設置国の言語で使われなければ価値を持たない**。日英に留めず、
製造業の集積地の言語を**製品出荷時に同梱**する。翻訳は後付けのオマケではなく、
UI 設計の初期制約として扱う。

#### 12.7.1 対象言語

**Tier 1（出荷時に同梱。CI で全言語ビルドを検証）**

| コード | 言語 | 文字体系 | 方向 | 主な設置地 |
|---|---|---|---|---|
| `ja-JP` | 日本語 | 漢字 / ひらがな / カタカナ | LTR | 日本 |
| `en-US` | 英語 | ラテン | LTR | 米国・国際標準・**フォールバック言語** |
| `zh-CN` | 簡体字中国語 | ハンシ | LTR | 中国 |
| `zh-TW` | 繁体字中国語 | ハンツ | LTR | 台湾 |
| `ko-KR` | 韓国語 | ハングル | LTR | 韓国 |
| `de-DE` | ドイツ語 | ラテン + 変音 | LTR | ドイツ |
| `fr-FR` | フランス語 | ラテン + アクセント | LTR | フランス |
| `es-ES` | スペイン語 | ラテン + ñ | LTR | スペイン・メキシコ |
| `es-MX` | スペイン語（メキシコ） | 同上 | LTR | メキシコ |
| `it-IT` | イタリア語 | ラテン | LTR | イタリア |
| `pt-BR` | ポルトガル語（ブラジル） | ラテン + セーダ | LTR | ブラジル |
| `ru-RU` | ロシア語 | キリル | LTR | ロシア・CIS |
| `tr-TR` | トルコ語 | ラテン + 点付き | LTR | トルコ |
| `id-ID` | インドネシア語 | ラテン | LTR | インドネシア |
| `vi-VN` | ベトナム語 | ラテン + 多段アクセント | LTR | ベトナム |
| `th-TH` | タイ語 | タイ文字（**母音上下・声調**） | LTR | タイ |
| `hi-IN` | ヒンディー語 | デーヴァーナーガリー | LTR | インド |
| `ar-SA` | アラビア語 | アラビア文字（**連結**） | **RTL** | サウジ・UAE・中東 |

**Tier 2（リソース同梱、翻訳品質は継続改善）**

`pl-PL` `cs-CZ` `nl-NL` `sv-SE` `da-DK` `fi-FI` `nb-NO` `uk-UA` `ro-RO` `hu-HU`
`el-GR` `he-IL`（RTL）`ms-MY` `fa-IR`（RTL）

> **フォールバック鎖**：`请求言語 → 同言語群（例 `es-MX`→`es-ES`）→ `en-US` → キー文字列`。
> **空文字や「???」を表示しない**。未翻訳はキーをそのまま出す（現場で気づけるため）。

#### 12.7.2 アーキテクチャの原則

| 原則 | 内容 |
|---|---|
| **文字列をコードに書かない** | 全 UI 文字列はキー参照。日本語リテラルをハードコードしない（CI の lint で検知） |
| **単数形／複数形を構造化** | `{count, plural, one {...} other {...}}` の ICU MessageFormat。言語ごとに複数形規則が違う（ロシア語・ポーランド語は 3 形、日本語は 1 形） |
| **連結で文を作らない** | `"設定" + name + "を適用"` は語順が言語ごとに崩れる。**プレースホルダ付きの完全文**で定義 |
| **フォーマットは ICU に委譲** | 数値・日付・通貨・パーセンテージは自前書式化を禁止し `CultureInfo` / `Intl` を使う |
| **論理 ID は翻訳しない** | `DeviceId`、`NodeId`、`BrowseName`、監査イベント種別、ログのキーは**常に原文**。表示名のみ翻訳 |
| **実行時切替** | サーバー・クライアントとも**再起動なしで言語切替**。全画面が再描画される |
| **言語はユーザー単位** | セッション単位。同一サーバーを複数言語のユーザーが同時利用可 |

#### 12.7.3 リソース形式

```
resources/l10n/
├── uaether.<culture>.json      # UI 文字列（キー → 翻訳）
├── errors.<culture>.json       # エラーメッセージ（§5.3.1 の UaetherError と対応）
├── nodes.<culture>.json        # ノード名翻訳（SymbolicName → LocalizedText.Text）
├── units.<culture>.json        # 単位名（°C, mm/s, kg/h ...）
└── _meta.json                  # 言語一覧・翻訳進捗・フォント設定
```

```json
// resources/l10n/errors.ja-JP.json
{
  "error.device_disconnected": "設備 {deviceId} が切断されています",
  "error.requires_approval": "この操作は承認待ちです（4 目原則）",
  "error.tag_count": "{count, plural, one {タグ 1 件} other {タグ # 件}}",
  "error.date_range": "{from} ～ {to}"
}
```

| 項目 | 規則 |
|---|---|
| 形式 | JSON + **ICU MessageFormat**（選択・複数形・数値/日付書式） |
| ソース言語 | `en-US` を**正**とし、`ja-JP` を同等品として並走管理 |
| 交換形式 | 翻訳ベンダーとは **XLIFF 2.0** で入出力（業界標準。機械翻訳のプリフィル対応） |
| 生成 | リソースは CI で `en-US` のキー一覧と突合し、**欠落キーをレポート**（欠落はビルド警告、Tier 1 はエラー） |
| 圧縮 | クライアント配布時は使用言語のみ同梱可能（既定は全言語同梱。サイズ削減は設定） |

#### 12.7.4 OPC UA `LocalizedText` との統合

uaether は OPC UA サーバーとして**標準の言語機構**に準拠する。外部 UA クライアント
（Kepware、Ignition、TIA Portal 等）が言語を要求したとき、正しく応答できることが必須。

| 項目 | 実装 |
|---|---|
| `DisplayName` / `Description` | NodeSet2 に **`Locale` を持たせた配列**で全言語を記述。1 ノード 1 文字列にしない |
| `SupportedLocales` | サーバー変数を全対応言語で公開 |
| `AcceptLanguageList` | セッション作成時の優先言語リストを受け取り、`Read` / `Browse` / `TranslateBrowsePathsToNodeIds` の `LocalizedText` を**その順序で解決** |
| 解決規則 | 完全一致 → 言語一致（`es-MX`→`es-ES`）→ `en-US` → `Locale` 指定なしの値 |
| 既定言語 | セッションの `AcceptLanguageList` が空の場合はサーバー既定（設定、既定 `ja-JP`） |
| ノード名の補完 | NodeSet2 に無い言語は `nodes.<culture>.json`（`SymbolicName` 基準）で**実行時に補完**。NodeSet を書き換えない |
| NodeId 安定性 | **言語切替で NodeId は一切変わらない**（→ §4.1.3）。翻訳は表示層のみ |
| イベント | `Event` の `LocalizedText` フィールドも同じ解決規則に従う |

#### 12.7.5 ログ・監査・スクリプトの言語

**保存は原文、表示時に翻訳**。遡及翻訳による監査問題を防ぐ。

| 対象 | 方針 |
|---|---|
| 構造化ログ | **キー + 引数**で保存（`messageKey="error.device_disconnected"`, `args={deviceId:"plc-001"}`）。表示時に閲覧者の言語で再レンダリング。原文文字列も併記 |
| 監査ログ | **翻訳しない**。発生時のキー・引数・Locale を保存。レポート出力時のみ翻訳し、**翻訳した旨をレポートに明記** |
| スクリプトの `ua.log` | 文字列直書きを許容するが、**キー + 引数形式を推奨**（`ua.log.infoKey('recipe.timeout', { recipeId })`）。§8.4.12.3 |
| レポート（PDF/CSV） | 出力言語を選択可能。フォント埋め込み必須（→ §12.7.6） |
| 規制 | 21 CFR Part 11 は英語を要求するが、**設置国言語の併記**を推奨（IWA-10 / 各国労働安全法規） |

#### 12.7.6 フォントと文字整形

CJK・RTL・タイ文字は**フォント同梱と正しい整形**がないと表示が壊れる。

| 文字体系 | フォント | ライセンス |
|---|---|---|
| 漢字 / かな / ハングル | **Noto Sans CJK JP / SC / TC / KR** | **SIL OFL 1.1** |
| ラテン（変音・アクセント・多段） | **Noto Sans**（Latin Extended A/B/Vietnamese 含む） | SIL OFL 1.1 |
| キリル | Noto Sans | SIL OFL 1.1 |
| アラビア文字（**連結整形必須**） | **Noto Sans Arabic** | SIL OFL 1.1 |
| ヘブライ文字 | Noto Sans Hebrew | SIL OFL 1.1 |
| タイ文字（上下母音・声調） | **Noto Sans Thai** | SIL OFL 1.1 |
| デーヴァーナーガリー | **Noto Sans Devanagari** | SIL OFL 1.1 |

- **整形エンジン**：Godot は **HarfBuzz** を内蔵（RTL・連結・ligature 対応）。Web はブラウザの
  `Intl` / CSS `direction`。PDF 生成も HarfBuzz 経由で統一し、**3 経路で表示結果を一致させる**
- **フォールバック鎖**を `fontconfig` / Godot のフォント設定で定義し、欠字（□）を出さない
- **行高**：タイ語・ヒンディー語は標準行高で上下が切れる。**行高を文字体系別に設定可能**にする
- **PDF / CSV 出力**はフォントを埋め込み（設置現場にフォントが無い環境がある）
- **SIL OFL を §7.0 の許容ライセンスに追加**（アプリへの同梱・再配布は自由。
  フォント単体の再販売のみ不可。uaether の用途では問題なし）

#### 12.7.7 RTL（右から左）対応

`ar-SA` / `he-IL` / `fa-IR` は**レイアウト反転**が必要で、単なる文字列置換では済まない。

| 項目 | 方針 |
|---|---|
| レイアウト | Godot の `Layout Direction = RTL`、Web の `dir="rtl"`。**グリッド・メニュー・ツリーインデントを反転** |
| 混在テキスト | 数値・英字 ID・URL・アドレスは **LTR のまま埋め込む**（Unicode Bidi Control を使用）。`DB100.DBW4` が反転して表示される事故を防ぐ |
| アイコン | 矢印・再生・スライダーなど**方向を持つアイコンはミラー**する。ロゴ・警告はミラーしない |
| スクロール | 水平スクロールの開始位置・方向を RTL で検証 |
| 入力 | IME 入力（アラビア語キーボード・タイ語・日本語）の動作をテスト項目に含める |
| 数値 | **アラビア数字（٠١٢）ではなく西洋数字（012）を既定**（産業計測の慣行）。設定で切替可 |
| カレンダー | **グレゴリオ暦を既定**（Hijri はレポートオプションのみ） |

#### 12.7.8 翻訳ワークフロー

| ステップ | 内容 |
|---|---|
| 1. 抽出 | CI でキー一覧を抽出し、`en-US` の変更差分から翻訳対象を自動判定 |
| 2. プリフィル | 機械翻訳でドラフト生成（**Tier 2 の初期値**） |
| 3. 人間レビュー | **安全・操作に関する文字列は必ず人間が確認**（「非常停止」の誤訳は事故になる） |
| 4. 用語集 | `glossary.csv` を管理し、専門用語（非常停止、インターロック、アラーム、ヒステリシス等）の訳を統一 |
| 5. 統合 | XLIFF → JSON 変換、リソースへコミット |
| 6. 検証 | 欠落キー・未使用キー・パラメータ不一致（`{deviceId}` が消えた等）を CI で検知 |
| 7. 現場反馈 | UI 上の文字列を右クリック → 「翻訳を報告」でキーをコピーして報告できる |

#### 12.7.9 テスト

| 種類 | 内容 |
|---|---|
| **疑似ローカライズ** | 全キーを「`[!! 日本語原文 !!!]`」風に 30% 長量化して表示し、**文字切れ・レイアウト崩れを早期検出**（CI で自動） |
| 全言語ビルド | Tier 1 全言語でクライアントをビルドし、リソース欠落を失敗させる |
| 整形スナップショット | タイ語・アラビア語・ヒンディー語の表示をスナップショット比較 |
| RTL | `ar-SA` で全画面のレイアウト・入力・スクロールを検証 |
| フォールバック | 意図的に欠落させたキーがキー文字列として表示されること |
| 混在 bidi | `DB100.DBW4`、`ns=1;i=1001`、URL が RTL 画面で正しく表示されること |
| UA | `AcceptLanguageList` に対する `Browse` / `Read` の `LocalizedText` 解決結果を検証 |
| レポート | 各言語の PDF 生成で欠字がないこと（フォント埋め込み確認） |

#### 12.7.10 ライセンスへの影響

| 追加物 | ライセンス | §7.0 判定 |
|---|---|---|
| Noto Fonts（全言語） | **SIL OFL 1.1** | 許容（**§7.0 に追加**。アプリ同梱・再配布自由） |
| ICU データ | MIT / Unicode License | 許容 |
| HarfBuzz | MIT / OFL 混在 | 許容 |
| 翻訳テキスト（自社作成） | Apache 2.0 | 自社 |

> **Linux の ICU 注意**：.NET の `InvariantGlobalization=true` は文化データが無効化されるため、
> **uaether のビルドでは禁止**（多言語・多通貨が壊れる）。自己包含 publish で ICU を同梱する。

### 12.8 AI アシスタント（操作者相談）

現場オペレータ向けの画面内相談相手机能。**提案のみを行い、制御系操作を直接実行しない**。

| 項目 | 方針 |
| --- | --- |
| 機能 | ① 操作ハウツー（ナレッジベース RAG）② 障害診断（ノード品質・デバイス状態・監査ログをコンテキスト化）③ 設定生成（糖衣 XML スニペット） |
| 安全ガードレール | AI による直接の書込・適用・メソッド実行を禁止。生成 XML は**エディタへの挿入まで**で、通常の検証 → 楽観ロック → 適用フローを通過（§5.6.3）。実行は実行者自身の権限 + 確認フロー経由（§9.2） |
| コンテキスト | 現在のページ・選択ノード・デバイス状態を自動付与。`SecretRef` の値と設定で指定したプロセスデータは**プロンプトに含めない**（マスキング） |
| ナレッジベース | DESIGN.md、運用手順書、`uaether-sugar.xsd`。回答には出典リンクを必須とする（根拠なき案内禁止） |
| プロバイダ抽象 | クラウド API / ローカルモデル（Ollama 等）。エアギャップ環境はローカル既定。API キーは `SecretRef`（§9.4） |
| 外部送信 | ゲートウェイデータを外部 LLM API へ送るかは設定で**明示的に有効化**（既定は無効） |
| 監査 | セッション開始・質問・提案・採用/不採用を `uaether:AuditAiSessionEvent` として記録（AI 提案自体は電子署名対象外） |
| ライセンス | モデルと SDK（NuGet / npm）は §7.0 の検査対象。モデルの再配布条件は同梱前に確認 |

> UI 要求の全量は `docs/UIUX.md` §8（AI1〜AI6）。モデル選定・同梱範囲は未決（§16）。

---

## 13. 非機能要件

| 項目 | 目標 |
|---|---|
| 接続設備数 | 固定上限なし。100 設備で安定動作を初期目標、1000 設備を長期目標 |
| 更新遅延 | ドライバ samplingInterval + 100 ms 以内でクライアント表示 |
| 可用性 | 1 設備の障害が他設備・サーバー全体に波及しない |
| 再起動 | バックエンド再起動後も接続・設定を復元。NodeId は安定 |
| メモリ | ノード 10 万点で 2 GB 以内（初期目標） |
| Subscription | MonitoredItem 10 万点で Publish 遅延 500 ms 以内（初期目標） |
| 履歴 | ReadRaw 100 万件を ContinuationPoint で安定応答。Continuation 有効期限 15 分 |
| ファイル転送 | 単一ファイル 512 MB までチャンク転送可能（設定で変更可）。同時ハンドル数制限 |
| アップデート | 更新適用のダウンタイム 30 秒以内。self-check 失敗時は無条件に自動ロールバック |
| 時刻同期 | NTP で 500 ms 以内。ズレ超過は 1 秒以内にイベント化 |
| 診断 | `/healthz` `/readyz` `/metrics` の応答 100 ms 以内。UA ServerDiagnostics 更新 1 秒 |
| バックアップ | 設定 + 監査 + 履歴の整合スナップショット。リストア DR リハーサルを定期実行 |
| ロギング | 構造化ログ（Serilog）、レベル設定可 |
| ゲートウェイ管理 | FleetManager 1 台で **1000 ゲートウェイ**を監視（初期目標 100）。死活判定の誤検知率 月 0.1% 未満 |
| 管理チャネル | ゲートウェイ側の追加インバウンドポート **0**（Pull 既定）。死活情報の遅延 60 秒以内 |
| 配信 | 1000 ゲートウェイへの 100 MB 配信を BandwidthLimit 内で完了。canary 自動停止の検知 1 分以内 |
| 設備台帳 | 10 万設備の横断検索 ≤ 200 ms（ノード索引は SQLite FTS5 キャッシュ。値は索引しない） |
| ノード索引 | ノード 1000 万件で検索 ≤ 100 ms。インデックスは再構築可能（欠損時 `WatchChanges` から復元、→ §5.6.4） |
| 編集セッション | 同一ゲートウェイで同時編集セッション 50、競合検出は楽観ロック（`revision`）。ドラフト編集はゲートウェイオフラインでも成立（→ §5.6.3） |
| ノースバウンド | 10 万点/秒の配信を 4 コアで処理。外部システム停止時に **100 万件を WAL に滞留**可能。復旧後の再送は 5 分以内に追いつく。破棄時は必ずメトリクス化（→ §8.5） |
| リバース接続 | Listen Endpoint 100 件、確立セッション 500 件。切断からの再接続 60 秒以内（指数バックオフ）。サーバー側インバウンドポート **0**（→ §8.4.13） |
| コンパニオンモデル | 1 モデル 10 万ノードの NodeSet2 ロード ≤ 10 秒、追加メモリ ≤ 200 MB。**部分適用（使う Object 型のみインスタンス化）**が前提（→ §4.7.3） |

---

## 14. テスト戦略

| 種類 | 内容 |
|---|---|
| 単体テスト | アドレス空間パース、変換器、ドライバのパース・スケーリング |
| 統合テスト | Modbus TCP：模擬サーバー（Node.js / 自作）に対する読み書き |
| 統合テスト | OPC UA：uaether サーバー ↔ OPCFoundation クライアント |
| 統合テスト | Subscription / MonitoredItem：Deadband、Queue 溢れ、Transfer、Keep-alive |
| 統合テスト | Event：EventFilter の WhereClause / SelectClauses、Retain 配信 |
| 統合テスト | History：ReadRaw / ReadProcessed / ReadAtTime / ContinuationPoint / 削除 |
| 統合テスト | Audit：書き込み・設定変更後に AuditServer でクエリ、ハッシュチェーン検証 |
| セキュリティ | 証明書検証失敗、ポリシー不一致、無承認証明書の拒否 |
| 統合テスト | FileNode：Open/Read/Write/GetFileProperties、パス脱出（`..`）拒否、サイズ上限 |
| 障害注入テスト | 更新途中の電源断・ダウンロード中断・署名破損・self-check 失敗時のロールバック |
| 契約テスト | gRPC / REST API のリクエスト/レスポンス互換 |
| 負荷テスト | 設備数スケール、ノード数スケール、バス使用率、リソース保護の作動 |
| 診断 | `/healthz` `/readyz` `/metrics` の値と UA ServerDiagnostics の整合 |
| 時刻 | クロック skew 注入時のイベント生成、`SourceTimestamp` / `ServerTimestamp` の両立 |
| バックアップ | リストア整合性、バックアップ途中の書き込み、DR リハーサル |
| 規制 | 監査の追記のみ（更新・削除拒否）、4 目原則の同一ユーザー拒否、監査無効化設定の不存在 |
| HIL | 実 PLC を用いたハードウェア在環テスト（エミュレータで拾えない挙動の確認） |
| クライアント | Godot の UI 操作テスト（GdUnit4）、Web の E2E（Playwright）は Phase 2 以降 |
| **Method Call** | 単一 / 複数 Call、引数型解決、`UserExecutable` 権限、同一 Object 排他、タイムアウト、`AuditMethodCallEvent` の入出力記録 |
| **スクリプト** | `ua.read/write/callDevice/waitFor` の動作、無限ループ遮断（`LimitStatements`）、メモリ上限、タイムアウト、**`AllowClr=false` で .NET 型に到達できないこと**（エスケープテスト）、`ua.write` の RBAC 判定（`Call` 権限のみでは書き込み不可） |
| **スクリプト配布** | ホットリロード反映、旧バージョンへのロールバック、dry-run 検証、署名なしの本番拒否 |
| **i18n** | Tier 1 全言語ビルド、疑似ローカライズ（30% 長量化）で文字切れ検出、欠落キーのキー文字列表示、ICU 複数形（1/2/多数）、`AcceptLanguageList` に対する `LocalizedText` 解決 |
| **RTL** | `ar-SA` でレイアウト反転、`DB100.DBW4` 等の bidi 混在、方向アイコンのミラー、水平スクロール |
| **文字整形** | タイ語上下母音・声調、アラビア文字連結、デーヴァーナーガリーの表示スナップショット、PDF のフォント埋め込み・欠字なし |
| **データ変換** | パイプラインの宣言順実行、`Scale`/`Round`/`Clamp`/`Linear`/`BcdDecode`/`Swap` の数値往復、`Replace`(Regex)/`Map`/`RegexExtract` の文字列変換、`Clamp OnViolation=Quality` の品質伝播、変換失敗時の前回値保持、**Outbound 未宣言 Variable は書き込み不可**、read→in→out の往復整合テスト、`DriverMapping.Scale` と `<Transform><Scale>` 併記の拒否、**非 Variable への適用拒否**、ReDoS 上限、`InvariantCulture` 固定 |
| **変換の監査** | 変換定義変更の Old/New 記録、履歴レコードへの変換バージョン記録（遡って同一表示を再現できる） |
| **構造体・配列** | 構造体の構造体、構造体配列、多次元配列のエンコード/デコード往復、エンディアン・アライメント（`Packing`）、可変長配列の長さ解決、循環型の拒否、深さ/要素数のガードレール、部分読み失敗時の部分品質伝播 |
| **構造体モード C** | 親 Variant と子ノードの値一貫性、子ノード書き込みが 1 回の親書き込みに変換される（部分適用にならない）、配列長変化で既存要素の NodeId が不変 |
| **スクリプトドライバ** | `onConnect` 失敗時の自動再接続、フック例外が他設備に波及しないこと、`ctx.push` のプッシュ経路、`net.serial` の `IBus` 共有、`bytes.pack` のエンディアン、CRC 検証、フレームダンプ出力、モック設備に対する往復、メモリ上限での自動再起動 |
| **死活判定** | ネットワークフラップでの誤 Offline（ヒステリシス 3 回）、`StartTime` 変化による**再起動と通信断の区別**、Maintenance 中のアラーム抑制、L1 正常 / L2 失敗時の Degraded 遷移、全層復旧時の Online 復帰 |
| **Fleet（Pull）** | ゲートウェイ完全オフライン時の自律運転（設定・履歴・監査をローカルで継続）、再接続後の差分同期（オフライン中の更新を取りこまない）、重複配信の冪等性、Replay 保護（大量再接続時の同時接続制限） |
| **Fleet（Rollout）** | canary 失敗時の自動停止と残りの未配信、self-check 失敗時の自動ロールバック、ロールバック後のバージョン表示一致、保守ウィンドウ外の配信拒否、`Maintenance` 中のスキップ |
| **Fleet（設定）** | 設定ドリフト検出（ゲートウェイ側の手動変更）、上書き / 無視 / 承認 の各方針、競合時のマージ結果、設定適用失敗時の旧設定復帰 |
| **Fleet（セキュリティ）** | 相互証明書ピンニング失敗時の接続拒否、`FleetAdmin` 権限なしの操作拒否、read-only モードでの全書込み系拒否、署名なしマニフェスト拒否、Relay 経由でもゲートウェイの監査が保持されること |
| **アドレス空間編集** | 楽観ロックの競合検出（同一 `revision` の二重適用拒否）、3 カラムマージの結果、ドラフトのゲートウェイ側再検証（Fleet 側を通過してもゲートウェイで拒否される）、`AddressSpaceEdit` なしでの全書込み系拒否、オフライン中のドラフト編集と再接続後の適用、テンプレート適用の部分失敗時のロールバック、NodeId の再採番が起きないこと |
| **リバース接続** | サーバー側がクライアントの Listen Endpoint へ接続を張ること、折り返しソケット上で Session / Publish / Subscription が成立すること、`None` ポリシーの拒否、未承認証明書の拒否、`allowedHosts` 外ホストの拒否、`readOnly` エンドポイントからの `Write` / `Call` 拒否、Endpoint 消失時の再接続（指数バックオフ）、`AuditOpenSecureChannelEvent` の `connectionDirection=Reverse` |
| **ノースバウンド** | 変換後の値が配信されること（生値ではない）、`Bad` 品質の値がそのまま配信されること、外部システム停止時の WAL 滞留と復旧後の再送順序、滞留上限超過時の**古い順の破棄とメトリクス計上**、`MessageId` の一意性（受信側の冪等）、`<Field>` によるペイロード組み立て（宣言順・宣言名のみ）、`CONNECTOR_NOT_FOUND` / `PUBLISH_ON_NON_VARIABLE`、TLS 未設定の本番拒否、`sensitive="true"` のマスキング、未登録ホストへの接続拒否 |
| **NodeSet2 準拠** | エクスポートした NodeSet2 が OPC UA の XSD に対して妥当であること、糖衣インポート → NodeSet2 → 糖衣の往復で**情報が欠落しない**こと、uaether 固有の型が `urn:uaether:config` 以外に現れないこと、`ServerProfileArray` / `NamespaceUris` の列挙が実ロード状態と一致すること |
| **コンパニオンモデル** | 読み込み後に**NodeId・BrowseName・型が元ファイルと完全一致**すること（再採番が起きないこと）、名前空間 URI の原文保持、同一モデル複数版の併存、未読み込み依存型の拒否（`COMPANION_DEPENDENCY_MISSING`）、コンパニオンノード書き込みの拒否（`COMPANION_READ_ONLY`）、部分適用でメモリが爆発しないこと、`uaether:hasDriverMapping` の結線が変換・配信・3D に正しく効くこと |
| **設備台帳** | 自動収集属性と手動属性の衝突解決（自動優先、`manualOverride` のみ手動維持）、`gatewayId` 変更が移管履歴として記録されること、重複シリアル検出、未紐づけ設備の検出、`assetTag` による 3D シーン相関、ノード索引の破損時再構築（値が失われないこと） |

---

## 15. 実装ロードマップ

### Phase 0：足場づくり（完了）

開発を開始できる最小の骨格。**2026-12-19 完了**。

- [x] `uaether.slnx` とプロジェクト骨格（net10.0、15 プロジェクト、参照関係）
- [x] `Directory.Build.props`（TFM net10.0、`InvariantGlobalization=false` 固定、warnings-as-errors）
- [x] **ライセンスポリシー適用**：`LICENSE`（Apache 2.0 本文）、`LICENSE_POLICY.md`、
      `THIRD-PARTY-NOTICES.md`、`docs/FORKS.md`
- [x] CI のライセンス検査（`build/check-licenses.ps1` + `.github/workflows/ci.yml` の `license` ジョブ）
      ＋ `InvariantGlobalization=true` の検出
- [x] `schemas/uaether-sugar.xsd`（§4.2 / §4.5 構造体・配列 / §4.6 変換ステージ 35 種。
      当初名 `uaether-addressspace.xsd` → §4.1 の方針変更に伴い改名）
- [x] `schemas/samples/factory-basic.xml` ＋ XSD 検証テスト（`Category=Schema`、CI の `schema` ジョブ）
- [x] `schemas/uaether-scene.schema.json`、`schemas/update-manifest.schema.json`
- [x] `uaether/api.proto`（§5.3 全サービス + §5.3.1 エラーモデル。protoc で構文検証済み）
- [x] `build/godot-build.ps1` / `.sh`
- [x] `docs/PROTOCOLS.md`、`docs/ADDRESSSPACE.md`（XSD で表現できない制約の一覧）

**検証結果**：`dotnet build -c Release` 0 error / 0 warning、`dotnet test` 合格、
ライセンス検査 21 依存すべて合格。

### Phase 1：UaServer 基盤（最優先）

- [x] `uaether.sln` とプロジェクト骨格作成（Phase 0）
- [x] **ライセンスポリシー適用**：`LICENSE`、`LICENSE_POLICY.md`、CI の `license-checker`、
      `THIRD-PARTY-NOTICES.md` 自動生成（Phase 0）
- [x] **NodeSet2 を内部表現にする（→ §4.1）**：NodeSet2 のパース / ロード / エクスポート、
      `urn:uaether:config` の型宣言（`uaether-config.nodeset2.xml`）、
      糖衣記法 → NodeSet2 の正規化器（`uaether-sugar.xsd` 検証）（→ Issue #18）
- [x] **糖衣 ⇄ NodeSet2 の往復テスト**（情報欠落がないことを担保）（→ Issue #18）
- [x] `Uaether.AddressSpace`：モデル、参照整合性検証、`NodeIdMap`
- [x] **構造体型の基礎（→ §4.5）**：型定義、エンコード/デコード（`IBinaryLayout`）、
      エンディアン・アライメント、単一ノードモード（A）
- [x] **データ変換パイプライン（→ §4.6）**：宣言ステージ（数値・文字列・型・品質）、
      コンパイル済みデリゲートチェーン、品質伝播、失敗時前回値保持、非 Variable 拒否
- [x] `Uaether.Drivers.Abstractions`：DAL インターフェース
- [x] `Uaether.Drivers.Modbus`：Modbus TCP（検証用最初のドライバ）
- [x] `Uaether.Drivers.Virtual`：仮想設備
- [x] `Uaether.Server`：OPC UA サーバー（OPCFoundation.NetStandard）
- [x] `Uaether.Server`：Subscription / MonitoredItem（Deadband、Queue、Transfer）（→ Issue #20）
- [x] `Uaether.Server`：gRPC API（設定 CRUD・値ストリーム）（WatchProgress / UaetherError / Import NodeSet2・CSV 完了 → #9〜#11、Fleet Manager 本格実装は Phase 9 / #36）
- [x] 単体テスト・統合テスト（254 件 green。E2E 統合テスト → Issue #14、2026-12-24）

**完了条件:** Modbus TCP 模擬サーバーの値を読み、uaether OPC UA サーバーの
MonitoredItem を外部クライアントが購読し、値変更を受け取れる。

### Phase 2：クライアント UI（Godot 4 / .NET 9）

> **前提**：§5.5.4 の Godot PoC 合格条件を **Phase 2 着手前に満たす**。
> ライセンス起因のゲートは不要（Godot は MIT）。
>
> **編集のエントリポイントは Fleet Manager（→ §5.6.3）**。ここで作る編集コンポーネント
> （ツリー / 変換エディタ / インポート）は `Uaether.Client.Editing` に集約し、
> Fleet Manager と単独ゲートウェイ画面の**両方から同じものを使う**。
> 編集機能そのものは Phase 2 で作り、**一元化（セッション・競合・承認）は Phase 9** で載せる。

- [ ] **Godot PoC 実施**（glTF ロード、値連動 < 100 ms、Win/Linux CI ビルド、
      Vulkan → Compatibility フォールバック、C# メモリリーク、日本語表示）
- [ ] `ISceneHost` 抽象化（Godot / Babylon / Null の 3 実装）
- [ ] `uaether:scene.json` スキーマ定義と glTF 2.0 パイプライン
- [ ] Godot 4 プロジェクト作成（C# 統一）、gRPC クライアント
- [ ] `IPlatformServices` 実装（Windows / Linux）とビルドスクリプト
- [ ] Linux ビルド（Vulkan + OpenGL フォールバック）と検証マトリクス実施
- [ ] アドレス空間ツリー表示・ノード CRUD
- [ ] **構造体・配列ノードの編集 UI（→ §4.5.5）**：折り畳みツリー、配列の仮想化スクロール、
      フィールド展開モード（B/C）、JSON + フォーム両編集、部分読み失敗の品質表示
- [ ] **変換エディタ（→ §4.6.7）**：ステージ追加・ドラッグ並び替え・各段フォーム、
      **ライブプレビュー**（生値 → 各段の出力を段階表示）、任意入力のテスト機能
- [ ] ドライバ割当 UI（動的フォーム生成）
- [ ] XML インポート / エクスポート / 差分プレビュー
- [ ] CSV / Excel タグリストインポート（列マッピング UI）
- [ ] ライブプレビュー（値・品質・履歴スパークライン）
- [ ] Undo/Redo
- [ ] **多言語基盤（→ §12.7）**：リソース形式（ICU MessageFormat）、実行時言語切替、
      論理 ID 非翻訳、フォールバック鎖、Noto フォント同梱、疑似ローカライズ CI
- [ ] **RTL 対応**（`ar-SA`）：レイアウト反転、bidi 混在テキスト、方向アイコンのミラー
- [ ] **UA `SupportedLocales` / `AcceptLanguageList`** 対応（外部 UA クライアントの言語要求に応答）

### Phase 3：プロトコル拡充

- [ ] S7comm（Siemens）
- [ ] MC Protocol（Mitsubishi）
- [ ] FINS（Omron）
- [ ] EtherNet/IP（Rockwell）
- [ ] Modbus RTU + **`IBus` シリアルバス共有**（ラウンドロビン、タイムバジェット、スキャン除外）
- [ ] OPC UA Client ドライバ（下位サーバー集約）
- [ ] `IFileTransferDriver`（下位設備の FileNode 中継）
- [ ] バス使用率・エラー率のメトリクス化

### Phase 4：イベント・履歴・監査

- [ ] Event 型定義（DeviceAlarm / CommunicationError / StateChange / ConfigChange）
- [ ] EventFilter（WhereClause / SelectClauses）+ Retain キャッシュ
- [ ] `IHistoryStore`（内蔵 SQLite）+ ReadRaw / ReadProcessed / ReadAtTime
- [ ] ContinuationPoint、保持期間圧縮、履歴書き込み・削除
- [ ] ヒストリカルイベント永続化と `Events = true` クエリ
- [ ] Audit イベント生成 + `AuditServer` 経由のクエリ + ハッシュチェーン
- [ ] 証明書承認ワークフロー（クライアント承認キュー）
- [ ] FileNode（FileSystem / Open / Read / Write / GetFileProperties / Delete）
- [ ] ファイル操作の権限（FileRead / FileWrite）とパスホワイトリスト
- [ ] クライアント：イベント履歴 / 監査ログ / トレンドビュー / ファイルビュー

**コンパニオンモデル（→ §4.7）**
- [ ] コンパニオン NodeSet2 の読み込み（**NodeId・BrowseName・型を変えない**）
- [ ] 名前空間台帳への URI 原文登録、複数版の併存、`ServerProfileArray` / `NamespaceUris` への列挙
- [ ] 部分適用（使う Object 型のみインスタンス化）とガードレール
- [ ] `uaether:hasDriverMapping` によるコンパニオンノード ⇄ ドライバ設定の結線
- [ ] `uaether-cli companion list / fetch / load / instantiate / diff`
- [ ] 同梱対象の再配布条件確認と `_manifest.json`（SHA-256 検証）
- [ ] 初期同梱：PLCopen / CNC / PA-DIM（顧客業界に応じて調整、→ §16）

### Phase 5：デジタルツイン・操作（メソッド呼び出し）

- [ ] 3D シーンとノードの連動
- [ ] 状態マッピングによる色・アニメーション制御
- [ ] 権限・監査・操作確認
- [ ] **OPC UA `Call` サービス**（単一 / 複数、`Arguments` 宣言、`UserExecutable`）→ §8.4.11
- [ ] メソッド方式 A（ドライバ直写し・宣言のみ）
- [ ] メソッド方式 B（組込み `IMethodHandler`）
- [ ] メソッド同時実行制御（`MethodLock`）、タイムアウト、`AuditMethodCallEvent`
- [ ] クライアント操作 UI（確認ダイアログ、引数フォーム、実行結果表示）

### Phase 6：拡張（スクリプトによるメソッド内装）

- [ ] **スクリプトエンジン基盤**：Jint（既定）+ Lua オプション、同一 `ua` API（→ §8.4.12）
- [ ] **スクリプトドライバ（→ §6.6）**：宣言（YAML/XML）、ライフサイクルフック、
      `net.tcp/listen/udp/serial`、`bytes.pack/unpack`、CRC、`ctx.push`、フレームダンプ
- [ ] スクリプトドライバの自動再接続・例外隔離・メモリ上限での自動再起動
- [ ] `uaether-cli driver new / run / debug / frames / test`、`uaether-cli mock`
- [ ] Web コンソールのドライバ編集 UI（Monaco、即時反映、ログ・フレームビューア）
- [ ] C# プラグインへの移行パス検証（スクリプト → C# で XML 無変更）
- [ ] **変換の `<Script>` ステージ**（→ §4.6.5）：純関数制約、宣言より厳しい上限、
      宣言ステージで足りる場合は使わせない誘導
- [ ] サンドボックス（`AllowClr=false`、`LimitStatements`、`LimitMemory`、`TimeoutInterval`）とエスケープテスト
- [ ] `ua` API：`read` / `readAll` / `write` / `readDevice` / `writeDevice` / `callDevice` /
      `waitFor` / `sleep` / `abort` / `log` / `audit` / `raiseEvent` / `user` / `now` / `config`
- [ ] スクリプトの保存・履歴・ロールバック、静的解析 + dry-run 検証
- [ ] `ScriptEdit` 権限（→ §9.2）、スクリプト変更の監査、Ed25519 署名オプション
- [ ] ホットリロード（サーバー再起動不要）、`uaether-cli script test`（モック `ua` ハーネス）
- [ ] Tier 2 言語の翻訳統合、XLIFF 2.0 ワークフロー、用語集、翻訳進捗レポート
- [ ] メーカー独自 XML 変換器（対象メーカー確定後）
- [ ] 外部プラグイン SDK（`Uaether.Drivers.Plugin.Sdk`）公開 — CC-Link / PROFINET / FOCAS 等は**製品外**で提供
- [ ] Alarm & Condition（`ExcludedChildren`、シェルフ、シャットダウン）
- [ ] 外部時系列 DB（TimescaleDB / InfluxDB）
- [ ] 負荷検証・分散構成

### Phase 7：自動配信・アップデート（OTA）

- [x] リリースマニフェストスキーマ + CI での署名付きビルド（→ [RELEASE.md](RELEASE.md)。`build/sign-release.ps1` が
      SHA-256 と Ed25519 署名付き `update-manifest.json` を生成し、`release.yml` が MSI / AppImage / Docker を作る）
- [ ] `Uaether.Update` UpdateAgent（Windows サービス / systemd unit）
- [ ] ダウンロード（Resume・Range・社内ミラー対応）+ SHA-256 / Ed25519 検証
- [ ] A/B パーティションとスイッチオーバー、self-check、自動ロールバック
- [ ] ドライバプラグインの熱交換
- [ ] チャネル選択（stable / beta / lts）、保守ウィンドウ、適用承認 UI
- [ ] `uaether:AuditUpdateEvent` とクライアントの更新管理画面
- [ ] 更新失敗・電源断を想定した障害注入テスト

### Phase 8：運用基盤（サーバー診断・headless 管理・復旧）

Phase 1〜7 で機能は揃うが、工場サーバーとして**運用可能にする**ための層。
B1〜B5 に該当する機能をここにまとめる。

**自己診断（→ §12.1）**
- [ ] `ServerStatus` / `ServerDiagnostics` / `ServerCapabilities` ノード
- [ ] `SelfDiagnostics`（uaether 拡張）：メモリ、CPU、ディスク、設備状態サマリ、バス使用率
- [ ] `/healthz` / `/readyz` / `/metrics`（Prometheus 形式）
- [ ] リソース保護（Backpressure）：水位に応じた Sampling 間引きと新規購読拒否

**時刻同期（→ §12.2）**
- [ ] NTP ズレ検知と `uaether:TimeSyncErrorType` イベント
- [ ] `SourceTimestamp` / `ServerTimestamp` の二重記録
- [ ] UTC 保存・ローカル表示の徹底（監査・履歴・イベント）

**headless 管理（→ §12.3 / §12.4）**
- [ ] 組み込み Web 管理コンソール（状態ダッシュボード、ログ、設定、承認キュー）
- [ ] REST / gRPC の IaC 対応（Ansible 等から設定適用）
- [ ] `uaether-cli`（status / apply / validate / backup / restore / diagnostics / update / cert）

**バックアップ・復旧（→ §10.4）**
- [ ] `IBackupService`：整合スナップショット（SQLite Online Backup API）
- [ ] 署名付きバックアップアーカイブ + 外部保存先（SMB / S3 / MinIO）
- [ ] スケジューラ、世代管理、部分リストア
- [ ] DR リハーサルジョブ（定期リストアテスト + 結果イベント化）

**規制対応（→ §9.7）**
- [ ] 監査 DB の追記のみ強制（更新・削除拒否）
- [ ] 監査レコードへの電子署名 + ハッシュチェーン（既定有効）
- [ ] 4 目原則（二重承認）：書き込み・設定適用・証明書信頼・更新適用
- [ ] 匿名アクセスの書き込み系禁止、失敗ロックアウト、セッションタイムアウト
- [ ] 監査無効化設定の不存在（自己破壊防止）をテストで担保
- [ ] `ProductContext`（ロット・製品 ID）拡張（IWA-10 相当）

**HMI 運用（→ §12.5）**
- [ ] kiosk / フルスクリーン / マルチモニター、タッチ操作
- [ ] クライアント ↔ サーバーのバージョン互換マトリクスと旧クライアント拒否
- [ ] PDF / CSV レポート + 定期レポートスケジューラ
- [ ] オフライン環境向けライセンス認証と機能制限モード

**検証**
- [ ] 実 PLC を用いた HIL テスト環境構築
- [ ] 負荷・容量計算ツール（設備数 × ノード数 × 周期 → バス使用率・メモリ）
- [ ] 冗長構成の検討（OPC UA Redundant Server）— 要件確定まで保留

### Phase 9：統合管理（Fleet Manager）

複数ゲートウェイ（OPC UA サーバー）を 1 画面で運用する層（→ §5.6）。
Phase 7 の配信基盤と Phase 8 の診断基盤の上に成り立つため**最後に置く**。

**登録・接続**
- [ ] `Uaether.Fleet`：ゲートウェイレジストリ（`fleet/registry.json`）と CRUD
- [ ] 相互証明書ピンニングによる信頼確立（初回登録時の指紋承認フロー）
- [ ] `Uaether.Fleet.Relay`（スケール tiers：直接 / Relay / 分割）

**死活監視**
- [ ] L1（TCP / `/healthz` 10 秒）・L2（UA セッション + `StartTime` 30 秒）・L3（診断メトリクス 60 秒）
- [ ] 状態機械（Unknown / Online / Degraded / Offline / Maintenance）とヒステリシス
- [ ] 再起動と通信断の区別（`StartTime` 差分）、通知チャネル

**配信・設定**
- [ ] Pull 既定（UpdateAgent の既存アウトバウンド経路を再利用）／ Push・Hybrid
- [ ] Rollout オーケストレーター：Canary 既定、自動停止条件、ロールバック
- [ ] 設定配布とドリフト検出（上書き / 無視 / 承認）
- [ ] `FleetAdmin` 権限、read-only モード、監査連携

**アドレス空間編集の一元化（→ §5.6.3）**
- [ ] 編集セッションモデル（Draft / Validated / PendingApproval / Applied / Conflict）と楽観ロック（`revision`）
- [ ] 競合時の 3 カラムマージ UI と非対話マージ（`uaether-cli space merge`）
- [ ] FleetManager 側検証 ＋ ゲートウェイ側再検証（二重 RBAC）
- [ ] ゲートウェイオフライン中のドラフト編集と再接続後の適用
- [ ] 編集テンプレート（`fleet/templates/`）と部分適用

**設備 ↔ ゲートウェイ紐づけ台帳（→ §5.6.4）**
- [ ] `fleet/devices.json` と Device Registry CRUD
- [ ] 自動収集属性 / 手動属性の統合（衝突時は自動優先、`manualOverride` のみ手動維持）
- [ ] 横断検索・影響解析・重複シリアル検出・未紐づけ検出・移管履歴
- [ ] 工場マップビューと `assetTag` による 3D シーン相関
- [ ] ノード索引（SQLite FTS5、値は索引しない）と破損時再構築

**クライアント UI**
- [ ] `client/UaetherGodot/scripts/Fleet/`：一覧ダッシュボード、トポロジー、ローリング状態、履歴
- [ ] 設備台帳ビュー・工場マップビュー・アドレス空間編集ビュー（Phase 2 の編集コンポーネントを再利用）

**検証**
- [ ] 100 ゲートウェイのモックに対する死活・配信の負荷テスト
- [ ] ゲートウェイ完全オフラインからの復帰と差分同期の統合テスト
- [ ] canary 自動停止・ロールバックの障害注入テスト
- [ ] 編集競合・マージ・オフラインドラフトの統合テスト
- [ ] 設備台帳の自動/手動属性衝突・重複シリアル・移管履歴のテスト

### Phase 10：外部システム連携（ノースバウンド）＋ リバース接続

uaether が集めた値を**外へ出す**層（→ §8.5）と、**外から守る側が接続を張る**
リバース接続（→ §8.4.13）。Phase 4 の履歴・監査の上に載せる。

**ノースバウンド基盤（→ §8.5.3）**
- [ ] `Uaether.Northbound`：`INorthboundConnector`、`NorthboundMessage`、コネクタレジストリ
- [ ] **ローカル WAL**（SQLite）：送信前書き込み、クラッシュ復元、滞留上限と古い順の破棄
- [ ] 再送（指数バックオフ）、同一 NodeId の順序保証、`MessageId`（ULID）の一意性
- [ ] バッチ（`BatchMaxCount` / `BatchMaxMs`）、gzip、バックプレッシャ（収集は止めない）
- [ ] `<uaether:Publish>` のパース・検証（`PUBLISH_ON_NON_VARIABLE` / `CONNECTOR_NOT_FOUND`）
- [ ] `<Field>` によるペイロード組み立て（宣言順・宣言名のみ、`Format` 適用）
- [ ] 変換後の値を配信し、`Raw` を任意で載せる（→ §4.6 との接続）
- [ ] `Bad` 品質の値をそのまま配信、`TransformVersion` を付与（→ §4.6.7）
- [ ] `NorthboundEdit` 権限、配信設定変更の監査、`sensitive="true"` マスキング
- [ ] アウトバウンドホワイトリスト、TLS 必須（平文は開発環境のみ + 起動時警告）
- [ ] Web UI：コネクタ状態・送信件数・滞留・破棄・最後の成功時刻

**コネクタ実装**
- [ ] **P1**：MQTT（MQTTnet）、HTTP / Webhook、SignalR、OPC UA Client、CSV / JSON ファイル出力
- [ ] **P2**：Kafka（Confluent.Kafka）、AMQP / RabbitMQ（AMQPNetLite）、
      InfluxDB Line Protocol、PostgreSQL / TimescaleDB（Npgsql）
- [ ] **P2**：OpenTelemetry、Syslog（RFC 5424）、スクリプトコネクタ（→ §8.4.12）
- [ ] **P3**：NATS
- [ ] `uaether-cli northbound list / status / test / replay / drop`

**クライアント側収集データの連携（→ §8.5.5）**
- [ ] クライアント入力のサーバー経由配信（既定）
- [ ] オフライン時のクライアント直配信と復旧後の突き上げ（`MessageId` で重複吸収）
- [ ] CSV / JSON / Excel / PDF エクスポート（言語・期間・選択範囲指定）

**リバース接続（→ §8.4.13）**
- [ ] `ReverseConnectServer` ノードと `ServerReverseConnectEndpoint` の公開
- [ ] サーバー側からの接続確立、折り返しソケット上での SecureChannel / Session / Publish
- [ ] Listen Endpoint 台帳（ConfigStore）＋ `allowedHosts` と証明書の**二重認証**
- [ ] Endpoint 単位の `readOnly`、レート制限、有効期限
- [ ] 再接続（指数バックオフ + ジッター）、`uaether_reverse_connect_retries_total`
- [ ] `AuditOpenSecureChannelEvent` への `connectionDirection=Reverse` 付与
- [ ] Web UI / `/metrics` の確立中セッション一覧
- [ ] `uaether-cli reverse add / remove / list / sessions`

**検証**
- [ ] 外部システム停止 → WAL 滞留 → 復旧後再送の統合テスト（順序と重複）
- [ ] 10 万点/秒の配信負荷テスト、滞留上限超過時の破棄メトリクス
- [ ] Reverse Connect の E2E（サーバーがモッククライアントの Listen Endpoint へ接続）
- [ ] `readOnly` / `allowedHosts` / 未承認証明書の拒否テスト

---

## 16. 未決事項

| 項目 | 内容 | 決定時期 |
|---|---|---|
| メーカー独自 XML の仕様 | 対象メーカーとサンプルファイルが必要 | Phase 4 着手前 |
| 3D モデルの調達と制作体制 | 工場規模・モデル数・ポリゴン予算。glTF 制作は外部委託か内製か | Phase 2 |
| Godot PoC の合否判定 | §5.5.4 の 6 項目。不合格時は Web UI（Babylon.js）を主クライアントに昇格 | **Phase 2 着手前（ゲート）** |
| Godot の GDScript 併用可否 | 既定は C# 統一。UI 軽微な処理のみ許容するか | Phase 2 |
| 時系列履歴の**外部** DB 採用と保存期間 | 既定は内蔵 SQLite（§10.1）。外部 DB 移行の判定 | Phase 6 |
| マルチテナント / リモートアクセス | 要否 | Phase 4 |
| Linux のサポートディストリビューション範囲 | 工場サーバー採用 OS に応じて確定（既定：Ubuntu 22.04 LTS） | Phase 2 |
| 配信サーバーの運用主体と SLA | 自社運用か CDN 委託か。社内ミラーの必須性 | Phase 7 着手前 |
| 更新の自動適用方針 | 工場ライン停止許容時間と保守ウィンドウ | Phase 7 着手前 |
| Tier 1 言語の最終確定 | 上記 18 言語を市場シェアで増減。翻訳ベンダー契約と単価 | Phase 2 着手前 |
| 翻訳の品質保証体制 | 安全関連文字列の人間レビューを誰が承認するか（21 CFR Part 11 の software validation に紐づく） | Phase 2 |
| スクリプトの Lua 併用の優先度 | 既定は Jint（JS）。Lua は需要確認後に実装 | Phase 6 |
| スクリプトの署名必須化 | 本番で Ed25519 署名を必須にするか、設定オプションにするか | Phase 6 |
| 構造体の**既定公開モード** | ~~§4.5.3 の A / B / C のどれを既定にするか~~ → **決定: モード C**（親 Variant + 子 Variable、値は親を原典に伝播。→ §4.5.3） | ~~Phase 1~~ 決定済み（2026-12） |
| 構造体配列の**履歴集約** | フィールド指定の ReadProcessed をどこまで実装するか（UA クライアント側の要求確認） | Phase 4 |
| 変換の**生値保存既定** | `KeepRaw` を既定 `false` にするか、監査重視で `true` にするか（容量とトレーサビリティの权衡） | Phase 4 着手前 |
| `UnitConvert` の**拡張単位** | ~~温度・圧力・長さ・流量以外の単位表をどう拡張するか~~ → **決定: `Register()` のみ**（XSD 既定外の単位は実行時登録で許容、XSD には追加しない。→ §8.4） | ~~Phase 1~~ 決定済み（2026-12） |
| 変換ステージの**追加** | 現場で必要なステージが足りない場合、C# で増やすか `<Script>` で回避させるか | Phase 6 |
| スクリプトドライバの性能上限 | Jint で 1 読み取り 0.1〜0.5 ms の実測。実測値から C# 移行の閾値を確定 | Phase 6 |
| 独自プロトコルの逆解析支援 | フレーム相関の自動推定ツールを提供するか（`driver frames` までか） | Phase 6 |
| Fleet Relay の**導入閾値** | 何ゲートウェイ以上で Relay を必須にするか（直接接続の上限）。社内ミラーとの関係 | Phase 9 着手前 |
| 通知チャネルの範囲 | メール / Webhook / LINE / 音声警告のどれを既定にするか。工場現場の呼び出し方式 | Phase 9 |
| 可用性 SLA | ゲートウェイ側の目標可用性（99.9% か 99.99% か）。冗長構成（Redundant Server）の実装判断に直結 | Phase 9 着手前 |
| FleetManager の**高可用性** | 単一障害点とするか二重化するか。FleetManager 停止時のゲートウェイ挙動（既定：自律運転継続） | Phase 9 |
| ゲートウェイの**自動登録** | mDNS / ブロードキャストでの発見を許容するか、手動登録のみか（セキュリティ权衡） | Phase 9 |
| 編集ロックの**スコープ** | ノード単位 / 部分木単位 / ゲートウェイ全体のどれで排他するか。既定は部分木＋楽観ロックだが、競合頻度の実測後 | Phase 9 着手前 |
| 編集の**承認フロー** | `PendingApproval` を必須にするか、`AddressSpaceEdit` 単独で適用まで可能にするか（GxP 環境では承認必須の可能性） | Phase 9 着手前 |
| ノード索引の**再構築閾値** | 何万件以上で差分更新、全体再構築どちらに切り替えるか。索引の保持期間 | Phase 9 |
| 設備台帳の**所有権** | 設備属性をメーカー提供ファイルから取り込むか、運用側で手入力するか。自動収集と手動入力の境界 | Phase 9 |
| 設備の**シリアル重複**方針 | 検出後に登録拒否か、警告のみで併存許容か（同一機種を区別しない運用がある） | Phase 9 |
| ノースバウンドの**配信順序** | ノード間順序をどこまで担保するか（Kafka パーティション設計）。全順序はコストが高い | Phase 10 着手前 |
| WAL の**保持上限** | 滞留上限（既定 100 万件）と超過時の破棄方針。ディスク容量との权衡 | Phase 10 |
| Reverse Connect の**運用主体** | Listen Endpoint をクライアント側で開ける相手がいるか。無ければフォワード＋社内ミラーにフォールバック | Phase 10 着手前 |
| Avro / Protobuf の**スキーマレジストリ** | Confluent Schema Registry を必須にするか、スキーマをローカル管理にするか | Phase 10 |
| コンパニオンモデルの**同梱範囲** | 対象業界（モーション / 工作機械 / プロセス / ロボット）と、同梱 versus `companion fetch` の線引き | Phase 4 着手前 |
| コンパニオン NodeSet2 の**再配布条件** | OPC Foundation の仕様利用条件で再配布可能な範囲の確認。不可なものは取得のみ | Phase 4 着手前 |
| `urn:uaether:config` の**公開方針** | ~~内部専用か~~ → **決定: 閲覧のみ可**（`Browse` / `Read` 可能、Write 不可。→ §4.1.1） | ~~Phase 1~~ 決定済み（2026-12） |
| Property 書き込みの**可否** | ~~API 経由に限定するか~~ → **決定: 読み取り専用**（`CurrentRead` のみ。変更は `ApplyEdit` / gRPC API 経由。→ §4.1.1） | ~~Phase 1~~ 決定済み（2026-12） |
| Web UI（React SPA）の**スコープ拡大** | §12.3 の headless 管理コンソールを主管理 UI に昇格し、Godot クライアント（デジタルツイン / HMI）との役割分担を明確化。UI 要求の全量は `docs/UIUX.md` | Phase 2 着手前 |
| AI アシスタントの**モデルとライセンス** | モデル選定（既定: Ollama ローカル）、再配布条件、外部送信ポリシー（→ §12.8） | Phase 6 着手前 |
| **CSV / Excel インポート** | 糖衣 XML / NodeSet2 が正典（§4.1.2）。UI に列マッピングインポートを提供するか（`docs/UIUX.md` A7） | Phase 4 着手前 |

### 追加機能として検討中（未採用）

| 項目 | 内容 | 判断材料 |
|---|---|---|
| レシピ / 製品コンテキスト | ISA-95 のライン・製品・ロット。履歴に製品 ID を添えてトレーサビリティ化 | 顧客の業務要件 |
| 冗長構成 | OPC UA Redundant Server、設定レプリケーション | 可用性 SLA |
| 保守ウィンドウ / アラーム抑制 | メンテナンス中の抑制、シェルフ、First-Out、リング | Alarm & Condition と併せて Phase 6 |
| 予測保全 | 振動・電流の簡易解析 | 長期目標。現状は履歴までで妥当 |
| コンテナ運用 | Docker / systemd-nspawn での配布 | Linux 工場サーバーの運用方針 |
| マルチテナント | 複数工場を 1 インスタンスで | Phase 4 |

---

## 17. 参考

- OPC UA Specification（OPC Foundation）
- NodeSet2 XML Schema（`http://opcfoundation.org/UA/2008/02/Types.xsd`）
- Modbus Protocol Specification（Modbus Organization）
- MC Protocol 詳細情報（Mitsubishi Electric）
- FINS User's Manual（Omron）
- libplctag（EtherNet/IP / Modbus / AB 通信ライブラリ、MPL 2.0 / LGPL 2+ デュアル）
- S7NetPlus / S7.Net（Siemens S7 通信、純 C#、MIT）
- NModbus 3.0.83（Modbus、MIT。旧 NModbus4 はアーカイブ済み）
- BACsharp（bacnet-stack、MIT）
- OPC UA Part 4：File Transfer Set（File / FileSystem / FileTransferSet）
- OPC UA Part 11：Conformance Units（Embedded / Standard Server）
- Godot Engine 4（MIT、SFC ガバナンス）/ GodotSharp（.NET 9）
- Jint（JavaScript インタプリタ、MIT）
- OPC UA Part 3：NodeSet2 構造体型（Structure / Enum / Array、`ValueRank` / `ArrayDimensions`）
- OPC UA Part 6：データエンコーディング（Binary / XML / JSON）
- ICU MessageFormat Specification（複数形・選択書式）
- XLIFF 2.0（OASIS、翻訳交換形式）
- SIL Open Font License 1.1（Noto Fonts）
- glTF 2.0 Specification（Khronos Group）
- Babylon.js（Apache 2.0）/ Blazor（Apache 2.0）
- GdUnit4（Godot 用テストフレームワーク、MIT）

