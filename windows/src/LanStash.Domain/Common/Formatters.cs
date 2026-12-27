using System.Globalization;

namespace LanStash.Domain.Common;

/// <summary>
/// 面向界面的容量、速率、时长与时间格式化工具。
/// </summary>
public static class DisplayFormatters
{
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024.0 && unitIndex < units.Length - 1)
        {
            value /= 1024.0;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{bytes} B"
            : string.Format(CultureInfo.CurrentCulture, "{0:0.##} {1}", value, units[unitIndex]);
    }

    public static string FormatSpeed(long bytesPerSecond) =>
        $"{FormatBytes(Math.Max(0, bytesPerSecond))}/s";

    public static string FormatDuration(double? seconds)
    {
        if (seconds is null || seconds.Value <= 0) return string.Empty;
        var ts = TimeSpan.FromSeconds(seconds.Value);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes}:{ts.Seconds:D2}";
    }

    public static string FormatUnixSeconds(long unixTimestamp)
    {
        if (unixTimestamp <= 0) return "—";
        var seconds = unixTimestamp > 1_000_000_000_000_000L
            ? unixTimestamp / 1_000_000L
            : unixTimestamp > 10_000_000_000L
                ? unixTimestamp / 1_000L
                : unixTimestamp;
        seconds = Math.Clamp(seconds, -62135596800L, 253402300799L);
        return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
    }
}
