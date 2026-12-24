using Opc.Ua;
using Opc.Ua.Client;

namespace Uaether.Server.Tests;

/// <summary>
/// リソース保護（Backpressure）の統合テスト（→ DESIGN.md §12.1 / Issue #28）。
/// 危険水位で新規 MonitoredItem が拒否され、警告水位では Sampling 間隔が間引かれることを検証する。
/// </summary>
public sealed class BackpressureIntegrationTests
{
    private const ushort ValueAttribute = 13;

    private const string SingleVariableXml = """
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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateMonitoredItem_AtCritical_RejectedWithBadServerTooBusy()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(
            SingleVariableXml,
            driver,
            "Test",
            resourceGuard: new FakeResourceGuard(BackpressureLevel.Critical));
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("backpressure-critical");

        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 50);
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        Assert.False(item.Status.Created, "危険水位で MonitoredItem が作成されてしまいました。");
        Assert.NotNull(item.Status.Error);
        Assert.Equal(StatusCodes.BadServerTooBusy, item.Status.Error!.StatusCode);
        Assert.Equal(0, driver.ActiveSubscriptionCount);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateMonitoredItem_AtWarning_NotRejectedButThinned()
    {
        var driver = new TestDriver("test", TimeSpan.FromMilliseconds(10));
        await using var host = new UaServerTestHost(
            SingleVariableXml,
            driver,
            "Test",
            defaultSamplingInterval: TimeSpan.FromMilliseconds(50),
            resourceGuard: new FakeResourceGuard(BackpressureLevel.Warning));
        await host.InitializeAsync();
        using var session = await host.CreateSessionAsync("backpressure-warning");

        var subscription = CreateSubscription(session, publishingInterval: 100);
        var item = CreateItem(session, subscription, samplingInterval: 100);
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        // 警告水位では拒否せず、要求 Sampling 間隔が 1.5 倍に間引かれる（→ 100ms × 1.5 = 150ms 以上）
        Assert.True(item.Status.Created, "警告水位で MonitoredItem が拒否されました。");
        Assert.True(
            item.Status.SamplingInterval >= 150.0,
            $"Sampling 間隔が間引かれていません: {item.Status.SamplingInterval}");
    }

    private static Subscription CreateSubscription(Session session, int publishingInterval)
    {
        var subscription = new Subscription(session.DefaultSubscription, false)
        {
            PublishingInterval = publishingInterval,
            PublishingEnabled = true,
            KeepAliveCount = 10,
            LifetimeCount = 100,
        };
        Assert.True(session.AddSubscription(subscription));
        return subscription;
    }

    private static MonitoredItem CreateItem(Session session, Subscription subscription, int samplingInterval)
    {
        var namespaceIndex = session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(namespaceIndex >= 0, "urn:uaether:test namespace がセッションにありません。");
        return new MonitoredItem(subscription.DefaultItem, false, false)
        {
            StartNodeId = new NodeId(5000, checked((ushort)namespaceIndex)),
            AttributeId = ValueAttribute,
            SamplingInterval = samplingInterval,
            QueueSize = 10,
            DiscardOldest = true,
            MonitoringMode = MonitoringMode.Reporting,
        };
    }

    /// <summary>所定の水位を返す偽ガード。</summary>
    private sealed class FakeResourceGuard : IResourceGuard
    {
        private readonly BackpressureLevel _level;

        public FakeResourceGuard(BackpressureLevel level) => _level = level;

        public BackpressureLevel Level => _level;

        public double SamplingIntervalMultiplier => _level >= BackpressureLevel.Warning ? 1.5 : 1.0;

        public bool RejectNewMonitoredItems => _level == BackpressureLevel.Critical;
    }
}
