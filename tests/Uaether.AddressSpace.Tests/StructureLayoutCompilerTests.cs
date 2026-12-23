using Uaether.Core;

namespace Uaether.AddressSpace.Tests;

/// <summary>
/// 宣言層 → <see cref="StructureLayoutDefinition"/> コンパイル（→ DESIGN.md §4.5.1 / §4.5.4 / Issue #44）。
/// </summary>
public sealed class StructureLayoutCompilerTests
{
    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string SamplePath =>
        Path.Combine(RepoRoot, "schemas", "samples", "factory-basic.xml");

    private static string XsdPath =>
        Path.Combine(RepoRoot, "schemas", "uaether-sugar.xsd");

    [Fact]
    public void Compile_FactoryBasicSample_AllStructureTypes_Succeed()
    {
        var model = LoadSample();

        foreach (var structure in model.StructureTypes)
        {
            var result = StructureLayoutCompiler.Compile(model, structure.Name);
            Assert.True(result.IsSuccessful, $"{structure.Name}: {string.Join("; ", result.Diagnostics)}");
        }
    }

    [Fact]
    public void Compile_FactoryBasicRecipeType_ResolvesNestedAndArrayFields()
    {
        var model = LoadSample();

        var result = StructureLayoutCompiler.Compile(model, "RecipeType");

        Assert.True(result.IsSuccessful);
        var definition = result.Definition!;
        Assert.Equal("RecipeType", definition.Name);
        Assert.Equal(-1, result.ArrayLength);
        Assert.Equal(4, definition.Fields.Count);

        var recipeId = definition.Fields[0];
        Assert.Equal("RecipeId", recipeId.Name);
        Assert.Equal(LayoutFieldType.String, recipeId.FieldType);
        Assert.Equal(1024, recipeId.FixedLength);

        var limits = definition.Fields[2];
        Assert.Equal(LayoutFieldType.Structure, limits.FieldType);
        Assert.Equal("LimitType", limits.Nested!.Name);

        var zones = definition.Fields[3];
        Assert.Equal(4, zones.ArrayLength);
    }

    [Fact]
    public void Compile_FactoryBasicAlarmListType_ResolvesNamedArrayType()
    {
        var model = LoadSample();

        var result = StructureLayoutCompiler.Compile(model, "AlarmListType");

        Assert.True(result.IsSuccessful);
        // 具名配列型は要素型の定義 + 配列長で返す（→ §4.5.1）。
        Assert.Equal("AlarmEntryType", result.Definition!.Name);
        Assert.Equal(0, result.ArrayLength);
    }

    [Fact]
    public void Compile_NamespacePrefixedType_Resolves()
    {
        var model = LoadSample();

        var result = StructureLayoutCompiler.Compile(model, "uaether:LimitType");

        Assert.True(result.IsSuccessful);
        Assert.Equal("LimitType", result.Definition!.Name);
    }

    [Fact]
    public void Compile_FactoryBasicRecipeType_CreatesLayoutWithExpectedSize()
    {
        var model = LoadSample();
        var options = new StructureLayoutCompilerOptions { StringFixedLength = 16 };

        var result = StructureLayoutCompiler.Compile(model, "RecipeType", options);
        var layout = BinaryLayout.Create(result.Definition!);

        // String(16) + Double(8) + LimitType(16) + Double[4](32) = 72。
        Assert.Equal(72, layout.SizeOf);
    }

    [Fact]
    public void Compile_StructureArrayField_ResolvesNestedWithArrayLength()
    {
        var model = BuildModel(
            new StructureTypeDeclaration
            {
                Name = "Point",
                Fields =
                [
                    new StructureFieldDeclaration("X", "Int16"),
                    new StructureFieldDeclaration("Y", "Int16"),
                ],
            },
            new StructureTypeDeclaration
            {
                Name = "Polygon",
                Fields = [new StructureFieldDeclaration("Points", "Point", ValueRank: 1, ArrayDimensions: [3])],
            });

        var result = StructureLayoutCompiler.Compile(model, "Polygon");

        Assert.True(result.IsSuccessful);
        var points = result.Definition!.Fields.Single();
        Assert.Equal(LayoutFieldType.Structure, points.FieldType);
        Assert.Equal(3, points.ArrayLength);
        Assert.Equal("Point", points.Nested!.Name);
    }

