# タスク D4: OPC UA サーバーホスト

状態: 🟡 初期実装済み（Object / Variable / Method / Subscription・MonitoredItem 対応、残課題あり、2026-12-20）

## 調査結果（OPC UA SDK 1.5.378.210）

- `Opc.Ua.Server.StandardServer`（base: `Opc.Ua.SessionServerBase`）
  - `AddNodeManager(INodeManagerFactory)` / `CreateMasterNodeManager(...)` override 可能
- `Opc.Ua.Server.CustomNodeManager2`
  - ctor: `(IServerInternal, ApplicationConfiguration, ILogger, string[] namespaceUris)`
  - `CreateAddressSpace(IDictionary<NodeId, IList<IReference>>)` override
  - `AddPredefinedNode(ISystemContext, NodeState)` / `New(ISystemContext, NodeState)`
  - `OnReadValue` 等のイベントでドライバ値をバインド
- `Opc.Ua.Configuration.ApplicationInstance` + `ApplicationConfigurationBuilder`
  - `Build(applicationUri, productUri).AsServer(baseAddresses).AddUnsecurePolicyNone(true)...CreateAsync()`
- `Opc.Ua.ServerBase.StartAsync(ApplicationConfiguration, CancellationToken, Uri[])` / `StopAsync`
- `Opc.Ua.BaseDataVariableState(NodeState parent)`、`BaseVariableState.Value/StatusCode/Timestamp/AccessLevel`
- `Opc.Ua.FolderState` / `BaseObjectState` は `Opc.Ua.Core` アセンブリ

## 実装済み

1. `UaetherServerOptions` と `ApplicationConfiguration` の構築（endpoint、SecurityPolicy、PKI、証明書）
2. `CustomNodeManager2` 派生で `Object` / `Variable` を公開し、親子参照と名前空間 URI を解決
3. `urn:uaether:config` の `DeviceId` / `DriverMapping` / `Transforms` / `KeepRaw` Property を読み取り専用で生成
4. `IReadableDriver.Subscribe` のノード単位購読、Inbound / Outbound 変換、品質・時刻伝播、Outbound がない場合の CurrentWrite 制限
5. `UaetherServerHost` と `Uaether.Host` の Worker を接続。既定で Virtual デモを起動し、Sugar XML と `Uaether:Devices` からも設定可能
6. 標準 / カスタム Structure / Enumeration DataType と uaether / OPC UA ValueRank の対応を実装
7. `Method` ノードを `MethodState` として公開。`InputArguments` / `OutputArguments` は `PropertyState<Argument[]>` を手動生成して `AddChild` する（SDK の既定は null で、`Initialize` は BadDecodingError になるため不可。`Argument` の `NodeId` を付けないと `AddPredefinedNode` で NRE）
8. `Call` override は 2 経路:
   - `ICallableDriver` 実装ドライバ → ドライバ側メソッドを呼んで出力引数を返す
   - 方式 A（DESIGN §8.4.11）→ `IWritableDriver.WriteAsync` に `WriteValue`（`DataType` で変換）を書いて完了。`WriteTarget` が `Address` の代替になる
9. Backend `CallMethodAsync` と Blazor ダッシュボードの「メソッド」表で GUI 実行可能（デモ: `ns=1;i=5100` 起動 / `ns=1;i=5101` 停止 → `RunState` が RUNNING / STOPPED に変化）

10. `Subscription` / `MonitoredItem`（Issue #20）:
    - `CreateMonitoredItems` / `DeleteMonitoredItems` の**複数形** override でドライバ購読を開始・解除
      （単数形 `CreateMonitoredItem` / `DeleteMonitoredItem` は SDK 1.5.378 では呼ばれない）
    - MonitoredItem が 1 つ以上の Variable のみドライバ `Subscribe` を開始、0 個で Dispose（→ §8.4.2「購読がない Variable はポーリングしない」）
    - SamplingInterval ネゴシエーション: `variable.MinimumSamplingInterval = max(サーバー既定, DriverCapabilities.MinSamplingInterval)`。
      SDK が `CustomNodeManager2.CreateMonitoredItem` でこの属性にクランプし、revised 値はクライアント側では `item.Status.SamplingInterval` に入る（`item.SamplingInterval` は要求値のまま）
    - Deadband は Inbound Transform パイプライン（`<Deadband Abs|Percent>`）で実装。品質・タイムスタンプは `DataValue` 経由で伝播
    - QueueSize / DiscardOldest は SDK 側キューに委譲。`DiscardOldest=false` は SDK 実装が「キュー満杯時に最後のキュー値を新値で上書き」するため最古は残り中間が間引かれる
    - `MaxNotificationQueueSize` を `UaetherServerOptions` に追加し `ServerConfiguration` へ配線
    - 新規 PKI 環境でサーバー自己証明書が未生成だと `Session.Create` が `BadUnexpectedError` になるため、
      `config.ValidateAsync` 前に `CheckApplicationInstanceCertificatesAsync(false, null, ct)` を呼ぶ

