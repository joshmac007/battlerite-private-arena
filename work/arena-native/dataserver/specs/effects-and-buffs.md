# Effects, buffs and modification stacking (gameplay version 410)

Goal: the shared rules that read the effect vocabulary, so one implementation serves all champions. Every rule carries a status:
**verified** (N observations, residual stated), **inferred** (fits, alternative not excluded), **unknown** (not observable, or measured and unexplained).

## 0. Evidence and method

- Retail data: `templates/DumpGameplay.exe` -> `Gameplay.go.bin` JSON (1685 champion objects; 711 rows inherit `Buff` id 40). Inheritance resolved with `tools/cast/gp_model.py`.
- Replays: the four usable v410 files `261124-053721`, `261124-055058`, `261124-060238` (private matches) and `261126-032744` (training). `261128-*` are 149-byte or empty files. World clock: 33.54 ms per tick on average (steps 33/34/35 ms, so 30 Hz with stamp jitter).
- Decoding: `DataHost.Net.dll` `ReplayWorld`, via `tools/effects/EffectsDump.cs` (writes one JSONL line per entry of Character-like, buff-like and Health-bearing entities: changed fields only plus the transform x/y). Analysis is Python in `tools/effects/` (`fx.py` loader, one script per rule). Rebuild everything with `tools/effects/run_all.ps1`.
- Bool and quantisation notes: Float states are sent truncated to the field precision (MovementSpeed 0.01); bools arrive as 0/1. A buff entity's synced fields are `Target, Owner, AbilityType, Duration, Stacks, Team, ServerCreateTime` plus a few per-type ones (`SlowFactor` on `Slow`). Everything else a buff reads (factors, damage, ticks) is a data constant and is **not on the wire**, so rules below that touch those need the constants.

## 1. Modification stacking

### 1.1 The folding function is in the client (STATIC, plus a probe that runs the real code)

