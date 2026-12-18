namespace OBS.RecordingsTransfer.Models;

public class AppSettings
{
    public string SourcePath { get; set; } = GetDefaultSourcePath();
    public string DestinationPath { get; set; } = "";
    public int MaxFileAgeDays { get; set; } = 90;
    public double MinFreeSpaceGb { get; set; } = 25;
    public int AutoCloseSeconds { get; set; } = 15;
    /// <summary>Show a colored status badge on the taskbar icon (transferring, waiting, done, watching, error).</summary>
    public bool TaskbarBadgesEnabled { get; set; } = true;
    /// <summary>Minutes the green "done" check stays up. 0 = until the next transfer or the app restarts.</summary>
    public int SuccessBadgeMinutes { get; set; } = 15;
    /// <summary>Show a teal dot while Continuous mode is watching with nothing else to report.</summary>
    public bool ContinuousBadgeEnabled { get; set; } = true;
    public bool VerifyTransfer { get; set; } = false;
    public bool VerifyRemux { get; set; } = false;
    /// <summary>When true, wait for OBS-style remux (stable size + moov) before moving MP4s.</summary>
    public bool CheckRemuxComplete { get; set; } = true;
    /// <summary>
    /// When true (typical OBS remux workflow), become Ready as soon as moov is found on a stable file.
    /// When false, require extra stable time after moov so a live direct-to-MP4 recording is less likely to be copied early.
    /// </summary>
    public bool AssumeNoDirectMp4Recording { get; set; } = false;
    public TransferMode TransferMode { get; set; } = TransferMode.None;
    public int AutoRunDelaySeconds { get; set; } = 5;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public UpdateChannel UpdateChannel { get; set; } = UpdateChannel.Stable;
    public bool SkipDestinationYearWarning { get; set; } = false;
    public bool ShowSettingsPanel { get; set; } = true;
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Main window width without the settings panel.</summary>
    public double WindowWidth { get; set; } = DefaultWindowWidth;
    public double WindowHeight { get; set; } = DefaultWindowHeight;
    /// <summary>
    /// Extra width (can be negative) the user gave the window while settings were open, on top of
    /// WindowWidth + the settings panel. 0 = settings simply expand out to the right.
    /// </summary>
    public double SettingsExtraWidth { get; set; }

    public const double DefaultWindowWidth = 440;
    public const double DefaultWindowHeight = 720;

    public static string GetDefaultSourcePath() =>
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
}
