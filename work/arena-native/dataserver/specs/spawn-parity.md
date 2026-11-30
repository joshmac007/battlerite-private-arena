# Spawn parity: why native clients reject sim objects, and the fix

2026-11-29. Offline diagnosis of live run `D:\Vesper Private Training\verification\arena-native\mixed-test\4-mixed-bcca2df4`
(DATAHOST_MODE=sim, Ashka+Freya vs Lucie+Thorn). The earlier sim run `4-mixed-c37e4ab7` shows the same failures. No game was launched.
Checker: `bin/SpawnParity.exe` (source `Parity/SpawnParity.cs`, build `build_parity.ps1`). Report: `outputs/Data host - spawn parity.json`.

## Symptom (client logs)

Per client: 46 to 59 `GameObject.Spawn exception on type <script>! NullReferenceException`, about 580 `DeserializeGameState IndexOutOfRangeException`,
and about 280 `StateTable { Id: 0 Gen: 0 Type: {None}} is not an active StateTable`. The script names are Projectile, Melee, Fireball, TravelBuff,
Channeling, Dash, EvilClutch, BurrowAlternate, MoltenFist, Spring and EntanglingRootsProjectile. The log names the registered script class that ran,
not the object type.

```
GameObject.Spawn exception on type Projectile! System.NullReferenceException
  at #pcc.#qcc.Get (Int32)                       <- constants accessor: its game reference is null
  at #pcc.#qcc.Get[EffectAsset] (Int32)
  at #pcc.#Edc.PlayEffect (Int32, Boolean, Nullable`1)
  at #f.#5b.Spawn (GameClient, #Edc&)
  at Gameplay.GameClient.#URb (GameObjectId, GameObjectTypeId)
DeserializeGameState System.IndexOutOfRangeException  at Gameplay.GameClient.#BRb ()
```

Each spawn exception comes right after `Tried to access an Owner/Target on an Object that doesn't have an Owner. GameObjectId: { Id: N Gen: 1}`.
In client-1, N runs 945, 946, 947, ... 1023. The first failure is at index 945.

## Root cause: sim entity indices run into the client-local id range (field contents are fine)

The client splits the 10-bit entity index space. `#vNb.#b` ctor (private client `MergedUnity.dll`):
`#m = 895` (first client-local index), `#n = 128` (local slots), `#o = 1023`. Four per-index arrays are `bool[1023]`.

- `#vNb.#b::#u1b(id)` returns `id.Index >= 895`. For such ids, `GameClient.#5Tb(id)` ("is active") also requires the client's own local
  `IdCollection.IsValid(index, gen)`.
- **895..944**: the client already holds its own local objects there (camera, settings, fog: the log shows 895 and 901). A server spawn finds
  `#5Tb == true`, so `DeserializeGameObject` takes the "update existing" path. It writes the sim's fields into the client's local object, creates
  nothing, and runs no spawn script. Silent corruption.
- **945..1022**: the object is created through `#Mdc.Create`, but `#URb` builds its `#Edc` with `#5Tb(id) == false`, because the local IdCollection
  does not hold the id. The ctor then leaves the constants accessor `#qcc`, the StateTable `#of` and the modification writer `#Jcc` default.
  The spawn script's first constant read (EffectAsset lookup in `PlayEffect`, `Melee` `#Bt.Spawn`) dereferences the null game, which is the NRE.
  The StateTable/Owner/Target errors come from the same empty handle.
- **1023**: `GameClient.#BRb` (called at the end of every `#qGb`) indexes `bool[1023]` with `Index`, so it throws `IndexOutOfRange` on every
  envelope after index 1023 is spawned. In the recording, `StormMace @1023/1` is spawned at tick 5907 and the host ends at about 6488:
  581 envelopes, against the 582 / 582 / 573 / 582 exceptions logged. That pass also aborts the client's stale-object sweep.

Why the sim reaches these indices: `Host/HostSim.cs` sets `Sim.World.FirstDynamicIndex = RingFirst (500)` and documents the ring as 500..879
(`RingEnd = 880`). But `Runtime/World.AllocateIndex` has no upper bound. It allocates round-robin over `[FirstDynamicIndex, MaxEntities=1024)`
and reuses freed slots only after the cursor wraps at 1023. Every match therefore sweeps 500 → 1023 before it reuses anything. In the recording,
spawns 500..879 are fine. Index 880 is first used at tick 5227, 895 at 5307 and 945 at 5571. All 136 failing ids are ≥ 880, and every spawn
script failure is ≥ 945.

