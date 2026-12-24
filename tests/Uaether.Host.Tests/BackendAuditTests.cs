using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Audit;
using Uaether.Core;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="UaetherBackend"/> の監査ログ出力テスト（→ Issue #3 / §9.3）。
/// Method 実行・編集適用・失敗パスで <see cref="IAuditStore"/> にレコードが残ることを検証する。
/// </summary>
public sealed class BackendAuditTests : IAsyncLifetime, IAsyncDisposable
{
    private UaetherBackend _backend = null!;
    private SqliteAuditStore _store = null!;
    private string _dbDirectory = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _dbDirectory = Path.Combine(Path.GetTempPath(), "uaether-backend-audit-tests", Guid.NewGuid().ToString("N"));
        _store = new SqliteAuditStore(Path.Combine(_dbDirectory, "audit.db"));
        IAuditLogService auditLog = new AuditLogService(_store);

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
        _backend = new UaetherBackend(configuration, loggerFactory, auditLog);
        await _backend.StartAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _backend.DisposeAsync();
        _store.Dispose();
        try
        {
            if (Directory.Exists(_dbDirectory))
            {
                Directory.Delete(_dbDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // 一時ファイルの掃除に失敗してもテスト結果には影響しない
        }
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task CallMethod_Success_LogsCallRecordWithActor()
    {
        var result = await _backend.CallMethodAsync(NodeId.Parse("ns=1;i=5100"), CancellationToken.None, "tester");

        Assert.True(result.IsGood);
        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.Call });
        var record = Assert.Single(records);
        Assert.Equal("tester", record.Actor);
        Assert.True(record.Success);
        Assert.Contains("ns=1;i=5100", record.Target);
    }

    [Fact]
    public async Task CallMethod_UnknownNodeId_LogsFailureAndThrows()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(async () =>
            await _backend.CallMethodAsync(NodeId.Parse("ns=1;i=99999"), CancellationToken.None, "attacker"));

        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.Call, Success = false });
        var record = Assert.Single(records);
        Assert.Equal("attacker", record.Actor);
        Assert.Equal("NODE_NOT_FOUND", record.StatusCode);
    }

    [Fact]
    public async Task ApplyEdit_Success_LogsConfigChangeRecord()
    {
        var request = new EditRequest(
            EditOperationKind.Add,
            _backend.Revision,
            ParentNodeId: "ns=1;i=5000",
            XmlFragment: """
                <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9500"
                              BrowseName="1:AuditProbe" DisplayName="AuditProbe"
                              NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                              DataType="Double" AccessLevel="CurrentRead" />
                """);

        var result = await _backend.ApplyEditAsync(request, CancellationToken.None, "editor");
        Assert.Empty(result.Diagnostics);

        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.ConfigChange });
        var record = Assert.Single(records);
        Assert.Equal("editor", record.Actor);
        Assert.True(record.Success);
    }

    [Fact]
    public async Task ApplyEdit_RevisionConflict_LogsFailureRecord()
    {
        var request = new EditRequest(
            EditOperationKind.Add,
            _backend.Revision + 12345,
            ParentNodeId: "ns=1;i=5000",
            XmlFragment: """
                <uaether:Node xmlns:uaether="urn:uaether:extensions" NodeId="ns=1;i=9501"
                              BrowseName="1:ConflictProbe" DisplayName="ConflictProbe"
                              NodeClass="Variable" ParentNodeId="ns=1;i=5000"
                              DataType="Double" AccessLevel="CurrentRead" />
                """);

        var result = await _backend.ApplyEditAsync(request, CancellationToken.None, "editor");
        Assert.NotEmpty(result.Diagnostics);

        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.ConfigChange, Success = false });
        Assert.NotEmpty(records);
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
