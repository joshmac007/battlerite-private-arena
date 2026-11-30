# Kit host contract (for Sim / Host owners)

`Kits/KitApi.cs` is compiled alone into `bin/DataHost.KitApi.dll` (`build_kitapi.ps1`). Every kit DLL references it
(`DataHost.Kits.dll` = Ashka, `DataHost.Kits.<Champion>.dll`), so all kits share one `KitRegistry`. A host references
`DataHost.KitApi.dll` and installs kits as MatchSim does: load each exact `bin/DataHost.Kits.<Champion>.dll` that references
`DataHost.KitApi`, call every static `<X>Kit.Install(RetailCatalog)`. Ignore build leftovers (`*.old-<stamp>`, `<guid>_*.dll`).

The 2026-11-29 additions are additive: hosts that ignore them keep working; scripts get "unknown" answers. What a host should do to
support them:

## Queries: implement `IKitWorld` on the IKitContext object

| Member | Host side |
| --- | --- |
| `TryCharacter(id, out KitCharacterInfo)` | Health, MaxHealth, MaxRecoveryHealth, Shield, Energy, TypeId, Team, IsDead from Vitals (pre-move, this tick). Used by kill-tick checks (Alysia Frozen), HealingPotion energy scaling (Lucie). |
| `Objects(owner, target, typeId)` | Live kit objects and scripted buffs (their `KitObject`), plus plain objects/buffs wrapped as a `KitObject` with their synced `State`. `target` = buff holder. 0/default = any. Scripts call `ctx.ObjectsOn(target, type)` and `ctx.ObjectsOwnedBy(owner, type)`. Return the same `KitObject` instance the script's hooks see, so Scratch is shared. |
| `TryObject(id, out KitObject)` | Same set, by entity id. |
| `IsCountering(target, attacker, sourceType)` | True when target holds a counter / block / negate buff (Trance, DirectHitCounter, DirectionalShield facing the attacker) that would negate a direct hit by `attacker` delivered by `sourceType` (0 = any). Same rule the host uses before calling `OnNegated`. |

`KitBuffView.Stacks`: fill from the buff's synced `Stacks` (1 for a live non-stacking buff).

## Hooks

- `OnNegated(ctx, buffObj, attacker, KitHitInfo)`: when a direct hit (melee, projectile, area) on a character is negated by one of its
  buffs that has a script, call this on that buff instead of applying the hit (and instead of `OnHit` on the shield object). Fill
  `KitHitInfo` (Source, SourceObject, SourceType, AbilityType, Amount = damage it would have dealt, IsMelee/IsProjectile/IsArea, At).
- `OnHolderHit(ctx, buffObj, attacker, KitHitInfo)`: after a direct hit was applied to a character, call it on every scripted buff the
  character holds (Amount = damage dealt after shields). Not for periodic ticks (Ignite) or self damage.
- Effects emitted from `OnMoved` are applied on the same tick (MatchSim already flushes after each hook).
- Order: buff objects created by a tick's KitEffects run their `OnSpawn` after every script of that tick has run.

## Removal reasons (`OnRemoved(.., reason)`, `KitRemoveReason`)

Pass one of: `Duration`, `Expired`, `LastTick`, `Hit`, `Wall`, `RangeEnd`, `Landed`, `Replaced`, `Interrupted`, `TargetGone`, `Broken`,
`Blocked`, `Triggered`, `Consumed`, `Dispelled`, `Script` (or the RemoveSelf Note), `removed`.

| Host reason | Pass |
| --- | --- |
| Effects `RemoveReason.Expired` with retail payload Duration=True / MatchSim `lifetime` | `Duration` |
| Effects `RemoveReason.Expired` without payload | `Expired` |
| `RemoveReason.TicksDone` | `LastTick` |
| `RemoveReason.Replaced` / MatchSim `replaced` | `Replaced` |
| `RemoveReason.Dispelled` | `Dispelled` |
| `RemoveReason.TargetDied` | `TargetGone` |
| `RemoveReason.DamageBreak` | `Broken` |
| `RemoveReason.External` | `Interrupted` when the cause was a cast cancel / interrupt, `Consumed` when another ability used it up, else `removed` |
| projectile hit / dash contact | `Hit` |
| map collision | `Wall` |
| projectile range end / MatchSim `landed`, `displacementEnd` | `RangeEnd` / `Landed` |
| KitEffect `RemoveSelf` | its Note (else `Script`) |
| anything else / MatchSim `removed` | `removed` |

