using OBS.RecordingsTransfer.Controls;
using OBS.RecordingsTransfer.ViewModels;

namespace OBS.RecordingsTransfer.Views;

public partial class HistoryWindow : ThemedWindow
{
    private readonly HistoryViewModel _viewModel;

    public HistoryWindow(MainViewModel main)
    {
        InitializeComponent();
        _viewModel = new HistoryViewModel(main);
        DataContext = _viewModel;
        Closed += (_, _) => _viewModel.Detach();
        Loaded += (_, _) => SearchBox.Focus();
    }
}
