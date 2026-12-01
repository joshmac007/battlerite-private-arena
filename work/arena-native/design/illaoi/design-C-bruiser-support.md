# Champion Design C — Orenna, Cantor of the Sunken Choir

> **Angle:** Bruiser-Support / Zone Controller (2v2 & 3v3 Specialist)
> **Mechanical Inspiration:** Illaoi (*League of Legends*) — priestess of motion, wall/pillar-anchored summons, telegraphed rectangular slams, spirit extraction, and teamfight-warping sanctuary ultimate — translated natively into Battlerite's 30 Hz WASD skillshot arena, 40 HP recovery cap, energy/EX economy, and existing server engine primitives.
> **Originality:** Original champion name, lore, visual theme, and ability names. No external IP names or assets.

---

## 1. Concept

### Identity & Fantasy
- **Name:** **Orenna**, *Cantor of the Sunken Choir*
- **Role:** **Support** *(Sub-role: Melee Bruiser-Support / Territorial Zone Controller)*
- **Visual & Thematic Fantasy:** A broad-shouldered coastal priestess in salt-bleached liturgical robes and barnacle-encrusted bronze pauldrons, wielding a heavy **Bronze Bell-Censer** slung on a braided anchor-chain. Where other supports hide behind pillars and lob restorative orbs from afar, Orenna marches straight to the center orb and claims stone for her team. Every toll of her bell awakens translucent cerulean-and-amber **Choir Tendrils** from arena walls, pillars, and tide-spires. When commanded, they arc overhead in glowing sea-foam rectangles and slam down—crushing enemies who dare trespass while dousing allies caught in the spray with cleansing brine.
- **Lore Hook:** High Cantor of the Drowned Belfry, Orenna believes stillness is drowning and footing is faith. She enters the Arena as a living breakwater: wherever her choir takes root, her allies stand firmer and strike harder, while enemies who dive recklessly find the arena walls themselves answering her bell.

### Three Design Pillars
1. **Sanctuary Through Pressure (Dual-Purpose Slams):** Every Choir Tendril is simultaneously an enemy hazard and an allied haven. Narrow, heavily telegraphed rectangular slams punish enemies who enter her territory while healing allies caught in the same tide-spray—turning spacing into a shared team mini-game rather than passive aura healing.
2. **The Shared Reckoning (Team-Wide Focus Extraction):** Pulling an enemy's Spirit Effigy creates a stationary focus target in front of Orenna that her *entire team* can attack, echoing damage back to the tethered opponent and accelerating allied momentum. It gives a slow melee support decisive mid-range threat without unconditional gap-closing.
3. **Earn Your Footing (Telegraphed Counterplay, Zero Free Stalls):** Every high-impact payoff—wave-slams (`0.55 s`), Tendril slams (`0.70 s` normal / `0.45 s` ult), Spirit extraction (`0.55 s`), and Sanctuary (`0.55 s`)—is crisply telegraphed, dodgeable laterally with WASD, and interruptible by killing Tendrils or disengaging her zone. Her personal self-healing requires active combat hits, never out-of-combat corner stalling.

### Strengths, Weaknesses & Counterplay
| Dimension | Details |
| --- | --- |
| **Strengths** | Premier objective & mid-orb control around Mount Araz's inner pillars; elite anti-dive peel (`EX-Q`, `R`, Warden Tendrils); turns 2v2/3v3 brawls into team-wide focus windows via `E` Spirit Effigy; blocks linear enemy projectiles with `Mass = 0` Tendrils; credible frontline duelist inside her setup. |
| **Weaknesses** | Below-average open-field chase (`3.95 m/s`, single `5.5 m` leap); no personal `Q` counter/directional shield; lower raw single-target healing per second than backline supports (`Pearl`, `Oldur`, `Blossom`) in long-range poke stalemates; vulnerable if dragged away from pillars/walls or caught while Tendrils are cleared. |
| **Enemy Counterplay** | **1. Sidestep perpendicularly:** Narrow `1.4–1.5 m` slam rectangles reward crisp lateral WASD movement.<br>**2. Focus-kill Tendrils (`35–45 HP`):** Destroying a Tendril during its `0.70 s` wind-up cancels its slam completely.<br>**3. Dodge or pillar-block `E`:** Denies her team focus-target echo, AoE double-dip, and Vessel sprout.<br>**4. Disengage `F` Sanctuary:** Zero hard stun on `F`; walking out of the `4.5 m` ring for `6.0 s` wastes her 100-energy peak.<br>**5. Poke from `> 7.5 m`:** Out-ranges her `M2` (`6.2 m`) and `Space` (`5.5 m`) when `E` is on cooldown. |

---

## 2. Base Statistics

| Stat | Orenna | Heavy Bruiser (`Bakko`/`Rook`/`Thorn`) | Medium Bruiser (`Raigon`/`Freya`) | Melee Support (`Ulric`) | Ranged Support (`Oldur`/`Pearl`/`Blossom`) |
| --- | --- | --- | --- | --- | --- |
| **MaxHealth** | **`240`** | `260` | `240` | `240` | `190–210` |
| **MovementSpeed** | **`3.95 m/s`** | `4.00 m/s` | `4.10 m/s` | `3.90 m/s` | `3.75 m/s` |
| **Spell / Map Radius** | **`0.65 / 0.65 m`** | `0.70 / 0.70 m` | `0.60 / 0.60 m` | `0.70 / 0.70 m` | `0.50–0.65 m` |
| **MaxEnergy** | **`100`** | `100` | `100` | `100` | `100` |
| **Class Resource** | **`Resonance` (`MaxRage = 3`)** + **`Resonant Stone` (`10 s` passive)** | `MaxRage = 3` (Bakko/Rook) | `MaxRage = 3` (Raigon) | `ChargedAbility` (`8 s`) | `ChargedAbility` (`6–8 s`) |

### Stat Justification
- **`240 HP`:** Identical to Battlerite's other melee support (`Ulric`) and medium bruisers (`Raigon`, `Freya`). `+30` to `+50` HP over ranged supports lets Orenna anchor mid-orb space and survive trading M1s, while `-20` HP below heavy bruisers (`260`) accounts for her shields, ally heals, and projectile-blocking summons.
- **`3.95 m/s`:** Splits the exact gap between `Ulric` (`3.90 m/s`) and heavy bruisers (`4.00 m/s`). `+0.20 m/s` over ranged supports allows her to pressure melee spacing around pillars, while `-0.15` to `-0.25 m/s` below agile melees ensures she cannot relentlessly run down opponents who leave her nest.
- **`0.65 m` Hitbox:** Matches `Ruh Kaan` and `Oldur`. Narrower than `0.70 m` juggernauts so she navigates Mount Araz's inner pillars and her own `0.45 m`-radius Tendrils without body-snagging, yet sturdy enough to physically screen skillshots for fragile allies.

---

## 3. Complete Ability Kit

> **Conventions:** All timings assume Battlerite's 30 Hz simulation clock (`33.3 ms`/tick). `IsDirectHit = false` strikes (`AreaObject`, `Throw`, `PBAoE`) naturally **bypass `Trance` and `DirectionalShield` counters**, while `IsDirectHit = true` strikes (`Melee`, `Projectile`) trigger them. Exactly **2 EX abilities** (`EX-M2` and `EX-Q`), both costing **`25` Energy** and sharing cooldown with their base slots (`EXSharedCooldown = True`).

### Quick Reference Table

