using Uaether.Drivers.Modbus;

namespace Uaether.Drivers.Tests;

/// <summary>
/// Modbus アドレス表記の解析（→ DESIGN.md §7.4）。
/// </summary>
public sealed class ModbusAddressTests
{
    [Theory]
    [InlineData("40001", ModbusArea.HoldingRegister, (ushort)0)]
    [InlineData("40100", ModbusArea.HoldingRegister, (ushort)99)]
    [InlineData("HR40001", ModbusArea.HoldingRegister, (ushort)0)]
    [InlineData("30010", ModbusArea.InputRegister, (ushort)9)]
    [InlineData("IR30010", ModbusArea.InputRegister, (ushort)9)]
    [InlineData("00100", ModbusArea.Coil, (ushort)99)]
    [InlineData("Coil100", ModbusArea.Coil, (ushort)99)]
    [InlineData("10005", ModbusArea.DiscreteInput, (ushort)4)]
    public void TryParse_Valid_ReturnsAreaAndZeroBasedRegister(string text, ModbusArea expectedArea, ushort expectedRegister)
    {
        Assert.True(ModbusAddress.TryParse(text, out var address));
        Assert.Equal(expectedArea, address.Area);
        Assert.Equal(expectedRegister, address.Register);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABC")]
    [InlineData("HR0")]
    [InlineData("ns=1;s=x")]
    public void TryParse_Invalid_ReturnsFalse(string? text)
    {
        Assert.False(ModbusAddress.TryParse(text, out _));
    }

    [Theory]
    [InlineData("40001", true)]
    [InlineData("Coil100", true)]
    [InlineData("30010", false)]
    [InlineData("10005", false)]
    public void IsWritable_OnlyCoilAndHolding(string text, bool expected)
    {
        Assert.True(ModbusAddress.TryParse(text, out var address));
        Assert.Equal(expected, address.IsWritable);
    }
}
