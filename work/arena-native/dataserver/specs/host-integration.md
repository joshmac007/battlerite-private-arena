# Host integration: putting the data-driven World behind the live private host

2026-11-29. Scope: how `DataHost.Runtime.World` replaces the hand-built world model inside
`MixedArenaHost` while transport, lobby, opening, input decoding and match rules stay as they are.
Line numbers refer to the files as of this date. `combat/`, `bootstrap/` and `rules/` are relative to
`work/arena-native/`, and `native-retail/` is `work/native-retail/`.

Prototype: `dataserver/Host/PrivateRoundTrip.cs` (build `dataserver/build_host.ps1`,
output `dataserver/bin/PrivateRoundTrip.exe`). Report: `outputs/Data host - private host round trip.json`.

---

## 0. Headline results (stage a0, offline, done)

The generic codec reads and re-writes the private host's own envelopes. Input: 60 saved `run_mixed.py`
runs, 256 client recordings (`client-N/Battlerite/ClientReplays/*.clientreplay`), each decoded with that
client's private `NetworkStructure.bin`.

| Measure | Result |
| --- | --- |
| Entity entries decoded | 1,093,098 / 1,093,098 (0 decode failures, 0 updates to unknown indices) |
| Entries re-encoded bit-identical with zero padding | 1,093,078 (99.998%) |
| World envelopes re-framed bit-identical | 318,555 / 318,583 |
| Hero entries with a decoded `NetworkMovement` tail | 1,007,827 |
| Removals / removal payloads parsed | 4,596 / 1,584 |

All 20 entry and 28 envelope differences come from one run, `4-mixed-6235d8f7`. That run used the recorded
retail opening, and the host relays those retail packets verbatim (ticks 294-300). They contain the retail
server's stale pad bits: the entries match once those pad bits are supplied, and the envelopes differ at the
removal/trailer padding. No packet the private host writes itself differs. The 16 "replay aborted" rows
are zero-byte second replays (for example `4-mixed-17558216/client-*/…183819.clientreplay`, 0 bytes).

**Audience split (precursor to shadow mode).** For every (tick, entity) received by two or more clients,
the non-local copies are bit-identical, except for 8 per run, all in the init frame. Those 8 are the
per-recipient `UserGameData` permutation (×4) and the hero spawn's per-recipient user slot (×4). The only
`Local=1` entries are the owner's `AbilityStateSystem` initializer and cooldown updates, plus Ashka's owner
vitals. One world state plus a per-recipient projection therefore reproduces every stream.

### Three integration bugs the prototype found (must fix before stage b)

1. **Wire order.** The private host numbers types with `ArenaWireTypes`, which appends the custom ids
   1937802501..1937802531 at the end (`ArenaFrames.cs:17-45`, sort at 37-41). The private clients use the
   same order. `NetworkSchema` takes the retail type table (`#vNb.#DPb.#iOb`, `Net/NetworkSchema.cs:93`),
   which places the custom ids in sorted position. **1,211 of 11,856 types get a different wire index**.
   These are all types with an id above the custom range, for example Flash Freeze's area
   `2025831158` (host wire 11123). The retail table decodes that wire as `Royale_Season014Week09BattlePassQuestsPool`.
   The same shift garbled every owner `AbilityStateSystem` initializer, whose nested ability tables use
   these type indices. The prototype re-indexes the schema (`HostOrder` in `PrivateRoundTrip.cs`). With that
   fix all decode failures and unknown-index updates disappear.
   **GameObjectTypeId field values** (`AbilityType`, `Character`, and so on) still go through the retail
   type table. That is harmless for a bit round trip, but a World that *sets* `AbilityType=<id above
   1937802531>` would emit the wrong index. Stage b needs a NetworkSchema option, owned by the Net stream,
   for a private ordering. Either remap the ids passed to `GameValueSerializer` through
   `retailOrder[hostIndex(id)]` and back, or wrap `#DPb`.