Location: `#vNb.#AZb` (the state system, `GameClient.#b`'s `StateSystem`) in `MergedUnity.dll`.

- `#AZb.#wYb(ModificationId head, GameValue baseValue)` is `GetCalculatedValue`. It starts from the **state's base value** and walks the modification linked list for that state, calling `#kYb(ref cur, StackType, modValue, baseValue)` for each node; a failed combine only logs and is skipped. `#vNb.#of::Get` returns the calculated value, `BaseValue` is stored separately (`#SXb`).
- **Order**: nodes are inserted by `#EYb` via `StunShared.LinkedNodes.AddSorted(... key = the Int32 argument of Apply/ApplyModification ...)`. `FindOrderedLocation` stops at the first node whose key is **greater** than the new key, so the list is **ascending by that integer priority, FIFO among equal priorities**. All 475 client call sites of `#pcc.#Jcc.Apply` (131 scripts, `tools/effects/apply_sites.py`) pass priority 0 (Set 288, Multiplicative 112, Additive 16, 58 not classified by the heuristic), so client-side order is application order.
- **`#kYb` StackType switch** (confirmed with `DumpSwitch.exe`: targets 0..5 are Additive, Multiplicative, MultiplicativeBaseAdd, Set, SetMax, SetMin):

| StackType | Effect on `cur` (value `v`, state base `b`) | Source |
|---|---|---|
| Additive | `cur += v` (`GameValue.TryAdd`, converts `v` to `cur`'s type) | IL |
| Multiplicative | `cur *= v` (`GameValue.Multiply`). Special case: Int `cur` times Float `v` gives `ceil(cur*v)` as Int | IL |
| MultiplicativeBaseAdd | `cur += b * v` (Float only; any other type logs an error and refuses). `b` is the state's base value, not `cur` | IL + probe |
| Set | `cur = v` | IL |
| SetMax | `cur = max(cur, v)` | IL |
| SetMin | `cur = min(cur, v)` | IL |

  FlagsContainer values (GameValueType 18) are different: only Set, SetMax, SetMin act (SetMax/SetMin are `FlagsContainer.SetMax/SetMin`); Additive, Multiplicative and MultiplicativeBaseAdd are silently no-ops returning true.
- Value storage: after every change (`#EYb` apply, `#iYb` SetValue, `#jYb` remove) the calculated value is recomputed from the base and written to the calculated-values array. The `AutoRemove` component (`AutoRemoveModifications`, `AutoRemoveListeners` lists) is how an object's modifications are removed when it dies (inferred from the state names, not traced).
- **Probe** `tools/effects/FoldProbe.cs` (`bin/FoldProbe.exe`): calls the real `#kYb` through reflection on an uninitialised `#AZb` (the Float path touches no instance state). 6 StackTypes x 2000 random float cases: **0 mismatches** with the table above. Worked outputs: Multiplicative 0.9 then 0.75 on 4.1 gives 2.7675; MultiplicativeBaseAdd +0.1 then -0.25 on base 4.1 gives 3.485; `Set(5.2)` then `*0.5` gives 2.6 but `*0.5` then `Set(5.2)` gives 5.2.
- Not found in the client: any server-side logic that chooses StackType, priority and value for haste/slow/damage buffs. Client scripts for Slow, Haste, GradualSlow, Fortify, Empower, Immobilize, Silence, BlindDebuff, SpellBlock, Weaken are 8-IL presentation stubs (`Effect, EffectState` only). The server decides and the wire carries only the calculated MovementSpeed.

### 1.2 What the replays say the server applies to MovementSpeed (verified)

`tools/effects/movespeed2.py`, `slow_models.py`, `quant.py`, `combos.py`, `haste_check.py`, `order_check.py`. Character `MovementSpeed` (synced, calculated) is compared with the buffs active on it, on ticks where the character is not casting or post-casting and not mounted. Base speed = the character's modal speed with no buff active (3.75 default; Swordmaster/Ravener 4.1, Thorn 4.0, Astronomer/Paladin 3.9).

| Rule | Status |
|---|---|
| `Slow` buff: speed = `base * (1 - SlowFactor)` with `SlowFactor` read from the buff's synced field | **verified**, 1512 ticks, exact in 1512/1512 when computed in double and quantised as `floor(x*100+1e-9)/100` (float32 arithmetic gives only 1349 exact; the rest are 1 quantum off, so use double) |
| Two or three simultaneous slows multiply: Ignite (x0.9) with Slow 0.25 on 4.1 gives 2.76 (= 4.1*0.9*0.75; additive would be 2.66, max-slow 3.07) | **verified**, 120/120 for two, 2/2 for three; add/max/MBA models fail 0/120 |
| Slow and Ignite combine independent of which spawned first | **verified**, 83/83 (74 Ignite first, 9 Slow first) |
| Haste mixed with Ignite is additive in percent: Aegis of Valor (`HasteFactor` 0.25) alone x1.25 (225 ticks), with Ignite 3.9*(1+0.25-0.1)=4.485 truncated to 4.48 (observed 4.48, 71/71) while multiplicative would give 4.39 | **verified** (71 ticks, one champion). Consistent unified model: MultiplicativeBaseAdd entries (haste, Ignite) fold first, Multiplicative entries (Slow) after; spawn order is irrelevant, so priority classes, not FIFO, separate them | inferred (model), verified (the two outcomes) |
| `HasteFactor h` gives `x(1+h)`: OtherSideBuff 0.4 gives 1.4 (402 ticks, bases 3.75 and 4.1), SpiritualWindBuff 1.4 (534 ticks) | **verified** |
| Fixed speed buffs: DireThornsChannel `SpeedFactor` 0.65 gives x0.65 (278 ticks); FireStormWildfireChannel gives 0.0 (1478 ticks); Panic gives x1.3 on Thorn/x1.2 on others (data constant not located) | verified outcome; mechanism for Panic unknown |
| MountBuff sets speed to `MountSpeed` 5.2 regardless of base (3.75 / 3.9 / 4.0 / 4.1 all give 5.2) | **verified** (Set semantics, ~20k ticks across all champions) |
| Stun, Immobilize, Weaken, Blind, Silence-like CC do **not** change MovementSpeed (ratio 1.00 in 349 Stun ticks, 793 Weaken ticks); movement is blocked by state flags (section 3.1) | verified |
| Ability-driven speed changes while casting (`MoveSpeedFractionCasting/Duration/InDuration/OutDuration` constants, 0.35 on Fireball) and the ArenaInventoryManager mount flow | unknown (casting ticks excluded here; not fitted) |
| GradualSlow / GradualHaste ramp shape (`ModificationId` state plus `SlowFactor` const 1) | unknown (speed sweeps 0.34 to 1.0 but the ramp function is not fitted) |
| FrostDebuff, CripplingGoo, ElectricShield+Ignite 0.67 | unknown / bespoke (ElectricShield 0.675 = 0.9*0.75 suggests an own slow) |

Implementation consequence: implement `StateTable`-style `Base`, `List<Modification{id, stackType, value, priority}>` and the retail fold exactly; give every speed buff one Modification on `MovementSpeed` with its documented StackType; quantise to the field precision by truncation on write. Choice of StackType per buff: Slow = Multiplicative `(1-SlowFactor)`, HasteFactor and Ignite-like = MultiplicativeBaseAdd (`+h`, `-0.1`), mount = Set. Other factors (`WeakenFactor`, `DamageReduction`, `FortifyFactor`, damage/heal factors) are **unknown**: their targets are not synced states on the wire (they act inside damage resolution), so they cannot be measured from MovementSpeed; see 4.

## 2. Buff lifecycle

Template `Buff` id 40 (components `CCBar`, `BaseObject`, `Age`, `AutoRemove`). Synced states: `Target, Duration, Stacks, HealthChangedState, DamageTaken`; wire adds `Owner, Team, ServerCreateTime, AbilityType`. Constants: `MaxStacks` (1 in 676/711 rows), `MaxPerOwnerOnTarget` (1 in 683, 5 in 17 recast buffs, 0 in 8), `MaxOnTarget` (0 in 707), `DestroyAfterDuration` (true by default), `CanBeDispelled` (true in 221/711), `Level` (1 in 687), `ResistanceTypeFlag`, `ShowInBuffBar`. `Ticks` (id 1094075288): `TickCount, Duration, TickCurve, TickOnImpact, DestroyAfterTicks, TickEndlessTime`; states `TicksDone, PreviousAge, CurrentTriggerValue`. `Ignite` additionally declares `WasReapplied` (not on the wire).

| # | Rule | Status |
|---|---|---|
| B1 | Application: a buff is an entity spawned with `Target`, `Owner`, `AbilityType` (the source Ability row), `Duration` (total seconds), `ServerCreateTime` (game seconds, equals world ms/1000 to 0.01). Spawn entry is often sent twice in consecutive ticks (full resend) | verified |
| B2 | Expiry: with `DestroyAfterDuration` the entity is removed on the first tick with age >= `Duration`; lifetime in ticks = `30*Duration` (+/-1). Stun 68/70 residual 0, Immobilize 20/21, GlacialPrism 44/52, ElectricShield 30/36, Weaken 46/52 residual -1, Knockback 303/410 residual 0 and 86 at +1. Natural-end lifetime in ms / `Duration`: median 1.007 to 1.019 (min 1.004, max 1.022, n=135). Early removal (3-15 percent per type) comes from other causes, unclassified | verified (length); early-removal causes unknown |
| B2b | Expiry of `DestroyAfterDuration = False` buffs (2026-11-30): every spawn of such a buff across ClientReplays, `data/replays-archive` and `Old 9` was surveyed. A buff that no other mechanism owns ends at its synced `Duration` or earlier, never systematically later: RabbitFormBuff 18/18 at Duration; HealingWaveChannel 363 at Duration / 12 early / 0 late; HealingPotionBuff 724/287/0; GlacialPrism 552/78/26; MirrorImage 190/83/46; ThePrestige 35/17/43; FireStorm*Channel 492/98/0. The late cases are explained by Duration being extended after spawn. The flag means "another owner may end it first". Owners: travel/dash buffs (Movement), `RecastBuff` (Cast windows), `Channeling` (the channel), meter buffs (`MaxFrost`), and Ticks with `DestroyAfterTicks`. Rule `BuffDef.ExpireAtDuration` = DestroyAfterDuration OR not owned by any of these. Before this, the sim never removed such buffs; live Zander drills showed RabbitFormBuff, ThePrestige and MindgameIllusion2 staying until the drill reset. EffectsGate and all 28 kit gates are unchanged (before/after run) | verified |
| B3 | Duration source: spawned `Duration` equals the buff row's own `Duration` constant for most buffs (e.g. Ignite 128/128, HealingPotionBuff 63/63, Parry 28/28), otherwise a constant of the **applying spell object** named by CC kind: Weaken = `WeakenDuration` (52/52), Knockback = `KnockbackDuration` (282/410 in the ability folder; the remaining 128 are not explained by any constant of that folder), Stun = `StunDuration` (33) / `BuffDuration` (20) / `DebuffDuration` (10), Panic = `PanicDuration`/`PanicBlockDuration` (46/46), LunarStrikePetrify = `DebuffDuration` (34/34), SpringBuff = `HasteDuration` (33/33), Slow = `SlowDuration` (23)/`DebuffDuration` (12), GradualSlow = `BuffDuration` (36). Spell objects name the duration constant; the buff template only holds the value | verified (counts shown, `vocab_duration.py`) |
| B4 | Reapply by replacement: when `MaxPerOwnerOnTarget` is 1 a new application spawns a **new entity** and the old one (same Target, Owner, type) is removed **in the same tick**. Counts of spawns that replaced a live instance: Slow 127/197, SpiritLink 146/190, HeartsBuff 131/170, Ignite 71/128, Barbs 26/67, HealingPotionBuff 20/63, ElectricShieldSecondary 10/59, ToxicBoltDebuff 8/34. Maximum concurrent same-type buffs on one target is 1 for every type except Slow (2, two different owners, 3 cases) and Knockback (2, `MaxPerOwnerOnTarget` 0). Same-owner overlap occurred only for Knockback (1) | verified (`buff_reapply.py`) |
| B5 | Reapply in place (a different group of buffs): the same entity's synced `Duration` increases by exactly the time elapsed since its previous value: `Duration' = Duration + elapsed`, i.e. the remaining time is restored. SoulBind 78/78 (residual -0.009..+0.009 s), Knockback 58/58 (-0.005..+0.007), Slow 20/21. Which of B4 or B5 a type uses is per-type script behaviour (unknown rule) | verified (effect); selector unknown |
| B6 | Stacks: `Stacks` defaults to 1 and is not sent. A stack increase is a **replacement** (B4) whose new instance carries `Stacks` = old + 1 and a restarted `Duration` (Static, 12 observations: 2 then 3, `Duration` 3.0 each time). Cap = `MaxStacks`. Data: `Static MaxStacks` is 0, observed max 3; other stacking buffs (24 rows with 4, 5 with 3) not observed | inferred (one buff type); cap semantics of MaxStacks 0 unknown |
| B7 | Tick schedule (`Ticks`): damage/heal events land at the tick boundary nearest `k * Duration/TickCount` (TickOnImpact false: k = 1..TickCount; Barbs/Toxic/Hearts offsets 29,58,88,117 ticks for Duration 4, TickCount 4) or `k * Duration/(TickCount-1)` with a first tick at spawn when `TickOnImpact` is true (Ignite, Duration 4.5, TickCount 4: offsets 0-1, 44, 88, 132 ticks). Measured offsets are about 1.5-2 percent short of nominal (29.35 ticks per second of nominal interval), unexplained: likely the Age clock accumulating a different dt, or Health being observed a tick after the event | inferred; first-tick timing for TickOnImpact verified (Ignite: 78 health drops at offset 0 or 1 across 47 full-length instances); the 2 percent is unknown |
| B8 | Tick magnitude: the per-tick drop equals the object's `Damage` for Ignite (2.0, 124 events) but equals `Damage/TickCount` for Barbs (`Damage` 6 gives 1.5, 59 events); so per-buff scripts decide, not the Ticks component | verified (two buffs), rule unknown |
| B9 | Dispel: `DispelLevel` appears on 48 objects (46 of them 4), `CanBeDispelled` true on 221 buffs, buff `Level` 1 (687 rows) 10 (17) 5 (4) 100 (2). Early removals are visible but cannot be attributed to a dispel in these replays | unknown (data seen, no event evidence) |
| B10 | Buff resistance: `BuffResistanceFlags/Value` (58 + 38 objects; value is always 5). Naive rule "while buff X with flags F is on, no buff whose `ResistanceTypeFlag` intersects F spawns" is **contradicted** (18 spawns inside F against 18 outside, e.g. ThePrestige and GradualSlow 6 times), so flags are not a simple category block (maybe a level compare against `Level` or an ability-type filter) | unknown |

### 2.1 Buff applications: recipient, trigger, duration constant (2026-11-29, `Effects/Applications.cs`)

`BuffCatalog.ApplicationsFor(RetailType source)` returns one `BuffApplication` per GameObjectTypeId constant of the source that names a Buff descendant (Templates defaults and Upgrade*/Parent*/FFA* excluded): `{BuffType, Recipient (HitTarget, HitAlly, Owner, AreaEnemies, AreaAllies, AreaOccupants, CarrierTarget, HitAllyAndOwner), Trigger (OnHit, OnLand, OnSpawn, OnPulse, OnExpire, OnCast, OnTargetCast, OnThreshold), Condition (Always, TargetHasBuff, Escalation, Reference, NotAnApplication, Conditional), DurationFrom/DurationConst, MagnitudeConsts, Rule}`. Rules A1-A9 are in the file header. Validated by EffectsGate `buffApplications` (source of each observed spawn = nearest entity whose row names the buff in any constant, so attribution does not depend on the rules):

| Measure (2,954 buff spawns on characters with a data source; 839 more have none: AstralBuff's Slow pulses, ability self-buffs without a constant, rites, environment) | Rules | MatchSim heuristic |
|---|---|---|
| recipient correct | 97.3% | 88.7% |
| Duration correct | 90.0% (67 of the fails are distance-scaled Knockback) | 81.0% |
| both | **87.5%** | 74.8% |
| co-application precision (other unconditional applications of the same source/recipient also observed on that target) | 90.0% of 1,838 | 71.9% of 1,924 |
| unconditional constants never observed (sources with >= 10 spawns) | 34 | 48 |

Verified classes: `ResistanceBuff`/`ResistingBuff`/`ResistedType` are immunity relations, not applications (Frozen observed only from Avalanche.DebuffType 5, ColdSnapThrow.DebuffType2 3, FrostDebuff.DebuffType 1; never from ColdSnapArea/Snowboard ResistanceBuff); IceLance.StunDebuffType is an escalation of FrostDebuff (0 Frozen in 24 IceLance FrostDebuff applications, 63 IceLance spawns); bare-name constants on hit objects are references (BashCombo/Second/Third `SpringBuff`, `StaticBuff`, `ShockVaultBuff`, `LightningSpeedBuff`, `SpringSpell`: 0 spawns in 187 BashCombo spawns; SpringBuff 33/33 self from Spring.HasteType with HasteDuration); `Reapply*` needs the buff already on the target (Fireball/FireballSecond.ReapplyBuff -> Ignite: 27/28 with an Ignite present); SpellPanic-type carriers take `SpellBlockBuffDuration` (0.5) of SpiritRift/SoulDrain and the Panic they trigger on the target's cast takes the carrier applier's `PanicBlockDuration` (2); SheepTrickDebuff Duration = SheepTrick.Duration (2.2, 11/11); FrostDebuff (meter, DestroyAfterDuration False) spawns with Duration = MaxFrost (83/83); DestroyAfterDuration-False buffs of a Channeling source spawn with Duration 0 (AstralBuff 39, AstralSelfBuff 17).

B11 DestroyOnDamage: a buff with `DestroyOnDamage` is removed when the damage its target took since spawn reaches `DamageTreshhold` (`BuffSystem.OnDamage`, called by `DamageResolver.Apply`). SheepTrickDebuff (20): breaks at 24/40/44 damage, survives 16 (expiry gate: 8/11 exact, was 7/11; 1 predicted break not observed). Status: inferred (one buff type).

`TravelBuff` (282682464) and `Dash` (1976537500): both own the same shape of data, `PositionCurve`, `Duration`, `PreWaitTime/PostWaitTime`, a set of `...ModId` modification-id states (Invulnerable, Unhittable, Immaterial, HudInvisible, CollisionFlags, IsTravelling, MovementImpaired, RotationLock, ModelRotation ...) and `StartPosition/TargetPosition`. The client scripts (`#f.#tt` 700 IL, `#f.#nd` 894 IL) apply those modifications with **Set, priority 0** (the 288 Set sites), so on the server the same pattern can be generic: for each `ModId` state, one Set modification on the corresponding Character state (`IsUnHitable`, `IsImmaterial`, `IsMovementImpaired`, `CollisionFlags`, ...) added at spawn and removed with the buff (AutoRemove). Evidence for the effect is the Character flags during the buff: see per-ability reports in `outputs/`; not re-measured here. `RecastBuff` (13 direct, 84 observed): `MaxPerOwnerOnTarget` 5, `DestroyAfterDuration` false; lifetimes end at recast or at the ability's own timer (median life/Duration 0.41), driven by the Ability, unknown rule.

## 3. CC, shields, CC bar

### 3.1 CC categories are state flags on the Character (verified, `cc_flags_state.py`, 204 891 baseline ticks)

| Buff on Character | IsMovementImpaired | IsInterrupted | IsRotationImpaired |
|---|---|---|---|
| none (baseline: casting, round phases, etc.) | 0.16 | 0.16 | 0.08 |
| Stun, LunarStrikePetrify (Petrify), Frozen, FlyingStun | 1.00 | 1.00 | 1.00 |
| Immobilize | 1.00 | 0.15 | 0.15 |
| Knockback | 1.00 | 0.35 | 0.32 |
| Panic, SheepTrickDebuff (fear / polymorph) | 0.05 / 0.21 | 1.00 | 0.02 / 0.21 |
| Slow, GradualSlow, Weaken, Blind, Ignite | baseline | baseline | baseline |

So: stun and petrify = all three flags; root (Immobilize) and Knockback = `IsMovementImpaired`; fear and sheep = `IsInterrupted` only; slow, weaken, blind and DoTs add no flags. The flag is a Set-style modification on the Character state while the buff lives (inferred from Dash/Travel client pattern; the set of flags per CC is verified). Silence and SpellBlock: no instance in the four replays that isolates them (unknown).

### 3.2 Constant classification (data, `cc_flags.py`)

`ResistanceTypeFlag` is a per-category bit mask on each buff: 1 stun-like (20 rows), 2 knockback (23), 4 slow and root (16), 8 weaken-class (4), 16 spellblock/panicblock (8), 32 beneficial (11), 64 damage-over-time (20), 128 fear (5), 256 silence (3), 512 transform (5), 1024 environmental (11), 2048 control charge (4), 4096 blind (5), 8192 travel (82), 16384 airborne (10), 0 for 474 rows. Names are inferred from member buffs. `CCBarType` is the separate display category (Slow 6, DoT 7, Blind 8, Panic 9, Recast 11, Fortify/Empower 15, Immobilize 20, Petrify 21, SpellBlock 23, Silence 24). `ControlFactor` (Stun 10, Immobilize 4, Slow 4, SpellBlock 6, Silence 6, GradualSlow 2, Knockback 1, Petrify 10) feeds the scoreboard `Control` stat (not verified).

### 3.3 Shield absorb order (`health_shield.py`, `shield_viol.py`, `shield_bypass.py`)

| Rule | Status |
|---|---|
| Direct damage hits `Shield` first and carries over into `Health` only when the shield is exhausted: 274 events with shield reduced and health untouched; 85 events with shield to 0 and health dropping the same tick (35 where the health drop is at least the old shield) | verified (359 events, no counterexample among non-periodic hits) |
| Periodic damage from buffs bypasses Shield: 40 of 125 health-drop-with-shield events (sizes 2.7: 19, 3.0: 13, 2.0: 5, 1.0: 3), 30 under EntanglingRootsBuff, 10 under Barbs/Frozen | inferred (attribution by active buff) |
| Shield value is its own state (`Shield`, synced), values in kits 12-50 (`ShieldAmount` 35 objects, `ShieldValue` 13); shield expiry removes it without damage | inferred (`ShieldAmount` = applied value not separately fitted) |
| Character scoreboard `Damage` stat rises with victim health+shield loss: equal (<0.05) on 1519 of 2362 ticks, stat larger on 753 (overkill or absorbed-by-immunity), smaller on 90 | verified partially (relation holds, exact definition unknown) |

### 3.4 CCBar component

`CCBar` (id 327522293, on 817 objects): constants `CCBarType` (display category above), `CCBarPriority` (1..6, display ordering only: Slow 2, Immobilize 3, RecastBuff 4, Silence/Blind 5, Petrify/Panic 6), `ShowCCBar`, `CCBarShowOnlyOwner/Local`; states `CCBarIsDisabled`, `OverrideCCBarName`. It is presentation. Unknown whether the server reads it for anything else. Implement as data-only: always include the two states in the spawn entry.

## 4. Effect vocabulary semantics

| Constant | What it does | Status |
|---|---|---|
| `Damage` | Health (after Shield) lost by the victim per application; Ticks buffs apply it per tick or `Damage/TickCount` (B8). Target sees it as Health delta; attacker's scoreboard `Damage` rises | verified in outline (3.3); per-hit exact match not measured because hits are not attributed |
| `EnergyGain` | Attacker's `Energy` rises by exactly the hitting object's `EnergyGain` in the tick its `Damage` stat rises: 92 to 98 percent of rise ticks equal a kit `EnergyGain` constant (Astronomer 164/172 equal 5, Igniter 6 124 and 5 29 of 156, Ravener 5/6/10, Thorn 5/6/8/12, Paladin 4-7, Swordmaster 6/7, Alchemist 6/12); the remainder are doubled (10, 12, 14) = two hits in one tick | verified (`energy_gain.py`) |
| `Duration`, `DebuffDuration`, `BuffDuration`, `StunDuration`, `SlowDuration`, `WeakenDuration`, `HasteDuration`, `PanicDuration` | the spawned buff's `Duration` for the kind named (B3) | verified |
| `KnockbackType/Duration/Range` | `Knockback` buff `Duration` = `KnockbackDuration` in 250/353; the buff's synced `TargetPosition` defines the planned path; actual displacement of the victim / planned = median 1.000 (p10 0.80, p90 1.013, n=348; p10 are wall stops); planned distance equals a `KnockbackRange` in 105/299 (the rest scale with distance or clip: unexplained). Motion shape: `curve.Sample(t/duration) * distance` (specs/retail-client-reuse.md section 5; per-ability curve checks in `combat/compare_knockback_curve.py`). The victim gets `IsMovementImpaired` for the whole buff | partly verified |
| `SlowFactor` | `Slow` speed x`(1-SlowFactor)` (1.2) | verified |
| `HasteFactor` | speed x`(1+HasteFactor)` alone, additive with other percent modifiers (1.2) | verified |
| `HeightCurve`, `HeightFactor`, `KnockbackMoveFactor` | InAirBuff / launch height scaling; not measured (needs Position height) | unknown |
| `DispelLevel`, `RemoveFlags`, `BuffResistanceFlags/Value` | see B9, B10 | unknown |
| `ShieldAmount`, `ShieldValue` | shield granted (3.3) | inferred |
| `Healing`, `BonusDamage`, `BonusHealing`, `CooldownReduction`, `WeakenFactor`, `DamageReduction`, `FortifyFactor`, `DebuffFactor`, `DamageFactor` | not separable without attributed hit events or cooldown observation (cast-pipeline.md: cooldown states are LocalUser and absent from replays) | unknown |
| `Radius`, `EffectScale`, `Range`, `Angle`, `FakeRadius` | geometry; handled by collision/projectile specs, not here | out of scope |

## 5. Prioritised implementation plan

By object coverage (template coverage map):

1. **Generic Buff entity (template Buff, 225 direct, 711 descendants, 817 CCBar objects)**: spawn with Target/Owner/AbilityType/Duration/ServerCreateTime, expire at `30*Duration` (B1, B2), `MaxPerOwnerOnTarget` replacement (B4), Stacks on replacement (B6), in-place refresh variant (B5, per-type flag). Duration taken from the caller's named constant (B3). Covers every buff, debuff and CC.
2. **Modification system** (131 client scripts, every state-affecting buff): implement `#AZb` semantics exactly (base, priority-sorted list, six StackTypes, `MultiplicativeBaseAdd` using the base value, Int*Float ceil, FlagsContainer only Set/SetMax/SetMin) and drive it from `AutoRemove` lists. `FoldProbe` is the regression oracle. Speed buffs on top: Slow Multiplicative `1-f`, Haste/Ignite MultiplicativeBaseAdd, mount Set; truncate to wire precision on write (section 1.2).
3. **CC flag mapping** (section 3.1): stun/petrify/frozen = three flags; root and knockback = movement; fear/sheep = interrupted; others none. Covers ~80 CC rows (ResistanceTypeFlag 1, 2, 4, 128, 256).
4. **Damage resolution**: Shield absorbs first, DoTs bypass it (3.3), scoreboard `Damage`/`Control`/`Support` updates, `EnergyGain` credited to the attacker on every damaging hit (section 4). Applies to all 252 Damage and 147 EnergyGain objects.
5. **Ticks component** (59 objects): first tick at spawn when `TickOnImpact`, interval `Duration/(TickCount-1)` else `Duration/TickCount`; per-tick magnitude read from the buff script (B8). Needs an offset check against the known ~2 percent shortfall before shipping.
6. **TravelBuff/Dash** (74 + 44 objects): generic Set modifications for every `...ModId` state, driven by `PositionCurve` (projectile.md curve sampling); same removal path as 2.
7. **Open measurements** (cannot be settled from the four replays, need new capture or an attributed hit log): dispel and resistance semantics (B9, B10), damage/heal factor modifiers (`WeakenFactor`, `DamageReduction`, `FortifyFactor`), Gradual haste/slow ramps, casting speed fractions, knockback range scaling, Stacks caps.

## 6. Reproduction

`tools/effects/run_all.ps1` builds the tools, dumps the four replays and prints every table above. Scripts: `EffectsDump.cs` (dump), `FoldProbe.cs` (retail combiner probe), `DumpSwitch.cs` (switch targets), `Census.cs` (entity census, `--schema <regex>`), `apply_sites.py`, `buff_lifecycle.py`, `buff_duration_residual.py`, `buff_reapply.py`, `refresh_inplace.py`, `clock.py`, `movespeed.py`/`movespeed2.py`/`slow_models.py`/`quant.py`/`combos.py`/`haste_check.py`/`order_check.py`, `vocab_duration.py`, `ticks_ignite.py`, `health_shield.py`/`shield_viol.py`/`shield_bypass.py`, `energy_gain.py`, `knockback.py`, `cc_flags.py`/`cc_flags_state.py`, `resistance.py`. Helpers: `fx.py`, `cdump.py`, `grepc.py`, `t_static.py`, `durchg.py`. Cecil dumps used for section 1.1: `DumpIL.exe MergedUnity.dll '^#vNb\.#AZb$'`, `DumpIL.exe MergedUnity.dll '^Gameplay\.GameValue$' 'TryAdd|Multiply|MultiplicativeBaseAdd|SetMax'`, `DumpSwitch.exe MergedUnity.dll '^#vNb\.#AZb$' '^#kYb$'`.
