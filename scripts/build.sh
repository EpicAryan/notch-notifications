#!/bin/bash
# Compile the notch, its helper and the tests with the C# compiler that ships with Windows,
# run the tests, then install the two programs in %LOCALAPPDATA%\SessionNotifier and start the notch.
#   scripts/build.sh          compile, test, install, start
#   scripts/build.sh --test   compile and test only
set -euo pipefail
cd "$(dirname "$0")/.."

CSC=/mnt/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe
if [ ! -f "$CSC" ]; then
  echo "The C# compiler that ships with Windows is missing: $CSC" >&2
  echo "Stopping here. Nothing was downloaded or changed." >&2
  exit 1
fi
mkdir -p build
BUILD=$(wslpath -w build)

compile() { # name of the program, kind, then source files
  local name=$1 kind=$2 file files=() extra=(); shift 2
  for file in "$@"; do files+=("$(wslpath -w "$file")"); done
  [ "$name" = notifier-hook ] || extra=("/win32manifest:$(wslpath -w src/app/app.manifest)")
  "$CSC" /nologo /utf8output /codepage:65001 /warn:4 /warnaserror+ /optimize+ /platform:x64 "/target:$kind" \
    "/out:$BUILD\\$name.exe" "${extra[@]}" "${files[@]}" | tr -d '\r'
}

compile tests exe src/shared/*.cs src/hook/HookEvent.cs $(ls src/app/*.cs | grep -v Program.cs) src/tests/*.cs & one=$!
compile notifier winexe src/shared/*.cs src/app/*.cs & two=$!
compile notifier-hook exe src/shared/*.cs src/hook/*.cs & three=$!
wait "$one"; wait "$two"; wait "$three"

chmod +x build/*.exe  # files written from the Windows side are not marked as programs
(./build/tests.exe --helper | sed 's/^All/Helper: all/' | tr -d '\r') & helper=$!  # the slower tests, next to the others
./build/tests.exe | tr -d '\r'
wait "$helper"
[ "${1:-}" = --test ] && exit 0

LOCAL=$(cd /mnt/c && /mnt/c/Windows/System32/cmd.exe /c 'echo %LOCALAPPDATA%' 2>/dev/null | tr -d '\r')
DEST="$(wslpath -u "$LOCAL")/SessionNotifier"
mkdir -p "$DEST"
if [ -f "$DEST/notifier.exe" ]; then "$DEST/notifier.exe" --quit || [ $? = 1 ]; fi  # a running program cannot be replaced
for try in 1 2 3 4 5 6 7 8 9 10; do
  if cp build/notifier.exe build/notifier-hook.exe "$DEST/" 2>/dev/null; then break; fi
  [ "$try" -lt 10 ] || { echo "Could not replace the programs in $LOCAL\\SessionNotifier. Are they still running?" >&2; exit 1; }
  sleep 0.3
done
/mnt/c/Windows/explorer.exe "$LOCAL\\SessionNotifier\\notifier.exe" || true  # started like a double-click, so it does not depend on WSL
echo "Installed in $LOCAL\\SessionNotifier and started. Its icon is beside the clock."
