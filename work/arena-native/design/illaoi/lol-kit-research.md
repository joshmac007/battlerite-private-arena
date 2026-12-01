# Illaoi (League of Legends) — Complete Kit Reference & Design Analysis

> **Purpose:** Authoritative mechanical and design reference of Illaoi's kit in *League of Legends* to inform the design of an original champion for a top-down WASD skillshot arena brawler (Battlerite-style).
> **Patch Baseline:** Verified against live **Patch V26.23** data from the official *League of Legends* Wiki and official Riot Games patch notes (including Season 14 terrain compensation `V14.3`/`V14.4`, the 2025 Vessel rework `V25.15`–`V25.18`, `V26.04` level-20 base damage update, and `V26.23` bugfix).

---

## Authoritative Sources

- Official League of Legends Wiki — Illaoi: <https://wiki.leagueoflegends.com/en-us/Illaoi>
- Official League of Legends Wiki — Illaoi Patch History: <https://wiki.leagueoflegends.com/en-us/Illaoi/Patch_history>
- Official League of Legends Wiki — Illaoi Development (*Champion Reveal* & *Champion Insights*): <https://wiki.leagueoflegends.com/en-us/Illaoi/Development>
- Official League of Legends Wiki — Terrain: <https://wiki.leagueoflegends.com/en-us/Terrain>
- Official League of Legends Wiki — Champion Summoned Units: <https://wiki.leagueoflegends.com/en-us/Champion_summoned_units>
- Riot Games Official Patch Notes:
  - Patch 14.3 (tentacle range 800 → 925): <https://www.leagueoflegends.com/en-us/news/game-updates/patch-14-3-notes/>
  - Patch 14.4 (AD ratio & E call range 950): <https://www.leagueoflegends.com/en-us/news/game-updates/patch-14-4-notes/>
  - Patch 25.15 (Vessel 10s → 3s, faster E slam timer): <https://www.leagueoflegends.com/en-us/news/game-updates/patch-25-15-notes/>
  - Patch 25.16 (110% AD ratio, spawn CD 18–7s): <https://www.leagueoflegends.com/en-us/news/game-updates/patch-25-16-notes/>
  - Patch 25.18 (Vessel 3s → 4s, W AD ratio 3.5%, Teleport QoL): <https://www.leagueoflegends.com/en-us/news/game-updates/patch-25-18-notes/>
  - Patch 26.4 (Passive base damage 9–180 lvl 1–18 / up to 200 at lvl 20): <https://www.leagueoflegends.com/en-us/news/game-updates/league-of-legends-patch-26-4-notes/>
  - Patch 26.23 (Harsh Lesson spell shield fix): <https://www.leagueoflegends.com/en-us/news/game-updates/league-of-legends-patch-26-23-notes/>

---

## 0. Champion Profile & Base Statistics (Reference Context)

- **Class:** Juggernaut (Melee, Physical, Mana)
- **Health:** `656 (+115 / level)` | **HP5:** `9.5 (+0.8 / level)`
- **Mana:** `350 (+50 / level)` | **MP5:** `7.5 (+0.75 / level)`
- **Attack Damage:** `65 (+5 / level)` *(2nd highest base AD at level 18 in LoL at `150`)*
- **Armor:** `35 (+5 / level)` | **Magic Resist:** `32 (+2.05 / level)`
- **Attack Speed:** `0.625` base (`+2.5% / level`), `21.429%` windup (`0.375s` cast / `1.75s` total)
- **Attack Range:** `125` | **Movement Speed:** `350`
- **Unit Geometry:** Gameplay radius `65`, Pathing radius `35`, Selection radius `100`
- **Official LoL Arena (2v2v2v2) Mode Overrides:** HP growth `-10`, AD growth `-1`, Passive heal `5% → 2.5%` missing HP, W cooldown `4s → 6s`.

---

## 1. Complete Ability Breakdown

### Passive — Prophet of an Elder God

| Parameter | Value |
|---|---|
| **Targeting / Affects** | Passive / Enemies (Area Physical Damage) |
| **Static Spawn Cooldown** | `18 – 7s` (levels 1–18, linear: `18 - 11/17 × (lvl - 1)`) |
| **Terrain Detection Radius** | `1200` units around Illaoi |
| **Spawn Separation Radius** | `1000` units around any existing Tentacle |
| **Spawn Delay** | `2.0s` (untargetable while emerging) |
| **Slam Base Damage** | `9 – 180` (levels 1–18; up to `200.12` at level 20; formula `9 + 171/17 × (lvl - 1)`) |
| **Slam Scaling** | `+110% total AD` `+40% AP`, then **multiplied by** `100%` (Q rank 0) or `110% / 115% / 120% / 125% / 130%` (Q ranks 1–5) |
| **Multi-Slam Diminishing Returns** | `-50%` per slam hitting the same enemy in the last `0.66s`, capped at `-75%` (`100%` → `50%` → `25%` → `25%`) |
| **Champion Hit Heal** | `5%` of Illaoi's **missing health** per Tentacle slam hitting ≥1 enemy champion (or Spirit) |
| **Spell Effects / Mitigation** | Area spell damage; blocked by Spell Shields; not a projectile; not mitigated by Block or Dodge |

