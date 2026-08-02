using System.Globalization;

namespace Table.Cli;

internal static class Format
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

    public static string Percent(long done, long total) =>
        total <= 0 ? "100%" : $"{done * 100 / total}%";

    public static string Countdown(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (expiresAt is not { } expiry)
        {
            return "-";
        }

        var left = expiry - now;
        if (left <= TimeSpan.Zero)
        {
            return "expired";
        }

        return left.TotalHours >= 1
            ? $"{(int)left.TotalHours}h{left.Minutes:00}m"
            : $"{(int)left.TotalMinutes}m{left.Seconds:00}s";
    }

    /// <summary>Console output stays ASCII: the default Windows console code page mangles anything else.</summary>
    public static string Truncate(string text, int width) =>
        text.Length <= width ? text : text[..(width - 3)] + "...";

    /// <summary>The message without the parameter name <see cref="ArgumentException"/> appends, which means nothing to a CLI user.</summary>
    public static string Message(Exception error)
    {
        var suffix = error.Message.IndexOf(" (Parameter", StringComparison.Ordinal);
        return suffix < 0 ? error.Message : error.Message[..suffix];
    }
}
