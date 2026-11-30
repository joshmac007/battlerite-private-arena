# Ability / cast pipeline spec (gameplay version 410)

Goal: one data-driven cast component that drives every ability's timing from the retail `Ability` template (id 23, 416 champion
objects). Status labels: **verified** (measured, residual stated), **inferred** (fits data, alternative not excluded),
**unknown** (not observable in the evidence, or measured and unexplained).

## 0. Evidence and method

- Retail data: `templates/DumpGameplay.exe` -> `Gameplay.go.bin` JSON; inheritance resolved with `tools/cast/gp_model.py` (own constant, else first
  BaseType depth first). The 416 set = coverage-map kit objects whose direct template is Ability (every one has Ability as ancestor; 20 also
  inherit component `AbilityWithCharges`; none inherit `Channeling`, `ChargedAbility` or `RecastBuff` - those are buffs/cast objects, see R8/R11).
- Replays: v410 original private matches `261124-053721`, `-055058`, `-060238`, `261126-032744` (the fifth indexed recording, `260623-093850`,
  is no longer on disk). 3969 attributed releases (cast-object spawn ticks, `outputs/Battlerite - v410 attributed original releases.json`) by 10
  champions, 95 (champion, ability) pairs, 65 abilities with at least 8 releases. World ticks are 30 Hz (world millis step 33.3-34).
- Per release the owner's Character entry is decoded with the shipped client reader (`combat/cast_trace.py` + `GraspCastTrace.exe`), forward-filled
  per tick (`tools/cast/replay_states.py`), and measured by `tools/cast/cast_measure.py`. Rules are derived by `cast_rules.py`, `cast_extra.py`,
  `chain_window.py`; results are in `tools/cast/reports/` (`cast_measure.json.gz` holds all 3969 rows).
- Replays contain no client input stream and no owner-only state for the recording player's cooldowns (Ability states are `None`/`LocalUser`
  sync, see section 3), so input latency, cooldown start and charge recharge are only bounded, never observed directly.

Conventions used by existing tools (all consistent with the data below):
- **release tick** = tick whose world snapshot spawns the cast object (`attributed_casts.py`). `compare_casts.py` aligns two traces at the first
  tick with `IsCasting=True` and `CastingAbilityType=ability` ("first cast flag") and at the release tick; `fireball_cast_timing.py` reports
  `fromFirstFlagTicks = release - firstFlag` (Fireball: 9, 115 of 117 cases).
- The cast clock first observed value is already one tick of progress, so the *virtual* start tick is `firstFlag - 1`.

## 1. Rule list and status

| # | Rule | Status |
|---|---|---|
| R1 | Cast start: Character gets `IsCasting`, `CastingAbilityType`, `CastingAbilityIsCasting` in one snapshot; the press tick itself is not visible | state change verified; press latency unknown |
| R2 | Windup length in ticks `T = ceil(30*CastTime) - 2` (+0/+1/+2 jitter); release on tick `start + T` | verified (3350 casts) |
| R2b | `CastingAbilityCastTime` is normalised progress `CastTime * k / T` (k = ticks since start), not wall seconds | verified (31 847 samples) |
| R3 | Post-cast: `IsPostCasting` from the release tick for `P = max(1, ceil(30*PostCastTime))` ticks; `IsCasting` stays true through it | verified (3962 casts) |
| R4 | Next cast cannot start before post-cast end (0.3-1.8% exceptions); buffered presses start at end+1/+2 | inferred |
| R5 | Cooldown length `Cooldown` s, started no later than release (cast start vs release not separable) | inferred (bound verified) |
| R6 | GlobalCooldown 0.2 s default | unknown (indistinguishable from post-cast) |
| R7 | Chains: `AbilityNext` is another Ability id; `CastingAbilityType` switches to it on a linked cast | link verified; reset window unknown |
| R8 | Chargeup (`ChargeupAbility`): no data. `ChargedAbility` character component (SolarEnergy, JusticeCharge): Rage=1 makes the slot press cast `ChargedAbilityType`; recharge RageTickTime 8 s after the charged release; PrismaticStrike +4 s per hit (2026-11-29, `ChargedAbilitySpec`) | charged selection verified (146/146 charged windups start with Rage=1; model 424/428 from fight start) |
| R9 | `AbilityWithCharges`: parallel per-charge timers of Cooldown, shortened by the character's `CooldownBooster` (Sunlight 0.8 s, HolyLight 0.5 s, HealingPotion 0.8 s per hit) (2026-11-29, `CooldownBoosterSpec`) | inferred (gate: 174 seeded charge violations sequential -> 20 parallel + booster) |
| R10 | Energy: cost subtracted on the release tick; ultimates cost 100; gain on hit | cost verified (180 of 198; 17 are one anomalous ability); gain inferred |
| R11 | Recast: RecastBuff spawns on release (Throw/Buff grant) or on hit, press window Duration, removed at the recast's post end or at age Duration+0.25 s when idle; channels: buff lives round(30*Duration) (-1 with DestroyAfterTicks), IsCasting NOT held (2026-11-29, `RecastSpec`, `AbilityDef.ChannelTicks`) | recast/channel timing verified; ResetCooldownOnRecast inferred |
| R12 | Movement during cast: linear speed ramp to `MoveSpeedFractionCasting` over `MoveSpeedFractionInDuration`; zero if `!CanMoveWhileCasting` | verified (shape), duration/out semantics inferred |
| R13 | Aim/turn | unknown |
| R14 | Interrupt/cancel | observed only (113 windups) |

## 2. Rules in detail