| Slot | Name | Energy | CD (s) | Cast / Post (s) | Move While Casting | Primary Numbers (Dmg / Heal / Shield) | CC / Utility | Engine Primitive |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Passive** | Resonant Stone | `0` | `10.0` | Auto (`0.8 s` emerge) | — | Spawns `45 HP` Anchored Tendril | Pillar/wall anchor (`≤ 5.5 m`) | `Living` summon + wall query |
| **M1** | Bell-Censer Strike | `+5` | `0.0` | `0.35 / 0.25` | `0.75` (`StopClose`) | `10` dmg | `+1` Resonance (max `3`), `-0.5 s` Q CD | `Melee` (2-hit `AbilityNext`) |
| **M2** | Choir's Toll | `+6` / `+4` | `4.5` | `0.55 / 0.20` | `0.35` | `16` (`+3`/stk, max `25`) dmg; `12` (`+2`/stk, max `18`) ally heal; `6–12` conditional self-heal | Line wave (bypasses counters) | `AreaObject` (thick-line) |
| **EX-M2** | Riptide Decree | **`-25`** | `4.5` *(shared)* | `0.35 / 0.20` | `0.50` | `14` dmg; `12` ally heal | **`Immobilize` (`1.1 s`)** + commands Tendrils | `AreaObject` + `Immobilize` + command |
| **Space** | Breaker's Lunge | `+6` | `8.0` (`4.0` in F) | `0.10 / 0.15` | Stop (`TravelBuff`) | `14` dmg; `12` AoE shield (`2.0 s`) | **`Stun` (`0.35 s`)** + `0.5 m` KB + commands Tendrils | `TravelBuff` (`IgnoreWalls`, `Unhittable`) + `PBAoE` |
| **Q** | Tide-Spire | `+4` | `8.0` | `0.20 / 0.15` | `0.70` | `10` dmg; `8` ally heal | `1.8 m` KB + spawns `35`/`45 HP` Tendril | `Throw` → `Living` summon |
| **EX-Q** | Aegis of the Reef | **`-25`** | `8.0` *(shared)* | `0.10 / 0.15` | `1.00` | `20` AoE shield (`2.5 s`) + immediate slam | Spawns `55 HP` Spire w/ **`-25%` `Fortify` aura (`3.5 s`)** | `Throw` (`0 s`) → `Living` summon (`Ticks` aura) |
| **E** | Soul Dredge | `+7` | `10.0` | `0.55 / 0.20` | `0.35` | `8` hit dmg; `55 HP` Effigy (`45%` dmg echo = max `25`); `10` shatter AoE heal | `+15%` ally Haste; Vessel `1.4 s` `GradualSlow` + wall Tendril | `Projectile` → `Living` Effigy + `SoulBind` link |
| **R** | Undertow Surge | **`-25`** | `15.0` | `0.25 / 0.20` | `0.75` | `12` dmg; `+20 HP` / `+4.0 s` Tendril refresh | **`Incapacitate` (`2.0 s`)** + `2.2 m` KB; ally **Cleanse** + `+30%` Haste (`2.0 s`) | `PBAoE` + `Incapacitate` + `Dispel` + `ExtendBuff` |
| **F** | Sanctuary of the Undertow | **`-100`** | `1.0` | `0.55 / 0.20` | Stop (`IgnoreInterrupts`) | `26` impact dmg; `18` ally heal + `15` shield | `1.2 s` `GradualSlow`; `3–5` untargetable Tendrils (`0.45 s` slams), `4.5 m` `+15%` Haste/`Empower` ring (`6.0 s`), halves `Space` CD | `TravelBuff` (`MaxR=0`) + `AreaObject` (`Ticks`) + `Living` spawns |

---

### Detailed Per-Slot Specifications

#### Passive — `Resonant Stone`
- **Behavior:** Every **`10.0 s`** (starts ready at `t = 0.0 s` when round gates drop; pauses while Orenna is dead), if Orenna is within **`5.5 m`** of any permanent wall or `LowBlock` interior pillar and no existing Choir Tendril sits within **`3.8 m`** of that nearest wall point (and she has `< 3` non-ultimate Tendrils), an **Anchored Choir Tendril** (`45 HP`, `12.0 s` lifetime) emerges flush to that wall over `0.80 s`. If no valid wall spot is in range or she is already at 3 Tendrils, the charge holds ready until conditions are met.
- **Engine Primitive:** Kit-managed `RageTicker` / `ChargedAbility`-style timer + `IKitWorld` nearest-wall query → `KitEffectKind.Spawn` (`Living` summon).

---

#### M1 — `Bell-Censer Strike`
- **Behavior:** Alternates heavy left-to-right and right-to-left arcs with her chained Bronze Bell-Censer. Each hit on an enemy champion, Spirit Effigy, or Center Orb grants **`+1` *Resonance* charge** (`MaxRage = 3`, persists until spent by `M2`) and reduces `Q` (*Tide-Spire*) cooldown by **`0.5 s`**.
- **Cast / Post-Cast:** `0.35 s` / `0.25 s` (`0.60 s` full cycle; `16.7` sustained DPS).
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.75`, `StopCloseToEnemies = True`, `StopDistance = 0.25 m`, `StopConeAngle = 45°`).
- **Cooldown:** `0.0 s` (2-hit `AbilityNext` chain, `AbilityResetTime = 1.2 s`).
- **Range / Geometry:** Cone, `Radius = 2.1 m`, `Angle = 95°` (`AreaMelee = False`, selects best single target in inner `10°` cone then nearest).
- **Damage / Heal:** `10` damage / `0` heal.
- **CC:** None.
- **Energy Gain:** `+5` per enemy champion hit (`+2.5` on Spirit Effigy; `0` on Center Orb / other summons).
- **Telegraph:** Crisp `0.35 s` bronze bell back-swing with sea-foam trail.
- **Can Hit:** Enemies, Spirit Effigy, enemy `Living` summons, Center Orb.
- **Interactions:** `IsDirectHit = true` (triggers `Trance` and `DirectionalShield` counters). Fuels `M2` (*Resonance*) and `Q` (`CooldownBooster`), rewarding frontline brawling.
- **Engine Primitive:** **`Melee`** (`AbilityNext` 2-hit combo, `CooldownBooster` on `Q`, `ChargeProgress` on `Rage`).

---

#### M2 — `Choir's Toll`
- **Behavior:** Orenna raises her Bell-Censer and slams a transient spectral **Choir Wave** straight ahead along the ground, consuming all current *Resonance* stacks (`0–3`). Damages enemies and Center Orb along the corridor while dousing allies in restorative brine. If the wave strikes at least `1` enemy champion or Spirit Effigy, Orenna also restores her own health (gating self-sustain to active combat).
- **Cast / Post-Cast:** `0.55 s` / `0.20 s` (cancelable with `C` key during wind-up for classic Battlerite fake-outs).
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.35` — slow committed stride telegraphing direction).
- **Cooldown:** `4.5 s`.
- **Range / Geometry:** Rectangular thick-line corridor (`Length = 6.2 m`, `Width = 1.5 m`, spanning `-0.4 m` behind to `+5.8 m` ahead of Orenna's release position).
- **Damage / Heal:**
  - **Enemies / Orb:** `16` base `+ 3` per *Resonance* stack (`16 / 19 / 22 / 25` damage).
  - **Allies (excluding self):** `12` base `+ 2` per *Resonance* stack (`12 / 14 / 16 / 18` healing).
  - **Self (conditional — only if hitting ≥ 1 enemy champion or Spirit Effigy):** `6` base `+ 2` per *Resonance* stack (`6 / 8 / 10 / 12` self-healing).
- **CC:** None.
- **Energy Gain:** `+6` if hitting ≥ 1 enemy champion/Spirit, OR `+4` if healing ≥ 1 injured ally (max `+6` per cast).
- **Telegraph:** Glowing sea-foam ground rectangle locked to aim direction during the last `0.40 s` of wind-up, accompanied by an audible rising bell harmonic.
- **Can Hit:** Enemies, Allies, Self (conditional), Spirit Effigy, enemy summons, Center Orb.
- **Interactions:** `IsDirectHit = false` (**bypasses `Trance` and `DirectionalShield` counters**). Does **not** trigger or suffer from Choir Tendril multi-slam DR (never self-sabotages Tendril combos). Passes through `LowBlock` pillars? **No** — clipped by walls/pillars along the corridor so enemies can play pillar LOS, while still clearing narrow corner angles cleanly.
- **Engine Primitive:** **`AreaObject`** (thick-line / `CircleVsThickLine` single-pulse strike) + `ModifyState` (consumes `Rage`).

---

#### EX-M2 — `Riptide Decree` *(EX Slot 1 of 2)*
- **Behavior:** Spends `25` Energy to unleash a faster, wider **Commanding Tide-Wave** that roots enemies in place and immediately commands every active Choir Tendril within `7.5 m` of the wave's midpoint to slam into the rooted target(s). Does not consume *Resonance* stacks.
- **Cast / Post-Cast:** `0.35 s` / `0.20 s`.
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.50`).
- **Cooldown:** `4.5 s` (**shared with M2**).
- **Range / Geometry:** Rectangular thick-line (`Length = 7.0 m`, `Width = 1.8 m`).
- **Damage / Heal:** `14` damage to enemies; `12` healing to allies (no conditional self-heal; self-healing comes from the commanded Tendril slams!).
- **CC:** **`Immobilize` (Root) `1.1 s`** on enemies hit (allows enemy escapes/casts, holds them squarely inside the `0.70 s` Tendril slam wind-up).
- **Energy Cost / Gain:** **`-25` Energy** / `0` gain.
- **Telegraph:** Sharp double-chime + bright turquoise wave crest (`0.35 s` wind-up) followed immediately by `0.70 s` Tendril slam rectangles converging on the rooted victim.
- **Can Hit:** Enemies, Allies, Spirit Effigy, enemy summons, Center Orb.
- **Interactions:** `IsDirectHit = false` (bypasses counters). Solves Orenna's kiting weakness against ranged champions by pinning them long enough for wall/pillar Tendrils to connect.
- **Engine Primitive:** **`AreaObject`** (thick-line) + `Immobilize` buff + `KitScript` Tendril command broadcast.

