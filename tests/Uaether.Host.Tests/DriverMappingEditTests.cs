using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.AddressSpace;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// ドライバ割当の割当 / 更新 / 解除（SetDriverMapping）テスト（→ Issue #65 / UIUX.md §7 A15）。
/// 割当時の UA0012 検証・rev +1・Undo 可・他子要素（Transform）の保持を検証する。
/// </summary>
public sealed class DriverMappingEditTests : IAsyncLifetime, IAsyncDisposable
{
    private UaetherBackend _backend = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:Server:BaseAddresses:0"] = $"opc.tcp://localhost:{FreePort()}/uaether-test",
                ["Uaether:Server:PkiRootPath"] = Path.Combine(Path.GetTempPath(), "uaether-host-tests", $"pki-{Guid.NewGuid():N}"),
                ["Uaether:Devices:0:DeviceId"] = "demo",
                ["Uaether:Devices:0:Protocol"] = "Virtual",
                ["Uaether:Devices:0:DisplayName"] = "Demo simulator",
            })
            .Build();
        ILoggerFactory loggerFactory = new NullLoggerFactory();
        _backend = new UaetherBackend(configuration, loggerFactory);
        await _backend.StartAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _backend.DisposeAsync();
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task<NodeEntry> AddProbeAsync(string xmlFragment)
    {
        var add = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.Add, _backend.Revision, ParentNodeId: "ns=1;i=5000", XmlFragment: xmlFragment),
            CancellationToken.None);
        Assert.DoesNotContain(add.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
    }

    private static Dictionary<string, string?> Mapping(string deviceId, params (string Key, string? Value)[] extra)
    {
        var attributes = new Dictionary<string, string?> { ["DeviceId"] = deviceId };
        foreach (var (key, value) in extra)
        {
            attributes[key] = value;
        }

        return attributes;
    }

    [Fact]
    public async Task SetDriverMapping_Assign_CreatesChild_AndIncrementsRevision()
    {
        await AddProbeAsync("""
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9200"
                          BrowseName="1:DmProbe" DisplayName="DmProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0" />
            """);
        var revision = _backend.Revision;

        var result = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, revision, "ns=1;i=9200",
                Attributes: Mapping("demo", ("RegisterType", "Holding"), ("Address", "40002"),
                    ("DataType", "Int16"), ("Scale", "0.1"), ("Unit", "°C"))),
            CancellationToken.None);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(revision + 1, result.Revision);
        Assert.Contains("""<uaether:DriverMapping DeviceId="demo" RegisterType="Holding" Address="40002" DataType="Int16" Scale="0.1" Unit="°C" />""", _backend.CurrentXml);

        var entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Equal("demo", entry.DriverMapping?.DeviceId);
        Assert.Equal(0.1, entry.DriverMapping?.Scale);
        Assert.True(_backend.CanUndo);
    }

    [Fact]
    public async Task SetDriverMapping_UnknownDevice_FailsWithUa0012_AndNoRevisionChange()
    {
        await AddProbeAsync("""
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9200"
                          BrowseName="1:DmProbe" DisplayName="DmProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0" />
            """);
        var revision = _backend.Revision;

        var result = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, revision, "ns=1;i=9200",
                Attributes: Mapping("ghost-plc", ("Address", "40002"))),
            CancellationToken.None);

        var ua0012 = Assert.Single(result.Diagnostics, d => d.Code == "UA0012");
        Assert.Equal(DiagnosticSeverity.Error, ua0012.Severity);
        Assert.Equal(revision, result.Revision);
        Assert.DoesNotContain("ghost-plc", _backend.CurrentXml);
    }

    [Fact]
    public async Task SetDriverMapping_Remove_RemovesChildOnly()
    {
        await AddProbeAsync("""
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9200"
                          BrowseName="1:DmProbe" DisplayName="DmProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0">
              <uaether:DriverMapping DeviceId="demo" Address="40001" />
              <uaether:EngineeringUnits Symbol="°C" />
            </uaether:Node>
            """);
        var revision = _backend.Revision;

        var result = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, revision, "ns=1;i=9200",
                Attributes: Mapping(string.Empty)),
            CancellationToken.None);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(revision + 1, result.Revision);
        var entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Null(entry.DriverMapping);
        Assert.Equal("°C", entry.EngineeringUnits?.Symbol);
    }

    [Fact]
    public async Task SetDriverMapping_Update_PreservesOtherChildren_AndUndoRestores()
    {
        await AddProbeAsync("""
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9200"
                          BrowseName="1:DmProbe" DisplayName="DmProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0">
              <uaether:DriverMapping DeviceId="demo" Address="40001" RegisterType="Holding" />
              <uaether:Transform Direction="Inbound"><Clamp Low="0" High="100" /></uaether:Transform>
            </uaether:Node>
            """);
        var revision = _backend.Revision;

        var result = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, revision, "ns=1;i=9200",
                Attributes: Mapping("demo", ("Address", "40009"), ("RegisterType", "Holding"))),
            CancellationToken.None);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Equal("40009", entry.DriverMapping?.Address);
        Assert.Single(entry.Transforms);

        var undo = await _backend.UndoAsync(CancellationToken.None);
        // Undo も新リビジョンで復元する（apply +1、undo +1）
        Assert.Equal(revision + 2, undo.Revision);
        entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Equal("40001", entry.DriverMapping?.Address);
    }

    [Fact]
    public async Task SetDriverMapping_Range_SetsAndRemovesEurange()
    {
        await AddProbeAsync("""
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9200"
                          BrowseName="1:DmProbe" DisplayName="DmProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0" />
            """);

        var assign = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, _backend.Revision, "ns=1;i=9200",
                Attributes: Mapping("demo", ("Address", "40002"), ("RangeLow", "0"), ("RangeHigh", "120"))),
            CancellationToken.None);
        Assert.DoesNotContain(assign.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        // XSD シーケンス順: DriverMapping は EURange より前
        var xml = _backend.CurrentXml;
        Assert.True(xml.IndexOf("<uaether:DriverMapping", StringComparison.Ordinal) < xml.IndexOf("<uaether:EURange", StringComparison.Ordinal),
            "DriverMapping が EURange より前にあるべき（XSD シーケンス順）");
        var entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Equal(0, entry.EURange?.Low);
        Assert.Equal(120, entry.EURange?.High);

        var remove = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.SetDriverMapping, _backend.Revision, "ns=1;i=9200",
                Attributes: Mapping("demo", ("Address", "40002"), ("RangeLow", ""), ("RangeHigh", ""))),
            CancellationToken.None);
        Assert.DoesNotContain(remove.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        entry = _backend.GetLiveNodes().First(n => n.Entry.NodeId.ToString() == "ns=1;i=9200").Entry;
        Assert.Null(entry.EURange);
        Assert.Equal("demo", entry.DriverMapping?.DeviceId);
    }
}
