# Projectile component: behavioural spec (retail v410)

Status 2026-11-29. Evidence: every projectile-family object in the five v410 recordings that the
release index covers (2,750 objects: 1,475 attributed releases plus 1,275 spawns the index leaves out,
such as Fire Storm missiles, Trick Shot pairs, Pixie bolts, bounces and duplicates).

| Artifact | Path |
| --- | --- |
| Tracks (one JSON line per object) | `outputs/Data host - v410 projectile tracks.jsonl` |
| Counts per object type and removal class | `outputs/Data host - v410 projectile tracks summary.json` |
| Every measurement quoted below | `outputs/Data host - v410 projectile rule checks.json` (`measurements`, `simulation`, `secondary`) |
| Rebuild everything | `specs/tools/run_projectile_tracks.ps1` |
| Entry decoder (all state names, full-precision vectors, actor transform) | `specs/tools/ProjectileTrace.cs` -> `dataserver/bin/ProjectileTrace.exe` |
| Family and constant resolution from `DumpGameplay` JSON | `specs/tools/projectile_family.py` |
| Extraction / measurements / reference simulator / secondary checks | `projectile_tracks.py`, `projectile_measure.py`, `projectile_sim_check.py`, `projectile_extra.py` |

Labels: **verified (N)** means the rule reproduces N replay objects, with residuals given. **Inferred** means it fits
the data but the data can't single it out. **Unknown** means the data doesn't settle it.

## 0. What the wire carries (read this first)

* Only fields with `SyncType All` are transmitted. For template `Projectile` these are `Direction, StartPosition,
  Range, ReflectTime, SpellCollisionRadius, MapCollisionRadius, CollisionFlags`, plus the inherited `Owner, Team,
  AbilityType, ServerCreateTime, OriginalOwner, ModifiedAge, IsUnHitable`. **`Position`, `LastPosition`, `Duration`,
  `Radius`, `TargetPosition`, `CharacterTargetHit`, `IsReflected`, `IsReflectable`, `IsConsumable`, `ChargeupFraction`
  and `Age` are `SyncType None` and never appear in a replay.** The client extrapolates the position from the synced
  start, direction, range and creation time. So the tracks hold the spawn table, every later change to a synced
  field, the removal payload, and every character's pose on every tick of the flight (`characterTrack`). No
  per-tick projectile position exists to compare against. Position rules are checked through their consequences:
  the removal tick, the removal class, the hit target and the wall point.
* Spawn table (verified 2,623 Projectile objects): `Range, StartPosition, Direction, OriginalOwner, Team, ServerCreateTime,
  Owner, AbilityType`, plus any object-specific `All` states with non-default values (`Targets`, `TargetsChilled`,
  `IsEmpowered`, `Health`...). Fields that still equal the descriptor default are omitted (for example
  `SpellCollisionRadius`, `MapCollisionRadius`, `CollisionFlags`).
* About 1,960 objects (72%) re-send the full spawn table on the next tick (spawn+1) with identical values. Later
  entries usually carry no fields at all (the entity is listed with an empty state table), or carry `ModifiedAge`
  (263 objects), `Targets` or `HasHit`. A redirect sends `Direction, StartPosition, ReflectTime` and also `Owner, Team`
  when the owner changes.
* Each projectile entry ends with a single component-presence bit set to `1` and no transform payload. Actors put
  their `x, y` transform there. Projectiles have none.
* Precision: `StartPosition`, `Direction`, `TargetPosition` and `AimDirection` are quantized to 0.01, and
  `ServerCreateTime` and `ReflectTime` to 0.01 s. `Direction` is **not** unit length on the wire (median |d| = 0.993).
  The server keeps a unit vector internally and the quantization happens only on the wire. All geometric residuals
  below sit at this 0.01 level.

## 1. Clock

* **Rule:** the server tick is about 30 Hz, but simulation time comes from the world clock in each snapshot header
  (`millis`, 22 bits). Consecutive snapshots differ by 34 ms (88-90% of ticks), 33 or 35 ms, with rare 2-4 ms ticks.
  The mean is 33.52-34.24 ms per recording. **Age = world millis(now) - world millis(spawn tick).** The spawn tick
  has age 0. To reproduce a replay tick for tick, step with the recorded per-tick dt. A fixed 1/30 s step drifts by
  about 0.5 ms per tick and flips range-end ticks. *Verified:* the typed flight time in the removal payload equals
  this world-clock age within ±1 ms (millisecond quantization) for **2,392/2,392** non-redirected Projectile and
  Bouncing removals that carry it. The only exceptions are the bounce-delay cases in §8.
