namespace Uaether.Server;

/// <summary>リソース保護（Backpressure）の水位（→ DESIGN.md §12.1）。</summary>
public enum BackpressureLevel
{
    /// <summary>正常。間引き・拒否なし。</summary>
    Normal = 0,

    /// <summary>警告。Sampling 間隔を <see cref="IResourceGuard.SamplingIntervalMultiplier"/> 倍に間引く。</summary>
    Warning = 1,

    /// <summary>危険。新規 Subscription / MonitoredItem を <c>Bad_ServerLimitExceeded</c> で拒否する。</summary>
    Critical = 2,
}

/// <summary>
/// リソース保護の状態をノードマネージャーへ提供する抽象（→ DESIGN.md §12.1）。
/// 実装はホスト側（<c>Uaether.Host.ResourceMonitor</c>）がメモリ水位から水位を判定する。
/// </summary>
public interface IResourceGuard
{
    /// <summary>現在の水位。</summary>
    BackpressureLevel Level { get; }

    /// <summary>警告時の Sampling 間隔乗数（正常時は 1.0）。</summary>
    double SamplingIntervalMultiplier { get; }

    /// <summary>新規 MonitoredItem / Subscription を拒否するか（危険時のみ true）。</summary>
    bool RejectNewMonitoredItems { get; }
}
