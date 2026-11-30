# Reusing the retail client's managed code in the private server

Date 2026-11-29, Steam build 25058153, gameplay version 410. Every claim marked PROVEN has a probe in
`specs/probes/` (binaries in `dataserver/bin/`, captured output in `specs/probes/*.out`). Claims marked STATIC come
from Cecil call-graph analysis only and were not executed. Probe commands: compile with the Roslyn `csc.exe`
from README, referencing `MergedShared.dll` and `MergedUnity.dll` (the probes install an `AssemblyResolve` handler).

## Headline

1. **The whole `Gameplay.*` / `#f.*` / `#vNb.*` layer of `MergedUnity.dll` is Unity-free.** A transitive call-graph
   walk (`UnityReach.exe`) over all 1401 client-registered scripts (4599 Spawn/Update/Destroy callbacks, depth 10)
   found zero reachable `UnityEngine` members (Mathf/Vector/Color structs excluded). The same tool flags `CameraPush`
   and similar MonoBehaviours immediately, so the check is not vacuous. Output: `probes/unityreach-registered-scripts.txt`.
   The view layer reads state tables; the gameplay layer never touches Unity. Presentation scripts are therefore
   *callable*, though they only do presentation plus client state prediction.
2. `MergedShared.dll` contains the real **shared collision and geometry library** (`CollisionLibrary`, `MathCore`),
   including team-masked overlap queries and static map collision on the `.clg` files. This is what `MixedNavigation.cs`
   already partly uses. Several members that matter for hit detection are not yet used by the host.
3. `GameDataInner` (data layer) loads from `Gameplay.go.bin`/`NetworkStructure.bin` and answers queries headless,
   including curve sampling. `Gameplay.GameClient` constructs headless. `#vNb.#b` (the shared game core, base of
   `GameClient`) is abstract: the server subclass is the part that is not shipped.

## Ranked findings

### 1. Collision, geometry, map (PROVEN: `ProbeCollision.exe`, `probes/ProbeCollision.out`)

