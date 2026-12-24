#!/bin/bash
# Tests for "scripts/install-hooks.sh codex" and "scripts/uninstall-hooks.sh codex", each in a pretended ~/.codex. Of the
# real one, only what this installer and its script would write is looked at.
set -uo pipefail
cd "$(dirname "$0")/../.."
real() { (cd "$HOME/.codex" && cat hooks.json session-notifier.sh; ls session-notifier) 2>/dev/null | sha256sum; }
untouched=$(real)
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
export NOTCH_CLAUDE_DIR=$WORK/claude; mkdir "$NOTCH_CLAUDE_DIR"  # none of this may touch the part for Claude
SECRET=sk-pretend-token-1234567890
failed=0

fresh() {  # fresh NAME < hooks.json   With nothing on standard input there is no such file.
  export NOTCH_CODEX_DIR=$WORK/$1; H=$NOTCH_CODEX_DIR/hooks.json; S=$NOTCH_CODEX_DIR/session-notifier.sh; B=$WORK/$1.before
  N=$NOTCH_CODEX_DIR/session-notifier  # where the script keeps its empty files
  mkdir "$NOTCH_CODEX_DIR"; cat > "$B"; chmod 600 "$B"; [ ! -s "$B" ] || cp -p "$B" "$H"
}
run() { out=$(printf '%s\n' "$2" | script -qec "scripts/$1-hooks.sh ${3-codex}" /dev/null | tr -d '\r'); }
check() { if eval "$2"; then echo "ok    $1"; else echo "FAIL  $1"; echo "$out" | tail -6; failed=1; fi; }
same() { if [ -s "$B" ]; then cmp -s "$H" "$B" && [ "$(stat -c %a "$H")" = 600 ]; else [ ! -e "$H" ]; fi; }
clean() { same && [ ! -e "$S" ] && [ ! -e "$N" ] && [ ! -e "$H.before-notch" ]; }
# hooks EXPRESSION   Is it true? h(EVENT) are the hooks of an event in their order, and ours(HOOK) says if one is ours.
hooks() { python3 -c '
import json, sys
events = json.load(open(sys.argv[1]))["hooks"]
h = lambda event: [hook for group in events.get(event, []) for hook in group["hooks"]]
ours = lambda hook: sys.argv[2] in hook["command"]
sys.exit(not eval(sys.argv[3]))' "$H" "$S" "$1"; }

no_hooks_yet() {
  fresh none < /dev/null
  out=$(echo yes | scripts/install-hooks.sh codex 2>&1); check "without a terminal it refuses" 'clean && [[ $out == *"run this yourself"* ]]'
  run install no; check "any answer but yes changes nothing, and it shows every hook that it would add" 'clean && [ "$(echo "$out" | grep -c "^ *\"[A-Za-z]*\": .*$S")" = 6 ]'
  run install yes; check "yes adds six hooks" 'hooks "sorted(events) == \"Interrupt PermissionRequest PostToolUse SessionEnd Stop UserPromptSubmit\".split() and [ours(x) for e in events for x in h(e)] == [True] * 6"'
  check "only a permission request may keep Codex waiting" 'hooks "all(x.get(\"async\") or x[\"timeout\"] <= 3 for e in events if e != \"PermissionRequest\" for x in h(e)) and h(\"PermissionRequest\")[0][\"timeout\"] == 75"'
  check "the script is there and knows the helper" 'grep -q "^HELPER=.*SessionNotifier/notifier-hook.exe" "$S" && ! grep -q "@" "$H" && sh -n "$S"'
  check "it says that Codex wants a review" '[[ $out == *"Trust all"* ]]'
  check "it says where the script will keep its empty files" '[[ $out == *"$N"$'"'\n'"'* ]]'
  after=$(sha256sum < "$H")
  run install yes; check "a second time there is nothing to do" '[ "$(sha256sum < "$H")" = "$after" ] && [[ $out == *"already"* ]]'
  echo "# older" >> "$S"; run install yes; check "an older script is brought up to date, and the hooks that Codex trusts stay as they are" '! grep -q "# older" "$S" && [ "$(sha256sum < "$H")" = "$after" ] && [[ $out != *"Trust all"* ]]'
  mkdir "$N"; touch "$N/01a2-ff"  # a request went back to Codex
  run uninstall no; check "uninstalling asks too" '[ "$(sha256sum < "$H")" = "$after" ] && [ -e "$S" ] && [ -e "$N/01a2-ff" ]'
  check "and shows everything that goes" '[[ $out == *"removes $S"*"removes $N"* ]]'
  run uninstall yes; check "uninstalling leaves nothing behind" clean
  run uninstall yes; check "uninstalling twice does nothing" 'clean && [[ $out == *"not installed"* ]]'
}

hooks_of_others() {  # the one that herdr writes, without a line break at the end, and one with a token in it
  python3 -c '
import json, sys
command = lambda text: [{"hooks": [{"command": text, "timeout": 10, "type": "command"}]}]
print(json.dumps({"hooks": {"SessionStart": command("bash \x27/home/me/.codex/herdr-agent-state.sh\x27 session"), "Stop": command("curl -H " + sys.argv[1] + " é")}}, indent=2, ensure_ascii=False), end="")' "$SECRET" > "$WORK/herdr"
  fresh others < "$WORK/herdr"
  run install yes; check "the hooks of others stay where they are, because Codex remembers by their place which ones it may trust" 'hooks "[ours(x) for x in h(\"Stop\")] == [False, True] and [ours(x) for x in h(\"SessionStart\")] == [False]"'
  check "what they contain is not shown" '[[ $out == *"Trust all"* && $out != *"$SECRET"* ]]'
  check "the backup is the old file, and as private" 'cmp -s "$H.before-notch" "$B" && [ "$(stat -c %a "$H.before-notch" "$H" | sort -u)" = 600 ]'
  run uninstall yes; check "uninstalling gives back the same file" clean

  run install yes; python3 - "$H" <<'EOF'
import json, sys
all = json.load(open(sys.argv[1])); all["hooks"]["Stop"][1]["hooks"][0]["timeout"] = 5  # as an older version may have had it
all["hooks"]["Stop"].append({"hooks": [{"type": "command", "command": "echo later"}]}); json.dump(all, open(sys.argv[1], "w"), indent=2)
EOF
  run install yes; check "an older hook of ours is replaced in its place" 'hooks "[ours(x) for x in h(\"Stop\")] == [False, True, False] and h(\"Stop\")[1][\"timeout\"] == 30" && [[ $out == *"Trust all"* ]]'
  check "and the backup is still the file from before" 'cmp -s "$H.before-notch" "$B"'
  run uninstall yes; check "a hook that was added later stays, and it says that Codex will ask about it again" 'hooks "[x[\"command\"][:4] for x in h(\"Stop\")] == [\"curl\", \"echo\"] and not any(ours(x) for e in events for x in h(e))" && [[ $out == *"again"*"Stop"* ]] && [ ! -e "$S" ]'
}

unusual_files() {
  fresh compact <<< "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"echo $SECRET\"}]}]},  \"description\":\"mine\"}"
  run install yes; check "a file with an unusual layout works too" 'hooks "[ours(x) for x in h(\"Stop\")] == [False, True]" && grep -q "\"mine\"" "$H" && [[ $out != *"$SECRET"* ]]'
  run uninstall yes; check "and is restored exactly" clean
  fresh link < /dev/null; echo '{"hooks": {}}' > "$WORK/elsewhere.json"; ln -s "$WORK/elsewhere.json" "$H"
  run install yes; check "a link stays a link, and the file behind it gets the hooks" '[ -L "$H" ] && hooks "len(events) == 6"'
}

wrong_files() {
  local n=0 bad
  for bad in '{ "hooks": { ' '[]' '{"hooks": []}' '{"hooks": {"Stop": {}}}' '{"hooks": {"Stop": [5]}}'; do
    fresh "bad$((++n))" <<< "$bad"; run install yes; check "a file that is not right is left alone: $bad" 'clean && [[ $out == *"Nothing was changed"* ]]'
  done
}

other_reasons_to_stop() {
  fresh foreign < /dev/null; echo "echo mine" > "$S"; run install yes; check "another script of that name is left alone" '[ ! -e "$H" ] && [ "$(cat "$S")" = "echo mine" ]'
  run uninstall yes; check "also when uninstalling" '[ "$(cat "$S")" = "echo mine" ]'
  fresh folder < /dev/null; run install yes; mkdir "$N"; touch "$N/01a2-ff"; echo mine > "$N/notes.txt"
  run uninstall yes; check "a file of someone else stays, even in the folder of our own files" '[ ! -e "$S" ] && [ "$(ls "$N")" = notes.txt ]'
  export NOTCH_CODEX_DIR=$WORK/nowhere; run install yes; check "without Codex it says so and creates nothing" '[ ! -e "$WORK/nowhere" ] && [[ $out == *"Codex was not found"* ]]'
  fresh word < /dev/null; run install yes cdoex; check "a word it does not know does nothing" 'clean && [[ $out == *"cdoex"* ]]'
}

groups="no_hooks_yet hooks_of_others unusual_files wrong_files other_reasons_to_stop"  # side by side, each in folders of its own
for group in $groups; do ($group; exit $failed) > "$WORK/$group.txt" 2>&1 & eval "$group=$!"; done
for group in $groups; do wait "${!group}" || failed=1; cat "$WORK/$group.txt"; done

out=; check "the part for Claude was not touched" '[ -z "$(ls -A "$NOTCH_CLAUDE_DIR")" ]'
check "your real Codex folder was not touched" '[ "$untouched" = "$(real)" ]'
[ $failed = 0 ] && echo "All tests of the installer for Codex passed." || { echo "Some tests FAILED."; exit 1; }
