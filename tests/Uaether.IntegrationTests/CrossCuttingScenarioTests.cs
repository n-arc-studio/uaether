using Opc.Ua;
using Opc.Ua.Client;
using Uaether.AddressSpace;
using Uaether.Host;

namespace Uaether.IntegrationTests;

/// <summary>
/// 横断シナリオ（→ Issue #52 / D7）：Method 呼び出し（方式 A）、ApplyEdit Add → Undo、
/// 変換パイプライン（Outbound Clamp Reject）経由の書き込み、品質伝播（デバイス切断 → Bad）。
/// </summary>
public sealed class CrossCuttingScenarioTests : IAsyncLifetime, IAsyncDisposable
{
    private const string ScenarioXml = """
        <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
          <uaether:Namespaces>
            <uaether:Namespace Index="1" Uri="urn:uaether:test" />
          </uaether:Namespaces>
          <uaether:Nodes>
            <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Line" DisplayName="Line"
                          NodeClass="Object" />
            <uaether:Node NodeId="ns=1;i=5001" BrowseName="1:Tag" DisplayName="Tag"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Int16" AccessLevel="CurrentRead">
              <uaether:DriverMapping DeviceId="plc" Address="40001" DataType="Int16" />
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=5002" BrowseName="1:Setpoint" DisplayName="Setpoint"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Int16" AccessLevel="CurrentRead|CurrentWrite">
              <uaether:DriverMapping DeviceId="plc" Address="40002" DataType="Int16" />
              <uaether:Transform Direction="Outbound">
                <Clamp Low="0" High="100" OnViolation="Reject" />
              </uaether:Transform>
            </uaether:Node>
            <uaether:Node NodeId="ns=1;i=5100" BrowseName="1:Start" DisplayName="Start"
                          NodeClass="Method" ParentNodeId="ns=1;i=5000">
              <uaether:DriverMapping DeviceId="plc" WriteTarget="40002" WriteValue="42" DataType="Int16" />
              <uaether:Operation />
            </uaether:Node>
          </uaether:Nodes>
        </uaether:AddressSpace>
        """;

    /// <summary>
    /// サブスクリプション確立・品質伝播の待ち上限。<c>dotnet test uaether.slnx</c> はテスト
    /// プロジェクトを並列実行するため、共有ランナー（4 コア）では UA サーバーのパブリッシュが
    /// 遅延する。15 秒はギリギリだったため、切断検知（ReadTimeout 2 秒）を差し引いても
    /// 十分な余裕を持たせる。
    /// </summary>
    private static readonly TimeSpan SubscribeTimeout = TimeSpan.FromSeconds(30);

    private readonly BackendHostFixture _fixture = new(ScenarioXml);

    /// <inheritdoc />
    public async Task InitializeAsync() => await _fixture.InitializeAsync();

