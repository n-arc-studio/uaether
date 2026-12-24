using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Uaether.Server;

namespace Uaether.Host;

/// <summary>プロセス／ホストのリソース 1 回分のサンプル。</summary>
/// <param name="WorkingSetMb">ワーキングセット [MB]。</param>
/// <param name="CpuPercent">CPU 使用率 [0-100]（全コア合計、初回は 0）。</param>
/// <param name="ThreadCount">スレッド数。</param>
/// <param name="DiskFreeBytes">データ領域の空きバイト数。</param>
/// <param name="SampledAt">サンプリング時刻（UTC）。</param>
public sealed record ResourceSample(
    double WorkingSetMb,
    double CpuPercent,
    int ThreadCount,
    long DiskFreeBytes,
    DateTimeOffset SampledAt);

/// <summary>プロセス／ディスクの生値を採取する抽象（テストで差し替え可能、→ Issue #28）。</summary>
public interface IProcessSampler
{
    /// <summary>1 回採取する。</summary>
    ResourceSample Sample();
}

/// <summary><see cref="Process"/> と <see cref="DriveInfo"/> から実値を採取する既定サンプラー。</summary>
public sealed class SystemProcessSampler : IProcessSampler
{
    private readonly string _diskPath;
    private TimeSpan _lastCpu;
    private long _lastTimestamp;

    /// <summary>サンプラーを作成する。</summary>
    /// <param name="diskPath">ディスク空きを計測するパス。既定はアプリ配置ドライブのルート。</param>
    public SystemProcessSampler(string? diskPath = null)
    {
        _diskPath = diskPath ?? Path.GetPathRoot(AppContext.BaseDirectory) ?? ".";
    }

    /// <inheritdoc />
    public ResourceSample Sample()
    {
        using var process = Process.GetCurrentProcess();
        var workingSetMb = process.WorkingSet64 / 1024.0 / 1024.0;
        var now = Stopwatch.GetTimestamp();
        var cpu = process.TotalProcessorTime;
        var cpuPercent = 0.0;
        if (_lastTimestamp != 0)
        {
            var elapsedCpu = (cpu - _lastCpu).TotalSeconds;
            var elapsedWall = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
            if (elapsedWall > 0)
            {
                cpuPercent = elapsedCpu / (elapsedWall * Environment.ProcessorCount) * 100.0;
            }
        }

        _lastCpu = cpu;
        _lastTimestamp = now;
        return new ResourceSample(workingSetMb, cpuPercent, process.Threads.Count, GetDiskFreeBytes(), DateTimeOffset.UtcNow);
    }

    private long GetDiskFreeBytes()
    {
        try
        {
            var drive = new DriveInfo(_diskPath);
            return drive.IsReady ? drive.AvailableFreeSpace : 0L;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or DirectoryNotFoundException)
        {
            return 0L;
        }
    }
}

/// <summary><c>Uaether:Diagnostics</c> の設定（→ DESIGN.md §12.1 / Issue #28）。</summary>
public sealed class ResourceMonitorOptions
{
    /// <summary>ワーキングセットの上限 [MB]。0 以下で Backpressure を無効化する。</summary>
    public int MemoryLimitMb { get; set; }

    /// <summary>警告水位 [%]。既定 75。</summary>
    public double WarningPercent { get; set; } = 75.0;

    /// <summary>危険水位 [%]。既定 90。</summary>
    public double CriticalPercent { get; set; } = 90.0;

    /// <summary>サンプリング間隔 [ms]。0 以下でタイマー起動しない（手動 <c>SampleOnce</c> のみ）。</summary>
    public int SampleIntervalMs { get; set; } = 5000;
}

