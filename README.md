# Dressmaker Multiplayer

A BepInEx 5 plugin that adds a multiplayer "Dress-Off" mode to [Dressmaker](https://store.steampowered.com/app/4019220/).

Each round one player sets the brief (occasion, a character's style, must-haves); the host's lobby settings fix the fabric budget and sewing time. Everyone sews to the brief, the setter included. When every dress is in, everyone ranks all the dresses anonymously (your own included) and the points are added up Borda-style: with N dresses, 1st place on a ballot is worth N-1 points, last is worth 0, plus an optional bonus point for meeting every must-have. Unspent gold carries over, so saving in one round buys more fabric in the next. The host picks how many times the brief goes around the table (default once, so each player sets one round); the best total wins.

## Status

- [x] Separate multiplayer save profile (career saves are never touched)
- [x] Rounds built on the game's own commission system: objectives show in the sketchbook, cost cap enforced as a gold wallet; unspent gold carries over to the next round
- [x] Submission capture: dress JSON, photo, objective scores
- [x] Title screen **Multiplayer** button, Steam friends-only lobby, invites, ready-up, host settings, launch
- [x] "Invite to Game" / "Join Game" in the Steam friends list while you're in a lobby
- [x] **Join a friend** screen: friends currently in a lobby, with Steam avatars and Join buttons
- [x] Brief editor for the round's setter, rotating setters; the chosen character walks up to deliver the brief
- [x] Menus built from the game's own UI pieces (title-screen panel, buttons, option rows), so they match the main menu
- [x] Dress photos shared peer to peer (Steam Networking Messages)
- [x] Anonymous ranked-choice voting, round results, final podium, a look back at each round's best dress

## Install

Download `DressmakerMultiplayer-Setup-<version>.exe` from [Releases](../../releases) and run it. It finds your Steam Dressmaker folder, installs BepInEx 5 if you don't already have it, and installs the plugin.

- **Update:** run the newer installer; it installs over the old version in place.
- **Uninstall:** *Settings → Apps → Dressmaker Multiplayer*. If the installer added BepInEx, it's removed too. If you already had BepInEx, you're asked whether to remove it (say No if you use other BepInEx mods). Your multiplayer saves and submissions are kept.

Close the game first; the installer will ask you to. Every player needs the same plugin version.

Manual install: install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (win x64) into the Dressmaker folder and copy `DressmakerMultiplayer.dll` to `BepInEx/plugins/DressmakerMultiplayer/`.

## Build

Requires the .NET 8 SDK and Dressmaker installed. The project compiles against metadata-only reference assemblies in `lib/refs` (type and member signatures only). They come from the game and Unity, so they aren't in this repo: generate them once from your install with `tools/update-refs.ps1` (pass `-GameDir` if the game isn't at the default Steam path), and again after a game update.

```
dotnet build -c Release
```

If the game is installed at the default Steam path (or you pass `-p:GameDir=...`), the build also copies the DLL into `BepInEx/plugins`.

Installer: [Inno Setup 6](https://jrsoftware.org/isinfo.php), `installer/DressmakerMultiplayer.iss`.

## Releases

Releases are built by a private pipeline that holds the reference assemblies: it builds the plugin and the installer (with BepInEx bundled), smoke-tests a fresh install, an update and an uninstall in a fake game folder, and publishes the installer here. In game, a player on an older version sees **Update** next to a newer friend's circle, which downloads the latest release, installs it and restarts the game.

## Playing

Everything is in the menus: **Multiplayer** on the title screen to host or join a sewing circle; the round's setter gets the brief editor by itself; voting opens once every dress is in, and the host moves things on from the results screen. In a timed round, the clock in the top-left corner shows everyone how long is left. Esc opens the Dress-Off menu (settings, leave the circle, quit). To leave a match, use the pause menu's **Save and Quit**. There are no hotkeys.

This is an unofficial fan mod, not affiliated with Cozy Lives or Free Lives.
