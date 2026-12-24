#!/bin/bash
# Tests for src/codex/session-notifier.sh, the script that Codex runs for its hooks. With a pretended helper that only
# writes down how it was called. Codex itself is not needed, and no notch is involved.
set -uo pipefail
cd "$(dirname "$0")/../.."
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
failed=0
export OUT=$WORK/calls HERDR_PANE_ID=w2:pC WSL_DISTRO_NAME=Ubuntu-22.04
EVENT='{"hook_event_name":"Stop","last_assistant_message":"50% \n \"done\" é $HOME `ls` \\n"}'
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

# run WORD   The script as Codex starts it: a program without a terminal, with the event on standard input.
run() { out=$(printf '%s' "$EVENT" | setsid -w bash -c 'sh "$0" "$1"; echo "code $?"' "$WORK/hook.sh" "$1" 2>&1); }
fresh() { find "$OUT" -mindepth 1 -maxdepth 1 -type d -exec mv {} "$WORK" \;; echo "$1" > "$OUT/behave"; }  # what the helper should do
calls() { find "$OUT" -name args | wc -l; }
arg() { grep -h -A1 -x -e "$1" "$OUT"/*/args 2>/dev/null | tail -1; }  # what followed this option
arrived() { [ "$(cat "$OUT"/*/input 2>/dev/null)" = "$EVENT" ]; }
check() { if eval "$2"; then echo "ok    $1"; else echo "FAIL  $1"; echo "$out" | tail -4; failed=1; fi; }

fresh "echo '$ALLOW'"; before=$(date +%s%N); run ask; after=$(date +%s%N)
check "a request reaches the helper unchanged, and what the helper prints is all that Codex gets" 'arrived && [ "$out" = "$ALLOW
code 0" ]'
check "the helper learns who asks and from where, and waits for a minute at most" '[ "$(arg --client) $(arg --place) $(arg --start) $(arg --distro) $(arg --wait)" = "Codex terminal $PWD Ubuntu-22.04 60" ]'
check "and it learns when the hook began" '[ "$(arg --time)" -gt "$before" ] && [ "$(arg --time)" -lt "$after" ]'

fresh ''; run ask; check "no answer stays no answer" '[ "$(calls)" = 1 ] && [ "$out" = "code 0" ]'
fresh 'echo broken >&2; exit 2'; run ask; check "a helper that fails is no answer either, and not an error" '[ "$(calls)" = 1 ] && [ "$out" = "code 0" ]'
fresh "echo '$ALLOW'; echo noise >&2"; run tell; check "any other event says nothing to Codex, whatever the helper prints" 'arrived && [ "$out" = "code 0" ] && [ -z "$(arg --wait)" ]'

fresh 'sleep 1'; before=$(date +%s%N); run end; after=$(date +%s%N)
check "at the end of a session Codex gets its answer at once, before the helper has even started" '[ "$out" = "code 0" ] && [ $(((after - before) / 1000000)) -lt 500 ] && [ "$(calls)" = 0 ]'
sleep 1.3; check "and the helper still hears about it, a moment later than what was sent before" 'arrived && [ "$(arg --client)" = Codex ]'

fresh ''; for word in '' something-else; do run "$word"; check "the word '$word' does nothing" '[ "$(calls)" = 0 ] && [ "$out" = "code 0" ]'; done
sed -i "s|^HELPER=.*|HELPER=$WORK/gone|" "$WORK/hook.sh"; for word in ask tell end; do run $word; check "without the notch's helper, '$word' is silent" '[ "$out" = "code 0" ]'; done
sed -i "s|^HELPER=.*|HELPER=$WORK/helper|" "$WORK/hook.sh"

# A shared server of Codex has no terminal, and the variables of whichever terminal started it.
fresh ''; run tell; check "without a terminal the pane is left out, because it may be the wrong one" '[ "$(calls)" = 1 ] && ! grep -q w2:pC "$OUT"/*/args'
fresh ''; out=$(script -qec "bash -c 'setsid -w sh \"$WORK/hook.sh\" tell < /dev/null; true'" /dev/null); check "in a terminal the pane is passed on" '[ "$(arg --pane)" = w2:pC ]'
fresh ''; here=$PWD; cd "$WORK/a folder with 'quotes'"; run tell; check "a folder with an unusual name arrives as it is" '[ "$(arg --start)" = "$WORK/a folder with '"'quotes'"'" ]'; cd "$here"

[ $failed = 0 ] && echo "All tests of the hook script passed." || { echo "Some tests FAILED."; exit 1; }
