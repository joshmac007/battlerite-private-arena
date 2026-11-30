# Battlerite Private Arena developer handoff

**November 29, 2026 (evening) · Steam build 25058153 · Gameplay v410 (v409 replays usable as evidence)**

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
| Live drills | Ashka no-rite 31/33 live vs 33/33 offline; Lucie no-rite 23/30 (remaining: first-cast asset stall, DoT-tick damage scoring, one Fire Wall target difference). | `4-mixed-dd98fa55`, `4-mixed-315de07c` `live-drill-score.json` |
| Whole-match agreement | Partial. A simulated round stays in step with the original for ~4–5 s median before a missed event cascades. Deaths from missed heals lead. | `MatchGate.exe`, `outputs/Data host - match gate.json` |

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

## Evidence sources

- **Retail replays:** `D:\Steam\steamapps\common\Battlerite\Battlerite\ClientReplays` (50 newest: 14 v410 incl. the seven of November 30, 36 v409) plus 49 v409 recordings in `...\Old\409\ClientReplays` (origin unknown). v409 data for decoding: `dataserver/data/v409/` (copied from `Old\409`, git-ignored). v409→v410 differs only in season types, so v409 counts as behaviour evidence.
- **The game deletes old recordings:** ClientReplays keeps only the 50 newest. Recording the seven November 30 matches evicted six v409 recordings (restored) and `240124-081552` (Oldur evidence; no copy exists). Every retail recording is now archived in `dataserver/data/replays-archive/` (git-ignored) and the gates search it; copy new recordings there after each session.
- **November 30 recordings (all v410, your client):** `261130-050621` training (Ulric), `-050811` training (Destiny, Varesh, Ulric; Hand of Punishment and Crush), private 1v1s `-051444` Taya vs Ruh Kaan, `-051734` Shen Rao vs Iva, `-052127` Jumong vs Shifu, `-052716` Pearl vs Croak, `-053559` Ezmo vs Varesh. Battlerites in play per champion: `outputs/Data host - rite census 261130.json` (built by `build_kit_census.ps1`); the README "v410 evidence fold" lists confirmed and corrected rules.
- **Friend's recordings:** `D:\Battlerite replays\friend-replays` (28): the other client of the five private matches (their champion's owner-only fields) plus 23 v409 matches from 2025 (18 are the other client of counted matches, 5 are new). Gates take extra folders with `--replays-dir <dir>[,<dir>]`; a recording of a match already counted (same header `MatchIdAsArray`) replaces it only when its client played the gate's champion, so no match is counted twice. `D:\Battlerite replays\friend-gamedata` is a byte-identical copy of `Old` (ignore).
- **Archive every replay.** The game keeps only its 50 newest `.clientreplay` files and deletes older ones; `240124-081552` (an Oldur 3v3) was lost this way. Run `dataserver/archive_replays.ps1` after every play session (add `-Source <dir>` for a friend's folder). The archive (`dataserver/data/replays-archive/`, git-ignored, 117 files on Nov 30) is what the gates read, together with `--replays-dir`.
- **Replays also contain the recording player's input stream** (record kind 3, one per client frame). MatchGate drives that seat from it.
- **Retail client code as oracle:** `dataserver/Oracle/` indexes every client method that reads each gameplay constant. Probes call retail functions outside Unity (collision, curves, modification fold, locomotion, tick schedule, beam turning, knockback influence). Exact rules: `specs/oracle-findings.md`.

## Open problems, highest value first

1. **Client stops predicting some casts in live sim mode: root causes found and fixed (November 30).** Live Ashka drills (no battlerites, 33): **31/33 live vs 33/33 offline** (run `4-mixed-dd98fa55`, host `datahost-drill17`, observer `datahost-drill-observer10`, `DATAHOST_MODE=sim DATAHOST_TICK_CLOCK=34`), up from 14/33 (`4-mixed-b6e06e40`; 20/33 with the corrected scorer). Lucie no-rite (30): **23/30** (`4-mixed-315de07c`); every Lucie cast reaches the server except the session's first, and the other six fail only on `damage` (below). What was wrong:
   - **The client's AbilityStateSystem went to sleep (host).** The native client stops running a child object's Update roughly 4 s after its last server entry. Our host sent the owner's AbilityStateSystem only when its HUD rows changed, so after ~4 s without a cast `#JY.Update` (and with it the local cast intake `#JY.#AY` → `#CY`/`#DY`) stopped running. The next press was never queued or counted and nothing reached the server, and that state persisted until a server-side cast woke the system. This is the "stops predicting partway through" bug: drills 23+ in the old run, the Ignite drills after the ultimate, and everything after drill 4 in the other schedule order. Retail resends every champion child at least every 15 ticks (Thorn v410: child max gap 15). Fix: `HostSim.ApplyOwnerHud` includes every seat's three child objects (300+3s+0..2) unchanged every 15 ticks. Proof: Update entry/exit counters in `client-1\mixed-jy.csv` (gaps of 117–149 ticks before, none after the first cast after the fix).
   - **`CastingAbilityIndex` on the wire was the sim's 1-based slot (0 = idle).** Retail sends the casting ability's row in the Abilities table, −1 when idle (Thorn v410: −1 / RootClaw 0 / RootClawSecond 1 / DireThorns 6). The client reads the casting row from it (`#Sk.#mk`) for cast progression, the interrupt check (`#yY`) and `#WX`. Fixed in `HostSim.FillHero` (`AbilityRow`).
   - **Observer bugs (harness):** (a) presses keyed off `mixedTick`, which refreshes every 3 ticks, so 2-tick windows were skipped (drills 5, 6, 20–22 had no input). The observer now uses the native tick and sends a skipped press once, late. (b) A `"{4:R}"` format on ints threw out of `SetInput` once per 3 ticks in every drill window. That aborts the client's whole input step for that frame (`client.log`: "UpdateThread - Failed to get or copy view state"). Fixed, and logging can no longer throw.
   - Drill pre-buffs now carry a source `AbilityType` (retail never sends 0).
   - **Scorer** (`score_live_drills.py`, `LiveDrillObserve`): durations allow one server tick of quantisation (live = spawn→removal on the 34 ms clock; offline = nominal Duration). A status spawned on the target counts as a hit (Molten Chains Petrify). Duration uses the first spawn at/after the cast (prebuff Ignite is replaced). Chain drills ignore the prefix cast's hits.

   Still open: (i) the session's first live cast can be lost to a ~3 s client stall while the first ability effects load (Ashka drill 1 in `dd98fa55`, Lucie drill 0); a warm-up cast before drill 0 would remove it. (ii) Ashka Fire Wall EnemyOut: the real Lucie target takes Ignite from the wall line at the out-of-range spot (offline target is TutorialDummy; check radius/position). (iii) Lucie `damage` checks: live counts DoT ticks in the health drop, offline `damage` excludes `tick` hits (Toxic Bolt 18 vs 12, Deadly Injection EX 24 vs 0, Crippling Goo 38 vs 18); scorer gap, not gameplay. (iv) Retail clients don't queue a same-slot press during cooldown; the sim's 6-tick buffer is more generous (`specs/feel.md` §4). (v) The host never sends `ServerInterruptCounter` (retail sets it when the server interrupts a cast so the client cancels its prediction).

   Diagnostics left in place: the observer (`mixed-test/ObserveTopbar.cs` hooks) logs the client's own cast path around drill presses to `mixed-castqueue.csv` (`#WX` results, hero queue/counter fields) and AbilityStateSystem Update counts to `mixed-jy.csv`. The client replay's input frames (`FeelExplore.exe --frames`) show the client cast counter per frame.
2. **Whole-match divergence.** Missed heals cause early deaths in the sim (shard pads, arena items). Then the extra knockbacks and recast windows the match gate lists.
3. **Snapshot bursts on the live sim host.** Average tick cost is ~3.6 ms; spikes up to 60–80 ms (GC/JIT suspected). Not fixed. Unreliable snapshots with acked baselines are not done either.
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
