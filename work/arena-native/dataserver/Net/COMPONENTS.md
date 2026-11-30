# Entity entry component section ("tail")

Gameplay v410, Steam build 25058153. Code: `Net/Components.cs`. Gate: `bin/RoundTripTest.exe`, report
`outputs/Data host - wire round trip.json` (`componentSection`, `heroPositionCheck`).

## Where it sits

```
entity entry = header | hasFields:1 [local:1 state-table groups] | hasComponents:1 | component section
```

`GameClient.DeserializeGameObject` reads `hasComponents`. When it is set, `GameClient.#TRb` calls every
registered script `Deserialize(GameClient, #Edc&, NetBufferIn&)` for the object's type, in the order of
`GameDataInner.GetSortedScriptTypes(typeId)`. The functions are found with `GameFunction<T>.#iic(type, sortedTypes)`.
The section is just those calls one after another. It has no length prefix and no per-component flags.
`ComponentRegistry` builds the same chain with the retail data layer: it runs `DataIO.Load` and
`GameDataInner.SetData`, then filters `GetSortedScriptTypes` to the 38 script classes that carry
`GameObjectTypeIdAttribute` and have a `Deserialize` method.

In the v410 replays every entry has `hasComponents=1`. 38 scripts have `Deserialize`, but only the ones below read
any bits. The others (`Living`, `AbilitySystem`, `Aiming`, `Destructible`, `Throw`, `SingleTarget`, `RiteObject`,
`AbilityStateSystem` and the 2-instruction stubs) never touch the reader, so they add nothing to the wire.
Velocity, From/ToPosition, From/ToTime, ErrorCorrection and the LoS modifications are **derived on the client** from
the fields below. They are not transmitted.

Common chains (full list in the report under `componentSection.chains`):

| chain | example types |
|---|---|
| NetworkMovement > Living > AbilitySystem > Aiming | all heroes (Character), 53 types |
| NetworkMovement > Living > Destructible | MirrorImage, ThePrestige, MindgameIllusion2 |
| NetworkMovement > Living > Destructible > Aiming | ArenaWalkingDummy |
| Living > AbilitySystem > Aiming > Destructible > Movement | WTCMinion* |
| Arena / DeathRecapComponent / EggBrawlMode / EasterEventArena | game-mode objects |

## Layouts (from the retail IL)

All floats are raw 32-bit IEEE values (`NetBufferIn.ReadFloat` / writer `Write(float)`) with **no byte alignment**.
Type indices are `ranged(-1, #8Nb)`, where `#8Nb` is 11825 in v410 (the same as `NumTypes`). Index `i` means
`NetworkSchema.ByWire(i+1)`.

### NetworkMovement (`#f.#cf`, type 306461617): characters
```
IsInLineOfSight:1  HasPosition:1  [ Position.X:float32  Position.Y:float32 ]     (2 or 66 bits)
```
- `IsInLineOfSight` is copied into the state. If it is false and no position is sent, the client applies
  `LoSServerModification1..3` (IsImmaterial, IsModelInvisible, IsHudInvisible). If it is true, it removes them.
- `HasPosition=0` means fog of war: the client sets `SkipInterpolation` and keeps the old position.
- When a position is sent, the client stores it in `Position` (sync type Code, so it is **not** in the state table)
  and sets `LastTimeGotSynced`. Its own prediction then derives `Velocity`, `FromPosition`/`ToPosition`,
  `FromTime`/`ToTime` and `ErrorCorrection`.
- The client's own `Serialize` (`#af::Serialize`, client to server) is a different message and does not apply here.

### NetworkMovementLightweight (`#f.#ZK`, 211763491)
```
HasPosition:1  [ X:float32  Y:float32 ]
```
The position is applied only when it differs from the current one by more than a data threshold.

### Movement (`#f.#vQ::#uQ`, 1922345830)
```
HasPosition:1  [ Position: #vNb.#e6b::#uQ(reader, 2) = ranged Vector2, min (-250,-250), max (250,250), precision 2 ]
```
Read and written by calling the retail `#e6b::#uQ` / `#e6b::#f5b` directly.

### Arena, DeathRecapComponent, EggBrawlMode, EasterEventArena (`#f.#yz`, `#f.#TN`, `#f.#7U`, `#f.#RE`)
```
Present:1  [ { More:1 = 1, X:float32, Y:float32, TypeIndex:ranged(-1,#8Nb) } ...  More:1 = 0 ]
```
Each record is a `#vNb.#Z7b` and is passed to `#vNb.#b::#vz(list, typeId, x, y)`. In the v410 replays these are
world positions tagged with an ability type, for example `AstralBeamAbility` path points (1,042 events in
one replay), `GrandConjurationAbility`, `OtherSideBuff`.

