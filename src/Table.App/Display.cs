using System.Globalization;
using Microsoft.UI.Xaml;

namespace Table.App;

/// <summary>Formatting and visibility helpers the views reach through x:Bind function bindings.</summary>
public static class Display
{
    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB"];

    public static string Bytes(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {Units[unit]}");
    }

    public static string Percent(long done, long total) => total <= 0 ? "100%" : $"{done * 100 / total}%";

    public static string Countdown(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (expiresAt is not { } expiry)
        {
            return "no expiry";
        }

        var left = expiry - now;
        if (left <= TimeSpan.Zero)
        {
            return "expired";
        }

        return left.TotalHours >= 1
            ? $"expires in {(int)left.TotalHours}h {left.Minutes:00}m"
            : $"expires in {(int)left.TotalMinutes}m {left.Seconds:00}s";
    }

    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;
}
