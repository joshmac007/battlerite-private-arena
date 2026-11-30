# Feel audit: timing, input, lag compensation, movement (retail vs private host vs new sim)

2026-11-29. Scope: the small differences a player feels: tick and clock cadence, input to response, lag compensation,
input buffering, movement prediction and correction, and per-tick ordering. Compares retail v410/v409 recordings with
private-host recordings, using both the legacy `TeamArenaWorld` host and `DATAHOST_MODE=sim` (MatchSim drives the match).
No game client was launched. Every number below comes from recordings already on disk.

| Artifact | Path |
| --- | --- |
| Probe (all measurements) | `Feel/FeelProbe.cs` → `bin/FeelProbe.exe` (build: `Feel/build_feel.ps1`) |
| Record decoder (input frames) | `Feel/FeelRecords.cs` |
| Helpers | `Feel/FeelExplore.cs` (dump input frames / fields), `Feel/FeelScan.cs` (reflection listing of retail types) |
| Reports | `Feel/reports/feel-retail-v410.json`, `feel-retail-v409.json`, `feel-private-legacy.json`, `feel-private-sim.json` |
| Side by side | `Feel/reports/feel-compare.txt` (`python -I Feel/feel_compare.py Feel/reports/feel-*.json`) |

Rerun: `bin/FeelProbe.exe --set "retail v410"` (also `"retail v409" --limit 14`, `"private legacy" --maxPrivate 16`,
`"private sim"`) `--out Feel/reports/<name>.json`. Recordings still being written (a match in progress) are skipped.

## 0. New evidence: every client replay contains the recording player's input

A `.clientreplay` body is a list of records written by `StunNetwork.ClientReplayRecorder.#oHb`:
`byte kind | float32 clientTime | float32 clientTime-start | int32 bits | bytes`. The kinds come from
`ClientReplayEventType`: 0 Connected, 1 Disconnected, 2 DataReceived (server messages; world envelopes start with byte 65),
**3 InputData**, and 4 ReplaySnapshot. Earlier specs assumed there was no input stream. In fact kind 3 is one record per
client frame (56,275 in `261124-053721`), written by `GameClient.#OTb`:

```
float32 StartTime (client clock, same clock as the kind-2 receive stamps)
ranged(-1,108000) Ack (newest world tick the client holds)   int32 frame counter
float32 Duration (frame dt)   #Xd sample (retail Deserialize, delta vs default)   bool   2 x ranged (AimLength, AimLengthOffset)
#Xd = Vector2 InputDirection (0 when idle; the Move flag is NOT a reliable "moving" bit), InputFlags,
      floats [MovementSpeed, movement fraction (0.5/0.8 while casting), TimeScale], 2 bools,
      ints [#a cast slot, #b, #c client cast counter (+1 per client-predicted cast), #d, #e, #f]
```

This gives, on one clock: press time, client-predicted cast time, the frame that a server `LastCommandTime` refers to,
and the receive time of every snapshot. **Retail `LastCommandTime` equals the end (`StartTime + Duration`) of one
client frame to 0 ms in 100% of ticks** (17,129 v410 and 61,937 v409 samples). The server executes the client's frames as
commands.

Caveats: (1) In every retail recording the hero's `Latency` field is 66-67 ms (p5-p95), so the evidence covers one
latency band. Latency dependence cannot be tested. (2) Private recordings are 4 or 6 clients on one machine over
localhost, mostly with scripted input. Their absolute latencies are not player latencies, but host-side differences
measured on the same harness (legacy vs sim) are comparable.

## 1. Measurements (p50, with p5-p95 or p25-p75 where useful)

