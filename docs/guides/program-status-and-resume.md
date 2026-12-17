---
sidebar_position: 8
title: Program Status and Resume
---

# Program Status and Resume

wraithcairn implements two terminal protocols from
[Rex](https://www.superlogical.com/rex/docs/build/program-status): one
lets a program say **what it is doing**, the other says **how to bring it
back** after wraithcairn restarts. Programs opt in by printing escape
sequences, so nothing changes for programs that don't.

## Program Status (OSC 7501)

A program reports its state: `idle`, `working` (with optional progress),
`blocked` (waiting on you: approval, a question, or a login), `done`, or
`error`, with a short message.

| Where | What you see |
|---|---|
| Pane header | A tinted chip on the right with the most important record: blocked ‖, error ✗, working ◐ (spinning, with a progress line under the header), done ✓, idle ·. Hover for every record the program reported. |
| Pane card | A warn ring while blocked and an error ring after a failure, until you press a key in the pane. |
| Workspace strip | A badge on each layout you can't see (layouts are listed under the shown workspace) and on each other workspace that has something to report. |
| Status bar | Counts across every workspace: **‖ needs you**, **✗ failed**, **◐ working**, **✓ done**, or **✓ all quiet**. Click them for the list of panes, grouped, with where each one is and what it said (`↑↓`, `Enter` jumps there, `Esc` closes). |
| `Ctrl+Shift+J` | Jumps to the next pane that needs you, in any workspace or layout: blocked first, then failed, then done. |

When several records compete, blocked wins over error, then working, done
and idle.

- `working` and `blocked` disappear when the program exits or the shell shows
  its next prompt.
- `done` and `error` stay until you press a key in that pane, so a result
  waits for you even after the program has exited.
- **Clear Status** in the pane's right-click menu hides what the pane shows
  now, including a stuck `working` or `blocked`.

Text from programs is shown as plain text. Invisible formatting characters,
such as right-to-left overrides, are shown as `<U+202E>` and not applied.

Try it from any pane:

```bash
scripts/demo-program-status.sh          # every scenario, one after another
scripts/demo-program-status.sh deploy   # one: brew deploy blocked error progress idle clear hostile query approve
```

Start a scenario, then switch to another layout or workspace to see the
badge and the status bar counts.

From your own scripts:

```bash
status() { printf '\e]7501;state=%s:msg=%s\e\\' "$1" "$(printf '%s' "$2" | base64 | tr -d '\n')"; }
status working "Syncing photos"
rsync -a ~/Photos backup:/photos && status done "Photos synced" || status error "rsync failed"
```

## Program Resume (OSC 7577)

Each pane gets its own random `OSC7577_TOKEN` in its environment. A program
that knows how to come back, such as an editor with a session file or an
agent with a session id, reports its resume command, signed with that
token. When wraithcairn restores the workspace, the pane runs that command
again.

What wraithcairn does with a report:

- **Checks it.** The signature (`mac`) and the time (within 60 seconds) are
  verified first. Reports that fail either check are ignored. The program
  must be running as you and inside that pane. Text that is merely printed
  can't create a record, because it doesn't know the token. That covers
  `cat`, logs, and output from `ssh`.
- **Keeps it** per workspace file in `resume/` under the config folder. The
  folder and files are private: mode 0700 for the folder, 0600 for the files.
  The record is saved the moment it changes.
- **Drops it** when:
  - the program exits on its own (after a 2 second grace, so a program that
    dies just before wraithcairn quits still comes back),
  - the program sends `clear`,
  - you close the pane, layout or workspace tab.

  Quitting wraithcairn keeps it.
- **Resumes it** on restore:
  - A pane resumes at most one record, preferring a parent program's record
    over its child's.
  - If the program was the pane's first process, it starts as that again.
    Otherwise wraithcairn types it at the shell's first prompt, after your
    startup files have run, so you can suspend it and land back in your
    shell. This works with bash, zsh and fish.
  - Each argument reaches the program exactly as reported, through a private
    one-shot file and never as shell code. The program is looked up on
    `PATH`, so aliases and functions with the same name don't run in its
    place.
- **Doesn't retry.** A resume that fails isn't tried again. That includes a
  command that couldn't start, or a crash right after starting it. Records
  that are skipped:
  - another user's record,
  - a record whose reported `cwd` no longer exists.

  wraithcairn running as root doesn't offer the protocol at all.

The `resumePrograms` setting in `config.json`:

| Value | Effect |
|---|---|
| `"always"` (default) | Resume every pane's program on restore. |
| `"ask"` | Show a bar under each pane's header, such as "⟲ Resume `nvim -S …` in ~/code", with **Resume** and **Skip**. With two or more panes asking, a band above the panes offers **Resume all** and **Skip all**, and the status bar counts them as "⟲ N to resume". |
| `"off"` | No token is set, so programs don't report and nothing is resumed. |

A pane whose program would come back shows `⟲` in its header (hover for the
command). After it came back the header shows `↻ resumed` for a few
seconds. **⟲ Don't Resume This Program** in the pane's right-click menu (or
**☰ > Pane**) forgets it and ignores its further reports until the pane
starts a new session.

Try it:

```bash
scripts/demo-program-resume.sh program mywork   # a resumable program: quit wraithcairn, start it again
scripts/demo-program-resume.sh invalid          # reports that must be ignored or rejected
scripts/demo-program-resume.sh records          # what wraithcairn stored
```

`program` prints `RESUMED` when it comes back. Ctrl+C ends it on purpose. It
then sends `clear`, so it isn't resumed. Start wraithcairn with
`WRAITHCAIRN_TRACE=1` to see each report's outcome on its console.

A minimal reporter in bash. The token only goes to `sha256sum` on stdin:

```bash
b64() { printf '%s' "$1" | base64 | tr -d '\n'; }
body="pid=$$:time=$(date +%s):argv=$(b64 nvim),$(b64 -S),$(b64 "$HOME/.local/state/nvim/s.vim"):cwd=$(b64 "$PWD")"
mac=$(printf '%s:%s' "$body" "$OSC7577_TOKEN" | sha256sum | cut -d' ' -f1)
printf '\e]7577;%s:mac=%s\e\\' "$body" "$mac"
```
