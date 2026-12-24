using Uaether.Core;

namespace Uaether.Core.Tests;

/// <summary>
/// <see cref="NodeId"/> の単体テスト（→ Issue #15）。
/// </summary>
public sealed class NodeIdTests
{
    [Fact]
    public void Parse_NumericWithNamespace_RoundTrips()
    {
        var nodeId = NodeId.Parse("ns=1;i=1001");

        Assert.Equal(NodeIdType.Numeric, nodeId.IdType);
        Assert.Equal(1u, nodeId.NamespaceIndex);
        Assert.Equal(1001u, nodeId.NumericId);
        Assert.Equal("ns=1;i=1001", nodeId.ToString());
    }

    [Fact]
    public void Parse_NumericWithoutNamespace_DefaultsToZero()
    {
        var nodeId = NodeId.Parse("i=2255");

        Assert.Equal(0u, nodeId.NamespaceIndex);
        Assert.Equal(2255u, nodeId.NumericId);
        Assert.Equal("i=2255", nodeId.ToString());
    }

    [Fact]
    public void Parse_StringId_RoundTrips()
    {
        var nodeId = NodeId.Parse("ns=2;s=Line1.Temp");

        Assert.Equal(NodeIdType.String, nodeId.IdType);
        Assert.Equal(2u, nodeId.NamespaceIndex);
        Assert.Equal("Line1.Temp", nodeId.StringId);
        Assert.Equal("ns=2;s=Line1.Temp", nodeId.ToString());
    }

    [Fact]
    public void Parse_GuidId_RoundTrips()
    {
        var guid = Guid.NewGuid();
        var nodeId = NodeId.Parse($"ns=1;g={guid:D}");

        Assert.Equal(NodeIdType.Guid, nodeId.IdType);
        Assert.Equal(guid, nodeId.GuidId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1001")]
    [InlineData("ns=1")]
    [InlineData("ns=x;i=1")]
    [InlineData("ns=1;x=1")]
    [InlineData("i=")]
    public void TryParse_Invalid_ReturnsFalse(string text)
    {
        Assert.False(NodeId.TryParse(text, out _));
    }

    [Fact]
    public void Parse_Invalid_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => NodeId.Parse("not-a-node-id"));
    }

    [Fact]
    public void Equality_SameIdTypeAndValue_AreEqual()
    {
        var a = new NodeId(5000, 1);
        var b = new NodeId(5000, 1);

        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equality_DifferentNamespace_AreNotEqual()
    {
        Assert.False(new NodeId(5000, 1) == new NodeId(5000, 2));
    }
}

/// <summary>
/// <see cref="StatusCode"/> の単体テスト（→ Issue #15 / UA Part 6 7.1.4）。
/// </summary>
public sealed class StatusCodeTests
{
    [Fact]
    public void Good_IsGoodAndUsable()
    {
        Assert.True(StatusCode.Good.IsGood);
        Assert.True(StatusCode.Good.IsUsable);
        Assert.Equal(0, StatusCode.Good.Code);
    }

    [Fact]
    public void BadTimeout_HasExpectedBitLayout()
    {
        // Bad = severity 0b10 << 30 | code 10 << 16
        Assert.Equal(unchecked((int)0x800A0000), StatusCode.BadTimeout.ToRawValue());
        Assert.True(StatusCode.BadTimeout.IsBadSeverity);
        Assert.False(StatusCode.BadTimeout.IsUsable);
        Assert.Equal(10, StatusCode.BadTimeout.Code);
        Assert.Equal(0, StatusCode.BadTimeout.SubCode);
    }

    [Fact]
    public void Constructor_SubCodeIsEncodedInLowBits()
    {
        var code = StatusCode.Bad(52, 0x1234);

        Assert.Equal(52, code.Code);
        Assert.Equal(0x1234, code.SubCode);
    }