### 1.1 Cadence and clock
| | retail v410 | retail v409 | private legacy | private sim |
| --- | --- | --- | --- | --- |
| Δms per tick | 34 (89%), 33 (9%), 2-6 ms catch-up ticks (~1%); mean 33.54 | same; mean 33.35 | 33/34 alternating (67/33%), exactly 1000/30 | same |
| Receive spacing, unstarved client (p5/p50/p95 ms) | 26.6 / 33.2 / 42.6 | n/a (60 fps client) | 19.1 / 33.5 / 46.7 | **6.0** / 32.2 / 49.0 |
| Envelopes arriving in bursts ≥3 within 3 ms | 0.0% | 0.1% | 3.7% | **55.9%** |
| One-way jitter vs best in ±2 s (p50) | 9.3 ms | 11.4 ms | 19.2 ms | **190 ms** |
| Client frame dt p50 / p95 | 10.1 / 12.4 ms | 16.6 / 17.3 | 6.0 / 11.9 | 6.8 / **34.9** |
| ΔLastCommandTime per tick | 33.4 ms (4% zero = no command that tick, caught up next tick) | 33.1 | 33.8 (10% zero) | **field never sent** |
| Loop lag: receive stamp − LastCommandTime | 50.6 ms (p5 33, p95 73) | 49.8 | 22.8 (localhost) | n/a |
| `Latency` field | 67 ms on every tick | 67 | **never sent** | **never sent** |
| Client ticks behind newest received at each frame | 0: 71%, 1: 28% | 0: 52%, 1: 47% | 0: 79%, 1: 20% | 0: 72%, 1: 24%, ≥8: 2% |

Retail world ms is real time sampled at each tick: about 34 ms steps plus rare 2-6 ms catch-up ticks. Ages are therefore
correct after a hitch. The private hosts advance ms by tick count (`MixedArenaHost.cs:956`,
`ms = initialMs + (tick-300)*1000/30`), so a late tick still ages everything by 33 ms. Retail sends one envelope per
tick, and its spacing jitter (±8 ms) is network jitter. The sim host sends more than half its envelopes in bursts of 8-12.

### 1.2 Input to response (casts)
| | retail v410 | retail v409 | private legacy | private sim |
| --- | --- | --- | --- | --- |
| Press → client cast counter, idle | 10.9 ms (= 1 client frame) | 16.7 (1 frame) | scripted, n=68 | scripted |
| Press → client counter, hero busy (cast/post) | 80 ms (client-side buffer) | 66 | n=2 | 148 |
| Client counter → server cast start visible | 78 ms (p25-p75 65-98) | 83 | 38 (localhost) | 266 (stalls) |
| Server start tick − client ack tick at the counter frame | 3 (55%), 4 (20%), 2 (18%) | 3 (69%) | 2 (61%), 1 (39%) | spread 1-24 |
| `LastClientCastCounter` echo (owner) | 74 ms after the counter | 83 | **never sent** | **never sent** |
| Windup compensation `ceil(30·CT) − T`, idle ≥3 ticks | **2: 97%**, 1: 2% | 2: 90%, 1: 5% | **1: 88%**, 2: 12% | 2: 100% |
| Post end → next server cast start | 6 ticks (39%), 4 (12%) | 3 (18%), 6 (17%) | scripted pacing | scripted pacing |

Retail model, from this data: the client predicts the cast one frame after the press and stamps it with its cast
counter. If the hero is busy, the client holds the press until it is legal locally. The server starts the cast 2-4
ticks after the client's newest tick and shortens the windup by 2 ticks, so the server release lands where the client
predicted it. The server echoes the counter back to the owner.

### 1.3 Movement
| | retail v410 | retail v409 | private legacy | private sim |
| --- | --- | --- | --- | --- |
| Step − Velocity·ΔLastCommandTime (steady) | p50 0.2 mm, p75 0.7 mm | 0.3 / 8 mm | no Velocity on wire | no Velocity, no LCT |
| Step − Velocity·Δms (same ticks) | p50 11 mm | 4.8 mm | | |
| Client re-prediction error, steady walking (p50/p75/p95) | **0.2 / 4 / 163 mm** (n=4,298) | 0.5 / 8.7 / 172 mm | **9.0 / 18 / 132 mm** (n=6,681) | not measurable (no LCT) |
| ... stop ticks | 0.3 mm p50 | 44 mm (60 fps) | 24 mm | |
| ... start ticks (from rest) | 81 mm p50 (model gap, §2 item 9) | 95 mm | 76 mm | |
| Press move → visible motion from rest | 82 ms | 83 | n/a | n/a |

"Re-prediction" runs the recording client's own frames, those ending in `(LCT(k-1), LCT(k)]`, through the dataserver
walking model (`Locomotion` AccelerateThenFriction, accel 150, friction from the wire, no collision). It starts from
the server pose at k-1 and is compared with the server pose at k. That error is the correction the client applies.
Ticks with casts, displacements or deaths are excluded.

