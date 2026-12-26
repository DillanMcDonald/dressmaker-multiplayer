#!/bin/bash
# Shared by the Mac installer and uninstaller scripts (copied next to each by build-pkg.sh).

APPID=4019220
STEAM="$HOME/Library/Application Support/Steam"
LOG="$HOME/Library/Logs/DressmakerMultiplayer-install.log"
MARKER=".installed-bepinex"   # in the plugin folder: we installed BepInEx, so the uninstaller may remove it
PLUGIN_SUBDIR="BepInEx/plugins/DressmakerMultiplayer"
HERE="$(cd "$(dirname "$0")" && pwd)"

mkdir -p "$(dirname "$LOG")"
say() { echo "$*"; echo "$(date '+%Y-%m-%d %H:%M:%S') $*" >> "$LOG"; }

# Dialogs only when a person is running the Installer app (not `installer -pkg` from a terminal or CI).
gui() { [ -z "${COMMAND_LINE_INSTALL:-}" ]; }
alert() {
  gui || return 0
  osascript - "$1" >/dev/null 2>&1 <<'EOF'
on run argv
  display dialog (item 1 of argv) buttons {"OK"} default button 1 with title "Dressmaker Multiplayer" with icon caution
end run
EOF
}
# ask "message" "Button A" "Button B" -> prints the button clicked ("" when there's no GUI)
ask() {
  gui || { echo ""; return 0; }
  osascript - "$1" "$2" "$3" 2>/dev/null <<'EOF'
on run argv
  set r to display dialog (item 1 of argv) buttons {item 2 of argv, item 3 of argv} default button 2 with title "Dressmaker Multiplayer"
  return button returned of r
end run
EOF
}

# The Dressmaker folder (the one holding Dressmaker.app), in any Steam library.
find_game() {
  local libs=("$STEAM") lib acf dir
  if [ -f "$STEAM/steamapps/libraryfolders.vdf" ]; then
    while IFS= read -r lib; do libs+=("$lib"); done < <(sed -nE 's/^[[:space:]]*"path"[[:space:]]+"(.*)"[[:space:]]*$/\1/p' "$STEAM/steamapps/libraryfolders.vdf")
  fi
  for lib in "${libs[@]}"; do
    acf="$lib/steamapps/appmanifest_$APPID.acf"
    [ -f "$acf" ] || continue
    dir="$lib/steamapps/common/$(sed -nE 's/^[[:space:]]*"installdir"[[:space:]]+"(.*)"[[:space:]]*$/\1/p' "$acf" | head -1)"
    if [ -d "$dir/Dressmaker.app" ]; then echo "$dir"; return 0; fi
  done
  dir="$STEAM/steamapps/common/Dressmaker"
  if [ -d "$dir/Dressmaker.app" ]; then echo "$dir"; return 0; fi
  return 1
}

game_running() { pgrep -f "Dressmaker.app/Contents/MacOS/Dressmaker" >/dev/null 2>&1; }

# Wait for the game to be closed; returns 1 if the person cancels (or there's no one to ask).
wait_game_closed() {
  while game_running; do
    say "Dressmaker is running"
    [ "$(ask "Dressmaker is running. Please quit the game, then click Retry." "Cancel" "Retry")" = "Retry" ] || return 1
  done
  return 0
}

steam_running() { pgrep -x steam_osx >/dev/null 2>&1; }

STEAM_WAS_RUNNING=0
# Steam rewrites its config when it exits, so it must be closed while the launch option is changed.
close_steam() {
  steam_running || return 0
  STEAM_WAS_RUNNING=1
  say "Closing Steam to set the launch option"
  osascript -e 'tell application "Steam" to quit' >/dev/null 2>&1
  for _ in $(seq 1 60); do steam_running || return 0; sleep 1; done
  say "Steam didn't close"
  return 1
}
reopen_steam() { [ "$STEAM_WAS_RUNNING" = 1 ] && open -g -a Steam >/dev/null 2>&1; return 0; }

# set_launch_option "<options>"  or  clear_launch_option "<marker>": every Steam account on this Mac.
each_localconfig() { local f; for f in "$STEAM"/userdata/*/config/localconfig.vdf; do [ -f "$f" ] && echo "$f"; done; }
set_launch_option() {
  local f r
  while IFS= read -r f; do
    r=$(osascript -l JavaScript "$HERE/vdf.js" set "$f" "$APPID" "$1" 2>&1) || { say "Couldn't update $f: $r"; return 1; }
    say "Launch option $r in $f"
  done < <(each_localconfig)
}
clear_launch_option() {
  local f r
  while IFS= read -r f; do
    r=$(osascript -l JavaScript "$HERE/vdf.js" clear "$f" "$APPID" "$1" 2>&1) || { say "Couldn't update $f: $r"; return 1; }
    say "Launch option $r in $f"
  done < <(each_localconfig)
}
