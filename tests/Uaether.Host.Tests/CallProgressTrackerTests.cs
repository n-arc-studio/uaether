using Uaether.Host;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="CallProgressTracker"/> の単体テスト（→ Issue #9 / DESIGN.md §8.4.11）。
/// </summary>
public sealed class CallProgressTrackerTests
{
    [Fact]
    public async Task WatchAsync_AfterComplete_ReceivesStartThroughCompletion()
    {
        var tracker = new CallProgressTracker();
        using var handle = tracker.Begin("req-1");
        handle.Report(50f, "method.call.executing");
        handle.Complete(success: true);

        var received = new List<CallProgressInfo>();
        var found = await tracker.WatchAsync("req-1", info =>
        {
            received.Add(info);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.True(found);
        Assert.Equal(3, received.Count);
        Assert.Equal(0f, received[0].Percent);
        Assert.Equal("method.call.started", received[0].MessageKey);
        Assert.Equal(50f, received[1].Percent);
        Assert.Equal(100f, received[^1].Percent);
        Assert.Equal("method.call.completed", received[^1].MessageKey);
    }

    [Fact]
    public async Task WatchAsync_FailedCompletion_UsesFailedKey()
    {
        var tracker = new CallProgressTracker();
        using var handle = tracker.Begin("req-2");
        handle.Complete(success: false);

        var received = new List<CallProgressInfo>();
        _ = await tracker.WatchAsync("req-2", info =>
        {
            received.Add(info);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.Equal("method.call.failed", received[^1].MessageKey);
    }

    [Fact]
    public async Task WatchAsync_UnknownRequestId_ReturnsFalse()
    {
        var tracker = new CallProgressTracker();
        var found = await tracker.WatchAsync("missing", _ => Task.CompletedTask, CancellationToken.None);
        Assert.False(found);
    }
}
