using Microsoft.Extensions.Logging;
using Uaether.Drivers.Abstractions;

namespace Uaether.Drivers.Virtual;

/// <summary>
/// 仮想設備ドライバファクトリ（→ DESIGN.md §6.2）。
/// </summary>
public sealed class VirtualDriverFactory : IDriverFactory
{
    /// <inheritdoc />
    public string ProtocolName => VirtualDriver.Protocol;

    /// <inheritdoc />
    public string DisplayName => "Virtual (Simulator)";

    /// <inheritdoc />
    public string[] SupportedModels => ["Generic"];

    /// <inheritdoc />
    public IDriver Create(string deviceId, DeviceConnectionConfig config, ILogger logger) =>
        new VirtualDriver(deviceId, config, logger);
}