## 残課題

- ~~`DataType` の NodeEntry は未対応（起動時に明示的にエラー。→ Issue #4 でカスタム Structure / Enum の実体と併せて対応）~~
  → 対応済み（Issue #4）: カスタム Structure / Enumeration の実体 DataType ノードと Default Binary エンコーディングノードを生成し、変数の DataType は実体 NodeId を参照する
- Method の方式 C（スクリプト実行 / Jint）、`MethodLock`、実行タイムアウト、`AuditMethodCallEvent` は未実装
- Method の入力/出力引数の値検証（型・個数）は未実施
- ~~カスタム Structure / Enumeration の実体 NodeId / Encoding ノードは未生成。現在は標準の Structure / Enumeration DataType を割り当てる~~
  → 対応済み（Issue #4、下記「カスタム型ノード（Issue #4）」）
- ~~Host の Sugar XML 読込時は `NodeIdMap` をインメモリ生成するため、自動採番の永続化は未対応~~
  → 対応済み（Issue #5）: `Uaether:AddressSpace:NodeIdMapPath` に JSON パスを指定すると
  起動時に復元・リロード後に保存し、再起動後も自動採番が巻き戻らない（`NodeIdMapStore`）
- ~~`Uaether:Server` / `Uaether:Devices` の設定スキーマと検証は D6 で整理する~~
  → 対応済み（Issue #12、[D6-appsettings-schema.md](D6-appsettings-schema.md)）:
  起動時に `UaetherConfigValidator` へ渡し、不正設定は明確なエラーで起動中止

## カスタム型ノード（Issue #4）

- `UaetherTypeNodeIds`（AddressSpace）でカスタム型ノードの NodeId 文字列規約を一元化: 型 = `uaether:type:{Name}`、既定バイナリエンコーディング = `uaether:type:{Name}:Default Binary`（モデル名前空間 ns=1 → サーバー側では登録 URI の実インデックス）
- `UaetherDataTypeMapper.Map(dataType, model, namespaceIndex)`: カスタム Structure / Enumeration は基底型（Structure / Enumeration）ではなく実体 NodeId へ対応付ける（`namespaceIndex = 0` は従来どおり基底型へフォールバック）
- `UaetherNodeManager.CreateCustomTypeNodes`: 変数ノードより前に `DataTypeState` を生成し、`StructureDefinition` / `EnumDefinition` を `DataTypeDefinition`（ExtensionObject）として格納。スーパータイプは `HasSubtype`（モデル内型は双向、標準型は `AddExternalReference`）で接続し、`AddTypesToTypeTree` でサーバーの型ツリーに登録
- 構造体ごとに Default Binary エンコーディングノード（NodeClass=Variable、TypeDefinition=DataTypeEncodingType i=58）を型ノードの子として追加し、`Server.TypeTree.AddEncoding(typeId, encodingId)` で登録（これがないと ExtensionObject 値の書き込みが SDK 側検証で `BadTypeMismatch` になる）
- 読み: `StructureValue` → `StructureUaCodec.ToExtensionObject`（UA 標準バイナリ形式、TypeId は Default Binary の NodeId）で ExtensionObject 化。書き: ExtensionObject の Binary Body → `StructureUaCodec.Decode` → Outbound パイプライン → `StructureValueCodec.Encode` でデバイスへ 1 ブロック書き込み
- 構造体ノード（単一ノードモード A）は Outbound パイプライン未宣言でも `AccessLevel.CurrentWrite` を付与（`UaetherAccessLevelMapper.Map` の `hasOutboundPipeline` 引数に `structureCodec is not null` を OR）
- **SDK 1.5.378.210 の落とし穴**:
  - `StructureDefinition.TypeId` / `BinaryEncodingId` は読み取り専用（ComplexTypeSystem が読込時に設定）。`DefaultEncodingId` と `BaseDataType`（NodeId 型）のみ設定する
  - `DataTypeState.DataTypeDefinition` の型は `ExtensionObject`（`StructureDefinition` そのものではない）→ `new ExtensionObject(definition)` でラップ
  - `ExtensionObject.Encoding` の setter は非 public → `new ExtensionObject(ExpandedNodeId, byte[])` ctor で Binary Body を設定
  - `BinaryEncoder` / `BinaryDecoder` に `MessageContext` プロパティはない → `IServiceMessageContext` を ctor 経由で渡す（`ISystemContext` は `IServiceMessageContext` ではないので `Server.MessageContext` を使う）
  - `DataTypeEncodingType` 定数は SDK に存在しない → `new UaNodeId(58)`（UA Part 5 附表 A）
  - `StructureField.ArrayDimensions` は `UInt32Collection`
  - クライアントの `ReadNodeAsync` は `DataTypeDefinition.Body` を `StructureDefinition` / `EnumDefinition` に自動デコードする（`byte[]` ではない）
  - `Browser` で `ReferenceTypeId = HasEncoding` + `NodeClassMask` の組み合わせは参照が除外される。フィルタなし Browse + クライアント側検証で対応

