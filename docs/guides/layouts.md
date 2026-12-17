---
sidebar_position: 1
title: Layouts
---

# Layouts

A **layout** is a named tree of split panes. Each
[workspace](/docs/guides/workspaces) (one tab in the tab strip) can hold
several layouts, but shows only one at a time; switching between the
layouts of a workspace is done in the strip (the layouts are listed under
the shown workspace), from **☰ → Workspace**, or with the shortcuts.

## Switching Layouts

- Click a layout under the workspace in the strip (or a chip in the layout
  bar when the strip is at the top or bottom), use **☰ → Workspace →
  Switch Layout**, or press `Alt+1..9` to jump straight to layout *N*
- **Next Layout** / **Previous Layout** (`Ctrl+PgDn` / `Ctrl+PgUp`) cycle
  through open layouts
- `Ctrl+Shift+PgUp` / `Ctrl+Shift+PgDn` move the active layout up or down in
  the list (its position, not its content)

A layout you switch away from **keeps running in the background**: any
process inside its panes keeps executing. Switching back shows it exactly
as you left it.

## Creating and Managing Layouts

- **New Layout…** (`Ctrl+Shift+T`) adds a new, empty layout with one pane
- **Rename Layout…** renames the active layout
- **Close Layout** closes the active layout (and every pane in it)

## Saved Layouts

- **Save Layout As…** writes the current layout's pane tree, splits, and
  per-pane startup configuration to `layouts/NAME.json`
- **Open Saved Layout** loads a saved layout back in as a new, running
  layout in the current window
- **Delete Saved Layout** removes a `layouts/NAME.json` file after asking
  for confirmation (there's no undo)

Saved layouts are independent snapshots: editing (and resaving) one does
not affect any layout already open from it, and vice versa.

## Workspaces

The layouts belong to the workspace whose tab is shown; each workspace
file keeps its own. To keep separate sets of layouts (for example one per
project), open or create more workspaces as tabs: see
[Workspaces and Tabs](/docs/guides/workspaces). `--workspace NAME` (or
`-w NAME`) still starts a separate instance bound to `layouts/NAME.json`.

## See Also

- [Workspaces and Tabs](/docs/guides/workspaces) — the tab strip, one tab
  per workspace file
- [Per-Pane Startup](/docs/guides/per-pane-startup) — what each pane in a
  layout runs
- [Files and Paths](/docs/reference/files-and-paths) — where
  `workspace.json` and `layouts/` live
- [Layout File Format](/docs/reference/layout-file-format) — the JSON
  structure of a saved layout
