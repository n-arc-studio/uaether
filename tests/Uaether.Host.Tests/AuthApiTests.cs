using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Uaether.Audit;
using Uaether.Host.Web;
using Uaether.Security;

namespace Uaether.Host.Tests;

/// <summary>
/// Web UI 認証の統合テスト（→ Issue #55 完了条件：未認証拒否 / ログイン監査 / ロックアウト）。
/// 実 HTTP サーバー（動的ポート）に立ち上げて Cookie フローを検証する。
/// </summary>
public sealed class AuthApiTests : IAsyncLifetime, IDisposable
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private CapturingAudit _audit = null!;

    private const string Password = "correct-horse-battery";

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _audit = new CapturingAudit();
        var hasher = new Pbkdf2PasswordHasher();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Uaether:WebAuth:MaxFailedLogins"] = "3",
                ["Uaether:WebAuth:LockoutMinutes"] = "15",
            })
            .Build();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var options = new WebAuthOptions { MaxFailedLogins = 3, LockoutMinutes = 15 };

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
        builder.Services.AddUaetherWebAuth(
            options,
            Path.Combine(Path.GetTempPath(), $"uaether-test-users-{Guid.NewGuid():N}.json"));

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapUaetherAuthApi();

        // 保護されたダミー API（未認証拒否の検証用）
        _app.MapGet("/api/v1/ping", () => Results.Ok("pong")).RequireAuthorization();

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
    public async Task Status_ReportsAuthRequired()
    {
        var status = await GetJsonAsync<ApiContracts.AuthStatusDto>("/api/v1/auth/status");
        Assert.True(status.AuthRequired);
        Assert.False(status.NeedsSetup);
    }

    [Fact]
    public async Task ProtectedApi_WithoutCookie_Unauthorized()
    {
        var response = await _client.GetAsync("/api/v1/ping");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_UnauthorizedAndAudit()
    {
        var response = await PostLogin("admin", "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // 原因を曖昧に（ユーザー存在有無を漏らさない、→ §9.8）
        var notFound = await PostLogin("ghost-user", "whatever");
        Assert.Equal(response.StatusCode, notFound.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var auditBody = await notFound.Content.ReadAsStringAsync();
        Assert.Contains("ユーザー名またはパスワードが正しくありません", body);
        Assert.Contains("ユーザー名またはパスワードが正しくありません", auditBody);

        Assert.Contains(_audit.Entries, e =>
            e.Action == AuditAction.LoginFailed && e.Actor == "admin" && !e.Success);
    }

    [Fact]
    public async Task Login_Success_SetsCookie_MeWorks_LogoutClears()
    {
        var login = await PostLogin("admin", Password);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Contains(_audit.Entries, e => e.Action == AuditAction.Login && e.Actor == "admin");

        var cookie = login.Headers.GetValues("Set-Cookie").First();
        Assert.Contains("uaether_session=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var me = await GetWithCookieAsync<ApiContracts.CurrentUserDto>("/api/v1/auth/me", cookie);
        Assert.Equal("admin", me.UserId);
        Assert.Contains("Write", me.Permissions);

        var ping = await GetRawWithCookieAsync("/api/v1/ping", cookie);
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);

        var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout").WithCookie(cookie);
        var logout = await _client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains(_audit.Entries, e => e.Action == AuditAction.Logout && e.Actor == "admin");
    }

    [Fact]
    public async Task Login_LockoutAfterMaxFailures_EvenWithCorrectPassword()
    {
        for (var i = 0; i < 3; i++)
        {
            var failed = await PostLogin("admin", "wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        var locked = await PostLogin("admin", Password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Contains(_audit.Entries, e =>
            e.Action == AuditAction.LoginFailed && e.StatusCode == "LOCKED_OUT");
    }

    private async Task<HttpResponseMessage> PostLogin(string username, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login",
            new ApiContracts.LoginRequest(username, password));
        return response;
    }

    private async Task<T> GetJsonAsync<T>(string path)
    {
        var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<T> GetWithCookieAsync<T>(string path, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path).WithCookie(cookie);
        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<HttpResponseMessage> GetRawWithCookieAsync(string path, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path).WithCookie(cookie);
        return await _client.SendAsync(request);
    }

    /// <summary>監査をメモリ捕捉する fake（ハッシュチェーン検証は Audit.Tests の担当）。</summary>
    private sealed class CapturingAudit : IAuditLogService
    {
        internal readonly List<AuditEntry> Entries = [];

        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
        {
            lock (Entries)
            {
                Entries.Add(entry);
            }

            return Task.CompletedTask;
        }

        public void Log(AuditEntry entry) => LogAsync(entry).GetAwaiter().GetResult();

        public Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AuditRecord>>(Entries.Select(e => new AuditRecord
            {
                Action = e.Action,
                Actor = e.Actor,
                Target = e.Target,
                Success = e.Success,
            }).ToArray());

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Microsoft.Performance", "CA1822:メンバーを static にマークできます",
            Justification = "IAuditLogService の明示的でない実装")]
        public Task<AuditChainResult> VerifyChainAsync(long fromId, long toId, CancellationToken cancellationToken = default)
            => Task.FromResult(new AuditChainResult(true, null, 0));

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Microsoft.Performance", "CA1822:メンバーを static にマークできます",
            Justification = "IAuditLogService の明示的でない実装")]
        public Task<int> PurgeAsync(DateTimeOffset olderThan, CancellationToken cancellationToken = default)
            => Task.FromResult(0);
    }
}

file static class CookieRequestExtensions
{
    internal static HttpRequestMessage WithCookie(this HttpRequestMessage request, string cookie)
    {
        request.Headers.Add("Cookie", cookie);
        return request;
    }
}
