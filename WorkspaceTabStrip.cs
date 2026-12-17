using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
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
/// The workspace strip (Soft look, design/ui-polish/prototype.html):
///
///   - at the top, the ☰ menu button (the app has no menu bar),
///   - one row per open workspace, with a status badge (OSC 7501 roll-up),
///   - under the shown workspace, its layouts, each with its own badge
///     (only when it has more than one),
///   - "+ New workspace".
///
/// Docked top or bottom it turns into rounded tabs, with the layouts of the
/// shown workspace as a chip bar under them.
///
/// Click shows a workspace or layout, double-click renames it, middle-click
/// or the "×" closes a workspace, right-click shows <see cref="ContextMenuFor"/>
/// (workspace) or <see cref="LayoutContextMenuFor"/> (layout). Dragging a
/// workspace along the strip reorders it (a marker shows where it lands;
/// Escape or losing the pointer cancels). The strip only reports what
/// happened; <see cref="MainWindow"/> owns the workspaces and layouts.
/// </summary>
public sealed class WorkspaceTabStrip : Border
{
    /// <summary>Pixels the pointer must travel before a press becomes a drag.</summary>
    private const double DragThreshold = 6;

    /// <summary>Strip width when docked left or right.</summary>
    public const double VerticalWidth = 200;

    private static readonly IBrush DropBrush = new SolidColorBrush(Color.Parse("#f9a825"));

    private readonly StackPanel _items = new() { Spacing = 2 };
    private readonly StackPanel _layoutBar = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly ScrollViewer _scroll;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _dropMarker = new() { Fill = DropBrush, IsVisible = false };
    private readonly List<Border> _tabs = [];
    private readonly List<Border> _layoutItems = [];
    private Border _menuButton = new();

    private readonly List<string> _names = [];
    private readonly List<string> _tips = [];
    private readonly List<StatusSummary> _badges = [];
    private readonly List<string> _layoutNames = [];
    private readonly List<StatusSummary> _layoutBadges = [];

    private TabStripPosition _position = TabStripPosition.Left;
    private int _active = -1;
    private int _activeLayout = -1;
    private bool _showMenuButton = true;

    private int? _pressIndex;
    private bool _pressOnClose;
    private Point _pressPoint;
    private bool _dragging;
    private int _dropIndex = -1;

    /// <summary>A workspace was clicked (index).</summary>
    public event Action<int>? TabClicked;

    /// <summary>Close asked for a workspace: "×" or middle-click (index).</summary>
    public event Action<int>? CloseRequested;

    /// <summary>A workspace was double-clicked (index).</summary>
    public event Action<int>? RenameRequested;

    /// <summary>A workspace was dragged to a new position (from, to; indexes after the move).</summary>
    public event Action<int, int>? MoveRequested;

    /// <summary>"+ New workspace" was clicked; the control is the anchor for a menu.</summary>
    public event Action<Control>? AddRequested;

    /// <summary>A layout of the shown workspace was clicked (index).</summary>
    public event Action<int>? LayoutClicked;

    /// <summary>A layout was double-clicked (index).</summary>
    public event Action<int>? LayoutRenameRequested;

    /// <summary>The ☰ button was clicked; the control is the anchor for the menu panel.</summary>
    public event Action<Control>? MenuRequested;

    /// <summary>Builds the right-click menu of a workspace (index).</summary>
    public Func<int, ContextMenu?>? ContextMenuFor { get; set; }

    /// <summary>Builds the right-click menu of a layout (index).</summary>
    public Func<int, ContextMenu?>? LayoutContextMenuFor { get; set; }

    public WorkspaceTabStrip()
    {
        _scroll = new ScrollViewer { Content = _items };
        _overlay.Children.Add(_dropMarker);
        DockPanel content = new();
        content.Children.Add(_layoutBar);
        content.Children.Add(_scroll);
        Grid grid = new();
        grid.Children.Add(content);
        grid.Children.Add(_overlay);
        Child = grid;
        SetPosition(TabStripPosition.Left);
    }

    public TabStripPosition Position => _position;

    public Orientation Orientation => _items.Orientation;

    public IReadOnlyList<string> Names => _names;

    public int ActiveIndex => _active;

    public bool IsDragging => _dragging;

    /// <summary>The workspace controls, in order (selftest: pointer simulation).</summary>
    public IReadOnlyList<Control> TabControls => _tabs;

    /// <summary>The layout rows or chips of the shown workspace (empty when it has one layout).</summary>
    public IReadOnlyList<Control> LayoutControls => _layoutItems;

