using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Uaether.Audit;
using Uaether.Security;

namespace Uaether.Host.Web;

/// <summary>
/// Web UI 認証（→ Issue #55 / UIUX.md AU1〜AU3 / DESIGN.md §9.8）。
/// ユーザー 0 名のときは設定完了前として通し、1 名以上のときは全 API を認証必須にする
/// （初回管理者作成フローは Issue #56）。
/// </summary>
public static class AuthApi
{
    /// <summary>セッション Cookie 名（SignalR も同一 Cookie、→ AU3）。</summary>
    public const string SessionCookieName = "uaether_session";

    private const string AuthenticationScheme = "uaether-cookie";
    private const string SessionIdClaim = "uaether:session";

    /// <summary>
    /// 認証サービス（Cookie + ポリシー）を登録する。
    /// </summary>
    /// <param name="services">サービスコレクション。</param>
    /// <param name="options">Web 認証設定。</param>
    /// <param name="userStorePath">実行時作成ユーザーの保存先（省略時はデータルートの <c>users.json</c>）。</param>
    public static IServiceCollection AddUaetherWebAuth(
        this IServiceCollection services,
        WebAuthOptions options,
        string? userStorePath = null)
    {
        services.AddSingleton(options);
        services.AddSingleton(new FileUserStore(
            userStorePath ?? DataPaths.Resolve(null, "users.json")));
        services.AddSingleton<LoginLockout>();
        services.AddSingleton<SessionTracker>();
        services.AddSingleton<UserAuthenticator>();

        services
            .AddAuthentication(AuthenticationScheme)
            .AddCookie(AuthenticationScheme, cookie =>
            {
                cookie.Cookie.Name = SessionCookieName;
                // HttpOnly / SameSite（→ §9.8）。Secure は TLS（Issue #16）導入まで SameAsRequest。
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Strict;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.SlidingExpiration = true;
                cookie.ExpireTimeSpan = TimeSpan.FromMinutes(options.SessionTimeoutMinutes);
                cookie.EventsType = typeof(SessionTrackingTicketEvents);
            });

        services.AddScoped<SessionTrackingTicketEvents>();
        services.AddAuthorization(options =>
        {
            // ユーザー 1 名以上で全 API 認証必須（→ §5.6.3 ゲートウェイ側再検証）。
            options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder(
                    AuthenticationScheme)
                .RequireAssertion(context =>
                {
                    if (context.User.Identity?.IsAuthenticated == true)
                    {
                        return true;
                    }

                    // ユーザー 0 名（初期セットアップ前）は匿名を通す（→ Issue #56）
                    var http = context.Resource as HttpContext;
                    if (http is null)
                    {
                        return false;
                    }

                    var authOptions = http.RequestServices.GetRequiredService<WebAuthOptions>();
                    var authenticator = http.RequestServices.GetRequiredService<UserAuthenticator>();
                    return !authenticator.IsAuthEnforced(authOptions);
                })
                .Build();
        });

        return services;
    }

    /// <summary>
    /// 認証エンドポイントをマッピングする（→ UIUX.md AU1 / AU2）。
    /// </summary>
    /// <param name="app">ルーター。</param>
    /// <returns>引き渡し用の <see cref="IEndpointRouteBuilder"/>。</returns>
    public static IEndpointRouteBuilder MapUaetherAuthApi(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("auth");

        auth.MapPost("/login", LoginAsync)
            .WithName("Login")
            .WithSummary("ログイン（失敗時は原因を曖昧に、失敗 N 回でロックアウト、→ §9.8）")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .WithSummary("ログアウト（セッション破棄を監査に記録、→ AU2）")
            .Produces(StatusCodes.Status204NoContent);

        auth.MapGet("/me", GetCurrentUser)
            .WithName("GetCurrentUser")
            .WithSummary("現在のユーザー（ID・表示名・権限型、ロール別表示制御に使う、→ AU6）")
            .Produces<ApiContracts.CurrentUserDto>()
            .Produces(StatusCodes.Status401Unauthorized);

        auth.MapGet("/status", GetStatus)
            .WithName("GetAuthStatus")
            .WithSummary("認証状態（要セットアップ判定、→ Issue #56）")
            .Produces<ApiContracts.AuthStatusDto>();

        auth.MapPost("/setup", SetupAsync)
            .WithName("CreateInitialAdmin")
            .WithSummary("初期管理者の作成（ユーザー 0 名時のみ、→ Issue #56 / AU5）")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status412PreconditionFailed)
            .ProducesValidationProblem();

