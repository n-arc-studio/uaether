using System.Collections.Concurrent;
using Uaether.Drivers.Abstractions;

namespace Uaether.Server;

/// <summary>実行中ドライバと接続設定を参照するレジストリ。</summary>
public interface IDeviceRegistry
{
    /// <summary>登録済みデバイスを追加または置換する。</summary>
    void Register(DeviceConnectionConfig configuration, IDriver driver);

    /// <summary>デバイス ID からドライバと接続設定を取得する。</summary>
    bool TryGet(string deviceId, out DeviceRegistration registration);

    /// <summary>登録済みデバイスを列挙する。</summary>
    IReadOnlyCollection<DeviceRegistration> Devices { get; }
}

/// <summary>登録済みデバイス。</summary>
/// <param name="Configuration">接続設定。</param>
/// <param name="Driver">ドライバ。</param>
public sealed record DeviceRegistration(DeviceConnectionConfig Configuration, IDriver Driver);

/// <summary>スレッドセーフなデバイスレジストリ。</summary>
public sealed class DeviceRegistry : IDeviceRegistry
{
    private readonly ConcurrentDictionary<string, DeviceRegistration> _devices = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlyCollection<DeviceRegistration> Devices => _devices.Values.ToArray();

    /// <inheritdoc />
    public void Register(DeviceConnectionConfig configuration, IDriver driver)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(driver);
        if (!string.Equals(configuration.DeviceId, driver.DriverId, StringComparison.Ordinal))
        {
            throw new ArgumentException("接続設定の DeviceId とドライバの DriverId が一致しません。", nameof(driver));
        }

        _devices[configuration.DeviceId] = new DeviceRegistration(configuration, driver);
    }

    /// <inheritdoc />
    public bool TryGet(string deviceId, out DeviceRegistration registration) =>
        _devices.TryGetValue(deviceId, out registration!);
}
