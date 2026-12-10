using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DiskScope.App.Controls;
using DiskScope.Storage;

namespace DiskScope.Tests.App;

public sealed class TreemapControlTests
{
    [Fact]
    public void IndexChange_LaysOutOffTheCallingStack()
    {
        DispatcherTestHost.Run(async () =>
        {
            var control = new TreemapControl();
            Size(control, 400, 300);

            control.Index = BuildIndex("C:\\t");

            Assert.Empty(control.Items);
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;

            Assert.NotEmpty(control.Items);
            Assert.Equal(400, control.Items[0].Rect.Width);
            Assert.Equal(300, control.Items[0].Rect.Height);
        });
    }

    [Fact]
    public void HitTest_IgnoresLayoutOfPreviousIndex()
    {
        DispatcherTestHost.Run(async () =>
        {
            var control = new TreemapControl();
            Size(control, 400, 300);
            control.Index = BuildIndex("C:\\t");
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;

            control.Index = BuildIndex("C:\\u");

            Assert.Equal(-1, control.HitTestCurrent(new Point(200, 150)));
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;
            Assert.True(control.HitTestCurrent(new Point(200, 150)) >= 0);
        });
    }

    [Fact]
    public void Resize_RelayoutsAfterDebounceAndStretchesMeanwhile()
    {
        DispatcherTestHost.Run(async () =>
        {
            var control = new TreemapControl();
            Size(control, 400, 300);
            control.Index = BuildIndex("C:\\t");
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;

            Size(control, 800, 600);

            Assert.Equal(400, control.Items[0].Rect.Width);
            Assert.True(control.HitTestCurrent(new Point(790, 590)) >= 0);

            await Task.Delay(400);
            await control.PendingLayout;

            Assert.Equal(800, control.Items[0].Rect.Width);
        });
    }

    [Fact]
    public void FirstSize_LaysOutWithoutDebounce()
    {
        DispatcherTestHost.Run(async () =>
        {
            var control = new TreemapControl();
            control.Index = BuildIndex("C:\\t");
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;
            Assert.Empty(control.Items);

            Size(control, 400, 300);
            await Dispatcher.Yield(DispatcherPriority.Background);
            await control.PendingLayout;

            Assert.NotEmpty(control.Items);
            Assert.Equal(400, control.Items[0].Rect.Width);
        });
    }

    private static void Size(TreemapControl control, double width, double height)
    {
        control.Measure(new Size(width, height));
        control.Arrange(new Rect(0, 0, width, height));
        control.UpdateLayout();
    }

    private static NodeIndex BuildIndex(string rootPath)
    {
        var builder = new NodeIndexBuilder();
        int root = builder.AddRoot(rootPath);
        int dir = builder.Add(root, "a", NodeKind.Directory, FileAttributes.Directory, 0, 0, 0, 0);
        builder.Add(dir, "f1.bin", NodeKind.File, FileAttributes.Normal, 1000, 1000, 0, 0);
        builder.Add(dir, "f2.bin", NodeKind.File, FileAttributes.Normal, 3000, 3000, 0, 0);
        builder.Add(root, "b.bin", NodeKind.File, FileAttributes.Normal, 2000, 2000, 0, 0);
        return builder.Build();
    }
}
