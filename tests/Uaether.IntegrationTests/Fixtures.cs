using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Host;

namespace Uaether.IntegrationTests;

/// <summary>
/// Modbus スレーブ + <see cref="UaetherBackend"/>（動的 UA ポート）を起動する足場（→ Issue #47 / #49）。
/// </summary>
internal sealed class BackendHostFixture : IAsyncLifetime, IAsyncDisposable
{
    private readonly string _addressSpaceXml;
    private readonly ModbusSlaveFixture _slave = new();
    private UaetherBackend _backend = null!;

    internal BackendHostFixture(string addressSpaceXml)
    {
        _addressSpaceXml = addressSpaceXml;
    }

    /// <summary>Modbus スレーブ足場。</summary>
    internal ModbusSlaveFixture Slave => _slave;

    /// <summary>バックエンド。</summary>
    internal UaetherBackend Backend => _backend;

    /// <summary>OPC UA エンドポイント URL。</summary>
    internal string EndpointUrl { get; private set; } = string.Empty;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _slave.InitializeAsync();
        var port = FreePort();
        EndpointUrl = $"opc.tcp://localhost:{port}/uaether";

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:AddressSpaceXml"] = _addressSpaceXml,
                ["Uaether:Server:BaseAddresses:0"] = EndpointUrl,
                ["Uaether:Server:PkiRootPath"] = Path.Combine(
                    Path.GetTempPath(), "uaether-integration-tests", $"pki-{Guid.NewGuid():N}"),
                ["Uaether:Server:DefaultSamplingInterval"] = "00:00:00.100",
                ["Uaether:Devices:0:DeviceId"] = "plc",
                ["Uaether:Devices:0:Protocol"] = "ModbusTCP",
                ["Uaether:Devices:0:DisplayName"] = "Modbus simulator",
                ["Uaether:Devices:0:Host"] = "127.0.0.1",
                ["Uaether:Devices:0:Port"] = _slave.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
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
        await _slave.DisposeAsync();
        _slave.Dispose();
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
