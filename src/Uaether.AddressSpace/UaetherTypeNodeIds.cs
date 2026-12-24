using Uaether.Core;

namespace Uaether.AddressSpace;

/// <summary>
/// カスタム Structure / Enumeration の NodeId 規約（→ DESIGN.md §4.5 / Issue #4）。
/// NodeSet2 エクスポータと UaetherNodeManager が同一の NodeId を使うための共有ヘルパー。
/// 型ノードは <c>uaether:type:{型名}</c>、既定バイナリエンコーディングノードは
/// <c>uaether:type:{型名}:DefaultBinary</c>（モデル名前空間 ns=1 の String NodeId）。
/// </summary>
public static class UaetherTypeNodeIds
{
    /// <summary>型宣言が属するモデル上の名前空間インデックス。</summary>
    public const uint ModelNamespaceIndex = 1;

    /// <summary>既定エンコーディングノードの BrowseName。</summary>
    public const string DefaultBinaryBrowseName = "Default Binary";

    /// <summary>型ノードの NodeId 文字列部分を作る。</summary>
    /// <param name="typeName">型名。</param>
    /// <returns>NodeId の識別子文字列。</returns>
    public static string TypeIdString(string typeName) => $"uaether:type:{typeName}";

    /// <summary>エンコーディングノードの NodeId 文字列部分を作る。</summary>
    /// <param name="typeName">型名。</param>
    /// <param name="encoding">エンコーディング名（例: <c>DefaultBinary</c>）。</param>
    /// <returns>NodeId の識別子文字列。</returns>
    public static string EncodingIdString(string typeName, string encoding) => $"uaether:type:{typeName}:{encoding}";

    /// <summary>型ノードの NodeId を作る（モデル名前空間）。</summary>
    /// <param name="typeName">型名。</param>
    /// <returns>型ノードの NodeId。</returns>
    public static NodeId For(string typeName) => new(TypeIdString(typeName), ModelNamespaceIndex);

    /// <summary>既定バイナリエンコーディングノードの NodeId を作る（モデル名前空間）。</summary>
    /// <param name="typeName">型名。</param>
    /// <returns>エンコーディングノードの NodeId。</returns>
    public static NodeId DefaultBinary(string typeName) => new(EncodingIdString(typeName, DefaultBinaryBrowseName), ModelNamespaceIndex);
}
