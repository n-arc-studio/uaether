using System.Collections.Concurrent;
using System.Globalization;
using Opc.Ua;
using Opc.Ua.Client;

namespace Uaether.Server.Tests;

/// <summary>
/// Subscription / MonitoredItem の統合テスト（→ DESIGN.md §8.4.2 / Issue #20）。
/// インプロセスの OPC UA サーバーに本物のクライアントを接続し、
/// 値変化通知・Deadband・Queue・Transfer・サンプリング間隔ネゴシエーションを検証する。
/// </summary>
public sealed class MonitoredItemIntegrationTests
{
    // OPC UA 属性 ID（Specification Part 3 附表）
    private const ushort ValueAttribute = 13;

    private const string SingleVariableXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead|CurrentWrite">
              <uaether:DriverMapping DeviceId="test" Address="Tag" DataType="Double" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private const string DeadbandXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="test" Address="Tag" DataType="Double" />
              <uaether:Transform Direction="Inbound">
                <Deadband Abs="5" />
              </uaether:Transform>
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private const string PercentDeadbandXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" NodeClass="Variable"
                          DataType="Double" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="test" Address="Tag" DataType="Double" />
              <uaether:Transform Direction="Inbound">
                <Deadband Percent="10" />
              </uaether:Transform>
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;


    [Fact]
    [Trait("Category", "Integration")]
    public async Task Subscribe_PushValue_ReceivesNotification()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(SingleVariableXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("subscribe");

        var received = new ConcurrentQueue<double>();
        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        driver.Push("Tag", 42.0);

        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(42.0), TimeSpan.FromSeconds(10)),
            $"42.0 の通知が届きませんでした。受信: [{string.Join(", ", received)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Subscribe_DeleteItem_DriverSubscriptionReleased()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(SingleVariableXml, driver, "Test");
        await host.InitializeAsync();

