using System.Security.Cryptography;

namespace Uaether.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 によるパスワードハッシュ（→ DESIGN.md §9.8）。
/// DESIGN は bcrypt を例示するが、ネイティブ依存を避け FIPS 準拠の組み込み
/// <see cref="Rfc2898DeriveBytes"/> を採用した（逸脱は docs/progress に記載）。
/// 形式は <c>pbkdf2$sha256$&lt;iterations&gt;$&lt;base64 salt&gt;$&lt;base64 hash&gt;</c>。
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const string Prefix = "pbkdf2";
    private const string Algorithm = "sha256";
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private static readonly HashAlgorithmName AlgorithmName = HashAlgorithmName.SHA256;

    /// <inheritdoc />
    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, AlgorithmName, KeySize);
        return string.Join('$', Prefix, Algorithm, Iterations.ToString(System.Globalization.CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(key));
    }

    /// <inheritdoc />
    public bool Verify(string password, string hash)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(hash);

        var parts = hash.Split('$');
        if (parts.Length != 5 || parts[0] != Prefix || parts[1] != Algorithm)
        {
            return false;
        }

        if (!int.TryParse(parts[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var iterations)
            || iterations <= 0)
        {
            return false;
        }

        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(parts[3]);
            expected = Convert.FromBase64String(parts[4]);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, AlgorithmName, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
