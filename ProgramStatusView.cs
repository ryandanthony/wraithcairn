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
/// <param name="Label">Bold part of a status chip: the program, plus "needs approval" etc. when blocked.</param>
/// <param name="Detail">Rest of the chip: message, progress, "+N" more records.</param>
/// <param name="Progress">0..100 while working with a known progress, else null.</param>
public sealed record StatusSummary(
    StatusLevel Level,
    string Glyph,
    string Text,
    string Tooltip,
    Color Color,
    string Label = "",
    string Detail = "",
    byte? Progress = null)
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

    /// <summary>Theme-derived color of a level (see <see cref="UiPalette"/>).</summary>
    public static Color ColorOf(StatusLevel level) => UiPalette.Current.Of(level);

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
        StatusLevel.Blocked => "\u2016", // ‖ (U+23F8 ⏸ renders as a color emoji in many fonts)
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

    /// <summary>
    /// A record split for display: the bold label ("brew", "terraform needs
    /// approval", "working" when nameless) and the detail ("40% · Upgrading").
    /// </summary>
    public static (string Label, string Detail) Parts(TerminalProgramStatus record, IReadOnlyList<TerminalProgramStatus> all)
    {
        StatusLevel level = LevelOf(record.State);
        string? name = !string.IsNullOrEmpty(record.Title) ? record.Title : AppOf(record, all);
        string label = string.IsNullOrEmpty(name)
            ? level == StatusLevel.Blocked ? KindText(record.Kind) : level.ToString().ToLowerInvariant()
            : ProgramStatusText.Sanitize(name) + (level == StatusLevel.Blocked ? " " + KindText(record.Kind) : string.Empty);

        // "Pushing image 40%": message first, progress after it.
        List<string> detail = [];
        if (!string.IsNullOrEmpty(record.Message))
        {
            detail.Add(ProgramStatusText.Shorten(ProgramStatusText.Sanitize(record.Message), 80));
        }

        if (record.Progress is byte progress && level is StatusLevel.Working or StatusLevel.Blocked)
        {
            detail.Add($"{progress}%");
        }

        return (label, string.Join(' ', detail));
    }

    /// <summary>One line describing a record: "✓ brew · Upgraded 12 packages".</summary>
    public static string Describe(TerminalProgramStatus record, IReadOnlyList<TerminalProgramStatus> all, int frame = 0)
    {
        (string label, string detail) = Parts(record, all);
        string glyph = GlyphOf(LevelOf(record.State), frame);
        return detail.Length == 0 ? $"{glyph} {label}" : $"{glyph} {label} \u00b7 {detail}";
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
        (string label, string detail) = Parts(top, records);
        if (live.Count > 1)
        {
            string more = $"+{live.Count - 1}";
            text += $"  ({more})";
            detail = detail.Length == 0 ? more : $"{detail}  {more}";
        }

        byte? progress = level == StatusLevel.Working ? top.Progress : null;
        return new StatusSummary(level, GlyphOf(level, frame), text, tooltip, ColorOf(level), label, detail, progress);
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
