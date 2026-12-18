# uaether 設計書

**バージョン:** 0.1（初版）
**日付:** 2026-12-19
**ステータス:** 設計（Phase 1 着手前）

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
│                  uaether-core (.NET 9)                       │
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
└─────────────────────────────────────────────────────────────┘
     │              │                    │              │
     ▼              ▼                    ▼              ▼
 実設備（PLC/   仮想設備          外部 OPC UA      Prometheus /
 CNC/計測器）   （シミュレータ）  クライアント      Zabbix / Web 管理
                                 （SCADA/MES）     Ansible / CLI
```

### 2.1 設計原則

1. **バックエンドが設備連携の中心**。クライアント（Godot / Web）は描画・編集 UI に専念し、通信・状態管理の責務を持たない。
2. **実設備と仮想設備を同一インターフェースで扱う**。ドライバ層で抽象化し、上層は区別しない（ただしメタデータで明示）。
3. **設定の正本はバックエンド**。クライアントは API 経由で読み書きし、クライアントを閉じても設定・接続は継続する。
4. **書き込みは初期状態で無効**。権限・監査・確認を必須とする。
5. **ドライバはプラグイン可能**。メーカー独自プロトコルを後付けできる。
6. **フリーに配布できないものは製品に入れない**。有償 SDK・GPL 系・仕様非公開プロトコルは
   製品外（外部プラグイン）とし、代替経路（OPC UA 集約）を優先する（→ §7.0）。

---

## 3. プロジェクト構成

```
uaether/
├── uaether.sln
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
│   ├── Uaether.Backup/                # IBackupService（整合スナップショット・DR）
│   ├── Uaether.Web/                   # 組み込み Web 管理コンソール + REST
│   ├── Uaether.Cli/                   # uaether-cli
│   └── Uaether.Drivers.Plugin.Sdk/    # ドライバ開発用 SDK（インターフェースのみ）
├── plugins/                           # 外部ドライバ（動的ロード・製品外配布）
│   └── native/                        # ネイティブ依存（win-x64 / linux-x64）
├── client/
│   └── UaetherGodot/                  # Godot 4 (.NET / C#) プロジェクト
│       ├── project.godot
│       ├── scenes/                    # .tscn（テキスト形式・差分管理可）
│       ├── scripts/                   # GDScript は使わず C# に統一
│       │   ├── Network/               # gRPC/WebSocket クライアント
│       │   ├── AddressSpaceEditor/
│       │   ├── DigitalTwin/           # glTF ロード、状態連動
│       │   ├── ConfigUI/
│       │   └── Platform/              # IPlatformServices 実装
│       │       ├── Windows/
│       │       └── Linux/
│       ├── assets/models/             # glTF 2.0 設備モデル
│       └── addons/                    # アドオン（ライセンス確認済みのみ）
├── web/
│   └── UaetherWeb/                    # Blazor + Babylon.js（管理・2D HMI）
├── schemas/
│   └── uaether-scene.schema.json      # シーン記述（エンジン非依存）
├── build/
│   ├── godot-build.ps1                # Windows ビルド
│   └── godot-build.sh                 # Linux ビルド
├── schemas/
│   ├── uaether-addressspace.xsd       # uaether 拡張スキーマ
│   ├── update-manifest.schema.json    # 配信マニフェスト
│   └── nodeset2.xsd                   # OPC UA 標準（参照）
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
├── LICENSE                            # uaether 本体のライセンス
├── THIRD-PARTY-NOTICES.md             # 依存ライセンス一覧（CI で自動生成）
├── LICENSE_POLICY.md                  # §7.0 の運用ルール
├── tests/
│   ├── Uaether.Core.Tests/
│   ├── Uaether.AddressSpace.Tests/
│   └── Uaether.Drivers.Tests/
└── docs/
    ├── DESIGN.md                      # 本書
    ├── PROTOCOLS.md                   # プロトコル対応詳細
    └── ADDRESSSPACE.md                # XML スキーマ仕様
