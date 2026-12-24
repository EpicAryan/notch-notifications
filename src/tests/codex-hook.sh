#!/bin/bash
# Tests for src/codex/session-notifier.sh, the script that Codex runs for its hooks, started by the lines of
# src/codex/hooks.json. With a pretended helper that only writes down how it was called. Codex itself is not needed, and no
# notch is involved.
set -uo pipefail
cd "$(dirname "$0")/../.."
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
failed=0
export OUT=$WORK/calls HERDR_PANE_ID=w2:pC WSL_DISTRO_NAME=Ubuntu-22.04
ALLOW='{"hookSpecificOutput":{"decision":{"behavior":"allow"}}}'
mkdir -p "$OUT" "$WORK/a folder with 'quotes'"

cat > "$WORK/helper" <<'EOF'
#!/bin/sh
call=$(mktemp -d "$OUT/XXXXXX")
printf '%s\n' "$@" > "$call/args"; cat > "$call/input"
. "$OUT/behave"
EOF
chmod +x "$WORK/helper"
sed "s|@NOTCH_HELPER@|$WORK/helper|" src/codex/session-notifier.sh > "$WORK/hook.sh"

declare -A line  # what Codex runs for each event
while IFS=$'\t' read -r name command; do line[$name]=$command; done < <(python3 -c '
import json, sys
for name, groups in json.load(open("src/codex/hooks.json"))["hooks"].items():
    print(name, groups[0]["hooks"][0]["command"].replace("@SCRIPT@", sys.argv[1]), sep="\t")' "$WORK/hook.sh")

# event TURN   The next event belongs to this turn. The text in it is full of things that a shell could change.
event() { EVENT='{"session_id":"01a2-ff","turn_id":"'$1'","tool_input":{"command":"50% \n \"done\" \"turn_id\":\"no\" ĀāĂ㥹ĆćĈ… $HOME `ls` \\n","turn_id":"0"}}'; }
# run NAME   This hook as Codex starts it: a program without a terminal, with the event on standard input.
run() { out=$(printf '%s' "$EVENT" | setsid -w bash -c 'bash -c "$0"; echo "code $?"' "${line[$1]}" 2>&1); }
fresh() { find "$OUT" -mindepth 1 -maxdepth 1 -type d -exec mv {} "$WORK" \;; echo "$1" > "$OUT/behave"; }  # what the helper should do
calls() { find "$OUT" -name args | wc -l; }
arg() { grep -h -A1 -x -e "$1" "$OUT"/*/args 2>/dev/null | tail -1; }  # what followed this option
arrived() { [ "$(cat "$OUT"/*/input 2>/dev/null)" = "$EVENT" ]; }
check() { if eval "$2"; then echo "ok    $1"; else echo "FAIL  $1"; echo "$out" | tail -4 | cut -c1-300; failed=1; fi; }

event 1; fresh "echo '$ALLOW'"; before=$(date +%s%N); run PermissionRequest; after=$(date +%s%N)
check "a request reaches the helper unchanged, and what the helper prints is all that Codex gets" 'arrived && [ "$out" = "${ALLOW}code 0" ]'
check "the helper learns who asks and from where, and waits for a minute at most" '[ "$(arg --client) $(arg --place) $(arg --start) $(arg --distro) $(arg --wait)" = "Codex terminal $PWD Ubuntu-22.04 60" ]'
check "and it learns when the hook began" '[ "$(arg --time)" -gt "$before" ] && [ "$(arg --time)" -lt "$after" ]'

event 2; fresh ''; run PermissionRequest; check "no answer stays no answer" '[ "$(calls)" = 1 ] && [ "$out" = "code 0" ]'
fresh 'echo broken >&2; exit 2'; run PermissionRequest; check "a helper that fails is no answer either, and not an error" '[ "$(calls)" = 1 ] && [ "$out" = "code 0" ]'
fresh ''; out=$(printf '%s' "$EVENT" | (ulimit -u 1; exec sh "$WORK/hook.sh" ask) 2>&1; echo "code $?")
check "nor is a shell that can start nothing any more" '[ "$(calls)" = 0 ] && [ "${out##*$'"'\n'"'}" = "code 0" ]'
short=$EVENT; EVENT=${EVENT/50%/$(printf 'long %.0s' {1..40000})}; fresh ''; run PermissionRequest; check "a very long command arrives in full" '[ ${#EVENT} -gt 200000 ] && arrived'; EVENT=$short
for name in UserPromptSubmit Stop Interrupt; do
  fresh "echo '$ALLOW'; echo noise >&2"; run $name; check "$name is passed on, and Codex hears nothing, whatever the helper prints" '[ "$(calls)" = 1 ] && arrived && [ "$out" = "code 0" ] && [ -z "$(arg --wait)" ]'
done

# Codex runs many commands. The notch only has to hear about them while it may show a request that was answered in Codex.
quiet() { [ "$(calls)" = 0 ] && [ "$out" = "code 0" ]; }
event 3a; fresh ''; run PostToolUse; check "after a command the helper is not started" quiet
run PermissionRequest; fresh "echo '$ALLOW'; echo noise >&2"; run PostToolUse
check "but it is once a request has gone back to Codex, because the user may have allowed the command there" '[ "$(calls)" = 1 ] && arrived && [ "$out" = "code 0" ] && [ -z "$(arg --wait)" ]'
run PostToolUse; check "and also after the next command, because that may be the one" '[ "$(calls)" = 2 ]'
check "for this, an empty file stays on the disk, and only its name says something: the turn" '[ -e "$WORK/hook/3a" ] && [ -z "$(find "$WORK/hook" -type f -size +0)" ]'
event 3b; fresh ''; run PostToolUse; check "the commands of another turn are still not passed on" quiet
event 3c; fresh "echo '$ALLOW'"; run PermissionRequest; fresh ''; run PostToolUse; check "nor is a command that was allowed on the notch" quiet
event 3d; fresh ''; run PermissionRequest; fresh "echo '$ALLOW'"; run PermissionRequest; fresh ''; run PostToolUse
check "of two requests at once, one can go back to Codex although the other was answered on the notch" '[ "$(calls)" = 1 ]'
cp "$WORK/hook.sh" "$WORK/new.sh"  # as just installed: no request has gone back to Codex yet
for odd in '"turn_id":""' '"turn_id":"../../calls/x"' '"turn_id":"a b"' '"turn":"4"' '"model":"m","turn_id":"4"'; do
  EVENT='{"session_id":"01a2-ff",'$odd'}'; fresh ''; out=$(printf '%s' "$EVENT" | sh "$WORK/new.sh" ran 2>&1; echo "code $?")
  check "if the turn cannot be read, every command is passed on: $odd" '[ "$(calls)" = 1 ] && arrived && [ "$out" = "code 0" ]'
done
event 3e; touch -d '13 hours ago' "$WORK/hook/old"; touch -d '11 hours ago' "$WORK/hook/recent"; fresh ''; run PermissionRequest
check "files that nobody needs any more go when the next one is made" '[ ! -e "$WORK/hook/old" ] && [ -e "$WORK/hook/recent" ] && [ -e "$WORK/hook/3e" ]'
: > "$WORK/full"; cp "$WORK/hook.sh" "$WORK/full.sh"; out=$(printf '%s' "$EVENT" | sh "$WORK/full.sh" ask 2>&1; echo "code $?"); check "if the file cannot be made, Codex does not notice" '[ "$out" = "code 0" ]'

fresh 'sleep 1'; before=$(date +%s%N); run SessionEnd; after=$(date +%s%N)
check "at the end of a session Codex gets its answer at once, before the helper has even started" '[ "$out" = "code 0" ] && [ $(((after - before) / 1000000)) -lt 500 ] && [ "$(calls)" = 0 ]'
sleep 1.3; check "and the helper still hears about it, a moment later than what was sent before" 'arrived && [ "$(arg --client)" = Codex ]'

fresh ''; for word in '' something-else; do out=$(printf '%s' "$EVENT" | sh "$WORK/hook.sh" "$word" 2>&1; echo "code $?"); check "the word '$word' does nothing" quiet; done
sed -i "s|^HELPER=.*|HELPER=$WORK/gone|" "$WORK/hook.sh"; event 5; for name in PermissionRequest PostToolUse Stop SessionEnd; do run $name; check "without the notch's helper, $name is silent" '[ "$out" = "code 0" ]'; done
mv "$WORK/hook.sh" "$WORK/away"; for name in PermissionRequest Stop SessionEnd; do run $name; check "and without this script too, as in a session that is open while it is uninstalled: $name" '[ "$out" = "code 0" ]'; done
sed "s|^HELPER=.*|HELPER=$WORK/helper|" "$WORK/away" > "$WORK/hook.sh"

# A shared server of Codex has no terminal, and the variables of whichever terminal started it.
fresh ''; run Stop; check "without a terminal the pane is left out, because it may be the wrong one" '[ "$(calls)" = 1 ] && ! grep -q w2:pC "$OUT"/*/args'
fresh ''; out=$(script -qec "bash -c 'setsid -w sh \"$WORK/hook.sh\" tell < /dev/null; true'" /dev/null); check "in a terminal the pane is passed on" '[ "$(arg --pane)" = w2:pC ]'
fresh ''; here=$PWD; cd "$WORK/a folder with 'quotes'"; run Stop; check "a folder with an unusual name arrives as it is" '[ "$(arg --start)" = "$WORK/a folder with '"'quotes'"'" ]'; cd "$here"

[ $failed = 0 ] && echo "All tests of the hook script passed." || { echo "Some tests FAILED."; exit 1; }
