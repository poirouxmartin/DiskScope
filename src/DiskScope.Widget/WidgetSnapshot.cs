using DiskScope.Core;

namespace DiskScope.Widget;

/// <summary>
/// The four headline figures of the widget, built from one round of collector values. Every field is null when its
/// source was unavailable (first sample of a rate counter, missing counters, failed call): null is shown as unknown,
/// never as 0.
/// </summary>
/// <param name="Cpu">Machine CPU usage, % (GetSystemTimes delta).</param>
/// <param name="Ram">Physical memory in use, % of total (total - available, as Task Manager).</param>
/// <param name="Gpu">Busiest engine of the busiest adapter, % (engines and adapters are never summed).</param>
/// <param name="Disk">Active time of all physical disks, % (100 - % Idle Time).</param>
public sealed record WidgetSnapshot(
    double? Cpu,
    double? Ram,
    double? RamUsedBytes,
    double? RamTotalBytes,
    double? Gpu,
    double? Disk,
    double? DiskReadBytesPerSec,
    double? DiskWriteBytesPerSec)
{
    public static WidgetSnapshot From(IEnumerable<MetricValue> values)
    {
        double? cpu = null, used = null, total = null, gpu = null, disk = null, read = null, write = null;
        foreach (MetricValue v in values)
        {
            switch (v.Id)
            {
                case MetricIds.CpuTotal: cpu = v.Value; break;
                case MetricIds.MemPhysicalUsed: used = v.Value; break;
                case MetricIds.MemPhysicalTotal: total = v.Value; break;
                case MetricIds.DiskActive: disk = v.Value; break;
                case MetricIds.DiskRead: read = v.Value; break;
                case MetricIds.DiskWrite: write = v.Value; break;
                default:
                    if (IsGpuUtilization(v.Id) && v.Value is { } g)
                    {
                        gpu = Math.Max(gpu ?? 0, g);
                    }

                    break;
            }
        }

        double? ram = used is { } u && total is { } t && t > 0 ? 100.0 * u / t : null;
        return new WidgetSnapshot(cpu, ram, used, total, gpu, disk, read, write);
    }

    // GpuCollector.UtilizationId(i) is "gpu.{i}.util".
    private static bool IsGpuUtilization(string id) =>
        id.StartsWith("gpu.", StringComparison.Ordinal) && id.EndsWith(".util", StringComparison.Ordinal);
}