2. **Writer capacity.** `EntityCodec.Encode` creates `Retail.NewWriter(64, padFill, …)`
   (`Net/EntityCodec.cs:292`, `Net/Retail.cs:137-143`). With no `padFill`, the retail writer is capped at
   64 bytes and silently truncates entries longer than 512 bits. 245 private entries are longer: every owner
   `AbilityStateSystem` initializer (about 3,000 bits) and some others. `RoundTripTest` never hit this because
   it always passes the original bytes as `padFill`. The World's snapshot builder must size the writer (or
   `Encode` must grow it). The prototype passes a zero buffer sized to the entry.
3. **Illaoi components.** `ComponentRegistry` loads the retail gameplay data (`Net/Components.cs:150`,
   `RetailPaths.DataDir`), which has no Illaoi row (1937802518). The Illaoi hero tail (46,813 entries) stays
   a `RawComponentPayload`. It round-trips verbatim but is not decoded as `NetworkMovement`. The registry must
   load the private `Gameplay.go.bin`, or map Illaoi to its base hero's chain.

### Runtime support for the host and one World for all recipients (2026-11-29)

The host-side workarounds in `Host/` were replaced by Runtime features (unit checks: `bin/RuntimeTests.exe`,
built by `build_runtime.ps1 -Test`):

| Need | Runtime API |
| --- | --- |
| Component flag per entry (1 on hero entries and some spawns, 0 on users, children, effects, projectiles) | `Entity.ComponentFlag` (per entity default, `World.DefaultComponentFlag` at spawn), `Entity.SetComponentFlag(bool)` (this frame) |
| Forced re-spawn of a live entity | `ClientView.Forget(index)`, `World.Respawn(entity)` |
| Element-level resends of StateList rows (owner kit cooldowns) | `Entity.TouchElement(slot, element[, nestedSlot])`, `TouchElementGroup`, `TouchElementPath`, `TouchFrom(decodedEntry, TouchParts)` |
| Index reuse without a wire removal | `World.Discard(entity)` (clients holding that generation forget it) |
| Removal of an id the World never had | `World.RemoveId(index, generation, payload, only)` (idempotent per client), `World.QueueRemoval` (record only, never touches a live entity); `ClientView.ReorderRemovals(order)` for byte-mode order |
| Per-recipient values in one World | `Entity.SetFor / SetItemsFor / SetRawFor / ClearFor / GetFor`, `ApplyEntryFor(clientId, entry)`, `VisibleOnlyTo(...)`; `World.ClearTouches()` (per-recipient byte-mode passes); `World.HiddenChangesMarkGroups=false` (private writers never mark groups for fields the recipient cannot see) |
| Feeding a World from decoded entries | `Entity.ApplyEntry(entry, touch, asClient)`, `ListMerge.MergeStateList / MergeTables / ApplyTable` |
| Encoding | `World.EncodeEntry`, `World.EncodeEnvelope(snapshot)`, `World.WriteRemovals`, `World.Packet` |

`DATAHOST_MODE=all` (`Host/HostAll.cs`) now uses **one World** with one reliable ClientView per recipient.
Each recipient's pass starts with `World.ClearTouches()`; the first recipient that carries an entity in a frame
sets the shared value and later recipients with a different value get an override (the init user-row
permutation); the hero's `ControlledBy` is `SetFor(recipient)`; the owner-only AbilityStateSystem lists are
LocalUser fields of the entity's Owner. Offline driver: `ShadowReplay.exe --hostall --runs <runs>`
(`Host/HostAllReplay.cs`), which feeds a saved run's per-recipient recordings through HostAll as the hook does.

---

## 1. The live pipeline today

### 1.1 Connection, handshake, lobby
- Arguments: `<private game dir> <retail dir> <opening|--local-opening> <4|6> <ip> <port> [roster]`
  (`MixedArenaHost.cs:965-971`, parsed at 67-118). `run_mixed.py:80` passes the private client dir and the
  Steam root, and `--local-opening` when `--generated-opening` is set (`run_mixed.py:61`).
