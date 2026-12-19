namespace Uaether.Drivers.Virtual;

/// <summary>波形種別（→ DESIGN.md §11）。</summary>
public enum WaveformKind
{
    /// <summary>一定値。</summary>
    Constant,

    /// <summary>正弦波。</summary>
    Sine,

    /// <summary>のこぎり波。</summary>
    Ramp,

    /// <summary>乱数。</summary>
    Random,
}

/// <summary>
/// 仮想設備の波形定義（→ DESIGN.md §11）。
/// </summary>
/// <param name="Kind">波形種別。</param>
/// <param name="Amplitude">振幅。</param>
/// <param name="Offset">オフセット。</param>
/// <param name="PeriodSec">周期（秒、<see cref="WaveformKind.Sine"/> と <see cref="WaveformKind.Ramp"/> のみ）。</param>
public sealed record Waveform(
    WaveformKind Kind,
    double Amplitude = 1.0,
    double Offset = 0.0,
    double PeriodSec = 10.0)
{
    /// <summary>経過秒数における値。</summary>
    /// <param name="elapsedSeconds">経過秒数。</param>
    /// <returns>値。</returns>
    public double ValueAt(double elapsedSeconds) => Kind switch
    {
        WaveformKind.Sine => Offset + (Amplitude * Math.Sin(2 * Math.PI * elapsedSeconds / PeriodSec)),
        WaveformKind.Ramp => Offset + (Amplitude * ((elapsedSeconds % PeriodSec) / PeriodSec)),
        WaveformKind.Random => Offset + (Amplitude * ((Random.Shared.NextDouble() * 2.0) - 1.0)),
        _ => Offset,
    };
}