Evidence that retail never does this: across 99 retail replays (v410 + v409, 383,982 spawn entries), the **maximum spawn index is 894**
(`Parity/retail-spawn-profile.tsv` header). The legacy host's `NextEffect` ring is 500..879 (`MixedArenaHost.cs:483-488`), which is why the
legacy and all-mode runs never hit this.

### Things ruled out (field by field, sim vs retail spawns of the same type)

- **AbilityType / GameObjectTypeId encoding.** For every type id value the sim sent, `NetworkSchema.SerializerTypeIndex(id) == TypeIndexOf(id)`
  in the private client's order (check `TYPEID_WIRE`: 0 findings in the live recording and in the headless run). The value on the wire is the
  type index the client expects. The note in `specs/movement.md` ("wire type index, not type id") describes how `replay_world.py` represents
  the value, not a sim bug. `PutType` → `Entity.SetTypeId` → `GameValueSerializer` already does the id → index mapping.
- **Owner / Target / OriginalOwner** always name live hero entities (200/210/212/214): `DANGLING_REF` = 0.
- **Value classes** (id set, type set, non-zero floats and vectors) match retail on every field the sim sends: `VALUE_CLASS` = 0.
- **Asset preload.** `SimPreload` (1,901 kit types, run `bcca2df4`) changed nothing compared with `c37e4ab7` (no preload): the same 46 failures
  in client-1. The NRE is not a missing asset, so the preload is not needed for this. It cost nothing to keep it.
- **Below index 880, all spawn entries decode and spawn cleanly**, including the same types that fail higher up (Fireball, TravelBuff,
  EvilClutch, BurrowAlternate and others).

## Fix spec (primary: required)

1. `Runtime/World.cs` (Runtime stream owner): add an exclusive allocation end.
   ```csharp
   public int FirstDynamicIndex=0;
   public int DynamicIndexEnd=MaxEntities;               // exclusive end of AllocateIndex (live host: HostSim.RingEnd)
   ...
   int AllocateIndex()
   {
       int end=Math.Min(DynamicIndexEnd,MaxEntities),span=end-FirstDynamicIndex;
       for(int n=0;n<span;n++){
           int i=FirstDynamicIndex+(cursor+n)%span;
           if(slots[i]!=null || RemovalPending(i))continue;
           cursor=(i-FirstDynamicIndex+1)%span;
           return i;
       }
       throw new InvalidOperationException("No free entity index");
   }
   ```
   The default is unchanged (`MaxEntities`), so nothing else changes. Generations already advance per index (`lastGeneration`).
2. `Host/HostSim.cs` ctor (Host owner), next to `Sim.World.FirstDynamicIndex=RingFirst;`:
   `Sim.World.DynamicIndexEnd=RingEnd;` (880).
   This keeps the sim inside the ring the host already reserves. `FilterLegacy` drops the legacy room's own entries and removals in 500..879,
   so they cannot collide.
3. Optional hardening (Host): in `HostSim.Splice`, refuse or log any sim entry with index ≥ 895. Also consider a generic guard in World:
   `Spawn(schema, index, ...)` throws for an explicit index ≥ `DynamicIndexEnd` when the caller passes one, except for re-homed heroes.
   Capacity: 380 slots. The headless 2v2 with the patch allocates all 572 spawns without `No free entity index`, because objects
   die within seconds and `ResetRound` clears them.

Verification without the game: `bin/SpawnParity.exe` must report `crash-class findings: 0`. It also fails with `HOST_RING_NOT_BOUNDED` until
`Host/HostSim.cs` contains `World.DynamicIndexEnd = RingEnd`.

## Secondary field-parity gaps (not the rejection cause; visuals)

These spawns are created correctly when their index is below 880. The fields default on the client, so models, directions or heights are off.
Each field below is set on 95-100% of retail spawns of the type and never by the sim (`MISSING_FIELD`). File: `Sim/MatchSim.cs`.

