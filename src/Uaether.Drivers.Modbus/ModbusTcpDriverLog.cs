using Microsoft.Extensions.Logging;

namespace Uaether.Drivers.Modbus;

/// <summary>
/// <see cref="ModbusTcpDriver"/> のログ（→ CA1848: LoggerMessage デリゲート）。
/// </summary>
public static partial class ModbusTcpDriverLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Modbus TCP 接続: {Device} → {Host}:{Port}")]
    public static partial void Connected(ILogger logger, string device, string host, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Modbus スレーブ例外 {Device} {Address}")]
    public static partial void SlaveException(ILogger logger, Exception exception, string device, string address);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Modbus 通信断 {Device}")]
    public static partial void CommunicationFailure(ILogger logger, Exception exception, string device);
}
