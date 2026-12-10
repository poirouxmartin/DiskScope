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

## Monitoring cost (`monitor --seconds 60`, Release, no UI)

| Date | Dataset | Collector mean / max (ms) | Process refresh median / max (ms) | Self CPU (% machine) | Peak WS (MB) | Alloc (MB/s) | Notes |
|------|---------|---------------------------|-----------------------------------|----------------------|--------------|--------------|-------|
| 2026-10-21 | dev laptop, ~545 processes, 1 iGPU | CPU 1.22 / 14.3, Memory 0.65 / 16.3, Volumes 0.49 / 2.9, GPU 3.25 / 28.4, Self 0.07 / 2.9 | 72.0 / 145.7 (29 runs, every 2 s) | 0.25 | 80 | 1.09 | Single 61 s run. 0 failures, 0 missed ticks. Not measured yet: the WPF app itself (its working set went from about 210 to 290 MB in the first minutes of an interactive session; to be measured over 10 min before drawing a conclusion). |
| 2026-10-26 | same laptop, ~590 processes, machine CPU often 50-100 % | CPU 27.1 / 301, Memory 0.56 / 12.4, Volumes 0.50 / 3.3, Disk 0.44 / 9.9, GPU 2.64 / 37.0, Self 0.03 / 2.8 | 129.0 / 3 929 (127 runs) | 0.27 | 82 | 0.79 | 302 s run. 0 failures, 0 missed ticks. The CPU collector cost is wall time: a standalone loop of its two calls (GetSystemTimes, NtQuerySystemInformation) measured 3-4 ms median and ~200 ms p99 on the same machine, so the figure is CPU starvation, not collector work. A 62 s rerun under heavier load: CPU 110 / 487 ms, process refresh median 741 ms. |

WPF app, 2026-10-26, same laptop, 10 min sampled every 10 s while tabs were opened through UI Automation: working set 209 MB at 10 s, peak 345 MB at 7 min, 325 MB at 10 min; private bytes 137 to 241 MB; handles 678-702 and threads 41-49, both flat; always responding. No growth trend after minute 7; the rise follows the tabs being opened (process grid). A run without interaction is still needed before calling it leak-free.

Environment caveat for all rows above: dev laptop (Samsung PM9A1 NVMe, 20 logical CPUs), endpoint security software inspecting file opens, other heavy processes running. Run-to-run variance exceeded the A/B differences measured; FileIdBothDirectoryInfo vs FileFullDirectoryInfo could not be ranked. A quiet machine is required before any comparative claim.