| Type(s) | Field | Retail | Where / value source |
| --- | --- | --- | --- |
| ThunderClap, Spring, SearingDisplacement, SearingFireTravelSpell, RootNetworkSelfBuff (Dash/TravelBuff objects) | `Direction` | 234/234, 449/449, 426/426, 4/4, 7/7 | `Spawn`, displacement branch (line ~560): add `Put(o.Net,"Direction",d.Direction)` (the `Displacement` motion direction; `Put` is a no-op for types without the field). Matches `specs/movement.md` TravelBuff wire. |
| RootNetworkAllyBuff | `Direction`, `TargetPosition` | 2/2 | Spawned through the buff path (`HandleList` Spawned), not the displacement branch. Route it like RootNetworkSelfBuff, or Put both from the ally's displacement. |
| Panic (and DeadRoots) | `Direction` | 972/972, 69/69 | `HandleList` Spawned: for buff types that declare `Direction`, put the flee/aim direction. The likely source is `normalize(target.Position - owner.Position)` for Panic and the owner aim for DeadRoots. Check this against v410 values before relying on it. |
| FlyingStun | `FlyDuration`, `FlyHeight` | 285/285 | `HandleList` Spawned: copy the same-named constants. Source: the applier's `EffectiveType` (`b.Applier`), falling back to the buff type's constants. |
| BurrowAlternate | `DescentDuration` | 290/290 | Same rule: the same-named constant of the buff or its applier. |
| RootClawKnockback | `LerpFactor` | 164/166 | `InstallKnockback`: Put from the knockback type's / source object's `LerpFactor` constant. |
| FireWall | `Position01`, `Position02` | 137/137 | Wall endpoints. Kit-owned (Ashka FireWallLine rule is open per README). Endpoints = centre ± perpendicular(aim) × half length. |
| HealingPotion | `LifeTime` | 1437/1437 | Sent only when non-default. A zero-distance throw yields `LifeTime` = default, so the World omits it. Retail always sends it; `Touch` the field on spawn. |

The legacy host (all-mode run `4-mixed-4dc71928`) has its own gaps under the same checker: WarAxe/WarAxeSecond without `ServerCreateTime`
(44) and BloodAxe `RageOnCast` = 0 (2). These were harmless live, which supports treating field-parity gaps as non-fatal.

`BarrierSingleTarget` and `BarbedHuskSingleTarget` never spawn in the retail replays (UNPROFILED). Retail probably never networks them, so
check whether the sim should send them at all.

## Checker: `bin/SpawnParity.exe`

- Retail profile: `Parity/retail-spawn-profile.tsv`, built from all installed ClientReplays (v410 data) plus `Old\409\ClientReplays` (v409
  data) in about 40 s with `--rebuild-profile`. For each type it holds the spawn count, max index, and per field the presence count and value
  classes.
- Default mode runs MatchSim headless and mirrors the live host: private client schema (`D:\Illaoi Arena\private\client`), heroes re-homed to
  200/210/212/214, `FirstDynamicIndex=500`, the `DATAHOST_SIM_SCRIPT` driver (walk to the nearest enemy, press slots in turn), 1800-tick rounds
  with `HostSim.ResetRound`, and 6000 ticks. It decodes every spawn entry of each `World.BuildSnapshot` and checks it. When the Runtime has
  `World.DynamicIndexEnd`, the harness sets it to the ring end.
- `--replay <clientreplay>` checks a recorded run (any mode) against the same rules.
- `--fields-warn` gates only the crash class.

### Results before the fix

| Source | Spawns | Failing | Crash class | Field parity |
| --- | --- | --- | --- | --- |
| Live recording `4-mixed-bcca2df4/client-1` | 512 | 171 | 136 (121 INDEX_CLIENT_LOCAL, 15 INDEX_OUTSIDE_RING) | 55 MISSING_FIELD |
| MatchSim headless 2v2 (current bin) | 572 | 185 | 137 (121 + 15 + HOST_RING_NOT_BOUNDED) | 78 MISSING_FIELD |
| MatchSim headless with the Runtime patch above (scratch build) | 572 | 0 (`--fields-warn`) | **0** | 78 (unchanged) |
| Legacy all-mode recording `4-mixed-4dc71928` | 102 | 46 | 0 | 44 MISSING_FIELD + 2 VALUE_CLASS |

The headless run reproduces the live pattern: the first out-of-ring spawn is at tick 4105, index 895 is reached at tick 4201, and there are
136 index failures, the same count as live. With the bounded allocator the same 572 spawns occur (identical gameplay and gap counters) and no
crash-class finding remains.

Commands:
```
powershell -NoProfile -ExecutionPolicy Bypass -File build_parity.ps1
bin\SpawnParity.exe --out "outputs\Data host - spawn parity.json"            # headless 2v2
bin\SpawnParity.exe --fields-warn                                             # gate: crash class only
bin\SpawnParity.exe --replay "<run>\client-1\Battlerite\ClientReplays\<file>.clientreplay"
bin\SpawnParity.exe --rebuild-profile --profile-only                          # refresh the retail profile
```