### 1.4 Hits and rewind
Retail does not rewind targets to client time. The strike and projectile gates resolve hits against the server's
pre-move poses at the server tick (`strikes gate`: melee 787/789; `projectile gate`: hits 938/977). Windup shortening is
the only lag compensation visible. Neither private host rewinds either, so there is nothing to change here.

## 2. Ranked feel differences and fixes

Ranked by expected player impact × evidence. "Sim" means `DATAHOST_MODE=sim` (MatchSim + HostSim + DataHostHook).

1. **Movement is not executed from the client's commands (legacy and sim).** Retail moves the hero by each client frame
   (`step = V·ΔLCT`, residual 0.2 mm) and stamps that frame's end into `LastCommandTime`, so client prediction matches to
   the millimetre (re-prediction error p50 0.2 mm). Legacy moves `speed/30` per server tick from the last sample's
   direction, with instant velocity (`NativeVesperPlayers.Advance:385`, `Accept:220`). Yet it reports
   `LastCommandTime = max(CommandEndTime)` (`:238`), so the client corrects every tick: p50 9 mm, p75 18 mm, roughly 45×
   retail's p50. Legacy also never sends `Velocity`. The sim has the right model (`Locomotion.Execute` per `MoveCommand`),
   but `DataHostHook.SimInputs` (`:112-145`) never fills `SeatInput.Commands`. MatchSim then falls back to one command per
   tick stamped with the server clock (`MatchSim.cs:416`, `NowMs/1000f`). `LastCommandTime` and `Velocity` are never
   written: they are in 0 of 176,991 sim hero updates, against 100% of legacy updates for `LastCommandTime`. The client
   has no reconciliation anchor.
   **Fix:** `NativeTrainingInput.Read` (`:84-95`) currently discards all but the last of up to 25 samples. Keep each one
   as (duration, running end time, `#Xd` InputDirection, flags, movement fraction) and map each to
   `MoveCommand(dir, duration, endTime)` in `DataHostHook.SimInputs`. In the MatchSim fallback, keep the previous LCT
   instead of `NowMs`. In `MatchSim.WriteNetwork`, write `LastCommandTime = Walk.LastCommandTime`, `Velocity`,
   `InputDirection`, `Friction` and `Acceleration`, and add `LastCommandTime` and `Velocity` to `HostSim.HeroFields`.
   Legacy: `NativeVesperPlayers.Advance` integrates per sample with accel 150 and friction 30. *New sim: the model is
   handled; the wiring is missing.*

2. **Sim send cadence stalls.** 55.9% of sim envelopes arrive in bursts of 3 or more (sizes 8-12 are common), against
   3.7% for legacy on the same harness and 0% for retail. Unstarved receive spacing p5 is 6 ms (legacy 19, retail 27), and
   one-way jitter p50 is 190 ms (legacy 19, retail 9). Clients in sim runs are also frame-starved (p95 35 ms), which
   points to host CPU. The loop catches up 4 steps at a time and then `Thread.Sleep(1)` (`MixedArenaHost.cs:955-963`),
   so any Step over 33 ms becomes a burst followed by a gap. **Fix:** profile `HostSim`, `MatchSim.Step` and the
   per-recipient snapshot/splice (`HostSim.Splice`). Encode the sim World once per tick, not per recipient pass, and
   keep the tick under 10 ms. Send each envelope as soon as its tick is computed rather than in batches. Call
   `timeBeginPeriod(1)` (Windows 10 2004+ and Windows 11 timer resolution is per process; without it `Sleep(1)` is about
   15.6 ms). Stamp `ms` from the stopwatch (see item 6).
   *2026-11-30 (late), live sim host:* whole-tick profiling (`tick-spike` lines: stage split, `other` remainder, GC collections in the
   tick) showed most 15-70 ms ticks had no GC and no stage cost: the four clients on the same machine preempted the host. The host now
   runs at High priority, pre-JITs the DataHost/kit/host methods and uses SustainedLowLatency GC. Ticks over 10 ms: 824 -> 8-10 per
   session; over 20 ms: 83 -> 2-3; tick mean 6.4 -> 2.9 ms (dataserver README "Live drills"). Still open: ~1 gen-0 GC per 3 ticks
   (per-recipient parse/re-encode), first-use JIT of retail code, encoding the sim World once per tick.

