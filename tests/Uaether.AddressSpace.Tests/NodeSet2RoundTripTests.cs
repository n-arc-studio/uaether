using System.Text.Json;
using System.Text.Json.Serialization;
using Uaether.Core;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// 糖衣 XML → NodeSet2 → 糖衣（モデル）の往復で情報が欠落しないことを検証する
/// （→ DESIGN.md §4.1 / Issue #18 完了条件）。
/// </summary>
public sealed class NodeSet2RoundTripTests
{
    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string SamplePath =>
        Path.Combine(RepoRoot, "schemas", "samples", "factory-basic.xml");

    private static string XsdPath =>
        Path.Combine(RepoRoot, "schemas", "uaether-sugar.xsd");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new NodeIdJsonConverter(), new TransformStageJsonConverter() },
    };

    private static AddressSpaceModel LoadSugar()
    {
        var xml = File.ReadAllText(SamplePath);
        var doc = new SugarParser().Parse(xml, XsdPath);
        // サンプルは ns=1;i=1001 等の予約 NodeId を宣言しているため予約検証を迂回する（→ §4.1.3）
        return SugarNormalizer.Normalize(doc, new NodeIdMap { EnforceReservedRanges = false });
    }

    [Fact]
    [Trait("Category", "NodeSet2")]
    public void Export_ProducesValidNodeSet2Root()
    {
        var model = LoadSugar();
        var xml = new NodeSet2Exporter().Export(model);

        Assert.Contains("<UANodeSet", xml, StringComparison.Ordinal);
        Assert.Contains("http://opcfoundation.org/UA/2008/02/Types.xsd", xml, StringComparison.Ordinal);
        Assert.Contains("urn:uaether:config", xml, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "NodeSet2")]
    public void RoundTrip_SugarToNodeSet2ToModel_NoInformationLoss()
    {
        var original = LoadSugar();
        var xml = new NodeSet2Exporter().Export(original);
        var reloaded = new NodeSet2Loader().Load(xml);

        Assert.Equal(original.NodeCount, reloaded.NodeCount);

        foreach (var node in original.Nodes)
        {
            var other = reloaded.FindNode(node.NodeId);
            Assert.NotNull(other);
            AssertNodeEquivalent(node, other!);
        }
    }

    [Fact]
    [Trait("Category", "NodeSet2")]
    public void RoundTrip_Types_NoInformationLoss()
    {
        var original = LoadSugar();
        var xml = new NodeSet2Exporter().Export(original);
        var reloaded = new NodeSet2Loader().Load(xml);

        Assert.Equal(
            original.StructureTypes.Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal),
            reloaded.StructureTypes.Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal));

        foreach (var st in original.StructureTypes)
        {
            var other = reloaded.FindStructureType(st.Name);
            Assert.NotNull(other);
            Assert.Equal(st.BaseType, other!.BaseType);
            Assert.Equal(st.ValueRank, other.ValueRank);
            Assert.Equal(st.DefaultEncoding, other.DefaultEncoding);
            Assert.Equal(st.Version, other.Version);
            AssertJson(st.Fields, other.Fields);
        }

        Assert.Equal(
            original.EnumTypes.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal),
            reloaded.EnumTypes.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));

        foreach (var et in original.EnumTypes)
        {
            var other = reloaded.FindEnumType(et.Name);
            Assert.NotNull(other);
            AssertJson(et.Fields, other!.Fields);
        }
    }

    [Fact]
    [Trait("Category", "NodeSet2")]
    public void RoundTrip_SecondPass_StillEquivalent()
    {
        var original = LoadSugar();
        var first = new NodeSet2Exporter().Export(original);
        var reloaded = new NodeSet2Loader().Load(first);
        var second = new NodeSet2Exporter().Export(reloaded);
        var reloadedAgain = new NodeSet2Loader().Load(second);

        // 二度目の往復でも情報が安定していること（NodeSet2 が内部表現として自己完結している証左）
        Assert.Equal(reloaded.NodeCount, reloadedAgain.NodeCount);
        foreach (var node in reloaded.Nodes)
        {
            var other = reloadedAgain.FindNode(node.NodeId);
            Assert.NotNull(other);
            AssertNodeEquivalent(node, other!);
        }
    }

    private static void AssertNodeEquivalent(NodeEntry a, NodeEntry b)
    {
        Assert.Equal(a.NodeId, b.NodeId);
        Assert.Equal(a.BrowseName, b.BrowseName);
        Assert.Equal(a.DisplayName, b.DisplayName);
        Assert.Equal(a.Description, b.Description);
        Assert.Equal(a.NodeClass, b.NodeClass);
        Assert.Equal(a.ParentNodeId, b.ParentNodeId);
        Assert.Equal(a.DataType, b.DataType);
        Assert.Equal(a.AccessLevel, b.AccessLevel);
        Assert.Equal(a.ValueRank, b.ValueRank);
        AssertArrayDimensions(a.ArrayDimensions, b.ArrayDimensions);
        Assert.Equal(a.KeepRaw, b.KeepRaw);
        Assert.Equal(a.DeviceId, b.DeviceId);

        AssertJson(a.DriverMapping, b.DriverMapping);
        AssertJson(a.EngineeringUnits, b.EngineeringUnits);
        AssertJson(a.EURange, b.EURange);
        AssertJson(a.InstrumentRange, b.InstrumentRange);
        Assert.Equal(a.ValuePrecision, b.ValuePrecision);
        AssertJson(a.AlarmLimits, b.AlarmLimits);
        AssertJson(a.StateMachine, b.StateMachine);
        AssertJson(a.SceneObject, b.SceneObject);
        AssertJson(a.StateMapping, b.StateMapping);
        AssertJson(a.Operation, b.Operation);
        AssertJson(a.Transforms, b.Transforms);
        AssertJson(a.Arguments, b.Arguments);
        AssertJson(a.Publishes, b.Publishes);
    }

    private static void AssertArrayDimensions(uint[]? a, uint[]? b)
    {
        if (a is null || b is null)
        {
            Assert.True(a is null && b is null);
            return;
        }

        Assert.Equal(a, b);
    }

    private static void AssertJson<T>(T expected, T actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected, JsonOptions), JsonSerializer.Serialize(actual, JsonOptions));
}
