# Changelog

## 0.9.4

Everyone in a circle needs the same version: the **Update** button next to a friend's circle does it in a click.

**Mac**
- Fixed: on Intel Macs the game quit straight away after installing the mod. The installer now sets BepInEx's launcher to start the game as Intel. If you installed 0.9.3 on an Intel Mac, run the 0.9.4 installer.

## 0.9.3

Everyone in a circle needs the same version, so Windows players should update too: the **Update** button next to a friend's circle does it in a click.

**Mac**
- Dressmaker Multiplayer now runs on the Mac version of Dressmaker, and Mac and Windows players can share a circle. A Mac installer package finds the game in your Steam library, adds BepInEx and the mod, and sets Dressmaker's Steam launch option; a matching uninstaller package takes it all away again.
- The in-game **Update** button works on Mac too: it swaps the plugin and restarts through Steam, or opens the new installer package if it can't.

## 0.9.2

Works alongside 0.9.1: nothing here changes what players send each other.

**My dresses**
- Every dress you hand in is kept in the multiplayer save's own sketchbook, on the game's past-dress pages: photo, brief, scores and the mannequin to turn. Story dresses never appear there, and multiplayer dresses never appear in the story game.
- A new **My dresses** button on the Multiplayer screen opens that sketchbook at your newest dress. Photo Mode shows it in the studio in 3D; closing the sketchbook goes back to the title screen.

**Rounds**
- Fabric and accessories you bought but didn't use stay in your inventory for the rest of the match. A new match starts with none.
- The voting screen no longer has a "Count the votes" button. In timed matches the clock closes the vote; in untimed matches the host can still count early from the match menu, so one idle player can't hold everyone up.

## 0.9.1

Everyone in a match needs this version: dresses now carry their studio backdrop.

**3D view**
- Drag the dress to turn it and scroll to zoom. Before, only the arrows worked, because the hidden ballot still counted as a pause screen.
- A dress is shown in its maker's studio: the backdrop and light colour they chose for its photo. Yours comes back when you return to the vote.
- The must-have bars fit their card at any screen size and shape (ultrawide included), and keep fitting if the card or window changes size.

**Leaving**
- If someone leaves and they were the last other player, the match waits the full 3 minutes for them to come back, rather than ending at once. This covers a misclick on "Leave the circle" or a crash back to the title. They can rejoin from **Join a friend's circle** (it says "Rejoin"). With more players left, the match still carries on without them straight away.

## 0.9.0

**Medals for places**
- Places are medals now: gold for 1st, silver for 2nd, bronze for 3rd, and a plain filled one after that. In muted shades that suit the game. The same medal shows in the ranking strip, beside each dress on the ballot and in the round results.
- "Yours" is a small rounded tag to match, in a soft red.

**A podium for everyone**
- The final podium has a step for every player, not just the top three. The winner stands in the middle, then 2nd on the left, 3rd on the right, and so on outwards, each step lower.
- Steps are coloured gold, silver and bronze, then plain. Players who tie stand at the same height in the same colour.

**Ties**
- When dresses tie for best dress, the round results show them side by side, each with its name and who made it: "It's a tie!" (or "A 3-way tie!").

**Kept apart from the story game**
- Steam achievements can't be earned in multiplayer. Before, an expensive dress, a ruffle skirt or max quality in a match could unlock the story game's achievements.
- Leaving multiplayer now clears the match's progress from memory and puts the story game back on its own save slot. Saving story progress refuses to run if multiplayer progress is still loaded. Your story save, unlocks, gold and tutorials stay as you left them. (Multiplayer has always used its own save folder; this closes the last gaps.)

## 0.8.0

Everyone in a match needs this version: hand-ins now carry each dress and its scores.

**Voting, made clearer**
- The ballot has a **Your ranking** strip: one slot per place, filling in as you click dresses. Click a slot to take that pick back.
- The place badge and "Yours" sit beside each photo, not on it.
- A line above the dresses says what to do next: "Click your favourite dress first", "Now click your 2nd favourite"... through to "All ranked!".
- Every dress shows how it did against the brief, with the sketchbook's own must-have bars (quality, styles, colours and so on, with a tick when met).
- **See it in 3D** on each dress puts it on the photo studio's mannequin to turn and zoom. The studio's photo tools are put away: just the dress, the arrows to turn and zoom it, its must-have scores under them, and a card on the left to go back. Your picks are kept while you look.
- The vote's clock shows the whole time, not just the last 30 seconds.

**House rules**
- Sewing time now starts at **20 minutes** (was 15). The host can still change it.
- Whoever sets the brief can change **this round's budget and sewing time** again. They start from the lobby's.

**Photos**
- Dress photos are square everywhere (ballot, results, look back), so the top and bottom aren't cut off any more.

**Screen tidying**
- The status bar at the top fades while the pointer is over it (as the sewing clock does), so it never hides the game's buttons. The clock has a third spot, bottom right, if both its usual spots are taken.

