using OBS.RecordingsTransfer.Models;
using OBS.RecordingsTransfer.Services;

namespace OBS.RecordingsTransfer.ViewModels;

/// <summary>A pending or in-progress queue row. Finished work becomes a <see cref="HistoryItemViewModel"/>.</summary>
public class TransferActionViewModel : ViewModelBase
{
    private TransferActionStatus _status = TransferActionStatus.Pending;
    private TransferActionType _actionType;
    private double _progress;
    private string _label;
    private long _totalBytes;
    private long _bytesTransferred;
    private string? _statusMessage;

    public TransferActionViewModel(TransferActionPlan plan)
    {
        FileName = plan.FileName;
        SourcePath = plan.SourcePath;
        _actionType = plan.ActionType;
        _label = plan.Description;
        _totalBytes = plan.SizeBytes;
    }

    /// <summary>Row for work the transfer reports that was not in the visible plan (e.g. a recovered transfer).</summary>
    public TransferActionViewModel(string fileName, TransferActionType actionType)
    {
        FileName = fileName;
        _actionType = actionType;
        _label = fileName;
    }

    public string FileName { get; }
    public string? SourcePath { get; private set; }

    public TransferActionType ActionType
    {
        get => _actionType;
        set
        {
            if (SetProperty(ref _actionType, value))
                RaiseDisplayChanged();
        }
    }

    /// <summary>Plan description, used to detect plan changes.</summary>
    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    public TransferActionStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsInProgress));
                RaiseDisplayChanged();
            }
        }
    }

    public bool IsInProgress => Status == TransferActionStatus.InProgress;

    /// <summary>True while bytes are actually being copied (drives the row progress bar).</summary>
    public bool ShowsCopyProgress => IsInProgress && ActionType == TransferActionType.Move;

    /// <summary>True for work that is busy but has no measurable progress (remux wait, delete).</summary>
    public bool ShowsIndeterminateProgress =>
        IsInProgress && ActionType is TransferActionType.WaitingRemux or TransferActionType.Delete;

    public double Progress
    {
        get => _progress;
        set
        {
            if (SetProperty(ref _progress, value))
                OnPropertyChanged(nameof(PercentText));
        }
    }

    public long TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (SetProperty(ref _totalBytes, value))
                RaiseDisplayChanged();
        }
    }

    public long BytesTransferred
    {
        get => _bytesTransferred;
        set
        {
            if (SetProperty(ref _bytesTransferred, value))
                OnPropertyChanged(nameof(Subtitle));
        }
    }

    /// <summary>Transient step reported by the transfer, e.g. "Verifying..." or "Removing original...".</summary>
    public string? StatusMessage
    {
        get => _statusMessage;
        set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(Subtitle));
        }
    }

    public string SizeText => TotalBytes > 0 ? FileSizeFormatter.FormatBytes(TotalBytes) : "";

    public string PercentText => ShowsCopyProgress ? $"{Math.Clamp(Progress, 0, 1) * 100:0}%" : "";

    public string Subtitle => (Status, ActionType) switch
    {
        (TransferActionStatus.InProgress, TransferActionType.Move) when !string.IsNullOrWhiteSpace(StatusMessage) => StatusMessage!,
        (TransferActionStatus.InProgress, TransferActionType.Move) when TotalBytes > 0 =>
            $"{FileSizeFormatter.FormatBytes(BytesTransferred)} of {FileSizeFormatter.FormatBytes(TotalBytes)}",
        (TransferActionStatus.InProgress, TransferActionType.Move) => "Copying…",
        (TransferActionStatus.InProgress, TransferActionType.WaitingRemux) => "Waiting for OBS to finish the remux…",
        (TransferActionStatus.InProgress, TransferActionType.Delete) => "Deleting…",
        (_, TransferActionType.Move) => "Ready to move",
        (_, TransferActionType.WaitingRemux) => "Waiting for remux to finish",
        (_, TransferActionType.Delete) => "Old MKV · will be deleted",
        (_, TransferActionType.Skip) => "Already at destination · will be skipped",
        _ => ""
    };

    public void ApplyPlan(TransferActionPlan plan)
    {
        ActionType = plan.ActionType;
        Label = plan.Description;
        if (plan.SourcePath != null)
            SourcePath = plan.SourcePath;
        if (!IsInProgress && plan.SizeBytes > 0)
            TotalBytes = plan.SizeBytes;
    }

    /// <summary>Returns an interrupted row to the waiting state.</summary>
    public void ResetToPending()
    {
        Status = TransferActionStatus.Pending;
        Progress = 0;
        BytesTransferred = 0;
        StatusMessage = null;
    }

    private void RaiseDisplayChanged()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(ShowsCopyProgress));
        OnPropertyChanged(nameof(ShowsIndeterminateProgress));
    }
}