    /// <summary>The ☰ menu button.</summary>
    public Control MenuButton => _menuButton;

    /// <summary>Status badge per workspace (selftests).</summary>
    public IReadOnlyList<StatusSummary> Badges => _badges;

    /// <summary>Status badge per layout of the shown workspace (selftests).</summary>
    public IReadOnlyList<StatusSummary> LayoutBadges => _layoutBadges;

    /// <summary>Whether the ☰ button sits in the strip (the window shows it elsewhere when hidden).</summary>
    public bool ShowMenuButton
    {
        get => _showMenuButton;
        set
        {
            _showMenuButton = value;
            Rebuild();
        }
    }

    private bool Vertical => _position is TabStripPosition.Left or TabStripPosition.Right;

    /// <summary>Layouts are shown (nested rows or chip bar) only when there is a choice.</summary>
    private bool ShowsLayouts => _layoutNames.Count > 1;

    /// <summary>Docks the strip (the owner sets DockPanel.Dock) and turns it vertical or horizontal.</summary>
    public void SetPosition(TabStripPosition position)
    {
        _position = position;
        IsVisible = position != TabStripPosition.Hidden;
        bool vertical = Vertical;
        _items.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        _items.Spacing = vertical ? 2 : 4;
        _scroll.VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _scroll.HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Width = vertical ? VerticalWidth : double.NaN;
        Padding = vertical ? new Thickness(10, 4, 2, 10) : new Thickness(10, 4);
        DockPanel.SetDock(_layoutBar, position == TabStripPosition.Bottom ? Dock.Top : Dock.Bottom);
        _layoutBar.Margin = position == TabStripPosition.Bottom ? new Thickness(0, 0, 0, 4) : new Thickness(0, 4, 0, 0);
        Rebuild();
    }

    /// <summary>Repaints from <see cref="UiPalette.Current"/> (live theme switch).</summary>
    public void ApplyPalette() => Rebuild();

    /// <summary>Shows these workspaces (name, tooltip) with one active.</summary>
    public void SetTabs(IReadOnlyList<(string Name, string Tip)> tabs, int active) =>
        SetTabs(tabs.Select(t => (t.Name, t.Tip, StatusSummary.Empty)).ToList(), active);

    /// <summary>Sets the workspaces, each with a program status badge (OSC 7501 roll-up).</summary>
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

    /// <summary>Sets the layouts of the shown workspace, each with its status badge.</summary>
    public void SetLayouts(IReadOnlyList<(string Name, StatusSummary Status)> layouts, int active)
    {
        _layoutNames.Clear();
        _layoutNames.AddRange(layouts.Select(l => l.Name));
        _layoutBadges.Clear();
        _layoutBadges.AddRange(layouts.Select(l => l.Status));
        _activeLayout = active;
        Rebuild();
    }

    /// <summary>
    /// Updates only the status badges (spinner frames, status changes) when
    /// nothing else changed; avoids rebuilding mid-click.
    /// </summary>
    public void SetBadges(IReadOnlyList<StatusSummary> workspaces, IReadOnlyList<StatusSummary> layouts)
    {
        if (_dragging || workspaces.Count != _names.Count || layouts.Count != _layoutNames.Count)
        {
            return;
        }

        for (int i = 0; i < workspaces.Count; i++)
        {
            _badges[i] = workspaces[i];
            if (_tabs.ElementAtOrDefault(i)?.Tag is TextBlock badge)
            {
                ApplyBadge(badge, WorkspaceBadge(i), _tabs[i], _tips.ElementAtOrDefault(i) ?? string.Empty);
            }
        }

        for (int i = 0; i < layouts.Count; i++)
        {
            _layoutBadges[i] = layouts[i];
            if (_layoutItems.ElementAtOrDefault(i)?.Tag is TextBlock badge)
            {
                ApplyBadge(badge, layouts[i], _layoutItems[i], LayoutTip(i));
            }
        }
    }

    /// <summary>A shown workspace with nested layouts lets the layouts carry the badges.</summary>
    private StatusSummary WorkspaceBadge(int index) =>
        index == _active && Vertical && ShowsLayouts ? StatusSummary.Empty : _badges.ElementAtOrDefault(index) ?? StatusSummary.Empty;

    private string LayoutTip(int index) => index < 9 ? $"Layout {_layoutNames[index]}   (Alt+{index + 1})" : $"Layout {_layoutNames[index]}";

