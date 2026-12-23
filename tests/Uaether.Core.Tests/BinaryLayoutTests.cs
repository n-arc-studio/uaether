namespace Uaether.Core.Tests;

/// <summary>
/// バイト列 ⇄ <see cref="StructureValue"/> 変換エンジン（→ DESIGN.md §4.5.4 / Issue #42）。
/// </summary>
public sealed class BinaryLayoutTests
{
    private const uint TestUInt32 = 0x12345678;

    [Fact]
    public void Decode_MultiFieldLittleEndian_ReturnsValues()
    {
        var layout = CreateMixedLayout(ByteOrder.LittleEndian);
        byte[] bytes =
        [
            0x01,
            0x78, 0x56, 0x34, 0x12,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xF0, 0x3F,
        ];

        var result = layout.Decode(bytes);

        Assert.True(result.IsSuccessful);
        var value = Assert.IsType<StructureValue>(result.Value);
        Assert.Equal(true, value["Flag"]);
        Assert.Equal(TestUInt32, value["Counter"]);
        Assert.Equal(1.0, value["Value"]);
    }

    [Fact]
    public void Decode_MultiFieldBigEndian_ReturnsValues()
    {
        var layout = CreateMixedLayout(ByteOrder.BigEndian);
        byte[] bytes =
        [
            0x01,
            0x12, 0x34, 0x56, 0x78,
            0x3F, 0xF0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        ];

        var result = layout.Decode(bytes);

        Assert.True(result.IsSuccessful);
        var value = Assert.IsType<StructureValue>(result.Value);
        Assert.Equal(true, value["Flag"]);
        Assert.Equal(TestUInt32, value["Counter"]);
        Assert.Equal(1.0, value["Value"]);
    }

    [Fact]
    public void RoundTrip_MultiField_AllByteOrders_Succeeds()
    {
        foreach (var order in Enum.GetValues<ByteOrder>())
        {
            var layout = CreateMixedLayout(order);
            var source = CreateMixedValue(true, TestUInt32, -273.15);
            byte[] buffer = new byte[layout.SizeOf];

            var written = layout.Encode(source, buffer);
            var result = layout.Decode(buffer);

            Assert.Equal(layout.SizeOf, written);
            Assert.True(result.IsSuccessful, $"{order}: {result.Error}");
            Assert.Equal(source, result.Value);
        }
    }

    [Theory]
    [InlineData(ByteOrder.LittleEndian, 0x78, 0x56, 0x34, 0x12)]
    [InlineData(ByteOrder.BigEndian, 0x12, 0x34, 0x56, 0x78)]
    [InlineData(ByteOrder.LittleEndianWordSwapped, 0x34, 0x12, 0x78, 0x56)]
    [InlineData(ByteOrder.BigEndianWordSwapped, 0x56, 0x78, 0x12, 0x34)]
    public void Encode_UInt32_AllByteOrders_WritesExpectedBytes(ByteOrder order, byte b0, byte b1, byte b2, byte b3)
    {
        var layout = CreateUInt32Layout(order);
        byte[] buffer = new byte[4];
        var value = CreateUInt32Value(TestUInt32);

        layout.Encode(value, buffer);

        Assert.Equal([b0, b1, b2, b3], buffer);
    }

    [Theory]
    [InlineData(ByteOrder.LittleEndian, 0x78, 0x56, 0x34, 0x12)]
    [InlineData(ByteOrder.BigEndian, 0x12, 0x34, 0x56, 0x78)]
    [InlineData(ByteOrder.LittleEndianWordSwapped, 0x34, 0x12, 0x78, 0x56)]
    [InlineData(ByteOrder.BigEndianWordSwapped, 0x56, 0x78, 0x12, 0x34)]
    public void Decode_UInt32_AllByteOrders_ReturnsValue(ByteOrder order, byte b0, byte b1, byte b2, byte b3)
    {
        var layout = CreateUInt32Layout(order);
        byte[] bytes = [b0, b1, b2, b3];

        var result = layout.Decode(bytes);

        Assert.True(result.IsSuccessful);
        Assert.Equal(TestUInt32, Assert.IsType<StructureValue>(result.Value)["Counter"]);
    }

    [Fact]
    public void SizeOf_PackingNone_FieldsAreContiguous()
    {
        var layout = CreateByteInt32Layout(LayoutPacking.None);

        Assert.Equal(5, layout.SizeOf);
    }

    [Fact]
    public void SizeOf_PackingNatural_PadsToAlignment()
    {
        var layout = CreateByteInt32Layout(LayoutPacking.Natural);

        // Byte(1) + padding(3) + Int32(4) = 8
        Assert.Equal(8, layout.SizeOf);
    }

    [Fact]
    public void Decode_PackingNatural_SkipsPaddingBytes()
    {
        var layout = CreateByteInt32Layout(LayoutPacking.Natural);
        // Int32 256 を既定のリトルエンディアンで並べたバイト列
        byte[] bytes = [0x2A, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00];

        var result = layout.Decode(bytes);

        Assert.True(result.IsSuccessful);
        var value = Assert.IsType<StructureValue>(result.Value);
        Assert.Equal((byte)42, value["Status"]);
        Assert.Equal(256, value["Count"]);
    }

