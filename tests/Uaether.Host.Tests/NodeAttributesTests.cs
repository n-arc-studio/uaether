using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.AddressSpace;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// ノード属性の部分更新（ModifyAttributes）テスト（→ Issue #64 / UIUX.md §7 A1）。
/// 子要素（DriverMapping）を保持すること・Undo で復元できることを検証する。
/// </summary>
public sealed class NodeAttributesTests : IAsyncLifetime, IAsyncDisposable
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

    [Fact]
    public async Task ModifyAttributes_UpdatesOnlyRequestedAttributes_AndPreservesChildren()
    {
        var probeXml = """
            <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9100"
                          BrowseName="1:AttrProbe" DisplayName="AttrProbe"
                          NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                          DataType="Double" AccessLevel="CurrentRead" ValueRank="0">
              <uaether:DriverMapping DeviceId="demo" Address="40001" />
            </uaether:Node>
            """;
        var add = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.Add, _backend.Revision, ParentNodeId: "ns=1;i=5000", XmlFragment: probeXml),
            CancellationToken.None);
        Assert.DoesNotContain(add.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        var result = await _backend.ApplyEditAsync(
            new EditRequest(
                EditOperationKind.ModifyAttributes,
                _backend.Revision,
                "ns=1;i=9100",
                Attributes: new Dictionary<string, string?>
                {
                    ["DisplayName"] = "モーター温度",
                    ["ValueRank"] = "1",
                }),
            CancellationToken.None);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        // 要求した属性だけが変わり、DriverMapping 子要素と BrowseName は保持される。
        Assert.Contains("DisplayName=\"モーター温度\"", _backend.CurrentXml, StringComparison.Ordinal);
        Assert.Contains("ValueRank=\"1\"", _backend.CurrentXml, StringComparison.Ordinal);
        Assert.Contains("BrowseName=\"1:AttrProbe\"", _backend.CurrentXml, StringComparison.Ordinal);
        Assert.Contains("DriverMapping", _backend.CurrentXml, StringComparison.Ordinal);

        var entry = _backend.Model.Nodes.First(n => n.NodeId.ToString() == "ns=1;i=9100");
        Assert.Equal("モーター温度", entry.DisplayName.Text);
        Assert.Equal(1, entry.ValueRank);
        Assert.NotNull(entry.DriverMapping);

        // Undo で元に戻す（→ rev +1・Undo 可の要求）。
        var undo = await _backend.UndoAsync(CancellationToken.None);
        Assert.DoesNotContain(undo.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("DisplayName=\"AttrProbe\"", _backend.CurrentXml, StringComparison.Ordinal);
        Assert.DoesNotContain("モーター温度", _backend.CurrentXml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ModifyAttributes_UnknownNodeId_FailsWithEditError()
    {
        var result = await _backend.ApplyEditAsync(
            new EditRequest(
                EditOperationKind.ModifyAttributes,
                _backend.Revision,
                "ns=1;i=99999",
                Attributes: new Dictionary<string, string?> { ["DisplayName"] = "x" }),
            CancellationToken.None);

        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error && d.Code == "EDIT_ERROR");
    }

    [Fact]
    public async Task ModifyAttributes_RevisionConflict_IsRejected()
    {
        var result = await _backend.ApplyEditAsync(
            new EditRequest(
                EditOperationKind.ModifyAttributes,
                _backend.Revision + 7,
                "ns=1;i=5000",
                Attributes: new Dictionary<string, string?> { ["DisplayName"] = "x" }),
            CancellationToken.None);

        Assert.Contains(result.Diagnostics, d => d.Code == "REVISION_CONFLICT");
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
