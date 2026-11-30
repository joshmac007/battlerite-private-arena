# Movement: behavioural spec (retail v410)

Status 2026-11-29. Covers character locomotion, `Dash` (1976537500), `TravelBuff` (282682464), `Knockback` (39) and
`KnockbackWallEffect`. Evidence: every movement-family object in the five v410 recordings that the release index
covers (**919 objects**: 429 Knockback-family, 327 TravelBuff, 163 Dash), plus every champion's full per-tick
history (231,683 entity ticks) for locomotion.

| Artifact | Path |
| --- | --- |
| Tracks (one JSON line per object, with owner and moved-character poses from spawn-3 to removal+6) | `outputs/Data host - v410 movement tracks.jsonl` |
| Counts per object type | `outputs/Data host - v410 movement tracks summary.json` |
| Every number quoted below | `outputs/Data host - v410 movement rule checks.json` (`locomotion`, `objects`, `mapCollision`, `secondary`) |
| Rebuild everything | `specs/tools/movement/run_movement_tracks.ps1` |
| Family/constant/curve resolution | `specs/tools/movement/movement_family.py` |
| Extraction / measurement / map collision / secondary checks | `movement_tracks.py`, `movement_measure.py`, `movement_collision.py`, `movement_extra.py` |
| Retail map collision on recorded steps (`SolveSlideCollision`, `MovingCircleInCollision` + `GetFreePosition`) | `specs/tools/movement/SlideCheck.cs` -> `dataserver/bin/SlideCheck.exe` |

Entries are decoded by `specs/tools/ProjectileTrace.exe` (the projectile tool; it already reads the actor
transform `x, y`). `ArenaDummy` actors have no transform. They sync the `Position` state instead (0.01
precision), and the tracks fall back to it (`fromPositionState`).

Labels: **verified (N)** means the rule reproduces N replay objects or ticks, with residuals given. **Inferred**
means it fits the data but the data can't single it out. **Unknown** means the data doesn't settle it.
Enum names come from `Battlerite/Enums/*.enum.sjson` (`TravelOptions`, `MapCollisionFlag`, `InterruptType`,
`ResistanceTypeFlag`, `SpellCollisionCategory`). The decoded `Gameplay.go.bin` does not contain them.

## 0. What the wire carries

* **Character (NetworkMovement, Character).** The fields that are synced (`SyncType All`) are the transform `x, y`
  in the entity tail, plus `Velocity, InputDirection, MovementSpeed, Acceleration (150), Friction (30), LastCommandTime,
  IsTravelling, IsMovementControlled, IsMovementImpaired, IsUnHitable, IsImmaterial, IsRotationImpaired,
  CollisionFlags, ControlledBy`. **`FromPosition, ToPosition, FromTime, ToTime, ErrorCorrection, RemotePosition,
  Position, LastPosition` are `SyncType None` for champions** (they are client interpolation state). The
  transform is sent only on ticks where it changed. A character entry can also be missing from a snapshot
  entirely: this happens on 22,357 of 254,040 champion ticks (8.8%). Hold the last value.
* **While a character is moved by a Dash, TravelBuff or Knockback**, `x, y` is sent on 98-99% of motion ticks
  (11,892 of 12,156). `Velocity` is **not** the displacement velocity: it holds the last walking value or 0
  (it is non-zero on only 1,462 of 10,396 in-flight samples, and those are leftovers from before the motion).
  No path is synced. Clients see the travel only through the per-tick transform and the object's
  `TargetPosition/Duration`.
* **Dash object wire:** `TargetPosition, Duration, Target, Owner, Team, AbilityType, ServerCreateTime`, plus
  `ForcedStop, StoppedAge, IsDisabled` when they change, plus object extras (`MapCollisionRadius, HitPlayer,
  HitEnemy, Targets, ObjectHit`). **`StartPosition, Direction, Position` are not synced.**
* **TravelBuff wire:** `TargetPosition, Direction, Duration, Target, Owner, Team, AbilityType, ServerCreateTime`,
  plus extras (`StartPosition` for MirrorImage/Portal, `DashObjectId/DashAge` for Portal, `IsReturnTrip` for SunriseFly).
