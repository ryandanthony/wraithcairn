using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using RoyalTerminal.Avalonia.Controls;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>Selftest for workspace tabs (the tab strip, session.json, restore).</summary>
public sealed partial class MainWindow
{
    private const string SelftestWorkspaceB = "selftest-ws-b";
    private const string SelftestWorkspaceC = "selftest-ws-c";
    private const string SelftestLabelB = "renamed-b";

    /// <summary>
    /// First run: opens a second workspace file whose pane id clashes with
    /// the first, creates a third, clicks and drags tabs with real pointer
    /// events, cycles, renames, moves the strip to every position and closes
    /// a tab. Leaves two tabs (b renamed, before the default one) for the
    /// restore run to check.
    /// </summary>
    private async Task RunWorkspaceTabsSelfTestAsync()
    {
        try
        {
            Workspace? home = _activeWorkspace;
            if (home is null)
            {
                Console.WriteLine("SELFTEST workspace_tabs=False (no workspace)");
                return;
            }

            bool StripMatches() =>
                _tabStrip.Names.SequenceEqual(_workspaces.Select(w => w.Name))
                && _tabStrip.ActiveIndex == (_activeWorkspace is { } a ? _workspaces.IndexOf(a) : -1);

            bool initial = _workspaces.Count == 1 && StripMatches()
                && _tabStrip.Position == TabStripPosition.Left
                && DockPanel.GetDock(_tabStrip) == Dock.Left && _tabStrip.IsVisible;

            // Workspace b: a file whose only pane reuses an id that is live here.
            string clashId = home.Layouts[0].Nodes.Values.First().Id;
            string pathB = NamedLayouts.PathFor(SelftestWorkspaceB);
            LayoutFile.Save(pathB, new TerminalWorkspaceDocument
            {
                SelectedWindowId = "window-1",
                Windows =
                [
                    new TerminalWorkspaceWindow
                    {
                        Id = "window-1",
                        SelectedTabId = "tab-1",
                        Tabs = [new TerminalWorkspaceTab { Id = "tab-1", Title = "b-layout", RootPane = new TerminalWorkspacePane { Id = clashId, WorkingDirectory = "/tmp" } }],
                    },
                ],
            }, new Dictionary<string, PaneStartup> { [clashId] = new PaneStartup { Directory = "/tmp" } });

            string? homeStartupBefore = Startups.TryGetValue(clashId, out PaneStartup? hs) ? hs.Directory : null;
            await OpenWorkspaceFileAsync(pathB);
            Workspace? b = _workspaces.FirstOrDefault(w => SessionFile.SamePath(w.Path, pathB));
            bool opened = b is not null && _workspaces.Count == 2 && ReferenceEquals(_activeWorkspace, b)
                && b.Layouts.Count == 1 && b.Layouts[0].Name == "b-layout"
                && ReferenceEquals(_layoutHost.Content, b.Layouts[0].Host) && StripMatches();
            bool homeAlive = home.Layouts.All(t => t.Nodes.Keys.All(c => c.HasActiveSession));
            bool layoutsIsolated = Layouts.Count == 1 && home.Layouts.Count >= 2;
            Console.WriteLine($"SELFTEST workspace_tabs={initial && opened} count={_workspaces.Count} names_match={StripMatches()} "
                + $"({string.Join(",", _tabStrip.Names)})");
            Console.WriteLine($"SELFTEST workspace_switch={opened} layouts_isolated={layoutsIsolated} background_alive={homeAlive}");

            // Ids unique across workspaces; b's startup moved with its new id, home's untouched.
            List<string> ids = Windows.SelectMany(w => w.AllLayouts).SelectMany(t => t.Nodes.Values).Select(n => n.Id).ToList();
            TerminalPaneNode? bPane = b?.Layouts.FirstOrDefault()?.Nodes.Values.FirstOrDefault();
            bool collision = bPane is not null && bPane.Id != clashId && ids.Distinct().Count() == ids.Count
                && StartupFor(bPane) is { Directory: "/tmp" }
                && (Startups.TryGetValue(clashId, out PaneStartup? hs2) ? hs2.Directory : null) == homeStartupBefore;
            Console.WriteLine($"SELFTEST pane_id_collision={collision}");

            // Workspace c: created new, lands after the active tab.
            string pathC = NamedLayouts.PathFor(SelftestWorkspaceC);
            File.Delete(pathC);
            await NewWorkspaceAsync(pathC);
            Workspace? c = _workspaces.FirstOrDefault(w => SessionFile.SamePath(w.Path, pathC));
            bool created = c is not null && _workspaces.IndexOf(c) == 2 && ReferenceEquals(_activeWorkspace, c)
                && File.Exists(pathC) && c.Layouts.Count == 1;

            // Click the first tab, as a mouse does.
            await Task.Delay(300);
            bool clicked = SimulateTabClick(0) && ReferenceEquals(_activeWorkspace, home)
                && ReferenceEquals(_layoutHost.Content, home.ActiveLayout?.Host) && StripMatches();
            Console.WriteLine($"SELFTEST workspace_new={created} tab_click_switch={clicked}");

            // Drag c (last) onto the start: c, home, b. Order is saved to session.json.
            await Task.Delay(200);
            bool dragged = SimulateTabDrag(2, 0);
            bool reordered = c is not null && b is not null
                && _workspaces.SequenceEqual([c, home, b]) && StripMatches();
            bool sessionOrder = !File.Exists(SessionFile.SessionPath)
                || SessionOrder().SequenceEqual(_workspaces.Select(w => SessionFile.ToStored(w.Path)));
            Console.WriteLine($"SELFTEST workspace_reorder={dragged && reordered} session_order={sessionOrder} ({string.Join(",", _tabStrip.Names)})");

            // Ctrl+Tab / Ctrl+Shift+Tab.
            CycleWorkspace(1);
            bool cycledNext = ReferenceEquals(_activeWorkspace, b);
            CycleWorkspace(1);
            bool wrapped = ReferenceEquals(_activeWorkspace, c);
            CycleWorkspace(-1);
            Console.WriteLine($"SELFTEST workspace_cycle={cycledNext && wrapped && ReferenceEquals(_activeWorkspace, b)}");

            // Tab positions: dock, orientation, and the terminal area never under the strip.
            bool positions = true;
            List<string> seen = [];
            foreach (TabStripPosition position in new[] { TabStripPosition.Top, TabStripPosition.Bottom, TabStripPosition.Right, TabStripPosition.Hidden, TabStripPosition.Left })
            {
                ApplyTabPosition(position);
                await Task.Delay(250);
                Rect strip = _tabStrip.Bounds;
                Rect host = _layoutHost.Bounds;
                bool ok = position switch
                {
                    TabStripPosition.Left => DockPanel.GetDock(_tabStrip) == Dock.Left && _tabStrip.Orientation == Orientation.Vertical && host.X >= strip.Right - 0.5,
                    TabStripPosition.Right => DockPanel.GetDock(_tabStrip) == Dock.Right && _tabStrip.Orientation == Orientation.Vertical && host.Right <= strip.X + 0.5,
                    TabStripPosition.Top => DockPanel.GetDock(_tabStrip) == Dock.Top && _tabStrip.Orientation == Orientation.Horizontal && host.Y >= strip.Bottom - 0.5,
                    TabStripPosition.Bottom => DockPanel.GetDock(_tabStrip) == Dock.Bottom && _tabStrip.Orientation == Orientation.Horizontal && host.Bottom <= strip.Y + 0.5,
                    _ => !_tabStrip.IsVisible,
                };
                ok &= position == TabStripPosition.Hidden || (_tabStrip.IsVisible && strip.Width > 0 && strip.Height > 0);
                if (position == TabStripPosition.Top)
                {
                    SnapshotWindow("/tmp/wraithcairn-selftest-tabs-top.png");
                }

                seen.Add($"{position}:{ok}");
                positions &= ok;
            }

            SnapshotWindow("/tmp/wraithcairn-selftest-tabs-left.png");
            Console.WriteLine($"SELFTEST tab_positions={positions} ({string.Join(" ", seen)})");

            // Close c: the tab goes, its file stays. Rename b and put it first.
            if (c is not null)
            {
                CloseWorkspace(c);
            }

            bool closed = c is not null && !_workspaces.Contains(c) && File.Exists(pathC) && StripMatches();
            if (b is not null)
            {
                RenameWorkspace(b, SelftestLabelB);
                MoveWorkspace(b, 0);
            }

            bool renamed = b is not null && b.Name == SelftestLabelB && _tabStrip.Names.FirstOrDefault() == SelftestLabelB;
            Console.WriteLine($"SELFTEST workspace_close={closed} keeps_file={File.Exists(pathC)} workspace_rename={renamed}");
            File.Delete(pathC);

            ActivateWorkspace(home);
            SaveWorkspace();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SELFTEST workspace_tabs=error {ex}");
        }
    }

