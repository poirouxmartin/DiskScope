using DiskScope.Core;
using DiskScope.Widget;

namespace DiskScope.Tests.Widget;

public sealed class WidgetSnapshotTests
{
    [Fact]
    public void From_MapsHeadlineMetrics()
    {
        WidgetSnapshot s = WidgetSnapshot.From(
        [
            MetricValue.Derived(MetricIds.CpuTotal, 12.5),
            MetricValue.Measured(MetricIds.MemPhysicalTotal, 32.0 * 1024 * 1024 * 1024),
            MetricValue.Derived(MetricIds.MemPhysicalUsed, 24.0 * 1024 * 1024 * 1024),
            MetricValue.Derived(MetricIds.DiskActive, 100),
            MetricValue.Derived(MetricIds.DiskRead, 1024),
            MetricValue.Derived(MetricIds.DiskWrite, 2048),
        ]);

        Assert.Equal(12.5, s.Cpu);
        Assert.Equal(75.0, s.Ram);
        Assert.Equal(100, s.Disk);
        Assert.Equal(1024, s.DiskReadBytesPerSec);
        Assert.Equal(2048, s.DiskWriteBytesPerSec);
        Assert.Null(s.Gpu);
    }

    [Fact]
    public void From_GpuIsBusiestAdapter_EnginesAndAdaptersNotSummed()
    {
        WidgetSnapshot s = WidgetSnapshot.From(
        [
            MetricValue.Derived("gpu.0.util", 30),
            MetricValue.Derived("gpu.0.engine.3d", 30),
            MetricValue.Derived("gpu.1.util", 45),
            MetricValue.Derived("gpu.1.engine.copy", 99),
            MetricValue.Unavailable("gpu.2.util"),
        ]);

        Assert.Equal(45, s.Gpu);
    }

    [Fact]
    public void From_UnavailableOrMissingSources_StayUnknownNeverZero()
    {
        WidgetSnapshot s = WidgetSnapshot.From(
        [
            MetricValue.Unavailable(MetricIds.CpuTotal),
            MetricValue.Unavailable("gpu.0.util"),
            MetricValue.Measured(MetricIds.MemPhysicalTotal, 0),
            MetricValue.Derived(MetricIds.MemPhysicalUsed, 0),
        ]);

        Assert.Null(s.Cpu);
        Assert.Null(s.Gpu);
        Assert.Null(s.Ram);
        Assert.Null(s.Disk);
    }

    [Fact]
    public void Rows_UnknownFiguresHaveNoDetail_DiskDetailShowsRates()
    {
        WidgetRow[] unknown = WidgetRow.From(new WidgetSnapshot(null, null, null, null, null, null, null, null));
        Assert.Equal(4, unknown.Length);
        Assert.All(unknown, r => Assert.Null(r.Percent));
        Assert.All(unknown, r => Assert.Equal("", r.Detail));

        WidgetRow disk = WidgetRow.From(new WidgetSnapshot(null, null, null, null, null, 50, 1024 * 1024, 3 * 1024 * 1024))[3];
        Assert.Contains("1.0 MB/s", disk.Detail, StringComparison.Ordinal);
        Assert.Contains("3.0 MB/s", disk.Detail, StringComparison.Ordinal);
    }
}

public sealed class WidgetFormatTests
{
    [Theory]
    [InlineData(null, "–")]
    [InlineData(0.0, "0%")]
    [InlineData(49.5, "50%")]
    [InlineData(99.6, "100%")]
    [InlineData(130.0, "100%")]
    [InlineData(-3.0, "0%")]
    public void Percent_RoundsClampsAndShowsUnknown(double? value, string expected) =>
        Assert.Equal(expected, WidgetFormat.Percent(value));

    [Theory]
    [InlineData(null, LoadLevel.Unknown)]
    [InlineData(0.0, LoadLevel.Normal)]
    [InlineData(74.9, LoadLevel.Normal)]
    [InlineData(75.0, LoadLevel.High)]
    [InlineData(89.9, LoadLevel.High)]
    [InlineData(90.0, LoadLevel.Critical)]
    [InlineData(100.0, LoadLevel.Critical)]
    public void Level_Thresholds(double? value, LoadLevel expected) => Assert.Equal(expected, WidgetFormat.Level(value));

    [Fact]
    public void Fraction_ClampsAndUnknownIsEmpty()
    {
        Assert.Equal(0, WidgetFormat.Fraction(null));
        Assert.Equal(0.42, WidgetFormat.Fraction(42), 6);
        Assert.Equal(1, WidgetFormat.Fraction(250));
    }