3. **Casts start from held-button edges, not from the client's cast counter (legacy and sim).** Retail clients predict
   the cast one frame after the press (10.9 ms) and send cast slot `#Xd.#a` plus counter `#Xd.#c`. While the hero is busy
   they buffer the press (p50 80 ms). The server echoes `LastClientCastCounter` (p50 74 ms). Both private hosts rebuild
   presses from `Held & ~last` per message (`NativeTrainingInput.cs:115`, `SimInputs:116-119`) and never echo the
   counter: it is in 0 updates in both sets, and `DataHostHook.cs:268` sends it only for Ashka owners in the mirror path.
   The client predicts against a server that may disagree: a tap released during post-cast is lost in legacy, and holding
   M1 repeats. **Fix:** decode the `#Xd` ints in `NativeTrainingInput` (cast slot and counter). On each counter
   increment, call `AbilitySystem.Press(slot, ...)` (sim) or route to the kit (legacy). Write `LastClientCastCounter`
   (LocalUser) for every owner in `MatchSim.WriteNetwork`. *New sim: buffering is handled (`CastModel.BufferTicks=6`,
   GCD from release+1); the counter trigger and echo are missing.*

4. **Legacy windup is one tick longer than retail.** Retail shortens windups by 2 ticks (97% of idle casts, v410; 90%,
   v409); legacy by 1 (88%). With retail latency, legacy releases about 33 ms after the client's predicted release.
   **Fix:** in the `TeamArena*` cast state (per-kit `CastRate` / windup ticks), use `T = ceil(30·CastTime) − 2` with the
   idle cap `c = min(2, max(0, g + 2 − 2))`. *New sim: handled* (`AbilitySystem.WindupTicks`, 2 in 100% of sim casts).
   Keep `CastModel.LatencyCompTicks = 2`. The retail data has only one latency band (67 ms), so do not derive it from
   measured RTT without new evidence. If it is ever derived, cap it at `MaxLatencyCompensation` 0.15 s (4 ticks).

5. **The `Latency` field is never sent (legacy and sim).** Retail sends it every tick (67 ms). The client may use it
   (ping display, presentation timing). **Fix:** write `Character.Latency` from Lidgren `AverageRoundtripTime`, either in
   `ArenaStockFrames.ArenaWriteVitalsEntry` and `ArenaVitals`, or in `MatchSim.WriteNetwork` through a host-provided value.

6. **The world ms clock is tick-count based, not real time.** Retail: 34 ms (89%) / 33 ms (9%) steps plus 2-6 ms
   catch-up ticks, mean 33.54 ms per tick. Ages, buffs and projectiles run on ms, so after a server hitch they still
   advance by real time. Private: exactly 1000/30 per tick (`MixedArenaHost.cs:956`). After a stall (item 2) the sim
   ages objects by tick count, so projectiles and buffs slow down in wall time, then the burst replays them.
   **Fix:** `ms = initialMs + (long)clock.Elapsed.TotalMilliseconds` at the tick (monotonic, at least prev+1). The sim
   already reads ms from `BeginFrame(tick, ms)`, so no sim change is needed. Normal play changes by about 1% (windups count
   ticks; retail ticks are 33.5-33.9 ms).

7. **World envelopes go `ReliableOrdered` with no ack baselines (legacy and sim).** Retail clients ack the newest world
   tick in every input frame (0-1 tick behind), which fits unreliable snapshots with deltas against acked baselines. Over
   localhost there is no loss, so this is invisible in the recordings. On a real link, one lost packet holds every later
   snapshot for at least 1 RTT: a freeze, then a burst. Code-only (`MixedArenaHost.cs:146,801`). **Fix:** send envelopes
   `UnreliableSequenced`, and let the Runtime `ClientView` keep per-client acked baselines from `NativeTrainingInput.WorldAck`
   (resend until acked, as `SnapshotGate` characterizes).

8. **Legacy keeps walking on stale input for 300 ms.** `NativeVesperPlayers.FreshTicks = 9` repeats the last direction
   when no input arrives. Retail executes only received commands: 4% of ticks have ΔLCT = 0 and catch up on the next tick.
   **Fix:** advance only by received command time (item 1 removes this).