---

#### Space — `Breaker's Lunge`
- **Behavior:** Orenna vaults forward in a heavy arc over terrain and slams her bronze bell onto the landing point—micro-stunning enemies, shielding nearby allies (and herself), and **commanding all active Choir Tendrils within `7.0 m`** of her landing point to Slam!
- **Cast / Post-Cast:** `0.10 s` / `0.15 s` (`IgnoreGlobalCooldown = True`, `IgnorePostCasting = True` for snappy reactive defense).
- **CanMoveWhileCasting:** `False` (enters `TravelBuff` immediately).
- **Cooldown:** `8.0 s` (**halved to `4.0 s`** during `F` *Sanctuary of the Undertow*).
- **Range / Geometry:** Leap `MinRange = 1.5 m`, `MaxRange = 5.5 m`, distance-scaled flight `Duration = 0.30–0.45 s` (`IgnoreWalls = True` crosses all `LowBlock` pillars; `Unhittable = True` full i-frames mid-air). Landing shockwave `Radius = 2.2 m`. Tendril command acquisition radius `7.0 m`.
- **Damage / Heal / Shield:** `14` damage to enemies; grants a **`12` Shield (`2.0 s`)** to all allies in the `2.2 m` landing ring (and to Orenna if she hits ≥ 1 enemy champion/Spirit OR shields ≥ 1 ally).
- **CC:** **`Stun` `0.35 s`** (channel/cast interrupt) + **`0.5 m` radial Knockback (`0.15 s`)**.
- **Energy Gain:** `+6` on hitting ≥ 1 enemy champion/Spirit.
- **Telegraph:** High vault arc + expanding circular landing ring (`0.30–0.45 s` air time), followed by `0.70 s` (`0.45 s` in `F`) Tendril slam rectangles.
- **Can Hit:** Enemies, Allies (shield), Self (conditional shield), Spirit Effigy, enemy summons, Center Orb.
- **Interactions:** Landing shockwave has `IsDirectHit = false` (bypasses counters). Tendrils prioritize slamming the closest enemy hit by `Space`, then the closest Spirit Effigy within `5.2 m` of landing, then the landing point itself (so defensive leaps onto an ally still call healing Tendril spray across the ally!).
- **Engine Primitive:** **`TravelBuff`** (`IgnoreWalls`, `Unhittable`, `UseDistanceFraction = True`) + landing **`PBAoE`** + `Stun` + `Knockback` + `Shield` + `KitScript` Tendril command.

---

#### Q — `Tide-Spire`
- **Behavior:** Lobs a consecrated bronze tide-anchor to a target point (arcing over `LowBlock` pillars). On impact, knocks back enemies, splashes healing onto allies, and sprouts a **`Living` Choir Tendril** that physically blocks linear projectiles and autonomously guards its perimeter.
- **Cast / Post-Cast:** `0.20 s` / `0.15 s`.
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.70`).
- **Cooldown:** `8.0 s` (reduced `-0.5 s` per `M1` hit via `CooldownBooster`).
- **Range / Geometry:** `MaxRange = 7.5 m`, `TimeUntilHit = 0.35 s`, impact `Radius = 2.0 m`. Spawned Tendril has `PhysicsCollisionRadius = 0.45 m`, `SpellCollisionRadius = 0.55 m`.
- **Damage / Heal:** `10` damage to enemies; `8` instant heal to allies (including self if cast at feet).
- **CC:** **`1.8 m` radial Knockback (`0.25 s`)** pushing enemies away from the landing point (peel).
- **Energy Gain:** `+4` if impact hits ≥ 1 enemy champion.
- **Telegraph:** Ground target ring (`r = 2.0 m`) filling over `0.35 s` flight time; if within `1.2 m` of a wall/pillar, a subtle stone-anchor preview snap-ring appears.
- **Can Hit:** Enemies, Allies, Self, Spirit Effigy, Center Orb.
- **Interactions:** `IsDirectHit = false` (bypasses counters). If target point is within **`1.2 m` of a wall or `LowBlock` pillar**, snaps flush to the stone as an **Anchored Tendril (`45 HP`, `12.0 s`)**; otherwise roots in open ground as a **Freestanding Tendril (`35 HP`, `8.0 s`)** — guaranteeing full Sudden Death functionality once perimeter walls enter the fog. If Orenna already has `3` non-ultimate Tendrils, the oldest despawns cleanly.
- **Engine Primitive:** **`Throw`** (`TimeUntilHit = 0.35 s`) → spawns **`Living` summon** (`Mass = 0`, `KitTicks` Warden scanner) + `Knockback`.

---

#### EX-Q — `Aegis of the Reef` *(EX Slot 2 of 2)*
- **Behavior:** Instant reactive sanctuary ward. Spends `25` Energy to immediately erupt a **Fortified Reef-Spire** (`0.0 s` flight time!) at a target point within `7.5 m`, shielding allies inside its radius, projecting a protective damage-reduction aura, and triggering **1 immediate protective slam** away from the nearest ally (or toward the nearest enemy within `5.2 m`).
- **Cast / Post-Cast:** `0.10 s` / `0.15 s` (`IgnoreGlobalCooldown = True`, `IgnorePostCasting = True`).
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 1.00`).
- **Cooldown:** `8.0 s` (**shared with Q**).
- **Range / Geometry:** `MaxRange = 7.5 m`, `TimeUntilHit = 0.0 s`. Reef-Spire stats: **`55 HP`**, **`5.0 s` lifetime** (`PhysicsCollisionRadius = 0.50 m`, `SpellCollisionRadius = 0.60 m`), sanctuary aura **`Radius = 3.2 m`**.
- **Damage / Heal / Shield:**
  - **On Spawn:** Grants **`20` Shield (`2.5 s`)** to Orenna and all allies inside `r = 3.2 m`.
  - **Aura (`3.5 s` while Spire lives):** Allies standing inside `r = 3.2 m` receive **`-25%` incoming damage (`Fortify`)** (refreshed on `0.5 s` ticks; drops immediately if the Spire is destroyed!).
  - **Immediate Slam:** Spire winds up (`0.70 s`) and slams for standard Tendril values (`16` enemy dmg / `25%` Slow `0.8 s` / `8` ally heal).