    [Theory]
    [InlineData(null, "–")]
    [InlineData(512.0, "512 B")]
    [InlineData(1536.0, "1.5 KB")]
    [InlineData(31.7 * 1024 * 1024 * 1024, "31.7 GB")]
    public void Bytes_BinaryUnitsInvariantCulture(double? value, string expected) => Assert.Equal(expected, WidgetFormat.Bytes(value));

    [Fact]
    public void Rate_AppendsPerSecondOnlyWhenKnown()
    {
        Assert.Equal("2.0 MB/s", WidgetFormat.Rate(2 * 1024 * 1024));
        Assert.Equal("–", WidgetFormat.Rate(null));
    }
}

public sealed class WidgetSettingsTests
{
    [Fact]
    public void FormatParse_RoundTrip()
    {
        var state = new WidgetState(-1200, 40, WidgetLayout.Graphs);
        Assert.Equal("-1200;40;Graphs", WidgetSettings.Format(state));
        Assert.Equal(state, WidgetSettings.Parse(WidgetSettings.Format(state)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("10;20")]
    [InlineData("10;20;Strip;x")]
    [InlineData("a;20;Strip")]
    [InlineData("10;20;Bogus")]
    [InlineData("10;20;7")]
    [InlineData("10.5;20;Strip")]
    public void Parse_InvalidMeansDefaults(string? text) => Assert.Null(WidgetSettings.Parse(text));

    [Fact]
    public void DefaultLayout_IsGraphs() => Assert.Equal(WidgetLayout.Graphs, WidgetSettings.DefaultLayout);

    [Fact]
    public void LoadSave_UsesFileAndToleratesMissingFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "DiskScope.Tests", Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "widget.txt");
        try
        {
            Assert.Null(WidgetSettings.Load(path));
            WidgetSettings.Save(path, new WidgetState(5, 6, WidgetLayout.Strip));
            Assert.Equal(new WidgetState(5, 6, WidgetLayout.Strip), WidgetSettings.Load(path));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Clamp_PositionOnUnpluggedMonitor_ComesBackOnScreen()
    {
        // Virtual screen: a monitor left of the primary, from x = -1920 to 1920.
        Assert.Equal((1920 - 300, 1080 - 40), WidgetSettings.Clamp(5000, 3000, 300, 40, -1920, 0, 3840, 1080));
        Assert.Equal((-1920, 0), WidgetSettings.Clamp(-9000, -50, 300, 40, -1920, 0, 3840, 1080));
        Assert.Equal((-1500, 200), WidgetSettings.Clamp(-1500, 200, 300, 40, -1920, 0, 3840, 1080));
    }

    [Fact]
    public void Clamp_WindowLargerThanScreen_SticksToTopLeft() =>
        Assert.Equal((0, 0), WidgetSettings.Clamp(100, 100, 5000, 5000, 0, 0, 1920, 1080));
}

public sealed class MetricHistoryTests
{
    [Fact]
    public void StartsUnknown_KeepsOrderOldestToNewest_AndWraps()
    {
        var h = new MetricHistory(3);
        Assert.True(double.IsNaN(h[0]) && double.IsNaN(h[1]) && double.IsNaN(h[2]));

        h.Push(10);
        h.Push(null);
        h.Push(30);
        h.Push(140);

        Assert.True(double.IsNaN(h[0]));
        Assert.Equal(30, h[1]);
        Assert.Equal(100, h[2]);
    }

    [Fact]
    public void CapacityBelowTwo_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => new MetricHistory(1));
}

public sealed class WidgetSamplerTests
{
    /// <summary>Integration: the real collectors on this machine. Memory always has a source (GlobalMemoryStatusEx);
    /// CPU needs two rounds for its delta.</summary>
    [Fact]
    public void Sampler_PublishesRealSnapshots_CpuAfterSecondRound()
    {
        var snapshots = new List<WidgetSnapshot>();
        using var two = new ManualResetEventSlim();
        using (var sampler = new WidgetSampler(
            s =>
            {
                lock (snapshots)
                {
                    snapshots.Add(s);
                    if (snapshots.Count >= 2)
                    {
                        two.Set();
                    }
                }
            },
            TimeSpan.FromMilliseconds(200)))
        {
            sampler.Start();
            Assert.True(two.Wait(TimeSpan.FromSeconds(30)), "the sampler did not publish two snapshots");
        }

        lock (snapshots)
        {
            Assert.Null(snapshots[0].Cpu);
            Assert.NotNull(snapshots[1].Cpu);
            Assert.InRange(snapshots[1].Ram!.Value, 0.1, 100);
        }
    }
}
