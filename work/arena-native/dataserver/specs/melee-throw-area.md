# Melee, Throw and AreaObject components: behavioural spec (retail v410)

Status 2026-11-29. Evidence: every Melee, Throw, AreaObject, PBAoE and Beam object in the five v410 recordings
that the release index covers. That is 1,802 objects: 996 Melee, 658 Throw, 94 AreaObject, 37 PBAoE and 17 Beam.
1,671 are attributed releases and 131 are spawns the index leaves out (areas spawned by throws, Parry
counterattacks, Mirror Image throws, Aegis in-air throws). No `SingleTarget` object occurs in these recordings.
Only 17 Melee, 15 Throw, 6 AreaObject, 3 PBAoE and 1 Beam type are exercised. They come from 10 champions:
Raigon, Sirius, Freya, Ulric, Thorn, Alysia, Lucie, Ashka, Zander and Poloma.

| Artifact | Path |
| --- | --- |
| Tracks (one JSON line per object, per-tick character poses with aim, aim length, health, shield and flags) | `outputs/Data host - v410 melee throw area tracks.jsonl` |
| Counts per object type, removal classes and removal payload keys | `outputs/Data host - v410 melee throw area tracks summary.json` |
| Every measurement quoted below | `outputs/Data host - v410 melee throw area rule checks.json` (`melee`, `throw`, `area`) |
| Rebuild everything | `specs/tools/mta/run_mta.ps1` |
| Family and constant resolution | `specs/tools/mta/mta_family.py` (reuses `projectile_family.py`) |
| Extraction | `mta_tracks.py` + `mta_process.py` (a copy of `projectile_tracks.process` with extended poses, so the projectile tool is unchanged); decoder `ProjectileTrace.exe` |
| Retail geometry front end | `MtaGeom.cs` -> `bin/MtaGeom.exe`: `GeometryMath.CircleVsCone`, `CircleVsThickLine`, `AimAssistance.GetValidPositionAlongLine`, `SpatialMapCollision.MovingCircleInCollision`, `StaticCollisionSolver.CheckCircleCollision/PointInsideMap` on the arena `.clg` |
| Rule measurements | `mta_melee.py`, `mta_throw.py`, `mta_area.py` |

Labels follow `projectile.md`. **Verified (N)** means the rule reproduces N replay objects, with residuals given.
**Inferred** means it fits but the data can't single it out. **Unknown** means the data doesn't settle it.
Ages use the world-snapshot clock (`projectile.md` §1): age(k) = millis(k) - millis(spawn tick).

## 0. What the wire carries

| Template | `SyncType All` fields (plus inherited `Owner, Team, AbilityType, ServerCreateTime`) | Not on the wire |
| --- | --- | --- |
| Melee 71616007 | `TargetsHit` (list of entity ids) | `Position`, `Direction`, `TargetsWhoNegated` |
| Throw 497338452 | `StartPosition, TargetPosition, Duration, MapCollisionRadius, SpellCollisionRadius` | `Direction`, `MaxRange`, `MinRange`, `AllowSelfCast`, position in flight |
| AreaObject 274893508 | `Position, StartPosition, Radius, InnerRadius, IsUnHitable, SpellCollisionRadius` | `Direction` (line areas override it to All), `TargetsInArea`, all `Ticks` states |
| PBAoE 1903675547 | `Position, Direction` | `Targets`, `Triggered` |
| Beam 1736439303 (a Channeling Buff) | `Target, Duration, Direction, Stacks, ChannelForceComplete` | hits |

* Fields equal to the descriptor default are omitted, as for projectiles. The full spawn table is re-sent on spawn+1,
  and later entries are empty except for real changes. Examples: Beam `Direction` every tick while it rotates.
  `TargetsHit` never changes after the spawn tick.
* Character fields used below (`SyncType All`): `x, y` transform, `AimDirection`, `AimDirectionOffset`, `AimLength`,
  `AimLengthOffset` (0.01-quantized), `Health`, `Shield`, `IsDead`, `IsUnHitable`, `IsImmaterial`.
* **No Melee, Throw, AreaObject (except Ticks areas) or PBAoE removal carries a payload.** Ticks areas
  (ColdSnapArea, DeadRootsLineArea, InfernalDisplacementLineArea) end with `{-1711836732: 1}` (58/58). Beam (a Buff)
  ends with `{-1335249111: 0, -436697301: 1}` (16/17).
