namespace Uaether.Drivers.Abstractions;

/// <summary>
/// 設備接続設定（→ DESIGN.md §6.3）。
/// メーカー固有キーは <see cref="Extra"/> に格納する。
/// </summary>
public sealed class DeviceConnectionConfig
{
    /// <summary>デバイス ID。</summary>
    public required string DeviceId { get; init; }

    /// <summary>プロトコル名（<c>ModbusTCP</c> / <c>Virtual</c> など）。</summary>
    public required string Protocol { get; init; }

    /// <summary>表示名。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>有効化フラグ。</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>ホスト（IP / ホスト名）。</summary>
    public string? Host { get; init; }

    /// <summary>TCP ポート。</summary>
    public int? Port { get; init; }

    /// <summary>シリアルポート（RTU）。</summary>
    public string? SerialPort { get; init; }

    /// <summary>ボーレート。</summary>
    public int? BaudRate { get; init; }

    /// <summary>データビット数。</summary>
    public int? DataBits { get; init; }

    /// <summary>パリティ。</summary>
    public ParityKind Parity { get; init; } = ParityKind.None;

    /// <summary>ストップビット。</summary>
    public int? StopBits { get; init; }

    /// <summary>接続タイムアウト。</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>読み取りタイムアウト。</summary>
    public TimeSpan ReadTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>シリアルバス共有 ID（→ §6.5）。</summary>
    public string? BusId { get; init; }

    /// <summary>バス上の割当重み。</summary>
    public int? StationPriority { get; init; }

    /// <summary>メーカー固有の拡張キー値。</summary>
    public IReadOnlyDictionary<string, string> Extra { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>シリアルパリティ。</summary>
public enum ParityKind
{
    /// <summary>なし。</summary>
    None,

    /// <summary>偶数。</summary>
    Even,

    /// <summary>奇数。</summary>
    Odd,
}