* Existing host code: `StockAshkaCombat` advances `(tick-StartTick)*Speed/30` and reports `distance/Speed` as the
  flight time. **Replays contradict both.** Flight time is the tick-quantized world age at the removal tick, never
  a sub-tick contact time.

## 2. Spawn

* **Position (verified ~2,000 owner-cast objects in 25 types; residual p95 ≤ 0.012 = quantization):**
  `StartPosition = ownerPos(spawn tick) + dir * SpawnOffset.y + right(dir) * SpawnOffset.x`, where
  `right(d) = (d.y, -d.x)`. `ownerPos` is the owner's transform as sent in the **same** snapshot that spawns the
  projectile, which is the post-movement position of the release tick. Using the previous tick's pose fits about
  as well, because owners barely move at release: the median offset error is 0.003 either way. `SpawnOffset` is
  `(side, forward)`. Fireball's `(0.1, 0.3)` gives side residual median -0.001 and forward +0.005. Host code
  (`StockAshkaCombat.Launch`, `TeamArenaFrostBolt`, `TeamArenaSoulBolt`) uses the same formula. **Confirmed.**
* **Synced `Range` = constant `Range - SpawnOffset.y`** (verified 2,606/2,641; the 35 exceptions are all
  `GrandConjuration`/`GrandConjurationDuplicate`, §10). So the flight covers `Range - forward offset` from
  `StartPosition`, and the far end stays `Range` from the owner. Host code does the same. **Confirmed.**
* **Initial direction (inferred):** `Direction` matches the owner's synced `AimDirection` on the spawn tick to a
  median of -0.5° to -1.8° and a p95 of 2-8° per type. Both values are 0.01-quantized and the aim is smoothed, so the
  exact source (cursor or aim position at release) can't be pinned down from the wire. Use the cast's aim direction,
  normalized, at release time.
* Spawn tick = the release tick in the attributed index (1,475/1,475 matched by entity and tick).

## 3. Motion

* **Rule (verified):** `pos(age) = StartPosition + dir * Range * PositionCurve(age / Duration)` with
  `Duration = Range / Speed`. `Range` is the synced value; `Speed` and `PositionCurve` are constants. The curve is a
  Unity AnimationCurve: Hermite keys `(X, Y, InSlope, OutSlope)`, clamped outside [0, 1] (`Pre/PostInfinity = 8`).
  The template curve `9b7e69d7...` is linear, so for most objects this reduces to `Start + dir * Speed * age`.
  The spawn tick does not move (age 0). Every later tick moves by the world-clock dt, with no partial first step.
* Non-linear curves in v410 data: `SeismicShock` and `LawBringerProjectile` use keys (0,0,out 2) and (1,1,in 0),
  i.e. `2u - u^2`. With the curve they reproduce 16/16 and 5/5 hits, and 9/9 and 3/3 range ends. A linear model
  leaves up to 2.2 m of residual. **Verified (33).** `PolarBarrierProjectileAlt` has its own curve too, but its end
  is bespoke (§10).
* `TrickShot*`/`StackedDeck*` add a lateral `SidePositionCurve`, which is not part of the template (§10).

## 4. End of flight (range)

* **Rule (verified 1,088/1,088 range-end removals, no exception):** on each tick k > spawn, after the collision test,
  if `age(k) >= Duration` the object is removed **on tick k**. No non-redirected projectile outlived that tick in
  2,639 scored objects ("after" = 0). The travel at removal overshoots `Range` by 0.006-0.86 m
  (`age*Speed - Range`), so the tick-quantized age isn't clamped. Collision on the final tick runs against the
  segment clamped at the curve end (curve clamps at 1). 33 hits land on the final tick.
* Payload `{elapsedSeconds: age(k), missFlag(-1913042087): true}`. `DestroyAtEnd` is `True` on every observed
  object. `False` is never exercised in v410 data: **unknown**.

## 5. Character collision

Reference simulator `projectile_sim_check.py`, variant `auto_swept_poseT-1`.

