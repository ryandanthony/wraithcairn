#!/usr/bin/env bash
# Workspace tabs driven like a person would: real mouse clicks, a real drag
# and Ctrl+Tab (XTest) on an isolated X server. Starts on a session.json
# with three workspace tabs (strip on the left), then checks what the app
# writes back to session.json, plus a screenshot of the strip.
# Needs an X server on $DISPLAY_TEST (default :99), e.g. `Xvfb :99 &`.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

display="${DISPLAY_TEST:-:99}"
work="$(mktemp -d "${JCODE_SCRATCH_DIR:-/tmp}/wc-tabs.XXXXXX")"
cfg="$work/wraithcairn"
mkdir -p "$cfg/layouts"
printf '{\n  "showSplash": false,\n  "useGhosttyConfig": false\n}\n' >"$cfg/config.json"
cat >"$cfg/session.json" <<'JSON'
{
  "windows": [
    {
      "workspaces": [
        { "path": "layouts/alpha.json" },
        { "path": "layouts/beta.json" },
        { "path": "layouts/gamma.json" }
      ],
      "activeWorkspace": 0,
      "width": 1200,
      "height": 800
    }
  ]
}
JSON
abs_bin="$PWD/bin/Release/net10.0/wraithcairn"
export XDG_CONFIG_HOME="$work" WRAITHCAIRN_CONFIG_DIR="$cfg" WRAITHCAIRN_NO_DESKTOP=1
(cd /tmp && DISPLAY="$display" exec "$abs_bin" >"$work/app.log" 2>&1 </dev/null) &
app=$!
trap 'kill "$app" 2>/dev/null || true' EXIT
sleep "${TABS_WAIT:-8}"

fail=0
x() { DISPLAY="$display" python3 scripts/xtest-type.py "$@"; }
shot() { sleep "${2:-1}"; DISPLAY="$display" python3 scripts/x-shot.py "$work/$1.png"; }
session() { # python expression over w (first window of session.json) -> printed
  python3 -c "import json,sys; s=json.load(open(sys.argv[1])); w=s['windows'][0]; print($1)" "$cfg/session.json"
}
order() { session "','.join(p['path'].split('/')[-1][:-5] for p in w['workspaces'])"; }
active() { session "w['workspaces'][w['activeWorkspace']]['path'].split('/')[-1][:-5]"; }
expect() { # label got want
  if [ "$2" = "$3" ]; then echo "ok   $1 ($2)"; else echo "FAIL $1: got $2, want $3"; fail=1; fi
}

# Left strip: tabs are 28 px rows under the 32 px menu bar.
row() { echo $((32 + 14 + 28 * $1)); }
shot 0-start 0

# Click the third tab (gamma); the autosave writes the active tab.
x "click:60,$(row 2)"
sleep 6.5
expect "click shows tab" "$(active)" gamma

# Drag gamma above alpha: the new order is saved straight away.
x "drag:60,$(row 2),60,$(($(row 0) - 10))"
sleep 1
expect "drag reorders" "$(order)" gamma,alpha,beta
shot 1-dragged

# Ctrl+Tab from the terminal: next tab (alpha), saved by the autosave.
x "click:700,400" "ctrl+Tab"
sleep 6.5
expect "ctrl+tab next" "$(active)" alpha

# The strip is drawn: the active tab is lighter than the empty strip below.
python3 - "$work/1-dragged.png" <<'PY' || fail=1
import sys
from PIL import Image
img = Image.open(sys.argv[1]).convert("RGB")
tab = img.getpixel((120, 46))
empty = img.getpixel((120, 600))
ok = sum(tab) > sum(empty) + 20
print(("ok  " if ok else "FAIL") + f" active tab highlighted (tab {tab} vs strip {empty})")
sys.exit(0 if ok else 1)
PY

echo "workdir: $work"
if [ "$fail" = 0 ]; then echo "RESULT workspace_tabs_e2e=PASS"; else echo "RESULT workspace_tabs_e2e=FAIL"; fi
exit "$fail"
