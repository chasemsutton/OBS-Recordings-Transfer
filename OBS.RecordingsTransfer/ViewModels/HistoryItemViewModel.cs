using System.Windows.Input;
using OBS.RecordingsTransfer.Models;
using OBS.RecordingsTransfer.Services;

namespace OBS.RecordingsTransfer.ViewModels;

public enum HistoryOutcome
{
    Moved,
    Deleted,
    Skipped,
    Failed
}

/// <summary>Read-only display wrapper for a persisted <see cref="TransferHistoryEntry"/>.</summary>
public class HistoryItemViewModel
{
    /// <summary>Shared so thousands of history rows don't each allocate a command.</summary>
    public static ICommand RevealCommand { get; } = new RelayCommand(
        p =>
        {
            if (p is HistoryItemViewModel item)
                ShellService.RevealFile(item.Entry.DestinationFolder, item.FileName);
        },
        p => p is HistoryItemViewModel { CanReveal: true });

    public HistoryItemViewModel(TransferHistoryEntry entry)
    {
        Entry = entry;
        Outcome = entry.Status switch
        {
            TransferActionStatus.Failed => HistoryOutcome.Failed,
            TransferActionStatus.Skipped => HistoryOutcome.Skipped,
            _ when entry.Action == TransferActionType.Delete => HistoryOutcome.Deleted,
            _ when entry.Action == TransferActionType.Skip => HistoryOutcome.Skipped,
            _ => HistoryOutcome.Moved
        };
        Summary = BuildSummary(entry, Outcome);
        SearchText = $"{entry.FileName} {Summary}";
    }

    public TransferHistoryEntry Entry { get; }
    public HistoryOutcome Outcome { get; }
    public string FileName => Entry.FileName;
    public DateTime CompletedAt => Entry.CompletedAt;
    public DateTime Day => Entry.CompletedAt.Date;
    public string TimeText => Entry.CompletedAt.ToString("h:mm tt");
    public string FullTimestamp => Entry.CompletedAt.ToString("dddd, MMMM d, yyyy 'at' h:mm:ss tt");
    public string SizeText => Entry.SizeBytes > 0 ? FileSizeFormatter.FormatBytes(Entry.SizeBytes) : "";
    public string Summary { get; }
    public string SearchText { get; }
    public bool CanReveal => Outcome == HistoryOutcome.Moved && !string.IsNullOrWhiteSpace(Entry.DestinationFolder);

    public string RevealToolTip => CanReveal ? $"Show in folder\n{Entry.DestinationFolder}" : "";

    private static string BuildSummary(TransferHistoryEntry entry, HistoryOutcome outcome)
    {
        var message = entry.Message?.Trim();
        if (string.IsNullOrEmpty(message))
        {
            return outcome switch
            {
                HistoryOutcome.Moved => "Moved",
                HistoryOutcome.Deleted => "Deleted old MKV",
                HistoryOutcome.Skipped => "Skipped",
                _ => "Failed"
            };
        }

        // Transfer messages embed the file name ("Moved: x.mp4", "Error deleting x.mkv: denied");
        // the row already shows it, so strip it out of the summary.
        if (!string.IsNullOrEmpty(entry.FileName))
            message = message.Replace(" " + entry.FileName, "", StringComparison.OrdinalIgnoreCase);
        message = message.Trim().TrimEnd(':').Trim();

        return message switch
        {
            "Skipped (already at destination)" => "Skipped · already at destination",
            "Failed" => "Transfer failed",
            _ => message
        };
    }
}
