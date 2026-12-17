using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RoyalTerminal.Avalonia.Controls;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>
/// Program Status Protocol (OSC 7501). RoyalTerminal parses the reports and
/// keeps each pane's records (including dropping working/blocked ones on
/// process exit and at a new prompt); this shows them:
///
///   - pane header: the most important record, colored, all in the tooltip,
///   - workspace tab strip: a badge rolled up from the layouts you can't see,
///   - Layouts menu: a badge on each layout that isn't shown.
///
/// done and error stay until you press a key in that pane.
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? _statusSpinner;
    private int _statusFrame;

    /// <summary>Hooks a new pane's status events.</summary>
    private void WireProgramStatus(TerminalControl terminal)
    {
        terminal.ProgramStatusesChanged += (_, _) =>
            Dispatcher.UIThread.Post(() => OnProgramStatusesChanged(terminal));

        // A key in the pane acknowledges its done/error records. Tunnel, so
        // it runs before the terminal eats the key; not for window shortcuts
        // (handled earlier) or bare modifiers.
        terminal.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            {
                AcknowledgeProgramStatus(terminal);
            }
        }, RoutingStrategies.Tunnel);
    }

    private void OnProgramStatusesChanged(TerminalControl terminal)
    {
        if (!_panes.TryGetValue(terminal, out PaneInfo? info))
        {
            return;
        }

        // Forget acknowledgements of records that are gone: a new identical
        // done report after a clear shows again.
        IReadOnlyList<TerminalProgramStatus> records = terminal.ProgramStatuses ?? [];
        info.AcknowledgedStatuses.IntersectWith(records);
        info.ClearedStatuses.IntersectWith(records);
        if (Environment.GetEnvironmentVariable("WRAITHCAIRN_TRACE") == "1")
        {
            Console.WriteLine($"TRACE status {string.Join(" | ", records.Select(r => $"{r.Id}:{r.State}:{r.App}"))}");
        }

        RefreshProgramStatus();
    }

    private void AcknowledgeProgramStatus(TerminalControl terminal)
    {
        if (!_panes.TryGetValue(terminal, out PaneInfo? info) || terminal.ProgramStatuses is not { Count: > 0 } records)
        {
            return;
        }

        int before = info.AcknowledgedStatuses.Count;
        info.AcknowledgedStatuses.UnionWith(records.Where(r =>
            r.State is TerminalProgramStatusState.Done or TerminalProgramStatusState.Error));
        if (info.AcknowledgedStatuses.Count != before)
        {
            RefreshProgramStatus();
        }
    }

    private StatusSummary PaneStatus(TerminalControl terminal, PaneInfo info) =>
        ProgramStatusView.Summarize(
            info.ClearedStatuses.Count == 0
                ? terminal.ProgramStatuses
                : terminal.ProgramStatuses?.Where(r => !info.ClearedStatuses.Contains(r)).ToList(),
            info.AcknowledgedStatuses,
            _statusFrame);

    /// <summary>Pane menu "Clear Status": hides every record the pane shows now (new reports show again).</summary>
    private void ClearProgramStatus(TerminalControl terminal)
    {
        if (_panes.TryGetValue(terminal, out PaneInfo? info) && terminal.ProgramStatuses is { Count: > 0 } records)
        {
            info.ClearedStatuses.UnionWith(records);
            RefreshProgramStatus();
        }
    }

    /// <summary>Roll-up of one layout's panes.</summary>
    private StatusSummary LayoutStatus(Tab layout) =>
        ProgramStatusView.RollUp(
            layout.Nodes.Keys
                .Where(_panes.ContainsKey)
                .Select(t => (PaneLabel(t), _panes[t].Status)),
            _statusFrame);

    /// <summary>
    /// Roll-up of a workspace's layouts that aren't on screen: all of them for
    /// a background workspace, the hidden ones for the shown workspace.
    /// </summary>
    private StatusSummary WorkspaceStatus(Workspace ws) =>
        ProgramStatusView.RollUp(
            ws.Layouts
                .Where(l => !ReferenceEquals(ws, _activeWorkspace) || !ReferenceEquals(l, ws.ActiveLayout))
                .Select(l => ($"{l.Name}", LayoutStatus(l))),
            _statusFrame);

    private string PaneLabel(TerminalControl terminal) =>
        _panes.TryGetValue(terminal, out PaneInfo? info) && info.Header.TitleText is { Length: > 0 } title
            ? title
            : "pane";

    /// <summary>Recomputes every pane's status and repaints headers and tabs.</summary>
    private void RefreshProgramStatus()
    {
        bool anyWorking = false;
        foreach ((TerminalControl terminal, PaneInfo info) in _panes)
        {
            info.Status = PaneStatus(terminal, info);
            info.Header.SetStatus(info.Status);
            anyWorking |= info.Status.Level == StatusLevel.Working;
        }

        _tabStrip.SetBadges(_workspaces.Select(WorkspaceStatus).ToList(), Layouts.Select(LayoutStatus).ToList());
        UpdateStatusCounts();
        foreach (Tab layout in AllLayouts)
        {
            UpdateFocusBorders(layout);
        }

        // Spinner only while something is working.
        if (anyWorking && _statusSpinner is null)
        {
            _statusSpinner = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _statusSpinner.Tick += (_, _) =>
            {
                _statusFrame++;
                RefreshProgramStatus();
            };
            _statusSpinner.Start();
        }
        else if (!anyWorking && _statusSpinner is not null)
        {
            _statusSpinner.Stop();
            _statusSpinner = null;
        }
    }

    /// <summary>The status bar's count group: panes by level in every workspace, and panes asking to resume.</summary>
    private void UpdateStatusCounts()
    {
        int Count(StatusLevel level) => _panes.Values.Count(i => i.Status.Level == level);
        _status.SetCounts(
            Count(StatusLevel.Blocked),
            Count(StatusLevel.Error),
            Count(StatusLevel.Working),
            Count(StatusLevel.Done),
            _panes.Values.Count(i => i.ResumeBar is not null),
            _statusFrame);
    }

    /// <summary>Opens the attention list above the status bar counts.</summary>
    private void ShowAttentionList(Control anchor)
    {
        if (_attention.IsOpen)
        {
            _attention.Close();
            return;
        }

        _attention.Open(anchor, AttentionEntries());
    }

    /// <summary>Every pane with a program status, for the attention list.</summary>
    private List<AttentionEntry> AttentionEntries() =>
        AttentionPanes(working: true)
            .Select(p => new AttentionEntry(
                p.Info.Status.Level,
                p.Info.Status.Glyph,
                $"{p.Layout.Workspace.Name} \u203a {p.Layout.Name}",
                PaneLabel(p.Terminal),
                AttentionMessage(p.Info.Status),
                p.Terminal))
            .ToList();

    private static string AttentionMessage(StatusSummary status) =>
        status.Detail.Length == 0 ? status.Label : $"{status.Label}: {status.Detail}";

    /// <summary>
    /// Panes that need you, most urgent first: blocked, then failed, then
    /// done; in strip order within a level. With <paramref name="working"/>,
    /// working panes follow (the attention list shows them too).
    /// </summary>
    private List<(TerminalControl Terminal, Tab Layout, PaneInfo Info)> AttentionPanes(bool working = false)
    {
        static int Rank(StatusLevel level) => level switch
        {
            StatusLevel.Blocked => 0,
            StatusLevel.Error => 1,
            StatusLevel.Done => 2,
            StatusLevel.Working => 3,
            _ => int.MaxValue,
        };

        int last = working ? 3 : 2;
        return AllLayouts
            .SelectMany(layout => TerminalPaneLayout.CollectLeafControls(layout.Root).Select(terminal => (terminal, layout)))
            .Where(x => _panes.ContainsKey(x.terminal))
            .Select(x => (Terminal: x.terminal, Layout: x.layout, Info: _panes[x.terminal]))
            .Where(x => Rank(x.Info.Status.Level) <= last)
            .OrderBy(x => Rank(x.Info.Status.Level)) // stable: strip order within a level
            .ToList();
    }

    /// <summary>Ctrl+Shift+J: shows the next pane that needs you (wraps around).</summary>
    private void JumpToNextAttention()
    {
        List<(TerminalControl Terminal, Tab Layout, PaneInfo Info)> panes = AttentionPanes();
        if (panes.Count == 0)
        {
            return;
        }

        int current = panes.FindIndex(p => ReferenceEquals(p.Terminal, ActiveTab()?.Active));
        JumpToPane(panes[(current + 1) % panes.Count].Terminal);
    }

    /// <summary>Shows a pane wherever it is: its workspace, its layout, then focus (with a short flash).</summary>
    private void JumpToPane(TerminalControl terminal)
    {
        if (FindTab(terminal) is not { } layout)
        {
            return;
        }

        if (!ReferenceEquals(layout.Workspace, _activeWorkspace))
        {
            ActivateWorkspace(layout.Workspace);
        }

        if (!ReferenceEquals(layout, CurrentLayout))
        {
            SwitchToLayout(layout);
        }

        terminal.Focus();
        if (_panes.TryGetValue(terminal, out PaneInfo? info))
        {
            info.Frame.Flash();
        }
    }

    /// <summary>Badge text for a Layouts menu entry (hidden layouts only).</summary>
    private string LayoutMenuBadge(Tab layout) =>
        ReferenceEquals(layout, CurrentLayout) || LayoutStatus(layout) is not { IsNotable: true } s
            ? string.Empty
            : $"{s.Glyph} ";
}