/// <summary>
/// プロセス／ホストのリソースを継続監視し、水位に応じて Backpressure を発動する（→ DESIGN.md §12.1 / Issue #28）。
/// <see cref="IResourceGuard"/> としてノードマネージャーに供給し、警告で Sampling 間隔を 1.5 倍、
/// 危険で新規 MonitoredItem を拒否する。水位変化はイベント化する。
/// </summary>
public sealed class ResourceMonitor : IResourceGuard, IHostedService, IDisposable
{
    private static readonly Action<ILogger, int, int, double, Exception?> LevelChangedLog =
        LoggerMessage.Define<int, int, double>(
            LogLevel.Warning,
            new EventId(20, "BackpressureLevel"),
            "Backpressure level changed {From} -> {To} (memory usage {UsagePercent:F1}%).");
    private static readonly Action<ILogger, string, Exception?> SampleFailedLog =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            new EventId(21, "ResourceSampleFailed"),
            "Resource sample failed: {Message}");

    private readonly IProcessSampler _sampler;
    private readonly ResourceMonitorOptions _options;
    private readonly ILogger<ResourceMonitor> _logger;
    private readonly object _sync = new();
    private Timer? _timer;
    private BackpressureLevel _level = BackpressureLevel.Normal;
    private ResourceSample? _latest;

    /// <summary>リソースモニターを作成する。</summary>
    /// <param name="sampler">生値サンプラー。</param>
    /// <param name="options">水位設定。</param>
    /// <param name="logger">ロガー。</param>
    public ResourceMonitor(IProcessSampler sampler, ResourceMonitorOptions options, ILogger<ResourceMonitor> logger)
    {
        _sampler = sampler ?? throw new ArgumentNullException(nameof(sampler));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public BackpressureLevel Level
    {
        get
        {
            lock (_sync)
            {
                return _level;
            }
        }
    }

    /// <inheritdoc />
    public double SamplingIntervalMultiplier => Level >= BackpressureLevel.Warning ? 1.5 : 1.0;

    /// <inheritdoc />
    public bool RejectNewMonitoredItems => Level == BackpressureLevel.Critical;

    /// <summary>直近のサンプル（未採取なら null）。</summary>
    public ResourceSample? LatestSample
    {
        get
        {
            lock (_sync)
            {
                return _latest;
            }
        }
    }

    /// <summary>メモリ使用率 [%]。上限未設定時は 0。</summary>
    public double MemoryUsagePercent
    {
        get
        {
            var sample = LatestSample;
            if (sample is null || _options.MemoryLimitMb <= 0)
            {
                return 0.0;
            }

            return sample.WorkingSetMb / _options.MemoryLimitMb * 100.0;
        }
    }

    /// <summary>1 回採取して水位を再計算する（水位変化をログする）。テストからも直接呼べる。</summary>
    public ResourceSample SampleOnce()
    {
        var sample = _sampler.Sample();
        lock (_sync)
        {
            _latest = sample;
            var newLevel = ComputeLevel(sample);
            if (newLevel != _level)
            {
                var from = _level;
                _level = newLevel;
                LevelChangedLog(_logger, (int)from, (int)newLevel, UsagePercentUnsafe(sample), null);
            }
        }

        return sample;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_timer is not null || _options.SampleIntervalMs <= 0)
        {
            return Task.CompletedTask;
        }

        _timer = new Timer(
            _ =>
            {
                try
                {
                    SampleOnce();
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
                {
                    SampleFailedLog(_logger, ex.Message, null);
                }
            },
            null,
            _options.SampleIntervalMs,
            _options.SampleIntervalMs);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _timer?.Dispose();
        _timer = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _timer?.Dispose();
        GC.SuppressFinalize(this);
    }

    private BackpressureLevel ComputeLevel(ResourceSample sample)
    {
        if (_options.MemoryLimitMb <= 0)
        {
            return BackpressureLevel.Normal;
        }

        var percent = UsagePercentUnsafe(sample);
        if (percent >= _options.CriticalPercent)
        {
            return BackpressureLevel.Critical;
        }

        return percent >= _options.WarningPercent ? BackpressureLevel.Warning : BackpressureLevel.Normal;
    }

    private double UsagePercentUnsafe(ResourceSample sample) =>
        _options.MemoryLimitMb <= 0 ? 0.0 : sample.WorkingSetMb / _options.MemoryLimitMb * 100.0;
}
