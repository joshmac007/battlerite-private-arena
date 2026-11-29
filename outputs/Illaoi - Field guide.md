# Illaoi · The Kraken Priestess

**Private Battlerite arena · Illaoi vs Vesper**

Illaoi wants a fight close to a wall. Cast Q across an escape route, watch where the wall tentacle appears, then decide whether to spend Space chasing the opponent. A Vesper who has already dodged the first sweep still has to respect that tentacle.

| Input | Move | How to use it |
|---|---|---|
| M1 | Idol Strike | Aim a close arc. Swing at the exposed spirit if its owner has stepped out of melee range. |
| M2 | Spirit Line | A tendril hits for 8 and leaves the spirit behind for four seconds. Strike that spirit separately to echo 8 damage. Breaking it or running more than six units from it marks the owner as a Vessel for three seconds. |
| Space | Breaker Step | Lunge in the aimed direction. Contact deals 8 and commands a nearby active wall tentacle to slam where the opponent was hit. They have half a second to move. |
| Q | Call and Response | The idol threatens the aimed lane first. The wall tentacle strikes across it 0.6 seconds later. Both directions lock when you cast. The wall root lasts eight seconds. |
| E | Stone Brace | Face the attacker. The first direct hit from the front meets a 12-point guard. Stay within three units for the delayed counter to connect. Waiting out the brace is a valid answer. |
| R | Undertow | Spend 25 energy to mark a small pool. Half a second later, enemies still inside take 6 damage and are pulled toward the center. Aim beside the opponent to pull them across a lane. |
| Shift + M2 | Soul Claim | Spend 25 energy for a stronger Spirit Line. The bolt and the separate spirit payoff deal 12 each. It shares the normal M2 cooldown. |
| Shift + E | Deep Brace | Spend 25 energy to guard from any angle and absorb up to 20 from the first direct hit. It shares the normal E cooldown. |
| F | Idol's Wake | Spend 100 energy. The inner disk hits at 0.5 seconds, then the outer ring at 1.1 seconds. Each wave can deal 20 to the body or trigger a separate spirit's echo. The first damaging wave can empower a nearby wall root for four seconds. Breaker Step then recovers in 1.5 seconds and commands a slam with a 0.4-second warning. |

**Try this first.** Aim Q so the two warnings cross near Vesper. If Vesper backs away, throw M2 and swing at the spirit. If Vesper stays inside tentacle range, land Space and watch the locked follow-up. That commanded tentacle restores 10% of Illaoi's missing health, rounded up to a maximum of 6, on a hit. A whiff gives no heal.

**Play the other side.** A Vessel that comes within four units of a responding wall tentacle or suitable terrain can draw one 10-damage slam. Once its lane locks, walk across the lane during the 0.6-second warning. Heading for open ground can avoid drawing the attack altogether. Against F, step into the spent center after the first pulse and check where you left your spirit.

**Spirit into Wake.** Land M2 at close range and let the opponent retreat. The pale double holds the pose Vesper had when the bolt landed. If it is still inside the inner disk, F can shatter it and awaken the root even though Vesper escaped the disk. A wave checks the body first, so standing on the spirit gives a single payoff for that wave. Step through Vesper while the root is empowered, then aim your next Step from your new position. Casting Q plants a fresh root and ends the previous root’s empowerment.

**Timing and energy.** A basic swing lands after 10 simulation ticks (0.33 seconds) and can start again every 0.50 seconds. Spirit Line launches after 9 ticks (0.30 seconds). Soul Claim takes 11 ticks (0.37 seconds). Both bolts travel at 18 units per second after release. Queue one offensive follow-up in the last six ticks (0.20 seconds) before an idol swing lands, Q makes its first hit, M2 launches, or the inner F ring strikes. Slot cooldowns accept a press four ticks early (0.13 seconds). E has its own queue, so a guard pressed just before its cooldown ends preserves your queued attack. When you press two buttons at once, a ready guard has priority. If the guard is unavailable and the other move is ready, that move fires. Try M1 → Q → Space: press Q just before the swing lands, then Space just before the idol hits. Normal Spirit Line, Breaker Step and basic attacks each earn 8 energy on a damaging hit. The regular and EX versions of M2 share a cooldown, as do the two braces. A wall tentacle can also hit an exposed spirit when its owner has escaped the lane. If both overlap, the body takes priority.

### Choose battlerites

In the host's `Loadouts.json`, the `Illaoi` array controls Illaoi. The default pair is **Long Reach** and **Stoneheart**. **Long Reach** adds one unit to Spirit Line's range. **Riptide** adds one unit to Breaker Step. **Stoneheart** adds four points to the brace. **Aftershock** widens Undertow's radius by half a unit.

### What came from each game

Riot's Illaoi has five connected pieces. **Prophet of an Elder God** creates terrain tentacles. **Tentacle Smash** aims a slam. **Harsh Lesson** sends nearby tentacles after the target she strikes. **Test of Spirit** gives her a second place to hit one enemy. **Leap of Faith** turns a contested patch of ground into her strongest place to fight. The arena adaptation keeps the relationship between those moves. Placing the wall root on Q and locking the commanded slam at contact give both players a say in where it lands. [Riot's Illaoi](https://www.leagueoflegends.com/en-us/champions/illaoi/) · [Riot on tentacle commands and spell queueing](https://www.leagueoflegends.com/en-us/news/game-updates/patch-12-6-notes/)

The local ability catalogue covers 28 retail champions. Rook's Pummel takes 0.35 seconds to cast and Rush takes 0.70. Bakko's Bulwark starts in 0.10 seconds, while Ruh Kaan's Claw of the Wicked takes 0.50. Those timings informed Illaoi's quick brace, committed swings and warning before Undertow. Stunlock also changed Ruh Kaan's pull to stop short of dragging a close target past him. Undertow applies the same spatial principle to its pool center. [Stunlock's Arena 2.0 notes](https://blog.stunlock.com/battlerite-arena-patch-2-0/)

Jade and Blossom illustrate the other side of these exchanges. Jade's Blast Vault casts in 0.20 seconds and carries an eight-second cooldown. A warning that can be answered on foot gives the defender a reason to save that escape. Blossom can plant Tree of Life in 0.10 seconds, while Boom Bloom has a 0.70-second cast. For Illaoi, the persistent root and the incoming slam likewise need different visual tells so everyone knows whether the tentacle is waiting or attacking.

### Start a match

On the host, open **Play Illaoi.cmd** for the sparring partner or **Host Illaoi vs Vesper.cmd** for a duel. A friend with the same private kit uses **Join.cmd** and enters the host's reachable IPv4 address. Illaoi is the first player to connect. Vesper is the second. Both use WASD movement and mouse aim.

The host listens on UDP port 54322. On the same LAN, your friend enters the host PC's LAN address. Across homes, both players need a working route to that port, for example through a private VPN. The launchers connect directly by address. This kit runs a private two-seat Training arena and has no server browser, lobby password, official matchmaking integration, or mid-match rejoin.

### Spirit Line practice

Aim M2 at Vesper. After the spirit appears, let Vesper walk away from it. Step diagonally into reach of the stationary spirit, aim M1 at it and swing. A regular Spirit Line transfers 8 damage through the link. The spirit disappears after the hit. A clear line to its owner and a distance of six arena units or less keep the link in range.
