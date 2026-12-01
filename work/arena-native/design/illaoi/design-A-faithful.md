# Champion Design A (Faithful): Korsha, the Undertow

> **Design Angle:** **FAITHFUL** — Preserves the core mechanical identity of Illaoi (*terrain-anchored tentacle zone control, telegraphed linear slams, spirit-extraction damage echo, command-triggered multi-slams, and an unstoppable leap ultimate that raises a tentacle nest*) while adapting pacing, durations, bodyblock counterplay, 1v1/2v2 floors, and Sudden Death viability to Battlerite's 90-second, 30 Hz WASD arena combat.
> **Target Engine & Map Baseline:** Battlerite gameplay v410 data-driven server (`work/arena-native/dataserver/`), Mount Araz (`54.2 m × 31.2 m` outer `LowBlock` arena, 4 interior `LowBlock` pillars, `60 HP` Center Orb, `40 HP` `MaxRecoveryHealth` cap, `90 s` round + Sudden Death vortex).

---

## 1. Concept

- **Name & Title:** **Korsha, the Undertow**
- **Role:** Melee Bruiser (Heavy Juggernaut / Territorial Zone Controller)
- **Theme & Lore (Original):**
  A towering, salt-scarred anchorite from the Drowned Basilica of the Shattered Coast, Korsha carries a cracked bronze **Diving-Bell Censer** lashed to a heavy anchor-haft. Bound inside the bell is a dormant abyssal chorus known as **The Maw Below**. When Korsha enters the arena, every strike of her bell cracks nearby stone pillars and outer masonry, summoning luminous brine-and-obsidian **Abyssal Tentacles** directly from the architecture. She does not sprint across the arena to chase nimble skirmishers; she claims the pillars around the center orb, drags her opponents' **Spirit Echoes** loose with a heavy bell-chain, and dares them to fight her on ground she already owns.

### Three Core Design Pillars
1. **The Claimed Nest (Pillar & Wall Zone Control):** Korsha's true power lives in the ground she prepares. Her passive sprouts destructible Tentacles from Mount Araz's `LowBlock` pillars and perimeter walls, turning the `10 m` Center Orb bowl into an overlapping killbox of telegraphed slams.
2. **The Spirit Dilemma (Forced Positional Engagement):** Without unconditional gap-closing or hard lockdown, Korsha creates reach through **Soul Dredge (E)** — ripping out a stationary `60 HP` **Spirit Echo** that transfers `50%` of damage taken to its owner. Tethered enemies must choose between brawling inside her tentacle nest or fleeing past `8.5 m` and paying the **Vessel** slow-and-slam tax.
3. **Counter-Puncher Overwhelming Force:** Korsha punishes dives rather than initiating them. Every aggressive tool in her kit — her **Undertow Lunge (Space)** command, her **Abyssal Toll (Q)** defensive counter-command, and her **Tidebreaker Leap (F)** tentacle-ring ultimate — scales with how many enemies commit into her territory.

### Strengths & Weaknesses
- **Strengths:**
  - Elite anti-dive and 1v2/2v2 brawl dominance inside a prepped pillar nest.
  - Strong neutral objective control around the `60 HP` Center Orb and Mount Araz's inner `LowBlock` pillars.
  - Reliable mid-range poke and counter-bypassing pressure via **M2 (Tentacle Smash)** and Tentacle slams (`IsDirectHit = False`).
  - High mid-brawl grey-health recovery (`MaxRecoveryHealth` sustain) when landing slams on champions and Echoes.
- **Weaknesses:**
  - Near-zero hard CC (only a `0.35 s` interrupt micro-stun on her 100-energy ultimate; no long base stuns, incapacitates, or petrifies).
  - Heavy self-roots and telegraphed wind-ups on **M2** (`0.40 s`), **E** (`0.55 s`), and **F** (`0.55 s`) that expose her to ranged focus and skillshots.
  - Short mobility (`5.5 m` leap on `7.5 s` CD) and large `0.70 m` heavy-bruiser hitbox; vulnerable to ranged kiting and arena relocation away from her wall tentacles.
  - Feast-or-famine dependency on landing **E (Soul Dredge)** and maintaining active Tentacles.

### Counterplay
- **Sidestep or Block `E (Soul Dredge)`:** Missing her `0.55 s`-windup linear chain strips away her Spirit double-dip damage, Vessel pressure, and extra `F` tentacle spawn. Pillars, Counters (`Trance`/`DirectionalShield`), summons, and even the Center Orb can intercept it.
- **Walk Away from `F (Tidebreaker Leap)`:** Korsha has no hard lockdown after landing `F`. Using `Space` or simply disengaging out of her `4.2 m` ring for `5.5 s` neutralizes her 100-energy peak completely.
- **Clear `36 HP` Wall Tentacles & Drag Fights Off-Pillars:** Between commands, wall Tentacles sit idle and die in ~3 basic attacks (`0` energy granted on hit). Forcing skirmishes in open lanes cuts her DPS and healing drastically.
- **Perpendicular WASD Dodging:** Both `M2` (`1.6 m` width) and Tentacle slams (`1.4 m` width, `0.70 s` normal / `0.45 s` overdrive) use crisp, always-visible ground rectangles designed to reward sharp lateral sidesteps.
- **Bypass `Q` with AoEs & Punish Post-`MRH` Burst:** Ground AoEs/Throws bypass her `Q` Trance, and bursting her past the `40 HP` recovery gap permanently strips max HP that Tentacle healing cannot restore.

---

## 2. Base Champion Statistics

Korsha sits strictly within Battlerite's **Heavy Melee Bruiser** envelope (`Bakko`, `Rook`, `Thorn`):

| Stat | Value | Heavy Bruiser Benchmark (`Bakko` / `Rook` / `Thorn`) |
| --- | --- | --- |
| **Max Health** | **`260`** | `260` (`+20–40` over agile melees; `+50–70` over ranged/supports) |
| **Movement Speed** | **`4.00 m/s`** | `4.00 m/s` (Mount speed: `5.20 m/s`) |
| **Spell Collision Radius** | **`0.70 m`** | `0.70 m` |
| **Map Collision Radius** | **`0.70 m`** | `0.70 m` |
| **Max Energy** | **`100`** (4 bars × 25) | `100` (no passive regen) |
| **Passive Resource (`Tentacle Charge`)** | **`1` max banked charge** (`7.0 s` recharge) | Mirrors `ChargedAbility` (`8 s` Ruh Kaan/Ulric, `6 s` Blossom) |

---

## 3. Complete Ability Kit

> **Conventions:** All timings assume the 30 Hz simulation clock (`GCD = 0.20 s` unless noted). Energy is spent on release tick. **EX abilities** (`EX-M2`, `EX-Q`) cost `25` Energy, share cooldown with their base slot (`EXSharedCooldown = True`), and grant `0` Energy.

### Summary Table

