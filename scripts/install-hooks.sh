#!/bin/bash
# Show all your Claude sessions on the notch, by adding the small mod in src/claude/session-notifier to Claude Code.
# With the word "codex" it does the same for Codex, by adding hooks to ~/.codex/hooks.json.
# Only you run this. It shows what it changes and asks first.
#
#   scripts/install-hooks.sh            add the mod, or bring an installed one up to date
#   scripts/uninstall-hooks.sh          take it out again
#   scripts/install-hooks.sh codex      add the hooks for Codex, or bring them up to date
#   scripts/uninstall-hooks.sh codex    take them out again
#
# Your settings file also holds a sign-in token. So only the one line that changes is ever shown, and the backup is as
# private as the file itself. In the file for Codex, only our own hooks are shown.
set -euo pipefail
cd "$(dirname "$0")/.."

CLAUDE=${NOTCH_CLAUDE_DIR:-$HOME/.claude}  # another folder only for the tests of this script
MOD=$CLAUDE/mods/session-notifier
SETTINGS=$CLAUDE/settings.json

stop() { echo "$1" >&2; echo "Nothing was changed." >&2; exit 1; }
agreed() { local answer; read -r -p "$1 Type yes: " answer; [ "$answer" = yes ]; }
ours() { grep -q '"name": "session-notifier"' "$MOD/.claude-plugin/plugin.json" 2>/dev/null; }
find_helper() {
  LOCAL=$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null < /dev/null | tr -d '\r')
  HELPER="$(wslpath -u "$LOCAL")/SessionNotifier/notifier-hook.exe"
  [ -f "$HELPER" ] || stop "The notch is not installed yet. Run scripts/build.sh first."
}

