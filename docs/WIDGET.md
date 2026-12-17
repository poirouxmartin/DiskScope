# Resource widget

A small always-on-top window that shows CPU, RAM, GPU and disk usage all the time, at a cost low enough to leave it
running on a machine that is already short of memory. Separate executable: `src/DiskScope.Widget`
(`DiskScope.Widget.exe`), installed next to `DiskScope.App.exe`.

## What it shows

| Figure | Definition | Source (existing collector) |
|---|---|---|
| CPU | Whole-machine usage, delta of `GetSystemTimes` | `CpuCollector` |
| RAM | Physical memory in use (total - available), % of total, as Task Manager | `MemoryCollector` |
| GPU | Busiest engine of the busiest adapter, as Task Manager. Engines and adapters are never summed | `GpuCollector` (PDH `\GPU Engine(*)\Utilization Percentage`, WDDM 2.0+) |
| DISK | Active time of all physical disks (100 - % Idle Time), the figure Task Manager shows at 100 % | `DiskActivityCollector` (PDH `\PhysicalDisk(_Total)`) |

Sampled once per second on one background thread. Colours: blue below 75 %, amber from 75 %, red from 90 %, grey
"–" when the source is unavailable (first sample of a delta, counters missing). An unknown value is never shown as 0.

"Disk" is read as activity (what saturates when the machine crawls), not free space; free space stays in the main app.

## Layouts (the visual choice)

Right-click > "Layout: strip" or "Layout: graphs". The choice and the position are saved in
`%LOCALAPPDATA%\DiskScope\widget.txt`.

| Strip, 256 x 32 px at 100 % | Graphs (default, chosen by Martin), 236 x 148 px at 100 % |
|---|---|
| ![strip](images/widget-strip.png) | ![graphs](images/widget-graphs.png) |
| Four figures and bars on one line. Fits above the taskbar or at a screen edge. | Figure, detail (RAM used / total, disk read and write rates) and the last 60 seconds as a line graph. |

Screenshots taken on the work laptop under real load (2x scale).

## Behaviour

- Always on top (`WS_EX_TOPMOST`), no taskbar button, not in Alt+Tab (`WS_EX_TOOLWINDOW`).
- Never takes focus (`WS_EX_NOACTIVATE`): clicking or dragging it leaves the keyboard focus in the current app. The
  only exception is the right-click menu, which must own the foreground while it is open (TrackPopupMenu
  requirement).
- Left-drag anywhere moves it; the position is kept inside the virtual screen when a monitor is unplugged.
- Right-click menu: Open DiskScope, layout, Start with Windows (opt-in, `HKCU\...\CurrentVersion\Run`, off by
  default), Exit.
- Single instance per session (named mutex). Per-monitor DPI aware.
- No tray icon: the widget itself is always visible, and a tray icon would cost a second notification window.

## Technology choice, measured

Measured on the work laptop (20 logical processors, 32 GB, heavily loaded: CPU 95-100 %, RAM 96 % during the runs),
`DiskScope.Widget.exe` alone, after a warm-up, with `PrivateMemorySize64`, `WorkingSet64` and `TotalProcessorTime`.
"CPU" is % of the whole machine.

| Variant | Private | Working set | Threads | CPU |
|---|---|---|---|---|
| WPF window (first prototype), 120 s | 115 MB | 165 MB | 38 | 0.057 % |
| WPF, software rendering, no GPU/disk counters, 30 s | 51 MB | 101 MB | 18 | 0.55 % |
| Win32 + GDI, JIT, all collectors, 120 s | 37 MB | 62 MB | 11 | 0.057 % |
| Win32 + GDI, JIT, no GPU counters, 40 s | 18 MB | 43 MB | 12 | 0.049 % |
| Win32 + GDI, JIT, no GPU nor disk counters, 40 s | 10 MB | 34 MB | 9 | 0.016 % |
| **Win32 + GDI, Native AOT, all collectors, 540 s (shipped)** | **26-36 MB, no upward trend** | **35-47 MB** | **5** | **0.024 %** |

Conclusions:

- WPF is ruled out: its hardware rendering loads the GPU driver into the process (about 45 MB and 20 threads), and
  even in software mode the framework alone exceeds the whole Win32 widget.
- The widget is a plain Win32 popup painted with GDI, double-buffered, repainted only when a sample arrives.
- The GPU counters are the largest remaining cost (about 19 MB, PDH keeps one instance per process and engine), then
  the disk counters (about 8 MB). Both are required by the request; no cheaper documented source was found.
- Native AOT removes the JIT and tiered recompilation: 5 threads, CPU divided by about 2.5. The private bytes
  oscillate between 26 and 36 MB with garbage collections and stayed flat over 9 minutes.

Target was "under about 30 MB private and 0.5 % CPU": CPU is 20 times under; memory is at the target on average and
up to 6 MB over at the top of a GC cycle.

## Build and install

Native AOT needs the MSVC linker (Visual Studio "Desktop development with C++"; `vswhere.exe` must be on PATH).
The runtime version is pinned because the ILCompiler package that SDK 10.0.401 selects by default (10.0.12) is
flagged by the NuGet audit (GHSA-p3jp-9v83-76w9), which fails the build with warnings as errors:

```powershell
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;" + $env:PATH
dotnet publish src/DiskScope.Widget/DiskScope.Widget.csproj -c Release -r win-x64 -p:PublishAot=true -p:RuntimeFrameworkVersion=10.0.16 -o <same tmp dir as the app>
```

`dotnet build` / `dotnet test` keep building the widget as a normal JIT executable (used by the tests).

## Limits

- No tooltip: details are in the graphs layout.
- On machines with more than 64 logical processors, CPU covers the calling thread's processor group only
  (`CpuCollector` limit).
- GPU is unavailable (grey) without WDDM 2.0 counters, for example in some virtual machines.
- Launched from a process that starts its children hidden (observed 2026-12-17 from a headless agent shell), the
  window is created but stays invisible. Launch it from Explorer, a shortcut or the Run key, which show it normally.
- The no-focus behaviour and the menu were checked by code and on screen captures, not by an automated click test.
