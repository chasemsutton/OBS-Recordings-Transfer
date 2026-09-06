using OBS.RecordingsTransfer.Models;

namespace OBS.RecordingsTransfer.ViewModels;

public class TransferActionViewModel : ViewModelBase
{
    private TransferActionStatus _status = TransferActionStatus.Pending;
    private TransferActionType _actionType;
    private double _progress;
    private string _progressText = "";
    private string _label;
    private DateTime? _completedAt;

    public TransferActionViewModel(TransferActionPlan plan)
    {
        FileName = plan.FileName;
        _actionType = plan.ActionType;
        _label = plan.Description;
    }

    public string FileName { get; }

    public TransferActionType ActionType
    {
        get => _actionType;
        set => SetProperty(ref _actionType, value);
    }

    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public DateTime? CompletedAt
    {
        get => _completedAt;
        set => SetProperty(ref _completedAt, value);
    }

    /// <summary>Finished items kept in the queue under any new pending work.</summary>
    public bool IsHistoryItem =>
        Status is TransferActionStatus.Complete
            or TransferActionStatus.Failed
            or TransferActionStatus.Skipped;

    public TransferActionStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public double Progress
    {
        get => _progress;
        set => SetProperty(ref _progress, value);
    }

    public string ProgressText
    {
        get => _progressText;
        set => SetProperty(ref _progressText, value);
    }

    public void MarkCompleted(DateTime completedAt, string? message = null)
    {
        Status = TransferActionStatus.Complete;
        Progress = 1;
        ProgressText = "";
        CompletedAt = completedAt;
        Label = FormatFinishedLabel(message ?? DefaultCompletedLabel(), completedAt);
    }

    public void MarkSkipped(DateTime completedAt, string? message = null)
    {
        Status = TransferActionStatus.Skipped;
        ProgressText = "";
        CompletedAt = completedAt;
        if (!string.IsNullOrWhiteSpace(message))
            Label = FormatFinishedLabel(message, completedAt);
    }

    public void MarkFailed(DateTime completedAt, string? message = null)
    {
        Status = TransferActionStatus.Failed;
        ProgressText = "";
        CompletedAt = completedAt;
        if (!string.IsNullOrWhiteSpace(message))
            Label = FormatFinishedLabel(message, completedAt);
        else
            Label = FormatFinishedLabel($"Failed: {FileName}", completedAt);
    }

    private string DefaultCompletedLabel() => ActionType switch
    {
        TransferActionType.Delete => $"Deleted old MKV: {FileName}",
        TransferActionType.Skip => $"Skipped: {FileName}",
        _ => $"Moved: {FileName}"
    };

    /// <summary>
    /// Formats finished queue labels like: Deleted old MKV (9:15 AM): filename.mp4
    /// </summary>
    private string FormatFinishedLabel(string text, DateTime completedAt)
    {
        var stamp = completedAt.ToString("h:mm tt");
        var fileSuffix = $": {FileName}";

        if (!string.IsNullOrEmpty(FileName)
            && text.EndsWith(fileSuffix, StringComparison.OrdinalIgnoreCase))
        {
            var description = text[..^fileSuffix.Length].TrimEnd();
            return $"{description} ({stamp}): {FileName}";
        }

        return $"{text} ({stamp})";
    }
}