        // 購読前はドライバをポーリングしない
        using var session = await host.CreateSessionAsync("lifecycle");
        Assert.Equal(0, driver.ActiveSubscriptionCount);

        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);
        Assert.Equal(1, driver.ActiveSubscriptionCount);

        // クライアント側で RemoveItem した項目だけが DeleteItemsAsync で削除される
        subscription.RemoveItem(item);
        await subscription.DeleteItemsAsync(CancellationToken.None);
        Assert.True(
            await WaitForAsync(() => driver.ActiveSubscriptionCount == 0, TimeSpan.FromSeconds(5)),
            "MonitoredItem 削除後にドライバ購読が解除されませんでした。");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeadbandAbsolute_SmallChange_Suppressed()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(DeadbandXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("deadband-abs");

        var received = new ConcurrentQueue<double>();
        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        driver.Push("Tag", 100.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(100.0), TimeSpan.FromSeconds(10)),
            "初期値 100.0 が届きませんでした");

        // Deadband Abs=5 未満の変化は抑制される
        driver.Push("Tag", 102.0);
        await Task.Delay(1000);
        Assert.DoesNotContain(102.0, received);

        // 閾値超の変化は届く
        driver.Push("Tag", 110.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(110.0), TimeSpan.FromSeconds(10)),
            $"110.0 の通知が届きませんでした。受信: [{string.Join(", ", received)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeadbandPercent_SmallChange_Suppressed()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(PercentDeadbandXml, driver, "Test");
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("deadband-percent");

        var received = new ConcurrentQueue<double>();
        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        driver.Push("Tag", 100.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(100.0), TimeSpan.FromSeconds(10)),
            "初期値 100.0 が届きませんでした");

        // 前回値の 10%（=10）未満は抑制
        driver.Push("Tag", 105.0);
        await Task.Delay(1000);
        Assert.DoesNotContain(105.0, received);

        driver.Push("Tag", 120.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(120.0), TimeSpan.FromSeconds(10)),
            $"120.0 の通知が届きませんでした。受信: [{string.Join(", ", received)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task QueueSizeWithDiscardOldest_KeepsLatestValues()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(
            SingleVariableXml,
            driver,
            "Test",
            defaultSamplingInterval: TimeSpan.FromMilliseconds(50));
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("queue-discard-oldest");

        var received = new ConcurrentQueue<double>();
        // 公開を止めてサーバー側キューに溜める
        var subscription = CreateSubscription(session, publishingInterval: 2000, publishingEnabled: false);
        var item = CreateItem(session, subscription, samplingInterval: 50, queueSize: 2, discardOldest: true);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        for (var value = 1.0; value <= 6.0; value++)
        {
            driver.Push("Tag", value);
            await Task.Delay(80);
        }

        await subscription.SetPublishingModeAsync(true, CancellationToken.None);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(6.0), TimeSpan.FromSeconds(10)),
            $"6.0 の通知が届きませんでした。受信: [{string.Join(", ", received)}]");

        var values = received.ToArray();
        Assert.DoesNotContain(1.0, values);
        Assert.True(values.Length < 6, $"古い値が破棄されずに全部届きました: [{string.Join(", ", values)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task QueueSizeWithoutDiscardOldest_KeepsOldestValues()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(
            SingleVariableXml,
            driver,
            "Test",
            defaultSamplingInterval: TimeSpan.FromMilliseconds(50));
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("queue-discard-newest");

        var received = new ConcurrentQueue<double>();
        var subscription = CreateSubscription(session, publishingInterval: 2000, publishingEnabled: false);
        var item = CreateItem(session, subscription, samplingInterval: 50, queueSize: 2, discardOldest: false);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        for (var value = 1.0; value <= 6.0; value++)
        {
            driver.Push("Tag", value);
            await Task.Delay(80);
        }

        await subscription.SetPublishingModeAsync(true, CancellationToken.None);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(1.0), TimeSpan.FromSeconds(10)),
            $"1.0 の通知が届きませんでした。受信: [{string.Join(", ", received)}]");
        await Task.Delay(500);

        // SDK の DiscardOldest=false は「キュー満杯時に最後のキュー値を新値で
        // 上書き」する（→ DataChangeQueueHandler）。最古の値は保持され、
        // 中間値は間引かれる。
        var values = received.ToArray();
        Assert.True(values.Length < 6, $"古い値が破棄されずに全部届きました: [{string.Join(", ", values)}]");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MinimumSamplingInterval_NegotiatedWithDriverCapabilities()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(500));
        await using var host = new UaServerTestHost(
            SingleVariableXml,
            driver,
            "Test",
            defaultSamplingInterval: TimeSpan.FromMilliseconds(250));
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("sampling");

        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        // サーバーが revise した値は Status 側に入る（SamplingInterval は要求値のまま）
        Assert.True(
            item.Status.SamplingInterval >= 500.0,
            $"サンプリング間隔がネゴシエートされませんでした: {item.Status.SamplingInterval}");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TransferSubscriptions_NewSessionReceivesNotifications()
    {
        // SDK は匿名ユーザーの TransferSubscriptions を Sign / SignAndEncrypt
        // チャンネル以外では拒否するため、このテストだけ暗号化接続を使う。
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(SingleVariableXml, driver, "Test", useSecurity: true);
        await host.InitializeAsync();
        using var session1 = await host.CreateSessionAsync("transfer-source");
        using var session2 = await host.CreateSessionAsync("transfer-target");

        var received = new ConcurrentQueue<double>();
        var subscription = CreateSubscription(session1, publishingInterval: 100);
        var item = CreateItem(session1, subscription, samplingInterval: 50);
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue(Convert.ToDouble(notification.Value.Value, CultureInfo.InvariantCulture));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        driver.Push("Tag", 1.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(1.0), TimeSpan.FromSeconds(10)),
            "転送前に 1.0 が届きませんでした");

        // TransferSubscriptions サービスを送るのは Session 側。
        // Subscription.TransferAsync 直呼び出しはサーバーへ要求を出さないため不可。
        Assert.True(await session2.TransferSubscriptionsAsync(
            [subscription],
            false,
            CancellationToken.None));

        driver.Push("Tag", 2.0);
        Assert.True(
            await WaitForAsync(() => received.ToArray().Contains(2.0), TimeSpan.FromSeconds(10)),
            $"転送後に 2.0 が届きませんでした。受信: [{string.Join(", ", received)}]");
    }

    private static Subscription CreateSubscription(
        Session session,
        int publishingInterval,
        bool publishingEnabled = true)
    {
        var subscription = new Subscription(session.DefaultSubscription, false)
        {
            PublishingInterval = publishingInterval,
            PublishingEnabled = publishingEnabled,
            KeepAliveCount = 10,
            LifetimeCount = 100,
        };
        Assert.True(session.AddSubscription(subscription));
        return subscription;
    }

    private static MonitoredItem CreateItem(
        Session session,
        Subscription subscription,
        int samplingInterval,
        uint queueSize = 10,
        bool discardOldest = true)
    {
        var item = new MonitoredItem(subscription.DefaultItem, false, false)
        {
            StartNodeId = ResolveTagNodeId(session),
            AttributeId = ValueAttribute,
            SamplingInterval = samplingInterval,
            QueueSize = queueSize,
            DiscardOldest = discardOldest,
            MonitoringMode = MonitoringMode.Reporting,
        };
        return item;
    }

    private static NodeId ResolveTagNodeId(Session session)
    {
        var namespaceIndex = session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(namespaceIndex >= 0, "urn:uaether:test namespace がセッションにありません。");
        return new NodeId(5000, checked((ushort)namespaceIndex));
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