- Transport is a Lidgren `NetServer`, app id `"ProjectH"`, `MaximumConnections=n`, with ConnectionApproval enabled
  (`MixedArenaHost.cs:85-88`). Approval puts the connection into the seat list in arrival order (seat = join order)
  and approves with the opening's first packet as the hail (`MixedArenaHost.cs:160-165`). Any disconnect throws
  and ends the host (166-167).
- Every message is wrapped as `int32 bitCount + bytes` (`Wrap`, 138-141) and sent `ReliableOrdered`
  (`Broadcast` 142-145, per-recipient send 798).
- The opening is either the **recorded** v410 Mount Araz prefix, SHA-256 checked, using only category-2
  records, with the last packet at tick 300 (`PrivateArenaOpening.cs:11-31`), or the **generated** one
  (`GeneratedArenaOpening.cs:93-105`). The generated opening contains: welcome kind 4 with `LiveHostData`
  as entity 1 (26-49), map load (61-66), one seat message per player (51-56), empty world frames for ticks
  100-293 (`NativeTrainingFrames.World`, `native-retail/NativeTrainingFrames.cs:176-233`), and baseline
  envelopes for ticks 294-300 (67-92). The baseline re-spawns entities 0 (BLC root), 1-4 (UserGameData
  seats, or 400+seat for seats 4-5), 5 (Arena, with a 1-bit empty GameModeEvents tail at line 74),
  6 (ShardManager), 17 (LoadingConnectingPhase) and 44 (ArenaSounds).
- Once all seats are connected, the opening packets are broadcast on their recorded timestamps
  (`MixedArenaHost.cs:911-914`). Champion preloads follow, one kind-3 message per type
  (915-946, `NativeTrainingFrames.PreloadChampion` at `native-retail/NativeTrainingFrames.cs:75-87`).

### 1.2 Inputs
- Each Data message is decoded by that seat's `NativeTrainingInput.Read`
  (`native-retail/NativeTrainingInput.cs:57-122`). The layout is a 6-bit kind (=1), an int32 size, a world ack
  `ranged(-1,108000)`, hasActor and hasSamples flags, then the retail controls struct `#vNb.#Obc` (actor,
  hover, movement, aim, aim offset, aim length) and up to 25 retail input samples `#vNb.#E7b+#Xd`
  (button `InputFlags` and durations). An optional private extension carries input edges and cue receipts
  (`PrivateInputEdges`).
- Per seat (`MixedArenaHost.cs:155-197`), `WorldAck >= 294` marks the seat ready (174, 179). Input is
  accepted only if `sample.Actor == ids[seat]` (180). It goes to `room.Submit(seat, ++sequence, sample)`
  (185), and intent edges are dispatched as extra submits (189-195). Illaoi gets a ticket and an
  `InputSync` cue (182-184, 146-154).
- Acks feed readiness only. **There are no ack-based baselines.**

### 1.3 Tick loop and clocks
- Fixed 30 Hz on a `Stopwatch`, with up to 4 catch-up steps per loop iteration and `Thread.Sleep(1)`
  (`MixedArenaHost.cs:949-960`).
- `tick` starts at the opening's last tick (300) and `initialMs` comes from that packet
  (`MixedArenaHost.cs:136`, `TryReadTick` at `native-retail/NativeTrainingFrames.cs:163-174`). Each step:
  `tick++; ms = initialMs + (tick-300)*1000/30` (953). Object create times use the same formula in seconds
  (for example 494).
- Until every seat is ready, plus 30 ticks (`roundFirst`, 954), the host broadcasts empty world frames
  (956). After that it runs `Step(ms)` (955). The loop ends 90 ticks after the match finishes (909), and
  `owned.All` is asserted (962).

