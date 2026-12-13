namespace OBS.RecordingsTransfer.ViewModels;

public class LogEntry
{
    public LogEntry(DateTime time, string message)
    {
        Time = time;
        Message = message;
        IsError = message.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)
            || message.Contains("failed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unreachable", StringComparison.OrdinalIgnoreCase);
    }

    public DateTime Time { get; }
    public string TimeText => Time.ToString("HH:mm:ss");
    public string Message { get; }
    public bool IsError { get; }

    public override string ToString() => $"[{TimeText}] {Message}";
}
