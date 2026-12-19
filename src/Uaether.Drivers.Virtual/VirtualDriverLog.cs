using Microsoft.Extensions.Logging;

namespace Uaether.Drivers.Virtual;

/// <summary>
/// <see cref="VirtualDriver"/> のログ（→ CA1848: LoggerMessage デリゲート）。
/// </summary>
public static partial class VirtualDriverLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Virtual ドライバ起動 {Device}（tick={TickMs}ms）")]
    public static partial void Started(ILogger logger, string device, int tickMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Virtual ドライバ停止 {Device}")]
    public static partial void Stopped(ILogger logger, string device);
}