### 1.4 Step: model, events, frames
`Step` (`MixedArenaHost.cs:596-804`):
1. Clear the per-tick lists: swings, launched, statusReplacements, fistContacts, stopped. `nextStops`
   rolls into `stopped` (602).
2. `room.Advance(tick)` (603). `TeamArenaWorld` advances combat and raises events that the `Bind*`
   handlers turn into frame objects (below).
3. On a round change, re-bind the per-round combat objects and reset casts and life (604-616).
4. `hud.Advance(room.Match, ms)` → `ArenaHudFrame` (620, `rules/ArenaHudProjection.cs:209-243`).
5. RoundEnding flushes in-flight projectiles (622-628). Expiry removals that are due are collected (630).
6. **Project the room into `ArenaVitals[]`/`ArenaActor[]`** (631-795): position, health, recovery, shield
   sum, vision, movement speed modifiers, travel/phase flags, aim, `CommandTime`, and per-champion cast
   state (`ArenaCastState`).
7. For each recipient: `NativeTrainingFrames.BattleFrame(...)` → send (796-799).
8. Clean up natural expiries, orbs, dispels and life. Broadcast queued `VesperCue` presentations (800-803).

### 1.5 Envelope framing (per client)
`BattleFrame` (`ArenaBattleFrames.cs:7-68`) → `ArenaControlFrame` (`ArenaFrames.cs:54-88`):

```
byte 65 | uint16 payloadBits | hasWorld:1 tick:17 ms:22
removals:6 x { index:10 gen:8 hasPayload:1 [untyped table] }   (ArenaWriteCombatRemovals, max 32)
entries:10 x { length:14  entry bytes (byte-padded) }
```
- Removals (`combat/ArenaStockFrames.cs:297-384`): expiries, HUD phase destroys (`ArenaBattleFrames.cs:16`),
  and the retail opening's entities 20..43 at init when the opening was recorded (15). Each removal can carry
  an untyped payload: dispel (305-311), orb kill (314-318), natural-expiry flag (320-325), replacement
  (326-331), or projectile stop with hit target, flight seconds, wall contact/normal, pierce or trail block
  (334-383).
- Entries, in order: the per-hero entry (init: spawn; otherwise `ArenaWriteVitalsEntry`), then the init users
  and children, owner cooldowns, HUD entries, swings/statuses/areas, and projectile spawns (41-66).
- Entry layout: `StateTable` writes hasFields=1, local, group-0 slots, then per later group a dirty bit and
  its slots, then a components flag (`native-retail/NativeTrainingFrames.cs:40-61`). The hero component tail is
  `ChampionTransform` (146-152), which is exactly the `NetworkMovement` payload: los=1, hasPos=1, X and Y as
  float32.

**Local vs others.** All entries are the same for every recipient, except:
- **Init frame.** The hero spawn's user slot `row.Slots[1064215840] = LocalSlot(seat, recipient)`
  (`ArenaBattleFrames.cs:30`, `LocalSlot` 84-87). User rows are permuted so each connection's local user is 0
  (44-56). Children with the owner's `AbilityStateSystem` initializer go only to the owner (57).
- **Owner cooldown deltas** go only to the owner (59, `MixedArenaHost.cs:805-902`).
- **Ashka** is the only hero sent with `Local=1` (owner state, `ArenaBattleFrames.cs:21-22`).

### 1.6 Reliability and baselines
Every envelope is ReliableOrdered. Each entry carries the fields the writer chooses to send (present bits).
Health, Energy and the transform are re-sent every tick (`combat/ArenaStockFrames.cs:95-98, 144`). A
client's baseline is simply "everything sent before" in order, so **the World's per-client baseline can
advance at send time**. No ack tracking is needed.

