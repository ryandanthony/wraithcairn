using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Wraithcairn;

/// <summary>
/// Bottom bar (Soft look with Pro's segments, design/ui-polish/prototype.html):
///
///   [‖ 1 needs you | ✗ 1 failed | ◐ 3 working | ✓ 1 done]  Ctrl+Shift+J      [~/code | 3 panes | default › status]
///
/// The left group counts program statuses (OSC 7501) across every workspace
/// (blocked and failed solid, the others colored text) and opens the
/// attention list when clicked; "✓ all quiet" when there is nothing. The
/// right group says where you are; engine, shell and workspace file are in
/// its tooltip. Short messages ("saved layout …") show between the two.
/// </summary>
public sealed class StatusBar : Border
{
    private static readonly TimeSpan MessageTime = TimeSpan.FromSeconds(6);

    private readonly Border _counts;
    private readonly StackPanel _countSegments = new() { Orientation = Orientation.Horizontal };
    private readonly Border _hint;
    private readonly TextBlock _message;
    private readonly Border _context;
    private readonly StackPanel _contextSegments = new() { Orientation = Orientation.Horizontal };
    private readonly Border _menuButton;
    private IDisposable? _messageTimer;
    private int _frame;

    private (int Blocked, int Error, int Working, int Done, int ToResume) _numbers;
    private (string Cwd, int Panes, string Workspace, string Layout, string? Tty) _where = ("~", 0, string.Empty, string.Empty, null);

    /// <summary>The count group was clicked; the control is the anchor for the attention list.</summary>
    public event Action<Control>? AttentionRequested;

    /// <summary>The ☰ button was clicked (shown here only while the workspace strip is hidden).</summary>
    public event Action<Control>? MenuRequested;