* **Test (verified):** on tick k (spawn+1 onward), take the swept segment `pos(age(k-1)) -> pos(age(k))`. A
  character c is in contact if `segmentDistance(c.pose(k-1)) <= Radius + c.SpellCollisionRadius`. `Radius` is the
  projectile's **`Radius` state default**, which is not synced and not `SpellCollisionRadius`. The character
  radius is its `SpellCollisionRadius` state (Igniter 0.55, Swordmaster 0.6, ...). **The character pose is the one
  from the previous snapshot (k-1)**, which means projectiles step before characters move. The nearest contact
  along the segment wins.
* Generic straight set (20 types: Fireball, FireballSecond, FireStormProjectile, Splinter, ToxicBolt, StormMace,
  Smite x3, DireThorns, SeismicShock, LawBringer, BlazeFireballProjectileHeavy, PanicFlask, CrescentGale, CannonShot,
  EntanglingRoots, SpiritGuide, SoulTransfer, GrandConjuration): **hits 346/357 reproduce tick and target; range ends
  536/543; no wall, blocked or guide removal is predicted early.** Two types outside the set also behave the same way: IceLance
  31/36 hits (it declares `PiercingProjectile=True`, see §10) and MalevolentSpirit's first leg 13/14 hits. The residuals are mostly ±1 tick at the contact boundary, which is what
  0.01-quantized direction and start would produce, plus a handful with unexplained statuses.
* Discriminating evidence on the generic set (hits matched / 357):
  * swept 346 vs end-point only 342;
  * character pose at k-1: 346, at k: 280;
  * `Radius` 346 vs `SpellCollisionRadius` 326 (SeismicShock 16 vs 12, Smite3 15 vs 12);
  * testing the spawn tick too: 339, plus 4 blocked removals predicted early. **The spawn tick is not tested.**
* Host code: `StockAshkaCombat` uses `SpellCollisionRadius`, which happens to equal `Radius` for Fireball, so it is
  correct only there. `TeamArenaSoulBolt` uses `SpellCollisionRadius`, which approximates the priority radius (§10).
  `TeamArenaFrostBolt` and `TeamArenaTrickShot` use `Radius`. **That matches the generic rule.**
* **Candidate filter (verified):** the owner is never a candidate. Enemies only (owner `Team` differs) for every
  type without the `PriorityCollision` component: matches 346/357, against 327/357 with allies included and 68 false
  range-end hits. Skip characters with `IsDead` or **`IsUnHitable`**: dead previous-round champions keep a body with
  `IsUnHitable, IsImmaterial`. Skipping only `IsDead` drops range ends to 402/543. `IsImmaterial` alone does not
  exempt a character (skipping it too gives 343 vs 346). How `ProjectileCollisionFilter (739545666 32)` and
  `DefaultCategoryFilter` map to these flags is **inferred**, not decoded.
* **Non-character targets (verified as consistent, not simulated):** 193 hits in the generic set name a `Target` that
  isn't a champion (orbs, pets, barriers, mirror images, cannons). The tracks hold only champion poses. The simulator
  never predicts a character contact before such a removal.
* **Removal timing:** the projectile is removed in the same snapshot as the contact tick. The payload carries
  `{Target, elapsedSeconds = age(k)}`. The target's health changes in that same snapshot: enemies drop on tick k
  (588 of 647 hits; 57 unchanged because of shields or immunity) and allies rise on tick k (188 heals).
  `CharacterTargetHit` is server-only.
* `PiercingProjectile=True` (`DivineShieldProjectile`, `SlicingWindsProjectile`) and bespoke pierce
  (`GrandConjuration`): the projectile continues, then goes at range end with `{pierceTarget(-1157246415): last target,
  pierceCount(1661145854): n, elapsedSeconds}`. 34/34 pierce removals fall exactly on the range-end tick. Per-target
  hit ticks are not on the wire (`Targets` list changes are). **Verified** for timing, **unknown** for the order of
  hits within a tick.

## 6. Map collision

