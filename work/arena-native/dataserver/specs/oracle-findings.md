# Retail client oracle: exact rules for open questions

Date 2026-11-29, gameplay 410. Tools: `Oracle/` built by `build_oracle.ps1` (`-Index` regenerates `specs/oracle.md` and
`outputs/Data host - oracle index.json`; `-Probes` runs every `Oracle/Probe*.cs` and saves `Oracle/out/<probe>.out`).
**PROVEN** = a probe executes the retail function outside Unity. **CODE** = read from decompiled retail code, not executed.
**NOT FOUND** = no client code implements it (server-only logic, not shipped).

## How it works

- **Index** (`Oracle/OracleIndex.cs`): 41,878 method bodies in MergedShared + MergedUnity scanned. 5,994 read one of the 7,842
  Constant/State names (via `ldc.i4` MurMur hash or `ldstr`). 3,144 names are referenced by client code, 1,891 of them by a method
  that computes gameplay values. 181 methods reach UnityEngine. Per-name and per-method tables are in `specs/oracle.md` and the JSON.
- **Decompiler** (`Oracle/tools/Decompile.cs`): ICSharpCode.Decompiler 7.2 (NuGet; the build line is in the file header). It prints C#
  and marks every name hash as `/*Name*/`. This is how the rules below were read.
- **Headless retail world** (`Oracle/common/RetailWorld.cs`): a real `Gameplay.GameClient` that spawns real game objects whose states
  come from Gameplay.go.bin, so probes can call retail gameplay functions on real state tables. Three things make it work, none
  found before:
  - call `GameValue.InitializeConverters()` first;
  - pass the gameplay assembly to `GameDataInner.SetData`, wrapped in `LoadableTypesAssembly`, because `MergedUnity.GetTypes()`
    throws on 3 Mono-only structs;
  - create objects as local (`#vNb.#b::#x1b(false, …)`), with create data (`SpawnWith`).

  Also available: driving the game clock (`SetTime`), loading a `.clg` map into the core's solver (`LoadMap`), creating ability
  state tables (`StateSystem.#WYb`) and building `#Tcc` script handles. **IsServer is hard-coded false**, so server-gated branches
  cannot run.
- Other tools: `Oracle/tools/OracleData.cs` (`bin/OracleData.exe <root> <type regex> [name regex]`: resolved constants and
  states per type). Enum definitions are the files in `Battlerite/Enums/*.enum.sjson`, not in Gameplay.go.bin.

**Key discovery: the ability system, the input/locomotion step and the tick/channel components are shared code.** They contain
`if (IsServer)` branches, so the retail server ran this same code. Classes: `#f.#mY` (ability state machine), `#f.#JY`
(AbilityStateSystem), `#f.#Sk` (ability API), `#f.#fe`/`#f.#Zd` (input commands), `#vNb.#E7b` (movement command integrator),
`#f.#Vb` (Ticks), `#f.#Rb` (Channeling), `#f.#pp` (spatial query filters).

## Per question

### 1. Charge recharge rule (cast-pipeline R9, battlerites "0.64/0.68/0.79"): FOUND, PROVEN (`ProbeAbilityTimers`)
- There is one recharge timer per ability (`ChargeCooldownEndTime`, an absolute game time). Timers do **not** run in parallel.
- **On release** (`#mY.#aY`, server): if `Cooldown > 0` and `Charges >= MaxCharges`, set the timer to
  `now + Cooldown*CooldownModifier + FFAtier - Cooldown*CooldownReductionFactor`. Then `Charges--`. A charge ability's cooldown does
  not include PostCastTime.
- **Every AbilityStateSystem update** (`#mY.#gY`): if `Charges == MaxCharges`, clear the timer. Otherwise, if the timer has expired
  and (`UpdateChargesWhileCast` or this ability is not the one casting), do `Charges++`, and restart the timer for a full
  `Cooldown` unless now full. The timer keeps running during a cast; only the increment waits.
