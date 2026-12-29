using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using Uaether.AddressSpace;
using Uaether.Audit;
using Uaether.Drivers.Abstractions;
using Uaether.Security;

namespace Uaether.Server.Tests;

/// <summary>
/// インメモリで OPC UA サーバーを立て、テスト用クライアントを接続させる足場。
/// ポートは動的に空き番号を確保し、PKI は一時ディレクトリを使う（CI と衝突しないため）。
/// </summary>
internal sealed class UaServerTestHost : IAsyncDisposable
{
    private readonly UaetherServerHost _serverHost;
    private readonly UaetherNodeManagerFactory _nodeManagerFactory;
    private readonly string _pkiRoot;
    private ApplicationConfiguration? _clientConfiguration;

    internal UaServerTestHost(
        string xml,
        IDriver driver,
        string protocol,
        TimeSpan? defaultSamplingInterval = null,
        int? maxNotificationQueueSize = null,
        bool useSecurity = false,
        IAuditLogService? auditLog = null,
        IResourceGuard? resourceGuard = null,
        IAuthorizationService? authorization = null,
        IEventHistoryStore? eventHistory = null,
        int eventRetainSize = 1000)
    {
        UseSecurity = useSecurity;
        Port = FreePort();
        EndpointUrl = $"opc.tcp://localhost:{Port}/uaether";
        _pkiRoot = Path.Combine(Path.GetTempPath(), "uaether-tests", $"pki-{Guid.NewGuid():N}");

        var model = SugarNormalizer.Normalize(new SugarParser().Parse(xml), new NodeIdMap());
        var registry = new DeviceRegistry();
        registry.Register(
            new DeviceConnectionConfig { DeviceId = driver.DriverId, Protocol = protocol },
            driver);

        var options = new UaetherServerOptions
        {
            ApplicationName = "uaether-test",
            ApplicationUri = $"urn:uaether:test:{Guid.NewGuid():N}",
            BaseAddresses = [EndpointUrl],
            EnableUnsecurePolicyNone = true,
            EnableSignAndEncryptPolicies = useSecurity,
            AutoAcceptUntrustedCertificates = true,
            PkiRootPath = _pkiRoot,
            DefaultSamplingInterval = defaultSamplingInterval ?? TimeSpan.FromMilliseconds(250),
            MaxNotificationQueueSize = maxNotificationQueueSize,
        };

        var nodeManagerFactory = new UaetherNodeManagerFactory(
            model,
            registry,
            options.DefaultSamplingInterval,
            NullLogger.Instance,
            auditLog,
            resourceGuard,
            authorization,
            eventHistory,
            eventRetainSize);
        _nodeManagerFactory = nodeManagerFactory;
        _serverHost = new UaetherServerHost(options, nodeManagerFactory, NullLogger.Instance, auditLog);
    }

    /// <summary>uaether イベントの発行サービス（サーバー起動後、→ Issue #21）。</summary>
    internal UaetherEventService? Events => _nodeManagerFactory?.Events;

    /// <summary>SignAndEncrypt で接続するか。</summary>
    internal bool UseSecurity { get; }

    /// <summary>確保されたポート。</summary>
    internal int Port { get; }

    /// <summary>サーバーのエンドポイント URL。</summary>
    internal string EndpointUrl { get; }

    /// <summary>サーバーを起動する。</summary>
    public async Task InitializeAsync() => await _serverHost.StartAsync().ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _serverHost.DisposeAsync().ConfigureAwait(false);
        try
        {
            if (Directory.Exists(_pkiRoot))
            {
                Directory.Delete(_pkiRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // 一時ディレクトリの残骸は放置してよい
        }
    }

    /// <summary>SecurityPolicy None のクライアント設定を作る。</summary>
    internal async Task<ApplicationConfiguration> CreateClientConfigurationAsync()
    {
        if (_clientConfiguration is not null)
        {
            return _clientConfiguration;
        }

        var application = new ApplicationInstance
        {
            ApplicationName = "uaether-test-client",
            ApplicationType = ApplicationType.Client,
        };
        _clientConfiguration = await application
            .Build($"urn:uaether:test-client:{Guid.NewGuid():N}", "urn:uaether:product")
            .AsClient()
            .AddSecurityConfiguration(
                "CN=uaether-test-client",
                Path.Combine(_pkiRoot, "client", "own"),
                Path.Combine(_pkiRoot, "client", "trusted"),
                Path.Combine(_pkiRoot, "client", "rejected"))
            .SetAutoAcceptUntrustedCertificates(true)
            .SetAddAppCertToTrustedStore(false)
            .CreateAsync(CancellationToken.None)
            .ConfigureAwait(false);
        await application
            .CheckApplicationInstanceCertificatesAsync(false, null, CancellationToken.None)
            .ConfigureAwait(false);
        return _clientConfiguration;
    }

    /// <summary>セッションを作って返す。</summary>
    internal async Task<Session> CreateSessionAsync(string sessionName)
    {
        var configuration = await CreateClientConfigurationAsync().ConfigureAwait(false);
        var endpoint = CoreClientUtils.SelectEndpoint(configuration, EndpointUrl, UseSecurity, 10_000);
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
            CancellationToken.None).ConfigureAwait(false);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
