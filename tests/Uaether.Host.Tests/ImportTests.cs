using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.AddressSpace;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="UaetherBackend"/> のインポート（NodeSet2 / CSV）テスト（→ Issue #11 / DESIGN.md §4.4）。
/// </summary>
public sealed class ImportTests : IAsyncLifetime, IAsyncDisposable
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
    public async ValueTask DisposeAsync() => await _backend.DisposeAsync();

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task ImportCsv_AddsVariableNodes()
    {
        var before = _backend.Model.NodeCount;
        var csv = """
            name,data_type
            CsvTag1,Double
            CsvTag2,Int16
            """;

        var result = await _backend.ImportCsvCoreAsync(csv, new Dictionary<string, string>(), dryRun: false, CancellationToken.None);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(2, result.Added);
        Assert.Equal(before + 2, _backend.Model.NodeCount);
    }

    [Fact]
    public async Task ImportCsv_DryRun_DoesNotApply()
    {
        var before = _backend.Model.NodeCount;
        var csv = """
            name,data_type
            CsvDryRun,Double
            """;

        var result = await _backend.ImportCsvCoreAsync(csv, new Dictionary<string, string>(), dryRun: true, CancellationToken.None);

        Assert.Equal(1, result.Added);
        Assert.Equal(before, _backend.Model.NodeCount);
    }

    [Fact]
    public async Task ImportCsv_WithColumnMapping_ResolvesCustomHeader()
    {
        var csv = """
            タグ名,型
            MappedTag,Double
            """;
        var mapping = new Dictionary<string, string> { ["name"] = "タグ名", ["data_type"] = "型" };

        var result = await _backend.ImportCsvCoreAsync(csv, mapping, dryRun: true, CancellationToken.None);

        Assert.Equal(1, result.Added);
    }

    [Fact]
    public async Task ImportCsv_MissingNameColumn_ReturnsCsvParseError()
    {
        var csv = """
            data_type
            Double
            """;

        var result = await _backend.ImportCsvCoreAsync(csv, new Dictionary<string, string>(), dryRun: false, CancellationToken.None);

        Assert.Contains(result.Diagnostics, d => d.Code == "CSV_PARSE_ERROR");
    }

    [Fact]
    public async Task ImportNodeSet2_LoadsModel()
    {
        var nodeSet2 = new NodeSet2Exporter().Export(_backend.Model);
        var before = _backend.Revision;

        var result = await _backend.ImportXmlCoreAsync(nodeSet2, dryRun: false, CancellationToken.None);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.True(result.Revision > before);
        Assert.Equal(_backend.Model.NodeCount, result.Added + result.Modified);
    }

    [Fact]
    public async Task ApplyEdit_AfterNodeSet2Import_ReturnsEditError()
    {
        var nodeSet2 = new NodeSet2Exporter().Export(_backend.Model);
        _ = await _backend.ImportXmlCoreAsync(nodeSet2, dryRun: false, CancellationToken.None);

        var result = await _backend.ApplyEditAsync(
            new EditRequest(
                EditOperationKind.Add,
                _backend.Revision,
                ParentNodeId: "ns=1;i=5000",
                XmlFragment: """
                    <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9500"
                                  BrowseName="1:AfterNodeSet2" DisplayName="AfterNodeSet2"
                                  NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                                  DataType="Double" AccessLevel="CurrentRead" />
                    """),
            CancellationToken.None);

        Assert.Contains(result.Diagnostics, d => d.Code == "EDIT_ERROR");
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
