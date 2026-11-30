# Battlerites (Upgrade) - data model, engine, replay evidence

Gameplay v410. Code: `Rites/RiteEngine.cs` (library `bin/DataHost.Rites.dll`), gate `Rites/RitesGate.cs` (`bin/RitesGate.exe`),
build `build_rites.ps1 [-Run]`. Report: `outputs/Data host - rites gate.json`.

## 1. Retail data

- **Template `Upgrade` (1289093466)**: `UpgradeAbilitySlot` (enum `StunShared.AbilitySlot`: 0 M1, 1 M2, 2 Space, 3 Q, 4 E, 5 R, 6 F,
  7 Passive, 999 None), `UpgradeType` (enum `StunShared.UpgradeType`: Defense, Offense, Mobility, Utility, Support, Control, Mixed;
  this is only the tooltip category), `AbilityType` (the ability the rite belongs to; 0 on 7 rites), `OriginalOwnerOnly`, `GoldCost`.
  Everything else is a free-form constant on the rite.
- **Component `UpgradeCooldownReduction` (39786471)**, 18 rites: `CooldownReduction`, `CooldownReductionAbilities` (list),
  `CooldownReductionIncludeEX` (default True). This is the only generic rite component in the data.
- **Hooks**: 684 `Upgrade<Name>` GameObjectTypeId constants on 349 kit objects point at 450 of the 467 rites (17 have no hook).
  77 hook names differ from the rite name (`ColdSnapThrow.UpgradeCrystallizedGround` → IceAgeUpgrade,
  `PortalBuff.UpgradeRestoringGates` → ShowdownUpgrade): these are the server code's own names. Hooks are inherited
  (`GrandConjurationDuplicate : GrandConjuration` inherits `UpgradeArcaneShenanigans`).
- **Equipped rites on the wire**: `BattleriteStateSystem` (1492120810), `Owner` (GameObjectId, sync All) +
  `EquippedBattlerites` (GameValueList of GameObjectTypeId, sync All); `AvailableBattlerites` is server only. In the v410
  recordings all 5 appear at once (0 → 5) at round start. 66 (owner, loadout) records across 4 recordings, 10 champions, 52 distinct rites (the two 261128 recordings have none).
- Client side, only `UpgradeSystem` (Spawn) and ~30 empty marker scripts exist; rite logic is server side.

## 2. Classification of the 467 champion rites (rules in `RiteCatalog.Classify`)

| class | meaning | rites (multi-label) | rites (primary) |
|---|---|---:|---:|
| (a) numeric modifier | `Bonus<X>`, `<X>Bonus`, `<X>Modifier`, `<X>Increase` add to constant X of a target; `<X>Decrease/Reduction` subtract; `<Stat>Factor` (Range, Radius, Duration, Damage, Healing, Speed...) multiplies by 1+v; same-name override when the rite spawns nothing | 129 | 42 |
| (b) variant | GameObjectTypeId constant pointing at another Ability: replace (ExtendedAbility, NewAbilityType, AbilityExtended, `<Rite>Ability` of the same family), recast (rite has a Recast buff/duration), grant (other) | 68 | 68 |
| (c) trigger | GameObjectTypeId constant pointing at a non-ability object (BuffType 63, DebuffType 18, RecastBuff 9, ObjectType 6, SpellType 4, AbilityToTrigger...), with parameters attached (`<stem>Duration`, names that exist on the triggered type, `<Stat>Modifier` = modifiers of the triggered object) | 242 | 208 |
| (d) hook / bespoke | hook flags plus constants no rule interprets (254 constants on 187 rites: ResetCooldownOnRecast, Healing, DamageReduction, AbilitySlot, Rage, ...) | 457 | 112 |
| (e) resource | cooldown (`CooldownReduction`, `*CooldownIncrease`: static; prefixed `<Rite>CooldownReduction`, `*OnHit`: event-driven), charges (`*Charges` Int on an AbilityWithCharges), energy, health | 64 | 37 |

