namespace OBS.RecordingsTransfer.Models;

/// <summary>One finished queue item, persisted so completed work survives restarts.</summary>
public class TransferHistoryEntry
{
    public string FileName { get; set; } = "";
    public TransferActionType Action { get; set; }
    public TransferActionStatus Status { get; set; }
    public DateTime CompletedAt { get; set; }
    public string? Message { get; set; }
    public long SizeBytes { get; set; }
    public string? SourceFolder { get; set; }
    public string? DestinationFolder { get; set; }
}
