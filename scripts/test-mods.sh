#!/bin/bash
# Test the session-notifier mod on a copy, with the test kit of Claude Code. Starts no session and changes nothing.
set -euo pipefail
cd "$(dirname "$0")/.."
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
cp -r src/claude/session-notifier/. "$WORK/"
cp src/claude/session-notifier.test.ts "$WORK/"
claude plugin validate "$WORK" < /dev/null > "$WORK/validate.txt" 2>&1 || { cat "$WORK/validate.txt"; exit 1; }
claude plugin test "$WORK" < /dev/null 2>&1 | sed "s#$WORK#the mod#g"