* **Rule (verified 111/113 wall removals):** the wall is detected on the tick whose swept segment reaches it. The
  payload wall point lies between `pos(k-1)` and `pos(k)` along the path (within 0.05). Payload
  `{wallFlag(-6723727): true, wallPoint(262886846): Vector2, wallNormal(-1404948945): Vector2}` (normal present
  111/113). **No elapsed time.** `MapCollisionRadius` (0.1 template, 0.2-0.3 on some objects, synced only when not
  default) is the radius for the wall sweep. Host code places the point at
  `center + dir*wallDistance - normal*MapCollisionRadius`. The lateral wall-point offsets up to 0.45 seen here come
  mostly from curved Trick Shots. **Inferred** for straight shots, since the arena geometry wasn't replayed.
* `DestroyOnMapCollision=False` (`GrandConjuration`): the projectile reflects off the wall instead of being removed
  (§7). Removals with `DestroyOnMapCollision=True`: 108 before range end and 0 after.

## 7. Spell collision, blocking and reflection

* **Blocked (verified as consistent, 57):** `{blockedFlagA(1826388739), blockedFlagB(2083703273), blockedBy(-1242974177):
  entity}`. The blocker is mostly a non-projectile object (barriers, walls, Thorn roots). Five were blocked by the
  `PolarBarrierProjectileAlt` projectile. No elapsed time. `SpellCollisionRadius` (synced, default 0.3) and
  `CanBeDestroyedBySpells` govern this. The blocker geometry isn't in the tracks: **unknown** beyond timing.
* **Redirect / reflect (15 objects; inferred):** one update carries `Direction`, `StartPosition` (the redirect point)
  and `ReflectTime`, plus `Owner, Team` when an enemy reflects it. Examples: Trick Shots reflected by the enemy, and
  `GrandConjuration` off walls. Age restarts at the redirect, with the same `Range` and `Duration`: the final
  `elapsedSeconds` is measured from the redirect, not from the spawn. Measured from the tick of the update,
  `elapsedSeconds` is 34 ms or 68 ms longer. The redirect happens one or two ticks before the snapshot that first
  shows it, or the age is set to the remainder of that tick. **Unknown which.** `ReflectTime` holds the age at the
  redirect (0.03-0.40 s).

## 8. BouncingProjectile (MalevolentSpirit)

* The first leg follows the Projectile rules (13/14 hits, 9/10 range ends).
* The bounce object `MalevolentSpiritSecond` spawns with `FiredFrom = <hit target>, IsDelayingBounce = true`. It
  waits for 6 ticks (`BounceDelay 0.2 s`, measured 0.204 s). During that wait `ServerCreateTime` is re-sent every
  tick, keeping age at 0. Then `IsDelayingBounce=false` and the new `StartPosition` and `Direction` arrive.
  `elapsedSeconds = worldAge - 0.204 s` (9/9). **Verified** for timing. Bounce target selection
  (`BounceTargetingRange 6`, `MaximumHits 3`) is **unknown**: it takes 16 objects, all hits.

## 9. AOEProjectile (HealingPotion, 71) and CurveProjectile (AegisOfValor, 9)

* AOE: wire fields are `StartPosition, TargetPosition, LifeTime, Team, Owner, AbilityType, ServerCreateTime`. There is
  no `Direction` or `Range`. **`LifeTime = |TargetPosition - StartPosition| / Speed`** (verified 71/71, |err| < 0.01).
  Removal has no payload and comes 0, 1 or 2 ticks after the first tick with age >= LifeTime (31/8/32). The extra
  delay is **unknown**: a splash or minimum lifetime is likely.
* CurveProjectile (Aegis of Valor): wire `LifeTime (= MaxLifeTime 0.7), TargetPosition, Direction, CurveTarget,
  ...`. `Direction` is re-sent every tick. Removal is `guideContact` (returned to the owner) or blocked. The motion
  is **unknown** (9 objects).
* `CurveProjectile2`: **no v410 observations** in these recordings.

## 10. Per-object exceptions (tracks that don't follow the generic rule)

