# Benchmark results

Each row is one measured scan series produced by the procedure in `docs/BENCHMARK-PROTOCOL.md`; rows without that provenance are not evidence.

| Date | Commit | Dataset | Engine | Cache | Median | Min | Nodes/s | Peak WS (MB) | Alloc (MB / 1M nodes) | Notes |
|------|--------|---------|--------|-------|--------|-----|---------|--------------|-----------------------|-------|
| 2026-10-19 | initial | synthetic 1M nodes (in memory) | n/a | n/a | Add 128 ms, Build 72 ms | - | - | 205 | 240 | Single run. 251 managed bytes/node. |
| 2026-10-19 | search step | synthetic 1M nodes (in memory) | n/a | n/a | Search 31.5 ms, ext. stats 63.4 ms | - | - | 207 | 240 | Best of 3. Name search "n9": 111 111 matches. Synthetic names have no extension (1 bucket). |
| 2026-10-19 | initial | `.nuget\packages` (12 710 nodes) | Standard | warm | 265-627 ms | 254 ms | 20k-48k | 39 | 566 | 3 rounds x 3 runs; round medians vary 2.4x. .NET EnumerateFileSystemEntries: 457-540 ms. `compare`: equal (8 553 files, 2 131 449 582 bytes). |
| 2026-10-19 | initial | `.vscode` (7 461 nodes) | Standard | warm | 112-243 ms | 107 ms | 31k-67k | - | - | .NET baseline 235-3 382 ms in the same session. |
| 2026-10-19 | initial | user profile (~2M nodes, partial) | Standard | cold | stopped at 905 s | - | ~2 200 | - | - | Not completed. Cold-cache dominated (warmup on `.nuget` cold: 7.8 s vs 0.26 s warm). |
| 2026-10-26 | 9c4ab12 | synthetic 1M nodes (in memory) | n/a | n/a | Add 122.5 ms, Build 40.1 ms | - | - | 209 | 240 | Single run. Search 22.5 ms, ext. stats 68.5 ms. Same figures as 2026-10-19. |
| 2026-10-26 | subtree-date step | synthetic 1M nodes (in memory) | n/a | n/a | Add 86.1 ms, Build 39.7 ms | - | - | 215 | 247 | Single run, Release. 259.2 managed bytes/node (+8: subtree last-write column). Search 16.4 ms, ext. stats 55.6 ms. |
| 2026-10-26 | 9c4ab12 | D2 user profile (2.31M nodes, 1.96M files, 228 GB) | Standard | warm | 141.0 s | 87.5 s | 16 404 | 655 | 501 | 1 warmup + 3 runs (116, 159, 88, 141 s): 1.8x spread. CPU time 80-108 s per run. AC power. 3-6 denied directories. Busy machine (see caveat below). `compare` after the fix in dbf025b: files -0.027 %, bytes -0.064 % (live tree, passes minutes apart). |
| 2026-10-26 | dbf025b | D3 full volume C: (3.59M nodes, 2.95M files) | Standard | warm | 600.9 s | 587.4 s | 5 981 | 902 | 491 | 2 runs, no warmup (the compare pass just before warmed the cache). Not elevated: 225-230 denied directories. CPU time 282 s per run. First progress 2.2-2.9 s. `compare C:\`: files -1.48 %, 1 directory vanished; on stable subtrees (Program Files, ProgramData, Windows: 418 144 files, 113.7 GB, 198 denied directories) the result is equal to the byte. |

## UI-thread computation on a 5M-node index (audit lot 6, B16/B17)

2026-12-10, commit aeb4160, Release, SDK 11.0.100, runtime 10.0.15, workstation GC. Desktop AMD Ryzen 9 9900X (12 cores, 24 logical), 31 GB RAM, mains power, machine CPU 0-2 % before the run (no scan or build running). 1 warmup + 20 measured runs per line (instead of 5, so p95 means something), full GC before each run, warm (in memory, no I/O).

Index: synthetic, in memory, seed 1, 5 000 000 nodes (750 000 directories, 15 % like D2/D3). Directories form a random recursive tree (each picks a uniformly random earlier directory as parent; the largest directory sits at depth 10). Files: 20 directories with 25 000 files each, then 30 % of the rest in 2 % of the directories, the remainder uniform. 200 extensions with a skewed frequency, sizes `exp(U*U*23)` bytes (up to ~10 GB, ~1 % empty), 0.1 % of directories flagged AccessDenied. Peak working set of the harness 1 211 MB. The harness is a throwaway console project outside the repo that references `DiskScope.App` and `DiskScope.Storage` unchanged and calls the product code directly: `StorageViewModel.LoadIndex` and the `SizeKind` setter (both run `Rebuild()`), `TreemapLayout.Build`, `TreemapLayout.HitTest`. Not measured: WPF binding, layout and rendering of the new collections and of the treemap items, which come on top of these numbers on the UI thread.

| Operation (5M nodes) | Median (ms) | p95 (ms) | Min (ms) | Max (ms) |
|---|---|---|---|---|
| `Rebuild()` via `LoadIndex` (fresh view model) | 140.7 | 148.0 | 138.8 | 161.6 |
| `Rebuild()` via `SizeKind` switch, root expanded | 139.4 | 153.6 | 121.6 | 155.2 |
| `Rebuild()` via `SizeKind` switch, path to a 25 005-child directory expanded | 141.8 | 158.1 | 132.8 | 165.0 |
| part: `ExtensionStats.Compute` | 140.1 | 142.2 | 139.3 | 143.7 |
| part: `GetLargestFiles(1000)` | 8.7 | 10.0 | 5.2 | 12.3 |
| part: top 1000 + `ToFileRow` | 7.0 | 10.8 | 6.3 | 13.2 |
| part: root `NodeViewModel` + expand | 0.02 | 0.12 | 0.02 | 0.14 |
| `TreemapLayout.Build` 1200x700, scan root (9 936 items) | 96.1 | 99.5 | 95.5 | 102.6 |
| `TreemapLayout.Build` 1900x1000, scan root (22 921 items) | 106.2 | 141.7 | 105.2 | 151.7 |
| `TreemapLayout.Build` 3800x2000, scan root (75 430 items) | 139.3 | 144.5 | 138.2 | 146.8 |
| `TreemapLayout.Build` 1900x1000, rooted on the 25 005-child directory (1 903 items) | 4.5 | 4.6 | 4.5 | 5.0 |
| `HitTest` 1200x700, 10 000 random points (total) | 38.0 | 43.9 | 36.0 | 44.7 |
| `HitTest` 1900x1000, 10 000 random points (total) | 87.2 | 100.1 | 78.2 | 102.2 |
| `HitTest` 3800x2000, 10 000 random points (total) | 252.6 | 275.4 | 248.3 | 275.9 |
| `HitTest` 3800x2000, miss (full scan of 75 430 items), 1 000 calls (total) | 32.5 | 33.0 | 32.3 | 35.1 |

Same harness at 1M nodes (5 runs): `Rebuild()` 31-33 ms (67 ms with the 25 002-child directory expanded), `ExtensionStats.Compute` 46 ms, `TreemapLayout.Build` 108-115 ms. Rebuild grows with the node count; the treemap cost barely does (it depends on the directories visited, whose children are sorted on every call, not on the total). Which part of `Build` dominates was not profiled.

Go/no-go for lot 6 (thresholds: 100 ms for a UI response, 16 ms for one frame while resizing):

- Rebuild off the UI thread (B17): **go**. `Rebuild()` blocks the UI thread 140 ms median, 148-158 ms p95, at every partial result and every logical/allocated switch. `ExtensionStats.Compute` alone measures 140 ms, nearly all of it; moving it (and `GetLargestFiles`) to a background task is enough.
- Treemap relayout debounced and off the UI thread (B16): **go**. One `Build` costs 96-139 ms median at scan root, 6 to 9 frames, and it runs on every resize step and twice per index or root change (~200-280 ms).
- HitTest cache (B16): **no-go**. Worst case 33 us per call (full scan of 75 430 items at 3800x2000), random points 4-25 us per call: far below one frame even at mouse-move rate.

## UI thread after lot 6 (5M-node index, background rebuild and treemap layout)

2026-12-10, working tree on `dev/poiroux/audit-lot6-1012` (based on e1433b9, uncommitted at measurement time), Release, SDK 11.0.100, runtime 10.0.15, workstation GC. Same desktop as the section above (Ryzen 9 9900X, 24 logical CPUs, no battery, Windows "High performance" power plan), machine CPU idle 95-98 % before the run. 1 warmup + 20 measured runs per line, full GC before each run, warm. "Before" rows come from the same harness run against a `git worktree` of e1433b9 (lot 6 absent), right after the "after" run, not from the section above. Index: the 5M-node synthetic generator described above, rewritten from that description (seed 1 and seed 2 for the second index, alternated by the treemap runs); it is not the same index: the 1900x1000 layout holds 22 263 items (22 921 above) and the 3800x2000 layout 99 440 (75 430 above). Everything ran on an STA thread with a WPF `Dispatcher`, as in the tests. "Block" = time of the synchronous call on the UI thread (`vm.LoadIndex`, `vm.SizeKind = ...`, `control.Index = ...`). "Until published" = from the call until `PendingRebuild` / the control's `PendingLayout` completes (lists or layout ready). "Max dispatcher latency" = a thread-pool thread posts a no-op at `DispatcherPriority.Input` every 5 ms from before the call until completion; the table gives, per run, the longest wait between posting and execution, then the median/p95/min/max of that over the 20 runs. Not measured: WPF binding, layout and rendering of the new collections and of the treemap (the control was never in a window, so `OnRender` never ran), the resize debounce path, a `RootId` change, a partial-result sequence during a real scan, and anything on the laptop.

| Operation (5M nodes) | Median (ms) | p95 (ms) | Min (ms) | Max (ms) |
|---|---|---|---|---|
| `LoadIndex` block, before | 146.1 | 173.1 | 142.9 | 183.9 |
| `LoadIndex` block, after | 0.1 | 0.1 | 0.1 | 0.1 |
| `LoadIndex` until lists published, after | 143.8 | 159.9 | 140.7 | 169.4 |
| `LoadIndex` max dispatcher latency, before | 146.1 | 173.2 | 142.9 | 183.9 |
| `LoadIndex` max dispatcher latency, after | 0.2 | 0.3 | 0.1 | 0.3 |
| `SizeKind` switch block, before | 151.1 | 167.5 | 144.3 | 176.2 |
| `SizeKind` switch block, after | 0.1 | 0.1 | 0.1 | 0.2 |
| `SizeKind` switch until lists published, after | 146.1 | 167.6 | 140.1 | 168.0 |
| `SizeKind` switch max dispatcher latency, before | 151.1 | 167.6 | 144.3 | 176.2 |
| `SizeKind` switch max dispatcher latency, after | 0.2 | 0.3 | 0.1 | 0.6 |
| Treemap 1900x1000, `Index` setter block, before | 90.0 | 104.0 | 86.4 | 106.9 |
| Treemap 1900x1000, `Index` setter block, after | 0.0 | 0.0 | 0.0 | 0.0 |
| Treemap 1900x1000, until layout published, after | 87.3 | 93.5 | 85.7 | 104.3 |
| Treemap 1900x1000, max dispatcher latency, before | 92.7 | 106.4 | 88.5 | 113.2 |
| Treemap 1900x1000, max dispatcher latency, after | 0.2 | 3.4 | 0.1 | 4.3 |
| Treemap 3800x2000, `Index` setter block, before | 119.5 | 122.3 | 118.5 | 122.4 |
| Treemap 3800x2000, `Index` setter block, after | 0.0 | 0.0 | 0.0 | 0.7 |
| Treemap 3800x2000, until layout published, after | 122.7 | 130.0 | 119.7 | 136.6 |
| Treemap 3800x2000, max dispatcher latency, before | 129.2 | 133.8 | 124.6 | 139.4 |
| Treemap 3800x2000, max dispatcher latency, after | 4.3 | 11.0 | 0.2 | 15.5 |

The UI thread is no longer blocked by the rebuild or by the layout: the synchronous calls dropped from 146-151 ms (lists) and 90-120 ms (treemap) to 0.1 ms or less, and the longest wait of an input-priority message during a rebuild is 0.2 ms median (0.6 ms worst run), against 146-151 ms before. The time until the lists or the layout are ready did not improve (144-146 ms for the lists, 87 and 123 ms for the treemap): the work moved to the thread pool, it did not get cheaper. On the treemap the worst dispatcher wait is 4.3 ms at 1900x1000 and 15.5 ms at 3800x2000 (median 4.3 ms, p95 11.0 ms), under the 16 ms frame threshold but not negligible; what takes the UI thread during the layout at that size (publishing the 99 440 items, GC, the harness itself) was not profiled. Peak working set of the harness: 1 934 MB (two 5M-node indexes held at once, before and after alike).

## Monitoring cost (`monitor --seconds 60`, Release, no UI)

| Date | Dataset | Collector mean / max (ms) | Process refresh median / max (ms) | Self CPU (% machine) | Peak WS (MB) | Alloc (MB/s) | Notes |
|------|---------|---------------------------|-----------------------------------|----------------------|--------------|--------------|-------|
| 2026-10-21 | dev laptop, ~545 processes, 1 iGPU | CPU 1.22 / 14.3, Memory 0.65 / 16.3, Volumes 0.49 / 2.9, GPU 3.25 / 28.4, Self 0.07 / 2.9 | 72.0 / 145.7 (29 runs, every 2 s) | 0.25 | 80 | 1.09 | Single 61 s run. 0 failures, 0 missed ticks. Not measured yet: the WPF app itself (its working set went from about 210 to 290 MB in the first minutes of an interactive session; to be measured over 10 min before drawing a conclusion). |
| 2026-10-26 | same laptop, ~590 processes, machine CPU often 50-100 % | CPU 27.1 / 301, Memory 0.56 / 12.4, Volumes 0.50 / 3.3, Disk 0.44 / 9.9, GPU 2.64 / 37.0, Self 0.03 / 2.8 | 129.0 / 3 929 (127 runs) | 0.27 | 82 | 0.79 | 302 s run. 0 failures, 0 missed ticks. The CPU collector cost is wall time: a standalone loop of its two calls (GetSystemTimes, NtQuerySystemInformation) measured 3-4 ms median and ~200 ms p99 on the same machine, so the figure is CPU starvation, not collector work. A 62 s rerun under heavier load: CPU 110 / 487 ms, process refresh median 741 ms. |

WPF app, 2026-10-26, same laptop, 10 min sampled every 10 s while tabs were opened through UI Automation: working set 209 MB at 10 s, peak 345 MB at 7 min, 325 MB at 10 min; private bytes 137 to 241 MB; handles 678-702 and threads 41-49, both flat; always responding. No growth trend after minute 7; the rise follows the tabs being opened (process grid). A run without interaction is still needed before calling it leak-free.

## Resource widget (`DiskScope.Widget.exe`, 2026-12-15)

Work laptop, 20 logical CPUs, 32 GB, machine at 95-100 % CPU and 96 % RAM during the runs. Widget process alone, sampled every 5 s after warm-up. Full table and the variants tried (WPF, JIT, without GPU or disk counters) in docs/WIDGET.md.

| Build | Run | Private (MB) | Working set (MB) | Threads | CPU (% machine) |
|---|---|---|---|---|---|
| Win32 + GDI, JIT | 120 s | 37 | 62 | 11 | 0.057 |
| Win32 + GDI, Native AOT (shipped), graphs layout | 540 s | 26-36, no upward trend | 35-47 | 5 | 0.024 |
| Same build, re-measured 2026-12-17, visible window launched through Explorer, machine at 34-39 % CPU and 74 % RAM | 300 s | 28-32 | 41-46 | 6 | 0.007 |

Environment caveat for all rows above: dev laptop (Samsung PM9A1 NVMe, 20 logical CPUs), endpoint security software inspecting file opens, other heavy processes running. Run-to-run variance exceeded the A/B differences measured; FileIdBothDirectoryInfo vs FileFullDirectoryInfo could not be ranked. A quiet machine is required before any comparative claim.
