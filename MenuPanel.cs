using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Wraithcairn;

/// <summary>
/// The ☰ menu (design/ui-polish/prototype.html, menu option B): one panel
/// with every menu group in two columns, instead of a menu bar.
///
/// The groups are ordinary <see cref="MenuItem"/> trees (built by
/// <see cref="MainWindow"/>); the panel only draws them. Choosing an entry
/// raises that MenuItem's Click, so actions and selftests share one path.
/// Entries with children (Tab Position, Open Recent, ...) open as a small
/// context menu next to the entry.
/// </summary>
public sealed class MenuPanel
{
    private const double PanelWidth = 640;

    private readonly FloatingLayer _layer;
    private Border? _frame;

    /// <summary>Raised after the panel closed (chosen, Escape, or clicked away).</summary>
    public event Action? Closed;

    public MenuPanel(FloatingLayer layer)
    {
        _layer = layer;
    }

    public bool IsOpen => _frame is not null && ReferenceEquals(_layer.Content, _frame);

    /// <summary>The entries as shown, by group header (selftests).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Control>> Rows => _rows;

    private readonly Dictionary<string, IReadOnlyList<Control>> _rows = [];

    /// <summary>
    /// Opens the panel under <paramref name="anchor"/> (above it when the
    /// anchor sits low in the window), showing <paramref name="groups"/> in
    /// two columns, each group going to the shorter column.
    /// </summary>
    public void Open(Control anchor, IReadOnlyList<MenuItem> groups)
    {
        UiPalette p = UiPalette.Current;
        _rows.Clear();
        StackPanel[] columns = [new(), new()];
        int[] heights = [0, 0];
        foreach (MenuItem group in groups)
        {
            int column = heights[1] < heights[0] ? 1 : 0;
            columns[column].Children.Add(BuildGroup(group, p));
            heights[column] += group.ItemCount + 2;
        }

        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("*,6,*") };
        Grid.SetColumn(columns[1], 2);
        grid.Children.Add(columns[0]);
        grid.Children.Add(columns[1]);

