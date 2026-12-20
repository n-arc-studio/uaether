# タスク D4: OPC UA サーバーホスト

状態: 🟡 初期実装済み（Object / Variable / Method 対応、残課題あり、2026-12-20）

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

## 残課題

- `ObjectType`、`VariableType`、`DataType`、`ReferenceType` の NodeEntry は未対応（起動時に明示的にエラー）
- Method の方式 C（スクリプト実行 / Jint）、`MethodLock`、実行タイムアウト、`AuditMethodCallEvent` は未実装
- Method の入力/出力引数の値検証（型・個数）は未実施
- カスタム Structure / Enumeration の実体 NodeId / Encoding ノードは未生成。現在は標準の Structure / Enumeration DataType を割り当てる
- Host の Sugar XML 読込時は `NodeIdMap` をインメモリ生成するため、自動採番の永続化は未対応
- `Uaether:Server` / `Uaether:Devices` の設定スキーマと検証は D6 で整理する

## 検証結果

- `dotnet build uaether.slnx --no-restore`: 警告 0・エラー 0
- `dotnet test uaether.slnx --no-restore`: 全 89 件成功
- Host を起動し、OPC UA TCP listener とデモドライバの起動を確認
- ブラウザで [http://localhost:5000/](http://localhost:5000/) の「メソッド」表から 停止 / 起動 を実行し、結果 Good と `稼働状態` の STOPPED / RUNNING への切替を確認
