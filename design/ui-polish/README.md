# UI polish mockups

Static HTML mockups for the UI polish pass that follows program status
(OSC 7501) and program resume (OSC 7577). Nothing here ships in the app.

- `index.html`: open it in a browser. All concepts on one page, plus today's UI
  for comparison. Press `n` (or add `?clean` to the URL) to hide the yellow callouts.
- `prototype.html`: interactive prototype. Same features in three looks (Quiet, Soft, Pro),
  four themes, side or top tabs, and simulated restarts, deploys and failures. Self-contained.
  URL params for screenshots: `?look=pro&theme=solar&tabs=top&scenario=ask&popup`.
- `mockups.css`: shared styles. Theme colors are CSS variables on `.theme-dark`
  and `.theme-light`.
- `build.py`: regenerates `index.html`. `python3 build.py --png DIR` also renders
  each concept to a PNG with headless Chrome.
- `current-*.png`: screenshots of the UI before this pass.

## Concepts (A to E approved 2026-12-17)

| | Concept | Mockup |
|---|---|---|
| A | Layouts nested under the shown workspace in the side strip, each with a badge. Top/bottom tab positions get a layout chip bar. | 1, 4 |
| B | Status chip on the right of the pane header, 2px progress line, border tint while blocked or failed. | 1 |
| C | Attention summary in the status bar, a grouped list with jump, Ctrl+Shift+A to cycle. | 1, 2 |
| D | ⟲ marks panes that resume after a restart, ↻ resumed chip, restyled ask bar, Resume all / Skip all band. | 1, 3 |
| E | Quieter status bar (context only; engine and paths move to a tooltip). | 1 |
| F | All UI colors derived from the terminal theme (`UiPalette`), needed so B to D work on light themes. | 5 |

## Chosen (2026-12-17)

- Look **2 · Soft**, with the segmented status bar (Pro's structure, Soft's styling).
- Menu **B · One menu button**: no menu bar; a ☰ button at the top of the strip opens all groups.
- Ctrl+Shift+J jumps to the next pane that needs you. Configure Pane keeps Ctrl+Shift+P (no palette for now).

## Decisions taken as defaults

- Side strip keeps nested layouts (A). The chip bar is only for `tabPosition` top/bottom.
- Border tint stays until the pane is acknowledged with a key press, like the status itself.
- No desktop notifications in this pass.
- Engine, shell and path details move from the status bar into its tooltip.
- Jump to the next pane that needs you is **Ctrl+Shift+J** (Ctrl+Shift+A is already select-all).
- Pane frames get rounded corners.

## Implemented

The app now matches the Soft look (`UiPalette.cs`, `Chrome.cs`, `PaneCard.cs`,
`PaneHeader.cs`, `StatusChip.cs`, `WorkspaceTabStrip.cs`, `MenuPanel.cs`,
`StatusBar.cs`, `AttentionPopup.cs`, `FloatingLayer.cs`, `PillButton.cs`,
`ShrinkRow.cs`). Screenshots of the result, all from the same scene as the
prototype:

- `after-mocha.png`, `after-tokyonight.png`, `after-github-light.png`,
  `after-solarized-light.png`: the four themes.
- `after-ask.png`: restart with `"resumePrograms": "ask"` and two programs to resume.
- `after-menu.png`, `after-attention.png`: the ☰ panel and the attention list.

Notes from building it:

- The ☰ panel and the attention list are drawn inside the window
  (`FloatingLayer`), not as popup windows, so their rounded corners and
  shadow need no compositor.
- The blocked glyph ‖ is drawn light: bold, its two strokes merge into a block at 12px.
