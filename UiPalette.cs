using Avalonia.Media;
using RoyalTerminal.Terminal.Theming;

namespace Wraithcairn;

/// <summary>
/// Colors for wraithcairn's own chrome (pane cards and headers, status chips,
/// workspace strip, status bar, banners), derived from the terminal theme so
/// the UI matches it and stays readable on light themes. Accent, warn, error
/// and ok come from the theme's ANSI blue, yellow, red and green, nudged toward
/// the foreground when they would be too faint on the background.
///
/// Same rules as the prototype in design/ui-polish/prototype.html (palette()).
/// </summary>
public sealed record UiPalette(
    Color Background,
    Color Foreground,
    Color Dim,
    Color Edge,
    Color Strip,
    Color Hover,
    Color Active,
    Color Menu,
    Color Deep,
    Color Accent,
    Color Warn,
    Color Error,
    Color Ok,
    bool IsLight)
{
    /// <summary>Minimum contrast of status colors against the background (WCAG large text).</summary>
    private const double MinContrast = 3.0;

    private static readonly Color DefaultBackground = Color.Parse("#1e1e2e");
    private static readonly Color DefaultForeground = Color.Parse("#cdd6f4");

    /// <summary>Palette of the theme currently painted (updated on every theme change).</summary>
    public static UiPalette Current { get; set; } = From(null);

    public static UiPalette From(TerminalTheme? theme)
    {
        Color bg = theme is null ? DefaultBackground : Opaque(theme.DefaultBackground);
        Color fg = theme is null ? DefaultForeground : Opaque(theme.DefaultForeground);
        Color Ansi(int index, string fallback) => theme is null ? Color.Parse(fallback) : Opaque(theme.Palette[index]);

        bool light = Luminance(bg) >= 0.5;
        Color shade = light ? Colors.Black : Colors.White;
        Color accent = Readable(Ansi(4, "#89b4fa"), bg, fg);
        return new UiPalette(
            Background: bg,
            Foreground: fg,
            Dim: Mix(fg, bg, 0.45),
            Edge: Mix(bg, shade, light ? 0.13 : 0.11),
            Strip: Mix(bg, shade, light ? 0.035 : 0.03),
            Hover: Mix(bg, shade, light ? 0.06 : 0.07),
            Active: Mix(bg, accent, light ? 0.14 : 0.24),
            Menu: Mix(bg, Colors.Black, light ? 0.03 : 0.18),
            Deep: Mix(bg, Colors.Black, light ? 0.06 : 0.32),
            Accent: accent,
            Warn: Readable(Ansi(3, "#f9e2af"), bg, fg),
            Error: Readable(Ansi(1, "#f38ba8"), bg, fg),
            Ok: Readable(Ansi(2, "#a6e3a1"), bg, fg),
            IsLight: light);
    }

    /// <summary>Color of a status level (chips, badges, rings, status bar).</summary>
    public Color Of(StatusLevel level) => level switch
    {
        StatusLevel.Blocked => Warn,
        StatusLevel.Error => Error,
        StatusLevel.Working => Accent,
        StatusLevel.Done => Ok,
        _ => Dim,
    };

    /// <summary>Soft fill behind a chip or banner of this color.</summary>
    public Color Soft(Color color) => Mix(Background, color, IsLight ? 0.13 : 0.2);

    public static IBrush Brush(Color color) => new SolidColorBrush(color);

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + ((b.R - a.R) * t)),
        (byte)Math.Round(a.G + ((b.G - a.G) * t)),
        (byte)Math.Round(a.B + ((b.B - a.B) * t)));

    public static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B);

    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Relative luminance (sRGB, WCAG).</summary>
    public static double Luminance(Color c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Lin(c.R)) + (0.7152 * Lin(c.G)) + (0.0722 * Lin(c.B));
    }

    /// <summary>Moves a color toward the foreground until it reads on the background.</summary>
    private static Color Readable(Color color, Color background, Color foreground)
    {
        Color c = color;
        for (int step = 1; step <= 10 && Contrast(c, background) < MinContrast; step++)
        {
            c = Mix(color, foreground, step * 0.1);
        }

        return c;
    }

    private static Color Opaque(uint argb) => Color.FromUInt32(0xFF000000 | (argb & 0xFFFFFF));
}
