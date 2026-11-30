# Character resources: health, recovery health, shield, energy, rage, death, round reset (gameplay version 410)

Component host stream `Vitals/` (`DataHost.Vitals.dll`, gate `VitalsGate.exe`, probe `VitalsProbe.exe`; build `build_vitals.ps1 -Run`).
It covers the resource parts of the Character template (id 27): `Living` (363090753), `Energized` (859941362), `Rage` (454043276) plus
`RageTicker` (1249016600), `CriticalHealing` (998367374), `Score` (839312285), and the status flags.
Each rule has a status. **Verified** means N observations, with the residual stated. **Inferred** means the rule fits but an alternative is not excluded. **Unknown** means not observable here.

## 0. Evidence

- Replays: `261124-053721`, `261124-055058`, `261124-060238` (2v2 private matches, 13 rounds) and `261126-032744` (training). `261128-*` are empty.
  The analysis used 53 champion round entities and 256,346 champion ticks.
- Decoding: `DataHost.Net.dll` `ReplayWorld` in the gate. The exploration used the `EffectsDump` JSONL (`specs/tools/effects/run_all.ps1`) and the Python scripts in
  `Vitals/tools/analysis/` (`vl.py` is the loader. `rec.py` covers recovery, `inc.py` MRH increases, `regen.py` passive regen, `energy.py`, `rage.py`/`rage2.py` and `death.py`). Set `FX_SCRATCH` to the dump folder and `GAMEPLAY_JSON` to the `DumpGameplay` output.
- Health, MaxRecoveryHealth (MRH) and Shield have 1 decimal on the wire. Values are **truncated** (Health -0.04 is sent as 0 and MRH 39.96 as 39.9). Compare at 0.1 tolerance.
- Wire defaults are omitted. Energy 0 and Rage 0 are absent from spawn entries. `MaxHealth` and `MaxEnergy` are never sent because the client knows them from data.

## 1. Data (retail `Gameplay.go.bin`)

| Item | Value | Note |
|---|---|---|
| Max health | `Living.MaxHealth` **state** value on the champion row (Astronomer 210, MirrorMage 200, Psychopomp 200, Swordmaster 240, Ravener 240, Paladin 240, Thorn 260, Igniter 210, FrostMage 210, Alchemist 190) | The champion's `MaxHealth` *constant* differs (Astronomer 200). Spawn Health equals the state value in 53/53 spawns: **verified** |
| Recoverable gap | `Character.MaxRecoveryHealth` constant 40 (`Living` default 20). `BaseHostData.2v2RecoveryHealth` is also 40 | Which of the two the server reads is **unknown**. They are equal in 2v2, and 3v3 was not recorded |
| Max energy | `Energized.MaxEnergy` 100 (state max 125) | |
| Rage | `Rage.MaxRage` state: Astronomer/Paladin/Druid/Harbinger/Ranid/Stormcaller 1, Thorn 2, Swordmaster/Ravener/Alchemist/Vanguard/Seeker/Glutton/BloodPriest 3, Herald 0 | `RageTicker`: `RageTickTime` 8 (Druid 6, Ranid 5), `RageTickSpeed` 1. Ability rows carry `Rage` (gain) / `RageCost` constants |
| Center orb | `RiteOfBonesObject`: `HealthGain_1/2/3` 20/10/10, `EnergyGain_1/2/3` 50/25/25, `ShieldAmount_1/2/3` 30/20/20, `BuffType` RiteOfBonesBuff 2 s | |
| Health shard | `HealthShardPickUp.HealthGain` 12, `PickUpEffect` 7216953... (`HealthShardBig` 20, `TeamShard` 40 + 25 energy are not in these maps) | |
| Soul orb | `SoulOrb` (= `Energized.EnergyShareObject`): `HealAmount` 24, synced `EnergyAmount`, `EnergyAmount01..03` 75/50/25 | |
| Sudden death | `SuddenDeathDebuff`: `StartDelay` 1, `TickDuration` 1, `TickDamage` 15 | |
| CriticalHealing | `CriticalDecayDelay` 3.5, lists `CriticalDamages/CriticalTimers` (not synced) | |
| Ability cost | `Ability.EnergyCost` (EX 25, ultimate 100). `SubtractEnergy` false means drain while channelling (AstralBeamAbility) | |

## 2. Rules

### 2.1 Health and recovery health (the grey bar)

