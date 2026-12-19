using System.Globalization;

namespace Uaether.Core;

/// <summary>
/// OPC UA NodeId（→ UA Part 3 8.2 / DESIGN.md §4.1.3）。
/// <para>
/// 4 種の ID 形式（Numeric / String / Guid / Opaque）を持つ immutable 値型。
/// 文字列表現は <c>ns=1;i=1001</c> のような標準形式。
/// </para>
/// <para>
/// NodeId は一度払い出したら永久に変わらない（→ §4.1.3）。
/// 履歴・監査・ブックマークのキーになるため、再インポートで再採番してはならない。
/// </para>
/// </summary>
public readonly struct NodeId : IEquatable<NodeId>, IComparable<NodeId>
{
    /// <summary>ns=0 の UA 標準ノード。</summary>
    public const uint StandardNamespaceIndex = NodeIdRanges.StandardNamespaceIndex;

    /// <summary>ID の形式（UA Part 3 8.2.4.2）。</summary>
    public NodeIdType IdType { get; }

    /// <summary>名前空間インデックス。</summary>
    public uint NamespaceIndex { get; }

    /// <summary>Numeric ID。<see cref="IdType"/> が <see cref="NodeIdType.Numeric"/> のとき有効。</summary>
    public uint NumericId { get; }

    /// <summary>文字列 ID。<see cref="IdType"/> が <see cref="NodeIdType.String"/> のとき有効。</summary>
    public string? StringId { get; }

    /// <summary>GUID ID。<see cref="IdType"/> が <see cref="NodeIdType.Guid"/> のとき有効。</summary>
    public Guid GuidId { get; }

    /// <summary>Opaque（バイナリ）ID。<see cref="IdType"/> が <see cref="NodeIdType.Opaque"/> のとき有効。</summary>
    public string? OpaqueId { get; }

    /// <summary>Numeric NodeId を作る。</summary>
    public NodeId(uint numericId, uint namespaceIndex = StandardNamespaceIndex)
    {
        IdType = NodeIdType.Numeric;
        NamespaceIndex = namespaceIndex;
        NumericId = numericId;
        StringId = null;
        GuidId = default;
        OpaqueId = null;
    }

    /// <summary>文字列 NodeId を作る。</summary>
    public NodeId(string stringId, uint namespaceIndex = StandardNamespaceIndex)
    {
        ArgumentNullException.ThrowIfNull(stringId);
        IdType = NodeIdType.String;
        NamespaceIndex = namespaceIndex;
        NumericId = 0;
        StringId = stringId;
        GuidId = default;
        OpaqueId = null;
    }

    /// <summary>GUID NodeId を作る。</summary>
    public NodeId(Guid guidId, uint namespaceIndex = StandardNamespaceIndex)
    {
        IdType = NodeIdType.Guid;
        NamespaceIndex = namespaceIndex;
        NumericId = 0;
        StringId = null;
        GuidId = guidId;
        OpaqueId = null;
    }

    /// <summary>Opaque NodeId を作る。</summary>
    public NodeId(byte[] opaqueId, uint namespaceIndex = StandardNamespaceIndex)
    {
        ArgumentNullException.ThrowIfNull(opaqueId);
        IdType = NodeIdType.Opaque;
        NamespaceIndex = namespaceIndex;
        NumericId = 0;
        StringId = null;
        GuidId = default;
        OpaqueId = Convert.ToBase64String(opaqueId);
    }

    private NodeId(NodeIdType idType, uint namespaceIndex, uint numericId, string? stringId, Guid guidId, string? opaqueId)
    {
        IdType = idType;
        NamespaceIndex = namespaceIndex;
        NumericId = numericId;
        StringId = stringId;
        GuidId = guidId;
        OpaqueId = opaqueId;
    }

    /// <summary>
    /// <c>ns=1;i=1001</c> / <c>i=1001</c> / <c>ns=2;s=Line1.Temp</c> /
    /// <c>ns=1;g=...</c> / <c>ns=1;b=...</c> を解析する。
    /// <c>ns=</c> 省略時は ns=0。
    /// </summary>
    public static NodeId Parse(string text)
    {
        if (!TryParse(text, out var nodeId))
        {
            throw new FormatException($"NodeId として不正な文字列です: '{text}'");
        }

        return nodeId;
    }

    /// <summary><see cref="Parse(string)"/> の非例外版。</summary>
    public static bool TryParse(string? text, out NodeId nodeId)
    {
        nodeId = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        uint namespaceIndex = 0;

        // ns=<n>;
        if (span.StartsWith("ns=", StringComparison.Ordinal))
        {
            var semicolon = span.IndexOf(';');
            if (semicolon < 0)
            {
                return false;
            }

            var nsPart = span[3..semicolon];
            if (!uint.TryParse(nsPart, NumberStyles.None, CultureInfo.InvariantCulture, out namespaceIndex))
            {
                return false;
            }

            span = span[(semicolon + 1)..];
        }

        if (span.Length < 3 || span[1] != '=')
        {
            return false;
        }

        var value = span[2..];
        switch (span[0])
        {
            case 'i':
                if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric))
                {
                    return false;
                }

                nodeId = new NodeId(numeric, namespaceIndex);
                return true;

            case 's':
                if (value.IsEmpty)
                {
                    return false;
                }

                nodeId = new NodeId(NodeIdType.String, namespaceIndex, 0, value.ToString(), default, null);
                return true;

            case 'g':
                if (!Guid.TryParse(value, out var guid))
                {
                    return false;
                }

                nodeId = new NodeId(NodeIdType.Guid, namespaceIndex, 0, null, guid, null);
                return true;

            case 'b':
                if (value.IsEmpty)
                {
                    return false;
                }

                nodeId = new NodeId(NodeIdType.Opaque, namespaceIndex, 0, null, default, value.ToString());
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// <c>ns=1;i=1001</c> のような標準文字列表現。
    /// ns=0 の場合は <c>i=1001</c> のように省略する（UA Part 6 8.2.4）。
    /// </summary>
    public override string ToString()
    {
        var prefix = NamespaceIndex == 0 ? string.Empty : $"ns={NamespaceIndex.ToString(CultureInfo.InvariantCulture)};";
        return IdType switch
        {
            NodeIdType.Numeric => $"{prefix}i={NumericId.ToString(CultureInfo.InvariantCulture)}",
            NodeIdType.String => $"{prefix}s={StringId}",
            NodeIdType.Guid => $"{prefix}g={GuidId.ToString("D", CultureInfo.InvariantCulture)}",
            NodeIdType.Opaque => $"{prefix}b={OpaqueId}",
            _ => throw new InvalidOperationException($"未知の NodeIdType: {IdType}"),
        };
    }

    /// <inheritdoc />
    public bool Equals(NodeId other) =>
        IdType == other.IdType &&
        NamespaceIndex == other.NamespaceIndex &&
        NumericId == other.NumericId &&
        StringId == other.StringId &&
        GuidId == other.GuidId &&
        OpaqueId == other.OpaqueId;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NodeId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(IdType, NamespaceIndex, NumericId, StringId, GuidId, OpaqueId);

    /// <summary>相等比較。</summary>
    public static bool operator ==(NodeId left, NodeId right) => left.Equals(right);

    /// <summary>非相等比較。</summary>
    public static bool operator !=(NodeId left, NodeId right) => !left.Equals(right);

    /// <inheritdoc />
    public int CompareTo(NodeId other)
    {
        var result = NamespaceIndex.CompareTo(other.NamespaceIndex);
        if (result != 0)
        {
            return result;
        }

        result = IdType.CompareTo(other.IdType);
        if (result != 0)
        {
            return result;
        }

        return IdType switch
        {
            NodeIdType.Numeric => NumericId.CompareTo(other.NumericId),
            NodeIdType.String => string.CompareOrdinal(StringId, other.StringId),
            NodeIdType.Guid => GuidId.CompareTo(other.GuidId),
            NodeIdType.Opaque => string.CompareOrdinal(OpaqueId, other.OpaqueId),
            _ => 0,
        };
    }

    /// <summary>比較演算子。</summary>
    public static bool operator <(NodeId left, NodeId right) => left.CompareTo(right) < 0;

    /// <summary>比較演算子。</summary>
    public static bool operator <=(NodeId left, NodeId right) => left.CompareTo(right) <= 0;

    /// <summary>比較演算子。</summary>
    public static bool operator >(NodeId left, NodeId right) => left.CompareTo(right) > 0;

    /// <summary>比較演算子。</summary>
    public static bool operator >=(NodeId left, NodeId right) => left.CompareTo(right) >= 0;
}

// CA1720: String/Guid は BCL の型名と衝突するが、UA Part 3 8.2.4.2 の標準識別子
// （NodeIdType.String / NodeIdType.Guid）であり、改名すると §4.1「UA にない属性・
// 概念を発明しない」の逆側（標準からの逸脱）になるため抑制する。
#pragma warning disable CA1720

/// <summary>NodeId の ID 形式（UA Part 3 8.2.4.2）。</summary>
public enum NodeIdType : byte
{
    /// <summary>16 ビットの 2 文字表記（"i="）。</summary>
    Numeric = 0,

    /// <summary>文字列（"s="）。</summary>
    String = 1,

    /// <summary>GUID（"g="）。</summary>
    Guid = 2,

    /// <summary>Base64 バイナリ（"b="）。</summary>
    Opaque = 3,
}

#pragma warning restore CA1720
