using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using RoyalTerminal.Avalonia.Controls;
using RoyalTerminal.Avalonia.Services;
using RoyalTerminal.Terminal;

namespace Wraithcairn;

/// <summary>
/// Workspaces: each workspace file is one tab in the window's tab strip and
/// holds its own layouts. session.json remembers which files are open where.
/// </summary>
public sealed partial class MainWindow
{
    // ----- workspace tabs ---------------------------------------------------

    /// <summary>Adds an (empty) workspace tab for a file; does not load it.</summary>
    private Workspace AddWorkspace(string path, string? label, int? index = null)
    {
        Workspace ws = new() { Path = Path.GetFullPath(path), Label = label };
        if (index is int i && i >= 0 && i <= _workspaces.Count)
        {
            _workspaces.Insert(i, ws);
        }
        else
        {
            _workspaces.Add(ws);
        }

        _activeWorkspace ??= ws;
        RefreshTabStrip();
        return ws;
    }

    /// <summary>Shows a workspace tab (its last shown layout).</summary>
    private void ActivateWorkspace(Workspace ws)
    {
        if (!_workspaces.Contains(ws))
        {
            return;
        }

        Tab? layout = ws.ActiveLayout is { } a && ws.Layouts.Contains(a) ? a : ws.Layouts.FirstOrDefault();
        if (layout is not null)
        {
            SwitchToLayout(layout);
        }
        else
        {
            _activeWorkspace = ws;
            RefreshTabStrip();
        }
    }

    private void CycleWorkspace(int delta)
    {
        if (_workspaces.Count < 2 || _activeWorkspace is null)
        {
            return;
        }

        int index = _workspaces.IndexOf(_activeWorkspace);
        index = (index + delta + _workspaces.Count) % _workspaces.Count;
        ActivateWorkspace(_workspaces[index]);
    }

    /// <summary>Moves a workspace tab to a new position (drag and drop, menu).</summary>
    private void MoveWorkspace(Workspace ws, int to)
    {
        int from = _workspaces.IndexOf(ws);
        if (from < 0)
        {
            return;
        }

        to = Math.Clamp(to, 0, _workspaces.Count - 1);
        if (to == from)
        {
            return;
        }

        _workspaces.RemoveAt(from);
        _workspaces.Insert(to, ws);
        RefreshTabStrip();
        if (CurrentLayout is { } shown)
        {
            UpdateWindowTitle(shown);
        }

        MarkLayoutDirty();
        SaveSession();
    }

    /// <summary>
    /// Closes a workspace tab: saves its file (so it can be opened again),
    /// stops its panes. Closing the last tab closes the window.
    /// </summary>
    private void CloseWorkspace(Workspace ws)
    {
        int index = _workspaces.IndexOf(ws);
        if (index < 0)
        {
            return;
        }

        SaveWorkspaceFile(ws);
        foreach (Tab tab in ws.Layouts.ToArray())
        {
            foreach (TerminalControl control in tab.Nodes.Keys.ToArray())
            {
                StopQuietly(control);
                StopVoiceInputFor(control);
                ForgetResume(control);
                _panes.Remove(control);
            }

            if (ReferenceEquals(_layoutHost.Content, tab.Host))
            {
                _layoutHost.Content = null;
            }
        }

        ws.Layouts.Clear();
        _workspaces.Remove(ws);
        MarkLayoutDirty();

        if (_workspaces.Count == 0)
        {
            _activeWorkspace = null;
            RefreshTabStrip();
            Close();
            return;
        }

        if (ReferenceEquals(_activeWorkspace, ws))
        {
            _activeWorkspace = null;
            ActivateWorkspace(_workspaces[Math.Clamp(index - 1, 0, _workspaces.Count - 1)]);
        }
        else
        {
            RefreshTabStrip();
        }

        SaveSession();
    }