9. **Acceleration from rest in `Locomotion` does not match the retail client.** Re-predicting retail frames with the
   sim's blend leaves 81 mm p50 error on start ticks (v410 n=517; v409 95 mm). Stop ticks match at 0.3 mm and steady
   walking at 0.2 mm, so the frame alignment is fine and the first-command acceleration rule is what differs. In the sim,
   every start from rest would snap about 8 cm once the client reconciles. **Fix:** transcribe the retail per-command
   integrator `#vNb.#E7b::#Ot` into `Locomotion.NextVelocity`. `Oracle/ProbeLocomotion.cs` already runs it headless.
   Gate it with FeelProbe's `clientRepredictionError_m(start ticks)`, which should drop to mm level.

10. **Per-tick ordering.** Retail: the release snapshot carries the cast object spawn and the post flags together
    (`cast-pipeline.md` §3). The next cast after a post end starts 6 ticks later in 39% of v410 cases (GCD); buffered
    presses start at the first legal tick. *New sim: handled* (Released spawns in the same Step; GCD from release+1,
    6-tick buffer). Legacy has per-kit timings and no shared GCD or buffer. Its scripted-input data cannot show the
    effect (pacing 14-16 ticks). Low priority once item 3 lands.

Not differences: projectile and melee hit timing (no rewind, §1.4); retail start-to-release is in ticks, and both
private hosts count ticks; envelope Δtick is always 1 in all sets.

## 3. Open questions
- Latency dependence of the windup compensation and of the "server start = ack + 3" offset needs a retail recording
  at another ping. All 17 probed retail recordings show `Latency` 66-67 ms.
- Exact meaning of `#Xd` ints `#b`, `#d` and `#f` (49 appears in `#f` while some casts run) and of the two bools.
- Whether the retail server takes the per-command movement fraction (`#Xd` float 2) from the client or recomputes it.
- Private sim runs mostly use host-side scripting (`DATAHOST_SIM_SCRIPT`), so their input-to-response numbers reflect the
  script, not players. Rerun FeelProbe on a human-played sim run after items 1-3.

## 4. Live-drill findings for the Cast owner (Host stream, 2026-11-29)

From live isolated drills through real private clients (`DATAHOST_MODE=sim`, `mixed-test/drill_schedule.py`,
`score_live_drills.py`; the observer logs the client's own cast check, retail `#f.#mY.#WX`, to `client-N/mixed-castcheck.csv`):

- **Retail clients do not queue a same-slot press during cooldown.** In the Ashka combo drills (Fireball, then
  FireballSecond pressed at t21), the client's own check returns `cooldown` (#KY 3) for the second press: the first cast's
  0.3 s cooldown is still running. Following the oracle's queue rules (§2: same slot or same ability group under 3 s is not
  queued), the client drops the press: it never increments its cast counter and nothing reaches the server. The offline sim
  (`CastModel.BufferTicks = 6`) buffers it and casts at about t23, so the offline drill expectations for these chains assume a
  buffer the retail client does not provide. Suggested Cast change: buffer only within the oracle's queue windows
  (GCD / interrupted / spell-blocked; cooldown left < 0.1 s; remaining cast < 0.25 s; remaining channel < 0.25 s; not same
  slot or group while the current cast is under 3 s; 0.25 s expiry). A blanket 6-tick buffer is more generous than retail.
- **Cast counter lockstep (retail v410 owner recordings).** The server sets `LastClientCastCounter` to the cast's client
  counter on the start tick and increments `AbilityCastCount` on the release tick, so the two are equal whenever the hero is
  idle (Thorn `261124-055058`: 19/19 … 36/36 across every cast, including recasts and chain links). A server cast the client
  did not predict leaves `AbilityCastCount` one ahead for the rest of the match. The live host now aligns the count to the
  client counter on every counter-started cast (`HostSim.AlignCastCount`).
- **Child keep-alive and casting row (live drills, 2026-11-30).** The native client stops updating a child object (its
  AbilityStateSystem included, and with it the local cast intake `#JY.#AY`) about 4 s after the object's last server entry.
  Retail resends every champion child at least every 15 ticks, and the live host now does the same. The hero's
  `CastingAbilityIndex` is the Abilities-table row of the casting ability (−1 idle), not a slot number.
- **Combo and recast slot swaps must come from the server.** The owner's AbilityStateSystem `AbilitySlots[slot].SlotId` has
  to follow the chain's next ability (and recast windows). Without these swaps, the client's combo prediction drifts from the
  server's and the client stops predicting casts. The live host derives the swaps from the AbilitySystem (`NextLink`). For
  recasts on EX slots, which AbilitySlots entry receives the recast still needs to be verified against retail.
