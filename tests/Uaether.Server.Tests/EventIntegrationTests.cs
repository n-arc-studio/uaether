using System.Collections.Concurrent;
using System.Globalization;
using Opc.Ua;
using Opc.Ua.Client;

namespace Uaether.Server.Tests;

/// <summary>
/// Event / EventFilter / Retain / Alarm / ヒストリカルイベントの統合テスト（→ DESIGN.md §8.4 / Issue #21）。
/// インプロセスの OPC UA サーバーに本物のクライアントを接続し、
/// イベント発行 → EventFilter 受信、Retain 再配信、<c>Events = true</c> 履歴読み取りを検証する。
/// </summary>
public sealed class EventIntegrationTests
{
    // イベント購読は EventNotifier 属性（=12）に対して行う（→ Specification Part 3 附表 / Part 4 5.12.19）
    private const uint EventNotifierAttribute = Attributes.EventNotifier;

    private const string EventXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="test" Address="Tag" DataType="Double" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private const string AlarmXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Temp" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="test" Address="Temp" DataType="Double" />
              <uaether:AlarmLimits Low="10" High="80" CriticalHigh="95" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RaiseDeviceAlarm_EventFilterSubscription_ReceivesEvent()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(EventXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("events");

        var received = new ConcurrentQueue<(string Message, ushort Severity)>();
        var subscription = CreateSubscription(session);
        var item = CreateEventItem(session, subscription, ObjectTypeIds.BaseEventType);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is EventFieldList fieldList)
            {
                var severity = Convert.ToUInt16(fieldList.EventFields[1].Value, CultureInfo.InvariantCulture);
                var message = fieldList.EventFields[2].Value is LocalizedText text ? text.Text ?? "" : "";
                received.Enqueue((message, severity));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);
        Assert.True(ServiceResult.IsGood(item.Status.Error), $"MonitoredItem の作成に失敗: {item.Status.Error}");

        host.Events!.RaiseDeviceAlarm(null, EventSeverity.Medium, "テストアラーム");

        Assert.True(
            await WaitForAsync(() => received.ToArray().Any(r => r.Message == "テストアラーム"), TimeSpan.FromSeconds(10)),
            $"DeviceAlarm が EventFilter で受信できませんでした。受信: [{string.Join(", ", received.Select(r => r.Message))}]");

