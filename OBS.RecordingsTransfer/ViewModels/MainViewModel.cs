using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Shell;
using OBS.RecordingsTransfer.Converters;
using OBS.RecordingsTransfer.Models;
using OBS.RecordingsTransfer.Services;
using OBS.RecordingsTransfer.Views;

namespace OBS.RecordingsTransfer.ViewModels;

public enum StatusKind
{
    Idle,
    Active,
    Watching,
    Warning,
    Error
}

/// <summary>The badge drawn on the taskbar icon's corner, highest priority last.</summary>
public enum TaskbarBadge
{
    None,
    /// <summary>Continuous mode is watching for recordings.</summary>
    Continuous,
    /// <summary>Everything queued has moved (shown for a while).</summary>
    Done,
    /// <summary>A recording was found, but OBS hasn't finished it yet.</summary>
    Waiting,
    Transferring,
    Error
}

public enum PrimaryActionKind
{
    Run,
    Cancel,
    Stop,
    KeepOpen
}

public class MainViewModel : ViewModelBase
{
    public const string AppTitle = "OBS Recordings Transfer";

    /// <summary>The main queue shows today plus the previous 28 days (4 weeks + 1 day); older entries live in History.</summary>
    public const int RecentHistoryDays = 28;

    private const int MaxLogEntries = 5000;

    private static readonly HashSet<string> AutoSaveProperties = new(StringComparer.Ordinal)
    {
        nameof(SourcePath),
        nameof(DestinationPath),
        nameof(MaxFileAgeDays),
        nameof(MinFreeSpaceGb),
        nameof(AutoCloseSeconds),
        nameof(TaskbarBadgesEnabled),
        nameof(SuccessBadgeMinutes),
        nameof(ContinuousBadgeEnabled),
        nameof(VerifyTransfer),
        nameof(VerifyRemux),
        nameof(CheckRemuxComplete),
        nameof(AssumeNoDirectMp4Recording),
        nameof(TransferMode),
        nameof(AutoRunDelayText),
        nameof(StartWithWindows),
        nameof(StartMinimized),
        nameof(CheckForUpdatesOnStartup),
        nameof(UpdateChannelName),
        nameof(SkipDestinationYearWarning),
        nameof(ShowSettingsPanel),
        nameof(ThemePreference),
        nameof(WindowWidth),
        nameof(WindowHeight),
        nameof(SettingsExtraWidth)
    };

    private static readonly HashSet<string> QueueRefreshProperties = new(StringComparer.Ordinal)
    {
        nameof(SourcePath),
        nameof(DestinationPath),
        nameof(MaxFileAgeDays),
        nameof(MinFreeSpaceGb),
        nameof(CheckRemuxComplete),
        nameof(AssumeNoDirectMp4Recording)
    };

    private readonly ConfigService _configService;
    private readonly LoggingService _loggingService;
    private readonly TransferService _transferService;
    private readonly UpdateService _updateService;
    private CancellationTokenSource? _autoCloseCts;
    private CancellationTokenSource? _autoStartCts;
    private CancellationTokenSource? _transferCts;
    private CancellationTokenSource? _continuousCts;
    private CancellationTokenSource? _queueRefreshCts;
    private CancellationTokenSource? _queueRefreshDebounceCts;
    private CancellationTokenSource? _destinationWriteCheckCts;
    private bool _isClosing;
    private int _queueRefreshRunning;
    private DestinationReachabilityStatus _lastDestinationExistsStatus = DestinationReachabilityStatus.NotConfigured;
    private const int QueueRefreshIntervalMs = 3000;
    private const int ContinuousPollIntervalMs = 3000;

    private string _sourcePath = "";
    private string _destinationPath = "";
    private int _maxFileAgeDays = 90;
    private double _minFreeSpaceGb = 25;
    private int _autoCloseSeconds = 15;
    private bool _taskbarBadgesEnabled = true;
    private int _successBadgeMinutes = 15;
    private bool _continuousBadgeEnabled = true;
    private TaskbarBadge _taskbarBadge;
    private bool _doneBadgeActive;
    /// <summary>The last transfer failed; the red badge stays until a transfer succeeds.</summary>
    private bool _badgeError;
    private System.Windows.Threading.DispatcherTimer? _successBadgeTimer;
    private bool _verifyTransfer;
    private bool _verifyRemux;
    private bool _checkRemuxComplete = true;
    private bool _assumeNoDirectMp4Recording;
    private TransferMode _transferMode = TransferMode.None;
    private string _autoRunDelayText = "5";
    private bool _startWithWindows;
    private bool _startMinimized;
    private bool _checkForUpdatesOnStartup = true;
    private string _updateChannelName = "Stable";
    private bool _skipDestinationYearWarning;
    private AppTheme _themePreference = AppTheme.System;
    private bool _isRunning;
    private bool _isCheckingForUpdates;
    private string _statusText = "Ready";
    private int _detectedCount;
    private int _movedCount;
    private int _deletedCount;
    private int _leftCount;
    private bool _hasRunResult;
    private bool _isLoadingSettings;
    private CancellationTokenSource? _autoSaveCts;
    private bool _isAutoCloseCountdownActive;
    private bool _showSettingsPanel = true;
    private bool _isAutoStartCountdownActive;
    private string _autoStartCountdownText = "";
    private double _autoStartCountdownProgress;
    private bool _isActivityTabSelected;
    private string? _destinationIssue;

    // Status presentation
    private string _statusHeadline = "Ready";
    private StatusKind _statusKind = StatusKind.Idle;
    private PrimaryActionKind _primaryActionKind = PrimaryActionKind.Run;
    private bool _lastRunFailed;

    // Aggregate progress for the current run (drives the overview bar, window title and taskbar).
    private AppSettings? _runSettings;
    private long _runCompletedBytes;
    private readonly HashSet<string> _runFinishedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stopwatch _speedClock = new();
    private double _speedSampleSeconds = -1;
    private long _speedSampleBytes;
    private double _bytesPerSecond;
    private bool _isShowingTransferError;
    private bool _showOverallProgress;
    private bool _isOverallIndeterminate;
    private double _overallProgress;
    private string _overallProgressText = "";
    private string _overallDetailText = "";
    private TaskbarItemProgressState _taskbarProgressState = TaskbarItemProgressState.None;
    private double _taskbarProgressValue;
    private string _windowTitle = AppTitle;

    // History
    private HashSet<string> _activeSkipNames = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _recentHistoryAnchor = DateTime.Today;