* **Knockback wire:** `TargetPosition, Duration, Target, Owner, Team, AbilityType, ServerCreateTime`, plus
  `LerpFactor` (RootClaw). `StartPosition, Direction, Range` are server-only.
* As with projectiles, the full spawn table is usually re-sent on spawn+1, and later entries are often empty.
  `AbilityType` on the wire is the **wire type index** (`replay_world.stock_types`), not the type id.
* Wire precision: `TargetPosition` and `Direction` are 0.01, `Duration` is 0.01 s, and `StoppedAge` is 0.01 s.

## 1. Clock

Same as projectiles: age = world millis(now) - world millis(spawn), with the recorded per-tick dt (34 ms
nominal). All motion rules below sample their curves at this continuous age, not at a tick count.

## 2. Locomotion (walking)

* **Position integrates client commands (verified, 27,381 steady ticks).** On a tick with constant `Velocity`
  and input, `pos(k) - pos(k-1) = Velocity * (LastCommandTime(k) - LastCommandTime(k-1))`. Residual: p50 0.3 mm,
  p75 3.4 mm. Measured against world dt instead, p50 is 8 mm. `LastCommandTime` advances by 0.029-0.041 s per tick
  (0 on 7% of ticks, when no command arrived; the next tick then catches up). So the server executes queued
  client input commands, each with its own dt, and does not step every character by the world dt. The tail
  (p90 0.12) comes from ticks whose commands changed velocity or hit a wall.
* **Speed (verified).** `|Velocity|` on free running equals the synced `MovementSpeed` (to 0.01 quantization:
  15,129 + 8,496 steady samples differ by 0 or -0.01. A minority run 0.8-1.6 below the sent `MovementSpeed`,
  which is the cast movement fraction or a slow applied after the last `MovementSpeed` update). The champion defaults resolved from data are 3.75
  (Character default: Igniter, Psychopomp, MirrorMage, Alchemist, FrostMage), Swordmaster 4.1, Ravener 4.1,
  Thorn 4.0, Astronomer 3.9, Paladin 3.9 and ArenaDummy 1.9. A common 5.2 appears for every champion, probably
  a round-start speed boost (`BattleReadySpeedBoost`) or a haste. That is **inferred**, not decoded. Slows and
  hastes change `MovementSpeed` on the wire.
* **Acceleration (inferred).** From rest, the first full-command tick reaches 3.96-4.0 for Swordmaster (4.1 max).
  This matches `v += (Acceleration - Friction) * dt` = (150 - 30) * 0.033 = 3.96, clamped to `MovementSpeed`, so a
  character is at full speed by the 2nd command. First-tick acceleration: p90 120 u/s². Lower values come from
  ticks that also hold a zero-input command. The `Acceleration` constant (100) is not used. The synced state
  (150) is.
* **Deceleration (verified, 2,925 release ticks).** With no input, speed drops by `Friction * dt` per command.
  The measured modes are 20.1 u/s² (p50) and 30.0 (p75-p90), which equal the two `Friction` values the server
  sends (30 = Character state default, 20 = constant `Friction`; `Friction` is re-sent about 300 times per
  match). Which game state switches Friction between 20 and 30 is **unknown**.
* **Turning (inferred).** Changing the input direction blends the velocity vector with the same acceleration.
  No instant snap was seen.
* **Map collision (verified for straight sliding; 3,946 shortened steps).** When a step is shorter than
  `V*dt`, the displacement equals the projection of the desired step onto the wall tangent
  (`|d|^2 = d·e` with p50 0, p75 0.0005). That is a slide with no bounce or stop. Replaying from `pos(k-1)` with
  the retail solver (radius `MapCollisionRadius 0.6`, ignore mask `~CollisionFlags` = NPCBlocker, Ice, Bush,
  QuestZone): non-colliding steps land on the desired point in 28,219 of 31,861 cases. Of the 5,151 steps that
  were shortened, 1,509 are reported as colliding by the map, and of those 812 match `SolveSlideCollision` or
  stop-at-wall within 2 cm (1,353 within 5 cm). The rest are command-splitting ticks or body-vs-body pushes
  (`PhysicsCollision`, `PhysicsCollisionRadius 0.6`, `Mass`: **unknown**, not modeled). Use
  `StaticCollisionSolver.SolveSlideCollision` per command.
