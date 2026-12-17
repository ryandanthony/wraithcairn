---
sidebar_position: 1
title: Keyboard Shortcuts
---

# Keyboard Shortcuts

Every shortcut below is also in the **☰** menu at the top of the
workspace strip (groups **Shell**, **Edit**, **View**, **Workspace**,
**Pane**, **Help**). With the strip hidden (`"tabPosition": "hidden"`) the
☰ button sits at the left of the status bar.

| Shortcut | Action |
|---|---|
| `Ctrl+Shift+T` | New layout |
| `Ctrl+Shift+N` | New window |
| `Ctrl+Shift+W` | Close pane (closes the layout if it's the last pane) |
| `Ctrl+Shift+O` | Split right |
| `Ctrl+Shift+E` | Split down |
| `Ctrl+Alt+Shift+O` | Split left |
| `Ctrl+Alt+Shift+E` | Split up |
| `Alt+Arrows` | Move focus between panes |
| `Ctrl+Alt+Arrows` | Resize split |
| `Ctrl+Shift+Z` | Zoom pane |
| `Ctrl+Shift+=` | Equalize splits |
| `Ctrl+Shift+P` | Configure pane (folder, program, args) |
| `Ctrl+Shift+R` | Restart pane |
| `Ctrl+Shift+C` | Copy selection (also `Ctrl+Insert`) |
| `Ctrl+Shift+V` | Paste (also `Shift+Insert`) |
| `Ctrl+Shift+F` | Find (`Enter` next, `Shift+Enter` previous, `Esc` close) |
| `Ctrl+Shift+K` | Clear scrollback |
| `Ctrl+Shift+I` | Voice input on/off for the active pane (offline, see [Voice Input](/docs/guides/voice-input)) |
| `Ctrl+Shift+J` | Jump to the next pane that needs you (blocked, then failed, then done; in any workspace or layout) |
| `Ctrl+Tab` | Next workspace tab |
| `Ctrl+Shift+Tab` | Previous workspace tab |
| `Ctrl+PgUp` | Previous layout |
| `Ctrl+PgDn` | Next layout |
| `Ctrl+Shift+PgUp` | Move active layout up in the list |
| `Ctrl+Shift+PgDn` | Move active layout down in the list |
| `Alt+1..9` | Switch to layout *N* |
| `Ctrl+=` | Bigger text |
| `Ctrl+-` | Smaller text |

Plain `Ctrl+C`, `Ctrl+V`, `Ctrl+X` and `Ctrl+A` are never taken by
wraithcairn: they always go to the running program (interrupt, literal-next,
and so on), even when text is selected.

**macOS:** every `Ctrl+Shift+…` shortcut also works as `Cmd+Shift+…`
(for example `Cmd+Shift+I` for voice input), since Command is where Mac
keyboards put the key PC keyboards call Ctrl. `Cmd+C` / `Cmd+V` copy and
paste.

## Mouse

| Action | Effect |
|--------|--------|
| Drag a pane's header bar onto another pane | Swap the two panes (`Esc` cancels) |
| Click a header bar | Focus that pane |
| Double-click a header bar | Zoom / unzoom that pane |
| Right-click a pane or its header | Pane menu |
| Click a workspace tab | Show that workspace |
| Drag a workspace tab along the strip | Reorder the tabs (`Esc` cancels) |
| Double-click a workspace tab | Rename the tab |
| Middle-click a workspace tab, or its `×` | Close the tab |
| Right-click a workspace tab | Tab menu (rename, move, copy path, close) |
| `+ New workspace` in the strip | New workspace / open a workspace file |
| Click a layout under the shown workspace | Show that layout (right-click: rename, save as, close) |
| `☰` at the top of the strip | Menu with every command |
| Click the counts in the status bar | List of panes with a status; `↑↓` select, `Enter` jump, `Esc` close |
| Hover the right of the status bar | Engine, shell and workspace file |

## See Also

- [Workspaces and Tabs](/docs/guides/workspaces)
- [Layouts](/docs/guides/layouts)
- [Splits and Panes](/docs/guides/splits-and-panes)
- [Per-Pane Startup](/docs/guides/per-pane-startup)