### R1 Input to cast start
- Rule: on the tick the server accepts the press, the owner Character's update carries `IsCasting=True`, `CastingAbilityType=<ability wire id>`,
  `CastingAbilityIsCasting=True`, `CastingAbilityCastTime=c1` (already one tick of progress). `IsPostCasting` and `CastingAbilityPostCastTime` are 0.
- Constants/states: Character `IsCasting, CastingAbilityType (wire index into NetworkStructure order = stock_types), CastingAbilityIsCasting,
  CastingAbilityCastTime`; Ability `InputPressedCounter, InputReleasedCounter, *AtLastCast, StartCasting` (server only, `None` sync), constants
  `CastMode` (199 of 416 = 2), `ForceReleaseInputBetweenCast` (121 set False), `MaxLatencyCompensation` (all 416 = 0.15), `WaitForServerCast` (all False).
- Evidence: the first-flag tick followed by release gives the T distribution in R2. Instant casts (CastTime 0.1) show 0-1 flag ticks (SearingDisplacement 42/44
  with none) so the whole cast can happen between two snapshots.
- Unknown: input timestamp, latency compensation. `MaxLatencyCompensation` is the only default-valued latency knob and the +0/+1/+2 tick spread in R2
  is the candidate for it (press phase within a tick), but this cannot be shown without input traces.

### R2 Windup (CastTime) and release
- Rule: let `s = firstFlag - 1`. Release tick = `s + T`, `T = ceil(30*CastTime) - 2 + j`, `j in {0,1,2}`. CastObject spawns on that tick; the same snapshot sets
  `CastingAbilityIsCasting=False`, `IsPostCasting=True`, `CastingAbilityIsPostCasting=True`, `CastingAbilityCastTime=0`, `AbilityCastCount += 1`.
- Evidence (CastTime 0.15-1.0, 3350 casts): residual `T - (ceil(30*CT)-2)`: 0: 2147 (64.1%), +1: 1028 (30.7%), +2: 156 (4.7%), 19 outliers (interrupted/late).
  Per CastTime modal T: 0.15->3, 0.2->4, 0.25->7, 0.3->8 (7 for SoulBolt/EvilClutch), 0.35->9, 0.4->10, 0.45->12, 0.5->13/14, 0.55->15, 0.6->16, 0.65->18, 0.7->19, 0.8->22, 1.0->28.
  `AbilityCastCount` increments by 1 on the release tick in 3930 of 3939 rows with the field present (9 stayed, 30 absent).
- The jitter is per cast, not per ability or per owner (e.g. Sunlight 13: 160, 14: 27); source unknown. A deterministic implementation can pick `j=0`
  (matches 64%) or `j=1` (matches 31% plus is never early); the client tolerates both because R2b renormalises.
- Caveat: abilities with CastTime <= 0.1 collapse to 0-1 flag ticks; use `T = max(0, ceil(30*CT)-2)`.

### R2b Cast-clock presentation
- `CastingAbilityCastTime` at tick `s+k` equals `CastTime*k/T` rounded to 0.01. This is why the existing hosts need per-ability `CastRate` fudge factors
  (Fireball 1.2, Spring 1.5, Clarity 1.8...): rate = `CastTime*30/T` (0.4 s over 10 ticks = 1.2; 0.1 over 2 ticks... = 1.5). Use the formula instead of a table.
- Evidence: clock_k - CT*k/T in 0.01 units: 0: 20118, +/-1: 8030, +/-2..3: 3290 (98.7% within 0.03), long tail below (interrupted/phase cases).
- Post clock: `CastingAbilityPostCastTime` at release+k is k/30 (0.03, 0.06, 0.10, 0.13...), error -0.01: 6721, 0: 16013, +0.01: 68. Rate 1.0, unlike the windup clock.
- Channel progress (Fire Storm) also advances 1/30 per tick (0.03, 0.06, 0.10...).

### R3 Post-cast
- Rule: `IsPostCasting=True` on the release tick and the next `P-1` ticks, `P = max(1, ceil(30*PostCastTime))`; on tick `release+P` `IsCasting`, `IsPostCasting`, 
  `CastingAbilityType`(->0), both clocks reset to 0. `IsCasting` is True while `IsPostCasting` is True.
- Constants: `PostCastTime` (261 of 416 differ from 0.2), `IgnorePostCasting` (143 True: ability may be cast during another's post-cast), `PostCastAnimation` (5).
- Evidence: 3885 of 3962 exact (98.1%); 49 shorter (-1..-8: cut by a following cast or stun), 28 longer (+1..+25: see R14).
- LawBringer PostCastTime 0 -> P=1 (one-tick flag): verified (9/9).

### R4 Back-to-back casts, queued input
- Next cast's first flag lands after `release+P`: only 1.8% (GCD-0 chain abilities) / 0.4% (others) start earlier (those are post-cast cancels, probably `IgnorePostCasting`
  or interrupt). Distribution of `firstFlag - (release+P)` for 1623 GCD>0 pairs: +1: 240, +2: 260, +3: 105, +4: 92, +6: 269 (the +6 cluster is the 0.2 s GCD from post end; see R6).
  The +1/+2 cluster (31%) is consistent with a press buffered during post-cast starting at the first legal tick. Status inferred.
