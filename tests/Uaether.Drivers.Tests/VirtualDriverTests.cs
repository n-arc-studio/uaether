using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Drivers.Virtual;

namespace Uaether.Drivers.Tests;

/// <summary>
/// 仮想設備ドライバのテスト（→ DESIGN.md §11）。
/// </summary>
public sealed class VirtualDriverTests
{
    private static VirtualDriver CreateDriver(int tickMs = 50) =>
        new("sim", new DeviceConnectionConfig
        {
            DeviceId = "sim",
            Protocol = VirtualDriver.Protocol,
            Extra = new Dictionary<string, string> { ["tickMs"] = tickMs.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        }, NullLogger.Instance);

    [Fact]
    public async Task ReadAsync_NotConnected_ReturnsBadNoCommunication()
    {
        await using var driver = CreateDriver();

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5000, 1), DeviceId = "sim", Address = "temp" },
            CancellationToken.None);

        Assert.Equal(StatusCode.BadNoCommunication, result.StatusCode);
    }

    [Fact]
    public async Task ReadAsync_UnknownAddress_ReturnsGoodZero()
    {
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5000, 1), DeviceId = "sim", Address = "unknown" },
            CancellationToken.None);

        Assert.Equal(StatusCode.Good, result.StatusCode);
        Assert.Equal(0.0, result.Value);
    }

    [Fact]
    public async Task WriteAsync_ThenRead_ReturnsWrittenValue()
    {
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var mapping = new NodeMapping { NodeId = new NodeId(5001, 1), DeviceId = "sim", Address = "setpoint" };
        Assert.Equal(StatusCode.Good, await driver.WriteAsync(mapping, 42.0, CancellationToken.None));

        var result = await driver.ReadAsync(mapping, CancellationToken.None);
        Assert.Equal(42.0, result.Value);
    }

    [Fact]
    public async Task SineWaveform_ChangesValueOverTime()
    {
        await using var driver = CreateDriver(tickMs: 20);
        driver.SetWaveform("temp", new Waveform(WaveformKind.Sine, Amplitude: 10, Offset: 100, PeriodSec: 0.2));
        await driver.ConnectAsync(CancellationToken.None);

        var mapping = new NodeMapping { NodeId = new NodeId(5002, 1), DeviceId = "sim", Address = "temp" };
        var first = await driver.ReadAsync(mapping, CancellationToken.None);
        await Task.Delay(120);
        var second = await driver.ReadAsync(mapping, CancellationToken.None);

        Assert.NotEqual(Convert.ToDouble(first.Value, System.Globalization.CultureInfo.InvariantCulture),
                       Convert.ToDouble(second.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Subscribe_ReceivesValueOnTick()
    {
        await using var driver = CreateDriver(tickMs: 20);
        await driver.ConnectAsync(CancellationToken.None);

        var mapping = new NodeMapping { NodeId = new NodeId(5003, 1), DeviceId = "sim", Address = "counter" };
        Assert.Equal(StatusCode.Good, await driver.WriteAsync(mapping, 7, CancellationToken.None));

        var tcs = new TaskCompletionSource<DataValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = driver.Subscribe([mapping], TimeSpan.FromMilliseconds(20), v => tcs.TrySetResult(v));

        var received = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, received.Value);
    }

    [Fact]
    public async Task DisposeAsync_CanBeCalledTwice()
    {
        var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);
        await driver.DisposeAsync();
        await driver.DisposeAsync();
    }
}
