# Battlerite Champion Design Language (Reverse-Engineered Reference)

> Extracted from Battlerite gameplay v410 (`Gameplay.go.bin`), `D:\Battlerite Private Sim Arena\champion-roster.json`, Mount Araz map assets (`.clg`/`.smo`), and the data-driven private server in `work/arena-native/dataserver/`. Intended as concrete numeric and mechanical constraints for designing a new melee bruiser champion that fits natively into Battlerite's engine and combat grammar.

---

## 1. Ability Slot Conventions (All 28 Champions)

Every champion in `Gameplay.go.bin` declares 7 base ability slots (`Ability1`–`Ability7` on the `Character` type, id `27`) plus **exactly 2 EX variants** (56 EX abilities across 28 champions, referenced via `Ability.EXAbility`).

### 1.1 Per-Slot Profile (n = 28 champions)

*Sources: `Data/RetailCatalog.cs`, `specs/cast-pipeline.md`, `Cast/AbilitySystem.cs`, `Gameplay.go.bin` (`Ability` template id `23`).*

| Slot | Retail Field | Typical Role | Cooldown (s) | Cast Time (s) | Post-Cast (s) | Energy Cost | `CanMoveWhileCasting` | Has EX Variant | Dominant CastObject Templates |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | `Ability1` | Primary basic attack / combo chain / resource builder | `0–0.6` (med `0.2`) | `0.07–0.45` (med `0.35`) | `0.1–0.35` (med `0.2`) | `0` (28/28) | **25/28** (melee: `0.7–0.8` speed; ranged: `0.2–0.5` or stop) | 9/28 | Projectile (14), Melee (11), Generic/Spawner (2), CurveProj (1) |
| **M2** | `Ability2` | Signature poke / burst / heal / heavy strike | `2–12` (med `6`) | `0.1–1.6` (med `0.6`) | `0.1–0.4` (med `0.2`) | `0` (28/28) | 12/28 (`0.4–0.65` if mobile) | 10/28 | Projectile (12), Throw (3), AOEProj (3), Channel (3), Dash (2) |
| **Space** | `Ability3` | Primary mobility / gap closer / i-frame escape | `6–11` (med `9`) | `0.1–0.8` (med `0.1`) | `0–0.4` (med `0.2`) | `0` (28/28) | 18/28 (mostly `0.1 s` instant casts) | 12/28 | TravelBuff (15), Buff (4), Dash (4), SingleTarget (2) |
| **Q** | `Ability4` | Primary defensive / counter / directional shield / stealth / disrupt | `6–12` (med `8`) | `0.1–0.4` (med `0.1`) | `0–0.6` (med `0.1–0.2`) | `0` (28/28) | **22/28** (shields/counters move at `0.45–1.0` or `0.75`) | 11/28 | Trance (9), DirectionalShield (6), Throw (5), Buff (3), SingleTarget (2) |
| **E** | `Ability5` | Primary CC / displacement / zone control / pull | `6–12` (med `8`) | `0.1–1.0` (med `0.3`) | `0.1–0.3` (med `0.2`) | `0` (28/28) | 12/28 | **14/28** | Throw (13), Projectile (8), Dash (3), BouncingProj (2) |
| **R** | `Ability6` | High-impact 25-energy utility, peel, shield, incap, or burst | `15–20` (med `15`) | `0.1–0.6` (med `0.1`) | `0–0.4` (med `0.2`) | **`25`** (28/28) | 18/28 | **0/28** | Buff (5), Melee (4), SingleTarget (4), Dash (3), TravelBuff (3) |
| **F** | `Ability7` | Ultimate (channel, multi-hit leap/dash, transformation, or area nuke) | `1` (energy-gated) | `0.1–2.0` (med `0.5`) | `0.1–0.4` (med `0.2`) | **`100`** (28/28) | 12/28 | **0/28** | Channel (6), Throw (5), TravelBuff (4), Dash (4), Buff (3) |
| **EX (x2)** | `EXAbility` | Alternate spender on 2 of {M1, M2, Space, Q, E} | `0–11` (med `8`, shared) | `0.1–0.8` (med `0.2`) | `0–0.3` (med `0.2`) | **`25`** (53/56), `50` (3/56) | 32/56 | — | Upgrades base slot into CC, sustain, pierce, or alternate mobility |

### 1.2 Cast Pipeline, Energy & Timing Invariants

*Sources: `specs/cast-pipeline.md`, `specs/oracle-findings.md` §1–§4, `specs/vitals.md` §2.3–§2.4, `Cast/AbilitySystem.cs`.*

- **30 Hz simulation clock**: World ticks average `33.5–34.2 ms`. Windup length in ticks is `T = max(0, ceil(30 * CastTime) - 2)` (with `MaxLatencyCompensation = 0.15 s` on all 416 abilities); post-cast length is `P = max(1, ceil(30 * PostCastTime))`.
- **Global Cooldown (GCD)**: Default `0.2 s` (~7 frames at 30 Hz), counted from release. `98/416` abilities set `GlobalCooldown = 0`; `136/416` set `IgnoreGlobalCooldown = True`; `143/416` set `IgnorePostCasting = True` (mostly instant defensives/counters/mobility so players can react mid-recovery).
- **Cooldown anchoring**: For non-charge abilities, `CooldownEndTime = releaseTime + Cooldown + PostCastTime`. Interrupting a windup imposes `min(Cooldown, InterruptCooldown)` (`InterruptCooldown` default `1.0 s`).
- **Energy economy (`MaxEnergy = 100`, 4 bars of 25)**:
  - **No passive energy regen** (`specs/vitals.md` E1).
  - **Energy is spent on the release tick**, not cast start (`cast-pipeline.md` R10), except draining channels (`SubtractEnergy = False`, e.g. Shifu `WhirlwindBuff` and Sirius `AstralBeamBuff`: `InitialEnergyCost = 25` on release + `75` over duration).
  - **EX exceptions**: Only 3 EX abilities cost `50` energy (`Ashka SearingFire`, `Ezmo SiphonLife`, `Iva FlameThrower`); all other 53 EX abilities cost `25`. Only 3 EX abilities set `EXSharedCooldown = False` (`Lucie DeadlyInjection`, `Pearl Overflow`, `Sirius CelestialRift`); the other 53 share cooldown with their base slot.
  - **Energy gain on hit**: Melee M1s grant `+3` to `+6` energy per champion hit (typical bruiser M1: `+5` to `+6`); M2/Space/E/Q hits grant `+4` to `+9`. **EX abilities and ultimates normally grant `0` energy** (exceptions are rare, e.g. Jamila `PuncturingStrike` `+4`). Living summons and center orb do **not** grant hit energy (`PestilusKit.cs`, `JamilaKit.cs`).
