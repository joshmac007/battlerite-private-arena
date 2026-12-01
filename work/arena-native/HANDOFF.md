# Battlerite Private Arena developer handoff

**November 30, 2026 (late) · Steam build 25058153 · Gameplay v410 (v409 replays usable as evidence)**

The project runs private Arena matches in the actual Windows Battlerite client. On November 29 the server side was rebuilt the way the retail game was built: a **data-driven host** in [`dataserver/`](dataserver/README.md). Generic objects get their network fields from retail data. Shared components (cast pipeline, projectiles, melee/throw/area, movement, buffs and modifications, battlerites, vitals) are driven by retail constants. Per-champion scripts cover the bespoke rest. Every piece is gated against your original replays.

The older hand-written host (`MixedArenaHost.cs` + `TeamArena*.cs`) still works and is still the default. The new layer plugs into it through three partial-method hooks that compile to nothing when unused.

## Where things stand

| Area | State | Evidence |
| --- | --- | --- |
| Network codec | Done. Retail, private-host and v409 traffic decodes and re-encodes bit-identically, including per-type component sections (hero movement). | `RoundTripTest.exe`: 460,883/460,883 v410 entries; `RoundTripV409.exe`: 5,655,738 + 1,043,804 v409 entries; private host 15,460,961/15,462,875 (remainder = relayed retail padding) |
| Component libraries | Done, each with a replay gate. | Table in [`dataserver/README.md`](dataserver/README.md) |
| Champion kits | **All 28** built and gated. 12 kits now also read v410 and extra folders (November 30). | 174,190/181,866 kit checks (95.8%); 12 kits rerun November 30 with v409 / v410 / combined totals, 16 from the November 29 22:05 sweep; per-champion table in the dataserver README |
| Isolated drills | Every ability and battlerite, offline through the sim. Expectations come from retail data plus measured rules; 511+ corrections where replays contradicted constants-only expectations, each tagged with its evidence. | `DrillRunner.exe`: 1,500 scenarios, **1,472 pass / 0 fail / 28 unknown**; unknowns are mostly recasts whose window opening isn't modelled |
| Live host, new layer | Works with native clients. `DATAHOST_MODE=all`: the World composes every envelope, bit-identical to the old host, all verifiers pass. `DATAHOST_MODE=sim`: MatchSim drives gameplay; real client presses played a 2v2 to 3-1 with 0 client errors. | Runs listed under "Live runs" |
| Live drills | All 28 champions, no battlerites: 964/965 live vs offline-passing drills (986 total, 21 offline-unknown). Remaining live-only difference in open problem 1. ServerInterruptCounter drills 2/2. | live-drill table in `dataserver/README.md` |
| Whole-match agreement | Partial. Median first divergence (replay / sim positions): v410 211 / 196 ticks (was 154 / 149), v409 174 / 161 (was 128 / 124), combined 176 / 165; spawn recall replay / sim v410 81.7% / 71.4%, v409 74.6% / 70.4% (after body push, Galopp, and the recast-buff, missing-spawn and CC-effect merges). The first divergences are now spread thin: projectile hit ticks, inferred-seat cast timing, Zander ally card hits. | `MatchGate.exe`, `outputs/Data host - match gate.json` |

Nothing from November 29 is committed. Everything is in the working tree on `main`.

## The new architecture in one page

- `Data/`: retail `Gameplay.go.bin` model (inheritance, typed constants, curves).
- `Net/`: codec (`NetworkSchema` retail or private ordering, `EntityCodec`, `ReplayWorld`, components incl. NetworkMovement).
- `Runtime/`: generic `World` (entities from retail types, dirty tracking, per-client snapshots, one World for all recipients). **Native clients reserve entity index 895+**; hosts must set `World.DynamicIndexEnd` ≤ 880.
- `Components/` (Projectile), `Strikes/` (Melee/Throw/Area/PBAoE/Beam timing), `Movement/` (Dash/TravelBuff/Knockback/walking, `KnockbackRules`), `Effects/` (retail modification fold, buffs, damage, buff applications from data), `Cast/` (ability state machine), `Rites/` (battlerite overlay), `Vitals/` (health, recovery bar, energy, rage, deaths, orbs).
- `Kits/<Champion>/`: per-champion scripts against `Kits/KitApi.cs` (shared `bin/DataHost.KitApi.dll`; host obligations in `Kits/HOST-CONTRACT.md`).
- `Sim/MatchSim.cs`: composes everything into one tick loop; `SimHostApi.cs` for the live host (round reset, fixed hero ids, removal payloads, owner HUD, pickups).
- `Host/`: live integration (`DataHostHook.cs`, `HostAll.cs` one-World envelopes, `HostSim.cs` sim mode, `HostDrills.cs` live drills).
- `RetailServer/`: the **retail server code runs headless**. A Cecil-patched private copy of MergedUnity (never the install) with `IsServer` switchable runs the retail ability state machine and server movement step. See `specs/oracle-findings.md`.
- Specs with replay evidence for every family: `dataserver/specs/*.md`.

