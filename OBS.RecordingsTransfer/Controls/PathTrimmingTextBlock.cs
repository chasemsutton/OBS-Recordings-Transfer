using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using FontFamily = System.Windows.Media.FontFamily;
using FontStyle = System.Windows.FontStyle;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Brushes = System.Windows.Media.Brushes;
using SystemFonts = System.Windows.SystemFonts;
using TextBox = System.Windows.Controls.TextBox;

namespace OBS.RecordingsTransfer.Controls;

/// <summary>
/// Single-line text that trims from the front ("…\Videos\Archive 2026") so the most specific
/// part of a path stays visible. Prefers cutting at a folder separator; falls back to characters
/// when even the last folder name doesn't fit.
/// </summary>
public sealed class PathTrimmingTextBlock : FrameworkElement
{
    private const string Ellipsis = "…";

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata(FontWeights.Normal, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FontStyleProperty = TextElement.FontStyleProperty.AddOwner(
        typeof(PathTrimmingTextBlock),
        new FrameworkPropertyMetadata(FontStyles.Normal, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private string _displayText = "";

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public FontStyle FontStyle
    {
        get => (FontStyle)GetValue(FontStyleProperty);
        set => SetValue(FontStyleProperty, value);
    }

    /// <summary>The text actually drawn (possibly trimmed). Exposed for tests/automation.</summary>
    public string DisplayText => _displayText;

    protected override Size MeasureOverride(Size availableSize)
    {
        var full = Format(Text ?? "");
        var height = full.Height;
        var width = double.IsInfinity(availableSize.Width)
            ? full.WidthIncludingTrailingWhitespace
            : Math.Min(full.WidthIncludingTrailingWhitespace, availableSize.Width);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _displayText = Trim(Text ?? "", finalSize.Width);
        return finalSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (string.IsNullOrEmpty(_displayText))
            return;

        var text = Format(_displayText);
        var y = Math.Max(0, (RenderSize.Height - text.Height) / 2);
        drawingContext.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        drawingContext.DrawText(text, new Point(0, y));
        drawingContext.Pop();
    }

    private string Trim(string text, double maxWidth)
    {
        if (text.Length == 0 || Fits(text, maxWidth))
            return text;
        if (!Fits(Ellipsis, maxWidth))
            return "";

        // Longest suffix that starts at a folder separator, e.g. "…\Videos\Archive 2026".
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] != '\\' && text[i] != '/')
                continue;
            var candidate = Ellipsis + text[i..];
            if (Fits(candidate, maxWidth))
                return candidate;
        }

        // Even the last segment is too wide: keep as many trailing characters as fit.
        int lo = 0, hi = text.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Fits(Ellipsis + text[^mid..], maxWidth))
                lo = mid;
            else
                hi = mid - 1;
        }
        return Ellipsis + text[^lo..];
    }

    private bool Fits(string text, double maxWidth) =>
        Format(text).WidthIncludingTrailingWhitespace <= maxWidth + 0.5;

    private FormattedText Format(string text) =>
        new(text,
            CultureInfo.CurrentUICulture,
            FlowDirection,
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretches.Normal),
            FontSize,
            Foreground,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            Trimming = TextTrimming.None,
            MaxLineCount = 1,
        };
}

/// <summary>
/// <c>PathTextBox.ShowEnd="True"</c>: while a TextBox isn't being edited, scroll it so the end of
/// the path (the most specific folder) is visible instead of the drive letter.
/// </summary>
public static class PathTextBox
{
    public static readonly DependencyProperty ShowEndProperty = DependencyProperty.RegisterAttached(
        "ShowEnd", typeof(bool), typeof(PathTextBox), new PropertyMetadata(false, OnShowEndChanged));

    public static bool GetShowEnd(DependencyObject element) => (bool)element.GetValue(ShowEndProperty);

    public static void SetShowEnd(DependencyObject element, bool value) => element.SetValue(ShowEndProperty, value);

    private static void OnShowEndChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
            return;

        box.Loaded -= OnRefresh;
        box.SizeChanged -= OnRefresh;
        box.TextChanged -= OnRefresh;
        box.LostKeyboardFocus -= OnRefresh;

        if (e.NewValue is true)
        {
            box.Loaded += OnRefresh;
            box.SizeChanged += OnRefresh;
            box.TextChanged += OnRefresh;
            box.LostKeyboardFocus += OnRefresh;
        }
    }

    private static void OnRefresh(object sender, EventArgs e)
    {
        var box = (TextBox)sender;
        if (box.IsKeyboardFocusWithin)
            return;

        // Wait for layout so the extent width reflects the new text.
        box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!box.IsKeyboardFocusWithin)
                box.ScrollToHorizontalOffset(double.MaxValue);
        });
    }
}
