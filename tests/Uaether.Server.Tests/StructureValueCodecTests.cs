using Uaether.AddressSpace;
using Uaether.Core;

namespace Uaether.Server.Tests;

/// <summary>
/// 単一ノードモード A の構造体値Codec（→ DESIGN.md §4.5.3 A / §4.5.4 / Issue #45）。
/// ドライバ ⇄ Server が共有するCodecを通じた構造体値の読み（デコード）/ 書き（エンコード）を、
/// エンディアン違いを含めて検証する。UA クライアント側の独自構造体エンコーディングは Issue #4 の範囲。
/// </summary>
public sealed class StructureValueCodecTests
{
    // MotorStatus { Speed: Int32 = 0x12345678, Torque: Float = 2.0f, Running: Boolean = true } の
    // デバイス側バイト列（Int32 正規形 A B C D = 12 34 56 78、Float 2.0f のビット = 40 00 00 00）。
    private static byte[] MotorStatusBytes(string byteOrder) => byteOrder switch
    {
        "BigEndian" => [0x12, 0x34, 0x56, 0x78, 0x40, 0x00, 0x00, 0x00, 0x01],
        "LittleEndian" => [0x78, 0x56, 0x34, 0x12, 0x00, 0x00, 0x00, 0x40, 0x01],
        "LittleEndianWordSwapped" => [0x34, 0x12, 0x78, 0x56, 0x00, 0x40, 0x00, 0x00, 0x01],
        "BigEndianWordSwapped" => [0x56, 0x78, 0x12, 0x34, 0x00, 0x00, 0x40, 0x00, 0x01],
        // 三菱 MC の Mixed は LittleEndianWordSwapped 相当（→ §4.5.4）。
        "Mixed" => [0x34, 0x12, 0x78, 0x56, 0x00, 0x40, 0x00, 0x00, 0x01],
        _ => throw new ArgumentException($"不明な ByteOrder: {byteOrder}", nameof(byteOrder)),
    };

