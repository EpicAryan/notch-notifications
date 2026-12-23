#!/bin/bash
# Show all your Claude sessions on the notch, by adding the small mod in src/claude/session-notifier to Claude Code.
# Only you run this. It shows what it changes and asks first.
#
#   scripts/install-hooks.sh      add the mod, or bring an installed one up to date
#   scripts/uninstall-hooks.sh    take it out again
#
# Your settings file also holds a sign-in token. So only the one line that changes is ever shown, and the backup is as
# private as the file itself.
set -euo pipefail
cd "$(dirname "$0")/.."

CLAUDE=${NOTCH_CLAUDE_DIR:-$HOME/.claude}  # another folder only for the tests of this script
MOD=$CLAUDE/mods/session-notifier
SETTINGS=$CLAUDE/settings.json

stop() { echo "$1" >&2; echo "Nothing was changed." >&2; exit 1; }
agreed() { local answer; read -r -p "$1 Type yes: " answer; [ "$answer" = yes ]; }
ours() { grep -q '"name": "session-notifier"' "$MOD/.claude-plugin/plugin.json" 2>/dev/null; }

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
LOCAL=$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null < /dev/null | tr -d '\r')
HELPER="$(wslpath -u "$LOCAL")/SessionNotifier/notifier-hook.exe"
[ -f "$HELPER" ] || stop "The notch is not installed yet. Run scripts/build.sh first."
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