- **CC:** `25%` Slow (`0.8 s`) from the slam.
- **Energy Cost / Gain:** **`-25` Energy** / `0` gain.
- **Telegraph:** Instant translucent coral-dome shimmer (`r = 3.2 m`) + `55 HP` Spire health bar + `0.70 s` slam rectangle.
- **Can Hit:** Allies/Self (Shield + Fortify + slam heal), Enemies (slam dmg/slow + projectile bodyblock).
- **Interactions:** Counts toward the `3` non-ultimate Tendril cap (despawns oldest normal Tendril if at cap, never replaces another Reef-Spire unless recasting a second). Directly mirrors `Blossom`'s `EX-Q` (*Forest Sanctuary*) as a high-skill reactive ally save.
- **Engine Primitive:** **`Throw`** (`TimeUntilHit = 0.0 s`) → **`Living` summon** (`55 HP`, `Ticks` aura applying `Fortify` + spawn `Shield`) + queued `AreaObject` slam.

---

#### E — `Soul Dredge`
- **Behavior:** Orenna whips a ghostly bronze-linked anchor-tendril forward. On hitting an enemy champion, she deals impact damage and wrenches a stationary **`55 HP` Spirit Effigy** (`Living` proxy) into existence `1.8 m` in front of her, tethering it to the victim for **`4.0 s`** (`9.5 m` break radius).
  - **Team-Wide Focus Target:** The Effigy is attackable by **Orenna AND all her teammates** (untargetable by enemies; `IsImmaterial = True` so it does not block melee movement). **`45%`** of all damage dealt to the Effigy is echoed on the next tick to the tethered enemy champion (maximum **`24.75` echoed damage** across the Effigy's `55 HP`, mitigated by the target's `Shield`/`Fortify`, bypassing directional shields/counters).
  - **Allied Momentum:** Any ally who hits the Effigy gains **`+15%` Haste (`1.5 s`)** and **`50%` normal hit energy**.
  - **Tendril Priority:** Active Tendrils within `6.5 m` of the Effigy automatically prioritize slamming the Effigy (once `0.40 s` after spawn, then every `3.0 s` if still alive). AoE / Tendril slams hitting both the enemy and their Effigy deal direct damage PLUS the `45%` echo!
  - **Shatter / Tether-Break → *Tide-Marked (Vessel)*:** If the `55 HP` Effigy is **killed** OR the tethered enemy **moves `> 9.5 m`** from the Effigy before `4.0 s` elapses:
    1. Victim suffers **`GradualSlow` (`1.4 s`)** and becomes **Tide-Marked (`3.5 s`)**, immediately sprouting `1` Anchored Tendril on the nearest valid wall/pillar within `6.5 m` (if `< 3` non-ult Tendrils, `≥ 3.0 m` separation) and triggering `1` immediate Tendril slam toward them.
    2. **Shatter Bonus (kill only, not tether-break):** Emits a `3.5 m` restorative burst around the Effigy healing Orenna and allies for **`10` HP**.
    3. If the victim stays within `9.5 m` and the Effigy survives the full `4.0 s`, it vanishes cleanly with **no Vessel penalty**.
