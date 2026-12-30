using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Uaether.Audit;
using Uaether.Host.Web;
using Uaether.Security;

namespace Uaether.Host.Tests;

/// <summary>
/// 初期管理者セットアップの統合テスト（→ Issue #56 完了条件：ユーザー 0 名時に管理者作成可能、
/// 作成後は一般 API が認証必須になる）。
/// </summary>
public sealed class InitialSetupTests : IAsyncLifetime, IDisposable
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private string _storePath = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _storePath = Path.Combine(Path.GetTempPath(), $"uaether-test-setup-{Guid.NewGuid():N}.json");
        var hasher = new Pbkdf2PasswordHasher();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Services.AddSingleton(new SecurityOptions());
        builder.Services.AddSingleton<IPasswordHasher>(hasher);
        builder.Services.AddSingleton<IAuthorizationService>(
            new InMemoryAuthorizationService([], []));
        builder.Services.AddSingleton<IAuditLogService>(new NopAudit());
        builder.Services.AddUaetherWebAuth(new WebAuthOptions(), _storePath);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapUaetherAuthApi();
        _app.MapGet("/api/v1/ping", () => Results.Ok("pong")).RequireAuthorization();

        await _app.StartAsync(CancellationToken.None);
        var address = _app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(address) };
    }

    /// <inheritdoc />
    public void Dispose() => _client?.Dispose();

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        if (File.Exists(_storePath))
        {
            File.Delete(_storePath);
        }
    }

    [Fact]
    public async Task Setup_WithZeroUsers_CreatesAdmin_LoginWorks_ApisLockedAfterwards()
    {
        // セットアップ前は needsSetup で API は匿名通過（初期状態の UX）
        var status = await GetJsonAsync<ApiContracts.AuthStatusDto>("/api/v1/auth/status");
        Assert.False(status.AuthRequired);
        Assert.True(status.NeedsSetup);

        var setup = await _client.PostAsJsonAsync(
            "/api/v1/auth/setup",
            new ApiContracts.SetupRequest("root-admin", "s3cret-passphrase", "初期管理者"));
        Assert.Equal(HttpStatusCode.NoContent, setup.StatusCode);

        // 作成後は認証強制 → 未認証の API は 401
        status = await GetJsonAsync<ApiContracts.AuthStatusDto>("/api/v1/auth/status");
        Assert.True(status.AuthRequired);
        Assert.False(status.NeedsSetup);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/v1/ping")).StatusCode);

        // 宣言ファイルではなくストア読み込みでログインできる（＝永続化されている）
        var login = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new ApiContracts.LoginRequest("root-admin", "s3cret-passphrase"));
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

        // 二重セットアップは 412
        var second = await _client.PostAsJsonAsync(
            "/api/v1/auth/setup",
            new ApiContracts.SetupRequest("attacker", "another-passphrase", null));
        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
    }

    [Fact]
    public async Task Setup_ShortPassword_ValidationProblem()
    {
        var setup = await _client.PostAsJsonAsync(
            "/api/v1/auth/setup",
            new ApiContracts.SetupRequest("admin", "short", null));
        Assert.Equal(HttpStatusCode.BadRequest, setup.StatusCode);
        Assert.False(File.Exists(_storePath));
    }

    private async Task<T> GetJsonAsync<T>(string path)
    {
        var response = await _client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed class NopAudit : IAuditLogService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Log(AuditEntry entry)
        {
        }

        public Task<IReadOnlyList<AuditRecord>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AuditRecord>>([]);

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
