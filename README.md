# Dressmaker Versus

A BepInEx 5 plugin that adds a multiplayer "Dress-Off" mode to [Dressmaker](https://store.steampowered.com/app/4019220/).

Each round one player is the judge and writes the brief (theme, a character's style, objectives, cost cap, time limit); everyone else designs a dress for it. Dresses are submitted anonymously and the judge ranks them. Everyone judges once.

## Status

- [x] Separate versus save profile (career saves are never touched)
- [x] Rounds built on the game's own commission system: objectives show in the sketchbook, cost cap enforced as a gold wallet
- [x] Submission capture: dress JSON, photo, objective scores
- [x] Title screen **Multiplayer** button, Steam friends-only lobby, invites, ready-up, host settings, launch
- [x] Judge brief editor, random judge rotation, designers start automatically
- [ ] Sending dresses/photos to the judge (Steam P2P)
- [ ] Anonymous ranking screen, scoring, final podium

## Install

1. Install [BepInEx 5](https://github.com/BepInEx/BepInEx/releases) (win x64) into the Dressmaker folder.
2. Copy `DressmakerVersus.dll` to `BepInEx/plugins/DressmakerVersus/`.

Every player needs the same plugin version.

## Build

Requires the .NET 8 SDK and a local Dressmaker install (the project references the game's assemblies from its install folder; set `GameDir` in the `.csproj` if yours differs).

```
dotnet build -c Release
```

The build copies the DLL into the game's `BepInEx/plugins` folder.

## Keys

| Key | Where | Action |
|---|---|---|
| F10 | Title | Open the multiplayer lobby (same as the button) |
| F9 | Title / in game | Enter the solo versus sandbox / leave versus and return to title |
| F8 | Solo sandbox | Start a round from `BepInEx/DressmakerVersus/brief.json` |
| F7 | Versus | View the latest submitted dress in the photo studio |
| F6 | Match host | Advance to the next judge (until the judging screen exists) |

This is an unofficial fan mod, not affiliated with Cozy Lives or Free Lives.
