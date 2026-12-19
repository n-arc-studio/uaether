using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using NModbus;
using NModbus.Data;
using Uaether.Core;
using Uaether.Drivers.Abstractions;
using Uaether.Drivers.Modbus;

namespace Uaether.Drivers.Tests;

/// <summary>
/// Modbus TCP ドライバのテスト。ローカルに NModbus スレーブを立てる（→ §14 統合テスト）。
/// </summary>
public sealed class ModbusTcpDriverTests : IAsyncLifetime, IDisposable
{
    private const byte UnitId = 1;
    private readonly TcpListener _listener;
    private readonly DefaultSlaveDataStore _store = new();
    private readonly CancellationTokenSource _cts = new();
    private IModbusSlaveNetwork? _network;

    public ModbusTcpDriverTests()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
    }

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _listener.Start();
        var factory = new ModbusFactory();
        _network = factory.CreateSlaveNetwork(_listener);
        _network.AddSlave(factory.CreateSlave(UnitId, _store));
        // ListenAsync は停止するまで完了しないため待機しない
        _ = _network.ListenAsync(_cts.Token);
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        _cts.Cancel();
        _network?.Dispose();
        _listener.Stop();
        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => _cts.Dispose();

    private static void SetRegister(IPointSource<ushort> source, ushort address, ushort value) =>
        source.WritePoints(address, [value]);

    private static ushort GetRegister(IPointSource<ushort> source, ushort address) =>
        source.ReadPoints(address, 1)[0];

    private ModbusTcpDriver CreateDriver() =>
        new("plc-test", new DeviceConnectionConfig
        {
            DeviceId = "plc-test",
            Protocol = ModbusTcpDriver.Protocol,
            Host = "127.0.0.1",
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port,
        }, NullLogger.Instance);

    [Fact]
    public async Task ReadAsync_HoldingRegisterInt16_ReturnsGoodValue()
    {
        SetRegister(_store.HoldingRegisters, 0, 1234);
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5000, 1), DeviceId = "plc-test", Address = "40001", DataType = "Int16", UnitId = UnitId },
            CancellationToken.None);

        Assert.Equal(StatusCode.Good, result.StatusCode);
        Assert.Equal((short)1234, result.Value);
    }

    [Fact]
    public async Task ReadAsync_Float32_ReturnsDecodedValue()
    {
        var registers = ModbusDataDecoder.Encode(25.5f, "Float32", "BigEndian");
        SetRegister(_store.HoldingRegisters, 10, registers[0]);
        SetRegister(_store.HoldingRegisters, 11, registers[1]);

        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5001, 1), DeviceId = "plc-test", Address = "40011", DataType = "Float32", UnitId = UnitId },
            CancellationToken.None);

        Assert.Equal(StatusCode.Good, result.StatusCode);
        Assert.Equal(25.5f, result.Value);
    }

    [Fact]
    public async Task WriteAsync_HoldingRegister_PersistsToSlave()
    {
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var status = await driver.WriteAsync(
            new NodeMapping { NodeId = new NodeId(5002, 1), DeviceId = "plc-test", Address = "40200", DataType = "Int16", UnitId = UnitId },
            4321,
            CancellationToken.None);

        Assert.Equal(StatusCode.Good, status);
        Assert.Equal((ushort)4321, GetRegister(_store.HoldingRegisters, 199));
    }

    [Fact]
    public async Task WriteAsync_InputRegister_ReturnsBadNotWritable()
    {
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var status = await driver.WriteAsync(
            new NodeMapping { NodeId = new NodeId(5003, 1), DeviceId = "plc-test", Address = "30010", DataType = "Int16", UnitId = UnitId },
            1,
            CancellationToken.None);

        Assert.Equal(StatusCode.BadNotWritable, status);
    }

    [Fact]
    public async Task ReadAsync_NotConnected_ReturnsBadNoCommunication()
    {
        await using var driver = CreateDriver();

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5004, 1), DeviceId = "plc-test", Address = "40001", UnitId = UnitId },
            CancellationToken.None);

        Assert.Equal(StatusCode.BadNoCommunication, result.StatusCode);
    }

    [Fact]
    public async Task ReadAsync_Coil_ReturnsBoolean()
    {
        _store.CoilDiscretes.WritePoints(5, [true]);
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5005, 1), DeviceId = "plc-test", Address = "Coil6", DataType = "Bool", UnitId = UnitId },
            CancellationToken.None);

        Assert.Equal(StatusCode.Good, result.StatusCode);
        Assert.Equal(true, result.Value);
    }

    [Fact]
    public async Task ReadAsync_UnknownAddress_ReturnsBadNotSupported()
    {
        await using var driver = CreateDriver();
        await driver.ConnectAsync(CancellationToken.None);

        var result = await driver.ReadAsync(
            new NodeMapping { NodeId = new NodeId(5006, 1), DeviceId = "plc-test", Address = "not-an-address", UnitId = UnitId },
            CancellationToken.None);

        Assert.Equal(StatusCode.BadNotSupported, result.StatusCode);
    }
}
