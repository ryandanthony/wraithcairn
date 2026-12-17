using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Wraithcairn;

/// <summary>One pane in the attention list.</summary>
/// <param name="Where">"workspace › layout" of the pane.</param>
/// <param name="Pane">Pane title.</param>
/// <param name="Message">What the program said.</param>
public sealed record AttentionEntry(StatusLevel Level, string Glyph, string Where, string Pane, string Message, object Target);

/// <summary>
/// The list behind the status bar counts (design/ui-polish/prototype.html,
/// "Attention list"): every pane with a program status, grouped NEEDS YOU,
/// FAILED, WORKING, DONE, with where it is and what it said. ↑↓ select,
/// Enter or a click jumps there, Escape closes.
/// </summary>
public sealed class AttentionPopup
{
    private const double PanelWidth = 680;

    private static readonly (StatusLevel Level, string Title)[] Groups =
    [
        (StatusLevel.Blocked, "NEEDS YOU"),
        (StatusLevel.Error, "FAILED"),
        (StatusLevel.Working, "WORKING"),
        (StatusLevel.Done, "DONE"),
    ];

    private readonly FloatingLayer _layer;
    private readonly List<Border> _rows = [];
    private IReadOnlyList<AttentionEntry> _entries = [];
    private Border? _frame;
    private int _selected;

    /// <summary>An entry was chosen (Enter or click); the target is what the window passed in.</summary>
    public event Action<object>? Chosen;

    /// <summary>Raised after the list closed.</summary>
    public event Action? Closed;

    public AttentionPopup(FloatingLayer layer)
    {
        _layer = layer;
    }

    public bool IsOpen => _frame is not null && ReferenceEquals(_layer.Content, _frame);

    /// <summary>Entries in the order shown (selftests).</summary>
    public IReadOnlyList<AttentionEntry> Entries => _entries;

    public void Open(Control anchor, IReadOnlyList<AttentionEntry> entries)
    {
        UiPalette p = UiPalette.Current;
        _entries = Groups.SelectMany(g => entries.Where(e => e.Level == g.Level)).ToList();
        _selected = 0;
        _rows.Clear();

        StackPanel list = new();
        foreach ((StatusLevel level, string title) in Groups)
        {
            List<AttentionEntry> group = _entries.Where(e => e.Level == level).ToList();
            if (group.Count == 0)
            {
                continue;
            }

            list.Children.Add(Heading(title, p));
            foreach (AttentionEntry entry in group)
            {
                Border row = BuildRow(entry, _rows.Count, p);
                _rows.Add(row);
                list.Children.Add(row);
            }
        }

        if (_rows.Count == 0)
        {
            list.Children.Add(Heading("NOTHING NEEDS YOU", p));
        }

        TextBlock foot = Chrome.Text("\u2191\u2193 select \u00b7 Enter jump \u00b7 Esc close \u00b7 Ctrl+Shift+J cycles without opening this list", size: 11);
        foot.Foreground = UiPalette.Brush(p.Dim);
        list.Children.Add(new Border
        {
            Child = foot,
            BorderBrush = UiPalette.Brush(p.Edge),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(10, 7, 10, 3),
            Margin = new Thickness(0, 4, 0, 0),
        });

        Border frame = new()
        {
            Child = list,
            Width = PanelWidth,
            Background = UiPalette.Brush(p.Menu),
            BorderBrush = UiPalette.Brush(p.Edge),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 18, Blur = 50, Color = Color.FromArgb(0x99, 0, 0, 0) }),
            Focusable = true,
        };
        frame.KeyDown += OnKey;

        _frame = frame;
        _layer.Show(frame, anchor, above: true, onClose: () =>
        {
            if (ReferenceEquals(_frame, frame))
            {
                _frame = null;
            }

            Closed?.Invoke();
        });
        Select(0);
        frame.Focus();
    }

    public void Close()
    {
        if (IsOpen)
        {
            _layer.Close();
        }
    }

    /// <summary>Jumps to the selected entry, as Enter does.</summary>
    public void ChooseSelected()
    {
        if (_selected < _entries.Count)
        {
            AttentionEntry entry = _entries[_selected];
            Close();
            Chosen?.Invoke(entry.Target);
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Select((_selected + 1) % Math.Max(1, _rows.Count));
                break;
            case Key.Up:
                Select((_selected - 1 + _rows.Count) % Math.Max(1, _rows.Count));
                break;
            case Key.Enter:
                ChooseSelected();
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Select(int index)
    {
        _selected = index;
        UiPalette p = UiPalette.Current;
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Background = i == index ? UiPalette.Brush(p.Active) : Brushes.Transparent;
            if (_rows[i].Child is Grid grid && grid.Children.OfType<Border>().FirstOrDefault(b => Equals(b.Tag, "enter")) is { } key)
            {
                key.IsVisible = i == index;
            }
        }
    }

    private static TextBlock Heading(string title, UiPalette p)
    {
        TextBlock heading = Chrome.Text(title, size: 10.5, weight: FontWeight.SemiBold);
        heading.LetterSpacing = 0.8;
        heading.Foreground = UiPalette.Brush(p.Dim);
        heading.Margin = new Thickness(10, 8, 10, 4);
        return heading;
    }

    private Border BuildRow(AttentionEntry entry, int index, UiPalette p)
    {
        TextBlock glyph = Chrome.Text(entry.Glyph, weight: Chrome.GlyphWeight(entry.Glyph));
        glyph.Foreground = UiPalette.Brush(p.Of(entry.Level));
        glyph.TextAlignment = TextAlignment.Center;

        TextBlock where = Chrome.Text();
        where.Inlines!.Add(new Run(entry.Where + " \u203a ") { Foreground = UiPalette.Brush(p.Dim) });
        where.Inlines.Add(new Run(entry.Pane) { Foreground = UiPalette.Brush(p.Foreground), FontWeight = FontWeight.SemiBold });

        TextBlock message = Chrome.Text(entry.Message);
        message.Foreground = UiPalette.Brush(p.Foreground);

        Border enter = new()
        {
            Child = Chrome.Text("Enter", size: 10.5),
            BorderBrush = UiPalette.Brush(p.Edge),
            BorderThickness = new Thickness(1, 1, 1, 2),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
            Tag = "enter",
        };
        if (enter.Child is TextBlock enterText)
        {
            enterText.Foreground = UiPalette.Brush(p.Dim);
        }

        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("18,260,*,Auto") };
        Grid.SetColumn(where, 1);
        Grid.SetColumn(message, 2);
        Grid.SetColumn(enter, 3);
        where.Margin = new Thickness(8, 0);
        message.Margin = new Thickness(0, 0, 8, 0);
        grid.Children.Add(glyph);
        grid.Children.Add(where);
        grid.Children.Add(message);
        grid.Children.Add(enter);

        Border row = new()
        {
            Child = grid,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ToolTip.SetTip(message, entry.Message);
        row.PointerEntered += (_, _) => Select(index);
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                Select(index);
                ChooseSelected();
                e.Handled = true;
            }
        };
        return row;
    }
}