| Slot | Name | Energy | CD (s) | Cast / Post (s) | Move | Primary Function | Engine Primitive |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **Passive** | Resonance of the Deep | `0` | `7.0` | Auto | — | Spawns wall/pillar Tentacles (`36 HP`, max `3`) | `KitScript` wall query + `Living` summon |
| **M1** | Bell Cleave | `+5` | `0` | `0.38 / 0.22` | `0.75` | 2-hit `11` dmg melee cone; `-0.4 s` M2 CD on hit | `Melee` (`AreaMelee`, `AbilityNext`) + `CooldownBooster` |
| **M2** | Tentacle Smash | `+7` | `5.0` | `0.40 / 0.25` (+`0.25` delay) | Stop | `7.2 m` line slam (`20` dmg, heals `6 + 2%` mHP) | `AreaObject` (thick line, `IsDirectHit = False`) |
| **EX-M2** | Crushing Undertow | **`-25`** | `5.0` *(shared)* | `0.30 / 0.20` (+`0.20` delay) | `0.50` | `7.2 m` line (`16` dmg, `10` heal, `2.2 m` pull, `1.2 s` GSlow) + commands 1 Tentacle | `AreaObject` + inward `Knockback` + `GradualSlow` |
| **Space** | Undertow Lunge | `+6` | `7.5` (`3.5` in F) | `0.10 / 0.20` | Stop | `1.5–5.5 m` i-frame leap (`14` dmg) + **commands all Tentacles in `8.0 m`** | `TravelBuff` (`IgnoreWalls\|Unhittable`) + landing `Melee` |
| **Q** | Abyssal Toll | `+6` *(proc)* | `8.0` | `0.10 / 0.10` | `0.75` | `1.0 s` Trance → `16` shield, `1.0 s` GSlow, `-4 s` Passive CD + **commands Tentacles** | `Trance` (`DirectHitCounter`) + `OnNegated` `KitScript` |
| **EX-Q** | Drowned Bastion | **`-25`** | `8.0` *(shared)* | `0.10 / 0.15` | `1.00` | `24` shield (`3 s`), `+35%` Haste (`1.5 s`), `10` AoE + KB + **commands all Tentacles** | Self `Buff` + `PBAoE` + `Knockback` |
| **E** | Soul Dredge | `+7` (+`8` kill) | `10.0` | `0.55 / 0.25` | Stop | `8.2 m` chain (`8` dmg) rips `60 HP` **Spirit Echo** (`4 s`, `50%` dmg transfer) → Vessel | `Projectile` + `Living` Echo + `SoulBind` link |
| **R** | Sunken Anchor | **`-25`** | `15.0` | `0.25 / 0.20` (+`0.45` flight) | `0.60` | `6.5 m` lob (`14` dmg, `1.2 s` Root, `1.2 m` KB) + spawns open-ground Tentacle (`45 HP`) | `Throw` + `Immobilize` + `Living` summon |
| **F** | Tidebreaker Leap | **`-100`** | `1.0` | `0.55 / 0.20` (+`0.35` leap) | Stop | Unstoppable `5 m` leap (`32` dmg, `0.35 s` Stun), spawns `2–5` Tentacles, `5.5 s` overdrive | `TravelBuff` + `PBAoE` + radial `Living` spawner + `Buff` |

---

### Detailed Slot Specifications

#### M1 — Bell Cleave (`Ability1`)
- **Behavior:** Alternating 2-hit heavy censer cleave (`AbilityNext` chain, `AbilityResetTime = 1.2 s`). Every hit on an enemy Champion or Spirit Echo shaves **`0.4 s`** off `Tentacle Smash` (M2) cooldown.
- **Cast Time / Post-Cast / GCD:** `0.38 s` CT / `0.22 s` Post (`0.60 s` full cycle → `18.3 DPS` raw) / `0.20 s` GCD.
- **CanMoveWhileCasting / Move Fraction:** `True` / **`0.75`** (`StopCloseToEnemies = True`, `StopDistance = 0.25 m`, `StopConeAngle = 45°`).
- **Cooldown:** `0 s`.
- **Range / Radius / Width:** Cone `radius = 2.1 m`, `angle = 95°`.
- **Damage / Heal:** `11` damage / `0` heal.
- **CC:** 1st swing: none. 2nd swing: `0.25 m / 0.10 s` micro-Knockback (weighty feedback; does not interrupt casts).
- **Energy Gain:** **`+5`** per swing if hitting ≥1 enemy Champion (capped at `+5` per swing even on multi-hit; `0` on Echo/summons/Orb).
- **Telegraph:** Wide two-handed bronze-bell swing arc with resonant metallic glint; cancelable during `0.38 s` wind-up.
- **What It Can Hit:** Enemy Champions, Spirit Echoes, `Living` summons, Center Orb. **`IsDirectHit = True`** (triggers Counters and Directional Shields).
- **Tentacle / Spirit Interactions:** Cleaves Champion + adjacent Spirit Echo simultaneously (`11` direct + `5.5` echoed); reduces M2 CD on Echo hit. Does **not** command wall Tentacles.
- **Engine Primitive:** `Melee` (id `71616007`, `AreaMelee = True`, cone geometry, 2-hit `AbilityNext` chain) + `CooldownBooster` targeting `Ability2`.

---

#### M2 — Tentacle Smash (`Ability2`) *(Illaoi Q)*
- **Behavior:** Korsha plants her feet, heaves her bell overhead, and calls down a transient abyssal tentacle slam in a straight line in front of her, dealing heavy area damage and healing her if it connects with an enemy Champion or Spirit Echo.
- **Cast Time / Post-Cast / GCD:** `0.40 s` cancelable Cast Time + `0.25 s` locked ground `AreaObject` impact delay (`0.65 s` total reaction window) / `0.25 s` Post / `0.20 s` GCD.
- **CanMoveWhileCasting / Move Fraction:** **`False`** (brakes to `0` during `0.40 s` wind-up).
- **Cooldown:** **`5.0 s`** (starts on release; reduced `-0.4 s` per M1 Champion/Echo hit).
- **Range / Radius / Width:** Rectangular thick-line `AreaObject` extending `0.0 m` to **`7.2 m`** in front of Korsha, **`1.6 m` width** (`capsule radius = 0.80 m`).
- **Damage / Heal:** **`20` damage**; heals Korsha **`6 + 2%` of missing HP** (`6–11 HP` across `260 → 1 HP`) once if hitting ≥1 enemy Champion or Spirit Echo.
- **CC:** None.
- **Energy Gain:** **`+7`** if hitting ≥1 enemy Champion (`0` on Echo/Orb/summons alone).
- **Telegraph:** `0.40 s` self-rooted bell-raise (cancelable via `C` for baiting) followed by a bright aim-locked `7.2 m × 1.6 m` teal ground rectangle for `0.25 s` before impact.
- **What It Can Hit:** Enemy Champions, Spirit Echoes, `Living` summons, Center Orb (`20` dmg orb-secure). **`IsDirectHit = False`** (bypasses `Trance` and `DirectionalShield`).
- **Tentacle / Spirit Interactions:** Uses the same champion-hit heal formula as wall Tentacles and cleanly double-dips Champion + Echo (`20` direct + `10` echoed = `30`). **Never** triggers or suffers from Wall-Tentacle diminishing returns (`SlamDRBuff`), and is **not** sped up by `F` (*High Tide*).
- **Engine Primitive:** `AreaObject` (id `274893508`, capsule/line geometry, `ImpactDelay = 0.25 s`, `IsDirectHit = False`) + `KitScript` missing-HP heal callback.

---

