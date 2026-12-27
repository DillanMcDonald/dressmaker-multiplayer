#!/bin/bash
# Smoke test for the Mac packages: install, update, uninstall, a BepInEx that was there first, a second Steam
# library. Mirrors the Windows installer test in CI.
#
#   installer/mac/smoke-test.sh <install.pkg> <uninstall.pkg>
#
# By default it runs the packages' scripts against a fake home folder (safe on any Mac: Steam control is stubbed).
# With REAL_INSTALLER=1 it runs the packages through macOS's `installer` into the real home folder (CI runners only).
set -euo pipefail
PKG=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
UNPKG=$(cd "$(dirname "$2")" && pwd)/$(basename "$2")
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
APPID=4019220

if [ "${REAL_INSTALLER:-0}" = 1 ]; then
  H="$HOME"
  [ ! -e "$H/Library/Application Support/Steam" ] || { echo "Refusing: a real Steam folder exists here"; exit 1; }
else
  H="$WORK/home"
  # Stub: Steam is never running, so the real Steam (if any) is never closed.
  mkdir -p "$WORK/shim"
  printf '#!/bin/bash\nfor a in "$@"; do [ "$a" = steam_osx ] && exit 1; done\nexec /usr/bin/pgrep "$@"\n' > "$WORK/shim/pgrep"
  chmod +x "$WORK/shim/pgrep"
  pkgutil --expand "$PKG" "$WORK/in"
  pkgutil --expand "$UNPKG" "$WORK/un"
fi
STEAM="$H/Library/Application Support/Steam"

run() { # run <pkg> <expanded dir>
  if [ "${REAL_INSTALLER:-0}" = 1 ]; then installer -pkg "$1" -target CurrentUserHomeDirectory
  else (cd "$2" && HOME="$H" PATH="$WORK/shim:$PATH" COMMAND_LINE_INSTALL=1 bash "$(ls -d "$2"/*.pkg)/Scripts/postinstall"); fi
}
install_mod() { run "$PKG" "$WORK/in"; }
uninstall_mod() { run "$UNPKG" "$WORK/un"; }
expect() { if { [ -e "$1" ] && [ "$2" = no ]; } || { [ ! -e "$1" ] && [ "$2" = yes ]; }; then echo "FAIL: expected $1 to exist: $2"; exit 1; fi; }
option() { osascript -l JavaScript "$(dirname "$0")/vdf.js" get "$1" "$APPID"; }

fake_game() { # fake_game <library> : a Dressmaker install with its app manifest
  mkdir -p "$1/steamapps/common/Dressmaker/Dressmaker.app/Contents/MacOS"
  echo fake > "$1/steamapps/common/Dressmaker/Dressmaker.app/Contents/MacOS/Dressmaker"
  printf '"AppState"\n{\n\t"appid"\t\t"%s"\n\t"installdir"\t\t"Dressmaker"\n}\n' "$APPID" > "$1/steamapps/appmanifest_$APPID.acf"
  echo "$1/steamapps/common/Dressmaker"
}
fake_accounts() { # two Steam accounts: one has a Dressmaker entry already, one doesn't
  mkdir -p "$STEAM/userdata/111/config" "$STEAM/userdata/222/config"
  cat > "$STEAM/userdata/111/config/localconfig.vdf" <<'EOF'
"UserLocalConfigStore"
{
	"friends"
	{
		"PersonaName"		"Someone \"quoted\""
	}
	"Software"
	{
		"Valve"
		{
			"Steam"
			{
				"apps"
				{
					"4019220"
					{
						"LastPlayed"		"1766700000"
						"Playtime"		"42"
					}
					"440"
					{
						"LaunchOptions"		"-novid"
					}
				}
			}
		}
	}
}
EOF
  printf '"UserLocalConfigStore"\n{\n\t"WebStorage"\n\t{\n\t\t"x"\t\t"1"\n\t}\n}\n' > "$STEAM/userdata/222/config/localconfig.vdf"
}

mkdir -p "$STEAM/steamapps"
GAME=$(fake_game "$STEAM")
fake_accounts
P="$GAME/BepInEx/plugins/DressmakerMultiplayer"
A="$STEAM/userdata/111/config/localconfig.vdf"; B="$STEAM/userdata/222/config/localconfig.vdf"
WANT="\"$GAME/run_bepinex.sh\" %command%"

