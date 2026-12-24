using System.Diagnostics.CodeAnalysis;
using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// SymbolicName / BrowsePath ⇄ NodeId の対応表（→ DESIGN.md §4.1.3）。
/// インポート時に保存し、再インポート時はまずこの表で照合する。
/// 対応表にない新規ノードのみ採番し、削除された NodeId は再利用しない。
/// </summary>
public sealed class NodeIdMap
{
    private readonly Dictionary<string, NodeId> _idByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<NodeId, string> _pathById = new();
    private readonly Dictionary<string, uint> _nsIndexByUri = new(StringComparer.Ordinal);
    private uint _nextUserNumericId = NodeIdRanges.UserFirst;
    private uint _nextManufacturerNamespaceIndex = NodeIdRanges.ManufacturerFirstNamespaceIndex;

    /// <summary>
    /// 製品予約領域（ns=1;i=1..4999）へのユーザー宣言を拒否するか（→ §4.1.3）。
    /// 既定 true。移行ツールやテストで予約 NodeId を扱う場合のみ false にする。
    /// </summary>
    public bool EnforceReservedRanges { get; init; } = true;

    /// <summary>登録済みエントリ数。</summary>
    public int Count => _idByPath.Count;

    /// <summary>
    /// BrowsePath で NodeId を引く。
    /// </summary>
    /// <param name="browsePath">BrowsePath（正規化された文字列）。</param>
    /// <param name="nodeId">引けた NodeId。</param>
    /// <returns>存在すれば true。</returns>
    public bool TryGetNodeId(string browsePath, out NodeId nodeId) => _idByPath.TryGetValue(browsePath, out nodeId);

    /// <summary>
    /// NodeId で BrowsePath を引く。
    /// </summary>
    /// <param name="nodeId">NodeId。</param>
    /// <param name="browsePath">引けた BrowsePath。</param>
    /// <returns>存在すれば true。</returns>
    public bool TryGetBrowsePath(NodeId nodeId, [NotNullWhen(true)] out string? browsePath) => _pathById.TryGetValue(nodeId, out browsePath);

    /// <summary>
    /// BrowsePath に対して NodeId を割り当てる。既存なら既存を返す（冪等）。
    /// </summary>
    /// <param name="browsePath">BrowsePath。</param>
    /// <param name="preferred">宣言で指定された NodeId（null なら自動採番）。</param>
    /// <returns>確定した NodeId。</returns>
    /// <exception cref="AddressSpaceException">衝突または範囲外。</exception>
    public NodeId Allocate(string browsePath, NodeId? preferred)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(browsePath);
        if (_idByPath.TryGetValue(browsePath, out var existing))
        {
            if (preferred is NodeId pref && pref != existing)
            {
                throw new AddressSpaceException(
                    $"BrowsePath '{browsePath}' は既に NodeId {existing} に割り当て済み。宣言値 {pref} と衝突（→ §4.1.3）");
            }

            return existing;
        }

        var allocated = preferred is { } p ? AllocateExplicit(p) : AllocateAuto();
        _idByPath[browsePath] = allocated;
        _pathById[allocated] = browsePath;
        return allocated;
    }

    private NodeId AllocateExplicit(NodeId preferred)
    {
        if (_pathById.ContainsKey(preferred))
        {
            throw new AddressSpaceException($"NodeId {preferred} は他の BrowsePath に割り当て済み（→ §4.1.3 衝突）");
        }

        if (EnforceReservedRanges &&
            preferred.NamespaceIndex == NodeIdRanges.PrimaryNamespaceIndex &&
            preferred.IdType == NodeIdType.Numeric &&
            NodeIdRanges.IsProductReserved(preferred.NumericId))
        {
            throw new AddressSpaceException(
                $"NodeId {preferred} は製品予約領域（ns=1;i=1..4999）。ユーザーは使用不可（→ §4.1.3）");
        }

        return preferred;
    }

    private NodeId AllocateAuto()
    {
        while (_pathById.ContainsKey(new NodeId(_nextUserNumericId, NodeIdRanges.PrimaryNamespaceIndex)))
        {
            _nextUserNumericId++;
        }

        if (!NodeIdRanges.IsUserAllocatable(_nextUserNumericId))
        {
            throw new AddressSpaceException(
                $"ユーザー定義 NodeId 領域（ns=1;i={NodeIdRanges.UserFirst}..{NodeIdRanges.UserLast}）が枯渇");
        }

        var id = new NodeId(_nextUserNumericId, NodeIdRanges.PrimaryNamespaceIndex);
        _nextUserNumericId++;
        return id;
    }

    /// <summary>
    /// メーカー／ドライバ名前空間 URI にインデックスを割り当てる（→ §4.1.3 ns>=2）。
    /// 既存 URI は同じインデックスを返す（永続化された対応を維持）。
    /// </summary>
    /// <param name="uri">名前空間 URI。</param>
    /// <returns>名前空間インデックス。</returns>
    public uint AllocateNamespaceIndex(string uri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        if (_nsIndexByUri.TryGetValue(uri, out var existing))
        {
            return existing;
        }

        var index = _nextManufacturerNamespaceIndex++;
        _nsIndexByUri[uri] = index;
        return index;
    }

    /// <summary>
    /// 名前空間 URI からインデックスを引く。
    /// </summary>
    /// <param name="uri">名前空間 URI。</param>
    /// <param name="index">引けたインデックス。</param>
    /// <returns>存在すれば true。</returns>
    public bool TryGetNamespaceIndex(string uri, out uint index) => _nsIndexByUri.TryGetValue(uri, out index);

    /// <summary>
    /// 削除されたノードの対応を除去する。NodeId は再利用しない（→ §4.1.3）。
    /// </summary>
    /// <param name="browsePath">BrowsePath。</param>
    public void Remove(string browsePath)
    {
        if (_idByPath.TryGetValue(browsePath, out var nodeId))
        {
            _idByPath.Remove(browsePath);
            _pathById.Remove(nodeId);
        }
    }
}
