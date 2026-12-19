using Microsoft.Extensions.Logging;

namespace Uaether.Drivers.Abstractions;

/// <summary>
/// ドライバファクトリ（→ DESIGN.md §6.2）。
/// 組み込みドライバはアセンブリ内登録、外部ドライバは <c>plugins/*.dll</c> を動的ロードする。
/// </summary>
public interface IDriverFactory
{
    /// <summary>プロトコル名（<see cref="DeviceConnectionConfig.Protocol"/> と一致）。</summary>
    string ProtocolName { get; }

    /// <summary>表示名。</summary>
    string DisplayName { get; }

    /// <summary>対応機種（<c>S7-1500</c> / <c>FX5U</c> など）。</summary>
    string[] SupportedModels { get; }

    /// <summary>ドライバを作る。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="config">接続設定。</param>
    /// <param name="logger">ロガー。</param>
    IDriver Create(string deviceId, DeviceConnectionConfig config, ILogger logger);
}