    private static void ApplyBadge(TextBlock badge, StatusSummary status, Control owner, string tip)
    {
        badge.Text = status.IsNotable ? status.Glyph : string.Empty;
        badge.FontWeight = Chrome.GlyphWeight(badge.Text);
        badge.IsVisible = status.IsNotable;
        badge.Foreground = UiPalette.Brush(status.Color);
        ToolTip.SetTip(owner, status.IsNotable ? $"{tip}\n\n{status.Tooltip}" : tip);
    }

    // ----- building -------------------------------------------------------------

    private void Rebuild()
    {
        UiPalette p = UiPalette.Current;
        Background = Brushes.Transparent;
        _items.Children.Clear();
        _tabs.Clear();
        _layoutItems.Clear();
        _layoutBar.Children.Clear();

        _menuButton = BuildMenuButton(p);
        if (_showMenuButton)
        {
            _items.Children.Add(_menuButton);
        }

        for (int i = 0; i < _names.Count; i++)
        {
            Border tab = BuildWorkspace(i, p);
            _tabs.Add(tab);
            _items.Children.Add(tab);
            if (i == _active && Vertical && ShowsLayouts)
            {
                for (int j = 0; j < _layoutNames.Count; j++)
                {
                    Border row = BuildLayout(j, p);
                    _layoutItems.Add(row);
                    _items.Children.Add(row);
                }
            }
        }

        _items.Children.Add(BuildAdd(p));

        _layoutBar.IsVisible = !Vertical && ShowsLayouts;
        if (_layoutBar.IsVisible)
        {
            TextBlock label = Chrome.Text("LAYOUTS", size: 10);
            label.LetterSpacing = 0.8;
            label.Foreground = UiPalette.Brush(p.Dim);
            label.Margin = new Thickness(0, 0, 4, 0);
            _layoutBar.Children.Add(label);
            for (int j = 0; j < _layoutNames.Count; j++)
            {
                Border chip = BuildLayout(j, p);
                _layoutItems.Add(chip);
                _layoutBar.Children.Add(chip);
            }
        }
    }

