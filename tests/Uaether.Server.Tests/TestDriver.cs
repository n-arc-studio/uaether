using Uaether.Core;
using Uaether.Drivers.Abstractions;

namespace Uaether.Server.Tests;

/// <summary>
/// テスト用のドライバ。値の投入（<see cref="Push"/>）をテスト側から正確に制御でき、
/// 読み取り回数を数えることで「購読なしでポーリングしない」ことを検証できる。
/// </summary>
internal sealed class TestDriver : IDriver, IReadableDriver, IWritableDriver
{
    private readonly object _lock = new();
    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
    private readonly List<Subscription> _subscriptions = [];
    private DriverConnectionState _state = DriverConnectionState.Disconnected;

    internal TestDriver(string deviceId, TimeSpan minSamplingInterval, bool supportsSubscribe = true)
    {
        DriverId = deviceId;
        Capabilities = new DriverCapabilities
        {
            SupportsRead = true,
            SupportsWrite = true,
            SupportsSubscribe = supportsSubscribe,
            SupportsBatchRead = true,
            SupportsBatchWrite = true,
            MinSamplingInterval = minSamplingInterval,
        };
    }

    /// <inheritdoc />
    public string DriverId { get; }

    /// <inheritdoc />
    public string ProtocolName => "Test";

    /// <inheritdoc />
    public DriverCapabilities Capabilities { get; }

    /// <inheritdoc />
    public DriverConnectionState State => _state;

    /// <summary>読み取り呼び出し回数。</summary>
    public int ReadCount { get; private set; }

    /// <summary>書き込み呼び出し回数。</summary>
    public int WriteCount { get; private set; }

    /// <summary>現在アクティブなドライバ購読数。</summary>
    public int ActiveSubscriptionCount
    {
        get
        {
            lock (_lock)
            {
                return _subscriptions.Count(static s => !s.Disposed);
            }
        }
    }

    /// <summary>値を設定し、アクティブな購読に通知する。</summary>
    /// <param name="address">アドレス。</param>
    /// <param name="value">値。</param>
    public void Push(string address, object value)
    {
        Subscription[] snapshot;
        lock (_lock)
        {
            _values[address] = value;
            snapshot = [.. _subscriptions];
        }

        foreach (var subscription in snapshot)
        {
            subscription.Notify(value);
        }
    }

    /// <inheritdoc />
    public Task ConnectAsync(CancellationToken ct)
    {
        _state = DriverConnectionState.Connected;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DisconnectAsync(CancellationToken ct)
    {
        _state = DriverConnectionState.Disconnected;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ReconnectAsync(CancellationToken ct) => ConnectAsync(ct);

    /// <inheritdoc />
    public Task<DataValue> ReadAsync(NodeMapping mapping, CancellationToken ct)
    {
        lock (_lock)
        {
            ReadCount++;
            return Task.FromResult(_values.TryGetValue(mapping.Address, out var value)
                ? DataValue.Good(value)
                : DataValue.Good(0.0));
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataValue>> ReadBatchAsync(
        IReadOnlyList<NodeMapping> mappings,
        CancellationToken ct)
    {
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
        var subscription = new Subscription(callback);
        lock (_lock)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    /// <inheritdoc />
    public Task<StatusCode> WriteAsync(NodeMapping mapping, object value, CancellationToken ct)
    {
        lock (_lock)
        {
            WriteCount++;
            _values[mapping.Address] = value;
        }

        return Task.FromResult(StatusCode.Good);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<StatusCode>> WriteBatchAsync(
        IReadOnlyList<(NodeMapping Mapping, object Value)> items,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StatusCode>>(items.Select(_ => StatusCode.Good).ToArray());

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }

            _subscriptions.Clear();
        }

        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private sealed class Subscription(Action<DataValue> callback) : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Notify(object value)
        {
            if (!Disposed)
            {
                callback(DataValue.Good(value));
            }
        }

        public void Dispose() => Disposed = true;
    }
}
