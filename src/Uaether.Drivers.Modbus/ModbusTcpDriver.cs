using System.Globalization;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using NModbus;
using Uaether.Core;
using Uaether.Drivers.Abstractions;

namespace Uaether.Drivers.Modbus;

/// <summary>
/// Modbus TCP ドライバ（→ DESIGN.md §6 / §7.1）。
/// NModbus を用いる。NModbus のマスターはスレッドセーフではないため、
/// 1 設備あたり 1 接続を <see cref="_gate"/> で直列化する（→ §6.4 設備ごとのタスク分離）。
/// </summary>
public sealed class ModbusTcpDriver : IDriver, IReadableDriver, IWritableDriver
{
    private readonly DeviceConnectionConfig _config;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ModbusFactory _factory = new();

    private TcpClient? _client;
    private IModbusMaster? _master;
    private DriverConnectionState _state = DriverConnectionState.Disconnected;
    private bool _disposed;

    /// <summary>インスタンスを作る。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="config">接続設定。<c>Host</c> と <c>Port</c>（既定 502）が必要。</param>
    /// <param name="logger">ロガー。</param>
    public ModbusTcpDriver(string deviceId, DeviceConnectionConfig config, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _logger = logger;
        DriverId = deviceId;
        ProtocolName = Protocol;
    }

    /// <summary>このドライバのプロトコル名。</summary>
    public const string Protocol = "ModbusTCP";

    /// <inheritdoc />
    public string DriverId { get; }

    /// <inheritdoc />
    public string ProtocolName { get; }

    /// <inheritdoc />
    public DriverCapabilities Capabilities { get; } = new()
    {
        SupportsRead = true,
        SupportsWrite = true,
        // Modbus はプッシュを持たないため、サーバー側のサンプリングで実現する（→ §8.4.2）
        SupportsSubscribe = false,
        SupportsBatchRead = true,
        SupportsBatchWrite = true,
        SupportsCall = false,
        MaxBatchSize = 125,
        MinSamplingInterval = TimeSpan.FromMilliseconds(50),
    };

    /// <inheritdoc />
    public DriverConnectionState State => _state;

