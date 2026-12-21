namespace Uaether.AddressSpace;

/// <summary>
/// NodeSet2（OPC UA Types.xsd）関連の定数（→ DESIGN.md §4.1）。
/// </summary>
public static class NodeSet2Constants
{
    /// <summary>NodeSet2 スキーマの名前空間（UANodeSet ルートの xmlns）。</summary>
    public const string TypesNamespace = "http://opcfoundation.org/UA/2008/02/Types.xsd";

    /// <summary>UA 標準名前空間（ua: プレフィックス）。</summary>
    public const string UaNamespace = "http://opcfoundation.org/UA/";

    /// <summary>uaether 固有の型宣言名前空間（ux: プレフィックス、→ §4.1.1）。</summary>
    public const string ConfigNamespace = "urn:uaether:config";

    /// <summary>uaether 固有設定コンテナの BrowseName（ローカル名）。</summary>
    public const string ConfigContainerName = "Config";

    /// <summary>
    /// UA 標準の具象スカラー型名 → ns=0 の数値 NodeId（→ UA Part 6 A.1 / Part 5 附表）。
    /// 抽象型（Structure / Enumeration / Variant など）は含めない。これらは
    /// <c>ux:DataTypeName</c> の config プロパティで原文字列を保持し往復させる。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, uint> StandardDataTypeIds =
        new Dictionary<string, uint>(StringComparer.Ordinal)
        {
            ["Boolean"] = 1,
            ["SByte"] = 2,
            ["Byte"] = 3,
            ["Int16"] = 4,
            ["UInt16"] = 5,
            ["Int32"] = 6,
            ["UInt32"] = 7,
            ["Int64"] = 8,
            ["UInt64"] = 9,
            ["Float"] = 10,
            ["Double"] = 11,
            ["Decimal"] = 12,
            ["String"] = 13,
            ["DateTime"] = 14,
            ["Guid"] = 15,
            ["NodeId"] = 16,
            ["ExpandedNodeId"] = 17,
            ["StatusCode"] = 18,
            ["QualifiedName"] = 19,
            ["LocalizedText"] = 20,
            ["XmlElement"] = 21,
            ["ByteString"] = 22,
            ["Duration"] = 23,
            ["UtcTime"] = 24,
        };

    /// <summary>
    /// ns=0 の数値 NodeId → UA 標準データ型名（<see cref="StandardDataTypeIds"/> の逆写像）。
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, string> StandardDataTypeNames =
        BuildReverse(StandardDataTypeIds);

    private static Dictionary<uint, string> BuildReverse(IReadOnlyDictionary<string, uint> map)
    {
        var reverse = new Dictionary<uint, string>();
        foreach (var (name, id) in map)
        {
            reverse[id] = name;
        }

        return reverse;
    }
}
