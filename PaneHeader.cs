using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Wraithcairn;

/// <summary>
/// Inset bar at the top of each pane card (Soft look): grip, title and
/// context (folder, running command, last exit code) on the left; on the
/// right the resume marker (⟲), a "↻ resumed" chip after a restore, and the
/// program status chip (OSC 7501), with a progress line along the bottom
/// while a program reports progress.
///
/// Dragging the bar onto another pane swaps the two panes. The header only
/// detects the gesture; <see cref="MainWindow"/> hit-tests and swaps.
/// Click focuses the pane, double-click toggles zoom, right-click shows the
/// pane context menu (inherited from the pane card).
/// </summary>
public sealed class PaneHeader : Border
{
    /// <summary>Pixels the pointer must travel before a press becomes a drag.</summary>
    private const double DragThreshold = 6;

    /// <summary>How long the "↻ resumed" chip stays (it fades over the last part).</summary>
    private static readonly TimeSpan ResumedChipTime = TimeSpan.FromSeconds(10);

    private const string DefaultTip = "Drag onto another pane to swap. Double-click to zoom.";

    private readonly TextBlock _text;
    private readonly Run _grip = new("\u283f  ");
    private readonly Run _voice = new() { FontWeight = FontWeight.SemiBold };
    private readonly Run _title = new() { FontWeight = FontWeight.SemiBold };
    private readonly Run _context = new();
    private readonly TextBlock _resumeIcon;
    private readonly StatusChip _resumedChip = new();
    private readonly StatusChip _statusChip = new();
    private readonly DockPanel _chips;
    private readonly Border _progress;
    private DispatcherTimer? _resumedTimer;
    private byte? _progressValue;
    private bool _active;

    private Point? _pressPoint;
    private bool _dragging;

    /// <summary>Raised on a plain click (no drag).</summary>
    public event Action? Clicked;

    /// <summary>Raised on double-click.</summary>
    public event Action? DoubleClicked;

    /// <summary>Raised once when a press turns into a drag.</summary>
    public event Action? DragStarted;

    /// <summary>Raised while dragging; position is relative to the window.</summary>
    public event Action<Point>? DragMoved;

    /// <summary>Raised when the drag ends; position is null when cancelled.</summary>
    public event Action<Point?>? DragEnded;