    [Fact]
    public void RoundTrip_Float_ReturnsValue()
    {
        var layout = CreateSingleFieldLayout(LayoutFieldType.Float);
        var source = CreateSingleValue("Value", 25.5f);
        byte[] buffer = new byte[layout.SizeOf];

        layout.Encode(source, buffer);
        var result = layout.Decode(buffer);

        Assert.True(result.IsSuccessful);
        Assert.Equal(25.5f, Assert.IsType<StructureValue>(result.Value)["Value"]);
    }

    [Fact]
    public void RoundTrip_DateTime_UsesUaEpochTicks()
    {
        var layout = CreateSingleFieldLayout(LayoutFieldType.DateTime);
        var instant = new DateTime(2026, 12, 24, 9, 30, 0, DateTimeKind.Utc);
        var source = CreateSingleValue("Value", instant);
        byte[] buffer = new byte[layout.SizeOf];

        layout.Encode(source, buffer);
        var uaTicks = BitConverter.ToInt64(buffer, 0);
        var result = layout.Decode(buffer);

        Assert.True(result.IsSuccessful);
        Assert.Equal(instant.Ticks - BinaryLayout.UaEpoch.Ticks, uaTicks);
        Assert.Equal(instant, Assert.IsType<StructureValue>(result.Value)["Value"]);
    }

    [Fact]
    public void Decode_DateTimeNegativeTicks_ReturnsFailure()
    {
        var layout = CreateSingleFieldLayout(LayoutFieldType.DateTime);
        byte[] bytes = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        var result = layout.Decode(bytes);

        Assert.False(result.IsSuccessful);
        Assert.Contains("DateTime", result.Error);
    }

    [Fact]
    public void Encode_DateTimeBeforeUaEpoch_ThrowsArgumentException()
    {
        var layout = CreateSingleFieldLayout(LayoutFieldType.DateTime);
        var source = CreateSingleValue("Timestamp", new DateTime(1600, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        byte[] buffer = new byte[layout.SizeOf];

        Assert.Throws<ArgumentException>(() => layout.Encode(source, buffer));
    }

    [Fact]
    public void RoundTrip_String_PadsWithNulAndTrimsOnDecode()
    {
        var layout = BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "StringTest",
            Fields = [new LayoutFieldDefinition { Name = "Name", FieldType = LayoutFieldType.String, FixedLength = 8 }],
        });
        byte[] expected = [0x61, 0x62, 0x63, 0x00, 0x00, 0x00, 0x00, 0x00];
        var source = CreateSingleValue("Name", "abc");
        byte[] buffer = new byte[layout.SizeOf];

        layout.Encode(source, buffer);
        var result = layout.Decode(buffer);

        Assert.Equal(expected, buffer);
        Assert.True(result.IsSuccessful);
        Assert.Equal("abc", Assert.IsType<StructureValue>(result.Value)["Name"]);
    }

