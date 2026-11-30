# Data-driven host (Milestone 1)

Goal: rebuild the private server the way the retail game was built. Generic objects whose
network fields come from retail data, behaviour from shared components, and per-object
scripts only for the bespoke residue. Evidence: `outputs/Battlerite - template coverage map.md`.

Milestone 1 (2026-11-29) is proven without launching the game:

1. **Retail data model** (`Data/`): every `Gameplay.go.bin` type with resolved inheritance, typed
   constant lookup and inherited state declarations.
2. **Generic network codec** (`Net/`): decode and encode any entity entry with the retail
   `GameValueSerializer`. Gate: bit-identical re-encoding of every entity entry in the v410 replays.
3. **Projectile component plus replay gate** (`Components/`, `Harness/`): data-driven projectile
   simulation compared against original v410 projectile releases.

## Status (2026-11-29)

Verified (rebuilt and rerun by the orchestrator):
- `build_net.ps1` → `bin/RoundTripTest.exe`: 460,883/460,883 v410 replay entity entries re-encode
  bit-identical, 263 object types (`outputs/Data host - wire round trip.json`), including the per-type
  component section (NetworkMovement hero positions, Arena events; `Net/COMPONENTS.md`).
- Net fixes (2026-11-29, `Net/COMPONENTS.md` "Private clients"): `NetworkSchema` mirrors the private client's type
  order (custom ids last) for private `NetworkStructure.bin` files, `EntityCodec.Encode` has no 512-bit cap, and the
  component registry loads the schema's own `Gameplay.go.bin` (Illaoi decodes). RoundTripTest adds a no-padFill
  check (460,883/460,883). `bin/PrivateRoundTrip.exe` (all saved runs, no workarounds): 15,460,961/15,462,875 entries;
  every difference is a relayed retail packet with stale pad bits (1,910) or one host-written out-of-range MirrorImage
  Position (4).
- v409 replays (2026-11-29): `bin/RoundTripV409.exe` (built by `build_net.ps1`; `RoundTripTest.exe --data <dir> --version 409`
  does the round trip alone) decodes with the v409 data in `data/v409` (copied from `Battlerite\Old\409`): 43/43 installed v409
  replays, 5,655,738/5,655,738 entries bit-identical, plus 49 more v409 recordings in `Old\409\ClientReplays` (1,043,804/1,043,804).
  v409→v410 changes only 100 `SharedSeason*` types (wire indices shift) and one season end date; gameplay code is the same, so v409
  replays count as behaviour evidence. All 28 champions appear (all 18 missing from v410). Report: `Data host - v409 round trip.json`.
- `build_data.ps1 -Run` → `bin/DataSelfTest.exe`: 88/88 checks; constant lookup matches the old host
  reader on 44,215 (type, name) values with 0 mismatches.

Component gates (each rebuilt and rerun by the orchestrator; replay-seeded against v410 originals):