- `ForceReleaseInputBetweenCast=False` (121 abilities) means holding the key re-fires; True requires key-up between casts. No input data: unknown.
- **Live presses arrive already client-queued (2026-11-30).** The retail client queues and sends, not the server
  (oracle-findings §2: `#JY.#CY/#DY` over `#mY.#WX`). A press is sent on the first frame the slot is castable while the key is held,
  or later from the client's single-slot queue when the block was queueable: GCD, interrupted/spell-blocked, cooldown left < 0.1 s,
  current cast left < 0.25 s, channel left < 0.25 s. The queue expires 0.25 s after the last held frame. A press is never queued
  while the same slot/ability group casts with a total under 3 s. The server intake (`CastModel.BufferTicks`) is unchanged; it only
  sees presses the client already decided to send. Offline drills emulate the client: `AbilitySystem.ClientIntake` and
  `DrillRunner` feed the sim at the client's send tick, and a press the client never sends is recorded as `Rejected (client:<reason>)`.

### R5 Cooldown
- Rule: cooldown length is the resolved `Cooldown` (392 of 416 non-default; `LevelBasedCooldown` 9 abilities picks by level; `MissCooldown` 0.5 on 11; `InterruptCooldown`
  1 s default, 0 on 4). Release-to-release gaps of the same ability never fall below `30*Cooldown - 6` ticks for 35 of 44 abilities with Cooldown >= 1.5 s and at least 5 gaps (min gap residuals
  -6..+7 for the tightest ones: Heavenly -1, Parry -1, SearingDisplacement +2, Spring +3, MoltenFist +5, DragonPalm +7, EntanglingRoots -6, EvilClutch +15).
- Not separable: cooldown start at cast start vs at release (the second cast's own windup T adds to a release gap in the second model; Entangling Roots T=19 with a -6 residual
  favours a start at or before cast start; Heavenly/Parry/Spring with T~1 cannot tell). The existing host `TeamArenaFlashFreeze.cs` sets `FlashReadyTick = release + Cooldown + Post`; the data
  above refutes `+Post` (Searing +2, Spring +3 with Post 6).
- Exceptions below the bound: Intervene, ThunderClap, SoulDrain, SpiritRift, ExtendedCelestialSplit (all have `EXAbility` != 0 or EnergyCost: EX variants are separate Ability ids sharing or not
  sharing cooldown via `EXSharedCooldown` False x62), VolcanoEruption (`LevelBasedCooldown` 9/8/7), charges (R9). Cooldown reduction from battlerites is unknown (equipped rites not decoded).
- `Cooldown`, `CooldownEndTime` are `LocalUser` synced (owner only), `CooldownBase`, `CooldownExcludingPostCast` are server-only. The original owner hotbars
  (`outputs/Battlerite - v410 original owner hotbars.json`) record bindings and grouping only, not cooldown values: unknown.

### R6 Global cooldown
- `GlobalCooldown`: 0.2 default, 98 abilities 0, `IgnoreGlobalCooldown` True on 136. If it counted from release, abilities with `P < 6` (Fireball P=3) could not start another cast before
  release+6, yet the first flag lands at release+4 (26 of 1601 pairs start at +1 from post end). A GCD that counts from cast start fits. Not separable from post-cast: unknown.

### R7 Chains (AbilityNext, AbilityResetTime)
- Each link is its own Ability object (`RootClaw -> RootClawSecond -> RootClawThird`, `SwordSlash -> Second`, Fireball -> FireballSecond ...). `AbilityNext` set on 59, `AbilityResetTime` on 75 (2 s x24, 1.2 s x13,
  0.7 s x12, 1 s x11). The Character's `CastingAbilityType` changes to the next link's wire id; the ability that wraps back to the first link is indistinguishable from a reset.
- Reset window tested on 1485 pairs where link and reset differ: "linked iff gap <= AbilityResetTime" classifies 70.6% right with the gap taken from release, 69.9% from post end, 72.3% from previous
  start, 73.0% release-to-release. No clock separates them, so other triggers matter (casting another slot, interrupt, upgrades). Status: unknown. Next steps: split the reset by "different slot cast between".

### R8 Chargeup, ChargedAbility
- `ChargeupAbility` 7 abilities, `ChargeupMinTime` 7 (0.4 x4, 0.1 x2, 0.8), `ChargeupManualRelease` none, `IsPrimaryChargedAbility` 1. `ChargedAbility` template (5 objects, bases RageTicker) holds
  `ChargedAbilityActive/Abort` (Active synced to all). No v410 original recording contains a Chargeup champion; the Crescent Strike / Hammer "Charged" variants are separate Ability ids with ordinary windups and the
  same R2/R3 timing. Unknown.

### R9 Charges (AbilityWithCharges)
- 20 abilities inherit it; `MaxCharges` 3 x6, 2 x5 (ConsumableCharges 3 default, never changed); `UpdateChargesWhileCast` True x6. States `Charges, MaxCharges, ChargeCooldownEndTime` are `LocalUser`.
- Observed (Sunlight, HolyLight, HealingPotion; MaxCharges 3, Cooldown 5.5/5.5/6): consecutive releases as close as 27/27/24 ticks, i.e. back to back limited by cast+post only; any 4 consecutive casts
  span at least 106/131/123 ticks, below `30*Cooldown` (165/165/180), so a charge returns before a full Cooldown elapses. Recharge period per charge, whether it starts on first spend, and whether progress
  carries over: unknown.

### R10 Energy, EX, ultimate
- Energy is a Character field (0..100). `EnergyCost` 120 abilities (25 x88, 100 x29, 50 x3), `IsUltimateAbility` 30, `IsUltimateFamilyAbility` 42, `EXAbility` 85 (id of the EX variant), `EXSharedCooldown` False x62,
  `SubtractEnergy` False x9.
