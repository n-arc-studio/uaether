using System.Runtime.InteropServices;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting.WindowsServices;
using Serilog;
using Uaether.Audit;
using Uaether.Host;
using Uaether.Host.Components;
using Uaether.Host.Web;
using Uaether.Security;
using Uaether.Server;

// 既定のコンテンツルートはカレントディレクトリになる。Windows サービス（CWD が C:\Windows\System32）や
// AppImage（CWD が起動時の任意ディレクトリ）ではインストール先の appsettings.json が見つからないため、
// カレントに無いときだけ実行ファイルのディレクトリをコンテンツルートにする（→ docs/RELEASE.md）。
var currentDirectory = Directory.GetCurrentDirectory();
var contentRoot = File.Exists(Path.Combine(currentDirectory, "appsettings.json"))
    ? currentDirectory
    : AppContext.BaseDirectory;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot,
});

// MSI でインストールした Windows サービス（サービス名 "uaether"）として起動したときはライフタイムを
// Windows サービスに切り替える。コンソール起動では従来どおり。サービス名は packaging/windows/uaether.wxs
// の ServiceInstall と一致させる必要がある（→ docs/RELEASE.md）。
if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
{
    builder.Host.UseWindowsService(static options => options.ServiceName = "uaether");
}

// データルート（監査ログ・秘密情報・PKI などの置き場）を決める。優先順は
// 設定 `Uaether:DataRoot`（AppImage とコンテナは起動スクリプトが渡す）＞ Windows サービス既定の
// ProgramData\uaether（Program Files に書かせないため）＞ 実行ファイル基準の data（→ docs/RELEASE.md）。
var configuredDataRoot = builder.Configuration["Uaether:DataRoot"];
if (!string.IsNullOrWhiteSpace(configuredDataRoot))
{
    DataPaths.SetDataRoot(configuredDataRoot);
}
else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && WindowsServiceHelpers.IsWindowsService())
{
    DataPaths.SetDataRoot(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "uaether"));
}

builder.Host.UseSerilog((context, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration));

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddGrpc();

// データ保護キー（Antiforgery・認証クッキー等）は既定ではユーザープロファイル配下に作られる。
// Windows サービス・AppImage・コンテナではプロファイルが不安定で再起動ごとに失われるため、
// 他のデータと同じデータルート配下に永続化する（→ docs/RELEASE.md）。
var dataProtectionKeysPath = DataPaths.Resolve(null, "dp-keys");
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));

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
var auditPath = DataPaths.Resolve(builder.Configuration["Uaether:Audit:Path"], "audit.db");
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
var keyFilePath = DataPaths.Resolve(securityOptions.KeyFilePath, "uaether.key");
var secretStorePath = DataPaths.Resolve(securityOptions.SecretStorePath, "secrets.json");
var trustListPath = DataPaths.Resolve(securityOptions.CertificateTrustListPath, "cert-trustlist.json");
var secretProtector = new AesGcmSecretProtector(keyFilePath);
builder.Services.AddSingleton<ISecretProtector>(secretProtector);
builder.Services.AddSingleton<ISecretStore>(new FileSecretStore(secretStorePath, secretProtector));
builder.Services.AddSingleton<ICertificateTrustStore>(new FileCertificateTrustStore(trustListPath));

builder.Services.AddSingleton<UaetherBackend>();
builder.Services.AddSingleton<CallProgressTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<UaetherBackend>());

// REST/JSON API + SignalR Hub（→ Issue #54 / UIUX.md B1）。React SPA はこの 2 つだけを使う。
builder.Services.AddSignalR();
builder.Services.AddOpenApi();
builder.Services.AddSingleton<BackendPushBridge>();

// Web UI 認証（→ Issue #55 / §9.8）。ユーザー 1 名以上の宣言で REST / SignalR は認証必須になる
// （初回管理者作成フローは Issue #56）。SignalR も同一 Cookie で保護する（→ AU3）。
var webAuthOptions = builder.Configuration.GetSection("Uaether:WebAuth").Get<WebAuthOptions>() ?? new WebAuthOptions();
builder.Services.AddUaetherWebAuth(webAuthOptions);

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();

// 認証（→ Issue #55）。ユーザー 0 名のあいだはポリシーが匿名を通す（→ Issue #56 で管理者作成後に締める）。
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// React SPA（→ Issue #53 / B3）。Vite 出力は wwwroot/spa。Development の静的資産マニフェスト
// （Blazor 由来）と干渉するため、明示的なエンドポイントで配信する（存在すればファイル、
// なければ index.html = ディープリンク用フォールバック）。
var spaRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "spa");
app.Map("/spa", () => SpaIndex(spaRoot));
app.Map("/spa/{**path}", (string path) =>
{
    var candidate = Path.GetFullPath(Path.Combine(spaRoot, path));
    if (candidate.StartsWith(Path.GetFullPath(spaRoot), StringComparison.Ordinal) && File.Exists(candidate))
    {
        var contentType = Path.GetExtension(candidate) switch
        {
            ".js" => "text/javascript",
            ".css" => "text/css",
            ".svg" => "image/svg+xml",
            ".json" => "application/json",
            _ => "application/octet-stream",
        };
        return Results.File(File.ReadAllBytes(candidate), contentType);
    }

    return SpaIndex(spaRoot);
});
static IResult SpaIndex(string root) =>
    Results.Content(File.ReadAllText(Path.Combine(root, "index.html")), "text/html; charset=utf-8");

// REST/JSON API + SignalR Hub（→ Issue #54）。Blazor 画面は当面そのまま残し、SPA はこの API を使う。
app.MapUaetherAuthApi();
app.MapUaetherRestApi();
app.MapHub<UaetherHub>("/hubs/uaether").RequireAuthorization();
app.MapOpenApi();

// バックエンド → SignalR の中継（アプリ終了時に解除する）
var pushBridge = app.Services.GetRequiredService<BackendPushBridge>();
app.Lifetime.ApplicationStopping.Register(() => pushBridge.Dispose());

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
