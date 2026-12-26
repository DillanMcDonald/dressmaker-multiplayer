# Dressmaker Multiplayer (Unofficial Mod)

**Sew against your friends in [Dressmaker](https://store.steampowered.com/app/4019220/).** Take turns writing a brief, everyone sews a dress for it, then you all vote on the best one without knowing whose is whose.

![A client at the desk with the round's brief](docs/images/client.jpg)

**[⬇ Download the installer](../../releases/latest)** · Windows & Mac · Free · Your career save is never touched

---

## Install

**Windows**

1. Download **`DressmakerMultiplayer-Setup-….exe`** from the [latest release](../../releases/latest).
2. Close Dressmaker, then run the installer and click through it. It finds the game for you.
3. Start Dressmaker from Steam. You'll see **Multiplayer** on the title screen.

> **"Windows protected your PC"?** The installer isn't code-signed, so Windows may warn you. Click **More info → Run anyway**.

**Mac**

1. Download **`DressmakerMultiplayer-….pkg`** from the [latest release](../../releases/latest).
2. Quit Dressmaker, then open the package and click through it. It finds the game in your Steam library and sets it up to load the mod (Steam closes for a moment and opens again). No admin password needed.
3. Start Dressmaker from Steam. You'll see **Multiplayer** on the title screen.

> **"Apple could not verify…"?** The package isn't signed by an Apple developer, so macOS blocks it the first time. Click **Done**, then open **System Settings → Privacy & Security**, scroll down, and click **Open Anyway** next to the Dressmaker Multiplayer message.

Mac and Windows players can sew in the same circle.

Everyone who plays needs the mod installed. That's it — there's nothing else to set up.

![The title screen with the Multiplayer button](docs/images/title.jpg)

## Play with friends

1. **One person hosts.** *Multiplayer → Host a sewing circle.*
2. **Everyone else joins.** *Multiplayer → Join a friend's circle*, then **Join** next to your friend's name. (Or use **Invite a friend**, or *Join Game* in the Steam friends list.)
3. **Everyone clicks Ready to sew**, and the host clicks **Let's sew!**

You need at least 2 players, and up to 8 can play.

![The lobby, with the host's house rules](docs/images/lobby.jpg)

## How a round works

**1. One player writes the brief.** Pick the occasion (from the list, or type your own), the client, a minimum quality and up to six must-haves. Stuck for ideas? **Shuffle it all** writes a whole brief for a random client, in their style.

![Writing the brief](docs/images/brief.jpg)

**2. The client brings it to everyone's desk.** Accept the commission and the brief is in your sketchbook.

**3. Everyone sews**, the brief-writer included. You get the fabric budget to spend in the shop, and the clock in the top-left shows how long is left. Hand in your dress the usual way and give it a name.

![The brief in the sketchbook, with the round's clock](docs/images/sketchbook.jpg)

**4. Everyone votes.** When the last dress is in, you all rank every dress, your own too, without seeing names. Then the results show who sewed what.

**5. Next round, the next player writes the brief.** After the last round, the podium shows the winner, and you can look back at each round's best dress.

<p align="center"><img src="docs/images/dress.jpg" width="360" alt="A finished dress from a match"></p>

### Scoring

- With N dresses, your 1st choice gets N−1 points, your 2nd gets N−2, and so on down to 0.
- If the host turns it on, a dress that meets every must-have gets 1 bonus point.
- Most points over all the rounds wins.

### House rules (the host picks)

| Setting | What it does |
|---|---|
| **Fabric budget** | Gold everyone gets each round to spend on fabric. Whatever you don't spend carries over to the next round. |
| **Sewing time** | How long each round lasts (up to 60 minutes, or no limit). |
| **Number of rounds** | How many times the brief goes around the table. *Once around* = everyone writes one brief. |
| **Surprise brief difficulty** | How demanding **Shuffle it all** makes the brief: *Easygoing*, *Particular* or *Fussy*. |
| **Bonus point** | 1 extra point for meeting every must-have. |

### Handy to know

- **Esc** opens the Dress-Off menu (settings, call time, leave the circle).
- There are no hotkeys. Everything is in the menus.
- The whole shop is unlocked in matches, and matches use their own save, so your career is left alone.

## Updating

If a friend has a newer version, you'll see **Update** instead of **Join** next to their circle. Click it, the game restarts on the new version, and you can join. (You can also just run the newer installer.)

Everyone in a match must be on the same version.

## Uninstalling

**Mac:** download **`DressmakerMultiplayer-Uninstall-….pkg`** from the [latest release](../../releases/latest) and open it. If the mod's installer added BepInEx, that goes too and Dressmaker's Steam launch option is cleared; a BepInEx you had before is left alone.

**Windows:** *Windows Settings → Apps → **Dressmaker Multiplayer (mod for Dressmaker)** → Uninstall.*

The uninstaller itself is `unins000.exe` in your Dressmaker game folder (in Steam: right-click Dressmaker → *Manage → Browse local files*). You can run it from there too.

Don't see it in Apps? Then the mod wasn't put there by the installer (for example, you copied the DLL in by hand). Run the installer once and it will show up.

If the installer added BepInEx (the mod loader), it's removed as well. If you already had BepInEx for other mods, you'll be asked first — say **No** to keep your other mods working.

## Questions

**Will this mess up my save?** No. Matches use a separate save; your career save is never written to.

**I already use other BepInEx mods.** That's fine. The installer sees BepInEx is there and leaves it alone.

**I can't see my friend's circle.** Make sure you're Steam friends, they're hosting, and you've both got the mod. Then click **Look again**. Or ask them to use **Invite a friend**.

**What's new?** See the [changelog](CHANGELOG.md).

---

## For developers

<details>
<summary>Building from source</summary>

A [BepInEx 5](https://github.com/BepInEx/BepInEx) plugin (HarmonyX, Unity uGUI/TMP, Steamworks.NET). Lobbies are Steam friends-only lobbies with the host as authority; dress photos go peer to peer over Steam Networking Messages.

Requires the .NET 8 SDK and Dressmaker installed. The project compiles against metadata-only reference assemblies in `lib/refs`. They come from the game and Unity, so they aren't in this repo: generate them once from your install with `tools/update-refs.ps1` (pass `-GameDir` if the game isn't at the default Steam path), and again after a game update.

```
dotnet build -c Release
```

If the game is at the default Steam path (or you pass `-p:GameDir=...`), the build also copies the DLL into `BepInEx/plugins`.

The installer uses [Inno Setup 6](https://jrsoftware.org/isinfo.php): `installer/DressmakerMultiplayer.iss`. The Mac packages are built on macOS by `installer/mac/build-pkg.sh` (pkgbuild/productbuild; the scripts put the files in the user's Steam library and set the launch option), and `installer/mac/smoke-test.sh` checks install, update and uninstall against a fake home folder.

Releases are built by a private pipeline that holds the reference assemblies. It builds the plugin, the Windows installer and the Mac packages (each with BepInEx bundled), tests a fresh install, an update and an uninstall, and publishes them here. The in-game **Update** button downloads the plugin DLL from the latest release.

</details>

---

## Credits

**[Dressmaker](https://store.steampowered.com/app/4019220/) is made by Cozy Lives and published by Free Lives.** All the game's art, characters, writing and content are theirs, including everything in the screenshots above. This mod doesn't include any of the game's files; it runs inside your own copy, so you need to own the game. If you enjoy it, please support them by buying Dressmaker and leaving a review.

This is an **unofficial fan mod**. It isn't made, endorsed or supported by Cozy Lives or Free Lives, so please don't send them bug reports about it — [open an issue here](../../issues) instead.

The installer includes the [BepInEx](https://github.com/BepInEx/BepInEx) mod loader, unchanged, with [HarmonyX](https://github.com/BepInEx/HarmonyX), [MonoMod](https://github.com/MonoMod/MonoMod), [Mono.Cecil](https://github.com/jbevain/cecil) (all MIT) and [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) (LGPL-2.1). Their licenses are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is also installed next to the mod.

The mod's own code is under the [MIT license](LICENSE). That covers the code only, not the game or its content.
