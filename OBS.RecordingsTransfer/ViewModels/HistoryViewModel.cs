using System.Collections.Specialized;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using OBS.RecordingsTransfer.Services;
using OBS.RecordingsTransfer.Views;

namespace OBS.RecordingsTransfer.ViewModels;

/// <summary>Backs the full history window: every persisted entry, searchable and filterable by outcome.</summary>
public class HistoryViewModel : ViewModelBase
{
    private readonly MainViewModel _main;
    private string _searchText = "";
    private HistoryOutcome? _outcomeFilter;

    public HistoryViewModel(MainViewModel main)
    {
        _main = main;
        View = MainViewModel.CreateHistoryView(main.HistoryItems, o => Matches((HistoryItemViewModel)o));
        _main.HistoryItems.CollectionChanged += OnHistoryChanged;
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory(), _ => _main.HistoryItems.Count > 0);
        ClearSearchCommand = new RelayCommand(_ => SearchText = "");
    }

    public ListCollectionView View { get; }
    public ICommand ClearHistoryCommand { get; }
    public ICommand ClearSearchCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
                Refresh();
        }
    }

    public bool IsFilterAll { get => _outcomeFilter == null; set { if (value) SetFilter(null); } }
    public bool IsFilterMoved { get => _outcomeFilter == HistoryOutcome.Moved; set { if (value) SetFilter(HistoryOutcome.Moved); } }
    public bool IsFilterDeleted { get => _outcomeFilter == HistoryOutcome.Deleted; set { if (value) SetFilter(HistoryOutcome.Deleted); } }
    public bool IsFilterFailed { get => _outcomeFilter == HistoryOutcome.Failed; set { if (value) SetFilter(HistoryOutcome.Failed); } }
    public bool IsFilterSkipped { get => _outcomeFilter == HistoryOutcome.Skipped; set { if (value) SetFilter(HistoryOutcome.Skipped); } }

    public bool HasAnyHistory => _main.HistoryItems.Count > 0;
    public bool IsEmpty => View.Count == 0;
    public string EmptyText => HasAnyHistory ? "No entries match your search or filter." : "Nothing has been transferred yet.";

    public string SummaryText
    {
        get
        {
            var items = _main.HistoryItems;
            if (items.Count == 0)
                return "Every transfer the app makes is recorded here.";

            var moved = items.Where(i => i.Outcome == HistoryOutcome.Moved).ToList();
            var movedBytes = moved.Sum(i => i.Entry.SizeBytes);
            var since = items[^1].CompletedAt;
            var movedText = moved.Count == 0
                ? "nothing moved yet"
                : $"{moved.Count:N0} moved ({FileSizeFormatter.FormatBytes(movedBytes)})";
            return $"{items.Count:N0} entries since {since:MMM d, yyyy} · {movedText}";
        }
    }

    public string ResultText => View.Count == _main.HistoryItems.Count
        ? ""
        : $"Showing {View.Count:N0} of {_main.HistoryItems.Count:N0}";

    public void Detach() => _main.HistoryItems.CollectionChanged -= OnHistoryChanged;

    private bool Matches(HistoryItemViewModel item)
    {
        if (_outcomeFilter != null && item.Outcome != _outcomeFilter)
            return false;

        var query = _searchText.Trim();
        return query.Length == 0 || item.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SetFilter(HistoryOutcome? outcome)
    {
        if (_outcomeFilter == outcome)
            return;
        _outcomeFilter = outcome;
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterMoved));
        OnPropertyChanged(nameof(IsFilterDeleted));
        OnPropertyChanged(nameof(IsFilterFailed));
        OnPropertyChanged(nameof(IsFilterSkipped));
        Refresh();
    }

    private void Refresh()
    {
        View.Refresh();
        RaiseCounts();
    }

    private void OnHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SummaryText));
        RaiseCounts();
    }

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasAnyHistory));
        OnPropertyChanged(nameof(ResultText));
    }

    private void ClearHistory()
    {
        var confirm = AppDialog.Show(
            $"Delete all {_main.HistoryItems.Count:N0} history entries?\n\nThis only clears the list — it doesn't touch any recordings.",
            "Clear transfer history",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm == MessageBoxResult.Yes)
            _main.ClearHistory();
    }
}
