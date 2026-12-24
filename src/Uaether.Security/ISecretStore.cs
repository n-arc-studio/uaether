namespace Uaether.Security;

/// <summary>
/// 名前付き秘密情報のストア（→ DESIGN.md §9.4）。値は <see cref="ISecretProtector"/> で
/// 暗号化して保存し、一覧・表示では平文を返さない（マスクを返す）。
/// </summary>
public interface ISecretStore
{
    /// <summary>秘密値を暗号化して保存する。</summary>
    /// <param name="name">秘密の名前。</param>
    /// <param name="plaintext">平文の秘密値。</param>
    void SetSecret(string name, string plaintext);

    /// <summary>秘密値を復号して取得する（認可された呼び出し側のみが使う）。</summary>
    /// <param name="name">秘密の名前。</param>
    /// <param name="plaintext">復号された平文。</param>
    /// <returns>存在して復号できれば <see langword="true"/>。</returns>
    bool TryGet(string name, out string plaintext);

    /// <summary>秘密値をマスクして取得する（表示用。平文は返さない）。</summary>
    /// <param name="name">秘密の名前。</param>
    /// <param name="masked">マスクされた表示値。</param>
    /// <returns>存在すれば <see langword="true"/>。</returns>
    bool TryGetMasked(string name, out string masked);

    /// <summary>保存されている秘密の名前を一覧する（値は含まない）。</summary>
    /// <returns>名前の一覧。</returns>
    IReadOnlyList<string> GetNames();

    /// <summary>秘密を削除する。</summary>
    /// <param name="name">秘密の名前。</param>
    /// <returns>削除できれば <see langword="true"/>。</returns>
    bool Remove(string name);
}
