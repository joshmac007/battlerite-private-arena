# Korva, the Sunken Warden — Final Synthesized Champion Design

> **Status:** Final Design Specification (Synthesized from `design-A-faithful.md` [Korsha], `design-B-arena-first.md` [Korva], and `design-C-bruiser-support.md` [Orenna], calibrated to `battlerite-design-language.md` and `work/arena-native/dataserver/`).
> **Target Engine & Map Baseline:** Battlerite gameplay v410 data-driven server (`30 Hz` simulation, `33.3–34 ms/tick`), Mount Araz (`40 m × 31 m` active combat space, 4 interior `LowBlock` pillars `~4.8 m` from `(0, 0)`, `60 HP` Center Orb, `40 HP` `MaxRecoveryHealth` cap, `90 s` round + Sudden Death vortex shrinking `38 m → 8 m → 5 m → 0 m`).
> **Original IP:** 100% original character, theme, lore, and ability names.

---

## 1. Synthesis Decision Log

Every slot and subsystem below resolves a specific tension between Candidates A (*Faithful*), B (*Arena-First*), and C (*Bruiser-Support*).

| Slot / System | Chosen Source | Why It Won | What Was Cut & Why |
| --- | --- | --- | --- |
| **Name, Role & Stats** | **B** (*Korva, the Sunken Warden*; `250 HP`, `4.00 m/s`, `0.70 m`) | Pure Heavy Melee Bruiser identity fits Mount Araz's frontline envelope (`Bakko`/`Rook`/`Thorn` `260 HP`, `-10` HP budgeted for active Tendril sustain). Avoids C's base-kit role confusion. | Cut A's `260 HP` (too tanky alongside active Tendril healing) and C's `240 HP / 3.95 m/s` hybrid support baseline (support identity belongs in battlerites, not base stats). |
| **Tentacle Backbone** | **B** (100% action-created) **+ A** (**Stone-Anchored** wall/pillar bonus) | Action-created Tendrils guarantee zero passive downtime, crisp player agency, and full Sudden Death viability (`8 m → 5 m → 0 m`). Snapping any Tendril placed `≤ 1.5 m` from a wall/pillar into a **Stone-Anchored** upgrade (`48 HP`, `12 s`, `5.6 m` reach, `+1` heal) preserves Mount Araz pillar mastery without passive RNG or spawn-gate misfires. | Cut A/C's passive wall-spawn timer (`7–10 s`) so players never waste charges walking past spawn walls; cut C's autonomous `3.2 m` Warden turret slams so Tendrils stay 100% command-driven and readable; cut A's death-leniency slam completion in favor of B's mid-windup slam cancellation (rewards enemy focus fire). |
| **M1 (`Tide-Bell Swing`)** | **B** (3-hit chain; Hit 3 commands 1 Tendril) | Gives Korva a rhythmic melee payoff (matching Thorn/Freya 3-hit finishers) that weaves single-Tendril slams into Center Orb contests and duels without spending `Space`. | Cut A's M2 CD-refund passive (moved to rite `Heavy Clapper`) and C's `MaxRage = 3` Resonance stack bar (unnecessary extra HUD resource). |
| **M2 (`Sunken Call`)** | **B** (`Throw` → Tendril) **+ A** (wall-snap bonus) | Active `7.5 m` over-pillar Tendril placement solves open-ground fights and lets players intentionally snap Stone-Anchored Tendrils onto Mount Araz's 4 inner pillars. Counter-bypassing (`IsDirectHit = False`). | Cut A's base-kit linear slam on M2 (moved to `EX-M2` so base M2 creates territory instead of competing with it); cut C's base-kit ally healing on M2 (moved to rite `Mending Undertow`). |
| **EX-M2 (`Crashing Lash`)** | **B** (linear slam + Root + heal + Tendril plant) **+ A** (wall-anchor on impact) | Preserves the iconic linear Tentacle Smash silhouette at `25` Energy, giving Korva a counter-bypassing `1.0 s` Root + `10` self-heal + instant Tendril plant to punish kiting. | Cut A's `2.2 m` inward pull on EX-M2 (moved to Space rite `Crushing Wake`) to keep EX-M2 focused on linear setup Root + sustain. |
| **Space (`Tidal Vault`)** | **B** (`6.5 m` i-frame leap + Slow + all-Tendril command) | Cleanest `TravelBuff` (`IgnoreWalls \| Unhittable`) gap-closer and synchronized multi-Tendril trigger; `IsDirectHit = False` matches Bakko `ValiantLeap`. | Cut C's base `0.35 s` Stun and `12` AoE ally Shield (base kit stays at `0.0 s` hard stun; ally Shield moves to rite `Tidal Bulwark`). |
| **Q (`Resonant Ward`)** | **B** (`1.1 s` Trance → Shield + KB + counter-Tendril spawn & slam) | Every Battlerite heavy bruiser needs a real defensive Q (`Bakko`/`Rook`/`Freya`). Spawning and commanding a Tendril near the attacker turns incoming poke or dives into immediate counter-pressure. | Cut C's Q as a Tendril throw (already covered by M2, leaving C without personal Q mitigation) and A's `-4 s` passive CD refund (no passive timer). |
| **EX-Q (`Tolling Bastion`)** | **B + A** (`24` Shield + `3.0 m` Slow AoE + all-Tendril command) | Solves two core arena failure modes for `25` Energy: reliable mitigation against counter-bypassing AoEs, and an all-Tendril command wave without burning `Space`. | Cut C's base-kit Fortify dome/ally shield (moved cleanly to rite `Reef Sanctuary`). |
| **E (`Soul Dredge`)** | **B** (`3.5 s` / `50 HP` Echo + single **Undertow Snap**) **+ A** (Snap wall-sprout) | Shortest, punchiest, most readable spirit duel in a `90 s` round. Owner-only targetable in base kit keeps 1v1/2v2/3v3 burst balanced and predictable; single Snap burst replaces drawn-out multi-tick Vessel chores. | Cut A/C's `3.5 s` multi-tick Vessel debuff and C's base-kit team-attackable Echo + shatter heal (moved cleanly to E rite `Shared Reckoning` per guidance). |
| **R (`Sunken Knell`)** | **B** (`150°` `2.2 s` Incap + Tendril duration refresh) | Because M2 already places open-ground Tendrils in Sudden Death, A's `Sunken Anchor` R was redundant. B's `2.2 s` damage-breaking Incap gives genuine Battlerite 2v2/3v3 peel and setup while refreshing Tendrils without accidentally waking the target. | Cut A's `Sunken Anchor` open-ground Tendril lob (redundant with M2) and C's base-kit AoE Cleanse/Haste (moved to R rite `Cleansing Knell`). |
| **F (`High Tide`)** | **B + A** (`4.0 m` unstoppable leap, `2 + hits` ring up to `5`, `5.0 s` Overdrive, visible `0.40 s` slams, Space reset/halving) | Preserves the iconic `E → F → Space → Space` climax with a `2`-base floor for 1v1 viability, zero hard stun so enemies can disengage, and always-visible telegraphs. | Cut A's `0.35 s` landing stun (pure agency-preserving Slow), cut C's base Sanctuary Empower/Heal aura (support bloat), and cut LoL's hidden slam hitboxes. |
| **Battlerites** | **16 Rites** (`2/3/3/3/3/1/1`), 3 distinct build swings | Standard Battlerite slot spread with 5 balanced defaults plus dedicated **Duelist Bruiser**, **3v3 Zone Support** (inheriting C's best team tools), and **Anti-Kite** build paths. | Cut overlapping numeric-only filler rites so every rite opens a concrete tactical lever. |

---

## 2. Final Concept, Pillars, Strengths/Weaknesses & Counterplay

### Identity & Theme (Original)
- **Name & Title:** **Korva, the Sunken Warden**
- **Role:** Melee Bruiser (*Heavy Territorial Zone Controller*; optional 3v3 Zone Support swing via Battlerites)
- **Theme & Lore:** An armored diver-warden of the Drowned Vaults beneath the Salt Sea who cracked open a sunken reliquary and claimed its corroded **Bronze Tide-Bell** as a chained bludgeon. Korva does not rely on swift footwork to chase skirmishers across open ground—she heaves her anchor-bell to rupture living coral-and-brine **Abyssal Tendrils** from the arena flagstones, lashes them harder into stone pillars for extended reach and durability, tolls her bell to orchestrate overlapping rectangular slams, and wrenches an opponent's **Soul Echo** loose to force a brutal 3.5-second showdown.

### Three Core Design Pillars
1. **Earned Territory, Stone-Amplified Mastery:** Every Tendril comes from an explicit player action (`M2`, `EX-M2`, `Q` counter proc, `E` Snap, or `F`), so Korva functions seamlessly in open lanes and the final `5 m` Sudden Death ring. Planting a Tendril within `1.5 m` of any `LowBlock` pillar or perimeter wall binds it as **Stone-Anchored** (`48 HP`, `12 s`, `5.6 m` reach, `+1` heal), turning Mount Araz's 4 inner pillars into high-value strategic strongholds.
2. **Commanded Crossfire & Clear Readability:** Tendrils sit idle until Korva tolls her bell (`M1 #3`, `Space`, `Q` proc, `EX-Q`, or `E` Snap). Every slam is a counter-bypassing (`IsDirectHit = False`), aim-locked ground rectangle (`0.60 s` normal, `0.40 s` during `F`)—never hidden—and destroying a Tendril mid-windup immediately cancels its slam.
3. **Punchy Spatial Dilemmas, Zero Unfair Lockdown:** `Soul Dredge (E)` creates an urgent `3.5 s / 50 HP` positional choice rather than a protracted debuff, and Korva carries **`0.0 s` of base-kit hard stun**—guaranteeing opponents always retain WASD dodging and escape agency against her Tendrils and Ultimate.

### Strengths & Weaknesses
- **Strengths:** Dominant control of stationary objectives (`60 HP` Center Orb, Health/Energy shards, Sudden Death holds); lethal anti-dive and 1v2/2v2 brawl trading inside a 2–3 Tendril crossfire; strong counter-bypassing AoE threat (`M2`, `EX-M2`, `Space`, `EX-Q`, Tendril slams); dependable mid-brawl grey-health recovery; flexible 3v3 support pivot through Battlerites.
- **Weaknesses:** Zero base-kit hard stun (only slows, counter KB, and energy-gated Root/Incap); `0.70 m` heavy hitbox and `9.0 s` `Space` CD create clear kiting windows once her leap is spent; Tendrils (`36`/`48 HP`) can be focus-killed mid-windup to cancel slams and deny healing; telegraphed `0.45–0.55 s` windups on `EX-M2`, `E`, and `F` expose her to interrupts and skillshots.

### Opponent Counterplay Playbook
1. **Sidestep Perpendicularly:** Normal Tendril slams (`0.60 s` windup, `1.25 m` width) give a `3.75 m/s` ranged champion `~0.38 s` post-reaction movement (`1.425 m` > `1.225 m` clearance) to dodge laterally with pure WASD.
2. **Focus-Kill Tendrils Mid-Windup:** Killing a `36 HP` freestanding (`48 HP` Stone-Anchored) Tendril during its `0.60 s` windup cancels the slam outright and denies Korva's heal.
3. **Contest Pillars & Drag Fights Open:** Fighting away from Mount Araz's pillars strips Korva's `+1.0 m` reach, `+12 HP`, and `+4 s` Stone-Anchored upgrades.
4. **Play the `E` Choice & Bodyblock:** Block `Soul Dredge` (`23 m/s`, `0.50 s` cast) with pillars, counters, summons, or the Center Orb. If hit, either fight Korva in melee for `3.5 s` so the Echo expires with zero penalty, or break the `7.0 m` ring with a sidestep/i-frame saved for the single Undertow Snap slam.
5. **Respect `Q` / Disengage `F`:** Punish `Resonant Ward (Q)` with counter-bypassing Throws/AoEs; walk or `Space` out of `High Tide (F)`'s `3.4 m` ring for `5.0 s` while Tendrils are untargetable.

---

## 3. Base Champion Statistics

| Stat | Korva | Heavy Bruiser Benchmark (`Bakko` / `Rook` / `Thorn`) |
| --- | --- | --- |
| **Max Health** | **`250`** | `250–260` (`-10` below `260` to budget active Tendril sustain) |
| **Max Recovery Health Gap** | **`40`** | Universal Battlerite `MRH` cap (`MRH = min(MRH, Health + 40)`) |
| **Movement Speed** | **`4.00 m/s`** | `4.00 m/s` (`+0.25 m/s` over `3.75 m/s` ranged champions) |
| **Mount Speed** | **`5.20 m/s`** | Universal roster constant |
| **Spell / Map Collision Radius** | **`0.70 m / 0.70 m`** | `0.70 m / 0.70 m` |
| **Max Energy** | **`100`** (4 bars × 25) | `100` (zero passive regen; spent on release tick) |
| **Class Resource** | **3-hit `M1` chain** (`AbilityNext`, `1.4 s` reset) | Matches `Thorn` / `Freya` (no secondary Rage bar) |

---

## 4. Complete Ability Kit Specification (7 Base + 2 EX)

> **Engine Timing Invariants:** `30 Hz` simulation (`33.3–34 ms/tick`), default `GCD = 0.20 s`, `InterruptCooldown = 1.0 s`. Energy costs deduct on release tick. **Exactly 2 EX abilities (`EX-M2`, `EX-Q`)**, both costing **`25` Energy**, sharing cooldown with their base slot (`EXSharedCooldown = True`), and granting **`0` Energy**.

### Master Summary Table

| Slot | Name | Energy | CD (s) | Cast / Post (s) | Move While Casting | Direct Hit? | Core Output | Engine Primitive(s) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **M1** | Tide-Bell Swing (3-hit) | `+5/+5/+6` | `0/0/0.15` | `0.35/0.20` (`3rd: 0.40/0.25`) | `0.80` (`3rd: 0.65`) | **Yes** | `9 / 9 / 12` dmg; 3rd commands 1 Tendril | `Melee` (`AbilityNext`) + `KitScript` |
| **M2** | Sunken Call | `+6` | `6.0` | `0.35 / 0.20` (+`0.45` flight) | `0.45` | **No** | `14` AoE dmg + plants Tendril (wall-snaps) | `Throw` → `Living` summon |
| **EX-M2** | Crashing Lash | **`-25`** (`+0`) | `6.0` *(shared)* | `0.45 / 0.20` | **Stop** (`False`) | **No** | `20` line dmg, `10` self-heal, `1.0 s` Root + Tendril | `AreaObject` (line) + `Immobilize` + `Living` |
| **Space** | Tidal Vault | `+6` | `9.0` (`4.5` in F) | `0.10 / 0.20` (+`0.30–0.48` air) | **Stop** (Leap) | **No** | `14` dmg (`18` Echo), `30%` Slow `0.8 s` + commands ALL | `TravelBuff` (`IgnoreWalls\|Unhittable`) + `PBAoE` |
| **Q** | Resonant Ward | `+6` *(proc)* | `8.0` | `0.10 / 0.10` (`1.1 s` Trance) | `0.75` | Negates Direct | `16` Shield, `10` AoE + `2.2 m` KB + counter Tendril | `Trance` (`DirectHitCounter`) + `OnNegated` |
| **EX-Q** | Tolling Bastion | **`-25`** (`+0`) | `8.0` *(shared)* | `0.20 / 0.20` | `0.80` | **No** | `24` Shield, `12` AoE, `35%` Slow `1.5 s` + commands ALL | `PBAoE` + `Shield` + `Slow` + command |
| **E** | Soul Dredge | `+7` | `9.5` | `0.50 / 0.25` | `0.40` | **Yes** | `8` dmg → `50 HP` Echo (`3.5 s`, `50%` echo) → Snap | `Projectile` → `Living` Echo + `SoulBind` link |
| **R** | Sunken Knell | **`-25`** (`+0`) | `15.0` | `0.40 / 0.20` | `0.75` | **Yes** | `12` dmg, `2.2 s` Incap + refreshes Tendrils | `Melee` (`AreaMelee`) + `Incapacitate` |
| **F** | High Tide | **`-100`** (`+0`) | `1.0` | `0.55 / 0.20` (+`0.35` air) | **Stop** (Leap) | **No** | `30` dmg, `40%` Slow `1.2 s`, `2–5` Tendrils, `5.0 s` Overdrive | `TravelBuff` + `PBAoE` + radial `Living` + `Buff` |

---

### M1 — `Tide-Bell Swing` (`Ability1`, 3-Hit Chain)
- **Behavior:** Alternating heavy bronze-bell melee chain (`Swing → Backswing → Resonant Toll`, `AbilityResetTime = 1.4 s`). Hits 1 and 2 are single-target-priority sweeps; Hit 3 (`Resonant Toll`) is a wider overhead cleave that tolls the bell on hitting any enemy Champion, Soul Echo, or the Center Orb, **commanding the 1 nearest ready Tendril within `8.0 m`** of the struck target to immediately Slam at it.
- **Cast Time / Post-Cast / Cooldown:** Hits 1–2: `0.35 s / 0.20 s`, `CD = 0 s`. Hit 3: `0.40 s / 0.25 s`, `CD = 0.15 s`.
- **Move While Casting:** `True` — `0.80` (Hits 1–2), `0.65` (Hit 3), with `StopCloseToEnemies = True` (`StopDistance = 0.25 m`, `StopConeAngle = 45°`).
- **Range / Geometry:** Hits 1–2: Cone `Radius = 2.1 m`, `Angle = 90°` (`AreaMelee = False`). Hit 3: Cone `Radius = 2.3 m`, `Angle = 110°` (`AreaMelee = True`).
- **Damage / Heal:** `9 / 9 / 12` damage (`30` total over `1.75 s` = `17.1 DPS` raw); `0` direct heal.
- **CC:** None.
- **Energy:** `+5 / +5 / +6` per enemy Champion hit (`0` on Soul Echo, Center Orb, or summons).
- **Telegraph:** Distinct two-handed overhead bell lift with glowing bronze rim during Hit 3's `0.40 s` windup (cancelable with `C`).
- **Targets & Interactions:** Hits enemy Champions, Soul Echo, Center Orb, enemy `Living` summons. **`IsDirectHit = True`** (triggers Counters/Directional Shields; if Hit 3 is negated, no Tendril command fires). Cleaving Champion + Soul Echo with Hit 3 deals `12` direct + `6` echoed (`18`).
- **Engine Primitive:** `Melee` (`id 71616007`, `AbilityNext` 3-hit chain) + `KitScript.OnHit` command dispatcher.

---

### M2 — `Sunken Call` (`Ability2`)
- **Behavior:** Korva arcs her chained tide-bell over terrain to target ground. On impact, brine erupts for AoE damage and **plants 1 Abyssal Tendril**. If the impact lands within **`1.5 m` of any `LowBlock` pillar or perimeter wall**, the Tendril snaps flush (`0.45 m` off the wall face along the inward normal) as a **Stone-Anchored Tendril** (`48 HP`, `12.0 s`, `5.6 m` slam); otherwise it spawns as a **Freestanding Tendril** (`36 HP`, `8.0 s`, `4.6 m` slam).
- **Cast Time / Post-Cast / Cooldown:** `0.35 s / 0.20 s` (+`0.45 s` `TimeUntilHit` = `0.80 s` total), `CD = 6.0 s`.
- **Move While Casting:** `True` — `0.45`.
- **Range / Geometry:** `Throw` `MinRange = 1.5 m`, `MaxRange = 7.5 m`, impact `Radius = 1.6 m`. Flies over all `LowBlock` pillars; endpoint validated via `GetValidPositionAlongLine`.
- **Damage / Heal:** `14` AoE damage; `0` direct heal.
- **CC:** None (base).
- **Energy:** `+6` once per cast if hitting ≥1 enemy Champion (`0` on Echo/Orb/summons).
- **Telegraph:** `0.35 s` chain-heave windup (cancelable) followed by a `0.45 s` filling water ring; shows a crisp stone-rune snap indicator if targeting within `1.5 m` of a pillar/wall.
- **Targets & Interactions:** Hits enemy Champions, Soul Echo, Center Orb, enemy summons. **`IsDirectHit = False`** (bypasses Counters/Directional Shields). Respects the `3`-Tendril cap (oldest replaced) and minimum spacing nudge.
- **Engine Primitive:** `Throw` (`id 497338452`) + `IKitWorld.TryFindNearestWall` + `KitEffectKind.Spawn` (`Living` summon).

---

### EX-M2 — `Crashing Lash` (`Ability2 EX`, `-25 Energy`)
- **Behavior:** Korva plants her stance and lashes a heavy spectral Tendril straight forward in a thick linear slam. Deals heavy line damage, **Immobilizes (Roots)** struck enemies, heals Korva on hitting a Champion or Soul Echo, and **plants 1 Abyssal Tendril** at the farthest struck Champion/Echo (or at `5.5 m` / wall collision point if none hit; snaps **Stone-Anchored** if `≤ 1.5 m` from a wall/pillar).
- **Cast Time / Post-Cast / Cooldown:** `0.45 s / 0.20 s`, `CD = 6.0 s` (`EXSharedCooldown = True`, shared with `M2`).
- **Move While Casting:** `False` (brakes via `Friction = 30 u/s²` during `0.45 s` windup).
- **Range / Geometry:** Rectangular thick-line `AreaObject` `Length = 7.5 m`, `Width = 1.5 m` (`half-width = 0.75 m`), clipped at the first blocking `LowBlock`/`HighBlock` wall along centerline.
- **Damage / Heal:** **`20` damage**; heals Korva **`10` HP** once if hitting ≥1 enemy Champion or Soul Echo (obeys `MRH`).
- **CC:** **`Immobilize` (Root) `1.0 s`** (targets can still turn, attack, counter, or use dashes/leaps).
- **Energy:** **`-25` Energy** / **`+0` gain**.
- **Telegraph:** Self-rooted teal-gold overhead lash (`0.45 s`, cancelable) with a locked `7.5 m × 1.5 m` ground corridor illuminating `0.25 s` before impact.
- **Targets & Interactions:** Hits all enemies, Soul Echo, Center Orb, summons. **`IsDirectHit = False`** (bypasses Counters/Directional Shields). Exempt from `UndertowDR` (never triggers or suffers Tendril DR).
- **Engine Primitive:** `AreaObject` (`id 274893508`, `CircleVsThickLine`) + `Immobilize` (`id 1652247682`) + `KitScript` Tendril spawn.

---

### Space — `Tidal Vault` (`Ability3`)
- **Behavior:** Korva vaults through the air over pillars while untargetable, crashing her Tide-Bell down on landing for AoE damage and Slow, and **commanding ALL ready Tendrils within `8.0 m`** of her landing point to immediately begin a synchronized Slam.
- **Cast Time / Post-Cast / Cooldown:** `0.10 s / 0.20 s` (`IgnoreGlobalCooldown = True`, `IgnorePostCasting = True`), `CD = 9.0 s` (reset on `F` landing & halved to **`4.5 s`** during `F`). Air travel duration `0.30–0.48 s` (`UseDistanceFraction = True`).
- **Move While Casting:** `False` (`TravelBuff`).
- **Range / Geometry:** `MinRange = 1.5 m`, `MaxRange = 6.5 m` (crosses all `LowBlock` pillars); landing `PBAoE` `Radius = 2.1 m`; Tendril command radius `8.0 m`.
- **Damage / Heal:** **`14` AoE damage** (**`18`** against Soul Echo); `0` direct heal.
- **CC:** **`Slow 30%` for `0.8 s`**.
- **Energy:** `+6` once per cast if hitting ≥1 enemy Champion.
- **Telegraph:** Instant launch into visible high arc + `2.1 m` landing ring; bright teal command pulses snap to all triggered Tendrils on touchdown.
- **Targets & Interactions:** Hits enemy Champions, Soul Echo, Center Orb, summons. **`IsDirectHit = False`** (bypasses Counters/Directional Shields, matching Bakko `ValiantLeap`). Primary i-frame escape (`Unhittable` in air) and primary multi-Tendril wave trigger.
- **Engine Primitive:** `TravelBuff` (`id 282682464`, `IgnoreWalls | Unhittable`, `UseDistanceFraction = True`) + landing `PBAoE` + `Slow` (`id 37`) + `KitScript` Tendril command broadcast.

---

### Q — `Resonant Ward` (`Ability4`)
- **Behavior:** Korva braces her Tide-Bell in a `360°` defensive `Trance` for `1.1 s`, negating the next incoming direct hit. Upon negating a hit:
  1. Grants Korva **`16` Shield (`2.5 s`)** and **`+6` Energy**.
  2. Emits a `2.6 m` shockwave dealing **`10` damage** and knocking enemies back **`2.2 m` (`0.25 s`)**.
  3. **Spawns 1 Abyssal Tendril** at the triggering attacker's position clamped to `≤ 5.5 m` from Korva (`0.0 s` emerge; snaps **Stone-Anchored** if `≤ 1.5 m` from a wall/pillar) and **immediately commands that Tendril to Slam at the attacker** (normal `0.60 s` dodgeable telegraph).
- **Cast Time / Post-Cast / Cooldown:** `0.10 s / 0.10 s` (`IgnoreGlobalCooldown = True`, `IgnorePostCasting = True`), `CD = 8.0 s`, Trance `Duration = 1.1 s`.
- **Move While Casting:** `True` — `0.75` (`-25%` slow while holding Trance).
- **Range / Geometry:** `360°` negation; trigger `PBAoE Radius = 2.6 m`; Tendril spawn clamp `5.5 m` (threatens up to `10.1–11.1 m` with its slam!).
- **Damage / Shield:** `10` AoE damage; **`16` Shield (`2.5 s`)**.
- **CC:** **`Knockback 2.2 m / 0.25 s`** radially outward on trigger.
- **Energy:** `+6` on trigger (`0` if unproc'd).
- **Telegraph:** Luminous teal rune halo + resonant bell hum (`1.1 s`); deep bronze gong on trigger followed by a crisp `0.60 s` slam rectangle.
- **Targets & Interactions:** Negates `IsDirectHit = True` attacks (melee, projectiles, dashes). **Bypassed by** `Throw`, `AreaObject`, `PBAoE`, and `Beam`. Against melee foes, the `2.2 m` KB shoves them right into the newly spawned Tendril's slam lane.
- **Engine Primitive:** `Trance` (`DirectHitCounter`) + `OnNegated` `KitScript` → `Shield` + `PBAoE` + `Knockback` (`id 39`) + `Living` Tendril spawn & command.

---

### EX-Q — `Tolling Bastion` (`Ability4 EX`, `-25 Energy`)
- **Behavior:** Korva immediately tolls her bell without waiting to be hit, gaining a heavy absorb shield, blasting nearby enemies with a slowing wave, and **commanding ALL ready Tendrils within `8.0 m` of Korva** to immediately Slam.
- **Cast Time / Post-Cast / Cooldown:** `0.20 s / 0.20 s` (`IgnorePostCasting = True`), `CD = 8.0 s` (`EXSharedCooldown = True`, shared with `Q`).
- **Move While Casting:** `True` — `0.80`.
- **Range / Geometry:** `PBAoE Radius = 3.0 m`; Tendril command radius `8.0 m`.
- **Damage / Shield:** `12` AoE damage; **`24` Shield (`2.5 s`)**.
- **CC:** **`Slow 35%` for `1.5 s`**.
- **Energy:** **`-25` Energy** / **`+0` gain** (Tendril slams commanded by `EX-Q` also grant `0` Energy).
- **Telegraph:** `0.20 s` bronze flash + expanding `3.0 m` tidal shockwave + immediate `0.60 s` Tendril slam telegraphs.
- **Targets & Interactions:** Hits enemies, Soul Echo, Center Orb, summons. **`IsDirectHit = False`** (bypasses Counters). Guarantees anti-AoE mitigation and lets Korva trigger a full Tendril wave while keeping `Space` saved as an i-frame escape.
- **Engine Primitive:** `PBAoE` (`id 1903675547`) + `Shield` + `Slow` (`id 37`) + `KitScript` Tendril command broadcast.

---

### E — `Soul Dredge` (`Ability5`)
- **Behavior:** Korva hurls a chained abyssal harpoon in a straight line. On hitting an **enemy Champion**, deals light damage and wrenches a stationary **`50 HP` Soul Echo** to `1.8 m` directly ahead of Korva (validated via `GetValidPositionAlongLine`) for **`3.5 s`**, linked by a visible `7.0 m` tether:
  - **Soul Echo (`Living` proxy):** `50 HP`, `Mass = 0` (immovable), `SpellCollisionRadius = 0.65 m`, `0.25 s` untargetable pull-in, CC/heal/shield-immune. **Base kit: targetable by Korva only** (`0` Energy on hit; unlocked for teammates via rite `Shared Reckoning`).
  - **Damage Echo (`SoulBind` transfer):** **`50%`** of all damage dealt to the Soul Echo transfers on the next tick to the tethered Champion (capped at remaining Echo HP → **max `25` echoed damage**). Echoed damage obeys shields & `MRH`, bypasses directional shields/counters, and never recursively re-echoes. AoEs hitting both Champion and Echo deal `100% + 50% = 150%`.
  - **Undertow Snap:** Triggered if the Soul Echo is **killed (`0 HP`)** OR the tethered Champion moves **`> 7.0 m`** from the Echo:
    1. Victim suffers **`GradualSlow 1.5 s`**.
    2. If a `LowBlock` wall/pillar is within `4.5 m` of the victim (and Korva has `< 3` non-ult Tendrils, `≥ 2.5 m` from existing Tendrils), sprouts **1 Stone-Anchored Tendril** (`0.0 s` emerge) on that wall.
    3. Commands **all ready Tendrils within `8.0 m`** of the victim to immediately Slam at them. If `0` ready Tendrils are in range, **1 transient phantom Tendril** manifests `3.0 m` away, executes `1` normal `0.65 s` `15`-dmg Slam, and vanishes.
  - **Clean Expiry:** If the `3.5 s` timer expires with the Echo alive and the victim within `7.0 m`, the tether dissolves with **no slow and no Snap**.
- **Cast Time / Post-Cast / Cooldown:** `0.50 s` (cancelable!) / `0.25 s`, `CD = 9.5 s` (cannot recast while Echo is active).
- **Move While Casting:** `True` — `0.40`.
- **Range / Geometry:** Linear `Projectile` `Range = 8.5 m`, `Radius = 0.35 m`, `Speed = 23 m/s` (`0.37 s` max flight). Tether break radius **`7.0 m`** centered on Echo.
- **Damage / Heal:** `8` initial damage on Champion (`10` dmg on Center Orb / enemy summon, stopping without pulling an Echo); up to `25` echoed damage (`50%` of `50 HP`). Tendril slams hitting the Echo trigger Korva's Tendril heal.
- **CC:** **`GradualSlow 1.5 s`** on Undertow Snap only (none on initial hit).
- **Energy:** `+7` on initial Champion hit (`0` from hitting the Echo itself).
- **Telegraph:** `0.50 s` spinning bell-chain windup (cancelable with `C`), glowing harpoon bolt, continuous glowing tether line (reveals stealthed targets for `3.5 s`), and a crisp **`7.0 m` circular boundary ring** on the floor around the Echo.
- **Targets & Interactions:** Stops on first enemy Champion, Center Orb, enemy `Living` summon, or wall/pillar. **`IsDirectHit = True`** (blocked/reflected by Counters and Directional Shields; if reflected onto Korva, deals `8` dmg without extracting Korva's Echo).
- **Engine Primitive:** `Projectile` (`id 25`, `DestroyOnMapCollision = True`, `IsReflectable = True`) + `Living` proxy (`SoulEcho`, `50 HP`) + `SoulBind`-style `OnDamaged` ledger + `LinkEffectEventSpell` + `GradualSlow`.

---

### R — `Sunken Knell` (`Ability6`, `-25 Energy`)
- **Behavior:** Korva sweeps her Tide-Bell in a wide resonant arc, dealing light damage and **Incapacitating** enemies struck for `2.2 s` (breaks immediately on any damage). Simultaneously **refreshes the remaining lifetime of all active Tendrils within `8.0 m`** back to full duration (`8.0 s` freestanding / `12.0 s` Stone-Anchored) **without** commanding them to slam (never breaks Incap).
- **Cast Time / Post-Cast / Cooldown:** `0.40 s / 0.20 s`, `CD = 15.0 s`.
- **Move While Casting:** `True` — `0.75`.
- **Range / Geometry:** Wide cone `Radius = 2.8 m`, `Angle = 150°` (`AreaMelee = True`); Tendril refresh radius `8.0 m`.
- **Damage / Heal:** `12` damage; `0` direct heal.
- **CC:** **`Incapacitate 2.2 s`** (`DestroyOnDamage = True`).
- **Energy:** **`-25` Energy** / **`+0` gain**.
- **Telegraph:** Heavy gold-teal horizontal bell sweep (`0.40 s` windup, cancelable).
- **Targets & Interactions:** Hits enemies, Center Orb, summons (`AreaMelee`, skips Soul Echo so it never accidentally wakes the tethered target via damage echo!). **`IsDirectHit = True`** (counterable). Premier 2v2/3v3 peel and `R → M2 → E` setup tool.
- **Engine Primitive:** `Melee` (`id 71616007`, `AreaMelee = True`) + `Incapacitate` (`id 1092904491`) + `KitScript` Tendril lifetime refresh.

---

### F — `High Tide` (`Ability7`, Ultimate, `-100 Energy`)
- **Behavior:** Korva hoists her Tide-Bell overhead and leaps (**unstoppable & untargetable**, crossing `LowBlock` pillars), smashing down in an abyssal shockwave:
  1. Deals **`30` AoE damage** and **`Slow 40%` for `1.2 s`** in `r = 3.5 m` (zero hard stun—enemies always keep agency to disengage!).
  2. Raises max active Tendril cap **`3 → 5`** for **`5.0 s`** and spawns **`2` base + `1` per enemy Champion or Soul Echo hit** (up to `5` total active), evenly spaced on a **`3.4 m` ring** around landing relative to Korva's aim (`0°/180°` for 2; `0°/120°/240°` for 3; `90°` cross for 4; `72°` pentagon for 5; clamped to walkable ground; any point `≤ 1.5 m` from a wall/pillar snaps **Stone-Anchored**). Refreshes existing Tendrils in `8.0 m` to ≥ `5.0 s`.
  3. Enters **High Tide Overdrive (`5.0 s`)**:
     - Immediately **resets `Tidal Vault (Space)` CD** and halves it (**`9.0 s → 4.5 s`**) for `5.0 s`.
     - All active Korva Tendrils become **Untargetable (`IsUnHitable`)** for `5.0 s`.
     - Tendril slam windup accelerates **`0.60 s → 0.40 s`** with **100% visible** crimson-teal ground rectangles (never hidden!).
     - Per-Tendril slam lockout drops **`1.5 s → 1.0 s`**.
     - Ult-spawned Tendrils despawn cleanly when `5.0 s` Overdrive ends (finishing any slam already in progress).
- **Cast Time / Post-Cast / Cooldown:** `0.55 s` (cancelable!) / `0.20 s` (+`0.35 s` leap), `CD = 1.0 s` (energy-gated).
- **Move While Casting:** `False` (`TravelBuff` `IgnoreWalls | Unhittable | IgnoreInterrupts`).
- **Range / Geometry:** Leap `0.0–4.0 m`; impact `PBAoE Radius = 3.5 m`; Tendril spawn ring `Radius = 3.4 m`.
- **Damage / CC / Energy:** `30` impact damage; `Slow 40%` (`1.2 s`); **`-100` Energy** / **`+0` gain** (Overdrive slams also grant `0` Energy).
- **Telegraph:** `0.55 s` swirling vortex + global deep-bell toll (cancelable with `C`), `0.35 s` leap with `3.5 m` landing ring, unmistakable `0.40 s` crimson-teal slam lanes.
- **Targets & Interactions:** Hits enemies, Soul Echo, Center Orb, summons. **`IsDirectHit = False`** (bypasses Counters). Hitting Champion + Soul Echo counts as 2 hits (`2 + 2 = 4` Tendrils even in 1v1!).
- **Engine Primitive:** `TravelBuff` (`IgnoreWalls | Unhittable | IgnoreInterrupts`) + `PBAoE` + `Slow` + radial `Living` spawner + `HighTideBuff` (`5.0 s`, `ReduceCooldown` on `Space`).

---

## 5. Abyssal Tendril System Specification (Single Source of Truth)

All numbers below are authoritative for both server simulation and drills.

| Property | Freestanding (Open Ground) | Stone-Anchored (`≤ 1.5 m` Wall/Pillar) | High Tide Overdrive (`F`, `5.0 s`) |
| --- | --- | --- | --- |
| **Creation Sources** | `M2`, `EX-M2`, `Q` proc, `F` ring (open ground) | Any `M2`, `EX-M2`, `Q` proc, `F` spawn `≤ 1.5 m` from wall/pillar; `E` Snap wall-sprout (`≤ 4.5 m`); `Abyssal Momentum` pillar-leap | `F` spawns `2 + hits` (up to `5` total active); existing Tendrils in `8.0 m` also enter Overdrive |
| **Max Active Count** | **`3` combined** (Freestanding + Stone-Anchored; overflow replaces oldest) | Same (`3` combined base) | Expands to **`5` total** during `5.0 s` Overdrive |
| **Min Spacing** | **`1.8 m`** between Tendrils (nudged outward along valid navmesh) | **`2.5 m`** along walls/pillars (`1.8 m` vs freestanding) | Radial `3.4 m` ring (ignores spacing; wall-clamped) |
| **Lifetime** | **`8.0 s`** (refreshed by `R` and `F`) | **`12.0 s`** (refreshed by `R` and `F`) | Ult-spawned despawn at `5.0 s` Overdrive end |
| **Emerge Delay** | **`0.35 s`** (`0.0 s` on `Q` proc; commands buffer during emerge) | **`0.35 s`** (`0.0 s` on `Q` proc / `E` Snap / `F`) | **`0.0 s`** |
| **HP & Physics** | **`36 HP`**, `Living` (`Mass = 0`, CC-immune, `Phys r = 0.45 m`, `Spell r = 0.55 m`) | **`48 HP`**, `Living` (`Mass = 0`, anchored `0.45 m` off wall along inward normal) | **`IsUnHitable = True`** (cannot be damaged/canceled during `5.0 s`) |
| **Slam Geometry** | `AreaObject` rectangle: **`4.6 m` length × `1.25 m` width** (`half-width = 0.625 m`) | **`5.6 m` length × `1.25 m` width** (reaches from Mount Araz inner pillars past Center Orb!) | Preserves each Tendril's Freestanding (`4.6 m`) or Stone-Anchored (`5.6 m`) length |
| **Slam Windup & Telegraph** | **`0.60 s`** (`18` ticks); direction locks at command; always-visible teal fill | Same (`0.60 s`) | **`0.40 s`** (`12` ticks); always-visible crimson-teal fill |
| **Per-Tendril Lockout** | **`1.5 s`** from slam start (no hidden FIFO backlog; ignores overlap) | Same (`1.5 s`) | **`1.0 s`** from slam start |
| **Mid-Windup Kill Rule** | **Killing Tendril during `0.60 s` windup immediately CANCELS the pending slam** | Same | Untargetable (`IsUnHitable`) during `5.0 s` |
| **Slam Damage & Counter** | **`15` base damage**; **`IsDirectHit = False`** (bypasses Counters/Directional Shields) | **`15` base damage** (`IsDirectHit = False`) | **`15` base damage** (`IsDirectHit = False`) |
| **Champion / Echo Heal** | **`6` HP** to Korva once per Tendril hitting ≥1 Champion or Soul Echo (obeys `MRH`) | **`7` HP** to Korva once per Tendril hitting ≥1 Champion or Soul Echo (obeys `MRH`) | Same (`6` or `7` HP; obeys `UndertowDR` & `MRH`) |
| **Energy Gain** | **`+3`** per Champion hit (max `+6`/slam; `0` on Echo/Orb/summons or `EX-Q`) | Same | **`0`** during `High Tide` |

### Non-Refreshing Multi-Slam Diminishing Returns (`UndertowDR`)
- When a target (tracked independently per Champion and per Soul Echo) takes a Tendril slam hit, a **fixed, non-refreshing `0.75 s` (`23`-tick) window** begins:
  - **1st slam in window:** `100%` (**`15`** dmg · `6` / `7` heal)
  - **2nd slam in window:** `50%` (**`7.5`** dmg · `3` / `3.5` heal)
  - **3rd+ slam in window:** `25%` (**`4`** dmg · `2` heal)
- Because `firstHitTick` **never resets** on subsequent hits, a late `25%` hit can never sabotage a fresh `100%` wave `0.75 s` later. **`EX-M2` (`Crashing Lash`)** neither starts nor suffers `UndertowDR`.
- *Worked wave totals:* 2 overlapping slams = **`22.5` dmg**; 3 overlapping slams = **`26.5` dmg**; 5 overlapping `F` slams = **`34.5` dmg**.

### Command Triggers & Target Priority (`8.0 m` Acquisition Radius)
1. **`M1 #3` (`Resonant Toll`):** `1` nearest ready Tendril within `8.0 m` of target → aims at struck Champion, Soul Echo, or Center Orb.
2. **`Space` (`Tidal Vault`):** **All** ready Tendrils within `8.0 m` of landing → aims at (1) nearest struck Champion → (2) struck Soul Echo → (3) nearest Champion/Echo inside Tendril slam reach → (4) Space landing point.
3. **`Q` (`Resonant Ward` proc):** Newly spawned Tendril only → aims at triggering attacker's position at proc tick.
4. **`EX-Q` (`Tolling Bastion`):** **All** ready Tendrils within `8.0 m` of Korva → aims at nearest enemy Champion in reach → Soul Echo in reach → Korva's cursor.
5. **`E` (`Undertow Snap`):** **All** ready Tendrils within `8.0 m` of snapped Champion (including newly wall-sprouted Stone-Anchored Tendril, or 1 transient `0.65 s` `15`-dmg phantom `3.0 m` away if `0` in range) → aims at snapped Champion.

---

## 6. Battlerites (16 Total · 5 Defaults ★ · 3 Named Loadouts)

> **Slot Spread:** `2 M1` · `3 M2` · `3 Space` · `3 Q` · `3 E` · `1 R` · `1 F` = **`16` Battlerites** (exact match to Battlerite's `14–18` roster norm, loadout of 5 active from Round 1).

| # | Slot | Name | Category | Default / Path | Exact Effect & Numbers |
| --- | --- | --- | --- | --- | --- |
| 1 | **M1** | **Heavy Clapper** | Offense | **★ Default** | `Resonant Toll` (3rd M1) deals **`+3` bonus damage** (`12 → 15`), gains **`+15%` reach** (`2.3 → 2.65 m`), and reduces `Sunken Call` (M2) cooldown by **`0.8 s`** on hit. |
| 2 | **M1** | **Undertow Rhythm** | Utility | *Duelist Bruiser* | Each M1 hit reduces `Tidal Vault` (Space) cooldown by **`0.4 s`**, and `Resonant Toll` (3rd M1) commands up to **`2` ready Tendrils** within `8.0 m` instead of `1`. |
| 3 | **M2** | **Brine Surge** | Offense | **★ Default** / *Duelist* | `Sunken Call` (M2) impact radius increases **`+15%`** (`1.6 → 1.84 m`) and deals **`+4` bonus damage** (`14 → 18`). `Crashing Lash` (EX-M2) also deals **`+4` bonus damage** (`20 → 24`). |
| 4 | **M2** | **Riptide Snare** | Control | *Anti-Kite* | `Sunken Call` (M2) impact applies **`Slow 35%` for `1.2 s`**, and M2-planted Tendrils emerge faster (**`0.35 s → 0.15 s`**). |
| 5 | **M2** | **Mending Undertow** | Support | *3v3 Zone Support* | `Sunken Call` (M2) and `Crashing Lash` (EX-M2) also heal allies in their area for **`10` HP**; Tendril slams douse allies along the slam corridor for **`6` HP** (`7` if Stone-Anchored; obeys `UndertowDR`). |
| 6 | **Space** | **Crushing Wake** | Control | **★ Default** / *Duelist* | `Tidal Vault` (Space) max range increases **`+0.8 m`** (`6.5 → 7.3 m`), Slow rises to **`40%` for `1.0 s`**, and landing **pulls struck enemies `1.2 m` inward** toward Korva. |
| 7 | **Space** | **Abyssal Momentum** | Mobility | *Anti-Kite* | `Tidal Vault` (Space) cooldown **`-1.0 s`** (`9.0 → 8.0 s`), landing grants **`+25%` Haste (`1.5 s`)**, and leaping over a `LowBlock` pillar sprouts **`1` Stone-Anchored Tendril** on that pillar (`10 s` internal CD). |
| 8 | **Space** | **Tidal Bulwark** | Defense / Support | *3v3 Zone Support* | `Tidal Vault` (Space) grants a **`14` Absorb Shield (`2.5 s`)** to Korva and allies within **`2.6 m`** of landing, increased by **`+3` per Tendril commanded** (max **`23` Shield**). |
| 9 | **Q** | **Deafening Chime** | Control | **★ Default** / *Duelist* | `Resonant Ward` (Q) counter Knockback increases **`2.2 → 3.2 m`**. Knocking an enemy into a wall or pillar **Stuns them for `0.6 s`** and deals **`+6` bonus damage**. |
| 10 | **Q** | **Tide-Bearer's Grace** | Defense / Mobility | *Anti-Kite* | Removes the `-25%` move penalty during `Resonant Ward` (`1.00` move speed), and triggering the counter heals Korva for **`10` HP** (obeys `MRH`) and grants **`+25%` Haste (`1.5 s`)**. |
| 11 | **Q** | **Reef Sanctuary** | Support / Defense | *3v3 Zone Support* | `Tolling Bastion` (EX-Q) also grants allies within **`3.2 m`** an **`18` Shield (`2.5 s`)** and **`-20%` `Fortify` (`2.0 s`)**; triggering `Resonant Ward` (Q) heals Korva and allies within **`3.0 m`** for **`8` HP**. |
| 12 | **E** | **Soul Rip** | Offense | **★ Default** / *Anti-Kite* | `Soul Dredge` (E) projectile speed **`+15%`** (`23 → 26.5 m/s`), range **`+0.7 m`** (`8.5 → 9.2 m`), and Echo damage transfer increases **`50% → 60%`** (max **`30`** echoed dmg). |
| 13 | **E** | **Drowned Burden** | Control | *Duelist Bruiser* | `Soul Dredge` (E) cooldown **`-1.5 s`** (`9.5 → 8.0 s`), tightens tether radius **`7.0 → 6.0 m`**, and **Undertow Snap** inflicts **`Weaken 25%` (`2.0 s`)**. |
| 14 | **E** | **Shared Reckoning** | Support / Mixed | *3v3 Zone Support* | Allies can also attack Korva's `Soul Echo` (gaining `50%` normal hit energy and **`+20%` Haste for `1.5 s`**); shattering the Echo emits a `3.5 m` wave healing Korva and allies for **`10` HP**. |
| 15 | **R** | **Cleansing Knell** | Support / Utility | *Support* & *Anti-Kite* | `Sunken Knell` (R) cooldown **`-2.0 s`** (`15.0 → 13.0 s`), **Cleanses** negative debuffs (`Dispel`) and grants **`+25%` Haste (`2.0 s`)** to Korva and allies within **`3.2 m`**, and restores **`+16` HP** to refreshed Tendrils. |
| 16 | **F** | **Leviathan's Wake** | Offense / Mixed | *Flex* | `High Tide` (F) landing radius **`+15%`** (`3.5 → 4.0 m`), deals **`+10` bonus landing damage** (`30 → 40`), heals Korva **`10` HP** per enemy Champion hit on landing (max `30`), and extends Overdrive **`+1.0 s`** (`5.0 → 6.0 s`). |

### Named Example Loadouts (5 Rites Each)
- **Default All-Rounder (★):** `Heavy Clapper` · `Brine Surge` · `Crushing Wake` · `Deafening Chime` · `Soul Rip` — 1 rite per core slot (`M1/M2/Space/Q/E`), teaching Center Orb control, pillar wall-stuns, inward pulls, and crisp `E` catches.
- **1. Duelist Bruiser (1v1 / 2v2 Melee Brawl):** `Undertow Rhythm` · `Brine Surge` · `Crushing Wake` · `Deafening Chime` · `Drowned Burden` — maximizes 1v1/2v2 brawl dominance via `2`-Tendril `M1 #3` commands, `Space` CD refunds, inward pull into crossfire, pillar wall-stun, and tight `6.0 m` `E` tether + `25%` Weaken.
- **2. 3v3 Zone Support (Team Anchor Pivot):** `Mending Undertow` · `Tidal Bulwark` · `Reef Sanctuary` · `Shared Reckoning` · `Cleansing Knell` — pivots Korva into Candidate C's bruiser-support niche: dual-purpose healing Tendril corridors (`6–7` HP), `14–23` AoE `Space` shields, `EX-Q` ally Shield + `-20%` `Fortify`, team-attackable `Soul Echo` + `10` HP shatter heal, and `R` AoE Cleanse + Haste.
- **3. Anti-Kite (vs Double Ranged / Mobile Supports):** `Riptide Snare` · `Abyssal Momentum` · `Tide-Bearer's Grace` · `Soul Rip` · `Cleansing Knell` — solves ranged kiting via `M2` `35%` Slow + `0.15 s` emerge, `8.0 s` `Space` + Haste + pillar-leap Tendrils, full-speed `Q` + Haste, faster `9.2 m` `E` hook, and `R` Dispel + Haste.

---

## 7. Balance Audit vs. Existing Roster & Outlier Fixes

### 7.1 Roster Comparison Table (`6 s` Standard 0-Energy Trade, Base Kit)

| Champion | HP / Spd | 6 s Rotation Dmg (Max / Realistic) | Sustain / Mitigation (`6–8 s` Trade) | CC Seconds (Base Hard / `-25 E` Hard / Soft) | Mobility (Base Distance & CD) |
| --- | --- | --- | --- | --- | --- |
| **Bakko** | `260` / `4.00` | `80` / `50–58` (`Space+M1×2+E+3ch M2`) | `0` heal · `Q` `180°` reflect · `40` R shield | `1.95 s` cond (`Q 1.5` + `E 0.45` wall) / `2.2 s` Incap / `1.0 s` Slow | `12.8 m` (`Space 8 m` 9s + `E 4.8 m` 8s) |
| **Rook** | `260` / `4.00` | `75` / `45–55` (`Space+M2 AB+M1×2+E`) | `0` base heal (`20` EX-M1) · `Q` Trance shield | `0.8 s` (`Space 0.4` + `M2 0.4`) / `2.2 s` wall Incap / `1.0 s` GSlow | `11.5 m` (`Space 11.5 m` 8s + `M2` hop + `Q` +40% haste) |
| **Raigon** | `240` / `4.10` | `67` / `45–52` (`Space+M1×2+M2+E`) | `11–13` M2 heal (`5 s`) · `Q` `1.5 s` Parry | `1.4 s` (`E` launch) / `+1.7 s` EX-E Incap / `R` KB+GSlow | `9.0 m` (`Space 5.75 m` 8s + `M2 3.25 m` 5s) |
| **Ruh Kaan** | `230` / `4.00` | `80` / `48–58` (`E+Chg M1+M1×2+M2`) | **`24` HP** (`Chg M1 12` + `E 12`) · `Q` `180°` DirShield | `0.3 s` (`Chg M1` Silence) / `0 s` / `7 m` Pull + `1.5 s` GSlow | `4.5 m` (`Space 4.5 m` 8s; `+8 m` R blink `-25 E`) |
| **Freya** | `240` / `4.10` | `80` / `50–60` (`M2+E+M1×3 Static+M2`) | `0` heal · `18–32` Shield (`Q` + `R`) | `1.5 s` cond (`M2` Static wall Incap) / `0 s` / `1.0 s` Slow + `6 m` Pull | `4.5 m` (`Space 4.5 m` 8s + Haste + `E` hop) |
| **Ulric** *(Support)* | `240` / `3.90` | `74` / `42–52` (`Chg M1+Space+E×3`) | `28–42` M2 heals + `9` Space · `Q` `150°` DirShield | `0.5 s` (`Chg M1` Stun) / `1.8 s` R Stun / `3 m` KB | `6.0 m` (`Space 6.0 m` 7s; `10 m` EX) |
| **Pearl** *(Support)* | `190` / `3.75` | `67` / `37–45` (`Chg M1+M1×2+Q`) | `21` M2 heal (`7 s`) + `12` Q · `26` R shield | `1.0 s` (`Chg M1` Silence) / `0 s` / `4.0 s` Bubble + `3.5 m` KB | `7.0 m` (`Space 7.0 m` Dive 10s) |
| **Korva *(Open Ground)*** | **`250`** / **`4.00`** | **`61` / `38–45`** (`M2 14+Space 14+1 Slam 15+M1×2 18`) | **`6` HP** + `16` Q shield (`24` EX-Q shield) | **`0.0 s` base hard** / `2.2 s` R Incap (`1.0 s` EX-M2 Root) / `0.8 s` Slow + `1.5 s` GSlow + `2.2 m` KB | **`6.5 m`** (`Space 6.5 m` 9s; `4.5 s` in F) |
| **Korva *(2-Tendril Nest)*** | **`250`** / **`4.00`** | **`81.5` / `48–56`** (`Space 14+2 Slams 22.5+M1×3 30+1 Slam 15`) | **`15–17.5` HP** (3 Slams w/ DR) + `16` Q shield | Same (`0.0 s` base hard; optional `0.6 s` Q wall-stun rite) | Same (`6.5 m` base; `7.3 m` / `8 s` via rites) |
| **Korva *(E Double-Dip)*** | **`250`** / **`4.00`** | **`79` / `44–54`** (`E 8+Space 21+1 Slam 22.5+M1×2 27`, echo capped `25`) | **`6–10.5` HP** + `16` Q shield | Same | Same |

- **Ultimate Ceiling Check (`100 E`):** `High Tide (30)` + reset `Space (14)` + 4 DR slams (`15+7.5+4+4 = 30.5`) = **`74.5` burst** (up to `~100` if enemies refuse to leave for a second `Space` at `t = 4.5 s`) — squarely inside Battlerite's `60–112` melee ultimate band (`Freya 60`, `Bakko 63`, `Thorn 80`, `Rook 90`, `Shifu 112`).
- **Center Orb (`60 HP`) Check:** `M2 (14)` + `Space (14)` + `1 Slam (15)` + `M1 #3 (12)` = **`55`** (`58` with `EX-M2`), competitive with Bakko (`59`), Ruh Kaan (`60`), and Raigon (`50`).

### 7.2 Outliers Flagged During Synthesis & Fixes Applied
1. **Outlier 1 — Stone-Anchored Damage Inflation (`93` max 0-Energy rotation):**
   - *Problem:* Early draft gave Stone-Anchored Tendrils `+2` bonus damage (`18` vs `16`) alongside `16` Space damage and `10/10/12` M1s, letting a 2-Tendril nest reach `93` damage on 0 Energy (`+13` above Bakko/Ruh Kaan/Freya's `80` ceiling) and `102` with `Undertow Rhythm`.
   - *Fix:* Removed flat damage scaling from Stone-Anchored—anchoring now grants **territorial reach (`5.6 m` vs `4.6 m`), durability (`48` vs `36 HP`), and lifetime (`12 s` vs `8 s`)** rather than raw burst—and normalized Tendril slams to **`15` dmg**, `Space` to **`14` dmg**, and `M1` to **`9 / 9 / 12`**. This brought the 2-Tendril nest down to **`81.5` theoretical / `48–56` realistic** (matching Bakko/Rook/Freya) while keeping open-ground damage intentionally lower (**`61` / `38–45`**).
2. **Outlier 2 — Sustain Runaway with `Undertow Rhythm` + Stone-Anchored Nest:**
   - *Problem:* Giving Stone-Anchored `+2` heal (`8` vs `6`) allowed `Space` + `Undertow Rhythm` double-command to recover `24+` HP every `~4 s` with `0` Energy, crowding out Ruh Kaan's drain-tank identity.
   - *Fix:* Capped Stone-Anchored bonus heal at **`+1` (`7` vs `6` HP)**, bounding a typical `6 s` nest trade to **`15–17.5` HP** (strictly below Ruh Kaan's `24` HP and strictly gated by the `40 HP` `MaxRecoveryHealth` cap).
3. **Outlier 3 — 3v3 Zone Support Rite HPS Check:**
   - *Audit:* Even with all 5 support rites (`Mending Undertow`, `Tidal Bulwark`, `Reef Sanctuary`, `Shared Reckoning`, `Cleansing Knell`), Korva's ally healing averages `~16–22` HP per `6 s` (`2.7–3.7 HPS`) — intentionally below dedicated healers (`Pearl` `21/7s` + `12` Q, `Ulric` `42` across 3 M2 charges), ensuring she cannot replace a pure support in long poke stalemates while excelling as a frontline brawler-support.

---

## 8. Implementation Plan (`work/arena-native/dataserver/`)

### 8.1 Existing Kit Patterns to Copy (Cited Repo Files)

| Korva Mechanic | Reference Kit File(s) | Exact Pattern to Reuse |
| --- | --- | --- |
| **M1 3-hit chain (`Tide-Bell Swing`)** | `Kits/Thorn/ThornKit.cs`, `Kits/Freya/FreyaKit.cs` | 3-hit `AbilityNext` chain, wider `AreaMelee` 3rd cleave, `IsCharacter(ctx, c)` filter preventing energy gain on Orb/summons (`ThornKit.cs:59, 98–99`). |
| **M2 lobbed `Living` summon (`Sunken Call`)** | `Kits/Pestilus/PestilusKit.cs` (`L252–314`), `Kits/Blossom/BlossomKit.cs` (`L375–417`) | `QueenThrowScript` / `CreateObjectThrowScript` (`Throw.OnRemoved` → `KitEffectKind.Spawn`), `Living` summon with `Mass = 0`, `Health`, `Duration`, `KitTicks.Due`, and ally-heal pulse pattern (for `Mending Undertow` rite). |
| **EX-M2 line strike + Root (`Crashing Lash`)** | `Kits/Thorn/ThornKit.cs`, `Kits/Freya/FreyaKit.cs` | Thick-line `AreaObject` (`CircleVsThickLine` via `Strikes/Area.cs`), `Immobilize` (`StranglingGrasp`), self-heal on champ hit. |
| **Space wall-crossing leap + Shield rite (`Tidal Vault`)** | `Kits/Bakko/BakkoKit.cs`, `Kits/Thorn/ThornKit.cs` | `ValiantLeap` (`TravelBuff` `IgnoreWalls \| Unhittable` + `UseDistanceFraction` + landing `PBAoE` + `Slow`); `FearsomeUprootal` landing shield (`ThornKit.cs:49`). |
| **Q Trance + KB + Wall-Stun (`Resonant Ward`)** | `Kits/Freya/FreyaKit.cs`, `Kits/Bakko/BakkoKit.cs`, `Kits/Rook/RookKit.cs` | `ElectricShield` `Trance` + `OnNegated` shield/KB (`Sim/SimKits.cs:188–228`); `KnockbackWallEffect` for `Deafening Chime` `0.6 s` wall-stun. |
| **EX-Q AoE Shield + Fortify rite (`Tolling Bastion`)** | `Kits/Ulric/UlricKit.cs`, `Kits/Blossom/BlossomKit.cs` | Instant `PBAoE` + `Shield` + `Slow`; `ForestSanctuary` `Fortify` aura pattern for `Reef Sanctuary`. |
| **E Projectile + Damage-Echo Tether (`Soul Dredge`)** | `Kits/Poloma/PolomaKit.cs` (`L198–238`), `Kits/RuhKaan/RuhKaanKit.cs` | `SoulBindScript.Share` next-tick damage-echo ledger (excluding marking hit & recursive share) + `LinkEffectEventSpell` tether; `ClawOfTheWicked` projectile profile. |
| **R Wide Incap + Cleanse rite (`Sunken Knell`)** | `Kits/Shifu/ShifuKit.cs`, `Kits/Pearl/PearlKit.cs` | `TendonSwing` (`AreaMelee` `150°` + `Incapacitate`); `BubbleShield` `Dispel` for `Cleansing Knell`. |
| **F Leap + Untargetable Summons (`High Tide`)** | `Kits/Bakko/BakkoKit.cs`, `Kits/Jamila/JamilaKit.cs` | `TravelBuff` (`IgnoreInterrupts`), `PhantomShadow` multi-summon orchestration, `KitEffectKind.ReduceCooldown` (`Sim/SimKits.cs:543–545`) for Space reset (`9.0 s`) and Overdrive halving (`4.5 s` on Space `OnSpawn`). |

### 8.2 New Kit Assembly (`Kits/Korva/`)
- Create `Kits/Korva/KorvaKit.cs` and `build_kit_korva.ps1` compiling against `bin/DataHost.KitApi.dll` into `bin/DataHost.Kits.Korva.dll` with static `KorvaKit.Install(RetailCatalog)` (auto-discovered by `SimData` per `Kits/HOST-CONTRACT.md` and `Sim/MatchSim.cs:190`).
- **Pure-script subsystems (zero core engine changes):**
  - `TendrilLedger`: ordered active Tendril IDs per owner enforcing the `3` (`5` in `F`) FIFO cap, `1.8 m` / `2.5 m` spacing nudges via existing `ctx.SweepMap` (`Sim/SimKits.cs:33`), `0.35 s` emerge buffer, `1.5 s` / `1.0 s` slam lockout, and `CommandTendrils(...)`.
  - `UndertowDRLedger`: per-`(owner, target)` `(firstHitTick, stacks)` record enforcing the non-refreshing `23`-tick (`0.75 s`) `100% / 50% / 25%` DR curve without touching `BuffSystem`.
  - `HighTideScript`: emits `ReduceCooldown(Space, 9.0f)` on landing; `TidalVaultScript.OnSpawn` emits `ReduceCooldown(Space, 4.5f)` while Korva holds `HighTideBuff`.

### 8.3 New Host Features Needed (`Sim/MatchSim.cs`, `Sim/SimKits.cs`, `Kits/KitApi.cs`)
1. **Damageable Non-Champion `Living` Summons (`Sim/MatchSim.cs`):**
   - Currently `MatchSim.BeginFrame` (`L474`) only builds `views` (`CharacterView`) from `Champions`, and `DealDamage` (`L1462`) only accepts `SimChampion`.
   - **Add:** Optional `VitalsState` on `SimObject` when `o.Type.Is("Living")`, emit live `Living` objects into `views` (with `SpellCollisionRadius`, `IsUnHitable`, and a `TeamFilter` supporting `EnemyOnly` for Tendrils, `OwnerOnly` for base `SoulEcho`, and `OwnerTeam` when `Shared Reckoning` is equipped), route `Melee`/`Projectile`/`Throw`/`Area`/`PBAoE` hits into `DealObjectDamage(SimObject, ...)` (`0` Energy unless `HitEnergyFraction > 0`), and kill the object with `KitRemoveReason.Broken` at `Health <= 0`. *(Bonus: also completes full retail parity for `Queen`, `MrStumpy`, and `PhantomShadow`!)*
2. **Nearest Wall / Pillar Query on `IKitWorld` (`Kits/KitApi.cs`, `Sim/SimKits.cs`, `Components/ComponentCore.cs`):**
   - `MatchSim.Data.Map` (`MapGeometry`) already parses `.clg` `LowBlock`/`HighBlock` polygons for `SweepMap` (`MatchSim.cs:310`).
   - **Add additive method:** `bool TryFindNearestWall(Vector2 origin, float maxRadius, int flags, out Vector2 point, out Vector2 normal)` on `IKitWorld` (implemented in `KitHost` in `Sim/SimKits.cs`). Drives `M2`/`EX-M2`/`Q`/`F` Stone-Anchored snapping (`≤ 1.5 m`), `E` Snap wall-sprout (`≤ 4.5 m`), and `Abyssal Momentum` pillar-leap detection.
3. **Child-Entity Cancellation on Summon Death (`Kits/KitApi.cs`, `Sim/SimKits.cs:527–530`):**
   - Extend `KitEffectKind.RemoveSelf` in `SimKits.cs` so when `e.Subject` is non-empty, the host removes `ObjectById(e.Subject)` instead of only `cause`. When `AbyssalTendrilScript.OnRemoved` fires with `KitRemoveReason.Broken`, it removes its active pending `TendrilSlamArea` ID before the `0.60 s` windup resolves.
4. **Living `OnDamaged` Hook for `SoulEcho` (`Sim/MatchSim.cs`, `Sim/SimKits.cs`):**
   - When `DealObjectDamage` reduces a `Living` `SimObject`'s health, invoke an optional `OnDamaged(ctx, obj, attacker, dealt)` hook (or call `SoulEchoScript.Share` directly, matching `PolomaKit.SoulBindScript.Share`), emitting next-tick `Damage` (`0.50` / `0.60` × dealt, capped at remaining Echo HP, bypassing counters, skipping recursive echo).

### 8.4 New Catalog & Data Entries (Outside `Gameplay.go.bin`)
Because `Data/RetailCatalog.cs` (`RetailCatalog.Load` → `Build(rows)` at `L534–620`) constructs all `RetailType` records from `Gameplay.go.bin` SJSONBinary dictionaries, a 29th original champion requires ~48 new `GameObject` rows assigned in the repo's private custom ID range (extending `NetworkSchema.PrivateCustomIdMin..Max` in `Net/NetworkSchema.cs:83` from `1937802501..1937802531` to e.g. `1937802601..1937802660`):
- **Row inventory:** `1` Character (`Korva` deriving from `Character`), `11` Abilities (`M1` ×3, `M2`, `EX-M2`, `Space`, `Q`, `EX-Q`, `E`, `R`, `F`), `11` Cast Objects, `3` `Living`/Area entities (`AbyssalTendril`, `TendrilSlamArea`, `SoulEcho`), `6` Buffs (`HighTideBuff`, `SoulDredgeTether`, `UndertowSnapSlow`, `TidalBulwarkShield`, `ReefSanctuaryFortify`, `AbyssalMomentumHaste`), and `16` `Upgrade` (Battlerite) rows.
- **Server loading:** Add an additive `Data/CustomCatalogOverlay.cs` JSON loader invoked right before `RetailCatalog.Build(rows)` (usable in headless `MatchSim`, `DrillRunner`, and live hosts). When paired with the patched private client, run an SJSONBinary patch builder (mirroring `work/native-retail/Vesper prototype.txt`) to emit synchronized `Gameplay.go.bin`, `NetworkStructure.bin` (`TypeOrdering.PrivateAppended`), and `English.ini` strings so `EntityCodec` and `NetworkSchema` stay 100% wire-identical.

### 8.5 The Client-Side Problem & Recommended Strategy
The unmodified retail Battlerite client loads its own local `Gameplay.go.bin`, `NetworkStructure.bin`, Unity `ModelSystem._PrefabMap`, animation clips, and HUD ability tables—it will reject or fail to render unknown custom `GameObjectTypeId`s and has no native decal for a `4.6/5.6 m × 1.25 m` Tendril slam lane or `7.0 m` tether ring.

| Option | How It Works | Pros | Cons |
| --- | --- | --- | --- |
| **Option A — Pure Server Wire Proxy (Stock Client)** | Map Korva's wire `TypeId` onto a stock heavy bruiser (`Thorn` or `Rook`), proxy Tendrils as `Blossom MrStumpy` / `Pestilus Queen`, `SoulEcho` as `Jamila PhantomShadow` + `Poloma SoulBind`, and slams as `Thorn DeadRootsLineArea`. | Zero client patching; instant playtesting on stock Steam client. | Wrong HUD icons/tooltips/CD bars; `MrStumpy` cannot telegraph a `5.6 m × 1.25 m` oriented slam rectangle; inaccurate battlerite picker. |
| **Option B — Patched Data + Client Presentation Shim (Repo `Vesper` Pattern)** | Append Korva's custom IDs to `Gameplay.go.bin` + `NetworkStructure.bin` (using `work/native-retail/TrainingWireProfile.cs` & `ArenaFrames.cs` appended wire ordering), inherit initial rig/model from `Thorn`/`Rook`, and draw exact `4.6/5.6 m × 1.25 m` slam telegraphs, Stone-Anchored collars, and the `7.0 m` tether ring via a `KorvaPresentation.cs` `MonoBehaviour` (upgradable later to custom Blender/`.glb` assets like `work/vesper-art/`). | Accurate HUD/tooltips/battlerites, pixel-accurate WASD dodge telegraphs, full `EntityCodec` wire validation, proven by `VesperPresentation.cs` in this repo. | Requires launching the private patched client (already standard for custom champions here). |
| **Option C — Full Custom Unity AssetBundle First** | Author bespoke 3D meshes, skeletal rigs, and VFX bundles before wiring gameplay. | Commercial-grade art from day one. | Heavy art bottleneck before combat balance and feel are validated. |

- **Recommendation:** Execute **Option A → Option B in two phases**. Start with **headless `MatchSim` + Option A wire proxy** to validate server mechanics and combat pacing immediately, then promote to **Option B (Patched `Gameplay.go.bin` + `NetworkStructure.bin` + `KorvaPresentation.cs` shim)** for real player readability—because Korva's entire counterplay depends on crisp `0.60 s / 0.40 s` rectangular slam telegraphs and the `7.0 m` Soul Echo boundary ring, which stock proxy models cannot communicate accurately.

---

## 9. Isolated Drill Plan (`Drills/Matrix.cs` & `Drills/DrillRunner.cs`)

Each drill below follows `Drills/Matrix.cs` conventions (`PressTick = 5`, `SendDelayTicks = 2`, `Site` open lane + `WallSite` `LowBlock` pillar/wall `2.5–4.5 m` away, static `TutorialDummy` targets, verified via `DrillRunner.exe --champions Korva` with wire-codec decoding).

### 9.1 Per-Ability Isolated Drills

| Drill ID | Slot / Variant | Placement & Preconditions (`DrillPre`) | Input Sequence (`DrillPress`) | Key Expectations (`Expect`) |
| --- | --- | --- | --- | --- |
| `korva.m1.chain123` | `M1` base + `chain2` + `chain3` | `EnemyNear` (`1.8 m`) + pre-placed Tendril at `(3.5, 1.5)` | 3× `Slot=1` spaced `18` ticks | `damage = 9, 9, 12`; `energy.final = 16`; Hit 3 spawns `TendrilSlamArea` aimed at dummy → `+15` dmg at `t+18` ticks, `+6` Korva heal, `+3` energy. |
| `korva.m1.orb_no_energy` | `M1` chain3 vs Orb | `RiteOfBonesObject` (`1.8 m`) + Tendril (`3.5 m`) | 3× `Slot=1` | Orb takes `9+9+12+15 = 45`; `energy.final = 0` (non-character energy gate). |
| `korva.m2.open_vs_wall` | `M2` freestanding & Stone-Anchored | (a) Open `Site`, cursor `+5.0 m`; (b) `WallSite`, cursor `0.8 m` from wall | `Slot=2` | (a) `damage = 14`, `energy = +6`, spawns `AbyssalTendril` `Health = 36`, `Duration = 8.0`, `IsAnchored = false`; (b) snaps `0.45 m` off wall, `Health = 48`, `Duration = 12.0`, `IsAnchored = true`. |
| `korva.m2.over_wall` | `M2` over `LowBlock` | `EnemyBehindWall` at `WallSite` | `Slot=2`, cursor behind wall | `Throw` clears `LowBlock`, lands at `release + 14` ticks, `damage = 14`, spawns Tendril. |
| `korva.exm2.hit_and_reject` | `EX-M2` + `energy-short` | (a) `EnemyCenter` (`5.0 m`), `energy = 25`, `CasterHealth = 210`; (b) `energy = 24` | `Slot=2, Ex=true` | (a) `energy.release = 0`, `damage = 20`, `heal(caster) = 10` (≤ MRH), `buff:Immobilize` (`1.0 s`), spawns Tendril at enemy, `energy.final = 0`; (b) `cast.rejected = yes`. |
| `korva.space.leap_and_command` | `Space` | `EnemyBehindWall` (`5.5 m`) + 2 ready Tendrils (`4.0 m` from enemy) | `Slot=3`, cursor on enemy | Crosses `LowBlock`, `IsUnHitable` mid-air, landing `damage = 14`, `buff:Slow` (`0.8 s`), both Tendrils spawn `TendrilSlamArea` → `15 + 7.5 = 22.5` dmg (`UndertowDR`), `6 + 3 = 9` heal. |
| `korva.q.negate_vs_aoe` | `Q` direct negate & AoE bypass | (a) Enemy fires direct projectile into active `Q`; (b) Enemy throws `Throw` AoE | `Slot=4` at `t=5`, hostile impact at `t=12` | (a) `damage(caster) = 0`, `shield = 16`, `energy = +6`, attacker knocked back `2.2 m`, spawns Tendril (`0 s` emerge) + immediate `0.60 s` slam; (b) `Throw` bypasses Trance, full damage taken, no Tendril spawned. |
| `korva.exq.bastion` | `EX-Q` + `energy-short` | `EnemyNear` (`2.5 m`) + 2 Tendrils (`5.0 m`), `energy = 25` (and `24` reject) | `Slot=4, Ex=true` | `shield = 24`, `damage = 12`, `buff:Slow` (`1.5 s`), both Tendrils slam (`0` energy gain from EX-Q and its slams). |
| `korva.e.echo_transfer` | `E` hit + Echo damage transfer | `EnemyCenter` (`6.0 m`) | `Slot=5` → wait `15` ticks → `M1×2` + `Space` on Echo | Initial `damage = 8`, `energy = +7`, spawns `50 HP` `SoulEcho` `1.8 m` ahead; `50%` of Echo damage mirrors to dummy next tick (capped at `25`); killing Echo triggers `GradualSlow 1.5 s` + Snap slam. |
| `korva.e.tether_break_and_expiry` | `E` break (>7 m) vs clean `3.5 s` expiry | (a) Dummy displaced to `7.5 m` from Echo at `t=40`; (b) Dummy stays at `4.0 m` for `120` ticks | `Slot=5` | (a) Tether snaps → `buff:GradualSlow` (`1.5 s`) + wall-sprout (at `WallSite`) or transient phantom slam; (b) Echo removes at `t + 105` ticks with `0` slow and `0` Snap slams. |
| `korva.e.bodyblock` | `E` blocked by wall / Orb | (a) `EnemyBehindWall`; (b) `RiteOfBonesObject` between caster & enemy | `Slot=5` | (a) Projectile removes on `Wall`, `hit = no`; (b) Orb takes `10` dmg, `SoulEcho` does NOT spawn. |
| `korva.r.incap_no_wake` | `R` + `energy-short` | `EnemyNear` (`2.2 m`) + Tendril at `3.0 s` remaining, `energy = 25` | `Slot=6` | `damage = 12`, `buff:Incapacitate` (`2.2 s`), Tendril duration resets to `8.0 s` (or `12.0 s`), `0` slams triggered (Incap persists full `2.2 s`). |
| `korva.f.overdrive_and_combo` | `F` (`100 E`) + `E → F → Space` + `energy-short` | `EnemyNear` (`2.5 m`) + active `SoulEcho` (`1.8 m`), `Space` on `9.0 s` CD, `energy = 100` (and `99` reject) | `Slot=7` → `Slot=3` next available tick | Impact `damage = 30`, `buff:Slow` (`1.2 s`), spawns `4` Tendrils (`2 base + champ + Echo`) `IsUnHitable = true`, `Space` CD resets to `0`, second `Space` sets `4.5 s` CD, slams resolve in `12` ticks (`0.40 s`), `energy.final = 0`, ult Tendrils despawn at `+150` ticks. |

### 9.2 System & Battlerite Verification Drills
- **`korva.sys.cap_and_spacing`:** Cast `M2` 4 times in open ground (and twice on identical coordinates) → verify 4th replaces 1st (active count never `> 3`) and overlapping casts nudge `≥ 1.8 m` apart.
- **`korva.sys.mid_windup_cancel`:** Trigger a Tendril slam at `t=20` (`resolve = t+38`); deal `36` dmg to the Tendril at `t=30` → verify Tendril removes (`Broken`), pending `TendrilSlamArea` removes immediately, and dummy takes `0` slam damage.
- **`korva.sys.non_refreshing_dr`:** Command 2 Tendrils hitting at `t=30`, a 3rd hitting at `t=48` (`+18` ticks, inside `23`-tick window → `25%` = `4` dmg), and a 4th hitting at `t=54` (`+24` ticks from *first* hit, only `+6` from 3rd) → verify 4th deals full **`100%` (`15` dmg)**, proving no self-sabotage.
- **`korva.sys.mrh_cap`:** Set `CasterHealth = 180`, `MaxRecoveryHealth = 220` (`40` gap); land `EX-M2` + 4 Tendril slams → verify Korva's health stops strictly at `220` (`MRH`).
- **`korva.rite.pack`:** Spot-check key mechanic-altering rites: `Deafening Chime` (Q KB into `WallSite` → `Stun 0.6 s` + `+6` dmg), `Shared Reckoning` (ally dummy hits `SoulEcho` → echoes damage + ally `+20%` Haste + `10` HP shatter heal), `Mending Undertow` (ally in M2/slam corridor heals `10` / `6`), `Abyssal Momentum` (`Space` across `LowBlock` spawns Stone-Anchored Tendril on pillar), and `Cleansing Knell` (`R` removes `Slow`/`Weaken` on ally + grants `+25%` Haste).