```

---

## 4. アドレス空間モデル

### 4.1 基準

- **OPC UA NodeSet2** を基準形式とする（型・ノード・参照・データ型定義）
- uaether 拡張属性を `urn:uaether:extensions` 名前空間で付与する
- NodeSet2 準拠の XML はそのままインポート可能。拡張属性はオプション

### 4.2 XML スキーマ（uaether 拡張）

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
| NodeSet2 インポート | 標準 NodeSet2 を読み、共通モデルへ変換 |
| メーカー独自 XML インポート | 変換器（`IAddressSpaceImporter`）で共通モデルへ変換 |
| **CSV / Excel インポート** | 現場のタグリスト（Excel）を取り込み。列マッピング UI、単位・スケール・アドレス列を共通モデルへ変換 |
| **既存 SCADA タグ移行** | Keyence / Omron / Wonderware 等のタグ DB からの移行ツール（`IAddressSpaceImporter` として実装） |
| エクスポート | uaether 形式 / NodeSet2 の両方に対応 |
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

| 配布物 | ライセンス | 理由 |
|---|---|---|
| `uaether-core`（サーバー） | **Apache 2.0** | 再配布自由、特許条項あり、商用利用可。LGPL 依存を混在させやすい |
| `Uaether.Drivers.Plugin.Sdk` | **MIT** | 外部実装の障壁を最小化 |
| Godot クライアント | **Apache 2.0**（自社コード）+ Godot ランタイム MIT | §7.0 に完全準拠。再配布自由 |
| ドキュメント・スキーマ | **CC BY 4.0** | 情報モデルの普及が製品価値を高める |

**Apache 2.0 を選んだ理由**：MIT より特許条項が明確で、工場システムベンダーが
組み込み製品に同梱しやすい。GPL 系と違い、顧客が独自ドライバをクローズで開発できる。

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
| **P0** | Modbus TCP | 全メーカー | **NModbus**（v4、純 C#）/ 自作 | MIT |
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
uaether 本体（MIT / Apache / MPL 混在、再配布可）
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
| .NET 9 Runtime | 実行基盤 | MIT / Apache 2.0 | 自己包含 or 共有 |
| OPCFoundation.NetStandard | UA サーバー / クライアント | MIT | NuGet |
| NModbus (v4) | Modbus TCP / RTU | MIT | NuGet |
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
- **Modbus は NModbus（v4）**。旧 NModbus4 は 2022 年にアーカイブ済みのため不使用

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

方式 A / B / C は**同じ NodeSet2 定義・同じ `Call` インターフェース**で公開されるため、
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
    public PermissionType Type { get; init; }    // Read / Write / Call / ScriptEdit /
                                                 // FileRead / FileWrite / Update / Admin
}
```

**権限型の意味**

| 型 | 意味 |
|---|---|
| `Read` | ノード値の読み取り |
| `Write` | ノード値の書き込み（→ §9.1 で既定無効） |
| `Call` | メソッド呼び出し（`Executable` / `UserExecutable` に反映） |
| `ScriptEdit` | **スクリプトの新規作成・変更・削除・適用**（→ §8.4.12）。`Call` とは別。現場の業務ロジック変更は実質的なプログラム変更であり、操作権限より厳格に管理する |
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
- Godot クライアントと**同一の gRPC/REST API** を使用し、機能の正本を分けない
- 監査ログ・イベント履歴・トレンドの閲覧も可能（Godot が無い環境での一次対応）
- **REST / gRPC による IaC 対応**：Ansible / Terraform で設定を配れる
  （`uaether-cli apply -f config/` と同じ経路）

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
| NodeId 安定性 | **言語切替で NodeId は一切変わらない**（→ §4.1.1）。翻訳は表示層のみ |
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

---

## 15. 実装ロードマップ

### Phase 1：UaServer 基盤（最優先）

- [ ] `uaether.sln` とプロジェクト骨格作成
- [ ] **ライセンスポリシー適用**：`LICENSE`、`LICENSE_POLICY.md`、CI の `license-checker`、
      `THIRD-PARTY-NOTICES.md` 自動生成
- [ ] `Uaether.AddressSpace`：XML スキーマ定義、パース、モデル
- [ ] `Uaether.Drivers.Abstractions`：DAL インターフェース
- [ ] `Uaether.Drivers.Modbus`：Modbus TCP（検証用最初のドライバ）
- [ ] `Uaether.Drivers.Virtual`：仮想設備
- [ ] `Uaether.Server`：OPC UA サーバー（OPCFoundation.NetStandard）
- [ ] `Uaether.Server`：Subscription / MonitoredItem（Deadband、Queue、Transfer）
- [ ] `Uaether.Server`：gRPC API（設定 CRUD・値ストリーム）
- [ ] 単体テスト・統合テスト

**完了条件:** Modbus TCP 模擬サーバーの値を読み、uaether OPC UA サーバーの
MonitoredItem を外部クライアントが購読し、値変更を受け取れる。

### Phase 2：クライアント UI（Godot 4 / .NET 9）

> **前提**：§5.5.4 の Godot PoC 合格条件を **Phase 2 着手前に満たす**。
> ライセンス起因のゲートは不要（Godot は MIT）。

- [ ] **Godot PoC 実施**（glTF ロード、値連動 < 100 ms、Win/Linux CI ビルド、
      Vulkan → Compatibility フォールバック、C# メモリリーク、日本語表示）
- [ ] `ISceneHost` 抽象化（Godot / Babylon / Null の 3 実装）
- [ ] `uaether:scene.json` スキーマ定義と glTF 2.0 パイプライン
- [ ] Godot 4 プロジェクト作成（C# 統一）、gRPC クライアント
- [ ] `IPlatformServices` 実装（Windows / Linux）とビルドスクリプト
- [ ] Linux ビルド（Vulkan + OpenGL フォールバック）と検証マトリクス実施
- [ ] アドレス空間ツリー表示・ノード CRUD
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

- [ ] リリースマニフェストスキーマ + CI での署名付きビルド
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
- NModbus v4（Modbus、MIT。旧 NModbus4 はアーカイブ済み）
- BACsharp（bacnet-stack、MIT）
- OPC UA Part 4：File Transfer Set（File / FileSystem / FileTransferSet）
- OPC UA Part 11：Conformance Units（Embedded / Standard Server）
- Godot Engine 4（MIT、SFC ガバナンス）/ GodotSharp（.NET 9）
- glTF 2.0 Specification（Khronos Group）
- Babylon.js（Apache 2.0）/ Blazor（Apache 2.0）
- GdUnit4（Godot 用テストフレームワーク、MIT）
