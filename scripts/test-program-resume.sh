#!/usr/bin/env bash
# Program resume (OSC 7577) end to end, like a person would: run a program
# that reports how to resume itself, quit wraithcairn (SIGTERM, as at
# logout), start it again with resumePrograms "ask", click Resume on the
# bar, and check the program runs again with its reported arguments.
# Screenshots of each step land in the work folder.
# Needs an X server on $DISPLAY_TEST (default :99), e.g. `Xvfb :99 &`.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

display="${DISPLAY_TEST:-:99}"
work="$(mktemp -d "${JCODE_SCRATCH_DIR:-/tmp}/wc-resume.XXXXXX")"
cfg="$work/wraithcairn"
mkdir -p "$cfg"
printf '{\n  "showSplash": false,\n  "useGhosttyConfig": false,\n  "resumePrograms": "ask"\n}\n' >"$cfg/config.json"
abs_bin="$PWD/bin/Release/net10.0/wraithcairn"
demo="$PWD/scripts/demo-program-resume.sh"
label="e2e-$$"
export XDG_CONFIG_HOME="$work" WRAITHCAIRN_CONFIG_DIR="$cfg" WRAITHCAIRN_NO_DESKTOP=1 WRAITHCAIRN_TRACE=1

fail=0
app=
start() { (cd /tmp && DISPLAY="$display" exec "$abs_bin" >>"$work/app.log" 2>&1 </dev/null) & app=$!; sleep "${RESUME_WAIT:-8}"; }
stop() { kill -TERM "$app" 2>/dev/null; wait "$app" 2>/dev/null; }
trap 'kill "$app" 2>/dev/null; pkill -f "demo-program-resume.sh program $label" 2>/dev/null; true' EXIT
x() { DISPLAY="$display" python3 scripts/xtest-type.py "$@"; }
shot() { sleep "${2:-1}"; DISPLAY="$display" python3 scripts/x-shot.py "$work/$1.png"; }
expect() { if [ "$2" = "$3" ]; then echo "ok   $1"; else echo "FAIL $1: got $2, want $3"; fail=1; fi; }
running() { pgrep -f "demo-program-resume.sh program $label$1" >/dev/null && echo yes || echo no; }

# 1. A program reports how to resume itself.
start
x "click:700,400" "text:$demo program $label" Return
sleep 3
shot 1-reported 0
expect "program runs" "$(running "")" yes
expect "record saved (0600)" "$(stat -c %a "$cfg"/resume/*.json 2>/dev/null)" 600

# 2. Quit as at logout: the program gets SIGHUP and exits without clear.
stop
sleep 1
expect "program ended with the terminal" "$(running "")" no

# 3. Start again: "ask" shows a Resume bar; click Resume.
start
shot 2-ask-bar 0
# The bar sits under the pane header; the app traces where its Resume
# button is on screen (RESUME_X / RESUME_Y override).
at=$(grep -o 'resume_bar button=[0-9-]*,[0-9-]*' "$work/app.log" | tail -1 | cut -d= -f2)
echo "Resume button at ${at:-unknown}"
x "click:${RESUME_X:-${at%,*}},${RESUME_Y:-${at#*,}}"
sleep 3
shot 3-resumed 0
expect "resumed with --resumed" "$(running " --resumed")" yes

# 4. Ctrl+C ends it on purpose: it sends clear, nothing to resume next time.
x "ctrl+c"
sleep 3
expect "record cleared" "$(ls "$cfg"/resume/*.json 2>/dev/null | wc -l | tr -d ' ')" 0
stop

echo "screenshots: $work"
exit $fail
