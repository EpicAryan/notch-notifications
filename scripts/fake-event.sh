#!/bin/bash
# Send pretend events to the notch, through the same helper that real hooks will use.
# Nothing here reaches Claude or Codex: an answer is only printed in this terminal.
#
#   scripts/fake-event.sh demo                    the four sessions from the design
#   scripts/fake-event.sh ask [session] [command] a permission request; prints your answer
#   scripts/fake-event.sh long | hidden           a long command; one with hidden characters
#   scripts/fake-event.sh held                    a command that another mod holds, with what it would change
#   scripts/fake-event.sh question | plan [session]
#   scripts/fake-event.sh work | finish | fail | interrupt | end [session]
#   scripts/fake-event.sh limits [5h] [week]      a session that finishes, with these limits in percent
#   scripts/fake-event.sh many                    twelve sessions
#   scripts/fake-event.sh clear                   end every pretend session
set -euo pipefail

LOCAL=$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')
HELPER="$(wslpath -u "$LOCAL")/SessionNotifier/notifier-hook.exe"
[ -f "$HELPER" ] || { echo "The notch is not installed yet. Run scripts/build.sh first." >&2; exit 1; }
running=$(/mnt/c/Windows/System32/tasklist.exe /NH /FI "IMAGENAME eq notifier.exe" | tr -d '\0\r')
if [[ $running != *notifier.exe* ]]; then
  echo "Starting the notch first."
  /mnt/c/Windows/explorer.exe "$LOCAL\\SessionNotifier\\notifier.exe" || true
  sleep 2
fi

DESIGN="payments-api portfolio-site admin-dashboard docs-cleanup"
MANY=$(seq -f 'project-%g' 1 12)

# send EVENT SESSION [NAME VALUE]...   A value that starts with { is taken as JSON, any other as text.
send() {
  local client=Claude place="desktop app"
  case $2 in portfolio-site) place=terminal ;; admin-dashboard) client=Codex place=terminal ;; docs-cleanup) client=Codex ;; esac
  python3 -c '
import json, sys
event, session, *more = sys.argv[1:]
hook = {"session_id": "pretend-" + session, "cwd": "/pretend/" + session, "hook_event_name": event}
for name, value in zip(more[::2], more[1::2]): hook[name] = json.loads(value) if value.startswith("{") else value
print(json.dumps(hook))' "$@" | "$HELPER" --client "$client" --place "$place" --start "/pretend/$2"
}

# ask SESSION TOOL INPUT [NAME VALUE]...   Waits for your click and prints what a real hook would have said.
ask() {
  local answer; answer=$(send PermissionRequest "$1" tool_name "$2" tool_input "$3" "${@:4}")
  case $answer in
    *'"allow"'*) echo "$1: Allow. A real hook would now let it run." ;;
    *'"deny"'*) echo "$1: Reject. A real hook would now refuse it." ;;
    *) echo "$1: no decision. Claude would ask in its own window." ;;
  esac
}
command_input() { python3 -c 'import json, sys; print(json.dumps({"command": sys.argv[1]}))' "$1"; }

what=${1:-help}; session=${2:-payments-api}
case $what in
  demo)
    send UserPromptSubmit portfolio-site prompt "Move the hero scene to its own component"
    send UserPromptSubmit docs-cleanup prompt "Check the links"
    send Stop admin-dashboard last_assistant_message "6 files changed, all tests pass"
    ask payments-api Bash '{"command": "npm run migrate"}' ;;
  ask) shift; shift || true; ask "$session" Bash "$(command_input "${*:-npm run build}")" ;;
  long) ask "$session" Bash "$(command_input "$(for i in $(seq 1 40); do echo "echo step $i of a long script"; done; echo 'echo the end')")" ;;
  hidden) ask "$session" Bash "$(command_input "$(printf 'echo safe \u202e# txt.exe\u200b && echo hidden\ttab')")" ;;
  held) ask web-shop Bash "$(command_input 'git clean -d')" notch '{"effect": "Guard: would remove 14 untracked paths", "brief": true}' ;;
  question) ask "$session" AskUserQuestion '{"questions": [{"question": "Should the refund job run every night, or only after a deploy?"}]}' ;;
  plan) ask "$session" ExitPlanMode '{"plan": "# Move refunds to their own table"}' ;;
  work) send UserPromptSubmit "$session" prompt "Carry on" ;;
  finish) send Stop "$session" last_assistant_message "Refunds table added and migrated" ;;
  fail) send StopFailure "$session" error rate_limit ;;
  interrupt) send Interrupt "$session" ;;
  end) send SessionEnd "$session" ;;
  limits) limit() { echo '{"kind": "'$1'", "percentUsed": '$2', "resetsAt": "'$(date -u -d "$3" +%FT%TZ)'"}'; }
    send Stop payments-api notch "{\"limits\": [$(limit five_hour "${2:-47}" '+2 hours'), $(limit seven_day "${3:-78}" '+3 days')]}" ;;
  many) for name in $MANY; do send UserPromptSubmit "$name" prompt "Work" & done; wait ;;
  clear) for name in $DESIGN $MANY "$session"; do send SessionEnd "$name" & done; wait ;;
  *) sed -n '2,/^set /{s/^# \{0,1\}//p}' "$0" ;;
esac