    [Fact]
    public void Compile_MultiDimensionalArray_FlattensToProduct()
    {
        var model = BuildModel(new StructureTypeDeclaration
        {
            Name = "Matrix",
            Fields = [new StructureFieldDeclaration("Cells", "Int32", ValueRank: 2, ArrayDimensions: [3, 4])],
        });

        var result = StructureLayoutCompiler.Compile(model, "Matrix");

        Assert.True(result.IsSuccessful);
        Assert.Equal(12, result.Definition!.Fields.Single().ArrayLength);
    }

    [Fact]
    public void Compile_VariableLengthArrayField_ResolvesToZero()
    {
        var model = BuildModel(new StructureTypeDeclaration
        {
            Name = "Buffer",
            Fields = [new StructureFieldDeclaration("Data", "Byte", ValueRank: 1, ArrayDimensions: [0])],
        });

        var result = StructureLayoutCompiler.Compile(model, "Buffer");

        Assert.True(result.IsSuccessful);
        Assert.Equal(0, result.Definition!.Fields.Single().ArrayLength);
    }

    [Fact]
    public void Compile_EnumField_MapsToInt32()
    {
        var model = new AddressSpaceModel();
        model.AddEnumType(new EnumTypeDeclaration
        {
            Name = "MachineStateType",
            Fields = [new EnumFieldDeclaration("Stopped", 0)],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "Status",
            Fields = [new StructureFieldDeclaration("State", "MachineStateType")],
        });

        var result = StructureLayoutCompiler.Compile(model, "Status");

        Assert.True(result.IsSuccessful);
        Assert.Equal(LayoutFieldType.Int32, result.Definition!.Fields.Single().FieldType);
    }

