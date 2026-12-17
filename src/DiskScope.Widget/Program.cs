namespace DiskScope.Widget;

/// <summary>
/// Entry point. Single instance per user session: a second launch exits at once and leaves the running widget alone.
/// Per-monitor DPI awareness is set before any window exists so text stays sharp on scaled displays.
/// </summary>
internal static class Program
{
    private static int Main()
    {
        using var instance = new Mutex(initiallyOwned: true, @"Local\DiskScope.Widget", out bool created);
        if (!created)
        {
            return 0;
        }

        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        try
        {
            return new WidgetHost().Run();
        }
        finally
        {
            instance.ReleaseMutex();
        }
    }
}
