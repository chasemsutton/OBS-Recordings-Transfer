using System.Windows;
using Microsoft.Win32;
using OBS.RecordingsTransfer.Models;

namespace OBS.RecordingsTransfer.Services;

/// <summary>Swaps the light/dark color dictionary and follows the Windows app theme when set to System.</summary>
public static class ThemeManager
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static readonly Uri DarkColors = new("pack://application:,,,/Themes/Colors.Dark.xaml", UriKind.Absolute);
    private static readonly Uri LightColors = new("pack://application:,,,/Themes/Colors.Light.xaml", UriKind.Absolute);

    private static ResourceDictionary? _activeColors;
    private static bool _listening;

    public static AppTheme Preference { get; private set; } = AppTheme.System;
    public static bool IsDark { get; private set; } = true;

    public static event Action? ThemeChanged;

    public static void Apply(AppTheme preference)
    {
        Preference = preference;

        if (!_listening)
        {
            _listening = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            System.Windows.Application.Current.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        Refresh();
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Preference != AppTheme.System || e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color))
            return;

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);
    }

    private static void Refresh()
    {
        var dark = Preference switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemUsesDarkTheme()
        };

        var resources = System.Windows.Application.Current.Resources.MergedDictionaries;
        if (_activeColors != null && dark == IsDark)
            return;

        var next = new ResourceDictionary { Source = dark ? DarkColors : LightColors };
        if (_activeColors != null)
            resources.Remove(_activeColors);
        resources.Insert(0, next);
        _activeColors = next;
        IsDark = dark;
        ThemeChanged?.Invoke();
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }
}
