using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static DiskScope.Widget.NativeMethods;

namespace DiskScope.Widget;

/// <summary>
/// The widget window: a plain Win32 popup painted with GDI (no WPF, see docs/WIDGET.md for the measured reason).
/// Always on top, never activated (WS_EX_NOACTIVATE: clicking it leaves focus in the user's app), no taskbar button
/// and not in Alt+Tab (WS_EX_TOOLWINDOW). Left-drag moves it (client area reported as caption); right-click opens the
/// menu. The sampler thread only stores the latest snapshot and posts a message: all drawing state lives on the UI
/// thread. Single window per process, hence the static instance used by the unmanaged window procedure.
/// </summary>
internal sealed unsafe class WidgetHost
{
    private const uint WM_SNAPSHOT = WM_APP + 1;
    private const int CmdOpenApp = 1, CmdAutostart = 2, CmdStrip = 3, CmdGraphs = 4, CmdExit = 9;
    private const int HistorySeconds = 60;

    private static WidgetHost? s_instance;

    private static readonly uint Background = Rgb(0x1F, 0x23, 0x29);
    private static readonly uint Track = Rgb(0x32, 0x38, 0x40);
    private static readonly uint TextColor = Rgb(0xE6, 0xE8, 0xEB);
    private static readonly uint Muted = Rgb(0x9A, 0xA3, 0xAD);
    private static readonly uint Unknown = Rgb(0x7D, 0x86, 0x8F);
    private static readonly uint Normal = Rgb(0x4F, 0xB3, 0xE8);
    private static readonly uint High = Rgb(0xF2, 0xB3, 0x3D);
    private static readonly uint Critical = Rgb(0xF0, 0x52, 0x4D);

    private readonly string _settingsPath = WidgetSettings.DefaultPath;
    private readonly string _exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DiskScope.Widget.exe");
    private readonly string _appPath = Path.Combine(AppContext.BaseDirectory, "DiskScope.App.exe");
    private readonly MetricHistory[] _history = [new(HistorySeconds), new(HistorySeconds), new(HistorySeconds), new(HistorySeconds)];
    private WidgetRow[] _rows = WidgetRow.From(new WidgetSnapshot(null, null, null, null, null, null, null, null));
    private WidgetSnapshot? _pending;
    private WidgetLayout _layout;
    private nint _hwnd;
    private double _scale = 1;
    private nint _bigFont;
    private nint _smallFont;

    public int Run()
    {
        s_instance = this;
        WidgetState? saved = WidgetSettings.Load(_settingsPath);
        _layout = saved?.Layout ?? WidgetSettings.DefaultLayout;

        nint instance = GetModuleHandle(0);
        fixed (char* cls = "DiskScope.Widget")
        fixed (char* title = "DiskScope widget")
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = instance,
                hCursor = LoadCursor(0, IDC_ARROW),
                lpszClassName = cls,
            };
            if (RegisterClassEx(&wc) == 0)
            {
                return Marshal.GetLastPInvokeError();
            }

