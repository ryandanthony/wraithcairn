using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Wraithcairn;

/// <summary>How a pane card is outlined.</summary>
public enum PaneRing
{
    /// <summary>Hairline edge.</summary>
    None,

    /// <summary>Focused pane (when there are several).</summary>
    Focus,

    /// <summary>A program in the pane is blocked on you.</summary>
    Warn,

    /// <summary>A program in the pane failed (until you press a key in it).</summary>
    Error,

    /// <summary>Drop target while dragging a pane header.</summary>
    Drop,
}

/// <summary>
/// One pane as a rounded card (Soft look): a ring and drop shadow drawn
/// outside, and the content clipped to the rounded corners inside. The ring
/// is a box shadow, so changing it never resizes the terminal.
/// </summary>
public sealed class PaneCard : Border
{
    private static readonly Color DropColor = Color.Parse("#f9a825");

    private static readonly TimeSpan FlashTime = TimeSpan.FromMilliseconds(900);

    private readonly Border _clip;
    private DateTime _flashUntil;

    public PaneCard(Control content)
    {
        _clip = new Border
        {
            CornerRadius = new CornerRadius(Chrome.CardRadius),
            ClipToBounds = true,
            Child = content,
        };
        Child = _clip;
        CornerRadius = new CornerRadius(Chrome.CardRadius);
        Margin = new Thickness(Chrome.CardMargin);
        ApplyPalette(UiPalette.Current);
    }

    /// <summary>The card's content (header, bars, terminal).</summary>
    public Control? Body => _clip.Child;

    public PaneRing Ring { get; private set; }

    public void SetRing(PaneRing ring)
    {
        Ring = ring;
        Paint();
    }

    /// <summary>Briefly rings the card (after jumping to it from elsewhere).</summary>
    public void Flash()
    {
        _flashUntil = DateTime.UtcNow + FlashTime;
        Paint();
        DispatcherTimer.RunOnce(Paint, FlashTime);
    }

    public void ApplyPalette(UiPalette palette)
    {
        _clip.Background = UiPalette.Brush(palette.Background);
        Paint();
    }

    private void Paint()
    {
        UiPalette p = UiPalette.Current;
        if (DateTime.UtcNow < _flashUntil)
        {
            BoxShadow = Chrome.CardShadow(p.Accent, 3, glow: p.Accent);
            return;
        }

        BoxShadow = Ring switch
        {
            PaneRing.Focus => Chrome.CardShadow(p.Accent, 2),
            PaneRing.Warn => Chrome.CardShadow(p.Warn, 2, glow: p.Warn),
            PaneRing.Error => Chrome.CardShadow(p.Error, 2, glow: p.Error),
            PaneRing.Drop => Chrome.CardShadow(DropColor, 2, glow: DropColor),
            _ => Chrome.CardShadow(p.Edge, 1),
        };
    }
}
