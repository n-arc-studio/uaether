namespace Uaether.Core.Tests;

/// <summary>
/// 構造体の実行時値 <see cref="StructureValue"/>（→ DESIGN.md §4.5）。
/// </summary>
public sealed class StructureValueTests
{
    [Fact]
    public void Indexer_ByName_ReturnsAssignedValue()
    {
        var value = new StructureValue(["RecipeId", "TargetTemp"]);
        value["RecipeId"] = "R-100";
        value["TargetTemp"] = 250.5;

        Assert.Equal("R-100", value["RecipeId"]);
        Assert.Equal(250.5, value["TargetTemp"]);
    }

    [Fact]
    public void Indexer_ByIndex_ReturnsAssignedValue()
    {
        var value = new StructureValue(["A", "B"]);
        value[0] = 1;
        value[1] = 2;

        Assert.Equal(1, value[0]);
        Assert.Equal(2, value[1]);
    }

    [Fact]
    public void Indexer_UnknownName_ThrowsKeyNotFound()
    {
        var value = new StructureValue(["A"]);

        Assert.Throws<KeyNotFoundException>(() => value["Z"]);
    }

    [Fact]
    public void TryGetValue_ExistingName_ReturnsTrueAndValue()
    {
        var value = new StructureValue(["A"]);
        value["A"] = 42;

        Assert.True(value.TryGetValue("A", out var result));
        Assert.Equal(42, result);
    }

    [Fact]
    public void TryGetValue_UnknownName_ReturnsFalse()
    {
        var value = new StructureValue(["A"]);

        Assert.False(value.TryGetValue("Z", out var result));
        Assert.Null(result);
    }

    [Fact]
    public void IndexOf_KnownName_ReturnsDeclarationOrder()
    {
        var value = new StructureValue(["First", "Second", "Third"]);

        Assert.Equal(1, value.IndexOf("Second"));
    }

    [Fact]
    public void Ctor_DuplicateNames_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new StructureValue(["A", "A"]));
    }

    [Fact]
    public void Ctor_EmptyName_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new StructureValue(["A", ""]));
    }

    [Fact]
    public void FieldNames_PreservesDeclarationOrder()
    {
        string[] expected = ["Z", "A", "M"];
        var value = new StructureValue(expected);

        Assert.Equal(expected, value.FieldNames);
        Assert.Equal(3, value.Count);
    }

    [Fact]
    public void Equals_SameNamesAndValues_ReturnsTrue()
    {
        var left = new StructureValue(["Id", "Temp"]);
        var right = new StructureValue(["Id", "Temp"]);
        left["Id"] = 7u;
        left["Temp"] = 36.6;
        right["Id"] = 7u;
        right["Temp"] = 36.6;

        Assert.True(left.Equals(right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
    }

    [Fact]
    public void Equals_DifferentValue_ReturnsFalse()
    {
        var left = new StructureValue(["Id"]);
        var right = new StructureValue(["Id"]);
        left["Id"] = 7u;
        right["Id"] = 8u;

        Assert.False(left.Equals(right));
    }

    [Fact]
    public void Equals_DifferentFieldNames_ReturnsFalse()
    {
        var left = new StructureValue(["Id"]);
        var right = new StructureValue(["AlarmId"]);
        left["Id"] = 7u;
        right["AlarmId"] = 7u;

        Assert.False(left.Equals(right));
    }

    [Fact]
    public void Equals_ArrayValues_ComparesElementWise()
    {
        var left = new StructureValue(["Zones"]);
        var right = new StructureValue(["Zones"]);
        left["Zones"] = new double[] { 1.0, 2.0, 3.0 };
        right["Zones"] = new double[] { 1.0, 2.0, 3.0 };

        Assert.True(left.Equals(right));
    }

    [Fact]
    public void Equals_NestedStructureValue_ComparesRecursively()
    {
        var left = new StructureValue(["Limits"]);
        var right = new StructureValue(["Limits"]);
        left["Limits"] = CreateLimits(0.0, 100.0);
        right["Limits"] = CreateLimits(0.0, 100.0);

        Assert.True(left.Equals(right));
    }

    [Fact]
    public void GetEnumerator_YieldsNameAndValueInOrder()
    {
        var value = new StructureValue(["A", "B"]);
        value["A"] = 1;
        value["B"] = 2;

        var pairs = value.ToList();

        Assert.Equal(2, pairs.Count);
        Assert.Equal("A", pairs[0].Key);
        Assert.Equal(1, pairs[0].Value);
        Assert.Equal("B", pairs[1].Key);
        Assert.Equal(2, pairs[1].Value);
    }

    private static StructureValue CreateLimits(double low, double high)
    {
        var limits = new StructureValue(["Low", "High"]);
        limits["Low"] = low;
        limits["High"] = high;
        return limits;
    }
}
