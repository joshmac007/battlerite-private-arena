# Private Arena simulator

Private Arena runs a separately implemented match inside a copy of Battlerite's executable. It uses the game's Trials of Mount Aras assets and champion-selection prefab. Its own server implements combat for Vesper, Nacre and adaptations of 28 retail champions. The hosting instructions below apply to that simulator.

## Practice on one PC

After Setup, run **Practice with Bots.cmd**. Choose a team size and a simulated round-trip delay (0–500 ms). The launcher starts a private host, fills the remaining seats with bots, opens the game and closes the host when you exit. The default is 3v3 with 100 ms added delay. Bots use the same targeting, cooldown and elimination rules as human players.

## Install on each player's PC

1. Use Windows with 64-bit Python 3.12 and a Steam installation of Battlerite. This client was built for the Arena retail build 25058153. The installer checks the game file hashes before preparing the copy.
2. Extract this zip into its own writable folder outside Steam, for example Documents\Private Arena. Keep about 3 GB free for the game copy, plus space for Python dependencies.
3. Double-click **Setup.cmd**. It installs the pinned Python packages in this folder and asks for the path to the player's own Steam Battlerite folder. It creates a separate modded player under **client**. Each friend runs this step on their own machine.

## Start a match

1. One person runs **Host Room.cmd**. Choose 1, 2 or 3 players per team. A dedicated host can run this command without installing the game client. Choose the host PC's IPv4 address reachable by both players over the same LAN or an existing private VPN. Use **127.0.0.1** for a same-PC test.
2. Leave the host window open. It writes **room-invite.json** alongside the launcher. Share that file privately with the other player. It contains the host address, its TLS certificate and a room secret. Restarting the host issues a fresh invitation.
3. Every player runs **Join Room.cmd**, selects the invitation and enters a name. Inside the game, click a champion, choose two battlerites and click **Lock in champion** (or press Enter). Picking another rite replaces the oldest selected rite. Seats alternate between Mint and Gold as players connect. The match starts when all seats are locked in.
4. The host listens on **TCP 25495** on the chosen interface. For two PCs, that port must be reachable over the chosen LAN or VPN. Configure the host firewall for that network if necessary. The mod keeps the game's normal service endpoints on loopback. A separate relay connects to the host in the invitation.

## Controls and win condition

Move with WASD. Left-click and right-click aim your primary and secondary at the cursor. The 1 and 2 keys target the nearest living enemy. Aim a healing ability at a teammate or use its shortcut to help the most injured ally in range. Hold a movement direction to steer a dash. Esc exits.

Everyone starts each round at 100 HP. Bolts hit the first enemy along the aim line. Wave attacks can hit multiple enemies. An eliminated player waits for the next round. Eliminate the entire opposing team to win a round, and win two rounds to take the match. At the result screen, everyone presses Enter to return to champion selection. Leaving during a match resets the room and frees the seat for someone to rejoin.

Watch the team-colored line for an incoming aimed strike. A circle around a caster warns of a wave. A finisher marks a spot on the ground before impact; move out of the circle to dodge it. The HUD shows health, shield, marks, scores, energy, cooldowns and the relay's most recent round-trip time.

Ordinary hits grant 8 energy. Each round starts at 25. Each EX costs 25 and shares its base slot's cooldown. Shields normally last three seconds.

## The retail roster in Private Arena

The 28 retail champions use models, textures and available idle/run clips from each player's Steam installation. Each has seven named retail ability slots adapted to private-server combat, two private EX variants and four private battlerites. Casts use private rules for strikes, healing allies, pulls, pushes, slows, wards, dashes and finishers. Retail-specific pets, transformations and other unique mechanics are simplified. The two original champions use their own dedicated kits and battlerites below.

## Vesper

