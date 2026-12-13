using System.Windows;
using OBS.RecordingsTransfer.Controls;
using OBS.RecordingsTransfer.Models;

namespace OBS.RecordingsTransfer.Views;

public partial class ConfirmDestinationWindow : ThemedWindow
{
    public DestinationConfirmResult Result { get; private set; } = DestinationConfirmResult.Cancel;
    public bool DontAskAgain { get; private set; }

    public ConfirmDestinationWindow(string destinationPath, int folderYear, int currentYear)
    {
        InitializeComponent();

        MessageText.Text = $"The destination folder ends in {folderYear}, but it's now {currentYear}.";
        PathText.Text = destinationPath;
        HintText.Text = $"Use this folder as-is, or switch only the year at the end of the path to {currentYear}.";
        UpdateYearButton.Content = $"Change to {currentYear}";
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DontAskAgain = DontAskAgainCheckBox.IsChecked == true;
        Result = DestinationConfirmResult.Cancel;
        DialogResult = false;
        Close();
    }

    private void YesButton_Click(object sender, RoutedEventArgs e)
    {
        DontAskAgain = DontAskAgainCheckBox.IsChecked == true;
        Result = DestinationConfirmResult.Continue;
        DialogResult = true;
        Close();
    }

    private void UpdateYearButton_Click(object sender, RoutedEventArgs e)
    {
        DontAskAgain = DontAskAgainCheckBox.IsChecked == true;
        Result = DestinationConfirmResult.UpdateYear;
        DialogResult = true;
        Close();
    }
}
