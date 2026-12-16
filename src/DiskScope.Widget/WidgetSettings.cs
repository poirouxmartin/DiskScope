using System.Globalization;
using Microsoft.Win32;

namespace DiskScope.Widget;

public enum WidgetLayout
{
    /// <summary>One horizontal line: four figures with a bar each.</summary>
    Strip,

    /// <summary>Four rows with the figure, a detail line and a 60-second graph.</summary>
    Graphs,
}

/// <summary>Saved widget state: top-left corner in physical screen pixels and the chosen layout.</summary>
public sealed record WidgetState(int Left, int Top, WidgetLayout Layout);

/// <summary>
/// Widget state stored as one line "left;top;layout" in %LOCALAPPDATA%\DiskScope\widget.txt. A plain text line
/// rather than JSON keeps the serializer out of the process. A missing or unreadable file means "defaults", never an
/// error.
/// </summary>
public static class WidgetSettings
{
    /// <summary>Layout used when nothing is saved yet. Graphs, chosen by Martin (card #931).</summary>
    public const WidgetLayout DefaultLayout = WidgetLayout.Graphs;

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskScope", "widget.txt");

    public static WidgetState? Parse(string? text)
    {
        string[] parts = (text ?? "").Trim().Split(';');
        if (parts.Length != 3
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int left)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int top)
            || !Enum.TryParse(parts[2], ignoreCase: true, out WidgetLayout layout)
            || !Enum.IsDefined(layout))
        {
            return null;
        }

        return new WidgetState(left, top, layout);
    }

    public static string Format(WidgetState s) => string.Create(CultureInfo.InvariantCulture, $"{s.Left};{s.Top};{s.Layout}");

    /// <summary>
    /// Keeps the window fully inside the virtual screen, so a position saved with a monitor that is now unplugged
    /// cannot leave the widget off screen. A window larger than the screen sticks to its top-left corner.
    /// </summary>
    public static (int Left, int Top) Clamp(int left, int top, int width, int height,
        int screenLeft, int screenTop, int screenWidth, int screenHeight)
    {
        int maxLeft = Math.Max(screenLeft, screenLeft + screenWidth - width);
        int maxTop = Math.Max(screenTop, screenTop + screenHeight - height);
        return (Math.Clamp(left, screenLeft, maxLeft), Math.Clamp(top, screenTop, maxTop));
    }

    public static WidgetState? Load(string path)
    {
        try
        {
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save(string path, WidgetState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Format(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Losing the position is harmless; the widget reopens at the default place.
        }
    }
}

/// <summary>
/// Opt-in "Start with Windows": a value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run, written or removed
/// only when the user ticks or unticks the menu item. Current user only, no elevation.
/// </summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DiskScope.Widget";

    public static bool IsEnabled(string exePath)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value && string.Equals(value, Quote(exePath), StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(string exePath, bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            key.SetValue(ValueName, Quote(exePath), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string Quote(string path) => "\"" + path + "\"";
}
