namespace Conduit.App.Services;

public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(double bytes)
    {
        int u = 0;
        while (bytes >= 1024 && u < Units.Length - 1) { bytes /= 1024; u++; }
        return u == 0 ? $"{bytes:0} B" : bytes >= 100 ? $"{bytes:0} {Units[u]}" : bytes >= 10 ? $"{bytes:0.0} {Units[u]}" : $"{bytes:0.00} {Units[u]}";
    }

    public static string Rate(double bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} d {t.Hours} h"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min"
        : t.TotalMinutes >= 1 ? $"{t.Minutes} min {t.Seconds} s"
        : $"{Math.Max(0, t.Seconds)} s";

    public static string When(DateTimeOffset t)
    {
        var local = t.LocalDateTime;
        var today = DateTime.Today;
        string time = local.ToString("t");
        if (local.Date == today) return $"Today {time}";
        if (local.Date == today.AddDays(-1)) return $"Yesterday {time}";
        if ((today - local.Date).TotalDays < 7) return $"{local:dddd} {time}";
        return local.ToString("g");
    }

    /// <summary>A round axis maximum (1, 2 or 5 × 10ⁿ in the value's own unit) at or above <paramref name="max"/>.</summary>
    public static double NiceCeiling(double max)
    {
        if (max <= 0) return 1;
        double unit = Math.Pow(1024, Math.Floor(Math.Log(max, 1024)));
        double v = max / unit;
        double step = Math.Pow(10, Math.Floor(Math.Log10(v)));
        double n = v / step;
        double nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10;
        return nice * step * unit;
    }
}
