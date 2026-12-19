using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 単位換算（→ DESIGN.md §4.6.3 <c>UnitConvert</c>）。
/// 温度・圧力・長さ・流量の既定表を持ち、<see cref="Register"/> で拡張できる。
/// UA <c>EngineeringUnits</c> と連動させるのが目標（Phase 1 では文字列シンボルで対応）。
/// </summary>
public static class UnitConverter
{
    private sealed record Factor(double Multiplier, double Offset = 0);

    private static readonly Dictionary<string, Factor> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        // 温度（°C 基準）
        ["°C"] = new Factor(1),
        ["degC"] = new Factor(1),
        ["K"] = new Factor(1, 273.15),
        ["°F"] = new Factor(5.0 / 9.0, 32 * 5.0 / 9.0 - 17.77777777777778),
        ["degF"] = new Factor(5.0 / 9.0, 32 * 5.0 / 9.0 - 17.77777777777778),

        // 長さ（m 基準）
        ["m"] = new Factor(1),
        ["mm"] = new Factor(0.001),
        ["cm"] = new Factor(0.01),
        ["km"] = new Factor(1000),
        ["in"] = new Factor(0.0254),
        ["ft"] = new Factor(0.3048),

        // 圧力（Pa 基準）
        ["Pa"] = new Factor(1),
        ["kPa"] = new Factor(1000),
        ["MPa"] = new Factor(1_000_000),
        ["bar"] = new Factor(100_000),
        ["mbar"] = new Factor(100),
        ["psi"] = new Factor(6894.757),

        // 流量（m3/h 基準）
        ["m3/h"] = new Factor(1),
        ["m³/h"] = new Factor(1),
        ["l/h"] = new Factor(0.001),
        ["L/h"] = new Factor(0.001),
        ["l/min"] = new Factor(0.016666666666666666),
        ["m3/s"] = new Factor(3600),
    };

    /// <summary>
    /// 単位換算表に項目を追加・上書きする（拡張用）。
    /// </summary>
    /// <param name="symbol">単位シンボル。</param>
    /// <param name="toBaseMultiplier">基準単位への乗数（<c>base = value * Multiplier + Offset</c>）。</param>
    /// <param name="toBaseOffset">基準単位への加数。</param>
    public static void Register(string symbol, double toBaseMultiplier, double toBaseOffset = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbol);
        Table[symbol] = new Factor(toBaseMultiplier, toBaseOffset);
    }

    /// <summary>
    /// 換算できるか。
    /// </summary>
    /// <param name="from">変換元シンボル。</param>
    /// <param name="to">変換先シンボル。</param>
    /// <returns>両方とも表にあれば true。</returns>
    public static bool CanConvert(string from, string to) =>
        Table.ContainsKey(from) && Table.ContainsKey(to);

    /// <summary>
    /// 値を単位換算する。
    /// </summary>
    /// <param name="value">入力値。</param>
    /// <param name="from">変換元シンボル。</param>
    /// <param name="to">変換先シンボル。</param>
    /// <param name="stageIndex">診断用のステージインデックス。</param>
    /// <returns>換算後の値。</returns>
    /// <exception cref="TransformStageException">未知の単位。</exception>
    public static double Convert(double value, string from, string to, int stageIndex)
    {
        if (!Table.TryGetValue(from, out var fromFactor))
        {
            throw new TransformStageException(stageIndex, StatusCode.BadNotSupported, $"UnitConvert: 未知の単位 {from}");
        }

        if (!Table.TryGetValue(to, out var toFactor))
        {
            throw new TransformStageException(stageIndex, StatusCode.BadNotSupported, $"UnitConvert: 未知の単位 {to}");
        }

        // 基準単位経由で換算: base = v * m + o → v' = (base - o') / m'
        var baseValue = value * fromFactor.Multiplier + fromFactor.Offset;
        return (baseValue - toFactor.Offset) / toFactor.Multiplier;
    }
}
