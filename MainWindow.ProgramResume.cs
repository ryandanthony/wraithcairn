using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using RoyalTerminal.Avalonia.Controls;
using RoyalTerminal.Avalonia.Rendering;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>
/// Program Resume Protocol (OSC 7577), the window side:
///
///   - every pane session gets a fresh OSC7577_TOKEN (not when running as
///     root or with resumePrograms "off"),
///   - reports arrive through libghostty's unknown-sequence callback, are
///     verified (<see cref="ProgramResume.Parse"/>) and the owner checked,
///   - records live per workspace file (<see cref="ResumeStore"/>), saved on
///     every change; owners that exit drop their records (after a short grace
///     so a program dying just before we quit still comes back); closing a
///     pane, layout or workspace tab on purpose discards them,
///   - on restore each pane resumes at most one record: as the first process
///     again, or typed at the shell's first prompt (bash, zsh, fish) from a
///     private one-shot argument file.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<TerminalControl, string> _resumeTokens = [];

    /// <summary>Programs the user said not to resume ("Don't Resume"), by pane: their reports are ignored.</summary>
    private readonly Dictionary<TerminalControl, HashSet<int>> _resumeOptOut = [];
    private readonly Dictionary<TerminalControl, Dictionary<int, long>> _resumeLastTime = [];
    private DispatcherTimer? _resumeWatch;

    /// <summary>Workspace being loaded (restore), so new panes can find their records.</summary>
    private Workspace? _loadingWorkspace;

    private static bool ResumeOffered => !ProgramResume.IsElevated && Config.ResolvedResumeMode != ResumeMode.Off;

    private static bool TraceResume => Environment.GetEnvironmentVariable("WRAITHCAIRN_TRACE") == "1";

    /// <summary>Records of a workspace, loaded on first use.</summary>
    private static Dictionary<string, List<ResumeRecord>> ResumeRecordsOf(Workspace ws) =>
        ws.Resume ??= ResumeStore.Load(ws.Path);

    // ----- token + capture ------------------------------------------------------

    /// <summary>A VT processor factory that hands OSC 7577 reports of this pane to <see cref="OnResumeReport"/>.</summary>
    private IVtProcessorFactory CreateVtProcessorFactory(Func<TerminalControl?> pane) =>
        new ResumeCapturingVtProcessorFactory(
            new DefaultVtProcessorFactory([new GhosttyVtProcessorProvider()]),
            (body, receivedAt) => Dispatcher.UIThread.Post(() =>
            {
                if (pane() is { } terminal)
                {
                    OnResumeReport(terminal, body, receivedAt);
                }
            }));

    /// <summary>Sets a fresh token in a new pane session's environment (and drops any inherited one).</summary>
    private void AddResumeToken(TerminalControl terminal, Dictionary<string, string> environment)
    {
        _resumeLastTime.Remove(terminal);
        if (!ResumeOffered)
        {
            _resumeTokens.Remove(terminal);
            return; // (an inherited token was removed from our environment at startup)
        }

        string token = ProgramResume.NewToken();
        _resumeTokens[terminal] = token;
        environment[ProgramResume.TokenVariable] = token;
    }

    // ----- reports -----------------------------------------------------------------

    private void OnResumeReport(TerminalControl terminal, string body, long receivedAt)
    {
        if (!ResumeOffered || !_resumeTokens.TryGetValue(terminal, out string? token)
            || FindTab(terminal) is not { } tab || !tab.Nodes.TryGetValue(terminal, out TerminalPaneNode? node))
        {
            return;
        }

        Dictionary<int, long> lastTimes = _resumeLastTime.TryGetValue(terminal, out Dictionary<int, long>? lt)
            ? lt
            : _resumeLastTime[terminal] = [];
        ProgramResume.Result result = ProgramResume.Parse(body, token, receivedAt,
            pid => lastTimes.TryGetValue(pid, out long t) ? t : null);

        int? rootPid = terminal.Pty?.ChildPid;
        if (result is { Outcome: ProgramResume.Outcome.Accepted, Report: { } report }
            && !ProgramResume.ValidateOwner(report.Pid, rootPid, out string why))
        {
            result = result with { Outcome = ProgramResume.Outcome.Rejected, Reason = why };
        }

        if (TraceResume)
        {
            Console.WriteLine($"TRACE resume pane={node.Id} outcome={result.Outcome} owner={result.OwnerPid} reason={result.Reason}");
        }

        Dictionary<string, List<ResumeRecord>> records = ResumeRecordsOf(tab.Workspace);
        List<ResumeRecord> list = records.TryGetValue(node.Id, out List<ResumeRecord>? l) ? l : [];
        bool changed = false;
        switch (result.Outcome)
        {
            case ProgramResume.Outcome.Ignored:
                return;

            case ProgramResume.Outcome.Rejected:
                if (result.OwnerPid is int owner)
                {
                    changed = list.RemoveAll(r => r.Pid == owner) > 0;
                }

                break;

            case ProgramResume.Outcome.Accepted when result.Report is { } accepted
                && _resumeOptOut.TryGetValue(terminal, out HashSet<int>? optedOut) && optedOut.Contains(accepted.Pid):
                lastTimes[accepted.Pid] = accepted.Time;
                return;

            case ProgramResume.Outcome.Accepted when result.Report is { } accepted:
                lastTimes[accepted.Pid] = accepted.Time;
                changed = list.RemoveAll(r => r.Pid == accepted.Pid) > 0;
                if (accepted.Clear)
                {
                    break;
                }

                // A resumed program reporting again takes over its pending record.
                list.RemoveAll(r => r.Pid == 0);

                string? cwd = accepted.Cwd ?? ProgramResume.ProcessCwd(accepted.Pid);
                ResumeRecord record = new()
                {
                    Argv = [.. accepted.Argv!],
                    Cwd = cwd,
                    CwdRequired = accepted.Cwd is not null,
                    Pid = accepted.Pid,
                    PidStart = ProgramResume.StartTime(accepted.Pid),
                    Time = accepted.Time,
                    User = ProgramResume.CurrentUser,
                    FirstProcess = rootPid is int root && root == accepted.Pid,
                };

                // Prefer ancestors: remember who sits below whom while both run.
                foreach (ResumeRecord other in list)
                {
                    if (ProgramResume.IsSelfOrDescendant(accepted.Pid, other.Pid))
                    {
                        record.HasAncestorRecord = true;
                    }
                    else if (ProgramResume.IsSelfOrDescendant(other.Pid, accepted.Pid))
                    {
                        other.HasAncestorRecord = true;
                    }
                }

                list.Add(record);
                if (list.Count > 16)
                {
                    list.RemoveAt(0);
                }

                changed = true;
                break;
        }

        if (!changed)
        {
            return;
        }

        if (list.Count == 0)
        {
            records.Remove(node.Id);
        }
        else
        {
            records[node.Id] = list;
        }

        SaveResume(tab.Workspace);
        EnsureResumeWatch();
    }

    // ----- lifetime ------------------------------------------------------------------

    private void EnsureResumeWatch()
    {
        if (_resumeWatch is not null)
        {
            return;
        }

        _resumeWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _resumeWatch.Tick += (_, _) => ResumeWatchTick();
        _resumeWatch.Start();
    }

    /// <summary>
    /// Once a second: adopt the process a resume started, and drop records
    /// whose owner exited (or whose pid now belongs to another process),
    /// 2 seconds after it was first seen gone.
    /// </summary>
    private void ResumeWatchTick()
    {
        if (_shuttingDown)
        {
            return;
        }

        bool any = false;
        foreach (Workspace ws in _workspaces)
        {
            if (ws.Resume is not { Count: > 0 } records)
            {
                continue;
            }

            bool changed = false;
            foreach (Tab layout in ws.Layouts)
            {
                foreach ((TerminalControl terminal, TerminalPaneNode node) in layout.Nodes)
                {
                    if (!records.TryGetValue(node.Id, out List<ResumeRecord>? list))
                    {
                        continue;
                    }

                    any = true;
                    foreach (ResumeRecord record in list.ToArray())
                    {
                        if (record.Pid == 0)
                        {
                            if (terminal.Pty?.ChildPid is int root
                                && ProgramResume.FindDescendantRunning(root, record.Argv) is int found)
                            {
                                record.Pid = found;
                                record.PidStart = ProgramResume.StartTime(found);
                                record.Attempted = false;
                                changed = true;
                            }

                            continue;
                        }

                        DateTime? start = ProgramResume.StartTime(record.Pid);
                        bool alive = start is not null
                            && (record.PidStart is null || Math.Abs((start.Value - record.PidStart.Value).TotalSeconds) < 1);
                        if (alive)
                        {
                            record.OwnerGoneAt = null;
                        }
                        else if (record.OwnerGoneAt is null)
                        {
                            record.OwnerGoneAt = DateTime.UtcNow;
                        }
                        else if (DateTime.UtcNow - record.OwnerGoneAt.Value > TimeSpan.FromSeconds(2))
                        {
                            list.Remove(record);
                            changed = true;
                        }
                    }

                    if (list.Count == 0)
                    {
                        records.Remove(node.Id);
                    }
                }
            }

            if (changed)
            {
                SaveResume(ws);
            }
        }

        if (!any && _resumeWatch is not null)
        {
            _resumeWatch.Stop();
            _resumeWatch = null;
        }
    }

    /// <summary>Shell integration: a pending resumed command that ran and finished is over.</summary>
    private void OnResumeShellEvent(TerminalControl terminal, TerminalShellIntegrationEventKind kind)
    {
        if (FindTab(terminal) is not { } tab || !tab.Nodes.TryGetValue(terminal, out TerminalPaneNode? node)
            || tab.Workspace.Resume is not { } records || !records.TryGetValue(node.Id, out List<ResumeRecord>? list))
        {
            return;
        }

        foreach (ResumeRecord pending in list.Where(r => r.Pid == 0).ToArray())
        {
            if (kind == TerminalShellIntegrationEventKind.OutputStarted)
            {
                pending.SawRunning = true;
            }
            else if (kind == TerminalShellIntegrationEventKind.CommandFinished && pending.SawRunning)
            {
                list.Remove(pending);
                if (list.Count == 0)
                {
                    records.Remove(node.Id);
                }

                SaveResume(tab.Workspace);
            }
        }
    }

    /// <summary>The user closed this pane on purpose: its records go.</summary>
    private void ForgetResume(TerminalControl terminal)
    {
        _resumeTokens.Remove(terminal);
        _resumeLastTime.Remove(terminal);
        _resumeOptOut.Remove(terminal);
        if (_resumeAsks.Remove(terminal))
        {
            UpdateResumeBand();
        }
        if (_shuttingDown || FindTab(terminal) is not { } tab || !tab.Nodes.TryGetValue(terminal, out TerminalPaneNode? node))
        {
            return;
        }

        Dictionary<string, List<ResumeRecord>> records = ResumeRecordsOf(tab.Workspace);
        if (records.Remove(node.Id))
        {
            SaveResume(tab.Workspace);
        }
    }

    // ----- restore ---------------------------------------------------------------------

    /// <summary>Moves a pane's records when restore gives it a new id (clash with another open file).</summary>
    private static void RekeyResumeRecords(Workspace ws, string oldId, string newId)
    {
        if (oldId != newId && ResumeRecordsOf(ws).Remove(oldId, out List<ResumeRecord>? list))
        {
            ResumeRecordsOf(ws)[newId] = list;
        }
    }

    /// <summary>
    /// The record a restored pane resumes, or null. Drops records that must
    /// not run: another user, a failed earlier attempt, a cwd that is gone.
    /// Prefers a record without an ancestor record, then the newest.
    /// </summary>
    private ResumeRecord? ChooseResume(string paneId)
    {
        if (TraceResume)
        {
            Console.WriteLine($"TRACE resume choose pane={paneId} loading={_loadingWorkspace?.Path} offered={ResumeOffered} records={(_loadingWorkspace is { } lw ? string.Join(',', ResumeRecordsOf(lw).Keys) : "-")}");
        }

        if (_loadingWorkspace is not { } ws || !ResumeOffered
            || !ResumeRecordsOf(ws).TryGetValue(paneId, out List<ResumeRecord>? list))
        {
            return null;
        }

        string user = ProgramResume.CurrentUser;
        list.RemoveAll(r => r.User != user || r.Attempted || r.Argv.Count == 0
            || (r.CwdRequired && !Directory.Exists(r.Cwd)));
        ResumeRecord? chosen = list.Where(r => !r.HasAncestorRecord).MaxBy(r => r.Time)
            ?? list.MaxBy(r => r.Time);

        // The others belonged to processes that are gone; one foreground job per pane.
        list.RemoveAll(r => !ReferenceEquals(r, chosen));
        if (list.Count == 0)
        {
            ResumeRecordsOf(ws).Remove(paneId);
        }

        SaveResume(ws);
        return chosen;
    }

    /// <summary>
    /// Restore hook for a new pane: with "always" returns the record to pass
    /// to <see cref="StartSessionAsync"/>; with "ask" shows a bar in the pane
    /// and returns null.
    /// </summary>
    private ResumeRecord? ResumeForRestoredPane(TerminalControl terminal, string paneId)
    {
        if (ChooseResume(paneId) is not { } record)
        {
            return null;
        }

        if (Config.ResolvedResumeMode == ResumeMode.Ask)
        {
            Workspace ws = _loadingWorkspace!;
            Dispatcher.UIThread.Post(() => ShowResumeBar(terminal, ws, paneId, record));
            return null;
        }

        return record;
    }

    /// <summary>Marks a record as being resumed (crash or failure from here = not tried again).</summary>
    private void MarkResumeStarted(TerminalControl terminal, ResumeRecord record)
    {
        if ((FindTab(terminal)?.Workspace ?? _loadingWorkspace) is not { } ws)
        {
            return;
        }

        if (record.FirstProcess && terminal.Pty?.ChildPid is int root and > 0)
        {
            record.Pid = root;
            record.PidStart = ProgramResume.StartTime(root);
            record.Attempted = false;
        }
        else
        {
            record.Pid = 0;
            record.PidStart = null;
            record.Attempted = true;
            record.SawRunning = false;
        }

        record.OwnerGoneAt = null;
        SaveResume(ws);
        EnsureResumeWatch();
        if (_panes.TryGetValue(terminal, out PaneInfo? info))
        {
            info.Header.ShowResumed();
        }
    }

    /// <summary>Types the resume line into a fresh shell, or returns false for an unsupported shell.</summary>
    private bool TypeResumeLine(TerminalControl terminal, ResumeRecord record)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        string file = ProgramResume.WriteArgsFile(record.Argv);
        if (ProgramResume.ShellLine(_shell.ShellName, file) is not { } line)
        {
            File.Delete(file);
            return false;
        }

        terminal.SendInput(line + "\r");
        return true;
    }

    // ----- ask mode ----------------------------------------------------------------------

    /// <summary>A restored pane asking "Resume …?" (resumePrograms "ask").</summary>
    private sealed record ResumeAsk(Workspace Workspace, string PaneId, ResumeRecord Record, Control Bar);

    private readonly Dictionary<TerminalControl, ResumeAsk> _resumeAsks = [];
    private Border? _resumeBand;
    private PixelPoint _lastTracedResume;

    /// <summary>
    /// "⟲ Resume `nvim -S …` in ~/code   [Resume] [Skip]" inset under the
    /// pane header (prototype: <c>.ask</c>). With two or more asking, a band
    /// above the panes offers Resume all / Skip all.
    /// </summary>
    private void ShowResumeBar(TerminalControl terminal, Workspace ws, string paneId, ResumeRecord record)
    {
        if (!_panes.TryGetValue(terminal, out PaneInfo? info) || info.Frame.Body is not DockPanel body)
        {
            return;
        }

        UiPalette p = UiPalette.Current;
        string command = ProgramResume.Display(record.Argv);

        TextBlock icon = Chrome.Text("\u27f2", size: 14);
        icon.Foreground = UiPalette.Brush(p.Accent);
        TextBlock label = Chrome.Text("Resume");
        label.Foreground = UiPalette.Brush(p.Foreground);
        TextBlock code = Chrome.Text(ProgramStatusText.Shorten(command, 120), size: 11.5);
        code.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(terminal.FontFamilyName)
            ? "monospace"
            : $"{terminal.FontFamilyName}, monospace");
        code.Foreground = UiPalette.Brush(p.Foreground);
        Border codeBox = new()
        {
            Child = code,
            Background = UiPalette.Brush(p.Hover),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2),
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 40,
        };
        ToolTip.SetTip(codeBox, command);
        TextBlock where = Chrome.Text(record.Cwd is { } cwd ? $"in {TildePath(cwd)}" : string.Empty);
        where.Foreground = UiPalette.Brush(p.Dim);

        PillButton resume = new("Resume", primary: true) { Margin = new Thickness(8, 0, 0, 0) };
        PillButton skip = new("Skip") { Margin = new Thickness(6, 0, 0, 0) };

        // Text shrinks (ellipsis) before the buttons do.
        ShrinkRow left = new() { Spacing = 8 };
        ShrinkRow.SetShrinks(codeBox, true);
        ShrinkRow.SetShrinks(where, true);
        left.Children.Add(icon);
        left.Children.Add(label);
        left.Children.Add(codeBox);
        left.Children.Add(where);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(resume);
        buttons.Children.Add(skip);
        DockPanel row = new();
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(left);

        Border frame = new()
        {
            Child = row,
            Background = UiPalette.Brush(p.Soft(p.Accent)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5),
            Margin = new Thickness(6, 6, 6, 0),
            ClipToBounds = true,
        };
        DockPanel.SetDock(frame, Dock.Top);
        body.Children.Insert(Math.Min(1, body.Children.Count), frame);
        info.ResumeBar = frame;
        _resumeAsks[terminal] = new ResumeAsk(ws, paneId, record, frame);

        if (TraceResume)
        {
            // For scripts/test-program-resume.sh: where to click Resume, in screen pixels.
            resume.LayoutUpdated += (_, _) =>
            {
                if (resume.IsEffectivelyVisible && resume.Bounds.Width > 0
                    && resume.PointToScreen(new Point(resume.Bounds.Width / 2, resume.Bounds.Height / 2)) is var at
                    && at != _lastTracedResume)
                {
                    _lastTracedResume = at;
                    Console.WriteLine($"TRACE resume_bar button={at.X},{at.Y}");
                }
            };
        }

        resume.Click += (_, _) => _ = AnswerResumeAsync(terminal, resume: true);
        skip.Click += (_, _) => _ = AnswerResumeAsync(terminal, resume: false);
        UpdateResumeBand();
        UpdateStatusCounts();
    }

    /// <summary>Resume or Skip for one asking pane (its bar, or the band for all of them).</summary>
    private async Task AnswerResumeAsync(TerminalControl terminal, bool resume, bool focus = true)
    {
        if (!_resumeAsks.Remove(terminal, out ResumeAsk? ask))
        {
            return;
        }

        if (_panes.TryGetValue(terminal, out PaneInfo? info))
        {
            (info.Frame.Body as DockPanel)?.Children.Remove(ask.Bar);
            info.ResumeBar = null;
        }

        UpdateResumeBand();
        UpdateStatusCounts();
        if (focus)
        {
            terminal.Focus();
        }

        (Workspace ws, string paneId, ResumeRecord record, _) = ask;
        if (!resume)
        {
            if (ResumeRecordsOf(ws).TryGetValue(paneId, out List<ResumeRecord>? list) && list.Remove(record))
            {
                if (list.Count == 0)
                {
                    ResumeRecordsOf(ws).Remove(paneId);
                }

                SaveResume(ws);
            }

            return;
        }

        if (record.FirstProcess)
        {
            // Was the pane's first process: start it as that again.
            StopQuietly(terminal);
            Workspace? previous = _loadingWorkspace;
            _loadingWorkspace = ws;
            try
            {
                await StartSessionAsync(terminal, record.Cwd, preserveScrollback: true, startup: null, resume: record);
            }
            finally
            {
                _loadingWorkspace = previous;
            }
        }
        else if (TypeResumeLine(terminal, record))
        {
            MarkResumeStarted(terminal, record);
        }
    }

    /// <summary>Resume all / Skip all (the band, Workspace menu).</summary>
    private async Task AnswerAllResumesAsync(bool resume)
    {
        TerminalControl? focused = ActiveTab()?.Active;
        foreach (TerminalControl terminal in _resumeAsks.Keys.ToArray())
        {
            await AnswerResumeAsync(terminal, resume, focus: false);
        }

        focused?.Focus();
    }

    /// <summary>The "N programs were running when wraithcairn closed" band, while 2+ panes ask.</summary>
    private void UpdateResumeBand()
    {
        int count = _resumeAsks.Count;
        if (count < 2)
        {
            if (_resumeBand is not null)
            {
                _resumeBand.IsVisible = false;
            }

            return;
        }

        UiPalette p = UiPalette.Current;
        if (_resumeBand is null)
        {
            _resumeBand = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 6),
                Margin = new Thickness(10, 6, 10, 4),
            };
            DockPanel.SetDock(_resumeBand, Dock.Top);
            _root.Children.Insert(_root.Children.IndexOf(_layoutHost), _resumeBand);
        }

        TextBlock icon = Chrome.Text("\u27f2", size: 15);
        icon.Foreground = UiPalette.Brush(p.Accent);
        TextBlock text = Chrome.Text();
        text.Foreground = UiPalette.Brush(p.Foreground);
        text.Inlines!.Add(new Avalonia.Controls.Documents.Run($"{count} programs") { FontWeight = FontWeight.SemiBold });
        text.Inlines.Add(new Avalonia.Controls.Documents.Run(" were running when wraithcairn closed"));
        PillButton all = new("Resume all", primary: true) { Margin = new Thickness(10, 0, 0, 0) };
        PillButton none = new("Skip all") { Margin = new Thickness(6, 0, 0, 0) };
        all.Click += (_, _) => _ = AnswerAllResumesAsync(resume: true);
        none.Click += (_, _) => _ = AnswerAllResumesAsync(resume: false);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal };
        buttons.Children.Add(all);
        buttons.Children.Add(none);
        StackPanel left = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
        left.Children.Add(icon);
        left.Children.Add(text);
        DockPanel row = new();
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(left);

        _resumeBand.Child = row;
        _resumeBand.Background = UiPalette.Brush(p.Soft(p.Accent));
        _resumeBand.IsVisible = true;
    }

    /// <summary>Saves a workspace's records and refreshes the ⟲ icons.</summary>
    private void SaveResume(Workspace ws)
    {
        ResumeStore.Save(ws.Path, ResumeRecordsOf(ws));
        RefreshResumeIcons();
    }

    /// <summary>⟲ in each pane header whose program would come back after a restart.</summary>
    private void RefreshResumeIcons()
    {
        foreach (Tab layout in AllLayouts)
        {
            Dictionary<string, List<ResumeRecord>>? records = layout.Workspace.Resume;
            foreach ((TerminalControl terminal, TerminalPaneNode node) in layout.Nodes)
            {
                if (!_panes.TryGetValue(terminal, out PaneInfo? info))
                {
                    continue;
                }

                ResumeRecord? record = records is not null && records.TryGetValue(node.Id, out List<ResumeRecord>? list)
                    ? list.Where(r => !r.HasAncestorRecord).MaxBy(r => r.Time) ?? list.MaxBy(r => r.Time)
                    : null;
                info.Header.SetResumable(record is null || _resumeAsks.ContainsKey(terminal) ? null : ProgramResume.Display(record.Argv));
            }
        }
    }

    /// <summary>Pane menu "Don't Resume This Program": drops its records and ignores the program's next reports.</summary>
    private void DontResume(TerminalControl terminal)
    {
        if (FindTab(terminal) is not { } tab || !tab.Nodes.TryGetValue(terminal, out TerminalPaneNode? node)
            || !ResumeRecordsOf(tab.Workspace).Remove(node.Id, out List<ResumeRecord>? list))
        {
            return;
        }

        if (!_resumeOptOut.TryGetValue(terminal, out HashSet<int>? pids))
        {
            _resumeOptOut[terminal] = pids = [];
        }

        pids.UnionWith(list.Select(r => r.Pid).Where(pid => pid > 0));
        SaveResume(tab.Workspace);
    }

    /// <summary>Whether the pane's program would be resumed after a restart (Pane menu).</summary>
    private bool IsResumable(TerminalControl terminal) =>
        _panes.TryGetValue(terminal, out PaneInfo? info) && info.Header.ShowsResumable;
}

