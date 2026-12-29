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

- **単数形 `CreateMonitoredItem` は「項目単位の拒否」経路として呼ばれる**（#28 で訂正）:
  base の `CreateMonitoredItems` は項目ごとに virtual `CreateMonitoredItem`（`protected`）を呼ぶ。
  項目を生成せず拒否したい（例: Backpressure で `Bad_ServerTooBusy`）場合はこの単数形を override し
  `filterResult = null; monitoredItem = null; return (ServiceResult)StatusCodes.BadServerTooBusy;` と返す。
  SDK 自身の拒否経路なので errors がそのままクライアントへ伝播する。
  ※ 複数形 `CreateMonitoredItems` override 内で `errors[i]` にエラーを代入しても、項目を生成しない場合
  SDK の `Subscription` 側が `monitoredItems[i] == null` を見て `Bad_NodeIdUnknown` に**上書き**する
  （→ 拒否には使えない。値の書き換え（Sampling 間引き等）は複数形、拒否は単数形）。
  ※ 旧記載「単数形は一度も呼ばれない」は**ドライバ購読バインド**の観察で、拒否経路では呼ばれる。
  `DeleteMonitoredItem`（単数形）は依然呼ばれず、実際に呼ばれるのは複数形:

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

## 型ノード公開（Issue #1 で対応済み）

`ObjectType` / `VariableType` / `ReferenceType` は公開可能。残る未対応は `DataType` のみ
（→ Issue #4 でカスタム Structure / Enum の実体 NodeId・Encoding と併せて対応）。
**黙って無視せず起動時に明示的にエラーにする**こと（サイレント失敗が一番調べにくい）。

実装で検証済みの事実:

- SDK の実クラス名は `BaseObjectTypeState` / `BaseVariableTypeState` / `ReferenceTypeState`
  （`ObjectTypeState` / `VariableTypeState` は**存在しない**）。`BaseVariableTypeState` は
  abstract なので具象サブクラス（`UaetherVariableTypeState`）を作って instantiate する
- 型ノードの親子は HasComponent ではなく **HasSubtype**。`AddPredefinedNode` が
  `SuperTypeId` を見て TypeTree 登録も行うが、標準型（ns=0）への接続には
  `AddExternalReference(superId, HasSubtype, false, node.NodeId, externalReferences)` が必要
- **`Opc.Ua.LocalizedText` の 2 引数コンストラクタは `(locale, text)` 順**で
  `Uaether.Core.LocalizedText(text, locale)` と逆。誤順だと Text と Locale が入れ替わる
  （`ToSdkLocalizedText` で実際に踏んだ。リフレクションで確定済み）
- `CustomNodeManager2` は自分の `NamespaceUris` を `GetIndexOrAppend` で自動登録する。
  NodeId / BrowseName はハードコードの ns=1 ではなく `NamespaceIndex` プロパティを使う
  （標準名前空間が ns=1 なのでカスタムは ns=2 になりがち）

## Event / EventFilter / Alarm（Issue #21 で確定）

- **イベント購読の属性は `Attributes.EventNotifier`（= 12）**。別 ID（38 など）だと
  `CreateMonitoredItem` が `BadAttributeIdInvalid` を返す。`MasterNodeManager` 側は
  `AttributeId != Attributes.EventNotifier` を `BadFilterNotAllowed` で弾く。
- **`InstanceStateSnapshot` は `(NodeState)` 以外のコンストラクタを持つイベント状態で使えない**。
  `BaseEventState.MemberwiseClone()` が `Activator.CreateInstance(GetType(), Parent)` を呼ぶため
  値が転写されず、クライアントの `EventFields` がすべて `null` になる（通知自体は届くので
  「届かない」と誤診しやすい）。→ 発行ごとに new する状態は**状態そのものを** `ReportEvent` / Retain する。
  再利用する条件状態（Alarm）は Retain せず購読者へ直接報告する。
- **履歴読み取りの対象にするには `EventNotifier |= EventNotifiers.HistoryRead` が必要**。
  `SubscribeToEvents` だけだと `CustomNodeManager2.HistoryRead` がノードを無視する。
- **`BaseEventState` の標準プロパティ（EventId / EventType / SourceNode / Time / Severity / Message）は
  `Initialize(context, source, severity, message)` で生成される**。履歴から再構築した状態へ
  `state.EventId.Value = ...` すると `NullReferenceException`。先に `Initialize` すること。
- **`ReadEventDetails.Filter.WhereClause` は null になり得る**（WhereClause なしで送信される）。
  `Filter.Validate` は通るので、評価前に null チェックが必要。
- **`AlarmLimits` を持つ Variable は MonitoredItem が無くてもドライバ購読を張る**
  （限界逸脱はサーバー側で常時検知するため §8.4.2 の例外）。張らないとイベントが発行されない。

## 参照

- 実装: `src/Uaether.Server/`（`UaetherNodeManager.cs` / `UaetherServerHost.cs`）
- 調査メモ・残課題: [docs/progress/D4-ua-server.md](../../../../docs/progress/D4-ua-server.md)
