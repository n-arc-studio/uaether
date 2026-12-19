namespace Uaether.Drivers.Abstractions;

/// <summary>
/// ドライバの接続状態（→ DESIGN.md §6.1 / §6.4）。
/// </summary>
public enum DriverConnectionState
{
    /// <summary>未接続。</summary>
    Disconnected,

    /// <summary>接続試行中。</summary>
    Connecting,

    /// <summary>接続済み。</summary>
    Connected,

    /// <summary>エラー（自動再接続対象、→ §6.4 指数バックオフ）。</summary>
    Error,

    /// <summary>設定により無効化。</summary>
    Disabled,
}