/// <summary>
/// Wraps the VT processor factory to receive OSC 7577 through libghostty's
/// unknown-sequence callback (any callback already set keeps working).
/// Truncated sequences are dropped: a report must arrive whole.
/// </summary>
internal sealed class ResumeCapturingVtProcessorFactory(IVtProcessorFactory inner, Action<string, long> onReport) : IVtProcessorFactory
{
    private static readonly byte[] Prefix = "7577;"u8.ToArray();

    public IVtProcessor Create(TerminalScreen screen, VtProcessorPreference preference)
    {
        IVtProcessor processor = inner.Create(screen, preference);
        if (processor is GhosttyVtProcessor ghostty)
        {
            Action<TerminalUnknownSequence>? previous = ghostty.UnknownSequenceCallback;
            ghostty.UnknownSequenceCallback = sequence =>
            {
                previous?.Invoke(sequence);
                Handle(sequence);
            };
        }

        return processor;
    }

    private void Handle(TerminalUnknownSequence sequence)
    {
        if (Environment.GetEnvironmentVariable("WRAITHCAIRN_TRACE") == "1")
        {
            Console.WriteLine($"TRACE unknown {sequence.Type} truncated={sequence.Truncated} {Encoding.UTF8.GetString(sequence.Content ?? []).Split(';')[0]}");
        }

        if (sequence.Type != TerminalUnknownSequenceType.Osc || sequence.Truncated
            || sequence.Content is not { Length: > 5 } content || !content.AsSpan().StartsWith(Prefix))
        {
            return;
        }

        string body;
        try
        {
            body = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content, Prefix.Length, content.Length - Prefix.Length);
        }
        catch (DecoderFallbackException)
        {
            return;
        }

        onReport(body, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
}
