using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Wraithcairn;

/// <summary>Where the workspace tab strip sits (config "tabPosition").</summary>
public enum TabStripPosition
{
    Left,
    Right,
    Top,
    Bottom,
    Hidden,
}

/// <summary>
/// The workspace tab strip: one tab per open workspace file, labelled with
/// the workspace name, plus a "+" for a new/opened workspace. Vertical when
/// docked left or right, horizontal at the top or bottom.
///
/// Click shows a tab, double-click renames it, middle-click or the "×"
/// closes it, right-click shows <see cref="ContextMenuFor"/>. Dragging a tab
/// along the strip reorders it (a marker shows where it lands; Escape or
/// losing the pointer cancels). The strip only reports what happened;
/// <see cref="MainWindow"/> owns the workspaces.
/// </summary>
public sealed class WorkspaceTabStrip : Border
{
    /// <summary>Pixels the pointer must travel before a press becomes a drag.</summary>
    private const double DragThreshold = 6;

    /// <summary>Strip width when docked left or right.</summary>
    public const double VerticalWidth = 170;

    private static readonly Color Accent = Color.Parse("#89b4fa");
    private static readonly IBrush DropBrush = new SolidColorBrush(Color.Parse("#f9a825"));

    private readonly StackPanel _items = new();
    private readonly ScrollViewer _scroll;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _dropMarker = new() { Fill = DropBrush, IsVisible = false };
    private readonly Border _add;
    private readonly List<Border> _tabs = [];
    private readonly List<string> _names = [];

    private TabStripPosition _position = TabStripPosition.Left;
    private int _active = -1;

    private IBrush _stripBrush = Brushes.Transparent;
    private IBrush _activeBrush = Brushes.Transparent;
    private IBrush _hoverBrush = Brushes.Transparent;
    private IBrush _textBrush = Brushes.White;
    private IBrush _dimTextBrush = Brushes.Gray;
    private IBrush _edgeBrush = Brushes.Transparent;
    private IBrush _accentBrush = new SolidColorBrush(Accent);

    private int? _pressIndex;
    private bool _pressOnClose;
    private Point _pressPoint;
    private bool _dragging;
    private int _dropIndex = -1;

    /// <summary>A tab was clicked (index).</summary>
    public event Action<int>? TabClicked;

    /// <summary>Close asked for a tab: "×" or middle-click (index).</summary>
    public event Action<int>? CloseRequested;

    /// <summary>A tab was double-clicked (index).</summary>
    public event Action<int>? RenameRequested;

    /// <summary>A tab was dragged to a new position (from, to; indexes after the move).</summary>
    public event Action<int, int>? MoveRequested;

    /// <summary>The "+" was clicked; the control is the anchor for a menu.</summary>
    public event Action<Control>? AddRequested;

    /// <summary>Builds the right-click menu of a tab (index).</summary>
    public Func<int, ContextMenu?>? ContextMenuFor { get; set; }