| # | Rule | Status |
|---|---|---|
| H1 | `MaxRecoveryHealth` is the heal ceiling. It starts at MaxHealth. After normal damage `MRH = min(MRH, Health + 40)`, so a hit only turns into permanent loss once the grey part would exceed 40 | **verified** 1853/1870 health drops (`rec.py`). The gate matches 2296/2304 damage events. The residual is same-tick combinations (orb + hit, heal + hit) and sudden-death timing jitter |
| H2 | The rule uses the signed Health. On the killing blow MRH = Health + 40 with Health negative (Psychopomp -7.6 gives 32.3) | **verified** (29 deaths) |
| H3 | Ordinary heals (abilities, buffs) never raise MRH and stop at it | **verified**: 1324 heals at or below MRH, 0 above, 1 with MRH lower (same-tick hit) |
| H4 | No passive regeneration. Neither Health nor the grey bar regenerates or decays (158 runs of 5 s or more and 35 of 10 s or more at constant Health below MRH; 0 MRH changes without a Health change) | **verified** |
| H5 | Pickup heals raise MRH first by HealthGain/2 (capped at MaxHealth), then heal HealthGain times the target's healing factor, capped at the new MRH. Shard 12 gives MRH +6 and Health +12 (or +6 when Health was at MRH). Soul orb 24 gives +12/+24. Orb 10 gives +5/+10 | **verified**: gate 83/83 shard ticks, 8/8 soul-orb ticks and 94/94 orb member ticks exact (Health, MRH, Energy). The 1/2 fraction is **inferred** because no constant was located (`ArenaInventoryManagerBuff.MaxRecoveryHealthReduction` 0.75 does not fit) |
| H6 | Healing factor: 4 shard pickups gave Health +9.6 (and one soul orb +19.2) with MRH still +6/+12, so a 0.8 healing modifier applies to Health and not to the MRH raise | inferred (5 cases; the source buff is not identified) |
| H7 | Pure damage (sudden death) lowers MRH by the same amount as Health, so the gap is unchanged | **verified** (10/10 sudden-death ticks in `rec.py`) |
| H8 | Health is not clamped at 0. The killing blow leaves the overkill (-0.5 to -22.4 seen; state MinValue -100) | **verified** |
| H9 | `IncomingDamage`, `DamageTaken`, `RecoveryHealth*`, `MaxHealthBase` are declared but never change on the wire | unknown (server-internal) |
| H10 | CriticalHealing (3.5 s decay delay) has no visible effect: no MRH or Health drift after hits | inferred (not active in Arena, or internal) |

### 2.2 Shield

| # | Rule | Status |
|---|---|---|
| S1 | Shield is its own synced state. Damage is absorbed first and the remainder reaches Health (Effects spec 3.3). EntanglingRootsBuff ticks bypass it | verified (Effects gate) |
| S2 | Sudden-death damage is also shield-first (Ravener: 15 = 9 shield + 6 health, MRH -6) | inferred (1 case) |
| S3 | Shield never affects MRH. Only the Health part counts | verified (follows from H1 on 274 shield-only hits: MRH unchanged) |

### 2.3 Energy

| # | Rule | Status |
|---|---|---|
| E1 | No passive gain. 113 runs of 10 s or more at constant Energy below 100, the longest 87 s | **verified** |
| E2 | Gains: hit `EnergyGain` to the attacker (Effects gate, 92-98 percent) + center orb `EnergyGain_N` + soul orb `EnergyAmount` | verified (orb 94/94, soul orb 8/8) |
| E3 | Cap = MaxEnergy 100. Never exceeded, and orb gains clip (81 to 100) | **verified** |
| E4 | Costs: drops with a cast ability equal its `EnergyCost`: 25 (EX, 220+ casts) or 100 (ultimate, 70+). AstralBeam (`SubtractEnergy` false) drains about 1 per tick (up to 70 ticks) | verified (`energy.py`). Deduct timing relative to cast stages is in cast-pipeline scope |
| E5 | Energy is unchanged at death (knockout file, 29 deaths). A SoulOrb carrying `EnergyAmount` 75 was picked up by a teammate 8 times. The source formula (75/50/25 by breakpoint) is not fitted | inferred |
| E6 | 20 energy drops with no ability active (6 to 93 points) are unexplained | unknown |

### 2.4 Rage