    /// <summary>Restore run: the tabs, their order, label, active tab and b's pane came back.</summary>
    private void ReportWorkspaceRestore()
    {
        Workspace? b = _workspaces.FirstOrDefault(w => SessionFile.SamePath(w.Path, NamedLayouts.PathFor(SelftestWorkspaceB)));
        bool restored = b is not null && _workspaces.Count == 2 && _workspaces.IndexOf(b) == 0
            && b.Name == SelftestLabelB && b.Layouts.Count == 1 && b.Layouts[0].Name == "b-layout"
            && _activeWorkspace is { } active && !ReferenceEquals(active, b)
            && _tabStrip.Names.SequenceEqual(_workspaces.Select(w => w.Name))
            && b.Layouts[0].Nodes.Values.All(n => StartupFor(n) is { Directory: "/tmp" });
        Console.WriteLine($"SELFTEST workspace_roundtrip={restored} ({string.Join(",", _tabStrip.Names)})");

        // Leave the config as a first run would find it next time.
        if (b is not null)
        {
            CloseWorkspace(b);
        }

        File.Delete(NamedLayouts.PathFor(SelftestWorkspaceB));
    }

    private static List<string> SessionOrder()
    {
        try
        {
            System.Text.Json.Nodes.JsonNode? root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(SessionFile.SessionPath));
            int mine = Windows.IndexOf(Windows.FirstOrDefault(w => w._workspaces.Count > 1) ?? Windows[0]);
            return root?["windows"]?[mine]?["workspaces"]?.AsArray()
                .Select(w => w?["path"]?.GetValue<string>() ?? string.Empty).ToList() ?? [];
        }
        catch
        {
            return [];
        }
    }

    private bool SimulateTabClick(int index)
    {
        if (index >= _tabStrip.TabControls.Count
            || _tabStrip.TabControls[index] is not { } tab
            || tab.TranslatePoint(new Point(20, tab.Bounds.Height / 2), this) is not Point at)
        {
            return false;
        }

        Pointer pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        ulong ts = 0;
        tab.RaiseEvent(new PointerPressedEventArgs(tab, pointer, this, at, ++ts,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        tab.RaiseEvent(new PointerReleasedEventArgs(tab, pointer, this, at, ++ts,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        return true;
    }

    /// <summary>Presses on tab <paramref name="from"/>, moves onto the leading part of tab <paramref name="onto"/>, releases.</summary>
    private bool SimulateTabDrag(int from, int onto)
    {
        IReadOnlyList<Control> tabs = _tabStrip.TabControls;
        if (from >= tabs.Count || onto >= tabs.Count
            || tabs[from].TranslatePoint(new Point(20, tabs[from].Bounds.Height / 2), this) is not Point start
            || tabs[onto].TranslatePoint(new Point(4, 3), this) is not Point end)
        {
            return false;
        }

        Control source = tabs[from];
        Pointer pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, isPrimary: true);
        PointerPointProperties drag = new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other);
        ulong ts = 0;
        source.RaiseEvent(new PointerPressedEventArgs(source, pointer, this, start, ++ts,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
        for (int i = 1; i <= 6; i++)
        {
            Point p = start + ((end - start) * (i / 6.0));
            source.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, source, pointer, this, p, ++ts, drag, KeyModifiers.None));
        }

        bool dragging = _tabStrip.IsDragging;
        source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, this, end, ++ts,
            new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
        return dragging && !_tabStrip.IsDragging;
    }
}
