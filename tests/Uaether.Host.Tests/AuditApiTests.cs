using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Audit;
using Uaether.Host.Web;
using Uaether.Security;

namespace Uaether.Host.Tests;

/// <summary>
/// 監査ログ検索 REST API の統合テスト（→ Issue #68 完了条件：フィルタ検索 / 認証必須）。
/// 実 HTTP サーバー（動的ポート）に <see cref="RestApi"/> を立て、検索条件の受け渡しを検証する。
/// </summary>
public sealed class AuditApiTests : IAsyncLifetime, IDisposable
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private SeededAudit _audit = null!;

    private const string Password = "correct-horse-battery";

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _audit = new SeededAudit();
        var hasher = new Pbkdf2PasswordHasher();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var security = new SecurityOptions
        {
            Users =
            {
                new SecurityOptions.UserConfig
                {
                    Id = "admin",
                    DisplayName = "管理者",
                    RoleIds = ["operator"],
                    PasswordHash = hasher.Hash(Password),
                },
            },
        };

        builder.Services.AddSingleton(security);
        builder.Services.AddSingleton<IPasswordHasher>(hasher);
        builder.Services.AddSingleton<IAuthorizationService>(
            new InMemoryAuthorizationService(
            [
                new UserAccount { Id = "admin", RoleIds = ["operator"], PasswordHash = "unused" },
            ],
            [
                new Role { Id = "operator", Permissions = new HashSet<PermissionType> { PermissionType.Read, PermissionType.Write } },
            ]));
        builder.Services.AddSingleton<IAuditLogService>(_audit);
        // /audit 以外:endpoint は呼ばないが、Minimal API のパラメータ解決に必要（起動はしない）
        builder.Services.AddSingleton(new UaetherBackend(configuration, NullLoggerFactory.Instance, _audit));
        builder.Services.AddUaetherWebAuth(
            new WebAuthOptions(),
            Path.Combine(Path.GetTempPath(), $"uaether-audit-test-users-{Guid.NewGuid():N}.json"));

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapUaetherAuthApi();
        _app.MapUaetherRestApi();

        await _app.StartAsync(CancellationToken.None);
        var address = _app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    /// <inheritdoc />
    public void Dispose() => _client?.Dispose();

    [Fact]
    public async Task AuditEndpoint_WithoutCookie_Unauthorized()
    {
        var response = await _client.GetAsync("/api/v1/audit");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task AuditQuery_Filtered_ReturnsMappedRecords()
    {
        var cookie = await LoginAsync();

        var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/v1/audit?action=write&actor=admin&success=false&target=i=5001&limit=50");
        WithCookie(request, cookie);
        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var records = (await response.Content.ReadFromJsonAsync<List<ApiContracts.AuditRecordDto>>())!;
        Assert.Single(records);
        var record = records[0];
        Assert.Equal("Write", record.Action);
        Assert.Equal("admin", record.Actor);
        Assert.Equal("ns=1;i=5001", record.Target);
        Assert.False(record.Success);
        Assert.Equal("BadOutOfRange", record.StatusCode);

        // クエリが AuditQuery へ正しく変換されていること
        Assert.Equal(AuditAction.Write, _audit.LastQuery!.Action);
        Assert.Equal("admin", _audit.LastQuery.Actor);
        Assert.Equal("i=5001", _audit.LastQuery.TargetContains);
        Assert.False(_audit.LastQuery.Success);
        Assert.Equal(50, _audit.LastQuery.Limit);
    }

    [Fact]
    public async Task AuditQuery_DateRangeAndCursor_PassedThrough()
    {
        var cookie = await LoginAsync();

        var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/v1/audit?from=2026-01-02T03:04:05Z&to=2026-01-03T03:04:05Z&beforeId=42");
        WithCookie(request, cookie);
        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        Assert.NotNull(_audit.LastQuery);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), _audit.LastQuery.From);
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 3, 4, 5, TimeSpan.Zero), _audit.LastQuery.To);
        Assert.Equal(42, _audit.LastQuery.BeforeId);
    }

    private static void WithCookie(HttpRequestMessage request, string cookie) =>
        request.Headers.Add("Cookie", cookie);

    private async Task<string> LoginAsync()
    {
        var login = await _client.PostAsJsonAsync(
            "/api/v1/auth/login", new ApiContracts.LoginRequest("admin", Password));
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        return login.Headers.GetValues("Set-Cookie").First();
    }

    /// <summary>検索条件を記録し、固定レコードを返す fake。</summary>
    private sealed class SeededAudit : IAuditLogService
    {
        internal AuditQuery? LastQuery { get; private set; }

        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Log(AuditEntry entry)
        {
        }

        public Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            IReadOnlyList<AuditRecord> records =
            [
                new AuditRecord
                {
                    Id = 7,
                    Timestamp = new DateTimeOffset(2026, 1, 2, 12, 0, 0, TimeSpan.Zero),
                    Action = AuditAction.Write,
                    Actor = "admin",
                    Target = "ns=1;i=5001",
                    OldValue = "20.0",
                    NewValue = "999.0",
                    Success = false,
                    StatusCode = "BadOutOfRange",
                    IpAddress = "127.0.0.1",
                    SessionId = "session-1",
                },
            ];
            return Task.FromResult(records);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Microsoft.Performance", "CA1822:メンバーを static にマークできます",
            Justification = "IAuditLogService の明示的でない実装")]
        public Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default)
            => Task.FromResult(new AuditChainResult(true, null, 0));
    }
}
