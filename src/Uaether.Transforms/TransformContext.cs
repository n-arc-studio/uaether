using Uaether.Core;

namespace Uaether.Transforms;

/// <summary>
/// 変換パイプライン実行中の値と品質（→ DESIGN.md §4.6.6）。
/// 各段は値を変え、品質を最悪値へ伝播させる。
/// </summary>
public sealed class TransformContext
{
    /// <summary>現在の値。</summary>
    public object? Value { get; set; }

    /// <summary>現在の品質（各段の最悪値に更新される）。</summary>
    public StatusCode StatusCode { get; set; } = StatusCode.Good;

    /// <summary>設備から届いた生値（変換前）。</summary>
    public object? RawValue { get; }

    /// <summary>値の発生源の時刻。</summary>
    public DateTimeOffset SourceTimestamp { get; set; }

    /// <summary>サーバーが受信した時刻。</summary>
    public DateTimeOffset ServerTimestamp { get; }

    /// <summary>インスタンスを作る。</summary>
    /// <param name="value">入力値。</param>
    /// <param name="statusCode">入力品質。</param>
    /// <param name="sourceTimestamp">発生源の時刻。</param>
    public TransformContext(object? value, StatusCode statusCode = default, DateTimeOffset? sourceTimestamp = null)
    {
        Value = value;
        RawValue = value;
        StatusCode = statusCode == default ? StatusCode.Good : statusCode;
        SourceTimestamp = sourceTimestamp ?? DateTimeOffset.UtcNow;
        ServerTimestamp = DateTimeOffset.UtcNow;
    }

    /// <summary>品質を最悪値へ更新する。</summary>
    /// <param name="other">更新する品質。</param>
    public void DegradeTo(StatusCode other) => StatusCode = StatusCode.Worst(StatusCode, other);

    /// <summary>結果を <see cref="DataValue"/> に変換する。</summary>
    /// <returns>変換後の DataValue。</returns>
    public DataValue ToDataValue() =>
        new(Value, StatusCode, SourceTimestamp, ServerTimestamp);
}