- **Cast / Post-Cast:** `0.55 s` / `0.20 s` (no `0.75 s` post-hit self-root; Effigy manifests `0.25 s` after impact while Orenna is free to act!).
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.35`).
- **Cooldown:** `10.0 s` (cannot recast while an Effigy is active).
- **Range / Geometry:** Linear `Projectile`, `Range = 8.0 m`, `Speed = 21 m/s`, `Radius = 0.45 m`. Effigy `SpellCollisionRadius = 0.65 m`, placed `1.8 m` ahead of Orenna (clamped to valid terrain).
- **Damage / Heal:** `8` direct impact damage; up to `24.75` echoed damage (`45%` of `55 HP`); `10` AoE ally heal on Effigy shatter.
- **CC:** **`GradualSlow` (`1.4 s`)** on Vessel trigger (none on initial hit).
- **Energy Gain:** `+7` on enemy champion hit (`0` from echoed damage).
- **Telegraph:** Distinct chain-rattle wind-up (`0.55 s`), bright tethered anchor projectile, unmistakable glowing blue-gold Spirit Effigy with a `9.5 m` circular tether boundary ring on the floor.
- **Can Hit:** Stops on first enemy champion, `Living` summon (blocks without pulling Spirit), Center Orb (deals `8` dmg, no Spirit), or `LowBlock`/wall collision.
- **Interactions:** `IsDirectHit = true` (blocked/reflected by `Trance`, `DirectionalShield`, `Bubble Barrier`, and `LowBlock` pillars — preserving minion-free arena counterplay!).
- **Engine Primitive:** **`Projectile`** (`DestroyOnMapCollision = True`) → spawns **`Living` summon** (`SpiritEffigy`, `55 HP`, `4.0 s`, `IsImmaterial`) + **`SoulBind`-style link debuff** (`OnDamaged` next-tick damage share) + `LinkEffectEventSpell` tether + `GradualSlow`.

---

#### R — `Undertow Surge`
- **Behavior:** Orenna tolls her bell overhead with a resonant shockwave (`PBAoE`) that peels diving enemies off her team with a brief knockback and damage-breaking `Incapacitate`, cleanses and hastes allies inside the wave, and fortifies any nearby Choir Tendrils.
- **Cast / Post-Cast:** `0.25 s` / `0.20 s`.
- **CanMoveWhileCasting:** `True` (`MoveSpeedFractionCasting = 0.75`).
- **Cooldown:** `15.0 s`.
- **Range / Geometry:** Point-blank circle `Radius = 3.4 m` centered on Orenna.
- **Damage / Heal / Utility:**
  - **Enemies hit:** `12` damage + **`2.2 m` radial Knockback (`0.25 s`)** + **`Incapacitate` `2.0 s`** (breaks immediately on any damage).
  - **Allies hit (including Orenna):** **Cleanses** negative debuffs (`Dispel`) + grants **`+30%` `Haste` (`2.0 s`)**.
  - **Allied Choir Tendrils in radius:** Restores **`+20` HP** and extends remaining lifetime by **`+4.0 s`** (capped at max lifetime).
- **CC:** `Incapacitate` (`2.0 s`, damage-breaking) + `2.2 m` Knockback.
- **Energy Cost / Gain:** **`-25` Energy** / `0` gain.
- **Telegraph:** Golden-blue expanding bell-ring wave over `0.25 s` (`r = 3.4 m`).
- **Can Hit:** Enemies, Allies, Self, allied Choir Tendrils, Spirit Effigy (does not damage Effigy so it won't accidentally break Incap via echo!).
- **Interactions:** `IsDirectHit = false` (bypasses counters). Intentionally does **not** command Tendril slams so Orenna never accidentally wakes up her own `2.0 s` Incapacitated target; gives her team a clean `2.0 s` reset to reposition, drop `Q`, or line up `E` → `M2`.
- **Engine Primitive:** **`PBAoE`** + `Knockback` + `Incapacitate` + `Dispel` + `Haste` + `ExtendBuff`/`Heal` on Tendrils.

---

#### F — `Sanctuary of the Undertow` *(Ultimate)*
- **Behavior:** Orenna leaps briefly into the air (**CC- & displacement-immune / `IgnoreInterrupts`** during cast) and drives her Bell-Censer into the arena floor, shattering the ground into a **`4.5 m` Consecrated Sanctuary** for **`6.0 s`**:
  1. **Impact Pulse (`r = 4.2 m`):** Deals **`26` damage** + **`1.2 s` `GradualSlow`** to enemies, and grants **`18` instant heal** + **`15` Shield (`2.5 s`)** to Orenna and allies inside.
  2. **Sanctuary Ring (`r = 4.5 m`, `6.0 s`, `Ticks = 6`):** Allies standing inside the glowing tide-ring receive **`+15%` Haste** and **`+15%` `Empower`** (outgoing damage & healing), refreshed every `1.0 s`.
  3. **Sanctuary Tendril Nest (`3–5` Tendrils):** Erupts **`3` Consecrated Tendrils** (guaranteed base floor for 1v1/2v2!) **plus `1` additional Tendril per enemy champion or Spirit Effigy hit beyond the first**, up to **`5` max**, positioned evenly at `3.8 m` radius (clamped inward to intervening walls/pillars; oriented from Orenna's aim direction: `0°/120°/240°` for 3, `0°/90°/180°/270°` for 4, `0°/72°/144°/216°/288°` for 5).
  4. **Overdrive Rules (`6.0 s`):**
     - All Sanctuary-spawned Tendrils AND pre-existing Tendrils within `7.0 m` become **Untargetable (`IsUnHitable = True`)** for `6.0 s` (cannot be killed to cancel slams!).
     - All Tendril slam wind-ups drop from **`0.70 s` → `0.45 s`** (followed by a `0.45 s` post-slam lockout = `0.90 s` max cadence). **Ground telegraphs stay 100% visible** for fair WASD dodging!
     - On landing, all Sanctuary Tendrils immediately execute **1 converging inward slam** (`0.45 s` telegraph) aimed at the closest enemy/Spirit inside the ring (or Sanctuary center if none).
     - `Space` (*Breaker's Lunge*) remaining cooldown is immediately halved on cast, and `Space` cooldown is **halved (`8.0 s → 4.0 s`)** for the `6.0 s` duration (enabling `2` full commanded slam waves across the Sanctuary).
     - When the `6.0 s` Sanctuary expires, all F-spawned Tendrils despawn cleanly (returning Orenna to her normal 3-Tendril cap).
- **Cast / Post-Cast:** `0.55 s` / `0.20 s`.
- **CanMoveWhileCasting:** `False` (`IgnoreInterrupts = True` — cannot be stunned/knocked back during cast, though still takes damage).
- **Cooldown:** `1.0 s` (energy-gated).
- **Range / Geometry:** Impact `r = 4.2 m`; Sanctuary ground ring `r = 4.5 m`; Tendril spawn ring `r = 3.8 m`.
- **Energy Cost / Gain:** **`-100` Energy** / `0` gain (and Ultimate Tendril slams grant `0` energy).
- **Telegraph:** Dramatic `0.55 s` rising bronze-bell toll and expanding floor circle (`r = 4.2 m`) before impact; crisp high-contrast `0.45 s` rectangular slam telegraphs throughout.
- **Can Hit:** Enemies, Allies, Self, Spirit Effigy, enemy summons, Center Orb.
- **Interactions:** `IsDirectHit = false` (bypasses counters). Hitting an enemy AND their active `E` Spirit Effigy counts as 2 hits (`+1` extra Tendril even in a 1v1 → `4` Tendrils!). Enemies retain full movement agency after the `1.2 s` decaying slow to disengage the Sanctuary.
- **Engine Primitive:** **`TravelBuff`** (`MaxRange = 0`, in-place `IgnoreInterrupts` leap) + **`AreaObject`** (impact + `6.0 s` `Ticks = 6` Sanctuary ring) + **`Living` spawns** (`IsUnHitable` flag) + self **`Buff`** (`SanctuaryOverdrive`, `6.0 s`).

---

## 4. Choir Tendril ("Tentacle") System Specification

| Property | Exact Specification |
| --- | --- |
| **Entity Class** | Stationary `Living` summon (`Is("Living") && !Is("Character")`, `Mass = 0` — immovable, blocks champion pathing & linear enemy projectiles). Immune to all CC and knockbacks. Grants **`0` Energy** when damaged/killed by enemies. |
| **Creation Sources** | 1. **Passive (`Resonant Stone`):** Auto-sprouts on wall/pillar (`≤ 5.5 m` from Orenna, `≥ 3.8 m` from other Tendrils) every `10.0 s` (`0.80 s` emerge, untargetable while emerging).<br>2. **Q (`Tide-Spire`):** Active `Throw` (`0.35 s` flight). Snaps to wall/pillar if within `1.2 m`; else freestanding.<br>3. **EX-Q (`Aegis of the Reef`):** Instant (`0.0 s`) Fortified Reef-Spire anywhere within `7.5 m`.<br>4. **E (`Vessel` trigger):** Sprouts `1` wall/pillar Tendril within `6.5 m` of Vessel (`≥ 3.0 m` separation).<br>5. **F (`Sanctuary`):** Spawns `3–5` untargetable Tendrils on a `3.8 m` ring (ignores terrain/spacing, wall-clamped). |
| **Maximum Count** | **`3` active non-ultimate Tendrils** (FIFO: spawning a 4th despawns the oldest non-Reef-Spire Tendril). Expands to **`5` total** during `F` (`6.0 s`); F-spawned Tendrils vanish when `F` ends. |
| **Lifetime** | **Anchored (Wall/Pillar):** `12.0 s` · **Freestanding (Open Ground Q):** `8.0 s` · **Reef-Spire (EX-Q):** `5.0 s` · **Sanctuary (F):** `6.0 s`. *(No 30 s dormancy mechanic — cleanly bounded for 90 s arena rounds.)* |
| **HP & Killability** | **Freestanding:** `35 HP` · **Wall-Anchored:** `45 HP` · **Reef-Spire (EX-Q):** `55 HP` · **Sanctuary (F):** Untargetable (`IsUnHitable = True`). Cannot be healed by Orenna's own Tendril spray (only refreshed `+20 HP` by `R`). **Killing a Tendril before its slam lands immediately cancels the slam.** |
| **Hitbox & Collision** | Body: `PhysicsCollisionRadius = 0.45 m`, `SpellCollisionRadius = 0.55 m` (`0.50 / 0.60 m` for EX-Q Reef-Spire). Slam corridor (`AreaObject` capsule/rectangle): **`Length = 5.2 m`**, **`Width = 1.4 m`** (`half-width = 0.70 m`), originating at Tendril center. |
| **Slam Wind-up & Telegraph** | **Normal:** `0.70 s` wind-up (`0.20 s` post-slam recovery). **During `F`:** `0.45 s` wind-up + `0.45 s` post-slam lockout (`0.90 s` max cadence). **Always visible:** Ground rectangle fills base-to-tip with dual visual language (amber-red danger rim for enemies, luminous aqua-gold crest for allies). `IsDirectHit = false` (bypasses counters). |
| **Slam Damage & Heal** | **Enemies / Spirit / Orb:** `16` damage + `25%` `Slow` (`0.8 s`).<br>**Allies (including Orenna):** `8` healing.<br>**Energy Gain:** `+3` Energy to Orenna **at most once per triggered non-ult slam wave** if ≥ 1 enemy champion or Spirit is hit (`0` during `F` or from `EX-M2`). |
| **Ally Interactions** | 1. **Healing Spray:** Allies standing anywhere along the `5.2 × 1.4 m` slam corridor are healed for `8` HP (subject to DR).<br>2. **Projectile Cover:** `Mass = 0` body physically intercepts linear enemy projectiles (e.g., Jade `Snipe`, Bakko `Blood Axe`, Ruh Kaan `Shadowbolt`).<br>3. **EX-Q Fortify Aura:** Reef-Spire grants `-25%` damage taken inside `r = 3.2 m`. |
| **Triggers & Command Queue** | **Active Commands:** `Space` (`7.0 m` command radius from landing) and `EX-M2` (`7.5 m` from wave midpoint) immediately queue a slam (max queue depth `1` — prevents runaway FIFO backlog).<br>**Autonomous Triggers (shared `4.0 s` per-Tendril auto-CD; never interrupts an active slam):**<br>• **Spirit Priority (`3.0 s` cadence):** Auto-slams any live `E` Spirit Effigy within `6.5 m` (initial slam `0.40 s` after Effigy spawn).<br>• **Vessel Trigger:** Immediately auto-slams a newly Tide-Marked Vessel within `6.5 m`.<br>• **Warden Guard (`3.2 m` aura):** If an enemy champion enters within `3.2 m` of an idle Tendril (or attacks an ally inside `3.2 m`), the Tendril autonomously winds up (`0.70 s`) and slams them! |
| **Targeting Priority** | 1. **Active Command Target** (struck enemy on `Space`/`EX-M2`, or `Space` landing point if defensive).<br>2. **Live `E` Spirit Effigy** within `6.5 m` (strictly prioritized for autonomous slams).<br>3. **Tide-Marked Vessel** within `6.5 m`.<br>4. **Nearest Enemy Champion** inside the `3.2 m` Warden aura (preferring one who recently damaged an ally). |
| **Diminishing Returns (Fixed-Window)** | When a target (enemy OR ally) is hit by a Choir Tendril slam, a **non-refreshing `0.75 s` DR window** opens on that target (fixing LoL's self-sabotaging refreshing DR bug):<br>• **1st slam:** `100%` (`16` dmg / `8` heal)<br>• **2nd slam:** `50%` (`8` dmg / `4` heal)<br>• **3rd+ slam:** `25%` (`4` dmg / `2` heal)<br>*Worked totals:* 3 overlapping slams = **`28` dmg / `14` heal**; 5 overlapping Ultimate slams = **`36` dmg / `18` heal**. `M2` (*Choir's Toll*) is excluded from Tendril DR. |

---

## 5. Battlerites (16 Total · Loadout of 5)

> **Slot Distribution:** `2 M1` · `3 M2` · `3 Space` · `3 Q` · `3 E` · `1 R` · `1 F` = **`16` Battlerites** (exact match to Battlerite's `14–18` roster range, mean `15.4`).
> **`[DEFAULT]`** marks the 5 balanced starter loadout picks. Build tags highlight rites that swing Orenna toward **Pure Bruiser** or **Pure Support**.

| # | Slot | Battlerite Name | Category | Pick / Build Swing | Exact Effect & Numbers |
| --- | --- | --- | --- | --- | --- |
| 1 | **M1** | **Iron Clapper** | Offense | *Bruiser Swing* | `Bell-Censer Strike` deals **`+2` bonus damage** (`10 → 12`) and gains **`+10%` range** (`2.1 → 2.31 m`). While at `3` *Resonance* stacks, M1 hits also heal Orenna for **`3` HP**. |
| 2 | **M1** | **Choir's Cadence** | Support | *Support Swing* | `Bell-Censer Strike` increases `Q` cooldown reduction from `-0.5 s` to **`-0.8 s`** per hit, and each M1 hit on an enemy or Spirit heals the lowest-HP ally within **`5.0 m`** for **`4` HP**. |
| 3 | **M2** | **High Tide** | Mixed | **`[DEFAULT]`** | Increases `Choir's Toll` length by **`+15%`** (`6.2 → 7.13 m`) and refunds **`-0.75 s`** cooldown (`4.5 → 3.75 s`) whenever it hits at least `1` enemy champion, Spirit Effigy, or injured ally. |
| 4 | **M2** | **Crushing Undertow** | Offense / Control | *Bruiser Swing* | At `3` *Resonance* stacks, `Choir's Toll` deals **`+4` bonus damage** (`25 → 29`) and inflicts **`Armor Break` (`+15%` incoming damage for `2.5 s`)**; `MoveSpeedFractionCasting` improves from `0.35` to **`0.55`**. |
| 5 | **M2** | **Mending Spray** | Support | *Support Swing* | `Choir's Toll` restores **`+4` bonus healing** to allies (`12–18 → 16–22`) and applies a **`2.5 s` *Brine Mist* HoT** healing allies for **`6` HP** across `3` ticks (`+2`/tick). |
| 6 | **Space** | **Cresting Leap** | Mobility | **`[DEFAULT]`** | Increases `Breaker's Lunge` max range by **`+15%`** (`5.5 → 6.33 m`) and grants Orenna **`+25%` Haste for `1.5 s`** on landing. |
| 7 | **Space** | **Tide-Breaker's Shield** | Defense / Support | *Support Swing* | Increases `Breaker's Lunge` Shield by **`+6`** (`12 → 18`) and widens the shield radius from `2.2 m` to **`3.2 m`**. Shielding at least `1` ally reduces `Space` cooldown by **`-1.5 s`** (`8.0 → 6.5 s`). |
| 8 | **Space** | **Second Swell** | Offense / Control | *Bruiser Swing (Recast)* | Hitting an enemy champion or Spirit with `Breaker's Lunge` opens a **`2.5 s` `RecastBuff`** for **Afterswell** (`0.25 s` cast, `r = 2.4 m` PBAoE dealing **`8` dmg** + **`30%` Slow `1.0 s`** and commanding nearby Tendrils a second time at **`50%` dmg/heal**). |
| 9 | **Q** | **Deep Roots** | Utility / Defense | **`[DEFAULT]`** | Increases all Choir Tendrils' HP by **`+10`** (`35 → 45` freestanding, `45 → 55` wall-anchored, `55 → 65` EX-Q Reef-Spire) and reduces `Resonant Stone` passive sprout cooldown from **`10.0 s` → `8.0 s`**. |
| 10 | **Q** | **Living Bulwark** | Support / Defense | *Support Swing* | `Tide-Spire` landing heal increases from `8` to **`12`**. Whenever any Choir Tendril completes a slam, allies within **`2.2 m` of its base** gain a **`10` Shield (`2.0 s`)** (obeys `0.75 s` multi-slam DR). |
| 11 | **Q** | **Thrashing Kelp** | Offense / Control | *Bruiser Swing* | Choir Tendril slams deal **`+3` bonus base damage** (`16 → 19`), upgrade their slow to **`40%` (`1.2 s`)**, and reduce Warden autonomous slam cooldown from **`4.0 s` → `3.2 s`**. |
| 12 | **E** | **Shared Agony** | Offense / Support | **`[DEFAULT]`** | Increases `Soul Dredge` Spirit Effigy damage echo from **`45%` → `55%`** (max `30.25` echoed dmg) and boosts ally Haste from hitting the Effigy from `+15%` to **`+25%` (`1.5 s`)**. |
| 13 | **E** | **Drowned Weight** | Control | *Bruiser / Pick Swing* | Increases `Soul Dredge` projectile speed by **`+15%`** (`21 → 24.15 m/s`) and range by **`+1.0 m`** (`8.0 → 9.0 m`); on champion hit, pulls the victim **`1.5 m`** toward Orenna (`Knockback` pull) as their Spirit is wrenched free. |
| 14 | **E** | **Cleansing Shatter** | Support | *Support Swing* | Reduces `Soul Dredge` cooldown by **`-1.5 s`** (`10.0 → 8.5 s`). Shattering the Spirit Effigy widens the restorative burst to **`5.0 m`**, heals allies for **`+6` bonus HP** (`10 → 16`), and grants allies **`12` Shield (`2.0 s`)**. |
| 15 | **R** | **Resonant Bell** | Utility / Support | **`[DEFAULT]`** | Reduces `Undertow Surge` cooldown by **`-2.0 s`** (`15.0 → 13.0 s`), widens radius by **`+15%`** (`3.4 → 3.91 m`), and heals affected allies (incl. Orenna) for **`14` HP**. |
| 16 | **F** | **Cathedral of the Deep** | Mixed | *Flex / Teamfight* | Extends `Sanctuary of the Undertow` duration by **`+1.5 s`** (`6.0 → 7.5 s`), widens the Sanctuary ring to **`5.2 m`**, and increases allied `Empower` inside the ring from `+15%` to **`+25%`**. |

