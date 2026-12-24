using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Server;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="MetricsRenderer"/> の Prometheus 形式出力テスト（→ DESIGN.md §12.1 / Issue #28）。
/// <c>/metrics</c> が Prometheus でパースできる形式で主要ゲージを含むことを検証する。
/// </summary>
public sealed class MetricsRendererTests : IAsyncLifetime, IAsyncDisposable
{
    private UaetherBackend _backend = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();
        _backend = new UaetherBackend(configuration, new NullLoggerFactory());
        await Task.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _backend.DisposeAsync().ConfigureAwait(false);
    }

    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync().ConfigureAwait(false);

    [Fact]
    public void Render_EmitsHelpTypeAndValueForCoreGauges()
    {
        var monitor = CreateMonitor(BackpressureLevel.Normal, workingSetMb: 500);
        monitor.SampleOnce();

        var text = MetricsRenderer.Render(_backend, monitor);

        Assert.Contains("# HELP uaether_up", text);
        Assert.Contains("# TYPE uaether_device_online gauge", text);
        Assert.Contains("uaether_up 1", text);
        Assert.Contains("uaether_device_total 0", text);
        Assert.Contains("uaether_backpressure_level 0", text);
        Assert.Contains("uaether_monitored_items 0", text);
    }

    [Fact]
    public void Render_ReflectsBackpressureLevelAndMemoryRatio()
    {
        var monitor = CreateMonitor(BackpressureLevel.Critical, workingSetMb: 950, memoryLimitMb: 1000);
        monitor.SampleOnce();

        var text = MetricsRenderer.Render(_backend, monitor);

        Assert.Contains("uaether_backpressure_level 2", text);
        Assert.Contains("uaether_memory_usage_ratio 0.95", text);
    }

    private static ResourceMonitor CreateMonitor(BackpressureLevel level, double workingSetMb, int memoryLimitMb = 1000)
    {
        var options = new ResourceMonitorOptions
        {
            MemoryLimitMb = memoryLimitMb,
            WarningPercent = 75,
            CriticalPercent = 90,
        };
        _ = level; // 水位はワーキングセットから算出するため引数は参考のみ
        return new ResourceMonitor(
            new FakeSampler(workingSetMb),
            options,
            NullLogger<ResourceMonitor>.Instance);
    }

    /// <summary>所定のワーキングセットを返す偽サンプラー。</summary>
    private sealed class FakeSampler(double workingSetMb) : IProcessSampler
    {
        public ResourceSample Sample() =>
            new(workingSetMb, 25.0, 8, 2_000_000_000, DateTimeOffset.UtcNow);
    }
}