* Client presentation scripts confirm the field semantics (IL in `MergedUnity.dll`, state hashes via
  `StunShared.MurMurHash3`). `#f.#Bt` (Melee.Spawn) copies the owner's `Position` into the melee `Position` and the
  owner's **`AimDirectionOffset`** into `Direction`. It builds its collision mask from `CollideWithEnemies` and
  `CollideWithAllies`, then plays `HitEffect` on every `TargetsHit` entry. `#f.#Uc` (Throw) does the following:
  when `SpawnPointReference` is set, `StartPosition = owner.Position`; `Direction = normalize(TargetPosition - StartPosition)`;
  `Update` destroys the object locally once `Age > Duration`.

## 1. Melee

Rule list (scored on 789 Melee objects with an owner pose and no non-character target. The 207 objects whose
`TargetsHit` names an orb, pet or invulnerable dummy are excluded, as for projectiles).

| # | Rule | Status |
| --- | --- | --- |
| M1 | Spawn tick = release tick. `Position = owner pos at the spawn tick` (post-movement), `Direction = owner.AimDirectionOffset at the spawn tick` | verified (the shape fit below, plus client IL) |
| M2 | **Hit test runs once, on the spawn tick.** `TargetsHit` is complete in the spawn snapshot and never changes later. | verified 578/578 non-empty lists |
| M3 | Damage lands in the spawn snapshot. | verified 348/374 hit characters (+1..+3 ticks: 3; no change: 23, shields or immunity) |
| M4 | Cone: `GeometryMath.CircleVsCone(Position, Radius, Direction, Angle (full opening angle), target pos, target SpellCollisionRadius)` | verified 782/789 (365/371 non-empty) |
| M5 | Target poses are taken **from the previous snapshot (S-1)**: melee resolves before characters move, as projectiles do. | verified (S-1: 782, S: 762) |
| M6 | Candidates: enemies only (`CollideWithEnemies=True`, `CollideWithAllies=False` on all 75 Melee objects), not `IsDead`, not `IsUnHitable` | verified (enemyAlive without the IsUnHitable check: 696 with 92 false hits; enemies with any flags: 652; allies included: 579) |
| M7 | Non-`AreaMelee` hits **one** target; `AreaMelee=True` hits every candidate | verified (single: 782 vs all: 776, 11 false hits vs 5). All 3 multi-entry lists are AreaMelee (ChargedStrike x2, HammerOfJusticeCharged). |
| M8 | Single-target choice: candidates inside the inner cone (`InnerAngle` 10°, same test) win, then nearest by distance | inferred 9/10 multi-candidate cases (nearest: 6/10, smallest perpendicular offset: 8/10, smallest angle: 7/10) |
| M9 | Removal on the first tick k > S with age(k) >= `MeleeLifeTime` (0.3 → spawn+9; 0.25 → +8; 0 → +1, never on the spawn tick). Hits do not end the object. | verified 996/996 |
| M10 | `UseLineCollision=True`: `CircleVsThickLine(target, r, Position, Position + Direction*Range, thickness = Width, flatA = true)` | inferred (RootClawThird 9/9 hits, 13/13 scored; any length >= 3 with thickness 0.5 fits) |

Discriminating evidence (one axis at a time around the best variant, matches/789, non-empty hits matched/371):

| Variant | match | hitMatch | false hits | missed hits |
| --- | --- | --- | --- | --- |
| best: owner S, `AimDirectionOffset` S, targets S-1, full angle, + target radius, enemy alive hittable, single | 782 | 365 | 5 | 6 |
| owner pose S-1 | 775 | 360 | 8 | 11 |
| `AimDirection` instead of `AimDirectionOffset` | 779 | 363 | 6 | 8 |
| aim from S-1 | 777 | 361 | 5 | 10 |
| target pose S | 762 | 345 | 6 | 25 |
| `Angle` as half angle | 759 | 354 | 21 | 16 |
| centre only (no target radius) | 646 | 229 | 2 | 142 |
| Radius ±0.15 | 750 / 748 | 337 / 356 | 5 / 26 | 25 / 6 |
| Angle ±10° | 768 / 770 | 355 / 357 | 4 / 6 | 7 / 5 |

* Radius is pinned tightly. Angle is pinned only to about ±10°, which fits the template data (90, 140, 170, 60).
  `GeometryMath.CircleVsCone` treats the angle as the full opening angle (retail probe) and grows the sector by the
  target circle.