| Object(s) | Deviation | Evidence |
| --- | --- | --- |
| `TrickShotLeft/Right`, `DuplicateTrickShotLeft/Right`, `TrickShotSingleProjectile`, `StackedDeckLeft/Right/Projectile` | `SidePositionCurve` adds a lateral offset of ±4·u(1-u)(1-2u) (as `TeamArenaTrickShot` models it), and the objects carry the `PriorityCollision` component. Under the straight rule, hits reproduce only 110/176 and 114/151. | sim per type |
| `DuplicateTrickShot*`, `StackedDeckLeft/Right`, `TrickShotSingleProjectile`, `GrandConjurationDuplicate`, `MalevolentSpiritSecond`, `SoulBoltPixie` | Spawn origin is not the owner (mirror image, deck card, pixie, bounce target). Owner-relative spawn residual is 0.5-8 m. | spawnPerType |
| `SoulBolt`, `SoulBoltPixie` (`PriorityCollision`) | Hits allies and enemies. Allies collide at `PriorityCollisionRadius 0.35`, enemies at `Radius 0.25`: SoulBolt hits go from 117/145 to 136/145. The priority filter (`739545666 8512`) and `OwnerCollisionRadius` aren't modeled. | sim `priorityRadiusAllies` |
| `GrandConjuration`, `GrandConjurationDuplicate` | Synced Range 11.5 ≠ 10.5 - 0.5, perhaps from a battlerite. Bespoke pierce payload. Wall reflection (`DestroyOnMapCollision False`). | 35 objects |
| `DivineShieldProjectile`, `SlicingWindsProjectile` | Piercing: removal at range end with pierce payload. | 34/34 |
| `IceLance` | Declares `PiercingProjectile=True` but is consumed by its first champion hit, with a plain `Target` payload (42 hits, 0 pierce payloads). The non-piercing rule reproduces 31/36 hits and 20/20 range ends. The flag probably applies to something else, such as projectiles or chilled targets. | sim per type |
| `MalevolentSpiritSecond` | Bounce delay of 0.2 s with age held at 0. | 9/9 |
| `EntanglingRootsProjectile`, `SpiritGuide`, `AegisOfValor` | Contact with the guide target ends the flight with `{guideContact(-613507725)}` and no elapsed time. | 38 |
| `PolarBarrierProjectileAlt` | `Living` projectile (Health, `StopAge 0.5`, `CanHitDuration 0.9`). Removal payload keys are not in the table above ("other", 6). | 8 |
| `CannonShot` | Owner is not a champion (no spawn data); 26/28 hits are on non-characters. | 28 |
| `HealingPotion` | AOE removal is 0-2 ticks after LifeTime. | 71 |

## 11. Removal payload keys (untyped destruction table)

`-2094430326 Target` (name recovered with `StunShared.MurMurHash3.Hash("Target")`), `-845891075` elapsed flight
seconds (float), `-1913042087` range-end flag, `-6723727` wall flag, `262886846` wall point, `-1404948945` wall normal,
`-1157246415` pierce target, `1661145854` pierce count (byte), `-613507725` guide contact, `1826388739` and `2083703273`
blocked flags, `-1242974177` blocker entity. The other names don't match any `Gameplay.go.bin` state or constant
name. Seen only on Aegis and PolarBarrier: `1995663007`, `-19607970`.

## 12. Tick algorithm for the component (summary)

```
on spawn (tick S): StartPosition = owner.pos + R(dir)*SpawnOffset; Range = C.Range - SpawnOffset.y;
                   Duration = Range/Speed; age = 0; send spawn table (and re-send it on S+1)
each tick k > S (before characters move):
    age = (millis[k] - millis[S|redirect]) / 1000          # bounce: held at 0 while IsDelayingBounce
    a = pos(prevAge), b = pos(age)   with pos(t) = Start + dir*Range*Curve(min(t/Duration,1))
    contacts = characters c != owner, enemy (or priority rule), !IsDead, !IsUnHitable,
               pose from tick k-1, segDist(a,b,c) <= Radius + c.SpellCollisionRadius
               + wall sweep with MapCollisionRadius + spell-collision objects (SpellCollisionRadius)
    nearest contact along a->b: remove now, payload by kind (Target+elapsed | wall | blocked | guide)
             piercing: record target, continue
    else if age >= Duration: remove now, payload {elapsed=age, missFlag} (piercing: pierceTarget/pierceCount)
```

## 13. Open questions

1. The exact spell-collision geometry against blockers, and the reflect sub-tick timing (§7).
2. The extra delay in `AOEProjectile` removal. Curve motion for CurveProjectile/2 (only 9 objects, 0 for CurveProjectile2).
3. Decoding the collision filter enums against flags (`IsUnHitable` vs category bits).
4. The ±1-tick residuals (11 hits, 7 range ends in the generic set). Quantization explains the size but hasn't been
   confirmed. A replay using the server's unquantized aim would settle it.