## Run it

Build everything from `work/arena-native/dataserver/` with the `build_*.ps1` scripts (`-Run` runs the gate). They compile atomically into `dataserver/bin/`.

Live host with the new layer: `build_data_host.ps1 -SimOutput <new dir>` (supports every mode; the old `-Output` all-mode build no longer compiles), then run `mixed-test/run_mixed.py` with that host and:
- `DATAHOST_MODE=shadow | heroes | heroes+projectiles | all | sim`
- `DATAHOST_SIM_SCRIPT=1` for host-side bot seats, `--kit-cycle` for client bots that cycle abilities, `--drill-plan <schedule>` with `DATAHOST_DRILLS=<schedule>` for live drills (`mixed-test/drill_schedule.py`, `score_live_drills.py`), `--ordered-seats` for deterministic seat order.

The manual launcher ([Play private 2v2.cmd](../../outputs/Play%20private%202v2.cmd)) still uses the pinned old host and is unchanged.

Friend play on the sim host (1v1/2v2/3v3, all 28 champions, battlerites, unreliable acked snapshots): [FRIEND-PLAY.md](FRIEND-PLAY.md). Kit `Sim Arena - friend candidate.zip` (verification folder), installed at `D:\Battlerite Private Sim Arena`.

## Evidence sources

- **Retail replays:** `D:\Steam\steamapps\common\Battlerite\Battlerite\ClientReplays` (50 newest: 14 v410 incl. the seven of November 30, 36 v409) plus 49 v409 recordings in `...\Old\409\ClientReplays` (origin unknown). v409 data for decoding: `dataserver/data/v409/` (copied from `Old\409`, git-ignored). v409→v410 differs only in season types, so v409 counts as behaviour evidence.
- **The game deletes old recordings:** ClientReplays keeps only the 50 newest. Recording the seven November 30 matches evicted six v409 recordings (restored) and `240124-081552` (Oldur evidence; no copy exists). Every retail recording is now archived in `dataserver/data/replays-archive/` (git-ignored) and the gates search it; copy new recordings there after each session.
- **November 30 recordings (all v410, your client):** `261130-050621` training (Ulric), `-050811` training (Destiny, Varesh, Ulric; Hand of Punishment and Crush), private 1v1s `-051444` Taya vs Ruh Kaan, `-051734` Shen Rao vs Iva, `-052127` Jumong vs Shifu, `-052716` Pearl vs Croak, `-053559` Ezmo vs Varesh. Battlerites in play per champion: `outputs/Data host - rite census 261130.json` (built by `build_kit_census.ps1`); the README "v410 evidence fold" lists confirmed and corrected rules.
- **Friend's recordings:** `D:\Battlerite replays\friend-replays` (28): the other client of the five private matches (their champion's owner-only fields) plus 23 v409 matches from 2025 (18 are the other client of counted matches, 5 are new). Gates take extra folders with `--replays-dir <dir>[,<dir>]`; a recording of a match already counted (same header `MatchIdAsArray`) replaces it only when its client played the gate's champion, so no match is counted twice. `D:\Battlerite replays\friend-gamedata` is a byte-identical copy of `Old` (ignore).
- **More recordings (Nov 30 evening):** `D:\Battlerite replays\friend-replays-261201` (the friend's side of the two Dec 1 private matches `261201-035124` / `-040725` and of all three Nov 24 2v2s), `D:\Battlerite replays\friend2-240325` (a third player, 50 files: other clients of 2024-2026 matches plus `240124-081553`, the other client of the lost Oldur 3v3), `D:\Battlerite replays\friend3-datafarm` (a fourth player, 14 files: other clients of the July/October 2025 matches). They are `--replays-dir` folders, not in `replays-archive`, because 16 share a file name with an archived recording of the same match from another client (the archive script keys on file name).
- **Archive every replay.** The game keeps only its 50 newest `.clientreplay` files and deletes older ones; `240124-081552` (an Oldur 3v3) was lost this way. Run `dataserver/archive_replays.ps1` after every play session (add `-Source <dir>` for a friend's folder). The archive (`dataserver/data/replays-archive/`, git-ignored, 117 files on Nov 30) is what the gates read, together with `--replays-dir`.
- **Replays also contain the recording player's input stream** (record kind 3, one per client frame). MatchGate drives that seat from it.
- **Retail client code as oracle:** `dataserver/Oracle/` indexes every client method that reads each gameplay constant. Probes call retail functions outside Unity (collision, curves, modification fold, locomotion, tick schedule, beam turning, knockback influence). Exact rules: `specs/oracle-findings.md`.

## Open problems, highest value first

1. **Live drills (Nov 30, late): all 28 champions run live; 964/965.** The table and the per-fix evidence are in [`dataserver/README.md`](dataserver/README.md) ("Live drills").
   - Fixed: cast aim now comes from the client frame that carried the cast (Croak FrogLeapRecast, Ezmo Shackle edge); a command's cast intake runs before its movement (`SeatInput.PressCommandIndex`, Jamila Elusive Strike charged windup creep; retail v409 trace via `Feel/CastTrace.exe`); `LastCommandTime` keeps advancing through displacements (retail); Wind Bomb's pull ends on the landing point (Taya EnemyCenter).
   - ServerInterruptCounter exercised live (`drill_schedule.py --sic`, `score_sic_drills.py`): interrupt by stun and refused predicted cast, 2/2, client cancels like the Thorn v410 recordings.
   - Data-roster seats get the derived default cosmetics in their init user rows (`HostAll.ApplyWardrobe`).
   - **Open (decision):** Varesh HandOfPunishment EX EnemyBehindWall misses live because the live target (Ashka, SpellCollisionRadius 0.55) is 5 cm thinner than the offline TutorialDummy (0.6); wall and contact fall on the same tick offline. Server rule is the same; choose between moving the behind-wall target or scoring with the live target's radius.
   - The sim host's counted presses come from the client cast counter; the scripted observer's own input direction sometimes carries (1,0) on single frames (seen as `move-frame` lines in drill logs); harmless now that intake precedes movement, but unexplained.

   Offline: 1,500 scenarios, 1,472 pass / 0 fail / 28 unknown.

2. **Whole-match divergence (Nov 30, evening).** Median first divergence, replay / sim positions: v410 (3 private 2v2s, 13 rounds) 154 / 149 → 194 / 166 (Nov 30 late) → **211 / 178** ticks; v409 (177 rounds) 128 / 124 → 160 / 145 → **166 / 160**; combined (190 rounds) 161 / 149 → **169 / 160**. Spawn recall v410 replay 73.0 → 75.2, sim 64.5 → 67.3; v409 67.9 → 70.8, 65.5 → 67.7. Measured per round on the *earliest* divergence (`firstFieldDivergences[0]` / `firstSpawnDivergence`), not on per-tick totals (those are dominated by cascades after the first miss). `--with-archive` numbers were not re-measured this round.
   - Fixed earlier on Nov 30: Ulric SmiteBuff slot swap and charges; displacement flags on the release tick; Channeling LockRotation; RechargeBuff ammo; mounts end on hits and casts; GradualSlow/GradualHaste; Throw follow-ups and Jumong Trapper; Blossom Tree of Life / Forest Sanctuary; Rush/RookBall end at Duration; MatchGate recording-seat choice, per-cast latency, spawner and follow-up cast objects.
   - Fixed in the evening, server simulation: the retail cooldown rule (ready = release + ceil(30·(PostCastTime + Cooldown)), no slack; census across SoulBolt, RootClaw, TrickShot, Fireball, Splinter, ToxicBolt) with early presses buffered to the ready tick; the CanMoveWhileCasting move fraction outlives the cast for In + Duration + Out; acceleration scales with the speed factor; walk commands use speed/impaired state at command time; Recastable wrappers spawn their inner CastObject and `WeaponChargeGate` is on; HookShotDash from hook hits and wall hits; BlackArrowProjectile on the travel's spawn tick; CelestialSplit / ExtendedCelestialSplit / CelestialRift curve travel (duration from distance, OneWayTrip, return leg, landing push-out); Zander Trick Shot through its kit spawner (clone volleys, OwnerCollisionFilter, enemy-before-ally PriorityCollision); FortifyFactor buffs (HeartsBuff, InfestAllyBuff); kit-spawned projectiles no longer get SpawnOffset twice; displacement IsUnHitable is refreshed before the projectile sweep; a measured set of buffs makes the holder IsUnHitable (`BuffCatalog.UnHitableBuffs`, `--unhit-census`; FlyingStun is *not* unhittable, 0/1,173 ticks).
   - Harness only (MatchGate): seed-tick command clear; fog-of-war resync of non-local seats in sim mode (stale enemy positions); the recorded seat's press command index; Recastable unwrap and released-child aim for cast fitting; drafting rites kept current until fight start; same-tick create+remove entities skipped. Diagnostics: `--cd-census`, `--unhit-census`, `simModePositionError(Onset)`, `recordedSeatPressRecVsSim`.
   - Fixed (body push): champion-vs-champion body push (`DynamicSpatialCollision.SolvePosition`, proven 0.0000000 max error in `Oracle/ProbeBodyPush.cs`; per-command prev-grid + end-of-tick curr-grid with `MapCollisionRadius + 0.0005f` wall clamp, `BuffCatalog.ImmaterialBuffs` + Dead `IsImmaterial`). Cuts pre-divergence ≥0.5 m sim position drift by 30.0% on inferred seats (11,642 → 8,155) and 7.7% on local seats (10,789 → 9,960); MatchGate sim medians v410 178 → 178 (spawn recall 67.27 → 68.01%), v409 160 → 161 (combined 160 → 161; 250728-063437 r1 30 → 115).
   - Left: the client does not move the local hero for 2 ticks after the fight start (client-side / spawn-gate timing, not visible in server state; causes e.g. 261124-055058 r2 Thorn/Igniter grazing side flip 299 → 230); Galopp cast speed (sim 0.375 vs recorded 0.303); recording-seat casts that still start late are mostly cascades after an earlier divergence; ArenaJumpPadSkyDive (82%) and ShadowStalkStealth (54%) are only partly unhittable and are left out of `UnHitableBuffs`.
3. **Snapshot bursts on the live sim host: mostly fixed.** The host now profiles whole ticks (`tick-spike` lines), pre-JITs its libraries, uses SustainedLowLatency GC and runs at High priority. Ticks over 10 ms per session: 824 → 8-10; over 20 ms: 83 → 2-3 (README "Live drills"). The cause was mostly CPU contention with the four clients on the same machine, not GC. Left: about one gen-0 GC every 3 ticks (allocation-heavy per-recipient envelope composition: parse, re-encode, LINQ), first-use JIT of retail MergedUnity code on first casts, and unreliable snapshots with acked baselines (not done). FeelProbe's client-side numbers are confounded today: every run since the first of this session has clients at half the frame rate (frame dt p50 11.4 ms vs 5.8 ms yesterday, also with an unchanged host), so receive spacing must be compared within one day: p5 10.4 ms (no warm-up/priority) → 13.1 (warm-up) → 17.5 (warm-up + priority); retail 26.6.
4. **Retail server code as the cast backend.** `DATAHOST_CAST=retail` runs the retail ability state machine and walk step in MatchSim (`RetailServer/CastBackends.cs`). On its own cast gate it beats the library (full pass 79.1% vs 69.0%). End to end it is still worse (v409: diverges ~11 ticks sooner, IsCasting −3.5 points), because recast windows, cooldown boosters and battlerite recasts were server parts Stunlock never shipped. Next step: feed the library's recast and booster handling into the retail backend. Library stays default. Comparison runs: `outputs/Data host - match gate cast-backend {lib,ret}{410,409}.json`.
5. **Battlerites without evidence.** Many rites were never equipped in any recording. They are scripted from retail constants but unverified. More replays would close these directly. November 30 closed a batch (newly equipped: Destiny 7, Varesh 7, Taya 4, Shen Rao 5, Iva 4, Jumong 4, Shifu 3, Pearl 2, Croak 1, Ezmo 1) and corrected Cross Cut, Meditation, Rejuvenating Shot, Keep Away, the Pinball damage index and Shatter energy; the census and the README fold section list what was confirmed and what is still open. Training dummies show no buffs (no position on the wire), so rite debuffs in training stay unscored; private matches score them.
6. **Exactness work lists** (`build_exact.ps1 -Run`): real (non-rounding) failures: Projectile 46, Strikes 23, Movement 241 objects, Cast 1,525 (872 are the cosmetic cast-bar clock; ~487 fixed by per-player latency).

## Known gotchas

- Run replay gates freely in parallel now: the retail data loader locks files exclusively, so each process loads from a private copy (`Net/SharedFile.cs`, `specs/concurrency.md`). Gates fail loudly if component data can't load.
- The old host sends a removal for an object id it never sent (clients ignore it).
- `MixedArenaHost.cs` carries three hooks (`DataEnvelope`, `DataInput`, `DataClock`). With them unimplemented the default build is method-for-method identical.

## Legacy host notes (before November 29)

The hand-written host and its evidence remain valid for the old path: per-ability `TeamArena*.cs`, `combat/` evidence scripts, ledgers in `outputs/`. The previous pickup point (Alysia Flash Freeze Frozen-control comparison) is superseded by the Alysia kit (`outputs/Data host - Alysia kit gate.json`) and the drills.

| Location on this PC | What lives there |
| --- | --- |
| `C:\Users\joshm\Documents\battlerite-private-arena` | Git working tree. [Private GitHub repository](https://github.com/joshmac007/battlerite-private-arena) |
| `D:\Steam\steamapps\common\Battlerite` | Stock game, gameplay definitions, network schema, maps, replays, `Old\409` |
| `D:\Illaoi Arena\private\client` | Modded client used for playtests |
| `D:\Vesper Private Training\verification\arena-native` | Host builds (`datahost-*`), observers and saved runs (`mixed-test\4-mixed-*`) |