install_mod
expect "$P/DressmakerMultiplayer.dll" yes
expect "$P/.installed-bepinex" yes
expect "$GAME/libdoorstop.dylib" yes
expect "$GAME/BepInEx/core/BepInEx.dll" yes
[ -x "$GAME/run_bepinex.sh" ] || { echo "FAIL: run_bepinex.sh not executable"; exit 1; }
grep -q '^executable_name="Dressmaker.app/Contents/MacOS/Dressmaker"' "$GAME/run_bepinex.sh" || { echo "FAIL: executable_name"; exit 1; }
# The launcher's arch preference must be one this Mac's arch accepts, or the game never starts.
PREF=$(sed -n 's/^archpreference="\(.*\)"/\1/p' "$GAME/run_bepinex.sh")
ARCHPREFERENCE="$PREF" arch /usr/bin/true || { echo "FAIL: arch rejects launcher preference '$PREF' on $(uname -m)"; exit 1; }
[ "$(option "$A")" = "$WANT" ] || { echo "FAIL: launch option (account with entry): $(option "$A")"; exit 1; }
[ "$(option "$B")" = "$WANT" ] || { echo "FAIL: launch option (account without entry): $(option "$B")"; exit 1; }
grep -q '"Playtime"' "$A" && grep -q '"-novid"' "$A" && grep -q 'Someone \\"quoted\\"' "$A" || { echo "FAIL: other Steam settings not kept"; cat "$A"; exit 1; }
echo "Fresh install OK"

# An update over a pre-rename install (Dressmaker Versus) removes the old plugin folder.
mkdir -p "$GAME/BepInEx/plugins/DressmakerVersus"; echo old > "$GAME/BepInEx/plugins/DressmakerVersus/DressmakerVersus.dll"
cp "$A" "$WORK/a-before"
install_mod
expect "$P/DressmakerMultiplayer.dll" yes
expect "$GAME/BepInEx/plugins/DressmakerVersus" no
cmp -s "$A" "$WORK/a-before" || { echo "FAIL: update rewrote an unchanged Steam config"; exit 1; }
echo "Update (reinstall over existing) OK"

mkdir -p "$GAME/BepInEx/config"; echo keep > "$GAME/BepInEx/config/dressmaker.multiplayer.cfg"
uninstall_mod
expect "$P/DressmakerMultiplayer.dll" no
expect "$GAME/libdoorstop.dylib" no
expect "$GAME/run_bepinex.sh" no
expect "$GAME/BepInEx/core/BepInEx.dll" no
expect "$GAME/BepInEx/config/dressmaker.multiplayer.cfg" yes
expect "$GAME/Dressmaker.app/Contents/MacOS/Dressmaker" yes
[ -z "$(option "$A")" ] && [ -z "$(option "$B")" ] || { echo "FAIL: launch option not cleared"; exit 1; }
grep -q '"-novid"' "$A" || { echo "FAIL: another game's launch option was touched"; exit 1; }
echo "Uninstall OK (BepInEx installed by us was removed, launch option cleared, game and settings kept)"

# A BepInEx that was there before us is left alone, and so is its launch option.
mkdir -p "$GAME/BepInEx/core"; echo x > "$GAME/BepInEx/core/BepInEx.dll"; echo x > "$GAME/libdoorstop.dylib"
printf '#!/bin/sh\nexecutable_name=""\n' > "$GAME/run_bepinex.sh"
for f in "$A" "$B"; do osascript -l JavaScript "$(dirname "$0")/vdf.js" set "$f" "$APPID" "$WANT" >/dev/null; done
install_mod
expect "$P/DressmakerMultiplayer.dll" yes
expect "$P/.installed-bepinex" no
uninstall_mod
expect "$P/DressmakerMultiplayer.dll" no
expect "$GAME/BepInEx/core/BepInEx.dll" yes
expect "$GAME/libdoorstop.dylib" yes
[ "$(option "$A")" = "$WANT" ] || { echo "FAIL: pre-existing setup's launch option was cleared"; exit 1; }
echo "Uninstall OK (pre-existing BepInEx kept)"

# The game in a second Steam library.
rm -rf "$STEAM/steamapps/common" "$STEAM/steamapps/appmanifest_$APPID.acf"
LIB="$H/Games/SteamLibrary"
GAME2=$(fake_game "$LIB")
printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' "$STEAM" "$LIB" > "$STEAM/steamapps/libraryfolders.vdf"
install_mod
expect "$GAME2/BepInEx/plugins/DressmakerMultiplayer/DressmakerMultiplayer.dll" yes
[ "$(option "$A")" = "\"$GAME2/run_bepinex.sh\" %command%" ] || { echo "FAIL: launch option for second library"; exit 1; }
uninstall_mod
expect "$GAME2/BepInEx/plugins/DressmakerMultiplayer/DressmakerMultiplayer.dll" no
echo "Second Steam library OK"

# No game at all: the installer fails cleanly.
rm -rf "$LIB"
if install_mod >/dev/null 2>&1; then echo "FAIL: install succeeded without a game"; exit 1; fi
echo "No game: install refused OK"
echo "ALL MAC INSTALLER TESTS PASSED"
