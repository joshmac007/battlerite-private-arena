# Korva, the Sunken Warden — Arena-First Champion Design

> **Design Angle:** **Arena-First** — built from Battlerite's 90-second WASD combat grammar (active playmaking, crisp telegraphs, counter/AoE mindgames, Mount Araz pillars, 25/100 Energy economy, and the 40-HP `MaxRecoveryHealth` cap), reinterpreting Illaoi's territorial tentacle-and-spirit juggernaut mechanics with **zero passive setup time**.
> **Original IP:** Original character, theme, lore, and ability names. Mechanics inspiration only.

---

## 1. Concept

### Identity & Fantasy
- **Name:** **Korva, the Sunken Warden**
- **Role:** Melee Bruiser (Heavy Territorial Zone Controller)
- **Visual & Thematic Fantasy:** An armored diver-priestess of the Drowned Vaults beneath the Salt Sea who broke open a sunken leviathan's reliquary and claimed its corroded **Bronze Tide-Bell** as a chained bludgeon. Rather than waiting passively near stone walls, Korva *summons the abyssal undertow beneath the arena flagstones themselves* — heaving her anchor-bell to erupt living brine-and-coral **Abyssal Tendrils** anywhere on the map (around Mount Araz's Center Orb, behind pillars, or inside the Sudden Death ring), ringing her bell to command synchronized crossfire slams, and dredging out an enemy's **Soul Echo** to force a sharp 3.5-second showdown.

### Three Design Pillars
1. **Active Territory, Zero Passive Downtime:** Every Tendril is earned through an explicit player action (`M2`, `EX-M2`, `Q` counter proc, or `F`). There is no passive spawn timer, no dormancy, and no mandatory wall-hugging — Korva works on open ground, around Mount Araz's central bowl, and in the final `5 m` Sudden Death ring.
2. **Command-and-Predict Crossfire:** Tendrils do nothing autonomously. Korva sets their geometry, then tolls her bell (`M1 #3`, `Space`, `EX-Q`, or `E` Snap) to lock their `4.6 m × 1.25 m` rectangular slam paths. Slams bypass counters (`IsDirectHit = False`), reward reading enemy movement, and punish overlapping positioning without ever hiding hitboxes.
3. **Punchy Spatial Dilemmas with Clean Counterplay:** `Soul Dredge (E)` creates a short, urgent `3.5 s / 45 HP` duel instead of a drawn-out debuff; `High Tide (F)` creates a `5.0 s` overdrive killzone with zero hard stun so enemies always retain agency to dodge, kill Tendrils mid-windup, or disengage.

### Strengths & Weaknesses
- **Strengths:** Elite control over stationary objectives (Mount Araz `60 HP` Center Orb, Health/Energy shards, Sudden Death holds); devastating anti-dive and 1v2/2v2 brawl trading inside a 2–3 Tendril crossfire; strong counter-bypassing AoE pressure (`M2`, `EX-M2`, `EX-Q`, Tendril slams); reliable grey-health recovery when landing slams.
- **Weaknesses:** Zero unconditional hard stun in base kit (only slows, counter KB, and energy-gated Root/Incap); `0.70 m` heavy hitbox and `4.00 m/s` speed make her vulnerable to kiting once `Space` (`9.0 s` CD) is spent; Tendrils have `36 HP` and cancel their slam if destroyed mid-windup; missing `E` or telegraphing `M2`/`EX-M2` concedes tempo to agile melees and long-range poke.

### Counterplay Summary (Opponent Playbook)
- **Sidestep Perpendicularly:** Normal Tendril slams (`0.60 s` windup, `1.25 m` width) are designed so a `3.75 m/s` ranged champion with clean WASD movement can step clear laterally without spending `Space`.
- **Break Tendrils Mid-Windup:** Destroying a `36 HP` Tendril during its `0.60 s` windup **cancels that slam** (outside `High Tide`). Clearing a Tendril takes `3–4` M1s and denies Korva's crossfire and healing.
- **Respect `Resonant Ward (Q)`:** Hitting her `1.1 s` Trance spawns a Tendril near you and immediately commands it to slam; bait it out or punish her with counter-bypassing ground AoEs.
- **Play the `Soul Dredge (E)` Choice:** Block/dodge the `0.50 s` cast projectile (`23 m/s`, blocked by pillars and summons). If hit, either punish Korva in melee so the `3.5 s` Echo expires cleanly with no Snap, or dash out of the `6.5 m` tether while saving a sidestep/i-frame for the single Undertow Snap slam.
- **Disengage `High Tide (F)`:** She has no stun on `F` — use your escape out of the `3.2 m` Tendril ring for `5.0 s` while her Tendrils are untargetable.

---

## 2. Base Statistics

Positioned squarely inside Battlerite's heavy melee bruiser envelope (`Bakko`/`Rook`/`Thorn` at `260 HP`, `Freya`/`Raigon` at `240 HP`):

| Stat | Value | Envelope Benchmark |
| --- | --- | --- |
| **Max Health** | **`250`** | Heavy bruiser (`250–260`); `-10` below Bakko/Rook/Thorn to budget active Tendril sustain |
| **Max Recovery Health Gap** | **`40`** | Standard Battlerite `MRH` rule (`MRH = min(MRH, Health + 40)`) |
| **Movement Speed** | **`4.00 m/s`** | Identical to Bakko, Rook, Thorn, Ruh Kaan (`+0.25 m/s` over `3.75 m/s` ranged) |
| **Mount Speed** | **`5.20 m/s`** | Universal roster constant |
| **Spell / Map Collision Radius** | **`0.70 m / 0.70 m`** | Heavy bruiser hitbox (Bakko, Rook, Thorn) |
| **Max Energy** | **`100`** | 4 bars of `25`; zero passive regen |
| **Weapon Resource** | **3-hit M1 chain** | `AbilityNext` (`1.4 s` reset); no separate `Rage` stack bar needed |

---

## 3. Ability Kit Specification (7 Base + 2 EX)

*All timings adhere to Battlerite's 30 Hz simulation clock (`33.3 ms/tick`; `GCD = 0.2 s` unless `IgnoreGlobalCooldown = True`; `InterruptCooldown = 1.0 s`). Energy is spent on release tick; EX abilities and Ultimates grant `0` Energy.*

### Quick Reference Table