#### EX-M2 — Crushing Undertow (`Ability2 EX`, `-25 Energy`)
- **Behavior:** Empowered brine-whip line slam that lashes forward, damages and **drags struck enemies `2.2 m` back toward Korsha**, slows them, heals Korsha, and **commands the 1 nearest active Tentacle within `8.0 m`** to immediately Slam the closest struck Champion or Echo.
- **Cast Time / Post-Cast / GCD:** `0.30 s` CT + `0.20 s` ground impact delay (`0.50 s` total) / `0.20 s` Post / `0.20 s` GCD.
- **CanMoveWhileCasting / Move Fraction:** `True` / **`0.50`**.
- **Cooldown:** **`5.0 s`** (`EXSharedCooldown = True`, shares M2 cooldown).
- **Range / Radius / Width:** Line `AreaObject` **`7.2 m` length × `1.8 m` width** (`capsule radius = 0.90 m`).
- **Damage / Heal:** **`16` damage**; heals Korsha **`10` flat HP** once if hitting ≥1 enemy Champion or Spirit Echo.
- **CC:** Inward **Pull (`Knockback` `2.2 m` over `0.25 s`)** + **`1.2 s` `GradualSlow`**.
- **Energy Cost / Gain:** **`-25` Energy** / **`+0` gain**.
- **Telegraph:** Luminous teal-gold `7.2 m × 1.8 m` rectangle with inward wave chevrons (`0.20 s` locked after `0.30 s` cast).
- **What It Can Hit:** Enemy Champions, Spirit Echoes (deals `16` dmg → `8` echoed; immovable `Mass = 0` Echo is not displaced), summons, Center Orb. **`IsDirectHit = False`** (bypasses counters).
- **Tentacle / Spirit Interactions:** Commands the **1 nearest active Tentacle** within `8.0 m` of the closest struck Champion or Spirit Echo to Slam that target (normal `0.70 s` wind-up, or `0.45 s` during `F`).
- **Engine Primitive:** `AreaObject` (capsule/line) + inward `Knockback` (id `39`) + `GradualSlow` (id `2046833332`) + `KitScript` single-Tentacle command.

---

