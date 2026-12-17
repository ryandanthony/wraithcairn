using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Wraithcairn;

/// <summary>
/// Rounded button of the Soft look (prototype: <c>.win button</c>): a pill
/// with a 1px edge, or filled with the accent when <see cref="Primary"/>.
/// A Border, not a Fluent Button, so the theme's hover template can't
/// repaint it in its own colors.
/// </summary>
public sealed class PillButton : Border
{
    private readonly TextBlock _text;
    private bool _hover;

    /// <summary>Raised on a left click, or Enter/Space while focused.</summary>
    public event EventHandler<RoutedEventArgs>? Click;

    public PillButton(string text, bool primary = false)
    {
        Primary = primary;
        _text = Chrome.Text(text, size: 11.5, weight: FontWeight.SemiBold);
        Child = _text;
        Padding = new Thickness(12, 3);
        CornerRadius = new CornerRadius(999);
        BorderThickness = new Thickness(1);
        Cursor = new Cursor(StandardCursorType.Hand);
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = true;
        PointerEntered += (_, _) => { _hover = true; ApplyPalette(); };
        PointerExited += (_, _) => { _hover = false; ApplyPalette(); };
        PointerPressed += (_, e) => e.Handled = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && new Rect(Bounds.Size).Contains(e.GetPosition(this)))
            {
                e.Handled = true;
                PerformClick();
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                PerformClick();
            }
        };
        ApplyPalette();
    }

    public bool Primary { get; }

    public string Text => _text.Text ?? string.Empty;

    /// <summary>Clicks it from code (selftests, keyboard).</summary>
    public void PerformClick() => Click?.Invoke(this, new RoutedEventArgs());

    public void ApplyPalette()
    {
        UiPalette p = UiPalette.Current;
        if (Primary)
        {
            Color fill = _hover ? UiPalette.Mix(p.Accent, p.Foreground, 0.15) : p.Accent;
            Background = UiPalette.Brush(fill);
            BorderBrush = UiPalette.Brush(fill);
            _text.Foreground = UiPalette.Brush(p.Background);
        }
        else
        {
            Background = UiPalette.Brush(p.Background);
            BorderBrush = UiPalette.Brush(_hover ? p.Dim : p.Edge);
            _text.Foreground = UiPalette.Brush(p.Foreground);
        }
    }
}
