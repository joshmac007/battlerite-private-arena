# Illaoi private playtest

## Windup balance pass

On private build `a53c59881836fe731c76f110b91211177c8070fedf5bea40a4a27b28f06677dd` (package SHA-256), Idol Strike contacts at tick 10, Spirit Line launches at tick 9 and Soul Claim launches at tick 11. At two units the revised timings let an opponent start a successful walking dodge 2, 3 and 5 ticks later respectively. Damage to a stationary target was identical in both timing configurations. Both retail clients completed the full kit and defender drills. In a separate combo test they both rendered M1 → Q → Space consecutively. Both buffered follow-ups fired on their first eligible tick. The windup study records the stock comparisons and measurement conditions.

## Bakko and Thorn arena study

The retail client played two local match recordings. The first follows Thorn during a fight with Dire Thorns, Entangling Roots, Evil Clutch and Burrow in the recorded input sequence. The second follows Bakko's teammate on a four-player match from gameplay version 409. The current client rendered the older match with its archived game data. A Windows Security prompt interrupted the attempt to run a fresh Practice session.

* Thorn's forked shoulders are recognizable at the arena camera distance, and a dark branch shape is still visible on the floor once the green flash clears. Illaoi's wall slam now drops its pearl contact light after 0.16 seconds. The solid tentacle remains visible through its 0.38-second recoil.
* During Bulwark, Bakko brings his shield across his chest and the gold arc stays on the shield side as he turns. His axe has a different outline as it rises for War Axe. Illaoi's basic attack carries the idol through the target. Stone Brace tucks it in at the chest. Deep Brace raises it with one hand, extends the free arm low and plants both feet. Idol's Wake raises both arms and takes both feet off the ground. Those poses were checked side by side with spell effects hidden.
* The revised model has a fitted brow and eyelids, swept hair with distinct rear locks, layered armor, and a raised crown and eye seal on the idol. Across all 16 clips the closest sampled point of the idol stayed 0.011 model units above the floor. Maximum planted-foot drift in the stride test was 0.0022 world units.

The model study uses the previous and current exported game meshes at a matched camera angle. The arena study uses native replay footage. The separate cast study runs Bulwark, War Axe, Root Claw and Whiplash directly on the shipped character rigs in the game's Unity player, under neutral lighting. Older playtest scores below apply to the builds identified in those sections.

Two separate installations of the revised package completed the full kit drill on one PC. Both clients measured a 4.50-unit Breaker Step and a 1.50-unit Undertow pull. They observed both spirit transfers and both guard counters, and agreed on final health of 184 for Illaoi and 8 for Vesper. The package's SHA-256 is `47546a3dd61672086f11c5fb477d0606ec4ed7dd6d44a8c8ccf23d9458b19503`.

The defender initially saw a dash snap when its network message arrived five ticks late while Illaoi was still standing at takeoff. The revised client plays the remaining travel when that happens and leaves a player who has already landed in place. In the final opposing-player recording, both the hit and the miss showed three intermediate poses. The overhead health bar tracked the body throughout both crossings.

## Native camera review

