using System.Globalization;
using System.Text;

namespace Uaether.Host;

/// <summary>Prometheus 形式のメトリクスをレンダリングする（→ DESIGN.md §12.1 / Issue #28）。</summary>
public static class MetricsRenderer
{
    /// <summary><c>/metrics</c> 用の本文（Prometheus text format 0.0.4）を生成する。</summary>
    /// <param name="backend">診断を取得するバックエンド。</param>
    /// <param name="monitor">リソース水位のモニター。</param>
    public static string Render(UaetherBackend backend, ResourceMonitor monitor)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(monitor);

        var d = backend.GetDiagnostics();
        var sample = monitor.LatestSample;
        var uptime = DateTimeOffset.UtcNow - d.StartTime;
        var sb = new StringBuilder();
        Append(sb, "uaether_up", "Process is running (1).", 1);
        Append(sb, "uaether_uptime_seconds", "Process uptime in seconds.", uptime.TotalSeconds);
        Append(sb, "uaether_device_online", "Connected devices.", d.DeviceOnline);
        Append(sb, "uaether_device_total", "Configured devices.", d.DeviceTotal);
        Append(sb, "uaether_node_count", "Address space node count.", d.NodeCount);
        Append(sb, "uaether_sessions", "Active OPC UA sessions.", d.SessionCount);
        Append(sb, "uaether_monitored_items", "Active monitored items.", d.MonitoredItemCount);
        Append(sb, "uaether_working_set_bytes", "Process working set in bytes.", d.WorkingSetMb * 1024.0 * 1024.0);
        Append(sb, "uaether_cpu_usage_ratio", "CPU usage ratio (0-1) across all cores.", (sample?.CpuPercent ?? 0.0) / 100.0);
        Append(sb, "uaether_thread_count", "Process thread count.", sample?.ThreadCount ?? 0);
        Append(sb, "uaether_disk_free_bytes", "Free bytes on the data drive.", sample?.DiskFreeBytes ?? 0L);
        Append(sb, "uaether_memory_usage_ratio", "Working set divided by configured memory limit (0-1).", monitor.MemoryUsagePercent / 100.0);
        Append(sb, "uaether_backpressure_level", "Backpressure level: 0 normal, 1 warning, 2 critical.", (int)monitor.Level);
        return sb.ToString();
    }

    private static void Append(StringBuilder sb, string name, string help, double value)
    {
        sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
        sb.Append("# TYPE ").Append(name).Append(" gauge\n");
        sb.Append(name).Append(' ').Append(value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
    }
}