| Slot | Name | Energy | CD (s) | Cast / Post (s) | Move While Casting | Direct Hit? | Engine Primitive(s) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Tide-Bell Swing (3-hit) | `+5 / +5 / +6` | `0 / 0 / 0.15` | `0.35/0.20` (`3rd: 0.40/0.25`) | `0.80` (`3rd: 0.65`) | Yes | `Melee` (`AbilityNext` chain) + `KitScript` command |
| **M2** | Sunken Call | `+6` | `6.0` | `0.35 / 0.20` (+`0.45` flight) | `0.45` | **No** | `Throw` → `Living` summon (`Tendril`) |
| **EX-M2** | Crashing Lash | **`-25`** (`+0`) | `6.0` *(shared)* | `0.45 / 0.20` | **No** (Stop) | **No** | `AreaObject` (thick line) + `Immobilize` + `Living` spawn |
| **Space** | Tidal Vault | `+6` | `9.0` (`4.5` in F) | `0.10 / 0.20` (+`0.30–0.50` air) | **No** (Leap) | **No** | `TravelBuff` (`IgnoreWalls\|Unhittable`) + `PBAoE` + `Slow` + Command |
| **Q** | Resonant Ward | `+6` *(on proc)* | `8.0` | `0.10 / 0.10` (`1.1` trance) | `0.75` | Negates Direct | `Trance` (`DirectHitCounter`) → `PBAoE` + `Knockback` + Shield + `Living` spawn |
| **EX-Q** | Tolling Bastion | **`-25`** (`+0`) | `8.0` *(shared)* | `0.20 / 0.20` | `0.80` | **No** | `PBAoE` + Shield + `Slow` + Command |
| **E** | Soul Dredge | `+7` *(champ)* | `9.0` | `0.50 / 0.25` | `0.40` | Yes | `Projectile` → `Living` (`Soul Echo`) + `SoulBind` link + `GradualSlow` |
| **R** | Sunken Knell | **`-25`** (`+0`) | `15.0` | `0.40 / 0.20` | `0.75` | Yes | `Melee` (`AreaMelee`) + `Incapacitate` + Tendril refresh |
| **F** | High Tide | **`-100`** (`+0`) | `1.0` | `0.55 / 0.20` (+`0.35` air) | **No** (Leap) | **No** | `TravelBuff` + `PBAoE` + `Slow` + radial `Living` spawns + Overdrive Buff |

---

### M1 — `Tide-Bell Swing` (3-Hit Chain: Swing → Backswing → Resonant Toll)
- **Behavior:** A rhythmic 3-hit melee combo (`AbilityResetTime = 1.4 s`). Hits 1 and 2 are heavy bronze bell sweeps. Hit 3 (**Resonant Toll**) is a wider overhead bell cleave; hitting any enemy champion, Soul Echo, or the Center Orb tolls the bell and **commands the 1 nearest ready Tendril within `8.0 m`** of the struck target to immediately begin a Slam aimed at that target.
- **Timings:**
  - Hits 1–2: `CastTime = 0.35 s`, `PostCastTime = 0.20 s`, `Cooldown = 0 s`.
  - Hit 3: `CastTime = 0.40 s`, `PostCastTime = 0.25 s`, `Cooldown = 0.15 s`.
- **Movement:** `CanMoveWhileCasting = True`; `MoveSpeedFraction = 0.80` (Hits 1–2), `0.65` (Hit 3). Uses standard `StopCloseToEnemies = True` (`StopDistance = 0.25`, `StopConeAngle = 45°`).
- **Geometry:** Hits 1–2: Cone `Radius = 2.1 m`, `Angle = 90°` (`AreaMelee = False`). Hit 3: Cone `Radius = 2.3 m`, `Angle = 110°` (`AreaMelee = True`).
- **Damage / Heal:** `10` / `10` / `12` damage. No direct heal (commanded Tendril heals if it lands).
- **CC:** None.
- **Energy Gain:** `+5` / `+5` / `+6` per enemy champion hit (`0` on Soul Echo, Center Orb, or summons).
- **Telegraph:** Distinct overhead two-handed lift and metallic bell glow on Hit 3 (`0.40 s` windup, cancelable with `C` to bait counters).
- **What It Hits:** Enemy champions, Soul Echoes, Center Orb, enemy `Living` summons. **`IsDirectHit = True`** (triggers `Trance` and `DirectionalShield`; if Hit 3 is negated, no Tendril command fires).
- **Interactions:** Commanding a Tendril off Hit 3 lets Korva pressure the `60 HP` Center Orb (`12 + 16 = 28` burst) and weave slams mid-brawl without burning `Space`.
- **Engine Primitive:** `Melee` (`id 71616007`) chained via `AbilityNext` + `KitScript.OnHit` Tendril command dispatcher.

---

### M2 — `Sunken Call`
- **Behavior:** Korva heaves her chained tide-bell in a high arc to target ground. On impact, brine erupts upward dealing AoE damage and **spawning 1 Abyssal Tendril** (`36 HP`, `8.0 s` lifetime) at the impact point.
- **Timings:** `Cooldown = 6.0 s`, `CastTime = 0.35 s`, `PostCastTime = 0.20 s`, `TimeUntilHit = 0.45 s` (`0.80 s` total from cast start to impact).
- **Movement:** `CanMoveWhileCasting = True`, `MoveSpeedFraction = 0.45`.
- **Geometry:** `MinRange = 1.5 m`, `MaxRange = 7.5 m`, impact `Radius = 1.6 m`. Flies over all `LowBlock` interior pillars; endpoint validated via `GetValidPositionAlongLine`.
- **Damage / Heal:** `14` AoE damage.
- **CC:** None (base).
- **Energy Gain:** `+6` (once per cast if hitting ≥1 enemy champion; `0` on Echo/Orb/summons).
- **Telegraph:** `0.35 s` chain-heave windup (cancelable), then a dark water-ring fills inward at the landing zone over `0.45 s`.
- **What It Hits:** Enemy champions, Soul Echoes, Center Orb, enemy summons in `r = 1.6 m`. **`IsDirectHit = False`** (bypasses counters and directional shields).
- **Interactions:** Primary active Tendril placement tool. Works seamlessly in open ground, over Mount Araz pillars to set flank angles, or directly on top of an extracted Soul Echo to create an instant nest. Respects the `3`-Tendril cap (oldest replaced) and `1.8 m` minimum spacing nudge.
- **Engine Primitive:** `Throw` (`id 497338452`) + `CreateObject` spawning a `Living` summon (`Mass = 0`, `36 HP`).

---