**Fewer notes**
- Dropped the ones that repeated what's already on screen: the round's start (the page-turn says it), "the brief is in your sketchbook" (the gold note says it a moment later), and "time to vote" (the ballot opens).
- Handing in is one note now: must-haves met, gold spent and gold saved.

## 0.7.0

Everyone in a match needs this version.

**Nobody gets left behind**
- The host now keeps a running note of where the match is (the round, what's happening, who's handed in and who's voted), and every game checks itself against it.
- If a message goes missing on the way and your game falls behind (still sewing when everyone's voting, say), it notices within a few seconds and catches up with the host, keeping your dress in progress.
- If your brief, dress or vote never reached the host, your game sends it again until it's in. Nothing gets counted twice.
- Testers can pretend messages were lost with the new `DropMessages` setting under `[Testing]`. Leave it empty to play.

## 0.6.0

Everyone in a match needs this version: photos and catch-ups travel in a new form.

**Dropping out and coming back**
- If someone's game crashes or their connection drops mid-match, they keep their seat for **3 minutes**. Everyone sees "lost their connection", and they show as *reconnecting* in the match menu and waiting lines.
- Their game comes back by itself: after a crash, starting Dressmaker again goes straight back to the match; after a dropped connection, it rejoins as soon as Steam is back.
- The host catches them up on everything: the round, the brief, the clock, who's handed in, the votes, the scores, the photos and the look back. They pick up sewing (or voting) where the match is now, with their piggy bank intact.
- Anything they handed in or voted while cut off is sent again once they're back.
- If the host is the one who drops, someone else takes over hosting as before, and the old host comes back as a guest.
- Leaving on purpose (Leave the circle, Save and Quit, Quit to desktop) still counts straight away; nobody waits for you.
- If they don't make it back in time, the match carries on without them, as before. The host can still skip a brief, call time or count the votes rather than wait.
- The join list shows **Rejoin** for your own match still in progress, and other circles that are mid-match can't be joined.

## 0.5.2

- **Shuffle it all** (and the brief you start from) now picks a client too, and the style must-haves are that client's own styles. Stricter briefs ask for more of them.

## 0.5.1

- **Ready** in the lobby now keeps the game's own brown outline while you're ready, instead of a ring that was hard to see.
- The multiplayer intro mentions who the dress is for, matching the new Client picker.

## 0.5.0

Everyone in a match needs this version: the brief is sent in a new form, and the lobby offers an update to anyone still on 0.4.0.

**Writing the brief**
- **Occasion:** pick one from the list, or switch to **In my own words** and type your own. Your words show at the desk, in the sketchbook and on the results.
- **Client** replaces "In the style of": one entry per character, with a portrait and the styles they're known for. They walk up to the desk with the brief, and the sketchbook reads "Adora's commission". Style targets are now yours to set as must-haves.
- The brief screen no longer repeats the round in its title, and the sketchbook drops the "Reward: 0" line.

**Sewing and handing in**
- The shop is fully stocked and works again (unfinished fabrics no longer break it).
- Handing in can't get stuck any more, and you can type the dress's name.
- "Sell off the rack" and gifting are hidden in the photo studio during a match.
- The clock sits in a framed card like the gold counter, with dark text that fits, and no longer covers a sketchbook tab.
- Clearer gold notices: what the commission paid, and what's in the piggy bank for next round.
- **Call time** in the match menu, and clearer waiting messages after you hand in or vote.

**Results**
- Dress photos keep their shape (no more stretching), the best dress's photo shows on the round results, and the results list shows each player's Steam picture.
- A dress that wasn't handed in counts as meeting 0 of the brief's must-haves (not 0/0).

**Lobby**
- The Ready button shows a brown ring when you're ready, instead of turning green.

## 0.4.0

First public release. The mod was called Dressmaker Versus before; installing this updates it in place and carries over your settings and saves.

**The Dress-Off**
- Each round, one player sets the brief (the occasion, a character's style, must-haves) and everyone sews to it, the setter included.
- When every dress is in, everyone ranks all the dresses anonymously. Points are added up Borda-style, with an optional bonus point for meeting every must-have.
- Round results, a winner animation, a final podium and a look back at each round's best dress, then straight back to the lobby.

**New in this version**
- Name your dress when you hand it in. The name shows on the ballots, the results and the look-back. If time runs out you get 20 seconds to name it.
- **Number of rounds** in the lobby: how many times the brief goes around the table (once by default).
- Unspent gold carries over to the next round, so saving now buys more fabric later.
- A warning sound and a pulsing clock when a third of the time is left.
- Player avatars in the lobby list, and cleaner avatar frames everywhere.
- The Ready button turns green, and clicking it again un-readies you.
- The desk bell is switched off during a match.
- If a friend's circle is on a newer version, an **Update** button downloads it, installs it and restarts the game.
- Matches work with 2 players.
