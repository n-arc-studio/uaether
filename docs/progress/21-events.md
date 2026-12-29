# Issue #21: Event 型 / EventFilter / Retain / Alarm & Condition / ヒストリカルイベント

状態: 🟡 実装・テスト済み（Phase 4 の先行実装。ConditionRefresh と履歴の ContinuationPoint ページングは残課題）

DESIGN.md §8.4.3（イベント）/ §8.4.4（アラーム）/ §8.4.5（ヒストリカルイベント）。

## 実装済み

1. **イベント型宣言**（`src/Uaether.Server/UaetherEventTypes.cs`）
   - `BaseEventType` から 4 つの具象型を派生: `DeviceAlarmType` / `CommunicationErrorType` /
     `StateChangeType` / `ConfigurationChangeType`。
   - NodeId は `uaether:type:{型名}`（→ `UaetherTypeNodeIds` と同一規約、モデル名前空間）。
   - 追加プロパティ: CommunicationError（`DeviceId` / `LastSuccessTime`）、
     StateChange（`OldState` / `NewState`）、ConfigurationChange（`Editor` / `DiffSummary`）。
2. **イベント状態**（`UaetherEventStates.cs`）
   - `BaseEventState` の具象サブクラス。`GetDefaultTypeDefinitionId` で型 NodeId を返し、
     `GetChildren` / `FindChild` で追加プロパティを BrowseName 解決可能にする。
3. **イベントサービス**（`UaetherEventService.cs`）
   - `RaiseDeviceAlarm` / `RaiseCommunicationError` / `RaiseStateChange` / `RaiseConfigurationChange`。
   - 発行ごとに `notifier.ReportEvent` → Retain リングバッファ（既定 1000、`EventRetainSize`）→
     `IEventHistoryStore` へ永続化。
4. **通知子ノード**（`UaetherNodeManager.CreateEventInfrastructure`）
   - `uaether:Events`（FolderType、`EventNotifier = SubscribeToEvents | HistoryRead`）を
     Objects 直下に登録し `AddRootNotifier` で Server へ結線。
   - イベント型ノードは型テーブルへ登録（→ EventFilter の `OfType` が解決できる）。
5. **Retain 再配信**（`UaetherNodeManager.CreateMonitoredItems`）
   - 項目作成後、`IEventMonitoredItem` へ Retain を `QueueEvent`。各項目の EventFilter が
     適用されるため、型不一致のイベントは配信されない。
6. **アラーム & Condition**（`CreateAlarmMonitors` / `EvaluateAlarms`）
   - `<uaether:AlarmLimits Low High CriticalLow CriticalHigh>` を持つ Variable に対し
     `NonExclusiveLevelAlarmState` を `{nodeId}.Alarm` に生成し `HasCondition` 参照を張る。
   - 値変化ごとに限界を評価し、`SetActiveState` / `SetSeverity` 後 `ReportEvent`。
   - **限界を持つ Variable は MonitoredItem が無くてもドライバ購読を張る**
     （逸脱はサーバー側で常時検知するため、§8.4.2 の「購読なしはポーリングしない」の例外）。
7. **ヒストリカルイベント**（`IEventHistoryStore` / `SqliteEventHistoryStore` / `HistoryReadEvents`）
   - `EventHistoryPath` 設定時に SQLite へ追記（EventId / Time / Type / Severity / Message /
     SourceNodeId / User / Properties JSON）。
   - `Events = true` の HistoryRead に対応。時間範囲クエリ → WhereClause 評価 →
     SelectClauses に従い `HistoryEventFieldList` 化。

## 調査結果（OPC UA SDK 1.5.378.210）

- **イベント購読は `Attributes.EventNotifier`（= 12）に対して行う**。`EventNotifierOf` 等の
  別属性 ID（38 など）を使うと `CreateMonitoredItem` が `BadAttributeIdInvalid` を返す
  （`CustomNodeManager2.CreateMonitoredItem` の `Attributes.IsValid(nodeClass, attributeId)` で弾かれる）。
  `MasterNodeManager` は `AttributeId != Attributes.EventNotifier` を `BadFilterNotAllowed` で拒否する。
