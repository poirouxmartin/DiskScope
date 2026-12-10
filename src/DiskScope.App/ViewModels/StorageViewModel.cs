using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DiskScope.App.Formatting;
using DiskScope.App.Localization;
using DiskScope.App.Services;
using DiskScope.Storage;
using DiskScope.Scanner;
using DiskScope.Scanner.Standard;

namespace DiskScope.App.ViewModels;

public sealed class StorageViewModel : ObservableObject
{
    private const int MaxErrorsInSummary = 20;
    private const int MaxLargestFiles = 1000;

    // First provisional tree after 2 s; the engine doubles the delay after each one (see ScanOptions).
    private static readonly TimeSpan PartialResultDelay = TimeSpan.FromSeconds(2);

    private readonly IShellActions _shell;
    private readonly Func<IReadOnlyList<DriveSnapshot>> _readDrives;
    private string _rootPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private bool _isScanning;
    private string _statusText = Loc.Get("Storage_Ready");
    private string _summary = string.Empty;
    private CancellationTokenSource? _cts;
    private NodeIndex? _index;
    private SizeKind _sizeKind = SizeKind.Logical;
    private bool _isLogical = true;
    private bool _isAllocated;
    private ObservableCollection<NodeViewModel> _rootNodes = new();
    private ObservableCollection<FileRowViewModel> _largestFiles = new();
    private ObservableCollection<ExtensionRowViewModel> _extensions = new();
    private SizeKind _listsKind = SizeKind.Logical;
    private int _listsVersion;
    private int _treemapRootId;
    private int _selectedNodeId = -1;
    private NodeViewModel? _revealedNode;

    public StorageViewModel(IShellActions? shell = null, Func<IReadOnlyList<DriveSnapshot>>? readDrives = null)
    {
        _shell = shell ?? new ShellActions();
        _readDrives = readDrives ?? DriveCardViewModel.ReadSystemDrives;

        ScanCommand = new AsyncRelayCommand(
            ScanAsync,
            ex => StatusText = Loc.Format("Storage_ScanFailed", ex.Message),
            () => !IsScanning);

        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsScanning);

        ExportCsvCommand = new AsyncRelayCommand(
            () =>
            {
                Task export = ExportCsvAsync();
                PendingExport = export;
                return export;
            },
            ex => StatusText = Loc.Format("Common_ExportFailed", ex.Message),
            () => _index is not null && !IsScanning);

        CopyPathCommand = new ParameterCommand(CopyPath);
        OpenInExplorerCommand = new ParameterCommand(OpenInExplorer);
        Search = new SearchViewModel(() => _index, () => SizeKind);

