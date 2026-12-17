using System.Globalization;
using System.Text;

namespace Wraithcairn;

/// <summary>
/// Text from OSC 7501/7577 shown outside the terminal grid (headers, tabs,
/// tooltips, resume prompts). Program-controlled, so invisible formatting
/// characters (bidi overrides, zero-width joiners, ...) are made visible
/// as &lt;U+XXXX&gt; and control characters are replaced.
/// </summary>
public static class ProgramStatusText
{
    public static string Sanitize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder sb = new(text.Length);
        foreach (Rune rune in text.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (category == UnicodeCategory.Control)
            {
                sb.Append('\uFFFD');
            }
            else if (category is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                sb.Append(CultureInfo.InvariantCulture, $"<U+{rune.Value:X4}>");
            }
            else
            {
                sb.Append(rune.ToString());
            }
        }

        return sb.ToString();
    }

    /// <summary>Shortens to at most <paramref name="max"/> characters with an ellipsis.</summary>
    public static string Shorten(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, Math.Max(0, max - 1)), "…");
}
