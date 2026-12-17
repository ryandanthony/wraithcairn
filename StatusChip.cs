using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace Wraithcairn;

/// <summary>
/// Tinted pill showing a status: glyph and bold label in the status color,
/// then a dimmer detail ("◐ deploy · Pushing image 40%"). Used for program
/// status in pane headers and the "↻ resumed" marker.
/// </summary>
public sealed class StatusChip : Border
{
    private readonly TextBlock _text;
    private readonly Run _glyph = new() { FontWeight = FontWeight.SemiBold };
    private readonly Run _label = new() { FontWeight = FontWeight.SemiBold };
    private readonly Run _detail = new();

    public StatusChip()
    {
        _text = Chrome.Text(size: Chrome.SmallFontSize);
        _text.Inlines!.Add(_glyph);
        _text.Inlines.Add(_label);
        _text.Inlines.Add(_detail);
        Child = _text;
        CornerRadius = Chrome.Pill;
        Padding = new Thickness(8, 2, 10, 2);
        VerticalAlignment = VerticalAlignment.Center;
        IsVisible = false;
    }

    /// <summary>Text as shown (selftests).</summary>
    public string Text => $"{_glyph.Text}{_label.Text}{_detail.Text}";

    public void Set(string glyph, string label, string detail, Color color)
    {
        UiPalette p = UiPalette.Current;
        _glyph.Text = glyph.Length == 0 ? string.Empty : glyph + " ";
        _glyph.FontWeight = Chrome.GlyphWeight(glyph, FontWeight.SemiBold);
        _label.Text = label;
        _detail.Text = detail.Length == 0 ? string.Empty : " \u00b7 " + detail;
        _glyph.Foreground = _label.Foreground = UiPalette.Brush(color);
        _detail.Foreground = UiPalette.Brush(UiPalette.Mix(p.Foreground, p.Background, 0.28));
        Background = UiPalette.Brush(p.Soft(color));
        IsVisible = true;
    }

    public void Clear()
    {
        _glyph.Text = _label.Text = _detail.Text = string.Empty;
        IsVisible = false;
    }
}