    /// <inheritdoc />
    public async Task ConnectAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_state == DriverConnectionState.Connected)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_config.Host))
        {
            SetState(DriverConnectionState.Error);
            throw new InvalidOperationException($"Modbus TCP: Host が未設定（デバイス {DriverId}）");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SetState(DriverConnectionState.Connecting);
            var port = _config.Port ?? 502;
            var client = new TcpClient();
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(_config.ConnectTimeout);
                await client.ConnectAsync(_config.Host, port, timeout.Token).ConfigureAwait(false);
            }

            client.ReceiveTimeout = (int)_config.ReadTimeout.TotalMilliseconds;
            client.SendTimeout = (int)_config.ReadTimeout.TotalMilliseconds;

            _client = client;
            _master = _factory.CreateMaster(client);
            SetState(DriverConnectionState.Connected);
            ModbusTcpDriverLog.Connected(_logger, DriverId, _config.Host, port);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException)
        {
            CloseInner();
            SetState(DriverConnectionState.Error);
            throw new DriverConnectionException(
                $"Modbus TCP 接続失敗 {DriverId} → {_config.Host}:{_config.Port}", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task DisconnectAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            CloseInner();
            SetState(DriverConnectionState.Disconnected);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task ReconnectAsync(CancellationToken ct)
    {
        await DisconnectAsync(ct).ConfigureAwait(false);
        await ConnectAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<DataValue> ReadAsync(NodeMapping mapping, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var now = DateTimeOffset.UtcNow;

        if (_state != DriverConnectionState.Connected || _master is null)
        {
            return DataValue.Bad(null, StatusCode.BadNoCommunication);
        }

        if (!ModbusAddress.TryParse(mapping.Address, out var address))
        {
            return DataValue.Bad(null, StatusCode.BadNotSupported);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var master = _master ?? throw new InvalidOperationException();
            var dataType = mapping.DataType ?? "Int16";
            var count = address.Area switch
            {
                ModbusArea.Coil or ModbusArea.DiscreteInput => 1,
                _ => ModbusDataDecoder.RegisterCount(dataType),
            };

            var value = address.Area switch
            {
                ModbusArea.Coil => master.ReadCoils(mapping.UnitId, address.Register, 1)[0],
                ModbusArea.DiscreteInput => master.ReadInputs(mapping.UnitId, address.Register, 1)[0],
                ModbusArea.InputRegister => ModbusDataDecoder.Decode(
                    master.ReadInputRegisters(mapping.UnitId, address.Register, (ushort)count),
                    dataType, mapping.ByteOrder),
                _ => ModbusDataDecoder.Decode(
                    master.ReadHoldingRegisters(mapping.UnitId, address.Register, (ushort)count),
                    dataType, mapping.ByteOrder),
            };

            return DataValue.Good(value, now);
        }
        catch (SlaveException ex)
        {
            ModbusTcpDriverLog.SlaveException(_logger, ex, DriverId, mapping.Address);
            return DataValue.Bad(null, StatusCode.BadCommunicationError);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            ModbusTcpDriverLog.CommunicationFailure(_logger, ex, DriverId);
            SetState(DriverConnectionState.Error);
            return DataValue.Bad(null, StatusCode.BadNoCommunication);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataValue>> ReadBatchAsync(
        IReadOnlyList<NodeMapping> mappings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mappings);
        var results = new DataValue[mappings.Count];
        for (var i = 0; i < mappings.Count; i++)
        {
            results[i] = await ReadAsync(mappings[i], ct).ConfigureAwait(false);
        }

        return results;
    }

    /// <inheritdoc />
    public IDisposable Subscribe(
        IReadOnlyList<NodeMapping> mappings,
        TimeSpan samplingInterval,
        Action<DataValue> callback)
    {
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(callback);
        // Modbus にプッシュはないため、サンプリング間隔で自走する（→ §8.4.2）
        return new PollingSubscription(this, mappings, samplingInterval, callback);
    }

    /// <inheritdoc />
    public async Task<StatusCode> WriteAsync(NodeMapping mapping, object value, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(value);

        if (_state != DriverConnectionState.Connected || _master is null)
        {
            return StatusCode.BadNoCommunication;
        }

        if (!ModbusAddress.TryParse(mapping.Address, out var address))
        {
            return StatusCode.BadNotSupported;
        }

        if (!address.IsWritable)
        {
            return StatusCode.BadNotWritable;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var master = _master ?? throw new InvalidOperationException();
            if (address.Area == ModbusArea.Coil)
            {
                master.WriteSingleCoil(mapping.UnitId, address.Register, Convert.ToBoolean(value, CultureInfo.InvariantCulture));
                return StatusCode.Good;
            }

            var dataType = mapping.DataType ?? "Int16";
            var registers = ModbusDataDecoder.Encode(value, dataType, mapping.ByteOrder);
            if (registers.Length == 1)
            {
                master.WriteSingleRegister(mapping.UnitId, address.Register, registers[0]);
            }
            else
            {
                master.WriteMultipleRegisters(mapping.UnitId, address.Register, registers);
            }

            return StatusCode.Good;
        }
        catch (SlaveException ex)
        {
            ModbusTcpDriverLog.SlaveException(_logger, ex, DriverId, mapping.Address);
            return StatusCode.BadCommunicationError;
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            ModbusTcpDriverLog.CommunicationFailure(_logger, ex, DriverId);
            SetState(DriverConnectionState.Error);
            return StatusCode.BadNoCommunication;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StatusCode>> WriteBatchAsync(
        IReadOnlyList<(NodeMapping Mapping, object Value)> items,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        var results = new StatusCode[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            results[i] = await WriteAsync(items[i].Mapping, items[i].Value, ct).ConfigureAwait(false);
        }

        return results;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseInner();
        _gate.Dispose();
        GC.SuppressFinalize(this);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private void CloseInner()
    {
        if (_master is IDisposable disposable)
        {
            disposable.Dispose();
        }

        _master = null;

        _client?.Dispose();
        _client = null;
    }

    private void SetState(DriverConnectionState state) => _state = state;

    /// <summary>
    /// Modbus のプッシュ非対応を埋めるポーリング購読（→ §8.4.2）。
    /// </summary>
    private sealed class PollingSubscription : IDisposable
    {
        private readonly ModbusTcpDriver _driver;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;

        public PollingSubscription(
            ModbusTcpDriver driver,
            IReadOnlyList<NodeMapping> mappings,
            TimeSpan samplingInterval,
            Action<DataValue> callback)
        {
            _driver = driver;
            _loop = Task.Run(() => RunAsync(driver, mappings, samplingInterval, callback, _cts.Token));
        }

        private static async Task RunAsync(
            ModbusTcpDriver driver,
            IReadOnlyList<NodeMapping> mappings,
            TimeSpan samplingInterval,
            Action<DataValue> callback,
            CancellationToken ct)
        {
            var interval = samplingInterval < driver.Capabilities.MinSamplingInterval
                ? driver.Capabilities.MinSamplingInterval
                : samplingInterval;

            while (!ct.IsCancellationRequested)
            {
                foreach (var mapping in mappings)
                {
                    DataValue value;
                    try
                    {
                        value = await driver.ReadAsync(mapping, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    callback(value);
                }

                try
                {
                    await Task.Delay(interval, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _cts.Cancel();
            try
            {
                _loop.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
                // 解除時の例外は無視
            }

            _cts.Dispose();
        }
    }
}
