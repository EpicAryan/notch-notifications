#!/bin/sh
# Session Notifier: hands the events of a Codex session to the notch. Codex runs this for each of the hooks that
# scripts/install-hooks.sh added to hooks.json, with the event as JSON on standard input.
#
#   ask    a permission request: waits for a click on the notch, for a minute at most
#   tell   anything else: Codex runs it in the background
#   end    the end of a session: Codex waits for this one, so the work is only handed over
#
# Nothing here can allow a command. Only the helper says "allow", and only after a click on Allow. Whatever goes wrong,
# this says nothing and ends with 0. That means "no decision", and Codex asks in its own window.

HELPER='@NOTCH_HELPER@'  # filled in by the installer
began=$(date +%s%N)      # two hooks can start so close together that their helpers arrive in the wrong order

# The pane in herdr, for Open session. Codex usually runs all its sessions in one shared server, and that has the variables
# of whichever terminal started it. So the pane counts only if Codex itself has a terminal: a wrong one is worse than none.
pane=$HERDR_PANE_ID
case $(ps -o tty= -p "$PPID" 2> /dev/null) in pts/* | tty*) ;; *) pane= ;; esac

send() {
  "$HELPER" --client Codex --place terminal --start "$PWD" --time "$began" --distro "$WSL_DISTRO_NAME" ${pane:+--pane "$pane"} "$@" 2> /dev/null
}

case $1 in
  ask) send --wait 60 ;;
  tell) send > /dev/null ;;
  end) event=$(cat); (sleep 1; printf '%s' "$event" | send) > /dev/null 2>&1 & ;;  # after what was sent just before
esac
exit 0