* Character `CollisionFlags` = `MapCollisionFlag 87` (LowBlock, HighBlock, InvisWalls, Cliff, SpawnBlock).
  The enum bits match `GeometryCollisionFlags` for bits 1-64, so the map ignore mask is `511 & ~CollisionFlags`.
* During casts, movement is scaled by the cast fraction (`cast-pipeline.md` R12). Dashes and travels set
  `IsMovementImpaired` (input ignored) for their whole lifetime.

## 3. Shared displacement model (Dash, TravelBuff, Knockback)

**Rule (verified, 919 objects).** One formula reproduces all three templates:

```
P0      = moved character's position on the motion start tick (the spawn tick, or the last tick with age <= PreWaitTime)
age     = worldAge - PreWaitTime                     (PreWaitTime only on Dash/TravelBuff)
u       = clamp01(age / Duration)                    (Duration = latest synced value)
f       = Curve(u)    Dash/TravelBuff: PositionCurve; Knockback: ForceCurve (LerpBetweenCurves: lerp(ForceCurve, ForceCurve2, LerpFactor))
desired = P0 + (TargetPosition - P0) * f             (TargetPosition = latest synced value)
pos(k)  = mapCollide(pos(k-1) -> pos(k-1) + desired(k) - desired(k-1))
```

Up to the first divergence (a hit, a stop or a wall), the per-tick residual has a median of 3-9 mm and a p90 of
1-4 cm for every type with enough data (`objects.*.residualPerTick(untilDivergence)`). This is at the 0.01 wire
precision of `TargetPosition`. Objects whose whole path matches within 0.1 m, out of all objects (`clean`):

| Type | Template | Objects | Clean | Per-tick p50 / p90 (m) |
| --- | --- | --- | --- | --- |
| Knockback | Knockback | 411 | 286 | 0.007 / 0.016 |
| MoltenFist | Dash | 52 | 40 | 0.005 / 0.014 |
| SearingDisplacement | TravelBuff | 44 | 32 | 0.008 / 0.040 |
| Intervene | Dash | 40 | 23 (16 stopped by ForcedStop) | 0.009 / 0.027 |
| HeavenlyStrike | TravelBuff | 36 | 29 | 0.006 / 0.011 |
| ThunderClap / Spring / Snowboard | TravelBuff | 33 / 33 / 26 | 28 / 31 / 25 | 0.004-0.005 / 0.010-0.011 |
| Retribution | Dash | 31 | 12 (18 stopped, §4.4) | 0.003 / 0.012 |
| MoltenFistLaunch | TravelBuff | 25 | 24 | 0.004 / 0.010 |
| MirrorImageMoveBuff / PortalBuff | TravelBuff | 20 / 16 | 16 / 11 | 0.010-0.013 / 0.04 |
| LawBringerLeap, DeadRoots, LightningStrikeLeap, StormMaceKnockback, ThunderSlam | | 9, 6, 4, 3, 2 | all | <= 0.009 / 0.014 |

* The curve matters. Against a linear path, the per-object median residual grows for every non-linear curve.
  For example, MoltenFist's smoothstep `(0,0,0,0),(1,1,0,0)` gives exactly 0.160 m on the first 34 ms step of a
  4.5 m dash (curve value 0.0356). The `Knockback` ForceCurve `(0,0,2.5,2.5),(1,1,0,0)` is the one the earlier
  fit found (`Sample(k*dt/0.35)`, start tangent 2.5).
* **Curves are per object.** The same GUID (for example `0bd0567b...`, which is MoltenFist's and Retribution's
  `PositionCurve`) has different keys in different objects. Resolve curves from the object's own `Curves` list
  (child overrides ancestor), never from a global GUID table. Sample them with the retail `#W7b.Sample`.
* **There is no speed constant.** Speed is `distance / Duration` shaped by the curve. Dash `Range` and TravelBuff
  `MaxRange` set the distance (§4, §5).
* **The spawn tick does not move** (age 0). The first step happens on spawn+1, or on the first tick after
  PreWait with a partial age (Searing Flight: the first moving tick has age 4 ms and a 0.05 m step, verified
  44/44).