- **Reductions**:
  - `#Sk.#Ak(ability, s)` takes s seconds off the running charge timer. It clamps so at least 0.1 s remains, with no carry-over.
    If less than 0.1 s is left it does nothing. On a non-charge ability it reduces `CooldownEndTime` the same way.
  - `#Sk.#yk(ability, f)` takes the fraction f of the total remaining time (`Cooldown*(missing-1) + timer`) off the timer.
  - Neither is called by client code. The server's `CooldownBooster` must call one of them.
- **Probe**: Sunlight (5.5 s, 3 charges), casts at ticks 0/27/54. Plain: charges return at 165/330/495. With `#Ak` 0.8 s per hit
  and one hit per cast, the first return is at tick 93. With `#yk` 0.8, charges return within 37 ticks, which the measured
  5-cast spans (198/230/332) rule out. Sequential + `#Ak` explains `minSpan4` (106/131/123 ticks) with about 2.4 heal hits per
  window (0.8/0.5/0.8 s boosts). The gate's "parallel" fit was compensating for undercounted boosts: it used energy-gain ticks as a
  proxy for heal hits.
- **Adopt in**: `Cast/AbilitySystem` (`ChargesSequential = true`). The booster should use the `#Ak` semantics: reduce only the
  running timer, keep 0.1 s, no carry-over. Re-run the cast gate charges check with per-target heal hits.

### 2. GCD and post-cast queueing (R6, open Q3): FOUND, PROVEN for the GCD countdown
- **GCD**: on release (server), `GlobalCooldownLeft = ability.GlobalCooldown`. An interrupt (`#4X`) also sets it. It counts down by dt
  on each AbilityStateSystem update, floored at 0 (`#VX`). The gate is `GlobalCooldownLeft > 0 && !IgnoreGlobalCooldown`.
  Probe: 0.2 s takes **7** updates of 1/30 s, because the float accumulates. That is the cast gate's best fit, "release + 6 + 1".
- **Cooldown** (non-charge): `CooldownEndTime = now(release) + Cooldown*CooldownModifier + PostCastTime` (+FFA tier, minus
  `Cooldown*CooldownReductionFactor`). Measured as "PostEnd anchor", which matches the gate's chosen `CooldownAnchor.PostEnd`.
  A cooldown from interrupt is `min(Cooldown, InterruptCooldown)`, and only when the interrupt is flagged.
- **Cast check order** (`#mY.#WX`):
  1. ForceReleaseInputBetweenCast (client only)
  2. cooldown (or `IsSpellBlocked`)
  3. charges
  4. blessings
  5. current cast: blocked unless `InterruptLowerPrio` and higher `Priority`; blocked during post-cast unless `IgnorePostCasting`
  6. channel: blocked unless `InterruptChanneling`; `ChannelOptions & 0x4000` (interrupt by any cast) always allows it
  7. `IsInterrupted`
  8. GCD
  9. IsDisabled
  10. energy `>= EnergyCost` (cost is paid at release)
  11. swap cost
  12. hover target
  13. TryingToCast change (spell block)
  14. TimeScale 0
  15. slot disabled
- **Queue** (`#JY.#CY/#DY`, client side, AbilityStateSystem `EnableAbilityQueue True`):
  - A held key is queued when the block is one of: GCD, interrupted, spell-blocked; cooldown left `< QueueMinCooldown 0.1`;
    the current cast's remaining time `< QueueMinCastTime 0.25` (remaining = rest of the windup + PostCastTime unless
    `IgnorePostCasting`); the remaining channel time `< QueueMinChannelTime 0.25`.
  - Not queued: same slot or same ability group when the current cast is under 3 s, chargeup abilities, disabled slots.
  - Higher `Priority` replaces the queued slot; equal priority only on a fresh press.
  - A queued slot expires `QueueTimeout 0.25` s after the last press.
  - When the slot becomes castable, the client increments `WantsToCastCounter` and sends it in the next movement command
    (`#Xd` ints). The server takes it in `#fe.#Yd` and runs the same check.