        var alarm = received.First(r => r.Message == "テストアラーム");
        Assert.Equal((ushort)EventSeverity.Medium, alarm.Severity);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task EventFilterOfType_OnlyReceivesMatchingType()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(EventXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("events-filter");

        var nsIndex = ResolveNamespaceIndex(session);
        var deviceAlarmType = new NodeId("uaether:type:DeviceAlarmType", nsIndex);

        var received = new ConcurrentQueue<string>();
        var subscription = CreateSubscription(session);
        // WhereClause を DeviceAlarmType に絞る → StateChange は届かないはず
        var item = CreateEventItem(session, subscription, deviceAlarmType);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is EventFieldList fieldList)
            {
                received.Enqueue(fieldList.EventFields[2].Value is LocalizedText text ? text.Text ?? "" : "");
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        host.Events!.RaiseStateChange(null, EventSeverity.Low, "状態変化メッセージ", 0, 1);
        host.Events.RaiseDeviceAlarm(null, EventSeverity.Medium, "デバイスアラームメッセージ");

        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains("デバイスアラームメッセージ"), TimeSpan.FromSeconds(10)),
            $"DeviceAlarm が OfType(DeviceAlarmType) フィルタを通過しませんでした。受信: [{string.Join(", ", received)}]");
        await Task.Delay(500);
        Assert.DoesNotContain("状態変化メッセージ", received);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LateSubscriber_ReceivesRetainedEvent()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(EventXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("events-retain");

        // 購読前に発行 → Retain に保持される
        host.Events!.RaiseDeviceAlarm(null, EventSeverity.Medium, "Retain テストアラーム");
        Assert.True(
            await WaitForAsync(() => host.Events.RetainedEvents.Count > 0, TimeSpan.FromSeconds(5)),
            "発行後 Retain に保持されませんでした。");

        // 後から購読したクライアントへ再配信される
        var received = new ConcurrentQueue<string>();
        var subscription = CreateSubscription(session);
        var item = CreateEventItem(session, subscription, ObjectTypeIds.BaseEventType);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is EventFieldList fieldList)
            {
                received.Enqueue(fieldList.EventFields[2].Value is LocalizedText text ? text.Text ?? "" : "");
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains("Retain テストアラーム"), TimeSpan.FromSeconds(10)),
            $"後から購読したクライアントへ Retain が再配信されませんでした。受信: [{string.Join(", ", received)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AlarmLimitsExceeded_ReportsConditionEvent()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(AlarmXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("events-alarm");

        var received = new ConcurrentQueue<(string Message, ushort Severity)>();
        var subscription = CreateSubscription(session);
        var item = CreateEventItem(session, subscription, ObjectTypeIds.BaseEventType);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is EventFieldList fieldList)
            {
                var severity = Convert.ToUInt16(fieldList.EventFields[1].Value, CultureInfo.InvariantCulture);
                var message = fieldList.EventFields[2].Value is LocalizedText text ? text.Text ?? "" : "";
                received.Enqueue((message, severity));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        // High(80) を超える値をプッシュ → アラーム条件イベントが発行される
        driver.Push("Temp", 100.0);

        Assert.True(
            await WaitForAsync(() => received.ToArray().Any(r => r.Message.Contains("Temp")), TimeSpan.FromSeconds(10)),
            $"アラーム限界逸脱の条件イベントが発行されませんでした。受信: [{string.Join(", ", received.Select(r => r.Message))}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task HistoryReadEvents_ReturnsPersistedEvent()
    {
        var historyPath = Path.Combine(Path.GetTempPath(), "uaether-tests", $"events-{Guid.NewGuid():N}.db");
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        using var store = new SqliteEventHistoryStore(historyPath);
        await using var host = new UaServerTestHost(EventXml, driver, "Test", eventHistory: store);
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("events-history");

        host.Events!.RaiseDeviceAlarm(null, EventSeverity.Medium, "履歴テストアラーム");
        Assert.True(
            await WaitForAsync(() => host.Events.RetainedEvents.Count > 0, TimeSpan.FromSeconds(5)),
            "イベントが発行されませんでした。");

        var nsIndex = ResolveNamespaceIndex(session);
        var eventsNodeId = new NodeId("uaether:Events", nsIndex);

        var filter = new EventFilter();
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.EventId, Attributes.Value);
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.Severity, Attributes.Value);
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.Message, Attributes.Value);
        filter.WhereClause = new ContentFilter();
        filter.WhereClause.Push(FilterOperator.OfType, new Variant(ObjectTypeIds.BaseEventType));

        var details = new ReadEventDetails
        {
            StartTime = DateTime.UtcNow.AddMinutes(-5),
            EndTime = DateTime.UtcNow.AddMinutes(5),
            NumValuesPerNode = 100,
            Filter = filter,
        };
        var nodesToRead = new HistoryReadValueIdCollection
        {
            new HistoryReadValueId { NodeId = eventsNodeId },
        };

        var response = await session.HistoryReadAsync(
            null,
            new ExtensionObject(details),
            TimestampsToReturn.Both,
            false,
            nodesToRead,
            CancellationToken.None);

        Assert.Single(response.Results);
        var historyData = response.Results[0].HistoryData;
        var fieldList = historyData.Body as HistoryEventFieldList;
        Assert.NotNull(fieldList);
        var message = fieldList!.EventFields[2].Value is LocalizedText text ? text.Text : null;
        Assert.Equal("履歴テストアラーム", message);
    }

    private static Subscription CreateSubscription(Session session, int publishingInterval = 100)
    {
        var subscription = new Subscription(session.DefaultSubscription)
        {
            PublishingInterval = publishingInterval,
            PublishingEnabled = true,
            KeepAliveCount = 10,
            LifetimeCount = 100,
        };
        Assert.True(session.AddSubscription(subscription));
        return subscription;
    }

    private static MonitoredItem CreateEventItem(Session session, Subscription subscription, NodeId whereClauseType)
    {
        var nsIndex = ResolveNamespaceIndex(session);
        var eventsNodeId = new NodeId("uaether:Events", nsIndex);

        var filter = new EventFilter();
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.EventId, Attributes.Value);
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.Severity, Attributes.Value);
        filter.AddSelectClause(ObjectTypeIds.BaseEventType, BrowseNames.Message, Attributes.Value);
        filter.WhereClause = new ContentFilter();
        filter.WhereClause.Push(FilterOperator.OfType, new Variant(whereClauseType));

        var item = new MonitoredItem(subscription.DefaultItem, false, false)
        {
            StartNodeId = eventsNodeId,
            AttributeId = EventNotifierAttribute,
            SamplingInterval = 0,
            QueueSize = 100,
            DiscardOldest = true,
            MonitoringMode = MonitoringMode.Reporting,
            Filter = filter,
        };
        return item;
    }

    private static ushort ResolveNamespaceIndex(Session session)
    {
        var namespaceIndex = session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(namespaceIndex >= 0, "urn:uaether:test namespace がセッションにありません。");
        return checked((ushort)namespaceIndex);
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        return false;
    }
}