            _hwnd = CreateWindowEx(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, cls, title, WS_POPUP,
                0, 0, 1, 1, 0, 0, instance, 0);
        }

        if (_hwnd == 0)
        {
            return Marshal.GetLastPInvokeError();
        }

        int corner = DWMWCP_ROUNDSMALL; // rounded corners on Windows 11; an error HRESULT on Windows 10 is harmless
        DwmSetWindowAttribute(_hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));

        ApplyDpi(GetDpiForWindow(_hwnd));
        (int w, int h) = PixelSize();
        int left, top;
        if (saved is not null)
        {
            (left, top) = (saved.Left, saved.Top);
        }
        else
        {
            RECT work;
            SystemParametersInfo(SPI_GETWORKAREA, 0, &work, 0);
            (left, top) = (work.Right - w - Px(12), work.Top + Px(12));
        }

        (left, top) = ClampToScreen(left, top, w, h);
        SetWindowPos(_hwnd, 0, left, top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        ShowWindow(_hwnd, SW_SHOWNOACTIVATE);

        using var sampler = new WidgetSampler(OnSnapshot, TimeSpan.FromSeconds(1));
        sampler.Start();

        MSG msg;
        while (GetMessage(&msg, 0, 0, 0) > 0)
        {
            TranslateMessage(&msg);
            DispatchMessage(&msg);
        }

        DeleteFonts();
        return 0;
    }

    /// <summary>Sampler thread: keep only the latest snapshot and wake the UI thread.</summary>
    private void OnSnapshot(WidgetSnapshot s)
    {
        Volatile.Write(ref _pending, s);
        PostMessage(_hwnd, WM_SNAPSHOT, 0, 0);
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (s_instance is { } host && host.Handle(hwnd, msg, wParam, lParam) is { } result)
            {
                return result;
            }
        }
        catch (Exception ex)
        {
            // An exception must not cross the native frame; the widget keeps running with its last frame.
            Debug.WriteLine(ex);
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private nint? Handle(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_SNAPSHOT:
                if (Interlocked.Exchange(ref _pending, null) is { } s)
                {
                    _rows = WidgetRow.From(s);
                    for (int i = 0; i < _rows.Length; i++)
                    {
                        _history[i].Push(_rows[i].Percent);
                    }

                    InvalidateRect(hwnd, 0, false);
                }

                return 0;
            case WM_PAINT:
                Paint(hwnd);
                return 0;
            case WM_ERASEBKGND:
                return 1; // the paint covers the whole client area
            case WM_NCHITTEST:
                return HTCAPTION; // drag anywhere moves the window
            case WM_NCLBUTTONDBLCLK:
                return 0; // no maximize on caption double-click
            case WM_NCRBUTTONUP:
                ShowMenu(hwnd);
                return 0;
            case WM_EXITSIZEMOVE:
                SaveState();
                return 0;
            case WM_DPICHANGED:
                ApplyDpi((uint)(wParam & 0xFFFF));
                var suggested = (RECT*)lParam;
                (int w, int h) = PixelSize();
                SetWindowPos(hwnd, 0, suggested->Left, suggested->Top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
            default:
                return null;
        }
    }

    private void ShowMenu(nint hwnd)
    {
        nint menu = CreatePopupMenu();
        try
        {
            Append(menu, CmdOpenApp, WidgetText.OpenApp, File.Exists(_appPath) ? 0 : MF_GRAYED);
            Append(menu, CmdStrip, WidgetText.LayoutStrip, _layout == WidgetLayout.Strip ? MF_CHECKED : 0);
            Append(menu, CmdGraphs, WidgetText.LayoutGraphs, _layout == WidgetLayout.Graphs ? MF_CHECKED : 0);
            Append(menu, CmdAutostart, WidgetText.StartWithWindows, Autostart.IsEnabled(_exePath) ? MF_CHECKED : 0);
            AppendMenu(menu, MF_SEPARATOR, 0, null);
            Append(menu, CmdExit, WidgetText.Exit, 0);

            GetCursorPos(out POINT p);
            // Documented TrackPopupMenu requirement: the owner must be foreground or the menu does not close when the
            // user clicks elsewhere. This is the only place the widget takes focus, on an explicit right-click.
            SetForegroundWindow(hwnd);
            int cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, p.X, p.Y, 0, hwnd, 0);
            PostMessage(hwnd, WM_NULL, 0, 0);
            Execute(hwnd, cmd);
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private static void Append(nint menu, int id, string text, uint flags)
    {
        fixed (char* t = text)
        {
            AppendMenu(menu, MF_STRING | flags, (nuint)id, t);
        }
    }

    private void Execute(nint hwnd, int cmd)
    {
        switch (cmd)
        {
            case CmdOpenApp:
                try
                {
                    Process.Start(new ProcessStartInfo(_appPath) { UseShellExecute = true })?.Dispose();
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Launch refused or file gone: nothing useful to report from a widget.
                }

                break;
            case CmdAutostart:
                Autostart.Set(_exePath, !Autostart.IsEnabled(_exePath));
                break;
            case CmdStrip or CmdGraphs:
                _layout = cmd == CmdStrip ? WidgetLayout.Strip : WidgetLayout.Graphs;
                GetWindowRect(hwnd, out RECT r);
                (int w, int h) = PixelSize();
                (int left, int top) = ClampToScreen(r.Left, r.Top, w, h);
                SetWindowPos(hwnd, 0, left, top, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
                InvalidateRect(hwnd, 0, false);
                SaveState();
                break;
            case CmdExit:
                SaveState();
                DestroyWindow(hwnd);
                break;
        }
    }

    private void SaveState()
    {
        GetWindowRect(_hwnd, out RECT r);
        WidgetSettings.Save(_settingsPath, new WidgetState(r.Left, r.Top, _layout));
    }

    private static (int Left, int Top) ClampToScreen(int left, int top, int w, int h) =>
        WidgetSettings.Clamp(left, top, w, h,
            GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

    // Layout, in device-independent pixels (96 dpi), scaled by the monitor DPI.
    private const int Pad = 8, TileWidth = 54, TileGap = 8, StripHeight = 32;
    private const int GraphsWidth = 236, RowHeight = 34, TextColumn = 112;

    private (int W, int H) PixelSize() => _layout == WidgetLayout.Strip
        ? (Px((2 * Pad) + (4 * TileWidth) + (3 * TileGap)), Px(StripHeight))
        : (Px(GraphsWidth), Px((2 * 6) + (4 * RowHeight)));

    private int Px(double dip) => (int)Math.Round(dip * _scale);

    private void ApplyDpi(uint dpi)
    {
        _scale = dpi > 0 ? dpi / 96.0 : 1;
        DeleteFonts();
        fixed (char* face = "Segoe UI")
        {
            _bigFont = CreateFont(-Px(12), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY, 0, face);
            _smallFont = CreateFont(-Px(9.5), 0, 0, 0, FW_NORMAL, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY, 0, face);
        }
    }

    private void DeleteFonts()
    {
        if (_bigFont != 0)
        {
            DeleteObject(_bigFont);
        }

        if (_smallFont != 0)
        {
            DeleteObject(_smallFont);
        }

        _bigFont = _smallFont = 0;
    }

    private static uint ColorOf(LoadLevel level) => level switch
    {
        LoadLevel.Critical => Critical,
        LoadLevel.High => High,
        LoadLevel.Unknown => Unknown,
        _ => Normal,
    };

    private void Paint(nint hwnd)
    {
        PAINTSTRUCT ps;
        nint hdc = BeginPaint(hwnd, &ps);
        (int w, int h) = PixelSize();
        nint mem = CreateCompatibleDC(hdc);
        nint bmp = CreateCompatibleBitmap(hdc, w, h);
        nint oldBmp = SelectObject(mem, bmp);
        try
        {
            Fill(mem, new RECT(0, 0, w, h), Background);
            SetBkMode(mem, TRANSPARENT);
            if (_layout == WidgetLayout.Strip)
            {
                PaintStrip(mem);
            }
            else
            {
                PaintGraphs(mem);
            }

            BitBlt(hdc, 0, 0, w, h, mem, 0, 0, SRCCOPY);
        }
        finally
        {
            SelectObject(mem, oldBmp);
            DeleteObject(bmp);
            DeleteDC(mem);
            EndPaint(hwnd, &ps);
        }
    }

    private void PaintStrip(nint dc)
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            WidgetRow row = _rows[i];
            LoadLevel level = WidgetFormat.Level(row.Percent);
            int x = Px(Pad + (i * (TileWidth + TileGap)));
            int right = x + Px(TileWidth);
            var text = new RECT(x, Px(4), right, Px(22));
            Text(dc, row.Label, text, _smallFont, Muted, 0);
            Text(dc, WidgetFormat.Percent(row.Percent), text, _bigFont, level == LoadLevel.Normal ? TextColor : ColorOf(level), DT_RIGHT);
            Bar(dc, x, Px(24), Px(TileWidth), Math.Max(2, Px(3)), row.Percent, level);
        }
    }

    private void PaintGraphs(nint dc)
    {
        for (int i = 0; i < _rows.Length; i++)
        {
            WidgetRow row = _rows[i];
            LoadLevel level = WidgetFormat.Level(row.Percent);
            int top = Px(6 + (i * RowHeight));
            int x = Px(Pad);
            int textRight = Px(TextColumn);
            var line1 = new RECT(x, top, textRight, top + Px(18));
            Text(dc, row.Label, line1, _smallFont, Muted, 0);
            Text(dc, WidgetFormat.Percent(row.Percent), line1, _bigFont, level == LoadLevel.Normal ? TextColor : ColorOf(level), DT_RIGHT);
            Text(dc, row.Detail, new RECT(x, top + Px(17), textRight + Px(30), top + Px(31)), _smallFont, Muted, 0);
            Graph(dc, new RECT(Px(TextColumn + 10), top + Px(3), Px(GraphsWidth - Pad), top + Px(RowHeight - 6)), _history[i], level);
        }
    }

    private void Bar(nint dc, int x, int y, int width, int height, double? percent, LoadLevel level)
    {
        Fill(dc, new RECT(x, y, x + width, y + height), Track);
        int filled = (int)Math.Round(WidgetFormat.Fraction(percent) * width);
        if (filled > 0)
        {
            Fill(dc, new RECT(x, y, x + filled, y + height), ColorOf(level));
        }
    }

    /// <summary>Line graph of the last minute, 0-100 % mapped to the rect height; NaN samples break the line.</summary>
    private void Graph(nint dc, RECT r, MetricHistory history, LoadLevel level)
    {
        Fill(dc, r, Track);
        nint pen = CreatePen(PS_SOLID, Math.Max(1, Px(1.5)), ColorOf(level));
        nint oldPen = SelectObject(dc, pen);
        try
        {
            POINT* points = stackalloc POINT[history.Capacity];
            int count = 0;
            double step = (r.Right - r.Left - 1) / (double)(history.Capacity - 1);
            int height = r.Bottom - r.Top - 2;
            for (int i = 0; i <= history.Capacity; i++)
            {
                double v = i < history.Capacity ? history[i] : double.NaN;
                if (double.IsNaN(v))
                {
                    if (count > 1)
                    {
                        Polyline(dc, points, count);
                    }

                    count = 0;
                    continue;
                }

                points[count++] = new POINT { X = r.Left + (int)Math.Round(i * step), Y = r.Bottom - 1 - (int)Math.Round(v / 100 * height) };
            }
        }
        finally
        {
            SelectObject(dc, oldPen);
            DeleteObject(pen);
        }
    }

    private static void Fill(nint dc, RECT r, uint color)
    {
        nint brush = CreateSolidBrush(color);
        FillRect(dc, &r, brush);
        DeleteObject(brush);
    }

    private static void Text(nint dc, string text, RECT r, nint font, uint color, uint align)
    {
        nint old = SelectObject(dc, font);
        SetTextColor(dc, color);
        fixed (char* t = text)
        {
            DrawText(dc, t, text.Length, &r, align | DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS);
        }

        SelectObject(dc, old);
    }
}
