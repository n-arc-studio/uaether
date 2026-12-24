namespace Uaether.Host;

/// <summary>
/// Web UI のノード追加フォームから糖衣 XML 断片を組み立てる（→ Issue #6 / #48）。
/// Razor のマークアップパーサと衝突しないよう、XML 文字列生成を C# 側に分離する。
/// </summary>
public static class AddFragmentBuilder
{
    private const string NodeOpen = "<uaether:Node";
    private const string NodeClose = "</uaether:Node>";
    private const string NodeNs = "xmlns:uaether=\"urn:uaether:extensions\"";

    /// <summary>追加するノードの型。</summary>
    public enum AddNodeKind
    {
        /// <summary>Object ノード。</summary>
        ObjectNode,

        /// <summary>Variable ノード。</summary>
        VariableNode,

        /// <summary>Method ノード。</summary>
        MethodNode,
    }

    /// <summary>フォーム入力。</summary>
    /// <param name="Kind">ノード種別。</param>
    /// <param name="NodeId">割当 NodeId 文字列。</param>
    /// <param name="BrowseName">BrowseName（名前空間プレフィックス付き）。</param>
    /// <param name="DisplayName">表示名。</param>
    /// <param name="ParentNodeId">親 NodeId（null でルート直下）。</param>
    /// <param name="DataType">Variable の DataType。</param>
    /// <param name="AccessLevel">Variable の AccessLevel。</param>
    /// <param name="DeviceId">DriverMapping の DeviceId（空で割当なし）。</param>
    /// <param name="Address">Variable の Address / Method の WriteTarget。</param>
    /// <param name="WriteValue">Method の WriteValue。</param>
    public sealed record AddNodeInput(
        AddNodeKind Kind,
        string NodeId,
        string BrowseName,
        string DisplayName,
        string? ParentNodeId,
        string DataType = "Double",
        string AccessLevel = "CurrentRead",
        string DeviceId = "",
        string Address = "",
        string WriteValue = "");

    /// <summary>入力から糖衣 XML 断片を組み立てる。</summary>
    public static string Build(AddNodeInput input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input.NodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.BrowseName);
        var parent = string.IsNullOrEmpty(input.ParentNodeId)
            ? string.Empty
            : $" ParentNodeId=\"{input.ParentNodeId}\"";

        return input.Kind switch
        {
            AddNodeKind.ObjectNode => $"{NodeOpen} {NodeNs} NodeId=\"{input.NodeId}\" BrowseName=\"{input.BrowseName}\" DisplayName=\"{input.DisplayName}\" NodeClass=\"Object\"{parent} />",
            AddNodeKind.MethodNode => BuildMethod(input, parent),
            _ => BuildVariable(input, parent),
        };
    }

    private static string BuildMethod(AddNodeInput input, string parent) =>
        $"{NodeOpen} {NodeNs} NodeId=\"{input.NodeId}\" BrowseName=\"{input.BrowseName}\" DisplayName=\"{input.DisplayName}\" NodeClass=\"Method\"{parent}>\n" +
        $"  <uaether:DriverMapping DeviceId=\"{input.DeviceId}\" WriteTarget=\"{input.Address}\" WriteValue=\"{input.WriteValue}\" DataType=\"String\" />\n" +
        "  <uaether:Operation />\n" +
        NodeClose;

    private static string BuildVariable(AddNodeInput input, string parent)
    {
        var head = $"{NodeOpen} {NodeNs} NodeId=\"{input.NodeId}\" BrowseName=\"{input.BrowseName}\" DisplayName=\"{input.DisplayName}\" NodeClass=\"Variable\"{parent} DataType=\"{input.DataType}\" AccessLevel=\"{input.AccessLevel}\"";
        if (string.IsNullOrEmpty(input.DeviceId))
        {
            return head + " />";
        }

        return head + ">\n" +
            $"  <uaether:DriverMapping DeviceId=\"{input.DeviceId}\" Address=\"{input.Address}\" DataType=\"{input.DataType}\" />\n" +
            NodeClose;
    }
}
