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
| Live drills | Ashka 33/33, Lucie 30/30, Freya 38/48, Thorn 39/48 live (offline all pass); the 19 remaining fails are chain links, retail-correct (open problem 1). | live-drill table in `dataserver/README.md` |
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

1. **Live drills: client cast prediction fixed; remaining differences are retail-correct (November 30).** Results per session (host `datahost-drill20`, observer `datahost-drill-observer10`) are in the live-drill table in [`dataserver/README.md`](dataserver/README.md): Ashka 33/33, Lucie 30/30, Freya 38/48, Thorn 39/48 (offline: all pass), Ashka HeatUpgrade 1/1. Fixes, in order found:
   - **Child keep-alive (host).** The native client stops updating a child object about 4 s after the object's last server entry. For the owner's AbilityStateSystem that switched off the local cast intake (`#JY.Update` → `#AY`), so presses after an idle pause were never predicted. Retail resends champion children at least every 15 ticks; `HostSim.ApplyOwnerHud` now does too.
   - **`CastingAbilityIndex`** is the casting ability's Abilities-table row (−1 idle), not the sim slot.
   - **Recast slot swap (host).** While a recast window is open, `AbilitySlots[slot].SlotId` points at the recast row (retail Thorn: Burrow row 8 → Unburrow row 9). The recast row does not carry the slot's shared cooldown (retail: own short CooldownEndTime). Before this, Thorn's Unburrow was never castable on the client.
   - **`ServerInterruptCounter` (host).** When the server interrupts a cast (anything except the drill reset) or rejects a client-counted cast, the host sets it to the client's cast counter. Retail does the same (Thorn v410: t3736 stun → 49 = LastClientCastCounter; t2900; t4874 rejected while interrupted). The client then cancels its own prediction. Drills never trigger this case (0 interrupts), so it is not yet exercised live.
   - **Harness.**
     - Warm-up drills press every binding once before drill 0. The first cast of an ability stalls the client ~3 s while effect assets load (no commands sent); that stall lost the session's first drill.
     - The observer uses the native tick for press windows, and its logging can no longer throw out of `SetInput`.
     - Chain-link presses are held 10 ticks, because the retail client casts a same-group link on a held key, not a queued tap.
   - **Scorer** (`score_live_drills.py` + `LiveDrillObserve`), now measuring what offline measures:
     - `damage`: the client-observed drop minus the server-logged DoT ticks and other sources. Lucie's six damage-only diffs were DoT ticks. Ashka Fire Wall EnemyOut takes Ignite from the wall line both live and offline, at the same position; only the scorer differed. No radius or position difference.
     - `energy.release`: the cost only (an on-hit gain can land on the release tick).
     - Client shift: live cast start − offline cast start.
     - `buff:`/hit checks respect the spawn's Target. RootClawControlBuff lands on the caster.
     - Durations allow one tick of quantisation.
     - Chain drills ignore the prefix cast's hits.

   Still open: the 19 Freya/Thorn chain-link fails. Live, the link starts 2–4 ticks after castability, because the retail client doesn't queue same-group presses. Its windup is then up to 2 ticks shorter (idle-capped latency compensation). Offline buffers the tap. Both behaviours are retail-correct for their inputs. Live = offline needs the sim's 6-tick buffer to follow the retail queue rules (`specs/feel.md` §4). Exercise `ServerInterruptCounter` in a real match (kit-cycle 2v2 with stuns). Diagnostics stay in the observer: `mixed-castqueue.csv` (client `#WX` results, queue/counter fields around presses) and `mixed-jy.csv` (AbilityStateSystem update counts).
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