### 1.7 HUD and owner data
- `ArenaHudProjection(5,1,17,1,n/2,67,roster)` (`MixedArenaHost.cs:267-269`) sets arena index 5, bootstrap phase
  17 and fog map object 67. It produces pre-encoded entries for phase objects with alternating ids
  (PhaseA/PhaseB, generation serial) and the fog (`rules/ArenaHudProjection.cs:80-94, 209-243`).
- Owner kit: `ArenaOwnerKits.Initializer` writes the local `AbilityStateSystem` child (300+3*seat) with nested
  AbilityGroups, Abilities (Bakko: 50 rows) and AbilitySlots (`bootstrap/ArenaOwnerKits.cs:383-421`, table
  writer 345-381). `Cooldowns` writes deltas (`MixedArenaHost.cs:805-902`).

### 1.8 Round and match flow
`ArenaMatch` holds the phases Elevator → Picking → PreRound → Fighting → SuddenDeath → RoundEnding →
PostRound → Finished, with 90-second rounds and first to 3 wins (`rules/ArenaMatch.cs:6-28, 81-126`).
`TeamArenaWorld` owns it (`room.Match`). The HUD projects it (§1.7). Combat bindings are rebuilt per round
(`MixedArenaHost.cs:604-616`).

### 1.9 Where the hand-built model is produced
| Model | Defined | Produced |
| --- | --- | --- |
| `ArenaActor` (entity, gen, wire, team, position, rites) | `ArenaFrames.cs:10-15` | `MixedArenaHost.cs:111-115`, position each tick 632 |
| `ArenaVitals` / `ArenaCastState` | `combat/ArenaStockFrames.cs:12-38` | `MixedArenaHost.cs:116`, 458-467 (War Axe), 631-795 (all champions) |
| `ArenaSwing` and subclasses (GroundArea, DeadRootLine, Rune, BakkoStatus, ThornStatus, MeleeSwing, Portal, Mirror, WarShout) | `combat/ArenaStockFrames.cs:39-59,147-153`, `combat/ArenaBakkoFrames.cs:8,44,89`, `combat/ArenaThornFrames.cs:9,34`, `combat/ArenaShoutFrames.cs:7` | the `Bind*` handlers in `StartRoom` (`MixedArenaHost.cs:198-451`), `OnCast` 452-473, `SetThornStatus` 581-595, the `TeamArena*.cs` partials (`BindBolts`, `BindRune`, `BindChill` and others) |
| `ArenaProjectile` / `ArenaProjectileStop` | `combat/ArenaStockFrames.cs:60-84` | `BindBloodAxe` 489-505, `BindAshka` 530-552, `BindThorn` 554-580, `BindBolts` (TeamArena partials) |
| Removals, expiries, replacements, dispels | `combat/ArenaStockFrames.cs:296-384` | `ExpireAfter` 474-482, `Step` 621-630, handlers |
| Entity ids for effects | — | `NextEffect` 483-488 |
| Writers | `ArenaBattleFrames.cs:7-68`, `combat/ArenaStockFrames.cs:90-295`, `bootstrap/ArenaStockChildren.cs:16-38`, `GeneratedArenaOpening.cs`, `rules/ArenaHudProjection.cs`, `bootstrap/ArenaOwnerKits.cs` | |

---

## 2. The seam

**Cut at the per-recipient envelope.** Replace `MixedArenaHost.cs:797`
(`NativeTrainingFrames.BattleFrame(...)`) with an envelope source:

```csharp
// MixedArenaHost.cs, the only edits (2 lines plus one partial declaration):
partial void DataEnvelope(int recipient, bool init, ref byte[] data);   // declaration
...
var data = NativeTrainingFrames.BattleFrame(...);                        // unchanged
DataEnvelope(i, init, ref data);                                         // new: shadow or replace
net.SendMessage(Wrap(data, data.Length*8), peers[i], ...);
```
`partial void` costs nothing when no implementation is compiled. The normal `build_mixed_host.ps1` build is
unchanged. A new `dataserver/build_data_host.ps1` compiles the same source list plus
`dataserver/Host/*.cs` and the Net/Runtime/Components sources into a **new output directory**, as the
HANDOFF requires. The implementation is `partial class MixedArenaHost` in `dataserver/Host/DataHostHook.cs`.
It has access to the private state (`heroes`, `vitals`, `swings`, `launched`, `stopped`, `ids`, `types`,
`teams`, `tick`, `room`).

