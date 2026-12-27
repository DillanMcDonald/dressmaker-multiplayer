#!/bin/bash
# Mac installer (the package's postinstall): BepInEx 5 (if not already there), the plugin, and the Steam launch
# option that starts the game through BepInEx. Installs for the current user only; no admin password.
# Running a newer installer updates in place.
set -u
. "$(cd "$(dirname "$0")" && pwd)/common.sh"
say "---- Installing Dressmaker Multiplayer $(cat "$HERE/payload/VERSION")"

GAME=$(find_game) || {
  say "Dressmaker not found"
  alert "Dressmaker wasn't found in your Steam library. Install Dressmaker through Steam, then run this installer again."
  exit 1
}
say "Game folder: $GAME"
wait_game_closed || { say "Cancelled: game running"; exit 1; }

# BepInEx: only when it isn't already installed, so an existing setup is left alone.
if [ ! -f "$GAME/BepInEx/core/BepInEx.dll" ]; then
  cp -R "$HERE/payload/bepinex/." "$GAME/" || { say "Copying BepInEx failed"; exit 1; }
  mkdir -p "$GAME/$PLUGIN_SUBDIR"
  touch "$GAME/$PLUGIN_SUBDIR/$MARKER"
  say "BepInEx installed"
else
  say "BepInEx already present; left as is"
fi
if [ -f "$GAME/run_bepinex.sh" ]; then
  # Point the launcher at the game, for running it outside Steam too.
  sed -i '' 's|^executable_name=""|executable_name="Dressmaker.app/Contents/MacOS/Dressmaker"|' "$GAME/run_bepinex.sh"
  # The launcher starts the game through arch with ARCHPREFERENCE=arm64,x86_64,
  # and on an Intel Mac arch rejects the whole list ("Unknown architecture: arm64")
  # so the game never starts. Intel Macs run it as x86_64 only.
  if [ "$(sysctl -n hw.optional.arm64 2>/dev/null)" != "1" ]; then
    sed -i '' 's|^archpreference="arm64,x86_64"|archpreference="x86_64"|' "$GAME/run_bepinex.sh"
    say "Intel Mac: launcher set to x86_64"
  fi
  chmod +x "$GAME/run_bepinex.sh"
fi

# The plugin. Before 0.4.0 the mod was called Dressmaker Versus; drop its plugin so the two never load together.
mkdir -p "$GAME/$PLUGIN_SUBDIR"
cp "$HERE/payload/DressmakerMultiplayer.dll" "$HERE/payload/THIRD-PARTY-NOTICES.txt" "$GAME/$PLUGIN_SUBDIR/" || { say "Copying the plugin failed"; exit 1; }
rm -rf "$GAME/BepInEx/plugins/DressmakerVersus"
xattr -dr com.apple.quarantine "$GAME/BepInEx" "$GAME/libdoorstop.dylib" "$GAME/run_bepinex.sh" 2>/dev/null
say "Plugin installed"

# Steam launch option: start the game through BepInEx.
OPTION="\"$GAME/run_bepinex.sh\" %command%"
if close_steam; then
  set_launch_option "$OPTION" || alert "The Steam launch option couldn't be set. In Steam, right-click Dressmaker > Properties, and under Launch Options enter:
$OPTION"
else
  alert "Steam didn't close, so its launch option couldn't be set. In Steam, right-click Dressmaker > Properties, and under Launch Options enter:
$OPTION"
fi
reopen_steam
say "Done"
exit 0