- **Windup speed**: `CastTime` progress per frame is `dt * CastTime / max(0.001, CastTime - min(Latency, MaxLatencyCompensation 0.15))`,
  stretched so it never finishes before `LastAbilityFinishedTime + CastTime` (`#mY.#dY`). The server passes the character's
  `Latency`; the client passes 0. This is the likely source of the +0/+1/+2 tick jitter in R2.
- **Adopt in**: `Cast/AbilitySystem`: GCD = release + countdown, cooldown = release + Cooldown + Post, queue rules, latency
  compensation.

### 3. Locomotion integration (movement §2/§8 "inferred blend"): FOUND, PROVEN exactly (`ProbeLocomotion`)
- `#vNb.#E7b::#y7b` runs per input command, with dt = the command's duration (capped at 0.3 s, the excess moved into the start
  time). It runs on server and client. In single precision:
  - `speed` = MovementSpeed (server: the state value at the command time; 0 if `IsMovementImpaired`), times
    `clamp(factor, 0, 1)`. `factor` is the casting move fraction from `#fe.#Yd`, below. `accel` = state `Acceleration` (150).
  - `v0 = |v|`, then `v += input * accel * dt`, then `v1 = |v|`.
  - If `v1 > 0`:
    - if `v1 > speed && v0 > speed`, set `v1 = v0`;
    - `v1 -= Friction * dt`;
    - if `v1 > speed && v0 <= speed`, set `v1 = speed`; else if `v1 <= 0`, set `v1 = 0`;
    - `v = normalize(v) * v1`.
  - If not `IsTravelling`, `pos += v * dt`.
  - Then the body push (`DynamicSpatialCollision.SolvePosition`, skipped if `IsImmaterial`; re-checked against the map with
    radius + 0.0005).
  - Then `SolveSlideCollision` with ignore mask `~CollisionFlags | NPCBlocker|Ice|Bush|QuestZone|GloballyIgnored`. SpawnBlock is
    toggled by the command flag.
- Consequences:
  - Above the cap (for example a haste ending), speed decays by Friction per command instead of snapping.
  - Turning is not a blend: with the float rounding at `|v| == speed`, a 90° turn alternates 3.75/2.75 over a few commands.
- **Probe**: retail vs transcription max error 1e-6 over 20 commands (mixed dt 0.0333/0.0341, a turn, release). The spec blend is
  off by up to 1.5 u/s. Overspeed 5.2 to 4.2 in one command, impaired 3 to 2.
- **Adopt in**: `Movement` (walking). Replace the inferred blend with this function, or call `#E7b.#Ot` through RetailWorld-style
  reflection. The "Friction 20 vs 30" question: the state value is 30 (the Character state); 20 is the `NetworkMovement` constant.

### 3b. Champion-vs-champion body push (`DynamicSpatialCollision.SolvePosition`, movement §9 open question 4): FOUND, PROVEN exactly (`ProbeBodyPush`)
- `CollisionLibrary.DynamicSpatialCollision<T>.SolvePosition(entity, pos, radius, mass)`:
  - Single-pass simultaneous sum over every overlapping body in the spatial grid (self skipped via `entity.Equals(other.Entity)`, exact coincident `dist == 0` skipped, non-overlapping `rSum^2 < distSq` skipped).
  - For each overlap (`pen = dist - (radius + other.Radius) <= 0`):
    - If `other.Mass <= 0` (immovable, e.g., `Queen`, `ForestSanctuary`, `MrStumpy`): `factor = 1.0`.
    - Else: `ratio = mass / other.Mass`, `inv = 1 / ratio`, `factor = (inv / (inv + ratio)) / 2 = 0.5 * m2^2 / (m1^2 + m2^2)`. For equal masses (`Mass = 1` on all champions), **`factor = 0.25`** (25% of overlap per call, NOT 50%).
    - `offset += ((other.Position - pos) / dist) * pen * factor`; returns `pos + offset`.