* **Existing per-ability findings generalize.** `TeamArenaSword`/`TeamArenaHammer` use `StockBakkoCombat.SectorHit` with
  `degrees/2` (full-angle semantics), `Radius` + body radius, and enemies only. All of that matches. Their "nearest by
  distance" pick is contradicted in 4 of 10 multi-candidate cases (M8). `compare_ulric_hammers.py` scored 73/113
  with 35 unknown. The generic rule scores HammerOfJustice/Second/Charged 87/88. Melee should read
  `AimDirectionOffset`, not `AimDirection`.
* Not exercised: `CollideWithAllies`, `IsGrip` pull motion (RootClawThird `MaxPull 1.5`, `GripReleaseRange 4`),
  `UseKnockback`, and `TargetsWhoNegated` (counters). The knockback itself is covered by the shared knockback evidence
  (`outputs/Battlerite - v410 shared knockback encounters.json`).

## 2. Throw

| # | Rule | Status |
| --- | --- | --- |
| T1 | Spawn tick = release tick. `StartPosition = owner pos at the spawn tick` (`SpawnPointReference=True`) | verified 580 owner-cast objects, residual median 0.008, p95 0.012-0.013 (quantization). Previous-tick pose: p95 up to 0.25 |
| T2 | `TargetPosition = StartPosition + unit(AimDirection(S)) * clamp(AimLength(S), MinRange, MaxRange)`. Throws use `AimDirection`/`AimLength`, **not** the `*Offset` pair that Melee uses. | verified 598/600 (length within 0.03; direction error median 0.2°, p90 < 1°). The `*Offset` pair: median length error 0.1-0.6 m, direction 2-21° |
| T3 | No wall clamp along the path: throws fly over walls. In 20 throws a `MovingCircleInCollision` wall lies on the path, and all 20 keep the unclamped target. | verified (20) |
| T4 | Target validity: `AimAssistance.GetValidPositionAlongLine(start, target, MapCollisionRadiusCheckSize=0.01, MaxRange, ...)` moved the target in 2 cases (VolcanoEruption, ±0.006). Both raw targets fail only on the `SpawnBlock` flag. 63 other raw targets also fail on `SpawnBlock` yet were not moved. So the call is right only if the spawn barriers are toggled per round phase (`StaticCollisionSolver.ToggleCollision`). | inferred (2 clamps reproduced; the round-phase gating isn't checked) |
| T5 | `Duration` (synced) = `TimeUntilHitMax` = `TimeUntilHitMin` for every observed type. `TimeUntilHit = 0` (MirrorImageThrow, ThePrestigeThrow) leaves `Duration` at its default (not sent). | verified 630/630 + 28 |
| T6 | How `Duration` depends on distance when `TimeUntilHitMin != TimeUntilHitMax` (27 non-FFA objects, e.g. BearTrapThrow 0.2/0.3, BubbleBarrierThrow 0/0.4, ChronofluxThrow 0.1/0.3) | unknown: no v410 observation |
| T7 | Landing = removal on the **first tick with age >= Duration**; with Duration 0 that is spawn+1 | verified 658/658 (630 + 28) |
| T8 | Landing effects resolve in the removal snapshot: circle at `TargetPosition` of radius `Radius + target SpellCollisionRadius`, target poses from S-1 | verified (table below) |
| T9 | An object named by `ObjectType`/`SpellToCreate`/`AreaSpell` spawns on the landing tick at `TargetPosition`, with the same owner | verified ColdSnapArea 48/48 and CripplingGoo 7/7 at offset 0.00; FireWallLine 26/29 (see exceptions) |
| T10 | Who is affected: per object (Damage → enemies; Healing → self + allies; ColdSnap also shields self and allies through its rite hooks). The mapping from the filter enums (`ThrowDestroyCollisionFilter 739545666 8768`, `DefaultCategoryFilter`) to flags isn't decoded. | inferred |

Landing effects (T8). The table counts characters on the removal tick that are alive and not `IsUnHitable`.
"changed" means Health or Shield moved on the removal tick, and edge = distance − Radius − target radius.

| Throw | relation | changed, inside | changed, outside | unchanged, inside | unchanged, outside | changed outside with Radius only |
| --- | --- | --- | --- | --- | --- | --- |
| VolcanoEruption (Damage 20) | enemy | 26 | 0 | 0 | 124 | 12 |
| ColdSnapThrow (Damage 18) | enemy | 22 | 1 | 0 | 59 | 7 |
| LunarStrike | enemy | 26 | 3 | 0 | 84 | 14 |
| LesserLunarStrike | enemy | 9 | 2 | 8 | 84 | 7 |
| Sunlight (Healing 14) | self / ally | 119 / 49 | 0 / 1 | 29 / 24 | 41 / 93 | 4 / 9 |
| HolyLight (Healing 14) | self / ally | 34 / 29 | 1 / 0 | 21 / 12 | 22 / 29 | 3 / 6 |
| Sunlight, HolyLight | enemy | 0 | 9, 0 | 5, 4 | 329, 123 | - |

"Unchanged, inside" for heals is consistent with full-health targets (healing can't show). For enemies it means
shields or immunity. Damage lands on R+0. Other ticks are noise from other sources.

## 3. AreaObject, PBAoE, Beam

| # | Rule | Status |
| --- | --- | --- |
| A1 | Spawned by a throw: `Position = throw.TargetPosition`, spawn tick = the throw's removal tick | verified 55 (ColdSnapArea, CripplingGoo) |
| A2 | Spawned by an ability with no throw (DeadRootsLineArea, InfernalDisplacementLineArea): `Position = owner pos at spawn`. Line areas also send `StartPosition` and `Direction` | verified 10 (residual ≤ 0.012) |
| A3 | Areas without `Ticks` and `DestroyAfterDuration=True` (FireWallLine 2.8, CripplingGoo 6, AncestralSpirit 2): removal on the first tick with age >= `Duration` | verified 35/36 (CripplingGoo: one +1 tick) |
| A4 | **`Ticks` component** (TickCount N, Duration D, linear `TickCurve`, `TickOnImpact=False`, `DestroyAfterTicks=True`): pulse i (1..N) fires on the first tick k with **age(k+1) >= i·D/N**, one tick earlier than the plain age rule. The object is removed on the N-th pulse tick with payload `{-1711836732: 1}`. So interval = Duration/TickCount, there is no pulse at age 0, and the last pulse coincides with removal. | verified: removal 58/58 (plain age rule: 0/58); inside-enemy damage on predicted pulse ticks 56, one tick off 4, elsewhere 14 (plain rule: 1 / 57 / 16) |
| A5 | Pulse shape: circle `dist(pose(k-1), Position) <= Radius + target SpellCollisionRadius`. Line areas: capsule around the segment | inferred (ColdSnapArea enemies inside damaged on pulse ticks 15/26, 14/23, 9/18, 5/13, 4/13; the circle radius synced as `Radius 2.09`) |
| A6 | FireWallLine geometry: the Throw sends `Position01/02 = TargetPosition ± perp(aim) · Range(2.5)`. The line area's `StartPosition = TargetPosition` (centre), `Position = Position01`, `Direction` = the line direction. The burn is applied through `BuffType 26` with `TriggerTimer 0.5`. First enemy damage comes at spawn+2 (6 of 8 inside). | inferred (26) |
| A7 | PBAoE: `Position = owner pos at the spawn tick` (35/37 ≤ 0.013), `Direction` = owner `AimDirection` sent unquantized (median 0.2°). The impact resolves on **spawn+1** with `ImpactDelay 0` (SoulDrain: 10/16 inside enemies damaged and 7/11 owners healed on +1, none on +0). Removal on the first tick with age >= `Lingering` (0.25 → +8). | verified 37/37 removal; impact tick verified 11 objects |
| A8 | Beam (AstralBeamBuff): a Channeling buff on the owner (`Target = Owner`). `Direction` is re-sent each tick (turns at `ChannelRotationSpeed 1.35`). Removal on the first tick with age >= `Duration 2.5` when not interrupted (10/17). Earlier removals keep the same payload. Hit test (`Length 10`, `Radius 0.4`, `CheckInterval`, `IncludeAllies`) not measured. | partial |

* `InnerRadius` is synced equal to `Radius` on ColdSnapArea (2.09). `CripplingGoo` declares `Radius 3.5` and
  `InnerRadius 3` as state defaults; they aren't sent.
* Existing host code: `TeamArenaFlashFreeze` uses `Radius + body radius` (matches T8/A5). Its pulse schedule should
  use A4: the first pulse on tick 14, not 15, and removal on tick 73 after the area spawns.

## 4. Per-object exceptions

| Object(s) | Deviation | Evidence |
| --- | --- | --- |
| `ParryCounterattack` (unattributed, spawned by Parry) | 2 of 11 hit targets sit 68-71° off aim with `Angle 90`. The direction is probably toward the attacker, not the aim. | `melee.misses` |
| `RootClaw`, `RootClawSecond` | `MeleeLifeTime 0`: removed on spawn+1 | 86/86 |
| `RootClawThird` | `UseLineCollision`, `IsGrip`, `MeleeLifeTime 0.25` (removal +8); line test M10; pull not analysed | 29 |
| `ChargedStrike`, `HammerOfJusticeCharged` (`AreaMelee=True`) | Multi-target (M7) | 51 |
| `SlicingWinds` | Melee that also fires `CastProjectile` (the piercing projectile in `projectile.md`) | 14 |
| `MirrorImageThrow` | `StartPosition = TargetPosition` = the clone spawn point (6.5 m from the owner), `MaxRange 0`, `TimeUntilHit 0`: no `Duration` sent, removed on spawn+1, `CreateObject MirrorImage` | 20 |
| `ThePrestigeThrow` | `TimeUntilHit 0`, `MinRange 2`, removed on spawn+1 | 8 |
| `FireWall` | `StartPosition` sync `None` (not sent); sends `Position01/02`. 3 of 29 (all with target x < -18, near the west edge) spawned no `FireWallLine` | 29 |
| `SheepTrick` | `StartPosition` sync `None`, `IsDuplicate` synced. Landing polymorph not scored | 23 |
| `AegisOfValorInAirSpell` | Owner is not a champion pose, so there's no spawn check; removal follows T7 | 6 |
| `VolcanoEruption` | 2 targets moved by `GetValidPositionAlongLine` (T4) | 2 |
| `HolyLight`, `Sunlight` | One spawn residual each of 0.65 / 1.0 m (owner displaced on the release tick) | 2 of 268 |
| `CripplingGoo` | Throw `ImpactDamage` on landing, then damage every ~15 ticks from its debuff, not from area pulses. One removal +1 tick | 7 |
| `AncestralSpirit` | `CustomCollisionCheck`. The owner's health drops every ~7.5 ticks while it lives. Not modelled (3 objects) | 3 |
| Ticks areas | Pulses one tick early relative to the age rule (A4) | 58 |

## 5. Tick algorithm (summary)

```
Melee, on release tick S:
    pos = owner.pos(S); dir = unit(owner.AimDirectionOffset(S))
    cand = enemies c (not owner team), !IsDead, !IsUnHitable, pose c.pos(S-1),
           CircleVsCone(pos, Radius, dir, Angle, c.pos, c.SpellCollisionRadius)       (UseLineCollision: CircleVsThickLine(c.pos, r, pos, pos+dir*Range, Width, true))
    hits = AreaMelee ? cand : first(cand ordered by [inside InnerAngle cone first, then distance])
    apply effects now; TargetsHit = hits (sent in the spawn snapshot)
    remove on first k > S with age(k) >= MeleeLifeTime
Throw, on release tick S:
    Start = owner.pos(S); raw = Start + unit(owner.AimDirection(S)) * clamp(owner.AimLength(S), MinRange, MaxRange)
    Target = AimAssistance.GetValidPositionAlongLine(Start, raw, MapCollisionRadiusCheckSize, MaxRange, ...)  # round-phase collision flags; no clamp on path walls
    Duration = TimeUntilHit (Min==Max in all champion data observed)
    on first k > S with age(k) >= Duration: remove; resolve circle Radius + c.SpellCollisionRadius at Target (poses k-1);
        spawn ObjectType/SpellToCreate/AreaSpell at Target on the same tick
AreaObject with Ticks: pulse i on first k with age(k+1) >= i*Duration/TickCount; remove on pulse N, payload {-1711836732:1}
AreaObject without Ticks: remove on first k with age(k) >= Duration
PBAoE: Position = owner.pos(S); impact at S+1; remove on first k with age(k) >= Lingering
```

## 6. Open questions

1. How `Duration` is interpolated for Throws with `TimeUntilHitMin != Max` (T6). No v410 observation.
2. Round-phase gating of `SpawnBlock` in the target validity check (T4). Check it against round-start ticks.
3. Melee single-target ordering (M8) rests on 10 cases. `DynamicSpatialDetection.OverlappingClosestCone` with a sort
   point is the retail candidate, but no fixed sort point fits better than the inner-cone rule.
4. Collision filter enums (`DefaultCategoryFilter`, `ThrowDestroyCollisionFilter`, `AreaObjectCollisionFilter`) mapped
   to the ally, enemy and self choices. They're observed per object, not decoded.
5. Beam hit cadence (`CheckInterval`) and line-area capsule extent (FireWallLine, DeadRoots), and the grip pull motion.
6. Why Ticks areas run one tick ahead: their own age may be advanced before the check, or the clock may start at
   creation inside the previous step. The data can't tell these apart, and both give the same ticks.