        Border frame = new()
        {
            Child = new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            Width = PanelWidth,
            Background = UiPalette.Brush(p.Menu),
            BorderBrush = UiPalette.Brush(p.Edge),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(4),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 14, Blur = 40, Color = Color.FromArgb(0x99, 0, 0, 0) }),
            Focusable = true,
        };
        frame.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };

        _frame = frame;
        bool low = TopLevel.GetTopLevel(anchor) is { } top
            && anchor.TranslatePoint(default, top) is { } at && at.Y > top.Bounds.Height / 2;
        _layer.Show(frame, anchor, above: low, onClose: () =>
        {
            if (ReferenceEquals(_frame, frame))
            {
                _frame = null;
            }

            Closed?.Invoke();
        });
        frame.Focus();
    }

    public void Close()
    {
        if (IsOpen)
        {
            _layer.Close();
        }
    }

    /// <summary>Chooses an entry by group and header, like a click (selftests).</summary>
    public bool Choose(string group, string header)
    {
        if (_rows.TryGetValue(group, out IReadOnlyList<Control>? rows)
            && rows.FirstOrDefault(r => r.Tag is MenuItem m && Equals(m.Header, header)) is { Tag: MenuItem item })
        {
            Activate(item, rows.First(r => r.Tag == item));
            return true;
        }

        return false;
    }

    private StackPanel BuildGroup(MenuItem group, UiPalette p)
    {
        StackPanel column = new() { Margin = new Thickness(0, 0, 6, 4) };
        TextBlock title = Chrome.Text((group.Header as string ?? string.Empty).ToUpperInvariant(), size: 10, weight: FontWeight.SemiBold);
        title.LetterSpacing = 0.8;
        title.Foreground = UiPalette.Brush(p.Dim);
        title.Margin = new Thickness(10, 8, 10, 3);
        column.Children.Add(title);

        List<Control> rows = [];
        foreach (object? entry in group.Items)
        {
            switch (entry)
            {
                case Separator:
                    column.Children.Add(new Border
                    {
                        Height = 1,
                        Background = UiPalette.Brush(p.Edge),
                        Margin = new Thickness(2, 4),
                    });
                    break;
                case MenuItem item:
                    Border row = BuildRow(item, p);
                    rows.Add(row);
                    column.Children.Add(row);
                    break;
            }
        }

        _rows[group.Header as string ?? string.Empty] = rows;
        return column;
    }

    private Border BuildRow(MenuItem item, UiPalette p)
    {
        bool submenu = item.ItemCount > 0;
        string right = submenu ? "\u203a" : GestureText(item.InputGesture);
        TextBlock hint = Chrome.Text(right, size: submenu ? 13 : 11);
        hint.Foreground = UiPalette.Brush(p.Dim);
        hint.Margin = new Thickness(22, 0, 0, 0);
        DockPanel.SetDock(hint, Dock.Right);

        string check = item.ToggleType != MenuItemToggleType.None && item.IsChecked ? "\u2713 " : string.Empty;
        TextBlock label = Chrome.Text(check + (item.Header as string ?? string.Empty));
        label.Foreground = UiPalette.Brush(p.Foreground);

        DockPanel content = new();
        content.Children.Add(hint);
        content.Children.Add(label);
        Border row = new()
        {
            Child = content,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Opacity = item.IsEnabled ? 1 : 0.45,
            IsHitTestVisible = item.IsEnabled,
            Tag = item,
        };
        if (ToolTip.GetTip(item) is { } tip)
        {
            ToolTip.SetTip(row, tip);
        }

        row.PointerEntered += (_, _) => row.Background = UiPalette.Brush(p.Active);
        row.PointerExited += (_, _) => row.Background = Brushes.Transparent;
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                Activate(item, row);
                e.Handled = true;
            }
        };
        return row;
    }

    private void Activate(MenuItem item, Control row)
    {
        if (item.ItemCount > 0)
        {
            ShowSubmenu(item, row);
            return;
        }

        // Close first, then run: the action may open a dialog or move focus.
        Close();
        Dispatcher.UIThread.Post(() => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
    }

    /// <summary>Children of an entry as a context menu beside it; picks raise the original items.</summary>
    private void ShowSubmenu(MenuItem parent, Control row)
    {
        ContextMenu menu = new() { Placement = PlacementMode.RightEdgeAlignedTop };
        foreach (object? entry in parent.Items)
        {
            if (entry is Separator)
            {
                menu.Items.Add(new Separator());
            }
            else if (entry is MenuItem original)
            {
                MenuItem proxy = new()
                {
                    Header = original.Header,
                    InputGesture = original.InputGesture,
                    IsEnabled = original.IsEnabled,
                    ToggleType = original.ToggleType,
                    IsChecked = original.IsChecked,
                };
                if (ToolTip.GetTip(original) is { } tip)
                {
                    ToolTip.SetTip(proxy, tip);
                }

                proxy.Click += (_, _) =>
                {
                    Close();
                    Dispatcher.UIThread.Post(() => original.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
                };
                menu.Items.Add(proxy);
            }
        }

        LastSubmenu = menu;
        menu.Open(row);
    }

    /// <summary>"Ctrl+Shift+T", with "=" and "-" instead of OemPlus/OemMinus.</summary>
    public static string GestureText(KeyGesture? gesture) =>
        gesture?.ToString()
            .Replace("OemPlus", "=", StringComparison.Ordinal)
            .Replace("OemMinus", "-", StringComparison.Ordinal)
            .Replace("PageDown", "PgDn", StringComparison.Ordinal)
            .Replace("PageUp", "PgUp", StringComparison.Ordinal) ?? string.Empty;

    /// <summary>The submenu opened last (selftests drive it like a click).</summary>
    public ContextMenu? LastSubmenu { get; private set; }
}
