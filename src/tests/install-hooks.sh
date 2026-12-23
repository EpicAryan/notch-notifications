#!/bin/bash
# Tests for scripts/install-hooks.sh and uninstall-hooks.sh, in a pretended ~/.claude. The real one is only looked at.
set -uo pipefail
cd "$(dirname "$0")/../.."
real=$(sha256sum "$HOME/.claude/settings.json")
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
failed=0
SECRET=sk-pretend-token-1234567890
OLD=/home/me/mods/one:/home/me/mods/two

fresh() {  # fresh NAME < settings
  export NOTCH_CLAUDE_DIR=$WORK/$1; S=$NOTCH_CLAUDE_DIR/settings.json; M=$NOTCH_CLAUDE_DIR/mods/session-notifier
  mkdir -p "$NOTCH_CLAUDE_DIR"; cat > "$S"; chmod 600 "$S"; cp -p "$S" "$WORK/$1.before"; B=$WORK/$1.before
}
run() { out=$(printf '%s\n' "$2" | script -qec "scripts/$1-hooks.sh" /dev/null | tr -d '\r'); }
check() { if eval "$2"; then echo "ok    $1"; else echo "FAIL  $1"; echo "$out" | tail -6; failed=1; fi; }
same() { cmp -s "$S" "$B" && [ "$(stat -c %a "$S")" = 600 ]; }
value() { python3 -c 'import json, sys; print(json.load(open(sys.argv[1])).get("env", {}).get("CLAUDE_CODE_PLUGIN_DIRS"))' "$S"; }
quiet() { [[ $out != *"$SECRET"* ]]; }

fresh usual <<EOF
{
  "env": {
    "ANTHROPIC_AUTH_TOKEN": "$SECRET",
    "CLAUDE_CODE_PLUGIN_DIRS": "$OLD",
    "OTHER": "é"
  },
  "theme": "dark"
}
EOF
out=$(echo yes | scripts/install-hooks.sh 2>&1); check "without a terminal it refuses" 'same && [ ! -e "$M" ] && [[ $out == *"run this yourself"* ]]'
run install no; check "any answer but yes changes nothing" 'same && [ ! -e "$M" ] && quiet && [[ $out == *"$OLD:$M"* ]]'
run install yes
check "yes adds the mod at the end of the list, and changes nothing else" '[ "$(value)" = "$OLD:$M" ] && [ "$(diff "$S" "$B" | grep -c "^<")" = 1 ] && [ "$(stat -c %a "$S")" = 600 ]'
check "the backup is the old file, and as private" 'cmp -s "$S.before-notch" "$B" && [ "$(stat -c %a "$S.before-notch")" = 600 ]'
check "the token is never shown" quiet
check "the mod is there, knows the helper, and Claude accepts it" 'grep -q "SessionNotifier/notifier-hook.exe" "$M/hooks/session-notifier.mjs" && ! grep -rq "@NOTCH_HELPER@" "$M" && claude plugin validate "$M" < /dev/null 2>&1 | grep -q "Validation passed"'
after=$(sha256sum < "$S")
run install yes; check "a second time there is nothing to do" '[ "$(sha256sum < "$S")" = "$after" ] && [[ $out == *"already"* ]]'
echo "// older" >> "$M/hooks/session-notifier.mjs"
run install yes; check "an older version of the mod is brought up to date" '! grep -q "// older" "$M/hooks/session-notifier.mjs" && [ "$(sha256sum < "$S")" = "$after" ]'
run uninstall no; check "uninstalling asks too" '[ "$(sha256sum < "$S")" = "$after" ] && [ -e "$M" ]'
run uninstall yes; check "uninstalling gives back the same file and removes the mod and the backup" 'same && quiet && [ ! -e "$M" ] && [ ! -e "$S.before-notch" ]'
run uninstall yes; check "uninstalling twice does nothing" 'same && [[ $out == *"not installed"* ]]'

run install yes; sed -i "s#\"$OLD:$M\"#\"$OLD:$M:/home/me/mods/three\"#; s/dark/light/" "$S"
run uninstall yes; check "changes made since then stay" '[ "$(value)" = "$OLD:/home/me/mods/three" ] && grep -q light "$S"'

fresh nokey <<EOF
{
  "theme": "dark",
  "env": {
    "ANTHROPIC_AUTH_TOKEN": "$SECRET"
  }
}
EOF
run install yes; check "a file without that line gets one, and the token next to it is not shown" '[ "$(value)" = "$M" ] && quiet'
run uninstall yes; check "and uninstalling gives back the same file" same

fresh noenv <<< '{
  "theme": "dark"
}'
run install yes; check "a file without any environment gets one" '[ "$(value)" = "$M" ]'
run uninstall yes; check "and uninstalling gives back the same file here too" same

fresh compact <<< "{\"env\":{\"CLAUDE_CODE_PLUGIN_DIRS\" :  \"$OLD\",\"T\":\"$SECRET\"},   \"theme\":\"dark\"}"
run install yes; check "an unusual layout is kept" '[ "$(value)" = "$OLD:$M" ] && grep -q "},   \"theme\"" "$S" && quiet'
run uninstall yes; check "and restored exactly" same

fresh compactnokey <<< "{\"env\":{\"T\":\"$SECRET\"},   \"theme\":\"dark\"}"
run install yes; check "where a line cannot be added without changing the layout, it stops and says what to add" 'same && [ ! -e "$M" ] && quiet && [[ $out == *"CLAUDE_CODE_PLUGIN_DIRS"* ]]'

fresh broken <<< '{ "env": { '
run install yes; check "a broken file is left alone" 'same && [ ! -e "$M" ]'

fresh foreign <<< "{\"env\":{\"CLAUDE_CODE_PLUGIN_DIRS\":\"$OLD\"}}"
mkdir -p "$M/.claude-plugin"; echo '{"name":"something-else"}' > "$M/.claude-plugin/plugin.json"
run install yes; check "another mod in that folder is left alone" 'same && grep -q something-else "$M/.claude-plugin/plugin.json"'

out=; check "your real settings were not touched" '[ "$real" = "$(sha256sum "$HOME/.claude/settings.json")" ]'
[ $failed = 0 ] && echo "All tests of the installer passed." || { echo "Some tests FAILED."; exit 1; }