### Archetype Build Paths
- **Default Hybrid Anchor:** `High Tide` + `Cresting Leap` + `Deep Roots` + `Shared Agony` + `Resonant Bell`.
- **Pure Bruiser / Brawler Build:** `Iron Clapper` + `Crushing Undertow` + `Second Swell` + `Thrashing Kelp` + `Drowned Weight` *(trades ally healing/shield rites for `12` dmg M1 w/ sustain, `29` dmg Armor-Break M2, recast double-slam, `19` dmg `40%`-slow Tendrils, and `9 m` mini-pull E)*.
- **Pure Support / Fortress Healer Build:** `Choir's Cadence` + `Mending Spray` + `Tide-Breaker's Shield` + `Living Bulwark` + `Cleansing Shatter` *(turns M1 into splash healing, M2 into a `22 + 6` HoT wave, Space into a `6.5 s` `18`-shield peel, Tendrils into `10`-shield generators, and E shatters into `16` heal + `12` shield team swings)*.

---

## 6. Balance Sanity & Roster Comparisons

### 6.1 Benchmark Against Supports & Bruisers

| Champion | HP / Spd | Healing Output | Shield / Peel | Hard CC Budget | Burst / Orb Secure | How Orenna Compares |
| --- | --- | --- | --- | --- | --- | --- |
| **Orenna** | `240` / `3.95` | `12–18` M2 (`4.5 s` line) + `8–14` slam waves + `8` Q + `10` E shatter | `12` Space shield, `20` EX-Q shield + `-25%` Fortify, `R` Cleanse + `2.0 s` Incap | `0.35 s` Space stun; `1.1 s` EX-M2 Root; `2.0 s` R Incap | `25` M2 + `16` Tendril (`41`) | **Hybrid sweet spot:** stronger area control & focus amplification than supports, weaker open-field chase & burst than pure bruisers. |
| **Ulric** | `240` / `3.90` | `14` AoE heal ×3 (`5.5 s` chg, `-0.5 s`/M1) + `9` Space | `150°` DirShield, `EX-Q` `18` heal + `18` shield | `0.5 s` Chg M1 stun; `1.8 s` R stun; `2.2 s` F Incap | `20` Chg M1 + `14×3` E | Ulric has vastly superior hard-stun lock and reliable ranged heal charges; Orenna has superior multi-target zone denial, projectile-blocking summons, and damage echo. |
| **Blossom** | `190–210` / `3.75` | `3`-chg ranged heal + HoT + `MrStumpy` (`30 HP`, 5 ticks) | `EX-Q` `ForestSanctuary` (`50 HP`), `R` `90°` reflect, `Space` hop | `E` BoomBloom stun; `F` Weaken | Charged M1 + `E` | Orenna trades Blossom's ranged safety, stealth, and automatic circular tree HoT for `+30–50` HP frontline presence and lethal offensive slam threats. |
| **Pearl** | `190` / `3.75` | `21` (`7×3`) M2 (`7 s` CD) + `12` Q counter | `26` R shield + dispel; `4 s` slow-bubble; `Q` counter | `1.0 s` Chg M1 Silence; `2.6 s` F Jaws | `22` Chg M1 + `26` EX-E (`48`) | Pearl wins long-range poke and single-target healing; Orenna punishes melee comps diving onto Pearl-less allies and contests mid orb better in melee. |
| **Oldur** | `210` / `3.75` | `12 + 6` HoT M2 (`6 s` CD) + `12` Space | `Q` `180°` proj catch/reflect; `F` stasis rescue | `2.7 s` R Petrify; `1.0 s` E slow | `18` E + `20` M1 (`38`) | Oldur has stronger single-target burst/save and `2.7 s` Petrify; Orenna has superior sustained multi-target brawling and pillar control. |
| **Bakko** | `260` / `4.00` | Self-sustain only via rite (`The Red Axe`) | `180°` `Bulwark` reflect (`1.5 s` melee stun); `40` R AoE shield | `0.45 s` E wall stun; `2.2 s` EX-Space Incap | `28` M2 + `22` Space (`50`) | Bakko has `+20` HP, longer `8 m` leap, superior 1v1 burst and projectile reflection; Orenna brings actual team healing, sustained zone control, and `E` focus-fire share. |
| **Raigon** | `240` / `4.10` | `7–13` self-heal on M2 (`5 s` CD) | `1.5 s` `Parry` counter + counterattack | `1.6 s` E launch (`+1.7 s` EX-E Incap) | `20` Space + `20` M2 (`40`) | Raigon is faster (`4.10 m/s`), stickier, and dominates 1v1 chases; Orenna out-values him in stationary 2v2/3v3 brawls around pillars and protects backliners far better. |

