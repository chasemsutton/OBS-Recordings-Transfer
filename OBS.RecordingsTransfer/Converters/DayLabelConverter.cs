using System.Collections;
using System.Globalization;
using System.Windows.Data;

namespace OBS.RecordingsTransfer.Converters;

/// <summary>Formats a day for history group headers: Today, Yesterday, weekday names for the last week, then dates.</summary>
public class DayLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DateTime day)
            return "";

        var today = DateTime.Today;
        var diff = (today - day.Date).Days;
        return diff switch
        {
            0 => "Today",
            1 => "Yesterday",
            > 1 and < 7 => day.ToString("dddd", culture),
            _ when day.Year == today.Year => day.ToString("ddd, MMM d", culture),
            _ => day.ToString("ddd, MMM d, yyyy", culture)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Orders day groups newest first, so a new day's group lands on top instead of the bottom.</summary>
public class DayGroupComparer : IComparer
{
    public static readonly DayGroupComparer NewestFirst = new();

    public int Compare(object? x, object? y)
    {
        var a = (x as CollectionViewGroup)?.Name as DateTime? ?? DateTime.MinValue;
        var b = (y as CollectionViewGroup)?.Name as DateTime? ?? DateTime.MinValue;
        return b.CompareTo(a);
    }
}

/// <summary>Visible when the value is a non-empty string (or non-null object).</summary>
public class HasValueToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var has = value is string s ? !string.IsNullOrWhiteSpace(s) : value != null;
        if (parameter?.ToString() == "Invert")
            has = !has;
        return has ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
