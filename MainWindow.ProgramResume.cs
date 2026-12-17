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

        ResumeStore.Save(tab.Workspace.Path, records);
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
                ResumeStore.Save(ws.Path, records);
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

                ResumeStore.Save(tab.Workspace.Path, records);
            }
        }
    }

    /// <summary>The user closed this pane on purpose: its records go.</summary>
    private void ForgetResume(TerminalControl terminal)
    {
        _resumeTokens.Remove(terminal);
        _resumeLastTime.Remove(terminal);
        if (_shuttingDown || FindTab(terminal) is not { } tab || !tab.Nodes.TryGetValue(terminal, out TerminalPaneNode? node))
        {
            return;
        }

        Dictionary<string, List<ResumeRecord>> records = ResumeRecordsOf(tab.Workspace);
        if (records.Remove(node.Id))
        {
            ResumeStore.Save(tab.Workspace.Path, records);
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

        ResumeStore.Save(ws.Path, ResumeRecordsOf(ws));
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
        ResumeStore.Save(ws.Path, ResumeRecordsOf(ws));
        EnsureResumeWatch();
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

    /// <summary>"Resume nvim -S …?" bar at the top of a pane, with Resume / Skip.</summary>
    private void ShowResumeBar(TerminalControl terminal, Workspace ws, string paneId, ResumeRecord record)
    {
        if (!_panes.TryGetValue(terminal, out PaneInfo? info) || info.Frame.Child is not DockPanel body)
        {
            return;
        }

        string command = ProgramResume.Display(record.Argv);
        TextBlock text = new()
        {
            Text = $"Resume {ProgramStatusText.Shorten(command, 120)}" + (record.Cwd is { } cwd ? $"   in {TildePath(cwd)}" : string.Empty),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brushes.White,
            FontSize = 12,
        };
        ToolTip.SetTip(text, command);
        Button resume = new() { Content = "Resume", Padding = new Thickness(10, 2), Margin = new Thickness(6, 0, 0, 0) };
        Button skip = new() { Content = "Skip", Padding = new Thickness(10, 2), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel bar = new() { Background = new SolidColorBrush(Color.Parse("#45475a")), Margin = new Thickness(0) };
        DockPanel.SetDock(skip, Dock.Right);
        DockPanel.SetDock(resume, Dock.Right);
        bar.Children.Add(skip);
        bar.Children.Add(resume);
        bar.Children.Add(text);
        Border frame = new() { Child = bar, Padding = new Thickness(8, 3) };
        DockPanel.SetDock(frame, Dock.Top);
        body.Children.Insert(Math.Min(1, body.Children.Count), frame);
        info.ResumeBar = frame;

        void Close()
        {
            body.Children.Remove(frame);
            info.ResumeBar = null;
            terminal.Focus();
        }

        resume.Click += async (_, _) =>
        {
            Close();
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
        };
        skip.Click += (_, _) =>
        {
            Close();
            if (ResumeRecordsOf(ws).TryGetValue(paneId, out List<ResumeRecord>? list) && list.Remove(record))
            {
                if (list.Count == 0)
                {
                    ResumeRecordsOf(ws).Remove(paneId);
                }

                ResumeStore.Save(ws.Path, ResumeRecordsOf(ws));
            }
        };
    }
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
