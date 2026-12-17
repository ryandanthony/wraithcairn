using Avalonia;
using Avalonia.Controls;

namespace Wraithcairn;

/// <summary>
/// Children side by side at their natural width, like a horizontal
/// StackPanel, except that when the row is too narrow the children marked
/// with <see cref="ShrinksProperty"/> give up width (last marked first, down
/// to their MinWidth), so text with an ellipsis shrinks before anything
/// overflows. CSS flex with <c>min-width</c>, as in the prototype's ask bar.
/// </summary>
public sealed class ShrinkRow : Panel
{
    public static readonly AttachedProperty<bool> ShrinksProperty =
        AvaloniaProperty.RegisterAttached<ShrinkRow, Control, bool>("Shrinks");

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ShrinkRow, double>(nameof(Spacing));

    private double[] _widths = [];

    public static void SetShrinks(Control control, bool value) => control.SetValue(ShrinksProperty, value);

    public static bool GetShrinks(Control control) => control.GetValue(ShrinksProperty);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        List<Control> visible = Children.Where(c => c.IsVisible).ToList();
        _widths = new double[visible.Count];
        double height = 0;
        for (int i = 0; i < visible.Count; i++)
        {
            visible[i].Measure(new Size(double.PositiveInfinity, availableSize.Height));
            _widths[i] = visible[i].DesiredSize.Width;
            height = Math.Max(height, visible[i].DesiredSize.Height);
        }

        double spacing = Math.Max(0, visible.Count - 1) * Spacing;
        double excess = _widths.Sum() + spacing - availableSize.Width;
        for (int i = visible.Count - 1; i >= 0 && excess > 0; i--)
        {
            if (!GetShrinks(visible[i]))
            {
                continue;
            }

            double give = Math.Min(excess, Math.Max(0, _widths[i] - visible[i].MinWidth));
            _widths[i] -= give;
            excess -= give;
            visible[i].Measure(new Size(_widths[i], availableSize.Height));
        }

        return new Size(Math.Min(_widths.Sum() + spacing, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        int i = 0;
        foreach (Control child in Children.Where(c => c.IsVisible))
        {
            double width = i < _widths.Length ? _widths[i] : child.DesiredSize.Width;
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Spacing;
            i++;
        }

        return finalSize;
    }
}