Everything before the cut stays: Lidgren, approval and seats, opening replay, preloads, `NativeTrainingInput`,
`room.Submit`, `TeamArenaWorld`, `ArenaMatch`, HUD and cues. Only bytes leave through the seam.

### What the World must reproduce that the old writers do implicitly
1. **Index and generation allocation.** The World must not allocate freely. It must use the host's map:
   - 0, 1-4 (or 400+seat), 5, 6, 17, 44: opening entities (`GeneratedArenaOpening.cs:77-90`). With the
     recorded opening, retail entities 20..43 exist until the init frame removes them
     (`ArenaBattleFrames.cs:15`).
   - Heroes: 200, 210, 212, 214, 216, 218, generation 1 (`MixedArenaHost.cs:111-112`).
   - Hero children: 300+3*seat+{0,1,2} = AbilityStateSystem / ArenaItemSystem / BattleriteStateSystem
     (`bootstrap/ArenaStockChildren.cs:6-9`; wires 4628/7042/8222 are hard-coded at 22/25/28).
   - HUD phase and fog objects with their own generation serials (`rules/ArenaHudProjection.cs`).
   - Effects and projectiles: ring 500..879, generation `1+(serial/380)%255`, skipping the live rune's index
     (`MixedArenaHost.cs:483-488`). **Stage b shares this allocator.** The World registers an "allocator"
     delegate that calls `NextEffect()`, so legacy swings and World entities never collide.
   - Map objects (rune spawner `MapObjectId`, fog object 67) are client-side map data, not entities.
2. **Pre-existing entities.** World-side records for 0/1-6/17/44 and the users are needed so that later
   updates diff correctly. Seed them by decoding the opening packets with the codec (they decode 100%,
   §0). The World never re-sends them.
3. **Per-recipient projection.** The user slot on hero spawns and the user-row permutation at init
   (`ArenaBattleFrames.cs:30, 44-56`). Owner-only children and cooldowns (`Entity.Owner`, `VisibleTo` in
   `Runtime/Entity.cs:22-24`). `Local=1` only for the owner's AbilityStateSystem (and Ashka's vitals).
4. **Component tails.**
   - Hero: `NetworkMovement{los=1,hasPos=1,pos}` on every hero entry, every tick.
   - Arena: a 1-bit empty GameModeEvents.
   - HUD and init entities: components flag set, empty payload.
   - Illaoi: raw (bug 3).
5. **"Always present" fields.** The old writers send Health, Energy, the transform, and whichever cast fields
   are set, every tick, even when unchanged (`combat/ArenaStockFrames.cs:95-145`). A delta World omits
   unchanged fields. That is semantically equivalent for a reliable-ordered client, but not byte-equal.
   Shadow mode therefore runs in two modes (below).
6. **Removal payloads.** Untyped tables with the exact hashes and order of
   `combat/ArenaStockFrames.cs:297-384`. Projectile stop payloads go into the following tick when spawn and
   stop fall in the same tick (`nextStops`, `MixedArenaHost.cs:502, 551`). At most 32 removals per envelope
   (`combat/ArenaStockFrames.cs:300`).
7. **Wire order and the type-id remap** (bug 1). The snapshot writer must be sized past 512 bits (bug 2).
8. **Clock.** `World.Frame` = host `tick`. The envelope header uses the host's `ms` (953). ServerCreateTime
   values use `(initialMs+(tick-300)*1000/30)/1000`.
