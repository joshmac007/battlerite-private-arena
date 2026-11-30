# Battlerite Private Arena developer handoff

**November 29, 2026 (evening) · Steam build 25058153 · Gameplay v410 (v409 replays usable as evidence)**

The project runs private Arena matches in the actual Windows Battlerite client. On November 29 the server side was rebuilt the way the retail game was built: a **data-driven host** in [`dataserver/`](dataserver/README.md). Generic objects get their network fields from retail data. Shared components (cast pipeline, projectiles, melee/throw/area, movement, buffs and modifications, battlerites, vitals) are driven by retail constants. Per-champion scripts cover the bespoke rest. Every piece is gated against your original replays.

The older hand-written host (`MixedArenaHost.cs` + `TeamArena*.cs`) still works and is still the default. The new layer plugs into it through three partial-method hooks that compile to nothing when unused.

## Where things stand

| Area | State | Evidence |
| --- | --- | --- |
| Network codec | Done. Retail, private-host and v409 traffic decodes and re-encodes bit-identically, including per-type component sections (hero movement). | `RoundTripTest.exe`: 460,883/460,883 v410 entries; `RoundTripV409.exe`: 5,655,738 + 1,043,804 v409 entries; private host 15,460,961/15,462,875 (remainder = relayed retail padding) |
| Component libraries | Done, each with a replay gate. | Table in [`dataserver/README.md`](dataserver/README.md) |
| Champion kits | **All 28** built and gated. | 162,012/168,844 kit checks (96.0%), final sweep 22:05; per-champion table in the dataserver README |
| Isolated drills | Every ability and battlerite, offline through the sim. Expectations come from retail data plus measured rules; 511+ corrections where replays contradicted constants-only expectations, each tagged with its evidence. | `DrillRunner.exe`: 1,500 scenarios, **1,472 pass / 0 fail / 28 unknown**; unknowns are mostly recasts whose window opening isn't modelled |
| Live host, new layer | Works with native clients. `DATAHOST_MODE=all`: the World composes every envelope, bit-identical to the old host, all verifiers pass. `DATAHOST_MODE=sim`: MatchSim drives gameplay; real client presses played a 2v2 to 3-1 with 0 client errors. | Runs listed under "Live runs" |
| Live drills | Harness built. Where presses reached the server, live = offline (12/12 on Ashka). The client stopped sending some presses (open bug below). | `4-mixed-289196a8\live-drill-score.json` |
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

- **Retail replays:** `D:\Steam\steamapps\common\Battlerite\Battlerite\ClientReplays` (6 v410, 43 v409) plus 49 v409 recordings in `...\Old\409\ClientReplays` (origin unknown). v409 data for decoding: `dataserver/data/v409/` (copied from `Old\409`, git-ignored). v409→v410 differs only in season types, so v409 counts as behaviour evidence.
- **Replays also contain the recording player's input stream** (record kind 3, one per client frame). MatchGate drives that seat from it.
- **Retail client code as oracle:** `dataserver/Oracle/` indexes every client method that reads each gameplay constant. Probes call retail functions outside Unity (collision, curves, modification fold, locomotion, tick schedule, beam turning, knockback influence). Exact rules: `specs/oracle-findings.md`.

## Open problems, highest value first

1. **Client stops predicting some casts in live sim mode.** Found and fixed so far:
   - unacknowledged movement commands (the client's command buffer grew to 6,400);
   - M1 missing from the cast-counter mapping;
   - **combo slot swaps never sent to the client.** After a combo's first cast the client's combo state drifted, and it stopped predicting. This is a live-play bug, now fixed in `HostSim.cs`;
   - EX key mapping;
   - champion rebuilds between drills, which also caused client crashes. Drills now reset in place.

   Live Ashka drills: 14/33 vs 33/33 offline (`4-mixed-b6e06e40`, host `datahost-drill14`, observer `datahost-drill-observer4`, `DATAHOST_TICK_CLOCK=34` for drills). Where presses reach the server, live = offline.

   Counter lockstep now matches retail, checked against the Thorn v410 replay: `LastClientCastCounter` takes the client counter at cast start, and `AbilityCastCount` increments at release. Still open:
   - Drills 20–22: the observer sends no input at all (unknown why).
   - From drill 23: the client presses, its own check (`#mY.#WX`, logged to `client-1\mixed-castcheck.csv`) says castable, yet its counter never advances. Next step: log the client's cast-queue internals around ticks 2880–2960.

   Also found: retail clients don't queue a press on a slot that's still on cooldown. Our sim's 6-tick buffer is more generous than retail (`specs/feel.md` §4).
2. **Whole-match divergence.** Missed heals cause early deaths in the sim (shard pads, arena items). Then the extra knockbacks and recast windows the match gate lists.
3. **Snapshot bursts on the live sim host.** Average tick cost is ~3.6 ms; spikes up to 60–80 ms (GC/JIT suspected). Not fixed. Unreliable snapshots with acked baselines are not done either.
4. **Retail server code as the cast backend.** `DATAHOST_CAST=retail` runs the retail ability state machine and walk step in MatchSim (`RetailServer/CastBackends.cs`). On its own cast gate it beats the library (full pass 79.1% vs 69.0%). End to end it is still worse (v409: diverges ~11 ticks sooner, IsCasting −3.5 points), because recast windows, cooldown boosters and battlerite recasts were server parts Stunlock never shipped. Next step: feed the library's recast and booster handling into the retail backend. Library stays default. Comparison runs: `outputs/Data host - match gate cast-backend {lib,ret}{410,409}.json`.
5. **Battlerites without evidence.** Many rites were never equipped in any recording. They are scripted from retail constants but unverified. More replays would close these directly.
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