        AnalyzeDriveCommand = new ParameterCommand(p =>
        {
            if (p is DriveCardViewModel drive && !IsScanning)
            {
                StartScan(drive.RootPath);
            }
        });
        ChooseFolderCommand = new ParameterCommand(_ =>
        {
            if (IsScanning)
            {
                return;
            }

            string? folder = _shell.AskFolder(RootPath);
            if (!string.IsNullOrEmpty(folder))
            {
                StartScan(folder);
            }
        });
        RefreshDrives();
    }

    /// <summary>Drives offered on the start screen, before any scan.</summary>
    public ObservableCollection<DriveCardViewModel> Drives { get; } = new();

    public ICommand AnalyzeDriveCommand { get; }

    public ICommand ChooseFolderCommand { get; }

    /// <summary>True until a first scan starts: the view shows the drive cards instead of empty panels.</summary>
    public bool ShowStartScreen => _index is null && !IsScanning;

    public void RefreshDrives()
    {
        Drives.Clear();
        foreach (DriveSnapshot drive in _readDrives())
        {
            Drives.Add(new DriveCardViewModel(drive));
        }
    }

    private void StartScan(string path)
    {
        RootPath = path;
        if (ScanCommand.CanExecute(null))
        {
            ScanCommand.Execute(null);
        }
    }

    public string RootPath
    {
        get => _rootPath;
        set => SetProperty(ref _rootPath, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                ScanCommand.RaiseCanExecuteChanged();
                CancelCommand.RaiseCanExecuteChanged();
                ExportCsvCommand.RaiseCanExecuteChanged();
                RaisePropertyChanged(nameof(ShowStartScreen));
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public SizeKind SizeKind
    {
        get => _sizeKind;
        set
        {
            if (!SetProperty(ref _sizeKind, value))
            {
                return;
            }

            SetProperty(ref _isLogical, value == SizeKind.Logical);
            SetProperty(ref _isAllocated, value == SizeKind.Allocated);
            Rebuild();
        }
    }

    public bool IsLogical
    {
        get => _isLogical;
        set
        {
            if (value)
            {
                SizeKind = SizeKind.Logical;
            }
        }
    }

    public bool IsAllocated
    {
        get => _isAllocated;
        set
        {
            if (value)
            {
                SizeKind = SizeKind.Allocated;
            }
        }
    }

    public ObservableCollection<NodeViewModel> RootNodes
    {
        get => _rootNodes;
        private set => SetProperty(ref _rootNodes, value);
    }

    public ObservableCollection<FileRowViewModel> LargestFiles
    {
        get => _largestFiles;
        private set => SetProperty(ref _largestFiles, value);
    }

    public ObservableCollection<ExtensionRowViewModel> Extensions
    {
        get => _extensions;
        private set => SetProperty(ref _extensions, value);
    }

    public AsyncRelayCommand ScanCommand { get; }

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>Set by <see cref="ExportCsvCommand"/> so tests can await the export.</summary>
    public Task? PendingExport { get; private set; }

    /// <summary>Completes when the lists of the latest rebuild are published (tests and the benchmark await it).</summary>
    public Task PendingRebuild { get; private set; } = Task.CompletedTask;

    public ICommand CopyPathCommand { get; }

    public ICommand OpenInExplorerCommand { get; }

    public SearchViewModel Search { get; }

    public NodeIndex? Index => _index;

    public int TreemapRootId
    {
        get => _treemapRootId;
        set => SetProperty(ref _treemapRootId, value);
    }

    public int SelectedNodeId
    {
        get => _selectedNodeId;
        set
        {
            if (SetProperty(ref _selectedNodeId, value) && value >= 0)
            {
                RevealNode(value);
            }
        }
    }

    public void LoadIndex(NodeIndex index)
    {
        SetProperty(ref _index, index, nameof(Index));
        RaisePropertyChanged(nameof(ShowStartScreen));
        TreemapRootId = 0;
        Rebuild();
        ExportCsvCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Expands the ancestors of <paramref name="id"/> in the tree and selects its node. No-op if not found.</summary>
    public void RevealNode(int id)
    {
        NodeIndex? index = _index;
        if (index is null || id < 0 || id >= index.Count)
        {
            return;
        }

        // Target first, then ancestors up to (excluding) the root; walked root-first below.
        var chain = new List<int>();
        for (int current = id; current != NodeIndex.RootId; current = index.GetParent(current))
        {
            chain.Add(current);
        }

        NodeViewModel node = RootNodes[0];
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            node.IsExpanded = true;
            NodeViewModel? child = node.Children.FirstOrDefault(c => c.Id == chain[i]);
            if (child is null)
            {
                return;
            }

            node = child;
        }

        if (_revealedNode is not null)
        {
            _revealedNode.IsSelected = false;
        }

        node.IsSelected = true;
        _revealedNode = node;
    }

    private void Rebuild()
    {
        NodeIndex? index = _index;
        if (index is null)
        {
            return;
        }

        // The tree is cheap (only the expanded path is materialized) and stays synchronous.
        TreeState previous = CaptureTreeState();
        var root = new NodeViewModel(index, NodeIndex.RootId, _sizeKind, parentTotal: 0);
        root.IsExpanded = true;
        RestoreTreeState(index, root, previous);
        RootNodes = new ObservableCollection<NodeViewModel> { root };

        SizeKind kind = _sizeKind;
        if (kind != _listsKind)
        {
            // Rows of the other size kind must not stay on screen while the new ones are computed.
            LargestFiles = new ObservableCollection<FileRowViewModel>();
            Extensions = new ObservableCollection<ExtensionRowViewModel>();
            _listsKind = kind;
        }

        int version = ++_listsVersion;
        if (SynchronizationContext.Current is DispatcherSynchronizationContext)
        {
            PendingRebuild = RefreshListsInBackgroundAsync(index, kind, version);
        }
        else
        {
            ApplyLists(ComputeLists(index, kind), version);
            PendingRebuild = Task.CompletedTask;
        }

        _ = Search.RefreshAsync();
    }

    private sealed record ListsResult(
        ObservableCollection<FileRowViewModel> LargestFiles,
        ObservableCollection<ExtensionRowViewModel> Extensions);

    /// <summary>
    /// Largest files and extension stats: O(N) over the index (140 ms on 5M nodes, see docs/benchmarks/RESULTS.md).
    /// Pure reads of an immutable index, so it may run on any thread.
    /// </summary>
    private static ListsResult ComputeLists(NodeIndex index, SizeKind kind)
    {
        var largest = new ObservableCollection<FileRowViewModel>(
            index.GetLargestFiles(MaxLargestFiles, kind).Select(id => ToFileRow(index, id, kind)));

        long rootTotal = index.GetTotalSize(NodeIndex.RootId, kind);
        var extensions = new ObservableCollection<ExtensionRowViewModel>(
            ExtensionStats.Compute(index, kind).Select(stat => ToExtensionRow(stat, rootTotal)));

        return new ListsResult(largest, extensions);
    }

    // On the WPF UI thread the lists are computed on the thread pool, and the await resumes on the dispatcher.
    // Without a dispatcher (unit tests, benchmark harness) there is no UI to keep responsive: ComputeLists runs inline.
    private async Task RefreshListsInBackgroundAsync(NodeIndex index, SizeKind kind, int version)
    {
        ListsResult result = await Task.Run(() => ComputeLists(index, kind));
        ApplyLists(result, version);
    }

    // A newer Rebuild (partial result, final index, size switch) supersedes this one: its rows are dropped.
    private void ApplyLists(ListsResult result, int version)
    {
        if (version == _listsVersion)
        {
            LargestFiles = result.LargestFiles;
            Extensions = result.Extensions;
        }
    }

    private sealed record TreeState(string RootName, List<(int Id, string Name)> Expanded, (int Id, string Name)? Selected);

    /// <summary>Expanded and selected nodes of the current tree, in ascending id order (so parents come first).</summary>
    private TreeState CaptureTreeState()
    {
        var expanded = new List<(int Id, string Name)>();
        (int, string)? selected = null;
        if (RootNodes.Count == 0)
        {
            return new TreeState(string.Empty, expanded, selected);
        }

        var pending = new Stack<NodeViewModel>();
        pending.Push(RootNodes[0]);
        while (pending.Count > 0)
        {
            NodeViewModel node = pending.Pop();
            if (node.IsSelected)
            {
                selected = (node.Id, node.Name);
            }

            if (!node.IsExpanded || !node.ChildrenLoaded)
            {
                continue;
            }

            expanded.Add((node.Id, node.Name));
            foreach (NodeViewModel child in node.Children)
            {
                pending.Push(child);
            }
        }

        expanded.Sort((a, b) => a.Id.CompareTo(b.Id));
        return new TreeState(RootNodes[0].Name, expanded, selected);
    }

    /// <summary>
    /// Re-expands and reselects the nodes of <paramref name="state"/> in a rebuilt tree. Node ids are stable
    /// within one scan (the builder is append-only), so a partial snapshot, the final index and a size switch
    /// keep the user's place. A node is restored only if the same id carries the same name and its parent was
    /// restored too; anything else (another scan, another root) is dropped silently.
    /// </summary>
    private static void RestoreTreeState(NodeIndex index, NodeViewModel root, TreeState state)
    {
        if (!string.Equals(state.RootName, root.Name, StringComparison.Ordinal))
        {
            return;
        }

        var restored = new Dictionary<int, NodeViewModel> { [NodeIndex.RootId] = root };
        foreach ((int id, string name) in state.Expanded)
        {
            if (Find(id, name) is { } node)
            {
                node.IsExpanded = true;
                restored[id] = node;
            }
        }

        if (state.Selected is { } selected && Find(selected.Id, selected.Name) is { } selectedNode)
        {
            selectedNode.IsSelected = true;
        }

        NodeViewModel? Find(int id, string name)
        {
            if (id == NodeIndex.RootId)
            {
                return root;
            }

            if (id >= index.Count || !index.GetName(id).SequenceEqual(name)
                || !restored.TryGetValue(index.GetParent(id), out NodeViewModel? parent))
            {
                return null;
            }

            return parent.Children.FirstOrDefault(c => c.Id == id);
        }
    }

    internal static FileRowViewModel ToFileRow(NodeIndex index, int id, SizeKind kind)
    {
        long size = index.GetTotalSize(id, kind);
        return new FileRowViewModel(id, index.GetFullPath(id), size, ByteFormatter.Format(size));
    }

    private static ExtensionRowViewModel ToExtensionRow(ExtensionStat stat, long rootTotal)
    {
        double percent = rootTotal > 0 ? stat.TotalSize * 100.0 / rootTotal : 0;
        return new ExtensionRowViewModel(
            stat.Extension,
            stat.FileCount,
            stat.TotalSize,
            ByteFormatter.Format(stat.TotalSize),
            FormattableString.Invariant($"{percent:F1} %"));
    }

    private void CopyPath(object? parameter)
    {
        if (TryGetFullPath(parameter, out string path))
        {
            try
            {
                _shell.CopyText(path);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Clipboard.SetText throws COMException when another process holds the clipboard.
                StatusText = Loc.Format("Storage_CopyFailed", ex.Message);
            }
        }
    }

    private void OpenInExplorer(object? parameter)
    {
        if (TryGetFullPath(parameter, out string path))
        {
            try
            {
                _shell.ShowInExplorer(path);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                StatusText = Loc.Format("Storage_ExplorerFailed", ex.Message);
            }
        }
    }

    private bool TryGetFullPath(object? parameter, out string path)
    {
        path = string.Empty;
        NodeIndex? index = _index;
        int? id = parameter switch
        {
            FileRowViewModel row => row.Id,
            NodeViewModel { IsPlaceholder: false } node => node.Id,
            _ => null,
        };

        if (index is null || id is null)
        {
            return false;
        }

        path = index.GetFullPath(id.Value);
        return true;
    }

    private async Task ScanAsync()
    {
        IsScanning = true;
        var cts = new CancellationTokenSource();
        _cts = cts;
        try
        {
            var request = new ScanRequest(RootPath, new ScanOptions { PartialResultInterval = PartialResultDelay });
            var orchestrator = new ScanOrchestrator([new StandardScanEngine()]);

            IScanEngine engine;
            try
            {
                engine = orchestrator.SelectEngine(request);
            }
            catch (InvalidOperationException ex)
            {
                StatusText = ex.Message;
                return;
            }

            StatusText = Loc.Get("Storage_Scanning");
            ScanResult result = await engine.ScanAsync(request, new ProgressObserver(this, cts), cts.Token);
            Summary = BuildSummary(result);
            LoadIndex(result.Index);
            StatusText = Loc.Format("Storage_ScanFinished", result.Outcome);
        }
        finally
        {
            _cts = null;
            cts.Dispose();
            IsScanning = false;
        }
    }

    private async Task ExportCsvAsync()
    {
        if (_index is not { } index)
        {
            return;
        }

        if (_shell.AskSavePath("DiskScope-export.csv") is not { } path)
        {
            return;
        }

        long rows = await Task.Run(() =>
        {
            using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
            return CsvExporter.Write(index, writer);
        });
        StatusText = Loc.Format("Storage_ExportedRows", rows.ToString("N0"), path);
    }

    private static string BuildSummary(ScanResult result)
    {
        NodeIndex index = result.Index;
        long logical = index.GetTotalLogicalSize(NodeIndex.RootId);
        long allocated = index.GetTotalAllocatedSize(NodeIndex.RootId);
        bool partial = result.Outcome != ScanOutcome.Completed
            || (index.GetStatus(NodeIndex.RootId) & NodeStatus.SubtreeIncomplete) != 0;

        var sb = new StringBuilder();
        sb.AppendLine(Loc.Format("Storage_Sum_Engine", result.EngineName));
        sb.AppendLine(Loc.Format("Storage_Sum_Outcome", result.Outcome));
        sb.AppendLine(Loc.Format("Storage_Sum_Elapsed", result.Elapsed.TotalSeconds.ToString("N2")));
        sb.AppendLine(Loc.Format("Storage_Sum_Logical", ByteFormatter.Format(logical), logical.ToString("N0")));
        sb.AppendLine(Loc.Format("Storage_Sum_Allocated", ByteFormatter.Format(allocated), allocated.ToString("N0")));
        sb.AppendLine(Loc.Format("Storage_Sum_Files", index.GetRecursiveFileCount(NodeIndex.RootId).ToString("N0")));
        sb.AppendLine(Loc.Format("Storage_Sum_Directories", index.GetRecursiveDirectoryCount(NodeIndex.RootId).ToString("N0")));
        sb.AppendLine(Loc.Format("Storage_Sum_Errors", index.Errors.Count.ToString("N0")));

        if (partial)
        {
            sb.AppendLine(Loc.Get("Storage_Sum_Partial"));
        }

        if (index.Errors.Count > 0)
        {
            sb.AppendLine();
            foreach (ScanError error in index.Errors.Take(MaxErrorsInSummary))
            {
                sb.AppendLine($"{error.Kind} {error.Win32Error} {index.GetFullPath(error.NodeId)}");
            }
        }

        return sb.ToString();
    }

    /// <summary>Shows a provisional index while a scan runs. The tree is rebuilt; expanded and selected nodes are kept.</summary>
    internal void LoadPartialIndex(NodeIndex partial)
    {
        Summary = Loc.Get("Storage_PartialInProgress");
        LoadIndex(partial);
    }

    private sealed class ProgressObserver(StorageViewModel owner, CancellationTokenSource scan) : IScanObserver
    {
        public void OnPartialResult(NodeIndex partial) =>
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                // A late partial must never overwrite the final result or a newer scan.
                if (ReferenceEquals(owner._cts, scan))
                {
                    owner.LoadPartialIndex(partial);
                }
            }));

        public void OnProgress(in ScanProgress progress)
        {
            // 'in' parameters cannot be captured by a lambda (CS1628), so copy to a local first.
            ScanProgress snapshot = progress;
            string text = Loc.Format("Storage_Progress", snapshot.Nodes.ToString("N0"), ByteFormatter.Format(snapshot.LogicalBytes), snapshot.Errors);

            Application.Current?.Dispatcher.BeginInvoke(new Action(() => owner.StatusText = text));
        }
    }
}
