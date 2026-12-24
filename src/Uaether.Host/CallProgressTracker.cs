using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Uaether.Host;

/// <summary>長時間メソッドの進捗情報（→ DESIGN.md §8.4.11 / Issue #9）。</summary>
/// <param name="RequestId">リクエスト ID。</param>
/// <param name="Percent">進捗 0..100。</param>
/// <param name="MessageKey">i18n キー（→ §12.7.2）。</param>
public sealed record CallProgressInfo(string RequestId, float Percent, string MessageKey);

/// <summary>
/// <c>request_id</c> ごとのメソッド進捗を保持するトレッカ（→ Issue #9）。
/// <c>MethodService.Call</c> が <see cref="Begin"/> で開始し、<c>WatchProgress</c> が <see cref="WatchAsync"/> で購読する。
/// 完了済みの進捗は不bounded channel に保持されるため、後から接続した購読者も全経過を受け取れる。
/// </summary>
public sealed class CallProgressTracker
{
    private readonly ConcurrentDictionary<string, Channel<CallProgressInfo>> _channels = new(StringComparer.Ordinal);

    /// <summary>
    /// 進捗記録を開始する（0% / <c>method.call.started</c> を発行）。
    /// </summary>
    /// <param name="requestId">リクエスト ID。</param>
    /// <returns>進捗報告用のハンドル。</returns>
    public CallProgressHandle Begin(string requestId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        var channel = _channels.GetOrAdd(requestId, _ => Channel.CreateUnbounded<CallProgressInfo>());
        channel.Writer.TryWrite(new CallProgressInfo(requestId, 0f, "method.call.started"));
        return new CallProgressHandle(this, requestId, channel);
    }

    /// <summary>
    /// 進捗を購読し、完了まで <paramref name="onNext"/> に流す。
    /// </summary>
    /// <param name="requestId">リクエスト ID。</param>
    /// <param name="onNext">進捗を受け取るコールバック。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <returns>既知の request_id なら true。未知なら false。</returns>
    public async Task<bool> WatchAsync(string requestId, Func<CallProgressInfo, Task> onNext, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentNullException.ThrowIfNull(onNext);
        if (!_channels.TryGetValue(requestId, out var channel))
        {
            return false;
        }

        await foreach (var info in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            await onNext(info).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>1 回のメソッド呼び出しの進捗報告ハンドル。</summary>
    public sealed class CallProgressHandle : IDisposable
    {
        private readonly Channel<CallProgressInfo> _channel;

        internal CallProgressHandle(CallProgressTracker owner, string requestId, Channel<CallProgressInfo> channel)
        {
            _ = owner;
            RequestId = requestId;
            _channel = channel;
        }

        /// <summary>リクエスト ID。</summary>
        public string RequestId { get; }

        /// <summary>中間進捗を報告する。</summary>
        /// <param name="percent">進捗 0..100。</param>
        /// <param name="messageKey">i18n キー。</param>
        public void Report(float percent, string messageKey) =>
            _channel.Writer.TryWrite(new CallProgressInfo(RequestId, percent, messageKey));

        /// <summary>完了を報告して進捗をクローズする。</summary>
        /// <param name="success">成功なら true（失敗時は <c>method.call.failed</c> キー）。</param>
        public void Complete(bool success)
        {
            Report(100f, success ? "method.call.completed" : "method.call.failed");
            _channel.Writer.TryComplete();
        }

        /// <inheritdoc />
        public void Dispose() => _channel.Writer.TryComplete();
    }
}