| # | Rule | Status |
|---|---|---|
| R1 | RageTicker (Astronomer, Paladin): while Rage < MaxRage, `RageTickTimer += dt*RageTickSpeed` (world seconds). At RageTickTime 8 it gives Rage +1 and the timer resets to 0. At max the timer stays 0 | **verified**: gate 106/109 predicted gains on the same tick, 3 one tick late (timer 7.9994, world-ms drift) |
| R2 | The timer freezes while dead (Astronomer timer constant at 7.56 after death) | **verified** (5 cases) |
| R3 | Spends are ability-scripted and take all Rage: Astronomer ability 1764869728, Paladin 850881741, Swordmaster 565246006 (3 to 0 or 1 to 0, 5-10 ticks after the cast starts) | verified (17/18 Swordmaster drops follow that cast) |
| R4 | Gains on hit: Swordmaster +1 per hitting SwordSlash/SlicingWinds (`Rage` 1), capped at 3. No decay | verified (Swordmaster 0 to 1 to 2 to 3 all on hit ticks) |
| R5 | Astronomer also gains Rage outside the timer (39 gains with timer 2-3 s or 0), from ability scripts (`SunriseFly` / `OrbitNewUpgrade` carry `Rage` 3) | inferred |
| R6 | Ravener and Alchemist (MaxRage 3) never gained Rage in these matches. Rage is idle for them in this build | verified (absence) |

### 2.5 Death

| # | Rule | Status |
|---|---|---|
| D1 | `IsDead` = 1 on the same tick Health becomes 0 or less (a Health of exactly 0 counts) | **verified** 29/29 |
| D2 | Death entry fields: `TimeOfDeath` (game seconds, within 50 ms of the tick time; it is the event time inside the tick), `DeathOwner` (attacker id; the SuddenDeath object id for fog deaths), `DeathOriginType` (hitting object type; `SuddenDeathDebuff` 1279946239 for fog), optional `DeathOriginPosition`, `DeathForceStrength` | **verified** 29/29 (TimeOfDeath within 50 ms) |
| D3 | The same tick sets IsUnHitable, IsImmaterial and IsInterrupted (29/29) and usually IsMovementImpaired | **verified** |
| D4 | Health, MRH and Energy keep their values at death. The entity stays until round end (380 ticks after the decisive death), and Control/Score may still update | **verified** |
| D5 | The killer's scoreboard `Kills`/`Assists` and the dead player's ragdoll (`DeathForceStrength`) follow other components | out of scope |

### 2.6 Round transitions and sudden death

| # | Rule | Status |
|---|---|---|
| T1 | Every round despawns all champions at round end and spawns **new entities** (new index or generation) 2-7 ticks later | **verified** (13 transitions) |
| T2 | Spawn values: Health = MRH = MaxHealth state, Energy 0, Shield 0, Rage = MaxRage for RageTicker champions (1) and 0 otherwise. RageTickTime is synced on spawn for ticker champions | **verified** 53/53 for each field |
| T3 | Pre-round flags: IsUnHitable and IsImmaterial at spawn. ImmuneToHeals with IsReady about 54 ticks later. All cleared at fight start (about 91 ticks after spawn). IsReady also toggles during the round (ready-check, not vitals) | verified (timeline); phase timing belongs to `rules/` |
| T4 | Sudden death: each champion outside the fog gets a `SuddenDeathDebuff` (Owner = SuddenDeath object). Pure damage of 15 lands on the 30th server step after spawn and then every 30 steps. Buff age runs on **fixed 1/30 s steps**, not world ms (world-ms ages fire one tick early on the second tick) | **verified**: gate 15 debuffs, 11/15 predicted ticks show the 15-point drop. The rest are a 12.7 drop, one-tick jitter on one debuff, and shield absorption |
| T5 | Center orb split: the winning team's **living** members share it (2 alive: 10 health/5 MRH/25 energy each; 1 alive: 20/10/50). ShieldAmount_N is **not** granted in Arena (0 shields over 100 member rewards) | **verified** 49 rewards, 94/94 member ticks |

Cross-stream finding: buff ages on fixed 1/30 s steps also explain the about 2 percent shortfall of tick offsets in `effects-and-buffs.md` B7. At 33.9 ms per world tick, 30 steps take 1.017 s of world time.

## 3. Gate (`outputs/Data host - vitals gate.json`)

`VitalsGate.exe` creates one `Vitals` per champion round entity from retail data at spawn and steps it every tick.
The **rules** predict the RageTicker, orb, shard, soul orb, sudden death, MRH, heal caps, energy cap, death and round reset.
The residual Health/Shield/Energy/Rage deltas that no rule explains are hits, ability heals, casts, hit energy and spends. They are taken from the record and fed back as events. MRH is never fed back.

