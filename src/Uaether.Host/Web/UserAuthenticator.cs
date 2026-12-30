using System.Security.Claims;
using Uaether.Security;

namespace Uaether.Host.Web;

/// <summary>
/// Web 認証のユーザー検証（→ Issue #55 / §9.8）。ユーザーは <c>Uaether:Security:Users</c> の
/// 宣言（パスワードは <see cref="IPasswordHasher"/> の自己記述ハッシュのみ保存）を正本とし、
/// 初回管理者の作成フロー（ユーザー 0 名時）は Issue #56。
/// </summary>
public sealed class UserAuthenticator(
    SecurityOptions securityOptions,
    IPasswordHasher hasher,
    IAuthorizationService authorization,
    FileUserStore userStore)
{
    /// <summary>設定宣言 + 実行時作成（<see cref="FileUserStore"/>、→ Issue #56）の全ユーザー。</summary>
    public IReadOnlyList<SecurityOptions.UserConfig> AllUsers
    {
        get
        {
            var stored = userStore.Load();
            if (stored.Count == 0)
            {
                return securityOptions.Users;
            }

            return [.. securityOptions.Users, .. stored];
        }
    }

    /// <summary>宣言済みユーザー数（0 なら初期セットアップ前、→ Issue #56）。</summary>
    /// <param name="options">設定（呼び出し側の解決済み設定を使う）。</param>
    /// <returns>ユーザー数。</returns>
    public int UserCount(WebAuthOptions options) => AllUsers.Count;

    /// <summary>
    /// 認証を強制するか。ユーザー 1 名以上で強制（→ §9.8 / Issue #56 完了まで 0 名は設定完了前として通す）。
    /// </summary>
    /// <param name="options">設定。</param>
    /// <returns>認証必須なら <see langword="true"/>。</returns>
    public bool IsAuthEnforced(WebAuthOptions options) => AllUsers.Count > 0;

    /// <summary>資格情報を検証する。</summary>
    /// <param name="username">ユーザー ID。</param>
    /// <param name="password">平文パスワード。</param>
    /// <param name="cancellationToken">取り消しトークン。</param>
    /// <returns>検証結果（原因は呼び出し側で曖昧に取り扱う）。</returns>
    public Task<AuthOutcome> VerifyAsync(string username, string password, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return Task.FromResult(AuthOutcome.InvalidCredentials);
        }

        var user = AllUsers.FirstOrDefault(u =>
            string.Equals(u.Id, username, StringComparison.OrdinalIgnoreCase));
        if (user is null || user.PasswordHash.Length == 0)
        {
            return Task.FromResult(AuthOutcome.InvalidCredentials);
        }

        var ok = hasher.Verify(password, user.PasswordHash);
        return Task.FromResult(ok ? AuthOutcome.Success : AuthOutcome.InvalidCredentials);
    }

    /// <summary>セッションのクレームを作る。</summary>
    /// <param name="username">ユーザー ID。</param>
    /// <param name="sessionId">セッション ID（タイムアウト監査に使う）。</param>
    /// <returns>認可済みのprincipal。</returns>
    public ClaimsPrincipal BuildClaims(string username, string sessionId)
    {
        var user = AllUsers.FirstOrDefault(u =>
            string.Equals(u.Id, username, StringComparison.OrdinalIgnoreCase));
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, username),
            new Claim("display_name", user?.DisplayName ?? username),
            new Claim("uaether:session", sessionId),
        ], "uaether-cookie", ClaimTypes.Name, "uaether:role");

        foreach (var roleId in user?.RoleIds ?? [])
        {
            identity.AddClaim(new Claim("uaether:role", roleId));
        }

        return new ClaimsPrincipal(identity);
    }

    /// <summary>ユーザーの権限型名（ロール別表示制御に使う、→ AU6）。</summary>
    /// <param name="userId">ユーザー ID。</param>
    /// <returns>権限型名の配列。</returns>
    public IReadOnlyList<string> GetPermissions(string userId) =>
        authorization.GetPermissions(userId).Select(p => p.ToString()).ToArray();
}

/// <summary>資格情報の検証結果（→ §9.8 の曖昧処理のため UI には原因を出さない）。</summary>
public enum AuthOutcome
{
    /// <summary>成功。</summary>
    Success,

    /// <summary>ユーザー不在 / パスワード不一致（区別しない）。</summary>
    InvalidCredentials,
}
