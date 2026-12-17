using DiskScope.Core;
using DiskScope.Monitoring;
using DiskScope.Monitoring.CpuRam;
using DiskScope.Monitoring.Gpu;

namespace DiskScope.Widget;

/// <summary>
/// Runs the four existing collectors on one background thread at a fixed interval and hands each round to
/// <paramref name="publish"/> as a <see cref="WidgetSnapshot"/>. A single sequential loop, not the app's
/// MonitoringScheduler (one loop per collector), keeps the widget at one extra thread. A failing collector only
/// makes its own figure unknown; the loop never touches WPF objects.
/// </summary>
public sealed class WidgetSampler(Action<WidgetSnapshot> publish, TimeSpan interval) : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private Thread? _thread;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Widget sampler", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _cts.Dispose();
    }

    private void Run()
    {
        // Collectors are built on the sampling thread: the GPU one enumerates DXGI adapters and opens PDH queries,
        // which would otherwise delay the first paint.
        IMetricCollector[] collectors = [new CpuCollector(), new MemoryCollector(), Safe(() => new GpuCollector()), Safe(() => new DiskActivityCollector())];
        CancellationToken token = _cts.Token;
        try
        {
            var values = new List<MetricValue>(64);
            using var timer = new PeriodicTimer(interval);
            do
            {
                values.Clear();
                foreach (IMetricCollector c in collectors)
                {
                    try
                    {
                        values.AddRange(c.Collect(token).Values);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Its metrics are absent from this round, so their figures show as unknown.
                    }
                }

                publish(WidgetSnapshot.From(values));
            }
            while (timer.WaitForNextTickAsync(token).AsTask().GetAwaiter().GetResult());
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            foreach (IDisposable d in collectors.OfType<IDisposable>())
            {
                d.Dispose();
            }
        }
    }

    private static IMetricCollector Safe(Func<IMetricCollector> create)
    {
        try
        {
            return create();
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            return new NullCollector();
        }
    }

    private sealed class NullCollector : IMetricCollector
    {
        public string Name => "None";

        public IReadOnlyList<MetricDescriptor> Metrics => [];

        public TimeSpan DefaultInterval => TimeSpan.FromSeconds(1);

        public CollectorAvailability CheckAvailability() => CollectorAvailability.NotAvailable("Failed to start");

        public CollectorResult Collect(CancellationToken cancellationToken) => new([], []);
    }
}