| Check | Result |
|---|---|
| MaxRecoveryHealth per tick (pure prediction) | 256,333 / 256,346 exact (13 misses, all at same-tick combinations or sudden-death jitter) |
| Health per tick | 256,336 / 256,346 (Health is mostly event-fed, so this measures caps, pickups, sudden death and death) |
| IsDead per tick | 256,346 / 256,346. Death on the same tick 29/29, TimeOfDeath within 50 ms 29/29, death flags 29/29 |
| Shield / Energy / Rage per tick | 100 percent, but **tautological** (residual-fed). The real checks are the rule rows below |
| Damage events: MRH after damage | 2,296 / 2,304 |
| Heal events: Health and MRH after heal | 1,285 / 1,294 |
| Round reset (Health, MRH, Energy, Rage, Shield) | 53/53 each |
| Center orb member ticks (Health, MRH, Energy) | 94/94 |
| Health shard ticks | 83/83 |
| Soul orb ticks | 8/8 |
| RageTicker gains | 106/109 same tick, 3 one tick late |
| Sudden-death ticks with the predicted 15 drop | 11/15 |

## 4. API (`DataHost.Vitals`, `bin/DataHost.Vitals.dll`, references `DataHost.Data.dll` only)

- `VitalsConfig.FromRetail(RetailType champion)`: MaxHealth (state), RecoverableGap (40), MaxEnergy, MaxRage, HasRageTicker/RageTickTime/RageTickSpeed, InitialRage, PickupRecoveryFraction 0.5, MinHealth -100.
- `new Vitals(config)`: fields `Health, MaxHealth, MaxRecoveryHealth, Shield, Energy, MaxEnergy, Rage, MaxRage, RageTickTimer, IsDead, TimeOfDeath, DeathOwner, DeathOriginType, HealingFactor`, plus `Stats` (`VitalsScore`: Damage, Support, Control, Score, Kills, Assists, Deaths, GainedEnergy, UsedEnergy, Tanked, Recovered).
  - `ResetForRound()` gives the spawn values (T2).
  - `TakeDamage(amount, DamageKind.Direct|Periodic|BypassShield|Pure, now, owner, originType)` returns a `VitalsDamage` (Absorbed, HealthLost, RecoveryLost, Killed, Blocked). It applies H1, H2, H7, H8, S1, S2 and D1, and calls `Die`.
  - `Heal(amount)` follows H3 (blocked by ImmuneToHeals or death). `PickupHeal(gain)` follows H5. `AddShield`, `SetShield`, `RestoreFull`.
  - `GainEnergy`, `CanAfford(cost)`, `TrySpendEnergy(cost)`, `DrainEnergy`, `EnergySegments`.
  - `AddRage(n)`, `SpendRage(n=-1 means all)`, `Tick(dt)` (RageTicker R1/R2).
  - Flags: `SetFlags(source, VitalFlags)`, `ClearFlags(source)`, `Flags`, `Has(...)`. These are Set-style per-source modifications (UnHitable, Immaterial, Invulnerable, ImmuneToHeals, DisablePickUps, HudInvisible, ModelInvisible, Interrupted, MovementImpaired). Death sets `DeathSet`. `IsInvulnerable` blocks all damage except Pure. IsUnHitable/IsImmaterial block hits at collision level, which is the caller's job.
- `CenterOrbReward.FromRetail(RiteOfBonesObject).Apply(teamVitals)` implements T5. `SuddenDeathTicker.FromRetail(SuddenDeathDebuff).Advance(1/30.0)` returns the damage ticks due (T4).
- Host wiring: keep `Vitals` in the champion component and write `Health/MaxRecoveryHealth/Shield/Energy/Rage/IsDead/TimeOfDeath/Death*` to the state table, truncated to 1 decimal (Energy and Rage 0 decimals). Route Effects `DamageResolver` hits through `TakeDamage` rather than `DamageResolver.Apply`. `DamageResolver` clamps Health at 0 and does not maintain MRH, so H1, H2 and H8 would be lost.

## 5. Open items

- A 3v3 recovery gap (Character 40 versus a mode-specific host value) and the orb split for 3 alive (data says 10/25 each).
- The source of the 0.8 healing factor on pickups, and the SoulOrb `EnergyAmount` formula.
- Energy drops without an active ability (E6), and Astronomer's extra Rage gains (R5).
- Heals on a dead Thorn (two +2.4 ticks after death in `055058`): a passive that ignores IsDead, or a post-death artefact.