- Evidence: Energy delta on the release tick equals `-EnergyCost` for 180 of 198 cost casts (25: Prismatic 27, FireWall 29, DragonPalm 18, ...; 100: Aegis 9, Avalanche 7, CripplingGoo 7, Prestige 8, DeadRoots 6 ...);
  energy before the cast was at least the cost every time (never negative, so gating is checked at cast start). Exceptions: AstralBeam constant 100 but -25 in 17 of 17 (cost modified by something not in the template), Ancestral Spirit -94 once.
  Cost is therefore applied at release, not at cast start (the tick before release shows no change).
- Gain: zero-cost casts show +5/+6 (+8 once) on the release tick for melee/instant-hit abilities (Astronomer 126 of 747, Thorn 67 of 240, Swordmaster 49, Ravener 72, Paladin 79): gain on hit. Magnitude per hit and
  non-instant sources are inferred only (gain happens when damage lands, not at release for projectiles).

### R11 Recast, channels, side effects
- Recast: Ability (e.g. `SpiritGuideAbility` 920831585, CastObject SpiritGuide) -> cast object carries `RecastBuff`, `RecastAbility`, `RecastDuration` (3 s), `RecastSlotId` 2 -> a second Ability
  (`SpiritGuideRecastAbility`, CastTime 0.1, Post 0.3, Cooldown 0) runs R2/R3 normally. 14 observed recasts at 12-51 ticks after the first release (all within the 90-tick window);
  9 other follow-ups did not recast. Expiry boundary, `ResetCooldownOnRecast`, `RemoveOnInterrupt`: unknown. RecastBuff states: `RecastOver, RecastSlotId, RecastAbility, DestroyDelay, AllowMultipleUse,
  ResetCooldownOnRecast, RemainingCooldown, RemoveOnInterrupt, IsEXRecast`.
- Channels: `Channeling` component (54 character objects, e.g. FireStormChannel via CastObject): `ChannelOptions, ChannelPostCast, UseChannelRotationSpeed, IgnoreInterruptType`, states `ChannelDuration,
  ChannelCurrentDuration, ChannelActive, ChannelIsInPostCast, ChannelForceComplete`. Fire Storm (CastTime 1.0): release T=28, the channel entity clears 44 ticks after release in 51 of 59 original casts, versus
  `Duration 1 s + ChannelPostCast 0.2 s = 36` ticks: the extra 8 ticks are unexplained (existing report `outputs/Ashka Fire Storm - v410 cast and channel clocks.json`). `InterruptChanneling` True on 171 abilities.
- 2026-11-29 resolution: the 44-tick channels are FireStormWildfireChannel (battlerite variant, Duration 1.5 s), not FireStormChannel (1.0 s, 29 ticks, 2/2).
  Channel buff lifetime = round(30*Duration), minus 1 with `Ticks.DestroyAfterTicks`; ChannelPostCast does not extend it. The owner's IsCasting/IsPostCasting/
  IsMovementImpaired clear at release + P as for any cast (54/56 Wildfire, 2/2 FireStorm, 2/2 SnowCone); no new cast starts while the channel lives.
- Recast windows (2026-11-29): RecastBuff fields RecastSlotId (0-based), RecastAbility, Duration; spawn at release (Lunatic 66/66) or on hit (SpiritGuide 20/25,
  Whiplash 17/17); used -> removed at the recast's post end (95/95); unused -> removed at age >= Duration + 0.25 s, delayed to the end of a cast in progress (9/9 + 4/4).