MatchSim today passes `RemoveReason.ToString()` for buffs (`Expired`, `TicksDone`, ...) and lowercase internal reasons for objects;
mapping them to the table is the remaining host work. Existing kits also compare a few legacy names (`WallHit`, `ShieldBroken`);
hosts may keep passing those where a kit relies on them.

## New KitEffect fields and kinds

| Field / kind | Host side |
| --- | --- |
| `ApplyBuff.Stacks` | Apply this many stacks (0 = one application). Write the synced `Stacks` state, clamp to `MaxStacks`. |
| `ApplyBuff.Amount` | Seeds the buff's primary magnitude state (SlowFactor with Note `Slow`, ShieldAmount, FrostFactor). |
| `Payload` (StateBag) on Spawn / Knockback / ApplyBuff | Copy each field into the created object's synced state after defaults (Spawn: Health, Duration, LerpFactor, IsLesserBurrow, DescentDuration; Knockback: LerpFactor). Unknown names: ignore + count a gap. |
| `Spawn.Position` (projectiles) | Already the wire `StartPosition` (includes `SpawnOffset`); the host must not add `SpawnOffset` a second time. |
| `ExtendBuff` | Live buff `Subject` (or the first `TypeId` on `Target`): Duration += Amount, capped at `Duration` when > 0; sync Duration. Note `Refresh` with Amount 0: reset remaining time in place (no new entity). |
| `ModifyState` | Object `Subject`: state `Note` += Amount (float/int), or set each `Payload` field; clamp to the field's min/max; sync. |
| `ChargeProgress` | Champion `Target`: `AbilitySystem.AddChargedProgress(TypeId, Amount)`; with Note = resource field name, add Amount to that champion field (Rage, JusticeCharge). Replaces the legacy `ReduceCooldown` + Note `ChargeProgress:<src>` encoding (Sirius). |
| `EnergyCost` | Champion `Target` loses Amount energy (clamp at 0). `Energy` with negative Amount: same. |

Effect kinds a host does not handle should be counted (MatchSim `Gap("kitEffect:<Kind>")`), never thrown on.

## Shared helper

`KitTicks.Due(o, ctx, duration, count, onImpact, skipSpawnTick[, lookAheadMillis, epsilonMs])`: retail Ticks timing (was copied in
the Ashka, Thorn, Lucie, Alysia kits; those now call it). Hosts need nothing for it beyond a correct `ctx.FrameMillis`.

## Damage / heal modifiers (2026-11-29)

The host applies the shared modifier rule (`Effects/Damage.cs` `HitModifiers.Factor`: Aegis DamageFactor, Empower, Weaken, Amplify /
ArmorBreak / Judgement / Infest, Fortify, Lightbringer HealingIncrease, HealingReduction buffs) to every kit Damage/Heal effect;
`MatchSim.KitsWithOwnModifiers` is empty. Kits no longer multiply by those terms. Ulric, Blossom, Pearl, Shifu and Rook keep their old
multipliers behind `<X>Kit.ApplyOwnModifiers` (default off), which only their replay gates turn on (gates run scripts without the host).
What the shared rule does not cover stays in the kit unconditionally: AegisOfPower's extra Aegis factor (Ulric), the healing object's
own Empower (Blossom MrStumpy), and rite-keyed heal cuts (SandsOfTimeBuff + Dehydration, ToxicBoltDebuff + WeakeningToxic).
Varesh and Pestilus never multiplied in the kit (their gates emulate the host rule themselves).
