using Serilog;
using Uaether.Audit;
using Uaether.Host;
using Uaether.Host.Components;
using Uaether.Security;
using Uaether.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration));

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddGrpc();

// 設定の起動時検証（→ Issue #12 / §7.2）。不正設定は起動直後に明確なエラーで落とす
var configErrors = UaetherConfigValidator.Validate(builder.Configuration);
if (configErrors.Count > 0)
{
    var message = string.Join(
        Environment.NewLine,
        configErrors.Select(e => $"  - {e}"));
    throw new InvalidOperationException(
        $"uaether の設定が不正です（appsettings.json / 環境変数）。{Environment.NewLine}{message}");
}

// 監査ログ基盤（→ Issue #3 / §9.3）。書込み/設定変更/Method 監査は無効化できないため既定で有効
var auditPath = builder.Configuration["Uaether:Audit:Path"] ?? Path.Combine(AppContext.BaseDirectory, "data", "audit.db");
builder.Services.AddSingleton<IAuditStore>(new SqliteAuditStore(
    auditPath,
    new SqliteAuditStoreOptions
    {
        EnableHashChain = builder.Configuration.GetValue("Uaether:Audit:EnableHashChain", false),
    }));
builder.Services.AddSingleton<IAuditLogService, AuditLogService>();

// リソース保護と自己診断（→ Issue #28 / §12.1）。ResourceMonitor は IResourceGuard として
// ノードマネージャーに供給し、同時に IHostedService として水位を継続監視する。
var diagnosticsOptions = builder.Configuration.GetSection("Uaether:Diagnostics").Get<ResourceMonitorOptions>()
    ?? new ResourceMonitorOptions();
builder.Services.AddSingleton(diagnosticsOptions);
builder.Services.AddSingleton<IProcessSampler>(new SystemProcessSampler());
builder.Services.AddSingleton<ResourceMonitor>();
builder.Services.AddSingleton<IResourceGuard>(static sp => sp.GetRequiredService<ResourceMonitor>());
builder.Services.AddHostedService(static sp => sp.GetRequiredService<ResourceMonitor>());

// セキュリティ基盤（→ Issue #32 / §9.2 / §9.4 / §9.5）。ロール未宣言なら匿名・未知ユーザーは
// 権限なし（UA 側の書込み・Method 拒否）になる（→ §9.1「書き込みは初期状態で無効」）。
var securityOptions = builder.Configuration.GetSection("Uaether:Security").Get<SecurityOptions>()
    ?? new SecurityOptions();
builder.Services.AddSingleton(securityOptions);
builder.Services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
builder.Services.AddSingleton<IAuthorizationService>(static sp =>
    sp.GetRequiredService<SecurityOptions>().BuildAuthorizationService());
var keyFilePath = securityOptions.KeyFilePath ?? Path.Combine(AppContext.BaseDirectory, "data", "uaether.key");
var secretStorePath = securityOptions.SecretStorePath ?? Path.Combine(AppContext.BaseDirectory, "data", "secrets.json");
var trustListPath = securityOptions.CertificateTrustListPath ?? Path.Combine(AppContext.BaseDirectory, "data", "cert-trustlist.json");
var secretProtector = new AesGcmSecretProtector(keyFilePath);
builder.Services.AddSingleton<ISecretProtector>(secretProtector);
builder.Services.AddSingleton<ISecretStore>(new FileSecretStore(secretStorePath, secretProtector));
builder.Services.AddSingleton<ICertificateTrustStore>(new FileCertificateTrustStore(trustListPath));

builder.Services.AddSingleton<UaetherBackend>();
builder.Services.AddSingleton<CallProgressTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UaetherBackend>());

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapGrpcService<AddressSpaceGrpcService>();
app.MapGrpcService<TelemetryGrpcService>();
app.MapGrpcService<DeviceGrpcService>();
app.MapGrpcService<MethodGrpcService>();
app.MapGrpcService<DiagnosticsGrpcService>();
app.MapGrpcService<FleetGrpcService>();

// 自己診断エンドポイント（→ Issue #28 / §12.1）。本番では管理 VLAN 専用ポートへバインドし外部公開しないこと。
app.MapGet("/healthz", static () => Results.Ok(new { status = "ok" }));
app.MapGet("/readyz", static (UaetherBackend backend) => backend.IsReady
    ? Results.Ok(new { status = "ready" })
    : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));
app.MapGet("/metrics", static (UaetherBackend backend, ResourceMonitor monitor) =>
    Results.Text(MetricsRenderer.Render(backend, monitor), "text/plain; version=0.0.4; charset=utf-8"));

await app.RunAsync();
