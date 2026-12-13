using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using OBS.RecordingsTransfer.Services;

namespace OBS.RecordingsTransfer.Controls;

/// <summary>
/// Window with a custom, theme-aware title bar (replaces the classic Win32 frame) while keeping
/// native snapping, resizing, shadows and Windows 11 rounded corners.
/// </summary>
public class ThemedWindow : Window
{
    public static readonly DependencyProperty TitleBarContentProperty = DependencyProperty.Register(
        nameof(TitleBarContent), typeof(object), typeof(ThemedWindow));

    public static readonly DependencyProperty FrameThicknessProperty = DependencyProperty.Register(
        nameof(FrameThickness), typeof(Thickness), typeof(ThemedWindow), new PropertyMetadata(new Thickness(1)));

    private static readonly bool IsWindows11 = Environment.OSVersion.Version.Build >= 22000;

    private static readonly System.Windows.Media.ImageSource? AppWindowIcon = LoadAppIcon();

    private static System.Windows.Media.ImageSource? LoadAppIcon()
    {
        try
        {
            // BitmapFrame keeps the decoder, so Windows can pick the 16/24/32 px frames from the .ico.
            var frame = System.Windows.Media.Imaging.BitmapFrame.Create(
                new Uri("pack://application:,,,/transfer_icon.ico", UriKind.Absolute));
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null; // Optional: the app stays usable without it.
        }
    }

    public ThemedWindow()
    {
        SetResourceReference(StyleProperty, "ThemedWindowStyle");

        // Set the window icon explicitly. Without it the taskbar falls back to the shell's cached
        // copy of the exe icon, which can stay stale after an in-place update.
        if (AppWindowIcon != null)
            Icon = AppWindowIcon;

        // Windows 11 draws its own 1px border around rounded windows; avoid doubling it.
        if (IsWindows11)
            FrameThickness = new Thickness(0);

        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => SystemCommands.CloseWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) => SystemCommands.MaximizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand, (_, _) => SystemCommands.RestoreWindow(this)));

        ThemeManager.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    /// <summary>Extra interactive content shown in the title bar, left of the caption buttons.</summary>
    public object? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }

    public Thickness FrameThickness
    {
        get => (Thickness)GetValue(FrameThicknessProperty);
        set => SetValue(FrameThicknessProperty, value);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var resizable = ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 40,
            ResizeBorderThickness = resizable ? new Thickness(6) : new Thickness(0),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProc);
            ApplyFrameAttributes(source.Handle);
        }
    }

    private void OnThemeChanged()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            ApplyFrameAttributes(handle);
    }

    private static void ApplyFrameAttributes(IntPtr hwnd)
    {
        try
        {
            var dark = ThemeManager.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            if (IsWindows11)
            {
                var round = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
            }
        }
        catch
        {
            // Cosmetic only; older Windows builds may not support these attributes.
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
            ConstrainMaximizedToWorkArea(hwnd, lParam);
        return IntPtr.Zero;
    }

    /// <summary>
    /// Without a native frame, a maximized window would overflow the monitor edges and cover the taskbar.
    /// </summary>
    private static void ConstrainMaximizedToWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
            return;

        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;

        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.ptMaxPosition.X = Math.Abs(info.rcWork.Left - info.rcMonitor.Left);
        mmi.ptMaxPosition.Y = Math.Abs(info.rcWork.Top - info.rcMonitor.Top);
        mmi.ptMaxSize.X = Math.Abs(info.rcWork.Right - info.rcWork.Left);
        mmi.ptMaxSize.Y = Math.Abs(info.rcWork.Bottom - info.rcWork.Top);
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    private const int WmGetMinMaxInfo = 0x0024;
    private const int MonitorDefaultToNearest = 2;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