    private static AddressSpaceModel BuildModel()
    {
        var model = new AddressSpaceModel();
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "MotorStatus",
            Fields =
            [
                new StructureFieldDeclaration("Speed", "Int32"),
                new StructureFieldDeclaration("Torque", "Float"),
                new StructureFieldDeclaration("Running", "Boolean"),
            ],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "LimitType",
            Fields =
            [
                new StructureFieldDeclaration("Low", "Double"),
                new StructureFieldDeclaration("High", "Double"),
            ],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "PumpStatus",
            Fields =
            [
                new StructureFieldDeclaration("Limits", "LimitType"),
                new StructureFieldDeclaration("Active", "Boolean"),
            ],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "SampleSet",
            Fields = [new StructureFieldDeclaration("Values", "Int32", ValueRank: 1, ArrayDimensions: [2])],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "AlarmEntryType",
            Fields = [new StructureFieldDeclaration("AlarmId", "UInt32")],
        });
        model.AddStructureType(new StructureTypeDeclaration
        {
            Name = "AlarmListType",
            BaseType = "AlarmEntryType",
            ValueRank = 1,
            ArrayDimensions = [4],
        });
        return model;
    }

    private static StructureValueCodec CreateCodec(string? byteOrder)
    {
        var codec = StructureValueCodec.TryCreate(BuildModel(), "MotorStatus", byteOrder, packing: null);
        Assert.NotNull(codec);
        return codec;
    }

    private static StructureValue NewMotorStatus()
    {
        var value = new StructureValue(["Speed", "Torque", "Running"]);
        value["Speed"] = 0x12345678;
        value["Torque"] = 2.0f;
        value["Running"] = true;
        return value;
    }

    private static void AssertMotorStatus(StructureValue actual)
    {
        Assert.Equal(0x12345678, actual["Speed"]);
        Assert.Equal(2.0f, actual["Torque"]);
        Assert.True(actual["Running"] is true);
    }

    [Theory]
    [InlineData("BigEndian")]
    [InlineData("LittleEndian")]
    [InlineData("LittleEndianWordSwapped")]
    [InlineData("BigEndianWordSwapped")]
    [InlineData("Mixed")]
    public void Decode_DifferentByteOrders_ReturnsSameStructureValue(string byteOrder)
    {
        var codec = CreateCodec(byteOrder);

        var result = codec.Decode(DataValue.Good(MotorStatusBytes(byteOrder)));

        Assert.True(result.StatusCode.IsGood);
        AssertMotorStatus(Assert.IsType<StructureValue>(result.Value));
    }

    [Theory]
    [InlineData("BigEndian")]
    [InlineData("LittleEndian")]
    [InlineData("LittleEndianWordSwapped")]
    [InlineData("BigEndianWordSwapped")]
    [InlineData("Mixed")]
    public void Encode_DifferentByteOrders_WritesExpectedDeviceBytes(string byteOrder)
    {
        var codec = CreateCodec(byteOrder);

        Assert.Equal(MotorStatusBytes(byteOrder), codec.Encode(NewMotorStatus()));
    }

    [Theory]
    [InlineData("BigEndian")]
    [InlineData("LittleEndian")]
    [InlineData("LittleEndianWordSwapped")]
    [InlineData("BigEndianWordSwapped")]
    public void EncodeThenDecode_RoundTrip_PreservesValues(string byteOrder)
    {
        var codec = CreateCodec(byteOrder);

        var bytes = codec.Encode(NewMotorStatus());
        var result = codec.Decode(DataValue.Good(bytes));

        Assert.True(result.StatusCode.IsGood);
        Assert.Equal(NewMotorStatus(), Assert.IsType<StructureValue>(result.Value));
    }

    [Fact]
    public void Decode_ByteOrderUnspecified_DefaultsToLittleEndian()
    {
        var codec = CreateCodec(byteOrder: null);

        AssertMotorStatus(Assert.IsType<StructureValue>(codec.Decode(DataValue.Good(MotorStatusBytes("LittleEndian"))).Value));
    }

    [Fact]
    public void Decode_NestedStructure_ReturnsNestedStructureValue()
    {
        var codec = StructureValueCodec.TryCreate(BuildModel(), "PumpStatus", "BigEndian", null);
        Assert.NotNull(codec);
        Assert.Equal(17, codec.SizeOf);

        var limits = new StructureValue(["Low", "High"]);
        limits["Low"] = 1.0;
        limits["High"] = 2.0;
        var value = new StructureValue(["Limits", "Active"]);
        value["Limits"] = limits;
        value["Active"] = true;

        var bytes = codec.Encode(value);
        var decoded = Assert.IsType<StructureValue>(codec.Decode(DataValue.Good(bytes)).Value);

        var decodedLimits = Assert.IsType<StructureValue>(decoded["Limits"]);
        Assert.Equal(1.0, decodedLimits["Low"]);
        Assert.Equal(2.0, decodedLimits["High"]);
        Assert.True(decoded["Active"] is true);
    }

    private static readonly object[] SampleValues = [1, 2];

    [Fact]
    public void Decode_FixedArrayField_ReturnsElementArray()
    {
        var codec = StructureValueCodec.TryCreate(BuildModel(), "SampleSet", "BigEndian", null);
        Assert.NotNull(codec);

        var value = new StructureValue(["Values"]);
        value["Values"] = SampleValues;

        var bytes = codec.Encode(value);
        Assert.Equal(8, bytes.Length);
        var decoded = Assert.IsType<StructureValue>(codec.Decode(DataValue.Good(bytes)).Value);

        // デコード結果の配列は要素型に関係なく object[]（→ §4.5 StructureValue）。
        Assert.Equal(SampleValues, Assert.IsType<object[]>(decoded["Values"]));
    }

    [Fact]
    public void Decode_TooFewBytes_ReturnsBadDecodingError()
    {
        var codec = CreateCodec("LittleEndian");

        var result = codec.Decode(DataValue.Good(new byte[4]));

        Assert.Equal(StatusCode.BadDecodingError, result.StatusCode);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Decode_BadDriverStatus_PassesThroughWithoutDecoding()
    {
        var codec = CreateCodec("LittleEndian");

        var result = codec.Decode(DataValue.Bad(new byte[4], StatusCode.BadCommunicationError));

        Assert.Equal(StatusCode.BadCommunicationError, result.StatusCode);
    }

    [Fact]
    public void Decode_NonByteArray_ReturnsBadTypeMismatch()
    {
        var codec = CreateCodec("LittleEndian");

        var result = codec.Decode(DataValue.Good(42));

        Assert.Equal(StatusCode.BadTypeMismatch, result.StatusCode);
    }

    [Fact]
    public void Encode_FieldCountMismatch_ThrowsArgumentException()
    {
        var codec = CreateCodec("LittleEndian");
        var value = new StructureValue(["Speed", "Torque"]);
        value["Speed"] = 1;
        value["Torque"] = 2.0f;

        Assert.Throws<ArgumentException>(() => codec.Encode(value));
    }

    [Fact]
    public void TryCreate_ScalarDataType_ReturnsNull()
    {
        Assert.Null(StructureValueCodec.TryCreate(BuildModel(), "Double", null, null));
    }

    [Fact]
    public void TryCreate_MissingTypeName_ReturnsNull()
    {
        Assert.Null(StructureValueCodec.TryCreate(BuildModel(), null, null, null));
    }

    [Fact]
    public void TryCreate_NamespacePrefixedName_Resolves()
    {
        Assert.NotNull(StructureValueCodec.TryCreate(BuildModel(), "uaether:MotorStatus", null, null));
    }

    [Fact]
    public void TryCreate_InvalidByteOrder_ThrowsInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(
            () => StructureValueCodec.TryCreate(BuildModel(), "MotorStatus", "WeirdEndian", null));
    }

    [Fact]
    public void TryCreate_NamedArrayType_ThrowsInvalidOperationException()
    {
        // 具名配列型（CountAddress 解決が前提）はモード A の固定サイズ解決不可（→ §4.5.4）。
        Assert.Throws<InvalidOperationException>(
            () => StructureValueCodec.TryCreate(BuildModel(), "AlarmListType", null, null));
    }

    [Fact]
    public void BadDecodingError_MatchesOpcUaSdkStatusCode()
    {
        // uaether 独自コードを発明していないことの確認（→ §4.1）。
        Assert.Equal(Opc.Ua.StatusCodes.BadDecodingError, (uint)StatusCode.BadDecodingError.ToRawValue());
    }
}