Primary order: Variant > Trigger > Resource (applied) > NumericModifier (applied) > Resource (any) > Hook.
Effects (report `classification.effectsByOp`): 129 Add (82 resolved/applied), 3 Factor, 24 Set (resolved, not applied: unverified),
40 static Cooldown (all applied), 16 CooldownOnEvent, 18 Charges (7 applied), 312 Trigger, 34 Replace, 21 Recast, 17 Grant,
684 HookFlag, 254 Bespoke. 47 numeric modifiers have no matching constant on any target (stem like `Chill`, `Bounces`, `Ammo`):
those values are read by bespoke logic. 219 rites are fully covered by generic effects + hook flags (no bespoke constant).

Sizing: a generic engine applies (a) and static (e) directly (122 applied effects on ~120 rites). Every rite still needs its
hooked object to run the right code path: 312 trigger registrations (spawn/apply a buff or object on cast/hit) and 72 variant
swaps are data, but *when* they fire is decided by the hooked object's logic.

## 3. Engine API (`DataHost.Rites`)

```csharp
var rites = new RiteCatalog(retailCatalog, ids);          // ids: (typeId, champion) pairs, or null = all Upgrade types under Characters\
RiteInfo info = rites.Info(riteId);                        // Ability, Slot, Category, Hooks, Targets, Effects, Classes, Primary
var hooks = rites.HooksOn(typeId);                         // rites hooked by an object

var lo = new RiteLoadout(rites, equippedIds);              // from BattleriteStateSystem.EquippedBattlerites
EffectiveType e = lo.Effective(type);                      // overlay: Float/Single/Int(name), Additive, Factor, Derived, SingleExact, On(name), IsModified
double range = e.Derived("Range", -type.Vector2("SpawnOffset").Y);   // projectile synced Range
float wire = e.SingleExact("Duration");                    // float32 arithmetic for wire comparisons
int cast = lo.ResolveAbility(kitAbilityId);                 // replace-variants
int kit = lo.ReplacedBase(variantId);
IEnumerable<RiteEffect> v = lo.Variants, t = lo.Triggers(typeId), all = lo.AllTriggers;
EffectiveType te = lo.EffectiveTriggered(type, trigger);   // triggered object with the trigger's own modifiers (NoEscape)
RetailType r = lo.Hook(type, "UpgradeArcaneShenanigans");  // (d) hook query: equipped rite or null, then r.Int("Bounces")...
lo.ActiveHooks(type); lo.Grants(abilityId); lo.ConditionalCooldown(abilityId);
```

Order inside `EffectiveType`: Set (last wins), then Adds (Add, Cooldown, Charges), then product of (1+Factor). Modifiers on a kit
object also apply to kit types inheriting it; a replacement ability inherits the resource modifiers of the ability it replaces.
For a state derived from a constant, the factor applies after the offset: GrandConjuration `(10.5 - 0.5) * 1.15 = 11.5`
(`10.5*1.15-0.5 = 11.575` is refuted).

## 4. Replay evidence (`RitesGate.exe`, 6 v410 recordings)

**Synced spawn constants** (10,981 spawns, 9,357 with an owner loadout, 5,040 Float values whose state name is a Float constant of
the type, present in the spawn entry):
- 4,800 match base data and prediction; **59 differ from base data and are predicted exactly by the engine**; 0 false positives;
  6 predicted with modifiers that cancel.
  - GrandConjuration Range 11.5 (28/28) and GrandConjurationDuplicate (7/7): ArcaneShenanigans `RangeFactor 0.15`, factor class.
  - BurrowAlternate Duration 2.25 (18/18): Lurker `BonusDuration 0.5`, additive.
  - BurrowAlternate from Dead Roots with NoEscape (`AbilityToTrigger` BurrowAlternate, `DurationModifier -0.5`, `DescentModifier -0.5`):
    Duration 1.75 (6/6, Lurker + NoEscape cancel) and DescentDuration 0.19 (6/6: `0.7f - 0.5f` truncated to 2 decimals).
    Context: the owner spawned a DeadRoots object within 90 ticks.
- 181 unexplained, none caused by rites: 126 training dummies with no loadout (MaxRecoveryHealth 60/500 vs 75, game mode);
  23 SheepTrick Duration 0.9 (Throw state Duration = flight time `TimeUntilHitMin/Max 0.9`, the 2.2 constant is the polymorph);
  31 runtime travel durations (Intervene, SpiritGuideRecastMoveBuff: 11-14 distinct values for one loadout); 1 SoulTransferRecastMoveBuff (same family).