    [Fact]
    public void Constructor_CodeOutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new StatusCode(StatusCodeSeverity.Bad, 0x2000));
        Assert.Throws<ArgumentOutOfRangeException>(() => new StatusCode(StatusCodeSeverity.Bad, 0, 0x1_0000));
    }

    [Fact]
    public void Worst_PicksBadOverUncertainOverGood()
    {
        Assert.Equal(StatusCode.BadTimeout, StatusCode.Worst(StatusCode.BadTimeout, StatusCode.UncertainInitialValue));
        Assert.Equal(StatusCode.UncertainInitialValue, StatusCode.Worst(StatusCode.UncertainInitialValue, StatusCode.Good));
        Assert.Equal(StatusCode.BadNodeIdUnknown, StatusCode.Worst(StatusCode.Good, StatusCode.BadNodeIdUnknown));
    }

    [Fact]
    public void Worst_SameSeverity_PicksLargerCode()
    {
        Assert.Equal(StatusCode.BadNodeIdUnknown, StatusCode.Worst(StatusCode.BadTimeout, StatusCode.BadNodeIdUnknown));
    }

    [Fact]
    public void WorstOf_Empty_ReturnsGood() =>
        Assert.Equal(StatusCode.Good, StatusCode.WorstOf());

    [Fact]
    public void WorstOf_Seqence_ReturnsWorst() =>
        Assert.Equal(StatusCode.BadNotWritable, StatusCode.WorstOf(StatusCode.Good, StatusCode.UncertainLastUsableValue, StatusCode.BadNotWritable));
}

/// <summary>
/// <see cref="DataValue"/> の単体テスト（→ Issue #15 / DESIGN.md §6.1）。
/// </summary>
public sealed class DataValueTests
{
    [Fact]
    public void Good_Factory_SetsGoodStatus()
    {
        var value = DataValue.Good(42.0);

        Assert.Equal(42.0, value.Value);
        Assert.True(value.StatusCode.IsGood);
    }

    [Fact]
    public void WithStatusCode_PreservesValueAndTimestamps()
    {
        var source = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var original = new DataValue(1.0, StatusCode.Good, source);
        var updated = original.WithStatusCode(StatusCode.BadNoCommunication);

        Assert.Equal(1.0, updated.Value);
        Assert.Equal(StatusCode.BadNoCommunication, updated.StatusCode);
        Assert.Equal(source, updated.SourceTimestamp);
        Assert.Equal(source, updated.ServerTimestamp);
    }

    [Fact]
    public void WithValue_PreservesStatusAndTimestamps()
    {
        var original = new DataValue(1.0, StatusCode.UncertainInitialValue);
        var updated = original.WithValue(2.0);

        Assert.Equal(2.0, updated.Value);
        Assert.Equal(StatusCode.UncertainInitialValue, updated.StatusCode);
    }

    [Fact]
    public void Equality_SameFields_AreEqual()
    {
        var ts = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        var a = new DataValue(1.0, StatusCode.Good, ts);
        var b = new DataValue(1.0, StatusCode.Good, ts);

        Assert.True(a.Equals(b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equality_DifferentStatus_AreNotEqual()
    {
        var ts = new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
        Assert.False(new DataValue(1.0, StatusCode.Good, ts).Equals(new DataValue(1.0, StatusCode.BadTimeout, ts)));
    }
}

/// <summary>
/// <see cref="QualifiedName"/> の単体テスト（→ Issue #15 / UA Part 3 8.3）。
/// </summary>
public sealed class QualifiedNameTests
{
    [Fact]
    public void Parse_WithNamespace_RoundTrips()
    {
        var name = QualifiedName.Parse("1:Line01");

        Assert.Equal(1u, name.NamespaceIndex);
        Assert.Equal("Line01", name.Name);
        Assert.Equal("1:Line01", name.ToString());
    }

    [Fact]
    public void Parse_WithoutNamespace_DefaultsToZero()
    {
        var name = QualifiedName.Parse("Temp");

        Assert.Equal(0u, name.NamespaceIndex);
        Assert.Equal("Temp", name.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1:")]
    [InlineData("x:Name")]
    public void TryParse_Invalid_ReturnsFalse(string text)
    {
        Assert.False(QualifiedName.TryParse(text, out _));
    }

    [Fact]
    public void Constructor_EmptyName_Throws()
    {
        Assert.Throws<ArgumentException>(() => new QualifiedName(""));
    }

    [Fact]
    public void CompareTo_NamespaceThenName()
    {
        Assert.True(QualifiedName.Parse("1:A") < QualifiedName.Parse("2:A"));
        Assert.True(QualifiedName.Parse("1:A") < QualifiedName.Parse("1:B"));
    }
}