    public PaneHeader()
    {
        _text = Chrome.Text();
        _text.Inlines!.Add(_grip);
        _text.Inlines.Add(_voice);
        _text.Inlines.Add(_title);
        _text.Inlines.Add(_context);

        _resumeIcon = Chrome.Text("\u27f2", size: 13);
        _resumeIcon.Margin = new Thickness(0, 0, 6, 0);
        _resumeIcon.IsVisible = false;
        _resumedChip.Margin = new Thickness(0, 0, 6, 0);
        _resumedChip.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(1.5) }];
        DockPanel.SetDock(_resumeIcon, Dock.Left);
        DockPanel.SetDock(_resumedChip, Dock.Left);
        _chips = new DockPanel { LastChildFill = true, Margin = new Thickness(8, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        _chips.Children.Add(_resumeIcon);
        _chips.Children.Add(_resumedChip);
        _chips.Children.Add(_statusChip);
        Grid.SetColumn(_chips, 1);

        _progress = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false,
            Transitions = [new DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(350) }],
        };
        Grid.SetColumnSpan(_progress, 2);

        Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(_text);
        grid.Children.Add(_chips);
        grid.Children.Add(_progress);

        Child = grid;
        Height = Chrome.HeaderHeight;
        Margin = Chrome.HeaderMargin;
        Padding = new Thickness(8, 0);
        CornerRadius = new CornerRadius(Chrome.HeaderRadius);
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, DefaultTip);
        ApplyPalette();

        // Chips get at most ~60% of the bar; the title keeps the rest.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
            {
                _chips.MaxWidth = Math.Max(0, (Bounds.Width - Padding.Left - Padding.Right) * 0.62);
                LayoutProgress();
            }
        };
    }

    /// <summary>Recolors from <see cref="UiPalette.Current"/> (live theme switch).</summary>
    public void ApplyPalette()
    {
        UiPalette p = UiPalette.Current;
        Background = UiPalette.Brush(p.Hover);
        IBrush dim = UiPalette.Brush(p.Dim);
        _grip.Foreground = UiPalette.Brush(UiPalette.Mix(p.Dim, p.Hover, 0.45));
        _title.Foreground = UiPalette.Brush(p.Foreground);
        _context.Foreground = dim;
        _voice.Foreground = UiPalette.Brush(p.Error);
        _resumeIcon.Foreground = dim;
        _progress.Background = UiPalette.Brush(p.Accent);
        if (_resumedChip.IsVisible)
        {
            _resumedChip.Set(string.Empty, "\u21bb resumed", string.Empty, p.Ok);
        }
    }

    public string TitleText => _title.Text ?? string.Empty;

    public string ContextText => _context.Text ?? string.Empty;

    /// <summary>Full single-line text, as shown (selftests).</summary>
    public string DisplayText => $"{VoiceText}{TitleText}{ContextText}{(StatusText.Length > 0 ? "   " + StatusText : string.Empty)}";

    /// <summary>Program status (OSC 7501) shown in the chip, empty when none.</summary>
    public string StatusText => _statusChip.IsVisible ? _statusChip.Text : string.Empty;

    /// <summary>Level of the shown program status.</summary>
    public StatusLevel StatusLevel { get; private set; }

    /// <summary>True while the ⟲ marker shows (the pane's program resumes after a restart).</summary>
    public bool ShowsResumable => _resumeIcon.IsVisible;

    /// <summary>True while the "↻ resumed" chip shows.</summary>
    public bool ShowsResumed => _resumedChip.IsVisible;

    /// <summary>
    /// Shows a pane's program status (OSC 7501) as a chip on the right, with
    /// a progress line while working, and every record in the tooltip.
    /// </summary>
    public void SetStatus(StatusSummary summary)
    {
        StatusLevel = summary.Level;
        if (summary.IsNotable)
        {
            _statusChip.Set(summary.Glyph, summary.Label, summary.Detail, summary.Color);
            ToolTip.SetTip(_statusChip, summary.Tooltip);
        }
        else
        {
            _statusChip.Clear();
        }

        _progressValue = summary.Progress;
        LayoutProgress();
        ToolTip.SetTip(this, summary.Level == StatusLevel.None ? DefaultTip : $"{summary.Tooltip}\n\n{DefaultTip}");
    }

    private void LayoutProgress()
    {
        _progress.IsVisible = _progressValue is not null;
        if (_progressValue is byte value)
        {
            _progress.Width = Math.Max(0, Bounds.Width - Padding.Left - Padding.Right + 16) * value / 100.0;
            _progress.Margin = new Thickness(-8, 0, 0, 0);
        }
    }

    /// <summary>Shows ⟲ when the pane's program will be resumed after a restart; the tooltip names it.</summary>
    public void SetResumable(string? command)
    {
        _resumeIcon.IsVisible = command is not null;
        ToolTip.SetTip(_resumeIcon, command is null ? null : $"Resumes after a restart:\n{command}");
    }

    /// <summary>Shows "↻ resumed" for a few seconds after the program came back.</summary>
    public void ShowResumed()
    {
        _resumedTimer?.Stop();
        _resumedChip.Opacity = 1;
        _resumedChip.Set(string.Empty, "\u21bb resumed", string.Empty, UiPalette.Current.Ok);
        DateTime started = DateTime.UtcNow;
        _resumedTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _resumedTimer.Tick += (_, _) =>
        {
            TimeSpan age = DateTime.UtcNow - started;
            if (age >= ResumedChipTime)
            {
                _resumedTimer?.Stop();
                _resumedChip.Clear();
            }
            else if (age >= ResumedChipTime - TimeSpan.FromSeconds(1.5))
            {
                _resumedChip.Opacity = 0; // fades via the opacity transition
            }
        };
        _resumedTimer.Start();
    }

    /// <summary>Voice input indicator, empty when not listening.</summary>
    public string VoiceText => _voice.Text ?? string.Empty;

    /// <summary>
    /// Shows the voice input indicator before the title (null hides it):
    /// a mic plus state, e.g. "listening" or the phrase being heard.
    /// </summary>
    public void SetVoice(string? text)
    {
        _voice.Text = text is null ? string.Empty : $"\U0001F3A4 {text}   ";
        if (text is not null && Environment.GetEnvironmentVariable("WRAITHCAIRN_TRACE") == "1"
            && _voice.Foreground is ISolidColorBrush brush)
        {
            // scripts/e2e-voice.sh looks for this color on screen.
            Console.WriteLine($"TRACE voice indicator color=#{brush.Color.R:x2}{brush.Color.G:x2}{brush.Color.B:x2}");
        }
    }

    public bool IsDragging => _dragging;

    public void SetContent(string title, string context)
    {
        _title.Text = title;
        _context.Text = string.IsNullOrEmpty(context) ? string.Empty : "   " + context;
    }

    /// <summary>Whether this is the focused pane of several (the card ring shows it).</summary>
    public void SetActive(bool active) => _active = active;

    public bool IsActive => _active;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            _pressPoint = null;
            DoubleClicked?.Invoke();
            e.Handled = true;
            return;
        }

        _pressPoint = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressPoint is not Point start)
        {
            return;
        }

        if (!_dragging)
        {
            Vector delta = e.GetPosition(this) - start;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
            {
                return;
            }

            _dragging = true;
            Cursor = new Cursor(StandardCursorType.DragMove);
            Opacity = 0.6;
            DragStarted?.Invoke();
        }

        if (TopLevel.GetTopLevel(this) is { } top)
        {
            DragMoved?.Invoke(e.GetPosition(top));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressPoint is null)
        {
            return;
        }

        bool wasDragging = _dragging;
        Point? at = TopLevel.GetTopLevel(this) is { } top ? e.GetPosition(top) : null;
        Reset();
        e.Pointer.Capture(null);

        if (wasDragging)
        {
            DragEnded?.Invoke(at);
        }
        else
        {
            Clicked?.Invoke();
        }

        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragging)
        {
            Reset();
            DragEnded?.Invoke(null);
        }

        _pressPoint = null;
    }

    /// <summary>Aborts an in-progress drag (e.g. Escape).</summary>
    public void CancelDrag()
    {
        if (_dragging)
        {
            Reset();
            DragEnded?.Invoke(null);
        }
    }

    private void Reset()
    {
        _pressPoint = null;
        _dragging = false;
        Opacity = 1;
        Cursor = new Cursor(StandardCursorType.Hand);
    }
}
