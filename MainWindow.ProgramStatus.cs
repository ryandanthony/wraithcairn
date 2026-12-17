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
        ProgramStatusView.Summarize(terminal.ProgramStatuses, info.AcknowledgedStatuses, _statusFrame);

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

        _tabStrip.SetBadges(_workspaces.Select(WorkspaceStatus).ToList());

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

    /// <summary>Badge text for a Layouts menu entry (hidden layouts only).</summary>
    private string LayoutMenuBadge(Tab layout) =>
        ReferenceEquals(layout, CurrentLayout) || LayoutStatus(layout) is not { IsNotable: true } s
            ? string.Empty
            : $"{s.Glyph} ";
}