9. **HUD fields.** Owner kit initializer and cooldown deltas: start by passing the legacy bytes through
   (`ArenaHudEntry`). Later, model the AbilityStateSystem as a World entity with nested StateList tables.
   The codec already decodes it fully: 50 Bakko ability rows, 4 groups, 17 slots.

---

## 3. Staged plan

Common test assets:
- Drill: `run_mixed.py 4 --host <new dir>\MixedArenaHost.exe --short-flash-freeze --owner-probe --headless-guests --generated-opening --roster Alysia+Snowstorm+ArcticCloak+CrystallineLattice+FigureSkating,Alysia,Bakko,Freya`.
- Verifiers: `verify_flash_freeze.py <run> <readers> <json>` (HANDOFF.md:66-74), `verify_mixed.py`,
  `verify_owner_kits.ps1`, `verify_generated_opening.py`.
- Codec gate on the new run: `dataserver/bin/PrivateRoundTrip.exe --runs <run> --out <json>`.

### Stage a — shadow (old host sends; the World mirrors and compares)
- **a0 offline codec gate: done** (§0).
- **a1 offline, replay-fed World.** Add `dataserver/Host/ShadowReplay.cs`. For each client recording:
  apply removals, spawns and present fields to a `Runtime.World` (Spawn/Destroy/Set/SetItems,
  `SetComponentPayload`). Use `Touch()` for every slot that was present (byte mode). Then
  `World.BuildSnapshot(client)`, re-frame, and compare bits with the recorded envelope. This proves the World's
  baseline, group-dirty and audience logic against all 318k envelopes without the game. Gate: 100% on the
  same 60 runs. Report: `outputs/Data host - shadow replay.json`. Depends on `Runtime/World` and
  `BuildSnapshot` being finished.
- **a2 live shadow.** Add `dataserver/Host/DataHostHook.cs`, `Host/HostMirror.cs` and
  `dataserver/build_data_host.ps1`, plus the 2-line hook in `MixedArenaHost.cs` (§2). Each tick, the
  mirror builds World state from **host state**, not from the bytes:
  - heroes from `heroes[]`/`vitals[]`, using the slot rules copied from `ArenaWriteVitalsEntry`;
  - projectiles from `launched`/`stopped`;
  - other `swings` passed through as legacy blobs at first.
  It then builds each recipient's envelope and compares it with `data`:
  - (i) byte mode, where the mirror `Touch()`es exactly the slots the old writer sends;
  - (ii) semantic mode, where both envelopes are applied to a per-client `ReplayWorld`-style state and the
    resulting client states are compared.
  Mismatches go to `shadow.ndjson` next to `host.txt`, with the earliest tick, entity and slot. The hook
  never changes `data`. Exceptions are caught and logged.
  Test: the drill, then `verify_flash_freeze.py` (gameplay unaffected) and a zero-mismatch `shadow.ndjson`.
  Then a full 2v2 (`run_mixed.py 4 --headless-guests --generated-opening --roster …`) to cover rounds,
  deaths and sudden death.
  Risks:
  - startup cost, about 3 s of retail data load (do it before `net.Start()`);
  - per-tick CPU (reflection-based serializer: about 6 entries × 4 recipients × 30 Hz is fine);
  - **assembly identity**: the host references `MergedShared.dll` copied from `D:\Illaoi Arena\private\server`,
    while the codec's `RetailBoot` resolves from the Steam Managed folder, so make sure only one copy loads;
  - `Console.Out` redirection by retail code (keep a private stdout handle, as RoundTripTest does).

### Stage b — the World produces the hero and projectile entries
Files: `Host/EnvelopeComposer.cs`, `Host/HeroMirror.cs`, `Host/ProjectileMirror.cs`, plus a mode switch
`DATAHOST_MODE=shadow|heroes|heroes+projectiles` read from an environment variable (this leaves argument
parsing alone).
- `EnvelopeComposer` writes the header and the merged removal list (legacy expiries plus World removals with
  untyped payloads via `Runtime/RetailBridge.WriteUntypedValue`). It writes the entry count, then legacy
  entries (users, children, owner kit, HUD, swings) followed by World entries.
