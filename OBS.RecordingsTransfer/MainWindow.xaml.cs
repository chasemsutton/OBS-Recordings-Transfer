using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Media = System.Windows.Media;
using OBS.RecordingsTransfer.Controls;
using OBS.RecordingsTransfer.ViewModels;
using OBS.RecordingsTransfer.Views;

namespace OBS.RecordingsTransfer;

public partial class MainWindow : ThemedWindow
{
    private const double SettingsColumnWidth = 460;
    private const double MinMainWidth = 360;
    private const double MinWindowHeight = 400;

    private readonly MainViewModel _viewModel;
    private bool _settingsOpen;
    private bool _layoutApplied;
    private bool _widthPendingRestore;
    private int _applyingLayout;
    // When opening settings had to slide the window left to stay on screen, where it came from.
    private double? _leftBeforeShift;
    private double _leftAfterShift;
    private bool _logFollowsTail = true;
    private HistoryWindow? _historyWindow;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        _viewModel.RequestClose += () => Dispatcher.Invoke(Close);
        _viewModel.RequestShowHistory += ShowHistoryWindow;
        _viewModel.SettingsPanelVisibilityChanged += ApplyLayoutForSettingsPanel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Taskbar.Overlay = TaskbarBadgeImage(_viewModel.TaskbarBadge);
        _viewModel.LogEntries.CollectionChanged += OnLogEntriesChanged;
        Height = Math.Max(_viewModel.WindowHeight, MinWindowHeight);
        ApplyLayoutForSettingsPanel(_viewModel.ShowSettingsPanel);
        SizeChanged += OnWindowSizeChanged;
        UpdateEmptyLogText();
        if (_viewModel.StartMinimized)
            WindowState = WindowState.Minimized;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsRunning || _viewModel.IsContinuousMode)
        {
            var result = AppDialog.Show(
                _viewModel.IsContinuousMode
                    ? "Continuous transfer mode is active. Close anyway?"
                    : "A transfer is still running. Close anyway?",
                "Close OBS Recordings Transfer?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        _historyWindow?.Close();
        RememberCurrentSize();
        _viewModel.PrepareForClose();
    }

    /// <summary>Mirrors overall transfer progress onto the taskbar button, like Explorer's copy progress.</summary>
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.TaskbarProgressState):
                Taskbar.ProgressState = _viewModel.TaskbarProgressState;
                break;
            case nameof(MainViewModel.TaskbarProgressValue):
                Taskbar.ProgressValue = _viewModel.TaskbarProgressValue;
                break;
            case nameof(MainViewModel.WindowTitle):
                Taskbar.Description = _viewModel.WindowTitle;
                break;
            case nameof(MainViewModel.TaskbarBadge):
                Taskbar.Overlay = TaskbarBadgeImage(_viewModel.TaskbarBadge);
                break;
        }
    }

    private static readonly Dictionary<TaskbarBadge, ImageSource> TaskbarBadgeImages = new();

    /// <summary>
    /// The status badge Windows draws on the taskbar icon's corner (16 px). Windows owns the "running"
    /// dot under the icon itself, so this overlay is the part an app can customize.
    /// </summary>
    private static ImageSource? TaskbarBadgeImage(TaskbarBadge badge)
    {
        if (badge == TaskbarBadge.None)
            return null;
        if (TaskbarBadgeImages.TryGetValue(badge, out var cached))
            return cached;

        var teal = Media.Color.FromRgb(0x0F, 0xB5, 0xC4);
        var image = badge switch
        {
            // Amber arrow: moving files. Dark arrow, since white is hard to read on amber.
            TaskbarBadge.Transferring => DrawBadge(Media.Color.FromRgb(0xF8, 0xC8, 0x66), Media.Color.FromRgb(0x2A, 0x1C, 0x02),
                "M 4.9,8 L 10.9,8 M 8.3,5.4 L 10.9,8 L 8.3,10.6"),
            // Teal with a white ring: a recording was found, waiting for OBS to finish it.
            TaskbarBadge.Waiting => DrawBadge(teal, Media.Colors.White, null, ringRadius: 3.1),
            // Green check: everything queued has moved.
            TaskbarBadge.Done => DrawBadge(Media.Color.FromRgb(0x16, 0xA3, 0x4A), Media.Colors.White,
                "M 5.05,8.3 L 7.15,10.4 L 11.05,5.9"),
            // Red "!": a transfer failed or the destination can't be reached.
            TaskbarBadge.Error => DrawBadge(Media.Color.FromRgb(0xDC, 0x26, 0x26), Media.Colors.White,
                "M 8,4.7 L 8,8.6", dot: true),
            // Plain teal: Continuous mode is watching for recordings.
            _ => DrawBadge(teal, null, null)
        };

        TaskbarBadgeImages[badge] = image;
        return image;
    }

    private static ImageSource DrawBadge(Media.Color fill, Media.Color? glyphColor, string? glyph, bool dot = false, double ringRadius = 0)
    {
        // Solid color that softly fades to transparent over the outer quarter of the circle.
        Media.GradientStop Stop(byte alpha, double offset) =>
            new(Media.Color.FromArgb(alpha, fill.R, fill.G, fill.B), offset);
        var brush = new Media.RadialGradientBrush
        {
            GradientStops = { Stop(255, 0), Stop(255, 0.75), Stop(150, 0.89), Stop(0, 1) }
        };

        var group = new Media.DrawingGroup();
        group.Children.Add(new Media.GeometryDrawing(brush, null,
            new Media.EllipseGeometry(new System.Windows.Point(8, 8), 8, 8)));

        if (glyphColor is { } color)
        {
            var glyphBrush = new Media.SolidColorBrush(color);
            if (glyph != null)
            {
                var pen = new Media.Pen(glyphBrush, 1.9)
                {
                    StartLineCap = Media.PenLineCap.Round,
                    EndLineCap = Media.PenLineCap.Round,
                    LineJoin = Media.PenLineJoin.Round
                };
                group.Children.Add(new Media.GeometryDrawing(null, pen, Media.Geometry.Parse(glyph)));
            }

            if (ringRadius > 0)
                group.Children.Add(new Media.GeometryDrawing(null, new Media.Pen(glyphBrush, 1.5),
                    new Media.EllipseGeometry(new System.Windows.Point(8, 8), ringRadius, ringRadius)));

            if (dot)
                group.Children.Add(new Media.GeometryDrawing(glyphBrush, null,
                    new Media.EllipseGeometry(new System.Windows.Point(8, 11.1), 1.1, 1.1)));
        }

        var image = new Media.DrawingImage(group);
        image.Freeze();
        return image;
    }

    private void ShowHistoryWindow()
    {
        if (_historyWindow != null)
        {
            if (_historyWindow.WindowState == WindowState.Minimized)
                _historyWindow.WindowState = WindowState.Normal;
            _historyWindow.Activate();
            return;
        }

        _historyWindow = new HistoryWindow(_viewModel);
        if (IsVisible && WindowState != WindowState.Minimized)
            _historyWindow.Owner = this;
        else
            _historyWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _historyWindow.Closed += (_, _) => _historyWindow = null;
        _historyWindow.Show();
    }

    #region Activity log

    private void OnLogEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyLogText();
        if (e.Action == NotifyCollectionChangedAction.Add && _logFollowsTail && _viewModel.LogEntries.Count > 0)
            Dispatcher.BeginInvoke(() =>
            {
                if (_viewModel.LogEntries.Count > 0)
                    LogList.ScrollIntoView(_viewModel.LogEntries[^1]);
            }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void UpdateEmptyLogText() =>
        EmptyLogText.Visibility = _viewModel.LogEntries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Auto-scroll only while the user is at the bottom, so reading older lines isn't interrupted.</summary>
    private void LogList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0)
            _logFollowsTail = e.VerticalOffset >= e.ExtentHeight - e.ViewportHeight - 1;
    }

    private void LogList_Copy(object sender, ExecutedRoutedEventArgs e)
    {
        var selected = LogList.SelectedItems.Cast<LogEntry>().OrderBy(l => _viewModel.LogEntries.IndexOf(l));
        var text = new StringBuilder();
        foreach (var entry in selected)
            text.AppendLine(entry.ToString());
        if (text.Length == 0)
            return;
        try
        {
            System.Windows.Clipboard.SetText(text.ToString());
        }
        catch
        {
            // Clipboard can be locked by another process.
        }
    }

    #endregion

    #region Compact / expanded layout

    // Opening settings adds the panel to the right without touching the main column: the window
    // simply grows by the panel width. If the user then resizes while settings are open, that extra
    // (or reduced) width is remembered and reapplied the next time settings open.

    private void ApplyLayoutForSettingsPanel(bool showSettings)
    {
        if (_layoutApplied && showSettings == _settingsOpen)
            return;

        BeginLayoutChange();
        _settingsOpen = showSettings;
        MinHeight = MinWindowHeight;
        SettingsColumn.Width = new GridLength(showSettings ? SettingsColumnWidth : 0);

        if (WindowState == WindowState.Normal)
            ApplyWidthForMode(moving: _layoutApplied);
        else
            _widthPendingRestore = true; // maximized/minimized: fix the width once it's restored

        // Raise the minimum only after the width is already there, so it never forces a resize.
        MinWidth = showSettings ? MinMainWidth + SettingsColumnWidth : MinMainWidth;
        _layoutApplied = true;
    }

    /// <summary>
    /// Size changes caused by toggling settings aren't user resizes; ignore them until layout settles.
    /// </summary>
    private void BeginLayoutChange()
    {
        _applyingLayout++;
        Dispatcher.BeginInvoke(() => _applyingLayout--, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void ApplyWidthForMode(bool moving)
    {
        BeginLayoutChange();
        if (!_settingsOpen)
            MinWidth = MinMainWidth; // lower first so shrinking isn't blocked
        var mainWidth = Math.Max(_viewModel.WindowWidth, MinMainWidth);
        if (_settingsOpen)
        {
            var width = Math.Max(mainWidth + SettingsColumnWidth + _viewModel.SettingsExtraWidth, MinMainWidth + SettingsColumnWidth);
            Width = width;
            if (moving)
                KeepOnScreen(width);
        }
        else
        {
            Width = mainWidth;
            if (moving)
                RestoreShiftedPosition();
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Normal && _widthPendingRestore)
        {
            _widthPendingRestore = false;
            ApplyWidthForMode(moving: true);
        }
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e) => RememberCurrentSize();

    /// <summary>Records user resizes: the main width when compact, the extra width when settings are open.</summary>
    private void RememberCurrentSize()
    {
        if (!IsLoaded || WindowState != WindowState.Normal || _applyingLayout > 0)
            return;

        _viewModel.WindowHeight = Math.Max(Height, MinWindowHeight);
        if (_settingsOpen)
        {
            // Ignore the transient frame where the column changed but the width hasn't caught up yet.
            if (Width >= MinMainWidth + SettingsColumnWidth)
                _viewModel.SettingsExtraWidth = Width - SettingsColumnWidth - Math.Max(_viewModel.WindowWidth, MinMainWidth);
        }
        else
        {
            _viewModel.WindowWidth = Math.Max(Width, MinMainWidth);
        }
    }

    /// <summary>If growing to the right would run off the monitor, slide left (and remember to slide back).</summary>
    private void KeepOnScreen(double width)
    {
        if (!IsLoaded)
            return;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        var workArea = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var right = workArea.Right / dpi.DpiScaleX;
        var left = workArea.Left / dpi.DpiScaleX;

        _leftBeforeShift = null;
        if (Left + width <= right)
            return;

        _leftBeforeShift = Left;
        Left = Math.Max(left, right - width);
        _leftAfterShift = Left;
    }

    private void RestoreShiftedPosition()
    {
        // Only slide back if the user hasn't moved the window since.
        if (_leftBeforeShift is { } original && Math.Abs(Left - _leftAfterShift) < 1)
            Left = original;
        _leftBeforeShift = null;
    }

    #endregion
}
