using System.Windows;
using System.Windows.Controls.Primitives;
using Size = System.Windows.Size;

namespace OBS.RecordingsTransfer.Controls;

/// <summary>
/// Segmented-control layout that can fold down to just the selected segment.
/// <para>Fold = 0: equal-width segments side by side (like a UniformGrid with one row).</para>
/// <para>Fold = 1: the selected segment fills the whole width; the others have shrunk and slid
/// underneath it toward its centre, fading out as they go.</para>
/// In between, every segment's rectangle is interpolated, so the selected one visibly travels to
/// its place while the rest disappear into it.
/// </summary>
public sealed class FoldingSegmentsPanel : System.Windows.Controls.Panel
{
    public static readonly DependencyProperty FoldProperty = DependencyProperty.Register(
        nameof(Fold), typeof(double), typeof(FoldingSegmentsPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double Fold
    {
        get => (double)GetValue(FoldProperty);
        set => SetValue(FoldProperty, value);
    }

    public FoldingSegmentsPanel()
    {
        // Re-layout when the selection changes (e.g. Stop switches back to Manual mid-fold).
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => InvalidateArrange()));
    }

    private int SelectedIndex()
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (InternalChildren[i] is ToggleButton { IsChecked: true })
                return i;
        }
        return 0;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Math.Max(1, InternalChildren.Count);
        var slot = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width / count;
        double maxHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(slot, availableSize.Height));
            maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
        }
        // No intrinsic width: the owner decides how wide the selector is. Claiming the full natural
        // width here would make WPF clip the folded pill instead of letting it shrink.
        return new Size(0, maxHeight);
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = InternalChildren.Count;
        if (count == 0)
            return finalSize;

        var t = Math.Clamp(Fold, 0, 1);
        var width = finalSize.Width;
        var height = finalSize.Height;
        var slot = width / count;
        var selected = SelectedIndex();
        var centre = width / 2;

        for (var i = 0; i < count; i++)
        {
            var child = InternalChildren[i];
            var isSelected = i == selected;

            // Unfolded: its own slot. Folded: selected fills everything, others collapse to the centre.
            var fromX = i * slot;
            var toX = isSelected ? 0 : centre;
            var toWidth = isSelected ? width : 0;

            child.Arrange(new Rect(Lerp(fromX, toX, t), 0, Math.Max(0, Lerp(slot, toWidth, t)), height));

            SetZIndex(child, isSelected ? 1 : 0);
            child.Opacity = isSelected ? 1 : Math.Clamp(1 - t * 1.4, 0, 1);
            child.IsHitTestVisible = isSelected || t < 0.5;
        }

        return finalSize;
    }
}
