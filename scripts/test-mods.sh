#!/bin/bash
# Test the session-notifier mod on a copy, with the test kit of Claude Code. Starts no session and changes nothing.
set -euo pipefail
cd "$(dirname "$0")/.."
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
cp -r src/claude/session-notifier/. "$WORK/"
cp src/claude/session-notifier.test.ts "$WORK/"

# The search for the title runs in bash, which the test kit only pretends to start. So try the mod's own line here.
FIND=$(sed -n "s/^ *const find = '\(.*\)';\$/\1/p" "$WORK/hooks/session-notifier.mjs" | sed 's/\\\\/\\/g')
MADE='{"type":"ai-title","aiTitle":"Made up"}'; GIVEN='{"type":"custom-title","customTitle":"Given"}'; TEXT="{\"type\":\"user\",\"text\":$GIVEN}"
title() { printf '%s\n' "$@" > "$WORK/record"; bash -c "$FIND" title "$WORK/record" | tail -n 1; }
[ -n "$FIND" ] && [ "$(title '{"type":"ai-title","aiTitle":"Older"}' "$MADE" "$TEXT")" = "$MADE" ] && [ "$(title "$GIVEN" "$MADE")" = "$GIVEN" ] && [ -z "$(title "$TEXT")" ] ||
  { echo "FAIL  the search for the title: the last made-up one, or better the one that was given"; exit 1; }

claude plugin validate "$WORK" < /dev/null > "$WORK/validate.txt" 2>&1 || { cat "$WORK/validate.txt"; exit 1; }
claude plugin test "$WORK" < /dev/null 2>&1 | sed "s#$WORK#the mod#g"
