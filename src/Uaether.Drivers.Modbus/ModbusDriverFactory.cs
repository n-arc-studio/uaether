using Microsoft.Extensions.Logging;
using Uaether.Drivers.Abstractions;

namespace Uaether.Drivers.Modbus;

/// <summary>
/// Modbus TCP ドライバファクトリ（→ DESIGN.md §6.2）。
/// </summary>
public sealed class ModbusDriverFactory : IDriverFactory
{
    /// <inheritdoc />
    public string ProtocolName => ModbusTcpDriver.Protocol;

    /// <inheritdoc />
    public string DisplayName => "Modbus TCP";

    /// <inheritdoc />
    public string[] SupportedModels => ["Generic", "PLC-RS", "Modsim32"];

    /// <inheritdoc />
    public IDriver Create(string deviceId, DeviceConnectionConfig config, ILogger logger) =>
        new ModbusTcpDriver(deviceId, config, logger);
}