# settings add|remove show|write   Shows or makes the change to the one line that names the folders of your mods.
settings() {
  python3 - "$SETTINGS" "$MOD" "$1" "$2" <<'EOF'
import copy, json, os, re, sys
path, folder, action, how = sys.argv[1:]
KEY = "CLAUDE_CODE_PLUGIN_DIRS"
raw = open(path, encoding="utf-8").read()
try:
    before = json.loads(raw)
    old = before.get("env", {}).get(KEY)
except (ValueError, AttributeError):
    sys.exit("Your settings file is not readable as JSON: " + path)
kept = [d for d in (old or "").split(":") if d and d != folder]
new = ":".join(kept + ([folder] if action == "add" else []))
after = copy.deepcopy(before)
if new:
    after.setdefault("env", {})[KEY] = new
elif old is not None:
    del after["env"][KEY]
    if not after["env"]: del after["env"]
line = lambda value: f'"{KEY}": {json.dumps(value, ensure_ascii=False)}' if value else "(no such line)"

if old and new:  # change nothing but the text of this one value
    text, count = re.subn(r'("%s"\s*:\s*)"(?:[^"\\]|\\.)*"' % KEY, lambda m: m.group(1) + json.dumps(new, ensure_ascii=False), raw)
else:
    layout = lambda data: json.dumps(data, indent=2, ensure_ascii=False) + ("\n" if raw.endswith("\n") else "")
    text, count = layout(after), 1 if layout(before) == raw else 0
if count != 1 or json.loads(text) != after:
    sys.exit(f'This cannot be done without changing the layout of the file. Change this under "env" yourself:\n  {line(new)}')
if how == "show":
    print("  now:   " + line(old) + "\n  then:  " + line(new))
else:
    fresh = path + ".new"
    with open(os.open(fresh, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as f: f.write(text)
    os.chmod(fresh, os.stat(path).st_mode & 0o777)
    os.replace(fresh, path)  # at once, so that Claude never reads half a file
EOF
}

[ -t 0 ] || stop "Please run this yourself, in a terminal."

# ---- Codex ----

CODEX=${NOTCH_CODEX_DIR:-${CODEX_HOME:-$HOME/.codex}}  # another folder only for the tests of this script
HOOKS=$CODEX/hooks.json
SCRIPT=$CODEX/session-notifier.sh
NOTES=$CODEX/session-notifier  # the script leaves an empty file there when a request goes back to Codex

# codex_hooks add|remove show|write   Shows or makes the change to hooks.json. Shows nothing if there is nothing to change.
codex_hooks() {
  python3 - "$HOOKS" "$SCRIPT" "$1" "$2" <<'EOF'
import copy, json, os, shutil, sys
path, script, action, how = sys.argv[1:]
backup = path + ".before-notch"
read = lambda file: open(file, encoding="utf-8").read()
is_ours = lambda group: any([script in hook.get("command", "") for hook in group["hooks"]])
raw = read(path) if os.path.exists(path) else None
try:
    before = json.loads(raw) if raw is not None else {}
    lists = before.get("hooks", {})
    if not all([isinstance(groups, list) for groups in lists.values()]): raise TypeError
    had = [event for event, groups in lists.items() if any([is_ours(group) for group in groups])]
except (ValueError, AttributeError, TypeError, KeyError):
    sys.exit("This does not look like a file with hooks for Codex: " + path)

ours = json.loads(read("src/codex/hooks.json").replace("@SCRIPT@", script))["hooks"] if action == "add" else {}
after, moved = copy.deepcopy(before), []
hooks = after.setdefault("hooks", {})
for event in had + [event for event in ours if event not in had]:
    old = hooks.get(event, [])
    place = next((i for i, group in enumerate(old) if is_ours(group)), len(old))  # where ours was, or else the end
    new = [group for group in old if not is_ours(group)]
    if place < len(new) and event not in ours: moved.append(event)
    new[place:place] = ours.get(event, [])
    if new == old: continue
    if how == "show": print(f'    "{event}": ' + (json.dumps(ours[event][0]) if event in ours else "taken out"))
    hooks[event] = new
    if not new: del hooks[event]
if how == "show":
    if moved: print("  Codex will ask you to review these again, because they move up: your other hooks for " + ", ".join(moved))
    sys.exit()

content = lambda data: {key: value for key, value in data.items() if value or key != "hooks"}
if action == "add" and raw is not None and not had: shutil.copy2(path, backup)
if action == "remove" and not os.path.exists(backup) and not content(after):
    os.remove(path)  # there was no such file before, and nobody else has added anything
    sys.exit()
text = json.dumps(after, indent=2, ensure_ascii=False) + ("" if raw and not raw.endswith("\n") else "\n")
if action == "remove" and os.path.exists(backup) and content(json.loads(read(backup))) == content(after): text = read(backup)
file = os.path.realpath(path)
with open(file + ".new", "w", encoding="utf-8") as f: f.write(text)
os.chmod(file + ".new", os.stat(file).st_mode & 0o777 if raw is not None else 0o600)
os.replace(file + ".new", file)  # at once, so that Codex never reads half a file
EOF
}

remove_from_codex() {
  change=$(codex_hooks remove show) || stop "Your hooks were left alone."
  if [ -z "$change" ] && [ ! -e "$SCRIPT" ]; then echo "The hooks for Codex are not installed."; exit 0; fi
  echo "This takes the Session Notifier out of Codex."
  echo "- It removes $SCRIPT"
  [ ! -d "$NOTES" ] || echo "- It removes $NOTES, with the empty files in it"
  if [ -n "$change" ]; then echo "- It takes its own hooks out of $HOOKS:"; echo "$change"; fi
  agreed "Do this?" || stop "All right."
  if [ -n "$change" ]; then codex_hooks remove write; fi
  [ ! -e "$SCRIPT" ] || rm "$SCRIPT"
  [ ! -d "$NOTES" ] || find "$NOTES" -empty -delete  # a file that is not empty is not ours
  [ ! -e "$HOOKS.before-notch" ] || rm "$HOOKS.before-notch"
  echo "Done. In sessions that are still open these hooks do nothing any more."
}

add_to_codex() {
  find_helper
  WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
  sed "s|@NOTCH_HELPER@|$HELPER|" src/codex/session-notifier.sh > "$WORK/script"
  sh -n "$WORK/script" || stop "The script for the hooks is damaged."
  current() { cmp -s "$WORK/script" "$SCRIPT"; }
  change=$(codex_hooks add show) || stop "Your hooks were left alone."
  if [ -z "$change" ] && current; then echo "The hooks for Codex are already installed and up to date."; exit 0; fi
  echo "This adds the Session Notifier to Codex, so that your sessions show on the notch."
  current || echo "- It copies a script ($(wc -l < "$WORK/script") lines, from src/codex/session-notifier.sh) to $SCRIPT
  When a request goes back to Codex, this script leaves an empty file in $NOTES"
  if [ -n "$change" ]; then echo "- It adds these hooks to $HOOKS. If you have that file already, a backup stays next to it:"; echo "$change"; fi
  agreed "Do this?" || stop "All right."
  cp "$WORK/script" "$SCRIPT.new"; mv "$SCRIPT.new" "$SCRIPT"
  if [ -n "$change" ]; then
    codex_hooks add write
    echo 'Done. Codex runs new hooks only after you have agreed. When you start it, it says "Hooks need review".'
    echo 'Choose "Trust all and continue", or read them there first.'
  else
    echo "Done. The hooks themselves have not changed, so Codex will not ask about them."
  fi
  echo "To take them out again: scripts/uninstall-hooks.sh codex"
}

action=add; client=
for word in "$@"; do
  case $word in --undo) action=remove ;; codex) client=codex ;; *) stop "Unknown word: $word. Use \"codex\", or nothing." ;; esac
