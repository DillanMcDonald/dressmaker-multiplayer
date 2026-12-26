#!/bin/bash
# Mac uninstaller (the uninstall package's postinstall): removes the plugin and its Steam launch option, and the
# BepInEx mod loader too if this mod installed it. The multiplayer save folder, submissions and settings stay.
set -u
. "$(cd "$(dirname "$0")" && pwd)/common.sh"
say "---- Uninstalling Dressmaker Multiplayer"

GAME=$(find_game) || { say "Dressmaker not found; nothing to remove"; alert "Dressmaker wasn't found in your Steam library, so there was nothing to remove."; exit 0; }
say "Game folder: $GAME"
wait_game_closed || { say "Cancelled: game running"; exit 1; }

OURS=0; [ -f "$GAME/$PLUGIN_SUBDIR/$MARKER" ] && OURS=1
rm -f "$GAME/$PLUGIN_SUBDIR/DressmakerMultiplayer.dll" "$GAME/$PLUGIN_SUBDIR/THIRD-PARTY-NOTICES.txt" "$GAME/$PLUGIN_SUBDIR/$MARKER"
rmdir "$GAME/$PLUGIN_SUBDIR" 2>/dev/null
say "Plugin removed"

if [ "$OURS" = 1 ]; then
  # We put BepInEx there: take the loader away so the game runs unmodded. Its config and other mods' plugins stay.
  rm -rf "$GAME/BepInEx/core" "$GAME/BepInEx/cache" "$GAME/BepInEx/patchers"
  rm -f "$GAME/libdoorstop.dylib" "$GAME/run_bepinex.sh" "$GAME/.doorstop_version" "$GAME/changelog.txt"
  rmdir "$GAME/BepInEx/plugins" "$GAME/BepInEx" 2>/dev/null
  say "BepInEx removed"
  if close_steam; then
    clear_launch_option "run_bepinex.sh" || alert "Please clear Dressmaker's launch option in Steam (right-click Dressmaker > Properties)."
  else
    alert "Steam didn't close. Please clear Dressmaker's launch option in Steam (right-click Dressmaker > Properties)."
  fi
  reopen_steam
else
  say "BepInEx was there before this mod; left as is (and its launch option)"
fi
say "Done"
exit 0
