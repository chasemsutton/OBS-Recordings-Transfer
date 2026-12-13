using System.Windows;
using System.Windows.Controls;
using OBS.RecordingsTransfer.Controls;

namespace OBS.RecordingsTransfer.Views;

/// <summary>Themed replacement for <see cref="System.Windows.MessageBox"/> with the same buttons and results.</summary>
public partial class AppDialog : ThemedWindow
{
    private MessageBoxResult _result;

    private AppDialog(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        InitializeComponent();
        HeadingText.Text = title;
        MessageText.Text = message;
        ApplyImage(image);

        _result = buttons switch
        {
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.OKCancel or MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.OK
        };

        switch (buttons)
        {
            case MessageBoxButton.OKCancel:
                AddButton("Cancel", MessageBoxResult.Cancel, isCancel: true);
                AddButton("OK", MessageBoxResult.OK, isDefault: true);
                break;
            case MessageBoxButton.YesNo:
                AddButton("No", MessageBoxResult.No, isCancel: true);
                AddButton("Yes", MessageBoxResult.Yes, isDefault: true);
                break;
            case MessageBoxButton.YesNoCancel:
                AddButton("Cancel", MessageBoxResult.Cancel, isCancel: true);
                AddButton("No", MessageBoxResult.No);
                AddButton("Yes", MessageBoxResult.Yes, isDefault: true);
                break;
            default:
                AddButton("OK", MessageBoxResult.OK, isDefault: true, isCancel: true);
                break;
        }
    }

    public static MessageBoxResult Show(
        string message,
        string title,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None)
    {
        var dialog = new AppDialog(message, title, buttons, image);
        AssignOwner(dialog);
        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>
    /// Centers a dialog on the active app window. If the app is minimized or hidden (e.g. started minimized),
    /// the dialog stands alone with its own taskbar button so it can't get stuck behind a hidden owner.
    /// </summary>
    public static void AssignOwner(Window dialog)
    {
        var app = System.Windows.Application.Current;
        var owner = app?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w != dialog)
            ?? app?.MainWindow;

        if (owner != null && owner != dialog && owner.IsLoaded && owner.IsVisible && owner.WindowState != WindowState.Minimized)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
        }
    }

    private void ApplyImage(MessageBoxImage image)
    {
        var (glyph, background, foreground) = image switch
        {
            MessageBoxImage.Error => ("", "DangerSubtleBrush", "DangerTextBrush"),
            MessageBoxImage.Warning => ("", "WarningSubtleBrush", "WarningBrush"),
            MessageBoxImage.Question => ("", "AccentSubtleBrush", "AccentTextBrush"),
            MessageBoxImage.Information => ("", "AccentSubtleBrush", "AccentTextBrush"),
            _ => ((string?)null, "", "")
        };

        if (glyph == null)
        {
            IconBadge.Visibility = Visibility.Collapsed;
            return;
        }

        IconGlyph.Text = glyph;
        IconBadge.SetResourceReference(Border.BackgroundProperty, background);
        IconGlyph.SetResourceReference(TextBlock.ForegroundProperty, foreground);
    }

    private void AddButton(string text, MessageBoxResult result, bool isDefault = false, bool isCancel = false)
    {
        var button = new System.Windows.Controls.Button
        {
            Content = text,
            MinWidth = 88,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = isDefault,
            IsCancel = isCancel
        };
        button.SetResourceReference(StyleProperty, isDefault ? "PrimaryButtonStyle" : "SecondaryButtonStyle");
        button.Click += (_, _) =>
        {
            _result = result;
            DialogResult = true;
        };
        ButtonPanel.Children.Add(button);
        if (isDefault)
            Loaded += (_, _) => button.Focus();
    }
}
