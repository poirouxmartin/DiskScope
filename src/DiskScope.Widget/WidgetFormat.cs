using System.Globalization;

namespace DiskScope.Widget;

public enum LoadLevel
{
    Unknown,
    Normal,
    High,
    Critical,
}

/// <summary>Text and colour level of the widget figures. Pure functions, culture-invariant digits.</summary>
public static class WidgetFormat
{
    public const string UnknownText = "–";

    /// <summary>At or above this percentage a figure turns amber.</summary>
    public const double HighThreshold = 75;

    /// <summary>At or above this percentage a figure turns red.</summary>
    public const double CriticalThreshold = 90;

    public static string Percent(double? value) =>
        value is { } v ? Math.Round(Math.Clamp(v, 0, 100)).ToString("0", CultureInfo.InvariantCulture) + "%" : UnknownText;

    public static LoadLevel Level(double? value) => value switch
    {
        null => LoadLevel.Unknown,
        >= CriticalThreshold => LoadLevel.Critical,
        >= HighThreshold => LoadLevel.High,
        _ => LoadLevel.Normal,
    };

    /// <summary>Fill ratio of the bar, 0 when unknown (the bar colour then says "unknown", not the length).</summary>
    public static double Fraction(double? value) => value is { } v ? Math.Clamp(v, 0, 100) / 100 : 0;

    public static string Bytes(double? value)
    {
        if (value is not { } v)
        {
            return UnknownText;
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int i = 0;
        while (v >= 1024 && i < units.Length - 1)
        {
            v /= 1024;
            i++;
        }

        return v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + units[i];
    }

    public static string Rate(double? value) => value is null ? UnknownText : Bytes(value) + "/s";
}