- Recast window triggers (2026-11-29, v409 replays, `RecastSpec`):
  - `AllowRecast False` on the cast object (FrogLeapRecast, DisplaceRecast, WujuReformFlyRecast, DragonPalmRecast, KineticEnergyTravel) = no window, although
    RecastAbility/RecastBuff are inherited from the base: FrogLeapRecast 0/162, DisplaceRecast 0/191 releases followed by a RecastBuff. A used recast never reopens itself.
  - TravelBuff (and Dash) grants open at the travel end, the first tick with age >= PreWaitTime + Duration (world clock): FrogLeap (0 + 0.55 s) at release + 17
    (208/208, 4 ticks before the object's removal: PostWaitTime), Displace (0.15 + 0.3 s) at release + 14 (211/211, the removal tick), JetPack/UTurnUpgrade at the
    travel removal (28-31 ticks; JetPack's distance-scaled duration is not modelled, Duration is used). Dash: WrathOfTheTigerDash and ElusiveStrikeCharged windows at the dash removal (inferred for Instinct/HopAndSkip).
  - Rite-enabled: a battlerite with AbilityType = source, a `RecastDuration` constant and no RecastBuff of its own enables the cast object's recast
    (SpearSlingerUpgrade -> Javelin's SpearSlingerJavelinAbility, Duration from the rite): Javelin without the rite 0/214 windows.
  - Recastable cast objects (Jumong SteadyShotRecast, BlackArrowRecast, RainOfArrowsRecast; `WeaponChargeThreshold 3`): the RecastBuff spawns on the release tick
    (118/118 at +0) for about a quarter of the releases. No synced state or buff carries the charge. Slot-1 (Hunting Arrow) champion hits since the previous window:
    >= 3 -> 37/46 open, < 3 -> 81/468; releases within 3 s of an earlier window open 36/53 (3-7 s: 15/61), so an unused window keeps the charge. Model (inferred,
    `CastModel.WeaponChargeGate`, off by default until the drill matrix seeds the charge with `AbilitySystem.SetWeaponCharge`): charge = slot-1 hits, open at the release
    when charge >= threshold, spent when the Recastable recast releases. Off = the old hit trigger.
  - Still open: Riposte (RecastBuff on the counter, Duration = the parry's remaining time 0.5-2 s; the library opens it at the release), TimeBenderRecastBuff
    (opens 0-99 ticks after TimeBender, 88 of ~200 casts never), QueenRecastBuff (215 missing; QueenAbility grants are bespoke).
- Other: `BreaksStealth` False x31, `IsOut` True x159, `IsHeavyAbility` x57, `UseBlessings` x9.

### R12 Movement during cast
- Rule: speed fraction ramps linearly from 1 to `f = MoveSpeedFractionCasting` over `MoveSpeedFractionInDuration` when the cast starts. If `CanMoveWhileCasting` is False the ability's own `f` still applies when
  data says so but the Character stops (fraction -> 0) within about 3-4 ticks. Median |Velocity|/(owner free run speed) by tick since start (n = casts):
  Fireball (f 0.35, in 0.1): .73 .47 .35 .35 (n 215); Smite Projectile (f 0.3, in 0.2): 1.0 .87 .77 .65 .53 .41 .30 (7 ticks = 0.2 s); EntanglingRoots (f 0.001, in 0.5): 1.0 .88 .86 .75 ... .06 at tick 14
  (0.47 s); IceLance (f 0.2, in 0.5) similar; SoulBolt (f 0.6): .66 flat; Sunlight (f 0.6, dur 1.0): .77 .78 .73 .64 .61 .60 .60; Splinter (f 0.2, in 0.1, out 0.15): .80 .54 .30 .14 .14; RootClaw (f 0.8, in 0.3): near 0.8-0.9;
  not-moving casts (Toxic, Volcano, Seismic, Panic Flask, Healing Potion, MoltenFist, ColdSnap...): .8 .5 .2 0 within 3 ticks.
- Evidence: 60 abilities with n >= 15 casts in `tools/cast/reports/cast_extra.json` (`movement`). Shape verified; the exact use of `MoveSpeedFractionDuration` (hold time after post?) and `OutDuration`
  (ramp back) is not resolved: inferred only (cast-time hold + out ramp after release).
- `CanMoveWhileCasting` True on 274 of 416; `MoveSpeedFractionCasting` non-default on 291 (1 x68, 0.5 x35, 0.8 x34, 0.6 x31); `MoveOptions` 48; own constants `CanMoveWhilePostCasting` (1), `MoveSpeedFractionPostCasting` (1).
  `MoveSpeedFractionInDuration` 134 non-default (0.3 x52), `OutDuration` 118, `Duration` 189. Character states `CommandMovementFraction`, `CommandCurrentMovementTime`, `CommandMovementFractionActive` are server-only.

### R13 Aim and turning
- `AimDirection` / `AimDirectionOffset` change on most casting ticks (15 923 of 17 004 Thorn entries carry AimDirection); `LockRotationDuringCast` is True for **no** ability, `StopCloseToEnemies` 61 (StopDistance 0.25, cone 45 deg).
  `RotationSpeedModification`, `RotationImpairedModification` exist as Ability states. Whether the aim at release or at start determines the cast object direction was not measured here (projectile spec covers direction): unknown.

### R14 Interrupt / cancel
- 113 windups ended without release (`AbilityCastCount` unchanged, no post-cast). After-state: `IsMovementImpaired=True` 56 + 17 (also controlled/travelling) + 4 + 1 + 7 (dead), `IsMovementControlled` only: 13+1,
  no CC flag: 12. Cancel happens at 0.1-0.9 of the windup length (ticks/CT-ticks histogram flat). Hence stun/knockback/dash both cancel; silence, counters and `InterruptOnDamage` (0 abilities) not distinguished.
  `CanInterruptOnMove` True x10, `Priority` (302 non-default: 1 x97, 4 x90, 3 x66, 2 x31), `InterruptLowerPrio` x152, `IgnoreInterrupted` x6, `IgnoreInterruptType` x30. `InterruptCooldown` default 1 s / 0 on 4 is the penalty cooldown after interrupt: unknown.
- Post-casts that run long (+1..+25 ticks, 28 casts): linked to stun/hit during post: unknown.

## 3. Wire: what the client is sent each tick
Character (owner and others, `SyncType All`) fields touched by a cast:

| tick | fields changed |
|---|---|
| start `s+1` | `IsCasting=T`, `CastingAbilityType=wire`, `CastingAbilityIsCasting=T`, `CastingAbilityCastTime=c1`; also `AimDirection(Offset)`, `Velocity`, `MovementSpeed` as usual |
| `s+k` | `CastingAbilityCastTime = CT*k/T` (rounded 0.01) |
| release | `CastingAbilityIsCasting=F`, `IsPostCasting=T`, `CastingAbilityIsPostCasting=T`, `CastingAbilityCastTime=0`, `AbilityCastCount+1`, `Energy` (cost), cast object spawned in same snapshot |
| release+k | `CastingAbilityPostCastTime = k/30` |
| release+P | `IsCasting=F`, `IsPostCasting=F`, `CastingAbilityIsPostCasting=F`, `CastingAbilityType=0`, `CastingAbilityPostCastTime=0` |
| interrupt | `IsCasting=F`, `CastingAbilityType=0`, clocks 0, `AbilityCastCount` unchanged, `IsMovementImpaired`/`Controlled` set by the CC |

Ability objects (child "ability system" entity) carry only `LocalUser`/`None` states (all 35+3 declared; none `All`): `Cooldown, CooldownEndTime, IsDisabled, IsHidden, Level, Charges, MaxCharges, ChargeCooldownEndTime,
IsComboAbility, IsEXAbility, AbilityGroupIndex, AbilityIndex` (owner-only); `Owner, StartCasting, Input*Counter, AbilityCastCounter, Cooldown{Base,ExcludingPostCast}, Command*` server-only.

States of Ability 23 (35) and AbilityWithCharges (3):

| state | type | sync | default |
|---|---|---|---|
| CastModifications | GameValueList | None | 0 |
| HoverId | GameObjectId | None | 0 0 |
| IsComboAbility | Bool | LocalUser | False |
| IsSpellBlocked | Bool | None | False |
| ComboModification | ModificationId | None | 0 0 |
| RotationSpeedModification | ModificationId | None | 0 0 |
| Effect / EffectVoiceAttack / EffectConditionBased | EffectState | None | 0 0 |
| IsDisabled | Bool | LocalUser | False |
| StartCasting | Bool | None | False |
| AbilityGroupIndex | Int | LocalUser | -1 |
| IsEXAbility | Bool | LocalUser | False |
| AbilityIndex | Int | LocalUser | 0 |
| Owner | GameObjectId | None | 0 0 |
| TimeUntilNextCooldownSCT | Float | None | 0 |
| ChargeupReleaseCounter, InputPressedCounter, InputReleasedCounter, InputPressedCounterAtLastCast, InputReleasedCounterAtLastCast | Int | None | 0 |
| LastAbilitySlotIndex | Int | None | -1 |
| Cooldown, CooldownEndTime | Float | LocalUser | 0 |
| IsHighlighted | Bool | None | False |
| AbilityCastCounter | Int | None | 0 |
| CommandMovementFraction | Float | None | 1 |
| CommandCurrentMovementTime | Float | None | 0 |
| CommandMovementFractionActive | Bool | None | False |
| IsHidden | Bool | LocalUser | False |
| RotationImpairedModification | ModificationId | None | 0 0 |
| CooldownExcludingPostCast, CooldownBase | Float | None | 0 |
| Level | Int | LocalUser | 0 |
| IsDebugAbility | Bool | None | False |
| Charges, MaxCharges (AbilityWithCharges) | Int | LocalUser | 0 |
| ChargeCooldownEndTime (AbilityWithCharges) | Float | LocalUser | 0 |

## 4. Ability constants: which rule reads them, how many of the 416 override the default

"Non-default" = the resolved value (own, else inherited) differs from the Ability template default shown. Generated by `tools/cast/ability_constants.py` (full JSON: `tools/cast/reports/ability_constants.json`).
Constants that matter for timing: CastTime (410), Cooldown (392), CastObject (416), PostCastTime (261), CanMoveWhileCasting (274), MoveSpeedFractionCasting (291) and its In/Out/Duration trio (134/118/189),
EnergyCost (120), EXAbility (85), IgnorePostCasting (143), IgnoreGlobalCooldown (136), GlobalCooldown (107), AbilityResetTime (75), AbilityNext (59), Priority (302), InterruptChanneling (171).
Never changed in the 416 (safe to ignore): `StopDistanceIncludeOwnerRadius, CanBeSpellBlocked, SwapCost, MaxLatencyCompensation, ChargeupManualRelease, InterruptOnDamage, DefaultInterrupt, SelfInterrupt,
AlwaysInterruptOnMove, LockRotationDuringCast, InterruptedByAnything, IsConsumableAbility, ConsumablePickupType, CastAnimationIsLooping, WaitForServerCast, IsLimitBreakAbility, Dismounts, ConsumableCharges, HoverFlags`.
Constants a champion ability declares that no template does: `MissCooldown` 11, `LevelBasedCooldown` 9, `InterruptOnMove` 2, `RealCooldown` 1, `MoveSpeedFractionPostCasting` 1, `CanMoveWhilePostCasting` 1, `CastEffectAlly/Enemy` 6,
`RotationSpeed` 13, `FFAOverrideAbilityTypeLevel` 42.

| constant | type | default | non-default / 416 | rule | common non-default values (count) |
|---|---|---|---:|---|---|
| EnergyCost | Float | 0 | 120 | R10 energy | 25 (88), 100 (29), 50 (3) |
| EXAbility | GameObjectTypeId | 0 | 85 | R10 energy | 1333545630 (4), 1082960778 (4), 1448095591 (4), 1783636229 (3) |
| EXSharedCooldown | Bool | True | 62 | R10 energy | False (62) |
| IsUltimateFamilyAbility | Bool | False | 42 | R10 energy | True (42) |
| IsUltimateAbility | Bool | False | 30 | R10 energy | True (30) |
| SubtractEnergy | Bool | True | 9 | R10 energy | False (9) |
| IsOut | Bool | False | 159 | R11 side effects | True (159) |
| IsHeavyAbility | Bool | False | 57 | R11 side effects | True (57) |
| BreaksStealth | Bool | True | 31 | R11 side effects | False (31) |
| UseBlessings | Bool | False | 9 | R11 side effects | True (9) |
| IsMountedAbility | Bool | False | 2 | R11 side effects | True (2) |
| IsUpgradeAbility | Bool | False | 1 | R11 side effects | True (1) |
| CanBeSpellBlocked | Bool | True | 0 | R11 side effects |  |
| Dismounts | Bool | True | 0 | R11 side effects |  |
| IsConsumableAbility | Bool | False | 0 | R11 side effects |  |
| IsLimitBreakAbility | Bool | False | 0 | R11 side effects |  |
| SwapCost | Int | 0 | 0 | R11 side effects |  |
| MoveSpeedFractionCasting | Float | 0 | 291 | R12 movement | 1 (68), 0.5 (35), 0.8 (34), 0.6 (31) |
| CanMoveWhileCasting | Bool | False | 274 | R12 movement | True (274) |
| MoveSpeedFractionDuration | Float | 0 | 189 | R12 movement | 0.3 (45), 0.2 (39), 0.4 (38), 0.35 (14) |
| MoveSpeedFractionInDuration | Float | 0.2 | 134 | R12 movement | 0.3 (52), 0.1 (44), 0.15 (11), 0 (9) |
| MoveSpeedFractionOutDuration | Float | 0.2 | 118 | R12 movement | 0.3 (47), 0.1 (34), 0 (14), 0.4 (7) |
| MoveOptions | EnumValue | -1093729460 4 | 48 | R12 movement | -1093729460 12 (33), -1093729460 2 (10), -1093729460 0 (5) |
| CanMoveWhilePostCasting | Bool | (none) | 1 | R12 movement | False (1) |
| MoveSpeedFractionPostCasting | Float | (none) | 1 | R12 movement | 0.5 (1) |
| StopCloseToEnemies | Bool | False | 61 | R13 aim | True (61) |
| StopConeAngle | Float | 120 | 61 | R13 aim | 45 (61) |
| StopDistance | Float | 0.2 | 61 | R13 aim | 0.25 (61) |
| LockRotationDuringCast | Bool | False | 0 | R13 aim |  |
| StopDistanceIncludeOwnerRadius | Bool | True | 0 | R13 aim |  |
| Priority | Int | 0 | 302 | R14 interrupt | 1 (97), 4 (90), 3 (66), 2 (31) |
| InterruptChanneling | Bool | False | 171 | R14 interrupt | True (171) |
| InterruptLowerPrio | Bool | False | 152 | R14 interrupt | True (152) |
| IgnoreInterruptType | EnumValue | -36889184 0 | 30 | R14 interrupt | -36889184 8 (20), -36889184 9 (9), -36889184 1 (1) |
| CanInterruptOnMove | Bool | False | 10 | R14 interrupt | True (10) |
| IgnoreInterrupted | Bool | False | 6 | R14 interrupt | True (6) |
| InterruptCooldown | Float | 1 | 4 | R14 interrupt | 0 (4) |
| InterruptOnMove | Bool | (none) | 2 | R14 interrupt | False (2) |
| AlwaysInterruptOnMove | Bool | False | 0 | R14 interrupt |  |
| DefaultInterrupt | EnumValue | -36889184 4 | 0 | R14 interrupt |  |
| InterruptOnDamage | Bool | False | 0 | R14 interrupt |  |
| InterruptedByAnything | Bool | False | 0 | R14 interrupt |  |
| SelfInterrupt | EnumValue | -36889184 8 | 0 | R14 interrupt |  |
| CastObject | GameObjectTypeId | 0 | 416 | R2 windup | 838548292 (3), 1287632814 (2), 2123050976 (2), 930103120 (2) |
| CastTime | Float | 1 | 410 | R2 windup | 0.1 (134), 0.3 (48), 0.2 (42), 0.4 (38) |
| PostCastTime | Float | 0.2 | 261 | R3 post-cast | 0.1 (86), 0.3 (62), 0.25 (25), 0.4 (23) |
| IgnorePostCasting | Bool | False | 143 | R3 post-cast | True (143) |
| CastMode | Int | 0 | 199 | R4 input | 2 (199) |
| ForceReleaseInputBetweenCast | Bool | True | 121 | R4 input | False (121) |
| ManualAbilityGroup | Int | 0 | 6 | R4 input | 1 (6) |
| MaxLatencyCompensation | Float | 0.15 | 0 | R4 input |  |
| WaitForServerCast | Bool | False | 0 | R4 input |  |
| Cooldown | Float | 10 | 392 | R5 cooldown | 0 (75), 8 (73), 1 (39), 9 (33) |
| MissCooldown | Float | (none) | 11 | R5 cooldown | 0.5 (11) |
| LevelBasedCooldown | GameValueList | (none) | 9 | R5 cooldown | 3|Float|4|Fl.. (2), 3|Float|9|Fl.. (2), 3|Float|14|F.. (2), 3|Float|8|Fl.. (1) |
| RealCooldown | Float | (none) | 1 | R5 cooldown | 9 (1) |
| IgnoreGlobalCooldown | Bool | False | 136 | R6 GCD | True (136) |
| GlobalCooldown | Float | 0.2 | 107 | R6 GCD | 0 (98), 0.1 (5), 0.3 (2), 0.4 (1) |
| AbilityResetTime | Float | 0 | 75 | R7 chain | 2 (24), 1.2 (13), 0.7 (12), 1 (11) |
| AbilityNext | GameObjectTypeId | 0 | 59 | R7 chain | 1183138650 (3), 771796668 (2), 900255186 (1), 1414514524 (1) |
| ChargeupAbility | Bool | False | 7 | R8 chargeup | True (7) |
| ChargeupMinTime | Float | 0 | 7 | R8 chargeup | 0.4 (4), 0.1 (2), 0.8 (1) |
| IsPrimaryChargedAbility | Bool | False | 1 | R8 chargeup | True (1) |
| ChargeupManualRelease | Bool | False | 0 | R8 chargeup |  |
| MaxCharges | Int | 0 | 11 | R9 charges | 3 (6), 2 (5) |
| UpdateChargesWhileCast | Bool | False | 6 | R9 charges | True (6) |
| ConsumableCharges | Int | 3 | 0 | R9 charges |  |
| HideCastBar | Bool | False | 108 | presentation | True (108) |
| DamageEffectType | EnumValue | 1760208226 0 | 252 | unmapped | 1760208226 10 (61), 1760208226 30 (42), 1760208226 31 (40), 1760208226 11 (31) |
| AimPreviewTypeId | GameObjectTypeId | 0 | 248 | unmapped | 1542970669 (64), 65234809 (45), 1657645143 (38), 1777979395 (15) |
| PlayVoice | Bool | True | 87 | unmapped | False (87) |
| CooldownSCTDelay | Float | 0.5 | 50 | unmapped | 1.5 (21), 1 (16), 0.8 (6), 2 (6) |
| AimPreviewCastObjectOverride | GameObjectTypeId | 0 | 44 | unmapped | 723695169 (2), 1118501513 (2), 1959257042 (2), 2136337560 (2) |
| FFAOverrideAbilityTypeLevel | GameObjectTypeId | (none) | 42 | unmapped | 2031258179 (4), 1973670146 (3), 1007578494 (3), 1643112648 (2) |
| DamageEffectTypeSecondary | EnumValue | 1760208226 0 | 34 | unmapped | 0 0 (12), 1760208226 30 (11), 1760208226 11 (5), 1760208226 31 (4) |
| PlayVoiceInPostCast | Bool | True | 27 | unmapped | False (27) |
| ResistanceType | EnumValue | -1249214942 0 | 25 | unmapped | -1249214942 1 (13), -1249214942 2 (12) |
| CooldownSCTFirstDelay | Float | 1 | 24 | unmapped | 1.5 (21), 2 (3) |
| AbilityTags | EnumValue | -740442811 0 | 13 | unmapped | -740442811 1 (12), -740442811 8 (1) |
| RotationSpeed | Float | (none) | 13 | unmapped | 30 (11), 7 (1), 10 (1) |
| VoiceOver | EnumValue | 0 0 | 8 | unmapped | 1398816542 93 (5), 1398816542 100 (1), 1398816542 19 (1), 1398816542 11 (1) |
| CastEffectAlly | EffectAsset | (none) | 6 | unmapped | 76bf8d69d4b8.. (2), 10a6e219f28c.. (2), ee65cdf58c3a.. (1), eca5f2e00fb6.. (1) |
| CastEffectEnemy | EffectAsset | (none) | 6 | unmapped | b551555c9c24.. (2), 10a6e219f28c.. (2), ee65cdf58c3a.. (1), eca5f2e00fb6.. (1) |
| StopPostCastAnimationAfterServerCast | Bool | False | 2 | unmapped | True (2) |
| CastAnimationIsLooping | Bool | False | 0 | unmapped |  |
| ConsumablePickupType | GameObjectTypeId | 0 | 0 | unmapped |  |
| HoverFlags | EnumValue | -1460607196 0 | 0 | unmapped |  |

Presentation-only constants (assets, voice, SCT, preview ids): CastEffect 237, CastAnimation 396, Description 416, Icon 416, PostCastAnimation 5, Icon_128 394, Name 416.


## 5. Implementation sketch (one component)
Per Character: `castAbility, startTick, releaseTick, postEndTick, nextAllowedTick (post end), cooldownReady[ability]`.
1. On accepted input: check `postEnd`, cooldown (R5), energy `>= EnergyCost` (R10), GCD (unknown, use post end), then `T = max(0, ceil(30*CastTime)-2)` (use `j=0`), set `IsCasting*` fields.
2. Each tick before release: `CastingAbilityCastTime = round(CastTime*k/T,2)`; movement fraction ramp (R12).
3. On release tick: spawn `CastObject` (with `ChargeupFraction`, `AbilityType`, `Owner`, `Direction`), flip state flags, `AbilityCastCount++`, subtract `EnergyCost`, start cooldown, `P = max(1,ceil(30*Post))`.
4. During post: `CastingAbilityPostCastTime = k/30`; at release+P clear everything; resolve chain via `AbilityNext` (link window unknown).
5. Interrupt on CC: clear flags, no release, no cooldown (not measured), `InterruptCooldown` unknown.

## 6. Open questions
1. Source of the +0/+1/+2 tick jitter in T (press phase or latency compensation?). Needs an input trace or a controlled private-host test.
2. Cooldown start (cast start vs release), cooldown reduction sources, EX cooldown sharing, exceptions below the bound (Intervene, ThunderClap, SoulDrain, SpiritRift, ExtendedCelestialSplit).
3. GCD semantics; whether a buffered press exists; `ForceReleaseInputBetweenCast`.
4. Chain reset: which events and which clock; Crescent/Smite/Hammer chains in `reports/chain_window.json`.
5. Charge recharge period and carry-over (Sunlight / HolyLight / HealingPotion bursts < Cooldown).
6. Chargeup and ChargedAbility mechanics (no champion with a chargeup in v410 data); Channeling duration (Fire Storm 44 vs 36 expected ticks); RecastBuff expiry and ResetCooldownOnRecast.
7. Energy gain per hit rules, AstralBeam cost 25 vs constant 100, Ancestral Spirit -94.
8. Interrupt classes (stun, silence, knockback, counter) and cooldown penalty; long post-casts.
9. Equipped battlerites (not decoded in this pass) could explain several residuals; v409/older replays not used (constants differ by version).
