#!/usr/bin/env bash
# Demo / manual test for the Program Status Protocol (OSC 7501).
# Run inside a wraithcairn pane and watch the pane header, the workspace
# tab strip (badges on tabs you are not looking at), and the Layouts menu.
#
#   scripts/demo-program-status.sh            all scenarios, one after another
#   scripts/demo-program-status.sh SCENARIO   one of: brew deploy blocked error
#                                             idle clear progress hostile query
#                                             approve (waits for your answer)
#
# Tip: start a scenario, then switch to another workspace tab or layout to
# see the badge roll up. done/error stay until you press a key in the pane.
set -euo pipefail

b64() { printf '%s' "$1" | base64 | tr -d '\n'; }
st() { printf '\e]7501;%s\e\\' "$1"; }
say() { printf '\e[2m# %s\e[0m\n' "$*"; }
pause() { sleep "${DELAY:-2}"; }

scenario_brew() {
  say "brew: working -> blocked(auth) -> working -> done (spec example 'One program')"
  st "state=working:app=brew:msg=$(b64 'Installing updates')"; pause
  st "state=blocked:kind=auth:app=brew:msg=$(b64 'Password required to install updates')"; pause
  st "state=working:app=brew:msg=$(b64 'Installing updates')"; pause
  st "state=done:app=brew:msg=$(b64 'Upgraded 12 packages')"
  say "done: stays until you press a key in this pane"
}

scenario_deploy() {
  say "deploy: root + child records, one blocked child (spec example 'Several records')"
  st "state=working:app=deploy:msg=$(b64 'Deploying v2.4.1')"; pause
  st "state=working:id=us-east:title=$(b64 'US East'):progress=40:msg=$(b64 'Pushing image')"; pause
  st "state=blocked:kind=permission:id=eu-west:title=$(b64 'EU West'):msg=$(b64 'Approve deploy to eu-west (production)?')"; pause
  st "state=done:id=us-east:title=$(b64 'US East'):msg=$(b64 'Healthy')"; pause
  st "state=clear:id=us-east"
  st "state=clear:id=eu-west"; pause
  st "state=done:app=deploy:msg=$(b64 'Deployed to 3 regions')"
}

scenario_blocked() {
  say "blocked with each kind: permission, question, auth"
  st "state=blocked:kind=permission:app=terraform:msg=$(b64 'Apply 3 to add, 1 to change, 0 to destroy?')"; pause
  st "state=blocked:kind=question:app=claude-code:msg=$(b64 'Which branch should I use?')"; pause
  st "state=blocked:kind=auth:app=gh:msg=$(b64 'Token expired, run gh auth login')"; pause
}

scenario_error() {
  say "error: survives the next prompt and process exit"
  st "state=working:app=cargo:msg=$(b64 'Building wraithcairn')"; pause
  st "state=error:app=cargo:msg=$(b64 'error[E0308]: mismatched types')"
}

scenario_progress() {
  say "working with progress 0..100 (header shows %)"
  for p in 0 10 25 40 55 70 85 100; do
    st "state=working:app=rsync:progress=$p:msg=$(b64 "Syncing photos ($p%)")"; sleep 0.5
  done
  st "state=done:app=rsync:msg=$(b64 'Photos synced')"
}

scenario_approve() {
  say "a program waiting on you: blocked until you answer, then done or error"
  st "state=working:app=terraform:msg=$(b64 'Planning')"; pause
  st "state=blocked:kind=permission:app=terraform:msg=$(b64 'Apply 3 to add, 1 to change, 0 to destroy?')"
  local answer
  read -r -p "Apply 3 to add, 1 to change, 0 to destroy? [y/N] " answer
  if [ "$answer" = y ]; then
    st "state=working:app=terraform:msg=$(b64 'Applying')"; pause
    st "state=done:app=terraform:msg=$(b64 'Applied: 3 added, 1 changed')"
  else
    st "state=error:app=terraform:msg=$(b64 'Apply cancelled')"
  fi
}

scenario_idle() {
  say "idle: shown in the header only, no tab badge"
  st "state=idle:app=repl"
}

scenario_clear() {
  say "clear with no id: removes every record"
  st "state=clear"
}

scenario_hostile() {
  say "hostile/invalid reports: none of these may change anything"
  st "state=done:msg=$(printf 'line1\nline2' | base64 | tr -d '\n')"      # control char -> discarded
  st "state=bogus:app=x"                                                 # unknown state -> ignored
  st "app=nostate"                                                       # no state -> ignored
  st "state=done:id=bad//id"                                             # bad id -> ignored
  say "bidi override in msg: must be shown escaped (<U+202E>), not reversed"
  st "state=blocked:kind=question:app=evil:msg=$(b64 $'Approve \u202Eexe.txt')"
}

scenario_query() {
  say "feature detection: terminal should reply OSC 7501 ; ? ..."
  old=$(stty -g); stty raw -echo min 0 time 10
  printf '\e]7501;?\e\\\e[c' > /dev/tty
  reply=$(dd bs=256 count=1 2>/dev/null < /dev/tty | cat -v)
  stty "$old"
  printf 'reply: %s\n' "$reply"
}

all=(brew deploy blocked error progress idle hostile query)
for s in "${@:-${all[@]}}"; do
  "scenario_$s"
  [ $# -eq 0 ] && pause
done