- **Membership & filters (`#vNb.#b::#h3b` -> `#j3b` -> `#k3b`)**:
  - Added to `DynamicSpatialCollision` grid: every live entity with `PhysicsCollisionRadius` state and `!IsImmaterial`. **No team filter** (allies and enemies both collide), **no `IsTravelling` exclusion** (knockbacks are pushed), **no `IsHidden` exclusion** (stealth only skips collision because stealth buffs set `IsImmaterial = true`; dead champions are `IsImmaterial = true` on 339,381/339,381 v410+v409 ticks).
  - Pushed in end-of-frame `#b::#j3b`: every grid member with `Mass > 0` and `ControlledBy != UserId.Empty` (player champions), clamped against map walls (`CheckThickLineCollision`, ignore mask `424 = NPCBlocker|Ice|Bush|QuestZone`) to `CollisionPoint + CollisionNormal * (MapCollisionRadius + 0.0005f)`.
- **Cadence (both per-command and per-frame)**:
  - Per walking command (`#vNb.#E7b::#y7b` -> `#j3b`): calls `SolvePosition` against the grid built at the end of the **previous** tick (skipped if mover `IsImmaterial`), leaves `Velocity` untouched, then `#E7b::#i3b` runs `SolveSlideCollision`.
  - End of frame (`#vNb.#b::#h3b` -> `#j3b` -> `#k3b`): rebuilds the grid from post-move poses and runs `SolvePosition` simultaneously with the `MapCollisionRadius + 0.0005f` wall clamp.
- **Probe (`Oracle/ProbeBodyPush.cs`)**: retail vs transcription max error **0.0000000** across all 9 direct `SolvePosition` cases (equal/unequal/heavy/immovable mass, coincident, tangent, 3-body simultaneous) and **0.0000000** on `#vNb.#E7b::#Ot` walk command; all 7 `#vNb.#b` filter checks verified. On 1,006 v410 local-champion overlapping walking ticks (exact `FeelRecords` commands), per-command prev-grid + end-of-tick curr-grid drops median step error from **48.3 mm → 3.3 mm** (76.9% ≤ 1 cm vs 13.4% without push).
- **Adopt in**: `Movement/BodyPush.cs`, `Movement/MovementCore.cs` (`ClampPush`), `Movement/Locomotion.cs`, `Effects/Buffs.cs` (`ImmaterialBuffs`), `Sim/MatchSim.cs`.

### 4. Casting movement fraction (effects "MoveSpeedFractionCasting … unknown"): FOUND, PROVEN (`ProbeFormulas` §1)
- `#fe.#9d(prev, t, frac, in, dur, out)` with t = time since the cast command. Only for abilities with `CanMoveWhileCasting`
  and `frac > 0`; active from the WantsToCast command until `in + dur + out`.
  - If `t > in + dur`: `lerp(frac, 1, (t - in - dur) / out)`.
  - Else: `min(prev, lerp(frac, 1, max(0, 1 - t/in)))`. `dur` = `CastTime - in` when 0.
- The command factor is the minimum over `RecentlyCastAbilities`.
- Fireball (0.35, in 0.1, dur 0.35, out 0.1): 1, 0.675, 0.35 … 0.35, 0.675, 1.
- **Adopt in**: `Movement`/`Cast` (scales `speed` and `accel` in item 3).

### 5. Ticks schedule (effects B7 "2 percent short, unexplained"): FOUND, PROVEN (`ProbeTicks`)
- `#f.#Vb::#Tb`, looped by `Ticks.Update`:
  - interval `f = 1/TickCount`, or `1/(TickCount-1)` with `TickOnImpact`;
  - tick k fires when `TickCurve.Sample((Age + dt)/Duration) >= f*k` (TickOnImpact) or `>= f*(k+1)`;
  - TickCurve is linear for Barbs/Ignite. With `TickEndlessTime > 0` the trigger is `Age + dt + TickEndlessTime`;
  - on destroy with `LastTick` set, a missing last tick fires.
- **The `Age + dt` look-ahead plus the 34.1 ms world clock explain the "2% early" ticks.**
- Probe at dt 0.0341: Barbs [29,58,87,117] vs measured 29,58,88,117; Ignite [0,43,87,131] vs measured 0-1,44,88,132 (a constant
  +1 consistent with Health being observed a tick later).