    [Fact]
    public void Encode_StringExceedingFixedLength_ThrowsArgumentException()
    {
        var layout = BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "StringTest",
            Fields = [new LayoutFieldDefinition { Name = "Name", FieldType = LayoutFieldType.String, FixedLength = 4 }],
        });
        var source = CreateSingleValue("Name", "abcdefgh");
        byte[] buffer = new byte[layout.SizeOf];

        Assert.Throws<ArgumentException>(() => layout.Encode(source, buffer));
    }

    [Fact]
    public void RoundTrip_ByteString_PadsWithZero()
    {
        var layout = BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "ByteStringTest",
            Fields = [new LayoutFieldDefinition { Name = "Payload", FieldType = LayoutFieldType.ByteString, FixedLength = 4 }],
        });
        byte[] payload = [1, 2, 3];
        byte[] expected = [1, 2, 3, 0];
        var source = CreateSingleValue("Payload", payload);
        byte[] buffer = new byte[layout.SizeOf];

        layout.Encode(source, buffer);
        var result = layout.Decode(buffer);

        Assert.Equal(expected, buffer);
        Assert.True(result.IsSuccessful);
        Assert.Equal(expected, Assert.IsType<StructureValue>(result.Value)["Payload"]);
    }

    [Fact]
    public void Decode_BufferShorterThanSizeOf_ReturnsFailure()
    {
        var layout = CreateMixedLayout(ByteOrder.LittleEndian);
        byte[] bytes = [0x01, 0x02, 0x03];

        var result = layout.Decode(bytes);

        Assert.False(result.IsSuccessful);
        Assert.Contains("バッファ不足", result.Error);
    }

    [Fact]
    public void Decode_NegativeOffset_ReturnsFailure()
    {
        var layout = CreateUInt32Layout(ByteOrder.LittleEndian);
        byte[] bytes = [0x78, 0x56, 0x34, 0x12];

        var result = layout.Decode(bytes, -1);

        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public void Decode_OffsetIntoLargerBuffer_ReturnsValues()
    {
        var layout = CreateUInt32Layout(ByteOrder.BigEndian);
        byte[] bytes = [0xAA, 0xBB, 0x12, 0x34, 0x56, 0x78, 0xCC];

        var result = layout.Decode(bytes, 2);

        Assert.True(result.IsSuccessful);
        Assert.Equal(TestUInt32, Assert.IsType<StructureValue>(result.Value)["Counter"]);
    }

    [Fact]
    public void Encode_DestinationShorterThanSizeOf_ThrowsArgumentException()
    {
        var layout = CreateMixedLayout(ByteOrder.LittleEndian);
        var source = CreateMixedValue(true, TestUInt32, 1.0);
        byte[] buffer = new byte[layout.SizeOf - 1];

        Assert.Throws<ArgumentException>(() => layout.Encode(source, buffer));
    }

    [Fact]
    public void Encode_NullValue_ThrowsArgumentNullException()
    {
        var layout = CreateUInt32Layout(ByteOrder.LittleEndian);
        byte[] buffer = new byte[layout.SizeOf];

        Assert.Throws<ArgumentNullException>(() => layout.Encode(null, buffer));
    }

    [Fact]
    public void Encode_NonStructureValue_ThrowsArgumentException()
    {
        var layout = CreateUInt32Layout(ByteOrder.LittleEndian);
        byte[] buffer = new byte[layout.SizeOf];

        Assert.Throws<ArgumentException>(() => layout.Encode("not a structure", buffer));
    }

    [Fact]
    public void Encode_FieldCountMismatch_ThrowsArgumentException()
    {
        var layout = CreateUInt32Layout(ByteOrder.LittleEndian);
        var wrong = new StructureValue(["Counter", "Extra"]);
        byte[] buffer = new byte[layout.SizeOf];

        Assert.Throws<ArgumentException>(() => layout.Encode(wrong, buffer));
    }

    [Fact]
    public void Create_NoFields_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => BinaryLayout.Create(new StructureLayoutDefinition { Name = "Empty" }));
    }

    [Fact]
    public void Create_DuplicateFieldNames_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "Dup",
            Fields =
            [
                new LayoutFieldDefinition { Name = "A", FieldType = LayoutFieldType.Byte },
                new LayoutFieldDefinition { Name = "A", FieldType = LayoutFieldType.Byte },
            ],
        }));
    }

    [Fact]
    public void Create_StringWithoutFixedLength_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "NoLength",
            Fields = [new LayoutFieldDefinition { Name = "S", FieldType = LayoutFieldType.String }],
        }));
    }

    [Fact]
    public void Create_ScalarWithFixedLength_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "BadLength",
            Fields = [new LayoutFieldDefinition { Name = "N", FieldType = LayoutFieldType.Int32, FixedLength = 4 }],
        }));
    }

    private static BinaryLayout CreateMixedLayout(ByteOrder byteOrder) =>
        BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "Mixed",
            ByteOrder = byteOrder,
            Fields =
            [
                new LayoutFieldDefinition { Name = "Flag", FieldType = LayoutFieldType.Boolean },
                new LayoutFieldDefinition { Name = "Counter", FieldType = LayoutFieldType.UInt32 },
                new LayoutFieldDefinition { Name = "Value", FieldType = LayoutFieldType.Double },
            ],
        });

    private static BinaryLayout CreateUInt32Layout(ByteOrder byteOrder) =>
        BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "UInt32Only",
            ByteOrder = byteOrder,
            Fields = [new LayoutFieldDefinition { Name = "Counter", FieldType = LayoutFieldType.UInt32 }],
        });

    private static BinaryLayout CreateSingleFieldLayout(LayoutFieldType fieldType) =>
        BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "Single",
            Fields = [new LayoutFieldDefinition { Name = "Value", FieldType = fieldType }],
        });

    private static BinaryLayout CreateByteInt32Layout(LayoutPacking packing) =>
        BinaryLayout.Create(new StructureLayoutDefinition
        {
            Name = "ByteInt32",
            Packing = packing,
            Fields =
            [
                new LayoutFieldDefinition { Name = "Status", FieldType = LayoutFieldType.Byte },
                new LayoutFieldDefinition { Name = "Count", FieldType = LayoutFieldType.Int32 },
            ],
        });

    private static StructureValue CreateMixedValue(bool flag, uint counter, double value)
    {
        var structure = new StructureValue(["Flag", "Counter", "Value"]);
        structure["Flag"] = flag;
        structure["Counter"] = counter;
        structure["Value"] = value;
        return structure;
    }

    private static StructureValue CreateUInt32Value(uint counter)
    {
        var structure = new StructureValue(["Counter"]);
        structure["Counter"] = counter;
        return structure;
    }

    private static StructureValue CreateSingleValue(string name, object? value)
    {
        var structure = new StructureValue([name]);
        structure[name] = value;
        return structure;
    }
}
