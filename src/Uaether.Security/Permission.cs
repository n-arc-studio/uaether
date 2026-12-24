namespace Uaether.Security;

/// <summary>
/// 個々の権限宣言（→ DESIGN.md §9.2）。<c>Id</c> は <c>"operator.line01.start"</c> のような階層 ID。
/// 認可判定は主に <see cref="Type"/> で行う。
/// </summary>
/// <param name="Id">権限 ID。</param>
/// <param name="DisplayName">表示名。</param>
/// <param name="Type">権限型。</param>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Microsoft.Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "DESIGN.md §9.2 の型名 Permission に一致させる")]
public sealed record Permission(string Id, string DisplayName, PermissionType Type);

/// <summary>
/// ロール（→ §9.2）。保持する <see cref="Permissions"/> の和がロールの権限集合になる。
/// <see cref="PermissionType.Admin"/> を持つロールは全権限を持つものとして扱う。
/// </summary>
public sealed class Role
{
    /// <summary>ロール ID。</summary>
    public required string Id { get; init; }

    /// <summary>表示名。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>このロールが付与する権限型。</summary>
    public IReadOnlySet<PermissionType> Permissions { get; init; } = new HashSet<PermissionType>();
}

/// <summary>
/// ユーザーアカウント（→ §9.2 / §9.8）。パスワードはハッシュのみ保持し平文は保存しない。
/// </summary>
public sealed class UserAccount
{
    /// <summary>ユーザー ID（一意）。</summary>
    public required string Id { get; init; }

    /// <summary>表示名。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>付与されたロール ID。</summary>
    public IReadOnlyList<string> RoleIds { get; init; } = [];

    /// <summary>パスワードハッシュ（<see cref="IPasswordHasher"/> で生成）。平文は保持しない。</summary>
    public required string PasswordHash { get; init; }
}