    private void RenameWorkspace(Workspace ws, string? label)
    {
        label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        ws.Label = label is not null && label == SessionFile.DefaultLabel(ws.Path) ? null : label;
        RefreshTabStrip();
        if (CurrentLayout is { } shown)
        {
            UpdateWindowTitle(shown);
        }

        SaveSession();
    }

    private async Task RenameWorkspaceAsync(Workspace ws)
    {
        string? name = await PromptForNameAsync("Rename Tab", ws.Name, "Rename");
        if (name is not null)
        {
            RenameWorkspace(ws, name);
        }

        ActiveTab()?.Active?.Focus();
    }

    /// <summary>The open workspace for a file in any window, if any.</summary>
    private static (MainWindow Window, Workspace Workspace)? FindOpenWorkspace(string path)
    {
        foreach (MainWindow window in Windows)
        {
            if (window._workspaces.FirstOrDefault(ws => SessionFile.SamePath(ws.Path, path)) is { } ws)
            {
                return (window, ws);
            }
        }

        return null;
    }

    /// <summary>
    /// Opens a workspace file as a new tab (after the active one) and shows
    /// it. Already open (here or in another window): just shows that tab. A
    /// missing or empty file starts with one fresh layout.
    /// </summary>
    private async Task OpenWorkspaceFileAsync(string path, string? label = null)
    {
        path = Path.GetFullPath(path);
        if (FindOpenWorkspace(path) is { } open)
        {
            open.Window.ActivateWorkspace(open.Workspace);
            open.Window.Activate();
            return;
        }

        int index = _activeWorkspace is { } active ? _workspaces.IndexOf(active) + 1 : _workspaces.Count;
        Workspace ws = AddWorkspace(path, label, index);
        List<Task> sessions = [];
        try
        {
            LoadWorkspaceLayouts(ws, sessions);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"workspace load failed ({path}): {ex.Message}");
            _status.ShowMessage($"couldn't read {path}: {ex.Message}");
        }

        if (ws.Layouts.Count == 0)
        {
            AddFreshLayout(ws, sessions);
        }

        ActivateWorkspace(ws);
        await Task.WhenAll(sessions);
        if (ReferenceEquals(_activeWorkspace, ws))
        {
            ws.ActiveLayout?.Active?.Focus();
        }