        return app;
    }

    private static async Task<IResult> SetupAsync(
        HttpContext http,
        UserAuthenticator authenticator,
        FileUserStore userStore,
        IPasswordHasher hasher,
        WebAuthOptions authOptions,
        IAuditLogService audit,
        ApiContracts.SetupRequest body,
        CancellationToken cancellationToken)
    {
        // 先着競合を防ぐため「0 名なら作る」はストア側の一貫性に任せず、ここで締める
        // （二重作成は FileUserStore.Add が例外で防ぐ）
        if (authenticator.IsAuthEnforced(authOptions))
        {
            return ApiError.ToProblem("SETUP_COMPLETED", "初期セットアップは完了済みです。");
        }

        var username = body.Username?.Trim() ?? string.Empty;
        var password = body.Password ?? string.Empty;
        if (username.Length < 3 || password.Length < 10)
        {
            return ApiError.ToProblem(
                "VALIDATION_ERROR",
                "ユーザー ID は 3 文字以上、パスワードは 10 文字以上にしてください。");
        }

        try
        {
            userStore.Add(new SecurityOptions.UserConfig
            {
                Id = username,
                DisplayName = string.IsNullOrWhiteSpace(body.DisplayName) ? username : body.DisplayName.Trim(),
                RoleIds = ["admin"],
                PasswordHash = hasher.Hash(password),
            });
        }
        catch (InvalidOperationException)
        {
            return ApiError.ToProblem("SETUP_COMPLETED", "初期セットアップは完了済みです。");
        }

        await audit.LogAsync(
            new AuditEntry(
                AuditAction.Security,
                "auth/setup",
                username,
                NewValue: "role=admin",
                IpAddress: http.Connection.RemoteIpAddress?.ToString()),
            cancellationToken).ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> LoginAsync(
        HttpContext http,
        UserAuthenticator authenticator,
        LoginLockout lockout,
        SessionTracker sessions,
        WebAuthOptions authOptions,
        IAuditLogService audit,
        ApiContracts.LoginRequest body,
        CancellationToken cancellationToken)
    {
        var username = body.Username?.Trim() ?? string.Empty;
        var ip = http.Connection.RemoteIpAddress?.ToString();

        if (lockout.IsLockedOut(username))
        {
            await audit.LogAsync(
                new AuditEntry(AuditAction.LoginFailed, username, username, Success: false,
                    StatusCode: "LOCKED_OUT", IpAddress: ip),
                cancellationToken).ConfigureAwait(false);
            // 原因を曖昧に（ロックアウトを漏らさない、→ §9.8）
            return ApiError.UnauthorizedBody();
        }

        var outcome = await authenticator.VerifyAsync(username, body.Password ?? string.Empty, cancellationToken)
            .ConfigureAwait(false);

        if (outcome != AuthOutcome.Success)
        {
            lockout.RecordFailure(username);
            await audit.LogAsync(
                new AuditEntry(AuditAction.LoginFailed, username, username, Success: false,
                    StatusCode: "INVALID_CREDENTIALS", IpAddress: ip),
                cancellationToken).ConfigureAwait(false);
            return ApiError.UnauthorizedBody();
        }

        lockout.Reset(username);
        var sessionId = NewSessionId();
        var claims = authenticator.BuildClaims(username, sessionId);
        await http.SignInAsync(AuthenticationScheme, claims, new AuthenticationProperties
        {
            IsPersistent = false,
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(authOptions.SessionTimeoutMinutes),
        }).ConfigureAwait(false);
        sessions.Touch(sessionId, username);

        await audit.LogAsync(
            new AuditEntry(AuditAction.Login, username, username, IpAddress: ip, SessionId: sessionId),
            cancellationToken).ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext http,
        SessionTracker sessions,
        IAuditLogService audit,
        CancellationToken cancellationToken)
    {
        var username = http.User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        var sessionId = http.User.FindFirstValue(SessionIdClaim) ?? string.Empty;
        if (sessionId.Length > 0)
        {
            sessions.Remove(sessionId);
        }

        await http.SignOutAsync(AuthenticationScheme).ConfigureAwait(false);

        // 未認証でも logout は 204（UI は常にログアウトボタンを押せる、→ AU2）
        await audit.LogAsync(
            new AuditEntry(AuditAction.Logout, username, username.Length > 0 ? username : null,
                IpAddress: http.Connection.RemoteIpAddress?.ToString(), SessionId: sessionId),
            cancellationToken).ConfigureAwait(false);

        return Results.NoContent();
    }

    private static IResult GetCurrentUser(HttpContext http, UserAuthenticator authenticator)
    {
        var userId = http.User.FindFirstValue(ClaimTypes.Name);
        if (string.IsNullOrEmpty(userId))
        {
            // ユーザー設定前有効なセッションは無いはずだが、policy 通過時の匿名もここで弾く
            return Results.Unauthorized();
        }

        var permissions = authenticator.GetPermissions(userId);
        return Results.Ok(new ApiContracts.CurrentUserDto(
            userId,
            http.User.FindFirstValue("display_name") ?? userId,
            permissions));
    }

    private static IResult GetStatus(UserAuthenticator authenticator, WebAuthOptions options) =>
        Results.Ok(new ApiContracts.AuthStatusDto(
            authenticator.IsAuthEnforced(options),
            authenticator.UserCount(options) == 0));

    private static string NewSessionId()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes);
    }
}