- To get World entries, call `BattleFrame` with the World-owned objects removed: pass empty `launched`/`stopped`
  for projectiles. Heroes need an "omit hero entries" path. Without editing the writer, that means
  re-composing: decode the legacy envelope (100% reliable, §0), drop entries and removals for World-owned
  indices, and splice in World entries. Decode-and-splice is the lowest-risk first cut and needs no writer edits.
- Heroes: World `Entity` per seat at 200/210/…; the Health, Energy, Shield, cast, flag and speed slots from
  §1.4 step 6; NetworkMovement tail.
- Projectiles: spawn fields Range, StartPosition, Direction, OriginalOwner, Team, ServerCreateTime, Owner,
  AbilityType, Targets/TargetsChilled, RageOnCast (`combat/ArenaStockFrames.cs:279-292`). Stop payloads as at
  334-383. Ids come from the shared `NextEffect` allocator.
- Keep byte mode (Touch the same slots) for the first live run. Only then try pure delta.
- Tests:
  - `--projectile-probe` → `verify_projectiles.py`; `--short-frost-bolt` → `verify_frost_bolt.py`;
    `--short-ice-lance` → `verify_ice_lance.py`; `--short-fireball` → `verify_fireball.py`;
    `--short-barrage` → `verify_barrage.py`;
  - `verify_ko_vitals.py` (death vitals), `verify_mixed.py`, `verify_owner_kits.ps1`, the Flash Freeze drill
    and verifier, and one full 2v2;
  - `PrivateRoundTrip` on every run, plus an a2 semantic compare against an old-host run of the same script.
- Risks:
  - bug 1: type-id remap for `AbilityType` (Flash Freeze, Crescent Strike, Root Claw Extended and others are
    above the custom range);
  - bug 2: writer capacity;
  - same-tick spawn and stop;
  - generation wrap at 255;
  - RoundEnding projectile flush (622-628);
  - Illaoi tail (bug 3);
  - the private client's VesperCue and Illaoi presentation assume hero entity 200 for seat 0
    (`MixedArenaHost.cs:101`).

### Stage c — components drive gameplay
- Files: `Host/ComponentBridge.cs`, which binds `Components/Projectile` and `Cast/AbilitySystem` to
  `TeamArenaWorld`.
- Start with one projectile family, for example Blood Axe or Frost Bolt. The Projectile component owns
  flight and collision and emits hit events. `TeamArenaWorld` keeps damage, statuses and rites through a
  narrow "apply hit (owner, target, ability)" call.
- Then move the cast state. `AbilitySystem` produces the `CastingAbility*`/`AbilityCastCount` fields directly,
  replacing `vitals.Cast` assembly (631-795) and `OwnerAbilities` (805-902). Inputs go from
  `NativeTrainingInput` per seat to `AbilitySystem.Submit` instead of `room.Submit` (185).
- Tests: the projectile replay gate in `Components/` (against v410 releases), `run_team_room.ps1 -FlashFreeze`
  style retail comparisons, and the native drills above.
- Risks: collision and wall differences against `TeamArenaWorld`'s map, status and rite interactions that
  live in `TeamArena*.cs`, and chain/recast timing.

### Tonight
1. Fix bugs 1 and 2 in Net, or have the hook apply the prototype's `HostOrder` and a sized pad buffer.
2. Build a2 into a new directory and run the drill plus one full 2v2 in shadow mode. Players see the old
   bytes, so the risk is zero.
3. If a2 is clean in byte mode, flip `DATAHOST_MODE=heroes` for the drill (decode-and-splice). Check
   `verify_flash_freeze.py`, then play a native match. Leave projectiles for the next session unless heroes
   pass without findings.
