using System.Collections.ObjectModel;

namespace Uaether.Security;

/// <summary>
/// メモリ保持の認可サービス（→ DESIGN.md §9.2）。ロールとユーザーを構築時に受け取り、
/// ロール権限の和で判定する。<see cref="PermissionType.Admin"/> を持つロールは全権限を持つ。
/// 未知のユーザー ID と匿名（null / 空）は <c>anonymousRole</c> の権限のみを持つ。
/// </summary>
public sealed class InMemoryAuthorizationService : IAuthorizationService
{
    private static readonly IReadOnlyList<PermissionType> AllPermissions =
        new ReadOnlyCollection<PermissionType>(Enum.GetValues<PermissionType>());

    private readonly Dictionary<string, UserAccount> _users;
    private readonly Dictionary<string, Role> _roles;
    private readonly string _anonymousRoleId;
    private readonly Dictionary<string, IReadOnlyList<PermissionType>> _permissionCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// インスタンスを初期化する。
    /// </summary>
    /// <param name="users">ユーザー一覧。</param>
    /// <param name="roles">ロール一覧。</param>
    /// <param name="anonymousRoleId">匿名・未知ユーザーに適用するロール ID。既定は <c>"anonymous"</c>。</param>
    public InMemoryAuthorizationService(
        IEnumerable<UserAccount> users,
        IEnumerable<Role> roles,
        string anonymousRoleId = "anonymous")
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(roles);

        _users = new Dictionary<string, UserAccount>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in users)
        {
            _users[user.Id] = user;
        }

        _roles = new Dictionary<string, Role>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in roles)
        {
            _roles[role.Id] = role;
        }

        _anonymousRoleId = anonymousRoleId;
    }

    /// <inheritdoc />
    public bool HasPermission(string? userId, PermissionType permission)
    {
        var permissions = GetPermissions(userId);
        return permissions.Contains(permission);
    }

    /// <inheritdoc />
    public IReadOnlyList<PermissionType> GetPermissions(string? userId)
    {
        var key = string.IsNullOrEmpty(userId) ? _anonymousRoleId : userId;
        if (_permissionCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var resolved = ResolvePermissions(key);
        _permissionCache[key] = resolved;
        return resolved;
    }

    /// <inheritdoc />
    public Task<bool> CheckAsync(string? userId, PermissionType permission, CancellationToken cancellationToken = default)
        => Task.FromResult(HasPermission(userId, permission));

    /// <inheritdoc />
    public Task<IReadOnlyList<PermissionType>> GetPermissionsAsync(string? userId, CancellationToken cancellationToken = default)
        => Task.FromResult(GetPermissions(userId));

    private IReadOnlyList<PermissionType> ResolvePermissions(string roleIdOrUserId)
    {
        // ユーザー ID が解決できればそのロール、ロール ID として解決できればそのロール、
        // どちらも解決できない未知の識別子（SDK の匿名識別子を含む）は匿名ロールにフォールバックする（→ §9.2）。
        IReadOnlyList<string> roleIds;
        if (_users.TryGetValue(roleIdOrUserId, out var user))
        {
            roleIds = user.RoleIds;
        }
        else if (_roles.ContainsKey(roleIdOrUserId))
        {
            roleIds = [roleIdOrUserId];
        }
        else
        {
            roleIds = _roles.ContainsKey(_anonymousRoleId) ? [_anonymousRoleId] : Array.Empty<string>();
        }

        var set = new HashSet<PermissionType>();
        foreach (var roleId in roleIds)
        {
            if (!_roles.TryGetValue(roleId, out var role))
            {
                continue;
            }

            foreach (var permission in role.Permissions)
            {
                set.Add(permission);
            }
        }

        // Admin は全権限を含む（→ §9.2）。
        if (set.Contains(PermissionType.Admin))
        {
            return AllPermissions;
        }

        return new ReadOnlyCollection<PermissionType>(set.ToArray());
    }
}