        MarkLayoutDirty();
        SaveWorkspace();
    }

    /// <summary>Creates a new workspace file (one fresh layout) and opens it as a tab.</summary>
    private async Task NewWorkspaceAsync(string path)
    {
        path = Path.GetFullPath(path);
        if (FindOpenWorkspace(path) is { } open)
        {
            open.Window.ActivateWorkspace(open.Workspace);
            return;
        }

        int index = _activeWorkspace is { } active ? _workspaces.IndexOf(active) + 1 : _workspaces.Count;
        Workspace ws = AddWorkspace(path, null, index);
        List<Task> sessions = [];
        AddFreshLayout(ws, sessions);
        ActivateWorkspace(ws);
        await Task.WhenAll(sessions);
        if (ReferenceEquals(_activeWorkspace, ws))
        {
            ws.ActiveLayout?.Active?.Focus();
        }

        MarkLayoutDirty();
        SaveWorkspace();
    }

    /// <summary>A not-yet-used workspace file: layouts/workspace.json, workspace-2.json, ...</summary>
    private static string NewWorkspacePath(string stem = "workspace")
    {
        for (int i = 1; ; i++)
        {
            string name = i == 1 ? stem : $"{stem}-{i}";
            string path = NamedLayouts.PathFor(name);
            if (!File.Exists(path) && FindOpenWorkspace(path) is null)
            {
                return path;
            }
        }
    }

    /// <summary>Adds a one-pane layout to a workspace and queues its session start.</summary>
    private Tab AddFreshLayout(Workspace ws, List<Task> sessions)
    {
        TerminalControl terminal = CreateTerminal();
        TerminalPaneNode leaf = CreateLeaf(terminal, null);
        Tab tab = MakeTab(leaf, UniqueLayoutName("layout", ws), ws);
        tab.Nodes[terminal] = leaf;
        tab.Active = terminal;
        ws.ActiveLayout ??= tab;
        sessions.Add(StartSessionAsync(terminal, null));
        return tab;
    }

    // ----- load -------------------------------------------------------------

    /// <summary>
    /// Builds a workspace's layouts from its file and queues their sessions.
    /// Pane ids that another open workspace already uses get fresh ids (every
    /// file numbers its panes from pane-1); per-pane startup moves with them
    /// and scrollback still replays from the id it was saved under. Returns
    /// the saved window geometry, if any.
    /// </summary>
    private (int Width, int Height, bool Maximized)? LoadWorkspaceLayouts(Workspace ws, List<Task> sessions)
    {
        (TerminalWorkspaceDocument document, Dictionary<string, PaneStartup> startups) = LayoutFile.Load(ws.Path);
        if (document.Windows.Count == 0)
        {
            return null;
        }

        HashSet<string> live = new(
            Windows.SelectMany(w => w.AllLayouts).SelectMany(t => Walk(t.Root)).Select(n => n.Id),
            StringComparer.Ordinal);

        // Keep the counter ahead of every id in this file before handing out new ones.
        foreach (TerminalWorkspacePane pane in document.Windows.SelectMany(w => w.Tabs).SelectMany(t => Walk(t.RootPane)))
        {
            if (pane.Id is { } id && id.StartsWith("pane-", StringComparison.Ordinal)
                && int.TryParse(id.AsSpan(5), out int n) && n > _paneCounter)
            {
                _paneCounter = n;
            }
        }

        TerminalWorkspaceWindow selectedWindow =
            document.Windows.FirstOrDefault(w => w.Id == document.SelectedWindowId) ?? document.Windows[0];
        Tab? selected = null;
        int total = document.Windows.Sum(w => w.Tabs.Count);
        int done = 0;

        // An older workspace.json can hold several windows: their layouts all
        // become layouts of this one workspace.
        foreach (TerminalWorkspaceWindow savedWindow in document.Windows)
        {
            foreach (TerminalWorkspaceTab savedTab in savedWindow.Tabs)
            {
                done++;
                ReportProgress($"building layout \"{savedTab.Title}\" ({done}/{total})…", done - 1, total);

                Dictionary<string, string> originalIds = new(StringComparer.Ordinal);
                TerminalWorkspacePane root = RemapCollidingIds(savedTab.RootPane, live, originalIds);
                foreach (TerminalWorkspacePane pane in Walk(root))
                {
                    if (pane.Id is not { } id)
                    {
                        continue;
                    }

                    string oldId = originalIds.TryGetValue(id, out string? o) ? o : id;
                    RekeyResumeRecords(ws, oldId, id);
                    if (startups.TryGetValue(oldId, out PaneStartup? startup))
                    {
                        Startups[id] = oldId == id ? startup : startup.Clone();
                    }
                }

                Workspace? outer = _loadingWorkspace;
                _loadingWorkspace = ws;
                (TerminalPaneNode rootNode, Dictionary<TerminalControl, TerminalPaneNode> nodes) =
                    BuildPaneTree(root, sessions, ws.ScrollbackDir, originalIds);
                _loadingWorkspace = outer;
                Tab tab = MakeTab(rootNode, UniqueLayoutName(
                    savedTab.Title is { Length: > 0 } savedName ? savedName : "layout", ws), ws);
                foreach ((TerminalControl control, TerminalPaneNode node) in nodes)
                {
                    tab.Nodes[control] = node;
                }

                tab.Active = TerminalPaneLayout.CollectLeafControls(rootNode).FirstOrDefault();
                if (ReferenceEquals(savedWindow, selectedWindow) && savedTab.Id == selectedWindow.SelectedTabId)
                {
                    selected = tab;
                }
            }
        }

        ws.ActiveLayout = selected ?? ws.Layouts.FirstOrDefault();
        return selectedWindow.WidthPixels > 0 && selectedWindow.HeightPixels > 0
            ? (selectedWindow.WidthPixels, selectedWindow.HeightPixels, selectedWindow.IsMaximized)
            : null;
    }

    /// <summary>Copy of a saved pane tree with ids already in use replaced (new id to old id in <paramref name="originalIds"/>).</summary>
    private static TerminalWorkspacePane RemapCollidingIds(
        TerminalWorkspacePane pane,
        HashSet<string> live,
        Dictionary<string, string> originalIds)
    {
        string? id = pane.Id;
        if (id is { Length: > 0 } && !live.Add(id))
        {
            string fresh = $"pane-{++_paneCounter}";
            while (!live.Add(fresh))
            {
                fresh = $"pane-{++_paneCounter}";
            }

            originalIds[fresh] = id;
            id = fresh;
        }

        return pane with
        {
            Id = id,
            Split = pane.Split is { } split
                ? split with
                {
                    FirstPane = RemapCollidingIds(split.FirstPane, live, originalIds),
                    SecondPane = RemapCollidingIds(split.SecondPane, live, originalIds),
                }
                : null,
        };
    }

    private static IEnumerable<TerminalWorkspacePane> Walk(TerminalWorkspacePane? pane)
    {
        if (pane is null)
        {
            yield break;
        }

        yield return pane;
        if (pane.Split is { } split)
        {
            foreach (TerminalWorkspacePane p in Walk(split.FirstPane)) yield return p;
            foreach (TerminalWorkspacePane p in Walk(split.SecondPane)) yield return p;
        }
    }

    private static IEnumerable<TerminalPaneNode> Walk(TerminalPaneNode? node)
    {
        if (node is null)
        {
            yield break;
        }

        yield return node;
        foreach (TerminalPaneNode n in Walk(node.First)) yield return n;
        foreach (TerminalPaneNode n in Walk(node.Second)) yield return n;
    }

    // ----- restore ----------------------------------------------------------

    private async Task RestoreWorkspaceAsync()
    {
        _restoring = true;
        try
        {
            await RestoreWorkspaceCoreAsync();
        }
        finally
        {
            _restoring = false;
            _layoutDirty = false;
        }
    }

    /// <summary>
    /// Primary window: reads session.json, takes the window that was focused
    /// last and opens one more MainWindow per other saved window. Each
    /// window loads its workspace files as tabs. A window opened with no
    /// saved state (New Window) gets a new workspace file.
    /// </summary>
    private async Task RestoreWorkspaceCoreAsync()
    {
        SessionWindow? window = _pendingRestore;
        List<SessionWindow> siblings = [];
        bool loadContent = Config.RestoreLayout;

        if (window is null && _isPrimary)
        {
            ReportProgress("reading session…");
            await YieldForSplashAsync();
            SessionFile session = loadContent ? SessionFile.LoadOrDefault() : SessionFile.Single(NamedLayouts.ActivePath);
            int selectedIndex = Math.Clamp(session.SelectedWindow, 0, session.Windows.Count - 1);
            window = session.Windows[selectedIndex];
            siblings = session.Windows.Where((_, i) => i != selectedIndex).ToList();
        }

        List<Task> sessions = [];
        if (window is null)
        {
            ReportProgress("starting shell…");
            AddWorkspace(NewWorkspacePath(), null);
            await NewTabAsync(null);
            SaveSession();
            return;
        }

        if (window.Workspaces.Count == 0)
        {
            window.Workspaces.Add(new SessionWorkspace { Path = SessionFile.ToStored(NamedLayouts.ActivePath) });
        }

        (int Width, int Height, bool Maximized)? fileGeometry = null;
        Workspace? activeWs = null;
        for (int i = 0; i < window.Workspaces.Count; i++)
        {
            SessionWorkspace entry = window.Workspaces[i];
            string path = SessionFile.Resolve(entry.Path);
            if (FindOpenWorkspace(path) is not null)
            {
                continue; // one tab per file, across all windows
            }

            Workspace ws = AddWorkspace(path, entry.Label);
            if (i == window.ActiveWorkspace)
            {
                activeWs = ws;
            }

            if (loadContent)
            {
                ReportProgress($"reading workspace \"{ws.Name}\"…");
                await YieldForSplashAsync();
                try
                {
                    (int Width, int Height, bool Maximized)? geometry = LoadWorkspaceLayouts(ws, sessions);
                    fileGeometry ??= geometry;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"workspace load failed ({path}): {ex.Message}");
                }
            }

            if (ws.Layouts.Count == 0)
            {
                AddFreshLayout(ws, sessions);
            }
        }

        if (_workspaces.Count == 0)
        {
            AddFreshLayout(AddWorkspace(NewWorkspacePath(), null), sessions);
        }

        int? width = window.Width ?? fileGeometry?.Width;
        int? height = window.Height ?? fileGeometry?.Height;
        if (width is int w && height is int h)
        {
            Width = Math.Max(400, w);
            Height = Math.Max(300, h);
        }

        if (window.Width is null ? fileGeometry?.Maximized == true : window.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        ActivateWorkspace(activeWs ?? _workspaces[0]);
        Tab? selected = CurrentLayout;

        // Count panes as their shells come up so the splash shows real progress.
        int started = 0;
        int totalPanes = sessions.Count;
        ReportProgress($"starting {totalPanes} pane{(totalPanes == 1 ? "" : "s")}…", 0, totalPanes);
        await Task.WhenAll(sessions.Select(async session =>
        {
            try
            {
                await session;
            }
            finally
            {
                int done = Interlocked.Increment(ref started);
                ReportProgress($"started {done} of {totalPanes} pane{(totalPanes == 1 ? "" : "s")}", done, totalPanes);
            }
        }));
        selected?.Active?.Focus();
        if (selected is not null)
        {
            UpdateStatus(selected);
        }

        // Open the other saved windows (primary window only).
        if (siblings.Count is int extra and > 0)
        {
            ReportProgress($"opening {extra} more window{(extra == 1 ? "" : "s")}…");
        }

        foreach (SessionWindow sibling in siblings)
        {
            new MainWindow(sibling, isPrimary: false).Show();
        }
    }

    // ----- save -------------------------------------------------------------

    /// <summary>Writes every open workspace file (all windows) and session.json.</summary>
    private void SaveWorkspace()
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        try
        {
            foreach (MainWindow window in Windows.ToArray())
            {
                foreach (Workspace ws in window._workspaces.ToArray())
                {
                    window.SaveWorkspaceFile(ws);
                }
            }

            SaveSession();
        }
        finally
        {
            _saving = false;
        }
    }

    /// <summary>Writes one workspace file (its layouts) and, if enabled, its panes' scrollback.</summary>
    private void SaveWorkspaceFile(Workspace ws)
    {
        try
        {
            LayoutFile.Save(ws.Path, ToWorkspaceDocument(ws), LiveStartups(ws.Layouts));
            if (Config.RestoreScrollback)
            {
                ScrollbackStore.SaveAll(ws.ScrollbackDir, ws.Layouts
                    .SelectMany(t => t.Nodes)
                    .Select(kv => (kv.Value.Id, kv.Key)));
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"workspace save failed ({ws.Path}): {ex.Message}");
        }
    }

    /// <summary>Writes session.json (not in a --workspace NAME instance).</summary>
    private static void SaveSession()
    {
        if (SessionFile.Ephemeral || Windows.Count == 0)
        {
            return;
        }

        try
        {
            MainWindow focused = _lastFocused is { } lf && Windows.Contains(lf) ? lf : Windows[0];
            SessionFile session = new()
            {
                SelectedWindow = Math.Max(0, Windows.IndexOf(focused)),
                Windows = Windows.Select(w => w.ToSessionWindow()).ToList(),
            };
            session.Save();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"session save failed: {ex.Message}");
        }
    }

    private SessionWindow ToSessionWindow() => new()
    {
        Width = (int)Width,
        Height = (int)Height,
        Maximized = WindowState == WindowState.Maximized,
        ActiveWorkspace = _activeWorkspace is { } active ? Math.Max(0, _workspaces.IndexOf(active)) : 0,
        Workspaces = _workspaces
            .Select(ws => new SessionWorkspace { Path = SessionFile.ToStored(ws.Path), Label = ws.Label })
            .ToList(),
    };

    /// <summary>One workspace file: a single window whose tabs are the workspace's layouts.</summary>
    private TerminalWorkspaceDocument ToWorkspaceDocument(Workspace ws) => new()
    {
        SelectedWindowId = "window-1",
        Windows =
        [
            new TerminalWorkspaceWindow
            {
                Id = "window-1",
                Title = ws.Name,
                WidthPixels = (int)Width,
                HeightPixels = (int)Height,
                IsMaximized = WindowState == WindowState.Maximized,
                SelectedTabId = ws.ActiveLayout is { } active && ws.Layouts.Contains(active)
                    ? LayoutId(ws, active)
                    : null,
                Tabs = ws.Layouts.Select(tab => new TerminalWorkspaceTab
                {
                    Id = LayoutId(ws, tab),
                    Title = tab.Name,
                    WorkingDirectory = tab.Active is { } control
                        && tab.Nodes.TryGetValue(control, out TerminalPaneNode? node)
                        ? node.WorkingDirectory
                        : null,
                    RootPane = ToWorkspacePane(tab.Root),
                }).ToList(),
            },
        ],
    };

    private static string LayoutId(Workspace ws, Tab tab) => $"tab-{ws.Layouts.IndexOf(tab) + 1}";

    /// <summary>Startup entries for panes that currently exist, in every window.</summary>
    private static Dictionary<string, PaneStartup> LiveStartups() =>
        LiveStartups(Windows.SelectMany(w => w.AllLayouts));

    /// <summary>Startup entries for the panes of the given layouts (drops closed panes).</summary>
    private static Dictionary<string, PaneStartup> LiveStartups(IEnumerable<Tab> layouts)
    {
        Dictionary<string, PaneStartup> live = new(StringComparer.Ordinal);
        foreach (TerminalPaneNode node in layouts.SelectMany(t => t.Nodes.Values))
        {
            if (Startups.TryGetValue(node.Id, out PaneStartup? startup) && !startup.IsEmpty)
            {
                live[node.Id] = startup;
            }
        }

        return live;
    }

    // ----- tab strip ----------------------------------------------------------

    private readonly WorkspaceTabStrip _tabStrip = new();

    /// <summary>Hooks the strip's gestures to the workspace actions.</summary>
    private void WireTabStrip()
    {
        if (Environment.GetEnvironmentVariable("WRAITHCAIRN_TRACE") == "1")
        {
            // For scripts/test-workspace-tabs.sh: tab centers in screen pixels.
            string traced = string.Empty;
            _tabStrip.LayoutUpdated += (_, _) =>
            {
                string centers = string.Join(';', _tabStrip.TabControls
                    .Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0)
                    .Select(t => t.PointToScreen(new Point(t.Bounds.Width / 2, t.Bounds.Height / 2)))
                    .Select(p => $"{p.X},{p.Y}"));
                if (centers.Length > 0 && centers != traced)
                {
                    traced = centers;
                    Console.WriteLine($"TRACE strip tabs={centers}");
                }
            };
        }

        _tabStrip.TabClicked += i => WithWorkspace(i, ActivateWorkspace);
        _tabStrip.CloseRequested += i => WithWorkspace(i, CloseWorkspace);
        _tabStrip.RenameRequested += i => WithWorkspace(i, ws => _ = RenameWorkspaceAsync(ws));
        _tabStrip.MoveRequested += (from, to) => WithWorkspace(from, ws => MoveWorkspace(ws, to));
        _tabStrip.AddRequested += anchor =>
        {
            ContextMenu menu = new();
            foreach (MenuItem item in WorkspaceFileItems())
            {
                menu.Items.Add(item);
            }

            menu.Open(anchor);
        };
        _tabStrip.ContextMenuFor = BuildWorkspaceTabMenu;
        _tabStrip.LayoutClicked += i => WithLayout(i, SwitchToLayout);
        _tabStrip.LayoutRenameRequested += i => WithLayout(i, layout =>
        {
            SwitchToLayout(layout);
            _ = RenameActiveLayoutAsync();
        });
        _tabStrip.LayoutContextMenuFor = BuildLayoutMenu;
        _tabStrip.MenuRequested += ShowMenuPanel;
        ApplyTabPosition(Config.ResolvedTabPosition);
    }

    private void WithWorkspace(int index, Action<Workspace> action)
    {
        if (index >= 0 && index < _workspaces.Count)
        {
            action(_workspaces[index]);
        }
    }

    private void WithLayout(int index, Action<Tab> action)
    {
        if (index >= 0 && index < Layouts.Count)
        {
            action(Layouts[index]);
        }
    }

    /// <summary>Workspaces, and the layouts of the shown one, with their status badges.</summary>
    private void RefreshTabStrip()
    {
        _tabStrip.SetTabs(
            _workspaces.Select(ws => (ws.Name, ws.Path, WorkspaceStatus(ws))).ToList(),
            _activeWorkspace is { } active ? _workspaces.IndexOf(active) : -1);
        _tabStrip.SetLayouts(
            Layouts.Select(l => (l.Name, LayoutStatus(l))).ToList(),
            CurrentLayout is { } shown ? Layouts.IndexOf(shown) : -1);
    }

    /// <summary>Right-click menu of a layout in the strip.</summary>
    private ContextMenu BuildLayoutMenu(int index)
    {
        ContextMenu menu = new();

        MenuItem Item(string header, Action<Tab> action)
        {
            MenuItem item = new() { Header = header };
            item.Click += (_, _) => WithLayout(index, action);
            return item;
        }

        menu.Items.Add(Item("Rename Layout\u2026", layout =>
        {
            SwitchToLayout(layout);
            _ = RenameActiveLayoutAsync();
        }));
        menu.Items.Add(Item("Save Layout As\u2026", layout =>
        {
            SwitchToLayout(layout);
            _ = SaveActiveLayoutAsAsync();
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Close Layout", CloseTab));
        return menu;
    }

    private void ApplyTabPosition(TabStripPosition position)
    {
        DockPanel.SetDock(_tabStrip, position switch
        {
            TabStripPosition.Right => Dock.Right,
            TabStripPosition.Top => Dock.Top,
            TabStripPosition.Bottom => Dock.Bottom,
            _ => Dock.Left,
        });
        _tabStrip.SetPosition(position);
        _status.ShowMenuButton = position == TabStripPosition.Hidden;
    }

    /// <summary>Moves the strip in every window, optionally saving "tabPosition" to config.json.</summary>
    private static void SetTabPositionEverywhere(TabStripPosition position, bool persist)
    {
        Config.TabPosition = position.ToString().ToLowerInvariant();
        foreach (MainWindow window in Windows)
        {
            window.ApplyTabPosition(position);
        }

        if (persist)
        {
            AppConfig.SaveStringSetting("tabPosition", Config.TabPosition);
        }
    }

    /// <summary>Right-click menu of one workspace tab.</summary>
    private ContextMenu BuildWorkspaceTabMenu(int index)
    {
        ContextMenu menu = new();
        bool vertical = _tabStrip.Orientation == Avalonia.Layout.Orientation.Vertical;

        MenuItem Item(string header, Action<Workspace> action, bool enabled = true)
        {
            MenuItem item = new() { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => WithWorkspace(index, action);
            return item;
        }

        menu.Items.Add(Item("Rename Tab\u2026", ws => _ = RenameWorkspaceAsync(ws)));
        menu.Items.Add(Item(vertical ? "Move Up" : "Move Left", ws => MoveWorkspace(ws, index - 1), index > 0));
        menu.Items.Add(Item(vertical ? "Move Down" : "Move Right", ws => MoveWorkspace(ws, index + 1), index < _workspaces.Count - 1));
        menu.Items.Add(Item("Copy File Path", ws => _ = Clipboard?.SetTextAsync(ws.Path)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Close Tab", CloseWorkspace));
        return menu;
    }

    // ----- Workspaces menu ------------------------------------------------------

    /// <summary>New Workspace..., Open Workspace File..., Open Recent (menu and "+").</summary>
    private List<MenuItem> WorkspaceFileItems()
    {
        MenuItem create = new() { Header = "New Workspace\u2026" };
        create.Click += async (_, _) => await PickNewWorkspaceAsync();
        MenuItem open = new() { Header = "Open Workspace File\u2026" };
        open.Click += async (_, _) => await PickWorkspaceFileAsync();

        MenuItem recent = new() { Header = "Open Recent" };
        List<string> paths = [NamedLayouts.PathFor(null), .. NamedLayouts.List().Select(n => NamedLayouts.PathFor(n))];
        foreach (string path in paths.Where(p => File.Exists(p) || SessionFile.SamePath(p, NamedLayouts.PathFor(null))))
        {
            bool isOpen = FindOpenWorkspace(path) is not null;
            MenuItem item = new()
            {
                Header = SessionFile.DefaultLabel(path) + (isOpen ? "   (open)" : string.Empty),
            };
            ToolTip.SetTip(item, path);
            item.Click += async (_, _) => await OpenWorkspaceFileAsync(path);
            recent.Items.Add(item);
        }

        recent.IsEnabled = recent.Items.Count > 0;
        return [create, open, recent];
    }

    /// <summary>Asks where to create a new workspace file (save dialog, starts in layouts/).</summary>
    private async Task PickNewWorkspaceAsync()
    {
        try
        {
            Directory.CreateDirectory(NamedLayouts.LayoutsDir);
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(NamedLayouts.LayoutsDir);
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "New Workspace",
                SuggestedStartLocation = start,
                SuggestedFileName = Path.GetFileName(NewWorkspacePath()),
                DefaultExtension = "json",
                FileTypeChoices = [WorkspaceFileType],
                ShowOverwritePrompt = true,
            });
            if (file?.TryGetLocalPath() is { } path)
            {
                await NewWorkspaceAsync(path);
                return;
            }
        }
        catch (Exception ex)
        {
            _status.ShowMessage($"couldn't create workspace: {ex.Message}");
        }

        ActiveTab()?.Active?.Focus();
    }

    /// <summary>Asks for an existing workspace file to open as a tab.</summary>
    private async Task PickWorkspaceFileAsync()
    {
        try
        {
            Directory.CreateDirectory(NamedLayouts.LayoutsDir);
            IStorageFolder? start = await StorageProvider.TryGetFolderFromPathAsync(NamedLayouts.LayoutsDir);
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Workspace File",
                SuggestedStartLocation = start,
                AllowMultiple = true,
                FileTypeFilter = [WorkspaceFileType, FilePickerFileTypes.All],
            });
            foreach (IStorageFile file in files)
            {
                if (file.TryGetLocalPath() is { } path)
                {
                    await OpenWorkspaceFileAsync(path);
                }
            }

            if (files.Count > 0)
            {
                return;
            }
        }
        catch (Exception ex)
        {
            _status.ShowMessage($"couldn't open workspace: {ex.Message}");
        }

        ActiveTab()?.Active?.Focus();
    }

    private static readonly FilePickerFileType WorkspaceFileType = new("Workspace (*.json)")
    {
        Patterns = ["*.json"],
        MimeTypes = ["application/json"],
    };
}
