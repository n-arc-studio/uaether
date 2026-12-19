namespace Uaether.Drivers.Abstractions;

/// <summary>
/// ドライバの機能宣言（→ DESIGN.md §6.1）。
/// サーバー側はこれを参照して MonitoredItem の実効サンプリング間隔や
/// バッチ可否を決める（→ §8.4.2）。
/// </summary>
public sealed record DriverCapabilities
{
    /// <summary>読み取りをサポートするか。</summary>
    public bool SupportsRead { get; init; }

    /// <summary>書き込みをサポートするか。</summary>
    public bool SupportsWrite { get; init; }

    /// <summary>ドライバ側の自発購読（データ変化通知）をサポートするか。</summary>
    public bool SupportsSubscribe { get; init; }

    /// <summary>バッチ読みをサポートするか。</summary>
    public bool SupportsBatchRead { get; init; }

    /// <summary>バッチ書き込みをサポートするか。</summary>
    public bool SupportsBatchWrite { get; init; }

    /// <summary>メソッド呼び出しをサポートするか。</summary>
    public bool SupportsCall { get; init; }

    /// <summary>1 回のバッチで処理できる最大個数。</summary>
    public int MaxBatchSize { get; init; } = 125;

    /// <summary>ドライバが保証できる最小サンプリング間隔。</summary>
    public TimeSpan MinSamplingInterval { get; init; } = TimeSpan.FromMilliseconds(100);
}