    /// <inheritdoc />
    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task MethodCall_WayA_WritesWriteValueToRegister()
    {
        using var session = await CoreScenarioHelpers.CreateSessionAsync(_fixture.EndpointUrl, "method");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        // 方式 A: DriverMapping の WriteValue をそのまま書き込む（→ §8.4.11.2）
        var outputs = session.Call(new NodeId(5000, ns), new NodeId(5100, ns));
        Assert.Empty(outputs);

        // WriteValue="42" → WriteTarget 40002（保持レジスタ 1 始まり伝統記法の 2 番目）
        Assert.True(
            await CoreScenarioHelpers.WaitForAsync(() => _fixture.Slave.GetHoldingRegister(2) == 42, TimeSpan.FromSeconds(5)),
            $"Method 呼び出し後 40002 が 42 になりませんでした（現値: {_fixture.Slave.GetHoldingRegister(2)}）。");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ApplyEdit_AddThenUndo_NodeAppearsAndDisappearsInUa()
    {
        // Add: ドライバ未割当の Variable を追加（→ Issue #6 との統合）
        var fragment = """
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=6000"
                          BrowseName="1:Added" DisplayName="Added" NodeClass="Variable"
                          ParentNodeId="ns=1;i=5000" DataType="Int16" AccessLevel="CurrentRead" />
            """;
        var addResult = await _fixture.Backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.Add, _fixture.Backend.Revision, XmlFragment: fragment),
            CancellationToken.None);
        Assert.DoesNotContain(addResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ns=1;i=6000", _fixture.Backend.CurrentXml, StringComparison.Ordinal);

        // UA 側で読み取り可能になること（リロードでサーバー再起動 → 新セッション）
        using (var session = await CoreScenarioHelpers.CreateSessionAsync(_fixture.EndpointUrl, "add"))
        {
            var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");
            var value = session.ReadValue(new NodeId(6000, ns));
            Assert.True(
                Opc.Ua.StatusCode.IsGood(value.StatusCode) || value.StatusCode.Code == StatusCodes.UncertainInitialValue,
                $"追加ノードの読み取りが想定外の品質: {value.StatusCode}");
        }

        // Undo: Add を取り消し → UA から消えること
        var undoResult = await _fixture.Backend.UndoAsync(CancellationToken.None);
        Assert.DoesNotContain(undoResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("ns=1;i=6000", _fixture.Backend.CurrentXml, StringComparison.Ordinal);

        using var session2 = await CoreScenarioHelpers.CreateSessionAsync(_fixture.EndpointUrl, "undo");
        var ns2 = (ushort)session2.NamespaceUris.GetIndex("urn:uaether:test");
        var error = Assert.Throws<ServiceResultException>(() => session2.ReadValue(new NodeId(6000, ns2)));
        Assert.Equal(StatusCodes.BadNodeIdUnknown, error.StatusCode);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task OutboundClampReject_WritesInRangeOnly()
    {
        using var session = await CoreScenarioHelpers.CreateSessionAsync(_fixture.EndpointUrl, "clamp");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");
        var nodeId = new NodeId(5002, ns);

        // 範囲外（150 > High=100）→ Reject で Bad（→ §4.6.4）
        var rejectedResults = Write(session, nodeId, (short)150);
        Assert.True(Opc.Ua.StatusCode.IsBad(rejectedResults[0]), $"範囲外書き込みが Bad でない: {rejectedResults[0]}");
        Assert.NotEqual((ushort)150, _fixture.Slave.GetHoldingRegister(2));

        // 範囲内（50）→ レジスタへ到達
        var acceptedResults = Write(session, nodeId, (short)50);
        Assert.True(Opc.Ua.StatusCode.IsGood(acceptedResults[0]), $"範囲内書き込みが Bad: {acceptedResults[0]}");
        Assert.True(
            await CoreScenarioHelpers.WaitForAsync(() => _fixture.Slave.GetHoldingRegister(2) == 50, TimeSpan.FromSeconds(5)),
            $"書き込みがレジスタに反映されませんでした（現値: {_fixture.Slave.GetHoldingRegister(2)}）。");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DeviceDisconnect_MonitoredItemReceivesBadQuality()
    {
        using var session = await CoreScenarioHelpers.CreateSessionAsync(_fixture.EndpointUrl, "quality");
        var ns = (ushort)session.NamespaceUris.GetIndex("urn:uaether:test");

        var subscription = new Subscription(session.DefaultSubscription, false)
        {
            PublishingInterval = 100,
            PublishingEnabled = true,
        };
        Assert.True(session.AddSubscription(subscription));

        var badReceived = false;
        var goodReceived = false;
        var item = new MonitoredItem(subscription.DefaultItem, false, false)
        {
            StartNodeId = new NodeId(5001, ns),
            AttributeId = Attributes.Value,
            SamplingInterval = 50,
            QueueSize = 10,
            DiscardOldest = true,
            MonitoringMode = MonitoringMode.Reporting,
        };
        item.Notification += (_, e) =>
        {
            if (e.NotificationValue is not MonitoredItemNotification notification)
            {
                return;
            }

            if (Opc.Ua.StatusCode.IsBad(notification.Value.StatusCode))
            {
                badReceived = true;
            }
            else if (Opc.Ua.StatusCode.IsGood(notification.Value.StatusCode))
            {
                goodReceived = true;
            }
        };
        subscription.AddItem(item);
        await subscription.CreateAsync(CancellationToken.None);

        // MonitoredItem のポーリング（PullTtl = SamplingInterval）が 1 回走るのを確認してから切る。
        // 切断前に読まれた Good が最初の通知になり得るため、この待ち無しでは Bad 受信前に
        // サブスクリプション作成完了とみなしてしまい flaky になる（→ CI ubuntu ランナーで再現）
        Assert.True(
            await CoreScenarioHelpers.WaitForAsync(() => goodReceived, SubscribeTimeout),
            "切断前に Good 品質の通知が届きませんでした（テスト前提の購読が確立していません）。");

        // スレーブ停止 → ドライバ読み取り失敗 → Bad 品質が MonitoredItem に伝播（→ §8.4.2）
        await _fixture.Slave.StopAsync();

        Assert.True(
            await CoreScenarioHelpers.WaitForAsync(() => badReceived, SubscribeTimeout),
            "デバイス切断後も Bad 品質の通知が届きませんでした。");
    }

    private static StatusCodeCollection Write(Session session, NodeId nodeId, short value)
    {
        var writes = new WriteValueCollection
        {
            new WriteValue
            {
                NodeId = nodeId,
                AttributeId = Attributes.Value,
                Value = new DataValue(new Variant(value)),
            },
        };
        session.Write(null, writes, out var results, out _);
        return results;
    }
}
