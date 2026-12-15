using System.Globalization;

namespace DiskScope.Widget;

/// <summary>
/// UI strings, English or French from the UI culture at startup, as the main app (Strings.resx / Strings.fr.resx).
/// Kept in code rather than a resx so the widget loads no satellite assembly.
/// </summary>
public static class WidgetText
{
    private static readonly bool French = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";

    public static string DiskLabel => French ? "DISQ" : "DISK";

    public static string OpenApp => French ? "Ouvrir DiskScope" : "Open DiskScope";

    public static string LayoutStrip => French ? "Affichage : bandeau" : "Layout: strip";

    public static string LayoutGraphs => French ? "Affichage : graphiques" : "Layout: graphs";

    public static string StartWithWindows => French ? "Lancer au démarrage de Windows" : "Start with Windows";

    public static string Exit => French ? "Quitter le widget" : "Exit widget";

    public static string RamDetail(string used, string total) => $"{used} / {total}";

    public static string DiskDetail(string read, string write) => French ? $"L {read}  É {write}" : $"R {read}  W {write}";
}

/// <summary>One figure as drawn: label, percentage (null = unknown), and the detail line of the graphs layout.</summary>
public readonly record struct WidgetRow(string Label, double? Percent, string Detail)
{
    /// <summary>The four rows in display order: CPU, RAM, GPU, disk.</summary>
    public static WidgetRow[] From(WidgetSnapshot s) =>
    [
        new("CPU", s.Cpu, ""),
        new("RAM", s.Ram, s.Ram is null ? "" : WidgetText.RamDetail(WidgetFormat.Bytes(s.RamUsedBytes), WidgetFormat.Bytes(s.RamTotalBytes))),
        new("GPU", s.Gpu, ""),
        new(WidgetText.DiskLabel, s.Disk, s.Disk is null ? "" : WidgetText.DiskDetail(WidgetFormat.Rate(s.DiskReadBytesPerSec), WidgetFormat.Rate(s.DiskWriteBytesPerSec))),
    ];
}
