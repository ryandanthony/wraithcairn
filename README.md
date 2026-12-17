# wraithcairn

Docs: https://ryandanthony.github.io/wraithcairn/

A cross-platform split-pane terminal built with Avalonia on top of the
[RoyalTerminal](https://www.nuget.org/packages/RoyalApps.RoyalTerminal.Avalonia)
NuGet packages, which wrap Ghostty's native `libghostty-vt` VT engine.

A window has one **tab per workspace file** (a strip on the left by default;
top, bottom or right also work). Each workspace holds named **layouts** (a
set of split panes) and shows one at a time. Each pane can start in its own folder and run its own
program with arguments. Everything restores on the next launch.

> [!NOTE]
> **This project was developed 100% by AI.** Every line of code, the docs,
> the build and release pipelines were written by AI coding agents, directed
> and reviewed for behaviour by a human. The goal was a working tool I
> actually wanted to use, so the outcome took priority over code quality:
> expect pragmatic, unpolished code rather than an example of best practice.

## Install

Linux and macOS:

```bash
curl -fsSL https://ryandanthony.github.io/wraithcairn/install | bash
```

Windows (PowerShell):

```powershell
irm https://ryandanthony.github.io/wraithcairn/install.ps1 | iex
```

Picks the right build for your OS and CPU (x64 or arm64), verifies its
SHA-256 and installs it for your user. Re-run to update. Options, uninstall
and manual downloads:
[Installation docs](https://ryandanthony.github.io/wraithcairn/docs/getting-started/installation).
The scripts live in `website/static/` and are published with the docs site.

## Build & run

Requires the .NET 10 SDK.

```bash
dotnet run
```

Local self-contained Linux build, a single `wraithcairn` executable in
`~/temp/wraithcairn-single` (`--folder` for the classic folder build in
`~/temp/wraithcairn`):

```bash
./scripts/publish-local.sh
```

## Layouts

A workspace with more than one layout lists them under its name in the
strip (a chip bar under the tabs when the strip is at the top or bottom).
Switch there, or from **☰ > Workspace**:

- click a layout, press `Alt+1..9`, or use **Switch Layout**
- **Next / Previous Layout** (`Ctrl+PgDn` / `Ctrl+PgUp`)
- **New Layout** (`Ctrl+Shift+T`), **Rename Layout**, **Close Layout**
- **Save Layout As** writes the current layout to `layouts/NAME.json`;
  **Open Saved Layout** loads it back as a new layout in this window

Layouts you switch away from keep running in the background.
`--workspace NAME` starts an instance bound to a named workspace file.

## Workspace tabs

Each open workspace file is a tab, labelled with its name. Add one with
**☰ > Workspace > New Workspace** (creates a file) or **Open Workspace File**,
or **+ New workspace** in the strip. Click to switch (`Ctrl+Tab` /
`Ctrl+Shift+Tab`), drag to reorder, double-click to rename, middle-click
to close. **☰ > View > Tab Position** (or `"tabPosition"` in `config.json`:
`left`, `right`, `top`, `bottom`, `hidden`) moves the strip. The open tabs,
their order and labels are kept in `session.json`.

## Per-pane startup

**☰ > Pane > Configure Pane** (`Ctrl+Shift+P`, or right-click a pane) sets a
pane's start folder, program and arguments, and whether the program runs
inside the shell or as the pane's own process. Stored on the pane in the
layout JSON:

```json
"startup": {
  "directory": "~/code/app",
  "command": "npm",
  "args": ["run", "dev"],
  "runInShell": true
}
```

`Ctrl+Shift+R` restarts a pane from its startup config.

## Configuration

Settings layer in this order (later wins):

1. built-in defaults
2. `~/.config/ghostty/config`: font-family, font-size, theme, colours,
   copy-on-select (Ghostty themes are found by name)
3. `~/.config/wraithcairn/config.json`: `fontFamily`, `fontSize`, `theme`,
   `copyOnSelect`, `shell`, `restoreLayout`, `restoreScrollback`,
   `useGhosttyConfig`, `showSplash` (startup splash while the layout loads),
   `voiceModelsDir`, `voiceInputDevice`, `voiceIdleStopSeconds`,
   `voiceLiveTyping`

### Voice input

**Ctrl+Shift+I** (or **☰ > Pane > Voice Input**) dictates into the active pane,
fully offline: [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)
streaming recognition plus OpenAL Soft for the microphone, on Linux, macOS
and Windows. The first use downloads the speech model (Kroko English, ~71
MB, SHA-256 pinned) with a progress bar, automatic resume/retry and Try
Again, into `models/` next to `config.json` (`voiceModelsDir` moves it).
Words are typed as you speak (corrected in place as the phrase firms up;
`voiceLiveTyping: false` types each phrase when you pause), never with
Enter. Headless:
`wraithcairn voice --status | --download | --devices | --transcribe F.wav
| --listen`. See `docs/guides/voice-input.md`.

### Updating

`wraithcairn update` (or **☰ > Help > Check for Updates...**) installs the
latest GitHub release for this OS/CPU, verified against `SHA256SUMS`, in
place. `update --check` only reports (exit 10 = update available).

### Themes

**☰ > View > Themes...** lists the 800+ themes built into Ghostty, published on
the docs site (`website/static/themes/`, generated by
`scripts/sync-ghostty-themes.py`). Selecting one previews it on every pane;
Apply downloads it to `~/.config/wraithcairn/themes/`, saves `"theme"` in
`config.json` (comments kept), and repaints everything without a restart.
**Download All** fetches the whole set. Headless: `--download-themes`,
`--list-themes`, `--set-theme NAME`. Hand edits to `config.json` or the
Ghostty config are picked up live too.

Shell integration (OSC 7 cwd, OSC 133 prompts) is injected for bash, zsh,
fish and PowerShell without editing your dotfiles.

## Files

Under `~/.config/wraithcairn/` (Linux/macOS) or `%APPDATA%\wraithcairn\`
(Windows):

| File | Contents |
|---|---|
| `session.json` | open workspace tabs per window, their order, labels, window sizes |
| `workspace.json` | the default workspace: layouts, splits, ratios, per-pane cwd + startup |
| `layouts/NAME.json` | saved layouts |
| `config.json` | app settings |
| `themes/` | downloaded themes (Ghostty format, one file per theme) |
| `models/` | voice input speech model (downloaded on first use; `voiceModelsDir`) |
| `scrollback/` | per-pane scrollback (only with `restoreScrollback`) |

Saved 5 s after layout changes, on window close, and on exit/SIGTERM/SIGINT.

## Keyboard shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+Shift+T` | New layout |
| `Ctrl+Shift+N` | New window |
| `Ctrl+Shift+W` | Close pane (closes the layout if it's the last pane) |
| `Ctrl+Shift+O` / `Ctrl+Shift+E` | Split right / down |
| `Ctrl+Alt+Shift+O` / `Ctrl+Alt+Shift+E` | Split left / up |
| `Alt+Arrows` | Move focus between panes |
| `Ctrl+Alt+Arrows` | Resize split |
| `Ctrl+Shift+Z` | Zoom pane |
| `Ctrl+Shift+=` | Equalize splits |
| `Ctrl+Shift+P` | Configure pane (folder, program, args) |
| `Ctrl+Shift+R` | Restart pane |
| `Ctrl+Shift+C` / `Ctrl+Shift+V` | Copy selection / paste (plain `Ctrl+C` / `Ctrl+V` always go to the program) |
| `Ctrl+Shift+F` | Find (Enter next, Shift+Enter prev, Esc close) |
| `Ctrl+Shift+K` | Clear scrollback |
| `Ctrl+Shift+I` | Voice input on/off for the active pane (offline) |
| `Ctrl+Shift+J` | Jump to the next pane that needs you |
| `Ctrl+PgUp` / `Ctrl+PgDn` | Previous / next layout |
| `Alt+1..9` | Switch to layout N |
| `Ctrl+=` / `Ctrl+-` | Bigger / smaller text |

On macOS every `Ctrl+Shift+…` shortcut also works as `Cmd+Shift+…`.

All of these are also in the **☰** menu at the top of the workspace strip
(Shell, Edit, View, Workspace, Pane, Help). There is no menu bar.

## Pane header bar

Each pane is a rounded card with a slim bar on top: title and context on
the left (current folder, the running command `▶`, a failed exit code `✗`,
the configured startup program `⚙`), and on the right the program's status
chip, `⟲` when its program would come back after a restart, and
`↻ resumed` for a few seconds after it did. The focused card has an accent
ring; a pane that needs you (blocked) or failed keeps a warn or error ring
until you press a key in it. Drag the bar onto another pane to swap
the two (Esc cancels). Click to focus, double-click to zoom, right-click for
the pane menu.

## Program status and resume

wraithcairn speaks Rex's [Program Status](https://www.superlogical.com/rex/docs/build/program-status)
(OSC 7501) and [Program Resume](https://www.superlogical.com/rex/docs/build/program-resume)
(OSC 7577) protocols. A program's state (working, blocked, done, error)
shows as a chip in its pane header, as a badge on workspaces and layouts
you can't see, and as counts in the status bar (click them for the list,
or `Ctrl+Shift+J` to jump to the next pane that needs you). `done`/`error` stay until you press a
key in the pane. Programs that report a resume command (signed with the
pane's `OSC7577_TOKEN`) come back when the workspace is restored
(`"resumePrograms"`: `always` (default), `ask`, `off`). Try
`scripts/demo-program-status.sh` and `scripts/demo-program-resume.sh program`.
See [docs/guides/program-status-and-resume.md](docs/guides/program-status-and-resume.md).

## Self-test

`--selftest` builds a layout, checks the Ghostty engine, GPU, search,
splits, header bars, pane swap (including a synthetic header drag), layout
switching and save/open, workspace tabs (open, click, drag-reorder, tab
positions), saves, and exits. A second run checks restore.
Output is `SELFTEST key=value` lines. CI runs it twice headless (see
`.github/workflows/ci.yml`). It overwrites `workspace.json` and `session.json`, so locally use
`scripts/selftest-isolated.sh [runs] [restore]`, which points
`XDG_CONFIG_HOME` at a throwaway copy of your config.
`WRAITHCAIRN_TRACE=1` prints shell-integration events.
`WRAITHCAIRN_WAYLAND=1` uses Avalonia's native Wayland backend (experimental
in Avalonia 12.1) instead of XWayland. It falls back to X11 when no Wayland
compositor is reachable.

`--dump-panes` restores the layout, prints each pane's startup, cwd and
last screen lines, and exits without saving.

## Publishing

`.github/workflows/release.yml` publishes on every push to `main` for
linux-x64, linux-arm64, win-x64, win-arm64, osx-arm64 and osx-x64. Each
build is one self-contained executable. Native libraries (libghostty-vt,
Skia, HarfBuzz) are bundled and self-extract on first run to the .NET
bundle cache (`~/.net/wraithcairn/`, or `$DOTNET_BUNDLE_EXTRACT_BASE_DIR`).

The SDK normally leaves `libSystem.Native` out of single-file bundles
because the host links it statically, but RoyalTerminal's Unix PTY code
P/Invokes it by name. The `KeepSystemNativeInSingleFile` target in
`wraithcairn.csproj` puts it back. CI checks the single-file build with
`--selftest`.

## License

MIT

Voice input bundles [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx)
and ONNX Runtime (Apache-2.0 / MIT) and loads
[OpenAL Soft](https://github.com/kcat/openal-soft) (LGPL-2.0-or-later) as a
separate shared library. The speech model it downloads is
[Kroko ASR](https://huggingface.co/Banafo/Kroko-ASR) (CC-BY-SA 4.0).
