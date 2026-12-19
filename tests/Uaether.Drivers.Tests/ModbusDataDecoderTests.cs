using Uaether.Drivers.Modbus;

namespace Uaether.Drivers.Tests;

/// <summary>
/// Modbus レジスタ列 ⇄ 値 のエンコード/デコード（→ DESIGN.md §4.5.4）。
/// </summary>
public sealed class ModbusDataDecoderTests
{
    [Fact]
    public void Decode_Int16_NegativeValue_ReturnsSigned()
    {
        Assert.Equal((short)-1234, ModbusDataDecoder.Decode([0xFB2E], "Int16"));
    }

    [Fact]
    public void Decode_UInt16_ReturnsUnsigned()
    {
        Assert.Equal((ushort)60000, ModbusDataDecoder.Decode([60000], "UInt16"));
    }

    [Fact]
    public void Decode_Int32_BigEndian_ReturnsValue()
    {
        // 123456 = 0x0001E240 → BigEndian は [0x0001, 0xE240]
        Assert.Equal(123456, ModbusDataDecoder.Decode([0x0001, 0xE240], "Int32", "BigEndian"));
    }

    [Fact]
    public void Decode_Int32_LittleEndian_ReturnsValue()
    {
        Assert.Equal(123456, ModbusDataDecoder.Decode([0xE240, 0x0001], "Int32", "LittleEndian"));
    }

    [Fact]
    public void Decode_Float32_BigEndian_ReturnsValue()
    {
        var registers = ModbusDataDecoder.Encode(25.5f, "Float32", "BigEndian");
        Assert.Equal(25.5f, ModbusDataDecoder.Decode(registers, "Float32", "BigEndian"));
    }

    [Fact]
    public void Decode_Float64_RoundTrip_ReturnsValue()
    {
        const double value = -1234.5678;
        var registers = ModbusDataDecoder.Encode(value, "Float64", "BigEndian");
        Assert.Equal(4, registers.Length);
        Assert.Equal(value, ModbusDataDecoder.Decode(registers, "Float64", "BigEndian"));
    }

    [Fact]
    public void Decode_Bool_NonZeroRegister_ReturnsTrue()
    {
        Assert.Equal(true, ModbusDataDecoder.Decode([1], "Bool"));
        Assert.Equal(false, ModbusDataDecoder.Decode([0], "Bool"));
    }

    [Theory]
    [InlineData("Int16", 1)]
    [InlineData("UInt16", 1)]
    [InlineData("Bool", 1)]
    [InlineData("Int32", 2)]
    [InlineData("Float32", 2)]
    [InlineData("Int64", 4)]
    [InlineData("Float64", 4)]
    public void RegisterCount_KnownTypes_ReturnsExpected(string dataType, int expected)
    {
        Assert.Equal(expected, ModbusDataDecoder.RegisterCount(dataType));
    }

    [Fact]
    public void Decode_UnknownType_Throws()
    {
        Assert.Throws<NotSupportedException>(() => ModbusDataDecoder.Decode([1], "Weird"));
    }

    [Fact]
    public void Decode_TooFewRegisters_Throws()
    {
        Assert.Throws<NotSupportedException>(() => ModbusDataDecoder.Decode([1], "Int32"));
    }

    [Fact]
    public void EncodeDecode_Int32_BothEndiann_RoundTrips()
    {
        foreach (var order in new[] { "BigEndian", "LittleEndian" })
        {
            var registers = ModbusDataDecoder.Encode(-987654, "Int32", order);
            Assert.Equal(-987654, ModbusDataDecoder.Decode(registers, "Int32", order));
        }
    }
}