- **Adopt in**: `Effects` (Ticks component). Applies to the Astral Beam tick schedule only if the beam carries Ticks; AstralBeamBuff
  has no TickCount, so its damage comes from the Beam per-frame hit event (item 6).

### 6. Astral Beam hit/exit and beam turning (Sirius kit "exits one tick late 11/29"): FOUND (CODE), turning PROVEN
- **Turning** (`#f.#Rb` Channeling Update, `UseChannelRotationSpeed`):
  - `Direction = MathHelper.RotateTowards(Direction, owner.AimDirectionOffset, dt*ChannelRotationSpeed, 0.025)`, frozen while the
    target is `IsInterrupted`;
  - a speed `>= 100` snaps.
  - AstralBeam 1.35 rad/s = 2.58° per 1/30 s frame; 90° takes 36 frames (probe).
- **Hits** (`#f.#ct` Beam Update):
  - every frame, a thick line from the owner's current `Position` to `Position + Direction*Length` (10), half-width `Radius` (0.4),
    filter `IsEnemy`;
  - with `IncludeAllies` the filter becomes None (all teams, owner excluded);
  - fires generic function -707609561 (Target, dt) per hit per frame.
  - The server applies damage/heal from that event. There is no enter/exit state: "exit" is the first frame the line misses.
    Late exits come from using the owner's Position after its own move and the direction after the rotation step, in script order.
- `InitialEnergyCost`/`EnergyCost` are server-side (not in client code).
- **Adopt in**: `Kits/Sirius` (Astral Beam). Rotate the direction with RotateTowards before the line test, and test from the
  owner's position as updated this frame.

### 7. Knockback input influence "g-formula" (movement §6.1 spread): FOUND, PROVEN (`ProbeFormulas` §3)
- `#f.#dc::#ac(knockback, factor, distance)`: `offset = InputDirection * (MovementSpeed*Duration*0.4 + distance*0.15) * factor`,
  clamped to length `0.5*distance`, then added to `TargetPosition`.
- Server-only caller. The factor is `KnockbackMoveFactor`: 0.1 on SeismicShock/TectonicShock debuffs, 0 elsewhere. The Knockback
  template has `AllowMovementInfluence False`.
- Probe: input (0,1), MS 3.75, Duration 0.3, distance 2.4 → +0.81. 1.6 s at MS 5.2 is capped at 1.0.
- **Motion** (`#dc.UpdatePosition`, CODE): `delta = curveLerp(Age/Duration) - curveLerp(PreviousAge/Duration)` (optional
  `LerpBetweenCurves` with LerpFactor), added to the target's **current** position, wall-clamped by `#b.#vm`. So walls shorten
  the path and do not shift later steps.
- **Adopt in**: `Movement/KnockbackRules` (apply only where `KnockbackMoveFactor > 0`). The general ±0.3 m spread is not input
  influence.

### 8. Collision filter enums and DivineShield DefaultCategoryFilter: FOUND, PROVEN (`ProbeFormulas` §4)
- `FilterOptions` (`Enums/FilterOptions.enum.sjson`), semantics from `#pp.#Dp`:

  | Flag | Value | Meaning |
  | --- | --- | --- |
  | CanBeOwner | 8 | the querying object itself may match |
  | IgnoreLineOfSight | 16 | otherwise the candidate's position must be visible from the query point; blocked by any map geometry except NPCBlocker/Cliff/Ice/Bush/QuestZone |
  | IsEnemy | 32 | team mask `~(1<<team)` |
  | IsAlly | 64 | team mask `1<<team`; both or neither means all teams |
  | InAllCategories | 128 | category must contain all filter bits |
  | NotOwner | 256 | excludes the object's Owner |
  | Healable | 512 | excludes ImmuneToHeals |
  | CanPickup | 1024 | excludes DisablePickUps |
  | IsReflectable | 2048 | |
  | IncludeUnHitable | 8192 | otherwise IsUnHitable is skipped |
  | InOwnerLineOfSight | 16384 | owner's VisionRange and LoS |
  | IsTargetable | 65536 | |
  | IgnoreImmaterial | 131072 | skips immaterial targets |
  | IgnoreGuardian / IsGuardian | 262144 / 524288 | |
  | IsOwner | 1048576 | |

  Client-only extra bits: 0x200000 include dead (otherwise dead are skipped), 0x400000 skip hidden, 0x800000 skip bots,
  0x2000000 team != 0.
