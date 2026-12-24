using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Configuration;
using Uaether.Audit;

namespace Uaether.Server;

/// <summary>OPC UA サーバーの設定構築とライフサイクルを管理する。</summary>
public sealed class UaetherServerHost : IAsyncDisposable
{
    private static readonly Action<ILogger, int, Exception?> ServerStartedLog =
        LoggerMessage.Define<int>(
            LogLevel.Information,
            new EventId(2, "ServerStarted"),
            "OPC UA server started with {EndpointCount} endpoint(s).");
    private static readonly Action<ILogger, Exception?> ServerStoppedLog =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(3, "ServerStopped"),
            "OPC UA server stopped.");

    private readonly UaetherServerOptions _options;
    private readonly UaetherNodeManagerFactory _nodeManagerFactory;
    private readonly ILogger _logger;
    private readonly IAuditLogService? _auditLog;
    private ApplicationInstance? _application;
    private UaetherServer? _server;

    /// <summary>サーバーホストを作成する。</summary>
    /// <param name="options">サーバー設定。</param>
    /// <param name="nodeManagerFactory">アドレス空間のノードマネージャー。</param>
    /// <param name="logger">ロガー。</param>
    /// <param name="auditLog">監査ログサービス。指定時は OPC UA 標準監査イベントを有効にする（→ Issue #3）。</param>
    public UaetherServerHost(
        UaetherServerOptions options,
        UaetherNodeManagerFactory nodeManagerFactory,
        ILogger logger,
        IAuditLogService? auditLog = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _nodeManagerFactory = nodeManagerFactory ?? throw new ArgumentNullException(nameof(nodeManagerFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _auditLog = auditLog;
    }

    /// <summary>OPC UA サーバーを起動する。</summary>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_server is not null)
        {
            throw new InvalidOperationException("OPC UA サーバーは既に起動しています。");
        }

        _options.Validate();
        var applicationRoot = Path.Combine(_options.PkiRootPath, "own");
        var trustedRoot = Path.Combine(_options.PkiRootPath, "trusted");
        var rejectedRoot = Path.Combine(_options.PkiRootPath, "rejected");
        Directory.CreateDirectory(applicationRoot);
        Directory.CreateDirectory(trustedRoot);
        Directory.CreateDirectory(rejectedRoot);

        var application = new ApplicationInstance(DefaultTelemetry.Create(_ => { }))
        {
            ApplicationName = _options.ApplicationName,
            ApplicationType = ApplicationType.Server,
        };
        var certificates = new CertificateIdentifierCollection
        {
            new()
            {
                StoreType = "Directory",
                StorePath = applicationRoot,
                SubjectName = $"CN={_options.ApplicationName}",
                CertificateType = ObjectTypeIds.RsaSha256ApplicationCertificateType,
            },
        };
        var serverBuilder = application
            .Build(_options.ApplicationUri, _options.ProductUri)
            .AsServer(_options.BaseAddresses, [])
            .AddUnsecurePolicyNone(_options.EnableUnsecurePolicyNone)
            .AddSignAndEncryptPolicies(_options.EnableSignAndEncryptPolicies);
        if (_options.MaxNotificationQueueSize is { } queueSize)
        {
            serverBuilder.SetMaxNotificationQueueSize(queueSize);
        }

        var configuration = await serverBuilder
            .AddSecurityConfiguration(
                certificates,
                _options.PkiRootPath,
                rejectedRoot)
            .SetAutoAcceptUntrustedCertificates(_options.AutoAcceptUntrustedCertificates)
            .SetAddAppCertToTrustedStore(false)
            .CreateAsync(cancellationToken)
            .ConfigureAwait(false);

        // 監査有効時は OPC UA 標準監査イベントをアドレス空間へ公開する（→ Issue #3 / §8.4.7）。
        if (_auditLog is not null)
        {
            configuration.ServerConfiguration.AuditingEnabled = true;
        }

        // PKI が空の新規インストールでは自己証明書が未作成のため、
        // セッション確立時に CertificateValidator が NRE になる。先に生成する。
        await application.CheckApplicationInstanceCertificatesAsync(false, null, cancellationToken)
            .ConfigureAwait(false);
        await configuration.ValidateAsync(ApplicationType.Server, cancellationToken).ConfigureAwait(false);
        var server = new UaetherServer();
        server.AddNodeManager(_nodeManagerFactory);

        try
        {
            await application.StartAsync(server).ConfigureAwait(false);
        }
        catch
        {
            _nodeManagerFactory.StopSubscriptions();
            throw;
        }

        _application = application;
        _server = server;
        ServerStartedLog(_logger, _options.BaseAddresses.Length, null);
    }

    /// <summary>OPC UA サーバーを停止する。</summary>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_application is null)
        {
            return;
        }

        try
        {
            await _application.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _nodeManagerFactory.StopSubscriptions();
            _server = null;
            _application = null;
        }

        ServerStoppedLog(_logger, null);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}