#### Exact Level-by-Level Scaling (Levels 1–18, plus 19–20)

| Level | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 | 18 | *(19)* | *(20)* |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **Spawn CD (s)** | 18.00 | 17.35 | 16.71 | 16.06 | 15.41 | 14.76 | 14.12 | 13.47 | 12.82 | 12.18 | 11.53 | 10.88 | 10.24 | 9.59 | 8.94 | 8.29 | 7.65 | 7.00 | — | — |
| **Base Slam Dmg** | 9.0 | 19.1 | 29.1 | 39.2 | 49.2 | 59.3 | 69.4 | 79.4 | 89.5 | 99.5 | 109.6 | 119.7 | 129.7 | 139.8 | 149.8 | 159.9 | 169.9 | 180.0 | *190.1* | *200.1* |

#### Exact Behavior & Edge Cases
- Periodically spawns a **Tentacle** on the nearest impassable terrain within `1200` units provided no other Tentacle is within `1000` units of that spot.
- Tentacles never basic-attack independently; they only **Slam** when commanded by Illaoi's abilities (`W`, `E` Spirit/Vessel auto-commands).
- **Iterative Healing:** If `n` Tentacles hit simultaneously, healing is computed sequentially against updated missing health: `Heal = (MaxHP - CurrentHP) × (1 - 0.95^n)`. Healing applies **after** omnivamp. Because each hit leaves slightly more missing HP when reduced, Grievous Wounds reduces simultaneous multi-tentacle heals slightly less than its nominal percentage.
- **Teleport Deferral (`V25.18`):** Passive spawning pauses during Summoner Teleport's channel and dash and resumes upon arrival so spawn cooldown is not wasted.
- **Multi-Slam Window Quirk:** Because the `0.66s` DR window refreshes on each slam hit, a heavily reduced slam (`25%` damage) landing shortly before a fresh slam can extend the `0.66s` window and cut the next slam from `100%` to `50%`—yielding a net `-25%` damage loss.
- **Structure Exclusions:** Illaoi's passive cannot spawn Tentacles on allied invulnerable structures (Vessels still can), on base gates, or inside the Nexus Obelisk's attack range. When an inhibitor is down, Nexus turrets have only one hardcoded valid spawn spot on each outer side.

---

### Q — Tentacle Smash

| Parameter | Rank 1 | Rank 2 | Rank 3 | Rank 4 | Rank 5 |
|---|---|---|---|---|---|
| **Passive Tentacle Dmg Bonus** | `+10%` | `+15%` | `+20%` | `+25%` | `+30%` |
| **Mana Cost** | `40` | `45` | `50` | `55` | `60` |
| **Cooldown** | `10s` | `9s` | `8s` | `7s` | `6s` |
| **Cast Time** | `0.75s` (all ranks) | | | | |
| **Range (Edge)** | `-52.75` (behind Illaoi) to `+802.75` (in front) — total length `855.5` | | | | |
| **Width (Edge)** | `200` | | | | |
| **Queue Threshold** | `0.5s` | | | | |

