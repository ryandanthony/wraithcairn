---
sidebar_position: 2
title: Files and Paths
---

# Files and Paths

All of Wraithcairn's own state lives under one config directory per OS:

| OS | Config directory |
|---|---|
| Linux | `~/.config/wraithcairn/` (or `$XDG_CONFIG_HOME/wraithcairn/`) |
| macOS | `~/Library/Application Support/wraithcairn/` |
| Windows | `%APPDATA%\wraithcairn\` |

Set `WRAITHCAIRN_CONFIG_DIR` to use a different directory (handy for
throwaway test runs; on macOS `XDG_CONFIG_HOME` and `$HOME` don't move
Application Support).

## Files and Folders

| Path | Contents |
|---|---|
| `session.json` | Which workspace files are open as tabs, per window: their order, labels, the shown tab, and window sizes. Not used by `--workspace NAME` instances. See [Workspaces and Tabs](/docs/guides/workspaces). |
| `workspace.json` | The default workspace (tab label *default*): its layouts, splits, ratios, and per-pane working directory + startup. |
| `layouts/NAME.json` | Workspace files created with **New Workspace…**, saved layouts written by **Save Layout As...** (loaded by **Open Saved Layout**), and the workspace file used by `--workspace NAME`. Same format; any can be opened as a tab. |
| `config.json` | App settings (see [Configuration](/docs/guides/configuration)). Watched: theme changes apply live. |
| `themes/` | Downloaded color themes, one Ghostty-format file per theme (see [Themes](/docs/guides/themes)). |
| `theme-catalog.json` | Cached copy of the online theme list, so the Themes dialog works offline. |
| `models/` | The speech model for [voice input](/docs/guides/voice-input), downloaded on first use (about 71 MB). Moved with `voiceModelsDir`. |
| `resume/` | [Program resume](/docs/guides/program-status-and-resume) records (OSC 7577), one `NAME-HASH.json` per workspace file. Folder 0700, files 0600: a record is a command run later as you. Also short-lived `run-*.args` files a resuming shell reads once and deletes. |
| `scrollback/` | Per-pane scrollback files (`{paneId}.vt`), only written when `restoreScrollback` is enabled. `workspace.json` uses the folder itself, `layouts/NAME.json` uses `scrollback/NAME/`, a workspace file elsewhere `scrollback/NAME-HASH/`. |

## Save Timing

Every open workspace file, and `session.json`, is saved:

- 5 seconds after any layout change
- when a window closes
- on exit, `SIGTERM`, or `SIGINT`

## Ghostty Config

Wraithcairn also reads (but never writes) Ghostty's own config file as a
base settings layer:

| OS | Path |
|---|---|
| Linux / macOS | `~/.config/ghostty/config` |

See [Configuration](/docs/guides/configuration) for how it layers with
`config.json`.

## App Icon

The window/taskbar icon comes from `assets/icon-256.png` in the
repository, and the Windows executable icon from `assets/icon.ico`. These
are build-time assets, not user-configurable.
