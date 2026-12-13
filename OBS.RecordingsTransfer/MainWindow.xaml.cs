using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OBS.RecordingsTransfer.Controls;
using OBS.RecordingsTransfer.ViewModels;
using OBS.RecordingsTransfer.Views;

namespace OBS.RecordingsTransfer;

public partial class MainWindow : ThemedWindow
{
    private const double ExpandedHeight = 780;
    private const double ExpandedWidth = 1100;
    private const double ExpandedMinHeight = 560;
    private const double ExpandedMinWidth = 900;
    private const double SettingsColumnWidth = 460;
    private const double CompactMinWidth = 400;
    private const double CompactMinHeight = 560;
    private const double CompactDefaultWidth = 440;
    private const double CompactDefaultHeight = 720;

    private readonly MainViewModel _viewModel;
    // Session-only remembered sizes (not persisted).
    private double _expandedHeight = ExpandedHeight;
    private double _expandedWidth = ExpandedWidth;
    private double _compactHeight = CompactDefaultHeight;
    private double _compactWidth = CompactDefaultWidth;
    private WindowState _expandedWindowState = WindowState.Normal;
    private bool _isCompact;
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
        _viewModel.LogEntries.CollectionChanged += OnLogEntriesChanged;
        ApplyLayoutForSettingsPanel(_viewModel.ShowSettingsPanel);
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
        }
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

    private void ApplyLayoutForSettingsPanel(bool showSettings)
    {
        if (showSettings)
            ApplyExpandedLayout();
        else
            ApplyCompactLayout();
    }

    private void ApplyCompactLayout()
    {
        if (!_isCompact)
            CaptureExpandedLayout();

        if (WindowState == WindowState.Maximized)
            WindowState = WindowState.Normal;

        SizeToContent = SizeToContent.Manual;
        SettingsColumn.Width = new GridLength(0);

        MinWidth = CompactMinWidth;
        MinHeight = CompactMinHeight;
        Width = Math.Max(_compactWidth, CompactMinWidth);
        Height = Math.Max(_compactHeight, CompactMinHeight);

        _isCompact = true;
    }

    private void ApplyExpandedLayout()
    {
        if (_isCompact)
            CaptureCompactLayout();

        SizeToContent = SizeToContent.Manual;
        SettingsColumn.Width = new GridLength(SettingsColumnWidth);

        MinWidth = ExpandedMinWidth;
        MinHeight = ExpandedMinHeight;
        Width = Math.Max(_expandedWidth, ExpandedMinWidth);
        Height = Math.Max(_expandedHeight, ExpandedMinHeight);
        if (WindowState != WindowState.Minimized)
            WindowState = _expandedWindowState;

        _isCompact = false;
    }

    private void CaptureExpandedLayout()
    {
        _expandedWindowState = WindowState == WindowState.Minimized
            ? WindowState.Normal
            : WindowState;

        if (!TryGetCurrentSize(out var width, out var height))
            return;

        if (width >= ExpandedMinWidth && height >= ExpandedMinHeight)
        {
            _expandedWidth = width;
            _expandedHeight = height;
        }
    }

    private void CaptureCompactLayout()
    {
        if (!TryGetCurrentSize(out var width, out var height))
            return;

        _compactWidth = Math.Max(width, CompactMinWidth);
        _compactHeight = Math.Max(height, CompactMinHeight);
    }

    private bool TryGetCurrentSize(out double width, out double height)
    {
        width = 0;
        height = 0;

        if (!IsLoaded)
            return false;

        if (WindowState == WindowState.Normal)
        {
            width = Width;
            height = Height;
        }
        else
        {
            width = RestoreBounds.Width;
            height = RestoreBounds.Height;
        }

        return width > 0 && height > 0;
    }

    #endregion
}
