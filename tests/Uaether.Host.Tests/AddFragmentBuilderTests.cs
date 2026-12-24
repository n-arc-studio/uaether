using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary><see cref="AddFragmentBuilder"/> の単体テスト（→ Issue #6 / #48）。</summary>
public sealed class AddFragmentBuilderTests
{
    [Fact]
    public void Build_Object_ReturnsSelfClosingNode()
    {
        var xml = AddFragmentBuilder.Build(new AddFragmentBuilder.AddNodeInput(
            AddFragmentBuilder.AddNodeKind.ObjectNode,
            "ns=1;i=6000",
            "1:Line",
            "ライン",
            "ns=1;i=5000"));
        Assert.Contains("NodeClass=\"Object\"", xml);
        Assert.Contains("ParentNodeId=\"ns=1;i=5000\"", xml);
        Assert.EndsWith("/>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_VariableWithoutDevice_ReturnsSelfClosingNode()
    {
        var xml = AddFragmentBuilder.Build(new AddFragmentBuilder.AddNodeInput(
            AddFragmentBuilder.AddNodeKind.VariableNode,
            "ns=1;i=6001",
            "1:Humidity",
            "湿度",
            null,
            DataType: "Double"));
        Assert.Contains("NodeClass=\"Variable\"", xml);
        Assert.DoesNotContain("DriverMapping", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("ParentNodeId", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_VariableWithDevice_IncludesDriverMapping()
    {
        var xml = AddFragmentBuilder.Build(new AddFragmentBuilder.AddNodeInput(
            AddFragmentBuilder.AddNodeKind.VariableNode,
            "ns=1;i=6002",
            "1:Flow",
            "流量",
            "ns=1;i=5000",
            DataType: "Int32",
            DeviceId: "demo",
            Address: "Flow"));
        Assert.Contains("<uaether:DriverMapping DeviceId=\"demo\" Address=\"Flow\" DataType=\"Int32\" />", xml, StringComparison.Ordinal);
        Assert.Contains("</uaether:Node>", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_Method_IncludesWriteTargetAndOperation()
    {
        var xml = AddFragmentBuilder.Build(new AddFragmentBuilder.AddNodeInput(
            AddFragmentBuilder.AddNodeKind.MethodNode,
            "ns=1;i=6003",
            "1:Reset",
            "リセット",
            "ns=1;i=5000",
            DeviceId: "demo",
            Address: "RunState",
            WriteValue: "IDLE"));
        Assert.Contains("NodeClass=\"Method\"", xml);
        Assert.Contains("WriteTarget=\"RunState\"", xml);
        Assert.Contains("WriteValue=\"IDLE\"", xml);
        Assert.Contains("<uaether:Operation />", xml);
    }
}
