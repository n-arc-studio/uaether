using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Uaether.Core;
using Uaether.Drivers.Abstractions;

namespace Uaether.Drivers.Virtual;

/// <summary>
/// 仮想設備ドライバ（→ DESIGN.md §11）。
/// 値を内部メモリに保持し、<c>Sine</c> / <c>Ramp</c> / <c>Random</c> の波形で自動変動させる。
/// 統合テスト・デモ・クライアント開発に使う。
/// </summary>
public sealed class VirtualDriver : IDriver, IReadableDriver, IWritableDriver
{
    private readonly ILogger _logger;
    private readonly int _tickMs;
    private readonly ConcurrentDictionary<string, object> _values = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Waveform> _waveforms = new(StringComparer.Ordinal);
    private readonly List<Subscription> _subscriptions = [];
    private readonly object _subscriptionsLock = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    private readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
    private DriverConnectionState _state = DriverConnectionState.Disconnected;
    private bool _disposed;

    /// <summary>インスタンスを作る。</summary>
    /// <param name="deviceId">デバイス ID。</param>
    /// <param name="config">接続設定。<c>Extra["tickMs"]</c> で波形更新周期（既定 1000）。</param>
    /// <param name="logger">ロガー。</param>
    public VirtualDriver(string deviceId, DeviceConnectionConfig config, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(config);
        _logger = logger;
        DriverId = deviceId;
        ProtocolName = Protocol;

        _tickMs = 1000;
        if (config.Extra.TryGetValue("tickMs", out var raw) &&
            int.TryParse(raw, out var parsed) && parsed > 0)
        {
            _tickMs = parsed;
        }
    }

    /// <summary>このドライバのプロトコル名。</summary>
    public const string Protocol = "Virtual";

    /// <inheritdoc />
    public string DriverId { get; }

    /// <inheritdoc />
    public string ProtocolName { get; }

    /// <inheritdoc />
    public DriverCapabilities Capabilities { get; } = new()
    {
        SupportsRead = true,
        SupportsWrite = true,
        SupportsSubscribe = true,
        SupportsBatchRead = true,
        SupportsBatchWrite = true,
        SupportsCall = false,
        MaxBatchSize = 1000,
        MinSamplingInterval = TimeSpan.FromMilliseconds(10),
    };

    /// <inheritdoc />
    public DriverConnectionState State => _state;

    /// <inheritdoc />
    public Task ConnectAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_state == DriverConnectionState.Connected)
        {
            return Task.CompletedTask;
        }

        _state = DriverConnectionState.Connected;
        // ループはドライバ自身の _cts で停止するため、呼び出し側の ct は使わない
        _loop ??= Task.Run(() => RunLoopAsync(_cts.Token), CancellationToken.None);
        VirtualDriverLog.Started(_logger, DriverId, _tickMs);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisconnectAsync(CancellationToken ct)
    {
        _state = DriverConnectionState.Disconnected;
        VirtualDriverLog.Stopped(_logger, DriverId);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ReconnectAsync(CancellationToken ct)
    {
        _state = DriverConnectionState.Connected;
        return Task.CompletedTask;
    }

    /// <summary>
    /// アドレスに波形を登録し、初期値を設定する。
    /// </summary>
    /// <param name="address">アドレス（キー）。</param>
    /// <param name="waveform">波形。</param>
    public void SetWaveform(string address, Waveform waveform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(waveform);
        _waveforms[address] = waveform;
        _values[address] = waveform.ValueAt(ElapsedSeconds);
    }

    /// <summary>
    /// アドレスに初期値を設定する（一定値）。
    /// </summary>
    /// <param name="address">アドレス（キー）。</param>
    /// <param name="value">初期値。</param>
    public void SetValue(string address, object value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(value);
        _values[address] = value;
    }

    /// <inheritdoc />
    public Task<DataValue> ReadAsync(NodeMapping mapping, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        if (_state != DriverConnectionState.Connected)
        {
            return Task.FromResult(DataValue.Bad(null, StatusCode.BadNoCommunication));
        }

        // 未登録アドレスは 0 で応答し、テストの足場を壊さない
        var value = _values.GetOrAdd(mapping.Address, _ => 0.0);
        return Task.FromResult(DataValue.Good(value));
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
        var sub = new Subscription(this, mappings, callback);
        lock (_subscriptionsLock)
        {
            _subscriptions.Add(sub);
        }

        return sub;
    }

    /// <inheritdoc />
    public Task<StatusCode> WriteAsync(NodeMapping mapping, object value, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(value);
        if (_state != DriverConnectionState.Connected)
        {
            return Task.FromResult(StatusCode.BadNoCommunication);
        }

        _values[mapping.Address] = value;
        return Task.FromResult(StatusCode.Good);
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
        _cts.Cancel();

        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 解除は正常
            }
        }

        lock (_subscriptionsLock)
        {
            foreach (var sub in _subscriptions)
            {
                sub.Dispose();
            }

            _subscriptions.Clear();
        }

        _cts.Dispose();
        GC.SuppressFinalize(this);
    }

    private double ElapsedSeconds => (DateTimeOffset.UtcNow - _start).TotalSeconds;

    private async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_tickMs));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            Advance();
        }
    }

    private void Advance()
    {
        var elapsed = ElapsedSeconds;
        foreach (var (address, waveform) in _waveforms)
        {
            _values[address] = waveform.ValueAt(elapsed);
        }

        Subscription[] snapshot;
        lock (_subscriptionsLock)
        {
            snapshot = [.. _subscriptions];
        }

        foreach (var sub in snapshot)
        {
            sub.Notify();
        }
    }

    /// <summary>
    /// 値変化通知の購読者。前回値と比較して変化した分だけコールバックする。
    /// </summary>
    private sealed class Subscription : IDisposable
    {
        private readonly VirtualDriver _driver;
        private readonly IReadOnlyList<NodeMapping> _mappings;
        private readonly Action<DataValue> _callback;
        private readonly Dictionary<string, object?> _last = new(StringComparer.Ordinal);
        private bool _disposed;

        public Subscription(VirtualDriver driver, IReadOnlyList<NodeMapping> mappings, Action<DataValue> callback)
        {
            _driver = driver;
            _mappings = mappings;
            _callback = callback;
        }

        public void Notify()
        {
            if (_disposed)
            {
                return;
            }

            foreach (var mapping in _mappings)
            {
                if (!_driver._values.TryGetValue(mapping.Address, out var value))
                {
                    continue;
                }

                if (_last.TryGetValue(mapping.Address, out var prev) && Equals(prev, value))
                {
                    continue;
                }

                _last[mapping.Address] = value;
                _callback(DataValue.Good(value));
            }
        }

        public void Dispose() => _disposed = true;
    }
}