| Library | Build | Headline result | Report |
| --- | --- | --- | --- |
| Runtime (World, snapshots) | `build_runtime.ps1` (`-Test`: `RuntimeTests.exe`) | 95.4% entries bit-identical vs retail with inferred acks; send rules characterized; host features (component flag, re-spawn, element touch, discard, pass-through removal, per-recipient projection, encoding helpers) unit-checked | `snapshot gate.json` |
| Projectile | `build_components.ps1 -Run` | 2,665/2,750 flights (96.9%); hits 939/977, range ends 1,055/1,088, walls 107/111 | `projectile gate.json` |
| Cast | `build_cast.ps1 -Run` | release tick exact 88.2% of 4,679; energy 99.5%; chain link 98.8% | `cast gate.json` |
| Strikes (Melee/Throw/Area/PBAoE) | `build_strikes.ps1 -Run` | melee hit lists 787/789, throw landing 658/658, targets 631/632 | `strikes gate.json` |
| Movement (Dash/Travel/Knockback, walking) | `build_movement.ps1 -Run` | positions ≤0.1 m 703/880 objects; walking ≤2 cm 76% of ticks | `movement gate.json` |
| Effects (mods, buffs, damage) | `build_effects.ps1 -Run` | speed 154,967/163,324 ticks (Nov 30 late: GradualSlow/GradualHaste fade, CelestialSplit/LockRotation flags; was 153,435/163,140); damage 2,657/2,694; energy 1,048/1,053; buff applications (recipient+Duration from data) 2,586/2,954 | `effects gate.json` |
| Rites | `build_rites.ps1 -Run` | 59/59 rite-caused constant changes predicted, 0 false positives | `rites gate.json` |
| Kits: Ashka (`Kits/`) | `build_kits.ps1 -Run` | 2,620/2,815 kit checks (93.1%); Ignite 98.9%, Fire Storm channels 98.8-100%, Fire Ward 100%, Molten Fist 72.8%, FireWallLine 4% (rule open) | `Ashka kit gate.json` |
| Whole match (`Sim/MatchSim.cs`, recorded inputs) | `build_sim.ps1 -Run` (`--trace`, `--trace-frames`, `--with-archive`) | median first divergence, replay / sim positions: v410 211 / 178 ticks (13 rounds; 194 / 166 Nov 30 late, 154 / 149 before), v409 166 / 160 (177 rounds; 160 / 145, 128 / 124 before), combined 169 / 160 (190 rounds); spawn recall v410 75.2 / 67.3%, v409 70.8 / 67.7%; `--with-archive` (39 v410 / 294 v409 rounds, not re-measured since Nov 30 late): 154 / 145 and 145 / 127 | `match gate.json` |
| Retail authority (`RetailServer/`: retail #mY/#JY cast + #E7b walk, IsServer patched copy) | `build_retailserver.ps1 -Gate` | release exact 87.0% vs library 88.21% (89.9% vs 88.0% excluding the 139 charged-variant casts the retail tables lack); energy 99.48% both; walking position pass 76.8% vs Locomotion 77.6% (identical within 1 mm on 98.3% of ticks); 127 us per champion cast tick, 8.6 us per walk command | `retail cast gate.json` |

Reports are `outputs/Data host - <report>`. Kit scripts: `Kits/KitApi.cs` (hooks + KitEffect records, applied by the host) and `Kits/<Champion>/`. Each folder's final notes and open items are in its spec.

### Live drills (native clients, 2026-11-30)

Every drill runs through 4 real private clients and the sim host (`DATAHOST_MODE=sim DATAHOST_TICK_CLOCK=34`; latest host
`datahost-drill32`, observer `datahost-drill-observer12`). Run: `DATAHOST_DRILLS=<schedule> run_mixed.py 4 --timeout 600 --host <host>\MixedArenaHost.exe
--observer <observer> --roster <Champion>,Ashka,Lucie,Freya --drill-plan <schedule> --ordered-seats`. Schedules come from `mixed-test/drill_schedule.py <champion> <out> --loadout none` (`--sic` appends the two ServerInterruptCounter drills below). Unscored warm-up drills press every binding once before drill 0, and repeated chain keys are held 10 ticks; the observer keeps a press's aim for the rest of the drill window. Scoring: `bin/LiveDrillObserve.exe <run>` then `mixed-test/score_live_drills.py`. Offline (`DrillRunner`, 1,500 scenarios: 1,472 pass / 0 fail / 28 unknown) works like the live harness:
- presses go through the retail client intake (`AbilitySystem.ClientIntake`);
- presses reach the sim `DrillMatrix.SendDelayTicks` (2, the live harness's measured delay) after the client sends them;
- `duration:` checks measure the buff's actual removal.

| Champion (no battlerites) | Drills | Live pass | Offline pass | Run | Live fails |
| --- | --- | --- | --- | --- | --- |
| Ashka | 33 | 33 | 33 | `4-mixed-df32e591` | - |
| Lucie | 30 | 30 | 30 | `4-mixed-b5f116f6` | - |
| Alysia | 34 | 34 | 34 | `4-mixed-3abfa0de` | - |
| Sirius | 31 | 31 | 31 | `4-mixed-7a6cffa8` | - |
| Raigon | 38 | 38 | 38 | `4-mixed-a1e96c41` | - |
| Poloma | 37 | 34 | 34 | `4-mixed-3cf64755` | - (3 recast drills offline-unknown, unscored) |
| Ulric | 29 | 29 | 29 | `4-mixed-f0dbaef2` | - |
| Zander | 29 | 29 | 29 | `4-mixed-82fefccd` | - |
| Freya | 48 | 48 | 48 | `4-mixed-9e6a13cf` | - |
| Thorn | 48 | 48 | 48 | `4-mixed-43bbe7fc` | - |
| Bakko | 36 | 36 | 36 | `4-mixed-7daf48ff` | - |
| Jade | 37 | 37 | 37 | `4-mixed-92b5425b` | - |
| Blossom | 32 | 32 | 32 | `4-mixed-3d083dad` | - |
| Pestilus | 33 | 33 | 33 | `4-mixed-832d94d7` | - |
| Oldur | 30 | 30 | 30 | `4-mixed-52670555` | - |
| Croak | 34 | 34 | 34 | `4-mixed-fb626191` | - (was FrogLeapRecast Self; + SIC drills 2/2) |
| Ezmo | 30 | 30 | 30 | `4-mixed-b422fa39` | - (was Shackle EnemyEdge) |
| Jamila | 42 | 42 | 42 | `4-mixed-cc6c86e8` | - (was ElusiveStrikeCharged Self) |
| Rook | 31 | 31 | 31 | `4-mixed-78ce5719` | - |
| Jumong | 54 | 42 | 42 | `4-mixed-054a73a6` | - (12 recast drills offline-unknown, unscored) |
| Pearl | 36 | 36 | 36 | `4-mixed-5fbd550b` | - |
| Shifu | 50 | 44 | 44 | `4-mixed-a15757fd` | - (6 recast drills offline-unknown, unscored) |
| Iva | 25 | 25 | 25 | `4-mixed-d08a1062` | - |
| Shen Rao | 28 | 28 | 28 | `4-mixed-806ce321` | - |
| Ruh Kaan | 40 | 40 | 40 | `4-mixed-7f2efc32` | - |
| Taya | 25 | 25 | 25 | `4-mixed-78434838` | - (was WindBomb EnemyCenter) |
| Destiny | 31 | 31 | 31 | `4-mixed-ff118a78` | - |
| Varesh | 35 | 34 | 35 | `4-mixed-8e0cd873` | HandOfPunishmentAbility.EX.ex.EnemyBehindWall (rig: target radius, see below) |
| Ashka, HeatUpgrade | 1 | 1 | 1 | `4-mixed-6b623d71` | - |

All 28 champions run live. Totals: 986 drills; 965 pass offline (the other 21 are offline-unknown recasts, unscored live) and 964 pass live
(sessions above; the rest from host `datahost-drill27`/earlier, observer `datahost-drill-observer11`). Resolved on 2026-11-30 (late):
- **"Post-dash creep" was two different things, neither a creep after the dash.** Croak FrogLeapRecast Self dashed 5.0 m because the host
  read the cast's aim from the newest client message, after the drill had released its aim (default 5 m). A counted cast now takes the
  controls aim of the message that carried its client frame (`DataHostHook`), and the observer keeps the aim for the drill window.
  Jamila ElusiveStrikeCharged Self moved 0.42 m during the windup: the client's frames carry an input direction on the press frame, and
  MatchSim moved every command before starting the cast. Retail runs a command's cast intake before its movement (v409
  `240325-061509` t2778: IsMovementImpaired 1 and Velocity decaying by Friction on the cast-start tick; `Feel/CastTrace.exe`), so the
  host passes the press frame (`SeatInput.PressCommandIndex`) and MatchSim walks the commands from it after the cast stage. The same
  retail trace shows `LastCommandTime` advancing and Velocity 0 through the travel and after it; MatchSim now acknowledges commands
  while a displacement holds the hero (it froze LCT, so the client replayed the dash-time commands from the end pose).
- **Ezmo Shackle EnemyEdge:** the same aim bug (cursor at 5 m instead of 4.25 m). Passes live.
- **Taya WindBomb EnemyCenter:** retail pulls to the landing point (Taya gate WindBombPullMode 0, TargetPosition = landing 52/52), so a
  target on the landing point stays put (offline 0 m is right). Live, the client's quantized aim (4.999) put the landing 1 mm off and
  the sim pushed the full KnockbackRange along that 1 mm direction. The kit now passes the landing point as the knockback's
  TargetPosition (`KitEffect` payload `TargetPosition`, honoured in `SimKits`). Passes live (`4-mixed-78434838`, host `datahost-drill32`); the live scorer also counts a Knockback object spawned on the target as `knockback = yes`, as offline does.
- **Varesh HandOfPunishment EX EnemyBehindWall (open, rig):** the projectile reaches the wall on the same tick as the contact
  (offline: contacts resolve first, retail SoulBolt evidence). The offline target is a TutorialDummy (SpellCollisionRadius 0.6), the
  live target Ashka (0.55); 5 cm less contact radius puts the wall a tick ahead, so the projectile dies on the wall live. The server
  follows the same rule in both; the drill geometry is marginal. Decision: move the behind-wall target 0.1 m closer to the wall
  side or score it with the live target's radius.

ServerInterruptCounter drills (`drill_schedule.py --sic`, roster seat 1 = Ashka, scored by `mixed-test/score_sic_drills.py`): 2/2 in
`4-mixed-71d379dd` and `4-mixed-fb626191`. *SIC.Interrupt*: the host stuns seat 1 11 ticks into a Fire Storm windup (timed
precondition `at:16:buff:enemy:WallHitStun=1`); the server interrupts, ServerInterruptCounter = the cast's client counter (2), the
client sets ClientInterruptCastCounter 2, clears its cast and casts Fireball next with counter 3. *SIC.Refuse*: the host stuns the
caster at age 7, after the client predicted M1 (counter 44) and before the press arrives; the server refuses (stunned), SIC 44, the
client cancels and the next M1 runs with counter 45. Same semantics as the v410 Thorn owner recordings.

Data-roster seats now get the derived default cosmetics (`VictoryPose_<Folder>_00`, `<Folder>_Standard_Weapon01`,
`Outfit_<Folder>_01`) in their init user rows (`HostAll.ApplyWardrobe`; `wardrobeRows` in the host summary, 4 per data seat).

Snapshot bursts (host stream, `feel.md` item 2): the sim host logs whole-tick cost (`tick` in `profileMs` with over10/20/50 counts,
`tick-spike` lines with the stage split, an `other` remainder and the GC collections inside the tick). It JIT-compiles the DataHost,
kit and host methods at start (6,370 methods, 1.5 s), uses SustainedLowLatency GC and runs at High priority (`DATAHOST_WARMUP=0`,
`DATAHOST_PRIORITY=0` turn them off). Croak session without the priority (`4-mixed-fb626191`): tick mean 6.4 ms, 824 ticks over
10 ms, 83 over 20, 5 over 50. With it (Jamila `4-mixed-cc6c86e8`, Taya, Ezmo, Varesh): mean 2.8-3.0 ms, 8-10 over 10 ms, 2-3 over 20,
1 over 50 (the match-start tick). Most spikes had no GC and no stage cost: the four game clients on the same machine took the host's
time slice. The two remaining in-match spikes (15-26 ms) are first casts in the warm-up drills (retail MergedUnity code JIT).

Seats outside the legacy `ArenaChampion` enum run through `dataserver/Host/HostRoster.cs` (sim mode only).

### Champion kits (all 28; verified 2026-11-29 19:30 in one sweep, 4 gates at a time after the concurrency fix)

Each kit has a replay gate `bin/<Champion>Gate.exe` and report `outputs/Data host - <Champion> kit gate.json` (kit
table, measured switches with the rate of each alternative, what remains, change requests). v410 evidence for 10
champions; the other 18 use the v409 replays (gameplay identical; `data/v409/`). Since 2026-11-30 the 12 kits whose evidence column reads
"v409 ... · v410 ..." read both sets (section "v410 evidence fold" below); their numbers come from the 2026-11-30 run with the
friend's recordings (`--replays-dir`).

| Champion (retail folder) | Kit-table checks | Evidence |
| --- | --- | --- |
| Freya (Ravener) | 1,093/1,102 (99.2%) | v410 |
| Varesh (Inhibitor) | 1,948/1,991 (97.8%) | v409 1,095/1,109 · v410 853/882 (training 050811; match 053559 via the friend's Varesh client) |
| Shifu (Spearmaster) | 4,236/4,345 (97.5%) | v409 3,853/3,959 (base 3,295/3,375 + friend) · v410 383/386 |
| Pearl (Inquisitor) | 5,110/5,282 (96.7%) | v409 4,378/4,500 (base 4,234/4,347 + friend) · v410 732/782 |
| Lucie (Alchemist) | 1,292/1,327 (97.4%) | v410 |
| Poloma (Psychopomp) | 3,494/3,590 (97.3%) | v410 |
| Jumong (Seeker) | 5,255/5,408 (97.2%) | v409 4,953/5,090 · v410 302/318 |
| Shen Rao (DragonLord) | 3,923/4,041 (97.1%) | v409 3,689/3,793 · v410 234/248 |
| Thorn (Thorn) | 2,706/2,783 (97.2%) | v410 |
| Ezmo (Stormcaller) | 10,139/10,448 (97.0%) | v409 9,219/9,493 · v410 920/955 |
| Croak (Ranid) | 6,020/6,229 (96.6%) | v409 4,994/5,153 · v410 1,026/1,076 (friend's Croak client) |
| Zander (MirrorMage) | 5,720/5,905 (96.9%) | v410 |
| Blossom (Druid) | 14,847/15,329 (96.9%) | v409 |
| Sirius (Astronomer) | 4,030/4,163 (96.8%) | v410 |
| Taya (Nomad) | 2,796/2,894 (96.6%) | v409 2,627/2,717 (was 2,620/2,713; X-Strike cross fix) · v410 169/177 |
| Pestilus (BloodPriest) | 14,217/14,705 (96.7%) | v409 |
| Jade (Gunner) | 38,477/39,985 (96.2%) | v409 (40 recordings) |
| Destiny (MetalWarden) | 653/673 (97.0%) | v409 484/503 (one match) · v410 169/170 (training 050811) |
| Rook (Glutton) | 4,475/4,662 (96.0%) | v409 |
| Bakko (Vanguard) | 7,354/7,671 (95.9%) | v409 |
| Ulric (Paladin) | 5,259/5,740 (91.6%) | v410 1,106/1,157 (was 1,091/1,142) · v409 4,153/4,583 newly read (team heal/support rows weak) |
| Raigon (Swordmaster) | 1,185/1,243 (95.3%) | v410 |
| Iva (Engineer) | 7,060/7,490 (94.3%) | v409 6,713/7,110 (base 4,749/5,011 + the friend's new match 250717-044126) · v410 347/380 (friend's Iva client) |
| Ruh Kaan (Harbinger) | 2,362/2,492 (94.8%) | v409 2,160/2,282 · v410 202/210 (friend's Ruh Kaan client) |
| Ashka (Igniter) | 2,620/2,815 (93.1%) | v410 |
| Jamila (Stalker) | 4,785/5,192 (92.2%) | v409 |
| Alysia (FrostMage) | 6,076/6,624 (91.7%; 97.8% without per-tick Chill-meter rows) | v410 |
| Oldur (Herald) | 7,058/7,737 (91.2%) | v409 |

All 28: 174,190/181,866 checks (95.8%; the 16 kits not rerun keep their 2026-11-29 numbers). Rites never equipped in any
recording are scripted from retail constants but unverified; each report lists them.

### v410 evidence fold (2026-11-30)

Seven v410 recordings (`261130-050621` and `-050811` training; `-051444`, `-051734`, `-052127`, `-052716`, `-053559` private 1v1) and the
friend's recordings (`D:\Battlerite replays\friend-replays`: the other client of the five private matches plus 23 v409 matches from 2025)
were folded into 12 kit gates (Destiny, Varesh, Ulric, Taya, Ruh Kaan, Shen Rao, Iva, Jumong, Shifu, Pearl, Croak, Ezmo).
- `Kits/Tools/GateEvidence.cs` (compiled into every gate exe by `Build-Kit`): replay sets v409 (`data/v409` schema) and v410
  (`NetworkSchema.Default`), `--replays-dir <dir>[,<dir>]` for extra folders, per-version tallies (report `summary.byVersion` = v409 / v410 /
  combined kit-table and all-attributed totals plus per-check counts). The gates keep their historical v409 list, so the v409 base totals
  are unchanged (checked for all 12 without `--replays-dir`; Taya improved). Extra-folder recordings are matched by header
  `MatchIdAsArray`: a recording of a match already counted replaces it only when its client (`LocalUserId`) played the gate's champion
  (owner-only fields such as AbilityStateSystem), otherwise it is dropped; matches not counted yet are added. Of the friend's 28: 5 v410 and
  18 v409 are the other client of counted matches, 5 v409 are new matches (250717-041705, -043101, -044126, -045435, -050852). TRAINING
  and header-less recordings are scanned for every champion (the header lists only the champion picked first; 050811 switches to Destiny
  and Varesh).
- ClientReplays rotation: the game keeps the 50 newest recordings. The seven new ones evicted 240124-082340, 240325-061509/062249/063225/
  064701 and 240402-044051 (restored from `work/native-retail/client/Battlerite/ClientReplays`) and 240124-081552 (Oldur evidence, no
  copy anywhere: the Oldur gate loses that match on its next run). `data/replays-archive/` (git-ignored) now holds every retail recording,
  and gates search it right after the installed folder.
- `build_kit_census.ps1` builds `bin/RiteCensus.exe`: champions, battlerite timeline (draft sets vs sets in play) and spawned objects per
  rite window; `outputs/Data host - rite census 261130.json`.
- Kit rules corrected by v410 (v409 totals unchanged or better): Destiny Pinball DamageList index also advances per bounce (11/11); Varesh
  Shatter/Crush EnergyGain per character hit (3/3 multi-hit ticks); Taya Cross Cut +2 on every X-Strike hit plus +4 on a cross, a cross
  hit stuns again, the cross window runs half a tick past the 0.1 s mark, Cross Cut +2 on Spinning Boomerang (v409 +7 checks); Shifu
  Meditation heals allies only (8/8); Jumong Rejuvenating Shot adds Healing 6 to the consume heal (2/2); Ezmo Keep Away pushes along the
  flight by TargetRange x 1.2 instead of pulling (10/10). Gate fixes: Destiny/Varesh ignore damage on ArenaInvinciDummy/ArenaRangeDummy
  (the Ulric rule); Destiny Charged Bolt dummy drops use the same 0.13 quantization band as player damage.
- Data-only rules now confirmed: Varesh Hand of Punishment (18/18), Crush (18/19), Devastation, Return (5 recast releases), Inhibitor
  swap (39 InihibitorShatterAbility releases); Shen Rao Jet Stream (5/5), Soaring Thunder (6/6); Iva Heavy Rocket slow (3/3), Flip The
  Switch tractor (6/6); Croak Noxious Reaction = Immobilize 1 s (10/10); Shifu Spear Lunge (43/43); Destiny Transformer (+2 Pinball
  bounces by object count). Seen but still unscripted: Shen Rao Absorbtion / Grand Arrival / Puppeteer / Regal Aura / Overrule, Iva All
  Systems Operational (one OilBlasterMachineGun), Varesh Kinetic Corruption (4 unexplained Corruption buffs from Kinetic Energy).
- Open from v410: Varesh Wuju Reform fly knockback TargetPosition 3/7 (v409 44/44) and an Inhibitor's Guard recast while the old guard
  lives (shield rise 0); Taya Spinning Boomerang stun missing once; Jumong Black Arrow / Guided Arrow +4 once each (Prowl?); Pearl Ocean
  Sage / Bubble Barrier gravity one tick late and Knockback Duration 0.26 vs 0.27; Croak Blade Strike hits the gate seeds that deal no
  damage (Pearl negation not modelled); Ezmo Siphon Life on RiteOfBonesObject deals and heals double; Shen Rao Dismissal knockback and
  energy missing twice; Ulric v409 team heal/support rows (first time read).

Other gates: isolated drills `build_drills.ps1 -Run` (1,500 scenarios: 1,471 pass / 3 fail / 26 unknown after the 2026-11-29 corrections, each listed with its source (replay, data-only or rig) in `outputs/Data host - drills.md`; the 3 left need two patches outside Kits/Drills: Effects/Damage.cs HitModifiers must not count DirectionalShield DamageFactor as outgoing damage (Blossom Puff, Ezmo ArcaneBarrage), MatchSim must keep constant-less generic objects owned by a kit script alive (Thorn EvilClutch -> Whiplash)), exactness
pass `build_exact.ps1 -Run` (noise vs real failures), retail-code oracle `build_oracle.ps1`, retail server branches
headless `build_retailserver.ps1 -Run` (`specs/oracle-findings.md`), feel audit `Feel/build_feel.ps1`
(`specs/feel.md`), spawn parity `build_parity.ps1`, concurrency notes `specs/concurrency.md`.

Kit build layout (2026-11-29): `Kits/KitApi.cs` is compiled alone into `bin/DataHost.KitApi.dll` (`build_kitapi.ps1`). Kit DLLs
(`build_kits.ps1` → `DataHost.Kits.dll` = Ashka, `build_kit_<champion>.ps1` → `DataHost.Kits.<Champion>.dll`) and the Sim reference it
and never compile KitApi.cs themselves, so every kit registers into the one `KitRegistry` MatchSim reads. KitApi changes stay additive.
Host obligations for the optional KitApi surface: `Kits/HOST-CONTRACT.md`. Kit/Sim builds dot-source `build_common.ps1`: compile to a
temp folder, move into `bin/`; a locked target is renamed to `<file>.old-<stamp>` and removed by the next build.

Specs with replay evidence: `specs/projectile.md`, `specs/cast-pipeline.md`, `specs/melee-throw-area.md`,
`specs/movement.md`, `specs/effects-and-buffs.md`, `specs/battlerites.md`, `specs/host-integration.md`,
`specs/retail-client-reuse.md` (retail collision, curve sampling and data layer are callable outside Unity;
1,401 client-registered object scripts listed in `specs/retail-registered-scripts.tsv`).

Facts every stream should use:
- Object age and buff expiry run on the world snapshot clock (envelope ms, about 34 ms per tick), not
  tick × 1/30 s. Cast windup/post-cast are counted in ticks (see `specs/cast-pipeline.md`).
- Prefer retail functions (`GeometryMath`, `CircleCollisions`, `SpatialMapCollision`, curve `Sample`) over
  re-implementations.
- Retail code replaces `Console.Out` once data loads; write through your own stdout handle.

## Shared conventions (all streams)

- Language: C#, compiled with the Roslyn compiler
  `work/training-lab/tooling/nuget/microsoft.net.compilers.toolset/tasks/net472/csc.exe`
  (C# 7.3+ OK), targeting .NET Framework 4.x, referencing `MergedShared.dll` and `MergedUnity.dll` from
  `D:\Steam\steamapps\common\Battlerite\Battlerite_Data\Managed`. At runtime install an
  `AppDomain.AssemblyResolve` handler that loads from that folder (see `templates/DumpGameplay.cs`).
- Obfuscated retail members (`#abc`) are reached by reflection. Cache `MethodInfo`/delegates; never
  look them up per field in hot loops.
- Namespace `DataHost`. One folder per stream; each stream owns a `build_<stream>.ps1` in this folder
  that compiles its library sources plus its own test exe into `dataserver/bin/`.
- Game root: `D:\Steam\steamapps\common\Battlerite`. Data folder: `<root>\Battlerite` (contains
  `Gameplay.go.bin`, `NetworkStructure.bin`, `ClientReplays\*.clientreplay`). Gameplay version 410,
  Steam build 25058153.
- Python, if needed: `work/team-arena/editor/.venv/Scripts/python.exe -I` (no system Python).
- Reports go to `outputs/Data host - <name>.json` (machine-readable, includes counts and failures).
- Do not modify existing host files (`MixedArenaHost.cs`, `TeamArena*.cs`, `combat/`, `native-retail/`).
  Read them freely; copy logic you need into `dataserver/`.

## Existing references worth reading

- `combat/NativeArenaSchemas.cs`: parses `NetworkStructure.bin` rows with the client's own
  `Gameplay.DataIO.DataIO` parser; field descriptor layout (hash, SyncType, default/min/max GameValue,
  element type, precision) and group ends.
- `bootstrap/ArenaDeathStudy.cs`: replay record and world-envelope parsing, entity entry layout, field
  decoding with retail `GameValueSerializer.Deserialize`, removal payloads.
- `ArenaFrames.cs` `ArenaWireTypes`: wire type index = row order in `NetworkStructure.bin`.
- `combat/replay_world.py`, `combat/ReadRemoval.cs`: replay framing and typed removals.
- `templates/coverage_map.py`, `templates/DumpGameplay.cs`: retail data decoding and inheritance.
