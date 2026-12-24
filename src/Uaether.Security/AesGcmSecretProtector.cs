using System.Security.Cryptography;

namespace Uaether.Security;

/// <summary>
/// AES-256-GCM による秘密情報の保護（→ DESIGN.md §9.4）。256bit 鍵を鍵ファイルから読み込む。
/// 形式は <c>enc:v1:&lt;base64(nonce[12] | tag[16] | ciphertext)&gt;</c>。
/// 鍵ファイルが無い場合は復号・暗号化ともに失敗する（平文フォールバックなし、→ §9.4）。
/// DPAPI / TPM / HSM プロバイダは将来の拡張（残課題）。
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    /// <summary>保護済み値の接頭辞。</summary>
    public const string Prefix = "enc:v1:";

    private const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly string _keyFilePath;
    private byte[]? _key;

    /// <summary>
    /// 鍵ファイルのパスを指定して初期化する。
    /// </summary>
    /// <param name="keyFilePath">32bit（256bit）鍵を Base64 で格納したファイルのパス。</param>
    public AesGcmSecretProtector(string keyFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFilePath);
        _keyFilePath = keyFilePath;
    }

    /// <inheritdoc />
    public bool IsProtected(string value)
        => value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <inheritdoc />
    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var key = GetKey();
        var plainBytes = System.Text.Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        var payload = new byte[NonceSize + TagSize + cipherBytes.Length];
        nonce.CopyTo(payload.AsSpan(0, NonceSize));
        tag.CopyTo(payload.AsSpan(NonceSize, TagSize));
        cipherBytes.CopyTo(payload.AsSpan(NonceSize + TagSize));
        return Prefix + Convert.ToBase64String(payload);
    }

    /// <inheritdoc />
    public string Unprotect(string protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);

        if (!IsProtected(protectedValue))
        {
            throw new SecretProtectionException("値が保護されていません（" + Prefix + " 形式ではありません）。");
        }

        var key = GetKey();
        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(protectedValue.AsSpan(Prefix.Length).ToString());
        }
        catch (FormatException ex)
        {
            throw new SecretProtectionException("保護値の Base64 が不正です。", ex);
        }

        if (payload.Length < NonceSize + TagSize)
        {
            throw new SecretProtectionException("保護値の長さが不足しています。");
        }

        var nonce = payload.AsSpan(0, NonceSize);
        var tag = payload.AsSpan(NonceSize, TagSize);
        var cipherBytes = payload.AsSpan(NonceSize + TagSize);
        var plainBytes = new byte[cipherBytes.Length];

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
        }
        catch (CryptographicException ex)
        {
            // 鍵不一致・改ざん。平文フォールバックは行わない（→ §9.4）。
            throw new SecretProtectionException("復号に失敗しました（鍵不一致または改ざん）。", ex);
        }

        return System.Text.Encoding.UTF8.GetString(plainBytes);
    }

    private byte[] GetKey()
    {
        if (_key is not null)
        {
            return _key;
        }

        if (!File.Exists(_keyFilePath))
        {
            throw new SecretProtectionException(
                $"秘密情報の鍵ファイルがありません: {_keyFilePath}。平文フォールバックは行いません（→ §9.4）。");
        }

        var text = File.ReadAllText(_keyFilePath).Trim();
        byte[] key;
        try
        {
            key = Convert.FromBase64String(text);
        }
        catch (FormatException ex)
        {
            throw new SecretProtectionException("鍵ファイルは Base64 でエンコードされた 32 バイトである必要があります。", ex);
        }

        if (key.Length != KeySize)
        {
            throw new SecretProtectionException($"鍵の長さが不正です（{key.Length} バイト、必要 {KeySize} バイト）。");
        }

        return _key = key;
    }
}