- **Movement while casting (`specs/oracle-findings.md` §4)**: Linear ramp from `1.0` down to `MoveSpeedFractionCasting` over `MoveSpeedFractionInDuration` (default `0.2 s`, common `0.1–0.3 s`), held for `MoveSpeedFractionDuration`, then ramped back to `1.0` over `MoveSpeedFractionOutDuration`. If `CanMoveWhileCasting = False`, the character brakes to `0` via `Friction = 30 u/s²` (~3–4 ticks). Melee M1s almost universally allow `0.7–0.8` move speed (stopping on `StopCloseToEnemies = True`, `StopDistance = 0.25`, `StopConeAngle = 45°` so melee heroes don't walk past targets mid-swing).
- **Chains & Weapon Charges**:
  - Combo chains (`AbilityNext`, 59 abilities) link sequential M1s (2-hit alternating swings for Bakko/Raigon/Rook/Ruh Kaan/Shifu/Ulric; 3-hit finishers for Freya/Thorn; 4-hit chain for Jamila). `AbilityResetTime` is typically `0.7–2.0 s`.
  - `ChargedAbility` (`RageTicker`): Recharges 1 weapon charge passively every `RageTickTime` (`8 s` on Ruh Kaan/Ulric/Sirius, `5 s` on Croak, `6 s` on Blossom), upgrading M1 on next press.
  - Hit-built `Rage` (`MaxRage = 3`): Bakko, Raigon, Rook, Shifu build up to 3 stacks on M1 hits (`+1` per hit, no decay) to empower M2 (`Blood Axe`, `Retribution`, `Impale`) or `Space`/`R` interactions.
  - `AbilityWithCharges`: Sequential recharge timer (`ChargeCooldownEndTime`), 2–3 charges (Shifu `Javelin` 2 charges; support heals `HolyLight`/`HealingWave`/`RejuvenatingSands` 3 charges, boosted `-0.5` to `-0.8 s` per hit via `CooldownBooster`).

---

## 2. Champion Stats & Melee Ability Numbers Tables

*Sources: `Gameplay.go.bin` via `DataHost.Data.dll`, `Kits/<Champion>/*Kit.cs`, `specs/vitals.md` §1, `specs/movement.md` §2.*

### 2.1 Base Champion Stats (All 9 Melee + 3 Support Contrast + Roster Ranges)

| Champion (Retail Folder) | Archetype | MaxHealth | MoveSpeed (m/s) | Spell / Map Radius (m) | MaxRage / Mechanic |
| --- | --- | --- | --- | --- | --- |
| **Bakko** (`Vanguard`) | Heavy Bruiser | **260** | **4.00** | `0.70 / 0.70` | `3` (M1 builds Weapon Charges for M2) |
| **Rook** (`Glutton`) | Heavy Bruiser | **260** | **4.00** | `0.70 / 0.70` | `3` (M1 builds; M1 reduces Space CD via rite) |
| **Thorn** (`Thorn`) | Heavy Bruiser / Disruptor | **260** | **4.00** | `0.70 / 0.70` | `—` (3-hit M1 chain w/ line grip + self-heal) |
| **Freya** (`Ravener`) | Medium Bruiser | **240** | **4.10** | `0.60 / 0.60` | `—` (Static mark + shield-stacking loop) |
| **Raigon** (`Swordmaster`) | Medium Bruiser | **240** | **4.10** | `0.60 / 0.60` | `3` (M1 builds Weapon Charges for M2 heal/dmg) |
| **Ruh Kaan** (`Harbinger`) | Medium Bruiser / Drain | **230** | **4.00** | `0.65 / 0.65` | `1` (`ChargedAbility` 8 s timer; Q recharges) |
| **Croak** (`Ranid`) | Agile Assassin | **220** | **4.20** | `0.60 / 0.60` | `1` (`ChargedAbility` 5 s / attack-speed burst) |
| **Jamila** (`Stalker`) | Agile Assassin | **220** | **4.20** | `0.60 / 0.60` | `—` (4-hit M1 finisher + wall-bounce) |
| **Shifu** (`Spearmaster`) | Agile Skirmisher | **220** | **4.20** | `0.60 / 0.60` | `3` (M1 builds Weapon Charges for M2 Impale) |
| *Ulric* (`Paladin`) | *Melee Support (contrast)* | *240* | *3.90* | *`0.70 / 0.70`* | *`1` (`ChargedAbility` 8 s; Q recharges)* |
| *Oldur* (`Herald`) | *Ranged Support (contrast)* | *210* | *3.75* | *`0.65 / 0.65`* | *`0`* |
| *Pearl* (`Inquisitor`) | *Ranged Support (contrast)* | *190* | *3.75* | *`0.50 / 0.50`* | *Weapon charge from Space/Q/EX-M1* |
| *Full Roster (28 champs)* | *All roles* | *`190–260`* | *`3.75–4.20`* | *`0.50–0.70`* | *Mount speed = `5.20 m/s` (all champions)* |

> **Clear tiering**: Heavy melee bruisers (`Bakko`, `Rook`, `Thorn`) sit at **260 HP, 4.0 m/s, 0.70 m radius** (`+20` to `+40` HP over agile melees, `+50` to `+70` HP over ranged/supports, and `+0.25 m/s` faster than `3.75 m/s` ranged champions so they can stick in melee once inside). Medium bruisers sit at **230–240 HP, 4.0–4.1 m/s, 0.60–0.65 m**.

---

### 2.2 Heavy Melee Bruisers (Bakko, Rook, Thorn)

#### Bakko (`Vanguard`) — `Kits/Bakko/BakkoKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | War Axe (2-hit) | `9` dmg | `0` | `0.35 / 0.2` | `0.8` | Cone `r=1.9`, `90°` | — (+1 weapon charge, max 3; -0.6 s M2 CD) | `+6` |
| **M2** | Blood Axe | `16` (+`4`/chg, max `28`) | `3.5` | `0.5 / 0.2` | `0.4` | Proj `range=9.5`, `spd=28` | — | `+6` |
| **Space** | Valiant Leap | `22` dmg | `9` | `0.1 / 0.2` | Stop | TravelBuff `maxR=8`, `dur=1.0`, AoE `r=2.65` | KB `0.7 m / 0.2 s` + Slow `30%` (`1.0 s`) | `+5` |
| **EX-Space** | War Stomp | `8` dmg | `9` | `0.1 / 0.2` | Stop | TravelBuff `maxR=8`, `dur=0.75`, AoE `r=2.2` | **Incapacitate `2.2 s`** (breaks on dmg) | `-25` |
| **Q** | Bulwark | Reflects proj / blocks melee | `8` | `0.1 / 0.6` | `1.0` | DirShield `r=1.25`, `180°`, `dur=1.5` | Melee hit → **Stun `1.5 s`** | `+0` |
| **E** | Shield Dash | `12` dmg | `8` | `0.2 / 0.2` | Stop | Dash `range=4.8`, `dur=0.5`, `r=0.5` | Carries target; **Wall Slam → Stun `0.45 s`** | `+6` |
| **EX-E** | Shield Slam | `12` dmg | `8` | `0.2 / 0.2` | Stop | Dash `range=6`, `dur=0.5`, `r=1.0`, `90°` | KB `6 m / 0.6 s` + GradualSlow `2.5 s`; **Wall → Stun `0.45 s`** | `-25` |
| **R** | War Shout | `40` AoE shield (self+allies) | `15` | `0.15 / 0.2` | `1.0` | Circle `r=4.0`, shield `dur=2.5 s` | — | `-25` |
| **F** | Heroic Charge | `35` direct + `28` AoE | `1` | `0.8 / 0.2` | Stop | Dash `range=14`, `dur=0.75`, `r=0.8`, AoE `r=2.5` | Carries enemy (`IgnoreInterrupts`); **Stun `0.25 s`** + KB `1.2 m` | `-100` |

#### Rook (`Glutton`) — `Kits/Rook/RookKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Pummel (2-hit) | `10` dmg | `0` | `0.35 / 0.25` | `0.8` | Cone `r=2.2`, `90°` | Micro-KB `0.1 s` | `+4` |
| **EX-M1** | Eat | `20` self-heal (4 ticks / 4 s) | `1` | `0.4 / 0.2` | `0.6` | Self HoT `dur=4.0` | — | `-25` |
| **M2** | Crushing Blow | `18` dmg | `7` | `0.1 / 0.4` | Stop | Hop-in-place `dur=0.5` (i-frame), AoE `r=1.6` | **Stun `0.4 s`** + **Armor Break `+20%` dmg taken (`3.0 s`)** + KB `0.3 m` | `+6` |
| **Space** | Rush | `14` dmg | `8` | `0.7 / 0.1` | Stop | Dash `range=11.5`, `dur=0.55`, `r=0.7` | **Stun `0.4 s`** + KB `1.2 m / 0.2 s` | `+8` |
| **Q** | Berserk | `0` dmg (`+40%` haste, dmg/atk-spd) | `8` | `0.1 / 0.1` | `1.0` | Trance `dur=1.0` (`-25%` slow while up) | Trigger → BerserkBuff `3.0 s` (`+40%` haste) + BerserkShield `1.0 s` | `+0` |
| **E** | Boulder Toss | `16` dmg | `6` | `0.4 / 0.2` | `0.4` | Throw `maxR=10`, `flight=0.8 s`, AoE `r=1.9` | KB `3.2 m / 0.25 s` + GradualSlow `1.0 s` | `+7` |
| **EX-E** | Meat Bolt | `24` dmg | `6` | `0.5 / 0.2` | `0.5` | Proj `range=10`, `spd=28` | Slow `50%` (`2.0 s`) + KB `0.5 m` | `-25` |
| **R** | Smack | `6` dmg | `15` | `0.35 / 0.3` | Stop | AreaMelee `r=3.8`, `100°` | KB `6 m / 0.45 s`; **Wall → Incapacitate `2.2 s`**; self Berserk `3 s` | `-25` |
| **F** | Tremor | `24 + 30 + 36` (`90` max) | `1` | `0.1 / 0.1` | Stop | 3-wave channel `dur=3.6 s`, shockwaves `r=2.5` / `range=10` | Progressive shockwave cone slams | `-100` |

#### Thorn (`Thorn`) — `Kits/Thorn/ThornKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Root Claw (3-hit) | `13 / 13 / 16` + `6` self-heal (3rd) | `0.15` | `0.4 / 0.25` (3rd `0.5/0.35`) | `0.8` (`0.5` 3rd) | 1-2: Cone `r=2.2`, `90°`; 3rd: Line `range=3.5`, `w=0.5` | 3rd hit: **Grip pull `max 1.5 m`** (`RootClawKnockback`) | `+6` |
| **M2** | Dire Thorns | `12 × 2` (`24` max) | `6` | `0.6 / 0.2` | `0.65` | Channel `0.7 s`, 2 projs `range=9`, `spd=26` | Applies `Barbs` DoT (`6` dmg / 4 s) | `+5`/hit |
| **EX-M2** | Thorn Barrage | `12 × 4` (`48` max) | `6` | `0.6 / 0.2` | `0.65` | Channel `1.0 s`, 4 projs `range=9.5`, `spd=28` | — | `-25` |
| **Space** | Burrow | `14` dmg | `8` | `0.1 / 0.2` | `0` (`+100%` haste underground) | UnHitable/Immaterial Buff `dur=1.75 s`, erupt `r=1.45` | **FlyingStun `0.25 s`** | `+6` |
| **EX-Space** | Root Network | `16` dmg | `8` | `0.1 / 0.2` | Stop | Travel to ally/target `maxR=8`, `dur=0.6 s` | **FlyingStun `0.5 s`** + ally buff `1.0 s` | `-25` |
| **Q** | Evil Clutch | `12` dmg | `8` | `0.3 / 0.1` | `0.4` | Ground hand `range=2–9.5`, `r=0.9`, `spd=22` | **Pulls enemy toward Thorn** (`KnockbackRange=4+`); rite `Whiplash` recast | `+5` |
| **E** | Entangling Roots | `8` dmg + `16` self-heal (4 ticks) | `10` | `0.7 / 0.2` | `0.001` | Proj `range=9`, `spd=23` | **Entangle (Petrify-class `2.2 s`)** w/ `20` breakable shield; **ticks bypass shield** | `+8` |
| **R** | Barbed Husk | `50` shield (self/ally) + `10` AoE | `15` | `0.1 / 0.4` | `0` | SingleTarget `maxR=15`, `dur=1.6 s`, burst `r=4` | Stasis/Counter (`DirectCounter`, `50%` heal mod) | `-25` |
| **F** | Dead Roots | `16` impact + `8 × 8` (`80` max) | `1` | `0.7 / 0.1` | Stop | Travel `range=8`, `dur=0.7` + LineArea `dur=3.5` (8 ticks) | **Stun `0.65 s`** + `40%` slow (`0.5 s`) + blocks projectiles (`r=1.6`) | `-100` |

---

### 2.3 Medium Melee Bruisers (Freya, Raigon, Ruh Kaan)

#### Freya (`Ravener`) — `Kits/Freya/FreyaKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Bash (3-hit) | `10 / 10 / 14` (+`2` vs Static) | `0` (`0.2` 3rd) | `0.3/0.2` (`0.35/0.15` 3rd) | `0.8` (`0.6` 3rd) | Cone `r=1.9`, `90°` | 3rd hit KB `0.8 m / 0.15 s` | `+5` |
| **M2** | Storm Mace | `12` dmg | `3` | `0.3 / 0.2` | Stop | Proj `range=9`, `spd=24` | Applies `Static` (`3 s`); vs Static: KB + **Wall → Incap `1.5 s`** | `+6` |
| **Space** | Spring | `0` dmg (`+haste`) | `8` | `0.1 / 0.2` | Stop | TravelBuff `maxR=4.5`, `dur=0.45` | Self haste `1.5 s` + next M1 mini-KB `0.6 m` | `+0` |
| **EX-Space** | Shock Vault | `0` dmg (`+haste`) | `8` | `0.1 / 0.2` | Stop | TravelBuff `maxR=5.5`, `dur=0.5` | Self haste `2.0 s` + pulls/triggers Static | `-25` |
| **Q** | Electric Shield | `18/15/12` shield (per enemy hit) | `8` | `0.1 / 0.1` | `1.0` | Trance `dur=1.0` (`-25%` slow) | Trigger → pulls nearby enemies (`6 m / 0.7 s`), `Static` `3 s`, GradualSlow `2 s`, shield `3 s` | `+6` |
| **E** | Thunderclap | `10` (+`6` vs Static) | `8` | `0.1 / 0.4` | Stop | Hop-in-place `dur=0.4` (i-frame), AoE `r=2.5` | `Static` `3 s` + Slow `1.0 s` + KB `0.6 m` | `+5` |
| **EX-E** | Thunderslam | `12` (+`8` vs Static) | `8` | `0.1 / 0.4` | Stop | Hop + Line `range=6.5`, `r=1.0` | `Static` `3 s` + GradualSlow `1.5 s` + KB `0.6 m` | `-25` |
| **R** | Charged Strike | `14` dmg + `14` shield/hit | `15` | `0.25 / 0.2` | `0.75` | AreaMelee `r=2.7`, `170°` | `Static` `3 s` + shield `3 s` | `-25` |
| **F** | Lightning Strike | `45` (+`15` vs Static = `60`) | `1` | `0.1 / 0.2` | Stop | TravelBuff `range=0.5–7`, `dur=0.3`, AoE `r=3.0` | `Static` `3 s` + KB `1.0 m / 0.2 s` | `-100` |

#### Raigon (`Swordmaster`) — `Kits/Raigon/RaigonKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Sword Slash (2-hit) | `10` dmg | `0` | `0.35 / 0.25` | `0.8` | Cone `r=2.0`, `90°` | Builds 1 weapon charge (max 3) | `+6` |
| **EX-M1** | Slicing Winds | `10` melee + `10` proj, `12–14` heal | `0` | `0.5 / 0.2` | `0.75` | Piercing proj `range=4.5`, `spd=10` | Activates ranged cleave buff (reduces M2 CD `-1 s`) | `-25` |
| **M2** | Retribution | `11` (+`3`/chg) + `7` (+`2`/chg) heal | `5` | `0.1 / 0.1` | Stop | Dash `range=3.25`, `dur=0.2` + Channel `r=2.4`, `120°` | KB `0.5 m / 0.15 s`; heals Raigon per hit | `+7` |
| **Space** | Heavenly Strike | `20` dmg | `8` | `0.1 / 0.1` | Stop | TravelBuff `range=4–5.75`, `dur=0.55`, strike `r=2.25` | — | `+7` |
| **Q** | Parry | `14` counter melee | `8` | `0.1 / 0.1` | Stop | Trance `dur=1.5` (`-25%` slow); deflects all direct hits | Melee hit → auto counterattack (`r=2.0`); rite `Riposte` recast AoE stun | `+0` |
| **E** | Seismic Shock | `10` dmg | `9` | `0.8 / 0.3` | Stop | Proj `range=10`, `spd=18` | **Airborne Launch `1.6 s`** (`StunDuration=1.4`, `KB=2 m`) | `+7` |
| **EX-E** | Tectonic Shock | `10` dmg | `9` | `0.6 / 0.3` | Stop | Proj `range=10`, `spd=15` | **Launch `1.6 s` → Incapacitate `1.7 s`** on landing | `-25` |
| **R** | Dragon Palm | `10` (+`10` wall) | `15` | `0.2 / 0.05` | Stop | Dash `range=4.0`, `dur=0.25` | KB `5 m / 0.3 s` + GradualSlow; **Wall → `+10` bonus dmg** | `-25` |
| **F** | Wrath of the Tiger | `20` dash + multi-slash AoE | `1` | `0.8 / 0.3` | Stop | Dash `range=9.5`, `dur=0.25` → AreaSlash `r=5`, `dur=3.0` (15 ticks) | UnHitable/Immaterial during slashes | `-100` |

#### Ruh Kaan (`Harbinger`) — `Kits/RuhKaan/RuhKaanKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Defiled Blade (2-hit) | `8` (+`2` vs Curse) | `0` | `0.35 / 0.2` | `0.8` | Cone `r=1.9`, `90°` | Bonus vs Cursed; heals via Curse/rites | `+5` |
| **M1 (Chg)** | Charged Defiled Blade | `18` (+`2`) + **`12` self-heal** | `8 s` timer | `0.35 / 0.2` | `0.8` | Cone `r=2.4`, `140°` | **Silence `0.3 s`** + `Curse` (`2.5 s`) | `+5` |
| **M2** | Shadowbolt | `30` dmg | `5` | `1.0 / 0.2` | Stop | Proj `range=11`, `spd=26` | KB `0.8 m / 0.2 s` | `+9` |
| **Space** | Sinister Strike | `12` dmg | `8` | `0.1 / 0.2` | Stop | TravelBuff `range=3–4.5`, `dur=0.25–0.3`, AoE `r=2.0` | KB `0.8 m / 0.2 s` | `+6` |
| **EX-Space** | Reaping Scythe | `7 × 6` (`42`) + `7 × 6` heal | `8` | `0.2 / 0.2` | Stop | Spin channel `dur=1.5 s` (6 ticks), `r=2.0` | Self-sustain spin | `-25` |
| **Q** | Consume | Negates attacks + recharges M1 | `8` | `0.1 / 0.6` | `1.0` | DirShield `r=1.25`, `180°`, `dur=1.5` | Trigger → refills weapon charge (`Rage=1`) + resets M2 + GradualSlow `1.5 s` | `+0` |
| **E** | Claw of the Wicked | `12` dmg + **`12` self-heal** | `7` | `0.5 / 0.3` | `0.4` | Proj `range=7.5`, `spd=24` | **Pulls enemy to Ruh Kaan** (`KB=7 m / 0.4 s`) | `+7` |
| **EX-E** | Claw of the Undying | **`24` ally heal** + `8` self-heal | `7` | `0.3 / 0.3` | `0.5` | Proj `range=10`, `spd=32` | **Pulls ally to safety** (max `9 m`) | `-25` |
| **R** | Nether Void | `0` dmg + `Curse` (`2.5 s`) | `15` | `0.1 / 0.2` | Stop | Blink TravelBuff `maxR=8`, `dur=0.2`, AoE `r=1.6` | Instant i-frame reposition + AoE Curse | `-25` |
| **F** | Shadow Beast | M1: `20` dmg/`16` heal; M2: `20` dmg/`16` heal | `1` | `0.6 / 0.1` | Stop | Transform `dur=5.0 s`; AreaMelee `r=2.5`, `160°`; Claw `range=10` | M2 pulls (`4 m`), M1 cleaves; replaces M1/M2 | `-100` |

---

### 2.4 Agile Melee (Croak, Jamila, Shifu)

#### Croak (`Ranid`) — `Kits/Croak/CroakKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Blade Flurry (2-hit / Chg) | `6` (`12` chg / `8` Camo) | `0` | `0.3 / 0.15` | `0.7` | Cone `r=1.9` (`2.4` chg), `90°` (`140°` chg) | Fast attack-speed charges (`4` quick swings); Camo M1 → **Stun `1.0 s`** | `+3` (`+6` chg) |
| **M2** | Toxin Muck | `6` + `8` DoT; `6` + `8` self-heal | `5` | `0.2 / 0.2` | Stop | Throw `maxR=8`, `flight=0.8 s`, `r=2.0` | `Toxin` (`8` dmg + `8` self-heal over `5 s`, 4 ticks) | `+5` |
| **EX-M2** | Sludge Spit | `10` + `8` Toxin | `5` | `0.3 / 0.15` | Stop | Proj `range=10`, `spd=26` | **Blind `3.0 s`** (`VisionRangeMultiplier=0.8`) + Toxin | `-25` |
| **Space** | Frog Leap (+Recast) | `16` dmg (×2 with recast) | `10` | `0.1 / 0.1` | Stop | TravelBuff `range=4–5.75`, `dur=0.55`, `r=1.6` | Recharges M1 flurry; **Recast leap** within `3.0 s` | `+5` |
| **Q** | Camouflage | Stealth (`+40%` haste) | `8` | `0.1 / 0.25` | Stop | Stealth Buff `dur=2.0 s` (Immaterial) | M1 from stealth → **Stun `1.0 s`** | `+0` |
| **EX-Q** | Deceit | Stealth (`+40%` haste) | `8` | `0.1 / 0.1` | Stop | Stealth Buff `dur=2.0 s` | M1 from Deceit → **Incapacitate `2.7 s`** + re-stealths | `-25` |
| **E** | Noxious Lunge | `14` dmg | `9` | `0.1 / 0.2` | Stop | Dash `range=5.5`, `dur=0.35`, `r=1.0` | Piercing dash (rite adds `Immobilize 1.0 s`) | `+4` |
| **R** | Toxin Blades | `+2` bonus dmg + Toxin on M1 | `15` | `0.1 / 0.1` | Stop | Self buff `dur=3.0 s` (recharges M1 flurry) | Each M1 applies `Toxin` (`8` dmg + `8` heal) | `-25` |
| **F** | Venom Wind | `6 × 3` + `38` burst (`56`) | `1` | `0.8 / 0.2` | Stop | Dash `range=10`, `dur=0.5`, `r=1.0` | Delayed AoE explosion (`r=2.0`) after `2.0 s` | `-100` |

#### Jamila (`Stalker`) — `Kits/Jamila/JamilaKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Assassin's Cut (4-hit) | `6 / 6 / 6 / 16` | `0` (`0.2` 4th) | `0.15/0.1` (`0.35/0.2` 4th) | `0.7` (`0.9` 4th) | 1–3: `range=1.7`; 4th: Cone `r=2.3`, `110°` | Fast 3-tap into heavy 4th finisher | `+3 / +3 / +3 / +5` |
| **M2** | Shuriken (`ShadowStar`) | `20 / 14 / 8` (bounces) | `5` | `0.5 / 0.2` | `0.5` | BouncingProj `range=8`, `spd=22`, `maxHits=3`, bounce `r=4` | Slow `30%` (`1.5 s`) | `+4` |
| **EX-M2** | Blood Kunai | `8` dmg + `20` return self-heal | `5` | `0.3 / 0.2` | `0.8` | Proj `range=9.5`, `spd=28` + return proj | **Weaken `50%` (`2.0 s`)** | `-25` |
| **Space** | Elusive Strike | `12–20` dmg (charge-scaled) | `9` | `0.8 / 0.1` | Stop | Charge Dash `range=4–8.5`, `dur=0.35–0.55` | **Wall contact → Wall-Bounce leap (`ElusiveStrikeWall2`, `range=6.5`) + Stun `2.0 s`** | `+4` |
| **EX-Space** | Puncturing Strike | `12 + 12` (dash + return) | `9` | `0.1 / 0.2` | Stop | Dash `range=6`, `dur=0.35` + return dash | **Incapacitate `2.0 s`** + GradualSlow | `-25` (`+4`) |
| **Q** | Shadow Stalk | `14` shadow strike | `8` | `0.1 / 0.3` | Stop | Trance `dur=1.2` (`-55%` slow) | Trigger → Immaterial `0.75 s` + Stealth `2.5 s` + Phantom Cut mark | `+0` |
| **E** | Hook Shot | `8` proj + `8` dash strike | `9` | `0.4 / 0.1` | `0.7` | Proj `range=9`, `spd=24` → `HookShotDash` | Pulls enemy & dashes Jamila to meet mid-air; **hooks onto walls** | `+3` |
| **R** | Deadly Blow | `20` dmg + **`20` self-heal** | `15` | `0.6 / 0.3` | `0.8` | Cone `r=2.4`, `110°` | **Stun `0.25 s`** | `-25` |
| **F** | Phantom Shadow | `18` dash + channeled strikes | `1` | `0.5 / 0.2` | Stop | **Living summon** (`50 HP`, `dur=4.5 s`), dash `range=9` | Autonomous clone chases & strikes; Phantom Cut delayed dmg | `-100` |

#### Shifu (`Spearmaster`) — `Kits/Shifu/ShifuKit.cs`
| Slot | Ability | Dmg / Heal / Shield | CD (s) | Cast / Post (s) | Move | Range / Radius / Geometry | CC / Displacement & Duration | Energy |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Spear Slash (2-hit) | `10` dmg | `0` | `0.35 / 0.25` | `0.8` | Cone `r=2.0`, `90°` | Builds 1 weapon charge (max 3); KB `0.7 m` | `+5` |
| **M2** | Impale | `10` (+`5`/chg, max `25`) | `2` | `0.3 / 0.1` | Stop | Dash `range=1.5`, `len=2.6`, `r=0.8`, `dur=0.15` | KB `1.0 m / 0.3 s` | `+6` |
| **Space** | Fleetfoot | Immaterial + UnHitable + haste | `11` | `0.1 / 0` | `1.0` | Self Buff `dur=1.3 s` (attack-speed / haste; `Weaken 50%` self) | Full i-frame mobility while walking/attacking | `+0` |
| **EX-Space** | Tempest Rush | Immaterial + `14` heal/hit | `11` | `0.1 / 0` | `1.0` | Self Buff `dur=1.8 s` | Longer i-frame + heavy lifesteal on M1 | `-25` |
| **Q** | Kunju | `16` self-heal + teleport | `8` | `0.1 / 0.2` | Stop | Trance `dur=1.2 s` | Trigger → teleports behind attacker (`dur=0.15`), heals `16`, empowers M1 | `+0` |
| **E** | Javelin (2 charges) | `12` dmg | `10` (×2) | `0.25 / 0.2` | `0.4` | Proj `range=9`, `spd=22` → `JavelinBuff` travel | **Pulls Shifu to hit enemy OR wall** (`dur=0.2–0.4 s`) | `+8` |
| **EX-E** | Harpoon (2 charges) | `16` dmg | `10` (×2) | `0.35 / 0.2` | `0.4` | Proj `range=9`, `spd=27` | **Pulls enemy to Shifu** (`KB=4.5 m`) or pulls Shifu to wall | `-25` |
| **R** | Tendon Swing | `12` dmg | `15` | `0.5 / 0.2` | `0.75` | AreaMelee `r=2.6`, `150°` | **Incapacitate `2.3 s`** | `-25` |
| **F** | Whirlwind | `112` total (12 ticks) + `30` shield | `1` | `0.2 / 0.2` | Mobile (`+20%`) | Channel `dur=2.75 s`, AoE `r=2.0` (`IgnoreKnockbackInterrupts`) | High sustained AoE spin (drains `25 + 75` energy) | `-100` |

---

### 2.5 Contrast Champions (Ulric — Melee Support; Pearl & Oldur — Ranged Supports)

| Champ | M1 | M2 (3 Charges, `CooldownBooster`) | Space | Q | E | R (`-25 E`) | F (`-100 E`) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **Ulric** (`240 HP`, `3.9 m/s`) | `10` melee (`r=1.9`, `+6 E`); **Charged (8 s)**: `20` AoE (`r=2.4`, `140°`) + **Stun `0.5 s`** | **Holy Light**: `14` AoE heal (`r=1.4`, `maxR=10`, CD `5.5 s`, `-0.5 s`/hit) | **Intervene**: `4–6 m` dash (`12` dmg/`9` heal, CD `7 s`); **EX Crusade**: `10 m` pierce dash + GradualSlow `1.5 s` | **Divine Shield**: DirShield `150°`, `1.5 s`, fires `12` pierce proj; **EX Sanctuary**: `18` AoE heal + `18` shield (`r=4`) | **Smite**: 3-shot buff (`14` dmg each, `range=8.5`, CD `9 s`) + KB `3 m` | **Lawbringer**: hop + `10` dmg proj (`range=6`) + **Stun `1.8 s`** | **Aegis of Valor**: boomerang `28–44` dmg (`range=11`) + **Incap `2.2 s`** + `+25%` team buff |
| **Pearl** (`190 HP`, `3.75 m/s`) | `15` proj (`range=7.6`, `spd=20`, `+7 E`); **Charged**: `22` + **Silence `1.0 s`**; **EX Overflow**: instant charge | **Healing Wave**: 3-bolt channel (`7 × 3 = 21` heal, CD `7 s`) | **Dive**: `7 m` TravelBuff (`dur=0.5`, CD `10 s`) + recharges M1 | **Tidal Wave**: Trance `1.2 s` → `15` dmg + `12` heal + KB `3.5 m` + recharges M1 | **Bubble Barrier**: `r=1.6` slow-zone `4 s` (slows projs to `3%` spd); **EX Unstable**: `26` AoE + KB `3.6 m` | **Bubble Shield**: `26` shield (`2.5 s`, `maxR=15`) + dispel | **Jaws**: Throw `maxR=11`, `1.0 s` delay → eats enemies `2.6 s` + `20` dmg + recast spit |
| **Oldur** (`210 HP`, `3.75 m/s`) | `10` + `10` delayed DoT (`3.5 s`), `range=7.6`, `+7 E`; **EX Chrono Bolt**: `18` dmg (`range=11`) + instant detonate | **Rejuvenating Sands**: `12` + `6` HoT (`3.5 s`), `range=10`, CD `6 s` | **Shifting Sands**: `5–8 m` TravelBuff (`8` dmg/`12` heal, Slow `33%` `2 s`, CD `9 s`) | **Time Bender**: DirShield `180°`, `1.2 s`, catches proj + `4.5 s` recast; **EX Chronoflux**: reflects projs `2 s` | **Quicksand**: Throw `maxR=9`, `0.95 s` delay, `18` dmg + GradualSlow `1.0 s` (CD `7 s`) | **Stone Glass**: `r=1.8` **Petrify `2.7 s`** (`20` shield) + KB `1.5 m` | **Time Travel**: `1.5 s` stasis on ally → `0.5 s` dash (`maxR=9.5`, `r=2.2`) + stun/dispel |

> **Contrast takeaways**: Ranged supports trade `50–70` HP and `0.25–0.45 m/s` move speed for `7.6–11 m` ranged M1/M2/E, 3-charge `14–21` heals, and longer hard CC (`2.7 s` Petrify, `1.8 s` Stun, `2.6 s` Jaws). Melee champions have `1.9–2.2 m` basic cones, faster move speed (`4.0–4.2 m/s`), and higher HP (`220–260`).

---

## 3. Engine Building Blocks (What the Data-Driven Server Already Models)

*Sources: `Components/Projectile.cs`, `Strikes/*.cs`, `Movement/Displacement.cs`, `Effects/Buffs.cs`, `Effects/Damage.cs`, `Effects/Applications.cs`, `Cast/AbilitySystem.cs`, `Sim/MatchSim.cs`, `Sim/SimGameMode.cs`, `Sim/SimKits.cs`, `Kits/HOST-CONTRACT.md`.*

### 3.1 Projectile Templates (`Components/Projectile.cs`, `specs/projectile.md`)
All projectiles step **before** characters move, using swept circle-vs-segment tests (`Radius + target.SpellCollisionRadius`) against pre-move poses (`k-1`), skipping `IsDead` and `IsUnHitable` (not `IsImmaterial`).
- **`Projectile` (id `25`)**: Linear or `PositionCurve`-shaped flight (`pos = Start + Dir * Range * Curve(u)`), optional `SidePositionCurve` lateral S-curves (Zander `TrickShot`). Supports `PiercingProjectile = True` (continues to range end, records `PierceHits`), `DestroyOnMapCollision = False` (wall bounce/reflection, e.g. Zander `GrandConjuration`), `IsReflectable`, `CanBeDestroyedBySpells`, and `Redirect()` (changes `StartPosition`, `Direction`, `Owner`, `Team`, resets flight age via `ReflectTime`).
- **`PriorityCollision` component**: Hits both enemies and allies with separate radii (`Radius` vs `PriorityCollisionRadius`, enemies prioritized over allies; e.g. Poloma `SoulBolt`, Zander `TrickShot`).
- **`BouncingProjectile` (id `1176536188`)**: Holds at hit target for `BounceDelay` (`0.15–0.33 s`, `IsDelayingBounce = true`), then launches a new bounce leg toward another target within `BounceTargetingRange` (`4–7 m`) up to `MaximumHits` (`3`; e.g. Jamila `ShadowStar`, Poloma `MalevolentSpirit`, Iva `Tazer`, Jumong `GuidedArrow`).
- **`AOEProjectile` (id `1689949298`)**: Lobbed directly to `TargetPosition` with `LifeTime = |Target - Start| / Speed` (e.g. Lucie `HealingPotion`).
- **`CurveProjectile` / `CurveProjectile2` (ids `65219761`, `528911895`)**: Boomerang / curved-path projectiles that return to owner (`Ulric AegisOfValor`).

### 3.2 Strikes: `Melee`, `Throw`, `AreaObject`, `PBAoE`, `Beam` (`Strikes/*.cs`, `specs/melee-throw-area.md`)
- **`Melee` (id `71616007`)**: Instant one-tick hit test on spawn tick using `owner.AimDirectionOffset`. Supports cone (`GeometryMath.CircleVsCone(pos, Radius, dir, Angle, targetPos, targetRadius)`) and thick-line (`UseLineCollision = True`, `CircleVsThickLine`, e.g. Thorn `RootClawThird` `range=3.5, width=0.5`). `AreaMelee = False` picks single best target (inner `10°` cone first, then nearest); `AreaMelee = True` cleaves all candidates (Freya `ChargedStrike`, Rook `Smack`, Shifu `TendonSwing`, Ruh Kaan `FangOfTheFaceless`).
- **`Throw` (id `497338452`)**: Targets `Start + unit(AimDirection) * clamp(AimLength, MinRange, MaxRange)`. **Flies over all interior walls** (no path wall clamp; only endpoint validated via `GetValidPositionAlongLine`). Lands after `TimeUntilHit` (`0–1.0 s`), resolving circle AoE (`Radius + target.SpellCollisionRadius`) and optionally spawning `ObjectType` / `CreateObject` / `AreaSpell` at `TargetPosition` (e.g. Pestilus `Queen`, Blossom `MrStumpy`, Rook `BoulderToss`, Pearl `BubbleBarrier`).
- **`AreaObject` (id `274893508`)**: Persistent ground circle or capsule/line (`StartPosition`, `Position`, `Direction`; e.g. Ashka `FireWallLine`, Thorn `DeadRootsLineArea`, Destiny `PlasmaWall`). Can expire on `Duration` or pulse `TickCount` times via the `Ticks` component (pulses fire one tick early with look-ahead `age(k+1) >= i*D/N` and remove on last tick).
- **`PBAoE` (id `1903675547`)**: Point-blank AoE centered on caster; resolves on `spawn + 1` tick (`ImpactDelay = 0`) and lingers for `Lingering` (`0.25 s`; e.g. Poloma `SpiritRift`/`SoulDrain`).
- **`Beam` (id `1736439303`)**: Channeling buff on caster that rotates `Direction` toward `AimDirectionOffset` at `ChannelRotationSpeed` (e.g. Sirius `AstralBeamBuff` `1.35 rad/s`, `Length=10, Radius=0.4`, pulsing every `250 ms`).

### 3.3 `Living` Summons & Timer-Driven Entities (`Sim/MatchSim.cs`, `Kits/Pestilus/PestilusKit.cs`, `Kits/Blossom/BlossomKit.cs`)
The engine natively models targetable, destructible summons (`Is("Living") && !Is("Character")`) with `MaxHealth`, `PhysicsCollisionRadius`, `Mass = 0` (immovable in `DynamicSpatialCollision`, so champions cannot push them aside; `specs/oracle-findings.md` §3b), `Ticks` timers, and optional `RecastBuff` hooks:
- **Pestilus `Queen`**: `30 HP`, `5.0 s` duration, `Radius = 2.5 m`, `Ticks = 8` (heals allies `2 HP` per tick = `16` total), opens `QueenRecastBuff` on spawn (allows recast explosion), bursts `Panic` + AoE on expiry/recast (`PestilusKit.cs` L265–314).
- **Blossom `MrStumpy` (Tree of Life) / `ForestSanctuary`**: `30 HP` / `50 HP` (`45/65 HP` with `HealthfulBark`), `5–6 s` duration, `Radius = 3.3–4.0 m`, `Ticks = 5 / 4`, pulses initial heal + timed AoE heals via `KitTicks.Due` (`BlossomKit.cs` L380–417).
- **Jamila `PhantomShadow`**: `50 HP`, `4.5 s` duration, autonomous clone that executes `PhantomShadowDash` (`range=9`) and `PhantomStrikeChannel` (`Ticks`) on enemies (`JamilaKit.cs` L535–578).
- **Zander `MirrorImage` / `ThePrestige`**: `30 HP` (`4 s`) / `50 HP` (`6 s`) stationary clones that mirror caster projectiles; **Alysia `PolarBarrier` (`20 HP`) / `SnowboardLauncher` (`40 HP`, `3 s`, `Ticks=5`)**.
- **Rule**: Summons take damage and can be killed early, trigger body collision (`Mass = 0`), can be healed if scripted, and do **not** award `EnergyGain` on hit.

### 3.4 Displacements (`Movement/Displacement.cs`, `specs/movement.md`)
All displacements share one curve-driven formula (`desired = P0 + (TargetPosition - P0) * Curve(u)`), newest displacement on a target wins and replaces the older one:
- **`Dash` (id `1976537500`)**: Fixed `Range` (or clamped `[DashMinRange, Range]` with `UseMinRange = True` and distance-scaled `Duration`). Sets `IsTravelling`, `IsMovementControlled`, `IsMovementImpaired`, `IsInterrupted`, `IsImmaterial` (passes through body push), and optionally `IsUnHitable` (via `DashOptions.Unhittable`). Stops on contact via `ForcedStop` (`Intervene`, `DragonPalm`) or removes on contact (`MoltenFist`), or slides along walls (`CollisionFlags = 87`, cannot cross `LowBlock`).
- **`TravelBuff` (id `282682464`) & Curve-Travel Buffs**: Leaps/teleports with `PreWaitTime` / `PostWaitTime`, `[MinRange, MaxRange]` clamp, optional `UseDistanceFraction` duration scaling, and `TravelOptions` per phase (`IgnoreWalls` sets `CollisionFlags = HighBlock` only so leaps cross all `LowBlock` arena pillars; `Unhittable` grants full i-frames; `InvisibleModel`/`InvisibleHud` for subterranean/disappear moves). `MaxRange = 0` creates an in-place i-frame hop (`ThunderClap`, `CrushingBlow`, `LawBringerLeap`).
- **`Knockback` (id `39`) & `KnockbackWallEffect`**: Separate buff entity on victim using `ForceCurve` `(0,0,2.5,2.5) → (1,1,0,0)` (fast launch, smooth deceleration), sets `IsMovementControlled + IsTravelling + IsMovementImpaired` (never `IsStunned` on its own). Slides along walls via `SolveSlideCollision`. **Pulls** (`ClawOfTheWicked`, `EvilClutch`, `Harpoon`, `ElectricShield`, `RootClawKnockback`) use the exact same `Knockback` template aimed toward the caster.
- **Hook-projectile dashes (`MatchSim.cs` L1165–1210)**: Supported generically via `DashObject` + `DashRangeModifier` / `DashDurationModifier` (Jamila `HookShot` pulls enemy halfway while dashing caster halfway, or pulls caster to a wall).

### 3.5 Buffs, Stat Modification Stacking, and CC Vocabulary (`Effects/Buffs.cs`, `Effects/Damage.cs`, `specs/effects-and-buffs.md`)
- **Modification folding (`#AZb` / `Effects/Modifications.cs`)**: Exact retail priority-sorted list with 6 `StackType`s (`Additive`, `Multiplicative`, `MultiplicativeBaseAdd`, `Set`, `SetMax`, `SetMin`). Speed rules: `Slow` = `Multiplicative (1 - SlowFactor)` (multiple slows multiply); `Haste` / `Ignite` = `MultiplicativeBaseAdd (+h)` (additive with each other, folded before `Slow`); `MountBuff` = `Set (5.2)`.
- **Damage/Heal modifier fold (`Effects/Damage.cs` `HitModifiers`)**: Additive sum `max(0, 1 + sum)` across source `Empower`/`DamageFactor`/`Weaken` and recipient `Amplify`/`ArmorBreak`/`Judgement`/`Fortify`/`DamageReduction`/`HealingIncrease`/`HealingReduction`.
- **CC & Debuff Templates**:

| CC / Debuff Template | Character State Flags | `ResistanceTypeFlag` | `DestroyOnDamage` | Observed Kit Duration Range (Median) | Notes |
| --- | --- | --- | --- | --- | --- |
| **Stun** (`34`) / **FlyingStun** (`256798756`) | `MovementImpaired` + `Interrupted` + `RotationImpaired` | `1` (Stun) | No | `0.25–2.0 s` (med `0.5 s`; FlyingStun `0.7 s`) | Hard lockdown; cancels windups/channels |
| **Incapacitate** (`1092904491`) | Hard (`M + I + R`) | `1` (Stun) | **Yes (any dmg)** | `1.5–2.7 s` (med `2.0 s`) | Long setup/peel CC; breaks immediately on damage |
| **Petrify** (`1728721417`) / **Entangle** | Hard (`M + I + R`) | `1` (Stun) | Shield-break (`20` shield) | `2.2–3.0 s` (med `2.7–3.0 s`) | Grants `20` shield (`StoneGlass`, `EntanglingRoots`) |
| **Immobilize** (Root, `1652247682`) | `MovementImpaired` only | `4` (Slow) | No | `1.0–2.0 s` (med `1.6 s`) | Can still cast & turn (escapes/dashes free or move) |
| **Slow** (`37`) / **GradualSlow** (`2046833332`) | None (modifies `MovementSpeed`) | `4` (Slow) | No | Slow `0.5–2.2 s` (`1.0 s`); Gradual `0.25–3.0 s` (`1.5 s`) | `GradualSlow` starts at `0` speed (`SlowFactor=1`) & ramps linearly back to `1.0` |
| **Silence** (`1837717987`) | Blocks casts (`Interrupted` class) | `256` (Silence) | No | `0.3–1.0 s` (med `1.0 s`) | Free to walk; interrupts & blocks casting |
| **SpellBlock** (`567666372`) / **SpellPanic** | Cast-triggered carrier (`OnTargetCast`) | `16` (SpellBlock) | No | Carrier `0.5–1.2 s` → triggers `Panic 2.0 s` or `Silence` | Punishes casting during window (`MatchSim.cs` L1499) |
| **Panic** (`401866666`) / **SheepTrick** | `Interrupted` only (forced flee / wander) | `128` (Fear) | Threshold (`SheepTrick 20`) | `0.6–2.0 s` (med `1.5 s`) | Panic adds `+15%–30%` flee haste from applier |
| **Blind** (`368564081`) | None (reduces vision radius) | `4096` (Blind) | No | `2.0–3.0 s` | Presentation/vision restriction |
| **Weaken** (`876099280`) | None (modifies outgoing dmg) | `8` (Weaken) | No | `1.5–3.0 s` (med `2.0 s`) | Typical `WeakenFactor = 0.20–0.50` |
| **Amplify / ArmorBreak** (`37954740`) | None (modifies incoming dmg) | `32` (Amplify) | No | `3.0–4.0 s` | Typical `+20%` (`Rook ArmorBreak`) to `+25%` (`Infest`) |
| **Fortify** (`355366074`) | None (reduces incoming dmg) | `32` | No | `1.5–4.0 s` | Typical `15%–50%` damage reduction |
| **Knockback** (`39`) | `MovementImpaired` (+ `MovementControlled`) | `2` (Knockback) | No | `0.1–0.7 s` | Displacement only; no post-stun unless separate debuff |

### 3.6 Counters, Directional Shields & Trance Negation (`Sim/SimKits.cs` L158–205)
- **`IsDirectHit(o)`**: True for `Projectile`, `Melee`, non-knockback `Displacement` dashes, or objects with `IsMeleeAttack = True`. **False** for `Throw` landings, `AreaObject` pulses, `PBAoE`, and `Beam` — these **bypass counters** (a foundational Battlerite counterplay rule).
- **`Trance` (9 champions)** & **`DirectHitCounter`** (e.g. Rook `BerserkTrance`, Freya `ElectricShield`, Shifu `Kunju`, Raigon `Parry`, Jamila `ShadowStalk`, Thorn `BarbedHusk`): `360°` negation of any direct hit for `1.0–1.6 s` (most impose `-25%` to `-55%` self-slow or lock rotation). Triggers `OnNegated` kit hook (counter-burst, teleport, stealth, haste, shield, or counter-recast).
- **`DirectionalShield` (6 champions)** (Bakko `Bulwark` `180°`, Ruh Kaan `Consume` `180°`, Ulric `DivineShield` `150°`, Oldur `TimeBender` `180°`, Ezmo `ArcaneBarrier` `180°`, Blossom `Gust` `90°`): Negates direct hits only within `±Angle/2` of `target.Aim` for `1.2–1.5 s`, moving at full `1.0` speed (`CanMoveWhileCasting = True`). Can reflect projectiles (`Redirect`), charge weapon/bars, or open a `Counter`-triggered recast (`TimeBender`, `ShieldBash`).

### 3.7 Recasts (`Cast/AbilitySystem.cs` `RecastSpec`)
`RecastBuff` opens a secondary ability on a chosen slot for `Duration` (`2.0–4.5 s`, expiry grace `+0.25 s`, removed on recast post-cast end). Five engine-supported trigger types:
1. **`Release`**: Throw or plain buff opens window immediately (e.g. Sirius `Lunatic`, Thorn `Whiplash` via rite).
2. **`Hit`**: Projectile/melee hit opens window (e.g. `EvilClutch` → `Whiplash`).
3. **`TravelEnd`**: Opens at `PreWaitTime + Duration` (or dynamic dash end) of a `TravelBuff`/`Dash` (Croak `FrogLeap` recast, Jamila `ElusiveStrikeCharged`).
4. **`Counter`**: Opens once on `Negate()` of a Trance/DirectionalShield (Oldur `TimeBender`, Raigon `Parry` + `Riposte`).
5. **`Removal`**: Opens on projectile removal carrying `TargetPosition` (Poloma `SpiritGuide` / `SoulTransfer` teleport) or Living summon spawn (`Pestilus Queen`).
- Also supports `ResetCooldownOnRecast` (`True` restarts source CD on recast; `False` keeps original CD) and `WeaponChargeThreshold` (Jumong 3-stack recasts).

### 3.8 Stealth, `IsUnHitable`, `IsImmaterial` (`Effects/Buffs.cs` L90–110)
- **`IsUnHitable`**: Skipped by all projectile, melee, throw, and AoE hit tests (18 measured non-displacement buffs, e.g. Thorn `BurrowAlternate`, Shifu `Fleetfoot`/`TempestRush`, Poloma `OtherSide`, Jamila `ShadowStalkImmaterial`, Raigon `WrathOfTheTigerAreaSlash`, plus `TravelOptions.Unhittable` leaps).
- **`IsImmaterial`**: Skipped by champion-vs-champion body push (`DynamicSpatialCollision`, 26 measured buffs including all stealth buffs `NewCamouflage`, `Deceit`, `ShadowStalkStealth`, `InstinctStealth`, `Stealth`, and all dashes/travels). Does **not** by itself exempt from damage hits (`projectile.md` §5).
- **Stealth**: Sets `IsImmaterial` + `GradualHaste` (`+40%` fading), broken by any ability with `BreaksStealth = True` (`385/416` abilities; `31` preserve stealth).

### 3.9 Tether / Link Mechanics (`Kits/Poloma/PolomaKit.cs` L194–264)
- **Poloma `SoulBind` (enemy damage share)**: `Duration = 6.0 s`, `Radius = 5.0 m`, `DamageShareFactor = 0.30` (`0.50` with `DarkSouls`), `DamageAbsorbMax = 20`. Refreshes in place (`InPlaceBuffs`). When any bound enemy loses health, `SoulBindScript.Share` deals `30%` of that loss to all other same-owner bound enemies within `5 m` on the next tick (excluding marking hits and recursive share).
- **Poloma `SpiritLink` (ally heal share)**: `Duration = 6.0 s`, `Radius = 10.0 m`, `HealShareFactor = 0.50` (`0.80` with `ShimmeringBond`).
- **Host pattern**: Implemented via `KitScript` ledgers + host vitals callbacks (`OnDamaged`/`OnHealed`) or `OnHolderHit` (`Kits/HOST-CONTRACT.md`). Visual tether objects (`LinkEffectEventSpell`) exist for Pestilus `Bloodsucker`, Freya `ElectricShield` (`ChainEffect`), and Blossom.

### 3.10 Wall-Dependent Mechanics (`Movement/Displacement.cs`, `Sim/MatchSim.cs`, `Kits/Jamila/JamilaKit.cs`)
- **Wall-slam knockbacks (`KnockbackWallEffect`, `WallType = 15 = LowBlock|HighBlock|InvisWalls|NPCBlocker`)**: When a knocked-back enemy hits any outer wall or interior pillar, applies `WallCollisionBuffType`/`WallSlamDebuffType`:
  - Bakko `ShieldDash` / `ShieldSlam` → `Stun 0.45 s`; Freya `StormMace` (vs Static) → `Incapacitate 1.5 s`; Rook `Smack` → `Incapacitate 2.2 s`; Raigon `DragonPalm` → `+10` bonus damage; Ashka `Knockout` rite → `Stun 1.2 s`.
- **Wall-bounce dashes**: Jamila `ElusiveStrikeCharged` / `PuncturingStrike` / `PhantomShadowDash` (`SpellTypeBounce`, `WallType = 16`): hitting a wall launches `ElusiveStrikeWall2` (`PreWait 0.75 s`, `range = 6.5 m`, `Stun 2.0 s`). Rook `Belly Bounce` (`RookBall`, 1 bounce) and Destiny `Pinball` (3–5 bounces) reflect dashes off walls.
- **Wall-grappling pulls**: Shifu `Javelin`/`Harpoon` and Jamila `HookShot` pull the caster to the `WallPoint` if the projectile hits terrain instead of a champion (`MatchSim.cs` L1194–1198).
- **Wall-bouncing projectiles**: `DestroyOnMapCollision = False` (Zander `GrandConjuration` with `ArcaneShenanigans`).

### 3.11 Self-Damage / Health-Cost Abilities (`Kits/Pestilus/PestilusKit.cs` L418–448, `Vitals/Vitals.cs`)
- **Pestilus `Bloodsucker`**: Hitting an ally heals them and deals `SelfDamage = 15` to Pestilus (`d.Damage(ctx, o, o.Owner, 15, "SelfDamage")`).
- **Poloma `AncestralSpirit`**: Drains owner HP periodically while active.
- **Vitals interaction**: Self-damage goes through `Vitals.TakeDamage` — meaning it obeys shields and `MaxRecoveryHealth` (`40` recoverable gap) unless marked `Pure`. Health-cost designs in Battlerite are rare and always paired with high sustain (`Pestilus` heals off `Moth` drain ticks).

### 3.12 Kit Extension Surface (`Kits/KitApi.cs`, `Kits/HOST-CONTRACT.md`)
Any custom champion mechanic not purely expressed in `Gameplay.go.bin` constants plugs into `KitRegistry` via a `KitScript` with hooks `OnSpawn`, `OnTick`, `OnHit`, `OnMoved`, `OnNegated`, `OnHolderHit`, `OnRemoved`, and emits `KitEffect`s (`Damage`, `Heal`, `Shield`, `Energy`, `EnergyCost`, `ApplyBuff` with `Stacks`/`Amount`/`Payload`, `ExtendBuff`, `RemoveBuff`, `Knockback`, `Spawn`, `ReduceCooldown`, `ChargeProgress`, `ModifyState`, `RemoveSelf`), plus `KitTicks.Due(...)` for exact retail timer pulses.

---

## 4. Battlerite Structure

*Sources: `D:\Battlerite Private Sim Arena\champion-roster.json`, `specs/battlerites.md`, `Rites/RiteEngine.cs`.*

### 4.1 Loadout & Pool Rules
- **Loadout size**: **5 battlerites** picked before Round 1 (all 5 active from round start, synced in `BattleriteStateSystem.EquippedBattlerites`).
- **Pool per champion**: **14 to 18 battlerites** (430 active Arena rites across 28 champions in `champion-roster.json`, mean `15.4` per champion; 467 total `Upgrade` rows in `Gameplay.go.bin` including legacy/inactive rows).
- **Per-slot distribution (430 active Arena rites across 28 champions)**:

| Slot | Total Rites | Champions with ≥1 | Rites per Champion (Min–Max, Avg) | Typical Budget for a New Champion |
| --- | --- | --- | --- | --- |
| **M1** | 37 | 21 / 28 | `1–4` (avg `1.8`) | `1–2` rites |
| **M2** | 81 | 28 / 28 | `1–4` (avg `2.9`) | `3` rites |
| **Space** | 86 | 28 / 28 | `2–4` (avg `3.1`) | `3` rites |
| **Q** | 80 | 28 / 28 | `2–4` (avg `2.9`) | `3` rites |
| **E** | 80 | 28 / 28 | `2–3` (avg `2.9`) | `2–3` rites |
| **R** | 30 | 26 / 28 | `1–2` (avg `1.2`) | `1` rite |
| **F** | 30 | 28 / 28 | `1–2` (avg `1.1`) | `1` rite |
| **Passive** | 6 | 6 / 28 | `1` (avg `1.0`) | `0–1` rite |
| **Total** | **430** | **28 / 28** | **`14–18` (med `15`)** | **15 rites (standard)** |

### 4.2 Battlerite Functional Archetypes & Categories
- **Tooltip `UpgradeType` distribution** (from `Battlerite/Enums/UpgradeType.enum.sjson` across 430 active rites):
  - **Offense (1)**: `115` (`26.7%`) · **Control (5)**: `76` (`17.7%`) · **Mobility (2)**: `64` (`14.9%`) · **Defense (0)**: `49` (`11.4%`) · **Support (4)**: `46` (`10.7%`) · **Mixed (6)**: `41` (`9.5%`) · **Utility (3)**: `39` (`9.1%`).
- **Engine implementation classes (`specs/battlerites.md` §2, 467 total `Upgrade` rows)**:
  1. **Trigger / Add Effect (`242` multi-label / `208` primary)**: Adds a new buff, debuff, shield, recast, or spawned object on cast/hit/expiry (e.g., Bakko `Hamstring` adds `1.2 s` GradualSlow to M2; Thorn `Grounding Grasp` adds `1.5 s` AoE Root to Q; Thorn `Fearsome Uprootal` grants `14` shield on Space).
  2. **Numeric Empower (`129` multi-label / `42` primary)**: Additive (`BonusDamage +2..+6`, `BonusDuration +0.5 s`, `BonusHealing +2..+6`) or multiplicative (`RangeFactor +0.15..+0.20`, `RadiusFactor +0.10`). E.g. Rook `Rook Smash` (`+4` M2 dmg), Thorn `Branch Out` (`+20%` M1 range, `+4` dmg).
  3. **Variant / Replace / Recast (`68` primary)**: Swaps an ability for an extended version (`34` Replace, e.g. Bakko `Heroic Leap`, Rook `Crushing Leap`, Thorn `Branch Out`), grants a recast (`21` Recast, e.g. Bakko `Shield Bash` on Q, Thorn `Whiplash` on Q, Rook `Belly Bounce` on Space), or triggers a free extra ability (`17` Grant, e.g. Thorn `No Escape` triggers Burrow on F).
  4. **Resource / CD / Charges (`64` multi-label / `37` primary)**: Static CD reduction (`-1.0` to `-2.0 s`, e.g. Thorn `Sinister Sap` `-1.5 s` E CD, `Critical Backlash` `-2.0 s` R CD), hit-triggered CD refund (Bakko `Howling Axes` `-1.75 s` M2 CD on hit; Rook `Pummel Rush` `-0.4 s` Space CD per M1 hit), or bonus charges/energy (`Deep Burrow` `+3` energy).
  5. **Bespoke / Utility (`112` primary)**: Mechanic-bending hooks (`Rook Raging Bull` makes Space pass through enemies; `Bakko Mobile Defence` `+45%` haste during Q; `Bakko The Red Axe` heals `2 + 2/charge` on M2).

---

## 5. Arena Constraints & Match Economy

*Sources: `work/arena-native/rules/README.md`, `work/arena-native/rules/ArenaMatch.cs`, `Sim/SimGameMode.cs`, `specs/vitals.md`, Mount Araz - Day (`37bc7bd5353c26b4e93cb844b3c67c12.clg` / `.smo`).*

### 5.1 Match Structure & Timing
- **Formats**: Equal teams — **1v1** (2 seats), **2v2** (4 seats), or **3v3** (6 seats). First team to **3 round wins** (best of 5) wins (`ArenaRules.WinsRequired = 3`). Simultaneous final-tick team wipes score as a draw and replay.
- **Round clock**: **`90 s`** of active combat (`ArenaRules.RoundSeconds = 90`, `2700` ticks at 30 Hz), preceded by `10 s` opening elevator (or `20 s` battlerite picking + `8 s` countdown on later rounds), followed by `1 s` round-end delay + `11 s` post-round.
- **Sudden Death Vortex (`SuddenDeathFog` / `SuddenDeathDebuff`)**: Starts at `t = 90 s` centered at `(0.04, 0.03)` on Mount Araz:
  - Shrinks **`38 m → 8 m`** over `25 s` → holds at **`8 m`** for `20 s` → shrinks **`8 m → 5 m`** over `13 s` → holds at **`5 m`** for `20 s` → shrinks **`5 m → 0 m`** over `13 s` (total `91 s` to full collapse).
  - Outside the ring: `1.0 s` initial exposure grace, then **`15` Pure damage every `1.0 s`** (shield absorbs first, remaining health loss reduces `MaxRecoveryHealth` 1:1).

### 5.2 Mount Araz - Day Layout (`.clg` & `.smo` Measured Geometry)
- **Total outer footprint (`Poly 0`, `LowBlock`)**: **`54.2 m × 31.2 m`** (`x ∈ [-27.2, +27.0]`, `y ∈ [-15.6, +15.6]`).
- **Active combat arena** (excluding left/right spawn alcoves blocked by `HighBlock + SpawnBlock` gates `Poly 5–8` until round start): roughly **`40 m × 31 m`** (`x ∈ [-20, +20]`, `y ∈ [-15.6, +15.6]`).
- **Team spawns**:
  - Team 1 (West): `(-19.25, ±1.50)` and `(-21.50, 0.00)`
  - Team 2 (East): `(+19.25, ±1.50)` and `(+21.50, 0.00)`
  - Distance from spawn to center orb: **`~19.3 m`** (~`3.7 s` mounted at `5.2 m/s`, ~`4.8 s` walking at `4.0 m/s`).
- **4 Point-Symmetric Interior Pillars (all `LowBlock`)**:
  - Northwest outer (`Poly 1`): center `(-8.44, +4.65)`, size `3.74 × 2.49 m`
  - Southwest inner (`Poly 2`): center `(-6.06, -4.81)`, size `3.91 × 4.63 m`
  - Northeast inner (`Poly 3`): center `(+6.05, +4.74)`, size `3.76 × 4.57 m`
  - Southeast outer (`Poly 4`): center `(+8.42, -4.70)`, size `3.82 × 2.42 m`
  - **Gameplay implications**: Center orb (`0, 0`) sits in an open ~`10 m`-wide bowl flanked by inner pillars `~4.8 m` away — well within wall-slam range (`5–6 m` knockbacks like Bakko EX-E, Rook R, Raigon R) and well within leap range (`4.5–8 m` `TravelBuff`s jump straight over `LowBlock` pillars). Any summon or zone with `radius > 3.5 m` controls an entire lane between pillars.

### 5.3 Arena Objectives & Recovery Health (`MaxRecoveryHealth`) Economy
- **Recovery Health (the 40-HP grey bar, `specs/vitals.md` H1–H5)**:
  - No passive HP regen. After any direct/periodic damage, `MRH = min(MRH, Health + 40)`.
  - Ordinary ability/buff heals **cannot** heal above `MRH`. Therefore, losing `> 40` net HP in a single burst trade causes **permanent max-HP loss** for the rest of the round!
  - Only **map pickups** raise `MRH` (`+HealthGain / 2`, capped at `MaxHealth`), making mid-map control mandatory.
- **Center Orb (`RiteOfBonesObject`, at `(0, 0)`)**:
  - **`60 HP`**, spawns every **`20 s`** (`RiteOfBonesSpawner.SpawnTime = 20`).
  - Last-hit team's living members split reward (`specs/vitals.md` T5):
    - 1 alive: `+20` HP (`+10` MRH) + `+50` Energy
    - 2 alive: `+10` HP (`+5` MRH) + `+25` Energy each
    - 3 alive: `+10` HP (`+5` MRH) + `+25` Energy each
  - **Orb-securing threshold**: Bruisers need a reliable `20–30+` burst combo (e.g., Bakko M2 `28`, Rook M2 `18` + E `16`, Ruh Kaan M2 `30` / Chg M1 `18`, Raigon Space `20` + M2 `20`) to contest the `60 HP` orb cleanly.
- **Map Shards (Mount Araz `.smo`)**:
  - **4 Health Shards** tucked behind outer pillars (`(±8.3, ∓3.0)` and `(±9.9, ∓3.8)`): `+12` HP (`+6` MRH), `25 s` spawn/respawn.
  - **4 Energy Shards** tucked behind inner pillars (`(±4.3, ±4.7)` and `(±5.8, ±3.1)`): `+8` Energy, `25 s` spawn/respawn.
- **Soul Orb (`SoulOrb`)**: Dropped where a champion dies (`0.5 s` pickup delay); living teammates pick up **`+24` HP (`+12` MRH)** and **`+75 / 50 / 25` Energy** (depending on dead ally's energy breakpoints).

---

## 6. Inferred Design Heuristics for a New Melee Bruiser

Synthesizing all 9 melee kits (`Bakko`, `Rook`, `Thorn`, `Freya`, `Raigon`, `Ruh Kaan`, `Croak`, `Jamila`, `Shifu`) and the Arena rules:

### 6.1 Getting In (Gap-Closer & Mid-Range Budget)
Every single viable Battlerite melee champion has **at least 2 ways to close or invert distance** (because ranged champions have `7.6–11 m` reach + a `6–10 m` Space escape on an `8–10 s` CD):
1. **Primary gap closer on `Space` (`8–11 s` CD)**: Either a wall-crossing `TravelBuff` leap (`4.5–8 m`, Bakko/Freya/Raigon/Croak/Ruh Kaan), a long `Dash` (`8.5–11.5 m`, Rook/Jamila), or an `IsUnHitable` haste/burrow (`1.3–1.75 s`, Thorn/Shifu).
2. **Secondary gap closer OR pull on `E` / `Q` / `M2` (`5–10 s` CD)**: Pull (`7.5–9.5 m`, Ruh Kaan E, Thorn Q, Jamila E, Shifu EX-E), second dash (`3.25–5.5 m`, Bakko E, Raigon M2, Croak E, Shifu E), or zoning poke (`8–11 m`, Bakko M2, Rook E, Freya M2, Thorn M2, Ruh Kaan M2).
3. **Rule of thumb**: A heavy juggernaut bruiser with slower/shorter mobility (`4.0 m/s`, `0.7 m` hitbox) **compensates with either a pull (`7.5–9.5 m`, Thorn/Ruh Kaan), a long-range poke/slow (`9–10 m`, Bakko/Rook), or an objective/zone anchor** that forces enemies to fight inside its threat radius (especially around the `10 m` mid-orb bowl and Sudden Death's `8 m → 5 m` holds).

### 6.2 Counterplay & Telegraphing
Battlerite's combat feel depends on **cancelable windups (`C` key) and readable reaction windows**:
- **Cast-time tiers**:
  - Instant / reactive (`0.1 s`, ~1–2 ticks): `Space` i-frame escapes, `Q` counters/shields, `R` panic defensives.
  - Fast skirmish (`0.2–0.35 s`, ~4–9 ticks): M1 swings (`0.3–0.4 s`), short dashes (`0.2–0.3 s`), quick pokes (`0.3 s`).
  - Heavy / telegraphed (`0.5–0.8 s`, ~13–22 ticks): High-value hooks/roots/nukes (`Thorn E 0.7 s`, `Rook Space 0.7 s`, `Raigon E 0.8 s`, `Bakko M2 0.5 s`, `Ruh Kaan M2 1.0 s`, `Jamila R 0.6 s`, `Ultimates 0.5–0.8 s`). These are **meant to be baited, canceled, or dodged with Space/Q**.
  - Throw travel time (`0.4–1.0 s`): Ground AoEs (`Rook E 0.8 s`, `Croak M2 0.8 s`, `Oldur E 0.95 s`, `Pearl F 1.0 s`) show ground telegraphs and **bypass `Trance`/`DirectionalShield` counters** (`IsDirectHit = false`), creating the classic direct-hit vs AoE mind-game.
- **Movement penalty as telegraph**: Heavy cast skills either stop movement (`CanMoveWhileCasting = False`) or drop speed to `0.4–0.65`, giving opponents clear visual cues before release.

### 6.3 CC Budget per Melee Kit
Melee bruisers do **not** get long, unconditional hard stuns on low cooldowns:
- **Basic/base-kit hard CC**: Usually micro-stuns (`0.25–0.5 s`: Rook M2 `0.4 s`, Rook Space `0.4 s`, Bakko E wall-slam `0.45 s`, Thorn Space `0.25 s`, Jamila R `0.25 s`, Ulric Chg M1 `0.5 s`) used primarily to **interrupt casts/channels** and guarantee 1 follow-up hit.
- **Longer CC (`1.5–2.7 s`) ALWAYS carries a major condition or cost**:
  - **Damage-break (`Incapacitate`) or Shield-break (`Petrify`/`Entangle`)**: Bakko EX-Space (`2.2 s`, `-25 E`), Shifu R (`2.3 s`, `-25 E`), Rook R wall-slam (`2.2 s`, `-25 E` + wall), Freya M2 (Static + wall `1.5 s`), Thorn E (`2.2 s`, `0.7 s` windup, `10 s` CD, `20` shield).
  - **Telegraphed skillshot / stealth / counter trigger**: Raigon E (`0.8 s` windup, `18 m/s` proj), Croak Q stealth M1 (`1.0 s`), Bakko Q melee counter (`1.5 s`).
- **Soft CC (Slow / GradualSlow / Root / Pull / KB)**: Freely used (`1.0–2.5 s` slows, `0.3–1.5 m` micro-KBs, `4–7 m` pulls) to control spacing without removing enemy agency.

### 6.4 Damage, Burst & Sustain Patterns
- **DPS & trade sizing against the `40 HP` MRH cap**:
  - Standard bruiser M1: **`9–13` dmg** per swing (`~18–24 DPS` including cast+post `0.55–0.65 s`), `1.9–2.2 m` radius, `90°` cone, `+5–6` energy.
  - Heavy M2 / burst skill: **`16–30` dmg** (`3–7 s` CD). A full non-ult melee combo typically lands **`35–55` dmg** — enough to punch past the `40 HP` MRH threshold if unmitigated, forcing defensive cooldowns.
  - Ultimate (`100` energy): **`56–112` theoretical max dmg** (`35–60` instant/burst like Bakko F / Freya F / Croak F; `80–112` channeled/multi-hit over `2.7–3.6 s` like Rook F / Thorn F / Shifu F where enemies can escape partial ticks).
- **Bruiser sustain & mitigation (never infinite free healing)**:
  - Bruisers stay alive via **one primary mitigation button on Q** (`1.0–1.6 s` counter/directional shield/pull on `8 s` CD) **plus conditional/energy-gated sustain**:
    - Shield bursts: Bakko R (`40` AoE shield, `-25 E`), Thorn R (`50` stasis shield, `-25 E`), Freya Q/R (`12–18` shields per hit).
    - Conditional/costed self-heal: Rook EX-M1 (`20` HoT, `-25 E`), Raigon M2 (`7–13` on hit), Ruh Kaan Chg M1 (`12` every `8 s`) + E (`12` on hit), Thorn 3rd M1 (`6`) + E (`16` over `2.2 s`), Jamila R (`20`, `-25 E`).
  - Because ability heals cannot exceed `MRH`, melee sustain works by **healing back grey health mid-brawl** rather than resetting to `100%` out of combat.

### 6.5 What EX Abilities Typically Add
Across the 56 EX abilities (2 per champion, 53/56 at `25` energy and shared cooldown), EX variants follow 5 clean patterns:
1. **Damage → Peel / Setup CC**: Bakko Space (`22` dmg) → EX-Space (`8` dmg + `2.2 s` Incap); Raigon E (Launch) → EX-E (Launch + `1.7 s` Incap); Croak Q (`1.0 s` Stun) → EX-Q (`2.7 s` Incap + re-stealth).
2. **Offense → Sustain / Utility**: Rook M1 (`10` dmg) → EX-M1 (`20` HoT); Ruh Kaan Space (`12` dash) → EX-Space (`42` dmg/heal spin); Ruh Kaan E (enemy pull) → EX-E (`24` ally rescue pull); Shifu Space (`1.3 s` i-frame) → EX-Space (`1.8 s` i-frame + `14` heal/hit).
3. **Melee / Arc → Fast Ranged / Piercing**: Rook E (slow lobbed boulder) → EX-E (`24` dmg fast `28 m/s` proj + `50%` slow); Raigon M1 → EX-M1 (`4.5 m` piercing wind projectiles + heal); Thorn M2 (2 shots) → EX-M2 (4 shots, `48` max dmg).
4. **Displacement Upgrade**: Bakko E (`4.8 m` carry) → EX-E (`6 m` slam + `6 m` KB + `2.5 s` slow); Shifu E (pull self to enemy) → EX-E (pull enemy to Shifu); Freya E (circle) → EX-E (`6.5 m` line slam).
5. **Defensive/Team Utility**: Ulric Q (personal directional shield) → EX-Q (`18` AoE heal + `18` shield); Thorn Space (self burrow) → EX-Space (burrow to ally + shield/stun).

### 6.6 Target Design Envelope for a New Heavy Melee Bruiser
To feel authentically Battlerite while using only proven engine primitives:
- **Stats**: `MaxHealth = 250–260`, `MovementSpeed = 4.00 m/s`, `SpellCollisionRadius = MapCollisionRadius = 0.70 m`, `MaxEnergy = 100`.
- **Kit Skeleton**:
  - **M1**: `9–12` dmg melee cleave (`r = 1.9–2.2 m`, `90°`, `CT = 0.35–0.4 s`, `Post = 0.2–0.25 s`, `Move = 0.75–0.8`, `+5–6` energy; optional 2–3 hit chain).
  - **M2**: `16–24` dmg signature heavy strike or mid-range poke (`CD = 3.5–7 s`, `CT = 0.3–0.6 s`, `+6–8` energy; e.g. line/cone slam that bypasses counters via `AreaObject`/`Throw` or interacts with summons/marks).
  - **Space**: `8–9 s` CD mobility/engage (`TravelBuff` leap `4.5–8 m` crossing `LowBlock` pillars, or `Dash` `5–8 m`; `CT = 0.1–0.2 s` if reactive or `0.5–0.7 s` if heavy engage).
  - **Q**: `8 s` CD defensive, counter/shield, or zone/summon anchor (`CT = 0.1–0.3 s`).
  - **E**: `7–10 s` CD primary CC / pull / tether (`7.5–9.5 m` range, `CT = 0.4–0.7 s` telegraphed windup, `+5–8` energy).
  - **R (`-25 E`, `15 s` CD)**: High-impact defensive shield/heal (`25–45` effective value) or AoE peel/incap (`2.0–2.3 s` damage-breaking) or terrain/summon payoff.
  - **F (`-100 E`, `1 s` CD)**: Telegraphed (`0.5–0.8 s` CT) arena-warping slam/zone/summon-overdrive (`55–100` max dmg over `2–3.5 s` or `45–60` burst + terrain/summon trigger).
  - **2 EXs (`-25 E`, shared CD)** on two of `{M1, M2, Space, Q, E}`: e.g., one converting a damage skill into setup CC/sustain and one upgrading a pull/summon/mobility tool.
- **Battlerites**: **15 rites** (loadout of 5) split roughly `1–2 M1`, `3 M2`, `3 Space`, `3 Q`, `2–3 E`, `1 R`, `1 F`, spanning Offense, Control, Defense, Mobility, and Utility — mixing numeric empowers, buff/CC triggers, CD refunds, and 1–2 recast/variant swaps.
- **Engine fit**: Any tentacle/totem/spirit-tether bruiser mechanics map cleanly onto existing primitives: `Living` stationary summons (`30–50 HP`, `Mass = 0`, `Duration = 5–6 s`, `KitTicks.Due` timer or event-triggered slams), `AreaObject` line/circle strikes (which naturally bypass `Trance`/`DirectionalShield`), `Knockback` pulls (`ClawOfTheWicked`/`EvilClutch`), `SoulBind`-style damage-transfer tethers (`OnHolderHit` / vitals share), `WallSlam` interactions off Mount Araz's 4 `LowBlock` pillars, and `RecastBuff` follow-ups.