### EX-M2 — `Crashing Lash` *(EX Ability 1 — `25 Energy`, Shared `6.0 s` CD with M2)*
- **Behavior:** Korva roots her stance and whips a massive spectral Tendril straight forward in a heavy linear slam. Deals heavy line damage, **Immobilizes (Roots)** enemies struck, heals Korva if hitting a champion or Soul Echo, and **plants 1 persistent Abyssal Tendril** at the farthest struck champion/Echo (or at `5.5 m` along the line if no champion/Echo is hit).
- **Timings:** `Cooldown = 6.0 s` (shared with `M2`), `CastTime = 0.45 s`, `PostCastTime = 0.20 s`.
- **Movement:** `CanMoveWhileCasting = False` (brakes to `0` via `Friction = 30 u/s²` as a readable commitment cue).
- **Geometry:** Rectangular line `Length = 7.5 m`, `Width = 1.5 m` (`half-width = 0.75 m`). Clamped at the first blocking `LowBlock`/`HighBlock` wall along centerline (respects pillar cover).
- **Damage / Heal:** **`20` damage**; heals Korva for **`10` HP** (once per cast if hitting ≥1 enemy champion or Soul Echo, obeying `MRH`).
- **CC:** **`Immobilize` (Root) `1.0 s`** (targets can still turn, attack, counter, or use dashes/leaps).
- **Energy Cost / Gain:** **`-25` Energy** (`0` Energy gained).
- **Telegraph:** Korva stops and coils a glowing teal-white brine lash overhead (`0.45 s`, cancelable); crisp `7.5 m × 1.5 m` ground lane lights up `0.25 s` before impact.
- **What It Hits:** All enemies, Soul Echoes, Center Orb, summons in line. **`IsDirectHit = False`** (bypasses counters & directional shields).
- **Interactions:** Does **not** trigger or suffer `UndertowDR` (solves LoL Illaoi's Q-nerfing-W problem). The `1.0 s` Root + freshly planted Tendril directly sets up a follow-up `Space` or `E`.
- **Engine Primitive:** `AreaObject` (`id 274893508`, `CircleVsThickLine`) + `Immobilize` (`id 1652247682`) + `KitScript` `Living` Tendril spawn.

---

### Space — `Tidal Vault`
- **Behavior:** Korva leaps through the air to target ground, slamming her bronze bell down on arrival for AoE damage and Slow, and **commanding ALL ready Tendrils within `8.0 m`** of her landing point to immediately begin a synchronized Slam.
- **Timings:** `Cooldown = 9.0 s` (`4.5 s` during `High Tide`), `CastTime = 0.10 s`, `PostCastTime = 0.20 s`, `IgnorePostCasting = True`, `IgnoreGlobalCooldown = True`. Air travel duration `0.30–0.50 s` (`UseDistanceFraction = True`).
- **Movement:** `CanMoveWhileCasting = False` (displaced by `TravelBuff`).
- **Geometry:** `MinRange = 1.5 m`, `MaxRange = 6.5 m`, landing AoE `Radius = 2.1 m`. **Crosses all `LowBlock` pillars.** Command radius `8.0 m`.
- **Damage / Heal:** `16` AoE damage.
- **CC:** `Slow 30%` for `0.8 s`.
- **Energy Gain:** `+6` (once per cast if hitting ≥1 enemy champion).
- **Telegraph:** Instant startup into a visible arc leap with a `2.1 m` ground impact ring during flight (`0.30–0.50 s`); Tendril slam rectangles appear immediately upon touchdown.
- **What It Hits:** All enemies, Soul Echoes, Center Orb, summons in `r = 2.1 m`. **`IsDirectHit = False`** (bypasses counters, matching Bakko `ValiantLeap`).
- **Interactions:** `Unhittable` during travel provides Korva's primary i-frame dodge. Dry-leaping onto the Center Orb or a choke point still commands Tendrils toward her landing spot. Spending Space aggressively creates a `9.0 s` vulnerability window unless `High Tide` is active.
- **Engine Primitive:** `TravelBuff` (`id 282682464`, `IgnoreWalls | Unhittable`) + landing `PBAoE` + `Slow` (`id 37`) + `KitScript` Tendril command broadcast.

---

### Q — `Resonant Ward`
- **Behavior:** Korva raises her bronze bell in a `360°` defensive stance for `1.1 s`, negating the next incoming direct attack. On trigger, she releases a shockwave knocking nearby enemies back, gains an Absorb Shield, **spawns 1 Abyssal Tendril near the attacker**, and immediately commands that Tendril to Slam at them.
- **Timings:** `Cooldown = 8.0 s`, `CastTime = 0.10 s`, `PostCastTime = 0.10 s`, `IgnorePostCasting = True`, `IgnoreGlobalCooldown = True`, Trance `Duration = 1.1 s`.
- **Movement:** `CanMoveWhileCasting = True`, `MoveSpeedFraction = 0.75` (`-25%` slow while countering).
- **Geometry:** `360°` negation; trigger `PBAoE Radius = 2.6 m`. Counter-spawned Tendril appears at attacker's position clamped to **`max 5.5 m`** from Korva (`GetValidPositionAlongLine`).
- **Damage / Shield:** Trigger shockwave deals `10` AoE damage and grants Korva **`16` Shield (`2.5 s`)**.
- **CC:** `Knockback 2.2 m / 0.25 s` radially outward from Korva to enemies in `2.6 m`.
- **Energy Gain:** `+6` on successful counter trigger (`0` if unproc'd).
- **Telegraph:** Bright teal resonance halo and humming bell audio for `1.1 s`. Counter-spawned Tendril skips emerge delay and immediately shows a normal, dodgeable `0.60 s` slam rectangle.
- **What It Hits / Negates:** Negates any `IsDirectHit = True` attack (M1s, projectiles, dashes). **Bypassed** by `Throw`, `AreaObject`, `PBAoE`, and `Beam` attacks.
- **Interactions:** Against melee attackers, the `2.2 m` Knockback bumps them right into the newly spawned Tendril's slam zone. Against ranged attackers beyond `5.5 m`, the Tendril still plants forward at `5.5 m` and threatens up to `10.1 m` (`5.5 + 4.6 m` slam length!), giving Korva meaningful counter-punch reach.
- **Engine Primitive:** `Trance` (`DirectHitCounter`) + `OnNegated` `KitScript` → `PBAoE` + `Knockback` (`id 39`) + Shield buff + `Living` Tendril spawn & command.

---

### EX-Q — `Tolling Bastion` *(EX Ability 2 — `25 Energy`, Shared `8.0 s` CD with Q)*
- **Behavior:** Korva immediately tolls her bell without waiting to be hit, wrapping herself in a heavy shield, releasing a slowing shockwave around her, and **commanding ALL ready Tendrils within `8.0 m`** to immediately begin a synchronized Slam.
- **Timings:** `Cooldown = 8.0 s` (shared with `Q`), `CastTime = 0.20 s`, `PostCastTime = 0.20 s`, `IgnorePostCasting = True`.
- **Movement:** `CanMoveWhileCasting = True`, `MoveSpeedFraction = 0.80`.
- **Geometry:** `PBAoE Radius = 3.0 m`; Tendril command radius `8.0 m`.
- **Damage / Shield:** `12` AoE damage; grants Korva **`24` Shield (`2.5 s`)**.
- **CC:** `Slow 35%` for `1.5 s`.
- **Energy Cost / Gain:** **`-25` Energy** (`0` Energy gained; Tendril slams commanded by `EX-Q` also grant `0` Energy).
- **Telegraph:** Quick `0.20 s` bronze flash + expanding `3.0 m` tidal wave ring, followed by `0.60 s` Tendril slam telegraphs.
- **What It Hits:** All enemies, Soul Echoes, Center Orb, summons in `r = 3.0 m`. **`IsDirectHit = False`** (bypasses counters).
- **Interactions:** Solves two core arena dilemmas for `25` Energy: (1) guarantees mitigation against counter-bypassing AoEs (Ashka Q, Rook E, Oldur E) when enemies refuse to trigger `Q`, and (2) triggers an all-Tendril slam wave *without spending `Space`*, letting Korva keep her i-frame leap ready.
- **Engine Primitive:** `PBAoE` (`id 1903675547`) + Shield buff + `Slow` (`id 37`) + `KitScript` Tendril command broadcast.

---

### E — `Soul Dredge`
- **Behavior:** Korva hurls a chained abyssal harpoon in a line. On hitting an **enemy champion**, she deals light damage and rips a stationary **Soul Echo** (`45 HP`, `3.5 s` duration) to `1.8 m` in front of her, linked to the target by a `6.5 m` brine tether. **`50%` of all damage** dealt to the Soul Echo (by Korva or her allies) is echoed to the tethered champion (capped at Echo's remaining HP → max `22` echoed dmg).
  - **Undertow Snap:** If the Soul Echo is **killed (`0 HP`)** OR the tethered champion moves **`> 6.5 m` from the Echo**, the tether snaps: the champion suffers `GradualSlow 1.5 s` and **all ready Tendrils within `8.0 m` of the champion immediately Slam at them** (if `0` ready Tendrils are in range, **1 transient phantom Tendril** manifests `3.0 m` away, executes `1` normal `0.65 s` telegraphed Slam for `16` dmg, and immediately vanishes).
  - **Clean Expiry:** If the `3.5 s` timer ends while the Echo lives and tether holds, it dissipates cleanly with **no slow and no Snap**.
- **Timings:** `Cooldown = 9.0 s`, `CastTime = 0.50 s`, `PostCastTime = 0.25 s`. Echo pull-in `0.25 s` (untargetable during pull); active Echo duration **`3.5 s`**.
- **Movement:** `CanMoveWhileCasting = True`, `MoveSpeedFraction = 0.40`.
- **Geometry:** Projectile `Range = 8.5 m`, `Radius = 0.40 m`, `Speed = 23 m/s`. Echo spawns `1.8 m` in front of Korva (`GetValidPositionAlongLine`); tether break radius **`6.5 m`** centered on the Echo.
- **Damage / Heal:** `8` initial damage on champion hit (`12` dmg on non-champion Center Orb / enemy summon, stopping without pulling an Echo). `50%` damage transfer from `45 HP` Echo. Tendril slams hitting the Echo trigger Korva's Tendril heal (`6 / 3 / 2` HP).
- **CC:** `GradualSlow 1.5 s` on Undertow Snap only (none on initial hit).
- **Energy Gain:** `+7` on initial champion hit (`0` Energy from hitting the Soul Echo itself, obeying Battlerite's `Living` summon energy rule).
- **Telegraph:** `0.50 s` spinning chain windup (cancelable with `C` to bait Spaces/Counters), bright glowing harpoon, visible tether line + crisp `6.5 m` circular floor boundary around the Echo.
- **What It Hits:** First enemy champion, Center Orb, or enemy `Living` summon. Stopped by walls/pillars, reflectable by directional shields, triggers `Trance` counters. **`IsDirectHit = True`**.
- **Interactions:** AoE abilities hitting both the real champion and the Soul Echo deal `100%` direct + `50%` echoed = `150%` effective damage. Enemy summons (Pestilus `Queen`, Blossom `MrStumpy`) can bodyblock the harpoon. Tether remains visible against stealthed targets for its `3.5 s` duration.
- **Engine Primitive:** `Projectile` (`id 25`) + `Living` summon (`Soul Echo`, `45 HP`, `Mass = 0`) + `SoulBind`-style `KitScript` damage-share & distance-check ledger + `GradualSlow` (`id 2046833332`).

---

### R — `Sunken Knell` *(25 Energy)*
- **Behavior:** Korva sweeps her bronze bell in a wide resonant arc, dealing light damage and **Incapacitating** struck enemies for `2.2 s` (breaks immediately on any damage). Simultaneously **refreshes the remaining lifetime of all active Tendrils within `8.0 m`** back to full `8.0 s` (without commanding them to slam, so Incapacitate is never broken accidentally).
- **Timings:** `Cooldown = 15.0 s`, `CastTime = 0.40 s`, `PostCastTime = 0.20 s`.
- **Movement:** `CanMoveWhileCasting = True`, `MoveSpeedFraction = 0.75`.
- **Geometry:** Wide cone `Radius = 2.8 m`, `Angle = 150°` (`AreaMelee = True`). Tendril refresh radius `8.0 m`.
- **Damage / Heal:** `12` damage.
- **CC:** **`Incapacitate 2.2 s`** (hard CC, `DestroyOnDamage = True`).
- **Energy Cost / Gain:** **`-25` Energy** (`0` Energy gained).
- **Telegraph:** Heavy glowing gold-teal horizontal bell swing (`0.40 s` windup, cancelable).
- **What It Hits:** All enemy champions in `2.8 m / 150°` arc (also hits Echo/Orb/summons for `12` dmg). **`IsDirectHit = True`** (can be countered or shielded).
- **Interactions:** Signature 2v2/3v3 peel and setup tool: Incap a diving melee to walk away or reset the neutral, Incap a support while bursting their partner, or Incap a lone foe to guarantee an `M2` Tendril placement behind them followed by `E` Soul Dredge or `F` High Tide.
- **Engine Primitive:** `Melee` (`id 71616007`, `AreaMelee = True`) + `Incapacitate` (`id 1092904491`) + `KitScript` Tendril lifetime refresh.

---

### F — `High Tide` *(Ultimate — `100 Energy`)*
- **Behavior:** Korva lifts her Tide-Bell overhead and leaps to a nearby point (or in place), crashing down in a massive abyssal shockwave. On impact:
  1. Deals heavy AoE damage and Slows struck enemies.
  2. Raises her maximum active Tendril cap from **`3 → 5`** for `5.0 s` and spawns **`2` base Tendrils + `1` per enemy champion or Soul Echo hit** by the landing shockwave (up to `5` total active), arranged radially at `3.2 m` around her landing point.
  3. Refreshes all existing Tendrils within `8.0 m` to at least `5.0 s` remaining.
  4. Enters **High Tide Overdrive (`5.0 s`)**:
     - All active Korva Tendrils become **Untargetable (`IsUnHitable`)**.
     - Tendril slam windup speeds up from **`0.60 s → 0.40 s`** (with **fully visible** high-contrast crimson-teal ground rectangles — never hidden!).
     - Per-Tendril internal slam lockout drops from **`1.5 s → 1.0 s`**.
     - **`Tidal Vault (Space)` cooldown immediately resets on landing** and is **halved (`9.0 s → 4.5 s`)** while Overdrive is active.
- **Timings:** `Cooldown = 1.0 s` (energy-gated), `CastTime = 0.55 s` (cancelable!), `PostCastTime = 0.20 s`. Leap `TravelBuff`: `Duration = 0.35 s`. Overdrive `Duration = 5.0 s`.
- **Movement:** `CanMoveWhileCasting = False` (leaps via `TravelBuff` `IgnoreWalls | Unhittable`).
- **Geometry:** Leap `MinRange = 0 m`, `MaxRange = 4.0 m`; landing `PBAoE Radius = 3.5 m`. Tendrils spawn radially at `3.2 m` radius relative to Korva's facing angle (`0°/180°` for 2; `0°/120°/240°` for 3; `0°/90°/180°/270°` for 4; `72°` pentagon for 5), each clamped to walkable ground via `GetValidPositionAlongLine`.
- **Damage / Heal:** `30` landing AoE damage.
- **CC:** `Slow 40%` for `1.2 s` on landing. *(Zero hard CC — opponents always keep agency to escape the ring.)*
- **Energy Cost / Gain:** **`-100` Energy** (`0` Energy gained; Tendril slams during `High Tide` grant `0` Energy).
- **Telegraph:** Dramatic `0.55 s` bell-lift with swirling water vortex + global deep-bell audio cue (cancelable with `C`), followed by `0.35 s` leap displaying a crisp `3.5 m` landing circle, then unmistakable glowing `0.40 s` slam telegraphs.
- **What It Hits:** All enemies, Soul Echoes, Center Orb, summons in `r = 3.5 m`. **`IsDirectHit = False`** (bypasses counters).
- **Interactions:** `E → F → Space` is Korva's peak combo: hitting both a champion and their Soul Echo spawns `4` Tendrils even in 1v1 (`2 + 2`), resets `Space` immediately, and commands a `0.40 s` radial crossfire slam! Excess Tendrils (`> 3`) persist until their `8.0 s` lifetime expires once `High Tide` ends.
- **Engine Primitive:** `TravelBuff` (`id 282682464`, `IgnoreWalls | Unhittable`) + landing `PBAoE` + `Slow` (`id 37`) + `KitScript` radial `Living` spawner + `5.0 s` Overdrive Buff (`IsUnHitable` + `ReduceCooldown` on Space).

---

## 4. Abyssal Tendril System Specification

Every Tendril interaction is deterministic, server-authoritative, and tuned specifically for Mount Araz's `40 m × 31 m` arena and `30 Hz` WASD dodging.

| Property | Specification |
| --- | --- |
| **Creation Sources** | **100% Active (zero passive timer):** `M2` (`1`), `EX-M2` (`1`), `Q` counter proc (`1`), `F` (`2` base + `1`/champ or Echo hit). *(Transient 1-slam phantom on `E` Snap only if `0` Tendrils in `8.0 m`.)* |
| **Max Active Count** | **`3`** base; temporarily **`5`** during `High Tide (F)`. Overflow replaces the **oldest** Tendril (if mid-slam, it finishes its slam then despawns). |
| **Minimum Placement Spacing** | **`1.8 m`** between active Tendrils (new spawns closer than `1.8 m` nudge radially outward along valid walkable ground). |
| **Lifetime & Emerge** | **`8.0 s`** duration (refreshed by `R` and `F`). **`0.35 s`** emerge before ready (`0.0 s` on `Q` counter proc); commands arriving during emerge buffer until ready. No dormancy system. |
| **Entity Type, HP & Hitbox** | `Living` summon (`Mass = 0`, immovable, CC-immune). **`36 HP`** (`50 HP` with `Deep Anchor` rite). `PhysicsCollisionRadius = 0.45 m`, `SpellCollisionRadius = 0.55 m`. Targetable immediately on spawn; **`IsUnHitable`** during `High Tide (5.0 s)`. |
| **Killability & Mid-Slam Cancel** | Dies in `~3–4` M1s or `1 M2 + 1 M1`; awards **`0` Energy** to attackers. **Destroying a Tendril during its `0.60 s` windup immediately CANCELS the pending slam.** |
| **Slam Shape & Counter Rule** | Rectangular `AreaObject` (`CircleVsThickLine`): **`Length = 4.6 m`** from Tendril center, **`Width = 1.25 m`** (`half-width = 0.625 m`). **`IsDirectHit = False`** (bypasses `Trance` and `DirectionalShield`). |
| **Slam Wind-up & Telegraph** | **`0.60 s`** (`18` ticks) normal; **`0.40 s`** (`12` ticks) during `High Tide`. Direction locks at command tick. Always renders a crisp ground rectangle filling base-to-tip (never hidden). |
| **Slam Damage, Heal & Energy** | **`16` base damage**; heals Korva **`6` HP** per Tendril hitting ≥1 enemy champion or Soul Echo (respects `MRH`). Grants **`+3` Energy** per enemy champion hit (max `+6`/slam; `0` Energy from Echo/Orb/summons, `EX-Q` commands, or during `F`). |
| **Per-Tendril Slam Lockout** | **`1.5 s`** normal (`1.0 s` during `High Tide`), counted from slam start. No hidden FIFO backlog queue — a Tendril currently slamming or on lockout ignores overlapping commands. |
| **Multi-Slam Diminishing Returns** | **Non-refreshing `0.75 s` (`23`-tick) window** per target (`UndertowDR`): 1st slam = **`100%` (`16` dmg / `6` heal)** → 2nd slam = **`50%` (`8` dmg / `3` heal)** → 3rd+ slam = **`25%` (`4` dmg / `2` heal)**. Resets cleanly `0.75 s` after the *first* hit (never self-sabotages sequential waves). |

### Command Triggers & Targeting Priority (`8.0 m` Command Acquisition Radius)

| Trigger | Tendrils Commanded | Locked Aim Target Priority |
| --- | --- | --- |
| **`M1 #3` (`Resonant Toll`)** | **1 nearest** ready Tendril within `8.0 m` of target *(2 with `Undertow Rhythm` rite)* | Struck target's position (champion, Soul Echo, or Center Orb) |
| **`Space` (`Tidal Vault`)** | **All** ready Tendrils within `8.0 m` of landing | (1) Nearest champion hit by Space → (2) Struck Soul Echo → (3) Nearest enemy champion/Echo within `4.6 m` of each Tendril → (4) Space landing point |
| **`Q` (`Resonant Ward` proc)** | **Newly spawned** Tendril only | Triggering attacker's position at proc tick |
| **`EX-Q` (`Tolling Bastion`)** | **All** ready Tendrils within `8.0 m` of Korva | Nearest enemy champion within `4.6 m` of each Tendril → Soul Echo within `4.6 m` → Korva's cursor target |
| **`E` (`Undertow Snap`)** | **All** ready Tendrils within `8.0 m` of tethered champion *(or 1 transient phantom `3.0 m` away)* | Tethered champion's position at Snap tick |

### Mount Araz Dodging Geometry Check
- A `3.75 m/s` ranged champion (`0.60 m` radius) standing dead-center in a `1.25 m`-wide slam needs `0.625 + 0.60 = 1.225 m` lateral displacement to clear the rectangle.
- During a normal `0.60 s` windup, accounting for `0.22 s` reaction time leaves `0.38 s × 3.75 m/s = 1.425 m` of lateral movement — **cleanly dodgeable via WASD alone** when facing a single slam, while overlapping 2-Tendril crossfires or a `30–45%` Slow force defensive cooldowns or sharper prediction.
- During `High Tide` (`0.40 s` windup), raw reaction movement covers `~0.68 m`, forcing active pre-strafing, `Space` escapes, or disengaging out of the `3.2 m` ring.

---

## 5. Battlerites (15 Total — 5 Default Picks Marked ★)

*Slot distribution matches Battlerite's exact roster norms: `2 M1`, `3 M2`, `3 Space`, `3 Q`, `2 E`, `1 R`, `1 F` = **15 rites** (loadout of 5).*

| # | Slot | Name | Type | Default | Exact Effect & Numbers |
| --- | --- | --- | --- | --- | --- |
| 1 | **M1** | **Heavy Clapper** | Offense | **★** | `Resonant Toll` (3rd M1 hit) deals **`+3` bonus damage** (`12 → 15`), gains **`+15%` reach** (`2.3 m → 2.65 m`), and reduces `Sunken Call` (M2) cooldown by **`0.8 s`** on hit. |
| 2 | **M1** | **Undertow Rhythm** | Utility | | Each M1 hit reduces `Tidal Vault` (Space) cooldown by **`0.4 s`**, and `Resonant Toll` (3rd M1) commands up to **`2` ready Tendrils** within `8.0 m` instead of `1`. |
| 3 | **M2** | **Brine Surge** | Offense | **★** | `Sunken Call` (M2) impact radius increases by **`+15%`** (`1.6 m → 1.84 m`) and deals **`+4` bonus damage** (`14 → 18`). `Crashing Lash` (EX-M2) also deals **`+4` bonus damage** (`20 → 24`). |
| 4 | **M2** | **Riptide Snare** | Control | | `Sunken Call` (M2) impact applies **`Slow 35%` for `1.2 s`**, and M2-spawned Tendrils emerge faster (**`0.35 s → 0.15 s`**). |
| 5 | **M2** | **Deep Anchor** | Defense | | All active Abyssal Tendrils gain **`+14` Max Health** (`36 → 50 HP`) and **`+2.0 s` lifetime** (`8.0 s → 10.0 s`). |
| 6 | **Space** | **Crushing Wake** | Control | **★** | `Tidal Vault` (Space) max range increases by **`+0.8 m`** (`6.5 m → 7.3 m`), Slow increases to **`40%` for `1.0 s`**, and landing **pulls struck enemies `1.2 m` inward** toward Korva. |
| 7 | **Space** | **Abyssal Momentum** | Mobility | | `Tidal Vault` (Space) cooldown is reduced by **`1.0 s`** (`9.0 s → 8.0 s`), and landing grants Korva **`+25%` Haste for `1.5 s`**. |
| 8 | **Space** | **Tidal Armor** | Defense | | `Tidal Vault` (Space) grants Korva a **`14` Absorb Shield (`2.5 s`)** on landing, increased by **`+4` per Tendril commanded** (max **`26` Shield**). |
| 9 | **Q** | **Deafening Chime** | Control | **★** | `Resonant Ward` (Q) counter Knockback increases to **`3.2 m`** (`2.2 m → 3.2 m`). Knocking an enemy into a wall or pillar **Stuns them for `0.6 s`** and deals **`+6` bonus damage**. |
| 10 | **Q** | **Tide-Bearer's Grace** | Defense | | Removes the `-25%` movement slow during `Resonant Ward` (Q) (`100%` move speed), and triggering the counter heals Korva for **`10` HP** (respects `MRH`). |
| 11 | **Q** | **Echoing Bronze** | Mixed | | Triggering `Resonant Ward` (Q) opens a **`2.5 s` Recast (`Bell Echo`)** that immediately commands **all ready Tendrils within `8.0 m`** to Slam toward Korva's cursor (`0` energy cost, `0.20 s` CT). |
| 12 | **E** | **Soul Rip** | Offense | **★** | `Soul Dredge` (E) projectile speed increases by **`+15%`** (`23 → 26.5 m/s`), damage transfer increases from **`50% → 60%`**, and Soul Echo HP increases to **`50 HP`** (max `30` echoed dmg). |
| 13 | **E** | **Drowned Burden** | Control | | `Soul Dredge` (E) cooldown is reduced by **`1.5 s`** (`9.0 s → 7.5 s`), and triggering **Undertow Snap** also inflicts **`Weaken 25%` for `2.0 s`** on the tethered champion. |
| 14 | **R** | **Shattered Silence** | Mixed | | `Sunken Knell` (R) cooldown is reduced by **`2.5 s`** (`15.0 s → 12.5 s`). When its `Incapacitate` expires or breaks, **1 Abyssal Tendril erupts** beside the affected target (clamped to `≤ 5.5 m` from Korva). |
| 15 | **F** | **Leviathan's Wake** | Offense | | `High Tide` (F) landing radius increases by **`+15%`** (`3.5 m → 4.0 m`), deals **`+10` bonus landing damage** (`30 → 40`), and heals Korva for **`10` HP per enemy champion hit** on landing (max `30` HP, respects `MRH`). |

### Loadout Archetypes
- **Default All-Rounder (★):** `Heavy Clapper` + `Brine Surge` + `Crushing Wake` + `Deafening Chime` + `Soul Rip` — strong Center Orb control, pillar wall-slam punish, fast Soul Dredge, and inward pull into crossfire slams.
- **Fortress Brawler (vs Double Melee):** `Undertow Rhythm` + `Deep Anchor` + `Tidal Armor` + `Echoing Bronze` + `Drowned Burden` — `50 HP` Tendrils, shield-stacking, Weaken, and rapid double-slam commands.
- **Anti-Kite Chase (vs Double Ranged):** `Riptide Snare` + `Abyssal Momentum` + `Tide-Bearer's Grace` + `Soul Rip` + `Shattered Silence` — faster E catch, Space haste, mobile Q heal, and M2 slow.

---

## 6. Balance Sanity Check

### 6.1 Damage-Per-Rotation vs Existing Melee Bruisers (6-Second Trade, `0` Energy)

| Champion | HP | Standard 6 s Rotation (0 Energy) | Theoretical Max | Realistic Trade (Partial Dodge) | `60 HP` Orb Burst Combo |
| --- | --- | --- | --- | --- | --- |
| **Bakko** | `260` | `Space (22)` → `M1×2 (18)` → `3-chg M2 (28)` → `E (12)` | `80` | `48–58` | `M2 (28) + Space (22) + M1 (9) = 59` |
| **Rook** | `260` | `Space (14)` → `M2 (18, +20% AB)` → `M1×2 (24)` → `E (19)` | `75` | `45–55` | `M2 (18) + E (16) + M1 (10) = 44` *(+20% AB on champs)* |
| **Raigon** | `240` | `Space (20)` → `M1×2 (20)` → `M2 (17 + 11 heal)` → `E (10)` | `67` | `45–52` | `Space (20) + M2 (20) + M1 (10) = 50` |
| **Ruh Kaan** | `230` | `E (12 + 12 heal)` → `Chg M1 (18 + 12 heal)` → `M1×2 (20)` → `M2 (30)` | `80` | `48–58` | `M2 (30) + Chg M1 (18) + Space (12) = 60` |
| **Freya** | `240` | `M2 (12)` → `E (16)` → `M1×3 (40 vs Static)` → `M2 (12)` | `80` | `50–60` | `Space/M1×3 (34) + E (16) + M2 (12) = 62` |
| **Korva** *(1 Tendril)* | **`250`** | `M2 (14)` → `Space (16) + 1 Slam (16)` → `M1×2 (20)` | **`66`** | **`40–50`** | `M2 (14) + Space (16) + 1 Slam (16) + M1 (10) = 56` |
| **Korva** *(2-Tendril Nest)* | **`250`** | `Space (16) + 2 Slams (24)` → `M1×3 (32) + 1 Slam (16)` | **`88`** | **`48–58`** | `EX-M2 (20) + Space (16) + 1 Slam (16) + M1 (10) = 62` |
| **Korva** *(E Double-Dip)* | **`250`** | `E (8)` → `Space (16 + 8 echo)` → `1 Slam (16 + 8 echo)` → `M1 (10)` | **`66`** | **`38–52`** | — *(E hits orb for `12` only)* |

- **Takeaway:** On open ground with 1 freshly thrown Tendril, Korva trades slightly *below* pure duelists (`40–50`), rewarding opponents who deny her setup. Inside a prepped 2–3 Tendril nest or an `E` double-dip, her realistic output matches or exceeds Bakko/Rook (`48–58`, spiking past `65+` only if enemies fail to dodge `0.60 s` slams).
- **Ultimate (`F High Tide`) Ceiling:** Landing `30` + reset `Space (16)` + 3–4 simultaneous DR slams (`28–32`) = `74–78` burst if an opponent eats the full combo, up to `~105` theoretical max across a second Space at `t = 4.5 s` — squarely in line with Rook `Tremor` (`90`), Thorn `Dead Roots` (`80`), and Shifu `Whirlwind` (`112`).

### 6.2 CC Budget Audit
- **Base Kit Hard CC:** **None** (`0 s` base Stun, Silence, Incap, or Petrify). Base control is strictly soft (`30%` `0.8 s` Space Slow, `2.2 m` Q Counter Knockback, `1.5 s` E Snap `GradualSlow`).
- **Energy-Gated CC:** `1.0 s` **Immobilize (Root)** on `EX-M2` (`-25 E`, leaves target able to counter/escape) and `2.2 s` **Incapacitate** on `R` (`-25 E`, breaks on any damage — matches Shifu R `2.3 s`, Bakko EX-Space `2.2 s`).
- **Rite-Gated Hard CC:** `0.6 s` Wall-Slam **Stun** on `Deafening Chime` (Q) — requires both a counter proc AND a Mount Araz wall/pillar collision.
- **Verdict:** Strictly leaner on hard CC than Bakko, Rook, Raigon, and Thorn, keeping opponent agency high and preserving the "walk away / dodge the slams" counterplay loop.

### 6.3 Sustain vs the `40 HP` `MaxRecoveryHealth` Cap
- **Zero Out-of-Combat Healing:** Every heal requires hitting an enemy champion or Soul Echo (`6 / 3 / 2` HP per Tendril slam; `10` HP on `EX-M2`; `10` HP on Q proc via rite). Korva can never hide behind a pillar and heal back to full.
- **Typical Brawl Recovery:** Landing `1` M1#3 slam (`6`) + `1` Space 2-Tendril wave (`6 + 3 = 9`) recovers **`15` HP** over an `8–9 s` skirmish (or `25` HP if spending `-25 E` on `EX-M2`). This sits neatly alongside Raigon (`7–13` every `5 s`), Ruh Kaan (`12` every `7 s` + `12` every `8 s`), and Thorn (`6` on 3rd M1 + `16` on E).
- **Shield Protection Against Permanent `MRH` Loss:** `Q` (`16` Shield) and `EX-Q` (`24` Shield) allow skilled players to absorb incoming `40+` burst trades before their permanent `MRH` ceiling drops, rewarding reactive timing over passive durability.

### 6.4 Format Notes (`1v1`, `2v2`, `3v3`)
- **1v1:** `F`'s base floor of `2 + 1` Tendrils (`2 + 2 = 4` with an active Soul Echo) ensures Ultimate is always threatening in 1v1 clutches. Open-ground `M2` placement prevents ranged champions from shutting Korva out by avoiding perimeter walls, while `36 HP` Tendrils create crisp tempo decisions (hit Korva vs cancel a slam).
- **2v2 (Sweet Spot):** `R` (`2.2 s` Incap) splits duos cleanly; `E` (`45 HP` Echo, `50%` transfer) lets Korva's teammate help shred the Echo inside `3.5 s` to force Undertow Snap against slippery supports (Pearl, Oldur). Mount Araz's inner pillars (`4.8 m` from Center Orb) give high value to `Deafening Chime` wall-slams and `M2` over-pillar traps.
- **3v3:** Center Orb contests become Korva's signature arena — 2–3 Tendrils flanking `(0, 0)` force enemy teams to burn `Space`s or spend focus fire clearing `36 HP` (`50 HP` w/ rite) Tendrils. Non-refreshing `0.75 s` DR caps simultaneous multi-Tendril damage (`28–36` max) so clustered 3v3 teams cannot be one-shot, while `High Tide`'s `5.0 s` `IsUnHitable` window prevents 3 enemies from instantly deleting her ultimate ring.

---

## 7. Implementation Notes (`work/arena-native/dataserver/`)

### 7.1 Direct Pattern Reuse from Existing Kits
| Korva Mechanic | Existing Kit / System Pattern to Reuse |
| --- | --- |
| **M1 3-hit melee combo (`Tide-Bell Swing`)** | **Thorn** (`ThornKit.cs` `RootClaw` 3-hit `AbilityNext` chain, `0.15 s` 3rd CD, wider 3rd cleave) & **Freya** (`FreyaKit.cs` `Bash`) |
| **M2 lobbed summon (`Sunken Call`)** | **Pestilus** (`PestilusKit.cs` `Queen` `Throw` → `Living` summon, `Mass = 0`, `30 HP`) & **Blossom** (`BlossomKit.cs` `MrStumpy` + `HealthfulBark` HP-upgrade rite) |
| **EX-M2 line strike + Root (`Crashing Lash`)** | **Freya** (`FreyaKit.cs` `Thunderslam` EX-E thick line) + **Thorn** (`RootClawThird` `CircleVsThickLine` & `Grounding Grasp` `Immobilize`) |
| **Space wall-crossing leap + Shield rite (`Tidal Vault`)** | **Bakko** (`BakkoKit.cs` `ValiantLeap` `TravelBuff` `IgnoreWalls\|Unhittable` + landing AoE + `Slow`) & **Thorn** (`Fearsome Uprootal` Space shield) |
| **Q Counter + KB + Wall-Stun + Recast (`Resonant Ward`)** | **Freya** (`ElectricShield` `Trance` + `OnNegated` AoE/shield) + **Rook** (`Smack`) / **Bakko** (`ShieldDash` `KnockbackWallEffect`) + **Raigon** (`Parry`/`Riposte` `RecastBuff` `Trigger = Counter`) |
| **EX-Q unconditional Shield PBAoE (`Tolling Bastion`)** | **Ulric** (`EX Sanctuary` Q shield swap) + **Poloma** (`SpiritRift` `PBAoE`) |
| **E Projectile + Damage-Echo Tether (`Soul Dredge`)** | **Ruh Kaan** (`ClawOfTheWicked` `Projectile` tuning) + **Poloma** (`PolomaKit.cs` `SoulBindScript` `OnDamaged` damage-share ledger + `LinkEffectEventSpell`) |
| **R wide-arc Incap (`Sunken Knell`)** | **Shifu** (`ShifuKit.cs` `TendonSwing` `AreaMelee` `150°` + `Incapacitate 2.3 s`) |
| **F leap + Overdrive untargetable summons (`High Tide`)** | **Bakko** / **Freya** `TravelBuff` Ult leap + **Jamila** (`PhantomShadow` `Living` summon orchestration) + **Thorn** (`IsUnHitable` buff flag) |

### 7.2 New Server Work Needed (`Kits/Korva/KorvaKit.cs`)
Nearly all custom behavior fits cleanly inside a single `KitScript` registered in `KitRegistry` via existing `KitApi` hooks (`OnSpawn`, `OnTick`, `OnHit`, `OnNegated`, `OnDamaged`, `OnRemoved`), with only tiny targeted additions:

1. **Tendril Registry & Command Dispatcher (`TendrilLedger` in `KorvaKit.cs`):**
   - Tracks ordered active Tendril entity IDs per owner to enforce the `3` (`5` during F) FIFO cap, `1.8 m` placement nudge via `GetValidPositionAlongLine`, `0.35 s` emerge buffer, and `1.5 s` / `1.0 s` per-Tendril slam lockout.
   - Exposes `CommandTendrils(owner, origin, radius, maxCount, targetResolver, allowEnergyGain)` invoked by `M1 #3`, `Space`, `Q`, `EX-Q`, `Echoing Bronze`, and `E` Snap.
2. **Mid-Windup Slam Cancellation on Tendril Death:**
   - Standard `AreaObject`s finish independently once spawned. Add a `SourceSummonId` field on pending Tendril slam `AreaObject`s (or cancel them in `TendrilScript.OnRemoved`) so killing a `36 HP` Tendril during its `0.60 s` windup immediately removes its pending slam before resolution.
3. **Non-Refreshing Multi-Slam DR Ledger (`UndertowDR`):**
   - Lightweight per-`(owner, target)` record `(firstHitTick, stacks)` inside `KorvaKit.cs`: if `currentTick - firstHitTick < 23` (`0.75 s`), increments `stacks` and scales damage (`1.0 / 0.5 / 0.25`) and heal (`6 / 3 / 2`) without extending `firstHitTick`; otherwise starts a fresh window.
4. **Soul Echo Pull-In & Tether Watcher (`SoulEchoScript`):**
   - Extends `PolomaKit.cs`'s `SoulBind` `OnDamaged` damage-echo pattern (`50%` / `60%` transfer capped at remaining Echo HP, skipping recursive share) with: (a) a `0.25 s` `IsUnHitable` pull-in arrival at `1.8 m` ahead of Korva, (b) an `OnTick` distance check `|targetPos - echoPos| > 6.5 m`, and (c) an `Undertow Snap` trigger firing `GradualSlow 1.5 s` + `CommandTendrils` (or spawning 1 transient `0.65 s` phantom slam `3.0 m` away if `0` Tendrils are in range).
5. **High Tide `Space` Reset & Cooldown Halving:**
   - No core `AbilitySystem.cs` rewrite needed: `High Tide` landing emits `KitEffect.ReduceCooldown(Space, 9.0f)` for the instant reset, and `KorvaKit.OnSpawn` for `TidalVault` emits `KitEffect.ReduceCooldown(Space, 4.5f)` whenever Korva holds `HighTideBuff`.
6. **Data & Visual Assets (Client / Catalog):**
   - Author champion + ability + rite definitions in the custom catalog layer (character stats, 9 abilities, 15 `Upgrade` rows, 2 `Living` summon templates: `AbyssalTendril` and `SoulEcho`).
   - Client presentation needs telegraph decals for the `4.6 m × 1.25 m` slam lane, the `6.5 m` Soul Echo tether ring, and Tide-Bell audio/emerge animations.
