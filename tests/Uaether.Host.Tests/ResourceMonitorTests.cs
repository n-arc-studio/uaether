using Microsoft.Extensions.Logging.Abstractions;
using Uaether.Server;

namespace Uaether.Host.Tests;

/// <summary>
/// <see cref="ResourceMonitor"/> の水位判定テスト（→ DESIGN.md §12.1 / Issue #28）。
/// ワーキングセットと設定水位から Backpressure レベルと挙動が切り替わることを検証する。
/// </summary>
public sealed class ResourceMonitorTests
{
    [Fact]
    public void SampleOnce_BelowWarning_LevelNormal()
    {
        var monitor = CreateMonitor(memoryLimitMb: 1000, warning: 75, critical: 90, workingSetMb: 500);

        monitor.SampleOnce();

        Assert.Equal(BackpressureLevel.Normal, monitor.Level);
        Assert.Equal(1.0, monitor.SamplingIntervalMultiplier);
        Assert.False(monitor.RejectNewMonitoredItems);
    }

    [Fact]
    public void SampleOnce_AboveWarning_LevelWarning()
    {
        var monitor = CreateMonitor(memoryLimitMb: 1000, warning: 75, critical: 90, workingSetMb: 800);

        monitor.SampleOnce();

        Assert.Equal(BackpressureLevel.Warning, monitor.Level);
        Assert.Equal(1.5, monitor.SamplingIntervalMultiplier);
        Assert.False(monitor.RejectNewMonitoredItems);
    }

    [Fact]
    public void SampleOnce_AboveCritical_LevelCriticalAndReject()
    {
        var monitor = CreateMonitor(memoryLimitMb: 1000, warning: 75, critical: 90, workingSetMb: 950);

        monitor.SampleOnce();

        Assert.Equal(BackpressureLevel.Critical, monitor.Level);
        Assert.True(monitor.RejectNewMonitoredItems);
    }

    [Fact]
    public void SampleOnce_Recovery_LevelReturnsToNormal()
    {
        var sampler = new FakeSampler(950);
        var monitor = new ResourceMonitor(
            sampler,
            new ResourceMonitorOptions { MemoryLimitMb = 1000, WarningPercent = 75, CriticalPercent = 90 },
            NullLogger<ResourceMonitor>.Instance);

        monitor.SampleOnce();
        Assert.Equal(BackpressureLevel.Critical, monitor.Level);

        sampler.WorkingSetMb = 300;
        monitor.SampleOnce();

        Assert.Equal(BackpressureLevel.Normal, monitor.Level);
        Assert.False(monitor.RejectNewMonitoredItems);
    }

    [Fact]
    public void MemoryLimitZero_AlwaysNormal()
    {
        var monitor = CreateMonitor(memoryLimitMb: 0, warning: 75, critical: 90, workingSetMb: 999_999);

        monitor.SampleOnce();

        Assert.Equal(BackpressureLevel.Normal, monitor.Level);
        Assert.False(monitor.RejectNewMonitoredItems);
        Assert.Equal(0.0, monitor.MemoryUsagePercent);
    }

    [Fact]
    public void MemoryUsagePercent_ReflectsWorkingSet()
    {
        var monitor = CreateMonitor(memoryLimitMb: 1000, warning: 75, critical: 90, workingSetMb: 500);

        monitor.SampleOnce();

        Assert.Equal(50.0, monitor.MemoryUsagePercent, precision: 3);
    }

    private static ResourceMonitor CreateMonitor(int memoryLimitMb, double warning, double critical, double workingSetMb) =>
        new(
            new FakeSampler(workingSetMb),
            new ResourceMonitorOptions { MemoryLimitMb = memoryLimitMb, WarningPercent = warning, CriticalPercent = critical },
            NullLogger<ResourceMonitor>.Instance);

    /// <summary>所定のワーキングセットを返す偽サンプラー。</summary>
    private sealed class FakeSampler(double workingSetMb) : IProcessSampler
    {
        public double WorkingSetMb { get; set; } = workingSetMb;

        public ResourceSample Sample() =>
            new(WorkingSetMb, 12.5, 8, 1_000_000_000, DateTimeOffset.UtcNow);
    }
}
