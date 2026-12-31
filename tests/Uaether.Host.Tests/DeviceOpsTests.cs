using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Audit;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// デバイス操作テスト（→ Issue #61 / V1・V6・V7）。
/// 仮想明示フラグ、手動再接続（Reconnect 監査）、切断監査の仮想フラグを検証する。
/// </summary>
public sealed class DeviceOpsTests : IAsyncLifetime, IAsyncDisposable
{
    private UaetherBackend _backend = null!;
    private SqliteAuditStore _store = null!;
    private string _dbDirectory = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _dbDirectory = Path.Combine(Path.GetTempPath(), "uaether-device-ops-tests", Guid.NewGuid().ToString("N"));
        _store = new SqliteAuditStore(Path.Combine(_dbDirectory, "audit.db"));
        IAuditLogService auditLog = new AuditLogService(_store);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:Server:BaseAddresses:0"] = $"opc.tcp://localhost:{FreePort()}/uaether-test",
                ["Uaether:Server:PkiRootPath"] = Path.Combine(Path.GetTempPath(), "uaether-host-tests", $"pki-{Guid.NewGuid():N}"),
                ["Uaether:Devices:0:DeviceId"] = "demo",
                ["Uaether:Devices:0:Protocol"] = "Virtual",
                ["Uaether:Devices:0:DisplayName"] = "デモ用仮想デバイス",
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
    public void GetDevices_VirtualProtocol_ExposesIsVirtual()
    {
        var device = Assert.Single(_backend.GetDevices());

        Assert.Equal("demo", device.DeviceId);
        Assert.True(device.IsVirtual);
    }

    [Fact]
    public async Task DisconnectDeviceAsync_LogsAuditWithIsVirtualTrue()
    {
        await _backend.DisconnectDeviceAsync("demo", CancellationToken.None, "tester");

        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.Disconnect });
        var record = Assert.Single(records);
        Assert.True(record.Success);
        Assert.Equal("demo", record.Target);
        Assert.True(record.IsVirtualDevice);
        Assert.Equal(DriverConnectionState.Disconnected, _backend.GetDevices()[0].State);
    }

    [Fact]
    public async Task ReconnectDeviceAsync_RecoversConnected_AndLogsReconnectAudit()
    {
        await _backend.DisconnectDeviceAsync("demo", CancellationToken.None, "tester");

        await _backend.ReconnectDeviceAsync("demo", CancellationToken.None, "tester");

        Assert.Equal(DriverConnectionState.Connected, _backend.GetDevices()[0].State);
        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.Reconnect });
        var record = Assert.Single(records);
        Assert.True(record.Success);
        Assert.Equal("tester", record.Actor);
        Assert.True(record.IsVirtualDevice);
    }

    [Fact]
    public async Task ReconnectDeviceAsync_UnknownDevice_LogsFailureAndThrows()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(async () =>
            await _backend.ReconnectDeviceAsync("ghost", CancellationToken.None, "attacker"));

        var records = await _store.QueryAsync(new AuditQuery { Action = AuditAction.Reconnect, Success = false });
        var record = Assert.Single(records);
        Assert.Equal("ghost", record.Target);
        Assert.Null(record.IsVirtualDevice);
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