done
if [ "$client" = codex ]; then
  [ -d "$CODEX" ] || stop "Codex was not found: there is no folder $CODEX."
  [ ! -e "$SCRIPT" ] || grep -q "^# Session Notifier: " "$SCRIPT" || stop "There is another script of that name: $SCRIPT"
  if [ $action = add ]; then add_to_codex; else remove_from_codex; fi
  exit 0
fi

# ---- Claude ----

[ -f "$SETTINGS" ] || stop "No settings file was found: $SETTINGS"
[ ! -e "$MOD" ] || ours || stop "There is another mod in $MOD."
listed() { python3 -c 'import json, sys; sys.exit(sys.argv[2] not in json.load(open(sys.argv[1])).get("env", {}).get("CLAUDE_CODE_PLUGIN_DIRS", "").split(":"))' "$SETTINGS" "$MOD" 2>/dev/null; }

if [ "${1:-}" = --undo ]; then
  if ! listed && [ ! -e "$MOD" ]; then echo "The mod is not installed."; exit 0; fi
  change=$(settings remove show) || stop "Your settings were left alone."
  echo "This takes the Session Notifier mod out of Claude Code."
  echo "- It removes $MOD"
  if listed; then echo "- It changes one line in $SETTINGS:"; echo "$change"; fi
  agreed "Do this?" || stop "All right."
  if listed; then settings remove write; fi
  [ ! -e "$MOD" ] || rm -r "$MOD"
  [ ! -e "$SETTINGS.before-notch" ] || rm "$SETTINGS.before-notch"
  echo "Done. Sessions that are open keep the mod until they are restarted."
  exit 0
fi

# Build the mod in a folder of its own and let Claude check it.
WORK=$(mktemp -d); trap 'rm -r "$WORK"' EXIT
find_helper
cp -r src/claude/session-notifier/. "$WORK/"
sed -i "s|@NOTCH_HELPER@|$HELPER|" "$WORK/hooks/session-notifier.mjs"
claude plugin validate "$WORK" > "$WORK/check.txt" 2>&1 < /dev/null || { cat "$WORK/check.txt"; stop "Claude does not accept the mod."; }
rm "$WORK/check.txt"
FILES=".claude-plugin/plugin.json hooks/hooks.json hooks/session-notifier.mjs"
current() { local f; for f in $FILES; do cmp -s "$WORK/$f" "$MOD/$f" || return 1; done; }

change=$(settings add show) || stop "Your settings were left alone."
if listed && current; then echo "The mod is already installed and up to date."; exit 0; fi
echo "This adds the Session Notifier mod to Claude Code, so that your sessions show on the notch."
current || echo "- It copies the mod ($(wc -l < "$WORK/hooks/session-notifier.mjs") lines, from src/claude/session-notifier) to $MOD"
if ! listed; then echo "- It changes one line in $SETTINGS, and keeps a backup next to it:"; echo "$change"; fi
agreed "Do this?" || stop "All right."
for f in $FILES; do mkdir -p "$(dirname "$MOD/$f")"; cp "$WORK/$f" "$MOD/$f.new"; mv "$MOD/$f.new" "$MOD/$f"; done
if ! listed; then
  cp -p "$SETTINGS" "$SETTINGS.before-notch"
  settings add write
fi
echo "Done. New sessions show on the notch. Sessions that are already open show up after a restart."
echo "To take it out again: scripts/uninstall-hooks.sh"