Reviewers watched the opposing player's Battlerite window with ability labels hidden and sound muted. Each cast could earn one point for identifying the caster and facing, recognizing the action, reading its path, recognizing the result, and seeing recovery. A cast needed at least four points and a recognizable action and outcome. Reviewers used Riot's five Illaoi showcases for her gestures and Stunlock's Jamila and Ulric previews for arena-scale visibility. These are project criteria. [Riot's Illaoi](https://www.leagueoflegends.com/en-us/champions/illaoi/) · [Stunlock's Battlerite previews](https://store.steampowered.com/app/504370/Battlerite/)

| Capture | What the reviewers could see | Change prompted by that review |
| --- | --- | --- |
| First pass | The spirit stayed behind as Vesper escaped. The wall strike was readable, but its cyan lane obscured the idol. The dash could appear to skip from takeoff to landing. A defending player could mistake a damaging hit for a near miss. | Opened the middle of the lane, darkened the tentacle's sides, gave the spirit projectile a hooked head, moved dash feedback onto Vesper, and preserved travel when the network delivered the destination first. |
| Second pass | A reviewer new to the project scored the two-part Q and spirit extraction 5/5 each, and the ultimate 4/5. Both dash outcomes scored 3/5. A second reviewer identified both but independently flagged the health bar arriving before Illaoi. | Reworked the timing of the body, health bar and victim reaction together. |
| Third pass | Both reviewers identified the action and result in all five shuffled clips. In the hit, Vesper's shoulders flashed as Illaoi crossed him. In the miss, her idol carried wide, her rear heel lifted, and the trail cleared Vesper. | The hit sound now plays at Vesper's position on contact. A shielded contact uses a separate sound and retains the planted follow-through. |

The second round recorded both players' windows during the same match. The clients agreed on all 18 cues, with the inner wave breaking the spirit and the outer wave dealing 20 to Vesper. One guest link simulated 32–48 ms one-way delay with 1% configured loss and dropped 50 datagrams.

### Final blind results

| Defender-camera clip | Reviewer new to the kit | Combat reviewer |
| --- | ---: | ---: |
| Idol strike and answering wall tentacle | 5/5 | 4/5 |
| Breaker Step through Vesper | 5/5 | 5/5 |
| Breaker Step past Vesper | 4/5 | 4/5 |
| Idol's Wake striking the exposed spirit | 5/5 | 4/5 |
| Spirit Line leaving a tethered double | 5/5 | 4/5 |

Both were AI reviewers. The new reviewer used chronological frames at full arena scale. For comparison, the same reviewer graded edited Stunlock footage of Ulric and Jamila. Ulric's diagonal charge was recognizable, but overlapping attacks and a camera cut obscured the result and recovery (3/5). Jamila's sweep and target flash were readable, but the clip ended before recovery (4/5). The edits limit direct comparison with an uninterrupted duel. Human recognition and competitive balance remain open.

The final defender video shows distinct intermediate positions on both dashes at 30 fps. Tracking the red health bar in the encoded video gave 17%, 55% and 84% of the path on the hit, and 26%, 43%, 73% and 95% on the miss. In the preceding build the same tracker saw a jump from 0% to 100% on both. The final clients recorded zero separation to two decimal places between the native HUD anchor and Illaoi's render position during the sampled crossing frames. Both scheduled the hit sound 73 ms after acceptance. The missed dash remains easier to understand once underway. The answering tentacle can briefly distract from the returning spirit during the ultimate.

The final host and guest copies ran Steam build **25058153**. The impaired guest link dropped 50 datagrams, and both clients received all 18 cues and finished the readability drill with Vesper at 120 HP. A separate full-kit duel exercised all seven slots, both EX casts and all four loadout rites. Both clients measured the 4.50-unit dash and the 1.50-unit pull. Illaoi finished at 184 HP and 13 energy, Vesper at 8 HP. Both clients ran on one Windows PC. A match between homes and human input feel remain unverified.

The packaged ZIP passed its integrity check. Its private host, client extension and 16-clip Illaoi model matched the files in both tested installs byte for byte. ZIP SHA-256 `856180eedbf52be574f57d87d65e2c7cfb61bba040924ebc9cbb2dec8a67bf02`.

A third install started from the ZIP and the user's Steam copy using the friend installer. It joined through the normal invite path and received control of Vesper. The normal host launcher received control of Illaoi. In these two launcher checks, a simulated peer occupied the other seat. The room check recognized matching files, a deliberately mismatched guest, and an occupied room.

In the final movement drill, both clients started the running pose on the first translation. The stationary pose returned after 134–136 ms. The planted reversal took 143–151 ms and showed at most 0.004 units of toe drift. The 3.45-unit dash settled in 164–173 ms. In the guard-to-attack combo, the renderer briefly selected idle on the tick before the next input. The old test counted the clip name alone as an interruption. The actual idle blend reached 3.8% on one client and 0% on the other before the attack took over. The revised check rejects an intervening idle pose that reaches 5% weight or lasts longer than one simulation tick.

## Earlier playtests

Three reviewers evaluated the champion on Battlerite build 25058153. The movement and animation grades use recorded gameplay from two independently controlled native clients on one Windows PC. The ability score counts five pass/fail host tests. It measures the rules the host executed.

| Review | Previous build | This build | What changed |
| --- | ---: | ---: | --- |
| Character animation | 3.8/5 | 4.1/5 | Q leaves a short copper floor mark. The wall warning stays visible through Breaker Step. Illaoi carries the idol through basic-attack contact and into recovery. The exposed spirit has a stationary violet footprint, a tether and a label. |
| Movement | 4/5 | 4.5/5 | A deliberate reversal plants a toe, lifts the free foot and brings the torso around. Both clients held the toe within 0.001 arena units of the contact point. The dash reached 3.45 units with no backward frame. |
| Host ability rules | 5/5 | 5/5 | Release timing, energy use, dodge windows, separate guard and attack queues and handling simultaneous buttons all passed again. New tests cover quick taps before they reach those rules. |

## What the two clients showed

| Movement test | Illaoi's client | Opponent's client |
| --- | ---: | ---: |
| First translation to running pose | Same frame | Same frame |
| Last translation to idle | 150 ms | 149 ms |
| 90° turn to within 30° of target facing | 70 ms | 100 ms |
| 180° turn to within 30° | 161 ms, previously 212 ms | 172 ms, previously 275 ms |
| Planted toe held | 71 ms | 61 ms |
| Breaker Step settled | 121 ms | 104 ms |

In the M1 → Q → Space sequence, Q and Space each arrived five simulation ticks early and fired on their first eligible tick. Stone Brace then caught Chime, the counter dealt 8 and the next basic attack dealt 10. The animation reviewer's remaining visual concern was the brightness of the cyan tentacle warning and the spirit's crystal crest.

## Quick-tap and private-network test

In a separate duel, Illaoi tapped Spirit Line for one input sample while aiming east and immediately flicked west. She then sidestepped 1.73 units. Vesper stood 2.80 units from the stationary spirit when her single-sample basic attack hit it. Both clients showed the five combat cues once, including the anchor. Vesper went from 190 to 182 health on Spirit Line and from 182 to 174 on the spirit strike.

Both players ran through simulated links adding 32–48 ms in each direction with 1% configured packet loss. The two relays deliberately dropped 98 datagrams in total. The server decoded 2,070 input batches with zero decoding errors. Each client acknowledged all five cues. A separate deterministic test removed the anchor, delivered the subsequent cast first, and verified that both effects played once in the original order after retransmission.

In a second, full-kit duel, the guest link dropped 49 datagrams. Both native clients showed all 50 combat cues in the same order. The host retried 15 cue deliveries to the guest. Both sides agreed on final health and energy. In this run Vesper stood inside the intended dash landing. Breaker Step dealt 8, stopped at 2.92 units and left the designed 1.02-unit body clearance. That was a different landing from the 4.50-unit pass-through requested by the scripted drill. A separate local full-kit run passed the original requirement on both clients, including the 4.50-unit dash, the 1.50-unit pull, both spirit links and both guard counters.

The private arena supports two seats by direct IPv4 connection on UDP 54322. Both players need matching kits and a route to the host. The standard Host and Join launchers were also tested separately, each with one real client and a simulated peer to occupy the second seat. The host controlled Illaoi, and the joining player controlled Vesper. This avoided the stock Windows player's “Player is already running” dialog when opening a second copy on the same desktop. An internet route through two homes is still unverified. The kit has no public matchmaking, server browser or mid-match reconnect.
