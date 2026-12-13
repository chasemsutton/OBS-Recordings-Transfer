using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Size = System.Windows.Size;

namespace OBS.RecordingsTransfer.Controls;

/// <summary>
/// Lays out the transfer-mode selector and the primary action button, and smoothly morphs between:
/// <list type="bullet">
/// <item>Unfolded: full-width selector, full-width action button underneath.</item>
/// <item>Folded: the selector shrinks to just the current mode and the button slides up beside it.</item>
/// </list>
/// Children, in order: [0] full selector, [1] folded mode chip, [2] action button.
/// </summary>
public sealed class ModeActionPanel : System.Windows.Controls.Panel
{
    private const double Gap = 8;
    private const double UnfoldedButtonHeight = 36;
    private static readonly Duration AnimationDuration = TimeSpan.FromMilliseconds(260);

    public static readonly DependencyProperty IsFoldedProperty = DependencyProperty.Register(
        nameof(IsFolded), typeof(bool), typeof(ModeActionPanel),
        new PropertyMetadata(false, (d, _) => ((ModeActionPanel)d).AnimateFold()));

    /// <summary>0 = unfolded, 1 = folded. Animated; drives layout.</summary>
    public static readonly DependencyProperty FoldProperty = DependencyProperty.Register(
        nameof(Fold), typeof(double), typeof(ModeActionPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure,
            (d, _) => ((ModeActionPanel)d).UpdateChildVisibility()));

    public bool IsFolded
    {
        get => (bool)GetValue(IsFoldedProperty);
        set => SetValue(IsFoldedProperty, value);
    }

    public double Fold
    {
        get => (double)GetValue(FoldProperty);
        set => SetValue(FoldProperty, value);
    }

    private double _foldedButtonWidth;

    private UIElement? Selector => InternalChildren.Count > 0 ? InternalChildren[0] : null;
    private UIElement? Chip => InternalChildren.Count > 1 ? InternalChildren[1] : null;
    private UIElement? Button => InternalChildren.Count > 2 ? InternalChildren[2] : null;

    private void AnimateFold()
    {
        var target = IsFolded ? 1.0 : 0.0;

        // Jump straight there before first render, or when Windows animations are turned off.
        if (!IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(FoldProperty, null);
            Fold = target;
            return;
        }

        var animation = new DoubleAnimation(target, AnimationDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        BeginAnimation(FoldProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void UpdateChildVisibility()
    {
        var t = Fold;
        if (Selector is { } selector)
        {
            // Fade the full selector out over the first part of the fold, the chip in over the rest.
            selector.Opacity = Math.Clamp(1 - t * 1.6, 0, 1);
            selector.IsHitTestVisible = t < 0.5;
        }
        if (Chip is { } chip)
        {
            chip.Opacity = Math.Clamp((t - 0.25) / 0.75, 0, 1);
            chip.IsHitTestVisible = t >= 0.5;
        }
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        UpdateChildVisibility();
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    private double SelectorHeight() =>
        Math.Max(Selector?.DesiredSize.Height ?? 0, Chip?.DesiredSize.Height ?? 0);

    private double FoldedButtonWidth(double available)
    {
        if (Button is not { } button)
            return 0;
        button.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Min(button.DesiredSize.Width, available * 0.6);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width;
        Selector?.Measure(new Size(width, double.PositiveInfinity));
        Chip?.Measure(new Size(width, double.PositiveInfinity));
        var buttonWidth = _foldedButtonWidth = FoldedButtonWidth(width);

        var selectorHeight = SelectorHeight();
        var t = Fold;
        var height = Lerp(selectorHeight + Gap + UnfoldedButtonHeight, selectorHeight, t);

        // Final measure of the button at the size it will actually be arranged at.
        Button?.Measure(new Size(Lerp(width, buttonWidth, t), Lerp(UnfoldedButtonHeight, selectorHeight, t)));
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width;
        var t = Fold;
        var selectorHeight = SelectorHeight();
        var buttonWidth = _foldedButtonWidth;

        // Selector / chip shrink from full width to leave room for the button.
        var selectorWidth = Math.Max(0, Lerp(width, width - buttonWidth - Gap, t));
        Selector?.Arrange(new Rect(0, 0, selectorWidth, selectorHeight));
        Chip?.Arrange(new Rect(0, 0, selectorWidth, selectorHeight));

        // Button travels from the row below (full width) to beside the selector (natural width).
        var buttonRect = new Rect(
            Lerp(0, width - buttonWidth, t),
            Lerp(selectorHeight + Gap, 0, t),
            Lerp(width, buttonWidth, t),
            Lerp(UnfoldedButtonHeight, selectorHeight, t));
        Button?.Arrange(buttonRect);

        return finalSize;
    }
}