/// <summary>
/// ログイン失敗のロックアウト台帳（→ §9.7「失敗 N 回で一時ロック」）。
/// インメモリ保持（プロセス再起動で解除は許容：永続化は #31 の規制対応で監査と併せて扱う）。
/// </summary>
public sealed class LoginLockout(WebAuthOptions options)
{
    private sealed record State(int Failures, DateTimeOffset? LockedUntil);

    private readonly ConcurrentDictionary<string, State> _states =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>失敗を 1 件記録し、閾値到達でロックする。</summary>
    /// <param name="username">ユーザー ID。</param>
    public void RecordFailure(string username)
    {
        _states.AddOrUpdate(
            username,
            _ => new State(1, null),
            (_, state) =>
            {
                var failures = state.Failures + 1;
                DateTimeOffset? locked = failures >= options.MaxFailedLogins
                    ? DateTimeOffset.UtcNow.AddMinutes(options.LockoutMinutes)
                    : null;
                return new State(failures, locked);
            });
    }

    /// <summary>成功時に失敗カウントを消す。</summary>
    /// <param name="username">ユーザー ID。</param>
    public void Reset(string username) => _states.TryRemove(username, out _);

    /// <summary>ロック中か。</summary>
    /// <param name="username">ユーザー ID。</param>
    /// <returns>ロック中なら <see langword="true"/>。</returns>
    public bool IsLockedOut(string username)
    {
        if (!_states.TryGetValue(username, out var state))
        {
            return false;
        }

        if (state.LockedUntil is { } until)
        {
            if (until > DateTimeOffset.UtcNow)
            {
                return true;
            }

            // 期限切れならロック解除してカウントもリセット
            _states.TryRemove(new KeyValuePair<string, State>(username, state));
        }

        return false;
    }
}

/// <summary>セッション最終アクセストラック（セッションタイムアウトの監査用、→ §9.7 AC2）。</summary>
public sealed class SessionTracker
{
    private sealed record Session(string UserId, DateTimeOffset LastSeen);

    private readonly ConcurrentDictionary<string, Session> _sessions = new();

    /// <summary>セッションをtouch（有効化）する。</summary>
    /// <param name="sessionId">セッション ID。</param>
    /// <param name="userId">ユーザー ID。</param>
    public void Touch(string sessionId, string userId) => _sessions[sessionId] = new Session(userId, DateTimeOffset.UtcNow);

    /// <summary>セッションを消す（ログアウト）。</summary>
    /// <param name="sessionId">セッション ID。</param>
    public void Remove(string sessionId) => _sessions.TryRemove(sessionId, out _);

    /// <summary>タイムアウト済みセッションを取り出して返す。</summary>
    /// <param name="timeout">タイムアウト期間。</param>
    /// <returns>タイムアウトしたセッション。</returns>
    public IReadOnlyList<(string SessionId, string UserId)> SweepExpired(TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow - timeout;
        var expired = new List<(string, string)>();
        foreach (var (sessionId, session) in _sessions)
        {
            if (session.LastSeen < deadline && _sessions.TryRemove(sessionId, out _))
            {
                expired.Add((sessionId, session.UserId));
            }
        }

        return expired;
    }
}

/// <summary>
/// チケット検証ごとにセッションを touch し、タイムアウトを監査する（→ Issue #55 AC2）。
/// </summary>
public sealed class SessionTrackingTicketEvents(SessionTracker sessions, IAuditLogService audit) : CookieAuthenticationEvents
{
    /// <summary>API 専用なのでリダイレクトせず 401 / 403 をそのまま返す（SPA / gRPC クライアント向け、→ §5.3.1）。</summary>
    /// <inheritdoc />
    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var sessionId = context.Principal?.FindFirst("uaether:session")?.Value;
        if (sessionId is not null)
        {
            sessions.Touch(sessionId, context.Principal!.FindFirst(ClaimTypes.Name)?.Value ?? string.Empty);
        }

        // 古いセッションが期限切れで落ちてきたら SessionTimeout を残す
        var stale = sessions.SweepExpired(TimeSpan.FromMinutes(
            context.HttpContext.RequestServices.GetRequiredService<WebAuthOptions>().SessionTimeoutMinutes));
        foreach (var (id, userId) in stale)
        {
            _ = audit.LogAsync(new AuditEntry(
                AuditAction.SessionTimeout, userId, userId.Length > 0 ? userId : null, SessionId: id));
        }

        return Task.CompletedTask;
    }
}
