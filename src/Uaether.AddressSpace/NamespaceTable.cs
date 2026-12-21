using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// 名前空間 URI ⇄ インデックスの台帳（→ DESIGN.md §4.1「名前空間 URI の厳格管理」）。
/// URI → Index 対応は永続化され、衝突・変更・削除しない。
/// </summary>
public sealed class NamespaceTable
{
    private readonly List<string> _uris = [];
    private readonly Dictionary<string, uint> _indexByUri = new(StringComparer.Ordinal);

    /// <summary>
    /// インスタンスを作る。ns=0 は UA 標準名前空間として固定で登録する。
    /// </summary>
    public NamespaceTable()
    {
        Register(NodeIdRanges.StandardNamespaceUri);
    }

    /// <summary>登録済み名前空間数。</summary>
    public int Count => _uris.Count;

    /// <summary>登録順の全名前空間 URI（index 昇順）。</summary>
    public IReadOnlyList<string> Uris => _uris;

    /// <summary>
    /// 名前空間を登録し、インデックスを返す。既存 URI は同じインデックスを返す（冪等）。
    /// </summary>
    /// <param name="uri">名前空間 URI。</param>
    /// <returns>名前空間インデックス。</returns>
    public uint Register(string uri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (_indexByUri.TryGetValue(uri, out var existing))
        {
            return existing;
        }

        var index = (uint)_uris.Count;
        _uris.Add(uri);
        _indexByUri[uri] = index;
        return index;
    }

    /// <summary>
    /// インデックスから URI を引く。
    /// </summary>
    /// <param name="index">名前空間インデックス。</param>
    /// <returns>URI。存在しなければ null。</returns>
    public string? GetUri(uint index) => index < _uris.Count ? _uris[(int)index] : null;

    /// <summary>
    /// URI からインデックスを引く。
    /// </summary>
    /// <param name="uri">名前空間 URI。</param>
    /// <param name="index">引けたインデックス。</param>
    /// <returns>存在すれば true。</returns>
    public bool TryGetIndex(string uri, out uint index) => _indexByUri.TryGetValue(uri, out index);

    /// <summary>
    /// <see cref="QualifiedName"/> をこの台帳で解決し、URI 付きで返す。
    /// </summary>
    /// <param name="name">修飾名。</param>
    /// <returns>URI 付き修飾名。名前空間が未登録なら null。</returns>
    public ResolvedQualifiedName? Resolve(QualifiedName name)
    {
        var uri = GetUri(name.NamespaceIndex);
        return uri is null ? null : new ResolvedQualifiedName(uri, name.Name);
    }
}

/// <summary>URI 解決済みの修飾名。</summary>
/// <param name="NamespaceUri">名前空間 URI。</param>
/// <param name="Name">ローカル名。</param>
public readonly record struct ResolvedQualifiedName(string NamespaceUri, string Name)
{
    /// <inheritdoc />
    public override string ToString() => $"{NamespaceUri}:{Name}";
}
