# OPC UA SDK（OPCFoundation.NetStandard.Opc.Ua）の落とし穴

対象: 1.5.378.210 以上（`LICENSE_POLICY.md` で 1.5.x 以上を必須）。

## API を推測しない — リフレクションで確定させる

SDK の API シグネチャはバージョンで変わるため、**一時プロジェクトでリフレクションして確定してから書く**。
推測で書くとビルドが通らず時間を失う（過去セッションで 3 回やり直しになった）。

```powershell
$probe = Join-Path $env:TEMP 'uaprobe'
dotnet new console -n uaprobe -o $probe
dotnet add $probe package OPCFoundation.NetStandard.Opc.Ua
# Program.cs で Assembly.LoadFrom / GetTypes / GetMethods を出力して確認する
```

アセンブリの場所: NuGet キャッシュ `~/.nuget/packages/opcfoundation.netstandard.opc.ua*/lib/net*/`。
確認終わったら一時フォルダを削除する（リポジトリに混入させない）。

## CustomNodeManager2

- ctor: `(IServerInternal, ApplicationConfiguration, ILogger, string[] namespaceUris)`
- `CreateAddressSpace(IDictionary<NodeId, IList<IReference>>)` を override
- `AddPredefinedNode(ISystemContext, NodeState)` / `New(ISystemContext, NodeState)`
- `OnReadValue` 等のイベントでドライバ値をバインドする
- `FolderState` / `BaseObjectState` は **`Opc.Ua.Core` アセンブリ側**（Server アセンブリではない）

## Subscription / MonitoredItem（#20 で確定）

- **単数形フックは呼ばれない**: `CreateMonitoredItem` / `DeleteMonitoredItem` は `override` としてコンパイルは通るが
  SDK 1.5.378.210 では一度も呼ばれない。実際に呼ばれるのは複数形:
  ```csharp
  public override void CreateMonitoredItems(
      OperationContext context, uint subscriptionId, double publishingInterval,
      TimestampsToReturn timestampsToReturn,
      IList<MonitoredItemCreateRequest> itemsToCreate,
      IList<ServiceResult> errors, IList<MonitoringFilterResult> filterErrors,
      IList<IMonitoredItem> monitoredItems,
      bool createDurable, MonitoredItemIdFactory monitoredItemIdFactory)

  public override void DeleteMonitoredItems(
      OperationContext context, IList<IMonitoredItem> monitoredItems,
      IList<bool> processedItems,   // IList<NodeHandle> ではない
      IList<ServiceResult> errors)
  ```
  アクセス修飾子は `public`（`protected` にすると CS0507）。base 呼び出し後も `monitoredItems[i]` / `errors[i]` が
  `null` のことがあるため、要求側の `itemsToCreate[i].ItemToMonitor.NodeId` 基準で判定する。
- **SamplingInterval の revised 値**: サーバーは `variable.MinimumSamplingInterval` 属性にクランプする
  （`ServerConfiguration` ではない）。クライアント側で revised 値を読むには `item.Status.SamplingInterval`
  （`item.SamplingInterval` は要求値のまま）。
- **`DiscardOldest=false`**: SDK はキュー満杯時に「最後のキュー値を新値で上書き」する
  （`DataChangeQueueHandler`）。最古は残り中間が間引かれる。古い値だけを保持する挙動にはならない。
- **クライアント Delete**: `Subscription.DeleteItemsAsync()` は `RemoveItem()` 済みの項目だけを削除する。
  `RemoveItem()` しないとサーバーに要求が届かない。
- **クライアント Transfer**: `Subscription.TransferAsync()` 直呼び出しはサーバーへ TransferSubscriptions を
  送らない。`Session.TransferSubscriptionsAsync()` を使う。SDK は匿名ユーザーの Transfer を
  Sign / SignAndEncrypt チャンネル以外では `BadUserAccessDenied` で拒否する（SecurityPolicy None では不可）。

## Method ノード（はまった順）

1. `MethodState.InputArguments` / `OutputArguments` は SDK の既定が **null**。
   `Initialize` を呼ぶと `BadDecodingError` になるため、`PropertyState<Argument[]>` を**手動生成して `AddChild`** する。
2. `Argument` に `NodeId` を付けないと `AddPredefinedNode` で **NullReferenceException**。
3. `Call` の override は 2 経路必要:
   - `ICallableDriver` 実装ドライバ → ドライバ側メソッドを呼んで出力引数を返す
   - 方式 A（DESIGN §8.4.11）→ `IWritableDriver.WriteAsync` に `WriteValue`（`DataType` で変換）を書いて完了。
     `WriteTarget` が `Address` の代替になる
4. 入力/出力引数の値検証（型・個数）は未実装。実装する場合はここで止める。

## ApplicationConfiguration

```csharp
new ApplicationConfiguration()
  .Build(applicationUri, productUri)
  .AsServer(baseAddresses)
  .AddUnsecurePolicyNone(true)
  .CreateAsync();
```

- `ServerBase.StartAsync(ApplicationConfiguration, CancellationToken, Uri[])` / `StopAsync`
- **設定バインド時に endpoint が重複すると起動失敗**する（過去に実際に踏んだ）。
  `baseAddresses` を二重に足していないか確認する。
- `DisplayName` / `Description` はロケール割り当てを忘れると英語固定になる（§12.7）。

## 未対応 NodeClass

`ObjectType` / `VariableType` / `DataType` / `ReferenceType` の NodeEntry は未対応。
**黙って無視せず起動時に明示的にエラーにする**こと（サイレント失敗が一番調べにくい）。
カスタム Structure / Enumeration の実体 NodeId・Encoding ノードも未生成（標準型を割り当てている）。

## 参照

- 実装: `src/Uaether.Server/`（`UaetherNodeManager.cs` / `UaetherServerHost.cs`）
- 調査メモ・残課題: [docs/progress/D4-ua-server.md](../../../../docs/progress/D4-ua-server.md)
