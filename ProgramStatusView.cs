using System.Text;
using Avalonia.Media;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>Roll-up order of program status (OSC 7501): higher wins.</summary>
public enum StatusLevel
{
    None,
    Idle,
    Done,
    Working,
    Error,
    Blocked,
}

/// <summary>What a pane, layout, or workspace tab shows for its program status.</summary>
public sealed record StatusSummary(StatusLevel Level, string Glyph, string Text, string Tooltip, Color Color)
{
    public static readonly StatusSummary Empty = new(StatusLevel.None, string.Empty, string.Empty, string.Empty, Colors.Transparent);

    /// <summary>Worth showing on a tab or menu (idle is not).</summary>
    public bool IsNotable => Level > StatusLevel.Idle;
}

/// <summary>
/// Turns a pane's OSC 7501 records (parsed and kept by RoyalTerminal) into
/// what wraithcairn shows. Presentation only: the protocol says nothing about
/// it. Everything shown is program text, so it goes through
/// <see cref="ProgramStatusText.Sanitize"/>.
/// </summary>
public static class ProgramStatusView
{
    /// <summary>Spinner frames for working records (advanced by a window timer).</summary>
    public static readonly string[] SpinnerFrames = ["\u25d0", "\u25d3", "\u25d1", "\u25d2"];

    public static Color ColorOf(StatusLevel level) => level switch
    {
        StatusLevel.Blocked => Color.Parse("#f9e2af"),
        StatusLevel.Error => Color.Parse("#f38ba8"),
        StatusLevel.Working => Color.Parse("#89b4fa"),
        StatusLevel.Done => Color.Parse("#a6e3a1"),
        _ => Color.Parse("#9399b2"),
    };

    public static StatusLevel LevelOf(TerminalProgramStatusState state) => state switch
    {
        TerminalProgramStatusState.Idle => StatusLevel.Idle,
        TerminalProgramStatusState.Working => StatusLevel.Working,
        TerminalProgramStatusState.Done => StatusLevel.Done,
        TerminalProgramStatusState.Blocked => StatusLevel.Blocked,
        TerminalProgramStatusState.Error => StatusLevel.Error,
        _ => StatusLevel.None,
    };

    public static string GlyphOf(StatusLevel level, int frame = 0) => level switch
    {
        StatusLevel.Blocked => "\u23f8",
        StatusLevel.Error => "\u2717",
        StatusLevel.Working => SpinnerFrames[Math.Abs(frame) % SpinnerFrames.Length],
        StatusLevel.Done => "\u2713",
        StatusLevel.Idle => "\u00b7",
        _ => string.Empty,
    };

    public static string KindText(TerminalProgramStatusKind kind) => kind switch
    {
        TerminalProgramStatusKind.Permission => "needs approval",
        TerminalProgramStatusKind.Question => "has a question",
        TerminalProgramStatusKind.Auth => "needs login",
        _ => "waiting on you",
    };

    /// <summary>The record's app, or that of its nearest ancestor (spec: app inheritance).</summary>
    public static string? AppOf(TerminalProgramStatus record, IReadOnlyList<TerminalProgramStatus> all)
    {
        if (!string.IsNullOrEmpty(record.App))
        {
            return record.App;
        }

        string? id = record.Id;
        while (!string.IsNullOrEmpty(id))
        {
            int slash = id.LastIndexOf('/');
            id = slash < 0 ? null : id[..slash];
            TerminalProgramStatus? parent = all.FirstOrDefault(r => (r.Id ?? string.Empty) == (id ?? string.Empty));
            if (parent is not null && !string.IsNullOrEmpty(parent.App))
            {
                return parent.App;
            }
        }

        return null;
    }

    /// <summary>One line describing a record: "✓ brew · Upgraded 12 packages".</summary>
    public static string Describe(TerminalProgramStatus record, IReadOnlyList<TerminalProgramStatus> all, int frame = 0)
    {
        StatusLevel level = LevelOf(record.State);
        StringBuilder sb = new(GlyphOf(level, frame));
        string? label = !string.IsNullOrEmpty(record.Title) ? record.Title : AppOf(record, all);
        if (!string.IsNullOrEmpty(label))
        {
            sb.Append(' ').Append(ProgramStatusText.Sanitize(label));
        }

        if (level == StatusLevel.Blocked)
        {
            sb.Append(' ').Append(KindText(record.Kind));
        }
        else if (level is StatusLevel.Working or StatusLevel.Done or StatusLevel.Error or StatusLevel.Idle
                 && string.IsNullOrEmpty(label))
        {
            sb.Append(' ').Append(level.ToString().ToLowerInvariant());
        }

        if (record.Progress is byte progress && level is StatusLevel.Working or StatusLevel.Blocked)
        {
            sb.Append(' ').Append(progress).Append('%');
        }

        if (!string.IsNullOrEmpty(record.Message))
        {
            sb.Append(" \u00b7 ").Append(ProgramStatusText.Shorten(ProgramStatusText.Sanitize(record.Message), 80));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Summary of one pane. Done/error records the user already acknowledged
    /// (pressed a key in the pane after they arrived) are left out.
    /// </summary>
    public static StatusSummary Summarize(
        IReadOnlyList<TerminalProgramStatus>? records,
        IReadOnlySet<TerminalProgramStatus>? acknowledged,
        int frame = 0)
    {
        if (records is null || records.Count == 0)
        {
            return StatusSummary.Empty;
        }

        List<TerminalProgramStatus> live = records
            .Where(r => LevelOf(r.State) != StatusLevel.None)
            .Where(r => acknowledged is null || !acknowledged.Contains(r)
                || LevelOf(r.State) is not (StatusLevel.Done or StatusLevel.Error))
            .ToList();
        if (live.Count == 0)
        {
            return StatusSummary.Empty;
        }

        // Highest level wins; among equals, the root record, then the first.
        TerminalProgramStatus top = live
            .OrderByDescending(r => LevelOf(r.State))
            .ThenBy(r => string.IsNullOrEmpty(r.Id) ? 0 : 1)
            .First();
        StatusLevel level = LevelOf(top.State);
        string tooltip = string.Join('\n', live.Select(r =>
            (string.IsNullOrEmpty(r.Id) ? string.Empty : $"[{ProgramStatusText.Sanitize(r.Id)}] ") + Describe(r, records, frame)));
        string text = Describe(top, records, frame);
        if (live.Count > 1)
        {
            text += $"  (+{live.Count - 1})";
        }

        return new StatusSummary(level, GlyphOf(level, frame), text, tooltip, ColorOf(level));
    }

    /// <summary>Rolls several summaries (panes of a layout, layouts of a workspace) into one.</summary>
    public static StatusSummary RollUp(IEnumerable<(string Where, StatusSummary Summary)> parts, int frame = 0)
    {
        List<(string Where, StatusSummary Summary)> notable = parts.Where(p => p.Summary.IsNotable).ToList();
        if (notable.Count == 0)
        {
            return StatusSummary.Empty;
        }

        StatusLevel level = notable.Max(p => p.Summary.Level);
        string tooltip = string.Join('\n', notable
            .OrderByDescending(p => p.Summary.Level)
            .Select(p => $"{p.Where}: {p.Summary.Text}"));
        string text = notable.First(p => p.Summary.Level == level).Summary.Text;
        return new StatusSummary(level, GlyphOf(level, frame), text, tooltip, ColorOf(level));
    }
}
