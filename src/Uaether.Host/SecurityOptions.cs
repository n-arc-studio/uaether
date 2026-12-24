using Uaether.Security;

namespace Uaether.Host;

/// <summary>
/// <c>Uaether:Security</c> の設定（→ Issue #32 / §9.2）。ロールとユーザーを宣言し、
/// <see cref="BuildAuthorizationService"/> で <see cref="IAuthorizationService"/> を組み立てる。
/// ロールを 1 つも宣言しない場合、匿名・未知ユーザーは権限なし（書込み・Method 拒否）になる（→ §9.1）。
/// </summary>
public sealed class SecurityOptions
{
    /// <summary>匿名・未知ユーザーに適用するロール ID。既定は <c>"anonymous"</c>。</summary>
    public string AnonymousRole { get; set; } = "anonymous";

    /// <summary>宣言されたロール。</summary>
    public List<RoleConfig> Roles { get; set; } = [];

    /// <summary>宣言されたユーザー（UserName 認証用。パスワードはハッシュのみ）。</summary>
    public List<UserConfig> Users { get; set; } = [];

    /// <summary>AES-GCM 秘密鍵ファイルのパス（→ §9.4）。未設定なら秘密保護は無効。</summary>
    public string? KeyFilePath { get; set; }

    /// <summary>暗号化秘密ストアの JSON パス（→ §9.4）。</summary>
    public string? SecretStorePath { get; set; }

    /// <summary>証明書信頼リスト / 承認キューの JSON パス（→ §9.5）。</summary>
    public string? CertificateTrustListPath { get; set; }

    /// <summary>設定から認可サービスを組み立てる。</summary>
    /// <returns>メモリ保持の認可サービス。</returns>
    public IAuthorizationService BuildAuthorizationService()
    {
        var roles = new List<Role>(Roles.Count);
        foreach (var role in Roles)
        {
            var permissions = new HashSet<PermissionType>();
            foreach (var name in role.Permissions)
            {
                if (Enum.TryParse<PermissionType>(name, ignoreCase: true, out var parsed))
                {
                    permissions.Add(parsed);
                }
            }

            roles.Add(new Role
            {
                Id = role.Id,
                DisplayName = role.DisplayName,
                Permissions = permissions,
            });
        }

        var users = new List<UserAccount>(Users.Count);
        foreach (var user in Users)
        {
            users.Add(new UserAccount
            {
                Id = user.Id,
                DisplayName = user.DisplayName,
                RoleIds = [.. user.RoleIds],
                PasswordHash = user.PasswordHash,
            });
        }

        return new InMemoryAuthorizationService(users, roles, AnonymousRole);
    }

    /// <summary>ロール宣言（→ §9.2）。</summary>
    public sealed class RoleConfig
    {
        /// <summary>ロール ID。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>表示名。</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>付与する権限型名（<see cref="PermissionType"/> の文字列）。</summary>
        public List<string> Permissions { get; set; } = [];
    }

    /// <summary>ユーザー宣言（→ §9.2 / §9.8）。</summary>
    public sealed class UserConfig
    {
        /// <summary>ユーザー ID。</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>表示名。</summary>
        public string DisplayName { get; set; } = string.Empty;

        /// <summary>付与されたロール ID。</summary>
        public List<string> RoleIds { get; set; } = [];

        /// <summary>パスワードハッシュ（平文は保存しない、→ §9.8）。</summary>
        public string PasswordHash { get; set; } = string.Empty;
    }
}
