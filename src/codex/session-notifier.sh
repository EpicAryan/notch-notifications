#!/bin/sh
# Session Notifier: hands the events of a Codex session to the notch. Codex runs this for each of the hooks that
# scripts/install-hooks.sh added to hooks.json, with the event as JSON on standard input.
#
#   ask    a permission request: waits for a click on the notch, for a minute at most
#   ran    a command has run: most of the time the notch need not know. Codex runs this in the background
#   tell   anything else, in the background too
#   end    the end of a session: Codex waits for this one, so the work is only handed over
#
# Nothing here can allow a command. Only the helper says "allow", and only after a click on Allow. Whatever goes wrong,
# this says nothing and ends with 0. That means "no decision", and Codex asks in its own window.

HELPER='@NOTCH_HELPER@'  # filled in by the installer
trap 'exit 0' EXIT       # also if the shell itself has to give up: it would end with 2, and that counts as Reject
began=$(date +%s%N)      # two hooks can start so close together that their helpers arrive in the wrong order
event=$(cat)

# Codex runs many commands, and starting the helper after each of them costs time and memory. The notch only has to hear about
# them while it may show a request that the user has answered in Codex. So a request that goes back to Codex leaves an empty
# file with the name of its turn. If the turn cannot be read, every command is passed on.
notes=${0%.sh}
turn=$(printf '%s' "$event" | LC_ALL=C sed -n 's/^{"session_id":"[^"]*","turn_id":"\([0-9A-Za-z_-]*\)".*/\1/p')
[ "$1" != ran ] || [ -z "$turn" ] || [ -e "$notes/$turn" ] || exit 0

# The pane in herdr, for Open session. Codex usually runs all its sessions in one shared server, and that has the variables
# of whichever terminal started it. So the pane counts only if Codex itself has a terminal: a wrong one is worse than none.
pane=$HERDR_PANE_ID
case $(ps -o tty= -p "$PPID" 2> /dev/null) in pts/* | tty*) ;; *) pane= ;; esac

send() {
  printf '%s' "$event" |
    "$HELPER" --client Codex --place terminal --start "$PWD" --time "$began" --distro "$WSL_DISTRO_NAME" ${pane:+--pane "$pane"} "$@" 2> /dev/null
}

case $1 in
  ask)
    answer=$(send --wait 60)
    printf '%s' "$answer"
    [ -n "$answer" ] || { mkdir -p "$notes"; find "$notes" -type f -empty -mmin +720 -delete; touch "$notes/$turn"; } 2> /dev/null ;;
  ran | tell) send > /dev/null ;;
  end) (sleep 1; send) > /dev/null 2>&1 & ;;  # after what was sent just before
esac