    public WorkspaceTabStrip()
    {
        _add = new Border
        {
            Padding = new Thickness(10, 5),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new TextBlock { Text = "+", FontSize = 14, FontWeight = FontWeight.SemiBold },
        };
        ToolTip.SetTip(_add, "New or open a workspace");
        _add.PointerEntered += (_, _) => _add.Background = _hoverBrush;
        _add.PointerExited += (_, _) => _add.Background = Brushes.Transparent;
        _add.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                AddRequested?.Invoke(_add);
                e.Handled = true;
            }
        };

        _scroll = new ScrollViewer { Content = _items };
        _overlay.Children.Add(_dropMarker);
        Grid grid = new();
        grid.Children.Add(_scroll);
        grid.Children.Add(_overlay);
        Child = grid;
        SetPosition(TabStripPosition.Left);
    }

    public TabStripPosition Position => _position;

    public Orientation Orientation => _items.Orientation;

    public IReadOnlyList<string> Names => _names;

    public int ActiveIndex => _active;

    public bool IsDragging => _dragging;

    /// <summary>The tab controls, in order (selftest: pointer simulation).</summary>
    public IReadOnlyList<Control> TabControls => _tabs;

    /// <summary>The "+" control.</summary>
    public Control AddButton => _add;

    /// <summary>Docks the strip (the owner sets DockPanel.Dock) and turns it vertical or horizontal.</summary>
    public void SetPosition(TabStripPosition position)
    {
        _position = position;
        IsVisible = position != TabStripPosition.Hidden;
        bool vertical = position is TabStripPosition.Left or TabStripPosition.Right;
        _items.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        _scroll.VerticalScrollBarVisibility = vertical ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        _scroll.HorizontalScrollBarVisibility = vertical ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        Width = vertical ? VerticalWidth : double.NaN;
        BorderThickness = position switch
        {
            TabStripPosition.Left => new Thickness(0, 0, 1, 0),
            TabStripPosition.Right => new Thickness(1, 0, 0, 0),
            TabStripPosition.Top => new Thickness(0, 0, 0, 1),
            TabStripPosition.Bottom => new Thickness(0, 1, 0, 0),
            _ => default,
        };
        Rebuild();
    }

    /// <summary>Recolors from the terminal theme (live theme switch).</summary>
    public void SetColors(Color background, Color foreground)
    {
        _stripBrush = new SolidColorBrush(Mix(background, Colors.White, 0.035));
        _hoverBrush = new SolidColorBrush(Mix(background, Colors.White, 0.10));
        _activeBrush = new SolidColorBrush(Mix(background, Accent, 0.28));
        _textBrush = new SolidColorBrush(foreground);
        _dimTextBrush = new SolidColorBrush(Mix(foreground, background, 0.35));
        _edgeBrush = new SolidColorBrush(Mix(background, Colors.White, 0.12));
        _accentBrush = new SolidColorBrush(Accent);
        Background = _stripBrush;
        BorderBrush = _edgeBrush;
        if (_add.Child is TextBlock plus)
        {
            plus.Foreground = _dimTextBrush;
        }

        Rebuild();
    }

    /// <summary>Shows these tabs (name, tooltip) with one active.</summary>
    public void SetTabs(IReadOnlyList<(string Name, string Tip)> tabs, int active) =>
        SetTabs(tabs.Select(t => (t.Name, t.Tip, StatusSummary.Empty)).ToList(), active);

    /// <summary>Sets the tabs, each with a program status badge (OSC 7501 roll-up).</summary>
    public void SetTabs(IReadOnlyList<(string Name, string Tip, StatusSummary Status)> tabs, int active)
    {
        if (_dragging)
        {
            CancelDrag();
        }

        _names.Clear();
        _names.AddRange(tabs.Select(t => t.Name));
        _tips.Clear();
        _tips.AddRange(tabs.Select(t => t.Tip));
        _badges.Clear();
        _badges.AddRange(tabs.Select(t => t.Status));
        _active = active;
        Rebuild();
    }

    /// <summary>
    /// Updates only the status badges (spinner frames, status changes) when
    /// the tabs are otherwise unchanged; avoids rebuilding mid-click.
    /// </summary>
    public void SetBadges(IReadOnlyList<StatusSummary> badges)
    {
        if (badges.Count != _names.Count || _dragging)
        {
            return;
        }

        for (int i = 0; i < badges.Count; i++)
        {
            _badges[i] = badges[i];
            if (_tabs.ElementAtOrDefault(i)?.Tag is TextBlock badge)
            {
                ApplyBadge(badge, _tabs[i], i);
            }
        }
    }

    /// <summary>Status badge glyph per tab (selftests).</summary>
    public IReadOnlyList<StatusSummary> Badges => _badges;

    private readonly List<string> _tips = [];
    private readonly List<StatusSummary> _badges = [];

    private void ApplyBadge(TextBlock badge, Border tab, int index)
    {
        StatusSummary status = _badges.ElementAtOrDefault(index) ?? StatusSummary.Empty;
        badge.Text = status.IsNotable ? status.Glyph : string.Empty;
        badge.IsVisible = status.IsNotable;
        badge.Foreground = new SolidColorBrush(status.Color);
        string tip = _tips.ElementAtOrDefault(index) ?? string.Empty;
        ToolTip.SetTip(tab, status.IsNotable ? $"{tip}\n\n{status.Tooltip}" : tip);
    }

    private void Rebuild()
    {
        _items.Children.Clear();
        _tabs.Clear();
        for (int i = 0; i < _names.Count; i++)
        {
            Border tab = BuildTab(i);
            _tabs.Add(tab);
            _items.Children.Add(tab);
        }

        _items.Children.Add(_add);
    }

    private Border BuildTab(int index)
    {
        bool active = index == _active;
        bool vertical = _items.Orientation == Orientation.Vertical;

        TextBlock close = new()
        {
            Text = "\u00d7",
            FontSize = 13,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = _dimTextBrush,
            Opacity = active ? 1 : 0,
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = "close",
        };
        ToolTip.SetTip(close, "Close workspace tab");
        DockPanel.SetDock(close, Dock.Right);

        TextBlock name = new()
        {
            Text = _names[index],
            FontSize = 12,
            FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = active ? _textBrush : _dimTextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

        TextBlock badge = new()
        {
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(badge, Dock.Left);

        DockPanel content = new();
        content.Children.Add(close);
        content.Children.Add(badge);
        content.Children.Add(name);

        // Accent on the edge facing the terminal; same thickness when idle so
        // tabs don't shift when the active one changes.
        Thickness edge = _position switch
        {
            TabStripPosition.Right => new Thickness(3, 0, 0, 0),
            TabStripPosition.Top => new Thickness(0, 0, 0, 2),
            TabStripPosition.Bottom => new Thickness(0, 2, 0, 0),
            _ => new Thickness(0, 0, 3, 0),
        };

        Border tab = new()
        {
            Child = content,
            Padding = vertical ? new Thickness(10, 6, 8, 6) : new Thickness(12, 5, 8, 5),
            MaxWidth = vertical ? double.PositiveInfinity : 220,
            MinWidth = vertical ? 0 : 80,
            Background = active ? _activeBrush : Brushes.Transparent,
            BorderThickness = edge,
            BorderBrush = active ? _accentBrush : Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        tab.Tag = badge;
        ApplyBadge(badge, tab, index);
        tab.ContextMenu = ContextMenuFor?.Invoke(index);

        tab.PointerEntered += (_, _) =>
        {
            close.Opacity = 1;
            if (!active)
            {
                tab.Background = _hoverBrush;
            }
        };
        tab.PointerExited += (_, _) =>
        {
            close.Opacity = active ? 1 : 0;
            if (!active)
            {
                tab.Background = Brushes.Transparent;
            }
        };
        tab.PointerPressed += (_, e) => OnTabPressed(index, tab, e);
        tab.PointerMoved += (_, e) => OnTabMoved(tab, e);
        tab.PointerReleased += (_, e) => OnTabReleased(e);
        tab.PointerCaptureLost += (_, _) =>
        {
            if (_dragging)
            {
                CancelDrag();
            }

            _pressIndex = null;
        };
        return tab;
    }

    private void OnTabPressed(int index, Border tab, PointerPressedEventArgs e)
    {
        PointerPointProperties props = e.GetCurrentPoint(tab).Properties;
        if (props.IsMiddleButtonPressed)
        {
            CloseRequested?.Invoke(index);
            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return; // right-click: the context menu
        }

        if (e.ClickCount == 2)
        {
            _pressIndex = null;
            RenameRequested?.Invoke(index);
            e.Handled = true;
            return;
        }

        _pressIndex = index;
        _pressOnClose = e.Source is TextBlock { Tag: "close" };
        _pressPoint = e.GetPosition(_items);
        e.Pointer.Capture(tab);
        e.Handled = true;
    }

    private void OnTabMoved(Border tab, PointerEventArgs e)
    {
        if (_pressIndex is not int from || _pressOnClose)
        {
            return;
        }

        Point at = e.GetPosition(_items);
        if (!_dragging)
        {
            Vector delta = at - _pressPoint;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
            {
                return;
            }

            _dragging = true;
            tab.Opacity = 0.6;
            tab.Cursor = new Cursor(StandardCursorType.DragMove);
        }

        _dropIndex = DropIndexAt(at);
        ShowDropMarker(_dropIndex, from);
    }

    private void OnTabReleased(PointerReleasedEventArgs e)
    {
        if (_pressIndex is not int from)
        {
            return;
        }

        bool wasDragging = _dragging;
        bool onClose = _pressOnClose;
        int drop = _dropIndex;
        ResetDrag();
        e.Pointer.Capture(null);
        e.Handled = true;

        if (wasDragging)
        {
            // Insertion slot to final index: slots after the source shift by one.
            int to = drop > from ? drop - 1 : drop;
            if (drop >= 0 && to != from)
            {
                MoveRequested?.Invoke(from, to);
            }
        }
        else if (onClose)
        {
            CloseRequested?.Invoke(from);
        }
        else
        {
            TabClicked?.Invoke(from);
        }
    }

    /// <summary>Aborts an in-progress drag (Escape, pointer lost).</summary>
    public void CancelDrag() => ResetDrag();

    private void ResetDrag()
    {
        if (_pressIndex is int i && i < _tabs.Count)
        {
            _tabs[i].Opacity = 1;
            _tabs[i].Cursor = new Cursor(StandardCursorType.Hand);
        }

        _pressIndex = null;
        _pressOnClose = false;
        _dragging = false;
        _dropIndex = -1;
        _dropMarker.IsVisible = false;
    }

    /// <summary>Insertion slot (0..count) for a point in item coordinates.</summary>
    private int DropIndexAt(Point at)
    {
        bool vertical = _items.Orientation == Orientation.Vertical;
        for (int i = 0; i < _tabs.Count; i++)
        {
            Rect b = _tabs[i].Bounds;
            double center = vertical ? b.Y + (b.Height / 2) : b.X + (b.Width / 2);
            if ((vertical ? at.Y : at.X) < center)
            {
                return i;
            }
        }

        return _tabs.Count;
    }

    private void ShowDropMarker(int slot, int from)
    {
        if (slot < 0 || _tabs.Count == 0 || slot == from || slot == from + 1)
        {
            _dropMarker.IsVisible = false; // dropping here changes nothing
            return;
        }

        bool vertical = _items.Orientation == Orientation.Vertical;
        Rect b = slot < _tabs.Count ? _tabs[slot].Bounds : _tabs[^1].Bounds;
        Point edge = slot < _tabs.Count ? b.TopLeft : (vertical ? b.BottomLeft : b.TopRight);
        if (_items.TranslatePoint(edge, _overlay) is not Point p)
        {
            return;
        }

        const double thickness = 2;
        _dropMarker.Width = vertical ? b.Width : thickness;
        _dropMarker.Height = vertical ? thickness : b.Height;
        Canvas.SetLeft(_dropMarker, vertical ? p.X : p.X - (thickness / 2));
        Canvas.SetTop(_dropMarker, vertical ? p.Y - (thickness / 2) : p.Y);
        _dropMarker.IsVisible = true;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + ((b.R - a.R) * t)),
        (byte)(a.G + ((b.G - a.G) * t)),
        (byte)(a.B + ((b.B - a.B) * t)));
}