    public MainViewModel()
    {
        _configService = new ConfigService();
        _loggingService = new LoggingService();
        _transferService = new TransferService(_loggingService);
        _updateService = new UpdateService();
        // Transfer log lines reach the activity log through the progress callback (in order, on the UI thread).
        // Subscribing to LoggingService.LogMessage as well used to append every line twice.

        AppVersion = $"v{_updateService.CurrentVersion}";

        ActiveItems = new ObservableCollection<TransferActionViewModel>();
        ActiveItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasActiveItems));
            OnPropertyChanged(nameof(ActiveCountText));
        };
        LogEntries = new ObservableCollection<LogEntry>();
        UpdateChannels = new ObservableCollection<string> { "Stable", "Beta" };

        HistoryItems = new ObservableCollection<HistoryItemViewModel>(
            TransferHistoryStore.LoadAll().Select(e => new HistoryItemViewModel(e)));
        RecentHistoryView = CreateHistoryView(HistoryItems, o => IsRecentHistoryVisible((HistoryItemViewModel)o));

        PropertyChanged += (_, e) =>
        {
            if (_isLoadingSettings || e.PropertyName == null)
                return;

            if (AutoSaveProperties.Contains(e.PropertyName))
                ScheduleAutoSave();

            if (QueueRefreshProperties.Contains(e.PropertyName))
                ScheduleQueueRefresh();

            if (e.PropertyName == nameof(DestinationPath))
                ScheduleDestinationWriteCheck();
        };

        LoadSettings();

        RunTransferCommand = new RelayCommand(_ => _ = RunTransferAsync(), _ => !IsRunning && !IsAutoStartCountdownActive && TransferMode != TransferMode.Continuous);
        TransferPrimaryCommand = new RelayCommand(
            _ =>
            {
                if (IsAutoCloseCountdownActive)
                    CancelAutoClose(keepOpen: true);
                else if (IsAutoStartCountdownActive)
                    CancelAutoStart();
                else if (ShowStopTransferButton)
                    StopTransfer(resetContinuousToNone: IsContinuousMode);
                else
                    _ = RunTransferAsync();
            },
            _ => true);
        BrowseSourceCommand = new RelayCommand(_ => BrowseFolder(SourcePath, path => SourcePath = path));
        BrowseDestinationCommand = new RelayCommand(_ => BrowseFolder(DestinationPath, path => DestinationPath = path));
        OpenSourceFolderCommand = new RelayCommand(_ => ShellService.OpenFolder(SourcePath), _ => Directory.Exists(SourcePath));
        OpenDestinationFolderCommand = new RelayCommand(_ => ShellService.OpenFolder(DestinationPath), _ => Directory.Exists(DestinationPath));
        ClearLogCommand = new RelayCommand(_ => LogEntries.Clear());
        CopyLogCommand = new RelayCommand(_ => CopyLog(), _ => LogEntries.Count > 0);
        OpenLogFolderCommand = new RelayCommand(_ => OpenLogFolder());
        CheckForUpdatesCommand = new RelayCommand(_ => _ = CheckForUpdatesAsync(manual: true), _ => !IsCheckingForUpdates);
        ToggleSettingsPanelCommand = new RelayCommand(_ => ShowSettingsPanel = !ShowSettingsPanel);
        ShowHistoryCommand = new RelayCommand(_ => RequestShowHistory?.Invoke());
        ShowQueueTabCommand = new RelayCommand(_ => IsActivityTabSelected = false);

        UpdateStatusPresentation();
    }

    public event Action<bool>? SettingsPanelVisibilityChanged;
    public event Action? RequestClose;
    public event Action? RequestShowHistory;

    public string AppVersion { get; }
    public ObservableCollection<TransferActionViewModel> ActiveItems { get; }
    public ObservableCollection<HistoryItemViewModel> HistoryItems { get; }
    public ObservableCollection<LogEntry> LogEntries { get; }
    public ObservableCollection<string> UpdateChannels { get; }

    /// <summary>Finished work from the last 4 weeks (+1 day), grouped by day, newest first.</summary>
    public ListCollectionView RecentHistoryView { get; }

    public bool HasActiveItems => ActiveItems.Count > 0;
    public string ActiveCountText => ActiveItems.Count.ToString();
    public bool HasRecentHistory => RecentHistoryView.Count > 0;
    public int TotalHistoryCount => HistoryItems.Count;
    public string FullHistoryButtonText => HistoryItems.Count > RecentHistoryView.Count
        ? $"View full history ({HistoryItems.Count:N0})"
        : "View full history";

    #region Settings

    public string SourcePath
    {
        get => _sourcePath;
        set
        {
            if (SetProperty(ref _sourcePath, value))
                OnPropertyChanged(nameof(SourceDisplay));
        }
    }

    public string DestinationPath
    {
        get => _destinationPath;
        set
        {
            if (SetProperty(ref _destinationPath, value))
                OnPropertyChanged(nameof(DestinationDisplay));
        }
    }

    public string SourceDisplay => string.IsNullOrWhiteSpace(SourcePath) ? "Not set" : SourcePath;
    public string DestinationDisplay => string.IsNullOrWhiteSpace(DestinationPath) ? "Not set — choose one in Settings" : DestinationPath;

    /// <summary>Short problem label shown next to the destination (null when it is fine).</summary>
    public string? DestinationIssue
    {
        get => _destinationIssue;
        private set
        {
            if (SetProperty(ref _destinationIssue, value))
            {
                OnPropertyChanged(nameof(HasDestinationIssue));
                UpdateStatusPresentation();
            }
        }
    }

    public bool HasDestinationIssue => !string.IsNullOrEmpty(DestinationIssue);

    public int MaxFileAgeDays
    {
        get => _maxFileAgeDays;
        set => SetProperty(ref _maxFileAgeDays, value);
    }

    public double MinFreeSpaceGb
    {
        get => _minFreeSpaceGb;
        set => SetProperty(ref _minFreeSpaceGb, value);
    }

    public int AutoCloseSeconds
    {
        get => _autoCloseSeconds;
        set => SetProperty(ref _autoCloseSeconds, value);
    }

    public bool TaskbarBadgesEnabled
    {
        get => _taskbarBadgesEnabled;
        set
        {
            if (!SetProperty(ref _taskbarBadgesEnabled, value))
                return;
            if (!value)
                ClearTaskbarSuccessBadge();
            UpdateStatusPresentation();
        }
    }

    /// <summary>How long the green "done" check stays up. 0 = until the next transfer or the app restarts.</summary>
    public int SuccessBadgeMinutes
    {
        get => _successBadgeMinutes;
        set => SetProperty(ref _successBadgeMinutes, Math.Max(0, value));
    }

    public bool ContinuousBadgeEnabled
    {
        get => _continuousBadgeEnabled;
        set
        {
            if (SetProperty(ref _continuousBadgeEnabled, value))
                UpdateStatusPresentation();
        }
    }

    /// <summary>The status badge on the taskbar icon, so a glance at the taskbar says what the app is doing.</summary>
    public TaskbarBadge TaskbarBadge
    {
        get => _taskbarBadge;
        private set => SetProperty(ref _taskbarBadge, value);
    }

    public bool VerifyTransfer
    {
        get => _verifyTransfer;
        set => SetProperty(ref _verifyTransfer, value);
    }

    public bool VerifyRemux
    {
        get => _verifyRemux;
        set => SetProperty(ref _verifyRemux, value);
    }

    public bool CheckRemuxComplete
    {
        get => _checkRemuxComplete;
        set
        {
            if (SetProperty(ref _checkRemuxComplete, value))
                _transferService.RemuxTracker.InvalidateCache();
        }
    }

    public bool AssumeNoDirectMp4Recording
    {
        get => _assumeNoDirectMp4Recording;
        set
        {
            if (SetProperty(ref _assumeNoDirectMp4Recording, value))
                _transferService.RemuxTracker.InvalidateCache();
        }
    }

    public TransferMode TransferMode
    {
        get => _transferMode;
        set
        {
            var previous = _transferMode;
            if (!SetProperty(ref _transferMode, value))
                return;

            RaiseTransferModeChanged();

            if (_isLoadingSettings)
                return;

            if (value == TransferMode.Continuous)
            {
                StartContinuousMode();
            }
            else
            {
                StopContinuousLoopOnly();
                if (previous == TransferMode.Continuous)
                {
                    _transferCts?.Cancel();
                    if (!IsRunning && !_isClosing)
                        StatusText = "Ready";
                }
            }
        }
    }

    public bool IsTransferModeNone
    {
        get => TransferMode == TransferMode.None;
        set { if (value) TransferMode = TransferMode.None; }
    }

    public bool IsTransferModeAutoStart
    {
        get => TransferMode == TransferMode.AutoStart;
        set { if (value) TransferMode = TransferMode.AutoStart; }
    }

    public bool IsTransferModeContinuous
    {
        get => TransferMode == TransferMode.Continuous;
        set { if (value) TransferMode = TransferMode.Continuous; }
    }

    public bool IsContinuousMode => TransferMode == TransferMode.Continuous;

    public string TransferModeDescription => TransferMode switch
    {
        TransferMode.AutoStart => "Runs one transfer shortly after the app opens, then stops.",
        TransferMode.Continuous => "Keeps watching and moves recordings as soon as OBS finishes them.",
        _ => "Transfers only run when you press Run transfer."
    };

    /// <summary>
    /// While something is happening (watching, transferring, countdowns) the mode selector folds
    /// down to the current mode and the action button sits beside it on one row.
    /// </summary>
    public bool IsModeFolded => PrimaryActionKind != PrimaryActionKind.Run;

    public bool ShowStopTransferButton =>
        (IsRunning || IsContinuousMode)
        && !IsAutoStartCountdownActive
        && !IsAutoCloseCountdownActive;

    public string AutoRunDelayText
    {
        get => _autoRunDelayText;
        set => SetProperty(ref _autoRunDelayText, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool StartMinimized
    {
        get => _startMinimized;
        set => SetProperty(ref _startMinimized, value);
    }

    public bool CheckForUpdatesOnStartup
    {
        get => _checkForUpdatesOnStartup;
        set => SetProperty(ref _checkForUpdatesOnStartup, value);
    }

    public string UpdateChannelName
    {
        get => _updateChannelName;
        set
        {
            if (SetProperty(ref _updateChannelName, value))
            {
                OnPropertyChanged(nameof(IsUpdateChannelStable));
                OnPropertyChanged(nameof(IsUpdateChannelBeta));
            }
        }
    }

    public bool IsUpdateChannelStable
    {
        get => ParseUpdateChannel() == UpdateChannel.Stable;
        set { if (value) UpdateChannelName = UpdateChannel.Stable.ToString(); }
    }

    public bool IsUpdateChannelBeta
    {
        get => ParseUpdateChannel() == UpdateChannel.Beta;
        set { if (value) UpdateChannelName = UpdateChannel.Beta.ToString(); }
    }

    public bool SkipDestinationYearWarning
    {
        get => _skipDestinationYearWarning;
        set => SetProperty(ref _skipDestinationYearWarning, value);
    }

    public AppTheme ThemePreference
    {
        get => _themePreference;
        set
        {
            if (!SetProperty(ref _themePreference, value))
                return;
            OnPropertyChanged(nameof(IsThemeSystem));
            OnPropertyChanged(nameof(IsThemeLight));
            OnPropertyChanged(nameof(IsThemeDark));
            ThemeManager.Apply(value);
        }
    }

    public bool IsThemeSystem
    {
        get => ThemePreference == AppTheme.System;
        set { if (value) ThemePreference = AppTheme.System; }
    }

    public bool IsThemeLight
    {
        get => ThemePreference == AppTheme.Light;
        set { if (value) ThemePreference = AppTheme.Light; }
    }

    public bool IsThemeDark
    {
        get => ThemePreference == AppTheme.Dark;
        set { if (value) ThemePreference = AppTheme.Dark; }
    }

    #endregion

    #region State

    public bool IsCheckingForUpdates
    {
        get => _isCheckingForUpdates;
        set
        {
            if (SetProperty(ref _isCheckingForUpdates, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(ShowStopTransferButton));
                CommandManager.InvalidateRequerySuggested();
                UpdateStatusPresentation();
                UpdateOverallProgress();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (SetProperty(ref _statusText, value))
                OnPropertyChanged(nameof(StatusDetail));
        }
    }

    public string StatusHeadline
    {
        get => _statusHeadline;
        private set
        {
            if (SetProperty(ref _statusHeadline, value))
                OnPropertyChanged(nameof(StatusDetail));
        }
    }

    /// <summary>
    /// Secondary status line under the headline; hidden when it would just repeat the headline, or
    /// while the overall progress block is already showing what's happening.
    /// </summary>
    public string StatusDetail =>
        ShowOverallProgress || string.Equals(StatusText, StatusHeadline, StringComparison.OrdinalIgnoreCase)
            ? ""
            : StatusText;

    public StatusKind StatusKind
    {
        get => _statusKind;
        private set
        {
            if (SetProperty(ref _statusKind, value))
                OnPropertyChanged(nameof(IsStatusPulsing));
        }
    }

    /// <summary>The status dot pulses while the app is actively working or watching.</summary>
    public bool IsStatusPulsing => StatusKind is StatusKind.Active or StatusKind.Watching;

    public PrimaryActionKind PrimaryActionKind
    {
        get => _primaryActionKind;
        private set
        {
            if (SetProperty(ref _primaryActionKind, value))
            {
                OnPropertyChanged(nameof(PrimaryActionText));
                OnPropertyChanged(nameof(PrimaryActionGlyph));
                OnPropertyChanged(nameof(IsModeFolded));
            }
        }
    }

    public string PrimaryActionText => PrimaryActionKind switch
    {
        PrimaryActionKind.KeepOpen => "Keep app open",
        PrimaryActionKind.Cancel => "Cancel auto-start",
        PrimaryActionKind.Stop => IsContinuousMode ? "Stop watching" : "Stop transfer",
        _ => "Run transfer"
    };

    public string PrimaryActionGlyph => PrimaryActionKind switch
    {
        PrimaryActionKind.KeepOpen => "",
        PrimaryActionKind.Cancel => "",
        PrimaryActionKind.Stop => "",
        _ => ""
    };

    public bool IsAutoCloseCountdownActive
    {
        get => _isAutoCloseCountdownActive;
        set
        {
            if (SetProperty(ref _isAutoCloseCountdownActive, value))
            {
                OnPropertyChanged(nameof(ShowStopTransferButton));
                CommandManager.InvalidateRequerySuggested();
                UpdateStatusPresentation();
            }
        }
    }

    public bool ShowSettingsPanel
    {
        get => _showSettingsPanel;
        set
        {
            if (SetProperty(ref _showSettingsPanel, value))
            {
                OnPropertyChanged(nameof(SettingsToggleToolTip));
                SettingsPanelVisibilityChanged?.Invoke(value);
            }
        }
    }

    public string SettingsToggleToolTip => ShowSettingsPanel ? "Hide settings" : "Show settings";

    // Window layout (owned by MainWindow, persisted with the other settings).
    private double _windowWidth = AppSettings.DefaultWindowWidth;
    private double _windowHeight = AppSettings.DefaultWindowHeight;
    private double _settingsExtraWidth;

    public double WindowWidth
    {
        get => _windowWidth;
        set => SetProperty(ref _windowWidth, Math.Round(value));
    }

    public double WindowHeight
    {
        get => _windowHeight;
        set => SetProperty(ref _windowHeight, Math.Round(value));
    }

    public double SettingsExtraWidth
    {
        get => _settingsExtraWidth;
        set => SetProperty(ref _settingsExtraWidth, Math.Round(value));
    }

    public bool IsAutoStartCountdownActive
    {
        get => _isAutoStartCountdownActive;
        set
        {
            if (SetProperty(ref _isAutoStartCountdownActive, value))
            {
                OnPropertyChanged(nameof(ShowStopTransferButton));
                CommandManager.InvalidateRequerySuggested();
                UpdateStatusPresentation();
            }
        }
    }

    public string AutoStartCountdownText
    {
        get => _autoStartCountdownText;
        set => SetProperty(ref _autoStartCountdownText, value);
    }

    public double AutoStartCountdownProgress
    {
        get => _autoStartCountdownProgress;
        set => SetProperty(ref _autoStartCountdownProgress, value);
    }

    public bool IsActivityTabSelected
    {
        get => _isActivityTabSelected;
        set
        {
            if (SetProperty(ref _isActivityTabSelected, value))
                OnPropertyChanged(nameof(IsQueueTabSelected));
        }
    }

    public bool IsQueueTabSelected
    {
        get => !IsActivityTabSelected;
        set => IsActivityTabSelected = !value;
    }

    public int DetectedCount
    {
        get => _detectedCount;
        set => SetProperty(ref _detectedCount, value);
    }

    public int MovedCount
    {
        get => _movedCount;
        set => SetProperty(ref _movedCount, value);
    }

    public int DeletedCount
    {
        get => _deletedCount;
        set => SetProperty(ref _deletedCount, value);
    }

    public int LeftCount
    {
        get => _leftCount;
        set => SetProperty(ref _leftCount, value);
    }

    /// <summary>True once a transfer has finished in this session (shows the last-run counters).</summary>
    public bool HasRunResult
    {
        get => _hasRunResult;
        set => SetProperty(ref _hasRunResult, value);
    }

    #endregion

    #region Overall progress / taskbar

    public bool ShowOverallProgress
    {
        get => _showOverallProgress;
        private set
        {
            if (SetProperty(ref _showOverallProgress, value))
                OnPropertyChanged(nameof(StatusDetail));
        }
    }

    public bool IsOverallIndeterminate
    {
        get => _isOverallIndeterminate;
        private set => SetProperty(ref _isOverallIndeterminate, value);
    }

    public double OverallProgress
    {
        get => _overallProgress;
        private set => SetProperty(ref _overallProgress, value);
    }

    public string OverallProgressText
    {
        get => _overallProgressText;
        private set => SetProperty(ref _overallProgressText, value);
    }

    public string OverallDetailText
    {
        get => _overallDetailText;
        private set => SetProperty(ref _overallDetailText, value);
    }

    public TaskbarItemProgressState TaskbarProgressState
    {
        get => _taskbarProgressState;
        private set => SetProperty(ref _taskbarProgressState, value);
    }

    public double TaskbarProgressValue
    {
        get => _taskbarProgressValue;
        private set => SetProperty(ref _taskbarProgressValue, value);
    }

    public string WindowTitle
    {
        get => _windowTitle;
        private set => SetProperty(ref _windowTitle, value);
    }

    #endregion

    public ICommand RunTransferCommand { get; }
    public ICommand TransferPrimaryCommand { get; }
    public ICommand BrowseSourceCommand { get; }
    public ICommand BrowseDestinationCommand { get; }
    public ICommand OpenSourceFolderCommand { get; }
    public ICommand OpenDestinationFolderCommand { get; }
    public ICommand ClearLogCommand { get; }
    public ICommand CopyLogCommand { get; }
    public ICommand OpenLogFolderCommand { get; }
    public ICommand CheckForUpdatesCommand { get; }
    public ICommand ToggleSettingsPanelCommand { get; }
    public ICommand ShowHistoryCommand { get; }
    public ICommand ShowQueueTabCommand { get; }

    public async Task InitializeAsync()
    {
        if (!FFmpegService.IsAvailable())
            AppendLog("Note: FFmpeg not found. Remux validation will be skipped unless FFmpeg is installed.");

        await RunDestinationWriteCheckAsync(alertOnFailure: true);
        await RefreshTransferQueueAsync(logToActivity: false);
        StartQueueRefreshLoop();

        if (CheckForUpdatesOnStartup)
            await CheckForUpdatesAsync(manual: false);

        if (TransferMode == TransferMode.Continuous)
        {
            if (_isClosing)
                return;

            var delay = ParseAutoRunDelay();
            if (delay > 0)
            {
                if (!await StartAutoStartCountdownAsync(delay))
                    return;
            }

            if (_isClosing || TransferMode != TransferMode.Continuous)
                return;

            StartContinuousMode();
            return;
        }

        if (TransferMode == TransferMode.AutoStart)
        {
            if (_isClosing)
                return;

            var delay = ParseAutoRunDelay();
            if (delay > 0)
            {
                if (!await StartAutoStartCountdownAsync(delay))
                    return;
            }

            if (_isClosing)
                return;

            await RunTransferAsync();
        }
    }

    #region History

    public static ListCollectionView CreateHistoryView(ObservableCollection<HistoryItemViewModel> source, Predicate<object> filter)
    {
        var view = new ListCollectionView(source) { Filter = filter };
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HistoryItemViewModel.Day))
        {
            CustomSort = DayGroupComparer.NewestFirst
        });
        return view;
    }

    private bool IsRecentHistoryVisible(HistoryItemViewModel item)
    {
        if (item.Day < _recentHistoryAnchor.AddDays(-RecentHistoryDays))
            return false;

        // A file that keeps getting skipped (already at destination) is still listed in the queue above;
        // don't repeat it in the completed list.
        return !(item.Outcome == HistoryOutcome.Skipped && _activeSkipNames.Contains(item.FileName));
    }

    private void RefreshRecentHistory()
    {
        _recentHistoryAnchor = DateTime.Today;
        RecentHistoryView.Refresh();
        RaiseHistoryCountsChanged();
    }

    private void RaiseHistoryCountsChanged()
    {
        OnPropertyChanged(nameof(HasRecentHistory));
        OnPropertyChanged(nameof(TotalHistoryCount));
        OnPropertyChanged(nameof(FullHistoryButtonText));
    }

    private void AddHistoryEntry(TransferHistoryEntry entry)
    {
        if (entry.Status == TransferActionStatus.Skipped)
        {
            // Files left in the source (already at destination) are re-skipped on every run; record them once.
            var previous = HistoryItems.FirstOrDefault(h => string.Equals(h.FileName, entry.FileName, StringComparison.OrdinalIgnoreCase));
            if (previous != null
                && previous.Entry.Status == TransferActionStatus.Skipped
                && string.Equals(previous.Entry.Message, entry.Message, StringComparison.Ordinal))
                return;
        }

        TransferHistoryStore.Append(entry);
        HistoryItems.Insert(0, new HistoryItemViewModel(entry));
        RaiseHistoryCountsChanged();
    }

    public void ClearHistory()
    {
        TransferHistoryStore.Clear();
        HistoryItems.Clear();
        RaiseHistoryCountsChanged();
        AppendLog("Transfer history cleared.");
    }

    #endregion

    private void StartQueueRefreshLoop()
    {
        _queueRefreshCts?.Cancel();
        _queueRefreshCts = new CancellationTokenSource();
        var token = _queueRefreshCts.Token;
        _ = RunQueueRefreshLoopAsync(token);
    }

    private async Task RunQueueRefreshLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(QueueRefreshIntervalMs, token);
                if (_isClosing)
                    continue;

                // Roll the 4-week window (and the "Today"/"Yesterday" labels) over at midnight.
                if (DateTime.Today != _recentHistoryAnchor)
                    RefreshRecentHistory();

                try
                {
                    await RefreshTransferQueueAsync(logToActivity: false);
                    await RunDestinationExistsCheckAsync(alertOnTransition: true);
                }
                catch
                {
                    // Keep polling even if one scan fails (missing path, network share, etc.).
                }
            }
        }
        catch (OperationCanceledException)
        {
            // expected on close
        }
    }

    private void ScheduleQueueRefresh()
    {
        _queueRefreshDebounceCts?.Cancel();
        _queueRefreshDebounceCts = new CancellationTokenSource();
        var token = _queueRefreshDebounceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher == null || token.IsCancellationRequested || _isClosing)
                    return;

                await dispatcher.InvokeAsync(() => RefreshTransferQueueAsync(logToActivity: false));
            }
            catch (OperationCanceledException)
            {
                // expected when another change arrives before the delay finishes
            }
            catch
            {
                // Ignore dispatcher/shutdown races while typing a path.
            }
        }, token);
    }

    private void ScheduleDestinationWriteCheck()
    {
        if (_isLoadingSettings)
            return;

        _destinationWriteCheckCts?.Cancel();
        _destinationWriteCheckCts = new CancellationTokenSource();
        var token = _destinationWriteCheckCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                if (token.IsCancellationRequested || _isClosing)
                    return;

                await RunDestinationWriteCheckAsync(alertOnFailure: true);
            }
            catch (OperationCanceledException)
            {
                // expected when another change arrives before the delay finishes
            }
        }, token);
    }

    private async Task RunDestinationWriteCheckAsync(bool alertOnFailure)
    {
        if (_isClosing)
            return;

        var path = DestinationPath;
        var status = await Task.Run(() => DestinationReachabilityService.CheckWriteAccess(path));

        if (_isClosing)
            return;

        SetDestinationIssue(status);

        if (status == DestinationReachabilityStatus.NotConfigured)
        {
            _lastDestinationExistsStatus = DestinationReachabilityStatus.NotConfigured;
            return;
        }

        _lastDestinationExistsStatus = status switch
        {
            DestinationReachabilityStatus.Reachable => DestinationReachabilityStatus.Reachable,
            DestinationReachabilityStatus.Unreachable => DestinationReachabilityStatus.Unreachable,
            _ => DestinationReachabilityStatus.Reachable
        };

        if (!alertOnFailure || status == DestinationReachabilityStatus.Reachable)
            return;

        ShowDestinationReachabilityAlert(status, path);
    }

    private async Task RunDestinationExistsCheckAsync(bool alertOnTransition)
    {
        if (_isClosing)
            return;

        var path = DestinationPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _lastDestinationExistsStatus = DestinationReachabilityStatus.NotConfigured;
            SetDestinationIssue(DestinationReachabilityStatus.NotConfigured);
            return;
        }

        var status = await Task.Run(() => DestinationReachabilityService.CheckExists(path));

        if (_isClosing)
            return;

        var previous = _lastDestinationExistsStatus;
        _lastDestinationExistsStatus = status;

        // A plain existence check can't see write permission; keep a known permission problem visible.
        if (status != DestinationReachabilityStatus.Reachable || DestinationIssue != "No write access")
            SetDestinationIssue(status);

        if (!alertOnTransition
            || status != DestinationReachabilityStatus.Unreachable
            || previous is not (DestinationReachabilityStatus.Reachable or DestinationReachabilityStatus.NoWritePermission))
            return;

        ShowDestinationReachabilityAlert(DestinationReachabilityStatus.Unreachable, path);
    }

    private void SetDestinationIssue(DestinationReachabilityStatus status)
    {
        var issue = status switch
        {
            DestinationReachabilityStatus.Unreachable => "Unreachable",
            DestinationReachabilityStatus.NoWritePermission => "No write access",
            _ => null
        };
        RunOnUi(() => DestinationIssue = issue);
    }

    private void ShowDestinationReachabilityAlert(DestinationReachabilityStatus status, string path)
    {
        var (title, message) = status switch
        {
            DestinationReachabilityStatus.NoWritePermission => (
                "Destination Write Permission",
                $"The destination folder is reachable but the app does not have write permission.\n\nDestination:\n{path}"),
            _ => (
                "Destination Unreachable",
                $"The destination folder is unreachable.\n\nDestination:\n{path}")
        };

        var logLine = status == DestinationReachabilityStatus.NoWritePermission
            ? $"Destination write permission error: {path}"
            : $"Destination folder unreachable: {path}";

        RunOnUi(() =>
        {
            AppendLog(logLine);
            AppDialog.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    private async Task RefreshTransferQueueAsync(bool logToActivity)
    {
        if (_isClosing)
            return;

        if (Interlocked.CompareExchange(ref _queueRefreshRunning, 1, 0) != 0)
            return;

        try
        {
            var settings = ToSettings();
            List<TransferActionPlan> plan;
            try
            {
                plan = await Task.Run(() => _transferService.BuildPlan(settings));
            }
            catch (Exception ex)
            {
                if (logToActivity)
                    AppendLog($"Could not refresh transfer queue: {ex.Message}");
                return;
            }

            if (_isClosing)
                return;

            // While a transfer is running, merge the plan into the queue without wiping
            // in-progress progress (and add newly appeared files).
            if (IsRunning)
                MergeQueueFromPlanWhileRunning(plan);
            else
                ApplyPlanToQueue(plan, logToActivity);
            UpdateStatusPresentation();

            ShowRemuxIncompleteAlerts();
            ShowLowSpaceNoDeletesAlert();
        }
        finally
        {
            Interlocked.Exchange(ref _queueRefreshRunning, 0);
        }
    }

    private void ShowRemuxIncompleteAlerts()
    {
        foreach (var fileName in _transferService.RemuxTracker.ConsumeIncompleteAlerts())
        {
            AppendLog($"Remux index (moov) not found yet — still waiting: {fileName}");
            AppDialog.Show(
                $"\"{fileName}\" has had a stable size for a while, but no remux index (moov) has been detected yet.\n\n" +
                "It will stay as waiting for successful remux. Other ready files will transfer first.",
                "Remux Not Ready Yet",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ShowLowSpaceNoDeletesAlert()
    {
        if (!_transferService.TryConsumeLowSpaceNoDeletesAlert(out var availableGb, out var minGb))
            return;

        AppendLog(
            $"Source drive low on space ({availableGb:0.##} GB free; minimum {minGb:0.##} GB) and no MKV files meet deletion criteria.");
        AppDialog.Show(
            $"The source drive is below the minimum free space ({minGb:0.##} GB).\n\n" +
            $"About {availableGb:0.##} GB is free, and no MKV files currently meet the deletion criteria " +
            "(age and matching MP4).\n\n" +
            "Free up space manually, or adjust Max File Age / Min Free Space in Settings.\n\n" +
            "This warning will not show again until the app is restarted.",
            "Low Free Space",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private List<TransferActionPlan> BuildTransferQueue(bool logToActivity)
    {
        var plan = _transferService.BuildPlan(ToSettings());
        ApplyPlanToQueue(plan, logToActivity);
        ShowLowSpaceNoDeletesAlert();
        return plan;
    }

    private void ApplyPlanToQueue(List<TransferActionPlan> plan, bool logToActivity)
    {
        plan = OrderPlanForAction(plan);

        if (!logToActivity && ActivePlansMatch(ActiveItems, plan))
        {
            // Same work, but sizes can still grow while OBS is remuxing.
            for (var i = 0; i < plan.Count; i++)
                ActiveItems[i].ApplyPlan(plan[i]);
            return;
        }

        // Reuse existing rows so the list doesn't flicker or lose its scroll position.
        var reusable = ActiveItems
            .Where(i => !i.IsInProgress)
            .GroupBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var next = new List<TransferActionViewModel>(plan.Count);
        foreach (var planItem in plan)
        {
            if (reusable.Remove(planItem.FileName, out var existing))
            {
                existing.ApplyPlan(planItem);
                next.Add(existing);
            }
            else
            {
                next.Add(new TransferActionViewModel(planItem));
            }

            if (logToActivity)
                AppendLog($"Planned: {planItem.Description}");
        }

        SyncActiveItems(next);

        if (plan.Count == 0 && logToActivity)
            AppendLog("No file actions planned.");
    }

    /// <summary>
    /// While a transfer is running: update pending rows and insert newly detected files —
    /// without resetting in-progress progress. Active rows follow transfer order.
    /// </summary>
    private void MergeQueueFromPlanWhileRunning(List<TransferActionPlan> plan)
    {
        // Files finished in this run already have a history row; a stale scan must not re-queue them.
        plan = OrderPlanForAction(plan)
            .Where(p => !_runFinishedNames.Contains(p.FileName))
            .ToList();

        var planNames = new HashSet<string>(plan.Select(p => p.FileName), StringComparer.OrdinalIgnoreCase);

        var existingByName = ActiveItems
            .GroupBy(i => i.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(i => i.IsInProgress).First(),
                StringComparer.OrdinalIgnoreCase);

        var inProgressOrphans = ActiveItems
            .Where(i => i.IsInProgress && !planNames.Contains(i.FileName))
            .ToList();

        var next = new List<TransferActionViewModel>();
        foreach (var planItem in plan)
        {
            if (existingByName.Remove(planItem.FileName, out var existing))
            {
                if (!existing.IsInProgress)
                    existing.ApplyPlan(planItem);
                next.Add(existing);
                continue;
            }

            next.Add(new TransferActionViewModel(planItem));
        }

        // Current work not in the plan anymore (e.g. mid-copy) stays among active tasks.
        for (var i = inProgressOrphans.Count - 1; i >= 0; i--)
        {
            if (!next.Contains(inProgressOrphans[i]))
                next.Insert(0, inProgressOrphans[i]);
        }

        SyncActiveItems(next);
        UpdateOverallProgress();
    }

    /// <summary>Applies the target order with minimal collection changes (no clear/re-add flicker).</summary>
    private void SyncActiveItems(IReadOnlyList<TransferActionViewModel> target)
    {
        var targetSet = new HashSet<TransferActionViewModel>(target);
        for (var i = ActiveItems.Count - 1; i >= 0; i--)
        {
            if (!targetSet.Contains(ActiveItems[i]))
                ActiveItems.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            var current = ActiveItems.IndexOf(target[i]);
            if (current == -1)
                ActiveItems.Insert(i, target[i]);
            else if (current != i)
                ActiveItems.Move(current, i);
        }

        OnActiveItemsChanged();
    }

    private void OnActiveItemsChanged()
    {
        var skipNames = new HashSet<string>(
            ActiveItems.Where(i => i.ActionType == TransferActionType.Skip).Select(i => i.FileName),
            StringComparer.OrdinalIgnoreCase);

        if (skipNames.SetEquals(_activeSkipNames))
            return;

        _activeSkipNames = skipNames;
        RefreshRecentHistory();
    }

    /// <summary>
    /// Matches transfer execution order: destination skips, ready moves, remux waits, then deletes.
    /// </summary>
    private static List<TransferActionPlan> OrderPlanForAction(IReadOnlyList<TransferActionPlan> plan) =>
        plan.OrderBy(p => p.ActionType switch
        {
            TransferActionType.Skip => 0,
            TransferActionType.Move => 1,
            TransferActionType.WaitingRemux => 2,
            TransferActionType.Delete => 3,
            _ => 4
        }).ToList();

    private static bool ActivePlansMatch(IReadOnlyList<TransferActionViewModel> active, List<TransferActionPlan> plan)
    {
        if (active.Count != plan.Count)
            return false;

        for (var i = 0; i < plan.Count; i++)
        {
            var existing = active[i];
            var item = plan[i];
            if (!string.Equals(existing.FileName, item.FileName, StringComparison.OrdinalIgnoreCase)
                || existing.ActionType != item.ActionType
                || existing.Label != item.Description
                || existing.IsInProgress)
                return false;
        }

        return true;
    }

    private async Task<bool> StartAutoStartCountdownAsync(int totalSeconds)
    {
        CancelAutoStart();
        _autoStartCts = new CancellationTokenSource();
        var token = _autoStartCts.Token;
        IsAutoStartCountdownActive = true;
        AutoStartCountdownProgress = 0;

        try
        {
            for (var remaining = totalSeconds; remaining > 0; remaining--)
            {
                AutoStartCountdownText = $"Transfer starting in {remaining} second{(remaining == 1 ? "" : "s")}…";
                AutoStartCountdownProgress = (totalSeconds - remaining) / (double)totalSeconds;
                await Task.Delay(1000, token);
            }

            AutoStartCountdownProgress = 1;
            return true;
        }
        catch (TaskCanceledException)
        {
            if (TransferMode == TransferMode.Continuous)
            {
                AppendLog("Continuous mode startup cancelled.");
                StopContinuousMode();
            }
            else
            {
                StatusText = "Auto-start cancelled";
                AppendLog("Auto-start transfer cancelled.");
            }
            return false;
        }
        finally
        {
            IsAutoStartCountdownActive = false;
            AutoStartCountdownText = "";
            AutoStartCountdownProgress = 0;
        }
    }

    private void CancelAutoStart()
    {
        if (_autoStartCts == null)
            return;

        _autoStartCts.Cancel();
        _autoStartCts = null;
    }

    public void PrepareForClose()
    {
        // Flush any pending debounced save (e.g. the window was just resized) before cancelling it.
        if (_autoSaveCts is { IsCancellationRequested: false })
            AutoSaveSettings();

        _isClosing = true;
        CancelAutoStart();
        CancelAutoClose();
        StopContinuousLoopOnly();
        ClearTaskbarSuccessBadge();
        _transferCts?.Cancel();
        _autoSaveCts?.Cancel();
        _queueRefreshCts?.Cancel();
        _queueRefreshDebounceCts?.Cancel();
        _destinationWriteCheckCts?.Cancel();
    }

    private void LoadSettings()
    {
        _isLoadingSettings = true;
        try
        {
            var settings = _configService.Load();
            SourcePath = settings.SourcePath;
            DestinationPath = settings.DestinationPath;
            MaxFileAgeDays = settings.MaxFileAgeDays;
            MinFreeSpaceGb = settings.MinFreeSpaceGb;
            AutoCloseSeconds = settings.AutoCloseSeconds;
            TaskbarBadgesEnabled = settings.TaskbarBadgesEnabled;
            SuccessBadgeMinutes = settings.SuccessBadgeMinutes;
            ContinuousBadgeEnabled = settings.ContinuousBadgeEnabled;
            VerifyTransfer = settings.VerifyTransfer;
            VerifyRemux = settings.VerifyRemux;
            CheckRemuxComplete = settings.CheckRemuxComplete;
            AssumeNoDirectMp4Recording = settings.AssumeNoDirectMp4Recording;
            TransferMode = settings.TransferMode;
            AutoRunDelayText = settings.AutoRunDelaySeconds.ToString();
            StartWithWindows = settings.StartWithWindows;
            StartMinimized = settings.StartMinimized;
            CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
            UpdateChannelName = settings.UpdateChannel.ToString();
            SkipDestinationYearWarning = settings.SkipDestinationYearWarning;
            ShowSettingsPanel = settings.ShowSettingsPanel;
            ThemePreference = settings.Theme;
            WindowWidth = settings.WindowWidth;
            WindowHeight = settings.WindowHeight;
            SettingsExtraWidth = settings.SettingsExtraWidth;
        }
        finally
        {
            _isLoadingSettings = false;
        }

        WindowsStartupService.Apply(StartWithWindows);
    }

    private void ScheduleAutoSave()
    {
        _autoSaveCts?.Cancel();
        _autoSaveCts = new CancellationTokenSource();
        var token = _autoSaveCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                if (token.IsCancellationRequested)
                    return;

                System.Windows.Application.Current.Dispatcher.Invoke(AutoSaveSettings);
            }
            catch (TaskCanceledException)
            {
                // expected when another change arrives before the delay finishes
            }
        }, token);
    }

    private void AutoSaveSettings()
    {
        try
        {
            var settings = ToSettings();
            _configService.Save(settings);
            WindowsStartupService.Apply(settings.StartWithWindows);
        }
        catch (Exception ex)
        {
            AppendLog($"Could not save settings: {ex.Message}");
            ErrorLogService.Write(ex);
        }
    }

    private AppSettings ToSettings() => new()
    {
        SourcePath = SourcePath,
        DestinationPath = DestinationPath,
        MaxFileAgeDays = MaxFileAgeDays,
        MinFreeSpaceGb = MinFreeSpaceGb,
        AutoCloseSeconds = AutoCloseSeconds,
        TaskbarBadgesEnabled = TaskbarBadgesEnabled,
        SuccessBadgeMinutes = SuccessBadgeMinutes,
        ContinuousBadgeEnabled = ContinuousBadgeEnabled,
        VerifyTransfer = VerifyTransfer,
        VerifyRemux = VerifyRemux,
        CheckRemuxComplete = CheckRemuxComplete,
        AssumeNoDirectMp4Recording = AssumeNoDirectMp4Recording,
        TransferMode = TransferMode,
        AutoRunDelaySeconds = ParseAutoRunDelay(),
        StartWithWindows = StartWithWindows,
        StartMinimized = StartMinimized,
        CheckForUpdatesOnStartup = CheckForUpdatesOnStartup,
        UpdateChannel = ParseUpdateChannel(),
        SkipDestinationYearWarning = SkipDestinationYearWarning,
        ShowSettingsPanel = ShowSettingsPanel,
        Theme = ThemePreference,
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        SettingsExtraWidth = SettingsExtraWidth
    };

    private int ParseAutoRunDelay()
    {
        return string.IsNullOrWhiteSpace(AutoRunDelayText) || !int.TryParse(AutoRunDelayText, out var seconds) || seconds < 0
            ? 5
            : seconds;
    }

    private UpdateChannel ParseUpdateChannel()
    {
        return Enum.TryParse<UpdateChannel>(UpdateChannelName, true, out var channel)
            ? channel
            : UpdateChannel.Stable;
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        IsCheckingForUpdates = true;
        var channel = ParseUpdateChannel();

        if (manual)
            StatusText = $"Checking for {channel.ToString().ToLower()} updates...";

        try
        {
            var includeOlderBetas = manual && channel == UpdateChannel.Beta;
            var result = await _updateService.CheckForUpdateAsync(channel, includeOlderBetas);

            if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
            {
                StatusText = "Update check failed";
                AppendLog($"Update check failed: {result.ErrorMessage}");
                if (manual)
                {
                    AppDialog.Show(
                        $"Could not check for updates:\n\n{result.ErrorMessage}",
                        "Update Check Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                return;
            }

            if (channel == UpdateChannel.Beta && result.CompatibleReleases.Count > 0)
            {
                if (!manual && !result.CompatibleReleases.Any(r => r.IsNewer))
                    return;

                var preferred = result.Update
                    ?? result.CompatibleReleases.FirstOrDefault(r => r.IsNewer)
                    ?? result.CompatibleReleases.FirstOrDefault(r => r.IsCurrent)
                    ?? result.CompatibleReleases[0];

                StatusText = preferred.IsNewer
                    ? $"Update available: v{preferred.Version} ({channel})"
                    : "Select a beta version";
                AppendLog($"Opened beta version picker ({result.CompatibleReleases.Count} compatible release(s)).");

                var betaWindow = new UpdateWindow(_updateService, result.CompatibleReleases, preferred)
                {
                    Owner = System.Windows.Application.Current.MainWindow
                };
                betaWindow.ShowDialog();
                return;
            }

            if (!result.UpdateAvailable || result.Update == null)
            {
                if (manual)
                {
                    StatusText = "You're up to date";
                    AppDialog.Show(
                        $"You're running the latest {channel.ToString().ToLower()} version ({_updateService.CurrentVersion}).",
                        "No Updates",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                return;
            }

            var update = result.Update;
            StatusText = $"Update available: v{update.Version} ({channel})";
            AppendLog($"Update available on {channel} channel: v{update.Version}");

            var window = new UpdateWindow(_updateService, update)
            {
                Owner = System.Windows.Application.Current.MainWindow
            };
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            if (manual)
            {
                StatusText = "Update check failed";
                AppDialog.Show(
                    $"Could not check for updates:\n\n{ex.Message}",
                    "Update Check Failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else
            {
                AppendLog($"Update check failed: {ex.Message}");
            }
        }
        finally
        {
            IsCheckingForUpdates = false;
            if (manual && StatusText.StartsWith("Checking", StringComparison.Ordinal))
                StatusText = "Ready";
        }
    }

    private bool ConfirmDestinationPath()
    {
        if (SkipDestinationYearWarning)
            return true;

        if (!DestinationPathValidator.TryGetFolderYear(DestinationPath, out var folderYear))
            return true;

        var currentYear = DateTime.Now.Year;
        if (folderYear == currentYear)
            return true;

        var dialog = new ConfirmDestinationWindow(DestinationPath, folderYear, currentYear);
        AppDialog.AssignOwner(dialog);

        if (dialog.ShowDialog() != true)
            return false;

        if (dialog.DontAskAgain)
            SkipDestinationYearWarning = true;

        if (dialog.Result == DestinationConfirmResult.UpdateYear)
        {
            DestinationPath = DestinationPathValidator.UpdateYearInPath(DestinationPath, currentYear);
            AppendLog($"Destination path year updated to {currentYear}: {DestinationPath}");
        }

        return dialog.Result != DestinationConfirmResult.Cancel;
    }

    private async Task RunTransferAsync(bool fromContinuousLoop = false)
    {
        if (_isClosing)
            return;

        if (IsRunning)
            return;

        if (!ConfirmDestinationPath())
        {
            StatusText = "Transfer cancelled";
            AppendLog("Transfer cancelled by user (destination year warning).");
            if (fromContinuousLoop)
                StopContinuousMode();
            return;
        }

        if (_isClosing)
            return;

        CancelAutoClose();
        if (!fromContinuousLoop)
            CancelAutoStart();

        _transferCts?.Cancel();
        _transferCts = new CancellationTokenSource();
        var transferToken = _transferCts.Token;

        var settings = ToSettings();
        BeginRunProgress(settings);
        IsRunning = true;
        StatusText = fromContinuousLoop ? "Continuous transfer…" : "Running transfer…";
        if (!fromContinuousLoop)
            ResetCounts();

        _configService.Save(settings);

        AppendLog(fromContinuousLoop ? "Continuous mode: checking for ready files..." : "Refreshing transfer plan before run...");
        BuildTransferQueue(logToActivity: !fromContinuousLoop);
        UpdateOverallProgress();

        var dispatcher = System.Windows.Application.Current.Dispatcher;
        var progress = new Progress<TransferProgressUpdate>(update =>
        {
            if (dispatcher.CheckAccess())
                HandleTransferUpdate(update);
            else
                dispatcher.BeginInvoke(() => HandleTransferUpdate(update));
        });

        var shouldAutoClose = false;
        var movedAnything = false;
        var context = new TransferContext
        {
            CancellationToken = transferToken,
            ConfirmRetry = fileName =>
            {
                if (transferToken.IsCancellationRequested || fromContinuousLoop)
                    return false;

                var result = MessageBoxResult.No;
                dispatcher.Invoke(() =>
                {
                    _isShowingTransferError = true;
                    UpdateOverallProgress();
                    try
                    {
                        result = AppDialog.Show(
                            $"Transfer failed for:\n{fileName}\n\nTry again?",
                            "Transfer Error",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning);
                    }
                    finally
                    {
                        _isShowingTransferError = false;
                        UpdateOverallProgress();
                    }
                });
                return result == MessageBoxResult.Yes;
            },
            NotifyRemuxIncomplete = fileName =>
            {
                dispatcher.Invoke(() =>
                {
                    AppendLog($"Remux index (moov) not found yet — still waiting: {fileName}");
                    if (!fromContinuousLoop)
                    {
                        AppDialog.Show(
                            $"\"{fileName}\" has had a stable size for a while, but no remux index (moov) has been detected yet.\n\n" +
                            "It will stay as waiting for successful remux. Other ready files will transfer first.",
                            "Remux Not Ready Yet",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                });
            }
        };

        try
        {
            var result = await Task.Run(() => _transferService.Run(settings, context, progress), transferToken);

            DetectedCount = result.Detected.Count;
            MovedCount = result.Moved.Count;
            DeletedCount = result.Deleted.Count;
            LeftCount = result.Left.Count;
            HasRunResult = true;

            if (!transferToken.IsCancellationRequested)
                _loggingService.WriteResult(result);

            if (transferToken.IsCancellationRequested)
            {
                StatusText = "Transfer stopped";
                AppendLog("Transfer stopped.");
            }
            else if (result.Success)
            {
                movedAnything = result.Moved.Count > 0;
                _badgeError = false;
                var nothingDone = result.Moved.Count == 0 && result.Deleted.Count == 0;
                StatusText = fromContinuousLoop
                    ? $"Last pass: {result.Moved.Count} moved, {result.Deleted.Count} deleted"
                    : nothingDone
                        ? "Complete — nothing needed moving"
                        : $"Complete — {result.Moved.Count} moved, {result.Deleted.Count} deleted";
                if (!fromContinuousLoop || result.Moved.Count > 0 || result.Deleted.Count > 0)
                    AppendLog(fromContinuousLoop ? "Continuous transfer pass complete." : "Transfer complete.");
            }
            else
            {
                _lastRunFailed = true;
                _badgeError = true;
                ClearTaskbarSuccessBadge();
                StatusText = $"Finished with {result.Errors.Count} error(s)";
                foreach (var error in result.Errors)
                    AppendLog($"ERROR: {error}");
            }

            shouldAutoClose = !fromContinuousLoop && !_isClosing && AutoCloseSeconds > 0 && !transferToken.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Transfer stopped";
            AppendLog("Transfer stopped.");
        }
        catch (Exception ex)
        {
            _lastRunFailed = true;
            _badgeError = true;
            ClearTaskbarSuccessBadge();
            StatusText = "Transfer failed";
            AppendLog($"ERROR: {ex.Message}");
            ErrorLogService.Write(ex);
        }
        finally
        {
            // Progress updates are posted to the dispatcher; let queued ones land before tidying up.
            await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            foreach (var item in ActiveItems.Where(i => i.IsInProgress))
                item.ResetToPending();
            IsRunning = false;
        }

        // Green check on the taskbar icon once everything queued has moved, so a glance says "done".
        if (TaskbarBadgesEnabled && movedAnything && !_lastRunFailed && !_isClosing &&
            !ActiveItems.Any(i => i.ActionType is TransferActionType.Move or TransferActionType.WaitingRemux))
            ShowTaskbarSuccessBadgeFor(SuccessBadgeMinutes);
        UpdateStatusPresentation();

        if (shouldAutoClose)
            _ = StartAutoCloseAsync();
    }

    private void StopTransfer(bool resetContinuousToNone)
    {
        _transferCts?.Cancel();
        if (resetContinuousToNone)
            StopContinuousMode();
        else if (!_isClosing)
            StatusText = "Stopping transfer…";
    }

    private void StartContinuousMode()
    {
        StopContinuousLoopOnly();
        CancelAutoClose();

        _continuousCts = new CancellationTokenSource();
        var token = _continuousCts.Token;
        StatusText = "New recordings move as soon as OBS finishes them";
        AppendLog("Continuous auto-transfer mode started.");
        OnPropertyChanged(nameof(ShowStopTransferButton));
        CommandManager.InvalidateRequerySuggested();
        UpdateStatusPresentation();
        _ = RunContinuousLoopAsync(token);
    }

    private void StopContinuousMode()
    {
        AppendLog("Continuous auto-transfer mode stopped.");
        StopContinuousLoopOnly();
        _transferCts?.Cancel();

        if (TransferMode != TransferMode.None)
        {
            _isLoadingSettings = true;
            try
            {
                // Avoid re-entering StartContinuousMode via the setter.
                _transferMode = TransferMode.None;
                OnPropertyChanged(nameof(TransferMode));
                RaiseTransferModeChanged();
            }
            finally
            {
                _isLoadingSettings = false;
            }

            ScheduleAutoSave();
            CommandManager.InvalidateRequerySuggested();
        }

        if (!_isClosing && !IsRunning)
            StatusText = "Ready";
    }

    private void RaiseTransferModeChanged()
    {
        OnPropertyChanged(nameof(IsTransferModeNone));
        OnPropertyChanged(nameof(IsTransferModeAutoStart));
        OnPropertyChanged(nameof(IsTransferModeContinuous));
        OnPropertyChanged(nameof(IsContinuousMode));
        OnPropertyChanged(nameof(ShowStopTransferButton));
        OnPropertyChanged(nameof(TransferModeDescription));
        OnPropertyChanged(nameof(PrimaryActionText));
        CommandManager.InvalidateRequerySuggested();
        UpdateStatusPresentation();
    }

    private void StopContinuousLoopOnly()
    {
        _continuousCts?.Cancel();
        _continuousCts = null;
    }

    private async Task RunContinuousLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && !_isClosing)
            {
                if (!IsRunning)
                {
                    await RefreshTransferQueueAsync(logToActivity: false);
                    if (token.IsCancellationRequested)
                        break;

                    if (HasActionableTransferWork())
                        await RunTransferAsync(fromContinuousLoop: true);
                }

                await Task.Delay(ContinuousPollIntervalMs, token);
            }
        }
        catch (OperationCanceledException)
        {
            // expected when stopping continuous mode
        }
    }

    private bool HasActionableTransferWork()
    {
        return ActiveItems.Any(i =>
            i.ActionType is TransferActionType.Move or TransferActionType.WaitingRemux or TransferActionType.Delete);
    }

    private TransferActionViewModel? FindActiveItem(string fileName) =>
        ActiveItems.FirstOrDefault(i => string.Equals(i.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    private void HandleTransferUpdate(TransferProgressUpdate update)
    {
        if (update.Kind == TransferProgressUpdateKind.Log)
        {
            if (!string.IsNullOrWhiteSpace(update.Message))
                AppendLog(update.Message);
            return;
        }

        if (update.Kind == TransferProgressUpdateKind.Plan)
        {
            if (!string.IsNullOrWhiteSpace(update.Message))
                AppendLog($"Planned: {update.Message}");
            return;
        }

        if (string.IsNullOrEmpty(update.FileName))
            return;

        var item = FindActiveItem(update.FileName);

        switch (update.Kind)
        {
            case TransferProgressUpdateKind.Start:
                item ??= AddUnplannedItem(update);
                item.ActionType = update.ActionType;
                item.Status = TransferActionStatus.InProgress;
                item.Progress = 0;
                item.BytesTransferred = 0;
                item.StatusMessage = null;
                if (update.TotalBytes > 0)
                    item.TotalBytes = update.TotalBytes;
                if (!string.IsNullOrWhiteSpace(update.Message))
                    AppendLog(update.Message);
                break;

            case TransferProgressUpdateKind.Progress:
                item ??= AddUnplannedItem(update);
                item.ActionType = update.ActionType;
                item.Status = TransferActionStatus.InProgress;
                item.Progress = update.Progress;
                if (update.TotalBytes > 0)
                {
                    item.TotalBytes = update.TotalBytes;
                    item.BytesTransferred = update.BytesTransferred;
                }
                item.StatusMessage = update.ActionType == TransferActionType.WaitingRemux ? null : update.Message;
                break;

            case TransferProgressUpdateKind.Complete:
                FinishItem(item, update, TransferActionStatus.Complete);
                break;

            case TransferProgressUpdateKind.Skipped:
                FinishItem(item, update, TransferActionStatus.Skipped);
                break;

            case TransferProgressUpdateKind.Failed:
                FinishItem(item, update, TransferActionStatus.Failed);
                break;
        }

        UpdateOverallProgress();
    }

    private TransferActionViewModel AddUnplannedItem(TransferProgressUpdate update)
    {
        var item = new TransferActionViewModel(update.FileName, update.ActionType);
        ActiveItems.Insert(0, item);
        OnActiveItemsChanged();
        return item;
    }

    private void FinishItem(TransferActionViewModel? item, TransferProgressUpdate update, TransferActionStatus status)
    {
        var size = item?.TotalBytes > 0 ? item.TotalBytes : update.TotalBytes;
        var sourceFolder = item?.SourcePath != null ? Path.GetDirectoryName(item.SourcePath) : _runSettings?.SourcePath;

        if (status == TransferActionStatus.Complete && update.ActionType == TransferActionType.Move)
            _runCompletedBytes += size;
        _runFinishedNames.Add(update.FileName);

        if (item != null)
        {
            ActiveItems.Remove(item);
            OnActiveItemsChanged();
        }

        AddHistoryEntry(new TransferHistoryEntry
        {
            FileName = update.FileName,
            Action = update.ActionType,
            Status = status,
            CompletedAt = DateTime.Now,
            Message = update.Message,
            SizeBytes = size,
            SourceFolder = sourceFolder,
            DestinationFolder = update.ActionType == TransferActionType.Move ? _runSettings?.DestinationPath : null
        });

        if (!string.IsNullOrWhiteSpace(update.Message))
            AppendLog(update.Message);
    }

    #region Progress & status presentation

    private void BeginRunProgress(AppSettings settings)
    {
        _runSettings = settings;
        _runCompletedBytes = 0;
        _runFinishedNames.Clear();
        _lastRunFailed = false;
        _bytesPerSecond = 0;
        _speedSampleSeconds = -1;
        _speedClock.Restart();
    }

    /// <summary>
    /// Aggregates progress across everything queued in this run (bytes already moved + bytes still to move),
    /// like Explorer's copy dialog, and mirrors it to the taskbar button and window title.
    /// </summary>
    private void UpdateOverallProgress()
    {
        if (!IsRunning)
        {
            ShowOverallProgress = false;
            OverallProgress = 0;
            OverallProgressText = "";
            OverallDetailText = "";
            TaskbarProgressState = TaskbarItemProgressState.None;
            TaskbarProgressValue = 0;
            WindowTitle = AppTitle;
            return;
        }

        long remainingBytes = 0;
        long inFlightBytes = 0;
        var filesLeft = 0;
        var copying = false;
        var waitingForRemux = false;

        foreach (var item in ActiveItems)
        {
            if (item.ActionType is TransferActionType.Move or TransferActionType.WaitingRemux)
            {
                remainingBytes += item.TotalBytes;
                filesLeft++;
            }

            if (!item.IsInProgress)
                continue;

            if (item.ActionType == TransferActionType.Move)
            {
                inFlightBytes += Math.Min(item.BytesTransferred, item.TotalBytes);
                copying = true;
            }
            else if (item.ActionType == TransferActionType.WaitingRemux)
            {
                waitingForRemux = true;
            }
        }

        if (copying)
            ClearTaskbarSuccessBadge();

        var total = _runCompletedBytes + remainingBytes;
        var done = _runCompletedBytes + inFlightBytes;
        var fraction = total > 0 ? Math.Clamp(done / (double)total, 0, 1) : 0;
        SampleSpeed(done);

        ShowOverallProgress = true;
        IsOverallIndeterminate = total <= 0 || (!copying && waitingForRemux && done == 0);
        OverallProgress = fraction;

        OverallProgressText = total > 0
            ? $"{FileSizeFormatter.FormatBytes(done)} of {FileSizeFormatter.FormatBytes(total)}" +
              (filesLeft > 0 ? $" · {filesLeft} file{(filesLeft == 1 ? "" : "s")} left" : "")
            : "Working…";

        if (copying && _bytesPerSecond > 1)
        {
            var eta = TimeSpan.FromSeconds((total - done) / _bytesPerSecond);
            OverallDetailText = $"{FileSizeFormatter.FormatSpeed(_bytesPerSecond)} · about {FileSizeFormatter.FormatDuration(eta)} left";
        }
        else
        {
            OverallDetailText = waitingForRemux ? "Waiting for OBS to finish remuxing" : "";
        }

        TaskbarProgressState = _isShowingTransferError ? TaskbarItemProgressState.Error
            : total <= 0 ? TaskbarItemProgressState.Indeterminate
            : !copying && waitingForRemux ? TaskbarItemProgressState.Paused
            : TaskbarItemProgressState.Normal;
        TaskbarProgressValue = total > 0 ? Math.Max(fraction, 0.01) : 0;
        WindowTitle = total > 0 ? $"{fraction * 100:0}% · {AppTitle}" : AppTitle;

        UpdateStatusPresentation(copying, waitingForRemux);
    }

    /// <summary>Shows the badge for <paramref name="minutes"/>; 0 keeps it until the next transfer or restart.</summary>
    private void ShowTaskbarSuccessBadgeFor(int minutes)
    {
        _successBadgeTimer?.Stop();
        if (minutes > 0)
        {
            _successBadgeTimer ??= CreateSuccessBadgeTimer();
            _successBadgeTimer.Interval = TimeSpan.FromMinutes(minutes);
            _successBadgeTimer.Start();
        }

        _doneBadgeActive = true;
        UpdateStatusPresentation();
    }

    private System.Windows.Threading.DispatcherTimer CreateSuccessBadgeTimer()
    {
        var timer = new System.Windows.Threading.DispatcherTimer();
        timer.Tick += (_, _) => ClearTaskbarSuccessBadge();
        return timer;
    }

    private void ClearTaskbarSuccessBadge()
    {
        _successBadgeTimer?.Stop();
        if (!_doneBadgeActive)
            return;
        _doneBadgeActive = false;
        UpdateStatusPresentation();
    }

    /// <summary>
    /// Picks the taskbar badge, most urgent first: red needs attention, amber transferring,
    /// teal with a ring for a recording OBS hasn't finished, green done (for a while),
    /// plain teal for Continuous mode watching.
    /// </summary>
    private void UpdateTaskbarBadge(bool copying, bool waitingForRemux)
    {
        var watching = IsContinuousMode && ContinuousBadgeEnabled;
        TaskbarBadge = !TaskbarBadgesEnabled || _isClosing ? TaskbarBadge.None
            : _badgeError || _isShowingTransferError || HasDestinationIssue ? TaskbarBadge.Error
            : IsRunning && (copying || ActiveItems.Any(i => i.ActionType == TransferActionType.Move)) ? TaskbarBadge.Transferring
            : (IsRunning && waitingForRemux)
              || (watching && ActiveItems.Any(i => i.ActionType == TransferActionType.WaitingRemux)) ? TaskbarBadge.Waiting
            : _doneBadgeActive ? TaskbarBadge.Done
            : watching ? TaskbarBadge.Continuous
            : TaskbarBadge.None;
    }

    private void SampleSpeed(long doneBytes)
    {
        var now = _speedClock.Elapsed.TotalSeconds;
        if (_speedSampleSeconds < 0 || doneBytes < _speedSampleBytes)
        {
            _speedSampleSeconds = now;
            _speedSampleBytes = doneBytes;
            return;
        }

        var elapsed = now - _speedSampleSeconds;
        if (elapsed < 0.75)
            return;

        var instant = (doneBytes - _speedSampleBytes) / elapsed;
        _bytesPerSecond = _bytesPerSecond <= 0 ? instant : _bytesPerSecond * 0.7 + instant * 0.3;
        _speedSampleSeconds = now;
        _speedSampleBytes = doneBytes;
    }

    private void UpdateStatusPresentation() => UpdateStatusPresentation(
        ActiveItems.Any(i => i.IsInProgress && i.ActionType == TransferActionType.Move),
        ActiveItems.Any(i => i.IsInProgress && i.ActionType == TransferActionType.WaitingRemux));

    private void UpdateStatusPresentation(bool copying, bool waitingForRemux)
    {
        (StatusHeadline, StatusKind) = this switch
        {
            { IsAutoCloseCountdownActive: true } => ("Closing soon", StatusKind.Warning),
            { IsAutoStartCountdownActive: true } => ("Starting soon", StatusKind.Active),
            { IsRunning: true } when copying => ("Transferring", StatusKind.Active),
            { IsRunning: true } when waitingForRemux => ("Waiting for remux", StatusKind.Warning),
            { IsRunning: true } => ("Working", StatusKind.Active),
            { IsContinuousMode: true } => ("Watching for recordings", StatusKind.Watching),
            _ when _lastRunFailed => ("Finished with errors", StatusKind.Error),
            _ => ("Ready", StatusKind.Idle)
        };

        PrimaryActionKind = IsAutoCloseCountdownActive ? PrimaryActionKind.KeepOpen
            : IsAutoStartCountdownActive ? PrimaryActionKind.Cancel
            : ShowStopTransferButton ? PrimaryActionKind.Stop
            : PrimaryActionKind.Run;

        UpdateTaskbarBadge(copying, waitingForRemux);
    }

    #endregion

    private async Task StartAutoCloseAsync()
    {
        CancelAutoClose();
        _autoCloseCts = new CancellationTokenSource();
        var token = _autoCloseCts.Token;
        IsAutoCloseCountdownActive = true;

        try
        {
            for (var i = AutoCloseSeconds; i > 0; i--)
            {
                StatusText = $"Closing in {i} second{(i == 1 ? "" : "s")}…";
                await Task.Delay(1000, token);
            }

            if (!token.IsCancellationRequested)
                RequestClose?.Invoke();
        }
        catch (TaskCanceledException)
        {
            // Status updated in CancelAutoClose(keepOpen: true)
        }
        finally
        {
            if (IsAutoCloseCountdownActive)
                IsAutoCloseCountdownActive = false;
        }
    }

    private void CancelAutoClose(bool keepOpen = false)
    {
        if (_autoCloseCts == null)
            return;

        _autoCloseCts.Cancel();
        _autoCloseCts = null;
        IsAutoCloseCountdownActive = false;

        if (keepOpen && !_isClosing)
            StatusText = "Ready";
    }

    private void ResetCounts()
    {
        DetectedCount = 0;
        MovedCount = 0;
        DeletedCount = 0;
        LeftCount = 0;
    }

    private void AppendLog(string message)
    {
        var entry = new LogEntry(DateTime.Now, message);
        RunOnUi(() =>
        {
            LogEntries.Add(entry);
            if (LogEntries.Count > MaxLogEntries)
                LogEntries.RemoveAt(0);
        });
    }

    private void CopyLog()
    {
        var sb = new StringBuilder();
        foreach (var entry in LogEntries)
            sb.AppendLine(entry.ToString());
        try
        {
            System.Windows.Clipboard.SetText(sb.ToString());
        }
        catch
        {
            // Clipboard can be locked by another process; nothing useful to do.
        }
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    private static void BrowseFolder(string current, Action<string> setPath)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Select folder",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(current) ? current : ""
        };
        if (dialog.ShowDialog() == DialogResult.OK)
            setPath(dialog.SelectedPath);
    }

    private static void OpenLogFolder()
    {
        AppPaths.EnsureAppDataDirectory();
        Process.Start(new ProcessStartInfo("explorer.exe", AppPaths.AppDataDirectory) { UseShellExecute = true });
    }
}