- **Targeting & Affects:** Ground Location (clamped to max range); damages all non-structure enemies in the rectangular zone.
- **Active Behavior:** After `0.75s`, slams down a transient Tentacle in front of Illaoi dealing full **Tentacle Slam** damage (including Q's own passive multiplier) and triggering Passive's `5%` missing-HP heal if hitting ≥1 enemy champion or Spirit.
- **Counters / Classification:** Physical Area Damage; not a projectile; blocked by Spell Shields.
- **Edge Cases:**
  - **Self-Root & Buffering:** Locks movement, attacks, Flash/Teleport, and most active items during the `0.75s` cast time. `W` (*Harsh Lesson*) can be activated mid-cast; `E` and `R` buffer. Only interrupted by death (unless protected by Resurrection).
  - **Displacement During Cast:** Fires from Illaoi's position at the *end* of the cast time (hitbox is anchored in front of Illaoi, while the ground indicator stays fixed to cast direction).
  - **Not Affected by R:** *Leap of Faith* does **not** speed up Q's `0.75s` cast time or hide its hitbox.
  - **Counts Toward Multi-Slam DR:** Q's slam counts as a Tentacle slam for Passive's `0.66s` DR window—casting Q into an active W/R multi-tentacle burst can reduce both Q's damage and subsequent wall-tentacle damage.
  - **Fog of War Self-Reveal:** Casting Q reveals Illaoi if an enemy champion is nearby (`V12.6`).

---

### W — Harsh Lesson

| Parameter | Rank 1 | Rank 2 | Rank 3 | Rank 4 | Rank 5 |
|---|---|---|---|---|---|
| **Additional Max-HP Physical Dmg** | `3%` | `3.5%` | `4%` | `4.5%` | `5%` |
| **Bonus AD Ratio on Max-HP Dmg** | `+3.5% per 100 total AD` (all ranks; nerfed from `4%` in `V25.18`) | | | | |
| **Minimum Additional Dmg** | `20` | `30` | `40` | `50` | `60` |
| **Non-Champion Dmg Cap** | `300` (all ranks) | | | | |
| **Mana Cost** | `30` (all ranks) | | | | |
| **Cooldown (Post-Effect)** | `4s` all ranks (`2s` during R; `6s` in LoL Arena) | | | | |
| **Buff Duration** | `6s` | | | | |
| **Bonus Attack Range** | `+225` (total `350` range from `125` base) | | | | |
| **Tentacle Command Radius** | `950` center-range around the struck target | | | | |
| **Cast Time / Queue Threshold** | `None` / `0.5s` | | | | |

- **Targeting & Affects:** Self-targeted empowered basic attack reset (`Auto`). Can hit champions, Spirits, minions, monsters, wards/objects, and turrets (applies minimum flat bonus damage to turrets).
- **Behavior:** Resets Illaoi's basic attack timer and empowers her next attack within `6s`. If the target is beyond normal melee range (`125`) and within `350` range, Illaoi **leaps (dashes)** to them; if already within melee range, she performs an **uncancellable melee strike**. Upon hitting, deals basic attack damage + additional max-HP physical damage and commands all active Tentacles within `950` range of the target to Slam at it.
- **Castable During Other Abilities:** Can be toggled during `Q` and `R` cast times (even with only enough mana for the other spell, since mana deducts at cast-time end). Cannot be cast while pulling a Spirit with `E` (buffers during the pull).
- **Edge Cases — Dual Implementation (Melee vs. Dash):**
  - *Harsh Lesson* is internally two distinct attacks depending on target distance:
    - **Melee Version (`≤125` range):** Uncancellable windup; usable while Grounded or Rooted; still lands if target becomes untargetable mid-windup; does not cancel on target death only on a frame-perfect tick (otherwise cancels without slam); triggers Hail of Blades; allows immediate follow-up spell casts but cannot buffer spells during windup.
    - **Dash Version (`126–350` range):** **No uncancellable windup**—any dash interrupt (knockdown, displacement, or even Illaoi's own Flash) cancels the attack, **consumes the buff, and puts W on cooldown**. Cannot dash while Grounded/Rooted (restricted to melee version). Fails to hit if target turns untargetable, but *does* hit/command slams if target dies mid-dash. Buffers spells during dash windup, has a short post-hit cast delay, and desyncs animation speed from dash travel time when gaining Attack Speed.
  - **Damage Tagging & Vamp:** Base attack is tagged as basic + spell damage; additional max-HP damage is spell damage only (applies Omnivamp/Spell Vamp, **not** Life Steal). Tentacle slams commanded by W share the same *cast instance* as the attack (will not grant extra Conqueror/Electrocute stacks).
  - **Parries (Block / Dodge / Blind):**
    - Melee version: Additional damage blocked by all three; Tentacles slam if *Blocked*, but **not** if *Dodged* or *Blinded (missed)*.
    - Dash version: Tentacles **always** slam even if Blocked, Dodged, or Blinded; additional damage still deals through Block/Dodge, prevented only by Blind.
  - **Spell Shields (`V26.10` / `V26.23`):** Dash version pops enemy spell shields, preventing Tentacle commands while still dealing the additional damage; melee version interactions with spell shields were bug-fixed in `V26.23` after `V26.10` regressions.

---

### E — Test of Spirit

| Parameter | Rank 1 | Rank 2 | Rank 3 | Rank 4 | Rank 5 |
|---|---|---|---|---|---|
| **Damage Transmission** | `25%` | `30%` | `35%` | `40%` | `45%` |
| **Transmission Scaling** | `+8% per 100 total AD` (reaches `100%` at `937.5 / 875 / 812.5 / 750 / 687.5` total AD) | | | | |
| **Mana Cost** | `35` | `40` | `45` | `50` | `55` |
| **Cooldown (On-Cast)** | `16s` | `15s` | `14s` | `13s` | `12s` |
| **Cast Time / Pull Time** | `0.25s` cast time + `0.75s` pull duration (Spirit untargetable during pull) | | | | |
| **Tendril Range / Width / Speed** | `950` center-range / `100` edge-width / `1900` units/s | | | | |
| **Spirit Pull Destination** | `100` units in front of Illaoi (determined at impact) | | | | |
| **Spirit & Tether Duration** | `7.0s` (starts on tendril impact; damaging Illaoi does **not** shorten it since `V9.13`) | | | | |
| **Tether Break Radius** | `1500` edge-range (~`1630` center-to-center vs. 65-radius champ; static visual indicator shows `1700` center-range; checked every `0.05s`) | | | | |
| **Vessel Duration** | `4.0s` (reworked `10s → 3s` in `V25.15`, then `3s → 4s` in `V25.18`) | | | | |
| **Vessel Slow** | `80%` flat slow for `1.5s` (applied when tether return-missile reaches target) | | | | |
| **Auto Tentacle Slam Cadence** | `4.5s` (lvl 1–6) / `4.0s` (lvl 7–12) / `3.5s` (lvl 13+) *(formula: `4 / 3.5 / 3s` + up to `0.5s` check delay; starts at slam start)* | | | | |
| **Vessel Tentacle Separation** | `700` units (`300` units closer than Passive's `1000` radius; no internal spawn lockout since `V25.18`) | | | | |

- **Targeting & Affects:** Line skillshot (`Location`, clamped); stops at the **first enemy unit hit** (blocked by minions, monsters, champions, clones). Only pulls a Spirit if the hit target is an enemy **champion** (or champion clone). Cannot be recast while a Spirit is active.
- **Spirit Mechanics:**
  - Classified as a **clone** with the target's **current** health, armor, and magic resist (levels up if the champion does; cannot be healed or shielded except Summon Aery; immune to Stasis; takes `50%` damage from turrets; awards `25` gold and `0` XP on death).
  - Targetable only by Illaoi's team and neutral monsters (target's allies cannot manually target it, though auto-targeted effects may hit it).
  - While tethered, the target is revealed with **True Sight** plus area sight around them.
  - **Damage Echo Formula:** Pre-mitigation damage dealt to the Spirit × Transmission% → capped at Spirit's current health → reduced by the tethered champion's resistances/modifiers, dealing the same damage type (`Physical`, `Magic`, or `True`). Counts as `proc damage` (does not double-apply on-hit/on-spell effects like Liandry's) and counts as **single-target** for Omnivamp.
- **Vessel Mechanics:**
  - Triggered when the Spirit is **killed** OR the champion **leaves tether range** (does **not** trigger if the `7s` timer expires peacefully).
  - Applies the `80%` `1.5s` slow once the returning tether missile hits and marks the champion as a **Vessel** for `4s` (dispelled early if the Vessel scores a takedown on Illaoi or dies).
  - Vessels continuously spawn Tentacles on nearby walls whenever valid space (`≥700` units from existing Tentacles) is available.
  - Nearby Tentacles (`950` range) autonomously slam the closest Spirit or Vessel (prioritizing **Spirit**).
- **Edge Cases:**
  - **Action Lockout:** Illaoi cannot move, attack, use items/consumables, or Flash while firing and pulling (Q/R buffer; W buffers during pull). If Illaoi dies *before* tendril hits, projectile vanishes; if she dies *after* impact, the Spirit pull still finishes.
  - **Projectile & Shield Rules:** Tendril is blocked by Wind Wall/projectile destruction and Spell Shields. Pull is **not** CC—CC immunity does *not* block it, **except** Morgana's *Black Shield* (special-cased in `V10.1`).
  - **Vessel Slow Missile:** Cannot be blocked by Wind Wall, but **can** be blocked by Spell Shields (blocks slow only, not Vessel mark) or avoided via untargetability (not fired if target is already untargetable when Spirit dies). Fiora's *Riposte* can block becoming a Vessel entirely.
  - **Realm / Special Exceptions:** Mordekaiser's *Realm of Death* breaks the tether without applying Vessel. Sion's *Glory in Death* prevents pulling a Spirit. If no valid space exists at pull destination, the Spirit gets stuck untargetable until expiry.

---

### R — Leap of Faith

| Parameter | Rank 1 | Rank 2 | Rank 3 |
|---|---|---|---|
| **Physical Damage** | `150` | `250` | `350` |
| **Damage Ratio** | `+50% bonus AD` (all ranks) | | |
| **Mana Cost** | `100` (all ranks) | | |
| **Cooldown** | `120s` | `95s` | `70s` |
| **Cast Time** | `0.5s` (Illaoi is **unstoppable / displacement-immune** during leap) | | |
| **Effect Radius** | `500` (center-range around landing position) | | |
| **Buff & Summon Duration** | `8.0s` (+`0.25s` post-buff linger window for non-empowered commands) | | |
| **Max Tentacle Summons** | `6` (`1` per enemy champion, Spirit, or champion clone hit) | | |
| **Tentacle Spawn Distance** | `700` units from Illaoi (or on an intervening natural wall) | | |

- **Targeting & Affects:** Direction (cursor sets facing angle for tentacle geometry; deals AoE physical damage around Illaoi at cast-time end).
- **Enrage Buff (`8.0s`):**
  1. `Harsh Lesson (W)` cooldown is **halved** (`4s → 2s`; `6s → 3s` in Arena).
  2. All Tentacles awakened by Illaoi (pre-existing, R-spawned, and any newly spawning near her) become **untargetable**.
  3. Slam **hitbox indicators are hidden** from enemies.
  4. Tentacles **cannot go dormant**.
  5. Tentacles slam **50% faster** (`0.5s` attack wind-up instead of `1.0s`), followed by a `0.5s` lockout before starting another attack (preserving `1.0s` max attack cadence per tentacle while halving reaction window).
  6. Does **not** affect `Tentacle Smash (Q)`.
- **Exact Hexagonal Spawn Geometry** (relative to Illaoi's facing direction at landing; redirectable via Flash mid-cast):
  - 1+ hit: `0°` (directly ahead) | 2+ hit: `60°` | 3+ hit: `300°` | 4+ hit: `120°` | 5+ hit: `240°` | 6+ hit: `180°` (forms a perfect hexagon in open terrain).
- **Edge Cases:**
  - **Spell Shield:** Blocks R's impact damage, but does **not** prevent that champion from spawning a Tentacle.
  - **Double-Count with Spirit:** Hitting both an enemy champion and their extracted `E` Spirit spawns **2 Tentacles** (and champion clones count too).
  - **Instant W Animation Override Bug:** Using `W` immediately after landing commands Tentacles to start a new slam immediately even if mid-animation; the prior slam still hits invisibly and can cause the same Tentacle to trigger Passive's `0.66s` DR on itself.
  - **Damage Sourcing:** R-spawned Tentacles are sourced from Passive (*Prophet of an Elder God*), not R, so they do not gain ultimate-only amp (e.g., Axiom Arcanist) or stack Spear of Shojin.
  - **Early Death:** If Illaoi dies within `0.25s` of landing, newly spawned R tentacles spawn buffed, but pre-existing tentacles fail to receive the buff.

---

## 2. Tentacle Rules in Depth

| Property | Exact Specification |
|---|---|
| **Pet Classification** | Minion target type (triggers Cho'Gath/Warwick minion passives; ignored by Garen W); **Immune to all CC**; `0` Move Speed |
| **Health & Durability** | `2 HP` (`1` damage per champion basic attack; lifesteal does not apply; untargetable during `2s` spawn and `8s` R buff) |
| **Bounty** | `5` Gold, `0` XP, `0` CS |
| **Hitbox Dimensions** | `927.75` length × `200` width (edge-range rectangle; increased from `800` in `V14.3`) |
| **Command Acquisition Range** | `950` center-range (both `W` commands and `E` Spirit/Vessel auto-commands; unified in `V14.4`) |
| **Slam Wind-up / Telegraph** | `1.0s` normal (`1.00` AS) with visible ground rectangle; `0.5s` during R (+`0.5s` post-slam lockout) with **hidden** hitbox |
| **Vision** | **Blind** (provides no passive sight). Revealed through Fog of War to enemies within `1000` units (and in brush within normal vision). Reveals a ~`200`-radius circle around the targeted spot to allies when beginning a slam. |

### Spawn Conditions & Limits
- **Passive Spawn:** Checks nearest impassable terrain within `1200` units every `18–7s` (static CD, unaffected by Ability Haste). Fails/waits if any existing Tentacle is within `1000` units of the candidate wall spot.
- **Vessel Spawn:** Continuously spawns on nearby impassable terrain around a Vessel whenever a spot is `≥700` units away from existing Tentacles (`300` units tighter than Passive). No internal spawn lockout since `V25.18`.
- **R Spawn:** Ignores terrain requirements and spacing limits—spawns up to `6` Tentacles in open ground `700` units away (clamped to intervening natural walls).
- **Maximum Count:** No hard global cap on Passive/Vessel tentacles—practically bounded by map wall geometry, `1000`/`700`-unit separation radii, and the `30s` dormancy timer. Hard cap of `6` summons per `R` cast.

### Lifetime, Awakening & Dormancy
- **Spawn & Wake:** Emerges over `2.0s` (untargetable), then awakens over `0.25s`.
- **Active Condition:** Remains active as long as **Illaoi or a Vessel** is alive and within `2000` units. *(Note: `V25.15` briefly kept tentacles awake for Spirits alone; this was reverted in `V25.18`.)*
- **Going Dormant:** When neither Illaoi nor a Vessel is alive within `2000` units, a Tentacle finishes any ongoing slam, cancels further queued slams, and becomes dormant. If dormant for **`30` consecutive seconds**, it despawns.
- **Death Leniency:** Tentacles delay dormancy slightly if Illaoi dies while they are spawning, or for `1.5s` after landing `E`, allowing one final slam.
- **Death Mid-Slam:** If an enemy kills a Tentacle while it is mid-slam, it **finishes the slam** and then dies (cannot queue further commands).

### Idle vs. Triggered Slams & Command Queue
- **No Idle Attacks:** Active Tentacles sit idle until triggered by:
  1. **W (*Harsh Lesson*):** Immediate slam command to all active Tentacles within `950` range of the W target. If a Tentacle is inactive when W lands, it still queues the slam if it wakes within `0.5s`.
  2. **E (*Test of Spirit* / *Vessel*):** Automatic periodic command every `4.5 / 4.0 / 3.5s` (levels 1/7/13) toward the closest Spirit or Vessel within `950` range—unless already slamming, plus a `0.25s` post-attack/post-R-lockout delay.
  3. **Q (*Tentacle Smash*):** Summons its own standalone transient Tentacle; does **not** command wall Tentacles.
- **FIFO Command Queue:** Multiple triggers queue in exact order received (e.g., E auto-slam followed by W executes E first, then W). If a queued target dies before the slam starts, the Tentacle still slams the corpse—except when a killed Spirit relocates away ~`<1s` after death, which cancels remaining queued slams.
- **Targeting Priority:** Autonomous `E` slams strictly prioritize the closest **Spirit** over any **Vessel** within `950` range. `W` always directs slams at the struck `W` target.

### Terrain & Map-Change Interactions
- **Valid Surfaces:** Permanent map walls, eligible turrets, and destroyed turret rubble (destroyed turrets remain impassable map terrain).
- **Excluded Surfaces:** Allied invulnerable structures (Illaoi's Passive only; Vessels still spawn on them), base gates, and anything within the Nexus Obelisk's attack range.
- **Elemental Rifts & Map Geometry:** **Mountainous Rift** adds impassable rock walls that become valid Tentacle anchors; **Infernal Rift** burns away walls, removing anchor spots. When Patch `14.1` widened top lane walls, Illaoi's win rate plummeted until `V14.3` buffed Tentacle length from `800 → 925` and command range `800 → 950`.
- **Player-Generated Terrain:** Champion-made walls (Anivia *Crystallize*, Trundle *Pillar of Ice*, Jarvan IV *Cataclysm*, Taliyah *Weaver's Wall*, Ornn *Volcanic Rupture*, Yorick *Dark Procession*) are unit-based terrain rather than static navmesh geometry and behave inconsistently compared to map terrain; `Leap of Faith`'s wall-clamping specifically checks for **natural walls**.

---

## 3. Interaction Catalogue

| Category | Exact Interaction |
|---|---|
| **Spirit Damage Echo & Double-Dipping** | Pre-mitigation damage on Spirit × `25–45% (+8%/100 AD)` → capped at Spirit's current HP → mitigated by Vessel's resistances. **AoE hitting BOTH champion and Spirit** hits the champion directly *plus* echoes Spirit damage (effectively `125–145%+` damage). Pre-mitigation amplifiers (e.g., *Last Stand*, *Elder Burn*, Shadow Assassin passive) apply on both Spirit and Vessel separately, double-amplifying echoed bonus damage; post-mitigation amps (Abyssal Mask, Bloodsong) do not. Simultaneous hits on Spirit + Vessel apply only 1 Black Cleaver stack. |
| **Tentacle Priority** | Auto-slams (`E`) target closest **Spirit** first, then closest **Vessel** within `950` range. `W` commands all Tentacles in `950` range of the W target regardless of active Spirits/Vessels. |
| **Vessel Trigger Matrix** | **Spirit Killed:** `25g`, `0 XP`, Vessel (`4s`) + `80%` `1.5s` slow missile. **Tether Broken (`>1500` edge range):** `0g`, Vessel (`4s`) + `80%` `1.5s` slow missile. **7s Timeout:** Clean expiration—**no** Vessel, **no** slow. |
| **E vs. Minions / Clones** | Minions and monsters block the E tendril completely (stops on first enemy unit). Champion clones (Shaco, LeBlanc, Neeko, Wukong, etc.) *can* have Spirits pulled (`V9.9`). Sion passive cannot. |
| **R Multi-Target & Spirit Scaling** | Spawns `1` Tentacle per enemy champion hit—**Spirits and clones each count as a champion** (up to `6` total). Ideal combo is `E` → `R` (spawning ≥2 Tentacles even in a 1v1!) → spam `2s` CD `W`. Flash during `0.5s` R leap repositions both impact and hexagon orientation. |
| **R Buff & W Synergy** | During `8s` R: W CD `4s → 2s`; Tentacles untargetable, no dormancy, hidden hitboxes, `0.5s` slam (+`0.5s` lockout). `Q` is unaffected. |
| **Q Passive Multiplier** | Multiplicatively boosts **all** Tentacle slams (`+10/15/20/25/30%`) across Passive, Vessel, R, and Q itself. |
| **Tentacle Healing** | `5%` missing HP per Tentacle hitting ≥1 enemy champion or Spirit. Hitting 3 champions with *1* Tentacle heals **once** (`5%`); hitting 1 champion with *3* Tentacles simultaneously heals **3 times iteratively** (`1 - 0.95^3 ≈ 14.26%` missing HP). |
| **Stealth & Vision** | `E` tether grants **True Sight** + area sight while active. Stealthed Vessels still spawn wall Tentacles and trigger auto-slams that reveal a ~`200`-radius spot to Illaoi's team. Tentacles within `1000` units reveal through FoW; `Q` and `E` self-reveal Illaoi near enemy champions. |
| **Untargetability, Stasis & Realms** | Untargetability does not clear an active Spirit or tether, but prevents the Vessel slow missile from firing/hitting (homing-missile destruction). Spirit is immune to Stasis (Bard R). Melee W hits through untargetability; dash W fizzles. Mordekaiser *Realm of Death* breaks E tether without applying Vessel and separates Illaoi from tentacles in the other realm (`V25.09` prevents cross-realm damage). |
| **Spell Shields & CC Immunity** | Spell Shield blocks: `E` tendril, Vessel `80%` slow (not Vessel mark), `Q` and **all simultaneous Tentacle slams with a single shield**, and `R` damage (not `R` tentacle spawns). Generic CC immunity does **not** block E pull; Morgana *Black Shield* is special-cased to block it. Fiora *Riposte* can block becoming a Vessel. |

---

## 4. Design Pillars, Counterplay & Power Gating

### Core Design Pillars
1. **The "Set-Up Queen" (Territorial Zone Control):** Per Riot's *Champion Insights*, Illaoi is uniquely defined among Juggernauts by settling into an area and growing exponentially stronger over time. Her power belongs to the *ground she owns*, not her mobile body.
2. **Anti-Engage / Counter-Puncher:** Rather than initiating fights, she dares enemies to dive into her setup. The harder opponents commit into her space, the more Tentacles overlap and the more missing-HP healing she generates.
3. **Terrain Dependence:** Walls and chokepoints dictate her combat viability. A corridor with two opposing walls is a killbox; open ground strips away her passive multiplier until she spends `R`.
4. **The 1vX Outnumbering Fantasy:** Riot built independent Tentacles so *"Illaoi players would never feel alone in-game, while Illaoi's enemies would always feel outnumbered against her, even 1v1."* `R` literally scales her lethality with the number of enemies ganking her.
5. **The Spirit Duel (Forced Positional Dilemma):** `E` breaks the traditional melee-vs-ranged stalemate without giving Illaoi mobility. Ripping out a Spirit forces a sharp choice: contest her in melee range, or flee the tether and pay the Vessel/slow tax.

### Counterplay
- **Dodge or Bodyblock `E`:** Missing `Test of Spirit` removes her ranged access, double-dip AoE damage, extra `R` Tentacle, and Vessel pressure.
- **Disengage Her Ultimate ("Walk Away from R"):** She has zero hard CC and only a short conditional `W` hop. Baiting `R` and stepping out for `8s` neutralizes her peak power completely.
- **Clear Tentacles & Fight Off-Walls:** Each Tentacle dies in `2` auto-attacks (`5g`) when Illaoi cannot punish; dragging fights into open space cuts her DPS and healing drastically.
- **Perpendicular Dodging:** Standard `1.0s` slams and `0.75s` Q wind-ups are narrow (`200`-width) rectangles that reward sharp lateral sidesteps.
- **Kiting, Displace & Anti-Heal:** Ranged DPS, knockbacks (Janna/Vayne/Ziggs archetype), burst before slams connect, and Grievous Wounds counter her low mobility and healing loop.

### Strengths & Weaknesses
- **Strengths:** Elite 1v2/1v3 anti-engage, massive AoE zone control around stationary objectives, high sustain in prolonged brawls, oppressive punish against immobile melee champions, strong waveclear/split-push pressure.
- **Weaknesses:** Zero hard CC, almost no gap-close/escape (`350` conditional W dash only), heavy self-roots during Q/E/R casts, feast-or-famine reliance on landing `E`, vulnerable to ranged kiting, disengages, and repositioning fights away from her prepped walls.

### How Her Power Is Gated
1. **Setup Time & Spacing Gate:** `18–7s` passive CD + `2s` emerge + `1000`-unit separation prevents instant wall-spamming on arrival.
2. **Skillshot Access Gate (`E`):** Her highest damage and healing patterns require landing a single linear projectile blocked by minions.
3. **Self-Root & Telegraph Gate:** Every major cast (`Q` `0.75s`, `E` `0.25s + 0.75s`, `R` `0.5s`) roots Illaoi in place, exposing her to skillshots and burst while telegraphing slam zones (`1.0s`).
4. **Agency / Disengage Gate:** No hard CC guarantees opponents always retain agency to leave her ultimate zone.
5. **Diminishing Returns & Heal-Per-Tentacle Gate:** `50%` / `75%` multi-slam DR within `0.66s` caps simultaneous burst so overlapping tentacles reward staggered combos (`E` → `W` → `Q` → `W`) rather than instant 1-frame deletions.

---

## 5. Translation Notes for a Top-Down WASD Skillshot Arena Brawler

*Target context: No minions, small arenas with pillars and perimeter walls, 2v2/3v3, ~90-second rounds, Energy meter with EX empowered abilities, Ultimate costing 100 Energy.*

### What Maps Cleanly (Core to Preserve)
- **Wall/Pillar-Anchored Zone Control:** Small arenas with central pillars and perimeter walls are *better* for Illaoi's fantasy than Summoner's Rift (no awkward lane-widening issues like Patch 14.1). Pillars let her turn neutral center control (e.g., Arena Orb / Rune) into a fortified nest.
- **Telegraphed Rectangular Slams vs. WASD Dodging:** Dodging narrow linear telegraphs with WASD feels responsive, skill-expressive, and fair—allowing crisper telegraph timings (e.g., `~0.65–0.85s` normal, `~0.4–0.5s` enraged) than LoL's `1.0s`.
- **Spirit Extraction as a Space-Control Hook:** Pulling a stationary Spirit creates an iconic Battlerite-style tactical dilemma in 2v2/3v3: the tethered target must choose between conceding space or brawling in the nest, while allies can peel, shield, or bodyblock—giving a slow juggernaut meaningful reach against ranged foes without unconditional mobility.
- **Command-Triggered Slams + 100-Energy Ultimate:** A short directional leap/slam (Space / M2) commanding nearby wall summons, paired with a **100-Energy** unstoppable slam that spawns an enraged ring of untargetable summons, maps cleanly onto an arena brawler's kit structure.
- **Missing-HP Sustain on Champion Hits (Tuned Down):** Rewards brawling inside her own zone. *Important benchmark:* Riot's own official LoL Arena mode had to halve her passive heal (`5% → 2.5%` missing HP) and raise W CD (`4s → 6s`) because continuous arena skirmishing lets full-strength missing-HP sustain snowball out of control.
- **EX Abilities Solve Her Feast-or-Famine Kit:** Spending `25–50` Energy on EX variants naturally covers her rigid LoL failure modes without breaking her juggernaut identity (e.g., an **EX-Q** that spawns/anchors a temporary freestanding summon in open ground, or an **EX-E** with wider hitbox / brief root / instant slam trigger when enemies refuse to engage into walls).

### What Breaks or Requires Redesign (and Why)
- **Minion Dependency & `E` Bodyblocking:** With **no minions**, a fast `950`-range linear `E` loses its primary lane counterplay. It must be balanced around open sightlines (shorter range, clearer wind-up, slower projectile, blocked by arena pillars, or counterable by directional shields/Counters/i-frames). Waveclear and turret-trapping loops vanish entirely.
- **`18–7s` Passive Setup & `30s` Dormancy in ~90s Rounds:** Waiting 18s per summon is glacial in a 90s round, and 30s dormancy rarely matters on a small map. Replace slow passive trickle with faster charge-based/cooldown spawning (e.g., `6–9s`, starting with `1–2` charges or active wall-placement), and account for **shrinking sudden-death rings**: once perimeter walls fall outside the safe zone, she needs either central pillars or an active/EX/R way to place ground-anchored summons so she isn't useless in sudden death.
- **`7s` Spirit + `4s` Vessel + `80%` Slow Pacing:** In fast arena rounds, a `7s` Spirit dummy plus `4s` of auto-spawning Vessel tentacles drags on far too long, and an `80%` `1.5s` slow is virtually a death sentence in WASD skillshot combat (even Riot cut Vessel from `10s → 4s` in `V25.15`/`V25.18` due to frustration). Compress Spirit duration (`~3–4s`), use a gentler/decaying slow or brief snare, and make Vessel payoff short and readable (e.g., 1–2 guaranteed threat beats rather than prolonged passive harassment).
- **Point-and-Click `W` & Auto-Attack `2 HP` Tentacles:** Without right-click auto-attacks, `W` must become a directional lunge/slam skillshot, and Tentacles need clean skillshot-friendly destructibility (either a small HP bar like `30–45 HP` or a `2–3` hit counter from M1s/abilities, avoiding accidental instant deletion from incidental AoE splash).
- **Small Team Sizes (`2v2` / `3v3`) vs. `R` Scaling:** In 2v2 (and 1v1 end-of-round clutches), spawning strictly `1` summon per champion hit caps `R` at `1–2` spawns (`2–3` with Spirit), feeling weak for a `100`-Energy ultimate. Give `R` a **base minimum floor** (e.g., `2 base + 1 per additional enemy/Spirit hit`, capped at `4–5`).
- **Hidden Hitboxes During `R`:** Hiding slam indicators during `R` violates readability expectations in a precision WASD brawler. Keep clear ground telegraphs during Ultimate and generate pressure via faster wind-up and overlapping geometry instead.
- **Mana, Gold, Level Scaling & Legacy LoL Quirks:** Remove mana costs and Spirit/tentacle gold bounties; instead tie Tentacle hits and Spirit damage into **Energy generation** (building toward EX/Ult). Avoid LoL's implementation traps: unify `W` into one clean ability (no melee-vs-dash divergence), use clean post-cap echo damage math, and replace Illaoi's refreshing `0.66s` DR window with non-self-sabotaging multi-hit diminishing returns (e.g., fixed per-wave DR or brief non-refreshing immunity window).