    /// <summary>"☰  wraithcairn": opens the menu panel.</summary>
    private Border BuildMenuButton(UiPalette p)
    {
        TextBlock text = Chrome.Text(weight: FontWeight.SemiBold);
        text.Inlines!.Add(new Run("\u2630") { FontSize = 15, FontWeight = FontWeight.Normal, Foreground = UiPalette.Brush(p.Dim) });
        text.Inlines.Add(new Run(Vertical ? "   wraithcairn" : string.Empty) { Foreground = UiPalette.Brush(p.Foreground) });
        Border button = new()
        {
            Child = text,
            Padding = new Thickness(8, 5),
            Margin = Vertical ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 4, 0),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(button, "Menu");
        Hover(button, p, () => false);
        button.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                MenuRequested?.Invoke(button);
                e.Handled = true;
            }
        };
        return button;
    }

    private Border BuildAdd(UiPalette p)
    {
        TextBlock text = Chrome.Text(Vertical ? "+ New workspace" : "+");
        text.Foreground = UiPalette.Brush(p.Dim);
        Border add = new()
        {
            Child = text,
            Padding = Vertical ? new Thickness(10, 7) : new Thickness(10, 6),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(add, "New or open a workspace");
        Hover(add, p, () => false);
        add.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                AddRequested?.Invoke(add);
                e.Handled = true;
            }
        };
        return add;
    }

    private Border BuildWorkspace(int index, UiPalette p)
    {
        bool active = index == _active;
        bool vertical = Vertical;
        bool nested = active && vertical && ShowsLayouts;

        // Selected look: the shown workspace when it has no nested layouts to carry it.
        bool lifted = active && !nested;

        TextBlock twisty = Chrome.Text(nested ? "\u25be" : "\u25b8", size: 10);
        twisty.Width = 14;
        twisty.Foreground = UiPalette.Brush(p.Dim);
        twisty.IsVisible = vertical;
        DockPanel.SetDock(twisty, Dock.Left);

        TextBlock close = Chrome.Text("\u00d7", size: 13);
        close.Margin = new Thickness(6, 0, 0, 0);
        close.Foreground = UiPalette.Brush(p.Dim);
        close.Opacity = 0;
        close.Cursor = new Cursor(StandardCursorType.Hand);
        close.Tag = "close";
        ToolTip.SetTip(close, "Close workspace");
        DockPanel.SetDock(close, Dock.Right);

        TextBlock badge = Badge();

        TextBlock name = Chrome.Text(_names[index], weight: active ? FontWeight.SemiBold : FontWeight.Normal);
        name.Foreground = UiPalette.Brush(active ? p.Foreground : p.Dim);

        DockPanel content = new();
        content.Children.Add(twisty);
        content.Children.Add(close);
        content.Children.Add(badge);
        content.Children.Add(name);

        Border tab = new()
        {
            Child = content,
            Padding = vertical ? new Thickness(6, 7, 10, 7) : new Thickness(14, 6, 10, 6),
            MinWidth = vertical ? 0 : 140,
            MaxWidth = vertical ? double.PositiveInfinity : 240,
            CornerRadius = new CornerRadius(vertical ? 8 : 10),
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = badge,
        };
        Lift(tab, p, lifted);
        ApplyBadge(badge, WorkspaceBadge(index), tab, _tips.ElementAtOrDefault(index) ?? string.Empty);
        tab.ContextMenu = ContextMenuFor?.Invoke(index);

        tab.PointerEntered += (_, _) => close.Opacity = 1;
        tab.PointerExited += (_, _) => close.Opacity = 0;
        Hover(tab, p, () => lifted);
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

    /// <summary>A layout of the shown workspace: a nested row (vertical) or a chip (horizontal).</summary>
    private Border BuildLayout(int index, UiPalette p)
    {
        bool active = index == _activeLayout;
        bool vertical = Vertical;

        TextBlock badge = Badge();
        DockPanel content = new();
        content.Children.Add(badge);
        if (vertical && index < 9)
        {
            TextBlock key = Chrome.Text($"Alt+{index + 1}", size: 10);
            key.Foreground = UiPalette.Brush(p.Dim);
            key.Margin = new Thickness(6, 0, 4, 0);
            key.Opacity = 0;
            key.Tag = "key";
            DockPanel.SetDock(key, Dock.Right);
            content.Children.Add(key);
        }

        TextBlock name = Chrome.Text(_layoutNames[index], weight: active && !vertical ? FontWeight.SemiBold : FontWeight.Normal);
        name.Foreground = UiPalette.Brush(active ? p.Foreground : p.Dim);
        content.Children.Add(name);

        Border item = new()
        {
            Child = content,
            Padding = vertical ? new Thickness(26, 7, 10, 7) : new Thickness(11, 3),
            CornerRadius = vertical ? new CornerRadius(8) : Chrome.Pill,
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = badge,
        };
        if (vertical)
        {
            Lift(item, p, active);
        }
        else
        {
            item.Background = active ? UiPalette.Brush(p.Active) : Brushes.Transparent;
        }

        ApplyBadge(badge, _layoutBadges.ElementAtOrDefault(index) ?? StatusSummary.Empty, item, LayoutTip(index));
        item.ContextMenu = LayoutContextMenuFor?.Invoke(index);
        Hover(item, p, () => active);
        item.PointerEntered += (_, _) => SetKeyHint(content, 0.8);
        item.PointerExited += (_, _) => SetKeyHint(content, 0);
        item.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                LayoutRenameRequested?.Invoke(index);
            }
            else
            {
                LayoutClicked?.Invoke(index);
            }

            e.Handled = true;
        };
        return item;
    }

    private static void SetKeyHint(Panel content, double opacity)
    {
        foreach (TextBlock key in content.Children.OfType<TextBlock>().Where(t => Equals(t.Tag, "key")))
        {
            key.Opacity = opacity;
        }
    }

    private static TextBlock Badge()
    {
        TextBlock badge = Chrome.Text(size: 12, weight: FontWeight.Bold);
        badge.Width = 14;
        badge.TextAlignment = TextAlignment.Center;
        badge.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(badge, Dock.Right);
        return badge;
    }

    /// <summary>Selected rows sit on the pane color with a soft shadow, like a pane card.</summary>
    private static void Lift(Border item, UiPalette p, bool lifted)
    {
        item.Background = lifted ? UiPalette.Brush(p.Background) : Brushes.Transparent;
        item.BoxShadow = lifted
            ? new BoxShadows(new BoxShadow { OffsetY = 1, Color = p.Edge }, [new BoxShadow { OffsetY = 4, Blur = 12, Spread = -6, Color = Color.FromArgb(0x88, 0, 0, 0) }])
            : default;
    }

    private static void Hover(Border item, UiPalette p, Func<bool> selected)
    {
        item.PointerEntered += (_, _) =>
        {
            if (!selected())
            {
                item.Background = UiPalette.Brush(p.Hover);
            }
        };
        item.PointerExited += (_, _) =>
        {
            if (!selected())
            {
                item.Background = Brushes.Transparent;
            }
        };
    }

    // ----- workspace drag and clicks ----------------------------------------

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
        bool vertical = Vertical;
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

        bool vertical = Vertical;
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
}