Highest value: replaces all hit-test and wall-test code and matches the retail semantics by construction.
No Unity dependency (types live in `MergedShared.dll`, `MathCore.Vector2` is the retail vector, not UnityEngine's).

Hit tests, `MathCore.GeometryMath` (static, all `Vector2` args are `MathCore.Vector2`):
- `bool CircleVsCone(Vector2 conePos, float coneRadius, Vector2 coneDir, float coneAngleRad, Vector2 circlePos, float circleRadius)`.
  Probe: **the angle is the full opening angle**. Angle 90 deg accepts a point 44 deg off axis at distance 1.5 and rejects 46 deg.
  Target radius extends reach: r=.4 hits at distance 2.2 against cone radius 1.9, misses at 2.4 (radius is a circle-vs-cone
  test, not centre-only).
- `bool CircleVsThickLine(Vector2 pos, float radius, Vector2 p1, Vector2 p2, float thickness, bool flatA)`.
  Probe: `thickness` behaves as a half-width (capsule radius): with thickness 1 and r=.3, y=1.1 and 1.3 hit. `flatA=true` makes the
  start end flat (point 0.2 behind the start misses) and `false` rounds it (hits).
- Also `CircleVsCircle`, `CircleVsLine`, `CircleVsRotatedRectangle(Vector2, float, ref RotatedRectangle)`, `ThickLineVsThickLine`,
  `LineIntersect`, `GetClosestPointOnLineSegment`, `CheckMovingCircleToLineCollision(start, end, r, a, b, out point, out normal)`.

Candidate gathering, `CollisionLibrary.DynamicSpatialDetection<T>(float xMin, xMax, yMin, yMax, float cellSize)`:
`AddEntity(T id, Vector2 pos, float radius, int team)`, `InsertAddedEntitiesToGrid()`, then
`OverlappingCircle(pos, radius, long teamMask, List<T> result, bool ignoreEntityRadius)`, `OverlappingClosestCircle` (distance sorted),
`OverlappingCone(pos, dir, radius, angleRad, teamMask, result)` (+ `OverlappingClosestCone(..., sortPoint, ...)`),
`OverlappingThickLine(p1, p2, thickness, flatA, teamMask, result)` (+ Closest), `OverlappingRectangle(start, dir, length, width, teamMask, result)`.
Team mask bit is `1L << (team & 63)` (`ConvertTeamToTeamFlag` is private; probe uses the shift). `Clear()` per tick.
Probe results match intuition: cone and thick line queries return the right entity subsets, "Closest" variants return `[1,3,2]` distance ordered.
This is the retail answer to "who does a melee cone / beam / projectile sweep hit", including the closest-first ordering the Bakko notes in
`combat/ORIGIN.md` flagged as an implementation choice.

Projectile sweeps, `CollisionLibrary.CircleCollisions`:
`CheckMovingCircleToStaticCircleCollision(startA, endA, rA, posB, rB, bool limitResolvedPosition, bool allowMoveOutwards, out point, out normal, out resolved)`,
`CheckMovingCircleToMovingCircleCollision(...)`, `SimpleIsInMovingCircle(startA, endA, rA, posB, rB)`. Probe: sweep (0,0)->(10,0) r.4 vs static (5,.3) r.5 hits at (4.529,0.133).
The retail `Movement` script's deserializer (`#f.#vQ::#uQ`, dead reckoning) calls `SimpleIsInMovingCircle` directly.

Static map, real arena data (`Battlerite/Maps/<guid>.clg`):
- `StaticCollisionSolver<int>.LoadLevelGeometry(string path, bool logOnMissingFiles)` returns `LevelGeometry` (also `LevelGeometryIO.LoadLevelGeometry(Stream)`).
- `new SpatialMapCollision().SetMapData(geo.SpatialMapData)` then `CircleInCollision(pos, r, ignoreFlags)`, `LineInCollisionClosest(a, b, flags)`,
  `MovingCircleInCollision(start, end, r, flags)` returning `CollisionData{IsColliding, CollisionPoint, CollisionNormal, CollisionFlags, GeometryId}`,
  `LinesInCircleCollision`, `InsidePolygonWithName(a, outsidePoint, flags, nameHash)`, `InLineOfSight(...)`.
- `CollisionResponse.GetFreePosition(radius, point, normal)` and `GetSlidePosition(oldPos, newPos, resolvedPos, normal)`.
- `new StaticCollisionSolver<T>(new PhysicsEntityContainer<T>(capacity))` + `SetLevelGeometry(geo)` gives `SolveSlideCollision(lastPos, pos, radius, CollisionData)`,
  `CheckThickLineCollision(a, b, r, flags)`, `PointInsideMap(pos, refPointInMap, flags)`, `ToggleCollision(flags, bool)`. `PhysicsEntityContainer<T>` holds `Ids/Positions/LastPositions/MapRadius/Flags`
  arrays that the retail per-tick map pass (`#vNb.#b::#h3b..#l3b`, `#z2b`) fills. `LevelGeometry.NonBlockingCollision | SpawnBlock` is the ignore mask the host already uses; the geometry flags
  enum is `LowBlock, HighBlock, InvisWalls, NPCBlocker, Cliff, Ice, SpawnBlock, Bush, QuestZone`.
- Probe on `037fef0229571e24f81a9bc09463dd00`: 194 edges, 20x9 grid (cell 3), bounds x[-29.17,29.2] y[-13.0,13.0], 14 polygons; a r=.5 body moving along +X from (0,0) stops at
  x=7.201 (normal (-1,0), LowBlock geoId 6), free position 6.701, slide along the wall from (0,0)->(+X,+3) ends at (6.7, 2.996).
- `AimAssistance<T>(Random, StaticCollisionSolver<T>)`: `GetValidPositionAlongLine(start, target, radius, maxRange, errorMargin, maxRangeErrorMargin)` clamps a target
  against walls (probe: target (33,0) clamps to (6.701,-0.036); target (5,0) is unchanged). Also `PointInsideMap`, `MoveCircleFromCollision(Uniform)`, `GetPointInLineOfSight`.
- Others present: `Pathfinder`/`NavMesh` (`.mnm`), `DynamicPathfinder<T>`, `LineOfSight<T>`/`LineOfSightData<T>` (fog of war), `DynamicSpatialCollision<T>` (body-vs-body push, `SolvePosition`).
- `KDTree.dll` is only a generic KD tree (7 types), `ProBuilder*` is mesh tooling, `Matrix.dll` is an XMPP chat library and `Rail.dll` is the Tencent Rail platform SDK: none are map collision.
  Map collision is `.clg` through `CollisionLibrary`.

Not yet used by the host (see `mixed-test/MixedNavigation.cs`, which only uses `SpatialMapCollision` plus `GeometryCollisionFlags`): everything under "Hit tests" and "Candidate gathering".

### 2. Gameplay data layer, headless (PROVEN: `ProbeCore.exe`)

`Gameplay.DataIO.DataIO.Load(string dir, int, ushort, int, Action<string>, bool, bool)` returns `GameplayData` (call: `Load(<root>\Battlerite, 410, 0, 0, null, false, true)`),
`DataIO.#4ic(string networkStructurePath)` returns the network structure, `GameDataInner` (parameterless ctor via `Activator`) takes `SetData(GameplayData, networkStructure, false, null, null)`;
then `TryGetTypeId(string, out GameObjectTypeId)`, `GetConstantData(typeId, name)`, `GetDataList`, `IsOfType(typeId, baseTypeId)`, `GetBaseTypes`, `HasTag`, `GetTags`,
`TryGetStateData`, `GetCreateDatas`, `TryGetEnum`, `SampleCurve`, `TrySampleCurve`. Probe: loaded 410 data, `TryGetTypeId("Projectile")` = 25, `PositionCurve` constant read.
Overlap with the Data stream: this is the retail oracle for what `Data/` re-implements (inheritance resolution, typed constants), useful as a cross-check.
Note `SJSONBinary.Decode` alone already gives raw rows (see `templates/DumpGameplay.cs`); `GameDataInner` additionally resolves inheritance with retail semantics.

Important console quirk: retail logging replaces `Console.Out`; probes that load data keep their own writer (see `ProbeCore.cs`).

### 3. Curve evaluation (PROVEN: `ProbeCurve.exe`, `probes/ProbeCurve.out`)

Types are obfuscated but pure managed: curve `#vNb.#W7b` (struct: guid, `#T4b[]` keyframes, pre/post infinity `#M7b`), key `#T4b` (position, slopes, tangent modes).
- Build: `#W7b.Deserialize(Dictionary<string,object> row, bool readGuid)` accepts the decoded `Curves` entries of `Gameplay.go.bin` rows (`GUID`, `Nodes[X,Y,InSlope,OutSlope,TangentMode]`, `PreInfinity`, `PostInfinity`, `Version` 1 or 2).
- Evaluate: `float #W7b.Sample(float t)`; the public wrapper is `GameDataInner.SampleCurve(GameObjectTypeId owner, CurveAsset asset, float t)` / `TrySampleCurve(owner, asset, t, out float)`.
- Probe: decoded 537 distinct curves from 717 entries, 0 failures. Wall-knockback ForceCurve `103403fe...` gives 0, .50781, .8125, .96094, 1 at t=0,.25,.5,.75,1.
  Against the recorded original knockback fractions (`outputs/Battlerite - original knockback curves.json`), `Sample(k*dt/0.35)` fits with rms error 0.0007 when dt = 0.0341 s
  (30 Hz would be 0.0333), so Sample is the right shape; the small time offset is a tick-phase detail, not a curve difference.
- Wrap modes (Pre/PostInfinity 1/2/4/8 mapped to clamp/loop/ping-pong) are handled inside `Sample` (the IL contains the loop and ping-pong remainder logic); verified clamping on `FootstepRateCurve`
  (t=-1 -> 0, t=5 -> 3.3). Loop and ping-pong were read from IL but not exercised in a probe.
- Retail callers of `TrySampleCurve` (31 registered scripts, `probes` detail file) include the shared projectile position helper `#f.#4b::UpdatePosition(#vNb.#b game, #pcc.#Tcc obj, bool)`:
  position = Lerp(start + dir*speed*t, curve-sampled target) with an optional perpendicular `SidePositionCurve` offset. PositionCurve/HeightCurve users: Projectile, SkyStrikeChannelBuff, BurrowAlternate,
  SlideBuff, Launch, AscensionBuff, TornadoBuff, DashBashDebuff, Footsteps, etc. (list: `awk '$5~/curve/' retail-registered-scripts-detail.tsv`).
- Do not re-implement Hermite: reuse `#W7b` through reflection (cache the `Sample` delegate).

### 4. Per-type client scripts, including the six with custom wire (de)serialization (STATIC + inventory)

`retail-registered-scripts.tsv` (**1401 registrations, 1401 distinct type ids, all resolved to Gameplay.go.bin names, all in `MergedUnity.dll`**, none in other assemblies).
Detail with IL size, flags and the data names each script reads/writes (names resolved by hashing every name in the data with the retail `MurMurHash3.Hash`):
`retail-registered-scripts-detail.tsv`. The earlier `combat/retail-registered-scripts.txt` covered only six ids.
Callback shapes: `Spawn(GameClient, #Edc&)`, `Update(GameClient, #Edc&, float dt)`, `Destroy(GameClient, #Edc&, DataTable)` plus `Serialize(GameClient, #Edc&, #qFb& writer)` and
`Deserialize(GameClient, #Edc&, NetBufferIn&)` where they exist. Counts: 586 Spawn, 1034 Update, 585 Destroy, 232 registrations with no callback at all (type markers only).
Composition by name: 265 Buff/Debuff, 114 FFA (not Arena), 59 Projectile, 38 AimPreview, 31 Dash/Leap.

Only **6 types have a custom `Serialize`** (the server must write a bespoke payload, and the client class shows the exact layout, so the server can call or mirror it):
`Arena #f.#yz` (1733162751), `DeathRecapComponent #f.#TN`, `Movement #f.#vQ` (1922345830), `NetworkMovement #f.#cf` (306461617), `EggBrawlMode #f.#7U`, `EasterEventArena #f.#RE`.
38 types have a custom `Deserialize` (so non-generic wire form): includes `Aiming`, `AbilitySystem`, `AbilityStateSystem`, `Living`, `Throw`, `SingleTarget`, `Destructible`, `RiteObject`, `PolarBarrier*`,
`SmiteProjectile`, `DivineShieldProjectile`, `Infest`, `InsectPossession`, `FrostDebuff`, `WreakHavocBuff`, `SurpriseShot`, `AcrobaticsUpgrade`, `FarewellPresentArea`, `WrathOfTheTigerAreaSlash`,
`NetworkMovementLightweight`, `Movement`, `NetworkMovement`. This is the list of types where `Net/`'s generic codec may need per-type hooks beyond the declared fields. Full list in the TSV (`namedMethods` column).

Hint value: scripts with IL size < 30 (652 of 1401) are thin presentation markers. `Character #f.#6b`, `Knockback #f.#9b` (28 instructions: just writes Position/StartPosition), `Melee #f.#Bt` and `Ticks #f.#Wb`
are small, which says the retail gameplay was almost entirely data plus server scripts. 131 client scripts call the modification API (below).

### 5. Movement and prediction (STATIC; partial)

- `Gameplay.GameClient` is concrete and **constructs headless** (PROVEN: `GameClient(GameDataInner, ProtocolType, Action<..>, bool isBot, double sendRate, DataTable)`).
  Its per-tick step `#tTb/#Oe(float dt, Vector2, float, bool)` walks the object list and dispatches each object's registered `Update` through a `GameFunction` registry (`#ZRb/#0Rb`, lookup `#qic`).
  Nothing reachable is Unity. So a server could host scripts the same way, but the world loop and creation path are `#vNb.#b` (abstract, subclass missing).
- `NetworkMovement #f.#cf` (1147 IL instructions) is the character movement interpolation/prediction script. It reads/writes: `InputDirection, Velocity, FromPosition, ToPosition, FromTime, ToTime,
  ErrorCorrection, ErrorCorrectionDuration, LastCommandTime, PreviousLastCommandTime, RemotePosition, LastTimeGotSynced, IsMovementControlled, IsTravelling, SkipInterpolation, TeleportMaxRange, IsInLineOfSight`
  and the `LoSServerModification1..3` modifications. This is the best reference for the exact fields the server must keep in sync, and its `Serialize/Deserialize` are the wire layout.
- `Movement #f.#vQ` (207 IL): dead reckoning with `DeadReckoningInnerRadius/DeadReckoningRadius`, `MinimumClientPositionDelta`, `LastSyncPosition`, `SendPosition`; calls `CircleCollisions.SimpleIsInMovingCircle`
  and uses 0.1 as a position blend.
- `GameClient.SetInput(ClientInputData)` / `#yRb(ref ClientInputData, ref ClientInputData)` returns `Vector2` (input direction blend) and `#WTb(...)` merges inputs. Not yet probed.
- No standalone "step character by speed" function was found: speed lives in data (`MovementSpeed` state, haste/slow as modifications) and the per-tick step runs in the abstract core.
  `ForcePresetAsset` exists in `Gameplay.View` (client view side), not located as a callable integrator. Knockback motion is `Knockback #f.#9b` plus a curve: the displacement is
  `curve.Sample(elapsed/duration) * distance` (matches the curve probe), so combine finding 3 with the endpoint the server chooses.
- Gap: I did not locate the per-tick character integration (walk speed times input, wall slide order). The map pass pieces (`#h3b..#l3b`, `CollisionResponse`) are callable, see finding 1.

### 6. Buff, status and modifiers (STATIC; partial)

- `Gameplay.StackType { Additive, Multiplicative, MultiplicativeBaseAdd, Set, SetMax, SetMin }` and `Gameplay.ModificationId { uint index, byte generation }` are the retail stacking vocabulary.
  `#pcc.#Jcc` (writer bound to a game object) exposes `ModificationId Apply(int ownerTypeHash, int nameHash, StackType, GameValue, int, DataTable, bool)`, `SetValue(ModificationId, GameValue)`,
  and a remove (`#Ecc`). 131 registered client scripts call `Apply`, which shows modifications are applied client-side for prediction, so the aggregation logic is in shared state code.
- Not located: the function that folds a modification list into the final value (haste/slow order). It is in the state-table implementation behind `#vNb.#of` (`Get/Set`) and was not traced.
  If needed, next step is `Callers.exe MergedUnity.dll '#of::Set'` and reading the StackType switch IL. Damage and heal number formatting (`BloodGUI.SCTView`, `SCTTextView`) is UI-only and was not mined.

### 7. Aim preview and cast UI (STATIC; limited)

- 38 registered `*AimPreview` scripts (for example `ThrowArcAimPreview #f.#Wy`, `StormBoltAimPreview #f.#Cdb`, `RetributionAimPreview #f.#wC`, `IceLanceSpecialAimPreview #f.#e`) are Update-only presentation.
  The clamp rule they share is `AimAssistance<T>.GetValidPositionAlongLine` (finding 1); only `FFASpringTrapSpell` among registered scripts calls it directly, so most previews clamp through
  `#vNb.#b::#z2b(ref Vector2, Vector2, float)` (`MoveCircleFromCollisionUniform`). `Aiming #f.#Ne` has a custom Deserialize (the aim state wire).
- Cooldown/charge display math is in UI classes (`BloodGUI.Data_Ability{CooldownFill,CooldownTime,ChargeCooldownFill}`, `UI_AbilitySlot`) that need Unity; it only formats server-published values and was not examined further.
  `GameLobbySettingData.CooldownModifier/MovementSpeedModifier` confirm lobby-level multipliers exist as data.

## What not to chase

- `Matrix.dll`: XMPP stack (chat). `Rail.dll`: Rail SDK. `KDTree.dll`, `ProBuilder*`, `Triangle.dll`: unrelated to gameplay collision as used by the arena.
- `StunGUI.*`, `BloodGUI.*`, `EffectSystem.*`: Unity UI/effects.
- Names in `MergedShared` besides `CollisionLibrary`/`MathCore`/`StunShared` (serializer, `SJSONBinary`, `MurMurHash3`, `AssetGUID`, `StunGUID`) are infrastructure and TrueSkill (`MergedShared.StunShared.TrueSkill`: `TrueSkillCalculator`, relevant only to ranked rating).

## Recommended order of use

1. Wire `DynamicSpatialDetection<T>` + `GeometryMath`/`CircleCollisions` into hit resolution (immediate, low risk, probe-proven semantics).
2. Use `StaticCollisionSolver`/`SpatialMapCollision`/`CollisionResponse` for all movement and projectile wall tests (partly done in `MixedNavigation`).
3. Use `#W7b.Sample` (or `GameDataInner.SampleCurve`) for every PositionCurve/HeightCurve/ForceCurve; do not port Hermite.
4. Use `GameDataInner` as a cross-check oracle for the `Data/` stream.
5. Read `NetworkMovement`/`Movement` `Serialize`/`Deserialize` IL as the spec for the six bespoke wire types; consider calling them with a constructed `GameClient`.
6. Open question worth a follow-up: whether a thin concrete subclass of the abstract `#vNb.#b` could host the retail client scripts server-side. All scripts are Unity-free by static analysis, so only the missing server world loop would remain.

## Tooling (all in `specs/probes/`, built to `dataserver/bin/`)

`DumpTypes` (members + Unity refs), `DumpIL`, `Callers` (who calls a member), `FindMembers`, `ListNamespaces`, `UnityReach` (transitive Unity dependence),
`ScanRegistered` (-> `retail-registered-scripts.tsv`), `ScriptDetail` (-> `retail-registered-scripts-detail.tsv`), `ProbeCurve`, `ProbeCollision`, `ProbeCore`.
Rebuild example: `csc -nologo -out:dataserver/bin/ProbeCollision.exe -r:<Managed>/MergedShared.dll -r:<Managed>/MergedUnity.dll dataserver/specs/probes/ProbeCollision.cs`;
the Cecil tools reference `combat/Mono.Cecil.dll` (copied to `dataserver/bin/`).
`ScanRegistered`/`ScriptDetail` read a decoded `Gameplay.go.bin` JSON produced by `templates/DumpGameplay.exe` (the argument is that JSON path).
