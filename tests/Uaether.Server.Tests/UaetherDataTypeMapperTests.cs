using Opc.Ua;
using Uaether.AddressSpace;
using Uaether.Server;

namespace Uaether.Server.Tests;

public sealed class UaetherDataTypeMapperTests
{
    [Theory]
    [InlineData("Int16", 4)]
    [InlineData("TwoByte", 5)]
    [InlineData("Double", 11)]
    [InlineData("String", 12)]
    [InlineData("DataValue", 23)]
    [InlineData("Image", 30)]
    public void Map_returns_standard_data_type_id(string dataType, uint expectedIdentifier)
    {
        var result = UaetherDataTypeMapper.Map(dataType, new AddressSpaceModel());

        Assert.Equal(new NodeId(expectedIdentifier), result);
    }

    [Fact]
    public void Map_uses_structure_and_enumeration_base_types_for_declared_types()
    {
        var model = new AddressSpaceModel();
        model.AddStructureType(new StructureTypeDeclaration { Name = "Telemetry" });
        model.AddEnumType(new EnumTypeDeclaration { Name = "Mode" });

        Assert.Equal(DataTypeIds.Structure, UaetherDataTypeMapper.Map("Telemetry", model));
        Assert.Equal(DataTypeIds.Enumeration, UaetherDataTypeMapper.Map("Mode", model));
    }

    [Fact]
    public void Map_with_namespace_returns_custom_type_entity_node_ids()
    {
        var model = new AddressSpaceModel();
        model.AddStructureType(new StructureTypeDeclaration { Name = "Telemetry" });
        model.AddEnumType(new EnumTypeDeclaration { Name = "Mode" });

        Assert.Equal(new NodeId("uaether:type:Telemetry", 2), UaetherDataTypeMapper.Map("Telemetry", model, 2));
        Assert.Equal(new NodeId("uaether:type:Mode", 2), UaetherDataTypeMapper.Map("Mode", model, 2));
        // 標準型は名前空間に関係なく ns=0 のまま
        Assert.Equal(DataTypeIds.Double, UaetherDataTypeMapper.Map("Double", model, 2));
    }

    [Fact]
    public void Map_rejects_unknown_type_names()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => UaetherDataTypeMapper.Map("Unrecognized", new AddressSpaceModel()));

        Assert.Contains("Unrecognized", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-2, ValueRanks.Any)]
    [InlineData(-1, ValueRanks.Any)]
    [InlineData(0, ValueRanks.Scalar)]
    [InlineData(1, ValueRanks.OneDimension)]
    [InlineData(2, ValueRanks.TwoDimensions)]
    public void MapValueRank_translates_uaether_rank_conventions(int valueRank, int expected)
    {
        Assert.Equal(expected, UaetherDataTypeMapper.MapValueRank(valueRank));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Map_access_level_removes_current_write_without_outbound_and_writable_driver(
        bool hasOutboundPipeline,
        bool driverWritable)
    {
        var result = UaetherAccessLevelMapper.Map(
            AccessLevel.CurrentRead | AccessLevel.CurrentWrite,
            hasOutboundPipeline,
            driverWritable);

        Assert.Equal(AccessLevels.CurrentRead, result);
    }

    [Fact]
    public void Map_access_level_preserves_current_write_when_outbound_and_writable_driver_exist()
    {
        var result = UaetherAccessLevelMapper.Map(
            AccessLevel.CurrentRead | AccessLevel.CurrentWrite,
            hasOutboundPipeline: true,
            driverWritable: true);

        Assert.Equal(AccessLevels.CurrentRead | AccessLevels.CurrentWrite, result);
    }
}
