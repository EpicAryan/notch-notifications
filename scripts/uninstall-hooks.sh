#!/bin/bash
# Take the Session Notifier mod out of Claude Code again, or with the word "codex" its hooks out of Codex.
# Shows what it changes and asks first. Only you run this.
exec "$(dirname "$0")/install-hooks.sh" --undo "$@"