| Input | Ability | Effect |
|---|---|---|
| 1 / LMB | Chime | Aimed note. Hits grant Resonance. |
| 2 / RMB | Undertone | A low note slows its target. |
| Space | Echo Step | Dash and leave a recall anchor. |
| Q | Backbeat | Return to the echo. Cross an enemy to damage and mark them. |
| E | Hush | Raise a three-second damage shield. |
| R | Canticle | Recover health without exceeding 100. |
| F | Death Knell | Spend three Resonance to strike the opponent. |
| 3 | Discord | EX Undertone. Knock the target back. |
| 4 | Sanctuary | EX Hush. Restore health and raise a stronger shield. |

Choose two battlerites.

- Heavy Tongue — Chime deals 2 extra damage.
- Long Memory — Echo Step's anchor lasts 2 seconds longer.
- Reverberation — crossing an enemy with Backbeat grants 6 shield.
- Silver Lining — Canticle restores 5 extra health.

## Nacre

| Input | Ability | Effect |
|---|---|---|
| 1 / LMB | Glassfin | A glass shard. Hits grant one Pearl. |
| 2 / RMB | Undertow | Hook an opponent and pull them closer. |
| Space | Slipstream | Surge forward and gain a small shield. |
| Q | Shellguard | Raise a three-second pearl shield. |
| E | Breaker | A close wave pushes the enemy away and grants a Pearl. |
| R | Rinse | Heal and clear a movement slow. |
| F | Spring Tide | Spend three Pearls to damage the enemy and recover health. |
| 3 | Riptide | EX Undertow. Longer pull with a slowing undertow. |
| 4 | Sea Foam | EX Breaker. A wider wave heals its caster on contact. |

Choose two battlerites.

- Barbed Glass — Glassfin deals 2 extra damage.
- Undercurrent — Undertow and Riptide pull an additional 0.9 units.
- Thick Shell — Shellguard absorbs 6 extra damage.
- Clear Water — Rinse grants two seconds of 35% faster movement.

The host decides targeting, movement, shields, health, marks and wins. Vesper.json supplies tuning values for the original four Vesper abilities. Invitations are valid for the current host run. The kit contains mod code and installation tools. Each client builds its copy from its own game files.

## Keep modding

### Modify and package the Steam public build

This kit targets Steam app 504370, Windows public build **25058153**, depot 504371, manifest **4541455813401898316**. Setup reads the Steam app manifest and verifies the player, game data and bundle index before modifying the separate copy. A future Steam build with a different identity needs a new compatibility check.

1. Run Setup in a fresh extracted folder. Edit champion abilities in `multiplayer/roster.py` or `Vesper.json`. For model or animation changes, edit the C# under `source` and run `Rebuild Client.ps1` with your Roslyn compiler path.
2. For native game data, edit existing files inside the kit's **client** folder. The packager recognizes `Battlerite/Settings/*.sjson`, `Battlerite/Localization/*.ini` and `Battlerite/Gameplay.go.bin`. The binary requires a format-aware editor. Private Arena resolves its own combat using the host's ability definitions.
3. Run **Pack Mod.cmd**. It compares supported native files with your Steam installation and writes the changes, mod code, rebuilt assembly and build target into **Private Arena - 25058153.zip** next to the launcher. The source Steam folder must still be available. To choose an output path, run `.venv\Scripts\python.exe pack_mod.py "C:\Mods\My Arena.zip"` from the kit folder.
4. Extract that ZIP into a fresh folder and run **Setup.cmd** to test exactly what friends will install. Each friend uses their own matching Steam copy. Join Room opens the game, where players pick their champions.

For a first balance change, set `ChimeDamage` in the host's `Vesper.json` to 12, restart the host and join with its new invitation. A hit against an unshielded opponent will take them from 100 HP to 88, or to 86 with Heavy Tongue selected. The host applies the change to both players.

`multiplayer/roster.py` defines the nine slots per champion and their battlerites. `multiplayer/match.py` applies targeting, damage, movement and round rules. The C# files under `source` contain the champion models, animation, input and HUD. To change their visuals, run `Rebuild Client.ps1` after Setup with the path to a Roslyn `csc.exe`. Close the modded game first. The script compiles against the copied game's Unity assemblies and installs the result in that copy. Give both players the updated mod files when changing visuals, menus or controls.
