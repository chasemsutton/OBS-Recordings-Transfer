using System.Windows;
using OBS.RecordingsTransfer.Models;
using OBS.RecordingsTransfer.Services;
using OBS.RecordingsTransfer.Views;

namespace OBS.RecordingsTransfer;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            ErrorLogService.Write(args.Exception);
            var message = $"An unexpected error occurred:\n\n{args.Exception.Message}";
            try
            {
                AppDialog.Show(message, "Unexpected Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                System.Windows.MessageBox.Show(message, "OBS Recordings Transfer", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            args.Handled = true;
        };

        // Apply the theme before the first window is created so it never flashes the wrong colors.
        ThemeManager.Apply(LoadThemePreference());

        base.OnStartup(e);
    }

    private static AppTheme LoadThemePreference()
    {
        try
        {
            return new ConfigService().Load().Theme;
        }
        catch
        {
            return AppTheme.System;
        }
    }
}