* **End and removal (verified).** The character arrives exactly at `TargetPosition` (end error p50 under 1 cm
  for unstopped objects). The object is removed on the first tick with `age >= Duration + PostWaitTime`, and
  the character holds still during PostWait. HeavenlyStrike +6 ticks (PostWait 0.2) 36/36, ThunderClap +3 (0.1)
  33/33, Snowboard +3 26/26, LawBringerLeap +3 9/9, LightningStrikeLeap +18 (0.6) 4/4, Spring/MoltenFistLaunch/
  DeadRoots/Infernal +0 (PostWait 0), Knockback +0 for 347/380 champion knockbacks (`DestroyAfterDuration True`).
  There is no `GetFreePosition` snap at the end in the data: the final pose equals the curve end, or the
  collided pose.
* **Removal payload keys.** Most removals carry an empty table. `-1194366619: 1` appears on every
  duration-expired Knockback (347) and on `DestroyAfterDuration` dashes (Retribution, PrismaticStrike), so it is
  the "expired" flag. `-462451296: 1` is a dash that hit a character and stopped (MoltenFist 28, PrismaticStrike 1,
  DragonPalm 1). `1826388739` (blockedFlagA in the projectile spec) appears on 4 Intervene removals: blocked by a
  spell collider.

## 4. Dash (1976537500, 44 data objects, 11 observed)

### 4.1 Target and duration
* **Fixed distance (verified, 147 objects).** For dashes without `UseMinRange`, the distance is always the
  constant `Range`, independent of the cursor: MoltenFist 4.49-4.50 (Range 4.5, 51/52), Retribution 3.24-3.26
  (3.25, 31/31), PrismaticStrike 4.49-4.51 (27/27), DragonPalm 3.99-4.01 (18/18), Roll 5.0, WrathOfTheTigerDash
  9.50, DashOut 7.49, Crusade 10.0 (template Range). `TargetPosition = P0 + aimDir * Range`. **It is not
  pre-clamped against walls** (the solver stops the character, §4.3). `Duration` = constant `Duration`
  (147/147).
* **`UseMinRange True` (Intervene, verified 40/40):** `D = clamp(|cursor - P0|, DashMinRange 4, Range 6)`, and
  **`Duration = constDuration * D / Range`**, so the speed stays constant. Synced durations 0.23-0.35. The
  0.01 wire value looks truncated (4.24 m gives 0.2473 and sends 0.24): **inferred**.
* `TargetPosition` is sent on the spawn tick and occasionally re-sent on +1/+2 with the same value. A later
  change was seen only on Intervene re-targeting (1 object).
* `PreWaitTime` defaults to 0 on every observed Dash. `PostWaitTime`: Intervene 0.15 (removal at
  stop or full + 4-5 ticks), DragonPalm 0.2 (+6), WrathOfTheTiger 0.2 (+6).

### 4.2 Character flags while dashing (verified per type; ticks relative to spawn)
* The flags switch on in the **spawn snapshot** (tick 0) and off on the removal tick (or at the end of the dash
  when PostWait follows). `IsTravelling, IsMovementControlled, IsMovementImpaired, IsInterrupted, IsImmaterial`
  are set by every observed dash. `IsImmaterial` is set even without the `Immaterial` option (Retribution,
  PrismaticStrike, DragonPalm), so it is a Dash template behaviour. In PhysicsCollision terms this means no
  body blocking.