### PreMatchLobbyPlayer (`#f.#aT`, 65123262)
```
TypeIndex1:ranged(-1,#8Nb)  TypeIndex2:ranged(-1,#8Nb)
```

## API

- `EntityEntry.Components` (`List<ComponentPayload>`, in chain order, only components that carry bits),
  `EntityEntry.Component<T>()`, `EntityEntry.NetworkMovement`, `EntityEntry.TryGetComponentPosition(out Vector2)`.
  `Tail`/`TailBits` still hold the raw bits.
- Payload types: `NetworkMovementPayload`, `LightweightMovementPayload`, `MovementPayload`, `GameModeEventsPayload`
  (with `GameModeEvent`), `PreMatchLobbyPlayerPayload`, and `RawComponentPayload` (undecodable or leftover bits,
  with a `Reason`).
- `EntityCodec.Encode` writes `Components` when it is set, otherwise the raw `Tail`. `EntityCodec.EncodeRawTail`
  forces the raw tail. `EntityCodec.DecodeComponents=false` skips decoding. `EntityCodec.ComponentCodec` is
  created lazily: the first decode of a non-empty tail loads the registry, which takes about 3 s once per process.
- `ComponentRegistry.For(schema)`: `Chain(typeId)`, `Deserializers`, `TypeIndexMax`.
- `ComponentCodec.CreateDefault(schema)` gives the payloads for an entry built by the host. Set `HasComponents=true`,
  then fill in for example `NetworkMovementPayload{IsInLineOfSight=true, HasPosition=true, Position=...}`.
- `ReplayWorld` / `EntityState`: `Components` (the last ones decoded), `Movement` (`MovementState`: last synced
  `Position`, `IsInLineOfSight`, `LastSnapshotHadPosition`, `SyncTick`/`SyncMs`, the previous sync, and
  `Velocity` as a finite difference between the last two syncs), and `Position` (the movement position, else the
  state-table `Position`).

## Verification (v410, 6 replays)

- All 246,947 non-empty component sections are decoded with no raw remainder. 241,950 are NetworkMovement
  (211,207 of them carry a position) and 4,997 are Arena. Each is **re-encoded from the decoded values**, and all
  460,883 entries remain bit-identical.
- Hero positions agree exactly with all 211,120 character samples in `outputs/Data host - v410 projectile tracks.jsonl`
  (`specs/tools/ProjectileTrace.cs` read the same bits as "flag, flag, hasPosition, x, y"). For 78,616 samples the
  entity is still live, and the position matches exactly. For the other 132,504 the entity had already been removed
  (the older tool kept carrying the last state forward). Each of those equals the final decoded position at removal.
- `Movement`, `NetworkMovementLightweight`, `PreMatchLobbyPlayer`, `DeathRecapComponent`, `EggBrawlMode` and
  `EasterEventArena` do not occur in the v410 replays. They are implemented from the IL but **not exercised** by the gate.

## Private clients (2026-11-29)

- **Type indices.** `NetworkSchema.Load` mirrors the loader of the client that reads the file. Retail
  `NetworkStructureData.Builder` sorts rows by id; the private client patches the comparator
  (`TrainingWireProfile.CompareGameTypes`) to put the custom ids 1937802501..1937802531 last, as the private host
  does (`ArenaWireTypes`). With the default `TypeOrdering.Auto`, a file that contains custom ids is rebuilt into a
  `NetworkStructureData` in that order, so spawn wires, nested table indices, `GameObjectTypeId` values and component
  `TypeIndex` fields all use the private numbering. `NetworkSchemaOptions.Ordering` forces either order.
- **Gameplay data.** `ComponentRegistry` loads `NetworkSchema.GameplayDataDir` (the folder of the `Gameplay.go.bin`
  passed to `Load`, else the retail data folder). A private client folder carries Illaoi (1937802518), whose chain
  is `NetworkMovement > Living > AbilitySystem > Aiming` like every hero.
- **Encoder capacity.** `EntityCodec.Encode` has no size cap; it re-encodes into a larger buffer when the retail
  writer gets close to full (the writer silently drops writes that do not fit).
- Gates: `RoundTripTest` also encodes every entry with no `padFill` (pad bytes 0x00 and 0xFF) and requires a match
  outside the pad bits (`noPadFill` in the report). `Host/PrivateRoundTrip.exe` runs without workarounds and reports
  `wireIndexAgreement`, `typeIdValues` and `illaoi`.
