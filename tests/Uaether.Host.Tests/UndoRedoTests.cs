using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.AddressSpace;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="UaetherBackend"/> の編集履歴（Undo / Redo）テスト（→ Issue #6 / #51）。
/// OPC UA サーバーは動的ポートで起動する（失敗してもバックエンドは継続する）。
/// </summary>
public sealed class UndoRedoTests : IAsyncLifetime, IAsyncDisposable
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

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Undo_AfterAdd_RestoresPreviousXml()
    {
        var before = _backend.Model.NodeCount;
        var expectedRevision = _backend.Revision;

        var add = new EditRequest(
            EditOperationKind.Add,
            expectedRevision,
            ParentNodeId: "ns=1;i=5000",
            XmlFragment: """
                <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9000"
                              BrowseName="1:UndoProbe" DisplayName="UndoProbe"
                              NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                              DataType="Double" AccessLevel="CurrentRead" />
                """);
        var result = await _backend.ApplyEditAsync(add, CancellationToken.None);
        Assert.Empty(result.Diagnostics);
        Assert.True(_backend.CanUndo);
        Assert.False(_backend.CanRedo);
        Assert.Equal(before + 1, _backend.Model.NodeCount);

        var undo = await _backend.UndoAsync(CancellationToken.None);
        Assert.Empty(undo.Diagnostics);
        Assert.Equal(before, _backend.Model.NodeCount);
        Assert.False(_backend.CanUndo);
        Assert.True(_backend.CanRedo);
        Assert.True(undo.Revision > result.Revision);
    }

    [Fact]
    public async Task Redo_AfterUndo_ReappliesEdit()
    {
        var before = _backend.Model.NodeCount;
        var add = new EditRequest(
            EditOperationKind.Add,
            _backend.Revision,
            ParentNodeId: "ns=1;i=5000",
            XmlFragment: """
                <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9001"
                              BrowseName="1:RedoProbe" DisplayName="RedoProbe"
                              NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                              DataType="Double" AccessLevel="CurrentRead" />
                """);
        await _backend.ApplyEditAsync(add, CancellationToken.None);
        await _backend.UndoAsync(CancellationToken.None);
        Assert.Equal(before, _backend.Model.NodeCount);

        var redo = await _backend.RedoAsync(CancellationToken.None);
        Assert.Empty(redo.Diagnostics);
        Assert.Equal(before + 1, _backend.Model.NodeCount);
        Assert.True(_backend.CanUndo);
        Assert.False(_backend.CanRedo);
    }

    [Fact]
    public async Task Undo_WhenEmpty_ReturnsUndoEmptyDiagnostic()
    {
        Assert.False(_backend.CanUndo);
        var result = await _backend.UndoAsync(CancellationToken.None);
        Assert.Contains(result.Diagnostics, d => d.Code == "UNDO_EMPTY");
    }

    [Fact]
    public async Task Redo_WhenEmpty_ReturnsRedoEmptyDiagnostic()
    {
        Assert.False(_backend.CanRedo);
        var result = await _backend.RedoAsync(CancellationToken.None);
        Assert.Contains(result.Diagnostics, d => d.Code == "REDO_EMPTY");
    }

    [Fact]
    public async Task ImportXml_ClearsRedoStack()
    {
        var add = new EditRequest(
            EditOperationKind.Add,
            _backend.Revision,
            ParentNodeId: "ns=1;i=5000",
            XmlFragment: """
                <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9002"
                              BrowseName="1:ClearProbe" DisplayName="ClearProbe"
                              NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                              DataType="Double" AccessLevel="CurrentRead" />
                """);
        await _backend.ApplyEditAsync(add, CancellationToken.None);
        await _backend.UndoAsync(CancellationToken.None);
        Assert.True(_backend.CanRedo);

        await _backend.ImportXmlAsync(_backend.CurrentXml, CancellationToken.None);
        Assert.False(_backend.CanRedo);
    }

    [Fact]
    public async Task ApplyEdit_RevisionConflict_DoesNotPushHistory()
    {
        var result = await _backend.ApplyEditAsync(
            new EditRequest(EditOperationKind.Remove, _backend.Revision + 100, "ns=1;i=5003"),
            CancellationToken.None);
        Assert.Contains(result.Diagnostics, d => d.Code == "REVISION_CONFLICT");
        Assert.False(_backend.CanUndo);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
