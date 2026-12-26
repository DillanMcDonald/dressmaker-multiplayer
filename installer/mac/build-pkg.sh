#!/bin/bash
# Builds the Mac installer and uninstaller packages (run on macOS: needs pkgbuild and productbuild).
#
#   installer/mac/build-pkg.sh <version> <BepInEx macOS folder> <plugin dll> <output folder>
#
# The BepInEx folder is the unzipped BepInEx_macos_universal_<v>.zip (run_bepinex.sh, libdoorstop.dylib, BepInEx/).
# Out: DressmakerMultiplayer-<version>.pkg and DressmakerMultiplayer-Uninstall-<version>.pkg
set -euo pipefail
VERSION=$1 BEPINEX=$2 DLL=$3 OUT=$4
SRC="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$SRC/../.." && pwd)"
ID=io.github.dillanmcdonald.dressmaker-multiplayer
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$OUT"

# One component package per script set; no payload of their own (the files ride along with the scripts and
# are put in place by them, because the game folder is in the user's Steam library, wherever that is).
component() { # <name> <script> <identifier>
  local s="$WORK/$1/scripts"
  mkdir -p "$s"
  cp "$SRC/$2" "$s/postinstall"
  cp "$SRC/common.sh" "$SRC/vdf.js" "$s/"
  chmod +x "$s/postinstall"
  pkgbuild --nopayload --scripts "$s" --identifier "$3" --version "$VERSION" "$WORK/$1.pkg" >/dev/null
}

mkdir -p "$WORK/install/scripts/payload/bepinex"
cp -R "$BEPINEX/." "$WORK/install/scripts/payload/bepinex/"
mkdir -p "$WORK/install/scripts/payload/bepinex/BepInEx/plugins"
cp "$DLL" "$ROOT/THIRD-PARTY-NOTICES.txt" "$WORK/install/scripts/payload/"
echo "$VERSION" > "$WORK/install/scripts/payload/VERSION"
component install install.sh "$ID"
component uninstall uninstall.sh "$ID.uninstall"

product() { # <component> <distribution template> <output>
  local res="$WORK/res-$1"
  mkdir -p "$res"
  sed "s/@VERSION@/$VERSION/g" "$SRC/resources/$1-welcome.html" > "$res/welcome.html"
  sed "s/@VERSION@/$VERSION/g" "$SRC/resources/$1-conclusion.html" > "$res/conclusion.html"
  sed "s/@VERSION@/$VERSION/g; s/@ID@/$3/g" "$SRC/$2" > "$WORK/$1-distribution.xml"
  productbuild --distribution "$WORK/$1-distribution.xml" --resources "$res" --package-path "$WORK" "$4" >/dev/null
  echo "Built $4"
}
product install distribution.xml "$ID" "$OUT/DressmakerMultiplayer-$VERSION.pkg"
product uninstall distribution-uninstall.xml "$ID.uninstall" "$OUT/DressmakerMultiplayer-Uninstall-$VERSION.pkg"
