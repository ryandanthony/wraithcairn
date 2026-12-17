using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Wraithcairn;

/// <summary>
/// Floating panels drawn inside the window, over everything (the ☰ menu
/// panel, the attention list). Unlike a Popup's own window it needs no
/// compositor for its rounded corners and shadow, and it is the same on
/// X11, Wayland, Windows and macOS. A click outside the panel closes it.
/// </summary>
public sealed class FloatingLayer : Panel
{
    private readonly Border _catcher = new() { Background = Avalonia.Media.Brushes.Transparent };
    private readonly Canvas _canvas = new();
    private Control? _content;
    private Control? _anchor;
    private bool _above;
    private Action? _onClose;

    public FloatingLayer()
    {
        Children.Add(_catcher);
        Children.Add(_canvas);
        IsHitTestVisible = false;
        _catcher.PointerPressed += (_, e) =>
        {
            Close();
            e.Handled = true;
        };
        SizeChanged += (_, _) => Place();
    }

    /// <summary>The panel shown now, or null.</summary>
    public Control? Content => _content;

    /// <summary>
    /// Shows <paramref name="content"/> next to <paramref name="anchor"/>:
    /// below its left edge, or above it with <paramref name="above"/>; kept
    /// inside the window. Replaces whatever was shown.
    /// </summary>
    public void Show(Control content, Control anchor, bool above, Action? onClose = null)
    {
        Close();
        _content = content;
        _anchor = anchor;
        _above = above;
        _onClose = onClose;
        _canvas.Children.Add(content);
        IsHitTestVisible = true;
        content.SizeChanged += OnContentSize;
        Place();
    }

    public void Close()
    {
        if (_content is not { } content)
        {
            return;
        }

        content.SizeChanged -= OnContentSize;
        _canvas.Children.Remove(content);
        _content = null;
        IsHitTestVisible = false;
        Action? onClose = _onClose;
        _onClose = null;
        onClose?.Invoke();
    }

    private void OnContentSize(object? sender, SizeChangedEventArgs e) => Place();

    private void Place()
    {
        if (_content is not { } content || _anchor is not { } anchor)
        {
            return;
        }

        const double gap = 6, edge = 8;
        Size room = Bounds.Size;
        content.MaxHeight = Math.Max(120, room.Height - 2 * edge);
        content.Measure(new Size(room.Width, content.MaxHeight));
        Size size = content.DesiredSize;
        Point at = anchor.TranslatePoint(default, this) ?? default;
        double x = at.X;
        double y = _above ? at.Y - gap - size.Height : at.Y + anchor.Bounds.Height + gap;
        x = Math.Clamp(x, edge, Math.Max(edge, room.Width - size.Width - edge));
        y = Math.Clamp(y, edge, Math.Max(edge, room.Height - size.Height - edge));
        Canvas.SetLeft(content, x);
        Canvas.SetTop(content, y);
    }

    /// <summary>Puts <paramref name="windowContent"/> and the layer in one panel (the layer on top).</summary>
    public static Panel Wrap(Control windowContent, FloatingLayer layer)
    {
        Panel root = new();
        root.Children.Add(windowContent);
        root.Children.Add(layer);
        layer.HorizontalAlignment = HorizontalAlignment.Stretch;
        layer.VerticalAlignment = VerticalAlignment.Stretch;
        return root;
    }
}
