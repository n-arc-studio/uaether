using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace Uaether.IntegrationTests;

/// <summary>
/// Phase 1 出口条件のコアシナリオ（→ DESIGN.md §15 / Issue #14 / #49）。
/// NModbus スレーブのレジスタ値を変化させ、uaether OPC UA サーバーの
/// MonitoredItem を外部クライアントが購読して値変化・品質を受け取れることを検証する。
/// </summary>
public sealed class ModbusToUaCoreScenarioTests : IAsyncLifetime, IAsyncDisposable
{
    private const ushort ValueAttribute = 13;

    private const string ModbusXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Tag" DisplayName="Tag"
                          NodeClass="Variable" DataType="Int16" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="plc" Address="40001" DataType="Int16" />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    private readonly BackendHostFixture _fixture = new(ModbusXml);

    /// <inheritdoc />
    public async Task InitializeAsync() => await _fixture.InitializeAsync();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ModbusRegisterChange_UaClientReceivesValue()
    {
        using var session = await CreateSessionAsync("core");
        var namespaceIndex = session.NamespaceUris.GetIndex("urn:uaether:test");
        Assert.True(namespaceIndex >= 0, "urn:uaether:test namespace がセッションにありません。");

        var received = new ConcurrentQueue<(short Value, Opc.Ua.StatusCode Status)>();
        var subscription = new Subscription(session.DefaultSubscription, false)
        {
            PublishingInterval = 100,
            PublishingEnabled = true,
            KeepAliveCount = 10,
            LifetimeCount = 100,
        };
        Assert.True(session.AddSubscription(subscription));

        var item = new MonitoredItem(subscription.DefaultItem, false, false)
        {
            StartNodeId = new NodeId(5000, checked((ushort)namespaceIndex)),
            AttributeId = ValueAttribute,
            SamplingInterval = 50,
            QueueSize = 10,
            DiscardOldest = true,
            MonitoringMode = MonitoringMode.Reporting,
        };
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is MonitoredItemNotification notification)
            {
                received.Enqueue((
                    Convert.ToInt16(notification.Value.Value, CultureInfo.InvariantCulture),
                    notification.Value.StatusCode));
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        // スレーブのレジスタ値を変化させる（40001 → 保持レジスタ 0）
        _fixture.Slave.SetHoldingRegister(1, 1234);

        Assert.True(
            await WaitForAsync(() => received.ToArray().Any(t => t.Value == 1234), TimeSpan.FromSeconds(15)),
            $"1234 の通知が届きませんでした。受信: [{string.Join(", ", received.Select(t => t.Value))}]");

        // 品質は Good で届くこと
        Assert.All(received.ToArray().Where(t => t.Value == 1234), t => Assert.True(Opc.Ua.StatusCode.IsGood(t.Status)));
    }

    private async Task<Session> CreateSessionAsync(string sessionName)
    {
        var application = new ApplicationInstance
        {
            ApplicationName = "uaether-integration-client",
            ApplicationType = ApplicationType.Client,
        };
        var pkiRoot = Path.Combine(Path.GetTempPath(), "uaether-integration-tests", $"client-pki-{Guid.NewGuid():N}");
        var configuration = await application
            .Build($"urn:uaether:integration-client:{Guid.NewGuid():N}", "urn:uaether:product")
            .AsClient()
            .AddSecurityConfiguration("CN=uaether-integration-client", Path.Combine(pkiRoot, "own"), Path.Combine(pkiRoot, "trusted"), Path.Combine(pkiRoot, "rejected"))
            .SetAutoAcceptUntrustedCertificates(true)
            .SetAddAppCertToTrustedStore(false)
            .CreateAsync(CancellationToken.None);

        var endpoint = CoreClientUtils.SelectEndpoint(configuration, _fixture.EndpointUrl, false, 10_000);
        var configuredEndpoint = new ConfiguredEndpoint(null, endpoint, EndpointConfiguration.Create(configuration));
        return await Session.Create(
            configuration,
            configuredEndpoint,
            false,
            false,
            sessionName,
            60_000,
            null,
            null,
            CancellationToken.None);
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

            await Task.Delay(50);
        }

        return false;
    }
}
