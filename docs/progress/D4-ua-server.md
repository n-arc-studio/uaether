# タスク D4: OPC UA サーバーホスト

状態: 🟡 進行中（API 調査完了・実装未着手、2026-12-20）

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

## 実装予定

1. `ApplicationConfiguration` 構築（ApplicationUri、ベースアドレス、セキュリティポリシー）
2. `CustomNodeManager2` 派生で `AddressSpaceModel` のノードを公開
   - `urn:uaether:config` Property は Browse/Read 可・Write 不可（→ [B-design-decisions.md](B-design-decisions.md)）
3. ドライバ ⇄ ノードの値バインド（`OnReadValue` / 購読回调）
4. `UaetherServerHost` として `Uaether.Host` に組み込み

## 残作業

上記 1〜4 のすべて
