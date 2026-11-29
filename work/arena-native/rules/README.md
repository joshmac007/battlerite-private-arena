# Arena match rules

The private 30 Hz host can run an elimination match for two balanced teams of two or three. The first team to three round wins takes the match. Checks below read Battlerite Steam build 25058153 from the local stock install.

## Values recovered from the install

| Source | Installed value |
| --- | --- |
| `MergedUnity.dll`, `PrivateLobbyManager.GetDefaultSettings` | 90-second rounds, three wins, sudden death enabled |
| `Battlerite/Localization/English.ini`, key `00ef0cdea8cf479fbe4d3a8b890501b6` | “First team to win three rounds is victorious.” |
| `Gameplay.go.bin`, ElevatorPhase / RoundPhase | The opening 10-second elevator enters the round directly. The round config allows sudden death and has a one-second end delay. |
| PostRoundPhase / BattleritePickingPhase / PreRoundPhase | The post-round phase lasts 11 seconds. The picking template specifies five seconds. The recorded private match overrides it with 20 seconds of picking followed by eight seconds of countdown. |
| SuddenDeathFog / SuddenDeathDebuff | Radius shrinks from 38 to 8 over 25 seconds, holds for 20, shrinks to 5 over 13, holds for 20, then shrinks to zero over 13. Damage is 15, with a one-second start delay and a one-second interval. |
| ArenaPhase | The template has team origins at (−20, 0) and (20, 0). For two heroes the local offsets are (0, 1.5) and (0, −1.5). For three they are (0.5, 1.5), (−1.5, 0), and (0.5, −1.5). The adapter owns map-appropriate spawn placement and orientation. |

The local controller adjudicates a wipe after the entire damage tick. If both teams die on that tick, it records a scoreless draw and plays another round. The shipped client exposes a draw label. Scoring simultaneous deaths this way is a private-host policy. The controller also chooses linear radius interpolation, uninterrupted exposure before the first damage tick and exposure at the exact center once the radius reaches zero. Those details are interpretations of the shipped timings.

## Host adapter

Compile `ArenaMatch.cs` with the private host. It requires only the .NET base library. Create one match after the lobby has finalized the roster and loadouts. Give its constructor the per-seat team IDs (1 or 2), the first simulation tick and an `IArenaRoundWorld`. Seat indices are stable and zero-based. Any ordering is valid.

* Call `Advance(tick, simulateCombat)` once per consecutive host tick, including countdowns. A duplicate of the last tick is harmless. At the first tick of each round, `ResetRound(round)` restores the authoritative combat world and respawns the selected roster. Keep match score and persistent player selections outside that reset. Clear pending casts, damage, temporary objects and conditions as part of the reset.
* Apply inputs, movement and combat inside `simulateCombat`. The controller invokes it during Fighting and SuddenDeath. Finish resolving damage for all seats before returning. A scoreboard or input reader can run independently of this callback.
* `IsAlive(seat)` reads authoritative life state. `DistanceSquaredFromVortexCenter(seat)` returns squared world-space distance to the chosen map's vortex center. `ApplyVortexDamage(seat, amount)` updates life state synchronously. All exposed seats due for damage are identified before applying the damage batch.
* Replicate `Phase`, `PhaseStartTick`, `TicksRemaining`, `Round`, `VortexRadius`, both scores and `MatchWinner`. A remaining time of zero in SuddenDeath means the phase is open-ended. Use `Results` to read each round's winning team (0 for draw), combat start tick and wipe tick. The final winner becomes available at the decisive wipe. `Finished` follows the last post-round interval.

Loading, initial loadout selection and post-match presentation sit outside this controller. Native host replication, client HUD and map placements require adapters. The executable test uses simulated fighter health for inputs to the rules and reads configuration directly from the installed game.

## Native round HUD and gates

`ArenaHudProjection.cs` emits version 410 object entries for the stock Arena entity and phase objects. The private Mount Araz - Day bootstrap ends with Arena 5/1 pointing at LoadingConnectingPhase 17/1. Construct `ArenaHudProjection(5, 1, 17, 1, 2, 67)` for that four-seat fixture and supply the actual identifiers for another bootstrap. The final argument is the map's SuddenDeath object index. Each connection receives the same round updates.

After advancing the rules, call `Advance(match, serverMillis)` on the projection once for each simulation tick. Use the clock in the enclosing world packet, anchored to the last bootstrap packet. At 30 Hz derive millisecond timestamps from cumulative ticks to preserve fractional milliseconds. Send these changes reliably and in order. The caller owns envelope framing and player transforms. Each destruction entry is an index (10 bits), generation (8 bits) and zero (1 bit, empty destruction metadata). Each spawn/update entry is a 14-bit length followed by the supplied bytes, including padding to a full byte. Append them to the same packet as other world updates. Reserve server entity indices 90, 91 and 92. Version 410 reserves indices 895 and above for client-local objects. An Arena phase placed in that range can appear in network-state queries while the stock HUD fails to recognize it.

The stock client reads Arena.CurrentPhase and the phase object's age, round duration and sudden-death deadline. It constructs its own TopbarHud table, including time remaining and the two scores. The client also passes Arena.KeepEverythingAtSpawn to its native collision solver to toggle geometry mask 64. The host still owns movement gating. The round-ending phase keeps the existing native RoundPhase for one second and sets IsRoundEnding. PostRound receives the score. Subsequent picking and countdown each receive the corresponding native phase type. The final post-round carries FinalPostRound and transitions to the native PostMatch phase. Rendering of cinematics, the MVP and complete team scoreboards has separate dependencies.

| Localized map name | Map asset GUID | SuddenDeath SMO index | Native center (x, y) |
| --- | --- | --- | --- |
| Mount Araz - Day | 37bc7bd5353c26b4e93cb844b3c67c12 | 67 | (0.0414238, 0.03016353) |
| Orman Temple - Night | 0f4882342aed82c4aa7da471c1990591 | 34 | (0, 0) |

The 410 recording `261124-055058.clientreplay` supplies original RoundPhase (tick 2654), BattleritePickingPhase (6360) and SuddenDeathFog (18019) samples. The tests compare both authored spawn bodies with the original packets at the same server timestamps, ignoring only the private host's chosen entity IDs. They also verify the recorded 20-second picking override directly. Both map placements are read using the retail .smo loader.

## Verification

Run `python work/arena-native/rules/tests/run_rules.py` from the project directory. Optional arguments `--game`, `--csc` and `--cecil` select another local install, C# compiler or Mono.Cecil assembly. The HUD comparison requires the local reference recording above. Tests cover the extracted constants and phase links, 2v2 and 3v3 scorelines, simultaneous wipes, complete team elimination, resets, tick boundaries, radius transitions, re-entry and multi-seat damage. The runner creates and removes its executable in a temporary directory.


