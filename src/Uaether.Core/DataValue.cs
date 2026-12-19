namespace Uaether.Core;

/// <summary>
/// OPC UA DataValue（→ UA Part 3 8.7.2 / DESIGN.md §6.1）。
/// ドライバ ⇄ アドレス空間 ⇄ UA サーバーの間に流れる値の単位。
/// 品質とタイムスタンプを必ず伴う（→ §4.6.6「品質伝播」）。
/// </summary>
public sealed class DataValue : IEquatable<DataValue>
{
    /// <summary>値。null は「値なし」を意味する（品質で区別する）。</summary>
    public object? Value { get; }

    /// <summary>品質。</summary>
    public StatusCode StatusCode { get; }

    /// <summary>ソースタイムスタンプ（設備側の時刻、または読み取り時刻）。</summary>
    public DateTimeOffset SourceTimestamp { get; }

    /// <summary>サーバータイムスタンプ（uaether が受信した時刻）。</summary>
    public DateTimeOffset ServerTimestamp { get; }

    /// <summary>DataValue を作る。</summary>
    public DataValue(
        object? value,
        StatusCode statusCode = default,
        DateTimeOffset? sourceTimestamp = null,
        DateTimeOffset? serverTimestamp = null)
    {
        Value = value;
        StatusCode = statusCode;
        SourceTimestamp = sourceTimestamp ?? DateTimeOffset.UtcNow;
        ServerTimestamp = serverTimestamp ?? SourceTimestamp;
    }

    /// <summary>Good な値を作る。</summary>
    public static DataValue Good(object? value, DateTimeOffset? sourceTimestamp = null) =>
        new(value, StatusCode.Good, sourceTimestamp);

    /// <summary>Bad な値（前回値保持用）を作る（→ §4.6.1「失敗時の保持」）。</summary>
    public static DataValue Bad(object? lastUsableValue, StatusCode statusCode) =>
        new(lastUsableValue, statusCode);

    /// <summary>品質だけ置き換えた新しいインスタンスを返す。</summary>
    public DataValue WithStatusCode(StatusCode statusCode) =>
        new(Value, statusCode, SourceTimestamp, ServerTimestamp);

    /// <summary>値だけ置き換えた新しいインスタンスを返す。</summary>
    public DataValue WithValue(object? value) =>
        new(value, StatusCode, SourceTimestamp, ServerTimestamp);

    /// <inheritdoc />
    public bool Equals(DataValue? other) =>
        other is not null &&
        Equals(Value, other.Value) &&
        StatusCode == other.StatusCode &&
        SourceTimestamp == other.SourceTimestamp &&
        ServerTimestamp == other.ServerTimestamp;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DataValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Value, StatusCode, SourceTimestamp, ServerTimestamp);

    /// <inheritdoc />
    public override string ToString() =>
        $"{Value} ({StatusCode}) @ {SourceTimestamp:O}";
}