    [Fact]
    public void Compile_UnknownStructureType_ReturnsDiagnostic()
    {
        var model = BuildModel();

        var result = StructureLayoutCompiler.Compile(model, "Missing");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "UNKNOWN_STRUCTURE_TYPE");
    }

    [Fact]
    public void Compile_UnknownFieldType_ReturnsDiagnostic()
    {
        var model = BuildModel(new StructureTypeDeclaration
        {
            Name = "Bad",
            Fields = [new StructureFieldDeclaration("X", "NoSuchType")],
        });

        var result = StructureLayoutCompiler.Compile(model, "Bad");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "UNKNOWN_DATA_TYPE");
    }

    [Fact]
    public void Compile_UnsupportedScalarType_ReturnsDiagnostic()
    {
        var model = BuildModel(new StructureTypeDeclaration
        {
            Name = "Bad",
            Fields = [new StructureFieldDeclaration("Id", "Guid")],
        });

        var result = StructureLayoutCompiler.Compile(model, "Bad");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "UNSUPPORTED_DATA_TYPE");
    }

    [Fact]
    public void Compile_CyclicStructures_ReturnsDiagnostic()
    {
        var model = BuildModel(
            new StructureTypeDeclaration
            {
                Name = "A",
                Fields = [new StructureFieldDeclaration("B", "B")],
            },
            new StructureTypeDeclaration
            {
                Name = "B",
                Fields = [new StructureFieldDeclaration("A", "A")],
            });

        var result = StructureLayoutCompiler.Compile(model, "A");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "CYCLIC_STRUCTURE_TYPE");
    }

    [Fact]
    public void Compile_EmptyStructure_ReturnsDiagnostic()
    {
        var model = BuildModel(new StructureTypeDeclaration { Name = "Empty" });

        var result = StructureLayoutCompiler.Compile(model, "Empty");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "EMPTY_STRUCTURE_TYPE");
    }

    [Fact]
    public void Compile_VariantRank_ReturnsDiagnostic()
    {
        var model = BuildModel(new StructureTypeDeclaration
        {
            Name = "Bad",
            Fields = [new StructureFieldDeclaration("Any", "Int32", ValueRank: -2)],
        });

        var result = StructureLayoutCompiler.Compile(model, "Bad");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "VARIANT_RANK_NOT_ALLOWED");
    }

    [Fact]
    public void Compile_DepthExceedsLimit_ReturnsDiagnostic()
    {
        var model = new AddressSpaceModel();
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "L1",
            Fields = [new StructureFieldDeclaration("V", "Byte")],
        });
        for (var level = 2; level <= 9; level++)
        {
            model.AddStructureType(new StructureTypeDeclaration
            {
                Name = $"L{level}",
                Fields =
                [
                    new StructureFieldDeclaration("Inner", $"L{level - 1}"),
                ],
            });
        }

        var result = StructureLayoutCompiler.Compile(model, "L9");

        Assert.False(result.IsSuccessful);
        AssertDiagnostic(result, "STRUCTURE_DEPTH_EXCEEDED");
    }

    [Fact]
    public void Compile_ByteOrderOption_AppliesToAllLevels()
    {
        var model = BuildModel(
            new StructureTypeDeclaration
            {
                Name = "Inner",
                Fields = [new StructureFieldDeclaration("V", "Int32")],
            },
            new StructureTypeDeclaration
            {
                Name = "Outer",
                Fields = [new StructureFieldDeclaration("Child", "Inner")],
            });
        var options = new StructureLayoutCompilerOptions { ByteOrder = ByteOrder.BigEndianWordSwapped };

        var result = StructureLayoutCompiler.Compile(model, "Outer", options);

        Assert.True(result.IsSuccessful);
        Assert.Equal(ByteOrder.BigEndianWordSwapped, result.Definition!.ByteOrder);
        Assert.Equal(ByteOrder.BigEndianWordSwapped, result.Definition.Fields.Single().Nested!.ByteOrder);
    }

    [Theory]
    [InlineData("LittleEndian", ByteOrder.LittleEndian)]
    [InlineData("BigEndian", ByteOrder.BigEndian)]
    [InlineData("LittleEndianWordSwapped", ByteOrder.LittleEndianWordSwapped)]
    [InlineData("BigEndianWordSwapped", ByteOrder.BigEndianWordSwapped)]
    [InlineData("Mixed", ByteOrder.LittleEndianWordSwapped)]
    public void TryParseByteOrder_KnownValues_Succeeds(string value, ByteOrder expected)
    {
        Assert.True(StructureLayoutCompiler.TryParseByteOrder(value, out var byteOrder));
        Assert.Equal(expected, byteOrder);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bogus")]
    [InlineData("littleEndian")]
    public void TryParseByteOrder_UnknownValues_Fails(string? value)
    {
        Assert.False(StructureLayoutCompiler.TryParseByteOrder(value, out _));
    }

    [Theory]
    [InlineData("None", LayoutPacking.None)]
    [InlineData("Packed", LayoutPacking.None)]
    [InlineData("Natural", LayoutPacking.Natural)]
    public void TryParsePacking_KnownValues_Succeeds(string value, LayoutPacking expected)
    {
        Assert.True(StructureLayoutCompiler.TryParsePacking(value, out var packing));
        Assert.Equal(expected, packing);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bogus")]
    public void TryParsePacking_UnknownValues_Fails(string? value)
    {
        Assert.False(StructureLayoutCompiler.TryParsePacking(value, out _));
    }

    private static void AssertDiagnostic(StructureLayoutCompileResult result, string code) =>
        Assert.Contains(result.Diagnostics, d => d.Code == code && d.Severity == DiagnosticSeverity.Error);

    private static AddressSpaceModel LoadSample()
    {
        var xml = File.ReadAllText(SamplePath);
        var doc = new SugarParser().Parse(xml, XsdPath);
        return SugarNormalizer.Normalize(doc, new NodeIdMap { EnforceReservedRanges = false });
    }

    private static AddressSpaceModel BuildModel(
        params StructureTypeDeclaration[] structures)
    {
        var model = new AddressSpaceModel();
        foreach (var structure in structures)
        {
            model.AddStructureType(structure);
        }

        return model;
    }
}