- **Category filter**: when a query passes no category, the querying object's `DefaultCategoryFilter` is used. A candidate must
  declare `SpellCollisionCategory` and pass `(filter & category) != 0` (all bits with InAllCategories).
  `SpellCollisionCategory` flags: Character 1, Projectile 2, Breakable 4, General 8, Forcefield 16, Dash 32, AreaObject 64,
  BuffTarget 128, …
- **DivineShield**: filter 5 = Character|Breakable; 21 = Character|Breakable|Forcefield. So 21 also stops on forcefields
  (barriers), and 5 passes through them.
- Probe (team 1 owner): IsEnemy mask 0x…fffd, IsAlly 0x2. Self excluded unless CanBeOwner. IsUnHitable excluded unless 8192.
  IsImmaterial excluded only with 131072.
- `AreaObjectCollisionFilter 32` / `ProjectileCollisionFilter 32` = IsEnemy. `ThrowDestroyCollisionFilter 8768` =
  IncludeUnHitable|Healable|IsAlly.
- **Adopt in**: `Components/Projectile`, `Strikes` (targets), `Data/` (decode enums from `Battlerite/Enums`).

### 9. EvilClutch stop distance: PARTIAL (CODE)
- Hand (`#f.#vG`):
  - waits `PreWaitTime`;
  - each frame, if `|owner - pos| <= DespawnRange (0.5)` (checked **before** moving), destroy;
  - otherwise move `Speed * dt` toward the owner's current position.
- Ability movement stop (`#fe.#1d`, `StopCloseToEnemies` abilities): direction is zeroed when an enemy (`IsEnemy | IgnoreImmaterial`)
  lies in a cone of `StopConeAngle` (deg) and `StopDistance` (+ PhysicsCollisionRadius when `StopDistanceIncludeOwnerRadius`)
  along the move direction. `EvilClutchAbility` has `StopCloseToEnemies False`, so this does not apply to it.
- The pull distance `|owner - target| - IntededDistance` is server-only: **NOT FOUND**.

### 10. Not in client code (NOT FOUND)
- **Fire Wall line trigger**: FireWall/FireWallLine client scripts only orient and play effects (`#f.#hv/#iv`). The data has
  `MinimumReapplyDuration 0.5` and `ProjectileCategoryFilter 2`. The analogous client mirror is PlasmaWallLineArea (`#f.#6F`):
  `#no(Position01, Position02, Radius, IgnoreLineOfSight, ProjectileCategoryFilter)` each frame, which suggests the server line
  trigger is a thick-line query between the two end positions.
- **Molten Fist rebound target** (`MoltenFistLaunch` client only applies Height/animation).
- **Throw Duration when TimeUntilHitMin ≠ Max**: `TimeUntilHitMin/Max` are read by no client method; the client uses the synced
  `Duration`.
- **DivineShield heal-sequence restart**: not in the client.

## Which library adopts what

| Library | Adopt |
| --- | --- |
| Cast | 1 (sequential charges, `#Ak` booster), 2 (GCD countdown, cooldown + post, check order, queue, latency stretch) |
| Movement | 3 (exact locomotion), 4 (cast move fraction), 7 (input influence for KnockbackMoveFactor > 0; relative curve delta) |
| Effects | 5 (Ticks look-ahead schedule) |
| Components/Projectile, Strikes, Data | 8 (FilterOptions / SpellCollisionCategory semantics) |
| Kits/Sirius | 6 (beam RotateTowards + per-frame line) |
| Kits/Thorn | 9 (hand despawn check before move) |
