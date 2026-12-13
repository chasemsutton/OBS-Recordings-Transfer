namespace OBS.RecordingsTransfer.Services;

public static class FileSizeFormatter
{
    private const double Gibibyte = 1_073_741_824.0;
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    public static string FormatGigabytes(long bytes) => $"{bytes / Gibibyte:0.0} GB";

    public static string FormatProgress(long copied, long total) =>
        $"{FormatGigabytes(copied)} / {FormatGigabytes(total)}";

    /// <summary>Human-readable size with an automatic unit, e.g. "842 MB" or "3.4 GB".</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "0 B";

        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit switch
        {
            0 => $"{value:0} {Units[unit]}",
            _ when value >= 100 => $"{value:0} {Units[unit]}",
            _ => $"{value:0.#} {Units[unit]}"
        };
    }

    public static string FormatSpeed(double bytesPerSecond) => $"{FormatBytes((long)bytesPerSecond)}/s";

    public static string FormatDuration(TimeSpan remaining)
    {
        if (remaining.TotalSeconds < 60)
            return $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds))} sec";
        if (remaining.TotalMinutes < 60)
            return $"{(int)Math.Ceiling(remaining.TotalMinutes)} min";
        return $"{(int)remaining.TotalHours} hr {remaining.Minutes} min";
    }
}