## 型ノード公開（Issue #1）

- `ObjectType` / `VariableType` / `ReferenceType` の NodeEntry を公開対応させた
  - `CreateNodeState`: ObjectType → `BaseObjectTypeState`、VariableType → `UaetherVariableTypeState`（SDK の `BaseVariableTypeState` は abstract のため具象サブクラス）、ReferenceType → `ReferenceTypeState`
  - 親子は HasComponent ではなく **HasSubtype**。親がモデル内なら親側にも正向参照、標準型（ns=0）または `ParentNodeId` 省略時は既定ルート（BaseObjectType / BaseVariableType / ReferenceType i=31）へ `AddExternalReference` で接続（`AddPredefinedNode` が TypeTree 登録も行う）
  - `IsAbstract` / `InverseName` / `Symmetric` を sugar XSD・`NodeEntry`・NodeSet2 往復（Exporter は HasSubtype + IsAbstract/Symmetric/InverseName、Loader は HasSubtype を親として読む）へ追加。検証器は型ノードの親=同一 NodeClass、インスタンスの型ノード配下禁止、Symmetric=false なら InverseName 必須を強制
  - 型ノードには config Property を付けない（`AddConfigurationProperties` スキップ）
- **バグ修正**: `ToSdkLocalizedText` が SDK `LocalizedText` の 2 引数コンストラクタ（`(locale, text)` 順で `Uaether.Core.LocalizedText` と逆）に誤順で渡していた。DisplayName / Description / InverseName の Text と Locale が入れ替わっていたため修正（リフレクションで引数順を検証済み）

## 検証結果

- `dotnet build uaether.slnx -c Release`: 警告 0・エラー 0
- `dotnet test uaether.slnx -c Release`: 全 97 件成功（Drivers 47 / AddressSpace 20 / Server 25 / Transforms 5）
  - Server.Tests の 25 件には `MonitoredItemIntegrationTests` 8 件（`Trait("Category","Integration")`）を含む:
    subscribe→受信、Deadband abs / percent、Queue discard-oldest / keep-oldest、Sampling 交渉、Delete でドライバ購読解除、TransferSubscriptions
- `pwsh build/check-licenses.ps1`: 29 依存で合格
- Host を起動し、OPC UA TCP listener とデモドライバの起動を確認
- ブラウザで [http://localhost:5000/](http://localhost:5000/) の「メソッド」表から 停止 / 起動 を実行し、結果 Good と `稼働状態` の STOPPED / RUNNING への切替を確認

### 統合テストの落とし穴（`Integration` カテゴリ）

- localhost ソケット + 約 60 秒かかるため `Trait("Category","Integration")` で区別。CI は既定で全カテゴリ実行する
- **NamespaceIndex は 1 ではない**: `urn:uaether:config` を登録するため Sugar の `ns=1` はサーバー側で `ns=2` になる。
  テストは `session.NamespaceUris.GetIndex(uri)` で動的解決する
- **AttributeId**: Value は 13（11 は `ContainsNoLoops`）
- **DeleteItemsAsync**: クライアント側で `RemoveItem()` 済みの項目だけが削除対象。`DeleteItemsAsync()` だけではサーバーに届かない
- **TransferSubscriptions**: `Subscription.TransferAsync()` 直呼び出しはサーバーへ要求を出さない。`Session.TransferSubscriptionsAsync()` を使う。
  SDK は匿名ユーザーの Transfer を Sign / SignAndEncrypt チャンネル以外で拒否するため、このテストだけ `useSecurity: true`
