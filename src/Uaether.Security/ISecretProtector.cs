namespace Uaether.Security;

/// <summary>
/// 秘密情報の保護（→ DESIGN.md §9.4）。平文を暗号化して保存し、復号不可時は平文へ
/// フォールバックしない。
/// </summary>
public interface ISecretProtector
{
    /// <summary>平文を暗号化して自己記述的な保護文字列にする。</summary>
    /// <param name="plaintext">平文の秘密値。</param>
    /// <returns>保護された文字列（<c>enc:v1:...</c> 形式）。</returns>
    string Protect(string plaintext);

    /// <summary>保護文字列を平文に戻す。鍵が無い・不正な場合は例外を投げる（平文フォールバックなし）。</summary>
    /// <param name="protectedValue">保護された文字列。</param>
    /// <returns>平文の秘密値。</returns>
    string Unprotect(string protectedValue);

    /// <summary>値が保護済み（暗号化済み）かどうか。</summary>
    /// <param name="value">検査する値。</param>
    /// <returns>保護済みなら <see langword="true"/>。</returns>
    bool IsProtected(string value);
}

/// <summary>
/// 秘密情報の保護・復号に失敗したときにスローされる例外（→ §9.4 の Fail-fast）。
/// </summary>
public sealed class SecretProtectionException : Exception
{
    /// <summary>メッセージを指定して初期化する。</summary>
    /// <param name="message">エラーメッセージ。</param>
    public SecretProtectionException(string message)
        : base(message)
    {
    }

    /// <summary>メッセージと内部例外を指定して初期化する。</summary>
    /// <param name="message">エラーメッセージ。</param>
    /// <param name="innerException">内部例外。</param>
    public SecretProtectionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