    public StatusBar()
    {
        _counts = Group(_countSegments);
        _counts.Cursor = new Cursor(StandardCursorType.Hand);
        _counts.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                AttentionRequested?.Invoke(_counts);
                e.Handled = true;
            }
        };

        _hint = new Border
        {
            Child = Chrome.Text("Ctrl+Shift+J", size: 10.5),
            BorderThickness = new Thickness(1, 1, 1, 2),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 0),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
        };
        ToolTip.SetTip(_hint, "Jump to the next pane that needs you");

        _message = Chrome.Text(size: Chrome.SmallFontSize);
        _message.Margin = new Thickness(12, 0);
        _message.HorizontalAlignment = HorizontalAlignment.Right;

        _context = Group(_contextSegments);
        _context.Cursor = new Cursor(StandardCursorType.Help);
        DockPanel.SetDock(_context, Dock.Right);

        TextBlock burger = Chrome.Text("\u2630", size: 15);
        _menuButton = new Border
        {
            Child = burger,
            Padding = new Thickness(6, 2),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(6),
            Cursor = new Cursor(StandardCursorType.Hand),
            IsVisible = false,
        };
        ToolTip.SetTip(_menuButton, "Menu");
        _menuButton.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                MenuRequested?.Invoke(_menuButton);
                e.Handled = true;
            }
        };

        StackPanel left = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_menuButton);
        left.Children.Add(_counts);
        left.Children.Add(_hint);
        DockPanel.SetDock(left, Dock.Left);

        DockPanel row = new() { LastChildFill = true };
        row.Children.Add(left);
        row.Children.Add(_context);
        row.Children.Add(_message);

        Child = row;
        Height = 38;
        Padding = new Thickness(10, 0, 10, 8);
        ApplyPalette();
    }

    /// <summary>Everything the bar shows, as text (selftests).</summary>
    public string Text => string.Join("  |  ", new[] { CountsText, _message.Text ?? string.Empty, ContextText }.Where(t => t.Length > 0));

    /// <summary>The count group as text, e.g. "‖ 1 needs you · ◐ 2 working" or "✓ all quiet".</summary>
    public string CountsText { get; private set; } = string.Empty;

    /// <summary>The where-am-I group as text.</summary>
    public string ContextText => $"{_where.Cwd} · {_where.Panes} pane{(_where.Panes == 1 ? string.Empty : "s")} · {_where.Workspace} \u203a {_where.Layout}";

    /// <summary>The ☰ button (anchor for the menu panel when the strip is hidden).</summary>
    public Control MenuButton => _menuButton;

    /// <summary>Shows the ☰ button at the left (when the workspace strip, which normally holds it, is hidden).</summary>
    public bool ShowMenuButton
    {
        get => _menuButton.IsVisible;
        set => _menuButton.IsVisible = value;
    }

    /// <summary>Program status counts across all workspaces, plus panes waiting for Resume / Skip.</summary>
    public void SetCounts(int blocked, int error, int working, int done, int toResume, int frame = 0)
    {
        (int, int, int, int, int) numbers = (blocked, error, working, done, toResume);
        if (numbers == _numbers && frame == _frame && _countSegments.Children.Count > 0)
        {
            return;
        }

        _numbers = numbers;
        _frame = frame;
        BuildCounts();
    }

    /// <summary>
    /// Where the focused pane is; <paramref name="tooltip"/> holds the details (engine, shell, file).
    /// <paramref name="tty"/> is the focused pane's terminal device (e.g. <c>pts/2</c>), null to hide it.
    /// </summary>
    public void SetContext(string cwd, int panes, string workspace, string layout, string tooltip, string? tty = null)
    {
        _where = (cwd, panes, workspace, layout, tty);
        ToolTip.SetTip(_context, tooltip);
        BuildContext();
    }

    /// <summary>Shows a short message for a few seconds ("saved layout …", "drop to swap …").</summary>
    public void ShowMessage(string text)
    {
        _message.Text = text;
        ToolTip.SetTip(_message, text);
        _messageTimer?.Dispose();
        _messageTimer = DispatcherTimer.RunOnce(() => _message.Text = string.Empty, MessageTime);
    }

    /// <summary>Repaints from <see cref="UiPalette.Current"/> (live theme switch).</summary>
    public void ApplyPalette()
    {
        UiPalette p = UiPalette.Current;
        Background = Brushes.Transparent;
        _hint.BorderBrush = UiPalette.Brush(p.Edge);
        if (_hint.Child is TextBlock hint)
        {
            hint.Foreground = UiPalette.Brush(p.Dim);
        }

        _message.Foreground = UiPalette.Brush(p.Dim);
        if (_menuButton.Child is TextBlock burger)
        {
            burger.Foreground = UiPalette.Brush(p.Dim);
        }

        BuildCounts();
        BuildContext();
    }

    private static Border Group(Control content) => new()
    {
        Child = content,
        Height = 26,
        CornerRadius = new CornerRadius(9),
        ClipToBounds = true,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The floating look of a group, from the palette in use now.</summary>
    private static void PaintGroup(Border group, UiPalette p)
    {
        group.Background = UiPalette.Brush(p.Background);
        group.BoxShadow = Chrome.GroupShadow(p);
    }

    private void BuildCounts()
    {
        UiPalette p = UiPalette.Current;
        PaintGroup(_counts, p);
        _countSegments.Children.Clear();
        List<string> text = [];

        void Add(StatusLevel level, int count, string label, string glyph)
        {
            if (count == 0)
            {
                return;
            }

            Color color = p.Of(level);
            bool solid = level is StatusLevel.Blocked or StatusLevel.Error;
            IBrush ink = UiPalette.Brush(solid ? p.Background : color);
            IBrush fill = solid ? UiPalette.Brush(UiPalette.Mix(color, p.Background, 0.12)) : Brushes.Transparent;
            Segment(glyph, $"{count} {label}", ink, fill, solid ? UiPalette.Brush(color) : UiPalette.Brush(p.Hover), FontWeight.SemiBold);
            text.Add($"{glyph} {count} {label}");
        }

        Add(StatusLevel.Blocked, _numbers.Blocked, "needs you", ProgramStatusView.GlyphOf(StatusLevel.Blocked));
        Add(StatusLevel.Error, _numbers.Error, "failed", ProgramStatusView.GlyphOf(StatusLevel.Error));
        Add(StatusLevel.Working, _numbers.Working, "working", ProgramStatusView.GlyphOf(StatusLevel.Working, _frame));
        Add(StatusLevel.Done, _numbers.Done, "done", ProgramStatusView.GlyphOf(StatusLevel.Done));
        if (_numbers.ToResume > 0)
        {
            Segment("\u27f2", $"{_numbers.ToResume} to resume", UiPalette.Brush(p.Accent), Brushes.Transparent, UiPalette.Brush(p.Hover), FontWeight.SemiBold);
            text.Add($"\u27f2 {_numbers.ToResume} to resume");
        }

        if (_countSegments.Children.Count == 0)
        {
            Segment(string.Empty, "\u2713 all quiet", UiPalette.Brush(p.Dim), Brushes.Transparent, Brushes.Transparent, FontWeight.Normal);
            text.Add("\u2713 all quiet");
        }

        _hint.IsVisible = _numbers.Blocked + _numbers.Error + _numbers.Done > 0;
        CountsText = string.Join(" \u00b7 ", text);
        ToolTip.SetTip(_counts, _countSegments.Children.Count > 0 ? "Show what needs you" : null);
    }

    /// <summary>One segment of the count group; segments after the first get a divider.</summary>
    private void Segment(string glyph, string label, IBrush ink, IBrush fill, IBrush hover, FontWeight weight)
    {
        TextBlock text = Chrome.Text(size: Chrome.SmallFontSize, weight: weight);
        if (glyph.Length > 0)
        {
            text.Inlines!.Add(new Run(glyph + " ") { FontWeight = Chrome.GlyphWeight(glyph, weight) });
        }

        text.Inlines!.Add(new Run(label));
        text.Foreground = ink;
        Border segment = new()
        {
            Child = text,
            Padding = new Thickness(12, 0),
            Background = fill,
            BorderBrush = UiPalette.Brush(UiPalette.Current.Edge),
            BorderThickness = _countSegments.Children.Count > 0 && fill == Brushes.Transparent ? new Thickness(1, 0, 0, 0) : default,
        };
        segment.PointerEntered += (_, _) => segment.Background = hover;
        segment.PointerExited += (_, _) => segment.Background = fill;
        _countSegments.Children.Add(segment);
    }

    private void BuildContext()
    {
        UiPalette p = UiPalette.Current;
        PaintGroup(_context, p);
        _contextSegments.Children.Clear();
        IBrush dim = UiPalette.Brush(p.Dim);

        TextBlock where = Chrome.Text(size: Chrome.SmallFontSize);
        where.Inlines!.Add(new Run($"{_where.Workspace}\u00a0\u203a\u00a0") { Foreground = dim });
        where.Inlines.Add(new Run(_where.Layout) { Foreground = UiPalette.Brush(p.Foreground), FontWeight = FontWeight.SemiBold });

        TextBlock cwd = Chrome.Text(_where.Cwd, size: Chrome.SmallFontSize);
        cwd.Foreground = dim;
        cwd.MaxWidth = 320;
        TextBlock panes = Chrome.Text($"{_where.Panes} pane{(_where.Panes == 1 ? string.Empty : "s")}", size: Chrome.SmallFontSize);
        panes.Foreground = dim;

        List<TextBlock> parts = [cwd, panes];
        if (_where.Tty is { Length: > 0 } ttyName)
        {
            TextBlock tty = Chrome.Text(ttyName, size: Chrome.SmallFontSize);
            tty.Foreground = dim;
            ToolTip.SetTip(tty, $"Focused pane's terminal: /dev/{ttyName}");
            parts.Add(tty);
        }

        parts.Add(where);
        foreach (TextBlock part in parts)
        {
            _contextSegments.Children.Add(new Border
            {
                Child = part,
                Padding = new Thickness(11, 0),
                BorderBrush = UiPalette.Brush(p.Edge),
                BorderThickness = _contextSegments.Children.Count > 0 ? new Thickness(1, 0, 0, 0) : default,
            });
        }
    }
}