* `DashOptions` (TravelOptions flags, template 68 = Interrupted|LockRotations; the Pre/Post variants apply in
  PreWait and PostWait):
  * `Unhittable` -> `IsUnHitable` true during the dash (MoltenFist 254 and Intervene 206 set it. Retribution,
    PrismaticStrike and DragonPalm don't have it, and IsUnHitable is never set there: 0/76). So projectiles
    (which skip `IsUnHitable`, see projectile spec §5) pass through MoltenFist and Intervene dashes only.
  * `LockRotations` -> `IsRotationImpaired` (on through PostWait when PostDashOptions has it).
  * `Interrupted` -> `IsInterrupted` (casting interrupted for the duration).
  * `Invulnerable`, `InvisibleHud`, `InvisibleModel`: no matching character state ever changes (`IsInvulnerable`
    never appears; `IsHudInvisible` changes only on dummies). Their effect is server-side or
    presentation-only: **unknown**.
* Dash `CollisionFlags` stay 87 (no `IgnoreWalls` bit in any observed DashOptions).

### 4.3 Walls and stops
* Dash steps run through map collision. The character keeps the collided pose and the object is not removed
  early by a wall (no wall payload exists for dashes). Retribution's 18 "stopped + expired" objects stop against
  terrain or a target at curve fraction 0.51-1.0 and are removed at full Duration (`UsePostCastOnWallHit`).
  Exact replay with `SolveSlideCollision` does **not** match dash wall stops (0 of 61 within 2 cm). Dashes probably
  use the stop-at-wall response with the Dash's own `MapCollisionRadius` (template 0.8, synced per object).
  This was not resolved: **unknown**.
* **ForcedStop (verified, Intervene 16, DragonPalm 10).** On a character contact the server sends
  `ForcedStop=True, StoppedAge=<age at that tick>` (+ `HitPlayer/HitEnemy`). The character stops on that tick
  (it is the tick the motion diverges in all 16 Intervene cases). The object stays for `PostWaitTime` and is
  then removed (Intervene: removal - stop = 5 ticks).
* **MoltenFist hit (verified, 28).** The removal carries `-462451296` on the hit tick (often +1, at age 0.034).
  Then a `MoltenFistLaunch` TravelBuff goes on **the dasher itself** (owner = target in 25/25: the rebound hop,
  0.3 s, `PositionCurve` linear), and a `Knockback` goes on the hit enemy (`KnockbackDuration 0.55`, 3.1-6.3 m).
* `IsPiercing True` dashes (Intervene, DragonPalm, MoltenFist...) still stop on their first champion contact.
  As with IceLance in the projectile spec, the flag does not mean "continue through champions": **inferred**.
  Hit detection uses the object's `Radius` against `SpellCollisionRadius`. That is not checked here:
  **unknown** (the timing matches a per-tick test along the swept path).

## 5. TravelBuff (282682464, 74 data objects, 20 observed)

### 5.1 Target and duration
* **Spawn vs recalculated target (verified).** `CalculateTargetOnSpawn True` (template): `TargetPosition` is fixed at
  spawn. `False` (SearingDisplacement, Snowboard, MirrorImage, Portal, SunriseFly): the spawn `TargetPosition` is
  the raw cursor (up to 18.2 m away), and **at the end of PreWait the server re-sends `TargetPosition`,
  `Direction` and `Duration`** (spawn+6 for Searing with PreWait 0.2; +9/+10 for MirrorImage with PreWait 0.3;
  +21 for SunriseFly's 0.7). The new target is `P0 + dir * clamp(dist, MinRange, MaxRange)` from the post-wait
  position (within the clamp: Searing 42/44, MirrorImage 19/20, Portal 16/16, SunriseFly 25/26, DeadRoots
  6/6, Infernal 4/4, Snowboard 26/26). The direction is re-read from the current aim, not the spawn direction:
  **inferred**.
* **Duration with `UseDistanceFraction True` (verified, 129 objects):**
  `Duration = MinDuration + (Duration - MinDuration) * clamp01((D - MinRange) / (MaxRange - MinRange))`. Error
  p90 0.009 (0.01 wire): Searing 44, SunriseFly 26, MirrorImage 20, Portal 16, SpiritGuideRecast 22 (p50
  0.006), SoulTransferRecast 1. The plain ratio `Duration * D / MaxRange` fits worse (Searing p90 0.051).
  `UseDistanceFraction False`: Duration = constant (verified: HeavenlyStrike 36/36, ThunderClap 33/33, Spring
  33/33, Snowboard 26/26, LawBringer 9/9 ...).
* `MaxRange 0` (ThunderClap, ThunderSlam, LawBringerLeap): a leap in place (distance under 0.3 m). Only the
  HeightCurve animates.
* `HeightCurve` / `HeightFactor` are client presentation. No height is synced: **verified** (no field).

### 5.2 Flags and walls (verified per type)
* Phase options: `PreTravelOptions` during PreWait (template 190 = Immaterial|Interrupted|InvisibleHud|
  InvisibleModel|Invulnerable|Unhittable), `TravelOptions` while moving (template 255 = everything including
  `IgnoreWalls`), `PostTravelOptions` during PostWait (68).
* `IsTravelling` is on from the spawn tick through PostWait. **TravelBuffs do not set
  `IsMovementControlled`** (never, on Searing 44, Spring 33, Snowboard 26, ThunderClap 28 of 33). Dashes and
  knockbacks do.
* `LockRotations` -> `IsRotationImpaired` only in the phase that has it (Searing switches it on at +6 when
  TravelOptions starts. Portal at +30 after its 1 s PreWait. ThunderClap never: its TravelOptions has no
  LockRotations). `Unhittable` -> `IsUnHitable` and `Immaterial` -> `IsImmaterial`, per phase.
* **`IgnoreWalls` -> character `CollisionFlags = 2` (HighBlock only) while travelling**, restored to 87 after
  (Searing 706 of 925 motion ticks at 2, Heavenly, Spring, Portal, Snowboard, DeadRoots, Infernal, ShockVault,
  SpiritGuideRecast all at 2. ThunderClap and MoltenFistLaunch, which lack IgnoreWalls, stay at 87). So a
  travel crosses low walls but not high walls. Of the 828 travel steps that leave the curve path, the map
  (mask `~CollisionFlags`) reports a collision for 0. Those deviations are target changes and moving-target
  travels, not walls.
* `SetPositionOnTravelEnd True` (template): the final pose equals `TargetPosition` (end error p50 < 1 cm).

## 6. Knockback (39) and KnockbackWallEffect

### 6.1 Creation
* A displacement is a separate Buff entity (`Knockback` 39, or the source's `KnockbackType`; observed:
  `Knockback` 411, `RootClawKnockback` 18, `StormMaceKnockback` 3 as KnockbackWallEffect) with `Target` = the
  moved character, `Owner` = the caster, and `AbilityType` = the cast ability.
* **Duration = the source's `KnockbackDuration` (verified, every one of 25 sources with a match):** FireStorm 0.11
  (73), Whiplash 0.1 (36), MoltenFist 0.55 (23), GrandConjuration 0.15 (21), SpiritGuide 0.3 (20), SeismicShock 1.6
  (19), PrismaticStrike 0.15, ThunderClap 0.2, StormMace 0.15, Intervene 0.1, DivineShield 0.1, Retribution 0.15,
  ClarityPotion 0.35, BlazeFireball 0.1 ... The source constant lives on the cast object (projectile, dash or
  channel). `KnockbackType` on that source equals the spawned object type in every matched case.
* **Distance ~ `KnockbackRange` (verified on the median, unexplained spread).** `|TargetPosition - P0| -
  KnockbackRange` has a median of -0.05 to +0.21 m per source, and the spread is ±0.3 m. P0 = the target's pose
  on the spawn tick gives the smallest spread (tested -2/-1/0/+1). MoltenFist (-1.9 to +1.3) and SpiritGuide
  (+1.34 median) deviate. The spread source is **unknown**: candidates are hit-point-relative direction, the
  target's same-tick input, and `KnockbackMoveFactor`.
* **Direction (inferred):** away from the hit source but not from the caster's center. The angle between the
  push and owner->target has a median of 4-23° and a p90 of 20-60° depending on the source, so it is the
  projectile's or impact point's direction. Pulls (`EvilClutch`, `RootClawKnockback`, `ElectricShield`) point
  toward the owner (about 177-180°), with variable Duration (EvilClutch 0.39-0.6).
* `TargetPosition` is **not** wall-clamped (targets beyond walls are common, §6.3).

### 6.2 Motion
* §3 with `ForceCurve` (Knockback template `(0,0,2.5,2.5),(1,1,0,0)`). Verified on 286 of 373 champion
  knockbacks with per-tick p50 7 mm, plus StormMaceKnockback 3/3 (wall-effect curve `103403fe...`, the same
  shape). RootClawKnockback uses `LerpBetweenCurves` with the synced `LerpFactor`. It fits only 2/18 (p50 0.055
  before divergence): **inferred/unresolved**.
* Character flags during a knockback (373 champion targets): `IsMovementControlled` and `IsTravelling` true from
  tick 0 to removal (389/392 on tick 1). `IsMovementImpaired` is true on 362 of 392. `IsInterrupted` is true on 80
  (InterruptType `Knockback` interrupts casts that it can interrupt). **`IsUnHitable`, `IsImmaterial` and
  `IsStunned` are never set** by a plain knockback. Dummy targets (`ArenaDummy`, 1.6 s SeismicShock pull) also
  show IsUnHitable/IsImmaterial/IsHudInvisible: that is a per-source debuff.
* **No stun after (verified 392/392).** `IsStunned` is false on the tick after removal, and control is freed
  (348). The remaining 44 are still controlled by a chained effect. Stuns come from separate debuffs (for
  example SeismicShockDebuff and MoltenFistLaunch).
* `MinForceToAllowCast 8`, `KnockbackCanCastAbilities`: casting during knockback was not measured: **unknown**.
* `AllowMovementInfluence False` (template): no input steering was observed (the residual stays at mm level while
  targets hold input).

### 6.3 Walls
* **Slide (verified in part).** Knockback steps that the map reports as colliding (138 of the 367 shortened
  steps): `SolveSlideCollision` from `pos(k-1)`, with radius 0.6 and mask `~CollisionFlags`, matches 86 within
  2 cm (stop-at-wall: 19). The example `261124-053721` tick 2707: the target is pushed into a wall at y = 6.907
  and keeps sliding along x. The retail solver returns y = 6.9072 and x = 0.2180 against the recorded 6.907 and
  0.217. The other shortened steps without a map collision are body blocking or overrides.
* `KnockbackWallEffect` (WallType `MapCollisionFlag 15`): on wall contact the source's
  `WallCollisionBuffType/Duration` (e.g. Shield Slam stun, `KnockoutWallCollisionBuffType`) is applied. Only 3
  StormMace objects were observed, and none hit a wall in v410. The Bakko Shield Slam v409 evidence
  (`outputs/Battlerite - original knockback curves.json`, `Bakko Shield Slam - original wall hit.json`) covers
  the wall case: **inferred** for v410.

### 6.4 Stacking
* **Newest wins (verified, 27 of 30 overlaps).** When a new displacement spawns on a target that already has
  one, the older object is removed **on the new object's spawn tick** with an empty payload. The new one starts
  from the current pose. The 3 that continued are different-object overlaps. Dash or TravelBuff vs Knockback
  overrides were not isolated (`MaxPerOwnerOnTarget 0`, `MaxStacks 1`).

## 7. Per-object exceptions

| Object | Deviation | Evidence |
| --- | --- | --- |
| `Intervene` (Dash) | `UseMinRange`: distance clamped to [4, 6], and Duration scales with distance. ForcedStop on ally or enemy contact; 4 removals blocked (`1826388739`). | 40/40 |
| `MoltenFist` | Stops on first champion hit (payload `-462451296`). Spawns `MoltenFistLaunch` (rebound TravelBuff on the dasher; the dash's `IsMovementControlled` is still on at -3..-1) and a 0.55 s Knockback on the enemy, whose distance varies 3.1-6.3. | 28 hits |
| `Retribution`, `PrismaticStrike` | `DestroyAfterDuration True` plus `UsePostCastOnWallHit`. The motion stops early on contact, and removal still waits for Duration (payload `-1194366619`). PrismaticStrike's curve starts at (0.0015, -0.0107), so its first step is slightly negative (p50 4.7 cm). | 31, 27 |
| `DragonPalm` | ForcedStop on hit (10/18). Creates `DragonPalmKnockbackWall` (`KnockbackType 523250140`). | 18 |
| `SearingDisplacement` (Ashka) | PreWait 0.2, then the target is recalculated; MinRange 4 / MaxRange 8; Duration lerp 0.425-0.55. | 44 |
| `SpiritGuideRecastMoveBuff`, `SoulTransferRecastMoveBuff` | Travel to a moving object (the guide or soul projectile). `TargetPosition` is re-sent several times, and the path doesn't follow the fixed-target formula (1/22 clean). The Duration lerp holds. | 23 |
| `PortalBuff` | 1 s PreWait, `SimulateStartPosition False`, syncs `StartPosition, DashObjectId, DashAge`, and IgnoreWalls in Pre and Post phases. | 16 |
| `MirrorImageMoveBuff`, `SunriseFly` | PreWait 0.3 / 0.7 with target recalculation. SunriseFly `IsReturnTrip` makes a two-leg trip (16 diverged). | 20, 26 |
| `ThunderClap`, `ThunderSlam`, `LawBringerLeap` | `MaxRange 0`: an in-place hop. No LockRotations (ThunderClap). Collision flags stay 87. | 44 |
| `RootClawKnockback` | Pull, `LerpBetweenCurves` with synced `LerpFactor`; distances 0-2.5. Only 2/18 fit. | 18 |
| `Knockback <- SeismicShock` on ArenaDummy | 1.6 s, about 2 m, plus Unhittable/Immaterial/HudInvisible on the target. Dummies sync `Position` at 0.01 precision. | 19 |
| `Knockback <- EvilClutch / ElectricShield` | Pull toward the owner, with Duration varying by distance. | 41 |

## 8. Tick algorithm for the component (summary)

```
walking (per executed client command c, dt_c):
    target = input * MovementSpeed;   v += clampLen(target - v, (Acceleration - Friction) * dt_c)   # inferred blend
    if input == 0: v -= min(|v|, Friction*dt_c) * v̂
    pos = SolveSlideCollision(pos, pos + v*dt_c, MapCollisionRadius, ignore = 511 & ~CollisionFlags)
    send x,y (if changed), Velocity, InputDirection, LastCommandTime = c.time

displacement spawn (tick S) [Dash | TravelBuff | Knockback]:
    newest displacement on the target replaces the older one (remove the older one this tick, empty payload)
    Dash:   D = UseMinRange ? clamp(|cursor-P|, DashMinRange, Range) : Range;  Duration = UseMinRange ? C.Duration*D/Range : C.Duration
    Travel: if CalculateTargetOnSpawn: D = clamp(|cursor-P|, MinRange, MaxRange)   else recompute at PreWait end
            Duration = UseDistanceFraction ? lerp(MinDuration, C.Duration, clamp01((D-MinRange)/(MaxRange-MinRange))) : C.Duration
    Knock:  TargetPosition = P + pushDir * source.KnockbackRange; Duration = source.KnockbackDuration
    set character flags from (Pre)Options (Unhittable->IsUnHitable, Immaterial->IsImmaterial, Interrupted->IsInterrupted,
        LockRotations->IsRotationImpaired, IgnoreWalls->CollisionFlags=HighBlock); IsTravelling; Dash/Knock: IsMovementControlled
    send TargetPosition, Duration, (Direction), Target, Owner, Team, AbilityType, ServerCreateTime; re-send on S+1
each tick k > S:
    age = worldAge - PreWaitTime; if age <= 0: hold
    (on the first tick after PreWait with CalculateTargetOnSpawn=False: recompute target + Duration, send TargetPosition/Direction/Duration)
    f = Curve(clamp01(age/Duration));  desired = P0 + (TP-P0)*f
    pos = mapCollide(pos, pos + desired - desiredPrev)          # slide for knockback (verified); dash wall response unresolved
    dash contact -> ForcedStop=True, StoppedAge=age (hold pose) | MoltenFist-style: remove with hit payload
    if age >= Duration + PostWaitTime (Knockback: Duration): remove (payload -1194366619 if DestroyAfterDuration), clear flags
```

## 9. Open questions

1. Dash wall response: slide, stop or the Dash's own `MapCollisionRadius`. Exact replay does not match yet (§4.3).
2. Knockback distance spread (±0.3 m around `KnockbackRange`) and the exact push direction source (§6.1).
3. What switches `Friction` between 20 and 30, and the exact acceleration blend on turns (§2).
4. Body-vs-body collision between characters (`PhysicsCollision`, `DynamicSpatialCollision.SolvePosition`), which
   accounts for the remaining shortened walking and knockback steps.
5. Effect of the `Invulnerable`, `InvisibleHud` and `InvisibleModel` options (no synced character state changes).
6. Moving-target travels (SpiritGuide/SoulTransfer recast), RootClaw lerped curves, and SunriseFly's return leg.
7. The `NetworkMovement` component tail beyond `x, y` (being decoded in `Net/`). It may carry the interpolation
   `From/To` data that clients use. None of the `From/To*` states appear in the state table.
