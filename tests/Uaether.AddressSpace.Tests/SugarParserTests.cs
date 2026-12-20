using Uaether.Core;
using Uaether.Transforms;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// 糖衣パーサと正規化器のテスト（→ DESIGN.md §4.1.2 / §4.6.8）。
/// </summary>
public sealed class SugarParserTests
{
    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string XsdPath => Path.Combine(RepoRoot, "schemas", "uaether-sugar.xsd");
    private static string SamplePath => Path.Combine(RepoRoot, "schemas", "samples", "factory-basic.xml");

    [Fact]
    [Trait("Category", "Schema")]
    public void Parse_Sample_ParsesNodesAndTypes()
    {
        var xml = File.ReadAllText(SamplePath);
        var doc = new SugarParser().Parse(xml, XsdPath);

        Assert.Equal("1.0", doc.SchemaVersion);
        Assert.Equal(4, doc.StructureTypes.Count);
        Assert.Single(doc.EnumTypes);
        Assert.True(doc.Nodes.Count >= 4);

        var temp = doc.Nodes.First(n => n.BrowseName == "1:Temp");
        Assert.Equal("Variable", temp.NodeClass);
        Assert.Equal(2, temp.Transforms.Count);
        Assert.NotNull(temp.DriverMapping);
        Assert.Single(temp.Publishes);
    }

    [Fact]
    public void Parse_TransformStages_PreservesOrderAndKind()
    {
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:V" NodeClass="Variable" DataType="Double">
                  <uaether:Transform Direction="Inbound">
                    <Scale Factor="0.1" />
                    <Round Decimals="1" />
                    <Clamp Low="-50" High="150" OnViolation="Quality" />
                  </uaether:Transform>
                </uaether:Node>
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;
        var doc = new SugarParser().Parse(xml);
        var pipeline = doc.Nodes.Single().Transforms.Single();

        Assert.Equal(TransformDirection.Inbound, pipeline.Direction);
        Assert.Equal(3, pipeline.Stages.Count);
        Assert.Equal(TransformStageKind.Scale, pipeline.Stages[0].Kind);
        Assert.Equal(TransformStageKind.Round, pipeline.Stages[1].Kind);
        Assert.Equal(TransformStageKind.Clamp, pipeline.Stages[2].Kind);
        Assert.Equal(0.1, ((ScaleStageDeclaration)pipeline.Stages[0]).Factor);
    }

    [Fact]
    public void Parse_MethodArguments_ParsesDirectionAndTypes()
    {
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:Line" NodeClass="Object" />
                <uaether:Node NodeId="ns=1;i=5100" BrowseName="1:ChangeRecipe" NodeClass="Method"
                              ParentNodeId="ns=1;i=5000">
                  <uaether:Arguments>
                    <Argument Name="RecipeId" DataType="String" Direction="Input" />
                    <Argument Name="Result" DataType="Boolean" Direction="Output" />
                  </uaether:Arguments>
                  <uaether:Operation RequiresConfirmation="true" Permission="operator.recipe" />
                </uaether:Node>
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;
        var doc = new SugarParser().Parse(xml);
        var method = doc.Nodes.Single(n => n.NodeClass == "Method");

        Assert.Equal(2, method.Arguments.Count);
        Assert.Equal("RecipeId", method.Arguments[0].Name);
        Assert.Equal(ArgumentDirection.Input, method.Arguments[0].Direction);
        Assert.Equal(ArgumentDirection.Output, method.Arguments[1].Direction);
        Assert.True(method.Operation!.RequiresConfirmation);
        Assert.Equal("operator.recipe", method.Operation!.Permission);

        var model = SugarNormalizer.Normalize(doc, new NodeIdMap());
        Assert.Equal(2, model.Nodes.Single(n => n.NodeClass == NodeClass.Method).Arguments.Count);
    }

    [Fact]
    public void Normalize_DriverMappingScale_PrependsScaleStage()
    {
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node NodeId="ns=1;i=5000" BrowseName="1:V" NodeClass="Variable" DataType="Double">
                  <uaether:DriverMapping DeviceId="d1" Address="40001" Scale="0.1" Offset="2" />
                </uaether:Node>
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;
        var doc = new SugarParser().Parse(xml);
        var model = SugarNormalizer.Normalize(doc, new NodeIdMap());
        var node = model.Nodes.Single();

        var inbound = node.Transforms.Single(p => p.Direction == TransformDirection.Inbound);
        Assert.Equal(TransformStageKind.Scale, inbound.Stages[0].Kind);
        Assert.Equal(TransformStageKind.Offset, inbound.Stages[1].Kind);
        Assert.Equal(0.1, ((ScaleStageDeclaration)inbound.Stages[0]).Factor);
        Assert.Equal(2.0, ((OffsetStageDeclaration)inbound.Stages[1]).Value);
    }

    [Fact]
    public void Normalize_RepeatedImport_KeepsNodeIdStable()
    {
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node BrowseName="1:V" NodeClass="Variable" DataType="Double" NodeId="" />
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;
        var doc = new SugarParser().Parse(xml);
        var map = new NodeIdMap();
        var first = SugarNormalizer.Normalize(doc, map).Nodes.Single().NodeId;
        var second = SugarNormalizer.Normalize(doc, map).Nodes.Single().NodeId;

        Assert.Equal(first, second);
        Assert.Equal(NodeIdRanges.UserFirst, first.NumericId);
    }

    [Fact]
    public void Normalize_PreservesDisplayTextAndLocale()
    {
        var xml = """
            <uaether:AddressSpace xmlns:uaether="urn:uaether:extensions" SchemaVersion="1.0">
              <uaether:Nodes>
                <uaether:Node BrowseName="1:V" NodeClass="Variable" DataType="Double"
                              DisplayName="Temperature" Description="Room sensor" />
              </uaether:Nodes>
            </uaether:AddressSpace>
            """;

        var entry = SugarNormalizer.Normalize(new SugarParser().Parse(xml), new NodeIdMap()).Nodes.Single();

        Assert.Equal("Temperature", entry.DisplayName.Text);
        Assert.Equal("en-US", entry.DisplayName.Locale);
        Assert.Equal("Room sensor", entry.Description.Text);
        Assert.Equal("en-US", entry.Description.Locale);
    }
}