### 6.2 Healing vs. the `40 HP` `MaxRecoveryHealth` (MRH) Cap
- **Strict MRH Compliance:** Every heal in Orenna's kit (`M2`, Tendril slams, `Q`, `E` shatter, `F`) is a normal ability heal—none restore permanent max HP past `MaxRecoveryHealth`.
- **Single-Target Throughput Guardrails:** Unempowered `M2` heals an ally for `12` every `4.5 s` (`2.67 HPS`, rising to `4.0 HPS` at 3 Resonance stacks—still below dedicated ranged supports' `3.5–5.5 HPS` from 3-charge heal pools). Her healing shines only when she **lines up multiple allies** or **brawls inside Tendrils** (`8 → 12 → 14` heal per wave with DR).
- **Anti-Stall Self-Heal Gate:** Orenna's `M2` self-heal (`6–12`) triggers **only when hitting ≥ 1 enemy champion or Spirit Effigy**, and Tendril slams require combat triggers. She can never hide behind a pillar in a 1v1 and top off her grey bar for free.
- **Preventing 40 HP Permanent Loss via Shields:** `Space` (`12` shield), `EX-Q` (`20` shield + `-25%` `Fortify`), and `F` (`15` shield) reward proactive timing right before enemy burst combos (`40–55` dmg), letting skilled Orenna players protect their team's `MRH` without inflating raw healing numbers.

### 6.3 CC Budget Verification
- **Base Kit Hard CC:** Only `0.35 s` `Stun` on `Space` (`8.0 s` CD)—strictly an interrupt/micro-lock matching `Rook` (`0.4 s`), `Bakko` (`0.45 s`), and `Thorn` (`0.25 s`).
- **Energy-Gated Setup/Peel CC:** `1.1 s` `Immobilize` on `EX-M2` (`-25 E`, target can still cast/escape) and `2.0 s` damage-breaking `Incapacitate` on `R` (`-25 E`, `15 s` CD—matching `Shifu R` `2.3 s` and `Bakko EX-Space` `2.2 s`).
- **Soft CC:** `25%` `0.8 s` Slow on Tendril slams, `1.8 m` peel KB on `Q`, `1.4 s` `GradualSlow` on `E` Vessel, `1.2 s` `GradualSlow` on `F`.
- **Verdict:** Zero long unconditional stuns, zero silences, zero panics. Opponents always keep agency to dodge telegraphed slams and walk out of `F`.

### 6.4 Mode Scaling Notes (1v1 / 2v2 / 3v3)
- **1v1 (Credible Duelist, Fair Counterplay):** `240 HP`, `3.95 m/s`, `Space` i-frame leap, `E` Effigy double-dip, and `F`'s guaranteed `3`-Tendril floor make her genuinely dangerous in end-of-round clutches. However, missing `E` or fighting off-walls leaves her exposed to faster duelists (`Raigon`, `Shifu`, `Croak`) and long-range kiters (`Jade`, `Jumong`).
- **2v2 (Ideal Core Loop):** Mount Araz's inner pillars sit `4.8 m` from the center orb, letting Orenna anchor Tendrils whose `5.2 m` slams blanket the orb bowl. `E` turns any enemy frontline overextension into a clean 2v1 burst on a `55 HP` Effigy, while `EX-Q` and `R` reliably rescue a single partner from double-dive comps.
- **3v3 (Peak Zone Controller — with Built-In Guardrails):** Multi-ally `M2` corridors, `3–5` Tendril `F` Sanctuaries, and 3-player `E` Effigy shatters make her a premier teamfight centerpiece. Four explicit guardrails prevent 3v3 runaway:
  1. **Effigy HP cap (`55 HP`):** Even if 3 teammates delete the Effigy in `1.0 s`, total echoed damage is hard-capped at `24.75` (`30.25` w/ `Shared Agony`).
  2. **Fixed `0.75 s` multi-slam DR:** Caps 5 overlapping Ultimate slams at `36` dmg / `18` heal per wave.
  3. **Energy gain cap:** Max `+3` Energy per Tendril slam wave regardless of how many enemies/Tendrils connect; `50%` energy on Effigy hits.
  4. **Counter-scaling destructibility:** In 3v3, three enemies can focus-delete a `35–45 HP` Tendril far faster during its `0.70 s` wind-up, demanding smart pillar/wall placement and `R`/`EX-Q` protection.

---

## 7. Implementation Notes (`work/arena-native/dataserver`)

### 7.1 Existing Kit Patterns Reused Directly

| Orenna Mechanic | Existing Kit Pattern to Reuse | Engine Primitives / Hooks Used |
| --- | --- | --- |
| **M1 (`Bell-Censer Strike`)** | `BakkoKit` / `RaigonKit` / `UlricKit` | `Melee` 2-hit `AbilityNext` chain, `CooldownBooster` reducing `Q` CD on hit, `ChargeProgress` building `Rage` (max `3`). |
| **M2 / EX-M2 (`Choir's Toll` / `Riptide Decree`)** | `ThornKit` (`RootClawThird` / `DeadRootsLineArea`) + `PolomaKit` / `UlricKit` | `AreaObject` thick-line (`CircleVsThickLine`), dual enemy-damage / ally-heal character loop, `Immobilize` buff. |
| **Space (`Breaker's Lunge`)** | `BakkoKit` (`ValiantLeap` + `WarShout`) + `RookKit` (`CrushingBlow`) | `TravelBuff` (`IgnoreWalls`, `Unhittable`, `UseDistanceFraction`), landing `PBAoE`, `Stun`, `Knockback`, `Shield`. |
| **Q / EX-Q (`Tide-Spire` / `Aegis of the Reef`)** | `BlossomKit` (`CreateObjectThrowScript`, `MrStumpyScript`, `ForestSanctuary`) + `PestilusKit` (`QueenThrowScript`) | `Throw` (`TimeUntilHit` `0.35 s` / `0.0 s`) spawning `Living` summons (`Mass = 0`, `Health`, `Duration`, `KitTicks.Due` aura pulses, `HealthfulBark`-style rite HP upgrade). |
| **E (`Soul Dredge` Effigy Echo)** | `PolomaKit` (`SoulBindScript`) + `JamilaKit` (`PhantomShadow`) + `RuhKaanKit` (`ClawOfTheWicked`) | `Projectile` spawning a `Living` Effigy, `SoulBindScript`-style `OnDamaged` next-tick damage-share ledger (recursion-safe), `LinkEffectEventSpell`, `GradualSlow`, optional `Knockback` pull (`Drowned Weight`). |
| **R (`Undertow Surge`)** | `PolomaKit` (`SpiritRift`) + `ShifuKit` (`TendonSwing`) + `PearlKit` (`BubbleShield`) | `PBAoE`, `Incapacitate` (`DestroyOnDamage = True`), `Knockback`, `Dispel`, `Haste`, `ExtendBuff` / `Heal` on allied Tendrils. |
| **F (`Sanctuary of the Undertow`)** | `RookKit` (`CrushingBlow`) + `BlossomKit` (`MrStumpy`) + `ThornKit` (`DeadRoots`) | In-place `TravelBuff` (`MaxRange = 0`, `IgnoreInterrupts`), `AreaObject` (`Ticks = 6` applying `Haste` + `Empower`), ring `KitEffectKind.Spawn` of `IsUnHitable` `Living` Tendrils. |
| **Space Recast (`Second Swell` rite)** | `CroakKit` (`FrogLeap` recast) / `ThornKit` (`Whiplash`) | `RecastBuff` with `Hit` trigger (`Duration = 2.5 s`, `ResetCooldownOnRecast = False`). |

### 7.2 New Server / Host Work Required

1. **Nearest Wall / Pillar Query on `IKitWorld` (`Sim/MatchSim.cs`, `Kits/KitApi.cs`):**
   - `MatchSim` already holds parsed `.clg` polygon geometry (`LowBlock` / `HighBlock`) for `SolveSlideCollision` and `GetValidPositionAlongLine`, but does not currently expose wall queries to `KitScript`s.
   - **Add:** `bool TryFindNearestWall(Vector2 origin, float maxRadius, out Vector2 point, out Vector2 normal)` on `IKitWorld`. Used by Passive (`Resonant Stone`), `Q` wall-snap (`≤ 1.2 m`), `E` Vessel wall Tendril spawn, and `F` ring wall-clamping.
2. **Delayed Oriented Rectangular Strike (`AreaObject` Telegraph + Parent-Death Cancel):**
   - Choir Tendril slams need a `0.70 s` (`0.45 s` in `F`) visible ground rectangle aligned from the Tendril toward its target that resolves once at expiry and **cancels if the Tendril dies first**.
   - **Implementation:** Keep the Tendril command queue, `4.0 s` Warden proximity scanner, and per-target non-refreshing `0.75 s` DR ledger **100% inside `OrennaKit.cs`** (`KitObject.Scratch` + `ctx.ObjectsOwnedBy`). On the host side, ensure `KitEffectKind.Spawn` for an `AreaObject` honors `Payload` fields (`Length`, `Width`, `Duration = windup`, `Direction`) and wire `TendrilScript.OnRemoved` to emit `RemoveSelf` on any active pending slam `AreaObject` child entity.
3. **Hostile-To-Owner `Living` Proxy (`SpiritEffigy`) & Partial Hit Energy (`Sim/MatchSim.cs`, `Vitals/Vitals.cs`):**
   - Existing `Living` summons (`MrStumpy`, `Queen`, `PhantomShadow`) inherit `Owner.Team` so only enemies attack them, award `0` energy on hit, and do not fire `SoulBind`-style damage-share hooks.
   - **Add:** Two small generic template fields on `Living`:
     - `AttackableByOwnerTeam = True` (flips team filter so Orenna and her allies can hit the Effigy while the enemy team cannot, while preserving `Owner = Orenna` for kill credit and `ObjectsOwnedBy`), and
     - `HitEnergyFraction = 0.5f` (grants `50%` normal energy to allied attackers).
   - Hook `MatchSim` vitals damage reporting on `Living` entities holding a `SpiritEcho` script (same callback `MatchSim` already invokes for `PolomaKit.SoulBindScript.Share` on `Character` entities).
4. **`SanctuaryOverdrive` Cooldown Halving:**
   - **Zero-engine-change option:** In `OrennaKit`, `BreakerLungeScript.OnSpawn` checks if Orenna holds `SanctuaryOverdrive` and immediately emits `KitEffectKind.ReduceCooldown` (`Ability = Space`, `Amount = 4.0 s`), and `SanctuaryScript.OnSpawn` halves any remaining `Space` cooldown. (Alternatively, add a generic `CooldownFactor` modification type to `AbilitySystem.cs`.)
5. **Additive Custom Champion Catalog Overlay (`Data/RetailCatalog.cs`):**
   - `Gameplay.go.bin` ships only the 28 retail champions. Supporting a 29th original champion requires an additive JSON/data patch loaded after `Gameplay.go.bin` to register Orenna's `Character` record, abilities, buffs, `Living` objects (`ChoirTendril`, `ReefSpire`, `SpiritEffigy`), and 16 `Upgrade` rows (plus client-side mesh/VFX/icon bindings).