- **`InstanceStateSnapshot` は uaether のイベント状態では使えない**。
  スナップショットは `BaseEventState.MemberwiseClone()` 経由で
  `Activator.CreateInstance(GetType(), Parent)` を呼ぶため、`(NodeState)` 引数以外のコンストラクタを
  持つ派生状態では値が転写されず、`EventFields` がすべて `null` になる。
  → 発行ごとに new するイベント状態は **状態そのものを `ReportEvent` / Retain する**。
  再利用する条件状態（Alarm）は Retain せず購読者へ直接報告する。
- **ヒストリカルイベントの対象ノードになるには `EventNotifier` に `HistoryRead` フラグが必要**。
  `CustomNodeManager2.HistoryRead` は `handle.Node is BaseObjectState && (EventNotifier & HistoryRead) != 0`
  のノードだけを `nodesToProcess` に入れる。`SubscribeToEvents` だけだと無視される。
- **`BaseEventState` の標準プロパティ（EventId / EventType / SourceNode / Time / Severity / Message 等）は
  `Initialize(context, source, severity, message)` で生成される**。履歴から再構築した状態へ直接
  `state.EventId.Value = ...` と代入すると `NullReferenceException`。
  → 先に `Initialize` を呼んでから永続化値で上書きする。
- **`ReadEventDetails.Filter.WhereClause` は null になり得る**（クライアントが WhereClause なしで
  送信した場合）。`details.Filter.Validate` は通るため、評価前に null チェックが必要。
- `ServerStatus` 等と同様、`ServerObject` 購読（`StartNodeId = ObjectIds.Server`）は
  `SubscribeToAllEvents` 経由で全 root notifier に届く。uaether:Events 購読は `SubscribeToEvents` 経由。

## 検証結果

- ビルド: `dotnet build uaether.slnx -c Release` 警告 0・エラー 0
- テスト: `Uaether.Server.Tests` 78 件成功（うち `EventIntegrationTests` 5 件、`Trait("Category","Integration")`）
  - `RaiseDeviceAlarm_EventFilterSubscription_ReceivesEvent` — `uaether:Events` を EventFilter で購読し
    DeviceAlarm の Severity / Message を受信
  - `EventFilterOfType_OnlyReceivesMatchingType` — `OfType(DeviceAlarmType)` が StateChange を除外
  - `LateSubscriber_ReceivesRetainedEvent` — 購読前に発行したイベントが Retain から再配信される
  - `AlarmLimitsExceeded_ReportsConditionEvent` — `AlarmLimits High=80` の Variable に 100 を push すると
    条件イベントが発行される
  - `HistoryReadEvents_ReturnsPersistedEvent` — `Events = true` の HistoryRead が永続化イベントを返す
- 全ソリューション: 392 件成功（Core 100 / Audit 14 / Drivers 47 / AddressSpace 66 / Server 78 /
  Transforms 5 / Host 49 / Integration 5 / Security 28）
- ライセンス: 新規 NuGet 依存なし（`Microsoft.Data.Sqlite` は既存）。`build/check-licenses.ps1` は
  PowerShell 7 前提のためこの環境（`pwsh` 未インストール）では未実行。CI の `license` ジョブで検証される。

## 残課題

- `ConditionRefresh`（購読確立時の既存条件の再送）未実装。SDK の `ConditionRefresh` フックは
  root notifier 経由で呼ばれるが、uaether 側で条件状態のリフレッシュイベントを作っていません。
- 履歴の `ContinuationPoint` ページング未実装（1 ノードあたり先頭 1 レコードのみ返す）。
  複数イベントは 1 ExtensionObject にまとめられないため、本格的なページングが必要。
- アラームの `EnabledState` / `Comment` / `Ack`（`AcknowledgeCondition` Method）未実装。
- イベント型ノードの NodeSet2 エクスポート（`uaether:Events` と 4 型が XML に現れない）。
