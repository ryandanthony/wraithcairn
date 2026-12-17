using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Wraithcairn;

/// <summary>
/// Sizes of the "Soft" look, taken from design/ui-polish/prototype.html
/// (look 2) so the app and the prototype stay in step.
/// </summary>
public static class Chrome
{
    /// <summary>Corner radius of a pane card.</summary>
    public const double CardRadius = 12;

    /// <summary>Space around a pane card (half the gap between two panes, minus the splitter).</summary>
    public const double CardMargin = 3;

    /// <summary>Splitter between panes; transparent, so the gap shows the backdrop.</summary>
    public const double SplitterThickness = 4;

    /// <summary>Padding around the pane area (left/right/bottom); top is tighter.</summary>
    public static readonly Thickness PaneAreaPadding = new(7, 1, 7, 7);

    /// <summary>Pane header: inset bar inside the card.</summary>
    public const double HeaderHeight = 30;
    public const double HeaderRadius = 8;
    public static readonly Thickness HeaderMargin = new(5, 5, 5, 0);

    /// <summary>Space between the card edge and the terminal text.</summary>
    public static readonly Thickness TerminalMargin = new(7, 4, 4, 5);

    /// <summary>Rounded "pill" corners for chips and status segments.</summary>
    public static readonly CornerRadius Pill = new(11);

    public const double UiFontSize = 12.5;
    public const double SmallFontSize = 12;

    /// <summary>Ring and drop shadow of a pane card, CSS: 0 0 0 Wpx ring, 0 14px 34px -16px #000c.</summary>
    public static BoxShadows CardShadow(Color ring, double ringWidth, Color? glow = null)
    {
        BoxShadow ringShadow = new() { Spread = ringWidth, Color = ring };
        BoxShadow second = glow is { } g
            ? new BoxShadow { Blur = 26, Spread = -8, Color = UiPalette.WithAlpha(g, 0.85) }
            : new BoxShadow { OffsetY = 14, Blur = 34, Spread = -16, Color = Color.FromArgb(0xcc, 0, 0, 0) };
        return new BoxShadows(ringShadow, [second]);
    }

    /// <summary>A small shadowed rounded group (status bar segments, layout pills).</summary>
    public static BoxShadows GroupShadow(UiPalette p) => new(
        new BoxShadow { Spread = 1, Color = p.Edge },
        [new BoxShadow { OffsetY = 6, Blur = 16, Spread = -10, Color = Color.FromArgb(0xcc, 0, 0, 0) }]);

    /// <summary>
    /// Weight for a status glyph: the blocked ‖ is two strokes that merge
    /// into a block when bold at 12px, so it stays light.
    /// </summary>
    public static FontWeight GlyphWeight(string glyph, FontWeight usual = FontWeight.Bold) =>
        glyph.StartsWith('\u2016') ? FontWeight.Light : usual;

    /// <summary>Plain text block with the chrome defaults.</summary>
    public static TextBlock Text(string text = "", double size = UiFontSize, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
}
