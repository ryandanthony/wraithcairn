#!/usr/bin/env bash
# Demo / manual test for the Program Resume Protocol (OSC 7577).
# Run inside a wraithcairn pane (it sets OSC7577_TOKEN for each pane).
#
#   scripts/demo-program-resume.sh program [LABEL]
#       Becomes a resumable program: reports how to bring itself back (this
#       script, "program LABEL --resumed", in the current directory), shows a
#       status (OSC 7501) and a ticking counter. Quit wraithcairn while it runs
#       and start it again: the pane comes back running it, marked RESUMED.
#       Ctrl+C ends it on purpose: it sends clear, so it is not resumed.
#
#   scripts/demo-program-resume.sh report PID PROGRAM [ARGS...]
#       One report on behalf of PID (e.g. a wrapper for another program).
#   scripts/demo-program-resume.sh clear PID
#   scripts/demo-program-resume.sh invalid
#       Reports that must be ignored or rejected (spec table). Run with
#       WRAITHCAIRN_TRACE=1 to see each outcome in wraithcairn's output.
#   scripts/demo-program-resume.sh records
#       Shows the records wraithcairn stored (resume/*.json, 0600).
set -euo pipefail

self="$(readlink -f "${BASH_SOURCE[0]}")"
b64() { printf '%s' "$1" | base64 | tr -d '\n'; }
say() { printf '\e[2m# %s\e[0m\n' "$*" >&2; }

need_token() {
  if [ -z "${OSC7577_TOKEN:-}" ]; then
    say "OSC7577_TOKEN is not set: not a wraithcairn pane, or resumePrograms is off"
    exit 1
  fi
}

# send BODY: appends :mac= (sha256 of BODY:TOKEN, token on stdin only).
send() {
  local mac
  mac=$(printf '%s:%s' "$1" "$OSC7577_TOKEN" | sha256sum | cut -d' ' -f1)
  printf '\e]7577;%s:mac=%s\e\\' "$1" "$mac" > /dev/tty
}

argv_of() { local out=() a; for a in "$@"; do out+=("$(b64 "$a")"); done; (IFS=,; printf '%s' "${out[*]}"); }

report() { # PID PROGRAM ARGS...
  local pid=$1; shift
  send "pid=$pid:time=$(date +%s):argv=$(argv_of "$@"):cwd=$(b64 "$PWD")"
}

status() { printf '\e]7501;state=%s:app=resume-demo:msg=%s\e\\' "$1" "$(b64 "$2")" > /dev/tty; }

cmd_program() {
  need_token
  local label=${1:-demo} resumed=no
  [ "${2:-}" = "--resumed" ] && resumed=yes
  report $$ "$self" program "$label" --resumed
  say "reported: $self program $label --resumed   (pid $$, cwd $PWD)"
  trap 'send "pid=$$:time=$(date +%s):clear=1"; status idle "stopped"; say "cleared (ended on purpose)"; exit 0' INT
  # SIGHUP/SIGTERM (terminal closing): exit WITHOUT clear, so it comes back.
  trap 'exit 0' HUP TERM
  local n=0
  while :; do
    n=$((n + 1))
    status working "$label tick $n"
    printf '\r\e[K%s  %s  tick %d  (Ctrl+C to end for good)' \
      "$label" "$([ $resumed = yes ] && printf '\e[1;32mRESUMED\e[0m' || printf 'started')" "$n"
    sleep 1
  done
}

cmd_invalid() {
  need_token
  local t nvim m body
  t=$(date +%s); nvim=$(b64 nvim)
  say "ignored: bad mac";            printf '\e]7577;pid=%s:time=%s:argv=%s:mac=%064d\e\\' $$ "$t" "$nvim" 0 > /dev/tty
  say "ignored: no mac";             printf '\e]7577;pid=%s:time=%s:argv=%s\e\\' $$ "$t" "$nvim" > /dev/tty
  body="pid=$$:time=$t:argv=$nvim"; m=$(printf '%s:%s' "$body" "$OSC7577_TOKEN" | sha256sum | cut -d' ' -f1)
  say "ignored: mac not last";       printf '\e]7577;mac=%s:%s\e\\' "$m" "$body" > /dev/tty
  say "ignored: time too old";       send "pid=$$:time=1000000000:argv=$nvim"
  say "ignored: no time";            send "pid=$$:argv=$nvim"
  say "rejected: relative program";  send "pid=$$:time=$t:argv=$(b64 ./run.sh)"
  say "rejected: argv and clear";    send "pid=$$:time=$t:argv=$nvim:clear=1"
  say "rejected: relative cwd";      send "pid=$$:time=$t:argv=$nvim:cwd=$(b64 project)"
  say "rejected: needs unknown key"; send "pid=$$:time=$t:argv=$nvim:need=later"
  say "rejected: owner not in pane"; send "pid=1:time=$t:argv=$nvim"
  say "accepted then cleared";       send "pid=$$:time=$t:argv=$nvim"; send "pid=$$:time=$t:clear=1"
}

cmd_records() {
  local dir="${WRAITHCAIRN_CONFIG_DIR:-${XDG_CONFIG_HOME:-$HOME/.config}/wraithcairn}/resume"
  ls -l "$dir" 2>/dev/null || { say "no records in $dir"; return; }
  for f in "$dir"/*.json; do [ -e "$f" ] && { echo "== $f"; cat "$f"; echo; }; done
}

case "${1:-}" in
  program) shift; cmd_program "$@" ;;
  report) shift; need_token; report "$@" ;;
  clear) need_token; send "pid=$2:time=$(date +%s):clear=1" ;;
  invalid) cmd_invalid ;;
  records) cmd_records ;;
  *) sed -n '2,20p' "$self" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
