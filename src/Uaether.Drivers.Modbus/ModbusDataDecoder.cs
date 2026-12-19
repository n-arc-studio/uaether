using System.Globalization;

namespace Uaether.Drivers.Modbus;

/// <summary>
/// Modbus レジスタ列 ⇄ 値 のエンコード/デコード（→ DESIGN.md §4.5.4）。
/// エンディアン・アライメントのバグを構造的に防ぐため 1 箇所に集約する。
/// </summary>
public static class ModbusDataDecoder
{
    /// <summary>
    /// 16bit レジスタ列を値へデコードする。
    /// </summary>
    /// <param name="registers">レジスタ列。</param>
    /// <param name="dataType">設備側のデータ型（<c>Int16</c> / <c>Float32</c> など）。</param>
    /// <param name="byteOrder">バイトオーダー（既定 <c>BigEndian</c>）。</param>
    /// <returns>デコード値。</returns>
    /// <exception cref="NotSupportedException">未知の型、またはレジスタ数不足。</exception>
    public static object Decode(ushort[] registers, string dataType, string? byteOrder = null)
    {
        ArgumentNullException.ThrowIfNull(registers);
        var littleEndian = IsLittleEndian(byteOrder);

        return dataType.Trim().ToLowerInvariant() switch
        {
            "int16" or "short" => unchecked((short)registers[0]),
            "uint16" or "ushort" or "word" => registers[0],
            "int32" or "int" => unchecked((int)DecodeUInt32(registers, littleEndian)),
            "uint32" or "uint" => DecodeUInt32(registers, littleEndian),
            "int64" or "long" => unchecked((long)DecodeUInt64(registers, littleEndian)),
            "uint64" or "ulong" => DecodeUInt64(registers, littleEndian),
            "float32" or "float" or "real" => BitConverter.Int32BitsToSingle(unchecked((int)DecodeUInt32(registers, littleEndian))),
            "float64" or "double" => BitConverter.Int64BitsToDouble(unchecked((long)DecodeUInt64(registers, littleEndian))),
            "bool" => registers[0] != 0,
            _ => throw new NotSupportedException($"Modbus: 未対応のデータ型 {dataType}"),
        };
    }

    /// <summary>
    /// 値を 16bit レジスタ列へエンコードする。
    /// </summary>
    /// <param name="value">値。</param>
    /// <param name="dataType">設備側のデータ型。</param>
    /// <param name="byteOrder">バイトオーダー（既定 <c>BigEndian</c>）。</param>
    /// <returns>レジスタ列。</returns>
    public static ushort[] Encode(object value, string dataType, string? byteOrder = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        var culture = CultureInfo.InvariantCulture;
        var littleEndian = IsLittleEndian(byteOrder);

        return dataType.Trim().ToLowerInvariant() switch
        {
            "int16" or "short" => [(ushort)(short)Convert.ToInt16(value, culture)],
            "uint16" or "ushort" or "word" => [Convert.ToUInt16(value, culture)],
            "int32" or "int" => EncodeUInt32(unchecked((uint)Convert.ToInt32(value, culture)), littleEndian),
            "uint32" or "uint" => EncodeUInt32(Convert.ToUInt32(value, culture), littleEndian),
            "int64" or "long" => EncodeUInt64(unchecked((ulong)Convert.ToInt64(value, culture)), littleEndian),
            "uint64" or "ulong" => EncodeUInt64(Convert.ToUInt64(value, culture), littleEndian),
            "float32" or "float" or "real" => EncodeUInt32(
                unchecked((uint)BitConverter.SingleToInt32Bits(Convert.ToSingle(value, culture))), littleEndian),
            "float64" or "double" => EncodeUInt64(
                unchecked((ulong)BitConverter.DoubleToInt64Bits(Convert.ToDouble(value, culture))), littleEndian),
            "bool" => [(ushort)(Convert.ToBoolean(value, culture) ? 1 : 0)],
            _ => throw new NotSupportedException($"Modbus: 未対応のデータ型 {dataType}"),
        };
    }

    /// <summary>データ型が消費するレジスタ数。</summary>
    /// <param name="dataType">データ型。</param>
    /// <returns>レジスタ数。</returns>
    public static int RegisterCount(string dataType) => dataType.Trim().ToLowerInvariant() switch
    {
        "int16" or "short" or "uint16" or "ushort" or "word" or "bool" => 1,
        "int32" or "int" or "uint32" or "uint" or "float32" or "float" or "real" => 2,
        "int64" or "long" or "uint64" or "ulong" or "float64" or "double" => 4,
        _ => throw new NotSupportedException($"Modbus: 未対応のデータ型 {dataType}"),
    };

    private static bool IsLittleEndian(string? byteOrder) =>
        byteOrder is not null && byteOrder.Trim().Equals("LittleEndian", StringComparison.OrdinalIgnoreCase);

    private static uint DecodeUInt32(ushort[] registers, bool littleEndian)
    {
        Require(registers, 2);
        return littleEndian
            ? (uint)registers[0] | ((uint)registers[1] << 16)
            : ((uint)registers[0] << 16) | registers[1];
    }

    private static ulong DecodeUInt64(ushort[] registers, bool littleEndian)
    {
        Require(registers, 4);
        return littleEndian
            ? (ulong)registers[0] | ((ulong)registers[1] << 16) | ((ulong)registers[2] << 32) | ((ulong)registers[3] << 48)
            : ((ulong)registers[0] << 48) | ((ulong)registers[1] << 32) | ((ulong)registers[2] << 16) | registers[3];
    }

    private static ushort[] EncodeUInt32(uint value, bool littleEndian) =>
        littleEndian
            ? [(ushort)(value & 0xFFFF), (ushort)(value >> 16)]
            : [(ushort)(value >> 16), (ushort)(value & 0xFFFF)];

    private static ushort[] EncodeUInt64(ulong value, bool littleEndian) =>
        littleEndian
            ? [(ushort)(value & 0xFFFF), (ushort)(value >> 16), (ushort)(value >> 32), (ushort)(value >> 48)]
            : [(ushort)(value >> 48), (ushort)(value >> 32), (ushort)(value >> 16), (ushort)(value & 0xFFFF)];

    private static void Require(ushort[] registers, int count)
    {
        if (registers.Length < count)
        {
            throw new NotSupportedException($"Modbus: {count} レジスタ必要だが {registers.Length} のみ取得");
        }
    }
}
