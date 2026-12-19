using Uaether.Core;

namespace Uaether.Drivers.Modbus;

/// <summary>Modbus のレジスタ領域（→ DESIGN.md §7.4）。</summary>
public enum ModbusArea
{
    /// <summary>Coil（0x、読み書き可）。</summary>
    Coil,

    /// <summary>Discrete Input（1x、読み取り専用）。</summary>
    DiscreteInput,

    /// <summary>Input Register（3x、読み取り専用）。</summary>
    InputRegister,

    /// <summary>Holding Register（4x、読み書き可）。</summary>
    HoldingRegister,
}

/// <summary>
/// Modbus アドレス（→ DESIGN.md §7.4）。
/// <c>40001</c> / <c>HR40001</c> / <c>Coil100</c> / <c>I:30010</c> のような表記を解析する。
/// </summary>
/// <param name="Area">レジスタ領域。</param>
/// <param name="Register">0 ベースのレジスタ番号。</param>
public readonly record struct ModbusAddress(ModbusArea Area, ushort Register)
{
    /// <summary>
    /// アドレス文字列を解析する。
    /// 数値のみ表記は 4x（Holding）基準の 1 ベース表記（<c>40001</c> → 0、<c>100</c> → 99）として扱う。
    /// </summary>
    /// <param name="text">アドレス文字列。</param>
    /// <param name="address">解析結果。</param>
    /// <returns>解析できれば true。</returns>
    public static bool TryParse(string? text, out ModbusAddress address)
    {
        address = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().Replace(" ", string.Empty);

        // 明示的な領域接頭辞
        var area = ModbusArea.HoldingRegister;
        var numericPart = s;
        if (TryMatchPrefix(s, "HR", out var rest) || TryMatchPrefix(s, "H", out rest))
        {
            area = ModbusArea.HoldingRegister;
            numericPart = rest;
        }
        else if (TryMatchPrefix(s, "IR", out rest) || TryMatchPrefix(s, "I", out rest))
        {
            area = ModbusArea.InputRegister;
            numericPart = rest;
        }
        else if (TryMatchPrefix(s, "DIS", out rest) || TryMatchPrefix(s, "DI", out rest))
        {
            area = ModbusArea.DiscreteInput;
            numericPart = rest;
        }
        else if (TryMatchPrefix(s, "COIL", out rest) || TryMatchPrefix(s, "C", out rest))
        {
            area = ModbusArea.Coil;
            numericPart = rest;
        }
        else if (s.Length >= 5 && s[0] is '0' or '1' or '3' or '4')
        {
            // 5 桁の伝統表記（0xxxx / 1xxxx / 3xxxx / 4xxxx）
            area = s[0] switch
            {
                '0' => ModbusArea.Coil,
                '1' => ModbusArea.DiscreteInput,
                '3' => ModbusArea.InputRegister,
                _ => ModbusArea.HoldingRegister,
            };
            numericPart = s[1..];
        }

        if (!ushort.TryParse(numericPart, out var raw) || raw == 0)
        {
            return false;
        }

        // 伝統表記の領域ベース（4xxxx → 40000）を落としてから 1 ベース → 0 ベースに正規化する
        var baseOffset = area switch
        {
            ModbusArea.Coil or ModbusArea.DiscreteInput when raw >= 10000 => 10000,
            ModbusArea.InputRegister when raw >= 30000 => 30000,
            ModbusArea.HoldingRegister when raw >= 40000 => 40000,
            _ => 0,
        };

        address = new ModbusAddress(area, (ushort)(raw - baseOffset - 1));
        return true;
    }

    private static bool TryMatchPrefix(string s, string prefix, out string rest)
    {
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rest = s[prefix.Length..];
            return rest.Length > 0;
        }

        rest = s;
        return false;
    }

    /// <summary>この領域が書き込み可能か。</summary>
    public bool IsWritable => Area is ModbusArea.Coil or ModbusArea.HoldingRegister;

    /// <inheritdoc />
    public override string ToString() => $"{Area}:{Register}";
}
