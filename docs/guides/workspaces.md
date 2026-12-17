---
sidebar_position: 0
title: Workspaces and Tabs
---

# Workspaces and Tabs

A **workspace** is a workspace file: a set of [layouts](/docs/guides/layouts),
each a tree of split panes. Every workspace you open gets its own **tab** in
the tab strip, labelled with the workspace's name. A window can hold any
number of workspace tabs; click one to show it. Workspaces you aren't
looking at keep running in the background, exactly like hidden layouts.

```
Window
└── workspace tabs (the tab strip)      one per workspace file
    └── layouts (listed under the workspace, Alt+1..9) inside the shown workspace
        └── panes
```

## The Tab Strip

The strip sits on the left by default and is always shown, even with a
single workspace. At the top is the **☰** button with every command; below
it the workspaces, and under the shown workspace its layouts (when it has
more than one), each with a badge when something in it reports a status.
With the strip at the top or bottom, workspaces are tabs and the layouts
are a row of chips under them. Move it with **☰ → View → Tab Position**
(Left, Right, Top, Bottom, or Hidden) or the `tabPosition` setting in
`config.json`; the change applies to every window straight away. While it
is hidden, the ☰ button sits at the left of the status bar.

| Mouse | Effect |
|---|---|
| Click a tab | Show that workspace |
| Drag a tab along the strip | Reorder it (a marker shows where it lands, `Esc` cancels) |
| Double-click a tab | Rename the tab |
| Middle-click a tab, or its `×` | Close the tab |
| Right-click a tab | Rename, Move, Copy File Path, Close |
| **+ New workspace** at the end of the strip | New workspace, open a workspace file, or open a recent one |
| Click a layout under the workspace | Show that layout (hover shows its `Alt+N`; right-click: Rename, Save As, Close) |

`Ctrl+Tab` / `Ctrl+Shift+Tab` switch to the next / previous workspace tab.
**☰ → Workspace** has the same actions, plus **Switch Workspace** and
**Switch Layout** lists and **Jump to Next That Needs You**
(`Ctrl+Shift+J`).

## Adding Workspaces

- **New Workspace…** asks where to create a new workspace file (it starts
  in the `layouts/` folder, but any folder works, for example a project's
  own `.wraithcairn.json`). The new tab starts with one shell.
- **Open Workspace File…** opens one or more existing workspace files as
  tabs.
- **Open Recent** lists `workspace.json` (shown as *default*) and every file
  in `layouts/`.

A workspace file can only be open once: opening it again just shows its
tab (even if it is in another window). **New Window** (`Ctrl+Shift+N`)
opens a window with a new workspace (`layouts/workspace-N.json`).

## Names, Closing and Saving

- A tab is labelled with its file name (`workspace.json` shows as
  *default*). **Rename Tab** changes only the label; the file keeps its
  name.
- **Close Tab** saves the workspace file and stops its panes; the file
  stays on disk, so you can open it again later. Closing the last layout
  of a workspace closes its tab (the file is kept, with no layouts left),
  and closing the last tab closes the window.
- Every open workspace file is saved on its own, a few seconds after any
  change, when a window closes, and on exit.

## The Session File

Which workspace files are open, in which window, in what order, with what
label, and which tab is shown, is kept in `session.json` in the config
folder and restored on the next launch. Paths inside the config folder are
stored relative to it.

On the first launch after upgrading there is no `session.json` yet, so
Wraithcairn opens `workspace.json` as the only tab: everything that used to
be restored comes back as before.

## Named Instances

`--workspace NAME` (or `-w NAME`) still starts a separate, isolated
instance on `layouts/NAME.json`. That instance never reads or writes
`session.json`, so it can run next to your normal one. You can open more
workspace tabs in it, but they are not remembered once it exits.

## See Also

- [Layouts](/docs/guides/layouts): the layouts inside a workspace
- [Files and Paths](/docs/reference/files-and-paths): where `session.json`,
  `workspace.json` and `layouts/` live
- [Configuration](/docs/guides/configuration): `tabPosition`
