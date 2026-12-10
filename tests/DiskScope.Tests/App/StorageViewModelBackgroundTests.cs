using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using DiskScope.App.Services;
using DiskScope.App.ViewModels;
using DiskScope.Storage;

namespace DiskScope.Tests.App;

public sealed class StorageViewModelBackgroundTests
{
    [Fact]
    public void LoadIndex_OnUiThread_PublishesListsAfterBackgroundCompute()
    {
        DispatcherTestHost.Run(async () =>
        {
            Assert.IsType<DispatcherSynchronizationContext>(SynchronizationContext.Current);
            var vm = new StorageViewModel(new FakeShell(), readDrives: () => Array.Empty<DriveSnapshot>());

            vm.LoadIndex(BuildIndex());

            // The continuation cannot run before we yield, so the lists are not computed inline.
            Assert.Single(vm.RootNodes);
            Assert.Empty(vm.LargestFiles);
            Assert.Empty(vm.Extensions);

            await vm.PendingRebuild;

            Assert.Equal(
                new[] { "C:\\data\\a.bin", "C:\\data\\sub\\d.bin", "C:\\data\\sub\\c.bin", "C:\\data\\b.bin" },
                vm.LargestFiles.Select(r => r.Path).ToArray());
            Assert.NotEmpty(vm.Extensions);
        });
    }

    [Fact]
    public void SupersededRebuild_IsDropped()
    {
        DispatcherTestHost.Run(async () =>
        {
            var vm = new StorageViewModel(new FakeShell(), readDrives: () => Array.Empty<DriveSnapshot>());
            var other = new NodeIndexBuilder();
            int root = other.AddRoot("D:\\other");
            other.Add(root, "y.bin", NodeKind.File, FileAttributes.Normal, 7, 0, 0, 0);

            vm.LoadIndex(BuildIndex());
            Task first = vm.PendingRebuild;
            vm.LoadIndex(other.Build());
            await Task.WhenAll(first, vm.PendingRebuild);

            Assert.Equal(new[] { "D:\\other\\y.bin" }, vm.LargestFiles.Select(r => r.Path).ToArray());
        });
    }

    [Fact]
    public void SizeSwitch_ClearsRowsOfOtherKindUntilRecomputed()
    {
        DispatcherTestHost.Run(async () =>
        {
            var vm = new StorageViewModel(new FakeShell(), readDrives: () => Array.Empty<DriveSnapshot>());
            vm.LoadIndex(BuildIndex());
            await vm.PendingRebuild;

            vm.IsAllocated = true;

            Assert.Empty(vm.LargestFiles);
            await vm.PendingRebuild;
            Assert.Equal("C:\\data\\b.bin", vm.LargestFiles[0].Path);
            Assert.Equal(8192L, vm.LargestFiles[0].Size);
        });
    }

    private static NodeIndex BuildIndex()
    {
        var builder = new NodeIndexBuilder();
        int root = builder.AddRoot("C:\\data");
        builder.Add(root, "a.bin", NodeKind.File, FileAttributes.Normal, 10000, 4096, 0, 0);
        builder.Add(root, "b.bin", NodeKind.File, FileAttributes.Normal, 100, 8192, 0, 0);
        int sub = builder.Add(root, "sub", NodeKind.Directory, FileAttributes.Directory, 0, 0, 0, 0);
        builder.Add(sub, "c.bin", NodeKind.File, FileAttributes.Normal, 5000, 1024, 0, 0);
        builder.Add(sub, "d.bin", NodeKind.File, FileAttributes.Normal, 6000, 1024, 0, 0);
        return builder.Build();
    }

    private sealed class FakeShell : IShellActions
    {
        public void CopyText(string text)
        {
        }

        public void ShowInExplorer(string path)
        {
        }

        public string? AskSavePath(string suggestedFileName) => null;
    }
}
