namespace Uaether.Security;

/// <summary>
/// 認可サービス（→ DESIGN.md §9.2）。ユーザー ID と権限型の対応を判定する。
/// OPC UA のユーザー識別は文字列のため、DESIGN の <c>ClaimsPrincipal</c> の代わりに
/// ユーザー ID 文字列で判定する（Web UI 側は Claims からユーザー ID を解決して同じ API を使う）。
/// </summary>
public interface IAuthorizationService
{
    /// <summary>ユーザーが権限型を持つかを同期的に判定する。</summary>
    /// <param name="userId">ユーザー ID。null / 空は匿名として扱う。</param>
    /// <param name="permission">判定する権限型。</param>
    /// <returns>権限があれば <see langword="true"/>。</returns>
    bool HasPermission(string? userId, PermissionType permission);

    /// <summary>ユーザーの全権限型を返す。</summary>
    /// <param name="userId">ユーザー ID。null / 空は匿名として扱う。</param>
    /// <returns>権限型の集合。</returns>
    IReadOnlyList<PermissionType> GetPermissions(string? userId);

    /// <summary>ユーザーが権限型を持つかを検証する（→ §9.2 の <c>CheckAsync</c>）。</summary>
    /// <param name="userId">ユーザー ID。null / 空は匿名として扱う。</param>
    /// <param name="permission">判定する権限型。</param>
    /// <param name="cancellationToken">取り消しトークン。</param>
    /// <returns>権限があれば <see langword="true"/>。</returns>
    Task<bool> CheckAsync(string? userId, PermissionType permission, CancellationToken cancellationToken = default);

    /// <summary>ユーザーの全権限型を取得する（→ §9.2 の <c>GetPermissionsAsync</c>）。</summary>
    /// <param name="userId">ユーザー ID。null / 空は匿名として扱う。</param>
    /// <param name="cancellationToken">取り消しトークン。</param>
    /// <returns>権限型の集合。</returns>
    Task<IReadOnlyList<PermissionType>> GetPermissionsAsync(string? userId, CancellationToken cancellationToken = default);
}