- Wire rule confirmed: values are float32 and truncated to the field precision (ColdSnapArea Radius 2.1 → 2.09, 48/48).

**Cast-gate exceptions** (`outputs/Battlerite - v410 attributed original releases.json`, release ticks with equipped rites):
- Cooldown: 1,006 same-ability gaps (Cooldown >= 1.5 s, charged excluded), 991 within `ceil(30*Cooldown)-6`. 15 violations:
  2 explained by a static cooldown rite (SoulDrain with SoulEssence `CooldownReduction 1` + IncludeEX), 5 by a rite grant
  (SpiritRift released 52-180 ticks apart after a SpiritGuide cast with VengefulSpirit, which grants SpiritRift outside its cooldown),
  1 plausibly by a conditional rite (ExtendedCelestialSplit 235 vs 270 ticks with Sunwell `SunwellCooldownReduction 4`, an
  event-driven reduction, inherited through CosmicReach's replacement), 7 unexplained (ThunderClap x3 165-185 vs 240,
  Intervene x2 130-139 vs 210, SpiritRift x1, SoulDrain x1): no equipped rite changes these cooldowns; probably EX/shared-cooldown or
  cooldown-reset logic (open).
  EntanglingRoots (cast gate -6/-25 margin) is within the release-to-release bound here, and SinisterSap `CooldownReduction 1.5` is
  equipped by every Thorn in the data, so its cooldown is 1.5 s shorter in all 25 gaps (consistent).
- Charges (Sunlight / HealingPotion / HolyLight): **not rites**. The minimum span of 4 consecutive casts is 106 ticks for 6 different
  Sunlight owners with different loadouts and no rite that targets Sunlight charges (Moonlight's `ChargesRestored`/`MaxCharges` are
  conditional on Lunar Strike hits); HealingPotion owners have only Stimulant/CompanionPotion (damage/heal). The recharge rate itself
  is faster than Cooldown (ratio 0.64/0.68/0.79): a charge-system rule, open in `cast-pipeline.md` R9.
- Energy: AstralBeam -25 is **data, not a rite**: `AstralBeamAbility.SubtractEnergy = False` (EnergyCost 100 only gates the cast);
  the channel `AstralBeamBuff` charges `InitialEnergyCost 25` on release and `EnergyCost 75` over its duration.
- Variants: 210 releases of variant abilities; 179 explained by an equipped rite (ExtendedCelestialSplit 67/67 CosmicReach,
  LesserLunarStrike 58/58 Lunatic recast, SpiritRift 25/25, Whiplash 15/15, BlazeFireball 14/14), 31 also kit abilities
  (Retribution), 0 unexplained, 0 casts of an ability that an equipped replace-variant removes.
- Projectile gate: GrandConjuration Range 11.5 (35 objects) is now predicted; the bespoke bounce payload is ArcaneShenanigans
  `Bounces 1`, `BounceDirections 16`, `BounceHarshnessReq 2` (hook query, not generic).

## 5. Open issues

1. Additive vs factor for 'Bonus' Range/Radius values below 1 (PiercingLance BonusRange 0.1, Blizzard RadiusBonus 0.1, PushOff
   RangeBonus 0.25...) is a heuristic (factor). No v410 replay carries one of these rites. `<X>Modifier` is additive (NoEscape, verified).
2. 24 same-name overrides (`Set`, e.g. LightsEmbrace Radius 3 on DivineShieldBuff) are classified but not applied.
3. Trigger timing (on cast, on hit, on recast, on buff end) is not in the data: it belongs to the hooked object's logic. The engine
   exposes registrations only.
4. 187 rites carry bespoke constants (254); 47 modifier stems match no constant. Each needs the hooked object's code path.
5. The 7 unexplained cooldown gaps (ThunderClap, Intervene, SpiritRift, SoulDrain) and the charge recharge rate are not rite effects.
6. Only 4 recordings have loadouts (52 distinct rites, 10 champions), so most of the 467 rule outputs have no replay check.