#### Space — Undertow Lunge (`Ability3`) *(Illaoi W — Harsh Lesson)*
- **Behavior:** Unified directional leap-and-slam (replacing LoL's divergent melee/dash W). Korsha vaults toward the cursor, clearing `LowBlock` pillars while untargetable, and slams her bell down on landing. If the landing slam strikes an enemy Champion or Spirit Echo, she **commands ALL active Tentacles within `8.0 m` of the struck target(s)** to immediately Slam at them.
- **Cast Time / Post-Cast / GCD:** `0.10 s` CT / `0.20 s` Post / `0.20 s` GCD (`IgnorePostCasting = True`).
- **CanMoveWhileCasting / Move Fraction:** `False` during `0.10 s` launch; airborne leap duration scales `0.25 s–0.42 s` (`UseDistanceFraction = True`).
- **Cooldown:** **`7.5 s`** (reset on `F` landing and halved to **`3.5 s`** during `F` *High Tide*).
- **Range / Radius / Width:** `TravelBuff` `MinRange = 1.5 m`, **`MaxRange = 5.5 m`**; landing AoE **`radius = 1.9 m`**.
- **Damage / Heal:** **`14` damage** (**`18` damage** against Spirit Echoes or **Vessel**-marked enemies); `0` direct heal (sustain comes from commanded Tentacles).
- **CC:** `0.4 m / 0.15 s` micro-Knockback on landing (non-interrupting).
- **Energy Gain:** **`+6`** if hitting ≥1 enemy Champion (`0` on Echo/Orb/summons).
- **Telegraph:** Airborne vault arc with a `1.9 m` landing ring; on connection, bright teal resonance lines snap outward from the impact to every commanded Tentacle within `8.0 m`.
- **What It Can Hit:** Enemy Champions, Spirit Echoes, `Living` summons, Center Orb (`14` dmg). Landing strike is **`IsDirectHit = True`** (triggers Counters/Directional Shields; if negated by a Counter, **does not** command Tentacles — clean, consistent counterplay).
- **Tentacle / Spirit Interactions:** **Primary Tentacle command ability.** Commands all active Tentacles within `8.0 m` of the struck Champion or Spirit Echo (if hitting both, Tentacles aim at the struck Champion, often clipping the nearby stationary Echo as well). Does **not** command Tentacles when hitting only the Center Orb or non-Echo summons.
- **Engine Primitive:** `TravelBuff` (id `282682464`, `TravelOptions = IgnoreWalls | Unhittable`, `UseDistanceFraction = True`) + landing `Melee` AoE (`AreaMelee = True`, `360°`, `r = 1.9 m`, `IsDirectHit = True`) + `KitScript` multi-Tentacle command dispatcher.

---

#### Q — Abyssal Toll (`Ability4`) *(Counter-Puncher Trance)*
- **Behavior:** Korsha braces her diving-bell censer across her torso for **`1.0 s`**, entering a `360°` defensive `Trance`. Negating a direct attack tolls the bell:
  1. Negates the triggering hit and ends the Trance.
  2. Grants Korsha a **`16` HP absorb shield for `2.5 s`**.
  3. Emits a `2.8 m` shockwave applying **`1.0 s` `GradualSlow`** to nearby enemies.
  4. **Commands all active Tentacles within `8.5 m` of Korsha** to immediately Slam toward the triggering attacker (or nearest enemy Champion/Echo within range if the attacker is outside `8.5 m`).
  5. Reduces **Passive Tentacle Spawn cooldown by `4.0 s`** (immediately sprouting a wall/pillar Tentacle if this completes the timer and a valid surface is in range).
- **Cast Time / Post-Cast / GCD:** `0.10 s` CT / `0.10 s` Post / `0.20 s` GCD (`IgnoreGlobalCooldown = True`, `IgnorePostCasting = True`).
- **CanMoveWhileCasting / Move Fraction:** `True` / **`0.75`** (`-25%` move speed while Trance holds).
- **Cooldown:** **`8.0 s`**.
- **Range / Radius / Width:** `360°` Trance (`1.0 s`); shockwave `radius = 2.8 m`; Tentacle command radius `8.5 m`.
- **Damage / Heal:** `0` direct damage; **`16` HP shield** (`2.5 s`) on trigger.
- **CC:** **`1.0 s` `GradualSlow`** (`r = 2.8 m`) on trigger.
- **Energy Gain:** **`+6`** on trigger (`0` if unproc'd).
- **Telegraph:** Braced bell silhouette ringed with glowing salt-runes for `1.0 s`; deep resonant gong on trigger.
- **What It Interacts With:** Negates `IsDirectHit = True` attacks (projectiles, melee, dashes). **Bypassed by** `Throw`, `AreaObject`, `PBAoE`, and `Beam`.
- **Tentacle / Spirit Interactions:** Turns incoming enemy aggression into an immediate multi-Tentacle counter-slam and accelerates nest setup by `4.0 s`.
- **Engine Primitive:** `Trance` (`DirectHitCounter`, `1.0 s`, `-25%` move speed) + `OnNegated` `KitScript` applying `Shield`, `PBAoE` `GradualSlow`, Passive CD reduction, and Tentacle command.

---

#### EX-Q — Drowned Bastion (`Ability4 EX`, `-25 Energy`)
- **Behavior:** Proactive bell-strike for situations where enemies refuse to trigger Q or rely on counter-bypassing AoEs. Immediately grants Korsha a **`24` HP shield (`3.0 s`)** and **`+35%` Haste (`1.5 s`)**, blasts nearby enemies in a `3.2 m` ring for **`10` damage** + **`1.5 m` knockback**, and **commands all active Tentacles within `9.0 m` of Korsha** to immediately Slam the nearest enemy Champion or Spirit Echo within each Tentacle's `8.0 m` reach (prioritizing Echo on ties).
- **Cast Time / Post-Cast / GCD:** `0.10 s` CT / `0.15 s` Post / `0.20 s` GCD (`IgnorePostCasting = True`).
- **CanMoveWhileCasting / Move Fraction:** `True` / **`1.00`** (full movement speed).
- **Cooldown:** **`8.0 s`** (`EXSharedCooldown = True`, shares Q cooldown).
- **Range / Radius / Width:** `PBAoE` **`radius = 3.2 m`**; Tentacle command radius **`9.0 m`**.
- **Damage / Heal:** **`10` damage**; **`24` HP absorb shield** (`3.0 s`).
- **CC:** **`1.5 m` radial Knockback (`0.20 s`)** within `3.2 m`.
- **Energy Cost / Gain:** **`-25` Energy** / **`+0` gain**.
- **Telegraph:** Instant bronze ring-wave (`r = 3.2 m`) + glowing command tethers pulsing to nearby Tentacles.
- **What It Can Hit:** Enemy Champions, Spirit Echoes, summons, Center Orb. **`IsDirectHit = False`** (`PBAoE` bypasses counters).
- **Tentacle / Spirit Interactions:** Guaranteed on-demand AoE Tentacle command without needing to land `Space` or bait a `Q` proc.
- **Engine Primitive:** Self `Buff` (`Shield 24 / 3.0 s` + `Haste +35% / 1.5 s`) + `PBAoE` (id `1903675547`, `r = 3.2 m`) + `Knockback` (`1.5 m`) + `KitScript` Tentacle command.

---

#### E — Soul Dredge (`Ability5`) *(Illaoi E — Test of Spirit)*
- **Behavior:** Korsha cracks her heavy bronze bell-chain forward in a straight line. On hitting an enemy **Champion**, it deals `8` damage and rips out a stationary **Spirit Echo** `1.8 m` directly in front of Korsha (clamped to valid navmesh via `GetValidPositionAlongLine`) for **`4.0 s`**, visibly tethered to the victim:
  - **Spirit Echo (`Living` summon):** **`min(60, targetCurrentHP)` HP**, `Mass = 0` (immovable), `Radius = 0.65 m`, targetable by Korsha and her teammates (`0` energy on hit), immune to healing/shields/stasis/CC.
  - **Damage Echo (`SoulBind` link):** **`50%`** of all damage dealt to the Echo (capped by the Echo's remaining HP, i.e., **at most `30` echoed damage** from a full `60 HP` Echo) is transferred to the tethered Champion on the next tick. Echoed damage obeys shields and `MaxRecoveryHealth`, does not trigger counters, and does not recursively re-echo.
  - **Autonomous Echo Slams:** At `t = 0.40 s` and `t = 2.60 s` while the Echo lives, the closest idle active Tentacle within `8.0 m` autonomously Slams the Echo.
  - **Tether Break & Vessel (*Sunken Mark*):** If the **Spirit Echo is killed** (awarding Korsha **`+8` bonus energy**) OR the victim moves farther than **`8.5 m`** from the Echo, the tether snaps, applying **`1.5 s` `GradualSlow`** and marking the victim as a **Vessel (*Sunken Mark*) for `3.5 s`** (cleared early if Korsha or the Vessel dies):
    - *Vessel Spawn:* If the Vessel is within `5.5 m` of a valid pillar/wall (and `≥ 3.5 m` from existing wall Tentacles), they immediately sprout **1 Wall Tentacle** (capped at **`1` spawn per Vessel Mark**).
    - *Vessel Auto-Slams:* At `t = 0.80 s` and `t = 2.60 s` of the Mark, the closest idle active Tentacle within `8.0 m` autonomously Slams the Vessel (`1–2` clean threat beats).
    - *Clean Expiry:* If the `4.0 s` Echo timer expires while the victim stayed within `8.5 m`, the tether dissolves peacefully — **no slow, no Vessel Mark**.
- **Cast Time / Post-Cast / GCD:** **`0.55 s` CT** (cancelable!) / `0.25 s` Post / `0.20 s` GCD. (Echo emerges over `0.20 s` after impact — no LoL `0.75 s` full self-root!)
- **CanMoveWhileCasting / Move Fraction:** **`False`** (stops via friction during `0.55 s` wind-up).
- **Cooldown:** **`10.0 s`** (starts on release; cannot be recast while Korsha's Echo is active).
- **Range / Radius / Width:** Linear `Projectile` **`range = 8.2 m`**, **`radius = 0.28 m`** (`width = 0.56 m`), **`speed = 21 m/s`** (`0.39 s` max flight). Tether break radius **`8.5 m`** around Echo.
- **Damage / Heal:** **`8`** direct tendril damage; up to **`30`** echoed damage (`50%` of `60 HP`).
- **CC:** None on impact; **`1.5 s` `GradualSlow`** only on Echo death or tether break.
- **Energy Gain:** **`+7`** on initial Champion hit + **`+8`** bonus energy if the Echo is killed (`0` from hitting the Echo itself).
- **Telegraph:** Heavy chain-coil audio/visual wind-up (`0.55 s`), bright linear tether bolt, continuous glowing chain connecting Echo to victim (reveals victim's position while tethered), and a crisp **`8.5 m` ground ring** visible to the tethered enemy showing the exact break line.
- **What It Can Hit:** Stops on first enemy `Living` entity (Champion, summon, or Center Orb) or `LowBlock`/`HighBlock` terrain. Deals `8` dmg to Orb/summons without extracting an Echo (preserving bodyblock counterplay!). **`IsDirectHit = True`** (blocked/reflected by Counters and Directional Shields; if reflected back onto Korsha, deals `8` dmg without extracting Korsha's own Echo).
- **Tentacle / Spirit Interactions:** Echo counts as a Champion for Tentacle healing, M2/EX-M2 healing, `Space` command triggering, and `F` (*Tidebreaker Leap*) bonus Tentacle count (`+1` Tentacle when `F` hits both Champion and Echo).
- **Engine Primitive:** `Projectile` (id `25`, `DestroyOnMapCollision = True`, `IsReflectable = True`) + `Living` Echo (`60 HP`, `Mass = 0`, `4.0 s`) + `SoulBind`-style `OnDamaged` vitals-share `KitScript` + `LinkEffectEventSpell` tether + `VesselMarkBuff` (`3.5 s`, `KitTicks.Due`) + `GradualSlow`.

---

#### R — Sunken Anchor (`Ability6`, `-25 Energy`)
- **Behavior:** Solves open-ground engagements and Sudden Death (`8 m → 5 m` rings where perimeter walls and pillars fall into death fog). Korsha lobs a heavy bronze anchor-reliquary over `LowBlock` pillars. On landing, it bursts for **`14` damage**, knocks enemies back `1.2 m`, **Immobilizes (Roots) them for `1.2 s`**, and **plants a freestanding Sunken Tentacle (`45 HP`, `8.0 s` duration, `0.40 s` fast emerge)** directly on open ground — requiring **no wall or pillar**.
- **Cast Time / Post-Cast / GCD:** `0.25 s` CT + `0.45 s` `Throw` flight (`0.70 s` total) / `0.20 s` Post / `0.20 s` GCD.
- **CanMoveWhileCasting / Move Fraction:** `True` / **`0.60`**.
- **Cooldown:** **`15.0 s`**.
- **Range / Radius / Width:** `Throw` `MinRange = 1.0 m`, **`MaxRange = 6.5 m`**, landing AoE **`radius = 2.1 m`**.
- **Damage / Heal:** **`14` damage** / `0` direct heal.
- **CC:** **`1.2 s` `Immobilize` (Root)** (targets can still cast/Space/shield) + `1.2 m / 0.20 s` radial Knockback.
- **Energy Cost / Gain:** **`-25` Energy** / **`+0` gain**.
- **Telegraph:** Lobbed anchor arc + `2.1 m` teal ground impact ring (`0.45 s` flight).
- **What It Can Hit:** Enemy Champions, Spirit Echoes, summons, Center Orb. **`IsDirectHit = False`** (`Throw` flies over `LowBlock` pillars and bypasses Counters/Directional Shields).
- **Tentacle / Spirit Interactions:** Spawns 1 freestanding `Living` Tentacle (`45 HP`, `8.0 s`; max `1` active Anchor Tentacle, separate from the `3` wall-Tentacle cap, ignores wall and spacing rules). Does not slam immediately on spawn, but responds to all command triggers (`Space`, `Q`, `EX-Q`, `EX-M2`) and `E` Echo/Vessel auto-slams.
- **Engine Primitive:** `Throw` (id `497338452`) + `Immobilize` (id `1652247682`) + `Knockback` (id `39`) + `Living` summon (`Pestilus Queen` / `Blossom Tree` spawn pattern).

---

#### F — Tidebreaker Leap (`Ability7`, `-100 Energy`) *(Illaoi R — Leap of Faith)*
- **Behavior:** Korsha channels briefly, vaults high into the air (**unstoppable & untargetable**, crossing `LowBlock` pillars), and crashes her diving-bell censer into the arena floor in a **`3.4 m` radius** shockwave, dealing **`32` damage**, briefly interrupting enemies (`0.35 s` Stun + `0.8 m` KB), and awakening an enraged **Tentacle Nest**:
  - **Arena Floor Tentacle Spawning:** Spawns **`2` base Overdriven Tentacles** PLUS **`+1` per enemy Champion or Spirit Echo hit** (up to **`5` total**), spaced evenly on a **`4.2 m` ring** around Korsha's landing facing (`0°`, `180°`, `90°`, `270°`, `45°` / equal angular spacing; clamped to intervening `LowBlock`/`HighBlock` walls; ignores wall requirements and spacing rules; `0.35 s` emerge).
  - ***High Tide* Overdrive (`5.5 s` duration):**
    1. Immediately **resets `Undertow Lunge` (Space) cooldown** and **reduces `Space` cooldown by `50%` (`7.5 s → 3.5 s`)** for the duration (allowing up to 2–3 rapid command leaps).
    2. All of Korsha's active Tentacles (wall, Anchor, and ult-spawned) become **Untargetable (`IsUnHitable`)** for `5.5 s`.
    3. All Tentacles slam **`35%` faster (`0.70 s → 0.45 s` wind-up, followed by `0.45 s` post-slam lockout)** — with **always-visible high-contrast crimson-gold ground telegraphs** (never hidden in Battlerite!).
    4. `Tentacle Smash` (M2) is **not** sped up by *High Tide*.
    5. Ult-spawned Tentacles despawn when *High Tide* expires (finishing any slam already in progress).
- **Cast Time / Post-Cast / GCD:** **`0.55 s` CT** (cancelable!) + `0.35 s` leap travel (`0.90 s` total to impact) / `0.20 s` Post / `0.20 s` GCD.
- **CanMoveWhileCasting / Move Fraction:** **`False`** during `0.55 s` wind-up; travels `0.0–5.0 m` during `0.35 s` leap.
- **Cooldown:** **`1.0 s`** (100-energy gated).
- **Range / Radius / Width:** `TravelBuff` **`0.0–5.0 m`** (`IgnoreWalls | Unhittable | IgnoreInterrupts`); impact **`radius = 3.4 m`**; Tentacle ring **`radius = 4.2 m`**.
- **Damage / Heal:** **`32` impact damage** (plus overdrive Tentacle slams & heals via `Space` / `Q` / `E`).
- **CC:** **`0.35 s` Stun** (interrupt only) + `0.8 m / 0.15 s` radial Knockback. Zero prolonged lockdown — opponents always retain agency to disengage!
- **Energy Cost / Gain:** **`-100` Energy** / **`+0` gain** (Tentacle slams also grant `0` Energy while *High Tide* is active).
- **Telegraph:** Dramatic bronze-bell leap silhouette + pulsing `3.4 m` impact circle during the `0.35 s` airborne arc; all Overdriven Tentacles retain full `0.45 s` ground rectangles.
- **What It Can Hit:** Enemy Champions, Spirit Echoes, summons, Center Orb. **`IsDirectHit = False`** (landing AoE bypasses Counters and Directional Shields).
- **Tentacle / Spirit Interactions:** Hitting an enemy Champion **and** their `E` Spirit Echo counts as **2 targets** (`2 base + 2 = 4` Tentacles even in a 1v1!), preserving the iconic **`E → F → Space → Space`** climax combo.
- **Engine Primitive:** `TravelBuff` (`IgnoreWalls | Unhittable | IgnoreInterrupts`, `0.35 s`) + `PBAoE` impact (`r = 3.4 m`, `Stun 0.35 s`) + radial `Living` Tentacle spawner + `HighTideBuff` (`5.5 s`, resets/reduces `Ability3` CD and flips Tentacle overdrive state via `KitScript`).

---

## 4. Tentacle System Specification

| Property | Wall / Vessel Tentacle | Anchor Tentacle (`R`) | Overdriven Tentacle (`F`) |
| --- | --- | --- | --- |
| **Max Simultaneous Count** | **`3`** (4th replaces oldest) | **`1`** (independent cap) | **`2–5`** (`2 + hits`, independent cap) |
| **Lifetime** | **`20.0 s`** | **`8.0 s`** | **`5.5 s`** (*High Tide* duration) |
| **Emerge Time (Untargetable)** | **`0.80 s`** | **`0.40 s`** | **`0.35 s`** |
| **Health (`Living` entity)** | **`36 HP`** | **`45 HP`** | **Untargetable (`IsUnHitable`)** |
| **Collision / Physics** | `Mass = 0`, `Phys r = 0.50 m`, `Spell r = 0.55 m`, CC-immune | Same | `IsUnHitable` (no body block while untargetable) |
| **Slam Reach / Shape** | **`6.5 m` length × `1.4 m` width** (`capsule r = 0.70 m`) | Same | Same |
| **Command Acquisition Range** | **`8.0 m`** (Tentacle center to target center) | Same | Same |
| **Slam Wind-Up / Lockout** | **`0.70 s`** wind-up + `0.30 s` lockout (`1.00 s` cadence) | Same (`0.45 s` in F) | **`0.45 s`** wind-up + `0.45 s` lockout (`0.90 s` cadence) |
| **Base Slam Damage** | **`18`** (`AreaObject`, `IsDirectHit = False`) | **`18`** | **`18`** |
| **Champion / Echo Hit Heal** | **`6 + 2%` missing HP** (`6–11 HP`, respects `MRH`) | Same | Same |
| **Energy Gain on Hit** | **`+3`** (once per slam hitting ≥1 Champion; `0` in F) | Same | **`0`** (during F overdrive) |

### 4.1 Spawn Rules & Mount Araz Geometry Fit
- **Passive (*Resonance of the Deep*):** Recharges `1` banked Tentacle charge every **`7.0 s`** (starts ready at round start; pauses while mounted so charges aren't wasted on spawn alcove gates). Automatically triggers when Korsha is within **`6.5 m`** of any `LowBlock` pillar or perimeter arena wall whose nearest surface point is **`≥ 4.5 m`** from all existing wall Tentacles and inside the current Sudden Death safe zone. Spawns anchored `0.45 m` off the wall face along the inward surface normal.
  - *Mount Araz Calibration:* Mount Araz's 4 inner `LowBlock` pillars sit `~4.8 m` from `(0, 0)` with faces `3.7–4.6 m` wide. A `4.5 m` separation allows **1 Tentacle per pillar** (up to 2 flanking the `10 m` Center Orb bowl), and each `6.5 m` slam reaches **cleanly past the Center Orb**.
- **Vessel Spawn (*Sunken Mark*):** While Marked (`3.5 s`), if the enemy is within **`5.5 m`** of a valid wall/pillar and **`≥ 3.5 m`** from existing wall Tentacles, immediately sprouts **`1` Wall Tentacle** (hard limit of `1` spawn per Vessel Mark; does not consume Passive charge).
- **Open-Ground Spawns (`R` & `F`):** Both `Sunken Anchor` (R) and `Tidebreaker Leap` (F) bypass wall and separation checks so Korsha remains fully functional in open mid-lanes and late **Sudden Death (`8 m → 5 m → 0 m`)** rings.

### 4.2 Killability, Lifecycle & Death Leniency
- **Skillshot-Friendly Durability:** At **`36 HP`** (matching Battlerite's `30–40 HP` summon tier: `Pestilus Queen = 30 HP`, `Blossom Tree = 30 HP`, `Alysia Launcher = 40 HP`), a Tentacle survives incidental `8–12` splash damage but falls to 3 basic attacks (`~1.5–2.0 s`) when Korsha cannot contest. Hits/kills on Tentacles award **`0` Energy** (standard Battlerite `Living` summon rule).
- **Death Leniency:** If a Tentacle is killed (or Korsha dies, or its duration expires) while already in its `0.70 s` / `0.45 s` slam wind-up, it **completes that slam** and then despawns (canceling any queued follow-up).

### 4.3 Triggers, Targeting Priority & Command Queue
- **No Idle Attacks:** Tentacles never attack passively. They slam **only** when triggered by:
  1. **`Space` (Undertow Lunge):** Commands all active Tentacles within `8.0 m` of the struck Champion or Echo.
  2. **`Q` (Abyssal Toll proc):** Commands all active Tentacles within `8.5 m` of Korsha toward the attacker.
  3. **`EX-Q` (Drowned Bastion):** Commands all active Tentacles within `9.0 m` of Korsha toward the nearest Champion/Echo within each Tentacle's `8.0 m` range.
  4. **`EX-M2` (Crushing Undertow):** Commands the **1 nearest** active Tentacle within `8.0 m` of the closest struck Champion/Echo.
  5. **`E` (Echo / Vessel auto-commands):** Closest idle Tentacle within `8.0 m` slams Echo (`t = 0.40 s, 2.60 s`) and Vessel (`t = 0.80 s, 2.60 s`).
- **Targeting Priority:**
  - Directed commands (`Space`, `Q`, `EX-M2`) target the specific struck/triggering unit (if `Space` hits both Champion and Echo, Tentacles aim at the **Champion**).
  - Autonomous `E` slams strictly prioritize **Spirit Echo** over **Vessel** within `8.0 m`.
  - `EX-Q` aims at the nearest valid target within `8.0 m`, breaking ties in favor of **Spirit Echo**.
- **1-Slot FIFO Queue:** A Tentacle currently winding up or in post-slam lockout can buffer up to **`1` queued command** (FIFO). If the queued target leaves `8.0 m` before the queued slam begins (or dies >`0.3 s` earlier), the queued slam cancels cleanly.

### 4.4 Non-Self-Sabotaging Diminishing Returns & Healing
- **Fixed `0.80 s` DR Window (`SlamDRBuff`):** When a victim (tracked independently on each Champion and Spirit Echo) is hit by a Tentacle slam, a **fixed, non-refreshing `0.80 s` window** starts:
  - **1st slam in window:** `100%` damage (**`18`**)
  - **2nd slam in window:** `50%` damage (**`9`**)
  - **3rd+ slam in window:** `25%` damage (**`5`**)
  - Because the timer **never refreshes** on subsequent hits, a `25%` slam can never extend the window to sabotage a fresh `100%` slam (fixing LoL's `0.66 s` DR bug).
  - **`M2` (*Tentacle Smash*)** neither starts nor is reduced by `SlamDRBuff`.
- **Per-Tentacle Healing:** Hitting 3 targets with 1 Tentacle heals **once** (`6 + 2%` missing HP). Hitting 1 target with 2–3 distinct Tentacles simultaneously heals **once per Tentacle** sequentially against updated missing HP, naturally bounded by Battlerite's `40 HP` `MaxRecoveryHealth` ceiling.

---

## 5. Battlerites (16 Total — 5 Default Picks Marked)

Slot budget matches Battlerite's 28-champion norm (`2 M1`, `3 M2`, `3 Space`, `3 Q`, `3 E`, `1 R`, `1 F`; loadout of 5 active from Round 1).

| # | Slot | Battlerite Name | Category | Default | Exact Effect & Numbers |
| --- | --- | --- | --- | --- | --- |
| 1 | **M1** | **Resonant Bronze** | Utility | **`[DEFAULT]`** | `Bell Cleave` reduces `Tentacle Smash` (M2) cooldown by an additional **`0.35 s`** (`0.75 s` total) and reduces Passive Tentacle spawn cooldown by **`0.8 s`** per Champion or Echo hit. |
| 2 | **M1** | **Salt-Forged Heft** | Offense / Control | — | The 2nd swing of `Bell Cleave` deals **`+3` bonus damage** (`14`), gains **`+0.3 m` range** (`2.4 m`), and applies **`25%` Slow for `0.6 s`**. |
| 3 | **M2** | **Riptide Reach** | Offense | **`[DEFAULT]`** | `Tentacle Smash` and `Crushing Undertow` gain **`+15%` length** (`7.2 → 8.3 m`) and **`+0.25 m` width** (`1.6 → 1.85 m`), and deal **`+4` bonus damage** (`24` / `20`) to Spirit Echoes or targets beyond `4.0 m`. |
| 4 | **M2** | **Siphon Brine** | Defense | — | `Tentacle Smash` heals for an additional **`+4` flat HP** (`10 + 2%` missing HP) on Champion/Echo hit and applies **`15%` Weaken for `2.0 s`** to struck enemies. |
| 5 | **M2** | **Awaken the Stone** | Utility | — | When the outer `2.0 m` tip of `Tentacle Smash` strikes a `LowBlock` pillar or perimeter wall, spawns a **Wall Tentacle** at that point (respects `3` wall cap & `3.5 m` separation; `10 s` internal CD). |
| 6 | **Space** | **Abyssal Momentum** | Mobility | **`[DEFAULT]`** | `Undertow Lunge` gains **`+1.0 m` max range** (`5.5 → 6.5 m`) and refunds **`1.5 s` cooldown** (`7.5 → 6.0 s`) whenever ≥1 commanded Tentacle hits an enemy Champion or Echo. |
| 7 | **Space** | **Crashing Surf** | Control | — | `Undertow Lunge` deals **`+4` landing damage** (`18`, or `22` vs Echo/Vessel) and inflicts **`35%` Slow for `1.0 s`** in its `1.9 m` landing area. |
| 8 | **Space** | **Tidal Guard** | Defense | — | `Undertow Lunge` grants a **`12` HP shield for `2.0 s`** upon landing, increased to **`18` HP** if Korsha leaps over a `LowBlock` pillar or strikes a Vessel. |
| 9 | **Q** | **Iron Clapper** | Defense | **`[DEFAULT]`** | Triggering `Abyssal Toll` increases its shield by **`+8` HP** (`16 → 24`) and grants **`+30%` Haste for `1.5 s`**. `Drowned Bastion` (EX-Q) also gains **`+6` shield** (`24 → 30`). |
| 10 | **Q** | **Aftershock Chime** | Control / Recast | — | Triggering `Abyssal Toll` opens a **`2.5 s` Recast** (*Bell Bash*, `0.25 s` CT, cone `r = 2.4 m`, `110°`): deals **`12` damage**, knocks enemies back **`2.5 m`**, and **Stuns for `0.6 s`** on wall/pillar collision. |
| 11 | **Q** | **Deep Echoing** | Utility / Offense | — | `Abyssal Toll` and `Drowned Bastion` expand Tentacle command radius by **`+2.5 m`** (`11.0 m` / `11.5 m`) and empower Q/EX-Q commanded Tentacles with **`+4` bonus damage** (`22` base before DR). |
| 12 | **E** | **Heavy Chains** | Offense / Control | **`[DEFAULT]`** | `Soul Dredge` gains **`+15%` projectile speed** (`21 → 24.2 m/s`), **`-1.5 s` cooldown** (`10.0 → 8.5 s`), and increases Echo damage transmission from **`50%` to `60%`** (`36` max echoed damage). |
| 13 | **E** | **Grasp of the Trench** | Control | — | Tightens Spirit Echo tether break radius from **`8.5 m` to `7.0 m`** and extends Vessel `GradualSlow` duration by **`+0.5 s`** (`1.5 → 2.0 s`). |
| 14 | **E** | **Soul Feast** | Defense / Support | — | Killing a Spirit Echo heals Korsha for **`12` HP** and reduces `Abyssal Toll` (Q) cooldown by **`3.0 s`**. |
| 15 | **R** | **Mooring Spire** | Defense / Utility | — | `Sunken Anchor`'s freestanding Tentacle gains **`+15` HP** (`45 → 60 HP`), lasts **`+2.5 s` longer** (`8.0 → 10.5 s`), and immediately performs **1 autonomous Slam** toward the nearest enemy `0.30 s` after emerging. |
| 16 | **F** | **Maelstrom Call** | Offense / Control | — | `Tidebreaker Leap` impact radius increases by **`+0.6 m`** (`3.4 → 4.0 m`), pulls enemies within `4.5 m` inward **`1.5 m`** just prior to impact, and extends *High Tide* duration by **`+1.0 s`** (`5.5 → 6.5 s`). |

- **Default 5-Rite Loadout (`Resonant Bronze`, `Riptide Reach`, `Abyssal Momentum`, `Iron Clapper`, `Heavy Chains`):** Balanced 1-per-core-slot build (`M1/M2/Space/Q/E`) emphasizing crisp E skillshots, reliable mid-range poke, sticky command loops, and dependable bruiser mitigation.

---

## 6. Balance Sanity Check

### 6.1 Damage-per-Rotation vs. Existing Melee Bruisers (`~2.5–3.0 s` Standard Combo, No Ultimate)

| Champion | Typical Non-Ult Rotation | Guaranteed / Fast Dmg | Full Unmitigated Rotation | Peak Ultimate Ceiling (`100 E`) |
| --- | --- | --- | --- | --- |
| **Bakko** | `Space (22)` → `M1 (9)` → `E wall (12)` → `M1 (9)` → `M2 3-chg (28)` | `43` | `80` | `63` burst (`35 + 28`) |
| **Rook** | `Space (14)` → `M2 (18, +20% AB)` → `M1 (12)` → `M1 (12)` → `E (19)` | `44` | `75` | `90` (`24 + 30 + 36` over `3.6 s`) |
| **Raigon** | `Space (20)` → `M1 (10)` → `M1 (10)` → `M2 3-chg (20)` → `E (10)` | `40` | `70` | `~85` (`20` + slashes over `3.0 s`) |
| **Ruh Kaan** | `E (12)` → `Chg M1 (18)` → `M1 (10)` → `Space (12)` → `M2 (30)` | `40` | `82` | `~80–100` (`20/hit` over `5.0 s`) |
| **Freya** | `E (10)` → `M1×3 (40 vs Static)` → `M2 (12)` | `40` | `62` (+shields) | `60` burst (`45 + 15` vs Static) |
| **Korsha (Open Ground, 0 Tentacles)** | `Space (14)` → `M1×2 (22)` → `M2 (20)` | **`36`** | **`56`** | `~77` (`32` + 2 base Tentacles × 1–2 leaps) |
| **Korsha (1-Tentacle Nest, No Echo)** | `Space (14)` → `M1×2 (22)` → `1 Slam (18)` → `M2 (20)` | **`36`** | **`74`** | `~95` (`32` + 3 Tentacles w/ DR) |
| **Korsha (2-Tentacle + `E` Killbox)** | `E (8)` → `Space (14)` → `M1 (11)` → `2 Slams (18+9)` + `Echo Kill (30)` | **`41`** *(if dodged)* | **`90`** *(if facetanked)* | **`~105–120`** *(if enemies refuse to leave `5.5 s` nest)* |

- **Takeaway:** Outside her nest, Korsha hits **below** Bakko/Rook/Ruh Kaan (`36–56`). Inside a prepped 1-Tentacle zone, she matches them (`74`). Only when an opponent fails to dodge `E`, refuses to break tether, **and** stands in overlapping `0.70 s` slams does she climb to `90` — rewarding spatial preparation without giving her unfair mobile burst.
- **Center Orb (`60 HP`) Check:** `M2 (20)` + `Space (14)` + `M1 (11)` = `45` burst (`31` from `M2 + M1`), cleanly competitive with Bakko (`28–37`) and Rook (`34`) without letting `Space` command Tentacles to one-shot the Orb.

### 6.2 CC Budget Audit
- **Base-Kit Hard CC:** **`0.35 s` Stun on `F` (`100` Energy)** only (interrupt micro-stun). Zero base Stuns, Incapacitates, Silences, or Petrifies. *(Optional `0.6 s` conditional wall-stun via Q rite `Aftershock Chime`.)*
- **Soft CC:** `1.2 s` Root on `R` (`-25 E`, `15 s` CD); `1.0 s` `GradualSlow` on `Q` trigger; `1.5 s` `GradualSlow` on `E` Vessel trigger; `2.2 m` pull + `1.2 s` `GradualSlow` on `EX-M2` (`-25 E`).
- **Comparison:** Strictly below the melee bruiser hard-CC average (`Rook` has `0.4 s` Space stun + `0.4 s` M2 stun + `2.2 s` R wall-incap; `Bakko` has `1.5 s` Q stun + `0.45 s` E wall-stun + `2.2 s` EX-Space incap; `Thorn` has `2.2 s` E Entangle + `0.25 s` Space stun + `0.65 s` F stun). This guarantees opponents always retain movement/escape agency against her Tentacles and Ultimate.

### 6.3 Sustain vs. the `40 HP` `MaxRecoveryHealth` Cap
- **Healing Cadence:** Each Tentacle or `M2` hitting ≥1 Champion/Echo heals **`6 + 2%` missing HP** (`6–11 HP`, averaging `~8 HP` mid-brawl). In a typical `6 s` skirmish (1 `M2` + 2 connecting Tentacles), Korsha recovers **`~20–26 HP`** plus **`16–24` shield** from `Q`/`EX-Q` — directly in line with `Ruh Kaan` (`12` Chg M1 + `12` E = `24 HP`), `Raigon` (`7–13` M2 + EX-M1 `12–14`), and `Thorn` (`6` M1 + `16` E + `50` R shield).
- **MRH Check:** Because ability heals cannot surpass `MaxRecoveryHealth`, Korsha cannot camp behind a pillar and heal to full off Echoes; taking a `55 HP` burst while `Q` is down permanently burns `15` max HP, forcing her to contest Mount Araz's Center Orb and Health Shards.

### 6.4 Format Notes (`1v1` / `2v2` / `3v3` & Sudden Death)
- **`1v1`:** `F`'s **`2` base Tentacles** (`3` on hit, `4` with Echo) prevents 1v1 ults from feeling weak; `7.0 s` Passive + ready round-start charge establishes pillar control immediately; `EX-M2` pull + `M2` `7.2 m` reach prevent hopeless ranged kiting.
- **`2v2` (Sweet Spot):** Teammate follow-up can cleanly finish the `60 HP` Spirit Echo within `~2 s` to trigger Vessel pressure while Korsha zones the Center Orb bowl between inner pillars.
- **`3v3`:** Higher focus-fire deletes `36 HP` wall Tentacles faster, encouraging proactive `R` / `F` setups; Echo's `60 HP` cap (`30` max echoed dmg) and `SlamDRBuff` (`100% / 50% / 25%`) prevent 3-player Echo focus or 5-tentacle stacks from one-shotting victims.
- **Sudden Death (`8 m → 5 m → 0 m`):** Once outer walls and interior pillars exit the safe circle, **`R` (*Sunken Anchor*)** and **`F` (*Tidebreaker Leap*)** spawn freestanding ground Tentacles inside the shrinking vortex so Korsha never loses her core mechanic.

---

## 7. Implementation Notes (`work/arena-native/dataserver/`)

### 7.1 Direct Reuse of Existing Kit Patterns
- **`Living` Stationary Summons (`PestilusKit.cs` `Queen`, `BlossomKit.cs` `MrStumpy`):** Reuse `Mass = 0`, `36/45 HP` destructible entities, `PhysicsCollisionRadius` / `SpellCollisionRadius`, `0` hit-energy grant, and `KitTicks.Due` lifecycle timers for both **Tentacles** and the **`60 HP` Spirit Echo**.
- **Damage-Transfer Tether (`PolomaKit.cs` `SoulBindScript`):** Reuse `OnDamaged` vitals-share ledger and `LinkEffectEventSpell` visual tether for **Soul Dredge (E)**, switching transfer ratio to `0.50` (`0.60` with `Heavy Chains`) and capping transferred loss at the Echo's remaining HP.
- **`Trance` Counter & `RecastBuff` (`RookKit.cs` `BerserkTrance`, `FreyaKit.cs` `ElectricShield`, `BakkoKit.cs` `ShieldBash`):** Reuse `DirectHitCounter` (`1.0 s`, `-25%` move speed) + `OnNegated` shield/slow trigger for **Q (*Abyssal Toll*)**, and `RecastSpec` (`Trigger = Counter`, `2.5 s` window) + `KnockbackWallEffect` for the **Aftershock Chime** rite.
- **Pillar-Crossing `TravelBuff` (`BakkoKit.cs` `ValiantLeap`, `RaigonKit.cs` `HeavenlyStrike`):** Reuse `TravelOptions.IgnoreWalls | Unhittable` with `UseDistanceFraction` for **Space (*Undertow Lunge*)** and `IgnoreInterrupts` for **F (*Tidebreaker Leap*)**.
- **Line `AreaObject` & `Throw` (`ThornKit.cs` `DeadRootsLineArea`, `RookKit.cs` `BoulderToss`):** Reuse thick-line `AreaObject` (`IsDirectHit = False`) for **M2 / EX-M2 / Tentacle Slams** and `Throw` (`flies over LowBlock`) + `Immobilize` for **R (*Sunken Anchor*)**.
- **Inward Pull & M1 CD Refund (`RuhKaanKit.cs` `ClawOfTheWicked`, `BakkoKit.cs` `WarAxe`):** Reuse caster-directed `Knockback` for **EX-M2** pull and `CooldownBooster` for **M1**'s `-0.4 s` M2 CD refund.
- **Overdrive Space CD Halving:** Avoids core `AbilitySystem` changes by calling existing `KitEffect.ReduceCooldown(Ability3, 4.0 s)` inside `KorshaKit.OnCast` whenever `Space` is released while `HighTideBuff` is active (and `ReduceCooldown(Ability3, 99 s)` on `F` impact).

### 7.2 New Server Work Required
1. **Radial Wall/Pillar Anchor Query (`FindNearestWallAnchor`):** Existing map helpers (`GetValidPositionAlongLine`, `SolveSlideCollision`, `WallPoint` in `MatchSim.cs`) operate along movement rays. Add a spatial query over `.clg` `LowBlock` polygons (interior pillars + outer arena boundary) returning the closest valid edge point + inward normal within radius `R`, filtered by minimum distance (`4.5 m` / `3.5 m`) from existing Tentacles and inside the active Sudden Death ring radius.
2. **Event-Driven Tentacle State Machine (`KorshaKit.cs`):** Existing `Living` summons (`Queen`, `MrStumpy`, `PhantomShadow`) pulse on fixed schedules. Implement a per-Tentacle `KitScript` state (`Emerging → Idle → WindingSlam → PostSlamLockout`) with a **1-slot FIFO command queue**, dynamic `AreaObject` line-spawn aimed at target coordinates on slam start, `HighTideBuff` untargetable/speed toggle, and death-leniency completion (defer despawn until active slam resolves).
3. **Echo Tether Break & State Branching (`SoulDredgeLedger`):** Extend the `Poloma SoulBind` pattern to watch `distance(Echo, Target) > 8.5 m` (or `7.0 m` with `Grasp of the Trench`) each tick, cleanly branching **Echo death** (`+8` energy + Vessel + `GradualSlow`), **tether snap** (Vessel + `GradualSlow`), and **`4.0 s` expiry** (no penalty), plus `KitTicks.Due` triggers for Echo (`0.40 s, 2.60 s`) and Vessel (`0.80 s, 2.60 s`) auto-slams.
4. **Non-Refreshing Stack Window (`SlamDRBuff`):** Standard `InPlaceBuffs` refresh duration on re-application. Store the initial `ExpireTick` (`startTick + 24` at 30 Hz) in `SlamDRBuff`'s payload and increment stacks (`1 → 2 → 3`) without resetting `ExpireTick` so multi-slam DR (`100% / 50% / 25%`) never self-sabotages.
5. **Ground Telegraph Ring for Tether Break:** Expose a client/visual ring indicator (`8.5 m` / `7.0 m` around Echo, visible to tethered victim) alongside standard `AreaObject` rectangle telegraphs for Tentacle slams (`0.70 s` teal / `0.45 s` crimson-gold).
