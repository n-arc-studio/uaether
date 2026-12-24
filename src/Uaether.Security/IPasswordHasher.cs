namespace Uaether.Security;

/// <summary>
/// パスワードのハッシュ生成と検証（→ DESIGN.md §9.8）。平文パスワードは保存しない。
/// </summary>
public interface IPasswordHasher
{
    /// <summary>平文パスワードからハッシュを生成する。</summary>
    /// <param name="password">平文パスワード。</param>
    /// <returns>ソルト・反復回数・ハッシュを含む自己記述的なハッシュ文字列。</returns>
    string Hash(string password);

    /// <summary>平文パスワードがハッシュと一致するかを検証する。</summary>
    /// <param name="password">平文パスワード。</param>
    /// <param name="hash">格納されているハッシュ文字列。</param>
    /// <returns>一致すれば <see langword="true"/>。</returns>
    bool Verify(string password, string hash);
}
